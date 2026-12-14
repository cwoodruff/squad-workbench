using System.Globalization;
using Workbench.Core.Sessions;

namespace Workbench.App.Sessions;

/// <summary>The words the session screens use for a session (spec 2.11), in one place so every screen says the same thing.</summary>
internal static class SessionText
{
    private const int PromptSummaryLength = 120;

    /// <summary>The project: the last segment of the working directory.</summary>
    public static string Project(string workingDirectory)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(workingDirectory));
        return string.IsNullOrEmpty(name) ? workingDirectory : name;
    }

    /// <summary>The first line of the prompt, shortened.</summary>
    public static string PromptSummary(string prompt)
    {
        var line = prompt.AsSpan().Trim();
        var end = line.IndexOfAny('\r', '\n');
        if (end >= 0)
        {
            line = line[..end].TrimEnd();
        }

        return line.Length <= PromptSummaryLength ? line.ToString() : string.Concat(line[..(PromptSummaryLength - 1)], "…");
    }

    public static string Status(SessionStatus status) => status switch
    {
        SessionStatus.Starting => "Starting",
        SessionStatus.Running => "Running",
        SessionStatus.AwaitingApproval => "Waiting for approval",
        SessionStatus.AwaitingInput => "Waiting for input",
        SessionStatus.Stopping => "Stopping",
        SessionStatus.Stopped => "Stopped",
        SessionStatus.Completed => "Completed",
        SessionStatus.Failed => "Failed",
        _ => status.ToString(),
    };

    /// <summary>What the session waits for, or null when it waits for nothing.</summary>
    public static string? Waiting(SessionInfo info) => info.Status switch
    {
        SessionStatus.AwaitingApproval => info.PendingApprovals > 1 ? $"{info.PendingApprovals} approvals pending" : "Approval needed",
        SessionStatus.AwaitingInput => info.PendingApprovals > 0 ? $"Input needed, {info.PendingApprovals} approvals pending" : "Input needed",
        _ when info.PendingApprovals > 0 => info.PendingApprovals == 1 ? "Approval needed" : $"{info.PendingApprovals} approvals pending",
        _ => null,
    };

    /// <summary>How a finished session ended, in words.</summary>
    public static string Final(SessionInfo info)
    {
        var when = info.EndedAt is { } ended ? $" after {Duration((ended - info.CreatedAt).Duration())}" : "";
        return info.Status switch
        {
            SessionStatus.Completed => "Completed" + when + ".",
            SessionStatus.Stopped => "Stopped by you" + when + ".",
            SessionStatus.Failed when info.ExitReason == ExitReason.StoppedBeforeStart => "Stopped before it started.",
            SessionStatus.Failed => "Failed" + when + ".",
            _ => Status(info.Status),
        };
    }

    public static bool IsFinished(SessionStatus status) =>
        status is SessionStatus.Stopped or SessionStatus.Completed or SessionStatus.Failed;

    /// <summary>The time the session has run: until it ended, or until <paramref name="now"/> while it has not.</summary>
    public static string Elapsed(SessionInfo info, DateTimeOffset now) =>
        Duration(((info.EndedAt ?? now) - info.CreatedAt).Duration());

    public static string Duration(TimeSpan span)
    {
        var culture = CultureInfo.InvariantCulture;
        if (span.TotalSeconds < 60)
        {
            return string.Create(culture, $"{(int)span.TotalSeconds}s");
        }

        if (span.TotalHours < 1)
        {
            return string.Create(culture, $"{span.Minutes}m {span.Seconds:00}s");
        }

        if (span.TotalDays < 1)
        {
            return string.Create(culture, $"{(int)span.TotalHours}h {span.Minutes:00}m");
        }

        return string.Create(culture, $"{(int)span.TotalDays}d {span.Hours}h");
    }
}
