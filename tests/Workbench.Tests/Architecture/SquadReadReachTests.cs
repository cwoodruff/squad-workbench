namespace Workbench.Tests.Architecture;

/// <summary>
/// <see cref="SquadReadReach"/> on fixtures that have the shapes of Kane's two dodges on PR #247,
/// which passed the namespace-based scan: V3, a type in an allowed namespace on the session-start
/// path that reads a document; and V4, a delegate over a read built in the composition root and
/// called elsewhere. Also Kane's F1 and F2 on PR #247: a read in the body of the Squad tab's factory,
/// which is gated and also analyzed as a root. Each fixture is its own universe, so nothing else in
/// this assembly counts.
/// </summary>
[Trait("Category", "WB-056")]
public sealed class SquadReadReachTests
{
    private static readonly HashSet<Type> Seeds = [typeof(IReadFixtureReader)];
    private static readonly HashSet<Type> Roots = [typeof(ReadFixtureRoot), typeof(ReadFixtureTabFactory), typeof(ReadFixtureReadingTabFactory)];
    private static readonly HashSet<Type> Gated = [typeof(ReadFixtureTab), typeof(ReadFixtureTabFactory), typeof(ReadFixtureReadingTabFactory)];

    private static SquadReadReach.Result Analyze() =>
        SquadReadReach.Analyze(
            SquadReadReach.TypesOwnedBy(
                typeof(IReadFixtureReader),
                typeof(ReadFixtureReader),
                typeof(ReadFixtureDetector),
                typeof(ReadFixtureRoot),
                typeof(ReadFixtureWarmUp),
                typeof(ReadFixtureTab),
                typeof(ReadFixtureTabFactory),
                typeof(ReadFixtureReadingTabFactory),
                typeof(ReadFixtureSink),
                typeof(IReadFixtureSource),
                typeof(ReadFixtureScreen)),
            Seeds,
            Roots,
            Gated);

    /// <summary>V3: a type that names a reader can reach a read, whatever its namespace, so it must be pinned.</summary>
    [Fact]
    public void ATypeThatNamesAReaderCanReachARead()
    {
        var readers = Analyze().Readers;

        Assert.Contains(typeof(ReadFixtureDetector), readers);
        Assert.Equal(typeof(IReadFixtureReader).Namespace, typeof(ReadFixtureDetector).Namespace);
        Assert.Contains(typeof(ReadFixtureReader), readers);
    }

    /// <summary>A Workbench interface a reader implements can reach a read too, so a call through it counts.</summary>
    [Fact]
    public void AnInterfaceAReaderImplementsCanReachARead()
    {
        var readers = Analyze().Readers;

        Assert.Contains(typeof(IReadFixtureSource), readers);
        Assert.Contains(typeof(ReadFixtureScreen), readers);
    }

    /// <summary>
    /// V4: the composition root may not call a reader, so a delegate it builds over a read is
    /// reported, whether a <c>Func</c> over the result or a <c>Lazy&lt;object&gt;</c> carries it.
    /// The type that takes the <c>Func</c> names no reader, so the root rule is what catches it.
    /// </summary>
    [Fact]
    public void TheCompositionRootMayNotCallAReaderInALambdaItRegisters()
    {
        var result = Analyze();
        var calls = result.RootCalls.Where(call => call.Owner == typeof(ReadFixtureRoot)).Select(call => call.Member.Name).ToList();

        Assert.Equal(2, calls.Count(name => name == nameof(IReadFixtureReader.ReadAsync)));
        Assert.DoesNotContain(typeof(ReadFixtureWarmUp), result.Readers);
    }

    /// <summary>The composition root may still name and construct readers to register them.</summary>
    [Fact]
    public void TheCompositionRootMayConstructAReader()
    {
        var result = Analyze();

        Assert.Contains(result.BoundaryNames, edge => edge.Owner == typeof(ReadFixtureRoot) && edge.Named == typeof(ReadFixtureReader));
        Assert.DoesNotContain(result.RootCalls, call => call.Member.DeclaringType == typeof(ReadFixtureReader));
        Assert.DoesNotContain(typeof(ReadFixtureRoot), result.Readers);
    }

    /// <summary>
    /// A gated factory that is also a root may name readers and construct the tab, as the Squad tab's
    /// factory does on every detail-screen build, and nothing it does there is reported.
    /// </summary>
    [Fact]
    public void AGatedFactoryAnalyzedAsARootMayConstructTheTab()
    {
        var result = Analyze();

        Assert.Contains(result.BoundaryNames, edge => edge.Owner == typeof(ReadFixtureTabFactory) && edge.Named == typeof(IReadFixtureReader));
        Assert.DoesNotContain(result.RootCalls, call => call.Owner == typeof(ReadFixtureTabFactory));
        Assert.DoesNotContain(typeof(ReadFixtureTabFactory), result.Readers);
    }

    /// <summary>
    /// F1 and F2's shape: a gated factory that is also a root, and that reads in its own body or
    /// opens the tab it builds, is reported for both. As a gated type alone, neither would be.
    /// </summary>
    [Fact]
    public void AGatedFactoryAnalyzedAsARootMayNotCallAReaderOrTheTab()
    {
        var calls = Analyze().RootCalls.Where(call => call.Owner == typeof(ReadFixtureReadingTabFactory)).Select(call => SquadReadReach.Describe(call.Member)).ToList();

        Assert.Contains(SquadReadReach.Name(typeof(IReadFixtureReader)) + "." + nameof(IReadFixtureReader.ReadAsync), calls);
        Assert.Contains(SquadReadReach.Name(typeof(ReadFixtureTab)) + "." + nameof(ReadFixtureTab.Open), calls);
    }

    /// <summary>A delegate the gated tab hands to other code is reported, as code that would run a read unseen.</summary>
    [Fact]
    public void ADelegateTheTabHandsToOtherCodeIsReported()
    {
        var result = Analyze();

        Assert.Contains(result.DelegatesOut, edge => edge.Owner == typeof(ReadFixtureTab) && edge.Member.Name == nameof(ReadFixtureSink.Take));
        Assert.DoesNotContain(typeof(ReadFixtureTab), result.Readers);
    }

    /// <summary>Who names the gated tab, and which members they use, is reported.</summary>
    [Fact]
    public void WhoUsesTheTabAndHowIsReported()
    {
        var result = Analyze();

        Assert.Contains(result.GatedNamers, edge => edge.Owner == typeof(ReadFixtureScreen) && edge.Named == typeof(ReadFixtureTab));
        Assert.Contains(result.GatedUses, use => use.Owner == typeof(ReadFixtureScreen) && use.Member.Name == nameof(ReadFixtureTab.Open));
    }
}

internal interface IReadFixtureReader
{
    public Task<int> ReadAsync();
}

internal sealed class ReadFixtureReader : IReadFixtureReader, IReadFixtureSource
{
    public Task<int> ReadAsync() => Task.FromResult(1);

    public Task<int> NextAsync() => ReadAsync();
}

/// <summary>V3's shape: a detector on the session-start path that reads through the reader.</summary>
internal sealed class ReadFixtureDetector(IReadFixtureReader reader)
{
    public Task<int> DetectAsync() => reader.ReadAsync();
}

/// <summary>V4's shape: the composition root registers delegates that call the reader.</summary>
internal static class ReadFixtureRoot
{
    public static IReadFixtureReader Register() => new ReadFixtureReader();

    public static Func<Task<int>> RegisterWarmUp(IReadFixtureReader reader) => () => reader.ReadAsync();

    public static Lazy<object> RegisterUntyped(IReadFixtureReader reader) => new(() => reader.ReadAsync());
}

/// <summary>V4's consumer: it takes only a <c>Func</c> over the result and calls it.</summary>
internal sealed class ReadFixtureWarmUp(Func<Task<int>> warm)
{
    public Task<int> CreateAsync() => warm();
}

/// <summary>The gated tab: it may read, but hands a delegate over a read to other code.</summary>
internal sealed class ReadFixtureTab(IReadFixtureReader reader, ReadFixtureSink sink)
{
    public void Open() => sink.Take(() => reader.ReadAsync());
}

/// <summary>The gated tab's factory, which a screen calls on every build: it constructs the tab and nothing more.</summary>
internal sealed class ReadFixtureTabFactory(IReadFixtureReader reader, ReadFixtureSink sink)
{
    public ReadFixtureTab Create() => new(reader, sink);
}

/// <summary>F1 and F2's shape: the factory reads in its own body, and opens the tab it builds.</summary>
internal sealed class ReadFixtureReadingTabFactory(IReadFixtureReader reader, ReadFixtureSink sink)
{
    public ReadFixtureTab Create()
    {
        _ = reader.ReadAsync();
        var tab = new ReadFixtureTab(reader, sink);
        tab.Open();
        return tab;
    }
}

internal sealed class ReadFixtureSink
{
    public Func<Task<int>>? Held { get; private set; }

    public void Take(Func<Task<int>> work) => Held = work;
}

/// <summary>A Workbench interface that only a reader implements.</summary>
internal interface IReadFixtureSource
{
    public Task<int> NextAsync();
}

/// <summary>Calls a reader through <see cref="IReadFixtureSource"/>, and opens the tab.</summary>
internal sealed class ReadFixtureScreen(IReadFixtureSource source, ReadFixtureTab tab)
{
    public Task<int> ShowAsync()
    {
        tab.Open();
        return source.NextAsync();
    }
}
