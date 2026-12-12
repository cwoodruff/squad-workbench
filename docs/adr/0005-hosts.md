# ADR-0005: Hosts

- Specification decision: D5
- Status: **Assumed** (section 2.4: "Assumed"). Confirmation step: **WB-002** ([#2](https://github.com/cwoodruff/squad-workbench/issues/2))
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D5

## Context

Squad-Workbench starts GitHub Copilot CLI sessions for Squad projects ([2.1](../spec/squad-workbench-spec.md#21-vision)). Supervising hosts other than GitHub Copilot is a non-goal for v1 ([2.3](../spec/squad-workbench-spec.md#23-goals-and-non-goals)). Whether hosts other than Copilot expose a usable approval surface was not checked ([2.21](../spec/squad-workbench-spec.md#221-what-has-not-been-verified)).

## Decision

GitHub Copilot only, behind the `ISessionRuntime` adapter.

## Status

Assumed. This is a default chosen so the backlog could be written. WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)) is the confirmation step: the Product Owner confirms or changes this decision, then this record is updated to "decided" with the Product Owner named. Any change that affects other sections is raised as a `spec-change` pull request.

## Consequences

- Session code depends on `ISessionRuntime`, not on Copilot directly, so the Copilot adapter is the only runtime-specific code ([2.8](../spec/squad-workbench-spec.md#28-architecture)).
- The app shows the hosts configured for a Squad project and warns when GitHub Copilot is not one of them (FR-18, [2.5](../spec/squad-workbench-spec.md#25-functional-requirements)).
- A second runtime adapter for Claude Code is an optional spike outside v1 (WB-102).

## References

- [2.1 Vision](../spec/squad-workbench-spec.md#21-vision)
- [2.3 Goals and non-goals](../spec/squad-workbench-spec.md#23-goals-and-non-goals)
- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- [2.5 Functional requirements](../spec/squad-workbench-spec.md#25-functional-requirements)
- [2.8 Architecture](../spec/squad-workbench-spec.md#28-architecture)
- [2.21 What has not been verified](../spec/squad-workbench-spec.md#221-what-has-not-been-verified)
- WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)), Product Owner: confirm or change the assumed decisions
