using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;

namespace Workbench.Tests.Architecture;

/// <summary>
/// NFR-08 and the WB-012 acceptance criterion "the contracts compile with no reference to any
/// SDK package": only the Copilot adapter may reference the Copilot SDK or Squad.Agents.AI. The
/// adapter is exactly one folder and namespace pair, <c>src/Workbench.Core/Runtime/Copilot</c>
/// and <c>Workbench.Core.Runtime.Copilot</c> (spec 2.8), and every scan below exempts exactly
/// that pair. The rules hold before and after WB-024 adds the packages to Core.
/// </summary>
/// <remarks>
/// Layers, each with a committed positive control:
/// <list type="bullet">
/// <item><description>Packages: no MSBuild file but Core's project adds an SDK package, and no
/// other project's lock file has a direct SDK entry (this catches conditional, imported and
/// global package references whatever file declares them).</description></item>
/// <item><description>MSBuild items: no MSBuild file in the repository adds a global
/// <c>Using</c> of an SDK namespace or of a name it cannot resolve without evaluating MSBuild,
/// compiles a file from outside <c>src/</c>, or imports a file the scan does not read. The scan
/// includes dot-directories, skipping only <c>.git</c> and other checkouts (agent
/// worktrees).</description></item>
/// <item><description>Source: no .cs file outside the adapter folder names an SDK namespace,
/// and the adapter folder holds exactly the adapter namespace.</description></item>
/// <item><description>Compiled Core: no type outside the adapter namespace names an SDK type in
/// a signature, attribute, generic constraint, local, catch clause or method body IL.</description></item>
/// <item><description>Compiled output (ProjectDependencyTests.CompiledOutput.cs): Cli, App and
/// the test assembly reference no SDK assembly, and Core's compile set, read from its portable
/// PDB, holds only files under <c>src/Workbench.Core</c>, of which only the adapter folder names
/// an SDK namespace.</description></item>
/// </list>
/// </remarks>
public sealed partial class ProjectDependencyTests
{
    private const string AdapterNamespace = "Workbench.Core.Runtime.Copilot";

    /// <summary>Package, assembly and namespace prefixes of the agent runtime SDKs (ADR-0004).</summary>
    private static readonly string[] SdkPrefixes = ["GitHub.Copilot", "Squad.Agents", "Microsoft.Agents", "Microsoft.Extensions.AI"];

    private static readonly string[] MsBuildExtensions = [".csproj", ".props", ".targets", ".proj", ".vbproj", ".fsproj"];

    private static string AdapterFolder =>
        RepositoryLayout.PathOf("src", "Workbench.Core", "Runtime", "Copilot") + Path.DirectorySeparatorChar;

    private static string CoreProjectFile => ProjectFilePath("src", CoreProjectName);

    // ---- Packages -------------------------------------------------------------------------

    [Fact]
    public void OnlyCoreAddsRuntimeSdkPackages()
    {
        var violations = RepositoryMsBuildFiles()
            .Where(path => !string.Equals(path, CoreProjectFile, StringComparison.Ordinal))
            .Where(path => !IsUnder(path, RepositoryLayout.PathOf("spikes")))
            .SelectMany(path => SdkPackageReferencesIn(XDocument.Load(path))
                .Select(found => $"{Path.GetRelativePath(RepositoryLayout.Root, path)}: {found}"))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Only Workbench.Core.csproj (for its Runtime/Copilot adapter) may add the runtime SDK packages: "
            + string.Join(", ", violations));
    }

    [Fact]
    public void NonCoreProjectsHaveNoDirectSdkPackageInTheirLockFile()
    {
        var projects = Directory.EnumerateFiles(RepositoryLayout.PathOf("src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(RepositoryLayout.PathOf("tests"), "*.csproj", SearchOption.AllDirectories))
            .Where(path => !IsBuildOutput(path))
            .Where(path => !string.Equals(path, CoreProjectFile, StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(projects);

        var violations = new List<string>();
        foreach (var project in projects)
        {
            var name = Path.GetFileNameWithoutExtension(project);
            var lockFilePath = Path.Combine(Path.GetDirectoryName(project)!, "packages.lock.json");
            if (!File.Exists(lockFilePath))
            {
                violations.Add($"{name}: missing lock file");
                continue;
            }

            violations.AddRange(DirectSdkEntriesIn(File.ReadAllText(lockFilePath)).Select(entry => $"{name}: {entry}"));
        }

        Assert.True(
            violations.Count == 0,
            "Only Workbench.Core may depend directly on the runtime SDK packages: " + string.Join(", ", violations));
    }

    // ---- MSBuild items --------------------------------------------------------------------

    [Fact]
    public void NoMsBuildFileAddsSdkUsingsOrCompilesFilesFromOutsideSrc()
    {
        var files = RepositoryMsBuildFiles().ToList();

        Assert.Contains(CoreProjectFile, files);
        Assert.Contains(RepositoryLayout.PathOf("Directory.Build.props"), files);

        var scanned = files.ToHashSet(StringComparer.Ordinal);
        var violations = files
            .SelectMany(path => MsBuildItemViolationsIn(XDocument.Load(path), path, scanned)
                .Select(found => $"{Path.GetRelativePath(RepositoryLayout.Root, path)}: {found}"))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "MSBuild files add SDK or unresolvable usings, compile files from outside src/ or import unscanned files: "
            + string.Join(", ", violations));
    }

    // ---- Source ---------------------------------------------------------------------------

    [Fact]
    public void SourceOutsideTheAdapterNamesNoSdkNamespace()
    {
        var sources = SourceFiles().Where(path => !IsUnder(path, AdapterFolder)).ToList();

        Assert.NotEmpty(sources);

        var violations = sources
            .Where(path => SdkNamespaceReference().IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(RepositoryLayout.Root, path))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Only src/Workbench.Core/Runtime/Copilot may name the runtime SDK namespaces: " + string.Join(", ", violations));
    }

    [Fact]
    public void TheAdapterFolderAndNamespaceAreExactlyOnePair()
    {
        var violations = new List<string>();
        foreach (var path in SourceFiles())
        {
            var text = File.ReadAllText(path);
            var relative = Path.GetRelativePath(RepositoryLayout.Root, path);
            var inFolder = IsUnder(path, AdapterFolder);

            foreach (var ns in NamespaceDeclaration().Matches(text).Select(match => match.Groups["name"].Value))
            {
                if (IsAdapterNamespace(ns) != inFolder)
                {
                    violations.Add($"{relative} declares {ns}");
                }
            }

            // A global using in the adapter would make SDK names visible outside the folder.
            if (inFolder && GlobalSdkUsing().IsMatch(text))
            {
                violations.Add($"{relative} has a global using of an SDK namespace");
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Only src/Workbench.Core/Runtime/Copilot may declare {AdapterNamespace}, and it may declare nothing else: "
            + string.Join(", ", violations));
    }

    // ---- Compiled Core --------------------------------------------------------------------

    [Fact]
    public void CoreTypesOutsideTheAdapterExposeNoSdkTypes()
    {
        var core = typeof(ISessionRuntime).Assembly;

        var violations = core.GetTypes()
            .Where(type => !IsInAdapter(type))
            .SelectMany(type => SdkTypesIn(type, SdkPrefixes).Select(found => $"{type.FullName} -> {found}"))
            .Concat(core.GetCustomAttributesData().SelectMany(AttributeTypes).Where(found => Matches(found, SdkPrefixes))
                .Select(found => $"assembly attribute -> {found.FullName}"))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Types outside " + AdapterNamespace + " expose runtime SDK types: " + string.Join(", ", violations));
    }

    [Fact]
    public void CoreMethodBodiesOutsideTheAdapterUseNoSdkMembers()
    {
        var core = typeof(ISessionRuntime).Assembly;
        var scanned = core.GetTypes().Where(type => !IsInAdapter(type)).ToList();

        Assert.NotEmpty(scanned);

        var violations = scanned
            .SelectMany(type => SdkUsesInBodies(type, SdkPrefixes).Select(found => $"{type.FullName} -> {found}"))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Method bodies outside " + AdapterNamespace + " use runtime SDK members: " + string.Join(", ", violations));
    }

    // ---- Positive controls ----------------------------------------------------------------

    [Theory]
    [InlineData("using GitHub.Copilot.SDK;")]
    [InlineData("global using GitHub.Copilot.SDK;")]
    [InlineData("using static GitHub.Copilot.SDK.PermissionHandler;")]
    [InlineData("using Sdk = GitHub.Copilot.SDK;")]
    [InlineData("var client = new global::GitHub.Copilot.SDK.CopilotClient();")]
    [InlineData("var agent = new Squad.Agents.AI.SquadAgent();")]
    [InlineData("using Microsoft.Agents.AI;")]
    [InlineData("using Microsoft.Extensions.AI;")]
    [InlineData("using Microsoft.Extensions.AI.Abstractions;")]
    [InlineData("var client = new GitHub . Copilot . SDK.CopilotClient();")]
    [InlineData("var client = new GitHub\n    .Copilot.SDK.CopilotClient();")]
    public void SourceRegexFlagsSdkNamespaceReferences(string source)
    {
        Assert.Matches(SdkNamespaceReference(), source);
    }

    [Theory]
    [InlineData("using GitHub.Octokit;")]
    [InlineData("var copilot = \"GitHubCopilot\";")]
    [InlineData("namespace Workbench.Core.Runtime;")]
    [InlineData("using Microsoft.Extensions.Logging;")]
    public void SourceRegexIgnoresOtherNames(string source)
    {
        Assert.DoesNotMatch(SdkNamespaceReference(), source);
    }

    [Fact]
    public void SourceScanSeesAdapterNamespaceDeclarations()
    {
        string[] declared =
        [
            .. NamespaceDeclaration().Matches("namespace Workbench.Core.Runtime.Copilot;\n").Select(m => m.Groups["name"].Value),
            .. NamespaceDeclaration().Matches("  namespace Workbench.Core.Runtime.Copilot.Events\n{\n}").Select(m => m.Groups["name"].Value),
        ];

        Assert.Equal([AdapterNamespace, AdapterNamespace + ".Events"], declared);
        Assert.All(declared, ns => Assert.True(IsAdapterNamespace(ns)));
        Assert.False(IsAdapterNamespace("Workbench.Core.Runtime.CopilotX"));
        Assert.Matches(GlobalSdkUsing(), "global using GitHub.Copilot.SDK;");
        Assert.Matches(GlobalSdkUsing(), "global using Sdk = Squad.Agents.AI;");
    }

    [Theory]
    [InlineData("""<Project><ItemGroup><Using Include="GitHub.Copilot.SDK" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup Condition="'$(X)' == ''"><Using Include="Squad.Agents.AI" Alias="Sdk" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><Using Include="GitHub.Copilot.SDK.CopilotClient" Static="true" /></ItemGroup></Project>""")]
    [InlineData("""<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003"><ItemGroup><Using Include="GitHub.Copilot.SDK" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><Compile Include="..\..\spikes\spike-a-sdk\Program.cs" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><Compile Include="../../spikes/**/*.cs" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><Compile Include="Own.cs;..\..\tests\Workbench.Tests\Leak.cs" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><Compile Include="$(SharedSources)\*.cs" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><Compile Include="/etc/Leak.cs" /></ItemGroup></Project>""")]
    [InlineData("""<Project><PropertyGroup><RuntimeNs>GitHub.Copilot</RuntimeNs></PropertyGroup><ItemGroup><Using Include="$(RuntimeNs)" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><Using Include="@(SdkNamespaces)" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><Using Include="%(Ns.Identity)" /></ItemGroup></Project>""")]
    [InlineData("""<Project><Import Project="..\..\.build\cli.props" /></Project>""")]
    [InlineData("""<Project><Import Project="$(SharedBuild)\leak.targets" /></Project>""")]
    [InlineData("""<Project><Import Project="Build\*.targets" /></Project>""")]
    public void MsBuildScanFlagsSdkUsingsAndOutsideSources(string project)
    {
        Assert.NotEmpty(MsBuildItemViolationsIn(XDocument.Parse(project), CoreProjectFile, new HashSet<string> { CoreProjectFile }));
    }

    /// <summary>
    /// A relative <c>Compile Include</c> in an imported file resolves against the importing
    /// project, not the file, so the scan cannot place it: Kane's m5 put
    /// <c>../../tests/Leak/OutsideLeak.cs</c> in <c>src/Workbench.Core/Build/extra.targets</c>,
    /// which reads as inside <c>src/</c> from the file but compiles from <c>tests/</c>.
    /// </summary>
    [Theory]
    [InlineData("""<Project><ItemGroup><Compile Include="../../tests/Leak/OutsideLeak.cs" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><Compile Include="Extra.cs" /></ItemGroup></Project>""")]
    public void MsBuildScanFlagsRelativeCompileItemsInImportedFiles(string targets)
    {
        var path = RepositoryLayout.PathOf("src", "Workbench.Core", "Build", "extra.targets");

        Assert.NotEmpty(MsBuildItemViolationsIn(XDocument.Parse(targets), path, new HashSet<string> { path }));
    }

    [Fact]
    public void MsBuildScanAcceptsImportsOfScannedFiles()
    {
        var shared = RepositoryLayout.PathOf("src", "Shared.targets");
        const string project = """<Project><Import Project="..\Shared.targets" /><Import Project="Sdk.targets" Sdk="Microsoft.NET.Sdk" /><Import Project="$(MSBuildThisFileDirectory)../Shared.targets" /></Project>""";

        Assert.Empty(MsBuildItemViolationsIn(XDocument.Parse(project), CoreProjectFile, new HashSet<string> { CoreProjectFile, shared }));
    }

    /// <summary>
    /// The repository walk reads dot-directories (Kane's m7 imported an SDK <c>Using</c> from
    /// <c>.build/cli.props</c>) and skips only <c>.git</c>, build output and other checkouts.
    /// </summary>
    [Fact]
    public void MsBuildWalkReadsDotDirectoriesAndSkipsOtherCheckouts()
    {
        var root = Directory.CreateTempSubdirectory("wb-msbuild-walk-").FullName;
        try
        {
            string[] expected =
            [
                Write(root, "Directory.Build.props"),
                Write(root, ".build", "cli.props"),
                Write(root, ".github", "shared.targets"),
                Write(root, ".claude", "agents.props"),
                Write(root, "src", "App", "App.csproj"),
            ];

            Write(root, ".git", "hooks", "x.props");
            Write(root, ".claude", "worktrees", "agent-1", "Directory.Build.props");
            Write(root, "vendor", "other-checkout", "Other.csproj");
            File.WriteAllText(Path.Combine(root, "vendor", "other-checkout", ".git"), "gitdir: elsewhere");
            Write(root, "src", "App", "obj", "App.csproj.nuget.g.props");
            Write(root, "src", "App", "bin", "Release", "x.targets");

            Assert.Equal(expected.Order(StringComparer.Ordinal), RepositoryMsBuildFiles(root).Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }

        static string Write(string root, params string[] segments)
        {
            var path = Path.Combine([root, .. segments]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "<Project />");
            return path;
        }
    }

    [Theory]
    [InlineData("""<Project><ItemGroup><Using Include="Xunit" /><Compile Include="Runtime/Extra.cs" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><Compile Include="$(MSBuildThisFileDirectory)Runtime\**\*.cs" /><Compile Remove="..\..\spikes\x.cs" /></ItemGroup></Project>""")]
    public void MsBuildScanAcceptsOrdinaryItems(string project)
    {
        Assert.Empty(MsBuildItemViolationsIn(XDocument.Parse(project), CoreProjectFile, new HashSet<string> { CoreProjectFile }));
    }

    [Theory]
    [InlineData("""<Project><ItemGroup><PackageReference Include="GitHub.Copilot.SDK" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup Condition="'$(MSBuildProjectName)' == 'Workbench.Cli'"><PackageReference Include="Squad.Agents.AI" /></ItemGroup></Project>""")]
    [InlineData("""<Project><ItemGroup><GlobalPackageReference Include="GitHub.Copilot.SDK" Version="1.0.29" /></ItemGroup></Project>""")]
    [InlineData("""<Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003"><ItemGroup><PackageReference Include="github.copilot.sdk" /></ItemGroup></Project>""")]
    public void PackageScanFlagsSdkPackageReferences(string project)
    {
        Assert.NotEmpty(SdkPackageReferencesIn(XDocument.Parse(project)));
    }

    [Fact]
    public void PackageScanAllowsCentralVersionsOnly()
    {
        // Directory.Packages.props may pin the SDK version for Core; that adds no reference.
        const string props = """<Project><ItemGroup><PackageVersion Include="GitHub.Copilot.SDK" Version="1.0.29" /><PackageReference Include="xunit.v3" /></ItemGroup></Project>""";

        Assert.Empty(SdkPackageReferencesIn(XDocument.Parse(props)));
    }

    [Fact]
    public void LockFileScanFlagsDirectSdkEntriesOnly()
    {
        const string lockFile = """
            {
              "version": 2,
              "dependencies": {
                "net10.0": {
                  "GitHub.Copilot.SDK": { "type": "Direct", "requested": "[1.0.29, )", "resolved": "1.0.29" },
                  "Squad.Agents.AI": { "type": "Transitive", "resolved": "2.0.0" },
                  "xunit.v3": { "type": "Direct", "requested": "[3.0.0, )", "resolved": "3.0.0" }
                },
                "net10.0/osx-arm64": {
                  "Squad.Agents.AI": { "type": "Direct", "requested": "[2.0.0, )", "resolved": "2.0.0" }
                }
              }
            }
            """;

        Assert.Equal(["GitHub.Copilot.SDK", "Squad.Agents.AI"], DirectSdkEntriesIn(lockFile).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Shows the signature scan finds a forbidden type in every position it covers, so
    /// <see cref="CoreTypesOutsideTheAdapterExposeNoSdkTypes"/> cannot pass only because the scan
    /// sees nothing. Core's own assembly, or this test assembly, stands in for an SDK.
    /// </summary>
    [Fact]
    public void SignatureScanFindsForbiddenTypesInEveryPosition()
    {
        string[] coreAsForbidden = ["Workbench.Core"];
        string[] testsAsForbidden = ["Workbench.Tests"];

        Assert.Contains("Workbench.Core.Approvals.ApprovalId", SdkTypesIn(typeof(ExposesInField), coreAsForbidden));
        Assert.Contains("Workbench.Core.Approvals.ApprovalDecision", SdkTypesIn(typeof(ExposesInGenericReturn), coreAsForbidden));
        Assert.Contains("Workbench.Core.Runtime.IRuntimeSession", SdkTypesIn(typeof(ExposesAsInterface), coreAsForbidden));
        Assert.Contains("Workbench.Core.Approvals.ApprovalRequest", SdkTypesIn(typeof(ExposesInParameter), coreAsForbidden));
        Assert.Contains("Workbench.Core.Runtime.ISessionRuntime", SdkTypesIn(typeof(ConstrainedType<>), coreAsForbidden));
        Assert.Contains("Workbench.Core.Runtime.IRuntimeSession", SdkTypesIn(typeof(ConstrainedMethod), coreAsForbidden));
        Assert.Contains(typeof(FakeSdkAttribute).FullName!, SdkTypesIn(typeof(AttributedType), testsAsForbidden));
        Assert.Contains(typeof(FakeSdkAttribute).FullName!, SdkTypesIn(typeof(AttributedMember), testsAsForbidden));
        Assert.Empty(SdkTypesIn(typeof(ExposesNothing), coreAsForbidden));
    }

    /// <summary>
    /// Shows the IL scan finds forbidden members used only inside method bodies, where no
    /// signature names them.
    /// </summary>
    [Fact]
    public void IlScanFindsForbiddenMembersInMethodBodies()
    {
        string[] coreAsForbidden = ["Workbench.Core"];

        var call = SdkUsesInBodies(typeof(UsesInBodyCall), coreAsForbidden).ToList();
        var construct = SdkUsesInBodies(typeof(UsesInBodyNew), coreAsForbidden).ToList();
        var field = SdkUsesInBodies(typeof(UsesInBodyStaticProperty), coreAsForbidden).ToList();
        var typeOf = SdkUsesInBodies(typeof(UsesInBodyTypeOf), coreAsForbidden).ToList();
        var local = SdkUsesInBodies(typeof(UsesInBodyLocal), coreAsForbidden).ToList();

        Assert.Contains(call, found => found.Contains("Workbench.Core.Approvals.ApprovalId", StringComparison.Ordinal));
        Assert.Contains(construct, found => found.Contains("Workbench.Core.Runtime.RuntimeStartException", StringComparison.Ordinal));
        Assert.Contains(field, found => found.Contains("Workbench.Core.Approvals.ApprovalDecision", StringComparison.Ordinal));
        Assert.Contains(typeOf, found => found.Contains("Workbench.Core.Runtime.ISessionRuntime", StringComparison.Ordinal));
        Assert.Contains(local, found => found.Contains("Workbench.Core.Approvals.ApprovalId", StringComparison.Ordinal));
        Assert.Empty(SdkUsesInBodies(typeof(ExposesNothing), coreAsForbidden));

        // The signature scan alone does not see these: only the IL scan does.
        Assert.Empty(SdkTypesIn(typeof(UsesInBodyNew), coreAsForbidden));
    }

    // ---- Helpers --------------------------------------------------------------------------

    private static bool IsSdkName(string name) =>
        SdkPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static bool IsAdapterNamespace(string ns) =>
        ns == AdapterNamespace || ns.StartsWith(AdapterNamespace + ".", StringComparison.Ordinal);

    private static bool IsInAdapter(Type type) => type.Namespace is { } ns && IsAdapterNamespace(ns);

    private static bool IsUnder(string path, string directory)
    {
        var prefix = directory.EndsWith(Path.DirectorySeparatorChar) ? directory : directory + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.Ordinal);
    }

    private static bool IsBuildOutput(string path)
    {
        var separator = Path.DirectorySeparatorChar;
        return path.Contains($"{separator}obj{separator}", StringComparison.Ordinal)
            || path.Contains($"{separator}bin{separator}", StringComparison.Ordinal);
    }

    private static IEnumerable<string> SourceFiles() =>
        Directory.EnumerateFiles(RepositoryLayout.PathOf("src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path));

    /// <summary>
    /// Every MSBuild file under <paramref name="root"/> (the repository by default): project
    /// files, .props, .targets, Directory.*. Dot-directories are read; skipped are <c>.git</c>,
    /// <c>.claude/worktrees</c>, any other directory that is its own checkout (it holds a
    /// <c>.git</c> file or folder, as a worktree or submodule does), and build output.
    /// </summary>
    private static IEnumerable<string> RepositoryMsBuildFiles(string? root = null)
    {
        root ??= RepositoryLayout.Root;
        var worktrees = Path.Combine(root, ".claude", "worktrees");
        var pending = new Stack<string>([root]);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                // Directory.Build.props/.targets and Directory.Packages.props are covered by extension.
                if (MsBuildExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }

            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                var name = Path.GetFileName(child);
                var otherCheckout = string.Equals(child, worktrees, StringComparison.Ordinal)
                    || File.Exists(Path.Combine(child, ".git")) || Directory.Exists(Path.Combine(child, ".git"));
                if (!otherCheckout && name is not (".git" or "bin" or "obj" or "node_modules" or "TestResults"))
                {
                    pending.Push(child);
                }
            }
        }
    }

    private static IEnumerable<XElement> Items(XDocument document, string localName) =>
        document.Descendants().Where(element => element.Name.LocalName == localName);

    /// <summary>SDK packages added by PackageReference or GlobalPackageReference, any condition.</summary>
    private static IEnumerable<string> SdkPackageReferencesIn(XDocument document) =>
        Items(document, "PackageReference").Concat(Items(document, "GlobalPackageReference"))
            .Select(element => (string?)element.Attribute("Include") ?? string.Empty)
            .SelectMany(include => include.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(IsSdkName);

    /// <summary>
    /// In the MSBuild file at <paramref name="filePath"/>: <c>Using</c> items that name an SDK
    /// namespace or cannot be resolved without evaluating MSBuild (fail closed on <c>$(</c>,
    /// <c>@(</c>, <c>%(</c>); <c>Compile Include</c> items that resolve outside <c>src/</c>,
    /// cannot be resolved, or are relative in a file that is not a project (an imported file's
    /// relative items resolve against the importing project, which the scan cannot know); and
    /// <c>Import</c> elements whose file is not in <paramref name="scanned"/>.
    /// </summary>
    private static List<string> MsBuildItemViolationsIn(XDocument document, string filePath, HashSet<string> scanned)
    {
        var fileDirectory = Path.GetDirectoryName(filePath)!;
        var isProject = Path.GetExtension(filePath).EndsWith("proj", StringComparison.OrdinalIgnoreCase);

        var violations = new List<string>();
        foreach (var include in Items(document, "Using")
            .Select(element => (string?)element.Attribute("Include") ?? string.Empty)
            .SelectMany(include => include.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            if (IsSdkName(include))
            {
                violations.Add($"Using {include}");
            }
            else if (NeedsEvaluation(include))
            {
                violations.Add($"Using {include} (cannot be resolved)");
            }
        }

        foreach (var import in Items(document, "Import"))
        {
            var project = (string?)import.Attribute("Project") ?? string.Empty;
            if (import.Attribute("Sdk") is not null)
            {
                continue;
            }

            var expanded = ExpandThisFile(project, fileDirectory);
            if (NeedsEvaluation(expanded) || expanded.IndexOfAny(['*', '?']) >= 0)
            {
                violations.Add($"Import {project} (cannot be resolved)");
                continue;
            }

            var resolved = Path.GetFullPath(Path.Combine(fileDirectory, expanded));
            if (!scanned.Contains(resolved))
            {
                violations.Add($"Import {project} (a file the scan does not read)");
            }
        }

        var src = RepositoryLayout.PathOf("src");
        foreach (var include in Items(document, "Compile")
            .Select(element => (string?)element.Attribute("Include"))
            .OfType<string>()
            .SelectMany(include => include.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            var anchored = include.StartsWith("$(MSBuildThisFileDirectory)", StringComparison.OrdinalIgnoreCase);
            var expanded = ExpandThisFile(include, fileDirectory);
            if (isProject)
            {
                expanded = expanded.Replace(
                    "$(MSBuildProjectDirectory)", fileDirectory.TrimEnd('/', '\\') + "/", StringComparison.OrdinalIgnoreCase);
            }

            if (NeedsEvaluation(expanded))
            {
                violations.Add($"Compile {include} (cannot be resolved)");
                continue;
            }

            if (!isProject && !anchored && !Path.IsPathRooted(expanded))
            {
                violations.Add($"Compile {include} (relative in an imported file)");
                continue;
            }

            // The fixed part of the path, before any wildcard segment.
            var segments = expanded.Split('/');
            var fixedPart = string.Join('/', segments.TakeWhile(segment => segment.IndexOfAny(['*', '?']) < 0));
            var resolved = Path.GetFullPath(Path.Combine(fileDirectory, fixedPart.Length == 0 ? "." : fixedPart));
            if (!IsUnder(resolved + Path.DirectorySeparatorChar, src))
            {
                violations.Add($"Compile {include} (outside src/)");
            }
        }

        return violations;
    }

    private static bool NeedsEvaluation(string value) =>
        value.Contains("$(", StringComparison.Ordinal) || value.Contains("@(", StringComparison.Ordinal)
        || value.Contains("%(", StringComparison.Ordinal);

    private static string ExpandThisFile(string value, string fileDirectory) =>
        value.Replace("$(MSBuildThisFileDirectory)", fileDirectory.TrimEnd('/', '\\') + "/", StringComparison.OrdinalIgnoreCase)
            .Replace('\\', '/');

    /// <summary>Lock file entries of type Direct whose package is an SDK, in any target.</summary>
    private static List<string> DirectSdkEntriesIn(string lockFileJson)
    {
        using var lockFile = JsonDocument.Parse(lockFileJson);
        return LockFileEntries(lockFile)
            .Where(entry => IsSdkName(entry.Name)
                && entry.Value.TryGetProperty("type", out var type)
                && string.Equals(type.GetString(), "Direct", StringComparison.OrdinalIgnoreCase))
            .Select(entry => entry.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool Matches(Type type, string[] prefixes) =>
        prefixes.Any(prefix => (type.Assembly.GetName().Name ?? string.Empty).StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<Type> AttributeTypes(CustomAttributeData attribute)
    {
        yield return attribute.AttributeType;
        foreach (var argument in attribute.ConstructorArguments.Concat(attribute.NamedArguments.Select(named => named.TypedValue)))
        {
            yield return argument.ArgumentType;
            if (argument.Value is Type typeArgument)
            {
                yield return typeArgument;
            }
        }
    }

    /// <summary>
    /// Every type named in <paramref name="type"/>'s signatures (base type, interfaces, fields,
    /// properties, events, method and constructor parameters and returns, generic arguments and
    /// constraints, and the attributes on all of these, of every accessibility) whose assembly
    /// name starts with one of <paramref name="prefixes"/>.
    /// </summary>
    private static IEnumerable<string> SdkTypesIn(Type type, string[] prefixes)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var named = new List<Type>();
        var attributes = new List<CustomAttributeData>(type.GetCustomAttributesData());

        if (type.BaseType is not null)
        {
            named.Add(type.BaseType);
        }

        named.AddRange(type.GetInterfaces());
        if (type.IsGenericTypeDefinition)
        {
            AddGenericParameters(type.GetGenericArguments());
        }

        foreach (var field in type.GetFields(all))
        {
            named.Add(field.FieldType);
            attributes.AddRange(field.GetCustomAttributesData());
        }

        foreach (var property in type.GetProperties(all))
        {
            named.Add(property.PropertyType);
            attributes.AddRange(property.GetCustomAttributesData());
        }

        foreach (var @event in type.GetEvents(all))
        {
            if (@event.EventHandlerType is { } handler)
            {
                named.Add(handler);
            }

            attributes.AddRange(@event.GetCustomAttributesData());
        }

        foreach (var method in type.GetMethods(all))
        {
            named.Add(method.ReturnType);
            attributes.AddRange(method.GetCustomAttributesData());
            attributes.AddRange(method.ReturnParameter.GetCustomAttributesData());
            if (method.IsGenericMethodDefinition)
            {
                AddGenericParameters(method.GetGenericArguments());
            }

            AddParameters(method.GetParameters());
        }

        foreach (var constructor in type.GetConstructors(all))
        {
            attributes.AddRange(constructor.GetCustomAttributesData());
            AddParameters(constructor.GetParameters());
        }

        named.AddRange(attributes.SelectMany(AttributeTypes));

        return named
            .SelectMany(Flatten)
            .Where(found => Matches(found, prefixes))
            .Select(found => found.FullName ?? found.Name)
            .Distinct(StringComparer.Ordinal);

        void AddParameters(ParameterInfo[] parameters)
        {
            foreach (var parameter in parameters)
            {
                named.Add(parameter.ParameterType);
                attributes.AddRange(parameter.GetCustomAttributesData());
            }
        }

        void AddGenericParameters(Type[] parameters)
        {
            foreach (var parameter in parameters)
            {
                named.AddRange(parameter.GetGenericParameterConstraints());
                attributes.AddRange(parameter.GetCustomAttributesData());
            }
        }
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

    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(opCode => opCode.Value);

    /// <summary>
    /// Every SDK type or member that <paramref name="type"/>'s method and constructor bodies use:
    /// the types, fields and methods their IL tokens resolve to, their local variable types and
    /// their catch types. A token that cannot be resolved is reported too, so the scan fails
    /// closed.
    /// </summary>
    private static IEnumerable<string> SdkUsesInBodies(Type type, string[] prefixes)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var methods = type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all));
        var found = new List<string>();

        foreach (var method in methods)
        {
            var body = method.GetMethodBody();
            if (body is null)
            {
                continue;
            }

            var typeArguments = type.IsGenericType ? type.GetGenericArguments() : null;
            var methodArguments = method.IsGenericMethod ? method.GetGenericArguments() : null;
            var used = new List<Type>();

            used.AddRange(body.LocalVariables.Select(local => local.LocalType));
            used.AddRange(body.ExceptionHandlingClauses
                .Where(clause => clause.Flags == ExceptionHandlingClauseOptions.Clause)
                .Select(clause => clause.CatchType)
                .OfType<Type>());

            var il = body.GetILAsByteArray() ?? [];
            var position = 0;
            while (position < il.Length)
            {
                short value;
                if (il[position] == 0xFE && position + 1 < il.Length)
                {
                    value = unchecked((short)(0xFE00 | il[position + 1]));
                    position += 2;
                }
                else
                {
                    value = il[position];
                    position += 1;
                }

                if (!OpCodesByValue.TryGetValue(value, out var opCode))
                {
                    found.Add($"{method.Name}: unknown opcode 0x{value:X4}");
                    break;
                }

                switch (opCode.OperandType)
                {
                    case OperandType.InlineField:
                    case OperandType.InlineMethod:
                    case OperandType.InlineTok:
                    case OperandType.InlineType:
                        var token = BitConverter.ToInt32(il, position);
                        try
                        {
                            used.AddRange(TypesOf(method.Module.ResolveMember(token, typeArguments, methodArguments)));
                        }
                        catch (Exception exception) when (exception is ArgumentException or TypeLoadException
                            or FileNotFoundException or FileLoadException or BadImageFormatException or MissingMemberException)
                        {
                            found.Add($"{method.Name}: unresolvable token 0x{token:X8} ({exception.GetType().Name})");
                        }

                        position += 4;
                        break;
                    case OperandType.InlineSwitch:
                        position += 4 + (4 * BitConverter.ToInt32(il, position));
                        break;
                    default:
                        position += OperandSize(opCode.OperandType);
                        break;
                }
            }

            found.AddRange(used
                .SelectMany(Flatten)
                .Where(usedType => Matches(usedType, prefixes))
                .Select(usedType => $"{method.Name}: {usedType.FullName ?? usedType.Name}"));
        }

        return found.Distinct(StringComparer.Ordinal);
    }

    private static IEnumerable<Type> TypesOf(MemberInfo? member)
    {
        switch (member)
        {
            case Type type:
                yield return type;
                break;
            case FieldInfo field:
                if (field.DeclaringType is { } fieldOwner)
                {
                    yield return fieldOwner;
                }

                yield return field.FieldType;
                break;
            case MethodBase method:
                if (method.DeclaringType is { } methodOwner)
                {
                    yield return methodOwner;
                }

                if (method is MethodInfo info)
                {
                    yield return info.ReturnType;
                    if (info.IsGenericMethod)
                    {
                        foreach (var argument in info.GetGenericArguments())
                        {
                            yield return argument;
                        }
                    }
                }

                foreach (var parameter in method.GetParameters())
                {
                    yield return parameter.ParameterType;
                }

                break;
        }
    }

    private static int OperandSize(OperandType operandType) => operandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        _ => 4,
    };

    /// <summary>An SDK namespace, allowing whitespace around the dot as C# does.</summary>
    [GeneratedRegex(@"\bGitHub\s*\.\s*Copilot\b|\bSquad\s*\.\s*Agents\b|\bMicrosoft\s*\.\s*Agents\b|\bMicrosoft\s*\.\s*Extensions\s*\.\s*AI", RegexOptions.CultureInvariant)]
    private static partial Regex SdkNamespaceReference();

    [GeneratedRegex(@"^\s*namespace\s+(?<name>[\w.]+)", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex NamespaceDeclaration();

    [GeneratedRegex(@"\bglobal\s+using\b[^;]*?(\bGitHub\s*\.\s*Copilot\b|\bSquad\s*\.\s*Agents\b)", RegexOptions.CultureInvariant)]
    private static partial Regex GlobalSdkUsing();

#pragma warning disable CS0649, CA1812, CA1018, IDE0051, IDE0059, IDE0060 // Reflection subjects only.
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

        public abstract AgentResolution Agent { get; }

        public abstract Task SendAsync(string input, CancellationToken ct);

        public abstract Task StopAsync(CancellationToken ct);

        public abstract ValueTask DisposeAsync();
    }

    private sealed class ExposesInParameter
    {
        public static void Take(ApprovalRequest[] requests) => GC.KeepAlive(requests);
    }

    private sealed class ConstrainedType<T>
        where T : ISessionRuntime
    {
        public static string Name => typeof(T).Name;
    }

    private sealed class ConstrainedMethod
    {
        public static string Name<T>()
            where T : IRuntimeSession => typeof(T).Name;
    }

    [AttributeUsage(AttributeTargets.All)]
    private sealed class FakeSdkAttribute : Attribute;

    [FakeSdk]
    private sealed class AttributedType
    {
        public static string Echo(string value) => value;
    }

    private sealed class AttributedMember
    {
        [FakeSdk]
        public static string Echo(string value) => value;
    }

    private sealed class ExposesNothing
    {
        public static string Echo(string value) => value;
    }

    private sealed class UsesInBodyCall
    {
        public static string Mint() => ApprovalId.New().ToString();
    }

    private sealed class UsesInBodyNew
    {
        public static string Fail() => new RuntimeStartException("x").Message;
    }

    private sealed class UsesInBodyStaticProperty
    {
        public static bool Allowed() => ApprovalDecision.AllowOnce.IsAllowOnce;
    }

    private sealed class UsesInBodyTypeOf
    {
        public static string Name() => typeof(ISessionRuntime).Name;
    }

    private sealed class UsesInBodyLocal
    {
        public static bool Check()
        {
            var id = default(ApprovalId);
            return id.IsValid;
        }
    }
#pragma warning restore CS0649, CA1812, CA1018, IDE0051, IDE0059, IDE0060
}
