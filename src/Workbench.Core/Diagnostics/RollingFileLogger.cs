using System.Buffers;
using System.Collections;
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
/// <para>What never reaches the file (NFR-10, threat T-L2):</para>
/// <list type="bullet">
/// <item><description>
/// The value of a property whose name <see cref="SecretNames.IsSecretName">looks like a secret</see>.
/// The message is re-rendered from its template with that value masked, so the formatter's own
/// text, which holds the raw value, is never written.
/// </description></item>
/// <item><description>
/// Credentials in any other text: every rendered value, the message and the exception pass through
/// <see cref="SecretRedactor.RedactText"/>.
/// </description></item>
/// <item><description>
/// Environment blocks and other name-value collections: only their entry count is written, never a
/// name or value.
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
            var entry = Build(logLevel, eventId, state, exception, formatter);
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

    private Entry Build<TState>(LogLevel level, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var includeContent = level == LogLevel.Trace;
        var properties = new List<(string Name, object? Value)>();
        string? template = null;

        if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            foreach (var pair in pairs)
            {
                if (pair.Key == OriginalFormatKey)
                {
                    template = pair.Value as string;
                }
                else
                {
                    properties.Add((pair.Key, pair.Value));
                }
            }
        }

        string message;
        if (template is not null)
        {
            message = Render(template, properties, includeContent);
        }
        else
        {
            // No template to re-render from: start from the formatter's text and take out every
            // value the rules above withhold, then redact what is left.
            var text = formatter is null ? string.Empty : formatter(state, exception) ?? string.Empty;
            foreach (var (name, value) in properties)
            {
                var raw = ToText(value, null);
                if (raw.Length > 0 && Withheld(name, value, includeContent) is { } replacement)
                {
                    text = text.Replace(raw, replacement, StringComparison.Ordinal);
                }
            }

            message = SecretRedactor.RedactText(text);
        }

        var rendered = properties.Select(property => (property.Name, RenderProperty(property.Name, property.Value, includeContent))).ToList();

        return new Entry(
            Time: _provider.TimeProvider.GetUtcNow(),
            Category: Cut(SecretRedactor.RedactText(_category)),
            EventName: eventId.Name is null ? null : Cut(SecretRedactor.RedactText(eventId.Name)),
            Message: Cut(message),
            Template: template is null ? null : Cut(SecretRedactor.RedactText(template)),
            Properties: rendered,
            Exception: exception is null ? null : Cut(SecretRedactor.RedactText(exception.ToString())),
            ExceptionType: exception?.GetType().FullName);
    }

    /// <summary>Renders a message template the way Microsoft.Extensions.Logging does, with each value passed through the rules.</summary>
    private static string Render(string template, List<(string Name, object? Value)> properties, bool includeContent)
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

                var value = hole < properties.Count ? properties[hole].Value : null;
                builder.Append(RenderValue(name, value, format, includeContent));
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

    private static string RenderValue(string name, object? value, string? format, bool includeContent) =>
        Withheld(name, value, includeContent) ?? Redacted(value, format);

    private static object RenderProperty(string name, object? value, bool includeContent)
    {
        if (Withheld(name, value, includeContent) is { } replacement)
        {
            return replacement;
        }

        return value switch
        {
            null => "(null)",
            bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal => value,
            _ => Cut(Redacted(value, null)),
        };
    }

    /// <summary>
    /// The value as redacted text. A sequence is redacted item by item as an argument list, so the
    /// value after a secret option such as <c>--token</c> is masked even though it is a separate item.
    /// </summary>
    private static string Redacted(object? value, string? format)
    {
        if (value is IEnumerable sequence and not string)
        {
            var items = sequence.Cast<object?>().Select(item => ToText(item, format)).ToList();
            return string.Join(", ", SecretRedactor.RedactArguments(items));
        }

        return SecretRedactor.RedactText(ToText(value, format));
    }

    /// <summary>What to write instead of the value, or null when the value may be written (redacted).</summary>
    private static string? Withheld(string name, object? value, bool includeContent)
    {
        var bareName = name.TrimStart('@', '$');
        if (SecretNames.IsSecretName(bareName))
        {
            return SecretRedactor.Mask;
        }

        if (IsNameValueCollection(value))
        {
            return value is ICollection collection
                ? string.Create(CultureInfo.InvariantCulture, $"[{collection.Count} entries omitted]")
                : "[entries omitted]";
        }

        if (!includeContent && IsContentName(bareName))
        {
            var length = value is null ? 0 : ToText(value, null).Length;
            return string.Create(CultureInfo.InvariantCulture, $"[omitted: {length} chars]");
        }

        return null;
    }

    /// <summary>True for an environment block or any other name-value collection.</summary>
    private static bool IsNameValueCollection(object? value)
    {
        if (value is null or string)
        {
            return false;
        }

        if (value is IDictionary)
        {
            return true;
        }

        foreach (var type in value.GetType().GetInterfaces())
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            {
                var element = type.GetGenericArguments()[0];
                if (element == typeof(DictionaryEntry)
                    || (element.IsGenericType && element.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string ToText(object? value, string? format) => value switch
    {
        null => "(null)",
        string text => text,
        IFormattable formattable => formattable.ToString(format, CultureInfo.InvariantCulture),
        IEnumerable sequence => string.Join(", ", sequence.Cast<object?>().Select(item => ToText(item, format))),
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
