namespace Workbench.Core.Health;

/// <summary>One check from <c>squad health --json</c> (spec 2.14, 5.1).</summary>
/// <param name="Id">
/// The check id: one of <see cref="KnownIds"/>, another id that passes the SEC-11 name rule, or
/// <see cref="UnknownId"/> when the report's id is missing or fails that rule (it is never echoed).
/// </param>
/// <param name="Status">The status; <see cref="HealthStatus.Unknown"/> for any status Squad 2.0 does not define.</param>
/// <param name="Message">
/// The check's message in display form (SEC-10): control, line-break, bidirectional and invisible
/// characters are shown as visible escapes and the text is shortened. Untrusted; it can contain
/// local paths, so it goes only to the Squad tab and the local log (SEC-13).
/// </param>
/// <param name="Diagnostics">The check's diagnostics, in the same display form as <paramref name="Message"/>, capped in number.</param>
public sealed record HealthCheck(string Id, HealthStatus Status, string? Message, IReadOnlyList<string> Diagnostics)
{
    /// <summary>The id shown for a check whose id is missing or fails the SEC-11 name rule.</summary>
    public const string UnknownId = "unknown";

    /// <summary>The five checks Squad 2.0 reports, in its order.</summary>
    public static IReadOnlyList<string> KnownIds { get; } = ["team", "registry-charters", "routing", "state-backend", "env-vars"];

    /// <summary>Whether <see cref="Id"/> is one of the five Squad 2.0 checks. Any other id is shown as unknown.</summary>
    public bool IsKnownCheck => KnownIds.Contains(Id, StringComparer.Ordinal);
}
