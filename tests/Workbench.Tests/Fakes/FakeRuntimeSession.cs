using System.Collections.Concurrent;
using System.Threading.Channels;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;

namespace Workbench.Tests.Fakes;

/// <summary>
/// One session of <see cref="FakeSessionRuntime"/>: plays the scenario's steps in order on a
/// background task and yields their events through <see cref="Events"/> (WB-013).
/// </summary>
/// <remarks>
/// It keeps every adapter guarantee of <see cref="IRuntimeSession"/>,
/// <see cref="ISessionRuntime"/> and <see cref="IApprovalBroker"/>:
/// <list type="bullet">
/// <item><description>Sequence numbers start at 1 and rise by 1; events are buffered until read;
/// <see cref="Events"/> can be enumerated once.</description></item>
/// <item><description>Each permission request: mint an id, call the broker's
/// <c>RequestAsync</c> (which registers it), yield <see cref="PermissionRequested"/>, await the
/// task, yield <see cref="PermissionResolved"/>, return the decision to the "runtime"
/// (recorded in <see cref="ReturnedDecisions"/>).</description></item>
/// <item><description>Allow is returned only for a non-null resolution with
/// <c>Decision == ApprovalDecision.AllowOnce</c> that is a valid pair and whose
/// <see cref="PermissionResolved"/> was yielded. Every other exit is deny: an exception anywhere
/// in the handler, a null, faulted or cancelled task, a null resolution or decision, a resolution
/// that is not a valid pair (for example Allowed with Deny), and the end of the
/// session.</description></item>
/// <item><description><see cref="PermissionResolved.Outcome"/> is the resolution's
/// <see cref="ApprovalResolution.State"/>: Allowed, Denied, Expired or Cancelled as the broker
/// recorded it. The end of the session reports Cancelled whatever the broker returned, and a
/// broker fault (null, faulted, cancelled or invalid result) reports Denied.</description></item>
/// <item><description>The end of the session (stop, dispose, failure, completion) cancels every
/// pending request; each is resolved as <see cref="ApprovalState.Cancelled"/>, and every
/// <see cref="PermissionResolved"/> comes before the terminal event. A stop halts the script
/// before it releases the pending requests: after it, the only events yielded are their
/// Cancelled resolutions, then the sequence ends with no terminal event and no further
/// step.</description></item>
/// <item><description>The fake agent process tree, when the scenario has one, has ended before
/// the terminal event is yielded and before <see cref="StopAsync"/> returns.</description></item>
/// </list>
/// </remarks>
internal sealed class FakeRuntimeSession : IRuntimeSession
{
    private readonly Scenario _scenario;
    private readonly SessionStartRequest _request;
    private readonly RuntimeCapabilities _capabilities;
    private readonly TimeProvider _time;
    private readonly FakeAgentProcess? _agent;

    private readonly Channel<RuntimeEvent> _events = Channel.CreateUnbounded<RuntimeEvent>(
        new UnboundedChannelOptions { SingleReader = true });

    private readonly Channel<string> _inputs = Channel.CreateUnbounded<string>();
    private readonly CancellationTokenSource _sessionCts = new();
    private readonly CancellationTokenSource _approvalsCts = new();
    private readonly Lock _gate = new();
    private readonly List<Task> _handlers = [];
    private readonly Dictionary<string, Task<ApprovalDecision>> _handlersByLabel = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ApprovalId> _idsByLabel = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ApprovalDecision> _returned = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _received = new();

    private long _sequence;
    private bool _closed;
    private bool _stopping;
    private bool _awaitingInput;
    private int _enumerated;
    private Task _runner = Task.CompletedTask;
    private Task? _stop;

    internal FakeRuntimeSession(
        Scenario scenario,
        SessionStartRequest request,
        RuntimeCapabilities capabilities,
        TimeProvider time,
        FakeAgentProcess? agent)
    {
        _scenario = scenario;
        _request = request;
        _capabilities = capabilities;
        _time = time;
        _agent = agent;
        SessionId = "fake-" + Guid.NewGuid().ToString("N");
        ProcessIds = agent?.ProcessIds ?? [];
        Agent = AgentResolution.From(request.Agent, request.Agent);
    }

    public string SessionId { get; }

    public IAsyncEnumerable<RuntimeEvent> Events => new OnceEnumerable(this);

    public IReadOnlyCollection<int> ProcessIds { get; }

    /// <summary>The fake honours every request, so the effective agent is the requested one.</summary>
    public AgentResolution Agent { get; }

    /// <summary>The fake agent process tree, or null when the scenario has none.</summary>
    public FakeAgentProcess? AgentProcess => _agent;

    /// <summary>What the "runtime" was told for each request, by the scenario's label.</summary>
    public IReadOnlyDictionary<string, ApprovalDecision> ReturnedDecisions => _returned;

    /// <summary>The input received through <see cref="SendAsync"/>, in order.</summary>
    public IReadOnlyList<string> ReceivedInput => [.. _received];

    /// <summary>True once the event sequence has ended (terminal event, stop or dispose).</summary>
    public bool HasEnded
    {
        get
        {
            lock (_gate)
            {
                return _closed;
            }
        }
    }

    /// <summary>The id minted for the request with this label, or null when it has not been raised.</summary>
    public ApprovalId? ApprovalIdOf(string label) => _idsByLabel.TryGetValue(label, out var id) ? id : null;

    public Task SendAsync(string input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        ct.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_closed || _stop is not null)
            {
                throw new InvalidOperationException("The session has ended.");
            }

            if (!_awaitingInput && !_capabilities.Steering)
            {
                throw new NotSupportedException("The session is in a turn and this runtime does not support steering.");
            }

            _awaitingInput = false;
            _received.Enqueue(input);
            _inputs.Writer.TryWrite(input);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Cancels every pending request (each resolved as Cancelled), ends the fake agent's process
    /// tree, then ends <see cref="Events"/> without a terminal event. Idempotent. The kill is
    /// always forcible, so <paramref name="ct"/> never makes it return before the processes end.
    /// </summary>
    public Task StopAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            // From here on the only events yielded are the Cancelled resolutions of the requests
            // still pending; no further script step and no terminal event.
            _stopping = true;
            return _stop ??= StopCoreAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await StopAsync(CancellationToken.None);
            if (_agent is not null)
            {
                await _agent.DisposeAsync();
            }
        }
        finally
        {
            _sessionCts.Dispose();
            _approvalsCts.Dispose();
        }
    }

    internal void Start() => _runner = Task.Run(RunAsync);

    private async Task StopCoreAsync()
    {
        // The sequence always ends, even when a step below fails; the failure still surfaces.
        // The script is stopped before any pending request is released: a runner parked on a
        // waited approval must not resume and play further steps (or a terminal event) once the
        // handler returns. Emit already refuses everything but PermissionResolved (see StopAsync).
        try
        {
            await _sessionCts.CancelAsync();
            try
            {
                await _runner;
            }
            finally
            {
                await _approvalsCts.CancelAsync();
                await Task.WhenAll(HandlersSnapshot());
                if (_agent is not null)
                {
                    await _agent.KillTreeAsync();
                }
            }
        }
        finally
        {
            Close();
        }
    }

    private async Task RunAsync()
    {
        var ct = _sessionCts.Token;
        try
        {
            foreach (var step in _scenario.Steps)
            {
                if (step.DelayMs > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(step.DelayMs), _time, ct);
                }

                ct.ThrowIfCancellationRequested();
                await PlayAsync(step, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Stopped: StopAsync ends the sequence, with no terminal event.
        }
#pragma warning disable CA1031 // A script fault must end the session as failed, whatever it is.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            await EndAsync(new SessionFailed
            {
                Sequence = 0,
                Timestamp = default,
                Reason = "The fake runtime's script failed: " + exception.GetType().Name,
            });
        }
    }

    private async Task PlayAsync(ScenarioStep step, CancellationToken ct)
    {
        var member = step.Member?.ToRuntimeMember();
        switch (step.Do)
        {
            case StepKind.Notice:
                Emit(new SessionNotice { Sequence = 0, Timestamp = default, Member = member, Kind = step.Notice, Detail = step.Detail });
                break;
            case StepKind.Text:
                Emit(new AssistantText
                {
                    Sequence = 0,
                    Timestamp = default,
                    Member = member,
                    MessageId = step.MessageId!,
                    Text = step.Text!,
                    IsFinal = step.Final,
                });
                break;
            case StepKind.ToolStarted:
                Emit(new ToolCallStarted
                {
                    Sequence = 0,
                    Timestamp = default,
                    Member = member,
                    ToolCallId = step.ToolCallId!,
                    ToolName = step.ToolName!,
                    Arguments = step.Arguments,
                });
                break;
            case StepKind.ToolFinished:
                var succeeded = step.Succeeded;
                var result = step.Result;
                if (step.Approval is not null)
                {
                    await HandlerOf(step.Approval).WaitAsync(ct);
                    var allowed = _returned.TryGetValue(step.Approval, out var decision) && decision == ApprovalDecision.AllowOnce;
                    succeeded = allowed;
                    result = allowed ? result : "Permission denied.";
                }

                Emit(new ToolCallFinished
                {
                    Sequence = 0,
                    Timestamp = default,
                    Member = member,
                    ToolCallId = step.ToolCallId!,
                    Succeeded = succeeded,
                    Result = result,
                });
                break;
            case StepKind.DispatchStarted:
                Emit(new MemberDispatchStarted
                {
                    Sequence = 0,
                    Timestamp = default,
                    Member = member,
                    ToolCallId = step.ToolCallId!,
                    Dispatched = step.Dispatched!.ToRuntimeMember(),
                    Description = step.Description,
                });
                break;
            case StepKind.DispatchFinished:
                Emit(new MemberDispatchFinished
                {
                    Sequence = 0,
                    Timestamp = default,
                    Member = member,
                    ToolCallId = step.ToolCallId!,
                    Dispatched = step.Dispatched!.ToRuntimeMember(),
                    Outcome = step.Outcome,
                    Error = step.Error,
                });
                break;
            case StepKind.Permission:
                var handler = RaisePermission(step, member);
                if (step.Wait)
                {
                    await handler.WaitAsync(ct);
                }

                break;
            case StepKind.AwaitApprovals:
                await Task.WhenAll(HandlersSnapshot()).WaitAsync(ct);
                break;
            case StepKind.AwaitInput:
                lock (_gate)
                {
                    _awaitingInput = true;
                }

                Emit(new AwaitingInput { Sequence = 0, Timestamp = default, Member = member });
                await _inputs.Reader.ReadAsync(ct);
                break;
            case StepKind.Complete:
                await EndAsync(new SessionCompleted { Sequence = 0, Timestamp = default, Member = member });
                break;
            case StepKind.Fail:
                await EndAsync(new SessionFailed { Sequence = 0, Timestamp = default, Member = member, Reason = step.Reason! });
                break;
            case StepKind.Hang:
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                break;
            default:
                throw new InvalidOperationException($"Unknown step {step.Do}.");
        }
    }

    /// <summary>
    /// The permission handler, as an adapter runs it when the runtime asks. Starts it and returns
    /// the task that completes with the decision returned to the runtime.
    /// </summary>
    private Task<ApprovalDecision> RaisePermission(ScenarioStep step, RuntimeMember? member)
    {
        var handler = HandlePermissionAsync(step, member);
        lock (_gate)
        {
            _handlers.Add(handler);
            _handlersByLabel[step.Approval!] = handler;
        }

        return handler;
    }

    private async Task<ApprovalDecision> HandlePermissionAsync(ScenarioStep step, RuntimeMember? member)
    {
        var label = step.Approval!;
        var returned = ApprovalDecision.Deny;
        try
        {
            var token = _approvalsCts.Token;
            var sessionToken = _sessionCts.Token;
            var kind = PermissionKinds.FromWireName(step.Kind);
            var id = ApprovalId.New();
            _idsByLabel[label] = id;

            var request = new ApprovalRequest
            {
                Id = id,
                SessionId = SessionId,
                ToolCallId = step.ToolCallId,
                Kind = kind,
                RuntimeKind = step.Kind!,
                Title = step.Title ?? step.Kind!,
                CommandOrTarget = step.Command,
                Paths = step.Paths ?? [],
                Urls = step.Urls ?? [],
                RequestedAt = _time.GetUtcNow(),
            };

            // 1. Register with the broker. It is pending once this call returns.
            var pending = _request.ApprovalBroker.RequestAsync(request, token);

            // 2. Announce it.
            if (!Emit(new PermissionRequested
            {
                Sequence = 0,
                Timestamp = default,
                Member = member,
                ApprovalId = id,
                ToolCallId = step.ToolCallId,
                Kind = kind,
                Request = request,
            }))
            {
                return returned;
            }

            // 3. Wait for the human. A null, faulted or cancelled task is a denial, and so is a
            // broker that ignores the token: the wait also ends when the session stops.
            ApprovalResolution? resolution;
            try
            {
                resolution = await pending.WaitAsync(sessionToken);
            }
#pragma warning disable CA1031 // Fail closed: any broker fault is a denial.
            catch (Exception)
#pragma warning restore CA1031
            {
                resolution = null;
            }

            // The end of the session decides nothing but Cancelled, whatever the broker returned.
            // Otherwise the outcome is the state the broker recorded; a null, null-decision or
            // invalid resolution is a broker fault and is Denied.
            var outcome = token.IsCancellationRequested || sessionToken.IsCancellationRequested
                ? ApprovalState.Cancelled
                : resolution is not null && resolution.IsValid ? resolution.State : ApprovalState.Denied;

            // 4. Announce the outcome. Allow stands only if this succeeded.
            if (Emit(new PermissionResolved
            {
                Sequence = 0,
                Timestamp = default,
                Member = member,
                ApprovalId = id,
                Outcome = outcome,
            }) && outcome == ApprovalState.Allowed && resolution is not null && resolution.Decision == ApprovalDecision.AllowOnce)
            {
                returned = ApprovalDecision.AllowOnce;
            }
        }
#pragma warning disable CA1031 // Fail closed: any fault in the handler is a denial.
        catch (Exception)
#pragma warning restore CA1031
        {
            returned = ApprovalDecision.Deny;
        }
        finally
        {
            // 5. Return the decision to the runtime.
            _returned[label] = returned;
        }

        return returned;
    }

    /// <summary>
    /// Ends the session with a terminal event: cancels the requests still pending, waits until
    /// each is resolved, ends the process tree, then yields the event and ends the sequence.
    /// </summary>
    private async Task EndAsync(RuntimeEvent terminal)
    {
        // The terminal event and the end of the sequence always come, even when ending the
        // process tree fails; that failure then faults the runner and surfaces from StopAsync.
        try
        {
            await _approvalsCts.CancelAsync();
            await Task.WhenAll(HandlersSnapshot());
            if (_agent is not null)
            {
                await _agent.KillTreeAsync();
            }
        }
        finally
        {
            Emit(terminal);
            Close();
        }
    }

    private Task<ApprovalDecision> HandlerOf(string label)
    {
        lock (_gate)
        {
            return _handlersByLabel[label];
        }
    }

    private Task[] HandlersSnapshot()
    {
        lock (_gate)
        {
            return [.. _handlers];
        }
    }

    /// <summary>Stamps the event with the next sequence number and the current time, and yields it.</summary>
    private bool Emit(RuntimeEvent template)
    {
        lock (_gate)
        {
            // Once stopped, only the resolutions of the requests still pending are yielded.
            if (_closed || (_stopping && template is not PermissionResolved))
            {
                return false;
            }

            var stamped = template with { Sequence = ++_sequence, Timestamp = _time.GetUtcNow() };
            return _events.Writer.TryWrite(stamped);
        }
    }

    private void Close()
    {
        lock (_gate)
        {
            _closed = true;
            _events.Writer.TryComplete();
        }
    }

    private sealed class OnceEnumerable(FakeRuntimeSession owner) : IAsyncEnumerable<RuntimeEvent>
    {
        public IAsyncEnumerator<RuntimeEvent> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref owner._enumerated, 1) != 0)
            {
                throw new InvalidOperationException("The events of a session can be enumerated once.");
            }

            return owner._events.Reader.ReadAllAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        }
    }
}
