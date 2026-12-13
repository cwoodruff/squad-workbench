using System.Net;
using System.Net.Quic;
using System.Net.Sockets;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Xml.Linq;

namespace Workbench.Tests.Architecture;

/// <summary>
/// Enforces SEC-15 and NFR-06 (WB-029): the app opens no listening socket and no project
/// references a web server.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>No project file, lock file or shared props file brings in a web server
/// package or the ASP.NET Core shared framework, directly or transitively.</description></item>
/// <item><description>The built assembly of every project under <c>src/</c> runs on the base
/// framework only (its runtimeconfig.json), so no props or targets indirection added ASP.NET
/// Core.</description></item>
/// <item><description>The built assembly of every project under <c>src/</c> references no
/// listener type (<see cref="HttpListener"/>, <see cref="TcpListener"/>, <see cref="UdpClient"/>,
/// <see cref="QuicListener"/>) and no <see cref="Socket.Bind"/> or <see cref="Socket.Listen()"/>,
/// read from its metadata. Any call into another assembly needs one of these references, so code
/// that opens a listener cannot compile without one. <see cref="UdpClient"/> is refused as a whole
/// type: its port and endpoint constructors bind inside the BCL, with no <c>Socket::Bind</c> in
/// our IL.</description></item>
/// </list>
/// Each check has a positive control. Third-party assemblies are outside the scan: the runtime
/// SDK's transport is forced to stdio by WB-024 (SEC-02).
/// </remarks>
[Trait("Security", "SEC-15")]
public sealed class NoListenerTests
{
    /// <summary>Package and framework name prefixes that are, or host, a web server.</summary>
    private static readonly string[] WebServerPrefixes =
    [
        "Microsoft.AspNetCore",
        "Microsoft.Owin",
        "Microsoft.Net.Http.Server",
        "Owin",
        "Grpc.AspNetCore",
        "Grpc.Core",
        "EmbedIO",
        "Nancy",
        "Suave",
        "WatsonWebserver",
        "GenHTTP",
    ];

    /// <summary>Types whose only job is to accept incoming connections.</summary>
    private static readonly HashSet<string> ListenerTypes = new(StringComparer.Ordinal)
    {
        "System.Net.HttpListener",
        "System.Net.Sockets.TcpListener",
        "System.Net.Sockets.UdpClient",
        "System.Net.Quic.QuicListener",
    };

    /// <summary>Members that bind a socket to a local port or make it accept connections.</summary>
    private static readonly HashSet<string> ListenerMembers = new(StringComparer.Ordinal)
    {
        "System.Net.Sockets.Socket::Bind",
        "System.Net.Sockets.Socket::Listen",
    };

    private static readonly string[] SharedBuildFiles = ["Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props"];

    private const string BaseFramework = "Microsoft.NETCore.App";

    /// <summary>
    /// Every project under <c>src/</c>, by project name, so a new product project is scanned
    /// without anyone editing this test.
    /// </summary>
    public static TheoryData<string> ProductAssemblies => [.. ProductProjectNames()];

    public static TheoryData<string> ProjectFiles =>
    [
        .. Directory.EnumerateFiles(RepositoryLayout.PathOf("src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(RepositoryLayout.PathOf("tests"), "*.csproj", SearchOption.AllDirectories))
            .Where(path => !IsBuildOutput(path))
            .Select(path => Path.GetRelativePath(RepositoryLayout.Root, path)),
    ];

    /// <summary>
    /// The scanned set is found from <c>src/</c>: it holds the three known product projects, and
    /// every project is laid out where <see cref="ProductAssemblyPath"/> looks for its build output.
    /// </summary>
    [Fact]
    public void ProductAssembliesAreEveryProjectUnderSrc()
    {
        var names = ProductProjectNames();

        Assert.Superset(new HashSet<string>(StringComparer.Ordinal) { "Workbench.Core", "Workbench.App", "Workbench.Cli" }, names.ToHashSet(StringComparer.Ordinal));
        Assert.All(names, name => Assert.True(
            File.Exists(RepositoryLayout.PathOf("src", name, name + ".csproj")),
            $"src/{name}/{name}.csproj: the scan expects each product project in a folder of its own name."));
    }

    // ---- Packages and frameworks ----------------------------------------------------------

    [Theory]
    [MemberData(nameof(ProjectFiles))]
    public void ProjectReferencesNoWebServer(string relativeProjectPath)
    {
        var projectPath = Path.Combine(RepositoryLayout.Root, relativeProjectPath);
        var violations = ProjectFileViolations(XDocument.Load(projectPath)).ToList();

        var lockFilePath = Path.Combine(Path.GetDirectoryName(projectPath)!, "packages.lock.json");
        Assert.True(File.Exists(lockFilePath), $"Missing lock file: {lockFilePath}");
        violations.AddRange(LockFileViolations(File.ReadAllText(lockFilePath)));

        Assert.True(
            violations.Count == 0,
            $"{relativeProjectPath} brings in a web server (SEC-15): {string.Join(", ", violations)}");
    }

    [Fact]
    public void SharedBuildFilesReferenceNoWebServer()
    {
        var shared = SharedBuildFiles
            .Select(name => RepositoryLayout.PathOf(name))
            .Where(File.Exists)
            .ToList();

        Assert.Contains(shared, path => path.EndsWith("Directory.Packages.props", StringComparison.Ordinal));

        var violations = shared
            .SelectMany(path => ProjectFileViolations(XDocument.Load(path)).Select(violation => $"{Path.GetFileName(path)}: {violation}"))
            .ToList();

        Assert.True(violations.Count == 0, "Shared build files bring in a web server (SEC-15): " + string.Join(", ", violations));
    }

    [Theory]
    [MemberData(nameof(ProductAssemblies))]
    public void BuiltProductRunsOnTheBaseFrameworkOnly(string assemblyName)
    {
        var runtimeConfig = Path.ChangeExtension(ProductAssemblyPath(assemblyName), ".runtimeconfig.json");

        if (!IsExecutableProject(assemblyName))
        {
            // A class library has no runtimeconfig; its framework references are in its metadata,
            // which ProductAssemblyReferencesNoWebServerAssembly reads.
            Assert.False(File.Exists(runtimeConfig));
            return;
        }

        Assert.True(File.Exists(runtimeConfig), $"{runtimeConfig} is missing: build Workbench.sln for this configuration first.");
        var frameworks = RuntimeConfigFrameworks(File.ReadAllText(runtimeConfig));

        Assert.Equal([BaseFramework], frameworks);
    }

    [Theory]
    [MemberData(nameof(ProductAssemblies))]
    public void ProductAssemblyReferencesNoWebServerAssembly(string assemblyName)
    {
        var references = AssemblyReferenceNames(ProductAssemblyPath(assemblyName));

        Assert.Contains("System.Runtime", references);
        var violations = references.Where(IsWebServerName).ToList();
        Assert.True(violations.Count == 0, $"{assemblyName}.dll references web server assemblies: {string.Join(", ", violations)}");
    }

    // ---- Listening sockets ----------------------------------------------------------------

    [Theory]
    [MemberData(nameof(ProductAssemblies))]
    public void ProductAssemblyOpensNoListeningSocket(string assemblyName)
    {
        var path = ProductAssemblyPath(assemblyName);
        Assert.True(File.Exists(path), $"{path} is missing: build Workbench.sln for this configuration first.");

        var violations = ListenerReferences(path);

        Assert.True(
            violations.Count == 0,
            $"{assemblyName}.dll references a listener (SEC-15, NFR-06): {string.Join(", ", violations)}");
    }

    /// <summary>
    /// Positive control: <see cref="ListenerCanary"/> in this test assembly references every
    /// listener type and member, and the scan must find each one in the built file.
    /// </summary>
    [Fact]
    public void ListenerScanFindsEveryListenerInTheCanary()
    {
        var found = ListenerReferences(typeof(NoListenerTests).Assembly.Location);

        Assert.Equal(
            ListenerTypes.Concat(ListenerMembers).Order(StringComparer.Ordinal),
            found.Order(StringComparer.Ordinal));
    }

    /// <summary>Positive control for the package, framework and runtimeconfig rules.</summary>
    [Fact]
    public void PackageAndFrameworkRulesFlagWebServers()
    {
        var project = XDocument.Parse(
            """
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <ItemGroup>
                <FrameworkReference Include="Microsoft.AspNetCore.App" />
                <PackageReference Include="Microsoft.AspNetCore.Server.Kestrel" />
                <PackageVersion Include="EmbedIO" Version="[3.5.2]" />
                <PackageReference Include="Avalonia" />
              </ItemGroup>
            </Project>
            """);
        Assert.Equal(4, ProjectFileViolations(project).Count());

        var lockFile =
            """
            {"version":2,"dependencies":{"net10.0":{
              "Avalonia":{"type":"Direct"},
              "Microsoft.AspNetCore.Http.Abstractions":{"type":"Transitive"},
              "Grpc.Core":{"type":"Transitive"}}}}
            """;
        Assert.Equal(["Microsoft.AspNetCore.Http.Abstractions", "Grpc.Core"], LockFileViolations(lockFile));

        var runtimeConfig =
            """
            {"runtimeOptions":{"tfm":"net10.0","frameworks":[
              {"name":"Microsoft.NETCore.App","version":"10.0.0"},
              {"name":"Microsoft.AspNetCore.App","version":"10.0.0"}]}}
            """;
        Assert.Equal([BaseFramework, "Microsoft.AspNetCore.App"], RuntimeConfigFrameworks(runtimeConfig));
        Assert.Equal([BaseFramework], RuntimeConfigFrameworks("""{"runtimeOptions":{"framework":{"name":"Microsoft.NETCore.App"}}}"""));
    }

    // ---- Helpers --------------------------------------------------------------------------

    private static bool IsWebServerName(string name) =>
        WebServerPrefixes.Any(prefix =>
            name.Equals(prefix, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The names of the projects under <c>src/</c>, which are the product. A project's assembly
    /// name is its project name (Directory.Build.props sets no AssemblyName).
    /// </summary>
    private static List<string> ProductProjectNames() =>
        Directory.EnumerateFiles(RepositoryLayout.PathOf("src"), "*.csproj", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>True when the src project's OutputType is Exe or WinExe. A library has no runtimeconfig.</summary>
    private static bool IsExecutableProject(string projectName)
    {
        var project = XDocument.Load(RepositoryLayout.PathOf("src", projectName, projectName + ".csproj"));
        var outputType = project.Descendants().LastOrDefault(element => element.Name.LocalName == "OutputType")?.Value.Trim();
        return outputType is not null
            && (outputType.Equals("Exe", StringComparison.OrdinalIgnoreCase) || outputType.Equals("WinExe", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsBuildOutput(string path)
    {
        var segments = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return segments.Contains("bin") || segments.Contains("obj");
    }

    /// <summary>Web server SDKs, framework references and package references or versions in an MSBuild file.</summary>
    private static IEnumerable<string> ProjectFileViolations(XDocument project)
    {
        var sdk = (string?)project.Root?.Attribute("Sdk") ?? string.Empty;
        if (sdk.Contains("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase))
        {
            yield return $"Sdk {sdk}";
        }

        foreach (var element in project.Descendants())
        {
            var include = (string?)element.Attribute("Include") ?? string.Empty;
            if (element.Name.LocalName is "FrameworkReference" or "PackageReference" or "PackageVersion" or "Sdk"
                && IsWebServerName(include))
            {
                yield return $"{element.Name.LocalName} {include}";
            }
        }
    }

    /// <summary>Every web server package a lock file records, direct or transitive.</summary>
    private static List<string> LockFileViolations(string lockFileJson)
    {
        using var lockFile = JsonDocument.Parse(lockFileJson);
        return lockFile.RootElement.GetProperty("dependencies")
            .EnumerateObject()
            .SelectMany(framework => framework.Value.EnumerateObject())
            .Select(entry => entry.Name)
            .Where(IsWebServerName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The shared frameworks a runtimeconfig.json asks for.</summary>
    private static List<string> RuntimeConfigFrameworks(string runtimeConfigJson)
    {
        using var config = JsonDocument.Parse(runtimeConfigJson);
        var options = config.RootElement.GetProperty("runtimeOptions");

        var frameworks = new List<string>();
        if (options.TryGetProperty("framework", out var single))
        {
            frameworks.Add(single.GetProperty("name").GetString() ?? string.Empty);
        }

        if (options.TryGetProperty("frameworks", out var many))
        {
            frameworks.AddRange(many.EnumerateArray().Select(framework => framework.GetProperty("name").GetString() ?? string.Empty));
        }

        return frameworks;
    }

    /// <summary>
    /// The listener types and members an assembly references, read from its type and member
    /// reference tables without loading it.
    /// </summary>
    internal static List<string> ListenerReferences(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();

        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var handle in metadata.TypeReferences)
        {
            var name = TypeReferenceName(metadata, handle);
            if (ListenerTypes.Contains(name))
            {
                found.Add(name);
            }
        }

        foreach (var handle in metadata.MemberReferences)
        {
            var member = metadata.GetMemberReference(handle);
            if (member.Parent.Kind != HandleKind.TypeReference)
            {
                continue;
            }

            var qualified = TypeReferenceName(metadata, (TypeReferenceHandle)member.Parent) + "::" + metadata.GetString(member.Name);
            if (ListenerMembers.Contains(qualified))
            {
                found.Add(qualified);
            }
        }

        return [.. found];
    }

    private static string TypeReferenceName(MetadataReader metadata, TypeReferenceHandle handle)
    {
        var type = metadata.GetTypeReference(handle);
        var name = metadata.GetString(type.Name);
        if (type.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            return TypeReferenceName(metadata, (TypeReferenceHandle)type.ResolutionScope) + "+" + name;
        }

        var ns = metadata.GetString(type.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    private static List<string> AssemblyReferenceNames(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        return metadata.AssemblyReferences
            .Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))
            .ToList();
    }

    /// <summary>
    /// The product assembly in the configuration and target framework this test assembly was
    /// built for (<c>src/&lt;name&gt;/bin/&lt;Configuration&gt;/&lt;tfm&gt;</c>).
    /// </summary>
    private static string ProductAssemblyPath(string assemblyName)
    {
        var testsOutput = Path.GetDirectoryName(typeof(NoListenerTests).Assembly.Location)!;
        var targetFramework = Path.GetFileName(testsOutput);
        var configuration = Path.GetFileName(Path.GetDirectoryName(testsOutput)!);
        return RepositoryLayout.PathOf("src", assemblyName, "bin", configuration, targetFramework, assemblyName + ".dll");
    }

    /// <summary>
    /// The scan's positive control. It is compiled into this test assembly so its references are
    /// in the metadata, and it is never called.
    /// </summary>
    private static class ListenerCanary
    {
        public static void NeverCalled()
        {
            using var http = new HttpListener();
            var tcp = new TcpListener(IPAddress.Loopback, 0);
            tcp.Stop();
            using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            socket.Listen();
            using var udp = new UdpClient(41234);
            _ = QuicListener.IsSupported;
        }
    }
}
