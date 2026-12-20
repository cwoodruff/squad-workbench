using System.Collections.Frozen;
using System.Threading.Channels;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Squad.Agents.AI;
using Workbench.Core.Approvals;
using Workbench.Core.Journal;
using Workbench.Core.Processes;
using Workbench.Core.Sessions;

// GHCP001: the SDK marks PermissionDecision experimental; it is the only way to answer OnPermissionRequest. 1.0.29 is pinned (ADR-0004).
#pragma warning disable GHCP001

namespace Workbench.Core.Runtime.Copilot;

/// <summary>
/// The Copilot adapter behind <see cref="ISessionRuntime"/> (WB-024, ADR-0004): Squad.Agents.AI over
/// GitHub.Copilot.SDK, started only from the verified bundled runtime, with a permission handler
/// that never allows by default. This is the only place in Core that uses the SDK (NFR-08).
/// </summary>
public sealed class CopilotSessionRuntime : ISessionRuntime
{
    // Verified by ADR-0004 and the recorded spikes. Everything not listed is unsupported until a
    // spike proves it: model, mode and steering have no verified path, and approvals are verified
    // for shell and url only (WB-036 widens the set).
    private static readonly RuntimeCapabilities Supported = new()
    {
        Approvals = true,
        VerifiedPermissionKinds = new[] { PermissionKind.Shell, PermissionKind.Url }.ToFrozenSet(),
        LiteralCommand = true,
        ResolvedPaths = false,
        HandlerCancellation = false,
        Steering = false,
        ModelSelection = false,
        ModeSelection = false,
        MemberAttribution = MemberAttribution.Partial,
        ProcessIds = false,
    };

    private readonly ILoggerFactory _loggers;
    private readonly TimeProvider _time;
    private readonly RuntimeLaunchCheck _check;
    private readonly Func<IEnumerable<string>>? _environmentNames;
    private readonly RuntimeSeams _seams;

    public CopilotSessionRuntime(ILoggerFactory? loggers = null, TimeProvider? time = null)
        : this(new RuntimeLaunchCheck(), loggers, time, null)
    {
    }

    internal CopilotSessionRuntime(
        RuntimeLaunchCheck check,
        ILoggerFactory? loggers,
        TimeProvider? time,
        Func<IEnumerable<string>>? environmentNames,
        RuntimeSeams? seams = null)
    {
        ArgumentNullException.ThrowIfNull(check);

        _check = check;
        _loggers = loggers ?? NullLoggerFactory.Instance;
        _time = time ?? TimeProvider.System;
        _environmentNames = environmentNames;
        _seams = seams ?? RuntimeSeams.Real;
    }

    // Process ids are claimed by parentage (S5), so they exist only where a parent can be read.
    public RuntimeCapabilities Capabilities => Supported with { ProcessIds = _seams.ParentPidReadable };

    public async Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Model is not null)
        {
            throw new RuntimeStartException("The Copilot adapter does not support choosing a model (ADR-0004: unsupported until proven).");
        }

        // Fail closed (S5): a runtime whose process cannot be claimed could not be stopped, so it is not started.
        if (!_seams.ParentPidReadable)
        {
            throw new RuntimeStartException("The Copilot runtime was not started: its process id cannot be claimed on this platform (ADR-0004: verified on macOS only; WB-036).");
        }

        // ADR-0004 requirement 2: verify the folder the SDK starts from, before every start.
        var executable = _seams.VerifyExecutable?.Invoke() ?? _check.Verify();

        var session = new CopilotRuntimeSession(request, _loggers.CreateLogger<CopilotRuntimeSession>(), _time);
        try
        {
            await session.OpenAsync(_loggers, _environmentNames, executable, _seams, ct).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}

/// <summary>
/// What a test replaces to run the real start sequence without the real runtime: the process
/// table, the agent, the claim time-box and the platform. Production uses <see cref="Real"/>.
/// </summary>
internal sealed record RuntimeSeams
{
    public static RuntimeSeams Real { get; } = new();

    public bool ParentPidReadable { get; init; } = RuntimeProcessDiscovery.ParentPidReadable;

    public Func<string>? VerifyExecutable { get; init; }

    public Func<string, Func<IReadOnlyList<RuntimeProcess>>>? Snapshot { get; init; }

    public IProcessTable Table { get; init; } = new SystemProcessTable();

    public int OwnPid { get; init; } = Environment.ProcessId;

    public TimeSpan ClaimWait { get; init; } = TimeSpan.FromSeconds(5);

    public CleanupLimits Cleanup { get; init; } = CleanupLimits.Default;

    public CopilotAgentHostFactory? Hosts { get; init; }
}

/// <summary>The agent the session drives. The real one is Squad.Agents.AI over the SDK; a test supplies a fake.</summary>
internal interface ICopilotAgentHost : IAsyncDisposable
{
    /// <summary>Prepares the session. Does not start the runtime: the SDK starts it on the first turn (S5).</summary>
    public Task CreateSessionAsync(CancellationToken ct);

    /// <summary>Runs one turn and returns when it ends. Content arrives through the event callback.</summary>
    public Task RunTurnAsync(string input, CancellationToken ct);
}

internal sealed record CopilotHostSetup(
    string WorkingDirectory,
    string? Agent,
    Func<GitHub.Copilot.PermissionRequest, GitHub.Copilot.PermissionInvocation, Task<GitHub.Copilot.Rpc.PermissionDecision>> PermissionHandler,
    Action<GitHub.Copilot.SessionEvent> OnEvent,
    ILoggerFactory Loggers,
    Func<IEnumerable<string>>? EnvironmentNames);

internal delegate ICopilotAgentHost CopilotAgentHostFactory(CopilotHostSetup setup);

internal sealed class SquadAgentHost : ICopilotAgentHost
{
    private readonly SquadAgent _agent;
    private AgentSession? _session;

    public SquadAgentHost(CopilotHostSetup setup)
    {
        var checkedClient = false;
        var options = CopilotAgentOptions.Create(
            setup.WorkingDirectory,
            setup.Agent,
            setup.PermissionHandler,
            setup.OnEvent,
            setup.EnvironmentNames,
            () => checkedClient = true);

        _agent = new SquadAgent(setup.WorkingDirectory, options, setup.Loggers);
        if (!checkedClient)
        {
            throw new RuntimeStartException("The Copilot runtime was not started: the launch check did not run.");
        }
    }

    public async Task CreateSessionAsync(CancellationToken ct) =>
        _session = await _agent.CreateSessionAsync(ct).ConfigureAwait(false);

    public async Task RunTurnAsync(string input, CancellationToken ct)
    {
        await foreach (var _ in _agent.RunStreamingAsync(input, _session, cancellationToken: ct).ConfigureAwait(false))
        {
            // Content arrives through OnEvent; the stream only drives the turn.
        }
    }

    // The session ends the claimed runtime tree with ProcessTree.Kill before it calls this (#240):
    // the SDK's own dispose calls Process.Kill(entireProcessTree: true), which stops the tree first on macOS.
    public ValueTask DisposeAsync() => _agent.DisposeAsync();
}

internal sealed class CopilotRuntimeSession : IRuntimeSession
{
    private readonly SessionStartRequest _request;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly CopilotEventTranslator _translator;
    private readonly Channel<RuntimeEvent> _events = Channel.CreateUnbounded<RuntimeEvent>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _turns = new(1, 1);
    private readonly object _gate = new();
    private readonly TaskCompletionSource<bool> _claim = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ICopilotAgentHost? _host;
    private bool _ready;
    private IReadOnlyCollection<int> _processIds = [];
    private IProcessTable? _table;
    private IReadOnlyList<ProcessRecord> _claimed = [];
    private Task _lastTurn = Task.CompletedTask;
    private long _sequence;
    private int _stopped;

    public CopilotRuntimeSession(SessionStartRequest request, ILogger logger, TimeProvider time)
    {
        _request = request;
        _logger = logger;
        _time = time;
        _translator = new CopilotEventTranslator(logger);
        SessionId = Guid.NewGuid().ToString("N");
    }

    public string SessionId { get; }

    public IAsyncEnumerable<RuntimeEvent> Events => _events.Reader.ReadAllAsync();

    public IReadOnlyCollection<int> ProcessIds => _processIds;

    public AgentResolution Agent => AgentResolution.From(_request.Agent, _translator.EffectiveAgent);

    /// <summary>
    /// Starts the session (S5, ADR-0004 "Process ids"). The SDK starts its runtime lazily, on the
    /// first turn, so the order is: install the deny-by-default handler, prepare the session, send
    /// the user's first prompt without waiting for it to end, then claim the one runtime process that
    /// appears (verified path, parent is this process). Approvals raised before the claim are held.
    /// </summary>
    public async Task OpenAsync(
        ILoggerFactory loggers,
        Func<IEnumerable<string>>? environmentNames,
        string executable,
        RuntimeSeams seams,
        CancellationToken ct)
    {
        var handler = new CopilotPermissionHandler(SessionId, _request.ApprovalBroker, Publish, _time, _lifetime.Token, _claim.Task);
        var setup = new CopilotHostSetup(_request.WorkingDirectory, _request.Agent, handler.HandleAsync, OnSdkEvent, loggers, environmentNames);
        _host = (seams.Hosts ?? (s => new SquadAgentHost(s)))(setup);
        await _host.CreateSessionAsync(ct).ConfigureAwait(false);
        _ready = true;

        _processIds = await RuntimeProcessDiscovery.StartAndClaimAsync(
            (seams.Snapshot ?? (path => () => RuntimeProcessDiscovery.Snapshot(path)))(executable),
            seams.OwnPid,
            () => Task.FromResult(QueueTurn(_request.Prompt)),
            AbandonAsync,
            seams.Table,
            seams.ClaimWait,
            ct,
            seams.Cleanup,
            _logger).ConfigureAwait(false);

        // Identified now, while they run, so a process id reused after the runtime exits is never ended (#240).
        _table = seams.Table;
        Volatile.Write(ref _claimed, [.. _processIds.Select(seams.Table.Capture).OfType<ProcessRecord>()]);
        _claim.TrySetResult(true);
    }

    // The start failed or was stopped before the claim: held approvals are rejected, then the agent is disposed.
    private async Task AbandonAsync()
    {
        _claim.TrySetResult(false);
        Interlocked.Exchange(ref _stopped, 1);
        await _lifetime.CancelAsync().ConfigureAwait(false);
        await ShutDownAsync().ConfigureAwait(false);
    }

    public Task SendAsync(string input, CancellationToken ct)
    {
        QueueTurn(input);
        return Task.CompletedTask;
    }

    // Queues a turn behind the previous one and returns it. The first turn is where the SDK spawns its
    // runtime, so the start's abandon path waits for this task to settle before it sweeps (#187).
    private Task QueueTurn(string input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (Volatile.Read(ref _stopped) != 0 || _host is null || !_ready)
        {
            throw new InvalidOperationException("The session has stopped.");
        }

        lock (_gate)
        {
            _lastTurn = RunTurnAsync(_lastTurn, input);
            return _lastTurn;
        }
    }

    public async Task StopAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        await _lifetime.CancelAsync().ConfigureAwait(false);
        await ShutDownAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        Interlocked.Exchange(ref _stopped, 1);
        await _lifetime.CancelAsync().ConfigureAwait(false);
        await ShutDownAsync().ConfigureAwait(false);
        _lifetime.Dispose();
    }

    private async Task ShutDownAsync()
    {
        _claim.TrySetResult(false);
        if (Interlocked.Exchange(ref _host, null) is { } agent)
        {
            EndClaimedTree();
            try
            {
                // The claimed tree is already gone, so the SDK's Kill(entireProcessTree: true) finds nothing left to stop (#240).
                await agent.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                CopilotLog.DisposeFailed(_logger, exception.GetType().Name, null);
            }
        }

        _events.Writer.TryComplete();
    }

    /// <summary>
    /// Ends the claimed runtime and everything under it with <see cref="ProcessTree.Kill"/>, before
    /// the SDK client is disposed (#240). The SDK's dispose calls <c>Process.Kill(entireProcessTree: true)</c>,
    /// which on macOS stops the whole tree before it kills the root, and a stopped child left in our
    /// process group can make the kernel hang up the app (#233). Once the tree is gone, that call has
    /// nothing left to stop. A kill that fails is logged and the dispose still runs: the session
    /// stopper confirms the processes are gone and kills again.
    /// </summary>
    private void EndClaimedTree()
    {
        var claimed = Interlocked.Exchange(ref _claimed, []);
        var table = _table;
        if (table is null)
        {
            return;
        }

        foreach (var record in claimed)
        {
            try
            {
                table.KillTree(record);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                CopilotLog.ClaimedKillFailed(_logger, record.Pid, exception.GetType().Name, null);
            }
        }
    }

    private async Task RunTurnAsync(Task previous, string input)
    {
        try
        {
            await previous.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A failed earlier turn was already reported as SessionFailed.
        }

        await _turns.WaitAsync(_lifetime.Token).ConfigureAwait(false);
        try
        {
            await _host!.RunTurnAsync(input, _lifetime.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            CopilotLog.TurnFailed(_logger, exception.GetType().Name, null);
            Publish(seq => new SessionFailed
            {
                Sequence = seq,
                Timestamp = _time.GetUtcNow(),
                Reason = "The Copilot runtime failed while running the turn (" + exception.GetType().Name + ").",
            });
        }
        finally
        {
            _turns.Release();
        }
    }

    private void OnSdkEvent(GitHub.Copilot.SessionEvent sdkEvent)
    {
        try
        {
            if (_translator.Translate(sdkEvent) is { } translated)
            {
                Publish(seq => translated with { Sequence = seq });
            }
        }
        catch (Exception exception)
        {
            // An event that cannot be mapped must never fail the session.
            CopilotLog.EventNotMapped(_logger, exception.GetType().Name, null);
        }
    }

    // The sequence is taken and the event queued under one lock, so the stream is strictly increasing.
    private bool Publish(Func<long, RuntimeEvent> create)
    {
        lock (_gate)
        {
            var seq = _sequence + 1;
            if (!_events.Writer.TryWrite(create(seq)))
            {
                return false;
            }

            _sequence = seq;
            return true;
        }
    }
}

// LoggerMessage.Define rather than the generator: Core's compile-set guard (see SettingsStore).
internal static class CopilotLog
{
    public static readonly Action<ILogger, string, Exception?> DisposeFailed =
        LoggerMessage.Define<string>(LogLevel.Debug, new EventId(2410, nameof(DisposeFailed)), "Disposing the Copilot client failed: {ExceptionType}");

    public static readonly Action<ILogger, string, Exception?> TurnFailed =
        LoggerMessage.Define<string>(LogLevel.Debug, new EventId(2411, nameof(TurnFailed)), "A Copilot turn failed: {ExceptionType}");

    public static readonly Action<ILogger, string, Exception?> EventNotMapped =
        LoggerMessage.Define<string>(LogLevel.Debug, new EventId(2412, nameof(EventNotMapped)), "A Copilot event could not be mapped: {ExceptionType}");

    public static readonly Action<ILogger, double, Exception?> CleanupContinues =
        LoggerMessage.Define<double>(LogLevel.Warning, new EventId(2413, nameof(CleanupContinues)), "A stopped start's first Copilot turn did not end within {Seconds} s; the stop is unconfirmed and the clean-up keeps sweeping while new starts are refused");

    public static readonly Action<ILogger, string, Exception?> SurvivedStop =
        LoggerMessage.Define<string>(LogLevel.Error, new EventId(2414, nameof(SurvivedStop)), "Copilot runtime process {Pids} of a stopped start is still running after being killed; new starts are refused until it is gone");

    public static readonly Action<ILogger, int, Exception?> LateRuntimeEnded =
        LoggerMessage.Define<int>(LogLevel.Warning, new EventId(2415, nameof(LateRuntimeEnded)), "Copilot runtime process {Pid} appeared after its start was stopped and is being ended");

    public static readonly Action<ILogger, int, Exception?> ParentUnreadable =
        LoggerMessage.Define<int>(LogLevel.Warning, new EventId(2416, nameof(ParentUnreadable)), "A new process {Pid} runs the verified Copilot runtime, but its parent could not be read; it is not ended because it cannot be shown to be ours");

    public static readonly Action<ILogger, string, Exception?> LateSweepFailed =
        LoggerMessage.Define<string>(LogLevel.Error, new EventId(2417, nameof(LateSweepFailed)), "A clean-up sweep of a stopped start failed ({ExceptionType}); it will sweep again");

    public static readonly Action<ILogger, int, string, Exception?> ClaimedKillFailed =
        LoggerMessage.Define<int, string>(LogLevel.Warning, new EventId(2418, nameof(ClaimedKillFailed)), "Ending Copilot runtime process {Pid} before the client was disposed failed ({ExceptionType}); the stop kills it again");
}

/// <summary>
/// Builds the <see cref="SquadAgentOptions"/> for a session. Kept apart so a test can run the
/// production <c>ConfigureCopilotClient</c> and <c>ConfigureSession</c> hooks on its own.
/// </summary>
internal static class CopilotAgentOptions
{
    /// <summary>The MCP server GitHub bundles; disabled until WB-036 proves its tool calls reach the permission handler.</summary>
    public const string DisabledMcpServer = "github-mcp-server";

    public static SquadAgentOptions Create(
        string workingDirectory,
        string? agentName,
        Func<GitHub.Copilot.PermissionRequest, GitHub.Copilot.PermissionInvocation, Task<GitHub.Copilot.Rpc.PermissionDecision>> permissionHandler,
        Action<GitHub.Copilot.SessionEvent> onEvent,
        Func<IEnumerable<string>>? environmentNames,
        Action onClientChecked)
    {
        return new SquadAgentOptions
        {
            // Never set: the SDK's bundled runtime only (ADR-0004 D4).
            CliPath = null,
            Cwd = workingDirectory,
            ConfigureCopilotClient = client =>
            {
                LaunchGuard.Check(client, environmentNames);
                onClientChecked();
            },
            ConfigureSession = config =>
            {
                config.OnPermissionRequest = permissionHandler;
                config.DisabledMcpServers = [DisabledMcpServer];
                if (agentName is not null)
                {
                    config.Agent = agentName;
                }

                var squadOnEvent = config.OnEvent;
                config.OnEvent = sdkEvent =>
                {
                    onEvent(sdkEvent);
                    squadOnEvent?.Invoke(sdkEvent);
                };
            },
        };
    }
}
