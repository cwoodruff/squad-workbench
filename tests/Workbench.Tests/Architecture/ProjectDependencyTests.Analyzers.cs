using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using Workbench.Core.Runtime;

namespace Workbench.Tests.Architecture;

/// <summary>
/// WB-012c, Bishop on PR #145: the compile-set guard admits generator output by the generator's
/// assembly and type names in the document path, and whoever writes a generator picks both. So
/// each generator is also bound to where it really comes from. The analyzers Core's compiler is
/// given are read from the build itself (the <c>/analyzer:</c> arguments MSBuild passes to the
/// compiler for Core, in this configuration), and every analyzer assembly that contains a source
/// generator, or that carries the name of one, must be in <see cref="KnownGeneratorAnalyzers"/>,
/// sit in the targeting pack or in its pinned package, and carry the expected strong-name public
/// key token. A generator document in Core's PDB must name a generator one of those verified
/// analyzers contains.
/// </summary>
public sealed partial class ProjectDependencyTests
{
    private const string TargetingPackName = "Microsoft.NETCore.App";

    /// <summary>The custom attribute that makes a type a source generator for the compiler.</summary>
    private const string GeneratorAttributeNamespace = "Microsoft.CodeAnalysis";

    private const string GeneratorAttributeName = "GeneratorAttribute";

    /// <summary>
    /// Every analyzer assembly Core's compiler may be given that contains a source generator, with
    /// its source: the targeting pack (<c>Microsoft.NETCore.App.Ref/&lt;version&gt;/analyzers/dotnet/cs</c>,
    /// <see cref="GeneratorAnalyzer.Package"/> null) or the named package at the version Core's lock
    /// file pins, and its public key token. The first three are the analyzers of
    /// <see cref="AllowedSourceGenerators"/>. The others come with the targeting pack or with a
    /// package Core already references; their output is not allowed, so their documents fail the
    /// compile-set check. Any other analyzer that contains a generator is a violation.
    /// </summary>
    private static readonly GeneratorAnalyzer[] KnownGeneratorAnalyzers =
    [
        new("System.Text.RegularExpressions.Generator", null, "b03f5f7f11d50a3a"),
        new("System.Text.Json.SourceGeneration", null, "cc7b13ffcd2ddd51"),
        new("Microsoft.Extensions.Logging.Generators", "Microsoft.Extensions.Logging.Abstractions", "adb9793829ddae60"),

        // Given to every net10.0 compilation with the targeting pack. No output allowed.
        new("Microsoft.Interop.ComInterfaceGenerator", null, "b03f5f7f11d50a3a"),
        new("Microsoft.Interop.JavaScript.JSImportGenerator", null, "b03f5f7f11d50a3a"),
        new("Microsoft.Interop.LibraryImportGenerator", null, "b03f5f7f11d50a3a"),

        // Ships in Microsoft.Extensions.Options (2.17 Hosting row). No output allowed.
        new("Microsoft.Extensions.Options.SourceGeneration", "Microsoft.Extensions.Options", "adb9793829ddae60"),
    ];

    private static readonly Lazy<CoreAnalyzerQuery> CoreBuildAnalyzers = new(QueryCoreAnalyzers);

    [Fact]
    public void EveryAllowedSourceGeneratorHasAKnownSource()
    {
        foreach (var (assembly, _) in AllowedSourceGenerators)
        {
            Assert.Contains(KnownGeneratorAnalyzers, known => known.Assembly == assembly);
        }
    }

    /// <summary>
    /// On the real build: every analyzer Core's compiler is given that contains a generator, or is
    /// named like one, comes from its known source with its public key token; and every generator
    /// document in Core's PDB names a generator that one of those verified analyzers contains.
    /// </summary>
    [Fact]
    public void CoreGeneratorsComeFromTheTargetingPackOrTheirPinnedPackage()
    {
        var (analyzers, sources) = CoreAnalyzers();

        // The read works: the build gives Core the three allowed generators, with their types.
        foreach (var (assembly, type) in AllowedSourceGenerators)
        {
            Assert.Contains(analyzers, analyzer => analyzer.Name == assembly && analyzer.Generators.Contains(type));
        }

        var violations = AnalyzerViolations(analyzers, sources);
        Assert.True(
            violations.Count == 0,
            "Workbench.Core is given a source generator that is not from its known source: "
            + string.Join(" | ", violations)
            + " | analyzers: " + string.Join(", ", analyzers.Select(analyzer => $"{analyzer.Name} {analyzer.Version} {analyzer.PublicKeyToken} sha256:{analyzer.Sha256} {analyzer.Path}")));

        var unbound = GeneratorDocumentsWithoutAnalyzer(CompiledDocuments(typeof(ISessionRuntime).Assembly.Location), CoreDirectory, analyzers);
        Assert.True(unbound.Count == 0, "Generated documents in Workbench.Core.pdb from no verified analyzer: " + string.Join(", ", unbound));
    }

    /// <summary>
    /// Positive controls, Bishop's repro included: analyzers built here as fixtures, given to the
    /// check with Core's real ones. An analyzer named <c>Microsoft.Extensions.Logging.Generators</c>
    /// that contains <c>LoggerMessageGenerator</c> but sits outside the package fails, as do an
    /// unknown generator, a spoof of a known generator that may not emit, the genuine logging
    /// generator copied elsewhere, and a spoof placed in the trusted folder without the public key
    /// token. An analyzer without a generator, such as the SDK's code analyzers, passes.
    /// </summary>
    [Fact]
    public void AnalyzerCheckFlagsSpoofedGenerators()
    {
        var (analyzers, sources) = CoreAnalyzers();
        var genuineLogging = Assert.Single(analyzers, analyzer => analyzer.Name == "Microsoft.Extensions.Logging.Generators");

        var directory = Directory.CreateTempSubdirectory("wb012c-analyzers-");
        try
        {
            var trustedFolder = Directory.CreateDirectory(Path.Combine(directory.FullName, "pack", "analyzers", "dotnet", "cs")).FullName;
            var copiedLogging = Path.Combine(directory.FullName, "copy", Path.GetFileName(genuineLogging.Path));
            Directory.CreateDirectory(Path.GetDirectoryName(copiedLogging)!);
            File.Copy(genuineLogging.Path, copiedLogging);

            var spoofedLogging = EmitAnalyzerFixture(
                directory.FullName, "Microsoft.Extensions.Logging.Generators", "Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator");
            var unknown = EmitAnalyzerFixture(directory.FullName, "Some.Generator", "Some.Generator.Gen");
            var spoofedInert = EmitAnalyzerFixture(
                directory.FullName, "Microsoft.Interop.LibraryImportGenerator", "Microsoft.Interop.LibraryImportGenerator");
            var spoofedNameOnly = EmitAnalyzerFixture(directory.FullName, "System.Text.RegularExpressions.Generator", generatorType: null);
            var plainAnalyzer = EmitAnalyzerFixture(directory.FullName, "Some.Analyzer", generatorType: null);
            var spoofedInTrustedFolder = EmitAnalyzerFixture(
                trustedFolder, "System.Text.Json.SourceGeneration", "System.Text.Json.SourceGeneration.JsonSourceGenerator");

            // The fixtures read as Bishop's analyzer would: the name and the generator type are there.
            var spoof = ReadAnalyzer(spoofedLogging);
            Assert.Equal("Microsoft.Extensions.Logging.Generators", spoof.Name);
            Assert.Equal(["Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator"], spoof.Generators);
            Assert.Equal(string.Empty, spoof.PublicKeyToken);

            var genuineAndFixtures = analyzers
                .Concat(new[] { copiedLogging, spoofedLogging, unknown, spoofedInert, spoofedNameOnly, plainAnalyzer }.Select(ReadAnalyzer))
                .ToList();
            var flagged = AnalyzerViolations(genuineAndFixtures, sources)
                .Select(violation => violation.Split(": ", 2)[0])
                .ToList();

            Assert.Equal(
                new[]
                {
                    copiedLogging, // genuine bytes and token, wrong place
                    spoofedLogging, spoofedLogging, // Bishop's spoof: wrong place, no token
                    unknown, // a generator that is not known
                    spoofedInert, spoofedInert, // a spoof of a known generator that may not emit
                    spoofedNameOnly, spoofedNameOnly, // an allowed name, no generator type, wrong place, no token
                }.Order(StringComparer.Ordinal),
                flagged.Order(StringComparer.Ordinal));

            // The token is checked even in the trusted folder.
            var inTrustedFolder = AnalyzerViolations(
                [ReadAnalyzer(spoofedInTrustedFolder)], sources with { TargetingPackAnalyzers = trustedFolder });
            Assert.Equal([$"{spoofedInTrustedFolder}: public key token '' is not cc7b13ffcd2ddd51"], inTrustedFolder);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>
    /// The PDB binding: a generator document whose assembly and type segments name an allowed
    /// generator binds only when a verified analyzer of that name contains that generator type.
    /// </summary>
    [Fact]
    public void GeneratorDocumentsBindOnlyToAnalyzersThatContainTheGenerator()
    {
        var obj = Path.Combine(CoreDirectory, "obj", BuildConfiguration, BuildTargetFramework);
        const string Logging = "Microsoft.Extensions.Logging.Generators";
        const string LoggingType = "Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator";
        var bound = Path.Combine(obj, Logging, LoggingType, "LoggerMessage.g.cs");
        var otherType = Path.Combine(obj, Logging, "Microsoft.Extensions.Logging.Generators.Other", "Leak.g.cs");
        var otherAssembly = Path.Combine(obj, "System.Text.Json.SourceGeneration", "System.Text.Json.SourceGeneration.JsonSourceGenerator", "Leak.g.cs");

        CompiledDocument[] documents =
        [
            new(bound, "namespace Workbench.Core;", null),
            new(otherType, "namespace Workbench.Core;", null),
            new(otherAssembly, "namespace Workbench.Core;", null),
            new(Path.Combine(obj, "Workbench.Core.AssemblyInfo.cs"), "namespace Workbench.Core;", null),
        ];
        AnalyzerAssembly[] analyzers = [new("/x/Logging.dll", Logging, "10.0.0.0", "adb9793829ddae60", "00", [LoggingType])];

        Assert.Equal([otherType, otherAssembly], GeneratorDocumentsWithoutAnalyzer(documents, CoreDirectory, analyzers));
    }

    // ---- Helpers --------------------------------------------------------------------------

    /// <summary>An analyzer assembly that contains a source generator, and where it must come from.</summary>
    /// <param name="Assembly">The assembly's simple name, from its metadata.</param>
    /// <param name="Package">The NuGet package that ships it, or null for the targeting pack.</param>
    /// <param name="PublicKeyToken">The strong-name public key token it must carry.</param>
    private sealed record GeneratorAnalyzer(string Assembly, string? Package, string PublicKeyToken);

    /// <summary>One analyzer assembly as the compiler is given it, read from its metadata.</summary>
    private sealed record AnalyzerAssembly(string Path, string Name, string Version, string PublicKeyToken, string Sha256, string[] Generators);

    /// <summary>The trusted analyzer folders of this build: the targeting pack's, and each known package's.</summary>
    private sealed record AnalyzerSources(string TargetingPackAnalyzers, IReadOnlyDictionary<string, string> PackageAnalyzers);

    /// <summary>What MSBuild resolved for Core's compile in this configuration.</summary>
    private sealed record CoreAnalyzerQuery(
        IReadOnlyList<string> AnalyzerPaths, string TargetingPackDirectory, string TargetingPackRoot, string NuGetPackageRoot, string TargetFramework);

    private static (List<AnalyzerAssembly> Analyzers, AnalyzerSources Sources) CoreAnalyzers()
    {
        var query = CoreBuildAnalyzers.Value;
        Assert.Equal(BuildTargetFramework, query.TargetFramework);

        // The targeting pack is the SDK's own Microsoft.NETCore.App.Ref/<version>.
        var packParent = Path.Combine(query.TargetingPackRoot, TargetingPackName + ".Ref");
        Assert.True(
            string.Equals(Path.GetDirectoryName(query.TargetingPackDirectory), packParent, StringComparison.Ordinal),
            $"The {TargetingPackName} targeting pack is at {query.TargetingPackDirectory}, not in {packParent}.");

        using var lockFile = LoadLockFile("src", CoreProjectName);
        var entries = LockFileEntries(lockFile).ToDictionary(entry => entry.Name, entry => entry.Value, StringComparer.Ordinal);
        var packages = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var package in KnownGeneratorAnalyzers.Select(known => known.Package).OfType<string>().Distinct())
        {
            // Pinned: a direct reference to exactly one version, which the lock file resolved.
            Assert.True(entries.TryGetValue(package, out var entry), $"{package} is not in Workbench.Core's lock file.");
            var version = entry.GetProperty("resolved").GetString()!;
            Assert.Equal("Direct", entry.GetProperty("type").GetString());
            Assert.Equal($"[{version}, {version}]", entry.GetProperty("requested").GetString());

            packages[package] = Path.Combine(query.NuGetPackageRoot, package.ToLowerInvariant(), version, "analyzers", "dotnet");
        }

        var sources = new AnalyzerSources(Path.Combine(query.TargetingPackDirectory, "analyzers", "dotnet", "cs"), packages);
        return (query.AnalyzerPaths.Select(ReadAnalyzer).ToList(), sources);
    }

    /// <summary>
    /// Violations of the analyzer rules, each starting with the analyzer path and ": ". An analyzer
    /// that contains a generator, or has the name of a known generator analyzer, must be known,
    /// must sit directly in the targeting pack's analyzer folder or in its package's
    /// <c>analyzers/dotnet/[roslyn*/]cs</c> folder, and must carry the known public key token.
    /// </summary>
    private static List<string> AnalyzerViolations(IEnumerable<AnalyzerAssembly> analyzers, AnalyzerSources sources)
    {
        var violations = new List<string>();
        foreach (var analyzer in analyzers)
        {
            var known = KnownGeneratorAnalyzers.SingleOrDefault(entry => string.Equals(entry.Assembly, analyzer.Name, StringComparison.Ordinal));
            if (known is null)
            {
                if (analyzer.Generators.Length > 0)
                {
                    violations.Add($"{analyzer.Path}: {analyzer.Name} contains source generators ({string.Join(", ", analyzer.Generators)}) and is not a known generator analyzer");
                }

                continue;
            }

            var folder = Path.GetDirectoryName(analyzer.Path)!;
            var inSource = known.Package is null
                ? string.Equals(folder, sources.TargetingPackAnalyzers, StringComparison.Ordinal)
                : sources.PackageAnalyzers.TryGetValue(known.Package, out var packageAnalyzers) && IsPackageAnalyzerFolder(folder, packageAnalyzers);
            if (!inSource)
            {
                violations.Add($"{analyzer.Path}: {analyzer.Name} is not from {known.Package ?? "the targeting pack"}");
            }

            if (!string.Equals(analyzer.PublicKeyToken, known.PublicKeyToken, StringComparison.Ordinal))
            {
                violations.Add($"{analyzer.Path}: public key token '{analyzer.PublicKeyToken}' is not {known.PublicKeyToken}");
            }
        }

        return violations;
    }

    /// <summary>Whether <paramref name="folder"/> is <c>&lt;package analyzers&gt;/cs</c> or <c>&lt;package analyzers&gt;/roslyn*/cs</c>.</summary>
    private static bool IsPackageAnalyzerFolder(string folder, string packageAnalyzers) =>
        IsUnder(folder, packageAnalyzers)
        && Path.GetRelativePath(packageAnalyzers, folder).Split(Path.DirectorySeparatorChar) switch
        {
            ["cs"] => true,
            [var roslyn, "cs"] => roslyn.StartsWith("roslyn", StringComparison.Ordinal),
            _ => false,
        };

    /// <summary>
    /// Generated documents (<c>obj/&lt;Configuration&gt;/&lt;tfm&gt;/&lt;assembly&gt;/&lt;type&gt;/&lt;hint&gt;</c>)
    /// whose assembly and type no analyzer in <paramref name="analyzers"/> contains.
    /// </summary>
    private static List<string> GeneratorDocumentsWithoutAnalyzer(
        IEnumerable<CompiledDocument> documents, string coreDirectory, IReadOnlyCollection<AnalyzerAssembly> analyzers) =>
        documents
            .Where(document => IsUnder(document.Path, coreDirectory))
            .Select(document => (document.Path, Segments: Path.GetRelativePath(coreDirectory, document.Path).Split(Path.DirectorySeparatorChar)))
            .Where(item => item.Segments.Length == 6 && item.Segments[0] == "obj")
            .Where(item => !analyzers.Any(analyzer =>
                string.Equals(analyzer.Name, item.Segments[3], StringComparison.Ordinal) && analyzer.Generators.Contains(item.Segments[4], StringComparer.Ordinal)))
            .Select(item => item.Path)
            .ToList();

    /// <summary>
    /// Reads an analyzer assembly's identity from its metadata (not its file name), its SHA-256,
    /// and the full names of its types that carry <c>Microsoft.CodeAnalysis.GeneratorAttribute</c>,
    /// which is how the compiler finds generators.
    /// </summary>
    private static AnalyzerAssembly ReadAnalyzer(string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var pe = new PEReader(new MemoryStream(bytes));
        Assert.True(pe.HasMetadata, $"{path} is not a .NET assembly.");
        var metadata = pe.GetMetadataReader();
        var definition = metadata.GetAssemblyDefinition();

        // The token the runtime computes from the public key in the metadata (empty when unsigned).
        var token = Convert.ToHexStringLower(definition.GetAssemblyName().GetPublicKeyToken() ?? []);

        var generators = metadata.TypeDefinitions
            .Select(metadata.GetTypeDefinition)
            .Where(type => type.GetCustomAttributes().Any(handle => IsGeneratorAttribute(metadata, metadata.GetCustomAttribute(handle))))
            .Select(type => FullTypeName(metadata, type))
            .ToArray();

        return new(
            Path.GetFullPath(path),
            metadata.GetString(definition.Name),
            definition.Version.ToString(),
            token,
            Convert.ToHexStringLower(SHA256.HashData(bytes)),
            generators);
    }

    private static bool IsGeneratorAttribute(MetadataReader metadata, CustomAttribute attribute)
    {
        EntityHandle attributeType = attribute.Constructor.Kind switch
        {
            HandleKind.MemberReference => metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent,
            HandleKind.MethodDefinition => metadata.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType(),
            _ => default,
        };

        return attributeType.Kind switch
        {
            HandleKind.TypeReference => metadata.GetTypeReference((TypeReferenceHandle)attributeType) is var reference
                && metadata.StringComparer.Equals(reference.Namespace, GeneratorAttributeNamespace)
                && metadata.StringComparer.Equals(reference.Name, GeneratorAttributeName),
            HandleKind.TypeDefinition => metadata.GetTypeDefinition((TypeDefinitionHandle)attributeType) is var definition
                && metadata.StringComparer.Equals(definition.Namespace, GeneratorAttributeNamespace)
                && metadata.StringComparer.Equals(definition.Name, GeneratorAttributeName),
            _ => false,
        };
    }

    private static string FullTypeName(MetadataReader metadata, TypeDefinition type)
    {
        var name = metadata.GetString(type.Name);
        if (type.GetDeclaringType() is { IsNil: false } declaring)
        {
            return FullTypeName(metadata, metadata.GetTypeDefinition(declaring)) + "+" + name;
        }

        var ns = metadata.GetString(type.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    /// <summary>
    /// Asks MSBuild what Core's compiler is given, as a design-time build does: the <c>Compile</c>
    /// target runs with the compiler call skipped, and the <c>/analyzer:</c> arguments of the
    /// compiler command line it would have run are read back, so analyzer items added by any
    /// target before the compile are included. Nothing is compiled; Core's assembly is untouched.
    /// </summary>
    private static CoreAnalyzerQuery QueryCoreAnalyzers()
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host ? host : "dotnet")
        {
            WorkingDirectory = RepositoryLayout.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[]
        {
            "msbuild", CoreProjectFile, "-nologo", "-nodeReuse:false",
            $"-p:Configuration={BuildConfiguration}", "-t:Compile",
            "-p:SkipCompilerExecution=true", "-p:ProvideCommandLineArgs=true", "-p:NonExistentFile=__NonExistentFile__",
            "-getItem:CscCommandLineArgs", "-getItem:ResolvedTargetingPack",
            "-getProperty:NuGetPackageRoot", "-getProperty:NetCoreTargetingPackRoot", "-getProperty:TargetFramework",
        })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        Assert.True(process.WaitForExit(TimeSpan.FromMinutes(3)), "dotnet msbuild did not finish in 3 minutes.");
        Assert.True(process.ExitCode == 0, $"dotnet msbuild failed ({process.ExitCode}): {output} {error.Result}");

        using var json = JsonDocument.Parse(output[output.IndexOf('{', StringComparison.Ordinal)..]);
        var properties = json.RootElement.GetProperty("Properties");
        var items = json.RootElement.GetProperty("Items");

        var analyzers = items.GetProperty("CscCommandLineArgs").EnumerateArray()
            .Select(item => item.GetProperty("Identity").GetString()!)
            .Where(argument => argument.StartsWith("/analyzer:", StringComparison.Ordinal))
            .Select(argument => Path.GetFullPath(argument["/analyzer:".Length..].Trim('"')))
            .ToList();

        var pack = Assert.Single(
            items.GetProperty("ResolvedTargetingPack").EnumerateArray(),
            item => item.GetProperty("Identity").GetString() == TargetingPackName);

        return new(
            analyzers,
            Path.GetFullPath(pack.GetProperty("Path").GetString()!),
            Path.GetFullPath(properties.GetProperty("NetCoreTargetingPackRoot").GetString()!),
            Path.GetFullPath(properties.GetProperty("NuGetPackageRoot").GetString()!),
            properties.GetProperty("TargetFramework").GetString()!);
    }

    /// <summary>
    /// A test fixture analyzer: an assembly named <paramref name="assemblyName"/>, written to
    /// <paramref name="directory"/>, with a type <paramref name="generatorType"/> that carries its
    /// own <c>Microsoft.CodeAnalysis.GeneratorAttribute</c>, as a spoofed generator would. It has no
    /// strong name. Returns the file path.
    /// </summary>
    private static string EmitAnalyzerFixture(string directory, string assemblyName, string? generatorType)
    {
        var builder = new PersistedAssemblyBuilder(new AssemblyName(assemblyName), typeof(object).Assembly);
        var module = builder.DefineDynamicModule(assemblyName);

        var attribute = module.DefineType(
            $"{GeneratorAttributeNamespace}.{GeneratorAttributeName}", TypeAttributes.Public | TypeAttributes.Sealed, typeof(Attribute));
        var constructor = attribute.DefineDefaultConstructor(MethodAttributes.Public);
        attribute.CreateType();

        if (generatorType is not null)
        {
            var generator = module.DefineType(generatorType, TypeAttributes.Public | TypeAttributes.Sealed);
            generator.SetCustomAttribute(new CustomAttributeBuilder(constructor, []));
            generator.CreateType();
        }

        var path = Path.Combine(directory, $"{assemblyName}.{Guid.NewGuid():N}.dll");
        builder.Save(path);
        return path;
    }
}
