using Microsoft.Extensions.Logging;

namespace Workbench.Core.Settings;

/// <summary>
/// The per-user settings (FR-27). They hold security-relevant choices that a repository must not
/// be able to change, so they are read only from the user's settings directory
/// (<see cref="IUserDirectories.Settings"/>), never from a project (SEC-08, SEC-14).
/// </summary>
/// <remarks>
/// Instances are immutable. A new value is made with a <c>with</c> expression and saved through
/// <see cref="ISettingsStore.SaveAsync"/>. A property missing from the file keeps its default.
/// </remarks>
internal sealed record WorkbenchSettings
{
    /// <summary>The schema version this build reads and writes.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>The default for <see cref="SessionLimit"/>.</summary>
    public const int DefaultSessionLimit = 4;

    /// <summary>The smallest allowed <see cref="SessionLimit"/>.</summary>
    public const int MinSessionLimit = 1;

    /// <summary>The largest allowed <see cref="SessionLimit"/>.</summary>
    public const int MaxSessionLimit = 16;

    /// <summary>The shortest allowed <see cref="DenyAfterTimeout"/>.</summary>
    public static readonly TimeSpan MinDenyAfterTimeout = TimeSpan.FromMinutes(1);

    /// <summary>The longest allowed <see cref="DenyAfterTimeout"/>.</summary>
    public static readonly TimeSpan MaxDenyAfterTimeout = TimeSpan.FromDays(1);

    /// <summary>The settings every new install starts with.</summary>
    public static WorkbenchSettings Defaults { get; } = new();

    /// <summary>The file's schema version. Only <see cref="CurrentSchemaVersion"/> is accepted.</summary>
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>How many sessions may run at once (WB-027 enforces it).</summary>
    public int SessionLimit { get; init; } = DefaultSessionLimit;

    /// <summary>Whether the app starts when the user logs in. Off by default.</summary>
    public bool StartAtLogin { get; init; }

    /// <summary>Whether the app raises operating system notifications (FR-12). On by default.</summary>
    public bool Notifications { get; init; } = true;

    /// <summary>
    /// Whether Squad state may be read from a team root or state directory outside the opened
    /// project (SEC-08). Off by default, and only the user can turn it on.
    /// </summary>
    public bool FollowExternalSquadState { get; init; }

    /// <summary>
    /// After how long an unanswered approval is denied (SEC-03). <see langword="null"/> means off,
    /// the default: the approval stays pending. The only automatic outcome is a denial. It has no
    /// effect until WB-045.
    /// </summary>
    public TimeSpan? DenyAfterTimeout { get; init; }

    /// <summary>The minimum level written to the log (WB-021 binds it to the level switch).</summary>
    public LogLevel LogLevel { get; init; } = LogLevel.Information;

    /// <summary>Lists every problem with these values. An empty list means they are valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();

        if (SchemaVersion != CurrentSchemaVersion)
        {
            problems.Add($"{nameof(SchemaVersion)} is {SchemaVersion}; this build reads only {CurrentSchemaVersion}.");
        }

        if (SessionLimit is < MinSessionLimit or > MaxSessionLimit)
        {
            problems.Add($"{nameof(SessionLimit)} is {SessionLimit}; it must be from {MinSessionLimit} to {MaxSessionLimit}.");
        }

        if (DenyAfterTimeout is { } timeout && (timeout < MinDenyAfterTimeout || timeout > MaxDenyAfterTimeout))
        {
            problems.Add(
                $"{nameof(DenyAfterTimeout)} is {timeout}; it must be off or from {MinDenyAfterTimeout} to {MaxDenyAfterTimeout}.");
        }

        if (!Enum.IsDefined(LogLevel))
        {
            problems.Add($"{nameof(LogLevel)} is {(int)LogLevel}, which is not a log level.");
        }

        return problems;
    }
}
