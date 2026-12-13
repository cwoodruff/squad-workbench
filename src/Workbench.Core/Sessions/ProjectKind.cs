namespace Workbench.Core.Sessions;

/// <summary>The kind of project a session runs in (spec 2.9). WB-023 detects it.</summary>
public enum ProjectKind
{
    /// <summary>A folder with no Squad team.</summary>
    Plain = 0,

    /// <summary>A folder whose repository has a Squad team.</summary>
    Squad = 1,
}
