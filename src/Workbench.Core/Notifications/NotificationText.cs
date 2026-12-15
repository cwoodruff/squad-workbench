using System.Globalization;
using Workbench.Core.Approvals;
using Workbench.Core.Sessions;

namespace Workbench.Core.Notifications;

/// <summary>
/// Builds notification text (WB-043, SEC-10). A notification never carries the command, the approval title,
/// paths or URLs, which are agent text. What it does carry is the permission kind (an enum), a fixed sentence,
/// and the project folder name, which passes through <see cref="ApprovalText.MakeVisible"/> and is shortened.
/// </summary>
public static class NotificationText
{
    private const int ProjectLength = 60;

    /// <summary>The notification for a pending approval.</summary>
    public static Notification ForApproval(ApprovalRequest request, string workingDirectory)
    {
        ArgumentNullException.ThrowIfNull(request);
        return new Notification(
            "approval:" + request.Id,
            "Approval needed",
            $"{Project(workingDirectory)}: a {KindLabel(request.Kind)} request is waiting for your decision.");
    }

    /// <summary>The notification for a session that finished its turn and awaits input.</summary>
    public static Notification ForInput(SessionId session, DateTimeOffset since, string workingDirectory) => new(
        "input:" + session + ":" + since.UtcTicks.ToString(CultureInfo.InvariantCulture),
        "Session needs you",
        $"{Project(workingDirectory)}: the session is waiting for your input.");

    /// <summary>The project folder name, made visible and shortened. Never empty.</summary>
    public static string Project(string workingDirectory)
    {
        workingDirectory ??= string.Empty;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(workingDirectory));
        if (string.IsNullOrEmpty(name))
        {
            name = workingDirectory;
        }

        var visible = ApprovalText.MakeVisible(name);
        if (visible.Length > ProjectLength)
        {
            var cut = ProjectLength - 1;
            if (char.IsHighSurrogate(visible[cut - 1]))
            {
                cut--;
            }

            visible = visible[..cut] + "…";
        }

        return visible.Length == 0 ? "A project" : visible;
    }

    private static string KindLabel(PermissionKind kind) => kind switch
    {
        PermissionKind.Shell => "shell command",
        PermissionKind.Url => "web access",
        PermissionKind.Read => "file read",
        PermissionKind.Write => "file write",
        PermissionKind.Mcp => "tool server",
        PermissionKind.CustomTool => "custom tool",
        _ => "permission",
    };
}
