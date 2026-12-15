namespace Workbench.Core.Sessions;

/// <summary>
/// The newest entries of one session's transcript, held in memory under a cap (WB-025, NFR-04).
/// The journal holds the rest. When an entry would push the buffer over either cap, the oldest
/// entries are dropped first, so the buffer is always a contiguous run that ends at the newest
/// entry. The newest entry is always kept, even when it alone is larger than the character cap.
/// Not thread-safe: the recorder serialises access.
/// </summary>
internal sealed class TranscriptBuffer
{
    private readonly LinkedList<TranscriptEntry> _entries = new();

    private readonly int _maxEntries;

    private readonly long _maxCharacters;

    private long _characters;

    /// <param name="maxEntries">The most entries held. At least 1.</param>
    /// <param name="maxCharacters">The most text characters held in all entries together. At least 1.</param>
    public TranscriptBuffer(int maxEntries, long maxCharacters)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCharacters, 1);

        _maxEntries = maxEntries;
        _maxCharacters = maxCharacters;
    }

    public int Count => _entries.Count;

    public long Characters => _characters;

    /// <summary>How many entries were dropped from the front because of the caps.</summary>
    public long Dropped { get; private set; }

    /// <summary>The sequence of the oldest entry held, or null when the buffer is empty.</summary>
    public long? FirstSequence => _entries.First?.Value.Sequence;

    /// <summary>Adds the newest entry. Its sequence must follow the previous one.</summary>
    public void Add(TranscriptEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (_entries.Last is { } last && entry.Sequence != last.Value.Sequence + 1)
        {
            throw new ArgumentException($"Entry {entry.Sequence} does not follow entry {last.Value.Sequence}.", nameof(entry));
        }

        _entries.AddLast(entry);
        _characters += entry.Text.Length;
        Trim();
    }

    /// <summary>Replaces the text of the entry with this sequence (a streamed entry's later text), if it is still held.</summary>
    public bool Replace(TranscriptEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        for (var node = _entries.Last; node is not null; node = node.Previous)
        {
            if (node.Value.Sequence == entry.Sequence)
            {
                _characters += entry.Text.Length - node.Value.Text.Length;
                node.Value = entry;
                Trim();
                return true;
            }

            if (node.Value.Sequence < entry.Sequence)
            {
                break;
            }
        }

        return false;
    }

    /// <summary>A copy of the held entries, oldest first.</summary>
    public IReadOnlyList<TranscriptEntry> Snapshot() => [.. _entries];

    private void Trim()
    {
        while (_entries.Count > 1 && (_entries.Count > _maxEntries || _characters > _maxCharacters))
        {
            _characters -= _entries.First!.Value.Text.Length;
            _entries.RemoveFirst();
            Dropped++;
        }
    }
}
