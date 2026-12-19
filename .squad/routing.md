# Work Routing

How to decide who handles what.

## Routing Table

| Work Type | Route To | Examples |
|-----------|----------|----------|
| Architecture, design decisions, spec changes | Ripley | ADRs, component boundaries, `spec-change` PRs, milestone planning |
| Issue triage (`squad` label) | Ripley | Assign `squad:{member}` labels, scope and split issues |
| Documentation | Ripley | README, `docs/`, user guides (no separate docs member; Scribe only merges decisions) |
| .NET engine / core | Parker | Copilot CLI session lifecycle, process supervision, transcript parsing, tool-call approval pipeline, `.squad/` state reading |
| UI (Avalonia, MVVM) | Lambert | Views, view models, transcript view, approve/deny UI, Squad tab, accessibility |
| Platform, CI, packaging | Brett | Tray/OS integration, per-OS paths and processes, GitHub Actions, installers, SDK pinning, dependency bumps |
| Tests and verification | Kane | Test strategy, unit/integration/headless UI tests, milestone exit-criteria evidence |
| Security | Bishop | Threat models, tool-call approval safety, credential/env handling, process injection, supply chain |
| Milestone exit sign-off | Chris Woodruff (human) | Never done by an AI member; coordinator stops and asks |
| Publish, tag, release | Chris Woodruff (human) sign-off, then Brett | Version tags, GitHub releases, packages, signing/notarization |

## Review Gates

| Change | Reviewer(s) |
|--------|-------------|
| Any code or test change | Kane (correctness/tests), plus Ripley for cross-component or architectural changes |
| Engine or UI code touching tool-call approval, process spawning, file access (reading repository-controlled paths), credentials, environment or CI secrets | Bishop (blocking) |
| CI workflows, packaging, dependency changes | Bishop (supply chain) and Ripley |
| Tests written by Kane | Ripley (a reviewer is never the author) |
| User-facing UI and text | Rai (background RAI check) |
| Milestone exit | Kane (evidence) → Bishop (security) → Ripley (technical) → **Chris Woodruff sign-off** |
| Publish / tag / release | **Chris Woodruff sign-off required before any step** |

### Security-path self-check (reviewer protocol)

A security path is any change labelled `area:security`, and any change, whatever its labels, that touches tool-call approvals, process spawning, file access, credentials, environment variables or CI secrets. The scope follows what the change touches, not its labels or which review-gate row above matched: a pull request labelled `area:core` and `area:squad` that adds file access (as #51 does) is a security path.

Every reviewer of a pull request that touches a security path applies [docs/security/fail-closed-self-check.md](../docs/security/fail-closed-self-check.md) before approving:

1. **Fail-closed branches are tested.** Every new `catch`, timeout, cancellation, `else`/`default` or early-return branch on a security path has a row in the pull request's self-check table naming a test that drives that branch and asserts the fail-closed outcome. A branch with no row, or a test that does not reach its branch, is a REJECT.
2. **Guards fail first.** Every new guard has a fail-first record: with the guard removed, its test fails with an assertion rather than hanging. The reviewer repeats the removal for at least one guard and records the result. A test that hangs or passes with the guard removed is a REJECT.

An `N/A` in the self-check that does not hold up is also a REJECT. The REJECT then follows the reviewer protocol's lockout rules as usual.

## Issue Routing

| Label | Action | Who |
|-------|--------|-----|
| `squad` | Triage: analyze issue, assign `squad:{member}` label | Lead |
| `squad:{name}` | Pick up issue and complete the work | Named member |

### How Issue Assignment Works

1. When a GitHub issue gets the `squad` label, the **Lead** triages it — analyzing content, assigning the right `squad:{member}` label, and commenting with triage notes.
2. When a `squad:{member}` label is applied, that member picks up the issue in their next session.
3. Members can reassign by removing their label and adding another member's label.
4. The `squad` label is the "inbox" — untriaged issues waiting for Lead review.

## Rules

1. **Eager by default** — spawn all agents who could usefully start work, including anticipatory downstream work.
2. **Scribe always runs** after substantial work, always as `mode: "background"`. Never blocks.
3. **Quick facts → coordinator answers directly.** Don't spawn an agent for "what port does the server run on?"
4. **When two agents could handle it**, pick the one whose domain is the primary concern.
5. **"Team, ..." → fan-out.** Spawn all relevant agents in parallel as `mode: "background"`.
6. **Anticipate downstream work.** If a feature is being built, spawn the tester to write test cases from requirements simultaneously.
7. **Issue-labeled work** — when a `squad:{member}` label is applied to an issue, route to that member. The Lead handles all `squad` (base label) triage.

## Work Type → Agent

| Work Type | Primary | Secondary |
|-----------|---------|----------|
| Lead / Architect | Ripley | — |
| Core Engineer | Parker | — |
| UI Engineer | Lambert | — |
| Platform Engineer | Brett | — |
| Test Engineer | Kane | — |
| Security Reviewer | Bishop | — |
