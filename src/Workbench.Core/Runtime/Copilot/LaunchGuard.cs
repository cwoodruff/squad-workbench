using GitHub.Copilot;

namespace Workbench.Core.Runtime.Copilot;

/// <summary>
/// The checks the adapter's <c>ConfigureCopilotClient</c> hook runs on the final
/// <see cref="CopilotClientOptions"/> (SEC-02, ADR-0004). The hook is effectively final: after it
/// returns, Squad.Agents.AI restores only <c>Connection</c> and <c>WorkingDirectory</c>, to values
/// the hook has already seen.
/// </summary>
/// <remarks>
/// Every check compares names only, ignoring case on every platform (Windows environment names are
/// case-insensitive), and never reads, returns or logs a value.
/// </remarks>
internal static class LaunchGuard
{
    /// <summary>
    /// Environment variable names that select another runtime or can open permissions: the two
    /// the SDK reads to replace the bundled runtime, <c>COPILOT_ALLOW_ALL</c> (the runtime's own
    /// allow-all switch, found in runtime 1.0.107's <c>cli-main.js</c>) and <c>NODE_OPTIONS</c>
    /// (the runtime reads it and it can inject code). Recorded in ADR-0004.
    /// </summary>
    public static IReadOnlyList<string> RefusedEnvironmentNames { get; } =
    [
        "COPILOT_CLI_PATH",
        "COPILOT_SDK_DEFAULT_CONNECTION",
        "COPILOT_ALLOW_ALL",
        "NODE_OPTIONS",
    ];

    /// <summary>Flags that open permissions. A connection that carries one is named in the refusal.</summary>
    public static IReadOnlyList<string> PermissionOpeningFlags { get; } =
    [
        "--allow-all",
        "--allow-all-tools",
        "--allow-all-paths",
        "--allow-all-urls",
        "--yolo",
        "--allow-tool",
        "--allow-url",
        "--allow",
        "--add-dir",
    ];

    /// <summary>Throws <see cref="RuntimeStartException"/> naming the cause when the client must not start.</summary>
    public static void Check(CopilotClientOptions client, Func<IEnumerable<string>>? processEnvironmentNames = null)
    {
        ArgumentNullException.ThrowIfNull(client);

        var refusal = Evaluate(client, processEnvironmentNames ?? ProcessEnvironmentNames);
        if (refusal is not null)
        {
            throw new RuntimeStartException("The Copilot runtime was not started (SEC-02): " + refusal + ".");
        }
    }

    /// <summary>The first cause for refusing, or null when the client may start.</summary>
    public static string? Evaluate(CopilotClientOptions client, Func<IEnumerable<string>> processEnvironmentNames)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(processEnvironmentNames);

        if (client.Connection is { } connection)
        {
            var flags = FlagsOf(connection);
            return flags.Count > 0
                ? "the runtime connection carries " + string.Join(", ", flags) + " (permission-opening flag); the adapter starts the bundled runtime only, with a null connection"
                : $"the runtime connection is {connection.GetType().Name}, not null; the adapter starts the bundled runtime only, with a null connection";
        }

        var inEnvironment = Match(processEnvironmentNames());
        if (inEnvironment.Count > 0)
        {
            return string.Join(", ", inEnvironment) + " is set in the process environment";
        }

        var inOptions = Match(client.Environment?.Keys ?? []);
        if (inOptions.Count > 0)
        {
            return string.Join(", ", inOptions) + " is set in CopilotClientOptions.Environment";
        }

        return null;
    }

    private static List<string> Match(IEnumerable<string> names)
    {
        var found = new List<string>();
        foreach (var refused in RefusedEnvironmentNames)
        {
            if (names.Any(name => string.Equals(name, refused, StringComparison.OrdinalIgnoreCase)))
            {
                found.Add(refused);
            }
        }

        return found;
    }

    private static List<string> FlagsOf(RuntimeConnection connection)
    {
        var found = new List<string>();
        if (connection is not ChildProcessRuntimeConnection { Args: { } args })
        {
            return found;
        }

        // The SDK may carry several flags in one escaped string, so each argument is also split on
        // whitespace and stripped of quotes and backslashes before its flag name is compared.
        foreach (var arg in args)
        {
            var tokens = (arg ?? string.Empty).Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var token in tokens)
            {
                var name = token.Trim('"', '\'', '\\').Split('=', 2)[0].Trim('"', '\'', '\\');
                var flag = PermissionOpeningFlags.FirstOrDefault(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase));
                if (flag is not null && !found.Contains(flag))
                {
                    found.Add(flag);
                }
            }
        }

        return found;
    }

    private static IEnumerable<string> ProcessEnvironmentNames() =>
        Environment.GetEnvironmentVariables().Keys.OfType<string>();
}
