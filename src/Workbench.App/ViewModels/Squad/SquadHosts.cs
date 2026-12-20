using Workbench.Core.Approvals;

namespace Workbench.App.ViewModels.Squad;

/// <summary>
/// The hosts a Squad project is set up for, from <c>clients</c> in its <c>config.json</c> (WB-057,
/// FR-18). The app drives GitHub Copilot only, so a project whose <c>clients</c> leaves Copilot out
/// gets a warning and the Squad command that adds it.
/// </summary>
/// <remarks>
/// The warning is fixed app text and never repeats a host name. Host names are shown only through
/// <see cref="Describe"/>, escaped (SEC-10), although Core has already dropped any that is not a valid
/// name (SEC-11).
/// </remarks>
internal static class SquadHosts
{
    /// <summary>Squad's client name for GitHub Copilot.</summary>
    public const string Copilot = "copilot";

    /// <summary>The Squad command that adds the Copilot client (decision 1g, fixture <c>config/clients.json</c>).</summary>
    public const string AddCopilotCommand = "squad client add copilot";

    /// <summary>Shown when <c>clients</c> is absent: Squad's own default applies and nothing is warned.</summary>
    public const string NotSetText = "Not set (config.json has no clients list, so Squad's default applies)";

    /// <summary>Shown when <c>clients</c> is present but names no host.</summary>
    public const string NoneText = "None (the clients list in config.json is empty)";

    /// <summary>The warning shown when <c>clients</c> exists and does not include Copilot. It never blocks starting a session.</summary>
    public const string WarningText =
        "This project's Squad team is not set up for GitHub Copilot: the clients list in config.json does not include it. " +
        "Squad Workbench runs sessions with GitHub Copilot only, so the Squad agent may be missing and the session may use the default agent. " +
        "You can still start the session. To add Copilot, run this Squad command in the project folder:";

    /// <summary>
    /// True when <paramref name="clients"/> exists and does not include Copilot. An absent list
    /// (null) is never warned about (WB-057 AC 2); an empty list is (it names no host at all).
    /// </summary>
    public static bool LacksCopilot(IReadOnlyList<string>? clients) =>
        clients is not null && !clients.Contains(Copilot, StringComparer.OrdinalIgnoreCase);

    /// <summary>The configured hosts in one line, each name escaped (SEC-10).</summary>
    public static string Describe(IReadOnlyList<string>? clients) => clients switch
    {
        null => NotSetText,
        [] => NoneText,
        _ => string.Join(", ", clients.Select(ApprovalText.MakeVisible)),
    };
}
