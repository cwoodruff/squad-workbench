using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

// Test support for WB-049, not product code: the one fake `squad` command, shared with WB-050 and
// WB-060. Its apphost is named squad (squad.exe on Windows). Modes:
//
//   hang [seconds]                    prints "squad <pid>", then waits.
//   hang-with-grandchild [seconds] [pid-file]
//                                     starts this same executable as "hang", which inherits standard
//                                     output, prints "squad <pid> <child pid>" (and writes the same
//                                     line to pid-file, if given), then waits. The child prints
//                                     "squad <its pid>". Proves that a tree kill ends both and that a
//                                     child holding the pipe open cannot block the reader.
//   hang-with-escaped-grandchild [seconds] [pid-file]
//                                     starts this same executable as "detach", waits for it to exit,
//                                     prints "squad <pid>", then waits. "detach" starts "hang" with
//                                     standard output inherited, prints "squad <its pid> <hang pid>"
//                                     (and writes it to pid-file, if given), and exits at once. The
//                                     "hang" process is then no descendant of this one (a double
//                                     start: on macOS and Linux it is re-parented, on Windows its
//                                     parent is gone), so a tree kill misses it while it holds the
//                                     pipe open. Proves that reading stops after a bounded grace.
//   detach <seconds> [pid-file]       the middle step of hang-with-escaped-grandchild.
//   flood [stdout|stderr|both]        writes up to 64 MiB, then exits 0. Proves the output cap.
//   crash                             ends itself abnormally (Process.Kill on itself: SIGKILL on
//                                     macOS and Linux, TerminateProcess with exit code -1 on Windows).
//   print-args                        writes its arguments after the mode as a JSON array of strings.
//   print-env                         writes its environment as a JSON object.
//   emit-file <path> [exit-code]      copies the file to standard output and exits with exit-code
//                                     (default 0), the way `squad health --json` exits 1 with a report.
//   exit <code>                       exits with code at once.
//   print <text> [exit-code]          writes text to standard output and exits with exit-code.
//
// Any other command line is looked up in a scenario file (see ScenarioAsync), so WB-050 can run
// the fake as `squad --version` and `squad health --json` exactly as the product does.
//
// The waiting modes end by themselves after [seconds] (default 300), so a failed test cannot leave
// a process running for long. Children are started from the absolute path of this executable, with
// an argument list and no shell (SEC-04).

const int UsageError = 2;
const int DefaultLifetimeSeconds = 300;
const long FloodLimit = 64L * 1024 * 1024;

return await RunAsync(args, allowScenario: true);

static async Task<int> RunAsync(string[] args, bool allowScenario)
{
    if (args.Length == 0)
    {
        return Usage();
    }

    switch (args[0])
    {
        case "hang":
            return await HangAsync(args, withGrandchild: false);

        case "hang-with-grandchild":
            return await HangAsync(args, withGrandchild: true);

        case "hang-with-escaped-grandchild":
            return await HangWithEscapedGrandchildAsync(args);

        case "detach" when args.Length is 2 or 3 && ParseInt(args[1]) is > 0 and <= 3600:
            return Detach(args);

        case "flood":
            return Flood(args.Length > 1 ? args[1] : "stdout");

        case "crash":
            using (var self = Process.GetCurrentProcess())
            {
                self.Kill();
            }

            await Task.Delay(Timeout.InfiniteTimeSpan);
            return 0;

        case "print-args":
            WriteOut(JsonSerializer.Serialize(args[1..]));
            return 0;

        case "print-env":
            var environment = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                environment[(string)entry.Key] = (string?)entry.Value ?? string.Empty;
            }

            WriteOut(JsonSerializer.Serialize(environment));
            return 0;

        case "emit-file" when args.Length is 2 or 3:
            var code = args.Length == 3 ? ParseInt(args[2]) : 0;
            if (code is null)
            {
                return Usage();
            }

            using (var output = Console.OpenStandardOutput())
            using (var input = File.OpenRead(args[1]))
            {
                input.CopyTo(output);
            }

            return code.Value;

        case "exit" when args.Length == 2 && ParseInt(args[1]) is { } exitCode:
            return exitCode;

        case "print" when args.Length is 2 or 3 && (args.Length == 2 || ParseInt(args[2]) is not null):
            Console.Out.Write(args[1]);
            Console.Out.Flush();
            return args.Length == 3 ? ParseInt(args[2])!.Value : 0;

        default:
            return allowScenario ? await ScenarioAsync(args) : Usage();
    }
}

// A scenario maps a whole command line, such as "--version" or "health --json", to one of the
// modes above. It is read from .fake-squad.json in the current directory (each test's own project
// folder), and every call it answers is appended to .fake-squad-calls.txt there, one line each.
static async Task<int> ScenarioAsync(string[] args)
{
    var scenarioPath = Path.Combine(Directory.GetCurrentDirectory(), ".fake-squad.json");
    if (!File.Exists(scenarioPath))
    {
        return Usage();
    }

    var scenario = JsonSerializer.Deserialize<Dictionary<string, string[]>>(await File.ReadAllTextAsync(scenarioPath));
    var commandLine = string.Join(' ', args);
    await AppendCallAsync(Path.Combine(Directory.GetCurrentDirectory(), ".fake-squad-calls.txt"), commandLine);
    return scenario is not null && scenario.TryGetValue(commandLine, out var mode) && mode.Length > 0
        ? await RunAsync(mode, allowScenario: false)
        : Usage();
}

// Two calls can run at once (the product runs --version and health together), so each append holds
// the log exclusively. File.AppendAllTextAsync is not enough: on macOS and Linux .NET opens it with
// a shared lock and no O_APPEND, so two writers can both seek to the same end and one line is lost
// or overwritten. FileShare.None is flock(LOCK_EX | LOCK_NB) there and a sharing violation on
// Windows, so the second writer gets an IOException on every OS and retries until the first is done.
// The end of the file is found only after the lock is held (FileMode.Append seeks once it is open).
static async Task AppendCallAsync(string path, string commandLine)
{
    var line = Encoding.UTF8.GetBytes(commandLine + "\n");
    for (var attempt = 1; ; attempt++)
    {
        try
        {
            await using var log = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None);
            await log.WriteAsync(line);
            return;
        }
        catch (IOException) when (attempt < 500)
        {
            await Task.Delay(10);
        }
    }
}

static async Task<int> HangAsync(string[] args, bool withGrandchild)
{
    var seconds = args.Length > 1 ? ParseInt(args[1]) : DefaultLifetimeSeconds;
    if (seconds is null or < 1 or > 3600)
    {
        return Usage();
    }

    if (!withGrandchild)
    {
        WriteOut(string.Create(CultureInfo.InvariantCulture, $"squad {Environment.ProcessId}"));
        await Task.Delay(TimeSpan.FromSeconds(seconds.Value));
        return 0;
    }

    var self = Environment.ProcessPath;
    if (self is null || !Path.IsPathFullyQualified(self) || Path.GetFileName(self) is not ("squad" or "squad.exe"))
    {
        // Run through its own apphost only, so the child is this executable and not a host.
        await Console.Error.WriteLineAsync("The fake squad must be started through its own executable.");
        return UsageError;
    }

    // No redirection: the child inherits this process's standard output and holds the pipe open.
    // No CreateNoWindow: on Windows it would give the child a console of its own instead.
    var start = new ProcessStartInfo(self) { UseShellExecute = false };
    start.ArgumentList.Add("hang");
    start.ArgumentList.Add(seconds.Value.ToString(CultureInfo.InvariantCulture));
    using (var child = Process.Start(start) ?? throw new InvalidOperationException("The child did not start."))
    {
        var line = string.Create(CultureInfo.InvariantCulture, $"squad {Environment.ProcessId} {child.Id}");
        if (args.Length > 2)
        {
            File.WriteAllText(args[2], line + "\n");
        }

        WriteOut(line);
    }

    await Task.Delay(TimeSpan.FromSeconds(seconds.Value));
    return 0;
}

static async Task<int> HangWithEscapedGrandchildAsync(string[] args)
{
    var seconds = args.Length > 1 ? ParseInt(args[1]) : DefaultLifetimeSeconds;
    if (seconds is null or < 1 or > 3600 || OwnPath() is not { } self)
    {
        return Usage();
    }

    var start = new ProcessStartInfo(self) { UseShellExecute = false };
    start.ArgumentList.Add("detach");
    start.ArgumentList.Add(seconds.Value.ToString(CultureInfo.InvariantCulture));
    if (args.Length > 2)
    {
        start.ArgumentList.Add(args[2]);
    }

    using (var middle = Process.Start(start) ?? throw new InvalidOperationException("The middle process did not start."))
    {
        await middle.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
    }

    WriteOut(string.Create(CultureInfo.InvariantCulture, $"squad {Environment.ProcessId}"));
    await Task.Delay(TimeSpan.FromSeconds(seconds.Value));
    return 0;
}

static int Detach(string[] args)
{
    if (OwnPath() is not { } self)
    {
        return Usage();
    }

    var start = new ProcessStartInfo(self) { UseShellExecute = false };
    start.ArgumentList.Add("hang");
    start.ArgumentList.Add(args[1]);
    using var holder = Process.Start(start) ?? throw new InvalidOperationException("The holder did not start.");
    var line = string.Create(CultureInfo.InvariantCulture, $"squad {Environment.ProcessId} {holder.Id}");
    if (args.Length > 2)
    {
        File.WriteAllText(args[2], line + "\n");
    }

    WriteOut(line);
    return 0;
}

// The absolute path of this executable when it runs through its own apphost, so that children are
// this executable and not a host; otherwise null.
static string? OwnPath()
{
    var self = Environment.ProcessPath;
    return self is not null && Path.IsPathFullyQualified(self) && Path.GetFileName(self) is "squad" or "squad.exe" ? self : null;
}

static int Flood(string target)
{
    Stream[]? streams = target switch
    {
        "stdout" => [Console.OpenStandardOutput()],
        "stderr" => [Console.OpenStandardError()],
        "both" => [Console.OpenStandardOutput(), Console.OpenStandardError()],
        _ => null,
    };
    if (streams is null)
    {
        return Usage();
    }

    var block = Encoding.ASCII.GetBytes(new string('x', 64 * 1024));
    try
    {
        for (long written = 0; written < FloodLimit; written += block.Length)
        {
            foreach (var stream in streams)
            {
                stream.Write(block);
            }
        }
    }
    catch (IOException)
    {
        // The reader closed the pipe: that is the point of the cap.
    }
    finally
    {
        foreach (var stream in streams)
        {
            stream.Dispose();
        }
    }

    return 0;
}

static void WriteOut(string line)
{
    Console.Out.WriteLine(line);
    Console.Out.Flush();
}

static int? ParseInt(string value) =>
    int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

static int Usage()
{
    Console.Error.WriteLine(
        "usage: squad hang [s] | hang-with-grandchild [s] [pid-file] | hang-with-escaped-grandchild [s] [pid-file] | flood [stdout|stderr|both] | crash | print-args ... | print-env | emit-file <path> [code] | exit <code> | print <text> [code] | <scenario command>");
    return UsageError;
}
