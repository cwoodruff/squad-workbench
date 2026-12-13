using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;

namespace Workbench.Tests.Architecture;

/// <summary>
/// NFR-08 and the WB-012 acceptance criterion "the contracts compile with no reference to any
/// SDK package": only the Copilot adapter (namespace and folder
/// <c>Workbench.Core.Runtime.Copilot</c>, spec 2.8) may reference the Copilot SDK or
/// Squad.Agents.AI. The rules above check whole projects; these check inside Core too, because
/// the adapter and the contracts share the Core project. They hold before and after WB-024 adds
/// the packages to Core.
/// </summary>
public sealed partial class ProjectDependencyTests
{
    private const string AdapterNamespace = "Workbench.Core.Runtime.Copilot";

    /// <summary>Package and assembly name prefixes of the agent runtime SDKs (ADR-0004).</summary>
    private static readonly string[] SdkPrefixes = ["GitHub.Copilot", "Squad.Agents"];

    [Fact]
    public void OnlyCoreReferencesRuntimeSdkPackages()
    {
        var projectFiles = Directory.EnumerateFiles(RepositoryLayout.PathOf("src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(RepositoryLayout.PathOf("tests"), "*.csproj", SearchOption.AllDirectories))
            .Where(path => !string.Equals(Path.GetFileNameWithoutExtension(path), CoreProjectName, StringComparison.Ordinal));

        var violations = projectFiles
            .SelectMany(path => XDocument.Load(path).Descendants("PackageReference")
                .Select(element => (string?)element.Attribute("Include") ?? string.Empty)
                .Where(IsSdkName)
                .Select(package => $"{Path.GetFileName(path)}: {package}"))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Only Workbench.Core (its Runtime/Copilot adapter) may reference the runtime SDK packages: "
            + string.Join(", ", violations));
    }

    [Fact]
    public void CoreTypesOutsideTheAdapterExposeNoSdkTypes()
    {
        var core = typeof(ISessionRuntime).Assembly;

        var violations = core.GetTypes()
            .Where(type => !IsInAdapter(type))
            .SelectMany(type => SdkTypesIn(type, SdkPrefixes).Select(found => $"{type.FullName} -> {found}"))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Types outside " + AdapterNamespace + " expose runtime SDK types: " + string.Join(", ", violations));
    }

    [Fact]
    public void SourceOutsideTheAdapterNamesNoSdkNamespace()
    {
        var adapterFolder = RepositoryLayout.PathOf("src", "Workbench.Core", "Runtime", "Copilot") + Path.DirectorySeparatorChar;
        var sources = Directory.EnumerateFiles(RepositoryLayout.PathOf("src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.StartsWith(adapterFolder, StringComparison.Ordinal))
            .Where(path => !IsBuildOutput(path))
            .ToList();

        Assert.NotEmpty(sources);

        var violations = sources
            .Where(path => SdkNamespaceReference().IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(RepositoryLayout.Root, path))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Only src/Workbench.Core/Runtime/Copilot may name the runtime SDK namespaces: " + string.Join(", ", violations));
    }

    /// <summary>
    /// Shows the signature scan finds a forbidden type, so <see cref="CoreTypesOutsideTheAdapterExposeNoSdkTypes"/>
    /// cannot pass only because the scan sees nothing. Core's own assembly stands in for an SDK.
    /// </summary>
    [Fact]
    public void SignatureScanFindsForbiddenTypesInEveryPosition()
    {
        string[] coreAsForbidden = ["Workbench.Core"];

        Assert.Contains("Workbench.Core.Approvals.ApprovalId", SdkTypesIn(typeof(ExposesInField), coreAsForbidden));
        Assert.Contains("Workbench.Core.Approvals.ApprovalDecision", SdkTypesIn(typeof(ExposesInGenericReturn), coreAsForbidden));
        Assert.Contains("Workbench.Core.Runtime.IRuntimeSession", SdkTypesIn(typeof(ExposesAsInterface), coreAsForbidden));
        Assert.Contains("Workbench.Core.Approvals.ApprovalRequest", SdkTypesIn(typeof(ExposesInParameter), coreAsForbidden));
        Assert.Empty(SdkTypesIn(typeof(ExposesNothing), coreAsForbidden));
    }

    private static bool IsSdkName(string name) =>
        SdkPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static bool IsInAdapter(Type type) =>
        type.Namespace is { } ns
        && (ns == AdapterNamespace || ns.StartsWith(AdapterNamespace + ".", StringComparison.Ordinal));

    private static bool IsBuildOutput(string path)
    {
        var separator = Path.DirectorySeparatorChar;
        return path.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
            || path.Contains($"{separator}bin{separator}", StringComparison.Ordinal);
    }

    /// <summary>
    /// Every type named in <paramref name="type"/>'s signatures (base type, interfaces, fields,
    /// properties, events, method and constructor parameters and returns, generic arguments, of
    /// every accessibility) whose assembly name starts with one of <paramref name="prefixes"/>.
    /// </summary>
    private static IEnumerable<string> SdkTypesIn(Type type, string[] prefixes)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var named = new List<Type>();
        if (type.BaseType is not null)
        {
            named.Add(type.BaseType);
        }

        named.AddRange(type.GetInterfaces());
        named.AddRange(type.GetFields(all).Select(field => field.FieldType));
        named.AddRange(type.GetProperties(all).Select(property => property.PropertyType));
        named.AddRange(type.GetEvents(all).Select(@event => @event.EventHandlerType).OfType<Type>());
        foreach (var method in type.GetMethods(all))
        {
            named.Add(method.ReturnType);
            named.AddRange(method.GetParameters().Select(parameter => parameter.ParameterType));
        }

        foreach (var constructor in type.GetConstructors(all))
        {
            named.AddRange(constructor.GetParameters().Select(parameter => parameter.ParameterType));
        }

        return named
            .SelectMany(Flatten)
            .Where(found => prefixes.Any(prefix =>
                (found.Assembly.GetName().Name ?? string.Empty).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .Select(found => found.FullName ?? found.Name)
            .Distinct(StringComparer.Ordinal);
    }

    private static IEnumerable<Type> Flatten(Type type)
    {
        if (type.HasElementType && type.GetElementType() is { } element)
        {
            return Flatten(element);
        }

        if (type.IsGenericParameter)
        {
            return [];
        }

        return type.IsGenericType
            ? new[] { type.GetGenericTypeDefinition() }.Concat(type.GetGenericArguments().SelectMany(Flatten))
            : [type];
    }

    [GeneratedRegex(@"\b(GitHub\.Copilot|Squad\.Agents)\b", RegexOptions.CultureInvariant)]
    private static partial Regex SdkNamespaceReference();

#pragma warning disable CS0649, CA1812, IDE0051 // Never instantiated or assigned: reflection subjects only.
    private sealed class ExposesInField
    {
        private ApprovalId _id;

        public override string ToString() => _id.ToString();
    }

    private sealed class ExposesInGenericReturn
    {
        public static Task<ApprovalDecision>? Decide() => null;
    }

    private abstract class ExposesAsInterface : IRuntimeSession
    {
        public abstract string SessionId { get; }

        public abstract IAsyncEnumerable<RuntimeEvent> Events { get; }

        public abstract IReadOnlyCollection<int> ProcessIds { get; }

        public abstract Task SendAsync(string input, CancellationToken ct);

        public abstract Task StopAsync(CancellationToken ct);

        public abstract ValueTask DisposeAsync();
    }

    private sealed class ExposesInParameter
    {
        public static void Take(ApprovalRequest[] requests) => GC.KeepAlive(requests);
    }

    private sealed class ExposesNothing
    {
        public static string Echo(string value) => value;
    }
#pragma warning restore CS0649, CA1812, IDE0051
}
