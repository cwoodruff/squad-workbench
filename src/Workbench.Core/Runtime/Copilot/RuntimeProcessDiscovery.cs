using System.Diagnostics;

namespace Workbench.Core.Runtime.Copilot;

/// <summary>
/// Finds the Copilot runtime process the SDK started. SDK 1.0.29 keeps the child
/// <see cref="Process"/> private and does not report its id (<c>HostStartResult.Pid</c> is for
/// legacy runtimes only), so the adapter looks for the new process whose executable is the
/// verified <c>copilot-runtime</c> (ADR-0004; WB-026 and WB-027 need the ids to end the tree).
/// </summary>
internal static class RuntimeProcessDiscovery
{
    /// <summary>The ids of every process now running with the given executable path.</summary>
    public static IReadOnlySet<int> Snapshot(string executablePath)
    {
        var found = new HashSet<int>();
        var name = Path.GetFileNameWithoutExtension(executablePath);
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                if (IsExecutable(process, executablePath))
                {
                    found.Add(process.Id);
                }
            }
        }

        return found;
    }

    /// <summary>Polls until a process not in <paramref name="before"/> runs the executable, or the wait ends.</summary>
    public static async Task<IReadOnlyCollection<int>> WaitForNewAsync(
        string executablePath,
        IReadOnlySet<int> before,
        TimeSpan wait,
        CancellationToken ct)
    {
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            var now = Snapshot(executablePath);
            var added = now.Where(id => !before.Contains(id)).Order().ToArray();
            if (added.Length > 0 || deadline.Elapsed >= wait)
            {
                return added;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), ct).ConfigureAwait(false);
        }
    }

    private static bool IsExecutable(Process process, string executablePath)
    {
        try
        {
            var path = process.MainModule?.FileName;
            return path is not null && string.Equals(
                Path.GetFullPath(path),
                Path.GetFullPath(executablePath),
                OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }
}
