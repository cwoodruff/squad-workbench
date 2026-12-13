using System.Reflection;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;

namespace Workbench.Tests.Approvals;

/// <summary>
/// The approval contract facts from ADR-0004: decisions are allow once or deny only (SEC-01,
/// D11), permission kinds are a closed set whose unknown member is always denied, approval ids
/// are minted per request, and unverified capabilities default to unsupported.
/// </summary>
public sealed class ApprovalContractTests
{
    [Fact]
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
        Assert.Equal(typeof(Task<ApprovalDecision>), request.ReturnType);
    }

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
