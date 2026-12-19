using Workbench.Core.Runtime;

namespace Workbench.App.Sessions;

/// <summary>
/// The runtime the app runs every session on, as the Info tab names it (WB-059). The composition
/// root builds it from the runtime it chose, so the name and the capabilities always match that
/// runtime.
/// </summary>
/// <param name="Name">The runtime's display name.</param>
/// <param name="Capabilities">What the runtime reports it can do (ADR-0004: unproven means unsupported).</param>
internal sealed record SessionRuntimeDescription(string Name, RuntimeCapabilities Capabilities);
