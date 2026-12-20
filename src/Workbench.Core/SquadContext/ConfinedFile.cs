using Microsoft.Win32.SafeHandles;
using Workbench.Core.IO;

namespace Workbench.Core.SquadContext;

/// <summary>Why <see cref="ConfinedFile"/> refused a file.</summary>
internal enum ConfinementReason
{
    /// <summary>The file, or a folder on its path, resolves outside the accepted root.</summary>
    OutsideRoot,

    /// <summary>The file is a directory, FIFO, socket or device, or became a link before it was opened.</summary>
    NotRegularFile,

    /// <summary>
    /// The opened file is not inside the accepted root, or the accepted root no longer resolves to
    /// itself: a link was swapped in after the path was checked.
    /// </summary>
    ChangedDuringOpen,

    /// <summary>Where the file is could not be confirmed (too many links, or the system could not say), so it was not read.</summary>
    Unverifiable,
}

/// <summary>The outcome of <see cref="ConfinedFile.ReadAsync"/>.</summary>
internal abstract record ConfinedRead
{
    private ConfinedRead()
    {
    }

    /// <summary>The file was read: at most the cap, cut on a UTF-8 character boundary.</summary>
    /// <param name="Bytes">The bytes read.</param>
    /// <param name="Truncated">Whether the file was longer than the cap.</param>
    public sealed record Found(byte[] Bytes, bool Truncated) : ConfinedRead;

    /// <summary>The file, or a folder on its path, does not exist.</summary>
    public sealed record Absent : ConfinedRead
    {
        /// <summary>The one instance.</summary>
        public static Absent Instance { get; } = new();
    }

    /// <summary>The file was refused and not read.</summary>
    /// <param name="Reason">Why.</param>
    public sealed record Refused(ConfinementReason Reason) : ConfinedRead;
}

/// <summary>
/// Reads one file of the Squad tab under an accepted root (WB-051, SEC-07). The one way the Squad
/// readers (#51 to #55) open a repository file.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item><description>The path is built only from fixed segments the caller names: a segment with
/// a separator, a drive or stream colon, a NUL, or that is <c>.</c> or <c>..</c>, is a programming
/// error and throws.</description></item>
/// <item><description>The accepted root must still resolve to itself: a root that is now a link,
/// or has a link on its path, is refused at every read, not only when it was accepted.</description></item>
/// <item><description>Every folder on the path, then the file, is resolved with
/// <see cref="RealPath"/>; each must stay inside the accepted root. A link that stays inside is
/// followed; one that leaves it (or dangles outside it) refuses the file.</description></item>
/// <item><description>The resolved file is opened with <see cref="RegularFile.OpenForRead"/>: no
/// link is followed for the file itself, and a FIFO, socket or device is closed unread without
/// blocking.</description></item>
/// <item><description>The open handle is then asked where it really is
/// (<see cref="OpenedFilePath"/>). A folder swapped for a link between the check and the open is
/// caught here, because the handle names the file that would be read.</description></item>
/// <item><description>At most <c>capBytes</c> are returned, cut back to a UTF-8 character
/// boundary, with <see cref="ConfinedRead.Found.Truncated"/> set when the file was longer.</description></item>
/// </list>
/// A file that cannot be opened or read throws <see cref="IOException"/> or
/// <see cref="UnauthorizedAccessException"/>; the caller reports it as unreadable.
/// </remarks>
internal static class ConfinedFile
{
    private static readonly AsyncLocal<Action<string>?> BeforeOpenHook = new();

    /// <summary>Reads the file at <paramref name="relativeSegments"/> under <paramref name="acceptedRoot"/>.</summary>
    /// <param name="acceptedRoot">A fully qualified real path.</param>
    /// <param name="relativeSegments">Fixed file and folder names, at least one.</param>
    /// <param name="capBytes">The most bytes returned. At least 4.</param>
    /// <param name="ct">Cancels the read.</param>
    /// <exception cref="ArgumentException">The root is not fully qualified, or a segment is not a plain name.</exception>
    /// <exception cref="IOException">The file exists but could not be opened or read.</exception>
    /// <exception cref="UnauthorizedAccessException">Access to the file was denied.</exception>
    public static async Task<ConfinedRead> ReadAsync(string acceptedRoot, IReadOnlyList<string> relativeSegments, int capBytes, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(acceptedRoot);
        ArgumentNullException.ThrowIfNull(relativeSegments);
        ArgumentOutOfRangeException.ThrowIfLessThan(capBytes, 4);
        if (!Path.IsPathFullyQualified(acceptedRoot))
        {
            throw new ArgumentException("The accepted root must be fully qualified.", nameof(acceptedRoot));
        }

        if (relativeSegments.Count == 0)
        {
            throw new ArgumentException("At least one segment is needed.", nameof(relativeSegments));
        }

        foreach (var segment in relativeSegments)
        {
            EnsurePlainSegment(segment);
        }

        ct.ThrowIfCancellationRequested();

        string root;
        string resolved;
        try
        {
            root = RealPath.Resolve(acceptedRoot);
            if (!RealPath.AreSame(root, acceptedRoot))
            {
                // The accepted root was a real path when it was accepted. A folder on it has since
                // been swapped for a link (WB-055, risk 9: a followed team folder made a link to
                // home), so the root no longer names the folder that was checked.
                return new ConfinedRead.Refused(ConfinementReason.ChangedDuringOpen);
            }

            var current = root;
            for (var i = 0; i < relativeSegments.Count; i++)
            {
                var candidate = Path.Combine(current, relativeSegments[i]);
                if (!Exists(candidate))
                {
                    return ConfinedRead.Absent.Instance;
                }

                var next = RealPath.Resolve(candidate);
                if (!IsInside(next, root))
                {
                    return new ConfinedRead.Refused(ConfinementReason.OutsideRoot);
                }

                current = next;
            }

            resolved = current;
        }
        catch (IOException)
        {
            // A link loop, or more links than the ELOOP limit.
            return new ConfinedRead.Refused(ConfinementReason.Unverifiable);
        }

        // A directory is refused by RegularFile (fstat on Unix, its attributes on Windows).
        var info = new FileInfo(resolved);
        if (info.LinkTarget is null && !info.Exists && !IsListed(resolved))
        {
            // A link inside the root whose target does not exist.
            return ConfinedRead.Absent.Instance;
        }

        BeforeOpenHook.Value?.Invoke(resolved);

        SafeFileHandle? handle;
        try
        {
            // FileInfo.Exists is false for a directory and a special file; their attributes
            // (or, failing that, a reparse point) make RegularFile refuse them on Windows.
            var attributes = info.Exists ? info.Attributes : File.Exists(resolved) || Directory.Exists(resolved) ? File.GetAttributes(resolved) : FileAttributes.ReparsePoint;
            handle = RegularFile.OpenForRead(resolved, attributes, FileShare.Read);
        }
        catch (FileNotFoundException)
        {
            return ConfinedRead.Absent.Instance;
        }

        if (handle is null)
        {
            return new ConfinedRead.Refused(ConfinementReason.NotRegularFile);
        }

        using (handle)
        {
            string opened;
            string rootAsOpened;
            try
            {
                opened = OpenedFilePath.Of(handle);
                rootAsOpened = OpenedFilePath.OfDirectory(root);
            }
            catch (IOException)
            {
                return new ConfinedRead.Refused(ConfinementReason.Unverifiable);
            }

            if (!IsInside(opened, rootAsOpened))
            {
                return new ConfinedRead.Refused(ConfinementReason.ChangedDuringOpen);
            }

            return await ReadCappedAsync(handle, capBytes, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Test seam: runs <paramref name="hook"/> with the resolved file path just before the open, in
    /// the current async flow only, until the result is disposed.
    /// </summary>
    internal static IDisposable UseBeforeOpen(Action<string> hook)
    {
        ArgumentNullException.ThrowIfNull(hook);
        var previous = BeforeOpenHook.Value;
        BeforeOpenHook.Value = hook;
        return new Restore(previous);
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="root"/> or below it. Both are real paths.</summary>
    internal static bool IsInside(string path, string root)
    {
        var trimmedRoot = Path.TrimEndingDirectorySeparator(root);
        var trimmedPath = Path.TrimEndingDirectorySeparator(path);
        if (string.Equals(trimmedPath, trimmedRoot, RealPath.Comparison))
        {
            return true;
        }

        // A root such as "/" or "C:\" keeps its separator when trimmed.
        var prefix = Path.EndsInDirectorySeparator(trimmedRoot) ? trimmedRoot : trimmedRoot + Path.DirectorySeparatorChar;
        return trimmedPath.StartsWith(prefix, RealPath.Comparison);
    }

    /// <summary>The longest prefix of <paramref name="bytes"/> that does not end inside a UTF-8 sequence.</summary>
    internal static int Utf8Boundary(ReadOnlySpan<byte> bytes, int length)
    {
        if (length >= bytes.Length)
        {
            return bytes.Length;
        }

        // The byte at "length" starts the part cut off. Step back over continuation bytes (10xxxxxx)
        // to the lead byte of the character it belongs to, at most three bytes.
        var cut = length;
        var steps = 0;
        while (cut > 0 && steps < 3 && (bytes[cut] & 0xC0) == 0x80)
        {
            cut--;
            steps++;
        }

        return (bytes[cut] & 0xC0) == 0x80 ? length : cut;
    }

    /// <summary>
    /// Whether <paramref name="segment"/> is one plain file or folder name on every system: not empty,
    /// not <c>.</c> or <c>..</c>, at most 255 characters, with no separator, drive or stream colon,
    /// NUL or other control character. <see cref="ReadAsync"/> throws for any other segment.
    /// </summary>
    internal static bool IsPlainSegment(string segment) =>
        !string.IsNullOrEmpty(segment)
        && segment is not ("." or "..")
        && segment.Length <= 255
        && segment.AsSpan().IndexOfAny(['/', '\\', ':', '\0']) < 0
        && !segment.Any(char.IsControl);

    private static void EnsurePlainSegment(string segment)
    {
        if (!IsPlainSegment(segment))
        {
            throw new ArgumentException("A segment must be a plain file or folder name.", nameof(segment));
        }
    }

    private static bool Exists(string path) =>
        new FileInfo(path).LinkTarget is not null || File.Exists(path) || Directory.Exists(path) || IsListed(path);

    /// <summary>
    /// Whether the folder lists the entry. Some special files report as neither a file nor a
    /// folder (on Windows, a Unix domain socket file), so a listed entry is not absent.
    /// </summary>
    private static bool IsListed(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (directory is null || !Directory.Exists(directory))
        {
            return false;
        }

        var options = new EnumerationOptions
        {
            AttributesToSkip = 0,
            IgnoreInaccessible = true,
            MatchType = MatchType.Simple,
            RecurseSubdirectories = false,
            MatchCasing = MatchCasing.PlatformDefault,
        };

        return Directory.EnumerateFileSystemEntries(directory, Path.GetFileName(path), options).Any();
    }

    private static async Task<ConfinedRead> ReadCappedAsync(SafeFileHandle handle, int capBytes, CancellationToken ct)
    {
        // One byte over the cap shows that the file is longer without reading the rest.
        var buffer = new byte[capBytes + 1];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await RandomAccess.ReadAsync(handle, buffer.AsMemory(length), length, ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            length += read;
        }

        if (length <= capBytes)
        {
            return new ConfinedRead.Found(buffer[..length], Truncated: false);
        }

        return new ConfinedRead.Found(buffer[..Utf8Boundary(buffer, capBytes)], Truncated: true);
    }

    private sealed class Restore(Action<string>? previous) : IDisposable
    {
        public void Dispose() => BeforeOpenHook.Value = previous;
    }
}
