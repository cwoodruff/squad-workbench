using System.Reflection;
using Workbench.Core.Runtime.Copilot;
using Workbench.Core.Sessions;

namespace Workbench.Cli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args is ["--version"] or [])
        {
            Console.WriteLine($"workbench {VersionText()}");
            return args.Length == 0 ? CliApp.Usage : 0;
        }

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            // First Ctrl+C stops the session and its process tree; the process then ends by itself.
            e.Cancel = true;
            stop.Cancel();
        };

        return await CliApp.RunAsync(
            args,
            () => new CopilotSessionRuntime(),
            new SessionManagerSettings(),
            Console.Out,
            Console.Error,
            stop.Token).ConfigureAwait(false);
    }

    private static string VersionText()
    {
        var assembly = typeof(Program).Assembly;
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "unknown";
    }
}
