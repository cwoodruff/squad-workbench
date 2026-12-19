# Squad Decisions

## Active Decisions

### 2026-12-14: WB-028 CLI harness
**By:** Parker

- `workbench run <folder> <prompt> [--agent x]`; exit 0 completed, 1 failed, 2 stopped, 64 usage.
- Logic is internal CliApp.RunAsync (runtime factory injected) so CI runs it with the fake runtime; Workbench.Tests now references Workbench.Cli (like App); Cli still references Core only.
- Ctrl+C -> manager StopAsync -> whole tree ended and confirmed before exit.
- Live run against the real runtime not done (WA6).

### 2026-12-18: Lambert: Sessions screen (#31)
**By:** Lambert (undated in inbox; dated at merge)

- Sessions page = three groups (Needs you: longest waiting first; Running: newest first; Finished: last ended first), one Button row per session (Tab + Enter/Space, AccessibleName announced).
- `SessionsViewModel` mirrors `SessionFeed.Sessions`; elapsed time ticks via TimeProvider timer, armed only while unfinished sessions exist.
- Opening a row calls `INavigator.ShowSessionDetail`; `MainWindowViewModel.Content` shows the detail VM over the Sessions page. Detail is a stub until #33.
- `SessionFeed`/`SessionsViewModel` constructors no longer require the UI thread (unbound at that point); UI-only members still do.

### 2026-12-18: Lambert: New session flow (#32)
**By:** Lambert (undated in inbox; dated at merge)

- New session screen opens over Sessions via `INavigator.ShowNewSession()` (button on the Sessions page); Start opens the session detail.
- Agent: explicit field wins; otherwise `squad` when the folder is a Squad project, else none (runtime default). FellBack => notice on the session detail.
- Core gaps (not changed): `IProjectDetector`/`ProjectDetector`, `WorkbenchSettings`/settings store and `UserDirectories` are internal, so the App mirrors the Squad marker rules in `FolderProjectInspector` and stores recent folders in `%APPDATA%/SquadWorkbench/recent-folders.json` (`JsonRecentFolders`). `StartSessionRequest` has no Model, so the Model field is read-only "Automatic". Ask Parker for public detector, paths and Model.

### 2026-12-18: Lambert: Session detail (#33)
**By:** Lambert (undated in inbox; dated at merge)

- Transcript is a virtualized ListBox of `TranscriptEntry`; text is bound to plain `TextBlock.Text` (never inlines/markup), styled by kind through converters (`TranscriptStyle`); the kind is also a text label so colour is not the only cue.
- Tail-follow is an attached behaviour (`Behaviors/TailFollow`), two-way bound to `IsFollowingTail`; "Jump to latest" resumes it. No view code-behind.
- Stop asks inline (no modal): Stop -> "Stop session"/"Keep running"; final state from `SessionText.Final`.
- Squad and Info tabs are placeholders.

### 2026-12-18: Lambert: Needs you inbox and approval cards (WB-040, #40)
**By:** Lambert (undated in inbox; dated at merge)

- **One card instance per approval.** `NeedsYouFeed` keeps one `ApprovalCardViewModel` per pending `ApprovalId` and shows it in both the Needs you screen and the session detail. A decision in either disables the card at once (both buttons, `IsDecided`) and the feed drops it from both when `NeedsYouList` drops it. Nothing else decides.
- **Never default, never auto-focused.** Neither button sets `IsDefault` or `IsCancel`, and nothing focuses a button when a card appears. Enter on the card or window does nothing. Enter on a button the user tabbed to presses it, as for any button.
- **Display text only through `ApprovalText.MakeVisible`.** Command, title, paths, URLs, kind, member and project are shown as plain text (`SelectableTextBlock`, wrapped, no trimming, no max height, no scroll viewer around the command). The card shows the runtime's kind string as well as the word for the kind.
- **Broker wired into the composition root.** `AppHost` now registers one `ApprovalBroker` as `IApprovalBroker` (no deny-after timeout: the Settings screen has no such setting yet, so approvals wait until answered), passes it to `SessionManagerFactory.Create`, and registers `NeedsYouList` and `NeedsYouFeed`. The app no longer uses `DenyAllApprovalBroker`. The CLI still does (not in scope).
- **Inline approvals can push the transcript down.** The inline list in the session detail has no height cap, because capping would hide part of a command. A very long command makes the transcript area small; the Needs you screen is the fallback.
- **Needs from Parker (none blocking).** `NeedsYouList.Changed` fires on any thread, so the UI marshals it (one coalesced posted rebuild). A settings-backed deny-after timeout needs the Settings screen to carry `DenyAfterTimeout`.

### 2026-12-18: Lambert: tray icon (WB-041)
**By:** Lambert (undated in inbox; dated at merge)

- State logic lives in `TrayStatus`/`TrayController` (testable, no Avalonia); `AvaloniaTrayPresenter` is the only code touching `TrayIcon`. Controller follows the UI-thread feeds (SessionFeed 50 ms flush), well inside the 1 s target.
- Idle = grey ring, running = blue disc, needs you = orange disc with count ("9+" above nine; Spike C: no badge property). Tooltip and the "Needs you (n)" menu text state it in words.
- `TrayController.IsAvailable` is the signal #42 uses to decide hide-on-close. macOS/Windows: true once the icon is created. Linux: icon is shown but availability is false (no way to detect a status-notifier host; untested in Spike C), so close quits there.
- Needs manual macOS verification: icon visibility (notch), each menu item, state changes.

### 2026-12-18: Lambert: hide to tray and quit (WB-042)
**By:** Lambert (undated in inbox; dated at merge)

- `ShutdownMode.OnExplicitShutdown`; `Window.Closing` (wired in App, views stay logic-free) goes through `QuitFlow.OnWindowClosing`: user close hides while `TrayController.IsAvailable`, else runs the quit flow. Non-user closes (OS shutdown, app exit) and closes while exiting go ahead.
- Quit: no running session -> exit at once; otherwise confirm dialog (neither button default, Esc cancels) -> `StopAllAsync` -> re-check none still running -> exit. If a session will not stop the app stays open and shows an error (no orphan agent process); retry is possible.
- OS shutdown/sign-out/signal: `ShutdownRequested` marks exiting; the existing `ShutdownCoordinator` stops and disposes the host, and `SessionManager.DisposeAsync` stops every session. No confirmation (cannot ask). Whether macOS waits long enough on logout needs manual verification.
- Linux: tray availability is false (undetectable host), so close quits there.
- Core note: "no process remains" relies on `StopAllAsync` ending process trees; verified only via fakes here, Kane's acceptance test #46 should check real processes.

### 2026-12-18: Lambert: Debug test failures (squad/fix-debug-test-failures)
**By:** Lambert (undated in inbox; dated at merge)

- UiThread.Assert is unchanged. Tests that build the host now register `ManualUiDispatcher` as `IUiDispatcher` (TestAppHost, and the direct `AppHost.Build` in the host-per-OS theory), so the resolving test thread is the UI thread.
- The no-logic guard skips a nested type only when it has `CompilerGeneratedAttribute` AND is named `XamlClosure_*`. Skipping every compiler-generated type would also skip C# lambda closures (`<>c`), which carry the same attribute and must stay flagged (existing controls prove it). Added a control: a hand-written `XamlClosure_1` is still flagged.
- Recommendation for Brett (CI not changed by me): a Debug test leg is advisable. Debug-only code (`[Conditional("DEBUG")]` asserts, XAML closures) is shipped to developers but never exercised in CI, which is how 9 failures hid. Cheapest form: `dotnet test --solution Workbench.sln -c Debug` on one OS (ubuntu), not the full matrix.


### 2026-12-18: Bishop: #47 (WB-047) is closeable on its acceptance criteria as of main 6364616
**Logged:** 2026-12-18T14:08:12
**By:** Bishop
**What:** #47 (WB-047) is closeable on its acceptance criteria as of main 6364616. The only gate left is the policy for the in-flight #179/#180 fixes.
**References:** #47, #179, #180, #181, #182, #183, #186, #193, #46, docs/security/checklist.md, docs/security/m2-approval-path-review-47.md
**Why:** Assessment of #47 against main 6364616 (2026-12-18). Read-only, nothing changed.

AC1, written review committed under docs/security/: MET. docs/security/m2-approval-path-review-47.md landed in PR #183 (c0c1a4a). It is byte-identical to my 2026-12-15 comment. It is a snapshot, so its "stays OPEN" lines are now out of date. An addendum is optional.

AC2, every finding has an issue and is fixed or accepted by the PO: MET. Findings and their state:
- #179: issue open, PO-accepted for M2.
- #180: issue open, PO-accepted for M2.
- #181: issue open, PO-accepted as a follow-up.
- #182 (checklist and trait gap): fixed by PR #183.
- PR #193 `find` allowlist hole: fixed in 19985c0, re-reviewed APPROVE.
Three minor residuals from my review have no issue and are not named in the PO's acceptance: unbounded PossiblePaths/URL counts with the `_used` set growing without limit, pattern-only secret redaction, and the CLI's DenyAll broker. I listed them as residual risks, not findings, so they do not block. Strictly they should either get an issue or a one-line PO acceptance.

AC3, checklist rows SEC-01/02/03/10 name passing tests: MET.
- All 27 named tests exist on main, each exactly once and each with its matching [Trait("Security","SEC-nn")].
- None of them is live. CI runs them with --filter-not-trait Category=Live, and CI on main 6364616 passed.
- SEC-01, SEC-02 and SEC-03 are marked Passing.
- SEC-10 is marked "Passing for transcripts and approval cards; space-like chars/homoglyphs not covered (#179)". That gap is PO-accepted, so I count the row as Passing.

Live tests (LiveSideEffectTests, Category=Live, WB_LIVE_COPILOT=1):
- They carry no SEC trait and are not named in the four rows, so they are not an AC3 dependency.
- PR #193 records "all 9 pass, one at a time, macOS", but on head 54b0229, before 19985c0 removed `find` from the read-only allowlist.
- The 10th test, ARealSessionStartClaimsExactlyOneRuntimeProcessOfThisProcess, was run once in PR #186.
- So no live run is recorded at the merged head.

Remaining actions:
1. PO decides whether #47 waits for the #179 and #180 fixes (Lambert, Parker) or closes now on the PO acceptance. If it waits, Bishop re-reviews each PR when it opens (none was open at assessment time). After the #179 fix, the SEC-10 row status text needs an update (owner: the #179 PR author, verified by Bishop).
2. Optional, recommended, not an AC: the PO runs the full live suite once on the PO's Mac at main and records the result on #46 or #47. Only the PO can do this (it spends Copilot usage).
3. Optional, PO: a one-line acceptance of the three unfiled residuals, or file issues for them.
4. Close #47. Its task checkboxes are unticked and should be ticked when it closes.

### 2026-12-18: PO: #43 (macOS notifications) moves from M2 to M4; PR #192 stays unmerged until PO review
**Logged:** 2026-12-18T14:09:43
**By:** Chris Woodruff (PO), recorded by Squad coordinator
**What:** #43 (macOS notifications) moves from M2 to M4; PR #192 stays unmerged until PO review
**References:** #43, #192, #177, M2, M4
**Why:** 2026-12-18. The Product Owner chose to defer WB-043 / #43 to milestone M4 (Daily-driver hardening on macOS) rather than approve spec-change PR #192 (option B: native UNUserNotificationCenter interop on macOS, Labs for Windows/Linux) now. M2 can close without macOS notification delivery. PR #192 stays open and unmerged until the PO reviews it, and the #177 spike PR stays unmerged by design.

### 2026-12-18: PO: #47 (WB-047) closed by PO; three unfiled residual risks accepted
**Logged:** 2026-12-18T14:14:24
**By:** Chris Woodruff (PO), recorded by Squad coordinator
**What:** #47 (WB-047) closed by PO; three unfiled residual risks accepted
**References:** #47, #179, #180, #181, WB-061
**Why:** 2026-12-18. The PO closed #47 (WB-047, M2 security review of the approval path) on Bishop's closure check: all three acceptance criteria are met on main 6364616. #179 and #180 had already been accepted for M2, and #181 as a follow-up.

The PO accepts three residual risks that have no issue:
1. Nothing limits how many paths and URLs one request can carry, and the set of used approval ids grows for as long as the broker runs.
2. Secrets in commands are redacted only by pattern matching.
3. The CLI uses the deny-all broker.

These were accepted for M2 and are not filed as issues. Revisit them at the M3 security review (WB-061).

### 2026-12-18: Parker: #180 journal records approvals from the broker side (JournaledApprovalBroker; recorder closes open approvals before JournalEnd)
**Logged:** 2026-12-18T14:14:48
**By:** Parker
**What:** #180: the journal records approvals from the broker side too. Each session gets a JournaledApprovalBroker, and the recorder closes open approvals before JournalEnd.
**References:** #180, #170, #44, PR #194, WB-044, WB-035, FR-23, SEC-01, Bishop, Kane
**Why:** Problem: the journal learned about approvals only from the adapter's PermissionRequested and PermissionResolved events. A stop between broker registration and announcement lost the request entirely. This happens with the fake's register-then-announce order. A refused PermissionResolved publish lost the outcome. This happens with Copilot's announce-then-register order.

Decision:
1. SessionManager gives each session's adapter a JournaledApprovalBroker (Core/Sessions) that wraps the shared broker. RequestAsync notes the request in the session's TranscriptRecorder before it calls the shared broker, then attaches the broker's task. Decide, TryDecide, Pending and PendingChanged pass through. It never decides anything.
2. If an outcome event arrives for a request that was registered but never announced, the recorder journals a request entry built from the ApprovalRequest first, then the outcome.
3. SessionManager.CloseAsync calls TranscriptRecorder.CloseApprovals(now) before JournalEnd. It journals every approval still open. The outcome is the broker's state when that is Denied, Expired or Cancelled, and Cancelled otherwise. An Allowed resolution whose outcome event never arrived is journaled as Cancelled, because the adapter returns allow only after it publishes PermissionResolved (SEC-01). The journal records what the runtime received, not what the broker decided.
4. Fail-closed: after CloseApprovals, the session broker throws InvalidOperationException without registering. The adapter treats that as a deny, so no request can be pending or allowed without a journal. Adapter publish-failure denial is unchanged. Neither adapter was touched.
5. A repeated or late PermissionRequested is not journaled again. It is also not counted as pending and causes no AwaitingApproval move.

Known edge: if the pump hits its 5 s PumpEndWait timeout, a published Allowed outcome could still be unapplied when CloseApprovals runs. That outcome would then be journaled as Cancelled. This is not observed in practice; it is noted for Bishop.

Synthesized request entries carry no Member name, because ApprovalRequest has none. The ToolCallId is kept.

(Superseded in part by Ripley's 2026-12-18T14:47:41 revision below: an unreported Allowed is now journaled as "unconfirmed", not Cancelled.)

### 2026-12-18: Bishop: PR #194 (#180 journal race, Parker) security review: REJECT at baea0c9
**Logged:** 2026-12-18T14:17:39
**By:** Bishop
**What:** PR #194 (#180 journal race, Parker) security review: REJECT at baea0c9
**References:** #194, #180, FR-23, SEC-01, Parker
**Why:** Verdict: REJECT at baea0c9.

What holds:
- JournaledApprovalBroker cannot approve or change a decision. It passes everything through, and its one added exit, a throw after close, is a deny.
- Fail-closed is unchanged in both adapters.
- After close, no request reaches the shared broker.
- Denied, Expired and Cancelled are journaled from the broker's own result.

Required changes:
1. The journal can record an executed allow as Cancelled (FR-23, #180 acceptance). The adapter allows after a successful publish, which is a TryWrite to the event channel, not after the event is recorded. SettleCoreAsync waits only 5 s (PumpEndWait) for the pump. CloseAsync then disposes the runtime, which completes the channel but does not drain it, and calls CloseApprovals. Unreported maps the broker's Allowed to Cancelled. The real PermissionResolved(Allowed) applied afterwards is dropped because _approvalsClosed is set. Fix either way:
   (a) Drain the pump to the end of the completed stream before CloseApprovals.
   (b) Journal an unreported broker Allowed as an explicit unconfirmed state, never as Cancelled, and do not drop outcome events that arrive late.
   Either fix needs a test that holds the pump past PumpEndWait with a published allow.
2. The SEC-01 trait sits on two journal-only tests that do not prove SEC-01:
   - ARegisteredRequestThatIsNeverAnnouncedIsJournaledAsCancelledWhenTheSessionCloses
   - AnOutcomeTheAdapterNeverReportedIsTheBrokersDenialOrCancelled
   Move both to a non-SEC trait. Keep SEC-01 on ARequestWhoseAnnouncementIsOvertakenByAStopIsJournaledWithItsOutcome and OnceTheJournalIsClosedARequestIsRefusedAndNeverReachesTheBroker.

Rulings:
- SEC-01, not SEC-02, is the correct requirement. SEC-02 covers CLI flags and the connection environment variables, so #180's SEC-02 reference is a mislabel.
- Not updating checklist.md is correct under the 2026-12-12 decision. The row's meaning is unchanged and WB-047 updates rows.

Reviewer lockout: the revision goes to someone other than Parker. Bishop re-reviews.

### 2026-12-18: Ripley: #179 follow-ups triaged into M3 (#195, #196, #197); SEC-10 checklist row reworded in PR #198
**Logged:** 2026-12-18T14:23:16
**By:** Ripley
**What:** #179 follow-ups triaged into M3 (#195, #196, #197); SEC-10 checklist row reworded in PR #198
**References:** #179, #174, #195, #196, #197, #198, #194, Bishop, Lambert, Parker, Kane, SEC-10
**Why:** #179 was closed as fixed by #174 (8b6ee25), as Bishop approved. His advisories are now tracked as issues, all in M3 next to the WB-061 security review:
- #195 (B): space-like characters (U+00A0, U+2000-200A, U+3000) and homoglyphs are not escaped. Owner: Lambert. Homoglyph handling needs a Ripley/Bishop design decision before implementation. The options are a script allow-list, UTS #39 mixed-script flagging, or an accepted residual risk.
- #196 (C): the transcript shows model-supplied member names without the "reported by the agent" label (TranscriptRecorder.cs:230-231, 356). Owners: Lambert, with Parker.
- #197 (A+D): tag the two per-class theories with the SEC-10 trait, and add a test that the journaled approval entry escapes the title, paths and URLs. Owner: Kane. Must not touch the journal code while #194 is under review lockout.
PR #198 rewords the SEC-10 row in docs/security/checklist.md with Bishop's text, citing #195 and #197. It is docs only and not merged. When #197 lands, the "per-class, not yet tagged" text must be removed.

### 2026-12-18: Bishop: PR #198 (SEC-10 checklist row after #179) security review: APPROVE at ecbf518
**Logged:** 2026-12-18T14:24:00
**By:** Bishop
**What:** Security review verdict: APPROVE PR #198 (SEC-10 checklist row after #179) at ecbf518
**References:** #198, #179, #195, #197, #174, WB-015, WB-033, Ripley
**Why:** APPROVE at ecbf518. Docs only: one line changed in docs/security/checklist.md (the SEC-10 row), nothing else.

- The Status column matches the wording from my #179 verdict. #195 is linked in the checklist's usual style, and the stale "(open issue #179)" was removed.
- The Tests column adds InvisibleCharactersOutsideTheBasicSetAreShownAsOneCodePoint (tests/Workbench.Tests/Approvals/ApprovalTextTests.cs) and InvisibleCharactersAreVisibleInTheCommandTitlePathUrlProjectAndFolder (tests/Workbench.Tests/App/NeedsYouTests.cs), marked "per-class, not yet tagged" with a link to #197. Both tests are on main, and neither has the SEC-10 trait yet. The six tests the row already listed are still on main.
- #195 (space-like characters and homoglyphs) and #197 (tag the theories, journal escaping test) are open and correct. #174 is the merged WB-040 PR.
- The row follows WB-015: the owner is still WB-033 and the status still starts with Passing. Follow-up: when #197 lands, the row must drop "per-class, not yet tagged".

### 2026-12-19: PO: live Copilot test runs are deferred until a milestone that requires them (likely M4)
**Logged:** 2026-12-19T14:02:51
**By:** Chris Woodruff (PO), recorded by Squad coordinator
**What:** PO: live Copilot test runs are deferred until a milestone that requires them (likely M4)
**References:** #47, #46, WB-062, M3, M4, LiveSideEffectTests, Bishop, Kane, Ripley
**Why:** 2026-12-19. The Product Owner decided that, for now, no work needs a live GitHub Copilot session.

- Members must not ask the PO for live Copilot runs (WB_LIVE_COPILOT=1, Category=Live, LiveSideEffectTests), and must not make them a precondition for completing, reviewing or closing work.
- Verification uses the offline suite (what CI runs: --filter-not-trait "Category=Live") and Workbench.FakeAgent.
- The optional live-suite run that Bishop recommended after the #47 review (not an AC) is deferred. Whether it is still needed gets decided again when a milestone requires it, most likely M4 (Daily-driver hardening on macOS).
- Out of scope: the build's pre-fetched copilot-runtime 1.0.107 archive. It is a build input, not a live run, and stays as it is.
- Reviewers judge M3 work without live evidence. WB-062 (M3 exit) has no live requirement.
- If a spec requirement or an issue AC explicitly requires live evidence, the owner flags it to the PO and does not drop it silently.

Why: no M3 issue or exit criterion needs a live session, and live runs spend the PO's Copilot entitlement.

### 2026-12-19: Ripley: PR #206 review: APPROVE at 725f0c2
**Logged:** 2026-12-19T14:10:50
**By:** Ripley
**What:** PR #206 review: APPROVE at 725f0c2
**References:** #206, #205, #194, #47, #180, #179, Bishop
**Why:** APPROVE at 725f0c2c5065073dd8d233881adb28eb71240c9a (#205, Bishop, docs only, 2 files under docs/security/).

- AC1 is met. The SEC-01 row names both race tests. A local `dotnet test --filter-trait "Security=SEC-01" --list-tests` on Workbench.Tests finds 10 tests, including all 4 cases of ARequestWhoseAnnouncementIsOvertakenByAStopIsJournaledWithItsOutcome and OnceTheJournalIsClosedARequestIsRefusedAndNeverReachesTheBroker. The row says "unconfirmed", which matches the code (TranscriptRecorder.cs:355/368) and the test InlineData("allow","unconfirmed"). The #194 PR description says "cancelled"; that description is out of date and the code wins.
- AC2 is met. The status note only adds lines. Each claim checks out on GitHub:
  - #47 was closed by the PO on 2026-12-18, comment 7842927991.
  - #179 was fixed by #174, with #195 and #197 in M3.
  - #180 was fixed by #194.
  - #182 is closed.
  - #181 is open in M3.
  - The three residual risks match the PO's closing comment word for word.
- AC3 is met. No file under src/ or tests/ changes.
- It is consistent with the #47 closure, the #179 triage, the #180/#194 entries and the 2026-12-19 decision deferring live runs. The note makes no live-run claim.

Advisories:
1. The PR body's line "Whether M2 closes without the live re-run is the PO's decision" is out of date given the 2026-12-19 decision. Leave it out of the squash message.
2. The "#182 is fixed" line could name #183.
3. CI was still pending at review time.

Comment: https://github.com/cwoodruff/squad-workbench/pull/206#issuecomment-7868541892

### 2026-12-19: Design review: M3 Squad integration contracts and build order
**Logged:** 2026-12-19T14:11:46
**By:** Ripley
**What:** Design review: M3 Squad integration contracts and build order
**References:** #49, #50, #51, #52, #53, #54, #55, #56, #57, #58, #59, #60, #61, #62, #163, #196, #204, Brett, Parker, Lambert, Kane, Bishop, SEC-04, SEC-05, SEC-06, SEC-07, SEC-08, SEC-09, SEC-10, SEC-11, SEC-12, SEC-13, ADR-0004
**Why:** Facilitator: Ripley. Base: main at ba3ce92. Inputs: spec WB-049..WB-062, 2.7, 2.8, 2.10, 2.14; ADR-0004; Spike B; existing Core code. This is the build contract; names follow spec 2.10 except where noted (2.10 allows the Core engineer to adjust names).

#### 0. Ground rules that already hold on main (reuse, do not re-implement)
- Core types are `internal` by default and Workbench.App has NO InternalsVisibleTo (only Tests, JournalWriter, Copilot.Tests). So every type the App consumes below is `public`; implementations stay `internal sealed` and are registered in `AddWorkbenchCore` (src/Workbench.Core/WorkbenchCoreServiceCollectionExtensions.cs). Do not add InternalsVisibleTo for the App.
- Reuse: `SquadContext/RealPath` (realpath + `RealPath.Comparison`), `IO/RegularFile.OpenForRead` (no-follow, refuses FIFOs/devices), `Runtime/RuntimeNames.Pattern` (SEC-11 regex, single source), `Diagnostics/SecretNames.IsSecretName` (SEC-12 token-like names, same rule as redaction), `SquadContext/ProjectDetector`/`ProjectInfo.SquadMarkerDirectory`, `Settings/WorkbenchSettings.FollowExternalSquadState`, `Runtime/MemberAttributor` + `RuntimeCapabilities.MemberAttribution` (Partial on the Copilot adapter).
- No new project, no new package. New folders only: `Workbench.Core/Processes`, `Workbench.Core/Health`, `Workbench.App/ViewModels/Squad`, `Workbench.App/Views/Squad`.

#### 1. Contracts, files and owners

##### 1a. Brett, #49: `src/Workbench.Core/Processes/` (namespace `Workbench.Core.Processes`, all internal)
- `ExecutableKind` enum: `Native`, `ScriptWithShebang`, `WindowsShim` (.cmd/.bat), `Other`.
- `SquadCliLocation` record: `Status` (`Found`, `NotFound`, `Unavailable`), `string? Path` (absolute, realpath), `ExecutableKind Kind`, `string? Reason`.
- `ISquadCliLocator { SquadCliLocation Locate(); }` - walks PATH, skips empty, relative and `.` entries, never looks in the working directory, on Windows honours PATHEXT but returns `Unavailable` with reason when only a shim (.cmd/.bat/.ps1/extensionless) exists (SEC-05, until M5).
- `ProcessRunRequest(string ExecutablePath, IReadOnlyList<string> Arguments, string WorkingDirectory, TimeSpan Timeout, int MaxOutputBytes)`.
- `ProcessOutcome` enum: `Exited`, `NotFound`, `Unavailable`, `TimedOut`, `OutputTooLarge`, `Crashed`, `StartFailed`. A non-zero exit is `Exited` with `ExitCode`; it is NOT a failure (health exits 1 with a valid report).
- `ProcessRunResult(ProcessOutcome Outcome, int? ExitCode, byte[] StdOut, string StdErrText, string? Reason)`.
- `IBoundedProcessRunner { Task<ProcessRunResult> RunAsync(ProcessRunRequest r, CancellationToken ct); }` - `UseShellExecute=false`, `ArgumentList` only (never `Arguments`), absolute path only (throws on relative), reduced environment (below), reads stdout and stderr concurrently with one combined byte cap, on timeout/cap/cancel kills the whole tree (`Kill(entireProcessTree: true)`) and waits for exit before returning.
- `ChildEnvironment.Reduce(IDictionary env)` (static, internal): copy of the parent environment minus every name `SecretNames.IsSecretName` flags, minus `GH_*`, `GITHUB_*`, `COPILOT_*`, with PATH rebuilt from absolute entries only (drops empty, relative and `.` entries). One function, unit-tested, used by every child process in this module.
- `ISquadCliRunner { Task<ProcessRunResult> RunAsync(IReadOnlyList<string> args, string workingDirectory, CancellationToken ct); }` - locator + runner with Squad defaults: timeout 10 s, cap 1 MiB. This is the only thing #50 (and later the doctor) consumes.
- Test helper: `tests/Workbench.FakeSquad` console (apphost named `squad`/`squad.exe`) with modes hang, hang-with-grandchild, flood, crash, print-args, print-env, emit-file <fixture>. Parker (#50) and Kane (#60) reuse it; do not create a second fake.
- Brett owns `Processes/*`, `ChildEnvironment`, `tests/Workbench.FakeSquad`, `tests/Workbench.Tests/Processes/*`.

##### 1b. Parker, #51: shared SquadContext primitives + config (namespace `Workbench.Core.SquadContext`)
Shared primitives land in #51 because it is first; #52, #53, #54, #55 reuse them unchanged:
- `public sealed record SquadRoot(string ProjectDirectory, string AcceptedRoot, string SquadDirectory, SquadRootSource Source)`; `public enum SquadRootSource { ProjectLocal, LinkedFollowed }`. `AcceptedRoot` is the realpath of `ProjectInfo.SquadMarkerDirectory` for local projects. #51 also ships `internal static SquadRoot SquadRoot.ForLocalProject(ProjectInfo)`; #55 adds the linked case.
- `public sealed record SquadWarning(SquadWarningKind Kind, string Message)`; kinds include `InvalidName`, `Unreadable`, `Refused`, `Truncated`, `LinkedTeam`. Messages never contain the rejected value (no echo).
- `internal static class ConfinedFile` with `Task<ConfinedRead> ReadAsync(string acceptedRoot, IReadOnlyList<string> relativeSegments, int capBytes, CancellationToken ct)`; `ConfinedRead` = `Found(byte[] Bytes, bool Truncated)` | `Absent` | `Refused(ConfinementReason)`. Rules: segments are fixed literals or SEC-11-valid ids (assert, throw on separators or `..`); realpath every parent and the file; each must stay under `acceptedRoot` (`RealPath.Comparison`); open with `RegularFile.OpenForRead`; after open, re-check the opened handle's final path is still under the root (closes the check-then-open race); truncate at the cap on a UTF-8 boundary.
- Config: `public sealed record SquadConfig(ConfigStatus Status, string? DefaultModel, IReadOnlyDictionary<string,string> AgentModelOverrides, ModelProfile? ModelProfile, bool? EconomyMode, CostCategory? MaxCategory, IReadOnlyList<string>? Clients, StateBackendKind? StateBackend, string? TeamRoot, string? StateLocation, string? ProjectKey, IReadOnlyList<SquadWarning> Warnings)`.
  - `ConfigStatus { Absent, Read, Unreadable, Refused }`; `ModelProfile { QualityFirst, Balanced, Economy, Hydrafusion }`; `CostCategory { Lightweight, Versatile, Powerful }`; `StateBackendKind { Local, Orphan, TwoLayer, ExternalStub, Other }` (`Other` = unrecognized; treated as non-local, name not echoed).
  - `Clients == null` means the key is absent (#57: no warning); empty list means present but empty. Client slugs are validated with `RuntimeNames.Pattern`, invalid ones dropped with a warning.
  - `TeamRoot`, `StateLocation`, `ProjectKey` are untrusted hints for #55 only; never shown raw, never used as a path outside #55.
- `public interface ISquadConfigReader { Task<SquadConfig> ReadAsync(SquadRoot root, CancellationToken ct); }`.
- Parker owns `SquadContext/SquadRoot.cs`, `SquadWarning.cs`, `ConfinedFile.cs`, `SquadConfig*.cs`.

##### 1c. Parker, #52: roster
- `public sealed record SquadMember(string DisplayName, string? Role, string? Authority, IReadOnlyList<string> RoutingHints, string? Id)` - `Id` is the `agents/<id>/` name, null when it fails SEC-11 (member stays visible, documents excluded). DisplayName is kept as written ("Fact Checker", "@copilot") and is plain text only.
- `public enum RosterSource { CapabilitiesBlock, TeamMd, None }`.
- `public sealed record SquadRoster(RosterSource Source, IReadOnlyList<SquadMember> Members, IReadOnlyList<SquadWarning> Warnings)` with public constructors (the #53 AC test builds one directly with `Id = "../../.ssh"`).
- `public interface ISquadRosterReader { Task<SquadRoster> ReadAsync(SquadRoot root, CancellationToken ct); }`. Capabilities file is `.github/agents/squad.agent.md` under `root.ProjectDirectory`; `team.md` under `root.SquadDirectory`. Both read through `ConfinedFile`.

##### 1d. Parker, #53: documents (spec 2.10 signature adjusted)
- `public enum SquadDocumentKind { Team, Decisions, Routing, Config, Charter, History }`; `public sealed record SquadDocument(SquadDocumentKind Kind, string? Member)` with factories `SquadDocument.Team`, `.Charter(string member)` etc.
- `public enum DocumentStatus { Found, Absent, Refused, StoredOnBackend, LinkedTeam }` - all five defined now so #54/#55 do not change the shape; #53 returns only the first three.
- `public enum DocumentRefusal { NotOnRoster, Confinement, NotRegularFile }`.
- `public sealed record DocumentResult(DocumentStatus Status, string? Text, bool Truncated, DocumentRefusal? Refusal, string? BackendName, string? Explanation)`.
- `public interface ISquadDocumentProvider { Task<DocumentResult> ReadAsync(SquadRoot root, SquadRoster roster, SquadDocument doc, CancellationToken ct); }` - path comes only from a switch on `Kind` (SEC-06); a member is accepted only if `roster.Members` has that exact `Id`; read via `ConfinedFile` with cap 262144 bytes (SEC-09); UTF-8 decode with replacement.

##### 1e. Parker, #50: health (`src/Workbench.Core/Health/`, namespace `Workbench.Core.Health`)
- `public enum HealthStatus { Pass, Info, Warn, Fail, Skip, Unknown }`; `public sealed record HealthCheck(string Id, HealthStatus Status, string? Message)` (unknown ids/statuses kept as `Unknown`; raw status not echoed beyond a SEC-11-valid id).
- `public sealed record HealthMetadata(string? StateBackend, string? ResolvedTeamRoot, string? ResolvedSquadDir)` - paths are untrusted hints, consumed only by #54/#55.
- `public sealed record HealthResult(bool Available, string? UnavailableReason, string? SquadVersion, bool? OverallPass, IReadOnlyList<HealthCheck> Checks, HealthMetadata? Metadata)`. Reason text maps `ProcessOutcome` 1:1 (not found, unavailable with reason, timed out, too much output, crashed, unreadable report).
- `public interface ISquadHealthRunner { Task<HealthResult> RunAsync(string projectDir, CancellationToken ct); }` (spec 2.10 as is) + `internal static HealthReportParser.Parse(ReadOnlySpan<byte>)` for fixtures. Per-project cache, 30 s, `TimeProvider`. Never called from SessionManager or the start path.
- SEC-13 architecture test lives in `tests/Workbench.Tests/Architecture/` (Parker).

##### 1f. Parker, #54 and #55
- #54: `internal sealed class BackendAwareDocumentProvider : ISquadDocumentProvider` decorating #53's provider; backend = `HealthMetadata.StateBackend` else `SquadConfig.StateBackend` else Local. For Decisions/History with any non-Local backend (including `Other`) return `StoredOnBackend` with the backend's known display name. Fixture note: `health/state-external-stub.json` reports metadata `local` while config says `external-stub`; health wins, per 2.14, and the test must pin that.
- #55: `public interface ISquadRootResolver { Task<SquadRootResolution> ResolveAsync(ProjectInfo project, HealthResult? health, CancellationToken ct); }`; `SquadRootResolution` = `Local(SquadRoot)` | `Linked(SquadRoot? followed, string explanation)`. Setting read only from the user settings store (`FollowExternalSquadState`); nothing in the repository is consulted for it. With it off, documents return `LinkedTeam` with an explanation that names the setting.

##### 1g. Lambert, App (#56, #57, #58, #59)
- #56: `src/Workbench.App/ViewModels/Squad/` (`SquadTabViewModel`, `SquadMemberViewModel`, `SquadDocumentViewModel`, `SquadHealthViewModel`) and `src/Workbench.App/Views/Squad/SquadTabView.axaml`. Consumes only `ISquadRootResolver`, `ISquadConfigReader`, `ISquadRosterReader`, `ISquadDocumentProvider`, `ISquadHealthRunner` via DI. Loads nothing until the tab opens. Text through `TextBlock`/`SelectableTextBlock` only, never markdown (SEC-10). Each `HealthStatus` gets icon + text label + AutomationProperties.Name (not colour alone). Tab visibility uses the existing `FolderProjectInspector` until #163 makes the Core detector public (do not block on #163).
- #57: hosts from `SquadConfig.Clients`; New session warning when `Clients != null && !Clients.Contains("copilot", OrdinalIgnoreCase)`; suggested command `squad client add copilot` (form verified by fixture `config/clients.json`, captured with `squad client add claude`). Never blocks Start.
- #58: see verdict below. Files: `ViewModels/Sessions/MemberStripViewModel.cs` + view; consumes `RuntimeEvent.Member`, `MemberAttributor`, `RuntimeCapabilities.MemberAttribution`, roster from #52.
- #59: Core reader `src/Workbench.Core/SquadContext/GitContextReader.cs` (`public interface IGitContextReader { GitContext? Read(string workingDirectory); }`, Lambert writes, Parker reviews) and `ViewModels/InfoTabViewModel.cs`. Reads `.git` (dir or `gitdir:` file), `commondir`, `HEAD`, `config` only, each via `RegularFile` with a 64 KiB cap; never runs git.

##### 1h. Kane #60 and Bishop #61
- Kane: `tests/Workbench.Tests/SquadContext/SquadFixtureSuiteTests.cs` driven by `tests/fixtures/squad/fixtures.json`, with a meta-test that every fixture path appears in at least one case; expected results in `tests/fixtures/squad/expected/*.json`; refresh guide `tests/fixtures/squad/REFRESH.md`; covered range "Squad 2.0.0".
- Bishop: `docs/security/m3-file-access-and-spawning-review.md`, checklist rows SEC-04..08 and SEC-12 in `docs/security/checklist.md`.

#### 2. Risks and edge cases (each needs a named test in the owning PR)
1. Shebang lookup (#49): npm's `squad` on macOS/Linux is `#!/usr/bin/env node`; `env` resolves `node` from the CHILD's PATH. A relative or empty PATH entry lets a planted `node` in the project run. `ChildEnvironment.Reduce` must drop non-absolute PATH entries; test with a planted `node` in the working directory.
2. Windows (#49): npm installs `squad.cmd`, `squad.ps1` and an extensionless sh script; all three are shims, so the expected Windows result in M3 is `Unavailable` with reason. Never pass a shim to CreateProcess (it would route through cmd.exe). Test on windows-latest.
3. Tree kill (#49): `hang-with-grandchild` must leave no process; the grandchild holding stdout open must not keep `RunAsync` from returning (read with the cap, then kill, then stop reading).
4. Output deadlock (#49): stdout and stderr read concurrently; the cap counts both.
5. Reduced env (#49, SEC-12): prove with `print-env` that `GITHUB_TOKEN`, `GH_TOKEN`, `COPILOT_*`, `*_SECRET`, `*_PASSWORD`, `*_KEY` are absent; use `SecretNames`, not a second list.
6. Check-then-open race (#51 ConfinedFile): a link swapped in after realpath is caught by re-checking the opened handle; FIFOs/devices named `team.md` are refused, not read (no hang).
7. Parent-directory links and Windows junctions (#51, #52, #53): `.squad`, `.github`, `.github/agents`, `agents/<id>` each tested as symlink and as junction; sentinel content never appears in any result, warning or log.
8. Traversal ids (#52/#53): `../../.ssh`, `..`, `a/b`, `a\b`, `C:x`, NUL, 65-char names; SEC-11 rejects them in #52, and #53 still refuses by confinement when a test bypasses #52.
9. Untrusted resolved paths (#55, SEC-08): `resolvedTeamRoot`/`teamRoot` come from repository-influenced data. Even with the setting on, refuse a root that is the filesystem root, the user's home, or an ancestor of home; still read only the fixed document list under it.
10. Orphan git read (#54): a repository's `.git/config` can set `core.fsmonitor` or similar to a command git will execute. Decision: do NOT implement the optional `squad-state` git read in M3; return `StoredOnBackend`. If a later issue adds it, it needs its own security review.
11. Git context (#59): the `gitdir:` pointer is repository-controlled; read only the four named files, capped. Strip userinfo from the remote URL before display (`https://user:token@host` must show `https://host`).
12. Health output (#50, SEC-13): messages and metadata contain local paths; they go only to Squad tab view models and the local log, and the log path goes through the existing redactor.
13. Never block start (#50): health is only called from the Squad tab; test with `FakeSquad hang` that session start time is unchanged.
14. Display text (#52/#56/#58, SEC-10): display names, document text and model-supplied member names are plain text; model-supplied names carry the "reported by the agent" label (same convention as #196).

#### 3. Build order and parallelism
Critical paths: #49 -> #50 -> (#54, #55) -> #60 -> #61 -> #62, and #51 -> #52 -> #53 -> #56 -> (#57, #58).

Start now, based on main, in parallel:
- Brett #49.
- Parker #51 (includes the shared primitives).
- Lambert #59 (deps #33, #23 merged); then #196 and #181 while the Core chain lands.
- Kane #204 (flake) first, then #60 scaffolding locally (manifest, expected files, meta-test) without opening the PR.
- Bishop: security pre-read of this design as a comment on #61, then #205.

Then: Parker #52 (stacked on #51) -> #50 (stacked on #49 if unmerged; the pure parser can be written first) -> #53 -> #54 and #55 (both after #50 and #53; can be one after the other on main). Lambert #56 after #50/#51/#52/#53 are merged or with at most one of them unmerged as its base; #57 and #58 after #56. Kane opens #60 after #54 and #55 merge. Bishop reviews #49, #51, #53, #55 as they open (mandatory security reviewer for these four) and writes the #61 report after #54/#55 merge.

#### 4. Stacking recommendation: stack, depth 1, draft until retargeted
Waiting for PO merges would idle the serial chain, so stack, with these rules:
1. A PR may be based on at most ONE unmerged PR branch. If it needs two or more unmerged PRs, keep working locally and open the PR later.
2. A stacked PR stays a DRAFT with base = the dependency branch and the line "Stacked on #N" at the top of the body. Reviewers review it (verdicts pinned to SHA as usual). It is never marked ready while its base is not main, because merging it would land it in the parent branch, not main (the repository does not delete branches on merge, so GitHub will not retarget it).
3. After the dependency merges (squash): `git fetch origin`, `git rebase --onto origin/main <old-base-tip> <branch>`, `git push --force-with-lease`, `gh pr edit <n> --base main`, then mark ready. Post `git range-diff <old-base-tip>..<old-head> origin/main..<new-head>` in a comment. If the range-diff shows no content change, existing APPROVEs stand; otherwise re-review.
4. The PO merges in dependency order; members point that out in each stacked PR body.

#### 5. #58 verdict: PROCEED (not closed)
Spike B and ADR-0004 give MemberAttribution = Partial: the dispatch (`agentId`) is reliable, the member name is model-supplied. The WB-011 comment on #58 already ruled it in scope. Scope: drive the strip from subagent.started/completed/failed keyed by agentId; match the name case-insensitively against roster Ids from #52; unmatched names shown as untrusted text with the "reported by the agent" label; hide the strip when `MemberAttribution == None`. Tests use the redacted Spike B event fixtures under `tests/fixtures/runtime/` through the fake runtime. No live Copilot run is needed (2026-12-19 PO decision).

#### 6. Action items
- Brett: #49 per 1a; FakeSquad; risks 1-5; windows-latest shim test.
- Parker: #51 (with ConfinedFile/SquadRoot/SquadWarning) -> #52 -> #50 -> #53 -> #54 -> #55 per 1b-1f; no git read in #54; risks 6-10, 12, 13; review Lambert's GitContextReader.
- Lambert: #59 now, then #196, #181; #56 -> #57 -> #58 per 1g; risks 11, 14; use FolderProjectInspector, do not wait for #163.
- Kane: #204 now; #60 scaffold; fail-first review of every Parker and Brett PR; #197.
- Bishop: pre-read comment on #61; mandatory security review of #49, #51, #53, #55; #61 report; #205.
- Ripley: architecture review of every PR against this contract; #202; ask the PO whether #163 (public project detector) joins M3.
Any change to a public name above is made in the PR that introduces it and noted in that PR body; consumers adapt, no separate decision needed.

(Note: the PO moved #163 into M3 on 2026-12-19, to be done before #56; see the PO entry below.)

### 2026-12-19: Retro 2026-12-19
**Logged:** 2026-12-19T14:12:40
**By:** Ripley
**What:** Retro 2026-12-19
**References:** #204, #207, #208, #209, #48, #194, #199, #200, #203, #192, #177, #163, #158, Kane, Bishop, Ripley, Brett
**Why:** Weekly retrospective (Retrospective with Enforcement), window 2026-12-12 to 2026-12-19. Facilitator: Ripley.

#### Shipped
- 70 PRs merged, from #109 (ADRs) to #199 (stop mid-spawn). M0 and M1 closed, including both exit reviews (#18, #34). M2's 13 feature issues (#35-#47) closed, plus follow-ups #179, #180, #182, #184, #187, #189. Spec-change PRs: #113, #120, #126, #130, #134, #141, #143, #147, #150, #185, #190, #200. #10 (Spike D) closed as not planned.
- M3 released by the PO today, 21 issues with go:yes.

#### Not shipped
- #48 M2 exit review: technical PASS-WITH-PO-ITEMS, waiting on the PO's sign-off and on the proposed spec-change (stop sequence, #194 journal rules, follow-up counting rule).
- #204 approval broker flake: not reproduced, no milestone yet (re-baseline proposal: M3).
- Open PRs #192 (notifications spec, native-only) and #177 (Spike C H6) wait on PO decisions for #43, now in M4.
- Unmilestoned: #158 (SDK escaping round-trip on every OS), #163 (public project detector; it affects #56), #164 (manual 50k-entry scroll pass).
- #203 moved to M4.

#### Root causes
1. REJECTs on almost every PR, often two or three rounds (for example #139, #143, #199). The main causes were untested fail-closed branches on security paths (#194, #199 N1, #148, #152), and spec, issue or ADR drift found by hand (#125, #126, #134, #141, #200). Lockout and reassignment worked; the cost was review rounds.
2. Flaky tests: #128, #139, #152, #184, the #199 static start lock and #204. In each case a test waited on a proxy signal or shared static state across parallel classes. Reviewers found them by looping classes by hand.
3. Sandbox friction (MSBuild named pipes, gh TLS, worktree guard) cost time but caused no defects. Members' history files already record the workarounds, so no action item.

#### Action items (GitHub issues, label retro-action, milestone M3; they need the PO's go:yes)
- #207 Kane (Brett for CI): repeat-run step for the concurrency test classes, plus two test rules (wait on the asserted state; no shared static state across parallel classes).
- #208 Bishop (wording) and Ripley (template): PR self-check for fail-closed branches and fail-first evidence on security paths.
- #209 Ripley: commit the spec, issue and ADR drift check as a script; paste its output on every spec-change PR.

(Note: the PO released #207, #208 and #209 into M3 with go:yes on 2026-12-19, and #163 moved into M3; see the PO entry below.)

### 2026-12-19: #195 homoglyph positions (Lambert proposal, Bishop and Ripley positions): all option 3; superseded by the PO decision below
**Logged:** 2026-12-19T14:12:08 (Lambert), 2026-12-19T14:14:56 (Bishop), 2026-12-19T14:15:10 (Ripley)
**By:** Lambert, Bishop, Ripley
**What:** Three inputs on #195 AC3 (homoglyph handling). All three chose option 3: homoglyphs are an accepted residual risk for v0.1.0. Superseded by "PO: accepts homoglyphs as a residual risk for v0.1.0 (#195 option 3)" (2026-12-19T14:18:39), which is the binding decision.
**References:** #195, #210, #179, #174, #197, #47, WB-047, WB-061, SEC-10, T-A4, T-R10, PO
**Why:**
- Lambert (proposal, option 3). Also implemented the space-like part on branch squad/195-sec10-space-homoglyph-escaping: ApprovalText.MakeVisible escapes every Unicode space separator (category Zs) except U+0020, category-based so future Zs additions are covered, one \u{XXXX} per code point, round trip kept. Option 1 (escape outside a script set) makes non-Latin paths and commands unreadable and breaks "show it as it is". Option 2 (UTS #39) needs the confusables table (a large data addition under spec 2.17) and a new card warning UI; it is the better long-term answer for a later milestone.
- Bishop (option 3). The realistic attack is a prompt-injected (T-R10) lookalike URL host, for example a Cyrillic letter in github.com. Lookalike command names fail in the shell, lookalike paths are different files, and package names are ASCII or normalized. Options 1 and 2 add little, because ASCII typosquats (`githud.com`, `github.com.evil.io`) beat any homoglyph defense and the human's Allow once stays the authority. PO acceptance is required (WB-047; the #179 acceptance covered M2 only), and PR #210 must not close #195 before it. No spec-change. He proposed the M4 follow-up (IdnMapping ASCII form for non-ASCII URL hosts on the card and transcript entry) and UTS #39 for paths and commands as optional M7 backlog. Lambert's Zs change gets its own security review.
- Ripley (option 3, agreeing with Lambert). Option 1 works against the literal, reversible display that SEC-10 and #174 rely on, and a locale-script rule fails for exactly the Cyrillic-locale user it targets. Option 2 needs Unicode Script and confusables data that .NET lacks, a token rule and a new card UI, which is scope creep for M3. SEC-10's text is met (homoglyphs render as text); the gap is readability (T-A4), next to the accepted "What a command does after the human allows it" risk. PO acceptance is required, with scope (v0.1.0, macOS; card, transcript, Squad documents) and a revisit trigger (distribution beyond the owner, M6, or v0.2.0 planning). Docs go on PR #210 so "Closes #195" holds. He proposed an unscheduled M7 UTS #39 issue, with the IdnMapping host form as the part that could move to M4.

### 2026-12-19: PO: accepts homoglyphs as a residual risk for v0.1.0 (#195 option 3); IdnMapping host flag goes to M4; #207-#209 released; #163 moves into M3
**Logged:** 2026-12-19T14:18:39
**By:** Chris Woodruff (PO), recorded by Squad coordinator
**What:** PO: accepts homoglyphs as a residual risk for v0.1.0 (#195 option 3); IdnMapping host flag goes to M4; #207-#209 released; #163 moves into M3
**References:** #195, #210, #163, #207, #208, #209, #56, M3, M4, SEC-10, Ripley, Bishop, Lambert, Parker
**Why:** 2026-12-19. The Product Owner's decisions, given interactively to the coordinator:

1. #195 homoglyphs, option 3: ACCEPTED as a residual risk. Ripley and Bishop both recommended it.
   - Scope: v0.1.0, macOS, the approval card, the transcript and Squad documents.
   - Revisit before distribution beyond the owner (M6) or at v0.2.0 planning, whichever comes first.
   - No spec-change: SEC-10's text is unchanged.
   - Lambert adds the threat-model section 8 row (homoglyphs and lookalike characters, tied to Goal 2, T-A4 and T-R10, with a pointer from the T-A4 mitigation) and the SEC-10 checklist wording ("accepted residual risk", with this date and the follow-up issue) to PR #210, so that "Closes #195" is true when it merges. Bishop reviews.
2. Follow-up: when a URL host contains non-ASCII characters, show its ASCII (punycode) form on the approval card and in the transcript approval entry, using System.Globalization.IdnMapping with no new dependency. It is a new M4 issue for Lambert (area:security), as Bishop proposed. UTS #39 mixed-script and confusable flagging for paths and commands stays an optional, unscheduled item and is not filed now.
3. The retro-action issues #207, #208 and #209 are released into M3 (go:yes).
4. #163 (Core: expose the project detector, user directories and Model on StartSessionRequest; Parker) moves into M3 with go:yes, to be done before #56, so the Squad tab uses Core's detector instead of an App copy.

### 2026-12-19: Kane: tests that assert session state after approvals must wait on the session's own state, not the broker's pending count
**Logged:** 2026-12-19T14:19:03
**By:** Kane
**What:** Tests that assert session state after approvals must wait on the session's own state, not the broker's pending count
**References:** #204, #211, Parker, Bishop
**Why:** By contract (IRuntimeSession), a runtime registers a request with the ApprovalBroker before it announces PermissionRequested, and the session counts a request only when the pump applies that announcement. So broker.Pending leads SessionInfo.PendingApprovals and Status. Any test that asserts session state (Status, PendingApprovals, NeedsYou) must poll SessionManager.Find until the session's own PendingApprovals reaches the expected value, then assert on that same snapshot. Waiting on broker.Pending.Count and then reading session state is a race. That race caused #204 (3 of 300 failures under CPU load; fixed in PR #211, test-only). A broker-side wait is still right for getting the request ids to decide. No product change: register-before-announce is intended.



### 2026-12-19: Inbox merge: PR review verdicts (#210 to #226) and M3 team decisions
**Merged by:** Scribe, from decisions/inbox. Verdicts are grouped per PR in time order (UTC timestamps from the inbox entries); each verdict line keeps the SHA as the reviewer recorded it.

#### PR #210 (Lambert, closes #195): SEC-10 escaper covers space separators

##### 14:29:10 Kane (correctness and tests): APPROVE at 58a77f37395bc9a7fa89bf94eaafae2d0cafbc77
**References:** #210, #195, #212, SEC-10, Lambert, Bishop

Correctness and tests review of PR #210 (Lambert, closes #195). APPROVE at 58a77f3.
- All four #195 acceptance criteria are met. Space-like characters: 16 Zs characters (all except U+0020) have SEC-10 cases in three theories (escaper, headless card, transcript entry). The round-trip test is extended and passes. Homoglyphs are an accepted residual risk, recorded in threat-model section 8 and the SEC-10 checklist, matching the PO decision of 2026-12-19 (option 3, follow-up #212). The SEC-10 checklist row is updated.
- The escaper change is minimal and category-based. MakeVisible stays the single escaping path, and no consumer changed.
- Evidence: local Release -warnaserror build is clean; SEC-10 57/57; full non-live suite 1600 passed, 2 skips that already existed, 0 failed. With the old escaper swapped in, 49 of 57 SEC-10 tests fail (exactly the new ones). CI run 50498122537 is green on ubuntu, windows and macos.
- Advisories: the whole-Zs test shares its Unicode data source with the implementation. NotificationText.Project shortening can cut an escape partway through (this predates the PR).
Comment: https://github.com/cwoodruff/squad-workbench/pull/210#issuecomment-7868806844

##### 14:29:36 Bishop (security): APPROVE at 58a77f3
**References:** #210, #195, #212, #197, SEC-10, T-A4, T-R10, Lambert, Kane

APPROVE at 58a77f37395bc9a7fa89bf94eaafae2d0cafbc77 (closes #195).

- Escaper: IsHidden now includes UnicodeCategory.SpaceSeparator, with U+0020 excluded explicitly. This covers all 16 non-U+0020 Zs characters, a superset of the issue's list. There is no bypass path: every card field (ApprovalCardViewModel, NeedsYouFeed Project/ProjectPath, AwaitingInputViewModel) and the transcript approval entry (TranscriptRecorder.ApprovalRequestText) go through MakeVisible. Every XAML binding shows only escaped properties or fixed app strings.
- Round-trip: a backslash before a Zs character is doubled. The random alphabet adds U+00A0, U+2007 and U+3000, and the test passes.
- Guard-removal probe: removing the SpaceSeparator line fails 49 SEC-10 tests (16 x 3 theories plus the whole-BMP fact). On the PR head, SEC-10 is 56/56.
- Docs: the threat-model section 8 row, the T-A4 pointer and the checklist status match the PO decision of 2026-12-19 exactly. That covers the option, the scope (v0.1.0, macOS, card, transcript, Squad documents), the M6/v0.2.0 revisit, no spec-change, follow-up #212, and UTS #39 as optional and unscheduled. The PO acceptance is posted on #195.
- No spec-change is needed, because the SEC-10 spec text is unchanged. CI is green on all 3 OSes, and SonarCloud passes.
- Advisory: assistant message text in the transcript is still not escaped. That predates this PR and is outside #195's acceptance criteria; revisit it with WB-056 or #197.

#### PR #211 (Kane, closes #204): ApprovalBrokerTests race fix, test-only

##### 14:24:52 Ripley (review): APPROVE at a419128
**References:** #211, #204, #207, Kane, Bishop

PR #211 (Kane, closes #204), a test-only fix for ApprovalBrokerTests.ConcurrentApprovalsOfOneSession, reviewed at a419128203706dceede48f551428ce43a7900037: APPROVE. Comment: https://github.com/cwoodruff/squad-workbench/pull/211#issuecomment-7868745479

Reasons:
- Register-before-announce is the documented contract in IRuntimeSession, IApprovalBroker and the FakeRuntimeSession remarks, and the fake implements it. No product bug is masked.
- The test is not weakened. The first check proves the same two facts without the race. The middle check is stronger, because it waits until both outcomes are applied. The end assertions are unchanged. No retries, sleeps, skips or product changes.
- WaitForPendingApprovalsAsync has a 15 s timeout through a linked CTS, the same pattern as the existing helpers.
- Reproduced locally: the PR head failed 0 of 200 runs under CPU load. With a 30 ms register-to-announce probe, the old test failed 20 of 20 and the new one 0 of 20. A RuntimeEventMap mutant (leave AwaitingApproval regardless of the other pending approvals) was missed 20 of 20 by the old test and caught 20 of 20 by the new one.
- Every #204 next step is met. The change follows Kane's 2026-12-19 decision on waiting on the session's own state.

CI at review time: build-test was green on all three OSes and SonarCloud passed. runtime-integrity was pending and must be green before merge.

Advisories (not blocking):
1. SessionManager.ToInfo reads Status and PendingApprovalCount outside the recorder's lock, and Apply lowers the count before it calls Move. So the middle check catches a "leaves too early" bug with high probability, not certainty.
2. Working agreement 5: Bishop's review is still required for the approvals area.

##### 14:27:28 Bishop (security): APPROVE at a419128
**References:** #211, #204, #207, Kane, Ripley

PR #211 (Kane, closes #204) is test-only: one file, tests/Workbench.Tests/Approvals/ApprovalBrokerTests.cs, +25 -2. The approval-safety assertions are kept or made stronger. The pending count and AwaitingApproval are still asserted on one snapshot. The middle check now reads the status only after both outcomes are applied. The Completed and empty-broker assertions are unchanged. The new helper WaitForPendingApprovalsAsync only waits, and a timeout or a missing session fails the test, so it can't mask a fail-open. I reproduced the result: the PR head passed 30 of 30. A mutant in RuntimeEventMap that ignores otherPendingApprovals failed 10 of 10 (Expected AwaitingApproval, Actual Running). All 7 CI checks are green at a419128, runtime-integrity on 3 OSes included. On the ToInfo lock-free read: it is not security-relevant, so I recommend no security issue. SessionInfo feeds only the display, and the broker gates approvals. SessionChanged notifications build the snapshot under the recorder's lock. Torn polled reads always err toward NeedsYou=true, never toward hiding a pending approval. A consistent snapshot would be an optional product tidy-up for test determinism. Review comment: https://github.com/cwoodruff/squad-workbench/pull/211#issuecomment-7868783157

#### PR #213 (#208 fail-closed self-check; Bishop, revised by Kane)

##### 14:24:05 Ripley (review): REJECT at 7beff77
**References:** #213, #208, #51, #194, #209, Bishop, WA5

PR #213 (#208 fail-closed self-check, Bishop), reviewed at 7beff77cc1594d6903c6c32738e18ced8a32b79a: REJECT. Comment: https://github.com/cwoodruff/squad-workbench/pull/213#issuecomment-7868734660

Required changes:
1. The reviewer scope in .squad/routing.md is "the Bishop row above, or area:security". It leaves out file access, which spec 2.18 working agreement 5, the template, CONTRIBUTING and the guidance doc all name. #51 (area:core, area:squad; it lands ConfinedFile) is named in #208's Done-when but falls outside the reviewer protocol. Define the scope once and the same way in all four files.
2. The guidance doc's example row says the #194 journal entry is "Allowed, not Cancelled". The 2026-12-18 decision and the code (TranscriptRecorder Unconfirmed) say an unreported Allowed is journaled as "unconfirmed". ApprovalPump.DrainAsync also does not exist. Correct the outcome and use real names, or make the example clearly hypothetical.
3. "Closes #208" closes the issue at merge, but Done-when includes #49, #51 and #53 filling in the self-check. Use "Refs #208", or get the PO to split that item out.

Answers to Bishop's questions: (1) the template wording is fine; (2) routing.md is the right home, because the reviewer-protocol skill copies are Squad-managed and overwritten on upgrade. Advisory: the coordinator should quote the subsection in reviewer spawn prompts. (3) squad-triage.yml is unaffected: routingRules uses only the first table with work type and route columns, and the new subsection has no table. (4) No clash with #209: its branch has no commits yet.
Advisories: requiring the reviewer to repeat fail-first is new reviewer work that #208 does not spell out (fine to keep). CI was pending at review time.

**Lockout:** Bishop is locked out of revising PR #213. The revision goes to a different member (Kane revised it).

##### 14:28:06 Ripley (re-review): APPROVE at 814cac2
**References:** #208, #213, #51, #194, #180, Kane, Bishop

PR #213 (#208 fail-closed self-check). Kane revised it after Bishop's lockout. Re-reviewed at 814cac2: APPROVE. Comment: https://github.com/cwoodruff/squad-workbench/pull/213#issuecomment-7868791672

All three required fixes from the 7beff77 REJECT are met:
1. The single scope sentence ("A security path is any change labelled `area:security`, and any change, whatever its labels, that touches tool-call approvals, process spawning, file access, credentials, environment variables or CI secrets.") appears exactly once, byte for byte, in each of .github/pull_request_template.md, CONTRIBUTING.md, .squad/routing.md and docs/security/fail-closed-self-check.md. It covers WA5 (spec 2.18), and routing.md names the #51 case explicitly (area:core plus area:squad plus file access).
2. The #194 example row says "unconfirmed, never Cancelled or Denied", which matches the 2026-12-18 #180 decision. Every name in it exists on origin/main: TranscriptRecorder.CloseApprovals and Unconfirmed; ApprovalJournalTests.AnOutcomeTheAdapterNeverReportedIsTheBrokersDenialOrCancelled with InlineData(Allowed, "unconfirmed"); ARequestWhoseAnnouncementIsOvertakenByAStopIsJournaledWithItsOutcome with InlineData("allow", "unconfirmed").
3. The PR body says Refs #208, so #208 stays open until #49, #51 and #53 fill in the check.

The revision introduced no new problems: 8 lines added and 6 removed, scoped to the three fixes.

Bishop row (routing.md line 25, no file access): out of scope for #208. The self-check scope no longer depends on that row. The row decides reviewer assignment under WA5, and its gap was already on main before this PR. Recommend a separate issue to add file access to the Bishop row (Ripley owns routing, Bishop reviews), landed before #51 goes to review, so Bishop is not left off file-access PRs.

Advisories: CI was pending at review time, so merge only when all six checks are green. The PR body Summary does not mention Kane's revision.

#### PR #214 (#163; Core by Parker, App by Lambert): model selection, recent folders, project detector

##### 14:48:32 Bishop (security): APPROVE at 018a9d53b0dd16e4a1f5f23f6af455f8bd7adf2f
**References:** #214, #163, Parker, Lambert, SEC-11, SEC-02, SEC-10, ADR-0004, #208

PR #214 (#163, Core by Parker, App by Lambert) is approved at 018a9d5.

Why it passes:
- The ModelSelection refusal in SessionManager.StartAsync runs after only pure checks (folder, prompt). It comes before the Session is built, so nothing is listed, journaled, reserved or started, and Session.Model is set after it.
- A model name gets three layers: the SEC-11 check on StartSessionRequest.Model, the same check on SessionStartRequest.Model, and the Copilot adapter's own refusal. The pattern forbids a leading '-', spaces and control characters. No process-spawning code changed.
- `.squad-workbench.json` can set only agent and model, both SEC-11 checked, and its read is unchanged WB-023 code (RegularFile, cap, links ignored). This is T-R6 and T-R7. The App shows the source before Start.
- RecentFoldersStore writes 0600 files in a 0700 directory under IUserDirectories.Data. A damaged file, or one over 64 KiB, reads as empty.
- I repeated fail-first on the Core refusal, the App's model-never-sent guard and the recent-folders size cap. Each mutation failed exactly 1 test. Unmodified, 81 of 81 pass.

Advisories:
- A1: a FIFO at recent-folders.json hangs Load() on the UI thread, and a symlink there is followed on write. Both are confirmed by probe. Both need a process running as the user (TB5, section 8 out of scope), and SettingsStore has the same pattern. Follow-up: read through RegularFile and write with temp file plus rename.
- A2: folder paths on the New session screen (the Recent ComboBox and the folder box) are shown raw. This predates the PR.
- A3: the self-check table has no rows for the App model guard or the recent-folders cap.

##### 14:49:08 Ripley (architecture): APPROVE at 018a9d5
**References:** #163, #214, #215, #218, #56, Parker, Lambert, Bishop, Kane

PR #214 (#163, Parker Core + Lambert App) architecture review at 018a9d5: APPROVE. Comment: https://github.com/cwoodruff/squad-workbench/pull/214#issuecomment-7869091515

Decisions:
- The recent-folders list stays in the App (RecentFoldersStore). The spec names no owning project, WB-032 is area:app, and Core's IUserDirectories.Data is documented as the location of the list. WorkbenchSettings stays a strict, security-relevant schema, and UI convenience state does not go in it.
- The capability-gated Model field matches spec 2.10 ("hide or disable and say why") and FR-01/2.11 ("automatic by default"). Core also refuses a model before the session exists.
- The old recent-folders.json is not migrated. That is acceptable: nothing has been released, the list holds no security or session state, and migrating would mean reading the old path the App chose for itself.
- Merge order: #215, then #218, then #214. Rebase onto #218:
  - AppHost: keep one ISessionRuntime registration plus the RuntimeCapabilities line.
  - AddWorkbenchCore: keep both the IGitContextReader and IProjectDetector registrations.
  - Add a SessionInfo.Model assertion to the requested-model test.
  - A rebase limited to that needs no new architecture review (check with range-diff).
- I verified the combination main + #215 + #218 + #214: Release -warnaserror 0/0, and 1856 passed with 0 failed and 4 skipped.

Advisories:
- RecentFoldersStore writes in place, not atomically, and create-time modes apply only when the file is created (Bishop's call).
- #56 must use IProjectDetector, because FolderProjectInspector is deleted.
- runtime-integrity CI was still pending.

##### 15:06:27 Kane (correctness and tests): REJECT at 018a9d53b0dd16e4a1f5f23f6af455f8bd7adf2f
**References:** #214, #163, #215, #218, Parker, Lambert, Bishop, Ripley

Review comment: https://github.com/cwoodruff/squad-workbench/pull/214#issuecomment-7869341565

CI is green (6 jobs and SonarCloud). Locally, the affected classes pass 81 of 81 (Release, -warnaserror 0/0). All four acceptance criteria are met. The read-only Model field under Copilot is consistent with ADR-0004 and the Core refusal. Not migrating the old recent-folders list is acceptable and not a gap.

Required changes:
1. NewSessionViewModel.DetectAsync: any exception it does not catch (anything other than a cancelled check, DirectoryNotFound, Argument, IO or UnauthorizedAccess) leaves the screen stuck in Checking. `_detection` keeps pointing at a disposed CTS, so every later Folder change throws ObjectDisposedException. I reproduced this with a temporary headless test. Fix: an unexpected exception ends in a terminal state, `_detection` is cleared on every exit path, and a named test covers it.
2. Security-path self-check: RecentFoldersStore is new file-access code, but its guards are missing from the table (size cap, owner-only create mode, damaged JSON, read IO/Unauthorized catch). The first three are tested, and I verified they fail with the guard removed. The read catch has no test.

Spot-checked fail-first claims: the SessionManager refusal mutation fails as the PR claims, the stale-result check removed fails 10 of 10, and the size cap and UnixCreateMode removals both fail.

Rebase notes (#215, #218, then #214): only AppHost and the Core extensions conflict. Keep exactly one ISessionRuntime registration (#218 adds one too) and keep all three TryAddSingleton lines.

Advisories: the stale-result test relies on a 20 ms sleep and can pass without checking anything under load. UnixCreateMode does not tighten an existing file.

#### PR #215 (Parker, closes #51): Squad config reader and ConfinedFile

##### 14:41:06 Ripley (architecture): APPROVE at b6be99f63daa3cbd3dffc334d14dd21e42bf325b
**References:** #215, #51, #52, #53, #54, #55, #57, #214, #218, Parker, Kane, Bishop, Scribe

PR #215 (Parker, closes #51) at b6be99f63daa3cbd3dffc334d14dd21e42bf325b: APPROVE. Comment: https://github.com/cwoodruff/squad-workbench/pull/215#issuecomment-7868977381

- Contract shapes and visibility match design review 1b exactly. Public: SquadRoot, SquadRootSource, SquadWarning and its kinds, SquadConfig with its enums, and ISquadConfigReader. Internal: ForLocalProject, ConfinedFile, ConfinedRead, ConfinementReason, OpenedFilePath and SquadConfigReader. The reader is registered in AddWorkbenchCore, and the App gets no InternalsVisibleTo.
- #52 to #55 can reuse these contracts unchanged. ConfinementReason maps onto #53's DocumentRefusal. StateBackend is null when the key is absent, so #54 falls back to Local. #55 uses the constructor with LinkedFollowed.
- Parker's parsing rules (decisions/inbox parker-51-*) are ACCEPTED as team decisions, and Scribe may merge them. The cost-ceiling rule is "first recognised value wins, flat before nested", so an unrecognised flat value falls through to the nested one. That refines "flat beats nested" and follows spec 2.14's "unrecognised values are ignored". A repeated key takes its last occurrence. An unknown or non-string stateBackend becomes Other, which counts as not local and is never echoed.
- Clients is null only when the key is absent, which is what #57 needs. Note that "clients": null gives an empty list, and #57 should test that case.
- Cross-PR: #215 merges cleanly with #214 and with #218. Each combination builds with -warnaserror, and the new tests pass (220 and 235 tests, 0 failures). CI is green on all three operating systems.
- Advisories: lift the private TrySegments into a shared internal helper in #52 rather than copying it. ConfinedFile checks segment shape, not SEC-11, so #53 must keep its exact-Id roster check before it passes a member id.
- Merge order: #215 first, because it is independent and unblocks M3. Then #218, once Bishop's REJECT is resolved. Then #214 rebases onto both and sets Session.Model.

##### 14:42:14 Bishop (security): REJECT at b6be99f
**References:** #215, #51, #208, #53, #61, Parker, SEC-07, SEC-11

PR #215 (Parker, closes #51), head b6be99f63daa3cbd3dffc334d14dd21e42bf325b. REJECT.

R1 (#208 retro action): SquadConfigReader.Hint keeps teamRoot/stateLocation/projectKey only when 1-4096 chars and NUL-free. Neither guard has a test or a self-check row; with both removed, 198/198 tests in ConfinedFileTests + SquadConfigReaderTests still pass. Required: tests for a 4097-char hint, a NUL hint, a 4096-char boundary hint, plus a table row.

Sound: realpath confinement (fail-first repeated: 3 tests fail), handle re-check via OpenedFilePath (fail-first repeated: only AFolderSwapped... fails), FIFO refusal, .squad link and Windows junction (ran on windows-latest), no outside content in values or warnings, SEC-11 on defaultModel/override keys/values/clients via RuntimeNames.IsValid, 64 KiB config cap, JSON MaxDepth 16. OpenedFilePath is trustworthy on macOS (fgetattrlist ATTR_CMN_FULLPATH), Linux (/proc/self/fd) and Windows (GetFinalPathNameByHandleW on file and root); failure is refused as Unverifiable. CI green on 3 OSes.

Advisories: hard links to outside files are read (confirmed on macOS; residual risk, consider an st_nlink > 1 refusal or record it in #61); OrdinalIgnoreCase on case-sensitive APFS; wildcard chars in segments; macOS reply parsing not unit-testable; #53 must map the ArgumentException on '..' to Confinement.

Comment: https://github.com/cwoodruff/squad-workbench/pull/215#issuecomment-7868993687

##### 14:58:52 Bishop (security re-review): APPROVE at fa4ad59
**References:** #215, #51, #55, #61, #208, WB-051, WB-055, SEC-07, SEC-08, SEC-11, Brett, Parker

My REJECT at b6be99f (R1: no tests for the SquadConfigReader.Hint length and NUL guards) is cleared. fa4ad59 only adds tests: one file (SquadConfigReaderTests.cs, +64/-0), and the product code is identical to b6be99f.

There are four theories (over the cap, at the cap, NUL, empty), each run for teamRoot, stateLocation and projectKey, so each Hint call site is tested on its own. The self-check table has three new rows that name the right tests.

My fail-first runs (one edit each, rebuilt and reverted, 179 tests): removing the NUL guard fails 3 tests (AHintContainingANulIsDropped). Removing the upper bound fails 3 (AHintLongerThanTheCapIsDropped). Changing the cap to `< MaxHintLength` fails 3 (AHintAtTheCapIsKept). Restored: 178 pass, 1 skipped. Every run failed fast, with no hang.

No Security trait is correct. The checklist tags a test for each requirement it proves. #51 owns SEC-07 and SEC-11, and those tests are tagged. SEC-08 belongs to WB-055 (#55), and these guards don't prove it. A SEC-08 tag would make the trait filter report coverage that doesn't exist.

CI at fa4ad59: 7 of 7 green.

Advisory for #55: the hints stay untrusted. #55 must confine teamRoot and stateLocation itself (realpath, then a project-root check, setting off by default) and tag those tests SEC-08. The hard-link residual risk is still to be recorded in #61.

Comment: https://github.com/cwoodruff/squad-workbench/pull/215#issuecomment-7869230799

##### 15:03:07 Kane (correctness and tests): REJECT at fa4ad591e3eabb73e3f0a1e040c4488bf3ee97e4
**References:** #215, #51, #213, Parker, Brett, Bishop, Ripley, SEC-07, SEC-11

REJECT under the security-path rule from #213: every new fail-closed branch needs a named test that fails, not hangs, with its guard removed. Review comment: https://github.com/cwoodruff/squad-workbench/pull/215#issuecomment-7869292222

Required:
1. SquadConfigReader.TrySegments: the Path.IsPathRooted(relative) refusal has no test. Removing it fails 0 of 212 tests. ASquadDirectoryOutsideTheAcceptedRootIsRefused exercises the `..` branch, not this one. The branch is reachable only on Windows across volumes. Fix: a Windows test with a SquadRoot whose SquadDirectory is on another drive letter. TrySegments is pure path arithmetic, so the drive need not exist. Without the guard the result is Unreadable instead of Refused.
2. SquadConfigReaderTests.ASpecialFileConfigIsRefused hangs instead of failing when the non-blocking open is lost. ReadAsync runs synchronously up to RegularFile.OpenForRead, so `.WaitAsync(5s)` is never reached. With O_NONBLOCK removed from the macOS flags, the test alone was killed at 60 s with no result. Fix: start the read with Task.Run, as ConfinedFileTests.ASpecialFileIsRefusedWithoutHanging does (that test failed cleanly in 5 s under the same mutation).

Resolved at fa4ad59: the Hint length cap and NUL guards now have tests. Each mutation fails 3 rows.

Verified:
- All 7 acceptance criteria have tests. The Windows junction tests ran on windows-latest.
- The fixture-coverage test fails in both directions: an extra fixture file, and a missing Expected arm.
- Each SEC-11 check fails 25 rows when removed: defaultModel, override key, override value, clients.
- I spot-checked 10 rows of Parker's guard table, and each matched.
- CI is green: 7 of 7 checks.
- Locally the build is clean with -warnaserror. The suite gave 1749 passed, 4 skipped in 4 of 5 runs; one failure in the first run could not be attributed to this PR.

Advisories:
- The later-wins handling of a repeated agentModelOverrides key (overrides.Remove) is untested.
- No Windows test covers the IOException-to-Unreadable path.
- IsInside has no Windows-path cases.

#### PR #216 (closes/refs #209): scripts/spec-check.sh

##### 14:32:43 Kane (correctness and tests): REJECT at bf9b11b9890a5078996556eb75f5cae851850b60
**References:** #216, #209, #213, #195, Ripley, Bishop, Brett

REJECT of PR #216 (Ripley, closes #209, scripts/spec-check.sh) at bf9b11b.

Required:
1. Shell injection in the link check. exists() calls system("test -e \"" p "\"") with the markdown link target. The regex [^) ]+ allows `"`, `;` and `$`. Reproduced: an ADR link [x](a";touch${IFS}PWNED;") creates PWNED under --offline. This breaks the "only reads" contract, and CONTRIBUTING has every reviewer run the script on incoming spec-change PR heads, with CI proposed. Fix: no markdown-derived string reaches a shell. Add a regression test with a hostile target.
2. "Closes #209" closes the issue at merge, but the Done-when item "its output appears on the next spec-change PR" is post-merge. The team rule: a closing keyword must be true at merge (Ripley on #213 item 3, #210/#195, decisions.md). Use Refs #209 or have the PO split the item.

Verified: 54/54 tests pass on bash 3.2 with BSD awk. 14 of 16 mutants were caught. The survivors were the human-owner label branch and fence skipping in the link check (advisory). The run against main gives exit 1 with the same 7 findings Ripley reported. Exit codes are 0/1/2 as documented. The only GitHub call is gh issue list. No new dependencies. Not run under gawk or mawk (no container runtime); the constructs used are supported by gawk and mawk 1.3.4-2024.
Comment posted on PR #216 headed "Kane: review".

##### 14:46:47 Bishop (security): REJECT at e5784796e87e1150643cfb1b2d7e938a2e8e9f43
**References:** #216, #209, #208, Brett, Kane

R1 (required): the live-issue awk in scripts/spec-check.sh treats any body line starting with "\036ISSUE\t" as a record header and writes to $WORK/live/<c[2]>.body with c[2] unvalidated. The repo is public and `gh issue list --state all` returns outsider issues, so an issue body can write or truncate *.body files outside the scratch directory. Reproduced with the fake gh: it created $TMPDIR/ESCAPED-BY-ISSUE-BODY.body with attacker content. The same input forges live.tsv rows, and the awk's exit status is ignored, so a crash can end in "No drift found", exit 0. This breaks the "only reads" contract. Fix needs: validate the number (^[0-9]+$) or use an unforgeable jq encoding, die on awk failure, a hostile-body regression test with fail-first, and a #208 self-check table that also covers c930726's two link guards. I did not confirm that GitHub stores U+001E (no test issue on the public repo).
Verified: the c930726 link-injection fix is sound. There is no eval, system(), |getline or pipe print, and every format string is constant. Brett's tests run against bf9b11b give 64 passed, 7 failed (6 PWNED markers). My fail-first: removing the outside-repo guard fails 5 tests, removing the control-char guard fails 1. mktemp and the trap are fine.
Advisories: unquoted $LINK_FILES (word split and awk var=value operands); unquoted label loops and case patterns (a "*" label passes every check); raw terminal escapes in output; the lexical-only outside-repo guard follows symlinks.
CI: only on pull_request (never pull_request_target), with GITHUB_TOKEN limited to contents:read and issues:read, no secrets, non-blocking, and only after R1 is fixed.

##### 14:46:48 Kane (re-review): APPROVE at e5784796e87e1150643cfb1b2d7e938a2e8e9f43
**References:** #209, PR #216, Brett, Bishop

Re-review of PR #216 (#209, scripts/spec-check.sh) after Brett's revision (c930726, e578479), which follows my REJECT at bf9b11b.

1. Injection fixed: system() is gone. Link targets are only awk data or quoted bash variables, and getline reads only regular files. My original link plus 12 others (quote, $(), backtick, %22, --version, ../ escapes, blob/main escapes, a FIFO, a directory) ran no command and created no marker.
2. Fail-first confirmed: the head suite against the bf9b11b script gives 64 passed, 7 failed, with PWNED-a/f/g/h/j/t created. The head script gives 71/0. The normpath, outside-repo and control-char mutants are caught, and so are both of my earlier surviving mutants.
3. Refs #209: closingIssuesReferences is empty.
4. No {m,n} intervals remain. gawk and mawk are not available here, so I rely on Brett's run for those.
5. Output on main (ba3ce92) is byte-identical between bf9b11b and the head script: the same 7 findings. Only the two scripts changed.

Advisories: a committed symlink gets around the outside-the-repository rule (read-only, anchor found/not-found oracle; Bishop may want to look). The ./ prefix is untestable but harmless. The earlier advisories still stand.
Comment: https://github.com/cwoodruff/squad-workbench/pull/216#issuecomment-7869058401

##### 15:04:51 Kane (re-review): APPROVE at c3ef07f
**References:** #216, #209, Lambert, Bishop, Brett

APPROVE at c3ef07f (Lambert's revision after Bishop's R1 REJECT). Suite: 104/0. Fail-first with the c3ef07f suite: the e578479 script gives 75/29 and reproduces R1 (tmp/ESCAPED-BY-ISSUE-BODY.body written, forged #99/#2 rows). The 693fc76 script gives 95/9 (only the c3ef07f tests fail). Spot mutants were all caught: digit check (exit code and message), header prefix (message only), framing ended early by a header-looking body line (hostile-issue-body), and drift() clean. The two guards caught only by their message are adequate: each has a second fail-closed check behind it (field count, or the next line is not a header), so the run still exits 2 without it. The digit check that gates the R1 file name also fails on the exit code. Harness: all 71 assertions from e578479 are unchanged among the 105 at c3ef07f. The fake gh now runs the script's real --jq filter, and gojq (gh) and jq 1.7.1 agree on clean, split and the empty-body count. Live: the old and new scripts on an origin/main (ba3ce92) copy give byte-identical output, exit 1, 7 findings. POSIX awk: no {m,n} intervals, and pipefail keeps awk's exit status through | clean. jq is a test-only dependency (gh has gojq built in). It is documented in CONTRIBUTING, in the test header, and by a preflight that exits 2. No CI runs the suite (#209 says CI wiring is optional), so no CI step is needed. The PR says Refs #209, and closingIssuesReferences is empty. Advisories: name jq next to the body's "no new dependencies" line; run the new awk once under mawk 1.3.4-20200120; the earlier symlink advisory stands. Comment: https://github.com/cwoodruff/squad-workbench/pull/216#issuecomment-7869318541

##### 15:08:33 Bishop (security re-review): APPROVE at c3ef07f
**References:** #216, #209, Lambert

R1 (from my REJECT at e578479: an issue body could forge a gh-output header and write files outside the scratch folder) is cleared at c3ef07f908dd3d29042c3cfec6e5425a5a34f241.

- Each header carries the body's line count, computed by --jq. The parser reads by that count, not by content, so a forged header inside a body is stored as body text. It writes no file, adds no row and does not stop the run, so an outsider cannot use it to make the check fail every time.
- The issue number must match ^[1-9][0-9]*$ before it is used in a path. A header without 7 fields, a non-numeric count, a duplicate number, a stray line or a truncated body each give exit 2. The parse step's status is checked.

Probes: 19 hostile body and header cases (CRLF, no final newline, U+2028, NUL, a forged header mid-body and at the end, a title containing a newline, a tab and RS, 5,000 empty lines, among others). All passed under BSD awk, mawk 1.3.4 and gawk 5.1. jq's count (LF count + 1, and 1 for an empty body) matches awk's records exactly. The real script with gh 2.108.0 (gojq) gave the same output as e578479 on the live repository, with and without diffs.

Fail-first (mine): removing the digit guard fails 2 tests, removing || die fails 3, removing the END truncation check fails 2, reverting to header-split framing fails 5 (including hostile-issue-body), and removing jq clean on the title fails 4 (it fails closed). Each run took 6 to 16 s, with no hangs. Unmodified: 104 of 104 pass. CI: 7/7 green.

Deferring is acceptable for symlink-follow (comes only from a PR, visible in the diff, read-only, and the PR's own script runs anyway) and for C1 controls (display only, needs a terminal that acts on UTF-8 C1; follow-up: add \u0080-\u009f to clean).

New advisories: NUL truncates line content under BSD awk and can hide drift (map NUL in jq). The test helper edit() uses awk -v, and gawk drops a trailing backslash, so 1 assertion fails under gawk while the script is correct (use ENVIRON). CI does not run the suite, which #209 allows.

#### PR #218 (Lambert, closes #59): Info tab and GitContextReader

##### 14:34:04 Ripley (architecture): APPROVE at a921c1d460b508b8ce0fb176e459b28845e5b27c
**References:** #218, #59, #214, #163, Lambert, Parker, Kane, Bishop, FR-20

PR #218 (#59 Info tab, Lambert). Comment: https://github.com/cwoodruff/squad-workbench/pull/218#issuecomment-7868874068

Verdict: APPROVE at a921c1d.
- The view model location matches the M3 design review 1g: ViewModels/InfoTabViewModel.cs, one instance per detail screen created by SessionDetailViewModelFactory. SessionRuntimeDescription is internal to the App.
- The Core contract matches 1g exactly. IGitContextReader and GitContext are public, GitContextReader is internal sealed and registered in AddWorkbenchCore, and the App gets no InternalsVisibleTo. It reads four files through RegularFile with a 64 KiB cap, starts no process, and strips the remote URL (risk 11). It complies with spec 2.8.
- The SessionInfo addition is acceptable: init-only Model and JournalPath, positional constructor unchanged, values fixed for each session, nothing serializes SessionInfo. JournalPath uses JournalFormat.JournalFileName.
- Registering ISessionRuntime in AppHost doesn't change ownership (CopilotSessionRuntime is not disposable).

Interaction with #214 (#163):
- "Model" means the same thing everywhere: the requested model, with null meaning the runtime default. That covers StartSessionRequest, AgentSelection, SessionStartRequest, Session, the journal header and SessionInfo.
- Gap in #214: StartAsync passes request.Model to the runtime but never sets Session.Model. So once both PRs are merged, SessionInfo.Model and the journal header stay null whenever a ModelSelection=true runtime gets a requested model. I noted this on #214: https://github.com/cwoodruff/squad-workbench/pull/214#issuecomment-7868876034
- A trial merge gives one conflict, in WorkbenchCoreServiceCollectionExtensions.cs. To resolve it, keep one using and both registrations.
- Merge order: #218 first, then #214 rebases. During that rebase #214 resolves the conflict and closes the Session.Model gap, with a test.

Advisories: the runtime display name is a constant in AppHost (move it to the runtime contract if a second runtime arrives); the Model row doesn't reflect ModelChanged (not required by FR-20); CI was still pending when I reviewed.

##### 14:35:26 Bishop (security): REJECT at a921c1d460b508b8ce0fb176e459b28845e5b27c
**References:** #218, #59, #208, #213, Lambert, Parker, risk 11, SEC-10

PR #218 (Lambert, closes #59 Info tab), reviewed at a921c1d. REJECT.

R1 (risk 11 gap): SanitizeRemoteUrl leaves remote URLs in git's remote-helper form `<transport>::<address>` unchanged, so their tokens are shown. A probe confirmed it: `gcrypt::https://user:TOKEN@host/r.git` and `persistent-https::https://TOKEN@host/r` are returned with the token intact. The cause: IsScheme rejects a prefix containing `::`, and the scp-like branch looks for `@` only before the first `/`. The fix must sanitize the address after `::`, with named tests recorded as failing with the fix removed.
R2 (#208, released to M3): the security-path self-check table is missing. Fill it in for every new fail-closed branch. Either add tests for the branches without one (control characters in `gitdir:`, the Read catch that returns Unreadable, the LoadGitAsync catch) or justify each.

Sound: no process or git runs; only four fixed files are read, through RegularFile with a 64 KiB cap; include/includeIf are not followed; a .git link is not followed. A gitdir/commondir pointing outside the checkout gives nothing beyond a strictly parsed branch and a sanitized URL. The journal launcher path is app-controlled and opened through LaunchDirectoryInfoAsync only. Every value goes through the SEC-10 escaper.

Fail-first, repeated by Bishop: following a .git link fails ADotGitThatIsALinkIsReportedNotFollowed. File.OpenHandle in place of RegularFile fails the HEAD-link test and the FIFO test, which fails at 30 s and does not hang. At the head, 61/61 tests pass locally (GitContextReader, InfoTab, SessionManager). CI pending.

Advisories: A1, a malformed `https://user:pa/SECRET@host` is shown unchanged. A2, Windows (M5): a UNC gitdir/commondir path can expose NTLM credentials. A3, no ownership check like safe.directory for a .git above the home directory.

Comment: https://github.com/cwoodruff/squad-workbench/pull/218#issuecomment-7868896202

##### 14:47:00 Kane (correctness and tests): REJECT at a921c1d460b508b8ce0fb176e459b28845e5b27c
**References:** #218, #59, #214, #163, #213, Lambert, Bishop, Ripley, Parker

Correctness and tests review of PR #218 (#59 Info tab). CI run 50499189546 is green on all 6 jobs. Local non-live Debug run: 1601 passed, 2 skipped. Both acceptance criteria are met. The clone, worktree (absolute and relative gitdir, commondir), non-repo and invalid-HEAD cases are tested, and so is URL stripping. The headless tests check what they claim. There is no .Result or .Wait on the UI path. Lambert's two probes are confirmed: removing commondir fails 2 tests, keeping userinfo fails 6.

REJECT under the security-path rule from PR #213. These fail-closed guards have no test, and removing any of them fails nothing:
1. The MaxNameLength and MaxUrlLength caps (the Cut calls for branch, remote name and URL).
2. The InfoTabViewModel.LoadGitAsync catch. Without it the tab stays on "Reading" forever.
3. The GitContextReader.Read catch that turns an error into an Unreadable result. Either test it or remove it as unreachable.
4. The branch for a .git file that cannot be read (FIFO or oversized).
5. The control-character check on the gitdir: line.

Advisories:
- The reader has no test for a folder above home or for home itself.
- A malformed password containing / ? # before the @ is shown. This matches git's own parsing.
- A .git folder without permission is reported as "not a repository".
- Session.Model is never assigned anywhere.

#214 and #218 conflict only textually, in WorkbenchCoreServiceCollectionExtensions.cs. Merge #214 first. #218 then rebases and keeps both registrations.
Comment: https://github.com/cwoodruff/squad-workbench/pull/218#issuecomment-7869061076

##### 15:08:30 Bishop (security re-review): APPROVE at c07294d
**References:** #218, #59, Parker, Kane, Ripley

R1 (the <transport>::<address> token leak) is cleared. Helper prefixes, nested ones included, are removed in a loop and the address that remains is sanitized. I tried 42 more remote forms (ssh, scp with a password, percent-encoded @, IPv6 with user information, file://, control and invisible characters). None of the ones git reads as user information shows the credential. insteadOf is not followed: only remote.<name>.url and branch.<name>.remote are read. A few forms are still shown as written: u:PW/x@host:path, x_y://..., https://u:123/PW@host and UNC paths. Git does not read user information in any of them, so they do not breach M3 risk 11.

R2 is cleared. The self-check table is in the PR body and every guard has a named test. My fail-first run: helper prefix 9 failing tests, IsHostAndPort 4, URL control character 1, helper white space 1, scp IsHost 1, gitdir control character 1, 2048 cap 2. Every run failed quickly and none hung.

Scope: 4 files changed, GitContextReader.cs plus tests. CI is green on all three operating systems (build-test and runtime-integrity), and SonarCloud passed.

SEC-13 ruling: it is the wrong tag. SEC-13 covers diagnostics that leave the machine, not credentials shown on screen. It does not block this PR. Follow-up for Ripley: add a checklist row for M3 risk 11 (credentials stripped from text derived from the repository) and retag the URL tests to it.

Advisory A1: show (hidden) when the scp or local fallthrough still has '@' after ':', or when a host:port authority has '@' in its path.

#### PR #219 (Kane, closes #197): SEC-10 journal escaping test and trait tagging

##### 14:34:44 Bishop (security): APPROVE at cb2c083
**References:** #219, #197, #210, #179, #198, Kane, Ripley, SEC-10

APPROVE at cb2c083 (#197, Kane). Test and doc only.

- The journal test covers every model-supplied field in TranscriptRecorder.ApprovalRequestText: Title, CommandDisplay, Paths and Urls. Kind is an enum and the id is minted by the adapter. Across the test, all five classes appear (control, bidi, invisible, tag, backslash). Each field has a hidden character plus a backslash, which meets #197's acceptance wording. An exact-equality assert against hand-written text, a four-line split and a per-field Decode round trip together prove no raw hidden character gets through and no lines are forged.
- Fail-first, repeated by me at cb2c083: with Paths raw, Title raw or URLs raw, the new test fails each time (31/32 pass). The new test is the only SEC-10 guard on journal escaping. Head: 32/32.
- The --filter-trait Security=SEC-10 filter selects all cases of both newly tagged theories and the new test.
- The checklist row drops "per-class, not yet tagged", as Ripley's #197 triage decision and the #198 verdict required.

Advisories:
(1) Not every field gets every class. This is fine while all fields share one escaper.
(2) Production, predating this PR: Paths and URLs are joined with ", " and commas are not escaped. A path containing ", " is indistinguishable from two paths in the FR-23 journal. Suggest a follow-up issue.
(3) Row wording: the "(headless approval card)" label fits only the NeedsYou theory, and the Level and Status columns could mention the unit-level journal test. Fix during the rebase onto #210.

Process: the approval is for cb2c083. After #210 merges and Kane rebases, I re-check only the resolved checklist line. CI was still pending when I reviewed.

##### 14:43:07 Ripley (review): APPROVE at cb2c083
**References:** #219, #197, #210, #195, #179, #198, Kane, Bishop, SEC-10, FR-23

APPROVE at cb2c083 (Kane, closes #197). Comment: https://github.com/cwoodruff/squad-workbench/pull/219#issuecomment-7869006101

- AC1 met. Both per-class theories are tagged SEC-10. The issue's literal `dotnet test --filter "Security=SEC-10"` works on this repo's xunit.v3 4.0.4/MTP. It selects the same 32 tests as `--filter-trait`. A nonexistent value selects 0 and exits 8.
- AC2 met. TheJournaledEntryEscapesTheTitlePathsAndUrlsAndReadsBackToTheExactText goes through TranscriptRecorder.Apply and the journal read. It asserts a hand-written exact entry, the absence of raw hidden characters, exactly 4 lines, and a per-field decode round trip. Its input has control, invisible and literal backslash characters in the title, command, paths and URLs.
- AC3 met. The SEC-10 row drops "per-class, not yet tagged", as the #179 triage decision and Bishop's #198 verdict require.
- I reproduced the guard removal on paths. The new test fails with the exact diff in Kane's table, and the other 31 pass. After the revert, all 32 pass.
- No product code changed.
- CI is green on all three operating systems.

Merge order: #210 first, then Kane rebases. A rebase that changes only the SEC-10 row (#210's wording kept, the clause dropped) needs no re-review. Any change outside that row does.

Advisories:
- The FR-23 journal joins paths and URLs with ", ", and commas are not escaped. A path that contains ", " therefore cannot be split back from the journal. This is a product limit. Raise it at WB-061 if it matters.
- The CI DoD box was ticked while CI was still pending.

#### PR #222 (Lambert, closes #196): reported-name label for model-supplied member names

##### 14:44:55 Bishop (security): APPROVE at d8893b5
**References:** #222, #196, #179, #210, #197, #208, Lambert, SEC-10, ADR-0004

PR #222 (Lambert, closes #196): APPROVE at d8893b5c9b9561a2156657ca89edbb1ab44b3ad7.

What was checked:
- Every model-supplied member name shown in the transcript goes through ApprovalText.ReportedName, which adds the label and escapes the name with MakeVisible. That covers the dispatch lines, the attribution block, and the automation names of rows and blocks. The approval card uses the same helper.
- Dispatch entries carry no MemberName. Notifications, the tray, the CLI and tooltips never show a member name.
- A hostile name (line feed, U+2028, bidi controls, a fake approval string, a very long name) cannot add a line or hide the label. The label always comes first and nothing trims it.
- No journal code is touched.
- Guard table confirmed. Fail-first re-run on 4 mutations, including my own: Attribution showing the raw name fails the attributed-entry test.

Advisories, none blocking:
1. On the card the name is inline, followed by "Runtime kind:". A name with plain spaces can put a fake field before the real one. This predates the PR (#179).
2. No length cap on names in the attribution block or on the card.
3. The SEC-10 checklist row update is deferred until #210 merges.
4. Dispatch descriptions and errors are still raw multi-line agent text (WB-056/#197 policy).
5. The "agent id" fallback shows agentName ("general-purpose").

##### 14:50:30 Kane (correctness and tests): APPROVE at d8893b5
No rationale was recorded in the inbox entry (its Why field was empty).

#### PR #223 (Brett, closes #49): bounded process runner and squad CLI locator

##### 14:49:37 Ripley (architecture): APPROVE at cb0cebd381341ebe621636d2705527cafa59124c
**References:** #223, #49, #50, #78, #214, #215, #218, Brett, Kane, Bishop, SEC-04, SEC-05, SEC-12

Architecture review of PR #223 (Brett, closes #49), checked against design review 1a, spec WB-049, 2.8 and 2.17. Verdict: APPROVE at cb0cebd.

Contract: the surface matches 1a. #50 can consume ISquadCliRunner.RunAsync(IReadOnlyList<string>, string, CancellationToken) with 10 s and 1 MiB as it is. #50 must handle one behaviour: cancellation kills the process tree and then throws OperationCanceledException; there is no Cancelled outcome.

Visibility: everything in Workbench.Core/Processes is internal or internal sealed and registered with TryAddSingleton in AddWorkbenchCore. No InternalsVisibleTo was added.

Deviations, all accepted:
(1) The status enum is named SquadCliStatus. It is internal and its members are unchanged.
(2) The locator rejects a #! script with a relative interpreter. This is stricter than 1a, and npm's #!/usr/bin/env node is still accepted.
(3) The runner refuses .cmd and .bat on every OS, and anything but .exe on Windows. This is defence in depth for SEC-05. Consequence: #78 (M5) has to relax the runner as well as the locator.
The locator also treats every non-.exe PATHEXT extension as a shim, which is the same kind of stricter reading.

Structure: tests/Workbench.FakeSquad is the only new project and is the fake that 1a named. It references no project and no package, its lock file is empty, and it imports the runtime guard. ProjectDependencyTests gives it the same allow-lists as FakeAgent. Directory.Packages.props is untouched, so no package outside 2.17 is added.

Conflicts in WorkbenchCoreServiceCollectionExtensions.cs, from trial merges at the current heads: #223 merges cleanly with #215 (fa4ad59). It has a trivial add/add conflict with #214 (018a9d5) and with #218 (a921c1d); resolve by keeping both registration blocks. #214 and #218 also conflict with each other, in that file and in AppHost.cs.

Merge order: #214 -> #215 -> #223 -> #218. #215 and #223 can swap, since they do not conflict; prefer #223 first if it clears review first, because it heads the #49 -> #50 critical path. #218 goes last: it is rejected by Bishop and Kane at its head.

Advisory: CI on all three OS was pending at review time, and 2.19 still requires it green.

##### 14:52:03 Bishop (security): REJECT at cb0cebd381341ebe621636d2705527cafa59124c
**References:** #223, #49, #50, #61, Brett, Ripley, Kane, SEC-04, SEC-05, SEC-12, ADR-0004

R1: ChildEnvironment.Reduce keeps NODE_OPTIONS. npm's squad is `#!/usr/bin/env node` and the child's working directory is the project, so a relative `--require ./evil.js` in the user's environment runs code planted in the project. I reproduced it: absolute script, absolute-only PATH, project as working directory, and the marker was written. This is the same attack as design review risk 1 (user environment holds a relative reference, project supplies the code), and ADR-0004 already lists NODE_OPTIONS as a code-injection variable (LaunchGuard.RefusedEnvironmentNames). Fix: drop NODE_OPTIONS (names compared case-insensitively on Windows), add a planted-evil.js runner test with a control run, and add a 13th self-check row with a fail-first record.
R2: Windows CI is red. ChildEnvironmentTests.ANameOnlyDifferingInCaseFromPathIsNotPathOnMacOSAndLinux uses "/usr/bin" with windows:false, and that path is not fully qualified on Windows, so the entry is dropped and the test gets "/usr/bin:/bin". The fixture is at fault, not production code. The definition of done needs green CI on all three systems.
Sound: the locator searches only absolute PATH entries, with RealPath as a second layer, and never the working directory. A relative #! interpreter gives Unavailable. On Windows only a squad.exe with an MZ header is accepted; any shim or PATHEXT extension gives Unavailable. The runner refuses .cmd/.bat everywhere and anything but .exe on Windows. No shell, ArgumentList only. One combined 1 MiB cap. Tree kill with bounded grace periods. LaunchGuard is untouched, and the SEC-04 exception does not extend to this runner.
Fail-first, repeated by me: the secret-name drop alone fails 12 tests, the prefix drop alone fails 5, the locator shim refusal fails 2. Head passes 70/70.
Advisories: the deny-list lets credential URLs (DATABASE_URL, *_PROXY with userinfo, *_DSN) and relative loader variables (NODE_PATH, NODE_EXTRA_CA_CERTS, LD_PRELOAD) through; consider an allow-list or refusing relative values before M5. Kill-tree residual: a daemonized descendant escapes; consider process groups and a Job Object in M5. `#!/usr/bin/env ./node` passes the absolute-interpreter check. Windows DLL search includes the working directory once a native exe exists. #50 must pass constant arguments only.

##### 14:57:11 Kane (correctness and tests): REJECT at cb0cebd381341ebe621636d2705527cafa59124c
**References:** #49, #223, Brett, Bishop, Ripley, SEC-04, SEC-05, SEC-12

Correctness and tests review of PR #223 (#49, Brett). REJECT for three required changes:
1. CI red on windows-latest: ChildEnvironmentTests.ANameOnlyDifferingInCaseFromPathIsNotPathOnMacOSAndLinux fails (expected /usr/bin, got /usr/bin:/bin). Reduce(env, windows:false) uses the host's Path.IsPathFullyQualified, so on Windows /usr/bin is not absolute.
2. The bounded stop-reading after a kill (KillGrace WhenAny, design review risk 3, claimed in the PR body) has no test. Mutation: await the readers directly, and all 21 BoundedProcessRunnerTests still pass. Needs a FakeSquad mode whose child escapes the tree, plus a test bounded by WaitAsync. The Sec04 hang test should also wrap RunAsync in WaitAsync so it fails rather than hangs.
3. The runner's Windows non-.exe refusal (decision item 4) has no test. The .cmd and .bat cases hit the first clause, and nothing fails with the clause removed. It is also missing from the 12-guard table.
Verified: AC 1, 2, 4 and 5 met on macOS and Ubuntu. The SEC-05 control branch ran and passed on windows-latest (trx). Processes tests passed 50/50 idle and 30/30 under CPU load. Locator double layer confirmed: removing the skip alone survives; removing the skip and RealPath fails Sec04. With the tree kill set to false, both tree tests fail. Checklist names match the CA1707 names. Comment: https://github.com/cwoodruff/squad-workbench/pull/223#issuecomment-7869206483

#### PR #224 (spec-change, refs #181): approval card payload (spec 2.9, 2.11, 5.2)

##### (undated) Lambert: #181 needs a spec-change before implementation (spec 2.11 card field list and 2.9 Approval fields)
**References:** #181, #222, #210, #217, #220, #212, SEC-01, SEC-02, SEC-10, T-A4, spec 2.9, 2.11, 5.2, Ripley, Bishop

**What:** Work on #181 is stopped before any code, per the coordinator's rule ("if the card field list in spec 2.11 changes, stop and flag a spec-change for Ripley"). Meeting #181 adds a field to the card, so the list changes.

**Why it is a field-list change:**
- 2.11 Needs you lists the card fields: tool kind, title, literal command, paths, URLs, session and project. #181 adds a new one: "content to be written" for Write, and "arguments" for MCP.
- 2.9 Approval lists the record's fields. ApprovalRequest needs a payload field and a flag for whether the payload was supplied, cut or unavailable.
- Folding the payload into "literal command or target" to avoid the change would be wrong. The 2.11 UX rule says the command is never truncated, and the task requires large payloads to be bounded.
- The "Agent says:" label on the title does not change the list. It only changes how the title is presented.

**Decisions Ripley (spec) and Bishop (SEC-01/SEC-02) need to make:**
1. **Truncation vs. "whole action seen".** CopilotPermissionHandler's rule says a field that decides what runs is never cut: an over-long field is refused unseen. Write content and MCP arguments decide what happens, and a cut preview is exactly T-A4 ("the dangerous part is off screen"). Options:
   - (a) Bounded preview with a visible cut marker and a "Show all" control that shows the full escaped payload. "Allow once" is disabled until the full payload has been shown.
   - (b) Like (a), but "Allow once" stays enabled. The marker says how much is not shown.
   - (c) Refuse unseen above a hard ceiling. The 2000-character rule would refuse most real file writes, so a separate payload ceiling is needed (for example 256 KB, as with SEC-09). Option (a) applies below the ceiling.
   - Lambert recommends (a) plus a ceiling from (c).
2. **Which Write field to show.** SDK 1.0.29 PermissionRequestWrite has Diff (a unified diff), NewFileContents (new files) and FileEdits (before/after previews; omitted when unavailable). Proposal: show Diff when it is present, otherwise NewFileContents, otherwise FileEdits. When all three are absent, the card says "The runtime did not send the content; you cannot see what will be written." Should that case be allowed at all, or deny-only?
3. **Sandbox bypass.** RequestSandboxBypass, RequestSandboxBypassReason and SandboxPathGrant are security-relevant: the write would run unsandboxed. Proposal: when the flag is true, show it as a literal line, with the reason as agent text.
4. **MCP.** Show Args as JSON text, through MakeVisible. ServerDisplayName comes from a trusted catalog: show it next to ServerName, never instead of it. Never show ReadOnly or PermissionRecommendation as reassurance, the same rule as commands[].readOnly in 5.2.
5. **Truncation mechanics (#217).** Cut the raw text on a code-point boundary before escaping, never after. The marker is fixed app text outside the escaped region, and it says how many characters were cut, so the display still reads back unambiguously.
6. **5.2 table.** Add rows for the write and mcp fields used. Neither kind has a live capture (WB-036), so fixtures are constructed SDK types sent through SessionEvent.FromJson.

**Stacking:** once the spec-change lands, the branch is squad/181-approval-card-payload, based on #222 (squad/196-member-name-label), as a draft PR. The branch exists locally at d8893b5 and has not been pushed.

##### 14:48:14 Ripley: #181 card payload spec-change proposed in PR #224 (head 3e624c6)
**References:** #181, #224, #217, #212, #216, Lambert, Bishop, SEC-10, T-A4

PR #224 (branch spec/181-approval-card-payload, head 3e624c6, label spec-change) edits spec 2.9, 2.11 and 5.2 only. It needs Bishop's security review and the Product Owner's approval before merge. Lambert's #181 implementation stays blocked until then.
1. Whole action before allow: a payload of at most 2,000 characters is shown whole. A longer one gets a 2,000-character preview, an app-text cut marker and "Show all", and "Allow once" stays disabled until the whole payload is on the card. Over 262,144 characters (the SEC-09 figure) it is refused unseen. The 2,000-character refusal for commands, targets, paths and URLs is unchanged. Transcript and journal entries record the payload's source, whether it was sent and its length, not its text (Bishop to confirm).
2. Write: the Diff, otherwise NewFileContents, otherwise FileEdits, with the source named. If none is sent, the card is deny-only. An empty payload that was sent can be allowed.
3. Sandbox bypass: the app-text warning "Asks to write outside the sandbox", with the reason as agent text. SandboxPathGrant is never applied.
4. MCP: Args as escaped JSON under the same rules, and deny-only when absent. ServerDisplayName is shown beside ServerName, never instead of it. ReadOnly and PermissionRecommendation are never shown and never used to decide.
5. Shortening untrusted text anywhere (card, transcript, notification): cut the raw text on a code-point boundary before SEC-10 escaping. The marker is app text that gives the count. This also covers #217.
Also: the card title is labelled "Agent says:" and shown below the literal command.

##### 14:52:23 Bishop (spec-change security): REJECT at 3e624c6
**References:** #224, #181, #217, #212, #195, Ripley, Lambert, T-A4, SEC-10, SEC-01

Verdict: REJECT at 3e624c6, with one required change. Comment: https://github.com/cwoodruff/squad-workbench/pull/224#issuecomment-7869138531

R1. The Write source rule can still allow an unseen write. In the bundled runtime 1.0.107 schema, `diff` is a required string on PermissionRequestWrite (required: kind, intention, fileName, diff, canOfferSessionApproval). So the diff is always "sent". NewFileContents and FileEdits are never used, and the deny-only branch never fires for write. An empty diff counts as "sent and empty" and can be allowed. That covers a new file whose content is only in newFileContents, and a binary or pre-read sandbox write, where the SDK leaves out fileEdits because no complete preview exists. Diff completeness is not documented. FileEdits is documented as complete, and each edit carries before.path and after.path (moves, several files), which can name paths other than fileName.
Required: Allow once for write only when the card shows non-empty, complete content for every path the request writes. As a minimum: an empty diff counts as not sent (deny-only if there is also no newFileContents and no fileEdits); every fileEdits path is shown, with both sides of a move; and 5.2 notes that diff is required and its completeness is undocumented. The diff-first order itself is fine.

Rulings:
(1) Preview and gate: accepted. Advisories: enforce the gate in the view model command, keyed by approval id, on both card surfaces; define "characters" on raw text; measure rendering at the ceiling in the worst case after escaping (T-A8).
(2) Write order and deny-only: rejected per R1. The principle is right.
(3) Sandbox bypass warning, and never applying sandboxPathGrant: accepted (SEC-01).
(4) MCP: accepted. Advisory: render args losslessly (no dictionary, no double), and name the encoder. URLs inside args fall under the accepted homoglyph residual risk (#195) and not under #212.
(5) Cut on a code-point boundary before escaping, marker as app text: accepted; it covers #217.
(6) No payload text in the transcript or journal: confirmed. Optional: a SHA-256 of the payload.

Threat model: a follow-up for the implementing #181 PR, not this one. It needs a T-A4 pointer to the 2.11 payload rules, a section 8 residual row ("shown whole is not proof it was read"), and a SEC-10 checklist line.

##### 14:58:49 Bishop (spec-change security re-review): APPROVE at 504c5b4
**References:** #224, #181, Brett, Ripley

Spec-change PR #224 (refs #181, Brett as Ripley's successor). All three REJECT items from 3e624c6 are met. (1) An empty diff counts as not sent. Deny-only applies when the diff is empty or missing and neither newFileContents nor fileEdits is sent. (2) Every fileEdits before and after path is shown whichever source is the payload, with moves, creations and deletions labelled, under the per-field 2,000-character refuse-unseen rule. (3) 5.2 splits the rows, quotes the 1.0.107 required list for diff and says it is not documented as complete. The folded advisories are correct: the gate is in the allow command keyed by approval id on both surfaces, lengths are in UTF-16 units before escaping, T-A8 render at the ceiling, and MCP args are raw or lossless JSON. Only 2.11 and 5.2 changed. Bypass checks: an empty-after edit cannot hide content, because every edit's content is shown when fileEdits is the source. Disagreement between sources needs a runtime bug, not model input. Ruling: no unkeyed payload SHA-256 in the journal, because it is an offline guessing oracle for low-entropy secrets. Any future digest is a keyed MAC with its key not stored with the journal, added via a spec change. Advisories: deny-only on a source mismatch; treat a FileEdit with neither side as malformed and deny-only; bound the count of fileEdits paths; cross-reference the path refusal in 2.11; record managedApprovalRequired once WB-036 captures it. Implementing-PR follow-ups: T-A4 pointer, section 8 "shown is not read" row, SEC-10 checklist line, T-A8 render test, gate tests. The PO approves before merge. Comment: https://github.com/cwoodruff/squad-workbench/pull/224#issuecomment-7869229613

**Lockout note:** the revision after Bishop's REJECT at 3e624c6 was made by Brett as Ripley's successor (Ripley, the author, was locked out of revising).

#### PR #226 (Kane, refs #207): concurrency repeat-run workflow

##### 15:06:00 Bishop (CI security): APPROVE at 9d344adb0b787feb237c0d0dc0781968664b6e5a
**References:** #226, #207, Kane, Ripley, Brett

CI-security review of PR #226 (Kane, refs #207): concurrency-repeat.yml + scripts/repeat-concurrency-tests.sh. APPROVE.

- Trigger is pull_request only (no pull_request_target). A PR can rewrite the workflow and script, but they run only with a read-only token and no secrets.
- Token: contents:read at workflow level, plus pull-requests:read in select only. The live job header confirms Contents/Metadata/PullRequests read. repeat-run has no GH_TOKEN in its env and checks out with persist-credentials:false.
- The four action SHAs match ci.yml exactly. No secrets are used.
- No ${{ }} expression with PR-controlled data appears in run:. Event values go through env:, and labels reach jq as data only.
- The cache key is the same as ci.yml's, and the archive is still sha256-checked by CopilotRuntime.targets.
- The failure-only artifact holds test logs and TRX files with no tokens in the environment.
- Time limits: select 5 min, job 30 min, a 900 s loop budget, and 5 min per run.
- The script quotes every expansion and validates its numbers. It has no eval.
- Gating fail-first: 13 cases against a fake gh all pass. Removing the gh-failure guard, the label rule or the non-PR rule each fails the matching cases. The label-injection payloads created no files. Live run 50502264585 decided "run" correctly.
- Advisories: the path pattern leaves out other shared test helper folders; stop-commands around cat of test logs; a skipped job counts as passing if repeat-run is ever made a required check (main has no branch protection today).
Comment: https://github.com/cwoodruff/squad-workbench/pull/226#issuecomment-7869335235

##### 15:10:30 Ripley (review): APPROVE at 9d344ad
**References:** #226, #207, #204, #211, Kane, Bishop, Brett, PO

PR #226 (Kane, refs #207): concurrency repeat-run workflow and two test discipline rules. APPROVE at 9d344adb0b787feb237c0d0dc0781968664b6e5a. Comment: https://github.com/cwoodruff/squad-workbench/pull/226#issuecomment-7869401517

Acceptance criteria:
- Met: the repeat-run step exists, the two rules are in CONTRIBUTING "Test discipline", and the PR template's test item links to them.
- Post-merge only: "green on main" and "runs on #204's fix PR". So Refs, not Closes, is correct; Kane closes #207 by hand with a link to the run.

Rulings:
- Separate workflow rather than a ci.yml job: accepted.
- Trigger (push to main, manual runs, area labels or covered paths, fail-open): accepted. The regex was checked against #211's files.
- RealProcessStopTests left out: accepted. It costs about 106 s per run and still runs once in ci.yml.
- Time limits (5 min per run, 900 s budget, 30 min job): accepted.
- Rule wording and template placement: accepted.

Finding: the repeat-run on #226 ran main's tests without #211 and passed 60 of 60 runs across the three systems (Windows 287 s, Ubuntu 233 s, macOS 339 s). So #204 does not reproduce on GitHub runners at 20 runs. The repeat-run on #211 therefore meets the acceptance criterion but does not show the fix works. The discriminating evidence is still Kane's local loop: 3 of 20 runs failed without #211, 0 of 20 with it.

Advisories:
- Correct the PR body's "expect red" forecast.
- Consider raising REPEAT_ITERATIONS, since only about 6 of the 15 budget minutes are used.
- CONTRIBUTING's "after 15 minutes" wording is a nit.

Merge order recommendation for the PO:
1. Merge #226.
2. Update #211 from main.
3. Confirm #211's repeat-run is green.
4. Merge #211.

This is needed because if #211 merges first, the criterion "runs on #204's fix PR" can never be met without a PO waiver. The delay is about 10 minutes of CI plus one update. #211's diff is unchanged.

#### Parker: #51 config reader parsing rules and ConfinedFile handle re-check mechanism (accepted by Ripley on #215)
**Logged:** 2026-12-19T14:27:16
**References:** #51, #52, #53, #54, #55, #57, #215, SEC-07, SEC-11, Bishop, Ripley

Choices made while implementing #51 (PR #215). None changes a public name from the M3 design review.

1. Cost ceiling: `costPolicy.maxCategory` is read first, then `models.costPolicy.maxCategory`. The first recognized value wins.
2. Syntax is strict JSON (no comments, no trailing commas), as Squad's own JSON.parse reads it. A repeated key is taken at its last occurrence, which is what JSON.parse does. Content is read tolerantly: a wrong type or an unknown value is ignored.
3. `clients`: null only when the key is absent (#57 shows no warning). If the key is present but is not an array, the result is an empty list. Slugs are SEC-11-validated, de-duplicated without regard to case, and invalid ones are dropped with one InvalidName warning.
4. `stateBackend`: a non-string value or an unknown string becomes `Other`. `Other` counts as non-local (FR-17) and is never echoed.
5. The config cap is 64 KiB. A truncated config is Unreadable, even if the cut prefix is valid JSON.
6. `teamRoot`, `stateLocation` and `projectKey` are kept as untrusted hints: at most 4096 characters, dropped if they contain a NUL, and never used as a path outside #55.
7. Warnings may name a SEC-11-valid agent name. They never name a rejected value or a path.
8. ConfinedFile's post-open check takes the handle's real path from fgetattrlist(ATTR_CMN_FULLPATH) on macOS, /proc/self/fd on Linux, and GetFinalPathNameByHandleW on Windows. On Windows the root is also asked through a directory handle, so 8.3 names and junctions compare alike. fcntl(F_GETPATH) was rejected because fcntl is variadic, and a fixed P/Invoke signature passes the argument wrongly on Apple arm64. If the path cannot be confirmed, the file is refused (Unverifiable).
9. ConfinedFile lets IOException and UnauthorizedAccessException escape. Each reader (#51 to #55) maps them to its own Unreadable outcome. ConfinedRead stays Found | Absent | Refused, as the design review defines it.
10. There is no explicit directory check in ConfinedFile. RegularFile already refuses directories on every OS, and a redundant guard cannot be tested by removing it.

#### Parker: WB-052 roster reader choices (PR for #52, stacked on #215)
**Logged:** 2026-12-19T14:52:25
**References:** #52, #215, #53, Ripley, Bishop, Kane, WB-052, SEC-07, SEC-11

Choices made in #52 (SquadRosterReader), within design review 1c:
1. Complete block = schema=1, no status attribute, and the specialist and routing-hint tables have exactly the row counts the comment states (specialists=N, hints=N). Any other shape (no END, two BEGINs, unclosed comment, schema other than 1, status other than pending, a repeated attribute, a row whose cell count differs from the header, an empty Agent cell, no Agent/Role column, no delimiter row, a missing section) is malformed. A malformed block is treated as absent and gives an Unreadable warning. A pending or missing block gives no warning.
2. A complete block with specialists=0 (the linked project's own file) is the roster, and it is empty. It does not fall back to team.md (FR-13, spec 2.14 linked teams).
3. team.md: rows are read from the sections Squad 2.0 writes members into: Members (or Team Roster), Built-in Support Agents and Coding Agent. Columns are found by header name (Name, Role, Charter). The Coordinator row is not a member.
4. Ids: in team.md the id is the <id> in the charter cell `.squad/agents/<id>/charter.md`. A dash or empty charter cell takes the id from the name. Any other charter text gives no id. In the block the id always comes from the name, as Squad 2.0's memberId does: the built-in map (scribe, ralph, rai, fact-checker), otherwise lower case. Only ASCII is lowered, so no non-ASCII folding happens (for example the Kelvin sign is not turned into k). An id that fails SEC-11 is null, with an InvalidName warning that names the member's position and never the value. "@copilot" therefore has a null id and a warning.
5. Caps: 512 KiB for squad.agent.md (the real file is 82 KB) and 256 KiB for team.md. A truncated file counts as unreadable, so a cut-off table can't silently drop members.
6. Per Ripley's advisory on #215: TrySegments moved into the shared internal SquadPaths (TryUnderSquadDirectory, TryUnderProjectDirectory, TryUnder). SquadConfigReader now calls it, and #53 should reuse it. Member-derived segments must be SEC-11-valid before they reach ConfinedFile.

#### Brett: WB-049 process-spawning rules for every Squad child process (PR #223)
**Logged:** 2026-12-19T14:46:22
**References:** #49, #50, #60, #61, #78, #223, Ripley, Parker, Kane, Bishop, SEC-04, SEC-05, SEC-12

Decisions made while building #49 to Ripley's M3 design review 1a, for #50, the doctor and #78 to follow:

1. Any child process started from Workbench.Core/Processes goes through IBoundedProcessRunner. Squad commands go through ISquadCliRunner (10 s, 1 MiB). No second ProcessStartInfo route for squad.
2. ChildEnvironment.Reduce: drops SecretNames.IsSecretName names plus GH_*, GITHUB_*, COPILOT_*; keeps only fully qualified PATH entries. If none remain, macOS/Linux get PATH=/usr/bin:/bin (an empty PATH can mean the current directory to execvp); Windows omits PATH.
3. Locator acceptance: macOS/Linux need an executable ELF/Mach-O, or a #! script with an ABSOLUTE interpreter (a relative #! is resolved against the project directory by the kernel), else Unavailable. Windows needs squad.exe with an MZ header. Any shim (.cmd/.bat/.ps1/extensionless/other PATHEXT) gives Unavailable with a SEC-05 reason. A rejection does not stop the PATH walk; a later acceptable squad still wins. Reasons name a file name at most, never a path.
4. Defence in depth: the runner itself refuses .cmd/.bat on every OS, and anything but .exe on Windows, even if a caller skips the locator.
5. Outcomes: non-zero exit = Exited. Crashed = exit 129..159 on macOS/Linux (signal) or a negative code on Windows. Cancellation kills the tree and throws OperationCanceledException (there is no Cancelled outcome).
6. Naming: the status enum is SquadCliStatus. The checklist test names drop underscores (CA1707), with the original name in the doc comment.
7. tests/Workbench.FakeSquad (apphost `squad`) is the single fake. Extend its modes; do not add another. It stays BCL-only, enforced by the architecture tests.

Note: Bishop's REJECT of PR #223 at cb0cebd (R1) requires NODE_OPTIONS to be dropped as well; item 2 is amended by that fix once it lands.

#### Kane: #207 repeat-run is a separate workflow, triggered by area label OR covered paths; #226 merges before #211
**References:** #207, #226, #204, #211, Brett, Ripley, Bishop

- `.github/workflows/concurrency-repeat.yml` runs the Approvals/Sessions/Journal and Copilot adapter tests up to 20 times in Debug on all three operating systems. It has a 900 s budget, and RealProcessStopTests is excluded (about 106 s per run; it still runs once in ci.yml).
- It is a separate workflow, not a ci.yml job. A `labeled` trigger in ci.yml would restart all of CI on any label change and cancel the run already going.
- On PRs, a `select` job runs it when the PR has an area:runtime/core/security label OR touches a covered path. No open PR has an area label today, so label-only would almost never fire. It also runs on pushes to main and by hand.
- It catches the live #204 race (3/20 fails on main). So the merge order is: merge #226, update #211 from main (the repeat-run then runs on it, 0/20 failures locally), then merge #211. After that main goes green, and #207 closes.

#### Lambert: one helper for model-supplied names (#196, PR #222)
**What:** `ApprovalText.ReportedName(name)` (Core) returns "Reported by the agent, not verified: " + MakeVisible(name). The approval card and the transcript (dispatch lines and entry attribution) use it. #52, #56 and #58 should use it for model-supplied member names (decisions item 14), not a copy of the string.
**Also:** a templated Avalonia list of model data needs an explicit item `AutomationProperties.Name`. Without one, the screen-reader name is `Content.ToString()`, and for a record that includes every field, raw. The transcript rows now have one.
