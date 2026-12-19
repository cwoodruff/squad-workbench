namespace Workbench.Core.Processes;

/// <summary>
/// Runs the <c>squad</c> command with Squad's bounds: 10 seconds and 1 MiB. The only process
/// surface WB-050 (health) and the doctor consume.
/// </summary>
internal interface ISquadCliRunner
{
    /// <summary>Locates <c>squad</c> and runs it with <paramref name="arguments"/> in <paramref name="workingDirectory"/>.</summary>
    public Task<ProcessRunResult> RunAsync(IReadOnlyList<string> arguments, string workingDirectory, CancellationToken cancellationToken);
}
