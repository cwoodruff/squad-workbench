<!-- One issue per pull request. Branch name: squad/{issue-number}-{slug}. Title: Conventional Commits. -->

Closes #

## Summary

<!-- What this pull request changes and why. -->

## Acceptance criteria

<!-- Copy every acceptance criterion from the linked issue. Check each one off and say how it is met. -->

- [ ] Criterion: how it is met

## Security-path self-check

<!-- Required when the change touches a security path. A security path is any change labelled `area:security`, and any change, whatever its labels, that touches tool-call approvals, process spawning, file access, credentials, environment variables or CI secrets. Guidance: docs/security/fail-closed-self-check.md. Keep this heading, both items and the table also when you write the body by hand (for example with `gh pr create --body`, which does not load this template). Otherwise write "N/A: not a security path" and say why in one sentence. -->

- [ ] Every new `catch`, timeout, cancellation, `else`/`default` or early-return branch on a security path is driven by a named test that asserts the fail-closed outcome (deny, refuse, report unavailable), not only that nothing threw
- [ ] Every new guard was shown to fail first: with the guard removed or inverted locally, its test fails with an assertion (it does not hang), and the row below says what was removed and what failed

| Branch or guard (file and member) | Test | Safe outcome asserted | Fail-first: what was removed, what failed |
|---|---|---|---|
| | | | |

## Definition of done

From [specification section 2.19](https://github.com/cwoodruff/squad-workbench/blob/main/docs/spec/squad-workbench-spec.md#219-definition-of-done). Mark an item N/A with a reason when it does not apply.

- [ ] Every acceptance criterion is met and checked off in this pull request
- [ ] New behavior has tests at the right layer from section 2.15, and CI is green on all three systems. The tests follow the two [test discipline rules](https://github.com/cwoodruff/squad-workbench/blob/main/CONTRIBUTING.md#test-discipline): wait on the state you assert, not on a proxy; no static mutable state shared across parallel test classes
- [ ] Security requirements touched by the change have a named test
- [ ] No new warnings, no skipped tests without a linked issue
- [ ] User-visible behavior is reflected in the user guide once it exists
- [ ] Reviewed under working agreement 5 by a team member who did not write it (and by the Security reviewer for `area:security`, process spawning, file access or approvals); will be merged by squash
- [ ] For spikes: a written result is committed under `docs/spikes/` with what was tried, what was observed, and the recommendation
