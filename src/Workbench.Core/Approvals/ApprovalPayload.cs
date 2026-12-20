namespace Workbench.Core.Approvals;

/// <summary>Where the payload of a <c>write</c> or <c>mcp</c> request came from (spec 2.11, approval payload rules).</summary>
public enum ApprovalPayloadSource
{
    /// <summary><c>write</c>: the runtime's unified diff, when it is non-empty.</summary>
    Diff = 1,

    /// <summary><c>write</c>: the complete contents of a new file, when the diff is empty.</summary>
    NewFileContents = 2,

    /// <summary><c>write</c>: the content each file edit writes, when neither of the above was sent.</summary>
    FileEdits = 3,

    /// <summary><c>mcp</c>: the tool arguments as JSON text.</summary>
    McpArguments = 4,
}

/// <summary>What a file edit does, from which of its sides the runtime sent (spec 5.2, <c>fileEdits</c>).</summary>
public enum ApprovalFileEditKind
{
    /// <summary>Before and after paths are the same: the file is changed in place.</summary>
    Change = 1,

    /// <summary>No before side: the file is created.</summary>
    Creation = 2,

    /// <summary>No after side: the file is deleted.</summary>
    Deletion = 3,

    /// <summary>Before and after paths differ: the file is moved, possibly changed too.</summary>
    Move = 4,
}

/// <summary>
/// One entry of a <c>write</c> request's file edits: the paths on each side and the content the
/// after side writes. Paths and content are untrusted (SEC-10).
/// </summary>
/// <param name="Kind">What the edit does.</param>
/// <param name="BeforePath">The path read while planning, or null for a creation.</param>
/// <param name="AfterPath">The path written, or null for a deletion.</param>
/// <param name="AfterContent">The complete content written, or null for a deletion. Empty is an empty file.</param>
public sealed record ApprovalFileEdit(ApprovalFileEditKind Kind, string? BeforePath, string? AfterPath, string? AfterContent);

/// <summary>
/// One part of a payload. A diff, new file contents or MCP arguments are one part with no edit; file
/// edits are one part per edit, carrying the edit so the card can say what it is. Text is raw and
/// untrusted: it is escaped for display, never here.
/// </summary>
/// <param name="Text">The raw text, or null when the part writes nothing (a deletion).</param>
/// <param name="Edit">The file edit this part is the content of, or null.</param>
public sealed record ApprovalPayloadPart(string? Text, ApprovalFileEdit? Edit = null);

/// <summary>
/// What a <c>write</c> or <c>mcp</c> request writes or sends (spec 2.9, Approval; 2.11, approval payload
/// rules). Only sent payloads exist: a request whose runtime sent none has no payload and can only be
/// denied (<see cref="ApprovalRequest.IsDenyOnly"/>).
/// </summary>
public sealed record ApprovalPayload
{
    /// <summary>
    /// A payload up to this many characters is shown whole; a longer one is shown cut, with "Show all",
    /// and "Allow once" waits until it has been shown whole (spec 2.11).
    /// </summary>
    public const int PreviewLength = 2000;

    /// <summary>
    /// A payload longer than this is refused unseen and denied (spec 2.11, the SEC-09 figure of 256 KB).
    /// </summary>
    public const int Ceiling = 262_144;

    /// <summary>Where the payload came from. The card names it.</summary>
    public required ApprovalPayloadSource Source { get; init; }

    /// <summary>The parts, in order. Never empty.</summary>
    public required IReadOnlyList<ApprovalPayloadPart> Parts { get; init; }

    /// <summary>
    /// The length of the raw text of every part, in UTF-16 code units before escaping: the count the
    /// preview, the cut marker and the ceiling use (spec 2.11).
    /// </summary>
    public long Length => Parts.Sum(part => (long)(part.Text?.Length ?? 0));

    /// <summary>True when the payload is longer than <see cref="PreviewLength"/>, so the card shows it cut first.</summary>
    public bool IsCut => Length > PreviewLength;
}
