using System.Collections.Frozen;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;

namespace Workbench.Tests.Fakes;

/// <summary>
/// An <see cref="ISessionRuntime"/> that plays a <see cref="Scenario"/> instead of running an
/// agent (WB-013, NFR-02): no network, no Copilot, no Squad CLI. It keeps the adapter side of the
/// WB-012 contract exactly, so Core tests written against it hold for a real adapter.
/// </summary>
/// <remarks>
/// Test support only. It references no runtime SDK; the architecture tests keep it that way.
/// Every session it starts plays the same scenario, on the given <see cref="TimeProvider"/>.
/// </remarks>
internal sealed class FakeSessionRuntime : ISessionRuntime
{
    private readonly Scenario _scenario;
    private readonly TimeProvider _time;

    public FakeSessionRuntime(Scenario scenario, TimeProvider? time = null, RuntimeCapabilities? capabilities = null)
    {
        ArgumentNullException.ThrowIfNull(scenario);

        _scenario = scenario;
        _time = time ?? TimeProvider.System;
        Capabilities = capabilities ?? DefaultCapabilities(scenario);
    }

    public RuntimeCapabilities Capabilities { get; }

    /// <summary>
    /// What the fake does: approvals for every known kind with the literal command, member
    /// attribution by dispatch, and process ids when the scenario starts the fake agent. No
    /// steering and no model or mode selection.
    /// </summary>
    public static RuntimeCapabilities DefaultCapabilities(Scenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);

        return new RuntimeCapabilities
        {
            Approvals = true,
            VerifiedPermissionKinds = Enum.GetValues<PermissionKind>()
                .Where(kind => !PermissionKinds.IsAlwaysDenied(kind))
                .ToFrozenSet(),
            LiteralCommand = true,
            MemberAttribution = MemberAttribution.Partial,
            ProcessIds = scenario.AgentProcess,
        };
    }

    async Task<IRuntimeSession> ISessionRuntime.StartAsync(SessionStartRequest request, CancellationToken ct) =>
        await StartAsync(request, ct);

    /// <summary>Starts the scenario. The same as the interface method, typed for tests.</summary>
    public async Task<FakeRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.ApprovalBroker);
        if (!Path.IsPathFullyQualified(request.WorkingDirectory))
        {
            throw new ArgumentException("The working directory must be an absolute path.", nameof(request));
        }

        if (request.Model is not null && !Capabilities.ModelSelection)
        {
            throw new NotSupportedException("This runtime does not support selecting a model.");
        }

        ct.ThrowIfCancellationRequested();

        FakeAgentProcess? agent = null;
        if (_scenario.AgentProcess)
        {
            // Ends the process it started and throws when ct is cancelled during the start.
            agent = await FakeAgentProcess.StartAsync(FakeAgentProcess.DefaultLifetime, ct);
        }

        var session = new FakeRuntimeSession(_scenario, request, Capabilities, _time, agent);
        if (ct.IsCancellationRequested)
        {
            await session.DisposeAsync();
            ct.ThrowIfCancellationRequested();
        }

        session.Start();
        return session;
    }
}
