using Microsoft.Extensions.Logging.Abstractions;
using Workbench.Core.Approvals;
using Workbench.Core.Notifications;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Tests.App.Sessions;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Notifications;

/// <summary>WB-043: one notification per approval or awaiting-input item, none while the setting is off, no agent text in them.</summary>
public sealed class NeedsYouNotifierTests : IDisposable
{
    private const string Secret = "rm -rf ~/secret-project-data";

    private readonly FakeSessionManager _manager = new();
    private readonly ApprovalBroker _broker = new();
    private readonly NeedsYouList _list;
    private readonly RecordingNotifications _service = new();
    private readonly List<NeedsYouNotifier> _notifiers = [];
    private bool _enabled = true;

    public NeedsYouNotifierTests() => _list = new NeedsYouList(_manager, _broker);

    public void Dispose()
    {
        foreach (var notifier in _notifiers)
        {
            notifier.Dispose();
        }

        _list.Dispose();
    }

    private sealed class RecordingNotifications(bool supported = true) : INotificationService
    {
        public List<Notification> Sent { get; } = [];

        public Exception? Failure { get; set; }

        public bool IsSupported => supported;

        public string? UnsupportedReason => supported ? null : "test";

        public NotificationAuthorization Authorization => NotificationAuthorization.Unknown;

        public Task NotifyAsync(Notification notification, CancellationToken cancellationToken = default)
        {
            Sent.Add(notification);
            return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
        }
    }

    private NeedsYouNotifier Start(INotificationService? service = null)
    {
        var notifier = new NeedsYouNotifier(_list, _manager, service ?? _service, () => _enabled, NullLogger<NeedsYouNotifier>.Instance);
        _notifiers.Add(notifier);
        return notifier;
    }

    private (SessionId Id, ApprovalRequest Request) Ask(string directory = "/work/project", string title = "Run " + Secret, string command = Secret, SessionId? existing = null)
    {
        var id = existing ?? SessionId.New();
        if (existing is null)
        {
            _manager.Raise(SessionNotificationKind.Added, FakeSessionManager.Info(id, SessionStatus.AwaitingApproval, directory, pendingApprovals: 1));
        }

        var request = new ApprovalRequest
        {
            Id = ApprovalId.New(),
            SessionId = "runtime-" + Guid.NewGuid(),
            Kind = PermissionKind.Shell,
            RuntimeKind = "shell",
            Title = title,
            CommandOrTarget = command,
            Paths = ["/etc/passwd"],
            Urls = ["https://evil.example/x"],
            RequestedAt = ManualTimeProvider.DefaultStart,
        };
        _manager.Origins = r => r.SessionId == request.SessionId ? new ApprovalOrigin(id, ApprovalMember.Coordinator) : null;
        _ = _broker.RequestAsync(request, TestContext.Current.CancellationToken);
        return (id, request);
    }

    [Fact]
    public void AnApprovalRaisesOneNotificationEvenWhenTheListChangesAgain()
    {
        Start();

        var (id, _) = Ask();
        Assert.Single(_service.Sent);

        // Unrelated changes re-raise the list's Changed event; the approval is not announced again.
        _manager.Raise(SessionNotificationKind.Changed, FakeSessionManager.Info(id, SessionStatus.AwaitingApproval, "/work/project", pendingApprovals: 1, at: ManualTimeProvider.DefaultStart.AddMinutes(1)));
        Ask(existing: id);

        Assert.Equal(2, _service.Sent.Count);
        Assert.Equal(2, _service.Sent.Select(n => n.Key).Distinct().Count());
    }

    [Fact]
    [Trait("Security", "SEC-10")]
    public void ANotificationNeverCarriesTheCommandTitlePathsOrUrls()
    {
        Start();

        Ask();

        var sent = Assert.Single(_service.Sent);
        var text = sent.Title + "\n" + sent.Body;
        Assert.DoesNotContain("rm -rf", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-project-data", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/etc/passwd", text, StringComparison.Ordinal);
        Assert.DoesNotContain("evil.example", text, StringComparison.Ordinal);
        Assert.Contains("project", sent.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void ASessionThatStartsAwaitingInputRaisesOneNotificationPerWait()
    {
        Start();
        var id = SessionId.New();
        var first = new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

        _manager.Raise(SessionNotificationKind.Added, FakeSessionManager.Info(id, SessionStatus.AwaitingInput, "/work/app", at: first));
        _manager.Raise(SessionNotificationKind.Changed, FakeSessionManager.Info(id, SessionStatus.AwaitingInput, "/work/app", at: first));
        Assert.Single(_service.Sent);
        Assert.Equal("Session needs you", _service.Sent[0].Title);

        // It runs, then waits again: a new item.
        _manager.Raise(SessionNotificationKind.Changed, FakeSessionManager.Info(id, SessionStatus.Running, "/work/app", at: first.AddMinutes(1)));
        _manager.Raise(SessionNotificationKind.Changed, FakeSessionManager.Info(id, SessionStatus.AwaitingInput, "/work/app", at: first.AddMinutes(2)));

        Assert.Equal(2, _service.Sent.Count);
    }

    [Fact]
    public void WithTheSettingOffNothingIsRaisedAndTurningItOnDoesNotReplayOldItems()
    {
        Start();
        _enabled = false;

        Ask();
        Assert.Empty(_service.Sent);

        _enabled = true;
        _manager.Raise(SessionNotificationKind.Changed, FakeSessionManager.Info(SessionId.New(), SessionStatus.Running));
        Assert.Empty(_service.Sent);

        Ask();
        Assert.Single(_service.Sent);
    }

    [Fact]
    public void AnUnsupportedServiceIsNeverCalled()
    {
        var service = new RecordingNotifications(supported: false);
        Start(service);

        Ask();

        Assert.Empty(service.Sent);
    }

    [Fact]
    public void AFailureToNotifyIsAbsorbed()
    {
        _service.Failure = new InvalidOperationException("backend down");
        Start();

        var exception = Record.Exception(() => Ask());

        Assert.Null(exception);
        Assert.Single(_service.Sent);
    }

    [Fact]
    public void AFailureWhileWorkingOutNotificationsNeverEscapesIntoTheChangeEventOrStartup()
    {
        _manager.FindFailure = new InvalidOperationException("lookup failed");
        var startup = Record.Exception(() => Start());
        Assert.Null(startup);

        var exception = Record.Exception(() => Ask());

        Assert.Null(exception);
        Assert.Empty(_service.Sent);
    }

    [Fact]
    public void ADisposedNotifierRaisesNothing()
    {
        var notifier = Start();
        notifier.Dispose();

        Ask();

        Assert.Empty(_service.Sent);
    }

    [Fact]
    public void AnItemThatWasAlreadyWaitingWhenTheNotifierStartedIsAnnouncedOnce()
    {
        Ask();

        Start();

        Assert.Single(_service.Sent);
    }
}
