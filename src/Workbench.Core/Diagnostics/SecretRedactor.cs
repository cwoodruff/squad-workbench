using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Workbench.Core.Diagnostics;

/// <summary>
/// Masks secrets before anything reaches the log (NFR-10, threat T-L2). Two rules apply:
/// <list type="number">
/// <item><description>
/// By name: the value of a variable, argument or property whose name
/// <see cref="SecretNames.IsSecretName">looks like a secret</see> is replaced by <see cref="Mask"/>.
/// In free text this covers <c>NAME=value</c>, <c>name: value</c>, <c>"name": "value"</c>,
/// <c>--name value</c>, <c>--name=value</c>, <c>?name=value</c> in a URL, and
/// <c>'name': 'value'</c>, escaped JSON <c>\"name\":\"value\"</c>, and the whole credential after
/// <c>Authorization:</c> or <c>Proxy-Authorization:</c> whatever its scheme.
/// </description></item>
/// <item><description>
/// By shape: values that look like a credential whatever they are called: GitHub tokens
/// (<c>ghp_</c>, <c>gho_</c>, <c>ghu_</c>, <c>ghs_</c>, <c>ghr_</c>, <c>github_pat_</c>), <c>sk-</c>
/// API keys, Slack tokens, AWS access key ids, JSON web tokens, <c>Bearer</c> credentials, and
/// the password in <c>scheme://user:password@host</c>.
/// </description></item>
/// </list>
/// After a secret name or an authorization name, a JSON array or object value
/// (<c>"password": ["x"]</c>, <c>"Authorization": ["Basic x"]</c>, <c>"apiKey": {"value": "x"}</c>)
/// is masked whole, up to its matching bracket, or to the end of the text when it is not closed.
/// </summary>
/// <remarks>
/// <para>This is a heuristic for free text. Structured log data does not rely on it: see
/// <see cref="RollingFileLogger"/>. The Product Owner accepted these limits on PR #135; text in these
/// forms is not masked:</para>
/// <list type="bullet">
/// <item><description>XML elements and attributes, such as <c>&lt;password&gt;x&lt;/password&gt;</c>.</description></item>
/// <item><description>URL-encoded separators, such as <c>token%3Dx</c>.</description></item>
/// <item><description>Unquoted values with spaces: in <c>password=a b</c> only the first word is masked.</description></item>
/// <item><description><c>authorization Basic x</c>, with no <c>:</c> or <c>=</c> after the name.</description></item>
/// <item><description>JSON escaped twice or more (JSON in a JSON string in a JSON string).</description></item>
/// <item><description>Indexer and placeholder forms, such as <c>ENV["GITHUB_TOKEN"]="x"</c> or <c>{GITHUB_TOKEN}=x</c>.</description></item>
/// <item><description>PEM blocks (<c>-----BEGIN PRIVATE KEY-----</c>) and other multi-line key material.</description></item>
/// </list>
/// </remarks>
internal static class SecretRedactor
{
    /// <summary>What a masked value is replaced with.</summary>
    public const string Mask = "***";

    /// <summary>The value to log for <paramref name="name"/>: masked when the name looks like a secret, otherwise <see cref="RedactText"/>.</summary>
    public static string RedactValue(string? name, string? value)
    {
        if (value is null)
        {
            return string.Empty;
        }

        return SecretNames.IsSecretName(name) ? Mask : RedactText(value);
    }

    /// <summary>
    /// Masks every secret <see cref="SecretRedactor">this class recognises</see> in free text: a
    /// command line, an exception message, a formatted log message.
    /// </summary>
    public static string RedactText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        return FailClosed(text, Apply);
    }

    /// <summary>
    /// Runs <paramref name="redact"/> over <paramref name="text"/>, and fails closed when a pattern
    /// times out: text that could not be checked is not written at all.
    /// </summary>
    internal static string FailClosed(string text, Func<string, string> redact)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(redact);

        try
        {
            return redact(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return string.Create(CultureInfo.InvariantCulture, $"[{text.Length} chars withheld: redaction timed out]");
        }
    }

    private static string Apply(string text)
    {
        var result = TokenShape.Replace(text, Mask);
        result = AuthorizationScheme.Replace(result, match => match.Groups["scheme"].Value + " " + Mask);
        result = UrlPassword.Replace(result, match => match.Groups["prefix"].Value + Mask + "@");
        result = NamedFlag.Replace(result, MaskWhenSecretName);
        return MaskNamedValues(result);
    }

    /// <summary>
    /// Masks the value after every secret name in <c>name=value</c>, <c>name: value</c> and
    /// <c>"name": "value"</c>. The scan resumes straight after the separator of a name that is not a
    /// secret, never after its value, so a value that itself holds a pair (<c>env=GITHUB_TOKEN=x</c>,
    /// <c>Error: password=x</c>, <c>header: Authorization: Basic x</c>) is still checked. Each
    /// position is matched a bounded number of times, so the scan stays linear.
    /// </summary>
    private static string MaskNamedValues(string text)
    {
        StringBuilder? builder = null;
        var copied = 0;
        var at = 0;
        while (at < text.Length)
        {
            var prefix = NamedValuePrefix.Match(text, at);
            if (!prefix.Success)
            {
                break;
            }

            var valueAt = prefix.Index + prefix.Length;
            at = valueAt;
            var name = prefix.Groups["name"].Value;
            if (!SecretNames.IsSecretName(name))
            {
                continue;
            }

            int end;
            string quote;
            if (IsAuthorizationName(name))
            {
                // Kane R5 on PR #135: after Authorization or Proxy-Authorization the whole
                // credential is masked, scheme included, whatever the scheme is.
                var scheme = prefix.Groups["scheme"];
                var start = scheme.Success ? scheme.Index : valueAt;
                if (!CredentialAt(text, start, prefix.Index, out end, out quote))
                {
                    continue;
                }

                valueAt = start;
            }
            else if (valueAt < text.Length && text[valueAt] is '[' or '{')
            {
                // Bishop on PR #135 at 75d3f951: a JSON array or object is masked whole.
                end = CompositeEnd(text, valueAt);
                quote = string.Empty;
            }
            else
            {
                var value = NamedValueValue.Match(text, valueAt);
                if (!value.Success)
                {
                    continue;
                }

                end = valueAt + value.Length;
                quote = QuoteOf(value.Value);
            }

            at = end;
            if (end - valueAt == Mask.Length && string.CompareOrdinal(text, valueAt, Mask, 0, Mask.Length) == 0)
            {
                continue;
            }

            builder ??= new StringBuilder(text.Length);
            builder.Append(text, copied, valueAt - copied).Append(quote).Append(Mask).Append(quote);
            copied = at;
        }

        if (builder is null)
        {
            return text;
        }

        return builder.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>True for <c>Authorization</c>, <c>Proxy-Authorization</c> and other names that end in an authorization segment.</summary>
    private static bool IsAuthorizationName(string name) =>
        string.Equals(SecretNames.Segments(name).LastOrDefault(), "authorization", StringComparison.Ordinal);

    /// <summary>
    /// Finds the credential after an authorization name, starting at <paramref name="start"/>. A
    /// quoted credential ends at its closing quote. Otherwise it runs to the end of the line, or to
    /// the quote that opened the header when the name itself was quoted (<c>-H 'Authorization: x'</c>).
    /// </summary>
    private static bool CredentialAt(string text, int start, int nameAt, out int end, out string quote)
    {
        end = start;
        quote = string.Empty;
        if (start >= text.Length)
        {
            return false;
        }

        if (text[start] is '[' or '{')
        {
            end = CompositeEnd(text, start);
            return true;
        }

        if (text[start] is '"' or '\'' or '\\')
        {
            var value = NamedValueValue.Match(text, start);
            if (value.Success)
            {
                end = start + value.Length;
                quote = QuoteOf(value.Value);
                return true;
            }
        }

        var opener = nameAt > 0 && text[nameAt - 1] is '"' or '\'' ? text[nameAt - 1] : '\n';
        var stop = text.AsSpan(start).IndexOfAny(opener, '\r', '\n');
        end = stop < 0 ? text.Length : start + stop;
        return end > start;
    }

    /// <summary>
    /// The end of the JSON array or object that opens at <paramref name="start"/>: just after its
    /// matching bracket, or the end of the text when it is not closed (fail closed). Brackets inside
    /// strings do not count. Strings are quoted with <c>"</c>, or with <c>\"</c> when the first quote
    /// met is escaped (JSON inside a JSON string). One forward pass, so the scan stays linear.
    /// </summary>
    private static int CompositeEnd(string text, int start)
    {
        var depth = 0;
        var inString = false;
        bool? escapedQuotes = null;
        var i = start;
        while (i < text.Length)
        {
            var c = text[i];
            var escapedQuote = c == '\\' && i + 1 < text.Length && text[i + 1] == '"';
            if (!inString)
            {
                if (c == '"' || escapedQuote)
                {
                    escapedQuotes ??= escapedQuote;
                    inString = escapedQuotes == escapedQuote;
                    i += escapedQuote ? 2 : 1;
                    continue;
                }

                if (c is '[' or '{')
                {
                    depth++;
                }
                else if (c is ']' or '}' && --depth == 0)
                {
                    return i + 1;
                }

                i++;
            }
            else if (escapedQuotes == true)
            {
                if (escapedQuote)
                {
                    inString = false;
                    i += 2;
                }
                else if (c == '\\' && i + 1 < text.Length && text[i + 1] == '\\')
                {
                    // An escaped backslash starts an escape of the inner JSON: skip it and the
                    // character it escapes, which is itself escaped when it is a quote or a backslash.
                    i += 2;
                    i += i < text.Length && text[i] == '\\' ? 2 : 1;
                }
                else
                {
                    i++;
                }
            }
            else
            {
                if (c == '"')
                {
                    inString = false;
                }

                i += c == '\\' ? 2 : 1;
            }
        }

        return text.Length;
    }

    /// <summary>The quote a matched value opens with (<c>"</c>, <c>'</c>, or an escaped <c>\"</c>), so the mask keeps it.</summary>
    private static string QuoteOf(string value)
    {
        if (value.Length > 1 && value[0] == '\\' && value[1] is '"' or '\'')
        {
            return value[..2];
        }

        return value.Length > 0 && value[0] is '"' or '\'' ? value[..1] : string.Empty;
    }

    /// <summary>
    /// Redacts an argument list item by item: the item after a secret option (<c>--token</c>,
    /// <c>-password</c>) is masked, and every item passes through <see cref="RedactText"/>.
    /// </summary>
    public static IReadOnlyList<string> RedactArguments(IReadOnlyList<string?> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var result = new string[arguments.Count];
        var maskNext = false;
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i] ?? string.Empty;
            if (maskNext)
            {
                result[i] = Mask;
                maskNext = false;
                continue;
            }

            result[i] = RedactText(argument);
            if (argument.StartsWith('-') && !argument.Contains('=', StringComparison.Ordinal))
            {
                maskNext = SecretNames.IsSecretName(argument.TrimStart('-', '/'));
            }
        }

        return result;
    }

    private static string MaskWhenSecretName(Match match)
    {
        if (!SecretNames.IsSecretName(match.Groups["name"].Value))
        {
            return match.Value;
        }

        var value = match.Groups["value"];
        if (value.Value == Mask)
        {
            return match.Value;
        }

        var quote = value.Value.Length > 0 && value.Value[0] is '"' or '\'' ? value.Value[0].ToString() : string.Empty;
        var masked = quote + Mask + quote;
        return match.Value[..(value.Index - match.Index)] + masked + match.Value[(value.Index - match.Index + value.Length)..];
    }

    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    // Built at run time rather than with [GeneratedRegex]: Core's compile set admits no
    // source-generator output (the WB-012 compile-set guard in ProjectDependencyTests).
    // Every pattern starts only at the start of a word, name or option (a lookbehind or \b), so a
    // long run of letters is scanned once, not once per position. The timeout is a backstop.

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    /// <summary>Credential-shaped values, whatever name they are given.</summary>
    private static readonly Regex TokenShape = new(
        @"\b(?:gh[pousr]_[A-Za-z0-9]{16,}|github_pat_[A-Za-z0-9_]{16,}|sk-[A-Za-z0-9_\-]{16,}|xox[abeprs]-[A-Za-z0-9\-]{10,}|(?:AKIA|ASIA)[0-9A-Z]{16}|eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,})",
        Options,
        MatchTimeout);

    /// <summary>
    /// The credential after <c>Bearer</c>, anywhere. Other schemes (<c>Basic</c>, <c>token</c>) are
    /// common words, so they are masked only after an authorization name, by <see cref="NamedValuePrefix"/>.
    /// </summary>
    private static readonly Regex AuthorizationScheme = new(
        @"\b(?<scheme>Bearer)\s+(?!\*\*\*)[A-Za-z0-9._~+/=\-]+",
        Options | RegexOptions.IgnoreCase,
        MatchTimeout);

    /// <summary>The password in <c>scheme://user:password@host</c>.</summary>
    private static readonly Regex UrlPassword = new(
        @"(?<prefix>(?<![A-Za-z0-9+.\-])[A-Za-z][A-Za-z0-9+.\-]*://[^\s/:@]+:)[^\s/@]+@",
        Options,
        MatchTimeout);

    /// <summary>A command-line option followed by a separate value: <c>--name value</c> or <c>-name value</c>.</summary>
    private static readonly Regex NamedFlag = new(
        @"(?<![\w-])--?(?<name>[A-Za-z][A-Za-z0-9_\-]*)\s+(?<value>""[^""]*""|'[^']*'|[^\s\-""'][^\s]*)",
        Options,
        MatchTimeout);

    /// <summary>
    /// The name and separator of <c>name=value</c>, <c>name: value</c>, <c>"name": "value"</c>,
    /// <c>'name': 'value'</c> and escaped JSON <c>\"name\":\"value\"</c>, including environment
    /// assignments, URL query parameters and JSON or YAML fragments. An authorization scheme word
    /// before the value (<c>auth: token x</c>) is captured as <c>scheme</c>, so after most names only
    /// the credential is masked; after an authorization name the scheme is masked too. A
    /// <c>scheme://</c> is not a name and value, so the query of a URL is still scanned. The value is
    /// matched separately by <see cref="NamedValueValue"/>.
    /// </summary>
    private static readonly Regex NamedValuePrefix = new(
        @"(?:(?<![A-Za-z0-9_.\-])|(?<=(?:^|[^\w-])--?))(?<name>[A-Za-z_][A-Za-z0-9_.\-]*)(?:\\?[""'])?\s*[=:](?!//)\s*(?:(?<scheme>(?i:bearer|basic|token|digest))\s+)?",
        Options,
        MatchTimeout);

    /// <summary>
    /// The value that starts exactly where a <see cref="NamedValuePrefix"/> ended: a double-quoted,
    /// single-quoted or escaped-quote (<c>\"x\"</c>) string, or a bare value.
    /// </summary>
    private static readonly Regex NamedValueValue = new(
        @"\G(?:""(?:[^""\\]|\\.)*""|'[^']*'|\\""(?:[^""\\]|\\[^""])*\\""|(?:\\?[""'])?[^\s,;&""'}\]\)]+)",
        Options,
        MatchTimeout);
}
