# ADR-0003: Platforms and tiers

- Specification decision: D3
- Status: **Assumed** (section 2.4: "Assumed"). Confirmation step: **WB-002** ([#2](https://github.com/cwoodruff/squad-workbench/issues/2))
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D3

## Context

Goal 5 is to run on macOS, Windows and Linux from one C# codebase, with macOS as the daily driver ([2.3](../spec/squad-workbench-spec.md#23-goals-and-non-goals)). Supporting three systems costs testing, packaging and signing work, and the specification lists "cross-platform cost outruns the benefit" as a risk, mitigated by the tiers in D3, CI on all three systems from the first commit, and a dedicated pass in M5 ([2.20](../spec/squad-workbench-spec.md#220-risks)).

Platform support is uneven. The tray icon works only on some Linux desktops, and OS notifications are the weakest row of the platform matrix ([2.12](../spec/squad-workbench-spec.md#212-platform-matrix)).

## Decision

- macOS tier 1: used daily, every release verified by hand.
- Windows tier 2: CI plus a manual smoke run per release from v0.2.0.
- Linux tier 3: CI plus a best-effort smoke run on one mainstream distribution.

## Status

Assumed. This is a default chosen so the backlog could be written. WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)) is the confirmation step: the Product Owner decides the platform tiers and whether anyone will run the app on Windows or Linux, then this record is updated to "decided" with the Product Owner named. Any change that affects other sections is raised as a `spec-change` pull request.

## Consequences

- CI builds and tests on macOS, Windows and Ubuntu for every pull request (NFR-03, [2.16](../spec/squad-workbench-spec.md#216-ci-and-release)).
- macOS gets hand verification every release. Windows and Linux get manual smoke runs of a full approval cycle in milestone M5 (WB-086, WB-087).
- The app must run on Linux without a tray icon ([2.12](../spec/squad-workbench-spec.md#212-platform-matrix)).
- The M4 exit review (WB-077) re-baselines the M5 and M6 backlog using this decision.

## References

- [2.3 Goals and non-goals](../spec/squad-workbench-spec.md#23-goals-and-non-goals)
- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- [2.12 Platform matrix](../spec/squad-workbench-spec.md#212-platform-matrix)
- [2.16 CI and release](../spec/squad-workbench-spec.md#216-ci-and-release)
- [2.20 Risks](../spec/squad-workbench-spec.md#220-risks)
- WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)), Product Owner: confirm or change the assumed decisions
