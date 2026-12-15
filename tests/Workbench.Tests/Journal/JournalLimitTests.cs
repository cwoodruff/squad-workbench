using System.Diagnostics;
using System.Text;
using Workbench.Core.Journal;
using Workbench.Core.Sessions;

namespace Workbench.Tests.Journal;

/// <summary>
/// The journal's size limits and its refusal of files that are not regular files (WB-022,
/// Bishop's review of PR #144). A damaged or planted file must fail fast with a named problem,
/// never block and never buffer without limit, so one bad file cannot stop the app from starting.
/// </summary>
public sealed class JournalLimitTests : IDisposable
{
    /// <summary>Every hostile read must finish well inside this; the unbounded reader never did.</summary>
    private static readonly TimeSpan FailFast = TimeSpan.FromSeconds(10);

    private readonly JournalTestRoot _root = new();

    public void Dispose() => _root.Dispose();

    public static TheoryData<string> NotRegularFiles()
    {
        var data = new TheoryData<string> { "link to a journal", "directory" };
        if (!OperatingSystem.IsWindows())
        {
            data.Add("link to /dev/zero");
            data.Add("FIFO");
        }

        return data;
    }

    /// <summary>
    /// File sizes over the real read limit. The 4 GiB case is a sparse file, so it is made only
    /// where SetLength makes one cheaply (not NTFS, which would reserve the space).
    /// </summary>
    public static TheoryData<long> OverTheReadLimit()
    {
        var data = new TheoryData<long> { JournalFormat.MaxJournalBytes + 1 };
        if (!OperatingSystem.IsWindows())
        {
            data.Add(4L * 1024 * 1024 * 1024);
        }

        return data;
    }

    [Fact]
    public void ARecordOfExactlyTheLimitIsWrittenAndReadBackAndOneByteMoreIsRefusedByTheWriter()
    {
        var id = SessionId.New();
        var atLimit = EntryOfLineLength(0, JournalFormat.MaxRecordBytes);
        var overLimit = EntryOfLineLength(1, JournalFormat.MaxRecordBytes + 1);

        using (var writer = _root.Journal.Create(JournalTestRoot.Header(id)))
        {
            writer.AppendEntry(atLimit);
            var lengthBefore = new FileInfo(writer.Path).Length;

            var exception = Assert.Throws<JournalRecordTooLargeException>(() => writer.AppendEntry(overLimit));

            Assert.Equal(JournalFormat.MaxRecordBytes + 1, exception.Size);
            Assert.Equal(JournalFormat.MaxRecordBytes, exception.Limit);
            Assert.Equal(lengthBefore, new FileInfo(writer.Path).Length);
        }

        var journal = _root.Journal.Read(id);
        Assert.Equal(atLimit.Text, Assert.Single(journal.Entries).Text);
        Assert.False(journal.TruncatedTail);
    }

    [Fact]
    public void ALineOfExactlyTheLimitIsReadAndOneByteLongerIsTooLarge()
    {
        var id = SessionId.New();
        var path = HeaderOnlyJournal(id);
        var atLimit = JournalRecord.Entry(EntryOfLineLength(0, JournalFormat.MaxRecordBytes));
        Assert.Equal(JournalFormat.MaxRecordBytes + 1, atLimit.Length);
        AppendBytes(path, atLimit);

        Assert.Equal(JournalFormat.MaxRecordBytes, Assert.Single(_root.Journal.Read(id).Entries).Text.Length + Overhead(0));

        // One more character of text: still valid JSON, one byte over the limit.
        AppendBytes(path, LongerByOne(JournalRecord.Entry(EntryOfLineLength(1, JournalFormat.MaxRecordBytes))));

        var exception = Assert.Throws<JournalFormatException>(() => _root.Journal.Read(id));
        Assert.Equal(JournalProblem.TooLarge, exception.Problem);
        Assert.Equal(3, exception.LineNumber);
    }

    /// <summary>A cut-short last line may be at most a record long; a longer one is not a torn write.</summary>
    [Fact]
    public void ALastLineWithoutALineFeedOfTheLimitIsATruncatedTailAndOneByteLongerIsTooLarge()
    {
        var id = SessionId.New();
        var path = HeaderOnlyJournal(id);
        var header = File.ReadAllBytes(path);

        File.WriteAllBytes(path, [.. header, .. Enumerable.Repeat((byte)'x', JournalFormat.MaxRecordBytes)]);
        var journal = _root.Journal.Read(id);
        Assert.True(journal.TruncatedTail);
        Assert.Empty(journal.Entries);

        File.WriteAllBytes(path, [.. header, .. Enumerable.Repeat((byte)'x', JournalFormat.MaxRecordBytes + 1)]);
        var exception = Assert.Throws<JournalFormatException>(() => _root.Journal.Read(id));
        Assert.Equal(JournalProblem.TooLarge, exception.Problem);
        Assert.Equal(2, exception.LineNumber);
    }

    [Fact]
    public void AFileOfExactlyTheReadLimitIsReadAndOneByteLongerIsTooLarge()
    {
        var id = SessionId.New();
        string path;
        using (var writer = _root.Journal.Create(JournalTestRoot.Header(id)))
        {
            writer.AppendEntry(new TranscriptEntry(0, JournalTestRoot.T0, TranscriptEntryKind.User, "hello"));
            path = writer.Path;
        }

        var length = new FileInfo(path).Length;

        Assert.Single(JournalReader.Read(path, id, maxFileBytes: length).Entries);

        var exception = Assert.Throws<JournalFormatException>(() => JournalReader.Read(path, id, maxFileBytes: length - 1));
        Assert.Equal(JournalProblem.TooLarge, exception.Problem);
    }

    /// <summary>
    /// Past the real limit the file is refused from its size alone. The 4 GiB case is a sparse file
    /// of zeros with no line feed: the reader that buffered until a line feed ran out of memory.
    /// </summary>
    [Theory]
    [MemberData(nameof(OverTheReadLimit))]
    public async Task AFileOverTheReadLimitIsTooLargeBeforeItIsRead(long size)
    {
        var id = SessionId.New();
        var path = HeaderOnlyJournal(id);
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write))
        {
            stream.SetLength(size);
        }

        var exception = await ReadFailsFast(() => _root.Journal.Read(id));

        Assert.Equal(JournalProblem.TooLarge, exception.Problem);
        Assert.Equal(1, exception.LineNumber);
    }

    /// <summary>Megabytes with no line feed, under the file limit: refused once the record limit is passed.</summary>
    [Fact]
    public async Task ALongRunWithoutALineFeedIsTooLargeOnceItPassesTheRecordLimit()
    {
        var id = SessionId.New();
        var path = HeaderOnlyJournal(id);
        AppendBytes(path, Enumerable.Repeat((byte)'{', 8 * JournalFormat.MaxRecordBytes).ToArray());

        var exception = await ReadFailsFast(() => _root.Journal.Read(id));

        Assert.Equal(JournalProblem.TooLarge, exception.Problem);
        Assert.Equal(2, exception.LineNumber);
    }

    /// <summary>
    /// The non-regular files, plus a device read through its own path rather than a link. Windows
    /// has no device nodes in the file system, so that case is Unix only.
    /// </summary>
    public static TheoryData<string> NotRegularJournals()
    {
        var data = NotRegularFiles();
        if (!OperatingSystem.IsWindows())
        {
            data.Add("device /dev/zero");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(NotRegularJournals))]
    public async Task AJournalThatIsNotARegularFileIsRefusedWithoutBeingRead(string kind)
    {
        var id = SessionId.New();
        Directory.CreateDirectory(_root.Directories.Journal);
        var path = kind == "device /dev/zero" ? "/dev/zero" : _root.Journal.PathOf(id);
        if (path != "/dev/zero")
        {
            PlantNotRegular(kind, path);
        }

        var exception = await ReadFailsFast(() => JournalReader.Read(path, id));

        Assert.Equal(JournalProblem.NotAJournal, exception.Problem);
    }

    [Theory]
    [MemberData(nameof(NotRegularFiles))]
    public async Task AProcessRecordThatIsNotARegularFileIsReportedWithoutBeingRead(string kind)
    {
        var id = SessionId.New();
        Directory.CreateDirectory(_root.Directories.Journal);
        var path = _root.Processes.PathOf(id);
        PlantNotRegular(kind, path);

        var exception = await ReadFailsFast(() => _root.Processes.Read(id));
        Assert.Equal(JournalProblem.NotAJournal, exception.Problem);

        var scan = await Task.Run(() => _root.Processes.ReadAll()).WaitAsync(FailFast, TestContext.Current.CancellationToken);
        Assert.Empty(scan.Records);
        if (kind == "directory")
        {
            // ReadAll lists files only; a directory is never a candidate record.
            Assert.Empty(scan.Unreadable);
            return;
        }

        var unreadable = Assert.Single(scan.Unreadable);
        Assert.Equal(path, unreadable.Path);
        Assert.Equal(JournalProblem.NotAJournal, unreadable.Problem);
    }

    [Fact]
    public void AProcessRecordLargerThanItsReadLimitIsRefusedByTheWriter()
    {
        var id = SessionId.New();
        var path = new string('p', ProcessRecordStore.MaxFileBytes);

        Assert.Throws<JournalRecordTooLargeException>(() => _root.Processes.Write(id, [new ProcessRecord(7, JournalTestRoot.T0, path)]));
        Assert.False(File.Exists(_root.Processes.PathOf(id)));
    }

    [Fact]
    public void AProcessRecordFileOverItsLimitIsTooLarge()
    {
        var id = SessionId.New();
        _root.Processes.Write(id, []);
        using (var stream = new FileStream(_root.Processes.PathOf(id), FileMode.Open, FileAccess.Write))
        {
            stream.SetLength(ProcessRecordStore.MaxFileBytes + 1);
        }

        Assert.Equal(JournalProblem.TooLarge, Assert.Throws<JournalFormatException>(() => _root.Processes.Read(id)).Problem);
    }

    /// <summary>
    /// CreateDirectory leaves an existing folder's mode alone. A journal folder made more open
    /// before the first journal is tightened to owner-only when a journal is created.
    /// </summary>
    [Fact]
    public void AnExistingJournalFolderIsMadeOwnerOnly()
    {
        Directory.CreateDirectory(_root.Directories.Journal);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                _root.Directories.Journal,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        using var writer = _root.Journal.Create(JournalTestRoot.Header(SessionId.New()));

        _root.AssertOwnerOnly(writer.Path);
    }

    private static async Task<JournalFormatException> ReadFailsFast(Func<object?> read)
    {
        var task = Task.Run(read);
        var finished = await Task.WhenAny(task, Task.Delay(FailFast, TestContext.Current.CancellationToken));
        Assert.True(finished == task, $"The read did not finish within {FailFast.TotalSeconds} s.");
        return await Assert.ThrowsAsync<JournalFormatException>(() => task);
    }

    /// <summary>The bytes a record of an entry with empty text takes, not counting its line feed.</summary>
    private static int Overhead(long sequence) =>
        JournalRecord.Entry(new TranscriptEntry(sequence, JournalTestRoot.T0, TranscriptEntryKind.Assistant, string.Empty)).Length - 1;

    /// <summary>An entry whose record is exactly <paramref name="lineBytes"/> bytes long, not counting its line feed.</summary>
    private static TranscriptEntry EntryOfLineLength(long sequence, int lineBytes) =>
        new(sequence, JournalTestRoot.T0, TranscriptEntryKind.Assistant, new string('a', lineBytes - Overhead(sequence)));

    /// <summary>The line with one more 'a' in its text: valid JSON, one byte longer.</summary>
    private static byte[] LongerByOne(byte[] line)
    {
        var text = Encoding.UTF8.GetString(line);
        var index = text.IndexOf("aaaa", StringComparison.Ordinal);
        Assert.True(index >= 0);
        return Encoding.UTF8.GetBytes(text.Insert(index, "a"));
    }

    private static void AppendBytes(string path, byte[] bytes)
    {
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write);
        stream.Write(bytes);
    }

    private static void Mkfifo(string path)
    {
        using var process = Process.Start(new ProcessStartInfo("mkfifo") { ArgumentList = { path }, UseShellExecute = false })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private string HeaderOnlyJournal(SessionId id)
    {
        using var writer = _root.Journal.Create(JournalTestRoot.Header(id));
        return writer.Path;
    }

    private void PlantNotRegular(string kind, string path)
    {
        switch (kind)
        {
            case "link to a journal":
                // A valid journal elsewhere: the link is refused even though its target is readable.
                var other = SessionId.New();
                var target = HeaderOnlyJournal(other);
                var outside = Path.Combine(_root.Root, "elsewhere" + Path.GetExtension(path));
                File.Move(target, outside);
                File.CreateSymbolicLink(path, outside);
                break;
            case "directory":
                Directory.CreateDirectory(path);
                break;
            case "link to /dev/zero":
                File.CreateSymbolicLink(path, "/dev/zero");
                break;
            case "FIFO":
                Mkfifo(path);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }
    }
}
