using System.Collections;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Workbench.Core.Processes;

/// <summary>
/// Starts a child process without a shell and within bounds (WB-049, SEC-04, SEC-12).
/// </summary>
/// <remarks>
/// <para>
/// <c>UseShellExecute</c> is false, arguments go through <c>ArgumentList</c> only, the executable
/// path must be absolute, and the environment is <see cref="ChildEnvironment.Reduce(System.Collections.IDictionary)"/> of this
/// process's. Standard input is closed at once so the child cannot wait on a terminal.
/// </para>
/// <para>
/// Standard output and standard error are read at the same time, so a child that fills one pipe
/// while the other is being read cannot deadlock, and one cap counts both. On timeout, on too much
/// output and on cancellation the whole tree is ended with <c>Process.Kill(entireProcessTree: true)</c>
/// and the child is waited for. Reading then stops after a short grace period even if a process
/// that escaped the tree still holds a pipe open, so the call always returns.
/// </para>
/// <para>
/// On Windows only an <c>.exe</c> is started; <c>.cmd</c> and <c>.bat</c> files are refused on
/// every system, so no shim can reach <c>cmd.exe</c> even if a caller skips the locator (SEC-05).
/// </para>
/// </remarks>
internal sealed class BoundedProcessRunner : IBoundedProcessRunner
{
    /// <summary>How long to wait for the child to exit after a kill, and for the pipes to close after that.</summary>
    internal static readonly TimeSpan KillGrace = TimeSpan.FromSeconds(5);

    private static readonly string[] RefusedExtensions = [".cmd", ".bat"];

    private readonly Func<IDictionary> _readEnvironment;
    private readonly TimeProvider _time;

    /// <summary>Uses this process's environment and the system clock.</summary>
    public BoundedProcessRunner()
        : this(Environment.GetEnvironmentVariables, TimeProvider.System)
    {
    }

    /// <summary>For tests: the parent environment to reduce, and the clock for the timeout.</summary>
    internal BoundedProcessRunner(Func<IDictionary> readEnvironment, TimeProvider time)
    {
        _readEnvironment = readEnvironment;
        _time = time;
    }

    public async Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Path.IsPathFullyQualified(request.ExecutablePath))
        {
            throw new ArgumentException("The executable path must be absolute; nothing is resolved against PATH or the working directory.", nameof(request));
        }

        if (!Path.IsPathFullyQualified(request.WorkingDirectory))
        {
            throw new ArgumentException("The working directory must be absolute.", nameof(request));
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.Timeout, TimeSpan.Zero, nameof(request));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(request.MaxOutputBytes, nameof(request));
        cancellationToken.ThrowIfCancellationRequested();

        if (IsRefusedExecutable(request.ExecutablePath, OperatingSystem.IsWindows()))
        {
            return ProcessRunResult.NotStarted(
                ProcessOutcome.Unavailable,
                $"{Path.GetFileName(request.ExecutablePath)} is a script shim, not an executable; Workbench does not run shims (SEC-05).");
        }

        if (!File.Exists(request.ExecutablePath))
        {
            return ProcessRunResult.NotStarted(ProcessOutcome.NotFound, $"{Path.GetFileName(request.ExecutablePath)} was not found.");
        }

        var start = new ProcessStartInfo(request.ExecutablePath)
        {
            UseShellExecute = false,
            WorkingDirectory = request.WorkingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var argument in request.Arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment.Clear();
        foreach (var (name, value) in ChildEnvironment.Reduce(_readEnvironment()))
        {
            start.Environment[name] = value;
        }

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException("The process did not start.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            // Not ex.Message: .NET puts the absolute path and working directory in it, and a reason
            // names a file name at most, like the locator's.
            var detail = ex is Win32Exception win32
                ? string.Create(CultureInfo.InvariantCulture, $"system error {win32.NativeErrorCode}")
                : ex.GetType().Name;
            return ProcessRunResult.NotStarted(
                ProcessOutcome.StartFailed,
                $"{Path.GetFileName(request.ExecutablePath)} could not be started ({detail}).");
        }

        using (process)
        {
            return await SuperviseAsync(process, request, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// True for a path the runner refuses to start (SEC-05): a <c>.cmd</c> or <c>.bat</c> on every
    /// system, and on Windows anything that is not an <c>.exe</c> (CreateProcess runs a PE whatever its
    /// extension, and hands <c>.cmd</c> and <c>.bat</c> to <c>cmd.exe</c>).
    /// </summary>
    internal static bool IsRefusedExecutable(string path, bool windows)
    {
        var extension = Path.GetExtension(path);
        return RefusedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
            || (windows && !string.Equals(extension, ".exe", StringComparison.OrdinalIgnoreCase));
    }

    private async Task<ProcessRunResult> SuperviseAsync(Process process, ProcessRunRequest request, CancellationToken cancellationToken)
    {
        process.StandardInput.Close();

        var budget = new OutputBudget(request.MaxOutputBytes);
        var stdout = new MemoryStream();
        var stderr = new MemoryStream();
        var readOut = PumpAsync(process.StandardOutput.BaseStream, stdout, budget);
        var readErr = PumpAsync(process.StandardError.BaseStream, stderr, budget);
        var finished = Task.WhenAll(process.WaitForExitAsync(CancellationToken.None), readOut, readErr);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var timeout = Task.Delay(request.Timeout, _time, stop.Token);
        var first = await Task.WhenAny(finished, budget.Exceeded, timeout).ConfigureAwait(false);
        await stop.CancelAsync().ConfigureAwait(false);

        var name = Path.GetFileNameWithoutExtension(request.ExecutablePath);
        if (first == finished && !budget.IsExceeded)
        {
            var exitCode = process.ExitCode;
            return IsCrash(exitCode)
                ? Result(ProcessOutcome.Crashed, exitCode, stdout, stderr, string.Create(CultureInfo.InvariantCulture, $"{name} ended abnormally (exit code {exitCode})."))
                : Result(ProcessOutcome.Exited, exitCode, stdout, stderr, null);
        }

        // Timed out, too much output, or cancelled: end the whole tree, then stop reading.
        await KillTreeAsync(process, readOut, readErr).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        return budget.IsExceeded
            ? Result(ProcessOutcome.OutputTooLarge, null, stdout, stderr, string.Create(CultureInfo.InvariantCulture, $"{name} wrote more than {request.MaxOutputBytes} bytes of output and was stopped."))
            : Result(ProcessOutcome.TimedOut, null, stdout, stderr, string.Create(CultureInfo.InvariantCulture, $"{name} did not finish within {request.Timeout.TotalSeconds:0.#} seconds and was stopped."));
    }

    private static async Task KillTreeAsync(Process process, Task readOut, Task readErr)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // It exited between the decision and the kill.
        }

        try
        {
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(KillGrace).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The kill was sent; the process object is disposed below either way.
        }

        // A process outside the tree may still hold a pipe; give the readers a bounded chance,
        // then return. Disposing the process closes our ends of the pipes and ends the reads.
        await Task.WhenAny(Task.WhenAll(readOut, readErr), Task.Delay(KillGrace)).ConfigureAwait(false);
    }

    /// <summary>
    /// Copies <paramref name="source"/> into <paramref name="sink"/> until end of file or until the
    /// shared budget is spent. Never throws: a read that fails because the pipe was closed ends it.
    /// </summary>
    private static async Task PumpAsync(Stream source, MemoryStream sink, OutputBudget budget)
    {
        var buffer = new byte[16 * 1024];
        try
        {
            while (!budget.IsExceeded)
            {
                var read = await source.ReadAsync(buffer).ConfigureAwait(false);
                if (read == 0)
                {
                    return;
                }

                var allowed = budget.Take(read);
                lock (sink)
                {
                    sink.Write(buffer, 0, allowed);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The pipe was closed under us after a kill.
        }
    }

    /// <summary>
    /// True for an exit that is a crash: a signal on macOS and Linux (.NET reports 128 plus the
    /// signal number, signals 1 to 31), or an error status on Windows (the high bit set, as with
    /// <c>0xC0000005</c> or an unhandled .NET exception's <c>0xE0434352</c>, or <c>-1</c> from
    /// <c>TerminateProcess</c>).
    /// </summary>
    internal static bool IsCrash(int exitCode) =>
        OperatingSystem.IsWindows() ? exitCode < 0 : exitCode is > 128 and < 160;

    private static ProcessRunResult Result(ProcessOutcome outcome, int? exitCode, MemoryStream stdout, MemoryStream stderr, string? reason)
    {
        byte[] output;
        byte[] error;
        lock (stdout)
        {
            output = stdout.ToArray();
        }

        lock (stderr)
        {
            error = stderr.ToArray();
        }

        return new ProcessRunResult(outcome, exitCode, output, Encoding.UTF8.GetString(error), reason);
    }

    /// <summary>The byte budget shared by both pipes.</summary>
    private sealed class OutputBudget(int limit)
    {
        private readonly TaskCompletionSource _exceeded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private long _used;

        public Task Exceeded => _exceeded.Task;

        public bool IsExceeded => _exceeded.Task.IsCompleted;

        /// <summary>Counts <paramref name="count"/> bytes and returns how many of them fit under the limit.</summary>
        public int Take(int count)
        {
            var after = Interlocked.Add(ref _used, count);
            if (after <= limit)
            {
                return count;
            }

            _exceeded.TrySetResult();
            var before = after - count;
            return (int)Math.Max(0, limit - before);
        }
    }
}
