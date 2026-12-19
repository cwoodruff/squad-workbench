namespace Workbench.Core.SquadContext;

/// <summary>The fixed list of Squad documents the Squad tab shows (WB-053, FR-14, SEC-06).</summary>
public enum SquadDocumentKind
{
    /// <summary><c>team.md</c> in the squad directory.</summary>
    Team,

    /// <summary><c>decisions.md</c> in the squad directory.</summary>
    Decisions,

    /// <summary><c>routing.md</c> in the squad directory.</summary>
    Routing,

    /// <summary><c>config.json</c> in the squad directory.</summary>
    Config,

    /// <summary>A member's <c>agents/&lt;id&gt;/charter.md</c>.</summary>
    Charter,

    /// <summary>A member's <c>agents/&lt;id&gt;/history.md</c>.</summary>
    History,
}

/// <summary>
/// A request for one Squad document by name (SEC-06). The core decides which file that is; no part
/// of the request is used as a path. A member is named by its roster id and is accepted only when
/// the parsed roster lists it.
/// </summary>
/// <param name="Kind">Which document.</param>
/// <param name="MemberId">The member's roster id (<see cref="SquadMember.Id"/>) for a charter or history; null otherwise.</param>
public sealed record SquadDocumentRequest(SquadDocumentKind Kind, string? MemberId = null)
{
    /// <summary>A request for a document that belongs to the whole team.</summary>
    public static SquadDocumentRequest For(SquadDocumentKind kind) => new(kind);

    /// <summary>A request for a member's charter.</summary>
    public static SquadDocumentRequest CharterOf(string memberId) => new(SquadDocumentKind.Charter, memberId);

    /// <summary>A request for a member's history.</summary>
    public static SquadDocumentRequest HistoryOf(string memberId) => new(SquadDocumentKind.History, memberId);
}

/// <summary>Why a Squad document was refused (WB-053).</summary>
public enum SquadDocumentRefusal
{
    /// <summary>The request was not one of the fixed documents, or named a member where none belongs (or none where one does).</summary>
    InvalidRequest,

    /// <summary>The member is not on the parsed roster, or has no usable id there.</summary>
    NotOnRoster,

    /// <summary>Confinement (SEC-07): the file, or a folder on its path, resolves outside the accepted root.</summary>
    OutsideRoot,

    /// <summary>Confinement (SEC-07): a link was swapped in between the check and the open.</summary>
    ChangedDuringOpen,

    /// <summary>The file is a directory, FIFO, socket or device.</summary>
    NotRegularFile,

    /// <summary>Where the file is could not be confirmed (a link loop, or the system could not say), so it was not read.</summary>
    Unverifiable,

    /// <summary>The file exists but could not be opened or read.</summary>
    Unreadable,
}

/// <summary>
/// Which outcome a <see cref="SquadDocumentResult"/> is (decision 1d). All five are defined now so
/// the backend-aware provider (#54) and the linked-team resolver (#55) do not change this shape;
/// the local provider (#53) returns only <see cref="Found"/>, <see cref="Absent"/> and <see cref="Refused"/>.
/// </summary>
public enum SquadDocumentStatus
{
    /// <summary>The document was read: <see cref="SquadDocumentResult.Found"/>.</summary>
    Found,

    /// <summary>The document does not exist: <see cref="SquadDocumentResult.Absent"/>.</summary>
    Absent,

    /// <summary>The document was refused: <see cref="SquadDocumentResult.Refused"/>.</summary>
    Refused,

    /// <summary>The document lives in a state backend, not in the working tree: <see cref="SquadDocumentResult.StoredOnBackend"/>.</summary>
    StoredOnBackend,

    /// <summary>The team's state is linked from elsewhere and not followed: <see cref="SquadDocumentResult.LinkedTeam"/>.</summary>
    LinkedTeam,
}

/// <summary>
/// The outcome of <see cref="ISquadDocumentProvider.ReadAsync"/>. The set of outcomes is closed
/// (only the nested records derive from it); <see cref="Status"/> names which one it is.
/// </summary>
public abstract record SquadDocumentResult
{
    private SquadDocumentResult()
    {
    }

    /// <summary>Which outcome this is.</summary>
    public abstract SquadDocumentStatus Status { get; }

    /// <summary>The document was read.</summary>
    /// <param name="Content">Its text, at most <see cref="ISquadDocumentProvider.MaxBytes"/> of UTF-8. Plain text for display only (SEC-10).</param>
    /// <param name="Truncated">Whether the file was longer than the cap and only its start is shown (SEC-09).</param>
    public sealed record Found(string Content, bool Truncated) : SquadDocumentResult
    {
        /// <inheritdoc />
        public override SquadDocumentStatus Status => SquadDocumentStatus.Found;
    }

    /// <summary>The document, or a folder on its path, does not exist.</summary>
    public sealed record Absent : SquadDocumentResult
    {
        /// <summary>The one instance.</summary>
        public static Absent Instance { get; } = new();

        /// <inheritdoc />
        public override SquadDocumentStatus Status => SquadDocumentStatus.Absent;
    }

    /// <summary>The document was refused and nothing in it was read.</summary>
    /// <param name="Reason">Why.</param>
    /// <param name="Message">A plain-text sentence for the user. It never repeats the requested member id or a path.</param>
    public sealed record Refused(SquadDocumentRefusal Reason, string Message) : SquadDocumentResult
    {
        /// <inheritdoc />
        public override SquadDocumentStatus Status => SquadDocumentStatus.Refused;
    }

    /// <summary>
    /// The document is kept in a state backend rather than the working tree, and was not read
    /// (#54, risk 10). The local provider never returns this.
    /// </summary>
    /// <param name="BackendName">The backend's known display name, never a value echoed from configuration. Plain text (SEC-10).</param>
    /// <param name="Explanation">A plain-text sentence for the user. It never contains a path.</param>
    public sealed record StoredOnBackend(string BackendName, string Explanation) : SquadDocumentResult
    {
        /// <inheritdoc />
        public override SquadDocumentStatus Status => SquadDocumentStatus.StoredOnBackend;
    }

    /// <summary>
    /// The team's state is linked from outside the project and is not followed, so nothing was read
    /// (#55, SEC-08). The local provider never returns this.
    /// </summary>
    /// <param name="Explanation">A plain-text sentence for the user that names the setting. It never contains the linked path.</param>
    public sealed record LinkedTeam(string Explanation) : SquadDocumentResult
    {
        /// <inheritdoc />
        public override SquadDocumentStatus Status => SquadDocumentStatus.LinkedTeam;
    }
}

/// <summary>Provides the Squad tab's documents by name (WB-053, FR-14, SEC-06, SEC-07, SEC-09).</summary>
public interface ISquadDocumentProvider
{
    /// <summary>The most bytes of a document returned (SEC-09): 256 KiB.</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>
    /// Reads the requested document under <see cref="SquadRoot.SquadDirectory"/>, confined to
    /// <see cref="SquadRoot.AcceptedRoot"/>. A charter or history is read only for a member the
    /// roster of <paramref name="root"/> lists. Never throws for a file's content or for a file that
    /// cannot be read.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
    public Task<SquadDocumentResult> ReadAsync(SquadRoot root, SquadDocumentRequest request, CancellationToken ct);
}
