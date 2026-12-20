using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Workbench.Core.Processes;

/// <summary>
/// Ends a process and every process under it. On macOS this never stops a process, unlike
/// <c>Process.Kill(entireProcessTree: true)</c>; elsewhere it is that call.
/// </summary>
/// <remarks>
/// <para>
/// On Unix, .NET's tree kill sends SIGSTOP to the whole tree first and SIGKILL afterwards, root
/// first. The processes we start share our process group. When a process exits on macOS while
/// another member of its group is stopped, and the kernel's job-control count for the group drops to
/// zero, the kernel sends SIGHUP and SIGCONT to every member of the group (POSIX orphaned process
/// groups). XNU does not count a process that was reparented to launchd when it is reparented, but
/// does subtract it when it exits, if launchd is in the same session. So the count can reach zero
/// when an orphaned descendant exits. Killing an orphaned root whose children are still stopped is
/// enough. The SIGHUP then reaches our own process and every process that shares the group: on a CI
/// runner, the runner itself (#233); in the app, the app.
/// </para>
/// <para>
/// Without SIGSTOP nothing is stopped, so the kernel sends no SIGHUP. The tree is walked while the root
/// is alive and holds it together, and the deepest processes are killed first. The walk is repeated
/// until a pass finds no descendants, so a child started during one pass is found in the next.
/// Only then is the root killed.
/// </para>
/// <para>
/// The refusals match .NET's: a root that is this process or one of its ancestors (up to launchd)
/// is refused with <see cref="InvalidOperationException"/>, so nothing that contains this process is
/// ever signalled. A pid of 0 or below is refused too: <c>kill(0)</c> and <c>kill(-1)</c> would
/// signal our own group or every process we may signal. Only this class may call
/// <c>Process.Kill(true)</c>; tests/Workbench.Tests/Architecture/TreeKillTests enforces that.
/// </para>
/// </remarks>
internal static class ProcessTree
{
    /// <summary>How many walk-and-kill passes are made before the root is killed.</summary>
    internal const int MaxPasses = 8;

    /// <summary>How many parents are followed from this process before the chain is called unreadable.</summary>
    internal const int MaxAncestors = 1024;

    /// <summary>launchd: the top of every chain this walk follows. Its own parent is kernel_task (0).</summary>
    internal const int Launchd = 1;

    private const int SigKill = 9;
    private const int Esrch = 3;

    /// <summary>
    /// What the macOS walk reads and signals. Tests pass a fake, so the refusals and filters can be
    /// checked without sending a real signal.
    /// </summary>
    internal interface ISystem
    {
        /// <summary>This process's id.</summary>
        public int Self { get; }

        /// <summary>The parent of <paramref name="pid"/>, or 0 or below when it cannot be read.</summary>
        public int ParentOf(int pid);

        /// <summary>The current children of <paramref name="pid"/>; empty when there are none or they cannot be read.</summary>
        public IReadOnlyList<int> ChildrenOf(int pid);

        /// <summary>Sends SIGKILL to <paramref name="pid"/>; returns 0, or the errno on failure.</summary>
        public int Kill(int pid);
    }

    /// <summary>Ends <paramref name="process"/> and every process under it. Does nothing for a process that has already exited.</summary>
    /// <exception cref="InvalidOperationException">The process is this process or one of its ancestors, or has no valid id.</exception>
    /// <exception cref="Win32Exception">The root could not be signalled (for example, it is not ours to end).</exception>
    public static void Kill(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);

        if (!OperatingSystem.IsMacOS())
        {
            process.Kill(entireProcessTree: true);
            return;
        }

        KillWithoutStop(process.Id, () => process.HasExited, MacSystem.Instance);
    }

    /// <summary>The macOS tree kill over <paramref name="system"/>.</summary>
    internal static void KillWithoutStop(int root, Func<bool> hasExited, ISystem system)
    {
        ArgumentNullException.ThrowIfNull(hasExited);
        ArgumentNullException.ThrowIfNull(system);

        RefuseUnsafeRoot(root, system);

        for (var pass = 0; pass < MaxPasses && !hasExited(); pass++)
        {
            var descendants = Descendants(root, system);
            if (descendants.Count == 0)
            {
                break;
            }

            // Deepest first, so a parent still alive keeps anything it starts meanwhile in the tree.
            for (var i = descendants.Count - 1; i >= 0; i--)
            {
                _ = SendKill(descendants[i], system);
            }
        }

        if (hasExited())
        {
            return;
        }

        var error = SendKill(root, system);
        if (error != 0 && error != Esrch)
        {
            throw new Win32Exception(error);
        }
    }

    /// <summary>
    /// Throws unless <paramref name="root"/> is a positive pid that is neither this process nor one
    /// of its ancestors. Fails closed when the chain of parents cannot be read to launchd.
    /// </summary>
    internal static void RefuseUnsafeRoot(int root, ISystem system)
    {
        ArgumentNullException.ThrowIfNull(system);

        if (root <= 0)
        {
            // kill(0) and kill(-1) signal our own group or every process we may signal.
            throw new InvalidOperationException($"Process {root} cannot be ended as a tree.");
        }

        if (root == system.Self)
        {
            throw new InvalidOperationException("This process cannot be ended as a tree.");
        }

        if (IsAncestorOfSelf(root, system))
        {
            throw new InvalidOperationException($"Process {root} cannot be ended as a tree: it contains this process.");
        }
    }

    /// <summary>
    /// Whether <paramref name="root"/> is on this process's chain of parents, launchd included.
    /// Throws when the chain cannot be read to launchd, so an unknown chain is refused.
    /// </summary>
    internal static bool IsAncestorOfSelf(int root, ISystem system)
    {
        ArgumentNullException.ThrowIfNull(system);

        var pid = system.Self;
        var seen = new HashSet<int> { pid };
        for (var hop = 0; hop < MaxAncestors; hop++)
        {
            var parent = system.ParentOf(pid);
            if (parent == root)
            {
                return true;
            }

            if (parent == Launchd)
            {
                return false;
            }

            if (parent <= 0 || !seen.Add(parent))
            {
                throw new InvalidOperationException($"The parents of this process cannot be read past {pid}, so no tree is ended.");
            }

            pid = parent;
        }

        throw new InvalidOperationException("The parents of this process cannot be read to launchd, so no tree is ended.");
    }

    /// <summary>Every process under <paramref name="root"/>, parents before their children. Never 0 or below, nor this process.</summary>
    internal static List<int> Descendants(int root, ISystem system)
    {
        ArgumentNullException.ThrowIfNull(system);

        var found = new List<int>();
        var seen = new HashSet<int> { root };
        var queue = new Queue<int>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            foreach (var child in system.ChildrenOf(queue.Dequeue()))
            {
                if (child > 0 && child != system.Self && seen.Add(child))
                {
                    found.Add(child);
                    queue.Enqueue(child);
                }
            }
        }

        return found;
    }

    /// <summary>Sends SIGKILL to <paramref name="pid"/> unless it is 0 or below, or this process. Returns 0 or the errno.</summary>
    internal static int SendKill(int pid, ISystem system)
    {
        ArgumentNullException.ThrowIfNull(system);

        return pid > 0 && pid != system.Self ? system.Kill(pid) : 0;
    }

    /// <summary>The real system: libproc for parents and children, libc <c>kill</c> for the signal.</summary>
    private sealed class MacSystem : ISystem
    {
        // PROC_PIDT_SHORTBSDINFO and sizeof(struct proc_bsdshortinfo): pid, ppid, pgid, status,
        // comm[16], flags, uid, gid, ruid, rgid, svuid, svgid, rfu.
        private const int ShortBsdInfo = 13;
        private const int ShortBsdInfoSize = 64;

        public static readonly MacSystem Instance = new();

        public int Self => Environment.ProcessId;

        public int ParentOf(int pid)
        {
            var info = new int[ShortBsdInfoSize / sizeof(int)];
            var filled = PidInfo(pid, ShortBsdInfo, 0, info, ShortBsdInfoSize);
            return filled == ShortBsdInfoSize && info[0] == pid ? info[1] : -1;
        }

        public IReadOnlyList<int> ChildrenOf(int pid)
        {
            // The count is a snapshot; a child started between the two calls needs a larger buffer.
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var count = ListChildPids(pid, null, 0);
                if (count <= 0)
                {
                    return [];
                }

                var buffer = new int[count + 8];
                var filled = ListChildPids(pid, buffer, buffer.Length * sizeof(int));
                if (filled <= 0)
                {
                    return [];
                }

                if (filled < buffer.Length)
                {
                    return buffer[..filled];
                }
            }

            return [];
        }

        public int Kill(int pid) => Signal(pid, SigKill) == 0 ? 0 : Marshal.GetLastPInvokeError();

        // libproc: returns the number of child pids (with a null buffer, how many there are now).
        [DllImport("libproc", EntryPoint = "proc_listchildpids", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        private static extern int ListChildPids(int ppid, [Out] int[]? buffer, int bufferSize);

        // libproc: returns the bytes written into buffer, or 0 or below on failure.
        [DllImport("libproc", EntryPoint = "proc_pidinfo", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        private static extern int PidInfo(int pid, int flavor, ulong arg, [Out] int[] buffer, int bufferSize);

        [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        private static extern int Signal(int pid, int signal);
    }
}
