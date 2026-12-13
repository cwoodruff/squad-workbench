namespace Workbench.Core.Runtime;

/// <summary>
/// Thrown by <see cref="ISessionRuntime.StartAsync"/> when a session could not be started, or
/// when starting it would break a security requirement. The message is safe to show: it never
/// contains a secret or the value of an environment variable.
/// </summary>
public sealed class RuntimeStartException : Exception
{
    public RuntimeStartException()
    {
    }

    public RuntimeStartException(string message)
        : base(message)
    {
    }

    public RuntimeStartException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
