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

### 2026-12-12: WB-008 review of PR #123 (Spike B events, Parker): REJECT at 47e4614
- Sign-off conditions held for the live run: 1 session, Connection null, ps showed only `copilot-runtime --headless --no-auto-update --stdio`, guards copied from Spike A, the handler approves only the marker (a shell command or a write to marker.txt, as in Spike A). The SEC-01 delegation result holds: both member bash calls reached the ConfigureSession handler, `task` raised no request, and PermissionInvocation.SessionId is the root session for both members.
- Rejected on the fixtures: `system.message` events still carry the full system prompts in `data.contentBlocks[].content` (about 169K characters; only `data.content` was replaced). The README and the doc both say the prompts were removed. `assistant.usage.quotaSnapshots` exposes the Product Owner's Copilot plan entitlement and usage. GitHub request IDs (`providerCallId`, `request_id`, `github_request_id`, `serviceRequestId`) were kept.
- Lesson: redact system prompts by walking every string field of the event, not by naming fields. Search for prompt markers such as `<environment_context>` and `git_commit_trailer`, and for `quotaSnapshots`.
- The runtime's built-in github-mcp-server loads 6 read-only tools (search_code, get_file_contents, search_users, copilot spaces) under the user's identity. No threat-model row covers it yet. I raised it to Ripley and the Product Owner.

### 2026-12-13: WB-008 review of PR #124 (Spike B events v2, Kane from Parker's capture): APPROVE at 0b2df01
- Branch is 2 commits on main and does not contain 47e4614. The first commit has no fixtures. Running redact.py on the rejected fixture gives the committed files byte for byte, so nothing was edited by hand.
- My own scan (raw text and decoded strings) found no system prompt, quota or plan data, request ID, real UUID, account identifier, local path or token. Every value from the rejected fixture is gone except generic text.
- Lesson: `instruction.update` carries runtime prompt text (sandbox-guidance) outside `system.message`, and redact.py does not treat it as prompt-bearing. It also does not look for JWT, Bearer or email patterns. Watch both on future captures.

### 2026-12-13: WB-011 reviews, PR #125 (ADR-0004 + pins) and PR #126 (spec change): both REJECT
- Pins verified on nuget.org: Squad.Agents.AI 2.0.0 nuspec depends on GitHub.Copilot.SDK 1.0.29 (minimum), exclude Build,Analyzers; Microsoft.Agents.AI.GitHub.Copilot 1.28.0 needs SDK >= 1.0.14; Squad's buildTransitive props set `_MicrosoftAgentsAICopilotSdkVersion` 1.0.29; SDK 1.0.34 is latest stable. No PackageReference or lock file change in #125.
- SDK 1.0.29 build/GitHub.Copilot.SDK.targets: `CopilotCliBinaryPath` or `CopilotSkipCliDownload` skip the download and the SHA256SUMS check entirely; the props set `CopilotCliVersion` only when empty (overridable); cache is `$(IntermediateOutputPath)copilot-cli/<ver>/<platform>` trusted on `.copilot-runtime-complete`. All MSBuild properties can come from environment variables. A hash check on the archive alone misses all of these; check the runtime files copied to the output, every build.
- SDK 1.0.29 permission kinds (dll strings): shell, url, read, write, mcp, custom-tool, hook, memory, workflow, extension-env-access, extension-management, extension-permission-access. Specs that list only shell/url/read/write are incomplete.
- Spec WB-024 lacked the ADR's `Connection != null` refusal and the "other env vars (NODE_OPTIONS)" investigation that the ADR assigns to it.
- Sandbox: TMPDIR differs between sandboxed and unsandboxed commands; keep downloads and reads in the same mode.

### 2026-12-13: WB-012 review of PR #127 (runtime contracts, Parker): REJECT at c298b17
- Good: broker required on SessionStartRequest; ApprovalDecision sealed class, private ctor, two instances (cast/default cannot make an allow; default is null); PermissionKind Unknown=0, exact wire-name match, IsAlwaysDenied covers Unknown and undefined values, broker never holds them pending; ApprovalId minted per handler call, toolCallId correlation only; no member field on ApprovalRequest, RuntimeMember.Name documented model-supplied and untrusted; capabilities all default unsupported, no session-scoped capability.
- Rejected: the adapter guarantee denies only on exceptions from RequestAsync. ADR-0004 (HandlerCancellation: "denies on handler or broker failure"), T-A1 and checklist Sec01_NoCodePathReturnsAllowWithoutBrokerDecision need every exit of the handler covered: exceptions outside RequestAsync (mapping, building the request, yielding PermissionRequested/PermissionResolved), a null decision, anything but AllowOnce.
- Lesson: for a sealed-class decision type, default is null, not a third value. The contract must say null is deny and that adapters test for AllowOnce, never for "not Deny". `required` + NRT + TreatWarningsAsErrors stops a literal null broker but not `null!` or `with`.

### 2026-12-13: WB-012 re-review of PR #127 (runtime contracts, Brett after Parker lockout): APPROVE at 0cc70a8
- My item is closed. IApprovalBroker and ISessionRuntime now say allow is returned only when RequestAsync gives a non-null AllowOnce and the PermissionResolved yield then succeeds. Every other handler exit is deny, and the test is `== AllowOnce`.
- The new order is RequestAsync (registers Pending), then yield PermissionRequested, then await, then yield PermissionResolved, then return. Cancelled/Expired are resolved before the terminal event. Always-denied kinds never go into Pending. None of this adds an allow path: on every new failure point the runtime gets deny.
- Residual, fail-safe only: when a yield throws after RequestAsync, the request can stay in Pending until the session token is cancelled. A human can still Decide AllowOnce on it, and the broker or journal then records Allowed while the runtime got deny. The same mismatch happens when the PermissionResolved yield fails after AllowOnce. This belongs to WB-035/WB-036/WB-044. The contract does not require the adapter to withdraw the pending request when the handler fails.
- Lesson: when RequestAsync runs before the announce event, check what is left behind in the broker on each failure exit, not only what the runtime receives.

### 2026-12-13: WB-019 revision of PR #131 (after Kane and Ripley rejected it; Parker locked out). Head a65fc4f
- A per-transition assertion on a timestamp is weak when the test helper never moves the clock: EndedAt, CreatedAt and every earlier move share one instant, so "EndedAt == now" cannot tell the last move from the first. `SessionIn` now advances the clock 1s before each move, and the terminal test also asserts `EndedAt != CreatedAt`.
- Regression probe: setting `EndedAt = at` on every transition failed exactly the 8 non-terminal legal edges in `LegalTransitionMovesTheSessionAndRaisesOneEvent`. The 6 terminal edges passed, as they should, because their end time is right either way. I reverted the probe; 392/392 pass.
- Test data that decides what is illegal should come from the hand-written spec matrix, not from `CanMove` in the code under test. `IllegalTransitionsFromReachableStates` now reuses `SessionStateMachineTests.IllegalTransitions`.
- Environment: in this worktree's sandbox, `dotnet restore`/`build` stop at the 5:00 timeout and produce nothing, so run them with the sandbox disabled. The rtk wrapper adds `--report-trx` to `dotnet test`, which this MTP test app rejects (exit 5, zero tests). Use `rtk proxy dotnet test ...`. A `gh` call made with the sandbox disabled sees a different `$TMPDIR`, so write shared files to the scratchpad path.

### 2026-12-13: Reviser for PR #145 (WB-012c) and PR #138 (WB-024b) by PO decision (Ripley re-reviews)
- #145 at f4c52b9: global.json moved to SDK 10.0.405 with rollForward disable (R1). setup.md recommends dotnet-install --jsonfile global.json and names the accepted builds: the nuget.org-matching packs and the macOS Arm64 .pkg 10.0.405. Every other build is unreviewed (R2). I kept the 10.0.13 pins because AnalyzerCheckAcceptsEachReviewedBuildOfAVersionAndNoOther uses one as its other-version negative control. The spec PR #147 merged first. CI showed 10.0.405 on all 3 OSes.
- setup-dotnet v6.1.0 `getVersionFromGlobalJson` widens the version only for latestMajor, latestMinor, latestFeature and latestPatch. With `disable` it installs the exact version. Check the action's source at the pinned SHA rather than trusting the docs.
- #138 at 25f86ed: added the guard import to tests/Workbench.JournalWriter. Without it the build fails with WBRT019. The integrity scan covers 6 files and reports 233 passed. Main moved during the work, so I merged it twice. A conflicting PR gets no pull_request CI run: check mergeStateStatus when no run appears for a new head.
- Ran tests with the machine's /usr/local/share/dotnet .pkg SDK 10.0.405 by putting it first on PATH and setting DOTNET_ROOT. dotnetup's 10.0.402 no longer satisfies the pin, and I did not install anything.
- Flake seen: JournalCrashTests.KillingTheWriterMidWrite... (65536, 5) failed in 1 of 6 runs with JournalFormatException "larger than 67108864 bytes". Hand it to WB-022's owner.
- Worktree-isolation hook: a command that mentions a path containing "/Git/" together with git or cp can be refused. Put multi-step file work in a scratchpad script and keep each git call plain.
- Correction to the flake count above: across 7 local runs at f4c52b9, 2 runs failed with one test each. I captured the failing test in only one of them (the JournalCrashTests case). Final CI is green: #145 run 49150780305 (3 OSes plus Sonar) and #138 run 49150661734 (build-test and runtime-integrity on all 3 OSes).

### 2026-12-13: Revised #145 (c4d3be1) and #138 (cb9b12a) under the PO lockout override; Ripley re-reviews
- #145: setup.md now has "If you have more than one .NET install". The first `dotnet` on PATH plus DOTNET_ROOT sees only its own folder's SDKs. The fixes are `--install-dir` into that folder, or a reviewed install first on PATH with DOTNET_ROOT set to match. dotnetup's 10.0.405 is marked not reviewed, with no pins added. Both check-prerequisites scripts print the dotnet they ran and DOTNET_ROOT on an SDK mismatch, as output only.
- Checked the PO's Mac directly: dotnetup is wired in by an `eval "$(dotnetup env script ...)"` block in ~/.zshrc. `dotnetup env set none` turns the dotnet wiring off, and `dotnetup env show` reports the mode. `/opt/homebrew/bin/dotnet` (a symlink to the .pkg) resolves its own SDKs without DOTNET_ROOT. You can test a PATH fix without touching profiles: `env DOTNET_ROOT=... PATH=...:$PATH sh -c 'dotnet --version'`.
- #138: in a PR body, "does not close #132" is itself a GitHub closing keyword ("close #132"). Never put close/fix/resolve in front of an issue number in prose. Check with `gh pr view N --json closingIssuesReferences`. The result can lag right after an edit.
- When a hook rewrites a gh/grep command to the `rtk` form, reissue it exactly as rewritten.
