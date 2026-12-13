using System.Text.Json;
using Microsoft.Extensions.Logging;
using Workbench.Core.Diagnostics;

namespace Workbench.Tests.Diagnostics;

/// <summary>A disposable log directory and helpers to read back every byte the file log wrote.</summary>
internal sealed class LogDirectory : IDisposable
{
    public LogDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wb-log-" + Guid.NewGuid().ToString("N"));
    }

    public string Path { get; }

    public static DateTimeOffset FixedTime { get; } = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    public FileLoggerOptions Options(long maxFileBytes = FileLoggerOptions.DefaultMaxFileBytes, int maxFiles = FileLoggerOptions.DefaultMaxFiles) =>
        new() { Directory = Path, MaxFileBytes = maxFileBytes, MaxFiles = maxFiles };

    public RollingFileLoggerProvider Provider(LogLevelSwitch? levelSwitch = null, FileLoggerOptions? options = null) =>
        new(options ?? Options(), levelSwitch ?? new LogLevelSwitch(), new FixedTimeProvider(FixedTime));

    /// <summary>Every log file in the directory, oldest first.</summary>
    public IReadOnlyList<string> Files() =>
        !Directory.Exists(Path)
            ? []
            : [.. Directory.GetFiles(Path).OrderByDescending(file => file, StringComparer.Ordinal)
                .OrderBy(file => file.EndsWith(RollingFileLoggerProvider.FileBaseName + ".log", StringComparison.Ordinal) ? 1 : 0)];

    /// <summary>The text of every file in the directory, whatever it is called.</summary>
    public string AllText() => string.Concat(Files().Select(ReadShared));

    /// <summary>Every line in every file, parsed as JSON (which also proves each line is one JSON object).</summary>
    public IReadOnlyList<JsonElement> Entries() =>
        [.. Files().SelectMany(file => ReadShared(file).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            .Select(line => JsonDocument.Parse(line).RootElement.Clone())];

    public static string ReadShared(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

/// <summary>Builds an <see cref="ILogger"/> over a fresh provider for one test.</summary>
internal static class LoggerFor
{
    public static ILogger Create(RollingFileLoggerProvider provider) => provider.CreateLogger("Workbench.Tests.Diagnostics");
}
