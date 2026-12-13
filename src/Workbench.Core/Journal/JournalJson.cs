using System.Globalization;
using System.Text.Json;

namespace Workbench.Core.Journal;

/// <summary>
/// Strict reading of one JSON object of a journal file: every property is known, appears once and
/// has the expected type. Enums are written and read by name, so a reordering of an enum never
/// changes the meaning of a file already on disk. Any problem is a <see cref="JournalFormatException"/>
/// that names the file, the line and the property, never a value.
/// </summary>
internal readonly ref struct JournalJson
{
    private readonly JsonElement _object;
    private readonly string _path;
    private readonly long _lineNumber;

    private JournalJson(JsonElement value, string path, long lineNumber)
    {
        _object = value;
        _path = path;
        _lineNumber = lineNumber;
    }

    /// <summary>
    /// Wraps <paramref name="value"/>, which must be an object whose property names are all in
    /// <paramref name="allowed"/>, each at most once.
    /// </summary>
    public static JournalJson Of(JsonElement value, string path, long lineNumber, IReadOnlySet<string> allowed)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            throw Corrupt(path, lineNumber, "The record is not a JSON object.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            if (!allowed.Contains(property.Name))
            {
                throw Corrupt(path, lineNumber, "The record has a property this format does not define.");
            }

            if (!seen.Add(property.Name))
            {
                throw Corrupt(path, lineNumber, "The record has a property more than once.");
            }
        }

        return new JournalJson(value, path, lineNumber);
    }

    public static JournalFormatException Corrupt(string path, long lineNumber, string message) =>
        new(path, lineNumber, JournalProblem.Corrupt, message);

    public string RequiredString(string name) =>
        OptionalString(name) ?? throw Corrupt(_path, _lineNumber, $"Property \"{name}\" is missing or null.");

    public string? OptionalString(string name)
    {
        if (!_object.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : throw Corrupt(_path, _lineNumber, $"Property \"{name}\" is not a string.");
    }

    public long RequiredInt64(string name)
    {
        if (_object.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
        {
            return number;
        }

        throw Corrupt(_path, _lineNumber, $"Property \"{name}\" is missing or not an integer.");
    }

    public int RequiredInt32(string name)
    {
        var number = RequiredInt64(name);
        return number is >= int.MinValue and <= int.MaxValue
            ? (int)number
            : throw Corrupt(_path, _lineNumber, $"Property \"{name}\" is out of range.");
    }

    public DateTimeOffset RequiredTime(string name)
    {
        var text = RequiredString(name);
        return DateTimeOffset.TryParseExact(text, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : throw Corrupt(_path, _lineNumber, $"Property \"{name}\" is not a round-trip time.");
    }

    public TEnum RequiredEnum<TEnum>(string name)
        where TEnum : struct, Enum =>
        OptionalEnum<TEnum>(name) ?? throw Corrupt(_path, _lineNumber, $"Property \"{name}\" is missing or null.");

    public TEnum? OptionalEnum<TEnum>(string name)
        where TEnum : struct, Enum
    {
        var text = OptionalString(name);
        if (text is null)
        {
            return null;
        }

        // Names only: Enum.TryParse would also take "1" or "Running, Stopped".
        foreach (var candidate in Enum.GetValues<TEnum>())
        {
            if (string.Equals(candidate.ToString(), text, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        throw Corrupt(_path, _lineNumber, $"Property \"{name}\" is not a {typeof(TEnum).Name}.");
    }

    public JsonElement RequiredArray(string name) =>
        _object.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value
            : throw Corrupt(_path, _lineNumber, $"Property \"{name}\" is missing or not an array.");

    public static void WriteTime(Utf8JsonWriter writer, string name, DateTimeOffset time) =>
        writer.WriteString(name, time.ToString("O", CultureInfo.InvariantCulture));

    public static void WriteOptional(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }

    public static void WriteOptional<TEnum>(Utf8JsonWriter writer, string name, TEnum? value)
        where TEnum : struct, Enum =>
        WriteOptional(writer, name, value?.ToString());
}
