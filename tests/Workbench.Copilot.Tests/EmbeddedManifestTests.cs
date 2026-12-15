using Workbench.Core.Runtime.Copilot;

namespace Workbench.Copilot.Tests;

public sealed class EmbeddedManifestTests
{
    private static string ManifestDirectory
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Workbench.sln")))
            {
                directory = directory.Parent;
            }

            Assert.NotNull(directory);
            return Path.Combine(directory.FullName, "build", "copilot-runtime", "manifests");
        }
    }

    public static TheoryData<string> CommittedRids =>
        [.. Directory.EnumerateFiles(ManifestDirectory, "*.txt").Select(f => Path.GetFileNameWithoutExtension(f))];

    [Fact]
    public void EveryCommittedManifestIsEmbeddedAndNothingElse()
    {
        Assert.Equal(
            Directory.EnumerateFiles(ManifestDirectory, "*.txt").Select(f => Path.GetFileNameWithoutExtension(f)).Order(),
            RuntimeManifest.EmbeddedRids().Order());
    }

    [Theory]
    [MemberData(nameof(CommittedRids))]
    public void TheEmbeddedManifestEqualsTheCommittedFileByteForByte(string rid)
    {
        var committed = File.ReadAllBytes(Path.Combine(ManifestDirectory, rid + ".txt"));

        Assert.Equal(committed, RuntimeManifest.EmbeddedBytes(rid));
    }

    [Theory]
    [MemberData(nameof(CommittedRids))]
    public void TheEmbeddedManifestParses(string rid)
    {
        var manifest = RuntimeManifest.FindEmbedded(rid);

        Assert.NotNull(manifest);
        Assert.NotEmpty(manifest.Entries);
        Assert.Contains("copilot-runtime" + (rid.StartsWith("win", StringComparison.Ordinal) ? ".exe" : string.Empty), manifest.Entries.Keys);
    }

    [Fact]
    public void ARidWithoutAManifestHasNone()
    {
        Assert.Null(RuntimeManifest.FindEmbedded("plan9-mips"));
    }

    [Fact]
    public void TheCurrentBuildOutputPassesTheProductionCheckWhenItHoldsARuntime()
    {
        // The adapter tests build Core with the runtime beside them (runtimes/<rid>/native). The
        // production check, with the embedded manifest, must pass against that real output.
        var check = new RuntimeLaunchCheck();
        Assert.SkipWhen(check.RuntimeFolder is null || !Directory.Exists(check.RuntimeFolder), "This build output holds no runtime for the current RID (#132 places it).");

        Assert.Equal(check.ExecutablePath, check.Verify());
    }
}
