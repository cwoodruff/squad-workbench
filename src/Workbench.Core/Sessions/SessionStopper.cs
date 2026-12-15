using System.Globalization;
using Workbench.Core.Journal;
using Workbench.Core.Runtime;

namespace Workbench.Core.Sessions;

/// <summary>Timings of <see cref="SessionStopper"/>.</summary>
internal sealed record SessionStopperOptions
{
    /// <summary>How long the runtime gets to stop itself before its processes are killed.</summary>
    public TimeSpan Grace { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>How long to wait for the killed processes to be gone before the stop fails.</summary>
    public TimeSpan ConfirmTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(25);
}

/// <summary>
/// Stops a session and ends its whole process tree (WB-026, FR-05, NFR-05): asks the runtime to
/// cancel, waits the grace period, kills every recorded process with everything under it, and
/// reports <see cref="SessionStatus.Stopped"/> only once none of them is running. Safe to call
/// twice (callers share one stop) and during startup (spec 2.9, PO decision S3: a session that is
/// still Starting goes to Failed with <see cref="ExitReason.StoppedBeforeStart"/>).
/// </summary>
internal sealed class SessionStopper
{
    private readonly IProcessTable _processes;

    private readonly SessionStopperOptions _options;

    private readonly Lock _gate = new();

    private readonly Dictionary<SessionId, Task> _inFlight = [];

    public SessionStopper(IProcessTable processes, SessionStopperOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(processes);

        _processes = processes;
        _options = options ?? new SessionStopperOptions();
    }

    /// <summary>
    /// Stops <paramref name="session"/>. Concurrent and repeated calls for one session share one stop.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <param name="runtime">
    /// The runtime session, or null when none was started. With a runtime session the stop also
    /// covers its <see cref="IRuntimeSession.ProcessIds"/>.
    /// </param>
    /// <param name="recorded">The process records already written for the session, or null.</param>
    /// <param name="journal">Receives the state changes, or null.</param>
    /// <param name="ct">Ends the wait for the grace period early. It never stops the kill.</param>
    /// <exception cref="SessionStopException">A process is still running. The session stays Stopping.</exception>
    public Task StopAsync(
        Session session,
        IRuntimeSession? runtime,
        IReadOnlyCollection<ProcessRecord>? recorded,
        ISessionJournalWriter? journal,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);

        lock (_gate)
        {
            if (_inFlight.TryGetValue(session.Id, out var running))
            {
                return running;
            }

            var stop = Task.Run(() => RunAsync(session, runtime, recorded ?? [], journal, ct), CancellationToken.None);
            _inFlight[session.Id] = stop;
            _ = stop.ContinueWith(
                _ =>
                {
                    lock (_gate)
                    {
                        _inFlight.Remove(session.Id);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            return stop;
        }
    }

    private async Task RunAsync(
        Session session,
        IRuntimeSession? runtime,
        IReadOnlyCollection<ProcessRecord> recorded,
        ISessionJournalWriter? journal,
        CancellationToken ct)
    {
        var targets = CollectTargets(runtime, recorded);

        if (session.Status == SessionStatus.Starting)
        {
            if (runtime is null)
            {
                Move(session, journal, SessionStatus.Failed, ExitReason.StoppedBeforeStart, "Stopped before the runtime started.");
                await EndAndConfirmAsync(runtime: null, targets, ct).ConfigureAwait(false);
                return;
            }

            // The start returned anyway: it is a running session now, stop it as one.
            Move(session, journal, SessionStatus.Running, null, null);
        }

        if (session.Status is SessionStatus.Running or SessionStatus.AwaitingApproval or SessionStatus.AwaitingInput)
        {
            Move(session, journal, SessionStatus.Stopping, null, "Stop requested.");
        }

        await EndAndConfirmAsync(runtime, targets, ct).ConfigureAwait(false);

        if (session.Status == SessionStatus.Stopping)
        {
            Move(session, journal, SessionStatus.Stopped, ExitReason.StoppedByUser, null);
        }
    }

    private static void Move(Session session, ISessionJournalWriter? journal, SessionStatus next, ExitReason? exit, string? reason)
    {
        var change = session.TransitionTo(next, exit, reason);
        journal?.AppendState(change);
    }

    private List<ProcessRecord> CollectTargets(IRuntimeSession? runtime, IReadOnlyCollection<ProcessRecord> recorded)
    {
        var targets = new List<ProcessRecord>(recorded);

        // Identified now, while they run: the identity is what tells a reused process id apart later.
        foreach (var pid in runtime?.ProcessIds ?? [])
        {
            if (targets.All(target => target.Pid != pid) && _processes.Capture(pid) is { } captured)
            {
                targets.Add(captured);
            }
        }

        return targets;
    }

    private async Task EndAndConfirmAsync(IRuntimeSession? runtime, List<ProcessRecord> targets, CancellationToken ct)
    {
        if (runtime is not null)
        {
            await AskRuntimeToStopAsync(runtime, ct).ConfigureAwait(false);
        }

        foreach (var target in targets)
        {
            _processes.KillTree(target);
        }

        var deadline = DateTimeOffset.UtcNow + _options.ConfirmTimeout;
        while (true)
        {
            var alive = targets.Where(_processes.IsAlive).ToList();
            if (alive.Count == 0)
            {
                return;
            }

            if (DateTimeOffset.UtcNow >= deadline)
            {
                throw new SessionStopException(
                    "The session cannot be reported stopped: process "
                    + string.Join(", ", alive.Select(record => record.Pid.ToString(CultureInfo.InvariantCulture)))
                    + " is still running.");
            }

            foreach (var target in alive)
            {
                _processes.KillTree(target);
            }

            await Task.Delay(_options.PollInterval, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task AskRuntimeToStopAsync(IRuntimeSession runtime, CancellationToken ct)
    {
        try
        {
            await runtime.StopAsync(CancellationToken.None).WaitAsync(_options.Grace, ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The grace period ran out, or the runtime could not stop itself: the kill below does it.
        }
    }
}
