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

## Continuous integration

The [CI workflow](.github/workflows/ci.yml) runs on every pull request and every push to `main`, on `macos-latest`, `windows-latest` and `ubuntu-latest` (specification section 2.16, NFR-03). Each job restores in locked mode, checks formatting with `dotnet format --verify-no-changes`, builds in Release with warnings as errors, runs the tests and uploads the results. Run the same checks locally before you push:

```sh
dotnet restore Workbench.sln -p:ContinuousIntegrationBuild=true
dotnet format Workbench.sln --verify-no-changes --no-restore
dotnet build Workbench.sln --configuration Release --no-restore -p:ContinuousIntegrationBuild=true
dotnet test --solution Workbench.sln --configuration Release --no-build --filter-not-trait "Category=Live"
```

### Live tests

Section 2.15 says a test that needs Copilot or the Squad CLI is tagged and excluded from CI. Team convention, not specification text: tag such a test with the xUnit trait `Category=Live`, using the constants in `tests/Workbench.Tests/Conventions/TestCategories.cs`:

```csharp
[Fact]
[Trait(TestCategories.Category, TestCategories.Live)]
public async Task AllowCreatesTheMarkerFile() { ... }
```

CI passes `--filter-not-trait "Category=Live"`, so these tests never run there. Run them locally. A live test points the agent only at a disposable test repository, never at this working tree (working agreement 10). `LiveTestExclusionTests` is a canary: it carries the trait and fails if it ever runs on GitHub Actions.

### Concurrency repeat-run

The [concurrency repeat-run workflow](.github/workflows/concurrency-repeat.yml) runs the Approvals, Sessions and Journal test classes and the Copilot adapter tests up to 20 times in Debug on all three systems (#207). It runs on every push to `main`, by hand from the Actions tab, and on pull requests that are labelled `area:runtime`, `area:core` or `area:security` or that change the code those tests cover. To stay inside CI's time, it starts no new run after 15 minutes and leaves out `RealProcessStopTests`, which runs once in the Test step. When a run fails, its log, with the failing assertion text, is printed in the job and uploaded as an artifact. Loop the same classes locally before you ask for review:

```sh
dotnet build Workbench.sln --configuration Debug
bash scripts/repeat-concurrency-tests.sh
```

## Test discipline

Two rules, from the 2026-12-19 retrospective (#207). Six racy tests reached review or `main` in one week (#128, #139, #152, #184, the shared start lock in #199, and #204), and each one broke one of these rules. Reviewers check both.

1. **Wait on the state you assert, not on a proxy.** If a test asserts a component's state, it waits until that component reports the expected value, then asserts on that same snapshot. Waiting on another signal that usually comes first and then reading the state is a race. Example (#204): the runtime registers a request with the `ApprovalBroker` before the session counts it, so `broker.Pending.Count` runs ahead of `SessionInfo.PendingApprovals`. A test that asserts the session's `Status`, `PendingApprovals` or Needs-you state polls `SessionManager.Find` until the session's own `PendingApprovals` is the expected value. A broker-side wait is still right for getting the request ids to decide.
2. **No static mutable state shared across test classes, unless those classes are in one non-parallel collection.** xUnit runs test classes in parallel. A static field, a process-wide setting (the current directory, an environment variable, `TaskScheduler.UnobservedTaskException`) or a shared lock that two classes touch must be owned by one `[CollectionDefinition(DisableParallelization = true)]` collection, and every class that touches it carries `[Collection(...)]`. `tests/Workbench.Tests/Settings/SettingsCurrentDirectoryTests.cs` shows the pattern. State inside one test instance is fine; static state is not.

## Specification drift check

Team convention, not specification text (retrospective action #209): every `spec-change` pull request runs `scripts/spec-check.sh` on its head and pastes the output into the pull request body. Run it again after any rebase. The script only reads. It never edits an issue or a file, and it needs bash, awk, diff and the GitHub CLI signed in with read access to the repository.

```sh
bash scripts/spec-check.sh             # all checks; exit 0 no drift, 1 drift, 2 could not run
bash scripts/spec-check.sh --offline   # links and section 3.3 counts only, no GitHub
bash scripts/spec-check.sh --no-diff   # list drifting issues without their diffs
```

It checks three things:

- **Links.** Every relative link in the specification and in `docs/adr/`, and every link into this repository's `blob/main` tree, points at a file that exists, and every `#anchor` in it matches a heading in that file (GitHub's slug rules) or an `<a id>` there.
- **Counts.** The [section 3.3](docs/spec/squad-workbench-spec.md#33-issue-counts) table matches the Part 4 blocks per milestone, and the issues in each GitHub milestone are exactly the Part 4 blocks of that milestone, compared by issue number with no exclusions, as section 1.9 requires.
- **Issues.** Each Part 4 block is rebuilt as an issue under [section 1.7](docs/spec/squad-workbench-spec.md#17-step-5-create-issues) and [section 1.8](docs/spec/squad-workbench-spec.md#18-step-6-link-dependencies-and-write-the-map) and compared with the live issue: title, milestone, labels, and the body from "Context" plus the footer. Body drift is printed as a unified diff with the spec side first. A ticked checkbox counts as unticked.

A finding means the specification, an ADR or an issue needs fixing. The `spec-change` pull request either fixes it or names it as known drift with a reason. The regression tests are in `scripts/tests/spec-check.test.sh`. They use a fake `gh` that applies the script's own `--jq` filter with `jq`, so they need `jq` but never call GitHub. Issue text is untrusted (anyone can open an issue on this repository): the script frames the `gh` output so an issue body cannot forge a record, stops with exit 2 on any output it does not expect, and shows control characters in printed text as `?`. Running it on a pull request head runs that pull request's copy of the script, the same trust you give `dotnet test` on it.

## Definition of done

An issue is done when every item in [specification section 2.19](docs/spec/squad-workbench-spec.md#219-definition-of-done) holds. The [pull request template](.github/pull_request_template.md) repeats that list as a checklist.

### Security-path self-check

Team convention, not specification text. A security path is any change labelled `area:security`, and any change, whatever its labels, that touches tool-call approvals, process spawning, file access, credentials, environment variables or CI secrets. A pull request that touches a security path fills in the security-path self-check in the pull request template. It has two items:

1. Every new `catch`, timeout, cancellation, `else`/`default` or early-return branch on a security path has a named test that drives it and asserts the fail-closed outcome.
2. Every new guard is shown to fail first: with the guard removed locally, its test fails with an assertion instead of hanging, and the pull request records what was removed and what failed.

Reviewers check every new branch against the table and repeat the fail-first step for at least one guard. A missing row, a test that does not reach its branch, or a test that hangs with the guard removed is a REJECT. The details and an example row are in [docs/security/fail-closed-self-check.md](docs/security/fail-closed-self-check.md).

## Getting set up

Follow the [developer setup guide](docs/dev/setup.md). It covers what to install (from [specification section 0.1](docs/spec/squad-workbench-spec.md#01-what-you-need-installed)), the prerequisite check script in `scripts/`, and how to build, run and test.

## Security problems

Do not open a public issue for a vulnerability. See [SECURITY.md](SECURITY.md).

## License

By contributing, you agree that your contribution is licensed under the [MIT License](LICENSE). Code ported from squad-hub must keep its original copyright notice in [NOTICE](NOTICE) (decision D12).
