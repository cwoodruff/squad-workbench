# ADR-0010: MVVM library

- Specification decision: D10
- Status: **Decided** (section 2.4: "Decided in this spec")
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D10

## Context

`Workbench.App` holds the Avalonia views and view models ([2.8](../spec/squad-workbench-spec.md#28-architecture)). Compiled bindings are the default in Avalonia 12 ([2.2](../spec/squad-workbench-spec.md#22-background-and-rationale)).

## Decision

CommunityToolkit.Mvvm with compiled bindings.

## Status

Decided in this spec, as recorded in section 2.4. Changing it requires a `spec-change` pull request approved by the Product Owner.

## Consequences

- CommunityToolkit.Mvvm is the MVVM row of [2.17](../spec/squad-workbench-spec.md#217-technology-and-conventions), and the UI row specifies compiled bindings.
- No other MVVM library is added. Adding a dependency not named in section 2.17 requires a `spec-change` pull request (working agreement 9, [2.18](../spec/squad-workbench-spec.md#218-working-agreements)).

## References

- [2.2 Background and rationale](../spec/squad-workbench-spec.md#22-background-and-rationale)
- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- [2.8 Architecture](../spec/squad-workbench-spec.md#28-architecture)
- [2.17 Technology and conventions](../spec/squad-workbench-spec.md#217-technology-and-conventions)
- [2.18 Working agreements](../spec/squad-workbench-spec.md#218-working-agreements)
