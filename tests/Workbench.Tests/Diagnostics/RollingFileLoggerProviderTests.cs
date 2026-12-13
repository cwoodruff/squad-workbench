using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Workbench.Core.Diagnostics;

// These tests log the way callers do, through the LoggerExtensions methods, not LoggerMessage delegates.
#pragma warning disable CA1848, CA1873

namespace Workbench.Tests.Diagnostics;

/// <summary>
/// WB-021 acceptance criterion 2 (logs rotate and are capped in size) and the rest of the file
/// sink's contract: structured lines, the level switch, owner-only files, no throwing, and the
/// service registration.
/// </summary>
public sealed class RollingFileLoggerProviderTests : IDisposable
{
    private const long SmallCap = FileLoggerOptions.MinFileBytes;

    private readonly LogDirectory _logs = new();

    public void Dispose() => _logs.Dispose();

    [Fact]
    public void LogsRotateAndAreCappedInSize()
    {
        const int maxFiles = 3;
        var provider = _logs.Provider(options: _logs.Options(SmallCap, maxFiles));
        var logger = LoggerFor.Create(provider);

        // About 100 bytes a line: far more than three 4 KiB files hold.
        for (var i = 0; i < 500; i++)
        {
            logger.LogInformation("Entry {Number} {Padding}", i.ToString("D4", CultureInfo.InvariantCulture), new string('x', 20));
        }

        provider.Dispose();

        var files = _logs.Files();
        Assert.Equal(maxFiles, files.Count);
        Assert.Equal(
            [provider.ArchiveFile(2), provider.ArchiveFile(1), provider.ActiveFile],
            files);
        Assert.All(files, file => Assert.InRange(new FileInfo(file).Length, 1, SmallCap));
        Assert.InRange(files.Sum(file => new FileInfo(file).Length), 1, maxFiles * SmallCap);

        // The oldest entries were deleted; the newest is last in the active file; order is kept across files.
        var numbers = _logs.Entries()
            .Select(entry => int.Parse(entry.GetProperty("properties").GetProperty("Number").GetString()!, CultureInfo.InvariantCulture))
            .ToList();
        Assert.DoesNotContain(0, numbers);
        Assert.Equal(499, numbers[^1]);
        Assert.Equal(numbers.Order(), numbers);
        Assert.Equal(Enumerable.Range(numbers[0], numbers.Count), numbers);
    }

    [Fact]
    public void AnEntryLargerThanTheCapIsShortenedAndTheFileStaysWithinIt()
    {
        var provider = _logs.Provider(options: _logs.Options(SmallCap, 2));
        var logger = LoggerFor.Create(provider);
        var huge = new string('y', 200_000);

        logger.LogError(new InvalidOperationException(huge), "Huge {Value}", huge);
        provider.Dispose();

        var file = Assert.Single(_logs.Files());
        Assert.InRange(new FileInfo(file).Length, 1, SmallCap);
        var entry = Assert.Single(_logs.Entries());
        Assert.StartsWith("Huge yyyy", entry.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(typeof(InvalidOperationException).FullName, entry.GetProperty("exceptionType").GetString());
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void ALongFieldIsCutAfterRedaction()
    {
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);

        logger.LogInformation("Long {Value}", new string('z', RollingFileLogger.MaxFieldChars * 2));
        provider.Dispose();

        var entry = Assert.Single(_logs.Entries());
        var value = entry.GetProperty("properties").GetProperty("Value").GetString()!;
        Assert.EndsWith($"...[{RollingFileLogger.MaxFieldChars} chars cut]", value, StringComparison.Ordinal);
    }

    [Fact]
    public void ArchivesBeyondMaxFilesFromAnEarlierRunAreDeleted()
    {
        Directory.CreateDirectory(_logs.Path);
        var provider = _logs.Provider(options: _logs.Options(SmallCap, 2));
        File.WriteAllText(provider.ArchiveFile(1), "kept\n");
        File.WriteAllText(provider.ArchiveFile(2), "old\n");
        File.WriteAllText(provider.ArchiveFile(9), "old\n");
        var unrelated = Path.Combine(_logs.Path, "notes.txt");
        File.WriteAllText(unrelated, "not a log");

        LoggerFor.Create(provider).LogInformation("First");
        provider.Dispose();

        Assert.True(File.Exists(provider.ArchiveFile(1)));
        Assert.False(File.Exists(provider.ArchiveFile(2)));
        Assert.False(File.Exists(provider.ArchiveFile(9)));
        Assert.True(File.Exists(unrelated));
    }

    [Fact]
    public void OneFileOnlyRotatesByStartingAgain()
    {
        var provider = _logs.Provider(options: _logs.Options(SmallCap, 1));
        var logger = LoggerFor.Create(provider);

        for (var i = 0; i < 200; i++)
        {
            logger.LogInformation("Entry {Number}", i);
        }

        provider.Dispose();

        var file = Assert.Single(_logs.Files());
        Assert.Equal(provider.ActiveFile, file);
        Assert.InRange(new FileInfo(file).Length, 1, SmallCap);
        Assert.Equal(199, _logs.Entries()[^1].GetProperty("properties").GetProperty("Number").GetInt32());
    }

    [Fact]
    public void EachLineIsAStructuredJsonEntry()
    {
        var provider = _logs.Provider();
        var logger = provider.CreateLogger("Workbench.Core.Sessions");

        logger.LogWarning(new EventId(12, "SessionSlow"), "Session {SessionId} took {Seconds} s, done {Done}", "abc", 1.5, true);
        provider.Dispose();

        var entry = Assert.Single(_logs.Entries());
        Assert.Equal(LogDirectory.FixedTime.ToString("O", CultureInfo.InvariantCulture), entry.GetProperty("time").GetString());
        Assert.Equal("Warning", entry.GetProperty("level").GetString());
        Assert.Equal("Workbench.Core.Sessions", entry.GetProperty("category").GetString());
        Assert.Equal(12, entry.GetProperty("eventId").GetInt32());
        Assert.Equal("SessionSlow", entry.GetProperty("eventName").GetString());
        Assert.Equal("Session abc took 1.5 s, done True", entry.GetProperty("message").GetString());
        Assert.Equal("Session {SessionId} took {Seconds} s, done {Done}", entry.GetProperty("template").GetString());
        var properties = entry.GetProperty("properties");
        Assert.Equal("abc", properties.GetProperty("SessionId").GetString());
        Assert.Equal(1.5, properties.GetProperty("Seconds").GetDouble());
        Assert.True(properties.GetProperty("Done").GetBoolean());
    }

    [Fact]
    public void TheLevelSwitchDecidesWhatIsWrittenAndCanChangeWhileRunning()
    {
        var levelSwitch = new LogLevelSwitch();
        var provider = _logs.Provider(levelSwitch);
        var logger = LoggerFor.Create(provider);

        Assert.Equal(LogLevel.Information, levelSwitch.MinimumLevel);
        logger.LogDebug("hidden debug");
        logger.LogInformation("shown information");
        levelSwitch.MinimumLevel = LogLevel.Debug;
        logger.LogDebug("shown debug");
        levelSwitch.MinimumLevel = LogLevel.None;
        logger.LogCritical("hidden critical");
        provider.Dispose();

        Assert.Equal(
            ["shown information", "shown debug"],
            _logs.Entries().Select(entry => entry.GetProperty("message").GetString()));
        Assert.Throws<ArgumentOutOfRangeException>(() => levelSwitch.MinimumLevel = (LogLevel)42);
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void LogFilesAreOwnerOnlyOnMacOSAndLinux()
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows uses the per-user %LOCALAPPDATA% ACL; there is no mode to check.
            return;
        }

        var provider = _logs.Provider();
        LoggerFor.Create(provider).LogInformation("mode check");
        provider.Dispose();

        Assert.Equal(
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
            File.GetUnixFileMode(_logs.Path));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(provider.ActiveFile));
    }

    [Fact]
    public void AWriteFailureDropsTheEntryWithoutThrowing()
    {
        // A file where the directory should be: the directory cannot be created.
        File.WriteAllText(_logs.Path, "in the way");
        try
        {
            var provider = _logs.Provider();
            var logger = LoggerFor.Create(provider);

            logger.LogInformation("lost");
            logger.LogInformation("lost too");

            Assert.Equal(2, provider.DroppedEntries);
            provider.Dispose();
        }
        finally
        {
            File.Delete(_logs.Path);
        }
    }

    [Fact]
    public void ValueWhoseToStringThrowsDoesNotThrowIntoTheCaller()
    {
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);

        logger.LogInformation("Bad {Value}", new ThrowingToString());
        logger.Log(LogLevel.Information, default, "state", null, (_, _) => throw new InvalidOperationException("formatter"));
        logger.Log(LogLevel.Information, default, new ThrowingState(), null, (_, _) => "never called");
        logger.LogInformation("Good");
        provider.Dispose();

        // An object that is not a scalar is never rendered, so its ToString is not called at all.
        // The formatter is never called either (template-only rule, PR #135), so a state without a
        // template is withheld. A state that throws while it is read loses only its own entry.
        Assert.Equal(
            ["Bad [value omitted]", "[formatted message withheld]", "Good"],
            _logs.Entries().Select(entry => entry.GetProperty("message").GetString()));
    }

    [Fact]
    public void LoggingAfterDisposeIsIgnored()
    {
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);
        provider.Dispose();

        logger.LogInformation("after dispose");

        Assert.Empty(_logs.Files());
    }

    [Theory]
    [InlineData("relative/logs", FileLoggerOptions.DefaultMaxFileBytes, FileLoggerOptions.DefaultMaxFiles)]
    [InlineData("", FileLoggerOptions.DefaultMaxFileBytes, FileLoggerOptions.DefaultMaxFiles)]
    [InlineData(null, FileLoggerOptions.MinFileBytes - 1, FileLoggerOptions.DefaultMaxFiles)]
    [InlineData(null, FileLoggerOptions.DefaultMaxFileBytes, 0)]
    public void OptionsThatCannotGiveABoundedLogInAKnownPlaceAreRefused(string? directory, long maxFileBytes, int maxFiles)
    {
        var options = new FileLoggerOptions { Directory = directory ?? _logs.Path, MaxFileBytes = maxFileBytes, MaxFiles = maxFiles };

        Assert.ThrowsAny<ArgumentException>(() => new RollingFileLoggerProvider(options, new LogLevelSwitch()));
    }

    [Fact]
    public void TheLogLocationIsTheConfiguredDirectory()
    {
        using var provider = _logs.Provider();

        Assert.IsAssignableFrom<ILogLocation>(provider);
        Assert.Equal(_logs.Path, provider.Directory);
        Assert.Equal(Path.Combine(_logs.Path, "workbench.log"), provider.ActiveFile);
    }

    [Fact]
    public void RegistrationAddsOneProviderSharedWithTheLogLocation()
    {
        var services = new ServiceCollection();
        var options = _logs.Options();

        services.AddWorkbenchFileLogging(options);
        services.AddWorkbenchFileLogging(options);

        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(ILoggerProvider));
        Assert.All(services, descriptor => Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime));

        using var container = new MinimalContainer(services);
        var loggerProvider = container.GetRequiredService<ILoggerProvider>();
        Assert.IsType<RollingFileLoggerProvider>(loggerProvider);
        Assert.Same(loggerProvider, container.GetRequiredService<ILogLocation>());
        Assert.Same(container.GetRequiredService<LogLevelSwitch>(), ((RollingFileLoggerProvider)loggerProvider).LevelSwitch);
        Assert.Equal(LogLevelSwitch.DefaultLevel, container.GetRequiredService<LogLevelSwitch>().MinimumLevel);
    }

    private sealed class ThrowingToString
    {
        public override string ToString() => throw new InvalidOperationException("no text");
    }

    private sealed class ThrowingState : IReadOnlyList<KeyValuePair<string, object?>>
    {
        public int Count => throw new InvalidOperationException("no count");

        public KeyValuePair<string, object?> this[int index] => throw new InvalidOperationException("no item");

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => throw new InvalidOperationException("no items");

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// Resolves singleton factory registrations only. Workbench.Tests has the DI abstractions but not
    /// the container (no new package for this test), and the registration under test uses nothing else.
    /// </summary>
    private sealed class MinimalContainer(IServiceCollection services) : IServiceProvider, IDisposable
    {
        private readonly Dictionary<Type, object> _instances = [];

        public object? GetService(Type serviceType)
        {
            if (_instances.TryGetValue(serviceType, out var existing))
            {
                return existing;
            }

            var descriptor = services.LastOrDefault(candidate => candidate.ServiceType == serviceType);
            if (descriptor is null)
            {
                return null;
            }

            var instance = descriptor.ImplementationInstance ?? descriptor.ImplementationFactory?.Invoke(this)
                ?? throw new InvalidOperationException($"{serviceType} is not registered with an instance or factory.");
            _instances[serviceType] = instance;
            return instance;
        }

        public void Dispose()
        {
            foreach (var instance in _instances.Values.OfType<IDisposable>().Distinct())
            {
                instance.Dispose();
            }
        }
    }
}
