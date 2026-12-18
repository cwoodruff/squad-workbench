using System.Diagnostics;
using System.Globalization;
using Workbench.Core.Journal;
using Workbench.Core.Sessions;

namespace Workbench.Core.Runtime.Copilot;

/// <summary>A process running the verified runtime executable, with its parent when that could be read.</summary>
internal readonly record struct RuntimeProcess(int Pid, int? ParentPid);

/// <summary>
/// Finds the Copilot runtime process the SDK started (ADR-0004 "Process ids", S5). SDK 1.0.29 keeps
/// the child <see cref="Process"/> private and does not report its id, and it starts the runtime
/// lazily, on the first turn, not when the session is created. So the adapter sends the user's first
/// prompt and then claims the one process whose executable is the verified <c>copilot-runtime</c>
/// and whose parent is this process (the SDK's stdio child). WB-026 and WB-027 need the id to end the tree.
/// </summary>
internal static class RuntimeProcessDiscovery
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan SweepWait = TimeSpan.FromSeconds(5);

    // Adapter-wide: the before/after comparison is only meaningful while no other start is in flight.
    private static readonly SemaphoreSlim StartGate = new(1, 1);

    /// <summary>
    /// True where the parent process id of another process can be read. Only then can a runtime be
    /// claimed by parentage; elsewhere <c>ProcessIds</c> is unavailable and a start is refused
    /// (fail closed). Verified on macOS only (ADR-0004 addendum; WB-036 covers the rest).
    /// </summary>
    public static bool ParentPidReadable => OperatingSystem.IsMacOS();

    /// <summary>Every process now running with the given executable path, with its parent id.</summary>
    public static IReadOnlyList<RuntimeProcess> Snapshot(string executablePath)
    {
        var found = new List<RuntimeProcess>();
        var name = Path.GetFileNameWithoutExtension(executablePath);
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                if (IsExecutable(process, executablePath))
                {
                    found.Add(new RuntimeProcess(process.Id, ParentPidReadable ? ReadParentPid(process.Id) : null));
                }
            }
        }

        return found;
    }

    /// <summary>The longest the abandon path waits for the first turn to settle before it sweeps.</summary>
    public static readonly TimeSpan DefaultTurnSettleWait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Sends the first turn (<paramref name="send"/>, which queues the turn and returns the task of
    /// that turn without waiting for it to finish) and claims the runtime process it makes the SDK
    /// start: exactly one process that was not running before, whose executable is the verified one
    /// (the caller's snapshot) and whose parent is <paramref name="ownPid"/>. Zero, more than one, or
    /// an unreadable parent refuses the claim.
    /// </summary>
    /// <remarks>
    /// Snapshot, send, claim and the clean-up on failure run under one adapter-wide lock so
    /// overlapping starts cannot claim each other's runtime. On any failure (including cancellation,
    /// which is how Stop works before the claim) <paramref name="abandon"/> cancels the turn and
    /// disposes the agent; then the first turn is awaited until it has settled, because the SDK
    /// spawns its runtime inside that turn and a spawn already in progress completes after the
    /// dispose (#187); only then are processes that are new, have the verified path and are ours by
    /// parentage killed with their tree and confirmed gone. A process with another parent is never
    /// touched. If the turn has not settled within <paramref name="settleWait"/> the sweep runs
    /// anyway, the failure is returned to the caller, and the lock stays held until the turn has
    /// settled and a second sweep has run, so no later start can begin while a runtime of this one
    /// could still appear (fail closed).
    /// </remarks>
    public static async Task<IReadOnlyCollection<int>> StartAndClaimAsync(
        Func<IReadOnlyList<RuntimeProcess>> snapshot,
        int ownPid,
        Func<Task<Task>> send,
        Func<Task> abandon,
        IProcessTable table,
        TimeSpan wait,
        CancellationToken ct,
        TimeSpan? settleWait = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(abandon);
        ArgumentNullException.ThrowIfNull(table);

        await StartGate.WaitAsync(ct).ConfigureAwait(false);
        var releaseGate = true;
        try
        {
            // The baseline only: nothing is claimed before the send.
            var before = snapshot().Select(process => process.Pid).ToHashSet();
            var turn = Task.CompletedTask;
            try
            {
                turn = await send().ConfigureAwait(false);
                return await WaitForClaimAsync(snapshot, before, ownPid, wait, ct).ConfigureAwait(false);
            }
            catch
            {
                try
                {
                    await abandon().ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // The sweep below still ends what the dispose did not.
                }

                var settled = await SettleAsync(turn, settleWait ?? DefaultTurnSettleWait).ConfigureAwait(false);
                try
                {
                    await SweepAsync(snapshot, before, ownPid, table).ConfigureAwait(false);
                }
                finally
                {
                    if (!settled)
                    {
                        // The lock passes to the late sweep, which releases it once the turn has settled.
                        releaseGate = false;
                        _ = SweepWhenSettledAsync(turn, snapshot, before, ownPid, table);
                    }
                }

                throw;
            }
        }
        finally
        {
            if (releaseGate)
            {
                StartGate.Release();
            }
        }
    }

    // True when the turn has ended (in any state) within the wait.
    private static async Task<bool> SettleAsync(Task turn, TimeSpan wait)
    {
        if (turn.IsCompleted)
        {
            return true;
        }

        var finished = await Task.WhenAny(turn, Task.Delay(wait, CancellationToken.None)).ConfigureAwait(false);
        return finished == turn;
    }

    private static async Task SweepWhenSettledAsync(
        Task turn,
        Func<IReadOnlyList<RuntimeProcess>> snapshot,
        HashSet<int> before,
        int ownPid,
        IProcessTable table)
    {
        try
        {
            try
            {
                await turn.ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Only the end of the turn matters here, not how it ended.
            }

            await SweepAsync(snapshot, before, ownPid, table).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Nobody awaits this sweep; a survivor here has already been reported by the first sweep's caller.
        }
        finally
        {
            StartGate.Release();
        }
    }

    private static async Task<IReadOnlyCollection<int>> WaitForClaimAsync(
        Func<IReadOnlyList<RuntimeProcess>> snapshot,
        HashSet<int> before,
        int ownPid,
        TimeSpan wait,
        CancellationToken ct)
    {
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var fresh = snapshot().Where(process => !before.Contains(process.Pid)).ToList();
            var owned = fresh.Where(process => process.ParentPid == ownPid).Select(process => process.Pid).Order().ToArray();
            var unreadable = fresh.Count(process => process.ParentPid is null);

            if (owned.Length > 1)
            {
                throw new RuntimeStartException("More than one Copilot runtime process of this application appeared during start; refusing to guess which one belongs to this session.");
            }

            if (owned.Length == 1 && unreadable == 0)
            {
                return owned;
            }

            if (owned.Length == 1 || deadline.Elapsed >= wait)
            {
                throw new RuntimeStartException(unreadable > 0
                    ? "The parent of a new Copilot runtime process could not be read; refusing to claim a process that cannot be shown to be this session's."
                    : "The Copilot runtime process of this session was not found after the first turn was sent; refusing to run a session that could not be stopped.");
            }

            await Task.Delay(PollInterval, ct).ConfigureAwait(false);
        }
    }

    // Kills every process that is new, has the verified path and is ours by parentage, and confirms it gone.
    private static async Task SweepAsync(
        Func<IReadOnlyList<RuntimeProcess>> snapshot,
        HashSet<int> before,
        int ownPid,
        IProcessTable table)
    {
        var survivors = snapshot()
            .Where(process => !before.Contains(process.Pid) && process.ParentPid == ownPid)
            .Select(process => table.Capture(process.Pid))
            .OfType<ProcessRecord>()
            .ToList();
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            survivors = [.. survivors.Where(table.IsAlive)];
            if (survivors.Count == 0)
            {
                return;
            }

            if (deadline.Elapsed >= SweepWait)
            {
                throw new RuntimeStartException(
                    "The start failed and process "
                    + string.Join(", ", survivors.Select(record => record.Pid.ToString(CultureInfo.InvariantCulture)))
                    + " of the Copilot runtime is still running.");
            }

            foreach (var record in survivors)
            {
                table.KillTree(record);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static int? ReadParentPid(int pid)
    {
        try
        {
            var info = new ProcessStartInfo("/bin/ps")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            info.ArgumentList.Add("-o");
            info.ArgumentList.Add("ppid=");
            info.ArgumentList.Add("-p");
            info.ArgumentList.Add(pid.ToString(CultureInfo.InvariantCulture));
            using var ps = Process.Start(info);
            if (ps is null)
            {
                return null;
            }

            var output = ps.StandardOutput.ReadToEnd();
            if (!ps.WaitForExit(TimeSpan.FromSeconds(5)))
            {
                ps.Kill();
                return null;
            }

            return ps.ExitCode == 0 && int.TryParse(output.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parent) ? parent : null;
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return null;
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
