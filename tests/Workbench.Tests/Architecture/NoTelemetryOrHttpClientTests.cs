using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;

namespace Workbench.Tests.Architecture;

/// <summary>
/// WB-050 AC 5 (SEC-13): an architecture test fails if any project directly references a telemetry
/// or HTTP client package, or constructs <see cref="HttpClient"/> outside an allowed list that starts
/// empty, and passes when the reference is removed. With WB-029's no-listener tests this is the proof
/// that health messages, which can hold local paths, never leave the machine.
/// </summary>
/// <remarks>
/// "Directly" means a <c>PackageReference</c> or <c>PackageVersion</c> in a project or shared build
/// file, or a <c>Direct</c> entry in a lock file. Transitive packages are not refused: the test SDK
/// brings Microsoft.ApplicationInsights into test projects, and the Copilot SDK does its own
/// networking (design review, PR #113). Construction is read from the IL of every product assembly:
/// any constructor of <see cref="HttpMessageInvoker"/> or a type derived from it (which includes
/// <see cref="HttpClient"/> and its subclasses) is a construction.
/// </remarks>
[Trait("Security", "SEC-13")]
public sealed class NoTelemetryOrHttpClientTests
{
    /// <summary>Package name prefixes for telemetry, crash reporting, analytics and HTTP clients.</summary>
    private static readonly string[] RefusedPrefixes =
    [
        // Telemetry, tracing, crash reporting and analytics.
        "OpenTelemetry",
        "Microsoft.ApplicationInsights",
        "Microsoft.Extensions.Telemetry",
        "Microsoft.VisualStudio.Telemetry",
        "Azure.Monitor",
        "Sentry",
        "Datadog",
        "NewRelic",
        "Elastic.Apm",
        "Bugsnag",
        "Mindscape.Raygun4Net",
        "Honeycomb",
        "Segment.Analytics",
        "Mixpanel",
        "Amplitude",
        "PostHog",
        "Serilog.Sinks.Http",
        "Serilog.Sinks.ApplicationInsights",
        "Serilog.Sinks.Seq",
        "Serilog.Sinks.Elasticsearch",
        "Seq.Api",

        // HTTP clients.
        "System.Net.Http",
        "Microsoft.Extensions.Http",
        "Microsoft.Net.Http",
        "RestSharp",
        "Refit",
        "Flurl",
        "Polly.Extensions.Http",
        "Microsoft.Rest.ClientRuntime",
        "Grpc.Net.Client",
        "ServiceStack.HttpClient",
    ];

    /// <summary>
    /// Types allowed to construct an HTTP client. Starts empty: adding an entry needs a security review.
    /// </summary>
    private static readonly HashSet<string> AllowedHttpClientConstructors = new(StringComparer.Ordinal);

    private static readonly string[] SharedBuildFiles = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"];

    public static TheoryData<string> ProjectFiles =>
    [
        .. Directory.EnumerateFiles(RepositoryLayout.PathOf("src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(RepositoryLayout.PathOf("tests"), "*.csproj", SearchOption.AllDirectories))
            .Where(path => !IsBuildOutput(path))
            .Select(path => Path.GetRelativePath(RepositoryLayout.Root, path)),
    ];

    public static TheoryData<string> ProductAssemblies =>
    [
        .. Directory.EnumerateFiles(RepositoryLayout.PathOf("src"), "*.csproj", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .Select(path => Path.GetFileNameWithoutExtension(path)!)
            .Order(StringComparer.Ordinal),
    ];

    [Fact]
    public void TheAllowListStartsEmpty() => Assert.Empty(AllowedHttpClientConstructors);

    [Theory]
    [MemberData(nameof(ProjectFiles))]
    public void NoProjectDirectlyReferencesATelemetryOrHttpClientPackage(string relativeProjectPath)
    {
        var projectPath = Path.Combine(RepositoryLayout.Root, relativeProjectPath);
        var violations = ProjectFileViolations(XDocument.Load(projectPath)).ToList();

        var lockFilePath = Path.Combine(Path.GetDirectoryName(projectPath)!, "packages.lock.json");
        Assert.True(File.Exists(lockFilePath), $"Missing lock file: {lockFilePath}");
        violations.AddRange(DirectLockFileViolations(File.ReadAllText(lockFilePath)));

        Assert.True(violations.Count == 0, $"{relativeProjectPath} references a telemetry or HTTP client package (SEC-13): {string.Join(", ", violations)}");
    }

    [Fact]
    public void SharedBuildFilesReferenceNoTelemetryOrHttpClientPackage()
    {
        var shared = SharedBuildFiles.Select(name => RepositoryLayout.PathOf(name)).Where(File.Exists).ToList();
        Assert.Contains(shared, path => path.EndsWith("Directory.Packages.props", StringComparison.Ordinal));

        var violations = shared
            .SelectMany(path => ProjectFileViolations(XDocument.Load(path)).Select(violation => $"{Path.GetFileName(path)}: {violation}"))
            .ToList();

        Assert.True(violations.Count == 0, "Shared build files reference a telemetry or HTTP client package (SEC-13): " + string.Join(", ", violations));
    }

    [Theory]
    [MemberData(nameof(ProductAssemblies))]
    public void NoProductCodeConstructsAnHttpClient(string assemblyName)
    {
        var violations = HttpClientConstructions(Assembly.Load(assemblyName))
            .Where(construction => !AllowedHttpClientConstructors.Contains(construction.Owner))
            .Select(construction => $"{construction.Owner} constructs {construction.Client}")
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.True(violations.Count == 0, $"{assemblyName} constructs an HTTP client outside the allowed list (SEC-13): {string.Join("; ", violations)}");
    }

    /// <summary>
    /// Positive control for the package rule: it fails with the references and passes when they are
    /// removed, for project files, central versions and lock files.
    /// </summary>
    [Fact]
    public void ThePackageRuleFailsWithTheReferenceAndPassesWithoutIt()
    {
        var project = XDocument.Parse(
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="OpenTelemetry.Exporter.Console" />
                <PackageVersion Include="Sentry" Version="[4.0.0]" />
                <PackageReference Include="Microsoft.Extensions.Http" />
                <PackageReference Include="refit" />
                <PackageReference Include="Avalonia" />
                <PackageReference Include="SystemNetHttpLookalike" />
              </ItemGroup>
            </Project>
            """);
        Assert.Equal(4, ProjectFileViolations(project).Count());

        foreach (var element in project.Descendants().Where(element => ((string?)element.Attribute("Include")) is { } include && IsRefused(include)).ToList())
        {
            element.Remove();
        }

        Assert.Empty(ProjectFileViolations(project));

        var lockFile =
            """
            {"version":2,"dependencies":{"net10.0":{
              "Avalonia":{"type":"Direct"},
              "Flurl.Http":{"type":"Direct"},
              "Microsoft.ApplicationInsights":{"type":"Transitive"}}}}
            """;
        Assert.Equal(["Flurl.Http"], DirectLockFileViolations(lockFile));
        Assert.Empty(DirectLockFileViolations(lockFile.Replace("\"Flurl.Http\":{\"type\":\"Direct\"},", string.Empty, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Positive control for the construction rule: the canary in this test assembly constructs an
    /// <see cref="HttpClient"/>, a subclass and an <see cref="HttpMessageInvoker"/>, and each is found;
    /// a type that only holds one is not.
    /// </summary>
    [Fact]
    public void TheConstructionRuleFindsTheCanaryAndNothingElse()
    {
        var found = HttpClientConstructions(typeof(NoTelemetryOrHttpClientTests).Assembly)
            .Where(construction => construction.Owner.Contains(nameof(NoTelemetryOrHttpClientTests), StringComparison.Ordinal))
            .ToList();

        // A subclass's constructor calls the base constructor, so it counts as a construction too.
        Assert.All(found, construction => Assert.True(
            construction.Owner.EndsWith("+" + nameof(HttpClientCanary), StringComparison.Ordinal) || construction.Owner.EndsWith("+" + nameof(DerivedClient), StringComparison.Ordinal),
            construction.Owner));
        Assert.DoesNotContain(found, construction => construction.Owner.EndsWith("+" + nameof(HoldsAClient), StringComparison.Ordinal));
        Assert.Contains(found, construction => construction.Client == typeof(HttpClient).FullName);
        Assert.Contains(found, construction => construction.Client.EndsWith(nameof(DerivedClient), StringComparison.Ordinal));
        Assert.Contains(found, construction => construction.Client == typeof(HttpMessageInvoker).FullName);
    }

    private static bool IsRefused(string name) =>
        RefusedPrefixes.Any(prefix =>
            name.Equals(prefix, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase));

    private static bool IsBuildOutput(string path)
    {
        var segments = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return segments.Contains("bin") || segments.Contains("obj");
    }

    private static IEnumerable<string> ProjectFileViolations(XDocument project) =>
        project.Descendants()
            .Where(element => element.Name.LocalName is "PackageReference" or "PackageVersion" or "Sdk")
            .Select(element => (Kind: element.Name.LocalName, Include: (string?)element.Attribute("Include") ?? (string?)element.Attribute("Name") ?? string.Empty))
            .Where(item => IsRefused(item.Include))
            .Select(item => $"{item.Kind} {item.Include}");

    private static List<string> DirectLockFileViolations(string lockFileJson)
    {
        using var lockFile = JsonDocument.Parse(lockFileJson);
        return lockFile.RootElement.GetProperty("dependencies")
            .EnumerateObject()
            .SelectMany(framework => framework.Value.EnumerateObject())
            .Where(entry => entry.Value.TryGetProperty("type", out var type) && type.GetString() == "Direct")
            .Select(entry => entry.Name)
            .Where(IsRefused)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Every (type, client type) where a type's own code constructs an HTTP message invoker or client.</summary>
    private static IEnumerable<(string Owner, string Client)> HttpClientConstructions(Assembly assembly) =>
        IlReferences.TypesOf(assembly)
            .SelectMany(type => IlReferences.Referenced(type).Select(reference => (Type: type, reference.Member)))
            .Where(reference => reference.Member is ConstructorInfo { DeclaringType: { } declaring } && typeof(HttpMessageInvoker).IsAssignableFrom(declaring))
            .Select(reference => (reference.Type.FullName!, reference.Member.DeclaringType!.FullName!));

    /// <summary>The construction rule's positive control. Never called.</summary>
    private static class HttpClientCanary
    {
        public static void NeverCalled()
        {
            using var client = new HttpClient();
            using var derived = new DerivedClient();
            using var invoker = new HttpMessageInvoker(new SocketsHttpHandler());
        }
    }

    /// <summary>Holds a client without constructing one; the rule must not flag it.</summary>
    private static class HoldsAClient
    {
        public static HttpClient? Client { get; set; }

        public static Task<string> Get() => Client!.GetStringAsync(new Uri("https://example.invalid"));
    }

    private sealed class DerivedClient : HttpClient;
}
