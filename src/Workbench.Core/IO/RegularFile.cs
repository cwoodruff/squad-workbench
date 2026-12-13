using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Workbench.Core.IO;

/// <summary>
/// Opens a file for reading only when it is a regular file, without following a link and without
/// ever blocking on a FIFO, socket or device (WB-023, WB-022b, SEC-14). The one safe-open
/// primitive in Core: <c>.squad-workbench.json</c>, session journals and process records are all
/// read through it.
/// </summary>
/// <remarks>
/// <para>
/// On macOS and Linux the file is opened with <c>O_RDONLY | O_NOFOLLOW | O_NONBLOCK | O_NOCTTY | O_CLOEXEC</c>
/// and the open handle is checked with <c>fstat</c>. A FIFO opened this way returns at once
/// instead of waiting for a writer, a link fails to open, and the type check is made on the
/// handle that is then read, so nothing can be swapped in between the check and the read.
/// .NET has no managed open with these flags, hence the platform calls.
/// </para>
/// <para>
/// Windows has no FIFOs or device nodes in the file system. There the caller's attribute check
/// (no link, no directory) is followed by a refusal of every reparse point, which covers Unix
/// domain socket files, and then an ordinary open. The window between that check and the open
/// remains on Windows; it needs a process already running as the user, which the threat model
/// puts out of scope.
/// </para>
/// <para>
/// The caller chooses the sharing. A journal is read while its session still writes it, so the
/// journal reads ask for <see cref="FileShare.ReadWrite"/> and <see cref="FileShare.Delete"/>.
/// Sharing is enforced only by Windows; on macOS and Linux no lock is taken, so a writer is never
/// kept out.
/// </para>
/// </remarks>
internal static class RegularFile
{
    private const int SIfmt = 0xF000;
    private const int SIfreg = 0x8000;

    private const int Eintr = 4;
    private const int Enxio = 6;
    private const int Eacces = 13;
    private const int Eperm = 1;
    private const int Enoent = 2;
    private const int Enotdir = 20;

    /// <summary>
    /// Opens <paramref name="path"/> for reading. Returns null when it is not a regular file (a
    /// link, directory, FIFO, socket or device), without having opened it in a way that can block.
    /// </summary>
    /// <param name="path">The file to open.</param>
    /// <param name="attributes">The file's attributes as the caller read them. Used on Windows only,
    /// where a reparse point, directory or device is refused before the open.</param>
    /// <param name="share">The sharing to allow other handles while this one is open (Windows only).</param>
    /// <exception cref="FileNotFoundException">The file does not exist, or a folder on its path is a file.</exception>
    /// <exception cref="IOException">The file could not be opened or checked, or this platform or its C library
    /// does not support a safe open (an unbound <c>fstat</c> or <c>open</c> lands here).</exception>
    /// <exception cref="UnauthorizedAccessException">Access was denied.</exception>
    public static SafeFileHandle? OpenForRead(string path, FileAttributes attributes, FileShare share)
    {
        if (OperatingSystem.IsWindows())
        {
            return (attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) != 0
                ? null
                : File.OpenHandle(path, FileMode.Open, FileAccess.Read, share, FileOptions.SequentialScan);
        }

        var platform = UnixPlatform.Current
            ?? throw new IOException($"Reading {Path.GetFileName(path)} safely is not supported on this platform.");

        // NUL-terminated UTF-8, marshalled as a pinned byte array (no string marshalling).
        var pathUtf8 = System.Text.Encoding.UTF8.GetBytes(path + "\0");
        int fd;
        int errno;
        do
        {
            fd = Bound(() => Calls.Open(pathUtf8, platform.OpenFlags));
            errno = fd < 0 ? Marshal.GetLastPInvokeError() : 0;
        }
        while (fd < 0 && errno == Eintr);

        if (fd < 0)
        {
            if (errno == Enxio || errno == platform.Eloop || errno == platform.Eopnotsupp)
            {
                // A link (O_NOFOLLOW), or a socket or device that cannot be opened.
                return null;
            }

            // ENOTDIR: a folder on the path is a file, so the file cannot exist either.
            if (errno is Enoent or Enotdir)
            {
                throw new FileNotFoundException($"{Path.GetFileName(path)} does not exist.", path);
            }

            throw errno is Eacces or Eperm
                ? new UnauthorizedAccessException($"Access to {Path.GetFileName(path)} was denied.")
                : new IOException($"{Path.GetFileName(path)} could not be opened (errno {errno}).");
        }

        var handle = new SafeFileHandle(fd, ownsHandle: true);
        try
        {
            if (!IsRegular(fd, platform))
            {
                handle.Dispose();
                return null;
            }

            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Makes a native call, turning a failure to bind it into the same <see cref="IOException"/>
    /// as an unsupported platform. glibc before 2.33 exports no <c>fstat</c> (only
    /// <c>__fxstat</c>), and a libc other than glibc may not load under the name "libc" at all;
    /// either must leave the file unread rather than fail detection.
    /// </summary>
    private static int Bound(Func<int> call)
    {
        try
        {
            return call();
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or MarshalDirectiveException)
        {
            throw new IOException("Reading the file safely is not supported by this system's C library.", ex);
        }
    }

    /// <summary>The native calls in use: libc, unless a test has put others in place.</summary>
    private static IUnixCalls Calls => CallsOverride.Value ?? LibcCalls.Instance;

    private static readonly AsyncLocal<IUnixCalls?> CallsOverride = new();

    /// <summary>
    /// Test seam: routes the native calls made in the current async flow through
    /// <paramref name="calls"/> until the result is disposed. Other flows keep using libc.
    /// </summary>
    internal static IDisposable UseCalls(IUnixCalls calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        var previous = CallsOverride.Value;
        CallsOverride.Value = calls;
        return new Restore(previous);
    }

    private sealed class Restore(IUnixCalls? previous) : IDisposable
    {
        public void Dispose() => CallsOverride.Value = previous;
    }

    /// <summary>The native calls <see cref="OpenForRead"/> makes on macOS and Linux.</summary>
    internal interface IUnixCalls
    {
        /// <summary>open(2) with the given flags; sets the last P/Invoke error on failure.</summary>
        public int Open(byte[] path, int flags);

        /// <summary>fstat(2) into <paramref name="buffer"/>; sets the last P/Invoke error on failure.</summary>
        public int FStat(int fd, byte[] buffer, bool isMacOS);
    }

    /// <summary>The real calls, bound to libc.</summary>
    internal sealed class LibcCalls : IUnixCalls
    {
        public static LibcCalls Instance { get; } = new();

        public int Open(byte[] path, int flags) => RegularFile.Open(path, flags);

        public int FStat(int fd, byte[] buffer, bool isMacOS) => isMacOS ? FStatMacOS(fd, buffer) : FStatLinux(fd, buffer);
    }

    private static bool IsRegular(int fd, UnixPlatform platform)
    {
        // Larger than struct stat on every supported platform (144 bytes at most).
        var stat = new byte[256];
        var result = Bound(() => Calls.FStat(fd, stat, platform.IsMacOS));
        if (result != 0)
        {
            throw new IOException($"The file could not be checked (errno {Marshal.GetLastPInvokeError()}).");
        }

        var mode = platform.IsMacOS
            ? BitConverter.ToUInt16(stat, platform.ModeOffset)
            : (int)BitConverter.ToUInt32(stat, platform.ModeOffset);
        return (mode & SIfmt) == SIfreg;
    }

    // Classic DllImport rather than LibraryImport: Core's compile set must hold only its own
    // sources (the architecture tests), and LibraryImport adds generated code. Every parameter is
    // blittable, so nothing is marshalled beyond pinning the arrays.
    // open(2) is variadic; the mode argument is passed only with O_CREAT, which is never used here,
    // so the two fixed arguments are declared alone.
    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int Open(byte[] path, int flags);

    // On macOS, "fstat" is the 64-bit-inode struct on arm64; on x64 that variant is "fstat$INODE64".
    [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int FStatArm64MacOS(int fd, [Out] byte[] buffer);

    [DllImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int FStatX64MacOS(int fd, [Out] byte[] buffer);

    // glibc 2.33 and later export fstat directly.
    [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
    private static extern int FStatLinux(int fd, [Out] byte[] buffer);

    private static int FStatMacOS(int fd, byte[] buffer) =>
        RuntimeInformation.ProcessArchitecture == Architecture.X64 ? FStatX64MacOS(fd, buffer) : FStatArm64MacOS(fd, buffer);

    /// <summary>The flag, errno and struct stat values that differ between the supported Unix platforms.</summary>
    private sealed record UnixPlatform(bool IsMacOS, int OpenFlags, int ModeOffset, int Eloop, int Eopnotsupp)
    {
        public static UnixPlatform? Current { get; } = Detect();

        private static UnixPlatform? Detect()
        {
            var arch = RuntimeInformation.ProcessArchitecture;
            if (OperatingSystem.IsMacOS() && arch is Architecture.Arm64 or Architecture.X64)
            {
                // O_RDONLY 0, O_NONBLOCK 0x4, O_NOFOLLOW 0x100, O_NOCTTY 0x20000, O_CLOEXEC 0x1000000.
                // struct stat (64-bit inode): dev_t st_dev (4 bytes), then mode_t st_mode (2 bytes).
                return new(IsMacOS: true, OpenFlags: 0x4 | 0x100 | 0x20000 | 0x1000000, ModeOffset: 4, Eloop: 62, Eopnotsupp: 102);
            }

            if (OperatingSystem.IsLinux() && arch == Architecture.X64)
            {
                // O_NOCTTY 0x100, O_NONBLOCK 0x800, O_NOFOLLOW 0x20000, O_CLOEXEC 0x80000.
                // struct stat: st_dev, st_ino, st_nlink (8 bytes each), then st_mode (4 bytes).
                return new(IsMacOS: false, OpenFlags: 0x100 | 0x800 | 0x20000 | 0x80000, ModeOffset: 24, Eloop: 40, Eopnotsupp: 95);
            }

            if (OperatingSystem.IsLinux() && arch == Architecture.Arm64)
            {
                // O_NOCTTY 0x100, O_NONBLOCK 0x800, O_NOFOLLOW 0x8000, O_CLOEXEC 0x80000.
                // struct stat (generic): st_dev, st_ino (8 bytes each), then st_mode (4 bytes).
                return new(IsMacOS: false, OpenFlags: 0x100 | 0x800 | 0x8000 | 0x80000, ModeOffset: 16, Eloop: 40, Eopnotsupp: 95);
            }

            return null;
        }
    }
}
