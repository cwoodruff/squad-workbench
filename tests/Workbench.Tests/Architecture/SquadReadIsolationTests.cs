using System.Reflection;
using Workbench.Core;
using Workbench.Core.Health;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.Architecture;

/// <summary>
/// M3 design review risk 13, extended for WB-056. After the amendment to decision 1f (#55), a
/// document read or a root resolution can start a <c>squad health</c> run. This class proves, on the
/// compiled Core, App and Cli, where the readers that can do that can be reached from. The readers are
/// <see cref="ISquadDocumentProvider"/>, <see cref="ISquadRosterReader"/>,
/// <see cref="ISquadConfigReader"/>, <see cref="ISquadHealthRunner"/> and, once #55 adds it,
/// <c>ISquadRootResolver</c>.
/// </summary>
/// <remarks>
/// <para>
/// What is proven, using <see cref="SquadReadReach"/>, with every result pinned exactly. A new edge
/// fails, and so does a pinned edge that has gone:
/// </para>
/// <list type="number">
/// <item><description>Exactly the pinned Core types can reach a read. A type reaches one when it names
/// a reader, or when it is a Workbench interface or base class of one. No namespace is exempt, so
/// <c>ProjectDetector</c>, which runs on the session-start path, cannot read a document (Kane #247
/// V3).</description></item>
/// <item><description>The composition root registers readers but calls none of them, in its own code
/// or in a lambda it registers. The one pinned exception is the factory that builds the health
/// runner's state-backend source. So it cannot hand out a delegate that reads, whatever type carries
/// that delegate (Kane #247 V4).</description></item>
/// <item><description>Readers and the Squad tab hand delegates to other Workbench code only through
/// the pinned edges, which are posts to the UI dispatcher.</description></item>
/// <item><description>The Squad tab's types are used only by the pinned callers and members.
/// Compiled XAML may use only their properties.</description></item>
/// </list>
/// <para>
/// What is not proven here: <em>when</em> the Squad tab reads. That it reads only after the user
/// opens it rests on <c>SquadTabTests.SessionStartAndTheDetailScreenReadNothingButDetection</c> and
/// <c>SquadTabTests.NothingIsReadUntilTheTabIsOpenedAndEachDocumentWhenItsTabIsOpened</c>.
/// </para>
/// <para>
/// Remaining gaps, by kind:
/// </para>
/// <list type="bullet">
/// <item><description>G1, reflection. A reader reached by <c>Type.GetType</c>, <c>MethodInfo.Invoke</c>
/// or <c>dynamic</c> names no type in IL.</description></item>
/// <item><description>G2, dispatch through a non-Workbench interface or base class that a reader
/// implements, such as <c>IObserver&lt;T&gt;</c> or <c>IProgress&lt;T&gt;</c>. Only Workbench supertypes
/// become readers.</description></item>
/// <item><description>G3, delegates handed to non-Workbench code (the BCL, the toolkit) by a reader or
/// the tab, and stored there for later. Only Workbench receivers are checked.</description></item>
/// <item><description>G4, what the pinned callers of the Squad tab do with the pinned members, and
/// what a property setter bound from XAML does. These are behaviour, covered by the two tests named
/// above.</description></item>
/// <item><description>G5, work done by a reader's constructor. The composition root may construct
/// readers, and the scan does not look at when the container builds them.</description></item>
/// <item><description>G6, code outside Workbench.Core, Workbench.App and Workbench.Cli.</description></item>
/// </list>
/// </remarks>
[Trait("Category", "WB-056")]
public sealed class SquadReadIsolationTests
{
    private const string Tab = "Workbench.App.ViewModels.Squad.";
    private const string Health = "Workbench.Core.Health.";
    private const string Context = "Workbench.Core.SquadContext.";
    private const string Root = "Workbench.Core.WorkbenchCoreServiceCollectionExtensions";

    /// <summary>Compiled XAML: the bindings of every view. It may use only the tab's properties.</summary>
    private const string CompiledXaml = "CompiledAvaloniaXaml.XamlIlHelpers";

    /// <summary>The Core types that can reach a Squad read: the contracts, their implementations and the interfaces those use.</summary>
    private static readonly string[] PinnedReaders =
    [
        Health + "ISquadHealthRunner",
        Health + "SquadHealthRunner",
        Context + "BackendAwareDocumentProvider",
        Context + "ISquadConfigReader",
        Context + "ISquadDocumentProvider",
        Context + "ISquadDocumentRequestCheck",
        Context + "ISquadRosterReader",
        Context + "ISquadStateBackendSource",
        Context + "SquadConfigReader",
        Context + "SquadDocumentProvider",
        Context + "SquadRosterReader",
    ];

    /// <summary>The readers each boundary names: the composition root to register them, the tab to read once opened.</summary>
    private static readonly string[] PinnedBoundaryNames =
    [
        Tab + "SquadTabViewModel -> " + Health + "ISquadHealthRunner",
        Tab + "SquadTabViewModel -> " + Context + "ISquadConfigReader",
        Tab + "SquadTabViewModel -> " + Context + "ISquadDocumentProvider",
        Tab + "SquadTabViewModel -> " + Context + "ISquadRosterReader",
        Tab + "SquadTabViewModelFactory -> " + Health + "ISquadHealthRunner",
        Tab + "SquadTabViewModelFactory -> " + Context + "ISquadConfigReader",
        Tab + "SquadTabViewModelFactory -> " + Context + "ISquadDocumentProvider",
        Tab + "SquadTabViewModelFactory -> " + Context + "ISquadRosterReader",
        Root + " -> " + Health + "ISquadHealthRunner",
        Root + " -> " + Health + "SquadHealthRunner",
        Root + " -> " + Context + "BackendAwareDocumentProvider",
        Root + " -> " + Context + "ISquadConfigReader",
        Root + " -> " + Context + "ISquadDocumentProvider",
        Root + " -> " + Context + "ISquadDocumentRequestCheck",
        Root + " -> " + Context + "ISquadRosterReader",
        Root + " -> " + Context + "ISquadStateBackendSource",
        Root + " -> " + Context + "SquadConfigReader",
        Root + " -> " + Context + "SquadDocumentProvider",
        Root + " -> " + Context + "SquadRosterReader",
    ];

    /// <summary>
    /// The composition root's one call on a reader: the static factory that wraps the health runner
    /// as the document provider's state-backend source (#244). It builds an object and reads nothing.
    /// </summary>
    private static readonly string[] PinnedRootCalls =
    [
        Root + " -> " + Health + "SquadHealthRunner.StateBackendSourceFor",
    ];

    /// <summary>Delegates the tab hands to other Workbench code: results posted to the UI thread, which runs them once.</summary>
    private static readonly string[] PinnedDelegatesOut =
    [
        Tab + "SquadDocumentViewModel -> Workbench.App.Threading.IUiDispatcher.Post",
        Tab + "SquadTabViewModel -> Workbench.App.Threading.IUiDispatcher.Post",
    ];

    /// <summary>
    /// Who names the tab's types. The detail screen holds the tab, its factory creates it, the app
    /// host registers the factory, and the views and compiled XAML bind to it.
    /// </summary>
    private static readonly string[] PinnedTabNamers =
    [
        CompiledXaml + " -> " + Tab + "SquadDocumentViewModel",
        CompiledXaml + " -> " + Tab + "SquadMemberViewModel",
        CompiledXaml + " -> " + Tab + "SquadTabViewModel",
        "Workbench.App.Composition.AppHost -> " + Tab + "SquadTabViewModelFactory",
        "Workbench.App.ViewModels.SessionDetailViewModel -> " + Tab + "SquadTabViewModel",
        "Workbench.App.ViewModels.SessionDetailViewModelFactory -> " + Tab + "SquadTabViewModel",
        "Workbench.App.ViewModels.SessionDetailViewModelFactory -> " + Tab + "SquadTabViewModelFactory",
        "Workbench.App.Views.SessionDetailView -> " + Tab + "SquadTabViewModel",
        "Workbench.App.Views.SquadDocumentView -> " + Tab + "SquadDocumentViewModel",
        "Workbench.App.Views.SquadTabView -> " + Tab + "SquadDocumentViewModel",
        "Workbench.App.Views.SquadTabView -> " + Tab + "SquadMemberViewModel",
        "Workbench.App.Views.SquadTabView -> " + Tab + "SquadTabViewModel",
    ];

    /// <summary>
    /// The tab's members used outside it, other than properties used by compiled XAML. The detail
    /// screen passes each session update on (only detection runs then) and disposes the tab; its
    /// factory creates it.
    /// </summary>
    private static readonly string[] PinnedTabUses =
    [
        "Workbench.App.ViewModels.SessionDetailViewModel -> " + Tab + "SquadTabViewModel.Dispose",
        "Workbench.App.ViewModels.SessionDetailViewModel -> " + Tab + "SquadTabViewModel.Update",
        "Workbench.App.ViewModels.SessionDetailViewModelFactory -> " + Tab + "SquadTabViewModelFactory.Create",
    ];

    private static readonly Lazy<SquadReadReach.Result> Product = new(Analyze);

    [Fact]
    public void ExactlyThePinnedCoreTypesCanReachASquadRead() =>
        AssertPinned(PinnedReaders, Product.Value.Readers.Select(SquadReadReach.Name), "types that can reach a Squad read (risk 13)");

    [Fact]
    public void TheCompositionRootAndTheSquadTabNameOnlyTheirPinnedReaders() =>
        AssertPinned(PinnedBoundaryNames, Product.Value.BoundaryNames.Select(Edge), "readers named by a boundary");

    [Fact]
    public void TheCompositionRootRegistersReadersButCallsNoneOfThem() =>
        AssertPinned(PinnedRootCalls, Product.Value.RootCalls.Select(Edge), "reader members the composition root uses, a lambda it registers included");

    [Fact]
    public void ReadersAndTheSquadTabHandDelegatesOnlyThroughPinnedEdges() =>
        AssertPinned(PinnedDelegatesOut, Product.Value.DelegatesOut.Select(Edge), "delegates handed from a reader or the Squad tab to other Workbench code");

    [Fact]
    public void OnlyThePinnedCallersUseTheSquadTab()
    {
        AssertPinned(PinnedTabNamers, Product.Value.GatedNamers.Select(Edge), "types that name the Squad tab's types");

        var bindings = Product.Value.GatedUses.Where(use => use.Owner.FullName == CompiledXaml).ToList();
        Assert.NotEmpty(bindings);
        Assert.All(bindings, use => Assert.True(IsPropertyAccessor(use.Member), $"compiled XAML uses {SquadReadReach.Describe(use.Member)}, which is not a property"));
        AssertPinned(PinnedTabUses, Product.Value.GatedUses.Where(use => use.Owner.FullName != CompiledXaml).Select(Edge), "Squad tab members used outside it");
    }

    private static SquadReadReach.Result Analyze() =>
        SquadReadReach.Analyze(
            SquadReadReach.TypesOf(Assembly.Load("Workbench.Core"), Assembly.Load("Workbench.App"), Assembly.Load("Workbench.Cli")),
            Seeds(),
            new HashSet<Type> { typeof(WorkbenchCoreServiceCollectionExtensions) },
            Gated());

    /// <summary>The guarded contracts. The resolver is looked up by name, so it is covered as soon as #55 adds it.</summary>
    private static HashSet<Type> Seeds()
    {
        var seeds = new HashSet<Type> { typeof(ISquadDocumentProvider), typeof(ISquadRosterReader), typeof(ISquadConfigReader), typeof(ISquadHealthRunner) };
        if (typeof(ISquadDocumentProvider).Assembly.GetType(Context + "ISquadRootResolver") is { } resolver)
        {
            seeds.Add(resolver);
        }

        return seeds;
    }

    /// <summary>The Squad tab: the tab and its factory, and the two view models the tab hands its reads to.</summary>
    private static HashSet<Type> Gated()
    {
        var app = Assembly.Load("Workbench.App");
        string[] names = ["SquadTabViewModel", "SquadTabViewModelFactory", "SquadDocumentViewModel", "SquadMemberViewModel"];
        return [.. names.Select(name => app.GetType(Tab + name) ?? throw new InvalidOperationException($"{Tab}{name} was not found; update the Squad tab boundary."))];
    }

    private static string Edge((Type Owner, Type Named) edge) => $"{SquadReadReach.Name(edge.Owner)} -> {SquadReadReach.Name(edge.Named)}";

    private static string Edge((Type Owner, MemberInfo Member) edge) => $"{SquadReadReach.Name(edge.Owner)} -> {SquadReadReach.Describe(edge.Member)}";

    private static bool IsPropertyAccessor(MemberInfo member) =>
        member is MethodInfo { IsSpecialName: true } method
        && (method.Name.StartsWith("get_", StringComparison.Ordinal) || method.Name.StartsWith("set_", StringComparison.Ordinal));

    private static void AssertPinned(IEnumerable<string> pinned, IEnumerable<string> found, string what)
    {
        var expected = pinned.ToHashSet(StringComparer.Ordinal);
        var actual = found.ToHashSet(StringComparer.Ordinal);
        var added = actual.Except(expected).Order(StringComparer.Ordinal).ToList();
        var gone = expected.Except(actual).Order(StringComparer.Ordinal).ToList();
        Assert.True(
            added.Count == 0 && gone.Count == 0,
            $"The {what} differ from the pins. Not pinned: [{string.Join("; ", added)}]. Pinned but not found: [{string.Join("; ", gone)}].");
    }
}
