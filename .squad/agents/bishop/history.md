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

### 2026-12-18: PR #199 review (#187 stop mid-spawn, Parker): REJECT at 9383d04
- Waiting for the turn to finish before the sweep is correct when the turn finishes inside the bound. The late path is the weak spot: it sweeps once, only when the turn finishes, and discards any survivor without reporting it. A child spawned while the turn never finishes is never swept. The held gate makes later starts wait with no bound.
- SDK 1.0.29 has no CopilotClient auto-restart (the only "restart" strings are MCP ones), so nothing else spawns a matching child while the gate is held.
- Lesson: when a fix hands a lock to a fire-and-forget task, check what that task does with its failures. It also needs a bound that ends with a refusal rather than an indefinite wait.
- No ilspycmd on this machine, so I could not check the SDK's spawn call chain myself.

### 2026-12-18: PR #200 review (ADR-0004 inline-spawn addendum, Ripley): REJECT
- Ripley's ilspycmd 11.3 is at $TMPDIR/ilspy/ilspycmd (/var/folders/.../T/ilspy). Use `-t GitHub.Copilot.CopilotClient` (namespace GitHub.Copilot, not GitHub.Copilot.SDK). A full decompile of the SDK takes more than 3 minutes.
- I confirmed the chain from my own decompile. 3 of the 4 hashes match. R1: Microsoft.Agents.AI.Abstractions holds AIAgent and DelegatingAIAgent, but it had no hash and nothing in the pin-bump triggers covers it.
- Lesson: check that every assembly in an evidence chain has a hash and a re-verification trigger, transitive ones included.

### 2026-12-18: PR #200 re-review (Brett's revision 627e4f5): APPROVE
- R1 met: the Abstractions 1.28.0 hash is recorded (81e4beab...), and all 4 hashes match my recompute from ~/.nuget/packages. Abstractions is on the trigger list (transitive, check the lock-file diff) and in "Consequence if violated". Item 1 now requires bump PRs to record the new hashes. Only the ADR file changed.
- `squad lockout approve` needs `--reviewer <name>`.

### 2026-12-18: PR #194 re-review (#180 journal race, Ripley's revision): APPROVE at 1d265ae
- R1 met by a drain plus a safety net. CloseAsync waits on a Drained TCS (set in the pump's finally, before SettleAfterEndAsync, so there is no self-wait), bounded at 30 s. A broker Allowed with no report is journaled as "unconfirmed", never as cancelled. The journal persists only the TranscriptEntry text, not the synthetic event's Outcome.
- Probes: without the drain, the new test fails with "unconfirmed". With the old mapping, both allow rows fail. Each safeguard has its own test. 1377/1377 pass.
- Lesson: when a fix adds a wait inside a close path, check whether the close can run on the thread that sets the signal. Waiting on a TCS set in a finally, rather than on the task, avoids that deadlock.

### 2026-12-18: PR #199 re-review (#187, Ripley's revision): APPROVE at f0b46ec
- N1 fixed by a try/finally around the settle and the first sweep. N2 fixed by always waiting the full interval once the turn has ended, plus ForceYielding. Probes showed each N2 half is needed. All 3 new tests fail against 53693a3's production code. CI is green on 3 OSes, and the off-macOS test ran on Linux and Windows.
- Lesson: after a source probe, rebuild before running `dotnet test --no-build`, or the probe binary runs. I got 5 false failures that way.

### 2026-12-19: #205 docs, SEC-01 row after #194 and M2-exit status note on the #47 review (PR #206)
- I checked the code before writing the outcome rule. #194's PR body says an allow is "journaled as cancelled", but the merged code (TranscriptRecorder.Unconfirmed, ApprovalJournalRaceTests InlineData) journals it as **unconfirmed**. Trust the code and the test data over a PR description.
- The race tests live in `ApprovalJournalRaceTests.cs` but are reported under class `ApprovalJournalTests` (a partial class). Give the file path in the checklist so a reader can find them.
- `dotnet test` in this worktree fails with WBRT001 when `COPILOT_CLI_INSTALL_EVENT_DIR` is set in the agent environment. Run `env -u COPILOT_CLI_INSTALL_EVENT_DIR rtk proxy dotnet test --project ... --filter-trait "Security=SEC-01" [--list-tests]` with the sandbox disabled. SEC-01 in Workbench.Tests: 10 tests, all pass.
- `gh` in the sandbox fails TLS verification (OSStatus -26276), so run it with the sandbox disabled.
- Status notes on a snapshot review go in a blockquote under the heading, so the body stays byte-identical below it.

### 2026-12-19: #195 homoglyph position (with Ripley): option 3 for v0.1.0
- Accept the risk, which needs fresh PO acceptance (the #179 acceptance covered M2 only). No spec-change: SEC-10's spec text is unchanged. Follow-ups: threat-model section 8 row plus the checklist sentence (on #210), and an M4 issue to flag non-ASCII URL hosts with the IdnMapping punycode form.
- Lesson: for confusables, work out where a lookalike actually changes what runs. Lookalike command names just fail and lookalike paths are different files, so URL hosts are the real case. ASCII typosquats cap what any homoglyph defense can do.


### 2026-12-19: #208 fail-closed self-check (retro action), PR #213, Ripley reviews
- Added a "Security-path self-check" section to .github/pull_request_template.md (two items plus a table: branch or guard, test, safe outcome, fail-first record), a reviewer-protocol subsection under Review Gates in .squad/routing.md, docs/security/fail-closed-self-check.md, and a short pointer in CONTRIBUTING.md.
- The reviewer-protocol skill exists in three copies (.github/skills, .claude/skills with a "Managed file" header, .squad/templates/skills). All of them are Squad-managed and `squad upgrade` overwrites them. Team-owned reviewer rules belong in .squad/routing.md, which squad-triage.yml parses only for tables whose header has "work type", so a prose subsection is safe there.
- I avoided docs/security/checklist.md because open PRs #206 and #210 edit it. Check open PRs for file overlap before choosing where to put shared docs.
- The last done-when item (#49, #51 and #53 fill in the self-check) is post-merge. When I review those PRs, I check the table, read each test to see that it reaches its branch, and repeat fail-first on at least one guard myself.
- In this worktree, gh and git push need the sandbox disabled because sandboxed TLS verification fails (x509 OSStatus -26276).

### 2026-12-19: PR #211 review (#204 flaky concurrent-approvals test, Kane): APPROVE at a419128
- The change is test-only. The new helper waits on the session's own PendingApprovals (3, then 1) and fails after 15 s. It never decides and never catches. The PR head passed 30 of 30. A RuntimeEventMap mutant (PermissionResolved ignores otherPendingApprovals) failed 10 of 10. All 7 CI checks are green.
- ToInfo lock-free read: not a security issue. SessionInfo feeds only the display (row group, SessionText, tray), and ApprovalBroker gates approvals. SessionChanged builds ToInfo inside Move, under the recorder's lock. Polled torn reads give (AwaitingApproval, 0) or (Running, n>0), and both still give NeedsYou=true.
- Lesson: to judge a torn read, list every interleaving and check which way each one errs. If they all over-report "needs you" and none feeds a gate, it is a precision issue, not a security one.
- Running the xunit v3 binary directly (tests/Workbench.Tests/bin/Debug/net10.0/osx-arm64/Workbench.Tests -method "*Name*") is quick for loops. Put the worktree in the scratchpad and remove it afterwards (git worktree needs the sandbox disabled).

### 2026-12-19: PR #210 review (#195 Zs escaping + homoglyph residual-risk docs, Lambert): APPROVE at 58a77f3
- The change is a single category added to `ApprovalText.IsHidden` (SpaceSeparator, with U+0020 excluded first). All Zs code points are BMP, so the `char` category lookup is enough. Because the card and transcript already funnel through `MakeVisible` (checked the VM constructors, NeedsYouFeed, both axaml binding lists, TranscriptRecorder.ApprovalRequestText), a category added here reaches every consumer.
- Probe: deleting the SpaceSeparator line fails 49 SEC-10 tests. Head: 56/56. `sed -i ''` to edit, then `git checkout -- src` to restore, works fine in a scratch worktree (`git fetch origin pull/N/head:<branch>` plus `git worktree add`, both with the sandbox disabled).
- Docs-vs-decision check: compare each clause of the PO decision (option, scope, revisit, spec-change, follow-up, unscheduled item) against the row and the checklist. Also confirm the acceptance is posted on the issue before "Closes" is valid. GitHub drops the comma in "8. Out of scope, and why", so the anchor is `#8-out-of-scope-and-why`.
- Agent assistant text (`TranscriptRecorder.Prepare`) is redacted and capped, never escaped. That predates #210 and is noted as an advisory for WB-056/#197.
- `gh issue view` cannot combine `--comments` with `--json`. Use `--json comments`.

### 2026-12-19: PR #219 review (#197 SEC-10 test gaps, Kane): APPROVE at cb2c083
- The journaled request entry has 4 model-supplied fields (Title, CommandDisplay, Paths, Urls). Kind is the PermissionKind enum, and RuntimeKind and ToolCallId are not journaled. My fail-first runs on Paths, Title and URLs (one field written raw each time) failed only the new test, 31/32. The new test is the only SEC-10 guard on journal escaping.
- Found while reviewing (advisory, production, predates the PR): Paths and URLs are joined with ", " and MakeVisible does not escape commas. A path "a, b" journals the same as two paths, so the FR-23 record is ambiguous. Lesson: a "reads back to the exact text" test that splits on a separator proves it only for inputs without the separator. Check whether the separator itself is escaped.
- Judging "all classes in every field": when every field goes through one shared escaper, field coverage plus per-class theories cover the matrix by composition. A full field-by-class matrix is advisory, not required.
- Probe loop: `sed -i ''` on TranscriptRecorder.cs, then `dotnet build` of the test project, `dotnet test --no-build --filter-trait "Security=SEC-10"`, and `git checkout -- src`. Rebuilding before each `--no-build` run avoided stale-binary false results. Another reviewer's worktree may already exist at the same name under /private/tmp/claude-501. Use the scratchpad path and remove only your own worktree.

### 2026-12-19: PR #218 review (#59 Info tab, git context without git, Lambert): REJECT at a921c1d
- R1: `SanitizeRemoteUrl` misses git's remote-helper form `<transport>::<address>`, so `gcrypt::https://user:TOKEN@host/...` and `persistent-https::https://TOKEN@host` come back with the token. The prefix fails the scheme check, and the scp-like branch only looks for `@` before the first `/`. R2: the #208 self-check table is missing, and a few catch and `gitdir:` control-character branches have no tests.
- Sound: no process; only the 4 fixed files, through RegularFile with a 64 KiB cap; includes not followed; `.git` link not followed. The journal path is app-controlled (journal dir plus session id), opened through LaunchDirectoryInfoAsync. Every value goes through MakeVisible.
- Fail-first: following the `.git` link fails 1 test. File.OpenHandle in place of RegularFile fails the HEAD-link test and the FIFO test. The FIFO test fails at 30 s through Task.WhenAny and doesn't hang.
- Lesson: for URL credential stripping, probe a table of forms: `transport::url`, `/`, `?` or `#` in the password, `:/\`, upper-case scheme, percent-encoding, `file://`, scp with a password. A throwaway xunit Theory file in the scratch worktree, run with `--filter-class`, takes about a minute. "Pointer can go anywhere" (gitdir/commondir) is acceptable when only fixed names are read and the output is strictly parsed, since git allows it too. The real residual risks are network paths (UNC on Windows; /net autofs is not in this Mac's auto_master) and missing ownership checks above home.
- PR #213 (self-check template) was still open, but #208 is a released retro action, so I applied it anyway.

### 2026-12-19: PR #215 review (#51 config reader + ConfinedFile, Parker): REJECT at b6be99f
- R1: the `SquadConfigReader.Hint` guards (4096-character cap, NUL drop on teamRoot/stateLocation/projectKey) have no test and no self-check row. With both removed, 198/198 still pass. #208 requires fail-first for every new guard.
- Sound: realpath on each segment, then an O_NOFOLLOW/O_NONBLOCK/fstat open, then the open handle's path re-checked. Fail-first repeated on both the realpath guard (3 tests fail) and the handle re-check (only the folder-swap test fails). OpenedFilePath: macOS uses fgetattrlist ATTR_CMN_FULLPATH (not variadic; returns /private-resolved paths), Linux uses /proc/self/fd, Windows uses GetFinalPathNameByHandleW on both the file and the root. That also closes RegularFile's Windows attribute-then-open window.
- Hard links are a confirmed residual risk: `ln` of an outside file into .squad gives Found. Neither realpath nor the handle path can detect it. Possible mitigation: refuse st_nlink > 1 in RegularFile's fstat. Record it in the #61 report.
- Lesson: when a PR's self-check table looks complete, mutate every filter on untrusted data that the table leaves out, not just the rows it lists. Size caps and character drops on "untrusted hint" fields are easy to miss.
- Probe method: a throwaway test file in the scratch worktree. P/Invoke in tests trips CA2101, so shell out to /bin/ln instead. Check the Windows job log's skipped list to confirm that Windows-only tests actually ran.

### 2026-12-19: PR #222 review (#196 member-name label in the transcript, Lambert): APPROVE at d8893b5
- In production, only dispatch events carry a name: `CopilotEventTranslator` builds `RuntimeMember(agentId, null)` for every other event. So the attribution block is defence in depth for now. `TranscriptRecorder.Make` leaves `MemberName` null on dispatch entries, so a dispatch row never shows the name twice.
- To find every display surface for a model-supplied field, grep the record property, the view-model property and the axaml bindings, then check notifications (`NotificationText` carries only kind and project), the tray, the CLI (`[Kind] Text`) and ToolTips. Also check the automation peer: without `AutomationProperties.Name`, a ListBoxItem's peer name falls back to the item's record `ToString()`, which is a raw dump of every field.
- Advisory pattern: an inline `<Run>` layout lets a name with plain spaces forge the next field ("  Runtime kind: x"). Escaping does not stop this. Only a separate line or block does.
- Probe trap: if a mutation leaves a now-unused `using`, the build fails with IDE0005, and `dotnet test --no-build` then quietly runs the previous binaries. Check the build line before trusting a mutation's result. Keep the using referenced, for example `?? ApprovalText.ReportedNameLabel`.

### 2026-12-19: PR #216 security review (#209 spec-check.sh, after Brett's c930726 injection fix): REJECT at e578479
- R1: the live-issue awk splits `gh issue list` output on a `\036ISSUE\t` header line and writes `$WORK/live/<c[2]>.body` without checking c[2]. The repo is public and `--state all` returns outsider issues, so an issue body containing a forged header with `../` in the number field writes or truncates `*.body` files outside the scratch directory. Reproduced with the suite's fake gh: it created `$TMPDIR/ESCAPED-BY-ISSUE-BODY.body`. That awk's exit status is also ignored, so a crash can end in "No drift found", exit 0. I did not confirm that GitHub stores U+001E, because I did not open a test issue on the public repo.
- Sound: c930726 sends no link text to a shell (awk resolves paths, bash runs a quoted `[ -e "./$p" ]`, getline opens only regular files). There is no eval, system(), |getline or pipe print, and every format string is constant. Brett's tests against bf9b11b give 64 passed, 7 failed (6 PWNED markers). My fail-first: removing the outside-repo guard fails 5 tests, removing the control-char guard fails 1.
- Lesson: after an injection fix, follow every other untrusted stream to every sink, not just the one that was reported. A record separator in a text stream can be forged by any field that is printed raw inside it. Check whether a field can contain the separator, and whether a parsed field ends up in a path, before thinking about execution.
- CI rule for scripts that run from the PR head: use the pull_request trigger only (never pull_request_target), with GITHUB_TOKEN limited to contents:read and issues:read, no secrets, and the job non-blocking. A PR can rewrite the script, so a privileged token amounts to running the PR's code with that token.
- Probe method: copy the test file up to `# --- tests`, point HERE at the worktree, drop the cleanup trap, append one setup/run case. Remember /tmp is a symlink to /private/tmp, so `..` resolves physically: count the segments from the real path.

### 2026-12-19: PR #214 review (#163: Core exposure, Model on StartSessionRequest, App detector and recent folders; Parker and Lambert): APPROVE at 018a9d5
- The refusal comes before the Session constructor, after only pure checks. The model gets three layers: StartSessionRequest init, SessionStartRequest init, and the Copilot adapter's own refusal. Repository agent selection is T-R6 and T-R7, and ProjectFile was already hardened in WB-023.
- Fail-first: refusal made `false &&` gave 1 fail. The App `!CanChooseModel` guard made never true gave 1 fail. Removing the recent-folders cap gave 1 fail. Unmodified, 81 of 81 pass. Lesson: `if (false)` trips CS0162 under warnaserror and the build fails silently, so `--no-build` then runs the stale binary. Use a non-constant always-false condition such as `&& x.Length < 0`, and check the build's Error(s) line.
- A probe with a file-based `dotnet run p.cs` (.NET 10) in the scratchpad confirmed two things in about 30 s. FileInfo on a FIFO reports Exists=true and Length=0, and File.ReadAllBytes then blocks. FileMode.Create follows a symlink and truncates its target. "Exists plus Length cap plus ReadAllBytes" is not FIFO-safe. Only RegularFile is.
- Classifying TB5: files in the user's data directory are trusted (threat model TB5, section 8 excludes same-user processes), so FIFO and symlink gaps there are advisory, not REJECT. Before calling it a gap, check whether a sibling store (SettingsStore) has the same pattern.
- Folder paths are shown raw in several App places (Recent ComboBox, SessionRowViewModel.Folder). Only NeedsYouFeed escapes them. This predates the PR. It is a candidate for a WB-056 or #195 follow-up.

### 2026-12-19: PR #223 security review (#49 Squad CLI locator and bounded runner, Brett): REJECT at cb0cebd
- R1: `ChildEnvironment.Reduce` keeps `NODE_OPTIONS`. With `#!/usr/bin/env node` and the project as working directory, a relative `--require ./evil.js` in the user's environment runs code planted in the project. I reproduced it in the shell (`env -i ... NODE_OPTIONS=... /abs/squad`, run from the project). R2: Windows CI fails because a `windows: false` unit test uses "/usr/bin", which `Path.IsPathFullyQualified` rejects when the test runs on Windows.
- Lesson: when a PR defends "user environment holds a relative reference, project supplies the code" for one variable (PATH), list every variable the child's loader reads that can hold a relative path: NODE_OPTIONS (--require/--import), NODE_PATH, NODE_EXTRA_CA_CERTS, LD_PRELOAD. Cross-check against `LaunchGuard.RefusedEnvironmentNames`, which already lists NODE_OPTIONS as code injection.
- Lesson: unit tests that pass an `os` flag (e.g. `windows: false`) still run `Path.IsPathFullyQualified` for the host OS. Check the Windows job log for these, not just the security tests.
- Fail-first: the secret-name drop alone fails 12 tests (Brett's 19 also removed the prefix drop), the prefix drop alone fails 5, the locator shim refusal fails 2. Mutating with `name.Length < 0 &&` avoids unused-using build traps.
- Sound and reusable for #50 and #78: absolute PATH entries only, plus RealPath as a second layer. AppExecLink aliases fail closed because the open fails. Kill(entireProcessTree) does not catch daemonized descendants; it is bounded by the pipe grace period.
- The CI job log API needs `--allow-escape-sequences`. `gh run view --log-failed` returns nothing while other jobs in the run are still going.

### 2026-12-19: PR #224 spec-change security review (#181 approval card payload for Write and MCP, Ripley): REJECT at 3e624c6
- R1: the rule "Diff when sent, else NewFileContents, else FileEdits; deny-only when none is sent; sent and empty can be allowed" fails because `diff` is a required string in the bundled runtime's schema (copilot-runtime 1.0.107 `session-events.schema.json`, PermissionRequestWrite required: kind, intention, fileName, diff, canOfferSessionApproval). An empty diff becomes an allowable "sent and empty" payload, the fallbacks are never reached, and FileEdits, the only field documented as complete, carries before.path and after.path (moves, several files) beyond fileName.
- Accepted: the 2,000-character preview with "Show all" required before "Allow once" and a 262,144-character ceiling; the sandbox bypass warning and never calling grantPathForRequest; MCP args as escaped JSON with the display name labelled; cut before escaping with an app-text marker (#217); no payload text in the journal.
- Threat-model T-A4 pointer, the section 8 "shown is not read" row and the SEC-10 checklist line are follow-ups for the #181 implementing PR. Check them there.
- Lesson: for any spec rule that turns on "field sent or not", check the wire schema's required list, not only the C# XML docs. A required string can never be "not sent", only empty. The bundled runtime's typings are at src/Workbench.Cli/obj/<cfg>/net10.0/osx-arm64/copilot-cli/1.0.107/darwin-arm64/copilot-sdk/generated/session-events.d.ts and schemas/session-events.schema.json. They show nullability and nested fields (for example PermissionWriteFileContent.path) that the XML docs leave out.
- Gate advisories to check in the code PR: the gate lives in the view model's allow command, keyed by approval id (not IsEnabled or a recycled container); it applies to both card surfaces; render cost at the ceiling after escaping (invisible characters expand about 10x, T-A8); MCP args rendered losslessly.

### 2026-12-19: PR #224 spec-change security re-review (#181, Brett as successor): APPROVE at 504c5b4
- All three R1 items are met: an empty diff counts as not sent; every fileEdits before and after path is shown under the per-field 2,000-character refusal (`CopilotPermissionHandler.MaxTextLength`, refuse unseen and deny, so a long path fails closed); 5.2 quotes the diff required list and says diff is not documented as complete. The folded advisories are correct.
- Ruling: no unkeyed payload SHA-256 in the journal (an offline guessing oracle for short secrets). Any digest is a keyed MAC with its key kept away from the journal, added via a spec change.
- Advisories carried to the code PR: deny-only on a source mismatch (an empty newFileContents next to non-empty fileEdits); a FileEdit with neither side is malformed and deny-only (the schema says "at least one side" but does not enforce it); bound the count of fileEdits paths (same as PossiblePaths in #47); managedApprovalRequired is not in 5.2.
- Lesson: when reviewing a preference order between preview fields, separate attacker-controlled divergence from runtime-bug divergence. Fields the runtime computes from one planned operation can only disagree through a runtime bug, which makes that an advisory, not a REJECT. Check the schema's prose constraints ("at least one side") against what it actually enforces (no anyOf or minProperties).
- The 2,000-character path refusal lives in code and docs/security/m2-approval-path-review-47.md, not in the spec text. Check where a cited rule is defined before accepting a reference to it.

### 2026-12-19: PR #215 re-review (#51 config reader, Brett as successor to Parker): APPROVE at fa4ad59
- R1 cleared. fa4ad59 only adds tests (SquadConfigReaderTests.cs, +64). Each of the four theories runs once per hint field, so each `Hint(Last(top, ...))` call site is covered. My fail-first: removing the NUL guard, removing the upper bound, and an off-by-one cap (`<`) each failed exactly 3 tests, quickly. CI was 7/7 green.
- Trait judgment: a test gets `[Trait("Security","SEC-nn")]` only for a requirement it proves, not for one it later feeds. Sanitizing a value for a downstream issue (here SEC-08, owned by #55) earns no tag. A tag would make `--filter-trait` report coverage that doesn't exist. Hold #55 to confining the hints itself and tagging SEC-08 there.
- Lesson: on boundary guards, also probe a cap that is too tight (`<=` changed to `<`). A test "at the cap is kept" earns its place only if that mutation fails it.
- Re-review checklist: `git diff --stat old new` shows the scope (product code unchanged?), then the PR's file list, then fail-first, then CI at the exact head SHA. Waiting on CI: one background poll loop on statusCheckRollup with a cap, not repeated foreground sleeps.

### 2026-12-19: PR #226 CI-security review (#207 concurrency repeat-run workflow, Kane): APPROVE at 9d344ad
- Sound: pull_request only, contents:read, plus pull-requests:read in the select job only. Event values pass through env: (labels via toJSON into jq). The pins match ci.yml. No secrets. persist-credentials:false and no GH_TOKEN in the repeat-run steps, so the failure-only artifact holds only test output. The bounds are a 30 min job cap, a 900 s loop budget and a 5 min per-run --timeout.
- Gating probe method: extract the `run: |` block with awk (from the `id: decide` line to the first blank line, stripping 10 spaces of indent). Run it with a fake `gh` on PATH, GITHUB_OUTPUT set to a file in the scratchpad (sandbox mktemp in $TMPDIR failed; use a scratch-local file), and env per case. Mutate each rule with sed and check that the sed applied before trusting a "no FAIL" result. Here 13 cases passed unmodified, and each of the 3 rule removals failed its own cases.
- Live evidence: the job log header lists the effective GITHUB_TOKEN permissions. `gh api --allow-escape-sequences repos/<o>/<r>/actions/jobs/<id>/logs` works for a completed job while the run is still in progress. `gh run view --log` does not.
- Advisories worth reusing: if a skippable job (an `if:` on a select output) is ever made a required check, the skip counts as passing. Check branch protection (`main` has none today). Catting PR test output into the runner lets workflow commands in it take effect. That is harmless under a read-only token, and `::stop-commands::` makes the output inert.

### 2026-12-19: PR #218 re-review (#59 Info tab git context, Parker as successor to Lambert): APPROVE at c07294d
- R1 is cleared. The helper prefix is now peeled in a loop using git's transport rule. Probing 42 forms, including nested helpers, ssh/scp passwords, %40, IPv6 with user info, file://, NBSP/ZWSP/tab/newline, and continuation lines, leaked nothing that git would treat as userinfo. insteadOf is not followed (FindRemote reads only remote.*.url and branch.*.remote), so a rewrite base that holds a token never reaches the output.
- Ruling on residue: forms the sanitizer shows unchanged, such as `u:PW/x@host:path`, `x_y://u:PW@h`, `https://u:123/PW@host` and UNC paths, are not leaks, because git's own parsers (url_is_local_not_ssh, the is_urlschemechar helper rule, credential_from_url taking userinfo only before the first `/?#`) never read userinfo there. Judge a credential stripper against the consumer's parser, not against what a human might have meant. The "meant" cases are advisory (fail closed on a leftover `@`).
- SEC-13 ruling: it is the wrong tag for on-screen credential stripping. SEC-13 is T-L1, "leaves the machine". Not blocking. Ripley should add a checklist row for M3 risk 11 and retag. The SecretRedactor/log tests also carry SEC-13, which holds up better there because of the T-L2 link.
- Fail-first on 7 guards: 9, 4, 1, 1, 1, 1 and 2 failures, all fast. A sed pattern on `target.Any(char.IsControl)` also hit TryParseHead, so check `git diff --stat` line counts after each sed mutation.
- Method: a throwaway xunit v3 Theory, where `ITestOutputHelper` lives in the `Xunit` namespace (no Xunit.Abstractions), then `dotnet test --no-build --output Detailed | grep " => "` to dump each input with its sanitized result. Windows job logs need `gh api --allow-escape-sequences .../jobs/<id>/logs`. Grep the skipped list for the new tests (3 skips on Windows here, with sound reasons).

### 2026-12-19: PR #216 re-review (#209 spec drift-check script, Lambert as successor): APPROVE at c3ef07f
- R1 cleared. Count-framed records (the --jq filter emits a header with the body's line count, and the parser reads exactly that many lines), a digits-only issue number before any path use, exit 2 on any unexpected header, count, duplicate, stray line or truncation, and a checked parse status.
- Lesson: to make a text stream impossible to forge, frame it by length, not by an in-band marker. Then check that producer and consumer count the same way. jq `split("\n")|length` (1 for an empty body) equals awk's LF-only records for CRLF, a missing final newline, U+2028 and NUL. NUL truncates awk *content* under BSD awk but not the record count.
- Lesson: `gh --jq` runs gojq, not jq. Tests that use real jq don't prove gojq behaviour. Run the real script with gh against live data, and diff it against the previous version's output.
- Lesson: `awk -v var=...` processes escapes, and gawk drops a trailing backslash where mawk and BSD awk keep it. Test helpers that pass literal text should use ENVIRON. Keep scratchpad builds of mawk 1.3.4 and gawk 5.1 (scratchpad/awk-mawk, awk-gawk) for dialect runs: `PATH=<dir>:$PATH`.
- Probe method that worked: extract the --jq filter and the parse awk from the script with sed, then drive them from a Python case table (hostile #77 followed by a normal #78; pass only if #78 parses exactly and no stray file appears). Faster and more precise than full-suite probes.
- Deferring is acceptable when the item is reachable only through the PR itself (symlinks, because the PR's script runs anyway) or affects display only (C1 controls).

### 2026-12-19: PR #223 re-review (#49 Squad CLI locator and bounded runner, Parker as successor to Brett): APPROVE at 6d75867
- R1 and R2 cleared. Loader variables are dropped by name, ignoring case, after `start.Environment.Clear()`. The windows flag now picks the PATH-qualification rule as well (it mirrors .NET PathInternal), and production on each host is unchanged. CI 7/7 green, and the new Windows tests ran rather than skipped.
- Probe with real node: `env -i PATH=... "NODE_OPTIONS =..." node -e 1` from a folder holding evil.js. On POSIX node matches the exact name, so names with padding or another case are not bypasses. Probe the consumer before calling a name variant a gap.
- New loader found: node reads `OPENSSL_CONF` at startup (relative to the working directory) and acts on `nodejs_conf`, and a provider `module = ./evil.dylib` is dlopened before any JS runs (a missing file aborts in InitializeOncePerProcess). Same class as NODE_OPTIONS. I made it advisory because no AC or recorded decision covers it. Add it to the M5 relative-value or allow-list work, along with an empty LD_LIBRARY_PATH entry (= the working directory for glibc ld.so, even for /usr/bin/env).
- Ruling: mirroring a list from another component plus a one-direction drift test (theirs is a subset of ours) is acceptable when the owners and purposes differ. The stricter side may diverge, the looser side may not.
- Fail-first: DYLD_ prefix 3, NODE_OPTIONS alone 6, the Windows non-.exe clause 3, the reader grace 1 at its 30 s bound. For a "stop reading" bound, check the failure takes the test's WaitAsync time and not a hang.

### 2026-12-19: PR #229 security review (#52 roster reader, Parker; stacked on #215 at d27adc1): REJECT at 3775efd
- R1: parse output is not bounded, although the read caps are. In team.md, `IsTeamSection` accepts `##Members` with no space but the section end needs `"## "`, and `TryTable` takes every pipe line in a section. So k headings followed by r rows give k*r members: a 48 KB file gave 9M members and 5.4 GB. In the block, hints are matched for every specialist against every hint row, giving S*H strings: 192 KB gave 2 GB live. At the caps the app is killed by out-of-memory when the Squad tab opens. R2: removing the charter-prefix clause in `IdFromCharter` leaves the suite green (#208).
- Lesson: a byte cap on the read is not a bound on the parse. For every parser of untrusted text, look for products of input sizes in its output: nested loops over two row sets, sections that overlap, and lists that are not de-duplicated. Also check that start and end delimiters use the same rule. Measure with `GC.GetTotalAllocatedBytes(true)` at moderate sizes and extrapolate to the cap. Never run the full-cap case on the user's machine.
- Sound: one test for each of the five link points. The Windows junction cases ran on CI (check the job log's skipped list). Of 21 charter traversal probes (encoded, U+2215/FF0F/2044/2024, NBSP, ZWSP, `\\?\`, `C:..\`), every one gives null or a single SEC-11-valid segment, because SEC-11 forbids separators, `:` and a leading dot. SquadPaths matches the old TrySegments and adds a stricter null/empty check. Fail-first: SEC-11 49, `..` 2, Refused warning 7.
- Residuals: hard links apply (an outside team.md hard-linked into .squad was read as the roster). Case-sensitive APFS does not apply when every segment is a literal. SEC-11-valid `CON` and `kane.` are a #53 note.
- Probe method: xunit v3 with MTP doesn't print ITestOutputHelper for passing tests even with `--output Detailed`, so append to a log file in the scratchpad instead. Suppress analyzers on a throwaway probe file with `#pragma warning disable` and an `.editorconfig` section for that file (`dotnet_analyzer_diagnostic.severity = none`). Sandboxed and unsandboxed commands get different $TMPDIR, so use the scratchpad for files shared between them.

### 2026-12-19: PR #215 second re-review (#51 config reader, Lambert as successor after Kane's REJECT): APPROVE at d27adc1
- Tests only (`git diff --quiet fa4ad59 d27adc1 -- src`). The cross-drive IsPathRooted refusal was proven on windows-latest through throwaway draft #227: the job log showed a 7 ms `Expected Refused / Actual Unreadable` failure. The IsInside Windows rows ran (they were absent from the skip list) and they discriminate: Ordinal comparison fails the case-folding row, and a prefix without a separator fails `C:\ab` against `C:\a`.
- Lesson: when one mutation PR removes two guards at once, check that the failures are independent. Trace which exception or branch each test reaches with both guards gone. Here, cross-drive went through ArgumentException, not IOException, and the sharing-violation path was not rooted, so neither removal masked the other.
- Lesson: verify a Windows-only fail-first from the job log yourself (`gh api --allow-escape-sequences .../actions/jobs/<id>/logs`, strip ANSI, grep `failed ` and `skipped `). Also confirm the mutation PR's base SHA equals the head under review.
- Advisory carried: `RealPath.Comparison` is OrdinalIgnoreCase on macOS, so on a case-sensitive APFS volume a case-only sibling of the root passes IsInside. It predates this PR and is low risk. Raise it if a later PR touches RealPath.
- Tooling: `git archive` into the scratchpad followed by `dotnet build` stalled for more than 5 minutes in the sandbox (likely restore), and `dotnet test --project` then complained about VSTest. For local mutation runs, use a real worktree created outside the sandbox, or accept CI or log evidence.

### 2026-12-19: PR #230 (#50 Squad health run and parse, Parker): REJECT at 27c679b
- Product code was clean: argv is constant, the parser is defensive, SEC-10 and SEC-11 hold, the IL isolation and no-HttpClient scans hold, and Dispose leads to #223's tree kill. The REJECT was a flaky test harness: FakeSquad's call log used File.AppendAllTextAsync from two processes started at once.
- Lesson: on POSIX, .NET FileMode.Append seeks to the end, without O_APPEND, under a shared flock (any FileShare other than None means LOCK_SH). Two processes appending to one file overwrite each other ("--version\n" over "health --json\n" leaves "son"). An IOException retry only helps on Windows. Fixes: FileShare.None (LOCK_EX) with a retry, or one file per writer.
- Method: loop the new test namespace 12 or more times, even when the first run is green. Here it failed 1 in 13. A shell repro that starts the built fake twice at once (`a & b & wait`) proves the race at once (124 of 150).
- Mutation pitfall: replacing a condition with `false` triggers CS0162 under -warnaserror. The build fails, and the test run then uses the previous mutant's binaries, which gives a misleading failure. Check the build result line before reading test results, and use a non-constant mutation (for example `x < -1000`).
- Fail-first: SEC-11 ids 1, depth cap 1, exit 0/1 3, Dispose cancel 2 (30 s WaitAsync bound and the 10 s hang test, no hang).
- CI logs: `gh api --allow-escape-sequences .../jobs/<id>/logs | sed 's/\x1b\[[0-9;]*m//g'`. The macOS red was FirstTurnClaimTests (#199 area), unrelated.

### 2026-12-19: PR #214 re-review (#163 Core detector and recent folders, Brett as successor): APPROVE at d19e87f
- Kane's required items are cleared. The DetectAsync catch-all fails closed: Unreadable state, CanStart requires Found, ProjectText is fixed, and no exception text is shown. `_detection` is cleared in finally before Dispose. Each guard has a named test, and it failed fast on mutation. The removed catch-all hit PumpUntil's 10 s deadline, which counts as a failure, not a hang. The finally clear is defence in depth: with the catch-all in place, only Render throwing could reach it.
- Ruling: "an existing file keeps wider permissions" (`UnixCreateMode` applies only when the file is created) goes to #225 as A1c. It is the same TB5 class as A1, and temp-file-plus-rename fixes both. Lesson: when a write path relies on create mode for confidentiality, ask what happens when the file already exists. A rename replaces the inode and makes this moot.
- Test fact: on Unix, .NET FileShare.None holding a file open is a reliable cross-OS way to make File.ReadAllBytes throw IOException (an exclusive flock, separate open file descriptions, same process). Mode 000 needs a probe-read guard for root.
- Environment lessons: (1) Never check out a commit in a `.claude/worktrees/agent-*` worktree that isn't mine. Another agent (on #59) reused agent-a70dfcf2e45ae1fb2 right after I checked it out, and my run used a stale binary. Make a scratchpad worktree instead: `git worktree add` runs outside the sandbox. (2) A sandboxed `dotnet build` sat for 5 min on restore, then printed "Build FAILED, 0 Error(s)" with no bin. Restore needs NuGet, so build outside the sandbox. (3) Outside the sandbox the build refuses COPILOT_CLI_INSTALL_EVENT_DIR (WBRT001), so use `env -u COPILOT_CLI_INSTALL_EVENT_DIR`. (4) `dotnet test` (MTP) crashes in the sandbox on its pipe. Run the test exe directly with `-class <FQN>`, and check the run's test count against the file so a stale binary shows up.

### 2026-12-19: PR #218 second re-review (#59 Info tab git context, Brett as successor after Kane's REJECT at c07294d): APPROVE at 61dc873
- Kane's leak (`https://[user:pa]/SECRET@host`) is closed. The bracket content must parse as IPv6, the address part only before '%', with the family V6 and the zone in unreserved characters. 53 probes showed no credential. A1 (`https://user:123/SECRET@host`) and the scp `user:pa/SECRET@host:r` form were deferred to #231.
- Lesson: my c07294d APPROVE missed that a character-set check on brackets is not a host check. `[user:pa]` passed because ':' is legal in IPv6. When a sanitizer's contract says "hidden unless it is a host", validate with the real grammar (a parser), not an alphabet. Probe each shape the contract names (bracketed, zone, port) with user information placed inside it.
- Line for deferring: hide what breaks the method's own fail-closed contract (not a host). A well-formed host:port with '@' later in the path has no user information under RFC 3986 or git, so it is a follow-up and not a REJECT.
- .NET: `IPAddress.TryParse` accepts any text after '%' and may resolve the zone as an interface. Pass it only the address part.
- Mutation pitfall: `ip?.AddressFamily != V6` with ip null is still true, so the mutant was equivalent (0 failures). Read the mutated condition's truth table before trusting a "0 failed". Use `TryParse(...) && family != V6` to let parse failures through.
- Worktree in the scratchpad (git worktree add, outside the sandbox) plus `dotnet build tests/... -c Release` then `dotnet test --project ... --no-build --filter-class` ran in seconds this time. A probe Fact that writes the results to a scratchpad log works.

### 2026-12-19: PR #229 re-review (#52 roster reader, Lambert as successor to Parker): APPROVE at 4a798a1
- R1 is cleared. The section start and end now share one rule (`IsLevel2Heading`), only the first table is read, and there are caps of 256 members, 256 hints and 64 hints per member. Hints are indexed in one pass. My original hostile files: 48 KB went from 5.4 GB to 3.2 MB, and the 200x150 block from 2 GB to 4.6 MB. Across 35 hostile shapes, allocation stayed between 8x and 117x the input size (at most 33 MB, at most 30 ms).
- Lesson: one probe file of many shapes, each logging its input bytes, allocation, ratio and time, makes linearity easy to read. A constant ratio across sizes is the proof. Count rows the cap skips (empty-name rows don't count toward MaxMembers) to make sure they're still linear. Here they were, at 117x and 29 MB at the cap.
- Lesson: shared references keep the parse bounded, but the logical output can still be large (16,384 refs, about 98M characters at the caps). Raise it as an advisory for the consumer that renders it (#53/UI). It isn't a blocker for the reader.
- Fail-first, all fast: prefix 1, team cap 1, per-member hint cap 1, count caps 2 (independent), section-end rule 1, TakeWhile changed to Where 1. Use non-constant mutations (`< -1000`) to avoid CS0162.
- Tooling: a scratchpad worktree (git worktree add/remove outside the sandbox) built in 8 s, and `dotnet test --no-build --filter-class` ran in about 1 s. Remove the worktree afterwards.

### 2026-12-19: PR #230 re-review (#50 Squad health, Ripley's revision): APPROVE at 6ea635d
- R1 cleared, and the change is test-only. Concurrent-start repro on the built fake: 0/300 bad pairs, 0/50 bad runs of 8 copies at once. The R1 fake as a control was 85/100 bad with the same harness. Always run the old binary as a control so a "0 bad" means something. The Health namespace (87 tests) passed 25 runs in a row.
- To check that a test can't pass on a fallback, make the fake's value differ from every fixture value (2.0.1 against cliVersion 2.0.0), and confirm the product's `??` fallback would then fail the assertion.

### 2026-12-19: PR #218 third re-review (#59 Info tab, Ripley's fix for Kane's bracketed scp leak): REJECT at 5e1d37a
- Kane's 4 rows are hidden, the 6-row test fails first, and IPv6 scp remotes still display. But an '@' inside the brackets defeats the guard: `[a@git:SECRET]/x:r` shows `git:SECRET]/x:r`, and git runs ssh with `a@git:SECRET`. The cause is that the user split takes `LastIndexOf('@')` before the bracket check, so `remainder` no longer starts with '['.
- Lesson: when a fix keys on a position ("starts with '['"), probe the earlier steps that move that position. Here that was the user-information split. Mirror git's own rule (connect.c host_end: the first character is '[', or the first "@[").
- Method: get git's real interpretation from `GIT_SSH_COMMAND=<stub that prints $*> git ls-remote <url>`. The ssh argument shows the host git uses (OpenSSH then splits the user at the last '@'). Then drive the sanitizer from an input file through a throwaway xunit Fact that writes LEAK/ok lines to the scratchpad.

### 2026-12-19: PR #229 confirm (#52 roster reader, Brett as successor after Kane's REJECT on untested TryCount clauses): APPROVE at e280767
- Test-only: `git diff 4a798a1 e280767 -- src` was empty. Brett added zero-row blocks with a missing or non-numeric `specialists=`/`hints=`, cap+1 rows for every cap, and a team.md with 257 members.
- Lesson: an OR of guards needs an input where only one clause can fire. With zero rows, the row-count check sees 0 = 0, so a block with no rows isolates the header `TryCount`. When an earlier APPROVE rested on guards tested only together, ask for that isolating input.
- Check that cap+1 inputs don't trip a neighbouring cap first. Here 257 hints over 8 members is at most 33 per member, under the per-member cap of 64.
- Fail-first: a non-constant no-op on the specialists clause (`&& specialistCount < -1000`) built clean, and exactly the 2 target rows failed in about 1 s. Scratchpad worktree, build 5.5 s, class run about 1 s.

### 2026-12-19: PR #218 fourth re-review (#59 Info tab, Kane's host_end fix for the '@'-inside-brackets leak): REJECT at 4207f39
- Kane's 5e1d37a rows are closed, but the new BracketedHostStart checks a leading '[' first and "@[" second. Git's host_end does `strstr("@[")` first and uses a leading '[' only as the fallback. So `[::1]:SECRET@[::2]:r` (ssh user `[::1]:SECRET` per `ssh -G`) and `[::1]:a@[git:SECRET]/x:r` (host `git:SECRET`) are shown verbatim. This is a regression: 5e1d37a hid both.
- Lesson: when a fix claims to mirror a reference function, check the order of its branches, not just the set of cases. The test for priority is an input that triggers both branches: a valid leading IPv6 bracket followed by a later "@[".
- Lesson: run the probe file against the previous revision too (swap in that src file with `git show <old>:<file>`, rebuild, rerun). It tells you whether a leak is new or pre-existing in seconds.
- Method: the stub must print to stderr. Stdout goes back to git as the protocol stream ("bad line length character"). `ssh -G '<arg>'` shows how OpenSSH splits user and host, with no network.
- Fail-first (non-constant mutants): IsHost 2, colon-follows 1, @[ search 7, close<0 1. The class passed 106/106.

### 2026-12-19: PR #218 fifth review (#59 Info tab, Kane's allow-list rewrite under PO override): REJECT at ab86e80 (code 6c14cd4)
- The sanitizer is sound and no leak was found. The REJECT is only a test gap: rule 1's two clauses (no second '[' and no second ']') each fail 0 tests when removed alone, and 9 when removed together. Kane mutated them as a pair. Isolating rows: `[::1]:a@[git:SECRET` (git's host is '[') for '[', and `[::1]:o/x]` or `https://[::1]/x]` for ']'.
- Lesson: when an author's fail-first table lists "X/Y search off" as one row, mutate X and Y separately. Paired clauses often cover each other on every tested input.
- Method that worked: run a git oracle over every displayed row. Use a stub GIT_SSH_COMMAND that prints argv to stderr, then compare git's host (after the last '@') and path with the displayed host and path. URL-decode the host for URL forms, and don't parse a port in scp forms. 787 rows took well under a minute. That is stronger than grepping for SECRET.
- Fullwidth brackets aren't brackets to git: `［a@git:SECRET］/x:r` sends user ［a, host git and path SECRET］/x:r, so displaying host plus path is correct.
- Zone text such as `%SECRET` is shown as part of the host. It is allowed by design and is not user information.

### 2026-12-19: PR #218 confirm (#59 Info tab, Kane's isolating rows plus Ripley's two main merges): REJECT at 2f02b8c
- Code confirmed: GitContextReader.cs is unchanged since 6c14cd4, the second-'[' mutant fails 1 row and the second-']' mutant fails 2, and the registration merges kept both sides. The REJECT is only CI: repeat-run (macos-latest) hit the 30-minute job limit in the concurrency-test step on all 4 PR heads and on main since fd74d24 (#214). Branches in other areas with #214 pass.
- Lesson: a "pending" check can end as cancelled. Wait for the terminal state, then read the job's annotations ("exceeded the maximum execution time"). The log blob of a cancelled job returns 404.
- Lesson: before calling a red check a flake, list that workflow's history (`gh run list --workflow <id>`) and look at each run's jobs. Every head of this PR plus main failing, while unrelated branches pass, shows a repeatable failure that depends on which tests run.
- Method: to check that a merge kept the PR unchanged, compare each file's +/- lines in `git diff <old-mb> <old-head>` with `git diff origin/main <new-head>`. Only the files you expect should differ.

### 2026-12-19: PR #234 security review (#53 Squad documents, Parker): REJECT at 6104f1a
- Security is clean. The only blocker is contract drift from decision 1d: StoredOnBackend and LinkedTeam are not defined, so #54/#55 must change #53's closed public type. Clear it with an additive change or a recorded amendment from Ripley. The roster-read-internally deviation is a security improvement, and I endorsed it.
- Lesson: before reviewing a security PR, diff its public signatures against the design decision that fixed them (decisions.md 1x sections). The PR body's AC map doesn't show drift from a decision, and the standard treats a drift that isn't amended as a REJECT.
- On the ../../.ssh AC: the refusal is lexical (IsPlainSegment, then ConfinedFile.EnsurePlainSegment) and doesn't depend on the root. Under a ProjectLocal root the target `<project>/.ssh` is inside the accepted root, so realpath alone would never refuse it. The special squad-directory root only satisfies the AC's precondition. To show a guard doesn't depend on the root, probe the same id under both roots.
- Tooling pitfall: a Python mutation script that runs `dotnet build <path>` from the scratchpad ignores the repo's global.json (pinned 10.0.405), because the SDK is chosen from the cwd. The newer SDK raised CA2027 in BoundedProcessRunner and every mutant showed BUILD FAILED. Pass cwd=<worktree> to subprocess.
- Fail-first: all 22 of Parker's rows matched. My extra mutants: OrdinalIgnoreCase failed 2/5 rows and Trim failed 1/5. Probe outcomes for wildcard, trailing-dot, CON and fullwidth ids were Absent, with no leak and no throw.
- CI check: on a junction test, confirm it was not skipped on Windows. Grep the windows job log for "skipped .*Junction": none should match, while macOS and Ubuntu list them.

### 2026-12-19: PR #236 security review (#181 approval card payload, Lambert; implements #224): REJECT at 382e853
- R1: `FileEditsOf` drops every file edit when any after side has `"content": null`, and treats `"path": null` as a Move with an empty destination. The SDK rejects a *missing* required key, but an explicit JSON null passes `SessionEvent.FromJson`. With a non-empty diff as the payload, a move into `~/.ssh/authorized_keys` was allowed with the path off the card. Lesson: for "required" SDK fields, probe explicit `null`, not just an absent key. STJ `required` checks presence, not non-null.
- R2: refusals reuse the `ApprovalRequest` with Payload null, so a derived flag (`IsDenyOnly`) fires and the journal says "not sent, only Deny offered" for a payload refused over the ceiling. Lesson: when a PR adds a derived property, trace every constructor of that record (refusal paths too) through every consumer (journal).
- Rulings: malformed edit refused unseen is OK. Escaping `\n` vs real line breaks is a spec-silent product question for PO/Ripley (a CR must never become a real line break). The journal keeps the app's bypass line, not the reason. A1, A3 and A4 are not required.
- Fail-first re-run with Lambert's script, ROOT pointed at my scratchpad worktree: all 8 selected mutants matched, each in 6 s or less. The gate, ceiling, cut-before-escape and journal-no-text checks all hold.

### 2026-12-19: PR #234 re-review (#53 Squad documents, Ripley successor to Parker): APPROVE at d1d086a
- R1 is cleared. `SquadDocumentStatus` defines all five outcomes, and the closed result type gains public `StoredOnBackend` and `LinkedTeam` cases. Ripley's 1d amendment in the inbox covers the internal roster read and the name/shape mapping. The provider is byte-identical to 6104f1a.
- Mutants that made the new tests fail: plain-segment guard off made the A3 test fail 2/2; Absent changed to StoredOnBackend, OutsideRoot to LinkedTeam, and NotOnRoster to LinkedTeam each made the local-provider-never test fail; a wrong Status override on LinkedTeam and on Absent each made the status-naming test fail. CI is green on all 11 checks.
- Tooling pitfall: replacing a guard with `if (false)` fails the build under warnings-as-errors (CS0162 unreachable code). Use a non-constant mutant such as `&& id.Length < 0`.
- Method: when a mutant fails many tests, rerun it filtered to the new test alone, to prove that test catches it.

### 2026-12-19: PR #236 re-review (#181 approval card payload, Parker successor to Lambert): APPROVE at f9142df
- R1 is cleared: a null-side check (`HasNullSideField`) runs before the payload is chosen and refuses the request unseen. My probes covered the authorized_keys `content:null` move, a null after path, a creation with a null path, and a deletion with null before content; all were rejected without asking the broker. The `content:""` control is still allowed and shown.
- R2 is cleared: the `RefusedUnseen` flag is set only in `PublishRefusal`, and the recorder checks it before the payload and deny-only lines. A genuine deny-only mcp request still journals "not sent". K1 now has `ThePermissionRecommendationNeverDecides`.
- Fail-first: Parker's 6 mutants each made their named tests fail in 0.4 s or less. CI passed all 11 checks.
- Tooling pitfall: run mutation scripts with `cwd` set to the worktree. From the scratchpad, `dotnet` misses the repo's `global.json` pin and builds with a newer SDK, which fails on CA2027 in unrelated code.

### 2026-12-19: PR #238 security review (#233 macOS tree kill without SIGSTOP, Kane): REJECT at 668a146
- R1: the new macOS `ProcessTree.Kill` refuses only the caller's own pid. .NET's tree kill refuses any tree that contains the caller, ancestors included. A probe (a copy of ProcessTree.cs, child tree-kills its parent `sh`) showed .NET throws while the new code SIGKILLs the parent. Lesson: when code replaces a framework API, list the framework's refusals (here `KillEntireProcessTree_DisallowedBecauseTreeContainsCallingProcess`) and check that each one carried over.
- R2: the `pid <= 0` guard has no test, and its mutant is unsafe to run, because `Process.GetProcessById(0)` succeeds on macOS (Id 0, HasExited false) and the walk would begin at kernel_task and launchd. Lesson: when a guard's mutant would be catastrophic, require a seam (injected lister and signaller). Never run it for real.
- R3: decisions.md 1a and the threat-model/spec 2.12 assumption name `Kill(entireProcessTree: true)`. An amendment is required, as in the #234 precedent.
- Ruling: the Copilot SDK dispose SIGHUP hazard is a follow-up issue, not a #238 gap.
- Fail-first: self guard off failed ThisProcessIsRefused in 0.16 s. Walk off failed the agent+child test at its 30 s bound, so it fails rather than hangs. Unmutated: Processes 128, Sessions 281, all passing.
- Tooling: the test exe is `tests/Workbench.Tests/bin/Debug/net10.0/osx-arm64/Workbench.Tests`. It takes xunit v3 filters: `-class`, `-namespace`, `-method` (not `--filter-class`).

### 2026-12-19: PR #238 re-review (#233 macOS tree kill, Parker successor to Kane): APPROVE at f6e78d8, merge only after #241
- R1 cleared: the f6e78d8 ProcessTree.cs, run in probe238, refuses the parent sh, the grandparent and launchd ("contains this process"), and all of them survive. R2 cleared: the ISystem seam is internal, the production path hard-wires the private MacSystem, and only test assemblies can see internals.
- R3 ruling: a decision amendment plus an open spec-change PR clears R3 only as a merge-order condition. The implementation must not merge before the PO merges the spec-change (CONTRIBUTING rule 2, #224/#181 precedent). If the spec PR is rejected or diverges, the APPROVE lapses.
- Lesson: for an ancestor walk, mutate the order of the "parent == root" and "parent == launchd" checks. Checking the stop first silently un-refuses launchd itself, and only an InlineData(1) row catches it.
- Method: probe pid 1 as a root against the real system. "contains this process", rather than "cannot be read past", proves the real libproc chain reaches launchd.
- Fail-first: Parker's 18 mutants plus my 3 (X1-X3) each made their named test fail in 0.35 s or less. The pid <= 0 and self mutants ran only through the fake. Reused Parker's script by repointing ROOT at my own worktree.

### 2026-12-20: PR #244 security review (#54 backend-aware decisions and history, Parker): REJECT at fa5a08f
- R1: `IsMutableState` accepts any non-empty history MemberId. Under a non-local backend, `HistoryOf("../../.ssh")` and an id not on the roster get `StoredOnBackend` and never reach #53's roster and plain-segment checks (decision 1d as amended, risk 8). Under local the same requests are `Refused(NotOnRoster)`. No file is opened, but each request also starts a `squad health` run. Lesson: when a decorator short-circuits before the inner provider, list every refusal the inner provider makes and check that each one still happens before the short-circuit.
- Rulings: the "no signal means local" fallback is safe. It is decision 1f and also Squad 2.0's behavior: `health.js` reports `local` when no backend is configured and `unknown` when resolution fails. The installed CLI source is at /opt/homebrew/lib/node_modules/@bradygaster/squad-cli/dist/cli/commands/health.js and is worth reading to settle "what can Squad emit" questions. Squad canonicalizes `trim().toLowerCase()` and has aliases (worktree, git-notes, external).
- Fail-first: I reused Parker's script with ROOT repointed at my worktree. All 12 mutants made their named tests fail in 0.28 s or less.
- Tooling pitfall: the mutation script restores the source but does not rebuild, so the binaries left behind are the last mutant's. That produced two false "baseline" failures. Rebuild before running the unmutated baseline.

### 2026-12-20: PR #244 re-review (#54 backend-aware decisions and history, Ripley successor to Parker): APPROVE at beee6ce
- R1 is cleared. #53's `SquadDocumentProvider` exposes its pre-open checks as an internal `ISquadDocumentRequestCheck`. That check and `ReadAsync` share one private `ResolveAsync`. The wrapper calls the check before `BackendOfAsync`, and the tests assert that the backend source and the CLI are not called, so no backend can affect the outcome. `BackendOfAsync` and `StoredOn` are unchanged, so an unknown backend still fails closed.
- Fail-first: I ran my own mutants X1-X7 with ../bishop244rr-mutate.py in b244. Each made its named tests fail in 1.0 s or less. They covered skipping the check, `CheckAsync` returning null (the drift probe: #53 tests stayed green), asking the backend first, a case-insensitive roster match, the plain-segment guard turned off, and a Diagnostics reference in the wrapper and in the injected config reader (`ProcessReach` caught both). CI passed all 11 checks.
- Method: to show that a shared check cannot drift, mutate only the new entry point (`CheckAsync`). The old path's tests must stay green and the new path's tests must fail.
- Advisory: the never-reads test counts calls to the provider, not file opens.

### 2026-12-20: PR #243 security review (#235 integrity harness server start and retry, Brett): REJECT at ba33694
- R1: the readiness token check in probe_server has no named test. With the token check turned off, a wrong-token listener is accepted in 0 s, and the PR's negative control still passes.
- R2: the start deadline has no named test. With it turned off, a server that reports no port, or answers with the wrong token, hangs the harness. The negative control still passes.
- R3: the unreadable-port branch survives its mutant. It needs a test, or a justification in the self-check table (the #215 precedent).
- Sound: WBRT020, the control and the stall case each still `fail` with the reason; the retry cannot skip a case; the kill -0 mutant is caught in 8 s; kills go by PID only; the EXIT trap covers the loop; one file changed, with no workflow changes; CI is green.
- Lesson: a negative control that covers one failure mode (the process exits) can make a harness change look tested. Mutate every exit of the readiness loop (exit, deadline, probe mismatch, parse) one at a time, and run each against fixtures for the modes the control does not cover.
- Method: put the shell helpers in a bed (sed out the range from the heredoc to the next function), add fixture modes to the server (wrongtoken, noport), set SERVER_START_TIMEOUT=4, and wrap each run in an outer `timeout 40` so that a hang shows as a hang. The sandbox blocks local binding (PermissionError at bind), so run the bind cases outside it.
- Note: Kane was running his own k243 mutation bed at the same time. Its serve-archive.py processes were his, so I left them alone.

### 2026-12-20: PR #245 security review (#55 linked and external teams, Parker): REJECT at 71d51ac
- R1: the risk 9 home and ancestor check compares strings. On macOS, `/System/Volumes/Data/Users` is a firmlink alias of `/Users` (same inode), and `RealPath` (lstat/readlink) does not resolve firmlinks. A probe test with the real home and the Data-volume hints was followed in all 3 cases (ancestor, volume root, home). A repository can steer it through an absolute config `teamRoot`: Squad's `path.resolve` passes it through, and `resolveTeamSquadDir` falls back to `<teamDir>/.squad` even when that is missing. Windows has the same weakness (`\\?\`, admin shares, 8.3 names, trailing dots), latent in M3. Lesson: for "is X home or an ancestor of home", compare file identity (dev+ino, or volume serial + file ID), never realpath strings. Probe the OS aliases: macOS firmlinks, Windows device paths.
- Rulings: the 1f amendment (no HealthResult parameter) is SEC-13-sound. Ripley's conditions 1 (risk 13) and 3 (SEC-12) hold; condition 2 fails because of R1. Advisory: with the setting off, the resolver lstats the hint path, and on Windows `LinkTarget` opens a handle (UNC means SMB). Not reachable until M5.
- Fail-first: home clause off made TheHomeFolderOrAnAncestorIsNeverFollowed fail 2/2 in 0.2 s; the restored file passes 34/34.
- Tooling: a probe test added to the PR's test class, using its `Hints()` helper, is the fastest way to drive the real resolver. Analyzers reject an `if` without braces (IDE0011). `git checkout` in the scratchpad worktree needs to run outside the sandbox (index.lock).

### 2026-12-20: PR #246 security review (#240 kill the claimed runtime tree before the SDK dispose, Parker): REJECT at 3e09ff6
- R1: on the pre-claim path (a stop by cancellation, or any failed claim), `AbandonAsync` -> `ShutDownAsync` runs with `_claimed` empty, so the SDK dispose (`Kill(entireProcessTree: true)`) runs while the spawned runtime is alive, and the #187 sweep only follows. A probe in the fake world (the turn spawns two owned runtimes) logged `dispose` before `kill 10`. The PR disclosed this as residual risk; by the standard it is a known gap against #240, because `StartAndClaimAsync` itself calls cancellation "how Stop works before the claim". Lesson: when a fix is scoped to one state (post-claim), list every path that reaches the same hazardous call (here `agent.DisposeAsync`), the failure paths included, not just the user's Stop.
- Sound: identity captured at the claim, start time checked in `KillTree` before signalling; ProcessTree refusals unchanged; TreeKillTests unchanged, 11/11; ordering and fail-closed on the post-claim path; no kill by name.
- Fail-first: reused Parker's script, ROOT repointed at scratchpad/b246. K1 failed 4 tests in 17.2 s, K2 3 in 17.2 s, K3 1 in 12.2 s, K4 1 in 12.1 s. Baseline: 30 total, 0 failed, 1 skip (off-macOS).
- Tooling: `git worktree add` to `$TMPDIR` outside the sandbox lands in /var/folders, which the sandbox can't write. Put the worktree under the scratchpad path explicitly.

### 2026-12-20: PR #245 re-review (#55 linked teams, Ripley successor to Parker): REJECT at 1d310c6
- The previous R1 is cleared. FileIdentity uses inode plus statfs f_fsid on macOS, because all APFS volumes in a group share st_dev. All 3 firmlink hints are refused. On this machine `/Users` and `/System/Volumes/Data/Users` have the same identity, and `/System/Volumes` and `/System/Volumes/Data` have different fsids. The string-only mutant fails 10 PR tests.
- R1 (new, missed at 71d51ac): time-of-check-to-time-of-use. The followed root is checked once in ResolveAsync, but readers re-resolve it: `ConfinedFile.ReadAsync` calls `RealPath.Resolve(acceptedRoot)`, and LinkedTeamDocumentProvider passes LinkedFollowed through unchanged. My probe swapped the team folder for a link to home after resolution and got home's .squad/decisions.md through the product decorator, while a fresh resolve refused it. Lesson: when a check produces a token (a SquadRoot) that is used later, ask whether the check still holds when the token is used. Confinement measured against a root that is re-resolved proves nothing about the root itself.
- R2: untested fail-closed branches: parent unreadable (the "parent" row is masked because the parent is also an ancestor of the test home), parent equal to the candidate, and FileIdentity.Of returning null on failure (the resolver tests use the seam, so the real reader is untested). Lesson: a "blind X" test row proves nothing when X is also reachable through another refusing branch. Mutate each branch alone.
- Rulings: the untested Windows trailing space, UNC and 8.3 forms are acceptable for M3 (Squad is Unavailable on Windows) and are an M5 condition. The Windows identity read happens after the setting check, so it is not worse. FileIdentity opens nothing beyond stat and statfs, or CreateFileW with FILE_READ_ATTRIBUTES. CI is green on 11/11 checks.
- Method: ../bishop245rr-mutate.py in bishop245, with the probe file tests/Workbench.Tests/SquadContext/BishopProbe245.cs (untracked, not pushed). ProbeSwapAfterResolve fails at baseline; that failure is the R1 finding, not noise. Write a mutant that substitutes a different identity, not `? false :`, because a pattern variable used later gives CS0165.

### 2026-12-20: PR #243 security re-review (#235 integrity harness server start, Kane revision): APPROVE at bde9a49
- R1 to R3 closed. Each has a named control run under run_server_control with its own limit. My mutant results: R1 fails in 0 s, R2 at 30/20/30 s (the control's limit, not a hang), R3 at 8 s (the reason changes to a probe timeout). Kane's 7 mutants plus 2 of mine (the deadline and bad-port branches skip stop_server) all failed a named check, and no server was left.
- Inherited WB_SERVER_CONTROL=1, SERVER_CONTROL=1, SERVER_START_ATTEMPTS and SERVER_START_TIMEOUT are all ignored, because the script sets them unconditionally and passes WB_SERVER_CONTROL explicitly. The fault modes are refused by both the Python gate and serve_download.
- The TERM path of the control timeout runs the subshell's EXIT trap, so its server is stopped. The KILL fallback would orphan the server, but it can't be reached: the longest blocking call is the 5 s probe, and the grace period is 10 s.
- Method: Kane's bed.sh, with my own mut.py and an env.sh probe for inherited variables, all in my scratchpad and run outside the sandbox. Add "leaks server" mutants on each early-return branch to check the "no server left" assertion.

### 2026-12-20: PR #247 security review (#56 Squad tab, Lambert): REJECT at 5a2ccae
- R1: the `_load is null` clause in `OpenMemberDocument` (a risk 13 guard) survives its mutant (K3, 0 failed) and has no justification. It appears unreachable, because members exist only after the roster load. A test, a self-check row or deleting the clause clears it.
- Sound: SEC-10 escaping and caps everywhere; the virtualized document list (a probe with 131,072 lines at the cap rendered in about 0.1 s); detection-only before open (K2 caught); the isolation scan (K4 caught; static only); roster-id-only member requests; no path in the notices; dispose cancels (K1 caught by the PR test and my after-load probe). CI is green.
- Ruling: making `SquadRoot.ForLocalProject` public widens nothing, because the positional record constructor is already public. It is not a #55 gap, because #245's `LinkedTeamDocumentProvider` returns LinkedTeam for any ProjectLocal root whose team is linked.
- Lesson: in a view model, check every early-return guard for reachability. A guard that is unreachable by invariant still survives its mutant, and needs a justification or deletion under the security-path rule.
- Method: add probe tests in the PR's test class (using its `Ready`/`Show` helpers); one script applies the sed mutants, runs build + filter-class, and restores with git checkout. Each run takes about 4 s.

### 2026-12-20: PR #244 revision as author (#54, PO decision "narrow the claim"): pushed 6454f01
- Parker, Ripley and Brett were locked out. I changed comments and the test name only: `TheGitReadIsNotImplementedSoNoCoreCodeTheProviderReachesStartsAProcessButHealth` became `NoReachedCoreTypeReferencesAProcessApiExceptThePinnedHealthEdge`. The summary and the `ProcessReach` remarks now state exactly what the walk proves (reached types; interface and abstract-class implementations; the start type's Core-interface pin; the declared-delegate scan; the single pinned `RunAsync` health edge). They name Kane's N1 (`Lazy<T>`), N2 (non-sealed Core subclass), N3 (`object` delegate) and N5 (`IServiceProvider`) as an accepted residual gap. I rewrote the PR body's AC3 row, table claims and "Remaining limit", and added "Revision by Bishop".
- Lesson: an under-approximating static walk should say how it under-approximates. Here it checks declared types only and follows implementations only for interfaces and abstract classes. Phrase N1, N3 and N5 as "given to a reached type other than the start type", because the start type's pin does catch them there.
- My beee6ce product-code approval stands, and I don't review this change. Kane re-reviews it. Local run: 2695 total, 0 failed, 38 skipped. Format is clean.

### 2026-12-20: PR #246 security re-review (#240 narrowed to post-claim, Brett test revision): APPROVE at 5619d3e
- My R1 (pre-claim and failed-claim paths) moved to #249 by PO decision, so it is out of scope. The narrowed path is sound. EndClaimedTree runs synchronously before agent.DisposeAsync on both Stop and Dispose, and the session is only exposed after OpenAsync, so a caller's stop always sees _claimed.
- Fail-first in scratchpad/b246r2 with ../bishop246r2-mutate.py (Kane's script plus B1 to B5). K1 to K4 and P1 to P3 all failed named tests. P1 (root-only kill on the real table) now fails the real-process test in 22 s (the 10 s WaitGone bound), with no hang. B1 (no try/catch) and B2 (the stop path skips) were caught. B3 and B4 survived but are equivalent mutants: the claim returns exactly one pid, and EndClaimedTree is inside the _host exchange, so it runs once.
- Lesson: a real-process test that waits inside the fake dispose (here WaitGone, 10 s) proves "gone by the end of the dispose", not "gone before it". The order needs a separate log-order test in the fake world. Check that both exist rather than reading one as both.
- Lesson: a surviving mutant is not a gap until it is shown to be non-equivalent. Check what the code upstream guarantees (single claim) and what guards the call site (an Interlocked exchange) before you call it one.

### 2026-12-20: #208 closing PR #254 (author): self-check first use and guard-removal guidance
- #213 (template + routing.md protocol) had already merged; #208 stayed open only for "#49, #51, #53 fill it in". All three merged with fail-first tables: #223 (17 rows), #215 (22 rows, Windows rows via throwaway #227), #234 (17 rows, first four-column use). #223/#215 predate #213, so two-column tables; safe outcomes live in their ACs.
- PR #254 changes only docs/security/fail-closed-self-check.md (new "Removing a guard so the result means something" subsection plus a "First use" table) and one sentence in the template comment. No .squad/ files. Labels copied from #208.
- Gap seen: PRs written with `gh pr create --body` skip the template. #243, #246 and #247 used a hand-named "Security self-check". #246 (process tree kill) had no fail-first row for its failed-kill branch and merged anyway. The doc now says a renamed section, or a check-only section, counts as missing. Reviewers should enforce that.
- Lesson: when an issue's "Done when" depends on later PRs, check those PRs' bodies directly before claiming the closing keyword is true. Grep the bodies for the heading and count the rows.

### 2026-12-20: PR #245 security re-review (#55, Lambert revision rebased on #244): APPROVE at c6b0b08
- R1 cleared. The swap-to-home probe and a new parent-folder swap probe are refused by every reader: the decorator, the roster, the config and raw ConfinedFile. Mutants P1 to P5 (pin, identity, too-broad, not handed out, decorator) were all killed.
- Gap rulings:
  - (a) Roster and config readers have only the real-path pin. Accepted: a folder replaced at the same path holds attacker content, not home.
  - (b) A short window inside a single read (rootAsOpened is derived again after the open). Moved outside M3. Follow-up to file: handle-relative opens (openat with O_NOFOLLOW; NtCreateFile with RootDirectory).
  - (c) The macOS stat-only and statfs-only mutants are equivalent. On Linux, stat is the only guard, and the missing-path test catches it on ubuntu-latest.
- R2 cleared: M1 to M6 and F3 were killed in about 1 s each, with no hang.
- Rebase:
  - X1 and X3 (malformed-request skip removed or narrowed) were killed by #244's traversal test. X1b (every request treated as malformed) was killed by AC1.
  - X4 (`!= LinkedFollowed`) is equivalent for the enum's two values.
  - A well-formed request that is not on the roster now starts a cached health run. This is not a risk 13 regression.
- CI is 11/11 green. Locally: 2760 total, 0 failed, 40 skipped. Comment 7890200718.
- Lesson: a mutant that substitutes a dummy value can be masked by a later guard. Here (1,2,3) as the team identity tripped the volume check. Build the stand-in so it passes every other guard (same volume as the parent) before calling the guard untested.
- Method: scratchpad/b245r3 (detached worktree) with ../bishop245r3-mutate.py. It runs 10 classes (582 tests) in about 1 s. The probe file was added and then removed.

### 2026-12-20: PR #247 security re-review (#56 Squad tab, Brett revision rebased on #244): APPROVE at a2dead3
- R1 cleared: the clause was deleted, the invariant is commented, and `Assert.Empty(vm.Members)` runs before open. Mutants B1 (async roster read on detection) and B1b (synchronous Members fill) failed 6 and 7 tests in about 1.3 s, with no hang. A member can't exist without a roster read, so the empty-Members assertion and the read log together pin the invariant.
- Risk 13 after #244: BackendAwareDocumentProvider starts health only for Decisions and History, and both are gated behind open. B7 (health on detection), B8 (eager Decisions read) and B4 (no `_load` gate) were all killed. `git range-diff` showed the feature commit identical to the reviewed 5a2ccae, so the earlier SEC-10 and path findings carry over without a re-read.
- Gaps G1 to G6 ruled not security gaps. I checked each by hand at head: grep for reflection, the readers' supertypes, the IHostedService list, the constructor bodies, and the src/ assembly list. Lesson: a static scan's stated gaps are acceptable when each is verified empty in the current code and behaviour tests cover "when". Check the instances; don't take the list on trust.
- B9 (`_root.TrySetResult(null)` removed from Dispose) survived, but it is equivalent: document reads wait on `_root` with the tab token, which Dispose cancels.
- Method: scratchpad/b247r2 (detached), ../bin247/mut.py. The test binary takes `-class`, not `--filter-class`. Each run takes about 1.5 s. Comment 7890372674.

### 2026-12-20 — PR #245 (#55) revising author: narrowed the file-open scan claim
- Locked out: Parker, Ripley, Lambert. Pushed 5eb77cc to `squad/55-linked-teams` (on top of c6b0b08). Comments and the test name only. No product code, scan behaviour, assertion or guard changed.
- Renamed `WithTheSettingOffNoTeamFileCanBeOpenedByAnyApiOutsideConfinedFile` to `NoReachedCoreTypeOpensAFileExceptThroughThePinnedEdges`. The summary and the `FileOpenReach` remarks now say what the scan proves: reached types, interface and abstract-class implementations, the start types' interface pin, the declared-delegate scan, and the 14 pinned edges. They list the accepted residual gap by kind: N1 Lazy<T>, N2 a non-sealed Core subclass, N3 an object-typed delegate, N5 IServiceProvider, and P1 a pinned caller's own body (covered by the ConfinedFile and reader behaviour tests). The wording follows #244's ProcessReach.
- PR body: rewrote the AC 1 bullet and fixed the stale "three types allowed by name and not walked" line. Also updated the fail-first rows and the criterion map ("Kane (a)" is now marked narrowed), and added a "Revision by Bishop" section that cites the PO decision "PO decision: PR #245 narrows its file-open scan claim" and follow-up #258 (in-read swap window).
- Local: dotnet test 2760 total, 0 failed, 40 skipped. dotnet format clean. My security approval at c6b0b08 stands. Kane re-reviews the wording.
- Learning: when a static guard has residual gaps the PO accepted, put the "what it proves / accepted gap by kind" text in three places: the test summary, the walker remarks, and the PR's AC row and criterion map. Also find every place in the body that names the old test.

### 2026-12-20: PR #257 security review (#202 ADR-0004 addendum + pin-bump item 7, Ripley): REJECT at d3b30de
- All four of Ripley's claims hold on the pins (hashes match #187). The only spawn is cliProcess.Start in StartCliServerAsync. _connectionTask is nulled only by CleanupConnectionAsync(List,bool), which only StopAsync and ForceStopAsync call. No reconnect after exit. The agent layers only dispose, never stop. Item 7 is specific enough. CI is 11/11 green.
- R1: the Residual paragraph says the stray child from the turn-vs-Stop race (#256) "would be orphaned". In fact every stop path cancels _lifetime first, so the turn's token is already cancelled. The SDK still spawns (no pre-spawn cancellation check), then the connect RPC cancels, and the failed-start catch kills the child with Process.Kill(entireProcessTree: true). That is the call decision 1a (amended) bars on macOS, the same one #249 carries. Lesson: when a residual names a consequence, follow the racing call's own cancellation token through the SDK's failure path. The failure path can be the hazard.
- #256 ruling: not M3-blocking. Milestone it with #249 (M4). Fix option 1 (re-check under _gate) doesn't close the race, and AC1's wording excludes the scenario it describes.
- Method: ilspycmd installed with --tool-path scratchpad/b257/tools. `-p` on the SDK takes about 10 min. For the small assemblies, decompile to a single file with -r reference dirs, which takes seconds.

### 2026-12-20: PR #257 security re-review (#202, Parker revision): REJECT at 6765ee1
- R1 substance fixed: the stop paths cancel _lifetime first, the SDK spawns anyway, and the failed-start clean-up kills with Kill(entireProcessTree: true). The diff touches only the Residual bullet. CI is 11/11. Parker's claim that every transport (stdio connect RPC; TCP port read; TCP socket connect) ends in the same kill is TRUE. #256's option 1 vs option 2 ruling, the widened AC1 and the "implementer proposes the past-bound report" sentence are fine. I re-ran spec-check in a detached worktree (scratchpad/b257r) and the output is byte-identical to the body.
- New R1: step 4 credits StartCoreAsync's catch for every path. For the TCP port read (inside StartCliServerAsync), the kill comes from StartCliServerAsync's own catch. StartCoreAsync's cliProcess is still null there. The same sentence is in #256.
- R2: Closes #209 is false at merge until #255 (CONTRIBUTING section) merges. The body must state the merge order.
- Lesson: when a trace lists several failure points under one handler, check where each one throws. A failure inside a callee that never returns its result leaves the caller's locals null, so the caller's catch is not the one that cleans up.
- Lesson: before approving a closing keyword, re-read every "Done when" item against main, not only the item the PR itself delivers.
- Comment 7891998057.

### 2026-12-20: PR #257 security re-review (#202 + #209, Brett revision): APPROVE at e58f53c
- R1 cleared. Step 4 now names the right catch for each path. stdio connect: StartCoreAsync's catch runs CleanupConnectionAsync. TCP port read: StartCliServerAsync's trailing catch runs CleanupCliProcessAsync. The port-timeout `when` filter is false once the caller's token is cancelled. TCP socket connect: ConnectToServerAsync's catch only disposes rpc and stream, so StartCoreAsync's catch runs CleanupCliProcessAsync. #256's bullet matches. Checked in the pinned SDK decompile in scratchpad/b257/src (hash f788257d).
- R2 cleared: the merge-order line is at the top of the body. #255 is open and closes nothing.
- spec-check at e58f53c (temporary worktree b257r3, now removed) differs from the paste by one token, `#259` on the M3 drift line. #259 was milestoned 28 s after the body's last edit, so I ruled the paste verbatim. Lesson: spec-check reads live GitHub milestones, so a diff can come from GitHub changing after the paste. Before calling the paste wrong, compare the body's lastEditedAt (GraphQL userContentEdits) with the issue's MilestonedEvent time.
- CI 11/11 green (one macOS re-run; the flake is filed as #259). Advisory: the revision note still says "no issue tracks this flake". Comment 7892329066.

### 2026-12-20: PR #247 security re-review (#56 Squad tab, Ripley test revision rebased on #245): APPROVE at 7329c71
- Product code is unchanged. The range-diff shows both earlier commits `=`. The src/ patch against its base (05300b5 then, f35ba44 now) is byte-identical except for the SquadRoot.cs hunk offset and index line. The new commits touch only four test files.
- Risk 13 after #245 holds. Only LinkedTeamDocumentProvider.ReadAsync reaches the resolver and its health run, and only the tab's document VMs call that, after open. TeamRootSourceFor is `new TeamRootSource(runner)`.
- My mutants on the factory-as-root rule were all killed in about 2 s: A (Task.Run closure calling health), B (a transitive non-reader helper), C (tab.Team.EnsureLoaded in Create) and D (a resolver call in the root's registration lambda).
- Linked teams: for a linked team, the roster and model summary come from the local .squad/, and every document returns LinkedTeam. This is accepted word for word by Ripley's interim ruling. #250 must close before M3 closes.
- Lesson (harness): `cp F F.orig; edit; build; mv F.orig F` restores a file whose mtime is older than the built dll, so the next incremental build skips that project and the run uses a stale mutant. Touch restored files, or rebuild with --no-incremental, before trusting the next row.
- Method: scratchpad/b247r3 (detached), ../b247r3-mut.sh. Comment 7892333997.

### 2026-12-20: PR #260 security review (#60 Squad 2.0 fixture suite, Kane): REJECT at eca2671
- R1: row `.github/agents/squad.agent.md` of the SEC-07 link test survives with both ConfinedFile IsInside checks removed. The sentinel is not a capabilities block, so the roster drops it and nothing shows. Kane's "6 cases failed" was really 6 of 7. Lesson: in a "sentinel never appears" test, each row's sentinel must be parseable by the reader of that file, or the row asserts nothing. Count the cases that fail against the theory size.
- R2: no history.md link row. R3: in the SEC-08 hostile test the open log is empty (an injected Assert.NotEmpty fails 7 of 7), so Assert.All runs over nothing. Lesson: any open-log assertion needs NotEmpty and a read that opens something.
- R4: the broken-bytes test is a no-throw check. The summary helpers are never empty. Both MaxDepth mutants (health and config) survive all 289 tests, and the config one also survives SquadConfigReaderTests. R5: REFRESHING says to scan but not to scrub. R6: README line 91 contradicts 1f (not a security issue). R7: the paths differ from 1h.
- Killed: C1 to C4 (config name check, warning echo, health check id, githubToken read as projectKey). The linked layout test observes for real (NotEmpty). The fixtures are clean on a broader grep. CI 11/11.
- Method: scratchpad/b260 (detached), ../b260-mut.sh (perl subst, build, `-class`/`-method`/`-namespace`, restore and touch). Comment 7892680449.

- PR #260 (#60) re-review at 08d8ab8 (Brett revised it while Kane was locked out): APPROVE. R1 to R7 are closed. My own mutants:
  - path-walk IsInside: 7 failed
  - both IsInside checks: 8 failed
  - handle-only IsInside: survives the suite but is killed by ConfinedFileTests.AFolderSwappedForALinkBetweenTheCheckAndTheOpenIsRefused
  - !Follow(): 8 failed
  - health MaxDepth: 34 failed
  - config MaxDepth: 34 failed
  - ValidId: 6 failed
- Ruled that a NUL or U+FFFD in a roster DisplayName is not a defect. SEC-11 covers ids only. WB-052 says to keep names as written. SEC-10 is applied at render: SquadMemberViewModel calls SquadText.Show, which goes through ApprovalText.Shorten and MakeVisiblePart (#247). No issue filed.
- Lesson: before ruling on core-layer "bad bytes kept", trace the display consumer on main. The SEC-10 obligation sits at render.

### 2026-12-20: #61 (WB-061) M3 security review, author: PR #265, PASS with one tracked blocker
- Deliverable per decision 1h: `docs/security/m3-file-access-and-spawning-review.md` plus the SEC-04 to SEC-08 and SEC-12 checklist rows (all Passing, 100 cited test names checked against tests/). Base main 97732f2. Local run: 2765 passed, 0 failed, 30 skipped.
- Blocker: #250 (already filed). New deferred findings in M4: #261 (absolute PATH entries inside the project), #262 (descendants that outlive or escape the squad child), #263 (global follow setting, so a repo chooses the folder), #264 (squad health's git; hardening with GIT_CONFIG_COUNT).
- The PR body states the merge condition: "Closes #61" holds only after #250 merges and the PO accepts the M4 deferrals.
- Method: traced Squad 2.0.0's own health path in /opt/homebrew/lib/node_modules/@bradygaster/squad-cli. resolveTeamSquadDir returns the team folder itself when it holds team.md. stateLocation external gives ~/.squad/projects/<key>. orphan and two-layer backends run git via execFileSync. Probed git 2.56.1 with core.fsmonitor, pager, sshCommand, diff.external, askpass, gpg.program and hooksPath hooks: rev-parse, ls-tree, cat-file and notes show ran none of them.
- Lesson: "hostile PATH entry" has an absolute form. Check whether the locator and the env reducer even know the project; here neither signature takes it.
- Lesson: when rewriting markdown table rows by ID prefix, a gaps table with the same IDs also matches. Match on the full row label, and diff the deletions before committing.

### 2026-12-20: PR #266 security review (#57 WB-057 configured hosts, Parker Core + Lambert App): APPROVE at ef8552a
- Core: SquadClientsReader(ISquadConfigReader) uses ForLocalProject, then the confined config read. It opens one file, does not follow teamRoot, runs no health and starts no process. SquadClients carries only Status and Clients. The implementation is internal and pinned.
- New session: the read starts only after a Found Squad detection, runs in Task.Run on a linked CTS, is cancelled by a new folder and by Dispose, and a stale result is dropped. It is not part of IsChecking, CanStart or StartAsync. Fail-closed on an exception or a non-Read status. SEC-10: fixed text only.
- The extra pins (Gated, Roots, 6 namers, 2 uses) tighten the check and open no read path.
- My mutants: 12 killed, none hung. The R2/R3 bounds were 10 s. M8 (the cancel catch) is equivalent, because the stale drop covers it. M4 (TeamRoot added to SquadClients) survives the full suite. Advisory only: nothing asks for a member-set pin.
- CI is 11/11. Local run: 2861/0/40. The tab's move to ISquadClientsReader after #250 is still to be reviewed from the range-diff. Comment 7894431235.
- Lesson (harness): this repo runs on Microsoft.Testing.Platform. Failed lines look like `failed Name (Ns)` and the summary has `total:` and `failed:`. Grepping for VSTest's `Failed X` finds nothing, so a red run reads as an empty list.
- Lesson: a "type exposes only X" property that a decision states but no test pins is worth one mutant (add a member). If it survives, it is an advisory unless the ruling asks for the pin.
- Method: scratchpad/b266/wt (detached), b266-mut.sh, b266-run.sh, b266-run2.sh.

### 2026-12-20: PR #267 security review (#250 Squad tab via ISquadRootResolver, Lambert App + Parker Core): APPROVE at 2e562a7
- Risk 13: ResolveAsync is called only in LoadAsync, reached through StartLoad when IsOpen is set. Followed root = (teamReal, teamReal, ...), so ProjectDirectory is the team folder and the roster, config, documents and health all stay under it. With Linked(null), the explanation is escaped (status and document notice) and nothing is read. Fail closed: a throw, a null answer or a mismatched Source each give ReadableRoot null. ForLocalProject is internal, with no App or Cli caller.
- Mutants: 17 that compiled were killed, none hung (1.6 to 1.9 s). The method pin `TheSquadTabResolvesTheRootOnlyOnItsLoadPath` matches Owner.MethodName only. A same-named overload `LoadAsync(ProjectInfo)` or a nested type's `Pre.LoadAsync` called from DetectAsync gets past it, but 12 behaviour tests kill both. That is advisory A1.
- CI 11/11. Local run: 3109/1/40. The failure was SessionFeedTests.TheUiStaysResponsiveWhileAStreamRuns, which the PR does not touch and which passes 3/3 alone (A2, no issue). Comment 7894843799.
- Lesson: a pin that maps compiled bodies back to the source method by name can be evaded by name collisions (overloads, nested types). Pair it with a behaviour test, or match on the MethodBase.
- Lesson (harness): run `dotnet build` from inside the worktree. From outside, global.json is not picked up, a newer SDK is used, and new analyzers (CA2027) break the build in files the PR does not touch.
- Method: scratchpad/b267/wt (detached), scratchpad/b267/mut.py.

### 2026-12-20: PR #267 security re-review (delta 2e562a7..af2a226, Brett): APPROVE at af2a226
- Product change: `internal Task<SquadRootResolution?> RootForDocuments => _root.Task`. It is a read-only view of the readonly TCS, with no setter and no TCS exposed. Only tests call it, and the only InternalsVisibleTo is Workbench.Tests. Risk 13, SEC-07 and fail-closed are unchanged.
- Test-only: FakeSquad.ResolveWith and DisposingTheTabCancelsAnInFlightResolve (SEC-08: the resolve gets the load's token, Dispose cancels it, and nothing is read). No assertion was weakened.
- CI 11/11. Local run: 2888/0/28. Comment 7895918443.
- Lesson: a test hook that exposes `TaskCompletionSource.Task` and not the TCS is a read-only observation. Check that the field is readonly and that src has no caller.

### 2026-12-20: PR #266 security re-review (rebase onto 4d437bd after #250; commit 6 by Ripley): APPROVE at b4a8d57
- Range-diff run locally: commits 1 and 3 changed in context lines only, and 2, 4 and 5 are identical. 4 and 5 still touch only HeadlessUiTurns.cs and NewSessionHostsTests.cs.
- Commit 6: the tab calls `_clients.ReadAsync(project, ct)` only in LoadAsync, after ResolveAsync, and always for the detected project, never `root`, so teamRoot is never followed.
  - Resolver failure: no read, shows Unknown, no warning.
  - Linked(null): reads the project's own config, which ruling section 2 allows.
  - Only Read can warn. A cancellation posts nothing.
- Pins: +2 boundary names, + `PinnedHostsCallers=[LoadAsync]`. I diffed every `-` line in tests/ against main; nothing from #250 is weaker.
- Mutants: 9 of 9 killed (B1 followed root, B2 read after a resolver failure, B3 exception fails open, B4 Unreadable warns, B5 read in detect, B6 a LoadAsync overload called from detect, B7 read in Dispose, B8 no escape, B9 cancel shows unknown). B6 gets past the name pin but is killed by behaviour tests (A1 carried).
- A2: the detail-screen read-nothing test does not see FakeSquad.Hosts, because it is a separate fake.
- CI 11/11. Local run: 3182/0/40 (the PR says 3183; the difference is in discovery only). Comment 7896987650.
- Lesson: when a fake is split out (FakeSquad.Hosts), the older "Calls is exactly X" behaviour tests stop seeing that path. Check which test now covers it.
- Lesson (harness): with MTP and xUnit v3, filter by class with repeated `--filter-class "*.Name"`. My `--filter-query` path form matched 0 tests and still exited cleanly.
- Method: scratchpad/b266r/wt (detached), scratchpad/b266r/mut.py.

### 2026-12-20: PR #268 security review (#58 WB-058 "Working now" strip + roster matching, Lambert): REJECT at a0dd96e
- B1, check 4: `TranscriptRecorder.MemberNameOf` puts `MemberAttributor.NameOf(agentId)` (the raw AgentDisplayName) into `TranscriptEntry.MemberName`, with no Prepare or bound. `JournalRecord.Entry` journals it as memberName. On main this path is dead, because the translator always sets `RuntimeMember(agentId, null)`.
- Probe results: a ghp_ token is kept unredacted. A 200k-character name stays 200k. A name over 1.1 MB makes `JournalRecordTooLargeException` escape `Journal()`, because its catch only shortens Text, and that fails the session.
- Required: Bounded() on the marked name, plus fail-first tests for redaction, the bound, and no session failure.
- Passing: SEC-10 (label and name in one string, fixed MatchedText, raw ordinal-ignore-case match), risk 13 (event raised only in LoadRosterAsync's post, exactly the two add_/remove_ pins), and attribution hiding. My mutants: 11 killed, none hung (about 2 s). X8, the match note always visible, is equivalent. CI 11/11. Comment 7897198685.
- Lesson: when a PR starts filling a field that was always null on main, trace every sink of that field (journal, UI) and check that each one redacts and bounds it. A test that covers the sibling field (Dispatch.MemberName) does not cover the new one.
- Lesson (harness): this test exe ran the xUnit v3 native runner (`-class Full.Name`), not MTP's `--filter-class`. Check `--help` first.
- Method: scratchpad/b268/wt (detached), b268/run.sh, b268/mut.py.

### 2026-12-20: PR #268 security re-review (delta a0dd96e..89dde65, Ripley): APPROVE at 89dde65
- B1 is fixed. `MemberNameOf` now returns `Bounded(member.Name ?? Members.NameOf(id))`. Every entry is built in `Make`. The `Journal()` record-too-large fallback builds a new entry with both Text and MemberName cut to 25,000 chars. Dispatch is not journaled, so dropping it in the fallback loses nothing.
- Probes (temporary tests, reverted):
  - ghp_ in a dispatch name, an event name and on streamed and final text: absent from the mark, Dispatch.MemberName, ActiveMember, TranscriptStyle.Attribution/AccessibleName and the raw journal.
  - 200k name: 100,012 chars.
  - 1.2M-char name through PumpAsync: the session stays Running.
  - 100k control-char text plus a 200k control-char name: the fallback cuts the name to 25,012.
  - Withheld path, 30M-char name: only the notice reaches the strip, the mark, the label and the 694-byte journal.
- The ToolResult end rule uses an ordinal FindIndex on ToolCallId. A null id, another id, or a non-result kind ends nobody, so no one can clear or spoof another member.
- Mutants: Y1-Y5 and Y8 killed. Y6 (OrdinalIgnoreCase) and Y7 (prefix) survive. The code is correct and the line predates this delta (A1).
- A2: the name is re-redacted on every entry from the raw name stored in MemberAttributor. That costs about 1.6 s per entry for a 30M-char name.
- CI 11/11. Local run: 90/0 over the 5 classes. Comment 7897852814.
- Lesson: to reach the redactor's withheld path without a hook, feed it about 30M chars. 1M is not enough to hit the 1 s timeout.
- Method: scratchpad/b268/mut2.py, comment2.md.

### 2026-12-20: M3 exit security, #62 step 2/4: PASS-WITH-PO-ITEMS at 6b9c4ac
- Merged equals reviewed for #247, #260, #265, #266 and #267. For #247, Parker's Core approval at 5a2ccae still holds: the Core patch interdiff against 7329c71 is empty.
- #218 confirmed: my REJECT was CI-only, #233 was fixed by #238, and the code is unchanged since the merge.
- #268 confirmed (Parker and I approved 89dde65). Correction to Kane's evidence: his test approval is at a0dd96e, so the B1 delta had no test-role review.
- Correction to "repeat-run green since #238": macOS failed on 05300b5 and 4d437bd, both in SessionStopperTests.StopDuringStarting... It is a test race and has no issue (A1).
- F3 is live in the UI since #267. A followed team's health runs with the followed folder as its cwd, which #263 and #264 do not mention (A2).
- Kane's B2 compares health against $L. The app runs it in $T.
- Docs PR #270 (squad/62-checklist-sync, fa2c7b6) updates the SEC-08, SEC-09 and SEC-11 rows.
- Local run of the SEC-04/07/08/09/11/12 traits: 649/0/16. Comment 7898940898.
- Lesson: "green since X" needs a check of the run list on main, not only the head. A docs-only commit failing a session test is a flake signal.
- Lesson: when a PR makes a dormant setting reachable from the UI, re-read the deferred findings tied to that setting. Also check what else that setting now steers, such as a process's cwd.
- Method: scratchpad/m3 (wt for the PR, edit.py, comment.md).
