namespace Workbench.Core.SquadContext;

/// <summary>
/// The hosts a Squad project is configured for: <c>clients</c> in the project's own
/// <c>.squad/config.json</c> (WB-057, FR-18). Nothing else from the config is carried, so the
/// untrusted linked-team hints stay with #55 (decision 1b).
/// </summary>
/// <param name="Status">Whether the config was read. Clients are used only when it is <see cref="ConfigStatus.Read"/>.</param>
/// <param name="Clients">
/// The host slugs that pass SEC-11. Null means the key is absent (no hosts warning); an empty list
/// means it is present with no usable slug, which includes <c>"clients": null</c>.
/// </param>
public sealed record SquadClients(ConfigStatus Status, IReadOnlyList<string>? Clients);

/// <summary>
/// Reads the hosts a Squad project is configured for (WB-057). Health-free: it reads only the
/// project's own <c>.squad/config.json</c>, confined to the project folder (SEC-07), and starts no
/// process, resolves no linked team and reads no document (risk 13).
/// </summary>
public interface ISquadClientsReader
{
    /// <summary>
    /// Reads <c>clients</c> from <paramref name="project"/>'s own <c>.squad/config.json</c>, for a
    /// local and a linked team alike. Never throws for the file's content or for a file that cannot
    /// be read: that is reported in <see cref="SquadClients.Status"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The project is not a Squad project.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
    public Task<SquadClients> ReadAsync(ProjectInfo project, CancellationToken ct);
}

/// <summary>
/// The <see cref="ISquadClientsReader"/>: builds the project's local root inside Core and reads the
/// config through <see cref="ISquadConfigReader"/>, keeping only the status and the clients.
/// </summary>
/// <remarks>
/// Its only dependency is <see cref="ISquadConfigReader"/>. A reach pin
/// (<c>SquadClientsReaderTests.TheReaderReachesNoHealthResolverDocumentOrProcess</c>) proves it
/// reaches no health runner, resolver, team-root source, document provider or process start.
/// </remarks>
internal sealed class SquadClientsReader(ISquadConfigReader config) : ISquadClientsReader
{
    /// <inheritdoc />
    public async Task<SquadClients> ReadAsync(ProjectInfo project, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(project);
        ct.ThrowIfCancellationRequested();

        var root = SquadRoot.ForLocalProject(project);
        var read = await config.ReadAsync(root, ct).ConfigureAwait(false);
        return new SquadClients(read.Status, read.Clients);
    }
}
