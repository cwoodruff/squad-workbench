using System.Runtime.InteropServices;

namespace Workbench.Core.Runtime.Copilot;

/// <summary>
/// Before every start of the runtime, verifies the folder SDK 1.0.29 starts it from against the
/// manifest embedded for the current RID (ADR-0004 requirement 2), and refuses to start,
/// naming the cause, when it does not match. It never reads a manifest from the file system.
/// </summary>
/// <remarks>
/// The SDK resolves the bundled runtime from exactly one place:
/// <c>&lt;AppContext.BaseDirectory&gt;/runtimes/&lt;portable-rid&gt;/native/copilot-runtime[.exe]</c>, with
/// no RID fallback and no prebuilds folder (ADR-0004, "How the executable path is resolved").
/// This class derives the folder the same way, so the folder verified is the folder started from.
/// </remarks>
internal sealed class RuntimeLaunchCheck
{
    private readonly string _baseDirectory;
    private readonly string? _rid;
    private readonly Func<string, RuntimeManifest?> _manifests;

    public RuntimeLaunchCheck()
        : this(AppContext.BaseDirectory, PortableRid(), RuntimeManifest.FindEmbedded)
    {
    }

    public RuntimeLaunchCheck(string baseDirectory, string? rid, Func<string, RuntimeManifest?> manifests)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        ArgumentNullException.ThrowIfNull(manifests);

        _baseDirectory = baseDirectory;
        _rid = rid;
        _manifests = manifests;
    }

    /// <summary>The file name the SDK starts.</summary>
    public static string ExecutableName => OperatingSystem.IsWindows() ? "copilot-runtime.exe" : "copilot-runtime";

    /// <summary>The runtime folder under the application base directory for this RID.</summary>
    public string? RuntimeFolder => _rid is null ? null : Path.Combine(_baseDirectory, "runtimes", _rid, "native");

    /// <summary>The executable the SDK starts, inside <see cref="RuntimeFolder"/>.</summary>
    public string? ExecutablePath => RuntimeFolder is null ? null : Path.Combine(RuntimeFolder, ExecutableName);

    /// <summary>
    /// The SDK's own portable RID: <c>win</c>, <c>linux-musl</c>, <c>linux</c> or <c>osx</c>, then
    /// <c>-x64</c> or <c>-arm64</c>. Null on another OS or architecture, where the SDK falls back to
    /// the last segment of the RID, which no embedded manifest can match.
    /// </summary>
    public static string? PortableRid()
    {
        string os;
        if (OperatingSystem.IsWindows())
        {
            os = "win";
        }
        else if (OperatingSystem.IsLinux())
        {
            os = RuntimeInformation.RuntimeIdentifier.StartsWith("linux-musl-", StringComparison.Ordinal) ? "linux-musl" : "linux";
        }
        else if (OperatingSystem.IsMacOS())
        {
            os = "osx";
        }
        else
        {
            return null;
        }

        return RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => os + "-x64",
            Architecture.Arm64 => os + "-arm64",
            _ => null,
        };
    }

    /// <summary>Verifies the folder. Returns the verified executable path.</summary>
    /// <exception cref="RuntimeStartException">The start is refused; the message names the cause and carries no file content.</exception>
    public string Verify()
    {
        if (_rid is null || RuntimeFolder is null || ExecutablePath is null)
        {
            throw Refuse("this operating system or architecture has no embedded Copilot runtime manifest");
        }

        RuntimeManifest? manifest;
        try
        {
            manifest = _manifests(_rid);
        }
        catch (RuntimeManifestException exception)
        {
            throw Refuse(exception.Message);
        }

        if (manifest is null)
        {
            throw Refuse($"the adapter has no embedded Copilot runtime manifest for {_rid}");
        }

        var problems = RuntimeFolderVerifier.Verify(RuntimeFolder, manifest);
        if (problems.Count > 0)
        {
            throw Refuse(RuntimeFolderVerifier.Describe(problems));
        }

        return ExecutablePath;
    }

    private static RuntimeStartException Refuse(string cause) =>
        new("The Copilot runtime was not started (ADR-0004 launch check): " + cause + ".");
}
