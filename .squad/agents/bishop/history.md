# Bishop — History

## Core Context

- **Role:** Security Reviewer
- **Joined:** 2026-12-12

## Learnings

<!-- Append new learnings below -->

### 2026-12-12: WB-015 threat model and checklist (PR #111)
- Wrote docs/security/threat-model.md and docs/security/checklist.md. Threat IDs: T-R* for repository threats, T-A* for agent output, T-P* for PATH and process, T-L* and T-N1 for leakage and network. Later reviews cite these IDs.
- The spec records only that squad-hub found an injection through the npm .cmd shim (2.12, 2.20, SEC-05, WB-078). Its mechanism and fix are not in the spec. The general Windows explanation (cmd.exe re-parses the line) is marked [Inferred].
- The SEC requirements with the weakest test coverage in the issue text: SEC-13 has no test in any issue, SEC-11 is not applied to display of config and roster names, and SEC-04 has no "no shell" test outside Windows. Watch for these in WB-047 and WB-061.
- WB-nnn equals GitHub issue #nnn for all 108 backlog issues (verified).
- Sandbox: run gh and git network commands with the sandbox disabled. git commands chained with other commands are refused in a worktree, so run them as plain separate commands.
