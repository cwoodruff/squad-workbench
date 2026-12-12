# ADR-0002: Target framework

- Specification decision: D2
- Status: **Decided** (section 2.4: "Decided in this spec")
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D2

## Context

The app is written in C# on one codebase for three desktop systems ([2.3](../spec/squad-workbench-spec.md#23-goals-and-non-goals)). The UI framework chosen in [ADR-0001](0001-ui-framework.md), Avalonia 12, supports .NET 8 and later and recommends .NET 10 ([2.2](../spec/squad-workbench-spec.md#22-background-and-rationale)).

## Decision

.NET 10.

## Status

Decided in this spec, as recorded in section 2.4. Changing it requires a `spec-change` pull request approved by the Product Owner.

## Consequences

- Every project targets .NET 10. The language and runtime row of [2.17](../spec/squad-workbench-spec.md#217-technology-and-conventions) reads "C# on .NET 10".
- The conventions in 2.17 apply to every project: file-scoped namespaces, nullable enabled, warnings as errors, `internal` by default, async all the way with cancellation tokens, no static mutable state, no service locator. NFR-11 requires nullable reference types and warnings as errors in every project ([2.6](../spec/squad-workbench-spec.md#26-non-functional-requirements)).
- Hosting uses Microsoft.Extensions.Hosting, DependencyInjection, Logging and Options ([2.17](../spec/squad-workbench-spec.md#217-technology-and-conventions)).

## References

- [2.2 Background and rationale](../spec/squad-workbench-spec.md#22-background-and-rationale)
- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- [2.6 Non-functional requirements](../spec/squad-workbench-spec.md#26-non-functional-requirements)
- [2.17 Technology and conventions](../spec/squad-workbench-spec.md#217-technology-and-conventions)
