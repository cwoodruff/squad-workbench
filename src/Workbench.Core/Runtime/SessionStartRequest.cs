using Workbench.Core.Approvals;

namespace Workbench.Core.Runtime;

/// <summary>
/// What <see cref="ISessionRuntime.StartAsync"/> needs to start a session.
/// </summary>
/// <remarks>
/// The approval broker is part of the request, not an optional setting: a session cannot be
/// started without somewhere to put its permission requests, so no adapter can fall back to a
/// runtime's default handler (Squad's default approves everything, ADR-0004).
/// </remarks>
public sealed record SessionStartRequest
{
    /// <summary>The absolute path of the directory the session works in.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>
    /// The broker every permission request of this session is put to. The adapter never
    /// decides a request itself.
    /// </summary>
    public required IApprovalBroker ApprovalBroker { get; init; }

    /// <summary>
    /// The first prompt of the session (WB-024). Required: a session starts by doing something.
    /// It is sent to the runtime as the user's message and is never part of a command line.
    /// </summary>
    public required string Prompt { get; init; }

    /// <summary>
    /// The agent to request, for example the Squad coordinator, or null for the runtime's
    /// default.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Set to a name that fails the SEC-11 pattern (<see cref="RuntimeNames"/>). Such a name
    /// can never reach an adapter as an argument.
    /// </exception>
    public string? Agent
    {
        get;
        init => field = RuntimeNames.EnsureValidOrNull(value, nameof(Agent));
    }

    /// <summary>
    /// The model to request, or null for the runtime's default. Must be null when
    /// <see cref="RuntimeCapabilities.ModelSelection"/> is false.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Set to a name that fails the SEC-11 pattern (<see cref="RuntimeNames"/>).
    /// </exception>
    public string? Model
    {
        get;
        init => field = RuntimeNames.EnsureValidOrNull(value, nameof(Model));
    }
}
