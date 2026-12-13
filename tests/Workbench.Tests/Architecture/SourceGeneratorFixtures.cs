using System.Text.Json.Serialization;

namespace Workbench.Tests.Architecture;

/// <summary>
/// Test-only fixture (WB-012c): makes the System.Text.Json source generator run on this test
/// assembly, so the compile-set guard is checked against the path the compiler really gives that
/// generator's documents. The Regex generator already runs here for <c>[GeneratedRegex]</c>.
/// </summary>
internal sealed record SourceGeneratorFixture(string Name);

[JsonSerializable(typeof(SourceGeneratorFixture))]
internal sealed partial class SourceGeneratorFixtureJsonContext : JsonSerializerContext;
