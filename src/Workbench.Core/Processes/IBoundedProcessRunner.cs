namespace Workbench.Core.Processes;

/// <summary>Starts a child process safely and within bounds (WB-049, SEC-04, SEC-12).</summary>
internal interface IBoundedProcessRunner
{
    /// <summary>
    /// Starts the child without a shell, from an absolute path, with an argument list and the
    /// environment from <see cref="ChildEnvironment.Reduce(System.Collections.IDictionary)"/>. Reads standard output and standard
    /// error at the same time under one combined cap. On timeout, too much output or cancellation
    /// it ends the whole process tree and waits for the child to exit before it returns (or, on
    /// cancellation, throws <see cref="OperationCanceledException"/>).
    /// </summary>
    /// <exception cref="ArgumentException">The executable path or working directory is not absolute.</exception>
    public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken);
}
