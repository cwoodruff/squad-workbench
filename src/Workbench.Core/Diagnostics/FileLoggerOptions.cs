namespace Workbench.Core.Diagnostics;

/// <summary>
/// Where the rolling file log goes and how much disk it may use (NFR-10). The total size on disk
/// is capped at <see cref="MaxFiles"/> times <see cref="MaxFileBytes"/>.
/// </summary>
internal sealed record FileLoggerOptions
{
    /// <summary>The default cap for one log file: 1 MiB.</summary>
    public const long DefaultMaxFileBytes = 1024 * 1024;

    /// <summary>The default number of files kept, the active file included.</summary>
    public const int DefaultMaxFiles = 5;

    /// <summary>The smallest file cap accepted, so a truncated entry always fits.</summary>
    public const long MinFileBytes = 4 * 1024;

    /// <summary>
    /// The per-user log directory, as an absolute path. Hosts pass IUserDirectories.Logs (WB-020);
    /// tests pass a temporary directory. Created on first write, owner-only on macOS and Linux.
    /// </summary>
    public required string Directory { get; init; }

    /// <summary>The size at which the active file is rotated. No file grows past it.</summary>
    public long MaxFileBytes { get; init; } = DefaultMaxFileBytes;

    /// <summary>The number of files kept, the active file included. The oldest is deleted on rotation.</summary>
    public int MaxFiles { get; init; } = DefaultMaxFiles;

    /// <summary>Throws when the options cannot give a bounded log in a known place.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Directory) || !Path.IsPathFullyQualified(Directory))
        {
            throw new ArgumentException("The log directory must be an absolute path.", nameof(Directory));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(MaxFileBytes, MinFileBytes, nameof(MaxFileBytes));
        ArgumentOutOfRangeException.ThrowIfLessThan(MaxFiles, 1, nameof(MaxFiles));
    }
}
