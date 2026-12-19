namespace Workbench.Core.Processes;

/// <summary>The result of a bounded run.</summary>
/// <param name="Outcome">How the run ended.</param>
/// <param name="ExitCode">The child's exit code when it exited or crashed; otherwise null.</param>
/// <param name="StdOut">Standard output as read, up to the cap.</param>
/// <param name="StdErrText">Standard error as read, up to the cap, decoded as UTF-8.</param>
/// <param name="Reason">A plain-language reason for every outcome other than <see cref="ProcessOutcome.Exited"/>.</param>
internal sealed record ProcessRunResult(
    ProcessOutcome Outcome,
    int? ExitCode,
    byte[] StdOut,
    string StdErrText,
    string? Reason)
{
    /// <summary>A result for a run that never started.</summary>
    public static ProcessRunResult NotStarted(ProcessOutcome outcome, string reason) => new(outcome, null, [], string.Empty, reason);
}
