using System.Collections.ObjectModel;
using System.Text.Json;
using Workbench.Core.Runtime;

namespace Workbench.Core.SquadContext;

/// <summary>
/// The <see cref="ISquadConfigReader"/> (WB-051): reads <c>config.json</c> through
/// <see cref="ConfinedFile"/> and parses it with <see cref="Parse"/>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>Syntax is strict JSON, as Squad's own <c>JSON.parse</c> reads it. Content is
/// read tolerantly: only the keys of spec 2.14 are looked at, a key whose value has the wrong type
/// or an unrecognized value is ignored, and a key repeated is taken at its last occurrence, as
/// <c>JSON.parse</c> does.</description></item>
/// <item><description>Agent and model names (<c>defaultModel</c>, the keys and values of
/// <c>agentModelOverrides</c>) and host slugs (<c>clients</c>) must pass SEC-11; any other is
/// dropped with an <see cref="SquadWarningKind.InvalidName"/> warning that does not repeat it.</description></item>
/// <item><description>The cost ceiling is read from <c>costPolicy.maxCategory</c>, then from
/// <c>models.costPolicy.maxCategory</c>; the first recognized value wins.</description></item>
/// </list>
/// </remarks>
internal sealed class SquadConfigReader : ISquadConfigReader
{
    /// <summary>The file name in the squad directory.</summary>
    public const string FileName = "config.json";

    /// <summary>The largest file parsed, in bytes. A real config is well under 1 KiB.</summary>
    public const int MaxBytes = 64 * 1024;

    /// <summary>The longest untrusted hint kept (<c>teamRoot</c>, <c>stateLocation</c>, <c>projectKey</c>).</summary>
    public const int MaxHintLength = 4096;

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 16,
    };

    /// <inheritdoc />
    public async Task<SquadConfig> ReadAsync(SquadRoot root, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(root);

        if (!TrySegments(root, out var segments))
        {
            return SquadConfig.Empty(ConfigStatus.Refused, RefusedWarning());
        }

        ConfinedRead read;
        try
        {
            read = await ConfinedFile.ReadAsync(root.AcceptedRoot, segments, MaxBytes, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return SquadConfig.Empty(ConfigStatus.Unreadable, new SquadWarning(
                SquadWarningKind.Unreadable, $"The Squad {FileName} could not be read, so it was ignored."));
        }

        return read switch
        {
            ConfinedRead.Absent => SquadConfig.Empty(ConfigStatus.Absent),
            ConfinedRead.Refused => SquadConfig.Empty(ConfigStatus.Refused, RefusedWarning()),
            ConfinedRead.Found { Truncated: true } => SquadConfig.Empty(ConfigStatus.Unreadable, new SquadWarning(
                SquadWarningKind.Unreadable, $"The Squad {FileName} is larger than {MaxBytes} bytes, so it was ignored.")),
            ConfinedRead.Found found => Parse(found.Bytes),
            _ => throw new InvalidOperationException("Unexpected read outcome."),
        };
    }

    /// <summary>Parses the file's UTF-8 content. Never throws.</summary>
    internal static SquadConfig Parse(ReadOnlyMemory<byte> utf8)
    {
        ReadOnlySpan<byte> bom = [0xEF, 0xBB, 0xBF];
        if (utf8.Span.StartsWith(bom))
        {
            utf8 = utf8[bom.Length..];
        }

        try
        {
            using var document = JsonDocument.Parse(utf8, ParseOptions);
            var top = document.RootElement;
            if (top.ValueKind != JsonValueKind.Object)
            {
                return Unparsable("it is not a JSON object");
            }

            var warnings = new List<SquadWarning>();
            var defaultModel = Last(top, "defaultModel") is { } model ? ModelName(model, "defaultModel", warnings) : null;

            return new SquadConfig(
                ConfigStatus.Read,
                defaultModel,
                Overrides(Last(top, "agentModelOverrides"), warnings),
                ProfileFrom(Last(top, "modelProfile")),
                Last(top, "economyMode") is { ValueKind: JsonValueKind.True or JsonValueKind.False } economy ? economy.GetBoolean() : null,
                CategoryFrom(Last(Last(top, "costPolicy"), "maxCategory")) ?? CategoryFrom(Last(Last(Last(top, "models"), "costPolicy"), "maxCategory")),
                ClientsFrom(Last(top, "clients"), warnings),
                BackendFrom(Last(top, "stateBackend")),
                Hint(Last(top, "teamRoot")),
                Hint(Last(top, "stateLocation")),
                Hint(Last(top, "projectKey")),
                warnings.AsReadOnly());
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return Unparsable("it is not valid JSON");
        }
    }

    /// <summary>
    /// The segments from the accepted root to <c>config.json</c>. False when the squad directory
    /// is not under the accepted root at all.
    /// </summary>
    private static bool TrySegments(SquadRoot root, out string[] segments)
    {
        segments = [];
        if (!Path.IsPathFullyQualified(root.AcceptedRoot) || !Path.IsPathFullyQualified(root.SquadDirectory))
        {
            return false;
        }

        var relative = Path.GetRelativePath(root.AcceptedRoot, root.SquadDirectory);
        if (Path.IsPathRooted(relative))
        {
            return false;
        }

        var parts = relative == "."
            ? []
            : relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(part => part is "." or ".."))
        {
            return false;
        }

        segments = [.. parts, FileName];
        return true;
    }

    /// <summary>The value of the last property named <paramref name="name"/>, when <paramref name="element"/> is an object.</summary>
    private static JsonElement? Last(JsonElement? element, string name)
    {
        if (element is not { ValueKind: JsonValueKind.Object } value)
        {
            return null;
        }

        JsonElement? found = null;
        foreach (var property in value.EnumerateObject())
        {
            if (property.NameEquals(name))
            {
                found = property.Value;
            }
        }

        return found;
    }

    private static string? ModelName(JsonElement value, string key, List<SquadWarning> warnings)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.String && value.GetString() is { } name && RuntimeNames.IsValid(name))
        {
            return name;
        }

        warnings.Add(new(SquadWarningKind.InvalidName, $"The model name in {key} is not a valid name ({RuntimeNames.Pattern}), so it was ignored."));
        return null;
    }

    private static ReadOnlyDictionary<string, string> Overrides(JsonElement? element, List<SquadWarning> warnings)
    {
        var overrides = new Dictionary<string, string>(StringComparer.Ordinal);
        if (element is { ValueKind: JsonValueKind.Object } value)
        {
            foreach (var property in value.EnumerateObject())
            {
                if (!RuntimeNames.IsValid(property.Name))
                {
                    warnings.Add(new(SquadWarningKind.InvalidName, $"An agent name in agentModelOverrides is not a valid name ({RuntimeNames.Pattern}), so its override was ignored."));
                    overrides.Remove(property.Name);
                    continue;
                }

                if (property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() is { } model && RuntimeNames.IsValid(model))
                {
                    overrides[property.Name] = model;
                    continue;
                }

                // The agent name is valid, so it may be named; the model name is not repeated.
                warnings.Add(new(SquadWarningKind.InvalidName, $"The model name for agent {property.Name} in agentModelOverrides is not a valid name ({RuntimeNames.Pattern}), so it was ignored."));
                overrides.Remove(property.Name);
            }
        }

        return overrides.AsReadOnly();
    }

    private static ReadOnlyCollection<string>? ClientsFrom(JsonElement? element, List<SquadWarning> warnings)
    {
        if (element is not { } value)
        {
            return null;
        }

        var clients = new List<string>();
        if (value.ValueKind != JsonValueKind.Array)
        {
            // Present but not a list: no host can be confirmed.
            return clients.AsReadOnly();
        }

        var invalid = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } slug && RuntimeNames.IsValid(slug))
            {
                if (!clients.Contains(slug, StringComparer.OrdinalIgnoreCase))
                {
                    clients.Add(slug);
                }
            }
            else
            {
                invalid++;
            }
        }

        if (invalid > 0)
        {
            warnings.Add(new(SquadWarningKind.InvalidName, invalid == 1
                ? $"A host name in clients is not a valid name ({RuntimeNames.Pattern}), so it was ignored."
                : $"{invalid} host names in clients are not valid names ({RuntimeNames.Pattern}), so they were ignored."));
        }

        return clients.AsReadOnly();
    }

    private static ModelProfile? ProfileFrom(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.String } value
            ? value.GetString() switch
            {
                "quality-first" => ModelProfile.QualityFirst,
                "balanced" => ModelProfile.Balanced,
                "economy" => ModelProfile.Economy,
                "hydrafusion" => ModelProfile.Hydrafusion,
                _ => null,
            }
            : null;

    private static CostCategory? CategoryFrom(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.String } value
            ? value.GetString() switch
            {
                "lightweight" => CostCategory.Lightweight,
                "versatile" => CostCategory.Versatile,
                "powerful" => CostCategory.Powerful,
                _ => null,
            }
            : null;

    private static StateBackendKind? BackendFrom(JsonElement? element) =>
        element switch
        {
            null or { ValueKind: JsonValueKind.Null } => null,
            { ValueKind: JsonValueKind.String } value => value.GetString() switch
            {
                "local" => StateBackendKind.Local,
                "orphan" => StateBackendKind.Orphan,
                "two-layer" => StateBackendKind.TwoLayer,
                "external-stub" => StateBackendKind.ExternalStub,
                _ => StateBackendKind.Other,
            },

            // Present but not a name Squad defines: not local, so stale files are never shown as current (FR-17).
            _ => StateBackendKind.Other,
        };

    private static string? Hint(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.String } value
        && value.GetString() is { Length: > 0 and <= MaxHintLength } text
        && !text.Contains('\0', StringComparison.Ordinal)
            ? text
            : null;

    private static SquadConfig Unparsable(string reason) =>
        SquadConfig.Empty(ConfigStatus.Unreadable, new SquadWarning(
            SquadWarningKind.Unreadable, $"The Squad {FileName} was ignored because {reason}."));

    private static SquadWarning RefusedWarning() =>
        new(SquadWarningKind.Refused, $"The Squad {FileName} was not read: it, or its folder, is a link that leaves the project, or it is not a regular file (SEC-07).");
}
