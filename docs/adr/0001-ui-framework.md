# ADR-0001: UI framework

- Specification decision: D1
- Status: **Decided** (section 2.4: "Decided by owner")
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D1

## Context

Squad-Workbench is a desktop app that must run on macOS, Windows and Linux from one C# codebase, with macOS as the daily driver ([2.3](../spec/squad-workbench-spec.md#23-goals-and-non-goals), goal 5). The owner chose to build Squad-Workbench with Avalonia, cross-platform, instead of contributing to or forking squad-hub ([2.2](../spec/squad-workbench-spec.md#22-background-and-rationale), "Build or reuse").

The specification relies on these Avalonia facts ([2.2](../spec/squad-workbench-spec.md#22-background-and-rationale), "Avalonia facts this plan relies on"):

- 12.2.x is the current release on NuGet.
- Avalonia 12 supports .NET 8 and later and recommends .NET 10.
- Desktop targets are Windows, macOS and Linux.
- A tray icon is built in. OS notifications are not in the core package.
- Compiled bindings are the default in 12.
- The headless platform works with xUnit v3.
- `dotnet publish` plus manual bundling is free. Avalonia's Parcel tool puts code signing, notarization and cross-platform packaging in its paid edition.

## Decision

Avalonia 12.2.x, MIT core packages only, no paid components.

## Status

Decided by owner, as recorded in section 2.4. Changing it requires a `spec-change` pull request approved by the Product Owner.

## Consequences

- `Workbench.App` holds the Avalonia views, view models and tray icon. `Workbench.Core` and `Workbench.Cli` do not reference Avalonia, and tests reference it for headless use only ([2.8](../spec/squad-workbench-spec.md#28-architecture), NFR-01).
- The UI uses the Fluent theme and compiled bindings ([2.17](../spec/squad-workbench-spec.md#217-technology-and-conventions)).
- UI tests use Avalonia.Headless with xUnit v3 ([2.17](../spec/squad-workbench-spec.md#217-technology-and-conventions)).
- Because paid components are excluded, the paid edition of Parcel is not available for signing, notarization or packaging. Packaging relies on the free path, `dotnet publish` plus manual bundling.
- OS notifications are not covered by the core package and remain unproven on macOS. Spike C (WB-009) evaluates the options, and the tray icon is the primary "needs you" signal on every system ([2.12](../spec/squad-workbench-spec.md#212-platform-matrix)).

## References

- [2.2 Background and rationale](../spec/squad-workbench-spec.md#22-background-and-rationale)
- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- [2.8 Architecture](../spec/squad-workbench-spec.md#28-architecture)
- [2.12 Platform matrix](../spec/squad-workbench-spec.md#212-platform-matrix)
- [2.17 Technology and conventions](../spec/squad-workbench-spec.md#217-technology-and-conventions)
