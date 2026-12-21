using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Workbench.Core.Diagnostics;
using Workbench.Core.Health;
using Workbench.Core.Journal;
using Workbench.Core.Processes;
using Workbench.Core.Settings;
using Workbench.Core.SquadContext;

namespace Workbench.Core;

/// <summary>The Core aggregator the composition root calls (spec WB-027, WB-030, #189).</summary>
public static class WorkbenchCoreServiceCollectionExtensions
{
    /// <summary>
    /// Registers the settings store and its options plumbing, the redacting rolling file log in the
    /// per-user logs folder, the journal, the git context reader (WB-059), the internal Squad CLI runner (WB-049), the Squad health runner (WB-050), and <see cref="IWorkbenchSettingsReader"/> and
    /// <see cref="IWorkbenchCoreStartup"/> so the host can read settings without seeing Core's
    /// internal types, and the Squad tab readers (<see cref="ISquadConfigReader"/>, WB-051; <see cref="ISquadRosterReader"/>, WB-052; <see cref="ISquadDocumentProvider"/>, WB-053, aware of the state backend per WB-054; <see cref="ISquadRootResolver"/>, WB-055), and the configured-hosts reader (<see cref="ISquadClientsReader"/>, WB-057). The session manager is not part of it: it needs the runtime, which the host
    /// chooses.
    /// </summary>
    /// <remarks>
    /// The App consumes these Core services through their public interfaces only; the
    /// implementations stay internal (#163): <see cref="IProjectDetector"/> (WB-023's detector,
    /// stopping at the current user's home directory), <see cref="IUserDirectories"/> for the
    /// current user, and <see cref="ISettingsStore"/> with
    /// <c>IOptionsMonitor&lt;WorkbenchSettings&gt;</c>.
    /// </remarks>
    public static IServiceCollection AddWorkbenchCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddWorkbenchSettings();
        services.AddWorkbenchFileLogging(provider => new FileLoggerOptions
        {
            Directory = provider.GetRequiredService<IUserDirectories>().Logs,
        });
        services.AddWorkbenchJournal();
        services.TryAddSingleton<IGitContextReader, GitContextReader>();
        services.TryAddSingleton<IProjectDetector>(_ => new ProjectDetector());

        // The Squad CLI (WB-049): internal; WB-050 and the doctor consume ISquadCliRunner only.
        services.TryAddSingleton<ISquadCliLocator>(_ => new SquadCliLocator());
        services.TryAddSingleton<IBoundedProcessRunner>(_ => new BoundedProcessRunner());
        services.TryAddSingleton<ISquadCliRunner, SquadCliRunner>();

        // Squad health (WB-050): public interface, internal runner; only the Squad tab calls it.
        services.TryAddSingleton<ISquadHealthRunner>(provider => new SquadHealthRunner(
            provider.GetRequiredService<ISquadCliRunner>(),
            provider.GetService<ILogger<SquadHealthRunner>>() ?? NullLogger<SquadHealthRunner>.Instance,
            provider.GetService<TimeProvider>() ?? TimeProvider.System));

        // Linked teams (WB-055, SEC-08): only Squad's resolved paths leave health; the setting comes from the user's store only.
        services.TryAddSingleton(provider => new SquadRootResolver(
            SquadHealthRunner.TeamRootSourceFor(provider.GetRequiredService<ISquadHealthRunner>()),
            provider.GetRequiredService<ISquadConfigReader>(),
            new UserSquadFollowSetting(provider.GetRequiredService<IOptionsMonitor<WorkbenchSettings>>()),
            SystemFolderIdentities.Instance));
        services.TryAddSingleton<ISquadRootResolver>(provider => provider.GetRequiredService<SquadRootResolver>());
        services.TryAddSingleton<WorkbenchCoreRuntime>();
        services.TryAddSingleton<IWorkbenchSettingsReader>(provider => provider.GetRequiredService<WorkbenchCoreRuntime>());
        services.TryAddSingleton<IWorkbenchCoreStartup>(provider => provider.GetRequiredService<WorkbenchCoreRuntime>());
        services.TryAddSingleton<ISquadConfigReader, SquadConfigReader>();

        // Configured hosts (WB-057): the project's own config only, health-free (decision 1b as amended for #57).
        services.TryAddSingleton<ISquadClientsReader, SquadClientsReader>();
        services.TryAddSingleton<ISquadRosterReader, SquadRosterReader>();

        // Documents (WB-053) behind the state-backend check (WB-054): only the backend name leaves health.
        // The local provider's own checks run first, so #53's refusals hold whatever the backend.
        // Linked teams (WB-055) wrap both: a local root of a linked team reads nothing.
        services.TryAddSingleton<ISquadDocumentProvider>(provider =>
        {
            var local = new SquadDocumentProvider(provider.GetRequiredService<ISquadRosterReader>());
            return new LinkedTeamDocumentProvider(
                new BackendAwareDocumentProvider(
                    local,
                    local,
                    provider.GetRequiredService<ISquadConfigReader>(),
                    SquadHealthRunner.StateBackendSourceFor(provider.GetRequiredService<ISquadHealthRunner>())),
                provider.GetRequiredService<SquadRootResolver>());
        });
        return services;
    }
}

/// <summary>Reads the user's settings at the moment they are needed, from the real settings store.</summary>
public interface IWorkbenchSettingsReader
{
    /// <summary>
    /// <c>WorkbenchSettings.Notifications</c> as it is now. Throws when the setting cannot be read;
    /// callers treat that as "off" (fail closed).
    /// </summary>
    public bool NotificationsEnabled { get; }
}

/// <summary>Start-up work for Core: load the settings, then bind them to what they drive.</summary>
public interface IWorkbenchCoreStartup
{
    /// <summary>
    /// Loads the settings store, sets the log level from <c>WorkbenchSettings.LogLevel</c>, and
    /// keeps the level in step with later changes. Safe to call more than once.
    /// </summary>
    public Task StartAsync(CancellationToken cancellationToken);
}

internal sealed class WorkbenchCoreRuntime(
    ISettingsStore store,
    IOptionsMonitor<WorkbenchSettings> settings,
    LogLevelSwitch levelSwitch) : IWorkbenchSettingsReader, IWorkbenchCoreStartup, IDisposable
{
    private readonly object _gate = new();
    private IDisposable? _subscription;

    public bool NotificationsEnabled => settings.CurrentValue.Notifications;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await store.LoadAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _subscription ??= settings.OnChange(current => levelSwitch.MinimumLevel = current.LogLevel);
            levelSwitch.MinimumLevel = settings.CurrentValue.LogLevel;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _subscription?.Dispose();
            _subscription = null;
        }
    }
}
