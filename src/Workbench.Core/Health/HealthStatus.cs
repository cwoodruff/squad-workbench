namespace Workbench.Core.Health;

/// <summary>
/// The status of one Squad health check (spec 2.14, FR-16). <see cref="Unknown"/> stands for any
/// status the report gives that is not one of the five Squad 2.0 statuses; the raw value is not kept.
/// </summary>
public enum HealthStatus
{
    /// <summary><c>pass</c>.</summary>
    Pass,

    /// <summary><c>info</c> (added in Squad 2.0).</summary>
    Info,

    /// <summary><c>warn</c> (added in Squad 2.0).</summary>
    Warn,

    /// <summary><c>fail</c>.</summary>
    Fail,

    /// <summary><c>skip</c>.</summary>
    Skip,

    /// <summary>Any other status. Shown as "unknown"; the report is not rejected for it.</summary>
    Unknown,
}
