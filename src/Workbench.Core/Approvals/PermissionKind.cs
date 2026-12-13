namespace Workbench.Core.Approvals;

/// <summary>
/// What a permission request asks for. A closed set: the twelve kinds GitHub Copilot SDK 1.0.29
/// defines (ADR-0004, <c>ApprovalGates</c>), plus <see cref="Unknown"/> for anything else.
/// </summary>
/// <remarks>
/// <see cref="Unknown"/> is the default value. A request of that kind is shown as an unknown
/// request and always denied, never approved (<see cref="PermissionKinds.IsAlwaysDenied"/>).
/// </remarks>
public enum PermissionKind
{
    /// <summary>A kind the adapter does not recognize. Always denied.</summary>
    Unknown = 0,

    /// <summary><c>shell</c>: run a command.</summary>
    Shell = 1,

    /// <summary><c>url</c>: fetch a URL.</summary>
    Url = 2,

    /// <summary><c>read</c>: read a file.</summary>
    Read = 3,

    /// <summary><c>write</c>: write a file.</summary>
    Write = 4,

    /// <summary><c>mcp</c>: call an MCP server tool.</summary>
    Mcp = 5,

    /// <summary><c>custom-tool</c>: call a host-defined tool.</summary>
    CustomTool = 6,

    /// <summary><c>hook</c>: run a hook.</summary>
    Hook = 7,

    /// <summary><c>memory</c>: use the runtime's memory.</summary>
    Memory = 8,

    /// <summary><c>workflow</c>: run a workflow.</summary>
    Workflow = 9,

    /// <summary><c>extension-env-access</c>: let an extension read the environment.</summary>
    ExtensionEnvAccess = 10,

    /// <summary><c>extension-management</c>: install or change an extension.</summary>
    ExtensionManagement = 11,

    /// <summary><c>extension-permission-access</c>: let an extension use permissions.</summary>
    ExtensionPermissionAccess = 12,
}

/// <summary>Maps permission kinds to and from the runtime's names.</summary>
public static class PermissionKinds
{
    private static readonly Dictionary<string, PermissionKind> ByWireName = new(StringComparer.Ordinal)
    {
        ["shell"] = PermissionKind.Shell,
        ["url"] = PermissionKind.Url,
        ["read"] = PermissionKind.Read,
        ["write"] = PermissionKind.Write,
        ["mcp"] = PermissionKind.Mcp,
        ["custom-tool"] = PermissionKind.CustomTool,
        ["hook"] = PermissionKind.Hook,
        ["memory"] = PermissionKind.Memory,
        ["workflow"] = PermissionKind.Workflow,
        ["extension-env-access"] = PermissionKind.ExtensionEnvAccess,
        ["extension-management"] = PermissionKind.ExtensionManagement,
        ["extension-permission-access"] = PermissionKind.ExtensionPermissionAccess,
    };

    /// <summary>The runtime's names for the known kinds.</summary>
    public static IReadOnlyCollection<string> WireNames => ByWireName.Keys;

    /// <summary>
    /// Maps a runtime kind name, compared exactly, to a kind. Anything else, including null,
    /// a different case and an undefined numeric value, is <see cref="PermissionKind.Unknown"/>.
    /// </summary>
    public static PermissionKind FromWireName(string? wireName) =>
        wireName is not null && ByWireName.TryGetValue(wireName, out var kind) ? kind : PermissionKind.Unknown;

    /// <summary>
    /// True when a request of this kind must be denied without being offered to a human:
    /// <see cref="PermissionKind.Unknown"/> and any value outside the defined set.
    /// </summary>
    public static bool IsAlwaysDenied(PermissionKind kind) =>
        kind == PermissionKind.Unknown || !Enum.IsDefined(kind);
}
