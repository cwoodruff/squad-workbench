using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Workbench.App.Composition;
using Workbench.App.Platform;
using Workbench.App.Services;

namespace Workbench.Tests.App;

/// <summary>The app's own composition root, with a capturing logger and a recording folder launcher.</summary>
internal sealed class TestAppHost : IDisposable
{
    public TestAppHost(Action<IServiceCollection>? configure = null)
    {
        Host = AppHost.Build(HostOperatingSystem.MacOS, services =>
        {
            services.AddSingleton<ILoggerProvider>(Logs);
            services.AddSingleton<IFolderLauncher>(Launcher);
            configure?.Invoke(services);
        });
    }

    public IHost Host { get; }

    public CapturingLoggerProvider Logs { get; } = new();

    public RecordingFolderLauncher Launcher { get; } = new();

    public T Get<T>()
        where T : notnull => Host.Services.GetRequiredService<T>();

    public void Dispose() => Host.Dispose();
}

/// <summary>One captured log entry.</summary>
internal sealed record LogEntry(string Category, LogLevel Level, EventId EventId, string Message, Exception? Exception);

/// <summary>Records every log entry from every category, from any thread.</summary>
internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    public IReadOnlyList<LogEntry> Entries => [.. _entries];

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _entries);

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<LogEntry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            entries.Enqueue(new LogEntry(category, logLevel, eventId, formatter(state, exception), exception));
    }
}

/// <summary>Records the folders it was asked to open and answers with <see cref="Result"/>.</summary>
internal sealed class RecordingFolderLauncher : IFolderLauncher
{
    private readonly List<string> _launched = [];

    public bool Result { get; set; } = true;

    public IReadOnlyList<string> Launched => _launched;

    public Task<bool> LaunchAsync(DirectoryInfo directory)
    {
        _launched.Add(directory.FullName);
        return Task.FromResult(Result);
    }
}
