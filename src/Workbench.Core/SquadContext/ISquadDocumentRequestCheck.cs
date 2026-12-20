namespace Workbench.Core.SquadContext;

/// <summary>
/// The checks the local document provider (WB-053) makes before it opens a file, without opening
/// one. The backend-aware provider (WB-054) applies them first, so a request #53 refuses (an
/// invalid request, a member not on the roster, an id that is not a plain folder name) is refused
/// the same way whatever the state backend, and is never labelled as stored on a backend.
/// </summary>
internal interface ISquadDocumentRequestCheck
{
    /// <summary>
    /// The refusal the local provider gives <paramref name="request"/> before reading, or null when
    /// it would go on to read the file. Reads the roster for a charter or history; opens no document.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
    public Task<SquadDocumentResult.Refused?> CheckAsync(SquadRoot root, SquadDocumentRequest request, CancellationToken ct);
}
