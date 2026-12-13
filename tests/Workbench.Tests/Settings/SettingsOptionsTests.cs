using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Workbench.Core.Settings;

namespace Workbench.Tests.Settings;

/// <summary>Settings exposed through the options pattern with change notification (WB-020).</summary>
public sealed class SettingsOptionsTests : IDisposable
{
    private readonly SettingsTestRoot _root = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _root.Dispose();

    private ServiceProvider BuildProvider(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IUserDirectories>(_root.Directories);
        configure?.Invoke(services);
        services.AddWorkbenchSettings();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [Fact]
    public async Task CurrentValueIsTheStoredSettings()
    {
        _root.WriteSettingsFile("""{ "sessionLimit": 3, "startAtLogin": true }""");
        await using var provider = BuildProvider();

        var monitor = provider.GetRequiredService<IOptionsMonitor<WorkbenchSettings>>();

        Assert.Equal(WorkbenchSettings.Defaults with { SessionLimit = 3, StartAtLogin = true }, monitor.CurrentValue);
        Assert.Same(monitor.CurrentValue, provider.GetRequiredService<IOptions<WorkbenchSettings>>().Value);
    }

    [Fact]
    public async Task SaveRaisesOnChangeWithTheNewValue()
    {
        await using var provider = BuildProvider();
        var store = provider.GetRequiredService<ISettingsStore>();
        var monitor = provider.GetRequiredService<IOptionsMonitor<WorkbenchSettings>>();
        Assert.Equal(WorkbenchSettings.Defaults, monitor.CurrentValue);

        var changes = new List<WorkbenchSettings>();
        using var subscription = monitor.OnChange(changes.Add);

        var updated = WorkbenchSettings.Defaults with { SessionLimit = 8, LogLevel = Microsoft.Extensions.Logging.LogLevel.Debug };
        await store.SaveAsync(updated, Ct);

        Assert.Equal([updated], changes);
        Assert.Equal(updated, monitor.CurrentValue);
    }

    [Fact]
    public async Task ReloadingACorruptFileRaisesOnChangeWithTheDefaults()
    {
        _root.WriteSettingsFile("""{ "sessionLimit": 3 }""");
        await using var provider = BuildProvider();
        var store = provider.GetRequiredService<ISettingsStore>();
        var monitor = provider.GetRequiredService<IOptionsMonitor<WorkbenchSettings>>();
        Assert.Equal(3, monitor.CurrentValue.SessionLimit);

        WorkbenchSettings? changed = null;
        using var subscription = monitor.OnChange(settings => changed = settings);
        _root.WriteSettingsFile("corrupt");
        var result = await store.LoadAsync(Ct);

        Assert.Equal(SettingsLoadOutcome.RecoveredFromCorrupt, result.Outcome);
        Assert.Equal(WorkbenchSettings.Defaults, changed);
        Assert.Equal(WorkbenchSettings.Defaults, monitor.CurrentValue);
    }

    /// <summary>
    /// Settings come only from the store: an <c>IConfigureOptions</c> registered by anything else
    /// (a future configuration binding, say) cannot change them.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-08")]
    [Trait("Security", "SEC-14")]
    public async Task OtherOptionsConfigurationCannotChangeTheSettings()
    {
        await using var provider = BuildProvider(services =>
            services.Configure<WorkbenchSettings>(_ => throw new InvalidOperationException("must never run")));

        var monitor = provider.GetRequiredService<IOptionsMonitor<WorkbenchSettings>>();

        Assert.Equal(WorkbenchSettings.Defaults, monitor.CurrentValue);
    }

    [Fact]
    public async Task AnInjectedUserDirectoriesIsKept()
    {
        await using var provider = BuildProvider();

        Assert.Same(_root.Directories, provider.GetRequiredService<IUserDirectories>());
        Assert.Equal(_root.SettingsFile, provider.GetRequiredService<ISettingsStore>().FilePath);
    }

    [Fact]
    public async Task WithoutAnInjectedRootTheCurrentUsersDirectoriesAreUsed()
    {
        var services = new ServiceCollection();
        services.AddWorkbenchSettings();
        await using var provider = services.BuildServiceProvider();

        Assert.Equivalent(UserDirectories.ForCurrentUser(), provider.GetRequiredService<IUserDirectories>());
    }

    [Fact]
    public async Task RegisteringTwiceAddsOneChangeTokenSource()
    {
        await using var provider = BuildProvider(services => services.AddWorkbenchSettings());

        Assert.Single(provider.GetServices<IOptionsChangeTokenSource<WorkbenchSettings>>());
    }
}
