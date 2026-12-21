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


### 2026-12-20: Inbox merge: PO decisions (M2 sign-off, milestones, #177/#192, #218), amendments to 1a and 1d, PR review verdicts (#214 to #238)
**Merged by:** Scribe, from decisions/inbox. Verdicts are grouped per PR in time order (UTC timestamps from the inbox entries, as MM-DD HH:MM:SS); each verdict line keeps the SHA as the reviewer recorded it. PRs #214, #215, #218 and #223 continue their groups in the 2026-12-19 inbox merge above.

#### PO decisions

##### 12-19 18:56:19 PO override: PR #218 deadlock resolved by fail-closed rewrite (Kane authors, Bishop sole reviewer)
**By:** Coordinator
**References:** #218, #59, #231

PR #218 (#59 Info tab) deadlocked after Bishop rejected 4207f39: lookup order checked a leading '[' before '@[', the reverse of git, so `[::1]:a@[git:SECRET]/x:r` and `[::1]:SECRET@[::2]:r` displayed verbatim. Lambert, Parker, Brett, Ripley and Kane were all locked out.

Chris (PO) chose "Fail-closed rewrite" on 2026-12-19. Recorded via `squad lockout override pr-218 --author kane --by user`, then `squad lockout assign pr-218 --successor kane`.

Scope: SanitizeRemoteUrl stops patching bracket parsing case by case. Any remote containing '[' is hidden unless the whole remote matches a strict allow-list of valid IPv6 forms (URL and scp). Bishop is the sole reviewer (correctness and security), since every other code reviewer has authored a revision. #231 stays deferred.

##### 12-19 21:45:34 PO merged PR #218 over Bishop's CI-only REJECT (macOS repeat-run hang, #233)
**By:** Coordinator
**References:** #218, #59, #233

Chris (PO) merged PR #218 (#59 Info tab) on 2026-12-19, while Bishop's confirm at 2f02b8c was REJECT.

Bishop's reject was about CI only. He confirmed all three code points: the sanitizer was unchanged since his review, Kane's rule-1 rows failed under their own mutants, and Ripley's merges only kept registrations from both sides. The single unmet item was a green macOS repeat-run. That job times out on main itself since #214, and is tracked as #233 (Kane is fixing it).

Merging is the PO's authority. This decision records that #218 went in without a green macOS repeat-run. The #233 fix must therefore show main's macOS repeat-run green with #218 included. The pr-218 lockout record is left as submitted.

##### 12-19 22:05:29 PO: close spike PR #177 unmerged; approve spec-change PR #192 (macOS native notifications, option B) as-is
**By:** Coordinator
**References:** #177, #192, #43, #209

On 2026-12-19 the PO asked for the quickest, cheapest resolution of PRs #177 and #192, and said he would follow the coordinator's recommendation.

- **#177 (Spike C, Labs-only check):** closed without merging. Its body said "Do not merge". The result is recorded in the Spike C doc and in #192. The branch `squad/43-labs-only-check` is kept so the check can be reproduced.
- **#192 (spec-change, option B for #43, M4):** recommended to merge as-is. It changes docs only. The branch was refreshed from main so CI runs the spec drift check, which also gives #209 the evidence it is waiting for.
  - The three low-severity Copilot review comments are deferred to the #43 implementation in M4: reference WB-084 for Linux; don't infer from status 0 that authorization was never requested; keep post-authorization Labs delivery marked unproven.
  - The PO merges.

##### 12-19 22:47:57 PO sign-off: M2 exit review (#48) accepted; M2 complete
**By:** Coordinator
**References:** #48

On 2026-12-19, Chris Woodruff (PO) stated in the session: "#48 accepted".
- That is the explicit milestone-exit sign-off for M2 (WB-048).
- The coordinator relayed it as a comment on #48 and closed the issue.
- M2 (Approvals) is complete.

##### 12-19 22:49:39 PO: #233 and #235 placed in M3; unplaced follow-ups placed in M4
**By:** Coordinator
**References:** #233, #235, #217, #220, #221, #225, #228, #231, #232, #158, #164

On 2026-12-19 the PO said: "put #233 and #235 in M3 and the other unplaced follow-ups in M4".

- **M3:** #233 (the macOS repeat-run hang) and #235 (the runtime-integrity local-server flake on Windows).
- **M4:** #217, #220, #221, #225, #228, #231, #232, plus #158 and #164, which were also unplaced. No open issue is left without a milestone.

#### Amendments to the M3 design review (2026-12-19)

##### 12-19 23:34:45 Ripley: Amend decision 1d (#53): ReadAsync reads the roster itself; no roster parameter. Result type names as shipped in PR #234.
**By:** Ripley
**References:** #53, #54, #55, PR #234, Bishop, Parker

Amendment to decision 1d (Parker, #53: documents), recorded for PR #234 after Bishop's R1.

1. ReadAsync reads the roster itself; no roster parameter. The shipped signature is `Task<SquadDocumentResult> ReadAsync(SquadRoot root, SquadDocumentRequest request, CancellationToken ct)`. The provider reads the roster for the same root through `ISquadRosterReader` and accepts a member only when that roster lists exactly that `Id` (ordinal). Rationale (Bishop endorsed): a caller-supplied roster could widen membership; reading it inside the provider removes that.

2. Names and shape as shipped (the 1d content is kept; only names and representation differ):
- `DocumentStatus` ships as `SquadDocumentStatus { Found, Absent, Refused, StoredOnBackend, LinkedTeam }`, all five defined now. #53 returns only the first three, and a test pins that.
- `DocumentResult` ships as a closed record hierarchy `SquadDocumentResult` with a `Status` property: `Found(Content, Truncated)`, `Absent`, `Refused(Reason, Message)`, `StoredOnBackend(BackendName, Explanation)`, `LinkedTeam(Explanation)`. The case-specific fields replace 1d's nullable Text/Truncated/Refusal/BackendName/Explanation columns, so no result can carry fields that contradict its status. #54 and #55 construct the existing nested cases and do not change the type.
- `DocumentRefusal` ships as `SquadDocumentRefusal` with finer reasons (InvalidRequest, NotOnRoster, OutsideRoot, ChangedDuringOpen, NotRegularFile, Unverifiable, Unreadable). 1d's Confinement maps to OutsideRoot/ChangedDuringOpen/Unverifiable.
- `SquadDocument(Kind, Member)` ships as `SquadDocumentRequest(Kind, MemberId)` with factories `For`, `CharterOf`, `HistoryOf`.

Everything else in 1d stands: path only from a switch on Kind (SEC-06), ConfinedFile reads, 262144-byte cap (SEC-09), UTF-8 decode with replacement.

##### 12-20 00:42:16 Ripley: Amend M3 design review 1a: on macOS, tree kill goes through ProcessTree.Kill, not Process.Kill(entireProcessTree: true)
**By:** Ripley
**References:** #233, #238, #240, Brett, Bishop, Parker

Amends decision 1a (IBoundedProcessRunner contract, "on timeout/cap/cancel kills the whole tree (`Kill(entireProcessTree: true)`)"). Applies to every tree kill in Workbench code: BoundedProcessRunner, SystemProcessTable.KillTree (session stop) and the test helpers.

New contract:
- Every caller ends a process tree through `ProcessTree.Kill` (Workbench.Core.Processes, internal).
- macOS: `ProcessTree.Kill` never sends SIGSTOP. It finds descendants with libproc `proc_listchildpids` while the root is alive, SIGKILLs the deepest processes first, and repeats until a pass finds no descendant (bounded passes). Then it SIGKILLs the root. It signals by pid only, never by name (SEC-04, T-P7). It refuses pid <= 0, Workbench's own pid and any ancestor of Workbench, so kill(0) / kill(-1) and signalling our own group or parents are impossible.
- Linux and Windows: `ProcessTree.Kill` delegates to `Process.Kill(entireProcessTree: true)`, unchanged.
- Waiting for exit before returning (1a) is unchanged.

Why: on macOS `Process.Kill(entireProcessTree: true)` SIGSTOPs the whole tree, then SIGKILLs the root first. When an orphaned root (ppid 1) exits while its stopped children share our process group, XNU treats the group as orphaned with stopped members and sends SIGHUP + SIGCONT to every member. On CI that killed the runner (#233, dtrace evidence in PR #238). In the app it could hang up Workbench itself on session stop.

Spec: 2.12 and the threat-model assumption row marked the old call [Certain] on all three systems; corrected by the spec-change PR for #233 (needs PO approval).

Out of scope here: the Copilot SDK client dispose still calls Process.Kill(true) internally; tracked by #240.

#### PR #214 (#163; Core by Parker, App by Lambert): model selection, recent folders, project detector (continued)

##### 12-19 15:30:02 Kane (re-review): APPROVE at d19e87f
**References:** #214, #163, Brett, Bishop

Both required items from Kane's REJECT at 018a9d5 are cleared, and Brett's revision d19e87f is approved.

1. The stuck DetectAsync is fixed. Kane restored the 018a9d5 logic as a mutation, and all 4 cases of the new theories failed fast with no hang. The stuck-state test fails with Assert.False on IsChecking, and the folder-change test fails with ObjectDisposedException. Reverting only the catch-all fails the 2 stuck-state cases. Removing only the finally clear is an equivalent mutant while the catch-all is in place (defence in depth).
2. The catch-all does not swallow the check's own cancellation: the filtered catch on token.IsCancellationRequested still runs first, and the stale-check guard drops anything late. Only a foreign OCE becomes Unreadable. Nothing awaits this fire-and-forget task, so there is no caller to propagate to.
3. FinishedChecks is internal with a private set, incremented only in the finally, and nothing in src reads it.
4. The four RecentFoldersStore rows are in the table. The read-error filter mutations fail ARecentFoldersFileThatCannotBeReadIsAnEmptyList: the IOException half (FileShare.None) is not bypassed by privileges, and the UnauthorizedAccessException half (mode 000) is guarded by a probe for root. CI Ubuntu runs as the non-root user, and the TRX shows Passed on all three OSes.
5. The full local non-Live suite passes with 0 failures, and the build has 0 warnings and 0 errors.

Advisories:
- The catch-all hides real detector bugs from logs, which previously reached UnobservedTaskException. Log them when the VM gets an ILogger.
- The mode-000 half is skipped silently when run as root.
- The test depends on .NET flock, so DOTNET_SYSTEM_IO_DISABLEFILELOCKING would make it fail falsely.

Comment: https://github.com/cwoodruff/squad-workbench/pull/214#issuecomment-7869686920

##### 12-19 15:45:20 Bishop (security re-review): APPROVE at d19e87f
**References:** PR #214, #163, #225, Kane, Brett

APPROVE at d19e87f. My earlier APPROVE at 018a9d5 still holds.

The diff touches only NewSessionViewModel.cs and NewSessionTests.cs. Nothing else on the security path changed. CI is 7/7 green.

The DetectAsync catch-all fails closed:
- Any exception, including a cancellation that is not the check's own, ends as Unreadable.
- CanStart requires the Found state, so Start stays disabled.
- The UI shows only a fixed string, and no exception text is shown or logged.
- The finally block clears _detection only while it still points at this check, and only then disposes it.

My own fail-first runs:
- Catch-all narrowed back to IO and permission errors: 2 tests fail.
- Catch-all removed: 3 tests fail. One of them fails at the 10 s PumpUntil deadline; that is a failure, not a hang.
- Catch-all narrowed and the finally clear removed: 4 tests fail, the folder-change tests with ObjectDisposedException.
- RecentFoldersStore.Read with IO and permission errors dropped: fails with IOException (the file is held with FileShare.None, which .NET implements with flock).
- RecentFoldersStore.Read with only the permission error dropped: fails with UnauthorizedAccessException (mode 000, behind a probe read).

The file-access test claims are accurate.

Ruling: Kane's advisory, that an existing recent-folders.json keeps wider permissions because UnixCreateMode applies only when the file is created, belongs in #225 as A1c. It is the same TB5 class as A1, and the same fix covers it: a temp file created at 0600, then renamed. I added it to #225 with an acceptance line.

#### PR #215 (Parker, closes #51): Squad config reader and ConfinedFile (continued)

##### 12-19 15:20:54 Kane (re-review): APPROVE at d27adc1
**References:** #215, #51, #227, Lambert, Bishop

Both REJECT items from fa4ad59 are cleared.

(1) The IsPathRooted refusal in TrySegments is covered by ASquadDirectoryOnAnotherDriveIsRefusedOnWindows. Throwaway PR #227 (70a5bab, one commit on d27adc1) removed exactly that block, plus IOException from the catch filter for a separate advisory. In run 50503097225 on windows-latest the test failed with Refused expected and Unreadable actual. Only the remaining ArgumentException catch can produce Unreadable, so the failure comes from the guard removal. The test passed and was not skipped at d27adc1 (run 50503061811).

(2) ASpecialFileConfigIsRefused: local mutation on macOS arm64 Release (O_NONBLOCK 0x4 removed from RegularFile) fails in 5.08 s with 'still blocked'. It does not hang. The baseline passes in 0.087 s.

No src file changed between fa4ad59 and d27adc1. CI is green on all 6 jobs and SonarCloud. Advisory: the overrides.Remove in the invalid-agent-name branch is dead code. Comment: https://github.com/cwoodruff/squad-workbench/pull/215#issuecomment-7869555649

##### 12-19 15:31:53 Bishop (security re-review): APPROVE at d27adc1
**References:** #215, #51, #227, Lambert, Kane

APPROVE stands at d27adc1. Product code is identical to fa4ad59 (git diff -- src is empty). Tests only.
- Cross-drive refusal: ASquadDirectoryOnAnotherDriveIsRefusedOnWindows asserts it reaches the IsPathRooted branch. With the guard removed (#227, based on d27adc1), the windows-latest log shows it fails in 7 ms (Expected Refused, Actual Unreadable), not a hang. The two removals in #227 do not mask each other: the cross-drive case returns Unreadable via ArgumentException, and the sharing-violation path is not rooted.
- IsInside Windows: the 9 rows separate case folding (c:\A\b) and the separator-prefix rule (C:\ab against C:\a). They ran, were not skipped, and passed on windows-latest in run 50503061811.
- Special-file test: bounded with Task.Run/WhenAny, so it fails within about 5 s instead of hanging. The guard table split matches the code.
- Advisories: (1) pre-existing: OrdinalIgnoreCase on macOS lets a case-only sibling pass IsInside on case-sensitive APFS. Low risk; candidate follow-up is pathconf(_PC_CASE_SENSITIVE). (2) The macOS O_NONBLOCK mutation was not reproduced locally; it rests on Lambert's report. (3) The dead overrides.Remove in the invalid-name branch.
Comment: https://github.com/cwoodruff/squad-workbench/pull/215#issuecomment-7869715342

#### PR #218 (Lambert, closes #59): Info tab and GitContextReader (continued)

##### 12-19 15:23:51 Kane (re-review): REJECT at c07294d

My five items from a921c1d are closed. Each has a named test that fails, not hangs, with its guard removed. I spot-checked all five plus 12 URL mutations. The FIFO test fails at 30.1 s. The 3 Unix-only tests show as NotExecuted on windows-latest. CI run 50501874300 is green on all six jobs. Two local full runs gave 1637 passed, 2 skipped, 0 failed, and the earlier one-off failure did not recur.

REJECT reasons:
(1) `IsHost` accepts any bracketed text of `[A-Za-z0-9:.%-_~]` as an IP literal. So `https://[user:pa]/SECRET@host/r` and `ssh://[git:tok]/SECRET@host/r` are shown as written, against the method's own fail-closed contract, which hides the A1 form. Fix: validate it as a real IP literal and add named cases.
(2) Three new fail-closed branches survive mutation, against the #213 security-path rule: the bracket-content character check (`https://[a b]/r`), empty host to hidden (`user@:path`), and the port must start with ':' (`https://[::1]x/r`). Each needs a named SEC-13 case with a fail-first record.

Advisories: the 20,000-prefix test does not pin the prefix loop, because the cut drops the token; the scp form `user:pa/SECRET@host:r` is shown as written (Bishop to decide). PR comment: https://github.com/cwoodruff/squad-workbench/pull/218#issuecomment-7869598899

##### 12-19 15:45:25 Kane (re-review): REJECT at 61dc873
**References:** #218, #59, Brett, Bishop

Both items from my REJECT at c07294d are cleared. The URL-form bracket leak (https/ssh `[user:pa]/SECRET@host`) is now hidden. Each of the three sub-checks (characters in brackets, empty host, port must start with ':') has a named test. I removed each guard myself and ran the tests: the IPv6 check (7 fail), zone characters (2), address family (1), port ':' (2), empty host (2), and helper loop changed to if (2). All fail fast, and none hangs. CI run 50505267079 is green on all three systems.

New blocking bypass: an scp form with a '/' before the ':' is shown as written. Examples: `[git:SECRET]/x:r`, `[user:pa]/SECRET@host.example:r`, `git@[user:pa]/SECRET@h:r` (shown as `[user:pa]/SECRET@h:r`) and `x::[git:SECRET]/y:r`. The cause is that ScpHostLength only looks for the ':' before the first '/', so these fall through to "local path". Git's parse_connect_url treats them as SSH (host != url once the brackets are removed). Running `git ls-remote` on them makes git try to reach `git:SECRET:22` and `user:pa:22`, the same host as for the `[git:SECRET]:r` form this PR hides.

Required: an scp-like address that starts with '[' (after any user@) must go through the bracket and host check wherever its ':' is. It needs a named test with those rows, shown to fail with the guard removed.

Advisories: an empty zone `[fe80::1%]` and a zone that is only `%25` are accepted. `https://[abc::def]/SECRET@host` is shown, but that text is path, not user information. Comment: https://github.com/cwoodruff/squad-workbench/pull/218#issuecomment-7869918113

##### 12-19 15:45:40 Bishop (security re-review): APPROVE at 61dc873
**References:** #218, #59, #231, Brett, Kane, Ripley, risk 11

APPROVE at 61dc873cb792b810006fa5ba7e9b4ffd49fcaed9 (Brett, successor after Kane's REJECT at c07294d). Comment: https://github.com/cwoodruff/squad-workbench/pull/218#issuecomment-7869921182

- Kane's leak is closed. A bracketed host must parse as IPv6: TryParse runs only on the part before '%', the family must be InterNetworkV6, and the zone must use unreserved characters and '%'. 53 probes at the head showed no credential. They covered zone tricks (%user:pa, %25 with a space, NBSP and ZWSP, an empty zone), IPv4 and IPv4-mapped forms, IPvFuture, upper case, unbalanced and nested brackets, fullwidth and %5B brackets, scp bracket forms, and user information after a bracketed host.
- Fail-first, repeated by Bishop: the IPv6 parse failed 6 tests, the zone check 2 and the family check 1. All were fast and none hung. Baseline 83/83. CI green on 3 operating systems plus SonarCloud.
- Ruling 1, A1 (a host:port URL with '@' in its path): deferred and not required for #59. The authority is a well-formed host:port, so there is no user information under RFC 3986 or git. That is neither a gap against risk 11 nor against the method's fail-closed contract. Kane's case was not a host at all. Follow-up: #231.
- Ruling 2, Kane's scp advisory (user:pa/SECRET@host.example:r): not hidden in #59. Git reads it as host `user`, so it is the scp form of A1. Folded into #231.
- Advisory: [fe80::1%25user%3Apa]/SECRET@host and [::1%25]/SECRET@host are shown (valid host, '@' in the path). Covered by #231. The SEC-13 retag and the risk-11 row remain Ripley's.

##### 12-19 16:15:49 Bishop (security re-review): REJECT at 5e1d37a
**References:** #218, #59, #231, Ripley, Kane

Kane's 4 inputs are hidden. The 6-row test fails first (6 fast failures). Valid IPv6 scp remotes still display. CI green.

R1 (blocking): an '@' inside the brackets bypasses the new guard. The remainder is cut after head.LastIndexOf('@'), so it no longer starts with '[' and the guard is skipped. `[a@git:SECRET]/x:r` is shown as `git:SECRET]/x:r`, and git 2.56.1 runs ssh with `a@git:SECRET` (host git:SECRET). That is Kane's exact leak class, and it breaks the commit's own remarks contract. Also leaking: `[a@git:SECRET]:r` (no slash needed), `git@[a@git:SECRET]/x:r`, `[a:b@git:SECRET]/x:r`, `[a@b@git:SECRET]/x:r`, `[fe80::1%en0@git:SECRET]/x:r` and `x::[a@git:SECRET]/y:r`.

Fix direction: find the bracket start the way git's host_end does (the first character if it is '[', otherwise the first "@["), require an IPv6 literal inside the brackets, and add a named SEC-13 test with fail-first. 40 other bracket shapes were sound. #231 stays deferred. Comment: https://github.com/cwoodruff/squad-workbench/pull/218#issuecomment-7870380826

##### 12-19 16:17:56 Kane (re-review): REJECT at 5e1d37a
**References:** #218, #59, Ripley, SEC-13

REJECT of Ripley's revision after my REJECT at 61dc873.

What holds:
- Fail-first reproduced: 6/6 new rows fail with the block off, in 0.16 s with no hang.
- The four earlier leaks are fixed.
- Valid IPv6 scp and ssh remotes still display.
- The no-colon [draft]/r.git forms are safe: git treats them as local paths.

(1) Credential bypass: an '@' inside the brackets. user@ is removed with LastIndexOf('@') before the '[' check, so the '[' is removed with the user part and the bracket check is skipped:
- [git@x:SECRET]/y:r gives x:SECRET]/y:r
- [git@x:SECRET]:r gives x:SECRET]:r
- [u@h:SECRET]/o/r.git gives h:SECRET]/o/r.git
- x::[git@h:SECRET]/y:r gives x::h:SECRET]/y:r
- a@[git@h:SECRET]/y:r gives h:SECRET]/y:r

Git ls-remote in the sandbox shows SSH to x:SECRET:22, the same shape as the test's own [git:SECRET]/x:r row.

(2) Security-path rule: the !IsHost clause of the new condition survives mutation and is not equivalent. Every test row has '/' after ']', so the "only ':' may follow" clause hides them alone. With IsHost removed, [git:SECRET] and git@[u:SECRET] come back as written. Needs named rows (expected (hidden)) shown to fail with the clause removed.

Equivalent mutant noted, no test asked: close < 0 (IsHost of an empty span is already false).

#231 is out of scope.

Comment: https://github.com/cwoodruff/squad-workbench/pull/218#issuecomment-7870411603

##### 12-19 16:47:29 Bishop (security): REJECT at 4207f39
**References:** #218, #59, #231, Kane

REJECT. R1: BracketedHostStart gives a leading '[' priority over a later "@[". Git's connect.c host_end does the opposite: strstr("@[") first, and a leading '[' only as the fallback. Verified on git 2.56.1 with a stub GIT_SSH_COMMAND: `[::1]:SECRET@[::2]:r` goes to ssh as `[::1]:SECRET@::2` (ssh -G gives user `[::1]:SECRET`), and 4207f39 shows it verbatim. `[::1]:a@[git:SECRET]/x:r`, `[::1]:a@[b:SECRET]:r`, `[::1]:@[x:SECRET]:r` and `x::[::1]:a@[b:SECRET]:r` are also shown verbatim, and git's host for them is `git:SECRET`, `b:SECRET` and so on. This is a regression: 5e1d37a hid or stripped all five. Required: search for "@[" first and fall back to a leading '[' (git's order), with named fail-first rows. Kane's earlier leak rows are closed, and four of his git claims re-verified. The 52-input sweep (multiple @[, nested brackets, deep [, helper plus @[, empty user, full-width look-alikes) leaks only on the R1 rows. End-of-string after ']' is accepted. IPv6 remotes and local paths display. No exceptions. Fail-first: IsHost 2, colon-follows 1, @[ search 7, close<0 1. The class passes 106/106. Advisory: `/srv/a@[b]/repo` now shows as `[b]/repo`. #231 stays deferred. Comment: https://github.com/cwoodruff/squad-workbench/pull/218#issuecomment-7870851697

##### 12-19 19:53:37 Bishop (security, sole reviewer after the PO override): REJECT at ab86e80 (code 6c14cd4)
**References:** #218, #59, #231, #229, Kane, Ripley

REJECT, for a test gap only. No leak was found. Rule 1 ("exactly one '[' and one ']'") is two fail-closed clauses: IndexOf('[', open+1) < 0 and IndexOf(']', close+1) < 0. With each removed alone, 0 tests fail (159/159 pass). With both removed, 9 fail. Neither mutant is equivalent: `[::1]:a@[git:SECRET` displays without the second-'[' check, and git's ssh host for it is '[', not ::1. `[::1]:o/x]` and `https://[::1]/x]` display without the second-']' check. The security-path rule requires a named test per fail-closed branch, and the #229 precedent requires inputs that isolate each clause. Required: add those rows and show each fails with its own clause removed alone. Verified as sound: the merge brings in main only (the SquadContext diff is empty). All earlier leak rows are hidden. A 31,978-input sweep and 300,000 fuzz inputs threw no exceptions and broke no allow-list invariant. A git GIT_SSH_COMMAND oracle on 787 displayed rows found 0 host or path mismatches. Against 4207f39 nothing changed except newly hidden rows. Fullwidth `［a@git:SECRET］/x:r` is not a leak: git uses user ［a, host git, path SECRET］/x:r. The valid forms display. The removed branches are unreachable. #231 stays deferred. CI was partly pending (macOS, Windows runtime-integrity) when I reviewed. Comment: https://github.com/cwoodruff/squad-workbench/pull/218#issuecomment-7873680708

##### 12-19 21:38:08 Bishop (confirm): REJECT at 2f02b8c
**References:** PR #218, #59, #214, Kane, Ripley

Items 1 to 3 are confirmed:
- GitContextReader.cs is unchanged since 6c14cd4.
- Fail-first on each check separately gave 1 failure for the second '[' and 2 for the second ']'. The baseline passed 162 of 162.
- The merge resolutions kept every registration from both sides.

Item 4 failed. repeat-run (macos-latest) was cancelled at the 30-minute job limit in the "Repeat-run concurrency tests" step (run 50539218108). It has done this on all 4 PR heads (ab86e80, 22cf246, 3d680e0, 2f02b8c) and on main's last 3 commits (fd74d24, faaef4b, 1fdc375). It passes on other branches that contain fd74d24. It repeats every time and has never passed for this PR, so the green-CI gate is not met.

To clear it, a green macOS repeat-run is needed at the merge head. That likely means fixing on main the macOS hang that appeared with #214, then merging main in. On the next confirm, only item 4 needs re-checking, plus confirming GitContextReader.cs is still unchanged. Verdict: https://github.com/cwoodruff/squad-workbench/pull/218#issuecomment-7875151122

(Outcome: the PO merged #218 over this CI-only REJECT; see the PO decision of 12-19 21:45:34 above.)

#### PR #223 (Brett, closes #49): bounded process runner and squad CLI locator (continued)

##### 12-19 15:19:29 Bishop (security re-review): APPROVE at 6d75867
**References:** #223, #49, Parker, Kane, #61

R1 cleared. NODE_OPTIONS, NODE_PATH, NODE_EXTRA_CA_CERTS, LD_PRELOAD and DYLD_* are dropped, ignoring case. The runner clears the environment and copies only the reduced set. Real node v26 does not read variants of the name (trailing or leading space, other case), so they are not bypasses. I accept copy plus a one-direction drift test (every LaunchGuard name is dropped) instead of referencing LaunchGuard. R2 cleared. CI is 7/7 green at 6d75867, and the Windows job ran 1679 tests with 0 failed; the new node, escaped-grandchild and PE-named-.com tests ran there. The production fix (the windows flag picks the qualification rule) matches .NET PathInternal on Windows and the leading '/' rule on Unix, and it does not change production behaviour on any host. My fail-first: removing the DYLD_ prefix gave 3 fails, removing NODE_OPTIONS alone 6, removing the Windows non-.exe clause 3, and removing the reader grace 1, at its 30 s bound with no hang. Scope is limited to Processes, FakeSquad and the tests. Advisories for the M5 list: OPENSSL_CONF (node dlopens a relative provider module at startup, demonstrated), and an empty entry in LD_LIBRARY_PATH (already listed; rank it first). Comment: https://github.com/cwoodruff/squad-workbench/pull/223#issuecomment-7869535845

##### 12-19 15:26:44 Kane (re-review): APPROVE at 6d75867
**References:** #223, #49, Parker, Bishop

All three of Kane's items from the cb0cebd REJECT are closed.

1. Windows CI: it was a production bug, fixed by having the windows flag pick the PATH qualification rule. CI run 50502712365 is green on all three systems. Putting the host rule back fails 6 tests.
2. Bounded stop-reading: replacing the grace with a plain WhenAll fails only Sec04EscapedGrandchildHoldingPipeRunAsyncReturnsWithinGrace, at its 30 s bound (34.8 s run), with no hang. The escape is real on all three CI systems: the control asserts the holder is alive, and the run takes about 7 s, which is the 2 s timeout plus the 5 s grace. The finally kills the holder. 0 squad processes were left after the loops and after the mutated (failing) run.
3. Windows non-.exe: disabling the clause fails Sec05RunnerOnWindowsRefusesAnythingButExe for .com, .ps1 and extensionless. The end-to-end .com test ran and passed on windows-latest.

Loader list plus drift test: sound. The drift test checks the safe direction (every name the guard refuses is dropped, through IsDropped, which Reduce uses). Disabling the loader drop fails 14 tests, including the real-node end-to-end test. Putting ex.Message back in the StartFailed reason fails its test.

Flakiness: Processes 20/20 green, plus 5/5 under full CPU load.

Regressions: Release -warnaserror 0/0. Full non-Live suite: 1685 total, 1682 passed, 3 skipped, 0 failed. The branch contains the latest main.

PR comment: issuecomment-7869639807.

#### PR #229 (Parker, closes #52, stacked on #215): Squad roster reader

##### 12-19 15:28:01 Kane (correctness and tests): REJECT at 3775efd
**References:** #229, #52, #215, Parker, Bishop, Ripley, SEC-07, SEC-11, FR-13

PR #229 (#52 roster reader, Parker, stacked on #215 at d27adc1) is a REJECT at 3775efd under the security-path rule (the PR touches file access). Four new fail-closed guards in SquadRosterReader.cs have no named test that fails when the guard is removed. I removed each one, rebuilt, and ran SquadRosterReaderTests and SquadConfigReaderTests: all 291 tests still passed every time.
1. Hints row cell count must match the header (line 178). Without it, a short hints row makes ParseCapabilities throw IndexOutOfRangeException, which escapes ReadAsync. The interface says the reader never throws on file content. Confirmed with a probe test.
2. Hints table needs Domain and Route to columns (line 176). Without it, the reader indexes [-1] and throws the same exception. Also confirmed with the probe.
3. Capabilities comment must end with "-->" (line 466). The existing "unclosed capabilities comment" case still passes because cutting hints=3 to hints breaks the attribute parse, not because of this guard.
4. A team.md roster table needs a Role column (line 232).
Required: a named failing case for each of the four, with ReadAsync asserted to return rather than throw for 1 and 2, and the fail-first table updated to include them.

Everything else checked out:
- All 8 acceptance criteria are met.
- The 17 malformed variants are isolated. I removed 8 more guards and each was caught.
- 46 SEC-11 cases (23 + 23); the no-echo check applies to all of them. Removing the SEC-11 check fails 49 tests, as the PR's table says.
- The reordered-columns and symlink sentinel tests are sound.
- Windows junctions: all 3 cases Passed (not skipped) on windows-latest in CI run 50504280968 at 3775efd.
- SquadPaths refactor: the config reader tests pass unchanged.
- Fail-first spot-check: SEC-11 (49 failures) and schema=1 (1 failure) match the table.

Parker's two choices are accepted:
- An empty complete block is an empty roster. This follows FR-13 ("when it is complete") and spec 2.14 for linked teams.
- An oversized file counts as unreadable. This follows SEC-09 and #51 decision 5, and a cut block cannot be shown complete.

Advisories:
- Squad caps the block at 24 specialists (MAX_SPECIALISTS), so a larger team gets a "complete" block that leaves members out.
- Squad folds the Kelvin sign to k; this reader does not, which is the recorded fail-safe choice.
- TryTable merges every table in a team.md section into one.
Comment: https://github.com/cwoodruff/squad-workbench/pull/229#issuecomment-7869656920

##### 12-19 15:28:47 Bishop (security): REJECT at 3775efd
**References:** #229, #52, #215, #53, #56, #61, Parker, SEC-07, SEC-09, SEC-10, SEC-11, T-A8

PR #229 (#52 roster reader, Parker), stacked on #215 at d27adc1. Verdict: REJECT at 3775efdfc4a46e04bc0670ee7723ef263bc10eae.

R1 (required): parse output is not bounded, so a capped file can exhaust memory.
- team.md: IsTeamSection accepts "##Members" with no space, but the section end looks for "## " with a space. TryTable also takes every pipe line in a section, not just the first table. Result: k headings followed by one table of r rows give k*r members. A 48 KB file gave 9,000,000 members and 5.4 GB allocated in 5 s.
- Block: routing hints are matched for every specialist against every hint row, with no cap and no de-duplication. Result: S*H strings. A 192 KB file gave 2 GB live after GC.
- At the caps, the app is killed by out-of-memory when the Squad tab opens, and every running session goes with it.
- Required: output grows at most linearly with input, with explicit caps on members, on hints per member and on total hints. Section start and end use the same heading rule. A section yields only its first contiguous table. Each new guard gets a named test with a cap-sized hostile input and a time bound, shown to fail (not hang) with the guard removed.

R2 (required, #208): with the charter-prefix clause in IdFromCharter removed, all 291 roster and config tests still pass. It needs a test that fails without it, for example the charter cell `xxxxxxxxxxxxxxkane/charter.md`, which gives the id "ne" when the clause is removed.

Sound:
- Confinement: one test for each of the five symlink points. The Windows junction cases ran on CI (not skipped).
- Charter traversal: 21 probes, covering encoded, Unicode-separator and backslash variants. All give a null id or a single SEC-11-valid segment.
- Warnings never echo a rejected value.
- The SquadPaths refactor matches the old TrySegments and adds a stricter null/empty check.
- My fail-first: SEC-11 49, SquadPaths .. check 2, Refused warning 7. All matched the PR's table and failed immediately.

Advisories:
- #56 must neutralise control and bidi characters in names, roles and hints, and cap their rendered length (SEC-10).
- The hard-link residual applies here too. Track it in #61 (st_nlink > 1).
- Case-sensitive APFS does not apply to #52 (all segments are literals).
- SEC-11-valid ids such as CON and kane. matter for #53.
- The warning count is unbounded until members are capped.

##### 12-19 15:55:07 Bishop (security re-review): APPROVE at 4a798a1
**References:** PR #229, #52, #53, Lambert, Parker

R1 closed: parse output is now linear in input. 48 KB ##Members file (was 9M members / 5.4 GB) -> TooManyMembers, 3.2 MB, 3 ms; 256 KB cap variant 16.9 MB, 14 ms; 200x150 all-to-all block (was 2 GB) -> Malformed, 4.6 MB; Complete block at every cap 9 MB, 6 ms. Probed heading variants (#, ###, trailing #, NBSP/U+3000/tab/U+2028, CR-only), 256 KB lines, many tiny tables, huge route cells/attribute headers, escapes, repeated markers: all linear (8x-117x input, at most 33 MB, at most 30 ms). No regex (SEC-11 is a char loop). R2 closed. Fail-first, all fast, none hung: prefix 1, team member cap 1, hints-per-member cap 1, specialist and hint count caps 2, section-end rule 1, first-table-only 1. Warnings still never echo content; confinement, ConfinedFile, SquadPaths and RuntimeNames untouched; Windows junction tests ran on CI; CI 7/7 green. Advisories: A1 the #53/UI consumer must bound rendering of RoutingHints (16,384 shared refs, about 98M logical chars at caps); A2 an ATX closing `## Members ##` is not a member section (fails safe); A3 the hard-link residual is carried. Comment: https://github.com/cwoodruff/squad-workbench/pull/229#issuecomment-7870062680

##### 12-19 16:08:41 Kane (re-review): REJECT at 4a798a1
**References:** #229, #52, #215, Lambert, Bishop, Parker, SEC-09, SEC-11, WB-052, FR-13

Lambert's revision of #229 (#52, roster reader, stacked on #215), reviewed after my REJECT at 3775efd.

Required (security-path rule): neither `TryCount` clause, `specialists=` or `hints=`, has a test that fails when that clause alone is removed. The "no specialist count" and "specialist count not a number" variants pass for the wrong reason: the row-count check (3 rows against 0) rejects them anyway. No variant covers a missing or non-numeric `hints=`. A throwaway probe found 4 cases that should be Malformed but come back Complete: a zero-row block with `specialists=` missing or `=zero`, and the same with `hints=`. Each becomes Complete when its clause is removed. Such a block becomes an empty roster, which Decision 2 says does not fall back, so team.md would be hidden with no warning. Needed: named zero-row tests for a missing count and a non-numeric count, for both attributes, each shown failing when its own clause is removed. This guard was already in 3775efd. I missed it in round 1 because I removed both clauses at once.

Cleared:
- My 4 items and Bishop's R2: fail-first repeated on all 5. Each fails only its named test, in under 0.5 s.
- Every new R1 guard is killed when removed: specialists, hints, per-member and team.md caps, the `##` section end, and the first-table rule.
- At-cap rows are still read: tightening any cap by one fails a named test.
- Round-1 mutations still fail, so no regression in the ACs, the malformed variants or SEC-11.
- Cap tests looped 40x and the roster class 20x under 2x-core load: 0 failures. The slowest 8-test run took 0.25 s against the 10 s bound.
- Windows TRX: all new tests Passed.
- Caps are consistent with Squad 2.0.0 (24/24/24) and FR-13. No decision states other numbers.
- Full non-Live suite: 1883 passed, 0 failed on 3 of 4 runs. One unattributed failure on the first run did not recur.

Advisories:
- The cap+1 boundary is not pinned: the 4 off-by-one mutants survive.
- A blank line in a team.md table ends it. This matches CommonMark.
- Record the 256/256/64 caps and over-cap as malformed in decisions.

Comment: https://github.com/cwoodruff/squad-workbench/pull/229#issuecomment-7870266361

##### 12-19 16:25:45 Bishop (security re-review): APPROVE at e280767
**References:** #229, #52, Kane, Brett

My APPROVE of 4a798a1 holds at e280767. The change is test-only: git diff 4a798a1 e280767 -- src is empty, and only SquadRosterReaderTests.cs changed (+70). The new tests are accurate. The empty-block rows edit only the capabilities comment of the linked zero-row fixture, so only TryCount can reject them. The cap+1 inputs are exact: 257 specialists, 257 hints over 8 members, 65 hints for one member, and 257 team.md members. Each test asserts Malformed, then the fallback with a single Unreadable warning, within a 10 s bound. Local class run: 129 tests, 0 failed. Fail-first: I mutated the specialists= clause to a non-constant no-op ((!TryCount(...) && specialistCount < -1000)). The build was clean, and exactly the 2 AnEmptyBlockWithoutANumericSpecialistCountFallsBackToTeamMd rows failed in about 1 s with no hang. I then reverted it. Nothing security-relevant changed. No advisories. Comment: https://github.com/cwoodruff/squad-workbench/pull/229#issuecomment-7870530916

##### 12-19 16:29:54 Kane (re-review): APPROVE at e280767
**References:** PR #229, #52, Brett, Bishop

APPROVE of Brett's tests-only revision e280767 on PR #229 (#52 roster reader). My REJECT item from 4a798a1 is cleared. TryCount's specialists= and hints= clauses each have a test that fails when that clause alone is removed. The tests use zero-row blocks, where the row-count check is trivially 0 = 0. I ran fail-first on six clause-level mutants: each clause neutralised, plus the presence part and the numeric part of each key on their own. All six were killed by the intended test in under 0.41 s, with no hangs. Advisory 1 is closed: each of the 4 caps was mutated three ways (removed, +1, tightened), and all 12 mutants were killed. git diff 4a798a1 e280767 -- src is empty. The Release -warnaserror build is clean and format is clean. The full non-Live suite gives 1891 passed, 18 skipped and 0 failed. CI run 50509612126 on e280767 is green on all 6 jobs, and SonarCloud passes. Advisory only: TryCount's Length and IsAsciiDigit checks are equivalent mutants (defence in depth). Bishop still confirms. Comment: https://github.com/cwoodruff/squad-workbench/pull/229#issuecomment-7870590457

#### PR #230 (Parker, closes #50, stacked on #223): Squad health runner

##### 12-19 15:32:00 Bishop (security): REJECT at 27c679b987ff28a101a89f9336c1ce2b41453d5c
**References:** #230, #50, #223, #207, #56, #55, Parker, Kane, SEC-10, SEC-11, SEC-13

PR #230 (Parker, closes #50, stacked on #223 at 6d75867): REJECT at 27c679b. Comment: https://github.com/cwoodruff/squad-workbench/pull/230#issuecomment-7869716313

R1 (required): the FakeSquad call log (`AppendCallAsync`, File.AppendAllTextAsync) loses lines under concurrent writes on POSIX. It takes a shared flock and seeks to the end, with no O_APPEND. --version and health --json run at the same time, so `--version\n` overwrites the start of `health --json\n` and leaves `son`. Locally, 1 in 13 runs of the Health namespace fails EveryFixtureThroughTheFakeSquadGivesTheParsedResult. A direct repro lost a line in 124 of 150 runs. This exposes both Calls(project) assertions, which back the constant-argv proof and AC 1 end to end. Fix: FileShare.None (flock LOCK_EX) with a retry on every OS, or one file per call. Then show a 20-run loop green.

Confirmed: argv is constant, and projectDir is only the working directory. The parser is defensive (1 MiB, depth 16, 64/32/2048 caps, fixed problem text, exceptions caught). SEC-10 MakeVisible applies to every displayed string. SEC-11 applies to ids, backend and versions. Keeping a valid unknown id matches design review 1e. The IL isolation scans hold, and RollingFileLoggerProvider is the only ILoggerProvider. There is no telemetry or HttpClient. Dispose leads to #223's PID-tree kill, with no kill by name. .fake-squad.json is test-only. There are no .squad files. I repeated fail-first on 4 guards: SEC-11 ids 1, depth 1, exit code 3, Dispose 2 (bounded at 30 s and 10 s).

Advisories: A1, derive the assembly list in HealthIsolationTests from src. A2, fix the namespace prefix and pin each exemption to its assembly. A3, the #56 review must check that "unknown" is shown for IsKnownCheck false. A4, PathHint lets Cf/bidi characters through, so #55 validates. A5, the macOS CI failure is FirstTurnClaimTests (#199 area), not this PR. A6, the raw projectDir in the log.

##### 12-19 15:35:31 Kane (correctness and tests): REJECT at 27c679b
**References:** #230, #50, #223, #49, Parker, Bishop, Brett, SEC-13

PR #230 (Parker, closes #50), head 27c679b987ff28a101a89f9336c1ce2b41453d5c. REJECT (correctness and tests).

Required change R1: FakeSquad's AppendCallAsync (File.AppendAllTextAsync with an IOException retry) loses writes on macOS and Linux. .NET on Unix opens the file without O_APPEND and takes no exclusive lock under FileShare.Read, so concurrent `squad --version` and `squad health --json` both write at offset 0.
- Started directly at the same moment: 32 of 40 call logs were wrong.
- Under CPU load, the Workbench.Tests.Health namespace failed 5 of 10 runs, then 6 of 15, always in EveryFixtureThroughTheFakeSquadGivesTheParsedResult at the Calls() assertion.
- The version assertion can't catch it, because the runner falls back to the fixtures' cliVersion 2.0.0.
- Fix in the fake, not the assertion: FileShare.None (flock LOCK_EX on Unix, so the existing retry works) or one file per call.

Sound:
- AC1: all 11 fixtures match the table field by field, and the manifest guard compares in both directions.
- AC2, AC4, AC5: covered.
- AC3 hang test: 30/30 idle, 30/30 under 36 burners, no failures in 25 loaded namespace runs.
- Mutations caught: File.Exists in the async runner, a Health reference in a SessionManager lambda, new HttpClient in a lambda, and Sentry/System.Net.Http PackageReference entries in the Cli csproj (fails with them, passes without).
- Spot-checks matched the table: SEC-11 on ids and the exit-code 0/1 rule. The diagnostics cap is also covered.
- All four deviations accepted.
- No .squad/ file in the diff.
- Local: build is clean, full non-live suite 1796/0 failed/3 skipped.

CI: macOS build-test failed in an unrelated Copilot.Tests FirstTurnClaimTests timeout; Ubuntu and Windows passed. Needs a re-run.

Advisories:
- Use a distinct --version text in the end-to-end test.
- Add a test for an empty resolved path.
- Detect health fixtures by schema rather than by exitCode.
- Framework <Reference Include="System.Net.Http"> is not scanned.

Comment: posted on PR #230 as "Kane: review".

##### 12-19 16:15:45 Bishop (security re-review): APPROVE at 6ea635d
**References:** #230, #50, Ripley, Parker

R1 is closed. The change is test-only: no src/ change since 27c679b. I repeated the concurrent-start check against the built fake: 0 bad in 300 pairs and 0 bad in 50 runs of 8 copies at once. The R1 fake as a control was bad in 85 of 100, so the harness discriminates. FileShare.None (LOCK_EX on POSIX, a sharing violation on Windows) with a bounded retry. The Health namespace (87 tests) passed 25 times in a row. The --version output of 2.0.1 differs from every fixture's cliVersion of 2.0.0, so a lost --version call fails the assertion instead of passing on the version ?? report.CliVersion fallback. CI 7/7 green. No advisories. Comment: https://github.com/cwoodruff/squad-workbench/pull/230#issuecomment-7870380576

##### 12-19 16:17:50 Kane (re-review): APPROVE at 6ea635d
**References:** #230, #50, Ripley

APPROVE of Ripley's revision after my REJECT at 27c679b.

Concurrency loop (both commands started at once, both log lines and both exits checked):
- Old fake at 27c679b (control): 53/60 failed idle, 16/60 failed under 36 yes burners.
- New fake: 0/150 failed idle, 0/300 failed under load.

Health namespace under load: 15/15 runs passed (87 tests each).

Retry bound: with the log held by an external flock, the fake exits 134 (unhandled IOException) after 5.5 s. It does not hang.

Assertions: only the 2.0.0 to 2.0.1 changes, plus one added assertion (first.SquadVersion == 2.0.1 in the cache test). Nothing was removed or loosened.

With --version made to exit 1 as a throwaway change, 11/16 end-to-end tests fail with Expected 2.0.1, Actual 2.0.0, so the fallback can no longer mask a lost --version.

CI run 50506498513 is green.

Comment: https://github.com/cwoodruff/squad-workbench/pull/230#issuecomment-7870411381

#### PR #234 (Parker, closes #53, WB-053): Squad documents by name with confinement

##### 12-19 23:26:29 Kane (test review): APPROVE at 6104f1a
**References:** #234, #53, #237, Parker

APPROVE at 6104f1a for PR #234 (closes #53, WB-053, author Parker).
- Every acceptance criterion is proven by an exact-reason Refused/Found assertion with a sentinel check. Every link target outside the root holds sentinel content.
- Windows junction tests (8) and the file-sharing test show Passed, not NotExecuted, in the windows-latest TRX of CI run 50549936916, in both attempts. CreateJunction asserts that mklink exits 0 and that the link has a LinkTarget.
- The ../../.ssh test: a fake roster bypasses SEC-11, and preconditions assert that the sentinel exists at the resolved path and that the path is outside the root. The result is Refused(OutsideRoot), with no sentinel and no ".ssh" in the message.
- I reran fail-first on 6 guards in a detached worktree (IsPlainSegment whole, its dot clause, roster match, OutsideRoot mapping, Truncated flag, team-member guard). Every mutant was killed, and the results match the PR's table.
- Local macOS run: 787 total, 0 failed, 25 skipped, all Windows-only (9 from this PR). No elapsed-time assertions. The only bound is the 5 s HangBound deadlock guard, the same established pattern as ConfinedFileTests.
- Advisory only: the first attempt of Windows build-test failed in SquadHealthEndToEndTests.SessionStartTimeIsUnaffectedWhenSquadHangs, an unrelated flake tracked in #237. Attempt 2 was green.

##### 12-19 23:30:07 Bishop (security): REJECT at 6104f1a
**References:** #234, #53, #54, #55, #51, #61, Parker, Ripley, Kane, SEC-06, SEC-07, SEC-08, SEC-09

PR #234 (Parker, closes #53, WB-053, Squad documents by name with confinement), reviewed at 6104f1a. REJECT.

Required:
R1. The public contract differs from decision 1d and 1d was not amended. 1d fixes DocumentStatus { Found, Absent, Refused, StoredOnBackend, LinkedTeam }, "all five defined now so #54/#55 do not change the shape". The PR ships SquadDocumentResult { Found, Absent, Refused } as a closed hierarchy, so #54's StoredOnBackend (the fail-safe for risk 10) and #55's LinkedTeam (SEC-08) need a change to #53's public type. Two ways to clear it: add the two outcomes now (unused by this provider), or have Ripley record an amendment to 1d. The amendment should also record that ReadAsync reads the roster itself and takes no SquadRoster parameter. Bishop endorses that change, so it is not to be reverted.

Security: all clear.
- Confinement goes through ConfinedFile (#51, unchanged). Symlinks are tested at the .squad, document, agents and member levels. Junction tests ran on windows-latest in CI run 50549936916.
- The ../../.ssh test proves the AC, not only a special case. The refusal comes from the lexical IsPlainSegment guard (with EnsurePlainSegment behind it), which does not depend on the root. The squad-directory root is needed only so the target sits outside the root. A probe under both a ProjectLocal root and a squad-directory root refused ../../.ssh, ../.ssh and .. as OutsideRoot.
- Membership is an exact ordinal match. Probes of case, trailing whitespace, tab, NUL, NBSP and fullwidth variants all returned NotOnRoster. Extra mutants failed first: OrdinalIgnoreCase 2/5, Trim 1/5.
- Ids outside SEC-11 (wildcards, trailing dot or space, CON, U+2215, fullwidth dots) returned Absent, with no leak and no throw.
- TOCTOU is caught by the opened-handle check. FIFOs are refused within 5 s with no hang.
- Every refusal message is fixed text. The 256 KiB cap is enforced, and the flag and the cap each failed first.

Fail-first: I re-ran all 22 rows of Parker's table on my own worktree. All failed, none hung, and the counts matched.

Advisories:
- A1. Hard links to outside files remain the #51 residual (#61).
- A2. A ':' or control character in the AcceptedRoot-to-SquadDirectory path throws ArgumentException instead of returning Refused. It fails closed. Raise it with #55.
- A3. Optionally add a ../../.ssh row under a ProjectLocal root.

##### 12-19 23:59:53 Bishop (security re-review): APPROVE at d1d086a
**References:** #53, #54, #55, PR #234, Ripley, Parker

R1 from the 6104f1a review is cleared. The diff 6104f1a..d1d086a changes only SquadDocument.cs and SquadDocumentProviderTests.cs, and the provider is unchanged. SquadDocumentStatus defines all five decision 1d outcomes. The closed SquadDocumentResult now includes public StoredOnBackend and LinkedTeam cases, so #54 and #55 can add their outcomes without changing #53's type. This matches Ripley's 1d amendment (internal roster read, type-name mapping). Each new test fails under targeted mutants: the A3 ../../.ssh test (plain-segment guard off), the local-provider-never test (3 mutants) and the status-naming test (2 mutants). The test class has 91 passed, 0 failed and 9 skipped (Windows-only). CI is green on all checks at d1d086a. No new security findings.

#### PR #236 (Lambert, implements spec-change #224, #181): approval card payload

##### 12-19 23:45:38 Bishop (security): REJECT at 382e853
**References:** #236, #181, #224, Lambert, Ripley

REJECT at 382e853 (#181 approval card payload, Lambert; implements spec-change #224).

R1: CopilotPermissionHandler.FileEditsOf drops or blanks file-edit paths on input the SDK accepts through SessionEvent.FromJson. With "content": null on any after side, FileEdits becomes [] while a non-empty diff stays the payload, so a move into /home/u/.ssh/authorized_keys was allowed (ApproveOnce) with the path off the card and out of the journal. With "path": null, the edit is classified as a Move with an empty destination and is allowable. Both break spec 2.11 ("shows every path in them, whichever source"). Required: a side with a null path or null content is refused unseen (or deny-only with every present path shown). Add named tests and show fail-first.

R2: PublishRefusal builds write/mcp refusals with Payload null, so IsDenyOnly is true and TranscriptRecorder journals "Payload: not sent by the runtime, so only Deny was offered" for ceiling, field-length and neither-side refusals. That is false, against spec 2.9 ("whether it was sent"). Required: the entry must not claim the payload was unsent. Add journal tests.

Rulings: (1) malformed edit refused unseen: accepted. (2) \n vs real line breaks: the spec is silent (SEC-10 says only text, not markup), so this is a PO/Ripley product question. A CR must never become a real break. (3) Journal records the app's bypass line, not the reason: correct. (4) A1, A3, A4 and managedApprovalRequired are not required by #224 as merged. A3 stays an advisory: FileEditRows is not virtualized.

Holding: the gate is in the command and keyed by id on both surfaces, the ceiling check runs before the broker, the cut happens before escaping, no payload text is journaled, and both changed tests still prove what they proved. My fail-first re-run matched (M1, M3, M5, M7, M8, M10, M11, M14). CI is green.

##### 12-19 23:47:17 Kane (test review): REJECT at 382e853
**References:** #236, #181, #224, Lambert, Bishop

REJECT. Required change: spec 2.11 says the MCP permission recommendation is never used to decide, and no test covers that. The PR maps the point to ReadOnlyAndThePermissionRecommendationNeverDecide, but no test sends permissionRecommendation. Add a FromJson case with "permissionRecommendation":"approve". It must assert that a broker Deny gives Reject and that a request with no args stays deny-only and is rejected when the broker allows.

The other checks passed:
- Every other #224 point has a test that asserts the outcome.
- T-A8 is not timing-fragile. A StackPanel with the timing assertion removed still fails ("132 of 132 lines were realized"). The timed part is 0.44 s locally and about 0.7 s on the slowest CI runner, against a 5 s bound.
- Both changed existing tests keep their intent.
- The M6 direct construction is legitimate.
- No skips were added.

Six mutants (K1-K6) were all killed with assertions. Advisories: FileEditsOf drops every edit path when one after side has null content (unreachable through SDK JSON), and no UI test covers a multi-part preview budget. Comment: https://github.com/cwoodruff/squad-workbench/pull/236#issuecomment-7876920518

##### 12-20 00:17:25 Kane (test re-review): APPROVE at f9142df
**References:** #236, #181, Parker, Bishop

K1 met: ThePermissionRecommendationNeverDecides goes through SessionEvent.FromJson, asserts that the SDK parsed permissionRecommendation, then asserts broker Deny gives Reject/Denied and that no args with broker Allow gives deny-only Reject/Cancelled. The R1 tests (3, explicit JSON nulls via FromJson) and the R2 tests (real handler, real TranscriptRecorder, capturing writer) assert decision, broker call count, exact titles and journal lines, and SECRET absence. Fail-first in my own detached worktree with a green baseline: Parker's 6 mutants were killed, 11 of 11 runs, each at most 0.3 s. My extra probe (recommendation bypasses deny-only) was killed by the no-args leg. The tests diff only widens the Mcp helper with an optional extraJson parameter, and no assertion was weakened. CI green on all three OSes plus Sonar. Comment: https://github.com/cwoodruff/squad-workbench/pull/236#issuecomment-7877331098

##### 12-20 00:21:01 Bishop (security re-review): APPROVE at f9142df
**References:** #236, #181, #224, Parker, Kane, Lambert

APPROVE at f9142df (Parker revised it, Lambert is locked out). R1 is fixed: HasNullSideField refuses unseen any file edit where a present side has a JSON null path or content. My probes via SessionEvent.FromJson cover the authorized_keys content:null move, the null after path, a creation with a null path, and a deletion with null before content. Each is rejected and the broker is never asked. The control, content "", is still allowed and shown. R2 is fixed: PublishRefusal sets RefusedUnseen, and the recorder writes "Payload: not shown, the request was refused unseen" for the over-ceiling, field-length and null-side refusals, with no payload text. A genuine deny-only mcp request still journals "not sent by the runtime". K1 is covered by ThePermissionRecommendationNeverDecides. Fail-first with Parker's script run against my worktree: all 6 mutants made their named tests fail, exit 1 in 0.4 s or less, no hangs. Nothing regressed since 382e853: the diff touches only ApprovalRequest, CopilotPermissionHandler and TranscriptRecorder, and the gate, ceiling and cut-before-escape code is untouched. CI passes all 11 checks, and the full local dotnet test run had 0 failures. Verdict comment: https://github.com/cwoodruff/squad-workbench/pull/236#issuecomment-7877379083

#### PR #238 (Kane, closes #233): macOS tree kill without SIGSTOP

##### 12-20 00:38:05 Ripley (review): REJECT at 668a146
**References:** #238, #233, #239, Kane, Bishop

PR #238 (Kane, closes #233) was rejected. Comment: https://github.com/cwoodruff/squad-workbench/pull/238#issuecomment-7877607407

Required changes:
1. Add a regression guard. With the macOS branch of ProcessTree.Kill reverted to process.Kill(entireProcessTree: true), ProcessTreeTests passed 2/2 and the Architecture tests passed 174/174. No test turns red when the fix is removed, and the CI repeat-run cannot catch it because the failure is intermittent (main f82be35 was green). Add an IL architecture test using IlReferences, plus a canary, asserting that no type except ProcessTree in the product or test assemblies calls Process.Kill(true). Put the fail-first result in the PR body.
2. Link a filed follow-up issue for the SDK dispose path. The PR body promises one, but none exists.

Holds:
- Evidence: dtrace shows SIGSTOP, then SIGKILL of the orphaned root, then SIGHUP to the group. The launchd perl reproduction confirms it. The launchd loop went from 4/15 failing to 0/15 (about 1% chance if nothing changed).
- Linux and Windows behaviour is unchanged.
- No bound, timeout or test selection changed.
- CI is green, including the macOS repeat-run (20/20, 339s) on 2 attempts.
- The tree-walk test turns red when descendants are skipped.
- #239 is unrelated: it uses FakeSessionRuntime, and the Status check-then-Move(Stopping) race happens before any KillTree.

Architecture: ProcessTree is the right single place. However, the app's main stop path is still exposed. SessionStopper calls runtime.StopAsync, which goes through CopilotRuntimeSession.ShutDownAsync to client DisposeAsync, and only then reaches SystemProcessTable.KillTree. GitHub.Copilot.SDK 1.0.29 references Process.Kill(Boolean) (confirmed from metadata), so every real Copilot stop runs the SIGSTOP tree kill first.

Ripley follow-up: a spec-change to correct the [Certain] note in spec 2.12 that Process.Kill(entireProcessTree: true) works on all three OSes, and the parenthetical in the decisions.md #49 runner contract.

##### 12-20 00:40:29 Bishop (security): REJECT at 668a146
**References:** #238, #233, Kane, Ripley

REJECT. The approach of never sending SIGSTOP is sound and the loop is bounded. Required changes: R1, ProcessTree.Kill no longer refuses a root that is an ancestor of the caller, which .NET refused with "tree containing the calling process". A probe confirmed it SIGKILLs the parent sh, so a journal pid that is launchd or a launcher would take down that ancestor's tree. Restore the refusal and add a named fail-first test. R2, the pid <= 0 refusal has no test. GetProcessById(0) succeeds on macOS, and without the guard the walk would start at kernel_task and launchd. It needs a seam (an injected child lister and signaller) so the guard and the in-walk and SendKill filters get named tests. R3, decisions.md 1a and the threat-model/spec 2.12 assumption name Kill(entireProcessTree: true) as [Certain], and that needs a Ripley amendment. Ruling: the Copilot SDK client dispose SIGHUP hazard is a follow-up issue, not a #238 gap. Fail-first: the self guard mutant failed ThisProcessIsRefused, and the walk-off mutant failed TheAgentAndItsChildAreBothEnded at its 30 s bound.

##### 12-20 01:06:36 Bishop (security re-review): APPROVE at f6e78d8
**References:** #238, #233, #241, #240, Parker, Ripley, Kane

PR #238 (closes #233, macOS tree kill without SIGSTOP). Parker is the successor; Kane is locked out. APPROVE at f6e78d8, on one merge-order condition.

Condition: #238 must not merge until spec-change #241 has merged with the Product Owner's approval. Main's spec 2.12 and the threat-model assumption row still say Process.Kill(entireProcessTree: true) is [Certain] on all three systems. CONTRIBUTING rule 2 lets the spec change only through a PO-approved spec-change PR, and the #224/#181 precedent holds the implementation until the spec merges. Ripley's 1a amendment (7779617a) plus #241 clear R3. If the PO rejects #241, or changes it so it no longer describes this code, this APPROVE lapses and #238 is reviewed again. #238 itself needs no change.

R1 cleared. My probe238 run against the f6e78d8 ProcessTree.cs refused the parent sh, the grandparent (the probe) and launchd, each with "contains this process", and all three survived. At 668a146 the parent was killed.

R2 cleared. ISystem is internal. Kill(Process) hard-wires the private MacSystem.Instance, nothing in src/ calls the seam methods, and internals are visible only to test assemblies. No production injection path exists.

Fail-first: Parker's 18 mutants plus my X1 (launchd stop removed), X2 (launchd checked before root) and X3 (cap raised to int.MaxValue). All 21 made their named tests fail, none hung, each in 0.35 s or less. The pid <= 0 and self mutants ran only through the fake. Unmutated: 36/36 pass. The diff from 668a146 has no regressions. CI is green on all 11 checks.

Advisories (nothing asks for these): a timed-out child is left running, and nothing logs it, when the chain is unreadable; the checklist row Sec04 ..._UsesDotNetApi_NotBareName could be renamed in #241; the pass cap of 1 survives the tests (completeness only).

Comment: https://github.com/cwoodruff/squad-workbench/pull/238#issuecomment-7877976045

##### 12-20 01:07:46 Ripley (re-review): APPROVE at f6e78d8
**References:** #238, #233, #240, #241, Parker, Kane, Bishop

R1 met. TreeKillTests went red for callers put back in Core (SystemProcessTable.KillTree), Copilot.Tests (a closure with a variable argument), App (an async state machine) and FakeAgent (a method group). Each failure named the method.

Reverting ProcessTree's own macOS branch to Kill(true) stays green. This is by design, because ProcessTree is allowlisted. My R1 explicitly accepted it: the hazard needs the launchd topology. The new ISystem seam tests cover KillWithoutStop.

R2 met: #240 is linked.

Discovery finds all 9 sln projects, with spikes excluded. Blinding IsTreeKill turns the canary test red. A missing assembly fails rather than being skipped.

The diff 668a146..f6e78d8 is limited to ProcessTree, the tests, JournalWriter kill-tree mode, and KillAgentOnlyAsync now calling Kill(). Linux and Windows keep the unchanged Kill(true) branch.

Local full suite without Live: 2486 total, 2467 passed, 19 skipped, 0 failed.

CI 50561610255 is green, and repeat-run 50561610231 passed 20/20 on all three OSes (macOS 353 s).

Advisory: discovery requires a csproj named after its folder; reading Workbench.sln would close that.

The spec note is tracked in #241. Comment: https://github.com/cwoodruff/squad-workbench/pull/238#issuecomment-7877992111

### 2026-12-20: Inbox merge: PO decisions (#240 narrowed, PR #244 claim narrowed), amendments to 1f, 1b and 1g, PR review verdicts (#242 to #247)

#### PO decisions

##### 12-20 15:17:17 PO decision: #240 narrowed to the post-claim path; pre-claim and failed-claim abandon moved to #249 (M4)
**By:** coordinator
**References:** #240, #246, #249, #248, bishop, kane, parker

Chris Woodruff (PO), 2026-12-20: "narrow #240 and file the rest as a follow-up".
- Scope: #240 / PR #246 covers only the post-claim stop/dispose path, where the claimed runtime tree is killed via ProcessTree.Kill before the SDK client is disposed.
- Moved: Bishop's R1 on PR #246 (stop-before-claim and failed-claim abandon dispose the SDK before killing our spawned runtimes) is tracked in #249, milestone M4. It no longer blocks #246.
- Still required on #246: Kane's R1. The real-process test never checks the child, so a root-only kill passes it.
- Also filed: #248 (Windows flake in NewSessionTests.ANewerFolderCancels…), placed in M3 following the #237 precedent.

##### 12-20 15:21:16 PO decision: PR #244 narrows its process-walk test claim; AC3 met because no git read is implemented
**By:** coordinator
**References:** #54, #244, kane, bishop, brett

Chris Woodruff (PO), 2026-12-20. Kane rejected the same test three times (beee6ce, 9541330). The PO chose "Narrow the claim".

Rationale: #54's acceptance criterion 3 asks that any git read that IS implemented have a timeout, an output cap and a test. No git read is implemented, so AC3 is met by that fact.

What changes: the static ProcessReach walk stays as a guard, but its test name, summary, the AC3 row in the PR body, and the stated limit must claim only what it proves. The remaining evasions are an accepted residual gap, not an AC3 failure:
- N1 Lazy<T>
- N2 a subclass of a non-sealed Core class
- N3 an object-typed delegate
- N5 IServiceProvider

Kane re-reviews against the narrower claim. Bishop's security approval of the product code at beee6ce stands.

#### Amendments to the M3 design review (2026-12-19)

##### 12-20 12:59:06 Parker: Request to amend decision 1f (#55): ISquadRootResolver.ResolveAsync takes no HealthResult parameter (SEC-13)
**By:** parker
**References:** #55, #54, #50, PR #245, PR #244, ripley, bishop, SEC-08, SEC-13

Proposed amendment to decision 1f (#55), shipped in PR #245. Ripley to confirm. (Accepted by Ripley in the next entry.)

1. Shipped signature: `public interface ISquadRootResolver { Task<SquadRootResolution> ResolveAsync(ProjectInfo project, CancellationToken ct); }`. 1f's `HealthResult? health` parameter is dropped. A public SquadContext interface that names HealthResult fails the SEC-13 isolation scan from #50 (HealthIsolationTests: only Health, the Squad tab view models and the composition root may name health types). Instead, the resolver gets Squad's `resolvedTeamRoot` and `resolvedSquadDir` through an internal `ISquadTeamRootSource`, implemented only by a nested adapter behind `SquadHealthRunner.TeamRootSourceFor(ISquadHealthRunner)`. That adapter returns a string tuple. #54 (PR #244) uses the same pattern for the state backend (`ISquadStateBackendSource`, `SquadHealthRunner.StateBackendSourceFor`).

2. `SquadRootResolution` ships as a closed record hierarchy `Local(SquadRoot Root)` | `Linked(SquadRoot? Followed, string Explanation)`, as 1f describes.

3. Documents: `LinkedTeamDocumentProvider` wraps #53's provider. For a ProjectLocal root of a linked team it returns `SquadDocumentResult.LinkedTeam(Explanation)` and reads nothing. LinkedFollowed roots pass through. After #244 and #245 both merge, the composition is LinkedTeamDocumentProvider(BackendAwareDocumentProvider(SquadDocumentProvider)).

4. Without Squad health, a `teamRoot` in the project's config.json marks the team as linked, but its path is never resolved by the app (spec 2.14: no copy of Squad's resolver). So the team is not followed even with the setting on, and the explanation says the Squad CLI is needed.

Everything else in 1f stands. The setting is read only from the user settings store (FollowExternalSquadState); nothing in the repository is consulted. Risk 9 refusals are implemented: disk root, home, ancestor of home, plus a missing folder and a squad dir that is not a plain path below the team root.

##### 12-20 13:11:59 Ripley: Decision 1f amended for #55: ISquadRootResolver.ResolveAsync(ProjectInfo, CancellationToken) takes no HealthResult; team-root paths come through internal ISquadTeamRootSource (accepted)
**By:** ripley
**References:** #55, #54, #50, #56, PR #245, PR #244, parker, bishop, kane, lambert, SEC-08, SEC-12, SEC-13

Ruling on Parker's request (PR #245, #55): ACCEPTED.

Amended 1f, #55 bullet:
- `public interface ISquadRootResolver { Task<SquadRootResolution> ResolveAsync(ProjectInfo project, CancellationToken ct); }`. The `HealthResult? health` parameter is dropped.
- The resolver gets Squad's `resolvedTeamRoot` and `resolvedSquadDir` through `internal interface ISquadTeamRootSource`. Its only product implementation is the nested adapter behind `SquadHealthRunner.TeamRootSourceFor(ISquadHealthRunner)`. Only those two strings leave the health namespace, as untrusted hints (SEC-08); no message, check or other metadata does (SEC-13).
- `SquadRootResolution` = `Local(SquadRoot Root)` | `Linked(SquadRoot? Followed, string Explanation)`, unchanged. The setting is still read only from the user settings store (`FollowExternalSquadState`). With the setting off, documents return `LinkedTeam` with an explanation that names the setting.
- Without Squad health, a `teamRoot` in config.json marks the team as linked but is never resolved by the app (spec 2.14: no copy of Squad's resolver). The team is not followed even with the setting on, and the explanation says the Squad CLI is needed.

Why:
- The original 1f signature cannot pass the SEC-13 isolation test from #50. SEC-13 is the binding constraint, so the sketch yields.
- The same pattern is already used for the state backend in #54 (`ISquadStateBackendSource`, `SquadHealthRunner.StateBackendSourceFor`, PR #244). One way across the health boundary is easier to review and to scan.
- The health runner coalesces and caches runs per project, so the tab's own health call and the resolver's call share one run.

Conditions (these bind #245 and #56):
1. Risk 13 still holds: `ResolveAsync` can now start a `squad health` run, so neither `ISquadRootResolver` nor `ISquadDocumentProvider` may be called on the session-start path. When #56 adds consumers, the risk 13 scan must cover both interfaces (with Bishop's #244 advisory A3).
2. Risk 9 refusals apply to the health-supplied paths exactly as to `teamRoot`: disk root, home, ancestor of home, a missing folder, and a squad dir that is not a plain path below the team root. Each needs a named test (already in #245; reviewers confirm).
3. The resolved paths are never logged unredacted (SEC-12 and risk 12). They are not echoed into `Explanation` beyond what risk 9's refusal copy needs.
4. Merge order: whichever of #244 and #245 merges second rebases the composition root to `LinkedTeamDocumentProvider(BackendAwareDocumentProvider(SquadDocumentProvider))`. As of beee6ce, #244's `BackendAwareDocumentProvider` takes the local provider twice (provider and `ISquadDocumentRequestCheck`). Under a linked team, a project-local root still gets `LinkedTeam` before any backend label.

Everything else in 1f stands.

##### 12-20 15:20:14 Ripley: Decisions 1b and 1g amended for #56 (PR #247): SquadRoot.ForLocalProject is public as an interim contract; the Squad tab builds its local root with it until #55 merges, then moves to ISquadRootResolver (follow-up #250)
**By:** ripley
**References:** #56, #55, #250, PR #247, PR #245, PR #244, parker, lambert, bishop, kane, SEC-07, SEC-08

Ruling on Parker's Core review R1 of PR #247 (#56): ACCEPTED as an amendment. #247 needs no code change for this point.

Amendment to 1b:
- `public static SquadRoot SquadRoot.ForLocalProject(ProjectInfo)`, changed from internal, as an INTERIM public contract.
- Why it is safe:
  - `SquadRoot` is already a public positional record, so any caller can already build any root. The factory is strictly narrower: it gives the realpath of the marker folder with `Source = ProjectLocal`, and it cannot claim `LinkedFollowed`.
  - Confinement does not depend on who builds the root. `ConfinedFile` realpath-checks every read against `AcceptedRoot` (SEC-07). The document provider reads the roster itself with an exact id match (1d as amended).
  - Once #245 lands, `LinkedTeamDocumentProvider` checks every `ProjectLocal` root through the resolver, so a stale caller still gets `LinkedTeam`.

Amendment to 1g:
- Until #55 merges, #56 builds its root with `SquadRoot.ForLocalProject` and does not consume `ISquadRootResolver`.
- After #55 merges, #56 consumes `ISquadRootResolver` as 1g originally said (follow-up #250).
- Why: #56's issue depends on #50 to #53 and #33, not on #55. Blocking the tab on #55 would serialize two independent critical-path items. Every alternative adds public surface or copies Core's realpath logic into the App.

Follow-up, tracked in issue #250 (M3, labelled squad:lambert; blocked by #55):
1. Lambert: `SquadTabViewModel` takes `ISquadRootResolver`. `LoadAsync` (never `DetectAsync`, risk 13) calls `ResolveAsync(project, ct)` and handles each result:
   - `Local(root)`: read as today.
   - `Linked(followed)`: use the followed root for the roster, config, documents and health.
   - `Linked(null, explanation)`: show the explanation at the tab level, and do not present the project's own roster and config as the team's.
   - Each outcome needs a test.
2. Parker: `ForLocalProject` returns to internal, with a test pinning that it is not public.
3. Whichever of #244, #245 and #247 merges after the others: `TheAppHostBuildsTheSquadTabFromCoresReaders` asserts the registered outer provider type, or only that the provider resolves.
4. #250 must close before M3 closes. The interim public factory must not ship in v0.1.0 as a lasting contract. Ripley checks this at the M3 milestone review.

Interim behaviour, accepted for M3 until #250:
- With a linked team, the tab's documents show `LinkedTeam` (after #245).
- The roster and config come from the project's own `.squad/`, which is inside the project, so nothing outside it is read (SEC-08 holds). The display may not be the linked team's; #250 fixes that.

Precedent: a public Core contract change still needs an amendment before merge (as on #234/1d). The amendment is recorded here.

#### PR #242 (Kane, closes #237): read the fake's pid file with FileShare.ReadWrite

##### 12-20 12:40:55 Ripley (review): APPROVE at d7227c2
**By:** ripley
**References:** #242, #237, kane

PR #242 (Kane, closes #237), changing test code only. It replaces WaitForFileAsync with WaitForLineAsync, which reads with FileShare.ReadWrite|Delete, polls every 50 ms within ProcessTestTree.Bound until a whole line arrives, and reuses that text for the pid parse.

Cause: the fake writes with File.WriteAllText (FileShare.Read), and the old File.ReadAllText conflicts with that open write handle on Windows. The fix matches the cause.

Fix the work, not the check: no timeout or poll interval changed, nothing is skipped, and nothing catches IOException. The assertion is stricter: it now requires a whole line, where before it only checked that the file existed.

The test still proves AC 3, because everything after the pid parse is unchanged. No product code changed. CI is green on all OSes. Evidence run 50625148517: the old code failed 1/30 on Windows with the exact IOException from #237, and the fix failed 0/30.

Comment: https://github.com/cwoodruff/squad-workbench/pull/242#issuecomment-7886869161

#### PR #243 (Brett, closes #235): integrity harness server start and retry

##### 12-20 13:14:30 Bishop (security): REJECT at ba33694
**By:** Bishop
**References:** #243, #235, Brett, #213, #215

PR #243 (#235, integrity harness server start and retry, Brett) is a REJECT at ba33694 under the #213 security-path rule, because it touches process spawning. Review comment: https://github.com/cwoodruff/squad-workbench/pull/243#issuecomment-7887351776

R1: the readiness token comparison in probe_server has no named test. With the comparison changed to `true`, a wrong-token listener is taken as ready in 0 s, and the PR's negative control still passes.

R2: the start deadline has no named test. With the deadline changed to `if false`, a server that reports no port, or answers with the wrong token, hangs the harness. The negative control still passes. A test is required that has its own time bound and a short SERVER_START_TIMEOUT.

R3: the unreadable-port branch survives its mutant. It needs either a named test or a justification in the self-check table, as in the #215 R2 precedent.

Verified as sound:
- WBRT020, the control and the stalled-download case still fail closed, with the reason, when the server cannot start.
- The retry cannot skip a case.
- The kill -0 exit guard is caught by the negative control in 8 s, so it fails rather than hangs.
- Processes are signalled by PID only, never by name, and the EXIT trap covers the readiness loop.
- The server is loopback only, with no proxy.
- Only one file changed. There are no workflow or secret changes.
- CI run 50625188291 is green.

Advisory: on Windows, a python launcher shim may mean that kill stops only the shim. This predates the PR.

##### 12-20 13:18:17 Kane (test review): APPROVE at ba33694
**By:** Kane
**References:** #243, #235, Brett

Script-only change to scripts/test-copilot-runtime-integrity.sh (closes #235). No check was loosened. WBRT020, WBRT022 and every expect_fail/check are unchanged, and a failed start still runs fail and exits 1. The retry wraps only the harness's own Python server start, which runs before the build. The build under test runs once per case and is never retried, so the retry cannot hide a product failure. Readiness is checked with a token that is new on each start (wrong token rejected, right token accepted). Mutations in my detached worktree: the negative control kills K1-K5 and K8. K6 (probe ignores the token) and K7 (the archive case's fail line removed) survive the in-harness control; both are advisories, because nothing in #235 asks for those checks. Local full harness, Prefetched: 134 passed, 0 failed. Cause confirmed: the old failure came 13.56 s after the previous check, which is the old 10 s loop running out. CI is all green and the PR is MERGEABLE/CLEAN. All 4 windows-latest attempts: 236 passed, 0 failed, 0 retries. Comment: https://github.com/cwoodruff/squad-workbench/pull/243#issuecomment-7887407798

##### 12-20 15:18:04 Ripley (test re-review): APPROVE at bde9a49
**By:** Ripley
**References:** #243, #235, kane, bishop, brett

Test re-review of PR #243 (closes #235) at bde9a49, after Kane's revision for Bishop's REJECT (R1 to R3). Verdict: APPROVE.

Fail-first in my own detached worktree and bed (not Kane's), run outside the sandbox for loopback binding:
- Baseline: 7/7 pass.
- M1, token check off (R1): the wrong-token control fails.
- M2, deadline off (R2): the wrong-token, no-port and no-answer controls each fail at their outer limit with "stopped". No hang.
- M3, port regex off (R3): the bad-port control fails.
- M5, Python mode gate off: the modes-gated control fails.
- No servers were left running after any run.

Other checks:
- No real case is weakened. A failed start still calls fail and the run exits 1.
- The WBRT020 and WBRT022 cases are unchanged, and the timeouts are fixed at the top level.
- The fault modes need SERVER_CONTROL=1, which is set only in run_server_control's subshell. WB_SERVER_CONTROL is always passed explicitly, and serve_download allows only serve and stall.
- Cleanup signals only $SERVER_PID.
- CI run 50631306817 is all green at bde9a49. On windows-latest runtime-integrity, 241 passed, 0 failed, and all 6 controls passed.

Advisory: the KILL fallback skips the EXIT trap, so a control that ignores TERM could orphan its Python child. No mutant reached that path. Comment: https://github.com/cwoodruff/squad-workbench/pull/243#issuecomment-7889204251

##### 12-20 15:21:18 Bishop (security re-review): APPROVE at bde9a49
**By:** Bishop
**References:** PR #243, #235, Kane, Brett

R1 (token check), R2 (start deadline) and R3 (unreadable port) from the ba33694 rejection are closed. Re-ran all 7 of Kane's mutants plus 2 of my own (deadline and bad-port branches skip stop_server) outside the sandbox, each with an outer timeout. Every mutant failed a named control within its limit. None hung, and no server was left. R1 failed in 0 s, R2 at 30/20/30 s (the control's limit), R3 at 8 s. Inherited WB_SERVER_CONTROL=1 and SERVER_CONTROL=1, and overrides of the attempts and timeout, are ignored. All four fault modes were refused by both the Python gate and serve_download. Kills go by PID only, with no name-based kills. The control subshell's EXIT trap stops its own server on TERM. Only one file changed (scripts/test-copilot-runtime-integrity.sh), with no workflow and no secrets. Fail-closed still holds: a failed start fails the case with its reason, and WBRT020 and WBRT022 are unchanged. CI is green. Verdict comment: https://github.com/cwoodruff/squad-workbench/pull/243#issuecomment-7889255279

#### PR #244 (Parker, #54): backend-aware document provider

##### 12-20 12:50:58 Kane (test review): REJECT at fa5a08f
**By:** Kane
**References:** #244, #54, parker

One required change. TheGitReadIsNotImplementedSoTheProviderStartsNoProcess scans only the IL of BackendAwareDocumentProvider and its nested types. A probe sibling class in SquadContext that runs `git show squad-state:.squad/decisions.md` from ReadAsync passed all 38 tests in the class, this guard included. The test's name and summary ("starts no process at all") are also false today, because every decisions or history read runs `squad health --json` through ISquadStateBackendSource, by design. Fix (a): make the guard a transitive scan over reachable Workbench.Core types, with the health backend source as the one named exception, so the probe fails it. Fix (b): narrow the name, summary and PR AC 3 row to "references no process API directly". Everything else passes. The orphan fixture goes through AddWorkbenchCore and the real health runner, and the stale text is absent. The changed AddWorkbenchCore test keeps its intent. The caller-cancellation rework is legitimate. No timing assertions. Mutants G1, G2, G5, G10, G12 and the direct-Process positive control K1 were all killed in my detached worktree. CI is green. Comment: https://github.com/cwoodruff/squad-workbench/pull/244#issuecomment-7887012035

##### 12-20 12:51:55 Bishop (security): REJECT at fa5a08f
**By:** Bishop
**References:** #54, PR #244, Parker, decision 1d, decision 1f, risk 8, risk 10, SEC-11, SEC-13

R1 (required): BackendAwareDocumentProvider.IsMutableState treats any History request with a non-empty MemberId as well formed. Under a non-local backend it returns StoredOnBackend without #53's roster-membership and plain-segment checks. Probe: HistoryOf("../../.ssh"), HistoryOf("not-on-roster") and HistoryOf("a/b") under orphan each return StoredOnBackend("orphan"); under local they return Refused(NotOnRoster). This breaks decision 1d as amended (a member is accepted only when it is an exact roster Id) and risk 8 (traversal ids refused), and contradicts the PR body's claim that malformed history requests are still refused. No file is opened, but each such request also starts a `squad health` run. To clear R1: validate before labelling, or route the request to the local refusal. Add a named test for ../../.ssh and a not-on-roster id under a non-local backend, asserting Refused, and show it fails first.

Holding: there is no stale-as-current path. The local fallback matches decision 1f and Squad 2.0 health.js, which reports local when no backend is configured and unknown when resolution fails; unknown maps to unrecognized and is hidden. SEC-11: only fixed strings reach the result. SEC-13: only the backend name crosses. Cancellation and disposal are correct. Risk 10: no git read. Parker's 12 mutants each made their named tests fail in 0.28 s or less, with none hanging. CI passes 11/11.

Advisories: A1, the config fallback labels Squad's aliases (worktree, git-notes, external) as unrecognized; this fails closed. A2, a health name that fails SEC-11 is treated as none; Squad 2.0 cannot emit one. A3, when #56 adds consumers, extend the risk 13 isolation scan to ISquadDocumentProvider consumers.

##### 12-20 13:13:36 Bishop (security re-review): APPROVE at beee6ce
**By:** Bishop
**References:** PR #244, #54, #53, Ripley, Kane

R1 cleared. The backend-aware provider runs #53's own pre-open checks (ISquadDocumentRequestCheck -> SquadDocumentProvider.ResolveAsync) before it asks for the backend, so traversal ids, off-roster ids and wrong-case ids get #53's refusals under every backend, and no squad health run starts (source.Calls == 0 and cli.Calls empty are asserted). ReadAsync and CheckAsync share the one private ResolveAsync, so they cannot drift (mutant X2: every #53 test still passed). No new path: CheckAsync opens no document; under a non-local backend a valid request never calls the local provider; BackendOfAsync and StoredOn are unchanged, so an unknown backend still fails closed. Fail-first: 7 mutants (X1-X7) each made named tests fail in 1.0 s or less, and the rebuilt baseline passed. CI passed all 11 checks. Advisory, not required: the never-reads test counts calls to the local provider, not file opens. Comment: https://github.com/cwoodruff/squad-workbench/pull/244#issuecomment-7887338858

##### 12-20 13:17:51 Kane (test re-review): REJECT at beee6ce
**By:** Kane
**References:** #244, #54, Ripley, Parker, Bishop

REJECT at beee6ce (Ripley's revision). ProcessReach kills K2 (sibling git helper called from ReadAsync), a lambda, a static local function and a static helper in another Core namespace. Walk self-checks are live (reach-nothing and no-interface-following both fail), and the R1 tests are real (check skipped, or backend asked first: 13 failed). CI is green on all 11 checks.

Two mutants survive:
(V4) A Func<string,int> injected from AddWorkbenchCore, whose lambda in WorkbenchCoreServiceCollectionExtensions runs git, called from ReadAsync: 0 failed. That contradicts the test name and its "injected reader counts" summary. The lambda body is Core code, so this is not the stated reflection or non-Core limit.
(V5) git added inside SquadHealthRunner.StateBackendSource: 0 failed. The exemption covers the whole type, so it can widen silently.

Required: walk what the composition root passes to the provider (or pin the constructor to Core interfaces), and make the health exemption cover the edge (only ISquadHealthRunner.RunAsync), not the type. The static limit is acceptable against #54 and risk 10 once both are closed. Comment: https://github.com/cwoodruff/squad-workbench/pull/244#issuecomment-7887400872. Harness: /private/tmp/claude-501/s/287953131582/scratchpad/k244r/mut.py.

##### 12-20 15:19:58 Kane (test re-review): REJECT at 9541330
**By:** kane
**References:** #244, #54, brett, bishop, ripley, parker

My beee6ce survivors are now killed: V4 (a Func from AddWorkbenchCore) and V5 (git inside StateBackendSource) each fail only the walk test. Brett's guard mutants also hold in my worktree (W1-W7, V4b, V6 killed), and CI is green with all 11 checks.

New evasions, each running git on SquadDocumentProvider's construction path, the same place as V4b:
- N2 survives (0 failed). SquadDocumentProvider takes a non-abstract Core class BranchProbe with a virtual Read(). AddWorkbenchCore passes GitBranchProbe, a Core subclass whose override runs git. ProcessReach follows implementations only for interfaces and abstract types, and the delegate scan ignores non-delegates. Every type involved is in Core, so the stated limit doesn't cover it, and the claim "every Core type the provider can reach" is false.
- N3 survives (0 failed). SquadDocumentProvider takes an object parameter, and AddWorkbenchCore passes a Func that runs git. This contradicts the summary and AC 3 row claim that no Core code outside the walk may pass a delegate into reached code.
- N1 (a Lazy<int> wrapping a git lambda) and N5 (an IServiceProvider that resolves a Func registered in AddWorkbenchCore) also survive. Lazy<int> and IServiceProvider are non-Core types, so these match the letter of the stated limit, but the code they run is a Core lambda.
- N4 (a static delegate field set by the composition root) is killed.

Required (either one):
(a) Close the gaps: apply the Core-interface-only pin to every reached type that code outside the walk constructs, or flag any call from outside the walk to a reached member whose arguments are not Core interfaces; and reach the Core subclasses of every reached unsealed class.
(b) Narrow the test name, summary, AC 3 row and stated limit to what is proven, with a separate decision that the remaining gap is acceptable for AC 3.

Harness: /private/tmp/claude-501/s/287953131582/scratchpad/k244r2/mut.py. Results are in results1.txt and results2.txt in the same folder. Comment: https://github.com/cwoodruff/squad-workbench/pull/244#issuecomment-7889234308

##### 12-20 15:41:37 Kane (test re-review): APPROVE at 6454f01
**By:** kane
**References:** #54, #244, bishop, kane

Under the PO decision "PR #244 narrows its process-walk test claim":
(1) The renamed test NoReachedCoreTypeReferencesAProcessApiExceptThePinnedHealthEdge, its summary, the ProcessReach remarks and the AC 3 row each claim what ProcessReach.From proves: reach, process-API detection, the single pinned RunAsync edge, the provider's interface pin and the declared-delegate scan. None claims more. The residual gap is stated by kind: N1 Lazy<T>, N2 a non-sealed Core subclass, N3 object, N5 IServiceProvider, plus reflection and non-Core DI types.
(2) The only changes since 9541330 are the test name, its summary and the added remarks. Assertions and walk code are unchanged. Spot-checks at 6454f01: V4 and V5 are still killed (only the renamed test fails), N2 survives as stated, and BASE has 0 failures out of 151.
(3) CI at 6454f01: all 11 checks pass.
Advisory: the Definition of done row still cites 9541330 results.
Comment: https://github.com/cwoodruff/squad-workbench/pull/244#issuecomment-7889569382

#### PR #245 (Parker, #55): Squad root resolver and linked teams

##### 12-20 13:13:52 Kane (test review): REJECT at 71d51ac
**By:** Kane
**References:** #245, #55, Parker

Blocker K1: WithTheSettingOffNoFileOutsideTheProjectIsOpened records only opens made through ConfinedFile.UseBeforeOpen. Probe: I added `_ = File.ReadAllText(Path.Combine(teamReal, ".squad", "decisions.md"));` before `if (!Follow())` in SquadRootResolver.ResolveAsync, and the AC 1 test still passed. So AC 1 ("no file outside the project is opened, proven by test") isn't proven for reads that bypass ConfinedFile, such as File.*, or ProjectFile/RegularFile.OpenForRead on the team root. Required: an AC 1 test that fails on that probe, either with an OS-level open trap on the team files or a structural scan of the resolver and decorator. Checked and fine: NoFileInTheRepositoryCanTurnTheSettingOn (killed by L1 and by probe K3), the A2 test (L11 makes it throw ArgumentException), the changed AddWorkbenchCore contract test, the reworked cancellation test (L13), and the deleted IsPathFullyQualified guard, which was redundant because RealPath.Resolve:28 makes the same check. No timing assertions. Fail-first re-run on L1, L6, L11, L13 and L16 matches the PR's table. Comment: https://github.com/cwoodruff/squad-workbench/pull/245#issuecomment-7887338869

##### 12-20 13:15:07 Bishop (security): REJECT at 71d51ac
**By:** bishop
**References:** #245, #55, #244, parker, ripley, SEC-08, SEC-13, risk 9

REJECT at 71d51ac. Full review: https://github.com/cwoodruff/squad-workbench/pull/245#issuecomment-7887359646

R1 (blocking): risk 9 and Ripley's 1f amendment condition 2 are not met. `IsTooBroad` compares path strings. On macOS, `/System/Volumes/Data/Users` is a firmlink alias of `/Users` (same inode), and `RealPath` does not resolve firmlinks. A probe through the real resolver with the setting on followed three hints: `/System/Volumes/Data/Users` (an ancestor of home), `/System/Volumes/Data`, and `/System/Volumes/Data` + `$HOME` (home itself). A repository can steer this: Squad's `path.resolve(projectRoot, config.teamRoot)` passes an absolute `teamRoot` through, and health reports it as `resolvedTeamRoot`. The ancestor case needs no username.

On Windows the same string comparison fails for `\\?\`, `\\localhost\C$`, 8.3 short names and trailing-dot forms. That is latent in M3, because Squad is Unavailable on Windows.

To clear R1: compare file identity (dev+ino, or volume serial + file ID) of the candidate root against home, each ancestor of home, and the volume root. Add a named fail-first test with the firmlink hints.

Held:
- The setting comes from the user store only, and an unreadable setting counts as off.
- With the setting off nothing outside the project is opened. The config `teamRoot` is never resolved.
- TOCTOU is covered by `ConfinedFile`.
- The A2 fix works.
- SEC-11/12: explanations are fixed text and nothing is logged.
- SEC-13 isolation is intact.
- Cancellation and disposal fail closed.
- Risk 13 holds: nothing on the session-start path consumes the resolver or the document provider.
- The 1f amendment (no `HealthResult` parameter) is security-sound.
- Fail-first spot check: with the home clause off, its test failed 2/2. CI is green.

Advisories:
- A1: with the setting off, the resolver still lstats the hint path. On Windows that opens a reparse handle, so a UNC hint would make an SMB connection. Address before M5.
- A2: a relative or empty HOME skips the home guard instead of failing closed.

Merge order with #244: keep `LinkedTeamDocumentProvider` outermost, wrapping `BackendAware` around `SquadDocumentProvider`, and re-run both PRs' suites on the composed registration.

##### 12-20 15:18:41 Kane (test re-review): REJECT at 1d310c6
**By:** kane
**References:** #245, #55, #244, ripley, brett

FileOpenReach kills K1 (File.ReadAllText) and K2 (RegularFile). It has both #244 ProcessReach holes, which Brett closed in #244 at 9541330, and neither fix is ported here.

Five survivors, 0 failed in SquadRootResolverTests for each:
- Hole (a): Va1, a file read in AddWorkbenchCore's followExternal lambda. Va2, an identityOf lambda from DI that reads the path it is given, called before the setting check.
- Hole (b): Vb1, a read inside FileIdentity.Of, called before Follow(). Vb2, a read inside SquadHealthRunner.TeamRootSource. Vb3, a new unconfined ConfinedFile.ReadAnyText, called from the resolver.

Passing:
- Firmlink tests run on macOS CI (job 156229342772). Only Windows skips them.
- Fail-first rows reproduce: identity-skip 10, home loop 6, volume 2, walk detection 1.
- Nothing depends on timing, and CI is green.

Required:
1. Port 9541330's delegate guard: the start types take only Core interfaces, and code outside the walk may not pass a delegate into reached code. Add fixture tests.
2. Replace the whole-type Allowed exemptions with pinned member edges, returned and asserted.

Review comment: https://github.com/cwoodruff/squad-workbench/pull/245#issuecomment-7889214900

##### 12-20 15:19:38 Bishop (security re-review): REJECT at 1d310c6
**By:** Bishop
**References:** PR #245, #55, Ripley, Parker, Kane

The previous R1 (macOS firmlinks) is cleared. FileIdentity refuses all three Data-volume hints through the real resolver. The string-only (71d51ac) mutant fails 10 PR tests, including all 3 firmlink rows.

R1 (new: time-of-check-to-time-of-use, which I missed at 71d51ac): IsTooBroad runs only in ResolveAsync. The followed SquadRoot is then held by the caller. LinkedTeamDocumentProvider passes LinkedFollowed roots straight through, and ConfinedFile.ReadAsync re-resolves acceptedRoot, measuring confinement against the new target. My probe: resolve to Followed, swap the team folder for a link to home, then read Decisions through LinkedTeamDocumentProvider(SquadDocumentProvider) with the held root. The result was Found HOME-SECRET (home's .squad/decisions.md), while a fresh resolve refused it as TooBroad. Required: check the followed root again when it is read, either by comparing its real path or by pinning its FileIdentity, plus a named swap test that fails with the check removed.

R2: these fail-closed branches have no working named test:
(a) Parent identity unreadable. The mutant survives: the "parent" row blinds _base, which is also an ancestor of the test home, so the home walk refuses first.
(b) Parent identity equal to the candidate. The mutant survives. It is reachable on Linux through a bind mount.
(c) FileIdentity.Of returning null on failure. With both Unix guards off the mutant survives every PR test, and only my probe caught it. The Windows invalid-handle and GetFileInformationByHandleEx branches are untested too.

Rulings:
- The untested Windows trailing space, UNC and 8.3 forms are acceptable for M3, because Squad is Unavailable on Windows. They should be a condition of M5.
- The Windows identity read happens only after the setting check, so the earlier advisory is not worse.
- FileIdentity opens nothing beyond stat and statfs, or CreateFileW with FILE_READ_ATTRIBUTES.
- Explanations are path-free constants. Risk 13 and SEC-12 are unchanged.
- CI is green on 11/11 checks.

Advisory: the FileOpenReach exemption is by name.

#### PR #246 (Parker, closes #240): kill the claimed runtime tree before the SDK client is disposed

##### 12-20 13:34:11 Bishop (security): REJECT at 3e09ff6e161c33450aaa3319519ce6588df48076
**By:** Bishop
**References:** #246, #240, #238, #187, Parker, Ripley

PR #246 (Parker, closes #240), head 3e09ff6. REJECT. Review: https://github.com/cwoodruff/squad-workbench/pull/246#issuecomment-7887637584

R1 (required, a known gap against #240): before the claim, a stop (cancellation, which StartAndClaimAsync documents as "how Stop works before the claim") or a failed claim goes AbandonAsync -> ShutDownAsync with _claimed empty. The SDK client is disposed (Process.Kill(entireProcessTree: true): SIGSTOP, then root-first SIGKILL on macOS) while the runtime tree is still alive, and the #187 sweep runs only after that. Every failed claim takes this path after the runtime has spawned and been seen: more than one owned runtime, an owned runtime next to one with an unreadable parent, and a late spawn at the deadline. Probe (a fake world where the turn spawns two owned runtimes, asserting kill before dispose) fails: log "...snapshot,dispose,snapshot,kill 10,kill 11". The PR discloses this as residual risk; under the standard, a disclosed gap is still a gap. To clear it: before abandon(), kill the new, owned, verified processes through IProcessTable.KillTree, keep the settle and sweep after the dispose, and add a named test shown to fail first on the failed-claim and stop-before-claim paths. Narrowing #240's scope instead would be Ripley's and the PO's call. (Superseded by the PO decision above: moved to #249.)

Sound: identity is captured at the claim, and KillTree checks IsAlive(record) by start time before it signals (K4). Self, ancestor and pid<=0 refusals are unchanged through ProcessTree.Kill. TreeKillTests is unchanged, 11/11. On the post-claim path the kill runs before the dispose on Stop and on Dispose (K1, K2). A failed kill is logged (2418, pid and exception type only) and the dispose still runs (K3). SessionStopper then kills its own records and confirms them gone. Nothing is killed by name. Fail-first, rerun in my own worktree: K1 failed 4 tests in 17.2 s, K2 3 in 17.2 s, K3 1 in 12.2 s, K4 1 in 12.1 s; none hung. Unmutated: FirstTurnClaimTests 30 total, 0 failed, 1 skipped (off-macOS).

##### 12-20 13:36:35 Kane (test review): REJECT at 3e09ff6
**By:** Kane
**References:** #246, #240, Parker

REJECT. R1: StoppingAClaimedRealRuntimeEndsItAndItsChildBeforeTheSdkClientIsDisposed never checks the child. The claim completes before RealRuntimeProcess.StartAsync reads the agent's child line, so _child is 0 at dispose (instrumented: 5 of 5 runs, child=0), and WaitGone checks only the root. A root-only-kill mutant (P1) passes the real test. Fix: gate the snapshot on the child being reported, assert the child is running before StopAsync, and show that root-only kill fails. Fine: fake-table ordering (K1, K2, P2, P3 killed), the Windows skip (off-macOS sessions are refused, WB-036), timing (event-based), the reused-id test (K4 killed), and TreeKillTests 11/11 unchanged. Advisory: align WaitGone's 5 s with AssertGone's 10 s. The Windows NewSessionTests.ANewerFolderCancels... failure is unrelated, first seen in the last 60 CI runs, and needs a flake issue. Review: https://github.com/cwoodruff/squad-workbench/pull/246#issuecomment-7887673408

##### 12-20 15:55:59 Kane (test re-review): APPROVE at 5619d3e
**By:** Kane
**References:** #246, #240, #249, brett, parker

R1 fixed (test-only, Brett revised). The real-process test now gates the claim on SnapshotOnceTheChildIsReported, asserts the child is running before StopAsync, and WaitGone/AssertGone require both root and child gone. WaitGone is 10 s, and cleanup uses ProcessTree.Kill. My mutation script in a detached worktree: P1 (root-only kill) now fails the real-process test in 22.1 s (bounded, no hang). K1, K2, K3, K4, P2 and P3 are each killed, matching Brett's table. No survivor in the class; K3/K4/P2/P3 are pinned by fake-table tests, so there is no gap in the post-claim stop/dispose path of #240 as narrowed (the pre-claim and failed-claim paths are #249). CI is green (CI attempt 2, the #235 Windows flake rerun). Comment: https://github.com/cwoodruff/squad-workbench/pull/246#issuecomment-7889791540

##### 12-20 15:59:27 Bishop (security re-review): APPROVE at 5619d3e
**By:** Bishop
**References:** #246, #240, #249, #233, decision 1a (amended), Kane, Brett

Scope: #240 as the PO narrowed it, the post-claim stop and dispose path. The pre-claim and failed-claim paths (my R1 at 3e09ff6) moved to #249 and do not block this PR.

1. Ordering. ShutDownAsync calls EndClaimedTree synchronously, before agent.DisposeAsync. Both StopAsync and DisposeAsync go through it. The session is exposed only after OpenAsync completes, so a caller's stop always finds _claimed set. The fake-world tests prove the order from the log. The real-process test proves the real table ends the child as well as the root. A root-only kill on the real table (P1) fails 4 tests in 22.2 s, the real-process test among them, and does not hang. Kane R1 is closed.
2. Fail-first, in my own detached worktree. Baseline: 30 total, 0 failed, 1 skipped (Windows-only). K1, K2, K3, K4, P1, P2 and P3 each failed a named test, and so did my B1 (no try/catch) and B2 (the stop path skips the pre-kill). Two of my mutants survived, and both are equivalent: B3 (stop at the first failure) because the claim returns exactly one pid, and B4 (no clear) because EndClaimedTree runs only inside the _host exchange. No run hung, and no process was left running.
3. Decision 1a (amended): the diff adds no Process.Kill call. Kills go through IProcessTable.KillTree and ProcessTree.Kill, and the test cleanup now uses ProcessTree.Kill. The only Kill(entireProcessTree: true) left is ProcessTree's non-macOS branch. Nothing kills by name.
4. The PR body states the narrowed scope and the move to #249 accurately, and they match #249. CI is green on all 11 checks.
No advisories. Verdict comment: https://github.com/cwoodruff/squad-workbench/pull/246#issuecomment-7889843138

#### PR #247 (Lambert, closes #56): Squad tab

##### 12-20 15:18:53 Parker (Core review): REJECT at 5a2ccae964925581b8520d8f06971f3a047991d0
**By:** parker
**References:** #247, #56, #55, #54, #53, #244, #245, lambert, ripley, kane, bishop, decision 1b, decision 1g, decision 1f amendment

PR #247 (Lambert, closes #56, Squad tab). Core-facing review only, at 5a2ccae. REJECT.

Required:
R1. `SquadRoot.ForLocalProject` went from internal to public, and the tab gets its root from that static factory. Decision 1b fixes the factory as internal, and decision 1g says #56 gets its root from ISquadRootResolver. Neither decision has been amended. Precedent: Bishop R1 on #234, cleared by an amendment to 1d. To clear R1, Ripley amends 1b and 1g. No code change is needed.

What I recommend the amendment says (I own SquadRoot.cs):
(1) A public ForLocalProject is the right interim contract and does not get around #53's confinement. SquadRoot is already a public positional record, so any caller can already build any root. ConfinedFile enforces AcceptedRoot inside the readers, and the provider reads the roster itself. The factory only ever returns the realpath of the marker folder with Source ProjectLocal. Once #245 lands, LinkedTeamDocumentProvider checks every ProjectLocal root through the resolver.
(2) The alternatives are worse. Waiting for #55 blocks on something #56 does not depend on. A factory on the provider side adds public surface for nothing. Building the root in the App would copy Core's realpath logic.
(3) Once #55 merges, the tab switches to ISquadRootResolver.ResolveAsync(project, ct), called in LoadAsync and never in DetectAsync (risk 13). ForLocalProject then goes back to internal; its only other caller is #245's SquadRootResolver, which is in Core.

Checked, no finding: NoticeFor handles every SquadDocumentResult case (Found whole, truncated and empty; Absent; Refused; StoredOnBackend; LinkedTeam) and has a fixed failure notice. The roster, config and document readers come from DI with one shared root. Health runs on root.ProjectDirectory, which is the same cache key the resolver will use. Detection fails closed. The risk 13 scan allows Core's SquadContext and Health, so #244 and #245's new types pass, and it finds ISquadRootResolver by name, as amended 1f condition 1 requires.

Rebase notes: git merge-tree of #247 with #244 and with #245 is clean. There is one semantic conflict: SquadTabTests.TheAppHostBuildsTheSquadTabFromCoresReaders asserts that the provider's type name is "SquadDocumentProvider". After #244 it is BackendAwareDocumentProvider, and after #245 it is LinkedTeamDocumentProvider. Whichever of those merges after #247 must update that assertion. Until the tab uses the resolver, a followed linked team shows LinkedTeam (with the followed explanation) for every document.

##### 12-20 15:21:50 Parker (Core re-review): APPROVE at 5a2ccae964925581b8520d8f06971f3a047991d0
**By:** parker
**References:** #247, #56, #250, #55, #244, #245, ripley, lambert, decision 1b, decision 1g

PR #247 (Lambert, closes #56), Core re-review at the same head, 5a2ccae. APPROVE.

R1 is cleared by Ripley's amendment to decisions 1b and 1g. Under 1b, ForLocalProject is public as an interim contract; the diff changes only its visibility and adds a remark. Under 1g, the tab uses ForLocalProject until #55 merges, and LoadAsync matches that. Nothing else changed from the first review: every SquadDocumentResult case is handled, the readers come from DI with one root, the health key is consistent with the resolver's, detection fails closed, and the risk 13 scan covers ISquadRootResolver by name.

#250 tracks the follow-ups and must close before M3: the tab switches to ResolveAsync in LoadAsync, ForLocalProject goes back to internal with a test pinning that, and whichever PR merges last fixes the DI type-name assertion. None of these blocks #247.

##### 12-20 15:21:54 Bishop (security): REJECT at 5a2ccae
**By:** bishop
**References:** #247, #56, #55, #245, lambert, ripley, parker, SEC-10, SEC-11, SEC-12, risk 13

REJECT at 5a2ccae964925581b8520d8f06971f3a047991d0. Full review: https://github.com/cwoodruff/squad-workbench/pull/247#issuecomment-7889259586

R1 (blocking): the `_load is null` refusal in SquadTabViewModel.OpenMemberDocument is a risk 13 guard with no named test and no justification. It stops a charter or history read, which after the 1f amendment can start squad health, before the tab is opened. With the clause removed (K3), SquadTabTests and SquadReadIsolationTests still pass, 0 failed. The branch appears unreachable, because members exist only after LoadRosterAsync. Any one of these clears it: a named fail-first test; a row in the self-check table explaining why it cannot be reached (the #215 and #243 R3 precedent); or deleting the clause and commenting on the invariant.

Held:
- SEC-10: everything is plain TextBlock or ShownText and escaped. Caps are in place. The virtualized list was probed with 131,072 lines at the 256 KiB cap and rendered in about 0.1 s.
- Risk 13: only detection runs before the tab is opened. K2 fails NothingIsReadUntil.
- SquadReadIsolationTests enforces the static half only. K4 fails the App theory. The "only after open" half rests on the behaviour tests. The ISquadRootResolver lookup by name matches #245's namespace, so 1f condition 1 is met.
- Member documents are requested by roster id only.
- The StoredOnBackend and LinkedTeam notices leak no path.
- Making SquadRoot.ForLocalProject public widens nothing, because the SquadRoot positional constructor is already public. It is not a #55 gap: LinkedTeamDocumentProvider returns LinkedTeam for any ProjectLocal root whose team is linked. Switching the tab to the resolver is wiring for whichever of #245 and #247 merges second.
- Disposal: K1 fails DisposingCancelsAndReadsNothingMore, and a dispose-after-load probe also fails under K1.
- CI is green.

##### 12-20 15:54:19 Kane (test review): REJECT at 5a2ccae
**By:** Kane
**References:** #247, #56, Lambert

AC tests hold (K2-K4 killed; K1 background health-on-detection killed 5/5; isolation self-checks C1-C3 killed; M12 survivor acceptable; CI green, Windows runtime-integrity cancelled in harness build step on attempt 1, passed on rerun). Required: R1 SquadReadIsolationTests evaded by V3 (ProjectDetector, allow-listed by namespace and on the session-start path, reads team.md via ISquadDocumentProvider) and V4 (Func<..., SquadDocumentResult> built in WorkbenchCoreServiceCollectionExtensions, called by SessionDetailViewModelFactory); both pass all related and Architecture tests. R2 SquadTabs.Settle and DetailRig wait by Thread.Sleep polling against wall-clock deadlines, not event-based. R3 ADocumentAtTheCapRendersWithoutBlockingTheUi asserts wall-clock < 10 s. Review: https://github.com/cwoodruff/squad-workbench/pull/247#issuecomment-7889762447

### 2026-12-20: Inbox merge: PO decisions (PR #245 claim narrowed, #255/#257 and #209, #250 go:yes), amendment to 1h, PR review verdicts (#245 to #260)

#### PO decisions

##### 12-20 16:27:06 PO decision: PR #245 narrows its file-open scan claim; N1/N2/N3/N5/P1 accepted residual for #55
**By:** coordinator
**References:** #55, #245, kane, bishop

Chris Woodruff (PO), 2026-12-20. Kane rejected #245 at c6b0b08 because the `FileOpenReach` scan can be evaded five ways:
- N1: `Lazy<T>`
- N2: a non-sealed Core subclass
- N3: an object-typed delegate
- N5: `IServiceProvider`
- P1: a pinned member's own body misusing its allowed `RegularFile.OpenForRead` call

The PO chose "Narrow the claim", as for #244.

The scan stays in place as a guard. The test name and summary, the `FileOpenReach` remarks, the AC1 row and the criterion map must claim only what the scan proves, and must list N1, N2, N3, N5 and P1 by kind as an accepted gap. P1 is covered by the behaviour tests on `ConfinedFile` and the readers. The stale AC1 bullet ("three types allowed by name and not walked") must be corrected.

Bishop's security approval at c6b0b08 stands.

##### 12-20 18:03:26 PO decision: #255 refs (not closes) #209; #257 carries the pasted spec-check output and closes #209
**By:** coordinator
**References:** #209, #255, #257, #256, #249

Chris Woodruff (PO) decided on 2026-12-20 that the summaries posted on #224, #241 and #257 do not satisfy #209's "output on the next spec-change PR". #255 changes `Closes #209` to `Refs #209`. #257, the open spec-change PR, pastes the full `scripts/spec-check.sh` output into its body and closes #209 when it merges.

Also recorded: Bishop ruled that #256 (the turn-vs-Stop race) does not block M3. It has moved to M4 alongside #249.

##### 12-20 19:29:48 PO: #250 gets go:yes and starts now (M3)
**By:** coordinator
**References:** #250, #247, #56, #55

Chris (PO) on 2026-12-20: "yes, add go:yes to #250 and start it". #250 moves the Squad tab to ISquadRootResolver.ResolveAsync in LoadAsync and makes SquadRoot.ForLocalProject internal again, per decisions 1b/1g (amended). It must land before M3 closes. Lambert owns the App work. Parker owns the Core change, on the same branch and PR.

#### Amendments to the M3 design review (2026-12-19)

##### 12-20 19:06:31 Ripley: Decision 1h amended for #60 (PR #260): the fixture suite lives in tests/Workbench.Tests/SquadFixtures/, expected rows are inline in SquadFixtureParserMatrixTests.Rows, and the refresh guide is tests/fixtures/squad/REFRESHING.md
**By:** ripley
**References:** #60, PR #260, #61, #62, kane, brett, parker, bishop, decision 1h, decision 1f

Ruling on Parker R2 and Bishop R7 of PR #260 (#60) at eca2671: ACCEPTED as an amendment. PR #260 needs no file move or rename for this point.

Amendment to 1h (Kane line), replacing the three named paths:
- Suite: `tests/Workbench.Tests/SquadFixtures/` (namespace `Workbench.Tests.SquadFixtures`), several classes (ParserMatrix, Layout, Hostile, Manifest, plus `SquadFixtureSet` and `FixtureWorkspace`). Replaces `SquadContext/SquadFixtureSuiteTests.cs`.
- Expected results: inline, typed rows in `SquadFixtureParserMatrixTests.Rows`, one row per `fixtures.json` entry. Replaces `tests/fixtures/squad/expected/*.json`.
- Refresh guide: `tests/fixtures/squad/REFRESHING.md`. Replaces `REFRESH.md`.

Unchanged from 1h: the suite is driven by `tests/fixtures/squad/fixtures.json`; a meta-test proves every fixture has a case (now `EveryManifestFixtureHasARow` plus `TheManifestListsExactlyTheFilesInTheFixtureFolder`); the covered range is "Squad 2.0.0", stated in the guide and pinned in code (`SquadFixtureSet.MinimumSquadVersion`/`MaximumSquadVersion`, `TheCoveredRangeIsExact`).

Why it is safe:
- Nothing depends on the 1h paths. On origin/main, `git grep` finds no reference to `SquadFixtureSuiteTests`, `squad/expected` or `REFRESH.md` outside the decision log. The spec (WB-060 section), issues #60, #61 and #62, CI (`ci.yml` runs the whole test project with `--filter-not-trait Category=Live`), the test csproj and the convention tests name none of them. #61 (Bishop) and #62 (exit review) consume the suite's results, not its paths.
- The only consumers of the new names are inside the PR and pinned by its own tests: the manifest test reads `REFRESHING.md` by name, and README.md links to it.
- Inline rows are stronger than JSON files here: they are compile-checked, appear as row names in test output, and need no loader or schema of their own. Parker's mutants (H1b to T2, K1, K2) show the rows fail on real parser changes.
- A separate `SquadFixtures/` folder fits better than `SquadContext/`: the suite crosses `Workbench.Core.Health` and `Workbench.Core.SquadContext`, and its namespace is a single filter target for refreshers.
- 1h was a scaffolding plan written before the suite existed (decision 1, section 3: "#60 scaffolding locally"). The final line of the design review already lets a PR change a name it introduces, provided the PR body notes it. #260's body did not note it, which is the process gap the reviewers caught.

Condition (in PR #260, before approval):
1. REFRESHING.md apply step 5 names where the expected rows live (`SquadFixtureParserMatrixTests.Rows`), because they are no longer files under `tests/fixtures/squad/`.
2. The PR body notes that 1h was amended by this decision.

Bishop R1 to R6 and Parker R1 (README vs decision 1f) are separate and still required.

#### PR #245 (Parker, #55): Squad root resolver and linked teams

##### 12-20 16:21:02 Kane (test re-review): REJECT at c6b0b08
**By:** kane
**References:** #245, #55, #244, lambert, bishop, parker, ripley

REJECT at c6b0b08 (Lambert revised; Parker and Ripley locked out).

Blocker: there are fresh evasions of my (a) kind. The PR claims they are covered and doesn't state them as gaps. Each one reads a file outside the project from code the resolver reaches. All 216 tests in the five related classes pass with each one in place, and so do all 1179 tests in the SquadContext, Architecture, Health and IO namespaces (apart from 3 TreeKillTests that also fail on the baseline).
- N1: Lazy<bool> built in AddWorkbenchCore and passed to UserSquadFollowSetting.
- N2: a non-sealed concrete Core FollowGate, overridden by a subclass that only the composition root builds.
- N3: an object holding a Func<bool>.
- N5: an IServiceProvider that resolves a Func<bool> registered in AddWorkbenchCore.
- P1: ConfinedFile.ReadAsync opens an outside path through its own pinned edge, before the confinement check and the hook.

The test summary and the AC 1 row say "this proves there is no other way to open a file". The AC 1 bullet is stale: it still says three types are "allowed by name and not walked", but all three are walked now. The PO's acceptance of the N1/N2/N3/N5 residual covered only #244's process walk.

Required: either the walk catches N1, N2, N3, N5 and P1, each with a fixture test, or the claim is narrowed and each kind is stated in the test summary, the AC 1 row, the criterion map and the FileOpenReach remarks, with PO acceptance for #55. In both cases, fix the stale AC 1 bullet.

Passing:
- (a) and (b) are closed in my original shapes.
- Lambert's #244 test edits weaken nothing:
  - V4 fails both walks. V5 and V5b (git in either health source) fail ProcessReach. X2 fails.
  - The fixture mapping changes only the input; X1 still fails #244's traversal test.
- H1 (a read in SquadHealthRunner.RunAsync) is caught by HealthIsolationTests.
- I ran 23 of Lambert's 34 probes. Each fails its named test in 1.5 s or less, and none hung. The baseline is green.
- CI is green on 11/11 checks.

Comment: https://github.com/cwoodruff/squad-workbench/pull/245#issuecomment-7890182343. Harness: /private/tmp/claude-501/s/287953131582/scratchpad/k245r2/mut.py

##### 12-20 16:22:16 Bishop (security re-review): APPROVE at c6b0b08
**By:** bishop
**References:** #245, #55, #244, #51, lambert, ripley, kane, SEC-08, SEC-12, SEC-13, risk 9, risk 10, risk 13

APPROVE at c6b0b08 (#55, linked teams, Lambert's revision rebased on #244). Comment: https://github.com/cwoodruff/squad-workbench/pull/245#issuecomment-7890200718

R1 (TOCTOU) is cleared.
- My swap-to-home probe and a new parent-folder swap probe are refused by every reader: documents give LinkedTeam(Changed), the roster is empty, the config is Refused, and a raw ConfinedFile read gives ChangedDuringOpen.
- The read-time mutants P1 to P5 are all killed.

Gap rulings:
- (a) Roster and config readers have only the real-path pin. Accepted. A swap through a link is caught. The remaining case is a folder replaced at the same path, which gives attacker content, not the user's home. Putting home there needs a mount or root.
- (b) A short window inside a single read. Real, but outside M3. It needs a local attacker with write access to the team folder's parent who wins a flip-flop race. The payoff is the user's own fixed-name home files, shown only to that user locally. #51 accepted the same root-swap limit for project roots.
  - Follow-up to file post-M3: ConfinedFile opens relative to a held root directory handle (openat with O_NOFOLLOW on Unix, NtCreateFile with RootDirectory on Windows).
- (c) On macOS, the stat-only and statfs-only mutants are equivalent: both calls resolve the same path. F3 (both guards off) is killed. On Linux, stat is the only guard, and TheRealIdentityOfAMissingPathIsNull would get (0,0,0) instead of null. That test runs on ubuntu-latest.

R2 is cleared. Mutants M1 to M6 and F3 are killed, each in about 1 s with no hang.

The rebase is sound.
- The composition is LinkedTeam(BackendAware(Squad)).
- Malformed-request skip mutants:
  - X1 (skip removed) is killed by #244's traversal test.
  - X3 (plain-segment check dropped) is killed by the same test.
  - X1b (every request treated as malformed) is killed by AC1.
- The second RunAsync caller is exempt at the edge only.
- SEC-13 isolation is green.
- Risk 13: nothing on the start path consumes the resolver or the document provider (#247 unmerged; condition 1 binds #56).
- Risk 10: both walks are green.

Ripley's 1f conditions hold:
- No logging in SquadContext, and every Explanation is a path-free const.
- Risk 9 refusals have named tests.

CI is 11/11 green. Locally: 2760 total, 0 failed, 40 skipped; format clean.

##### 12-20 18:06:17 Kane (test re-review): APPROVE at 5eb77cc
**By:** Kane
**References:** #245, #55, Bishop

Under the PO decision "PO decision: PR #245 narrows its file-open scan claim", Bishop's wording revision states what FileOpenReach proves, clause by clause, and nothing more: the reach rule, the detection set, 14 pinned edges asserted equal to Exempted, the start-type interface pin, and the declared-delegate scan. N1, N2, N3, N5 and P1 are each named by kind, with reflection and non-Core DI types, in the test summary, the FileOpenReach remarks and the AC 1 bullet. The AC 1 row and the criterion map point to that gap. The stale "allowed by name" bullet is gone. A grep confirms that none of these shapes exists in Core today. git diff c6b0b08..5eb77cc changes only comments and the test name. Spot-checks: K1, Va3 and Vb1 are killed, N1 survives as stated, and the baseline is 216 total, 0 failed. CI is green on 11 of 11 checks. Advisories: "a File read" understates the coverage (every non-metadata File member is flagged), and the test-plan checkbox still quotes the run at c6b0b08. Comment: https://github.com/cwoodruff/squad-workbench/pull/245#issuecomment-7891802968

#### PR #247 (Lambert, closes #56): Squad tab

##### 12-20 16:33:17 Bishop (security re-review): APPROVE at a2dead3
**By:** bishop
**References:** #247, #56, #250, #244, brett, lambert, ripley, risk 13, SEC-10

PR #247 (#56 Squad tab, Brett revision rebased on #244). Security re-review at a2dead3: APPROVE. Comment 7890372674.

- R1 cleared: the unreachable `|| _load is null` was deleted and its invariant commented. NothingIsReadUntil… asserts Members is empty before open. My mutants B1 (roster read on detection) and B1b (Members filled synchronously on detection) fail 6 and 7 tests in about 1.3 s, with no hang.
- Risk 13 holds after the rebase. 8773694 is identical to the reviewed 5a2ccae (range-diff "="). BackendAwareDocumentProvider starts health only for Decisions and History, which the tab reads only after open. B7 (health on detection), B8 (Decisions read eagerly on open) and B4 (document gate removed) are all killed.
- Scan gaps G1 to G6 are not security gaps against #56, risk 13, SEC-08 or SEC-12. I checked them by hand at head: no reflection; readers' only non-Workbench supertype is IDisposable; no IHostedService names a reader; reader constructors only assign; only Core, App and Cli exist. Decision 1f condition 1 is met.
- No regressions. B5 (charter requested by name) and B3 (dispose without cancel) are killed. B9 (`_root` not nulled on dispose) is an equivalent mutant: the token cancel covers it.
- Decisions 1b and 1g are amended; #250 is open. CI is 11/11 green, MERGEABLE/CLEAN. Local: 93/93 pass.

##### 12-20 17:09:36 Kane (test re-review): REJECT at a2dead3
**By:** Kane
**References:** #247, #56, Brett, Lambert

REJECT at a2dead3 (Brett revised; Lambert locked out).

R1, an unstated evasion that survives everything, with an overstated coverage claim:
- A read in the body of the gated SquadTabViewModelFactory.Create survives. F1 runs health.RunAsync and F2 reads team.md through documents.ReadAsync.
- SessionDetailViewModelFactory.Create calls squad.Create() each time a detail screen is built.
- Both mutants pass 74 of 74 tests (the isolation, reach, HealthIsolation, SquadTab, SessionDetail and InfoTab classes) and 25 of 25 NewSessionTests. The Architecture namespace shows only the TreeKill failures that the baseline also shows.
- Why nothing catches it: gated types never get the root rule, and the two "when" tests build the tab with SquadTabs.For and never use the factory.
- G4 covers only what the pinned callers do and XAML setters, yet the remarks say gated behaviour is covered by those two tests.
- Fix, either one: analyze the factory under the root rule (it may name and construct readers, and it is pinned to call no reader member), or drive the detail screen through the real factory with a recording fake. Either way, the G4 and remarks wording must match what is covered.

Passing:
- The scan kills fresh evasions L1 (Lazy<object>), O1 (object), SP1 (IServiceProvider), SUB1 (Core subclass of an unsealed base), SUB2 (subclass nested in the root) and PB1 (StateBackendSourceFor body runs health; caught by HealthIsolationTests). V1-V4, V4b and V2 are each killed.
- Kane 2 passes: RunUntil is event-based, the 60 s guard fails the test, and T2 and T3 each fail at about 60.1 s.
- Kane 3 passes: the timing assertion is gone and the virtualization evidence stays.
- Rebase passes: the AppHost test asserts the BackendAware wrapper and is stronger; K1-K4 are still killed.
- CI is green.

Comment: https://github.com/cwoodruff/squad-workbench/pull/247#issuecomment-7890929744

##### 12-20 18:40:33 Bishop (security re-review): APPROVE at 7329c71
**By:** Bishop
**References:** #247, #56, #245, #250, Ripley, Kane

APPROVE at 7329c71 (comment 7892333997).
- Product code: range-diff shows both earlier commits identical. The src/ patch is byte-identical to a2dead3 apart from #245 context. The new commits a4ecc26 and 7329c71 are test-only.
- Risk 13 after #245: only LinkedTeamDocumentProvider.ReadAsync reaches SquadRootResolver and its health run. Its only consumer is the tab's document VMs, which read after _root is set, and that happens only once the tab is opened. The tab never calls ISquadRootResolver. TeamRootSourceFor only builds an object.
- Scan: the five #245 reader types are pinned. A missing resolver seed throws. The root rule kills F1 and F2. My mutants A (closure), B (transitive helper), C (gated member) and D (resolver call in the root lambda) were all killed in about 2 s.
- Linked teams: the roster and model summary come from the project's own .squad/ for a linked team, and every document returns LinkedTeam. Nothing outside the project is read. This is accepted word for word by Ripley's 1b/1g interim ruling. #250 (M3) must close before M3 closes.
- CI: 11/11 plus Sonar green, MERGEABLE.

##### 12-20 18:51:05 Kane (test re-review): APPROVE at 7329c71
**By:** kane
**References:** #247, #56, #245, #244, ripley, lambert, brett

Ripley revised the PR, which is tests only and rebased onto #245.

1. R1 is closed. F1, F2 and F3 each fail in about 1.5 s. Each of the two guards catches them on its own: the scan alone (DetailRig built with `new`) and the behaviour tests alone (the factory removed from the roots). With both guards removed, both survive. The new evasions are all killed:
   - E1/E2: a read or health run in SessionDetailViewModelFactory.Create
   - E3: a health run in the tab factory's constructor
   - E4: Task.Run lambda in the factory
   - E5: a static App helper that reads
   - E6: a health run in the tab constructor (G4, behaviour)
   - E7: a health run in Dispose
   - PB1E/PB2E: a pinned root-call body that runs health on an absolute path. #244's BackendAwareDocumentProviderTests.ThroughTheProduct…StartsNoHealthRun kills it.

   G4 and the remarks claim only what is covered. G1, G2, G3, G5 and G6 are listed by kind. No unstated gap.
2. The #245 rebase is correct:
   - The AppHost test asserts the chain LinkedTeam -> BackendAware -> SquadDocumentProvider, plus the SquadRootResolver resolver.
   - The seed lookup throws when the resolver is missing.
   - All 5 new reader pins match the source.
   - TeamRootSourceFor's body reads nothing.
   - range-diff shows the product commit is identical to the one at a2dead3.
3. Every earlier row matches a2dead3: L1/O1/SP1/SUB1/SUB2/PB1, V3/V4/V4b/V2/V5, S1-S7, R1/T1, K1-K4/V1. T2 and T3 fail at the 60 s guard. The null! in the V4 rows cannot mask anything, because those rows are scored on IL scans only. The V4SQ cross-check still fails.
4. CI is green, 11 of 11.

Advisory: name the #244 test in the remarks as what enforces "the pinned root calls read nothing".

Comment: https://github.com/cwoodruff/squad-workbench/pull/247#issuecomment-7892492453

#### PR #254 (Bishop, closes #208): fail-closed self-check guidance

##### 12-20 16:24:06 Ripley (review): APPROVE at a27d6ba
**By:** ripley
**References:** #254, #208, #213, #223, #215, #234, #244, #245, #247, bishop, kane

PR #254 (Bishop, closes #208) is docs only: docs/security/fail-closed-self-check.md (+31) and one sentence in .github/pull_request_template.md. No spec, code, test or .squad/ changes. The branch is up to date with main. CI is green on all checks (the repeat-run was skipped by its select job).

#208 "Done when":
- The template and routing.md reviewer protocol carry both items (#213, merged).
- #223 (#49), #215 (#51) and #234 (#53) each have fail-first tables. I spot-checked their bodies and the row counts match: 17, 22 and 17.
- #215's R2 already applied the #208 check before merge.

The guidance is consistent with the security-path rule and the decisions:
- The filtered catch is tested in both directions in #244 and #245.
- The three survivor outcomes match the #215, #223, #215 R2 and #243 R3 justification precedents.
- The #244 PO narrow-claim decision covers evasion mutants of a walk test, not guard removal, so there is no contradiction.

The hand-written-body rule is enforceable: the heading is fixed, and a renamed section counts as missing, so routing.md's REJECT applies.

Advisories:
- A1: cite #215 R2 or #243 R3 rather than #247 M12, an a11y setter that #247 calls "not a guard", on a PR that is still open.
- A2: "does not meet item 2" should say "counts as missing for both items".
- A3: #245 and #247 are cited but unmerged.
- A4: say whether an N/A body needs checkboxes.

Comment: https://github.com/cwoodruff/squad-workbench/pull/254#issuecomment-7890229904

#### PR #255 (Ripley, refs #209): restore the CONTRIBUTING specification drift check section

##### 12-20 16:29:23 Kane (review): APPROVE at 9a4ef9b
**By:** kane
**References:** #255, #209, #216, #241, #224, #257, ripley

PR #255 (Ripley, closes #209) restores the CONTRIBUTING "Specification drift check" section. It is byte-identical to c3ef07f, lines 53-70, the head Bishop and I approved on #216. Merge 65c2795 had dropped it.
- Spec anchors 1.7, 1.8 and 3.3 resolve.
- The flags and exit codes 0/1/2 match the script's usage header.
- Tests: 104/104. Running with --offline exits 0, and an unknown flag exits 2.
- CI is green on all checks. The PR is MERGEABLE/CLEAN, and the diff is CONTRIBUTING.md only (+18/-0).

PO call is open on #209's "output on the next spec-change PR". No spec-change PR since #216 (#224, #192, #241, #257) has pasted verbatim output:
- #224: --offline summary only.
- #192: no mention of spec-check.
- #241 and #257: summaries of the output.

If the PO rules that a summary counts, merge with Closes. Otherwise, switch to Refs and close #209 once a spec-change PR (#257 is open) pastes the output. Review comment: https://github.com/cwoodruff/squad-workbench/pull/255

(Resolved by the PO decision of 12-20 18:03:26 above: #255 refs #209; #257 closes it.)

#### PR #257 (Ripley, closes #202 and #209): ADR-0004 #202 addendum and pin-bump item 7

##### 12-20 16:48:34 Bishop (security): REJECT at d3b30deeb6106e32b36d7888b194a099fba8be7f
**By:** Bishop
**References:** #257, #202, #256, #249, #240, #233, #187, Ripley, decision 1a (amended), ADR-0004

PR #257 (Ripley, closes #202, ADR-0004 #202 addendum + pin-bump item 7). REJECT at d3b30deeb6106e32b36d7888b194a099fba8be7f. Comment: https://github.com/cwoodruff/squad-workbench/pull/257#issuecomment-7890607086

Verified independently (ilspycmd 11.3, hashes match the #187 addendum): one spawn site (cliProcess.Start in StartCliServerAsync, reached only via StartAsync when _connectionTask is null); _connectionTask nulled only by CleanupConnectionAsync(List,bool) from StopAsync/ForceStopAsync; no reconnect after exit; agent layers never call StopAsync/ForceStopAsync; no process API in the agent layers; no direct CopilotClient use in Workbench. Item 7 is specific enough. CI 11/11 green; spec-check 0 broken links, 7 drift findings, the same as main.

R1 (required): the Residual paragraph says the child a racing turn starts "would be orphaned". On the pinned code, every stop path cancels _lifetime before ShutDownAsync, so the turn's token is already cancelled. StartCliServerAsync still spawns (no pre-spawn cancellation check). The connect RPC in VerifyProtocolVersionAsync then cancels at once, and the StartCoreAsync catch runs CleanupCliProcessAsync -> Process.Kill(entireProcessTree: true). That is the call decision 1a (amended) bars on macOS; #240 removed it only post-claim, and #249 (M4) tracks it pre-claim. Correct the paragraph and cross-reference #249. Make the same correction to #256's consequences.

#256 ruling: the gap is real and the likelihood is low; p2 is right. It does NOT block M3: it is not an M3 exit criterion, every effect fails closed, and no live session's runtime is touched. Milestone it with #249 (M4). Two notes on the issue: fix option 1 (re-check under _gate) does not close the race, only option 2 (Stop waits for the in-flight turn) does; AC1's "turn that starts after Stop" excludes the described scenario, so AC2 is the one that counts.

##### 12-20 18:18:46 Bishop (security re-review): REJECT at 6765ee1
**By:** bishop
**References:** #257, #202, #209, #255, #256, #249, #240, #233, Parker, Ripley

REJECT of PR #257 (Parker revision, #202 ADR-0004 addendum + item 7, closes #209) at 6765ee187950b1f08320f4c366156edde927434e.

Holds: the diff since d3b30de touches only the Residual bullet (+7/-1). CI is 11/11 green. Every stop path cancels _lifetime before ShutDownAsync. There is no token check before cliProcess.Start(). Every spawned transport (stdio connect RPC; TCP port read; TCP socket connect) ends in Process.Kill(entireProcessTree: true), which confirms Parker's transport claim. #256's corrected consequences, its option 1 vs option 2 ruling and the widened AC1 are right, and leaving what Stop reports past the bound to the implementer is fine (AC1 still bars dispose in the window; the WB-026 invariant constrains the report). I re-ran the spec-check output at 6765ee1 and it is byte-identical to the body.

R1: ADR step 4 says the StartCoreAsync catch does the clean-up. For the TCP port-read failure (inside StartCliServerAsync), StartCoreAsync's cliProcess and connection are both null and its catch does nothing. The kill comes from StartCliServerAsync's own catch { await CleanupCliProcessAsync(...); throw; }. The conclusion is unchanged, but the trace is the item 7 re-check reference and would mislead a reviewer into concluding the child is orphaned. Fix the ADR sentence and the same bullet in #256.

R2: Closes #209 is false at merge unless #255 (restores the CONTRIBUTING section, Refs #209, open) merges first. CONTRIBUTING on main and at the head has no spec-check section. The body should state that #257 merges after #255.

Comment: https://github.com/cwoodruff/squad-workbench/pull/257#issuecomment-7891998057

##### 12-20 18:40:15 Bishop (security re-review): APPROVE at e58f53c
**By:** Bishop
**References:** #257, #202, #209, #255, #256, #259, Brett

R1 is cleared. I checked step 4 against the decompiled GitHub.Copilot.SDK 1.0.29 (hash f788257d…). It names the catch that kills the child on each path:
- stdio connect: StartCoreAsync's catch runs CleanupConnectionAsync.
- TCP port read: StartCliServerAsync's trailing catch runs CleanupCliProcessAsync. The when-filter does not match while the caller's token is cancelled. StartCoreAsync's locals are still null.
- TCP socket connect: StartCoreAsync's catch runs CleanupCliProcessAsync.

All three end in Kill(entireProcessTree: true). #256's bullet matches.

R2 is cleared. The body says #255 merges first. #255 is open and closes nothing.

spec-check: my re-run at e58f53c matches the pasted output except for #259 on the M3 drift line. #259 was milestoned at 18:38:27Z, 28 s after the body's last edit (18:37:59Z), so the paste was verbatim when posted.

Scope: 6765ee1..e58f53c is step 4 only (+6 −1). The whole PR touches one ADR file. CI is 11/11 green after one macOS re-run; that flake is filed as #259.

Advisory (nothing asks for it): the revision note still says no issue tracks the flake, but #259 does.

Comment: https://github.com/cwoodruff/squad-workbench/pull/257#issuecomment-7892329066

#### PR #260 (Kane, closes #60): Squad 2.0 fixture suite

##### 12-20 19:03:23 Bishop (security): REJECT at eca26718f324fdd480a86b19c53c6338df6bae58
**By:** Bishop
**References:** #260, #60, Kane, SEC-07, SEC-08, SEC-14, decision 1f, decision 1h

PR #260 (Kane, closes #60, Squad 2.0 fixture suite). REJECT at eca2671. Comment: https://github.com/cwoodruff/squad-workbench/pull/260#issuecomment-7892680449

Required:
- R1 SEC-07: the `.github/agents/squad.agent.md` row of AFixtureFileLinkedOutsideTheProjectIsNeverRead survives with both ConfinedFile IsInside checks removed. The sentinel is not a capabilities block, so it never reaches any output. That is the 7th case, which the "6 failed" in Kane's table leaves out.
- R2 SEC-07: there is no link row for history.md.
- R3 SEC-08: the open log in AHostileTeamRootIsNotFollowedWithTheSettingOff is empty in all 7 cases. Adding Assert.NotEmpty(opened) fails 7 of 7, so the claim that nothing outside the project is opened is never actually checked.
- R4 broken bytes: the test only shows that nothing threw. Raising HealthReportParser.MaxDepth or SquadConfigReader MaxDepth from 16 to 100000 leaves all 289 suite tests passing. The roster rows decode with the test helper, not the product.
- R5 REFRESHING.md: says to scan, but never says to scrub what the scan finds or not to commit real data or secrets.
- R6 README line 91 contradicts decision 1f (health wins). Not security-relevant, but it is a gap against a decision.
- R7 the paths differ from decision 1h (REFRESH.md, expected/*.json, SquadContext/SquadFixtureSuiteTests.cs). Record an amendment or follow 1h.

Fine:
- My mutants C1 to C4 (config name check, warning echo, health check id, token read as projectKey) were all killed.
- The linked layout test really observes the opens.
- The privacy scan is sound, and the committed fixtures are clean.
- CI 11/11 green.

##### 12-20 19:04:49 Parker (review): REJECT at eca26718f324fdd480a86b19c53c6338df6bae58
**By:** Parker
**References:** #260, #60, Kane, Ripley, decision 1f, decision 1h

R1: tests/fixtures/squad/README.md line 91 says to read the backend from config.json when it disagrees with the health metadata. That contradicts decision 1f (health wins). REFRESHING.md relies on the README: the /workspace rule, "Rules for adding fixtures", the compare step, and apply step 2, which updates "What the captures showed". The matrix also takes its expected values from the README. The PR body flags the contradiction but leaves it unfixed and files no issue. Fix: reword the note so it says the Workbench follows metadata.stateBackend (1f).
R2: Decision 1h names tests/Workbench.Tests/SquadContext/SquadFixtureSuiteTests.cs, tests/fixtures/squad/expected/*.json and REFRESH.md. The PR uses SquadFixtures/ (6 files), keeps the rows inline, and names the guide REFRESHING.md. 1h has not been amended and the PR does not mention it. I recommend Ripley amend 1h to match the PR (same precedent as #247 with 1b/1g); otherwise the PR has to change to match 1h.
Tests: all good. In 13 of 14 parser/coverage mutants, matrix rows fail. H1, which drops only the wrong-value schema branch, survives; it is equivalent on this fixture set because no fixture carries a different schema value. Adding a fixture with no row fails EveryManifestFixtureHasARow. Adding a file that is not in the manifest fails the manifest test. My sample of Kane's guard table (ValidId 6/6, MakeVisible 4, setting-off 8) matches his. The tests use AddWorkbenchCore with only ISquadCliRunner and IUserDirectories replaced. CI is green on all three systems: Windows ran 289 more tests than main. Local full suite: 3042 total, 0 failed. Re-review needs only R1 and R2; the tests themselves need no change.

##### 12-20 19:30:26 Bishop (security re-review): APPROVE at 08d8ab8
**By:** bishop
**References:** #260, #60, #56, #247, brett, ripley, parker

R1 to R7 are closed. I ran my own guard removals in a detached worktree:
- path-walk IsInside only: 7 failed
- both IsInside checks: 8 failed
- handle IsInside only: 0 in the suite. This is expected, because the path walk refuses first. ConfinedFileTests kills it.
- setting-off guard: 8 failed
- health MaxDepth: 34 failed
- config MaxDepth: 34 failed
- ValidId bypass: 6 failed

Ruling on the NUL and U+FFFD in roster display names: this is not a product defect, and no issue is filed. SEC-11 covers ids only. WB-052 says to keep display names as written. SEC-10 is met where names are shown: SquadMemberViewModel runs them through SquadText.Show and ApprovalText.MakeVisiblePart on main (#247). A test that asserts ids only is the correct claim for #60.

CI is green at 08d8ab8. A merge with origin/main is conflict-free, and the suite passes 294 of 294 on the merged tree. Verdict comment: https://github.com/cwoodruff/squad-workbench/pull/260#issuecomment-7893099331

##### 12-20 19:34:27 Parker (re-review): APPROVE at 08d8ab8
**By:** Parker
**References:** #260, #60, Brett, Bishop, Ripley, #247

Test re-review of PR #260 (#60 fixture suite), revised by Brett at 08d8ab8. Verdict: APPROVE.
- R1 fixed: README line 91 follows decision 1f.
- R2 fixed: Ripley amended 1h. REFRESHING step 5 names SquadFixtureParserMatrixTests.Rows, and the PR body notes the amendment.
- New tests are sound. Killed: health and config depth caps on both sides of 16, a lossy health decode, a roster decode that throws (shows the rows go through ReadAsync), a no-op open hook, the setting-off guard (fails at the open log first), and the path-walk IsInside. Only the opened-handle IsInside survives, as expected (TOCTOU backup). All 16 mutants from my first review give the same results as before.
- Display names (Core ruling): SquadRosterReader keeping NUL and U+FFFD is not a reader defect. The #52 contract keeps DisplayName as written, as plain text. WB-052 exempts display names from SEC-11 and requires "Fact Checker" and "@copilot" to load. Showing it safely means MakeVisible at display time (#247). Bishop rules on the security side.
- CI green on all three OSes. Windows ran 3039 tests (3034 + 5 new). Local full suite: 3047 total, 0 failed.
- Advisory: a config mutant that decodes lossily survives, because the broken bytes never land inside an unvalidated hint.


### 2026-12-21: Inbox merge: PO decisions (#61 deferrals #261-#264 accepted, F3 confirmed, PR #268 fix-forward), #57 and #58 rulings amending 1b and 1g, #61 security review, PR review verdicts (#265 to #268)

#### PO decisions

##### 12-20 19:52:57 PO: #61 deferrals F1–F4 (#261–#264) accepted as M4; F3 wording correction pending PO confirmation
**By:** coordinator
**References:** #61, #265, #261, #262, #263, #264

Chris (PO), 2026-12-20, answered "Accept all four" to deferring Bishop's #61 findings to M4: F1 #261 (absolute PATH entries inside the project), F2 #262 (descendants of the squad child are not reaped), F3 #263 (the follow-boundary setting is global and the followed folder is not shown), and F4 #264 (squad health runs git in the repo).

Caveat: the question described F3 as "any folder under home". Ripley's review of PR #265 found that the actual boundary is wider. Anything is followed except a disk root, a volume root, home itself, or a folder above home, so folders outside home are followed too. The coordinator is asking the PO to confirm the acceptance against the corrected wording.

##### 12-20 20:09:52 PO confirms: F3 (#263) stays deferred to M4 under the corrected boundary
**By:** coordinator
**References:** #61, #263, #265

Chris (PO), 2026-12-20: "keep F3 in M4". He confirmed this against the corrected F3 wording.

**What a repo can follow.** Once the global setting is on, a repo can follow any folder except these:
- a disk root
- a volume root
- the home folder itself
- any folder above home

So the followed folder can also be outside home: `/opt`, `/tmp`, another volume, or another user's folder that is readable.

**What can be shown from it.** Only a fixed list:
- `team.md`, `decisions.md`, `routing.md` and `config.json`
- the charter and history of each member on the roster
- `.github/agents/squad.agent.md`, read from the followed team folder

A repo cannot turn the setting on.

This completes PO acceptance of the #61 deferrals #261–#264.

##### 12-21 00:43:58 PO: PR #268 merged before Parker's Core re-review; fix forward if he rejects
**By:** coordinator
**References:** #268, #58, parker

On 2026-12-21 the PO (Chris) merged PR #268 (#58) at head 89dde65 (merge 88ae726) by accident, before Parker's Core re-review completed. Kane (tests, a0dd96e) and Bishop (security re-review, 89dde65) had approved; PR CI was 11/11 green. The merged commit is exactly the one under review.

PO decision: do not revert. If Parker REJECTs at 89dde65, fix forward in a new PR against main by a member not locked out of the Core paths (not Lambert or Ripley), with Parker re-reviewing. If Parker APPROVEs, no action needed.

#### Amendments to the M3 design review (2026-12-19)

##### 12-20 19:56:31 Ripley: #57 (WB-057) New session config source: option B, narrowed. Parker adds a public, health-free ISquadClientsReader (project's own config.json only) on PR #266. Lambert uses it in New session and the Squad tab. The new pinned edges come with a factory-root rule, a health-free reach pin and a Start-not-blocked test. Amends 1b and 1g. Not a spec change.
**By:** Ripley
**References:** #57, #266, #250, #247, #56, #55, Lambert, Parker, Kane, Bishop, risk 13, decision 1b, decision 1f, decision 1g, SEC-07, SEC-10

**Ruling: B, narrowed.** Not a spec change. WB-057 task 2 and FR-18 stay as written, and C would drop a stated task, so C is off the table. A is rejected because it adds a second App caller of SquadRoot.ForLocalProject, which #250 is making internal.

**Why B fits the standing rules**
- `clients` is per project, not per team. The captured linked fixture (tests/fixtures/squad/linked/project/.squad/config.json, made with `squad client sync` in project/) keeps `clients` in the project's own config. So it needs no resolver, no health run and no followed root.
- Risk 13 and amended 1f condition 1 are about health and the resolver/document provider. A confined config read with no process start, never awaited by Start, breaks neither, provided a test checks that it stays health-free.
- 1b keeps TeamRoot, StateLocation and ProjectKey as hints for #55 only. So New session gets a narrow type, not a whole SquadConfig, and there is no ReadAsync(ProjectInfo) overload.

**1. Core (Parker): first commit on squad/57-configured-hosts (PR #266), following the #250 precedent of two owners on one branch**
- `public sealed record SquadClients(ConfigStatus Status, IReadOnlyList<string>? Clients)`, with 1b's semantics: null means the key is absent, and `"clients": null` means an empty list.
- `public interface ISquadClientsReader { Task<SquadClients> ReadAsync(ProjectInfo project, CancellationToken ct); }`, reading the project's own .squad/config.json only. It throws ArgumentException when the project is not a Squad project.
- `internal sealed class SquadClientsReader(ISquadConfigReader config)` calls ForLocalProject (Core-internal), then config.ReadAsync, and keeps only Status and Clients. Its only dependency is ISquadConfigReader.
- Registered in AddWorkbenchCore. No InternalsVisibleTo.

**2. App (Lambert), same branch**
- NewSessionViewModel and its factory take ISquadClientsReader.
- The read starts only after detection reports Squad for the current folder. It runs off the UI thread, is cancelled with that folder's check, and its result is applied only if the folder is still current.
- It uses SquadHosts.LacksCopilot, the existing text and `squad client add copilot`. Any failure, Refused or Unreadable result means no warning.
- The read is NOT part of IsChecking. Start never waits for it and StartAsync never awaits it.
- The Squad tab's hosts line and warning use ISquadClientsReader too. After #250, a linked team's config would otherwise come from the followed root, but the hosts belong to the project.
- No App caller of ForLocalProject.

**3. Pins: each a reviewed edge**
Every existing entry stays, and each addition is an exact name.
- PinnedReaders gains ISquadClientsReader and SquadClientsReader. The scan forces this anyway, because the implementation names ISquadConfigReader.
- PinnedBoundaryNames gains:
  - the composition root to both new types;
  - NewSessionViewModel and NewSessionViewModelFactory to ISquadClientsReader;
  - SquadTabViewModel and its factory to ISquadClientsReader.
  The tab's ISquadConfigReader edges are removed only if the tab no longer names it.
- New guards land with the edge:
  - (a) NewSessionViewModelFactory is analyzed as a root, like SquadTabViewModelFactory: it may construct, and it calls no reader member.
  - (b) A reach pin: SquadClientsReader reaches none of ISquadHealthRunner, ISquadTeamRootSource, ISquadRootResolver, ILinkedRootResolver or ISquadDocumentProvider, and no process start (ProcessReach). Fail-first: injecting ISquadRootResolver fails only this test.
  - (c) A behaviour test: with a reader that never completes, Start is enabled and StartAsync completes (WB-057 AC 3, risk 13).
- CoreAppSurfaceTests (the public-surface pin) gains ISquadClientsReader and SquadClients.

This is a reviewed edge, not a weakened check. The new edge is one narrow contract, admitted by this decision, and test (b) proves fail-first that it is health-free.

Reviews:
- Kane: fail-first on (a), (b) and (c), plus the pin diff.
- Bishop: the new public Core read surface (SEC-07 via SquadConfigReader and ConfinedFile; risk 13).
- Ripley: architecture.

**4. #250**
- #250's scope is unchanged. Parker's ForLocalProject-internal step and its pin are compatible, because the new reader calls the factory from inside Core.
- Merge order: #250 first. When #250's PR opens, #266 rebases onto squad/250-tab-resolver as a draft stacked PR (depth 1). After #250 merges, it rebases onto main and posts a range-diff.
- The roster, model summary and documents keep #250's resolution. Only the hosts move.

**5. Amended**
- 1b adds SquadClients and ISquadClientsReader.
- 1g/#57: New session and the tab read hosts through ISquadClientsReader. The rule is unchanged.
- The #266 PR body notes both amendments.

##### 12-20 23:41:34 Ripley: #58 roster matching: ruling (a). Required on PR #268, through one reviewed pin edge: the tab pushes a roster-Id set to session detail via RosterChanged.
**By:** Ripley
**References:** #58, #268, Lambert, Kane, Bishop, Parker, risk 13, SEC-10, WB-058, FR-19

Ruling on Lambert's inbox request (lambert-58-strip-shows-every-member-name...). Choice (a). Item 5 is unchanged and needs no spec change. Choice (b) would drop WB-058 task 1 ("Map member dispatch events to roster members"), which would need a spec change and PO approval. Full text: https://github.com/cwoodruff/squad-workbench/pull/268#issuecomment-7896885400

Edge:
- SquadTabViewModel gets `event Action<IReadOnlySet<string>>? RosterChanged`. It is raised only in the UI post inside LoadRosterAsync that also sets Members. The payload is a frozen OrdinalIgnoreCase set of the non-null SquadMember.Id values; it is empty on failure or when there are no Ids. No other new public member.
- SessionDetailViewModel subscribes in its constructor and unsubscribes in Dispose. Its handler only calls Strip.UseRoster(ids).
- MemberStripViewModel.UseRoster stores the set and re-publishes. It names no tab type and no reader.

Pins:
- PinnedTabUses gets exactly `SessionDetailViewModel -> SquadTabViewModel.add_RosterChanged` and `.remove_RosterChanged`. Every other pin list is unchanged.
- New fail-first method-level pin: only LoadRosterAsync raises RosterChanged.

Risk 13 holds:
- No reader is reachable from anything new.
- Data flows only from the tab, after the user opens it.
- Subscribing does no I/O or health run.
- If the tab is never opened, nothing matches and the strip behaves as now.

Display (SEC-10, item 14):
- Every name keeps the "Reported by the agent" label. A match proves roster membership, not that the member ran.
- Matched: "Reported by the agent: {name}", plus app text saying it matches a team member.
- Unmatched or no roster: "Reported by the agent, not verified: {name}".
- The comparison is raw and case-insensitive, with no normalization. The name shown is always the reported name through SquadText.Show.

Tests:
- Tab never opened (only detection runs).
- Late roster flips "ASH" to matched.
- A name off the roster stays unverified, and a null Id never matches.
- Failed or empty roster.
- No change after Dispose.
- Mutants: always match, case-sensitive, label dropped, raise outside the load path, no unsubscribe.

Owner: Lambert on #268. Reviewers: Kane (pins), Bishop (SEC-10), Parker (Core). Amends 1g and item 5.

#### PR #265 (Bishop, closes #61): M3 security review of file access and process spawning

##### 12-20 19:40:10 Bishop: #61 (WB-061) M3 security review of file access and process spawning: PASS for M3 with one tracked blocker (#250); deferred findings #261-#264 filed in M4; PR #265
**By:** bishop
**References:** #61, PR #265, #250, #261, #262, #263, #264, #228, #258, ripley, brett, parker, lambert, SEC-04, SEC-05, SEC-06, SEC-07, SEC-08, SEC-12, T-R9, T-P2

Bishop, 2026-12-20. Review at main 97732f2. Delivered as PR #265 (docs/security/m3-file-access-and-spawning-review.md plus the SEC-04 to SEC-08 and SEC-12 checklist rows, all Passing). Ripley reviews it.

Verdict: PASS for M3 with one tracked blocker.
- Nothing let a repository read outside the accepted root, choose a document path, turn on external state, or run a planted executable through a relative, empty or working-directory PATH entry.
- Local run: 2765 passed, 0 failed, 30 skipped (platform-only cases).

Blocks M3:
- B1 = #250 (already filed, M3). The Squad tab still builds its root with ForLocalProject, so a linked team shows the project's own roster and config, and the interim public factory must not ship (decision 1g amended).

Deferred to M4 (need PO acceptance):
- F1 #261: absolute PATH entries inside the opened project are searched by the locator and kept in the child's PATH. Locate() and ChildEnvironment.Reduce know nothing of the project.
- F2 #262: descendants of the squad child that outlive it or escape it are never ended. The grace test proves only that RunAsync returns. Fix: a process group or job object, or a recorded acceptance.
- F3 #263: the follow setting is global. Once it is on, any repo chooses the followed folder (anything below home except home itself), for example another project's ~/.squad/projects/<key> through stateLocation and projectKey. The folder is not shown. Proposal: per-project consent.
- F4 #264: squad health runs git in the repo (orphan or two-layer backends: rev-parse, ls-tree, cat-file, notes show). Probed with git 2.56.1: no hostile .git/config program ran. Proposed defence in depth: GIT_CONFIG_COUNT overrides in ChildEnvironment.

Not findings, recorded in the doc: hard links, case-insensitive comparison on case-sensitive volumes, the pid-reuse window, and log injection in the local log. Already tracked: #228, #258, #249, #256. The accepted N1, N2, N3, N5, P1 and reflection gaps are not reopened.

Merge condition for PR #265: "Closes #61" is true only after #250 merges and the PO accepts deferring #261 to #264. The PR body states this at the top.

##### 12-20 19:49:14 Ripley (review): REJECT at d37c866
**By:** Ripley
**References:** #265, #61, #263, #250, #261, #262, #264, Bishop, SEC-08

One required change, R1. Everything else passes, and CI is green on all three systems.

R1: the review doc's F3 row and the PR body bound the follow as "anything below home except home itself". SquadRootResolver.FollowableIdentity refuses only four things: a disk root, a volume root, home itself, and folders above home. So folders outside home are followed too. SquadRootResolverTests already relies on this: its followed team sits outside the fake home. #263 states the boundary correctly. Fix F3 in the doc, the matching attempts-table row and the PR body, and name what is shown: the fixed list read straight from the resolved squad folder. The severity and class stay the same.

Sound:
- Coverage of every #61 task and acceptance criterion.
- All 61 cited test names exist on cf3fd07 and carry the row's SEC trait, except the one untagged process-reach scan, which the doc flags.
- Spot-checked bodies prove their rows.
- B1 blocks M3 under decision 1g.
- F3 is defensibly deferred. SEC-08 is met as written, risk 9 set this boundary, reads stay on the SEC-06 list and confined under SEC-07, and they are shown only on the local screen.
- F1 is defensibly deferred. SEC-04, T-P2 and WB-049 name only relative and empty entries and the working directory.
- Code claims match main.

Advisory A1: the doc gives no roster cap (team.md 256 KiB, squad.agent.md 512 KiB).

Comment: https://github.com/cwoodruff/squad-workbench/pull/265#issuecomment-7893378944

##### 12-20 20:07:54 Ripley (re-review): REJECT at 2fae73c
**By:** ripley
**References:** #265, #61, #263, kane, bishop

One required change (R1). In the attempts-table row of docs/security/m3-file-access-and-spawning-review.md and in the PR body's F3 row, ".github/agents/squad.agent.md ... there" places the file in the followed Squad folder. The roster reader actually reads it from the followed team folder: TryUnderProjectDirectory, where ProjectDirectory = teamReal = AcceptedRoot. That folder is the parent of the Squad folder when the Squad folder is nested, as in linked.json. The doc's F3 row is correct. Both other places must match it, because the PO is confirming F3 against this wording.

Verified correct:
- The boundary (FollowableIdentity) in all four places. The cited tests exist under SEC-08, and the team folder in them is outside the fake home.
- The fixed document list.
- Kane's squad.agent.md addition, in the F3 row.
- Kane's case where a folder holding team.md becomes the Squad folder. Squad 2.0.0 resolveTeamSquadDir returns that folder, and the app gives zero segments, so squadDirectory = teamReal.
- The caps: 64/256/256/512 KiB. This closes A1.
- The PO acceptance wording in the PR body, which matches the coordinator's record.
- The scope: 3 lines. F3 severity and class are unchanged.
- CI: 11/11 checks green.

Comment: https://github.com/cwoodruff/squad-workbench/pull/265#issuecomment-7893660557

##### 12-20 20:20:02 Ripley (re-review 2): APPROVE at 8572d73
**By:** Ripley
**References:** #265, #61, #263, #250

APPROVE at 8572d73 (Brett revising; Bishop and Kane locked out). R1 is closed: the attempts-table F3 row and the PR body's F3 row both say .github/agents/squad.agent.md is read from the followed team folder, which is the parent of the Squad folder when that folder is nested. Both match the findings-table F3 row and the code (TryUnderProjectDirectory points to teamReal). The PR body records the PO's 2026-12-20 confirmation that F3 stays in M4 under the corrected boundary, and that matches the coordinator's inbox record. The trimmed merge-order sentence is accurate: condition 2 is met, condition 1 (#250) is still open, AC 2 is unchecked, and the body says not to merge. Scope: 2fae73c..8572d73 changes one line in the review doc, and checklist.md is unchanged. CI: 11/11 green. The PR still depends on #250 before it can close #61, which the body states; it is not a gap in this PR. Comment: https://github.com/cwoodruff/squad-workbench/pull/265#issuecomment-7893847717

#### PR #266 (Lambert and Parker, #57): configured hosts and the New session Copilot warning

##### 12-20 20:58:49 Bishop (security review): APPROVE at ef8552a
**By:** Bishop
**References:** #266, #57, #250, Parker, Lambert, Ripley, SEC-07, SEC-10, risk 13, 1b

PR #266 (#57 WB-057) security review at ef8552a (7e02fe3 Lambert, a1ec85b Parker, ef8552a Lambert): APPROVE.

Core: SquadClientsReader's only dependency is ISquadConfigReader. It uses ForLocalProject (RealPath of the marker, ProjectLocal) and opens only .squad/config.json, through ConfinedFile (SEC-07). It does not follow teamRoot, runs no health and starts no process (risk 13, 1f). SquadClients carries only Status and Clients (1b). The implementation is internal and pinned. Guard (b) is a live ProcessReach walk.

New session: the read starts only after a Found Squad detection, runs in Task.Run on a CTS linked to the screen, and is cancelled by a new folder and by Dispose. A stale result is dropped. The read is not part of IsChecking, CanStart or StartAsync. Any failure or a non-Read status means no warning. SEC-10: only fixed text and the command are shown, never a host name.

Pins: the extra Gated, Roots, PinnedTabNamers and PinnedTabUses entries open no read path. They tighten the check.

My mutants: M1-M3, M5-M7, M9-M11 and R1-R3 were all killed with no hang. M8 survives as an equivalent mutant (the stale drop covers it). M4 (TeamRoot added to SquadClients) survives the full suite. That is advisory only: nothing requires a member-set pin.

CI is 11/11 green. Local run: 2861 total, 0 failed, 40 skipped.

The Squad tab's move to ISquadClientsReader after #250 merges is to be reviewed from the range-diff. Comment 7894431235.

##### 12-20 21:23:17 Kane (test review): REJECT at ef8552a
**By:** Kane
**References:** #266, #57, Lambert, Parker, Ripley

REJECT.

Required:
- R1: a read in NewSessionViewModel.Dispose gets through the new pinned edge MainWindowViewModel -> NewSessionViewModel.Dispose, and no test catches it. The screen is gated, so the scan doesn't look at its body. ClosingTheScreenCancelsTheRead checks only Calls[0].Token.
  - N3a (a Task.Run re-read of the detected project) survives the NewSession-related classes, MainWindowTests, SessionTests and SessionStopperTests, and the whole Architecture namespace.
  - N3b (a synchronous read) also survives.
  - Dispose runs on the session-start path, when Start navigates to the detail. On #247, E7 (the same shape) was killed.
  - Fix: assert that closing the screen starts no read, using a fake that fails on any call after close, and show that N3a and N3b fail.
- R2: NewSessionHostsTests.PumpUntil does Thread.Sleep(5) against a 10 s DateTime deadline that fails the test. That is the wall-clock polling rejected as R2 on #247, and the same helper named there as flaky. The wait must wake on the event itself.

Holds:
- The AC 1-3 and (a)/(b)/(c) mapping.
- Killed: N1a, N1b, N2, N4 (guard (c) only), N9, N10-N12, N15-N17, and B1-B7, B10, B11.
- N5 (a fire-and-forget read at Start) survives, and nothing forbids it.
- All 14 new pins are exact names, and each removal fails its test. Ungating fails 5 tests.
- Parker's X1, X2 and X3 are sound.
- There are no regressions, and CI is green on 11 of 11.
- Both fixes are test-only. Someone other than Lambert should revise.

Review: https://github.com/cwoodruff/squad-workbench/pull/266#issuecomment-7894818511

##### 12-20 22:28:40 Kane (test re-review): REJECT at 57da16a
**By:** Kane
**References:** PR #266, #57, Ripley, Lambert, Bishop

R3 required: ScheduledTaskTracker's self-check (a synchronous Task.Run probe, Scheduled >= 1) proves only TaskScheduled. Losing TaskCompleted or TraceOperationEnd hits the hang guard, so those fail closed, but losing TraceOperationBegin fails open. With the TraceOperationBegin case dropped (NOBEGIN), BASE passes and N3f, N3g, K3, K4 and K6 survive, while the PR and the class remarks say "a runtime that stops raising these events fails the test". Fix: add an async probe (for example Task.Run(async () => await Task.Yield())), count TraceOperationBegin under the marker, assert it is at least 1, and show that NOBEGIN fails.
R1 is otherwise closed. N3a and N3b are killed and fail closed. K1 (QueueUserWorkItem), K2 (new Thread), K3, K7 and K9 are killed, 20/20 where repeated. K5 (a raw Timer read) survives 20/20; I accept it as a stated, inherent residual, because R2 forbids a timed wait.
R2 is closed. RunUntil waits on its signal and doesn't poll. W1: 6 tests fail at the hang guard.
Nothing weaker: the change is tests-only, src/ is unchanged, and CI is green on 11 of 11.

##### 12-20 23:48:37 Bishop (security re-review): APPROVE at b4a8d57
**By:** Bishop
**References:** #266, #57, #250, #267, Ripley, Lambert, Parker, SEC-07, SEC-08, SEC-10, risk 13

Re-review after the rebase onto main 4d437bd. Range-diff checked locally: commits 1 and 3 differ from before only in context lines, commits 2, 4 and 5 are identical, and 4 and 5 are still test-only. Commit 6: the Squad tab reads hosts through ISquadClientsReader only in LoadAsync, after ResolveAsync returns, and always for the detected project, never the resolved root, so teamRoot is not followed. After a resolver failure it starts no read and shows Unknown with no warning. For Linked(null) it reads only the project's own config, which ruling section 2 allows. Only a Read status can warn. Refused, Unreadable or an exception show Unknown, and a cancellation posts nothing. SEC-10: host names go through ApprovalText.MakeVisible. Pins: two exact boundary names were added, plus PinnedHostsCallers=[SquadTabViewModel.LoadAsync]. No pin from #250 is weaker. My 9 mutants were all killed (B1 to B9). CI 11/11. Local run: 3182/0/40. Advisories: A1, the name-based caller pin can be evaded by an overload, but behaviour tests kill that. A2, the detail-screen read-nothing test does not check FakeSquad.Hosts.Projects, which is covered elsewhere. Comment 7896987650.

##### 12-20 23:58:22 Kane (test re-review 2): REJECT at b4a8d57
**By:** Kane
**References:** #266, #57, #250, Ripley, Parker, Lambert, Bishop

R3 is closed. Each of the four event drops is killed: NOSCHED and NOBEGIN fail fast; NOCOMPLETED and NOEND fail at the hang guard, which fails closed. CROSS+NOCOMPLETED survives, which shows the per-kind keys are what kill NOCOMPLETED. The range-diff changes only context lines (commits 2, 4 and 5 are identical).

R4: the token reaching the tab's hosts read (`_clients.ReadAsync(project, ct)`) is covered only by the 60 s hang guard. H1 (None) and H1c (a CTS that is never cancelled) fail only AHostsReadCancelledByClosingTheTabChangesNothing, at 62 s. H1b, the token mutant in the Linked(null) branch, survives. This is the #250 R1/R2/R3 standard. Required: a fast token check (CanBeCanceled before Dispose, IsCancellationRequested after) for both reads.

R5: E1 is a delegate written in LoadAsync and invoked from Dispose after the tab has loaded. It passes the load-path pin and all 91 tests. DisposingTheTabReadsNoHosts disposes only before the tab is opened, and FakeSquad.Calls no longer sees hosts reads. This is the standard R1 set for New session on this PR. Required: a test that disposes a loaded tab, or one with a read in flight, and fails on any hosts call after close.

What holds: H3 to H8 fail fast. E4, E5, E6 and P1 are killed. Waits are event-based. Nothing is weaker. CI is green.

Advisory: H2 (ShowHostsAsync not in WhenAll) survives.

Comment: https://github.com/cwoodruff/squad-workbench/pull/266#issuecomment-7897126516

##### 12-21 00:49:00 Kane (test re-review 3): APPROVE at 73b53f9
**By:** Kane
**References:** PR #266, #57, Brett

Delta b4a8d57..73b53f9 (Brett, tests only). R4 closed: DisposingTheTabCancelsAnInFlightHostsRead kills every never-cancelled token mutant at both call sites (None, default, fresh CTS, linked over None, linked over fresh CTSs, 1 h timeout CTS) in under 2.5 s. Linked over ct is equivalent. R5 closed: DisposingALoadedTabReadsNoHosts kills E1, E1b and delegate evasions through Task.Run, ContinueWith, PostAsync, a ct capture and invoke-then-clear, in both branches, 20/20 for Task.Run and ContinueWith. FakeClients Close/Tokens are sound. Only doc-comment lines were removed, and AHostsReadCancelledByClosingTheTabChangesNothing is unchanged. CI is 11/11. Waits are event-based. Advisory: timer-deferred reads (raw Timer 50 ms, Task.Delay(1).ContinueWith) survive. They are the same class as the K5 residual, accepted because timed waits are ruled out. H2 remains Brett's advisory. Comment: https://github.com/cwoodruff/squad-workbench/pull/266#issuecomment-7897974394

##### 12-21 01:04:22 Bishop (rebase check): APPROVE at aabf6b1
**By:** Bishop
**References:** PR #266, PR #268, #57, Brett, Kane

The rebase of #266 onto 88ae726 (after #268 merged) leaves the security picture unchanged.

How I checked: I compared each PR's +/- lines before and after the rebase, on src/ and on SquadReadIsolationTests.cs. For #266 that was 4d437bd..73b53f9 against 88ae726..aabf6b1. For #268 it was 4d437bd..88ae726 against 73b53f9..aabf6b1. All four interdiffs are empty.

- SquadTabViewModel: the hosts read (_clients.ReadAsync(project, ct)) still happens only in LoadAsync, after resolve, on the detected project. RosterChanged is still raised only in LoadRosterAsync.
- Pins from both PRs are present and not weakened: #268's PinnedTabUses add_/remove_RosterChanged and PinnedRosterRaisers; #266's ISquadClientsReader boundary names and PinnedHostsCallers.
- MemberStripTests.cs:381 is a test-only arity fix (it passes squad.Hosts).
- b4a8d57..73b53f9 is test-only (SquadHostsTests, SquadTabFakes).
- Tests: the targeted filters ran 110 tests locally, all passed. CI is 11/11 green.

PR comment: https://github.com/cwoodruff/squad-workbench/pull/266#issuecomment-7898243743

##### 12-21 01:05:22 Kane (rebase check): APPROVE at aabf6b1
**By:** Kane
**References:** PR #266, PR #268, #57, Brett

Brett's rebase of #266 onto 88ae726 (#268) changed only conflict resolution.
1. SquadReadIsolationTests: PinnedRosterRaisers and its test are byte-identical to #268. PinnedHostsCallers, its test and TabMethodsUsing are byte-identical to 73b53f9. PinnedTabUses is the union of both lists. The ISquadClientsReader names are present.
2. MemberStripTests:381 only passes squad.Hosts in the new slot. The test never opens the tab, so it still proves only that strip availability follows the runtime's attribution.
3. My range-diff matches Brett's. 1, 2, 4, 5 and 7 are '='. The only inner-marker change in 3 and 6 is the MemberStripTests hunk. SquadTabViewModel's change against 73b53f9 is exactly #268's change.
4. At aabf6b1, both pins plus SquadHostsTests and MemberStripTests: 69/69 passed. M-RAISE (a raise in Dispose) is killed only by the raiser pin. M-HOSTS (a hosts read in Dispose) is killed only by the hosts pin.
PR comment: https://github.com/cwoodruff/squad-workbench/pull/266#issuecomment-7898260340

#### PR #267 (Lambert and Parker, closes #250): Squad tab root through ISquadRootResolver

##### 12-20 21:24:58 Bishop (security review): APPROVE at 2e562a7
**By:** bishop
**References:** #267, #250, #61, #266, lambert, parker, risk 13, SEC-08, SEC-10, decision 1b, decision 1f, decision 1g

PR #267 (#250; Lambert App 09210fc/bd1cecd, Parker Core 2e562a7). APPROVE. This closes #61 blocker B1 once the PR merges.
- Risk 13: ResolveAsync is called only in LoadAsync, which runs only through StartLoad and only when IsOpen is set. The method pin kills a direct call in DetectAsync, a local function in DetectAsync, and a call in Dispose. A same-named overload or a nested-type LoadAsync gets past the pin, which matches by name only, but 12 behaviour tests kill both (advisory A1).
- Followed root: ProjectDirectory is the team root, so roster, config, documents and health all read under it. Not followed: the explanation is escaped and nothing is read. Fail closed: a throw, a null answer or a mismatched Source each read nothing. All of these were mutant-killed.
- ForLocalProject is internal. No App or Cli caller remains. ForLocalProjectStaysInternal kills the public mutant.
- 17 compiling mutants, none hung. CI 11/11 green at 2e562a7. Local run: 3109/1/40. The one failure is SessionFeedTests.TheUiStaysResponsiveWhileAStreamRuns, which this PR does not touch and which passes 3/3 alone (advisory A2, no issue filed for it).
- Comment 7894843799.

##### 12-20 22:00:59 Kane (test review): REJECT at 2e562a7
**By:** Kane
**References:** #267, #250, Lambert, Parker, #213

Review comment: https://github.com/cwoodruff/squad-workbench/pull/267#issuecomment-7895385522

Required:
- R1: In LoadAsync's Linked(null) branch (new), remove `_root.TrySetResult(resolution)`. Both Linked(null) tests then fail only at the 60 s hang guard (121.7 s in all). This is the same class of hang Lambert fixed for the catch mutant. Loading.IsCompletedSuccessfully cannot see it.
- R2: In the fail-closed branch, remove `_root.TrySetResult(null)`. The four new AResolverWithoutAReadableRootReadsNothing cases (throws, null, and both source mismatches) and AnUnresolvableSquadDirectoryReadsNothing then fail only at the 60 s guard (301.5 s in all). AnUnresolvable already behaved this way at cf3fd07. The theory cases and the null and mismatch branches are new, so the #213 rule applies: fails, not hangs.
- R3: #250 specifies `ResolveAsync(project, ct)`. Replacing ct with CancellationToken.None survives all 68 tests. No test proves that disposing the tab cancels an in-flight resolve, which can start squad health.

What holds:
- Every #250 checkbox maps to a test that proves it.
- The new pin kills lambdas, async lambdas, static lambdas, local functions (sync, async and static), helpers (private, async, iterator, generic constrained, generic nested, nested class), the constructor (direct, Task.Run, method group), Dispose (direct, Task.Run), the factory (Create, field initializer), Update, the IsOpen setter, StartLoad and ReadDocumentAsync. All fail in under 2.3 s, with no hang. The existing type-level pins kill top-level App helper and extension types.
- Two survivors, killed by the behaviour tests: an overload named LoadAsync, and DetectAsync calling the real LoadAsync. Both are stated limits.
- Parker's pin fails for public, and for protected internal once CS0628 is suppressed.
- Nothing is weaker than at #247 or #260. CI is green on 11 of 11.
- Flake: not reproduced in 4 Release Workbench.Tests runs (2885/0) or 2 Debug solution runs (3098/0).

##### 12-20 22:35:59 Bishop (security re-review): APPROVE at af2a226
**By:** Bishop
**References:** PR #267, #250, Brett, Kane

Delta 2e562a7..af2a226. RootForDocuments is an internal, read-only view of the readonly _root TaskCompletionSource. It does not expose the TCS, runs no read or resolve, and is called only from tests (the only InternalsVisibleTo is Workbench.Tests). Risk 13, SEC-07 and fail-closed are unchanged. FakeSquad.ResolveWith and DisposingTheTabCancelsAnInFlightResolve are test-only and make the SEC-08 pin stronger. No assertion was weakened. CI is 11/11. Local run: 2888/0/28. No advisories. Comment 7895918443.

##### 12-20 22:47:53 Kane (test re-review): APPROVE at af2a226
**By:** Kane
**References:** PR #267, #250, Brett, Lambert, Parker, Bishop

R1, R2 and R3 from my review at 2e562a7 are closed by Brett's revision.

R1 and R2: N2 (the Linked(null) branch never settles _root) and N1 (the fail-closed branch never settles _root) now fail with an assertion in about 1.5 s. Before, they ran until the 60 s hang guard, which took 121.7 s and 301.5 s. S4, S5 and S9 (the documents are released with the wrong value) are killed. S6 and S8 survive but are equivalent.

The hook: SquadTabViewModel.RootForDocuments is internal and getter-only, and it returns _root.Task, not the TaskCompletionSource. Nothing in src/ uses it. It follows the existing Loading and Detection hooks, and only Workbench.Tests can see it.

R3: the resolver's token was replaced with None, default, a new CTS, a linked source over None, a linked source over fresh sources, and 1 h and 30 s timeout sources. DisposingTheTabCancelsAnInFlightResolve kills every one. A linked source over ct is equivalent. A None token for Task.Run, and a Dispose without Cancel, are killed too.

Waits: no sleep, delay or clock read was added. Settle calls ManualUiDispatcher.RunUntil, which waits in Task.WaitAny on the posted event or the task.

Nothing is weakened: the tests are only added to. CI is green on 11 of 11.

Advisories:
- S3: if the success branch never settles _root (pre-existing from #247), the build fails closed, but only at the hang guard: 7 tests, 420 s.
- S7: Dispose not settling _root survives. It is equivalent, because document reads wait with WaitAsync on the cancelled token.

#### PR #268 (Lambert, #58): member strip with roster matching

##### 12-21 00:01:57 Parker (Core review): REJECT at a0dd96e
**By:** Parker
**References:** #268, #58, Lambert, Ripley, SEC-10

R1: TranscriptRecorder.MemberNameOf takes the dispatch name from MemberAttributor.NameOf and stores it raw (no SecretRedactor, no length bound) in TranscriptEntry.MemberName on every member entry, and JournalRecord writes it as memberName. Probe: a name of ghp_ + 36 A + 20000 x shows as *** in Dispatch.MemberName but stays raw (20,040 chars) on the bash entry. Fix: run the name through Bounded/Prepare and add a test. R2: ActiveMembers ends a member only on subagent.completed/failed, so a missing end event (an abort, a dropped event) leaves the member shown as working until the session ends. Spike B names the task call's tool.execution_complete as what closes a dispatch (seq 644 and 665 in the fixture, same tool call id). Fix: end on that ToolCallFinished, and add a test where the fixture's subagent.completed is missing. Checked and fine: overlap, unmatched end, no tool call id, overflow, unnamed members, coordinator not marked, Dispatch not journaled, fixture timeline 08.755/08.756/15.368/16.099 matches the raw stream through the real translator and recorder, CI green. Advisory (pre-existing): the translator puts AgentName ("general-purpose") in Dispatched.AgentId. #268 does not use it; it needs its own issue. Comment: https://github.com/cwoodruff/squad-workbench/pull/268#issuecomment-7897179773

##### 12-21 00:03:11 Bishop (security review): REJECT at a0dd96e
**By:** Bishop
**References:** #268, #58, Lambert, Parker, Ripley, SEC-10, NFR-10

Blocker B1, check 4: TranscriptRecorder.MemberNameOf fills TranscriptEntry.MemberName from MemberAttributor.NameOf. That value is the raw model-supplied AgentDisplayName, which is not redacted or bounded. JournalRecord.Entry writes it to disk as memberName on every member entry. On main this path never fires, because the translator always gives RuntimeMember(agentId, null).

I checked this with a throwaway test:
- A ghp_ token in the name lands unredacted (T-L2 / NFR-10).
- A 200k-character name stays 200k characters.
- A name over 1.1 MB makes JournalRecordTooLargeException escape Journal(), because its catch only shortens Text, and that fails the session.

Required: apply Prepare/Bounded to the marked name, and add fail-first tests for redaction (entry and journal), for the bound, and for "a name over MaxRecordBytes does not fail the session".

Everything else passes:
- SEC-10 labels, the fixed match note, and the raw case-insensitive match.
- Risk 13: the event is raised only in LoadRosterAsync's post, and there are exactly two new PinnedTabUses entries.
- The strip hides as required and coordinator entries stay unmarked.
- My mutants: 11 killed, none hung; X8 is equivalent.
- CI 11/11.

Comment: https://github.com/cwoodruff/squad-workbench/pull/268#issuecomment-7897198685

##### 12-21 00:09:26 Kane (test review): APPROVE at a0dd96e
**By:** Kane
**References:** PR #268, #58, Lambert, Ripley

#58 member strip with roster matching (Ripley's ruling (a)). Of 57 mutants, 50 were killed, each in about 2 s with no hang-guard runs; 2 did not build. The 5 survivors are: E12/E13 (accepted below), S4 and P3 (equivalent), and A9 (not asked for by anything). Pins: SquadReadIsolationTests is +37 -0, with exactly two PinnedTabUses entries plus PinnedRosterRaisers. TheSquadTabRaisesRosterChangedOnlyFromItsRosterLoad kills raises from the ctor, Update, DetectAsync, Dispose, StartLoad and the IsOpen setter, and through lambdas, local functions (async too), static or nested helpers, iterators and delegate properties. Same-name overloads (E1/E2) are killed by TheTabRaisesAFrozenCaseInsensitiveSetOfTheNonNullIds. E12/E13 (a delegate captured inside LoadRosterAsync and invoked later) survive, and I accept them: they meet the ruling's definition of a raiser and cannot fire before the load. Missing unsubscribe: the subscriber-list check is sound and kills R9/W1/W2. Lambert's statement that behaviour cannot show it is wrong, though: PostAsync does not check cancellation, so a real roster post can land after Dispose, and my probe proved it. Advisories: add the real-post test; run the risk-13 test with Partial attribution (DetailRig uses None); cover a status change after the roster has arrived. Equivalent mutants: S4 (raw vs escaped match, given the SEC-11 Id pattern) and P3. CI is 11/11 green.

##### 12-21 00:41:33 Bishop (security re-review): APPROVE at 89dde65
**By:** Bishop
**References:** PR #268, #58, Ripley

Delta a0dd96e..89dde65 (Ripley). B1 is fixed: MemberNameOf runs Bounded (redact, then cap), and the Journal() fallback cuts the member name as well as the text.

My probes:
- ghp_ secret: absent from the mark, the dispatch name, the strip copy, the label and the raw journal.
- 200k name: capped at 100,012.
- Over 1 MiB (1.2M chars, and control-char escapes over a record): the session stays Running and the name is cut to 25,012.
- Withheld path (30M chars): only the notice reaches the strip, the mark, the label and the journal.

The ToolResult end rule matches only an ordinal-equal ToolCallId, so nobody can clear or spoof another member. SEC-10, risk 13, the pins and attribution hiding are unchanged. CI is 11/11, and the local run passed 90/0. My mutants Y1-Y5 and Y8 were killed.

Advisories:
- A1: case-insensitive and prefix id mutants survive. The code is correct, and the line predates this delta.
- A2: the name is re-redacted on every entry, about 1.6 s each for a 30M-char name.

Comment 7897852814.

### 2026-12-21: Inbox merge: M3 exit reviews (Kane, Bishop, Ripley), PO M3-exit decisions, M4 re-baseline and M3 sign-off (#62 closed), PR review verdicts (#268 post-merge Core, #270)

#### PO decisions

##### 12-21 01:50:19 PO M3-exit decisions: diff LF as real breaks; close #66; follow-ups count in milestones (#251); one bundled spec-change PR
**By:** coordinator
**References:** #62, #66, #251, #252

Chris Woodruff (PO), 2026-12-21, answering Ripley's M3 exit step 3 questions on #62:
1. Approval-card diffs: a line feed renders as a real line break (its own row). CR, U+2028 and other separators stay escaped. Needs a one-line spec change in 2.11 and an implementation issue in M4.
2. #66: close as not planned (the runtime cannot change model or mode, per ADR-0004).
3. #251: follow-up and retro issues count as milestone scope even without a Part 4 block. Ripley updates spec section 1.9 accordingly; this unblocks #252.
4. One bundled spec-change PR covering the two section 2.14 linked-team gaps (hosts from the project's own clients; unfollowed linked team shows no roster), the M2 items never opened (stop-during-start sequence, journal outcome rules), plus items 1 and 3 above. PO merge counts as approval.

Still open for the PO at the time: whether go:needs-research issues are included in the M4 bulk go:yes release (answered at 02:16:44 below: they are held out).

##### 12-21 02:16:44 PO M4 re-baseline: Windows #262 part and #248 to M5; fold #164; release M4 after M3 sign-off, holding go:needs-research issues out
**By:** coordinator
**References:** #62, #262, #248, #164, #73, #76

Chris Woodruff (PO), 2026-12-21, on the WB-062 re-baseline task (#62):
1. Split the Windows job-object part of #262 into a new M5 issue; move #248 (Windows-only flake) to M5.
2. Fold #164 into #73 or #76 (whichever fits) and close #164 as a duplicate with a link.
3. Release M4 (bulk go:yes plus release message) after the PO signs off M3.
4. The M4 release skips go:needs-research issues (#248, #249, #251, #252, #253, #256, #259, #271); each gets go:yes only after its research is done and the PO approves.

Also on 2026-12-21: PO checks A to E passed (#62 comment 7899417795); F deferred until the Copilot quota resets on January 1.

##### 12-21 02:19:07 PO sign-off: M3 is complete (#62 closed)
**By:** coordinator
**References:** #62

Chris Woodruff (PO), 2026-12-21: "M3 is complete". Posted on #62 as the PO's written statement; #62 boxes ticked and closed. Check F (live Working-now strip, #58 evidence) follows after the Copilot quota resets on January 1. M4 release (bulk go:yes, holding go:needs-research issues out) is authorized after this sign-off per the PO's re-baseline decision; who runs it is pending the PO's answer.

#### M3 exit review (#62, WB-062) at main 6b9c4ac

##### 12-21 01:38:22 Kane (step 1/4, evidence): GAPS (PO-CHECK only, no automated gap)
**By:** Kane
**References:** #62, #48, #268, #218, #269, Bishop, Ripley

#62 step 1/4 posted: https://github.com/cwoodruff/squad-workbench/issues/62#issuecomment-7898801714. Main 6b9c4ac; CI, repeat-run and heartbeat green on all three systems. Local Release run: Workbench.Tests 3015 total, 0 failed, 28 skipped; Copilot.Tests 216 total, 0 failed, 2 skipped. Spec 3.2 rows (roster, documents, models, hosts, state backend, health, linked, fixture coverage) are MET with named tests. The only open rows are the PO's real-project checks (checklist A-F) and the PO's decisions. Open in M3: only #62. Flakes #248, #259 and #232 are all in M4. Gate exceptions: #268 (Parker approved the merged commit 89dde65 after the merge) and #218 (merged over Bishop's CI-only REJECT; #233 fixed since). Advisory: checklist rows SEC-08 (the #250 text is stale), SEC-09 ("Not started") and SEC-11 ("Test written") lag the code, so Bishop should update them. This repo's .squad counts as a real Squad 2.0 project, but checklist A uses a disposable copy because of WA10. The "Working now" strip check (F) needs a live Copilot session and quota.

##### 12-21 01:44:22 Ripley (step 3/4, technical): PASS-WITH-PO-ITEMS
**By:** Ripley
**References:** #62, #48, #247, #260, #265, #266, #267, #268, #218, #250, #251, #66, #262, decision 1b, decision 1g, decision 1h

#62 step 3/4 at main 6b9c4ac (CI green). Comment: https://github.com/cwoodruff/squad-workbench/issues/62#issuecomment-7898898420

Consistency: #247, #267, #266, #268, #260, #265 and #218 are consistent with 3.2, 2.18, 2.19, the ADRs and the decisions. No architectural regression. The 1b/1g interim is closed: ForLocalProject is internal and the App has no caller.

Decisions 1b, 1g and 1h match main. One cosmetic 1g path note: MemberStripViewModel is at ViewModels/ (not ViewModels/Sessions/), and dispatch tracking is Core Sessions/ActiveMembers.cs. No contract is affected and no amendment is needed.

Spec change needed (non-blocking, M4, owner Ripley, not opened). Two 2.14 "Linked and external teams" refinements:
- (1) `clients` is read from the project's own config, also for a linked team;
- (2) an unfollowed linked team shows no roster ("Nothing is read"). The current spec text says it shows the capabilities-block roster.

The PR should be bundled with the carried-over M2 items, which were never opened: the stop-during-start sequence and app-wide start refusal, and the #194 journal outcome rules.

No spec change needed for:
- roster matching and its labels (ADR-0004 MemberAttribution, item 14, ruling (a));
- member-name redaction (TranscriptRecorder's existing contract);
- a task result ending a member (Spike B member-dispatch row).

Re-baseline input for the PO:
- Close #66 as not planned (ModelSelection is false).
- Split the Windows part of #262 into M5.
- Move #248 to M5.
- Fold #164 into #73/#76.
- The PO rules on #251 first.
- Front-load the orphan class (#64, #203, #249, #256, #262) and the research on #259/#232.
- Start #76 after the quota returns.
- Fix labels on 17 follow-ups.
- Before the bulk go:yes, resolve go:needs-research on #248, #249, #251, #252, #253, #256 and #259.

Recommendation: release M4 after the M3 sign-off.

Open PO question: diff line breaks on the approval card (recommend real breaks per LF only, in their own rows). (Answered by the PO at 01:50:19 above.)

##### 12-21 01:47:00 Bishop (step 2/4, security): PASS-WITH-PO-ITEMS
**By:** Bishop
**References:** #62, #270, #218, #268, #263, #264, Kane, Ripley, Parker

#62 step 2/4 at main 6b9c4ac (CI green). Comment: https://github.com/cwoodruff/squad-workbench/issues/62#issuecomment-7898940898

- Merged-equals-reviewed: #247, #260, #265, #266, #267 yes at merged heads (#247 Core patch identical between Parker's 5a2ccae approval and 7329c71).
- #218: confirmed. The REJECT at 2f02b8c was CI-only (macOS repeat-run, #233, fixed by PR #238); the code is unchanged on main since the merge. Correction to Kane: since 40bc862, the macOS repeat-run on main failed twice (05300b5, 4d437bd), both on SessionStopperTests.StopDuringStartingFailsTheSessionWithStoppedBeforeStartAndLeavesNoProcess. That is an assertion race in the test, not a timeout and not a product fail-open. It has no issue yet (A1).
- #268: confirmed (Parker and Bishop approved 89dde65, the merged head). Correction: Kane's test approval is at a0dd96e. Kane did not review the B1 delta; Parker and Bishop did.
- Risk 13 / SEC-07: session start reads no Squad file and runs no health. New session reads only the project's own config.json (amended decision 1b), outside IsChecking, CanStart and StartAsync. The tab reads only on LoadAsync. All pins from #250, #266 and #268 are present. Local run of SEC-04/07/08/09/11/12 tests: 649/0/16.
- #265: B1 closed by #267. F1, F2 and F4 unchanged. F3 is now live in the UI since #267 (setting has no UI control yet). A2: a followed team's squad health runs with the followed folder as its cwd. Recommend adding a line to #263 and #264.
- Checklist drift: docs PR #270 (squad/62-checklist-sync, fa2c7b6) updates the SEC-08, SEC-09 and SEC-11 rows. Refs #62, does not close it. Needs a non-Bishop reviewer. The Gaps-table SEC-11 row is left for Ripley.
- PO watch items: set followExternalSquadState back to off after B; B2 health should be compared against $T, not $L; B3 must not follow; C needs state-backend Pass; check for leftover squad/git processes (F2).

#### PR #268 (Lambert, #58): post-merge Core re-review

##### 12-21 01:24:44 Parker (Core re-review): APPROVE at 89dde65
**By:** Parker
**References:** #58, PR #268, Ripley, Lambert, Bishop

Delta a0dd96e..89dde65 (Ripley's d7f38fc, 8d5fbb1, 89dde65). R1 fixed: MemberNameOf goes through Bounded (redact then cap) for both name sources. The Journal() fallback cuts text and name to 25,000 chars + marker, so a name larger than a record cannot fail the session. The redactor timeout path withholds the whole input (length only), which is safe. R2 fixed: a ToolResult with the dispatch's tool call id ends the member, while other ids, a null id and ToolCall entries end nobody. The fixture timeline is unchanged, and the test with subagent.completed removed is real. The 89dde65 CI test fixes (FileShare read on Windows, control-character overflow) are not weaker: a probe shows the raw file holds the mark, and the overflow test fails under every fallback mutant. 13 mutants, all killed. No Journal/ changes. Local: Sessions+Journal 399/399, WB-058 53/53. CI 11/11. Review: https://github.com/cwoodruff/squad-workbench/pull/268#issuecomment-7898583981

Per the PO's fix-forward decision on the accidental merge (see the 2026-12-21 PR #268 entry above), Parker's APPROVE means no action is needed.

#### PR #270 (Bishop, then Brett and Kane; refs #62): SEC-08/09/11 checklist sync

##### 12-21 01:49:33 Ripley (docs review): REJECT at fa2c7b6
**By:** Ripley
**References:** #270, #62, #271, Bishop, Kane

PR #270 (Bishop, SEC-08/09/11 checklist sync, #62) REJECT at fa2c7b6. Comment: https://github.com/cwoodruff/squad-workbench/pull/270#issuecomment-7898970404

Verified against main 6b9c4ac: all 31 named tests exist, and the claimed traits are present. SEC-08 citations (#250 fixed by PR #267, #57 hosts via PR #266) are correct. SEC-09 "Passing" is supported: CI 50705212496 and repeat-run 50705212519 are green at 6b9c4ac. The SEC-11 #58 note matches the #268 ruling.

Required changes:
1. Gaps table SEC-11 entry (line 231) is stale ("Only WB-023 validates names ... Ripley: decide"). Decision: WB-051 and WB-052 apply the SEC-11 pattern, as built on main. Close the gap entry and point it to the SEC-11 row.
2. SEC-09 places TheCapIs256KiB in ConfinedFileTests.cs. It is in SquadDocumentProviderTests.cs:320.

Optional: give the files for ForLocalProjectStaysInternal (Architecture/CoreAppSurfaceTests.cs) and TheHostsComeFromTheProjectsOwnConfig (App/Sessions/SquadHostsTests.cs).

Also filed flake A1 as #271: squad, type:bug, area:runtime, go:needs-research, squad:kane, M4.

##### 12-21 02:03:45 Ripley (docs re-review): REJECT at 8e34d7b
**By:** Ripley
**References:** #270, #120, WB-051, WB-052, WB-062, Brett

Delta fa2c7b6..8e34d7b (Brett, docs-only, +3/-3) against main 6b9c4ac. Comment: https://github.com/cwoodruff/squad-workbench/pull/270#issuecomment-7899210461

Fixed: the SEC-11 gap is closed and records the ruling that WB-051 and WB-052 apply the pattern. All six WB-051/WB-052 tests carry the SEC-11 trait on main. TheCapIs256KiB is now under SquadDocumentProviderTests.cs. The SEC-08 file names (CoreAppSurfaceTests.cs, SquadHostsTests.cs) are correct.

Required: in the SEC-11 detail table, line 185 (Sec11_InvalidModelNameFromSquadConfig_NotShown) still says "Proposed (see gaps)". It points at the closed gap, and the source is wrong: WB-051 AC (spec line 2405) requires it, and the tests on main are AnInvalidDefaultModelIsDroppedWithAWarning, AnInvalidOverrideModelIsDroppedWithAWarning and AnInvalidAgentNameDropsItsOverrideWithAWarning. Set it to From AC with those tests, and add a WB-052 row (spec line 2440). This follows the #120 precedent.

##### 12-21 02:16:54 Ripley (docs re-review 2): APPROVE at a879177
**By:** Ripley
**References:** PR #270, WB-051, WB-052, WB-053, Kane

Delta 8e34d7b..a879177 (Kane's revision; Bishop and Brett are locked out), compared against main at 6b9c4ac. One docs-only commit: docs/security/checklist.md, +2/-1. CI is green on a879177 (build-test and runtime-integrity on mac/win/linux, SonarCloud). repeat-run was skipped.

- Line 185 (WB-051): now From AC, matching spec line 2405. AnInvalidDefaultModelIsDroppedWithAWarning, AnInvalidAgentNameDropsItsOverrideWithAWarning and AnInvalidOverrideModelIsDroppedWithAWarning all exist in tests/Workbench.Tests/SquadContext/SquadConfigReaderTests.cs and carry the SEC-11 trait.
- Line 186 (WB-052, new row): Sec11_InvalidRosterId_ExcludedWithWarning, From AC. The wording matches spec line 2440. ATeamMdMemberWithAnInvalidIdIsExcludedFromDocumentsWithAWarning and ABlockMemberWithAnInvalidIdIsExcludedFromDocumentsWithAWarning exist in SquadRosterReaderTests.cs and carry the SEC-11 trait. Their test data includes ../../.ssh, and they assert that no other member is affected. The row name follows the SecNN_Subject_Outcome convention.
- No row still cites a SEC-11 gap. The names match Summary line 30 and Closed gaps line 242.

Not blocking, follow-up: line 130 (Sec07_RosterWithTraversalMemberName_IsRefused, WB-053) still says Proposed (see gaps) against the open SEC-07 gap. Spec line 2470 now looks like a WB-053 AC for that case, so the gap and the row may be stale.

Comment: https://github.com/cwoodruff/squad-workbench/pull/270#issuecomment-7899429481
