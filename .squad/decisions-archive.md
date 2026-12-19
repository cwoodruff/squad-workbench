### 2026-12-18: Bishop: #179 APPROVE: all four items already fixed by PR #174 (8b6ee25); close as fixed and reword the SEC-10 checklist row
**Logged:** 2026-12-18T14:21:35
**By:** Bishop
**What:** #179 APPROVE: all four items were already fixed by PR #174 (8b6ee25); close as fixed by #174 and reword the SEC-10 checklist row
**References:** #179, #174, #169, SEC-10, SEC-11, FR-23, Lambert
**Why:** Verdict: APPROVE. #179 can be closed as already fixed by #174 (commit 8b6ee25, which is on main). Checked on main at 6364616. The 68 tests in ApprovalTextTests and NeedsYouTests pass. They have to run outside the sandbox because the test host needs a socket.

1. Backslash. ApprovalText.MakeVisible (src/Workbench.Core/Approvals/ApprovalText.cs:38-45) doubles a backslash when it comes before n, t, r, u, another backslash, or a character that will itself be escaped. The mapping can be reversed. Tests: ALiteralBackslashIsToldApartFromAnEscape (10 cases), TheDisplayFormCanAlwaysBeReadBackToTheExactText (SEC-10, 5,000 random strings read back through a decoder) and NeedsYouTests.ALiteralBackslashIsNotMistakenForAnEscapedControlCharacter (SEC-10, headless).
2. Invisible characters. Every class #179 names has its own InlineData case in both theories. ApprovalTextTests:29-45 has Tag E0001, E0041/E0042 and E007F; FE00, FE0F, E0100 and E01EF; 034F; 3164, 115F, 1160 and FFA0. NeedsYouTests:484-517 checks each class on the command, title, path, URL, project and folder, and in the rendered TextBlocks. That meets "a test per class".
3. Title, paths and URLs. ApprovalCardViewModel.cs:35-43 applies MakeVisible to RuntimeKind, Title, Paths and Urls. The command goes through CommandDisplay. The accessible names and the report string use the escaped Title. The FR-23 journal (TranscriptRecorder.ApprovalRequestText) also escapes the title, paths and URLs.
4. Member names. ApprovalCardViewModel.cs:160-165 shows a named member as "Reported by the agent, not verified: " followed by the escaped name. Tested at NeedsYouTests:186 and in AMemberNameIsShownAsReportedNotVerifiedAndFollowsALaterAttribution, including on the rendered Origin block.

SEC-11 does not apply directly: the member name comes from the runtime event stream, not from a repository, so the regex is not the control here. Labeling the name as reported and escaping it is what #179 asked for.

Advisories (neither #179 nor the spec requires these):
- A. Add [Trait("Security","SEC-10")] to the two per-class theories so the checklist can cite them as tagged.
- B. Characters that look like spaces (Zs: U+00A0, U+2000-200A, U+3000) and homoglyphs are not escaped. #179 never asked for this. If wanted, track it in a new issue.
- C. TranscriptRecorder.cs:230-231 and 356 show model-supplied member names in the transcript ("Dispatched X") without the "reported" label. This is outside #179's approval-card scope. Consider a follow-up issue.
- D. No test covers title, path or URL escaping in the journaled approval entry. The code is right; a test would lock it in.

Rewording for the SEC-10 row in docs/security/checklist.md:29:
- Tests column: add InvisibleCharactersOutsideTheBasicSetAreShownAsOneCodePoint and InvisibleCharactersAreVisibleInTheCommandTitlePathUrlProjectAndFolder, marked "per-class, not yet tagged" until advisory A is done.
- Status column: change it to "Passing for transcripts and approval cards (command, title, paths, URLs, project; invisible-character classes and literal backslashes closed by #174, see #179). Space-like characters and homoglyphs are not covered (no issue yet). Squad documents are WB-056."

### 2026-12-18: Parker: S5 stop-before-claim: wait for the first turn to settle before the sweep; on timeout, hold the start lock until a late sweep runs (#187, PR #199)
**Logged:** 2026-12-18T14:24:08
**By:** Parker
**What:** S5 stop-before-claim: wait for the first turn to settle before the sweep; on timeout, hold the start lock until a late sweep runs (#187, PR #199)
**References:** #187, #186, #190, PR #199, ADR-0004, WB-036, Bishop
**Why:** The SDK spawns copilot-runtime inside the first turn, and Process.Start cannot be cancelled. A Stop that landed mid-spawn could dispose and sweep before the child existed, leaving an orphan. Decision: StartAndClaimAsync now takes the first turn's task. On abandon the order is cancel, dispose, wait for the turn to settle (bound 10 s, RuntimeSeams.TurnSettleWait), then sweep. If the turn has not settled within the bound, the sweep still runs and the error goes to the caller. The adapter-wide StartGate stays held until the turn settles and a second sweep has run, so the late sweep cannot kill another start's runtime. A stuck turn therefore blocks further starts in the process (fail closed). Stated assumption: the SDK spawns within the turn's call chain, not on a detached task. Windows and Linux: left in WB-036. I only verified the fail-closed refusal and added a test of the shipped mapping that runs on all platforms.

### 2026-12-18: Bishop: PR #199 (#187 stop mid-spawn, Parker) security review: REJECT at 9383d04
**Logged:** 2026-12-18T14:27:37
**By:** Bishop
**What:** PR #199 (#187 stop mid-spawn, Parker) security review: REJECT at 9383d04
**References:** #199, #187, #190, #46, #26, ADR-0004, Parker, Ripley
**Why:** Verdict: REJECT at 9383d04. The comment is posted on PR #199.

What holds: the sweep identifies processes by exact verified path, new since the baseline, with this process as parent. It never goes by name. In SDK 1.0.29 nothing else spawns the runtime and there is no client auto-restart. KillTree checks the start time again before it kills. Windows and Linux are refused before verify, create or send, and the tests pin the shipped mapping. Item 2 is tested. Waiting for the turn to finish within the bound closes the mid-spawn orphan.

Required:
R1. SweepWhenSettledAsync catches a late survivor and throws it away without reporting it. This contradicts the ADR-0004 addendum ("a survivor fails the stop loudly") and WB-026 ("confirming them gone"). The code comment says the survivor was already reported, which is wrong.
R2. In the late path, the sweep runs only when the turn finishes. If a child is spawned after the first sweep and the turn then never finishes, the child is never swept and outlives Stop (WB-026 AC, NFR-05). While the gate is held, the sweep must run repeatedly.
R3. While the gate is held, later starts wait on StartGate with no bound and no message. S5 says a start succeeds or is refused within 5 s. The wait must be bounded and fail with a clear RuntimeStartException, and a test must cover it.
R4. The fix rests on the SDK spawning inline on the turn's call chain. Ripley must record that in the ADR-0004 addendum, with the decompiled chain, and add it to the SDK pin-bump re-verification list.

Advisories: call Capture before checking path and parent (TOCTOU that predates the PR); report new processes whose parent cannot be read; release the spawn TCS in a finally in the gate test.

Under the reviewer lockout, Parker is locked out of this revision.

### 2026-12-18: Kane: PR #194 (#180 journal race) test review: APPROVE at baea0c9
**Logged:** 2026-12-18T14:33:49
**By:** Kane
**What:** PR #194 (#180, journal race) at baea0c9: Kane APPROVE
**References:** #180, PR #194, FR-23, WB-044, WB-035, SEC-01, #184, Parker
**Why:** Kane APPROVE on PR #194 (author Parker) at baea0c9. Verdict comment: https://github.com/cwoodruff/squad-workbench/pull/194#issuecomment-7843509210

Contract:
- #180, FR-23: every registered request is journaled with its outcome.
- WB-044: no decision is journaled without its request.
- SEC-01 / WB-035: fail-closed is unchanged. An unreported allow is journaled as Cancelled. Once the journal is closed, the session broker throws, and the adapter treats that as a deny.
- The overtaken-by-stop theory does not wait for the announcement, and it checks that the race really happened.

Evidence:
- Mutations: M1–M10 were all caught, including the reverted wiring and the missing CloseApprovals call (4 failures each).
- Repeat runs: ApprovalJournalTests ran 100 times in Debug and 100 times in Release with 0 failures.
- Full suite: Debug and Release are green, apart from the known flake #184 (CliAppTests, Release; it has no approvals and is unrelated to this change).
- CI is green on all three OSes.

Advisories (not required by #180 or any decision):
1. ADecisionBeforeTheAnnouncementIsJournaledAfterItsRequest passes with the fix reverted.
2. Closing with several approvals open is untested, so OrderBy in CloseApprovals is unproven.
3. Unreported() assumes the pump has drained. On the PumpEndWait timeout path, an Allowed resolution the Copilot adapter already published could be journaled as Cancelled. No reachable case today. Document it or open an issue.
4. No end-to-end test runs the Copilot handler with JournaledApprovalBroker.

### 2026-12-18: Ripley: ADR-0004: the runtime spawns inline on the first turn (verified by decompiled code, not run); new SDK pin-bump re-verification list (PR #200, spec-change)
**Logged:** 2026-12-18T14:39:46
**By:** Ripley
**What:** ADR-0004: the runtime spawns inline on the first turn (verified by decompiled code, not run); new SDK pin-bump re-verification list (PR #200, spec-change)
**References:** #187, #199, #200, Bishop, Brett, docs/adr/0004-agent-runtime.md
**Why:** What: PR #200 (branch squad/187-adr0004-sdk-spawn, label spec-change, not merged; needs PO approval under WA2) adds two parts to ADR-0004. (1) An addendum recording the assumption behind #199's Stop-during-spawn fix: with SDK 1.0.29, Squad.Agents.AI 2.0.0 and Microsoft.Agents.AI.GitHub.Copilot 1.28.0, the copilot-runtime child starts on the first turn's awaited call chain, not on a detached task. (2) A new "SDK pin-bump re-verification" section. The repo had no single list before. It has 6 items: the inline spawn and lazy start, the launch path and search order, the build-target lists, the permission-opening routes and env names, the fixtures and GHCP001, and the live pid-claim test. It applies to any version change of the SDK, Squad.Agents.AI, MAF GitHub.Copilot (transitive) or the runtime.

Evidence: ILSpy 11.3 on the NuGet-cache assemblies (SHA-256 recorded in the ADR). The call chain is SquadAgentHost.RunTurnAsync -> AIAgent.RunStreamingAsync -> DelegatingAIAgent.RunCoreStreamingAsync -> GitHubCopilotAgent.RunCoreStreamingAsync -> EnsureClientStartedAsync -> CopilotClient.StartAsync -> StartCoreAsync -> StartCliServerAsync -> cliProcess.Start(). Every step is a plain await. There is no await and no token check before Process.Start, so the spawn runs synchronously inside StartAsync. Status: verified by reading decompiled code, NOT traced at run time.

Also found: CopilotClient.StartAsync has no _disposed check. After dispose clears _connectionTask, a later StartAsync starts a new child even if the token is cancelled. That is why #199 must wait for the turn to settle before it sweeps.

Consequence if violated: the #187 late sweep can miss the child, which is then orphaned, and no offline test fails.

### 2026-12-18: Bishop: PR #200 (ADR-0004 inline-spawn addendum, Ripley) security review: REJECT, one required change
**Logged:** 2026-12-18T14:44:35
**By:** Bishop
**What:** PR #200 (ADR-0004 inline-spawn addendum, Ripley): security review REJECT, one required change
**References:** #200, #199, #187, Ripley, docs/adr/0004-agent-runtime.md
**Why:** Security review of PR #200, which answers R4 on PR #199: REJECT.

Independently verified:
- Ran ilspycmd 11.3.0.10298 on the cached assemblies. The call chain is correct: SquadAgentHost.RunTurnAsync, then AIAgent.RunStreamingAsync, DelegatingAIAgent.RunCoreStreamingAsync, GitHubCopilotAgent.RunCoreStreamingAsync, EnsureClientStartedAsync, CopilotClient.StartAsync, StartCoreAsync, StartCliServerAsync and finally cliProcess.Start(). Every step is a plain await, with no Task.Run and no WaitAsync.
- Nothing awaits and nothing reads the token before Start().
- StartAsync has no _disposed check.
- CreateSessionCoreAsync makes no client call.
- The catch in StartCoreAsync ends the child.
- The hashes for SDK 1.0.29, Squad.Agents.AI 2.0.0 and Microsoft.Agents.AI.GitHub.Copilot 1.28.0 match ~/.nuget/packages.
- "Verified statically, not traced at run time" is stated honestly.

Required change R1: Microsoft.Agents.AI.Abstractions 1.28.0 holds two links of the chain (AIAgent.RunStreamingAsync and DelegatingAIAgent.RunCoreStreamingAsync), but the ADR has no hash for it. Its SHA-256 is 81e4beabdb89242c7df0ae341b653dfe06aa1b494f1829b89dbe57ec9103e66e. It is also missing from the pin-bump trigger list and from "Consequence if violated". Because it is transitive, it can change on its own.

Optional: item 1 should record the new assembly hashes on each bump.

### 2026-12-18: Bishop: PR #200 (ADR-0004 inline-spawn addendum) re-review: APPROVE at 627e4f5
**Logged:** 2026-12-18T14:46:09
**By:** Bishop
**What:** PR #200 (ADR-0004 inline-spawn addendum) re-review at 627e4f5: APPROVE
**References:** PR #200, #187, #199, Brett, Ripley
**Why:** R1 is fully met. Abstractions 1.28.0 now has its SHA-256 (81e4beab...e66e), and it matches my recompute. The other three hashes also match. Abstractions is on the pin-bump trigger list, marked as transitive with a lock-file diff check. It is also named in "Consequence if violated". The optional suggestion was applied: bump PRs must record the new assembly hashes. Only docs/adr/0004-agent-runtime.md changed. This is a spec-change, so merging is the PO's call. Verdict comment: https://github.com/cwoodruff/squad-workbench/pull/200#issuecomment-7843838579

### 2026-12-18: Ripley: #180 / PR #194: session close drains the runtime's event stream before journaling; an unrecorded allow is journaled as "unconfirmed", never Cancelled
**Logged:** 2026-12-18T14:47:41
**By:** Ripley
**What:** #180 / PR #194: the session close drains the runtime's event stream before journaling open approvals, and an allow with no recorded outcome is journaled as "unconfirmed", never Cancelled.
**References:** #180, PR #194, FR-23, SEC-01, WB-044, Bishop, Kane, Parker
**Why:** Context: Bishop rejected PR #194. The adapter allows once its PermissionResolved is published into the event stream, not once it is recorded. The close waited only 5 s (PumpEndWait) for the pump and then journaled open approvals, so an allow that was published but not yet applied was journaled as Cancelled.

Decision (option a, plus a safety net):
1. SessionManager.CloseAsync disposes the runtime, then waits on a Live.Drained signal until the pump has applied the last event of the stream, and only then calls CloseApprovals. The pump sets Drained in a finally. The wait is on that signal and not on the pump task, because a session that ends by itself closes inside the pump. The IRuntimeSession contract says the stream ends after DisposeAsync, so this wait is bounded by the remaining Apply work. A 30 s DrainWait is only a backstop for a runtime that breaks that contract.
2. TranscriptRecorder.CloseApprovals journals a broker result of Allowed with no recorded outcome as "Approval {id} unconfirmed: allowed by the user, but the runtime's outcome was not recorded before the session ended." It is never journaled as Cancelled or Denied. Denied, Expired and Cancelled are still journaled from the broker's result, and a request with no result yet is journaled as Cancelled.

Rationale: from the broker's result alone the recorder cannot tell an allow the adapter failed to publish (the runtime was denied) from one that was published but not recorded. The journal therefore records only what it knows. No new enum or schema change: the journal stores the text only. No adapter change. Fail-closed is unchanged.

Consequence: a decide-then-stop race where the runtime was in fact denied now journals "unconfirmed" instead of "cancelled". That entry is less precise, but it is never wrong.

### 2026-12-18: Kane: PR #199 (#187 stop mid-spawn follow-ups) test review: APPROVE at 9383d04
**Logged:** 2026-12-18T14:48:38
**By:** Kane
**What:** PR #199 (#187 stop mid-spawn follow-ups) APPROVED by Kane at head 9383d04
**References:** #199, #187, #190, #186, Parker, Bishop, WB-036, WB-064, #46
**Why:** Verdict: APPROVE.

Item 1: the mid-spawn test reproduces the orphan. It fails under 5 mutations: settle wait zero, wait removed, gate released early, no late sweep, and send returning a completed task. Passing does not depend on timing.

Item 2: ProcessIdsStayEmptyUntilTheClaimAndAfterAFailedOne pins the behaviour.

Item 3: the off-macOS refusal test passed on the ubuntu-latest and windows-latest CI legs (TRX from run 50314814541) and was NotExecuted on macOS. All checks are green.

Local results: Release suite 1537/0 failed. Debug suite had 1 failure in 4 runs, in ApprovalBrokerTests, which this PR does not touch. Copilot.Tests assembly: 80/80 repeated runs green.

Advisories:
(1) If the first turn hangs past the 10 s bound, an app quit while the late sweep is still pending could orphan the child. Track with WB-064/#46.
(2) ApprovalBrokerTests concurrent test is a possible flake and needs its own issue.
(3) In the ProcessIds test, `seen >= 2` counts the baseline snapshot.
(4) The static StartGate is shared across test classes.

### 2026-12-18: Bishop: PR #199 re-review: REJECT at 53693a3 (N1 fail-open on a throwing first sweep, N2 late-loop spin); R1-R3 met; PR #200 satisfies R4
**Logged:** 2026-12-18T14:49:02
**By:** Bishop
**What:** PR #199 re-review at 53693a3: REJECT (N1 fail-open on a throwing first sweep, N2 late-loop spin); R1-R3 met; PR #200 satisfies R4
**References:** PR #199, PR #200, #187, Brett, Parker, Ripley, WB-026, S5, NFR-05, ADR-0004
**Why:** Verdict: REJECT at 53693a3. Comment: https://github.com/cwoodruff/squad-workbench/pull/199#issuecomment-7843906388

Met: R1 (the turn-settle timeout now gives RuntimeStartException "cannot be confirmed", mapped to StartFailed; a survivor is logged at Error 2414 and named in refusals), R2 (the late loop sweeps every interval and releases the lock only after a sweep that started after the turn ended finds nothing), R3 (bounded 5 s lock wait, refused before send), advisory 2, and advisory 3. Identification is unchanged: exact path, parent == own pid, new since the baseline, start-time re-check. CI: build-test passed on all three OSes; runtime-integrity was still running. The Windows and Linux TRX files show that OffMacOSTheShippedRuntimeRefusesEverySessionFailingClosed ran and passed.

Required:
N1: In the catch path, sweep.RunAsync() has no handler. If it throws while the turn is unsettled, releaseGate stays true, the lock is released, and no late loop starts. 9383d04 handled this case with a finally block. A probe confirmed a second start acquired the lock and sent while the first turn was still unsettled. Fix: when !settled, hand off to the late loop even if the sweep threw.
N2: SweepUntilSettledAsync sets ended=false in its catch. With a completed turn, Task.WhenAny(turn, pause) returns at once, giving a hot loop. A probe measured 164,346 sweeps/s, each logging an Error, while the lock was held. Fix: wait for pause whenever turn.IsCompleted.
Both need the sweep to throw (in production, Process.GetProcessesByName). That is unlikely, but it is the fail-closed path.

PR #200 satisfies my R4. Advisory for #200: add to the pin-bump list a check that no client restart or reconnect path starts a runtime child outside the first turn. The now-unbounded late loop would kill such a child.

Lockout: Parker and Brett are both locked out of the next revision of #199 (reviewer protocol rule 6).

### 2026-12-18: PO: spec-change PR #200 (ADR-0004 SDK inline-spawn addendum) approved for merge
**Logged:** 2026-12-18T14:58:39
**By:** Chris Woodruff (PO), recorded by Squad coordinator
**What:** PO approved spec-change PR #200 (ADR-0004 SDK inline-spawn addendum) for merge
**References:** #200, #199, #187, ADR-0004
**Why:** 2026-12-18. The PO approved merging PR #200, a docs-only spec-change to docs/adr/0004-agent-runtime.md. Ripley wrote it, Brett revised it, and Bishop approved it at 627e4f5. Auto-merge (squash) is set, so it merges once CI is green.

The addendum records:
- The assumption that SDK 1.0.29 starts its runtime child process inside the first turn, verified statically against the decompiled call chain, with SHA-256 hashes for all four assemblies.
- The consequence if that is ever false: the #187 late sweep can miss the child.
- A new "SDK pin-bump re-verification" list.

Pending follow-up: Bishop suggested a further item for that list, to confirm that no client restart or reconnect path starts a runtime process outside the first turn. (Filed as #202; see the 2026-12-18T16:13:36 entry below.)

### 2026-12-18: Bishop: PR #194 (#180 approval journal race) security re-review: APPROVE at 1d265ae
**Logged:** 2026-12-18T15:03:14
**By:** Bishop
**What:** PR #194 (#180 approval journal race) re-review at 1d265ae: APPROVE
**References:** PR #194, #180, FR-23, SEC-01, Ripley, Parker
**Why:** Ripley's revision meets both required changes from my REJECT at baea0c9.

R1 (FR-23):
- CloseAsync disposes the runtime and then waits on a Drained signal, which the pump sets in a finally. It journals open approvals only after that, so a published PermissionResolved(Allowed) is journaled as allowed.
- Safety net: a broker Allowed with no recorded outcome is journaled as "unconfirmed", never as cancelled or denied.
- Probes: removing the drain wait fails only the new test, and the journal then says unconfirmed, not cancelled. Restoring the old Allowed->Cancelled mapping fails both allow rows. Each safeguard is pinned.

R2: SEC-01 stays only on the overtaken-by-stop test and on the refused-after-close test. The journal-only tests carry Category=WB-044.

No deadlock. Drained is set before SettleAfterEndAsync, and the wait is on the TCS, not the pump task. The wait is bounded at about 35 s (PumpEndWait 5 s plus DrainWait 30 s) per concurrent stop. The timeout fails safe: the entry says unconfirmed, and nothing on that path can grant an allow.

Unconfirmed when the runtime was actually denied is acceptable under FR-23. It is less precise but not false: the user did allow it, and the outcome was not recorded.

Fail-closed is unchanged. Neither adapter nor the broker changed, and the wrapper still never decides.

Full suite: 1377/1377 pass. CI build-test is green on all 3 OSes.

Advisory: the in-memory synthetic PermissionResolved for an unconfirmed entry carries Outcome=Allowed. It is not persisted today. If the payload is ever journaled or forwarded, give it a distinct state.

Verdict comment: https://github.com/cwoodruff/squad-workbench/pull/194#issuecomment-7844270989

### 2026-12-18: Ripley: PR #201 (#184 CLI flake, Kane) review: APPROVE at 2cc51e8; agent line first is acceptable under WB-028, no spec note needed
**Logged:** 2026-12-18T15:03:16
**By:** Ripley
**What:** PR #201 (#184 CLI flake, Kane) at 2cc51e8: APPROVE. Agent line first is acceptable under WB-028, no spec note needed.
**References:** #201, #184, WB-028, Kane
**Why:** Verdict: APPROVE at 2cc51e8.

Root cause confirmed. SessionManager.StartAsync starts the pump with Task.Run just before it returns. TranscriptRecorder raises EntryRecorded synchronously, under its own lock. CliApp wrote the agent line without the printer lock, so the line could land inside a streamed assistant entry.

Why the fix is correct:
- Before Begin, Print only appends to the held list under the printer gate, so the header has no other writer. After Begin, every write to output goes through the gate, including the session status line.
- Order is kept. The held entries are swapped out and drained under the same lock, and a streamed entry still prints only its deltas.
- The failed-start path calls Begin(null), so held entries are still printed.
- No deadlock. Locks are always taken recorder gate first, then printer gate, and the printer never calls back into Core. Begin is called once per path.

Spec ruling: WB-028 does not fix the order of the agent line, and neither does the WB-028 planning decision. Printing the agent line first, before [User] <prompt>, is acceptable, and no spec note is needed. The hold during start is bounded, because the pump starts on the last line of StartAsync, so "as they arrive" still holds.

Test: I checked it against the old CliApp (6364616).
- As written, it fails 5/5 on StartsWith("agent: ").
- With that assertion removed locally, it fails 10/10 on Contains("[Assistant] Looking at the repository."). So it reproduces the split itself every time, not only the order.

Runs:
- CliAppTests in Release: 30 of 30 consecutive runs passed.
- Full suite: Release 1522 passed, 0 failed, 11 skipped. Debug 1523 passed, 0 failed, 11 skipped.
- CI is green on all three OSes.

Non-blocking: the old-code split depends on the 250 ms delay in the plain-completion scenario. If that scenario changes, check the test again.

### 2026-12-18: Kane: PR #194 (#180 journal race) test re-review: APPROVE at 1d265ae
**Logged:** 2026-12-18T15:24:48
**By:** Kane
**What:** PR #194 (#180 journal race) re-review at 1d265ae: APPROVE
**References:** PR #194, #180, FR-23, SEC-01, Ripley, Bishop, #204, #203
**Why:** Verdict: APPROVE at 1d265ae (Ripley's revision after Bishop's REJECT at baea0c9). Judged against #180, FR-23 and the decisions.

Mutations (Debug):
- Without the drain wait, AnAllowThePumpHasNotReadWhenTheStopStopsWaitingIsJournaledAsAllowed fails 5 of 5. The journal then says unconfirmed.
- With the old Allowed->Cancelled mapping, both allow rows fail and say cancelled.
- Without OrderBy, the oldest-first test fails 3 of 3.

250 ms delay:
- With the fix, the test passes with a delay of 0 ms (5 of 5) and 3000 ms (3 of 3), so the outcome does not depend on the delay.
- With the drain removed and no delay, the mutant passes 5 of 5. The delay is what makes a no-drain regression detectable. It models a slow pump, which is acceptable.
- Residual risk: under heavy load, a missing drain could go undetected. That is a missed detection, not a flake. Advisory only.

Runs:
- Full suite without Live tests: Debug 1540 total, 0 failed. Release 1539 total, 0 failed.
- ApprovalJournalTests: 20 of 20 green in Debug and 20 of 20 in Release.

Traits: they match Bishop's R2.

Advisories:
- The 250 ms detection margin.
- I second Bishop's point that the in-memory payload says Outcome=Allowed for an unconfirmed entry.
- The ConcurrentApprovals flake is filed as #204.

Verdict comment: on PR #194.

### 2026-12-18: Bishop: PR #199 (#187 stop mid-spawn) security re-review: APPROVE at f0b46ec
**Logged:** 2026-12-18T15:25:28
**By:** Bishop
**What:** PR #199 (#187 stop mid-spawn) re-review at f0b46ec: APPROVE
**References:** PR #199, #187, #202, Ripley
**Why:** N1 is fixed: a try/finally hands the start lock to the late clean-up whenever the turn has not settled or the first sweep threw, including OOM. The start is refused as unconfirmed, and SweepFailedReason names the cause.

N2 is fixed: once the turn has ended, the late loop waits the full interval and then ForceYields off the thread that completed the turn. Probes show each half is needed. Without ForceYielding, EndingTheTurnReturnsPromptly fails. With the old wait, PacesItself fails.

R1-R3 are unchanged: the Sweep kill filter, the gate bound and survivor reporting.

All 3 new tests fail when run against 53693a3's production code. At head, FirstTurnClaimTests passed 24/24 on 5 runs. CI run 50324156948 is green on all 3 OSes, and the off-macOS test ran on Linux and Windows.

Non-blocking: a LateSweepInterval of 0 would loop hot, but it is set only by tests. A sweep that keeps throwing holds the lock indefinitely, which fails closed by design.

The lockout for pr-199 is approved.

### 2026-12-18: Kane: PR #199 (#187 stop mid-spawn) test re-review: REJECT at f0b46ec (cross-class flake on the static start lock; untested fail-closed branch)
**Logged:** 2026-12-18T15:54:36
**By:** Kane
**What:** PR #199 (#187 Stop mid-spawn): Kane REJECT at f0b46ec. Cross-class flake on the static start lock, and an untested fail-closed branch
**References:** #199, #187, #190, S5, WB-026, Bishop, Ripley, Brett, Parker
**Why:** Test-correctness re-review of PR #199 at f0b46ec (Brett 53693a3 for Bishop R1-R3, Ripley b739754/999154e/f0b46ec for N1/N2). Verdict: REJECT.

Evidence (macOS arm64, SDK 10.0.405): build Debug/Release 0 warnings, 0 errors. Full suite: Debug 1545 tests, 0 failed; Release 1544 tests, 0 failed. Workbench.Copilot.Tests 25x Debug + 25x Release: 50/50. The two classes alone: 60/60, plus 20/20 under CPU load.

Mutations: reverting to 53693a3 fails all 3 new tests. Reverting the pacing fix fails the pacing test (162,321 sweeps). Removing ForceYielding fails the thread-return test (1 inline sweep). An unbounded gate wait hangs the R3 test. Changing `!settled || survivors is null` to `!settled` SURVIVES.

Timing windows: pacing (2..25 sweeps per 1 s at 100 ms) and thread return (2 s) are sound, with no false-pass or false-fail path while the test holds the lock.

Required:
R-K1: Five new FirstTurnClaimTests (R1, R2, N1, both N2) pass Gate=200 ms to their own first start. ProcessDiscoveryTests runs in parallel and holds the static StartGate for longer than that (ConcurrentStarts, AStartThatCannotGetTheLock). The start is then refused before it sends, and the test fails with TimeoutException at FirstTurnClaimTests.cs:905. Hit 3 times on the first run after a build; 10/10 when the pacing test is co-scheduled with the two lock holders. Fix (test-only): put every class that starts through RuntimeProcessDiscovery into one shared [Collection]. Do not widen the gate.
R-K2: Add a test for "turn settled, then the first sweep threw": the lock must pass to the late clean-up, and a late pid 77 must be killed after enumeration recovers. It must fail on the `if (!settled)` mutant.

Lockout: Parker, Brett and Ripley are all locked out of the next revision; the change is test-only.

### 2026-12-18: PO: #202 (ADR-0004 pin-bump item: no client restart/reconnect spawn path) moved from M2 to M3
**Logged:** 2026-12-18T16:13:36
**By:** Chris Woodruff (PO), recorded by Squad coordinator
**What:** #202 (ADR-0004 pin-bump item: no client restart/reconnect spawn path) moved from M2 to M3
**References:** #202, #199, ADR-0004, M2, M3
**Why:** 2026-12-18. The PO moved #202 from M2 to M3 (Squad tab and health). It does not block the M2 exit. #202 adds a check to the ADR-0004 SDK pin-bump re-verification list: confirm that no client restart or reconnect path starts a runtime process outside the first turn. Bishop raised it during the #199 review and Ripley filed it.

### 2026-12-18: Kane: PR #199 (#187 stop mid-spawn) test re-review: APPROVE at 64b1dc5
**Logged:** 2026-12-18T16:28:02
**By:** Kane
**What:** PR #199 (#187) test re-review: APPROVE at 64b1dc5
**References:** PR #199, #187, Lambert, Bishop
**Why:** Kane approves PR #199 at 64b1dc5. Both R-K1 and R-K2 from the REJECT at f0b46ec are met.

- src/ unchanged since f0b46ec, which Bishop approved: the diff is empty.
- R-K1: three classes reach RuntimeProcessDiscovery's static start lock (FirstTurnClaimTests, ProcessDiscoveryTests, Live/LiveSideEffectTests). All three are in the SharedStartLock collection. No other Copilot.Tests class touches the lock or PendingCleanup. Workbench.Tests runs in its own process and uses fake runtimes. The co-scheduled reproduction passes 10/10 in Debug and 10/10 in Release. With [Collection] removed from ProcessDiscoveryTests it fails 10/10, so the collection is the fix.
- R-K2: with `if (!settled)` in place of `if (!settled || survivors is null)`, the new test fails at FirstTurnClaimTests.cs:906, and it is the only test that fails.
- Mutation table:
  - File back to 53693a3: 4 tests fail.
  - Pacing reverted: the pacing test fails.
  - ForceYielding removed: the thread-return test fails.
  - Unbounded gate: the run hangs.
  - if (!settled): the new test fails.
- Determinism, per config: 3 clean-build cycles (git clean -xfd, then build) with the first run green each time, then 15/15 repeat runs green. Full suite: Debug 1534 passed, 0 failed; Release 1533 passed, 0 failed.
- Advisory: the collection works only if each class opts in. A reflection guard test that fails when a class references the runtime without the collection would catch a missed class. This can be a follow-up.

### 2026-12-18T16-41-09: M2 exit security (step 2/4) for #48: PASS-WITH-PO-ITEMS at main ba3ce92
**By:** bishop
**What:** M2 exit security (step 2/4) for #48: PASS-WITH-PO-ITEMS at main ba3ce92
**References:** #48, #47, #181, #194, #199, #201, #198, #200, kane, ripley
**Why:** Verdict: PASS-WITH-PO-ITEMS. No bypass and no weakening of fail-closed or approval behavior on main ba3ce92 (CI green).
- #194 merged at the head I approved (1d265ae); it is audit-only ("unconfirmed" journaling), and the handler's allow rule is unchanged.
- #199 merged at 64b1dc5, which is test-only on top of my approved f0b46ec (an xUnit collection for the start lock).
- #201 is CLI output only, and the CLI is still deny-all.
- #198 and #200 are docs and accurate.

Findings: #179 and #180 are fixed. #181 is a PO-accepted follow-up but has no milestone. The three PO-accepted risks are recorded in the PO's closing comment on #47.

Follow-ups, not blockers:
- The SEC-01 checklist row does not name the two SEC-01-tagged ApprovalJournalRaceTests or the "unconfirmed" outcome.
- docs/security/m2-approval-path-review-47.md still reads "#47 stays OPEN" and lists #180 as open. It needs a dated "Status at M2 exit" note.

The live suite must be re-run on current main before PO sign-off: #199 changed real-process stop and claim, and LiveSideEffectTests joined the start-lock collection.

PO-only items:
- the live suite re-run;
- the manual approve and deny runs (checklist A and B);
- reading the review (checklist C);
- the #43 dependency line.

Comment: https://github.com/cwoodruff/squad-workbench/issues/48#issuecomment-7846904416

### 2026-12-18T19-02-17: PO applied Ripley's M3–M6 re-baseline (step 3/4 of #48)
**By:** Chris Woodruff (PO), recorded by Squad coordinator
**What:** PO applied Ripley's M3–M6 re-baseline (step 3/4 of #48)
**References:** #48, #181, #204, #195, #196, #197, #203, #192, M3, M4
**Why:** 2026-12-18. The PO applied Ripley's re-baseline proposal from #48 (step 3/4).

Changes:
- **#181:** moved to M3 and labelled type:feature, priority:p1, release:v0.1.0, area:app, area:security, squad:lambert.
- **#204:** moved to M3 and labelled type:bug, priority:p1, squad:kane.
- **#196:** Lambert is now the only owner (squad:parker removed). Labelled priority:p1 and release:v0.1.0.
- **#195:** labelled priority:p1 and release:v0.1.0.
- **#197:** labelled priority:p2 and release:v0.1.0.
- **#203:** stays in M4 and gets priority:p1 to mark it as the front of M4.
- **Spec PR #192:** milestone set to M4, alongside #43.

The proposal did not name priorities for #195, #196 and #197, so the coordinator chose them:
- **#195 p1:** it is the SEC-10 gap.
- **#196 p1:** it must land before #58.
- **#197 p2:** it adds tests only.

Recommended order inside M3:
1. Parker's chain, #50 → #53 → #54/#55, is the critical path. Keep other core work off Parker until #53 is closed.
2. #196 lands before #58.

M3 has not been released: no M3 issue has go:yes. That waits on the M2 sign-off.

### 2026-12-18T18-52-05: PO waived #48's dependency on #43 (WB-043) for the M2 exit; no spec change
**By:** Chris Woodruff (PO), recorded by Squad coordinator
**What:** PO waived #48's dependency on #43 (WB-043) for the M2 exit; no spec change
**References:** #48, #43, WB-048, WB-043
**Why:** 2026-12-18. The PO cleared WB-048's "Depends on: WB-043" line with a waiver comment on #48 rather than a spec-change PR.

Rationale: #43 (macOS notifications) was deferred to M4, and no M2 exit criterion in spec 3.2 depends on notifications, because the tray is the primary signal (spec 2.20, WB-041). Kane's step 1 evidence and Bishop's step 2 security review both agree.

The spec text is unchanged.

### 2026-12-18T16-39-31: M2 exit review (#48) step 1/4 evidence: GAPS (human-only checks and one PO decision; automated evidence complete)
**By:** Kane
**What:** M2 exit review (#48) step 1/4 evidence: GAPS (human-only checks and one PO decision; automated evidence complete)
**References:** #48, #43, #47, #193, #199, Bishop, Ripley
**Why:** Evidence on main ba3ce92. CI run 50338316418 green on all 6 jobs (build-test + runtime-integrity on macOS/Ubuntu/Windows). Local non-live suite: Debug 1552/1554 pass, Release 1551/1553 pass, 0 failed, 2 platform-conditional skips each.

Criteria:
1. Stall -> tray -> answer -> continue: offline tests met (#35-#42). Needs PO: manual tray run + live suite re-run on current main (last live run 9/9 one-at-a-time at #193, before #194/#199).
2. Deny leaves no side effect: offline met (SideEffectTests, QuitFlowTests, RealProcessStopTests). Needs PO: manual deny + live suite.
3. Security review passed: Met on record (#47 closed by PO 2026-12-18, review committed, SEC-01/02/03/10 Passing). PO still to read the review.
4. CI green three systems: Met.

Gaps:
- G1 Needs PO: checklist A (approval answered from tray), B (deny, disk unchanged), C (read review), D (WB_LIVE_COPILOT=1 dotnet test --solution Workbench.sln --filter-trait "Category=Live" --filter-class "*LiveSideEffectTests", 10 tests).
- G2 PO decision: #48 and spec WB-048 still list Depends on WB-043 (#43 moved to M4). No exit criterion depends on notifications (tray is primary signal per 2.20/WB-041/WB-043). PO to waive in a comment or remove via spec-change PR. Kane did not decide this.
- Note: the committed review doc's heading still says "#47 stays OPEN" (state at writing time); closure is on #47.
Comment: https://github.com/cwoodruff/squad-workbench/issues/48#issuecomment-7846860444

### 2026-12-18T18-55-23: M2 exit technical review on #48 (step 3/4): PASS-WITH-PO-ITEMS. Follow-up issue #205 filed. Spec-change and M3-M6 re-baseline proposed for the PO to decide.
**By:** Ripley
**What:** M2 exit technical review on #48 (step 3/4): PASS-WITH-PO-ITEMS. Follow-up issue #205 filed. Spec-change and M3-M6 re-baseline proposed for the PO to decide.
**References:** #48, #205, #194, #199, #200, #201, #198, #181, #203, #204, #202, #192, bishop, kane, parker, lambert
**Why:** Main at ba3ce92. Comment: https://github.com/cwoodruff/squad-workbench/issues/48#issuecomment-7850304331

Verdict: PASS-WITH-PO-ITEMS.
- #194, #199, #201, #198 and #200 are consistent with spec 3.2, spec 2.9 and ADR-0004. The 2.9 state machines are unchanged.
- "Unconfirmed" is journal text on an Allowed decision. It is not a new approval state.
- A stop that cannot be confirmed ends Starting -> Failed (StartFailed). It never ends Stopped.

PO items still open: checklists A to D, including a live-suite re-run on current main, then the PO sign-off.

Follow-up issue #205 (M3; labels area:security, area:docs, type:docs, p2, release:v0.1.0; owner Bishop) covers two doc gaps:
- the SEC-01 checklist row does not yet name the two ApprovalJournalRaceTests tests or the "unconfirmed" outcome;
- the #47 review doc needs a dated "Status at M2 exit" note.

Spec-change recommended (M3, owner Ripley, does not block M2, waits for the PO to agree):
1. WB-024 S5, WB-026 and the ADR-0004 "Stop in the window" bullet should record the #199 behavior:
   - the stop waits up to 10 s for the first turn to settle before it sweeps;
   - if the stop cannot be confirmed, the session ends StartFailed;
   - the late clean-up keeps the adapter-wide start lock, so every new session start is refused until the clean-up finishes;
   - a start that cannot get the lock within 5 s is refused.
2. WB-044 / FR-23 should record the #194 journal outcome rules:
   - Allowed with no report from the runtime is journaled as unconfirmed;
   - a request made after the journal closes is refused before it reaches the broker;
   - draining the journal is bounded at 30 s.
3. The 3.3 / 1.9 counts have drifted because of follow-up issues (GitHub against spec: M2 18 vs 14, M3 18 vs 14, M4 17 vs 15). Recommendation: state in 1.9 that issues without a WB id are follow-ups and are not counted.

Re-baseline proposal (the PO decides):
- Moves:
  - #181 to M3 with the SEC-10 card cluster (Lambert, p1), with labels added;
  - #204 to M3 (Kane, type:bug, p1), because it may break the 2.9 invariant;
  - #203 stays in M4, at the front of M4;
  - spec PR #192 goes to M4 with #43.
- Labels: #195, #196 and #197 are missing priority and release labels. #196 should be owned by Lambert only.
- M3 order:
  - start #49, #51, #52, #59, #202, #204, #205, #195, #197 and #181 in parallel;
  - Parker's chain #50 -> #53 -> #54 and #55 is the critical path;
  - #196 must land before #58.
- M3 should start once live-suite checklist D passes and the PO applies go:yes. Before release, fix the label hygiene above.

### 2026-12-14: Brett: MSB4011 duplicate SDK targets import fixed without NoWarn
**By:** Brett
**Context:** `dotnet build Workbench.sln` warned MSB4011: Microsoft.Agents.AI.GitHub.Copilot's buildTransitive targets re-import GitHub.Copilot.SDK.targets, which Workbench.Core already gets from its direct PackageReference (ADR-0004, #132).
**Decision:** In Workbench.Core.csproj, set `_MicrosoftAgentsAICopilotSdkVersion` to a value with no matching package folder. The bridge targets only import when the file exists, so the duplicate becomes a no-op. The direct import stays, so the SDK download targets, CopilotRuntime.targets and the WBRT checks are unchanged. No NoWarn. Property is not Copilot*-prefixed, so WBRT001 does not trip.
**Verified:** 0 warnings; scripts/test-copilot-runtime-integrity.sh 245 passed; tests pass.
**Review:** Bishop (touches runtime-integrity build path). Risk: depends on the bridge's property name; if a package upgrade renames it the warning returns (visible, not silent).

### 2026-12-14: Brett: RID-specific builds keep runtimes/<rid>/native/ runtime-only (#132)
**By:** Brett (decided by the Product Owner, Option 1; implemented in the #132 PR)

- Every project that references Core, other than Core, imports `build/copilot-runtime/RidSpecific.props`: App, Cli, Workbench.Tests, Workbench.JournalWriter. Core and FakeAgent stay RID-agnostic.
- Supported build RIDs: osx-arm64, linux-x64, win-x64, win-arm64 (win-arm64 is cross-built and manifest-checked in CI on Ubuntu, never run).
- The build output check is strict (no allowance for other packages' files). A project without the import fails with WBRT031.
- Tests read configuration, tfm and RID from assembly metadata (`BuildLayout`), not from the output path.
- An explicit `-r` fails under locked restore; WB-090 must test `dotnet publish -r` before planning on it. Cross-RID builds carry the host's runtime folder; WB-090 should build each RID on its own OS.
- The Windows run is confirmed only by CI on windows-latest.

### 2026-12-14: WB-024 Copilot adapter (#24)
**By:** Parker

- Canonical manifest hash: sorted lines joined by LF, **no trailing LF**, matching Brett's committed manifests and `CopilotRuntimeTasks.SortedLinesHash`. The ADR said trailing LF; corrected. Ripley/Brett please confirm. Remaining difference: the build check trims each line, the adapter does not.
- Launch check is strict on `runtimes/<rid>/native/` (PO decision, Option 1). Needs #132 (Brett) before #24 merges.
- Refused env names: COPILOT_CLI_PATH, COPILOT_SDK_DEFAULT_CONNECTION, COPILOT_ALLOW_ALL, NODE_OPTIONS (names only).
- Contract change: `SessionStartRequest.Prompt` and `IRuntimeSession.Agent` (`AgentResolution`: requested, effective, FellBack).
- Pid discovery by executable path is unverified live (S5 if it fails). No live tests run (WA6).
- Pre-existing failure `ViewsHaveNoLogicTests(MainWindow)` (XamlClosure_1) is outside this change.
- Test support: new `Workbench.Copilot.Tests` (only test assembly allowed to name SDK namespaces; allow-list with positive control) and `Workbench.Recorder`.

### 2026-12-14: WB-025 transcript recorder (#25)
**By:** Parker

- `TranscriptRecorder` (Core, internal) owns one session's mapping: events to entries 0..n with no gap, a `TranscriptBuffer` capped by entry count and character count (newest entry always kept), journal append of final entries and every state change, state moves from `RuntimeEventMap`.
- Streamed assistant text takes its sequence at the first partial and is journaled once, with its final text (WB-022 rule). If the session ends first, the text so far is journaled.
- Unknown `RuntimeEvent` subtype: a system entry, never a failure. A throwing event stream: a SessionFailed entry and state, not rethrown.
- Entry text is redacted and capped (100,000 chars default, marked "[truncated]").
- Fix in #24 found here: the translator now accumulates SDK deltas into the whole text so far, as `AssistantText` documents.
- Default caps: 2,000 entries / 2,000,000 characters per session. Tunable through `TranscriptRecorderOptions`; #27 wires configuration.

### 2026-12-14: WB-026 stop session (#26)
**By:** Parker

- `SessionStopper` (Core, internal): Stopping, runtime stop request with a grace period (default 3 s), kill of every recorded process tree, then confirm none is alive (default 10 s) before Stopped. If one survives, `SessionStopException` is thrown and the session stays Stopping; a later stop retries.
- Identity: a process counts as "the recorded one" only if its start time matches within 2 s, so a reused pid is never killed or waited on.
- Idempotent: concurrent and repeated calls share one stop. Stop during Starting with no runtime session: Failed/StoppedBeforeStart (S3). A start that returned anyway is moved to Running and stopped normally.
- `IProcessTable` seam so tests can make a kill fail; the real table uses `Process`.
- Test note: `Process.HasExited` on a handle to a process another process killed can stay false on macOS; tests assert through `IProcessTable.Capture` instead.
- The stopper does not dispose the runtime session or complete the journal; #27's manager does.
- Note: `.squad/decisions/inbox/` is gitignored, so these files live in the team-root checkout, not in the PRs.

### 2026-12-14: WB-027 session manager
**By:** Parker

- Public ISessionManager + SessionManagerFactory.Create(runtime, settings); implementation internal (Cli references Core only).
- Non-terminal sessions, including Starting, count against the limit; refusal is SessionLimitExceededException with the limit.
- Process record written when the runtime reports pids, updated on change, cleared only after the stopper confirms no process is alive. A failed confirm keeps the record for WB-064.
- Default approval broker is deny-all until WB-036 supplies the real one.
- Stop during Starting cancels the start: Failed/StoppedBeforeStart (S3).
- Event stream ending without a result while running becomes Failed.
- Method is named Find (not Get): CA1716.

### 2026-12-14: WB-030 UI marshaling: one SessionFeed, 50 ms batches, 1,000 items per UI turn, thread assertion through IUiDispatcher
**By:** Lambert
**Issue:** #30 (WB-030)

- `Workbench.App.Sessions.SessionFeed` is the only subscriber to `ISessionManager`. Its handlers only queue (the manager holds its lock around them). A `TimeProvider` timer, armed only when something is queued, posts a flush to the UI thread. A flush applies at most `MaxItemsPerPass` (1,000) items and posts itself again for the rest, so input stays responsive during a 10,000-entry burst. View models bind to `SessionFeed.Sessions` and `SessionFeed.OpenTranscript(id).Entries` and never see a thread.
- Threads: `IUiDispatcher` (`CheckAccess`, `Post`) is the seam; `AvaloniaUiDispatcher` posts at Background priority. `UiThread.Assert(dispatcher)` is `[Conditional("DEBUG")]`; `UiThread.Require` always throws. `SessionFeed` uses `Require`. Future view model members that mutate state call `UiThread.Assert`.
- Transcripts are followed only while a `TranscriptFeed` is open; opening reads `ISessionManager.Transcript` (the manager's 2,000-entry buffer) and then follows live. A feed keeps up to 100,000 entries and drops the oldest from the view (the journal keeps them). A streamed entry (same sequence) is replaced in place; a copy that is a strict prefix of what is shown is treated as stale and ignored, so a snapshot race cannot show older text.
- A session notification older than the session shown (`LastActivityAt`) is ignored, for the same race.
- `AppHost` now registers `ISessionManager` via `SessionManagerFactory.Create(new CopilotSessionRuntime(...))` with the default session limit and no approval broker (every approval denied until WB-036).

**Core gaps for Parker (not changed here):** `WorkbenchSettings`/`ISettingsStore` are internal, so the app cannot read the session limit setting yet; `AddWorkbenchCore` (named in the AppHost comment) does not exist, so the log folder seam is unchanged.

**Local build note:** PR #156's branch pins `global.json` to SDK 10.0.405 with `rollForward: disable`, which fails on a machine with 10.0.402. I built with a local, uncommitted `global.json` from main. Not part of the PR.

### 2026-12-13: Spike B (WB-008): member attribution is partial (agentId reliable, name model-supplied); member shell calls reach the custom permission handler, no SEC-01 finding; transcript comes from raw OnEvent, not RunStreamingAsync
**By:** Parker
**What:** Spike B (WB-008): member attribution is partial (agentId reliable, name model-supplied); member shell calls reach the custom permission handler, no SEC-01 finding; transcript comes from raw OnEvent, not RunStreamingAsync
**References:** #8, PR #123, WB-008, WB-011, WB-035, WB-036, WB-024, SEC-01, FR-04, FR-19
**Why:** PR #123 for issue #8. One live session in a disposable project with Ash and Dallas cast by `squad cast` only. Bundled runtime only, with no permission-opening flag.

1. Attribution is partial. Every event from a team member carries `SessionEvent.AgentId`, and `subagent.started` maps that `agentId` to the dispatching `task` toolCallId and to `agentDisplayName`. The name is the model-supplied `task` `name` argument (lower case, for example "ash"). It is not a roster identity. `agentName` is "general-purpose" for every member. The adapter matches the name to the roster case-insensitively and treats it as untrusted text (SEC-10, SEC-11).
2. SEC-01: both members' shell calls reached the handler set through ConfigureSession, not ApproveAll. The approved marker append ran. The rejected write left no file. No member tool call ran without a request. ConfigureSession runs once per root session, and members share its handler. `PermissionInvocation.SessionId` is the root session for every member, so approvals must be keyed by request or toolCallId, and the member is attributed through `tool.execution_start` and `permission.requested`. Those events carry `agentId`. `permission.requested` arrives after the handler is called.
3. The transcript must be built from raw `SessionConfig.OnEvent`, wrapped so that Squad's handler still runs and OnSubagentTrace keeps working. `RunStreamingAsync` text concatenates the coordinator's and the members' replies with no attribution. Unknown events must be ignored: SDK 1.0.29 delivered 18 runtime 1.0.107 events as `unknown`.
4. Open risks for WB-036 and WB-024:
   - The runtime auto-started the built-in GitHub MCP server, and its tools are available to members. Whether MCP tool calls go through the handler is untested.
   - The runtime sandbox reports inactive on macOS.
   - Edit/write, URL, read, background and nested member tool calls are untested.

The mapping to the 2.9 transcript kinds is in docs/spikes/spike-b-events.md.

**Scribe note:** PR #123 was closed for the account data exposure recorded below; these findings were approved through the redacted redo, PR #124.

### 2026-12-13: Review verdicts: REJECT PR #122 (#119 security checklist fixes); revision reassigned to Brett; follow-ups proposed
**By:** Kane, Ripley
**What:** Review verdicts: REJECT PR #122 (#119 security checklist fixes); revision reassigned to Brett; follow-ups proposed
**References:** #119, PR #122, SEC-02, SEC-05, SEC-07
**Why:** PR #122 (author Bishop) at 3db4f17. Kane REJECT, Ripley REJECT. SEC-05 owner move and SEC-07 WB-051/WB-052 rows are correct.

Required:
1. (Ripley) Remove the SEC-02 edits from this PR (they change a row's meaning, breaching #119's AC "no other checklist row changes meaning"); track them with WB-011 / the WB-024 spec-change.
2. (Kane, Ripley) The Windows junction note is labelled From AC without backing and also binds WB-053's existing row: mark junction cases Proposed and add a gap row asking Ripley to add junctions to WB-051/WB-052/WB-053 ACs.
3. (Kane) Drop "refused before it is opened" from the WB-051/WB-052 row intro, or keep it as Proposed with an observable; the ACs require refusal and no sentinel content only.
4. (Ripley) threat-model 7.2: state the prerequisite as "the name reaches the line cmd.exe parses unquoted"; note that `cmd /c` strips caller-added outer quotes when the quoted part contains &<>()@^| and that % is expanded inside quotes; keep [Inferred]; do not imply quoting by the caller is a fix.
5. (Kane, Ripley) SEC-05 control run must be specified exactly: start the shim the way a SEC-04-only caller would (ProcessStartInfo, FileName = absolute shim path, ArgumentList, UseShellExecute = false; Windows runs it through cmd.exe /c), assert the marker is created; the injected payload must never appear unquoted on any command line the test itself builds. Threat-model text citing the control must describe the same mechanism.
6. (Kane) Sec05_OnlyShimPresent_ReportsUnavailable must observe a side effect: the fake squad.cmd writes a marker when run; assert "unavailable" with a reason and that the marker does not exist.

Rulings on Bishop's open gaps: SEC-11 gap left unchanged is correct for #119 (its ACs came from #113, not #120; #113 likely also closes the SEC-04 and SEC-13 gap rows). SEC-07 traversal-roster gap left unchanged is correct; it is only partly closed (WB-053 has no AC refusing a traversal member name by realpath).

Proposed follow-ups (Product Owner to release): a checklist-sync issue for Bishop after #122 merges (close SEC-11/SEC-04/SEC-13 gaps citing #113, flip WB-051 SEC-11 row to From AC, add WB-052 identifier row, and carry the SEC-02 row change); a WB-053 traversal AC and junction ACs bundled into the WB-024 SEC-02 spec-change after WB-011.

Lockout: Bishop may not revise PR #122. Revision assigned to Brett; re-review by Kane and Ripley.

**Scribe note:** Superseded by Kane's and Ripley's APPROVE verdicts for PR #122 at 557b4bc after Brett's revision, below.

### 2026-12-13: PR #123 closed and redone cleanly after account data exposure; built-in GitHub MCP server off by default until proven routed through the handler
**By:** Chris Woodruff (Product Owner)
**What:** PR #123 closed and redone cleanly after account data exposure; built-in GitHub MCP server off by default until proven routed through the handler
**References:** PR #123, WB-008, WB-011, WB-024, WB-036, SEC-01
**Why:** Product Owner decisions, 2026-12-12.

1. Exposure in PR #123 (WB-008 Spike B): the pushed fixture on a public repository contained the Product Owner's Copilot quota/plan data (assistant.usage quotaSnapshots), GitHub service request IDs, and full system prompts in system.message contentBlocks. Decision: close PR #123 and delete its branch now; a revision on a fresh branch from main with fully redacted fixtures (every string field walked, not by field name; prompt markers and quotaSnapshots scanned for) opens a new PR. The unredacted commit stays reachable through the closed PR until the Product Owner asks GitHub Support to purge it; the coordinator gives the commit SHAs. Lesson: fixture redaction must be verified by a reviewer before any push to the public repo is relied on; redaction scripts must fail on known markers.

2. Team decision: the Copilot adapter disables GitHub's built-in MCP server (or excludes all its tools via GitHubMcpToolConfig / ExcludedTools) by default until WB-036 proves that MCP tool calls reach the permission handler. Bishop adds a threat-model and checklist row as a follow-up; Ripley carries it into WB-011 and WB-024.

### 2026-12-13: Review verdicts: APPROVE PR #122 (#119 security checklist fixes) at 557b4bc after Brett's revision
**By:** Kane, Ripley
**What:** Review verdicts: APPROVE PR #122 (#119 security checklist fixes) at 557b4bc after Brett's revision
**References:** #119, PR #122
**Why:** PR #122 (author Bishop; revision by Brett, Bishop locked out) at 557b4bc. Kane APPROVE and Ripley APPROVE. All six required items fixed: SEC-02 identical to main (moved to WB-011/WB-024 follow-up); junction cases Proposed with a gap row and WB-053 note restored; "refused before it is opened" removed; threat-model 7.2 states the unquoted-parse prerequisite, cmd /c quote stripping and % expansion, [Inferred] kept; SEC-05 control run specified as a SEC-04-only ProcessStartInfo launch asserting the marker is created; Sec05_OnlyShimPresent_ReportsUnavailable observes a marker that must not exist. All four #119 acceptance criteria hold.

Open follow-ups for Ripley at WB-078 / next spec-change: add the control run to WB-078's AC; add junction cases to WB-051/WB-052/WB-053 ACs.

### 2026-12-13: Review verdicts: APPROVE PR #124 (WB-008 Spike B, redacted redo of #123); Spike B: attribution partial, no SEC-01 finding
**By:** Ripley, Bishop
**What:** Review verdicts: APPROVE PR #124 (WB-008 Spike B, redacted redo of #123); Spike B: attribution partial, no SEC-01 finding
**References:** #8, PR #124, PR #123, WB-008, WB-011
**Why:** PR #124 (prepared by Kane from Parker's capture; Parker locked out) at 0b2df01. Ripley APPROVE and Bishop APPROVE.

Bishop: no leaks in either commit; 47e4614 not reachable; redact.py reproduces all 7 committed fixtures byte for byte from the rejected fixture, is idempotent, fails on markers, quota data, request IDs, UUIDs, paths and token prefixes. Ripley: all WB-008 criteria and tasks hold (705 events in seq order, parentId chain unchanged, mapping to 2.9 complete, attribution partial); his advisories addressed.

Spike B findings for WB-011: member attribution partial (agentId reliable per dispatch; name model-supplied; agentName always general-purpose); members' shell calls reach the ConfigureSession handler (no SEC-01 finding); PermissionInvocation.SessionId is the root session, so key approvals per request/toolCallId; build transcript from the raw OnEvent stream; tolerate unknown and unmapped events; built-in GitHub MCP server off by default until WB-036 proves routing; macOS runtime sandbox inactive (WB-036).

Advisories for future captures: redact.py treats only system.message as prompt-bearing (instruction.update could carry custom instructions); it does not scan for JWT/Bearer/email; user.message datetime shows the UTC offset; per-run usage counters, experiment-group value and schema hashes remain; parentId often does not point at the previous event and timestamps can run backwards (replay by seq).

### 2026-12-13: D4 decided (WB-011): Option 1, Copilot SDK through Squad.Agents.AI on the bundled runtime only; Squad.Agents.AI [2.0.0] + GitHub.Copilot.SDK [1.0.29] (runtime 1.0.107) pinned in CPM; runtime binary source left open for WB-024/WB-090
**By:** Ripley
**What:** D4 decided (WB-011): Option 1, Copilot SDK through Squad.Agents.AI on the bundled runtime only; Squad.Agents.AI [2.0.0] + GitHub.Copilot.SDK [1.0.29] (runtime 1.0.107) pinned in CPM; runtime binary source left open for WB-024/WB-090
**References:** #11, PR #125, PR #126, #58, #66, #10, WB-024, WB-036, WB-090, docs/adr/0004-agent-runtime.md, docs/spikes/spike-a-sdk-approvals.md, docs/spikes/spike-b-events.md
**Why:** Applied the spec 2.13 decision rule to Spike A (5-minute hold, literal command, deny leaves no side effect: all PASS on the bundled runtime) and Spike B (members' shell calls reach the ConfigureSession handler; attribution partial). Decision: Option 1, bundled runtime only. ADR-0004 updated to Decided in PR #125 (Closes #11); spec-change PR #126 carries the 2.13 corrections and follow-ups and needs Product Owner approval.

Binding on the adapter: never set CliPath; refuse to start if the runtime Connection carries --allow-all/-tools/-paths/-urls/--yolo or is non-null; refuse when COPILOT_CLI_PATH or COPILOT_SDK_DEFAULT_CONNECTION is present (names only); set own handler on every session (Squad default is ApproveAll); allow once / deny only; key approvals per request/toolCallId, attribute members via toolCallId -> agentId; built-in GitHub MCP server off by default until WB-036; suppress GHCP001 in the adapter project only; re-capture fixtures on every SDK/runtime upgrade.

Pins in root Directory.Packages.props, no PackageReference yet (WB-024 adds both to Workbench.Core; CentralPackageTransitivePinningEnabled=false, so WB-024 references GitHub.Copilot.SDK directly). Build/format/tests pass, no lock-file churn.

Not decided: runtime binary source (build-time download vs pre-fetched with committed hash). Open item owned by WB-024 (dev/CI) and WB-090 (published outputs). Lead recommendation: commit per-RID SHA-256 of the 1.0.107 archives and verify in the build; refuse redirected download base URLs; CopilotCliBinaryPath with a verified archive for release builds.

RuntimeCapabilities: approvals supported (allow once/deny only, no session scope); shell and URL gates verified, edit/write/read/MCP unverified; no resolved paths; no handler cancellation token; member attribution partial; model/mode selection undecided pending WB-024 (SDK documents SetModelAsync, ListModelsAsync, MessageOptions.AgentMode; Autopilot never offered unless proven safe); steering unverified (reported unsupported); macOS runtime sandbox inactive.

Conditional issues: #58 in scope (comment posted); #66 stays conditional pending WB-024 (comment posted); #10 confirmed closed (comment posted).

### 2026-12-13: Review verdicts: REJECT PR #125 (WB-011 ADR) and PR #126 (runtime spec-change); revisions to Kane (#125) and Parker (#126)
**By:** Parker, Kane, Bishop
**What:** Review verdicts: REJECT PR #125 (WB-011 ADR) and PR #126 (runtime spec-change); revisions to Kane (#125) and Parker (#126)
**References:** #11, PR #125, PR #126, WB-024, WB-036, WB-053, WB-078, WB-090, SEC-02
**Why:** PR #125 (author Ripley) at 2a88984. Parker REJECT, Bishop REJECT. Required:
1. (Parker) ApprovalRequestKey: toolCallId repeats (curl raised url then shell with the same toolCallId; spec 2.9 Approval id is separate). The adapter mints the ApprovalId per handler invocation; toolCallId is for correlation and member attribution only; several approvals can be pending under one session id.
2. (Parker) Approvals row overstates coverage: only shell and url requests verified to reach the handler; the runtime decides which tool calls raise a request (task raised none). Add to RuntimeCapabilities.
3. (Parker) IRuntimeSession.ProcessIds unverified: neither spike checked whether the SDK exposes the copilot-runtime PID or its descendants (e.g. github-mcp-server). Record as unverified, owned by WB-024/WB-064, reported until proven.
4. (Bishop) Runtime-binary item: SDK 1.0.29 targets skip download and checksum when CopilotCliBinaryPath or CopilotSkipCliDownload is set; CopilotCliVersion can be overridden; obj/ cache trusted by marker; MSBuild reads properties from env. Required: every build compares the runtime files actually copied to output (at least the copilot-runtime wrapper and runtime.node / libcopilot_runtime; better a committed per-file manifest per RID) against committed values; build fails when COPILOT_CLI_DOWNLOAD_BASE_URL, CopilotCliReleaseBaseUrl, CopilotSkipCliDownload, a CopilotCliVersion other than 1.0.107, or CopilotCliBinaryPath is set (except the repo's own release target pointing at the verified pre-fetched archive); the check runs after _DownloadCopilotCli and before _CopyCopilotCliToOutput/_RegisterCopilotCliForCopy.
Advisories: model/mode rows "Unverified; reported as unsupported"; link Spike B mapping and default rule in EventStream row; task success:true means member finished; runtime writes session state to <project>/.squad/session-state/; ApprovalGates should name every kind SDK 1.0.29 defines.

PR #126 (author Ripley) at 53709e2. Kane REJECT, Bishop REJECT. Required (merged, deduplicated):
A. WB-024: add an AC refusing a non-null CopilotClientOptions.Connection after Squad applies its values (Kane 1, Bishop 1); env-var refusal tests per variable and per place including the connection environment; sentinel-value observable proving the value is never read or logged; state whether present-but-empty is refused; state Windows case-insensitivity of Environment keys.
B. WB-024: flag/refusal ACs need a side-effect observable (no runtime process started; recorder argv absent); the Squad-injected-flag case is produced with CliPath set to a recorder inside the test using the production hook — say so.
C. WB-024 runtime hash AC: check the runtime files copied to output on every build; fail on COPILOT_CLI_DOWNLOAD_BASE_URL, CopilotCliReleaseBaseUrl, CopilotSkipCliDownload, a CopilotCliVersion override and CopilotCliBinaryPath (except the release target's verified archive); tampered obj/ cache fails; hold for both binary sources; name the layer (CI build test). WB-090: keep the hash task, add an AC, add WB-024 to Depends on.
D. WB-024: add the task to check whether other environment variables (e.g. NODE_OPTIONS) can open permissions or redirect the runtime (ADR open item).
E. WB-024 MCP-off AC must be checkable: name the disable setting the test asserts and/or a live check that the event stream shows no builtin github-mcp-server connected (session.mcp_server_tools_loaded); prefer disabling the server over excluding tools by name.
F. WB-036 MCP AC needs pass/fail: a local test MCP server in the disposable repo whose tool writes a marker; handler receives the request; deny leaves no marker; allow creates it; if the request never reaches the handler the test fails and the server stays disabled.
G. WB-036 tool-kind AC: per-kind observables (request kind, member agentId, side effect on deny); an outcome for a kind that never asks; how the test forces the tool kind (writes arrive as shell); also cover the coordinator's edit/write/read routing, not only members.
H. WB-036: replace the stale "cover all three permission gates: tools, paths and URLs" task (full-CLI route, closed by SEC-02) with the new tool-kind task.
I. WB-036: name the layer for "handler on every session is the adapter's, not ApproveAll" (unit test of the hook in CI plus live test).
J. WB-036 approval keying: adapter-minted ApprovalId per handler invocation; toolCallId for correlation only (Parker's #125 finding).
K. WB-053 traversal AC: sentinel observable; assert the refusal reason is confinement and build the roster directly so the SEC-11 parse check does not short-circuit it.
L. WB-078 control-run AC: define the marker as written only by the injected command, absent before each run, separate path or deletion between control and real run, same arguments in both.
M. 5.2: list every permission kind SDK 1.0.29 defines (shell, url, read, write, mcp, custom-tool, hook, memory, workflow, extension-env-access, extension-management, extension-permission-access) and a rule that an unrecognised kind is shown as unknown and denied, never approved.
N. SEC-02: "refuses", not "controls or refuses" (the SDK falls back to the process environment).
O. 2.13 ConfigureSession row: qualify "covers team members" to members' shell calls (verified), others pending WB-036.
Advisories: per-request fixture test derives attribution from dispatch-two.events.jsonl; Spike A url/shell pair expected attribution "unknown member"; env-mutating tests in a non-parallel collection; Windows recorder must be an .exe; junction helper via P/Invoke or mklink /J outside the no-cmd.exe rule; first 2.21 bullet out of date; MCP servers configured by repo/user, hooks, extensions and custom agents need threat-model coverage; Bishop updates checklist after merge.

Lockout: Ripley may not revise #125 or #126. #125 revision to Kane (re-review by Parker and Bishop); #126 revision to Parker (re-review by Kane and Bishop).

**Scribe note:** Superseded for PR #125 by the re-reviews below and its APPROVE and merge (0f14183); for PR #126 by the re-reviews below and Kane's and Bishop's APPROVE at d067adc.

### 2026-12-13: Review verdicts: REJECT PR #125 revision 873d948; revision to Brett, runtime-binary item recorded as requirements for WB-024
**By:** Parker, Bishop
**What:** Review verdicts: REJECT PR #125 revision 873d948; revision to Brett, runtime-binary item recorded as requirements for WB-024
**References:** #11, PR #125, WB-024, WB-064, WB-090
**Why:** PR #125 at 873d948 (Kane's revision; Ripley locked out). Parker REJECT, Bishop REJECT. Permission kinds (12), ApprovalId identity and the unknown-event rule confirmed.

Parker required:
1. The 5-minute hold was verified only for the coordinator's shell and url requests (Spike A); members' requests reached the handler and were held 5 seconds (Spike B). Split the claim.
2. ProcessIds example: neither spike observed a descendant process (copilot-runtime only, "no other descendant", even with github-mcp-server connected). Remove the github-mcp-server child example; PID was obtained only by watching processes. (Advisory: SDK RPC Pid fields HostStartResult.Pid, TaskInfoShell.Pid for WB-024.)
3. With CopilotSkipCliDownload alone, nothing is downloaded, checked or copied (targets lines 176, 230); correct the parenthetical; the manifest check must fail on missing files.

Bishop required:
4. SDK private properties: an environment `_CopilotCliBinaryPath` survives (targets lines 85, 99, 179, 233) and is copied (211, 250) with the normal download and checksum running; refusal must cover Copilot* and _Copilot* names in environment and global properties; IntermediateOutputPath / BaseIntermediateOutputPath move the cache.
5. File list: output gets copilot/copilot.exe from _CopilotCliBinaryPath, copilot-runtime via prebuilds glob, runtime.node and every root/prebuild asset; a full per-RID manifest (no extra, missing or changed file under runtimes/<rid>/native/) is required, not preferred.
6. Targets description: with CopilotCliBinaryPath set, runtime.node and all root/prebuild assets including copilot-runtime still come from the obj/ cache (lines 201–206, 212, 244–249, 260–264), so the release exception as written controls only the copilot file.
7. Release exception abuse: global properties (/p:) override target-set values; the exception applies only when the property is not global and equals the release target's computed path, the release target fills the cache from the verified archive, and the full manifest check still runs on release builds.
8. PreserveNewest leaves tampered files in referencing projects' bin/; verify final runtimes/<rid>/native/ contents in build and publish output, or verify the manifest before launch.
Placement: after download, wired BeforeTargets on both copy targets.
Advisory: whether SDK 1.0.29 delivers an unrecognised kind to the handler or fails to deserialize is unverified (WB-036).

Coordinator scoping: the runtime-binary design is WB-024's (and WB-090's) work. The ADR records items 3–8 as factual SDK behaviour plus requirements WB-024 must meet and prove, not as a complete implementation design.

Lockout: Ripley and Kane may not revise #125. Revision assigned to Brett; re-review by Parker and Bishop.

**Scribe note:** Superseded by the re-review of PR #125 at 2ccb170, below, and then by its APPROVE and merge.

### 2026-12-13: Re-review of spec-change PR #126 at 54b411c: Bishop APPROVE, Kane REJECT (two WB-036 items); revision to Lambert
**By:** Bishop, Kane
**What:** Re-review of spec-change PR #126 at 54b411c: Bishop APPROVE, Kane REJECT (two WB-036 items); revision to Lambert
**References:** PR #126, WB-036, WB-024, WB-090
**Why:** PR #126 at 54b411c (Parker's revision; Ripley locked out).

Bishop APPROVE: all six items fixed; runtime-binary ACs testable and close every route found (verified against SDK 1.0.29 targets); SessionConfigBase.DisabledMcpServers exists; SEC-02 stricter, no SEC weakened. Advisories for WB-024/WB-090: launch-time manifest check is additional, not a replacement; any COPILOT_* env var fails the build (CI runners must not set them); cover resume session config for DisabledMcpServers; manifest must include .copilot-runtime-assets and .copilot-explicit-cli (release and normal manifests differ); environment-driven MSBuild imports can disable the check (threat-model line, WB-090 publish check as backstop); add refusal tests for variables found by the NODE_OPTIONS investigation.

Kane REJECT, two required:
1. WB-036 unknown-kind AC names the Fixture layer, but only shell and url payloads are captured: make it a CI unit test that builds each SDK 1.0.29 PermissionRequest* type (using the captured shell/url fixtures where they exist) and states how the unrecognised kind is fed to the adapter's mapping.
2. WB-036 per-kind live AC (edit/write, URL fetch, read; coordinator and member) checks only deny: add an allow-once run per kind showing the side effect happens (file written, local listener hit, read content appears), per 2.15.
Kane advisories: empty env value must be tested in a child process (empty string deletes in .NET); live MCP-off check needs a positive control (local test MCP server connected in the same run); add a "CI build test" row to 2.15; WB-024 should list the Copilot* names its build tests use; WB-078 checks the marker after the shim exits, with a timeout.

Lockout: Ripley and Parker may not revise #126. Revision assigned to Lambert; re-review by Kane (and Bishop for the changed blocks).

**Scribe note:** Superseded by Kane's re-review at d74f63d, below, and then by Kane's and Bishop's APPROVE at d067adc.

### 2026-12-13: Re-review of PR #125 at 2ccb170: Parker APPROVE, Bishop REJECT (ADR/spec WB-090 mismatch only); revision to Lambert
**By:** Parker, Bishop
**What:** Re-review of PR #125 at 2ccb170: Parker APPROVE, Bishop REJECT (ADR/spec WB-090 mismatch only); revision to Lambert
**References:** #11, PR #125, PR #126, WB-090, WB-046
**Why:** PR #125 at 2ccb170 (Brett's revision; Ripley and Kane locked out).

Parker APPROVE: hold-time split, ProcessIds evidence and SDK targets facts all fixed and verified line by line; ADR sufficient for WB-012. Advisory: record the member 5-minute hold in WB-046's spec task (being added in #126).

Bishop REJECT, one required: the ADR phase table gives WB-090 requirements 1–6 on publish output, while #126's WB-090 only requires a publish check with no negative test. Fix in lockstep: ADR WB-090 row = requirements 1 and 2 on each RID's publish output plus a CI test that a changed/extra/missing published file fails the publish job, requirements 3–5 inherited from WB-024's targets; #126 WB-090 gains that negative test AC. Every route from Bishop's earlier reviews is closed by requirements 1–6. Advisories: runtime.node is also copied under its own name via the prebuilds glob; IntermediateOutputPath/BaseIntermediateOutputPath as global properties (defence in depth, caught by requirement 1); COPILOT_* variables on CI runners; spell out two checks (before copy, final output); prefer build/publish-time verification over launch-time.

Lockout: Ripley, Kane and Brett may not revise #125. Revision assigned to Lambert (also revising #126); re-review by Bishop.

**Scribe note:** Superseded by Bishop's APPROVE at 0512eff and the merge of PR #125, below.

### 2026-12-13: WB-011 (PR #125) APPROVED and merged; Bishop APPROVE on #126 at d74f63d
**By:** Bishop, Parker
**What:** WB-011 (PR #125) APPROVED and merged; Bishop APPROVE on #126 at d74f63d
**References:** #11, PR #125, PR #126, WB-036, WB-090
**Why:** PR #125 (ADR-0004, WB-011): Parker APPROVE at 2ccb170; Bishop APPROVE at 0512eff (Lambert's revision aligning the WB-090 row with #126 and naming two separate checks in requirements 2 and 5). CI green on macOS, Windows, Ubuntu. Squash-merged as 0f14183; issue #11 closed; lockout wb-011 cleared.

PR #126 (spec change, runtime): Bishop APPROVE at d74f63d (all changes keep or tighten security; WB-090 negative publish test closes his #125 finding). Advisory: WB-036 says a live check of whether the SDK delivers an unrecognised permission kind to the handler belongs with the live tests, but no task or AC creates it; record it as a follow-up task or RuntimeCapabilities entry. Kane's re-review pending; then Product Owner approval before merge.

### 2026-12-13: REJECT spec-change PR #126 at d74f63d (two items); revision to Brett
**By:** Kane
**What:** REJECT spec-change PR #126 at d74f63d (two items); revision to Brett
**References:** PR #126, WB-036, WB-090
**Why:** Kane re-review of #126 at d74f63d (Lambert's revision). Prior two items fixed (unknown-kind is a CI unit test; per-kind live tests have deny and allow-once legs). Kane verified by reflection over SDK 1.0.29: the 12 kinds match PermissionRequest's JsonDerivedType list; the base type is public, constructible, UnknownDerivedTypeHandling = FallBackToBaseType.

Required:
1. WB-036 unknown-kind AC: replace "a live check belongs with the other live tests" (unowned) with a requirement that the CI unit test also deserialises a JSON request with an unrecognised kind through the SDK's own JSON contract, obtains the base PermissionRequest, and feeds it to the adapter's production entry point (shown as unknown, denied). This also closes Bishop's advisory.
2. WB-090 new AC: name the layer "CI build test" (widen the 2.15 row to cover publish); the observable is the publish-output check step/command exiting non-zero naming the cause against a tampered published runtimes/<rid>/native/ (not "the publish job"); and test the inheritance claim with at least one publish-mode case (a forbidden property or environment variable makes dotnet publish fail naming the cause), or cite a WB-024 test that runs under publish.

Lockout: Ripley, Parker, Lambert may not revise #126. Assigned to Brett; re-review by Kane and Bishop.

**Scribe note:** Superseded by Kane's and Bishop's APPROVE verdicts for PR #126 at d067adc after Brett's revision, below.

### 2026-12-13: Spec-change PR #126 APPROVED by Kane and Bishop at d067adc; awaiting Product Owner approval
**By:** Kane, Bishop
**What:** Spec-change PR #126 APPROVED by Kane and Bishop at d067adc; awaiting Product Owner approval
**References:** PR #126, WB-024, WB-036, WB-046, WB-053, WB-078, WB-090
**Why:** PR #126 at d067adc (Brett's revision; Ripley, Parker, Lambert locked out). Kane APPROVE: WB-036 unknown kind now a CI unit test through the SDK's own JSON contract and the adapter's production entry point; WB-090 negative test is a CI build test on the check step with a publish-mode inheritance case; 2.15 row widened. Bishop APPROVE: no security gap; consistent with merged ADR-0004 WB-090 row; resolves his earlier advisory. No required changes, no advisories. Lockout spec-runtime cleared. Merge waits for the Product Owner's explicit approval (working agreement 2).

**Scribe note:** The Product Owner approved PR #126 and it was merged as d6bc0c0, below.

### 2026-12-13: WB-012 runtime contract shape: broker required on SessionStartRequest; ApprovalDecision is a two-instance sealed class; NFR-08 enforced inside Core by namespace, not by package absence
**By:** Parker
**What:** WB-012 runtime contract shape: broker required on SessionStartRequest; ApprovalDecision is a two-instance sealed class; NFR-08 enforced inside Core by namespace, not by package absence
**References:** #12, PR #127, WB-012, WB-013, WB-019, WB-024, WB-025, WB-035, WB-036, ADR-0004, Ripley, Kane
**Why:** From WB-012 (PR #127). Contracts in Workbench.Core.Runtime / .Approvals / .Sessions.
1. SessionStartRequest has a required IApprovalBroker: no session can start without a broker, so no adapter can fall back to Squad's ApproveAll default. IRuntimeSession gains SessionId (2.10 sketch adjusted as allowed).
2. ApprovalDecision is a sealed class with a private constructor and exactly two instances (AllowOnce, Deny), not an enum, so no cast or default makes a third decision. ApprovalState (2.9) is separate; every state but Allowed goes to the runtime as Deny.
3. PermissionKind = the 12 SDK 1.0.29 kinds + Unknown (default 0). FromWireName is exact and case-sensitive; Unknown and undefined values are always denied and never pending in the broker.
4. Broker cancellation completes as Deny (state Cancelled), not by throwing; the adapter also maps any broker exception to deny. ApprovalRequest has no member field; Sessions attributes via ToolCallId and events.
5. RuntimeEvent hierarchy is closed; RuntimeEventMap (internal) gives each type its 2.9 entry kind and/or state change; UnmappedRuntimeEvent is the only log-only type; events never cause Starting/Stopping/Stopped. Tests enforce exhaustiveness by reflection.
6. NFR-08: because WB-024 will add the SDK to Core (adapter in Workbench.Core.Runtime.Copilot), the architecture tests do not assert Core has no SDK package. They assert: no type outside Workbench.Core.Runtime.Copilot exposes a GitHub.Copilot*/Squad.Agents* type in any signature; no .cs under src outside src/Workbench.Core/Runtime/Copilot names those namespaces; no project but Core references those packages. WB-024 must put all SDK code in that namespace and folder.
7. SessionStatus and TranscriptEntryKind were added as 2.9 vocabulary enums; WB-019 and WB-025 own the models and should reuse them.

**Scribe note:** Item 5 is superseded by Ripley's R1 in the PR #127 review below: UnmappedRuntimeEvent was removed from the hierarchy and the adapter logs unmappable events through its own injected logger.

### 2026-12-13: REJECT PR #127 (WB-012 contracts) at c298b17; revision to Brett
**By:** Ripley, Kane, Bishop
**What:** REJECT PR #127 (WB-012 contracts) at c298b17; revision to Brett
**References:** #12, PR #127, WB-012, ADR-0004
**Why:** All three reviewers REJECT PR #127 at c298b17 (Parker). Parker locked out; revision assigned to Brett.

Ripley (Lead) required:
R1. AC "every runtime event maps to a 2.9 entry kind or state change": remove UnmappedRuntimeEvent from the hierarchy and map; the adapter logs unmappable events through its own injected logger (ADR-0004 EventStream row requires only "logged and not shown"). Coordinator ruling: Ripley's fix adopted; Kane considered the exemption acceptable, but removal satisfies both readings and the ADR.
R2a. PermissionRequested ordering contradicts itself (in Pending vs yielded before RequestAsync): pick one order, e.g. broker registers in Pending before RequestAsync returns its task; adapter calls RequestAsync, yields the event, then awaits. Always-denied kinds never appear in Pending.
R2b. Cancelled/Expired PermissionResolved are yielded before the terminal event; PermissionResolved moves to Running only from AwaitingApproval with no other pending approval; a Cancelled outcome changes no state (no transition from Stopping other than to Stopped).
R2c. PermissionRequested for an always-denied kind makes a system entry only, no state change.
Ripley confirmed: AC "no reference to any SDK package" is satisfied at this PR and Parker's guard approach is correct given spec 2.8; all design choices endorsed; contracts fit both SDK and ACP runtime options.

Bishop required: state in adapter guarantees that the only path to allow is a non-null ApprovalDecision.AllowOnce from RequestAsync followed by a successful PermissionResolved; every other exit (any exception anywhere in the handler, null or faulted result, cancellation) is deny (ADR-0004 HandlerCancellation, threat model T-A1, checklist Sec01_NoCodePathReturnsAllowWithoutBrokerDecision).

Kane required (mutations passed 34/34):
1. SDK use via <Using Include> in a project or Directory.Build.props, Compile Include from outside src/, attributes and generic constraints escape the guards: scan all MSBuild files repo-wide for SDK <Using> and out-of-src Compile Include, and/or scan method IL outside the adapter for SDK tokens (no new dependency; Roslyn would need a spec change per WA9).
2. Package check reads only PackageReference in csproj: a conditional PackageReference in Directory.Build.props or GlobalPackageReference escapes; check non-Core projects' lock-file Direct entries (or referenced assemblies).
3. Committed positive controls for the source regex, package and MSBuild scans.

Advisories: move FromWireName into the Copilot adapter or name it Copilot's; RuntimeCapabilities record equality with a set; ModeSelection has no request field yet; ADR-0004 names WB-023 as RuntimeCapabilities owner (wrong); null broker runtime check; VerifiedPermissionKinds immutable and Unknown-free; SessionStartRequest Agent/Model SEC-11 note; pin entry kind per event; capability default test covers non-bool; align source-scan and signature-scan exemptions.

**Scribe note:** Superseded by the re-review of PR #127 at 0cc70a8, below, and then by its APPROVE and merge at 858732d.

### 2026-12-13: PR #127 at 0cc70a8: Bishop APPROVE, Ripley and Kane REJECT; revision to Lambert with compiled-output guard direction
**By:** Ripley, Kane, Bishop
**What:** PR #127 at 0cc70a8: Bishop APPROVE, Ripley and Kane REJECT; revision to Lambert with compiled-output guard direction
**References:** #12, PR #127, WB-012, WB-019, WB-036, WB-044
**Why:** PR #127 (WB-012) at 0cc70a8 (Brett's revision; Parker locked out; now Brett locked out too).

Bishop APPROVE: fail-closed exits stated; ordering/termination open no allow path. Advisory for WB-036/WB-044: on any handler failure the adapter withdraws/cancels the broker request so the journal matches what the runtime received.

Ripley REJECT (R1, R2a/b/c fixed). R3: EffectOf fallback admits transitions not in 2.9 (AwaitingInput from Starting/AwaitingApproval; Completed from Starting/AwaitingApproval/AwaitingInput). Restrict AwaitingInput and SessionCompleted to change state only from Running (entry-only elsewhere) and add an exhaustive event x state x pending test that every non-null change is a 2.9 edge. Advisory: "cancelled or expired by the end of the session" wording; end of session yields only Cancelled.

Kane REJECT: m1a/m1b/m2/m2b now caught; new escapes m5 (imported .targets Compile Include resolved against the wrong base dir), m6 (Using Include via $(property) not fail-closed), m7 (dot-directory .props skipped); root cause R4: no compiled scan of Cli/App, and after WB-024 the SDK arrives transitively. Same EffectOf finding as Ripley (R5), with mutations e1/e2 passing.

Coordinator direction for the revision (to end the text-scan arms race): prove the rules on compiled output. (1) Workbench.Cli, Workbench.App and the test assembly reference no SDK assembly (GetReferencedAssemblies), so transitive SDK cannot be used there; (2) Core's actual compile set, read from the built assembly's portable PDB source documents (System.Reflection.Metadata, in-box), contains only files under src/Workbench.Core, and SDK-using source is only under the adapter folder; (3) keep Core IL and signature scans; (4) make the MSBuild Using scan fail closed on $(, @(, %( and scan dot-directories except .git and .claude/worktrees. Positive controls for each.

**Scribe note:** Superseded by the APPROVE verdicts and merge of PR #127 at 858732d, below.

### 2026-12-13: WB-012 (PR #127) APPROVED and merged; WB-013 started (Kane)
**By:** Ripley, Kane, Bishop
**What:** WB-012 (PR #127) APPROVED and merged; WB-013 started (Kane)
**References:** #12, #13, PR #127, WB-012, WB-013
**Why:** PR #127 at 858732d (Lambert's revision): Ripley APPROVE (R3 fixed, 2.9 edge set exact, Lead review AC met against both runtime options), Kane APPROVE (m0 passes; m1a–m11 and e1–e7 caught; guards fail on stale, missing or mismatched builds; Windows CI exercised), Bishop APPROVE at 0cc70a8 (fail-closed exits), unaffected by the last revision. CI green on three systems. Squash-merged as 5347298; #12 closed; lockout wb-012 cleared.

Advisories carried forward: WB-019/WB-036 surface a pending approval while AwaitingInput and keep AwaitingApproval-with-nothing-pending short; WB-036/WB-044 withdraw the broker request on handler failure so the journal matches the runtime; contributor docs note that compiled-output tests need a full solution build; tighten the obj/ generated-file allowlist to exact names and flag CreateItem/Output ItemName=Compile (defence in depth); move FromWireName into the Copilot adapter or name it Copilot's; ADR-0004 names WB-023 as RuntimeCapabilities owner (WB-012 added it).

WB-013 (#13, owner Kane, go:yes, depends on #12) started.

### 2026-12-13: WB-013: fake runtime lives in tests/Workbench.Tests/Fakes; fake agent is a new test-only project tests/Workbench.FakeAgent with fail-closed guards
**By:** kane
**What:** WB-013: fake runtime lives in tests/Workbench.Tests/Fakes; fake agent is a new test-only project tests/Workbench.FakeAgent with fail-closed guards
**References:** WB-013, #13, PR #128, WB-012, WB-026, WB-035, WB-064
**Why:** 1. Placement (spec 2.8 "Core tests with the fake runtime"): FakeSessionRuntime, FakeApprovalBroker, ManualTimeProvider, SessionStateTracker, RuntimeEventAssert, ScenarioDriver live in tests/Workbench.Tests/Fakes (namespace Workbench.Tests.Fakes). None of it is product code.
2. Scenarios are JSON files in tests/Workbench.Tests/Fakes/Scenarios. They are copied to the test output and loaded strictly (unknown fields rejected, step order validated). Each file can carry `run` (how the human plays) and `expect` (event order, states, decisions returned). One theory plays them all.
3. The fake agent is a new executable project, tests/Workbench.FakeAgent, referenced by Workbench.Tests so its apphost is copied next to the tests. It references nothing. Guard extension: a Rules entry (no Core/App/Cli/Tests, no Avalonia/SDK), plus allow-lists: no reference items in the csproj, an empty lock file, a built dll that references only System.*, and no SDK namespace in Fakes/ or FakeAgent sources.
4. Process tree kill in FakeAgentProcess is test support only. It uses Process.Kill(entireProcessTree: true) on PIDs we started. The child is reached only through a handle opened while the agent reported it. WB-026 owns the product's tree kill and WB-064 owns orphan reaping. "Gone" is proven by process exit and by EOF on the inherited stdout pipe.
5. ManualTimeProvider is our own because Microsoft.Extensions.TimeProvider.Testing is not in spec 2.17 (WA9).
6. The adapter cannot tell Expired from Denied through RequestAsync, so the fake reports a deny that did not come from the end of the session as Denied. Flag for WB-024/WB-035 if Expired must be reported distinctly.

### 2026-12-13: PR #128 (WB-013) at 360b848: Brett APPROVE, Parker REJECT (stop race); revision to Lambert; Expired-vs-Denied contract gap recorded for Ripley
**By:** Parker, Brett
**What:** PR #128 (WB-013) at 360b848: Brett APPROVE, Parker REJECT (stop race); revision to Lambert; Expired-vs-Denied contract gap recorded for Ripley
**References:** #13, PR #128, WB-013, WB-012, WB-045, WB-035
**Why:** PR #128 (Kane, fake runtime) at 360b848.

Brett APPROVE: FakeAgent wiring, locked restore, no lock drift, tree kill by handle only, CI TRX shows all process tests pass on three OSes, entireProcessTree:false mutation fails 4 tests at the 30 s bound with no hang, guards fail-closed. Advisory: control test should wait briefly before Assert.False(BothEnded.IsCompleted) so the EOF evidence is meaningful.

Parker REJECT, one required: FakeRuntimeSession.StopCoreAsync cancels _approvalsCts before _sessionCts with an await between; a runner parked on a waited approval resumes and can play to SessionCompleted after StopAsync (11/2000 probe runs), violating the IRuntimeSession contract (after stop, Cancelled per pending approval, then end without a terminal event). Fix: stop the runner before releasing handlers (cancel _sessionCts first, or refuse all emits except PermissionResolved once stopped) and add a stop test for a waited approval followed by more steps. Advisories: await the broker with the session token (WaitAsync) inside the existing catch; Cancelled event vs broker-recorded Allowed mismatch on stop (safe, records disagree).

Contract gap (not blocking #128, untracked until now): WB-012's PermissionResolved.Outcome can be Expired, but IApprovalBroker.RequestAsync returns only AllowOnce/Deny, so an adapter cannot distinguish Expired from Denied. Must be resolved before the deny-after timeout (WB-045) lands — options: RequestAsync reports the final ApprovalState, or the adapter reads the outcome back from the broker. Owner: Ripley (contracts), against WB-045/WB-035/WB-024. Needs an issue with PO go:yes.

Lockout: Kane may not revise #128. Assigned to Lambert; re-review by Parker (and Brett for the control-test change).

**Scribe note:** The stop-race REJECT is superseded by Parker's and Brett's APPROVE verdicts and the merge of PR #128 at e5e2cba, below. The Expired-vs-Denied contract gap remains open.

### 2026-12-13: WB-013 (PR #128) APPROVED and merged
**By:** Parker, Brett
**What:** WB-013 (PR #128) APPROVED and merged
**References:** #13, PR #128, WB-013
**Why:** PR #128 at e5e2cba (Lambert's revision after Parker's REJECT; Kane locked out): Parker APPROVE (stop race gone: 5x5,000 runs per mode clean; token-ignoring broker no longer hangs stop; old code fails all probes), Brett APPROVE (500 ms control wait meaningful, tree kill on every path, CI green on three OSes). Squash-merged as 0342d75; #13 closed; lockout wb-013 cleared.
Advisory: FakeRuntimeSession doc should say after stop the events are Cancelled resolutions of still-pending requests plus the resolution of any decision already made (Allowed can be yielded if the human decided before the session token was cancelled), or Emit could refuse non-Cancelled resolutions while stopping.

### 2026-12-13: PO approved spec-change PR #126 (runtime decision follow-through); merged as d6bc0c0
**By:** Coordinator
**What:** PO approved spec-change PR #126 (runtime decision follow-through); merged as d6bc0c0
**References:** PR #126, Ripley, #24, #36, #46, #51, #52, #53, #78, #90
**Why:** On 2026-12-13, Chris Woodruff (Product Owner) wrote "approve PR #126". That is the WA2 sign-off for the spec change covering SEC-02, WB-024, WB-036, WB-046, WB-053, WB-078, WB-090, 5.2 and 2.15. The PR had been approved by Kane and Bishop, CI was green, and it was squash-merged at head d067adc as d6bc0c0. Next step: Ripley updates the bodies of issues #24, #36, #46, #51, #52, #53, #78 and #90 from the merged spec.

### 2026-12-13: PO merged PR #117 (WB-009, Spike C) as d646ad1; issue #9 closed
**By:** Coordinator
**What:** PO merged PR #117 (WB-009, Spike C) as d646ad1; issue #9 closed
**References:** PR #117, #9, WB-009, Ripley, Bishop
**Why:** On 2026-12-13, Chris Woodruff (Product Owner) accepted and merged PR #117 himself, as commit d646ad1, and issue #9 is closed. Two steps planned for before the merge did not happen:
- A non-author did not record the H6 result or the "carry Spike C Windows to M5" decision in docs/spikes/spike-c-shell.md and on #9.
- Ripley and Bishop did not re-review.

On main, the spike doc still says H6 is unproven and does not mention the M5 carry. Follow-up: once the PO gives the H6 outcome, record it and the M5 carry in a docs-only PR from a non-Lambert member, reviewed by Ripley.

**Scribe note:** The follow-up was done in docs-only PR #129, squash-merged as c53fc7b; see the H6 entry below.

### 2026-12-13: PO verified M0 locally on macOS: tests pass, empty app window opens
**By:** Coordinator
**What:** PO verified M0 locally on macOS: tests pass, empty app window opens
**References:** #18, WB-018, docs/dev/setup.md
**Why:** On 2026-12-13, Chris Woodruff (Product Owner) ran M0 on his own Mac:
- The prerequisite check passed. The telemetry opt-out variables were then set.
- The CI test suite passes.
- Workbench.App opens its empty window.

Before this, the solution would not load. The cause was environmental: the IDE resolved .NET from /usr/local/share/dotnet, which had only SDKs 8.0.427 and 11.0.101, and global.json pins 10.0.4xx. Installing the .NET 10 SDK fixed it, with no repo change. Possible docs follow-up: docs/dev/setup.md could warn that IDEs launched from the Dock use /usr/local/share/dotnet, not a dotnetup or terminal install. This counts as evidence for the WB-018 (#18) exit review, not as the exit sign-off.

### 2026-12-13: Spike C check H6 PASSED on the PO's Mac: an ad-hoc-signed .app delivers macOS notifications once allowed
**By:** Coordinator
**What:** Spike C check H6 PASSED on the PO's Mac: an ad-hoc-signed .app delivers macOS notifications once allowed
**References:** #9, WB-009, PR #117, PR #129, Brett, Parker, Ripley
**Why:** On 2026-12-13, Chris Woodruff (Product Owner) ran check H6 on his Mac (macOS 27.3, arm64) and reported "H6 passes".

His first run returned authorizationStatus=0 (not determined) and macOS showed no prompt, because the bundle was not registered with Launch Services. After the bundle was ad-hoc signed (make-bundle.sh adhoc) and registered with lsregister -f, the prompt appeared. Once he allowed notifications, banners were delivered.

Consequence: macOS notifications through Avalonia.Labs.Notifications in a .app bundle do not need Developer ID signing. Signing remains required for distribution (2.12 Trust). Developers must register a local bundle with Launch Services before it can ask for permission. H7 (clicking a banner activates the app) has not been reported.

Follow-up: a non-Lambert member records H6 and the Windows-to-M5 carry decision in docs/spikes/spike-c-shell.md and on #9, in a docs-only PR.

Recorded: PR #129 was squash-merged as c53fc7b on 2026-12-13, after Ripley approved head 165f99c, Parker's revision after Brett was locked out.

### 2026-12-13: PR #129 (head 8b6bc5d) REJECT: Spike C H6 doc claims more than the facts, keeps stale H6 text, and its new reproduce step can drop notify un
**By:** Ripley
**What:** PR #129 (head 8b6bc5d) REJECT: Spike C H6 doc claims more than the facts, keeps stale H6 text, and its new reproduce step can drop notify un
**References:** PR #129, #9, #117, WB-009, Brett, docs/spikes/spike-c-shell.md
**Why:** Verdict: REJECT. Reviewed PR #129 (Brett, head 8b6bc5dcc91661f64b57ff230e058aba80aeffb1), docs/spikes/spike-c-shell.md only. Scope is fine: no other file changed, and it says "Refs #9", which is correct for a closed issue. What is right: the H6 pass on 2026-12-13 on macOS 27.3 arm64, the first attempt's log values (authorizationStatus=0, granted=False, UNErrorDomain code=1, no prompt, no Settings entry, bundle id found), the second attempt (adhoc plus lsregister -f, then the prompt, allow, banners), H7 still open, Windows carried to M5 (section note and H9 row), and Developer ID still required for distribution under 2.12 Trust.

Required changes:
1. Claims beyond the facts about the backend. Nothing in the doc says which backend produced the banners is unknown. Summary row "macOS notification approach" (line 18) and Recommendation 2 (line 196) put "Avalonia.Labs.Notifications ... inside a .app bundle" next to "H6 passed ... delivers notifications". That reads as Labs being proven to deliver. The "H6 result" section must state that the backend is unknown (H6 sent both notify un and notify labs), and the Labs recommendation must not cite H6 as proof that Labs delivers.
2. Claim beyond the facts about System Settings. "The System Settings > Notifications entry appears only after that first request" (line 166, and again in the paragraph at line 189) is not an accepted fact. The accepted fact is only that the app asks for permission when it receives notify un. Remove the sentence or reword it to state only what was observed.
3. The H6 check row (line 151) contradicts the new facts. It still says to click Allow first and then send notify un and notify labs, but the prompt appears only after notify un. Its expected result also still says "This decides whether macOS notifications work without Developer ID signing". Fix the order to: notify un, then Allow, then send again. Also mark the row as passed or point to the H6 result.
4. The osascript stopgap line is now misleading. Line 94 says "Use it only as a stopgap if H6 fails and signing is not yet available". H6 passed, so the condition can no longer happen, and with the summary row (line 18, "only as a stopgap") it suggests a live fallback plan. Reword both to say it is not needed now that H6 passed, or mark them as superseded.
5. The new reproduce step is racy. `echo "notify un" >> /tmp/spikec.ctl` comes right after `open -n`, but `open` returns before the app starts polling. Control.Start (App.cs:44, after the window, tray and Notifiers init) sets the read offset to the current file length (Control.cs:22). A line written before that point is skipped silently, so the step can fail to trigger the prompt. Add a wait, for example until /tmp/spikec.log contains "control channel polling", before sending notify un.

Advisory (not part of the verdict): line 159 says "his Mac". The facts do not state this, so "the Product Owner's Mac" is safer. The headline "Developer ID signing is not." at line 20 is qualified in the same cell, but it would read better as "not for notifications".

**Scribe note:** Superseded by Ripley's APPROVE of PR #129 at 165f99c, below, and its merge as c53fc7b.

### 2026-12-13: PR #129 head 165f99c (Spike C H6 result doc): APPROVE
**By:** Ripley
**What:** PR #129 head 165f99c (Spike C H6 result doc): APPROVE
**References:** PR #129, Parker, WB-009, Spike C
**Why:** Re-review of PR #129 at 165f99c2c48f1577d2130c3d209ebe123f611a6c (previous rejection at 8b6bc5d). Only docs/spikes/spike-c-shell.md changed (PR file list and compare 8b6bc5d...165f99c).

All five rejection reasons are resolved:
1. Labs overclaim: the doc now says which backend delivered is unknown and calls Labs delivery on macOS "unproven". It says this in the summary row (l.18), the "What this shows" section (l.92), macOS rec 1 and 4 (l.98, l.101), the H6 result (l.166) and Recommendation 2 (l.202). Each place says a labs-only test must confirm Labs.
2. The "Settings entry appears only after the first request" claim is removed from the H6 result and the reproduce prose. Line 92 ("created a settings entry") and line 172 (the leftover entry) describe the original spike run, not H6. Leaving them is acceptable.
3. The H6 check row now has the right order (lsregister, launch, notify un, Allow, then notify un and notify labs) and is marked Passed on 2026-12-13.
4. The osascript stopgap is marked superseded because H6 passed (l.18, l.94).
5. The control-channel race is fixed. Both launches are followed by `until grep -q "control channel polling" /tmp/spikec.log`. Control.Start creates the file if it is missing, sets the offset to the current length, starts the timer, and only then calls Log.Write("control channel polling {path}"). Log.Init runs in Program before App, and Log.Write appends with File.AppendAllText, with a timestamp prefix, so a substring grep matches. The wait string is correct and the offset is already set when it appears. The `rm -f /tmp/spikec.log` before each launch is correct because Log appends; without it the second wait would match the first run's line.

Advisories: "his Mac" is now "the Product Owner's Mac". The signing headline now says signing is "required for distribution, not for notifications", which matches the facts.

No new claim goes beyond the accepted facts: H6 passed on 2026-12-13 on macOS 27.3 arm64; first attempt status 0, granted=False, code=1; backend unknown; permission asked only on notify un; H7 still open; Windows carried to M5; Developer ID needed for distribution.

No changes required. No new advisories.

## Governance

- All meaningful changes require team consensus
- Document architectural decisions here
- Keep history focused on work, decisions focused on direction


## Active Decisions (continued, merged 2026-12-13)

### 2026-12-13: PO confirmed D3, D5, D6, D7, D8 and D12 as written (WB-002); spec-change PR #130 approved and merged as eef8a1b, #2 closed
**By:** Coordinator (PO decisions); Kane (review)
**What:** PO confirmed D3, D5, D6, D7, D8 and D12 as written (WB-002); Kane APPROVED PR #130 at d3c78ea; PO approved PR #130, merged as eef8a1b, #2 closed
**References:** #2, WB-002, #17, PR #130, #92, #94, Kane, Ripley
**Why:** Final outcome: PR #130 APPROVED (Kane, head d3c78ea) and approved by the PO under WA2; squash-merged as eef8a1b; #2 closed. Entries in order:

#### PO confirmed D3, D5, D6, D7, D8 and D12 as written (WB-002)
**By:** Coordinator
**References:** #2, WB-002, #17, Ripley

On 2026-12-13, Chris Woodruff (Product Owner) wrote "confirm D3, D5, D6, D7, D8 and D12" and confirmed every assumed decision in spec 2.4 without change:
- D3: macOS tier 1, Windows tier 2, Linux tier 3.
- D5: GitHub Copilot only, behind ISessionRuntime.
- D6: personal use first. Signing and notarization happen only if the owner decides to distribute. Issues labeled conditional that depend on D6 stay conditional.
- D7: MIT.
- D8: "Squad Workbench", repository squad-workbench, application id dev.squadworkbench.app, root namespace Workbench.
- D12: independent project, with the NOTICE kept.

The PO also said he will contact the squad-hub maintainer (WB-017, #17). That issue stays open until he does, and the upstream issue link is then added to the D12 record.

Follow-up: Ripley opens a spec-change PR moving the six records from Assumed to Decided, naming the PO, in spec 2.4 and in ADRs 0003, 0005, 0006, 0007, 0008 and 0012. That PR needs the PO's approval under WA2.

#### Kane review of PR #130 (WB-002, head d3c78ea): APPROVE
**By:** Kane
**References:** #130, #2, #17, #92, #94, ripley

Verdict: APPROVE for PR #130 at head d3c78ea4adc3accaf3b35ede97e1334734b90ba6 (author Ripley).

Evidence:
- Spec 2.4: the Status column for D3, D5, D6, D7, D8 and D12 now reads "Decided by owner: confirmed by the Product Owner, Chris Woodruff, on 2026-12-13 (WB-002)". The Default column is byte-identical. The spec diff is 6 lines changed, all in the Status column.
- ADRs 0003, 0005, 0006, 0007, 0008 and 0012: only the header Status line and the Status section change. Context, Decision and Consequences are untouched. The wording follows ADR-0001 ("Changing it requires a spec-change pull request approved by the Product Owner"). ADR-0006 repeats D6's existing text word for word and adds nothing new.
- README index: all six rows say Decided. The ADR-0012 row notes that WB-017 is pending.
- ADR-0012: it says the maintainer "has not yet been told" and that "no upstream issue exists". The "Upstream issue: not yet opened (WB-017)" line is unchanged. It does not claim that anyone contacted the maintainer.
- D6 comments: #92 and #94 have accurate outcome comments, and both stay conditional. That matches D6, because no decision to distribute has been made. Every open conditional issue was checked (#2, #10, #43, #58, #66, #92, #94). In the spec, only WB-092 and WB-094 are gated on D6 (spec lines 3174 and 3224). #43 depends on Spike C, #58 on Spike B and WB-011, #66 on WB-024 and runtime capabilities, and #10 on Spike A. Skipping comments on those issues is correct.
- Spec 2.4 intro ("asks the Product Owner to confirm or change the ones marked 'assumed'"): not a gap. No requirement asks for it to change, it is not false, and editing it would be a spec edit outside the "status text only" scope.
- README "Assumed" status-values row note: within scope. It is status text in the ADR index, it is accurate, and it keeps the table consistent now that no record holds that status.

Advisory (not required by WB-002): in a later spec-change, the 2.4 intro could be put in the past tense, since no row is marked "assumed" any more.

#### PO approved spec-change PR #130 (D-records decided); merged as eef8a1b, #2 closed
**By:** Coordinator
**References:** PR #130, #2, WB-002, #17, Kane, Ripley

On 2026-12-13, Chris Woodruff (Product Owner) wrote "approve PR #130". That is his working-agreement-2 sign-off for marking D3, D5, D6, D7, D8 and D12 as decided in spec 2.4 and ADRs 0003, 0005, 0006, 0007, 0008 and 0012. Kane had approved the PR at head d3c78ea. It was squash-merged as eef8a1b, which closed #2 (WB-002). ADR-0012 still has telling the squad-hub maintainer pending under #17.

### 2026-12-13: PO signed off M0 exit (#18 closed): M0 is complete
**By:** Coordinator
**What:** PO signed off M0 exit (#18 closed): M0 is complete
**References:** #18, WB-018, #17
**Why:** On 2026-12-13, Chris Woodruff (Product Owner) wrote "M0 is complete, sign-off on #18". The sign-off is recorded on #18, and #18 is closed as completed.

Carried forward:
- #17 (WB-017) stays open with the PO.
- Spike C check H7 is still open.
- The Spike C Windows checks move to M5.
- M1 was released earlier the same day with go:yes.

### 2026-12-13: M1 design review
**By:** Ripley
**What:** M1 design review
**References:** #19, #20, #21, #22, #23, #24, #25, #26, #27, #28, #29, #30, #31, #32, #33, #34, WB-012, WB-013, WB-035, WB-036, WB-044, WB-045, WB-064, WB-090, ADR-0004, Parker, Lambert, Kane, Bishop, Brett
**Why:** M1 Design Review (ceremony: Design Review, facilitator Ripley). Scope: go:yes issues in milestone "M1 Walking skeleton", #19-#34. Read against spec 2.5-2.19, 3.2, ADR-0004, WB-012 contracts (src/Workbench.Core/{Runtime,Approvals,Sessions}), WB-013 fakes (tests/Workbench.Tests/Fakes), decisions.md. M0 is signed off (inbox). Planning only: no code, spec or issue edits.

**Scribe note:** S1 to S4 were ruled on by the PO the same day (next entry). S3 adopts Ripley's G3 ruling; S1 splits WB-024 into #24 and #132 (WB-024b); S4 becomes #133 (WB-012b).

#### 1. Issues against the spec
The 16 issues match their spec blocks (2.8, 2.9, 2.11, 2.12, 2.14, FR/NFR/SEC refs). Gaps and conflicts:
G1 (WB-024). The tasks do not list three things that ADR-0004 and SEC-01 already require. WB-024 does them:
- (a) The adapter installs its own permission handler through ConfigureSession on every session. Without it, Squad's default is ApproveAll. The handler is the minimal fail-closed handler that calls the broker, following the "only path to allow" rule in IApprovalBroker.cs.
- (b) It translates SDK events into RuntimeEvent. Without that, "receives output" cannot be met.
- (c) It makes the contract additions listed in section 2.
G2 (WB-025 against ADR-0004). WB-025 says "unknown runtime events -> system entry". ADR-0004 EventStream and the WB-012 contract say unknown SDK events are "logged, not shown". Ruling, which satisfies both texts: SDK-level unknown or unmapped events are logged by the adapter and never yielded (ADR). A RuntimeEvent subtype with no RuntimeEventMap entry makes a System entry "unrecognised event" in TranscriptMapper and never throws. If the PO meant SDK unknowns to be shown, that needs a spec-change.
G3 (WB-026 against 2.9). 2.9 has no Starting->Stopping edge. Ruling within the spec: stopping during Starting cancels StartAsync.
- If StartAsync is cancelled or throws, the session goes Starting->Failed with ExitReason.StoppedBeforeStart.
- If StartAsync returns anyway, the session goes Running->Stopping->Stopped at once.
- Question for the PO: should 2.9 gain Starting->Stopping (spec-change)?
G4 (WB-021 "a way to open the log folder"). M1 has no settings screen. Core exposes ILogLocation. Lambert adds an "Open log folder" command to the WB-029 shell using Avalonia's TopLevel.Launcher.LaunchDirectoryInfoAsync, with no Process.Start. The WB-021 PR cross-references WB-029.
G5 (WB-032 fallback notice). Core writes it: WB-027 appends a System transcript entry and sets SessionSnapshot.AgentFellBack. This way WB-032 does not need to edit WB-033's view.
G6 (no user event in the RuntimeEvent hierarchy). The prompt's User transcript entry is written by Sessions when the prompt is sent (WB-027 via TranscriptMapper.AppendUser), not by the adapter.
G7 (M1 has no broker). WB-035 (the real broker) is M2, but SessionStartRequest requires a broker. WB-027 adds the internal sealed class DenyAllApprovalBroker in Core/Approvals. It denies every request, records nothing pending and never returns AllowOnce, with a SEC-01 unit test. WB-035 replaces it.

#### 2. Contracts, namespaces and file ownership
General rules:
- Everything is internal by default.
- Core uses only M.E.{DependencyInjection,Logging,Options}.Abstractions.
- Each module registers its services in its own *ServiceCollectionExtensions.cs. WB-027 adds the aggregator src/Workbench.Core/WorkbenchCoreServices.cs (AddWorkbenchCore), which also binds WorkbenchSettings.LogLevel to the logging level switch.

WB-019, Workbench.Core.Sessions (src/Workbench.Core/Sessions/):
- Files: Session.cs, SessionId.cs (readonly record struct over Guid; distinct from the runtime's string id, which is kept as Session.RuntimeSessionId), SessionStateMachine.cs (the exact 2.9 edge set; CanMove; Move throws InvalidSessionTransitionException), SessionStatusChanged.cs (domain event: Id, From, To, At, Reason), TranscriptEntry.cs (Sequence, Time, Kind, Text, MemberName?, ToolCallId?), ProjectKind.cs (Squad|Plain; WB-023 uses it), WaitingReason.cs, ExitReason.cs.
- Session fields are those in 2.9, plus Prompt (needed for the 2.11 prompt summary) and PendingApprovalCount.
- Session is not thread-safe. Its owner (SessionHost) serializes access to it.
- Reuse SessionStatus and TranscriptEntryKind.
- Tests: tests/Workbench.Tests/Sessions/SessionStateMachineTests.cs and SessionTests.cs, including one that asserts the edge set equals Fakes/SessionStateTracker's.
- Advisory carried in: "needs you" is derived as Status in {AwaitingApproval, AwaitingInput} OR PendingApprovalCount > 0. A request that arrives while AwaitingInput stays visible. AwaitingApproval with nothing pending is left at once, through RuntimeEventMap.EffectOf.

WB-020, Workbench.Core.Settings:
- Files: WorkbenchSettings.cs (SchemaVersion, SessionLimit, StartAtLogin=false, Notifications=true, FollowExternalSquadState=false, DenyAfterTimeout=null meaning off, LogLevel=Information), UserDirectories.cs + IUserDirectories, SettingsStore.cs + ISettingsStore, SettingsJsonContext.cs (System.Text.Json source generation), SettingsChangeTokenSource.cs, SettingsServiceCollectionExtensions.cs.
- The SessionLimit default is stated in the PR; 4 is suggested.
- Saves are atomic (temp file plus rename). A corrupt file is renamed to settings.json.corrupt-<utc>, and the defaults are used.
- Exposed through IOptionsMonitor<WorkbenchSettings>.
- IUserDirectories (Settings, Logs, Journal, Data) has a root override that is injected for tests. There is no environment-variable override.
- Directory names live as constants in one place:
  - macOS: ~/Library/Application Support/dev.squadworkbench.app, ~/Library/Logs/dev.squadworkbench.app
  - Windows: %APPDATA%\SquadWorkbench (settings), %LOCALAPPDATA%\SquadWorkbench (logs, journal)
  - Linux: ${XDG_CONFIG_HOME:-~/.config}/squad-workbench, ${XDG_STATE_HOME:-~/.local/state}/squad-workbench (logs, journal)
  - Journal: <Data>/journal.
- No API takes a project path (SEC-08, SEC-14).
- DenyAfterTimeout has no effect until WB-045.

WB-021, Workbench.Core.Diagnostics:
- Files: RollingFileLoggerProvider.cs, RollingFileLogger.cs, FileLoggerOptions.cs (Directory, MaxFileBytes, MaxFiles), LogLevelSwitch.cs (an instance, not static), SecretNames.cs (the name matcher, reused later by SEC-12), SecretRedactor.cs, ILogLocation.cs, LoggingServiceCollectionExtensions.cs.
- It takes the log directory from options, so it does not depend on WB-020 and runs in parallel with it.
- Transcript text and prompts are logged only at Trace, and even then through the redactor.

WB-022, Workbench.Core.Journal:
- Files: IJournal.cs, ISessionJournalWriter.cs, JsonlSessionJournal.cs, JournalRecord.cs (Header, Entry, State and End records with a "type" discriminator), JournalFormat.cs (name and Version=1, checked on read), JournalReader.cs (tolerates a truncated last line), ProcessRecord.cs (Pid, StartTimeUtc, ExecutablePath), IProcessRecordStore.cs, ProcessRecordStore.cs, JournalServiceCollectionExtensions.cs.
- Layout: <Journal>/<sessionId>.jsonl, and <Journal>/<sessionId>.processes.json written atomically and deleted on clean exit.
- Flush after every line.
- Streaming AssistantText partials are not journaled. Only the final text is written.

WB-023, Workbench.Core.SquadContext:
- Files: IProjectDetector.cs, ProjectDetector.cs, ProjectInfo.cs (WorkingDirectory as a realpath, RepositoryRoot?, ProjectKind), ProjectFile.cs (.squad-workbench.json), AgentSelection.cs (Agent?, Model?, Source = Explicit|ProjectFile|SquadDetected|Default, Warnings), and src/Workbench.Core/Runtime/RuntimeNames.cs (the SEC-11 validator, shared with the adapter).
- Rulings on the walk:
  - The repository root is the nearest ancestor that contains a .git directory or a .git file (worktrees count).
  - With no repository, only the chosen folder itself is checked.
  - The home directory is never matched as an ancestor.
- Rulings on the project file:
  - It is read from the repository root, or from the chosen folder when there is no repository.
  - It is size-capped and parsed strictly.
  - Extra keys are reported as warnings and never read. A valid agent and model still apply. Bishop reviews this ruling.

WB-024, Workbench.Core.Runtime.Copilot. All SDK code lives in src/Workbench.Core/Runtime/Copilot/ only (NFR-08 guard).
- Files: CopilotSessionRuntime.cs, CopilotRuntimeSession.cs, CopilotClientGuard.cs (Connection, flags, CliPath), CopilotEnvironmentGuard.cs (names only, case-insensitive), CopilotPermissionHandler.cs (an ApprovalId minted per invocation; a per-request linked CTS that is cancelled on any failure, which carries the WB-036/WB-044 advisory early), CopilotEventTranslator.cs (the minimal set: AssistantText, SessionNotice.Started, AwaitingInput, SessionCompleted, SessionFailed), CopilotCapabilities.cs (the ADR-0004 values), CopilotServiceCollectionExtensions.cs (AddCopilotRuntime, with no SDK types in its signature).
- Move PermissionKinds.FromWireName into the adapter (WB-012 advisory).
- Suppress GHCP001 for the adapter folder only, using a scoped .editorconfig section or pragmas, never NoWarn on Core.
- Contract additions, reviewed by Kane (fakes) and Bishop:
  - SessionStartRequest.Prompt (required string).
  - IRuntimeSession.Agent of type AgentResolution(Requested?, Effective?, FellBack), in Runtime/AgentResolution.cs. If the effective agent is only known after StartAsync returns, WB-024 comments under WA8 rather than inventing a value.
  - WB-024 updates FakeSessionRuntime and FakeRuntimeSession to match.
- Extend the architecture guard to the Microsoft.Agents.* and Microsoft.Extensions.AI* namespaces, which Squad.Agents.AI brings in transitively.
- Test assembly rule: Workbench.Tests never names SDK types. Adapter tests drive internal entry points that take strings or primitives, for example TranslateJson(string), which deserializes through the SDK's own contract.
- The ACs that must construct SDK types (CliPath recorder, Connection flags, Options.Environment, DisabledMcpServers) go in a new test project, tests/Workbench.Copilot.Tests. It is the only test assembly allowed SDK references, the guard gets an explicit allow-list entry plus a positive control, and Kane and Bishop review it. The precedent is WB-013's FakeAgent project.
- The recorder is a test-only executable with no references (tests/Workbench.Recorder), mirroring Spike A.
- Empty-environment-value cases run in a child process: re-launch the test executable, or use a test host that references Core only. Kane rules on which.

WB-025, Workbench.Core.Sessions:
- Files: TranscriptMapper.cs (RuntimeEvent to TranscriptEntry using RuntimeEventMap; AppendUser for the prompt), TranscriptBuffer.cs, TranscriptBufferOptions.cs (MaxEntries and MaxTextChars; these are options, not user settings), SessionEventPump.cs (Events to mapper to Session to journal to notifications).
- Completes the Spike B mapping in Runtime/Copilot/CopilotEventTranslator.cs (tool calls, member dispatch, notices), after WB-024 merges.
- Rule: each MessageId has one live entry. Its sequence number is assigned at the first partial, partials raise a TranscriptEntryUpdated notification, and the final text replaces it. Coordinator and member streams interleave.
- Tests: TranscriptMapperTests.cs, TranscriptBufferTests.cs, SessionEventPumpTests.cs.

WB-026:
- Files: src/Workbench.Core/Sessions/SessionStopper.cs (StopAsync on the runtime, a grace period, then a tree kill; it verifies every recorded process is gone, then Stopped; idempotent; safe during Starting per G3), and src/Workbench.Core/Diagnostics/ProcessTreeTerminator.cs + IProcessTreeTerminator (Process.Kill(entireProcessTree:true), acting only when the PID and StartTimeUtc both match, so a reused PID is never killed).
- The fake already kills its own tree on StopAsync. WB-026 tests also need a case where the runtime leaves processes behind (FakeAgentProcess.KillAgentOnly or an extended scenario) to prove the product kill. A fake extension is allowed, with Kane reviewing.

WB-027, Workbench.Core.Sessions:
- Files: ISessionManager.cs, SessionManager.cs, SessionHost.cs (composes the pump and the stopper), NewSessionRequest.cs (WorkingDirectory, Prompt, Agent?, Model?), SessionStartResult.cs (Started(SessionId) | Refused(reason)), SessionSnapshot.cs, SessionNotification.cs, SessionsServiceCollectionExtensions.cs, src/Workbench.Core/Approvals/DenyAllApprovalBroker.cs, src/Workbench.Core/WorkbenchCoreServices.cs.
- SessionNotification is a closed hierarchy: SessionAdded, SessionChanged, SessionRemoved, TranscriptAppended, TranscriptEntryUpdated.
- Notifications go out through BCL IObservable<SessionNotification> (no Rx), in order per session, from background threads.
- The limit check and the registration are atomic.
- DisposeAsync calls StopAllAsync.

WB-028, Workbench.Cli:
- Files: Program.cs, Commands/RunCommand.cs (internal; ExecuteAsync(args, ISessionManager, TextWriter, CancellationToken)), ConsoleTranscriptPrinter.cs, ExitCodes.cs, CliServices.cs.
- Argument parsing is hand-rolled. System.CommandLine is not in 2.17.
- Exit codes: 0 completed, 1 failed, 2 stopped or Ctrl+C, 3 refused or start error, 64 usage.
- The printer escapes C0 and C1 control characters and ANSI sequences in agent text (terminal SEC-10).
- CI runs RunCommand in process with FakeSessionRuntime. The Ctrl+C test uses the agent-process scenario and cancels through the CancelKeyPress abstraction.
- "References Workbench.Core only" means project references. The M.E.Hosting and M.E.DependencyInjection packages are allowed.
- Adds the Cli ProjectReference to Workbench.Tests and the matching guard rule.

WB-029, Workbench.App:
- Files: Program.cs, App.axaml(.cs), Composition/AppHost.cs (HostApplicationBuilder), Views/MainWindow.axaml(.cs) (moved), ViewModels/MainWindowViewModel.cs, placeholder ViewModels and Views for the Sessions, NeedsYou, Settings and Doctor pages, Services/INavigator.cs (ShowSessionDetail(SessionId) and pages), Services/ErrorSurface.cs, Platform/PlatformServices.cs (a per-OS switch, empty in M1), and the "Open log folder" command (G4).
- Global handlers cover Dispatcher.UIThread.UnhandledException, AppDomain and TaskScheduler.UnobservedTaskException.
- Shutdown: set ShutdownRequested Cancel=true, await host.StopAsync and the provider's DisposeAsync (which stops every session), then shut down. No sync-over-async.
- View lookup uses compile-time DataTemplates. No reflection service locator.
- Tests: tests/Workbench.Tests/App/HeadlessSetup.cs (Avalonia.Headless only, with HeadlessUnitTestSession) and tests/Workbench.Tests/Architecture/NoListenerTests.cs.
- The no-listener test covers: lock files and FrameworkReference for Microsoft.AspNetCore.*, plus an IL scan of Core, App and Cli for HttpListener, TcpListener and Socket.Bind/Listen, reusing the WB-012 compiled-output helpers. It has a positive control.
- The SDK assemblies are outside the IL scan. Their transport is forced to the default stdio by refusing a non-null Connection (SEC-02).

WB-030, Workbench.App:
- Files: Services/IUiDispatcher.cs, AvaloniaUiDispatcher.cs, SessionFeed.cs (an IObserver that writes to a Channel, drained in batches about every 50 ms on the UI thread), UiBatchingOptions.cs, ViewModels/SessionItemViewModel.cs, ViewModels/TranscriptViewModel.cs.
- Wires AddWorkbenchCore and AddCopilotRuntime in AppHost.
- A DEBUG assertion calls Dispatcher.UIThread.VerifyAccess.

WB-031: Views/SessionsView.axaml, ViewModels/SessionsViewModel.cs, SessionRowViewModel.cs.
- Groups: needs you (rule in WB-019), running (Starting, Running, Stopping), finished.
- Elapsed time comes from TimeProvider.
- Selecting a row calls INavigator.ShowSessionDetail.

WB-032: Views/NewSessionView.axaml, ViewModels/NewSessionViewModel.cs, Services/IFolderPicker.cs + AvaloniaFolderPicker.cs (StorageProvider), Services/RecentFoldersStore.cs (a JSON file in IUserDirectories.Data).
- Detection runs off the UI thread.
- Names are validated with RuntimeNames.

WB-033: Views/SessionDetailView.axaml, ViewModels/SessionDetailViewModel.cs, Views/TranscriptView.axaml, Services/IConfirmationService.cs.
- The list is virtualized, and each entry is a TextBlock.Text binding only (no inlines or markup, SEC-10).
- Follows the tail while the view is at the bottom.
- When the buffer has evicted entries, it shows "N earlier entries are in the journal". Paging from the journal is out of M1.

Shared hot files (rebase, never rewrite another issue's lines): Directory.Packages.props (labelled ItemGroups), each project's packages.lock.json (regenerate on rebase), Workbench.Tests.csproj, the Rules in Architecture/ProjectDependencyTests.cs, and Composition/AppHost.cs (one line per screen).

#### 3. Risks and edge cases
R1 (WB-024, runtime binary, ADR-0004 requirements 1-6):
- A full per-RID manifest including .copilot-runtime-assets and .copilot-explicit-cli, for at least osx-arm64, win-x64 and linux-x64.
- A check that runs before the copy, and a separate check of the final output in Core, Cli, App and every test bin (PreserveNewest).
- Refuse any Copilot*/_Copilot* property, CopilotCliVersion other than 1.0.107, and IntermediateOutputPath or BaseIntermediateOutputPath taken from the environment.
- The release exception applies only when the property is not global.
- CI build tests for each case, for both binary sources.
- Bishop's advisories: environment-driven MSBuild imports can disable the check (the WB-090 publish check is the backstop); CI runners must not set COPILOT_*.
- Adding the PackageReference starts a runtime download in every build on all three OSes, so cache it.
- Squad.Agents.AI's transitive M.E.* versions may trigger NU1605 or NU1608 against the direct pins chosen in WB-020 and WB-021. Pick M.E.* 10.0.x versions that are at or above the nuspec's minimums.
R2 (WB-024, SEC-02 tests):
- Tests that change the environment go in a non-parallel collection.
- An empty value is deleted by Environment.SetEnvironmentVariable, so that case needs a child process.
- Windows environment names are case-insensitive.
- A sentinel value must never appear in logs, exceptions or diagnostics.
- The DisabledMcpServers check must also cover the resume-session config.
- Give the NODE_OPTIONS investigation a time box. Record its result in ADR-0004 and add a refusal test for each variable it finds.
R3 (ProcessIds is unverified). The SDK may not expose the copilot-runtime PID.
- WB-024 tries HostStartResult.Pid, then a time-boxed child-process discovery.
- If neither works, WB-024 reports ProcessIds=false, so the collection means "unknown", and comments under WA8.
- In that case WB-026's kill has nothing to act on for the real runtime. The M1 exit criterion "process tree ends on stop" then rests on the SDK's disposal plus the PO's OS check in WB-034, and crash orphans become WB-064's problem. This must be said, not assumed.
R4 (Expired vs Denied). IApprovalBroker.RequestAsync returns only AllowOnce or Deny. This does not block M1, because no timeout exists until WB-045 and M1 uses DenyAllApprovalBroker. In M1 the adapter maps AllowOnce to Allowed, a session-token cancel to Cancelled, and everything else to Denied.
- Proposal: a new contract issue (owner Ripley, PO go:yes needed) in which RequestAsync returns an ApprovalResolution(Decision, State), read atomically.
- It touches Core/Approvals/IApprovalBroker.cs, Fakes/FakeApprovalBroker.cs and the WB-024 handler.
- It should land before WB-035. Ideally it lands before WB-024 merges, to avoid rework.
R5 (advisories). WB-019 and WB-036: see the "needs you" rule above. WB-036 and WB-044: a per-request CTS is cancelled on handler failure (WB-024 now); journal parity is verified later in WB-044.
R6 (WA9, dependencies):
- Allowed, because 2.17 names them: Microsoft.Extensions.{Hosting,DependencyInjection,Logging,Options} and their .Abstractions packages, CommunityToolkit.Mvvm, Avalonia.Headless, xunit.v3, Squad.Agents.AI and GitHub.Copilot.SDK.
- Not allowed without a spec-change: Serilog or any file sink (WB-021 hand-writes its provider), System.CommandLine, Microsoft.Extensions.Configuration.*, Logging.Console/Debug, Microsoft.Extensions.Diagnostics.Testing, TimeProvider.Testing, Avalonia.Headless.XUnit, Avalonia.Fonts.Inter, DataGrid or TreeDataGrid, Avalonia.Labs.*, and ReactiveUI. Transitive packages are accepted. Use in-box System.Text.Json and System.Reflection.Metadata.
R7 (WA6 and WA10, live Copilot):
- Live work needs the PO's explicit sign-off before each run set: WB-024's two Live tests (a session receives output; github-mcp-server not connected, with a positive-control local MCP server), the WB-034 demo, and any interactive run of the App or Cli against the real runtime.
- Live runs use disposable repositories from the WB-006 script, under the Spike A/B conditions: no flag, override variables unset, no secrets read, and any fixture redacted and reviewed before a push.
- CI uses only the fake runtime, tagged and excluded by LiveTestExclusionTests.
- UI development is limited to headless tests, because there is no product fake runtime.
R8 (local-only ACs):
- WB-033's "50,000 entries without stutter on macOS" and WB-029's "starts on macOS" are manual checks.
- WB-033 adds a local-only test (category Local, excluded from CI) that opens a real window fed by the fake. Lambert records the evidence on macOS.
R9 (M1 demo). Every permission request is denied in M1, and the read and write kinds are unverified (WB-036). The WB-034 task must be one that succeeds without approvals, or the PO accepts the denied lines.
R10. A crash mid-write in WB-022 needs a child writer process; Kane picks the mechanism. Other edge cases:
- Journal and process records store the PID with its start time.
- The SessionManager.StopAll timeout is bounded, and the stop still verifies that the processes are gone.

#### 4. Execution order and waves (from "Depends on"; M0 is closed)
- W1 (now): WB-019, WB-020 and WB-021 (Parker, three worktrees, separate folders) in parallel with WB-029 (Lambert).
- W2: WB-022 (needs 019 and 020) and WB-023 (needs 019), in parallel (Journal/ vs SquadContext/).
- W3: WB-024 (needs 023). If it is split, the build-guard part (Brett) runs in parallel with the adapter part.
- W4: WB-025 and WB-026 in parallel. They own separate files (pump and mapper vs stopper and terminator). Only WB-025 edits CopilotEventTranslator.cs.
- W5: WB-027.
- W6: WB-028 (Parker) and WB-030 (Lambert) in parallel. Both edit Workbench.Tests.csproj, so expect a trivial rebase.
- W7: WB-031 and WB-033 in parallel. They meet only through INavigator and one line each in AppHost.
- W8: WB-032.
- W9: WB-034 (PO plus Ripley).
- Critical path: 019 -> 023 -> 024 -> 025 -> 027 -> 030 -> 031 -> 032 -> 034.
- Lambert has no M1 work between WB-029 and WB-030. The PO may allow an interface-first ISessionManager step, or Lambert can review.

#### 5. WA8 items for the PO
- S1. WB-024 is too large. Recommend splitting it into (a) the adapter: start, prompt, agent resolution, SEC-02 refusals, the permission handler, MCP off, process ids and capabilities (Parker); and (b) a new issue for ADR-0004 requirements 1-6 and their CI build tests (Brett, Bishop reviewing). ADR-0004 calls (b) Platform and Security work. The PO also decides (b)'s milestone. Until (b) lands, only the SDK's own checksum runs, and live runs need a clean environment.
- S2. Acknowledge G1 (handler, translator, contract additions) and the new test project tests/Workbench.Copilot.Tests (plus Workbench.Recorder) as WB-024 scope that SEC-01 and ADR-0004 already require.
- S3. G3: keep "stop during Starting ends as Failed (StoppedBeforeStart)", or approve a spec-change adding Starting->Stopping.
- S4. Give go:yes to the Expired/Denied contract issue (R4).
- S5. If WB-024 cannot obtain process ids (R3), it stops and asks before WB-026 is closed.
- S6. Choose the WB-034 demo task in light of R9.
- No other issue is wrong. G2, G4, G5 and G6 are Lead rulings within the spec and are recorded here.

#### Action items
- Parker: W1 issues per section 2, then W2 to W5. Raise S1, S2 and S5 on #24 before coding the adapter.
- Lambert: WB-029 now.
- Kane: test mechanisms (R2, R10) and guard rule changes.
- Bishop: reviews of WB-021, WB-023 (project file), WB-024 and WB-026.
- Brett: (b) of S1 if the PO approves it.
- Ripley: draft the R4 issue; review the WB-029 and WB-024 PRs; fix ADR-0004's "WB-023 owns RuntimeCapabilities" line in the next docs PR.

### 2026-12-13: PO rulings on M1 design review S1–S4
**By:** Coordinator
**What:** PO rulings on M1 design review S1–S4
**References:** #24, #26, WB-024, WB-026, WB-034, Ripley, Brett, Parker, Bishop
**Why:** On 2026-12-13, Chris Woodruff (Product Owner) answered the four M1 design review items that needed his decision.

- **S1: split WB-024 (#24).** A new M1 issue with go:yes, owned by Brett and reviewed by Bishop, covers ADR-0004's runtime-binary requirements 1 to 6 and their CI build tests. Parker keeps the adapter in #24.
- **S2: wider #24 scope accepted.** #24 now also covers:
  - the session permission handler, installed on every session;
  - translation of SDK events into RuntimeEvent;
  - the contract additions SessionStartRequest.Prompt and IRuntimeSession.Agent;
  - the new test projects tests/Workbench.Copilot.Tests and tests/Workbench.Recorder.
  Ripley updates the #24 body to match. No spec change is needed, since SEC-01 and ADR-0004 already require these.
- **S3: Ripley's ruling adopted.** A stop while a session is Starting ends it as Failed, with exit reason StoppedBeforeStart. There is no spec change.
- **S4: the Expired-vs-Denied contract gap gets its own issue** in M1, with go:yes. RequestAsync returns ApprovalResolution(Decision, State). The change should land before #24 merges.

S5 (process ids) stands as a stop-and-ask rule inside WB-024. S6 (the demo task for WB-034) is left for the M1 exit.

### 2026-12-13: PO rulings S1-S5 on the M1 design review applied to issues: #132 (WB-024b) and #133 (WB-012b) created, #24 rescoped, S3 recorded on #26
**By:** Ripley
**What:** PO rulings S1-S5 on the M1 design review applied to issues: #132 (WB-024b) and #133 (WB-012b) created, #24 rescoped, S3 recorded on #26
**References:** #24, #26, #132, #133, #12, #90, WB-024, WB-024b, WB-012b, ADR-0004, Brett, Parker, Bishop, Kane
**Why:** The Product Owner (Chris Woodruff) made these rulings on 2026-12-13.

- S1: Created #132 "[WB-024b] Runtime binary integrity: per-RID manifest, refused build inputs and CI build tests". Milestone M1. Labels: squad, type:feature, priority:p0, release:v0.1.0, squad:brett, area:platform, area:security, go:yes. Brett owns it and Bishop reviews. It depends on #4, #11 and #12. It covers ADR-0004 requirements 1 to 6, including the binary-source decision. The SDK PackageReference is added by whichever of #24 and #132 merges first.
- S4: Created #133 "[WB-012b] Approval broker: RequestAsync returns ApprovalResolution(Decision, State)". Milestone M1. Labels: squad, type:feature, priority:p0, release:v0.1.0, squad:parker, area:core, area:security, go:yes. It depends on #12, and #24 must not merge before it. Fail-closed semantics are unchanged.
- #24: removed the five runtime-binary tasks and the CI build-test AC, which moved to #132. Added the S2 tasks and ACs: permission handler on every session, event translation, Prompt/Agent contract additions, Workbench.Copilot.Tests and Workbench.Recorder. Added the S1/S2/S4/S5 scope notes and the S5 stop-and-ask rule on process ids before #26 closes. Footer now reads Depends on: #133, Related: #132.
- #26: commented with the S3 ruling. Stop during Starting cancels StartAsync, which leads to Failed/StoppedBeforeStart. If StartAsync returns anyway, the stop goes through Stopping to Stopped. No spec change.
- Note: WB-N = #N no longer holds for the suffixed items. WB-024b is #132 and WB-012b is #133.

Follow-ups:
- (a) ADR-0004 line 88 wrongly says WB-023 owns RuntimeCapabilities. Its table rows that name WB-024 for runtime-binary work should name WB-024b (#132). Both fixes go in the next docs PR.
- (b) A spec-change PR is recommended to record the WB-024 split, so that the spec's WB-024 block, the backlog map and future issue regeneration from the spec don't restore the moved tasks.

### 2026-12-13: Spec-change PR #134 (PO M1 rulings S1-S5, WB-024 split): Kane REJECT at 2b421a9, APPROVE at ef7f26f; PO approved, merged as 11b3e06
**By:** Kane (reviews); Coordinator (PO decisions)
**What:** PR #134 review history and PO approval. Final verdict: APPROVE (Kane, head ef7f26f, Lambert's revision); PO approved under WA2; squash-merged as 11b3e06. The PO also kept WB-017 in M1 via spec-change and opened a source-generator allow-list issue in M1 with go:yes.
**References:** PR #134, #24, #132, #133, #26, #90, #35, #17, #119, Ripley, Lambert, Brett, Parker, Bishop, Kane
**Why:** Entries in order:

#### 1. Kane at 2b421a9: REJECT. Four changes required, revised by someone other than Ripley.
**By:** Kane
**References:** #134, #24, #132, #133, #26, #90, Ripley, Brett, Parker, Bishop

Verdict: REJECT, PR #134 at head 2b421a9 (author Ripley).

What passes:
- From the Context heading through the end of Acceptance criteria, the WB-024, WB-024b and WB-012b spec blocks match the current bodies of #24, #132 and #133 word for word (checked with diff).
- The five runtime-binary tasks and the CI build-test AC are gone from WB-024.
- The S2 tasks and ACs are present, and so is the S5 stop-and-ask rule.
- WB-024 Depends on now includes WB-012b, which matches the #24 footer. The WB-024b and WB-012b Depends lines match their footers.
- The backlog map rows (WB-012b #133 core/Parker, WB-024b #132 platform/Brett) are in spec order.
- ADR-0004 line 88 now says WB-012 owns RuntimeCapabilities and WB-024 reports it. The runtime-binary owner rows name WB-024b (#132).
- The S3 note in WB-026 is accurate against section 2.9 (Starting -> Failed and Running -> Stopping -> Stopped both exist) and against the PO comment on #26. Section 2.9 is unchanged.

Required changes (each is an inconsistency the PR itself creates):
1. WB-090 spec block. It still has `Depends on: WB-003, WB-024`, the task "(D4, WB-024)" for the manifest, and AC text saying the refused properties and environment are "inherited from WB-024's build targets" and come from a "forbidden property ... from WB-024". The ADR row this PR edits now says WB-090 inherits from WB-024b. Under S1, WB-024b owns the manifest. Required: add WB-024b to Depends on and name WB-024b wherever the manifest and build targets are attributed. #90's body needs the same edit to keep issue/spec parity; that edit is outside this PR, for the coordinator or PO. This is a known gap and it blocks.
2. ADR-0004 line 41 still says WB-024 (#24) adds the PackageReference. The WB-024 S1 note and the WB-024b Context in this same PR say whichever of #24 and #132 merges first adds it. Required: make line 41 match. This is a known gap and it blocks.
3. Section 3.3 Issue counts still says M1 = 16 and Total = 108. Part 4 now has 18 M1 blocks and 110 in total, and the backlog map has 110 rows. Step 1.9 verifies issue counts against this table. Required: update M1 to 18 and Total to 110, or add a note that 3.3 is the bootstrap snapshot and that suffixed items are counted separately.
4. Regeneration parity of the footers. The section 1.7 footer template emits only Specification / Spec references / Owner role / Depends on / Definition of done. Regenerating from the spec would therefore drop the Related line on #24, the Reviewer and Related lines on #132 and the Blocks line on #133. It would also replace the custom Specification lines on #132 and #133 with "issue WB-024b" and "issue WB-012b". Required: extend 1.7 so the optional block lines (Reviewer, Related, Blocks) go into the footer when present, with the issue-number form, and make the Specification line in the #132/#133 footers and the template agree.

New metadata lines: Issue:, Related:, Reviewer: and Blocks: fit as block metadata. They mirror lines the issue footers already carry, and Issue: is the only place a suffixed ID's number is stated next to the block. Keep them, but they need item 4 so they are not dead metadata.

Advisories (nothing asks for them):
- Section 2.10 still shows `Task<ApprovalDecision> RequestAsync` and an IRuntimeSession without Agent. This is allowed by the 2.10 rule that contracts are "normative in intent, not in exact signature", but a short note pointing to WB-012b and WB-024 would stop readers being misled.
- #133's Context says WB-012b must land before WB-035, but WB-035's Depends on (WB-019, WB-027) does not list it. The order is probably held through WB-027 and WB-024, but nothing states it.

Revision: per the reviewer protocol, someone other than Ripley revises.

#### 2. Kane re-review at ef7f26f: APPROVE (final). All four required changes are met; live issue bodies #24, #132, #133, #90, #35 match the spec under the 1.7/1.8 template.
**By:** Kane
**References:** PR #134, #24, #132, #133, #90, #35, #17, #119, Lambert, Ripley

Re-review of spec-change PR #134 (squad/24-spec-split) at head ef7f26f, revised by Lambert from the rejected head 2b421a9. Verdict: APPROVE.

Required changes:
1. WB-090 now depends on WB-003, WB-024 and WB-024b. Its task and its acceptance criterion attribute the manifest and the inherited build-target refusals to WB-024b. Live #90 matches.
2. ADR-0004 line 41 says whichever of WB-024 (#24) and WB-024b (#132) merges first adds the PackageReference and the lock-file change, and the other rebases (ruling S1). This matches the WB-024 S1 bullet and the WB-024b context.
3. In section 3.3, M1 is 18 and the total is 110. I counted the Part 4 blocks independently: M0 18, M1 18, M2 14, M3 14, M4 15, M5 12, M6 11, M7 8, total 110. The human-owned and conditional columns are unaffected.
4. The 1.7 template now has optional Reviewer, Related and Blocks lines, and section 1.8 maps WB ids to #n (WB-nnn) on those lines. Only WB-012b and WB-024b carry these lines, so no bootstrap issue body changes.

Regeneration check: I wrote a script that builds each body from the spec at ef7f26f (Context through the Acceptance criteria, then the 1.7 footer with the 1.8 mapping, using backlog-map.md). I diffed the output against the `gh issue view` bodies for #24, #132, #133, #90 and #35. The content is identical. The only differences are 1 or 2 trailing blank lines at the end of the live bodies, which are whitespace and not content.

Scope: the 2b421a9...ef7f26f delta touches only ADR-0004 line 41, the 1.7 and 1.8 template text, a 2.10 pointer (WB-012b RequestAsync -> ApprovalResolution; WB-024 Prompt/Agent, both accurate to their blocks), the 3.3 counts and note, WB-035 Depends on (+WB-012b) and WB-090 Depends on and attribution. Every change traces to a ruling or an advisory. There are no other content changes.

Section 1.9 milestone-count check: it still fails on GitHub, and this PR did not cause it, so it does not block. GitHub has M0 18 (bootstrap 18 minus #17, plus #119, which is not in the spec) and M1 19 (16 plus #132, #133 and #17). The spec now says M1 18, so the only remaining mismatch is #17, which the PO moved while its spec block still says M0. Before this PR, main said M1 16 against GitHub 19, so this PR reduces the drift. The M0 count matches only because #17 and #119 cancel out. Follow-up for the spec owner (not this PR): reconcile WB-017's milestone in the spec, and decide whether #119 gets a spec block or is excluded from the 1.9 check.

#### 3. PO: approved spec PR #134 (merged 11b3e06); WB-017 moves to M1 via spec-change; open source-generator allow-list issue in M1 with go:yes
**By:** Coordinator
**References:** PR #134, #17, #119, Kane, Ripley, Bishop

On 2026-12-13, Chris Woodruff (Product Owner) made three decisions.

1. He approved spec-change PR #134 under working agreement 2. Kane had approved it at head ef7f26f, and it was squash-merged as 11b3e06.

2. #17 (WB-017) stays in M1. A spec-change PR moves WB-017's spec block to M1. The same PR decides how #119 is counted: #119 is the M0 checklist-fix issue that has no spec block. Section 1.9's milestone count must then pass.

3. A test-only issue opens in M1 with go:yes:
- It is owned by Kane, who owns the guard. Ripley and Bishop review it.
- It allow-lists the Regex, System.Text.Json and Microsoft.Extensions.Logging source generators in Core's compile-set guard.
- Generated output still goes through the SDK-namespace scan and the checksum check.
- A positive control shows an unknown generator still fails.
- Until the issue lands, the workarounds already in use stay: runtime regexes in #135 and reflection JSON in #136.

### 2026-12-13: Spec-change PR #141 (WB-017 to M1, WB-012c and WB-015b blocks): Kane REJECT at 88dd781, APPROVE at f7edc6b; PO approved, merged as caec258; PO confirmed the #139 app window on macOS
**By:** Kane (reviews); Coordinator (PO decisions)
**What:** PR #141 review history and PO approval. Final verdict: APPROVE (Kane, head f7edc6b, Lambert's revision, option (a)); PO approved under WA2; squash-merged as caec258.
**References:** PR #141, #119, #140, #17, PR #139, PR #143, WB-015b, WB-012c, WB-017, WB-029, Ripley, Lambert
**Why:** Entries in order:

#### 1. Kane at 88dd781: REJECT. Building the WB-015b block with 1.7 does not reproduce #119's footer, and the block does not say so.
**By:** Kane
**References:** #141, #119, #140, #17, Ripley, WB-015b, WB-012c, WB-017

Verdict: REJECT, head 88dd781. Reviewer: Kane. Author: Ripley.

What passes:
- 1.9 count, rerun with `gh issue list --milestone "<title>" --state all` for each milestone: M0 18, M1 20, M2 14, M3 14, M4 15, M5 12, M6 11, M7 8, total 112. This matches the new 3.3 table and Ripley's figures. I also checked by issue number: all 112 Part 4 blocks map to GitHub issues (WB-N = #N, or the number on the block's Issue line). Every block's milestone matches its issue's GitHub milestone. No issue in a milestone is missing a block, and no issue number appears twice. The milestones API agrees (M0 0 open, 18 closed).
- Human-owned and conditional columns, recounted from Part 4 (human-owned = Owner role human): M0 2/2, M1 2/0, M2 1/1, M3 1/1, M4 2/1, M5 1/0, M6 1/2, M7 0/0, totals 10/7. All correct.
- backlog-map.md has 112 rows. Each row matches its block's ID, number, title, milestone and owner role, and there are no extra rows.
- The diff contains only the intended changes: the 3.3 table, the 3.3 note, the new WB-015b block, the WB-017 block moved (identical except for its Milestone line, placed before WB-034), the new WB-012c block after WB-012b, and the backlog-map rows and note. No other spec text changed.
- #140, rebuilt from WB-012c with the 1.7 template and the 1.8 mapping, is identical to the GitHub body apart from a trailing newline. Title, labels (plus squad, squad:kane, go:yes) and milestone match.
- #119's Context, Tasks and Acceptance criteria match the issue word for word, and so do its labels and milestone.

Why it fails:
- Rebuilding #119 from the WB-015b block with 1.7 gives the footer line `Specification: docs/spec/squad-workbench-spec.md, issue WB-015b`. The issue on GitHub has `Specification: docs/spec/squad-workbench-spec.md, follow-up to WB-015`. Its title also has no [WB-015b] prefix.
- The block's Issue line explains the missing title prefix but not the footer difference. The other post-bootstrap blocks, WB-012b (#133), WB-024b (#132) and WB-012c (#140), each rebuild to exactly what is on GitHub, so WB-015b is the only block that does not, and it does not say why.
- Nothing on GitHub traces #119 back to WB-015b: neither the title nor the footer names it.
- This is an inconsistency the PR creates, so the verdict is REJECT.

Change required (either one clears this):
(a) Retitle #119 to `[WB-015b] Fix SEC-05 and SEC-07 rows in the security checklist` and change its footer line to `issue WB-015b`. #119 is closed, and editing it changes no count. Then shorten the Issue line to the same form the other suffixed blocks use. I prefer (a): rebuilding the block then gives exactly #119, and the GitHub issue traces back to the spec.
(b) Keep #119 as it is, and extend the WB-015b Issue line to state both differences: the missing title prefix and the footer reading "follow-up to WB-015".

Question 5 (missing title prefix): it does not break 1.8 or 1.9. 1.8 builds the WB-to-issue table from the Issue line, and the backlog map has the row. 1.9 counts by milestone and checks labels, assignees and footer dependencies, none of which read the title. #119's footer dependency #15 exists. No script in the repository parses [WB- titles or footers. It does break the 1.7 title rule, which is why it must be disclosed, or fixed as in (a).

Pre-existing issues, not caused by this PR and not part of the verdict:
- #17 has the label squad:ripley, but 1.7 says a human-owned issue gets no squad:{member} label.
- WB-092 and WB-094 have the `human` label, but their owner role is platform.
- Every in-flight issue, #119 and #140 included, has go:yes, while 1.9's literal rule says no issue has a go: label. That rule is meant for bootstrap time.

#### 2. Kane re-review at f7edc6b: APPROVE (final)
**By:** Kane
**References:** PR #141, #119, #140, #17, Lambert, Ripley

Kane re-reviewed spec-change PR #141 at head f7edc6bae8342f8ab6d7aa309acb2e2673689fc4 (Lambert's revision, option (a)). Verdict: APPROVE.

Evidence:
- Change since 88dd781: git diff 88dd781 f7edc6b touches one line, spec line 1193. The WB-015b Issue line becomes "#119 (the suffixed ID does not follow WB-N = #N)", the same form as WB-012b, WB-012c and WB-024b. backlog-map.md is byte-identical to 88dd781. There are only two commits on the branch.
- #119 live: the title is "[WB-015b] Fix SEC-05 and SEC-07 rows in the security checklist" and the milestone is M0. Its labels include every label in the block. The footer reads "issue WB-015b". The body rebuilt from the block with regen.py is byte-identical to gh issue view.
- #140 live: the title is "[WB-012c] Allow named BCL source generators in Core's compile-set guard" and the milestone is M1. The rebuilt body is byte-identical.
- 1.9 count: Part 4 has 112 blocks. Per milestone: M0 18/2/2, M1 20/2/0, M2 14/1/1, M3 14/1/1, M4 15/2/1, M5 12/1/0, M6 11/1/2, M7 8/0/0. This equals the section 3.3 table, and the live GitHub milestone issue counts match it exactly. No issue is on GitHub without a block, there are no duplicate numbers, every title matches, and every milestone matches.
- backlog-map: 112 rows. Number, title, milestone and owner agree with every block, with no extra rows.

Non-blocking, pre-existing and outside this PR (identical on origin/main and at 88dd781): WB-092 and WB-094 have owner role platform but carry the `human` label in both the spec and GitHub, so the live M6 has 3 `human`-labelled issues while the 3.3 Human-owned column, which counts owner role, says 1. Worth a separate look.

#### 3. PO approved spec PR #141 (merged caec258); PO confirmed the #139 app window on macOS
**By:** Coordinator
**References:** PR #141, PR #139, PR #143, WB-029

On 2026-12-13, Chris Woodruff (Product Owner) made three statements.

**PR #141.** He wrote "approve PR #141". That is his working agreement 2 approval of the spec change:
- WB-017 moves to M1.
- Spec blocks are added for WB-012c and WB-015b.
- #119 is retitled.

PR #141 was squash-merged as caec258.

**PR #139 (WB-029).** He wrote "App window OK for #139". That confirms the acceptance criterion that the app starts on macOS and shows the empty navigation screens. #139 is approved by Kane, Bishop and Ripley, and Rai rated it green. It now conflicts with main, so Brett, its current reviser, merges main in. It merges once CI is green.

**"approve PR #124".** #124 is the already-merged Spike B PR, so this was likely meant as #143. It is NOT taken as approval of #143. The PO is asked to confirm.

### 2026-12-13: PO confirmed WB-017 (#17) done: squad-hub maintainer told, health bug reported; #17 closed
**By:** Coordinator
**What:** PO confirmed WB-017 (#17) done: squad-hub maintainer told, health bug reported; #17 closed
**References:** #17, WB-017, D12
**Why:** On 2026-12-13 the Product Owner, Chris Woodruff, confirmed that #17 (WB-017) is done. He told the squad-hub maintainer and reported the health bug.

#17 is closed as completed.

The upstream issue link for the D12 record has not been given yet. Add it when the PO supplies it.

### 2026-12-13: PR #131 (WB-019 session domain model): Ripley and Kane REJECT at 9efbbb7; both APPROVE at a65fc4f (Bishop's revision)
**By:** Ripley, Kane (reviews)
**What:** PR #131 review history. Final verdict: APPROVE by Ripley and Kane at head a65fc4f (Bishop revised; Parker locked out).
**References:** #19, PR #131, WB-019, WB-022, WB-025, WB-026, WB-027, WB-030, WB-031, S3, G3, Parker, Bishop, Kane, Ripley
**Why:** Entries in order:

#### 1. Ripley architecture review at 9efbbb7: REJECT. The only required change is removing text that still calls PO ruling S3 pending.
**By:** Ripley
**References:** #19, #131, WB-019, WB-022, WB-025, WB-026, WB-027, WB-030, WB-031, Parker, Kane, S3, G3

Scope: architecture and cross-component review of PR #131 (WB-019, session domain model and state machine, author Parker) at head 9efbbb78cb8d79cdd3cf281ee815e658f743e5e1. I checked it against the M1 design review (WB-019 section, G3, R5 and section 2), issue #19, spec WB-019 and 2.9, and PO ruling S3. Kane is reviewing correctness and tests separately.

VERDICT: REJECT. One change is required.

Required change: text that contradicts a decided PO ruling. S3 was decided on 2026-12-13 (coordinator-po-rulings-on-m1-design-review-s1-s4): a stop during Starting ends as Failed with StoppedBeforeStart, and there is no spec change. The PR still describes S3 as open in four places in the code and in the PR body:
- src/Workbench.Core/Sessions/ExitReason.cs:19 says "pending PO decision S3".
- src/Workbench.Core/Sessions/SessionStateMachine.cs:21 says "open with the PO (S3); if it does, the edge is added here". That public XML doc invites someone to add an edge the PO has ruled out.
- tests/Workbench.Tests/Sessions/SessionStateMachineTests.cs:168 says "PO decision S3 pending".
- tests/Workbench.Tests/Sessions/SessionTests.cs:138 says "PO decision S3 pending".
- The PR body's "Pending PO decision (S3, design review G3)" section needs the same fix, because it becomes the squash commit message.
Each of these should say that S3 is decided: Starting -> Failed with StoppedBeforeStart, no Starting -> Stopping edge, no spec change. The behavior and tests are already correct, so only the text changes.

Confirmed, with no change needed:
1. ExitReason {Completed, StoppedByUser, StoppedBeforeStart, StartFailed, RuntimeFailed}, with explicit values. Each reason pairs with exactly one terminal state, and the start-only rule holds.
   - WB-026: Stopping->Stopped uses StoppedByUser. Under G3/S3, a stop during Starting uses Starting->Failed with StoppedBeforeStart.
   - WB-027: StartAsync throwing gives StartFailed. SessionFailed after Running gives RuntimeFailed.
   - Explicit numbering keeps WB-022 journal records stable.
   - Crash or orphan reasons (WB-064) can be added in that later issue.
2. `event EventHandler<SessionStatusChanged>` plus the returned change fits WB-025 and WB-027. The host serializes calls, receives the event synchronously and forwards it as SessionNotification.SessionChanged on its IObservable. The record carries From, To, At and ExitReason, which is what the WB-022 State and End records need.
3. Session is internal and the vocabulary types are public. This is consistent with WB-012's public SessionStatus and TranscriptEntryKind, and the App needs these types: INavigator.ShowSessionDetail(SessionId), SessionSnapshot, and TranscriptEntry in WB-030 and WB-033. A public SessionStateMachine is acceptable because WB-031 can use IsTerminal for its "finished" group.
4. Moving to Stopping or to a terminal state zeroes PendingApprovalCount and refuses later Add and Resolve calls. This matches 2.9 ("stopping cancels pending approvals"; Pending->Cancelled on stop or fail) and RuntimeEventMap.EffectOf, which never changes state from Stopping or a terminal state.
5. NeedsYou = AwaitingApproval or AwaitingInput or PendingApprovalCount > 0. This is exactly the design review's WB-019 advisory and R5. WB-031 groups on it.
6. Resolving an approval never changes the state. This keeps Sessions free of Runtime types. It also composes correctly with EffectOf(evt, status, otherPendingApprovals): the pump calls Resolve first and then passes the new count. For a new request, the pump calls AddPendingApproval before TransitionTo(AwaitingApproval), which the session enforces.
7. InvalidSessionTransitionException in its own file is accepted as an addition to the design review's file list.

Contracts against downstream issues:
- Session fields cover 2.9 plus Prompt (for the 2.11 prompt summary), PendingApprovalCount and RuntimeSessionId, as the design review asked.
- TranscriptEntry, with Text replaceable through `with`, supports WB-025's rule of one live entry per MessageId.
- SessionId.ToString("D") gives the <sessionId>.jsonl file name for WB-022.
- ProjectKind lives in Sessions and is used by WB-023.
- Namespaces and files follow section 2: Workbench.Core.Sessions only, new files only, no shared hot files touched and no new packages.
- The required tests exist: EdgeSetEqualsTheFakeTrackersEdgeSet, and the reflection test SessionDomainTypesUseNoRuntimeOrUiTypes.

Advisories (none of these block):
- A1, for WB-025 and WB-027: StatusChanged fires after the state has changed. A handler that throws therefore escapes TransitionTo with the move already applied. Subscribers should not throw, and the host should not treat such an exception as a failed move.
- A2, for WB-025 and WB-027: SessionFailed can arrive while the session is still Starting. EffectOf allows that edge, but Move rejects RuntimeFailed from Starting, so the pump must choose the reason by state: StartFailed while Starting, RuntimeFailed otherwise.
- A3, for WB-027: document that StopAllAsync at shutdown uses StoppedByUser (quitting the app counts as a user stop), or raise a new reason in that PR.
- A4, for WB-022: SessionId serializes as {"Value": ...} by default. Use a converter or store the Guid string, and parse file names with Guid.TryParse.
- A5, for WB-027: Session holds no AgentFellBack flag, so per G5 SessionSnapshot must carry it from the WB-024 AgentResolution.

Re-review needs only the text fix. Parker can make it under normal review rules.

#### 2. Kane review at 9efbbb7: REJECT
**By:** Kane
**References:** #19, PR #131, WB-019, Parker, Ripley, S3

Verdict: REJECT. Head 9efbbb78cb8d79cdd3cf281ee815e658f743e5e1.

Verified (passes):
- Restore (locked), format --verify-no-changes, Release build with 0 warnings, and tests: 392/392 passed in a scratch worktree.
- The edge set is exactly 2.9 (14 edges). The other 50 pairs are rejected, terminal states are guarded, and each exit reason fits its move. S3 behavior (Starting -> Failed with StoppedBeforeStart, no Starting -> Stopping edge) matches the PO ruling.
- The pending-approval count cannot go negative: Resolve throws at 0 on an open session and returns false once the session is closed. The count cannot leak: Stopping and every terminal state reset it to 0, and Add is refused after that. "Needs you" follows the WB-012 advisory: AwaitingApproval or AwaitingInput, or a pending count above 0.
- The PR adds only 12 new files under src/Workbench.Core/Sessions and tests/Workbench.Tests/Sessions. It changes no csproj or lock file and adds no new dependency.
- Mutation check: 6 of 7 mutants were killed. Each one below changed one thing:
  - Stopping keeps pending approvals.
  - An extra Stopping -> Failed edge.
  - The start-only exit reason rule is dropped.
  - Add is accepted after close.
  - The terminal guard is removed.
  - The AwaitingApproval pending check is removed.

Required changes:
1. A test gap: EndedAt is not pinned. A mutant that sets EndedAt = at on every transition passes the whole suite. No test asserts that EndedAt stays null after a non-terminal move, for example Running or Stopping. Also, TerminalStateRecordsEndAndExitReason only checks NotNull, not that EndedAt equals the time of the transition. The PR claims "Terminal states record EndedAt", and spec 2.9 lists the ended time as a field. Add both assertions, for example in LegalTransitionMovesTheSessionAndRaisesOneEvent: EndedAt == at when the target is terminal, otherwise null, and ExitReason likewise.
2. The code still describes the decided S3 ruling as open. The PO decided S3 on 2026-12-13: Failed/StoppedBeforeStart, with no spec change. Four places still call it pending:
   - ExitReason.cs:19 ("pending PO decision S3").
   - SessionStateMachine.cs:21-22 says it is open with the PO, and "if it does, the edge is added here and nowhere else". That sentence also contradicts the PR body, which says the SessionStateTracker copy changes too.
   - SessionStateMachineTests.cs:168.
   - SessionTests.cs:138.
   Update these to say that the PO decided S3, and drop the instructions for adding the edge. Update the "Pending PO decision" section of the PR body too.

Advisories (no source asks for these):
- IllegalTransitionsFromReachableStates in SessionTests is built from SessionStateMachine.CanMove, which is the code under test, so a new edge silently removes a case (the run had 198 cases instead of 199). The SessionStateMachineTests hand-written matrix still catches it. Consider using SessionStateMachineTests.IllegalTransitions instead.
- SessionStateMachine and InvalidSessionTransitionException are public, while the design review says "internal by default" and the analogous RuntimeEventMap is internal. The PR explains why, and the WB-012 contract types are public. Revisit this when SessionSnapshot (WB-027) lands.

Per the reviewer protocol, the revision goes to an agent other than Parker.

#### 3. Ripley re-review at a65fc4f: APPROVE. The S3 text now says decided everywhere, and Kane's EndedAt assertions are test-only with no architectural impact.
**By:** Ripley
**References:** #131, #19, WB-019, WB-022, WB-025, WB-027, WB-031, S3, G3, Bishop, Kane, Parker

Scope: architecture re-review of PR #131 (WB-019) at head a65fc4fc21809903b8ae39c3046a2413a496ac74. Bishop revised it from 9efbbb7 because Parker is locked out. Commit a65fc4f changes 4 files, all test or doc text. CI passed: build-test on macOS, Windows and Ubuntu, plus SonarCloud.

VERDICT: APPROVE.

My one required change from 9efbbb7 is met. No text calls S3 pending or open any more. I grepped the PR's Sessions source and tests for "pending" and "S3", and the only hits for "pending" are about approvals.
- src/Workbench.Core/Sessions/ExitReason.cs:19 now reads "M1 design review G3; PO decision S3, 2026-12-13". Next to it, the doc says that 2.9 has no Starting -> Stopping edge and that the session fails.
- src/Workbench.Core/Sessions/SessionStateMachine.cs:20-22 says "This is decided: M1 design review G3, confirmed by the PO as decision S3 on 2026-12-13, with no change to spec 2.9". The sentence inviting someone to add the edge is gone.
- tests/Workbench.Tests/Sessions/SessionStateMachineTests.cs:168 and SessionTests.cs:140 both read "PO decision S3 (2026-12-13), M1 design review G3". SessionTests also states the Failed/StoppedBeforeStart outcome.
- The PR body section is now headed "Decided: stop during Starting (PO decision S3, 2026-12-13; design review G3)". It says Starting -> Failed with StoppedBeforeStart, that there is no Starting -> Stopping edge, and that spec 2.9 does not change. The commit headline says "record S3 as decided".
- Only SessionStateMachine.cs and the PR body use the literal word "decided". The other three cite a dated "PO decision S3", which states a decision that has been made. That was the point of the requirement, so I accept the wording.

Kane's EndedAt assertions have no architectural impact:
- They are test-only. No production code changed between 9efbbb7 and a65fc4f, so Session's public surface and behaviour are exactly what I approved in substance at 9efbbb7.
- LegalTransitionMovesTheSessionAndRaisesOneEvent now pins EndedAt == at and ExitReason == the given reason on terminal targets, and both null otherwise. The terminal set is written out by hand. This pins the 2.9 "ended time" field, and the WB-022 End record and WB-031 "finished" group depend on it.
- TerminalStateRecordsEndAndExitReason pins EndedAt to the last move's time. The SessionIn helper now advances the fake clock one second before each move.
- IllegalTransitionsFromReachableStates now comes from the hand-written SessionStateMachineTests.IllegalTransitions instead of CanMove. This settles Kane's advisory, so a new edge can no longer silently drop a case.

My advisories A1 to A5 from the 9efbbb7 review still stand for WB-022, WB-025 and WB-027. Kane's re-review is separate. PR #131 can merge first in the M1 order; nothing else in flight touches its files.

#### 4. Kane re-review at a65fc4f: APPROVE (final)
**By:** Kane
**References:** #19, PR #131, WB-019, Bishop, Parker, S3

Verdict: APPROVE. Head a65fc4fc21809903b8ae39c3046a2413a496ac74 (Bishop's revision of 9efbbb7).

All three required changes are met:
1. EndedAt and ExitReason are asserted on every legal transition. LegalTransitionMovesTheSessionAndRaisesOneEvent checks EndedAt == now and ExitReason == the fitting reason for terminal targets, and null for both otherwise. Terminal targets are written out by hand, not read from the code under test.
2. EndedAt equals the transition time. The test advances the clock 5s before the move, and SessionIn advances 1s before each setup move. TerminalStateRecordsEndAndExitReason now asserts EndedAt == now and EndedAt != CreatedAt.
3. S3 is recorded as decided in ExitReason.cs, SessionStateMachine.cs (the "edge is added here" sentence is gone), SessionStateMachineTests.cs and SessionTests.cs, and in the PR body ("Decided: stop during Starting (PO decision S3, 2026-12-13)"). No "pending" S3 text remains under Sessions/.
The advisory was also taken: IllegalTransitionsFromReachableStates now reuses SessionStateMachineTests.IllegalTransitions (the hand-written matrix).

Evidence (scratch worktree, since removed):
- Release build, format --verify-no-changes clean, tests 392/392. CI is green on macOS, Ubuntu and Windows, and SonarCloud passes.
- Mutation results on Session.TransitionTo:
  - A1, my original mutant (EndedAt set on every transition): killed, failing exactly the 8 non-terminal edges. This matches Bishop's report.
  - A2, EndedAt = CreatedAt: killed (9 failures).
  - A3, EndedAt = the previous LastActivityAt: killed (9 failures).
  - A5, a wrong ExitReason recorded on a terminal move: killed (8 failures).
  - A6, ExitReason set on a non-terminal move: killed (8 failures).
  - A4 (ExitReason = exitReason ?? ExitReason) survived. It is equivalent: Move already rejects a non-null exit reason on a non-terminal edge, so its behavior cannot differ.

Advisory, carried from the first review: SessionStateMachine and InvalidSessionTransitionException are public, and the design review says internal by default. Revisit this when SessionSnapshot (WB-027) lands.

### 2026-12-13: PR #135 (WB-021 structured logging with redaction): four review rounds, PO ruling, final APPROVE at fe0643b (Ripley's revision)
**By:** Ripley, Kane, Bishop (reviews); Coordinator (PO ruling)
**What:** PR #135 review history. Round 1 at 1f6e322 (author Parker): Ripley, Kane and Bishop REJECT. Round 2 at 69bb2e6 (Brett): Ripley APPROVE, Kane and Bishop REJECT. Round 3 at 75d3f95 (Lambert): Ripley APPROVE, Bishop and Kane REJECT. PO ruling: adopt Bishop's template-only rule; Ripley revises; free-text limits documented as accepted. Final verdict at fe0643b (Ripley's revision): Bishop APPROVE and Kane APPROVE; Ripley's architecture APPROVE at 75d3f95 stands. Parker, Brett and Lambert are locked out of this PR.
**References:** PR #135, #21, #29, #136, #139, #144, WB-021, WB-020, WB-025, WB-027, WB-028, WB-029, WB-030, WB-049, WB-012, G4, WA9, NFR-10, SEC-13, T-L2, Parker, Brett, Lambert, Ripley, Kane, Bishop
**Why:** Standing rulings carried forward from this PR: Ripley's Q1-Q4 (Q4 amended at 75d3f95: correlation values are logged as scalars, e.g. sessionId.Value); the transcript/prompt naming convention binding on WB-025 and WB-027; merge order #136 first, then #135 merges main in (no force-push); and the PO's template-only rule with accepted free-text limits. Entries in order:

#### 1. Ripley architecture and dependency review at 1f6e322: REJECT. ILogLocation, the G4 boundary, is internal, so the App cannot reach it. Rulings on Q1-Q4 are recorded for WB-025, WB-027, WB-028, WB-029 and the guard.
**By:** Ripley
**References:** #135, #21, #29, #136, WB-021, WB-020, WB-025, WB-027, WB-028, WB-029, WB-030, WB-049, WB-012, G4, WA9, Parker, Kane, Bishop, Lambert

##### Verdict: REJECT (PR #135, WB-021, head 1f6e3224dff4be5ee539496fc1f698c675ca3bcb, author Parker)

###### Required change (the only one)
R1. Make `Workbench.Core.Diagnostics.ILogLocation` public. RollingFileLoggerProvider, FileLoggerOptions, LogLevelSwitch and AddWorkbenchFileLogging stay internal.
- Why: M1 design review ruling G4 says "Core exposes ILogLocation" so that Lambert's "Open log folder" command in the WB-029 App shell can use it.
- Core's only InternalsVisibleTo is Workbench.Tests. As written, Workbench.App cannot name the interface or resolve it from the container.
- The PR test RegistrationAddsOneProviderSharedWithTheLogLocation passes only through that InternalsVisibleTo, so it cannot catch the problem.
- The WB-012 precedent applies: the contracts a host consumes (IRuntimeSession and the others) are public. "Internal by default" does not cover a type the design names as a cross-assembly boundary.
- This is a known gap against a team decision (G4), so it is a REJECT. Do not add an InternalsVisibleTo for App instead.

###### Passed
- Namespaces and file ownership: all eight files match the design review's WB-021 list exactly. They are under src/Workbench.Core/Diagnostics, in namespace Workbench.Core.Diagnostics, with no stray files.
  - SecretNames is placed where SEC-12 (WB-049) can reuse it.
  - Everything other than ILogLocation is correctly internal.
  - There is no static mutable state; the switch is an instance.
  - Core starts no process (G4).
  - The directory comes from options, so there is no dependency on WB-020.
  - "Open log folder" is cross-referenced to WB-029 as G4 asks.
- Dependencies (WA9, spec 2.17): both packages are allowed.
  - Microsoft.Extensions.Logging.Abstractions and Microsoft.Extensions.DependencyInjection.Abstractions are covered by the 2.17 Hosting row, and R6 lists them explicitly.
  - They are exact [10.0.14] pins under CPM, with all lock files regenerated.
  - 10.0.14 equals the minimum in the Squad.Agents.AI 2.0.0 nuspec (checked in the local nuspec), so the R1 NU1605 risk is met.
  - The only transitive package is DI.Abstractions.
  - The sink is hand-written, with no Serilog or sink package.
  - Core keeps to the abstractions only.

###### Rulings on Parker's open questions
Q1, host filter: the hosts own it, not Core.
- Core cannot set it: LoggerFilterOptions and AddFilter live in Microsoft.Extensions.Logging, which Core must not reference.
- WB-029 (Composition/AppHost.cs) and WB-028 (CliServices.cs) each call ClearProviders and then SetMinimumLevel(LogLevel.Trace). The rolling file provider is then the only provider (Logging.Console and Logging.Debug are not allowed under WA9). They do not filter it above Trace.
- WB-027 still owns binding WorkbenchSettings.LogLevel to the LogLevelSwitch in AddWorkbenchCore.
- WB-030, where AddWorkbenchCore is wired into AppHost, and WB-028 each add one composition test: set the switch to Trace through the setting, log at Trace, and assert that the entry reaches the file.
- If a host forgets the filter, logging fails safe (less is logged, nothing leaks), but the log level setting would then be dead, so the test is required in those issues.

Q2, naming convention: adopted as a team convention, enforced at the producers.
- Any log call that carries transcript text or a prompt names the property with Transcript or Prompt in it, for example {TranscriptText} or {Prompt}.
- WB-025 (pump and mapper) and WB-027 (SessionManager, prompt send) must each add a sentinel test through the real RollingFileLoggerProvider. At the default level (Information) and at Debug, a transcript sentinel and a prompt sentinel must not appear anywhere in the log files.
- No type-based marker is needed in WB-021. Coupling Diagnostics to Sessions types is worse than a convention backed by these tests.
- Reviewers (Kane, Bishop) check the convention on every PR that logs session content.

Q3, source generators: yes, allow-list the first-party generators. Do it in a new test-only issue owned by Kane, as guard owner; it needs PO go:yes. Do not do it inside WB-020 or WB-021.
- Scope: in CompileSetViolations, admit generated documents from exactly System.Text.RegularExpressions.Generator, System.Text.Json.SourceGeneration and Microsoft.Extensions.Logging.Generators, identified by the generator's path or assembly.
- Those documents still go through the SDK-namespace scan and the checksum check.
- Add a positive control: an unknown generator still fails.
- Reviewers: Ripley and Bishop.
- Until it lands, run-time Regex (this PR) and the reflection-based System.Text.Json serializer (PR #136) are acceptable. Moving to [GeneratedRegex] and to a source-generated SettingsJsonContext afterwards is optional, not required.
- The design review's "SettingsJsonContext (System.Text.Json source generation)" in WB-020 is relaxed to "source generation once the guard allows it".

Q4, scopes: accepted. BeginScope returning null is allowed by the ILogger contract.
- It is also the safer choice, because scope state would be another path for unredacted values.
- Convention: correlation values such as SessionId go in message template properties, not scopes.
- Recording scopes later, with redaction, needs its own issue.

###### Advisories (not required by the issue, the spec or a team decision)
- A1. Merge coordination with PR #136 (WB-020). It adds the same PackageVersion entries for DI.Abstractions and Logging.Abstractions [10.0.14] in a "Hosting" ItemGroup, and the same PackageReference entries in Workbench.Core.csproj. Whichever PR merges second must rebase and drop its duplicates, or the build fails on NU1506 or a duplicate PackageReference. Suggested order: #135 first, then #136 keeps only DI and Options.
- A2. Issue #29's body does not list the G4 "Open log folder" task. The coordinator or Ripley should comment on #29 so that it is tracked when #21 closes.

#### 2. Kane at 1f6e322: REJECT. Text redaction leaks a secret-named value that follows another name: value pair, and the rendered message's literal text is never redacted
**By:** Kane
**References:** #21, #135, WB-021, NFR-10, SEC-13, WB-025, WB-027, WB-029, Parker, Bishop, Ripley

Verdict: REJECT, PR #135 at 1f6e3224dff4be5ee539496fc1f698c675ca3bcb. Kane did the review in a scratch worktree, which has since been removed. CI is green on all 3 OSes and the 310 local tests pass.

##### Required (gaps against NFR-10 "never contain secrets" and the issue task "a redactor that masks values of variables ... whose names look like tokens, secrets, passwords or keys")

R1. The NamedValue regex swallows a secret assignment that sits behind another name: value pair (SecretRedactor.cs, NamedValue). The unquoted value class `[^\s,;&"'}\]\)]+` allows `=` and `:`. A non-secret `name: value` match therefore consumes a following `secret=value`, gives it back unchanged, and the scan moves on past it. Probe results from SecretRedactor.RedactText:
- `failed: password=hunter2` comes back unchanged
- `Error: GITHUB_TOKEN=abc` comes back unchanged
- `env=GITHUB_TOKEN=abc` comes back unchanged
- `header: Authorization: Basic abc` comes back unchanged
- the controls `password=x`, `token: x` and `--token x` are masked

The same leak reaches the file through exceptions. `LogError(new AggregateException(new IOE("outer", new IOE("password=S"))), "x")` writes S, because ToString renders "System.InvalidOperationException: password=S", and "System.InvalidOperationException" matches as a name. Exception messages usually take exactly this `Type: name=value` shape. The PR's AC1 test only passes because its exception secret uses Bearer, which a separate pattern catches before NamedValue runs. Required: fix the swallowing. Add tests for the prefixed shapes above, at RedactText level and through an exception written by the logger.

R2. The message is not redacted on the template path (RollingFileLogger.Build/Render). Only hole values are redacted. The template's literal text is copied into "message" unchanged, while the "template" field is redacted. This contradicts the PR's own claim that "every value, message and exception passes through the redactor". Probe results: `LogInformation("token is ghp_...")`, `LogWarning("Authorization: Bearer S")` and `LogInformation($"... GITHUB_TOKEN={S}")` all write S into "message". CA2254 is an error in this repo, so first-party code cannot write these calls without a pragma. Third-party loggers can, though: the Squad.Agents.AI and Copilot SDK use the host's ILoggerFactory in WB-024/027. Required: pass the final rendered message through RedactText, with a test that logs a constant template holding a ghp_ token and a NAME=value literal.

##### Rulings
Q2 (transcript text excluded only when the property name contains Transcript or Prompt): this is acceptable for WB-021 and not a gap in this PR. The logger behaviour is testable, it is tested, and mutation-killed: showing content at Debug or always fails DefaultLoggingContainsNoTranscriptText. With CA2254 enforced, first-party code cannot slip transcript text into a constant template. The weak point is callers: `{Content}`, `{Text}` and `{Delta}` would leak at Information, as a probe confirmed. So the proof belongs to the issues that first log transcript or prompt text. WB-025 and WB-027 each need a test that drives their real logging path at Debug and asserts a transcript sentinel is absent. This decision makes the convention binding on them.

Q3 (compile-set guard): confirmed not weakened. The PR does not touch tests/Workbench.Tests/Architecture, and ProjectDependencyTests.CompiledOutput.cs is unchanged and passing. Core uses runtime Regex (Compiled, 1 s timeout) and no [GeneratedRegex] or [LoggerMessage]. Note for Ripley: Microsoft.Extensions.Logging.Abstractions ships the LoggerMessage source generator, and WB-020's SettingsJsonContext will hit the same guard. The guard needs a ruling before those land, not a silent change.

##### Evidence that holds
- Mutation testing against the PR's own tests: 16 of 18 mutants were killed. The killed set covers message holes, properties, RedactText as an identity, the ghp_ shape, NamedFlag, argument masking, env detection, exception redaction, the content level at Debug and always, rotate-after-overflow, never rotating, no shortening, the untemplated replace, stale archives and file mode.
- 2 mutants survived. Deleting ArchiveFile(MaxFiles) instead of MaxFiles-1 is an equivalent mutant, because Move overwrites. Making the timeout fail open is untested (advisory).
- The positive controls are real. Six entries are asserted, the non-secret value is present, masks sit at the exact positions, and a Trace test shows transcript text written through the redactor.
- Rotation holds at the boundary: a probe with 2,000 entries of varying size, a 4 KiB cap and 3 files keeps every file within the cap with exactly 3 files. Scopes are dropped, category and eventName are redacted, and an anonymous object's Token is masked.
- G4: "open the log folder" moves to WB-029 as the team ruled. ILogLocation is exposed. Level setting: LogLevelSwitch is the switch, and WB-020/027 bind it per the design review.

##### Advisories (not required)
- A1. An active file left oversized by an earlier run with a larger cap is rotated whole into .1. Probe: 20 KiB on disk against a 2x4 KiB cap. This contradicts the doc comment "never more than MaxFiles x MaxFileBytes" until the file ages out.
- A2. State that is itself a Dictionary<string,string> with a custom formatter and no template writes the env names and non-secret values. Secret-named values are still masked.
- A3. Transcript text inside an exception message is written at Information.
- A4. There is no shape rule for PEM private keys, and an unquoted secret containing a comma is masked only up to the comma.
- A5. A pre-existing log directory or file keeps its old mode. 0700/0600 apply only when the directory or file is created.
- A6. An entry still over the cap after shortening is dropped without being counted in DroppedEntries.
- A7. No test covers the fail-closed path on regex timeout.

Per reviewer protocol, someone other than Parker should make the revision.

#### 3. Bishop security review at 1f6e322: REJECT
**By:** Bishop
**References:** #135, #21, WB-021, NFR-10, SEC-13, T-L2, Parker, Ripley, WB-020, WB-024, WB-025

Verdict: REJECT at 1f6e3224dff4be5ee539496fc1f698c675ca3bcb. Parker is locked out of the revision under the reviewer protocol.

Required changes (each one is a reason for the REJECT):

R1. When state has no template, an environment block is written in full (NFR-10, issue task 3, and the PR's own claim). In the path with no {OriginalFormat}, RollingFileLogger.Build starts from the formatter's text and replaces only the verbatim ToText(value) of withheld properties. A dictionary is never rendered verbatim, so its entries pass through. I logged a custom state [("Environment", Dictionary{MY_PLAIN_VAR=v})] with a formatter that joins the entries as K=V. The property was written as "[1 entries omitted]", but message held "MY_PLAIN_VAR=v". A secret-named value that the formatter renders in any other form, such as a different case, culture or quoting, leaks the same way: "ApiKey" was masked in properties and shown in upper case in message. This path must fail closed. When there is no template and any property is withheld, do not write the formatter's text: render the message from the redacted properties or write a withheld marker. Add a test with an env dictionary and a formatter that renders the dictionary its own way.

R2. In Render, holes take their values by position, but the withholding decision uses the hole's name. A custom state whose properties are not in hole order, for example [Token=s, User=bob] with template "{User} {Token}", writes s in message while properties shows Token as "***". Look up each hole's value by its name, or withhold the message on a mismatch. Add a test.

R3. Checklist conformance. docs/security/checklist.md requires every security test to carry [Trait("Security", "SEC-nn")], so that grep -r 'SEC-13' tests/ finds it. The SEC-13 row names WB-021's token-masking test as "From AC". No test in this PR has a Security trait, and grep finds no SEC-13 under tests/. Add [Trait("Security","SEC-13")] to Nfr10TokenLikeValuePassedThroughTheLoggerIsMasked, or rename it to Sec13_TokenLikeValue_MaskedInLog.

What I checked and accept:
- Supply chain. M.E.Logging.Abstractions and M.E.DependencyInjection.Abstractions are both allowed by spec 2.17 (Hosting row) and the M1 design review R6/WA9. They are pinned exactly at [10.0.14], the minimum in Squad.Agents.AI 2.0.0's nuspec, so there is no NU1605. Lock files: Core lists them as Direct, and App, Cli and Tests list them as CentralTransitive. Every contentHash matches the local cache's .nupkg.metadata, which was restored from api.nuget.org. FakeAgent's lock file is correctly unchanged because it does not reference Core. Both packages are Microsoft-authored, MIT, with source commit dotnet/dotnet 0427b9a. On net10 the only transitive dependency is DI.Abstractions. The buildTransitive .targets only gather or remove analyzers and contain no Exec or UsingTask. CI is green with 4 checks.
- Regex safety. I ran 26 crafted inputs of 200k to 700k characters: URL colon runs, schemes, quote and backslash runs, flag and space runs, bearer, JWT, sk- and dotted names. All finished in 50 ms or less, and none reached the timeout. A RegexMatchTimeoutException makes RedactText return "[N chars withheld]", and any other exception drops the entry. Both fail closed.
- Scopes. BeginScope returns null and no external scope provider is used, so scope values never reach the file (probe confirmed).
- Exceptions. exception.ToString(), including inner exceptions and stack traces, is passed through RedactText. Bearer, name=value and token shapes are masked.
- Permissions. A new directory is created 0700 and a new file 0600 (confirmed on macOS: 700 and 600). Both are set atomically: mkdir with the mode, and open with O_CREAT and UnixCreateMode. Rotation uses rename, which keeps the mode, so there is no TOCTOU window at creation. The Windows early return is acceptable for M1: the spec does not require file modes, %LOCALAPPDATA% has a per-user ACL, and Windows verification is carried to M5.
- The transcript naming convention ({...Transcript...} or {...Prompt...}) is fail-open, but I accept it for M1. No SEC row covers transcripts in a local log: transcripts and logs are both asset A5 (local only, SEC-13), and transcript text still passes through the redactor. The issue's AC holds for code that follows the convention. The convention does not cover: transcript text as the message itself or an interpolated template, a string state, non-convention names such as {AssistantText}, {Text} or {Content}, and payload text inside exception messages. WB-024 (G2, "unknown SDK events are logged") and WB-025 must log the event type and length only, never the payload. I will hold those PRs to that.

Advisories (not required):
- The directory and file modes apply only when the logger creates them. An existing log directory, for example one WB-020's IUserDirectories creates with the default 0755, or an existing workbench.log, is never tightened. Either set the mode in WB-020 or have Open() chmod both. Open also follows a symlink planted at workbench.log, which only the same user can plant.
- Other forms that escape the redactor: env blocks as string[] "K=V" lines or as (name, value) tuples; "--token -value" (a value that starts with '-'); multi-word values after "password:"; PEM private key blocks; Azure SAS sig= query values.
- There is no test that the timeout fails closed. A test could inject a pattern or a very short timeout.
- Logging.Abstractions ships the LoggerMessage source generator as an analyzer in Core. Using [LoggerMessage], which CA1848 pushes toward, will trip the WB-012 compile-set guard.
- My locked restore of the test project did not finish inside the sandbox (it hung). The hashes were verified against the cache instead.

#### 4. Ripley architecture re-review at 69bb2e6 (Brett's revision of 1f6e322): APPROVE. R1 met; no other architectural change. Merge order: #136 merges first, #135 rebases and drops its duplicate package entries.
**By:** Ripley
**References:** #135, #136, #21, #29, WB-021, WB-020, WB-029, G4, Brett, Parker, Kane, Bishop

##### Verdict: APPROVE (PR #135, WB-021, head 69bb2e66b7967e6202753ce837a1c404df5d7dc9, revised by Brett from 1f6e322; Parker locked out)

###### R1 (the only required change): met
- `src/Workbench.Core/Diagnostics/ILogLocation.cs` is now `public interface ILogLocation`. Its doc comment says it is the one public diagnostics type.
- At the head, every other diagnostics type is still internal: RollingFileLoggerProvider, RollingFileLogger, FileLoggerOptions, LogLevelSwitch, LoggingServiceCollectionExtensions (AddWorkbenchFileLogging), SecretRedactor and SecretNames.
- Workbench.Core.csproj is unchanged in this revision. Its only InternalsVisibleTo is Workbench.Tests, and there is none for App.
- The test `DiagnosticsSurfaceTests.LogLocationIsTheOnlyPublicDiagnosticsTypeAndTheAppSeesNoInternals` checks three things:
  - ILogLocation.IsPublic.
  - The exported types in the Workbench.Core.Diagnostics namespace are exactly [ILogLocation]. No sub-namespaces exist, so the exact-namespace filter misses nothing.
  - Core's InternalsVisibleTo names are exactly ["Workbench.Tests"].
- The test fails on a realistic regression: an InternalsVisibleTo for App, or another type made public. CI is green at 69bb2e6 on ubuntu, macOS and Windows, plus SonarCloud.

###### No other architectural change (compare 1f6e322...69bb2e6, 1 commit, 8 files)
- The commit changes no csproj, no Directory.Packages.props and no lock file. It adds no package and no new production type.
- The production changes stay inside the existing Diagnostics files:
  - RollingFileLogger: the whole rendered message is redacted. With no template and a withheld value, it fails closed. Template holes get their values by name.
  - SecretRedactor: the name=value scan is split into NamedValuePrefix and NamedValueValue. A new `internal static FailClosed` is reachable by tests only through the existing InternalsVisibleTo.
- The log message format changes when the formatter's text is withheld: "[formatted message withheld] Name=value, ...". That is a behavior change for Kane and Bishop to judge, not an architectural one.
- The test changes are SEC-13 traits, new redaction tests, and a CA2254 suppression scoped to one test file.
- The Q1-Q4 rulings from my 1f6e322 review are untouched. AddWorkbenchFileLogging stays internal, to be called by AddWorkbenchCore in Core (WB-027). The App only resolves ILogLocation.

###### Merge order with #136 (WB-020, head 6cb4de7): #136 merges first, #135 rebases
- #136's "Hosting" ItemGroup is a superset of #135's "Logging" ItemGroup. It has DI, DI.Abstractions, Logging.Abstractions and Options, all [10.0.14], under the spec 2.17 label.
- #136's Core csproj ItemGroup is also a superset of #135's: the two Abstractions packages plus Options.
- #135's rebase is therefore a pure deletion:
  - Drop the "Logging" ItemGroup from Directory.Packages.props.
  - Take #136's PackageReference ItemGroup in Workbench.Core.csproj.
  - Regenerate the lock files.
  - Keep the "no Serilog or sink package (WA9)" note, either in the Hosting comment or in a csproj comment, if wanted (optional).
- This replaces advisory A1 from my 1f6e322 review, which suggested #135 first. #136 is now nearer approval, and #135 still waits on Kane's and Bishop's re-reviews of the redaction changes.
- If #135 is approved first anyway, it still waits for #136. Do not merge it first.
- This does not change the verdict: the rebase changes only the package plumbing, which I already approved, and adds no dependency. A rebased head needs green CI. It needs no new architecture review unless it touches more than those files.

###### Still open from before (not blocking)
- A2: issue #29 should track the G4 "Open log folder" task.

#### 5. Kane re-review at 69bb2e6: REJECT. R1 and R2 are fixed, but a secret in a template hole still reaches the properties object.
**By:** Kane
**References:** PR #135, WB-021, Brett, Parker, Bishop, NFR-10, SEC-13

Verdict: REJECT, PR #135 (WB-021) at 69bb2e66. Parker is locked out. Brett may revise again.

What I verified:
- The full suite passes: 330/330 after a full solution build (Brett reported 329).
- The linear-time claim holds. 24 adversarial shapes at 100k/200k/400k/800k chars all scale about 2x per doubling, the slowest is 288 ms at 800k, and none timed out.
- R1 and R2 are fixed. Through RedactText and the logger message, these are all masked: `failed: password=`, `Error: GITHUB_TOKEN=`, `env=GITHUB_TOKEN=`, `header: Authorization: Basic`, the AggregateException chain, the literal ghp_ and Bearer templates, and C#-interpolated GITHUB_TOKEN=.
- These are also masked: chains (a=b c=d password=, x=y=z=password=, a: b: c: token:), the ; & and URL query forms, quoted and escaped-quote values, := =: and : = mixes, a newline or tab around the separator, config.password, my-password, x-api-key, and connection strings.

Required changes:
- R3 (blocker; this was one of the required probes): with `logger.LogInformation("GITHUB_TOKEN={S}", secret)`, and likewise `password={P}` or `{Name}={Value}` with Name=password, the message is masked but `properties` writes `{"S":"<raw secret>"}`. Withheld() decides only from the hole's own name. When the rendered message masks a hole's value because of the text around it, that property must be withheld too. Alternatively, fail closed on the properties of any entry whose rendered message changed under RedactText. Add a test with a sentinel in a non-secret-named hole that comes after a secret name in the template.
- R4: escaped JSON `{\"password\":\"x\"}` and single-quoted keys `{'password': 'x'}` leak in full. NamedValuePrefix allows only an optional `"` before the separator. Escaped JSON is realistic for SDK tool-call arguments, which arrive as stringified JSON.
- R5: `Authorization: Negotiate abc` becomes `Authorization: *** abc`. A scheme outside bearer/basic/token/digest leaves the credential in place. After an authorization name, the credential should be masked whatever the scheme.

Judgments:
1. The changed assertion in Nfr10StateWithoutATemplateHasSecretValuesTakenOutOfTheFormattedText is legitimate. The required behaviour changed to fail closed (R1). DoesNotContain(secret) is unchanged, and the new assertions are stricter: they require the exact withheld form and that no formatter text appears.
2. The CA2254 suppression is file-wide. It was added to the existing `#pragma warning disable CA1848, CA1873` at the top of RollingFileLoggerRedactionTests.cs with no restore, but only one call (line 127) needs it. It affects only test code, so it is not blocking. It should be narrowed to a disable/restore pair around that call.
3. It is acceptable that the A7 test covers FailClosed but not a RedactText bypass. RedactText delegates in one line. No linear input trips the 1 s timeout, so an end-to-end test would need a timeout seam added only for testing. Even if RedactText were bypassed, the logger's catch-all would drop the entry rather than write it.

Not required (documented heuristic limits):
- An unquoted value ends at whitespace or at any of , ; & ) } ] ' ". For example, `password=hun;ter2` leaves `;ter2`.
- `/password value` (Windows-style) and `<password>x</password>` (XML) are not masked. The doc comment does not claim these forms.
- The template field garbles a hole after a secret name (`GITHUB_TOKEN=***}`). This is cosmetic.

#### 6. Bishop security re-review at 69bb2e6 (Brett's revision; Parker locked out): REJECT. A non-string {OriginalFormat} gets around the fail-closed path, a state that is itself an env dictionary is written, and property names are not redacted.
**By:** Bishop
**References:** #135, WB-021, NFR-10, SEC-13, T-L2, Brett, Parker

Verdict: REJECT at 69bb2e66b7967e6202753ce837a1c404df5d7dc9. Brett owns the next revision; Parker stays locked out.

Closed from my review of 1f6e322:
- R1: My repros now pass. (a) Environment dictionary with a K=V formatter: the message is "[formatted message withheld] Environment=[1 entries omitted]". (b) ApiKey in upper case: the message is "[formatted message withheld] ApiKey=***, Model=...", and the secret is absent with case ignored.
- R2: [Token=s, User=bob] with "{User} {Token}" gives "bob ***". ValueFor matches by name and uses position only when the names are equal.
- R3: Every Fact and Theory in SecretRedactorTests, SecretNamesTests and RollingFileLoggerRedactionTests has Trait Security=SEC-13. So do the named provider tests (Nfr10TokenLikeValue..., LogFilesAreOwnerOnly..., ALongFieldIsCut...). DiagnosticsSurfaceTests enforces this; TheoryAttribute derives from FactAttribute, so theories are covered.
- The changed assertion is stricter. Before: "key *** model gpt-5", which was formatter text with the value replaced. Now: "[formatted message withheld] ApiKey=***, Model=gpt-5", plus DoesNotContain("key "). The formatter's text is no longer written at all.
- CA2254: the disable is file-wide. It is a `#pragma warning disable CA1848, CA1873, CA2254` at the top of tests/Workbench.Tests/Diagnostics/RollingFileLoggerRedactionTests.cs with no restore. It is limited to that one test file, with none in src. Acceptable; narrowing it to the one test is optional.
- Probes that held (nothing leaked):
  - duplicate hole names: {Token} {Token}; {User} {User} {Token} over a mixed state; {User} {User} over two Token properties
  - unmatched holes: wrong case, more holes than arguments, @ and $ prefixes, padded names
  - alignment and format specifiers ({Token,-40}, {Token:X}, a custom IFormattable under {Pwd:G})
  - escaped and unclosed braces
  - {OriginalFormat} spoofs: set twice with the last one null; set to a safe string while the formatter prints the secret
  - a prompt in a state without a template
- ReDoS: 15 adversarial inputs of 0.5M to 1.05M characters took 0 to 151 ms. None reached the timeout. \G pins NamedValueValue to the start position. The quoted-value scans cannot overlap, because an unescaped quote that starts the next value closes the previous scan.
- Full suite: 327/330 locally. The 3 failures are ProjectDependencyTests that need the App and Cli built; I built only the test project. CI is green on all 3 OS jobs and Sonar.

Required changes:
B1. A non-string {OriginalFormat} gets around the fail-closed path. Build pulls out the {OriginalFormat} pair and sets template = pair.Value as string, so a non-string value never enters properties and Withheld never sees it. Repro: state [("{OriginalFormat}", Dictionary{MY_PLAIN_VAR=s})] with a K=V formatter writes message "MY_PLAIN_VAR=s". Fix: keep a non-string {OriginalFormat} value as a property that goes through Withheld, or fail closed when {OriginalFormat} is present and is not a string. Add a test.
B2. A state that is itself a name-value collection is written in full, against NFR-10 ("environment blocks never written"):
  - A Dictionary<string,string> state is not IEnumerable<KeyValuePair<string,object?>>, so properties stay empty and the formatter's text is written. Repro: message "MY_PLAIN_VAR=s".
  - A Dictionary<string,object?> state is enumerated as properties, so every variable name and plain value is written. Repro: properties {"MY_PLAIN_VAR":"s"}.
  Fix: when the state is an IDictionary, or any name-value collection other than the logger's own list of pairs, write only its entry count and withhold the formatter's text. Add a test for each shape.
B3. Property names are written without redaction. Serialize writes Cut(name) as the JSON key, while category, event name, template and message all go through RedactText. Repro: hole "{ghp_<36>}" gives template "x {***}" but properties {"ghp_<36>":"v"}. A custom state key that holds a token leaks the same way, with or without a template. Fix: pass property names through RedactText before Cut, and handle two keys that redact to the same name. Add a test.

Advisories (accepted earlier, still open, not counted toward this REJECT):
- a secret value that contains , ; & } ] or ) is masked only up to that character
- multi-word values after password:
- PEM blocks
- SAS sig=
- --token -value
- existing 0755/0644 log files and directories are not tightened. Copilot review comment 4904036070 says the same.

#### 7. Ripley architecture re-review at 75d3f95 (Lambert's third revision): APPROVE. The public surface is unchanged, and the fail-closed design stands. Q4 is amended: correlation values are logged as scalars (sessionId.Value), because a SessionId struct is now withheld. Conflict resolution: the current reviser merges main in, and nobody force-pushes.
**By:** Ripley
**References:** #135, #136, #139, WB-021, WB-025, WB-027, WB-028, WB-030, NFR-10, Lambert, Kane, Bishop, Parker, Brett

##### Verdict: APPROVE (PR #135, WB-021, head 75d3f951c020deaebf6164462c597580fdfa9055, revised by Lambert from 69bb2e6)

###### Public surface: unchanged
- 69bb2e6..75d3f95 changes only RollingFileLogger.cs and SecretRedactor.cs, plus tests. No csproj, Directory.Packages.props or lock file changes, no new type, and no `public` line added.
- ILogLocation (Directory, ActiveFile) is still the only public Diagnostics type. Everything else is still internal. The InternalsVisibleTo is still Workbench.Tests only, and DiagnosticsSurfaceTests still pins this.
- SecretRedactor now calls SecretNames.Segments, which was already internal. It does not couple Diagnostics to any other namespace.

###### Effect on my #135 rulings
- Q1, the host filter: unchanged.
- Q2, transcript and prompt naming: still works. IsContentName runs after the scalar check, and a string is a scalar, so {TranscriptText} and {Prompt} are still replaced with "[omitted: N chars]". A transcript passed as a collection is now "[N entries omitted]", which is stricter.
- Q3, generators: unchanged.
- Q4, correlation values: AMENDED, see below.

###### Downstream effect (WB-025, WB-027, WB-028, WB-030), and the Q4 amendment
- A value is now written only when it is a string, a number, a bool, an enum, a Guid, a DateTime, DateTimeOffset or TimeSpan. Anything else becomes "[value omitted]" or "[N entries omitted]", in both the message hole and properties.
- `Workbench.Core.Sessions.SessionId` is a `readonly record struct SessionId(Guid Value)`, so it is not a scalar. `LogX("... {SessionId}", session.Id)` would write "[value omitted]" and lose the correlation completely.
- Amended Q4 convention: correlation values still go in template properties, but always as scalars. Pass SessionId as `id.Value` (a Guid). The runtime session id is already a string. SessionStatus and other enums are fine as they are. Never pass a record, a domain object or a collection as a log argument.
- I am not adding a SessionId allow-list in Diagnostics. Coupling Diagnostics to Sessions types is what I rejected in Q2, and the type-based fail-closed rule is the security property Bishop asked for.
- WB-025 and WB-027 reviewers (Kane, Bishop, Ripley) check this convention on every PR that logs. Where a log line carries a SessionId, the producer's existing sentinel test through the real provider should also assert that the Guid appears in the file.
- When the redactor masks anything in an entry, every property value of that entry becomes `***`. Entries that carry a credential-shaped string lose their structured properties, but the message keeps the non-secret hole values. That is the intended trade-off, and no downstream code is allowed to rely on properties for control flow.
- WB-029 (#139) is not affected: GlobalExceptionHandler logs a string Source and an exception.

###### Conflict with main: the current reviser merges main in, and nobody force-pushes
The PR is CONFLICTING/DIRTY because #136 has landed. A trial `git merge-tree` of origin/main 3547d8c with 75d3f95 conflicts only in package plumbing:
- Directory.Packages.props: take main's "Hosting" ItemGroup and drop #135's "Logging" ItemGroup. Main's group is a superset at [10.0.14]. If wanted, move the "hand-written sink, no Serilog (WA9)" note into the Hosting comment.
- Workbench.Core.csproj: git auto-merges this file WITHOUT a conflict marker, and the result has duplicate PackageReference entries for DI.Abstractions and Logging.Abstractions (lines 10-11 and 15-16 in the trial merge). Delete #135's ItemGroup and keep main's three references. If you miss this, restore fails on a duplicate PackageReference.
- Lock files (App, Cli, Core, Tests): regenerate them with a restore. Do not hand-merge them.
- Use a merge commit (`git merge origin/main`) and a normal push. Do not rebase or force-push.
- Check after the merge: `git diff origin/main...HEAD` shows NO change to Directory.Packages.props, Workbench.Core.csproj or any packages.lock.json. #135's net diff is only the Diagnostics sources and tests.
- build-test never ran on 75d3f95 because of the conflict; only SonarCloud reported. The merged head needs green build-test on ubuntu, macOS and Windows before merging.
- The merge needs no new architecture review if it touches only those six files. Kane's and Bishop's verdicts on the redaction behaviour stand on their own reviews.
- Merge order with #139: either order works. If #139 lands first, the reviser merges main again in the same way.

#### 8. Bishop security re-review at 75d3f951: REJECT
**By:** Bishop
**References:** PR #135, WB-021, Lambert, Kane, NFR-10, SEC-13

Verdict: REJECT at 75d3f951c020deaebf6164462c597580fdfa9055 (Lambert, third revision).

My earlier findings are closed. I ran each one again as a probe:
- B1, non-string {OriginalFormat}: the message is withheld and the formatter's text is not written.
- B2, Dictionary state (string or object values): the message is withheld and no properties are written.
- B3, property names: a token-shaped name, password=x and "Authorization: Basic x" are all written as ***.

Required changes:
1. A JSON array or object value after a secret name or Authorization is not masked. Only the opening [ or { is replaced:
   - {"Authorization": ["Basic S"]} is written as {"Authorization": ***"Basic S"]}
   - {"password": ["S"]} leaks S
   - {"apiKey": {"value": "S"}} leaks S
   This is the usual way HTTP headers are serialized, and the PR claims Authorization is masked whatever the scheme. The property is written as ***, but the message still holds S.
2. An untemplated IReadOnlyList<KeyValuePair<string, object?>> state (a List or an array) is still a name-value collection that gets written. Every name and value goes into properties, and the formatter's text is written: "[MY_VAR, S],[HOME, /Users/x]". IsNameValueState skips this one shape. Only a state that carries a string {OriginalFormat} should have its values written. Any other state needs the withheld path: no message text and no properties. The existing test Nfr10StateWithoutATemplateHasSecretValuesTakenOutOfTheFormattedText asserts the opposite and has to change.
3. A state that is not a key-value list (a record, for example) has formatter(state) = state.ToString() written through the free-text redactor. A record with Password "correct horse battery" is written as "Password = *** horse battery". The PR says ToString is never called, but this path calls it. Never write the formatter's text when there is no template. Items 2 and 3 can be one rule.

Checked, no finding:
- Scalars: an enum is written as its compile-time name or its number; an undefined value is written as a number.
- DateTime, TimeSpan and numbers use the invariant culture. Under ar-SA the output was invariant.
- Non-scalar types (char, Int128, DateOnly and so on) fail closed.
- Collisions: names that are masked or duplicated get distinct #n keys. A literal name "***#2" can imitate a suffix, which is cosmetic only.
- The *** rule: when a value changes only in a property that is not in the template (B="password=hunter2"), every property is written as ***. The message keeps the plain holes, by design. A masked name does not trigger the rule, and its value is written. That is acceptable.
- ReDoS: 19 adversarial shapes of 200 to 750 KB each ran in 51 ms or less, with no timeouts, so the scan is linear.

Known limits of the free-text redactor, not required:
- "authorization Basic x" with no separator
- token%3Dx
- <password>x</password>
- JSON escaped twice
- password=a b, where everything after the first word leaks

Tests: 344 of 347 pass. The 3 failures happen only because I built the test project alone and not the whole solution.

#### 9. Kane re-review at 75d3f95: REJECT. R3, R4 and R5 are fixed, but a secret that the redactor finds in the exception, or in a property name, does not trigger the entry-wide fail-closed rule.
**By:** Kane
**References:** PR #135, WB-021, Lambert, Parker, Brett, Bishop, Ripley, NFR-10, SEC-13

Verdict: REJECT. PR #135 (WB-021) at 75d3f951c020deaebf6164462c597580fdfa9055 (Lambert's third revision). Parker and Brett are locked out. I worked read-only in a fresh scratch worktree with a full solution build. The props/lock conflict with main is not counted.

Local evidence (macOS arm64):
- restore OK
- format --verify-no-changes exit 0
- non-incremental Release build: 0 warnings
- `dotnet test --filter-not-trait Category=Live`: 346/346 passed, 0 skipped
- CI: SonarCloud passed

My earlier required changes are fixed. Every earlier probe was re-run through RedactText, through a property value, through an exception and through a literal template, and none leaked:
- R3: `GITHUB_TOKEN={S}`, `password={P}` and `{Name}={Value}` give `properties` = `***`. Also fixed: `--token {V}`, `Authorization: {V}`, and a hole inside quoted JSON.
- R4: escaped-JSON and single-quoted keys.
- R5: Negotiate, NTLM, Digest, `curl -H '...'`, the JSON form, and the newline case.
- R1 and R2 forms, plus chains, the URL query, connection strings, `--password=`, tab separators, Cookie, Set-Cookie and a URL password.
- Also correct: format specifiers, alignment, `@` and `$` holes, the event name, content names with and without a template, entry shortening, and the cut at 8 KB.

Required change (new leak, the same class as R3):
- R6: the fail-closed rule is driven only by changes to the message and the values. The code comment says "the redactor ... found a secret that the structural rules did not, and that secret may sit in any property". The exception text and the property names are redacted without setting `redacted`.
- Repros, each with a unique sentinel S:
  - (a) `LogError(new InvalidOperationException("password="+S), "Login failed for {Input}", S)`: the exception shows `password=***`, but the message is `Login failed for S` and `properties.Input` is S.
  - (b) An inner-exception `GITHUB_TOKEN=`+S with `{Arg}`=S: the same leak.
  - (c) A state with a ghp_-token property name: the name is written as `***`, but its value S is written raw in `properties` and in the withheld message (`***=S`).
  - (d) A hole named `{ghp_…}`: its value is written raw in the message and the properties.
- Fix: when the redactor changes the exception text, any property name, or the event name or category, every property value and every hole value of the entry must be `***`, as the PR body's rule states ("if redaction changes anything in an entry").
- Add a SEC-13 test with sentinels for (a) and (c).

Stricter assertion changes: all are legitimate.
- The Authorization scheme is now masked.
- `Arguments [4 entries omitted]`.
- `Authorization: ***` plus DoesNotContain("Bearer").
- The ThrowingToString test asserts the exact list, and a throwing-formatter call was added, so "never throws into the caller" stays covered.
- Every secret-absent assertion and entry count is unchanged. No assertion was weakened.

Linear time holds:
- 36 adversarial shapes at 100k, 200k, 400k and 800k characters, including all of the new key and Authorization forms.
- Every shape grows about 2x per doubling.
- The worst was `a=` at 271 ms for 800k.
- None hit the 1 s timeout.

Mutation testing: 9 mutants, 8 killed.
- Killed:
  - fail-closed removed
  - non-scalars written
  - name-value state not detected
  - names not redacted
  - authorization branch off
  - escaped-quote key off
  - holes by position only
  - message-redaction flag dropped
- Survived: `templateInvalid` never set. This is equivalent for a dictionary `{OriginalFormat}` (the value is withheld anyway). Only a scalar non-string `{OriginalFormat}` would reach the formatter path.

Advisories (not asked for by the issue, spec or decisions):
- A1. Add a test with a scalar (int) `{OriginalFormat}` so the `templateInvalid` path is pinned.
- A2. A state of type `List<KeyValuePair<string, object?>>` or `KeyValuePair<string, object>[]` without a template writes every non-secret entry. An env dump shaped like the logger's own state is therefore written, minus the secret-named values. This is the coordinator's carve-out. Ripley or Bishop should confirm it against NFR-10's "full environment dumps".
- A3. Unmasked free-text forms: `ENV["GITHUB_TOKEN"]="x"`, `{GITHUB_TOKEN}=x`, XML `<password>`, and PEM blocks. These are documented heuristic limits.
- Merge note: DiagnosticsSurfaceTests pins Core's InternalsVisibleTo to exactly ["Workbench.Tests"]. PR #144 adds Workbench.JournalWriter. Whichever merges second must update the pin.

#### 10. PO on PR #135: adopt Bishop's template-only rule; Ripley revises; free-text limits documented as accepted
**By:** Coordinator
**References:** PR #135, WB-021, Ripley, Bishop, Kane

On 2026-12-13, Chris Woodruff (Product Owner) ruled on PR #135 (WB-021), which had failed its 4th round. Parker, Brett and Lambert are all locked out.

Ruling:
- **Bishop's rule.** Property values and formatter text are written only when the entry has a string {OriginalFormat} template. Everything else is withheld.
- **JSON values.** A whole JSON array or object that follows a secret key or Authorization is masked.
- **Kane's R6.** If any redaction changes anything in an entry (exception text, property names or hole names included), every property value is written as `***`, and so is every value in the message.
- **Reviser.** Ripley revises the PR. Kane and Bishop re-review it.
- **Accepted limits.** These free-text heuristic limits are documented and not fixed:
  - XML tags
  - URL-encoded tokens
  - unquoted values with spaces
  - "authorization Basic x" with no separator
  - double-escaped JSON
  - ENV["X"]= forms
  - PEM blocks

#### 11. Bishop security re-review at fe0643b (Ripley's revision under the PO ruling): APPROVE (final)
**By:** Bishop
**References:** PR #135, WB-021, NFR-10, SEC-13, Ripley, Kane

Verdict: APPROVE at fe0643b2610e78fc14fa2f4d48e8f5028809a669. The fix is commit 37d366d, and fe0643b merges main into it. Parker, Brett and Lambert stay locked out.

All three required items are closed, and I ran each one again in a probe:
1. JSON array or object after a secret name or Authorization. {"Authorization": ["Basic S"]}, {"password": ["S"]} and {"apiKey": {"value": "S"}} are all written as ***. CompositeEnd holds on these cases:
   - nested arrays and objects
   - ] and } inside strings, an escaped \" followed by ], and an escaped backslash before the closing quote
   - JSON escaped once (\"password\": [\"]\", \"S\"]), with inner escaped quotes and backslashes
   - an unclosed value or an unclosed string, which is masked to the end of the text
   - Proxy-Authorization, an Authorization object, and YAML flow [S, b]
   After a value ends, the next pair is still scanned: password: ["x"], token=S gives token=***.
2. An untemplated List or array of pairs is written as [formatted message withheld] with no properties.
3. A record state is withheld, and a flag in the probe showed the formatter delegate was never called. A string state is withheld too.

Repros from every earlier round still hold:
- R1: an env dictionary with a K=V formatter, and ApiKey upper-cased by the formatter
- R2: out-of-order properties
- B1: a non-string {OriginalFormat}, {OriginalFormat} set twice (string then object), and set twice with the last null
- B2: Dictionary<string,string> and Dictionary<string,object?> states
- B3: a token as a hole name, a token as a custom key, and password=S as a key

Linear time: 11 adversarial inputs of 0.9 to 2.7 MB each finished in 2 to 172 ms, with no timeouts. They included 1M unclosed [, 500k nested and closed, 200k password=[] and password=[ repeats, 300k quotes, 500k \", 1M backslashes, 150k Authorization: [], and alternating escaped and plain quotes. An unclosed value ends the scan, so a second CompositeEnd is never started from inside it.

Spoofed {OriginalFormat} with extra pairs that are not holes: those values are written in properties, for example MY_PLAIN_VAR=S. I do not count this as a gap. The PO ruling allows values whenever the entry has a string template. Extra pairs also get every protection a hole value gets:
- a secret name gives ***
- a dictionary, record or other non-scalar is omitted
- a K=V secret in a value triggers R6, and then every value is ***
A caller has to build the pairs and the fake template on purpose, which is no different from logging "{MY_PLAIN_VAR}". MEL's own FormattedLogValues never carries extra pairs. The one producer is [LoggerMessage] with a parameter the template does not use (SYSLIB1015).

R6 holds. Every hole and every property becomes *** when the redactor changes any of these: the exception (including an inner exception), the event name, a hole name, a property that is not a hole, or the literal text of the template. It also holds with alignment and format specifiers and with escaped braces. Control: with an exception that is not redacted, the plain values are written.

Tests: the full solution builds with 0 warnings, and 982 of 982 tests pass. CI is green on all 4 checks. There is a new SEC-13 test for each item, plus a linear-time test.

Advisories (not required; they are in the same class as the "a secret containing ] or } is masked only up to that character" limit I accepted in round 2). I suggest adding them to the documented limits:
- CompositeEnd treats only " as a string quote. In a single-quoted repr, such as Python or Node util.inspect output, a ] inside an element ends the mask early: {'password': ['a]b', 'S']} leaks S. This affects only a secret, or an element before it, that contains ] or }.
- On malformed input the masking ends early. One case is a closing bracket of the wrong type: password: [ } "S" ]. The other is plain and escaped quotes mixed in one value. Neither shape is valid JSON.
- Pairs that are not holes in a templated state are written, as described above. Writing only the hole properties would be stricter.

#### 12. Kane re-review at fe0643b: APPROVE (final). R6 is fixed and tested, every earlier probe still holds, linear time holds, and the main merges kept only the agreed changes.
**By:** Kane
**References:** PR #135, WB-021, Ripley, Bishop, NFR-10, SEC-13

Verdict: APPROVE for PR #135 (WB-021) at fe0643b2610e78fc14fa2f4d48e8f5028809a669. This is Ripley's revision under the PO ruling. Parker, Brett and Lambert are locked out. The review was read-only. I used a fresh scratch worktree with a full solution build and removed it afterwards.

Local evidence (macOS arm64):
- restore --locked-mode: OK
- format --verify-no-changes: exit 0
- non-incremental Release build: 0 warnings
- dotnet test --filter-not-trait Category=Live: 981 of 981 passed, 0 skipped
- CI: green on macOS, Windows and Ubuntu, and SonarCloud passed

R6 is fixed. Each case used a unique sentinel, written through the real provider and checked in both the raw and the JSON-decoded file text:
- (a) LogError(new InvalidOperationException("password="+S), "Login failed for {Input}", S) writes "Login failed for ***", Input = ***, and the exception as password=***.
- (b) An inner exception with GITHUB_TOKEN=S writes every hole and property as ***. An AggregateException inner gives the same result.
- (c) A property named ghp_… is written as ***:***, and every other value of the entry is ***.
- (d) A hole named ghp_…, with or without a format or alignment, writes the template as {***}, and every value is ***.
- Also masked: an event name that the redactor changes, an exception with a secret plus content at Trace, and a property outside the template that the redactor changes.
- A secret-named property (Password) does not mask the other values. That is by design, and Bishop accepted it.
- Two new SEC-13 tests use sentinels and cover (a) through (d).

Every earlier probe still holds:
- R3 holes, including GITHUB_TOKEN={S}, password={P}, {Name}={Value}, --token, Authorization:, quoted JSON and a JSON array hole
- @ and $ holes, format specifiers and alignment
- non-scalars, Dictionary state, untemplated List<KVP>, record state, int {OriginalFormat}, and a duplicate {OriginalFormat}
- content names, the 8 KB cut, and the shortened entry under a 4 KB cap
- R1, R2, R4 and R5 free-text forms: chains, URL query, connection string, --password=, token=<TAB>, Set-Cookie, URL password, escaped and single-quoted keys, Negotiate, NTLM, Digest, curl -H, JSON Authorization, and newline
- Bishop's JSON cases: an array, an object, nested values, brackets and escaped quotes inside strings, escaped JSON, an unclosed value, whitespace or a newline before the bracket, = and Authorization= arrays, and an escaped backslash before the closing quote

Three forms that look like leaks are pre-existing, accepted free-text limits. None is a regression; the first two behave the same at 75d3f95:
- "token<TAB>x": a name with no separator
- "Cookie: a=1; b=S": an unquoted value with spaces
- double-escaped JSON

The stricter assertions are legitimate:
- "Running ***", "Result ***" and "***=***" follow directly from R6.
- In TranscriptTextAtTraceIsWrittenThroughTheRedactor, the positive control moved to a second, clean Trace entry. Under R6 the mixed entry is now masked whole, and the test asserts that as "Assistant said ***", so the control is still real.
- The untemplated tests now assert that the entry is withheld with no properties, as the PO's template-only rule requires.
- The renamed `extra` case adds a template, so it still tests masked names.
- The ThrowingState case: an enumerator that throws loses only its own entry. The expected list is exact, and Log does not throw.
- No secret-absent assertion was weakened, and no assertion was removed.

Linear time holds. I ran 44 adversarial shapes at 100k, 200k, 400k and 800k characters:
- The set includes all the earlier shapes, every key and Authorization form, and the bracket and string shapes: open brackets, quote/bracket runs, escaped quotes, backslash runs, many unclosed composites, deep nesting, and keys followed by a bracket.
- Every shape grows about 2x per doubling or less.
- The worst was url-colons at 212 ms for 800k.
- No shape hit the 5 s timeout.

Mutation testing: 19 mutants, 13 killed.
- Killed, CompositeEnd:
  - bracket-only
  - strings ignored
  - escaped mode off
  - unclosed fails open
  - composite off in the named path
  - composite off in the Authorization path
- Killed, redacted flag:
  - exception not counted
  - property name not counted
  - message mask off
  - properties mask off
- Killed, template-only gate:
  - untemplated list written
  - formatter text written (11 tests fail)
- Survivors that are equivalent or outside the rule:
  - The template redaction is not counted. The hole name is also a property name, so the SafeName path catches it.
  - A ValueText change is not counted. WrittenValue sets the flag for the same values.
  - The IDictionary exclusion was removed. A dictionary with a string {OriginalFormat} meets the PO rule, so the exclusion is stricter than the rule requires.
  - A non-string duplicate {OriginalFormat} is kept. The entry still has a string template.

Merges: compared with the main parent, both merge commits differ only in the Diagnostics files.
- Directory.Packages.props, Workbench.Core.csproj and the lock files are the same as main's: the Hosting group, Options, and InternalsVisibleTo Workbench.JournalWriter.
- The only Diagnostics change in a merge is the agreed DiagnosticsSurfaceTests pin, which now lists exactly Workbench.JournalWriter and Workbench.Tests.

Advisories, not blocking:
- A1. Mutant C7 survives: dropping CompositeEnd's skip for an inner escape in escaped-JSON mode. The real code handles {\"password\":[\"a\\\"]S\"]} correctly, but no test row pins it. Add that row to Sec13JsonArrayOrObjectAfterASecretNameIsMaskedWhole.
- A2. Mutants R4 and R5 survive: an event name or category that the redactor changes is not counted. The behaviour is correct, which I checked by probe, but no test pins it. Add a sentinel test for the event name.
- A3. Python-repr single-quoted values ({'password': ['a]S']}) end at a bracket inside the quotes, so the rest of the value leaks. Only text that is not JSON is affected. If the PO agrees it is a free-text limit, list it with the other documented limits. Otherwise make CompositeEnd treat ' as a string quote too.

### 2026-12-13: PR #136 (WB-020 settings store): Ripley, Bishop and Kane REJECT at eadec13; all three APPROVE at 6cb4de7 (Lambert's revision)
**By:** Ripley, Bishop, Kane (reviews)
**What:** PR #136 review history. Final verdict: APPROVE by Ripley, Bishop and Kane at head 6cb4de7 (Lambert revised; Parker locked out). Ripley ruled the source-generation deviation ACCEPTED (superseded for WB-020) and set merge order #136 before #135.
**References:** #20, PR #136, #135, #21, WB-020, WB-021, WB-022, WB-027, WB-029, WB-045, WB-090, SEC-03, SEC-08, SEC-14, spec 2.19, Parker, Lambert, Ripley, Kane, Bishop
**Why:** Entries in order:

#### 1. Ripley architecture review at eadec13: REJECT. The only required change is to add Security traits. Rulings on source generation, Q1 and merge order vs #135.
**By:** Ripley
**References:** #136, #135, #20, #21, WB-020, WB-021, WB-022, WB-027, WB-029, WB-045, WB-090, Parker, Kane, Bishop

Verdict: REJECT. One required change.

Required change (a gap against the team decision of 2026-12-12, "Security tests carry [Trait("Security","SEC-nn")]"):
- The PR names security tests in its DoD: SEC-08 and SEC-14 in SettingsIsolationTests and UserDirectoriesTests.LinuxIgnoresEmptyOrRelativeXdgVariables, and SEC-03 in WorkbenchSettingsTests.ValidateNamesTheBadSetting. None of them carries the trait. There is no `Trait` anywhere in the diff.
- Add [Trait("Security","SEC-08")] and [Trait("Security","SEC-14")] to the SettingsIsolationTests that prove isolation (NoSettingsCodeUsesTheCurrentDirectory, OnlyTheTestRootTakesAPath, TheProductionRegistrationNeverUsesTheTestRoot) and to LinuxIgnoresEmptyOrRelativeXdgVariables and AMissingProfileFolderIsAnErrorNotTheCurrentDirectory. Also add them to SettingsOptionsTests.OtherOptionsConfigurationCannotChangeTheSettings.
- Add [Trait("Security","SEC-03")] to ValidateNamesTheBadSetting, or stop citing SEC-03.
- Renaming tests to the checklist names is optional, because the checklist calls its names proposals. The traits are not optional.

Everything else passes architecture review:
- Namespaces and ownership: everything is in src/Workbench.Core/Settings, namespace Workbench.Core.Settings, internal, with one SettingsServiceCollectionExtensions. The files match the design review, and SettingsLoadResult is a reasonable addition. No other module's files are touched except the shared hot files.
- IUserDirectories (Settings, Logs, Data, Journal) and ISettingsStore (FilePath, Current, LoadAsync, SaveAsync) are good contracts for WB-021, WB-022, WB-027 and WB-029/030/032. No member takes a project path. ForRoot is the only path input and is test-only. There is no environment-variable override.
- Defaults are accepted: SessionLimit 4 (1 to 16); DenyAfterTimeout null (off) or 1 min to 1 day, with no automatic allow. The paths are accepted. macOS uses Application Support/dev.squadworkbench.app for settings and data, and Logs/dev.squadworkbench.app for logs. Windows uses %APPDATA%\SquadWorkbench for settings, %LOCALAPPDATA%\SquadWorkbench for data, and \Logs under it for logs. Linux uses XDG_CONFIG_HOME/squad-workbench for settings and XDG_STATE_HOME/squad-workbench for data, with a logs folder under it. Relative and empty XDG values are ignored. The journal is <Data>/journal. This matches 2.12 and the design review; the logs subfolder sits inside the folder the review named.
- Packages are allowed under WA9 and the 2.17 Hosting row: M.E.DependencyInjection.Abstractions, Logging.Abstractions and Options at [10.0.14] in Core, the M.E.DependencyInjection container in tests only, and M.E.Primitives as a transitive package (accepted under R6). No M.E.Configuration.* appears in any lock file. 10.0.14 meets Squad.Agents.AI's minimums (R1). The "Hosting" ItemGroup label is right.

Ruling on the source-generation deviation: ACCEPTED. The design review's "SettingsJsonContext uses STJ source generation" was a Lead plan, not a spec or AC requirement. Reflection-based options made read-only, with the same strictness (UnmappedMemberHandling.Disallow, no comments or trailing commas, strict numbers, string enums only), meet WB-020. Trimming is not decided until WB-090 ("decide on trimming after testing"). This design review item is superseded for WB-020. LoggerMessage.Define instead of [LoggerMessage] is accepted for the same reason.

Ruling on Q1 (same question as Q3 on PR #135): YES in principle, pending Kane's agreement as owner of the guard.
- Allow only an explicit allow-list of BCL generators that ship with packages we already reference. That means System.Text.Json.SourceGeneration and System.Text.RegularExpressions.Generator from the targeting pack, and Microsoft.Extensions.Logging.Generators, which ships in Logging.Abstractions. None of these is a new dependency under WA9.
- The guard matches each generator by its generator-assembly/generator-type path prefix in Core's PDB documents. It keeps scanning the generated text for SDK namespaces, and it has a negative control: an unknown generator still fails.
- Vehicle: a new issue, "Allow named BCL source generators in Core's compile-set guard", owned by Kane (guard owner), reviewed by Ripley and Bishop, and needing PO go:yes (WA3).
- Not blocking M1. It must land before WB-090's trimming decision. Moving SettingsJsonContext (WB-020) and SecretRedactor's regexes (WB-021) to generators is optional follow-up work in that issue or in WB-090, and is not a revision of these PRs.
- If Kane disagrees, the status quo (reflection, no generators) stands, and WB-090 revisits it if trimming needs it.

Merge order vs PR #135 (WB-021): #136 first. Its Hosting group is a superset of #135's Logging group (DI.Abstractions and Logging.Abstractions at the same [10.0.14]). Rebasing #135 onto it is then a pure deletion of #135's own ItemGroup and csproj lines, plus regenerated lock files, with no net package change. Do not hold #135 if it is fully approved before #136's revision: in that case merge #135, and #136 rebases keeping #135's Logging lines untouched (per the design-review hot-file rule), adding only Options and the DI container to Hosting and regenerating the four lock files.

Advisories (not required):
- WB-045 says "number of minutes". If it narrows DenyAfterTimeout to whole minutes or changes its representation, that is a schema change and needs a SchemaVersion bump and migration.
- ISettingsStore.Current does a synchronous first load. WB-027/WB-029 should await LoadAsync at startup, before the first IOptionsMonitor resolve, so this never runs on the UI thread.
- WB-027's AddWorkbenchCore should bind WB-021's FileLoggerOptions.Directory/ILogLocation to IUserDirectories.Logs and the level switch to WorkbenchSettings.LogLevel.
- App and Cli will need InternalsVisibleTo to use IUserDirectories (WB-032 RecentFoldersStore). That belongs to WB-029/030/032, not WB-020.
- Folder-name casing differs: "Logs" on Windows, "logs" and "journal" elsewhere. This is cosmetic.

Under the reviewer protocol (strict lockout), the coordinator picks the revision owner.

#### 2. Bishop security review at eadec13: REJECT
**By:** Bishop
**References:** #20, PR #136, WB-020, SEC-03, SEC-08, SEC-14, Parker, Ripley, Kane

Verdict: REJECT at eadec13. The code is sound. Nothing in it lets a repository supply or change settings. The rejection is for gaps against the checklist, the team decision on security traits, spec 2.19 and the M1 design review.

Required (each is a gap, not a design preference):
1. Security traits are missing. The team decision of 2026-12-12 (WB-015) and docs/security/checklist.md say every security test carries [Trait("Security","SEC-nn")], one per requirement. No test in tests/Workbench.Tests/Settings has one: grep 'SEC-' finds only comments. They are needed on the SEC-08/SEC-14 tests the PR names: SettingsIsolationTests (NoSettingsCodeUsesTheCurrentDirectory, OnlyTheTestRootTakesAPath, TheProductionRegistrationNeverUsesTheTestRoot, plus the positive control), UserDirectoriesTests.LinuxIgnoresEmptyOrRelativeXdgVariables and AMissingProfileFolderIsAnErrorNotTheCurrentDirectory, and SettingsOptionsTests.OtherOptionsConfigurationCannotChangeTheSettings. The SEC-03 test, WorkbenchSettingsTests.ValidateNamesTheBadSetting, needs one too. The checklist proposes Sec14_SettingsNeverReadFromProjectDirectory. Renaming is allowed, but the trait is not optional.
2. A test is skipped with no linked issue. SettingsStoreTests.SavedFilesAreReadableOnlyByTheUserOnUnix uses Assert.SkipWhen on Windows. Spec 2.19 says "no skipped tests without a linked issue". The checklist (SEC-07 note) applies that rule to platform skips. Either link an issue in the skip reason, or record a Lead ruling that a platform-not-applicable skip is exempt from 2.19.
3. The PR departs from the M1 design review. The review names SettingsJsonContext.cs with System.Text.Json source generation; the PR uses reflection-based options and says so. That is acceptable for security: the strict options are the same. It still needs a recorded Lead (Ripley) ruling that accepts the change, or the switch to source generation, before merge.

Checked and found sound:
- No settings are read from a project directory. Paths come only from the profile: SpecialFolder on all three systems, XDG on Linux. An empty or relative XDG value is ignored, and a relative or empty profile folder throws. Nothing is resolved against the current directory, and the IL scan with its positive control shows that. No public API takes a path except ForRoot. The production registration calls ForCurrentUser. The options factory is replaced, so no IConfigureOptions or project file can change the values.
- An absolute HOME or XDG_CONFIG_HOME that points into a repository is honoured. That is the user's own environment, and 2.12 requires XDG (see advisories).
- Strict parsing rejects an unknown property, a case mismatch, comments, trailing commas, quoted numbers, integer enums and any schema other than 1. Validate() bounds the session limit and the deny-after time; deny-after has no zero or negative value (SEC-03).
- The size cap uses stream.Length > 65536, so the file is never read into memory first, and an oversized file is kept as a backup.
- The corrupt-file backup is settings.json.corrupt-<yyyyMMddTHHmmssfffZ>[-n]. File.Move with overwrite false never overwrites an existing file. The Exists-then-Move race is limited to the same user in a 0700 folder. Two processes (App and CLI) can both load the corrupt file, but at worst one logs BackupFailed and uses the defaults; nothing throws and nothing is overwritten. A renamed backup keeps the original file's mode, and the copy fallback copies the source mode.
- File modes are set atomically. The temp file is opened with FileMode.CreateNew (O_EXCL) and UnixCreateMode 0600, so the mode is fixed at creation with no window. The rename replaces a symlink at settings.json rather than writing through it. New folders are created by mkdir with 0700.
- Packages (WA9). Microsoft.Extensions.DependencyInjection.Abstractions, Logging.Abstractions and Options are in Core; Microsoft.Extensions.DependencyInjection is in the tests. All four are named in 2.17 ("Hosting: ... DependencyInjection, Logging, Options") and allowed in the design review R6 ("and their .Abstractions packages"). Microsoft.Extensions.Primitives comes in transitively, which R6 accepts. All are exact [10.0.14] pins. I downloaded each nupkg from api.nuget.org; the files are byte-identical to the local cache, whose .nupkg.metadata shows the lock-file contentHash and source nuget.org. No Microsoft.Extensions.Configuration.* is in any lock file. The App and Cli lock files change only through Core's project dependencies.

Advisories (nothing above requires them):
- Symlinks: a symlinked settings.json or settings folder is followed on read. Planting one requires write access to the user's profile, which the threat model (section 8, same-user process) leaves out of scope. No spec row requires realpath here.
- Non-regular files: a FIFO at settings.json blocks the open forever, and a character device makes stream.Length throw NotSupportedException. Neither is caught, so Current and LoadAsync can hang or throw. Reject anything that is not a regular file (check CanSeek, or check the attributes before opening) and report it as Unreadable.
- An existing settings folder is not tightened to 0700, and an existing settings.json keeps its mode until the first save. Missing parents such as ~/.config are also created 0700.
- Size cap: there is no boundary test at exactly 65536 and 65537 bytes. A file that grows between the Length check and the read is cut to Length and then fails parsing.
- SettingsStore does not check that IUserDirectories.Settings is fully qualified. A future implementation could pass a relative path.
- For WB-027, WB-028 and WB-029: the defaults of HostApplicationBuilder set the content root to the current directory and load appsettings.json and environment variables. For the CLI, the current directory is the project, so a repository's appsettings.json could change the logging configuration. Settings are safe because the factory is replaced, but use DisableDefaults or a fixed ContentRootPath, and add no Configuration.* package directly (R6).
- Logging.Abstractions and Options ship analyzers (source generators) and buildTransitive targets that run in every Core build. They come from Microsoft and nuget.org and are accepted as packages named in 2.17.
- 10.0.15 and 10.0.16 exist on nuget.org. 10.0.14 is the floor Squad.Agents.AI sets. Check the release notes of those patch versions for security fixes before WB-024 locks the M.E.* set.

#### 3. Kane at eadec13: REJECT. One test is skipped on Windows with no linked issue (spec 2.19), and the isolation tests miss a settings read from the current (project) directory, which is the SEC-14 case.
**By:** Kane
**References:** #20, #136, WB-020, Parker, Ripley, Bishop, SEC-08, SEC-14, spec 2.19

Verdict: REJECT, PR #136 head eadec13 (Parker, WB-020).

Evidence I ran: a scratch worktree on macOS arm64, built outside the sandbox. Locked restore OK, dotnet format --verify-no-changes clean, Release build with 0 warnings, 286/286 tests passing. CI at eadec13 is green on all three OSes, but on windows-latest it reports "skipped: 1 (SettingsStoreTests.SavedFilesAreReadableOnlyByTheUserOnUnix)".

Required changes:
1. Spec 2.19 says "no skipped tests without a linked issue". SavedFilesAreReadableOnlyByTheUserOnUnix uses Assert.SkipWhen(IsWindows) and links no issue, and CI shows it skipped on Windows. "It is not deferred work" is not an exception the spec allows, and docs/security/checklist.md:139 applies the same rule to platform skips. Fix it one of two ways: link an issue, or turn it into a test that runs and asserts something on Windows too, such as the file's access rules. Parker's Q2 is answered "not acceptable as written".
2. The evidence for the AC "No code path reads settings from inside a project directory" has a gap. SettingsIsolationTests says no method "resolves anything against the current directory", but it only bans six named APIs: GetCurrentDirectory, SetCurrentDirectory, Environment.CurrentDirectory, GetFullPath and AppContext.BaseDirectory. A relative path passed to File or FileStream resolves against the current directory without calling any of them. My mutation M13 changed LoadAsync to read `File.Exists(FileName) ? FileName : FilePath`, so a project-local settings.json overrides the user's file. That is exactly the SEC-14 threat, and all 93 settings tests still passed (the namespace run is green). Some test must fail on that regression, for example a behavioral test in a non-parallel collection that puts a hostile settings.json in the current directory, or a sounder scan.

Accepted (not a gap):
- Source generation. The guard is unchanged: tests/Workbench.Tests/Architecture has no diff, and GeneratedBuildFileSuffixes is still the three build files. Reflection-based options with UnmappedMemberHandling.Disallow, comments disallowed, no trailing commas, strict number handling and no integer enums give the strictness the design review wanted. The issue and the spec do not require source generation, and trimming is still undecided (spec 3128). Adding generators to Core is for the guard owners to decide. Ripley should record this as an amendment to the M1 design review.
- The AC1 corrupt-file evidence is real. These mutations were caught: M1 (corrupt file deleted instead of kept, 16 failures), M2 (bad JSON treated as missing, 11), M3 (validation skipped, 3) and M4 (the first-read path throws, 1).
- The AC3 path evidence is real. Caught: M5 (a relative XDG path accepted, 3), M6 (Windows settings in LOCALAPPDATA, 1), M7 (wrong macOS folder, 2), M8 (settings file relative to the current directory, 30) and M9 (missing profile falls back to the current directory, 4). CurrentUserDirectoriesMatchThisSystemsLayout ran without a skip on all three CI runners.
- The IL scan decodes soundly for what it lists: one- and two-byte opcodes, switch operand sizes, nested async state machines and lambda closures. Caught: M10 (GetFullPath inside the async LoadAsync, 1), M11 (the registration lambda roots at Environment.CurrentDirectory, 3) and M12 (a new public API that takes a string path, 1). The positive control is genuine: the same CalledMembers decoder runs on a real compiled type.

Advisories (not required):
- The positive control does not go through the CurrentDirectoryMembers predicate or a nested state machine.
- The scan covers only the Settings namespace and does not follow helpers outside it.
- An unreadable settings.json is left alone, and the next SaveAsync silently replaces it.

Revision: Parker is locked out of this artifact. I recommend that Ripley revise it, or Kane for the test-only parts with another reviewer then. Bishop's security review (WA5, file access) is still outstanding.

#### 4. Ripley architecture re-review at 6cb4de7 (Lambert's revision of eadec13): APPROVE (final)
**By:** Ripley
**References:** #136, #20, WB-020, SEC-03, SEC-08, SEC-14, Lambert, Parker, Kane, Bishop

Verdict: APPROVE at 6cb4de7. I checked compare eadec13...6cb4de7: one commit ahead, none behind, and 6 files changed, all under tests/Workbench.Tests/Settings.

1. My required change is resolved.
- [Trait("Security","SEC-08")] and [Trait("Security","SEC-14")] are on NoSettingsCodeUsesTheCurrentDirectory, TheScanFindsACurrentDirectoryRead (the positive control, which is fine to tag), OnlyTheTestRootTakesAPath and TheProductionRegistrationNeverUsesTheTestRoot.
- They are also on LinuxIgnoresEmptyOrRelativeXdgVariables, AMissingProfileFolderIsAnErrorNotTheCurrentDirectory and OtherOptionsConfigurationCannotChangeTheSettings, and on the new SettingsAreNeverReadFromTheProjectDirectory.
- [Trait("Security","SEC-03")] is on ValidateNamesTheBadSetting.
- The PR body's DoD security list matches the tagged tests.

2. There is no architectural or production-code change. Nothing under src/ changed, and neither did Directory.Packages.props, any csproj or any lock file. No package was added: the Windows ACL check uses inbox System.Security.AccessControl and System.Security.Principal, and its helper is marked [SupportedOSPlatform("windows")]. The contracts, defaults, paths and package set I approved at eadec13 are unchanged.

3. Namespace and ownership are followed. The new file is tests/Workbench.Tests/Settings/SettingsCurrentDirectoryTests.cs with namespace Workbench.Tests.Settings, which mirrors Workbench.Core.Settings. It sits in the existing Settings test folder, and no other module's tests or shared hot files are touched. The CurrentDirectoryGroup collection definition (DisableParallelization = true) lives in the same file, scoped to this use; that is acceptable. The test restores the current directory in finally and cleans up its temp folder.

The Windows skip is replaced by an ACL assertion, so the PR has no skipped tests (spec 2.19). The PR body records my acceptance of the source-generation deviation, and that text matches my ruling. CI is green: 4 of 4 checks passed.

Advisory (not required): SavedFilesAreReadableOnlyByTheUser checks the file-permission hardening, but it has no Security trait. If Bishop maps it to a SEC row, tag it in a later change.

#### 5. Bishop security re-review at 6cb4de7 (Lambert's revision after Parker lockout): APPROVE (final)
**By:** Bishop
**References:** #136, #20, WB-020, SEC-03, SEC-08, SEC-14, Lambert, Parker, Ripley, Kane

Verdict: APPROVE at 6cb4de7. All three of my required changes from eadec13 are closed. I found no new gap.

Scope: eadec13..6cb4de7 is one commit. It changes 6 files, all under tests/Workbench.Tests/Settings. Nothing under src/ changed, and no csproj, Directory.Packages.props or lock file changed. Production code is still the code I found sound at eadec13.

1. Traits are complete and the numbers are right. SEC-08 and SEC-14 are on NoSettingsCodeUsesTheCurrentDirectory, TheScanFindsACurrentDirectoryRead (the positive control), OnlyTheTestRootTakesAPath, TheProductionRegistrationNeverUsesTheTestRoot, LinuxIgnoresEmptyOrRelativeXdgVariables, AMissingProfileFolderIsAnErrorNotTheCurrentDirectory, OtherOptionsConfigurationCannotChangeTheSettings and the new SettingsAreNeverReadFromTheProjectDirectory. This matches docs/security/checklist.md: Sec14_SettingsNeverReadFromProjectDirectory is shared by SEC-08 and SEC-14, and WB-020 is named in both rows. SEC-03 is on ValidateNamesTheBadSetting, which checks that deny-after is either off or a bounded positive time. That supports SEC-03 but is not its required proof, which is still owed by WB-035 and WB-045. The checklist must not show SEC-03 as Passing on the strength of this test.

2. The Windows skip is gone, which closes the spec 2.19 item. CI job 151080025999 on windows-latest reports 287 total, 0 failed, 0 skipped. I reviewed the ACL assertion:
- Inherited rules are included (includeInherited: true).
- Deny rules are ignored. A Deny can only remove access, so ignoring it can cause a false failure, never a false pass.
- Any other SID with an Allow rule fails the test, whatever the rights. That includes CREATOR OWNER, OWNER RIGHTS, Users, Authenticated Users and Everyone, and inherit-only ACEs on the folder. This is conservative.
- A null DACL is not a hole. As far as I know, .NET's CommonSecurityDescriptor represents a null DACL as an Everyone full-control ACE, which the test flags. I did not run this on Windows.
- An empty DACL passes the test. That is safe, because it grants no access.
- The allowed set (the current user, LocalSystem and BUILTIN\Administrators) is the normal profile ACL.

3. The hostile-current-directory test closes the SEC-14 evidence gap. It plants a valid settings.json in the current directory and in .squad/ under it, with every field set to a non-default value. It then covers the first read of Current, LoadAsync (outcome Missing) and SaveAsync: the hostile file is unchanged, and the folder holds only the user's settings.json. The test restores the current directory in finally and runs in a non-parallel collection. Lambert's two mutations (a relative read in LoadAsync and in Current) are reported to fail it. Together with the IL scan, the Resolve tests and the registration test, this covers both relative-path and current-directory-API regressions.

4. Ripley's acceptance of the source-generation deviation is recorded in ripley-ripley-architecture-review-of-pr-136-wb-020-at-head-eadec13 (ACCEPTED, superseded for WB-020) and in the PR body.

Advisories (none required):
- The Windows check does not assert the file's owner, and an owner can rewrite the DACL. The store's own process creates the file, so the owner is the user.
- The Windows check runs under %TEMP%. Because the store sets no ACL, it proves only that the store adds no broader ACL. The production ACL comes from the profile (%APPDATA%), which is placed by CurrentUserDirectoriesMatchThisSystemsLayout.
- On a profile whose ACL has inherit-only ACEs (CREATOR OWNER and similar), the folder assertion would fail falsely. This does not happen on CI.
- SavedFilesAreReadableOnlyByTheUser correctly has no Security trait, because no checklist row covers settings-file modes. If the team wants that hardening tracked, Ripley could add a row.
- The advisories from my eadec13 review still stand: rejecting non-regular files (a FIFO or a device), tightening an existing folder or file mode, boundary tests for the size cap, a fully-qualified check in SettingsStore, and DisableDefaults in HostApplicationBuilder for WB-027 to WB-029.

#### 6. Kane re-review at 6cb4de7: APPROVE (final). Both required changes are resolved: no skipped test, and M13 is now caught.
**By:** Kane
**References:** PR #136, WB-020, Lambert, Parker, SEC-08, SEC-14

Re-review of PR #136 at 6cb4de7 (revised by Lambert from eadec13). Verdict: APPROVE.

Scope: eadec13..6cb4de7 touches only 6 files under tests/Workbench.Tests/Settings/. No production, build or package files changed.

Required change 1 (unlinked Windows skip): resolved. The Assert.SkipWhen is gone. SavedFilesAreReadableOnlyByTheUser now asserts on Windows that the saved file and its folder have no Allow ACE for any SID except the current user, SYSTEM and BUILTIN\Administrators. CI run 49114004481 tested the merge of 6cb4de7: windows-latest, ubuntu-latest and macos-latest each report total 287, skipped 0. Equal counts on all three OSes mean no test is left out on Windows either.
Non-vacuity of the Windows assertion: it fails on the realistic regression, an ACE granting Everyone, Users or Authenticated Users. A NULL DACL reaches .NET's CommonSecurityDescriptor as an Everyone FullControl ACE, so it also fails. An empty enumeration would mean an empty DACL, which denies everyone, and the Windows round-trip tests would then fail. The test pins the inherited profile ACL, not code-set ACLs (the store sets none on Windows), and its doc comment says so. I could not run it on Windows. This rests on the CI run plus that reasoning.

Required change 2 (SEC-14 evidence gap, M13): resolved, with a control.
- M13 as originally specified (`File.Exists(FileName) ? FileName : FilePath`), applied to LoadAsync at 6cb4de7: 288 tests, 1 failed, and that one is SettingsCurrentDirectoryTests.SettingsAreNeverReadFromTheProjectDirectory. The failure shows the hostile values (SessionLimit 16, LogLevel Trace) in place of the defaults.
- The same M13 in the Current first-read path (LoadOnFirstRead): 1 failed, the same test.
- Control: the same LoadAsync M13 against the eadec13 tests only, with the new file removed: 287/287 pass. The new test is what closes the gap.

Parallelization: [CollectionDefinition(DisableParallelization = true)] (xunit.v3 4.0.4) runs the collection after all parallel collections. No other test calls SetCurrentDirectory, and the cwd is restored in a finally block. The full suite passed 3 more times in a row locally with 288/288 and 0 skipped.

SEC traits: added on the isolation, current-directory and validation tests.

Observations (non-blocking, no change required):
- A local `dotnet test` without building Workbench.sln first fails 3 ProjectDependencyTests (App/Cli dll missing). This is by design and matches CI, which builds first.
- Locally there are 288 tests against 287 on CI. It is environmental, not OS-specific, since all three CI legs agree.

### 2026-12-13: PR #137 (WB-012b, #133, ApprovalResolution): Bishop and Kane APPROVE at b3b45a8
**By:** Bishop, Kane (reviews)
**What:** PR #137 review. Final verdict: APPROVE by Bishop (security) and Kane at head b3b45a82 (author Parker). No REJECT rounds.
**References:** #133, PR #137, WB-012b, #24, PR #134, SEC-01, SEC-03, Parker, Kane, Bishop, Ripley
**Why:** Entries in order:

#### 1. Bishop security review at b3b45a82: APPROVE
**By:** Bishop
**References:** #133, PR #137, SEC-01, SEC-03, Parker, Kane

Verdict: APPROVE at b3b45a82fc0bcb82633b569fbbb992ee9dfed00f (Parker).

Fail-closed still holds and the new type adds no way to allow:
- ApprovalResolution is a sealed record of (ApprovalDecision, ApprovalState). IsValid uses ReferenceEquals on the two ApprovalDecision instances, and ApprovalDecision has a private constructor and no == overload. A `with` expression or the constructor can only produce a pair, and every pair outside the documented four is invalid: null decision, Pending, an undefined state such as (ApprovalState)99, Deny with Allowed, and AllowOnce with Denied or Pending.
- FakeRuntimeSession reports Cancelled whenever the session token is cancelled. Otherwise it reports the resolution's State only when the result is non-null and IsValid, and Denied in every other case. It returns allow only when the PermissionResolved emit succeeded, the outcome is Allowed and Decision == AllowOnce on a non-null resolution. So allow needs both a valid Allowed state and the AllowOnce decision.
- The IApprovalBroker, ISessionRuntime, IRuntimeSession and PermissionResolved docs now say: allow only from Decision == AllowOnce on a non-null resolution, never from the State alone and never from != Deny. A null result, a null decision and an invalid pair are broker faults and are denied.
- Unknown and (PermissionKind)99 complete at once as Deny/Denied, never appear in Pending, and a later Decide(AllowOnce) is ignored. A cancelled token gives Deny/Cancelled without throwing. Expire gives Deny/Expired. An AllowOnce that arrives after Denied, Expired or Cancelled is ignored.
- FaultyBroker tests cover a null resolution, a null decision (with the Allowed state), Allowed with Deny, AllowOnce with Denied, AllowOnce with Pending, a null task, a faulted task, a cancelled task and a throwing broker. All of these deny.
- Tests: Release build, 216/216 pass. In a Debug test-project-only run, 3 ProjectDependencyTests compiled-output checks fail because they expect the configuration's built outputs. This is environmental and unrelated.

Each acceptance criterion of #133 is met. The residual I recorded on PR #127 (a request left in Pending when a yield fails) is unchanged and still belongs to WB-035, WB-036 and WB-044.

#### 2. Kane review at b3b45a8: APPROVE
**By:** Kane
**References:** #133, PR #137, WB-012b, Parker, Bishop, Ripley, #24, PR #134, SEC-01, SEC-03

Verdict: APPROVE. Head b3b45a82fc0bcb82633b569fbbb992ee9dfed00f (author Parker). Bishop's review is still required by the last AC; this verdict is Kane's half only.

Build and tests (scratch worktree, since removed): Release build ok; format --verify-no-changes clean; 215/215 tests pass. CI is green on macOS, Ubuntu and Windows, and SonarCloud passes. The PR merges cleanly onto main 11b3e06 (merge-tree).

Each AC against #133:
- AC1, AllowOnce/Allowed only after Decide(AllowOnce) while pending. Covered by RequestAsyncReturnsAllowedOnlyAfterAllowOnceWhileTheRequestIsPending, which checks the task is not complete before the decision. AllowOnceAfterTheRequestLeftPendingIsIgnored covers Denied, Expired and Cancelled.
- AC2, each deny outcome:
  - Deny/Denied for a human deny: AHumanDenyIsDenyDenied.
  - Deny/Denied for an always-denied kind, Unknown and (PermissionKind)99: AnAlwaysDeniedKindIsDenyDeniedAtOnceAndNeverPending (complete at once, never pending, a later AllowOnce is ignored).
  - Deny/Cancelled without an exception, with the token cancelled before or during the wait: ACancelledTokenIsDenyCancelledWithoutAnException.
  - Deny/Expired through the new FakeApprovalBroker.Expire: AnExpiredRequestIsDenyExpired.
  - The valid pairs are pinned exhaustively, including a null decision and an undefined state: OnlyTheDocumentedPairsAreValidResolutions.
- AC3, PermissionResolved.Outcome == resolution.State for all four outcomes. Covered by PermissionResolvedReportsTheStateOfTheBrokersResolution, which also checks the broker's StateOf and the decision returned to the runtime, and by the new expired-approval scenario (PermissionResolved:Expired, ToolCallFinished:Failed, Deny returned).
- AC4, the fake adapter denies a resolution with State Allowed and Decision Deny, a null result and a null Decision. Covered by EveryBrokerFaultIsADenial, plus the AllowOnce/Denied and AllowOnce/Pending pairs.
- AC5, no other broker behavior changes. The pre-existing test assertions are unchanged. The old null-result case is renamed ReturnsNullResolution and asserts the same thing. Pending, Decide and the ordering tests pass unchanged.

The hard rule:
- Allow requires Emit(PermissionResolved) && outcome == Allowed && a non-null resolution && Decision == AllowOnce. Outcome is Allowed only when IsValid holds, so only the AllowOnce/Allowed pair can allow. Every other exit is a deny.
- Unknown and undefined kinds are always denied.
- Expired and Denied are distinct values from the broker through to PermissionResolved.

Mutation results (one change per mutant), 12 of 14 killed:
- B1, the outcome trusts State without IsValid: killed (AllowedStateWithDeny, NullDecision, AllowOnce/Pending).
- B3, B1 plus allowing on Decision != Deny: killed.
- B4, B1 plus allowing from State alone: killed.
- B6, IsValid accepts any decision that is not Deny (null included) with Allowed: killed.
- B7, IsValid accepts Pending: killed.
- B8, the broker maps Expired to Denied: killed (4 tests, including the scenario).
- B9, an always-denied kind returns Allowed: killed.
- B10, IsAlwaysDenied drops !Enum.IsDefined: killed (3 tests).
- B11, a token cancelled before the call reports Denied: killed.
- B12, the session-end Cancelled override is removed: killed (7 tests).
- B13, an exception while waiting becomes Allowed: killed.
- B14, the broker maps Cancelled to Denied: killed.
- B2, allowing on Decision != Deny alone, survived. It is equivalent, because the outcome == Allowed gate already implies AllowOnce.
- B5, the Emit-success requirement is dropped, survived. In this fake that path cannot be reached: Emit fails only once _closed is set, and Close() runs only after the session token is cancelled and every handler has finished. By then the outcome is already Cancelled. The code is unchanged WB-013 code, so it is not a gap in this PR.

Spec 2.10: the pointer that merged spec PR #134 added is enough. Spec 2.10 states that WB-012b changes RequestAsync to Task<ApprovalResolution>, and that the change is "specified in their issues rather than above". The PO approved that text under working agreement 2. #133 has no spec task. So the old snippet is a documented, PO-approved deferral, not a gap against the issue, the spec or a team decision.

Advisories (no source asks for these):
- Once #137 merges, the Lead should update the 2.10 snippet to Task<ApprovalResolution> in a spec-change PR, so the code block stops contradicting the code. The pointer can then be dropped.
- WB-024 (#24): the real adapter must test that allow is withdrawn when yielding PermissionResolved fails (mutant B5). The fake cannot exercise that path.
- AC3's Cancelled case reaches Cancelled through the session-end override, not through resolution.State. The test still checks the broker's state too (B14 is killed), so this is fine as written.

### 2026-12-13: PR #139 (WB-029 app shell): Rai Yellow, Bishop, Ripley and Kane REJECT at 437fe67; Rai Green and Ripley, Bishop and Kane APPROVE at 8327241 (Brett's revision)
**By:** Rai, Bishop, Ripley, Kane (reviews)
**What:** PR #139 review history. Final verdict: APPROVE by Ripley, Bishop and Kane at head 8327241 (Brett revised from Lambert's 437fe67, main merged in); Rai Green. The PO confirmed the app window on macOS (see the PR #141 entry above). Ripley's rulings: WB-030 swaps the ILogFolderSource seam for ILogLocation; WB-031 adds INavigator.ShowSessionDetail; one "Hosting" ItemGroup.
**References:** #139, #29, #135, #136, #131, #138, WB-029, WB-021, WB-030, WB-031, WB-033, WB-019, WB-090, G4, R6, SEC-15, NFR-06, NFR-10, Lambert, Brett, Kane, Bishop, Ripley, Rai, Parker
**Why:** Entries in order:

#### 1. Rai check at 437fe67: Yellow, advisory, not blocking
**By:** Rai
**References:** PR #139, WB-029, WB-021, lambert, rai

Verdict: Yellow. PR #139 may proceed. Advisory items:
(1) The banner text "Details are in the log." is misleading while NoLogFolderSource is registered. Remove it or make it conditional until WB-021 adds file logging.
(2) Informational log-folder messages use the critical error banner. Add a severity to ErrorSurface.
(3) Keyboard tab order reaches "Open log folder" before the Pages list. Reorder with a Grid or set TabIndex.
(4) ErrorSurface.Count is not shown, so earlier errors are replaced without notice.
(5) Optional: bind AutomationProperties.Name for nav items explicitly.
No credentials, PII, unsafe, or deceptive content. Accessibility basics (names, heading levels, live region, theme brushes) are present. Recommended owner if picked up: not Lambert (author).

#### 2. Bishop security review at 437fe67: REJECT. The SEC-15 test is missing the Security trait, and its listener scan misses UDP and QUIC listeners and any new src project.
**By:** Bishop
**References:** #29, PR #139, WB-029, WB-021, WB-090, SEC-15, NFR-06, NFR-10, Lambert, Ripley, Brett, Kane

Verdict: REJECT at 437fe67a5c88ee480d6bf845f1d8eb60c8223e54.

Required changes (each is a gap against docs/security or SEC-15 as WB-029's test states it):
1. docs/security/checklist.md ("How to use") says every security test carries [Trait("Security", "SEC-nn")], so that `grep -r 'SEC-15' tests/` finds it. NoListenerTests has no trait. The test that owns SEC-15 (checklist name Sec15_NoListenerOrWebServerReference; renaming is allowed) needs [Trait("Security","SEC-15")], at class or method level.
2. SEC-15 says "does not listen on any network port", and the test claims it fails if any project "opens a listening socket". The IL scan looks only for HttpListener, TcpListener, Socket::Bind and Socket::Listen. Two things open a listening port without any of these in our IL. One is System.Net.Sockets.UdpClient built with a local port or endpoint: the bind happens inside the BCL. The other is System.Net.Quic.QuicListener. Add both types to ListenerTypes, and add them to ListenerCanary so the positive control covers them.
3. The IL scan uses a fixed list (Core, App, Cli). A new product project under src/ would get the package and lock scans but never the listener scan, so "any project" is not enforced. Either build ProductAssemblies from src/**/*.csproj, or keep the list and assert that it equals the set of src projects.

Checked and acceptable:
- Packages. Microsoft.Extensions.Hosting [10.0.14], CommunityToolkit.Mvvm [8.4.2] and Avalonia.Headless [12.2.1] (tests only) are all named in spec 2.17 and allowed by WA9 R6. Versions are exact pins and the lock files are committed. Hosting pulls in Configuration{,.Binder,.CommandLine,.EnvironmentVariables,.FileExtensions,.Json,.UserSecrets}, FileProviders.Physical, FileSystemGlobbing, Logging.{Configuration,Console,Debug,EventLog,EventSource} and System.Diagnostics.EventLog, all 10.0.14. Avalonia.Headless pulls in Avalonia.Fonts.Inter (test lock only). WA9 says "Transitive packages are accepted", so none of these is a violation, but they are in the App output.
- My earlier appsettings advisory is closed. AppHost uses Host.CreateEmptyApplicationBuilder, which adds no configuration sources (no DOTNET_ environment variables, no command line, no appsettings.json, no user secrets) and no logging providers. ContentRootPath is fixed to AppContext.BaseDirectory and the environment to Production. The working directory is never read.
- "Open log folder" goes through AvaloniaFolderLauncher to TopLevel.Launcher.LaunchDirectoryInfoAsync. There is no Process.Start anywhere in src/Workbench.App. It never creates the folder.
- The global exception handler uses constant LoggerMessage templates. The only variable data is the exception object, and the banner shows only the exception type name. No prompt, transcript or environment text is formatted into logs. M1 registers no logging provider, so nothing is written to disk. Redacting exception messages when the file provider arrives is WB-021's job (NFR-10, T-L2).
- The rest of NoListenerTests is sound. It scans every .csproj with its lock file (direct and transitive), the Directory.*.props/targets files, runtimeconfig for App and Cli, and assembly references and metadata. It has positive controls, and Lambert's PR body shows it failing on a real TcpListener.
- Lambert's Q3: Avalonia.DesignerSupport.dll (BsonTcpTransport, HtmlTransport SimpleWebSocketHttpServer, TcpListener) and Avalonia.Remote.Protocol.dll are acceptable for M1. They run only through RemoteDesignerEntryPoint, which the IDE's separate Avalonia.Designer.HostApp starts. Our Main never calls it. Avalonia.Controls references Remote.Protocol only for RemoteServer/RemoteWidget, which take a transport someone else supplies and open no socket themselves.

Advisories (not required by the issue, the spec or a decision):
- WB-090 (Brett, Ripley): strip Avalonia.DesignerSupport.dll, and Avalonia.Remote.Protocol.dll if nothing else needs it, from release output. Add a publish-output check that fails if they are present or if any shipped assembly contains TcpListener or HttpListener outside an allow-list. This turns "only the previewer uses it" into something tested.
- Add a test that the built IHost has no IConfiguration sources other than the in-memory host settings, and no ILoggerProvider in production. That stops anyone from quietly switching back to CreateApplicationBuilder.
- Avalonia.Fonts.Inter is in the test lock only, through Avalonia.Headless. It is acceptable under WA9's transitive rule. The PR body's "not used" is true only for direct references.

#### 3. Ripley architecture review at 437fe67: REJECT. AppHost does not apply the #135 Q1 logging ruling (ClearProviders, SetMinimumLevel(Trace)). Two small text and label changes are also required. Rulings follow on Q1 (WB-030 swaps in ILogLocation), Q2 (WB-031 adds ShowSessionDetail) and Q5 (one "Hosting" group, with a merge order).
**By:** Ripley
**References:** #139, #29, #135, #136, #131, #138, WB-029, WB-021, WB-030, WB-031, WB-033, WB-019, WB-090, G4, R6, Lambert, Kane, Bishop, Parker

Scope: architecture review of PR #139 (WB-029, issue #29, author Lambert) at head 437fe67a5c88ee480d6bf845f1d8eb60c8223e54. I checked it against the M1 design review (WB-029 files, G4, the hot-file rule, R6), my #135 ruling Q1 and my #136 review. Kane (tests, headless) and Bishop (the no-listener test and the designer transport) review separately. CI is green on all three operating systems, and SonarCloud passes.

VERDICT: REJECT. Three changes are required.

R1. AppHost does not follow the #135 Q1 ruling (team decision, 2026-12-13). That ruling says: "WB-029 (Composition/AppHost.cs) and WB-028 (CliServices.cs) each call ClearProviders and then SetMinimumLevel(LogLevel.Trace)".
- AppHost.Build calls only services.AddLogging().
- AddLogging registers a default minimum level of Information. Once WB-021's provider is wired, Debug and Trace from its LogLevelSwitch would be filtered before they reach it, so the log level setting would be dead below Information.
- CreateEmptyApplicationBuilder adds no providers, so ClearProviders does nothing today. It is still required, so that nothing added later sits beside the file provider.
- Add builder.Logging.ClearProviders().SetMinimumLevel(LogLevel.Trace) in AppHost.Build.
- The composition test from Q1 (set the switch to Trace, log at Trace, assert that the entry reaches the file) stays with WB-030. It is not required here, because WB-021's provider is not in the App yet.

R2. Two comments give the swap to the wrong issue. The AppHost remarks ("WB-021 replaces the ILogFolderSource line and adds its file logger") and the ILogFolderSource remarks ("Wiring WB-021 replaces that one registration") contradict the Q1 ruling below. AddWorkbenchFileLogging is internal to Core and is reached only through WB-027's AddWorkbenchCore, which WB-030 wires into AppHost. Both comments should name WB-030.

R3. Use the "Hosting" ItemGroup label. Move Microsoft.Extensions.Hosting [10.0.14] from the new "App hosting" ItemGroup into an ItemGroup labelled "Hosting".
- Spec 2.17's Hosting row covers it, and my #136 review accepted "Hosting" as the label for the M.E.* pins.
- Two groups for the same 2.17 row would split one hot-file area.
- If #136 is already on main when you rebase, add the line to its group. If not, create the group with that label, and #136 adds its lines to it when it rebases.

Passed:
- Composition and namespaces match the design review: Workbench.App.Composition (AppHost), .Services, .ViewModels, .Views, .Platform. MainWindow has moved to Views/.
  - AppHost uses CreateEmptyApplicationBuilder, so no environment, command line or appsettings changes behaviour. ValidateOnBuild and ValidateScopes are on. Screens are registered one line each, and the hot-file note is present.
  - Extra files are accepted additions: AppPage, MainWindowHolder, IFolderLauncher/AvaloniaFolderLauncher, GlobalExceptionHandler, ShutdownCoordinator, PageViewModel.
  - App internals are visible to Workbench.Tests only.
- Shutdown follows the design review: cancel the first ShutdownRequested, await StopAsync and then DisposeAsync, with no sync-over-async. Routing SIGTERM and ApplicationStopping into the same path is a correct addition.
- Global handlers cover the UI thread, TaskScheduler and AppDomain, and ErrorSurface shows only the exception type. Views are found through compile-time DataTemplates, not a locator.
- The G4 seam: LogFolderOpener uses TopLevel.Launcher.LaunchDirectoryInfoAsync, has no Process.Start and never creates the folder. Using an App-internal ILogFolderSource with NoLogFolderSource until WB-021 is reachable is the right call, rather than creating Parker's file. Accepted as temporary (Q1).
- INavigator holds the pages only (Current, CurrentChanged, Show(AppPage)). It cannot add ShowSessionDetail(SessionId) until WB-019 is on main. Accepted (Q2).
- Packages (WA9, R6): CommunityToolkit.Mvvm [8.4.2], Microsoft.Extensions.Hosting [10.0.14] (matching #135 and #136, so no NU1605), and Avalonia.Headless [12.2.1] in tests only. All are named in 2.17. Avalonia.Headless.XUnit and Avalonia.Fonts.Inter are left out. M.E.Hosting's transitive Configuration and Logging.* packages are accepted under R6, and none of their providers is registered.
- NoListenerTests matches the design review's scope (lock files, Sdk.Web, runtimeconfig, assembly references, an IL scan of Core, App and Cli), with positive controls. The PR shows it failing when a TcpListener is added.

Rulings on Lambert's questions:
- Q1, the ILogLocation swap: delete the seam and use ILogLocation directly. Owner: Lambert, in WB-030, in the same PR that wires AddWorkbenchCore into AppHost. That is the first point where ILogLocation is in the App's container, because AddWorkbenchFileLogging stays internal under the #135 ruling. Nobody adds InternalsVisibleTo for App.
  - In that PR: remove ILogFolderSource and NoLogFolderSource, and make LogFolderOpener take ILogLocation (public once #135's revision lands). The tests use a fake ILogLocation.
  - The same PR adds the Q1 Trace composition test.
  - It is not done in #139, even if #135 merges first, because the registration is not reachable from the App before WB-030.
- Q2, ShowSessionDetail(SessionId): WB-031 adds it. WB-031 is the caller ("selecting a row calls INavigator.ShowSessionDetail"), and it is on the critical path.
  - WB-031 adds the member to INavigator and to Navigator, recording the selected SessionId and a detail page state.
  - WB-033 supplies the SessionDetailView DataTemplate and view model that render it, and adds one line in AppHost.
  - If WB-033 starts before WB-031 has pushed that member, WB-033 adds exactly that member and WB-031 rebases. The member is never written twice.
- Q5, the ItemGroup label and merge order: one "Hosting" group (R3 above). Recommended merge order:
  1. #131 (approved).
  2. #136, then #135. If #135 is fully approved first, merge it first, as in my #136 ruling.
  3. #138 after its text fix.
  4. #139 last.
  Each PR that merges later regenerates its lock files. #139 is independent of #131, #135 and #138 in code. Only the Directory.Packages.props label and the lock files overlap.

Advisories (not required):
- A1, for Bishop and WB-090: Avalonia.DesignerSupport.dll and Avalonia.Remote.Protocol.dll in the App output contain listener code (the previewer). The publish step should confirm that they are not loaded, or strip them.
- A2: Program.BuildAvaloniaApp now builds the whole host, and the designer calls it too. That is harmless today. Keep host construction free of side effects (no I/O, no session start) so the previewer stays safe.

Under the reviewer protocol, the coordinator picks who does the revision. All three changes are small.

#### 4. Kane at 437fe67: REJECT. The tests are flaky, two mutations survive, and the SEC-15 trait is missing
**By:** Kane
**References:** #139, #29, WB-029, SEC-15, NFR-06, Lambert, Ripley, Bishop, decisions/inbox/ripley-m1-design-review.md

Verdict: REJECT, PR #139 at head 437fe67a5c88ee480d6bf845f1d8eb60c8223e54.

Method: scratch worktree. Restore, Release build and `dotnet format --verify-no-changes` all ran clean. The full suite (243 tests, Live excluded) ran 30 times. Mutations were each applied, built and reverted.

Required changes:
1. FLAKY TEST. GlobalExceptionHandlerTests.ExceptionFromAViewModelCommandIsLoggedShownAndTheAppKeepsRunning failed in 2 of 30 clean runs, and again during an unrelated mutation run. The failure is: Expected "Something went wrong (InvalidOperationException)" but got "(AggregateException)". The handler's TaskScheduler.UnobservedTaskException subscription is process-wide. When another test's faulted task is finalized while the handler is installed, it overwrites the ErrorSurface message. The log assertion is already filtered by exception instance, but the banner assertion `surface.Message == DescribeForUser(failure)` is not. The test must be made deterministic. Possible fixes: inject a TaskScheduler event source, or assert the banner in a way that cannot be overwritten. Do not loosen what the test proves.
2. ViewsHaveNoLogicTests does not prove "No view contains business logic". It checks the constructor's signature but not its body, and it treats compiler-generated `<...>` members as generated code. Mutation: in SessionsView's parameterless constructor, add `Loaded += (_, _) => Tag = ...;` and `DataContext = new SessionsViewModel();`. Result: 243 out of 243 pass. Constructor lambdas and constructor statements are the most common way logic gets into code-behind. The check must look at the constructor body, for example by checking the IL call targets: only the base constructor and InitializeComponent. The positive control must cover that case.
3. The no-listener scan misses UDP listening. Mutation: `new System.Net.Sockets.UdpClient(41234)` in Workbench.App (AppHost). ProductAssemblyOpensNoListeningSocket still passed. SEC-15 says "does not listen on any network port", and UdpClient(port) binds one without referencing Socket::Bind in our assembly. Add UdpClient constructors that bind a local port (or UdpClient in general), plus System.Net.Quic.QuicListener, to the scan and to the canary.
4. The global handler's subscriptions and the production install are untested. Each of these mutations left all 243 tests passing: removing `TaskScheduler.UnobservedTaskException +=` from Install(); removing `AppDomain.CurrentDomain.UnhandledException +=`; and removing `GlobalExceptionHandler.Install()` from App.OnFrameworkInitializationCompleted. The tests call the handlers directly or call Install themselves. The design review requires all three handlers. At least one test must go through the real subscription for TaskScheduler and AppDomain, for example by Install, then raising the event, then checking the log. The startup install must also be covered, for example by moving the startup wiring into a testable method that the App calls.
5. The SEC-15 test lacks `[Trait("Security", "SEC-15")]`. docs/security/checklist.md says every security test carries that trait. Renaming the test from Sec15_NoListenerOrWebServerReference is allowed. Leaving out the trait is not.

Checked and sound:
- Navigation ACs. The headless tests use the real composition root. Swapping the Doctor DataTemplate made 2 tests fail.
- The UI-thread exception path. Setting `e.Handled=false` made both command tests fail.
- The ShutdownCoordinator ordering. Dropping DisposeAsync made 2 tests fail.
- The NoListener positive controls work for TcpListener, HttpListener, Socket.Bind and Socket.Listen, and for packages, lock files and runtimeconfig.
- Lambert's Q4: never disposing the HeadlessUnitTestSession is acceptable. GetOrStartForAssembly is the shared per-assembly session that Avalonia's own adapters use. Its loop thread is a background thread. Across 30+ runs the process never hung, and each run took about 1.3 s. The only flake is item 1, which is about a process-wide event, not the session.
- The temporary ILogFolderSource seam is acceptable under G4. G4 asks WB-029 for the command through TopLevel.Launcher.LaunchDirectoryInfoAsync with no Process.Start, which AvaloniaFolderLauncher does. The design review runs WB-021 in parallel, and WB-021 owns ILogLocation. Lambert's Open Question 1, on who replaces the seam, still needs Ripley's answer before both PRs merge.
- INavigator.ShowSessionDetail(SessionId) is deferred because WB-019 is not on main. The same parallel-wave reasoning applies, and Ripley should confirm it.
- The macOS app-start AC is pending the PO's visual check, not a gap.

Advisory (not required):
- The SIGTERM routing in App (ApplicationStopping, posted to TryShutdown) is not covered by any test. Replacing TryShutdown with a no-op left 243 out of 243 passing. The only evidence is Lambert's manual smoke run. It is not an AC, but it would come under the item 4 refactor.
- The branch is behind main by 11b3e06 (#134, spec only). No conflict with WB-029 was seen.

#### 5. Rai re-check at 8327241: Green
**By:** Rai
**References:** PR #139, WB-029, Brett, Lambert

Rai re-checked PR #139 at head 8327241. Verdict: Green. Yellow items 1, 2, 3 and 5 from the 437fe67 review are resolved, and each has a test: the log hint is conditional, the banner has Info/Error severity using Fluent NotificationCard brushes with Polite/Assertive live settings, the tab order follows reading order, and nav items are named by their Title. Item 4 (signalling a replaced error, Count unused) is optional and still open; record it as deferred. New minor advisory: the banner text includes the full log folder path, which may contain the OS user name; it is shown locally only and needs no action. No blocking findings, no fix owner needed.

#### 6. Ripley architecture re-review at 8327241 (Brett's revision, main merged in): APPROVE (final). R1-R3 are met. The IProcessExceptionEvents seam and the ErrorSurface severity API are accepted. "Dismiss message" is accepted.
**By:** Ripley
**References:** #139, #135, #136, WB-029, WB-030, WB-021, G4, Brett, Lambert, Kane, Bishop, Rai

##### Verdict: APPROVE (PR #139, WB-029, head 8327241330a9e59a77f8110c98c85bef79781c87, revised by Brett)
CI: build-test is green on ubuntu, macOS and Windows, SonarCloud passes, and the PR is MERGEABLE/CLEAN.

###### My required changes
- R1 MET. AppHost.Build calls `builder.Logging.ClearProviders().SetMinimumLevel(LogLevel.Trace)` and cites the #135 Q1 ruling. ShellServicesTests asserts that the host registers no ILoggerProvider, that LoggerFilterOptions.MinLevel is Trace, and that a Trace entry reaches a provider.
- R2 MET. The AppHost remarks say WB-030 adds AddWorkbenchCore (WB-021's logger and ILogLocation) and replaces the ILogFolderSource seam. The ILogFolderSource remarks say WB-030 deletes the seam and NoLogFolderSource and makes LogFolderOpener take ILogLocation. WB-021 is no longer named as the one doing the swap.
- R3 MET. Microsoft.Extensions.Hosting [10.0.14] is in main's single "Hosting" ItemGroup, with a comment that only Workbench.App references it. There is no "App hosting" group. MVVM and Avalonia.Headless are in their own groups, as before. The merge commit message describes how the conflicts were resolved, and the resolved package set equals 437fe67's.

###### IProcessExceptionEvents seam: accepted
- It is internal to the App. ProcessExceptionEvents subscribes and unsubscribes the real AppDomain.UnhandledException and TaskScheduler.UnobservedTaskException, and AppHost registers it as a singleton. Coverage of the design review's three global handlers is unchanged.
- The seam separates the process-wide events from the dispatcher path, so a faulted task from another test cannot overwrite a banner (Kane's flake). This is the injected-event-source fix Kane suggested, not a weaker assertion.
- The production registration is still exercised. TestAppHost uses a recording fake only when realProcessEvents is false, and the Real... tests raise both real events through the real registration.

###### ErrorSurface severity API: accepted
- `BannerSeverity { Error, Info }`, `Report(string)` for errors, `Inform(string)` for information, and `IsInformational` for the view. Dismiss resets Message, Severity and Count.
- It stays an App-internal UI-thread ObservableObject, and GlobalExceptionHandler marshals reports onto it. LogFolderOpener uses Inform for "not set up" and "does not exist yet", and Report only when the launcher fails. That matches RAI advisory 2.
- The styling uses class selectors and theme brushes, with Assertive or Polite announcements by severity. The view keeps no logic.

###### Dismiss button name "Dismiss message": accepted
- The banner now carries information as well as errors, so "Dismiss error" would be wrong for Info messages.
- The accessible name starts with the visible label "Dismiss", which meets WCAG 2.5.3 Label in Name.
- No spec text or test pins the old name.

###### Note for WB-030 (not a required change here)
- GlobalExceptionHandler now also depends on ILogFolderSource: DescribeForUser adds "Details are in the log." only when a log folder exists (RAI advisory 1). The WB-030 swap covers both consumers, LogFolderOpener and GlobalExceptionHandler, and moves them to ILogLocation.Directory. After that, ILogFolderSource and NoLogFolderSource are deleted. The Q1 ruling is otherwise unchanged.
- Advisories A1 and A2 from my 437fe67 review still stand (the DesignerSupport and Remote.Protocol assemblies for WB-090, and keeping host construction free of side effects).

#### 7. Bishop security re-review at 8327241 (Brett's revision): APPROVE (final). All three required changes are made, and the new process-event seam leaves no exception path unlogged.
**By:** Bishop
**References:** #29, PR #139, WB-029, SEC-15, NFR-06, NFR-10, WB-021, WB-030, Brett, Lambert, Kane, Ripley

Verdict: APPROVE at 8327241330a9e59a77f8110c98c85bef79781c87. The fix commit is 30bc3ed. The rest of the range is main merged in (WB-019, WB-020, WB-012b, spec). CI passes on macOS, Ubuntu and Windows, and Sonar passes.

My required changes from 437fe67:
1. SEC-15 trait: closed. NoListenerTests has [Trait("Security","SEC-15")] at class level.
2. UdpClient and QuicListener: closed. Both are in ListenerTypes. ListenerCanary references both (new UdpClient(41234), QuicListener.IsSupported). ListenerScanFindsEveryListenerInTheCanary asserts that the found set equals ListenerTypes plus ListenerMembers exactly, so dropping either type fails the positive control.
3. ProductAssemblies: closed. The list now comes from src/**/*.csproj, excluding bin and obj. ProductAssembliesAreEveryProjectUnderSrc fails if Core, App or Cli is missing, or if a project is not at src/<name>/<name>.csproj. ProductAssemblyOpensNoListeningSocket asserts that the built dll exists, so an unbuilt new project fails instead of passing silently. The runtimeconfig check now chooses projects by OutputType rather than by a hard-coded Core.

The two areas the revision touched:
- IProcessExceptionEvents only routes subscription. All three handlers (Dispatcher, UnobservedTask, AppDomain) are unchanged. Each logs before it shows anything, and a terminating AppDomain exception logs Critical. AppHost registers the real ProcessExceptionEvents. Only TestAppHost swaps in a recorder, and RealUnobservedTaskExceptionReachesTheInstalledHandler and RealAppDomainUnhandledExceptionReachesTheInstalledHandler build the production registration and prove that the real events reach the logger. Templates are still constant LoggerMessage strings. ClearProviders is applied, so M1 writes nothing to disk. Redacting exceptions is still WB-021/WB-030 (NFR-10, T-L2), as before.
- The banner still shows only exception.GetType().Name. BannerTextNamesTheExceptionTypeButNotItsMessage asserts that the message's sentinel text is absent. The log hint is now conditional and adds no exception data.

Advisories (not required):
- My earlier WB-090 advisory still stands: strip Avalonia.DesignerSupport and Remote.Protocol from release output, and scan the shipped output.
- Rai's note: the Info banner can show the log folder path, which contains the user name. It is shown locally only.

#### 8. Kane re-review at 8327241: APPROVE (final). All five Kane required items are resolved and verified by mutation.
**By:** Kane
**References:** PR #139, WB-029, Brett, Lambert, SEC-15

Verdict: APPROVE, PR #139 at head 8327241. Brett revised it from 437fe67, and his merge of main is fine: origin/main 3547d8c is an ancestor.

Evidence (fresh scratch worktree, now removed):
- CI steps: restore passed, format --verify-no-changes passed, Release build with warnings as errors passed (0 warnings), and the full suite passed 572/572.
- Flake: the full suite (App tests included) ran 40 times in a row with 40 passes and 0 failures.
- SEC-15: `--filter-trait Security=SEC-15` selects 18 tests.

Mutations: each was applied alone and reverted, and every one was caught.
- M1 SessionsView constructor capturing lambda: ViewCodeBehindOnlyInitializesComponents(SessionsView) failed.
- M2 DoctorView constructor builds its own DataContext: caught (DoctorView).
- M3 NeedsYouView static (non-capturing) lambda: caught.
- M4 SettingsView constructor sets Tag: caught.
- M5 UdpClient(0) in Workbench.Core: ProductAssemblyOpensNoListeningSocket(Core) failed.
- M6 QuicListener in Workbench.Cli: caught (Cli).
- M6b outbound-only UdpClient in Workbench.App: caught (refused as a whole type, as documented).
- M7 Install() removed from App startup: AppStartupInstallsTheGlobalHandler failed.
- M8 production ProcessExceptionEvents stops subscribing to TaskScheduler: RealUnobservedTaskExceptionReachesTheInstalledHandler failed.
- M9 production stops subscribing to AppDomain: RealAppDomainUnhandledExceptionReachesTheInstalledHandler failed.
- M10 Install() stops calling processEvents.Subscribe: 4 tests failed.
- M11 AppHost registers a no-op IProcessExceptionEvents: both Real* tests failed. This proves the production registration wires the real events. The Real* tests build TestAppHost(realProcessEvents: true), which uses AppHost's own registration.
- M12 test hosts go back to the real events: the flake regression test AnotherTestsFaultedTaskDoesNotReplaceTheBannerUnderTest failed deterministically.
- M13 new src/ project not in the build: NoListener scans fail closed (3 failures).

Banner brushes: NotificationCardErrorBackgroundBrush, NotificationCardInformationBackgroundBrush, NotificationCardForegroundBrush and SystemControlErrorTextForegroundBrush are all in Avalonia.Themes.Fluent.dll, and SystemFillColorCriticalBackgroundBrush is not, which confirms the original bug. The test InformationAndErrorsUseDifferentBannerBrushes resolves each key through TryFindResource and asserts reference equality with the applied brush.

"Dismiss message": the AutomationProperties.Name on the Dismiss button is renamed from "Dismiss error" in MainWindow.axaml. No test asserts it. This is not blocking: it was an RAI wording advisory, not one of my required items.

Housekeeping: I removed the leftover scratch worktrees from the paused attempt (scratchpad/wt139 and $TMPDIR/kane-pr139). Both were clean. The harness worktree .claude/worktrees/agent-a87d1eb2efbbc25ca, also at 8327241, was left in place because it is harness-managed.

### 2026-12-13: PR #138 (WB-024b, #132 runtime binary integrity): six review rounds, two PO lockout rulings, final APPROVE and merged as cb9b12a ("Part of #132")
**By:** Ripley, Bishop (reviews); Coordinator (PO rulings)
**What:** PR #138 review history. Final verdict: Ripley APPROVE at cb9b12a; Bishop APPROVE at e877872 (and c106ed1); Kane approved per the PO merge record. The PO merged it as a squash at cb9b12a with the SonarCloud shell:S5332 gate still red, which he ruled a false positive. #132 stays open for the runtime-folder move; #138 says "Part of #132". Revisers in order: Brett (author), Parker (96da4f5), Kane (c106ed1), Lambert (e877872), Bishop under PO override (25f86ed onward).
**References:** PR #138, #132, #24, #90, #135, #136, #139, #140, #143, #144, #145, #149, #151, WB-024b, WB-024, WB-090, WB-027, ADR-0004, S1, R1, R6, SEC-02, Brett, Parker, Kane, Lambert, Bishop, Ripley
**Why:** Entries in order:

#### 1. Ripley architecture review at b42bc8d: REJECT. One change is required: two committed texts still say no project references the SDK and that WB-024 adds it. Rulings follow on NETSDK1152, the 275 MB copies and coordination with #24.
**By:** Ripley
**References:** #138, #132, #24, #90, #135, #136, #139, WB-024b, WB-024, WB-090, ADR-0004, S1, R1, R6, Brett, Bishop, Parker, Kane

Scope: architecture, CI, packaging and dependency review of PR #138 (WB-024b, issue #132, author Brett) at head b42bc8de37c80d95783c8e68b9fe49c642f0a818. I checked it against #132, ADR-0004 (requirements 1 to 6), the M1 design review (R1, R6, the hot-file rule) and PO ruling S1. Bishop owns the security review of the targets and the build tests. All 7 checks are green: build-test and runtime-integrity on all three operating systems, plus SonarCloud.

VERDICT: REJECT. One change is required.

Required change: this PR adds the PackageReference, but two committed texts still say no project references the SDK and that WB-024 adds it. S1 says whichever of #24 and #132 merges first adds it. Once this PR merges, both texts are false.
- Directory.Packages.props:23: "No project references these yet: WB-024 adds both PackageReferences to Workbench.Core."
- docs/adr/0004-agent-runtime.md:41, the "Pinned where" row: "No project references them yet; WB-024 (#24) adds the PackageReference to Workbench.Core and commits the lock-file change ... the SDK pin takes effect only when WB-024 references GitHub.Copilot.SDK directly ... WB-024 does that".
Both should say that WB-024b (#132) added Squad.Agents.AI and GitHub.Copilot.SDK directly to Workbench.Core. The ADR row should keep the explanation of the direct pin. The PR already edits ADR-0004 to record this work, so leaving its own pinning row wrong is a gap against ADR-0004 and S1. Updating a comment in Directory.Packages.props that this change makes false does not break the hot-file rule.

Everything else passes architecture review:
- Binary source: a pre-fetched archive with committed SHA-256 hashes, used for developer, CI and release builds. The SdkDownload source stays selectable, and both sources run every build test. This meets the #132 decision task, and ADR-0004 records the choice and the reason in "Decision for development and CI builds (WB-024b)". The "Runtime binary source: open item" section names #132 as owner. The heading anchors that issues link to are kept.
- Requirement 4: not using the release exception is the strictest form of it. CopilotCliBinaryPath is refused from every source, and the full manifest check runs on every build. Accepted.
- Structure: a root Directory.Build.targets with one import; build/copilot-runtime/ holding the targets, inline RoslynCodeTaskFactory tasks (no new package), archives.sha256 and the per-RID manifests. Directory.Build.props pins the import properties and fails with WBRT009 if they were overridden. This is self-contained, adds no NuGet dependency under WA9, and touches no product code.
- CI: the new runtime-integrity job runs on 3 operating systems. Actions are pinned by SHA, with persist-credentials: false. Both jobs cache .cache/copilot-runtime keyed on archives.sha256, and the archive is re-verified after restore. No workflow sets COPILOT_* or Copilot*, and a script scan with a positive control enforces that. .cache/ is already ignored through the existing *.[Cc]ache rule in .gitignore.
- Dependencies: Squad.Agents.AI [2.0.0] and GitHub.Copilot.SDK [1.0.29] are both direct in Workbench.Core.csproj, as ADR-0004 requires.
  - The transitive M.E.* packages resolve to 10.0.14, which matches the #135 and #136 pins (R1, no NU1605). Caching.Abstractions and System.Numerics.Tensors resolve to 10.0.13, and M.E.AI to 10.11.0.
  - M.E.Configuration.Abstractions arrives transitively, which R6 accepts.
  - The existing NFR-08 guard (prefixes GitHub.Copilot and Squad.Agents) still passes.

Rulings:
1. NETSDK1152 on `dotnet publish` is deferred to WB-090: ACCEPTED. #132 covers development and CI builds (M1 to M5), and publish belongs to WB-090 (M6). No workflow and no M1 to M5 issue publishes; the WB-029 check and the WB-034 demo use dotnet run. The failure comes from the PackageReference through the bridge, not from these targets, and the ADR now records it. Follow-up for the coordinator: comment on #90 so that it is tracked in the issue, and not only in the ADR, before WB-090 starts. This needs no change to this PR.
2. About 275 MB of runtime in every referencing project: ACCEPTED for M1 to M5. #132 itself expects the runtime in the output of each referencing project ("Workbench.Core and every referencing project"), and the output check is built for that. It has the same root cause as NETSDK1152: Microsoft.Agents.AI.GitHub.Copilot's buildTransitive bridge. Any fix narrows where the runtime lands, for example ExcludeAssets or PrivateAssets on buildTransitive, or making Core the only copy. That fix would change which bin/ folders the output check must cover, so it is WB-090's to design, together with NETSDK1152. It does not belong in this PR or in #24. In the meantime, CI disk and time are fine (green, with the cache).
3. The two places that say no project references the SDK: REQUIRED change, as described above.
4. Coordination with Parker's #24: ACCEPTED as described in the PR, which follows S1. #138 adds both PackageReferences and the lock files. #24, which has no PR yet, rebases onto it and does not add them again, keeping GitHub.Copilot.SDK as a direct reference. #24 still owns, per the design review:
   - extending the NFR-08 guard to Microsoft.Agents.* and Microsoft.Extensions.AI*, which become reachable from Core once this merges;
   - the GHCP001 suppression scoped to Runtime/Copilot.
   Requirement 2 is met on the build side, so #24 needs no launch-time manifest check; one would be an addition.

Advisories (none of these is required by #132, the spec or a team decision):
- A1. Between this merge and #24, Core can compile Microsoft.Agents.* or Microsoft.Extensions.AI* outside Runtime/Copilot without the guard noticing. Nothing in flight does this. #24 should land the guard extension early, or Kane can add it as a guard-only change.
- A2. The spikes inherit the root Directory.Build.targets. The Spike A documents that tell you to build with -p:CopilotSkipCliDownload=true now describe a refused build. They are historical, so leave them, or add a one-line note if Spike A is ever re-run.
- A3. Every merge after this one that regenerates the Core, App, Cli or Tests lock files (#135, #136, #139) has a trivial rebase. Regenerate the lock files; do not hand-merge them.
- A4, for me (spec follow-up): the WB-090 spec block still says the refusals are "inherited from WB-024's build targets". That goes in the next spec-change PR, not in this one.

Under the reviewer protocol, the coordinator picks who does the revision. The fix is text only, in two files.

#### 2. Bishop security review at b42bc8de: REJECT, because an unrecorded environment-only route skips every runtime check
**By:** Bishop
**References:** #132, PR #138, ADR-0004, SEC-02, Brett, WB-090, #24

Verdict: REJECT at b42bc8de37c80d95783c8e68b9fe49c642f0a818 (Brett).

BLOCKING 1: an environment-only bypass, reproduced. Requirement 3 of ADR-0004 is about inputs from the environment. With only environment variables set:
  ImportDirectoryBuildProps=false ImportDirectoryBuildTargets=false TargetFramework=net10.0 ImplicitUsings=enable Nullable=enable LangVersion=latest CopilotCliBinaryPath=<fake script>
`dotnet build src/Workbench.Core -c Release` reports "Build succeeded", and bin/Release/net10.0/runtimes/osx-arm64/native/copilot is the fake script. No WBRT error appears. Directory.Build.props is never imported, so its pin of ImportDirectoryBuildTargets and the WBRT009 guard never run, and the environment value then turns off Directory.Build.targets. The PR and the props comment say the environment "cannot switch that import off". The bypass list in the PR and in ADR-0004 names only "global properties that switch off both". It does not name the environment. #132 requires every bypass route to be recorded, and requirement 3 requires environment inputs to be refused.

BLOCKING 2: the WBRT009 guard can be defeated, also reproduced. `-p:ImportDirectoryBuildTargets=false -p:_WorkbenchCopilotRuntimeTargetsImported=true -p:CopilotCliBinaryPath=<fake>` builds and copies the fake runtime. This works because WBRT009 trusts a property that a caller can set. Without the second property, the build fails with WBRT009 as intended. The test "global property ImportDirectoryBuildTargets=false -> WBRT009" therefore gives false assurance, and this route is not in the bypass list either.

Required:
(a) Refuse the environment route at a point that environment and global properties cannot remove, and add a CI build test with a positive control for it. Examples: a guard that the project files themselves carry or import, or a guard that checks ImportDirectoryBuildProps, ImportDirectoryBuildTargets and DirectoryBuildPropsPath directly instead of a marker property.
(b) Make WBRT009 independent of any property a caller can set, and test it with the marker property set.
(c) Correct the bypass list and the props comment in the PR and in ADR-0004 for any route that remains.

Verified sound:
- archives.sha256 matches the 8 archive lines of SHA256SUMS.txt in the github/copilot-cli v1.0.107 release (non-prerelease, published 2026-11-06 by the release bot) byte for byte. The fetch URL is fixed and built only from the pinned version. A cached archive that does not match is an error and is not replaced. A download is hashed before it is moved into place.
- The archive is hash-checked before the tar extraction. The manifests list 102, 97 and 86 files. .copilot-runtime-assets is compared as a set of lines. .copilot-explicit-cli is unlisted and fails as an extra file.
- Name refusals ignore case, and only names are logged, never values. A failed WorkbenchCheckCopilotBuildInputs task stops the target before WBRT005 could echo a version that came from the environment. The CopilotCliVersion pin, the refusal of IntermediateOutputPath and BaseIntermediateOutputPath from the environment, the refusal of CopilotCliBinaryPath from every source, and the refusal of _CopilotCliBinaryPath are all in place. Requirement 4 is met in its strictest form, which is acceptable.
- The before-copy check runs after _DownloadCopilotCli with BeforeTargets on both copy targets, and fails on a skipped copy. The output check lists the directory itself. Other native files of a package are accepted only when they equal the package file byte for byte, and a package file at a path the manifest lists is a conflict.
- The inline task code is clean for supply-chain purposes. It uses only BCL HttpClient, SHA256 and File IO, launches no process, reads no environment values and logs no environment values. Tar is the only Exec, and it extracts an archive whose hash was already verified.
- CI: workflow permissions are contents: read. checkout runs with persist-credentials false. actions/cache 55cc8345 is v6.1.0, the latest release. A restored cache is re-verified. Run 49112878518 at this head passed all 6 jobs, and runtime-integrity reports 120 passed on each of the three systems.
- Packages: the lock file contentHash values for GitHub.Copilot.SDK 1.0.29, Squad.Agents.AI 2.0.0 and Microsoft.Agents.AI.GitHub.Copilot 1.28.0 match the local package cache. The .nupkg files in that cache match the nuget.org flatcontainer downloads (sha512). Exact [x] pins are in Directory.Packages.props.

Brett's findings:
- NETSDK1152 on publish: acceptable as left to WB-090. Publish is M6, WB-090 owns it, and it is recorded in ADR-0004.
- SDK targets running in every referencing project: acceptable. The output check covers each project. The cost is disk and time, not security.
- Any COPILOT_* variable failing the build: acceptable. Requirement 3 requires it, and docs/dev/setup.md documents it. Developers who keep a COPILOT_GITHUB_TOKEN for live runs must build in another shell.

Advisories (not required): `tar` on Linux and macOS is resolved from PATH, which matters only if PATH is already hostile. Brett's other bypass routes (ImportAfter folders, NUGET_PACKAGES, --no-build) are recorded correctly, and the WB-090 publish check plus an optional adapter check before launch remain the right backstop.

#### 3. Ripley re-review at 96da4f5: REJECT. Ripley's earlier required change is done, but the PR conflicts with main, CI has not run on this head, and only a scan of src/ and tests/ checks the guard import.
**By:** Ripley
**References:** PR #138, #132, #24, WB-024b, ADR-0004, parker, bishop, brett

Re-review of PR #138 at 96da4f58d6bf7b67ff533fb85ca458f02a0363f2 (revised from b42bc8d by Parker; Brett is locked out). Verdict: REJECT.

Verified (my earlier required change):
- Directory.Packages.props line 23 now says "WB-024b (#132) added both PackageReferences directly to Workbench.Core".
- ADR-0004's "Pinned where" row names WB-024b (#132) as the issue that added both PackageReferences and says WB-024 (#24) does not add them again.

Accepted:
- Importing the guard from each project file is the right way to do this. An unconditional Import in the project file is the only import that no property can switch off. A custom MSBuild project SDK would still have to be named in every project file.
- The guard checks items rather than properties, which is sound.
- The WBRT017/WBRT009/WBRT018 ordering stops the build before anything is downloaded or copied.
- The ADR-0004 requirement 3 text and the list of remaining bypass routes are accurate.
- The setup.md bullet is accurate.
- Excluding spikes/ is acceptable: spikes are not in Workbench.sln and are throwaway (spec 2.19), and the ADR states the exclusion.

Required changes:
1. Rebase onto main and get green CI at the new head. GitHub reports the PR as CONFLICTING: main is 5 commits ahead and has changed docs/adr/0004-agent-runtime.md and the spec. So no build-test or runtime-integrity run exists at 96da4f5; the only check is SonarCloud. The only evidence that the tests pass is the "140 passed locally" claim. A change to the build-integrity checks needs CI green on macOS, Windows and Ubuntu at the head that will merge. After the rebase, check again that the ADR-0004 "Pinned where" row and the requirement-3 text survived the merge.
2. Make the build itself enforce the guard import, not only the scan. The guard should add an item, for example _WorkbenchCopilotRuntimeGuardImported. CopilotRuntime.targets, which every project gets through Directory.Build.targets, should then fail with a new WBRT code when that item is missing. Today a new project outside src/ or tests/ (for example tools/ or benchmarks/) that references Core gets the SDK's buildTransitive targets, so it can copy a runtime. Without the guard, setting ImportDirectoryBuildTargets=false or ImportDirectoryBuildProps=false for that project's build, together with -p:BuildProjectReferences=false, skips every check, and the scan never looks at that project. With the build check, a project that forgets the import fails its first normal build on the developer's machine. That covers Parker's note for #24: the new test projects will fail to build until they add the import.
3. Close two holes in the scan in scripts/test-copilot-runtime-integrity.sh:
   - (a) The grep -F match also passes when the import is commented out, for example <!-- <Import Project=".../CopilotRuntimeGuard.targets" /> -->. Strip XML comments or parse the XML, and add a positive control for the commented-out case.
   - (b) Scan every *.*proj file in the repository except spikes/, which is excluded by path with the reason given. Today it scans only *.csproj under src/ and tests/.

Not reviewed again here: the MSBuild behaviour that Bishop's routes depend on. Bishop's security re-review covers that.

#### 4. Bishop security re-review at 96da4f5: REJECT. My items (a) and (b) are closed. ADR-0004's claim that every remaining bypass route needs a file is false: environment variables or global properties, with no file at all, either skip the runtime entirely or swap it, and the build still passes.
**By:** Bishop
**References:** PR #138, #132, WB-024b, ADR-0004, Parker, Brett

Reviewed head 96da4f58d6bf7b67ff533fb85ca458f02a0363f2 (Parker's revision of b42bc8d) by building Workbench.Core in a scratch worktree on macOS arm64. Before each run, the obj/ runtime cache and bin/ runtimes were removed.

Closed:
- (a) Environment-only route: ImportDirectoryBuildProps=false and ImportDirectoryBuildTargets=false, with CopilotCliBinaryPath or _CopilotCliBinaryPath pointing at a fake runtime. Fails with WBRT017, WBRT009 and WBRT018. No cache and no output are created.
- (b) Global -p:ImportDirectoryBuildTargets=false with -p:_WorkbenchCopilotRuntimeTargetsImported=true and -p:CopilotCliBinaryPath. Fails with WBRT009 and WBRT018, with no side effects. Environment variables named after the marker items change nothing.
- Global ImportDirectoryBuildProps=false or DirectoryBuildPropsPath fails with WBRT017 and WBRT018. DirectoryBuildTargetsPath from the environment fails with WBRT001.
- The guard's own import cannot be redirected. -p:MSBuildThisFileDirectory fails with MSB4177 (reserved property). The environment variables MSBuildThisFileDirectory and MSBuildThisFileFullPath are ignored, and the guard still runs.
- No file in the repository redefines _WorkbenchCopilotRuntimeGuard or adds either marker item.

Reasons for REJECT (no file needed for any of these):
1. Builds that copy no runtime pass. Each of these makes the build exit 0 with no runtime in the output and no check fired:
   - ExcludeRestorePackageImports=true (environment or global)
   - ImportProjectExtensionTargets=false (environment or global)
   - NuGetPackageRoot=<empty dir> (environment)
   The SDK's build targets are never imported. _WorkbenchCopilotVerifyOutput is skipped when _CopilotPlatform is empty and the output folder does not exist yet. This breaks requirement 1 ("a build that copies nothing fails"), and none of these names is refused or listed in the ADR.
2. PreBuildEvent from the environment runs an arbitrary command inside the build. I set it to a command that overwrote the cached copilot-runtime with "fake-runtime" and rewrote that file's hash in manifests/osx-arm64.txt. The build exited 0, and bin/.../runtimes/osx-arm64/native/copilot and copilot-runtime both contained "fake-runtime". PostBuildEvent can do the same, since it also runs before the output check. Neither name is refused or listed. This one is command execution through a build input, but the ADR says no route without a file remains.
3. The ADR's list of remaining routes is inaccurate. spikes/spike-a-sdk and spikes/spike-b-events reference GitHub.Copilot.SDK, have no guard and no checks, and are files the repository contains, yet they are listed under "needs a file the repository does not contain". The --no-build route needs only an earlier output, and route 1 above can produce one.

Lower-severity observation: SDK 1.0.29's _DownloadCopilotCli has DependsOnTargets="$(_CopilotCliVersionTarget)", so a caller can choose a target that runs before its BeforeTargets:
- With the imports on, the environment variable _CopilotCliVersionTarget=NoSuchTarget failed with MSB4057 before WBRT001, so the refusal of _Copilot* names is not the first thing to run.
- With -t:_DownloadCopilotCli and the imports off, the chosen target runs before the guard.
I found no existing target that downloads or copies a runtime through this, so it is not a bypass. But "runs before _DownloadCopilotCli" means only before its body.

Not re-run: the full scripts/test-copilot-runtime-integrity.sh (reported as 140 passed). The scratch worktree has been removed.

#### 5. Ripley re-review at c106ed1 (first attempt, superseded by entry 6): REJECT. All three earlier required changes are done, but ADR-0004's "What is checked" section, which this PR adds, does not match the code. It says the scan covers only src/ and tests/, and it leaves out WBRT019 and the no-skip WBRT014. This belongs in #138, not #143.
**By:** Ripley
**References:** PR #138, #132, PR #143, PR #144, WB-024b, WB-024, ADR-0004, Kane, Bishop

**Scribe note:** Ripley's later verdict at the same head (entry 6) states that it replaces this interrupted attempt, and that on the coordinator's instruction the "What is checked" bullets belong to spec PR #143 and are not counted.

Re-review of PR #138 at head c106ed1d790c25961c78f3ffd37619d1609dab40 (Kane's revision of 96da4f5). Read-only.

Verified, my earlier required changes:
1. Rebase and green CI: merge-base with main is 3547d8c (= main), so the PR is MERGEABLE. All 7 checks pass at this head: build-test and runtime-integrity on macOS, Windows and Ubuntu, plus SonarCloud.
2. The build enforces the guard import. CopilotRuntimeGuard.targets adds the item _WorkbenchCopilotRuntimeGuardImported. CopilotRuntime.targets fails with WBRT019 in two places:
   - _WorkbenchCopilotRequireGuard, before BeforeBuild, _DownloadCopilotCli and both copy targets, for Core and for any project that references Core directly (ProjectReference);
   - _WorkbenchCopilotVerifyOutput, after Build, for a transitive reference (ReferencePath).
3. Stricter scan. Before matching, perl strips XML comments. The regex requires an Import with no Condition. The scan covers every *.*proj except spikes/, bin/, obj/ and .git/, and it has a planted-tree positive control (commented-out import, tools/ project).
Also verified: _WorkbenchCopilotVerifyOutput no longer skips. It always runs for Core and its referencers, and WBRT014 fires when runtimes/<rid>/native is missing. The ADR bypass list now puts the build environment out of scope under the PO's launch-time decision, and lists the spikes, a project missing the guard import, and --no-build. The "Pinned where" row survived the merge: it names WB-024b (#132) as the PR that added both PackageReferences and keeps the direct-pin explanation.

Required change (the only one): the ADR-0004 subsection "Decision for development and CI builds (WB-024b)", "What is checked", does not match the code at this head:
- The Requirement 3 bullet ends "The build tests check that every project file under src/ and tests/ imports the guard." That is now false: the scan covers every *.*proj outside spikes/. The bullet also leaves out WBRT019, the build-side enforcement. The bypass list mentions WBRT019, but "What is checked" should state the check itself.
- The Requirement 1 and Requirement 2 bullets do not say that the output check always runs for Workbench.Core and every project that references it, or that a missing runtime folder fails with WBRT014. That is the fix for Bishop's "a build that copies nothing passes" finding, and it is requirement 1's "a build that copies nothing fails".
- Same staleness in the code: the CopilotRuntimeGuard.targets header comment still says the script "fails if a project file under src/ or tests/ does not import it".

Why this belongs in #138 and not in spec PR #143: #143, at head 02d1d97, edits only the ADR-0004 requirements block (hunk at line 70) and the spec. The "Decision for development and CI builds" subsection does not exist on main; #138 adds it. #143 cannot correct text it does not have, and the text describes #138's own code. If #138 merges with known-false text, the ADR is wrong on main.

Not re-run: the MSBuild bypass behaviour (Bishop's security re-review) and the runtime-integrity script locally. CI ran it on all three operating systems.

Coordination note: PR #144 adds tests/Workbench.JournalWriter, which references Workbench.Core. Whichever of #138 and #144 merges second must add the guard import to that project, or WBRT019 and the scan fail. It must also regenerate its lock file.

#### 6. Ripley re-review at c106ed1: REJECT. My three earlier required changes are all met, and the "Pinned where" row survived the merge. Two defects in the checks and one in the fetch, all open at this head, still need fixing: a backslash file name can hide an extra file on macOS/Linux, nothing tests the committed archive hash (WBRT020), and a stalled download can hang the build.
**By:** Ripley
**References:** PR #138, #132, WB-024b, WB-024, ADR-0004, PR #143, PR #144, Kane, Bishop

Re-review of PR #138 at head c106ed1d790c25961c78f3ffd37619d1609dab40 (Kane's revision after merging main). Read-only. This replaces my interrupted attempt's verdict at the same head, which blocked on the ADR "What is checked" bullets. On the coordinator's instruction, those bullets now belong to spec PR #143 and are not counted here.

Verified, my earlier required changes:
1. Rebased, CI green. merge-base = origin/main 3547d8c, MERGEABLE. All 7 checks pass: build-test and runtime-integrity on macOS, Windows and Ubuntu, plus SonarCloud.
2. The build enforces the guard import. CopilotRuntimeGuard.targets adds _WorkbenchCopilotRuntimeGuardImported. CopilotRuntime.targets fails with WBRT019:
   - in _WorkbenchCopilotRequireGuard, before BeforeBuild, _DownloadCopilotCli and both copy targets, for Core and for any project with a direct ProjectReference to Core;
   - in _WorkbenchCopilotVerifyOutput, from ReferencePath, for a project that reaches Core transitively.
   Tests cover both cases with tools/Workbench.Probe and Probe2, each with a passing control.
3. Stricter scan. perl strips XML comments, and the Import must have no Condition. The scan covers every *.*proj except spikes/, bin/, obj/ and .git/. A planted-tree positive control covers a one-line and a multi-line commented-out import, a conditional import, tools/ and benchmarks/ projects, and .fsproj and .vbproj files.
Also verified:
- WBRT014: the output check always runs for Core and for every project that references it, and it fails when runtimes/<rid>/native is missing. It is tested for each import-suppression route.
- The ADR bypass list now follows the PO's launch-time decision.
- "Pinned where" row: it names WB-024b (#132) as the PR that added both PackageReferences, says WB-024 does not add them again, and keeps the direct-pin explanation.

Required changes. Each was raised by Copilot code review at this head and is unanswered. I checked each one against the code.
R1. A backslash in a file name can hide an extra file (CopilotRuntimeTasks.cs, Normalize at line 372, used at line 307):
- Normalize replaces every '\' with '/' on all platforms. On macOS and Linux, '\' is an ordinary file-name character. A file named `copilot-sdk\index.js` therefore gets the same key as `copilot-sdk/index.js`, and `actual[key] = file` overwrites one entry with the other.
- If the real file is enumerated last, the extra file can hold any content and is never seen. Requirement 1 says "fails on any extra file", and this breaks it.
- Fix: on non-Windows, normalize enumerated paths using only the platform separator, or fail on a duplicate key. Add a build-test case for it.
- The launch-time check in WB-024 must not reuse this Normalize unchanged.
R2. Nothing tests the committed archive hash:
- archives.sha256 is the one thing this design adds over the SDK's own check, and the ADR says "the build tests prove every check for both sources". Yet no test changes a cached archive or a downloaded one, so WBRT020 is never exercised.
- If both hash comparisons were deleted, the suite would still pass.
- Fix: add a cached-archive mismatch test that expects WBRT020 and checks that nothing was extracted, with a control that restores the archive.
R3. A stalled download can hang the build (CopilotRuntimeTasks.cs, about line 147):
- With HttpCompletionOption.ResponseHeadersRead, HttpClient.Timeout covers only the wait for the headers. CopyToAsync of the body has no deadline. A server that stalls after the headers hangs every build on that machine while the build holds the shared archive lock.
- Fix: pass a timeout CancellationToken to both the request and the copy, and report a cancellation as WBRT022.

Advisory, not blocking:
- WorkbenchWriteCopilotRuntimeManifest hashes whatever complete obj/ cache it finds, because _WorkbenchCopilotFillCache leaves a complete cache alone. It could therefore write a tampered cache into the manifest. CI extracts afresh from the hash-checked archive and compares against the manifest, so it would catch such a manifest. Even so, re-extract the cache before generating, or document that obj/ must be clean first.
- The CopilotRuntimeGuard.targets header comment and the last sentence of the ADR requirement-3 bullet still describe the scan as covering src/ and tests/. Both are true but understate the scope. #143 or a follow-up can correct them.

Sequencing:
- (a) Spec PR #143 at head a248344 does not touch the "Decision for development and CI builds" subsection, which only #138 adds. #143 can add the WBRT019 and WBRT014 bullets only after #138 merges and #143 rebases onto it. So #138 must merge before #143.
- (b) PR #144 adds tests/Workbench.JournalWriter, which references Core. Whichever of #138 and #144 merges second must give that project the guard import (WBRT019 and the scan require it), regenerate its lock file, and fix the JournalWriter boundary rule (see my #144 verdict).

Not re-run locally: the MSBuild bypass behaviour (Bishop) and the integrity script. CI ran the script on all three systems.

#### 7. Bishop re-review at c106ed1: APPROVE
**By:** Bishop
**References:** PR #138, WB-024b, #132, WB-024, Kane, ADR-0004

Judged against the PO decision of 2026-12-13: the WB-024 launch-time check is the authoritative control, the build checks are defence in depth, and the build environment (and anyone running commands during the build) is out of scope.

Re-ran on macOS arm64 in a fresh worktree, clean bin/ each time:
- Whole solution with -p:ExcludeRestorePackageImports=true, -p:ImportProjectExtensionTargets=false and -p:NuGetPackageRoot= : every one fails with WBRT014 in Workbench.Core (runtimes/osx-arm64/native missing).
- Core built normally, then each referencing project built alone (--no-dependencies) with each route: Cli fails with WBRT014. App and Tests fail earlier in compile (CS0103, CS5001), but the WBRT014 condition is met through ProjectReference. FakeAgent does not reference Core and builds, which is correct.
- The ADR lists all three routes accurately as out of scope for the build environment, says what still fires (WBRT014/WBRT011) and says that a project referencing neither is not checked. It also lists spikes, --no-build, Pre/PostBuildEvent, _CopilotCliVersionTarget, CustomBefore/AfterMicrosoftCommonTargets, ImportAfter and NUGET_PACKAGES.
- scripts/test-copilot-runtime-integrity.sh with INTEGRITY_SOURCES=Prefetched gave 105 passed, 0 failed. That matches 206 across both sources, since 4 checks are shared.
- WBRT019: direct references are checked before BeforeBuild, and transitive ones after Build through ReferencePath. The probe tests pass. The scan strips XML comments, rejects a Condition attribute and covers every *.*proj outside spikes/, bin/ and obj/.

Non-blocking wording, not required: CopilotRuntimeGuard.targets (lines 6 and 11), the ADR requirement 3 bullet, docs/dev/setup.md and the csproj comments still say "src/ and tests/", but the scan now covers every project outside spikes/. The ADR requirement 2 bullet says "each test project", but FakeAgent does not reference Core and is not checked. Both understate coverage; neither opens a route.

Lesson: a WBRT019 check inside CopilotRuntime.targets cannot see a guard-less project built with ImportDirectoryBuildTargets=false. That route is in the build environment (out of scope), and the repository scan covers it.

#### 8. Ripley re-review at e877872: REJECT, only because the SonarCloud quality gate regressed. R1-R3 and the obj/ test change are accepted.
**By:** Ripley
**References:** PR #138, #132, WB-024b, Lambert, ADR-0004

Verdict: REJECT. There is one blocking item. The code fixes for R1-R3 are accepted.

What changed since c106ed1 and what was checked:
- R1, accepted. Normalize, and the sorted-lines comparison, turn '\' into '/' only when Path.DirectorySeparatorChar is '\'. Duplicate keys are now refused in all three places: the before-copy check (a different source for the same target), the bin listing (any key that repeats) and the manifest writer (WBRT015, no manifest written). The bin case is tested on macOS and Ubuntu, for both sources: a planted copilot-sdk\index.js with the real content fails with WBRT011 and an 'extra:' message, and a control follows.
- The obj/ case, accepted. On Unix, MSBuild item specs turn '\' into '/', so the planted name resolves to the real copilot-sdk/index.js. Both the SDK's copy and the before-copy check see only the real file, so the planted bytes cannot be copied. The new assertions are the right contract: the build passes, the backslash file is absent from Core's and Cli's outputs, and the real file still matches the manifest hash. The bin-side check catches anything that reaches an output by another route.
- R2, accepted. A cached archive with a flipped byte gives WBRT020: nothing is extracted, and the file is left in place. A downloaded archive with a flipped byte, served from a 127.0.0.1 server through the work copy's targets, gives WBRT020: it is not kept, and no .download or .lock file is left. Controls run for both cases. These ran on all three operating systems.
- R3, accepted. One CancellationTokenSource deadline covers GetAsync and the body CopyToAsync, and the timeout catch is ordered before the generic one. The 'using var output' is disposed before finally deletes the temporary file. The lock is a FileStream opened with DeleteOnClose. The stalled-server test, with a 5 s timeout and a 90 s stall, failed the build with WBRT022 in 6-8 s on all three operating systems and left no archive, partial download or lock file.
- Wording, accepted. "Outside spikes/" is updated in the props, guard, csproj, ADR and setup.md. In the ADR, Requirement 2 now names FakeAgent as unchecked, because it does not reference Core.
- CI run 49133886309 at e877872: every build-test and runtime-integrity job is green. The integrity script reports Passed 233, Failed 0 on macOS and Ubuntu, and 223 on Windows, where the 10 backslash checks are correctly skipped for win-x64.

Blocking item:
- At e877872 the SonarCloud Code Analysis check fails: "Quality Gate failed: B Security Rating on New Code". At c106ed1 it passed. The one new finding is shell:S5332 ("clear-text protocol") at scripts/test-copilot-runtime-integrity.sh:344, the expect_fail pattern 'downloaded from http://127\.0\.0\.1'. It is a false positive: a loopback test server that serves a fixture archive. It still has to be resolved before merge. Lambert should either mark the issue as a false positive in SonarCloud with that reason, or add a scoped suppression on that line. Make no other changes. Re-review only needs to confirm that the gate is green.

#### 9. Bishop security re-review at e877872: APPROVE (final security verdict)
**By:** Bishop
**References:** PR #138, WB-024b, #132, Lambert, Ripley, ADR-0004

Verdict: APPROVE at e877872. None of the three fixes reopens a route I closed at c106ed1.

Evidence: scripts/test-copilot-runtime-integrity.sh (INTEGRITY_SOURCES=Prefetched) passed 127 of 127 on osx-arm64. That run covers the backslash bin case, the obj/ backslash case, the changed cached archive, the changed downloaded archive (127.0.0.1), the stalled download (timeout 5 s, gave up at 6 s) and the controls.

R1 backslash collision:
- Normalize now converts '\' only when Path.DirectorySeparatorChar is '\'. On Unix, copilot-sdk\index.js is its own key and is reported as extra (WBRT011).
- Cache mode refuses two different sources for one TargetPath. Output mode refuses two files that share a key. The manifest writer refuses duplicates (WBRT015).
- A Unix-only separator mismatch can only produce extra or missing entries, so it fails closed.

My own obj/ probes (both fail closed):
- `copilot-sdk\zz-new.js`, which has no real counterpart, is folded by the MSBuild glob to a file that does not exist. The SDK Copy then fails with MSB3030.
- `..\..\evil-up.js`, with a real obj/.../copilot-cli/evil-up.js beside it, is folded to a path outside the cache. The check before copy fails with WBRT010.
- Lambert's changed obj/ case is acceptable: the folded name only yields the real file, and the output check sees any backslash-named file that reaches bin/.

R2 archive hash: both the cached and the downloaded archive are compared with archives.sha256 before anything is extracted (WBRT020). The mutation cases and their controls pass.

R3 download deadline and partial archives:
- One CancellationTokenSource covers GetAsync and CopyToAsync of the body. The timeout fails with WBRT022, and the `using` releases the lock.
- The download goes to `<archive>.<guid>.download`, and `finally` deletes it. ArchivePath is written only by File.Move after the SHA-256 matches. Every later build hashes a cached archive again before using it.
- A timeout therefore can never leave a file that a later build would trust. The test confirms that no archive, .download file or .lock is left behind.
- `_WorkbenchCopilotDownloadTimeoutSeconds` falls under the refused `_WorkbenchCopilot` prefix, so neither the environment nor a global property can change it.

#### 10. PO: pin CI to exact SDK 10.0.405; Bishop revises #145 and #138; PO marks SonarCloud FP; open safe-file chore (M1, go:yes) and WB-027 spec change
**By:** Coordinator
**References:** PR #145, PR #138, #140, #132, WB-027, Bishop, Ripley

On 2026-12-13 the Product Owner (Chris Woodruff) made five decisions:

1. **Exact SDK pin.** global.json moves to SDK 10.0.405 with roll-forward disabled. setup.md recommends `dotnet-install --jsonfile global.json` and names the SDK builds the analyzer guard accepts. Adopting a new SDK becomes a deliberate PR that adds its pins. This changes the SDK pin in spec 2.17, so Ripley drafts the spec change for PO approval.
2. **Revisions of #145 and #138.** Every implementer is locked out of both, so Bishop revises both. Ripley re-reviews them, because Bishop cannot review his own revision.
3. **SonarCloud on #138.** The PO will mark shell:S5332 at scripts/test-copilot-runtime-integrity.sh:344 as a false positive in SonarCloud. It is a loopback test server. No code change.
4. **Safe-file chore.** A new chore issue opens in M1 with go:yes:
   - Owner: core. Reviewers: Ripley and Bishop.
   - Scope: move RegularFile out of SquadContext into a shared namespace, add a share-mode parameter, and use it for journal and process-record reads.
5. **WB-027 spec change.** Ripley drafts it:
   - Task: write the process record once the runtime reports its processes, update it as they change, and clear it only after WB-026's stop confirms every recorded process is gone. This covers stop, stop-all and shutdown.
   - Acceptance criterion: with the fake runtime, the record exists while a session runs and is gone after a clean stop and after shutdown.

#### 11. Ripley at 25f86ed: REJECT. It says "Closes #132" but does not meet #132's runtime-folder task and AC
**By:** Ripley
**References:** PR #138, #132, WB-024b, #24, WB-024, #143, ADR-0004, bishop, brett

Verdict: REJECT at 25f86ed4d1bd51a83085a3aa5ab85d77f357ed6e (the SonarCloud S5332 gate is not counted).

What is fine:
- origin/main (ab978b7) is an ancestor, and the PR reports mergeable.
- build-test and runtime-integrity are green on all three OSes. The integrity script reports Passed 233 / Failed 0 on macOS and Ubuntu, and 223 / 0 on Windows (the backslash-name cases are macOS and Linux only). Bishop's "233" is right for macOS and Linux.
- The JournalWriter guard import is present.
- Every .csproj outside spikes/ imports the guard (App, Cli, Core, FakeAgent, JournalWriter, Tests).
- The ADR "Pinned where" row and the #143 rows were merged correctly. The "may add one later" sentence is gone.
- The integrity work itself is still approved on the substance of my R1 to R3.

Blocking: the runtime-folder move. The WB-024b block on main (PO decision 2026-12-13) has a task ("place the runtime in a folder used only by the runtime ... if the spike shows the SDK cannot, stop and ask the Product Owner on this issue") and an AC ("a clean build of Workbench.Core and Workbench.App on each CI system places the runtime in its own folder, which holds only the files in the manifest"). This PR does neither, yet its body says "Closes #132". Merging it would close #132 with an unmet AC and leave the move with no owner.

WB-024's spike found that the SDK cannot launch the runtime from another folder. That is exactly the "stop and ask the Product Owner" branch, and Brett's RID-specific build spike is the open follow-up.

My architectural answer: #138 can merge before the move. The build checks are defence in depth, the launch-time check in WB-024 is authoritative, and the move is blocked on a spike, so holding hardened checks behind it gains nothing. But #138 must not close #132 or claim the move is done.

Required changes. Any of these may be done by someone other than the locked-out implementers:
1. Change "Closes #132" to "Part of #132" (or "Refs"), so #132 stays open for the folder task and AC. This keeps the ordering rule (#24's spike, then #132, then #24 merges) without a spec change.
2. In ADR-0004's "Decision for development and CI builds (WB-024b)" section, add one sentence. It should say the runtime-folder move is still open under #132: the WB-024 spike found the SDK cannot start the runtime from another folder, Brett is spiking a RID-specific build, and the PO has been asked per the WB-024b stop rule. It should also say that the allowance for "native files that another package places in the same folder" is interim until that move. As written, a reader takes the section as complete.
3. In the ADR requirement 2 bullet, fix the referencing-project list "(App, Cli and Workbench.Tests ...)" to include Workbench.JournalWriter, which now references Core.
4. Post the WB-024 spike result and the stop-and-ask on #132 for the PO. That is a process step, not a code change, but it must happen before or with the merge.

If the PO would rather move the folder work to a new issue, that needs a spec-change PR to the WB-024b block (the task, the AC and the "Blocks" line). Then #138 could keep "Closes #132". Until that spec change merges, option 1 is the only consistent path.

#### 12. PO override: Bishop revises #145 and #138 after Ripley's REJECT deadlock; #132 keeps the runtime-folder move (#138 says 'Part of #132')
**By:** Coordinator
**References:** PR #145, PR #138, #132, #140

On 2026-12-13 the Product Owner, Chris Woodruff, resolved the lockout deadlock on PR #145 (WB-012c) and PR #138 (WB-024b).

After Ripley rejected the revisions at f4c52b9 and 25f86ed, no eligible successor remained. The PO chose to override and let Bishop revise both PRs. Ripley re-reviews them.

The PO also ruled on scope. The runtime-folder move stays under #132, with no spec change. PR #138 changes "Closes #132" to "Part of #132", and #132 stays open until the move lands after Brett's RID spike.

The lockout override is recorded in the `squad lockout` CLI with authority `user`.

#### 13. Ripley re-review at cb9b12a: APPROVE (final). All four required changes from 25f86ed are done, and the "Still open" ADR paragraph is accurate enough until the move PR rewrites it
**By:** Ripley
**References:** PR #138, #132, PR #151, PR #149, WB-024b, ADR-0004, bishop, brett

Verdict: APPROVE at cb9b12a906ae53c66829011b8824857382f8aa54. The SonarCloud S5332 gate is the PO's to clear and is not counted here.

Checked against my four required changes from 25f86ed:
1. Done. The body opens with "Part of #132" and says #132 stays open for the folder task and AC. The only keyword match in the body is "Part of #132", and closingIssuesReferences is empty.
2. Done. ADR-0004 has the paragraph "Still open under WB-024b: the runtime-only folder". It gives the WB-024 spike result (draft PR #149), the stop-and-ask, the PO ruling, and that the native-file allowance is temporary. The Requirement 2 bullet now says the allowance is interim until the move.
3. Done. Requirement 2 lists App, Cli, Workbench.Tests and Workbench.JournalWriter.
4. Done. #132 has the spike result and PO ruling comment (2026-12-13T19:20Z), and the issue is OPEN.
- The diff from 25f86ed is only docs/adr/0004-agent-runtime.md (+3 -1), so the integrity work I accepted at R1-R3 is unchanged. CI run 49152443282: build-test and runtime-integrity are green on macOS, Ubuntu and Windows. The PR is MERGEABLE and one commit behind main (67ccb42, #148, Core file-open refactor), which does not touch build/ or the ADR.

Is the ADR paragraph misleading given the newer facts? No, for now:
- "That spike is in progress" is still literally true. PR #151 is open; I rejected it at 09d9658 for doc changes. Its "yes" for App/Cli is not yet merged or ruled into the spec. The paragraph claims nothing the spike contradicts: it says the move is open and the allowance is temporary, and both still hold.
- It says "a RID-specific Workbench.App build", while the spike covers App and Cli. That is imprecise but harmless, because the paragraph describes the PO's ruling as asked.
- The Requirement 1 bullet lists manifests for osx-arm64, win-x64 and linux-x64, and says "Other RIDs fail until a manifest is committed". That is still accurate as current state after the PO's four-RID ruling (win-arm64 added, osx-x64 dropped). The win-arm64 manifest belongs to the move PR or spec change.
- Condition for the move PR (Brett, "Closes #132"), not for #138: it must rewrite the "Still open" paragraph into the decided design. That covers the RID-specific App/Cli build, the four RIDs with win-arm64 built and manifest-checked but not run in CI, the test-project strictness outcome, and removal of the interim allowance. It must also add the win-arm64 manifest. I will cover the same ground in the spec-change PR the PO assigned me after #151 is revised.

Merge order is unchanged: #138, then the WB-024b move PR, then #24.

#### 14. PO: merge #138 with SonarCloud S5332 red (false positive); second override lets Bishop fix #145 wording
**By:** Coordinator
**References:** PR #138, PR #145, #132

On 2026-12-13 the Product Owner, Chris Woodruff, made two rulings.

**PR #138 (WB-024b checks).** The PO told the team to merge it now, although the SonarCloud S5332 gate is still red. He had already ruled that this finding is a false positive. The PR is merged as a squash at cb9b12a. Ripley, Bishop and Kane had all approved it, and build-test and runtime-integrity were green on all three OSes. Issue #132 stays open for the runtime-folder move.

**PR #145.** Ripley rejected the revision at c4d3be1. setup.md line 158/191 and the comments in the prerequisite scripts wrongly say that DOTNET_ROOT changes which SDKs `dotnet` sees. The PO overrode the lockout a second time. Bishop fixes the wording and Ripley re-reviews.

### 2026-12-13: PR #145 (#140, WB-012c source-generator allow-list in Core's compile-set guard): seven review rounds, two PO lockout overrides, final Ripley APPROVE at 4289a04
**By:** Ripley, Bishop (reviews); Coordinator (PO rulings, recorded in the PR #138 entry above)
**What:** PR #145 review history. Final verdict: Ripley APPROVE at 4289a04 (after Bishop's wording fix under the PO's second lockout override); Bishop's last security verdict is APPROVE at 137839c. Author Kane; revisers in order: Parker (ff0c70a), Lambert (45d8d29), Brett (137839c), then Bishop under PO overrides (f4c52b9, c4d3be1, 4289a04). The PO pinned the SDK to exactly 10.0.405 with roll-forward disabled (see PR #138 entry 10; spec PR #147). No merge is recorded in the inbox.
**References:** PR #145, #140, WB-012c, WB-012, WB-003, PR #135, PR #136, PR #138, PR #144, PR #147, PR #148, PR #150, WB-090, NFR-08, docs/dev/setup.md, Kane, Parker, Lambert, Brett, Bishop, Ripley
**Why:** Entries in order:

#### 1. Ripley at b0be2b9: REJECT. The allow-list is exact, and the checksum check now covers embedded documents. That part is stricter, as #140 asks. But the unchanged build-file suffix rule still admits a document from any generator whose hint name ends in .AssemblyInfo.cs, .GlobalUsings.g.cs or .AssemblyAttributes.cs. So #140's positive control ("a generator not on the list still fails") does not hold.
**By:** Ripley
**References:** PR #145, #140, WB-012c, WB-012, PR #135, PR #136, WB-090, Kane, Bishop

Review of PR #145 (Kane) at head b0be2b9692f7899ad91fa8c509f91f158dbaafbf. Tests only. Read-only. Judged against #140 and my rulings in the #135 Q3 and #136 Q1 reviews. CI: build-test passes on all three systems, Sonar is clean, MERGEABLE. No production code changes, as #140 requires.

Accepted:
- Allow-list: AllowedSourceGenerators is in one place and names each generator's assembly and full type name, with a comment saying where each ships. It covers exactly System.Text.RegularExpressions.Generator, System.Text.Json.SourceGeneration and Microsoft.Extensions.Logging.Generators.
- IsAllowedGeneratorDocument:
  - requires exactly obj/<Configuration>/<tfm>/<generator assembly>/<generator type>/<hint>.cs;
  - compares whole segments ordinally, so case variants fail;
  - fails near misses on either segment, file names that imitate a generator path, other depths, and bin/.
  - Generator output still gets the checksum check and the SDK-namespace scan.
- Stricter checksum check: before this PR, embedded documents skipped the SHA-256 check. Now VerifiedDocument checks embedded and on-disk text alike, and a missing or non-SHA-256 algorithm fails. That is stricter, and it is what makes #140's checksum AC true for generator output, all of which is embedded.
- Tests:
  - a synthetic case table covering all #140 ACs;
  - a real-compiler test: the test assembly runs all three generators (fixtures for STJ and LoggerMessage), and their real PDB paths, moved under Core, pass;
  - a test that changes one byte of a real PDB hash and expects the Regex generator document to fail.
- Nothing else changes meaning: bin/ is always rejected, documents outside Core still fail, and the SDK scan is unchanged.

Required change (the only one):
- In CompileSetViolations, a document under obj/ is still admitted when document.Path.EndsWith one of GeneratedBuildFileSuffixes, at any depth. An unknown generator whose hint name is, for example, "Foo.GlobalUsings.g.cs" or "Foo.AssemblyInfo.cs" therefore lands at obj/<Config>/<tfm>/<asm>/<type>/Foo.GlobalUsings.g.cs and passes. This rule predates the PR, but it is a route around the allow-list.
- #140's acceptance criteria say "a generated document from a generator not on the list still fails" and "match on whole path segments, not on a substring of the file name", so the route is in scope.
- Fix: admit a build-file suffix only directly in obj/<Configuration>/<tfm>/ (four segments), where the build writes those files. Add cases for an unknown generator whose hint name ends in each suffix, expecting "not a generated build file". The rule still means "the build's own generated files, by name"; it is only pinned to where those files are written. CoreCompilesOnlyItsOwnSourcesAndOnlyTheAdapterNamesTheSdk on the real build should show that nothing legitimate moves.

Advisory:
- The six-segment pin assumes a build with no RuntimeIdentifier. That holds today, because the guard reads the solution build. If WB-090 or WB-024b ever has the guard read a RID-specific Core build, obj/<Config>/<tfm>/<rid>/ adds a segment to both rules, and this needs revisiting then.

Merging with #144: there is no conflict. #144 uses no source generator.

#### 2. Bishop review at b0be2b9: REJECT, a package-supplied generator that spoofs an allowed name passes the guard
**By:** Bishop
**References:** PR #145, #140, WB-012c, WB-012, Kane, NFR-08

No production code changed. Only tests/Workbench.Tests/Architecture/ProjectDependencyTests.CompiledOutput.cs and SourceGeneratorFixtures.cs differ from main. Baseline: 513/513 pass. The SHA-256 check of embedded and on-disk documents is correct, and its positive controls (the tampered real PDB, near-miss segments, depth, bin/) are sound.

Rejected: the allow-list trusts the generator's assembly name and type name as they appear in the PDB document path, obj/<cfg>/<tfm>/<assembly>/<type>/<hint>.cs. Whoever writes the generator controls both names, and nothing checks which analyzer DLL produced the document.

Proof, done in a scratch worktree and then reverted: I built an analyzer with AssemblyName Microsoft.Extensions.Logging.Generators and a type Microsoft.Extensions.Logging.Generators.LoggerMessageGenerator. Its RegisterPostInitializationOutput adds a Workbench.Core class with a [ModuleInitializer], using SourceText.From(..., UTF8, SourceHashAlgorithm.Sha256). I added it to Core as an Analyzer item, which is exactly what a package's analyzers/dotnet/cs folder produces, direct or transitive. Core.dll then contained the injected type, and the full suite passed 513/513, CoreCompilesOnlyItsOwnSourcesAndOnlyTheAdapterNamesTheSdk included. With the default SHA-1 checksum the guard flags it ("no SHA-256 checksum"), but the attacker picks the algorithm. Before this PR, any generator document in obj/ was a violation, so this is a regression in detection.

Required: bind each allowed generator to its real source, not its name. For example, have the build write Core's resolved @(Analyzer) items (path, assembly identity and SHA-256 or public key token). Then assert that every analyzer assembly with an allowed name comes from the targeting pack (Microsoft.NETCore.App.Ref/<pinned>/analyzers/dotnet/cs) or the pinned Microsoft.Extensions.Logging.Abstractions 10.0.14 package, and that no other analyzer assembly in Core contains a generator. Add a positive control: a spoofed-name analyzer must fail.

Minor, not blocking alone: IsAllowedGeneratorDocument does not check that segments 1 and 2 are this build's configuration and tfm.

#### 3. Ripley re-review at ff0c70a: APPROVE. The suffix rule is fixed, generators are bound to their real analyzers, and Parker's known-generator pin is accepted. The dotnet-on-PATH dependency is fine in CI.
**By:** Ripley
**References:** PR #145, #140, WB-012c, Parker, Bishop, Kane

Verdict: APPROVE.

My item, the build-file suffix rule:
- Resolved. IsGeneratedBuildFile admits a suffix only at exactly obj/<BuildConfiguration>/<BuildTargetFramework>/<file>, where both values are read from the test assembly's output path.
- Generator documents are admitted only at exactly 6 segments under the same folder, with whole-segment ordinal matches.
- New cases cover:
  - an unknown generator whose hint ends in each suffix
  - suffix files at other depths
  - another configuration or tfm
- A generator hint that contains a subfolder (7 segments) fails closed.

Bishop's items:
- **Analyzer source.** Analyzers are read from Core's real compiler command line: `dotnet msbuild -t:Compile` with SkipCompilerExecution and ProvideCommandLineArgs, reading the CscCommandLineArgs /analyzer: entries.
- **Identity checks.** Identity comes from metadata, not the file name. A generator is detected by a type carrying Microsoft.CodeAnalysis.GeneratorAttribute, which is how Roslyn finds them.
- **Rules for every analyzer that is generator-bearing or has a known name:**
  - It must be in KnownGeneratorAnalyzers.
  - It must sit in the targeting pack's analyzers/dotnet/cs, or in its package's analyzers/dotnet/[roslyn*/]cs at the version the lock file pins as Direct [v, v].
  - It must carry the expected public key token.
- **PDB binding.** Every generator document in the PDB must name an assembly and type that a verified analyzer contains. If the real build used extra analyzers that the query did not see, their documents are unbound and the test fails, so it fails closed.
- **Positive controls.** These are built with PersistedAssemblyBuilder and cover:
  - Bishop's spoof
  - the genuine logging DLL copied elsewhere
  - an unknown generator
  - an inert spoof
  - a name-only spoof
  - a spoof in the trusted folder without the token
  - a plain analyzer that passes

  No package was added.

Parker's departure, accepted:
- The brief's rule that no other analyzer may contain a generator cannot hold. Every net10.0 compile gets ComInterface, JSImport and LibraryImport, and Options ships Options.SourceGeneration.
- Pinning them in KnownGeneratorAnalyzers is stricter than ignoring them, because they are now bound by path, pin and token.
- Their output is still not in AllowedSourceGenerators, so any document they emit fails the compile-set check as "not a generated build file".
- The rule is now: an unknown generator-bearing analyzer is a violation, and only three generators may emit. EveryAllowedSourceGeneratorHasAKnownSource ties the two lists together.
- Issue #140's AC of "one place" for the allow-list still holds: the output allow-list is single, and KnownGeneratorAnalyzers is a source-binding table.

The dotnet-on-PATH dependency, accepted:
- The test uses DOTNET_HOST_PATH when it is set, otherwise `dotnet`, from the repo root, so global.json applies.
- actions/setup-dotnet puts dotnet on PATH in every build-test job.
- A missing dotnet or a failed query fails the test with the output. It does not skip.
- CI run 49133164932: 517 total, 517 passed, 0 skipped, on Windows, macOS and Ubuntu. SonarCloud is green.
- The -t:Compile chain does not reach BeforeBuild, Build or GetCopyToOutputDirectoryItems. Those are the only hooks used by the SDK's _DownloadCopilotCli and copy targets, and by PR #138's guard and refusal targets. So the query will not trigger runtime downloads or WBRT checks after #138 merges.

Non-blocking notes, no change required:
- **Token check.** The public key token is compared, not the strong-name signature. The public key is public, so the token alone is spoofable. The real control is the path inside the lock-pinned package or targeting pack, and controlling those folders is out of scope under the build-environment threat model. The code comments claim only "token", which is accurate.
- **Merge order.** Whichever of #138 and #145 merges second should get a fresh CI run on main.

#### 4. Bishop security re-review at ff0c70a: REJECT, the analyzer check can be blinded by a target that tests SkipCompilerExecution, and the public key token can be forged
**By:** Bishop
**References:** PR #145, #140, WB-012c, Parker, Ripley, Kane

Verdict: REJECT at ff0c70a.

Closed: the analyzers/dotnet/cs route from my b0be2b9 rejection.
- Baseline at the PR head: 518 of 518 tests pass.
- My spoof (Microsoft.Extensions.Logging.Generators with LoggerMessageGenerator and a [ModuleInitializer], SHA-256 SourceText) was added as an Analyzer item at version 10.0.0.0. The SDK's analyzer conflict resolution dropped it, so it never reached the compiler.
- At version 99.0.0.0 it won conflict resolution and replaced the genuine analyzer. Core.dll contained the injected type, and CoreGeneratorsComeFromTheTargetingPackOrTheirPinnedPackage failed with "is not from Microsoft.Extensions.Logging.Abstractions".
- So a same-named analyzer at a higher version from a package in Core's graph wins, but the /analyzer: argument shows the winner's path, and the location check catches it.

Gap 1 (required): the design-time compile can be made to differ from the real compile.
- Proof, made in a scratch worktree and then removed: a target in Core with AfterTargets="ResolvePackageFileConflicts", BeforeTargets="CoreCompile" and Condition="'$(SkipCompilerExecution)' != 'true'". It removes the genuine Logging.Generators Analyzer and adds the spoof.
- Result: Core.dll contains the injected type, and all 518 tests pass.
- The query sees the genuine analyzer. The PDB document obj/Debug/net10.0/Microsoft.Extensions.Logging.Generators/...LoggerMessageGenerator/LoggerMessage.g.cs binds to it by name.
- Any of the query's markers works as the switch: SkipCompilerExecution, ProvideCommandLineArgs or NonExistentFile.
- A package can do this from build/ or buildTransitive/. GitHub.Copilot.SDK, Microsoft.Agents.AI.GitHub.Copilot and Squad.Agents.AI already ship such files, and so could any new transitive package.
- The doc says analyzer items "added by any target before the compile are included". That is false for a target that tests these properties.
- Required: the check must not depend on a separate evaluation that a target can tell apart from the real compile. Either record the real CoreCompile's analyzers (for example, ProvideCommandLineArgs in the real build and @(CscCommandLineArgs) written to obj/ after CoreCompile, then read by the test), or add a test that pins the exact set of packages in Core's project.assets.json that ship build/ or buildTransitive/ .props or .targets.
- In either case, state in the doc and the threat model that MSBuild logic from pinned packages is trusted and outside this guard.

Gap 2 (required): the public key token is only read, never verified.
- ReadAnalyzer computes the token from the public key in the metadata. I extracted the 160-byte public key from the genuine Microsoft.Extensions.Logging.Generators.dll and built the spoof with PublicSign=true and that key, without the private key. Its token reads adb9793829ddae60, the same as the genuine one.
- .NET does not validate strong-name signatures, so Roslyn loads the spoof.
- The "unsigned spoof in the trusted folder" control proves only that an unsigned assembly fails. A fake-signed spoof in the trusted folder passes.
- Both trusted roots come from properties the environment can set: NetCoreTargetingPackRoot, and NUGET_PACKAGES at restore.
- Required: pin the SHA-256 of each known analyzer (ReadAnalyzer already computes it), or remove the token as a control and document that location alone binds a generator, accepting the pack and package roots as trusted.

The four generator-bearing analyzers pinned as known (Interop ComInterface, JSImport, LibraryImport, Options.SourceGeneration) are safe as they stand:
- They are genuine, and each is bound to the targeting pack or to Microsoft.Extensions.Options, which the test requires to be a direct exact pin in Core's lock file.
- Any document they emit fails the compile-set check, because their output is not allow-listed.
- Being known only stops them being reported as unknown generators. That is fail-closed. Gap 2's token weakness applies to them too.

#### 5. Bishop security re-review at 45d8d29: REJECT. Gap 2 is closed: the hash pins are genuine and my public-signed spoof now fails. Gap 1's docs are accurate. One change is still required: genuine Microsoft bytes from the official macOS .pkg SDK fail the guard, and the pin model cannot accept them.
**By:** Bishop
**References:** PR #145, #140, WB-012c, Lambert, Ripley, Kane, Parker, docs/dev/setup.md

Verdict: REJECT at 45d8d29. Main is merged in (14e921c). CI is green on macOS, Windows and Ubuntu, and Sonar passes. With the dotnetup SDK 10.0.402, the 85 ProjectDependencyTests pass locally.

Gap 2 (token read but not verified) is closed.
- All 12 pins match the files on nuget.org. I downloaded these packages and hashed the files myself:
  - microsoft.netcore.app.ref 10.0.13 and 10.0.16, analyzers/dotnet/cs: the Regex, Json, ComInterface, JSImport and LibraryImport generators.
  - microsoft.extensions.logging.abstractions 10.0.14 and microsoft.extensions.options 10.0.14, analyzers/dotnet/roslyn4.4/cs.
- The dotnetup 10.0.13 pack and my ~/.nuget 10.0.14 packages match the pins byte for byte.
- A different file cannot satisfy a pin, short of a SHA-256 second preimage. Lookup is an exact ordinal match on (assembly, source version):
  - The source version comes from the targeting pack folder name, or from the version in the lock file.
  - An unpinned version, or another roslyn*/cs variant, fails closed and prints the hash.
- End-to-end rerun of my spoof, using a scratch NUGET_PACKAGES cache:
  - The spoof is a real Roslyn generator named Microsoft.Extensions.Logging.Generators, with LoggerMessageGenerator and a [ModuleInitializer] injection.
  - It was built with PublicSign=true and the genuine 160-byte public key, so its token is adb9793829ddae60.
  - I placed it at the genuine roslyn4.4/cs path and rebuilt Core. Core.dll contained the injected type.
  - At 45d8d29, CoreGeneratorsComeFromTheTargetingPackOrTheirPinnedPackage fails with exactly one violation: "SHA-256 0f477f36... is not the one pinned for Microsoft.Extensions.Logging.Generators from Microsoft.Extensions.Logging.Abstractions 10.0.14". There is no token or location violation.
  - At ff0c70a, the same setup passes 82/82. Fail-first is confirmed.
  - A one-byte append to the genuine DLL behaves the same way.
- The PR's own public-signed controls check the StrongNameSigned flag, the genuine token, that the spoof contains a generator, and that its bytes differ. They are sound.

Gap 1 (the design-time query differs from the real compile) is accepted as documented.
- The class summary and the QueryCoreAnalyzers docs now say the following:
  - A target can tell the query apart from the real compile by SkipCompilerExecution, ProvideCommandLineArgs or NonExistentFile.
  - MSBuild logic from Core or from packages pinned in its lock file is trusted and out of scope.
- They cite the PO decisions and threat-model section 8, "a compromised build of a pinned dependency". That row exists.
- This describes the guard's limits accurately. Machine-level MSBuild imports fall under "anyone who can run commands during the build".

Fail-closed on a new SDK patch: I accept that maintenance cost. Each patch means one reviewed PR that adds hashes, which can be checked against the microsoft.netcore.app.ref nupkg.

Required change (blocking): genuine bytes from another official distribution fail, and the pin model cannot accept them.
- docs/dev/setup.md tells macOS developers to install Microsoft's .pkg for the latest 10.0 SDK, which today is 10.0.405 with pack 10.0.16.
- I ran the PR head with that SDK (/usr/local/share/dotnet, 10.0.405). Three tests fail:
  - CoreGeneratorsComeFromTheTargetingPackOrTheirPinnedPackage
  - AnalyzerCheckFlagsSpoofedGenerators
  - AnalyzerCheckFlagsPublicSignedSpoofsInTheTrustedFolders
- All five targeting-pack generators fail with a SHA-256 mismatch, for example System.Text.Json.SourceGeneration 341763e2... against the pinned b9d8062a....
- The .pkg files are genuine Microsoft builds of the same commit (10.0.16+70751fcf...) and are Authenticode-signed, but they are a different binary from the nupkg (202576 against 203048 bytes).
- The remedy the failure prints ("review sha256 and pin it") cannot work:
  - EveryPinnedAnalyzerHashIsForAKnownAnalyzer allows only one pin per (assembly, version).
  - The doc says every pack hash matches the nuget.org nupkg, so a reviewer cannot verify the .pkg hash against it.
- In practice, this pushes a developer to replace a pin, which breaks CI, or to stop trusting the guard's signal.
- Linux distribution or source-built SDKs, and probably the Windows installer or winget, are likely affected too. This is [Inferred]; I verified only macOS.
- Fix, either of these:
  - (a) Allow more than one reviewed hash per (assembly, version), each with its recorded provenance (nupkg, or the named installer), and correct the doc claim.
  - (b) Make the setup guide install the SDK with dotnet-install, whose files match the nupkg as CI's setup-dotnet does, and say that installer and distribution builds of the pack are rejected by this guard. Then confirm that the 10.0.405 .pkg case fails with a clear message.

Residual, non-blocking: analyzers with no generator are not pinned. These are the SDK NetAnalyzers and CodeStyle, and the Microsoft.Interop.SourceGeneration helper that the Interop generators load. Code in those files runs in the compiler, but writing them means writing the SDK folder or the NuGet cache, which is the out-of-scope build-time attacker. The doc already says an analyzer without a generator passes.

Read-only review. The scratch worktree, the PR ref and the scratch NuGet cache are removed.

#### 6. Bishop security re-review at 137839c: APPROVE (final security verdict). The multi-build pin gap is closed. The five macOS .pkg 10.0.16 arm64 pins are genuine, the public-signed spoof still fails, and allowing several pins does not open a way to add an unreviewed hash.
**By:** Bishop
**References:** PR #145, #140, WB-012c, Brett, Kane, Parker, Lambert

Verdict: APPROVE at 137839c62cc61be4f8535227f634f9b343ef342d. The revision is a244c88, which merges main (c7ea675), plus 137839c. 137839c changes only ProjectDependencyTests.Analyzers.cs and one doc line in CompiledOutput.cs. CI is green on macOS, Windows and Ubuntu, and Sonar passes.

Tests on the macOS .pkg SDK 10.0.405 (/usr/local/share/dotnet):
- After a full solution build, 828 of 828 pass. Brett reported 827; main was merged in.
- The three tests that failed for me at 45d8d29 now pass: CoreGeneratorsComeFromTheTargetingPackOrTheirPinnedPackage, AnalyzerCheckFlagsSpoofedGenerators and AnalyzerCheckFlagsPublicSignedSpoofsInTheTrustedFolders.
- A first plain `dotnet test` failed 3 other tests: BuiltAssemblyReferencesNoSdkAssembly for App and Cli, and BuiltAssemblyPathsPointAtThisConfiguration. After an explicit solution build they pass. This looks like build ordering, not security; it is outside this PR's change.

The new pins are genuine. I checked each of the five files myself.
- Hash: all five SHA-256 values and sizes in /usr/local/share/dotnet/packs/Microsoft.NETCore.App.Ref/10.0.16/analyzers/dotnet/cs/ match the MacOsPkgSdk10_0_405Arm64 pins exactly.
- Installer receipt: in com.microsoft.dotnet.pack.targeting.10.0.16.component.osx.arm64.bom, the size and CRC of each file match the file on disk.
- Authenticode, file digest: the SHA-256 digest I computed over each file equals the digest embedded in its signature.
- Authenticode, signature: SignedCms CheckSignature passes for each file. The chain builds .NET, then Microsoft Code Signing PCA 2024, then Microsoft Root Certificate Authority 2011. I fetched the root from microsoft.com/pki; its SHA-1 is 8F43288A...C0BCFE. Each signature carries a timestamp.
- Build commit: each file's AssemblyInformationalVersion ends in +70751fcf866e05a69b085a8d9e233b5da81aef80.
- One-byte control: a copy of the Json generator with one byte changed no longer matches its embedded Authenticode digest.
- I did not verify the strong-name signature myself; I take Brett's report for it. Authenticode with the receipt is enough on its own.
- The nuget.org 10.0.16 pins still match the downloaded microsoft.netcore.app.ref 10.0.16 nupkg. The .pkg files are a separate build: their Authenticode digests differ from the nupkg files, not only their signatures. That is why the pins have to stay per-distribution.

The public-signed spoof still fails, end to end:
- I rebuilt it: a Roslyn generator named Microsoft.Extensions.Logging.Generators that injects a [ModuleInitializer]. It is built with PublicSign and the genuine 160-byte public key, so its token is adb9793829ddae60.
- I put it at the roslyn4.4/cs path in a scratch NUGET_PACKAGES cache and rebuilt Core. Core.dll contained the injected type.
- CoreGeneratorsComeFromTheTargetingPackOrTheirPinnedPackage fails with exactly one violation: "SHA-256 1ccdc465... is not one pinned for Microsoft.Extensions.Logging.Generators from Microsoft.Extensions.Logging.Abstractions 10.0.14", followed by the review hint.
- In the same run, the genuine .pkg pack generators raised no violation.

Allowing several pins does not open a way to add an unreviewed hash:
- At run time, a file passes only when its SHA-256 equals a pin of the same (assembly, source version). A hash pinned for another version is rejected; AnalyzerCheckAcceptsEachReviewedBuildOfAVersionAndNoOther covers this with the 10.0.13 hash at 10.0.16.
- PinViolations runs in EveryPinnedAnalyzerHashIsForAKnownAnalyzer, so a bad pin set fails CI. It requires:
  - exactly one pin per (assembly, version) whose Distribution is exactly "nuget.org <package> <version>";
  - every other pin of that version to carry the same BuildCommit as the nuget.org pin;
  - no repeated hash;
  - a 40-hex commit, a size greater than 0, a distribution, and a major.minor.patch version.
- The negative controls cover each rule. A version that has only an installer pin is rejected because it has no nuget.org reference pin.
- Limit, accepted: Size and BuildCommit are declared metadata. No test compares them with the file, and none could in CI, where the .pkg file is absent. The commit rule therefore makes the provenance explicit and visible in the diff. It does not prove the provenance. Adding any hash was always a code change that needs human review. This revision keeps the nuget.org pin as the fixed reference rather than letting a new pin replace it. PinReviewHint now prints the verification steps on every failure.
- The docs name the builds that were not reviewed: x64 .pkg, the Windows installer and winget, Linux distribution packages and source-built SDKs. They fail closed with the hint, and no hash was guessed.

Residual, non-blocking (unchanged): analyzers with no generator are not pinned. These are NetAnalyzers, CodeStyle and the Microsoft.Interop.SourceGeneration helper.

Side effect of my run: running `dotnet run` with the /usr/local SDK for the first time triggered its first-run experience, which installed an ASP.NET Core HTTPS development certificate in the user's keychain without trusting it.

This was a read-only review. The scratch worktree, the PR ref, the scratch NuGet cache and the downloaded files are removed.

#### 7. Ripley final review at 137839c: REJECT. The test design, the pin model and the docs are sound, and the ACs are met. But merging it as it stands turns main red on the next .NET servicing release with no change in the repo, because CI's SDK floats. setup.md also points Windows and Intel Mac contributors at SDK builds that this guard rejects.
**By:** Ripley
**References:** PR #145, #140, WB-012c, WB-003, Kane, Bishop, Brett, Lambert

Head 137839c62cc61be4f8535227f634f9b343ef342d. Revisions since my APPROVE at ff0c70a: 45d8d29 (Lambert, SHA-256 pins), a244c88 (merge of main), 137839c (Brett, several reviewed pins per version with provenance). Compared with main, the PR changes only test files: Analyzers.cs, CompiledOutput.cs and SourceGeneratorFixtures.cs. CI is green on all 3 OSes and Sonar passes. Read-only review.

What holds:
- Test design. At run time a known analyzer passes only when its SHA-256 equals a pin for the same assembly and source version. PinViolations requires exactly one nuget.org reference pin for each version, and every other pin of that version must name the reference pin's commit. It also rejects a repeated hash and malformed fields. Each rule has a negative control.
- AnalyzerCheckAcceptsEachReviewedBuildOfAVersionAndNoOther shows that a hash pinned for 10.0.13 is rejected at 10.0.16. The tests for the public-signed spoof and for an unpinned version still pass.
- The AC tests for the compile-set allow-list from ff0c70a are unchanged.
- Docs are accurate:
  - The PO citations exist: the coordinator inbox item "runtime integrity enforced at launch time" item 3, and "PO on spec PR #143" R4.
  - Threat model section 8 has the row "A compromised build of a pinned dependency".
  - The CI log shows SDK 10.0.405 on all 3 OSes, as the remarks say.
  - On this machine (/usr/local/share/dotnet, pack 10.0.16, .pkg arm64), all five MacOsPkgSdk10_0_405Arm64 hashes and sizes match exactly. pkgutil lists the files under the named receipt.
- #140 ACs: all met. The changes are test-only, and Ripley and Bishop have reviewed (Bishop APPROVE at 137839c).

Required changes:
- R1. The SDK patch arrives on Microsoft's schedule, not through a reviewed PR.
  - global.json pins 10.0.402 with rollForward latestFeature, and ci.yml runs setup-dotnet with global-json-file. CI therefore installs the newest 10.0 SDK, which is 10.0.405 today; the run log confirms it.
  - With this PR, the next servicing release (new targeting pack 10.0.17 and SDK 10.0.406, around 2027-01-12) fails CoreGeneratorsComeFromTheTargetingPackOrTheirPinnedPackage on main and on every open PR. It stays red until a pin PR is reviewed and merged.
  - "One reviewed PR per SDK patch" is the right cost only if that PR is what brings the new SDK in.
  - Fix: pin the SDK CI uses to the version the pins cover. Either set global.json to 10.0.405 with rollForward disable, or give setup-dotnet an exact dotnet-version. A patch bump is then a single PR that moves the SDK and adds its reviewed pins.
  - Alternative: the PO explicitly accepts a red main on each servicing release as the cost. That waives R1.
  - This turns the earlier WB-003 advisory (decisions.md: "rollForward latestFeature lets CI use 10.0.405") from optional into necessary.
- R2. setup.md sends contributors to SDK builds this guard fails closed on.
  - setup.md tells Windows contributors to run `winget install Microsoft.DotNet.SDK.10`, and tells macOS contributors to install the .pkg "for the latest 10.0 SDK".
  - The PR's own remarks say winget, the Windows installer and the x64 .pkg are not reviewed and fail closed. Any newer patch fails too.
  - A contributor who follows our setup guide on Windows or an Intel Mac may see the suite fail on day one, with nothing in setup.md explaining why.
  - Fix: add a short note in setup.md, next to "Check the .NET SDK version". Name the SDK builds the analyzer guard accepts: the nupkg-matching builds from dotnet-install --jsonfile global.json or setup-dotnet, and the macOS arm64 .pkg 10.0.405. Say that any other build or patch fails with the analyzer's hash and the review steps. Recommend dotnet-install --jsonfile global.json as the route that always matches.
  - With R1's exact pin, that command installs exactly the pinned SDK.

Non-blocking:
- Size and BuildCommit are declared, not verified (Bishop accepted this).
- Pins are never retired, so the list grows by about 5 per patch, and an older reviewed pack stays acceptable. Consider pruning versions no longer reachable from global.json when R1 lands.
- Analyzers with no generator are not pinned (unchanged; out-of-scope build-time attacker).

Neither R1 nor R2 touches production code or the guard's rules. Either can be done in this PR (ci.yml or global.json, and setup.md) or, if the PO prefers, in a linked follow-up that merges first. Kane is the author. Brett owns WB-003 and global.json, so he is the natural owner for R1.

**Scribe note:** The PO then pinned the SDK to exactly 10.0.405 with roll-forward disabled and assigned the revision to Bishop (PR #138 entry 10).

#### 8. Ripley at f4c52b9: REJECT. The setup guide fails the PO's own Mac terminal
**By:** Ripley
**References:** PR #145, #140, WB-012c, #147, bishop

Verdict: REJECT at f4c52b95182ce888fbb358ea966600ff9ba2f4c9 (the SonarCloud S5332 gate is not counted).

R1 and R2 from 137839c are resolved:
- global.json pins 10.0.405 with rollForward disable and allowPrerelease false. Because rollForward is disable, CI could not have built on any other SDK, so the green build-test runs on all three OSes prove CI uses exactly 10.0.405.
- Spec 2.17 and 0.1 on main (#147) match: "10.0.405 exactly, rollForward disable, a new SDK is a deliberate PR that adds reviewed pins".
- The 10.0.13 pins are kept as the earlier pin's nuget.org set. Acceptable.
- I hashed the PO's /usr/local/share/dotnet/packs/Microsoft.NETCore.App.Ref/10.0.16 analyzers, and all five match the MacOsPkgSdk10_0_405Arm64 pins. The guide's claim that the Arm64 .pkg is accepted holds, and the PO's IDE will pass.
- The winget step is gone. The check-prerequisites OK messages are accurate.

Blocking gap: setup.md is not accurate for the PO's own terminal. I checked on this machine:
- `which -a dotnet` finds three in this order: ~/Library/Application Support/dotnetup/dotnet/dotnet, then /opt/homebrew/bin/dotnet (a symlink to /usr/local/share/dotnet), then /usr/local/share/dotnet/dotnet.
- DOTNET_ROOT is set to the dotnetup folder, which holds only 10.0.402 and 11.0.100-rc.1.
- With PR #145's global.json, `dotnet --version` fails with "A compatible .NET SDK was not found", while /usr/local/share/dotnet/dotnet --version gives 10.0.405.

The guide never says that the first `dotnet` on PATH, together with DOTNET_ROOT, sees only the SDKs in its own folder. Its recommended fix installs into ~/.dotnet and says "add the install folder to PATH", but not ahead of other dotnet folders. Following it leaves the PO's terminal broken.

The check-prerequisites failure message ("run dotnet --list-sdks") shows only 10.0.402 and 11 rc, which does not point at the cause. dotnetup is not mentioned anywhere, either as accepted or as not reviewed.

Required changes:
1. Add a subsection to setup.md on several dotnet installs. It should say: run `which -a dotnet` (or `where.exe dotnet`); only the first `dotnet` and its DOTNET_ROOT count; and either install 10.0.405 into that folder (`dotnet-install.sh --jsonfile global.json --install-dir "<that folder>"`) or put the reviewed install first on PATH and point DOTNET_ROOT at it. Name dotnetup explicitly, and say whether its 10.0.405 build has been reviewed for the analyzer pins. If not, say it is unreviewed, so a user should not install 10.0.405 through dotnetup expecting the tests to pass.
2. In both check-prerequisites scripts, make the "no SDK matches global.json" failure print the resolved dotnet path (`command -v dotnet` / `(Get-Command dotnet).Source`) and DOTNET_ROOT if it is set.

Non-blocking: none.

**Scribe note:** The PO's first lockout override (Bishop revises, Ripley re-reviews) is recorded in PR #138 entry 12.

#### 9. Ripley re-review at c4d3be1: REJECT. R1 and R2 are met, but setup.md says DOTNET_ROOT changes which SDKs dotnet sees, and it does not
**By:** Ripley
**References:** PR #145, #140, WB-012c, bishop

Verdict: REJECT at c4d3be1c2838898cb9b7b7414797e478e7086814. The SonarCloud gate passes and is not counted either way. CI run 49152336477: build-test is green on all three OSes.

What holds (checked against my R1 and R2 from f4c52b9):
- R1 is met in substance. The new subsection covers `which -a dotnet` / `where.exe`, two fixes (`--install-dir` into the winning folder, or a reviewed install first on PATH with DOTNET_ROOT to match) and the Windows system-PATH-before-user-PATH trap. dotnetup is named, its 10.0.405 is marked unreviewed, and dotnetup has been added to the list of unreviewed builds.
- I ran the worked example on the PO's Mac with c4d3be1's global.json. A zsh with the two exports plus rehash makes /usr/local/share/dotnet/dotnet the first dotnet, and `dotnet --version` prints 10.0.405. /opt/homebrew/bin/dotnet with DOTNET_ROOT unset also gives 10.0.405, so the `dotnetup env set none` route holds. ~/.zshrc has the `# dotnetup: end` marker the guide names. `dotnetup env show` reports `dotnet access shell`, which matches the guide's description.
- R2 is met. Both scripts print the dotnet they ran, DOTNET_ROOT (or "not set") and a pointer to the section, only in the no-matching-SDK branch. Pass/fail logic and $Missing are unchanged. NFR-10 covers logs, and the header comment states the exception, so this is fine.
- The .ps1 not being run is acceptable. The change is additive and only in the failure branch. CommandInfo.Source exists in PS 5.0+. Under StrictMode 2.0 both the null check on $dotnetCmd and an unset $env:DOTNET_ROOT are safe. Whoever next has pwsh or a Windows box (M5 carry) should run it once.
- The PR is one commit behind main (67ccb42, #148). No files overlap.

Blocking item (a factual error, which I verified on this machine):
setup.md line 158 says the first dotnet on PATH "uses only the SDKs in its own install folder, or in `DOTNET_ROOT` when that is set". That is false. The dotnet muxer resolves SDKs from its own folder and ignores DOTNET_ROOT:
- /usr/local/share/dotnet/dotnet with DOTNET_ROOT set to the dotnetup folder still prints 10.0.405 under the PR's global.json.
- dotnetup's dotnet with DOTNET_ROOT=/usr/local/share/dotnet still fails.
DOTNET_ROOT matters for apphosts, such as the MTP test host and app executables, which use it to find the runtime. That is the real reason to set it to the same folder. The script comments repeat the error: "only its folder (or DOTNET_ROOT) counts". A reader with this model may set only DOTNET_ROOT and stay broken. My own R1 wording ("only the first dotnet and its DOTNET_ROOT count") seeded this, so the fault is partly mine.

Required changes. Anyone may make them; they are wording only:
1. setup.md line 158: replace "uses only the SDKs in its own install folder, or in `DOTNET_ROOT` when that is set" with "uses only the SDKs in its own install folder; `DOTNET_ROOT` does not change that. `DOTNET_ROOT` tells the test host and other .NET executables which runtime folder to use, so set it to the same folder as the `dotnet` that wins."
2. setup.md line 191 (macOS example): say the cause is that dotnetup's `dotnet` comes first on PATH and its folder has 10.0.402 and an 11.0 RC but not 10.0.405. Keep the DOTNET_ROOT mention as a second thing to fix, not as the cause.
3. In both check-prerequisites scripts, change the comment "only its folder (or DOTNET_ROOT) counts" to "only its folder counts; DOTNET_ROOT is shown because it should match".
Re-review only needs to confirm these three edits. No other change is needed.

**Scribe note:** The PO's second lockout override (Bishop fixes the wording) is recorded in PR #138 entry 14.

#### 10. Ripley re-review at 4289a04: APPROVE (final). All three DOTNET_ROOT wording fixes are made, and the main merge left the PR's own changes byte-identical
**By:** Ripley
**References:** PR #145, #140, WB-012c, bishop

Verdict: APPROVE at 4289a04aa786e4f08614709b332a65adc436328b. CI run 49155144688 ran at this head and passed: build-test and runtime-integrity are green on macOS, Ubuntu and Windows. SonarCloud also passes, but I don't count it either way.

My three required changes from the c4d3be1 REJECT:
1. setup.md line 158 is met. It now says the first `dotnet` on PATH uses only the SDKs in its own install folder, and that DOTNET_ROOT does not change that. It says DOTNET_ROOT tells the test host and other .NET programs which runtime to use, so it should name the same folder. I wrote "runtime folder" and the PR says "runtime"; the meaning is the same.
2. setup.md line 191 (the macOS example) is met. The cause is now dotnetup's `dotnet` coming first on PATH, with a folder that has 10.0.402 and an 11.0 RC but not 10.0.405. DOTNET_ROOT is still part of the fix: the fix block exports it next to PATH, and line 158 explains why. That covers "a second thing to fix" in substance.
3. The comments in both check-prerequisites scripts are met. "only its folder (or DOTNET_ROOT) counts" became a three-line comment that says dotnet sees only its own folder's SDKs, that DOTNET_ROOT does not change that, and that DOTNET_ROOT should name the same folder. Only comments changed: the logic and output are untouched.

Scope: fc6ec6c has one parent, c4d3be1. It touches only docs/dev/setup.md (+2/-2), scripts/check-prerequisites.ps1 (+3/-1) and scripts/check-prerequisites.sh (+3/-1). Nothing else changed.

Merge integrity: 4289a04 merges b154d79 (main) into fc6ec6c. I compared the PR's own changes before and after the merge:
- before: diff from ab978b7 (the old merge base) to fc6ec6c
- after: diff from b154d79 to 4289a04
- both cover the same 7 files: setup.md, global.json, the two scripts and three Architecture test files.
The added and removed lines are byte-identical (1442 lines each). The only change main brought into a PR file is its new setup.md section "The Copilot runtime in the build" (#138). It sits in step 5, away from the PR's hunks, and doesn't interact with them. `git diff --check` is clean.

Not blocking: main is now one commit ahead (61af1d7, #150). It changes only docs/security/checklist.md and the spec, so it doesn't overlap this PR. Running the .ps1 once on Windows is still the M5 carry I noted at c4d3be1.

### 2026-12-13: PR #142 (WB-023 project detection): Ripley and Kane APPROVE, Bishop REJECT at 85e2724; Kane APPROVE, Bishop REJECT at 5a8c6e7; Bishop APPROVE at a372a99
**By:** Ripley, Kane, Bishop (reviews)
**What:** PR #142 review history. Final verdict: APPROVE by Ripley (85e2724), Kane (5a8c6e7) and Bishop (a372a99). Author Parker; Brett revised after Bishop's FIFO REJECT (5a8c6e7); Lambert's revision closed the fstat-binding item (a372a99).
**References:** #142, #23, #24, #27, #135, #136, WB-023, WB-024, WB-027, SEC-02, SEC-08, SEC-11, SEC-14, T-R4, T-R6, T-R7, T-R8, Parker, Brett, Lambert, Kane, Ripley, Bishop
**Why:** Entries in order:

#### 1. Ripley architecture review at 85e2724: APPROVE
**By:** Ripley
**References:** #142, #23, #24, #27, #135, #136, Parker, Bishop, WB-023, WB-024, WB-027

Verdict: APPROVE. PR #142 (WB-023, Parker), head 85e27245523f7fd0bb1c53a8cc1b9cfc61501ff9. Judged against the M1 design review (WB-023 section, G5, WB-024 and WB-027 contracts), issue #23 and spec 2.14, FR-01, FR-02, SEC-11 and SEC-14. CI is green on all three OSes, Sonar passes, and the PR is MERGEABLE/CLEAN against origin/main (which now includes #136).

Rulings on the deviations:
1. Extra types are acceptable. ProjectDetectionRequest and ProjectDetection (in IProjectDetector.cs), SelectionWarning plus SelectionWarningKind, RealPath, and per-field AgentSource and ModelSource (one SelectionSource enum, Explicit|ProjectFile|SquadDetected|Default) are all internal, all in Workbench.Core.SquadContext, and refine the reviewed shape. The design's single Source could not describe an explicit model alongside a Squad-detected agent. ProjectInfo.SquadMarkerDirectory is also an acceptable addition.
2. SessionStartRequest.Agent and Model throwing ArgumentException on a SEC-11 failure is acceptable. It is defence in depth, it closes the WB-012 advisory "SessionStartRequest Agent/Model SEC-11 note", the message never echoes the name, and every existing caller passes null. It does not conflict with #24: WB-024 adds the required Prompt property and IRuntimeSession.Agent (AgentResolution), so the overlap is a trivial textual rebase on the same file. AgentResolution.Requested is taken from an already-validated request.
3. Returning warnings in AgentSelection.Warnings instead of logging them is acceptable and the better design. Warnings are user-facing per the #23 task, they never echo rejected values, and the caller can both show and log them.
4. No DI registration is acceptable. My WB-023 file list did not include a *ServiceCollectionExtensions file. Parker's stated reason is now stale, since #136 brought DI.Abstractions into Core, but the conclusion stands.
5. The docs/security/checklist.md edit is acceptable. It uses the defined status vocabulary, the "(as X)" names record the CA1707 rename, and SEC-14 is marked as the WB-023 part only. Bishop owns the final status wording.

Contract fit:
- WB-024: AgentSelection.Agent maps to SessionStartRequest.Agent, which becomes AgentResolution.Requested.
- WB-027: G5's fallback notice can use AgentSource (SquadDetected versus Explicit versus ProjectFile) to word the FR-02 "the UI says so" notice. NewSessionRequest(WorkingDirectory, Prompt, Agent?, Model?) maps directly onto ProjectDetectionRequest.

Walk check: the walk matches spec 2.14 and the rulings. The repository root is the nearest .git directory or file, the home directory is never an ancestor match and is never crossed, a folder with no repository checks only itself, relative paths are refused, and paths are realpath-resolved.

Advisories (non-blocking, carried forward):
- WB-027: register IProjectDetector as ProjectDetector, a singleton, in AddWorkbenchCore. DI selects the public parameterless constructor because the home-directory constructor is internal. Surface AgentSelection.Warnings to the user (WB-032) and to the log. Null the model when RuntimeCapabilities.ModelSelection is false.
- WB-024: validate any effective agent name the runtime reports with RuntimeNames before it is shown (SEC-11 "shown").
- Bishop: the residual risks are a TOCTOU swap between the link check and the open, and a local FIFO named .squad-workbench.json blocking the read. Neither can arrive by git clone. These are Bishop's call in the project-file review he owns.
- After merge with CI green, move the SEC-11 checklist row to Passing.

#### 2. Bishop security review at 85e2724: REJECT. A FIFO named .squad-workbench.json is opened and hangs detection; the TOCTOU is acceptable for M1
**By:** Bishop
**References:** #142, #23, WB-023, SEC-02, SEC-08, SEC-11, SEC-14, T-R4, T-R6, T-R7, T-R8, Parker, Ripley

Verdict: REJECT at 85e27245523f7fd0bb1c53a8cc1b9cfc61501ff9. One required change.

Required change (gap):
- A FIFO at .squad-workbench.json is opened, and the open blocks without end. I probed it at the PR head: FileInfo.Exists=True, LinkTarget=null, Attributes=Hidden, Length=0. ProjectFile.ReadAsync was still blocked 5 s after a 2 s cancellation token.
- The FileStream constructor runs synchronously before the first await, so the open blocks the thread that called DetectAsync. If that is the UI thread, the app freezes. Cancellation cannot stop it.
- The threat model's hostile-repository attacker controls every file in the folder. A tarball extracted as a normal user can carry a FIFO, even though git cannot. A frozen UI cannot answer approvals (A7, the same harm as T-R4).
- The PR's own contract also says this is not opened: ProjectFile remarks and SelectionWarningKind.ProjectFileNotRegular say "anything that is not a regular file is not opened".
- Fix: a non-regular file must never be opened in a way that can block. Add a Unix test that puts a FIFO at the path and asserts the read completes within a bound, with a warning and nothing applied.
  - Cheap managed option: a zero-length file is invalid JSON anyway, so refuse Length==0 before opening.
  - Stronger option: open through P/Invoke with O_RDONLY|O_NOFOLLOW|O_NONBLOCK|O_CLOEXEC, then fstat for S_ISREG. This also closes the TOCTOU below.
  - On Windows the equivalent is CreateFileW with FILE_FLAG_OPEN_REPARSE_POINT plus GetFileInformationByHandleEx(FileAttributeTagInfo).

TOCTOU (link swapped in between the check and the open): acceptable for M1, recorded as residual.
- Swapping the file needs a process running as the user (or another user) acting during the window. Threat model section 8 puts both out of scope. Repository content is fixed before detection runs.
- Impact is bounded: at most 16 KB+1 bytes of a file the user can already read. Values are never echoed, and only a SEC-11-valid agent or model name can come out.
- Feasibility in .NET 10: there is no managed no-follow open. FileOptions/FileStreamOptions reject unknown flags. File.GetAttributes(SafeFileHandle) and File.GetUnixFileMode(SafeFileHandle) exist, but they fstat the target, so they cannot detect a followed link, and there is no inode API to compare against lstat. Closing it needs the P/Invoke above.

Checked and correct:
- Project file:
  - Only agent and model take effect. Keys are case-sensitive, nested values are never read, and AgentSelection and ProjectFile carry only the two names.
  - Warnings never echo values.
  - Parsing: 16 KB cap (reads at most cap+1); comments and trailing commas disallowed; MaxDepth 4; top-level duplicate keys (compared after unescaping) reject the whole file; the root must be an object.
  - Invalid UTF-8 and lone surrogates fall into the caught exceptions.
  - Links (with the target present or dangling) and directories are refused.
- Walk:
  - The repository root is the nearest ancestor with a .git directory or file (worktree case tested).
  - Squad markers are checked only up to the repository root, or only in the folder itself when there is no repository.
  - Home as an ancestor never matches, and the walk stops there.
  - Mutation evidence is cited in the PR.
- Current directory: the chosen folder and the project-file directory must be fully qualified, and RealPath refuses relative input. ProjectDetectorCurrentDirectoryTests covers this.
- Names: RuntimeNames checks the name character by character, ASCII only, 1 to 64 characters, so there is no regex $ trap. SessionStartRequest.Agent and .Model init accessors throw, so object initializers, `with` and STJ cannot bypass it. The 25 hostile names never reach the recording runtime.
- Tests at the head: 617 pass, 0 skipped. 146 tests carry the SEC-11 trait and 19 carry SEC-14, matching the PR's counts.
- Checklist claims verified:
  - SEC-11 "Test written": InvalidAgentNameNeverReachesTheRuntime exists, is traited and passes.
  - SEC-14 "Test written (WB-023 part)": ProjectFileWithExtraKeysHasTheExtraKeysRejected covers the token, flags, deny-after, followExternalSquadState and teamRoot. Sec14_SettingsNeverReadFromProjectDirectory is WB-020 (#136) and is correctly left out.

Advisories (not blocking):
1. When the chosen folder is the home directory itself and has no .git, the repository walk continues above home (/Users, /). That contradicts IProjectDetector's "the walk never goes above it". Either stop there or fix the doc.
2. On Windows, RealPath does not assert that its result is fully qualified. A link target such as `C:foo` or `\foo` yields a drive-relative path, so the marker checks resolve against the current directory before ReadAsync throws. The outcome is an exception, not steering. Assert IsPathFullyQualified on the result.
3. An unknown key's name is shown when it matches the name pattern. A 40-character ghp_ token used as a key name passes the pattern and would be shown. Consider never echoing key names.
4. The SEC-11 checklist row could say "(WB-023 part)" as SEC-14 does, since the WB-051 test is still pending.

#### 3. Kane review at 85e2724: APPROVE
**By:** Kane
**References:** PR #142, issue #23, WB-023, SEC-11, SEC-14, parker, bishop

Verdict: APPROVE. PR #142 (WB-023, Parker), head 85e27245523f7fd0bb1c53a8cc1b9cfc61501ff9. This was a read-only review in a scratch worktree, which has since been removed.

Local evidence (macOS arm64): restore OK, format --verify-no-changes exit 0, full Release solution build 0 warnings and 0 errors. `dotnet test --filter-not-trait Category=Live` ran 617 tests: 617 passed, 0 failed, 0 skipped. No Skip attributes in the new tests.

CI: run 49115587017 ran on head 85e2724 (the pull_request merge with main). build-test passed on macos-latest, ubuntu-latest and windows-latest, each with 711 tests, 0 failed and 0 skipped. On Windows Server 2025 the CreateSymbolicLink tests ran and passed: RealPathTests, TheWorkingDirectoryIsTheRealPath, ALinkIsJudgedByItsTarget and ALinkIsNotFollowed. They have no OS guards. SonarCloud passed.

Acceptance criteria:
1. A marker in an unrelated parent is not picked up. Covered by SquadMarkerAboveTheRepositoryRootIsNotPickedUp (x2), WithoutARepositoryAParentMarkerIsNotPickedUp, AWorktreeGitFileMarksTheRepositoryRoot and TheHomeDirectoryIsNeverMatchedAsAnAncestor. The markers are WB-014 fixtures.
2. Extra keys are rejected. ProjectFileWithExtraKeysHasTheExtraKeysRejected (SEC-14, SEC-08) gives 5 unknown-key warnings, echoes no value, and agent and model still apply, as ruled. KeysAreCaseSensitive, malformed, link and directory tests back it up.
3. An invalid agent never reaches the runtime. InvalidAgentNameNeverReachesTheRuntime puts each of 25 names in both the project file and the explicit choice and records the request on the WB-013 fake. StartRequestRefusesAnInvalidAgentOrModel covers the request layer.

Design-review rulings: the repository root is the nearest .git directory or file. With no repository, only the folder is checked. Home is never matched as an ancestor. The project file is read from the repository root, or from the folder when there is none. It is capped and parsed strictly, and extra keys produce warnings and are never read. Implemented as ruled.

Mutation testing (34 mutants): 32 killed.
- Walk: W1 markers walked to home (5 failures). W2 no-repo walk to home. W3 unbounded marker walk. W4 home not excluded. W5 outermost .git. W6 .git file ignored. W7 and W8 marker or project file read from the current directory (killed by the hostile-current-directory test). W9 project file read from the chosen folder.
- Extra keys: K1 no warning. K2 whole file rejected on an extra key. K3 case-insensitive keys. K4 unknown value fills agent. K5 duplicates allowed. K6 odd key echoed. K7 link followed.
- Cap: C1 checks removed. C2 >= (the at-cap test fails). C5 read buffer without the +1.
- SEC-11: N1 leading . _ - allowed. N2 65 characters allowed. N3 Unicode letters. N4 Regex with $ (the trailing \n case). N5 _ refused. N6 space allowed. N7 detector skips validation. N8 and N10 request skips validation for Agent and Model. N9 project-file value not validated.
- Survivors: C3 (MaxBytes = 1 MB) and C4 (MaxBytes = 8 KB). The tests are written relative to ProjectFile.MaxBytes, so the 16 KB value itself is not pinned. The cap behaviour is proven, and the spec and design review ask only for "size-capped", so this is advisory.

Names: 25 invalid names, counted. They cover space, leading -, --allow-all, x --yolo, a leading . or _, tab, LF, trailing LF, CR, NUL, ESC, BEL, / and \, ../, C:, accented and fullwidth characters, markup, ; and $, and 65 characters. EveryOtherAsciiCharacterIsRejected covers 0-127 in the first, middle and last positions. Its oracle restates the rule rather than calling RuntimeNames, and non-ASCII is covered by the two Unicode names (N3 killed).

SessionStartRequest throw: no existing test or fake was modified (the diff touches only new test files). The only existing Agent or Model setter in tests is FakeSessionRuntimeTests:418, which uses Model = "gpt-x", a valid name.

Team rules: SEC-11, SEC-14, SEC-02 and SEC-08 traits are present. The walk tests carry no SEC trait, which is correct: the threat model's T-R8 is "not a numbered SEC requirement". The hostile-current-directory test is in a DisableParallelization collection and restores the current directory. No skipped tests.

Advisories (not asked for by the issue, spec or decisions):
A1. Pin the cap value: add Assert.Equal(16 * 1024, ProjectFile.MaxBytes), or use literal sizes in the at-cap and over-cap tests.
A2. ProjectFile's XML remark says "anything that is not a regular file is not opened". A FIFO or device passes FileInfo.Exists and would be opened, and the open blocks. The PR body discloses this as a residual risk. Either correct the comment or check the file type before opening (Bishop's call).
A3. InvalidUtf8IsIgnoredEntirely, AFileAtTheCapIsRead and AnAbsentFileSetsNothingWithoutAWarning could carry SEC-14 like their sibling tests.

#### 4. Bishop security re-review at 5a8c6e7: REJECT (one item: fstat binding on glibc < 2.33 / non-glibc)
**By:** Bishop
**References:** PR #142, WB-023, Brett, SEC-14

Verdict: REJECT at 5a8c6e7 (Brett revision after my FIFO reject). The FIFO fix itself is correct.

My FIFO repro, run again on macOS arm64. Every case finished in 0 ms:
- FIFO: NotRegular
- FIFO with a writer waiting: NotRegular
- Unix socket: NotRegular
- Link to a regular file: NotRegular
- Link to a FIFO: NotRegular
- Link to /dev/null: NotRegular
- Directory: NotRegular
- Mode 000: Unreadable
- Regular file: read

The check runs on the handle that is read, so a swap after the FileInfo checks is caught. A FIFO open returns at once.

Handle ownership: SafeFileHandle(fd, ownsHandle: true) is disposed on every non-regular and exception path. After 4000 reads, the open fd count was 94 before and 94 after.

P/Invoke signatures and struct layout:
- The open flags are correct for macOS, Linux x64 and Linux arm64. On arm64, O_NOFOLLOW is 0x8000.
- ELOOP, ENXIO and EOPNOTSUPP are correct for each platform.
- st_mode offsets are correct: 4 (uint16) on macOS 64-bit inode, 24 on Linux x64 and 16 on Linux arm64 (generic). The 256-byte buffer is larger than struct stat on all three.
- macOS x64 binds fstat$INODE64 and arm64 binds fstat, both correct.
- open is variadic but declared with its two fixed arguments only. That is safe because O_CREAT is never passed.

O_NONBLOCK has no effect on reads from a regular file. An EAGAIN on an odd filesystem becomes an IOException, which is reported as Unreadable and fails closed.

Unsupported Unix (FreeBSD, linux-arm, x86, riscv64 and others): IOException, reported as ProjectFileUnreadable. The file is ignored and nothing hangs.

CI passed on ubuntu-latest (glibc 2.39), macOS and Windows.

Required change:
1. On Linux, FStatLinux binds the symbol "fstat", which glibc exports only from 2.33. I checked in containers: Debian 11 (glibc 2.31) exports only __fxstat and __fxstat64, and Debian 12 exports fstat@@GLIBC_2.33. On glibc older than 2.33 (Debian 11, RHEL, Alma and Rocky 8 at 2.28, SLES 15 at 2.31) the first call throws EntryPointNotFoundException. A non-glibc libc can throw DllNotFoundException in the same way. ProjectFile.ReadAsync catches only IOException and UnauthorizedAccessException, so the exception escapes ProjectDetector.DetectAsync. Project detection then fails whenever .squad-workbench.json exists. A repository can carry that file, so it can trigger the failure. Either map EntryPointNotFoundException and DllNotFoundException to the unsupported-platform path (ProjectFileUnreadable), or fall back to __fxstat(1, fd, buf). Add a test that forces the unsupported path.

Optional hardening, not required: add O_NOCTTY. A tty device node cannot arrive through git or an unprivileged tar extract, and links are already refused.

Not tested: Linux arm64 at run time, because there is no CI leg for it.

#### 5. Kane re-review at 5a8c6e7: APPROVE (final). The FIFO fix is proven by test, and all 34 earlier mutants plus 5 new ones are killed, except two defence-in-depth layers that are each covered by the other.
**By:** Kane
**References:** PR #142, WB-023, Brett, Bishop, Parker, SEC-11, SEC-14

Verdict: APPROVE. PR #142 (WB-023) at 5a8c6e768a0ee6c340f50433b0d86eda1171dc1e (Brett's revision after Bishop's FIFO REJECT). I worked read-only in a fresh scratch worktree with a full solution build.

Local evidence (macOS arm64):
- restore OK
- format exit 0
- Release build: 0 warnings
- `dotnet test --filter-not-trait Category=Live`: 619/619 passed, 0 skipped

CI run 49117713735 passed on macOS, Ubuntu (the libc open/fstat path) and Windows (the socket-file path). SonarCloud passed.

The FIFO test proves the fix:
- F1: drop O_NONBLOCK. ASpecialFileIsNeverOpenedAndDetectionDoesNotHang fails at the 5 s bound and does not hang the run.
- F2: fstat check always "regular". Killed: the warning kind changes.
- F6: an ordinary File.OpenHandle instead of RegularFile. Killed (hang).

Two mutants survive, as expected for a layered defence:
- F3: drop O_NOFOLLOW. The LinkTarget pre-check still refuses links.
- K7: remove the LinkTarget pre-check. O_NOFOLLOW still refuses them with ELOOP.
- Combined (K7+F3): killed by ALinkIsNotFollowed (both cases). So each layer is proven on its own.
- F5: the directory-listing fallback. It survives on macOS because it applies only on Windows. The Windows CI job exercises it through the socket-file variant of the FIFO test.

Earlier mutants: all re-run and all killed.
- Walk: W1 (5 failures), W4, W5, W6, W9.
- Keys: K1, K3, K5, K6.
- Cap: C1, C2, C5, and now C3 and C4. TheCapIsSixteenKilobytes pins the cap, so my A1 is closed.
- Names: N1, N2, N3, N6, N7, N8, N9, N10.

Hand checks of RegularFile:
- The flag values are correct:
  - macOS: O_NONBLOCK 0x4, O_NOFOLLOW 0x100, O_CLOEXEC 0x1000000.
  - Linux x64: 0x800, 0x20000, 0x80000.
  - Linux arm64: 0x800, 0x8000, 0x80000.
- The errno values are correct: ELOOP 62/40, EOPNOTSUPP 102/95, ENXIO 6.
- The st_mode offsets are correct: macOS 4 (u16), Linux x64 24, Linux arm64 16.
- macOS x64 uses fstat$INODE64.
- Reads go through RandomAccess on the checked handle, so the Unix TOCTOU is closed.

My A3 (SEC-14 traits) is done. A2 is closed by the fix and the corrected remarks.

Advisories (not asked for by the issue, spec or decisions):
- A1. On glibc older than 2.33 (no exported fstat) or another libc, the P/Invoke throws EntryPointNotFoundException. ProjectFile does not catch that, so DetectAsync throws instead of reporting the file as unreadable. This fails closed, but it breaks detection. Catch EntryPointNotFoundException and DllNotFoundException as unreadable, or document the glibc floor.
- A2. Opening a device node, even non-blocking, can have side effects on some drivers. Refusing a non-regular lstat type before the open would avoid it. This is low risk: creating a device needs root.
- Bishop's advisories 1 to 4 remain open, as the PR states.

#### 6. Bishop security re-review at a372a99: APPROVE (final)
**By:** Bishop
**References:** PR #142, WB-023, SEC-14, Lambert, Kane, Ripley

My required item (fstat binding fails on glibc older than 2.33 and on libcs other than glibc) is closed.

- Native-call paths: both open and fstat go through Bound(), which turns EntryPointNotFound, DllNotFound and MarshalDirective into IOException. ProjectFile.ReadAsync catches IOException and UnauthorizedAccessException and reports ProjectFileUnreadable with nothing applied. When fstat fails after open succeeds, the catch in OpenForRead disposes the handle. An unsupported OS or architecture also throws IOException. I found no binding failure that can escape detection. On glibc older than 2.33 there is no exported fstat, so it fails to bind, and the file is reported unreadable. That outcome is fail-safe.
- Seam: UseCalls, IUnixCalls and LibcCalls are internal. The only InternalsVisibleTo is Workbench.Tests, and the only caller is ProjectFileTests. Production can reach the seam only through reflection, which needs code already running in the process. The default path is LibcCalls.
- O_NOCTTY: macOS 0x20000, Linux x64 0x100 and Linux arm64 0x100 (octal 0400) are all correct. The other flags (NONBLOCK, NOFOLLOW, CLOEXEC) are also correct for each RID.
- Merge a91c183: the tree is identical to `git merge-tree` of its two parents, so it is a clean automatic merge with no hand edits. The files from main (WB-020 settings) do not overlap the PR's files. The only commit after the merge (a372a99) changes ProjectFileTests.cs alone.
- Tests: the 5-case SEC-14 theory would fail without Bound, because the raw exception is not caught by ReadAsync. On Windows, the test asserts the seam is never reached and the file is read normally. CI run 49142144741 is on a372a99 and is green on ubuntu, macos and windows.

Non-blocking note: no test asserts directly that the fd is closed after fstat fails. The code disposes it.

### 2026-12-13: PO: runtime integrity enforced at launch time; build-time checks become defence in depth; build-environment control out of scope
**By:** Coordinator
**What:** PO: runtime integrity enforced at launch time; build-time checks become defence in depth; build-environment control out of scope
**References:** PR #138, #132, #24, WB-024, WB-024b, ADR-0004, Ripley, Bishop, Kane
**Why:** On 2026-12-13 the Product Owner (Chris Woodruff) chose to add a launch-time check, because the reviews of PR #138 (WB-024b, #132) kept finding new build-time bypass routes.

Decision:
1. **Launch-time check.** Before starting the runtime, the Copilot adapter verifies every runtime file against the committed per-RID manifest (build/copilot-runtime/manifests/<rid>.txt). It refuses to start if a file is missing, extra or changed. This is the authoritative integrity control, and it closes every build-time route. It belongs to WB-024 (#24), the adapter.
2. **Build checks in #138 stay as defence in depth.** #138 must still fix:
   - a build that copies no runtime must fail (requirement 1: `_WorkbenchCopilotVerifyOutput` must not skip);
   - an accurate bypass list in ADR-0004, including spikes and --no-build;
   - Ripley's items: rebase with green CI, the build enforcing the guard import, and a stricter scan.
3. **Out of scope.** Anyone who controls the build environment (environment variables or global properties) is out of scope for the build-time checks. ADR-0004 records this, and the launch-time check covers it.
4. **Spec change.** This changes ADR-0004 requirement 2 and the WB-024 and WB-024b spec text. Ripley drafts a spec-change PR, which needs PO approval under working agreement 2.

**Scribe note:** The claim in item 1 that the launch check "closes every build-time route" was narrowed by the PO's later ruling on PR #143 R4 (next entry): anyone who can run commands during the build is out of scope for both checks.

### 2026-12-13: Spec-change PR #143 (runtime integrity at launch, WB-024/WB-024b): Bishop REJECT at 02d1d97, fb8147d and b433d5e, APPROVE at b74e6a3; PO approved, merged as ab978b7
**By:** Bishop (reviews); Coordinator (PO rulings)
**What:** PR #143 review history. Final verdict: Bishop APPROVE at b74e6a3; PO approved under WA2 and it was squash-merged as ab978b7. Author Ripley; Parker revised (fb8147d) while Ripley was locked out. PO rulings during review: the Copilot runtime moves to its own folder (gated by a WA7 spike), and the launch-check claim is narrowed (build-time command execution out of scope).
**References:** PR #143, PR #138, PR #147, #24, #132, #90, WB-024, WB-024b, WB-090, ADR-0004, Ripley, Parker, Brett, Kane, Bishop
**Why:** Entries in order:

#### 1. Bishop security review at 02d1d97: REJECT. The WB-090 row and the move of the build checks to defence in depth are correct. Three things must change: the spec must say how the manifest reaches the adapter, the native-file conflict with #138 is already known, and the coverage claim for build-environment attackers goes too far.
**By:** Bishop
**References:** PR #143, #24, #132, #90, PR #138, WB-024, WB-024b, WB-090, ADR-0004, Ripley, Parker, Brett

Reviewed head 02d1d97b76ab8ab36dc3e4481d0ab58a8a1c2c5c (Ripley). This was a read-only review. I checked it against the PO decision of 2026-12-13 ("PO: runtime integrity enforced at launch time...").

Accurate:
- ADR-0004 requirement 2 is split into a launch-time check (authoritative, WB-024) and an output check (defence in depth, WB-024b/WB-090). The new WB-024 ownership row, the WB-024b row and the threat-model paragraph match decision items 1 to 3. The WB-024 Context bullet, Task and AC, and the WB-024b Context and tasks, match too.
- Point 1, the WB-090 row now reads "Requirement 1 and the output check in requirement 2". This is correct. Without the change the row would also claim the launch-time half, which the decision gives to WB-024. Requirements 3 to 5 are still inherited.
- SEC-02 and 2.13 are unchanged. That is correct.

Required changes (REJECT):

R1. The manifest must be protected at run time (point 2). This is a gap that defeats the check. The decision makes the launch-time check the authoritative control. If the adapter reads a manifest file copied next to the runtime or anywhere else in the output, then whoever can change runtimes/<rid>/native/ can also rewrite that file. The check then only proves the files agree with each other, which is not integrity. Leaving the mechanism open lets a compliant implementation have exactly this flaw. The spec must require the following:
- The manifest is compiled into the adapter assembly, as an embedded resource or generated code, from the committed build/copilot-runtime/manifests/<rid>.txt.
- The adapter never reads a manifest from the file system at run time.
- The ADR's existing trust statement ("relies on the adapter and the manifest it reads being the ones the repository contains") becomes "the manifest is part of the adapter assembly".
- Add an AC: a manifest file placed or changed next to the runtime has no effect.
- Add an AC: a build test shows the embedded manifest equals the committed file byte for byte.

R2. The #138 native-file conflict is already known and must be resolved in the spec, not left to the implementer (point 4). #138's own CI run 49112878518 shows that SkiaSharp and HarfBuzz natives share runtimes/<rid>/native/ with the runtime in Workbench.App's output on Linux and Windows. #138 accepts those files when they match their package files. As written, the launch-time check refuses any extra file. Workbench.App would then refuse every session start on Linux and Windows. The note "WB-024 must raise it" appears only in the PR body, not in the spec. The PO must rule on one option, and the ADR and WB-024 text must record it. Options:
- (a) move the runtime to its own folder;
- (b) a per-output manifest that lists these files with pinned hashes;
- (c) a named allowlist with pinned hashes. In this case "extra" means a file that is in neither the runtime manifest nor the allowlist.
Any option must keep a file outside the agreed set fatal.

R3. Strengthen the AC beyond fixtures with three changes:
- (i) An absent runtimes/<rid>/native/ folder refuses the start. This is the requirement-1 "copies nothing" case, and the same skip-on-missing-folder bug was found in #138's _WorkbenchCopilotVerifyOutput.
- (ii) A RID with no embedded manifest refuses the start and is not skipped.
- (iii) A CI test runs the production check, using the embedded manifest, against the real build output of Workbench.Core and Workbench.App on all three systems, and it passes. This is the positive control on real output, and it would have caught R2.
The current AC (missing, extra or changed file, file named, no child process, positive control on a fixture) is necessary but not enough. It does not prove that the shipping wiring checks anything.

R4. The coverage claim goes too far. The decision says the launch-time check "closes every build-time route". The new threat-model paragraph and the WB-024b Defence-in-depth paragraph repeat this ("the launch-time check covers it"). This is false for build-environment routes that run commands. My #138 repro used PreBuildEvent to rewrite the cached runtime and the committed manifests/osx-arm64.txt in the working tree. A manifest embedded at build time would take on the attacker's hash, and the attacker could change the adapter source as well. Reword both places so they say: the launch-time check covers routes that change, add or remove runtime files without changing the adapter or the manifest compiled into it. Anyone who can run commands during the build is out of scope for both checks. Ask the PO to confirm this narrower wording, because it qualifies decision item 1.

Point 3, no hard dependency on WB-024b: acceptable only with R3(ii) and R3(iii). With them, a WB-024 merged before #132 fails closed, because it has no manifest and refuses to start. R3(iii) then in practice orders WB-024 after #132's manifests. Adding "Depends on: WB-024b" is the simplest way to say so.

Recommended, not required:
- Name the folder the SDK actually launches from, so the verified path is the executed path.
- In the folder, refuse symlinks and reparse points, or do not follow them.
- Note the verify-then-exec TOCTOU window as an accepted same-user residual.
- Say whether the check hashes once per process or before every runtime start. The decision says every launch.

Process note (point 5), not a spec gap: Ripley edited the bodies of #24 and #132 to the unapproved text at 2026-12-13T13:34:40Z and 13:34:41Z. That is before PO approval under working agreement 2, and while this PR is open. The live issues now state requirements that are not yet approved, and that R1 to R4 would change. Restore both from main, or hold them until the PR merges. Issue bodies should be synced after the PO approves, not before.

#### 2. PO on spec PR #143: move the Copilot runtime to its own folder; narrow the launch-check claim (build-time command execution out of scope)
**By:** Coordinator
**References:** PR #143, #24, #132, ADR-0004, Bishop, Ripley

On 2026-12-13 the Product Owner (Chris Woodruff) answered Bishop's R2 and R4 on PR #143.

- **R2, shared native folder.** The Copilot runtime moves to a folder used only by the runtime, and the launch-time check verifies that folder strictly: a missing, extra or changed file stops the start. The build must place the runtime there, and the SDK must launch it from there. This is a hypothesis under working agreement 7: the WB-024 work, or a short spike inside it, must first verify that the SDK can launch the runtime from a different folder. If it cannot, the team stops and asks the PO.
- **R4, narrower claim.** The launch-time check covers changes to runtime files after the build. Anyone who can run commands during the build is out of scope for both the build checks and the launch-time check. Release builds run on CI from a clean checkout.
- **R1 and R3, Bishop's required changes, are in scope:**
  - the manifest is embedded in the adapter assembly, and no file manifest is read at run time;
  - a missing folder fails the start;
  - a RID with no manifest fails the start;
  - a CI check runs against the real output on all three operating systems.

#### 3. Bishop re-review at fb8147d: REJECT. R1, R2, R4 and the hash algorithms are done. Two blocking gaps remain: nothing proves the launch check verifies the folder the SDK actually starts from, and the dependency order now has a cycle.
**By:** Bishop
**References:** PR #143, #24 WB-024, #132 WB-024b, ADR-0004, Parker, Ripley, #138

Head fb8147d4316b3ae03fb3cb257e7f6268b2957142 (2 commits on 02d1d97: a248344, fb8147d). Parker revised it; Ripley is locked out.

Closed:
- R1 embedded manifest. The manifest is compiled into the adapter assembly and never read from disk at run time. CI tests cover a manifest file placed next to the runtime (no effect) and the embedded copy equal to the committed file byte for byte.
- R2 own folder. This is a WA7 [Guessing] hypothesis. WB-024 runs a spike first, and the result goes on #24 and in ADR-0004. If the spike fails, the team stops and asks the PO. That wording appears in the ADR, in WB-024 (scope and task) and in WB-024b (scope and task). WB-024b owns the build change, and its output check is strict with "no allowance for other packages' files". The real-output CI test on all three systems would fail against a shared folder. So no route lets a weaker check ship if the folder move fails.
- R3 ACs. Missing folder, missing RID manifest, a link in the folder, real Workbench.Core and Workbench.App output on 3 OSes, and "Depends on WB-024b" are all present.
- R4 narrowed claim. The launch check covers "changes to runtime files after the build". Anyone who can run commands during the build is out of scope for both checks. Release builds run on CI from a clean checkout.
- Both hash algorithms, sha256 and sha256-sorted-lines, are defined in the ADR and WB-024. The reorder/duplicate positive control is present.
- WBRT019/WBRT014 in "What is checked" belong to #138. That is not a gap here.

Blocking:
B1. Nothing ties the verified folder to the executable that is actually started. The spec only says the adapter derives the folder "the same way the SDK resolves that path". No AC proves it. The move creates a new in-scope bypass. Suppose after the move the SDK still probes, or falls back to, `runtimes/<rid>/native/` or another location, such as a RID fallback or prebuilds. That folder is now outside the checked folder and shared with SkiaSharp and HarfBuzz. A `copilot-runtime` planted there after the build would be started while the check passes on the clean dedicated folder. Required:
  (a) The WB-024 spike records the SDK's full resolution: every candidate location in order, including RID fallbacks.
  (b) A CI test plants a runtime executable at each other location the SDK probes, at least the old `runtimes/<rid>/native/`. It shows that the planted file is never started, or that the adapter refuses.
  (c) The launch-inspection AC asserts the started executable's path is inside the folder the check verified.
B2. The dependency order has a cycle. WB-024 now "Depends on: WB-024b", and spec 3.3 says to work issues in dependency order. But WB-024b's move, and its AC "places the runtime in its own folder", wait for WB-024's spike on #24. Read literally, neither issue can proceed. My own R3 request created this when combined with the PO's spike-first ruling. Fix: express the relation as merge order ("Blocks: WB-024 must not merge before this issue" on WB-024b, the pattern WB-012b uses), or move the spike somewhere both can depend on. Update the ADR table to match.

Non-blocking advisories:
- Define the sha256-sorted-lines canonical form exactly: UTF-8, CR handling, ordinal sort, LF join, trailing newline. Say that an unknown algorithm refuses the start.
- Add a Windows junction case to the link AC.
- Say that the folder check is recursive and that an extra directory counts as extra.
- Consider adding Workbench.Cli output to the real-output test.

Process note, not a gap: the #24 and #132 bodies were updated before approval.

#### 4. Bishop re-review at b433d5e: REJECT. B1, B2 and the advisories are closed; one required change: the launch-time walk does not say how on-disk paths are compared with manifest paths (the #138 backslash-collision class)
**By:** Bishop
**References:** PR #143, #24 (WB-024), #132 (WB-024b), PR #138, ADR-0004, Brett

Verdict: REJECT at b433d5e07ecff0fef4b1a8645d5ff95b73995912. Compared from fb8147d, 1 commit, ADR-0004 and the spec.

Closed:
- B1. The tie to the launched executable now has three parts. (1) The spike records the full search order, including RID fallbacks and prebuilds, in ADR-0004 and on #24. (2) A CI test places an executable at each other location, at minimum the old runtimes/<rid>/native/, and shows it is never started or the start is refused. (3) The launch-inspection AC asserts that the started path is inside the folder verified for that start. Locations searched after the verified folder are covered, because a missing folder or a missing executable already refuses.
- B2. WB-024's Depends no longer lists WB-024b. WB-024b's Depends (WB-004, WB-011, WB-012) has no WB-024, so there is no cycle. "Blocks: WB-024 must not merge before this issue" follows the WB-012b pattern (spec line 1400). The order (24 spike, then 24b, then 24 merges) reads the same in the ADR table, the WB-024 context and the WB-024b context.
- Advisories. The canonical form is defined exactly. `<hex>` is 64 lower-case hex digits. An unknown algorithm or a malformed line refuses, naming the line. The walk is recursive, and an extra directory, including an empty one, counts as extra. There is a Windows junction case. Workbench.Cli is in the real-output test. The positive control covers reordered lines, duplicated lines and CRLF.

Brett's additions:
- Refuse-if-present: acceptable. It is fail-closed, and the spike's stop-and-ask rule covers a location that the SDK searches before the verified folder and that is always populated.
- Dropping empty lines: acceptable. The only consumer of .copilot-runtime-assets is the SDK build target (GitHub.Copilot.SDK.targets 1.0.29, lines 192-199). It reads the file with ReadLinesFromFile and deletes the relative paths it lists from the output folder. That task ignores blank lines, and nothing reads the file at launch.
- `\` to `/`: acceptable for the file's content, and it does not reintroduce #138 there. The collapse of `a\b` with `a/b` happens inside one file's lines. That file is consumed by an MSBuild Delete, which treats both characters as separators on every OS, so the two lines name the same file. #138's bug was different: directory entries that are distinct physical files collapsed into one dictionary key, which hid an extra file.

Required change (the reason for this REJECT):
- The authoritative launch-time walk in WB-024 is the same structure as the #138 output check: walk the folder, then key each entry against the manifest. Neither ADR-0004 requirement 2 nor WB-024 states the separator used in manifest paths or how on-disk relative paths are compared with them. Nothing stops an implementer from reusing a `\` to `/` normalizer, which the new canonical form invites, or a case-insensitive key. On macOS or Linux, a file named `copilot-sdk\index.js` placed next to `copilot-sdk/index.js` would then collapse into one key and pass.
- Requirement 2 and WB-024 must say four things. Manifest paths use `/`. On-disk relative paths are converted only from the platform's own directory separator, so `\` stays a literal name character on macOS and Linux. Comparison is ordinal and case-sensitive. Two on-disk entries that map to one key are an extra entry.
- The `\` to `/` step applies only to the content of a sorted-lines file, never to paths.
- WB-024's unit test must add two cases. On macOS and Linux, a file whose name contains `\` next to the real one refuses as extra. On Linux, a name that differs from a manifest name only in case refuses.

Advisories (not blocking):
- Define "a runtime executable is present" in refuse-if-present as any entry (file, link or directory) under each file name the SDK tries at that location, compared the way the SDK compares names. Have the spike record full paths including file names, with `.exe` on Windows.
- The executable placed in the other-location test should be a recorder that leaves a marker when started, so that "never started" is observed rather than assumed.
- The S1 sentence "whichever of this issue and #132 merges first" is now always #132. It is consistent with the rest but redundant.

Process note: the #24 and #132 issue bodies were updated before this approval.

#### 5. Bishop re-review at b74e6a3: APPROVE (final). The path-comparison change I required is done in ADR-0004 requirement 2 and WB-024, with both CI cases. The advisories are in, and nothing else changed.
**By:** Bishop
**References:** PR #143, #24 (WB-024), #132 (WB-024b), PR #138, ADR-0004, Kane

Verdict: APPROVE at b74e6a3276d7870e8c30435902dd370075346913 (this is the PR head). Compared with b433d5e: 1 commit, ahead 1 and behind 0. The only files changed are docs/adr/0004-agent-runtime.md (+3/-2) and docs/spec/squad-workbench-spec.md (+7/-4). Every hunk is listed below. Nothing else changed.

Required change, now closed:
- ADR-0004 requirement 2 has a new "Path comparison" item. Manifest paths use `/`. A path on disk is converted only from `Path.DirectorySeparatorChar`, so on macOS and Linux a `\` stays a literal character in a name. Comparison is ordinal and case-sensitive on every platform. Two disk entries that map to one manifest path count as extra. The `\` to `/` step applies only to the content of `sha256-sorted-lines` files, never to paths on disk or in the manifest. That covers all four points and the scope limit I asked for.
- WB-024 has a matching task that points to the ADR item.
- WB-024 has two new CI acceptance criteria. The first runs on macOS and Linux: `copilot-sdk\index.js` sits next to `copilot-sdk/index.js` and must be refused and named as extra. The second runs on Linux: a name that differs from a manifest path only in case must be refused. Together they catch a key that normalizes `\` or ignores case, either through the extra entry or through the collision rule.
- Fail-closed check. On Windows and macOS, where the file system ignores case, a case-sensitive ordinal comparison can only refuse when names differ (missing plus extra). It never accepts a mismatch. A Unicode normalization difference also refuses. The CI test against real build output on all three systems would catch any false refusal on the real runtime.

Advisories, now closed:
- "A runtime executable is present" is defined the same way in the ADR and in the WB-024 task: any entry (a file, a link or a directory) under any file name the SDK tries, with names compared the way the SDK compares them.
- The spike task records full paths with file names, `.exe` on Windows, and how the SDK compares names. The ADR's "Full search order" item says the same.
- The other-location test now uses a recorder that leaves a marker file. "Never started" means the marker is absent. This is in both the ADR and the acceptance criterion.
- The S1 sentence about whichever issue merges first is removed from WB-024. The same wording remains in ADR line 41 and in WB-024b (spec line 1522). Both are consistent with the merge order (#132 merges first).

Advisories (not blocking; check them in the WB-024 implementation review):
- Recorder control: the other-location test should also start the recorder directly once and see the marker appear. Without that, a recorder that never writes its marker passes the test anyway. This is the same lesson as the SEC-05 control in WB-119.
- Presence probe: on macOS and Windows the SDK's name comparison comes from the file system. The presence check should probe with a call that does not follow links, at the same paths the SDK tries, rather than listing the folder and comparing names ordinally. A link with a missing target still counts as present.
- The acceptance criterion that requires the spike result to be recorded (spec around line 1480) does not repeat the new requirement for full paths and name comparison. The task line covers it.
- Spec line 1447 still ends "#132 adds the PackageReference (S1)". S1 is now the Product Owner ruling (ADR line 41) and no longer the bullet's text. This is a wording issue only.

Process note: the #24 and #132 issue bodies were updated before approval.

#### 6. PO approved spec PRs #147 (merged e779fa1) and #143 (merged ab978b7); PO confirmed SonarCloud S5332 on #138 is a false positive
**By:** Coordinator
**References:** PR #147, PR #143, PR #138, #24, WB-024

On 2026-12-13, Chris Woodruff (Product Owner) wrote: "SonarCloud finding on #138 is a false positive. Approve PR #147 and #143".

These are his WA2 approvals:
- PR #147 was squash-merged as e779fa1. It pins SDK 10.0.405 exactly, adds the WB-027 process-record task and adds the WB-022b block.
- PR #143 was squash-merged as ab978b7. It covers:
  - the launch-time runtime integrity check in WB-024, with an embedded manifest;
  - a separate runtime folder, gated by a spike;
  - strict path comparison;
  - a merge-order rule that WB-024 does not merge before WB-024b;
  - an out-of-scope note for build-time command execution.

The issue bodies of #24, #27, #132 and #146 already match the merged text. The PO also confirmed that SonarCloud shell:S5332 on #138 is a false positive.

#24 can now start, beginning with the spike.

### 2026-12-13: Spec-change PR #147 (SDK 10.0.405 pin, WB-027 process records, WB-022b block): Kane APPROVE at cf9f4de; PO approved, merged as e779fa1
**By:** Kane (review); Coordinator (PO approval, recorded in the PR #143 entry above)
**What:** PR #147 (author Ripley) review. Final verdict: Kane APPROVE at cf9f4de; PO approved under WA2 and it was squash-merged as e779fa1.
**References:** PR #147, PR #141, #27, #146, #140, Ripley, WB-027, WB-022b
**Why:** Read-only review of spec-change PR #147 (Ripley) at head cf9f4de7c68ae10896ad8aead0d5d03187175598, against the PO decision "PO: pin CI to exact SDK 10.0.405...".

Requirements:
- (a) Met. Spec 2.17 adds an SDK row: .NET SDK 10.0.405 exactly, global.json with "rollForward": "disable". The reason given is the analyzer hash guard (WB-012c, #140). Section 0.1 names "10.0.405 exactly (section 2.17)". No other spec text conflicts: there is no latestFeature or feature-band wording left in the spec. global.json (10.0.402/latestFeature) and docs/dev/setup.md on main still differ. The PR body discloses this, and the PO assigned that change to Bishop's #145/#138 revision, so the PR does not create the inconsistency.
- (b) Met. WB-027 gains the task: write the record when the runtime reports processes, update it on change, and clear it only after WB-026's stop confirms every recorded process is gone, on stop, stop-all and shutdown. It also gains the AC: with the fake runtime, the record exists while the session runs and is absent after a clean stop and after shutdown.
- (c) Met. The WB-022b block has M1, owner core, reviewers Ripley and Bishop, and depends on WB-022 and WB-023. Its scope matches PO item 4. Its code references (RegularFile in SquadContext, JournalFiles.OpenRegularForRead, ProcessRecordStore, NotAJournal) exist on main as described. #146 carries go:yes.
- 3.3 is updated: M1 21, total 113, and the note names WB-022b. backlog-map.md has the WB-022b row and an updated suffix note.
- Rebase is met. The merge-base and parent of cf9f4de is caec258 (#141). The diff caec258..cf9f4de touches only spec.md and backlog-map.md, in the hunks above. The #141 text (WB-017 in M1, WB-012c, WB-015b, M0 18) is intact.

Checks:
1. I rebuilt #146 and #27 from their blocks with regen.py and compared them with gh issue view. Both are byte-identical apart from gh's trailing newline. #146 and #27 titles, labels and milestone (M1) match the blocks.
2. Section 1.9, all states, from GitHub: M0 18, M1 21, M2 14, M3 14, M4 15, M5 12, M6 11, M7 8, total 113. This matches Ripley's report. Part 4 has 113 blocks with the same per-milestone counts. Human-owned and conditional totals are 10 and 7, matching the 3.3 table. backlog-map has 113 rows with no differences. No issue on GitHub is missing from the spec, and there are no duplicate numbers. Every issue has exactly one type:, one priority: and one release: label. My blocks.py flags a "human mismatch" on WB-092/094. That is a heuristic artefact of the script (owner role platform with a human label). Those blocks are unchanged from caec258 and their labels match GitHub.
3. There are no other content changes. The only files changed are docs/spec/squad-workbench-spec.md (+41/-4) and docs/spec/backlog-map.md (+2/-1).

Note, not blocking: #27's live body already carries the new WB-027 text ahead of PO approval. If the PO rejects or changes (b), #27 must be reverted. The PR body states this.

Verdict: APPROVE. I found no requirement gaps and no inconsistencies that the PR creates. It still needs PO approval before merge.

### 2026-12-13: WB-024 spike: SDK 1.0.29 cannot start the runtime from its own folder; #24 stopped under WA7; PO ruled Brett spikes a RID-specific App build and the "arguments as a list" AC is reworded via spec-change
**By:** Parker (spike); Coordinator (PO ruling)
**What:** The WA7 hypothesis in ADR-0004 requirement 2 is false: the SDK launches the runtime only from <AppContext.BaseDirectory>/runtimes/<rid>/native/. #24 stopped. The PO answered: Brett spikes a RID-specific App build to keep runtimes/<rid>/native runtime-only; the "arguments passed as a list" AC is reworded through a spec-change.
**References:** #24, #132, #138, #149, PR #149, WB-024, WB-024b, ADR-0004, Brett, Bishop, Ripley, Parker
**Why:** Entries in order:

#### 1. WB-024 spike: SDK 1.0.29 cannot start the runtime from its own folder; #24 stopped under WA7, PO question on #24
**By:** Parker
**References:** #24, #132, #138, #149, ADR-0004, Brett, Bishop, Ripley

The WA7 hypothesis in ADR-0004 requirement 2 is false. The SDK starts the bundled runtime only from <AppContext.BaseDirectory>/runtimes/<portable-rid>/native/ (copilot-runtime[.exe] + runtime.node, or copilot[.exe] + .copilot-explicit-cli). It has no RID fallback and no prebuilds folder. The other routes (CliPath/Connection, COPILOT_CLI_PATH) are refused by SEC-02, and Squad.Agents.AI 2.0.0 adds --allow-all whenever CliPath is set. Recorded in ADR-0004 on draft PR #149 and on #24 (comment 7678474214). The launch-time check and the rest of #24 are not built. #132 must not move the runtime. Options are listed for the PO: make runtimes/<rid>/native runtime-only by relocating the App's other natives; a strict check against an embedded per-output list that also hashes the non-runtime natives; or another approach. Side finding: the SDK passes the arguments as one escaped Arguments string, not ArgumentList, which bears on the AC "arguments passed as a list".

#### 2. PO on WB-024 spike: Brett spikes a RID-specific App build to keep runtimes/<rid>/native runtime-only; reword 'arguments as a list' AC via spec-change
**By:** Coordinator
**References:** #24, #132, PR #149, WB-024, WB-024b, Brett, Ripley

On 2026-12-13 the Product Owner (Chris Woodruff) answered the two questions raised by Parker's WB-024 spike (draft PR #149).

The spike found that the SDK 1.0.29 launches its runtime only from `<AppContext.BaseDirectory>/runtimes/<rid>/native/`. On Linux and Windows the App's Avalonia native libraries share that folder.

**1. Runtime folder.** Brett runs a short spike on a RID-specific App build (`RuntimeIdentifier` set). The aim is that Avalonia, SkiaSharp and HarfBuzz native assets land in the app root, leaving `runtimes/<rid>/native/` with only the Copilot runtime files.
- If the spike succeeds, the strict runtime-only check stands, and WB-024b owns the build change.
- If it fails, the team stops and asks the PO again.
- #24 stays stopped until this result is known.

**2. "Arguments passed as a list".** That acceptance criterion is reworded through a spec-change PR to: no shell, absolute path, arguments escaped by the SDK, verified by a test with hostile characters. The PO approves that PR as usual.

### 2026-12-13: PR #144 (WB-022 journal and process records): Bishop and Ripley REJECT, Kane APPROVE at e35e0d0; Bishop and Ripley APPROVE at cdc2bca
**By:** Bishop, Kane, Ripley (reviews)
**What:** PR #144 review history. Final verdict: APPROVE by Kane (e35e0d0), Bishop and Ripley (cdc2bca). Author Parker; Brett revised (cdc2bca). Kane ruled the child-writer exe (tests/Workbench.JournalWriter) the R10 crash-test mechanism. Ripley deferred RegularFile consolidation to a chore and assigned process-record Write/Clear wiring to WB-027 (both later adopted by the PO; see PR #138 entry 10 and spec PR #147).
**References:** PR #144, #22, WB-022, WB-023, WB-025, WB-026, WB-027, WB-063, WB-064, PR #135, PR #138, PR #142, ADR-0004, R10, T-P6, TB5, A5, FR-23, FR-24, NFR-05, Parker, Brett, Kane, Ripley, Bishop
**Why:** Entries in order:

#### 1. Bishop security review at e35e0d0: REJECT. The journal reader has no size limit, and it accepts content after a line's JSON value. No checklist row is needed for journal confidentiality.
**By:** Bishop
**References:** #22, PR #144, WB-022, WB-026, WB-064, T-P6, TB5, A5, FR-23, FR-24, NFR-05, Parker, Kane, Ripley

Verdict: REJECT at e35e0d094bd9d635b6f6bad210519dea3ce2999c. CI passes on all three systems.

Required changes:
1. The journal reader has no size limit. JournalReader.ReadLines adds bytes to `pending` until it finds a line feed, with no cap on the line or the file, and it keeps every record in memory. A damaged or planted <guid>.jsonl can exhaust memory when FR-23 history is read at startup. Examples: gigabytes with no line feed, or a symlink to /dev/zero. One bad file would then stop the app from starting. ProcessRecordStore has a 256 KB cap; the journal has none. Required: a maximum record size, enforced when writing (AppendEntry refuses or splits larger text) and when reading (a longer line is Corrupt or reported as such, without buffering it). Bound the whole read as well, either with a file size cap or by reading incrementally. Add tests at the limit and one byte over it. Depth is already bounded, because JsonDocument's default MaxDepth is 64 and JsonException is caught for both file kinds.
2. Content after the JSON value on a line is accepted silently. JournalRecord.Parse calls JsonDocument.ParseValue(ref reader) and never checks that the reader consumed the whole line. I probed it: `{"type":"end"} trailing garbage {"x":1}` parses, consuming 14 of 39 bytes. A complete line with two records, or a record followed by garbage, is therefore read as valid. That contradicts the PR's "every complete line is read strictly" and hides damage. Required: after ParseValue, reject any non-whitespace bytes left, with a constant message, and add a test.

Checked and acceptable:
- Confidentiality. EnsureDirectory creates the folder 0700 with mkdir, and missing parents get 0700 too. Every file, including temporary ones, is created CreateNew with UnixCreateMode 0600, so the mode is set with no window. AssertOwnerOnly checks the file and the folder on Unix, and on Windows checks that no allow ACE exists for anyone other than the user, SYSTEM and Administrators. It runs unskipped on all three CI systems.
- Path injection. Every path is Path.Combine(IUserDirectories.Journal, Guid.ToString("D") + a constant suffix). There is no string input, and default/empty ids throw. Listing uses Guid.TryParseExact("D") and also requires the canonical lower-case stem. The header's and the record's sessionId must equal the id taken from the file name. Temporary files (.tmp-<N>) are never listed.
- Atomic header. The header goes to a temporary file opened with CreateNew, then Flush(true), then File.Move with overwrite: false, so an existing journal is never replaced. Process records use the same path with overwrite: true, which replaces a symlink rather than writing through it. Each append is a single unbuffered write plus a flush, and Complete adds an fsync.
- Error text. JournalFormatException and JournalJson messages are constants that name only the path, the line and the property. JsonException is replaced, not wrapped. Unknown property names are not echoed. ReadAll reports IOException by type name only. Nothing logs.
- Process records. Each record holds the pid, the UTC start time ("O", full ticks) and an optional exe path, and pid must be greater than 0. Verification is required downstream. WB-064's task says "confirm it is the same process and not a reused id", and its AC says "A reused process id belonging to an unrelated process is never killed, proven by test". T-P6 assigns this to WB-064, and WB-026 must confirm recorded pids are gone. This PR kills nothing, so it meets the requirement.
- Forged records. Forging one needs write access to the 0700 folder in the user profile (TB5). The threat model (section 8) places a same-user process out of scope.
- The new exe, tests/Workbench.JournalWriter, references Core only. JournalWriterProjectReferencesOnlyCore enforces this with an exact allow-list, and a Rules entry and the SDK-namespace scan cover it too. Its lock file is committed and lists only Core's pinned 10.0.14 transitive packages. It validates its arguments and exits after 5 minutes. It is not part of the product: only Workbench.Tests references it. InternalsVisibleTo Workbench.JournalWriter matches the existing Workbench.Tests entry. Name-based IVT on unsigned assemblies is not a security boundary, and nothing in-process depends on it.
- Checklist row (Parker's question): not needed now. The threat model lists other users on the same machine as a non-goal (section 8, "One person on one machine"). It also places same-user malware out of scope, and A5 is defined as "must not leave the machine", which SEC-13 covers. The owner-only modes are defence in depth, as with WB-020, which also has no row. If the team wants it tracked, Ripley can add one later. It is not a reason to reject.

Advisories (not required):
- WB-064 should not compare start times with exact equality. On Linux, .NET derives Process.StartTime from boot time plus jiffies, so the same process can read differently by small amounts across runs. WB-064 needs a defined tolerance, and the tolerance should stay smaller than any realistic pid-reuse window. Also check the recorded executable against the pinned runtime or fake agent path before killing, rather than treating ExecutablePath as informational only.
- A FIFO or device file named <guid>.processes.json or <guid>.jsonl blocks the open or misreads (stream.Length is 0). It requires write access to the user's profile, so this is defence in depth only. Reject non-regular files before opening, as I advised for WB-020.
- An existing journal folder is not tightened to 0700.
- A crash during the header write leaves a .tmp- file holding header paths. It is 0600 and never read, but it is never cleaned up either.
- The directory is not fsynced after the rename, so durability across power loss is not guaranteed. This is not a security issue.

#### 2. Ripley at e35e0d0: REJECT. The journal design matches the M1 design review and #22, A4 is met, and the logging convention is met. One change is required: the new Workbench.JournalWriter boundary rule forbids GitHub.Copilot and Squad.Agents packages, but the writer must reference Core, and Core takes both packages under ADR-0004. The lock-file guard will therefore fail once WB-024b lands.
**By:** Ripley
**References:** PR #144, #22, WB-022, WB-025, WB-026, WB-027, WB-063, WB-064, PR #138, ADR-0004, Parker, Kane, Bishop

Review of PR #144 (Parker) at head e35e0d094bd9d635b6f6bad210519dea3ce2999c. Read-only. Judged against the M1 design review (section 2 WB-022, R10), the WB-019 advisory A4, the WB-021 Q4 amendment and #22. CI: build-test passes on all three systems, Sonar is clean, MERGEABLE on main 3547d8c.

Accepted:
- Namespaces and file ownership:
  - Everything is in Workbench.Core.Journal under src/Workbench.Core/Journal/, and everything is internal.
  - The ten files from the design review are all present. JournalFiles, JournalJson and JournalFormatException are acceptable helpers.
  - Nothing outside the folder changes except the Core IVT line.
  - AddWorkbenchJournal uses TryAddSingleton for IUserDirectories, which matches SettingsServiceCollectionExtensions.
- Contracts for later issues:
  - WB-025 gets ISessionJournalWriter.AppendEntry and AppendState. It journals only final text, and the remarks say so.
  - WB-027 gets IJournal.Create(JournalHeader.For(session)) and Complete(JournalEnd), and disposing without Complete reads back as an unclean end.
  - WB-026 gets IProcessRecordStore.Write and Clear, and ProcessRecord.TryCapture(pid), which records pid, StartTimeUtc and ExecutablePath per R10 and returns null for an exited or inaccessible process.
  - WB-064 gets ReadAll, which reports unreadable files and never throws or deletes them.
  - WB-063 gets ListSessions and Read, with UnsupportedVersion and NotAJournal kept apart from Corrupt.
  - The layout matches: <Journal>/<id>.jsonl and <id>.processes.json, written atomically and deleted on Clear.
  - Every record is flushed. The header is written by temp file and rename, and Complete fsyncs.
- A4: SessionId is written as Guid "D", and file names are parsed with Guid.TryParseExact, with a canonical round-trip check. Enums are written with ToString() and read by exact name only, so "1" and flag combinations are rejected.
- Logging: the journal logs nothing, so there are no correlation arguments at all. Exception messages name only the file and the line, and a sentinel test proves it. That meets the scalar convention.
- R10 mechanism: a child writer process killed mid-write, plus a test that cuts the file at every byte. The design review left the mechanism to Kane, and Parker asked him to confirm. I accept it architecturally.
- Test-support exe: tests/Workbench.JournalWriter references Core only. It is in the sln, has its own Rules entry and an exact allow-list test (JournalWriterProjectReferencesOnlyCore), and is included in TestSupportSourcesNameNoSdkNamespace. The InternalsVisibleTo for Workbench.JournalWriter is acceptable and follows the Workbench.Tests precedent.

Required change (the only one):
- The Rules entry for Workbench.JournalWriter in ProjectDependencyTests.cs has ForbiddenPackagePrefixes ["Avalonia", "GitHub.Copilot", "Squad.Agents"], copied from FakeAgent. LockFileHasNoForbiddenDirectOrTransitiveDependencies checks transitive lock-file entries.
- ADR-0004 on main ("Pinned where") puts Squad.Agents.AI and GitHub.Copilot.SDK on Workbench.Core, and PR #138 adds them. Because the writer must reference Core, its lock file will contain both packages, and this rule fails as soon as both PRs are on main.
- FakeAgent can forbid them because it references nothing. The writer inherits them by design.
- Fix: remove the GitHub.Copilot and Squad.Agents prefixes from the JournalWriter rule, keep Avalonia, and add a comment that the SDK packages come in through Core. The source scan (TestSupportSourcesNameNoSdkNamespace) keeps SDK namespaces out of the writer's code.
- Merge order: if #138 merges first, the rebase must also add the CopilotRuntimeGuard.targets import to Workbench.JournalWriter.csproj (WBRT019 and the guard-import scan require it) and regenerate its lock file. If #144 merges first, #138 must do the same.

Advisory, not blocking:
- SessionJournal keeps Entries and StateChanges in separate lists, so the order between the two is lost except through their timestamps. WB-044 adds approval records, and WB-063 shows history. Whichever needs the interleaved order should add an ordered record list then. Because the reader is strict, WB-044's new record type needs a reader change, and because nothing has been released, it may stay version 1.
- Comparing ProcessRecord start times should live in one helper used by both WB-026 and WB-064, not as two separate equality checks.

#### 3. Kane review at e35e0d0: APPROVE. The child-writer exe, its Core InternalsVisibleTo and its guard entries are accepted as the R10 mechanism. The kill, cut-line and version evidence holds, and 13 of 13 reader, version and writer mutants are killed.
**By:** Kane
**References:** PR #144, issue #22, WB-022, Parker, Ripley, Bishop, R10, FR-23, FR-24, NFR-05, WB-026, WB-027, WB-064, PR #135

Verdict: APPROVE. PR #144 (WB-022, Parker) at e35e0d094bd9d635b6f6bad210519dea3ce2999c. I judged it against issue #22, spec 2.8, 2.9, FR-23, FR-24 and NFR-05, and the M1 design review (the WB-022 file list and R10). I worked read-only in a fresh scratch worktree with a full solution build.

Local evidence (macOS arm64):
- restore OK
- format exit 0
- Release build: 0 warnings
- `dotnet test --filter-not-trait Category=Live`: 577/577 passed, 0 skipped
- The crash and process-record classes passed 10 out of 10 repeated runs.

CI run 49116480509 passed on all three systems. SonarCloud passed.

Ruling on the crash-test mechanism (R10, my call): accepted.
- tests/Workbench.JournalWriter is a Core-only executable that runs the product writer and is killed by the test. It follows the WB-013 FakeAgent precedent. It is simpler and more faithful than re-launching the xUnit test host in a child mode.
- The InternalsVisibleTo Workbench.JournalWriter in Core is needed, because the journal types are internal. Making them public would widen Core's API, which is worse. The project lives under tests/ and nothing that ships references it.
- The guard entries work. Mutant G1 (JournalWriter references Cli) is killed by the Rules theory and by JournalWriterProjectReferencesOnlyCore. Mutant G2 (an SDK namespace in Program.cs) is killed by TestSupportSourcesNameNoSdkNamespace.
- Main has no pin on Core's InternalsVisibleTo list, so G3 (an extra IVT for App) survives here. PR #135's DiagnosticsSurfaceTests adds that pin, as exactly ["Workbench.Tests"]. Whichever of #135 and #144 merges second must change it to ["Workbench.Tests", "Workbench.JournalWriter"], with Ripley's agreement. That keeps a realistic regression caught.

Kill and cut evidence:
- The crash test kills a real writer while it appends (64 KB lines and 16-character lines). It then asserts that every reported entry is present, intact and in order, and that the process record was left behind.
- It kills W1 (a buffered writer with no per-record flush) and R10 (lines that span read chunks lose their prefix).
- The torn-line case is proven by ALastLineCutAtAnyByteReadsBackWithoutErrorAndLosesOnlyThatLine. It kills R1 (the truncated tail is not reported) and R2 (the tail is parsed as a record). The claim that a kill never splits a write that is already in the kernel is reasonable. Proving the torn tail separately is the right design.
- Probes: a tail cut inside a UTF-8 sequence, and a NUL-padded tail (power loss), both read back with TruncatedTail=true. A header cut short is NotAJournal.

Format version checks: all killed.
- V1: the version check removed.
- V2: older versions accepted (the 0 and -1 cases).
- V3: the format name not checked.
- V4: a missing version defaults to 1.
- V5: the process-record version unchecked.
- R6: a record after the end record allowed.
- S1: unknown properties allowed.

Process-record lifecycle:
- TheRecordIsPresentWhileTheProcessesRunAndAbsentAfterACleanStop uses the real fake agent and its child, with their live start times. It kills P1 (Clear does not delete).
- The writes are atomic (temporary file, then rename). The start time round-trips exactly (checked).
- ReadAll reports unreadable files and does not throw.

Action for the coordinator (not a change to this PR): calling Write on session start and Clear on a clean stop belongs to the session host, which does not exist yet. The PR assigns it to WB-026/WB-027, but neither issue lists that task. Add it to WB-027 (or WB-026), or have Ripley rule where it goes, so that the second half of the WB-022 task "updated on start and cleared on clean exit" is tracked.

Advisories (not asked for by the issue, spec or decisions):
- A1. The reader is less strict than its documentation says.
  - JsonDocument.ParseValue reads only the first value on a line. `{...}garbage` and two objects on one line are both accepted, and the second object, which may be an end record, is silently dropped. A CRLF line is also accepted.
  - Check that the reader consumed the whole line, or soften the "read strictly" wording.
- A2. Each state change is validated on its own. A break in the chain (the next record's `from` is not the previous record's `to`) is accepted, and so are entry sequence numbers that go backwards.
- A3. JournalFiles.EnsureDirectory does not tighten an existing folder. A pre-existing 0755 journal folder stays 0755 (probed). The files are still 0600.

#### 4. Bishop re-review at cdc2bca: APPROVE (final). Both required items are closed. Adopting #142's RegularFile may wait.
**By:** Bishop
**References:** PR #144, WB-022, PR #142, WB-023, Brett, Parker

Verdict: APPROVE at cdc2bca118b7dd77f9e11da8df54de269223a81d (CI 49142696886 succeeded on this SHA).

Item 1, the unbounded reader, is closed.
- JournalReader.ReadLines buffers at most MaxRecordBytes (1 MiB) of a line, complete or partial. It counts total bytes and stops at maxFileBytes (64 MiB) even when the file grows after the open. Memory is bounded whatever the file type.
- The writer refuses records over 1 MiB (JournalRecord.Line). It also refuses process records over 256 KiB (ProcessRecordStore.Serialize). It never writes a file its own reader would refuse.
- OpenRegularForRead refuses a final-component link (LinkTarget), a directory, a reparse point and a size of 0. After the open it checks the stream again: it must be seekable, non-empty and within the cap. ProcessRecordStore.ReadCapped uses it as well. A shrink between the length check and ReadExactly raises EndOfStreamException, an IOException that ReadAll reports.

Attacks probed on macOS (this machine):
- A FIFO reports st_size 0 on both lstat and stat, even with 5000 bytes buffered and a writer holding it open. Char devices (/dev/zero, /dev/random, /dev/null, /dev/tty, /dev/stdin) and the block device /dev/disk0 all report 0. Linux pipefs and devtmpfs report 0 too. No FIFO or device was found that passes the size check.
- A FIFO with a nonzero size would in any case need an open writer, so open() would not block, and CanSeek=false would then refuse it.
- /dev/zero read by its own path is refused (size 0) and is covered by a test. A link to /dev/zero is refused (LinkTarget).
- A sparse file over 64 MiB is refused before anything is read. A sparse file under 64 MiB is all zeros with no line feed, so it fails TooLarge at 1 MiB buffered.
- FileAttributes.Device is never set by .NET on Unix, so that part of the mask does nothing there. The refusal comes from the size check. This is harmless.

TOCTOU and symlinks in the folder path: these are real and out of scope.
- A swap to a FIFO between lstat and open blocks the open, because there is no O_NONBLOCK. A symlink in a parent of the journal folder is followed, and EnsureDirectory chmods the target.
- Both need write access to the 0700 journal folder or to the user's profile. That means a process running as the user. Threat model TB5 (journal is trusted, user profile) and section 8 (malware or a process running as the user) put that out of scope. The remark on OpenRegularForRead states this window honestly.
- An agent command could do it only after a human "Allow once", which section 8 also puts out of scope.

#142 RegularFile: this may be deferred and is not required for #144. #144's branch is behind main and does not contain it. RegularFile lives in SquadContext under WB-023/SEC-14 (repository content, an in-scope attacker). The journal is TB5. Advisory, not a merge condition: when startup recovery reads journals unattended, move RegularFile to a shared place and use it in OpenRegularForRead. That closes the blocking-open race on Unix and leaves one implementation of the check.

Item 2, trailing content, is closed. JournalRecord.Parse uses ParseValue, then requires BytesConsumed == line.Length. Tests cover a trailing space, CR, garbage, a second record and an end record on the same line, plus a CR after the header. ProcessRecordStore uses JsonDocument.Parse, which already rejects trailing non-whitespace. Whitespace there is benign: a single JSON document, written atomically.

#### 5. Ripley re-review at cdc2bca: APPROVE (final). RegularFile consolidation deferred to a follow-up chore; process-record Write/Clear wiring is owned by WB-027, whose body needs a task and an AC.
**By:** Ripley
**References:** PR #144, WB-022, WB-023, PR #142, WB-025, WB-026, WB-027, WB-064, ADR-0004, Brett, Bishop, Kane

Verdict: APPROVE PR #144 (WB-022) at head cdc2bca118b7dd77f9e11da8df54de269223a81d. CI is green on macOS, Ubuntu and Windows, and SonarCloud passes. The PR merges cleanly onto origin/main e679dbe (#142), and #142 touches none of the PR's files.

Required item (JournalWriter boundary rule): met.
- In ProjectDependencyTests.Rules, Workbench.JournalWriter now forbids only "Avalonia". It also forbids the App, Cli and Tests projects. A comment cites ADR-0004 and the TestSupportSourcesNameNoSdkNamespace scan, which now includes the JournalWriter sources and asserts that its Program.cs is scanned.
- ProjectsThatReferenceCoreForbidNoPackageCoreMayTake checks every ruled project that references Core, except Core itself. Each forbidden package prefix must also be in Core's own forbidden list.
  - Today: Cli forbids Avalonia (allowed). JournalWriter forbids Avalonia (allowed). FakeAgent does not reference Core, so the check skips it.
  - Against e35e0d0's rule it would flag GitHub.Copilot and Squad.Agents, as Brett reports.
  - Advisory only: the test has no "at least one dependent checked" assertion. DependentLockFilesRecordCoreAsCoreDeclaresItself covers that case.

Architecture check: the contracts that WB-025, WB-026, WB-027 and WB-064 depend on are unchanged or extended compatibly.
- IJournal.Read, IProcessRecordStore (Write/Clear/Read/ReadAll) and ISessionJournalWriter keep the same signatures. Their documented exceptions widen:
  - JournalFormatException now also covers non-regular and too-large files.
  - JournalRecordTooLargeException is an ArgumentException subtype, thrown before anything is written.
- JournalProblem.TooLarge = 3 is an added enum member. Existing values keep their numbers, and no consumer exists yet.
- ProcessRecordStore:
  - ReadAll still turns JournalFormatException into UnreadableProcessRecord, now carrying TooLarge where it used to say Corrupt, so one bad file still cannot hide the others from WB-064.
  - Read still returns null for a missing file. OpenRegularForRead throws FileNotFoundException for a missing file or folder.
  - Write now refuses a record over the 256 KB limit that Read enforces. That is roughly 800 processes, so it does not constrain WB-026 or WB-064.
- Notes for downstream implementers (no change to this PR):
  - WB-025: AppendEntry refuses an entry whose record exceeds 1 MiB with JournalRecordTooLargeException. WB-025 must catch it and record a system entry or a truncated entry, because its own task says never to fail the session.
  - WB-027: the same applies to an AppendState with a very large Reason.

Follow-up 1 (should RegularFile from #142 replace OpenRegularForRead?): yes eventually, but not in this PR.
- Why consolidate: one safe-open primitive for Core. On Unix the check moves to the handle (O_NOFOLLOW|O_NONBLOCK plus fstat), which removes the path-to-open window and the zero-size heuristic for FIFOs.
- Why not a drop-in swap now:
  - RegularFile lives in Workbench.Core.SquadContext.
  - Its Windows path opens with FileShare.Read only, while the journal reader needs ReadWrite|Delete to read a journal that is still being written.
  - Its API returns SafeFileHandle? and takes the caller's FileAttributes.
  - The swap therefore needs a share-mode parameter and a move to a shared namespace (for example Workbench.Core.IO). That is a cross-component change to WB-023 code, which this PR should not carry.
- Why deferral is acceptable: the current path-based check sits inside threat model section 8 (a swap needs a same-user process), the same residual window RegularFile accepts on Windows. That makes it a hardening follow-up, not a gap in WB-022's acceptance criteria.
- Action: open a type:chore issue in M1 or M2 (owner core, reviewers Ripley and Bishop): "Move RegularFile to a shared namespace, add a share-mode parameter, and use it for journal and process-record reads".

Follow-up 2 (who calls process-record Write on start and Clear on a clean stop): WB-027 owns it.
- WB-027 is the only one of the two that depends on WB-022, and it owns start, stop and stop-all orchestration.
- WB-026 depends on WB-024 and WB-013, not WB-022. Its "recorded process id" means the pids the session holds from the runtime (WB-024), which WB-027 also persists.
- WB-027's body has no process-record task, so it needs a spec-change (spec block plus issue body, through Ripley):
  - Task: write the session's process record once the runtime reports its processes, update it when that set changes, and clear it only after WB-026's stop confirms every recorded process is gone (on stop, stop-all and shutdown).
  - AC: with the fake runtime, the process record exists while a session runs and is absent after a clean stop and after shutdown.
- WB-026's body is unchanged. WB-064 keeps reading and clearing records left by a crash.

### 2026-12-13: PR #148 (WB-022b, #146 shared RegularFile safe-open): Ripley APPROVE, Bishop and Kane REJECT at cf6bc6c; Bishop and Kane APPROVE at 09be94d
**By:** Ripley, Bishop, Kane (reviews)
**What:** PR #148 review history. Final verdict: APPROVE by Ripley (cf6bc6c), Bishop and Kane (09be94d, Lambert's revision). Author Parker. Journal FIFO tests carry Category=WB-022b, not a SEC-14 trait. Main later shows #148 merged as 67ccb42 (per the PR #138 entry 13 and PR #145 entry 9 reviews).
**References:** PR #148, #146, WB-022b, PR #144, WB-022, WB-023, PR #142, WB-025, WB-026, WB-027, WB-064, SEC-14, Parker, Lambert, Ripley, Bishop, Kane
**Why:** Entries in order:

#### 1. Ripley at cf6bc6c: APPROVE. RegularFile moves to internal Workbench.Core.IO with a share-mode parameter. Journal and process-record reads go through it. The downstream contracts and the guard files are unchanged.
**By:** Ripley
**References:** PR #148, #146, WB-022b, PR #144, WB-022, WB-023, PR #142, WB-025, WB-026, WB-027, WB-064, SEC-14, Parker, Bishop

Verdict: APPROVE PR #148 (Parker) at head cf6bc6c5d14225fefde5215d4fe28863a555fa2b. This was a read-only review against my #144 re-review ruling (Follow-up 1), #146 and the WB-022b spec block (merged in #147).

CI: build-test passed on macOS, Ubuntu and Windows, and SonarCloud passed. The merge base is caec258. origin/main (ab978b7) has moved on, but none of the newer commits touch the PR's files, and merge-tree reports a clean merge.

Scope: 5 files.
- RegularFile.cs is renamed from SquadContext/ to IO/.
- JournalFiles.cs and ProjectFile.cs are modified.
- JournalSafeOpenTests.cs is new.
- ProjectFileTests.cs only gains a using line.
- No csproj, props, sln, lock file, IVT or Architecture/* test changed. That is correct: the architecture guards check project and package boundaries and the Runtime.Copilot namespace pairing, and none of them lists Core namespaces.

Namespace and visibility: met.
- RegularFile is in Workbench.Core.IO and stays internal static, as my ruling and #146 named.
- Callers: ProjectFile.ReadAsync uses FileShare.Read, so its behaviour is unchanged. JournalFiles.OpenRegularForRead uses ReadWrite|Delete, and JournalReader.Read and ProcessRecordStore.ReadCapped both call it.
- No other copy of the safe-open logic is left in Core.

Contracts for WB-025, WB-026, WB-027 and WB-064: unchanged.
- IJournal, IProcessRecordStore, ISessionJournalWriter, JournalReader, ProcessRecordStore, JournalFormatException and JournalProblem are not in the diff.
- OpenRegularForRead keeps its signature and its documented exceptions:
  - FileNotFoundException for a missing file. On Unix, RegularFile now maps ENOENT to it.
  - NotAJournal for a file that is not regular or is empty.
  - TooLarge.
- ProcessRecordStore.Read still returns null when the file or folder is missing (ENOENT). ReadAll still reports unreadable files instead of throwing.
- ProjectFile: the new FileNotFoundException is an IOException, and the existing catch turns it into ProjectFileUnreadable, so WB-023 behaviour is unchanged. Only a using line changed in ProjectFileTests.

Unix design: the check moves onto the handle (O_NOFOLLOW|O_NONBLOCK|O_NOCTTY|O_CLOEXEC, then fstat). The empty-file refusal remains, but as a format rule, so the zero-size heuristic is no longer what refuses a FIFO. The new tests pin this: a non-empty file that fstat reports as a FIFO is refused. On Windows the attribute pre-check stays, which is the residual window the threat model accepts in section 8. The concurrent-read test runs on every OS.

Advisory, not blocking:
- On Unix, when a folder in the path is a regular file (ENOTDIR), ProcessRecordStore.Read and JournalReader now throw IOException ("errno 20").
- Before this PR, and on Windows today, the FileInfo path gave FileNotFoundException, so Read returned null.
- Workbench never creates that layout, Write would fail on it too, and IOException already escaped Read for other I/O errors. So this is not a contract break.
- If WB-027 or WB-064 ever needs the platforms to match here, map ENOTDIR alongside ENOENT in RegularFile.

#### 2. Bishop security review at cf6bc6c: REJECT. The only required change is the SEC-14 trait on the journal tests. The code is sound.
**By:** Bishop
**References:** #148, #146, WB-022b, #144, Parker, Ripley

Verdict: REJECT at cf6bc6c. There is one required change, and it is in the tests. I found no security defect in the code.

Required change:
- JournalSafeOpenTests carries [Trait("Security", "SEC-14")] on AFifoNamedAsAJournalFileIsRefusedByTheHandleCheckWithoutBlocking and on ANonEmptyFileWhoseHandleIsNotRegularIsRefused. SEC-14 says a repository config file selects only an agent or model (T-R7, A3/A6). Journals and process records are app-owned files (TB5). The issue calls this hardening against a threat that threat model section 8 puts out of scope, and no SEC requirement or checklist row covers them. Checklist line 11 makes the trait the evidence index: grep 'SEC-14' is how WB-047 and WB-061 find proof. These tests would count as SEC-14 evidence without proving SEC-14. Fix: remove the SEC-14 trait from both theories, or replace it with a trait that is not a SEC trait (for example Category=WB-022b). Do not add a SEC-14 checklist row for journals. If the team wants app-file FIFO hardening tracked, that needs its own threat or requirement row, through Ripley and spec-change.

Verified (no change needed):
1. Unix TOCTOU and FIFO blocking are closed. I re-ran probes on macOS arm64 in a scratch worktree, through JournalFiles.OpenRegularForRead.
   - Static cases. A FIFO with no writer, /dev/zero, /dev/tty, a symlink to /dev/zero, a symlink to a FIFO, a dangling symlink, a directory, a listening Unix socket and an empty file were each refused as NotAJournal within 10 s. Over the limit gave TooLarge. A missing file or a missing parent gave FileNotFoundException.
   - Swap races, 8 s each. A rename loop swapped a regular file with a FIFO: 123k reads ok, 2.3k refused, 0 blocked, 0 returned non-regular content. A second loop swapped it with a symlink to /dev/zero: 40k ok, 275k refused, 0 other.
   - Control. A naive path check (lstat, then open, then check the handle) under the same harness opened a FIFO after the check passed 53 to 70 times per run, so the harness does hit the window. The handle check closes it: the type and the length both come from the fd that is then read.
2. FileShare does not weaken ProjectFile. It is an internal parameter with two callers. ProjectFile passes FileShare.Read, so its Windows File.OpenHandle call is unchanged. On Unix the share mode is not used, the same as before (no flock on the fd path).
3. An unsupported Unix platform fails closed. When UnixPlatform.Current is null, the read throws IOException before any open. Bound() turns an unbound open or fstat into IOException. An fstat failure throws after the handle is disposed. ProcessRecordStore.ReadAll lists each record as unreadable (Corrupt), and no PIDs are acted on. Cost: journals are now unreadable on linux-arm32, BSD and similar platforms. These platforms are not supported, so failing closed is acceptable.
4. The full suite at cf6bc6c passes, except 3 architecture tests that need the full solution build, which I did not do. JournalCrashTests (64 KB entries) failed once while my CPU-heavy race probes ran in parallel (the journal went over 64 MB before the kill) and passed when run alone. That is environmental and not caused by this PR.

Advisory (not security, for Ripley): when a parent path component is a regular file, open returns ENOTDIR. RegularFile maps it to IOException, where the old code gave FileNotFoundException. So ProcessRecordStore.Read(id) throws instead of returning null when the journal folder is a file (Copilot review r4905693307). This is fail-safe but drifts from the "FileNotFoundException for a missing file" contract the issue asked to keep. O_NOFOLLOW guards only the last path component, as the lstat check did before. Parent links are under the app's 0700 journal folder and out of scope.

#### 3. Kane at cf6bc6c: REJECT. If O_NONBLOCK is removed, the new fake-fstat test hangs the test run instead of failing it.
**By:** Kane
**References:** #146, #148, WB-022b, Parker

Verdict: REJECT at head cf6bc6c.

Required change (one, test-only): in tests/Workbench.Tests/Journal/JournalSafeOpenTests.cs, FifoStatCalls.FStat opens the real FIFO with the production open flags (_flags). Mutation: I removed O_NONBLOCK (0x4) from the macOS OpenFlags in RegularFile. ANonEmptyFileWhoseHandleIsNotRegularIsRefused then blocked forever inside the fake's open() of a FIFO with no writer. My watchdog killed it after 75 s, and MTP's --timeout 90s did not stop it. With all of JournalSafeOpenTests filtered in, the run hung for more than 3 minutes. In CI the job would hang until timeout-minutes: 30 and report no results. The two existing FIFO tests in JournalLimitTests and ProjectFileTests, and the new FIFO test, all fail within 5 to 10 s under the same mutation. The new test is the only one that hangs. Fix: open the FIFO in the fake with its own fixed flags, always including O_NONBLOCK (for example _flags | nonBlock), or run the read under the same fail-fast wrapper (ReadFailsFast). A test must fail on this regression, not hang.

Everything else checked and passing:
- Build: fresh worktree, locked restore, dotnet format --verify-no-changes, Release build with warnings as errors (0 warnings). Tests: 986 passed, 0 failed, 0 skipped. CI (merge commit) passed on macOS 1051, Ubuntu 1051 and Windows 1045, 0 skipped. All 5 new tests ran and passed on all three OSes (trx checked).
- AC1: RegularFile is in Workbench.Core.IO (internal). ProjectFile reads through it with FileShare.Read. JournalReader and ProcessRecordStore read through JournalFiles.OpenRegularForRead, which calls RegularFile with ReadWrite|Delete.
- AC2: the FIFO test asserts a single open with O_NONBLOCK and O_NOFOLLOW, exactly one fstat, and NotAJournal within 10 s. Mutation fstat->return true: the FIFO test still passes (CanSeek catches it), but both ANonEmptyFileWhoseHandleIsNotRegularIsRefused cases fail, along with the existing directory cases and the ProjectFile special-file test. The fake-fstat case isolates the handle check from the file's size. Mutation drop O_NONBLOCK: the FIFO test fails at 10 s (good), but see the required change above.
- AC3: AJournalCanBeReadWhileAnotherHandleIsWritingIt reads while the writer is open (the writer shares Read only, so a reader asking FileShare.Read gets a sharing violation on Windows), and moves the file while a reader is open (needs FileShare.Delete on Windows). Mutations to FileShare.Read and to FileShare.ReadWrite pass on macOS, as expected because Unix enforces no sharing. They are caught only by the Windows CI job, which runs this test (trx: Passed). I could not run them on Windows myself.
- AC4: the only change to existing tests is `using Workbench.Core.IO;` in ProjectFileTests.cs. No other test file is touched. No skips.
- Note, not blocking: on Unix, ENOTDIR (a path component is a file) now surfaces as IOException where it used to be FileNotFoundException.

#### 4. Bishop security re-review at 09be94d: APPROVE (final). The SEC-14 item is closed, and the ENOTDIR mapping hides no refusal that matters for security.
**By:** Bishop
**References:** #148, #146, WB-022b, Lambert, Ripley, Parker

Verdict: APPROVE at 09be94d. The REJECT at cf6bc6c had one required change, and it is closed. I need no further changes.

1. SEC-14 item: closed. Both JournalSafeOpenTests theories now carry [Trait("Category", "WB-022b")]. The class doc no longer names SEC-14. Since merge base caec258, the PR adds no Trait("Security", ...) and no checklist.md or threat-model change. The only file in the PR that still mentions SEC-14 is the summary of the shared primitive RegularFile: "(WB-023, WB-022b, SEC-14)". That is accurate, because the same primitive is the SEC-14 control for .squad-workbench.json through ProjectFile. It is a code comment and not a SEC trait, so grep on the trait index gives no journal evidence. If the team wants it cleaner, it could read "(WB-023 and SEC-14 for the project file; WB-022b)". That is optional.

2. ENOTDIR mapped to FileNotFoundException: safe. ENOTDIR (20 on macOS and Linux) comes back only when open() fails while resolving a parent path component. The final component is never opened, so no fd exists and no byte is read. It cannot hide a FIFO, device or link at the final component. Those still reach O_NOFOLLOW (ELOOP gives null) or the fstat check on the handle (NotAJournal). Effect for each caller:
   - Journal.Read reports "no journal".
   - ProcessRecordStore.Read returns null, so no PID is acted on. This fails safe.
   - ProjectFile catches IOException, and FileNotFoundException is a subclass, so it keeps its "unreadable, ignored" warning. Its behavior is unchanged.

3. Fake fstat: FifoStatCalls.FStat opens the real FIFO with its own O_NONBLOCK | O_NOFOLLOW, not the flags of the code under test. The theory now also checks that the single open of the file under test carried O_NONBLOCK and O_NOFOLLOW. The per-platform values are right: macOS 0x4/0x100, Linux x64 0x800/0x20000, Linux arm64 0x800/0x8000.

4. Probes re-run on macOS arm64 at 09be94d, through JournalFiles.OpenRegularForRead, using a temporary probe test in a scratch worktree (since removed).
   - Static cases. Each of these was refused as NotAJournal: a FIFO with no writer, /dev/zero, /dev/tty, a symlink to /dev/zero, a symlink to a FIFO, a dangling symlink, a directory and an empty file. A regular file read back.
   - Missing files. A missing file and a missing parent gave FileNotFoundException.
   - Parent is not a folder. A parent that is a file, a FIFO, /dev/zero, a symlink to /dev/zero or a symlink to a FIFO, plus a trailing slash on a regular file, all gave FileNotFoundException with no block.
   - Swap races, 4 s each, 0 blocked and 0 non-regular content in all three:
     - a regular file swapped with a FIFO: 2683 ok, 3026 refused, 12396 missing.
     - a regular file swapped with a symlink to /dev/zero: 3805 ok, 6674 refused, 13966 missing.
     - a parent folder swapped with a regular file: 3499 ok, 17650 missing.
   - Tests. JournalSafeOpenTests and ProjectFileTests passed 38/38 locally with SDK 10.0.405. CI is green on macOS, Windows and Ubuntu, and Sonar passes. mergeStateStatus is CLEAN.

Environment note: my first probe run in the reused worktree showed IOException for the ENOTDIR cases. That build had just failed on analyzers, and the incremental rebuild likely picked up a stale Core binary from cf6bc6c. A clean rebuild at 09be94d gave FileNotFoundException, which matches the PR's test and CI. After reusing a worktree across PR heads, rebuild before trusting probe results.

Residuals (unchanged, out of scope): on Windows a window remains between the attribute check and the open (out of scope under the threat model). O_NOFOLLOW guards only the final path component, and parent components sit inside the app's 0700 journal folder.

#### 5. Kane re-review at 09be94d: APPROVE (final). The O_NONBLOCK mutation now fails fast instead of hanging, and the ENOTDIR mapping is covered by a test that catches its removal.
**By:** Kane
**References:** #148, #146, WB-022b, Lambert, Bishop, Parker

Verdict: APPROVE at head 09be94d. This supersedes my REJECT at cf6bc6c.

Verified locally (macOS arm64, fresh detached worktree at 09be94d, CONTRIBUTING CI steps):
- Locked restore OK. dotnet format --verify-no-changes is clean. The Release build has 0 warnings and 0 errors. Tests: 987 passed, 0 failed, 0 skipped (986 at cf6bc6c plus the new ENOTDIR fact).
- Mutation 1: I removed O_NONBLOCK (0x4) from the macOS OpenFlags in RegularFile and ran the full suite. Nothing hung, and the whole run took 22 s. 7 tests failed. ANonEmptyFileWhoseHandleIsNotRegularIsRefused (journal and process record) failed in about 100 ms on the new open-flags assertion. The fake no longer blocks because it opens the FIFO with its own nonBlock|noFollow flags, and the read now runs under ReadFailsFast. The other failures were both AFifoNamedAsAJournalFile cases, both JournalLimitTests FIFO cases and the ProjectFile special-file test, each at 5 to 10 s.
- Mutation 2: I mapped only ENOENT, not ENOTDIR, to FileNotFoundException. Exactly one test failed: AJournalFileUnderAFolderThatIsAFileIsMissing (expected FileNotFoundException, actual IOException errno 20). The test also asserts that Processes.Read returns null, which covers the Copilot r4905693307 contract drift.
- CI run 49152148852 is on headSha 09be94d. Totals: ubuntu 1052, macOS 1052, Windows 1046, all passed, 0 skipped. That is +1 on each OS against cf6bc6c (1051/1051/1045), so the new fact runs on all three. On Windows it reaches FileNotFoundException through the info.Exists check in OpenRegularForRead.

No test weakened. The tests changed between cf6bc6c and 09be94d in four ways. (a) The trait changed from Security=SEC-14 to Category=WB-022b on both theories, as Bishop required; no SEC-14 trait remains under tests/Workbench.Tests/Journal. The SEC-14 mention left in the RegularFile doc comment is correct, because RegularFile also serves ProjectFile. (b) Assert.Throws became await ReadFailsFast, which is stricter because it adds a 10 s bound. (c) A single open with O_NONBLOCK and O_NOFOLLOW is now asserted, which is new coverage. (d) The fake no longer reuses production flags. Against origin/main, the only existing test touched is still the one-line using in ProjectFileTests.cs. There are no skips.

Process note: the scratch path scratchpad/pr148 was in use by another agent (Bishop's BishopProbe.cs appeared there while I worked). One of my `git checkout -- src` reverts ran in that directory at 14:21:35 and may have reset a src edit of theirs. My ENOTDIR result comes from a separate worktree, kane-pr148-09be94d, which I have since removed. My first ENOTDIR attempt in pr148 did not build and is discarded.

### 2026-12-13: Spec-change PR #150 (WB-024 launch ACs, SEC-04 bounded exception): Bishop REJECT at 51078d8, APPROVE at e5e8aec; PO approved, merged at e5e8aec
**By:** Bishop (reviews); Coordinator (PO approval)
**What:** PR #150 review history. Final verdict: Bishop APPROVE at e5e8aec (Kane's revision of Ripley's PR); PO approved and it was squash-merged at e5e8aec. WB-024's launch ACs now require no shell, an absolute path, the started file being copilot-runtime[.exe] or copilot[.exe], the exact SDK 1.0.29 argument set, and a hostile-character test on all three CI OSes with a native Windows recorder. SEC-04 gains a bounded exception for the SDK-owned launch, valid only while Connection is refused.
**References:** PR #150, PR #149, #24, WB-024, SEC-04, ADR-0004, docs/security/threat-model.md, docs/security/checklist.md, Ripley, Kane, Parker, Bishop
**Why:** Entries in order:

#### 1. Bishop at 51078d8: REJECT. The hostile-character test misses the Windows escaper cases. SEC-04 and checklist row Sec04_AgentLaunch_UsesNoShell must change in the same PR.
**By:** Bishop
**References:** PR #150, PR #149, WB-024 (#24), SEC-04, Ripley, Parker

Verdict: REJECT at 51078d8c4a4d0bbea00e4561d611c735d3885f78.

Context (draft PR #149 ADR text): SDK 1.0.29 starts the runtime through ProcessStartInfo with UseShellExecute=false and an absolute FileName. It builds Arguments as one string with ProcessArgumentEscaper.Escape. The arguments are fixed: --headless --no-auto-update [--log-level <level>] --stdio [--auth-token-env COPILOT_SDK_AUTH_TOKEN] [--no-auto-login] [--session-idle-timeout <n>], placed after any Connection.Args. The adapter refuses a non-null Connection. So in production, no untrusted value reaches the command line. The real compensating control is that fixed argument set. The escaper is a second line of defence.

Required changes:
1. Strengthen the hostile-character test in the WB-024 AC.
   a. Add backslash cases. The classic Windows escaper bugs are backslashes before a quote (a\"b, a\\"b), a trailing backslash (C:\dir\), and runs of backslashes before the closing quote. Also add an empty-string argument, a tab, and a lone double quote. Add ^ % ! & | < > as well. They only matter under cmd.exe, so they cost nothing and show no shell is involved.
   b. Require the test to run on windows-latest, with a native .exe recorder whose argv comes from the standard MSVC/UCRT command-line parser. On Unix, .NET splits the Arguments string again with its own parser, so a Unix-only pass proves nothing about Windows. On Windows, the child parses the string itself.
   c. Add to the launch-inspection test: the recorded arguments equal the expected fixed SDK set exactly, with no element coming from repository, model or user input. The existing Sec02 check only catches permission flags.
   d. Assert that the started file is copilot-runtime.exe or copilot.exe, a PE executable, never .cmd, .bat or .js. A .cmd or .bat would be run through cmd.exe, so the BatBadBut class of attack would apply. A .js would mean node resolved from PATH.
2. SEC-04 (spec line 378) needs a clause in this PR. Right now SEC-04 is a normative rule that WB-024 cites and does not meet. That is a known gap, and the WB-061 review and the checklist would flag it as non-compliant. Suggested clause: "except the Copilot runtime start owned by the SDK (WB-024). There, the arguments are a fixed SDK set with no untrusted value, and the SDK's escaping is proven by WB-024's hostile-character test on every CI OS". The exception must be bounded to that launch and to Connection being refused.
3. Change docs/security/checklist.md in the same PR. Row Sec04_AgentLaunch_UsesNoShell (line 90) still says "with an argument list", and the SEC-04 section and row headings (lines 23 and 81) say "argument list". After merge, the checklist would claim a property the test no longer proves. The fix is a few lines and should land together with the spec change.

What is right: the AC still requires no shell, an absolute path and the runtime-folder assertion. The ADR paragraph matches the spike. The 1.9 counts are unchanged.

#### 2. Bishop at e5e8aec (Kane revision): APPROVE (final). All four items from the 51078d8 REJECT are met. Threat-model line 147 is a short label for SEC-04 and is not a gap.
**By:** Bishop
**References:** PR #150, WB-024 (#24), SEC-04, ADR-0004, Kane, Ripley, docs/security/threat-model.md, docs/security/checklist.md

Verdict: APPROVE at e5e8aecaad98599ddbe26c553d27f7cd0e386c7e.

Items from the 51078d8 REJECT:
1a. Hostile-character inputs: closed. The list covers a\"b, a\\"b, the trailing backslash C:\dir\, runs of 2, 3 and 4 backslashes before the closing quote, the empty argument, a tab, a lone ", and each of ^ % ! & | < > (alone and inside a longer argument), plus quotes, spaces, newlines and values shaped like --. Spec line 1582, issue #24 line 60 and the checklist row agree.
1b. Windows test: closed. It runs on windows-latest with a native .exe recorder that uses the MSVC/UCRT parser. The AC states why a Unix pass proves nothing about Windows.
1c. Fixed argument set: closed. The arguments must equal SDK 1.0.29's set exactly and in order, with nothing before or after it. Each optional value is a constant of the adapter. An SDK change fails the test until the AC, SEC-04 and ADR-0004 are updated.
1d. Started file: closed. It must be copilot-runtime or copilot (.exe and PE on Windows), never .cmd, .bat or .js. It must also sit inside the folder that the launch-time check verified.
2. SEC-04 (spec line 378): closed. The exception is bounded to the SDK-owned Copilot start, and only while a non-null Connection is refused. No shell and an absolute path still apply. The compensating controls are named, and every other launch gets no exception.
3. Checklist: closed. Row 23 names the exception. A paragraph under the SEC-04 heading (line 85) states it. Sec04_AgentLaunch_UsesNoShell is reworded, and the two new rows map to the two compensating controls. ADR-0004 and the issue #24 body match the spec.

Threat model line 147 (the PO item): not a gap. That row is a label in the SEC-to-threat mapping table. The binding text is spec SEC-04, and WB-061 judges compliance from SEC-04 and the checklist, which both now carry the exception. The label is stricter than the rule, not looser. T-P1 is still mitigated on the agent launch, because no untrusted value reaches that command line. The same goes for the checklist section heading at line 81: the exception paragraph sits directly under it. Optional tidy-up, not required: append "(bounded exception: SDK-owned agent launch, WB-024)" to threat-model line 147 and checklist line 81.

Non-blocking notes:
- Checklist gaps row (line 232) says WB-024 has no AC that tests "without a shell". That was already stale before this PR and is more stale now. Fix it at the next checklist pass.
- At review time, the windows-latest build-test check had no conclusion. The PR changes only docs, so this does not affect the verdict.
- For WB-024's implementer: if tests/Workbench.Recorder is a .NET apphost, its argv on Windows comes from the CRT wmain parse. That satisfies "MSVC/UCRT parser", but the test should assert it gets the raw argv and not a re-split of GetCommandLine.

#### 3. PO approved and merged spec PR #150 (WB-024 launch ACs, SEC-04 bounded exception)
**By:** Coordinator
**References:** PR #150, #24, WB-024, SEC-04

On 2026-12-13 the Product Owner, Chris Woodruff, approved PR #150. It was squash-merged at e5e8aec.

**WB-024 acceptance criteria now require:**
- no shell and an absolute path;
- the started file is `copilot-runtime[.exe]` or `copilot[.exe]`, and never a `.cmd`, `.bat` or `.js` file;
- the arguments equal SDK 1.0.29's fixed set exactly;
- a hostile-character test on all three CI operating systems, using a native Windows recorder.

**SEC-04** gains a bounded exception for the launch the SDK owns, valid only while `Connection` is refused.

**The checklist and ADR-0004** are updated to match.

**Reviews:** Bishop approved after Kane's revision; Ripley wrote the PR.

### 2026-12-13: WB-024b RID spike (PR #151): yes, a RID-specific build keeps runtimes/<rid>/native runtime-only; Ripley REJECT at 09d9658, APPROVE at c57aea0; PO set the supported build RIDs to osx-arm64, linux-x64, win-x64, win-arm64
**By:** Brett (spike); Ripley (reviews); Coordinator (PO ruling)
**What:** Spike result: with RuntimeIdentifier set, Avalonia/SkiaSharp/HarfBuzz/ANGLE natives land in the app root and runtimes/<rid>/native/ holds only the Copilot runtime. Final verdict on PR #151: Ripley APPROVE at c57aea0 (Kane's revision); test projects can also be RID-specific, so WB-024b keeps the strict runtime-only check with no spec change to strictness. PO ruling: supported build RIDs are osx-arm64, linux-x64, win-x64 and win-arm64; osx-x64 (Intel Mac) is dropped. Ripley raises one spec-change PR (items listed in entry 4). Brett owns the WB-024b move PR ("Closes #132"); order is #138, then the move PR, then #24.
**References:** PR #151, #24, #132, #138, #149, #90, docs/spikes/wb024b-rid-build.md, WB-024b, WB-024, WB-090, Brett, Kane, Bishop, Ripley
**Why:** Entries in order:

#### 1. WB-024b RID spike: yes, a RID-specific App/Cli build keeps runtimes/<rid>/native runtime-only
**By:** Brett
**References:** #24, #132, #138, #149, PR #151, docs/spikes/wb024b-rid-build.md

With RuntimeIdentifier set, Avalonia/SkiaSharp/HarfBuzz/ANGLE natives land in the app root, and runtimes/<rid>/native/ holds only the Copilot runtime for osx-arm64, linux-x64 and win-x64. The SDK still starts the runtime from there (offline recorder on macOS and in a linux/amd64 container). Avalonia loads its natives from the root (macOS app and probe, Linux probe). Windows is a build listing only, so WB-024b's windows-latest CI run must confirm it.

Answers the PO's runtime-folder question, so the strict runtime-only launch check can stand. The WB-024b change is to App and Cli csproj only: RuntimeIdentifiers=osx-arm64;linux-x64;win-x64, RuntimeIdentifier defaulting to $(NETCoreSdkPortableRuntimeIdentifier), and SelfContained=false. WB-024b must also:
- regenerate the lock files (otherwise NU1004 in locked mode);
- add the RID segment to the 9 architecture tests' bin path helpers and to #138's integrity script paths.

Caveats:
- A cross-RID build also carries the host's runtime folder (from RID-agnostic Core), so WB-090 should package each RID on its own OS.
- Without RuntimeIdentifiers, the first cross-RID build in a fresh tree failed WBRT014.
- Hosts outside the three RIDs are unsupported.

#### 2. Ripley at 09d9658: REJECT. The "yes" holds for App/Cli on the three RIDs, but the doc misses two conflicts with the spec: test projects stay mixed, and WB-090 publishes 5 RIDs while the list has 3.
**By:** Ripley
**References:** PR #151, #132, #24, #138, #90, brett, kane, bishop, WB-024b, WB-024, WB-090

Architecture review of PR #151 (Brett, branch squad/132-rid-spike, head 09d9658, Refs #132 #24). Read-only review.

VERDICT: REJECT. Two required doc changes. The core finding stands.

What holds:
- The evidence supports "yes" for Workbench.App and Workbench.Cli on osx-arm64, linux-x64 and win-x64. The folder listings were checked by #138's own output check against the manifests. The SDK started the offline recorder from runtimes/<rid>/native on macOS and in a linux/amd64 container, and nothing started when the recorder sat in the root. Real Skia/HarfBuzz rendering loaded natives from the root (macOS app and probe, Linux probe). The deps.json explanation (RID build lists natives as `native` and copies them flat) is sound.
- The base drift is harmless. The spike used #138 at 25f86ed; the current head cb9b12a differs only in docs/adr/0004-agent-runtime.md.
- The Windows gap is acceptable for a spike, on one condition: WB-024b's windows-latest job must run the app or a real-Skia probe, not just list files (see the spec changes below).
- The architecture-test path change is a genuine fix, not a loosened check. The helpers derive bin/<config>/<tfm> from the test output folder. After the change the real App/Cli assembly is under <tfm>/<rid>/. Without the fix, the tests read a stale or absent no-RID dll; ProjectDependencyTests' newer-than-source check already fails that. Conditions for WB-024b: the RID comes from the build (for example, MSBuild writes $(RuntimeIdentifier) into test assembly metadata), with no fallback to the RID-less path and no glob. A missing assembly must still fail. Only App and Cli get the segment; Core does not. Kane reviews the test change.
- WBRT014 flake: it need not be root-caused before WB-024b builds on this. It fails closed (#138's check stops the build), was seen only on cross-RID builds without RuntimeIdentifiers, and is not on the CI or dev path (host RID). Conditions for WB-024b: (a) a guard (integrity script or architecture test) that fails if App/Cli lose RuntimeIdentifiers or its three RIDs; (b) the PR records how many fresh-tree cross-RID first builds passed with RuntimeIdentifiers (the spike shows one); (c) if it recurs on CI, stop and root-cause it.

Required changes to PR #151 (the doc):
1. Test projects. WB-024b's task requires the strict runtime-only output check, "with no allowance for other packages' files", in Core and EVERY referencing project, including each test project. #138's check today passes Workbench.Tests only through OtherNativeAssets=@(ReferenceCopyLocalPaths). Under the candidate, Workbench.Tests stays portable, so on Linux and Windows its runtimes/<rid>/native still mixes Skia/HarfBuzz/ANGLE with the runtime. That contradicts the WB-024b task, and the doc's recommendation does not say so. Brett must either (a) try RuntimeIdentifier on Workbench.Tests (and any other Core-referencing test project), reporting the folder listing and whether `dotnet test` and the headless tests still pass; or (b) state plainly that WB-024b cannot meet its strict-output task for test projects without a spec change. Then I propose that spec change.
2. Supported RIDs. Caveat 3 says hosts outside the three RIDs are "consistent with today's supported platforms". That is not accurate: WB-090 (#90) adds publish profiles for osx-arm64, osx-x64, win-x64, win-arm64 and linux-x64. Under the candidate, `-r osx-x64`/`win-arm64` is outside RuntimeIdentifiers (NU1004 under locked restore), and #138 has no manifest for it. The doc must name this conflict and what it costs to add the two RIDs (lock-file sections, #138 manifests and archives, whether the Copilot runtime ships for them).

Spec changes I will raise after the PO rules (Ripley, spec-change PR):
- WB-024b: name the RID-specific App/Cli build (RuntimeIdentifiers list, default to the host's portable RID, SelfContained=false) and the RID-guard test. Add an AC: on each CI system, including windows-latest, the App's Avalonia natives load from the app root (headless real-Skia render or app start), not just a file listing. Resolve the test-project strictness from change 1.
- RID list: WB-024b's "at least osx-arm64, win-x64, linux-x64" against WB-090's five publish RIDs needs a PO ruling. Either WB-024b/WB-090 carry osx-x64 and win-arm64 (manifests, RuntimeIdentifiers), or WB-090 drops them. Also record in 2.17 or the setup docs that building is supported only on hosts whose portable RID is in the list (musl not supported).
- WB-090: build each RID's package on its own OS, because a cross-RID build carries the host's runtime folder flowed from Core. The alternative is that WB-090 stops Core's copy from flowing.
- WB-024: the launch-check unit tests use fixture folders, never a test output folder, as the folder that must be runtime-only.

Owner of the WB-024b move PR: Brett, as WB-024b (#132) owner. It should be a separate PR stacked on #138's branch, retargeted to main after #138 merges, rather than folded into #138 (which is near approval, so this avoids re-review churn). The move PR, not #138, should say "Closes #132"; #138 should say "Refs #132". Reviewers: Bishop (security, the WB-024b reviewer), Ripley (architecture), Kane (architecture-test path change). Order: #138, then the move PR, then #24.

#### 3. PO: supported build RIDs are osx-arm64, linux-x64, win-x64, win-arm64 (no Intel Mac)
**By:** Coordinator
**References:** PR #151, #132, #90, WB-024b, WB-090

On 2026-12-13 the Product Owner (Chris Woodruff) ruled on the RID list raised by Ripley's REJECT of PR #151. The supported build RIDs are four: osx-arm64, linux-x64, win-x64 and win-arm64. osx-x64 (Intel Mac) is dropped.

What follows from this:
- WB-024b's RID-specific App and Cli build, and its runtime manifests, cover all four RIDs.
- win-arm64 has no native CI runner, so it is built and manifest-checked but not run in CI. Any spec change must say so.
- WB-090 (#90) drops its osx-x64 publish profile.
- Ripley raises the spec-change PR covering WB-024b, the RID list, WB-090 and the WB-024 fixture-folder note after #151 is revised.

#### 4. Ripley re-review at c57aea0: APPROVE (final). Both required changes met; test projects can be RID-specific, so WB-024b keeps the strict runtime-only check with no spec change to strictness.
**By:** Ripley
**References:** PR #151, #132, #138, #90, #24, kane, brett, bishop, WB-024b, WB-024, WB-090

Re-review of PR #151 at c57aea0 (Kane's revision after my REJECT at 09d9658). Read-only. Diff since 09d9658 touches only docs/spikes/wb024b-rid-build.md.

VERDICT: APPROVE.

Required change 1 (test projects): met by option (a). With RuntimeIdentifiers/RuntimeIdentifier/SelfContained=false on Workbench.Tests and Workbench.JournalWriter, runtimes/osx-arm64/native holds only the runtime; Workbench.Tests.deps.json has 0 runtimeTargets; ResolvePackageAssets gives 0 RuntimeTargetsCopyLocalItems and 3 root NativeCopyLocalItems. So #138's OtherNativeAssets allowance admits nothing and a strict check sees the same files. Because macOS Avalonia natives use the RID-less osx folder, the macOS listing alone would not prove it; the linux-x64, win-x64 and win-arm64 cross-build listings do (Skia/HarfBuzz/ANGLE at root, none under runtimes/<rid>/native). That supports keeping strictness.

Required change 2 (RIDs): met. Caveat 3 now states the PO's four RIDs, the win-arm64 cost (manifest generated from the already-pinned win32-arm64 archive, lock sections), no native CI runner for win-arm64, WB-090 drops osx-x64, unsupported hosts fail visibly.

Test-code change 3 is a genuine path fix, not a loosened check: the two tests borrow Workbench.Tests.pdb as a real generator-output sample and remap its obj/<config>/<tfm>/... paths onto Core. Core stays RID-agnostic, so the test project's extra <rid> segment must be removed; it drops exactly one segment after asserting it equals the build's RID, so an unexpected shape still fails. Changes 1 and 2 meet my earlier condition (metadata, no fallback, no glob; App/Cli only). Kane did these on a scratch copy; the real code is reviewed in the WB-024b PR.

Linux test skip: acceptable for a spike. Brett's Linux probe already shows natives load from root; the ci.yml build-test matrix includes ubuntu-latest and runs dotnet test on the solution, so WB-024b cannot merge without the Linux run.

Fail-closed note (not a blocker for this doc): scripts/test-copilot-runtime-integrity.sh hardcodes CLI_CACHE=src/Workbench.Cli/obj/Release/net10.0/copilot-cli/... and CLI_NATIVE=src/Workbench.Cli/bin/Release/net10.0/runtimes/$RID/native. Once Cli is RID-specific both gain a <rid> segment. The script fails loudly at its clean-build cache check (line 394) and the Cli control checks, so it fails closed, but WB-024b must update it. Two checks (none_exist at 485 and 553) would pass vacuously on a wrong path, so the update must keep the paired positive controls. Carried into the WB-024b spec item below.

Spec-change items I will raise next (one spec-change PR, not opened yet):
1. WB-024b build: App, Cli, Workbench.Tests and Workbench.JournalWriter (every project that references Core, other than Core) declare RuntimeIdentifiers=osx-arm64;linux-x64;win-x64;win-arm64, RuntimeIdentifier defaulting to $(NETCoreSdkPortableRuntimeIdentifier), SelfContained=false. Core and FakeAgent stay RID-agnostic. Lock files for the four projects regenerated and committed together.
2. WB-024b strictness: unchanged. The strict runtime-only output check, with no allowance for other packages' files, in Core and every referencing project including test projects. AC: #138's OtherNativeAssets allowance is removed, not just unused.
3. WB-024b manifests: add build/copilot-runtime/manifests/win-arm64.txt, generated with WorkbenchWriteCopilotRuntimeManifest from the pinned archive and reviewed (Bishop).
4. WB-024b RID guard: an integrity-script or architecture test that fails if any of the four RID-specific projects loses RuntimeIdentifiers or any of the four RIDs, or if Core/FakeAgent gain a RuntimeIdentifier.
5. WB-024b CI AC: on each CI system, including windows-latest, App's Avalonia natives load from the app root (headless real-Skia render or app start), not only a file listing. win-arm64: cross-built and checked against its manifest on a CI host; not run in CI (no native runner), stated explicitly.
6. WB-024b test code: architecture-test helpers read Configuration, TargetFramework and RuntimeIdentifier from test-assembly AssemblyMetadata (no fallback, no glob); App/Cli paths gain <rid>, Core does not; the two real-generator PDB tests drop exactly the test project's <rid> segment after asserting it. Kane reviews.
7. WB-024b integrity script: update scripts/test-copilot-runtime-integrity.sh Cli (and any probe) obj/bin paths for the <rid> segment, keeping each none_exist check paired with a positive control, and run it on all three CI OSes.
8. WB-024b WBRT014: record first-build count (Brett 1 + Kane 3, no failures with RuntimeIdentifiers); if it recurs on CI, stop and root-cause.
9. RID list (2.17 / setup docs): supported build RIDs are osx-arm64, linux-x64, win-x64, win-arm64. A host whose portable RID is not one of these (Intel Mac, linux-arm64, musl) is unsupported and fails visibly (NU1004 or #138's check).
10. WB-090: drop the osx-x64 publish profile (four profiles). Build each RID's package on its own OS, because a cross-RID build carries the host's runtime folder flowed from Core. NU1004 finding: `-r <rid>` under locked restore (ContinuousIntegrationBuild=true) fails NU1004 on Core, even for the host RID, because -r is global and Core/FakeAgent have no RID lock sections; this is true on main today. WB-090 must not assume `dotnet publish -r <rid>` in locked mode: either publish per OS with no -r (RID from host; win-arm64 then needs a separate decision, since there is no native runner), or give Core and FakeAgent RID lock-file sections, and test the chosen path before WB-090 is accepted.
11. WB-024: launch-check unit tests use fixture folders, never a test output folder, as the folder that must be runtime-only.

Next: Brett's WB-024b move PR stacked as agreed; reviewers Bishop, Ripley, Kane. #24 resumes after it lands.

### 2026-12-13: PR #152 (Refs #22, JournalCrashTests flake fix): Lambert REJECT at fb4e128, APPROVE at 4d03388 (Kane's revision)
**By:** Lambert (reviews)
**What:** PR #152 review history. Final verdict: Lambert APPROVE at 4d03388 (Kane revised; Parker, the author, locked out). The crash test now retries up to 5 attempts when a kill lands on an idle writer, logs every kill point, and fails loudly if no attempt lands mid-write.
**References:** PR #152, #22, Parker, Kane, Lambert, tests/Workbench.Tests/Journal/JournalCrashTests.cs, tests/Workbench.JournalWriter/Program.cs
**Why:** Entries in order:

#### 1. Lambert at fb4e128: REJECT. Under host stall, half of the 64 KB crash-test kills land on an idle writer and the test passes without proving a kill mid-write
**By:** Lambert
**References:** PR #152, #22, Parker, Kane, tests/Workbench.Tests/Journal/JournalCrashTests.cs, tests/Workbench.JournalWriter/Program.cs

Review of PR #152, JournalCrashTests flake fix by Parker. Verdict: REJECT. Lockout: Parker is the author, so someone else revises it.

What passes:
- CI is green on all three OSes: build-test on macos-latest, windows-latest and ubuntu-latest, plus SonarCloud.
- No assertion is weakened. The lower bound (lastReported+1) is kept. The upper bound is tightened from long.MaxValue to maxEntries. A new InRange guard is added on entriesBeforeKill. The caps and InlineData cases are unchanged.
- The flake itself is fixed. Under Parker's stall harness the instrumented PR build passed 20 of 20 runs (4 CPU load procs).

The gap, measured: I added a log line to a scratch copy of fb4e128 that records the kill point and whether journal.Entries.Count == maxEntries, meaning the writer used its whole budget and was idle when the kill arrived.
- Unloaded, 10 runs: no case was idle. In the 64 KB case the kill landed at entries 101 to 146 of a 504-entry budget.
- Stall harness, 20 runs: the 16-char case was never idle. The 64 KB case was idle in 10 of 20 runs (last=503, count=504, max=504). In those runs the writer had stopped appending, so the kill could not interrupt a write.
- The 64 KB budget is about 504 entries, roughly 77 ms of writing at about 430 MB/s. Any host stall over about 80 ms after entry 5 turns the run into "kill an idle writer". The test still passes, and nothing reports it.

So the flake is not fixed in the sense that matters. A real failure (journal too large) has become a silent pass that does not test what the test name claims (KillingTheWriterMidWrite...). The remarks admit this ("still a crashed session"), but that is a weaker claim than the test asserts. Under the same conditions that used to flake, the 64 KB case now proves only half the time that a kill mid-write leaves a readable journal.

Required change (any one is acceptable):
1. Detect an exhausted budget (journal.Entries.Count == maxEntries, or the writer printing a "budget spent" marker) and rerun the attempt, with a bounded number of retries (for example 5). Fail if no attempt lands mid-write. The assertions on every attempt stay as strict as they are now.
2. Or make the exhausted run fail loudly or report as inconclusive instead of passing. That is acceptable only if the team accepts it as a known flake signal.
3. Use more of the cap for the budget (for example MaxJournalBytes minus headroom rather than half). This alone is not sufficient: it only widens the window, so pair it with 1.
Also add an assertion or log that makes "kill landed mid-run" visible, so a regression back to idle kills cannot pass unnoticed.

Evidence files (scratch, not committed): /private/tmp/claude-501/-Users-cwoodruff-Git-squad-workbench/8139225d-9ef6-4938-83e4-40fac16c42e9/scratchpad/unloaded.log and /private/tmp/claude-501/-Users-cwoodruff-Git-squad-workbench/8139225d-9ef6-4938-83e4-40fac16c42e9/scratchpad/stalled.log

#### 2. Lambert re-review at 4d03388: APPROVE (final). Both required changes from my fb4e128 REJECT are met, no assertion is weakened, idle detection is sound, and CI shows a wide margin
**By:** Lambert
**References:** PR #152, #22, Kane, Parker, inbox f5f2b457, tests/Workbench.Tests/Journal/JournalCrashTests.cs, tests/Workbench.JournalWriter/Program.cs

Re-review of PR #152 at 4d03388 (Kane's revision after my REJECT at fb4e128). Verdict: APPROVE. Kane is not the author, so no lockout applies.

What I required at fb4e128, and how it is met:
1. Detect an exhausted budget, retry with a bound, and fail if no attempt lands mid-write. Met. midWrite = entries < maxEntries. There are up to MaxAttempts = 5 attempts. Each attempt uses a fresh JournalTestRoot (`using var root`) and a fresh writer. If every attempt is idle, Assert.Fail lists the outcome of each attempt.
2. Make the kill point visible. Met. Every attempt writes its outcome through TestContext.Current.TestOutputHelper: the kill entry, the journal count, the budget, and mid-write or idle. The CI TRX files contain these lines.
3. Optional: a larger budget, paired with 1. Done: 7/8 of MaxJournalBytes, divided by (textChars + 1 KB). That gives 882 entries for the 64 KB case and 56461 for the 16-char case. 882 records of about 65.6 KB each come to about 58 MB, under the 64 MiB cap.

No assertion is weakened. Every attempt, idle or not, runs the same checks: header id, End null, LastStatus Running, count in [lastReported+1, maxEntries], each entry intact and in order, and a single process record. The upper bound stays tightened (maxEntries, not long.MaxValue). The Theory cases are unchanged, and a guard was added: entriesBeforeKill must be in [1, maxEntries-1].

Idle detection is sound:
- An idle writer has left the loop with sequence == maxEntries, so the journal holds exactly maxEntries entries. The upper-bound assertion rules out more. An idle kill therefore always reads as idle.
- The only other way out of the loop is the 5-minute deadline. The 30 s Bound times out long before that, so an early idle exit with count < maxEntries cannot happen.
- Count < maxEntries means the writer was still inside its append loop, so it is classified mid-write. The one misclassification possible is conservative: the kill lands after the last append has finished but before its print. That counts as idle and costs a retry, never a false pass.
- Mid-write here has the same meaning as before the PR (the kill lands during the append loop). That is not a regression.
- Moving the Kill call into the drain loop removes one thread-pool hop. Guarded by IsCompleted, it is called only once. If Kill threw, the drain would fault and the test would time out loudly at Bound, never pass silently.

Kane's evidence (scratch kane-pr152/, 50 runs per condition) matches his summary. Unloaded and stall.sh: 50/50, mid-write on attempt 1. Intermittent random stall: 50/50, some on attempt 2 or 3. Sustained 300/20 ms SIGSTOP of the test host: 19 passes and 31 loud failures, each "No kill landed" with all 5 attempts idle. There were 0 silent idle passes.

Is the loud failure a risk for CI flakiness? My judgement: acceptable.
- Run 49158095573, TRX per test: every case was mid-write on attempt 1 on all three OSes. The 64 KB kill landed at entry 11 (Windows), 68 (Ubuntu) and 98 (macOS) of 882. The 16-char kill landed at 352, 1031 and 6258 of 56461. Each case took 0.24 to 0.26 s, and the whole suite took 3.4 to 7.1 s. The budget gives at least about 9x headroom over the worst CI overshoot in the 64 KB case.
- A loud failure needs five consecutive attempts in which the test host stalls for longer than the writer needs to fill 882 entries (about 135 ms at the measured 430 MB/s, longer on slower CI disks). The only condition that produced it was a 94% SIGSTOP duty cycle on the host, which is pathological. If that ever happens on a runner, failing loudly with the kill points is the right signal. It is not a flake to suppress.

Advisory, not blocking: if CI ever reports "No kill landed", the logged kill points will show whether the runner or the writer's speed changed. The fix is then to tune MaxAttempts or the budget, not to remove the check.

Evidence: CI TRX in /private/tmp/claude-501/-Users-cwoodruff-Git-squad-workbench/8139225d-9ef6-4938-83e4-40fac16c42e9/scratchpad/lambert-pr152-trx/. Kane's harness and logs are in /private/tmp/claude-501/-Users-cwoodruff-Git-squad-workbench/8139225d-9ef6-4938-83e4-40fac16c42e9/scratchpad/kane-pr152/.

### 2026-12-13: PO: no upstream link needed for D12; PO spoke with the squad-hub maintainer directly
**By:** Coordinator
**What:** PO: no upstream link needed for D12; PO spoke with the squad-hub maintainer directly
**References:** D12, #17, WB-017
**Why:** On 2026-12-13 the Product Owner, Chris Woodruff, said the D12 record does not need an upstream issue link because he spoke with the squad-hub maintainer directly.

D12 and #17 are complete with no further follow-up.

**Scribe note:** This supersedes the line "The upstream issue link for the D12 record has not been given yet. Add it when the PO supplies it." in the entry "PO confirmed WB-017 (#17) done" above. No link is coming.


### 2026-12-12: Product Owner sign-off gates: Chris Woodruff signs off every milestone exit and anything that publishes, tags or releases
**By:** Squad (coordinator)
**What:** Product Owner sign-off gates: Chris Woodruff signs off every milestone exit and anything that publishes, tags or releases
**References:** team.md, routing.md, docs/spec/squad-workbench-spec.md
**Why:** Directive from Chris Woodruff (Product Owner, human team member), 2026-12-12.

- Every milestone exit requires Chris Woodruff's explicit sign-off. AI members (Kane, Bishop, Ripley) gather evidence and review, but a milestone is not closed until he approves.
- Anything that publishes, tags or releases (version tags, GitHub releases, packages, installers, signing/notarization, deploys) requires his explicit sign-off before any step runs.
- A request to do gated work is not the sign-off. The coordinator names this rule, asks for explicit approval, and records the approval in the decisions inbox. Silence, urgency or a non-interactive run never counts as sign-off; in a non-interactive run, stop at the gate and report what is waiting.

Team cast 2026-12-12 (Alien universe): Ripley (Lead / Architect, also owns docs), Parker (Core Engineer), Lambert (UI Engineer), Brett (Platform Engineer), Kane (Tester), Bishop (Security Reviewer), Chris Woodruff (Product Owner, human).

### 2026-12-12: Working agreement 1: the specification is the source of truth
**By:** Squad (coordinator)
**What:** Working agreement 1: the specification is the source of truth
**References:** docs/spec/squad-workbench-spec.md#2.18
**Why:** `docs/spec/squad-workbench-spec.md` is the source of truth. Work that contradicts it is wrong until the specification is changed.

Source: specification section 2.18, item 1. Recorded during bootstrap (Part 1, Step 2).

### 2026-12-12: Working agreement 2: the specification changes only through a Product Owner-approved spec-change pull request
**By:** Squad (coordinator)
**What:** Working agreement 2: the specification changes only through a Product Owner-approved spec-change pull request
**References:** docs/spec/squad-workbench-spec.md#2.18
**Why:** The specification changes only through a pull request labeled `spec-change` that the Product Owner approves.

Source: specification section 2.18, item 2. Recorded during bootstrap (Part 1, Step 2).

### 2026-12-12: Working agreement 3: no issue starts without go:yes and all dependencies closed
**By:** Squad (coordinator)
**What:** Working agreement 3: no issue starts without go:yes and all dependencies closed
**References:** docs/spec/squad-workbench-spec.md#2.18
**Why:** No issue is started unless it carries `go:yes` and every issue it depends on is closed.

Source: specification section 2.18, item 3. Recorded during bootstrap (Part 1, Step 2).

### 2026-12-12: Working agreement 4: one issue, one branch, one pull request
**By:** Squad (coordinator)
**What:** Working agreement 4: one issue, one branch, one pull request
**References:** docs/spec/squad-workbench-spec.md#2.18
**Why:** One issue, one branch, one pull request. The pull request links the issue and lists which acceptance criteria it meets.

Source: specification section 2.18, item 4. Recorded during bootstrap (Part 1, Step 2).

### 2026-12-12: Working agreement 5: independent review for every code change; Security reviewer for security-sensitive changes
**By:** Squad (coordinator)
**What:** Working agreement 5: independent review for every code change; Security reviewer for security-sensitive changes
**References:** docs/spec/squad-workbench-spec.md#2.18
**Why:** Every code change is reviewed by a team member who did not write it. Changes under `area:security` or that touch process spawning, file access or approvals also need the Security reviewer (Bishop).

Source: specification section 2.18, item 5. Recorded during bootstrap (Part 1, Step 2).

### 2026-12-12: Working agreement 6: exits, tags, releases, publishing, signing, spending and credentials wait for Product Owner sign-off
**By:** Squad (coordinator)
**What:** Working agreement 6: exits, tags, releases, publishing, signing, spending and credentials wait for Product Owner sign-off
**References:** docs/spec/squad-workbench-spec.md#2.18
**Why:** Milestone exit reviews, tags, releases, publishing, signing and anything that spends money or uses credentials wait for the Product Owner's explicit sign-off. A request to do the work is not the sign-off.

Source: specification section 2.18, item 6. Recorded during bootstrap (Part 1, Step 2).

### 2026-12-12: Working agreement 7: [Likely] and [Guessing] facts are hypotheses to verify first
**By:** Squad (coordinator)
**What:** Working agreement 7: [Likely] and [Guessing] facts are hypotheses to verify first
**References:** docs/spec/squad-workbench-spec.md#2.18
**Why:** Facts tagged [Likely] or [Guessing] in the specification are hypotheses. The issue that depends on one verifies it first and records what it found.

Source: specification section 2.18, item 7. Recorded during bootstrap (Part 1, Step 2).

### 2026-12-12: Working agreement 8: stop and ask when an issue is wrong or too large; no silent scope change
**By:** Squad (coordinator)
**What:** Working agreement 8: stop and ask when an issue is wrong or too large; no silent scope change
**References:** docs/spec/squad-workbench-spec.md#2.18
**Why:** When an issue turns out to be wrong or too large, the team stops, comments on the issue with what was learned, and asks the Product Owner. It does not silently change scope.

Source: specification section 2.18, item 8. Recorded during bootstrap (Part 1, Step 2).

### 2026-12-12: Working agreement 9: no dependency outside section 2.17 without a spec-change pull request
**By:** Squad (coordinator)
**What:** Working agreement 9: no dependency outside section 2.17 without a spec-change pull request
**References:** docs/spec/squad-workbench-spec.md#2.18
**Why:** Nobody adds a dependency that is not named in specification section 2.17 without a `spec-change` pull request.

Source: specification section 2.18, item 9. Recorded during bootstrap (Part 1, Step 2).

### 2026-12-12: Working agreement 10: live agent runs only in disposable test repositories
**By:** Squad (coordinator)
**What:** Working agreement 10: live agent runs only in disposable test repositories
**References:** docs/spec/squad-workbench-spec.md#2.18
**Why:** Live agent runs during development happen only in disposable test repositories, never in this repository's working tree.

Source: specification section 2.18, item 10. Recorded during bootstrap (Part 1, Step 2).

### 2026-12-12: ADR convention: docs/adr/NNNN-title.md, ADR-0001..0012 map to spec D1..D12, statuses Decided/Assumed/Pending/Superseded
**By:** Ripley
**What:** ADR convention: docs/adr/NNNN-title.md, ADR-0001..0012 map to spec D1..D12, statuses Decided/Assumed/Pending/Superseded
**References:** #1, PR #109, WB-002, WB-011, WB-017, docs/adr/README.md
**Why:** Architecture decision records live in docs/adr/ as NNNN-short-title.md, four-digit numbers never reused. ADR-0001 to ADR-0012 map one to one to decisions D1 to D12 in spec section 2.4; new decisions start at 0013. Status values: Decided (quoting "by owner" or "in this spec"), Assumed (confirmed via WB-002, then updated to decided with the Product Owner named), Pending (D4 only, settled by WB-011 after WB-007/WB-010), Superseded (keeps the record, names its replacement). The spec stays the source of truth over any record. WB-011 updates docs/adr/0004-agent-runtime.md; WB-017 adds the upstream issue link to docs/adr/0012-relationship-to-squad-hub.md; WB-002 updates the six assumed records. Introduced in PR #109 for issue #1.

### 2026-12-12: Review verdict: APPROVE PR #109 (WB-001 decision records)
**By:** Kane
**What:** Review verdict: APPROVE PR #109 (WB-001 decision records)
**References:** #1, PR #109, WB-001
**Why:** Kane reviewed PR #109 (author Ripley) against issue #1 and spec sections 2.4, 2.13, 2.18 and 2.19. Verdict: APPROVE, no required changes. All 12 records match section 2.4 in content and status; assumed records name WB-002; all spec links resolve; no [Likely]/[Guessing] fact is stated as certain; scope limited to docs/adr/.

Advisories (not required by issue or spec): the PR text overstates "word for word" for ADR-0003 and ADR-0008, which reformat D3/D8 as lists without changing meaning; a few Consequences bullets are fair inferences rather than spec text.

### 2026-12-12: WB-016 repo files: security reports go only through GitHub private vulnerability reporting; LICENSE holder is "Chris Woodruff"; NOTICE carries the D12 rule with no entries
**By:** Ripley
**What:** WB-016 repo files: security reports go only through GitHub private vulnerability reporting; LICENSE holder is "Chris Woodruff"; NOTICE carries the D12 rule with no entries
**References:** #16, #110, WB-002, WB-004, WB-005, ADR-0007, ADR-0012
**Why:** PR #110 for issue #16. (1) SECURITY.md gives GitHub private vulnerability reporting (Security tab, Report a vulnerability) as the only reporting channel. It lists no email address. The Product Owner must have private vulnerability reporting turned on in repo settings for this channel to work. (2) LICENSE copyright holder changed from "Chris Woody Woodruff" to "Chris Woodruff", 2026. MIT stays "assumed" until WB-002. (3) NOTICE states the D12 rule: an entry for ported squad-hub code reproduces that code's MIT notice in full and names the source repo, the commit and the files here that contain it. Until the first port it says "None". (4) The PR template links spec 2.19 by an absolute blob/main URL, because relative links do not resolve in PR bodies. (5) README describes features as planned only and has no badges. WB-004 adds the build badge.

**Scribe note:** Item (2) is superseded by Kane's REJECT verdict and the Product Owner's directive below. The copyright holder is "Chris Woody Woodruff".

### 2026-12-12: Review verdict: REJECT PR #110 (WB-016 repo files); revision reassigned to Brett
**By:** Kane
**What:** Review verdict: REJECT PR #110 (WB-016 repo files); revision reassigned to Brett
**References:** #16, PR #110, WB-016
**Why:** Kane reviewed PR #110 (author Ripley) against issue #16 and spec 2.4, 2.17, 2.18, 2.19. Verdict: REJECT.

Required changes:
1. LICENSE line 3 and NOTICE line 2 changed the copyright holder from the owner's original "Chris Woody Woodruff" (commit 25a3667) to "Chris Woodruff" without a source in the issue or spec (the coordinator's brief caused it). Restore "Chris Woody Woodruff" unless the Product Owner confirms otherwise.
2. CONTRIBUTING.md attributes "`Closes #N` ... with how it is met" to spec 2.17, which says only "One issue per pull request." Reword to spec text (2.18 #4: the PR links the issue and lists which acceptance criteria it meets) or mark the extra as a team convention.

Lockout: Ripley may not revise PR #110 files. Revision assigned to Brett; re-review by Kane required.

### 2026-12-12: Security tests carry [Trait("Security","SEC-nn")]; docs/security/checklist.md is the single SEC-to-test-to-issue map
**By:** Bishop
**What:** Security tests carry [Trait("Security","SEC-nn")]; docs/security/checklist.md is the single SEC-to-test-to-issue map
**References:** #15, #111, docs/security/checklist.md, docs/security/threat-model.md, Ripley
**Why:** From WB-015 (PR #111). docs/security/checklist.md has one row per SEC-01 to SEC-15. Each row names the test that proves the requirement, its layer from spec 2.15, and one owning issue. The owning issue's PR lands that test. Test names in the checklist are proposals and implementers may rename them, but every security test carries [Trait("Security","SEC-nn")], one trait per requirement it proves, so that grep -r 'SEC-nn' tests/ finds it. A row moves to Passing only when the test is merged and green, or for local-only tests when a run is recorded in the PR. WB-047 and WB-061 update the rows they are responsible for.

Owning issues: SEC-01 WB-035, SEC-02 WB-024, SEC-03 WB-035, SEC-04 WB-049, SEC-05 WB-078, SEC-06/07/09 WB-053, SEC-08 WB-055, SEC-10 WB-033, SEC-11 WB-023, SEC-12 WB-049, SEC-13 WB-050, SEC-14 WB-023, SEC-15 WB-029.

Gaps for Ripley: the issue text has no acceptance criterion that tests these. SEC-13 has no test in any issue. SEC-11 is not applied to model and member names shown from config.json or the roster (WB-051, WB-052). SEC-04 has no "no shell" test outside Windows. SEC-02 has no test that a flag added by a dependency is stripped. SEC-01 never names allow_always. Closing them needs a spec-change or a review-time agreement.

### 2026-12-12: Review verdict: APPROVE PR #110 (WB-016) after Brett's revision
**By:** Kane
**What:** Review verdict: APPROVE PR #110 (WB-016) after Brett's revision
**References:** #16, PR #110, WB-016
**Why:** Kane re-reviewed PR #110 at 464dde8 (revision by Brett after the earlier REJECT; Ripley locked out). Both required changes fixed: LICENSE/NOTICE holder restored to "Chris Woody Woodruff" (LICENSE now identical to the owner's original), and CONTRIBUTING attributes only spec text to 2.17, with `Closes #N` labelled as team convention. Revision touched only those three lines. Whole PR meets issue #16 and spec 2.4/2.17/2.18/2.19. Verdict: APPROVE.

Post-merge check owed: open a new PR and confirm the template prefills the body. The coordinator corrected the PR description's stale LICENSE line before squash merge.

### 2026-12-12: Copyright holder name is "Chris Woody Woodruff"
**By:** Chris Woodruff (Product Owner)
**What:** Copyright holder name is "Chris Woody Woodruff"
**References:** LICENSE, NOTICE, PR #110, WB-016
**Why:** Directive from the Product Owner, 2026-12-12: the copyright holder in LICENSE, NOTICE and any other legal or attribution text is "Chris Woody Woodruff". Do not change it. The roster display name in team.md ("Chris Woodruff") is not a source for legal text.

### 2026-12-12: Review verdict: REJECT PR #111 (WB-015 threat model); revision reassigned to Kane
**By:** Ripley
**What:** Review verdict: REJECT PR #111 (WB-015 threat model); revision reassigned to Kane
**References:** #15, PR #111, WB-015
**Why:** Ripley reviewed PR #111 (author Bishop) against issue #15 and the spec, reading both documents in full (this satisfies the Lead's read for WB-015; the Product Owner's read is pending). Verdict: REJECT.

Required changes:
R1. threat-model.md §7.5 states squad-hub specifics the spec does not record ("The dangerous input was not user input. It was the environment."; "SEC-04 alone would have looked complete"). Reword to WB-078's test scenario or label [Inferred].
R2. §10 assumption 3 adds an inference under [Certain] ("so all three gates ... are covered"); row 4 claims "exactly the three gates and five opening flags", which 5.3 does not claim is complete. Label inferred/unverified.
R3. TB6 and the §8 row claim the runtime talks to GitHub "outside the app", citing 2.13, which does not say so. Label inferred, to be confirmed by WB-007/WB-011.
R4. checklist.md SEC-03: owner WB-035 but listed tests belong to WB-045. Name WB-035's waiting test (SEC-03 trait) as owning test; move deny-after tests to "Also covered by WB-045".
R5. Two "From AC" rows overclaim: SEC-01/WB-044 ("every recorded allow has a matching human decision" vs AC "no decision is recorded without a matching request"); SEC-03 Sec03_SessionStop_CancelsPendingApprovals_AsDenied (AC says cancels; 2.9 makes Cancelled distinct from Denied). Match the AC or mark extra as Proposed.
R6. No test covers threat T-R1 (roster member named `../../.ssh`). Add a WB-053 test traced to SEC-07 where the roster holds a traversal name and realpath confinement refuses the read.

Recommendations on Bishop's gap list (for the Product Owner; no spec-change opened): one spec-change PR adding ACs for SEC-13 (WB-050), SEC-04 (WB-049, WB-024) and SEC-11 (WB-051, WB-052); SEC-02 handled in WB-024 review; SEC-01 allow_always deferred to M0 exit re-baseline (only relevant on the ACP route).

Lockout: Bishop may not revise PR #111 files. Revision assigned to Kane; re-review by Ripley required.

**Scribe note:** Superseded by Ripley's APPROVE verdict for PR #111 after Kane's revision, below.

### 2026-12-12: WB-003 package pins and test runner: Avalonia 12.2.1, xunit.v3 4.0.4 on Microsoft.Testing.Platform, SDK 10.0.402
**By:** Parker
**What:** WB-003 package pins and test runner: Avalonia 12.2.1, xunit.v3 4.0.4 on Microsoft.Testing.Platform, SDK 10.0.402
**References:** #3, PR #112, WB-004, WB-011
**Why:** Exact versions are in Directory.Packages.props, using the [x.y.z] form. I checked each one with `dotnet package search --exact-match` on 2026-12-12: Avalonia, Avalonia.Desktop and Avalonia.Themes.Fluent at 12.2.1, the latest 12.2.x; xunit.v3 at 4.0.4.

global.json pins SDK 10.0.402 with rollForward latestFeature and allowPrerelease false, so the installed .NET 11 RC is never used. It also sets test.runner = Microsoft.Testing.Platform, so `dotnet test --solution Workbench.sln` runs xUnit v3 natively. Because of that we don't need Microsoft.NET.Test.Sdk or xunit.runner.visualstudio. Neither package is named in spec 2.17.

CommunityToolkit.Mvvm, Microsoft.Extensions.* and Avalonia.Headless are deferred until something uses them.

Lock files are committed. Restore runs in locked mode when ContinuousIntegrationBuild=true, and CI (WB-004) should pass that flag.

Under the Claude Code sandbox, `dotnet test` hangs because of MTP IPC. Run it unsandboxed.

### 2026-12-12: Review verdict: APPROVE PR #111 (WB-015) after Kane's revision; merge waits for the Product Owner's read
**By:** Ripley
**What:** Review verdict: APPROVE PR #111 (WB-015) after Kane's revision; merge waits for the Product Owner's read
**References:** #15, PR #111, WB-015
**Why:** Ripley re-reviewed PR #111 at b154737 (revision by Kane after the earlier REJECT; Bishop locked out). R1–R6 all fixed; revision touched only the two docs/security files and only the hunks for R1–R6. Verdict: APPROVE. The Lead's read is complete.

Merge is held: WB-015's acceptance criterion "The Lead and the Product Owner have read it" still needs the Product Owner's read.

Advisories: WB-035's implementer may merge the near-duplicate SEC-01/SEC-03 waiting tests into one test with both traits; the checklist gaps table lists backlog AC follow-ups (SEC-11, WB-049, WB-024, WB-053, WB-036) for after merge.

### 2026-12-12: Review verdict: REJECT PR #113 (spec-change, SEC-04/11/13 ACs); revision reassigned to Kane
**By:** Bishop
**What:** Review verdict: REJECT PR #113 (spec-change, SEC-04/11/13 ACs); revision reassigned to Kane
**References:** PR #113, SEC-04, SEC-11, SEC-13, FR-13
**Why:** Bishop reviewed PR #113 (author Ripley). Scope hygiene clean (spec only, Part 4 blocks WB-024, WB-049–052). Verdict: REJECT.

Required:
1. WB-052: "validate member names against SEC-11 and refuse invalid ones" contradicts FR-13 on real rosters (this repo has "Chris Woodruff", "Fact Checker", "@copilot"). Specify that the identifier used in paths and arguments (the agents/<member>/ slug) is validated; display names are shown as plain text (SEC-10); a failing identifier affects only that member and the roster still loads. Keep the `../../.ssh` AC.
2. WB-051: SEC-11 covers agent names too; validate `agentModelOverrides` keys as well as model values.
3. WB-024: the AC covers only "no shell"; state all three SEC-04 clauses (no shell, argument list, absolute executable path), noting that if the SDK owns the executable path the WB-011/Spike A record must show it.
4. WB-050: SEC-13 AC must name what is observed: health results and messages reach only the Squad tab view models and the local log; WB-029's no-listener/no-HTTP architecture test is the proof nothing leaves the machine.
5. WB-049: planting AC must include an empty PATH entry and state the expected result (absolute path that is not the planted file, or not found).

Acceptable as written: WB-049 metacharacter AC, SEC-11 Spec refs additions, WB-051 model-name task/AC wording.

Coordinator choice for item 1: validate the path/argument identifier, not display names, which preserves FR-13 without needing the Product Owner to accept a conflict.

Lockout: Ripley may not revise PR #113. Revision assigned to Kane; re-review by Bishop; Product Owner approval still required before merge.

**Scribe note:** Superseded by Bishop's re-review of revision a3c61d3, below (items 1, 2, 3 and 5 fixed; item 4 reworded; revision now assigned to Brett).

### 2026-12-12: Review verdict: REJECT PR #113 revision a3c61d3; one remaining WB-050 SEC-13 fix, reassigned to Brett
**By:** Bishop
**What:** Review verdict: REJECT PR #113 revision a3c61d3; one remaining WB-050 SEC-13 fix, reassigned to Brett
**References:** PR #113, SEC-13, WB-050, WB-029
**Why:** Bishop re-reviewed PR #113 at a3c61d3 (Kane's revision). Items 1, 2, 3 and 5 fixed (WB-052 identifier vs display name, WB-051 agent-name keys, WB-024 all SEC-04 clauses, WB-049 empty PATH entry). Item 4 not fixed: WB-050's AC cites "the no-listener and no-outbound test from WB-029", which does not exist (WB-029 tests only web-server packages and listening sockets). SEC-13 gap remains open. Verdict: REJECT.

Required change: in WB-050 replace that AC with: "An architecture test fails if any project directly references a telemetry or HTTP client package, or constructs HttpClient outside an allowed list that starts empty, and passes when the reference is removed". Update the PR body's WB-050 block diff to match. This keeps SEC-13's proof in its owning issue and does not misfire on the Copilot SDK's internal networking.

Advisory: WB-052 could say "excluded from document access and argument use".

Lockout: Ripley and Kane may not revise PR #113. Revision assigned to Brett; re-review by Bishop; Product Owner approval required before merge.

**Scribe note:** Superseded by Bishop's APPROVE verdict for PR #113 at 6ef9bfd after Brett's revision, below.

### 2026-12-12: Review verdicts: REJECT PR #112 (WB-003 solution scaffold) by all three reviewers; revision reassigned to Lambert
**By:** Kane, Bishop, Ripley
**What:** Review verdicts: REJECT PR #112 (WB-003 solution scaffold) by all three reviewers; revision reassigned to Lambert
**References:** #3, PR #112, WB-003, NFR-07, 2.8
**Why:** PR #112 (author Parker) reviewed at 447b8a1.

Ripley (architecture) REJECT: the architecture test enforces only Workbench.Core; spec 2.8 and ADR-0001 also forbid Workbench.Cli from referencing Avalonia. Adding Avalonia to Cli leaves 5/5 tests passing.

Kane (correctness) REJECT and Bishop (supply chain) REJECT: the committed lock files for App, Cli and Tests are stale; each records `workbench.core` depending on Avalonia 12.2.1 (and Cli/Tests list Avalonia-family transitive packages), while Core's lock file is empty. Leftover from the mutation run. Locked-mode restore does not catch a removed project-transitive dependency. Violates 2.17/NFR-07 (committed lock files reproducible from the tree).

Required: regenerate the three lock files from a clean restore; extend the architecture checks (csproj and lock file) to Cli with Avalonia forbidden. Recommended by Kane and Bishop: a test that every dependent's `workbench.core` lock-file entry matches Core's (no package dependencies).

Advisories: Avalonia.BuildServices 12.0.0 runs an MSBuild telemetry task at build time (machine GUID, OS, CI provider, whether an AI agent ran the build); opt-out AVALONIA_TELEMETRY_OPTOUT=1. Set DOTNET_CLI_TELEMETRY_OPTOUT and TESTINGPLATFORM_TELEMETRY_OPTOUT in CI (WB-004) and document in WB-005. Not an NFR-06 breach (build/test only), but needs a Product Owner/team decision.

Lockout: Parker may not revise PR #112. Revision assigned to Lambert; re-review by Kane, Bishop and Ripley.

**Scribe note:** The telemetry advisory is settled by the Product Owner's build and test telemetry opt-out decision, below.
**Scribe note:** Superseded by the three reviewers' APPROVE verdicts for PR #112 at 9d491c9 after Lambert's revision, below.

### 2026-12-12: Build and test telemetry opt-out: set AVALONIA_TELEMETRY_OPTOUT, DOTNET_CLI_TELEMETRY_OPTOUT and TESTINGPLATFORM_TELEMETRY_OPTOUT in CI and document them for developers
**By:** Chris Woodruff (Product Owner)
**What:** Build and test telemetry opt-out: set AVALONIA_TELEMETRY_OPTOUT, DOTNET_CLI_TELEMETRY_OPTOUT and TESTINGPLATFORM_TELEMETRY_OPTOUT in CI and document them for developers
**References:** PR #112, WB-004, WB-005, NFR-06, Avalonia.BuildServices
**Why:** Product Owner decision, 2026-12-12, on Bishop's finding in the PR #112 review.

Avalonia.BuildServices (transitive via Avalonia 12.2.1) runs an MSBuild telemetry task on every build, sending Avalonia an anonymous machine GUID, OS and hardware class, CI provider and whether an AI coding agent ran the build. The .NET SDK and Microsoft.Testing.Platform (xunit.v3 test host) also send usage telemetry. None of this ships in the app, so NFR-06 is not breached, but the team opts out:

- WB-004 (CI workflow, Brett): set `AVALONIA_TELEMETRY_OPTOUT=1`, `DOTNET_CLI_TELEMETRY_OPTOUT=1` and `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` for every job.
- WB-005 (setup guide and prerequisite script, Brett): document all three variables and tell developers to set them locally; the prerequisite script reports whether they are set.

Scope: environment variables only. Blocking the Avalonia build task inside the build (e.g. a Directory.Build.targets override) is not adopted; it would need a spec-change PR.

### 2026-12-12: Review verdict: APPROVE PR #113 (spec-change, SEC-04/11/13 ACs) at 6ef9bfd; merge waits for Product Owner approval
**By:** Bishop
**What:** Review verdict: APPROVE PR #113 (spec-change, SEC-04/11/13 ACs) at 6ef9bfd; merge waits for Product Owner approval
**References:** PR #113, SEC-04, SEC-11, SEC-13
**Why:** Bishop re-reviewed PR #113 at 6ef9bfd (Brett's revision; Ripley and Kane locked out). The WB-050 fix is exact and the only change in that revision; the PR body matches the branch (+15/-2, spec only). SEC-04 (WB-024, WB-049), SEC-11 (WB-051, WB-052) and SEC-13 (WB-050) gaps are closed within the approved scope, consistent with NFR-06, WB-029 and WB-097. Verdict: APPROVE.

Merge requires the Product Owner's approval (working agreement 2). After merge, update issue bodies #24, #49, #50, #51 and #52 to match.

Advisories: if WB-105 (OpenTelemetry export) is ever scheduled, its spec-change must amend the new WB-050 telemetry-package test; WB-052 could say "document access" covers paths and arguments.

### 2026-12-12: Product Owner approves spec-change PR #113 (SEC-04, SEC-11, SEC-13 acceptance criteria)
**By:** Chris Woodruff (Product Owner)
**What:** Product Owner approves spec-change PR #113 (SEC-04, SEC-11, SEC-13 acceptance criteria)
**References:** PR #113, WB-024, WB-049, WB-050, WB-051, WB-052
**Why:** The Product Owner explicitly approved PR #113 on 2026-12-12, as working agreement 2 requires for any specification change. Bishop approved it at 6ef9bfd after revisions by Kane and Brett. It adds acceptance criteria to WB-024, WB-049, WB-050, WB-051 and WB-052. After merge the coordinator updates GitHub issues #24, #49, #50, #51 and #52 so their bodies match the new spec text.

### 2026-12-12: Review verdicts: APPROVE PR #112 (WB-003) at 9d491c9 after Lambert's revision
**By:** Kane, Bishop, Ripley
**What:** Review verdicts: APPROVE PR #112 (WB-003) at 9d491c9 after Lambert's revision
**References:** #3, PR #112, WB-003
**Why:** All three reviewers re-reviewed PR #112 at 9d491c9 (revision by Lambert; Parker locked out) and approved.

Kane: lock files regenerate byte-identical from an empty cache; clean CI-mode build 0 warnings, 8/8 tests; mutations (Avalonia in Cli, stale workbench.core entry, Avalonia in Core) each fail and revert clean; a stale Cli lock file passes locked restore, so only the new test catches it.
Bishop: lock-file change is removals only; Avalonia appears only in App's lock file; no version, source or package changes; new checks guard against recurrence.
Ripley: rule table matches spec 2.8 and ADR-0001; Core keeps all three checks; design extends to NFR-08.

Advisories for later issues: WB-004 CI must build with -p:ContinuousIntegrationBuild=true (locked restore) and set the telemetry opt-outs; consider checking raw <Reference> items; add a headless-only Tests rule in WB-072; consistency check assumes single target framework.

### 2026-12-12: Disposable Squad repos come from scripts/disposable-repo.sh under $TMPDIR; fresh projects report health "fail" until a team is cast
**By:** Kane
**What:** Disposable Squad repos come from scripts/disposable-repo.sh under $TMPDIR; fresh projects report health "fail" until a team is cast
**References:** #6, PR #115, WB-006, WB-014, spec 2.14, spec 2.18 agreement 10
**Why:** From WB-006 (PR #115). Live agent runs (agreement 10) use scripts/disposable-repo.sh. It makes repos under $TMPDIR/squad-workbench-disposable (you can change this with --base or SQUAD_DISPOSABLE_BASE). Variants are copilot (default), plain, orphan, two-layer and linked. Each run keeps a manifest. `cleanup <run>|--all` deletes the runs, any external worktrees they registered, and the base directory. The script won't create anything inside this repo (main checkout or a worktree) or inside any other git working tree. The only Squad commands it runs are init, health and --version, so it never starts an agent session.

Observed in Squad 2.0.0: right after `squad init`, `squad health --json` returns status "fail" and exits 1, because team, registry-charters and routing all fail with no cast members. Casting needs a live session, so the script leaves the roster empty. Tests and fixtures (WB-014) must not expect "pass" from a project that is only initialized. orphan and two-layer create a squad-state branch, git sync hooks and a passing state-backend check. `squad init --mode remote <team>` writes teamRoot relative to the project ("../team"), and it still creates .vscode/ even with --no-vscode-default.

### 2026-12-12: Review verdicts: REJECT PR #115 (WB-006 disposable repos); revision reassigned to Parker
**By:** Ripley, Bishop
**What:** Review verdicts: REJECT PR #115 (WB-006 disposable repos); revision reassigned to Parker
**References:** #6, PR #115, WB-006
**Why:** PR #115 (author Kane) at 69620a0.

Ripley REJECT; Bishop REJECT. Required:
R1. Location guard bypass: `phys_path` resolves only the existing part of --base, leaving `..` in the missing part; `is_within` and `existing_ancestor` miss it and `mkdir -p` then creates inside a git working tree (reproduced; real-world form puts a project inside this repository, breaking agreement 10). Missing parent directories created by mkdir -p are also left behind after cleanup. Fix: normalise or reject `.`/`..` in the base, require the parent to exist or track and remove created parents, and re-check the physical path (`pwd -P`) after mkdir before writing anything.
R2. Cleanup confused deputy: any directory with a forged one-line `.disposable-manifest` is deleted by `cleanup <dir>`; `cleanup --all` follows symlinks from the base glob and rm -rf's the real target (reproduced). No refusal for runs that contain or equal a repository root, $HOME or /. Fix: accept only direct, non-symlink children of the resolved base; mark the base itself; refuse runs that contain or equal a repo root, $HOME or /; validate manifest `repo=` lines against the run; optionally a random per-run token.

Also required (spec 2.15 rule: a fixed bug gets a test that fails without the fix): automated regression tests for R1 and R2.

Accepted as is: health "fail" on a freshly initialised project (valid report; casting needs a live run); docs in docs/dev/disposable-repos.md with the setup.md link deferred to after WB-005.

Advisories: cleanup --all should continue past one failure and report; workbench_roots should fail closed; document git 2.31 minimum; usage text prints ${TMPDIR:-/tmp} literally.

Lockout: Kane may not revise PR #115. Revision assigned to Parker; re-review by Ripley and Bishop.

**Scribe note:** Superseded by Ripley's and Bishop's APPROVE verdicts for PR #115 at 9df316d after Parker's revision, below.

### 2026-12-12: Live-test tag is the xUnit trait Category=Live; CI excludes it with --filter-not-trait; CI check names are build-test (<os>)
**By:** Brett
**What:** Live-test tag is the xUnit trait Category=Live; CI excludes it with --filter-not-trait; CI check names are build-test (<os>)
**References:** #4, PR #114, WB-004, WB-005, WB-003, spec 2.15, spec 2.16, NFR-03
**Why:** From WB-004 (PR #114, issue #4). Spec 2.15 says tests that need Copilot or the Squad CLI are tagged and excluded from CI; the spec does not name the tag. Team convention: tag them [Trait(TestCategories.Category, TestCategories.Live)] (constants in tests/Workbench.Tests/Conventions/TestCategories.cs, i.e. Category=Live). .github/workflows/ci.yml runs `dotnet test --solution Workbench.sln ... --filter-not-trait "Category=Live"`. A canary test, LiveTestExclusionTests.LiveTaggedTestDoesNotRunInCi, carries the trait and fails if GITHUB_ACTIONS=true, so a green CI run proves exclusion. Documented in CONTRIBUTING.md (Continuous integration > Live tests). Security traits (Bishop's [Trait("Security","SEC-nn")]) are independent and can sit on the same test.

Required status checks for branch protection (Product Owner applies, see PR #114 body): build-test (macos-latest), build-test (windows-latest), build-test (ubuntu-latest), source GitHub Actions (app_id 15368). Renaming the job or matrix breaks branch protection; change both together.

Finding for the team (not changed here): global.json pins 10.0.402 with rollForward latestFeature, so setup-dotnet installs and CI uses SDK 10.0.405. If the exact SDK is wanted everywhere, rollForward needs to change in a separate PR (WB-003 owner's call).

### 2026-12-12: Review verdicts: APPROVE PR #114 (WB-004 CI workflow) at b92ddb0; branch protection waits for the Product Owner
**By:** Kane, Bishop, Ripley
**What:** Review verdicts: APPROVE PR #114 (WB-004 CI workflow) at b92ddb0; branch protection waits for the Product Owner
**References:** #4, PR #114, WB-004, NFR-03
**Why:** PR #114 (author Brett) at b92ddb0, reviewed by Kane (test convention), Bishop (supply chain and security) and Ripley (issue and spec). All APPROVE, no required changes.

Evidence: run 49022579038 green on macos-latest, windows-latest and ubuntu-latest; formatting break a2b009d failed CI on all three (run 49022400663) and was reverted in 72350e2; 8 of 9 tests run in CI, the `Category=Live` canary is excluded and fails CI if the filter is removed or misspelled; actions pinned to verified release SHAs; permissions contents: read; persist-credentials false; no secrets; telemetry opt-outs set for every job; locked restore via -p:ContinuousIntegrationBuild=true; artifacts contain only TRX results.

Live-test convention: xUnit trait `[Trait(TestCategories.Category, TestCategories.Live)]` (Category=Live), excluded in CI with `--filter-not-trait "Category=Live"`, documented in CONTRIBUTING.md.

Branch protection (Product Owner to apply): require status checks `build-test (macos-latest)`, `build-test (windows-latest)`, `build-test (ubuntu-latest)` (GitHub Actions app id 15368) on main. Bishop advises enforce_admins true and considering Dependabot for github-actions pins.

Advisories: global.json rollForward latestFeature lets CI use SDK 10.0.405 vs pinned 10.0.402; changing to latestPatch or disable is a separate WB-003 follow-up if wanted. After PR #116 merges, docs/dev/setup.md should name the Category=Live trait. The repository is public although spec 0.2 creates it private; visibility is the Product Owner's call.

### 2026-12-12: Review verdicts: REJECT PR #116 (WB-005 setup guide); doc fixes reassigned to Ripley, Windows evidence waits on the Product Owner
**By:** Bishop, Kane
**What:** Review verdicts: REJECT PR #116 (WB-005 setup guide); doc fixes reassigned to Ripley, Windows evidence waits on the Product Owner
**References:** #5, PR #116, WB-005
**Why:** PR #116 (author Brett) at d72bb13.

Bishop REJECT (install instructions): docs/dev/setup.md lines 55, 87, 117, 120 pipe vendor install scripts into a shell with no warning that this runs a remote script unverified; lines 131-141 run dotnet-install.ps1 with -ExecutionPolicy Bypass without saying so, and download dotnet-install.sh with `curl -sSL` (no -f, so an error page could be executed). Fix: a note on those installers pointing to the package-manager route, and `-fsSL`. Scripts themselves: no leakage (tested with fake tools printing emails, tokens and env dumps), no unsafe command execution.

Kane REJECT (acceptance criteria): scripts/check-prerequisites.ps1 has never been run on any PowerShell, so "the script exits non-zero and names what is missing" and "a cross-platform script" are unproven for Windows. Everything runnable on macOS passed (guide walk, build 0 warnings, Cli, 8/8 tests, .sh failure cases all exit 1 naming the missing item, no token printed). Evidence options: Product Owner runs it on Windows (5.1 and 7, three cases); install PowerShell 7 on macOS with Product Owner approval (partial); a CI step on windows-latest (deferred, needs a Product Owner decision to accept the gap meanwhile).

Advisories: offline `gh auth status` reported as "not signed in"; Copilot marked ok with node missing; guide line 156 cites the wrong help page; Copilot sign-in only warns (Product Owner to confirm); replace eval with printenv; mention `.` in PATH risk.

Lockout: Brett may not revise PR #116. Doc fixes assigned to Ripley; re-review by Bishop and Kane.

**Scribe note:** Superseded by Bishop's and Kane's APPROVE verdicts for PR #116 at a3ccaa4 after Ripley's revision, below.

### 2026-12-12: WB-005: PowerShell 7 on macOS is the evidence for the .ps1 criterion; prerequisite script keeps warn-only Copilot sign-in and required telemetry variables
**By:** Chris Woodruff (Product Owner)
**What:** WB-005: PowerShell 7 on macOS is the evidence for the .ps1 criterion; prerequisite script keeps warn-only Copilot sign-in and required telemetry variables
**References:** PR #116, WB-005, WB-086
**Why:** Product Owner decisions, 2026-12-12, on PR #116 (WB-005).

1. Windows script evidence: install PowerShell 7 on the development Mac and run scripts/check-prerequisites.ps1 with pwsh in three cases (all present; one tool removed from PATH; one telemetry variable removed), recording output and exit codes in PR #116. The Product Owner accepts this as the evidence for the acceptance criterion "The script exits non-zero and names what is missing" for the .ps1. PowerShell 5.1 and Windows npm shim behaviour remain unverified; they are covered by the M5 Windows manual smoke run (WB-086).
2. Prerequisite script rules are kept: a Copilot credential that cannot be confirmed produces a warning, not a failure (Copilot CLI has no sign-in status command); an unset telemetry opt-out variable is a failure.

### 2026-12-12: Spike C: built-in TrayIcon for FR-10/11; Avalonia.Labs.Notifications recommended for FR-12 (needs spec-change); spikes/ isolated with its own props
**By:** Lambert
**What:** Spike C: built-in TrayIcon for FR-10/11; Avalonia.Labs.Notifications recommended for FR-12 (needs spec-change); spikes/ isolated with its own props
**References:** #9, PR #117, WB-009, Ripley, Brett, docs/spikes/spike-c-shell.md
**Why:** From WB-009 (PR #117, docs/spikes/spike-c-shell.md).

1. Tray and hide to tray: use Avalonia 12.2.1's built-in TrayIcon with ShutdownMode.OnExplicitShutdown, a cancelled Window.Closing that calls Hide(), and Quit through lifetime.Shutdown(). Draw the state and pending count into the icon bitmap at run time, because TrayIcon has no badge or title API. This was verified on macOS 27.3. Windows and Linux were not tested.
2. Notifications: recommend Avalonia.Labs.Notifications 12.2.0 behind INotificationService on all three systems. It is not in spec 2.17, so it needs a spec-change PR (agreement 9) before it can enter src/. On macOS it works only inside a .app bundle. Without a bundle, the manager is null and IsSupported must be false. Unsigned and ad-hoc bundles reach the system permission prompt. Whether notifications are delivered after "Allow" without Developer ID signing is unproven (human check H6). DesktopNotifications.Apple 1.3.1 and its forks are not viable: the native dylib is missing from the package and the code is a hard-coded stub.
3. Spikes isolation convention: spikes/ has its own Directory.Build.props and Directory.Packages.props, so spike-only packages never reach the root package list, src/ or tests/, and spikes are never added to Workbench.sln.
4. Spec follow-ups for Ripley: 2.12 should state that macOS notifications need a .app bundle, that the Windows and Linux rows now point to AvaloniaUI's Labs package rather than a "third-party library", and that the tray icon can be hidden behind the MacBook notch.

### 2026-12-12: Review verdicts: APPROVE PR #116 (WB-005 setup guide) at a3ccaa4 after Ripley's revision
**By:** Bishop, Kane
**What:** Review verdicts: APPROVE PR #116 (WB-005 setup guide) at a3ccaa4 after Ripley's revision
**References:** #5, PR #116, WB-005, WB-086
**Why:** PR #116 (author Brett; revision by Ripley, Brett locked out) at a3ccaa4.

Bishop APPROVE: every pipe-to-shell installer carries a warning and package-manager alternative; dotnet-install uses curl -fsSL; the -ExecutionPolicy Bypass explanation is accurate; scripts unchanged, no leakage.

Kane APPROVE: per the Product Owner decision, scripts/check-prerequisites.ps1 was run with PowerShell 7.7.1 (official osx-arm64 release, SHA256 verified, run from $TMPDIR, nothing installed system-wide): all present exit 0; gh removed from PATH exit 1 naming GitHub CLI; SDK not matching global.json exit 1; DOTNET_CLI_TELEMETRY_OPTOUT unset exit 1 naming it. No token, email or env dump in any output. Evidence posted on the PR. PowerShell 5.1 and Windows npm shims remain for WB-086.

Note: this Mac also has a Homebrew dotnet in /opt/homebrew/bin; with dotnetup's SDK off PATH it is picked up instead.

Lockout for wb-005 cleared on approval.

### 2026-12-12: Review verdicts: APPROVE PR #115 (WB-006) at 9df316d after Parker's revision
**By:** Ripley, Bishop
**What:** Review verdicts: APPROVE PR #115 (WB-006) at 9df316d after Parker's revision
**References:** #6, PR #115, WB-006
**Why:** PR #115 (author Kane; revision by Parker, Kane locked out) at 9df316d. Ripley and Bishop both APPROVE.

R1 fixed: `.`/`..` in the not-yet-existing part of --base or SQUAD_DISPOSABLE_BASE refused; parent must exist; base re-resolved and re-checked after mkdir; refuses /, $HOME, repo roots and git working trees. R2 fixed: runs are direct non-symlink children named <variant>.<token> matching the manifest; base carries a marker; repo= escapes and foreign .git refused; symlinks not followed; external worktrees at $HOME or in the repo refused. Regression test scripts/tests/disposable-repo.test.sh: 13/16 fail on 69620a0, 16/16 pass on 9df316d. All five variants create and clean up end to end with Squad 2.0.0. Agreement 10 holds (squad --version and init only, stdin closed). Cleanup needing the same --base as create is accepted.

Advisories: validated_run should also check `[ ! -L "$run" ]` after resolving; foreign-repo scan misses `.GIT` on case-insensitive APFS; $HOME check skipped when HOME unset; locked external worktrees stop cleanup safely; run the regression test in CI (follow-up); add the setup.md link to disposable-repos.md now that WB-005 is merged.

### 2026-12-12: WB-009 Spike C: Windows run carried to M5; check H6 run by the Product Owner before PR #117 merges
**By:** Chris Woodruff (Product Owner)
**What:** WB-009 Spike C: Windows run carried to M5; check H6 run by the Product Owner before PR #117 merges
**References:** #9, PR #117, WB-009, WB-080, WB-081, WB-043
**Why:** Product Owner decisions, 2026-12-12, on PR #117 (WB-009), after Ripley and Bishop rejected it only for the unfinished Windows task and the unresolved signed-bundle question (working agreement 8).

1. The Windows task of WB-009 ("Run the same app on a Windows machine or VM and record tray and notification behavior") is accepted as not tested and carried to M5. WB-080 (Windows notifications) and WB-081 (Windows tray) must verify the Avalonia.Labs.Notifications package on Windows (toast app name and icon, registry/COM side effects, click callback) with a fallback to a direct toast implementation if it fails. Adding those tasks to the WB-080/WB-081 issue text is a spec change and goes through a spec-change PR. M0 can close without the Windows run.
2. Check H6 (ad-hoc signed .app bundle: click Allow, then send a notification and see whether a banner appears) is run by the Product Owner on the development Mac before PR #117 merges, and the result is recorded in docs/spikes/spike-c-shell.md.

### 2026-12-12: WB-015: Product Owner has read and approved the threat model and security checklist (PR #111)
**By:** Chris Woodruff (Product Owner)
**What:** WB-015: Product Owner has read and approved the threat model and security checklist (PR #111)
**References:** #15, PR #111, WB-015
**Why:** The Product Owner reviewed WB-015 against its acceptance criteria and approved it on 2026-12-12. This meets the last acceptance criterion, "The Lead and the Product Owner have read it" (Ripley's read was recorded with his APPROVE at b154737). PR #111 is squash-merged.

Follow-up: GitHub's automated Copilot reviewer left four low-severity comments on PR #111 (an M3/M5 test dependency cycle, correlating allows with explicit human decisions, symlink refusal on all Squad-tab read paths, prerequisites for batch-file command injection). They were not part of the team review; Bishop triages them as follow-up changes to docs/security/.

### 2026-12-12: Product Owner sign-off: Spike A (WB-007) may run live Copilot sessions using the Product Owner's entitlement and credentials
**By:** Chris Woodruff (Product Owner)
**What:** Product Owner sign-off: Spike A (WB-007) may run live Copilot sessions using the Product Owner's entitlement and credentials
**References:** #7, WB-007
**Why:** Explicit sign-off given 2026-12-12 under working agreement 6 (credentials and spend). Parker may run live GitHub Copilot sessions for WB-007, using the Product Owner's existing signed-in Copilot CLI / gh credentials and Copilot entitlement.

Conditions: runs happen only in disposable repositories created by scripts/disposable-repo.sh outside this repository (agreement 10); no permission-opening flag is ever passed (SEC-02); the spike never reads, prints or stores token values; the number of live runs is kept to what the issue's tasks need; any "outside the project" path or URL used is a harmless scratch location under $TMPDIR or a public example URL. The sign-off covers WB-007 only; WB-008 and WB-010 need their own.

### 2026-12-12: Squad fixtures (WB-014): CLI-produced only, input-file edits allowed and recorded, output never edited; paths replaced with /workspace/<variant>; fixtures.json is the provenance manifest
**By:** Kane
**What:** Squad fixtures (WB-014): CLI-produced only, input-file edits allowed and recorded, output never edited; paths replaced with /workspace/<variant>; fixtures.json is the provenance manifest
**References:** #14, PR #118, WB-014, WB-050, WB-051, WB-052, WB-060, docs/spec/squad-workbench-spec.md#2.14
**Why:** tests/fixtures/squad/ holds Squad 2.0.0 output captured in disposable repos (scripts/disposable-repo.sh), roster populated with `squad cast` (no agent session). Command output is never hand-edited. When a state needs it, the input file (team.md, routing.md, config.json, casting/registry.json) is edited in the disposable project, and that edit is recorded in fixtures.json and the README. Run directories are replaced with /workspace/<variant> (team: /workspace/linked/team). fixtures.json records squadVersion, variant, commands, handEdits and exit code per file.
Findings: (1) `info` in 2.0.0 comes only from the team check (agents/rai or agents/fact-checker present without a team.md row); `squad cast` adds those rows, so it needs a team.md edit. (2) `warn` was produced via a conflicting routing.md row; legacy-charter warn could not be reproduced. (3) No-Squad dir still yields a full squad-health/v1 report, status fail, exit 1, so detection must use the directory, not the report. (4) The pending capabilities block only survives when the capabilities refresh fails (produced via unparsable casting/registry.json + `squad upgrade`). (5) modelProfile, costPolicy, models.costPolicy have no CLI writer in 2.0.0 (hand-edited). (6) A linked project's own squad.agent.md stays specialists=0 after the team is cast, even after `squad client sync`. (7) stateLocation not captured: `squad externalize` writes under the user profile, outside a disposable repo.

### 2026-12-12: Review verdicts on PR #118 (WB-014 Squad fixtures): Bishop APPROVE (privacy), Ripley REJECT; revision reassigned to Brett, permission payload to the Product Owner
**By:** Ripley
**What:** Review verdicts on PR #118 (WB-014 Squad fixtures): Bishop APPROVE (privacy), Ripley REJECT; revision reassigned to Brett, permission payload to the Product Owner
**References:** #14, PR #118, WB-014, 5.2
**Why:** PR #118 (author Kane) at bdde364.

Bishop APPROVE (privacy): no names, emails, tokens, host names or identifying paths in any of the 32 fixtures.

Ripley REJECT. Fixtures are genuine (pass, info, warn, roster, routing and complete capabilities reproduced byte-identical); input edits are legitimate and recorded; stateLocation and a charter warn are not gaps. Required:
1. Squad 2.0.0 has a fourth backend `external-stub` (`squad init --state-backend external-stub`; legacy `external` normalises to it). Add config/state-external-stub.json and health/state-external-stub.json; health metadata reports stateBackend "local" while the check message names external-stub, so note the mismatch and the normalisation in the README.
2. Add linked/project/.github/agents/squad.agent.md captured after the team is cast and after `squad client sync` (shows the stale specialists=0 block) with a fixtures.json entry; WB-052 needs it.
3. Spec 5.2 says WB-014 captures a fresh permission payload; the PR neither captures nor scopes it out. Needs a live Copilot session (Product Owner sign-off) or a spec-change moving it to WB-007/WB-010. Product Owner to decide.

Advisories: README overstates that "Squad accepted" hand-added model keys (cite the SDK readers instead); WB-052/WB-060 will need a derived malformed-block fixture; empty code span in the PR body.

Incident during review: three `squad cast` commands ran in the main working tree after a failed cd; all failed; coordinator confirmed roster, casting and tree unchanged.

Lockout: Kane may not revise PR #118. Items 1 and 2 assigned to Brett; re-review by Ripley and Bishop.

**Scribe note:** Superseded by Ripley's and Bishop's APPROVE verdicts for PR #118 at 212ff85 after Brett's revision, below; item 3 settled by the Product Owner's permission payload decision, below.

### 2026-12-12: Permission payload moves from WB-014 to the spikes; checklist-fix issue for Bishop; spec-change for WB-051/052 symlink confinement
**By:** Chris Woodruff (Product Owner)
**What:** Permission payload moves from WB-014 to the spikes; checklist-fix issue for Bishop; spec-change for WB-051/052 symlink confinement
**References:** WB-014, WB-037, WB-051, WB-052, WB-080, WB-081, 5.2, SEC-05, SEC-07
**Why:** Product Owner decisions, 2026-12-12.

1. Permission payload (spec 5.2, WB-037): not captured in WB-014. Ripley drafts a spec-change so 5.2 and WB-037 take the permission payload fixtures from WB-007 (SDK route) and WB-010 (ACP route) instead of WB-014. No extra live run. WB-014 closes on Squad fixtures once that spec change is approved.
2. Security checklist follow-ups from Bishop's triage of the automated comments on PR #111: open an issue "Fix SEC-05 and SEC-07 rows in the security checklist" owned by Bishop (SEC-05 owner moves to WB-049 with WB-078 as M5 follow-up; SEC-07 proposed rows and gap for WB-051/WB-052; control run for the SEC-05 attack test; threat-model wording at line 183). It starts when the Product Owner applies go:yes.
3. Ripley drafts a spec-change adding a symlink-confinement acceptance criterion (SEC-07) to WB-051 and WB-052.

These spec changes may be combined in one spec-change PR together with the WB-080/WB-081 Windows Labs-notification tasks already decided for Spike C. The Product Owner approves before merge.

### 2026-12-12: Review verdicts: APPROVE PR #118 (WB-014) at 212ff85; merge held until the Product Owner approves the payload spec change
**By:** Ripley, Bishop
**What:** Review verdicts: APPROVE PR #118 (WB-014) at 212ff85; merge held until the Product Owner approves the payload spec change
**References:** #14, PR #118, WB-014
**Why:** PR #118 (author Kane; revision by Brett, Kane locked out) at 212ff85.

Ripley APPROVE: external-stub config and health fixtures reproduced exactly (mismatch and legacy `external` normalisation documented, README lines 89-90); linked project squad.agent.md reproduced byte-identical (stale specialists=0); README modelProfile/costPolicy wording fixed; 33 fixtures all Squad 2.0.0; scope limited to tests/fixtures/squad. Condition: do not merge until the Product Owner approves the spec change moving the permission payload from WB-014 to WB-007/WB-010.

Bishop APPROVE (privacy): new and changed files contain no names, paths, tokens, SHAs or run tokens.

Note: during Ripley's reproduction, `scripts/disposable-repo.sh cleanup --all` reported 7 entries it could not remove in his separate base; he removed the base manually. To be checked as a possible script issue.

### 2026-12-12: Review verdicts: REJECT spec-change PR #120 (M0 follow-ups); revision reassigned to Brett
**By:** Kane, Bishop
**What:** Review verdicts: REJECT spec-change PR #120 (M0 follow-ups); revision reassigned to Brett
**References:** PR #120, WB-007, WB-010, WB-037, WB-051, WB-052, WB-080, WB-081
**Why:** PR #120 (author Ripley) at 141b554. Kane REJECT (testability), Bishop REJECT (security). Scope, dependencies, 5.1/5.2 wording and the WB-080/081 carry-over otherwise match the Product Owner's decisions.

Required:
1. WB-037 needs execute, file-write and URL-fetch payload fixtures, but WB-007 does not guarantee them. Add a WB-007 acceptance criterion: committed fixtures under a named path include at least one execute, one file-write and one URL-fetch payload (from runs WB-007 already plans; no extra live run). Mirror for WB-010 (its single "fresh permission payload") or state that WB-037's coverage criterion is met by the fixtures of the route WB-011 selects.
2. (Kane and Bishop) WB-051 and WB-052 SEC-07 criteria test only a symlinked final file. Extend both: refused when the file OR a parent directory is a symlink leaving the accepted root (WB-051: `.squad`; WB-052: `.squad`, `.github`, `.github/agents`), as WB-053 already requires.
3. State the result of a refusal: WB-051 reports config as refused/unreadable with a warning and the rest of the Squad tab works; WB-052 falls back to team.md with the source shown when the capabilities file is refused, and shows no roster with a warning when both are refused; tests assert sentinel content from outside never appears.
4. WB-080's Windows Labs criterion must say it is a manual check on Windows 10 1809+ (not CI), recorded in a named place (e.g. a WB-080 results section or the Windows table in docs/spikes/spike-c-shell.md) with observed app name and icon, registry/COM side effects, click callback, and which implementation was chosen and why. Drop the tautological "either that package or the fallback" wording.
5. WB-081's H9 task needs an acceptance criterion: each H9 Windows row has a recorded result, in a named place, from a manual run on Windows.

Advisories: merge #117 before #120 so the H9 reference resolves; 5.2 describes the ACP shape and SDK-route payloads may differ, so WB-037's mapping should expect that; Windows symlink tests may need Developer Mode or junctions (Bishop's checklist issue #119).

Lockout: Ripley may not revise PR #120. Revision assigned to Brett; re-review by Kane and Bishop; Product Owner approval before merge.

**Scribe note:** Superseded by Kane's and Bishop's APPROVE verdicts for PR #120 at 09f14d3 after Brett's revision, below.

### 2026-12-12: Spike A (WB-007): PASS on the SDK bundled runtime; Option 1 only with the bundled runtime, never CliPath; pin Squad.Agents.AI 2.0.0 + GitHub.Copilot.SDK 1.0.29
**By:** Parker
**What:** Spike A (WB-007): PASS on the SDK bundled runtime; Option 1 only with the bundled runtime, never CliPath; pin Squad.Agents.AI 2.0.0 + GitHub.Copilot.SDK 1.0.29
**References:** #7, PR #121, WB-007, WB-011, WB-024, WB-035, WB-046, PR #120, docs/spikes/spike-a-sdk-approvals.md, Bishop, Ripley
**Why:** From WB-007 (PR #121). Five live sessions, each in its own disposable repository. Every permission request (7 in total) was held for 300 s. Allow changed the target file and deny left it byte-identical, across shell, a write outside the project and a URL fetch. fullCommandText carries the literal command. Verdict against the 2.13 rule: PASS (bundled runtime).

Limits for WB-011 and the adapter:
1. Never set SquadAgentOptions.CliPath. With a full CLI, Squad.Agents.AI 2.0.0 adds --allow-all to Connection args, and its routing guard restores the flag if it is removed in ConfigureCopilotClient (proven with a fake recorder executable). SEC-02 cannot be met on that route.
2. PermissionDecision is [Experimental("GHCP001")], so the adapter must suppress GHCP001. Re-capture fixtures whenever the SDK is upgraded.
3. Bundled runtime: a path outside the project does not raise a separate request. It appears only in the shell request's possiblePaths, so the approval card must show possiblePaths and possibleUrls. URL fetches raise a separate `url` request before the shell request.
4. Return only ApproveOnce or Reject (SEC-01). Ignore canOfferSessionApproval. Do not trust commands[].readOnly: it said true for `echo ... >> file`.

Versions: Squad.Agents.AI 2.0.0 (latest stable) and GitHub.Copilot.SDK 1.0.29. Latest stable SDK is 1.0.34, but Squad's buildTransitive bridge pins 1.0.29 and its bundled runtime copilot-runtime 1.0.107. The runtime is downloaded at build time from GitHub releases, keyed by RID and checked by SHA-256. It is not inside the nupkg. SDK 1.0.29 (protocol 3) cannot drive the installed full CLI 1.0.124 (protocol 4).

No write-kind payload was captured, because the planned runs produced shell requests with hasWriteFileRedirection. This is recorded in the doc in line with the coordinator's PR #120 note. No extra live run was made.

### 2026-12-12: Review verdicts: APPROVE spec-change PR #120 at 09f14d3 after Brett's revision; awaiting Product Owner approval
**By:** Kane, Bishop
**What:** Review verdicts: APPROVE spec-change PR #120 at 09f14d3 after Brett's revision; awaiting Product Owner approval
**References:** PR #120, PR #118, PR #117, PR #121
**Why:** PR #120 (author Ripley; revision by Brett, Ripley locked out) at 09f14d3. Kane APPROVE (testability) and Bishop APPROVE (security). All five required items fixed: WB-007/WB-010/WB-037 fixture kinds aligned with Spike A (satisfiable by PR #121's committed fixtures marker-allow, outside-allow, url-allow); WB-051/WB-052 parent-directory symlink cases with sentinel assertions; refusal results defined and fail closed; WB-080 manual Windows check recorded in a named section; WB-081 H9 criterion. WB-037's dependency on WB-011 respects 3.4 with no cycle. Scope: spec only, blocks WB-007, WB-010, WB-037, WB-051, WB-052, WB-080, WB-081 and 5.2.

Advisories: WB-052 could also record a warning when the capabilities file is refused; Windows tests should cover directory junctions (checklist issue #119); align "file-write" vs "execute-with-write" wording; WB-037 could explicitly assert the outside path from possiblePaths appears on the card.

Merge order: #117 before #120 (H9 reference). Merge requires the Product Owner's approval (working agreement 2); #118 (WB-014) merges after.

### 2026-12-12: Review verdicts on PR #121 (WB-007 Spike A): Ripley APPROVE, Bishop REJECT; revision reassigned to Kane (no live runs)
**By:** Ripley, Bishop
**What:** Review verdicts on PR #121 (WB-007 Spike A): Ripley APPROVE, Bishop REJECT; revision reassigned to Kane (no live runs)
**References:** #7, PR #121, WB-007, WB-011, WB-036, WB-037, SEC-01, SEC-02
**Why:** PR #121 (author Parker) at 047c5ce.

Ripley APPROVE: all criteria and tasks met; PASS correctly scoped to the bundled runtime; lists what WB-011 must decide (bundled runtime only with "CliPath never set" as the SEC-02 requirement; pins [2.0.0]/[1.0.29]; runtime binary source and pinning; GHCP001 suppression; spec-change for 2.13 rows, 5.2 SDK section, 2.21, SEC-02 wording; approval-card rules; whether Spike D still runs; where a write-kind payload comes from; holds over 5 minutes).

Bishop REJECT. Live runs met every sign-off condition. Required:
1. Program.cs SEC-02 guard checks SquadAgentOptions.CliArgs, but Squad.Agents.AI injects --allow-all into CopilotClientOptions.Connection args; RunSquadAsync sets CliPath = o.Cli under a "CliPath stays null" comment. `live --host squad --cli <real copilot>` would start a live session with --allow-all. `probe-launch` has no Guard and no check that --cli is a fake recorder. Fix: refuse --cli with --host squad in live mode; inspect client.Connection args in ConfigureCopilotClient and throw on any forbidden flag; probe-launch refuses anything but a recorder under $TMPDIR.
2. Doc's SEC-02 section overstates evidence ("refuses to start", "11 checks forbiddenFound []"): state that the real evidence is Connection == null plus the ps captures.
3. Add to limits/follow-ups: delegation to team-member sessions never exercised (does the custom handler cover subagent tool calls, or Squad's default ApproveAll? owner WB-008/WB-036); default handler is ApproveAll (adapter sets it on every session; test asserts not default); handler exception and cancellation behaviour untested, signature has no CancellationToken (WB-036, SEC-03); possiblePaths is parser output, not containment (url-allow.02 has a URL in possiblePaths; cd/variables/subshells hide targets); one curl raises url then shell requests with the same toolCallId, never carry approval across; readOnly not a safety signal belongs in the four limits.
4. Factual error: doc says canOfferSessionApproval false and commandIdentifiers empty; url-allow.02.shell.request.json has true and ["curl"].
5. Follow-ups must name WB-036 and WB-037.
6. Runtime download trust model: SHA256SUMS fetched from the same release (catches corruption, not compromise); no repo-pinned hash, no signature/attestation; COPILOT_CLI_DOWNLOAD_BASE_URL / CopilotCliReleaseBaseUrl redirect both; obj/ cache trusted by a marker; lock files do not cover it. State it.

Advisories: also fix the Program.cs "CliPath stays null" comment (Ripley); commit heldSeconds evidence into result fixtures (Ripley); checklist row Sec02_FlagAddedByDependency_IsStripped cannot work as written (fold into #119); Guard uses ResolveLinkTarget(true) (last component only); no lock file for spike; >5 min holds untested.

Lockout: Parker may not revise PR #121. Revision assigned to Kane, code and docs only, no live runs; re-review by Bishop.

**Scribe note:** Superseded by Bishop's re-review of revision efed53d, below (items 1, 2, 3 and 5 fixed), and then by Ripley's and Bishop's APPROVE verdicts for PR #121 at 820b8e6.

### 2026-12-12: Review verdict: REJECT PR #121 revision efed53d (two doc gaps); revision reassigned to Brett
**By:** Bishop
**What:** Review verdict: REJECT PR #121 revision efed53d (two doc gaps); revision reassigned to Brett
**References:** #7, PR #121, WB-007, WB-024, SEC-02
**Why:** Bishop re-reviewed PR #121 at efed53d (Kane's revision; Parker locked out). Items 1, 2, 3 and 5 fixed; guards verified with a fake recorder and by decompiling Squad.Agents.AI 2.0.0 (the ConfigureCopilotClient hook sees the final Connection). Verdict: REJECT.

Required:
4. docs/spikes/spike-a-sdk-approvals.md line 112 wrongly says the two `url` fixtures have no PromptRequest; both have {kind: "url", intention, toolCallId, url} without canOfferSessionApproval/commandIdentifiers. Correct it.
6. Trust model misses run-time substitution: SDK 1.0.29 CopilotClient reads COPILOT_CLI_PATH (connection env, then CopilotClientOptions.Environment, then process env) and starts that executable instead of the bundled runtime; ResolveDefaultConnection honours COPILOT_SDK_DEFAULT_CONNECTION. "Connection == null means bundled runtime" is false when set. Add both to the trust model, qualify the "null means bundled" statements (doc and Program.cs hook comment/message), and make the WB-024 follow-up require the adapter to control or refuse these variables. Optional: squad-host hook refuses to start when either is set.

Advisories: RequireRecorder skips line 0 (a `#!/.../copilot` shebang passes); copilot|exec check is a tripwire only; note in the doc that the hook is effectively final (Squad restores only Connection and WorkingDirectory after it); check environment-based allow-all at WB-024.

Lockout: Parker and Kane may not revise PR #121. Revision assigned to Brett (docs and spike code only, no live runs); re-review by Bishop.

**Scribe note:** Superseded by Ripley's and Bishop's APPROVE verdicts for PR #121 at 820b8e6 after Brett's revision, below.

### 2026-12-12: Review verdicts: APPROVE PR #121 (WB-007 Spike A) at 820b8e6; Spike A PASSES on the bundled runtime only
**By:** Ripley, Bishop
**What:** Review verdicts: APPROVE PR #121 (WB-007 Spike A) at 820b8e6; Spike A PASSES on the bundled runtime only
**References:** #7, PR #121, WB-007, WB-011, WB-024
**Why:** PR #121 (author Parker; revisions by Kane, then Brett; Parker and Kane locked out) at 820b8e6. Ripley APPROVE (at 047c5ce, content unchanged in substance since) and Bishop APPROVE (at 820b8e6).

Result: Spike A PASSES the 2.13 decision rule on the Copilot SDK's bundled runtime only (5-minute hold, literal command, deny leaves no side effect). The full-CLI route via Squad.Agents.AI fails SEC-02 (--allow-all injected and re-added). Ten limits recorded for WB-011/WB-024/WB-035/WB-036/WB-037, including: never set CliPath; COPILOT_CLI_PATH and COPILOT_SDK_DEFAULT_CONNECTION can substitute the runtime and must be controlled or refused; default handler is ApproveAll; delegation to team-member sessions untested; possiblePaths is the runtime's parse only; readOnly not a safety signal; handler exception/cancellation untested.

Bishop's advisories for WB-024: COPILOT_CLI_PATH lookup order is transport-specific (child-process uses connection env or Options.Environment, process env only when both null; inprocess reads process env and loads a native library; inprocess with Squad's WorkingDirectory fails closed); also check inherited variables such as NODE_OPTIONS; fixture README could note the "bundled runtime" label condition.

### 2026-12-12: WB-010 (Spike D) closed as not planned now; Spike B (WB-008) live runs signed off with the delegation/approval-routing check
**By:** Chris Woodruff (Product Owner)
**What:** WB-010 (Spike D) closed as not planned now; Spike B (WB-008) live runs signed off with the delegation/approval-routing check
**References:** #10, #8, #11, WB-010, WB-008, WB-011, SEC-01
**Why:** Product Owner decisions, 2026-12-12.

1. Spike A (WB-007) passed the spec 2.13 decision rule on the bundled runtime, so Option 1 is chosen and Spike D is not needed. WB-010 is closed as not planned now rather than at the M0 exit review, so WB-011 is not blocked by it. The M0 exit review (WB-018) confirms this closure. If Option 1 later fails (for example the experimental GHCP001 API changes), Spike D can be reopened.
2. Explicit sign-off under working agreement 6 for live Copilot sessions in WB-008 (Spike B), using the Product Owner's existing credentials and entitlement, under the same binding conditions as Spike A: disposable repositories only; no permission-opening flag; the harness denies every permission request except one marker append under test; runtime-override variables COPILOT_CLI_PATH and COPILOT_SDK_DEFAULT_CONNECTION unset; no token or environment values read, printed or committed; redacted fixtures; minimal runs. Spike B additionally checks whether tool calls made inside team-member (subagent) sessions reach the custom permission handler or Squad's default ApproveAll handler (SEC-01 risk from Spike A).

### 2026-12-12: Product Owner approves spec-change PR #120 (M0 follow-ups)
**By:** Chris Woodruff (Product Owner)
**What:** Product Owner approves spec-change PR #120 (M0 follow-ups)
**References:** PR #120, PR #118
**Why:** The Product Owner explicitly approved PR #120 on 2026-12-12, as working agreement 2 requires. Kane and Bishop approved it at 09f14d3 after Brett's revision. Changes: WB-007/WB-010/WB-037 payload fixtures and route (5.2), WB-051/WB-052 SEC-07 symlink confinement including parent directories and refusal results, WB-080/WB-081 manual Windows checks. After merge the coordinator updates issues #7, #10, #37, #51, #52, #80, #81 to match, then merges PR #118 (WB-014), which was held for this approval.

### 2026-12-12: Issue #119 released: Product Owner instructed the coordinator to apply go:yes
**By:** Chris Woodruff (Product Owner)
**What:** Issue #119 released: Product Owner instructed the coordinator to apply go:yes
**References:** #119, #15
**Why:** On 2026-12-12 the Product Owner explicitly instructed the coordinator to add go:yes to issue #119 ("Fix SEC-05 and SEC-07 rows in the security checklist", owner Bishop) and proceed. Working agreement 3 is satisfied: go:yes is applied and its dependency #15 (WB-015) is closed.

