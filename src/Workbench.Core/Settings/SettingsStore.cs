using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Workbench.Core.Settings;

/// <summary>
/// The <see cref="ISettingsStore"/> over <c>&lt;Settings&gt;/settings.json</c>. Thread-safe:
/// loads and saves are serialized, and <see cref="Current"/> is a lock-free read of an
/// immutable value.
/// </summary>
internal sealed class SettingsStore : ISettingsStore, IDisposable
{
    /// <summary>The settings file name.</summary>
    public const string FileName = "settings.json";

    /// <summary>A larger file is treated as corrupt and never parsed.</summary>
    public const int MaxFileBytes = 64 * 1024;

    private const string CorruptSuffix = ".corrupt-";
    private const string TemporarySuffix = ".tmp-";

    // LoggerMessage.Define rather than the [LoggerMessage] generator: Core's compile-set guard
    // admits no generator output unless the test names it (see SettingsJsonContext).
    private static readonly Action<ILogger, string, string, string, Exception?> CorruptKept =
        LoggerMessage.Define<string, string, string>(
            LogLevel.Warning,
            new EventId(1, nameof(CorruptKept)),
            "Settings file {Path} is corrupt and was kept as {BackupPath}; using defaults. {Problem}");

    private static readonly Action<ILogger, string, string, Exception?> CorruptNotKept =
        LoggerMessage.Define<string, string>(
            LogLevel.Error,
            new EventId(2, nameof(CorruptNotKept)),
            "Settings file {Path} is corrupt and could not be kept; using defaults. {Problem}");

    private static readonly Action<ILogger, string, Exception?> UnreadableFile =
        LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(3, nameof(UnreadableFile)),
            "Settings file {Path} could not be read; using defaults");

    private static readonly Action<ILogger, string, Exception?> BackupFailed =
        LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(4, nameof(BackupFailed)),
            "Could not keep the corrupt settings file as {BackupPath}");

    private readonly IUserDirectories _directories;
    private readonly SettingsChangeTokenSource _changes;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SettingsStore> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WorkbenchSettings? _current;

    public SettingsStore(
        IUserDirectories directories,
        SettingsChangeTokenSource changes,
        TimeProvider timeProvider,
        ILogger<SettingsStore>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(directories);
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _directories = directories;
        _changes = changes;
        _timeProvider = timeProvider;
        _logger = logger ?? NullLogger<SettingsStore>.Instance;
    }

    public string FilePath => Path.Combine(_directories.Settings, FileName);

    public WorkbenchSettings Current => Volatile.Read(ref _current) ?? LoadOnFirstRead();

    public async Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken)
    {
        SettingsLoadResult result;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try
            {
                result = Interpret(await ReadAsync(FilePath, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                result = Unreadable(exception);
            }

            Volatile.Write(ref _current, result.Settings);
        }
        finally
        {
            _gate.Release();
        }

        // Outside the gate, so an OnChange listener may load or save again.
        _changes.NotifyChanged();
        return result;
    }

    public async Task SaveAsync(WorkbenchSettings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var problems = settings.Validate();
        if (problems.Count > 0)
        {
            throw new ArgumentException("The settings are not valid: " + string.Join(" ", problems), nameof(settings));
        }

        var content = SettingsJsonContext.Serialize(settings);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WriteAtomicallyAsync(content, cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _current, settings);
        }
        finally
        {
            _gate.Release();
        }

        _changes.NotifyChanged();
    }

    public void Dispose() => _gate.Dispose();

    /// <summary>
    /// Reads a file of at most <see cref="MaxFileBytes"/> bytes. Returns null when it does not
    /// exist, and an empty array when it is larger (which <see cref="Interpret"/> reports).
    /// </summary>
    private static async Task<byte[]?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, useAsync: true);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        await using (stream.ConfigureAwait(false))
        {
            if (stream.Length > MaxFileBytes)
            {
                return [];
            }

            var buffer = new byte[stream.Length];
            await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer;
        }
    }

    private static byte[]? Read(string path)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        using (stream)
        {
            if (stream.Length > MaxFileBytes)
            {
                return [];
            }

            var buffer = new byte[stream.Length];
            stream.ReadExactly(buffer);
            return buffer;
        }
    }

    /// <summary>Turns the file's bytes into a result. Pure apart from keeping a corrupt file.</summary>
    private SettingsLoadResult Interpret(byte[]? content)
    {
        if (content is null)
        {
            return new(WorkbenchSettings.Defaults, SettingsLoadOutcome.Missing);
        }

        if (content.Length == 0)
        {
            return Corrupt($"The file is empty or larger than {MaxFileBytes} bytes.");
        }

        WorkbenchSettings? settings;
        try
        {
            settings = SettingsJsonContext.Deserialize(content);
        }
        catch (JsonException exception)
        {
            return Corrupt("The file is not valid settings JSON: " + exception.Message);
        }

        if (settings is null)
        {
            return Corrupt("The file holds null.");
        }

        var problems = settings.Validate();
        return problems.Count > 0
            ? Corrupt(string.Join(" ", problems))
            : new(settings, SettingsLoadOutcome.Loaded);
    }

    private SettingsLoadResult Corrupt(string problem)
    {
        var backupPath = KeepCorruptFile();
        if (backupPath is null)
        {
            CorruptNotKept(_logger, FilePath, problem, null);
        }
        else
        {
            CorruptKept(_logger, FilePath, backupPath, problem, null);
        }

        return new(WorkbenchSettings.Defaults, SettingsLoadOutcome.RecoveredFromCorrupt, backupPath, problem);
    }

    private SettingsLoadResult Unreadable(Exception exception)
    {
        UnreadableFile(_logger, FilePath, exception);
        return new(WorkbenchSettings.Defaults, SettingsLoadOutcome.Unreadable, Problem: exception.Message);
    }

    /// <summary>
    /// Renames the corrupt file to <c>settings.json.corrupt-&lt;utc&gt;</c>, adding a counter if
    /// that name is taken. Falls back to a copy if the rename fails. Returns null if neither works.
    /// </summary>
    private string? KeepCorruptFile()
    {
        var stamp = _timeProvider.GetUtcNow().UtcDateTime.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture);
        var basePath = FilePath + CorruptSuffix + stamp;

        for (var attempt = 0; attempt < 100; attempt++)
        {
            var backupPath = attempt == 0 ? basePath : $"{basePath}-{attempt.ToString(CultureInfo.InvariantCulture)}";
            if (File.Exists(backupPath))
            {
                continue;
            }

            try
            {
                File.Move(FilePath, backupPath, overwrite: false);
                return backupPath;
            }
            catch (Exception moveException) when (moveException is IOException or UnauthorizedAccessException)
            {
                if (File.Exists(backupPath))
                {
                    continue;
                }

                try
                {
                    File.Copy(FilePath, backupPath, overwrite: false);
                    return backupPath;
                }
                catch (Exception copyException) when (copyException is IOException or UnauthorizedAccessException)
                {
                    BackupFailed(_logger, backupPath, copyException);
                    return null;
                }
            }
        }

        return null;
    }

    private async Task WriteAtomicallyAsync(byte[] content, CancellationToken cancellationToken)
    {
        var directory = _directories.Settings;
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var temporaryPath = FilePath + TemporarySuffix + Guid.NewGuid().ToString("N");
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        try
        {
            var stream = new FileStream(temporaryPath, options);
            await using (stream.ConfigureAwait(false))
            {
                await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, FilePath, overwrite: true);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best effort: a leftover temporary file is never read as settings.
        }
    }

    /// <summary>The synchronous first load behind <see cref="Current"/>, for a read before <see cref="LoadAsync"/>.</summary>
    private WorkbenchSettings LoadOnFirstRead()
    {
        _gate.Wait();
        try
        {
            if (Volatile.Read(ref _current) is { } loaded)
            {
                return loaded;
            }

            SettingsLoadResult result;
            try
            {
                result = Interpret(Read(FilePath));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                result = Unreadable(exception);
            }

            // No change notification: nothing has observed a value before this one.
            Volatile.Write(ref _current, result.Settings);
            return result.Settings;
        }
        finally
        {
            _gate.Release();
        }
    }
}
