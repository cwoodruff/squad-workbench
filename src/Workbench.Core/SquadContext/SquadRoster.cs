namespace Workbench.Core.SquadContext;

/// <summary>Which file the roster came from (WB-052, FR-13). The Squad tab labels it.</summary>
public enum RosterSource
{
    /// <summary>Squad's generated Team Capabilities block in <c>.github/agents/squad.agent.md</c>.</summary>
    CapabilitiesBlock,

    /// <summary>The roster tables in <c>.squad/team.md</c>.</summary>
    TeamMd,

    /// <summary>No roster could be read.</summary>
    None,
}

/// <summary>One member of the Squad roster (WB-052).</summary>
/// <param name="DisplayName">The name as written ("Fact Checker", "@copilot"). Plain text only (SEC-10); never a path or an argument.</param>
/// <param name="Role">The role as written, or null when the file gives none.</param>
/// <param name="Authority">The capabilities block's authority as written (for example "review, edit"), or null.</param>
/// <param name="RoutingHints">The capabilities block's routing domains that name this member; empty for <c>team.md</c>.</param>
/// <param name="Id">
/// The member's <c>agents/&lt;id&gt;/</c> directory name, which passed SEC-11. Null when it failed:
/// the member is still listed, but its documents are not available and a warning says so.
/// </param>
public sealed record SquadMember(string DisplayName, string? Role, string? Authority, IReadOnlyList<string> RoutingHints, string? Id);

/// <summary>The Squad roster and where it came from (WB-052, FR-13).</summary>
/// <param name="Source">The file the members came from.</param>
/// <param name="Members">The members, in file order.</param>
/// <param name="Warnings">What was ignored or refused, without the rejected values.</param>
public sealed record SquadRoster(RosterSource Source, IReadOnlyList<SquadMember> Members, IReadOnlyList<SquadWarning> Warnings);

/// <summary>Reads a project's Squad roster (WB-052).</summary>
public interface ISquadRosterReader
{
    /// <summary>
    /// Reads the roster from the Team Capabilities block in <c>.github/agents/squad.agent.md</c>
    /// under <see cref="SquadRoot.ProjectDirectory"/> when it is complete, and otherwise from
    /// <c>team.md</c> in <see cref="SquadRoot.SquadDirectory"/>. Never throws for a file's content
    /// or for a file that cannot be read: those become warnings and, at worst,
    /// <see cref="RosterSource.None"/>.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
    public Task<SquadRoster> ReadAsync(SquadRoot root, CancellationToken ct);
}
