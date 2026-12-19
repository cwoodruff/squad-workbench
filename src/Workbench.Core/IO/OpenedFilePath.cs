using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Workbench.Core.IO;

/// <summary>
/// Asks the operating system where an already opened file really is (WB-051, SEC-07). A path
/// check made before an open can be defeated by a link swapped in between the check and the open;
/// the path of the open handle cannot, because it names the file that will be read.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>macOS: <c>fgetattrlist</c> with <c>ATTR_CMN_FULLPATH</c>. Not
/// <c>fcntl(F_GETPATH)</c>: <c>fcntl</c> is variadic, and a variadic argument is passed on the
/// stack on Apple arm64, which a fixed P/Invoke signature cannot do.</description></item>
/// <item><description>Linux: the link <c>/proc/self/fd/&lt;fd&gt;</c>.</description></item>
/// <item><description>Windows: <c>GetFinalPathNameByHandleW</c>, for the file and for the
/// directory it must stay in, so that short (8.3) names and junctions compare alike.</description></item>
/// </list>
/// Every failure is an <see cref="IOException"/>; a caller that cannot confirm where a file is
/// must not read it.
/// </remarks>
internal static class OpenedFilePath
{
    // macOS <sys/attr.h>.
    private const ushort AttrBitMapCount = 5;
    private const uint AttrCmnFullPath = 0x08000000;
    private const int MacMaxPathBuffer = 4 + 8 + 1024 + 16;

    // Windows.
    private const uint FileNameNormalized = 0x0;
    private const uint FileReadAttributes = 0x80;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;

    /// <summary>The real, absolute path of the file <paramref name="handle"/> has open.</summary>
    /// <exception cref="IOException">The path could not be obtained.</exception>
    public static string Of(SafeFileHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (Override.Value is { } replacement)
        {
            return replacement(handle);
        }

        if (OperatingSystem.IsWindows())
        {
            return WindowsFinalPath(handle);
        }

        if (OperatingSystem.IsMacOS())
        {
            return MacFullPath(handle);
        }

        if (OperatingSystem.IsLinux())
        {
            return LinuxFdPath(handle);
        }

        throw new IOException("Where an opened file is cannot be confirmed on this platform.");
    }

    private static readonly AsyncLocal<Func<SafeFileHandle, string>?> Override = new();

    /// <summary>
    /// Test seam: answers <see cref="Of"/> with <paramref name="replacement"/> in the current async
    /// flow only, until the result is disposed.
    /// </summary>
    internal static IDisposable Use(Func<SafeFileHandle, string> replacement)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        var previous = Override.Value;
        Override.Value = replacement;
        return new Restore(previous);
    }

    private sealed class Restore(Func<SafeFileHandle, string>? previous) : IDisposable
    {
        public void Dispose() => Override.Value = previous;
    }

    /// <summary>
    /// The real path of <paramref name="directory"/>, already a real path, in the same form
    /// <see cref="Of"/> returns: on Windows the directory is opened and asked, elsewhere it is
    /// returned as it is.
    /// </summary>
    /// <exception cref="IOException">The directory could not be opened or asked.</exception>
    public static string OfDirectory(string directory)
    {
        if (!OperatingSystem.IsWindows())
        {
            return directory;
        }

        using var handle = CreateFileW(
            (directory + "\0").ToCharArray(), FileReadAttributes, (uint)(FileShare.ReadWrite | FileShare.Delete), IntPtr.Zero, OpenExisting, FileFlagBackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new IOException($"The folder could not be opened to confirm where it is (error {Marshal.GetLastPInvokeError()}).");
        }

        return WindowsFinalPath(handle);
    }

    private static string WindowsFinalPath(SafeFileHandle handle)
    {
        var buffer = new char[512];
        while (true)
        {
            var length = Bound(() => (int)GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, FileNameNormalized));
            if (length == 0)
            {
                throw new IOException($"Where the file is could not be confirmed (error {Marshal.GetLastPInvokeError()}).");
            }

            if (length < buffer.Length)
            {
                return StripWindowsPrefix(new string(buffer, 0, length));
            }

            if (length > 32 * 1024)
            {
                throw new IOException("Where the file is could not be confirmed: the path is too long.");
            }

            buffer = new char[length + 1];
        }
    }

    /// <summary><c>\\?\C:\x</c> becomes <c>C:\x</c>, and <c>\\?\UNC\server\share</c> becomes <c>\\server\share</c>.</summary>
    internal static string StripWindowsPrefix(string path) =>
        path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..]
        : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..]
        : path;

    private static string MacFullPath(SafeFileHandle handle)
    {
        // struct attrlist: u_short bitmapcount, u_int16_t reserved, then five attrgroup_t.
        var attributes = new byte[24];
        BitConverter.TryWriteBytes(attributes.AsSpan(0, 2), AttrBitMapCount);
        BitConverter.TryWriteBytes(attributes.AsSpan(4, 4), AttrCmnFullPath);

        var buffer = new byte[MacMaxPathBuffer];
        var added = false;
        handle.DangerousAddRef(ref added);
        try
        {
            var fd = (int)handle.DangerousGetHandle();
            var result = Bound(() => FGetAttrList(fd, attributes, buffer, (nuint)buffer.Length, 0));
            if (result != 0)
            {
                throw new IOException($"Where the file is could not be confirmed (errno {Marshal.GetLastPInvokeError()}).");
            }
        }
        finally
        {
            if (added)
            {
                handle.DangerousRelease();
            }
        }

        // u_int32_t length, then attrreference_t { int32_t offset (from itself); u_int32_t length (with NUL) }.
        var total = BitConverter.ToUInt32(buffer, 0);
        var offset = BitConverter.ToInt32(buffer, 4);
        var length = BitConverter.ToUInt32(buffer, 8);
        var start = 4 + offset;
        if (total > buffer.Length || length < 2 || start < 12 || start + length > Math.Min(total, (uint)buffer.Length))
        {
            throw new IOException("Where the file is could not be confirmed: the answer was malformed.");
        }

        var path = System.Text.Encoding.UTF8.GetString(buffer, start, (int)length - 1);
        return Path.IsPathFullyQualified(path) ? path : throw new IOException("Where the file is could not be confirmed.");
    }

    private static string LinuxFdPath(SafeFileHandle handle)
    {
        var added = false;
        handle.DangerousAddRef(ref added);
        try
        {
            var fd = (int)handle.DangerousGetHandle();
            var target = new FileInfo($"/proc/self/fd/{fd}").LinkTarget;
            return target is not null && Path.IsPathFullyQualified(target)
                ? target
                : throw new IOException("Where the file is could not be confirmed: /proc is not available.");
        }
        finally
        {
            if (added)
            {
                handle.DangerousRelease();
            }
        }
    }

    private static T Bound<T>(Func<T> call)
    {
        try
        {
            return call();
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or MarshalDirectiveException)
        {
            throw new IOException("Where an opened file is cannot be confirmed with this system's libraries.", ex);
        }
    }

    // Classic DllImport, as in RegularFile: Core's compile set holds only its own sources. Every
    // parameter is blittable (char arrays are, with CharSet.Unicode), so nothing is marshalled
    // beyond pinning.
    [DllImport("libc", EntryPoint = "fgetattrlist", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int FGetAttrList(int fd, byte[] attrList, [Out] byte[] attrBuf, nuint attrBufSize, nuint options);

    [DllImport("kernel32", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint pathLength, uint flags);

    [DllImport("kernel32", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern SafeFileHandle CreateFileW(char[] fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);
}
