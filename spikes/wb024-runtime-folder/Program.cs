using GitHub.Copilot;

// Offline experiment: which executable does SDK 1.0.29 start with Connection null,
// no CliPath and no COPILOT_CLI_PATH? The "runtime" placed by the caller is a recorder
// script that appends its own path to $MARKER and exits, so no handshake ever succeeds.
if (args.Length > 0 && args[0] == "setbase")
{
    AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", args[1]);
}
Console.WriteLine($"BaseDirectory={AppContext.BaseDirectory}");
Console.WriteLine($"RID={System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}");
await using var client = new CopilotClient(new CopilotClientOptions());
using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
try
{
    await client.StartAsync(cts.Token);
    Console.WriteLine("RESULT: started (unexpected)");
}
catch (Exception ex)
{
    Console.WriteLine($"RESULT: {ex.GetType().Name}: {ex.Message}");
}
