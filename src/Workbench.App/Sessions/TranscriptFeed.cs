using System.Collections.ObjectModel;
using Workbench.App.Threading;
using Workbench.Core.Sessions;

namespace Workbench.App.Sessions;

/// <summary>
/// The observable transcript of one session (WB-030). Entries are in sequence order, always;
/// a streamed entry whose text grew is replaced in place, and an entry that arrives twice (once
/// in the opening snapshot, once live) is kept once. Only <see cref="SessionFeed"/> writes it,
/// and only on the UI thread.
/// </summary>
internal sealed class TranscriptFeed : IDisposable
{
    private readonly BatchedCollection<TranscriptEntry> _entries = [];
    private readonly int _maxEntries;
    private readonly Action<TranscriptFeed> _onDispose;
    private bool _disposed;

    internal TranscriptFeed(SessionId sessionId, int maxEntries, Action<TranscriptFeed> onDispose)
    {
        SessionId = sessionId;
        _maxEntries = maxEntries;
        _onDispose = onDispose;
        Entries = new ReadOnlyObservableCollection<TranscriptEntry>(_entries);
    }

    public SessionId SessionId { get; }

    /// <summary>The entries, oldest first. Changes only on the UI thread.</summary>
    public ReadOnlyObservableCollection<TranscriptEntry> Entries { get; }

    /// <summary>Stops the feed following the session. The collection keeps what it has.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _onDispose(this);
    }

    /// <summary>Applies entries that arrived, in arrival order. UI thread only.</summary>
    internal void Apply(IReadOnlyList<TranscriptEntry> batch)
    {
        var appends = new List<TranscriptEntry>();

        foreach (var entry in batch)
        {
            var last = appends.Count > 0 ? appends[^1].Sequence : _entries.Count > 0 ? _entries[^1].Sequence : -1;
            if (entry.Sequence > last)
            {
                appends.Add(entry);
            }
            else if (appends.Count > 0 && entry.Sequence == last)
            {
                if (IsNewer(appends[^1], entry))
                {
                    appends[^1] = entry;
                }
            }
            else
            {
                _entries.AddRange(appends);
                appends.Clear();
                Place(entry);
            }
        }

        _entries.AddRange(appends);

        if (_entries.Count > _maxEntries)
        {
            _entries.TrimStart(_entries.Count - _maxEntries);
        }
    }

    /// <summary>
    /// A later copy of an entry replaces the earlier one unless it is a strict prefix of it: a
    /// streamed entry only grows, so a shorter copy is an old one that arrived after a newer
    /// snapshot.
    /// </summary>
    private static bool IsNewer(TranscriptEntry current, TranscriptEntry candidate) =>
        !string.Equals(current.Text, candidate.Text, StringComparison.Ordinal)
        && !(current.Text.Length > candidate.Text.Length && current.Text.StartsWith(candidate.Text, StringComparison.Ordinal));

    private void Place(TranscriptEntry entry)
    {
        var low = 0;
        var high = _entries.Count - 1;
        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            var sequence = _entries[middle].Sequence;
            if (sequence == entry.Sequence)
            {
                if (IsNewer(_entries[middle], entry))
                {
                    _entries[middle] = entry;
                }

                return;
            }

            if (sequence < entry.Sequence)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        _entries.Insert(low, entry);
    }
}
