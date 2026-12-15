using Microsoft.Extensions.DependencyInjection;
using Workbench.App.Platform;
using Workbench.App.ViewModels;
using Workbench.Core.Notifications;
using Workbench.Tests.App;

namespace Workbench.Tests.Notifications;

/// <summary>WB-043, spec 2.12: Labs only inside a .app bundle; unsupported with a reason otherwise; permission never "allowed".</summary>
public sealed class MacOSNotificationServiceTests
{
    private const string Bundled = "/Applications/Squad Workbench.app/Contents/MacOS/";

    private sealed class FakeSink(bool registered = true) : INativeNotificationSink
    {
        public List<(string Key, string Title, string Body)> Shown { get; } = [];

        public bool IsRegistered => registered;

        public void Show(string key, string title, string body) => Shown.Add((key, title, body));
    }

    [Theory]
    [InlineData("/Applications/Squad Workbench.app/Contents/MacOS/", true)]
    [InlineData("/Users/me/Apps/Workbench.APP/Contents/MacOS", true)]
    [InlineData("/Users/me/src/squad-workbench/src/Workbench.App/bin/Debug/net10.0/", false)]
    [InlineData("/Users/me/Workbench.app/bin/", false)]
    [InlineData("/Users/me/.app/Contents/", false)]
    [InlineData("/Users/me/x.app/Resources/Contents/", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ABundleIsRecognisedByItsContentsFolder(string? baseDirectory, bool expected) =>
        Assert.Equal(expected, MacOSBundle.IsInsideAppBundle(baseDirectory));

    [Fact]
    public void OutsideABundleTheServiceIsUnsupportedWithTheReasonAndTheBackendIsNeverTouched()
    {
        var created = false;

        var service = MacOSNotificationService.Create("/Users/me/bin/Debug/net10.0/", () =>
        {
            created = true;
            return new FakeSink();
        });

        Assert.False(created);
        Assert.False(service.IsSupported);
        Assert.Equal(MacOSNotificationService.NoBundleReason, service.UnsupportedReason);
        Assert.Contains(".app bundle", service.UnsupportedReason, StringComparison.Ordinal);
    }

    [Fact]
    public void InsideABundleWithoutARegisteredBackendThePlatformCheckFailed()
    {
        var service = MacOSNotificationService.Create(Bundled, () => new FakeSink(registered: false));

        Assert.False(service.IsSupported);
        Assert.Equal(MacOSNotificationService.PlatformCheckFailedReason, service.UnsupportedReason);
    }

    [Fact]
    public void ABackendThatThrowsOnCreationIsUnsupportedNotACrash()
    {
        var service = MacOSNotificationService.Create(Bundled, () => throw new DllNotFoundException("native"));

        Assert.False(service.IsSupported);
        Assert.Equal(MacOSNotificationService.PlatformCheckFailedReason, service.UnsupportedReason);
    }

    [Fact]
    public async Task InsideABundleItShowsTheNotificationAndReportsTheAuthorizationAsUnknownNeverAllowed()
    {
        var sink = new FakeSink();
        var service = MacOSNotificationService.Create(Bundled, () => sink);

        await service.NotifyAsync(new Notification("approval:1", "Approval needed", "proj: waiting"), TestContext.Current.CancellationToken);

        Assert.True(service.IsSupported);
        Assert.Null(service.UnsupportedReason);
        Assert.Equal(NotificationAuthorization.Unknown, service.Authorization);
        Assert.Equal(("approval:1", "Approval needed", "proj: waiting"), Assert.Single(sink.Shown));
    }

    [Fact]
    public void TheStatusTextSaysUnsupportedWithTheReasonOrUnknownAndNeverAllowed()
    {
        var unsupported = NotificationStatusText.Describe(new NullNotificationService("no bundle"), settingOn: true);
        Assert.Equal("Notifications are unsupported: no bundle", unsupported);

        var supported = MacOSNotificationService.Create(Bundled, () => new FakeSink());
        var on = NotificationStatusText.Describe(supported, settingOn: true);
        var off = NotificationStatusText.Describe(supported, settingOn: false);

        Assert.Contains("unknown", on, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("System Settings > Notifications", on, StringComparison.Ordinal);
        Assert.Contains("turned on", on, StringComparison.Ordinal);
        Assert.Contains("turned off", off, StringComparison.Ordinal);
        Assert.DoesNotContain("allowed", on + off, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SettingsAndDoctorSayTheServiceIsUnsupportedAndWhyWhenRunWithoutABundle()
    {
        // The test host runs from a bin folder, so the real macOS selection must land on the null service.
        using var app = new TestAppHost();

        var settings = app.Get<SettingsViewModel>();
        var doctor = app.Get<DoctorViewModel>();

        Assert.False(app.Get<INotificationService>().IsSupported);
        Assert.Contains(MacOSNotificationService.NoBundleReason, settings.NotificationStatus, StringComparison.Ordinal);
        Assert.Equal(settings.NotificationStatus, doctor.NotificationStatus);
    }

    [Theory]
    [InlineData("Windows")]
    [InlineData("Linux")]
    public void WindowsAndLinuxReportUnsupportedUntilTheirImplementations(string name)
    {
        var system = Enum.Parse<HostOperatingSystem>(name);
        var services = new ServiceCollection();
        services.AddPlatformServices(system);
        using var provider = services.BuildServiceProvider();

        var service = provider.GetRequiredService<INotificationService>();

        Assert.False(service.IsSupported);
        Assert.False(string.IsNullOrWhiteSpace(service.UnsupportedReason));
    }
}
