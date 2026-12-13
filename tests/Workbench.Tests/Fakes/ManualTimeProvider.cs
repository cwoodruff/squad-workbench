namespace Workbench.Tests.Fakes;

/// <summary>
/// A <see cref="TimeProvider"/> whose clock moves only when a test moves it (WB-013). Timers it
/// creates, including those behind <c>Task.Delay(delay, provider, ct)</c>, fire only from
/// <see cref="Advance"/> or <see cref="AdvanceToNextTimerAsync"/>, on the calling thread. No test
/// that uses it sleeps.
/// </summary>
/// <remarks>
/// Test support. The BCL's own fake (<c>Microsoft.Extensions.TimeProvider.Testing</c>) is a
/// package spec 2.17 does not name, so it is not used (working agreement 9).
/// </remarks>
internal sealed class ManualTimeProvider : TimeProvider
{
    /// <summary>The clock's start when none is given. Fixed, so timestamps are reproducible.</summary>
    public static DateTimeOffset DefaultStart { get; } = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    private readonly Lock _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private readonly List<TaskCompletionSource> _armedWaiters = [];
    private DateTimeOffset _now;

    public ManualTimeProvider()
        : this(DefaultStart)
    {
    }

    public ManualTimeProvider(DateTimeOffset start) => _now = start;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>How many timers are waiting to fire.</summary>
    public int ArmedTimerCount
    {
        get
        {
            lock (_gate)
            {
                return _timers.Count(timer => timer.DueAt is not null);
            }
        }
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _now;
        }
    }

    public override long GetTimestamp() => GetUtcNow().UtcTicks;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);

        var timer = new ManualTimer(this, callback, state);
        lock (_gate)
        {
            _timers.Add(timer);
        }

        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Moves the clock forward, firing every timer that falls due on the way, in due order.</summary>
    public void Advance(TimeSpan by)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(by, TimeSpan.Zero);

        DateTimeOffset target;
        lock (_gate)
        {
            target = _now + by;
        }

        AdvanceTo(target);
    }

    /// <summary>
    /// Completes when at least one timer is armed. Lets a test wait for the code under test to
    /// reach its delay without sleeping.
    /// </summary>
    public Task WhenTimerArmedAsync(CancellationToken ct)
    {
        TaskCompletionSource waiter;
        lock (_gate)
        {
            if (_timers.Any(timer => timer.DueAt is not null))
            {
                return Task.CompletedTask;
            }

            waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _armedWaiters.Add(waiter);
        }

        return waiter.Task.WaitAsync(ct);
    }

    /// <summary>Waits until a timer is armed, then moves the clock exactly to the earliest due time.</summary>
    public async Task AdvanceToNextTimerAsync(CancellationToken ct)
    {
        await WhenTimerArmedAsync(ct);

        DateTimeOffset? due;
        lock (_gate)
        {
            due = _timers.Where(timer => timer.DueAt is not null).Min(timer => timer.DueAt);
        }

        if (due is { } target)
        {
            AdvanceTo(target);
        }
    }

    private void AdvanceTo(DateTimeOffset target)
    {
        while (true)
        {
            ManualTimer? next;
            lock (_gate)
            {
                next = _timers
                    .Where(timer => timer.DueAt is { } dueAt && dueAt <= target)
                    .OrderBy(timer => timer.DueAt)
                    .FirstOrDefault();

                if (next is null)
                {
                    if (target > _now)
                    {
                        _now = target;
                    }

                    return;
                }

                if (next.DueAt > _now)
                {
                    _now = next.DueAt!.Value;
                }

                next.DueAt = next.Period > TimeSpan.Zero ? _now + next.Period : null;
            }

            next.Fire();
        }
    }

    private void Arm(ManualTimer timer, TimeSpan dueTime, TimeSpan period)
    {
        List<TaskCompletionSource> released = [];
        lock (_gate)
        {
            if (!_timers.Contains(timer))
            {
                return;
            }

            timer.Period = period == Timeout.InfiniteTimeSpan ? TimeSpan.Zero : period;
            timer.DueAt = dueTime == Timeout.InfiniteTimeSpan ? null : _now + dueTime;
            if (timer.DueAt is not null)
            {
                released.AddRange(_armedWaiters);
                _armedWaiters.Clear();
            }
        }

        foreach (var waiter in released)
        {
            waiter.TrySetResult();
        }
    }

    private void Remove(ManualTimer timer)
    {
        lock (_gate)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        /// <summary>When it next fires, or null when it is not armed. Guarded by the owner's lock.</summary>
        public DateTimeOffset? DueAt { get; set; }

        /// <summary>Zero for a one-shot timer. Guarded by the owner's lock.</summary>
        public TimeSpan Period { get; set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime < TimeSpan.Zero && dueTime != Timeout.InfiniteTimeSpan)
            {
                throw new ArgumentOutOfRangeException(nameof(dueTime));
            }

            owner.Arm(this, dueTime, period);
            return true;
        }

        public void Fire() => callback(state);

        public void Dispose() => owner.Remove(this);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
