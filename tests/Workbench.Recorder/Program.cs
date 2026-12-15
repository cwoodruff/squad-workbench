using System.Text.Json;

// Writes the received arguments, as one JSON array, to the file named by WB_RECORDER_OUT.
// Writing the file is the observable "a child process was started".
var output = Environment.GetEnvironmentVariable("WB_RECORDER_OUT");
if (!string.IsNullOrEmpty(output))
{
    await File.WriteAllTextAsync(output, JsonSerializer.Serialize(args));
}

return 0;
