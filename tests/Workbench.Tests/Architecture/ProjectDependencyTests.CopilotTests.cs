using System.Xml.Linq;

namespace Workbench.Tests.Architecture;

/// <summary>
/// WB-024: the runtime SDK types may be named in exactly two places, the adapter folder in Core
/// and the adapter's own test assembly, tests/Workbench.Copilot.Tests. Everything else in tests/
/// (this assembly, the fake agent, the journal writer, the recorder) stays away from them.
/// </summary>
public sealed partial class ProjectDependencyTests
{
    private const string CopilotTestsProjectName = "Workbench.Copilot.Tests";

    private const string RecorderProjectName = "Workbench.Recorder";

    /// <summary>The only test directories allowed to name SDK namespaces. Anything else is a violation.</summary>
    private static readonly string[] SdkTestAllowList = [CopilotTestsProjectName];

    private static string CopilotTestsDirectory => RepositoryLayout.PathOf("tests", CopilotTestsProjectName);

    /// <summary>The files in <paramref name="files"/> that name an SDK namespace and are not in an allow-listed test directory.</summary>
    private static List<string> SdkNamingOutsideAllowList(IEnumerable<(string Path, string Text)> files, string testsRoot) =>
        files
            .Where(file => SdkNamespaceReference().IsMatch(file.Text))
            .Where(file => !SdkTestAllowList.Any(allowed => IsUnder(file.Path, Path.Combine(testsRoot, allowed))))
            .Select(file => file.Path)
            .ToList();

    [Fact]
    public void OnlyTheAdapterTestAssemblyAmongTheTestsNamesSdkNamespaces()
    {
        var testsRoot = RepositoryLayout.PathOf("tests");
        var files = Directory.EnumerateFiles(testsRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            // This file and the guard's own sources spell SDK names as data to check the scan itself.
            .Where(path => !IsUnder(path, Path.Combine(testsRoot, "Workbench.Tests", "Architecture")))
            .Select(path => (Path: path, Text: File.ReadAllText(path)))
            .ToList();

        Assert.NotEmpty(files);
        Assert.Contains(files, file => IsUnder(file.Path, CopilotTestsDirectory));

        var violations = SdkNamingOutsideAllowList(files, testsRoot)
            .Select(path => Path.GetRelativePath(RepositoryLayout.Root, path))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Only tests/Workbench.Copilot.Tests may name the runtime SDK namespaces among the tests: " + string.Join(", ", violations));
    }

    [Fact]
    public void AllowListPositiveControlAllowsTheAdapterTestsAndRefusesElsewhere()
    {
        var testsRoot = RepositoryLayout.PathOf("tests");
        const string source = "using GitHub.Copilot;";

        var allowed = SdkNamingOutsideAllowList([(Path.Combine(testsRoot, CopilotTestsProjectName, "X.cs"), source)], testsRoot);
        var elsewhere = SdkNamingOutsideAllowList(
            [
                (Path.Combine(testsRoot, "Workbench.Tests", "X.cs"), source),
                (Path.Combine(testsRoot, "Workbench.Recorder", "X.cs"), source),
                (Path.Combine(testsRoot, CopilotTestsProjectName + "Lookalike", "X.cs"), source),
            ],
            testsRoot);

        Assert.Empty(allowed);
        Assert.Equal(3, elsewhere.Count);
    }

    [Theory]
    [InlineData("using Microsoft.Agents.AI;")]
    [InlineData("using Microsoft.Extensions.AI;")]
    public void TheAllowListAlsoCoversTheAgentFrameworkNamespaces(string source)
    {
        var testsRoot = RepositoryLayout.PathOf("tests");

        Assert.Single(SdkNamingOutsideAllowList([(Path.Combine(testsRoot, "Workbench.Tests", "X.cs"), source)], testsRoot));
    }

    [Fact]
    public void CopilotTestsProjectReferencesOnlyCoreAndTheTestHelpersAndNoSdkPackage()
    {
        var project = XDocument.Load(Path.Combine(CopilotTestsDirectory, CopilotTestsProjectName + ".csproj"));

        string[] referenceItems = ["ProjectReference", "PackageReference", "GlobalPackageReference", "Reference", "FrameworkReference"];
        var references = project.Descendants()
            .Where(element => referenceItems.Contains(element.Name.LocalName, StringComparer.Ordinal))
            .Select(element => $"{element.Name.LocalName} {((string?)element.Attribute("Include"))?.Replace('\\', '/')}")
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(
            [
                "PackageReference xunit.v3",
                "ProjectReference ../../src/Workbench.Core/Workbench.Core.csproj",
                "ProjectReference ../Workbench.FakeAgent/Workbench.FakeAgent.csproj",
                "ProjectReference ../Workbench.Recorder/Workbench.Recorder.csproj",
            ],
            references);
    }

    [Fact]
    public void RecorderProjectReferencesNothing()
    {
        var project = XDocument.Load(Path.Combine(RepositoryLayout.PathOf("tests", RecorderProjectName), RecorderProjectName + ".csproj"));

        string[] referenceItems = ["ProjectReference", "PackageReference", "GlobalPackageReference", "Reference", "FrameworkReference"];
        var references = project.Descendants()
            .Where(element => referenceItems.Contains(element.Name.LocalName, StringComparer.Ordinal))
            .Select(element => $"{element.Name.LocalName} {(string?)element.Attribute("Include")}")
            .ToList();

        Assert.True(references.Count == 0, $"{RecorderProjectName}.csproj must reference nothing: {string.Join(", ", references)}");
    }
}
