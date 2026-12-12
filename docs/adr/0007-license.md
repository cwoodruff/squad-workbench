# ADR-0007: License

- Specification decision: D7
- Status: **Assumed** (section 2.4: "Assumed"). Confirmation step: **WB-002** ([#2](https://github.com/cwoodruff/squad-workbench/issues/2))
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D7

## Context

The repository needs a license before code lands. Squad-Workbench reuses ideas from squad-hub, which is MIT licensed ([2.2](../spec/squad-workbench-spec.md#22-background-and-rationale)), and uses only the MIT core packages of Avalonia ([ADR-0001](0001-ui-framework.md)).

## Decision

MIT.

## Status

Assumed. This is a default chosen so the backlog could be written. WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)) is the confirmation step: the Product Owner confirms the license or states the change, then this record is updated to "decided" with the Product Owner named. Any change that affects other sections is raised as a `spec-change` pull request.

## Consequences

- WB-016 adds the `LICENSE` file per this decision.

## References

- [2.2 Background and rationale](../spec/squad-workbench-spec.md#22-background-and-rationale)
- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)), Product Owner: confirm or change the assumed decisions
- WB-016 ([#16](https://github.com/cwoodruff/squad-workbench/issues/16)), Add license, notice, contribution and security files
