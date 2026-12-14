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

    // Adapter-wide: the before/after snapshot is only meaningful while no other start is in flight.
    private static readonly SemaphoreSlim StartGate = new(1, 1);

    /// <summary>
    /// Runs <paramref name="start"/> and claims the runtime process it created. Snapshot, start and
    /// discovery run under one adapter-wide lock so overlapping starts cannot claim each other's
    /// runtime. If more than one new process appears the claim is refused (an id for a process that
    /// is not this session's could stop the wrong one).
    /// </summary>
    public static async Task<IReadOnlyCollection<int>> StartAndClaimAsync(
        Func<IReadOnlySet<int>> snapshot,
        Func<Task> start,
        TimeSpan wait,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(start);

        await StartGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var before = snapshot();
            await start().ConfigureAwait(false);
            var added = await WaitForNewAsync(snapshot, before, wait, ct).ConfigureAwait(false);
            if (added.Count > 1)
            {
                throw new RuntimeStartException("More than one new Copilot runtime process appeared during start; refusing to guess which one belongs to this session.");
            }

            return added;
        }
        finally
        {
            StartGate.Release();
        }
    }

    private static async Task<IReadOnlyCollection<int>> WaitForNewAsync(
        Func<IReadOnlySet<int>> snapshot,
        IReadOnlySet<int> before,
        TimeSpan wait,
        CancellationToken ct)
    {
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            var now = snapshot();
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
