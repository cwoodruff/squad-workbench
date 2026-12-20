using CommunityToolkit.Mvvm.ComponentModel;
using Workbench.Core.Approvals;
using Workbench.Core.Health;

namespace Workbench.App.ViewModels.Squad;

/// <summary>The colour family a health status is drawn in. Never the only cue: each status also has its own glyph and words.</summary>
internal enum SquadTone
{
    Good,
    Neutral,
    Attention,
    Bad,
    Muted,
    Unknown,
}

/// <summary>How one health status looks and reads: a glyph, words and a tone, each distinct per status (WB-056 AC 2).</summary>
/// <param name="Glyph">A symbol that tells the status apart without colour.</param>
/// <param name="Label">The status in words, shown next to the glyph and spoken by screen readers.</param>
/// <param name="Tone">The colour family.</param>
internal sealed record SquadStatusLook(string Glyph, string Label, SquadTone Tone);

/// <summary>One health check row (FR-16).</summary>
/// <param name="Name">The check id for the five Squad 2.0 checks; "unknown" for any other id (spec 2.14).</param>
/// <param name="Look">The status presentation.</param>
/// <param name="Message">The check's message in Core's display form (already escaped and shortened), or null.</param>
/// <param name="Diagnostics">The check's diagnostics in the same form.</param>
internal sealed record SquadHealthCheckRow(string Name, SquadStatusLook Look, string? Message, IReadOnlyList<string> Diagnostics)
{
    /// <summary>What a screen reader says for the row: the check, the status in words and the message.</summary>
    public string AccessibleName => Message is null ? $"{Name}: {Look.Label}" : $"{Name}: {Look.Label}. {Message}";

    /// <summary>True when there are diagnostics to show.</summary>
    public bool HasDiagnostics => Diagnostics.Count > 0;
}

/// <summary>
/// Squad health on the Squad tab (WB-056, FR-16): a row per check with all five statuses and
/// "unknown", or the reason health is unavailable. Health results stop here: only the Squad tab view
/// models name health types (SEC-13), and the view binds to the strings below.
/// </summary>
internal sealed partial class SquadHealthViewModel : ObservableObject
{
    internal const string NotRunText = "Health runs when the Squad tab is opened.";
    internal const string RunningText = "Running squad health…";
    internal const string UnavailablePrefix = "Squad health is unavailable: ";
    internal const string FailedText = "Squad health is unavailable: it could not be run.";
    internal const string UnknownName = HealthCheck.UnknownId;

    /// <summary>How each status looks. Glyphs, words and tones are all different, so no status relies on colour alone.</summary>
    public static SquadStatusLook Look(HealthStatus status) => status switch
    {
        HealthStatus.Pass => new("\u2713", "Pass", SquadTone.Good),
        HealthStatus.Info => new("i", "Information", SquadTone.Neutral),
        HealthStatus.Warn => new("!", "Warning", SquadTone.Attention),
        HealthStatus.Fail => new("\u2717", "Fail", SquadTone.Bad),
        HealthStatus.Skip => new("\u2013", "Skipped", SquadTone.Muted),
        _ => new("?", "Unknown", SquadTone.Unknown),
    };

    /// <summary>One line about the run as a whole.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = NotRunText;

    /// <summary>The checks in report order; empty when there is no report.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SquadHealthCheckRow> Checks { get; private set; } = [];

    /// <summary>Shows that health is running.</summary>
    internal void ShowRunning()
    {
        Summary = RunningText;
        Checks = [];
    }

    /// <summary>Shows a result.</summary>
    internal void Show(HealthResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Available)
        {
            // The reason is Core's display form for anything that came from outside (a PATH entry, a parser message).
            Summary = UnavailablePrefix + (result.UnavailableReason ?? "no reason was given.");
            Checks = [];
            return;
        }

        var overall = result.OverallPass switch
        {
            true => "Overall: pass.",
            false => "Overall: fail.",
            null => "Overall: unknown.",
        };
        Summary = result.SquadVersion is { } version ? $"{overall} Squad {ApprovalText.MakeVisible(version)}." : overall;
        Checks = [.. result.Checks.Select(check => new SquadHealthCheckRow(
            check.IsKnownCheck ? check.Id : UnknownName,
            Look(check.Status),
            check.Message,
            check.Diagnostics))];
    }

    /// <summary>Shows that health was not run on purpose, and why (app text only).</summary>
    internal void ShowNotRun(string reason)
    {
        Summary = reason;
        Checks = [];
    }

    /// <summary>Shows that health could not be run at all.</summary>
    internal void ShowFailed()
    {
        Summary = FailedText;
        Checks = [];
    }
}
