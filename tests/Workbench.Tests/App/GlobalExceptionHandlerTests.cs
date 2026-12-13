using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Workbench.App.Services;
using AppUnderTest = Workbench.App.App;

namespace Workbench.Tests.App;

/// <summary>
/// WB-029 acceptance: an unhandled exception in a view model is logged and does not crash the
/// app. The exceptions are raised the way a view model raises them: from a command executed on
/// the UI thread, synchronously and after an await.
/// </summary>
/// <remarks>
/// Hosts are built with recorded process-wide events (see <see cref="TestAppHost"/>), so the
/// UI-thread tests are not disturbed by faulted tasks other tests leave for the finalizer. The
/// tests named <c>Real...</c> install the handler on the real AppDomain and TaskScheduler events,
/// raise them, and assert only what another test's exception cannot change.
/// </remarks>
public sealed class GlobalExceptionHandlerTests(HeadlessSetup headless)
{
    [Fact]
    public Task ExceptionFromAViewModelCommandIsLoggedShownAndTheAppKeepsRunning() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        app.Get<GlobalExceptionHandler>().Install();
        var window = MainWindowTests.ShowMainWindow(app);
        try
        {
            var failure = new InvalidOperationException("view model failure");
            var command = new RelayCommand(() => throw failure);

            Dispatcher.UIThread.Post(() => command.Execute(null));
            Dispatcher.UIThread.RunJobs();

            AssertLoggedAndShown(app, window, failure, "UI thread");
            AssertUiThreadStillRuns(window);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task ExceptionAfterAnAwaitInAnAsyncCommandIsLoggedShownAndTheAppKeepsRunning() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        app.Get<GlobalExceptionHandler>().Install();
        var window = MainWindowTests.ShowMainWindow(app);
        try
        {
            var failure = new InvalidOperationException("async view model failure");
            var command = new AsyncRelayCommand(async () =>
            {
                await Task.Yield();
                throw failure;
            });

            Dispatcher.UIThread.Post(() => command.Execute(null));
            Dispatcher.UIThread.RunJobs();

            AssertLoggedAndShown(app, window, failure, "UI thread");
            AssertUiThreadStillRuns(window);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    /// Regression for the 2-in-30 flake (Kane, PR #139): another test's faulted task finalized
    /// while a UI-thread test's handler is installed must not replace that test's banner. The
    /// foreign task is abandoned and collected on purpose, so this fails every time, not 2 in 30,
    /// if the tests' hosts go back to the real process-wide events.
    /// </summary>
    [Fact]
    public Task AnotherTestsFaultedTaskDoesNotReplaceTheBannerUnderTest() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        app.Get<GlobalExceptionHandler>().Install();
        var failure = new InvalidOperationException("view model failure");

        Dispatcher.UIThread.Post(() => throw failure);
        Dispatcher.UIThread.RunJobs();

        AbandonFaultedTask(new InvalidOperationException("another test's background failure"));
        for (var pass = 0; pass < 3; pass++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal(app.Get<GlobalExceptionHandler>().DescribeForUser(failure), app.Get<ErrorSurface>().Message);
        Assert.Equal(1, app.Get<ErrorSurface>().Count);
    });

    [Fact]
    public Task UnobservedTaskExceptionIsObservedLoggedAndShownOnTheUiThread() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var handler = app.Get<GlobalExceptionHandler>();
        var window = MainWindowTests.ShowMainWindow(app);
        try
        {
            var failure = new InvalidOperationException("background failure");
            var args = new UnobservedTaskExceptionEventArgs(new AggregateException(failure));

            // The finalizer thread raises this event; any thread other than the UI thread will do.
            Task.Run(() => handler.OnUnobservedTaskException(null, args), TestContext.Current.CancellationToken)
                .Wait(TestContext.Current.CancellationToken);
            Assert.True(args.Observed);

            Dispatcher.UIThread.RunJobs();

            var entry = Assert.Single(app.Logs.Entries, entry => entry.Exception is AggregateException aggregate && aggregate.InnerException == failure);
            Assert.Equal(LogLevel.Error, entry.Level);
            Assert.True(app.Get<ErrorSurface>().HasError);
            Assert.True(window.FindControl<Border>("ErrorBanner")!.IsVisible);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task TerminatingAppDomainExceptionIsLoggedAsCritical() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var handler = app.Get<GlobalExceptionHandler>();
        var failure = new InvalidOperationException("fatal");

        handler.OnAppDomainUnhandledException(null, new UnhandledExceptionEventArgs(failure, isTerminating: true));

        var entry = Assert.Single(app.Logs.Entries, entry => ReferenceEquals(entry.Exception, failure));
        Assert.Equal(LogLevel.Critical, entry.Level);
    });

    [Fact]
    public Task DisposeUnsubscribesFromTheUiThread() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var handler = app.Get<GlobalExceptionHandler>();
        handler.Install();
        handler.Install();
        handler.Dispose();

        // With the handler gone the UI thread rethrows: the exception reaches RunJobs.
        var failure = new InvalidOperationException("after dispose");
        Dispatcher.UIThread.Post(() => throw failure);
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => Dispatcher.UIThread.RunJobs()));
        Assert.DoesNotContain(app.Logs.Entries, entry => ReferenceEquals(entry.Exception, failure));
    });

    [Fact]
    public void BannerTextNamesTheExceptionTypeButNotItsMessage()
    {
        using var app = new TestAppHost();
        var text = app.Get<GlobalExceptionHandler>().DescribeForUser(new InvalidOperationException("secret-looking detail"));

        Assert.Contains(nameof(InvalidOperationException), text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-looking detail", text, StringComparison.Ordinal);
        Assert.Contains("still running", text, StringComparison.Ordinal);
    }

    /// <summary>RAI advisory: the banner points at the log only when there is a log folder to look in.</summary>
    [Fact]
    public void BannerTextPointsAtTheLogOnlyWhenTheLogFolderExists()
    {
        var failure = new InvalidOperationException("failure");

        using (var app = new TestAppHost())
        {
            Assert.DoesNotContain("log", app.Get<GlobalExceptionHandler>().DescribeForUser(failure), StringComparison.OrdinalIgnoreCase);
        }

        var existing = Directory.CreateTempSubdirectory("wb029-banner-logs-");
        try
        {
            var missing = Path.Combine(existing.FullName, "missing");
            using (var app = new TestAppHost(services => services.AddSingleton<ILogFolderSource>(new FixedLogFolder(missing))))
            {
                Assert.DoesNotContain("log", app.Get<GlobalExceptionHandler>().DescribeForUser(failure), StringComparison.OrdinalIgnoreCase);
            }

            using (var app = new TestAppHost(services => services.AddSingleton<ILogFolderSource>(new FixedLogFolder(existing.FullName))))
            {
                Assert.EndsWith("Details are in the log.", app.Get<GlobalExceptionHandler>().DescribeForUser(failure), StringComparison.Ordinal);
            }
        }
        finally
        {
            existing.Delete(recursive: true);
        }
    }

    [Fact]
    public void InstallSubscribesToTheProcessWideEventsOnceAndDisposeUnsubscribes()
    {
        using var app = new TestAppHost();
        var handler = app.Get<GlobalExceptionHandler>();

        handler.Install();
        handler.Install();
        Assert.Equal(1, app.ProcessEvents.Subscriptions);

        handler.Dispose();
        Assert.Equal(0, app.ProcessEvents.Subscriptions);
    }

    /// <summary>
    /// Through the real <see cref="TaskScheduler.UnobservedTaskException"/>: a faulted task nobody
    /// observes is finalized, and the installed handler logs it and shows the banner.
    /// </summary>
    [Fact]
    public Task RealUnobservedTaskExceptionReachesTheInstalledHandler() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost(realProcessEvents: true);
        app.Get<GlobalExceptionHandler>().Install();
        var failure = new InvalidOperationException("real unobserved task failure");

        AbandonFaultedTask(failure);
        var entry = CollectUntilLogged(app, failure);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains("background task", entry.Message, StringComparison.Ordinal);
        Assert.True(app.Get<ErrorSurface>().HasError);
        Assert.Equal(BannerSeverity.Error, app.Get<ErrorSurface>().Severity);
    });

    /// <summary>
    /// Through the real <see cref="AppDomain.UnhandledException"/>, raised without ending the
    /// process by <see cref="ExceptionHandling.RaiseAppDomainUnhandledExceptionEvent"/>.
    /// </summary>
    [Fact]
    public Task RealAppDomainUnhandledExceptionReachesTheInstalledHandler() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost(realProcessEvents: true);
        app.Get<GlobalExceptionHandler>().Install();
        var failure = new InvalidOperationException("real AppDomain failure");

        ExceptionHandling.RaiseAppDomainUnhandledExceptionEvent(failure);

        var entry = Assert.Single(app.Logs.Entries, logged => ReferenceEquals(logged.Exception, failure));
        Assert.EndsWith(nameof(GlobalExceptionHandler), entry.Category, StringComparison.Ordinal);
    });

    /// <summary>
    /// The app installs the handler at startup: after <c>OnFrameworkInitializationCompleted</c> an
    /// exception on the UI thread is handled and logged, and the process-wide events are subscribed.
    /// </summary>
    [Fact]
    public Task AppStartupInstallsTheGlobalHandler() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var application = new AppUnderTest(app.Host);

        application.OnFrameworkInitializationCompleted();
        try
        {
            Assert.Equal(1, app.ProcessEvents.Subscriptions);

            var failure = new InvalidOperationException("after startup");
            Dispatcher.UIThread.Post(() => throw failure);
            Dispatcher.UIThread.RunJobs();

            Assert.Single(app.Logs.Entries, logged => ReferenceEquals(logged.Exception, failure));
            Assert.Equal(app.Get<GlobalExceptionHandler>().DescribeForUser(failure), app.Get<ErrorSurface>().Message);
        }
        finally
        {
            app.Get<GlobalExceptionHandler>().Dispose();
        }
    });

    /// <summary>Leaves a faulted task that nothing observes, for the finalizer to report.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AbandonFaultedTask(Exception failure)
    {
        var task = new Task(() => throw failure);
        task.RunSynchronously();
    }

    /// <summary>Runs the garbage collector and finalizers until the handler logs <paramref name="failure"/>, for up to ten seconds.</summary>
    private static LogEntry CollectUntilLogged(TestAppHost app, Exception failure)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (true)
        {
            var entry = app.Logs.Entries.FirstOrDefault(logged =>
                logged.Exception is AggregateException aggregate && aggregate.InnerExceptions.Contains(failure));
            if (entry is not null)
            {
                return entry;
            }

            Assert.True(DateTime.UtcNow < deadline, "The handler never logged the unobserved task exception.");
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    private sealed class FixedLogFolder(string path) : ILogFolderSource
    {
        public string? LogDirectory => path;
    }

    private static void AssertLoggedAndShown(TestAppHost app, Window window, Exception failure, string source)
    {
        // Filtered by exception: the TaskScheduler event is process-wide, so a faulted task from
        // another test can be finalized while this handler is installed.
        var entry = Assert.Single(app.Logs.Entries, entry => ReferenceEquals(entry.Exception, failure));
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Contains(source, entry.Message, StringComparison.Ordinal);
        Assert.EndsWith(nameof(GlobalExceptionHandler), entry.Category, StringComparison.Ordinal);

        var surface = app.Get<ErrorSurface>();
        Assert.True(surface.HasError);
        Assert.Equal(app.Get<GlobalExceptionHandler>().DescribeForUser(failure), surface.Message);
        Assert.Equal(BannerSeverity.Error, surface.Severity);
        Assert.True(window.FindControl<Border>("ErrorBanner")!.IsVisible);
    }

    private static void AssertUiThreadStillRuns(Window window)
    {
        var ran = false;
        Dispatcher.UIThread.Post(() => ran = true);
        Dispatcher.UIThread.RunJobs();

        Assert.True(ran);
        Assert.True(window.IsVisible);
    }
}
