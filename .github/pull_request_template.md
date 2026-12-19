<!-- One issue per pull request. Branch name: squad/{issue-number}-{slug}. Title: Conventional Commits. -->

Closes #

## Summary

<!-- What this pull request changes and why. -->

## Acceptance criteria

<!-- Copy every acceptance criterion from the linked issue. Check each one off and say how it is met. -->

- [ ] Criterion: how it is met

## Definition of done

From [specification section 2.19](https://github.com/cwoodruff/squad-workbench/blob/main/docs/spec/squad-workbench-spec.md#219-definition-of-done). Mark an item N/A with a reason when it does not apply.

- [ ] Every acceptance criterion is met and checked off in this pull request
- [ ] New behavior has tests at the right layer from section 2.15, and CI is green on all three systems. The tests follow the two [test discipline rules](https://github.com/cwoodruff/squad-workbench/blob/main/CONTRIBUTING.md#test-discipline): wait on the state you assert, not on a proxy; no static mutable state shared across parallel test classes
- [ ] Security requirements touched by the change have a named test
- [ ] No new warnings, no skipped tests without a linked issue
- [ ] User-visible behavior is reflected in the user guide once it exists
- [ ] Reviewed under working agreement 5 by a team member who did not write it (and by the Security reviewer for `area:security`, process spawning, file access or approvals); will be merged by squash
- [ ] For spikes: a written result is committed under `docs/spikes/` with what was tried, what was observed, and the recommendation
