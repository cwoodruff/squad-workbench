using Workbench.Core.Runtime.Copilot;

namespace Workbench.Copilot.Tests;

/// <summary>
/// Every test class that starts a session through <see cref="RuntimeProcessDiscovery.StartAndClaimAsync"/>
/// (directly, or through <see cref="CopilotSessionRuntime"/>) shares the adapter-wide static start
/// lock. A test in one class that holds that lock would make another class's first start, which waits
/// for it only briefly (some tests use a 200 ms bound to prove the refusal comes in time), be refused
/// before it sends (#187, Kane R-K1). xUnit runs the classes of one collection one at a time, so a
/// class that starts a session must carry <c>[Collection(SharedStartLock.Name)]</c>.
/// </summary>
[CollectionDefinition(Name)]
public sealed class SharedStartLock
{
    /// <summary>The collection name.</summary>
    public const string Name = "Runtime start lock";
}
