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

            // CreateDirectory leaves an existing folder's mode alone; tighten one made more open.
            if (File.GetUnixFileMode(directory) != OwnerOnlyDirectory)
            {
                File.SetUnixFileMode(directory, OwnerOnlyDirectory);
            }
        }
    }

    /// <summary>
    /// Opens <paramref name="path"/> for reading only when it is a regular, non-empty file of at
    /// most <paramref name="maxBytes"/> bytes. A link (even to a regular file), a directory, a
    /// FIFO, a socket or a device is refused as <see cref="JournalProblem.NotAJournal"/>, and a
    /// larger file as <see cref="JournalProblem.TooLarge"/>, before anything is read.
    /// </summary>
    /// <remarks>
    /// The writer creates every journal and process record file with at least one line in it (the
    /// header is renamed into place complete), so an empty file is never one of them. That is what
    /// refuses a FIFO or device without opening it, which could block: their size is zero. The
    /// checks are made on the path (lstat) and then again on the open stream, which must be
    /// seekable and non-empty. A file swapped in between needs a process already running as the
    /// user, which the threat model (section 8) puts out of scope.
    /// </remarks>
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    /// <exception cref="JournalFormatException">The file is not a regular file, or is too large.</exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static FileStream OpenRegularForRead(string path, long maxBytes)
    {
        var info = new FileInfo(path);
        if (info.LinkTarget is not null)
        {
            throw NotRegular(path);
        }

        if (!info.Exists)
        {
            if (Directory.Exists(path))
            {
                throw NotRegular(path);
            }

            throw new FileNotFoundException($"{path} does not exist.", path);
        }

        if ((info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Device | FileAttributes.Directory)) != 0)
        {
            throw NotRegular(path);
        }

        CheckLength(path, info.Length, maxBytes);

        // ReadWrite and Delete sharing: a journal can be read while its session still writes it.
        var stream = new FileStream(
            path,
            new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.ReadWrite | FileShare.Delete,
                BufferSize = 0,
            });
        try
        {
            if (!stream.CanSeek)
            {
                throw NotRegular(path);
            }

            CheckLength(path, stream.Length, maxBytes);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private static void CheckLength(string path, long length, long maxBytes)
    {
        if (length == 0)
        {
            throw NotRegular(path);
        }

        if (length > maxBytes)
        {
            throw new JournalFormatException(path, 1, JournalProblem.TooLarge, $"The file is larger than {maxBytes} bytes.");
        }
    }

    private static JournalFormatException NotRegular(string path) =>
        new(path, 1, JournalProblem.NotAJournal, "The file is empty or is not a regular file.");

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
