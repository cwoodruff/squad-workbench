## Bishop: M2 security review of the approval path (main @ 031122a)

> **Status at M2 exit (2026-12-18).** The review below is a snapshot at `031122a` and is kept as written. Since then:
>
> - [#47](https://github.com/cwoodruff/squad-workbench/issues/47) was closed by the Product Owner on 2026-12-18 ([closing comment](https://github.com/cwoodruff/squad-workbench/issues/47#issuecomment-7842927991)).
> - [#179](https://github.com/cwoodruff/squad-workbench/issues/179) is fixed by [#174](https://github.com/cwoodruff/squad-workbench/pull/174). The remainder (space-like characters and homoglyphs, and the SEC-10 test gaps) is tracked in [#195](https://github.com/cwoodruff/squad-workbench/issues/195) and [#197](https://github.com/cwoodruff/squad-workbench/issues/197) (M3).
> - [#180](https://github.com/cwoodruff/squad-workbench/issues/180) is fixed by [#194](https://github.com/cwoodruff/squad-workbench/pull/194).
> - [#182](https://github.com/cwoodruff/squad-workbench/issues/182) is fixed.
> - [#181](https://github.com/cwoodruff/squad-workbench/issues/181) (the Write and MCP cards do not show the payload) is an accepted follow-up.
> - In the closing comment on #47, the Product Owner accepted three residual risks that have no issue:
>   1. Nothing limits how many paths and URLs one request can carry, and the set of used approval ids grows for as long as the broker runs.
>   2. Secrets in commands are redacted only by pattern matching.
>   3. The CLI uses the deny-all broker.

**Verdict: code review PASSES, no bypass found. #47 stays OPEN: its acceptance criteria are not yet met (evidence gaps below).**

### Reviewed and sound
- **Fail closed:** `CopilotPermissionHandler` rejects on any exception, null request, cancelled session, publish (journal) failure, over-long field, invalid or non-Allowed resolution. Allow needs `ReferenceEquals(AllowOnce)` + `State==Allowed` + not always-denied kind. Unknown kinds are denied without asking. `DenyAllApprovalBroker` is only the SessionManager default, so the CLI is deny-all (safe).
- **No human-less approval path:** a request leaves `Pending` only through `Decide(AllowOnce)`, deny, expiry (Expired, never Allowed), or cancel. Timeout is opt-in, bounded, and a failing settings source means no timeout. Ids are single-use.
- **SEC-02:** `LaunchGuard` refuses the allow-all/yolo/allow-tool/url/add-dir flags and COPILOT_ALLOW_ALL, NODE_OPTIONS, CLI path override env.
- **TOCTOU:** the `ApprovalRequest` is an immutable record. The card and the decision key off the same id, and the decision is made through `TryDecide`. A click that loses to expiry or cancel is shown as "not changed", not as allowed.
- **2000-char limit:** over-long fields are refused unseen (never truncated) and journaled with lengths only. `Bound()` truncation is unreachable after that check.
- **Display:** `MakeVisible` escapes controls, format, bidi and line/paragraph separators, and a lone backslash, so the literal text is not reordered or hidden.
- **Quit/hide:** hiding keeps the sessions and approvals alive. Quit denies pending approvals before and during stop (re-denies on PendingChanged), and the app stays open if a session does not stop. Cancelling the confirmation changes nothing.
- **Journal:** request and outcome entries are written before the decision is returned. The journal text is redacted by `SecretRedactor`.
- Member attribution is labelled "Reported by the agent, not verified".

### Unmet acceptance criteria
1. **No review committed under `docs/security/`.** This comment is the review. I am not committing it, because I was told not to edit main. Ripley or Kane can commit it.
2. **Checklist rows SEC-01/02/03/10 are not Passing**, and the named tests do not exist by those names (nor with SEC traits). Filed as a new issue (see Findings).
3. "Every finding has an issue and is fixed or accepted by the PO" is still pending: #179 and #180 are open and the new findings need PO acceptance.
4. I could not run the suite here: the worktree's global.json needs SDK 10.0.405 and only 10.0.402 is installed. Test claims rest on reading the tests, not on a run.

### Findings (new issues)
- Write shows only the file name and MCP only server/tool. The content, diff and arguments are not shown. The model-supplied Title is the card headline. Medium.
- Checklist/test-name/trait gap and missing committed review (item 2 above).

### Residual risks (not blocking)
- #179: space-like characters (U+00A0, U+3000, U+2000–200A) are not escaped, homoglyphs (Cyrillic) are not flagged, and member names are agent-supplied.
- #180: a decision that arrives before the adapter announces the request is missing from the journal (audit gap). Still fail-closed.
- The CLI uses DenyAll, so there is no interactive approval from the CLI. This is intended for now.
- The live tests (`LiveSideEffectTests`, `WB_LIVE_COPILOT=1`) are skipped by default and have not been run in CI. Manual smoke runs #86 and #87 are open.
- Unbounded counts of PossiblePaths/URLs (each is limited to 2000 characters, the number is not). The `_used` id set grows without limit for the life of the broker. Both are minor.
- Secrets in commands are redacted by pattern only and could still appear in the journal.

