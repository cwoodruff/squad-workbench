# ADR-0012: Relationship to squad-hub

- Specification decision: D12
- Status: **Decided** by the Product Owner, Chris Woodruff, on 2026-12-13, confirmed as written through **WB-002** ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)) (section 2.4: "Decided by owner"). The "maintainer is told" item is still pending, tracked by **WB-017** ([#17](https://github.com/cwoodruff/squad-workbench/issues/17))
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D12

## Context

squad-hub (`swigerb/squad-hub`, MIT license, v0.7.4 at commit `73a02a7`) is a Node tool that supervises `copilot --acp` sessions across many devices through a hosted hub. Squad-Workbench takes its ideas for a single machine. It is a separate project, not a fork ([2.2](../spec/squad-workbench-spec.md#22-background-and-rationale)).

squad-hub's Squad-aware code was last aligned to Squad 0.13.1 and rejects Squad 2.0 health output that contains `info` or `warn` ([2.2](../spec/squad-workbench-spec.md#22-background-and-rationale)).

## Decision

Independent project. Ideas are reused. Any ported code keeps the original MIT copyright notice in a `NOTICE` file. The maintainer is told about the project and about the Squad 2.0 health bug.

## Status

Decided. The Product Owner, Chris Woodruff, confirmed this decision as written on 2026-12-13 through WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)), with no change to its content. Changing it requires a `spec-change` pull request approved by the Product Owner.

One part of the decision is still pending: the maintainer has not yet been told about the project or about the Squad 2.0 health bug, and no upstream issue exists. That step is tracked by WB-017 ([#17](https://github.com/cwoodruff/squad-workbench/issues/17)).

## Consequences

- WB-016 adds a `NOTICE` file with this attribution rule, empty of entries until code is ported.
- WB-017 is the Product Owner's step to tell the maintainer about Squad-Workbench and open an upstream issue about the health bug. The link to that upstream issue is recorded here when it exists.

Upstream issue: not yet opened (WB-017).

## References

- [2.2 Background and rationale](../spec/squad-workbench-spec.md#22-background-and-rationale)
- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)), Product Owner: confirm or change the assumed decisions
- WB-016 ([#16](https://github.com/cwoodruff/squad-workbench/issues/16)), Add license, notice, contribution and security files
- WB-017 ([#17](https://github.com/cwoodruff/squad-workbench/issues/17)), Product Owner: tell the squad-hub maintainer and report the health bug
