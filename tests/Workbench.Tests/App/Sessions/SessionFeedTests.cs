using System.Collections.Specialized;
using System.Diagnostics;
using Avalonia.Threading;
using Workbench.App.Sessions;
using Workbench.App.Threading;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.App.Sessions;

/// <summary>
/// WB-030 acceptance: runtime events reach the UI in order, on the UI thread, in batches, and the
/// UI stays responsive while a stream runs.
/// </summary>
public sealed class SessionFeedTests(HeadlessSetup headless)
{
    private static readonly DateTimeOffset T0 = ManualTimeProvider.DefaultStart;

    private static TranscriptEntry Entry(long sequence, string? text = null, TranscriptEntryKind kind = TranscriptEntryKind.Assistant) =>
        new(sequence, T0.AddSeconds(sequence), kind, text ?? $"entry {sequence}");

    /// <summary>Advances the clock a batch interval and runs the UI work it posts.</summary>
    private static void Tick(ManualTimeProvider time, ManualUiDispatcher ui)
    {
        time.Advance(SessionFeed.DefaultInterval);
        ui.Drain();
    }

    [Fact]
    public void TenThousandEntriesFromABackgroundThreadReachTheCollectionInOrder()
    {
        var manager = new FakeSessionManager();
        var time = new ManualTimeProvider();
        var ui = new ManualUiDispatcher();
        var id = SessionId.New();
        manager.Seed(FakeSessionManager.Info(id));
        using var feed = new SessionFeed(manager, ui, time);
        using var transcript = feed.OpenTranscript(id);

        var offThread = new List<string>();
        ((INotifyCollectionChanged)transcript.Entries).CollectionChanged += (_, _) =>
        {
            if (!ui.CheckAccess())
            {
                offThread.Add("collection changed off the UI thread");
            }
        };

        var producer = new Thread(() =>
        {
            for (var i = 0; i < 10_000; i++)
            {
                manager.Raise(id, Entry(i));
                if (i % 97 == 0)
                {
                    Thread.Yield();
                }
            }
        });
        producer.Start();

        var guard = Stopwatch.StartNew();
        while ((producer.IsAlive || transcript.Entries.Count < 10_000) && guard.Elapsed < TimeSpan.FromSeconds(30))
        {
            Tick(time, ui);
        }

        producer.Join();
        Assert.Empty(offThread);
        Assert.Equal(10_000, transcript.Entries.Count);
        Assert.Equal(Enumerable.Range(0, 10_000).Select(i => (long)i), transcript.Entries.Select(e => e.Sequence));
    }

    [Fact]
    public void ABatchIsAppliedInShortTurnsNotOneLongOne()
    {
        var manager = new FakeSessionManager();
        var time = new ManualTimeProvider();
        var ui = new ManualUiDispatcher();
        var id = SessionId.New();
        manager.Seed(FakeSessionManager.Info(id));
        using var feed = new SessionFeed(manager, ui, time);
        using var transcript = feed.OpenTranscript(id);
        var changes = new List<int>();
        ((INotifyCollectionChanged)transcript.Entries).CollectionChanged += (_, e) => changes.Add(e.NewItems?.Count ?? 0);

        for (var i = 0; i < 5_000; i++)
        {
            manager.Raise(id, Entry(i));
        }

        time.Advance(SessionFeed.DefaultInterval);
        var passes = 0;
        while (ui.DrainOnePass() > 0)
        {
            passes++;
            Assert.True(transcript.Entries.Count <= passes * SessionFeed.MaxItemsPerPass);
        }

        Assert.Equal(5, passes);
        Assert.Equal([1_000, 1_000, 1_000, 1_000, 1_000], changes);
        Assert.Equal(5_000, transcript.Entries.Count);
    }

    [Fact]
    public void NothingIsAppliedBeforeTheBatchIntervalAndNothingRunsWhenIdle()
    {
        var manager = new FakeSessionManager();
        var time = new ManualTimeProvider();
        var ui = new ManualUiDispatcher();
        var id = SessionId.New();
        manager.Seed(FakeSessionManager.Info(id));
        using var feed = new SessionFeed(manager, ui, time);
        using var transcript = feed.OpenTranscript(id);

        Assert.Equal(0, time.ArmedTimerCount);

        manager.Raise(id, Entry(0));
        time.Advance(SessionFeed.DefaultInterval - TimeSpan.FromMilliseconds(1));
        ui.Drain();
        Assert.Empty(transcript.Entries);

        time.Advance(TimeSpan.FromMilliseconds(1));
        ui.Drain();
        Assert.Single(transcript.Entries);
        Assert.Equal(0, time.ArmedTimerCount);
    }

    [Fact]
    public void AStreamedEntryKeepsItsPlaceWhenItsTextGrows()
    {
        var manager = new FakeSessionManager();
        var time = new ManualTimeProvider();
        var ui = new ManualUiDispatcher();
        var id = SessionId.New();
        manager.Seed(FakeSessionManager.Info(id));
        using var feed = new SessionFeed(manager, ui, time);
        using var transcript = feed.OpenTranscript(id);

        manager.Raise(id, Entry(0, "Looking"));
        manager.Raise(id, Entry(0, "Looking at"));
        manager.Raise(id, Entry(1, "next"));
        Tick(time, ui);
        Assert.Equal(["Looking at", "next"], transcript.Entries.Select(e => e.Text));

        var changes = new List<NotifyCollectionChangedAction>();
        ((INotifyCollectionChanged)transcript.Entries).CollectionChanged += (_, e) => changes.Add(e.Action);
        manager.Raise(id, Entry(0, "Looking at the repository."));
        Tick(time, ui);

        Assert.Equal(["Looking at the repository.", "next"], transcript.Entries.Select(e => e.Text));
        Assert.Equal([NotifyCollectionChangedAction.Replace], changes);
    }

    [Fact]
    public void AnEntryInBothTheSnapshotAndTheLiveStreamIsKeptOnceAndNeverGoesBackToOlderText()
    {
        var manager = new FakeSessionManager();
        var time = new ManualTimeProvider();
        var ui = new ManualUiDispatcher();
        var id = SessionId.New();
        manager.Seed(FakeSessionManager.Info(id), Entry(0, "Looking at the repository."), Entry(1, "second"));
        using var feed = new SessionFeed(manager, ui, time);
        using var transcript = feed.OpenTranscript(id);
        Assert.Equal(2, transcript.Entries.Count);

        // An older copy and a duplicate arrive after the snapshot.
        manager.Raise(id, Entry(0, "Looking"));
        manager.Raise(id, Entry(1, "second"));
        manager.Raise(id, Entry(2, "third"));
        Tick(time, ui);

        Assert.Equal(["Looking at the repository.", "second", "third"], transcript.Entries.Select(e => e.Text));
    }

    [Fact]
    public void ASessionAppearsChangesAndIsRemovedInOrder()
    {
        var manager = new FakeSessionManager();
        var time = new ManualTimeProvider();
        var ui = new ManualUiDispatcher();
        var seeded = SessionId.New();
        manager.Seed(FakeSessionManager.Info(seeded, prompt: "first"));
        using var feed = new SessionFeed(manager, ui, time);
        Assert.Equal([seeded], feed.Sessions.Select(s => s.Id));

        var added = SessionId.New();
        manager.Raise(SessionNotificationKind.Added, FakeSessionManager.Info(added, SessionStatus.Starting, at: T0.AddSeconds(1)));
        manager.Raise(SessionNotificationKind.Changed, FakeSessionManager.Info(added, SessionStatus.Running, at: T0.AddSeconds(2)));
        manager.Raise(SessionNotificationKind.Changed, FakeSessionManager.Info(seeded, SessionStatus.AwaitingInput, at: T0.AddSeconds(3)));
        Tick(time, ui);

        Assert.Equal([seeded, added], feed.Sessions.Select(s => s.Id));
        Assert.Equal([SessionStatus.AwaitingInput, SessionStatus.Running], feed.Sessions.Select(s => s.Status));

        manager.Raise(SessionNotificationKind.Removed, FakeSessionManager.Info(seeded, SessionStatus.Completed, at: T0.AddSeconds(4)));
        Tick(time, ui);

        Assert.Equal([added], feed.Sessions.Select(s => s.Id));
    }

    [Fact]
    public void AnOlderCopyOfASessionNeverReplacesANewerOne()
    {
        var manager = new FakeSessionManager();
        var time = new ManualTimeProvider();
        var ui = new ManualUiDispatcher();
        var id = SessionId.New();
        manager.Seed(FakeSessionManager.Info(id, SessionStatus.Completed, at: T0.AddSeconds(10)));
        using var feed = new SessionFeed(manager, ui, time);

        manager.Raise(SessionNotificationKind.Changed, FakeSessionManager.Info(id, SessionStatus.Running, at: T0.AddSeconds(5)));
        Tick(time, ui);

        Assert.Equal(SessionStatus.Completed, Assert.Single(feed.Sessions).Status);
    }

    [Fact]
    public void AnUnopenedTranscriptIsNotFollowedAndOpeningItReadsTheManagersBuffer()
    {
        var manager = new FakeSessionManager();
        var time = new ManualTimeProvider();
        var ui = new ManualUiDispatcher();
        var id = SessionId.New();
        manager.Seed(FakeSessionManager.Info(id));
        using var feed = new SessionFeed(manager, ui, time);

        manager.Raise(id, Entry(0));
        manager.Raise(id, Entry(1));
        Assert.Equal(0, time.ArmedTimerCount);

        using var transcript = feed.OpenTranscript(id);
        Assert.Equal(2, transcript.Entries.Count);
        Assert.Same(transcript, feed.OpenTranscript(id));
    }

    [Fact]
    public void ADisposedTranscriptStopsFollowing()
    {
        var manager = new FakeSessionManager();
        var time = new ManualTimeProvider();
        var ui = new ManualUiDispatcher();
        var id = SessionId.New();
        manager.Seed(FakeSessionManager.Info(id));
        using var feed = new SessionFeed(manager, ui, time);
        var transcript = feed.OpenTranscript(id);
        manager.Raise(id, Entry(0));
        Tick(time, ui);

        transcript.Dispose();
        manager.Raise(id, Entry(1));
        Tick(time, ui);

        Assert.Single(transcript.Entries);
        Assert.NotSame(transcript, feed.OpenTranscript(id));
    }

    [Fact]
    public void DisposingTheFeedUnsubscribesAndDropsWhatIsPending()
    {
        var manager = new FakeSessionManager();
        var time = new ManualTimeProvider();
        var ui = new ManualUiDispatcher();
        var id = SessionId.New();
        manager.Seed(FakeSessionManager.Info(id));
        var feed = new SessionFeed(manager, ui, time);
        Assert.Equal(2, manager.Subscribers);
        manager.Raise(SessionNotificationKind.Added, FakeSessionManager.Info(SessionId.New()));

        feed.Dispose();
        Tick(time, ui);

        Assert.Equal(0, manager.Subscribers);
        Assert.Single(feed.Sessions);
    }

    [Fact]
    public void MembersFailWhenCalledOffTheUiThread()
    {
        var manager = new FakeSessionManager();
        var ui = new ManualUiDispatcher();
        var time = new ManualTimeProvider();
        using var feed = new SessionFeed(manager, ui, time);

        Assert.IsType<InvalidOperationException>(OnAnotherThread(() => new SessionFeed(manager, ui, time).Dispose()));
        Assert.IsType<InvalidOperationException>(OnAnotherThread(() => feed.OpenTranscript(SessionId.New())));
        Assert.IsType<InvalidOperationException>(OnAnotherThread(() => UiThread.Require(ui)));
    }

    /// <summary>Runs <paramref name="action"/> on a new thread and returns what it threw, or null.</summary>
    private static Exception? OnAnotherThread(Action action)
    {
        Exception? thrown = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                thrown = exception;
            }
        });
        thread.Start();
        thread.Join();
        return thrown;
    }

#if DEBUG
    [Fact]
    public void TheDebugAssertionFiresOffTheUiThread()
    {
        var ui = new ManualUiDispatcher();

        UiThread.Assert(ui);
        Assert.IsType<InvalidOperationException>(OnAnotherThread(() => UiThread.Assert(ui)));
    }
#endif

    /// <summary>
    /// The real dispatcher at Background priority: while 20,000 entries stream in from another
    /// thread, an Input-priority probe is never made to wait for more than one short turn, and
    /// every entry arrives in order.
    /// </summary>
    [Fact]
    public Task TheUiStaysResponsiveWhileAStreamRuns() => headless.RunAsync(() =>
    {
        var manager = new FakeSessionManager();
        var id = SessionId.New();
        manager.Seed(FakeSessionManager.Info(id));
        var ui = new TimedDispatcher(new AvaloniaUiDispatcher());
        using var feed = new SessionFeed(manager, ui, TimeProvider.System, TimeSpan.FromMilliseconds(10));
        using var transcript = feed.OpenTranscript(id);

        const int total = 20_000;
        var producer = Task.Run(() =>
        {
            for (var i = 0; i < total; i++)
            {
                manager.Raise(id, Entry(i, new string('x', 200)));
            }
        });

        var worstProbe = TimeSpan.Zero;
        var run = Stopwatch.StartNew();
        while (transcript.Entries.Count < total && run.Elapsed < TimeSpan.FromSeconds(60))
        {
            var posted = Stopwatch.StartNew();
            var latency = TimeSpan.Zero;
            Dispatcher.UIThread.Post(() => latency = posted.Elapsed, DispatcherPriority.Input);
            Dispatcher.UIThread.RunJobs();
            if (latency > worstProbe)
            {
                worstProbe = latency;
            }

            Thread.Sleep(1);
        }

        producer.GetAwaiter().GetResult();
        Assert.Equal(total, transcript.Entries.Count);
        Assert.True(transcript.Entries.Select((e, i) => e.Sequence == i).All(ok => ok));
        Assert.True(ui.Turns > total / SessionFeed.MaxItemsPerPass, $"only {ui.Turns} UI turns for {total} entries");
        Assert.True(ui.Longest < TimeSpan.FromMilliseconds(250), $"the longest UI turn took {ui.Longest.TotalMilliseconds:F0} ms");
        Assert.True(worstProbe < TimeSpan.FromMilliseconds(250), $"an input probe waited {worstProbe.TotalMilliseconds:F0} ms");
    });

    private sealed class TimedDispatcher(IUiDispatcher inner) : IUiDispatcher
    {
        private readonly Lock _gate = new();

        public int Turns { get; private set; }

        public TimeSpan Longest { get; private set; }

        public bool CheckAccess() => inner.CheckAccess();

        public void Post(Action action) => inner.Post(() =>
        {
            var timer = Stopwatch.StartNew();
            action();
            lock (_gate)
            {
                Turns++;
                if (timer.Elapsed > Longest)
                {
                    Longest = timer.Elapsed;
                }
            }
        });
    }
}
