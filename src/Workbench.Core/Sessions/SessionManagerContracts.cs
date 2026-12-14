using Workbench.Core.Approvals;
using Workbench.Core.Runtime;

namespace Workbench.Core.Sessions;

/// <summary>What to start (WB-027).</summary>
public sealed record StartSessionRequest
{
    /// <summary>The folder the session runs in. An absolute path to an existing folder.</summary>
    public required string WorkingDirectory { get; init; }

    /// <summary>The first prompt.</summary>
    public required string Prompt { get; init; }

    /// <summary>The agent to ask the runtime for, or null for the runtime's default.</summary>
    public string? Agent { get; init; }
}

/// <summary>A read-only view of a session at one moment.</summary>
public sealed record SessionInfo(
    SessionId Id,
    SessionStatus Status,
    string WorkingDirectory,
    string Prompt,
    AgentResolution? Agent,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastActivityAt,
    DateTimeOffset? EndedAt,
    ExitReason? ExitReason,
    int PendingApprovals,
    bool NeedsYou);

/// <summary>What happened to a session in the list.</summary>
public enum SessionNotificationKind
{
    Added = 0,
    Changed = 1,
    Removed = 2,
}

/// <summary>A session was added, changed (state, agent or process set) or removed.</summary>
public sealed record SessionNotification(SessionNotificationKind Kind, SessionInfo Session);

/// <summary>A transcript entry was made (or a streamed entry's text grew; the sequence is the same).</summary>
public sealed record SessionEntryNotification(SessionId SessionId, TranscriptEntry Entry);

/// <summary>Starting one more session than the configured limit.</summary>
public sealed class SessionLimitExceededException : Exception
{
    public SessionLimitExceededException()
    {
    }

    public SessionLimitExceededException(string message)
        : base(message)
    {
    }

    public SessionLimitExceededException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public SessionLimitExceededException(int limit)
        : base($"{limit} sessions are already running; that is the limit. Stop one or raise the limit in the settings.")
    {
        Limit = limit;
    }

    public int Limit { get; }
}

/// <summary>
/// The one service that owns every live session (WB-027, spec 2.8): the app and the command-line
/// harness both use it. Every member is safe to call from several threads.
/// </summary>
/// <remarks>
/// Notification events are raised on the thread that caused them, with the session's own lock
/// held for entries: handlers must return quickly and must not call back into the manager.
/// </remarks>
public interface ISessionManager : IAsyncDisposable
{
    public event EventHandler<SessionNotification>? SessionChanged;

    public event EventHandler<SessionEntryNotification>? EntryRecorded;

    /// <summary>
    /// Starts a session and returns once the runtime has started it (state Running). The session is
    /// announced (<see cref="SessionNotificationKind.Added"/>) while it is still Starting, so a stop
    /// can reach it.
    /// </summary>
    /// <exception cref="SessionLimitExceededException">The limit is reached. Nothing was started.</exception>
    /// <exception cref="RuntimeStartException">The runtime could not start the session. The session is listed as Failed.</exception>
    /// <exception cref="OperationCanceledException">The start was cancelled or the session was stopped while Starting.</exception>
    public Task<SessionInfo> StartAsync(StartSessionRequest request, CancellationToken ct);

    public SessionInfo? Find(SessionId id);

    public IReadOnlyList<SessionInfo> List();

    /// <summary>The newest transcript entries of a session, oldest first; the journal has the rest. Null for an unknown session.</summary>
    public IReadOnlyList<TranscriptEntry>? Transcript(SessionId id);

    /// <summary>
    /// Stops a session and ends its whole process tree. Safe twice and during Starting. Returns
    /// once the state is Stopped (or Failed for a stop during Starting).
    /// </summary>
    /// <exception cref="SessionStopException">A process is still running; the session stays Stopping.</exception>
    /// <exception cref="KeyNotFoundException">No such session.</exception>
    public Task StopAsync(SessionId id, CancellationToken ct);

    /// <summary>Stops every session that has not ended.</summary>
    public Task StopAllAsync(CancellationToken ct);

    /// <summary>Waits until the session has ended and its process record is settled. Returns its final view.</summary>
    /// <exception cref="KeyNotFoundException">No such session.</exception>
    public Task<SessionInfo> WaitForEndAsync(SessionId id, CancellationToken ct);

    /// <summary>Removes an ended session from the list.</summary>
    /// <returns>True if it was removed; false if it is unknown or has not ended.</returns>
    public bool Remove(SessionId id);
}

/// <summary>Settings for <see cref="SessionManagerFactory"/>.</summary>
public sealed record SessionManagerSettings
{
    /// <summary>The most sessions that may be running at once.</summary>
    public int SessionLimit { get; init; } = Settings.WorkbenchSettings.DefaultSessionLimit;

    /// <summary>The folder for the journals and process records, or null for the current user's data folder.</summary>
    public string? DataRoot { get; init; }

    /// <summary>
    /// Decides approvals. Null denies every request: the approval UI is a later issue (WB-036), so
    /// the command-line harness never allows anything.
    /// </summary>
    public IApprovalBroker? ApprovalBroker { get; init; }
}
