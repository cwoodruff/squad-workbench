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

### 2026-12-12: WB-006 review of PR #115 (scripts/disposable-repo.sh): REJECT
- Location guard bypass: phys_path keeps `..` in the not-yet-existing suffix, so `--base $TMPDIR/nonexist/../<repo>/x` creates inside a git working tree. Reproduced in scratch.
- Cleanup trusts any directory whose manifest has the one-line magic header; not bound to the base. `cleanup --all` follows a symlink in the base and rm -rf's the resolved target. Reproduced.
- Not exploitable in my tests: core.fsmonitor/hooks/pager in the disposable repo (no exec during cleanup), forged `repo=` lines (git refuses the main worktree first, set -e aborts), hijacked worktree registrations (git "does not point back"), GIT_DIR/GIT_CEILING_DIRECTORIES (fail closed).

### 2026-12-12: WB-005 review of PR #116 (setup guide, check-prerequisites.sh/.ps1): REJECT
- Scripts are clean for leakage: ran the .sh in $TMPDIR with fake tools that print emails, tokens and `env` on stdout and stderr, and token/telemetry variables set to a sentinel; output held only versions and variable names. The .ps1 reads the same way (read only; no pwsh here).
- Rejected on the guide: four pipe-to-shell installs (curl | bash, irm | iex) and a downloaded dotnet-install.ps1 run with `-ExecutionPolicy Bypass`, with no statement that they run an unverified remote script. Sources are official. Also `curl -sSL` without `-f` for dotnet-install.sh.
- Pattern for future script reviews: fake tool shims on a scratch PATH under `env -i`, then grep output for the sentinels.

### 2026-12-12: WB-004 review of PR #114 (.github/workflows/ci.yml): APPROVE at b92ddb0
- Action pins verified with `gh api repos/<o>/<r>/git/ref/tags/<tag>` (all lightweight tags, so .object.sha is the commit): checkout v7.0.1 3d3c42e, setup-dotnet v6.1.0 0f4a354, upload-artifact v7.0.2 cf430e0; each was the latest release.
- In zsh, `set -- $p` does not word-split; pass owner/repo and tag as separate function arguments.
- TRX artifacts (xUnit v3 MTP) hold computerName="unknown", runUser="runner", no env dump. Repo is public, so artifacts are world-readable; keep secrets out of test output.
- Advisories only: global.json rollForward latestFeature lets CI drift from the pinned 10.0.402 (WB-003's choice, not a spec gap); branch-protection API snippet has enforce_admins false.

### 2026-12-12: WB-009 review of PR #117 (Spike C shell, Lambert): REJECT at 1d425a5 (issue gap only)
- No security change required. Screenshots are tight crops (two 690px banners, three 64x60 tray crops); PNG eXIf/XMP hold only resolution, pixel size and "Screenshot". Check PNG chunks with a short `python3 -I` chunk walker; `strings` fails in the sandbox (xcrun cache).
- Rejected only because the issue's Windows run task was not done (no machine) and the signed-bundle path / H6 are open.
- For the spec-change PR that adds Avalonia.Labs.Notifications: it ships build/ and buildTransitive/ .targets (declarative, browser TFM only, no Exec/UsingTask) and pulls Tmds.DBus.Protocol 0.94.1. Restored from nuget.org (.nupkg.metadata). The osascript fallback interpolates text into AppleScript source; if adopted, pass text via `on run argv`.

### 2026-12-12: Spec-change PR #120 (Ripley, M0 follow-ups) review: REJECT at 141b554
- Payload move (5.2, WB-037 -> WB-007), WB-080/WB-081 Spike C carry-over, 3.3 counts and dependency order all correct. No cycle: WB-051/WB-052 dependencies unchanged.
- Rejected because the new SEC-07 acceptance criteria for WB-051/WB-052 test only a symlinked leaf file. A symlinked parent directory (`.squad`, `.github`, `.github/agents`) is the case that tells a real realpath apart from a leaf-only check. .NET has no realpath: `ResolveLinkTarget(true)` and `LinkTarget` see only the last path component. WB-053's AC and the checklist already test a symlinked `.squad`.
- H9 is defined only in docs/spikes/spike-c-shell.md on the unmerged PR #117 (1d425a5). Merge #117 first, or the spec points at a check that does not exist yet.

### 2026-12-12: WB-007 review of PR #121 (Spike A SDK approvals, Parker): REJECT at 047c5ce
- Live runs met the sign-off: Connection null in all 5 sessions, ps showed only `copilot-runtime --headless --no-auto-update --stdio`; `--allow-all` seen only on the fake recorder. Fixtures clean (paths, session IDs, toolu IDs redacted; no tokens, account, host).
- Rejected: the harness's "refuses to start" guard reads `SquadAgentOptions.CliArgs`, which Squad.Agents.AI never fills (it injects `--allow-all` into `Connection` args). `live --host squad --cli <real copilot>` and `probe-launch` with a real CLI would launch with `--allow-all` unrefused. Doc counts the 11 CliArgs checks as SEC-02 evidence.
- Doc misses: delegated member sessions never exercised (prompt forbade delegation) so handler coverage for subagents is unverified; Squad default handler is ApproveAll; handler exception/cancellation untested; possiblePaths is parser output (contains the URL for curl, relative paths unresolved); url+shell pair per curl call; PromptRequest.canOfferSessionApproval is true for curl. Limits not pointed at WB-036/WB-037.
- Runtime download: github.com/github/copilot-cli releases, SHA256SUMS.txt from the same release (no pinned hash, no signature); `COPILOT_CLI_DOWNLOAD_BASE_URL` env redirects both.

### 2026-12-12: WB-119 checklist fixes (PR #122)
- Every requirement needs an owning test that can pass in the milestone where its review happens. SEC-05 now belongs to WB-049 at M3 (`Sec05_OnlyShimPresent_ReportsUnavailable`), and WB-078 is the M5 follow-up. Before naming an owner, check that the owning issue's milestone is not later than the review issue's milestone.
- An attack regression test that asserts "no side effect" needs a control run that shows the fixture really causes the side effect when the protection is skipped. Without one, a fixture that never attacks also passes. For SEC-05 the control runs the shim directly through `cmd.exe /c`.
- The cmd.exe separator injection needs the text to reach the command line unquoted. Inside double quotes, `&` and `|` are literal. This is still [Inferred].
- Spike A made `Sec02_FlagAddedByDependency_IsStripped` impossible: `Squad.Agents.AI` 2.0.0 puts `--allow-all` back after the host removes it. The SEC-02 control is to never set `CliPath` and to refuse to start when `COPILOT_CLI_PATH` or `COPILOT_SDK_DEFAULT_CONNECTION` is set. The row is now superseded pending WB-011.
- On Windows, a directory redirection can be a junction as well as a symlink. Confinement tests for directories need both cases.
- Worktree sandbox: `gh` calls get rewritten to `rtk gh`, and the classifier asks for the call to be sent again with exactly that input. Write PR bodies to a file with the Write tool. A heredoc combined with git in one command is refused.
- The SEC-11 gap and the traversal-roster gap in the checklist may be closed by PR #120. I left them for the Lead.
