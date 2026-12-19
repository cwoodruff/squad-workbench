namespace Workbench.Core.Health;

/// <summary>The outcome of running Squad health for a project (WB-050, FR-16).</summary>
/// <param name="Available">True when <c>squad health --json</c> produced a readable report, whatever its checks say.</param>
/// <param name="UnavailableReason">Why there is no report, in plain language; null when <paramref name="Available"/>.</param>
/// <param name="SquadVersion">The Squad CLI version from <c>squad --version</c> (or the report's <c>cliVersion</c>), when it passes the SEC-11 name rule.</param>
/// <param name="OverallPass">The report's top-level status: true for <c>pass</c>, false for <c>fail</c>, null for anything else or no report.</param>
/// <param name="Checks">The checks in report order; empty when there is no report.</param>
/// <param name="Metadata">The report's metadata; null when there is no report.</param>
public sealed record HealthResult(
    bool Available,
    string? UnavailableReason,
    string? SquadVersion,
    bool? OverallPass,
    IReadOnlyList<HealthCheck> Checks,
    HealthMetadata? Metadata)
{
    /// <summary>A result with no report.</summary>
    internal static HealthResult Unavailable(string reason, string? squadVersion = null) =>
        new(false, reason, squadVersion, null, [], null);
}
