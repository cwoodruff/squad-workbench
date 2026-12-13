using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Workbench.Core.Settings;

namespace Workbench.Tests.Settings;

/// <summary>The settings schema and its defaults (FR-27, WB-020).</summary>
public sealed class WorkbenchSettingsTests
{
    [Fact]
    public void DefaultsAreTheSpecifiedOnes()
    {
        var defaults = WorkbenchSettings.Defaults;

        Assert.Equal(1, defaults.SchemaVersion);
        Assert.Equal(4, defaults.SessionLimit);
        Assert.False(defaults.StartAtLogin);
        Assert.True(defaults.Notifications);
        Assert.False(defaults.FollowExternalSquadState);
        Assert.Null(defaults.DenyAfterTimeout);
        Assert.Equal(LogLevel.Information, defaults.LogLevel);
        Assert.Empty(defaults.Validate());
    }

    [Fact]
    public void SchemaHasExactlyTheFr27SettingsAndTheVersion()
    {
        var names = typeof(WorkbenchSettings).GetProperties()
            .Where(property => property.DeclaringType == typeof(WorkbenchSettings) && !property.GetMethod!.IsStatic)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal);

        Assert.Equal(
            [
                nameof(WorkbenchSettings.DenyAfterTimeout),
                nameof(WorkbenchSettings.FollowExternalSquadState),
                nameof(WorkbenchSettings.LogLevel),
                nameof(WorkbenchSettings.Notifications),
                nameof(WorkbenchSettings.SchemaVersion),
                nameof(WorkbenchSettings.SessionLimit),
                nameof(WorkbenchSettings.StartAtLogin),
            ],
            names);
    }

    [Fact]
    public void SettingsHaveNoPublicSetters()
    {
        var settable = typeof(WorkbenchSettings).GetProperties()
            .Where(property => property.SetMethod is { } setter
                && !setter.ReturnParameter.GetRequiredCustomModifiers().Any(modifier => modifier.FullName == "System.Runtime.CompilerServices.IsExternalInit"))
            .Select(property => property.Name)
            .ToList();

        Assert.Empty(settable);
    }

    private static readonly Dictionary<string, (string Setting, WorkbenchSettings Settings)> InvalidCases = new()
    {
        ["newer schema"] = ("SchemaVersion", WorkbenchSettings.Defaults with { SchemaVersion = 2 }),
        ["zero schema"] = ("SchemaVersion", WorkbenchSettings.Defaults with { SchemaVersion = 0 }),
        ["no sessions"] = ("SessionLimit", WorkbenchSettings.Defaults with { SessionLimit = 0 }),
        ["too many sessions"] = ("SessionLimit", WorkbenchSettings.Defaults with { SessionLimit = WorkbenchSettings.MaxSessionLimit + 1 }),
        ["zero deny-after"] = ("DenyAfterTimeout", WorkbenchSettings.Defaults with { DenyAfterTimeout = TimeSpan.Zero }),
        ["negative deny-after"] = ("DenyAfterTimeout", WorkbenchSettings.Defaults with { DenyAfterTimeout = TimeSpan.FromMinutes(-5) }),
        ["too long deny-after"] = ("DenyAfterTimeout", WorkbenchSettings.Defaults with { DenyAfterTimeout = TimeSpan.FromDays(2) }),
        ["undefined log level"] = ("LogLevel", WorkbenchSettings.Defaults with { LogLevel = (LogLevel)42 }),
    };

    public static TheoryData<string> InvalidSettings => [.. InvalidCases.Keys];

    [Theory]
    [MemberData(nameof(InvalidSettings))]
    [Trait("Security", "SEC-03")]
    public void ValidateNamesTheBadSetting(string caseName)
    {
        var (setting, settings) = InvalidCases[caseName];

        var problem = Assert.Single(settings.Validate());
        Assert.StartsWith(setting, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void BoundaryValuesAreValid()
    {
        Assert.Empty((WorkbenchSettings.Defaults with { SessionLimit = WorkbenchSettings.MinSessionLimit }).Validate());
        Assert.Empty((WorkbenchSettings.Defaults with { SessionLimit = WorkbenchSettings.MaxSessionLimit }).Validate());
        Assert.Empty((WorkbenchSettings.Defaults with { DenyAfterTimeout = WorkbenchSettings.MinDenyAfterTimeout }).Validate());
        Assert.Empty((WorkbenchSettings.Defaults with { DenyAfterTimeout = WorkbenchSettings.MaxDenyAfterTimeout }).Validate());
        Assert.Empty((WorkbenchSettings.Defaults with { LogLevel = LogLevel.None }).Validate());
    }

    [Fact]
    public void JsonRoundTripsEverySetting()
    {
        var settings = new WorkbenchSettings
        {
            SessionLimit = 7,
            StartAtLogin = true,
            Notifications = false,
            FollowExternalSquadState = true,
            DenyAfterTimeout = TimeSpan.FromMinutes(15),
            LogLevel = LogLevel.Debug,
        };

        var json = SettingsJsonContext.SerializeToString(settings);

        Assert.Contains("\"sessionLimit\": 7", json, StringComparison.Ordinal);
        Assert.Contains("\"logLevel\": \"Debug\"", json, StringComparison.Ordinal);
        Assert.Contains("\"denyAfterTimeout\": \"00:15:00\"", json, StringComparison.Ordinal);
        Assert.Equal(settings, Parse(json));
    }

    [Fact]
    public void MissingPropertiesKeepTheirDefaults()
    {
        var settings = Parse("""{ "sessionLimit": 2 }""");

        Assert.Equal(WorkbenchSettings.Defaults with { SessionLimit = 2 }, settings);
    }

    [Theory]
    [InlineData("""{ "sessionLimit": 2, "approveAll": true }""")]
    [InlineData("""{ "sessionLimit": 2, }""")]
    [InlineData("""{ /* comment */ "sessionLimit": 2 }""")]
    [InlineData("""{ "SessionLimit": 2 }""")]
    [InlineData("""{ "sessionLimit": "2" }""")]
    [InlineData("""{ "logLevel": 2 }""")]
    public void ParsingIsStrict(string json) =>
        Assert.ThrowsAny<JsonException>(() => Parse(json));

    private static WorkbenchSettings? Parse(string json) => SettingsJsonContext.Deserialize(Encoding.UTF8.GetBytes(json));
}
