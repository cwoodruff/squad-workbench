using System.Text.Json;
using System.Text.Json.Serialization;

namespace Workbench.Core.Settings;

/// <summary>
/// The System.Text.Json options for <c>settings.json</c>. Parsing is strict: an unknown
/// property, a comment or a trailing comma makes the file corrupt, so nothing in it is ever
/// silently ignored. A property missing from the file keeps its default.
/// </summary>
/// <remarks>
/// This uses the reflection serializer, not source generation. Core's compile-set guard
/// (<c>ProjectDependencyTests.CoreCompilesOnlyItsOwnSourcesAndOnlyTheAdapterNamesTheSdk</c>)
/// accepts generator output only when the generator is named in the test, and changing that
/// check is for its owners to decide (see the WB-020 pull request).
/// </remarks>
internal static class SettingsJsonContext
{
    /// <summary>Read-only options; safe to share between threads.</summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    public static byte[] Serialize(WorkbenchSettings settings) =>
        JsonSerializer.SerializeToUtf8Bytes(settings, Options);

    /// <exception cref="JsonException">The content is not valid settings JSON.</exception>
    public static WorkbenchSettings? Deserialize(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize<WorkbenchSettings>(utf8Json, Options);

    public static string SerializeToString(WorkbenchSettings settings) =>
        JsonSerializer.Serialize(settings, Options);

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.General)
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            ReadCommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
            NumberHandling = JsonNumberHandling.Strict,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) },
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
