using System.Text;

namespace Workbench.Core.SquadContext;

/// <summary>
/// The <see cref="ISquadDocumentProvider"/> (WB-053): maps a <see cref="SquadDocumentRequest"/> to a
/// fixed file under the squad directory and reads it through <see cref="ConfinedFile"/>.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item><description>The kind picks a fixed file name (SEC-06). A kind outside the list, a member
/// on a team document, or no member on a charter or history is refused as an invalid request.</description></item>
/// <item><description>A member is accepted only when the roster read for the same root lists a
/// member with exactly that id (ordinal). The path is built from the roster's id, which the roster
/// reader has checked against SEC-11.</description></item>
/// <item><description>As a second line, an id that is not a single plain path segment (a separator,
/// a drive or stream colon, <c>.</c> or <c>..</c>, a control character) is refused for confinement
/// before any path is built, so a roster that bypassed SEC-11 still cannot leave the member's folder.</description></item>
/// <item><description><see cref="ConfinedFile"/> resolves every folder and the file with realpath,
/// refuses anything that leaves the accepted root (links and Windows junctions alike), refuses
/// special files without blocking, and checks the opened handle (SEC-07).</description></item>
/// <item><description>At most <see cref="ISquadDocumentProvider.MaxBytes"/> are returned, cut on a
/// UTF-8 character boundary, and flagged when the file was longer (SEC-09). A UTF-8 byte order
/// mark is skipped and invalid UTF-8 becomes U+FFFD.</description></item>
/// </list>
/// </remarks>
internal sealed class SquadDocumentProvider(ISquadRosterReader rosterReader) : ISquadDocumentProvider, ISquadDocumentRequestCheck
{
    /// <summary>The members' folder in the squad directory.</summary>
    public const string AgentsFolder = "agents";

    private readonly ISquadRosterReader _rosterReader = rosterReader ?? throw new ArgumentNullException(nameof(rosterReader));

    /// <inheritdoc />
    public async Task<SquadDocumentResult> ReadAsync(SquadRoot root, SquadDocumentRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        var (refusal, segments) = await ResolveAsync(root, request, ct).ConfigureAwait(false);
        if (refusal is not null)
        {
            return refusal;
        }

        ConfinedRead read;
        try
        {
            read = await ConfinedFile.ReadAsync(root.AcceptedRoot, segments, ISquadDocumentProvider.MaxBytes, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Refuse(SquadDocumentRefusal.Unreadable, "The document could not be read.");
        }

        return read switch
        {
            ConfinedRead.Found found => new SquadDocumentResult.Found(Decode(found.Bytes), found.Truncated),
            ConfinedRead.Absent => SquadDocumentResult.Absent.Instance,
            ConfinedRead.Refused { Reason: ConfinementReason.OutsideRoot } => Refuse(
                SquadDocumentRefusal.OutsideRoot, "The document, or a folder on its path, leads outside the accepted folder, so it was not read."),
            ConfinedRead.Refused { Reason: ConfinementReason.ChangedDuringOpen } => Refuse(
                SquadDocumentRefusal.ChangedDuringOpen, "The document's path changed while it was being opened, so it was not read."),
            ConfinedRead.Refused { Reason: ConfinementReason.NotRegularFile } => Refuse(
                SquadDocumentRefusal.NotRegularFile, "The document is not a regular file, so it was not read."),
            ConfinedRead.Refused => Refuse(
                SquadDocumentRefusal.Unverifiable, "Where the document is could not be confirmed, so it was not read."),
            _ => throw new InvalidOperationException("Unexpected read outcome."),
        };
    }

    /// <inheritdoc />
    public async Task<SquadDocumentResult.Refused?> CheckAsync(SquadRoot root, SquadDocumentRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        return (await ResolveAsync(root, request, ct).ConfigureAwait(false)).Refusal;
    }

    /// <summary>
    /// Every check made before a file is opened (remarks 1 to 3): the kind, the member, the roster
    /// and the plain segment. Either the refusal, or the path segments under the accepted root.
    /// </summary>
    private async Task<(SquadDocumentResult.Refused? Refusal, string[] Segments)> ResolveAsync(SquadRoot root, SquadDocumentRequest request, CancellationToken ct)
    {
        string[] tail;
        switch (request.Kind)
        {
            case SquadDocumentKind.Team or SquadDocumentKind.Decisions or SquadDocumentKind.Routing or SquadDocumentKind.Config:
                if (request.MemberId is not null)
                {
                    return (Refuse(SquadDocumentRefusal.InvalidRequest, "A team document does not belong to a member."), []);
                }

                tail = [TeamFileName(request.Kind)];
                break;

            case SquadDocumentKind.Charter or SquadDocumentKind.History:
                if (string.IsNullOrEmpty(request.MemberId))
                {
                    return (Refuse(SquadDocumentRefusal.InvalidRequest, "A charter or history needs a member."), []);
                }

                var roster = await _rosterReader.ReadAsync(root, ct).ConfigureAwait(false);
                var member = roster.Members.FirstOrDefault(m => string.Equals(m.Id, request.MemberId, StringComparison.Ordinal));
                if (member?.Id is not { } id)
                {
                    return (Refuse(SquadDocumentRefusal.NotOnRoster, "That member is not on the Squad roster, so its documents are not shown."), []);
                }

                if (!IsPlainSegment(id))
                {
                    return (Refuse(SquadDocumentRefusal.OutsideRoot, "That member's id is not a plain folder name, so its folder could leave the Squad directory and was not read."), []);
                }

                tail = [AgentsFolder, id, request.Kind == SquadDocumentKind.Charter ? "charter.md" : "history.md"];
                break;

            default:
                return (Refuse(SquadDocumentRefusal.InvalidRequest, "That is not a Squad document."), []);
        }

        if (!SquadPaths.TryUnderSquadDirectory(root, tail, out var segments))
        {
            return (Refuse(SquadDocumentRefusal.OutsideRoot, "The Squad directory is outside the accepted folder, so nothing was read."), []);
        }

        return (null, segments);
    }

    /// <summary>The file name of a team document.</summary>
    private static string TeamFileName(SquadDocumentKind kind) => kind switch
    {
        SquadDocumentKind.Team => "team.md",
        SquadDocumentKind.Decisions => "decisions.md",
        SquadDocumentKind.Routing => "routing.md",
        _ => "config.json",
    };

    /// <summary>Whether <paramref name="id"/> is one plain file or folder name on every system.</summary>
    private static bool IsPlainSegment(string id) =>
        id is not ("." or "..")
        && id.Length <= 255
        && id.AsSpan().IndexOfAny(['/', '\\', ':']) < 0
        && !id.Any(char.IsControl);

    private static string Decode(byte[] bytes)
    {
        ReadOnlySpan<byte> span = bytes;
        ReadOnlySpan<byte> bom = [0xEF, 0xBB, 0xBF];
        if (span.StartsWith(bom))
        {
            span = span[bom.Length..];
        }

        return Encoding.UTF8.GetString(span);
    }

    private static SquadDocumentResult.Refused Refuse(SquadDocumentRefusal reason, string message) => new(reason, message);
}
