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

## Governance

- All meaningful changes require team consensus
- Document architectural decisions here
- Keep history focused on work, decisions focused on direction
