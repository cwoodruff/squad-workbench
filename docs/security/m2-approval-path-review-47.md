## Bishop: M2 security review of the approval path (main @ 031122a)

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

