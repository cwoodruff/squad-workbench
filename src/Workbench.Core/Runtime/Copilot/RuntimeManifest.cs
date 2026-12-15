using System.Collections.Frozen;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Workbench.Core.Runtime.Copilot;

/// <summary>
/// The expected contents of the Copilot runtime folder for one runtime identifier, parsed from a
/// committed <c>build/copilot-runtime/manifests/&lt;rid&gt;.txt</c> (ADR-0004 requirement 2).
/// Lines are <c>&lt;algorithm&gt; &lt;hex&gt; &lt;path&gt;</c>; <c>#</c> lines and empty lines are skipped.
/// </summary>
/// <remarks>
/// The manifests are compiled into this assembly as embedded resources. A manifest is never read
/// from the file system at run time, so a manifest file placed next to the runtime has no effect.
/// </remarks>
internal sealed class RuntimeManifest
{
    public const string Sha256 = "sha256";
    public const string Sha256SortedLines = "sha256-sorted-lines";

    private const string ResourcePrefix = "Workbench.CopilotRuntime.Manifests.";

    private RuntimeManifest(string rid, FrozenDictionary<string, ManifestEntry> entries)
    {
        Rid = rid;
        Entries = entries;
    }

    public string Rid { get; }

    /// <summary>Entries by manifest path (<c>/</c> separated, compared ordinally).</summary>
    public FrozenDictionary<string, ManifestEntry> Entries { get; }

    /// <summary>
    /// The manifest compiled into this assembly for <paramref name="rid"/>, or null when the
    /// assembly has none for it.
    /// </summary>
    /// <exception cref="RuntimeManifestException">The embedded text is malformed.</exception>
    public static RuntimeManifest? FindEmbedded(string rid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rid);

        var assembly = typeof(RuntimeManifest).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourcePrefix + rid + ".txt");
        if (stream is null)
        {
            return null;
        }

        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
        return Parse(rid, reader.ReadToEnd());
    }

    /// <summary>The embedded manifest bytes for <paramref name="rid"/> exactly as built in, or null (the build test compares them with the committed file).</summary>
    public static byte[]? EmbeddedBytes(string rid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rid);

        using var stream = typeof(RuntimeManifest).Assembly.GetManifestResourceStream(ResourcePrefix + rid + ".txt");
        if (stream is null)
        {
            return null;
        }

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>The runtime identifiers this assembly embeds a manifest for.</summary>
    public static IReadOnlyList<string> EmbeddedRids() =>
        [.. typeof(RuntimeManifest).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal) && name.EndsWith(".txt", StringComparison.Ordinal))
            .Select(name => name[ResourcePrefix.Length..^".txt".Length])
            .Order(StringComparer.Ordinal)];

    /// <summary>Parses manifest text. Any algorithm but the two known ones, or any malformed line, is an error that names the line.</summary>
    /// <exception cref="RuntimeManifestException">A line is malformed or names an unknown algorithm.</exception>
    public static RuntimeManifest Parse(string rid, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rid);
        ArgumentNullException.ThrowIfNull(text);

        var entries = new Dictionary<string, ManifestEntry>(StringComparer.Ordinal);
        var lineNumber = 0;
        foreach (var rawLine in text.Split('\n'))
        {
            lineNumber++;
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var first = line.IndexOf(' ', StringComparison.Ordinal);
            var second = first < 0 ? -1 : line.IndexOf(' ', first + 1);
            if (first <= 0 || second < 0 || second == line.Length - 1)
            {
                throw Malformed(rid, lineNumber, "expected '<algorithm> <hex> <path>'");
            }

            var algorithm = line[..first];
            var hex = line[(first + 1)..second];
            var path = line[(second + 1)..];

            if (algorithm is not (Sha256 or Sha256SortedLines))
            {
                throw Malformed(rid, lineNumber, "unknown algorithm '" + Printable(algorithm) + "'");
            }

            if (!IsLowerHex64(hex))
            {
                throw Malformed(rid, lineNumber, "the hash is not 64 lower-case hexadecimal digits");
            }

            if (!IsValidManifestPath(path))
            {
                throw Malformed(rid, lineNumber, "the path is not a relative '/' separated path");
            }

            if (!entries.TryAdd(path, new ManifestEntry(path, algorithm, hex)))
            {
                throw Malformed(rid, lineNumber, "the path is listed twice");
            }
        }

        return new RuntimeManifest(rid, entries.ToFrozenDictionary(StringComparer.Ordinal));
    }

    /// <summary>The manifest directory paths: every proper prefix of every entry path.</summary>
    public IReadOnlySet<string> Directories()
    {
        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in Entries.Keys)
        {
            var slash = path.IndexOf('/', StringComparison.Ordinal);
            while (slash >= 0)
            {
                directories.Add(path[..slash]);
                slash = path.IndexOf('/', slash + 1);
            }
        }

        return directories;
    }

    /// <summary>
    /// The hash of the file's content under the entry's algorithm. For
    /// <see cref="Sha256SortedLines"/> this is the canonical form of ADR-0004 requirement 2.
    /// </summary>
    /// <exception cref="InvalidDataException">A sorted-lines file is not valid UTF-8.</exception>
    public static string Hash(string algorithm, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);

        var bytes = algorithm switch
        {
            Sha256 => content,
            Sha256SortedLines => Canonicalize(content),
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Unknown manifest algorithm."),
        };
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>
    /// Decode as UTF-8 (a byte-order mark is kept), split at LF, drop one trailing CR per line,
    /// replace <c>\</c> with <c>/</c>, drop empty lines and duplicates, sort by the UTF-8 bytes,
    /// join with LF, with no trailing LF (an empty set gives an empty string).
    /// </summary>
    internal static byte[] Canonicalize(byte[] content)
    {
        var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        string text;
        try
        {
            text = strict.GetString(content);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException("The file is not valid UTF-8.", exception);
        }

        var lines = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.EndsWith('\r') ? raw[..^1] : raw;
            line = line.Replace('\\', '/');
            if (line.Length > 0)
            {
                lines.Add(line);
            }
        }

        var sorted = lines.Select(line => (Text: line, Bytes: Encoding.UTF8.GetBytes(line))).ToList();
        sorted.Sort((a, b) => a.Bytes.AsSpan().SequenceCompareTo(b.Bytes));
        if (sorted.Count == 0)
        {
            return [];
        }

        // No trailing LF: the committed manifests (WB-024b, #138) hash the lines joined with LF only.
        return Encoding.UTF8.GetBytes(string.Join('\n', sorted.Select(entry => entry.Text)));
    }

    private static bool IsLowerHex64(string value) =>
        value.Length == 64 && value.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    private static bool IsValidManifestPath(string path)
    {
        if (path.Length == 0 || path[0] == '/' || path[^1] == '/' || path.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        return path.Split('/').All(segment => segment.Length > 0 && segment is not ("." or ".."));
    }

    private static RuntimeManifestException Malformed(string rid, int lineNumber, string reason) =>
        new(string.Create(CultureInfo.InvariantCulture, $"The embedded Copilot runtime manifest for {rid} is malformed at line {lineNumber}: {reason}."));

    private static string Printable(string value)
    {
        var shown = value.Length > 40 ? value[..40] : value;
        return new string([.. shown.Select(c => char.IsControl(c) ? '?' : c)]);
    }
}

/// <summary>One line of a <see cref="RuntimeManifest"/>.</summary>
internal sealed record ManifestEntry(string Path, string Algorithm, string Hex);

/// <summary>An embedded manifest is malformed. The start is refused, naming the line.</summary>
internal sealed class RuntimeManifestException : Exception
{
    public RuntimeManifestException(string message)
        : base(message)
    {
    }

    public RuntimeManifestException()
    {
    }

    public RuntimeManifestException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
