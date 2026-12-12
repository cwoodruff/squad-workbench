using System.Reflection;

namespace Workbench.Cli;

internal static class Program
{
    private static int Main()
    {
        var assembly = typeof(Program).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";

        Console.WriteLine($"workbench {version}");
        return 0;
    }
}
