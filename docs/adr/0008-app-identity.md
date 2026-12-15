# ADR-0008: App identity

- Specification decision: D8
- Status: **Decided** by the Product Owner, Chris Woodruff, on 2026-12-13, confirmed as written through **WB-002** ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)) (section 2.4: "Decided by owner")
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D8

## Context

The app needs a display name, a repository name, an application id and a root namespace before projects, bundles and packages are created. One web search found no existing product named "Squad Workbench". That is not a trademark check ([2.21](../spec/squad-workbench-spec.md#221-what-has-not-been-verified)).

## Decision

- Display name: "Squad Workbench"
- Repository: `squad-workbench`
- Application id: `dev.squadworkbench.app`
- Root namespace: `Workbench`

## Status

Decided. The Product Owner, Chris Woodruff, confirmed this decision as written on 2026-12-13 through WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)), with no change to its content. Changing it requires a `spec-change` pull request approved by the Product Owner.

## Consequences

- Projects are named from the root namespace: `Workbench.Core`, `Workbench.App`, `Workbench.Cli` and `Workbench.Tests` ([2.8](../spec/squad-workbench-spec.md#28-architecture)).
- The macOS bundle's `Info.plist` uses the application id from this decision (WB-091).

## References

- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- [2.8 Architecture](../spec/squad-workbench-spec.md#28-architecture)
- [2.21 What has not been verified](../spec/squad-workbench-spec.md#221-what-has-not-been-verified)
- WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)), Product Owner: confirm or change the assumed decisions
