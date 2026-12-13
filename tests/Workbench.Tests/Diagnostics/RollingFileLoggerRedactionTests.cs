using System.Collections;
using Microsoft.Extensions.Logging;
using Workbench.Core.Diagnostics;

// These tests log the way callers do, through the LoggerExtensions methods, not LoggerMessage delegates.
#pragma warning disable CA1848, CA1873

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
        // Kane R6 on PR #135: a value the redactor changed is written as *** whole, in the message too.
        Assert.Equal("Running ***", entries[1].GetProperty("message").GetString());
        Assert.Equal("***", entries[1].GetProperty("properties").GetProperty("Command").GetString());
        Assert.Equal("Child environment line ***", entries[2].GetProperty("message").GetString());
        Assert.Equal("***", entries[2].GetProperty("properties").GetProperty("Line").GetString());

        // An argument list is not a scalar, so none of its items is written (fail closed, PR #135).
        Assert.Equal("Arguments [4 entries omitted]", entries[3].GetProperty("message").GetString());
        Assert.Equal("Value ***", entries[4].GetProperty("message").GetString());
        Assert.Contains("Authorization: ***", entries[5].GetProperty("exception").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Bearer", entries[5].GetProperty("exception").GetString(), StringComparison.Ordinal);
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

        var text = _logs.AllText();
        Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        Assert.DoesNotContain("gpt-5", text, StringComparison.Ordinal);
        var entry = Assert.Single(_logs.Entries());

        // Template-only rule (Bishop on PR #135 at 75d3f951, Product Owner ruling): with no string
        // {OriginalFormat}, neither the formatter's text nor any name or value of the state is written.
        Assert.Equal("[formatted message withheld]", entry.GetProperty("message").GetString());
        Assert.False(entry.TryGetProperty("properties", out _));
        Assert.False(entry.TryGetProperty("template", out _));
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
        // Kane R6 on PR #135: a value the redactor changed takes every hole of the message with it.
        Assert.Equal("Result ***", entries[1].GetProperty("message").GetString());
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

        // CA2254: templates built at run time, logged on purpose the way a third-party library can.
#pragma warning disable CA2254
        logger.LogInformation("token is " + shapedToken);
        logger.LogWarning("Authorization: Bearer " + bearerSecret);
        logger.LogInformation($"Child started with GITHUB_TOKEN={interpolatedSecret} and model=gpt-5");
#pragma warning restore CA2254
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain("ghp_0123456789abcdef0123456789abcdef0123", text, StringComparison.Ordinal);
        Assert.DoesNotContain(shapedToken, text, StringComparison.Ordinal);
        Assert.DoesNotContain(bearerSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(interpolatedSecret, text, StringComparison.Ordinal);

        var messages = _logs.Entries().Select(entry => entry.GetProperty("message").GetString()).ToList();
        Assert.Equal(
            ["token is ***", "token is ***", "Authorization: ***", "Child started with GITHUB_TOKEN=*** and model=gpt-5"],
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
        Assert.Equal("[formatted message withheld]", entry.GetProperty("message").GetString());
        Assert.False(entry.TryGetProperty("properties", out _));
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
        Assert.Equal("[formatted message withheld]", entry.GetProperty("message").GetString());
        Assert.False(entry.TryGetProperty("properties", out _));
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
        logger.LogTrace("Assistant said {TranscriptText}", transcript);
        provider.Dispose();

        // Positive control for the test above: at Trace the text is written, but never a secret inside it.
        var text = _logs.AllText();
        Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        var entries = _logs.Entries();
        Assert.Equal(2, entries.Count);

        // Kane R6 on PR #135: once the redactor changes a value, no hole of the entry is written.
        Assert.Equal("Assistant said ***", entries[0].GetProperty("message").GetString());
        Assert.Equal($"Assistant said {transcript}", entries[1].GetProperty("message").GetString());
        Assert.Equal(transcript, entries[1].GetProperty("properties").GetProperty("TranscriptText").GetString());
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

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13HoleAfterASecretNameInTheTemplateIsWithheldFromTheProperties()
    {
        var tokenSecret = Sentinel("holeAfterToken");
        var passwordSecret = Sentinel("holeAfterPassword");
        var valueSecret = Sentinel("holeAfterName");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);

        // Kane R3 on PR #135 at 69bb2e6: the hole's own name is not a secret, the text around it is.
        logger.LogInformation("GITHUB_TOKEN={S}", tokenSecret);
        logger.LogInformation("password={P}", passwordSecret);
        logger.LogInformation("{Name}={Value}", "password", valueSecret);
        logger.LogInformation("Model {Model}", "gpt-5");
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(tokenSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(passwordSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(valueSecret, text, StringComparison.Ordinal);
        var entries = _logs.Entries();
        Assert.Equal(4, entries.Count);
        Assert.Equal("GITHUB_TOKEN=***", entries[0].GetProperty("message").GetString());
        Assert.Equal("***", entries[0].GetProperty("properties").GetProperty("S").GetString());
        Assert.Equal("password=***", entries[1].GetProperty("message").GetString());
        Assert.Equal("***", entries[1].GetProperty("properties").GetProperty("P").GetString());
        Assert.Equal("***=***", entries[2].GetProperty("message").GetString());
        Assert.Equal("***", entries[2].GetProperty("properties").GetProperty("Name").GetString());
        Assert.Equal("***", entries[2].GetProperty("properties").GetProperty("Value").GetString());

        // Positive control: a message that redaction leaves alone keeps its property values.
        Assert.Equal("Model gpt-5", entries[3].GetProperty("message").GetString());
        Assert.Equal("gpt-5", entries[3].GetProperty("properties").GetProperty("Model").GetString());
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13NonStringOriginalFormatTakesTheFailClosedPath()
    {
        var plainValue = Sentinel("originalFormatValue");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);
        var environment = new Dictionary<string, string> { ["MY_PLAIN_VAR"] = plainValue };
        IReadOnlyList<KeyValuePair<string, object?>> state = [new("{OriginalFormat}", environment)];

        // Bishop B1 on PR #135 at 69bb2e6.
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
        Assert.Equal("[formatted message withheld]", entry.GetProperty("message").GetString());
        Assert.False(entry.TryGetProperty("properties", out _));
        Assert.False(entry.TryGetProperty("template", out _));
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData(false)]
    [InlineData(true)]
    public void Nfr10StateThatIsItselfANameValueCollectionIsNotWritten(bool objectValues)
    {
        var plainValue = Sentinel("stateValue");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);

        // Bishop B2 on PR #135 at 69bb2e6: an environment block passed as the state itself.
        if (objectValues)
        {
            var state = new Dictionary<string, object?> { ["MY_PLAIN_VAR"] = plainValue };
            logger.Log(LogLevel.Information, default, state, null, (values, _) => string.Join(" ", values.Select(pair => pair.Key + "=" + pair.Value)));
        }
        else
        {
            var state = new Dictionary<string, string> { ["MY_PLAIN_VAR"] = plainValue };
            logger.Log(LogLevel.Information, default, state, null, (values, _) => string.Join(" ", values.Select(pair => pair.Key + "=" + pair.Value)));
        }

        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(plainValue, text, StringComparison.Ordinal);
        Assert.DoesNotContain("MY_PLAIN_VAR", text, StringComparison.Ordinal);
        var entry = Assert.Single(_logs.Entries());
        Assert.Equal("[formatted message withheld]", entry.GetProperty("message").GetString());
        Assert.False(entry.TryGetProperty("properties", out _));
        Assert.False(entry.TryGetProperty("template", out _));
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13PropertyNamesAreRedacted()
    {
        var holeName = "ghp_" + Guid.NewGuid().ToString("N") + "abcd";
        var stateKey = "ghp_" + Guid.NewGuid().ToString("N") + "efgh";
        var secondKey = "ghs_" + Guid.NewGuid().ToString("N") + "ijkl";
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);

        // Bishop B3 on PR #135 at 69bb2e6: a token as a hole name, and as custom state keys.
        IReadOnlyList<KeyValuePair<string, object?>> templated = [new(holeName, "v"), new("{OriginalFormat}", "x {" + holeName + "} y")];
        IReadOnlyList<KeyValuePair<string, object?>> extra = [new(stateKey, "v"), new(secondKey, "w"), new("{OriginalFormat}", "custom")];
        logger.Log(LogLevel.Information, default, templated, null, (_, _) => "x v y");
        logger.Log(LogLevel.Information, default, extra, null, (_, _) => "custom");
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(holeName, text, StringComparison.Ordinal);
        Assert.DoesNotContain(stateKey, text, StringComparison.Ordinal);
        Assert.DoesNotContain(secondKey, text, StringComparison.Ordinal);
        var entries = _logs.Entries();
        Assert.Equal(2, entries.Count);
        // Kane R6 on PR #135: a redacted hole name takes every value of the entry with it.
        Assert.Equal("x *** y", entries[0].GetProperty("message").GetString());
        Assert.Equal("x {***} y", entries[0].GetProperty("template").GetString());
        Assert.Equal(["***"], entries[0].GetProperty("properties").EnumerateObject().Select(property => property.Name));

        // Two names that redact alike are both written, under distinct keys.
        Assert.Equal(["***", "***#2"], entries[1].GetProperty("properties").EnumerateObject().Select(property => property.Name));
        Assert.All(entries[1].GetProperty("properties").EnumerateObject(), property => Assert.Equal("***", property.Value.GetString()));
        Assert.Equal("custom", entries[1].GetProperty("message").GetString());
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData(LogLevel.Information)]
    [InlineData(LogLevel.Trace)]
    public void Nfr10OnlyScalarPropertyValuesAreWritten(LogLevel level)
    {
        var listSecret = Sentinel("list");
        var objectSecret = Sentinel("object");
        var lazySecret = Sentinel("lazy");
        var nestedSecret = Sentinel("nested");
        var argumentSecret = Sentinel("argument");
        var provider = _logs.Provider(new LogLevelSwitch(LogLevel.Trace));
        var logger = LoggerFor.Create(provider);
        var id = Guid.NewGuid();
        var when = new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

        logger.Log(
            level,
            "{Items} {Options} {Lazy} {Nested} {Arguments}",
            new List<string> { listSecret },
            new Holder(objectSecret),
            Yield(lazySecret),
            new object[] { new Dictionary<string, object?> { ["inner"] = nestedSecret } },
            new[] { "--model", argumentSecret });
        logger.Log(level, "{Id} {When} {Took} {Level} {Count} {Name}", id, when, TimeSpan.FromSeconds(90), LogLevel.Warning, 3, "bob");
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(listSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(objectSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(lazySecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(nestedSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain(argumentSecret, text, StringComparison.Ordinal);
        Assert.DoesNotContain("inner", text, StringComparison.Ordinal);
        var entries = _logs.Entries();
        Assert.Equal(2, entries.Count);
        Assert.Equal(
            "[1 entries omitted] [value omitted] [value omitted] [1 entries omitted] [2 entries omitted]",
            entries[0].GetProperty("message").GetString());
        var omitted = entries[0].GetProperty("properties");
        Assert.Equal("[1 entries omitted]", omitted.GetProperty("Items").GetString());
        Assert.Equal("[value omitted]", omitted.GetProperty("Options").GetString());
        Assert.Equal("[value omitted]", omitted.GetProperty("Lazy").GetString());
        Assert.Equal("[1 entries omitted]", omitted.GetProperty("Nested").GetString());
        Assert.Equal("[2 entries omitted]", omitted.GetProperty("Arguments").GetString());

        // Positive control: scalars are written.
        var scalars = entries[1].GetProperty("properties");
        Assert.Equal(id.ToString(), scalars.GetProperty("Id").GetString());
        Assert.Equal(when.ToString(null, System.Globalization.CultureInfo.InvariantCulture), scalars.GetProperty("When").GetString());
        Assert.Equal("00:01:30", scalars.GetProperty("Took").GetString());
        Assert.Equal("Warning", scalars.GetProperty("Level").GetString());
        Assert.Equal(3, scalars.GetProperty("Count").GetInt32());
        Assert.Equal("bob", scalars.GetProperty("Name").GetString());
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData(false)]
    [InlineData(true)]
    public void Sec13UntemplatedNameValueListIsWithheld(bool asArray)
    {
        var plainValue = Sentinel("listValue");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);
        var pairs = new List<KeyValuePair<string, object?>> { new("MY_VAR", plainValue), new("HOME", "/Users/sentinel-home") };
        IReadOnlyList<KeyValuePair<string, object?>> state = asArray ? pairs.ToArray() : pairs;

        // Bishop on PR #135 at 75d3f951: a List or array of pairs with no template is an env dump.
        logger.Log(
            LogLevel.Information,
            default,
            state,
            null,
            (values, _) => string.Join(",", values.Select(pair => "[" + pair.Key + ", " + pair.Value + "]")));
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(plainValue, text, StringComparison.Ordinal);
        Assert.DoesNotContain("MY_VAR", text, StringComparison.Ordinal);
        Assert.DoesNotContain("sentinel-home", text, StringComparison.Ordinal);
        var entry = Assert.Single(_logs.Entries());
        Assert.Equal("[formatted message withheld]", entry.GetProperty("message").GetString());
        Assert.False(entry.TryGetProperty("properties", out _));
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13StateRenderedThroughToStringIsWithheld()
    {
        var user = Sentinel("recordUser");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);
        var state = new SignIn(user, "correct horse battery");

        // Bishop on PR #135 at 75d3f951: the formatter is state.ToString(), the record's own rendering.
        logger.Log(LogLevel.Information, default, state, null, (value, _) => value.ToString());
        logger.Log(LogLevel.Information, default, "plain string state", null, (value, _) => value);
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(user, text, StringComparison.Ordinal);
        Assert.DoesNotContain("horse", text, StringComparison.Ordinal);
        Assert.DoesNotContain("battery", text, StringComparison.Ordinal);
        Assert.DoesNotContain("plain string state", text, StringComparison.Ordinal);
        var entries = _logs.Entries();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, entry =>
        {
            Assert.Equal("[formatted message withheld]", entry.GetProperty("message").GetString());
            Assert.False(entry.TryGetProperty("properties", out _));
        });
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13ScalarNonStringOriginalFormatIsWithheld()
    {
        var plainValue = Sentinel("scalarFormatValue");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);
        IReadOnlyList<KeyValuePair<string, object?>> state = [new("{OriginalFormat}", 42), new("Value", plainValue)];

        // Kane A1 on PR #135 at 75d3f95: an int {OriginalFormat} is no template.
        logger.Log(LogLevel.Information, default, state, null, (_, _) => $"42 {plainValue}");
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(plainValue, text, StringComparison.Ordinal);
        var entry = Assert.Single(_logs.Entries());
        Assert.Equal("[formatted message withheld]", entry.GetProperty("message").GetString());
        Assert.False(entry.TryGetProperty("properties", out _));
        Assert.False(entry.TryGetProperty("template", out _));
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13RedactedExceptionTextMasksEveryValueOfTheEntry()
    {
        var input = Sentinel("loginInput");
        var argument = Sentinel("innerArg");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);
        var inner = new InvalidOperationException("outer", new ArgumentException("GITHUB_TOKEN=" + argument));

        // Kane R6 (a) and (b) on PR #135 at 75d3f95: the redactor found the secret in the exception only.
        logger.LogError(new InvalidOperationException("password=" + input), "Login failed for {Input}", input);
        logger.LogError(inner, "Call failed with {Arg} and {Model}", argument, "gpt-5");
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(input, text, StringComparison.Ordinal);
        Assert.DoesNotContain(argument, text, StringComparison.Ordinal);
        var entries = _logs.Entries();
        Assert.Equal(2, entries.Count);
        Assert.Equal("Login failed for ***", entries[0].GetProperty("message").GetString());
        Assert.Equal("***", entries[0].GetProperty("properties").GetProperty("Input").GetString());
        Assert.Contains("password=***", entries[0].GetProperty("exception").GetString(), StringComparison.Ordinal);
        Assert.Equal("Call failed with *** and ***", entries[1].GetProperty("message").GetString());
        Assert.Equal("***", entries[1].GetProperty("properties").GetProperty("Arg").GetString());
        Assert.Equal("***", entries[1].GetProperty("properties").GetProperty("Model").GetString());
        Assert.Contains("GITHUB_TOKEN=***", entries[1].GetProperty("exception").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void Sec13RedactedPropertyOrHoleNameMasksEveryValueOfTheEntry()
    {
        var tokenName = "ghp_" + Guid.NewGuid().ToString("N") + "mnop";
        var holeName = "ghp_" + Guid.NewGuid().ToString("N") + "qrst";
        var userValue = Sentinel("userValue");
        var nameValue = Sentinel("tokenNamedValue");
        var holeValue = Sentinel("tokenHoleValue");
        var provider = _logs.Provider();
        var logger = LoggerFor.Create(provider);

        // Kane R6 (c) and (d) on PR #135 at 75d3f95: a token-shaped property name and hole name.
        IReadOnlyList<KeyValuePair<string, object?>> named =
            [new("User", userValue), new(tokenName, nameValue), new("{OriginalFormat}", "User {User}")];
        IReadOnlyList<KeyValuePair<string, object?>> hole =
            [new(holeName, holeValue), new("{OriginalFormat}", "Value {" + holeName + "}")];
        logger.Log(LogLevel.Information, default, named, null, (_, _) => $"User {userValue}");
        logger.Log(LogLevel.Information, default, hole, null, (_, _) => $"Value {holeValue}");
        provider.Dispose();

        var text = _logs.AllText();
        Assert.DoesNotContain(tokenName, text, StringComparison.Ordinal);
        Assert.DoesNotContain(holeName, text, StringComparison.Ordinal);
        Assert.DoesNotContain(userValue, text, StringComparison.Ordinal);
        Assert.DoesNotContain(nameValue, text, StringComparison.Ordinal);
        Assert.DoesNotContain(holeValue, text, StringComparison.Ordinal);
        var entries = _logs.Entries();
        Assert.Equal(2, entries.Count);
        Assert.Equal("User ***", entries[0].GetProperty("message").GetString());
        Assert.All(entries[0].GetProperty("properties").EnumerateObject(), property => Assert.Equal("***", property.Value.GetString()));
        Assert.Equal("Value ***", entries[1].GetProperty("message").GetString());
        Assert.Equal("Value {***}", entries[1].GetProperty("template").GetString());
        Assert.All(entries[1].GetProperty("properties").EnumerateObject(), property => Assert.Equal("***", property.Value.GetString()));
    }

    private static IEnumerable<string> Yield(string value)
    {
        yield return value;
    }

    private sealed record Holder(string Value);

    private sealed record SignIn(string User, string Password);
}
