# ADR-0006: Distribution

- Specification decision: D6
- Status: **Decided** by the Product Owner, Chris Woodruff, on 2026-12-13, confirmed as written through **WB-002** ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)) (section 2.4: "Decided by owner")
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D6

## Context

Squad-Workbench is a desktop app for one person on one machine ([2.1](../spec/squad-workbench-spec.md#21-vision)). Distributing it to others brings trust requirements per system ([2.12](../spec/squad-workbench-spec.md#212-platform-matrix)): Developer ID and notarization on macOS, a code signing certificate on Windows, none required on Linux. Apps shipped outside the App Store on macOS need a signed, notarized `.app` bundle ([2.2](../spec/squad-workbench-spec.md#22-background-and-rationale)). macOS notifications likely need a signed bundle as well ([2.12](../spec/squad-workbench-spec.md#212-platform-matrix)).

## Decision

Personal use first. Signing and notarization happen only if the owner decides to distribute.

## Status

Decided. The Product Owner, Chris Woodruff, confirmed this decision as written on 2026-12-13 through WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)), with no change to its content. Changing it requires a `spec-change` pull request approved by the Product Owner. Issues labeled `conditional` that depend on this decision get a comment stating the outcome: personal use first, signing and notarization happen only if the owner decides to distribute, and those issues stay conditional.

## Consequences

- macOS signing and notarization (WB-092) and Windows code signing (WB-094) happen only if this decision says the app will be distributed. Otherwise they are closed as not planned.
- Signing credentials are provided by the Product Owner as CI secrets. Agents never handle them directly.
- The M6 exit criteria include "signing done if D6 says to distribute" ([3.2](../spec/squad-workbench-spec.md#32-milestones)), and the M5 exit review (WB-089) re-baselines M6 using this decision.

## References

- [2.1 Vision](../spec/squad-workbench-spec.md#21-vision)
- [2.2 Background and rationale](../spec/squad-workbench-spec.md#22-background-and-rationale)
- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- [2.12 Platform matrix](../spec/squad-workbench-spec.md#212-platform-matrix)
- [3.2 Milestones](../spec/squad-workbench-spec.md#32-milestones)
- WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)), Product Owner: confirm or change the assumed decisions
