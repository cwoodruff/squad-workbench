using System.Text.Json;
using System.Xml.Linq;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Architecture;

/// <summary>
/// WB-013 test support stays out of the product and away from the runtime SDKs (NFR-02, NFR-08).
/// The fake runtime lives in this test assembly (spec 2.8: "Core tests with the fake runtime"),
/// which <see cref="BuiltAssemblyReferencesNoSdkAssembly"/> already covers. The fake agent is its
/// own executable, as is the WB-049 fake squad command, so each gets its own rules, written as allow-lists so that anything new fails:
/// its project references no project and no package, its lock file has no dependency, and its
/// built assembly references only the base class library.
/// </summary>
public sealed partial class ProjectDependencyTests
{
    private const string FakeAgentProjectName = "Workbench.FakeAgent";

    private const string JournalWriterProjectName = "Workbench.JournalWriter";

    private const string FakeSquadProjectName = "Workbench.FakeSquad";

    /// <summary>The standalone test executables, each with the assembly name its build produces.</summary>
    private static readonly Dictionary<string, string> StandaloneTestExecutables = new(StringComparer.Ordinal)
    {
        [FakeAgentProjectName] = FakeAgentProjectName,
        [FakeSquadProjectName] = "squad",
    };

    public static TheoryData<string> StandaloneTestExecutableProjects => [.. StandaloneTestExecutables.Keys];

    private static string FakeAgentDirectory => RepositoryLayout.PathOf("tests", FakeAgentProjectName);

    private static string FakeSquadDirectory => RepositoryLayout.PathOf("tests", FakeSquadProjectName);

    private static string JournalWriterDirectory => RepositoryLayout.PathOf("tests", JournalWriterProjectName);

    private static string FakeSupportDirectory => RepositoryLayout.PathOf("tests", "Workbench.Tests", "Fakes");

    /// <summary>
    /// The WB-022 journal writer runs the product's journal code in a child process, so it may
    /// reference Workbench.Core and nothing else: no other project and no package.
    /// </summary>
    [Fact]
    public void JournalWriterProjectReferencesOnlyCore()
    {
        var project = XDocument.Load(Path.Combine(JournalWriterDirectory, JournalWriterProjectName + ".csproj"));

        string[] referenceItems = ["ProjectReference", "PackageReference", "GlobalPackageReference", "Reference", "FrameworkReference"];
        var references = project.Descendants()
            .Where(element => referenceItems.Contains(element.Name.LocalName, StringComparer.Ordinal))
            .Select(element => $"{element.Name.LocalName} {((string?)element.Attribute("Include"))?.Replace('\\', '/')}")
            .ToList();

        Assert.Equal(["ProjectReference ../../src/Workbench.Core/Workbench.Core.csproj"], references);
    }

    [Theory]
    [MemberData(nameof(StandaloneTestExecutableProjects))]
    public void StandaloneTestExecutableReferencesNoProjectAndNoPackage(string projectName)
    {
        var project = XDocument.Load(Path.Combine(RepositoryLayout.PathOf("tests", projectName), projectName + ".csproj"));

        string[] referenceItems = ["ProjectReference", "PackageReference", "GlobalPackageReference", "Reference", "FrameworkReference"];
        var references = project.Descendants()
            .Where(element => referenceItems.Contains(element.Name.LocalName, StringComparer.Ordinal))
            .Select(element => $"{element.Name.LocalName} {(string?)element.Attribute("Include")}")
            .ToList();

        Assert.True(references.Count == 0, $"{projectName}.csproj must reference nothing: {string.Join(", ", references)}");
    }

    [Theory]
    [MemberData(nameof(StandaloneTestExecutableProjects))]
    public void StandaloneTestExecutableLockFileHasNoDependency(string projectName)
    {
        using var lockFile = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepositoryLayout.PathOf("tests", projectName), "packages.lock.json")));

        var targets = lockFile.RootElement.GetProperty("dependencies").EnumerateObject().ToList();
        var entries = LockFileEntries(lockFile).Select(entry => entry.Name).ToList();

        Assert.NotEmpty(targets);
        Assert.True(entries.Count == 0, $"{projectName} must depend on nothing: {string.Join(", ", entries)}");
    }

    [Theory]
    [MemberData(nameof(StandaloneTestExecutableProjects))]
    public void BuiltStandaloneTestExecutableReferencesOnlyTheBaseClassLibrary(string projectName)
    {
        var path = Path.Combine(Path.GetDirectoryName(BuiltAssemblyPath(TestsAssemblyName))!, StandaloneTestExecutables[projectName] + ".dll");

        Assert.True(File.Exists(path), $"{path} is missing: build Workbench.sln for this configuration first.");
        AssertBuiltAfterSources(path, RepositoryLayout.PathOf("tests", projectName));

        var references = AssemblyReferenceNames(path);

        Assert.Contains("System.Runtime", references);
        var outside = references
            .Where(name => !name.StartsWith("System.", StringComparison.Ordinal) && name is not ("System" or "netstandard" or "mscorlib"))
            .ToList();
        Assert.True(outside.Count == 0, $"{projectName} references more than the base class library: {string.Join(", ", outside)}");
    }

    /// <summary>
    /// The SDK source scan covers <c>src/</c>; this covers the WB-013 test support sources, which
    /// must not name an SDK namespace either.
    /// </summary>
    [Fact]
    public void TestSupportSourcesNameNoSdkNamespace()
    {
        var sources = Directory.EnumerateFiles(FakeSupportDirectory, "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(FakeAgentDirectory, "*.cs", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(FakeSquadDirectory, "*.cs", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(JournalWriterDirectory, "*.cs", SearchOption.AllDirectories))
            .Where(path => !IsBuildOutput(path))
            .ToList();

        // The scan reads the fake runtime and the fake agent, so it cannot pass by reading nothing.
        Assert.Contains(Path.Combine(FakeSupportDirectory, nameof(FakeSessionRuntime) + ".cs"), sources);
        Assert.Contains(Path.Combine(FakeAgentDirectory, "Program.cs"), sources);
        Assert.Contains(Path.Combine(FakeSquadDirectory, "Program.cs"), sources);
        Assert.Contains(Path.Combine(JournalWriterDirectory, "Program.cs"), sources);

        var violations = sources
            .Where(path => SdkNamespaceReference().IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(RepositoryLayout.Root, path))
            .ToList();

        Assert.True(violations.Count == 0, "Fake runtime sources name a runtime SDK namespace: " + string.Join(", ", violations));
    }
}
