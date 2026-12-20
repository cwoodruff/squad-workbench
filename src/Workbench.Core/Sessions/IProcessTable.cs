using System.ComponentModel;
using System.Diagnostics;
using Workbench.Core.Journal;
using Workbench.Core.Processes;

namespace Workbench.Core.Sessions;

/// <summary>
/// The operating system's processes as the stop needs them (WB-026): identify one, ask whether it
/// is still the same process, and end it with everything under it. A seam so a test can make a
/// kill fail; <see cref="SystemProcessTable"/> is the real one.
/// </summary>
internal interface IProcessTable
{
    /// <summary>The identity of a live process, or null when there is none with this id.</summary>
    public ProcessRecord? Capture(int pid);

    /// <summary>True while the process this record describes is running. A process id reused by another process (a different start time) is not it.</summary>
    public bool IsAlive(ProcessRecord record);

    /// <summary>Ends the process this record describes and every process under it. Never throws for a process that is already gone.</summary>
    public void KillTree(ProcessRecord record);
}

/// <summary>The real process table, over <see cref="Process"/>.</summary>
internal sealed class SystemProcessTable : IProcessTable
{
    private static readonly TimeSpan StartTimeTolerance = TimeSpan.FromSeconds(2);

    public ProcessRecord? Capture(int pid) => ProcessRecord.TryCapture(pid);

    public bool IsAlive(ProcessRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return Capture(record.Pid) is { } current && SameProcess(record, current);
    }

    public void KillTree(ProcessRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (!IsAlive(record))
        {
            return;
        }

        try
        {
            using var process = Process.GetProcessById(record.Pid);
            ProcessTree.Kill(process);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Gone between the check and the kill, or not ours to end: IsAlive reports what remains.
        }
    }

    private static bool SameProcess(ProcessRecord recorded, ProcessRecord current) =>
        (current.StartTimeUtc - recorded.StartTimeUtc).Duration() <= StartTimeTolerance;
}
