namespace Workbench.Core.SquadContext;

/// <summary>
/// The product's <see cref="ISquadDocumentProvider"/> (WB-054, FR-17, decision 1f): the local
/// provider (WB-053), except that decisions and history are not read from the working tree when
/// the project's state backend is not <c>local</c>.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item><description>Only <see cref="SquadDocumentKind.Decisions"/> and
/// <see cref="SquadDocumentKind.History"/> are mutable state (spec 2.14). Every other request
/// goes to the local provider unchanged, so it is read or refused there.</description></item>
/// <item><description>A decisions or history request is first checked exactly as the local
/// provider checks it (<see cref="ISquadDocumentRequestCheck"/>): an invalid request, a member not
/// listed on the roster with exactly that id (decision 1d) and an id that is not a plain folder
/// name (risk 8) are refused with the local provider's refusal, before the backend is asked and
/// before any label.</description></item>
/// <item><description>The backend is the one Squad reports in <c>squad health --json</c> metadata;
/// when Squad is unavailable or reports none, it is <c>stateBackend</c> in <c>config.json</c>; when
/// that key or file is absent, it is <c>local</c>, Squad's default (spec 2.14 "Ask Squad").</description></item>
/// <item><description>Fail closed: a backend name Squad 2.0 does not define, and a config file that
/// could not be read or was refused, count as not local.</description></item>
/// <item><description>When the backend is not local, the result is
/// <see cref="SquadDocumentResult.StoredOnBackend"/> with the backend's known name, and the
/// working-tree file is never opened. The optional read of the <c>squad-state</c> branch is not
/// implemented (decision, risk 10: a repository's git config can make git run a command), so for
/// <c>orphan</c>, like <c>two-layer</c>, the document is labelled only.</description></item>
/// </list>
/// </remarks>
internal sealed class BackendAwareDocumentProvider : ISquadDocumentProvider
{
    private readonly ISquadDocumentProvider _local;
    private readonly ISquadDocumentRequestCheck _check;
    private readonly ISquadConfigReader _configReader;
    private readonly ISquadStateBackendSource _backendSource;

    public BackendAwareDocumentProvider(ISquadDocumentProvider local, ISquadDocumentRequestCheck check, ISquadConfigReader configReader, ISquadStateBackendSource backendSource)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(configReader);
        ArgumentNullException.ThrowIfNull(backendSource);
        _local = local;
        _check = check;
        _configReader = configReader;
        _backendSource = backendSource;
    }

    /// <inheritdoc />
    public async Task<SquadDocumentResult> ReadAsync(SquadRoot root, SquadDocumentRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        if (request.Kind is not (SquadDocumentKind.Decisions or SquadDocumentKind.History))
        {
            return await _local.ReadAsync(root, request, ct).ConfigureAwait(false);
        }

        if (await _check.CheckAsync(root, request, ct).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var backend = await BackendOfAsync(root, ct).ConfigureAwait(false);
        if (backend == StateBackendKind.Local)
        {
            return await _local.ReadAsync(root, request, ct).ConfigureAwait(false);
        }

        return StoredOn(backend);
    }

    /// <summary>The project's state backend, or null when it could not be determined.</summary>
    private async Task<StateBackendKind?> BackendOfAsync(SquadRoot root, CancellationToken ct)
    {
        string? reported = null;
        try
        {
            reported = await _backendSource.ReadStateBackendAsync(root.ProjectDirectory, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // The health runner was shut down under this call: Squad is unavailable, so use the config.
        }
        catch (ObjectDisposedException)
        {
            // The health runner is already shut down: as above.
        }

        if (reported is not null)
        {
            return StateBackendNames.Parse(reported);
        }

        var config = await _configReader.ReadAsync(root, ct).ConfigureAwait(false);
        return config.Status switch
        {
            ConfigStatus.Read => config.StateBackend ?? StateBackendKind.Local,
            ConfigStatus.Absent => StateBackendKind.Local,

            // Unreadable or refused: the backend is unknown, so the working-tree copy is not trusted.
            _ => null,
        };
    }

    /// <summary>The result for a backend that is not local. The name is a fixed string, never a configured value.</summary>
    private static SquadDocumentResult.StoredOnBackend StoredOn(StateBackendKind? backend) => backend switch
    {
        StateBackendKind.Orphan => new(
            "orphan",
            "Squad keeps this project's decisions and history on the orphan state backend, a git branch. The copy in the working tree can be stale, so it is not shown."),
        StateBackendKind.TwoLayer => new(
            "two-layer",
            "Squad keeps this project's decisions and history on the two-layer state backend, in git refs. The copy in the working tree can be stale, so it is not shown."),
        StateBackendKind.ExternalStub => new(
            "external-stub",
            "Squad keeps this project's decisions and history on the external-stub state backend, outside the working tree. The copy in the working tree can be stale, so it is not shown."),
        StateBackendKind.Other => new(
            "unrecognized",
            "Squad reports a state backend that the Workbench does not recognize, so decisions and history may not be kept in the working tree. The copy there is not shown."),
        _ => new(
            "unknown",
            "The project's Squad configuration could not be read, so its state backend is unknown. The working-tree copy of decisions and history is not shown, because it may be stale."),
    };
}
