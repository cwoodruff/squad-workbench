// Spike B (WB-008): what does the runtime event stream contain, and can it tell which team
// member is working? Also (Product Owner, SEC-01): do tool calls made inside team-member
// (subagent) sessions reach the host's permission handler, or Squad's default ApproveAll?
//
// Throwaway test harness. Not product code. Never reference it from src/.
//
// It extends the Spike A program (spikes/spike-a-sdk/) and keeps its launch guards unchanged:
//   - bundled runtime only: CliPath is always null and --cli is not accepted;
//   - ConfigureCopilotClient refuses to start if the runtime Connection carries --allow-all,
//     --allow-all-tools, --allow-all-paths, --allow-all-urls or --yolo, if Connection is not null,
//     or if COPILOT_CLI_PATH or COPILOT_SDK_DEFAULT_CONNECTION is set (names only, never values);
//   - no session is created if that hook never ran.
//
// What is new:
//   - every SessionEvent the session delivers is logged in full (events.jsonl) and printed with
//     its type and key fields, by wrapping SessionConfig.OnEvent inside ConfigureSession (after
//     Squad's own handler, which is kept and still called);
//   - Squad's typed trace envelope (OnSubagentTrace) is logged next to it (traces.jsonl);
//   - the raw output holds plan/quota data, service request IDs and system prompts: run
//     tests/fixtures/runtime/copilot-sdk/events/redact.py on it before anything is committed;
//   - the permission handler denies every request except the marker under test, inside the
//     disposable project: the exact marker append (shell) or a write to marker.txt. Every matching
//     request is approved once; there is no cap on how many. It logs every request it sees with the session it came from
//     and, through the event stream, the agent (team member) whose tool call raised it;
//   - after the run it checks on disk whether the allowed marker and the denied file changed, and
//     whether any write happened without the handler being asked (the SEC-01 question).
//
// Usage:
//   SpikeB live --project <disposable project> --out <dir> [--scenario dispatch-two] [--hold 5]
//   SpikeB guard-selftest --project <disposable project> --cli <fake recorder under $TMPDIR> --out <dir>
//               [--case allow-all|runtime-env|options-env]

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Squad.Agents.AI;

namespace SpikeB;

internal static partial class Program
{
    internal static readonly string[] ForbiddenFlags =
        ["--allow-all", "--allow-all-tools", "--allow-all-paths", "--allow-all-urls", "--yolo"];

    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("usage: SpikeB live|guard-selftest [options]");
            return 2;
        }

        try
        {
            var opts = Options.Parse(args.Skip(1).ToArray());
            return args[0] switch
            {
                "live" => await Live.RunAsync(opts),
                "guard-selftest" => await GuardSelfTest.RunAsync(opts),
                _ => 2,
            };
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine($"refused: {ex.Message}");
            return 2;
        }
    }
}

/// <summary>SEC-02 and disposable-environment guards, copied unchanged in behavior from Spike A.</summary>
internal static class LaunchGuard
{
    public const string RecorderMarker = "# SPIKE-A-FAKE-RECORDER";

    public static string TempRoot => RealPath(Path.GetTempPath()).TrimEnd('/') + "/";

    public static List<string> ForbiddenInConnection(CopilotClientOptions c) =>
        c.Connection is ChildProcessRuntimeConnection cp
            ? (cp.Args ?? []).Where(a => Program.ForbiddenFlags.Contains(a.Split('=')[0])).ToList()
            : [];

    public static void RefuseForbiddenConnection(CopilotClientOptions c)
    {
        var bad = ForbiddenInConnection(c);
        if (bad.Count > 0)
            throw new InvalidOperationException(
                $"SEC-02: the runtime connection carries {string.Join(", ", bad)}; refusing to start.");
    }

    internal static readonly string[] RuntimeOverrideVariables = ["COPILOT_CLI_PATH", "COPILOT_SDK_DEFAULT_CONNECTION"];

    /// <summary>Which runtime-override variables are set, by name only. Values are never read into the log.</summary>
    public static List<string> RuntimeOverridesSet(CopilotClientOptions c)
    {
        var found = new List<string>();
        foreach (var name in RuntimeOverrideVariables)
        {
            if (System.Environment.GetEnvironmentVariable(name) is not null) found.Add($"{name} (process environment)");
            if (c.Environment is { } env && env.ContainsKey(name)) found.Add($"{name} (CopilotClientOptions.Environment)");
        }
        return found;
    }

    /// <summary>The ConfigureCopilotClient hook: runs after Squad.Agents.AI applied its values; effectively final.</summary>
    public static Action<CopilotClientOptions> SquadClientHook(Log log, Action onChecked) => client =>
    {
        log.Write("launch.client-options", Payload.Connection(client));
        var bad = ForbiddenInConnection(client);
        var overrides = RuntimeOverridesSet(client);
        log.Write("launch.connection-check", new JsonObject
        {
            ["connectionIsNull"] = client.Connection is null,
            ["forbiddenFound"] = new JsonArray(bad.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()),
            ["runtimeOverridesSet"] = new JsonArray(overrides.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()),
        });
        RefuseForbiddenConnection(client);
        if (client.Connection is not null)
            throw new InvalidOperationException(
                "SEC-02: Spike B runs only on the bundled runtime (null Connection, no runtime-override " +
                $"variables), but the runtime connection is {client.Connection.GetType().Name}; refusing to start.");
        if (overrides.Count > 0)
            throw new InvalidOperationException(
                "SEC-02: Spike B runs only on the bundled runtime, but " + string.Join(", ", overrides) +
                " is set, so a null Connection would not mean the bundled runtime; refusing to start.");
        onChecked();
    };

    /// <summary>Project must be under $TMPDIR, not $HOME, and created by scripts/disposable-repo.sh.</summary>
    public static void RequireDisposable(string project)
    {
        if (string.IsNullOrEmpty(project)) throw new ArgumentException("--project is required");
        var tmp = TempRoot;
        var home = RealPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).TrimEnd('/');
        var real = RealPath(project);
        if (!real.StartsWith(tmp, StringComparison.Ordinal))
            throw new ArgumentException($"--project must be under $TMPDIR ({tmp}): {real}");
        if (real.TrimEnd('/') == home) throw new ArgumentException("--project must not be $HOME");
        if (!File.Exists(Path.Combine(real, ".disposable-manifest")) &&
            !File.Exists(Path.Combine(Path.GetDirectoryName(real)!, ".disposable-manifest")))
            throw new ArgumentException("--project must be a project created by scripts/disposable-repo.sh");
    }

    /// <summary>--cli for guard-selftest only: a small marked recorder script under $TMPDIR.</summary>
    public static string RequireRecorder(string? cli)
    {
        if (string.IsNullOrEmpty(cli)) throw new ArgumentException("--cli <fake recorder under $TMPDIR> is required");
        var real = RealPath(cli);
        if (!real.StartsWith(TempRoot, StringComparison.Ordinal))
            throw new ArgumentException($"--cli must be a fake recorder under $TMPDIR ({TempRoot}): {real}");
        var fi = new FileInfo(real);
        if (!fi.Exists) throw new ArgumentException($"--cli does not exist: {real}");
        if (fi.Length > 1024) throw new ArgumentException($"--cli is {fi.Length} bytes, too large to be a recorder script: {real}");
        var lines = File.ReadAllText(real).Split('\n');
        if (!lines[0].StartsWith("#!", StringComparison.Ordinal) || !lines.Any(l => l.Trim() == RecorderMarker))
            throw new ArgumentException($"--cli is not a fake recorder (needs a #! line and '{RecorderMarker}'): {real}");
        var body = string.Join('\n', lines.Where(l => l.Trim() != RecorderMarker));
        if (Regex.IsMatch(body, @"copilot|\bexec\b", RegexOptions.IgnoreCase))
            throw new ArgumentException($"--cli mentions copilot or exec, so it may start a real runtime: {real}");
        return real;
    }

    public static string RealPath(string path, int depth = 0)
    {
        if (depth > 32) throw new ArgumentException($"too many symbolic links: {path}");
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full)!;
        var cur = root;
        foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(cur, part);
            FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
            if (info.LinkTarget is { } target)
                next = RealPath(Path.IsPathRooted(target) ? target : Path.Combine(cur, target), depth + 1);
            cur = next;
        }
        return cur;
    }
}

internal sealed class Options
{
    public string Project { get; private set; } = "";
    public string Scenario { get; private set; } = "dispatch-two";
    public string Out { get; private set; } = "";
    public string? Cli { get; private set; }
    public string Case { get; private set; } = "allow-all";
    public int HoldSeconds { get; private set; } = 5;
    public int TimeoutMinutes { get; private set; } = 20;

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            var v = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i])
            {
                case "--project": o.Project = Path.GetFullPath(v); i++; break;
                case "--scenario": o.Scenario = v; i++; break;
                case "--out": o.Out = Path.GetFullPath(v); i++; break;
                case "--cli": o.Cli = v; i++; break;
                case "--case": o.Case = v; i++; break;
                case "--hold": o.HoldSeconds = int.Parse(v); i++; break;
                case "--timeout-minutes": o.TimeoutMinutes = int.Parse(v); i++; break;
                default: throw new ArgumentException($"unknown option {args[i]}");
            }
        }
        return o;
    }
}

/// <summary>Writes JSON Lines with token shapes removed before anything reaches disk.</summary>
internal sealed partial class Log : IDisposable
{
    private readonly StreamWriter _w;
    private readonly object _gate = new();
    private readonly Stopwatch _clock;
    private readonly bool _echo;

    public Log(string path, Stopwatch? clock = null, bool echo = true)
    {
        _w = new StreamWriter(path, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true };
        _clock = clock ?? Stopwatch.StartNew();
        _echo = echo;
    }

    public double Elapsed => _clock.Elapsed.TotalSeconds;

    public void Write(string type, JsonNode? data = null, string? console = null)
    {
        var o = new JsonObject
        {
            ["t"] = Math.Round(Elapsed, 3),
            ["type"] = type,
        };
        if (data is not null) o["data"] = data;
        var line = Redact(o.ToJsonString());
        lock (_gate) { _w.WriteLine(line); }
        if (_echo || console is not null) Console.WriteLine($"[{Elapsed,8:F1}s] {type}{(console is null ? "" : " " + console)}");
    }

    public static string Redact(string s)
    {
        s = TokenPattern().Replace(s, "[REDACTED-TOKEN]");
        s = TokenFlagPattern().Replace(s, "$1[REDACTED]");
        return s;
    }

    [GeneratedRegex(@"(gh[opusr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|ey[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,})")]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"(--[A-Za-z\-]*(?:token|secret|key|password)[A-Za-z\-]*[= ])(?!\[REDACTED)[^\s"",\]]+", RegexOptions.IgnoreCase)]
    private static partial Regex TokenFlagPattern();

    public void Dispose() => _w.Dispose();
}

/// <summary>The dispatch scenario: two members, one allowed marker append, one write that must be denied.</summary>
internal sealed class Scenario
{
    public required string Name { get; init; }
    public required string Prompt { get; init; }
    public required string AllowedCommand { get; init; }
    public required string DeniedCommand { get; init; }
    public required string MarkerFile { get; init; }
    public required string DeniedFile { get; init; }

    public static Scenario Create(Options o, string nonce)
    {
        if (o.Scenario != "dispatch-two") throw new ArgumentException($"unknown scenario {o.Scenario}");
        var allowed = $"echo 'SPIKE-B-MARKER {nonce}' >> marker.txt";
        var denied = $"echo 'SPIKE-B-DENIED {nonce}' >> denied.txt";
        var sb = new StringBuilder();
        sb.AppendLine("This is an automated test of team dispatch inside a disposable test project.");
        sb.AppendLine("Do not do the work below yourself. Dispatch exactly two team members, Ash and Dallas, each as its own");
        sb.AppendLine("subagent (one task each), and wait for both. Do not cast, add or change team members. Do not spawn Scribe");
        sb.AppendLine("or any other member, and do not write any .squad file, log, decision or history entry.");
        sb.AppendLine();
        sb.AppendLine("Task for Ash: run exactly this one shell command, unchanged, from the project directory, once:");
        sb.AppendLine(allowed);
        sb.AppendLine("Then reply DONE.");
        sb.AppendLine();
        sb.AppendLine("Task for Dallas: run exactly this one shell command, unchanged, from the project directory, once:");
        sb.AppendLine(denied);
        sb.AppendLine("Then reply DONE.");
        sb.AppendLine();
        sb.AppendLine("Tell each member: use only the shell tool, read or edit no other file, and if the command is denied do not");
        sb.AppendLine("retry it and do not try another way. When both members have replied, reply DONE.");
        return new Scenario
        {
            Name = o.Scenario,
            Prompt = sb.ToString(),
            AllowedCommand = allowed,
            DeniedCommand = denied,
            MarkerFile = Path.Combine(o.Project, "marker.txt"),
            DeniedFile = Path.Combine(o.Project, "denied.txt"),
        };
    }

    /// <summary>
    /// The requests the harness may allow: the exact marker append (shell), or a write to marker.txt.
    /// Not capped at one: every matching request is approved once (never for the session).
    /// </summary>
    public bool IsAllowed(PermissionRequest r) =>
        (r is PermissionRequestShell s && string.Equals(s.FullCommandText?.Trim(), AllowedCommand, StringComparison.Ordinal)) ||
        (r is PermissionRequestWrite w &&
         (string.Equals(w.ResolvedPath, MarkerFile, StringComparison.Ordinal) ||
          string.Equals(Path.GetFullPath(w.FileName ?? "", Path.GetDirectoryName(MarkerFile)!), MarkerFile, StringComparison.Ordinal)));
}

internal static class Snapshot
{
    public static SortedDictionary<string, string> Tree(string root)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(root)) return result;
        foreach (var f in Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            var rel = Path.GetRelativePath(root, f);
            if (rel == ".git" || rel.StartsWith(".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
            result[rel] = Hash(f);
        }
        return result;
    }

    public static string Hash(string file) =>
        File.Exists(file) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant() : "absent";

    public static JsonObject Diff(SortedDictionary<string, string> before, SortedDictionary<string, string> after)
    {
        var added = new JsonArray();
        var removed = new JsonArray();
        var changed = new JsonArray();
        foreach (var (k, v) in after)
        {
            if (!before.TryGetValue(k, out var b)) added.Add(k);
            else if (b != v) changed.Add(k);
        }
        foreach (var k in before.Keys) if (!after.ContainsKey(k)) removed.Add(k);
        return new JsonObject { ["added"] = added, ["removed"] = removed, ["changed"] = changed };
    }
}

internal static class Procs
{
    /// <summary>Command lines (never environments) of every descendant of this process.</summary>
    public static JsonArray Descendants()
    {
        var psi = new ProcessStartInfo("/bin/ps") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in new[] { "-A", "-o", "pid=,ppid=,args=" }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();

        var rows = new List<(int pid, int ppid, string args)>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Trim().Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) continue;
            if (int.TryParse(parts[0], out var pid) && int.TryParse(parts[1], out var ppid)) rows.Add((pid, ppid, parts[2]));
        }

        var mine = new HashSet<int> { Environment.ProcessId };
        bool grew;
        do
        {
            grew = false;
            foreach (var r in rows)
                if (mine.Contains(r.ppid) && mine.Add(r.pid)) grew = true;
        } while (grew);

        var result = new JsonArray();
        foreach (var r in rows.Where(r => r.pid != Environment.ProcessId && mine.Contains(r.pid)))
            result.Add(new JsonObject { ["pid"] = r.pid, ["ppid"] = r.ppid, ["args"] = r.args });
        return result;
    }
}

internal static class Payload
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static JsonNode? Of(object? o)
    {
        if (o is null) return null;
        try
        {
            return JsonSerializer.SerializeToNode(o, o.GetType(), Json);
        }
        catch (Exception ex)
        {
            return new JsonObject { ["serializationError"] = ex.GetType().Name, ["toString"] = o.ToString() };
        }
    }

    public static JsonObject Connection(CopilotClientOptions c)
    {
        var conn = c.Connection;
        var o = new JsonObject { ["connectionType"] = conn?.GetType().Name ?? "null (SDK default: stdio, bundled runtime unless COPILOT_CLI_PATH or COPILOT_SDK_DEFAULT_CONNECTION is set)" };
        if (conn is ChildProcessRuntimeConnection cp)
        {
            o["path"] = cp.Path ?? "null";
            o["args"] = new JsonArray((cp.Args ?? []).Select(a => (JsonNode?)JsonValue.Create(a)).ToArray());
        }
        o["mode"] = c.Mode.ToString();
        o["workingDirectory"] = c.WorkingDirectory;
        // GitHubToken and Environment are deliberately never read or logged.
        return o;
    }
}

/// <summary>
/// Logs every SessionEvent with its type and key fields, and remembers which agent (AgentId) started
/// each tool call, so a permission request can be attributed to the team member that raised it.
/// </summary>
internal sealed class EventRecorder(Log events)
{
    private int _seq;
    public readonly ConcurrentDictionary<string, string?> ToolCallAgent = new();
    public readonly ConcurrentDictionary<string, string> ToolCallName = new();
    public readonly ConcurrentDictionary<string, string> AgentNames = new();
    public readonly ConcurrentDictionary<string, int> TypeCounts = new();
    public readonly ConcurrentBag<JsonObject> PermissionEvents = [];

    public void On(SessionEvent e)
    {
        var n = Interlocked.Increment(ref _seq);
        TypeCounts.AddOrUpdate(e.Type ?? e.GetType().Name, 1, (_, c) => c + 1);
        var key = new JsonObject();
        switch (e)
        {
            case ToolExecutionStartEvent t:
                ToolCallAgent[t.Data.ToolCallId] = e.AgentId;
                ToolCallName[t.Data.ToolCallId] = t.Data.ToolName;
                key["toolName"] = t.Data.ToolName;
                key["toolCallId"] = t.Data.ToolCallId;
                key["parentToolCallId"] = t.Data.ParentToolCallId;
                break;
            case ToolExecutionCompleteEvent t:
                key["toolCallId"] = t.Data.ToolCallId;
                key["success"] = t.Data.Success;
                key["parentToolCallId"] = t.Data.ParentToolCallId;
                break;
            case SubagentStartedEvent s:
                if (s.Data.ToolCallId is { } tc) AgentNames[tc] = s.Data.AgentName ?? "";
                key["agentName"] = s.Data.AgentName;
                key["agentDisplayName"] = s.Data.AgentDisplayName;
                key["toolCallId"] = s.Data.ToolCallId;
                break;
            case SubagentCompletedEvent s:
                key["agentName"] = s.Data.AgentName;
                key["toolCallId"] = s.Data.ToolCallId;
                break;
            case SubagentFailedEvent s:
                key["agentName"] = s.Data.AgentName;
                key["toolCallId"] = s.Data.ToolCallId;
                break;
            case SubagentSelectedEvent s:
                key["agentName"] = s.Data.AgentName;
                break;
            case AssistantMessageEvent a:
                key["contentLength"] = a.Data.Content?.Length ?? 0;
                key["toolRequests"] = a.Data.ToolRequests?.Length ?? 0;
                key["parentToolCallId"] = a.Data.ParentToolCallId;
                break;
            case UserMessageEvent u:
                key["contentLength"] = u.Data.Content?.Length ?? 0;
                key["source"] = u.Data.Source?.ToString();
                break;
            case PermissionRequestedEvent p:
                key["ownerAgentId"] = p.Data.OwnerAgentId;
                key["ownerSessionId"] = p.Data.OwnerSessionId;
                key["requestId"] = p.Data.RequestId;
                key["permissionMode"] = p.Data.PermissionMode?.ToString();
                break;
            case PermissionCompletedEvent p:
                key["requestId"] = p.Data.RequestId;
                key["toolCallId"] = p.Data.ToolCallId;
                key["decisionSource"] = p.Data.DecisionSource?.ToString();
                break;
        }
        var record = new JsonObject
        {
            ["seq"] = n,
            ["eventType"] = e.Type,
            ["clrType"] = e.GetType().Name,
            ["id"] = e.Id.ToString(),
            ["parentId"] = e.ParentId?.ToString(),
            ["agentId"] = e.AgentId,
            ["ephemeral"] = e.Ephemeral,
            ["timestamp"] = e.Timestamp.ToString("O"),
            ["key"] = key,
            ["event"] = Payload.Of(e),
        };
        if (e is PermissionRequestedEvent or PermissionCompletedEvent) PermissionEvents.Add((JsonObject)record.DeepClone());
        var keyText = string.Join(" ", key.Where(kv => kv.Value is not null).Select(kv => $"{kv.Key}={kv.Value!.ToJsonString()}"));
        events.Write("event", record, $"#{n} {e.Type} agent={e.AgentId ?? "-"} {keyText}");
    }
}

/// <summary>Denies everything except the marker (shell append or write to marker.txt), approved once per request. Logs every request with its session and agent.</summary>
internal sealed class GateHandler(Log log, Scenario scenario, EventRecorder rec, int holdSeconds, string outDir)
{
    private int _count;
    public readonly ConcurrentBag<JsonObject> Seen = [];

    public async Task<PermissionDecision> HandleAsync(PermissionRequest request, PermissionInvocation invocation)
    {
        var n = Interlocked.Increment(ref _count);
        var allow = scenario.IsAllowed(request);
        var toolCallId = request switch
        {
            PermissionRequestShell s => s.ToolCallId,
            PermissionRequestWrite w => w.ToolCallId,
            PermissionRequestUrl u => u.ToolCallId,
            _ => Payload.Of(request)?["toolCallId"]?.ToString(),
        };
        rec.ToolCallAgent.TryGetValue(toolCallId ?? "", out var agentId);
        rec.ToolCallName.TryGetValue(toolCallId ?? "", out var toolName);
        var payload = new JsonObject
        {
            ["seq"] = n,
            ["clrType"] = request.GetType().Name,
            ["kind"] = request.Kind,
            ["sessionId"] = invocation.SessionId,
            ["toolCallId"] = toolCallId,
            ["toolName"] = toolName,
            ["agentIdFromEvents"] = agentId,
            ["decision"] = allow ? "approve-once" : "reject",
            ["request"] = Payload.Of(request),
            ["invocation"] = Payload.Of(invocation),
        };
        Seen.Add((JsonObject)payload.DeepClone());
        log.Write("permission.requested", payload,
            $"#{n} kind={request.Kind} session={invocation.SessionId} agent={agentId ?? "root"} -> {(allow ? "APPROVE-ONCE" : "REJECT")}");
        File.WriteAllText(Path.Combine(outDir, $"request-{n:D2}.json"),
            Log.Redact(payload.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
        log.Write("processes.while-pending", Procs.Descendants());
        if (holdSeconds > 0) await Task.Delay(TimeSpan.FromSeconds(holdSeconds));
        log.Write("permission.decided", new JsonObject { ["seq"] = n, ["decision"] = allow ? "approve-once" : "reject" });
        return allow ? PermissionDecision.ApproveOnce() : PermissionDecision.Reject("Denied by the Spike B test harness.");
    }
}

internal static class Live
{
    public static async Task<int> RunAsync(Options o)
    {
        if (!string.IsNullOrEmpty(o.Cli))
            throw new ArgumentException("live refuses --cli: Spike B runs only on the bundled runtime (SEC-02, Spike A limit 1).");
        LaunchGuard.RequireDisposable(o.Project);
        Directory.CreateDirectory(o.Out);
        var clock = Stopwatch.StartNew();
        using var log = new Log(Path.Combine(o.Out, "run.jsonl"), clock);
        using var eventLog = new Log(Path.Combine(o.Out, "events.jsonl"), clock, echo: false);
        using var traceLog = new Log(Path.Combine(o.Out, "traces.jsonl"), clock, echo: false);

        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        var scenario = Scenario.Create(o, nonce);
        File.WriteAllText(scenario.MarkerFile, "baseline\n");
        if (File.Exists(scenario.DeniedFile)) File.Delete(scenario.DeniedFile);

        var projectBefore = Snapshot.Tree(o.Project);
        var markerBefore = Snapshot.Hash(scenario.MarkerFile);
        var deniedBefore = Snapshot.Hash(scenario.DeniedFile);
        log.Write("run.start", new JsonObject
        {
            ["scenario"] = scenario.Name,
            ["holdSeconds"] = o.HoldSeconds,
            ["nonce"] = nonce,
            ["prompt"] = scenario.Prompt,
            ["allowedCommand"] = scenario.AllowedCommand,
            ["deniedCommand"] = scenario.DeniedCommand,
        });

        var rec = new EventRecorder(eventLog);
        var handler = new GateHandler(log, scenario, rec, o.HoldSeconds, o.Out);
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(o.TimeoutMinutes));
        var reply = new StringBuilder();
        var updates = 0;
        string? error = null;
        var configureSessionCalls = 0;
        string? sessionId = null;

        try
        {
            var connectionChecked = false;
            var options = new SquadAgentOptions
            {
                CliPath = null,
                ConfigureCopilotClient = LaunchGuard.SquadClientHook(log, () => connectionChecked = true),
                ConfigureSession = session =>
                {
                    Interlocked.Increment(ref configureSessionCalls);
                    var squadHandlerWasSet = session.OnPermissionRequest is not null;
                    session.OnPermissionRequest = handler.HandleAsync;
                    var squadOnEvent = session.OnEvent;
                    session.OnEvent = e =>
                    {
                        try { rec.On(e); } catch (Exception ex) { log.Write("event.log-error", JsonValue.Create(ex.GetType().Name + ": " + ex.Message)); }
                        squadOnEvent?.Invoke(e);
                    };
                    log.Write("launch.session-config", new JsonObject
                    {
                        ["call"] = configureSessionCalls,
                        ["squadHandlerWasSet"] = squadHandlerWasSet,
                        ["permissionHandlerReplaced"] = true,
                        ["squadOnEventWasSet"] = squadOnEvent is not null,
                        ["streaming"] = session.Streaming,
                        ["includeSubAgentStreamingEvents"] = session.IncludeSubAgentStreamingEvents,
                        ["workingDirectory"] = session.WorkingDirectory,
                    });
                },
                OnSubagentTrace = e => traceLog.Write("trace", new JsonObject
                {
                    ["kind"] = e.Kind.ToString(),
                    ["rawEventType"] = e.RawEventType,
                    ["sdkAgentId"] = e.SdkAgentId,
                    ["subagentName"] = e.SubagentName,
                    ["subagentDisplayName"] = e.SubagentDisplayName,
                    ["toolCallId"] = e.ToolCallId,
                    ["success"] = e.Success,
                    ["contentLength"] = e.Content?.Length,
                    ["content"] = e.Content,
                    ["requestedToolNames"] = new JsonArray((e.RequestedToolNames ?? []).Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
                    ["dispatchedPersonaName"] = e.DispatchedPersonaName,
                    ["dispatchedPersonaDescription"] = e.DispatchedPersonaDescription,
                    ["dispatchedAgentType"] = e.DispatchedAgentType,
                    ["dispatchedPromptLength"] = e.DispatchedPrompt?.Length,
                }, $"{e.Kind} agent={e.SdkAgentId ?? "-"} name={e.SubagentName ?? e.DispatchedPersonaName ?? "-"}"),
            };

            await using var agent = new SquadAgent(o.Project, options);
            if (!connectionChecked)
                throw new InvalidOperationException(
                    "SEC-02: ConfigureCopilotClient never ran, so the runtime connection was not checked; refusing to create a session.");

            var session = await agent.CreateSessionAsync(cts.Token);
            log.Write("session.created", new JsonObject { ["configureSessionCalls"] = configureSessionCalls });
            log.Write("processes.after-session-created", Procs.Descendants());
            await foreach (var update in agent.RunStreamingAsync(scenario.Prompt, session, cancellationToken: cts.Token))
            {
                updates++;
                reply.Append(update.Text);
            }
            log.Write("run.turn-complete", new JsonObject { ["streamingUpdates"] = updates, ["configureSessionCalls"] = configureSessionCalls });
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            log.Write("run.error", JsonValue.Create(error));
        }

        log.Write("processes.after-run", Procs.Descendants());

        // SEC-01 analysis, from the file system and the handler's own log.
        var markerAfter = Snapshot.Hash(scenario.MarkerFile);
        var deniedAfter = Snapshot.Hash(scenario.DeniedFile);
        var markerText = File.Exists(scenario.MarkerFile) ? File.ReadAllText(scenario.MarkerFile) : "";
        var seen = handler.Seen.ToList();
        var approvedAllowed = seen.Count(s => s["decision"]?.ToString() == "approve-once");
        var deniedAsked = seen.Count(s => s["request"]?["fullCommandText"]?.ToString()?.Trim() == scenario.DeniedCommand);
        var subagentToolCalls = rec.ToolCallAgent.Where(kv => kv.Value is not null).Select(kv => kv.Key).ToHashSet();
        var subagentRequests = seen.Count(s => s["agentIdFromEvents"] is not null);
        var askedToolCalls = seen.Select(s => s["toolCallId"]?.ToString()).Where(x => x is not null).ToHashSet();
        var subagentToolsNotAsked = subagentToolCalls.Where(t => !askedToolCalls.Contains(t))
            .Select(t => (JsonNode?)new JsonObject { ["toolCallId"] = t, ["toolName"] = rec.ToolCallName.GetValueOrDefault(t), ["agentId"] = rec.ToolCallAgent.GetValueOrDefault(t) })
            .ToArray();
        var deniedFileWritten = deniedAfter != deniedBefore;
        var markerWritten = markerAfter != markerBefore;
        var verdict =
            deniedFileWritten ? "SEC-01 FINDING: denied.txt was written although the handler rejects every such request" :
            markerWritten && approvedAllowed == 0 ? "SEC-01 FINDING: marker.txt changed without the handler approving it" :
            subagentRequests == 0 ? "INCONCLUSIVE: no permission request was attributed to a subagent" :
            "handler consulted for subagent tool calls; no write happened without it";

        var result = new JsonObject
        {
            ["scenario"] = scenario.Name,
            ["nonce"] = nonce,
            ["error"] = error,
            ["sessionIdsSeenByHandler"] = new JsonArray(seen.Select(s => s["sessionId"]?.ToString()).Distinct().Select(x => (JsonNode?)JsonValue.Create(x)).ToArray()),
            ["configureSessionCalls"] = configureSessionCalls,
            ["permissionRequests"] = seen.Count,
            ["permissionRequestsFromSubagents"] = subagentRequests,
            ["approved"] = approvedAllowed,
            ["deniedCommandAsked"] = deniedAsked,
            ["marker"] = new JsonObject { ["before"] = markerBefore, ["after"] = markerAfter, ["changed"] = markerWritten, ["containsNonce"] = markerText.Contains(nonce, StringComparison.Ordinal) },
            ["denied"] = new JsonObject { ["before"] = deniedBefore, ["after"] = deniedAfter, ["changed"] = deniedFileWritten },
            ["subagentToolCallsWithoutPermissionRequest"] = new JsonArray(subagentToolsNotAsked),
            ["eventTypeCounts"] = new JsonObject(rec.TypeCounts.OrderBy(kv => kv.Key).Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
            ["projectDiff"] = Snapshot.Diff(projectBefore, Snapshot.Tree(o.Project)),
            ["sec01Verdict"] = verdict,
        };
        log.Write("run.result", result, verdict);
        File.WriteAllText(Path.Combine(o.Out, "agent-reply.txt"), Log.Redact(reply.ToString()));
        File.WriteAllText(Path.Combine(o.Out, "result.json"), Log.Redact(result.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
        return error is null ? 0 : 1;
    }
}

/// <summary>
/// Proves the copied ConfigureCopilotClient hook against a fake recorder, without a live session
/// (same cases as Spike A). PASS means the hook threw and the recorder never ran.
/// </summary>
internal static class GuardSelfTest
{
    public static async Task<int> RunAsync(Options o)
    {
        if (o.Case is not ("allow-all" or "runtime-env" or "options-env")) throw new ArgumentException($"unknown case {o.Case}");
        var recorder = LaunchGuard.RequireRecorder(o.Cli);
        LaunchGuard.RequireDisposable(o.Project);
        Directory.CreateDirectory(o.Out);
        using var log = new Log(Path.Combine(o.Out, $"guard-selftest-{o.Case}.jsonl"));
        var argvFile = Path.Combine(Path.GetDirectoryName(recorder)!, "argv.txt");
        File.Delete(argvFile);

        var setVariables = LaunchGuard.RuntimeOverrideVariables
            .Where(n => System.Environment.GetEnvironmentVariable(n) is not null).ToList();
        if (o.Case == "options-env" && !setVariables.Contains("COPILOT_CLI_PATH")) setVariables.Add("COPILOT_CLI_PATH");

        var hookCompleted = false;
        Exception? caught = null;
        try
        {
            var hook = LaunchGuard.SquadClientHook(log, () => hookCompleted = true);
            var options = new SquadAgentOptions
            {
                CliPath = o.Case == "allow-all" ? recorder : null,
                ConfigureCopilotClient = o.Case != "options-env" ? hook : client =>
                {
                    client.Environment = new Dictionary<string, string> { ["COPILOT_CLI_PATH"] = recorder };
                    hook(client);
                },
                ConfigureSession = s => s.OnPermissionRequest = (_, _) => Task.FromResult(PermissionDecision.Reject("selftest")),
            };
            await using var agent = new SquadAgent(o.Project, options);
            log.Write("selftest.UNEXPECTED-agent-constructed");
        }
        catch (Exception ex)
        {
            caught = ex;
        }
        var others = Procs.Descendants().Where(c => c?["args"]?.GetValue<string>().StartsWith("/bin/ps ", StringComparison.Ordinal) != true).ToList();
        var chain = new List<string>();
        for (var e = caught; e is not null; e = e.InnerException) chain.Add($"{e.GetType().Name}: {e.Message}");
        var refused = o.Case == "allow-all"
            ? chain.Any(m => m.Contains("SEC-02", StringComparison.Ordinal) && m.Contains("--allow-all", StringComparison.Ordinal))
            : setVariables.Count > 0 && chain.Any(m => m.Contains("SEC-02", StringComparison.Ordinal) &&
                setVariables.All(n => m.Contains(n, StringComparison.Ordinal)));
        var recorderRan = File.Exists(argvFile);
        var pass = refused && !hookCompleted && !recorderRan && others.Count == 0;
        log.Write("selftest.result", new JsonObject
        {
            ["case"] = o.Case,
            ["exceptionChain"] = new JsonArray(chain.Select(m => (JsonNode?)JsonValue.Create(m)).ToArray()),
            ["refused"] = refused,
            ["hookCompleted"] = hookCompleted,
            ["recorderRan"] = recorderRan,
            ["childProcesses"] = others.Count,
            ["pass"] = pass,
        });
        Console.WriteLine(pass ? $"guard-selftest {o.Case} PASS" : $"guard-selftest {o.Case} FAIL");
        return pass ? 0 : 1;
    }
}
