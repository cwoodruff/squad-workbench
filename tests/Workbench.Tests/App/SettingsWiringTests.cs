using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Workbench.Core;
using Workbench.Core.Approvals;
using Workbench.Core.Diagnostics;
using Workbench.Core.Notifications;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Core.Settings;
using Workbench.Tests.App.Sessions;

namespace Workbench.Tests.App;

/// <summary>
/// #189: the composition root binds the real settings store to what it drives. These tests build
/// the app's own host (<c>AppHost</c>) over a temporary user-data root and change the setting
/// through the store, as the settings screen will.
/// </summary>
public sealed class SettingsWiringTests
{
    private static readonly Action<ILogger, Exception?> BeforeTrace = LoggerMessage.Define(LogLevel.Trace, new EventId(1), "marker-before-trace");
    private static readonly Action<ILogger, Exception?> AfterTrace = LoggerMessage.Define(LogLevel.Trace, new EventId(2), "marker-after-trace");
    private static readonly Action<ILogger, Exception?> AfterWarning = LoggerMessage.Define(LogLevel.Warning, new EventId(3), "marker-after-warning");

    private sealed class RecordingNotifications : INotificationService
    {
        public List<Notification> Sent { get; } = [];

        public bool IsSupported => true;

        public string? UnsupportedReason => null;

        public NotificationAuthorization Authorization => NotificationAuthorization.Unknown;

        public Task NotifyAsync(Notification notification, CancellationToken cancellationToken = default)
        {
            Sent.Add(notification);
            return Task.CompletedTask;
        }
    }

    private sealed class UnreadableSettings : IWorkbenchSettingsReader
    {
        public bool NotificationsEnabled => throw new IOException("The settings cannot be read.");
    }

    private static void RaiseApproval(TestAppHost app)
    {
        var id = SessionId.New();
        app.Sessions.Raise(SessionNotificationKind.Added, FakeSessionManager.Info(id, SessionStatus.AwaitingApproval, "/work/project", pendingApprovals: 1));
        var request = new ApprovalRequest
        {
            Id = ApprovalId.New(),
            SessionId = "runtime-" + Guid.NewGuid(),
            Kind = PermissionKind.Shell,
            RuntimeKind = "shell",
            Title = "Run a command",
            CommandOrTarget = "ls",
            RequestedAt = DateTimeOffset.UtcNow,
        };
        app.Sessions.Origins = r => r.SessionId == request.SessionId ? new ApprovalOrigin(id, ApprovalMember.Coordinator) : null;
        _ = app.Get<IApprovalBroker>().RequestAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task TurningTheSettingOffInTheRealStoreStopsNotificationsAndTurningItOnResumesThem()
    {
        var service = new RecordingNotifications();
        using var app = new TestAppHost(services => services.AddSingleton<INotificationService>(service));
        await app.Host.StartAsync(TestContext.Current.CancellationToken);
        var store = app.Get<ISettingsStore>();
        _ = app.Get<NeedsYouNotifier>();

        // The default setting is on.
        RaiseApproval(app);
        Assert.Single(service.Sent);

        await store.SaveAsync(store.Current with { Notifications = false }, TestContext.Current.CancellationToken);
        RaiseApproval(app);
        Assert.Single(service.Sent);

        await store.SaveAsync(store.Current with { Notifications = true }, TestContext.Current.CancellationToken);
        RaiseApproval(app);
        Assert.Equal(2, service.Sent.Count);
    }

    [Fact]
    public async Task ASettingSavedBeforeStartUpIsHonouredFromTheFirstApproval()
    {
        var service = new RecordingNotifications();
        using var app = new TestAppHost(services => services.AddSingleton<INotificationService>(service));
        app.Root.WriteSettingsFile("""{ "schemaVersion": 1, "notifications": false }""");
        await app.Host.StartAsync(TestContext.Current.CancellationToken);
        _ = app.Get<NeedsYouNotifier>();

        RaiseApproval(app);

        Assert.False(app.Get<Workbench.App.Platform.INotificationSetting>().IsOn);
        Assert.Empty(service.Sent);
    }

    [Fact]
    public async Task ASettingThatCannotBeReadSendsNoNotification()
    {
        var service = new RecordingNotifications();
        using var app = new TestAppHost(services =>
        {
            services.AddSingleton<INotificationService>(service);
            services.AddSingleton<IWorkbenchSettingsReader, UnreadableSettings>();
        });
        await app.Host.StartAsync(TestContext.Current.CancellationToken);
        _ = app.Get<NeedsYouNotifier>();

        RaiseApproval(app);

        Assert.Empty(service.Sent);
    }

    [Fact]
    public async Task TheLogLevelSettingDrivesTheFileLogThroughTheLevelSwitch()
    {
        string logFile;
        using (var app = new TestAppHost())
        {
            await app.Host.StartAsync(TestContext.Current.CancellationToken);
            var store = app.Get<ISettingsStore>();
            var levelSwitch = app.Get<LogLevelSwitch>();
            var logger = app.Get<ILoggerFactory>().CreateLogger("wiring");
            logFile = app.Get<RollingFileLoggerProvider>().ActiveFile;

            Assert.Equal(LogLevel.Information, levelSwitch.MinimumLevel);
            BeforeTrace(logger, null);

            await store.SaveAsync(store.Current with { LogLevel = LogLevel.Trace }, TestContext.Current.CancellationToken);
            Assert.Equal(LogLevel.Trace, levelSwitch.MinimumLevel);
            AfterTrace(logger, null);

            await store.SaveAsync(store.Current with { LogLevel = LogLevel.Error }, TestContext.Current.CancellationToken);
            Assert.Equal(LogLevel.Error, levelSwitch.MinimumLevel);
            AfterWarning(logger, null);

            await app.Host.StopAsync(TestContext.Current.CancellationToken);
            app.Host.Dispose();
            var text = await File.ReadAllTextAsync(logFile, TestContext.Current.CancellationToken);
            Assert.DoesNotContain("marker-before-trace", text, StringComparison.Ordinal);
            Assert.Contains("marker-after-trace", text, StringComparison.Ordinal);
            Assert.DoesNotContain("marker-after-warning", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ALogLevelSavedBeforeStartUpIsTheLevelOnceTheHostHasStarted()
    {
        using var app = new TestAppHost();
        app.Root.WriteSettingsFile("""{ "schemaVersion": 1, "logLevel": "Debug" }""");

        await app.Host.StartAsync(TestContext.Current.CancellationToken);

        Assert.Equal(LogLevel.Debug, app.Get<LogLevelSwitch>().MinimumLevel);
    }
}
