using System.Reflection;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Approvals;

/// <summary>
/// The approval contract facts from ADR-0004: decisions are allow once or deny only (SEC-01,
/// D11), permission kinds are a closed set whose unknown member is always denied, approval ids
/// are minted per request, and unverified capabilities default to unsupported. WB-012b adds the
/// <see cref="ApprovalResolution"/> that <see cref="IApprovalBroker.RequestAsync"/> returns, and
/// shows each outcome on the broker side of the contract with <see cref="FakeApprovalBroker"/>
/// (WB-035 owns the real broker).
/// </summary>
public sealed class ApprovalContractTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    [Trait("Security", "SEC-01")]
    public void ApprovalDecisionHasExactlyAllowOnceAndDeny()
    {
        var type = typeof(ApprovalDecision);

        Assert.True(type.IsSealed);
        Assert.All(
            type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance),
            constructor => Assert.True(constructor.IsPrivate, $"{constructor} is not private"));

        var exposed = type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(property => property.PropertyType == type)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal);

        // Every static field of the type, backing fields included: the only instances that exist.
        var instances = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(field => field.FieldType == type)
            .Select(field => field.GetValue(null))
            .Distinct()
            .ToList();

        Assert.Equal([nameof(ApprovalDecision.AllowOnce), nameof(ApprovalDecision.Deny)], exposed);
        Assert.Equal(2, instances.Count);
        Assert.Contains(ApprovalDecision.AllowOnce, instances);
        Assert.Contains(ApprovalDecision.Deny, instances);
        Assert.NotSame(ApprovalDecision.AllowOnce, ApprovalDecision.Deny);
        Assert.True(ApprovalDecision.AllowOnce.IsAllowOnce);
        Assert.False(ApprovalDecision.Deny.IsAllowOnce);
    }

    [Fact]
    public void ApprovalDecisionHasNoSettableState()
    {
        var settable = typeof(ApprovalDecision)
            .GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(property => property.SetMethod is not null)
            .Select(property => property.Name);

        Assert.Empty(settable);
    }

    [Fact]
    public void BrokerDecidesWithApprovalDecisionOnly()
    {
        var decide = typeof(IApprovalBroker).GetMethod(nameof(IApprovalBroker.Decide))!;
        var request = typeof(IApprovalBroker).GetMethod(nameof(IApprovalBroker.RequestAsync))!;

        Assert.Equal([typeof(ApprovalId), typeof(ApprovalDecision)], decide.GetParameters().Select(parameter => parameter.ParameterType));
        Assert.Equal(typeof(Task<ApprovalResolution>), request.ReturnType);
    }

    [Fact]
    public void ApprovalResolutionCarriesExactlyADecisionAndAState()
    {
        var properties = typeof(ApprovalResolution)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.Name != nameof(ApprovalResolution.IsValid))
            .ToDictionary(property => property.Name, property => property.PropertyType, StringComparer.Ordinal);

        Assert.True(typeof(ApprovalResolution).IsSealed);
        Assert.Equal(2, properties.Count);
        Assert.Equal(typeof(ApprovalDecision), properties[nameof(ApprovalResolution.Decision)]);
        Assert.Equal(typeof(ApprovalState), properties[nameof(ApprovalResolution.State)]);

        Assert.Equal(new ApprovalResolution(ApprovalDecision.AllowOnce, ApprovalState.Allowed), ApprovalResolution.Allowed);
        Assert.Equal(new ApprovalResolution(ApprovalDecision.Deny, ApprovalState.Denied), ApprovalResolution.Denied);
        Assert.Equal(new ApprovalResolution(ApprovalDecision.Deny, ApprovalState.Expired), ApprovalResolution.Expired);
        Assert.Equal(new ApprovalResolution(ApprovalDecision.Deny, ApprovalState.Cancelled), ApprovalResolution.Cancelled);
    }

    /// <summary>
    /// The valid pairs: AllowOnce only with Allowed; Deny with Denied, Expired or Cancelled; never
    /// Pending. Everything else, a null decision and an undefined state included, is not valid.
    /// </summary>
    [Fact]
    public void OnlyTheDocumentedPairsAreValidResolutions()
    {
        ApprovalDecision?[] decisions = [ApprovalDecision.AllowOnce, ApprovalDecision.Deny, null];
        ApprovalState[] states = [.. Enum.GetValues<ApprovalState>(), (ApprovalState)99];

        var valid = (
            from decision in decisions
            from state in states
            where new ApprovalResolution(decision!, state).IsValid
            select $"{decision?.ToString() ?? "null"}/{state}").ToList();

        Assert.Equal(["AllowOnce/Allowed", "Deny/Denied", "Deny/Expired", "Deny/Cancelled"], valid);
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    public async Task RequestAsyncReturnsAllowedOnlyAfterAllowOnceWhileTheRequestIsPending()
    {
        var broker = new FakeApprovalBroker();
        var request = Request(PermissionKind.Shell);

        var task = broker.RequestAsync(request, Ct);

        Assert.False(task.IsCompleted);
        Assert.Equal(request.Id, Assert.Single(broker.Pending).Id);

        broker.Decide(request.Id, ApprovalDecision.AllowOnce);

        var resolution = await task;
        Assert.Same(ApprovalDecision.AllowOnce, resolution.Decision);
        Assert.Equal(ApprovalState.Allowed, resolution.State);
        Assert.Empty(broker.Pending);
    }

    /// <summary>An AllowOnce that arrives once the request is no longer pending changes nothing.</summary>
    [Theory]
    [InlineData(ApprovalState.Denied)]
    [InlineData(ApprovalState.Expired)]
    [InlineData(ApprovalState.Cancelled)]
    public async Task AllowOnceAfterTheRequestLeftPendingIsIgnored(ApprovalState first)
    {
        var broker = new FakeApprovalBroker();
        using var cts = new CancellationTokenSource();
        var request = Request(PermissionKind.Shell);
        var task = broker.RequestAsync(request, cts.Token);

        switch (first)
        {
            case ApprovalState.Denied:
                broker.Decide(request.Id, ApprovalDecision.Deny);
                break;
            case ApprovalState.Expired:
                broker.Expire(request.Id);
                break;
            default:
                await cts.CancelAsync();
                break;
        }

        broker.Decide(request.Id, ApprovalDecision.AllowOnce);

        var resolution = await task;
        Assert.Same(ApprovalDecision.Deny, resolution.Decision);
        Assert.Equal(first, resolution.State);
        Assert.Equal(first, broker.StateOf(request.Id));
    }

    [Fact]
    public async Task AHumanDenyIsDenyDenied()
    {
        var broker = new FakeApprovalBroker();
        var request = Request(PermissionKind.Shell);
        var task = broker.RequestAsync(request, Ct);

        broker.Decide(request.Id, ApprovalDecision.Deny);

        Assert.Equal(ApprovalResolution.Denied, await task);
        Assert.Empty(broker.Pending);
    }

    [Theory]
    [InlineData(PermissionKind.Unknown)]
    [InlineData((PermissionKind)99)]
    public async Task AnAlwaysDeniedKindIsDenyDeniedAtOnceAndNeverPending(PermissionKind kind)
    {
        var broker = new FakeApprovalBroker();
        var request = Request(kind);

        var task = broker.RequestAsync(request, Ct);

        Assert.True(task.IsCompletedSuccessfully);
        Assert.Empty(broker.Pending);
        broker.Decide(request.Id, ApprovalDecision.AllowOnce);
        Assert.Equal(ApprovalResolution.Denied, await task);
        Assert.Equal(ApprovalState.Denied, broker.StateOf(request.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelledTokenIsDenyCancelledWithoutAnException(bool cancelledBeforeTheCall)
    {
        var broker = new FakeApprovalBroker();
        using var cts = new CancellationTokenSource();
        var request = Request(PermissionKind.Shell);
        if (cancelledBeforeTheCall)
        {
            await cts.CancelAsync();
        }

        var task = broker.RequestAsync(request, cts.Token);
        await cts.CancelAsync();

        var resolution = await task;
        Assert.Same(ApprovalDecision.Deny, resolution.Decision);
        Assert.Equal(ApprovalState.Cancelled, resolution.State);
        Assert.Empty(broker.Pending);
    }

    [Fact]
    [Trait("Security", "SEC-03")]
    public async Task AnExpiredRequestIsDenyExpired()
    {
        var broker = new FakeApprovalBroker();
        var request = Request(PermissionKind.Shell);
        var task = broker.RequestAsync(request, Ct);

        broker.Expire(request.Id);

        var resolution = await task;
        Assert.Same(ApprovalDecision.Deny, resolution.Decision);
        Assert.Equal(ApprovalState.Expired, resolution.State);
        Assert.Equal(ApprovalState.Expired, broker.StateOf(request.Id));
        Assert.Empty(broker.Pending);
    }

    private static ApprovalRequest Request(PermissionKind kind) => new()
    {
        Id = ApprovalId.New(),
        SessionId = "session",
        Kind = kind,
        RuntimeKind = kind.ToString(),
        Title = "title",
        RequestedAt = DateTimeOffset.UnixEpoch,
    };

    [Fact]
    public void PermissionKindsAreTheTwelveSdkKindsPlusUnknown()
    {
        string[] sdkKinds =
        [
            "shell", "url", "read", "write", "mcp", "custom-tool", "hook", "memory", "workflow",
            "extension-env-access", "extension-management", "extension-permission-access",
        ];

        Assert.Equal(sdkKinds.Order(StringComparer.Ordinal), PermissionKinds.WireNames.Order(StringComparer.Ordinal));
        Assert.Equal(sdkKinds.Length + 1, Enum.GetValues<PermissionKind>().Length);
        Assert.Equal(PermissionKind.Unknown, default);

        var mapped = sdkKinds.Select(PermissionKinds.FromWireName).ToList();
        Assert.DoesNotContain(PermissionKind.Unknown, mapped);
        Assert.Equal(sdkKinds.Length, mapped.Distinct().Count());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("SHELL")]
    [InlineData(" shell")]
    [InlineData("approve-all")]
    public void AnyOtherKindNameIsUnknown(string? wireName)
    {
        Assert.Equal(PermissionKind.Unknown, PermissionKinds.FromWireName(wireName));
    }

    [Fact]
    public void OnlyUnknownAndUndefinedKindsAreAlwaysDenied()
    {
        Assert.True(PermissionKinds.IsAlwaysDenied(PermissionKind.Unknown));
        Assert.True(PermissionKinds.IsAlwaysDenied((PermissionKind)99));
        Assert.All(
            Enum.GetValues<PermissionKind>().Where(kind => kind != PermissionKind.Unknown),
            kind => Assert.False(PermissionKinds.IsAlwaysDenied(kind)));
    }

    [Fact]
    public void ApprovalIdsAreMintedUniqueAndDefaultIsInvalid()
    {
        var first = ApprovalId.New();
        var second = ApprovalId.New();

        Assert.True(first.IsValid);
        Assert.NotEqual(first, second);
        Assert.False(default(ApprovalId).IsValid);
    }

    [Fact]
    public void ApprovalStatesAreThe29States()
    {
        Assert.Equal(
            ["Pending", "Allowed", "Denied", "Expired", "Cancelled"],
            Enum.GetNames<ApprovalState>());
    }

    [Fact]
    public void EveryCapabilityDefaultsToUnsupported()
    {
        var capabilities = new RuntimeCapabilities();

        var supported = typeof(RuntimeCapabilities).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.PropertyType == typeof(bool) && (bool)property.GetValue(capabilities)!)
            .Select(property => property.Name);

        Assert.Empty(supported);
        Assert.Empty(capabilities.VerifiedPermissionKinds);
        Assert.Equal(MemberAttribution.None, capabilities.MemberAttribution);
        Assert.Equal(capabilities, RuntimeCapabilities.None);
    }
}
