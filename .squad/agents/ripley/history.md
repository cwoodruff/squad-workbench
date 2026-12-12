# Ripley — History

## Core Context

- **Role:** Lead / Architect
- **Joined:** 2026-12-12

## Learnings

<!-- Append new learnings below -->

- 2026-12-12 WB-001 (#1, PR #109): wrote docs/adr/ README + ADR-0001..0012 for D1-D12. WB-N equals GitHub issue #N (docs/spec/backlog-map.md). Spec anchor links use GitHub slugs like `#24-decisions`; validate them with a script against the spec headings. gh/git push need sandbox disabled (TLS errors), and an rtk hook rewrites commands, so reissue the rewritten form.

- 2026-12-12 WB-016 (#16, PR #110): Added NOTICE, CONTRIBUTING, SECURITY and the PR template, and rewrote README. LICENSE already existed from repo creation with holder "Chris Woody Woodruff", so I fixed the holder to "Chris Woodruff". Learnings:
  - GitHub uses a PR template only from the default branch, so "template applied" can be confirmed only after merge.
  - Relative links in a PR template do not resolve in PR bodies, so use absolute blob/main URLs.
  - The spec has no URL for the Squad repo, so don't add external links the spec doesn't give.
  - gh and git network calls need the sandbox disabled.
  - In this worktree, chained shell commands that include git get refused, so run gh pr create as its own command with --body-file.

- 2026-12-12 Review of PR #111 (WB-015 threat model, Bishop): REJECT. When reviewing a security doc, check each "From AC" row against the exact AC text, check that the owning issue's PR is where the summary test actually lands (SEC-03 tests landed in WB-045, not owner WB-035), and check that the threat model's lead example threats each have a listed test (T-R1 hostile roster name had none). Squad-hub facts beyond spec 2.12/2.20/WB-078 must be labeled inferred. Lead read of WB-015 is done; Product Owner read pending.
