using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Workbench.Core.Approvals;
using Workbench.Core.Journal;
using Workbench.Core.Processes;
using Workbench.Core.Runtime;
using Workbench.Core.Runtime.Copilot;
using Workbench.Core.Sessions;

namespace Workbench.Copilot.Tests;

/// <summary>
/// S5 (ADR-0004 addendum): the SDK starts its runtime lazily, on the first turn, so the adapter sends
/// the user's first prompt and then claims the one runtime process that is a child of this process.
/// These tests run the real start sequence (<see cref="CopilotSessionRuntime"/> and
/// <see cref="RuntimeProcessDiscovery"/>) against a fake agent that starts its process only after the
/// first send. The two real-process tests use <c>Workbench.FakeAgent</c> and the real process table.
/// </summary>
[Collection(SharedStartLock.Name)]
public sealed class FirstTurnClaimTests
{
    private const int Own = 4242;
    private static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(600);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static bool NotWindows => !OperatingSystem.IsWindows();

    private sealed class Broker : IApprovalBroker
    {
        private readonly List<ApprovalRequest> _requests = [];

        public IReadOnlyList<ApprovalRequest> Requests
        {
            get
            {
                lock (_requests)
                {
                    return [.. _requests];
                }
            }
        }

        public IReadOnlyList<ApprovalRequest> Pending => [];

        public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            lock (_requests)
            {
                _requests.Add(request);
            }

            return Task.FromResult(ApprovalResolution.Allowed);
        }

        public void Decide(ApprovalId id, ApprovalDecision decision) => throw new NotSupportedException();
    }

    /// <summary>An in-memory process table that is also the source of the snapshots.</summary>
    private sealed class World : IProcessTable
    {
        private readonly object _gate = new();
        private readonly Dictionary<int, int?> _parents = [];
        private readonly HashSet<int> _alive = [];
        private readonly Dictionary<int, int> _generation = [];
        private readonly List<string> _log = [];

        public List<string> Log
        {
            get
            {
                lock (_gate)
                {
                    return [.. _log];
                }
            }
        }

        public List<int> Killed { get; } = [];

        public void Record(string entry)
        {
            lock (_gate)
            {
                _log.Add(entry);
            }
        }

        public void Spawn(int pid, int? parent)
        {
            lock (_gate)
            {
                _parents[pid] = parent;
                _alive.Add(pid);
                _log.Add("process " + pid.ToString(CultureInfo.InvariantCulture));
            }
        }

        // The process ends and another one starts under the same id (#240: a reused id is never ended).
        public void Reuse(int pid)
        {
            lock (_gate)
            {
                _generation[pid] = _generation.GetValueOrDefault(pid) + 1;
                _alive.Add(pid);
            }
        }

        public bool IsRunning(int pid)
        {
            lock (_gate)
            {
                return _alive.Contains(pid);
            }
        }

        public IReadOnlyList<RuntimeProcess> Snapshot()
        {
            lock (_gate)
            {
                return [.. _alive.Order().Select(pid => new RuntimeProcess(pid, _parents[pid]))];
            }
        }

        public ProcessRecord? Capture(int pid)
        {
            lock (_gate)
            {
                return _alive.Contains(pid) ? new ProcessRecord(pid, StartOf(pid), null) : null;
            }
        }

        public bool IsAlive(ProcessRecord record)
        {
            lock (_gate)
            {
                return _alive.Contains(record.Pid) && record.StartTimeUtc == StartOf(record.Pid);
            }
        }

        // Like the real table: a record of an earlier process under a reused id ends nothing.
        public void KillTree(ProcessRecord record)
        {
            lock (_gate)
            {
                if (record.StartTimeUtc == StartOf(record.Pid) && _alive.Remove(record.Pid))
                {
                    Killed.Add(record.Pid);
                    _log.Add("kill " + record.Pid.ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        private DateTimeOffset StartOf(int pid) => DateTimeOffset.UnixEpoch.AddSeconds(_generation.GetValueOrDefault(pid));
    }

    /// <summary>A table whose kill always fails, over a <see cref="World"/>.</summary>
    private sealed class FailingKillTable(World world) : IProcessTable
    {
        public int Attempts { get; private set; }

        public ProcessRecord? Capture(int pid) => world.Capture(pid);

        public bool IsAlive(ProcessRecord record) => world.IsAlive(record);

        public void KillTree(ProcessRecord record)
        {
            Attempts++;
            throw new Win32Exception(1, "Operation not permitted");
        }
    }

    private sealed class Host(CopilotHostSetup setup, Func<CopilotHostSetup, Task> onTurn, Action<string> log, Func<Task>? onDispose) : ICopilotAgentHost
    {
        public Task CreateSessionAsync(CancellationToken ct)
        {
            log("create");
            return Task.CompletedTask;
        }

        public Task RunTurnAsync(string input, CancellationToken ct)
        {
            log("send");
            return onTurn(setup);
        }

        public async ValueTask DisposeAsync()
        {
            log("dispose");
            if (onDispose is not null)
            {
                await onDispose();
            }
        }
    }

    private sealed class Rig
    {
        public Rig(Func<CopilotHostSetup, Task> onTurn, World? world = null, Func<Task>? onDispose = null, IProcessTable? table = null, Func<IReadOnlyList<RuntimeProcess>>? snapshot = null, bool readable = true)
        {
            World = world ?? new World();
            var current = World;
            var created = 0;
            Seams = new RuntimeSeams
            {
                ParentPidReadable = readable,
                VerifyExecutable = () => "/verified/copilot-runtime",
                Snapshot = _ =>
                {
                    return () =>
                    {
                        var seen = (snapshot ?? current.Snapshot)();
                        current.Record("snapshot");
                        return seen;
                    };
                },
                Table = table ?? World,
                OwnPid = Own,
                ClaimWait = Wait,
                Hosts = setup =>
                {
                    Interlocked.Increment(ref created);
                    current.Record("handler-installed");
                    return new Host(setup, onTurn, current.Record, onDispose);
                },
            };
            Runtime = new CopilotSessionRuntime(new RuntimeLaunchCheck(), null, null, null, Seams);
            HostsCreated = () => Volatile.Read(ref created);
        }

        public World World { get; }

        public RuntimeSeams Seams { get; }

        public CopilotSessionRuntime Runtime { get; }

        public Func<int> HostsCreated { get; }

        public Broker Broker { get; } = new();

        public Task<IRuntimeSession> StartAsync(CancellationToken ct) => Runtime.StartAsync(
            new SessionStartRequest { WorkingDirectory = Path.GetTempPath(), ApprovalBroker = Broker, Prompt = "do the thing" },
            ct);
    }

    private static int At(List<string> log, string entry)
    {
        var index = log.IndexOf(entry);
        Assert.True(index >= 0, entry + " was never logged.");
        return index;
    }

    private static PermissionRequestShell Shell() => new()
    {
        CanOfferSessionApproval = true,
        Commands = [],
        FullCommandText = "echo hi",
        HasWriteFileRedirection = false,
        Intention = "say hi",
        PossiblePaths = [],
        PossibleUrls = [],
        ToolCallId = "call-1",
    };

    // 1
    [Fact]
    public async Task TheProcessAppearsOnlyAfterTheFirstSendAndIsClaimedThen()
    {
        var world = new World();
        var rig = new Rig(async _ =>
        {
            await Task.Delay(150, Ct);
            world.Spawn(77, Own);
        }, world);

        Assert.Empty(world.Snapshot());
        await using var session = await rig.StartAsync(Ct);

        Assert.Equal([77], session.ProcessIds);
        var log = world.Log;
        Assert.True(At(log, "send") < At(log, "process 77"), "The runtime process did not exist before the first send.");
        Assert.DoesNotContain("dispose", log);
    }

    // 2
    [Fact]
    public async Task NoProcessWithinTheTimeBoxRefusesTheStartAndDisposesTheAgent()
    {
        var rig = new Rig(_ => Task.CompletedTask);

        var error = await Assert.ThrowsAsync<RuntimeStartException>(() => rig.StartAsync(Ct));

        Assert.Contains("not found", error.Message, StringComparison.Ordinal);
        Assert.Contains("dispose", rig.World.Log);
        Assert.Empty(rig.Broker.Requests);
    }

    // 3
    [Fact]
    public async Task MoreThanOneOwnedProcessRefusesAndKillsBothButAForeignParentIsIgnoredAndLeftAlone()
    {
        var world = new World();
        world.Spawn(5, 1); // Another Workbench window's runtime: right path, other parent.
        var rig = new Rig(_ =>
        {
            world.Spawn(10, Own);
            world.Spawn(11, Own);
            return Task.CompletedTask;
        }, world);

        var error = await Assert.ThrowsAsync<RuntimeStartException>(() => rig.StartAsync(Ct));

        Assert.Contains("More than one", error.Message, StringComparison.Ordinal);
        Assert.Contains("dispose", world.Log);
        Assert.False(world.IsRunning(10));
        Assert.False(world.IsRunning(11));
        Assert.True(world.IsRunning(5), "A process with another parent must never be killed.");
        Assert.DoesNotContain(5, world.Killed);
    }

    [Fact]
    public async Task OneOwnedProcessIsClaimedWhileAForeignParentOneIsNeitherClaimedNorKilled()
    {
        var world = new World();
        world.Spawn(5, 1);
        var rig = new Rig(_ =>
        {
            world.Spawn(10, Own);
            world.Spawn(6, 1);
            return Task.CompletedTask;
        }, world);

        await using var session = await rig.StartAsync(Ct);

        Assert.Equal([10], session.ProcessIds);
        Assert.True(world.IsRunning(5));
        Assert.True(world.IsRunning(6));
        Assert.Empty(world.Killed);
    }

    [Fact]
    public async Task AProcessThatWasRunningBeforeTheSendIsNeverClaimed()
    {
        var world = new World();
        world.Spawn(5, Own); // Ours by parentage, but it predates this start.
        var rig = new Rig(_ => Task.CompletedTask, world);

        await Assert.ThrowsAsync<RuntimeStartException>(() => rig.StartAsync(Ct));

        Assert.True(world.IsRunning(5));
    }

    // 4
    [Fact]
    public async Task APermissionRequestBeforeTheClaimIsHeldThenPutToTheBrokerOnlyAfterTheClaim()
    {
        var world = new World();
        Task<PermissionDecision>? decision = null;
        Broker? broker = null;
        int seenByBrokerBeforeClaim = -1;
        var rig = new Rig(async setup =>
        {
            decision = setup.PermissionHandler(Shell(), new PermissionInvocation());
            await Task.Delay(250, Ct);
            seenByBrokerBeforeClaim = broker!.Requests.Count;
            world.Spawn(77, Own);
        }, world);
        broker = rig.Broker;

        await using var session = await rig.StartAsync(Ct);
        var answered = await decision!.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.Equal(0, seenByBrokerBeforeClaim);
        Assert.Single(rig.Broker.Requests);
        Assert.IsType<PermissionDecisionApproveOnce>(answered);
    }

    [Fact]
    public async Task APermissionRequestHeldBeforeAFailedClaimIsRejectedAndNeverReachesTheBroker()
    {
        Task<PermissionDecision>? decision = null;
        var rig = new Rig(setup =>
        {
            decision = setup.PermissionHandler(Shell(), new PermissionInvocation());
            return Task.CompletedTask;
        });

        await Assert.ThrowsAsync<RuntimeStartException>(() => rig.StartAsync(Ct));
        var answered = await decision!.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        Assert.IsType<PermissionDecisionReject>(answered);
        Assert.Empty(rig.Broker.Requests);
    }

    // 8
    [Fact]
    public async Task TheDenyByDefaultHandlerIsInstalledBeforeTheFirstSend()
    {
        var world = new World();
        var rig = new Rig(_ =>
        {
            world.Spawn(77, Own);
            return Task.CompletedTask;
        }, world);

        await using var session = await rig.StartAsync(Ct);

        var log = world.Log;
        Assert.True(At(log, "handler-installed") < At(log, "create"));
        Assert.True(At(log, "create") < At(log, "send"));
    }

    // 9
    [Fact]
    public async Task WhereTheParentCannotBeReadProcessIdsAreUnavailableAndNothingIsStartedOrSent()
    {
        var rig = new Rig(_ => Task.CompletedTask, readable: false);

        Assert.False(rig.Runtime.Capabilities.ProcessIds);
        await Assert.ThrowsAsync<RuntimeStartException>(() => rig.StartAsync(Ct));

        Assert.Equal(0, rig.HostsCreated());
        Assert.DoesNotContain("send", rig.World.Log);
    }

    [Fact]
    public async Task ANewRuntimeProcessWhoseParentCannotBeReadRefusesTheClaimAndIsNotKilled()
    {
        var world = new World();
        var rig = new Rig(_ =>
        {
            world.Spawn(10, null);
            return Task.CompletedTask;
        }, world);

        var error = await Assert.ThrowsAsync<RuntimeStartException>(() => rig.StartAsync(Ct));

        Assert.Contains("could not be read", error.Message, StringComparison.Ordinal);
        Assert.True(world.IsRunning(10), "An unconfirmed process is not ours to kill.");
    }

    [Fact]
    public void TheCapabilityFollowsThePlatform()
    {
        Assert.True(new Rig(_ => Task.CompletedTask).Runtime.Capabilities.ProcessIds);
        Assert.False(new Rig(_ => Task.CompletedTask, readable: false).Runtime.Capabilities.ProcessIds);
    }

    // #187 item 3: Windows and Linux parent-pid reads are WB-036. Until then the shipped runtime (no
    // seams) must report no process ids there and refuse the start before anything is created or sent.
    public static bool NotMacOS => !OperatingSystem.IsMacOS();

    [Fact]
    public void TheShippedRuntimeReadsParentsAndOffersProcessIdsOnMacOSOnly()
    {
        Assert.Equal(OperatingSystem.IsMacOS(), RuntimeProcessDiscovery.ParentPidReadable);
        Assert.Equal(OperatingSystem.IsMacOS(), RuntimeSeams.Real.ParentPidReadable);
        Assert.Equal(OperatingSystem.IsMacOS(), new CopilotSessionRuntime().Capabilities.ProcessIds);
    }

    [Fact(Skip = "Parent pids are readable on macOS; the refusal there is covered with the seam.", SkipUnless = nameof(NotMacOS))]
    public async Task OffMacOSTheShippedRuntimeRefusesEverySessionFailingClosed()
    {
        var runtime = new CopilotSessionRuntime();
        var request = new SessionStartRequest { WorkingDirectory = Path.GetTempPath(), ApprovalBroker = new Broker(), Prompt = "do the thing" };

        var error = await Assert.ThrowsAsync<RuntimeStartException>(() => runtime.StartAsync(request, Ct));

        Assert.Contains("WB-036", error.Message, StringComparison.Ordinal);
    }

    // #187 item 2: the session reports no process id until the claim has succeeded.
    [Fact]
    public async Task ProcessIdsStayEmptyUntilTheClaimAndAfterAFailedOne()
    {
        var world = new World();
        CopilotRuntimeSession? session = null;
        var seen = new List<int>();
        var rig = new Rig(
            async _ =>
            {
                await Task.Delay(250, Ct);
                world.Spawn(77, Own);
            },
            world,
            snapshot: () =>
            {
                lock (seen)
                {
                    seen.Add(session!.ProcessIds.Count);
                }

                return world.Snapshot();
            });
        session = NewSession(rig);

        Assert.Empty(session.ProcessIds);
        await session.OpenAsync(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, "/verified/copilot-runtime", rig.Seams, Ct);
        await using (session)
        {
            Assert.True(seen.Count >= 3, "The claim should have polled while the process did not exist yet (baseline, a poll before it existed, the poll that found it).");
            Assert.All(seen, count => Assert.Equal(0, count));
            Assert.Equal([77], session.ProcessIds);
        }

        var failed = new Rig(_ => Task.CompletedTask);
        await using var refused = NewSession(failed);
        await Assert.ThrowsAsync<RuntimeStartException>(() => refused.OpenAsync(Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, "/verified/copilot-runtime", failed.Seams, Ct));
        Assert.Empty(refused.ProcessIds);
    }

    private static CopilotRuntimeSession NewSession(Rig rig) => new(
        new SessionStartRequest { WorkingDirectory = Path.GetTempPath(), ApprovalBroker = rig.Broker, Prompt = "do the thing" },
        Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
        TimeProvider.System);

    // #187 item 1: Stop lands while the SDK is still spawning its runtime inside the first turn. The
    // spawn cannot be cancelled and completes after the dispose; the sweep must still see and end it.
    [Fact]
    public async Task StopWhileTheFirstTurnIsSpawningEndsTheProcessThatAppearsAfterTheDispose()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var world = new World();
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var spawn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rig = new Rig(
            async _ =>
            {
                sending.TrySetResult();
                await spawn.Task; // Ignores cancellation, like a Process.Start already under way.
                world.Spawn(77, Own);
            },
            world,
            onDispose: () =>
            {
                // The spawn finishes only after the agent has been disposed.
                _ = Task.Run(async () =>
                {
                    await Task.Delay(200, CancellationToken.None);
                    spawn.TrySetResult();
                });
                return Task.CompletedTask;
            });

        var starting = rig.StartAsync(cancel.Token);
        await sending.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);

        // Ended before the stop returned: the sweep ran after the turn had settled, not before.
        Assert.Contains(77, world.Killed);
        Assert.False(world.IsRunning(77));
        var log = world.Log;
        Assert.True(At(log, "dispose") < At(log, "process 77"), "The process must have appeared after the dispose for this test to mean anything.");
    }

    /// <summary>Collects log entries so a test can see what was reported, at which level.</summary>
    private sealed class Logs : Microsoft.Extensions.Logging.ILoggerFactory, Microsoft.Extensions.Logging.ILogger
    {
        private readonly List<(Microsoft.Extensions.Logging.LogLevel Level, string Name, string Message)> _entries = [];

        public IReadOnlyList<(Microsoft.Extensions.Logging.LogLevel Level, string Name, string Message)> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        public bool Has(Microsoft.Extensions.Logging.LogLevel level, string name, string text) =>
            Entries.Any(entry => entry.Level == level && entry.Name == name && entry.Message.Contains(text, StringComparison.Ordinal));

        public Microsoft.Extensions.Logging.ILogger CreateLogger(string categoryName) => this;

        public void AddProvider(Microsoft.Extensions.Logging.ILoggerProvider provider)
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_entries)
            {
                _entries.Add((logLevel, eventId.Name ?? string.Empty, formatter(state, exception)));
            }
        }

        public void Dispose()
        {
        }
    }

    /// <summary>The fake world's table, but a process listed in <see cref="Stubborn"/> ignores a kill.</summary>
    private sealed class StubbornTable(World world) : IProcessTable
    {
        public volatile bool Stubborn = true;

        public ProcessRecord? Capture(int pid) => world.Capture(pid);

        public bool IsAlive(ProcessRecord record) => world.IsAlive(record);

        public void KillTree(ProcessRecord record)
        {
            if (!Stubborn)
            {
                world.KillTree(record);
            }
        }
    }

    private static CopilotSessionRuntime RuntimeFor(RuntimeSeams seams, Logs? logs = null) =>
        new(new RuntimeLaunchCheck(), logs, null, null, seams);

    private static SessionStartRequest Request(Rig rig) =>
        new() { WorkingDirectory = Path.GetTempPath(), ApprovalBroker = rig.Broker, Prompt = "do the thing" };

    private static async Task Until(Func<bool> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), "Timed out waiting until " + what + ".");
            await Task.Delay(20, Ct);
        }
    }

    // Lets the late clean-up of a test finish, so the adapter-wide start lock is free for the next test.
    private static Task CleanupFinished() => RuntimeProcessDiscovery.PendingCleanup.WaitAsync(TimeSpan.FromSeconds(20), Ct);

    // #187 item 1, the bound: a first turn that has not settled within the wait does not hold the
    // stop forever. The stop is refused as unconfirmed (not reported clean), and no other start may
    // begin until the turn has settled and a sweep after that has ended the late runtime.
    [Fact]
    public async Task AFirstTurnThatSettlesLateRefusesTheStopAsUnconfirmedAndIsSweptLate()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var world = new World();
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var spawn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var rig = new Rig(
                async _ =>
                {
                    sending.TrySetResult();
                    await spawn.Task;
                    world.Spawn(77, Own);
                },
                world);
            var runtime = RuntimeFor(rig.Seams with { Cleanup = new CleanupLimits { TurnSettle = TimeSpan.FromMilliseconds(100), LateSweepInterval = TimeSpan.FromMilliseconds(50) } });

            var starting = runtime.StartAsync(Request(rig), cancel.Token);
            await sending.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            await cancel.CancelAsync();
            var refused = await Assert.ThrowsAsync<RuntimeStartException>(() => starting);
            Assert.Contains("cannot be confirmed", refused.Message, StringComparison.Ordinal);
            Assert.IsAssignableFrom<OperationCanceledException>(refused.InnerException);
            Assert.Empty(world.Killed);

            // A second start must wait for the lock until the late sweep has run.
            var killedWhenNextStartBegan = -1;
            var next = new Rig(
                _ => Task.CompletedTask,
                snapshot: () =>
                {
                    if (Volatile.Read(ref killedWhenNextStartBegan) < 0)
                    {
                        Volatile.Write(ref killedWhenNextStartBegan, world.Killed.Count);
                    }

                    return [];
                });
            var nextStart = next.StartAsync(Ct);
            await Task.Delay(300, Ct);
            Assert.Equal(-1, Volatile.Read(ref killedWhenNextStartBegan));

            spawn.TrySetResult();
            await Assert.ThrowsAsync<RuntimeStartException>(() => nextStart);

            Assert.Equal([77], world.Killed);
            Assert.False(world.IsRunning(77));
            Assert.Equal(1, killedWhenNextStartBegan);
        }
        finally
        {
            spawn.TrySetResult();
            await CleanupFinished();
        }
    }

    // #187 R2: the bound expires, the first sweep finds nothing, the stop is reported, and only then
    // does the spawn complete, inside a turn that never ends. The clean-up keeps sweeping while it
    // holds the lock, so the late process is ended without waiting for the turn.
    [Fact]
    public async Task AProcessThatAppearsAfterTheStopIsEndedEvenThoughTheTurnNeverEnds()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var world = new World();
        var logs = new Logs();
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var spawn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var limits = new CleanupLimits
        {
            TurnSettle = TimeSpan.FromMilliseconds(100),
            Gate = TimeSpan.FromMilliseconds(200),
            LateSweepInterval = TimeSpan.FromMilliseconds(50),
        };
        try
        {
            var rig = new Rig(
                async _ =>
                {
                    sending.TrySetResult();
                    await spawn.Task; // Ignores cancellation, like a Process.Start already under way.
                    world.Spawn(77, Own);
                    await never.Task; // And then the turn never ends.
                },
                world);

            var starting = RuntimeFor(rig.Seams with { Cleanup = limits }, logs).StartAsync(Request(rig), cancel.Token);
            await sending.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            await cancel.CancelAsync();
            await Assert.ThrowsAsync<RuntimeStartException>(() => starting);
            Assert.Empty(world.Killed);
            Assert.True(logs.Has(Microsoft.Extensions.Logging.LogLevel.Warning, "CleanupContinues", "unconfirmed"));

            spawn.TrySetResult();
            await Until(() => world.Killed.Contains(77), "the late process was killed");
            Assert.False(world.IsRunning(77));
            Assert.False(never.Task.IsCompleted);
            Assert.True(logs.Has(Microsoft.Extensions.Logging.LogLevel.Warning, "LateRuntimeEnded", "77"));

            // The turn still has not ended, so the lock is still held: a new start is refused within
            // its bound, names why, and sends nothing.
            var next = new Rig(_ => Task.CompletedTask);
            var waited = Stopwatch.StartNew();
            var refused = await Assert.ThrowsAsync<RuntimeStartException>(() => RuntimeFor(next.Seams with { Cleanup = limits }).StartAsync(Request(next), Ct));
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(5), "The refusal must come within the lock's bound, not after the clean-up.");
            Assert.Contains("first turn has not ended", refused.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("send", next.World.Log);
            Assert.False(RuntimeProcessDiscovery.PendingCleanup.IsCompleted);
        }
        finally
        {
            spawn.TrySetResult();
            never.TrySetResult();
            await CleanupFinished();
        }

        // Once the turn has ended the lock is released and a start proceeds again.
        var afterWorld = new World();
        var after = new Rig(
            async _ =>
            {
                await Task.Delay(50, Ct);
                afterWorld.Spawn(88, Own);
            },
            afterWorld);
        await using var session = await after.StartAsync(Ct);
        Assert.Equal([88], session.ProcessIds);
    }

    // #187 R1: a process that survives the late sweep is not dropped. It is logged as an error with
    // its id, every start refused meanwhile names it, and the clean-up keeps trying until it is gone.
    [Fact]
    public async Task AProcessThatSurvivesTheLateSweepIsLoggedAsAnErrorAndNamedInEveryRefusal()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var world = new World();
        var table = new StubbornTable(world);
        var logs = new Logs();
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var spawn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var limits = new CleanupLimits
        {
            TurnSettle = TimeSpan.FromMilliseconds(100),
            Gate = TimeSpan.FromMilliseconds(200),
            Sweep = TimeSpan.FromMilliseconds(100),
            LateSweepInterval = TimeSpan.FromMilliseconds(50),
        };
        try
        {
            var rig = new Rig(
                async _ =>
                {
                    sending.TrySetResult();
                    await spawn.Task;
                    world.Spawn(77, Own);
                },
                world,
                table: table);

            var starting = RuntimeFor(rig.Seams with { Cleanup = limits }, logs).StartAsync(Request(rig), cancel.Token);
            await sending.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            await cancel.CancelAsync();
            await Assert.ThrowsAsync<RuntimeStartException>(() => starting);

            spawn.TrySetResult();
            await Until(() => logs.Has(Microsoft.Extensions.Logging.LogLevel.Error, "SurvivedStop", "77"), "the survivor was logged as an error");
            Assert.True(world.IsRunning(77));

            var next = new Rig(_ => Task.CompletedTask);
            var refused = await Assert.ThrowsAsync<RuntimeStartException>(() => RuntimeFor(next.Seams with { Cleanup = limits }).StartAsync(Request(next), Ct));
            Assert.Contains("process 77", refused.Message, StringComparison.Ordinal);
            Assert.Contains("still running", refused.Message, StringComparison.Ordinal);
            Assert.False(RuntimeProcessDiscovery.PendingCleanup.IsCompleted);
        }
        finally
        {
            table.Stubborn = false;
            spawn.TrySetResult();
            await CleanupFinished();
        }

        // It kept trying: once the kill works the process is gone and the lock is free.
        Assert.False(world.IsRunning(77));
        Assert.Contains(77, world.Killed);
    }

    // #187 advisory: a new process with the verified path whose parent cannot be read is reported,
    // never killed, because it cannot be shown to be ours.
    [Fact]
    public async Task ANewRuntimeWhoseParentCannotBeReadIsReportedButLeftAlone()
    {
        var world = new World();
        var logs = new Logs();
        var rig = new Rig(_ =>
        {
            world.Spawn(88, null);
            return Task.CompletedTask;
        }, world);

        var error = await Assert.ThrowsAsync<RuntimeStartException>(() => RuntimeFor(rig.Seams, logs).StartAsync(Request(rig), Ct));

        Assert.Contains("could not be read", error.Message, StringComparison.Ordinal);
        Assert.True(logs.Has(Microsoft.Extensions.Logging.LogLevel.Warning, "ParentUnreadable", "88"));
        Assert.True(world.IsRunning(88));
        Assert.Empty(world.Killed);
    }

    // #187 N1: the first sweep throws (process enumeration failed) while the first turn has not
    // ended. Nothing was confirmed, so the start is refused as unconfirmed, the lock stays held by
    // the late clean-up, a second start is refused having sent nothing, and the clean-up still ends
    // a process that appears once enumeration works again.
    [Fact]
    public async Task ASweepThatThrowsBeforeTheTurnHasEndedKeepsTheLockAndTheLateCleanupRuns()
    {
        var world = new World();
        var logs = new Logs();
        var throwing = 0;
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var limits = new CleanupLimits
        {
            TurnSettle = TimeSpan.FromMilliseconds(100),
            Gate = TimeSpan.FromMilliseconds(200),
            LateSweepInterval = TimeSpan.FromMilliseconds(50),
        };
        try
        {
            var rig = new Rig(
                async _ =>
                {
                    Volatile.Write(ref throwing, 1); // Every snapshot after the baseline fails.
                    sending.TrySetResult();
                    await never.Task; // The turn does not end.
                },
                world,
                snapshot: () => Volatile.Read(ref throwing) != 0
                    ? throw new Win32Exception("Process enumeration failed.")
                    : world.Snapshot());

            var refused = await Assert.ThrowsAsync<RuntimeStartException>(() => RuntimeFor(rig.Seams with { Cleanup = limits }, logs).StartAsync(Request(rig), Ct));
            Assert.Contains("cannot be confirmed", refused.Message, StringComparison.Ordinal);
            Assert.True(logs.Has(Microsoft.Extensions.Logging.LogLevel.Error, "LateSweepFailed", nameof(Win32Exception)));
            Assert.False(RuntimeProcessDiscovery.PendingCleanup.IsCompleted, "The late clean-up must hold the lock.");

            // The lock is held: a second start is refused within its bound and sends nothing.
            var next = new Rig(_ => Task.CompletedTask);
            var waited = Stopwatch.StartNew();
            var second = await Assert.ThrowsAsync<RuntimeStartException>(() => RuntimeFor(next.Seams with { Cleanup = limits }).StartAsync(Request(next), Ct));
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(5), "The refusal must come within the lock's bound.");
            Assert.Contains("could not check", second.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("send", next.World.Log);

            // The late clean-up keeps sweeping: once enumeration works, a late child is ended while
            // the turn still has not.
            Volatile.Write(ref throwing, 0);
            world.Spawn(77, Own);
            await Until(() => world.Killed.Contains(77), "the late clean-up killed the late process");
            Assert.False(world.IsRunning(77));
            Assert.False(never.Task.IsCompleted);
            Assert.False(RuntimeProcessDiscovery.PendingCleanup.IsCompleted);
        }
        finally
        {
            Volatile.Write(ref throwing, 0);
            sending.TrySetResult();
            never.TrySetResult();
            await CleanupFinished();
        }
    }

    // #187 N1, the common case (Kane R-K2): the first turn spawns our runtime and ends within its
    // bound, and then the first sweep throws. The turn has settled, but nothing was confirmed, so the
    // start is refused as unconfirmed, the late clean-up takes the lock and keeps sweeping, a second
    // start is refused having sent nothing, and the runtime is ended once enumeration works again.
    [Fact]
    public async Task ASweepThatThrowsAfterTheTurnHasEndedInTimeKeepsTheLockAndTheLateCleanupEndsTheRuntime()
    {
        var world = new World();
        var logs = new Logs();
        var throwing = 0;
        var limits = new CleanupLimits
        {
            TurnSettle = TimeSpan.FromMilliseconds(100),
            Gate = TimeSpan.FromMilliseconds(200),
            LateSweepInterval = TimeSpan.FromMilliseconds(50),
        };
        try
        {
            var rig = new Rig(
                _ =>
                {
                    world.Spawn(77, Own);
                    Volatile.Write(ref throwing, 1); // Every snapshot after the baseline fails.
                    return Task.CompletedTask; // The turn ends at once, well within its bound.
                },
                world,
                snapshot: () => Volatile.Read(ref throwing) != 0
                    ? throw new Win32Exception("Process enumeration failed.")
                    : world.Snapshot());

            var refused = await Assert.ThrowsAsync<RuntimeStartException>(() => RuntimeFor(rig.Seams with { Cleanup = limits }, logs).StartAsync(Request(rig), Ct));
            Assert.Contains("clean-up sweep of the Copilot runtime failed", refused.Message, StringComparison.Ordinal);
            Assert.Contains("cannot be confirmed", refused.Message, StringComparison.Ordinal);
            Assert.True(logs.Has(Microsoft.Extensions.Logging.LogLevel.Error, "LateSweepFailed", nameof(Win32Exception)));
            Assert.False(RuntimeProcessDiscovery.PendingCleanup.IsCompleted, "The late clean-up must hold the lock although the turn has settled.");
            Assert.True(world.IsRunning(77));
            Assert.Empty(world.Killed);

            // The lock is held: a second start is refused within its bound and sends nothing.
            var next = new Rig(_ => Task.CompletedTask);
            var waited = Stopwatch.StartNew();
            var second = await Assert.ThrowsAsync<RuntimeStartException>(() => RuntimeFor(next.Seams with { Cleanup = limits }).StartAsync(Request(next), Ct));
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(5), "The refusal must come within the lock's bound.");
            Assert.Contains("could not check", second.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("send", next.World.Log);
            Assert.True(world.IsRunning(77));

            // The late clean-up kept sweeping: once enumeration works, it ends 77 and lets go of the lock.
            Volatile.Write(ref throwing, 0);
            await Until(() => world.Killed.Contains(77), "the late clean-up killed the runtime");
            Assert.False(world.IsRunning(77));
        }
        finally
        {
            Volatile.Write(ref throwing, 0);
            await CleanupFinished();
        }

        // The lock was released: a start proceeds again.
        var afterWorld = new World();
        var after = new Rig(
            async _ =>
            {
                await Task.Delay(50, Ct);
                afterWorld.Spawn(88, Own);
            },
            afterWorld);
        await using var session = await after.StartAsync(Ct);
        Assert.Equal([88], session.ProcessIds);
    }

    // #187 N2: the sweep keeps throwing after the first turn has ended. The clean-up holds the lock
    // and retries, but waits its full interval between sweeps rather than spinning on the ended turn.
    [Fact]
    public async Task ASweepThatKeepsThrowingAfterTheTurnHasEndedPacesItself()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var world = new World();
        var throwing = 0;
        var failedSweeps = 0;
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var interval = TimeSpan.FromMilliseconds(100);
        var limits = new CleanupLimits { TurnSettle = TimeSpan.FromMilliseconds(100), Gate = TimeSpan.FromMilliseconds(200), LateSweepInterval = interval };
        try
        {
            var rig = new Rig(
                async _ =>
                {
                    sending.TrySetResult();
                    await ending.Task;
                },
                world,
                snapshot: () =>
                {
                    if (Volatile.Read(ref throwing) != 0)
                    {
                        Interlocked.Increment(ref failedSweeps);
                        throw new Win32Exception("Process enumeration failed.");
                    }

                    return world.Snapshot();
                });

            var starting = RuntimeFor(rig.Seams with { Cleanup = limits }).StartAsync(Request(rig), cancel.Token);
            await sending.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            await cancel.CancelAsync();
            await Assert.ThrowsAsync<RuntimeStartException>(() => starting);

            Volatile.Write(ref throwing, 1);
            ending.TrySetResult();
            await Until(() => Volatile.Read(ref failedSweeps) > 0, "a sweep failed after the turn ended");

            var from = Volatile.Read(ref failedSweeps);
            var window = TimeSpan.FromSeconds(1);
            await Task.Delay(window, Ct);
            var sweeps = Volatile.Read(ref failedSweeps) - from;

            // About window / interval = 10; a spinning loop does many thousands.
            Assert.InRange(sweeps, 2, 25);
            Assert.False(RuntimeProcessDiscovery.PendingCleanup.IsCompleted, "A failed sweep confirms nothing, so the lock stays held.");
        }
        finally
        {
            Volatile.Write(ref throwing, 0);
            sending.TrySetResult();
            ending.TrySetResult();
            await CleanupFinished();
        }
    }

    // #187 N2: the thread that completes the first turn is not taken over by the clean-up loop, even
    // when the turn's continuations run synchronously and every sweep throws.
    [Fact]
    public async Task EndingTheTurnReturnsPromptlyEvenWhileEverySweepThrows()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var world = new World();
        var throwing = 0;
        var completer = -1;
        var inlineSweeps = 0;
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ending = new TaskCompletionSource(); // Continuations run inline on the completing thread.
        var limits = new CleanupLimits
        {
            TurnSettle = TimeSpan.FromMilliseconds(100),
            Gate = TimeSpan.FromMilliseconds(200),
            LateSweepInterval = TimeSpan.FromSeconds(2), // Within the window below, only the turn's end wakes the loop.
        };
        try
        {
            var rig = new Rig(
                async _ =>
                {
                    sending.TrySetResult();
                    await ending.Task;
                },
                world,
                snapshot: () =>
                {
                    if (Volatile.Read(ref completer) == Environment.CurrentManagedThreadId)
                    {
                        Interlocked.Increment(ref inlineSweeps); // A sweep inside TrySetResult.
                    }

                    return Volatile.Read(ref throwing) != 0
                        ? throw new Win32Exception("Process enumeration failed.")
                        : world.Snapshot();
                });

            var starting = RuntimeFor(rig.Seams with { Cleanup = limits }).StartAsync(Request(rig), cancel.Token);
            await sending.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            await cancel.CancelAsync();
            await Assert.ThrowsAsync<RuntimeStartException>(() => starting);

            // Let the loop's first sweep pass, so it is waiting on the turn.
            await Task.Delay(200, Ct);
            Volatile.Write(ref throwing, 1);
            var completing = Task.Run(
                () =>
                {
                    Volatile.Write(ref completer, Environment.CurrentManagedThreadId);
                    ending.TrySetResult();
                    Volatile.Write(ref completer, -1);
                },
                Ct);
            await completing.WaitAsync(TimeSpan.FromSeconds(2), Ct);
            Assert.Equal(0, Volatile.Read(ref inlineSweeps));
            Assert.False(RuntimeProcessDiscovery.PendingCleanup.IsCompleted);
        }
        finally
        {
            Volatile.Write(ref completer, -1);
            Volatile.Write(ref throwing, 0);
            sending.TrySetResult();
            ending.TrySetResult();
            await CleanupFinished();
        }
    }

    // 5, with the real process table
    [Fact(Skip = "Needs the real process table and the OS parent: not run on Windows (ADR-0004 addendum).", SkipUnless = nameof(NotWindows))]
    public async Task StopBeforeTheClaimCancelsTheSendKillsAProcessTheDisposeLeftAndLeavesNoOrphan()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await using var real = new RealRuntimeProcess();
        var started = new TaskCompletionSource();

        // The process exists, but the poll has not seen it yet: it becomes visible once Stop has been asked.
        var rig = new Rig(
            async _ =>
            {
                await real.StartAsync(Ct);
                started.TrySetResult();
            },
            table: new SystemProcessTable(),
            snapshot: () => cancel.IsCancellationRequested ? real.Snapshot() : []);

        var starting = rig.StartAsync(cancel.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assert.True(real.IsRunning);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);

        Assert.Contains("dispose", rig.World.Log);
        real.AssertGone();
    }

    // 7
    [Fact(Skip = "Needs the real process table and the OS parent: not run on Windows (ADR-0004 addendum).", SkipUnless = nameof(NotWindows))]
    public async Task AFailedStartLeavesNoProcessEvenWhenTheDisposeDoesNotEndIt()
    {
        await using var real = new RealRuntimeProcess();

        // No process is seen in time, so the claim fails with the process alive and the dispose does not end it.
        // It becomes visible to the sweep once the agent has been disposed (the poll had simply not seen it).
        var disposed = false;
        var rig = new Rig(
            _ => real.StartAsync(Ct),
            onDispose: () =>
            {
                Volatile.Write(ref disposed, true);
                return Task.CompletedTask;
            },
            table: new SystemProcessTable(),
            snapshot: () => Volatile.Read(ref disposed) ? real.Snapshot() : []);

        await Assert.ThrowsAsync<RuntimeStartException>(() => rig.StartAsync(Ct));

        real.AssertGone();
    }

    // #240: the SDK's dispose calls Process.Kill(entireProcessTree: true), which stops the tree first on
    // macOS. The session ends the claimed tree with ProcessTree.Kill (through the table) before that.
    [Fact]
    public async Task StopEndsTheClaimedRuntimeTreeBeforeTheSdkClientIsDisposed()
    {
        var world = new World();
        var rig = new Rig(_ =>
        {
            world.Spawn(77, Own);
            return Task.CompletedTask;
        }, world);

        var session = await rig.StartAsync(Ct);
        await session.StopAsync(Ct);

        var log = world.Log;
        Assert.Equal([77], world.Killed);
        Assert.True(At(log, "kill 77") < At(log, "dispose"), "The SDK client was disposed before the claimed runtime tree was ended.");
        await session.DisposeAsync();
        Assert.Equal([77], world.Killed);
    }

    [Fact]
    public async Task DisposeWithoutAStopAlsoEndsTheClaimedRuntimeTreeFirst()
    {
        var world = new World();
        var rig = new Rig(_ =>
        {
            world.Spawn(77, Own);
            return Task.CompletedTask;
        }, world);

        var session = await rig.StartAsync(Ct);
        await session.DisposeAsync();

        var log = world.Log;
        Assert.True(At(log, "kill 77") < At(log, "dispose"), "The SDK client was disposed before the claimed runtime tree was ended.");
    }

    [Fact]
    public async Task AnIdReusedAfterTheClaimIsNotEndedByTheStop()
    {
        var world = new World();
        var rig = new Rig(_ =>
        {
            world.Spawn(77, Own);
            return Task.CompletedTask;
        }, world);

        var session = await rig.StartAsync(Ct);
        world.Reuse(77);
        await session.StopAsync(Ct);

        Assert.Empty(world.Killed);
        Assert.True(world.IsRunning(77), "A process that only reuses the claimed id was ended.");
        Assert.Contains("dispose", world.Log);
    }

    [Fact]
    public async Task AKillThatFailsBeforeTheDisposeStillDisposesTheSdkClient()
    {
        var world = new World();
        var table = new FailingKillTable(world);
        var rig = new Rig(_ =>
        {
            world.Spawn(77, Own);
            return Task.CompletedTask;
        }, world, table: table);

        var session = await rig.StartAsync(Ct);
        await session.StopAsync(Ct);

        Assert.Equal(1, table.Attempts);
        Assert.Contains("dispose", world.Log);
        await session.DisposeAsync();
        Assert.Equal(1, table.Attempts);
    }

    [Fact(Skip = "Needs the real process table and the OS parent: not run on Windows (ADR-0004 addendum).", SkipUnless = nameof(NotWindows))]
    public async Task StoppingAClaimedRealRuntimeEndsItAndItsChildBeforeTheSdkClientIsDisposed()
    {
        await using var real = new RealRuntimeProcess();
        bool? goneAtDispose = null;
        var rig = new Rig(
            _ => real.StartAsync(Ct),
            onDispose: () =>
            {
                // Nothing here ends the process: it is gone only if the session ended it before the dispose.
                goneAtDispose = real.WaitGone(TimeSpan.FromSeconds(10));
                return Task.CompletedTask;
            },
            table: new SystemProcessTable(),

            // The claim sees the runtime only once it has reported its child, so the stop has a tree to end,
            // not just a root (Kane R1 on #246): a root-only kill would leave the child for the SDK to stop.
            snapshot: real.SnapshotOnceTheChildIsReported);

        var session = await rig.StartAsync(Ct);
        Assert.True(real.IsRunning);
        Assert.True(real.IsChildRunning, "The runtime's child was not running before the stop.");
        await session.StopAsync(Ct);

        Assert.True(goneAtDispose, "The runtime or its child was still running when the SDK client was disposed.");
        real.AssertGone();
    }

    // The real agent process, started by the fake agent host.
    private sealed class RealRuntimeProcess : IAsyncDisposable
    {
        private Process? _agent;
        private int _child;

        public bool IsStarted => _agent is not null;

        public bool IsRunning => _agent is { } agent && !agent.HasExited;

        public async Task StartAsync(CancellationToken ct)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Workbench.FakeAgent");
            var start = new ProcessStartInfo(path) { UseShellExecute = false, RedirectStandardOutput = true };
            start.ArgumentList.Add("agent");
            start.ArgumentList.Add("120");
            _agent = Process.Start(start) ?? throw new InvalidOperationException("The fake agent did not start.");
            var line = await _agent.StandardOutput.ReadLineAsync(ct) ?? throw new InvalidOperationException("The fake agent reported nothing.");
            Volatile.Write(ref _child, int.Parse(line.Split(' ')[2], CultureInfo.InvariantCulture));
        }

        public bool IsChildRunning => ChildRunning();

        public IReadOnlyList<RuntimeProcess> Snapshot() =>
            _agent is { } agent && !agent.HasExited ? [new RuntimeProcess(agent.Id, Own)] : [];

        // Empty until the agent has reported a running child.
        public IReadOnlyList<RuntimeProcess> SnapshotOnceTheChildIsReported() =>
            ChildRunning() ? Snapshot() : [];

        public bool WaitGone(TimeSpan timeout)
        {
            var deadline = Stopwatch.StartNew();
            while ((IsRunning || ChildRunning()) && deadline.Elapsed < timeout)
            {
                Thread.Sleep(25);
            }

            return !IsRunning && !ChildRunning();
        }

        public void AssertGone()
        {
            Assert.NotNull(_agent);
            Assert.True(_agent.WaitForExit(TimeSpan.FromSeconds(10)), "The runtime process outlived the failed start.");
            var deadline = Stopwatch.StartNew();
            while (ChildRunning() && deadline.Elapsed < TimeSpan.FromSeconds(10))
            {
                Thread.Sleep(50);
            }

            Assert.False(ChildRunning(), "The runtime's child outlived the failed start.");
        }

        public ValueTask DisposeAsync()
        {
            try
            {
                if (_agent is not null)
                {
                    ProcessTree.Kill(_agent);
                }
            }
            catch (InvalidOperationException)
            {
            }

            _agent?.Dispose();
            if (ChildRunning())
            {
                using var child = Process.GetProcessById(_child);
                ProcessTree.Kill(child);
            }

            return ValueTask.CompletedTask;
        }

        private bool ChildRunning()
        {
            var pid = Volatile.Read(ref _child);
            if (pid == 0)
            {
                return false;
            }

            try
            {
                using var child = Process.GetProcessById(pid);
                return !child.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
