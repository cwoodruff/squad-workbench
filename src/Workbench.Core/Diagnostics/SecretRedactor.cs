using System.Globalization;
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
/// <c>Authorization: Basic x</c> or <c>token x</c>.
/// </description></item>
/// <item><description>
/// By shape: values that look like a credential whatever they are called: GitHub tokens
/// (<c>ghp_</c>, <c>gho_</c>, <c>ghu_</c>, <c>ghs_</c>, <c>ghr_</c>, <c>github_pat_</c>), <c>sk-</c>
/// API keys, Slack tokens, AWS access key ids, JSON web tokens, <c>Bearer</c> credentials, and
/// the password in <c>scheme://user:password@host</c>.
/// </description></item>
/// </list>
/// </summary>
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

        try
        {
            var result = TokenShape.Replace(text, Mask);
            result = AuthorizationScheme.Replace(result, match => match.Groups["scheme"].Value + " " + Mask);
            result = UrlPassword.Replace(result, match => match.Groups["prefix"].Value + Mask + "@");
            result = NamedFlag.Replace(result, MaskWhenSecretName);
            result = NamedValue.Replace(result, MaskWhenSecretName);
            return result;
        }
        catch (RegexMatchTimeoutException)
        {
            // Fail closed: text that could not be checked is not written at all.
            return string.Create(CultureInfo.InvariantCulture, $"[{text.Length} chars withheld: redaction timed out]");
        }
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
    /// common words, so they are masked only after an authorization name, by <see cref="NamedValue"/>.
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
    /// <c>name=value</c>, <c>name: value</c> and <c>"name": "value"</c>, including environment
    /// assignments, URL query parameters and JSON or YAML fragments. An authorization scheme word
    /// before the value (<c>Authorization: token x</c>) is kept and only the credential masked.
    /// A <c>scheme://</c> is not a name and value, so the query of a URL is still scanned.
    /// </summary>
    private static readonly Regex NamedValue = new(
        @"(?:(?<![A-Za-z0-9_.\-])|(?<=(?:^|[^\w-])--?))(?<name>[A-Za-z_][A-Za-z0-9_.\-]*)""?\s*[=:](?!//)\s*(?:(?i:bearer|basic|token|digest)\s+)?(?<value>""(?:[^""\\]|\\.)*""|'[^']*'|[""']?[^\s,;&""'}\]\)]+)",
        Options,
        MatchTimeout);
}
