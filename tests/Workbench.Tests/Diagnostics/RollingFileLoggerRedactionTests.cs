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
        Assert.Equal("key *** model gpt-5", entry.GetProperty("message").GetString());
        Assert.Equal(7, entry.GetProperty("eventId").GetInt32());
    }

    [Theory]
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
