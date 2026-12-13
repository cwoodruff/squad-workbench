using Workbench.Core.Diagnostics;

namespace Workbench.Tests.Diagnostics;

/// <summary>
/// NFR-10: the name matcher that decides which variables, arguments and properties hold a token,
/// secret, password or key. SEC-12 (WB-049) reuses it.
/// </summary>
public sealed class SecretNamesTests
{
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("GITHUB_TOKEN")]
    [InlineData("GH_TOKEN")]
    [InlineData("COPILOT_GITHUB_TOKEN")]
    [InlineData("githubToken")]
    [InlineData("GitHubToken")]
    [InlineData("githubtoken")]
    [InlineData("NPM_TOKEN")]
    [InlineData("NUGET_AUTH_TOKEN")]
    [InlineData("api-key")]
    [InlineData("API_KEY")]
    [InlineData("apiKey")]
    [InlineData("ApiKey")]
    [InlineData("apikey")]
    [InlineData("x-api-key")]
    [InlineData("OPENAI_API_KEY")]
    [InlineData("AWS_SECRET_ACCESS_KEY")]
    [InlineData("AWS_ACCESS_KEY_ID")]
    [InlineData("client_secret")]
    [InlineData("password")]
    [InlineData("DB_PASSWORD")]
    [InlineData("passwd")]
    [InlineData("pwd")]
    [InlineData("passphrase")]
    [InlineData("privateKey")]
    [InlineData("ssh-key")]
    [InlineData("Authorization")]
    [InlineData("Cookie")]
    [InlineData("PAT")]
    [InlineData("credentials")]
    [InlineData("ConnectionString")]
    public void SecretLookingNamesMatch(string name)
    {
        Assert.True(SecretNames.IsSecretName(name), name);
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("PATH")]
    [InlineData("HOME")]
    [InlineData("USER")]
    [InlineData("TERM")]
    [InlineData("LANG")]
    [InlineData("COPILOT_SDK_DEFAULT_CONNECTION")]
    [InlineData("keyboard")]
    [InlineData("monkey")]
    [InlineData("Author")]
    [InlineData("Model")]
    [InlineData("Agent")]
    [InlineData("SessionId")]
    [InlineData("WorkingDirectory")]
    [InlineData("Count")]
    [InlineData("Category")]
    [InlineData("")]
    [InlineData(null)]
    public void OrdinaryNamesDoNotMatch(string? name)
    {
        Assert.False(SecretNames.IsSecretName(name), name);
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void SegmentsSplitAtSeparatorsAndCaseChanges()
    {
        Assert.Equal(["git", "hub", "token"], SecretNames.Segments("GitHubToken"));
        Assert.Equal(["github", "token"], SecretNames.Segments("GITHUB_TOKEN"));
        Assert.Equal(["api", "key"], SecretNames.Segments("--api-key"));
    }
}
