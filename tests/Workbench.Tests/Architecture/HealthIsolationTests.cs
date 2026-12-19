using System.Reflection;
using Workbench.Core;
using Workbench.Core.Health;

namespace Workbench.Tests.Architecture;

/// <summary>
/// AC 4 of WB-050 (SEC-13): parsed health results and messages reach only the Squad tab view
/// models and the local log. Proved on the compiled product, in three parts:
/// <list type="number">
/// <item><description>Outside <c>Workbench.Core.Health</c>, the only product types that name a
/// health type, in a signature or in IL, are the Squad tab view models
/// (<c>Workbench.App.ViewModels.Squad</c>, WB-056) and the composition root, which may name only
/// the runner types to register them. Session code is therefore not on the list: session start
/// cannot wait on health.</description></item>
/// <item><description>Code in <c>Workbench.Core.Health</c> calls out only to an allow-list: the BCL
/// parts it needs for parsing, caching and tasks, <see cref="Microsoft.Extensions.Logging.ILogger"/>
/// (whose only product sink is the redacting local file log), and the Squad CLI runner. No
/// network, file, console or environment access.</description></item>
/// <item><description><see cref="Health.SquadHealthRunnerTests.MessagesGoOnlyToTheReturnedResultAndTheLog"/>
/// shows the behaviour: messages appear in the returned result and in the log.</description></item>
/// </list>
/// Each scan has a positive control.
/// </summary>
[Trait("Security", "SEC-13")]
public sealed class HealthIsolationTests
{
    private const string HealthNamespace = "Workbench.Core.Health";
    private const string SquadTabViewModels = "Workbench.App.ViewModels.Squad";

    /// <summary>Types outside the health namespace that may name exactly these health types.</summary>
    private static readonly Dictionary<string, HashSet<Type>> CompositionRoots = new(StringComparer.Ordinal)
    {
        [typeof(WorkbenchCoreServiceCollectionExtensions).FullName!] = [typeof(ISquadHealthRunner), typeof(SquadHealthRunner)],
    };

    /// <summary>Namespaces health code may call into as a whole.</summary>
    private static readonly HashSet<string> AllowedNamespaces = new(StringComparer.Ordinal)
    {
        HealthNamespace,
        "System.Collections",
        "System.Collections.Generic",
        "System.Collections.Concurrent",
        "System.Linq",
        "System.Text",
        "System.Text.Json",
        "System.Threading",
        "System.Threading.Tasks",
        "System.Runtime.CompilerServices",
        "System.Globalization",
        "Microsoft.Extensions.Logging",
    };

    /// <summary>Types in the root <c>System</c> namespace that health code must not call: they reach outside the process.</summary>
    private static readonly HashSet<string> ForbiddenSystemTypes = new(StringComparer.Ordinal)
    {
        "System.Console",
        "System.Environment",
        "System.AppContext",
        "System.Activator",
        "System.AppDomain",
    };

    /// <summary>Single types health code may call outside the allowed namespaces.</summary>
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.Ordinal)
    {
        "System.IO.Path",
        "Workbench.Core.Processes.ISquadCliRunner",
        "Workbench.Core.Processes.ProcessRunResult",
        "Workbench.Core.Processes.ProcessOutcome",
        "Workbench.Core.Runtime.RuntimeNames",
        "Workbench.Core.Approvals.ApprovalText",
        "Workbench.Core.SquadContext.RealPath",
    };

    private static readonly string[] ProductAssemblyNames = ["Workbench.Core", "Workbench.App", "Workbench.Cli"];

    public static TheoryData<string> ProductAssemblies => [.. ProductAssemblyNames];

    [Fact]
    public void TheScanSeesTheHealthTypesAndTheProduct()
    {
        var core = IlReferences.TypesOf(typeof(SquadHealthRunner).Assembly).ToList();

        Assert.Contains(typeof(SquadHealthRunner), core);
        Assert.Contains(core, type => type.FullName!.StartsWith(typeof(SquadHealthRunner).FullName + "+", StringComparison.Ordinal));
        Assert.All(ProductAssemblyNames, name => Assert.NotEmpty(IlReferences.TypesOf(Assembly.Load(name))));
    }

    [Theory]
    [MemberData(nameof(ProductAssemblies))]
    public void OnlyTheSquadTabViewModelsAndTheCompositionRootNameHealthTypes(string assemblyName)
    {
        var violations = HealthConsumers(Assembly.Load(assemblyName))
            .Where(consumer => !IsAllowedConsumer(consumer.Owner, consumer.Named))
            .Select(consumer => $"{consumer.Owner.FullName} names {consumer.Named.FullName}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(violations.Count == 0, "Health results reach code other than the Squad tab view models (SEC-13): " + string.Join("; ", violations));
    }

    /// <summary>The composition root does name the runner, so the consumer scan is looking at real IL.</summary>
    [Fact]
    public void TheConsumerScanFindsTheCompositionRoot()
    {
        var consumers = HealthConsumers(typeof(SquadHealthRunner).Assembly)
            .Where(consumer => consumer.Owner == typeof(WorkbenchCoreServiceCollectionExtensions))
            .Select(consumer => consumer.Named)
            .ToHashSet();

        Assert.Contains(typeof(ISquadHealthRunner), consumers);
        Assert.Contains(typeof(SquadHealthRunner), consumers);
    }

    /// <summary>Positive control: a type outside the allowed places that reads a result is caught, in a signature and in IL.</summary>
    [Fact]
    public void TheConsumerScanFlagsALeak()
    {
        var named = HealthConsumers(typeof(HealthIsolationTests).Assembly)
            .Where(consumer => consumer.Owner == typeof(HealthLeakCanary))
            .ToList();

        Assert.Contains(named, consumer => consumer.Named == typeof(HealthResult));
        Assert.Contains(named, consumer => consumer.Named == typeof(HealthCheck));
        Assert.Contains(named, consumer => consumer.Named == typeof(ISquadHealthRunner));
        Assert.All(named, consumer => Assert.False(IsAllowedConsumer(consumer.Owner, consumer.Named)));

        // The composition root may name the runner but never a result.
        Assert.False(IsAllowedConsumer(typeof(WorkbenchCoreServiceCollectionExtensions), typeof(HealthResult)));
    }

    [Fact]
    public void HealthCodeCallsOutOnlyToTheAllowList()
    {
        var violations = OutboundViolations(IlReferences.TypesOf(typeof(SquadHealthRunner).Assembly)
            .Where(type => IlReferences.Owner(type).Namespace == HealthNamespace));

        Assert.True(violations.Count == 0, "Health code calls outside its allow-list (SEC-13): " + string.Join("; ", violations));
    }

    /// <summary>Positive control: network, file, console and environment calls are flagged.</summary>
    [Fact]
    public void TheOutboundScanFlagsNetworkFileConsoleAndEnvironment()
    {
        var violations = OutboundViolations([typeof(HealthOutboundCanary)]);

        Assert.Contains(violations, violation => violation.Contains("System.Console", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("System.IO.File", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("System.Environment", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("System.Net.Http.HttpClient", StringComparison.Ordinal));
    }

    private static bool IsAllowedConsumer(Type owner, Type named) =>
        owner.Namespace == HealthNamespace
        || (owner.Namespace?.StartsWith(SquadTabViewModels, StringComparison.Ordinal) ?? false)
        || (CompositionRoots.TryGetValue(owner.FullName ?? string.Empty, out var allowed) && allowed.Contains(named));

    /// <summary>Every (owner, health type) pair where a type names a health type in a signature or in IL.</summary>
    private static IEnumerable<(Type Owner, Type Named)> HealthConsumers(Assembly assembly)
    {
        foreach (var type in IlReferences.TypesOf(assembly))
        {
            var owner = IlReferences.Owner(type);
            var named = IlReferences.SignatureTypes(type)
                .Concat(IlReferences.Referenced(type).SelectMany(reference => IlReferences.TypesNamedBy(reference.Member)))
                .SelectMany(IlReferences.Expand)
                .Where(candidate => candidate.Namespace == HealthNamespace && !candidate.IsGenericParameter);
            foreach (var health in named)
            {
                yield return (owner, health);
            }
        }
    }

    private static List<string> OutboundViolations(IEnumerable<Type> types) =>
        types
            .SelectMany(IlReferences.Referenced)
            .Select(reference => (reference.Caller, Target: reference.Member as Type ?? reference.Member.DeclaringType))
            .Where(reference => reference.Target is not null && !IsAllowedTarget(reference.Target))
            .Select(reference => $"{reference.Caller} -> {reference.Target!.FullName}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    private static bool IsAllowedTarget(Type target)
    {
        var definition = target.IsGenericType ? target.GetGenericTypeDefinition() : target;
        var owner = IlReferences.Owner(definition);

        // Compiler-generated helpers in the same assembly: collection-expression arrays, static data.
        if (owner.Namespace is null && owner.Name.StartsWith('<') && owner.Assembly == typeof(SquadHealthRunner).Assembly)
        {
            return true;
        }

        var name = owner.FullName ?? owner.Name;
        if (AllowedTypes.Contains(name) || (owner.Namespace is { } ns && AllowedNamespaces.Contains(ns)))
        {
            return true;
        }

        return owner.Namespace == "System" && !ForbiddenSystemTypes.Contains(name);
    }
}

/// <summary>The consumer scan's positive control. Never called.</summary>
internal static class HealthLeakCanary
{
    public static HealthResult? Kept { get; set; }

    public static async Task<int> NeverCalled(ISquadHealthRunner runner)
    {
        var result = await runner.RunAsync("/x", CancellationToken.None);
        return result.Checks.Count(check => check.Message is not null);
    }

    public static IReadOnlyList<HealthCheck> Checks() => Kept?.Checks ?? [];
}

/// <summary>The outbound scan's positive control. Never called.</summary>
internal static class HealthOutboundCanary
{
    public static void NeverCalled()
    {
        Console.WriteLine(Environment.UserName);
        File.WriteAllText("x", "y");
        using var client = new System.Net.Http.HttpClient();
    }
}
