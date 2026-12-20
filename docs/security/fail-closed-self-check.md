# Fail-closed self-check for security-path pull requests

- Issue: [#208](https://github.com/cwoodruff/squad-workbench/issues/208), a retro action from 2026-12-19.
- Applies to: the author of every pull request that changes a security path, and the reviewers of that pull request.
- Companions: the [pull request template](../../.github/pull_request_template.md), which carries the two items as a checklist; the [security test checklist](checklist.md), which names the tests per SEC requirement; the review gates in [`.squad/routing.md`](../../.squad/routing.md).
- This is team process, not specification text. Section 2.19 already requires a named test for every security requirement a change touches. This check makes that concrete for the branches and guards a change adds. If it disagrees with the specification, the specification wins.

## Why

Most REJECTs on security-relevant pull requests in the week before the retro were fail-closed branches that no test exercised, or tests that did not fail when the guard was gone:

- #194: an allow that had already run could be journaled as Cancelled after the pump timeout. The timeout branch had no test.
- #199: a first sweep that threw failed open. The re-review then found a fail-closed branch that no test drove.
- #148: with the guard removed, a fake hung instead of failing, so the test could never prove the guard.
- #152: the same pattern.

Each one cost at least one full review round and locked the author out of the revision. The author can catch every one of them before asking for review.

## What counts as a security path

A security path is any change labelled `area:security`, and any change, whatever its labels, that touches tool-call approvals, process spawning, file access, credentials, environment variables or CI secrets. This covers working agreement 5 (specification section 2.18: `area:security`, process spawning, file access, approvals) and the credential, environment and CI-secret areas of the review gates in `.squad/routing.md`. The pull request template, `CONTRIBUTING.md` and `.squad/routing.md` use this same sentence. When unsure, treat it as a security path.

## Item 1: every new fail-closed branch has a test that drives it

A fail-closed branch is any new path on a security path that is not the happy path:

- a `catch` or exception filter;
- a timeout, including `WaitAsync`, `CancelAfter` and a pump or drain deadline;
- a cancellation path (`OperationCanceledException`, a cancelled token, a stopped session);
- an `else`, a `default:` arm, a `null` or unknown-value check, or an early `return` that refuses.

For each one, the author names the test that reaches that branch and the assertion that shows the safe outcome. The safe outcome is the one the requirement names: deny, refuse, report unavailable, do not open, do not record an allow. A test that only shows "no exception" does not count.

If a branch cannot be driven by a test, the pull request says why and what covers it instead. The reviewer decides whether that is enough.

## Item 2: every new guard is shown to fail first

A guard is the check that makes a fail-closed branch fail closed: the comparison, the refusal, the `catch` that turns a failure into deny.

For each new guard, the author:

1. removes or inverts the guard locally (for example, deletes the `catch`, or changes `== AllowOnce` to `!= Deny`);
2. runs the named test and sees it **fail with an assertion**, not hang and not time out at the test runner;
3. restores the guard and sees the test pass;
4. writes down what was removed, which test failed, the failure message (one line is enough) and how long the failing run took.

A test that waits for something must have a bounded wait (for example `WaitAsync` with a short timeout, or a `CancellationTokenSource` with `CancelAfter`), so that a missing guard is reported as a failure within seconds. A fake that blocks forever when the code under test misbehaves hides the defect; make it fail or return instead (#148).

Do not commit the removed guard. The evidence is the written record in the pull request.

### Removing a guard so the result means something

These come from the first pull requests that filled in the check (#215, #223, #234, #243, #244, #245, #247):

- **One removal per clause.** A guard made of several conditions gets one row per condition, each removed on its own. #234 removed each clause of `IsPlainSegment` (`.` and `..`, the length cap, separators, control characters) and recorded which cases failed for each. A removal of the whole guard cannot show that every clause is tested.
- **A filtered `catch` needs two removals.** For `catch (X) when (condition)`, make the filter never true (the `catch` is gone, so the failure escapes) and always true (the `catch` swallows what it must not, such as the caller's own cancellation). Each direction needs its own test. #244 and #245 recorded both for `catch (OperationCanceledException) when (!ct.IsCancellationRequested)`.
- **Keep the mutated code compiling and reachable.** Deleting a branch can trip the analyzers (for example CS0162, unreachable code). Use a condition the compiler cannot fold, such as `&& name.Length < 0` or a `when` that is never true, and say in the row what you wrote.
- **Check that the mutation changes behaviour.** Some edits are equivalent to the original. For example, `ip?.AddressFamily != V6` is still true when `ip` is null, so it lets the same inputs through. Read the mutated condition's truth table before you trust "no test failed".
- **A mutation that survives is recorded, not dropped.** If no test fails with a guard removed, the row says so, and the pull request does one of these:
  - deletes the guard, because it is redundant (#215 removed a `Directory.Exists` check that `RegularFile` already covers);
  - names the other layer that covers it and shows that the test fails once both are removed (#223, the locator's `PATH` skip and `RealPath`);
  - keeps it as defence in depth and says why it cannot fail on its own (#247, M12).
- **A guard that only runs on one system** is proved where it runs. Either run the mutation in CI through a throwaway pull request that is closed unmerged and link it (#215 used #227 for its Windows-only rows), or mark the row "CI only" and say which CI test covers it.
- **Scripts and workflows count too.** In a shell script the guard is the condition (for example `[ "$body" = "$2" ]`) and the test is a named control case. Give each control an outer time limit so that a missing guard ends as a failure, not a stalled job (#243's `run_server_control <limit> <tag> <fn>`).

## How to fill it in

The template has a table. One row per new branch or guard:

| Branch or guard (file and member) | Test | Safe outcome asserted | Fail-first: what was removed, what failed |
|---|---|---|---|
| `TranscriptRecorder.CloseApprovals`, a broker result of Allowed whose outcome the adapter never reported | `ApprovalJournalTests.AnOutcomeTheAdapterNeverReportedIsTheBrokersDenialOrCancelled`, `ApprovalState.Allowed` case | journal entry is unconfirmed, never Cancelled or Denied | mapped Allowed back to Cancelled in `CloseApprovals`; the Allowed cases of this test and of `ARequestWhoseAnnouncementIsOvertakenByAStopIsJournaledWithItsOutcome` failed on the journaled outcome |

This row is the #194 safety net as merged (see the 2026-12-18 decision on #180). The fail-first record is the one from the #194 re-review. If the pull request adds no such branch or guard, write `N/A: no new fail-closed branch or guard on a security path` and say in one sentence why the change is not a security path or adds no branch.

Keep the heading `## Security-path self-check`, both checkboxes and the four columns, also when you write the body by hand (for example with `gh pr create --body`, which does not load the template). A section under another name, or a list of checks and results without a fail-first record for each new guard, does not meet item 2. The reviewer treats it as missing.

More real tables to copy from: #234 (document provider, file access: one row per refusal and per clause), #244 (backend-aware reads: filtered catches in both directions) and #245 (linked teams: identity checks on home and volume roots).

## First use

#208's "Done when" names the first M3 security-path pull requests. Each one recorded a fail-first table:

| Issue | Pull request | What it recorded |
|---|---|---|
| #49, locate and start the Squad CLI | #223 | 17 guards removed one at a time (environment reduction, tree kill, output cap, shim refusal, path checks), each with the tests that failed. Includes the two-layer note on the locator and a bounded failure (30 s `WaitAsync`, not a hang) for the reader grace. |
| #51, read Squad configuration | #215 | 22 guards (confinement, SEC-11 names, hint bounds, I/O errors), the redundant guard it deleted, and Windows-only rows proved in CI through #227. |
| #53, Squad documents with confinement | #234 | The four-column table from the template: 17 rows, one per refusal and per clause. |

#215 and #223 were opened before the template section merged (#213), so their tables have two columns (guard removed, tests that failed). Each one's safe outcomes are in its acceptance criteria. Later pull requests use the four columns.

## What the reviewer does

The reviewer of a security-path pull request (and the Security reviewer, when working agreement 5 requires one):

1. lists the new `catch`, timeout, cancellation, `else`/`default` and early-return branches in the diff, and checks that each one has a row;
2. reads each named test and checks that it reaches that branch and asserts the safe outcome, not only that nothing threw;
3. repeats the fail-first step for at least one guard, chosen by the reviewer, and records the result in the review;
4. returns REJECT when a branch has no row, a test does not reach its branch, or a test hangs instead of failing with the guard removed. An `N/A` that does not hold up is also a REJECT.
