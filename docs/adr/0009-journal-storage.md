# ADR-0009: Journal storage

- Specification decision: D9
- Status: **Decided** (section 2.4: "Decided in this spec")
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D9

## Context

Sessions are journaled to disk so that after a restart the app lists past sessions and their transcripts read-only (FR-23), and so that on startup it can find agent processes left by a previous run and end them (FR-24) ([2.5](../spec/squad-workbench-spec.md#25-functional-requirements)). The architecture is one process, a modular monolith, with no database server and no background service ([2.8](../spec/squad-workbench-spec.md#28-architecture)). The Journal module in Core is an append-only session log plus child process records on disk.

## Decision

JSON Lines files, one per session, no database.

## Status

Decided in this spec, as recorded in section 2.4. Changing it requires a `spec-change` pull request approved by the Product Owner.

## Consequences

- Storage is JSON Lines and JSON files, with no database ([2.17](../spec/squad-workbench-spec.md#217-technology-and-conventions)).
- Crash recovery reads the journal's process records on start and ends anything left over ([2.8](../spec/squad-workbench-spec.md#28-architecture), "App behavior").
- No database package is added. Adding a dependency not named in section 2.17 requires a `spec-change` pull request (working agreement 9, [2.18](../spec/squad-workbench-spec.md#218-working-agreements)).

## References

- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- [2.5 Functional requirements](../spec/squad-workbench-spec.md#25-functional-requirements)
- [2.8 Architecture](../spec/squad-workbench-spec.md#28-architecture)
- [2.17 Technology and conventions](../spec/squad-workbench-spec.md#217-technology-and-conventions)
- [2.18 Working agreements](../spec/squad-workbench-spec.md#218-working-agreements)
