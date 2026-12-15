using System.Text;
using Workbench.Core.Approvals;
using Workbench.Core.Diagnostics;
using Workbench.Core.Journal;
using Workbench.Core.Runtime;

namespace Workbench.Core.Sessions;

/// <summary>
/// Turns one session's runtime events into transcript entries and state changes (WB-025, spec 2.9,
/// FR-04): it numbers entries 0, 1, 2 ... with no gap, keeps the newest in a bounded
/// <see cref="TranscriptBuffer"/>, appends every final entry and every state change to the
/// journal, and applies the state change <see cref="RuntimeEventMap"/> prescribes to the
/// <see cref="Session"/>. An event of a type the map does not know becomes a system entry; it
/// never fails the session. Thread-safe: <see cref="Apply"/> calls are serialised.
/// </summary>
/// <remarks>
/// A streamed assistant message gets its sequence number at its first partial event and keeps it;
/// the journal gets the entry once, with its final text. If the session ends first, the text so far
/// is journaled. Text is redacted by <see cref="SecretRedactor"/> before it is stored.
/// </remarks>
internal sealed class TranscriptRecorder
{
    private const string Truncated = " [truncated]";

    private readonly Lock _gate = new();

    private readonly Session _session;

    private readonly ISessionJournalWriter _journal;

    private readonly TranscriptRecorderOptions _options;

    private readonly TranscriptBuffer _buffer;

    private readonly Dictionary<string, TranscriptEntry> _open = new(StringComparer.Ordinal);

    private readonly Dictionary<ApprovalId, bool> _pending = [];

    // Approvals whose request is in the journal and whose outcome is not yet (WB-044).
    private readonly HashSet<ApprovalId> _requested = [];

    private long _next;

    public TranscriptRecorder(Session session, ISessionJournalWriter journal, TranscriptRecorderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(journal);

        _session = session;
        _journal = journal;
        _options = options ?? new TranscriptRecorderOptions();
        _buffer = new TranscriptBuffer(_options.MaxBufferedEntries, _options.MaxBufferedCharacters);
    }

    /// <summary>Raised for each entry as it is made, and again for a streamed entry whose text grew. Called under the recorder's lock: keep handlers short.</summary>
    public event EventHandler<TranscriptEntry>? EntryRecorded;

    /// <summary>Attributes approvals to team members from the events this recorder has applied (WB-036).</summary>
    public MemberAttributor Members { get; } = new();

    /// <summary>How many entries have been made.</summary>
    public long EntryCount
    {
        get
        {
            lock (_gate)
            {
                return _next;
            }
        }
    }

    /// <summary>The newest entries, oldest first.</summary>
    public IReadOnlyList<TranscriptEntry> Snapshot()
    {
        lock (_gate)
        {
            return _buffer.Snapshot();
        }
    }

    /// <summary>How many entries the buffer dropped; they are in the journal.</summary>
    public long DroppedFromBuffer
    {
        get
        {
            lock (_gate)
            {
                return _buffer.Dropped;
            }
        }
    }

    /// <summary>Records what the user typed (the first prompt, later input) as a User entry and returns it.</summary>
    public TranscriptEntry AddUserEntry(string text, DateTimeOffset time)
    {
        ArgumentNullException.ThrowIfNull(text);

        lock (_gate)
        {
            var entry = new TranscriptEntry(_next++, time, TranscriptEntryKind.User, Prepare(text));
            _buffer.Add(entry);
            Journal(entry);
            EntryRecorded?.Invoke(this, entry);
            return entry;
        }
    }

    /// <summary>Reads <paramref name="events"/> to the end, applying each. A stream that throws fails the session; it is not rethrown.</summary>
    public async Task PumpAsync(IAsyncEnumerable<RuntimeEvent> events, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(events);

        try
        {
            await foreach (var runtimeEvent in events.WithCancellation(ct).ConfigureAwait(false))
            {
                Apply(runtimeEvent);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Apply(new SessionFailed
            {
                Sequence = -1,
                Timestamp = DateTimeOffset.UtcNow,
                Reason = $"The runtime's event stream failed ({exception.GetType().Name}).",
            });
        }
    }

    /// <summary>Records one event. Returns the entries it made or changed (empty when it made none).</summary>
    public IReadOnlyList<TranscriptEntry> Apply(RuntimeEvent runtimeEvent)
    {
        ArgumentNullException.ThrowIfNull(runtimeEvent);

        lock (_gate)
        {
            Members.Observe(runtimeEvent);

            if (!RuntimeEventMap.Effects.ContainsKey(runtimeEvent.GetType()))
            {
                return [Add(TranscriptEntryKind.System, runtimeEvent, $"The runtime sent an event this version does not show ({runtimeEvent.GetType().Name}).")];
            }

            var produced = new List<TranscriptEntry>();
            var status = _session.Status;
            var others = OtherPendingApprovals(runtimeEvent);
            var effect = RuntimeEventMap.EffectOf(runtimeEvent, status, others);

            var recordable = TrackApprovals(runtimeEvent, status);

            if (runtimeEvent is AssistantText text)
            {
                produced.Add(ApplyText(text));
            }
            else if (effect.Entry is { } kind && recordable)
            {
                produced.Add(Add(kind, runtimeEvent, TextOf(runtimeEvent)));
            }

            if (effect.Status is { } next)
            {
                if (next is SessionStatus.Completed or SessionStatus.Failed)
                {
                    FlushOpenEntries();
                }

                Move(next, runtimeEvent);
            }

            _session.RecordActivity();
            return produced;
        }
    }

    /// <summary>
    /// Records the user's follow-up input and moves an AwaitingInput session to Running, as one
    /// step under the recorder's lock so that two sends cannot both be accepted and no runtime
    /// event can come between the entry and the move (WB-038). Returns false, changing nothing,
    /// when the session is not awaiting input.
    /// </summary>
    public bool TryRecordInput(string text, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(text);

        lock (_gate)
        {
            if (_session.Status != SessionStatus.AwaitingInput)
            {
                return false;
            }

            var entry = new TranscriptEntry(_next++, at, TranscriptEntryKind.User, Prepare(text));
            _buffer.Add(entry);
            Journal(entry);
            EntryRecorded?.Invoke(this, entry);
            Move(SessionStatus.Running, null);
            _session.RecordActivity();
            return true;
        }
    }

    /// <summary>
    /// Puts a session back to AwaitingInput after the runtime refused input that
    /// <see cref="TryRecordInput"/> had accepted. Does nothing if the session has moved on.
    /// </summary>
    public void UndoInputMove()
    {
        lock (_gate)
        {
            if (_session.Status == SessionStatus.Running)
            {
                Move(SessionStatus.AwaitingInput, null);
            }
        }
    }

    private static string TextOf(RuntimeEvent runtimeEvent) => runtimeEvent switch
    {
        ToolCallStarted started => string.IsNullOrEmpty(started.Arguments) ? started.ToolName : $"{started.ToolName} {started.Arguments}",
        ToolCallFinished finished => (finished.Succeeded ? "Succeeded" : "Failed") + (string.IsNullOrEmpty(finished.Result) ? string.Empty : ": " + finished.Result),
        PermissionRequested requested => ApprovalRequestText(requested),
        PermissionResolved resolved => $"Approval {resolved.ApprovalId} {resolved.Outcome.ToString().ToLowerInvariant()}.",
        MemberDispatchStarted started => $"Dispatched {started.Dispatched.Name ?? started.Dispatched.AgentId}" + (string.IsNullOrEmpty(started.Description) ? string.Empty : ": " + started.Description),
        MemberDispatchFinished finished => $"{finished.Dispatched.Name ?? finished.Dispatched.AgentId} " + (finished.Outcome == MemberDispatchOutcome.Failed ? "failed" : "finished") + (string.IsNullOrEmpty(finished.Error) ? string.Empty : ": " + finished.Error),
        SessionNotice notice => notice.Kind + (string.IsNullOrEmpty(notice.Detail) ? string.Empty : ": " + notice.Detail),
        SessionFailed failed => "Session failed: " + failed.Reason,
        _ => string.Empty,
    };

    private int OtherPendingApprovals(RuntimeEvent runtimeEvent) =>
        runtimeEvent is PermissionResolved resolved && _pending.ContainsKey(resolved.ApprovalId) ? _pending.Count - 1 : _pending.Count;

    /// <summary>
    /// Tracks pending approvals. Returns false for an outcome whose request was never recorded:
    /// the journal never holds a decision without its request (WB-044).
    /// </summary>
    private bool TrackApprovals(RuntimeEvent runtimeEvent, SessionStatus status)
    {
        switch (runtimeEvent)
        {
            case PermissionRequested requested:
                _requested.Add(requested.ApprovalId);
                if (!PermissionKinds.IsAlwaysDenied(requested.Kind)
                    && status is SessionStatus.Running or SessionStatus.AwaitingApproval or SessionStatus.AwaitingInput
                    && _pending.TryAdd(requested.ApprovalId, true))
                {
                    _session.AddPendingApproval();
                }

                return true;
            case PermissionResolved resolved:
                if (_pending.Remove(resolved.ApprovalId))
                {
                    _session.ResolvePendingApproval();
                }

                return _requested.Remove(resolved.ApprovalId);
            default:
                return true;
        }
    }

    /// <summary>
    /// The entry text of a request: the approval id (which its outcome entry repeats), the kind and
    /// title, then the literal command and the paths and URLs as the card shows them. Control
    /// characters are visible; secrets are redacted afterwards like any entry (SEC-11).
    /// </summary>
    private static string ApprovalRequestText(PermissionRequested requested)
    {
        var text = new StringBuilder($"Approval {requested.ApprovalId} requested: {requested.Kind}");
        if (requested.Request is not { } request)
        {
            return text.ToString();
        }

        text.Append(" - ").Append(ApprovalText.MakeVisible(request.Title));
        text.Append("\nCommand: ").Append(request.CommandDisplay ?? "(not supplied by the runtime)");
        if (request.Paths.Count > 0)
        {
            text.Append("\nPaths: ").AppendJoin(", ", request.Paths.Select(ApprovalText.MakeVisible));
        }

        if (request.Urls.Count > 0)
        {
            text.Append("\nURLs: ").AppendJoin(", ", request.Urls.Select(ApprovalText.MakeVisible));
        }

        return text.ToString();
    }

    private TranscriptEntry ApplyText(AssistantText text)
    {
        var body = Prepare(text.Text);
        var key = text.MessageId + "|" + text.Member?.AgentId;

        if (_open.TryGetValue(key, out var open))
        {
            var updated = open with { Text = body };
            if (text.IsFinal)
            {
                _open.Remove(key);
                Journal(updated);
            }
            else
            {
                _open[key] = updated;
            }

            _buffer.Replace(updated);
            EntryRecorded?.Invoke(this, updated);
            return updated;
        }

        var entry = Make(TranscriptEntryKind.Assistant, text, body);
        _buffer.Add(entry);
        if (text.IsFinal)
        {
            Journal(entry);
        }
        else
        {
            _open[key] = entry;
        }

        EntryRecorded?.Invoke(this, entry);
        return entry;
    }

    private TranscriptEntry Add(TranscriptEntryKind kind, RuntimeEvent runtimeEvent, string text)
    {
        var entry = Make(kind, runtimeEvent, Prepare(text));
        _buffer.Add(entry);
        Journal(entry);
        EntryRecorded?.Invoke(this, entry);
        return entry;
    }

    private TranscriptEntry Make(TranscriptEntryKind kind, RuntimeEvent runtimeEvent, string text)
    {
        var toolCallId = runtimeEvent switch
        {
            ToolCallStarted started => started.ToolCallId,
            ToolCallFinished finished => finished.ToolCallId,
            MemberDispatchStarted started => started.ToolCallId,
            MemberDispatchFinished finished => finished.ToolCallId,
            PermissionRequested requested => requested.ToolCallId,
            _ => null,
        };
        var member = runtimeEvent is MemberDispatchStarted or MemberDispatchFinished ? null : runtimeEvent.Member?.Name;

        return new TranscriptEntry(_next++, runtimeEvent.Timestamp, kind, text, member, toolCallId);
    }

    private string Prepare(string text)
    {
        var redacted = SecretRedactor.RedactText(text);
        return redacted.Length <= _options.MaxEntryCharacters
            ? redacted
            : string.Concat(redacted.AsSpan(0, _options.MaxEntryCharacters), Truncated);
    }

    private void FlushOpenEntries()
    {
        foreach (var entry in _open.Values.OrderBy(entry => entry.Sequence))
        {
            Journal(entry);
        }

        _open.Clear();
    }

    private void Journal(TranscriptEntry entry)
    {
        try
        {
            _journal.AppendEntry(entry);
        }
        catch (JournalRecordTooLargeException)
        {
            // Redaction escapes can grow a capped text past the record limit; the entry is kept, cut.
            _journal.AppendEntry(entry with { Text = entry.Text[..Math.Min(entry.Text.Length, 100_000 / 4)] + Truncated });
        }
    }

    private void Move(SessionStatus next, RuntimeEvent? runtimeEvent)
    {
        var from = _session.Status;
        ExitReason? exit = next switch
        {
            SessionStatus.Completed => ExitReason.Completed,
            SessionStatus.Failed => from == SessionStatus.Starting ? ExitReason.StartFailed : ExitReason.RuntimeFailed,
            _ => null,
        };
        var reason = runtimeEvent is SessionFailed failed ? failed.Reason : null;

        _journal.AppendState(_session.TransitionTo(next, exit, reason));
    }
}
