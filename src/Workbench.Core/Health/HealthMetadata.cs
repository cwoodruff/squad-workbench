namespace Workbench.Core.Health;

/// <summary>
/// What the app takes from a health report's <c>metadata</c> (spec 2.14 "Ask Squad, do not
/// re-implement it").
/// </summary>
/// <param name="StateBackend">The state backend name, kept only when it passes the SEC-11 name rule.</param>
/// <param name="ResolvedTeamRoot">
/// Squad's resolved team root. An untrusted hint from repository-influenced output: consumed only by
/// WB-054 and WB-055, which validate it, and never shown or used as a path anywhere else. Dropped
/// when it holds a control character or is longer than the cap.
/// </param>
/// <param name="ResolvedSquadDir">Squad's resolved squad directory, under the same rules as <paramref name="ResolvedTeamRoot"/>.</param>
public sealed record HealthMetadata(string? StateBackend, string? ResolvedTeamRoot, string? ResolvedSquadDir);
