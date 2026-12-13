namespace Workbench.Core.SquadContext;

/// <summary>What kind of input <see cref="IProjectDetector"/> ignored.</summary>
internal enum SelectionWarningKind
{
    /// <summary>An agent name failed the SEC-11 pattern.</summary>
    InvalidAgentName,

    /// <summary>A model name failed the SEC-11 pattern.</summary>
    InvalidModelName,

    /// <summary>The project file has a key other than <c>agent</c> and <c>model</c> (SEC-14). It was not read.</summary>
    ProjectFileUnknownKey,

    /// <summary>The project file is not a JSON object of the expected shape. Nothing in it was used.</summary>
    ProjectFileInvalid,

    /// <summary>The project file is larger than the cap. Nothing in it was used.</summary>
    ProjectFileTooLarge,

    /// <summary>The project file is a link or not a regular file. It was not read, and never opened in a way that can block.</summary>
    ProjectFileNotRegular,

    /// <summary>The project file could not be read. Nothing in it was used.</summary>
    ProjectFileUnreadable,
}

/// <summary>
/// Something <see cref="IProjectDetector"/> ignored, with a message for the user. A message never
/// repeats a rejected name or value, which may hold control characters or markup (SEC-10, SEC-11).
/// </summary>
/// <param name="Kind">What was ignored.</param>
/// <param name="Message">A plain-text sentence for the user.</param>
internal sealed record SelectionWarning(SelectionWarningKind Kind, string Message);
