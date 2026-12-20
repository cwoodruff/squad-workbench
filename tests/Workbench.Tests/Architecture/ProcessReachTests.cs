namespace Workbench.Tests.Architecture;

/// <summary>
/// The WB-054 AC 3 walk's two guards against code it cannot see, run on fixtures in this assembly
/// (the walk stays inside the start type's assembly): the start type may take only interfaces from
/// that assembly, and code outside the walk may not pass a delegate into reached code.
/// </summary>
public sealed class ProcessReachTests
{
    /// <summary>A delegate parameter on the start type is flagged, whoever builds it.</summary>
    [Fact]
    public void TheStartTypeMayTakeOnlyInterfacesFromItsAssembly()
    {
        var (_, violations, _) = ProcessReach.From(typeof(ReachFixtureProvider));

        Assert.Contains(violations, violation => violation.Contains("..ctor takes System.Func", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("holds System.Func", StringComparison.Ordinal));
    }

    /// <summary>A delegate built by code the walk did not visit (the fixture's composition root) and passed in is flagged.</summary>
    [Fact]
    public void CodeOutsideTheWalkMayNotPassADelegateIn()
    {
        var (reached, violations, _) = ProcessReach.From(typeof(ReachFixtureProvider));

        Assert.DoesNotContain(typeof(ReachFixtureRoot), reached);
        Assert.Contains(violations, violation => violation.StartsWith($"{typeof(ReachFixtureRoot).FullName}.Build -> ", StringComparison.Ordinal)
            && violation.EndsWith("passes a delegate the walk does not visit", StringComparison.Ordinal));
    }
}

internal interface IReachFixtureReader
{
    public int Read();
}

internal sealed class ReachFixtureProvider(IReachFixtureReader reader, Func<int> injected)
{
    public int Read() => reader.Read() + injected();
}

internal static class ReachFixtureRoot
{
    public static ReachFixtureProvider Build(IReachFixtureReader reader) => new(reader, () => 0);
}
