namespace Workbench.Core.Sessions;

/// <summary>Caps for one session's in-memory transcript (WB-025, NFR-04). The journal keeps everything.</summary>
internal sealed record TranscriptRecorderOptions
{
    /// <summary>The most entries kept in memory.</summary>
    public int MaxBufferedEntries { get; init; } = 2_000;

    /// <summary>The most text characters kept in memory across all buffered entries.</summary>
    public long MaxBufferedCharacters { get; init; } = 2_000_000;

    /// <summary>The longest entry text. Longer text is cut and marked, in memory and in the journal.</summary>
    public int MaxEntryCharacters { get; init; } = 100_000;
}
