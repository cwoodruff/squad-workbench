using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Workbench.App.Composition;
using Workbench.App.Platform;
using Workbench.App.Services;
using Workbench.App.ViewModels;

namespace Workbench.Tests.App;

/// <summary>The composition root, navigation, platform selection, log folder and shutdown (WB-029).</summary>
public sealed class ShellServicesTests
{
    // ---- Composition root -----------------------------------------------------------------

    [Theory]
    [InlineData(nameof(HostOperatingSystem.MacOS))]
    [InlineData(nameof(HostOperatingSystem.Windows))]
    [InlineData(nameof(HostOperatingSystem.Linux))]
    public void HostBuildsForEveryOperatingSystemAndRecordsWhichOne(string operatingSystemName)
    {
        var operatingSystem = Enum.Parse<HostOperatingSystem>(operatingSystemName);

        // ValidateOnBuild is on: a missing registration fails here.
        // The test thread stands in for the UI thread, which Debug builds assert in view model constructors.
        using var root = new Settings.SettingsTestRoot();
        using var host = AppHost.Build(
            operatingSystem,
            services =>
            {
                services.AddSingleton<Workbench.Core.Settings.IUserDirectories>(root.Directories);
                services.AddSingleton<Workbench.App.Threading.IUiDispatcher, Sessions.ManualUiDispatcher>();
            });

        Assert.Equal(operatingSystem, host.Services.GetRequiredService<HostPlatform>().OperatingSystem);
        Assert.NotNull(host.Services.GetRequiredService<MainWindowViewModel>());
        Assert.Same(TimeProvider.System, host.Services.GetRequiredService<TimeProvider>());
        Assert.IsType<NoLogFolderSource>(host.Services.GetRequiredService<ILogFolderSource>());
        Assert.IsType<AvaloniaFolderLauncher>(host.Services.GetRequiredService<IFolderLauncher>());
    }

    [Fact]
    public void HostStartsEmptyWithNoConfigurationSourcesOrLoggingProviders()
    {
        using var root = new Settings.SettingsTestRoot();
        using var host = AppHost.Build(HostOperatingSystem.MacOS, services => services.AddSingleton<Workbench.Core.Settings.IUserDirectories>(root.Directories));

        // The only provider is the app's own redacting file log (WB-021).
        Assert.IsType<Workbench.Core.Diagnostics.RollingFileLoggerProvider>(Assert.Single(host.Services.GetServices<ILoggerProvider>()));
        Assert.Equal(AppHost.ApplicationName, host.Services.GetRequiredService<IHostEnvironment>().ApplicationName);
        Assert.Equal(Environments.Production, host.Services.GetRequiredService<IHostEnvironment>().EnvironmentName);
    }

    /// <summary>
    /// #135 ruling Q1: the host filters nothing below the providers, so a provider that wants
    /// Trace (WB-021's, through its log level switch) gets it. AddLogging alone defaults to Information.
    /// </summary>
    [Fact]
    public void HostPassesEveryLogLevelToItsProviders()
    {
        using var app = new TestAppHost();
        var logger = app.Get<ILogger<ShellServicesTests>>();

        Assert.Equal(LogLevel.Trace, app.Get<IOptions<LoggerFilterOptions>>().Value.MinLevel);
        Assert.True(logger.IsEnabled(LogLevel.Trace));

        logger.Log(LogLevel.Trace, new EventId(1), "trace probe", null, (state, _) => state);
        Assert.Contains(app.Logs.Entries, entry => entry.Level == LogLevel.Trace && entry.Message == "trace probe");
    }

    [Fact]
    public void DetectReturnsThisMachinesOperatingSystem()
    {
        var expected = OperatingSystem.IsMacOS() ? HostOperatingSystem.MacOS
            : OperatingSystem.IsWindows() ? HostOperatingSystem.Windows
            : HostOperatingSystem.Linux;

        Assert.Equal(expected, PlatformServices.Detect());
    }

    [Fact]
    public void UnknownOperatingSystemIsRefused()
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentOutOfRangeException>(() => services.AddPlatformServices((HostOperatingSystem)99));
        Assert.Empty(services);
    }

    // ---- Navigation -----------------------------------------------------------------------

    [Fact]
    public void NavigatorRaisesChangedOnlyWhenThePageChanges()
    {
        var navigator = new Navigator();
        var changes = 0;
        navigator.CurrentChanged += (_, _) => changes++;

        navigator.Show(AppPage.Sessions);
        navigator.Show(AppPage.Settings);
        navigator.Show(AppPage.Settings);

        Assert.Equal(AppPage.Settings, navigator.Current);
        Assert.Equal(1, changes);
        Assert.Throws<ArgumentOutOfRangeException>(() => navigator.Show((AppPage)42));
    }

    [Fact]
    public void SelectedPageAndNavigatorFollowEachOther()
    {
        using var app = new TestAppHost();
        var viewModel = app.Get<MainWindowViewModel>();
        var navigator = app.Get<INavigator>();

        Assert.Equal(
            [AppPage.Sessions, AppPage.NeedsYou, AppPage.Settings, AppPage.Doctor],
            viewModel.Pages.Select(page => page.Page));
        Assert.Same(app.Get<SessionsViewModel>(), viewModel.SelectedPage);

        viewModel.SelectedPage = app.Get<SettingsViewModel>();
        Assert.Equal(AppPage.Settings, navigator.Current);

        navigator.Show(AppPage.NeedsYou);
        Assert.Same(app.Get<NeedsYouViewModel>(), viewModel.SelectedPage);

        // Clearing the selection keeps the page shown.
        viewModel.SelectedPage = null;
        Assert.Same(app.Get<NeedsYouViewModel>(), viewModel.SelectedPage);
        Assert.Equal(AppPage.NeedsYou, navigator.Current);
    }

    [Fact]
    public void EveryPageHasATitleAndAnEmptyState()
    {
        using var app = new TestAppHost();

        Assert.All(app.Get<MainWindowViewModel>().Pages, page =>
        {
            Assert.False(string.IsNullOrWhiteSpace(page.Title));
            Assert.False(string.IsNullOrWhiteSpace(page.EmptyText));
        });
    }

    // ---- Open log folder (M1 design review, G4) ------------------------------------------

    [Fact]
    public async Task OpenLogFolderSaysSoWhenLoggingIsNotSetUp()
    {
        using var app = new TestAppHost();

        await app.Get<MainWindowViewModel>().OpenLogFolderCommand.ExecuteAsync(null);

        Assert.Equal(LogFolderOpener.NotSetUpMessage, app.Get<ErrorSurface>().Message);
        Assert.Equal(BannerSeverity.Info, app.Get<ErrorSurface>().Severity);
        Assert.Empty(app.Launcher.Launched);
    }

    [Fact]
    public async Task OpenLogFolderLaunchesAnExistingFolderAndNeverCreatesOne()
    {
        var existing = Directory.CreateTempSubdirectory("wb029-logs-");
        var missing = Path.Combine(existing.FullName, "missing");
        try
        {
            var source = new FixedLogFolderSource { LogDirectory = existing.FullName };
            using var app = new TestAppHost(services => services.AddSingleton<ILogFolderSource>(source));
            var surface = app.Get<ErrorSurface>();

            await app.Get<LogFolderOpener>().OpenAsync();
            Assert.Equal([existing.FullName], app.Launcher.Launched);
            Assert.False(surface.HasError);

            source.LogDirectory = missing;
            await app.Get<LogFolderOpener>().OpenAsync();
            Assert.Single(app.Launcher.Launched);
            Assert.Contains("does not exist", surface.Message, StringComparison.Ordinal);
            Assert.Equal(BannerSeverity.Info, surface.Severity);
            Assert.False(Directory.Exists(missing));

            source.LogDirectory = existing.FullName;
            app.Launcher.Result = false;
            await app.Get<LogFolderOpener>().OpenAsync();
            Assert.Contains("did not open", surface.Message, StringComparison.Ordinal);
            Assert.Equal(BannerSeverity.Error, surface.Severity);
        }
        finally
        {
            existing.Delete(recursive: true);
        }
    }

    // ---- Shutdown -------------------------------------------------------------------------

    [Fact]
    public async Task ShutdownIsCancelledUntilTheHostIsStoppedAndDisposedThenRunsOnce()
    {
        var host = new RecordingHost();
        var coordinator = new ShutdownCoordinator(host, NullLogger());
        var shutdowns = 0;

        var first = new ShutdownRequestedEventArgs();
        coordinator.OnShutdownRequested(first, () => shutdowns++);
        Assert.True(first.Cancel);

        var whileStopping = new ShutdownRequestedEventArgs();
        coordinator.OnShutdownRequested(whileStopping, () => shutdowns++);
        Assert.True(whileStopping.Cancel);

        host.ReleaseStop();
        await coordinator.Stopping!;

        Assert.Equal(["StopAsync", "DisposeAsync"], host.Calls);
        Assert.Equal(1, shutdowns);
        Assert.True(coordinator.HostStopped);

        // The shutdown the coordinator asked for goes ahead.
        var final = new ShutdownRequestedEventArgs();
        coordinator.OnShutdownRequested(final, () => shutdowns++);
        Assert.False(final.Cancel);
        Assert.Equal(1, shutdowns);
    }

    [Fact]
    public async Task ShutdownGoesAheadWhenStoppingTheHostFails()
    {
        var logs = new CapturingLoggerProvider();
        var host = new RecordingHost { StopFailure = new InvalidOperationException("stop failed") };
        host.ReleaseStop();
        var coordinator = new ShutdownCoordinator(host, new Logger<ShutdownCoordinator>(new LoggerFactory([logs])));
        var shutdowns = 0;

        coordinator.OnShutdownRequested(new ShutdownRequestedEventArgs(), () => shutdowns++);
        await coordinator.Stopping!;

        Assert.Equal(1, shutdowns);
        Assert.Equal(["StopAsync", "DisposeAsync"], host.Calls);
        Assert.Same(host.StopFailure, Assert.Single(logs.Entries, entry => entry.Level == LogLevel.Error).Exception);
    }

    private static Logger<ShutdownCoordinator> NullLogger() =>
        new Logger<ShutdownCoordinator>(new LoggerFactory([new CapturingLoggerProvider()]));

    private sealed class FixedLogFolderSource : ILogFolderSource
    {
        public string? LogDirectory { get; set; }
    }

    private sealed class RecordingHost : IHost, IAsyncDisposable
    {
        private readonly TaskCompletionSource _stopGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<string> Calls { get; } = [];

        public Exception? StopFailure { get; init; }

        public IServiceProvider Services => throw new NotSupportedException();

        public void ReleaseStop() => _stopGate.TrySetResult();

        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public async Task StopAsync(CancellationToken cancellationToken = default)
        {
            Calls.Add(nameof(StopAsync));
            await _stopGate.Task;
            if (StopFailure is not null)
            {
                throw StopFailure;
            }
        }

        public ValueTask DisposeAsync()
        {
            Calls.Add(nameof(DisposeAsync));
            return ValueTask.CompletedTask;
        }

        public void Dispose() => Calls.Add(nameof(Dispose));
    }
}
