namespace Workbench.Core.Runtime;

/// <summary>
/// Which agent a session asked for and which one the runtime actually uses (WB-024, FR-02).
/// </summary>
/// <param name="Requested">The agent that was requested, or null when none was.</param>
/// <param name="Effective">The agent the runtime reported, or null when it reported none.</param>
/// <param name="FellBack">True when an agent was requested and the runtime is using a different one.</param>
public sealed record AgentResolution(string? Requested, string? Effective, bool FellBack)
{
    /// <summary>Builds the resolution from the two names. A request that was not honoured is a fall-back.</summary>
    public static AgentResolution From(string? requested, string? effective) =>
        new(requested, effective, requested is not null && !string.Equals(requested, effective, StringComparison.OrdinalIgnoreCase));
}
