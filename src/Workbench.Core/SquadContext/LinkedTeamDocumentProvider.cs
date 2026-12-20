namespace Workbench.Core.SquadContext;

/// <summary>
/// The product's <see cref="ISquadDocumentProvider"/> as far as linked teams go (WB-055, SEC-08,
/// decision 1f). For a project-local root whose team is linked from outside the project, every
/// document is <see cref="SquadDocumentResult.LinkedTeam"/> and nothing is read; the linked team's
/// documents are read only through the followed root the resolver hands out, and only while that
/// root still names the folder that passed the resolver's checks and still passes them (risk 9).
/// </summary>
internal sealed class LinkedTeamDocumentProvider : ISquadDocumentProvider
{
    private readonly ISquadDocumentProvider _inner;
    private readonly ILinkedRootResolver _resolver;

    public LinkedTeamDocumentProvider(ISquadDocumentProvider inner, ILinkedRootResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(resolver);
        _inner = inner;
        _resolver = resolver;
    }

    /// <summary>The provider this one wraps (for the composition test).</summary>
    internal ISquadDocumentProvider Inner => _inner;

    /// <inheritdoc />
    public async Task<SquadDocumentResult> ReadAsync(SquadRoot root, SquadDocumentRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        // A request malformed by its shape alone names no document anywhere: the inner providers
        // refuse it as before (#53), without asking Squad where the team is (#244).
        if (root.Source == SquadRootSource.ProjectLocal
            && !IsMalformed(request)
            && await _resolver.ResolveAsync(root, ct).ConfigureAwait(false) is SquadRootResolution.Linked linked)
        {
            return new SquadDocumentResult.LinkedTeam(linked.Followed is null ? linked.Explanation : SquadRootResolver.FollowedExplanation);
        }

        // A followed root is checked again at every read: the folder may have been swapped since.
        if (root.Source == SquadRootSource.LinkedFollowed && !_resolver.IsStillFollowable(root))
        {
            return new SquadDocumentResult.LinkedTeam(SquadRootResolver.ChangedExplanation);
        }

        return await _inner.ReadAsync(root, request, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether <paramref name="request"/> is refused by #53 for its shape alone: an unknown kind, a
    /// team document with a member, or a charter or history without a member or with a member id
    /// that is not a plain folder name.
    /// </summary>
    private static bool IsMalformed(SquadDocumentRequest request) => request.Kind switch
    {
        SquadDocumentKind.Charter or SquadDocumentKind.History =>
            string.IsNullOrEmpty(request.MemberId) || !ConfinedFile.IsPlainSegment(request.MemberId),
        SquadDocumentKind.Team or SquadDocumentKind.Decisions or SquadDocumentKind.Routing or SquadDocumentKind.Config =>
            request.MemberId is not null,
        _ => true,
    };
}
