namespace Workbench.Core.Sessions;

/// <summary>
/// Identifies one Workbench session (spec 2.9). The Workbench mints it, not the runtime: the
/// runtime's own string id is kept separately as <see cref="Session.RuntimeSessionId"/>.
/// </summary>
/// <param name="Value">The underlying value. <see cref="Guid.Empty"/> is not a valid id.</param>
public readonly record struct SessionId(Guid Value)
{
    /// <summary>Mints a new, unique id.</summary>
    public static SessionId New() => new(Guid.NewGuid());

    /// <summary>False for <c>default(SessionId)</c>, which no session may use.</summary>
    public bool IsValid => Value != Guid.Empty;

    public override string ToString() => Value.ToString("D");
}
