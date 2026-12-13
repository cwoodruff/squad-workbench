using Workbench.Core.Sessions;

namespace Workbench.Tests.Fakes;

/// <summary>
/// WB-013 acceptance criterion "scenarios are data, not code copied between tests": every scenario
/// is a JSON file, the issue's six scenarios exist, and each file plays to the result it declares
/// while keeping the runtime contract.
/// </summary>
public sealed class ScenarioCatalogTests
{
    public static TheoryData<string> Scenarios => [.. ScenarioCatalog.Names];

    [Fact]
    public void TheIssueScenariosExistAsDataFiles()
    {
        string[] required = ["plain-completion", "one-approval", "concurrent-approvals", "awaiting-input", "failure", "hang"];

        Assert.All(required, name => Assert.True(
            File.Exists(Path.Combine(ScenarioCatalog.Directory, name + ".json")),
            $"Missing scenario file {name}.json in {ScenarioCatalog.Directory}"));
        Assert.Superset(required.ToHashSet(StringComparer.Ordinal), ScenarioCatalog.Names.ToHashSet(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void EveryScenarioFileLoadsAndDeclaresItsExpectedRun(string name)
    {
        var scenario = ScenarioCatalog.Load(name);

        Assert.NotNull(scenario.Expect);
        Assert.False(string.IsNullOrWhiteSpace(scenario.Description));
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public async Task EveryScenarioPlaysToItsDeclaredResult(string name)
    {
        var scenario = ScenarioCatalog.Load(name);
        var expect = scenario.Expect!;

        var result = await ScenarioDriver.RunAsync(scenario, TestContext.Current.CancellationToken);

        RuntimeEventAssert.FollowsContract(result.Events);
        RuntimeEventAssert.InOrder(result.Events, expect.Events);
        Assert.Equal(expect.States.Select(Enum.Parse<SessionStatus>), result.States);
        Assert.Equal(
            expect.Returned.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            result.Returned.Select(pair => KeyValuePair.Create(pair.Key, pair.Value.ToString())).OrderBy(pair => pair.Key, StringComparer.Ordinal));
        Assert.Equal(0, result.PendingAfterRun);
        Assert.True(result.ProcessesEnded, "The fake agent or its child is still running after the session ended.");
        Assert.Equal(scenario.AgentProcess ? 2 : 0, result.ProcessIds.Distinct().Count());
    }
}
