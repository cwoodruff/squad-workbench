namespace Workbench.Core.Processes;

/// <summary>Finds the <c>squad</c> command (WB-049, SEC-04, SEC-05).</summary>
internal interface ISquadCliLocator
{
    /// <summary>
    /// Walks <c>PATH</c> as it is now. Empty, relative and <c>.</c> entries are skipped and the
    /// working directory is never searched. On Windows only a native <c>squad.exe</c> is accepted;
    /// when only a shim exists the result is <see cref="SquadCliStatus.Unavailable"/> with a reason.
    /// </summary>
    public SquadCliLocation Locate();
}
