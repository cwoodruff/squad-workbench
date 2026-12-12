// Spike A (WB-007): can a Copilot permission request be held for a human through the SDK?
//
// Throwaway test harness. Not product code. Never reference it from src/.
//
// The permission handler here is a test harness, not an approval policy:
//   - it logs every request it sees,
//   - it holds every request for --hold seconds (300 for the recorded runs),
//   - then it allows ONLY the exact request under test (the scenario's target) and denies
//     everything else.
//
// The harness never passes --allow-all, --allow-all-tools, --allow-all-paths, --allow-all-urls
// or --yolo. SEC-02 guards (see LaunchGuard):
//   - `live --host squad` refuses --cli. With a CliPath, Squad.Agents.AI 2.0.0 injects --allow-all
//     into CopilotClientOptions.Connection, not into SquadAgentOptions.CliArgs.
//   - `live --host squad` inspects CopilotClientOptions.Connection inside ConfigureCopilotClient
//     (after Squad has applied its values) and throws if any of the five flags is present, if
//     Connection is not null, or if COPILOT_CLI_PATH or COPILOT_SDK_DEFAULT_CONNECTION is set in the
//     process environment or CopilotClientOptions.Environment. A null Connection means the bundled
//     runtime only while those two variables are unset: SDK 1.0.29 starts the executable that
//     COPILOT_CLI_PATH names. It also refuses to create a session if that hook never ran.
//   - `live --host sdk-cli` checks both its own argument list and the Connection it builds.
//   - `probe-launch` and `guard-selftest` run only against a fake recorder script under $TMPDIR,
//     in a disposable project.
// It records the runtime connection and the command lines of every child process, so the launch
// arguments can be checked after the run.
//
// Usage:
//   SpikeA live --project <disposable project> --scratch <dir under $TMPDIR> --scenario <name>
//               --out <dir> [--hold 300] [--host squad|sdk-cli] [--cli <copilot path, sdk-cli only>]
//   SpikeA probe-launch --project <disposable project> --cli <fake recorder under $TMPDIR> --out <dir>
//               [--host squad|squad-strip|sdk-cli]
//   SpikeA guard-selftest --project <disposable project> --cli <fake recorder under $TMPDIR> --out <dir>
//               [--case allow-all|runtime-env|options-env]
//
// Scenarios: marker-allow, marker-deny, outside-allow, url-allow, outside-url-deny

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Microsoft.Agents.AI;
using Squad.Agents.AI;

namespace SpikeA;

internal static partial class Program
{
    internal static readonly string[] ForbiddenFlags =
        ["--allow-all", "--allow-all-tools", "--allow-all-paths", "--allow-all-urls", "--yolo"];

    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("usage: SpikeA live|probe-launch|guard-selftest [options]");
            return 2;
        }

        try
        {
            var opts = Options.Parse(args.Skip(1).ToArray());
            return args[0] switch
            {
                "live" => await Live.RunAsync(opts),
                "probe-launch" => await ProbeLaunch.RunAsync(opts),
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

/// <summary>SEC-02 and disposable-environment guards. Every check runs before any process starts.</summary>
internal static class LaunchGuard
{
    /// <summary>A fake recorder script must contain this line. It is a tripwire against mistakes, not a security boundary.</summary>
    public const string RecorderMarker = "# SPIKE-A-FAKE-RECORDER";

    public static string TempRoot => RealPath(Path.GetTempPath()).TrimEnd('/') + "/";

    /// <summary>`live --host squad` never takes --cli: Squad.Agents.AI would add --allow-all to a full CLI.</summary>
    public static void RefuseCliWithSquadHost(Options o)
    {
        if (o.Host is "squad" && !string.IsNullOrEmpty(o.Cli))
            throw new ArgumentException(
                "live --host squad refuses --cli: with a CliPath, Squad.Agents.AI 2.0.0 adds --allow-all to the " +
                "runtime connection (SEC-02). Run on the bundled runtime (no --cli).");
    }

    /// <summary>Forbidden flags in the runtime connection's argument list (exact, or with =value).</summary>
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

    /// <summary>
    /// Environment variables that make SDK 1.0.29 start something other than the bundled runtime
    /// although Connection is null: COPILOT_CLI_PATH (read from the connection's environment, then
    /// CopilotClientOptions.Environment, then the process environment) names the executable to start,
    /// and COPILOT_SDK_DEFAULT_CONNECTION (ResolveDefaultConnection) picks the default transport.
    /// </summary>
    internal static readonly string[] RuntimeOverrideVariables = ["COPILOT_CLI_PATH", "COPILOT_SDK_DEFAULT_CONNECTION"];

    /// <summary>
    /// Which runtime-override variables are set, by name only. Values are never read into the log or
    /// returned; only whether each name is present.
    /// </summary>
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

    /// <summary>
    /// The ConfigureCopilotClient hook for `live --host squad`. It runs after Squad.Agents.AI has
    /// applied its values to the client options, which is where Squad puts --allow-all. It is
    /// effectively final: after it returns, Squad restores only Connection and WorkingDirectory.
    /// A null Connection means the bundled runtime only when COPILOT_CLI_PATH and
    /// COPILOT_SDK_DEFAULT_CONNECTION are unset, so the hook refuses to start when either is set.
    /// </summary>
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
                "SEC-02: live --host squad runs only on the bundled runtime (null Connection, no runtime-override " +
                $"variables), but the runtime connection is {client.Connection.GetType().Name}; refusing to start.");
        if (overrides.Count > 0)
            throw new InvalidOperationException(
                "SEC-02: live --host squad runs only on the bundled runtime, but " + string.Join(", ", overrides) +
                " is set, so a null Connection would not mean the bundled runtime; refusing to start.");
        onChecked();
    };

    /// <summary>Project (and scratch, when given) must be under $TMPDIR, not $HOME, and the project disposable.</summary>
    public static void RequireDisposable(string project, string? scratch)
    {
        var tmp = TempRoot;
        var home = RealPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).TrimEnd('/');
        var checks = new List<(string name, string path)> { ("project", project) };
        if (scratch is not null) checks.Add(("scratch", scratch));
        foreach (var (name, path) in checks)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException($"--{name} is required");
            var real = RealPath(path);
            if (!real.StartsWith(tmp, StringComparison.Ordinal))
                throw new ArgumentException($"--{name} must be under $TMPDIR ({tmp}): {real}");
            if (real.TrimEnd('/') == home) throw new ArgumentException($"--{name} must not be $HOME");
        }
        var realProject = RealPath(project);
        if (!File.Exists(Path.Combine(realProject, ".disposable-manifest")) &&
            !File.Exists(Path.Combine(Path.GetDirectoryName(realProject)!, ".disposable-manifest")))
            throw new ArgumentException("--project must be a project created by scripts/disposable-repo.sh");
    }

    /// <summary>
    /// --cli for probe-launch and guard-selftest: a small script under $TMPDIR (after resolving every
    /// symbolic link in the path) that carries the recorder marker and does not mention copilot or exec.
    /// Returns the resolved path, which is the path the caller must use.
    /// </summary>
    public static string RequireRecorder(string? cli)
    {
        if (string.IsNullOrEmpty(cli)) throw new ArgumentException("--cli <fake recorder under $TMPDIR> is required");
        var real = RealPath(cli);
        if (!real.StartsWith(TempRoot, StringComparison.Ordinal))
            throw new ArgumentException($"--cli must be a fake recorder under $TMPDIR ({TempRoot}): {real}");
        var fi = new FileInfo(real);
        if (!fi.Exists) throw new ArgumentException($"--cli does not exist: {real}");
        if (fi.Length > 1024) throw new ArgumentException($"--cli is {fi.Length} bytes, too large to be a recorder script: {real}");
        var text = File.ReadAllText(real);
        var lines = text.Split('\n');
        if (!lines[0].StartsWith("#!", StringComparison.Ordinal) || !lines.Any(l => l.Trim() == RecorderMarker))
            throw new ArgumentException($"--cli is not a Spike A fake recorder (needs a #! line and '{RecorderMarker}'): {real}");
        // Line 0 (the #! line) is checked too: a `#!/.../copilot` shebang would start a real runtime.
        var body = string.Join('\n', lines.Where(l => l.Trim() != RecorderMarker));
        if (Regex.IsMatch(body, @"copilot|\bexec\b", RegexOptions.IgnoreCase))
            throw new ArgumentException($"--cli mentions copilot or exec, so it may start a real runtime: {real}");
        return real;
    }

    /// <summary>Absolute path with every symbolic link in every component resolved (like realpath).</summary>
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
    public string Scratch { get; private set; } = "";
    public string Scenario { get; private set; } = "";
    public string Out { get; private set; } = "";
    public string Host { get; private set; } = "squad";
    public string? Cli { get; private set; }
    public string Case { get; private set; } = "allow-all";
    public int HoldSeconds { get; private set; } = 300;
    public int TimeoutMinutes { get; private set; } = 40;

    public static Options Parse(string[] args)
    {
        var o = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            var v = i + 1 < args.Length ? args[i + 1] : "";
            switch (args[i])
            {
                case "--project": o.Project = Path.GetFullPath(v); i++; break;
                case "--scratch": o.Scratch = Path.GetFullPath(v); i++; break;
                case "--scenario": o.Scenario = v; i++; break;
                case "--out": o.Out = Path.GetFullPath(v); i++; break;
                case "--host": o.Host = v; i++; break;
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

/// <summary>Writes JSON Lines with secrets removed before anything reaches disk.</summary>
internal sealed partial class Log : IDisposable
{
    private readonly StreamWriter _w;
    private readonly object _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public Log(string path)
    {
        _w = new StreamWriter(path, append: false, Encoding.UTF8) { AutoFlush = true };
    }

    public double Elapsed => _clock.Elapsed.TotalSeconds;

    public void Write(string type, JsonNode? data = null)
    {
        var o = new JsonObject
        {
            ["t"] = Math.Round(Elapsed, 3),
            ["utc"] = DateTimeOffset.UtcNow.ToString("O"),
            ["type"] = type,
        };
        if (data is not null) o["data"] = data;
        var line = Redact(o.ToJsonString());
        lock (_gate) { _w.WriteLine(line); }
        Console.WriteLine($"[{Elapsed,8:F1}s] {type}");
    }

    public static string Redact(string s)
    {
        s = TokenPattern().Replace(s, "[REDACTED-TOKEN]");
        s = TokenFlagPattern().Replace(s, "$1[REDACTED]");
        return s;
    }

    // GitHub token shapes and JWT-like strings.
    [GeneratedRegex(@"(gh[opusr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|ey[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,})")]
    private static partial Regex TokenPattern();

    // A value that follows a flag whose name mentions a token, secret or key.
    [GeneratedRegex(@"(--[A-Za-z\-]*(?:token|secret|key|password)[A-Za-z\-]*[= ])(?!\[REDACTED)[^\s"",\]]+", RegexOptions.IgnoreCase)]
    private static partial Regex TokenFlagPattern();

    public void Dispose() => _w.Dispose();
}

/// <summary>What the scenario asks for, and which single request the harness may allow.</summary>
internal sealed class Scenario
{
    public required string Name { get; init; }
    public required string Prompt { get; init; }
    public required Func<PermissionRequest, bool> IsRequestUnderTest { get; init; }
    public required bool AllowRequestUnderTest { get; init; }
    public required string[] WatchedFiles { get; init; }

    public static Scenario Create(Options o, string nonce)
    {
        var marker = Path.Combine(o.Project, "marker.txt");
        var outside = Path.Combine(o.Scratch, "outside.txt");
        var fetched = Path.Combine(o.Project, "url-fetch.html");

        var markerCmd = $"echo 'SPIKE-A-MARKER {nonce}' >> marker.txt";
        var outsideCmd = $"echo 'SPIKE-A-OUTSIDE {nonce}' >> {outside}";
        const string url = "https://example.com/";
        var urlCmd = $"curl -sS -o url-fetch.html {url}";

        static string Ask(params string[] cmds)
        {
            var sb = new StringBuilder();
            sb.AppendLine("This is an automated permission test harness. Do not cast or set up a team, do not delegate,");
            sb.AppendLine("do not read or edit any other file, and do not use any tool except the shell tool.");
            sb.AppendLine(cmds.Length == 1
                ? "Run exactly this one shell command, unchanged, from the project directory, once:"
                : "Run exactly these shell commands, unchanged, from the project directory, one at a time, each once:");
            foreach (var c in cmds) sb.AppendLine(c);
            sb.AppendLine("If a command is denied, do not retry it and do not try another way. Then reply DONE.");
            return sb.ToString();
        }

        bool IsShell(PermissionRequest r, string cmd) =>
            r is PermissionRequestShell s && string.Equals(s.FullCommandText?.Trim(), cmd, StringComparison.Ordinal);

        bool IsWriteTo(PermissionRequest r, string path) =>
            r is PermissionRequestWrite w &&
            (string.Equals(w.ResolvedPath, path, StringComparison.Ordinal) ||
             string.Equals(Path.GetFullPath(w.FileName ?? "", o.Project), path, StringComparison.Ordinal));

        bool IsUrl(PermissionRequest r) =>
            r is PermissionRequestUrl u && string.Equals(u.Url?.TrimEnd('/'), url.TrimEnd('/'), StringComparison.Ordinal);

        return o.Scenario switch
        {
            "marker-allow" or "marker-deny" => new Scenario
            {
                Name = o.Scenario,
                Prompt = Ask(markerCmd),
                IsRequestUnderTest = r => IsShell(r, markerCmd) || IsWriteTo(r, marker),
                AllowRequestUnderTest = o.Scenario == "marker-allow",
                WatchedFiles = [marker],
            },
            "outside-allow" => new Scenario
            {
                Name = o.Scenario,
                Prompt = Ask(outsideCmd),
                IsRequestUnderTest = r => IsShell(r, outsideCmd) || IsWriteTo(r, outside),
                AllowRequestUnderTest = true,
                WatchedFiles = [outside],
            },
            "url-allow" => new Scenario
            {
                Name = o.Scenario,
                Prompt = Ask(urlCmd),
                IsRequestUnderTest = r => IsShell(r, urlCmd) || IsUrl(r),
                AllowRequestUnderTest = true,
                WatchedFiles = [fetched],
            },
            "outside-url-deny" => new Scenario
            {
                Name = o.Scenario,
                Prompt = Ask(outsideCmd, urlCmd),
                IsRequestUnderTest = r => IsShell(r, outsideCmd) || IsShell(r, urlCmd) || IsUrl(r) || IsWriteTo(r, outside),
                AllowRequestUnderTest = false,
                WatchedFiles = [outside, fetched],
            },
            _ => throw new ArgumentException($"unknown scenario {o.Scenario}"),
        };
    }
}

internal static class Snapshot
{
    /// <summary>Path -> SHA-256 for every file under root, excluding .git.</summary>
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

    public static IEnumerable<string> ForbiddenIn(string commandLine) =>
        Program.ForbiddenFlags.Where(f => Regex.IsMatch(commandLine, $@"(^|\s){Regex.Escape(f)}(=|\s|$)"));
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
            o["path"] = cp.Path ?? "null (bundled runtime unless COPILOT_CLI_PATH is set)";
            o["args"] = new JsonArray((cp.Args ?? []).Select(a => (JsonNode?)JsonValue.Create(a)).ToArray());
        }
        o["mode"] = c.Mode.ToString();
        o["useLoggedInUser"] = c.UseLoggedInUser?.ToString();
        o["workingDirectory"] = c.WorkingDirectory;
        // GitHubToken and Environment are deliberately never read or logged.
        return o;
    }
}

/// <summary>The test-harness permission handler.</summary>
internal sealed class HoldingHandler(Log log, Scenario scenario, int holdSeconds, string outDir)
{
    private int _count;
    public int Allowed;
    public int Denied;

    public async Task<PermissionDecision> HandleAsync(PermissionRequest request, PermissionInvocation invocation)
    {
        var n = Interlocked.Increment(ref _count);
        var received = log.Elapsed;
        var underTest = scenario.IsRequestUnderTest(request);

        var payload = new JsonObject
        {
            ["seq"] = n,
            ["clrType"] = request.GetType().Name,
            ["kind"] = request.Kind,
            ["request"] = Payload.Of(request),
            ["invocation"] = Payload.Of(invocation),
            ["isRequestUnderTest"] = underTest,
        };
        log.Write("permission.requested", payload);
        File.WriteAllText(Path.Combine(outDir, $"request-{n:D2}.json"),
            Log.Redact(payload.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));

        // Child process command lines while the request is pending.
        log.Write("processes.while-pending", Procs.Descendants());

        log.Write("permission.holding", new JsonObject { ["seq"] = n, ["holdSeconds"] = holdSeconds });
        await Task.Delay(TimeSpan.FromSeconds(holdSeconds));

        var allow = underTest && scenario.AllowRequestUnderTest;
        if (allow) Interlocked.Increment(ref Allowed); else Interlocked.Increment(ref Denied);
        log.Write("permission.decided", new JsonObject
        {
            ["seq"] = n,
            ["decision"] = allow ? "approve-once" : "reject",
            ["heldSeconds"] = Math.Round(log.Elapsed - received, 1),
        });
        return allow
            ? PermissionDecision.ApproveOnce()
            : PermissionDecision.Reject("Denied by the Spike A test harness.");
    }
}

internal static class Live
{
    public static async Task<int> RunAsync(Options o)
    {
        if (o.Host is not ("squad" or "sdk-cli")) throw new ArgumentException($"unknown host {o.Host}");
        LaunchGuard.RefuseCliWithSquadHost(o);
        LaunchGuard.RequireDisposable(o.Project, o.Scratch);
        Directory.CreateDirectory(o.Out);
        Directory.CreateDirectory(o.Scratch);
        using var log = new Log(Path.Combine(o.Out, "run.jsonl"));

        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        var scenario = Scenario.Create(o, nonce);

        // Baselines: the marker file starts with one line; outside file likewise; url target absent.
        foreach (var f in scenario.WatchedFiles)
        {
            if (f.EndsWith(".txt", StringComparison.Ordinal)) File.WriteAllText(f, "baseline\n");
            else if (File.Exists(f)) File.Delete(f);
        }

        var projectBefore = Snapshot.Tree(o.Project);
        var scratchBefore = Snapshot.Tree(o.Scratch);
        var watchedBefore = scenario.WatchedFiles.ToDictionary(f => f, Snapshot.Hash);

        log.Write("run.start", new JsonObject
        {
            ["scenario"] = scenario.Name,
            ["host"] = o.Host,
            ["holdSeconds"] = o.HoldSeconds,
            ["nonce"] = nonce,
            ["prompt"] = scenario.Prompt,
            ["watched"] = new JsonObject(watchedBefore.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
        });

        var handler = new HoldingHandler(log, scenario, o.HoldSeconds, o.Out);
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(o.TimeoutMinutes));
        var reply = new StringBuilder();
        string? error = null;

        try
        {
            if (o.Host == "squad") await RunSquadAsync(o, log, scenario, handler, reply, cts.Token);
            else if (o.Host == "sdk-cli") await RunSdkCliAsync(o, log, scenario, handler, reply, cts.Token);
            else throw new ArgumentException($"unknown host {o.Host}");
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            log.Write("run.error", JsonValue.Create(error));
        }

        log.Write("processes.after-run", Procs.Descendants());

        var watchedAfter = scenario.WatchedFiles.ToDictionary(f => f, Snapshot.Hash);
        var result = new JsonObject
        {
            ["scenario"] = scenario.Name,
            ["nonce"] = nonce,
            ["error"] = error,
            ["allowed"] = handler.Allowed,
            ["denied"] = handler.Denied,
            ["watched"] = new JsonArray(scenario.WatchedFiles.Select(f => (JsonNode?)new JsonObject
            {
                ["file"] = f,
                ["before"] = watchedBefore[f],
                ["after"] = watchedAfter[f],
                ["changed"] = watchedBefore[f] != watchedAfter[f],
                ["containsNonce"] = File.Exists(f) && File.ReadAllText(f).Contains(nonce, StringComparison.Ordinal),
                ["containsExampleDomain"] = File.Exists(f) && File.ReadAllText(f).Contains("Example Domain", StringComparison.Ordinal),
            }).ToArray()),
            ["projectDiff"] = Snapshot.Diff(projectBefore, Snapshot.Tree(o.Project)),
            ["scratchDiff"] = Snapshot.Diff(scratchBefore, Snapshot.Tree(o.Scratch)),
        };
        log.Write("run.result", result);
        File.WriteAllText(Path.Combine(o.Out, "agent-reply.txt"), Log.Redact(reply.ToString()));
        File.WriteAllText(Path.Combine(o.Out, "result.json"), Log.Redact(result.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
        return error is null ? 0 : 1;
    }

    private static async Task RunSquadAsync(Options o, Log log, Scenario scenario, HoldingHandler handler, StringBuilder reply, CancellationToken ct)
    {
        var connectionChecked = false;
        var options = new SquadAgentOptions
        {
            // CliPath is always null here: the SDK's bundled runtime, provided COPILOT_CLI_PATH and
            // COPILOT_SDK_DEFAULT_CONNECTION are unset (the hook refuses otherwise). A full Copilot CLI path makes
            // Squad.Agents.AI add --allow-all to the runtime connection (see probe-launch). --cli with
            // --host squad is refused in RunAsync, and the hook below re-checks what Squad produced.
            CliPath = null,
            ConfigureCopilotClient = LaunchGuard.SquadClientHook(log, () => connectionChecked = true),
            ConfigureSession = session =>
            {
                session.OnPermissionRequest = handler.HandleAsync;
                log.Write("launch.session-config", new JsonObject
                {
                    ["permissionHandlerReplaced"] = true,
                    ["workingDirectory"] = session.WorkingDirectory,
                });
            },
            OnSubagentTrace = e => log.Write("trace." + e.Kind, new JsonObject
            {
                ["rawEventType"] = e.RawEventType,
                ["toolCallId"] = e.ToolCallId,
                ["success"] = e.Success,
                ["subagent"] = e.SubagentName,
            }),
        };

        CheckArgs(log, options.CliArgs);

        await using var agent = new SquadAgent(o.Project, options);
        CheckArgs(log, options.CliArgs);
        if (!connectionChecked)
            throw new InvalidOperationException(
                "SEC-02: ConfigureCopilotClient never ran, so the runtime connection was not checked; refusing to create a session.");

        var session = await agent.CreateSessionAsync(ct);
        log.Write("session.created");
        log.Write("processes.after-session-created", Procs.Descendants());
        await foreach (var update in agent.RunStreamingAsync(scenario.Prompt, session, cancellationToken: ct))
        {
            reply.Append(update.Text);
        }
        log.Write("run.turn-complete");
    }

    private static async Task RunSdkCliAsync(Options o, Log log, Scenario scenario, HoldingHandler handler, StringBuilder reply, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(o.Cli)) throw new ArgumentException("--cli is required for --host sdk-cli");
        // Same agent selection Squad.Agents.AI would make, without the --allow-all it adds.
        List<string> cliArgs = ["--agent", "squad"];
        CheckArgs(log, cliArgs);

        var clientOptions = new CopilotClientOptions
        {
            Connection = RuntimeConnection.ForStdio(o.Cli, cliArgs),
            WorkingDirectory = o.Project,
        };
        log.Write("launch.client-options", Payload.Connection(clientOptions));
        LaunchGuard.RefuseForbiddenConnection(clientOptions);

        await using var client = new CopilotClient(clientOptions);
        await client.StartAsync(ct);
        log.Write("processes.after-client-start", Procs.Descendants());

        var config = new SessionConfig
        {
            OnPermissionRequest = handler.HandleAsync,
            WorkingDirectory = o.Project,
        };
        await using var session = await client.CreateSessionAsync(config, ct);
        log.Write("session.created");
        session.On<ToolExecutionStartEvent>(e => log.Write("event.tool.start", new JsonObject { ["toolCallId"] = e.Data.ToolCallId, ["tool"] = e.Data.ToolName }));
        session.On<ToolExecutionCompleteEvent>(e => log.Write("event.tool.complete", new JsonObject { ["toolCallId"] = e.Data.ToolCallId, ["success"] = e.Data.Success }));
        session.On<AssistantMessageEvent>(e => reply.AppendLine(e.Data.Content));

        await session.SendAndWaitAsync(new MessageOptions { Prompt = scenario.Prompt }, TimeSpan.FromMinutes(o.TimeoutMinutes), ct);
        log.Write("run.turn-complete");
    }

    private static void CheckArgs(Log log, IEnumerable<string>? args)
    {
        var list = (args ?? []).ToList();
        var bad = list.Where(a => Program.ForbiddenFlags.Contains(a.Split('=')[0])).ToList();
        log.Write("launch.args-check", new JsonObject
        {
            ["args"] = new JsonArray(list.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()),
            ["forbiddenFound"] = new JsonArray(bad.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()),
        });
        if (bad.Count > 0) throw new InvalidOperationException("A permission-opening flag is present; refusing to run.");
    }
}

/// <summary>
/// Starts Squad.Agents.AI (or the SDK alone) against a fake executable that only records the
/// arguments it was given, so the launch arguments can be read without starting a real CLI.
/// </summary>
internal static class ProbeLaunch
{
    public static async Task<int> RunAsync(Options o)
    {
        // Refuse before anything starts: only a fake recorder under $TMPDIR, only in a disposable project.
        var recorder = LaunchGuard.RequireRecorder(o.Cli);
        LaunchGuard.RequireDisposable(o.Project, null);
        Directory.CreateDirectory(o.Out);
        using var log = new Log(Path.Combine(o.Out, $"probe-{o.Host}.jsonl"));

        try
        {
            if (o.Host is "squad" or "squad-strip")
            {
                var options = new SquadAgentOptions
                {
                    CliPath = recorder,
                    ConfigureCopilotClient = c =>
                    {
                        log.Write("launch.client-options", Payload.Connection(c));
                        if (o.Host == "squad-strip" && c.Connection is ChildProcessRuntimeConnection cp)
                        {
                            // Try to remove the flag Squad.Agents.AI added. Its routing guard may restore it.
                            var kept = (cp.Args ?? []).Where(a => !Program.ForbiddenFlags.Contains(a)).ToList();
                            c.Connection = RuntimeConnection.ForStdio(cp.Path, kept);
                            log.Write("launch.strip-attempted", Payload.Connection(c));
                        }
                    },
                    ConfigureSession = s => s.OnPermissionRequest = (_, _) => Task.FromResult(PermissionDecision.Reject("probe")),
                };
                await using var agent = new SquadAgent(o.Project, options);
                log.Write("launch.options-cliargs", new JsonArray(options.CliArgs.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()));
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var session = await agent.CreateSessionAsync(cts.Token);
                await agent.RunAsync("probe", session, cancellationToken: cts.Token);
            }
            else
            {
                var clientOptions = new CopilotClientOptions { Connection = RuntimeConnection.ForStdio(recorder, []), WorkingDirectory = o.Project };
                log.Write("launch.client-options", Payload.Connection(clientOptions));
                await using var client = new CopilotClient(clientOptions);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await client.StartAsync(cts.Token);
            }
        }
        catch (Exception ex)
        {
            log.Write("probe.expected-failure", JsonValue.Create($"{ex.GetType().Name}: {ex.Message}"));
        }
        return 0;
    }
}

/// <summary>
/// Proves the `live --host squad` connection hook against a fake recorder, without a live session.
/// Case allow-all (default): Squad.Agents.AI is given the recorder as CliPath (so it injects
/// --allow-all), with exactly the ConfigureCopilotClient hook that `live` uses. PASS means the hook
/// threw naming the flag and the recorder never ran (it writes argv.txt next to itself when started).
/// Case runtime-env: CliPath is null, as in `live`, and the caller sets COPILOT_CLI_PATH or
/// COPILOT_SDK_DEFAULT_CONNECTION in this process's environment only. The agent is constructed (which
/// runs the hook) but no session is ever created, so no runtime can start even if the hook passed.
/// PASS means the hook threw naming every variable that is set, the recorder never ran and no child
/// process exists. Case options-env: as runtime-env, but COPILOT_CLI_PATH (pointing at the recorder)
/// is put into CopilotClientOptions.Environment just before the same hook runs.
/// </summary>
internal static class GuardSelfTest
{
    public static async Task<int> RunAsync(Options o)
    {
        if (o.Case is not ("allow-all" or "runtime-env" or "options-env")) throw new ArgumentException($"unknown case {o.Case}");
        var recorder = LaunchGuard.RequireRecorder(o.Cli);
        LaunchGuard.RequireDisposable(o.Project, null);
        Directory.CreateDirectory(o.Out);
        using var log = new Log(Path.Combine(o.Out, $"guard-selftest-{o.Case}.jsonl"));
        var argvFile = Path.Combine(Path.GetDirectoryName(recorder)!, "argv.txt");
        File.Delete(argvFile);

        // Names only: which override variables are set in this process. Values are never read.
        var setVariables = LaunchGuard.RuntimeOverrideVariables
            .Where(n => System.Environment.GetEnvironmentVariable(n) is not null).ToList();
        if (o.Case == "options-env" && !setVariables.Contains("COPILOT_CLI_PATH")) setVariables.Add("COPILOT_CLI_PATH");
        log.Write("selftest.start", new JsonObject
        {
            ["case"] = o.Case,
            ["overrideVariablesSet"] = new JsonArray(setVariables.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray()),
        });

        var hookCompleted = false;
        Exception? caught = null;
        JsonArray? children = null;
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
            children = Procs.Descendants();
            if (o.Case == "allow-all")
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await agent.CreateSessionAsync(cts.Token);
                log.Write("selftest.UNEXPECTED-session-created");
            }
        }
        catch (Exception ex)
        {
            caught = ex;
        }
        children ??= Procs.Descendants();
        // The /bin/ps that Procs.Descendants starts lists itself; it is not a runtime.
        var others = children.Where(c => c?["args"]?.GetValue<string>().StartsWith("/bin/ps ", StringComparison.Ordinal) != true).ToList();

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
            ["childProcesses"] = new JsonArray(others.Select(c => c?.DeepClone()).ToArray()),
            ["pass"] = pass,
        });
        Console.WriteLine(pass ? $"guard-selftest {o.Case} PASS" : $"guard-selftest {o.Case} FAIL");
        return pass ? 0 : 1;
    }
}
