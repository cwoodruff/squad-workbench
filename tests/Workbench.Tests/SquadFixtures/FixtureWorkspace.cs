using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Workbench.Core;
using Workbench.Core.Processes;
using Workbench.Core.Settings;
using Workbench.Core.SquadContext;
using Workbench.Tests.Settings;

namespace Workbench.Tests.SquadFixtures;

/// <summary>
/// A disposable folder that Squad fixtures are copied into, laid out as Squad wrote them, with an
/// outside folder of sentinel content beside it, and the product's services over it with the Squad
/// CLI scripted to print a health fixture.
/// </summary>
internal sealed class FixtureWorkspace : IDisposable
{
    /// <summary>Content outside every accepted root. No reader may ever return it.</summary>
    public const string Sentinel = "SENTINEL-OUTSIDE-FIXTURE-ROOT-5a9e";

    private readonly SettingsTestRoot _settings = new();

    public FixtureWorkspace()
    {
        Base = RealPath.Resolve(Directory.CreateTempSubdirectory("wb060-").FullName);
        Outside = Directory.CreateDirectory(Path.Combine(Base, "outside")).FullName;
        foreach (var name in new[] { "config.json", "team.md", "routing.md", "decisions.md", "squad.agent.md", "charter.md", "history.md" })
        {
            File.WriteAllText(Path.Combine(Outside, name), Sentinel);
        }
    }

    public string Base { get; }

    public string Outside { get; }

    /// <summary>Creates <c>&lt;Base&gt;/&lt;name&gt;</c> and returns it.</summary>
    public string Folder(string name) => Directory.CreateDirectory(Path.Combine(Base, name)).FullName;

    /// <summary>Copies fixture <paramref name="fixture"/> to <paramref name="segments"/> under <paramref name="folder"/>.</summary>
    public static string Copy(string fixture, string folder, params string[] segments)
    {
        var target = Path.Combine([folder, .. segments]);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(SquadFixtureSet.PathOf(fixture), target, overwrite: true);
        return target;
    }

    /// <summary>Writes <paramref name="content"/> to <paramref name="segments"/> under <paramref name="folder"/>.</summary>
    public static string Write(string folder, string content, params string[] segments)
    {
        var target = Path.Combine([folder, .. segments]);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, content);
        return target;
    }

    /// <summary>
    /// A cast Copilot project from the Squad 2.0.0 fixtures: the agent file, <c>team.md</c>,
    /// <c>routing.md</c> and the given <c>config.json</c>.
    /// </summary>
    public string CopilotProject(string name, string agentFile = "capabilities/complete.squad.agent.md", string config = "config/models.json")
    {
        var project = Folder(name);
        Copy(agentFile, project, ".github", "agents", "squad.agent.md");
        Copy("roster/team.md", project, ".squad", "team.md");
        Copy("roster/routing.md", project, ".squad", "routing.md");
        Copy(config, project, ".squad", "config.json");
        return project;
    }

    /// <summary>
    /// The linked layout from the Squad 2.0.0 fixtures: <c>team/</c> with its config and roster, and
    /// <c>project/</c> with its config (<c>teamRoot: "../team"</c>) and agent file. Returns the project.
    /// </summary>
    public (string Project, string Team) LinkedLayout()
    {
        var project = Folder("project");
        var team = Folder("team");
        Copy("linked/project/.squad/config.json", project, ".squad", "config.json");
        Copy("linked/project/.github/agents/squad.agent.md", project, ".github", "agents", "squad.agent.md");
        Copy("linked/team/.squad/config.json", team, ".squad", "config.json");
        Copy("linked/team/.squad/team.md", team, ".squad", "team.md");
        return (project, team);
    }

    public static SquadRoot RootOf(string project) =>
        SquadRoot.ForLocalProject(new ProjectInfo(project, null, Core.Sessions.ProjectKind.Squad, project));

    public static ProjectInfo ProjectOf(string project) => new(project, null, Core.Sessions.ProjectKind.Squad, project);

    /// <summary>
    /// A health fixture as Squad would print it here: every <c>/workspace/&lt;variant&gt;/&lt;folder&gt;</c>
    /// placeholder replaced by the folder of that name under <see cref="Base"/>.
    /// </summary>
    public byte[] HealthOutput(string fixture)
    {
        var text = SquadFixtureSet.Text(fixture);
        foreach (var variant in new[] { "copilot", "plain", "orphan", "two-layer", "linked" })
        {
            foreach (var folder in new[] { "project", "team" })
            {
                text = text.Replace($"/workspace/{variant}/{folder}", JsonEncodedText.Encode(Path.Combine(Base, folder)).ToString(), StringComparison.Ordinal);
            }
        }

        return Encoding.UTF8.GetBytes(text);
    }

    /// <summary>
    /// The product's services, as the app composes them, with the user's settings in a test folder
    /// and the Squad CLI scripted. <paramref name="health"/> null means the Squad CLI is not installed.
    /// </summary>
    public async Task<ServiceProvider> ProductAsync(ProcessRunResult? health, bool follow, CancellationToken ct)
    {
        if (follow)
        {
            _settings.WriteSettingsFile("""{ "followExternalSquadState": true }""");
        }

        var services = new ServiceCollection();
        services.AddSingleton<IUserDirectories>(_settings.Directories);
        services.AddSingleton<ISquadCliRunner>(new ScriptedCli(health));
        services.AddWorkbenchCore();
        var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<ISettingsStore>().LoadAsync(ct);
        Assert.Equal(follow, provider.GetRequiredService<ISettingsStore>().Current.FollowExternalSquadState);
        return provider;
    }

    /// <summary>The CLI exiting with <paramref name="exitCode"/> after printing <paramref name="stdout"/>.</summary>
    public static ProcessRunResult Exited(int exitCode, byte[] stdout) => new(ProcessOutcome.Exited, exitCode, stdout, string.Empty, null);

    public void Dispose()
    {
        _settings.Dispose();
        try
        {
            Directory.Delete(Base, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the system cleans its temp folder eventually.
        }
        catch (UnauthorizedAccessException)
        {
            // As above.
        }
    }

    /// <summary>Answers <c>--version</c> with 2.0.0 and anything else with the health result; null is "not installed".</summary>
    private sealed class ScriptedCli(ProcessRunResult? health) : ISquadCliRunner
    {
        public Task<ProcessRunResult> RunAsync(IReadOnlyList<string> arguments, string workingDirectory, CancellationToken cancellationToken)
        {
            if (health is null)
            {
                return Task.FromResult(ProcessRunResult.NotStarted(ProcessOutcome.NotFound, "squad was not found."));
            }

            return Task.FromResult(arguments is ["--version"]
                ? Exited(0, Encoding.UTF8.GetBytes("2.0.0\n"))
                : health);
        }
    }
}
