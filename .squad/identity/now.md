---
updated_at: 2026-12-14T00:00:00.000Z
focus_area: M1 Walking skeleton
active_issues: [132, 24, 25, 26, 27, 28, 30, 31, 32, 33, 34]
---

# What We're Focused On

M1 "Walking skeleton" (PO mandate: work go:yes issues in dependency order, one branch + one PR per issue, follow docs/spec/squad-workbench-spec.md, stop at the #34 exit review for PO sign-off).

## State at session save (2026-12-14)

- origin/main: 28f193b (#151 merged). PO's local main is behind (6265d86) with uncommitted Squad files; advised `git pull`.
- Closed in M1 (10): #17, #19, #20, #21, #22, #23, #29, #133, #140, #146.
- Open (11): #132, #24, #25, #26, #27, #28, #30, #31, #32, #33, #34.
- Open PRs: #149 (squad/24-copilot-adapter, Parker; parked spike result, resumes under merged #150 criteria after #132 lands).
- Decisions inbox empty; Scribe merged everything into decisions.md. All lockouts cleared.
- Worktrees: only the main worktree remains (branches kept).
- SDK pin: global.json 10.0.405, rollForward disable (#145). PO shell exports DOTNET_ROOT/PATH to /usr/local/share/dotnet.

## Next steps, in order

1. Ripley: spec-change PR carrying the WB-024b RID-specific build (her 11 items from the #151 findings: build properties on App/Cli/Workbench.Tests/JournalWriter; strict runtime-only check, remove OtherNativeAssets allowance; win-arm64 manifest reviewed by Bishop; RID guard test; CI natives-load criterion per OS; Kane's three test-code changes; integrity-script `<rid>` path fix keeping positive controls; WBRT014 tracking; four-RID list in 2.17 + setup docs; WB-090 drops osx-x64 and notes NU1004 `-r`; WB-024 launch-check tests use fixture folders). PO approval required (WA2).
2. Brett: runtime-folder move PR, closes #132. Reviewers: Bishop, Ripley, Kane.
3. #24: Parker resumes the adapter (PR #149) under #150 criteria. Live Copilot checks go to the PO (WA6, credentials).
4. #25, #26, #27 (+ process-record task), #28, then UI #30, #31, #32, #33.
5. #34 exit review: STOP for PO sign-off. Decide S6 demo task at the exit.

## Open optional item

- decisions.md Governance section sits mid-file; moving it needs a full rewrite (PO has not asked).
