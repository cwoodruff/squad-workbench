using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Workbench.Core.Diagnostics;

/// <summary>Registers the redacting rolling file log (WB-021).</summary>
internal static class LoggingServiceCollectionExtensions
{
    /// <summary>
    /// Adds <see cref="RollingFileLoggerProvider"/> as an <see cref="ILoggerProvider"/>, with its
    /// <see cref="LogLevelSwitch"/> and <see cref="ILogLocation"/>. The host's logging factory picks
    /// the provider up from the container. The level is the switch's, so the host must not filter
    /// this provider above Trace. A <see cref="TimeProvider"/> in the container is used for
    /// timestamps when present.
    /// </summary>
    public static IServiceCollection AddWorkbenchFileLogging(this IServiceCollection services, FileLoggerOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        services.TryAddSingleton(options);
        return services.AddWorkbenchFileLoggingCore();
    }

    /// <summary>As above, with the options made when the container first needs them (so they can use <c>IUserDirectories</c>).</summary>
    public static IServiceCollection AddWorkbenchFileLogging(this IServiceCollection services, Func<IServiceProvider, FileLoggerOptions> options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);

        services.TryAddSingleton(provider =>
        {
            var created = options(provider);
            created.Validate();
            return created;
        });
        return services.AddWorkbenchFileLoggingCore();
    }

    private static IServiceCollection AddWorkbenchFileLoggingCore(this IServiceCollection services)
    {
        services.TryAddSingleton<LogLevelSwitch>(_ => new LogLevelSwitch());
        services.TryAddSingleton(provider => new RollingFileLoggerProvider(
            provider.GetRequiredService<FileLoggerOptions>(),
            provider.GetRequiredService<LogLevelSwitch>(),
            provider.GetService<TimeProvider>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, RollingFileLoggerProvider>(
            provider => provider.GetRequiredService<RollingFileLoggerProvider>()));
        services.TryAddSingleton<ILogLocation>(provider => provider.GetRequiredService<RollingFileLoggerProvider>());
        return services;
    }
}
