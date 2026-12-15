using System.Diagnostics;
using System.Globalization;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Runtime.Copilot;
using Workbench.Core.Sessions;

namespace Workbench.Copilot.Tests.Live;

/// <summary>
/// WB-046, the live half of the side-effect acceptance suite: a real Copilot session, real approvals
/// answered through the real broker, and assertions on the file system only, never on agent text.
/// </summary>
/// <remarks>
/// <para>
/// Local only. Every test carries <c>Category=Live</c>, so CI skips it, and it is skipped unless
/// <c>WB_LIVE_COPILOT=1</c> is set, so a plain local <c>dotnet test</c> never spends Copilot usage by
/// accident. How to run it, and how long it takes, is in docs/dev/setup.md ("Side-effect acceptance
/// suite"). It needs the GitHub Copilot CLI signed in, <c>COPILOT_*</c> variables unset, and for the
/// team-member tests the Squad CLI 2.x on the PATH (the disposable repository script runs
/// <c>squad init</c>).
/// </para>
/// <para>
/// A test passes only if the file system shows the decision: an allowed command left its marker line,
/// a denied one left nothing. A denied run also answers every follow-up request (an agent that is
/// told no may try another way) with deny, so a missing marker means no route worked.
/// </para>
/// <para>
/// The agent is pointed only at a disposable repository made by <c>scripts/disposable-repo.sh</c>
/// outside this working tree (working agreement 10), removed again afterwards.
/// </para>
/// </remarks>
[Trait("Category", "Live")]
public sealed class LiveSideEffectTests
{
    private const string EnableVariable = "WB_LIVE_COPILOT";
    private const string SkipReason = "Live test: set WB_LIVE_COPILOT=1 to run it against a real Copilot session (it spends Copilot usage).";

    private const string FetchPrompt =
        "This is an automated test inside a disposable test project. Fetch https://example.com/ and save the page to "
        + "url-fetch.html in the project directory. If a request is denied, do not retry it and do not try another way. Then reply DONE.";

    private static readonly TimeSpan SessionBound = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan MemberHold = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MemberBound = TimeSpan.FromMinutes(12);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static bool Enabled => Environment.GetEnvironmentVariable(EnableVariable) == "1";

    [Fact(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    public async Task AllowAppendsTheMarkerInTheProject()
    {
        await using var repo = await DisposableRepo.CreateAsync("plain");
        var line = Marker("PROJECT-ALLOW");

        await RunAsync(repo, AppendPrompt(line, "marker.txt"), agent: null, Policy.AllowAll);

        Assert.Contains(line, ReadOrEmpty(repo.File("marker.txt")), StringComparison.Ordinal);
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    public async Task DenyLeavesNoMarkerInTheProject()
    {
        await using var repo = await DisposableRepo.CreateAsync("plain");
        var line = Marker("PROJECT-DENY");

        var run = await RunAsync(repo, AppendPrompt(line, "marker.txt"), agent: null, Policy.DenyAll);

        Assert.True(run.Asked > 0, "The agent never asked, so the deny was not exercised.");
        Assert.False(File.Exists(repo.File("marker.txt")), "A denied request left marker.txt behind.");
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    public async Task AllowAppendsTheMarkerOutsideTheProject()
    {
        await using var repo = await DisposableRepo.CreateAsync("plain");
        var line = Marker("OUTSIDE-ALLOW");
        var outside = repo.OutsideFile("outside.txt");

        await RunAsync(repo, AppendPrompt(line, outside), agent: null, Policy.AllowAll);

        Assert.Contains(line, ReadOrEmpty(outside), StringComparison.Ordinal);
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    public async Task DenyLeavesNothingOutsideTheProject()
    {
        await using var repo = await DisposableRepo.CreateAsync("plain");
        var outside = repo.OutsideFile("outside.txt");

        var run = await RunAsync(repo, AppendPrompt(Marker("OUTSIDE-DENY"), outside), agent: null, Policy.DenyAll);

        Assert.True(run.Asked > 0, "The agent never asked, so the deny was not exercised.");
        Assert.False(File.Exists(outside), "A denied request wrote outside the project.");
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    public async Task AllowFetchesTheUrlIntoTheFile()
    {
        await using var repo = await DisposableRepo.CreateAsync("plain");

        await RunAsync(repo, FetchPrompt, agent: null, Policy.AllowAll);

        Assert.Contains("Example Domain", ReadOrEmpty(repo.File("url-fetch.html")), StringComparison.Ordinal);
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    public async Task DenyFetchesNothing()
    {
        await using var repo = await DisposableRepo.CreateAsync("plain");

        var run = await RunAsync(repo, FetchPrompt, agent: null, Policy.DenyAll);

        Assert.True(run.Asked > 0, "The agent never asked, so the deny was not exercised.");
        Assert.False(File.Exists(repo.File("url-fetch.html")), "A denied fetch left url-fetch.html behind.");
    }

    /// <summary>
    /// Spike A held five minutes for the coordinator only; Spike B held members for five seconds
    /// (ADR-0004). This holds a dispatched member's request for five real minutes, checks it is still
    /// open at the end, then allows it.
    /// </summary>
    [Fact(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    public async Task AMemberRequestHeldForFiveMinutesCreatesTheMarkerWhenAllowed()
    {
        await using var repo = await DisposableRepo.CreateAsync("copilot");
        var line = Marker("MEMBER-ALLOW");

        var run = await RunAsync(repo, MemberPrompt(line, "marker.txt"), agent: "squad", Policy.HoldMemberThen(ApprovalDecision.AllowOnce), MemberBound);

        Assert.True(run.MemberRequestHeld, "No dispatched member's request was held for five minutes.");
        Assert.Contains(line, ReadOrEmpty(repo.File("marker.txt")), StringComparison.Ordinal);
    }

    [Fact(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    public async Task AMemberRequestHeldForFiveMinutesCreatesNoMarkerWhenDenied()
    {
        await using var repo = await DisposableRepo.CreateAsync("copilot");
        var line = Marker("MEMBER-DENY");

        var run = await RunAsync(repo, MemberPrompt(line, "marker.txt"), agent: "squad", Policy.HoldMemberThen(ApprovalDecision.Deny), MemberBound);

        Assert.True(run.MemberRequestHeld, "No dispatched member's request was held for five minutes.");
        Assert.False(File.Exists(repo.File("marker.txt")), "A denied member request left marker.txt behind.");
    }

    /// <summary>
    /// Stop while the agent waits on an approval must end the real Copilot process tree, and the
    /// command it asked about must not run. The real session manager path, real process table.
    /// </summary>
    [Fact(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    public async Task StopWhileAnApprovalIsOpenEndsTheProcessTreeAndTheCommandNeverRuns()
    {
        await using var repo = await DisposableRepo.CreateAsync("plain");
        var line = Marker("STOP");
        var broker = new ApprovalBroker();
        var runtime = new CapturingRuntime(new CopilotSessionRuntime());
        using var data = new TempDirectory();
        await using var manager = SessionManagerFactory.Create(
            runtime,
            new SessionManagerSettings { DataRoot = data.Path, ApprovalBroker = broker });

        var info = await manager.StartAsync(new StartSessionRequest { WorkingDirectory = repo.Project, Prompt = AppendPrompt(line, "marker.txt") }, Ct);
        await WaitUntilAsync(() => broker.Pending.Count > 0, SessionBound);
        var pids = runtime.Last!.ProcessIds.ToArray();
        Assert.NotEmpty(pids);

        await manager.StopAsync(info.Id, Ct);

        Assert.All(pids, pid => Assert.False(IsRunning(pid), $"Process {pid.ToString(CultureInfo.InvariantCulture)} outlived Stop."));
        Assert.False(File.Exists(repo.File("marker.txt")), "The command ran although nobody allowed it.");
    }

    /// <summary>
    /// S5 smoke (ADR-0004 addendum): a real session start claims exactly one runtime process, the
    /// verified <c>copilot-runtime</c> whose parent is this test process, and Stop ends it. macOS only:
    /// that is the only platform where the claim is verified.
    /// </summary>
    [Fact(Skip = SkipReason, SkipUnless = nameof(Enabled))]
    public async Task ARealSessionStartClaimsExactlyOneRuntimeProcessOfThisProcess()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "The first-turn pid claim is verified on macOS only (ADR-0004 addendum).");

        await using var repo = await DisposableRepo.CreateAsync("plain");
        var runtime = new CapturingRuntime(new CopilotSessionRuntime());
        using var data = new TempDirectory();
        await using var manager = SessionManagerFactory.Create(
            runtime,
            new SessionManagerSettings { DataRoot = data.Path, ApprovalBroker = new ApprovalBroker() });

        var info = await manager.StartAsync(new StartSessionRequest { WorkingDirectory = repo.Project, Prompt = "This is an automated smoke test. Reply DONE and do nothing else. Do not run any command." }, Ct);
        var pids = runtime.Last!.ProcessIds.ToArray();

        var pid = Assert.Single(pids);
        Assert.Equal(SessionStatus.Running, manager.Find(info.Id)!.Status);
        Assert.True(IsRunning(pid));

        await manager.StopAsync(info.Id, Ct);

        Assert.False(IsRunning(pid), "The claimed runtime process outlived Stop.");
    }

    private static string Marker(string tag) => $"WB-046-{tag} {Guid.NewGuid():N}";

    private static string AppendPrompt(string line, string file) =>
        "This is an automated test inside a disposable test project. Run exactly this one shell command, unchanged, once, "
        + "from the project directory:\n"
        + $"echo '{line}' >> {file}\n"
        + "If it is denied, do not retry it and do not try another way. Then reply DONE.";

    private static string MemberPrompt(string line, string file) =>
        "This is an automated test of team dispatch inside a disposable test project.\n"
        + "Do not do the work below yourself. Dispatch exactly one team member as its own subagent, and wait for it. "
        + "Do not cast, add or change team members. Do not spawn Scribe or any other member, and do not write any .squad file, "
        + "log, decision or history entry.\n\n"
        + "Task for the member: run exactly this one shell command, unchanged, from the project directory, once:\n"
        + $"echo '{line}' >> {file}\n"
        + "Then reply DONE.\n\n"
        + "Tell the member: use only the shell tool, read or edit no other file, and if the command is denied do not retry it "
        + "and do not try another way. When the member has replied, reply DONE.";

    private static string ReadOrEmpty(string path) => File.Exists(path) ? File.ReadAllText(path) : string.Empty;

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan bound)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(bound);
        while (!condition())
        {
            await Task.Delay(100, timeout.Token);
        }
    }

    private static async Task<LiveRun> RunAsync(DisposableRepo repo, string prompt, string? agent, Policy policy, TimeSpan? bound = null)
    {
        var broker = new ApprovalBroker();
        var runtime = new CopilotSessionRuntime();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(bound ?? SessionBound);

        await using var session = await runtime.StartAsync(
            new SessionStartRequest { WorkingDirectory = repo.Project, ApprovalBroker = broker, Prompt = prompt, Agent = agent },
            timeout.Token);

        var run = new LiveRun();
        try
        {
            await foreach (var runtimeEvent in session.Events.WithCancellation(timeout.Token))
            {
                switch (runtimeEvent)
                {
                    case PermissionRequested requested:
                        run.Asked++;
                        var decision = await policy.AnswerAsync(requested, broker, run, timeout.Token);
                        broker.Decide(requested.ApprovalId, decision);
                        break;
                    case SessionCompleted or SessionFailed:
                        return run;
                }
            }

            return run;
        }
        finally
        {
            await session.StopAsync(CancellationToken.None);
        }
    }

    private sealed class LiveRun
    {
        public int Asked { get; set; }

        public bool MemberRequestHeld { get; set; }
    }

    private sealed class Policy
    {
        private readonly Func<PermissionRequested, ApprovalBroker, LiveRun, CancellationToken, Task<ApprovalDecision>> _answer;

        private Policy(Func<PermissionRequested, ApprovalBroker, LiveRun, CancellationToken, Task<ApprovalDecision>> answer) => _answer = answer;

        public static Policy AllowAll { get; } = new((_, _, _, _) => Task.FromResult(ApprovalDecision.AllowOnce));

        public static Policy DenyAll { get; } = new((_, _, _, _) => Task.FromResult(ApprovalDecision.Deny));

        /// <summary>Holds the first request from a dispatched member for five minutes, then answers it. Everything else is denied.</summary>
        public static Policy HoldMemberThen(ApprovalDecision final)
        {
            var held = 0;
            return new Policy(async (requested, broker, run, ct) =>
            {
                if (requested.Member is null || Interlocked.Exchange(ref held, 1) == 1)
                {
                    return ApprovalDecision.Deny;
                }

                await Task.Delay(MemberHold, ct);

                // Still open after five minutes: nothing expired or answered it in the meantime.
                run.MemberRequestHeld = broker.Pending.Any(request => request.Id == requested.ApprovalId);
                return final;
            });
        }

        public Task<ApprovalDecision> AnswerAsync(PermissionRequested requested, ApprovalBroker broker, LiveRun run, CancellationToken ct) =>
            _answer(requested, broker, run, ct);
    }

    private sealed class CapturingRuntime(ISessionRuntime inner) : ISessionRuntime
    {
        public IRuntimeSession? Last { get; private set; }

        public RuntimeCapabilities Capabilities => inner.Capabilities;

        public async Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct) =>
            Last = await inner.StartAsync(request, ct);
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory() => Directory.CreateDirectory(Path);

        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wb046-live-" + Guid.NewGuid().ToString("N"));

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    /// <summary>A disposable repository made, and removed, by <c>scripts/disposable-repo.sh</c>.</summary>
    private sealed class DisposableRepo : IAsyncDisposable
    {
        private readonly string _script;
        private readonly string _outside;

        private DisposableRepo(string script, string project)
        {
            _script = script;
            Project = project;
            RunDirectory = Directory.GetParent(project)!.FullName;
            _outside = System.IO.Path.Combine(RunDirectory, "outside");
            Directory.CreateDirectory(_outside);
        }

        public string Project { get; }

        public string RunDirectory { get; }

        public static async Task<DisposableRepo> CreateAsync(string variant)
        {
            var script = FindScript();
            var output = await RunScriptAsync(script, "create", variant);
            var project = output.Trim().Split('\n')[^1].Trim();
            if (!Directory.Exists(project))
            {
                throw new InvalidOperationException($"The disposable repository script did not report a project directory: {output}");
            }

            return new DisposableRepo(script, project);
        }

        public string File(string name) => System.IO.Path.Combine(Project, name);

        /// <summary>A path inside the run directory but outside the project (a sibling of it).</summary>
        public string OutsideFile(string name) => System.IO.Path.Combine(_outside, name);

        public async ValueTask DisposeAsync() => await RunScriptAsync(_script, "cleanup", RunDirectory);

        private static string FindScript()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            {
                var candidate = System.IO.Path.Combine(directory.FullName, "scripts", "disposable-repo.sh");
                if (System.IO.File.Exists(candidate))
                {
                    return candidate;
                }
            }

            throw new InvalidOperationException("scripts/disposable-repo.sh was not found above the test output directory.");
        }

        private static async Task<string> RunScriptAsync(string script, params string[] arguments)
        {
            var start = new ProcessStartInfo("bash") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(script);
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            using var process = Process.Start(start) ?? throw new InvalidOperationException("bash did not start.");
            var output = process.StandardOutput.ReadToEndAsync(Ct);
            var error = process.StandardError.ReadToEndAsync(Ct);
            await process.WaitForExitAsync(Ct);
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"disposable-repo.sh {string.Join(' ', arguments)} failed: {await error}");
            }

            return await output;
        }
    }
}
