using Workbench.Core.Runtime;
using Workbench.Core.Sessions;

namespace Workbench.Cli;

/// <summary>
/// The command-line harness (WB-028, FR-29): a terminal front end on the same session manager the
/// app uses. <c>run &lt;folder&gt; &lt;prompt&gt; [--agent name]</c> starts a session, prints the
/// transcript as it arrives and exits with a code that says how the session ended.
/// </summary>
internal static class CliApp
{
    public const int Completed = 0;

    public const int Failed = 1;

    public const int Stopped = 2;

    public const int Usage = 64;

    private const string UsageText = "usage: workbench run <folder> <prompt> [--agent <name>]";

    /// <summary>Runs the harness. <paramref name="stopRequested"/> is Ctrl+C (or a test standing in for it).</summary>
    public static async Task<int> RunAsync(
        string[] args,
        Func<ISessionRuntime> runtimeFactory,
        SessionManagerSettings settings,
        TextWriter output,
        TextWriter error,
        CancellationToken stopRequested)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(runtimeFactory);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (args is not ["run", var folder, var prompt, .. var rest] || !TryAgent(rest, out var agent))
        {
            await error.WriteLineAsync(UsageText).ConfigureAwait(false);
            return Usage;
        }

        var directory = Path.GetFullPath(folder);
        if (!Directory.Exists(directory))
        {
            await error.WriteLineAsync($"The folder does not exist: {directory}").ConfigureAwait(false);
            return Usage;
        }

        await using var manager = SessionManagerFactory.Create(runtimeFactory(), settings);
        var printer = new Printer(output);
        manager.EntryRecorded += (_, note) => printer.Print(note.Entry);

        SessionInfo started;
        try
        {
            // Not cancelled by Ctrl+C: a stop during start is the manager's job (S3), below.
            started = await manager.StartAsync(
                new StartSessionRequest { WorkingDirectory = directory, Prompt = prompt, Agent = agent },
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            await error.WriteLineAsync($"The session did not start: {exception.Message}").ConfigureAwait(false);
            return Failed;
        }

        await output.WriteLineAsync(Describe(started.Agent)).ConfigureAwait(false);

        using var onStop = stopRequested.Register(() => _ = StopQuietlyAsync(manager, started.Id));
        SessionInfo ended;
        try
        {
            ended = await manager.WaitForEndAsync(started.Id, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            await error.WriteLineAsync($"The session could not be waited for: {exception.Message}").ConfigureAwait(false);
            return Failed;
        }

        printer.EndLine();
        await output.WriteLineAsync($"session {ended.Status}").ConfigureAwait(false);
        return ended.Status switch
        {
            SessionStatus.Completed => Completed,
            SessionStatus.Stopped => Stopped,
            _ => Failed,
        };
    }

    /// <summary>Says which agent runs, and says so plainly when it is not the one asked for.</summary>
    internal static string Describe(AgentResolution? agent)
    {
        if (agent is null)
        {
            return "agent: (not reported)";
        }

        var effective = agent.Effective ?? "(default)";
        return agent.FellBack
            ? $"agent: {effective} (asked for '{agent.Requested}', which the runtime did not provide; fell back)"
            : $"agent: {effective}";
    }

    private static bool TryAgent(string[] rest, out string? agent)
    {
        agent = null;
        switch (rest)
        {
            case []:
                return true;
            case ["--agent", { Length: > 0 } name]:
                agent = name;
                return true;
            default:
                return false;
        }
    }

    private static async Task StopQuietlyAsync(ISessionManager manager, SessionId id)
    {
        try
        {
            await manager.StopAsync(id, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The wait reports the session's own end; a failed stop leaves it Stopping, which is Failed here.
            _ = exception;
        }
    }

    /// <summary>Prints each entry once; a streamed entry prints only the text that is new.</summary>
    private sealed class Printer(TextWriter output)
    {
        private readonly Lock _gate = new();

        private readonly Dictionary<long, int> _printed = [];

        private long? _open;

        public void Print(TranscriptEntry entry)
        {
            lock (_gate)
            {
                if (_printed.TryGetValue(entry.Sequence, out var length))
                {
                    if (_open == entry.Sequence && entry.Text.Length > length)
                    {
                        output.Write(entry.Text.AsSpan(length));
                        _printed[entry.Sequence] = entry.Text.Length;
                    }

                    return;
                }

                EndLine();
                output.Write($"[{entry.Kind}] {entry.Text}");
                _printed[entry.Sequence] = entry.Text.Length;
                if (entry.Kind == TranscriptEntryKind.Assistant)
                {
                    _open = entry.Sequence;
                }
                else
                {
                    output.WriteLine();
                }
            }
        }

        public void EndLine()
        {
            lock (_gate)
            {
                if (_open is not null)
                {
                    output.WriteLine();
                    _open = null;
                }
            }
        }
    }
}
