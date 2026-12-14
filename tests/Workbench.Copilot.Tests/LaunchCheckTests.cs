using System.Text;
using Workbench.Core.Runtime;
using Workbench.Core.Runtime.Copilot;

namespace Workbench.Copilot.Tests;

public sealed class LaunchCheckTests
{
    private static string Refusal(RuntimeFolderFixture fixture, RuntimeLaunchCheck? check = null) =>
        Assert.Throws<RuntimeStartException>(() => (check ?? fixture.Check()).Verify()).Message;

    [Fact]
    public void AMatchingFolderPasses()
    {
        using var fixture = new RuntimeFolderFixture();

        var executable = fixture.Check().Verify();

        Assert.Equal(Path.Combine(fixture.Folder, RuntimeLaunchCheck.ExecutableName), executable);
    }

    [Fact]
    public void ASortedLinesFileWithReorderedDuplicatedOrCrlfLinesStillPasses()
    {
        using var fixture = new RuntimeFolderFixture();
        File.WriteAllBytes(Path.Combine(fixture.Folder, ".copilot-runtime-assets"), Encoding.UTF8.GetBytes("a\r\nb\r\na\r\n"));

        Assert.Equal(Path.Combine(fixture.Folder, RuntimeLaunchCheck.ExecutableName), fixture.Check().Verify());
    }

    [Fact]
    public void AMissingFileRefusesAndNamesIt()
    {
        using var fixture = new RuntimeFolderFixture();
        File.Delete(Path.Combine(fixture.Folder, "runtime.node"));

        Assert.Contains("missing file: runtime.node", Refusal(fixture));
    }

    [Fact]
    public void AnExtraFileRefusesAndNamesIt()
    {
        using var fixture = new RuntimeFolderFixture();
        File.WriteAllText(Path.Combine(fixture.Folder, "extra.bin"), "x");

        Assert.Contains("extra file: extra.bin", Refusal(fixture));
    }

    [Fact]
    public void AChangedFileRefusesAndNamesIt()
    {
        using var fixture = new RuntimeFolderFixture();
        File.WriteAllText(Path.Combine(fixture.Folder, "copilot-sdk", "index.js"), "changed");

        Assert.Contains("changed file: copilot-sdk/index.js", Refusal(fixture));
    }

    [Fact]
    public void AMissingFolderRefuses()
    {
        using var fixture = new RuntimeFolderFixture();
        Directory.Delete(fixture.Folder, true);

        Assert.Contains("the runtime folder is missing", Refusal(fixture));
    }

    [Fact]
    public void ARidWithoutAnEmbeddedManifestRefuses()
    {
        using var fixture = new RuntimeFolderFixture();

        Assert.Contains("no embedded Copilot runtime manifest for other-rid", Refusal(fixture, fixture.Check("other-rid", _ => null)));
    }

    [Fact]
    public void AnUnknownRidRefuses()
    {
        using var fixture = new RuntimeFolderFixture();

        Assert.Contains("no embedded Copilot runtime manifest", Refusal(fixture, fixture.Check(null)));
    }

    [Fact]
    public void AnUnknownAlgorithmRefuses()
    {
        using var fixture = new RuntimeFolderFixture();
        var hex = new string('a', 64);

        var check = fixture.Check(manifests: rid => RuntimeManifest.Parse(rid, $"md5 {hex} copilot-runtime"));

        Assert.Contains("md5", Refusal(fixture, check));
    }

    [Theory]
    [InlineData("shallow")]
    [InlineData("copilot-sdk/deep/er")]
    public void AnExtraEmptyDirectoryAtAnyDepthRefuses(string relative)
    {
        using var fixture = new RuntimeFolderFixture();
        Directory.CreateDirectory(Path.Combine(fixture.Folder, relative.Replace('/', Path.DirectorySeparatorChar)));

        Assert.Contains("extra directory", Refusal(fixture));
    }

    [Fact]
    public void ASymbolicLinkRefusesAndIsNotFollowed()
    {
        using var fixture = new RuntimeFolderFixture();
        var target = Path.Combine(fixture.Root, "outside");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "x"), "x");
        Directory.CreateSymbolicLink(Path.Combine(fixture.Folder, "link"), target);

        Assert.Contains("link in the runtime folder (not followed): link", Refusal(fixture));
    }

    [Fact]
    public void AFileSymbolicLinkReplacingARealFileRefuses()
    {
        using var fixture = new RuntimeFolderFixture();
        var real = Path.Combine(fixture.Folder, "runtime.node");
        var moved = Path.Combine(fixture.Root, "moved.node");
        File.Move(real, moved);
        File.CreateSymbolicLink(real, moved);

        Assert.Contains("link in the runtime folder (not followed): runtime.node", Refusal(fixture));
    }

    [Fact]
    public void ABackslashNameNextToItsLookalikeIsExtraOnUnix()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "On Windows a backslash is a directory separator.");
        using var fixture = new RuntimeFolderFixture();
        File.WriteAllText(Path.Combine(fixture.Folder, "copilot-sdk\\index.js"), "js");

        Assert.Contains("extra file: copilot-sdk\\index.js", Refusal(fixture));
    }

    [Fact]
    public void ACaseOnlyDifferenceIsRefusedOnLinux()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux has a case-sensitive file system by default.");
        using var fixture = new RuntimeFolderFixture();
        File.WriteAllText(Path.Combine(fixture.Folder, "Runtime.node"), "node");

        Assert.Contains("extra file: Runtime.node", Refusal(fixture));
    }

    [Fact]
    public void AManifestFileNextToTheRuntimeHasNoEffect()
    {
        using var fixture = new RuntimeFolderFixture();
        File.WriteAllText(Path.Combine(fixture.Root, "osx-arm64.txt"), "sha256 " + new string('0', 64) + " nothing");

        Assert.Equal(Path.Combine(fixture.Folder, RuntimeLaunchCheck.ExecutableName), fixture.Check().Verify());

        // A manifest placed inside the folder is an extra file, and still not read as a manifest.
        File.WriteAllText(Path.Combine(fixture.Folder, "manifest.txt"), "sha256 " + new string('0', 64) + " copilot-runtime");
        Assert.Contains("extra file: manifest.txt", Refusal(fixture));
    }

    [Fact]
    public void TheRefusalCarriesNoFileContent()
    {
        using var fixture = new RuntimeFolderFixture();
        File.WriteAllText(Path.Combine(fixture.Folder, "runtime.node"), "SENTINEL-CONTENT");

        Assert.DoesNotContain("SENTINEL-CONTENT", Refusal(fixture));
    }
}
