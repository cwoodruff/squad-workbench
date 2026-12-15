using System.Diagnostics;
using System.Globalization;

// Test support for WB-013, not product code. Two modes:
//
//   agent <seconds>   starts this same executable in child mode, prints "agent <own pid> <child pid>",
//                     then waits.
//   child <seconds>   prints "child <own pid>", then waits.
//
// The child inherits the agent's standard output, so the reader of that pipe sees end of file only
// once both processes have ended. Each process exits by itself after <seconds>, so a failed test
// cannot leave either one running for long. The tests stop the agent well before that.
//
// The child is started from the absolute path of this executable, with an argument list and no
// shell (SEC-04).
//
// A third mode stands in for the agent's tool call after an approval (WB-046):
//
//   act <decision> append <path> <line>   appends <line> to <path> only when <decision> is "approved".
//   act <decision> fetch <url>            requests <url> over HTTP only when <decision> is "approved".
//
// Any other decision value, including a missing or misspelled one, does nothing: it fails closed,
// as the SDK does when the answer is anything but approve-once. It exits at once. The tests judge
// the side effect on the file system or at the listener, not what this process prints.

const int UsageError = 2;

if (args is ["act", ..])
{
    return await ActAsync(args);
}

if (args.Length != 2
    || !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
    || seconds is < 1 or > 3600)
{
    await Console.Error.WriteLineAsync("usage: Workbench.FakeAgent agent|child <seconds 1-3600>");
    return UsageError;
}

var lifetime = TimeSpan.FromSeconds(seconds);

switch (args[0])
{
    case "agent":
        var self = Environment.ProcessPath;
        if (self is null || !Path.IsPathFullyQualified(self)
            || Path.GetFileName(self) is not ("Workbench.FakeAgent" or "Workbench.FakeAgent.exe"))
        {
            // Run through its own apphost only, so the child is this executable and not a host.
            await Console.Error.WriteLineAsync("Workbench.FakeAgent must be started through its own executable.");
            return UsageError;
        }

        // No CreateNoWindow: on Windows it gives the child a console of its own, and the child
        // would then not inherit this process's standard output.
        var start = new ProcessStartInfo(self) { UseShellExecute = false };
        start.ArgumentList.Add("child");
        start.ArgumentList.Add(seconds.ToString(CultureInfo.InvariantCulture));

        using (var child = Process.Start(start) ?? throw new InvalidOperationException("The child did not start."))
        {
            Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"agent {Environment.ProcessId} {child.Id}"));
            Console.Out.Flush();
        }

        break;

    case "child":
        Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"child {Environment.ProcessId}"));
        Console.Out.Flush();
        break;

    default:
        await Console.Error.WriteLineAsync("usage: Workbench.FakeAgent agent|child <seconds 1-3600>");
        return UsageError;
}

await Task.Delay(lifetime);
return 0;

static async Task<int> ActAsync(string[] args)
{
    var approved = args.Length > 1 && args[1] == "approved";

    switch (args)
    {
        case [_, _, "append", var path, var line]:
            if (approved)
            {
                await File.AppendAllTextAsync(path, line + "\n");
            }

            break;

        case [_, _, "fetch", var url]:
            if (approved)
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                using var response = await http.GetAsync(new Uri(url));
                response.EnsureSuccessStatusCode();
            }

            break;

        default:
            await Console.Error.WriteLineAsync("usage: Workbench.FakeAgent act <decision> append <path> <line> | fetch <url>");
            return UsageError;
    }

    return 0;
}
