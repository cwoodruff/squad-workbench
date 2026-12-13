namespace Workbench.Core.Journal;

/// <summary>
/// Creates the journal folder and files readable only by the user. On Unix the folder is 0700
/// and each file 0600. On Windows they inherit the ACL of the user's profile, as the settings
/// file does (WB-020).
/// </summary>
internal static class JournalFiles
{
    private const UnixFileMode OwnerOnlyDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    public static void EnsureDirectory(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, OwnerOnlyDirectory);
        }
    }

    /// <summary>
    /// Options for a new, owner-only file that must not exist yet. Unbuffered, so each write goes
    /// straight to the operating system and a crash of this process cannot lose it.
    /// </summary>
    public static FileStreamOptions CreateNew()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.Read,
            BufferSize = 0,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = OwnerOnlyFile;
        }

        return options;
    }

    /// <summary>A unique temporary path beside <paramref name="path"/>, which no reader takes for a journal file.</summary>
    public static string TemporaryPathFor(string path) =>
        path + JournalFormat.TemporaryMarker + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Writes <paramref name="content"/> to a new temporary file, flushes it to disk, then renames
    /// it over <paramref name="path"/>. A reader sees the old file or the new one, never a part.
    /// </summary>
    public static void WriteAtomically(string path, ReadOnlySpan<byte> content, bool overwrite)
    {
        var temporaryPath = TemporaryPathFor(path);
        try
        {
            using (var stream = new FileStream(temporaryPath, CreateNew()))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, path, overwrite);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Best effort: a leftover temporary file is never read as a journal file.
        }
    }
}
