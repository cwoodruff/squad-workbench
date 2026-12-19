using System.Text;
using System.Text.Json;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;

namespace Workbench.Core.Health;

/// <summary>A parsed <c>squad-health/v1</c> report.</summary>
internal sealed record HealthReport(bool? OverallPass, IReadOnlyList<HealthCheck> Checks, HealthMetadata Metadata, string? CliVersion);

/// <summary>
/// Parses <c>squad health --json</c> output (spec 2.14, 5.1) as untrusted input: size and depth
/// caps, only the known fields read, unknown fields ignored, unknown ids and statuses kept as
/// unknown, names checked with SEC-11, and every displayed string put in display form (SEC-10).
/// </summary>
internal static class HealthReportParser
{
    /// <summary>The only schema accepted.</summary>
    public const string Schema = "squad-health/v1";

    /// <summary>The largest report parsed, the same as the Squad runner's output cap.</summary>
    public const int MaxReportBytes = 1024 * 1024;

    /// <summary>At most this many checks are kept; Squad 2.0 reports five.</summary>
    public const int MaxChecks = 64;

    /// <summary>At most this many diagnostics are kept per check.</summary>
    public const int MaxDiagnostics = 32;

    /// <summary>Messages and diagnostics are shortened to this many characters before they are made visible.</summary>
    public const int MaxTextLength = 2048;

    /// <summary>A resolved path longer than this is dropped.</summary>
    public const int MaxPathLength = 4096;

    /// <summary>The report nests three levels; anything much deeper is refused before it is walked.</summary>
    public const int MaxDepth = 16;

    private const string Ellipsis = "…";

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        MaxDepth = MaxDepth,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
    };

    /// <summary>
    /// Parses a report. Returns null with a fixed, plain-language <paramref name="problem"/> (which
    /// never quotes the input) when the bytes are not a readable <c>squad-health/v1</c> report.
    /// </summary>
    public static HealthReport? Parse(ReadOnlySpan<byte> json, out string? problem)
    {
        if (json.Length > MaxReportBytes)
        {
            problem = "The health report is larger than 1 MiB.";
            return null;
        }

        if (json.StartsWith("\uFEFF"u8))
        {
            json = json[3..];
        }

        try
        {
            using var document = JsonDocument.Parse(json.ToArray(), DocumentOptions);
            return Read(document.RootElement, out problem);
        }
        catch (JsonException)
        {
            problem = "The health report is not valid JSON.";
            return null;
        }
        catch (InvalidOperationException)
        {
            // GetString on a string that is not valid UTF-8.
            problem = "The health report is not valid UTF-8.";
            return null;
        }
    }

    /// <summary>
    /// The version printed by <c>squad --version</c>: the last word of the first line, kept only
    /// when it starts with a digit and passes the SEC-11 name rule. Null otherwise.
    /// </summary>
    public static string? ParseVersion(ReadOnlySpan<byte> stdout)
    {
        var text = Encoding.UTF8.GetString(stdout[..Math.Min(stdout.Length, 256)]);
        var line = text.Split('\n', 2)[0].Trim();
        var word = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        return ValidVersion(word);
    }

    /// <summary>Text in display form (SEC-10): shortened to <see cref="MaxTextLength"/>, then made visible.</summary>
    public static string Display(string text)
    {
        var truncated = text.Length > MaxTextLength;
        if (truncated)
        {
            var cut = MaxTextLength;
            if (char.IsHighSurrogate(text[cut - 1]))
            {
                cut--;
            }

            text = text[..cut];
        }

        var visible = ApprovalText.MakeVisible(text);
        return truncated ? visible + Ellipsis : visible;
    }

    private static HealthReport? Read(JsonElement root, out string? problem)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            problem = "The health report is not a JSON object.";
            return null;
        }

        if (!root.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.String || schema.GetString() != Schema)
        {
            problem = $"The health report does not use the {Schema} schema.";
            return null;
        }

        if (!root.TryGetProperty("checks", out var checksElement) || checksElement.ValueKind != JsonValueKind.Array)
        {
            problem = "The health report has no list of checks.";
            return null;
        }

        var checks = new List<HealthCheck>();
        foreach (var element in checksElement.EnumerateArray())
        {
            if (checks.Count == MaxChecks)
            {
                break;
            }

            if (element.ValueKind == JsonValueKind.Object)
            {
                checks.Add(ReadCheck(element));
            }
        }

        bool? overall = StringOf(root, "status") switch
        {
            "pass" => true,
            "fail" => false,
            _ => null,
        };

        var (metadata, cliVersion) = ReadMetadata(root);
        problem = null;
        return new HealthReport(overall, checks, metadata, cliVersion);
    }

    private static HealthCheck ReadCheck(JsonElement check)
    {
        var id = StringOf(check, "id") is { } raw && RuntimeNames.IsValid(raw) ? raw : HealthCheck.UnknownId;
        var status = StringOf(check, "status") switch
        {
            "pass" => HealthStatus.Pass,
            "info" => HealthStatus.Info,
            "warn" => HealthStatus.Warn,
            "fail" => HealthStatus.Fail,
            "skip" => HealthStatus.Skip,
            _ => HealthStatus.Unknown,
        };
        var message = StringOf(check, "message") is { } text ? Display(text) : null;

        var diagnostics = new List<string>();
        if (check.TryGetProperty("diagnostics", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in list.EnumerateArray())
            {
                if (diagnostics.Count == MaxDiagnostics)
                {
                    break;
                }

                if (item.ValueKind == JsonValueKind.String)
                {
                    diagnostics.Add(Display(item.GetString()!));
                }
            }
        }

        return new HealthCheck(id, status, message, diagnostics);
    }

    private static (HealthMetadata Metadata, string? CliVersion) ReadMetadata(JsonElement root)
    {
        if (!root.TryGetProperty("metadata", out var metadata) || metadata.ValueKind != JsonValueKind.Object)
        {
            return (new HealthMetadata(null, null, null), null);
        }

        var backend = StringOf(metadata, "stateBackend") is { } name && RuntimeNames.IsValid(name) ? name : null;
        return (
            new HealthMetadata(backend, PathHint(StringOf(metadata, "resolvedTeamRoot")), PathHint(StringOf(metadata, "resolvedSquadDir"))),
            ValidVersion(StringOf(metadata, "cliVersion")));
    }

    /// <summary>A resolved path kept as an untrusted hint: dropped when empty, too long or holding a control character.</summary>
    private static string? PathHint(string? path) =>
        string.IsNullOrEmpty(path) || path.Length > MaxPathLength || path.Any(char.IsControl) ? null : path;

    private static string? ValidVersion(string? version) =>
        version is { Length: > 0 } && char.IsAsciiDigit(version[0]) && RuntimeNames.IsValid(version) ? version : null;

    private static string? StringOf(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
