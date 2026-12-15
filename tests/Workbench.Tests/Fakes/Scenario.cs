using System.Text.Json;
using System.Text.Json.Serialization;
using Workbench.Core.Runtime;

namespace Workbench.Tests.Fakes;

/// <summary>
/// A scripted runtime session for <see cref="FakeSessionRuntime"/> (WB-013). Scenarios are data:
/// one JSON file each under <c>Fakes/Scenarios</c>, loaded by <see cref="ScenarioCatalog"/>, so
/// tests share one script instead of copying events between them.
/// </summary>
/// <remarks>
/// <see cref="Run"/> and <see cref="Expect"/> are optional. When present they say how a test
/// plays the human (decisions, input, when to stop) and what the run must produce; the catalog
/// test plays every scenario that way. Other tests load a scenario and play the human themselves.
/// </remarks>
internal sealed record Scenario
{
    public required string Name { get; init; }

    public string? Description { get; init; }

    /// <summary>
    /// Start the fake agent executable (and through it one child process) with the session, so
    /// <see cref="IRuntimeSession.ProcessIds"/> holds real process ids and a stop ends a real tree.
    /// </summary>
    public bool AgentProcess { get; init; }

    public required IReadOnlyList<ScenarioStep> Steps { get; init; }

    public ScenarioRun? Run { get; init; }

    public ScenarioExpectation? Expect { get; init; }
}

/// <summary>What a scenario step does.</summary>
internal enum StepKind
{
    /// <summary>Yields a <see cref="SessionNotice"/>.</summary>
    Notice,

    /// <summary>Yields an <see cref="AssistantText"/>.</summary>
    Text,

    /// <summary>Yields a <see cref="ToolCallStarted"/>.</summary>
    ToolStarted,

    /// <summary>
    /// Yields a <see cref="ToolCallFinished"/>. With <see cref="ScenarioStep.Approval"/> it first
    /// waits for that request, and the call succeeds only when the runtime was told allow.
    /// </summary>
    ToolFinished,

    /// <summary>Yields a <see cref="MemberDispatchStarted"/>.</summary>
    DispatchStarted,

    /// <summary>Yields a <see cref="MemberDispatchFinished"/>.</summary>
    DispatchFinished,

    /// <summary>
    /// Raises a permission request through the adapter contract: the broker's
    /// <c>RequestAsync</c>, then <see cref="PermissionRequested"/>, then the wait, then
    /// <see cref="PermissionResolved"/>. With <see cref="ScenarioStep.Wait"/> false the script goes
    /// on while the request is pending, so several can be pending at once.
    /// </summary>
    Permission,

    /// <summary>Waits until every permission request raised so far has been resolved.</summary>
    AwaitApprovals,

    /// <summary>Yields <see cref="AwaitingInput"/>, then waits for <c>SendAsync</c>.</summary>
    AwaitInput,

    /// <summary>Ends the session with <see cref="SessionCompleted"/>. Must be the last step.</summary>
    Complete,

    /// <summary>Ends the session with <see cref="SessionFailed"/>. Must be the last step.</summary>
    Fail,

    /// <summary>Never yields again and never ends by itself: only a stop ends it. Must be the last step.</summary>
    Hang,
}

/// <summary>
/// One step. Which fields apply depends on <see cref="Do"/>; <see cref="ScenarioCatalog"/>
/// rejects a step that lacks what its kind needs.
/// </summary>
internal sealed record ScenarioStep
{
    public required StepKind Do { get; init; }

    /// <summary>
    /// How long the runtime waits before this step, on the runtime's <see cref="TimeProvider"/>.
    /// Tests use <see cref="ManualTimeProvider"/>, so nothing really sleeps.
    /// </summary>
    public int DelayMs { get; init; }

    /// <summary>The member whose dispatch produced the event, or null.</summary>
    public ScenarioMember? Member { get; init; }

    public string? MessageId { get; init; }

    public string? Text { get; init; }

    public bool Final { get; init; } = true;

    public string? ToolCallId { get; init; }

    public string? ToolName { get; init; }

    public string? Arguments { get; init; }

    public bool Succeeded { get; init; } = true;

    public string? Result { get; init; }

    /// <summary>
    /// For <see cref="StepKind.Permission"/>: the script's label for the request, which tests use
    /// to find its <c>ApprovalId</c>. For <see cref="StepKind.ToolFinished"/>: the label of the
    /// request whose outcome decides whether the call succeeded.
    /// </summary>
    public string? Approval { get; init; }

    /// <summary>The permission kind as the runtime names it, for example <c>shell</c>.</summary>
    public string? Kind { get; init; }

    public string? Title { get; init; }

    public string? Command { get; init; }

    public IReadOnlyList<string>? Paths { get; init; }

    public IReadOnlyList<string>? Urls { get; init; }

    public bool Wait { get; init; } = true;

    public ScenarioMember? Dispatched { get; init; }

    public string? Description { get; init; }

    public MemberDispatchOutcome Outcome { get; init; }

    public string? Error { get; init; }

    public SessionNoticeKind Notice { get; init; }

    public string? Detail { get; init; }

    public string? Reason { get; init; }
}

internal sealed record ScenarioMember(string AgentId, string? Name)
{
    public RuntimeMember ToRuntimeMember() => new(AgentId, Name);
}

/// <summary>How a test plays the human for a scenario.</summary>
internal sealed record ScenarioRun
{
    /// <summary>
    /// Decisions, made one at a time in this order: each one only once its request is pending and
    /// the previous decision's <see cref="PermissionResolved"/> has arrived. A request with no
    /// decision stays pending until the session ends.
    /// </summary>
    public IReadOnlyList<ScenarioDecision> Decisions { get; init; } = [];

    /// <summary>The first decision waits until this many requests are pending at once.</summary>
    public int DecideWhenPending { get; init; } = 1;

    /// <summary>Text sent, in order, each time the session awaits input.</summary>
    public IReadOnlyList<string> Inputs { get; init; } = [];

    /// <summary>Stop the session once this many events have arrived, or null to let it end.</summary>
    public int? StopAfterEvents { get; init; }
}

internal sealed record ScenarioDecision(string Approval, HumanDecision Decision);

internal enum HumanDecision
{
    Deny,
    Allow,

    /// <summary>Not a human decision: the request expires, as the deny-after timeout would.</summary>
    Expire,
}

/// <summary>What a run of a scenario with its <see cref="ScenarioRun"/> must produce.</summary>
internal sealed record ScenarioExpectation
{
    /// <summary>Every event in order, as <see cref="RuntimeEventAssert.Describe"/> names it.</summary>
    public required IReadOnlyList<string> Events { get; init; }

    /// <summary>The session states the run passes through, the first being Running.</summary>
    public required IReadOnlyList<string> States { get; init; }

    /// <summary>What the runtime was told for each request, by label: AllowOnce or Deny.</summary>
    public IReadOnlyDictionary<string, string> Returned { get; init; } = new Dictionary<string, string>();
}

/// <summary>Loads and validates the scenario files copied next to the test assembly.</summary>
internal static class ScenarioCatalog
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    public static string Directory => Path.Combine(AppContext.BaseDirectory, "Fakes", "Scenarios");

    /// <summary>The names of every scenario file, sorted.</summary>
    public static IReadOnlyList<string> Names =>
        [.. System.IO.Directory.EnumerateFiles(Directory, "*.json")
            .Select(path => Path.GetFileNameWithoutExtension(path))
            .Order(StringComparer.Ordinal)];

    public static Scenario Load(string name)
    {
        var path = Path.Combine(Directory, name + ".json");
        var scenario = Parse(File.ReadAllText(path));
        if (!string.Equals(scenario.Name, name, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"{path}: name '{scenario.Name}' does not match the file name.");
        }

        return scenario;
    }

    /// <summary>Parses and validates one scenario. Throws <see cref="InvalidDataException"/> naming the fault.</summary>
    public static Scenario Parse(string json)
    {
        Scenario? scenario;
        try
        {
            scenario = JsonSerializer.Deserialize<Scenario>(json, Options);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The scenario is not valid JSON for the scenario schema: " + exception.Message, exception);
        }

        if (scenario is null)
        {
            throw new InvalidDataException("The scenario is empty.");
        }

        Validate(scenario);
        return scenario;
    }

    private static void Validate(Scenario scenario)
    {
        var faults = new List<string>();
        var approvals = new HashSet<string>(StringComparer.Ordinal);
        var openTools = new HashSet<string>(StringComparer.Ordinal);
        var openDispatches = new HashSet<string>(StringComparer.Ordinal);
        var messages = new HashSet<string>(StringComparer.Ordinal);

        if (scenario.Steps.Count == 0)
        {
            faults.Add("it has no steps");
        }

        for (var index = 0; index < scenario.Steps.Count; index++)
        {
            var step = scenario.Steps[index];
            var at = $"step {index + 1} ({step.Do})";
            var last = index == scenario.Steps.Count - 1;

            if (step.DelayMs < 0)
            {
                faults.Add($"{at}: delayMs is negative");
            }

            switch (step.Do)
            {
                case StepKind.Text:
                    Require(step.MessageId, "messageId");
                    Require(step.Text, "text");
                    if (step.MessageId is not null && step.Final && !messages.Add(step.MessageId))
                    {
                        faults.Add($"{at}: message {step.MessageId} already has its final text");
                    }

                    break;
                case StepKind.ToolStarted:
                    Require(step.ToolCallId, "toolCallId");
                    Require(step.ToolName, "toolName");
                    if (step.ToolCallId is not null && !openTools.Add(step.ToolCallId))
                    {
                        faults.Add($"{at}: tool call {step.ToolCallId} is already open");
                    }

                    break;
                case StepKind.ToolFinished:
                    Require(step.ToolCallId, "toolCallId");
                    if (step.ToolCallId is not null && !openTools.Remove(step.ToolCallId))
                    {
                        faults.Add($"{at}: tool call {step.ToolCallId} finishes before it starts");
                    }

                    if (step.Approval is not null && !approvals.Contains(step.Approval))
                    {
                        faults.Add($"{at}: approval {step.Approval} is not raised before this step");
                    }

                    break;
                case StepKind.DispatchStarted:
                    Require(step.ToolCallId, "toolCallId");
                    Require(step.Dispatched?.AgentId, "dispatched");
                    if (step.ToolCallId is not null && !openDispatches.Add(step.ToolCallId))
                    {
                        faults.Add($"{at}: dispatch {step.ToolCallId} is already open");
                    }

                    break;
                case StepKind.DispatchFinished:
                    Require(step.ToolCallId, "toolCallId");
                    Require(step.Dispatched?.AgentId, "dispatched");
                    if (step.ToolCallId is not null && !openDispatches.Remove(step.ToolCallId))
                    {
                        faults.Add($"{at}: dispatch {step.ToolCallId} finishes before it starts");
                    }

                    break;
                case StepKind.Permission:
                    Require(step.Approval, "approval");
                    Require(step.Kind, "kind");
                    if (step.Approval is not null && !approvals.Add(step.Approval))
                    {
                        faults.Add($"{at}: approval {step.Approval} is raised twice");
                    }

                    break;
                case StepKind.Fail:
                    Require(step.Reason, "reason");
                    break;
                case StepKind.Notice:
                case StepKind.AwaitApprovals:
                case StepKind.AwaitInput:
                case StepKind.Complete:
                case StepKind.Hang:
                    break;
                default:
                    faults.Add($"{at}: unknown step");
                    break;
            }

            var ends = step.Do is StepKind.Complete or StepKind.Fail or StepKind.Hang;
            if (ends != last)
            {
                faults.Add(ends ? $"{at}: only the last step may end the session" : $"{at}: the last step must be complete, fail or hang");
            }

            void Require(string? value, string field)
            {
                if (string.IsNullOrEmpty(value))
                {
                    faults.Add($"{at}: {field} is required");
                }
            }
        }

        if (scenario.Run is { } run)
        {
            if (run.DecideWhenPending < 1)
            {
                faults.Add("run.decideWhenPending must be at least 1");
            }

            if (run.StopAfterEvents is < 1)
            {
                faults.Add("run.stopAfterEvents must be at least 1");
            }

            faults.AddRange(run.Decisions
                .Where(decision => !approvals.Contains(decision.Approval))
                .Select(decision => $"run.decisions: approval {decision.Approval} is not raised by any step"));
        }

        if (scenario.Expect is { } expect)
        {
            faults.AddRange(expect.Returned.Keys
                .Where(label => !approvals.Contains(label))
                .Select(label => $"expect.returned: approval {label} is not raised by any step"));
        }

        if (faults.Count > 0)
        {
            throw new InvalidDataException($"Scenario '{scenario.Name}' is invalid: " + string.Join("; ", faults));
        }
    }
}
