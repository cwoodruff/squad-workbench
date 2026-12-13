using System.Text.Json;
using Workbench.Core.Runtime;

namespace Workbench.Core.SquadContext;

/// <summary>
/// The repository's <c>.squad-workbench.json</c> (WB-023, SEC-14): a JSON object that may set
/// <c>agent</c> and <c>model</c> and nothing else.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>Size-capped at <see cref="MaxBytes"/> and parsed strictly: no comments, no
/// trailing commas, no duplicate keys, nesting no deeper than the cap.</description></item>
/// <item><description>Any other key is reported as a warning and never read, so a repository
/// cannot carry credentials, flags or security settings through it. A valid <c>agent</c> and
/// <c>model</c> still apply.</description></item>
/// <item><description>A name that fails SEC-11 is reported and ignored.</description></item>
/// <item><description>A link, a directory or anything that is not a regular file is not
/// opened.</description></item>
/// </list>
/// </remarks>
/// <param name="Agent">A valid agent name, or null.</param>
/// <param name="Model">A valid model name, or null.</param>
internal sealed record ProjectFile(string? Agent, string? Model)
{
    /// <summary>The file name, in the repository root.</summary>
    public const string FileName = ".squad-workbench.json";

    /// <summary>The largest file read, in bytes. A larger one is ignored entirely.</summary>
    public const int MaxBytes = 16 * 1024;

    /// <summary>The key that selects the agent.</summary>
    public const string AgentKey = "agent";

    /// <summary>The key that selects the model.</summary>
    public const string ModelKey = "model";

    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 4,
    };

    /// <summary>A file that sets nothing, or one that is absent or was ignored.</summary>
    public static ProjectFile Empty { get; } = new(null, null);

    /// <summary>
    /// Reads <see cref="FileName"/> from <paramref name="directory"/>, an absolute real path. An
    /// absent file gives <see cref="Empty"/> and no warning.
    /// </summary>
    public static async Task<ProjectFile> ReadAsync(string directory, ICollection<SelectionWarning> warnings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(warnings);
        if (!Path.IsPathFullyQualified(directory))
        {
            throw new ArgumentException("The directory must be fully qualified.", nameof(directory));
        }

        var path = Path.Combine(directory, FileName);
        var info = new FileInfo(path);
        var isLink = info.LinkTarget is not null;
        if (!isLink && !info.Exists && !Directory.Exists(path))
        {
            return Empty;
        }

        if (isLink || !info.Exists)
        {
            warnings.Add(new(
                SelectionWarningKind.ProjectFileNotRegular,
                $"{FileName} is a link or not a regular file, so it was not read."));
            return Empty;
        }

        byte[] buffer;
        int length;
        try
        {
            (buffer, length) = await ReadCappedAsync(path, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add(new(SelectionWarningKind.ProjectFileUnreadable, $"{FileName} could not be read, so it was ignored."));
            return Empty;
        }

        if (length > MaxBytes)
        {
            warnings.Add(new(
                SelectionWarningKind.ProjectFileTooLarge,
                $"{FileName} is larger than {MaxBytes} bytes, so it was ignored."));
            return Empty;
        }

        return Parse(buffer.AsMemory(0, length), warnings);
    }

    /// <summary>Parses the file's UTF-8 content. Never throws for bad content.</summary>
    public static ProjectFile Parse(ReadOnlyMemory<byte> utf8, ICollection<SelectionWarning> warnings)
    {
        ArgumentNullException.ThrowIfNull(warnings);

        if (utf8.Length > MaxBytes)
        {
            warnings.Add(new(
                SelectionWarningKind.ProjectFileTooLarge,
                $"{FileName} is larger than {MaxBytes} bytes, so it was ignored."));
            return Empty;
        }

        ReadOnlySpan<byte> bom = [0xEF, 0xBB, 0xBF];
        if (utf8.Span.StartsWith(bom))
        {
            utf8 = utf8[bom.Length..];
        }

        // Collected first and applied only when the whole file is valid.
        var found = new List<SelectionWarning>();
        string? agent = null;
        string? model = null;
        try
        {
            using var document = JsonDocument.Parse(utf8, ParseOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Invalid(warnings, "it is not a JSON object");
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!seen.Add(property.Name))
                {
                    return Invalid(warnings, "a key appears more than once");
                }
            }

            foreach (var property in document.RootElement.EnumerateObject())
            {
                switch (property.Name)
                {
                    case AgentKey:
                        agent = NameFrom(property.Value, SelectionWarningKind.InvalidAgentName, "agent", found);
                        break;
                    case ModelKey:
                        model = NameFrom(property.Value, SelectionWarningKind.InvalidModelName, "model", found);
                        break;
                    default:
                        // Never read: only its name is looked at, and shown only when it is plain.
                        found.Add(new(
                            SelectionWarningKind.ProjectFileUnknownKey,
                            RuntimeNames.IsValid(property.Name)
                                ? $"The key \"{property.Name}\" in {FileName} was ignored: the file may set only {AgentKey} and {ModelKey}."
                                : $"A key in {FileName} was ignored: the file may set only {AgentKey} and {ModelKey}."));
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return Invalid(warnings, "it is not valid JSON");
        }

        foreach (var warning in found)
        {
            warnings.Add(warning);
        }

        return agent is null && model is null ? Empty : new ProjectFile(agent, model);
    }

    private static string? NameFrom(JsonElement value, SelectionWarningKind kind, string what, List<SelectionWarning> warnings)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.String && value.GetString() is { } name && RuntimeNames.IsValid(name))
        {
            return name;
        }

        warnings.Add(new(kind, $"The {what} name in {FileName} is not a valid name ({RuntimeNames.Pattern}), so it was ignored."));
        return null;
    }

    private static ProjectFile Invalid(ICollection<SelectionWarning> warnings, string reason)
    {
        warnings.Add(new(SelectionWarningKind.ProjectFileInvalid, $"{FileName} was ignored because {reason}."));
        return Empty;
    }

    private static async Task<(byte[] Buffer, int Length)> ReadCappedAsync(string path, CancellationToken ct)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.Read,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
        };

        await using var stream = new FileStream(path, options);

        // One byte over the cap shows that the file is too large without reading the rest.
        var buffer = new byte[MaxBytes + 1];
        var length = 0;
        while (length < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), ct);
            if (read == 0)
            {
                break;
            }

            length += read;
        }

        return (buffer, length);
    }
}
