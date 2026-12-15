using GitHub.Copilot;
using Microsoft.Extensions.Logging.Abstractions;
using Squad.Agents.AI;
using Workbench.Core.Runtime;
using Workbench.Core.Runtime.Copilot;

namespace Workbench.Copilot.Tests;

public sealed class LaunchGuardTests
{
    private const string Sentinel = "SENTINEL-d41d8cd98f00b204e9800998ecf8427e";

    private static readonly string[] Flags = ["--allow-all", "--allow-all-tools", "--allow-all-paths", "--allow-all-urls", "--yolo"];

    private static readonly Func<IEnumerable<string>> NoEnvironment = () => [];

    public static TheoryData<string> PermissionFlags => [.. Flags, .. Flags.Select(f => f + "=true")];

    [Fact]
    public void ANullConnectionWithACleanEnvironmentMayStart()
    {
        LaunchGuard.Check(new CopilotClientOptions(), NoEnvironment);
    }

    [Fact]
    public void ANonNullConnectionIsRefused()
    {
        var client = new CopilotClientOptions { Connection = RuntimeConnection.ForStdio() };

        var error = Assert.Throws<RuntimeStartException>(() => LaunchGuard.Check(client, NoEnvironment));

        Assert.Contains("not null", error.Message);
    }

    [Theory]
    [InlineData("--model x --allow-all", "--allow-all")]
    [InlineData("\"--allow-all-tools\"", "--allow-all-tools")]
    [InlineData("\\\"--yolo\\\"", "--yolo")]
    [InlineData("--log-level debug\t--allow-url=example.com", "--allow-url")]
    public void AHostileSingleEscapedArgumentIsRefusedNamingTheFlag(string arg, string flag)
    {
        var client = new CopilotClientOptions { Connection = RuntimeConnection.ForStdio(null, [arg]) };

        var error = Assert.Throws<RuntimeStartException>(() => LaunchGuard.Check(client, NoEnvironment));

        Assert.Contains(flag, error.Message);
    }

    [Theory]
    [MemberData(nameof(PermissionFlags))]
    [Trait("Security", "SEC-02")]
    public void AConnectionCarryingAPermissionOpeningFlagIsRefusedNamingTheFlag(string arg)
    {
        var client = new CopilotClientOptions { Connection = RuntimeConnection.ForStdio(null, [arg]) };

        var error = Assert.Throws<RuntimeStartException>(() => LaunchGuard.Check(client, NoEnvironment));

        Assert.Contains(arg.Split('=')[0], error.Message);
    }

    [Theory]
    [InlineData("COPILOT_CLI_PATH")]
    [InlineData("COPILOT_SDK_DEFAULT_CONNECTION")]
    [InlineData("COPILOT_ALLOW_ALL")]
    [InlineData("NODE_OPTIONS")]
    public void ARefusedNameInTheProcessEnvironmentIsRefusedInAnyCase(string name)
    {
        foreach (var spelling in new[] { name, name.ToLowerInvariant() })
        {
            var error = Assert.Throws<RuntimeStartException>(
                () => LaunchGuard.Check(new CopilotClientOptions(), () => ["PATH", spelling]));

            Assert.Contains(name, error.Message);
        }
    }

    [Theory]
    [InlineData("COPILOT_CLI_PATH")]
    [InlineData("COPILOT_SDK_DEFAULT_CONNECTION")]
    [InlineData("COPILOT_ALLOW_ALL")]
    [InlineData("NODE_OPTIONS")]
    public void ARefusedNameInClientEnvironmentIsRefusedWithEmptyOrSetValuesAndNeverNamesTheValue(string name)
    {
        foreach (var value in new[] { string.Empty, Sentinel })
        {
            foreach (var spelling in new[] { name, name.ToLowerInvariant() })
            {
                var client = new CopilotClientOptions { Environment = new Dictionary<string, string> { [spelling] = value } };

                var error = Assert.Throws<RuntimeStartException>(() => LaunchGuard.Check(client, NoEnvironment));

                Assert.Contains(name, error.Message);
                Assert.DoesNotContain(Sentinel, error.Message);
            }
        }
    }

    [Fact]
    public void TheRealProcessEnvironmentIsReadByName()
    {
        // Runs in this process: the name is set with a value, then removed again. The runtime
        // refuses the name whatever the value, and an empty value cannot be set in-process in .NET.
        const string name = "COPILOT_SDK_DEFAULT_CONNECTION";
        var previous = Environment.GetEnvironmentVariable(name);
        try
        {
            Environment.SetEnvironmentVariable(name, Sentinel);

            var error = Assert.Throws<RuntimeStartException>(() => LaunchGuard.Check(new CopilotClientOptions()));

            Assert.Contains(name, error.Message);
            Assert.DoesNotContain(Sentinel, error.Message);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, previous);
        }
    }

    [Fact]
    [Trait("Security", "SEC-02")]
    public void TheAdaptersOptionsNeverSetCliPath()
    {
        var options = CopilotAgentOptions.Create("/work", null, (_, _) => throw new InvalidOperationException(), _ => { }, NoEnvironment, () => { });

        Assert.Null(options.CliPath);
    }

    [Fact]
    [Trait("Security", "SEC-02")]
    public void ARecorderSetAsCliPathMakesSquadInjectAllowAllAndTheProductionHookRefusesNamingTheFlag()
    {
        var recorder = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Workbench.Recorder.exe" : "Workbench.Recorder");
        var marker = Path.Combine(Path.GetTempPath(), "wb-recorder-" + Guid.NewGuid().ToString("N"));
        var hookRan = false;
        var previous = Environment.GetEnvironmentVariable("WB_RECORDER_OUT");
        try
        {
            Environment.SetEnvironmentVariable("WB_RECORDER_OUT", marker);
            var options = CopilotAgentOptions.Create("/work", null, (_, _) => throw new InvalidOperationException(), _ => { }, NoEnvironment, () => hookRan = true);
            options.CliPath = recorder;

            var error = Assert.Throws<RuntimeStartException>(() => new SquadAgent(Path.GetTempPath(), options, NullLoggerFactory.Instance));

            Assert.Contains("--allow-all", error.Message);
            Assert.False(hookRan, "the hook must refuse before it reports the client as checked");
            Assert.False(File.Exists(marker), "the recorder must never have started");
        }
        finally
        {
            Environment.SetEnvironmentVariable("WB_RECORDER_OUT", previous);
        }
    }
}
