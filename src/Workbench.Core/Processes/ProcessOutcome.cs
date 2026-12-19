namespace Workbench.Core.Processes;

/// <summary>How a bounded run ended. A non-zero exit code is <see cref="Exited"/>, not a failure.</summary>
internal enum ProcessOutcome
{
    /// <summary>The child exited by itself; <see cref="ProcessRunResult.ExitCode"/> holds its code.</summary>
    Exited,

    /// <summary>The executable does not exist, or <c>squad</c> is not on <c>PATH</c>.</summary>
    NotFound,

    /// <summary>The executable exists but is not started (for example a Windows shim, SEC-05).</summary>
    Unavailable,

    /// <summary>The child ran past its timeout; its tree was ended.</summary>
    TimedOut,

    /// <summary>The child wrote more than the cap; its tree was ended.</summary>
    OutputTooLarge,

    /// <summary>The child ended abnormally (a signal on macOS and Linux, an exception status on Windows).</summary>
    Crashed,

    /// <summary>The operating system refused to start the child.</summary>
    StartFailed,
}
