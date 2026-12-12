namespace Workbench.Tests.Conventions;

/// <summary>
/// Proves that CI excludes tests tagged <see cref="TestCategories.Live"/> (spec 2.15, WB-004).
/// </summary>
public sealed class LiveTestExclusionTests
{
    /// <summary>
    /// Fails when it runs on GitHub Actions. CI stays green only while the live filter
    /// keeps this test out. Run locally, it passes.
    /// </summary>
    [Fact]
    [Trait(TestCategories.Category, TestCategories.Live)]
    public void LiveTaggedTestDoesNotRunInCi()
    {
        Assert.NotEqual("true", Environment.GetEnvironmentVariable("GITHUB_ACTIONS"));
    }
}
