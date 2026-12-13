using Workbench.Core.Diagnostics;

namespace Workbench.Tests.Diagnostics;

/// <summary>
/// NFR-10, threat T-L2: free text, values and argument lists lose every secret the redactor
/// recognises, by name and by shape, and keep everything else.
/// </summary>
public sealed class SecretRedactorTests
{
    private static readonly string Secret = "S3cr3t" + Guid.NewGuid().ToString("N");

    public static TheoryData<string> TokenShapes =>
    [
        "ghp_" + new string('a', 36),
        "gho_" + new string('B', 36),
        "ghu_" + new string('1', 36),
        "ghs_" + new string('c', 36),
        "ghr_" + new string('d', 36),
        "github_pat_" + new string('e', 22) + "_" + new string('f', 59),
        "sk-" + new string('g', 48),
        "xoxb-" + new string('1', 12) + "-" + new string('h', 24),
        "AKIA" + new string('Z', 16),
        "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c",
    ];

    [Theory]
    [Trait("Security", "SEC-13")]
    [MemberData(nameof(TokenShapes))]
    public void TokenShapedValuesAreMaskedWhateverTheirName(string token)
    {
        var redacted = SecretRedactor.RedactText($"model=gpt-5 value {token} done");

        Assert.DoesNotContain(token, redacted, StringComparison.Ordinal);
        Assert.Contains(SecretRedactor.Mask, redacted, StringComparison.Ordinal);
        Assert.StartsWith("model=gpt-5 value ", redacted, StringComparison.Ordinal);
        Assert.EndsWith(" done", redacted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("GITHUB_TOKEN={0}", "GITHUB_TOKEN=***")]
    [InlineData("export GH_TOKEN=\"{0}\"", "export GH_TOKEN=\"***\"")]
    [InlineData("{{\"token\":\"{0}\",\"model\":\"gpt-5\"}}", "{\"token\":\"***\",\"model\":\"gpt-5\"}")]
    [InlineData("password: {0}", "password: ***")]
    [InlineData("password=\"{0} (unterminated)", "password=\"***\" (unterminated)")]
    [InlineData("gh auth login --token {0} --hostname github.com", "gh auth login --token *** --hostname github.com")]
    [InlineData("tool --api-key={0} --verbose", "tool --api-key=*** --verbose")]
    [InlineData("tool -password '{0}'", "tool -password '***'")]
    [InlineData("GET https://example.test/x?access_token={0}&page=2", "GET https://example.test/x?access_token=***&page=2")]
    [InlineData("clone https://user:{0}@example.test/repo.git", "clone https://user:***@example.test/repo.git")]
    [InlineData("Authorization: Bearer {0}", "Authorization: ***")]
    [InlineData("authorization: Basic {0}", "authorization: ***")]
    [InlineData("Authorization: token {0}", "Authorization: ***")]
    [InlineData("curl -H 'Authorization: Bearer {0}' https://example.test", "curl -H 'Authorization: ***' https://example.test")]
    [InlineData("sent bearer {0} upstream", "sent bearer *** upstream")]
    public void SecretNamedValuesAreMaskedInText(string format, string expected)
    {
        var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, format, Secret);

        var redacted = SecretRedactor.RedactText(text);

        Assert.DoesNotContain(Secret, redacted, StringComparison.Ordinal);
        Assert.Equal(expected, redacted);
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("failed: password={0}", "failed: password=***")]
    [InlineData("Error: GITHUB_TOKEN={0}", "Error: GITHUB_TOKEN=***")]
    [InlineData("env=GITHUB_TOKEN={0}", "env=GITHUB_TOKEN=***")]
    [InlineData("header: Authorization: Basic {0}", "header: Authorization: ***")]
    [InlineData("System.InvalidOperationException: password={0}", "System.InvalidOperationException: password=***")]
    [InlineData("a=b c: d=e GH_TOKEN={0} model=gpt-5", "a=b c: d=e GH_TOKEN=*** model=gpt-5")]
    public void Sec13SecretAfterAnotherNamedValueIsMasked(string format, string expected)
    {
        // A name: value pair in front of the secret must not swallow it (Kane R1 on PR #135).
        var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, format, Secret);

        var redacted = SecretRedactor.RedactText(text);

        Assert.DoesNotContain(Secret, redacted, StringComparison.Ordinal);
        Assert.Equal(expected, redacted);
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("{{\\\"password\\\":\\\"{0}\\\",\\\"model\\\":\\\"gpt-5\\\"}}", "{\\\"password\\\":\\\"***\\\",\\\"model\\\":\\\"gpt-5\\\"}")]
    [InlineData("args={{\\\"token\\\": \\\"{0}\\\"}}", "args={\\\"token\\\": \\\"***\\\"}")]
    [InlineData("{{'password': '{0}', 'model': 'gpt-5'}}", "{'password': '***', 'model': 'gpt-5'}")]
    [InlineData("{{'api_key':'{0}'}}", "{'api_key':'***'}")]
    public void Sec13EscapedAndSingleQuotedKeysAreMasked(string format, string expected)
    {
        // Kane R4 on PR #135 at 69bb2e6: tool-call arguments arrive as stringified JSON.
        var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, format, Secret);

        var redacted = SecretRedactor.RedactText(text);

        Assert.DoesNotContain(Secret, redacted, StringComparison.Ordinal);
        Assert.Equal(expected, redacted);
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("Authorization: Negotiate {0}", "Authorization: ***")]
    [InlineData("Proxy-Authorization: NTLM {0}", "Proxy-Authorization: ***")]
    [InlineData("Authorization: Digest username=\"bob\", response=\"{0}\"", "Authorization: ***")]
    [InlineData("curl -H 'Authorization: Negotiate {0}' https://example.test", "curl -H 'Authorization: ***' https://example.test")]
    [InlineData("{{\"Authorization\": \"Negotiate {0}\", \"model\": \"gpt-5\"}}", "{\"Authorization\": \"***\", \"model\": \"gpt-5\"}")]
    [InlineData("Authorization: Negotiate {0}\nnext line", "Authorization: ***\nnext line")]
    public void Sec13AuthorizationCredentialIsMaskedWhateverTheScheme(string format, string expected)
    {
        // Kane R5 on PR #135 at 69bb2e6: a scheme outside bearer/basic/token/digest left the credential.
        var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, format, Secret);

        var redacted = SecretRedactor.RedactText(text);

        Assert.DoesNotContain(Secret, redacted, StringComparison.Ordinal);
        Assert.Equal(expected, redacted);
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("PATH=/usr/bin:/bin HOME=/Users/someone")]
    [InlineData("Started session 42 at 12:30 with model=gpt-5 and agent: squad")]
    [InlineData("copilot --model gpt-5 --agent squad")]
    [InlineData("Running basic checks with a token budget of 500")]
    [InlineData("See https://example.test/docs?page=2 for details")]
    [InlineData("")]
    public void OrdinaryTextIsUnchanged(string text)
    {
        Assert.Equal(text, SecretRedactor.RedactText(text));
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void RedactValueMasksBySecretNameAndRedactsOtherValuesByShape()
    {
        var shaped = "ghp_" + new string('x', 36);

        Assert.Equal(SecretRedactor.Mask, SecretRedactor.RedactValue("GITHUB_TOKEN", Secret));
        Assert.Equal(SecretRedactor.Mask, SecretRedactor.RedactValue("GITHUB_TOKEN", "short"));
        Assert.Equal("/usr/bin", SecretRedactor.RedactValue("PATH", "/usr/bin"));
        Assert.Equal(SecretRedactor.Mask, SecretRedactor.RedactValue("Value", shaped));
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void ArgumentListsMaskTheItemAfterASecretOption()
    {
        string?[] arguments = ["--token", Secret, "--model", "gpt-5", "--password=" + Secret, "-key", Secret, "prompt"];

        var redacted = SecretRedactor.RedactArguments(arguments);

        Assert.Equal(["--token", "***", "--model", "gpt-5", "--password=***", "-key", "***", "prompt"], redacted);
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13RedactionThatTimesOutWithholdsTheWholeText()
    {
        var text = "GITHUB_TOKEN=" + Secret + " and more";

        var redacted = SecretRedactor.FailClosed(
            text,
            _ => throw new System.Text.RegularExpressions.RegexMatchTimeoutException(text, "pattern", TimeSpan.FromSeconds(1)));

        Assert.DoesNotContain(Secret, redacted, StringComparison.Ordinal);
        Assert.Equal($"[{text.Length} chars withheld: redaction timed out]", redacted);

        // Positive control: the same helper passes through what a redaction that finishes returns.
        Assert.Equal("redacted", SecretRedactor.FailClosed(text, _ => "redacted"));
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void LongInputIsRedactedInLinearTime()
    {
        // Long runs that each pattern could rescan from every position if it were not anchored.
        var text = new string('a', 200_000) + " " + new string('-', 50_000) + " https://" + new string('b', 100_000)
            + " " + string.Concat(Enumerable.Repeat("a-", 100_000)) + " " + string.Concat(Enumerable.Repeat("a.", 100_000))
            + " GITHUB_TOKEN=" + Secret;
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var redacted = SecretRedactor.RedactText(text);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.DoesNotContain(Secret, redacted, StringComparison.Ordinal);
        Assert.EndsWith("GITHUB_TOKEN=***", redacted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("{{\"Authorization\": [\"Basic {0}\"]}}", "{\"Authorization\": ***}")]
    [InlineData("\"password\": [\"{0}\"]", "\"password\": ***")]
    [InlineData("\"apiKey\": {{\"value\": \"{0}\"}}", "\"apiKey\": ***")]
    [InlineData("{{\"token\": [[\"a\"], {{\"b\": \"{0}\"}}], \"model\": \"gpt-5\"}}", "{\"token\": ***, \"model\": \"gpt-5\"}")]
    [InlineData("{{\"password\": [\"a]{0}\"], \"user\": \"bob\"}}", "{\"password\": ***, \"user\": \"bob\"}")]
    [InlineData("{{\\\"password\\\":[\\\"a]{0}\\\"],\\\"user\\\":\\\"bob\\\"}}", "{\\\"password\\\":***,\\\"user\\\":\\\"bob\\\"}")]
    [InlineData("headers: {{\"Proxy-Authorization\": [\"Negotiate {0}\"]}} sent", "headers: {\"Proxy-Authorization\": ***} sent")]
    [InlineData("password=[{0} and the rest", "password=***")]
    public void Sec13JsonArrayOrObjectAfterASecretNameIsMaskedWhole(string format, string expected)
    {
        // Bishop on PR #135 at 75d3f951: only the opening bracket was masked, so the value leaked.
        var text = string.Format(System.Globalization.CultureInfo.InvariantCulture, format, Secret);

        var redacted = SecretRedactor.RedactText(text);

        Assert.DoesNotContain(Secret, redacted, StringComparison.Ordinal);
        Assert.Equal(expected, redacted);
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void JsonValuesAfterSecretNamesAreRedactedInLinearTime()
    {
        // Shapes that would rescan a JSON value from every bracket if the scan were not one pass.
        string[] shapes =
        [
            string.Concat(Enumerable.Repeat("password=[", 80_000)),
            string.Concat(Enumerable.Repeat("\"token\": {", 70_000)),
            "password=" + new string('[', 800_000),
            "password=[" + string.Concat(Enumerable.Repeat("\"]\\\"", 130_000)),
            "password=[" + string.Concat(Enumerable.Repeat("\\\"a\\\\", 130_000)),
            string.Concat(Enumerable.Repeat("\"Authorization\": [] ", 40_000)),
        ];

        foreach (var shape in shapes)
        {
            var text = shape + " GITHUB_TOKEN=" + Secret;
            var watch = System.Diagnostics.Stopwatch.StartNew();

            var redacted = SecretRedactor.RedactText(text);

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed} for a {text.Length}-char shape");
            Assert.DoesNotContain(Secret, redacted, StringComparison.Ordinal);
        }
    }
}
