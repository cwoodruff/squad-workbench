using Workbench.Core.Journal;
using Workbench.Core.Runtime.Copilot;
using Workbench.Core.Sessions;

namespace Workbench.Copilot.Tests;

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
}
