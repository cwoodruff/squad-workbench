namespace Workbench.Tests;

/// <summary>Locates files in the repository checkout that the tests run from.</summary>
internal static class RepositoryLayout
{
    private const string SolutionFileName = "Workbench.sln";

      public static string Root { get; }   =  FindRoot();

    public static string PathOf(params string[] relativeSegments) =>
        Path.Combine([Root, .. relativeSegments]);

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, SolutionFileName)))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException(
            $"Could not find {SolutionFileName} above {AppContext.BaseDirectory}.");
    }
}
