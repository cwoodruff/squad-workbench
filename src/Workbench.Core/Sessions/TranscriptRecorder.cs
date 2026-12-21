using System.Globalization;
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

    // What a journal record keeps of an entry's text and member name when the whole entry is too large.
    private const int RecordCutCharacters = 100_000 / 4;

    private readonly Lock _gate = new();

    private readonly Session _session;

    private readonly ISessionJournalWriter _journal;

    private readonly TranscriptRecorderOptions _options;

    private readonly TranscriptBuffer _buffer;

    private readonly Dictionary<string, TranscriptEntry> _open = new(StringComparer.Ordinal);

    private readonly Dictionary<ApprovalId, bool> _pending = [];

    // Approvals this session knows of whose outcome is not in the journal yet: announced by the
    // adapter (the request is journaled) or only registered with the broker (WB-044, #180).
    private readonly Dictionary<ApprovalId, OpenApproval> _approvals = [];

    // Approvals whose outcome is journaled: a repeat of either event is not journaled again.
    private readonly HashSet<ApprovalId> _settled = [];

    private bool _approvalsClosed;

    private long _approvalOrder;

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
            if (runtimeEvent is PermissionRequested && !recordable)
            {
                // A repeat, or a request already settled: nothing is pending, so nothing is awaited.
                effect = effect with { Status = null };
            }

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
        MemberDispatchStarted started => "Dispatch started. " + DispatchedMember(started.Dispatched) + (string.IsNullOrEmpty(started.Description) ? string.Empty : "\nTask: " + started.Description),
        MemberDispatchFinished finished => (finished.Outcome == MemberDispatchOutcome.Failed ? "Dispatch failed. " : "Dispatch finished. ") + DispatchedMember(finished.Dispatched) + (string.IsNullOrEmpty(finished.Error) ? string.Empty : "\nError: " + finished.Error),
        SessionNotice notice => notice.Kind + (string.IsNullOrEmpty(notice.Detail) ? string.Empty : ": " + notice.Detail),
        SessionFailed failed => "Session failed: " + failed.Reason,
        _ => string.Empty,
    };

    /// <summary>
    /// Who a dispatch is for, as its entry shows it (SEC-10, #196). The model writes the name, so it
    /// carries <see cref="ApprovalText.ReportedNameLabel"/> and is escaped; it ends the line, and
    /// the description or error follows on a line of its own, so the name cannot pass for either.
    /// Without a name the runtime's agent id is shown (escaped too).
    /// </summary>
    private static string DispatchedMember(RuntimeMember dispatched) =>
        string.IsNullOrWhiteSpace(dispatched.Name)
            ? "The agent gave no member name (agent id " + ApprovalText.MakeVisible(dispatched.AgentId) + ")."
            : ApprovalText.ReportedName(dispatched.Name);

    private int OtherPendingApprovals(RuntimeEvent runtimeEvent) =>
        runtimeEvent is PermissionResolved resolved && _pending.ContainsKey(resolved.ApprovalId) ? _pending.Count - 1 : _pending.Count;

    /// <summary>
    /// Notes that the adapter is about to put <paramref name="request"/> to the broker (#180). From
    /// here on the request is journaled, with an outcome, whatever happens to its announcement:
    /// an outcome event that arrives without it journals the request first, and
    /// <see cref="CloseApprovals"/> journals any still open when the session ends. Returns false,
    /// noting nothing, once the approvals are closed: the caller must then not register the request.
    /// <paramref name="created"/> is true when this call made the note (so a failed registration
    /// can take it back with <see cref="ForgetRegistration"/>).
    /// </summary>
    internal bool NoteRegistration(ApprovalRequest request, out bool created)
    {
        ArgumentNullException.ThrowIfNull(request);

        lock (_gate)
        {
            created = false;
            if (_approvalsClosed)
            {
                return false;
            }

            if (_settled.Contains(request.Id))
            {
                return true;
            }

            if (_approvals.TryGetValue(request.Id, out var known))
            {
                known.Request ??= request;
            }
            else
            {
                _approvals[request.Id] = new OpenApproval(_approvalOrder++) { Request = request };
                created = true;
            }

            return true;
        }
    }

    /// <summary>Attaches the broker's task to a noted request, so its outcome is known if the adapter never reports it.</summary>
    internal void NoteRegistered(ApprovalId id, Task<ApprovalResolution> resolution)
    {
        ArgumentNullException.ThrowIfNull(resolution);

        lock (_gate)
        {
            if (_approvals.TryGetValue(id, out var known))
            {
                known.Resolution = resolution;
            }
        }
    }

    /// <summary>Takes back a note made by <see cref="NoteRegistration"/> when the broker refused the request (it was never registered).</summary>
    internal void ForgetRegistration(ApprovalId id)
    {
        lock (_gate)
        {
            if (_approvals.TryGetValue(id, out var known) && !known.RequestJournaled)
            {
                _approvals.Remove(id);
            }
        }
    }

    /// <summary>
    /// Journals every approval still open, called once when the session's journal is about to be
    /// completed, after the pump has applied what was left in the runtime's event stream (#180,
    /// FR-23). A request the adapter never announced is journaled from what was put to the broker.
    /// An outcome the adapter never reported is journaled from the broker's result:
    /// <list type="bullet">
    /// <item><description>Denied, Expired or Cancelled as that denial: the runtime was not allowed.</description></item>
    /// <item><description>No result yet as Cancelled: the session's end cancels it, and the runtime is denied.</description></item>
    /// <item><description>
    /// Allowed as <em>unconfirmed</em>, never as Cancelled or Denied. The adapter allows once it has
    /// published its outcome event (SEC-01), and an allow it could not publish is a denial, so a
    /// missing report alone does not say which the runtime got. The entry says the user allowed it
    /// and that the runtime's outcome is not recorded.
    /// </description></item>
    /// </list>
    /// Afterwards no approval is noted or journaled.
    /// </summary>
    public void CloseApprovals(DateTimeOffset at)
    {
        lock (_gate)
        {
            if (_approvalsClosed)
            {
                return;
            }

            _approvalsClosed = true;
            foreach (var (id, open) in _approvals.OrderBy(pair => pair.Value.Order))
            {
                if (!open.RequestJournaled && open.Request is { } request)
                {
                    Add(TranscriptEntryKind.Approval, Announcement(request), TextOf(Announcement(request)));
                }

                var outcome = Unreported(open.Resolution);
                var resolved = new PermissionResolved { Sequence = -1, Timestamp = at, ApprovalId = id, Outcome = outcome };
                Add(TranscriptEntryKind.Approval, resolved, outcome == ApprovalState.Allowed ? Unconfirmed(id) : TextOf(resolved));
                _settled.Add(id);
            }

            _approvals.Clear();
        }
    }

    /// <summary>The broker's result for an approval whose outcome event never arrived, or Cancelled when it has none.</summary>
    private static ApprovalState Unreported(Task<ApprovalResolution>? resolution) =>
        resolution is { IsCompletedSuccessfully: true, Result: { IsValid: true } result } ? result.State : ApprovalState.Cancelled;

    /// <summary>The entry for an allow whose outcome the adapter never reported: it says what is known and claims nothing else.</summary>
    private static string Unconfirmed(ApprovalId id) =>
        $"Approval {id} unconfirmed: allowed by the user, but the runtime's outcome was not recorded before the session ended.";

    /// <summary>The announcement the adapter would have made for a request it put to the broker.</summary>
    private static PermissionRequested Announcement(ApprovalRequest request) => new()
    {
        Sequence = -1,
        Timestamp = request.RequestedAt,
        ApprovalId = request.Id,
        ToolCallId = request.ToolCallId,
        Kind = request.Kind,
        Request = request,
    };

    /// <summary>
    /// Tracks pending approvals. Returns false for an outcome whose request is unknown, and for a
    /// repeat of an event already journaled: the journal never holds a decision without its request
    /// (WB-044). An outcome for a request that was registered with the broker but never announced
    /// journals that request first (#180).
    /// </summary>
    private bool TrackApprovals(RuntimeEvent runtimeEvent, SessionStatus status)
    {
        switch (runtimeEvent)
        {
            case PermissionRequested requested:
                var id = requested.ApprovalId;
                if (_approvalsClosed || _settled.Contains(id) || (_approvals.TryGetValue(id, out var known) && known.RequestJournaled))
                {
                    return false;
                }

                if (known is null)
                {
                    _approvals[id] = known = new OpenApproval(_approvalOrder++);
                }

                known.RequestJournaled = true;
                if (!PermissionKinds.IsAlwaysDenied(requested.Kind)
                    && status is SessionStatus.Running or SessionStatus.AwaitingApproval or SessionStatus.AwaitingInput
                    && _pending.TryAdd(id, true))
                {
                    _session.AddPendingApproval();
                }

                return true;
            case PermissionResolved resolved:
                if (_pending.Remove(resolved.ApprovalId))
                {
                    _session.ResolvePendingApproval();
                }

                if (_approvalsClosed || !_approvals.Remove(resolved.ApprovalId, out var open))
                {
                    return false;
                }

                _settled.Add(resolved.ApprovalId);
                if (!open.RequestJournaled && open.Request is { } request)
                {
                    Add(TranscriptEntryKind.Approval, Announcement(request), TextOf(Announcement(request)));
                }

                return true;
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

        for (var i = 0; i < request.FileEdits.Count; i++)
        {
            text.Append("\nFile edit ").Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(": ").Append(FileEditPaths(request.FileEdits[i]));
        }

        // The payload's source, whether it was sent and its length, never its text: file contents can
        // hold secrets the redactor cannot know about (spec 2.9).
        // A refused-unseen request carries no payload whether or not the runtime sent one, and no card
        // offered Deny: the title already gives the reason, so the entry says only that nothing was shown.
        if (request.RefusedUnseen)
        {
            text.Append("\nPayload: not shown, the request was refused unseen");
        }
        else if (request.Payload is { } payload)
        {
            text.Append("\nPayload: ").Append(PayloadSourceName(payload.Source)).Append(", ")
                .Append(payload.Length.ToString("N0", CultureInfo.InvariantCulture)).Append(" characters (not recorded)");
        }
        else if (request.IsDenyOnly)
        {
            text.Append("\nPayload: not sent by the runtime, so only Deny was offered");
        }

        if (request.SandboxBypassRequested)
        {
            text.Append('\n').Append(ApprovalText.SandboxBypassWarning);
        }

        return text.ToString();
    }

    /// <summary>A file edit's paths as the card labels them, escaped.</summary>
    private static string FileEditPaths(ApprovalFileEdit edit) => edit.Kind switch
    {
        ApprovalFileEditKind.Creation => "creation of " + ApprovalText.MakeVisible(edit.AfterPath ?? string.Empty),
        ApprovalFileEditKind.Deletion => "deletion of " + ApprovalText.MakeVisible(edit.BeforePath ?? string.Empty),
        ApprovalFileEditKind.Move => "move from " + ApprovalText.MakeVisible(edit.BeforePath ?? string.Empty) + "\n  to " + ApprovalText.MakeVisible(edit.AfterPath ?? string.Empty),
        _ => "change of " + ApprovalText.MakeVisible(edit.AfterPath ?? string.Empty),
    };

    private static string PayloadSourceName(ApprovalPayloadSource source) => source switch
    {
        ApprovalPayloadSource.Diff => "diff",
        ApprovalPayloadSource.NewFileContents => "new file contents",
        ApprovalPayloadSource.FileEdits => "file edits",
        ApprovalPayloadSource.McpArguments => "MCP arguments",
        _ => "unknown source",
    };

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
        var member = runtimeEvent is MemberDispatchStarted or MemberDispatchFinished ? null : MemberNameOf(runtimeEvent.Member);
        var dispatch = runtimeEvent switch
        {
            MemberDispatchStarted started => new TranscriptDispatch(TranscriptDispatchPhase.Started, Bounded(started.Dispatched.Name), Bounded(started.Description)),
            MemberDispatchFinished finished => new TranscriptDispatch(
                finished.Outcome == MemberDispatchOutcome.Failed ? TranscriptDispatchPhase.Failed : TranscriptDispatchPhase.Finished,
                Bounded(finished.Dispatched.Name),
                null),
            _ => null,
        };

        return new TranscriptEntry(_next++, runtimeEvent.Timestamp, kind, text, member, toolCallId) { Dispatch = dispatch };
    }

    /// <summary>
    /// The name of the member whose dispatch produced an event: the name the event carries, or else the
    /// name the dispatch's start gave its agent id (WB-058). Null for the coordinator and while the
    /// dispatch's name is not known, so an entry is never marked with a guess. The model writes the
    /// name and the journal stores it on every entry of that member, so it is redacted and bounded
    /// like entry text (NFR-10).
    /// </summary>
    private string? MemberNameOf(RuntimeMember? member) =>
        member is null ? null : Bounded(member.Name ?? Members.NameOf(member.AgentId));

    private string? Bounded(string? text) => text is null ? null : Prepare(text);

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
            // Redaction escapes can grow a capped text or member name past the record limit; the
            // entry is kept, with both cut.
            _journal.AppendEntry(new TranscriptEntry(entry.Sequence, entry.Time, entry.Kind, CutForRecord(entry.Text), CutForRecord(entry.MemberName), entry.ToolCallId));
        }
    }

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    private static string? CutForRecord(string? text) =>
        text is null || text.Length <= RecordCutCharacters ? text : text[..RecordCutCharacters] + Truncated;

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

    /// <summary>An approval whose outcome is not journaled yet.</summary>
    private sealed class OpenApproval(long order)
    {
        /// <summary>The order the recorder learnt of it, so open approvals are closed oldest first.</summary>
        public long Order { get; } = order;

        /// <summary>What was put to the broker; null when only the announcement is known.</summary>
        public ApprovalRequest? Request { get; set; }

        /// <summary>The broker's task for it, once registered.</summary>
        public Task<ApprovalResolution>? Resolution { get; set; }

        /// <summary>Whether its request entry is in the journal.</summary>
        public bool RequestJournaled { get; set; }
    }
}
