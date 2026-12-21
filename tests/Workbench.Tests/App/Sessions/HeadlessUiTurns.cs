using System.Diagnostics.Tracing;
using Avalonia.Threading;

namespace Workbench.Tests.App.Sessions;

/// <summary>
/// The UI thread's synchronization context for a headless test that drives a view model whose
/// awaits resume on the UI thread (<c>ConfigureAwait(true)</c>). Installed on the headless UI thread
/// for the test's duration, it queues what those awaits post, and <see cref="RunUntil"/> runs that
/// work on the UI thread. It sleeps until work is posted or <see cref="Wake"/> is called (a fake
/// recording a call on another thread), so it never polls the clock (Kane R2 on #247 and #266).
/// </summary>
internal sealed class HeadlessUiTurns : SynchronizationContext, IDisposable
{
    /// <summary>
    /// How long one test may wait in <see cref="RunUntil"/> in all, counted from its first wait. A
    /// guard against a hang, never a pass condition: every wait wakes on the event itself.
    /// </summary>
    public static readonly TimeSpan HangGuard = TimeSpan.FromSeconds(60);

    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly SynchronizationContext? _previous = Current;
    private readonly Lock _gate = new();
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _posted = new();
    private TaskCompletionSource _signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long? _hangGuardEnds;

    private HeadlessUiTurns()
    {
    }

    /// <summary>Installs a new instance as the calling (UI) thread's context; disposing it puts the old one back.</summary>
    public static HeadlessUiTurns Install()
    {
        Dispatcher.UIThread.VerifyAccess();
        var turns = new HeadlessUiTurns();
        SetSynchronizationContext(turns);
        return turns;
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        lock (_gate)
        {
            _posted.Enqueue((d, state));
            _signal.TrySetResult();
        }
    }

    public override void Send(SendOrPostCallback d, object? state)
    {
        if (Environment.CurrentManagedThreadId != _thread)
        {
            throw new NotSupportedException("Send from another thread is not supported in tests.");
        }

        d(state);
    }

    public override SynchronizationContext CreateCopy() => this;

    /// <summary>Wakes <see cref="RunUntil"/> to look at its condition again. Safe from any thread.</summary>
    public void Wake()
    {
        lock (_gate)
        {
            _signal.TrySetResult();
        }
    }

    /// <summary>
    /// Runs posted work and Avalonia's jobs on the UI thread until <paramref name="done"/> holds. It
    /// looks at <paramref name="done"/> again only after work was posted or <see cref="Wake"/> was
    /// called. If neither happens before the test's <see cref="HangGuard"/> runs out or the test is
    /// cancelled, it fails the test.
    /// </summary>
    public void RunUntil(Func<bool> done)
    {
        ArgumentNullException.ThrowIfNull(done);
        Dispatcher.UIThread.VerifyAccess();
        _hangGuardEnds ??= Environment.TickCount64 + (long)HangGuard.TotalMilliseconds;
        while (true)
        {
            // Take a fresh signal before draining: work posted from here on completes it, so no wake is lost.
            Task signal;
            lock (_gate)
            {
                if (_signal.Task.IsCompleted)
                {
                    _signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                signal = _signal.Task;
            }

            Drain();
            if (done())
            {
                return;
            }

            var left = (int)Math.Max(0, _hangGuardEnds.Value - Environment.TickCount64);
            var woke = Task.WaitAny([signal], left, TestContext.Current.CancellationToken);
            Assert.True(woke >= 0, $"Nothing was posted and nothing woke the wait within the hang guard ({HangGuard.TotalSeconds} s).");
        }
    }

    /// <summary>Runs Avalonia's jobs and what has been posted so far, plus anything that work posts.</summary>
    public void Drain()
    {
        Dispatcher.UIThread.VerifyAccess();
        while (true)
        {
            Dispatcher.UIThread.RunJobs();
            (SendOrPostCallback Callback, object? State) next;
            lock (_gate)
            {
                if (!_posted.TryDequeue(out next))
                {
                    return;
                }
            }

            next.Callback(next.State);
        }
    }

    public void Dispose()
    {
        if (ReferenceEquals(Current, this))
        {
            SetSynchronizationContext(_previous);
        }
    }
}

/// <summary>
/// Follows the work a synchronous call starts, through the runtime's own task events
/// (<c>System.Threading.Tasks.TplEventSource</c>), so a test can let that work finish before it asserts
/// on what the work would have done, without a timed wait. While the tracker is open, the opening
/// code's execution context carries a marker, and that marker flows into everything the code starts.
/// Every task scheduled (TaskScheduled) and every asynchronous operation begun (TraceOperationBegin:
/// async methods and lambdas, <c>Task.Delay</c>) by code carrying the marker is recorded, on any thread,
/// so a <c>Task.Run</c> whose lambda awaits before it reads is followed too. <see cref="WaitForAll"/>
/// waits until each recorded item has ended: a scheduled task on TaskCompleted, an operation on
/// TraceOperationEnd.
/// </summary>
/// <remarks>
/// <para>
/// A raw <c>System.Threading.Timer</c> callback is not caught: it fires at an arbitrary later time and
/// raises none of these events, so only a timed wait could see it, and the tests use none. Thread-pool
/// work (<c>ThreadPool.QueueUserWorkItem</c>), a new thread and a <c>ContinueWith</c> on a
/// <c>Task.Delay</c> are caught (Kane's K1 to K3 on #266, 20 of 20 runs each). The <c>Task.Delay</c>
/// is followed through its TraceOperationBegin. The first two raise no task events, so the tracker
/// does not follow them: they are caught in practice because they run at once, before the probes and
/// what the close started have ended.
/// </para>
/// <para>
/// Each test that relies on it starts two probes of its own and checks both start events by task id:
/// a synchronous <c>Task.Run</c> must be seen scheduled (<see cref="SawScheduled"/>), and one whose
/// lambda awaits must be seen as an operation begun (<see cref="SawBegin"/>), with
/// <see cref="Scheduled"/> and <see cref="OperationsBegun"/> at least 1 each. A scheduled task is
/// closed only by TaskCompleted and a begun operation only by TraceOperationEnd, so losing either end
/// leaves a probe pending and <see cref="WaitForAll"/> fails at the hang guard. So a runtime that stops
/// raising any of the four events fails the test instead of passing it (Kane R3 on #266).
/// </para>
/// </remarks>
internal sealed class ScheduledTaskTracker : EventListener
{
    private const string TplEventSourceName = "System.Threading.Tasks.TplEventSource";
    private const int TaskScheduledId = 7;
    private const int TaskCompletedId = 9;
    private const int TraceOperationBeginId = 14;
    private const int TraceOperationEndId = 15;

    // TplEventSource.Keywords: TaskTransfer (1), Tasks (2), AsyncCausalityOperation (8), TaskStops (0x40).
    private const EventKeywords TaskKeywords = (EventKeywords)0x4B;

    private static readonly AsyncLocal<ScheduledTaskTracker?> Marker = new();

    private readonly Lock _gate = new();
    private readonly HashSet<(int EventId, int TaskId)> _pending = [];
    private readonly HashSet<int> _scheduled = [];
    private readonly HashSet<int> _begun = [];
    private readonly TaskCompletionSource _allDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _open;
    private bool _closed;

    private ScheduledTaskTracker()
    {
    }

    /// <summary>How many tasks code carrying the marker scheduled while the tracker was open.</summary>
    public int Scheduled { get; private set; }

    /// <summary>How many asynchronous operations code carrying the marker began while the tracker was open.</summary>
    public int OperationsBegun { get; private set; }

    /// <summary>Whether <paramref name="task"/> was recorded as scheduled (TaskScheduled) by code carrying the marker.</summary>
    public bool SawScheduled(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);
        lock (_gate)
        {
            return _scheduled.Contains(task.Id);
        }
    }

    /// <summary>Whether <paramref name="task"/> was recorded as an operation begun (TraceOperationBegin) by code carrying the marker.</summary>
    public bool SawBegin(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);
        lock (_gate)
        {
            return _begun.Contains(task.Id);
        }
    }

    /// <summary>Starts following what the calling code starts, until <see cref="Close"/>.</summary>
    public static ScheduledTaskTracker Open()
    {
        var tracker = new ScheduledTaskTracker();
        var source = EventSource.GetSources().Single(source => source.Name == TplEventSourceName);
        tracker.EnableEvents(source, EventLevel.Informational, TaskKeywords);
        lock (tracker._gate)
        {
            tracker._open = true;
        }

        Marker.Value = tracker;
        return tracker;
    }

    /// <summary>
    /// Takes the marker off the calling code, so it starts nothing more that is followed. Work already
    /// started keeps the marker, so what it starts in turn is still followed.
    /// </summary>
    public void Close()
    {
        if (ReferenceEquals(Marker.Value, this))
        {
            Marker.Value = null;
        }

        lock (_gate)
        {
            _closed = true;
            if (_pending.Count == 0)
            {
                _allDone.TrySetResult();
            }
        }
    }

    /// <summary>
    /// Runs the UI thread's work (<see cref="HeadlessUiTurns.RunUntil"/>) until every recorded task and
    /// operation has ended, waking on the task events themselves. Work they post back to the UI thread
    /// runs meanwhile, so an async method that resumes there can end. Bounded only by the hang guard,
    /// which fails the test.
    /// </summary>
    public void WaitForAll(HeadlessUiTurns ui)
    {
        ArgumentNullException.ThrowIfNull(ui);
        Assert.True(_closed, "Close the tracker before waiting.");
        _ = _allDone.Task.ContinueWith(_ => ui.Wake(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        ui.RunUntil(() => _allDone.Task.IsCompleted);
        lock (_gate)
        {
            _open = false;
        }
    }

    public override void Dispose()
    {
        Close();
        base.Dispose();
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        if (eventData.EventSource.Name != TplEventSourceName || eventData.Payload is null || TaskId(eventData) is not { } taskId)
        {
            return;
        }

        lock (_gate)
        {
            switch (eventData.EventId)
            {
                // Both are raised before the task can run or end (TaskScheduler.InternalQueueTask, task creation).
                // Each kind is closed only by its own end event, so losing either end leaves the item
                // pending and fails at the hang guard instead of passing (Kane R3 on #266).
                case TaskScheduledId when _open && ReferenceEquals(Marker.Value, this):
                    _pending.Add((TaskCompletedId, taskId));
                    _scheduled.Add(taskId);
                    Scheduled++;
                    break;
                case TraceOperationBeginId when _open && ReferenceEquals(Marker.Value, this):
                    _pending.Add((TraceOperationEndId, taskId));
                    _begun.Add(taskId);
                    OperationsBegun++;
                    break;
                case TaskCompletedId or TraceOperationEndId:
                    if (_pending.Remove((eventData.EventId, taskId)) && _closed && _pending.Count == 0)
                    {
                        _allDone.TrySetResult();
                    }

                    break;
            }
        }
    }

    private static int? TaskId(EventWrittenEventArgs eventData)
    {
        var index = eventData.PayloadNames?.IndexOf("TaskID") ?? -1;
        return index >= 0 && eventData.Payload![index] is int id ? id : null;
    }
}
