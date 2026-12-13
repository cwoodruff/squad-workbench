using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Workbench.Core.Settings;

namespace Workbench.Core.Journal;

/// <summary>Registers the journal and the process record store.</summary>
internal static class JournalServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="IJournal"/> and <see cref="IProcessRecordStore"/> over
    /// <see cref="IUserDirectories.Journal"/>, and <see cref="IUserDirectories"/> for the current
    /// user unless one is already registered (as tests do with <see cref="UserDirectories.ForRoot"/>).
    /// </summary>
    public static IServiceCollection AddWorkbenchJournal(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IUserDirectories>(_ => UserDirectories.ForCurrentUser());
        services.TryAddSingleton<IJournal, JsonlSessionJournal>();
        services.TryAddSingleton<IProcessRecordStore, ProcessRecordStore>();
        return services;
    }
}
