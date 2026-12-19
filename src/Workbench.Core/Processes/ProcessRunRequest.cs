namespace Workbench.Core.Processes;

/// <summary>One bounded run of a child process.</summary>
/// <param name="ExecutablePath">Absolute path of the executable. A relative path throws.</param>
/// <param name="Arguments">Passed one by one through <c>ProcessStartInfo.ArgumentList</c>, never as one string.</param>
/// <param name="WorkingDirectory">Absolute path of the child's working directory.</param>
/// <param name="Timeout">How long the child may run before its whole tree is ended.</param>
/// <param name="MaxOutputBytes">The most bytes read from standard output and standard error together.</param>
internal sealed record ProcessRunRequest(
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    TimeSpan Timeout,
    int MaxOutputBytes);
