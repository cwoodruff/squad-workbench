using Workbench.Core.IO;
using Workbench.Core.SquadContext;

namespace Workbench.Core.Processes;

/// <summary>
/// Finds <c>squad</c> on <c>PATH</c> (WB-049, SEC-04, SEC-05).
/// </summary>
/// <remarks>
/// <para>
/// Only fully qualified <c>PATH</c> entries are searched, in order; empty, <c>.</c> and relative
/// entries are skipped, and the working directory is never searched, so a <c>squad</c> planted in a
/// project cannot be chosen (T-P2). A candidate is resolved with <see cref="RealPath"/> and opened
/// with <see cref="RegularFile.OpenForRead"/>, which refuses directories, FIFOs and devices; its
/// first bytes decide its <see cref="ExecutableKind"/>. <see cref="RealPath.Resolve(string)"/> refuses a
/// path that is not fully qualified, so a relative candidate is also dropped there: two layers,
/// either of which keeps a planted file out.
/// </para>
/// <para>
/// macOS and Linux: <c>squad</c> must be executable and be a native binary or a script whose
/// <c>#!</c> line names an absolute interpreter (a relative interpreter would be resolved against
/// the working directory by the kernel).
/// </para>
/// <para>
/// Windows: only <c>squad.exe</c> with a PE header is accepted. npm installs <c>squad.cmd</c>,
/// <c>squad.ps1</c> and an extensionless script, all shims that would run through <c>cmd.exe</c> or
/// another interpreter, so when only those exist the result is
/// <see cref="SquadCliStatus.Unavailable"/> with a reason until M5 adds a proven-safe route (SEC-05).
/// </para>
/// <para>
/// A candidate that is rejected does not stop the search: a later entry can still hold an
/// acceptable <c>squad</c>. When none does, the first rejection's reason is returned.
/// </para>
/// </remarks>
internal sealed class SquadCliLocator : ISquadCliLocator
{
    private const string CommandName = "squad";

    /// <summary>Extensions that are never executed on Windows, whatever <c>PATHEXT</c> says.</summary>
    private static readonly string[] WindowsShimExtensions = [".cmd", ".bat", ".ps1", ""];

    private readonly Func<string?> _readPath;
    private readonly bool _windows;
    private readonly Func<string?> _readPathExt;

    /// <summary>Reads <c>PATH</c> and <c>PATHEXT</c> from this process's environment at each call.</summary>
    public SquadCliLocator()
        : this(
            () => Environment.GetEnvironmentVariable("PATH"),
            OperatingSystem.IsWindows(),
            () => Environment.GetEnvironmentVariable("PATHEXT"))
    {
    }

    /// <summary>For tests: a given <c>PATH</c>, and Windows rules on any system.</summary>
    internal SquadCliLocator(Func<string?> readPath, bool windows, Func<string?> readPathExt)
    {
        _readPath = readPath;
        _windows = windows;
        _readPathExt = readPathExt;
    }

    public SquadCliLocation Locate()
    {
        var separator = _windows ? ';' : ':';
        SquadCliLocation? firstRejection = null;

        foreach (var directory in (_readPath() ?? string.Empty).Split(separator))
        {
            if (!ChildEnvironment.IsAbsoluteEntry(directory))
            {
                continue;
            }

            var result = _windows ? ProbeWindows(directory) : ProbeUnix(directory);
            if (result is null)
            {
                continue;
            }

            if (result.Status == SquadCliStatus.Found)
            {
                return result;
            }

            firstRejection ??= result;
        }

        return firstRejection ?? SquadCliLocation.NotFound;
    }

    private static SquadCliLocation? ProbeUnix(string directory)
    {
        var candidate = Path.Combine(directory, CommandName);
        if (Inspect(candidate) is not { } file)
        {
            return null;
        }

        // A file that is not executable is skipped, as a shell skips it.
        const UnixFileMode anyExecute = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
        if (OperatingSystem.IsWindows() || (File.GetUnixFileMode(file.RealPath) & anyExecute) == 0)
        {
            return null;
        }

        return file.Kind switch
        {
            ExecutableKind.Native or ExecutableKind.ScriptWithShebang =>
                new SquadCliLocation(SquadCliStatus.Found, file.RealPath, file.Kind, null),
            _ => new SquadCliLocation(
                SquadCliStatus.Unavailable,
                null,
                file.Kind,
                file.ShebangNotAbsolute
                    ? "The squad command on PATH is a script whose interpreter is not an absolute path, so Workbench does not start it."
                    : "The squad command on PATH is neither a native executable nor a script with a #! line, so Workbench does not start it."),
        };
    }

    private SquadCliLocation? ProbeWindows(string directory)
    {
        var exe = Path.Combine(directory, CommandName + ".exe");
        if (Inspect(exe) is { } file)
        {
            if (file.Kind == ExecutableKind.Native && file.IsPortableExecutable)
            {
                return new SquadCliLocation(SquadCliStatus.Found, file.RealPath, ExecutableKind.Native, null);
            }

            return new SquadCliLocation(
                SquadCliStatus.Unavailable,
                null,
                ExecutableKind.Other,
                "squad.exe on PATH is not a Windows executable, so Workbench does not start it.");
        }

        // Every other name Windows could run for "squad" is a shim or a script for another
        // interpreter: the fixed shim list plus whatever PATHEXT adds (.com, .js, .vbs, ...).
        var extensions = WindowsShimExtensions
            .Concat((_readPathExt() ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(extension => !string.Equals(extension, ".exe", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var extension in extensions)
        {
            var name = CommandName + extension.ToLowerInvariant();
            if (Inspect(Path.Combine(directory, name)) is not null)
            {
                return new SquadCliLocation(
                    SquadCliStatus.Unavailable,
                    null,
                    ExecutableKind.WindowsShim,
                    $"Only {name} was found on PATH. On Windows, Workbench does not run .cmd, .bat or other script shims (SEC-05); install a native squad.exe, or wait for a later release.");
            }
        }

        return null;
    }

    /// <summary>The real path and kind of a regular file at <paramref name="path"/>, or null.</summary>
    private static InspectedFile? Inspect(string path)
    {
        try
        {
            // Cheap check first: most PATH entries do not hold the file at all.
            if (!File.Exists(path))
            {
                return null;
            }

            var real = RealPath.Resolve(path);
            var info = new FileInfo(real);
            if (!info.Exists)
            {
                return null;
            }

            using var handle = RegularFile.OpenForRead(real, info.Attributes, FileShare.Read);
            if (handle is null)
            {
                return null;
            }

            using var stream = new FileStream(handle, FileAccess.Read, bufferSize: 0);
            var head = new byte[256];
            var length = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            return Classify(real, head.AsSpan(0, length));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Unreadable, a broken link, a link loop, or vanished: not a candidate.
            return null;
        }
    }

    internal static InspectedFile Classify(string realPath, ReadOnlySpan<byte> head)
    {
        if (head.StartsWith("#!"u8))
        {
            var line = head[2..];
            var end = line.IndexOfAny((byte)'\n', (byte)'\r');
            line = (end < 0 ? line : line[..end]).TrimStart((byte)' ').TrimStart((byte)'\t');
            var interpreterEnd = line.IndexOfAny((byte)' ', (byte)'\t');
            var interpreter = System.Text.Encoding.UTF8.GetString(interpreterEnd < 0 ? line : line[..interpreterEnd]);
            var absolute = interpreter.Length > 0 && interpreter[0] == '/';
            return new InspectedFile(realPath, absolute ? ExecutableKind.ScriptWithShebang : ExecutableKind.Other, IsPortableExecutable: false, ShebangNotAbsolute: !absolute);
        }

        var isPe = head.StartsWith("MZ"u8);
        var isNative = isPe || IsElf(head) || IsMachO(head);
        return new InspectedFile(realPath, isNative ? ExecutableKind.Native : ExecutableKind.Other, isPe, ShebangNotAbsolute: false);
    }

    private static bool IsElf(ReadOnlySpan<byte> head) => head.StartsWith((ReadOnlySpan<byte>)[0x7F, (byte)'E', (byte)'L', (byte)'F']);

    private static bool IsMachO(ReadOnlySpan<byte> head)
    {
        if (head.Length < 4)
        {
            return false;
        }

        var magic = BitConverter.ToUInt32(head);
        // MH_MAGIC, MH_MAGIC_64 and the universal FAT_MAGIC, in either byte order.
        return magic is 0xFEEDFACE or 0xFEEDFACF or 0xCEFAEDFE or 0xCFFAEDFE or 0xCAFEBABE or 0xBEBAFECA;
    }

    internal sealed record InspectedFile(string RealPath, ExecutableKind Kind, bool IsPortableExecutable, bool ShebangNotAbsolute);
}
