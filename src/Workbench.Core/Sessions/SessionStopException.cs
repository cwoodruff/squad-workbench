namespace Workbench.Core.Sessions;

/// <summary>
/// A process of the session was still running after the stop tried to end it. The session stays
/// <see cref="SessionStatus.Stopping"/>, never <see cref="SessionStatus.Stopped"/>, and stop can be called again (WB-026).
/// </summary>
public sealed class SessionStopException : Exception
{
    public SessionStopException()
    {
    }

    public SessionStopException(string message)
        : base(message)
    {
    }

    public SessionStopException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
