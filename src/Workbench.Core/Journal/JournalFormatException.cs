namespace Workbench.Core.Journal;

/// <summary>What is wrong with a journal or process record file that cannot be read.</summary>
internal enum JournalProblem
{
    /// <summary>The first record does not name this format: the file is not a journal file of this kind.</summary>
    NotAJournal = 0,

    /// <summary>The file names this format with a version this build does not read.</summary>
    UnsupportedVersion = 1,

    /// <summary>A complete record is not valid: it was not written by a crash, so the file is damaged.</summary>
    Corrupt = 2,

    /// <summary>
    /// A line or the whole file is larger than this build reads (<see cref="JournalFormat.MaxRecordBytes"/>,
    /// <see cref="JournalFormat.MaxJournalBytes"/>, <see cref="ProcessRecordStore.MaxFileBytes"/>).
    /// The writer never produces one, so the file is damaged or was not written by Squad Workbench.
    /// </summary>
    TooLarge = 3,
}

/// <summary>
/// A record that is larger than <see cref="JournalFormat.MaxRecordBytes"/> (or a process record
/// file larger than <see cref="ProcessRecordStore.MaxFileBytes"/>), refused before anything is
/// written, so the journal never holds a line its reader would refuse.
/// </summary>
internal sealed class JournalRecordTooLargeException : ArgumentException
{
    public JournalRecordTooLargeException(long size, long limit)
        : base($"The record is {size} bytes; a journal record may be at most {limit} bytes.")
    {
        Size = size;
        Limit = limit;
    }

    public JournalRecordTooLargeException()
        : base("The record is larger than a journal record may be.")
    {
    }

    public JournalRecordTooLargeException(string message)
        : base(message)
    {
    }

    public JournalRecordTooLargeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>The size of the refused record, in bytes.</summary>
    public long Size { get; }

    /// <summary>The largest size allowed, in bytes.</summary>
    public long Limit { get; }
}

/// <summary>
/// A journal or process record file that cannot be read. The message names the file, the line and
/// the problem, never the content of a record, so it can be logged without transcript text.
/// </summary>
internal sealed class JournalFormatException : Exception
{
    public JournalFormatException(string path, long lineNumber, JournalProblem problem, string message)
        : base($"{path}, line {lineNumber}: {message}")
    {
        Path = path;
        LineNumber = lineNumber;
        Problem = problem;
    }

    public JournalFormatException()
        : this(string.Empty, 0, JournalProblem.Corrupt, "The journal file cannot be read.")
    {
    }

    public JournalFormatException(string message)
        : this(string.Empty, 0, JournalProblem.Corrupt, message)
    {
    }

    public JournalFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
        Path = string.Empty;
        Problem = JournalProblem.Corrupt;
    }

    /// <summary>The file that could not be read.</summary>
    public string Path { get; }

    /// <summary>The 1-based line of the problem; 1 for the header.</summary>
    public long LineNumber { get; }

    public JournalProblem Problem { get; }
}
