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
/// </remarks>
internal static class ProcessTree
{
    private const int MaxPasses = 8;
    private const int SigKill = 9;
    private const int Esrch = 3;

    /// <summary>Ends <paramref name="process"/> and every process under it. Does nothing for a process that has already exited.</summary>
    /// <exception cref="InvalidOperationException">The process is this process, or has no valid id.</exception>
    /// <exception cref="Win32Exception">The root could not be signalled (for example, it is not ours to end).</exception>
    public static void Kill(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);

        if (!OperatingSystem.IsMacOS())
        {
            process.Kill(entireProcessTree: true);
            return;
        }

        var root = process.Id;
        if (root <= 0 || root == Environment.ProcessId)
        {
            // kill(0) and kill(-1) signal our own group or every process we may signal.
            throw new InvalidOperationException($"Process {root} cannot be ended as a tree.");
        }

        for (var pass = 0; pass < MaxPasses && !process.HasExited; pass++)
        {
            var descendants = Descendants(root);
            if (descendants.Count == 0)
            {
                break;
            }

            // Deepest first, so a parent still alive keeps anything it starts meanwhile in the tree.
            for (var i = descendants.Count - 1; i >= 0; i--)
            {
                _ = SendKill(descendants[i]);
            }
        }

        if (process.HasExited)
        {
            return;
        }

        if (SendKill(root) != 0 && Marshal.GetLastPInvokeError() is var error && error != Esrch)
        {
            throw new Win32Exception(error);
        }
    }

    /// <summary>Every process under <paramref name="root"/>, parents before their children.</summary>
    private static List<int> Descendants(int root)
    {
        var found = new List<int>();
        var seen = new HashSet<int> { root };
        var queue = new Queue<int>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            foreach (var child in Children(queue.Dequeue()))
            {
                if (child > 0 && child != Environment.ProcessId && seen.Add(child))
                {
                    found.Add(child);
                    queue.Enqueue(child);
                }
            }
        }

        return found;
    }

    private static int[] Children(int pid)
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

    private static int SendKill(int pid) => pid > 0 && pid != Environment.ProcessId ? Signal(pid, SigKill) : 0;

    // libproc: returns the number of child pids (with a null buffer, how many there are now).
    [DllImport("libproc", EntryPoint = "proc_listchildpids", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int ListChildPids(int ppid, [Out] int[]? buffer, int bufferSize);

    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Signal(int pid, int signal);
}
