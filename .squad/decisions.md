# Squad Decisions

## Active Decisions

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
