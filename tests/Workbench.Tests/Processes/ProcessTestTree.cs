using System.Diagnostics;
using System.Globalization;
using System.Text;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.Processes;

/// <summary>
/// A temporary folder for the WB-049 tests, deleted on dispose, and the path of the fake
/// <c>squad</c> (tests/Workbench.FakeSquad) built next to the test assembly.
/// </summary>
internal sealed class ProcessTestTree : IDisposable
{
    /// <summary>An upper bound for a process to end. Not a delay: nothing waits for it to pass.</summary>
    public static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    public ProcessTestTree()
    {
        // Real path, so results can be compared with what the locator returns (macOS /var is a link).
        Root = RealPath.Resolve(Directory.CreateTempSubdirectory("wb049-").FullName);
    }

    public string Root { get; }

    /// <summary>The fake squad apphost copied next to the test assembly.</summary>
    public static string FakeSquadPath
    {
        get
        {
            var path = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "squad.exe" : "squad");
            return File.Exists(path) ? path : throw new InvalidOperationException($"The fake squad is missing at {path}: build Workbench.sln first.");
        }
    }

    public string Dir(params string[] segments)
    {
        var path = Path.Combine([Root, .. segments]);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Writes a file; on macOS and Linux marks it executable unless told otherwise.</summary>
    public static string WriteFile(string directory, string name, string content, bool executable = true) =>
        WriteBytes(directory, name, Encoding.UTF8.GetBytes(content.ReplaceLineEndings("\n")), executable);

    public static string WriteBytes(string directory, string name, byte[] content, bool executable = true)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllBytes(path, content);
        if (!OperatingSystem.IsWindows())
        {
            var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            if (executable)
            {
                mode |= UnixFileMode.UserExecute;
            }

            File.SetUnixFileMode(path, mode);
        }

        return path;
    }

    /// <summary>A shell script that creates <paramref name="marker"/> when it runs.</summary>
    public static string MarkerScript(string directory, string name, string marker) =>
        WriteFile(directory, name, $"#!/bin/sh\necho planted > '{marker}'\n");

    /// <summary>
    /// True while a process with this id and the fake's name is running. Bounded polling: a killed
    /// process can take a moment to be reaped.
    /// </summary>
    public static async Task<bool> StillRunningAfterBoundAsync(int pid)
    {
        var deadline = DateTime.UtcNow + Bound;
        while (DateTime.UtcNow < deadline)
        {
            if (!IsRunningFakeSquad(pid))
            {
                return false;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), CancellationToken.None);
        }

        return IsRunningFakeSquad(pid);
    }

    /// <summary>Kills a leftover fake squad by id, only if it is still the fake squad. For cleanup after a failure.</summary>
    public static void KillIfFakeSquad(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.ProcessName == "squad" && !process.HasExited)
            {
                process.Kill();
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }
    }

    public static IReadOnlyList<int> ParsePids(byte[] stdout) =>
        [.. Encoding.UTF8.GetString(stdout)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .SelectMany(line => line.Split(' ').Skip(1))
            .Select(value => int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture))
            .Distinct()];

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort; the folder is under the temporary directory.
        }
    }

    private static bool IsRunningFakeSquad(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited && process.ProcessName == "squad";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }
}
