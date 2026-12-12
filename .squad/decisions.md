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

## Governance

- All meaningful changes require team consensus
- Document architectural decisions here
- Keep history focused on work, decisions focused on direction
