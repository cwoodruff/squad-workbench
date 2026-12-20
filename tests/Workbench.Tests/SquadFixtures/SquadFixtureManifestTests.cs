using System.Text.RegularExpressions;

namespace Workbench.Tests.SquadFixtures;

/// <summary>
/// The fixture set itself (WB-060): <c>fixtures.json</c> and the folder agree, every fixture is
/// from a Squad version the suite covers, and a refreshed fixture cannot bring in a local path,
/// an email address or a token (WB-014's rule, checked again on every refresh).
/// </summary>
public sealed partial class SquadFixtureManifestTests
{
    /// <summary>A file added to the folder without a manifest entry, or the other way round, fails here.</summary>
    [Fact]
    public void TheManifestListsExactlyTheFilesInTheFixtureFolder()
    {
        var onDisk = SquadFixtureSet.FilesOnDisk().Order(StringComparer.Ordinal);
        var listed = SquadFixtureSet.Manifest.Select(entry => entry.Path).Order(StringComparer.Ordinal);

        Assert.Equal(listed, onDisk);
        Assert.Equal(SquadFixtureSet.Manifest.Count, SquadFixtureSet.Manifest.Select(entry => entry.Path).Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// "Record the Squad version range the suite covers": every fixture names a plain release
    /// version inside <see cref="SquadFixtureSet.MinimumSquadVersion"/> to
    /// <see cref="SquadFixtureSet.MaximumSquadVersion"/>, and REFRESHING.md states the same range.
    /// </summary>
    [Fact]
    public void EveryFixtureIsFromACoveredSquadVersion()
    {
        Assert.All(
            SquadFixtureSet.Manifest.Select(entry => (Path: entry.Path, SquadVersion: entry.SquadVersion)).Append((Path: "fixtures.json", SquadVersion: SquadFixtureSet.ManifestSquadVersion)),
            item =>
            {
                var version = SquadFixtureSet.ParseVersion(item.SquadVersion);
                Assert.True(version is not null, $"{item.Path}: '{item.SquadVersion}' is not a release version.");
                Assert.True(SquadFixtureSet.IsCovered(version), $"{item.Path}: Squad {version} is outside the covered range.");
            });

        var guide = SquadFixtureSet.Text("REFRESHING.md");
        Assert.Contains($"| Oldest version the fixtures were captured from | {SquadFixtureSet.MinimumSquadVersion} |", guide, StringComparison.Ordinal);
        Assert.Contains($"| Newest version checked with this guide | {SquadFixtureSet.MaximumSquadVersion} |", guide, StringComparison.Ordinal);
    }

    /// <summary>The range check itself: versions just outside the range and prereleases are not covered.</summary>
    [Theory]
    [InlineData("2.0.0", true)]
    [InlineData("1.9.9", false)]
    [InlineData("2.0.1", false)]
    [InlineData("2.1.0", false)]
    [InlineData("2.0.0-preview.4", false)]
    [InlineData("2.0", false)]
    [InlineData("v2.0.0", false)]
    [InlineData("", false)]
    public void TheCoveredRangeIsExact(string text, bool covered)
    {
        var version = SquadFixtureSet.ParseVersion(text);

        Assert.Equal(covered, version is not null && SquadFixtureSet.IsCovered(version));
    }

    /// <summary>Every health report in the manifest records the exit code Squad gave it.</summary>
    [Fact]
    public void EveryHealthReportRecordsItsExitCode()
    {
        var reports = SquadFixtureSet.Manifest.Where(entry => entry.Path.StartsWith("health/", StringComparison.Ordinal) || entry.Path == "linked/health-before-cast.json").ToList();

        Assert.Equal(11, reports.Count);
        Assert.All(reports, entry => Assert.True(entry.ExitCode is 0 or 1, $"{entry.Path} has no exit code 0 or 1."));
        Assert.All(SquadFixtureSet.Manifest.Except(reports), entry => Assert.Null(entry.ExitCode));
    }

    /// <summary>
    /// WB-014's rule, for every refresh: no home-directory or system temp path, no email address and
    /// no token-shaped string in any fixture. Placeholders read <c>/workspace/&lt;variant&gt;</c>.
    /// </summary>
    [Fact]
    public void NoFixtureHoldsALocalPathAnEmailOrAToken()
    {
        Assert.All(SquadFixtureSet.Manifest, entry =>
        {
            var text = SquadFixtureSet.Text(entry.Path);
            var match = PrivateData().Match(text);
            Assert.False(match.Success, $"{entry.Path} holds '{match.Value}'.");
        });
    }

    /// <summary>The privacy pattern catches each form it is meant to catch.</summary>
    [Theory]
    [InlineData("/Users/someone/project")]
    [InlineData("/home/someone/project")]
    [InlineData("/private/var/folders/xy/T/run")]
    [InlineData("/var/folders/xy/T/run")]
    [InlineData("/tmp/squad-workbench-disposable/copilot.0123456789abcdef")]
    [InlineData(@"C:\Users\someone\project")]
    [InlineData("C:/Users/someone/project")]
    [InlineData("someone@example.com")]
    [InlineData("ghp_0123456789abcdefghijABCDEFGHIJ012345")]
    [InlineData("github_pat_11ABCDEFG0123456789_abcdefghijklmnop")]
    [InlineData("sk-ant-api03-abcdefghijklmnop")]
    public void ThePrivacyPatternCatchesEachForm(string text)
    {
        Assert.Matches(PrivateData(), $"before {text} after");
    }

    [GeneratedRegex(
        @"/Users/|/home/|/private/var/|/var/folders/|/tmp/|[A-Za-z]:[\\/]Users[\\/]|[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}|\bgh[pousr]_[A-Za-z0-9]{20,}|\bgithub_pat_[A-Za-z0-9_]{20,}|\bsk-ant-[A-Za-z0-9-]{10,}",
        RegexOptions.CultureInvariant)]
    private static partial Regex PrivateData();
}
