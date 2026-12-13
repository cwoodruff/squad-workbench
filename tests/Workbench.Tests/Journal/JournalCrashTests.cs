using System.Diagnostics;
using System.Globalization;
using Workbench.Core.Journal;
using Workbench.Core.Sessions;

namespace Workbench.Tests.Journal;

/// <summary>
/// The WB-022 acceptance criterion "killing the test host mid-write leaves a journal that reads
/// back without error". The writing host is a real child process (tests/Workbench.JournalWriter)
/// running the product writer, killed with <c>Process.Kill</c> while it appends as fast as it can,
/// so the kill lands while it is writing, not between test steps (M1 design review R10).
/// </summary>
/// <remarks>
/// <para>
/// The writer hands each line to the operating system in one unbuffered write, and a kill does not
/// split a write that is already in the kernel: in local runs (macOS, 20 kills of a writer of 64 KB
/// lines) the file always ended on a line feed. A cut line needs a crash below the process, such as
/// power loss, so that case is proven separately by cutting a real journal at every byte of its
/// last line (<see cref="JournalReaderTests.ALastLineCutAtAnyByteReadsBackWithoutErrorAndLosesOnlyThatLine"/>).
/// </para>
/// <para>
/// The writer stops after <see cref="MaxEntries"/> entries and waits for the kill. Unbounded, a
/// writer of 64 KB entries passes <see cref="JournalFormat.MaxJournalBytes"/> in well under a
/// second (about 430 MB a second measured locally), so a test host slow to send the kill (a loaded
/// machine, a full test run) left a journal the reader rightly refused as too large. The budget
/// keeps every valid run under half that limit. A kill that arrives after the budget is spent
/// lands on a writer that has stopped mid-session, which is still a crashed session.
/// </para>
/// </remarks>
public sealed class JournalCrashTests : IDisposable
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly JournalTestRoot _root = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _root.Dispose();

    /// <summary>
    /// Large entries (64 KB of text each) and small ones written fast. Every entry the writer
    /// reported as appended is in the journal, intact and in order, and the journal reads back
    /// without error: the kill costs at most the entry being written.
    /// </summary>
    [Theory]
    [InlineData(65_536, 5)]
    [InlineData(16, 200)]
    public async Task KillingTheWriterMidWriteLeavesAJournalThatReadsBackWithoutError(int textChars, int entriesBeforeKill)
    {
        var id = SessionId.New();
        var maxEntries = MaxEntries(textChars);
        Assert.InRange(entriesBeforeKill, 1, maxEntries - 1);
        long lastReported = -1;
        var enoughWritten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using (var writer = StartWriter(id, textChars, maxEntries))
        {
            try
            {
                // Drain the writer's output the whole time, so it never waits on a full pipe and is
                // killed while it writes the journal, not while it reports. The kill is sent from
                // here, as soon as the line is read, so no further thread-pool hop delays it.
                var drain = Task.Run(
                    async () =>
                    {
                        while (await writer.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
                        {
                            Volatile.Write(ref lastReported, long.Parse(line, NumberStyles.None, CultureInfo.InvariantCulture));
                            if (lastReported >= entriesBeforeKill && !enoughWritten.Task.IsCompleted)
                            {
                                writer.Kill(entireProcessTree: true);
                                enoughWritten.TrySetResult();
                            }
                        }

                        enoughWritten.TrySetException(new InvalidOperationException("The writer exited before the kill."));
                    },
                    CancellationToken.None);

                await enoughWritten.Task.WaitAsync(Bound, Ct);
                await writer.WaitForExitAsync(Ct).WaitAsync(Bound, Ct);
                await drain.WaitAsync(Bound, Ct);
            }
            finally
            {
                if (!writer.HasExited)
                {
                    writer.Kill(entireProcessTree: true);
                }
            }
        }

        var journal = _root.Journal.Read(id);

        Assert.Equal(id, journal.Header.SessionId);
        Assert.Null(journal.End);
        Assert.Equal(SessionStatus.Running, journal.LastStatus);
        Assert.InRange(journal.Entries.Count, lastReported + 1, maxEntries);
        for (var sequence = 0; sequence < journal.Entries.Count; sequence++)
        {
            var entry = journal.Entries[sequence];
            Assert.Equal(sequence, entry.Sequence);
            Assert.Equal(EntryText(sequence, textChars), entry.Text);
        }

        // The writer left its process record behind, as any crashed session does (FR-24).
        var record = Assert.Single(_root.Processes.ReadAll().Records);
        Assert.Equal(id, record.SessionId);
    }

    /// <summary>
    /// How many entries of <paramref name="textChars"/> characters the writer may append: as many as
    /// fit in half of <see cref="JournalFormat.MaxJournalBytes"/>, counting each record at its text
    /// plus 1 KB, far more than its JSON framing, escapes and line feed take.
    /// </summary>
    private static long MaxEntries(int textChars) => JournalFormat.MaxJournalBytes / 2 / (textChars + 1024L);

    /// <summary>The text tests/Workbench.JournalWriter writes for entry <paramref name="sequence"/>.</summary>
    private static string EntryText(long sequence, int textChars) =>
        string.Create(CultureInfo.InvariantCulture, $"entry {sequence} \"é\\ ") + new string('x', textChars);

    private Process StartWriter(SessionId id, int textChars, long maxEntries)
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            OperatingSystem.IsWindows() ? "Workbench.JournalWriter.exe" : "Workbench.JournalWriter");
        Assert.True(File.Exists(path), $"The journal writer is missing at {path}: build Workbench.sln first.");

        var startInfo = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add(_root.Root);
        startInfo.ArgumentList.Add(id.Value.ToString("D"));
        startInfo.ArgumentList.Add(textChars.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add(maxEntries.ToString(CultureInfo.InvariantCulture));

        return Process.Start(startInfo) ?? throw new InvalidOperationException("The journal writer did not start.");
    }
}
