using System.Text.Json;
using System.Xml.Linq;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Architecture;

/// <summary>
/// WB-013 test support stays out of the product and away from the runtime SDKs (NFR-02, NFR-08).
/// The fake runtime lives in this test assembly (spec 2.8: "Core tests with the fake runtime"),
/// which <see cref="BuiltAssemblyReferencesNoSdkAssembly"/> already covers. The fake agent is its
/// own executable, so it gets its own rules, written as allow-lists so that anything new fails:
/// its project references no project and no package, its lock file has no dependency, and its
/// built assembly references only the base class library.
/// </summary>
public sealed partial class ProjectDependencyTests
{
    private const string FakeAgentProjectName = "Workbench.FakeAgent";

    private const string JournalWriterProjectName = "Workbench.JournalWriter";

    private static string FakeAgentDirectory => RepositoryLayout.PathOf("tests", FakeAgentProjectName);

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

    [Fact]
    public void FakeAgentProjectReferencesNoProjectAndNoPackage()
    {
        var project = XDocument.Load(Path.Combine(FakeAgentDirectory, FakeAgentProjectName + ".csproj"));

        string[] referenceItems = ["ProjectReference", "PackageReference", "GlobalPackageReference", "Reference", "FrameworkReference"];
        var references = project.Descendants()
            .Where(element => referenceItems.Contains(element.Name.LocalName, StringComparer.Ordinal))
            .Select(element => $"{element.Name.LocalName} {(string?)element.Attribute("Include")}")
            .ToList();

        Assert.True(references.Count == 0, $"{FakeAgentProjectName}.csproj must reference nothing: {string.Join(", ", references)}");
    }

    [Fact]
    public void FakeAgentLockFileHasNoDependency()
    {
        using var lockFile = JsonDocument.Parse(File.ReadAllText(Path.Combine(FakeAgentDirectory, "packages.lock.json")));

        var targets = lockFile.RootElement.GetProperty("dependencies").EnumerateObject().ToList();
        var entries = LockFileEntries(lockFile).Select(entry => entry.Name).ToList();

        Assert.NotEmpty(targets);
        Assert.True(entries.Count == 0, $"{FakeAgentProjectName} must depend on nothing: {string.Join(", ", entries)}");
    }

    [Fact]
    public void BuiltFakeAgentReferencesOnlyTheBaseClassLibrary()
    {
        var path = Path.Combine(Path.GetDirectoryName(BuiltAssemblyPath(TestsAssemblyName))!, FakeAgentProjectName + ".dll");

        Assert.True(File.Exists(path), $"{path} is missing: build Workbench.sln for this configuration first.");
        AssertBuiltAfterSources(path, FakeAgentDirectory);

        var references = AssemblyReferenceNames(path);

        Assert.Contains("System.Runtime", references);
        var outside = references
            .Where(name => !name.StartsWith("System.", StringComparison.Ordinal) && name is not ("System" or "netstandard" or "mscorlib"))
            .ToList();
        Assert.True(outside.Count == 0, $"{FakeAgentProjectName}.dll references more than the base class library: {string.Join(", ", outside)}");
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
            .Concat(Directory.EnumerateFiles(JournalWriterDirectory, "*.cs", SearchOption.AllDirectories))
            .Where(path => !IsBuildOutput(path))
            .ToList();

        // The scan reads the fake runtime and the fake agent, so it cannot pass by reading nothing.
        Assert.Contains(Path.Combine(FakeSupportDirectory, nameof(FakeSessionRuntime) + ".cs"), sources);
        Assert.Contains(Path.Combine(FakeAgentDirectory, "Program.cs"), sources);
        Assert.Contains(Path.Combine(JournalWriterDirectory, "Program.cs"), sources);

        var violations = sources
            .Where(path => SdkNamespaceReference().IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(RepositoryLayout.Root, path))
            .ToList();

        Assert.True(violations.Count == 0, "Fake runtime sources name a runtime SDK namespace: " + string.Join(", ", violations));
    }
}
