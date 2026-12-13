# Architecture decision records

This folder holds one record per architecture decision for Squad-Workbench. The records start from the twelve decisions in [section 2.4 of the specification](../spec/squad-workbench-spec.md#24-decisions). They exist so that later changes to a decision are visible and reviewable in pull requests.

The specification is the source of truth (working agreement 1, [section 2.18](../spec/squad-workbench-spec.md#218-working-agreements)). A record never overrides it. If a record and the specification disagree, the specification wins until it is changed through a `spec-change` pull request that the Product Owner approves (working agreement 2).

## Numbering

- Records are numbered with four digits, starting at `0001`, and never renumbered or reused.
- The file name is `NNNN-short-title.md`, for example `0001-ui-framework.md`.
- Records 0001 to 0012 map one to one to decisions D1 to D12 in section 2.4: ADR-0001 is D1, ADR-0012 is D12.
- New decisions take the next free number from 0013 on.
- A decision that is replaced keeps its record. The record's status becomes "superseded" and names the record that replaces it.

## Format

Each record has a title line `# ADR-NNNN: Title` followed by these parts:

| Part | Contents |
|---|---|
| Header | The specification decision ID, the status, and a link to the specification section the record comes from |
| Context | Why the decision is needed, drawn from the specification |
| Decision | What was decided, as written in section 2.4 |
| Status | The status and what changes it |
| Consequences | What follows from the decision for the code, the backlog and the team |
| References | Links to the specification sections and issues the record relies on |

## Status values

The status of each record matches the Status column of section 2.4.

| Status | Meaning | What changes it |
|---|---|---|
| Decided | Section 2.4 says "Decided by owner" or "Decided in this spec". The record quotes which | A `spec-change` pull request |
| Assumed | A default chosen so the backlog could be written | WB-002 ([#2](https://github.com/cwoodruff/squad-workbench/issues/2)): the Product Owner confirms or changes it, and the record becomes "decided" with the Product Owner named. D3, D5, D6, D7, D8 and D12 had this status; the Product Owner confirmed all six on 2026-12-13 |
| Pending | Waiting on spike results. Only D4 had this status ("Pending spikes, see 2.13"); WB-011 decided it | WB-011 ([#11](https://github.com/cwoodruff/squad-workbench/issues/11)) applies the decision rule in section 2.13 and marks the record "decided" |
| Superseded | Replaced by a later record | Not used yet |

## Index

| Record | Decision | Status |
|---|---|---|
| [ADR-0001](0001-ui-framework.md) | D1 UI framework | Decided (by owner) |
| [ADR-0002](0002-target-framework.md) | D2 Target framework | Decided (in this spec) |
| [ADR-0003](0003-platforms-and-tiers.md) | D3 Platforms and tiers | Decided (by owner, confirmed by the Product Owner on 2026-12-13 through WB-002) |
| [ADR-0004](0004-agent-runtime.md) | D4 Agent runtime | Decided (by WB-011: Option 1, Copilot SDK through `Squad.Agents.AI`, bundled runtime only) |
| [ADR-0005](0005-hosts.md) | D5 Hosts | Decided (by owner, confirmed by the Product Owner on 2026-12-13 through WB-002) |
| [ADR-0006](0006-distribution.md) | D6 Distribution | Decided (by owner, confirmed by the Product Owner on 2026-12-13 through WB-002) |
| [ADR-0007](0007-license.md) | D7 License | Decided (by owner, confirmed by the Product Owner on 2026-12-13 through WB-002) |
| [ADR-0008](0008-app-identity.md) | D8 App identity | Decided (by owner, confirmed by the Product Owner on 2026-12-13 through WB-002) |
| [ADR-0009](0009-journal-storage.md) | D9 Journal storage | Decided (in this spec) |
| [ADR-0010](0010-mvvm-library.md) | D10 MVVM library | Decided (in this spec) |
| [ADR-0011](0011-approval-choices-in-v1.md) | D11 Approval choices in v1 | Decided (in this spec) |
| [ADR-0012](0012-relationship-to-squad-hub.md) | D12 Relationship to squad-hub | Decided (by owner, confirmed by the Product Owner on 2026-12-13 through WB-002; telling the maintainer is pending, WB-017 [#17](https://github.com/cwoodruff/squad-workbench/issues/17)) |
