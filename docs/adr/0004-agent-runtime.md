# ADR-0004: Agent runtime

- Specification decision: D4
- Status: **Pending** (section 2.4: "Pending spikes, see 2.13"). Deciding issues: **WB-007** ([#7](https://github.com/cwoodruff/squad-workbench/issues/7)), **WB-010** ([#10](https://github.com/cwoodruff/squad-workbench/issues/10)), recorded by **WB-011** ([#11](https://github.com/cwoodruff/squad-workbench/issues/11))
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D4, and [section 2.13, Runtime choice and spikes](../spec/squad-workbench-spec.md#213-runtime-choice-and-spikes)

## Context

The app starts GitHub Copilot CLI sessions and must put every tool approval in front of a human, with the literal command, and never approve on the human's behalf ([2.3](../spec/squad-workbench-spec.md#23-goals-and-non-goals)). Section 2.13 describes two ways to drive a session.

**Option 1: Copilot SDK through `Squad.Agents.AI`.** The Squad repository ships `Squad.Agents.AI`, a NuGet package that wraps a Squad team as a Microsoft Agent Framework agent on the GitHub Copilot SDK for .NET. Its `ConfigureSession` hook lets a host replace the permission handler, and its default permission handler approves everything. Some facts this option depends on are unverified: that a permission handler can wait minutes for a human without the runtime timing out [Guessing], and that the permission request carries the literal command and paths [Guessing].

**Option 2: Agent Client Protocol.** squad-hub drives `copilot --acp` over standard input and output with JSON-RPC, and is proven to deliver permission requests with the literal command. There is no C# client in this project yet, so it would be written here.

Constraints that hold for both options: the app must start the session and cannot attach to one started elsewhere, and live runs need a signed-in Copilot user and consume the user's entitlement, so CI never runs live sessions.

## Decision

Default per section 2.4: GitHub Copilot SDK for .NET through `Squad.Agents.AI` if Spike A passes. Otherwise a C# client for the Agent Client Protocol against `copilot --acp`.

The decision rule from section 2.13: run Spike A first. If a permission request can wait five minutes for a human, carries the literal command, and a denial leaves no side effect, choose Option 1. Otherwise run Spike D and choose Option 2.

## Status

Pending spikes. No option is chosen yet.

- WB-007 ([#7](https://github.com/cwoodruff/squad-workbench/issues/7)), Spike A, tests whether a Copilot permission request can be held for a human through the SDK.
- WB-010 ([#10](https://github.com/cwoodruff/squad-workbench/issues/10)), Spike D, builds a minimal C# client for the Agent Client Protocol.
- WB-011 ([#11](https://github.com/cwoodruff/squad-workbench/issues/11)) applies the decision rule to the spike results and updates this record to "decided", citing the spike documents. WB-011 also depends on Spike B, WB-008 ([#8](https://github.com/cwoodruff/squad-workbench/issues/8)).

## Consequences

- Everything after milestone M0 is written against `ISessionRuntime`, so only the adapter issues change with the outcome ([2.13](../spec/squad-workbench-spec.md#213-runtime-choice-and-spikes)).
- The Copilot adapter lives in `Workbench.Core/Runtime/Copilot` and is the only code that references the Copilot SDK or `Squad.Agents.AI` ([2.8](../spec/squad-workbench-spec.md#28-architecture), NFR-08).
- Exact versions of `Squad.Agents.AI` and `GitHub.Copilot.SDK` are pinned by the Spike A result ([2.17](../spec/squad-workbench-spec.md#217-technology-and-conventions)) and must be read from NuGet at Spike A ([2.21](../spec/squad-workbench-spec.md#221-what-has-not-been-verified)).
- Whichever option is chosen, the adapter never passes `--allow-all`, `--allow-all-tools`, `--allow-all-paths`, `--allow-all-urls` or `--yolo` to the Copilot CLI, and removes them if a dependency adds them (SEC-02, [2.7](../spec/squad-workbench-spec.md#27-security-requirements)).
- If the spikes contradict any fact in section 2.13, WB-011 raises a `spec-change` pull request.

## References

- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- [2.7 Security requirements](../spec/squad-workbench-spec.md#27-security-requirements)
- [2.8 Architecture](../spec/squad-workbench-spec.md#28-architecture)
- [2.13 Runtime choice and spikes](../spec/squad-workbench-spec.md#213-runtime-choice-and-spikes)
- [2.17 Technology and conventions](../spec/squad-workbench-spec.md#217-technology-and-conventions)
- [2.20 Risks](../spec/squad-workbench-spec.md#220-risks)
- [2.21 What has not been verified](../spec/squad-workbench-spec.md#221-what-has-not-been-verified)
