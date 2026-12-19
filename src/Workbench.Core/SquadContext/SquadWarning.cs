namespace Workbench.Core.SquadContext;

/// <summary>What kind of problem a <see cref="SquadWarning"/> reports.</summary>
public enum SquadWarningKind
{
    /// <summary>An agent, model or host name failed the SEC-11 pattern and was neither shown nor used.</summary>
    InvalidName,

    /// <summary>A file could not be read or parsed. Nothing in it was used.</summary>
    Unreadable,

    /// <summary>A file was refused (SEC-07): it, or a folder on its path, leaves the accepted root, or it is not a regular file.</summary>
    Refused,

    /// <summary>A document was longer than its cap and only its start is shown (SEC-09).</summary>
    Truncated,

    /// <summary>The team is linked from elsewhere, and is not followed without the user's setting (SEC-08).</summary>
    LinkedTeam,
}

/// <summary>
/// Something the Squad tab readers ignored or refused, with a plain-text sentence for the user.
/// A message never repeats a rejected name, value or path, which may hold control characters or
/// markup (SEC-10, SEC-11).
/// </summary>
/// <param name="Kind">What went wrong.</param>
/// <param name="Message">A plain-text sentence for the user.</param>
public sealed record SquadWarning(SquadWarningKind Kind, string Message);
