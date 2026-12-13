using System.Collections;
using Microsoft.Extensions.Logging;
using Workbench.Core.Diagnostics;

// These tests log the way callers do, through the LoggerExtensions methods, not LoggerMessage delegates.
// CA2254: one test logs an interpolated template on purpose, the way a third-party library can.
#pragma warning disable CA1848, CA1873, CA2254

namespace Workbench.Tests.Diagnostics;

/// <summary>
/// WB-021 acceptance criteria 1 and 3 (NFR-10, threat T-L2): secrets and tokens passed through the
/// logger never reach the log file, environment blocks are never written, and transcript text and
/// prompts are kept out of the log at every level but Trace. Each test reads back every byte of
/// every log file, so a secret written anywhere (message, template, properties, exception) fails it.
/// </summary>
public sealed class RollingFileLoggerRedactionTests : IDisposable
{
    private readonly LogDirectory _logs = new();

    public void Dispose() => _logs.Dispose();

    private static string Sentinel(string label) => label + "Sentinel" + Guid.NewGuid().ToString("N");

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Nfr10TokenLikeValuePassedThroughTheLoggerIsMasked()
    {
        var namedSecret = Sentinel("named");
        var commandSecret = Sentinel("command");
        var environmentSecret = Sentinel("env");
        var argumentSecret = Sentinel("arg");
        var exceptionSecret = Sentinel("exception");
        var shapedToken = "ghp_" + Guid.NewGuid().ToString("N") + "abcd";
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);

        logger.LogInformation("Starting with {GitHubToken} for {Model}", namedSecret, "gpt-5-sentinel-model");
        logger.LogInformation("Running {Command}", $"gh api --token {commandSecret} /user");
        logger.LogInformation("Child environment line {Line}", $"GITHUB_TOKEN={environmentSecret}");
        logger.LogInformation("Arguments {Arguments}", (object)new[] { "--password", argumentSecret, "--model", "gpt-5" });
        logger.LogWarning("Value {Value}", shapedToken);
        logger.LogError(new InvalidOperationException($"auth failed: Authorization: Bearer {exceptionSecret}"), "Request failed");
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(namedSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(commandSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(environmentSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(argumentSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(exceptionSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(shapedToken, text, StringComparison.Ordinal);

        // Positive control: the entries were written, the non-secret value is there, and the masks show.
        var entries = _logs.Entries();
        Assert.Equal(6, entries.Count);
        Assert.Contains("gpt-5-sentinel-model", text, StringComparison.Ordinal);
        Assert.Equal("Starting with *** for gpt-5-sentinel-model", entries[0].GetProperty("message").GetString());
        Assert.Equal("***", entries[0].GetProperty("properties").GetProperty("GitHubToken").GetString());
        Assert.Equal("Running gh api --token *** /user", entries[1].GetProperty("message").GetString());
        Assert.Equal("Child environment line GITHUB_TOKEN=***", entries[2].GetProperty("message").GetString());
        Assert.Equal("Arguments --password, ***, --model, gpt-5", entries[3].GetProperty("message").GetString());
        Assert.Equal("Value ***", entries[4].GetProperty("message").GetString());
        Assert.Contains("Bearer ***", entries[5].GetProperty("exception").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Nfr10StateWithoutATemplateHasSecretValuesTakenOutOfTheFormattedText()
    {
        var secret = Sentinel("untemplated");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);
        IReadOnlyList<KeyValuePair<string, object?>> state = [new("ApiKey", secret), new("Model", "gpt-5")];

        logger.Log(LogLevel.Information, new EventId(7, "Custom"), state, null, (_, _) => $"key {secret} model gpt-5");
        provider.Dispose();

        Assert.DoesNotContain(secret, _logs.AllText(), StringComparison.Ordinal);
        var entry = Assert.Single(_logs.Entries());
        // A withheld value means the formatter's text is not written at all (Bishop R1 on PR #135).
        Assert.Equal("[formatted message withheld] ApiKey=***, Model=gpt-5", entry.GetProperty("message").GetString());
        Assert.DoesNotContain("key ", entry.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(7, entry.GetProperty("eventId").GetInt32());
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13SecretAfterAnotherNamedValueIsNotWritten()
    {
        var exceptionSecret = Sentinel("nestedException");
        var valueSecret = Sentinel("prefixedValue");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);
        var exception = new AggregateException(
            new InvalidOperationException("outer", new InvalidOperationException($"password={exceptionSecret}")));

        logger.LogError(exception, "Request failed");
        logger.LogInformation("Result {Detail}", $"Error: GITHUB_TOKEN={valueSecret}");
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(exceptionSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(valueSecret, text, StringComparison.Ordinal);

        // Positive control: both entries were written, with the masks where the secrets were.
        var entries = _logs.Entries();
        Assert.Equal(2, entries.Count);
        Assert.Contains("password=***", entries[0].GetProperty("exception").GetString(), StringComparison.Ordinal);
        Assert.Equal("Result Error: GITHUB_TOKEN=***", entries[1].GetProperty("message").GetString());
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13LiteralTemplateTextIsRedactedInTheMessage()
    {
        var shapedToken = "ghp_" + Guid.NewGuid().ToString("N") + "abcd";
        var bearerSecret = Sentinel("bearer");
        var interpolatedSecret = Sentinel("interpolated");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);

        // The constant-template form is spelled out so the token is literal template text, not a hole value.
        logger.LogInformation("token is ghp_0123456789abcdef0123456789abcdef0123");
        logger.LogInformation("token is " + shapedToken);
        logger.LogWarning("Authorization: Bearer " + bearerSecret);
        logger.LogInformation($"Child started with GITHUB_TOKEN={interpolatedSecret} and model=gpt-5");
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain("ghp_0123456789abcdef0123456789abcdef0123", text, StringComparison.Ordinal);
        Assert.DoesNotContain(shapedToken, text, StringComparison.Ordinal);
        Assert.DoesNotContain(bearerSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(interpolatedSecret, text, StringComparison.Ordinal);

        var messages = _logs.Entries().Select(entry => entry.GetProperty("message").GetString()).ToList();
        Assert.Equal(
            ["token is ***", "token is ***", "Authorization: Bearer ***", "Child started with GITHUB_TOKEN=*** and model=gpt-5"],
            messages);
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13StateWithoutATemplateAndAWithheldEnvironmentDoesNotWriteTheFormatterText()
    {
        var plainValue = Sentinel("plainEnvValue");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);
        var environment = new Dictionary<string, string> { ["MY_PLAIN_VAR"] = plainValue };
        IReadOnlyList<KeyValuePair<string, object?>> state = [new("Environment", environment)];

        // The formatter renders the dictionary its own way, so no verbatim value can be found and replaced.
        logger.Log(
            LogLevel.Information,
            default,
            state,
            null,
            (_, _) => string.Join(" ", environment.Select(pair => pair.Key + "=" + pair.Value)));
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(plainValue, text, StringComparison.Ordinal);
        Assert.DoesNotContain("MY_PLAIN_VAR", text, StringComparison.Ordinal);
        var entry = Assert.Single(_logs.Entries());
        Assert.Equal("[formatted message withheld] Environment=[1 entries omitted]", entry.GetProperty("message").GetString());
        Assert.Equal("[1 entries omitted]", entry.GetProperty("properties").GetProperty("Environment").GetString());
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13StateWithoutATemplateAndASecretTheFormatterRewritesDoesNotWriteIt()
    {
        var secret = Sentinel("apikey").ToLowerInvariant();
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);
        IReadOnlyList<KeyValuePair<string, object?>> state = [new("ApiKey", secret), new("Model", "gpt-5")];

        logger.Log(LogLevel.Information, default, state, null, (_, _) => $"KEY {secret.ToUpperInvariant()} MODEL gpt-5");
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
        var entry = Assert.Single(_logs.Entries());
        Assert.Equal("[formatted message withheld] ApiKey=***, Model=gpt-5", entry.GetProperty("message").GetString());
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13TemplateHolesTakeTheirValuesByName()
    {
        var secret = Sentinel("outOfOrder");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);

        // Properties not in hole order: the value for {Token} is first, the value for {User} second.
        IReadOnlyList<KeyValuePair<string, object?>> state =
            [new("Token", secret), new("User", "bob"), new("{OriginalFormat}", "{User} {Token}")];

        logger.Log(LogLevel.Information, default, state, null, (_, _) => $"{secret} bob");
        provider.Dispose();

        Assert.DoesNotContain(secret, _logs.AllText(), StringComparison.Ordinal);
        var entry = Assert.Single(_logs.Entries());
        Assert.Equal("bob ***", entry.GetProperty("message").GetString());
        Assert.Equal("***", entry.GetProperty("properties").GetProperty("Token").GetString());
        Assert.Equal("bob", entry.GetProperty("properties").GetProperty("User").GetString());
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData(LogLevel.Information)]
    [InlineData(LogLevel.Trace)]
    public void Nfr10EnvironmentBlocksAreNeverWritten(LogLevel level)
    {
        var secret = Sentinel("block");
        var provider = _logs.Provider(new LogLevelSwitch(LogLevel.Trace));
        var logger = LoggerFor.Create(provider);
        var environment = new Dictionary<string, string?> { ["SENTINEL_NAME_GITHUB_TOKEN"] = secret, ["PATH"] = "/sentinel/bin" };
        IDictionary hashtable = new Hashtable { ["SENTINEL_NAME_OTHER"] = secret };

        logger.Log(level, "Child environment {Environment}", environment);
        logger.Log(level, "Process environment {Variables}", hashtable);
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL_NAME", text, StringComparison.Ordinal);
        Assert.DoesNotContain("/sentinel/bin", text, StringComparison.Ordinal);
        var entries = _logs.Entries();
        Assert.Equal("Child environment [2 entries omitted]", entries[0].GetProperty("message").GetString());
        Assert.Equal("Process environment [1 entries omitted]", entries[1].GetProperty("message").GetString());
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData(LogLevel.Critical)]
    [InlineData(LogLevel.Error)]
    [InlineData(LogLevel.Warning)]
    [InlineData(LogLevel.Information)]
    [InlineData(LogLevel.Debug)]
    public void DefaultLoggingContainsNoTranscriptText(LogLevel level)
    {
        var transcript = Sentinel("transcript");
        var prompt = Sentinel("prompt");
        var levelSwitch = new LogLevelSwitch();
        var provider = _logs.Provider(levelSwitch);
        var logger = LoggerFor.Create(provider);

        // The default switch, then the most verbose level short of Trace: neither writes the text.
        foreach (var minimum in new[] { LogLevelSwitch.DefaultLevel, LogLevel.Debug })
        {
            levelSwitch.MinimumLevel = minimum;
            logger.Log(level, "Assistant said {TranscriptText} in {SessionId}", transcript, 42);
            logger.Log(level, "Session started with {Prompt}", prompt);
        }

        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(transcript, text, StringComparison.Ordinal);
        Assert.DoesNotContain(prompt, text, StringComparison.Ordinal);
        var entries = _logs.Entries();
        Assert.NotEmpty(entries);
        Assert.All(entries, entry => Assert.Contains("[omitted: ", entry.GetProperty("message").GetString(), StringComparison.Ordinal));
        Assert.Contains(entries, entry => entry.GetProperty("message").GetString() == $"Assistant said [omitted: {transcript.Length} chars] in 42");
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void TranscriptTextAtTraceIsWrittenThroughTheRedactor()
    {
        var transcript = Sentinel("transcript");
        var secret = Sentinel("secretInTranscript");
        var provider = _logs.Provider(new LogLevelSwitch(LogLevel.Trace));
        var logger = LoggerFor.Create(provider);

        logger.LogTrace("Assistant said {TranscriptText}", $"{transcript} then ran export GH_TOKEN={secret}");
        provider.Dispose();

        // Positive control for the test above: at Trace the text is written, but never a secret inside it.
        var text = _logs.AllText();
        Assert.Contains(transcript, text, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        Assert.Contains("GH_TOKEN=***", text, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("TranscriptText", true)]
    [InlineData("transcript", true)]
    [InlineData("Prompt", true)]
    [InlineData("userPrompt", true)]
    [InlineData("@Prompt", true)]
    [InlineData("SessionId", false)]
    [InlineData("Model", false)]
    [InlineData(null, false)]
    public void ContentNamesAreTranscriptAndPromptProperties(string? name, bool expected)
    {
        Assert.Equal(expected, RollingFileLogger.IsContentName(name));
    }
}
