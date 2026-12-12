# Contributing to Squad Workbench

Squad Workbench is built by a Squad team of AI agents working under a human Product Owner. These rules apply to every contributor, human or agent. They restate sections 2.17, 2.18 and 2.19 of the [specification](docs/spec/squad-workbench-spec.md). If this file and the specification disagree, the specification wins.

## Working agreements

From [specification section 2.18](docs/spec/squad-workbench-spec.md#218-working-agreements):

1. `docs/spec/squad-workbench-spec.md` is the source of truth. Work that contradicts it is wrong until the specification is changed.
2. The specification changes only through a pull request labeled `spec-change` that the Product Owner approves.
3. No issue is started unless it carries `go:yes` and every issue it depends on is closed.
4. One issue, one branch, one pull request. The pull request links the issue and lists which acceptance criteria it meets.
5. Every code change is reviewed by a team member who did not write it. Changes under `area:security` or that touch process spawning, file access or approvals also need the Security reviewer.
6. Milestone exit reviews, tags, releases, publishing, signing and anything that spends money or uses credentials wait for the Product Owner's explicit sign-off. A request to do the work is not the sign-off.
7. Facts tagged [Likely] or [Guessing] in the specification are hypotheses. The issue that depends on one verifies it first and records what it found.
8. When an issue turns out to be wrong or too large, the team stops, comments on the issue with what was learned, and asks the Product Owner. It does not silently change scope.
9. Nobody adds a dependency that is not named in section 2.17 without a `spec-change` pull request.
10. Live agent runs during development happen only in disposable test repositories, never in this repository's working tree.

## Conventions

From [specification section 2.17](docs/spec/squad-workbench-spec.md#217-technology-and-conventions):

- **Branches** are named `squad/{issue-number}-{slug}`, for example `squad/16-repo-files`.
- **One issue per pull request.** Working agreement 4 (section 2.18) adds that the pull request links the issue and lists which acceptance criteria it meets, and the definition of done (section 2.19) requires each criterion to be checked off in the pull request. Team convention, not specification text: link the issue with `Closes #N`.
- **Commit messages** follow [Conventional Commits](https://www.conventionalcommits.org/), for example `docs: add contribution guide`.
- **Pull requests are merged by squash** (section 2.19).
- **Code**, once it exists: C# on .NET 10, file-scoped namespaces, nullable enabled, warnings as errors, `internal` by default, async all the way with cancellation tokens, no static mutable state, no service locator. Central package management with exact versions and committed lock files.

## Definition of done

An issue is done when every item in [specification section 2.19](docs/spec/squad-workbench-spec.md#219-definition-of-done) holds. The [pull request template](.github/pull_request_template.md) repeats that list as a checklist.

## Getting set up

Follow the [developer setup guide](docs/dev/setup.md). It covers what to install (from [specification section 0.1](docs/spec/squad-workbench-spec.md#01-what-you-need-installed)), the prerequisite check script in `scripts/`, and how to build, run and test.

## Security problems

Do not open a public issue for a vulnerability. See [SECURITY.md](SECURITY.md).

## License

By contributing, you agree that your contribution is licensed under the [MIT License](LICENSE). Code ported from squad-hub must keep its original copyright notice in [NOTICE](NOTICE) (decision D12).
