using System.Reflection;

namespace Workbench.Tests;

/// <summary>
/// The configuration, target framework and runtime identifier this test assembly was built for,
/// written into it by Workbench.Tests.csproj as assembly metadata (WB-024b). They are not read from
/// the output path: with a RuntimeIdentifier the output is <c>bin/&lt;Configuration&gt;/&lt;tfm&gt;/&lt;rid&gt;</c>,
/// and a value that is missing fails the test rather than falling back to a guess.
/// </summary>
internal static class BuildLayout
{
    public static string Configuration { get; } = Read("Workbench.BuildConfiguration");

    public static string TargetFramework { get; } = Read("Workbench.BuildTargetFramework");

    public static string RuntimeIdentifier { get; } = Read("Workbench.BuildRuntimeIdentifier");

    /// <summary>A product project's output folder: <c>src/&lt;name&gt;/bin/&lt;Configuration&gt;/&lt;tfm&gt;</c>, plus the runtime identifier for App and Cli.</summary>
    public static string ProductOutputDirectory(string assemblyName) =>
        assemblyName == "Workbench.Core"
            ? RepositoryLayout.PathOf("src", assemblyName, "bin", Configuration, TargetFramework)
            : RepositoryLayout.PathOf("src", assemblyName, "bin", Configuration, TargetFramework, RuntimeIdentifier);

    private static string Read(string key)
    {
        var value = typeof(BuildLayout).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(attribute => attribute.Key == key)?.Value;
        return string.IsNullOrEmpty(value)
            ? throw new InvalidOperationException($"The test assembly has no {key} metadata; Workbench.Tests.csproj writes it.")
            : value;
    }
}
