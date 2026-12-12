namespace Workbench.Tests.Conventions;

/// <summary>
/// Trait names and values used to sort tests (spec 2.15).
/// </summary>
/// <remarks>
/// A test that needs GitHub Copilot or the Squad CLI is tagged
/// <c>[Trait(TestCategories.Category, TestCategories.Live)]</c>. CI runs
/// <c>dotnet test</c> with <c>--filter-not-trait "Category=Live"</c>, so these tests run only
/// locally.
/// </remarks>
internal static class TestCategories
{
    /// <summary>The trait name that holds a test's category.</summary>
    public const string Category = "Category";

    /// <summary>The category for tests that need Copilot or the Squad CLI. CI excludes it.</summary>
    public const string Live = "Live";
}
