using System.Collections;
using Workbench.Core.Processes;

namespace Workbench.Tests.Processes;

/// <summary>
/// <see cref="ChildEnvironment.Reduce(IDictionary)"/>: the one environment every WB-049 child gets
/// (SEC-12), and the PATH rule that keeps a planted <c>node</c> from being found by
/// <c>#!/usr/bin/env node</c> (design review risk 1).
/// </summary>
public sealed class ChildEnvironmentTests
{
    private static readonly string Abs1 = OperatingSystem.IsWindows() ? @"C:\tools\bin" : "/opt/tools/bin";
    private static readonly string Abs2 = OperatingSystem.IsWindows() ? @"C:\Windows\System32" : "/usr/bin";

    public static TheoryData<string> TokenLikeNames =>
    [
        "GITHUB_TOKEN", "GH_TOKEN", "GH_HOST", "GITHUB_ACTIONS", "COPILOT_GITHUB_TOKEN", "COPILOT_AGENT", "copilot_model",
        "MY_SECRET", "DB_PASSWORD", "API_KEY", "ApiKey", "aws_secret_access_key", "NPM_AUTH", "npm_config__authToken",
        "github_token", "Github_Token", "SIGNING_KEY", "SSH_PASSPHRASE", "AZURE_CLIENT_CREDENTIAL",
    ];

    [Theory]
    [MemberData(nameof(TokenLikeNames))]
    [Trait("Security", "SEC-12")]
    public void TokenLikeAndGitHubVariablesAreDropped(string name)
    {
        var reduced = ChildEnvironment.Reduce(new Hashtable { [name] = "value", ["HOME"] = "/home/u" });

        Assert.DoesNotContain(name, reduced.Keys);
        Assert.Equal("/home/u", reduced["HOME"]);
    }

    [Fact]
    public void OrdinaryVariablesAreKeptWithTheirValues()
    {
        var reduced = ChildEnvironment.Reduce(new Hashtable
        {
            ["HOME"] = "/home/u",
            ["LANG"] = "en_US.UTF-8",
            ["DOTNET_ROOT"] = "/usr/share/dotnet",
            ["KEYBOARD"] = "us",
        });

        Assert.Equal("/home/u", reduced["HOME"]);
        Assert.Equal("en_US.UTF-8", reduced["LANG"]);
        Assert.Equal("/usr/share/dotnet", reduced["DOTNET_ROOT"]);
        Assert.Equal("us", reduced["KEYBOARD"]);
    }

    public static TheoryData<string> PlantablePathEntries => ["", ".", "./bin", "bin", "node_modules/.bin", "..", " ", "~/bin"];

    [Theory]
    [MemberData(nameof(PlantablePathEntries))]
    [Trait("Security", "SEC-04")]
    public void NonAbsolutePathEntriesAreDropped(string entry)
    {
        var separator = OperatingSystem.IsWindows() ? ";" : ":";
        var path = string.Join(separator, entry, Abs1, entry, Abs2, entry);

        var reduced = ChildEnvironment.Reduce(new Hashtable { ["PATH"] = path });

        Assert.Equal(Abs1 + separator + Abs2, reduced["PATH"]);
    }

    [Fact]
    public void OnWindowsPathMatchesWhateverItsCase()
    {
        var reduced = ChildEnvironment.Reduce(new Hashtable { ["Path"] = $".;{Abs1};bin" }, windows: true);

        // Abs1 is fully qualified on the system running the test, which is what IsPathFullyQualified checks.
        Assert.Equal(Abs1, reduced["PATH"]);
        Assert.Equal(Abs1, reduced["Path"]);
        Assert.Single(reduced);
    }

    [Fact]
    public void OnMacOSAndLinuxNoAbsoluteEntryMeansTheSystemFallbackNotAnEmptyPath()
    {
        // An empty PATH can mean the current directory to execvp, so it is never passed on.
        Assert.Equal(ChildEnvironment.UnixFallbackPath, ChildEnvironment.Reduce(new Hashtable { ["PATH"] = ":.:bin" }, windows: false)["PATH"]);
        Assert.Equal(ChildEnvironment.UnixFallbackPath, ChildEnvironment.Reduce(new Hashtable { ["PATH"] = string.Empty }, windows: false)["PATH"]);
        Assert.Equal(ChildEnvironment.UnixFallbackPath, ChildEnvironment.Reduce(new Hashtable(), windows: false)["PATH"]);
    }

    [Fact]
    public void OnWindowsNoAbsoluteEntryLeavesPathOut()
    {
        var reduced = ChildEnvironment.Reduce(new Hashtable { ["PATH"] = ".;bin;", ["SystemRoot"] = @"C:\Windows" }, windows: true);

        Assert.False(reduced.ContainsKey("PATH"));
        Assert.Equal(@"C:\Windows", reduced["SystemRoot"]);
    }

    [Fact]
    public void ANameOnlyDifferingInCaseFromPathIsNotPathOnMacOSAndLinux()
    {
        var reduced = ChildEnvironment.Reduce(new Hashtable { ["PATH"] = "/usr/bin", ["Path"] = "keep:as:is" }, windows: false);

        Assert.Equal("/usr/bin", reduced["PATH"]);
        Assert.Equal("keep:as:is", reduced["Path"]);
    }
}
