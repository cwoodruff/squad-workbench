using System.Collections;
using Workbench.Core.Processes;
using Workbench.Core.Runtime.Copilot;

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

    public static TheoryData<string, bool> LoaderVariables => new()
    {
        { "NODE_OPTIONS", false }, { "NODE_OPTIONS", true }, { "node_options", true }, { "Node_Options", false },
        { "NODE_PATH", false }, { "NODE_PATH", true }, { "NODE_EXTRA_CA_CERTS", false }, { "node_extra_ca_certs", true },
        { "LD_PRELOAD", false }, { "DYLD_INSERT_LIBRARIES", false }, { "DYLD_LIBRARY_PATH", false }, { "dyld_framework_path", true },
    };

    /// <summary>
    /// Bishop R1 on #223: a loader variable with a relative value (<c>NODE_OPTIONS=--require ./evil.js</c>)
    /// would resolve against the project, the child's working directory, so it never reaches the child.
    /// Names compare ignoring case, as on Windows.
    /// </summary>
    [Theory]
    [MemberData(nameof(LoaderVariables))]
    [Trait("Security", "SEC-04")]
    public void LoaderVariablesAreDropped(string name, bool windows)
    {
        var reduced = ChildEnvironment.Reduce(new Hashtable { [name] = "--require ./evil.js", ["HOME"] = "/home/u" }, windows);

        Assert.False(reduced.ContainsKey(name), $"{name} reached the child.");
        Assert.Equal("/home/u", reduced["HOME"]);
    }

    /// <summary>
    /// ChildEnvironment mirrors ADR-0004's launch-guard list instead of reading it, so this pins the
    /// two together: every name Workbench refuses for the Copilot runtime is also kept from squad.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-04")]
    public void EveryNameTheLaunchGuardRefusesIsDropped()
    {
        Assert.All(LaunchGuard.RefusedEnvironmentNames, name => Assert.True(ChildEnvironment.IsDropped(name), $"{name} is refused by LaunchGuard but would reach squad."));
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
        var reduced = ChildEnvironment.Reduce(new Hashtable { ["Path"] = @".;C:\tools\bin;bin" }, windows: true);

        Assert.Equal(@"C:\tools\bin", reduced["PATH"]);
        Assert.Equal(@"C:\tools\bin", reduced["Path"]);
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

    public static TheoryData<string, bool, bool> QualificationRules => new()
    {
        { @"C:\tools\bin", true, true }, { "C:/tools/bin", true, true }, { @"\\server\share\bin", true, true }, { @"\\?\C:\bin", true, true },
        { @"C:bin", true, false }, { @"\bin", true, false }, { "/usr/bin", true, false }, { "bin", true, false }, { "1:\\bin", true, false },
        { "/usr/bin", false, true }, { "/", false, true }, { @"C:\tools\bin", false, false }, { @"\\server\share", false, false }, { "./bin", false, false },
    };

    /// <summary>
    /// Kane 1 and Bishop R2 on #223: the <c>windows</c> flag picks the qualification rule as well as
    /// the separator and name comparison, whatever system runs the test, so <c>Reduce(env, windows: false)</c>
    /// is the macOS and Linux reduction on a Windows host too.
    /// </summary>
    [Theory]
    [MemberData(nameof(QualificationRules))]
    [Trait("Security", "SEC-04")]
    public void TheWindowsFlagPicksThePathQualificationRule(string entry, bool windows, bool expected)
    {
        Assert.Equal(expected, ChildEnvironment.IsAbsoluteEntry(entry, windows));
    }

    public static TheoryData<string> HostSamples =>
    [
        "/usr/bin", "/", "C:\\tools", "C:/tools", "C:tools", "\\tools", "\\\\server\\share", "\\\\?\\C:\\x", "\\??\\C:\\x", "//server/share", "bin", ".", "./bin", "~/bin",
    ];

    /// <summary>On the system running the test, the rule is the one <see cref="Path.IsPathFullyQualified(string)"/> applies there.</summary>
    [Theory]
    [MemberData(nameof(HostSamples))]
    public void OnThisSystemTheRuleMatchesIsPathFullyQualified(string entry)
    {
        Assert.Equal(Path.IsPathFullyQualified(entry), ChildEnvironment.IsAbsoluteEntry(entry));
    }

    [Fact]
    public void ANameOnlyDifferingInCaseFromPathIsNotPathOnMacOSAndLinux()
    {
        var reduced = ChildEnvironment.Reduce(new Hashtable { ["PATH"] = "/usr/bin", ["Path"] = "keep:as:is" }, windows: false);

        Assert.Equal("/usr/bin", reduced["PATH"]);
        Assert.Equal("keep:as:is", reduced["Path"]);
    }
}
