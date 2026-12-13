using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using Workbench.Core.IO;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// <c>.squad-workbench.json</c> is size-capped and parsed strictly, and may set agent and model
/// only (WB-023, SEC-14, M1 design review).
/// </summary>
public sealed class ProjectFileTests : IDisposable
{
    private readonly ProjectTree _tree = new();

    /// <summary>How long detection may take on a special file before the test calls it a hang.</summary>
    private static readonly TimeSpan HangBound = TimeSpan.FromSeconds(5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    [Fact]
    public void AgentAndModelAreRead()
    {
        var warnings = new List<SelectionWarning>();

        var file = Parse("""{ "agent": "reviewer", "model": "claude-sonnet-5.5" }""", warnings);

        Assert.Equal(new ProjectFile("reviewer", "claude-sonnet-5.5"), file);
        Assert.Empty(warnings);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "agent": null, "model": null }""")]
    public void AnEmptyObjectSetsNothing(string json)
    {
        var warnings = new List<SelectionWarning>();

        Assert.Same(ProjectFile.Empty, Parse(json, warnings));
        Assert.Empty(warnings);
    }

    [Fact]
    public void AByteOrderMarkIsAccepted()
    {
        var warnings = new List<SelectionWarning>();
        byte[] content = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("""{ "agent": "reviewer" }""")];

        Assert.Equal("reviewer", ProjectFile.Parse(content, warnings).Agent);
        Assert.Empty(warnings);
    }

    /// <summary>Strict parsing: one bad thing and nothing in the file is used.</summary>
    [Theory]
    [InlineData("""{ "agent": "reviewer", }""")]
    [InlineData("""{ "agent": "reviewer" /* comment */ }""")]
    [InlineData("// comment\n{ \"agent\": \"reviewer\" }")]
    [InlineData("""{ "agent": "reviewer", "agent": "other" }""")]
    [InlineData("""{ "agent": "reviewer" } { "agent": "other" }""")]
    [InlineData("""["reviewer"]""")]
    [InlineData("\"reviewer\"")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("{ agent: 'reviewer' }")]
    [InlineData("""{ "agent": "reviewer", "x": [[[[["deep"]]]]] }""")]
    [Trait("Security", "SEC-14")]
    public void AMalformedFileIsIgnoredEntirely(string json)
    {
        var warnings = new List<SelectionWarning>();

        Assert.Same(ProjectFile.Empty, Parse(json, warnings));
        Assert.Equal(SelectionWarningKind.ProjectFileInvalid, Assert.Single(warnings).Kind);
    }

    [Fact]
    [Trait("Security", "SEC-14")]
    public void InvalidUtf8IsIgnoredEntirely()
    {
        var warnings = new List<SelectionWarning>();
        byte[] content = [.. Encoding.UTF8.GetBytes("""{ "agent": "re"""), 0xC3, 0x28, .. Encoding.UTF8.GetBytes("\" }")];

        Assert.Same(ProjectFile.Empty, ProjectFile.Parse(content, warnings));
        Assert.Equal(SelectionWarningKind.ProjectFileInvalid, Assert.Single(warnings).Kind);
    }

    /// <summary>Keys are matched exactly: <c>Agent</c> is not <c>agent</c>, and is never read.</summary>
    [Fact]
    [Trait("Security", "SEC-14")]
    public void KeysAreCaseSensitive()
    {
        var warnings = new List<SelectionWarning>();

        var file = Parse("""{ "Agent": "reviewer", "MODEL": "gpt-6" }""", warnings);

        Assert.Same(ProjectFile.Empty, file);
        Assert.Equal(2, warnings.Count);
        Assert.All(warnings, warning => Assert.Equal(SelectionWarningKind.ProjectFileUnknownKey, warning.Kind));
    }

    /// <summary>An unknown key is named only when its name is plain; anything else is not echoed.</summary>
    [Fact]
    [Trait("Security", "SEC-14")]
    public void AnUnknownKeyWithAnOddNameIsNotEchoed()
    {
        var warnings = new List<SelectionWarning>();

        Parse("""{ "token": "x", "\u001b[2Jhidden key": "y" }""", warnings);

        Assert.Equal(2, warnings.Count);
        Assert.Contains("\"token\"", warnings[0].Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden", warnings[1].Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', warnings[1].Message);
    }

    [Fact]
    [Trait("Security", "SEC-14")]
    public async Task AFileOverTheCapIsIgnoredEntirely()
    {
        var repo = _tree.Dir("repo");
        var padding = new string(' ', ProjectFile.MaxBytes);
        _tree.ProjectFile(repo, "{ \"agent\": \"reviewer\"" + padding + "}");
        var warnings = new List<SelectionWarning>();

        var file = await ProjectFile.ReadAsync(repo, warnings, Ct);

        Assert.Same(ProjectFile.Empty, file);
        Assert.Equal(SelectionWarningKind.ProjectFileTooLarge, Assert.Single(warnings).Kind);
    }

    /// <summary>The cap is 16 KB exactly; the tests around it are written relative to it.</summary>
    [Fact]
    [Trait("Security", "SEC-14")]
    public void TheCapIsSixteenKilobytes() => Assert.Equal(16 * 1024, ProjectFile.MaxBytes);

    [Fact]
    [Trait("Security", "SEC-14")]
    public async Task AFileAtTheCapIsRead()
    {
        var repo = _tree.Dir("repo");
        const string Json = "{ \"agent\": \"reviewer\" }";
        _tree.ProjectFile(repo, Json[..^1] + new string(' ', ProjectFile.MaxBytes - Json.Length) + "}");
        var warnings = new List<SelectionWarning>();

        var file = await ProjectFile.ReadAsync(repo, warnings, Ct);

        Assert.Equal("reviewer", file.Agent);
        Assert.Empty(warnings);
    }

    [Fact]
    [Trait("Security", "SEC-14")]
    public async Task AnAbsentFileSetsNothingWithoutAWarning()
    {
        var warnings = new List<SelectionWarning>();

        Assert.Same(ProjectFile.Empty, await ProjectFile.ReadAsync(_tree.Dir("repo"), warnings, Ct));
        Assert.Empty(warnings);
    }

    /// <summary>
    /// A link could point anywhere on the machine, for example at a file of secrets, so it is not
    /// opened at all, whether or not its target exists.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Security", "SEC-14")]
    public async Task ALinkIsNotFollowed(bool targetExists)
    {
        var repo = _tree.Dir("repo");
        var target = Path.Combine(_tree.Dir("elsewhere"), "outside.json");
        if (targetExists)
        {
            File.WriteAllText(target, """{ "agent": "outside" }""");
        }

        File.CreateSymbolicLink(Path.Combine(repo, ProjectFile.FileName), target);
        var warnings = new List<SelectionWarning>();

        var file = await ProjectFile.ReadAsync(repo, warnings, Ct);

        Assert.Same(ProjectFile.Empty, file);
        Assert.Equal(SelectionWarningKind.ProjectFileNotRegular, Assert.Single(warnings).Kind);
    }

    [Fact]
    [Trait("Security", "SEC-14")]
    public async Task ADirectoryIsNotRead()
    {
        var repo = _tree.Dir("repo");
        Directory.CreateDirectory(Path.Combine(repo, ProjectFile.FileName));
        var warnings = new List<SelectionWarning>();

        Assert.Same(ProjectFile.Empty, await ProjectFile.ReadAsync(repo, warnings, Ct));
        Assert.Equal(SelectionWarningKind.ProjectFileNotRegular, Assert.Single(warnings).Kind);
    }

    /// <summary>
    /// A FIFO named <c>.squad-workbench.json</c> (on Windows, where there are no FIFOs, a Unix
    /// domain socket file) is never opened. Opening a FIFO blocks until a writer appears, on the
    /// thread that called detection, which may be the UI thread, and cancellation cannot stop it.
    /// A hostile repository, for example an extracted archive, can carry one. Detection must finish
    /// within <see cref="HangBound"/>, report the file as not regular and apply nothing from it.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-14")]
    public async Task ASpecialFileIsNeverOpenedAndDetectionDoesNotHang()
    {
        var repo = _tree.GitRepository(_tree.Dir("repo"));
        var path = Path.Combine(repo, ProjectFile.FileName);
        using var special = CreateSpecialFile(path);

        var detection = Task.Run(() => _tree.Detector().DetectAsync(new ProjectDetectionRequest(repo), Ct), Ct);
        var finished = await Task.WhenAny(detection, Task.Delay(HangBound, Ct)) == detection;
        if (!finished)
        {
            // The open is blocked waiting for a writer: become one so the blocked thread is freed.
            using (new FileStream(path, FileMode.Open, FileAccess.Write))
            {
            }

            await detection.WaitAsync(HangBound, Ct);
        }

        Assert.True(finished, $"Detection was still blocked on the special file after {HangBound}.");
        var selection = (await detection).Selection;
        Assert.Equal(SelectionWarningKind.ProjectFileNotRegular, Assert.Single(selection.Warnings).Kind);
        Assert.Null(selection.Agent);
        Assert.Equal(SelectionSource.Default, selection.AgentSource);
        Assert.Null(selection.Model);
        Assert.Equal(SelectionSource.Default, selection.ModelSource);
    }

    /// <summary>
    /// When libc lacks a symbol the safe open needs (glibc before 2.33 exports no <c>fstat</c>,
    /// and a non-glibc libc may not load at all), detection still returns: the file is reported
    /// as unreadable and nothing in it is applied. The binding failure must not escape detection.
    /// Windows opens the file without native calls, so there the seam is never reached and the
    /// file is read as usual.
    /// </summary>
    [Theory]
    [InlineData("fstat", nameof(EntryPointNotFoundException))]
    [InlineData("fstat", nameof(DllNotFoundException))]
    [InlineData("fstat", nameof(System.Runtime.InteropServices.MarshalDirectiveException))]
    [InlineData("open", nameof(EntryPointNotFoundException))]
    [InlineData("open", nameof(DllNotFoundException))]
    [Trait("Security", "SEC-14")]
    public async Task AMissingNativeSymbolIsReportedAsUnreadableAndDetectionReturns(string failingCall, string exception)
    {
        var repo = _tree.GitRepository(_tree.Dir("repo"));
        File.WriteAllText(Path.Combine(repo, ProjectFile.FileName), """{ "agent": "reviewer", "model": "claude-sonnet-5.5" }""");
        var calls = new MissingSymbolCalls(failingCall, exception);

        ProjectDetection result;
        using (RegularFile.UseCalls(calls))
        {
            var detection = _tree.Detector().DetectAsync(new ProjectDetectionRequest(repo), Ct);
            result = await detection.WaitAsync(HangBound, Ct);
        }

        var selection = result.Selection;
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(0, calls.Thrown);
            Assert.Empty(selection.Warnings);
            Assert.Equal("reviewer", selection.Agent);
            Assert.Equal(SelectionSource.ProjectFile, selection.AgentSource);
            Assert.Equal("claude-sonnet-5.5", selection.Model);
            Assert.Equal(SelectionSource.ProjectFile, selection.ModelSource);
            return;
        }

        Assert.Equal(1, calls.Thrown);
        Assert.Equal(SelectionWarningKind.ProjectFileUnreadable, Assert.Single(selection.Warnings).Kind);
        Assert.Null(selection.Agent);
        Assert.Equal(SelectionSource.Default, selection.AgentSource);
        Assert.Null(selection.Model);
        Assert.Equal(SelectionSource.Default, selection.ModelSource);
    }

    [Fact]
    public async Task ARelativeDirectoryIsRefused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => ProjectFile.ReadAsync("repo", [], Ct));
    }

    /// <summary>
    /// A FIFO on Unix; a Unix domain socket file on Windows, which has no FIFOs. The socket is
    /// returned because disposing it deletes its file, so it must outlive the detection.
    /// </summary>
    private static Socket? CreateSpecialFile(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                socket.Bind(new UnixDomainSocketEndPoint(path));
                var listed = Directory.EnumerateFileSystemEntries(
                    Path.GetDirectoryName(path)!, "*", new EnumerationOptions { AttributesToSkip = 0 });
                Assert.Contains(path, listed);
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        using var mkfifo = Process.Start(new ProcessStartInfo("mkfifo") { ArgumentList = { path } })
            ?? throw new InvalidOperationException("mkfifo did not start.");
        mkfifo.WaitForExit();
        Assert.Equal(0, mkfifo.ExitCode);
        return null;
    }

    private static ProjectFile Parse(string json, List<SelectionWarning> warnings) =>
        ProjectFile.Parse(Encoding.UTF8.GetBytes(json), warnings);

    /// <summary>libc, except that one call fails to bind, as it does when the symbol is missing.</summary>
    private sealed class MissingSymbolCalls(string failingCall, string exception) : RegularFile.IUnixCalls
    {
        public int Thrown { get; private set; }

        public int Open(byte[] path, int flags) =>
            failingCall == "open" ? throw Fail() : RegularFile.LibcCalls.Instance.Open(path, flags);

        public int FStat(int fd, byte[] buffer, bool isMacOS) =>
            failingCall == "fstat" ? throw Fail() : RegularFile.LibcCalls.Instance.FStat(fd, buffer, isMacOS);

        private Exception Fail()
        {
            Thrown++;
            return exception switch
            {
                nameof(EntryPointNotFoundException) => new EntryPointNotFoundException("Unable to find an entry point."),
                nameof(DllNotFoundException) => new DllNotFoundException("Unable to load libc."),
                _ => new System.Runtime.InteropServices.MarshalDirectiveException("Cannot marshal."),
            };
        }
    }
}
