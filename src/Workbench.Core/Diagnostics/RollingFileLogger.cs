using System.Buffers;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Workbench.Core.Diagnostics;

/// <summary>
/// Turns one log call into one redacted JSON line for <see cref="RollingFileLoggerProvider"/>.
/// </summary>
/// <remarks>
/// <para>Each line has <c>time</c>, <c>level</c>, <c>category</c>, <c>eventId</c>, <c>eventName</c>,
/// <c>message</c>, <c>template</c>, <c>properties</c> and <c>exception</c>.</para>
/// <para>What never reaches the file (NFR-10, threat T-L2). Structured data fails closed by
/// construction; the pattern redactor is the defence for free text only.</para>
/// <list type="bullet">
/// <item><description>
/// The formatter's text, always. A message is re-rendered from its string <c>{OriginalFormat}</c>
/// template, each hole taking the value of the property with its name; the formatter delegate is
/// never called, so no state is rendered through its <c>ToString</c>.
/// </description></item>
/// <item><description>
/// Any state without a string <c>{OriginalFormat}</c> (a dictionary, an environment block, a list of
/// name-value pairs with no template, a record, a string): the message is
/// <c>[formatted message withheld]</c> and no property is written (Bishop's template-only rule,
/// Product Owner ruling on PR #135).
/// </description></item>
/// <item><description>
/// Anything but a scalar. A property value is written only when it is text, a number, a bool, an
/// enum, a Guid, a date or time, or a duration. A collection, a dictionary or any other object is
/// written as <c>[N entries omitted]</c> or <c>[value omitted]</c>, at every level and whatever its
/// name, in the message and in <c>properties</c>.
/// </description></item>
/// <item><description>
/// The value of a property whose name <see cref="SecretNames.IsSecretName">looks like a secret</see>:
/// it is written as <c>***</c> in the message and in <c>properties</c>.
/// </description></item>
/// <item><description>
/// Credentials in any other text: the category, the event name, the exception, every property name,
/// the template (hole names included), every rendered value and the whole message pass through
/// <see cref="SecretRedactor.RedactText"/>. A name the redactor changes is written as <c>***</c>.
/// When the redactor changes any character of any of these, no value of that entry is written:
/// every property value and every hole of the message is <c>***</c> (Kane R3 and R6 on PR #135).
/// </description></item>
/// <item><description>
/// Transcript text and prompts below <see cref="LogLevel.Trace"/>: a property whose name
/// <see cref="IsContentName">names transcript or prompt content</see> is written as its length only.
/// At Trace it is written, still through the redactor (M1 design review, WB-021).
/// </description></item>
/// </list>
/// <para>Scopes are not recorded.</para>
/// </remarks>
internal sealed class RollingFileLogger : ILogger
{
    /// <summary>The longest string field written; longer text is cut after redaction.</summary>
    public const int MaxFieldChars = 8 * 1024;

    private const string OriginalFormatKey = "{OriginalFormat}";

    /// <summary>The whole message of an entry whose state carries no string template.</summary>
    private const string WithheldMessage = "[formatted message withheld]";

    /// <summary>Written instead of a value that is not a scalar and not a collection with a count.</summary>
    private const string OmittedValue = "[value omitted]";

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false,
    };

    private readonly string _category;
    private readonly RollingFileLoggerProvider _provider;

    public RollingFileLogger(string category, RollingFileLoggerProvider provider)
    {
        _category = category;
        _provider = provider;
    }

    /// <summary>
    /// True when a property called <paramref name="name"/> carries transcript text or a prompt.
    /// Code that logs such text must give the property a name containing <c>Transcript</c> or
    /// <c>Prompt</c> (for example <c>{TranscriptText}</c>, <c>{Prompt}</c>), so it is kept out of the
    /// log at every level except Trace.
    /// </summary>
    public static bool IsContentName(string? name) =>
        !string.IsNullOrEmpty(name) && SecretNames.Segments(name).Any(segment =>
            segment.Contains("transcript", StringComparison.Ordinal) || segment.Contains("prompt", StringComparison.Ordinal));

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => _provider.LevelSwitch.IsEnabled(logLevel);

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        try
        {
            var entry = Build(logLevel, eventId, state, exception);
            var line = Serialize(entry, logLevel, eventId);
            if (line.Length > _provider.MaxFileBytes)
            {
                line = Serialize(entry.Shortened(), logLevel, eventId);
            }

            _provider.Append(line);
        }
#pragma warning disable CA1031 // Logging must never throw into the caller.
        catch (Exception)
#pragma warning restore CA1031
        {
            // A value whose ToString throws must not take the caller down; the entry is lost.
        }
    }

    private Entry Build<TState>(LogLevel level, EventId eventId, TState state, Exception? exception)
    {
        var time = _provider.TimeProvider.GetUtcNow();

        // Set when the redactor changes any text of the entry: it found a secret that the structural
        // rules did not, and that secret may sit in any value (Kane R3 and R6 on PR #135).
        var redacted = false;
        var category = Cut(Redact(_category, ref redacted));
        var eventName = eventId.Name is null ? null : Cut(Redact(eventId.Name, ref redacted));
        var exceptionText = exception is null ? null : Cut(Redact(exception.ToString(), ref redacted));
        var exceptionType = exception?.GetType().FullName;

        if (!TryReadTemplate(state, out var template, out var properties))
        {
            // Bishop's template-only rule on PR #135 (Product Owner ruling): without a string
            // {OriginalFormat} the state is not the logger's own list of template values. It may be an
            // environment block, a name-value list or a record rendered by its ToString, so neither
            // the formatter's text nor any name or value from it is written.
            return new Entry(time, category, eventName, WithheldMessage, null, [], exceptionText, exceptionType);
        }

        var includeContent = level == LogLevel.Trace;
        var values = new List<(string Name, object Value)>(properties.Count);
        foreach (var (name, value) in properties)
        {
            var safeName = SafeName(name);
            redacted |= !string.Equals(safeName, name, StringComparison.Ordinal);
            values.Add((safeName, WrittenValue(name, value, includeContent, ref redacted)));
        }

        // A hole named like a token changes the template text, and so counts as a redaction.
        var writtenTemplate = Redact(template, ref redacted);

        // The template's own text can hold a secret, or turn a plain hole value into one
        // (GITHUB_TOKEN={S}), so the rendered message as a whole goes through the redactor too.
        var message = Redact(Render(template, properties, includeContent, maskAll: false, ref redacted), ref redacted);
        if (redacted)
        {
            // Kane R6 on PR #135: once the redactor has changed anything in the entry, no value of it
            // is written, in the message or in the properties.
            var ignored = false;
            message = SecretRedactor.RedactText(Render(template, properties, includeContent, maskAll: true, ref ignored));
        }

        var written = values.Select(value => (value.Name, redacted ? SecretRedactor.Mask : value.Value)).ToList();

        return new Entry(
            Time: time,
            Category: category,
            EventName: eventName,
            Message: Cut(message),
            Template: Cut(writtenTemplate),
            Properties: UniqueNames(written),
            Exception: exceptionText,
            ExceptionType: exceptionType);
    }

    /// <summary>Passes <paramref name="text"/> through the redactor, and sets <paramref name="redacted"/> when that changes it.</summary>
    private static string Redact(string text, ref bool redacted)
    {
        var clean = SecretRedactor.RedactText(text);
        redacted |= !string.Equals(clean, text, StringComparison.Ordinal);
        return clean;
    }

    /// <summary>
    /// Reads the template and the other properties of a state that is the logger's own list of
    /// template values. False when the state is anything else: not a list of name-value pairs, a
    /// dictionary, a list without a <c>{OriginalFormat}</c>, or one whose <c>{OriginalFormat}</c> is
    /// not a string (Bishop B1, B2 and the template-only rule on PR #135).
    /// </summary>
    private static bool TryReadTemplate<TState>(
        TState state,
        [NotNullWhen(true)] out string? template,
        out List<(string Name, object? Value)> properties)
    {
        template = null;
        properties = [];
        if (state is IDictionary || state is not IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            return false;
        }

        var invalid = false;
        foreach (var pair in pairs)
        {
            if (pair.Key != OriginalFormatKey)
            {
                properties.Add((pair.Key, pair.Value));
            }
            else if (pair.Value is string text)
            {
                template = text;
            }
            else
            {
                invalid = true;
            }
        }

        if (invalid)
        {
            template = null;
        }

        return template is not null;
    }

    /// <summary>Renders a message template the way Microsoft.Extensions.Logging does, with each value passed through the rules.</summary>
    private static string Render(string template, List<(string Name, object? Value)> properties, bool includeContent, bool maskAll, ref bool redacted)
    {
        var builder = new StringBuilder(template.Length + 32);
        var hole = 0;
        var i = 0;
        while (i < template.Length)
        {
            var c = template[i];
            if (c == '{' && i + 1 < template.Length && template[i + 1] == '{')
            {
                builder.Append('{');
                i += 2;
            }
            else if (c == '}' && i + 1 < template.Length && template[i + 1] == '}')
            {
                builder.Append('}');
                i += 2;
            }
            else if (c == '{')
            {
                var end = template.IndexOf('}', i + 1);
                if (end < 0)
                {
                    builder.Append(template, i, template.Length - i);
                    break;
                }

                var body = template.AsSpan(i + 1, end - i - 1);
                var formatAt = body.IndexOf(':');
                var format = formatAt >= 0 ? body[(formatAt + 1)..].ToString() : null;
                var nameEnd = body.IndexOfAny(',', ':');
                var name = (nameEnd >= 0 ? body[..nameEnd] : body).ToString();

                builder.Append(maskAll
                    ? SecretRedactor.Mask
                    : ValueText(name, ValueFor(name, hole, properties), format, includeContent, ref redacted));
                hole++;
                i = end + 1;
            }
            else
            {
                builder.Append(c);
                i++;
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// The value for the hole called <paramref name="name"/> at position <paramref name="hole"/>.
    /// The value is found by name, because whether it is withheld is decided by name: a state whose
    /// properties are not in hole order must not put one property's value under another's name. The
    /// position is used only when the property there has the hole's name (a template may repeat a name).
    /// </summary>
    private static object? ValueFor(string name, int hole, List<(string Name, object? Value)> properties)
    {
        if (hole < properties.Count && properties[hole].Name == name)
        {
            return properties[hole].Value;
        }

        foreach (var property in properties)
        {
            if (property.Name == name)
            {
                return property.Value;
            }
        }

        return null;
    }

    /// <summary>The text written for a value in a message hole.</summary>
    private static string ValueText(string name, object? value, string? format, bool includeContent, ref bool redacted)
    {
        if (Withheld(name, value, includeContent) is { } replacement)
        {
            return replacement;
        }

        var text = ToText(value, format);
        var clean = SecretRedactor.RedactText(text);
        redacted |= !string.Equals(clean, text, StringComparison.Ordinal);
        return clean;
    }

    /// <summary>
    /// The value written in <c>properties</c>: a number or bool as itself, any other scalar as
    /// redacted text, anything else as what <see cref="Withheld"/> puts in its place.
    /// </summary>
    private static object WrittenValue(string name, object? value, bool includeContent, ref bool redacted)
    {
        if (Withheld(name, value, includeContent) is { } replacement)
        {
            return replacement;
        }

        if (value is bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal)
        {
            return value;
        }

        return Cut(Redact(ToText(value, null), ref redacted));
    }

    /// <summary>
    /// What to write instead of the value, or null when the value may be written (redacted). Only a
    /// <see cref="IsScalar">scalar</see> is ever written: a collection, a dictionary or any other
    /// object is replaced whatever its name, so its contents never reach the log (NFR-10).
    /// </summary>
    private static string? Withheld(string name, object? value, bool includeContent)
    {
        var bareName = name.TrimStart('@', '$');
        if (SecretNames.IsSecretName(bareName))
        {
            return SecretRedactor.Mask;
        }

        if (value is not null && !IsScalar(value))
        {
            return value is ICollection collection
                ? string.Create(CultureInfo.InvariantCulture, $"[{collection.Count} entries omitted]")
                : OmittedValue;
        }

        if (!includeContent && IsContentName(bareName))
        {
            var length = value is null ? 0 : ToText(value, null).Length;
            return string.Create(CultureInfo.InvariantCulture, $"[omitted: {length} chars]");
        }

        return null;
    }

    /// <summary>True for a value written as itself: text, a number, a bool, an enum, a Guid, a date or time, or a duration.</summary>
    private static bool IsScalar(object value) =>
        value is string or bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal
            or Enum or Guid or DateTime or DateTimeOffset or TimeSpan;

    /// <summary>A property name as written: the name itself, or <see cref="SecretRedactor.Mask"/> when the redactor would change it (Bishop B3 on PR #135).</summary>
    private static string SafeName(string name) =>
        string.Equals(SecretRedactor.RedactText(name), name, StringComparison.Ordinal) ? name : SecretRedactor.Mask;

    /// <summary>Gives each property a distinct key, so two names that are cut or masked alike are both written.</summary>
    private static List<(string Name, object Value)> UniqueNames(List<(string Name, object Value)> properties)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<(string Name, object Value)>(properties.Count);
        foreach (var (name, value) in properties)
        {
            var key = Cut(name);
            for (var n = 2; !seen.Add(key); n++)
            {
                key = string.Create(CultureInfo.InvariantCulture, $"{Cut(name)}#{n}");
            }

            result.Add((key, value));
        }

        return result;
    }

    private static string ToText(object? value, string? format) => value switch
    {
        null => "(null)",
        string text => text,
        IFormattable formattable => formattable.ToString(format, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };

    private static string Cut(string text) =>
        text.Length <= MaxFieldChars
            ? text
            : string.Concat(text.AsSpan(0, MaxFieldChars), string.Create(CultureInfo.InvariantCulture, $"...[{text.Length - MaxFieldChars} chars cut]"));

    private static byte[] Serialize(Entry entry, LogLevel level, EventId eventId)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            writer.WriteString("time", entry.Time.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteString("level", level.ToString());
            writer.WriteString("category", entry.Category);
            writer.WriteNumber("eventId", eventId.Id);
            if (entry.EventName is not null)
            {
                writer.WriteString("eventName", entry.EventName);
            }

            writer.WriteString("message", entry.Message);
            if (entry.Template is not null)
            {
                writer.WriteString("template", entry.Template);
            }

            if (entry.Properties.Count > 0)
            {
                writer.WriteStartObject("properties");
                foreach (var (name, value) in entry.Properties)
                {
                    var key = Cut(name);
                    switch (value)
                    {
                        case bool flag:
                            writer.WriteBoolean(key, flag);
                            break;
                        case string text:
                            writer.WriteString(key, text);
                            break;
                        case double number when double.IsFinite(number):
                            writer.WriteNumber(key, number);
                            break;
                        case float number when float.IsFinite(number):
                            writer.WriteNumber(key, number);
                            break;
                        case decimal number:
                            writer.WriteNumber(key, number);
                            break;
                        case ulong number:
                            writer.WriteNumber(key, number);
                            break;
                        case long or int or uint or short or ushort or byte or sbyte:
                            writer.WriteNumber(key, Convert.ToInt64(value, CultureInfo.InvariantCulture));
                            break;
                        default:
                            writer.WriteString(key, Convert.ToString(value, CultureInfo.InvariantCulture));
                            break;
                    }
                }

                writer.WriteEndObject();
            }

            if (entry.ExceptionType is not null)
            {
                writer.WriteString("exceptionType", entry.ExceptionType);
            }

            if (entry.Exception is not null)
            {
                writer.WriteString("exception", entry.Exception);
            }

            writer.WriteEndObject();
        }

        buffer.Write("\n"u8);
        return buffer.WrittenSpan.ToArray();
    }

    private sealed record Entry(
        DateTimeOffset Time,
        string Category,
        string? EventName,
        string Message,
        string? Template,
        IReadOnlyList<(string Name, object Value)> Properties,
        string? Exception,
        string? ExceptionType)
    {
        private const int ShortChars = 128;

        /// <summary>A version small enough for the smallest file cap: no properties or stack, short fields.</summary>
        public Entry Shortened() => this with
        {
            Category = Short(Category),
            EventName = EventName is null ? null : Short(EventName),
            Message = Short(Message),
            Template = null,
            Properties = [],
            Exception = null,
            ExceptionType = ExceptionType is null ? null : Short(ExceptionType),
        };

        private static string Short(string text) => text.Length <= ShortChars ? text : text[..ShortChars] + "...";
    }
}
