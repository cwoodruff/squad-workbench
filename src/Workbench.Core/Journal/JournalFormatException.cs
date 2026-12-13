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
