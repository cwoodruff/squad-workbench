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
/// <see cref="ISquadConfigReader"/>, <see cref="ISquadHealthRunner"/> and <see cref="ISquadRootResolver"/>
/// (added by #245; the seeds look it up by name).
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
/// or in a lambda it registers. The two pinned exceptions are the factories that build the health
/// runner's state-backend source and team-root source. So it cannot hand out a delegate that reads, whatever type carries
/// that delegate (Kane #247 V4).</description></item>
/// <item><description>The Squad tab's factory, which <c>SessionDetailViewModelFactory.Create</c> calls
/// on every detail-screen build, is analyzed as a root too. It may name readers and construct the
/// tab, but it calls no reader member and no tab member (Kane #247 F1 and F2).</description></item>
/// <item><description>Readers and the Squad tab hand delegates to other Workbench code only through
/// the pinned edges, which are posts to the UI dispatcher.</description></item>
/// <item><description>The Squad tab's types are used only by the pinned callers and members.
/// Compiled XAML may use only their properties.</description></item>
/// </list>
/// <para>
/// What is not proven here: <em>when</em> the Squad tab reads. Two behaviour tests cover it, each for
/// what it drives and no more:
/// </para>
/// <list type="bullet">
/// <item><description><c>SquadTabTests.SessionStartAndTheDetailScreenReadNothingButDetection</c> builds
/// the detail screen through the real <c>SessionDetailViewModelFactory</c> and
/// <c>SquadTabViewModelFactory</c> over a recording fake, takes a session through Starting, Running and
/// Completed, and asserts that only detection ran.</description></item>
/// <item><description><c>SquadTabTests.NothingIsReadUntilTheTabIsOpenedAndEachDocumentWhenItsTabIsOpened</c>
/// drives the tab view model directly, and asserts that each read waits for its own open.</description></item>
/// </list>
/// <para>
/// They observe only the calls the fake records, on the paths they drive.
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
/// <item><description>G4, behaviour the scan cannot see: what the pinned callers do with the pinned
/// tab members (<c>Update</c>, <c>Dispose</c>), what the tab's own members do once called, and what a
/// property setter bound from XAML does (for example <c>IsOpen</c>). The tests above cover the paths
/// they drive: building the detail screen and passing it session updates, and opening the tab and
/// its document tabs from the view model. Other call orders, other session sequences, and the view
/// setting properties in ways those tests do not drive are not covered. For the New session screen
/// (#57), setting <c>Folder</c> from XAML starts detection and, for a Squad folder, the hosts read; the
/// <c>NewSessionHostsTests</c> behaviour tests cover that the read waits for a Squad detection, is
/// cancelled with the folder, and never holds up Start (guard (c)).</description></item>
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
    private const string TabFactory = Tab + "SquadTabViewModelFactory";
    private const string NewSession = "Workbench.App.ViewModels.NewSessionViewModel";
    private const string NewSessionFactory = NewSession + "Factory";

    /// <summary>Compiled XAML: the bindings of every view. It may use only the tab's properties.</summary>
    private const string CompiledXaml = "CompiledAvaloniaXaml.XamlIlHelpers";

    /// <summary>
    /// The Core types that can reach a Squad read: the contracts, their implementations and the interfaces those use.
    /// <c>ISquadClientsReader</c> and <c>SquadClientsReader</c> (#57, decision 1b as amended) reach only the config
    /// reader; <c>SquadClientsReaderTests.TheReaderReachesNoHealthResolverDocumentOrProcess</c> proves it.
    /// </summary>
    private static readonly string[] PinnedReaders =
    [
        Health + "ISquadHealthRunner",
        Health + "SquadHealthRunner",
        Context + "BackendAwareDocumentProvider",
        Context + "ILinkedRootResolver",
        Context + "ISquadClientsReader",
        Context + "ISquadConfigReader",
        Context + "ISquadDocumentProvider",
        Context + "ISquadDocumentRequestCheck",
        Context + "ISquadRootResolver",
        Context + "ISquadRosterReader",
        Context + "ISquadStateBackendSource",
        Context + "ISquadTeamRootSource",
        Context + "LinkedTeamDocumentProvider",
        Context + "SquadClientsReader",
        Context + "SquadConfigReader",
        Context + "SquadDocumentProvider",
        Context + "SquadRootResolver",
        Context + "SquadRosterReader",
    ];

    /// <summary>The readers each boundary names: the composition root to register them, the tab to read once opened.</summary>
    private static readonly string[] PinnedBoundaryNames =
    [
        Tab + "SquadTabViewModel -> " + Health + "ISquadHealthRunner",
        Tab + "SquadTabViewModel -> " + Context + "ISquadClientsReader",
        Tab + "SquadTabViewModel -> " + Context + "ISquadConfigReader",
        Tab + "SquadTabViewModel -> " + Context + "ISquadDocumentProvider",
        Tab + "SquadTabViewModel -> " + Context + "ISquadRootResolver",
        Tab + "SquadTabViewModel -> " + Context + "ISquadRosterReader",
        Tab + "SquadTabViewModelFactory -> " + Health + "ISquadHealthRunner",
        Tab + "SquadTabViewModelFactory -> " + Context + "ISquadClientsReader",
        Tab + "SquadTabViewModelFactory -> " + Context + "ISquadConfigReader",
        Tab + "SquadTabViewModelFactory -> " + Context + "ISquadDocumentProvider",
        Tab + "SquadTabViewModelFactory -> " + Context + "ISquadRootResolver",
        Tab + "SquadTabViewModelFactory -> " + Context + "ISquadRosterReader",
        Root + " -> " + Health + "ISquadHealthRunner",
        Root + " -> " + Health + "SquadHealthRunner",
        Root + " -> " + Context + "BackendAwareDocumentProvider",
        Root + " -> " + Context + "ILinkedRootResolver",
        Root + " -> " + Context + "ISquadClientsReader",
        Root + " -> " + Context + "ISquadConfigReader",
        Root + " -> " + Context + "ISquadDocumentProvider",
        Root + " -> " + Context + "ISquadDocumentRequestCheck",
        Root + " -> " + Context + "ISquadRootResolver",
        Root + " -> " + Context + "ISquadRosterReader",
        Root + " -> " + Context + "ISquadStateBackendSource",
        Root + " -> " + Context + "ISquadTeamRootSource",
        Root + " -> " + Context + "LinkedTeamDocumentProvider",
        Root + " -> " + Context + "SquadClientsReader",
        Root + " -> " + Context + "SquadConfigReader",
        Root + " -> " + Context + "SquadDocumentProvider",
        Root + " -> " + Context + "SquadRootResolver",
        Root + " -> " + Context + "SquadRosterReader",

        // #57 (decision 1b/1g as amended): the New session screen reads the hosts once a folder is detected as Squad.
        NewSession + " -> " + Context + "ISquadClientsReader",
        NewSessionFactory + " -> " + Context + "ISquadClientsReader",
    ];

    /// <summary>
    /// The composition root's two calls on a reader: the static factories that wrap the health runner
    /// as the document provider's state-backend source (#244) and as the root resolver's team-root
    /// source (#245). Each builds an object and reads nothing.
    /// </summary>
    private static readonly string[] PinnedRootCalls =
    [
        Root + " -> " + Health + "SquadHealthRunner.StateBackendSourceFor",
        Root + " -> " + Health + "SquadHealthRunner.TeamRootSourceFor",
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

        // #57: the New session screen. The main window holds it, its factory creates it, the app host
        // registers the factory, and the views and compiled XAML bind to it.
        CompiledXaml + " -> " + NewSession,
        "Workbench.App.Composition.AppHost -> " + NewSessionFactory,
        "Workbench.App.ViewModels.MainWindowViewModel -> " + NewSession,
        "Workbench.App.ViewModels.MainWindowViewModel -> " + NewSessionFactory,
        "Workbench.App.Views.MainWindow -> " + NewSession,
        "Workbench.App.Views.NewSessionView -> " + NewSession,
    ];

    /// <summary>
    /// The tab's members used outside it, other than properties used by compiled XAML. The detail
    /// screen passes each session update on (only detection runs then) and disposes the tab; its
    /// factory creates it.
    /// </summary>
    private static readonly string[] PinnedTabUses =
    [
        "Workbench.App.ViewModels.SessionDetailViewModel -> " + Tab + "SquadTabViewModel.add_RosterChanged",
        "Workbench.App.ViewModels.SessionDetailViewModel -> " + Tab + "SquadTabViewModel.Dispose",
        "Workbench.App.ViewModels.SessionDetailViewModel -> " + Tab + "SquadTabViewModel.remove_RosterChanged",
        "Workbench.App.ViewModels.SessionDetailViewModel -> " + Tab + "SquadTabViewModel.Update",
        "Workbench.App.ViewModels.SessionDetailViewModelFactory -> " + Tab + "SquadTabViewModelFactory.Create",

        // #57: the main window creates the New session screen when it is shown and disposes it when it closes.
        "Workbench.App.ViewModels.MainWindowViewModel -> " + NewSession + ".Dispose",
        "Workbench.App.ViewModels.MainWindowViewModel -> " + NewSessionFactory + ".Create",
    ];

    /// <summary>
    /// The Squad tab's methods that use a member of <see cref="ISquadRootResolver"/>, by the method
    /// that wrote them (a lambda or an async state machine counts as the method it is written in).
    /// Only the load path, which runs once the tab is opened (#250).
    /// </summary>
    private static readonly string[] PinnedResolverCallers =
    [
        Tab + "SquadTabViewModel.LoadAsync",
    ];

    /// <summary>
    /// The Squad tab's methods that raise <c>RosterChanged</c> (read its backing field to invoke it),
    /// by the method that wrote them. Only the roster load, which runs once the tab is opened (WB-058,
    /// Ripley's ruling on #268). The compiler's own <c>add_</c> and <c>remove_</c> accessors also touch
    /// the field and are not raisers.
    /// </summary>
    private static readonly string[] PinnedRosterRaisers =
    [
        Tab + "SquadTabViewModel.LoadRosterAsync",
    ];

    /// <summary>
    /// The Squad tab's methods that use a member of <see cref="ISquadClientsReader"/> (#57 ruling: the
    /// tab's hosts line reads the project's own config). Only the load path, as for the resolver.
    /// </summary>
    private static readonly string[] PinnedHostsCallers =
    [
        Tab + "SquadTabViewModel.LoadAsync",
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
        AssertPinned(PinnedRootCalls, Product.Value.RootCalls.Where(call => call.Owner.FullName is not (TabFactory or NewSessionFactory)).Select(Edge), "reader members the composition root uses, a lambda it registers included");

    /// <summary>
    /// Kane #247 F1 and F2: the detail screen's factory calls <c>SquadTabViewModelFactory.Create</c> on
    /// every build, so a read in its body would run on the session-start path. Analyzed as a root, it
    /// may name readers and construct the tab, but use no other member of a reader or of the tab.
    /// </summary>
    [Fact]
    public void TheSquadTabFactoryConstructsTheTabButCallsNoReaderOrTabMember()
    {
        Assert.Contains(Product.Value.BoundaryNames, edge => edge.Owner.FullName == TabFactory);
        AssertPinned([], Product.Value.RootCalls.Where(call => call.Owner.FullName == TabFactory).Select(Edge), "reader or tab members the Squad tab's factory uses");
    }

    /// <summary>
    /// Guard (a), Ripley's #57 ruling: the New session screen's factory runs every time the screen
    /// opens, before the user has chosen a folder. Analyzed as a root, it may name the hosts reader
    /// and construct the screen, but use no member of a reader or of the screen, so nothing is read
    /// when the screen is built.
    /// </summary>
    [Fact]
    public void TheNewSessionFactoryConstructsTheScreenButCallsNoReaderOrScreenMember()
    {
        Assert.Contains(Product.Value.BoundaryNames, edge => edge.Owner.FullName == NewSessionFactory);
        AssertPinned([], Product.Value.RootCalls.Where(call => call.Owner.FullName == NewSessionFactory).Select(Edge), "reader or screen members the New session factory uses");
    }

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

    /// <summary>
    /// #250, risk 13: resolving the root can start <c>squad health</c>, so the tab may resolve it only
    /// on its load path, never in detection (which runs as the detail screen is built), the
    /// constructor, the factory or <c>Dispose</c>. The type-level scan above cannot see which of the
    /// tab's methods calls the resolver, so this pins it by method. The behaviour tests
    /// <c>SquadTabTests.SessionStartAndTheDetailScreenReadNothingButDetection</c> and
    /// <c>SquadTabTests.NothingIsReadUntilTheTabIsOpenedAndEachDocumentWhenItsTabIsOpened</c> cover the
    /// same rule on the paths they drive.
    /// </summary>
    [Fact]
    public void TheSquadTabResolvesTheRootOnlyOnItsLoadPath()
    {
        var resolver = Seeds().Single(seed => seed.Name == "ISquadRootResolver");
        var tab = Assembly.Load("Workbench.App");
        var callers = SquadReadReach.TypesOf(tab)
            .Where(type => Gated().Contains(IlReferences.Owner(type)))
            .SelectMany(type => IlReferences.Referenced(type)
                .Where(reference => reference.Member is MethodBase && reference.Member.DeclaringType == resolver)
                .Select(reference => SquadReadReach.Name(IlReferences.Owner(type)) + "." + WrittenIn(type, reference.Caller)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        AssertPinned(PinnedResolverCallers, callers, "Squad tab methods that use the root resolver");
    }

    /// <summary>
    /// WB-058, risk 13: session detail learns the roster only through the tab's <c>RosterChanged</c>
    /// event, so the event must fire only once the tab has read the roster, never from detection,
    /// <c>Update</c>, the constructor or <c>Dispose</c>. This pins which of the tab's methods raise it.
    /// </summary>
    [Fact]
    public void TheSquadTabRaisesRosterChangedOnlyFromItsRosterLoad()
    {
        var app = Assembly.Load("Workbench.App");
        var tab = app.GetType(Tab + "SquadTabViewModel") ?? throw new InvalidOperationException("SquadTabViewModel was not found.");
        var field = tab.GetField("RosterChanged", BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The RosterChanged backing field was not found; update this pin.");
        var raisers = SquadReadReach.TypesOf(app)
            .Where(type => Gated().Contains(IlReferences.Owner(type)))
            .SelectMany(type => IlReferences.Referenced(type)
                .Where(reference => reference.Member == field)
                .Select(reference => SquadReadReach.Name(IlReferences.Owner(type)) + "." + WrittenIn(type, reference.Caller)))
            .Where(raiser => !raiser.EndsWith(".add_RosterChanged", StringComparison.Ordinal) && !raiser.EndsWith(".remove_RosterChanged", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        AssertPinned(PinnedRosterRaisers, raisers, "Squad tab methods that raise RosterChanged");
    }

    /// <summary>
    /// #57, risk 13: the tab reads the project's hosts only on its load path, never in detection, the
    /// constructor, the factory or <c>Dispose</c>. Pinned by method, as the resolver is above. The
    /// behaviour tests <c>SquadHostsTests.NothingAboutHostsIsReadUntilTheTabIsOpened</c> and
    /// <c>SquadHostsTests.DisposingTheTabReadsNoHosts</c> cover the same rule on the paths they drive.
    /// </summary>
    [Fact]
    public void TheSquadTabReadsTheHostsOnlyOnItsLoadPath()
    {
        var hosts = typeof(ISquadClientsReader);
        AssertPinned(PinnedHostsCallers, TabMethodsUsing(hosts), "Squad tab methods that use the hosts reader");
    }

    /// <summary>The Squad tab's methods (its gated types in the tab's namespace) that use a member of <paramref name="contract"/>, by the method they were written in.</summary>
    private static List<string> TabMethodsUsing(Type contract) =>
        SquadReadReach.TypesOf(Assembly.Load("Workbench.App"))
            .Where(type => Gated().Contains(IlReferences.Owner(type)) && IlReferences.Owner(type).FullName!.StartsWith(Tab, StringComparison.Ordinal))
            .SelectMany(type => IlReferences.Referenced(type)
                .Where(reference => reference.Member is MethodBase && reference.Member.DeclaringType == contract)
                .Select(reference => SquadReadReach.Name(IlReferences.Owner(type)) + "." + WrittenIn(type, reference.Caller)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// The method a compiled body was written in: <c>&lt;LoadAsync&gt;b__12_0</c> (a lambda) and the
    /// <c>MoveNext</c> of <c>&lt;LoadAsync&gt;d__12</c> (an async state machine) are both <c>LoadAsync</c>.
    /// </summary>
    private static string WrittenIn(Type type, string caller)
    {
        var method = caller[(type.FullName!.Length + 1)..];
        if (WrittenInName(method) is { } fromMethod)
        {
            return fromMethod;
        }

        for (var nested = type; nested.DeclaringType is not null; nested = nested.DeclaringType)
        {
            if (WrittenInName(nested.Name) is { } fromType)
            {
                return fromType;
            }
        }

        return method;
    }

    private static string? WrittenInName(string name) =>
        name.StartsWith('<') && name.IndexOf('>', StringComparison.Ordinal) is var end and > 1 ? name[1..end] : null;

    private static SquadReadReach.Result Analyze() =>
        SquadReadReach.Analyze(
            SquadReadReach.TypesOf(Assembly.Load("Workbench.Core"), Assembly.Load("Workbench.App"), Assembly.Load("Workbench.Cli")),
            Seeds(),
            Roots(),
            Gated());

    /// <summary>The composition roots: Core's service registration, and the Squad tab's and New session screen's factories, which are also gated.</summary>
    private static HashSet<Type> Roots() =>
        [typeof(WorkbenchCoreServiceCollectionExtensions), .. Gated().Where(type => type.FullName is TabFactory or NewSessionFactory)];

    /// <summary>
    /// The guarded contracts. The resolver is still looked up by name, as it was before #245 added it,
    /// and now a missing one fails the scan instead of being skipped.
    /// </summary>
    private static HashSet<Type> Seeds()
    {
        var resolver = typeof(ISquadDocumentProvider).Assembly.GetType(Context + "ISquadRootResolver")
            ?? throw new InvalidOperationException($"{Context}ISquadRootResolver was not found; update the risk 13 seeds.");
        return [typeof(ISquadDocumentProvider), typeof(ISquadRosterReader), typeof(ISquadConfigReader), typeof(ISquadHealthRunner), resolver];
    }

    /// <summary>
    /// The gated types: the Squad tab and its factory, the two view models the tab hands its reads to, and
    /// (#57) the New session screen and its factory, which read the hosts only after a folder is detected as Squad.
    /// </summary>
    private static HashSet<Type> Gated()
    {
        var app = Assembly.Load("Workbench.App");
        string[] names = [Tab + "SquadTabViewModel", TabFactory, Tab + "SquadDocumentViewModel", Tab + "SquadMemberViewModel", NewSession, NewSessionFactory];
        return [.. names.Select(name => app.GetType(name) ?? throw new InvalidOperationException($"{name} was not found; update the Squad read boundary."))];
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
