using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Logging;

namespace Workbench.Core.Diagnostics;

/// <summary>
/// A hand-written rolling file sink for Microsoft.Extensions.Logging (NFR-10; no Serilog or other
/// sink package, working agreement 9). Each entry is one JSON line, built and redacted by
/// <see cref="RollingFileLogger"/>, appended to <c>workbench.log</c> in the per-user log directory.
/// </summary>
/// <remarks>
/// <para>
/// Rotation: before a line would take the active file past <see cref="FileLoggerOptions.MaxFileBytes"/>,
/// the active file becomes <c>workbench.1.log</c>, each older file moves up one number, and the file
/// numbered <see cref="FileLoggerOptions.MaxFiles"/> or above is deleted. No file grows past the cap,
/// so the log never uses more than MaxFiles times MaxFileBytes on disk.
/// </para>
/// <para>
/// The directory is created owner-only (0700) and each file owner-only (0600) on macOS and Linux,
/// because the log holds local paths (asset A5). Logging never throws: an I/O failure drops the
/// entry, closes the file and tries again on the next entry.
/// </para>
/// <para>
/// The level is set by <see cref="LogLevelSwitch"/>, not by the host's logging filters. A host must
/// let entries through to this provider (minimum level Trace for it) for the switch to take effect.
/// </para>
/// </remarks>
internal sealed class RollingFileLoggerProvider : ILoggerProvider, ILogLocation
{
    /// <summary>The base name of every log file.</summary>
    public const string FileBaseName = "workbench";

    private const string FileExtension = ".log";

    private readonly FileLoggerOptions _options;
    private readonly ConcurrentDictionary<string, RollingFileLogger> _loggers = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private FileStream? _stream;
    private bool _disposed;

    public RollingFileLoggerProvider(FileLoggerOptions options, LogLevelSwitch levelSwitch, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(levelSwitch);
        options.Validate();

        _options = options;
        LevelSwitch = levelSwitch;
        TimeProvider = timeProvider ?? TimeProvider.System;
        Directory = Path.GetFullPath(options.Directory);
        ActiveFile = Path.Combine(Directory, FileBaseName + FileExtension);
    }

    /// <inheritdoc />
    public string Directory { get; }

    /// <inheritdoc />
    public string ActiveFile { get; }

    /// <summary>The cap on one file, which also bounds one entry.</summary>
    public long MaxFileBytes => _options.MaxFileBytes;

    /// <summary>The number of entries dropped because the file could not be written.</summary>
    public long DroppedEntries { get; private set; }

    internal LogLevelSwitch LevelSwitch { get; }

    internal TimeProvider TimeProvider { get; }

    /// <summary>The path of the rotated file with <paramref name="number"/> (1 is the newest).</summary>
    public string ArchiveFile(int number) =>
        Path.Combine(Directory, FileBaseName + "." + number.ToString(CultureInfo.InvariantCulture) + FileExtension);

    public ILogger CreateLogger(string categoryName) =>
        _loggers.GetOrAdd(categoryName ?? string.Empty, name => new RollingFileLogger(name, this));

    /// <summary>Appends one complete line. Called by <see cref="RollingFileLogger"/> only.</summary>
    internal void Append(ReadOnlySpan<byte> line)
    {
        if (line.Length == 0 || line.Length > _options.MaxFileBytes)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                var stream = _stream ?? Open();
                if (stream.Length > 0 && stream.Length + line.Length > _options.MaxFileBytes)
                {
                    stream = Rotate();
                }

                stream.Write(line);
                stream.Flush();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                DroppedEntries++;
                Close();
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Close();
        }
    }

    private FileStream Open()
    {
        if (OperatingSystem.IsWindows())
        {
            System.IO.Directory.CreateDirectory(Directory);
        }
        else
        {
            System.IO.Directory.CreateDirectory(Directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        DeleteArchivesFrom(Math.Max(_options.MaxFiles, 1));

        var options = new FileStreamOptions
        {
            Mode = FileMode.Append,
            Access = FileAccess.Write,
            Share = FileShare.Read | FileShare.Delete,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        _stream = new FileStream(ActiveFile, options);
        return _stream;
    }

    private FileStream Rotate()
    {
        Close();

        if (_options.MaxFiles <= 1)
        {
            File.Delete(ActiveFile);
            return Open();
        }

        File.Delete(ArchiveFile(_options.MaxFiles - 1));
        for (var number = _options.MaxFiles - 2; number >= 1; number--)
        {
            var source = ArchiveFile(number);
            if (File.Exists(source))
            {
                File.Move(source, ArchiveFile(number + 1), overwrite: true);
            }
        }

        File.Move(ActiveFile, ArchiveFile(1), overwrite: true);
        return Open();
    }

    /// <summary>Deletes archives left by an earlier run with a larger <see cref="FileLoggerOptions.MaxFiles"/>.</summary>
    private void DeleteArchivesFrom(int firstNumber)
    {
        foreach (var path in System.IO.Directory.EnumerateFiles(Directory, FileBaseName + ".*" + FileExtension))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (name.Length <= FileBaseName.Length + 1)
            {
                continue;
            }

            if (int.TryParse(name.AsSpan(FileBaseName.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= firstNumber)
            {
                File.Delete(path);
            }
        }
    }

    private void Close()
    {
        try
        {
            _stream?.Dispose();
        }
        catch (IOException)
        {
            // The entry that failed is already counted; nothing else to do.
        }
        finally
        {
            _stream = null;
        }
    }
}
