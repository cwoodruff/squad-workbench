using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Workbench.Core.SquadContext;

/// <summary>
/// Which file or folder a path names, as the file system sees it: the device and inode on Unix, the
/// volume serial number and file ID on Windows. Two paths with the same identity are the same
/// folder whatever their spelling: a macOS firmlink (<c>/System/Volumes/Data/Users</c> and
/// <c>/Users</c>), a Windows <c>\\?\</c> or UNC form, an 8.3 name or a trailing dot (risk 9).
/// </summary>
internal readonly record struct FileIdentity(ulong Volume, ulong IdHigh, ulong IdLow)
{
    /// <summary>
    /// The identity of what <paramref name="path"/> names, following links; null when it cannot be
    /// read (missing, no access, or an unsupported system). Callers treat null as unsafe.
    /// </summary>
    public static FileIdentity? Of(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return Windows.Of(path);
            }

            if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
            {
                return Unix.Of(path);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or IOException or UnauthorizedAccessException)
        {
            return null;
        }

        return null;
    }

    private static class Unix
    {
        // Big enough for struct stat on every supported Unix (144 bytes on macOS and Linux x64, 128 on Linux arm64).
        private const int StatBufferSize = 512;

        // Big enough for the macOS 64-bit-inode struct statfs (2168 bytes).
        private const int StatFsBufferSize = 4096;

        public static FileIdentity? Of(string path)
        {
            var buffer = new byte[StatBufferSize];
            if (Stat(path, buffer) != 0)
            {
                return null;
            }

            // st_ino is at offset 8 (64 bits) on macOS (64-bit inode struct) and on Linux x64 and arm64.
            var inode = BitConverter.ToUInt64(buffer, 8);
            if (!OperatingSystem.IsMacOS())
            {
                // st_dev: offset 0, 64 bits. Each mount has its own.
                return new FileIdentity(BitConverter.ToUInt64(buffer, 0), 0, inode);
            }

            // On macOS every APFS volume of a group (the sealed system volume and the data volume
            // behind the firmlinks) reports the same st_dev, so the volume is the file system ID from
            // statfs instead: f_fsid, two 32-bit words at offset 48 of the 64-bit-inode struct statfs.
            var volume = new byte[StatFsBufferSize];
            if (StatFs(path, volume) != 0)
            {
                return null;
            }

            return new FileIdentity(BitConverter.ToUInt64(volume, 48), 0, inode);
        }

        private static int StatFs(string text, byte[] buffer)
        {
            var path = System.Text.Encoding.UTF8.GetBytes(text + "\0");
            return RuntimeInformation.ProcessArchitecture == Architecture.X64 ? MacStatFs64(path, buffer) : MacStatFs(path, buffer);
        }

        private static int Stat(string text, byte[] buffer)
        {
            // The path as NUL-terminated UTF-8, as the C library expects.
            var path = System.Text.Encoding.UTF8.GetBytes(text + "\0");
            if (OperatingSystem.IsMacOS())
            {
                return RuntimeInformation.ProcessArchitecture == Architecture.X64 ? MacStat64(path, buffer) : MacStat(path, buffer);
            }

            try
            {
                return LinuxStat(path, buffer);
            }
            catch (EntryPointNotFoundException)
            {
                // glibc before 2.33 exports only the versioned __xstat (_STAT_VER 1 on x64, 0 on arm64).
                return LinuxXStat(RuntimeInformation.ProcessArchitecture == Architecture.X64 ? 1 : 0, path, buffer);
            }
        }

        [DllImport("libc", EntryPoint = "stat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        private static extern int MacStat(byte[] path, [Out] byte[] buffer);

        // On Intel macOS the plain symbol is the old 32-bit-inode struct; this is the 64-bit one.
        [DllImport("libc", EntryPoint = "stat$INODE64", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        private static extern int MacStat64(byte[] path, [Out] byte[] buffer);

        [DllImport("libc", EntryPoint = "statfs", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        private static extern int MacStatFs(byte[] path, [Out] byte[] buffer);

        [DllImport("libc", EntryPoint = "statfs$INODE64", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        private static extern int MacStatFs64(byte[] path, [Out] byte[] buffer);

        [DllImport("libc.so.6", EntryPoint = "stat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        private static extern int LinuxStat(byte[] path, [Out] byte[] buffer);

        [DllImport("libc.so.6", EntryPoint = "__xstat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        private static extern int LinuxXStat(int version, byte[] path, [Out] byte[] buffer);
    }

    private static class Windows
    {
        private const uint FileReadAttributes = 0x80;
        private const uint ShareAll = 0x1 | 0x2 | 0x4;
        private const uint OpenExisting = 3;
        private const uint BackupSemantics = 0x02000000;
        private const int FileIdInfoClass = 18;

        public static FileIdentity? Of(string path)
        {
            // Opening with backup semantics works for folders; links are followed, so the identity is the target's.
            using var handle = CreateFile(path, FileReadAttributes, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                return null;
            }

            // FILE_ID_INFO: a 64-bit volume serial number, then a 128-bit file ID (ReFS needs all of it).
            var info = new byte[24];
            if (!GetFileInformationByHandleEx(handle, FileIdInfoClass, info, info.Length))
            {
                return null;
            }

            return new FileIdentity(BitConverter.ToUInt64(info, 0), BitConverter.ToUInt64(info, 16), BitConverter.ToUInt64(info, 8));
        }

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, [Out] byte[] info, int size);
    }
}
