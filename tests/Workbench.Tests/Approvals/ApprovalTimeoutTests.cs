using Workbench.Core.Approvals;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Approvals;

/// <summary>
/// WB-045: the optional deny-after timeout, on a controlled clock. Off by default; on, it ends an
/// unanswered request as Expired (a denial). Nothing here can end a request as allowed.
/// </summary>
public sealed class ApprovalTimeoutTests
{
    private static ApprovalRequest Request(PermissionKind kind = PermissionKind.Shell) => new()
    {
        Id = ApprovalId.New(),
        SessionId = "s",
        Kind = kind,
        RuntimeKind = kind.ToString(),
        Title = "t",
        CommandOrTarget = "dotnet build",
        RequestedAt = DateTimeOffset.UnixEpoch,
    };

    [Fact]
    [Trait("Security", "SEC-03")]
    public void WithTheSettingOffAnApprovalStaysPendingIndefinitely()
    {
        var time = new ManualTimeProvider();
        var broker = new ApprovalBroker(time, () => null);
        var task = broker.RequestAsync(Request(), CancellationToken.None);

        time.Advance(TimeSpan.FromDays(365));

        Assert.False(task.IsCompleted);
        Assert.Single(broker.Pending);
        Assert.Null(broker.Pending[0].ExpiresAt);
        Assert.Equal(0, time.ArmedTimerCount);
    }

    [Fact]
    [Trait("Security", "SEC-03")]
    public void TheDefaultBrokerNeverExpires()
    {
        var broker = new ApprovalBroker();
        var task = broker.RequestAsync(Request(), CancellationToken.None);

        Assert.False(task.IsCompleted);
        Assert.Null(broker.Pending[0].ExpiresAt);
    }

    [Fact]
    [Trait("Security", "SEC-03")]
    public async Task WithTheSettingOnTheApprovalIsDeniedExactlyAtTheConfiguredTime()
    {
        var time = new ManualTimeProvider();
        var broker = new ApprovalBroker(time, () => TimeSpan.FromMinutes(5));
        var request = Request();
        var task = broker.RequestAsync(request, CancellationToken.None);
        Assert.Equal(time.GetUtcNow() + TimeSpan.FromMinutes(5), broker.Pending[0].ExpiresAt);

        time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        Assert.False(task.IsCompleted);

        time.Advance(TimeSpan.FromTicks(1));
        var resolution = await task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(ApprovalResolution.Expired, resolution);
        Assert.Equal(ApprovalState.Expired, resolution.State);
        Assert.Equal(ApprovalDecision.Deny, resolution.Decision);
        Assert.Empty(broker.Pending);
        Assert.Equal(0, time.ArmedTimerCount);
    }

    [Fact]
    public async Task ADecisionBeforeTheTimeoutWinsAndTheTimerIsDisarmed()
    {
        var time = new ManualTimeProvider();
        var broker = new ApprovalBroker(time, () => TimeSpan.FromMinutes(5));
        var request = Request();
        var task = broker.RequestAsync(request, CancellationToken.None);

        broker.Decide(request.Id, ApprovalDecision.AllowOnce);
        time.Advance(TimeSpan.FromHours(1));

        Assert.Equal(ApprovalState.Allowed, (await task).State);
        Assert.Equal(0, time.ArmedTimerCount);
    }

    [Fact]
    public async Task EachRequestHasItsOwnTimeoutAndTheSettingIsReadPerRequest()
    {
        var time = new ManualTimeProvider();
        TimeSpan? setting = TimeSpan.FromMinutes(2);
        var broker = new ApprovalBroker(time, () => setting);
        var first = broker.RequestAsync(Request(), CancellationToken.None);
        time.Advance(TimeSpan.FromMinutes(1));
        setting = TimeSpan.FromMinutes(10);
        var second = broker.RequestAsync(Request(), CancellationToken.None);
        setting = null;
        var third = broker.RequestAsync(Request(), CancellationToken.None);

        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(ApprovalState.Expired, (await first).State);
        Assert.False(second.IsCompleted);

        time.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(ApprovalState.Expired, (await second).State);
        Assert.False(third.IsCompleted);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(30)]
    [InlineData(60 * 24 * 60 + 1)]
    public void AnOutOfRangeSettingIsNoTimeoutNeverAnAutomaticOutcome(int seconds)
    {
        var time = new ManualTimeProvider();
        var broker = new ApprovalBroker(time, () => TimeSpan.FromSeconds(seconds));
        var task = broker.RequestAsync(Request(), CancellationToken.None);

        time.Advance(TimeSpan.FromDays(30));

        Assert.False(task.IsCompleted);
    }

    [Fact]
    public void ASettingSourceThatThrowsMeansNoTimeout()
    {
        var broker = new ApprovalBroker(new ManualTimeProvider(), () => throw new InvalidOperationException("settings broke"));

        Assert.False(broker.RequestAsync(Request(), CancellationToken.None).IsCompleted);
    }

    /// <summary>The criterion "no setting, flag or code path expires into an allow": whatever the timeout and kind, the only completed state a timer can produce is Expired, a denial.</summary>
    [Theory]
    [InlineData(PermissionKind.Shell)]
    [InlineData(PermissionKind.Url)]
    [InlineData(PermissionKind.Read)]
    [InlineData(PermissionKind.Write)]
    [InlineData(PermissionKind.Mcp)]
    public async Task NoKindOrTimeoutExpiresIntoAnAllow(PermissionKind kind)
    {
        var time = new ManualTimeProvider();
        var broker = new ApprovalBroker(time, () => TimeSpan.FromMinutes(1));
        var task = broker.RequestAsync(Request(kind), CancellationToken.None);

        time.Advance(TimeSpan.FromMinutes(1));
        var resolution = await task;

        Assert.False(resolution.IsAllow());
        Assert.Equal(ApprovalState.Expired, resolution.State);
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    [Trait("Security", "SEC-03")]
    public void TheBrokersPublicSurfaceHasNoWayToAllowByTimeout()
    {
        var parameters = typeof(ApprovalBroker).GetConstructors()
            .SelectMany(constructor => constructor.GetParameters())
            .Select(parameter => parameter.ParameterType)
            .Distinct()
            .OrderBy(type => type.Name, StringComparer.Ordinal);

        Assert.Equal([typeof(Func<TimeSpan?>), typeof(TimeProvider)], parameters.Order(Comparer<Type>.Create((a, b) => string.CompareOrdinal(a.Name, b.Name))));
    }
}

internal static class ResolutionExtensions
{
    public static bool IsAllow(this ApprovalResolution resolution) =>
        resolution.State == ApprovalState.Allowed || ReferenceEquals(resolution.Decision, ApprovalDecision.AllowOnce);
}
