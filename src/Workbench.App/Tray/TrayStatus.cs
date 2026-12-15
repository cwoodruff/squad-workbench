using System.Globalization;
using Workbench.App.Sessions;
using Workbench.Core.Sessions;

namespace Workbench.App.Tray;

/// <summary>The three states of the tray icon (spec 2.11, FR-10).</summary>
internal enum TrayState
{
    /// <summary>No session is running and nothing needs the user.</summary>
    Idle,

    /// <summary>At least one session is running and nothing needs the user.</summary>
    Running,

    /// <summary>Something needs the user: an approval or a session awaiting input.</summary>
    NeedsYou,
}

/// <summary>What the tray shows now: the state, how many things need the user, and the tooltip.</summary>
/// <param name="State">The icon state.</param>
/// <param name="Pending">The number of things that need the user.</param>
/// <param name="Running">The number of sessions that have not finished.</param>
internal sealed record TrayStatus(TrayState State, int Pending, int Running)
{
    /// <summary>Computes the status. Needs you wins over running, running over idle.</summary>
    public static TrayStatus From(IEnumerable<SessionInfo> sessions, int pending)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        var running = sessions.Count(session => !SessionText.IsFinished(session.Status));
        var state = pending > 0 ? TrayState.NeedsYou : running > 0 ? TrayState.Running : TrayState.Idle;
        return new TrayStatus(state, Math.Max(pending, 0), running);
    }

    /// <summary>The tooltip, which says the state in words so colour is never the only cue.</summary>
    public string Tooltip => State switch
    {
        TrayState.NeedsYou => Pending == 1 ? "Squad Workbench: 1 thing needs you" : string.Create(CultureInfo.InvariantCulture, $"Squad Workbench: {Pending} things need you"),
        TrayState.Running => Running == 1 ? "Squad Workbench: 1 session running" : string.Create(CultureInfo.InvariantCulture, $"Squad Workbench: {Running} sessions running"),
        _ => "Squad Workbench: idle",
    };

    /// <summary>The "Needs you" menu item's text, with the count when there is one.</summary>
    public string NeedsYouMenuText => Pending > 0 ? string.Create(CultureInfo.InvariantCulture, $"Needs you ({Pending})") : "Needs you";
}
