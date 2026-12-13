using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Workbench.App.Services;

namespace Workbench.Tests.App;

/// <summary>
/// WB-029 acceptance: an unhandled exception in a view model is logged and does not crash the
/// app. The exceptions are raised the way a view model raises them: from a command executed on
/// the UI thread, synchronously and after an await.
/// </summary>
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
        var text = GlobalExceptionHandler.DescribeForUser(new InvalidOperationException("secret-looking detail"));

        Assert.Contains(nameof(InvalidOperationException), text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-looking detail", text, StringComparison.Ordinal);
        Assert.Contains("still running", text, StringComparison.Ordinal);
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
        Assert.Equal(GlobalExceptionHandler.DescribeForUser(failure), surface.Message);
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
