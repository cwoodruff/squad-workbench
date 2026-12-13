using System.ComponentModel;
using System.Diagnostics;

namespace Workbench.Core.Journal;

/// <summary>
/// One process a session owns (FR-24, NFR-05). The id alone is not enough to find the process
/// again after a crash, since the system may have given the id to another process: the start time
/// is kept with it, and only a process whose id and start time both match is the same process
/// (M1 design review R10; WB-026 and WB-064 act on that rule).
/// </summary>
/// <param name="Pid">The process id.</param>
/// <param name="StartTimeUtc">When the process started, in UTC.</param>
/// <param name="ExecutablePath">The executable, when the system reports it; otherwise null. Informational only.</param>
internal sealed record ProcessRecord(int Pid, DateTimeOffset StartTimeUtc, string? ExecutablePath)
{
    /// <summary>
    /// Records the running process <paramref name="pid"/>, or returns null when it has already
    /// exited or cannot be inspected.
    /// </summary>
    public static ProcessRecord? TryCapture(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            var startTime = new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
            if (process.HasExited)
            {
                return null;
            }

            return new ProcessRecord(pid, startTime, TryGetExecutablePath(process));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return null;
        }
    }

    private static string? TryGetExecutablePath(Process process)
    {
        try
        {
            return process.MainModule?.FileName;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return null;
        }
    }
}

/// <summary>The process record file of one session, as read back.</summary>
/// <param name="SessionId">The session the processes belong to.</param>
/// <param name="Processes">The processes recorded last.</param>
internal sealed record SessionProcessRecord(Sessions.SessionId SessionId, IReadOnlyList<ProcessRecord> Processes);

/// <summary>A process record file that could not be read, and why. Its processes are unknown.</summary>
/// <param name="Path">The file.</param>
/// <param name="Problem">What is wrong with it.</param>
/// <param name="Message">A message that names no file content.</param>
internal sealed record UnreadableProcessRecord(string Path, JournalProblem Problem, string Message);

/// <summary>Every process record left in the journal folder.</summary>
/// <param name="Records">The files that were read.</param>
/// <param name="Unreadable">The files that could not be read. They are kept, never deleted, for WB-064 to report.</param>
internal sealed record ProcessRecordScan(IReadOnlyList<SessionProcessRecord> Records, IReadOnlyList<UnreadableProcessRecord> Unreadable);
