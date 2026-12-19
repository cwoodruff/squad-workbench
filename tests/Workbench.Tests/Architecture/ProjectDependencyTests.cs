using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;

namespace Workbench.Tests.Architecture;

/// <summary>
/// Enforces the spec 2.8 solution layout and NFR-01: Workbench.Core references nothing in the
/// other projects and no UI package, and Workbench.Cli references no Avalonia package.
/// Each rule is checked in the project file and in the lock file, so a forbidden reference is
/// caught whether it is direct or transitive. Core is also checked in its compiled assembly.
/// </summary>
public sealed partial class ProjectDependencyTests
{
    private const string CoreProjectName = "Workbench.Core";

    /// <summary>The project names and package prefixes each project must not depend on.</summary>
    private static readonly Dictionary<string, BoundaryRule> Rules = new(StringComparer.Ordinal)
    {
        [CoreProjectName] = new(
            Directory: "src",
            ForbiddenProjects: ["Workbench.App", "Workbench.Cli", "Workbench.Tests"],
            ForbiddenPackagePrefixes: ["Avalonia"]),
        ["Workbench.Cli"] = new(
            Directory: "src",
            ForbiddenProjects: ["Workbench.App", "Workbench.Tests"],
            ForbiddenPackagePrefixes: ["Avalonia"]),

        // WB-013 test support. ProjectDependencyTests.TestSupport.cs also holds it to allow-lists.
        ["Workbench.FakeAgent"] = new(
            Directory: "tests",
            ForbiddenProjects: ["Workbench.Core", "Workbench.App", "Workbench.Cli", "Workbench.Tests"],
            ForbiddenPackagePrefixes: ["Avalonia", "GitHub.Copilot", "Squad.Agents"]),

        // WB-049 test support, the fake squad command. ProjectDependencyTests.TestSupport.cs also holds it to allow-lists.
        ["Workbench.FakeSquad"] = new(
            Directory: "tests",
            ForbiddenProjects: ["Workbench.Core", "Workbench.App", "Workbench.Cli", "Workbench.Tests"],
            ForbiddenPackagePrefixes: ["Avalonia", "GitHub.Copilot", "Squad.Agents"]),

        // WB-022 test support. ProjectDependencyTests.TestSupport.cs also holds it to an allow-list.
        // It references Core, and Core takes GitHub.Copilot.SDK and Squad.Agents.AI under ADR-0004,
        // so those packages reach it transitively by design and are not forbidden here. The source
        // scan (TestSupportSourcesNameNoSdkNamespace) keeps SDK namespaces out of its own code.
        ["Workbench.JournalWriter"] = new(
            Directory: "tests",
            ForbiddenProjects: ["Workbench.App", "Workbench.Cli", "Workbench.Tests"],
            ForbiddenPackagePrefixes: ["Avalonia"]),
    };

    public static TheoryData<string> RuledProjects => [.. Rules.Keys];

    [Theory]
    [MemberData(nameof(RuledProjects))]
    public void ProjectFileHasNoForbiddenReferences(string projectName)
    {
        var rule = Rules[projectName];
        var project = XDocument.Load(ProjectFilePath(rule.Directory, projectName));

        var projectReferences = project.Descendants("ProjectReference")
            .Select(element => Path.GetFileNameWithoutExtension(
                ((string?)element.Attribute("Include") ?? string.Empty).Replace('\\', '/')));
        var packageReferences = project.Descendants("PackageReference")
            .Select(element => (string?)element.Attribute("Include") ?? string.Empty);

        var violations = projectReferences.Concat(packageReferences)
            .Where(rule.IsForbidden)
            .ToList();

        Assert.True(
            violations.Count == 0,
            $"{projectName}.csproj references forbidden projects or packages: {string.Join(", ", violations)}");
    }

    [Theory]
    [MemberData(nameof(RuledProjects))]
    public void LockFileHasNoForbiddenDirectOrTransitiveDependencies(string projectName)
    {
        var rule = Rules[projectName];
        using var lockFile = LoadLockFile(rule.Directory, projectName);

        var violations = LockFileEntries(lockFile)
            .Select(entry => entry.Name)
            .Where(rule.IsForbidden)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.True(
            violations.Count == 0,
            $"{projectName} depends, directly or transitively, on: {string.Join(", ", violations)}");
    }

    /// <summary>
    /// A project that references Core receives every package Core takes, transitively. Its rule
    /// may therefore forbid only packages that Core's own rule forbids too, or its lock-file check
    /// fails as soon as Core takes a package it is allowed to take (ADR-0004: the SDK packages).
    /// </summary>
    [Fact]
    public void ProjectsThatReferenceCoreForbidNoPackageCoreMayTake()
    {
        var coreRule = Rules[CoreProjectName];
        var violations = Rules
            .Where(rule => rule.Key != CoreProjectName && ReferencesCore(ProjectFilePath(rule.Value.Directory, rule.Key)))
            .SelectMany(rule => rule.Value.ForbiddenPackagePrefixes
                .Where(prefix => !coreRule.ForbiddenPackagePrefixes.Contains(prefix, StringComparer.OrdinalIgnoreCase))
                .Select(prefix => $"{rule.Key} forbids {prefix}"))
            .ToList();

        Assert.True(
            violations.Count == 0,
            $"Projects that reference {CoreProjectName} forbid packages {CoreProjectName} may take: {string.Join(", ", violations)}");
    }

    [Fact]
    public void CoreAssemblyReferencesNoForbiddenAssemblies()
    {
        var rule = Rules[CoreProjectName];
        var core = Assembly.Load(CoreProjectName);

        var violations = core.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(rule.IsForbidden)
            .ToList();

        Assert.True(
            violations.Count == 0,
            $"{CoreProjectName}.dll references forbidden assemblies: {string.Join(", ", violations)}");
    }

    /// <summary>
    /// Every project that references Core must record Core in its lock file with exactly Core's
    /// own direct package dependencies. A stale entry here means the lock file was not
    /// regenerated after Core changed, and locked-mode restore fails in CI.
    /// </summary>
    [Fact]
    public void DependentLockFilesRecordCoreAsCoreDeclaresItself()
    {
        using var coreLockFile = LoadLockFile("src", CoreProjectName);
        var expected = LockFileEntries(coreLockFile)
            .Where(entry => entry.Value.TryGetProperty("type", out var type) && type.GetString() == "Direct")
            .ToDictionary(
                entry => entry.Name,
                entry => entry.Value.GetProperty("requested").GetString() ?? string.Empty,
                StringComparer.OrdinalIgnoreCase);

        var dependents = Directory.EnumerateFiles(RepositoryLayout.PathOf("src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(RepositoryLayout.PathOf("tests"), "*.csproj", SearchOption.AllDirectories))
            .Where(ReferencesCore)
            .ToList();

        Assert.NotEmpty(dependents);

        var violations = new List<string>();
        foreach (var projectFile in dependents)
        {
            var projectName = Path.GetFileNameWithoutExtension(projectFile);
            var lockFilePath = Path.Combine(Path.GetDirectoryName(projectFile)!, "packages.lock.json");
            if (!File.Exists(lockFilePath))
            {
                violations.Add($"{projectName}: missing lock file");
                continue;
            }

            using var lockFile = JsonDocument.Parse(File.ReadAllText(lockFilePath));
            var coreEntries = LockFileEntries(lockFile)
                .Where(entry => string.Equals(entry.Name, CoreProjectName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (coreEntries.Count == 0)
            {
                violations.Add($"{projectName}: no {CoreProjectName} entry");
                continue;
            }

            foreach (var entry in coreEntries)
            {
                var actual = entry.Value.TryGetProperty("dependencies", out var dependencies)
                    ? dependencies.EnumerateObject().ToDictionary(
                        dependency => dependency.Name,
                        dependency => dependency.Value.GetString() ?? string.Empty,
                        StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                var mismatches = actual.Keys.Union(expected.Keys, StringComparer.OrdinalIgnoreCase)
                    .Where(name => !actual.TryGetValue(name, out var range)
                        || !expected.TryGetValue(name, out var expectedRange)
                        || !string.Equals(range, expectedRange, StringComparison.Ordinal))
                    .Select(name => $"{name} {(actual.TryGetValue(name, out var range) ? range : "(absent)")}"
                        + $" expected {(expected.TryGetValue(name, out var expectedRange) ? expectedRange : "(absent)")}")
                    .ToList();

                if (mismatches.Count > 0)
                {
                    violations.Add($"{projectName}: {string.Join("; ", mismatches)}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Lock files record {CoreProjectName} differently from Core's own lock file "
            + $"(run dotnet restore --force-evaluate): {string.Join(" | ", violations)}");
    }

    private static string ProjectFilePath(string directory, string projectName) =>
        RepositoryLayout.PathOf(directory, projectName, $"{projectName}.csproj");

    private static JsonDocument LoadLockFile(string directory, string projectName)
    {
        var lockFilePath = RepositoryLayout.PathOf(directory, projectName, "packages.lock.json");
        Assert.True(File.Exists(lockFilePath), $"Missing lock file: {lockFilePath}");
        return JsonDocument.Parse(File.ReadAllText(lockFilePath));
    }

    private static IEnumerable<JsonProperty> LockFileEntries(JsonDocument lockFile) =>
        lockFile.RootElement.GetProperty("dependencies")
            .EnumerateObject()
            .SelectMany(framework => framework.Value.EnumerateObject());

    private static bool ReferencesCore(string projectFile) =>
        XDocument.Load(projectFile).Descendants("ProjectReference")
            .Any(element => string.Equals(
                Path.GetFileNameWithoutExtension(((string?)element.Attribute("Include") ?? string.Empty).Replace('\\', '/')),
                CoreProjectName,
                StringComparison.OrdinalIgnoreCase));

    private sealed record BoundaryRule(string Directory, string[] ForbiddenProjects, string[] ForbiddenPackagePrefixes)
    {
        public bool IsForbidden(string name) =>
            ForbiddenProjects.Any(project => string.Equals(name, project, StringComparison.OrdinalIgnoreCase))
            || ForbiddenPackagePrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }
}
