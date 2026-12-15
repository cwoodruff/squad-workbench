using Workbench.Core.Runtime;
using Workbench.Core.Runtime.Copilot;

namespace Workbench.Copilot.Tests;

public sealed class ProcessDiscoveryTests
{
    [Fact]
    public async Task ConcurrentStartsAreSerializedSoEachClaimsOnlyItsOwnProcess()
    {
        var running = new HashSet<int>();
        var gate = new object();
        var inside = 0;
        var maxInside = 0;
        var next = 100;

        IReadOnlySet<int> Snapshot()
        {
            lock (gate)
            {
                return new HashSet<int>(running);
            }
        }

        async Task Start()
        {
            var now = Interlocked.Increment(ref inside);
            lock (gate)
            {
                maxInside = Math.Max(maxInside, now);
            }

            await Task.Delay(50);
            lock (gate)
            {
                running.Add(next++);
            }

            Interlocked.Decrement(ref inside);
        }

        var claims = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            RuntimeProcessDiscovery.StartAndClaimAsync(Snapshot, Start, TimeSpan.FromSeconds(2), CancellationToken.None)));

        Assert.Equal(1, maxInside);
        Assert.All(claims, c => Assert.Single(c));
        Assert.Equal(4, claims.SelectMany(c => c).Distinct().Count());
    }

    [Fact]
    public async Task MoreThanOneNewProcessRefusesTheClaim()
    {
        var running = new HashSet<int>();

        var error = await Assert.ThrowsAsync<RuntimeStartException>(() => RuntimeProcessDiscovery.StartAndClaimAsync(
            () => new HashSet<int>(running),
            () =>
            {
                running.Add(1);
                running.Add(2);
                return Task.CompletedTask;
            },
            TimeSpan.FromSeconds(1),
            CancellationToken.None));

        Assert.Contains("More than one", error.Message);
    }
}
