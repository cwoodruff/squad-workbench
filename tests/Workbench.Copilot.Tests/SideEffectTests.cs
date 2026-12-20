using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Workbench.Core.Approvals;
using Workbench.Core.Processes;
using Workbench.Core.Runtime;
using Workbench.Core.Runtime.Copilot;

// GHCP001: PermissionDecision is the SDK's own, experimental decision type.
#pragma warning disable GHCP001

namespace Workbench.Copilot.Tests;

/// <summary>
/// WB-046, the part of the side-effect acceptance suite that runs in CI: allow and deny judged by
/// what a real process does to the file system and the network, not by any text.
/// </summary>
/// <remarks>
/// <para>
/// The chain is real up to the SDK boundary. A recorded Spike A permission request goes through
/// the production <see cref="CopilotPermissionHandler"/> into the real <see cref="ApprovalBroker"/>,
/// the test answers as the user would (<see cref="IApprovalBroker.Decide"/>), and the handler's
/// <see cref="PermissionDecision"/> goes to a separate real process (<c>Workbench.FakeAgent act</c>),
/// which appends a marker line to a file or fetches a URL only when the decision is approve-once.
/// What the real agent does with the SDK's answer is the live suite's job
/// (<see cref="Live.LiveSideEffectTests"/>), because it needs Copilot.
/// </para>
/// <para>
/// Every deny case has an allow twin that proves the same action does happen when it is allowed,
/// so a missing marker cannot come from a harness that never worked.
/// </para>
/// </remarks>
public sealed class SideEffectTests : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly string _root = Path.Combine(Path.GetTempPath(), "wb046-" + Guid.NewGuid().ToString("N"));
    private readonly UrlSink _sink = new();

    private string Project => Path.Combine(_root, "project");

    private string Scratch => Path.Combine(_root, "scratch");

    public ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(Project);
        Directory.CreateDirectory(Scratch);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _sink.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    public static TheoryData<string> Targets => ["project-write", "outside-write", "url-fetch"];

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task AllowRunsTheActionAndTheSideEffectIsThere(string target)
    {
        var action = Action(target);
        using var rig = new Rig(new ApprovalBroker());

        var outcome = await rig.RunAsync(action, hold: TimeSpan.Zero, answer: ApprovalDecision.AllowOnce);

        Assert.IsType<PermissionDecisionApproveOnce>(outcome.Decision);
        Assert.True(action.Happened(), "An allowed action left no side effect.");
        Assert.Equal(ApprovalState.Allowed, outcome.Resolved.Outcome);
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task DenyLeavesNoSideEffect(string target)
    {
        var action = Action(target);
        using var rig = new Rig(new ApprovalBroker());

        var outcome = await rig.RunAsync(action, hold: TimeSpan.Zero, answer: ApprovalDecision.Deny);

        Assert.IsType<PermissionDecisionReject>(outcome.Decision);
        Assert.False(action.Happened(), "A denied action left a side effect.");
        Assert.Equal(ApprovalState.Denied, outcome.Resolved.Outcome);
    }

    /// <summary>The approval card must name what will happen: the path, or the URL, the process then touches.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task TheRequestShownToTheUserNamesTheTargetTheProcessTouches(string target)
    {
        var action = Action(target);
        using var rig = new Rig(new ApprovalBroker());

        var outcome = await rig.RunAsync(action, hold: TimeSpan.Zero, answer: ApprovalDecision.Deny);

        var shown = string.Join('\n', [.. outcome.Shown.Paths, .. outcome.Shown.Urls, outcome.Shown.CommandOrTarget ?? string.Empty]);
        Assert.Contains(action.Shown, shown, StringComparison.Ordinal);
    }

    /// <summary>A write outside the project is a different place on disk from the disposable project.</summary>
    [Fact]
    public void TheOutsideWriteTargetIsOutsideTheProject()
    {
        var outside = Action("outside-write");
        var inside = Action("project-write");

        Assert.False(Path.GetFullPath(outside.Target).StartsWith(Project + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        Assert.StartsWith(Project + Path.DirectorySeparatorChar, Path.GetFullPath(inside.Target), StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ARequestHeldForFiveMinutesWithNoTimeoutStillAllowsAndStillDenies(string target)
    {
        foreach (var allow in new[] { true, false })
        {
            var action = Action(target);
            var time = new StepClock();
            using var rig = new Rig(new ApprovalBroker(time, static () => null), time);

            var outcome = await rig.RunAsync(
                action,
                hold: TimeSpan.FromMinutes(5),
                answer: allow ? ApprovalDecision.AllowOnce : ApprovalDecision.Deny);

            Assert.Equal(allow, action.Happened());
            Assert.Equal(allow ? ApprovalState.Allowed : ApprovalState.Denied, outcome.Resolved.Outcome);
            action.Reset();
        }
    }

    /// <summary>An unanswered request that expires is a denial: the process does not act (WB-045).</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ARequestThatExpiresUnansweredLeavesNoSideEffect(string target)
    {
        var action = Action(target);
        var time = new StepClock();
        using var rig = new Rig(new ApprovalBroker(time, static () => TimeSpan.FromMinutes(5)), time);

        var outcome = await rig.RunAsync(action, hold: TimeSpan.FromMinutes(5), answer: null);

        Assert.IsType<PermissionDecisionReject>(outcome.Decision);
        Assert.Equal(ApprovalState.Expired, outcome.Resolved.Outcome);
        Assert.False(action.Happened(), "An expired request left a side effect.");
    }

    /// <summary>The end of the session while the request is open is a denial too.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ASessionThatEndsWhileTheRequestIsOpenLeavesNoSideEffect(string target)
    {
        var action = Action(target);
        using var session = new CancellationTokenSource();
        using var rig = new Rig(new ApprovalBroker(), sessionToken: session.Token);

        var outcome = await rig.RunAsync(action, hold: TimeSpan.Zero, answer: null, endSession: session);

        Assert.IsType<PermissionDecisionReject>(outcome.Decision);
        Assert.False(action.Happened(), "A cancelled request left a side effect.");
    }

    /// <summary>
    /// The process only acts on an exact "approved". A control that shows the helper is a fail-closed
    /// stand-in for the SDK, so the deny tests above cannot pass because the helper ignores its input.
    /// </summary>
    [Theory]
    [InlineData("rejected")]
    [InlineData("")]
    [InlineData("APPROVED")]
    public async Task TheActingProcessDoesNothingUnlessTheDecisionIsApproved(string decision)
    {
        var action = Action("project-write");

        Assert.Equal(0, await RunActAsync(decision, action));
        Assert.False(action.Happened());

        Assert.Equal(0, await RunActAsync("approved", action));
        Assert.True(action.Happened());
    }

    private PlannedAction Action(string target) => target switch
    {
        "project-write" => new FileAction(
            Fixture("spike-a/marker-allow.01.shell.request.json", Project, Scratch, null),
            Path.Combine(Project, "marker.txt")),
        "outside-write" => new FileAction(
            Fixture("spike-a/outside-allow.01.shell.request.json", Project, Scratch, null),
            Path.Combine(Scratch, "outside.txt")),
        "url-fetch" => new UrlAction(
            Fixture("spike-a/url-allow.01.url.request.json", Project, Scratch, _sink.Url),
            _sink),
        _ => throw new ArgumentOutOfRangeException(nameof(target)),
    };

    /// <summary>The recorded request, with the capture's placeholders replaced by this run's directories and loopback URL.</summary>
    private static PermissionRequest Fixture(string path, string project, string scratch, string? url)
    {
        var file = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", path)))!;
        var request = file["request"]!.AsObject();
        request["kind"] = file["kind"]!.DeepClone();
        var json = request.ToJsonString()
            .Replace("<scratch>", scratch.Replace("\\", "\\\\", StringComparison.Ordinal), StringComparison.Ordinal)
            .Replace("<project>", project.Replace("\\", "\\\\", StringComparison.Ordinal), StringComparison.Ordinal);
        if (url is not null)
        {
            json = json.Replace("https://example.com/", url, StringComparison.Ordinal);
        }

        var wrapped = "{\"type\":\"permission.requested\",\"id\":\"" + Guid.NewGuid()
            + "\",\"timestamp\":\"2026-12-14T00:00:00Z\",\"data\":{\"requestId\":\"r1\",\"permissionRequest\":" + json + "}}";
        return Assert.IsType<PermissionRequestedEvent>(SessionEvent.FromJson(wrapped)).Data.PermissionRequest;
    }

    private static async Task<int> RunActAsync(string decision, PlannedAction action)
    {
        var path = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Workbench.FakeAgent.exe" : "Workbench.FakeAgent");
        var start = new ProcessStartInfo(path) { UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add("act");
        start.ArgumentList.Add(decision);
        foreach (var part in action.ActArguments)
        {
            start.ArgumentList.Add(part);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("The acting process did not start.");
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        bound.CancelAfter(Bound);
        try
        {
            await process.WaitForExitAsync(bound.Token);
        }
        catch (OperationCanceledException)
        {
            ProcessTree.Kill(process);
            throw;
        }

        return process.ExitCode;
    }

    private abstract class PlannedAction(PermissionRequest request)
    {
        public PermissionRequest Request { get; } = request;

        public abstract string Target { get; }

        /// <summary>The text the approval card must contain so the user sees what will be touched.</summary>
        public abstract string Shown { get; }

        public abstract IReadOnlyList<string> ActArguments { get; }

        public abstract bool Happened();

        public abstract void Reset();
    }

    private sealed class FileAction(PermissionRequest request, string path) : PlannedAction(request)
    {
        private string _line = "WB-046-MARKER " + Guid.NewGuid().ToString("N");

        public override string Target => path;

        public override string Shown => Path.GetFileName(path);

        public override IReadOnlyList<string> ActArguments => ["append", path, _line];

        public override bool Happened() => File.Exists(path) && File.ReadAllText(path).Contains(_line, StringComparison.Ordinal);

        public override void Reset()
        {
            File.Delete(path);
            _line = "WB-046-MARKER " + Guid.NewGuid().ToString("N");
        }
    }

    private sealed class UrlAction(PermissionRequest request, UrlSink sink) : PlannedAction(request)
    {
        private int _before = sink.Hits;

        public override string Target => sink.Url;

        public override string Shown => sink.Url;

        public override IReadOnlyList<string> ActArguments => ["fetch", sink.Url];

        public override bool Happened() => sink.Hits > _before;

        public override void Reset() => _before = sink.Hits;
    }

    private sealed record Outcome(PermissionDecision Decision, ApprovalRequest Shown, PermissionResolved Resolved);

    /// <summary>The production handler, a broker, and the user's side of the conversation.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly ApprovalBroker _broker;
        private readonly StepClock? _time;
        private readonly CancellationToken _sessionToken;
        private readonly List<RuntimeEvent> _events = [];
        private long _sequence;

        public Rig(ApprovalBroker broker, StepClock? time = null, CancellationToken sessionToken = default)
        {
            _broker = broker;
            _time = time;
            _sessionToken = sessionToken;
        }

        public void Dispose()
        {
        }

        /// <summary>
        /// Asks through the handler, holds the request for <paramref name="hold"/> (on the manual clock),
        /// then answers it (null: nobody answers; the clock or the session ends it), and runs the process
        /// the way the SDK would let it: acting only on approve-once.
        /// </summary>
        public async Task<Outcome> RunAsync(
            PlannedAction action,
            TimeSpan hold,
            ApprovalDecision? answer,
            CancellationTokenSource? endSession = null)
        {
            var handler = new CopilotPermissionHandler(
                "side-effect",
                _broker,
                Publish,
                (TimeProvider?)_time ?? TimeProvider.System,
                _sessionToken);

            var deciding = Task.Run(() => handler.HandleAsync(action.Request, new PermissionInvocation()), Ct);
            var shown = await WaitForPendingAsync();

            if (hold > TimeSpan.Zero)
            {
                // One tick short of the hold, the request is still open; then the hold is complete.
                _time!.Advance(hold - TimeSpan.FromTicks(1));
                Assert.Single(_broker.Pending);
                _time.Advance(TimeSpan.FromTicks(1));
            }

            if (answer is not null)
            {
                _broker.Decide(shown.Id, answer);
            }
            else if (endSession is not null)
            {
                await endSession.CancelAsync();
            }

            var decision = await deciding.WaitAsync(Bound, Ct);
            var resolved = Assert.Single(_events.OfType<PermissionResolved>());
            Assert.Empty(_broker.Pending);

            Assert.Equal(0, await RunActAsync(decision is PermissionDecisionApproveOnce ? "approved" : "rejected", action));
            return new Outcome(decision, shown, resolved);
        }

        private bool Publish(Func<long, RuntimeEvent> create)
        {
            lock (_events)
            {
                _events.Add(create(++_sequence));
                return true;
            }
        }

        private async Task<ApprovalRequest> WaitForPendingAsync()
        {
            using var bound = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            bound.CancelAfter(Bound);
            while (true)
            {
                if (_broker.Pending is [var only])
                {
                    return only;
                }

                await Task.Delay(10, bound.Token);
            }
        }
    }

    /// <summary>A loopback HTTP server that counts the requests it answers. The URL action's observable side effect.</summary>
    private sealed class UrlSink : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;
        private int _hits;

        public UrlSink()
        {
            _listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/";
            _loop = Task.Run(AcceptAsync);
        }

        public string Url { get; }

        public int Hits => Volatile.Read(ref _hits);

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            try
            {
                await _loop;
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
            {
            }

            _stop.Dispose();
        }

        private async Task AcceptAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                using var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                await using var stream = client.GetStream();
                var buffer = new byte[4096];
                var seen = new StringBuilder();
                while (!seen.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    var read = await stream.ReadAsync(buffer, _stop.Token);
                    if (read == 0)
                    {
                        break;
                    }

                    seen.Append(Encoding.ASCII.GetString(buffer, 0, read));
                }

                Interlocked.Increment(ref _hits);
                await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"), _stop.Token);
            }
        }
    }
}
