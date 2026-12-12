using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Workbench.Tests.Architecture;

/// <summary>
/// Enforces NFR-07: every third-party dependency is pinned to an exact version through
/// central package management.
/// </summary>
public sealed partial class PackageVersionTests
{
    [Fact]
    public void CentralPackageVersionsAreExact()
    {
        var packages = XDocument.Load(RepositoryLayout.PathOf("Directory.Packages.props"));

        var versions = packages.Descendants("PackageVersion")
            .Select(element => (
                Id: (string?)element.Attribute("Include") ?? string.Empty,
                Version: (string?)element.Attribute("Version") ?? string.Empty))
            .ToList();

        Assert.NotEmpty(versions);
        var inexact = versions.Where(package => !ExactVersion().IsMatch(package.Version)).ToList();

        Assert.True(
            inexact.Count == 0,
            "Package versions must use the exact [x.y.z] form: "
            + string.Join(", ", inexact.Select(package => $"{package.Id} '{package.Version}'")));
    }

    [Fact]
    public void ProjectsDoNotSetPackageVersionsLocally()
    {
        var projectFiles = Directory.EnumerateFiles(RepositoryLayout.PathOf("src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(RepositoryLayout.PathOf("tests"), "*.csproj", SearchOption.AllDirectories));

        var violations = projectFiles
            .SelectMany(path => XDocument.Load(path).Descendants("PackageReference")
                .Where(element => element.Attribute("Version") is not null || element.Attribute("VersionOverride") is not null)
                .Select(element => $"{Path.GetFileName(path)}: {(string?)element.Attribute("Include")}"))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Package versions belong in Directory.Packages.props only: " + string.Join(", ", violations));
    }

    [GeneratedRegex(@"^\[\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?\]$", RegexOptions.CultureInvariant)]
    private static partial Regex ExactVersion();
}
