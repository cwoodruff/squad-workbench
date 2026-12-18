using Workbench.Core.Journal;
using Workbench.Core.Runtime.Copilot;
using Workbench.Core.Sessions;

namespace Workbench.Copilot.Tests;

[Collection(SharedStartLock.Name)]
public sealed class ProcessDiscoveryTests
{
    private const int Own = 100;

    private sealed class Table : IProcessTable
    {
        public ProcessRecord? Capture(int pid) => null;

        public bool IsAlive(ProcessRecord record) => false;

        public void KillTree(ProcessRecord record)
        {
        }
    }

    [Fact]
    public async Task ConcurrentStartsAreSerializedSoEachClaimsOnlyItsOwnProcess()
    {
        var running = new List<RuntimeProcess>();
        var gate = new object();
        var inside = 0;
        var maxInside = 0;
        var next = 1000;

        IReadOnlyList<RuntimeProcess> Snapshot()
        {
            lock (gate)
            {
                return [.. running];
            }
        }

        async Task Send()
        {
            var now = Interlocked.Increment(ref inside);
            lock (gate)
            {
                maxInside = Math.Max(maxInside, now);
            }

            await Task.Delay(50);
            lock (gate)
            {
                running.Add(new RuntimeProcess(next++, Own));
            }

            Interlocked.Decrement(ref inside);
        }

        var claims = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            RuntimeProcessDiscovery.StartAndClaimAsync(Snapshot, Own, async () => { await Send(); return Task.CompletedTask; }, () => Task.CompletedTask, new Table(), TimeSpan.FromSeconds(2), CancellationToken.None)));

        Assert.Equal(1, maxInside);
        Assert.All(claims, c => Assert.Single(c));
        Assert.Equal(4, claims.SelectMany(c => c).Distinct().Count());
    }

    [Fact]
    public async Task ACallerThatCancelsWhileWaitingForTheGateSendsNothing()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var sent = false;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RuntimeProcessDiscovery.StartAndClaimAsync(
            () => [],
            Own,
            () =>
            {
                sent = true;
                return Task.FromResult(Task.CompletedTask);
            },
            () => Task.CompletedTask,
            new Table(),
            TimeSpan.FromSeconds(1),
            cancelled.Token));

        Assert.False(sent);
    }

    // #187 R3 (S5): a start waits for the adapter-wide lock only for its bound, then is refused with
    // a reason, having sent nothing.
    [Fact]
    public async Task AStartThatCannotGetTheLockWithinItsBoundIsRefusedAndSendsNothing()
    {
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = RuntimeProcessDiscovery.StartAndClaimAsync(
            () => [],
            Own,
            async () =>
            {
                holding.TrySetResult();
                await release.Task;
                return Task.CompletedTask;
            },
            () => Task.CompletedTask,
            new Table(),
            TimeSpan.FromMilliseconds(100),
            CancellationToken.None);
        try
        {
            await holding.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            var sent = false;
            var waited = System.Diagnostics.Stopwatch.StartNew();

            var refused = await Assert.ThrowsAsync<Workbench.Core.Runtime.RuntimeStartException>(() => RuntimeProcessDiscovery.StartAndClaimAsync(
                () => [],
                Own,
                () =>
                {
                    sent = true;
                    return Task.FromResult(Task.CompletedTask);
                },
                () => Task.CompletedTask,
                new Table(),
                TimeSpan.FromSeconds(1),
                CancellationToken.None,
                new CleanupLimits { Gate = TimeSpan.FromMilliseconds(200) }));

            Assert.False(sent);
            Assert.InRange(waited.Elapsed, TimeSpan.FromMilliseconds(150), TimeSpan.FromSeconds(5));
            Assert.Contains("did not finish within 0.2 s", refused.Message, StringComparison.Ordinal);
        }
        finally
        {
            release.TrySetResult();
            await Assert.ThrowsAsync<Workbench.Core.Runtime.RuntimeStartException>(() => first);
        }
    }
}
