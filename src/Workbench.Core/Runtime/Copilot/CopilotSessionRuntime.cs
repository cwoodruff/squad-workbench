using System.Collections.Frozen;
using System.Threading.Channels;
using Microsoft.Agents.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Squad.Agents.AI;
using Workbench.Core.Approvals;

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
        ProcessIds = true,
    };

    private static readonly TimeSpan ProcessDiscoveryWait = TimeSpan.FromSeconds(5);

    private readonly ILoggerFactory _loggers;
    private readonly TimeProvider _time;
    private readonly RuntimeLaunchCheck _check;
    private readonly Func<IEnumerable<string>>? _environmentNames;

    public CopilotSessionRuntime(ILoggerFactory? loggers = null, TimeProvider? time = null)
        : this(new RuntimeLaunchCheck(), loggers, time, null)
    {
    }

    internal CopilotSessionRuntime(
        RuntimeLaunchCheck check,
        ILoggerFactory? loggers,
        TimeProvider? time,
        Func<IEnumerable<string>>? environmentNames)
    {
        ArgumentNullException.ThrowIfNull(check);

        _check = check;
        _loggers = loggers ?? NullLoggerFactory.Instance;
        _time = time ?? TimeProvider.System;
        _environmentNames = environmentNames;
    }

    public RuntimeCapabilities Capabilities => Supported;

    public async Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Model is not null)
        {
            throw new RuntimeStartException("The Copilot adapter does not support choosing a model (ADR-0004: unsupported until proven).");
        }

        // ADR-0004 requirement 2: verify the folder the SDK starts from, before every start.
        var executable = _check.Verify();
        var before = RuntimeProcessDiscovery.Snapshot(executable);

        var session = new CopilotRuntimeSession(request, _loggers.CreateLogger<CopilotRuntimeSession>(), _time);
        try
        {
            await session.OpenAsync(_loggers, _environmentNames, executable, before, ProcessDiscoveryWait, ct).ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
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
    private SquadAgent? _agent;
    private AgentSession? _session;
    private IReadOnlyCollection<int> _processIds = [];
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

    public async Task OpenAsync(
        ILoggerFactory loggers,
        Func<IEnumerable<string>>? environmentNames,
        string executable,
        IReadOnlySet<int> before,
        TimeSpan discoveryWait,
        CancellationToken ct)
    {
        var handler = new CopilotPermissionHandler(SessionId, _request.ApprovalBroker, Publish, _time, _lifetime.Token);
        var checkedClient = false;
        var options = CopilotAgentOptions.Create(
            _request.WorkingDirectory,
            _request.Agent,
            handler.HandleAsync,
            OnSdkEvent,
            environmentNames,
            () => checkedClient = true);

        _agent = new SquadAgent(_request.WorkingDirectory, options, loggers);
        if (!checkedClient)
        {
            throw new RuntimeStartException("The Copilot runtime was not started: the launch check did not run.");
        }

        _session = await _agent.CreateSessionAsync(ct).ConfigureAwait(false);
        _processIds = await RuntimeProcessDiscovery.WaitForNewAsync(executable, before, discoveryWait, ct).ConfigureAwait(false);
        if (_processIds.Count == 0)
        {
            throw new RuntimeStartException("The Copilot runtime started but its process id could not be found; refusing to run a session that could not be stopped.");
        }

        await SendAsync(_request.Prompt, ct).ConfigureAwait(false);
    }

    public Task SendAsync(string input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (Volatile.Read(ref _stopped) != 0 || _agent is null || _session is null)
        {
            throw new InvalidOperationException("The session has stopped.");
        }

        lock (_gate)
        {
            _lastTurn = RunTurnAsync(_lastTurn, input);
        }

        return Task.CompletedTask;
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
        if (_agent is { } agent)
        {
            try
            {
                // Disposing the client ends the runtime and its process tree (SDK: Kill(entireProcessTree: true)).
                await agent.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                CopilotLog.DisposeFailed(_logger, exception.GetType().Name, null);
            }
        }

        _events.Writer.TryComplete();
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
            await foreach (var _ in _agent!.RunStreamingAsync(input, _session, cancellationToken: _lifetime.Token).ConfigureAwait(false))
            {
                // Content arrives through OnEvent; the stream only drives the turn.
            }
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
