using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;

namespace Workbench.Tests.Architecture;

/// <summary>
/// Enforces spec 2.8 and NFR-01: Workbench.Core references no Avalonia or UI package and
/// nothing in the other three projects. Checked three ways so that a forbidden reference is
/// caught whether it is direct, transitive, or only visible in the compiled assembly.
/// </summary>
public sealed class CoreDependencyTests
{
    private const string CoreProjectName = "Workbench.Core";

    private static readonly string[] ForbiddenProjects =
    [
        "Workbench.App",
        "Workbench.Cli",
        "Workbench.Tests",
    ];

    private static readonly string[] ForbiddenPackagePrefixes =
    [
        "Avalonia",
    ];

    [Fact]
    public void CoreProjectFileHasNoForbiddenReferences()
    {
        var project = XDocument.Load(RepositoryLayout.PathOf("src", CoreProjectName, $"{CoreProjectName}.csproj"));

        var projectReferences = project.Descendants("ProjectReference")
            .Select(element => Path.GetFileNameWithoutExtension(
                ((string?)element.Attribute("Include") ?? string.Empty).Replace('\\', '/')));
        var packageReferences = project.Descendants("PackageReference")
            .Select(element => (string?)element.Attribute("Include") ?? string.Empty);

        var violations = projectReferences.Concat(packageReferences)
            .Where(IsForbidden)
            .ToList();

        Assert.True(
            violations.Count == 0,
            $"{CoreProjectName}.csproj references forbidden projects or packages: {string.Join(", ", violations)}");
    }

    [Fact]
    public void CoreLockFileHasNoForbiddenDirectOrTransitiveDependencies()
    {
        var lockFilePath = RepositoryLayout.PathOf("src", CoreProjectName, "packages.lock.json");
        Assert.True(File.Exists(lockFilePath), $"Missing lock file: {lockFilePath}");

        using var lockFile = JsonDocument.Parse(File.ReadAllText(lockFilePath));
        var dependencies = lockFile.RootElement.GetProperty("dependencies")
            .EnumerateObject()
            .SelectMany(framework => framework.Value.EnumerateObject())
            .Select(dependency => dependency.Name);

        var violations = dependencies.Where(IsForbidden).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        Assert.True(
            violations.Count == 0,
            $"{CoreProjectName} depends, directly or transitively, on: {string.Join(", ", violations)}");
    }

    [Fact]
    public void CoreAssemblyReferencesNoForbiddenAssemblies()
    {
        var core = Assembly.Load(CoreProjectName);

        var violations = core.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(IsForbidden)
            .ToList();

        Assert.True(
            violations.Count == 0,
            $"{CoreProjectName}.dll references forbidden assemblies: {string.Join(", ", violations)}");
    }

    private static bool IsForbidden(string name) =>
        ForbiddenProjects.Any(project => string.Equals(name, project, StringComparison.OrdinalIgnoreCase))
        || ForbiddenPackagePrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
}
