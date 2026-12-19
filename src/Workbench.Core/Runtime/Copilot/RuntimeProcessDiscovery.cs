using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Workbench.Core.Journal;
using Workbench.Core.Sessions;

namespace Workbench.Core.Runtime.Copilot;

/// <summary>A process running the verified runtime executable, with its parent when that could be read.</summary>
internal readonly record struct RuntimeProcess(int Pid, int? ParentPid);

/// <summary>The time limits of a start's clean-up (S5, #187). Production uses <see cref="Default"/>.</summary>
internal sealed record CleanupLimits
{
    public static CleanupLimits Default { get; } = new();

    /// <summary>The longest a start waits for the start lock before it is refused (S5: a start claims within 5 s or is refused).</summary>
    public TimeSpan Gate { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>The longest the abandon path waits for the first turn to settle before it sweeps and refuses the stop as unconfirmed.</summary>
    public TimeSpan TurnSettle { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>The longest one sweep keeps killing a process before it reports it as a survivor (ADR-0004 addendum: 5 s).</summary>
    public TimeSpan Sweep { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How often the clean-up that outlives its start sweeps again while it holds the start lock.</summary>
    public TimeSpan LateSweepInterval { get; init; } = TimeSpan.FromMilliseconds(500);
}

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

    // Adapter-wide: the before/after comparison is only meaningful while no other start is in flight.
    private static readonly SemaphoreSlim StartGate = new(1, 1);

    // Why a clean-up still holds the start lock after its start was refused; null while none does.
    private static string? _heldBecause;

    private static Task _cleanup = Task.CompletedTask;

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

    /// <summary>
    /// Sends the first turn (<paramref name="send"/>, which queues the turn and returns the task of
    /// that turn without waiting for it to finish) and claims the runtime process it makes the SDK
    /// start: exactly one process that was not running before, whose executable is the verified one
    /// (the caller's snapshot) and whose parent is <paramref name="ownPid"/>. Zero, more than one, or
    /// an unreadable parent refuses the claim.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Snapshot, send, claim and the clean-up on failure run under one adapter-wide lock so
    /// overlapping starts cannot claim each other's runtime. A start waits for that lock for at most
    /// <see cref="CleanupLimits.Gate"/> and is then refused, naming why the lock is still held (S5).
    /// </para>
    /// <para>
    /// On any failure (including cancellation, which is how Stop works before the claim)
    /// <paramref name="abandon"/> cancels the turn and disposes the agent; then the first turn is
    /// awaited until it has settled, because the SDK spawns its runtime inside that turn and a spawn
    /// already in progress completes after the dispose (#187); only then are processes that are new,
    /// have the verified path and are ours by parentage killed with their tree and confirmed gone. A
    /// process with another parent is never touched. A survivor fails the start loudly
    /// (<see cref="RuntimeStartException"/>).
    /// </para>
    /// <para>
    /// If the turn has not settled within <see cref="CleanupLimits.TurnSettle"/> the stop cannot be
    /// confirmed, so it is refused with a <see cref="RuntimeStartException"/> rather than reported as
    /// a clean stop. The lock then stays held by a clean-up that sweeps again every
    /// <see cref="CleanupLimits.LateSweepInterval"/> for as long as it holds the lock, so a process
    /// that appears late is still ended, whether or not the turn ever finishes. It releases the lock
    /// only after the turn has settled and a sweep that began after that found nothing of ours left.
    /// A process that survives a late sweep is logged as an error with its id, and every start
    /// refused meanwhile names it (fail closed). A sweep that throws confirms nothing either: the
    /// start is refused the same way and the clean-up takes the lock, whether or not the turn has
    /// settled.
    /// </para>
    /// </remarks>
    public static async Task<IReadOnlyCollection<int>> StartAndClaimAsync(
        Func<IReadOnlyList<RuntimeProcess>> snapshot,
        int ownPid,
        Func<Task<Task>> send,
        Func<Task> abandon,
        IProcessTable table,
        TimeSpan wait,
        CancellationToken ct,
        CleanupLimits? limits = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(abandon);
        ArgumentNullException.ThrowIfNull(table);
        limits ??= CleanupLimits.Default;
        logger ??= NullLogger.Instance;

        if (!await StartGate.WaitAsync(limits.Gate, ct).ConfigureAwait(false))
        {
            throw new RuntimeStartException("The Copilot runtime was not started: " + (Volatile.Read(ref _heldBecause)
                ?? "another session's start did not finish within " + Seconds(limits.Gate) + "."));
        }

        var releaseGate = true;
        try
        {
            // The baseline only: nothing is claimed before the send.
            var sweep = new Sweep(snapshot, snapshot().Select(process => process.Pid).ToHashSet(), ownPid, table, limits.Sweep, logger);
            var turn = Task.CompletedTask;
            try
            {
                turn = await send().ConfigureAwait(false);
                return await WaitForClaimAsync(snapshot, sweep.Before, ownPid, wait, ct).ConfigureAwait(false);
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                try
                {
                    await abandon().ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // The sweep below still ends what the dispose did not.
                }

                // Whatever the sweep does, including throw, either the stop is confirmed here or the
                // lock passes to the late clean-up before this block is left (#187 N1).
                var settled = false;
                IReadOnlyList<ProcessRecord>? survivors = null;
                try
                {
                    settled = await SettleAsync(turn, limits.TurnSettle).ConfigureAwait(false);
                    survivors = await sweep.RunAsync().ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // Not a clean sweep, so nothing is confirmed: the late clean-up sweeps again.
                    CopilotLog.LateSweepFailed(logger, exception.GetType().Name, null);
                }
                finally
                {
                    if (!settled || survivors is null)
                    {
                        // The turn may still spawn the runtime, or the sweep could not look: the stop
                        // is not confirmed, and the lock passes to the clean-up, which keeps sweeping
                        // until it can be.
                        releaseGate = false;
                        sweep.Late = true;
                        Volatile.Write(ref _heldBecause, survivors is null ? SweepFailedReason : survivors.Count > 0 ? SurvivorReason(survivors) : TurnPendingReason);
                        Volatile.Write(ref _cleanup, Task.Run(() => SweepUntilSettledAsync(turn, sweep, limits.LateSweepInterval, logger), CancellationToken.None));
                    }
                }

                if (settled && survivors is not null)
                {
                    if (survivors.Count > 0)
                    {
                        throw new RuntimeStartException("The start failed and " + Describe(survivors) + " of the Copilot runtime is still running.", failure);
                    }

                    throw;
                }

                if (!settled)
                {
                    CopilotLog.CleanupContinues(logger, limits.TurnSettle.TotalSeconds, null);
                }

                if (survivors is { Count: > 0 })
                {
                    CopilotLog.SurvivedStop(logger, Pids(survivors), null);
                }

                throw new RuntimeStartException(
                    "The start was stopped, but "
                    + (settled ? "the clean-up sweep of the Copilot runtime failed" : "the Copilot runtime's first turn did not end within " + Seconds(limits.TurnSettle))
                    + (survivors is { Count: > 0 } ? " and " + Describe(survivors) + " of the runtime is still running" : string.Empty)
                    + ", so the stop cannot be confirmed. Clean-up continues, and new sessions are refused until it has finished.",
                    failure);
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

    /// <summary>The clean-up that still holds the start lock after its start was refused, or a completed task when there is none. For tests.</summary>
    internal static Task PendingCleanup => Volatile.Read(ref _cleanup);

    private const string TurnPendingReason =
        "an earlier start was stopped, but its first turn has not ended, so a runtime process of it could still appear. "
        + "New sessions are refused until its clean-up has finished.";

    private const string SweepFailedReason =
        "the clean-up of an earlier stopped start could not check for its runtime processes. "
        + "New sessions are refused until a check succeeds and finds none left.";

    private static string SurvivorReason(IReadOnlyCollection<ProcessRecord> survivors) =>
        Describe(survivors) + " of the Copilot runtime from an earlier stopped start is still running after being killed. "
        + "New sessions are refused until it is gone.";

    private static string Describe(IReadOnlyCollection<ProcessRecord> records) =>
        (records.Count == 1 ? "process " : "processes ") + Pids(records);

    private static string Pids(IEnumerable<ProcessRecord> records) =>
        string.Join(", ", records.Select(record => record.Pid.ToString(CultureInfo.InvariantCulture)));

    private static string Seconds(TimeSpan span) => span.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + " s";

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

    // Holds the start lock and sweeps until the turn has settled and a sweep that began after that
    // found nothing of ours left. It never gives up while it holds the lock: a turn that never ends
    // keeps it sweeping (and every new start refused) rather than letting a late runtime live.
    private static async Task SweepUntilSettledAsync(Task turn, Sweep sweep, TimeSpan interval, ILogger logger)
    {
        try
        {
            string? reported = null;
            while (true)
            {
                // Read before the sweep: a sweep that starts after the turn ended sees all it spawned.
                var ended = turn.IsCompleted;
                IReadOnlyList<ProcessRecord> survivors;
                var failed = false;
                try
                {
                    survivors = await sweep.RunAsync().ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // Not a clean sweep: report it and try again; the lock stays held.
                    CopilotLog.LateSweepFailed(logger, exception.GetType().Name, null);
                    Volatile.Write(ref _heldBecause, SweepFailedReason);
                    survivors = [];
                    ended = false;
                    failed = true;
                }

                if (survivors.Count == 0 && ended)
                {
                    return;
                }

                if (survivors.Count > 0)
                {
                    var pids = Pids(survivors);
                    if (pids != reported)
                    {
                        reported = pids;
                        CopilotLog.SurvivedStop(logger, pids, null);
                    }

                    Volatile.Write(ref _heldBecause, SurvivorReason(survivors));
                }
                else if (!failed)
                {
                    Volatile.Write(ref _heldBecause, TurnPendingReason);
                }

                // Wake early when the turn ends. Once it has ended, only a survivor or a failed sweep
                // keeps the loop going, and then it waits the full interval: waiting on a completed
                // turn would return at once and spin (#187 N2).
                var pause = Task.Delay(interval, CancellationToken.None);
                await (turn.IsCompleted ? pause : Task.WhenAny(turn, pause)).ConfigureAwait(false);

                // The turn's end resumes this loop inline on the thread that completed the turn when
                // its continuations run synchronously. Move to the thread pool before sweeping, so the
                // clean-up never runs on (or holds) that thread.
                await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            }
        }
        finally
        {
            Volatile.Write(ref _heldBecause, null);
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

    /// <summary>
    /// One start's clean-up: kills every process that is new since <see cref="Before"/>, has the
    /// verified path and is ours by parentage, and returns those still alive after the wait. A new
    /// process with the verified path whose parent could not be read is reported once and left alone.
    /// </summary>
    private sealed class Sweep(
        Func<IReadOnlyList<RuntimeProcess>> snapshot,
        HashSet<int> before,
        int ownPid,
        IProcessTable table,
        TimeSpan wait,
        ILogger logger)
    {
        private readonly HashSet<int> _reportedUnreadable = [];
        private readonly HashSet<int> _reportedKilled = [];

        public HashSet<int> Before => before;

        /// <summary>True once the start has been refused: a kill from now on ends a runtime that appeared after the stop, and is logged.</summary>
        public bool Late { get; set; }

        public async Task<IReadOnlyList<ProcessRecord>> RunAsync()
        {
            var fresh = snapshot().Where(process => !before.Contains(process.Pid)).ToList();
            foreach (var process in fresh.Where(process => process.ParentPid is null))
            {
                if (_reportedUnreadable.Add(process.Pid))
                {
                    CopilotLog.ParentUnreadable(logger, process.Pid, null);
                }
            }

            var survivors = fresh
                .Where(process => process.ParentPid == ownPid)
                .Select(process => table.Capture(process.Pid))
                .OfType<ProcessRecord>()
                .ToList();
            var deadline = Stopwatch.StartNew();
            while (true)
            {
                survivors = [.. survivors.Where(table.IsAlive)];
                if (survivors.Count == 0 || deadline.Elapsed >= wait)
                {
                    return survivors;
                }

                foreach (var record in survivors)
                {
                    if (Late && _reportedKilled.Add(record.Pid))
                    {
                        CopilotLog.LateRuntimeEnded(logger, record.Pid, null);
                    }

                    table.KillTree(record);
                }

                await Task.Delay(TimeSpan.FromMilliseconds(50), CancellationToken.None).ConfigureAwait(false);
            }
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
