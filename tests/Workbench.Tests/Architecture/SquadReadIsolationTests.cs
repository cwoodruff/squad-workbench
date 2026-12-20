using System.Reflection;
using Workbench.Core;
using Workbench.Core.Health;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.Architecture;

/// <summary>
/// M3 design review risk 13, extended for WB-056: after the amendment to decision 1f (#55), a
/// document read or a root resolution can start a <c>squad health</c> run. So the readers that can
/// reach it (<see cref="ISquadDocumentProvider"/>, <see cref="ISquadRosterReader"/>,
/// <see cref="ISquadConfigReader"/>, <see cref="ISquadHealthRunner"/> and, once it exists,
/// <c>ISquadRootResolver</c>) may be named only by Core's Squad modules, the composition root and the
/// Squad tab view models (<c>Workbench.App.ViewModels.Squad</c>). Session start (the session manager,
/// the New session screen, the runtime adapter) can therefore never call them. The Squad tab itself
/// reads them only after the user opens it (<c>SquadTabTests.SessionStartAndTheDetailScreenReadNothingButDetection</c>).
/// </summary>
[Trait("Category", "WB-056")]
public sealed class SquadReadIsolationTests
{
    private const string SquadTabViewModels = "Workbench.App.ViewModels.Squad";

    private static readonly string[] CoreSquadNamespaces = ["Workbench.Core.SquadContext", "Workbench.Core.Health"];

    private static readonly string[] ProductAssemblyNames = ["Workbench.Core", "Workbench.App", "Workbench.Cli"];

    public static TheoryData<string> ProductAssemblies => [.. ProductAssemblyNames];

    /// <summary>The guarded contracts. The resolver is looked up by name, so the scan covers it as soon as #55 adds it.</summary>
    private static HashSet<Type> Guarded()
    {
        var guarded = new HashSet<Type> { typeof(ISquadDocumentProvider), typeof(ISquadRosterReader), typeof(ISquadConfigReader), typeof(ISquadHealthRunner) };
        if (typeof(ISquadDocumentProvider).Assembly.GetType("Workbench.Core.SquadContext.ISquadRootResolver") is { } resolver)
        {
            guarded.Add(resolver);
        }

        return guarded;
    }

    [Theory]
    [MemberData(nameof(ProductAssemblies))]
    public void OnlyCoresSquadModulesTheCompositionRootAndTheSquadTabNameTheSquadReaders(string assemblyName)
    {
        var violations = Consumers(Assembly.Load(assemblyName), Guarded())
            .Where(consumer => !IsAllowed(consumer.Owner))
            .Select(consumer => $"{consumer.Owner.FullName} names {consumer.Named.Name}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(violations.Count == 0, "Squad readers that can start squad health are reachable outside the Squad tab (risk 13): " + string.Join("; ", violations));
    }

    /// <summary>Positive control: the scan sees the Squad tab view model and the composition root consuming the readers.</summary>
    [Fact]
    public void TheScanFindsTheSquadTabAndTheCompositionRoot()
    {
        var guarded = Guarded();
        var app = Consumers(Assembly.Load("Workbench.App"), guarded).ToList();
        var core = Consumers(typeof(ISquadDocumentProvider).Assembly, guarded).ToList();

        Assert.Contains(app, consumer => consumer.Owner.FullName == SquadTabViewModels + ".SquadTabViewModel" && consumer.Named == typeof(ISquadDocumentProvider));
        Assert.Contains(app, consumer => consumer.Owner.FullName == SquadTabViewModels + ".SquadTabViewModel" && consumer.Named == typeof(ISquadHealthRunner));
        Assert.Contains(core, consumer => consumer.Owner == typeof(WorkbenchCoreServiceCollectionExtensions) && consumer.Named == typeof(ISquadRosterReader));
    }

    /// <summary>Positive control: a consumer elsewhere is flagged.</summary>
    [Fact]
    public void TheScanFlagsAConsumerOutsideTheSquadTab()
    {
        var named = Consumers(typeof(SquadReadIsolationTests).Assembly, Guarded())
            .Where(consumer => consumer.Owner == typeof(SquadReadLeakCanary))
            .Select(consumer => consumer.Named)
            .ToHashSet();

        Assert.Contains(typeof(ISquadDocumentProvider), named);
        Assert.Contains(typeof(ISquadConfigReader), named);
        Assert.False(IsAllowed(typeof(SquadReadLeakCanary)));
    }

    private static bool IsAllowed(Type owner) =>
        CoreSquadNamespaces.Contains(owner.Namespace, StringComparer.Ordinal)
        || (owner.Namespace?.StartsWith(SquadTabViewModels, StringComparison.Ordinal) ?? false)
        || owner == typeof(WorkbenchCoreServiceCollectionExtensions);

    private static IEnumerable<(Type Owner, Type Named)> Consumers(Assembly assembly, HashSet<Type> guarded)
    {
        foreach (var type in IlReferences.TypesOf(assembly))
        {
            var owner = IlReferences.Owner(type);
            var named = IlReferences.SignatureTypes(type)
                .Concat(IlReferences.Referenced(type).SelectMany(reference => IlReferences.TypesNamedBy(reference.Member)))
                .SelectMany(IlReferences.Expand)
                .Where(guarded.Contains);
            foreach (var reader in named)
            {
                yield return (owner, reader);
            }
        }
    }
}

/// <summary>The scan's positive control. Never called.</summary>
internal static class SquadReadLeakCanary
{
    public static async Task<object> NeverCalled(ISquadDocumentProvider documents, ISquadConfigReader config, SquadRoot root)
    {
        await config.ReadAsync(root, CancellationToken.None);
        return await documents.ReadAsync(root, SquadDocumentRequest.For(SquadDocumentKind.Team), CancellationToken.None);
    }
}
