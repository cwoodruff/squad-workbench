using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Workbench.App.Composition;
using Workbench.App.Platform;
using Workbench.App.Services;
using Workbench.Core.Sessions;
using Workbench.Core.Settings;
using Workbench.Tests.App.Sessions;
using Workbench.Tests.Settings;

namespace Workbench.Tests.App;

/// <summary>
/// The app's own composition root, with a capturing logger, a recording folder launcher and,
/// unless <c>realProcessEvents</c> is set, recorded process-wide exception events. The real
/// events are process-wide, so a faulted task from any other test could reach a handler
/// installed with them and overwrite its banner.
/// </summary>
internal sealed class TestAppHost : IDisposable
{
    public TestAppHost(Action<IServiceCollection>? configure = null, bool realProcessEvents = false)
    {
        Host = AppHost.Build(HostOperatingSystem.MacOS, services =>
        {
            // Settings, logs and journal go under a temporary root, never the real profile.
            services.AddSingleton<IUserDirectories>(Directories);
            // Debug builds assert the UI thread in view model constructors; the test thread is it.
            services.AddSingleton<Workbench.App.Threading.IUiDispatcher, ManualUiDispatcher>();
            services.AddSingleton<ILoggerProvider>(Logs);
            services.AddSingleton<IFolderLauncher>(Launcher);
            services.AddSingleton<ISessionManager>(Sessions);
            services.AddSingleton<IFolderPicker>(Picker);
            services.AddSingleton<IRecentFolders>(Recent);
            if (!realProcessEvents)
            {
                services.AddSingleton<IProcessExceptionEvents>(ProcessEvents);
            }

            configure?.Invoke(services);
        });
    }

    /// <summary>The temporary user directories this host uses.</summary>
    public SettingsTestRoot Root { get; } = new();

    private UserDirectories Directories => Root.Directories;

    /// <summary>The recorded process-wide events, used unless the host was built with the real ones.</summary>
    public RecordingProcessExceptionEvents ProcessEvents { get; } = new();

    public IHost Host { get; }

    /// <summary>The session manager the app uses: driven by hand, never a real runtime.</summary>
    public FakeSessionManager Sessions { get; } = new();

    /// <summary>The folder picker: returns what a test sets.</summary>
    public FakeFolderPicker Picker { get; } = new();

    /// <summary>Recent folders, kept in memory so tests never touch the user's real file.</summary>
    public InMemoryRecentFolders Recent { get; } = new();

    public CapturingLoggerProvider Logs { get; } = new();

    public RecordingFolderLauncher Launcher { get; } = new();

    public T Get<T>()
        where T : notnull => Host.Services.GetRequiredService<T>();

    public void Dispose()
    {
        Host.Dispose();
        Root.Dispose();
    }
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

/// <summary>Records subscriptions to the process-wide exception events; never raises them.</summary>
internal sealed class RecordingProcessExceptionEvents : IProcessExceptionEvents
{
    public int Subscriptions { get; private set; }

    public void Subscribe(UnhandledExceptionEventHandler appDomain, EventHandler<UnobservedTaskExceptionEventArgs> unobservedTask) =>
        Subscriptions++;

    public void Unsubscribe(UnhandledExceptionEventHandler appDomain, EventHandler<UnobservedTaskExceptionEventArgs> unobservedTask) =>
        Subscriptions--;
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

/// <summary>A folder picker that returns <see cref="Result"/>.</summary>
internal sealed class FakeFolderPicker : IFolderPicker
{
    public string? Result { get; set; }

    public int Calls { get; private set; }

    public Task<string?> PickFolderAsync()
    {
        Calls++;
        return Task.FromResult(Result);
    }
}

/// <summary>Recent folders in memory.</summary>
internal sealed class InMemoryRecentFolders : IRecentFolders
{
    private readonly List<string> _folders = [];

    public IReadOnlyList<string> Load() => [.. _folders];

    public void Add(string folder)
    {
        _folders.Remove(folder);
        _folders.Insert(0, folder);
    }
}
