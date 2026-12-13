using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Workbench.Core.Settings;

/// <summary>Registers the settings store and exposes it as <c>IOptionsMonitor&lt;WorkbenchSettings&gt;</c>.</summary>
internal static class SettingsServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="ISettingsStore"/>, <see cref="IUserDirectories"/> for the current user
    /// (unless one is already registered, as tests do with <see cref="UserDirectories.ForRoot"/>),
    /// and the options plumbing: <c>IOptionsMonitor&lt;WorkbenchSettings&gt;.CurrentValue</c> is
    /// the store's <see cref="ISettingsStore.Current"/>, and <c>OnChange</c> fires after every
    /// load and save. Settings come only from the store, never from configuration or a project.
    /// </summary>
    public static IServiceCollection AddWorkbenchSettings(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IUserDirectories>(_ => UserDirectories.ForCurrentUser());
        services.TryAddSingleton<SettingsChangeTokenSource>();
        services.TryAddSingleton<SettingsStore>();
        services.TryAddSingleton<ISettingsStore>(provider => provider.GetRequiredService<SettingsStore>());

        // The factory replaces the default one, so no IConfigureOptions can alter the values.
        services.Replace(ServiceDescriptor.Singleton<IOptionsFactory<WorkbenchSettings>, SettingsOptionsFactory>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IOptionsChangeTokenSource<WorkbenchSettings>, SettingsChangeTokenSource>(
                provider => provider.GetRequiredService<SettingsChangeTokenSource>()));

        return services;
    }

    /// <summary>Hands the options system the store's current, immutable settings.</summary>
    private sealed class SettingsOptionsFactory(ISettingsStore store) : IOptionsFactory<WorkbenchSettings>
    {
        public WorkbenchSettings Create(string name) => store.Current;
    }
}
