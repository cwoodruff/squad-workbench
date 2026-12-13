# ADR-0007: License

- Specification decision: D7
- Status: **Decided** by the Product Owner, Chris Woodruff, on 2026-12-13, confirmed as written through **WB-002** ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)) (section 2.4: "Decided by owner")
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D7

## Context

The repository needs a license before code lands. Squad-Workbench reuses ideas from squad-hub, which is MIT licensed ([2.2](../spec/squad-workbench-spec.md#22-background-and-rationale)), and uses only the MIT core packages of Avalonia ([ADR-0001](0001-ui-framework.md)).

## Decision

MIT.

## Status

Decided. The Product Owner, Chris Woodruff, confirmed this decision as written on 2026-12-13 through WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)), with no change to its content. Changing it requires a `spec-change` pull request approved by the Product Owner.

## Consequences

- WB-016 adds the `LICENSE` file per this decision.

## References

- [2.2 Background and rationale](../spec/squad-workbench-spec.md#22-background-and-rationale)
- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)), Product Owner: confirm or change the assumed decisions
- WB-016 ([#16](https://github.com/cwoodruff/squad-workbench/issues/16)), Add license, notice, contribution and security files
