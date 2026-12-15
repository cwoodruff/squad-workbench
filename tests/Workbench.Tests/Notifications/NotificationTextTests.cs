using Workbench.Core.Approvals;
using Workbench.Core.Notifications;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Notifications;

/// <summary>WB-043, SEC-10: notification text is fixed words plus a visible, shortened project name.</summary>
public sealed class NotificationTextTests
{
    private static ApprovalRequest Request(PermissionKind kind = PermissionKind.Shell) => new()
    {
        Id = ApprovalId.New(),
        SessionId = "s",
        Kind = kind,
        RuntimeKind = "shell",
        Title = "TITLE-FROM-AGENT",
        CommandOrTarget = "COMMAND-FROM-AGENT",
        RequestedAt = ManualTimeProvider.DefaultStart,
    };

    [Fact]
    [Trait("Security", "SEC-10")]
    public void TheProjectNameIsMadeVisibleSoControlAndBidiCharactersCannotHideAnything()
    {
        var notification = NotificationText.ForApproval(Request(), "/work/pro\nject\u202Egpj.exe");

        Assert.DoesNotContain('\n', notification.Body);
        Assert.DoesNotContain('\u202E', notification.Body);
        Assert.Contains("\\n", notification.Body, StringComparison.Ordinal);
        Assert.Contains("\\u{202E}", notification.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void ALongProjectNameIsShortenedWithoutSplittingASurrogatePair()
    {
        var name = new string('a', 58) + "😀😀😀";

        var project = NotificationText.Project("/work/" + name);

        Assert.True(project.Length <= 60);
        Assert.EndsWith("…", project, StringComparison.Ordinal);
        Assert.False(char.IsHighSurrogate(project[^2]), "a high surrogate was left without its low half");
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    public void AnEmptyProjectStillReadsAsWords(string directory) =>
        Assert.False(string.IsNullOrWhiteSpace(NotificationText.Project(directory)));

    [Fact]
    public void ApprovalAndInputNotificationsHaveDistinctStableKeys()
    {
        var request = Request();
        var id = SessionId.New();
        var at = ManualTimeProvider.DefaultStart;

        Assert.Equal(NotificationText.ForApproval(request, "/a").Key, NotificationText.ForApproval(request, "/b").Key);
        Assert.NotEqual(NotificationText.ForInput(id, at, "/a").Key, NotificationText.ForInput(id, at.AddSeconds(1), "/a").Key);
        Assert.NotEqual(NotificationText.ForApproval(request, "/a").Key, NotificationText.ForInput(id, at, "/a").Key);
    }

    [Fact]
    public void TheNullServiceReportsUnsupportedWithItsReasonAndRaisesNothing()
    {
        var service = new NullNotificationService("because");

        Assert.False(service.IsSupported);
        Assert.Equal("because", service.UnsupportedReason);
        Assert.Equal(NotificationAuthorization.NotApplicable, service.Authorization);
        Assert.True(service.NotifyAsync(new Notification("k", "t", "b"), TestContext.Current.CancellationToken).IsCompletedSuccessfully);
        Assert.Throws<ArgumentException>(() => new NullNotificationService(" "));
    }
}
