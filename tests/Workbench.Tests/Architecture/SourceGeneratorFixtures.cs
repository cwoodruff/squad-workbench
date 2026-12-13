using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace Workbench.Tests.Architecture;

/// <summary>
/// Test-only fixtures (WB-012c): make the System.Text.Json and logging source generators run on
/// this test assembly, so the compile-set guard is checked against the paths the compiler really
/// gives those generators' documents. The Regex generator already runs here for
/// <c>[GeneratedRegex]</c>.
/// </summary>
internal sealed record SourceGeneratorFixture(string Name);

[JsonSerializable(typeof(SourceGeneratorFixture))]
internal sealed partial class SourceGeneratorFixtureJsonContext : JsonSerializerContext;

internal static partial class SourceGeneratorFixtureLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Fixture {Name}")]
    public static partial void Fixture(ILogger logger, string name);
}
