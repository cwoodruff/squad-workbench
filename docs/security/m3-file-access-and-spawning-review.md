# M3 security review: file access and process spawning (WB-061)

- Issue: WB-061 ([#61](https://github.com/cwoodruff/squad-workbench/issues/61)). Reviewer: Bishop. Date: 2026-12-20.
- Base: `main` at `97732f2` (after #244, #245, #246 and #247).
- Scope: every M3 code path that opens a repository-controlled file or starts a process. That covers the Squad CLI locator and launch (#49), health (#50), configuration (#51), roster (#52), documents (#53), the state backend (#54), linked teams (#55), `ConfinedFile`, `RegularFile`, `ProcessTree`, the git context reader (#59) and the Squad tab (#56).
- Out of scope: #57 and #58 (not merged at this base), and #260 (the fixture suite, reviewed separately).
- Inputs: spec 2.7 (SEC-04 to SEC-08, SEC-12), the threat model (T-R1 to T-R9, T-P1 to T-P7), and the M3 design review in the decision log. That means risks 1 to 14, decisions 1a (amended: macOS tree kill through `ProcessTree.Kill`), 1b and 1g (amended: `SquadRoot.ForLocalProject` is public until #250), 1d (amended), 1f (amended: health wins over config, no `HealthResult` parameter) and 1h (amended for #60), plus the Product Owner's "narrow the claim" rulings on #244 and #245.

## Verdict

**PASS for M3 with one tracked blocker.**

- Nothing let a repository read a file outside the accepted root, choose a document path, turn on external state, or run a planted executable through a relative, empty or working-directory `PATH` entry.
- SEC-04 to SEC-08 and SEC-12 each have passing named tests. The rows are updated in [checklist.md](checklist.md).
- The one M3 blocker is already filed: [#250](https://github.com/cwoodruff/squad-workbench/issues/250), and decision 1g (amended) already requires it to close before M3 closes.
- Four new findings are filed in M4, #261 to #264. The PO must accept deferring them. That acceptance and #250 are the two open items for #61's second acceptance criterion.

## How the review was done

- Read every file under `src/Workbench.Core/Processes`, `Health`, `IO` and `SquadContext`, plus `src/Workbench.App/ViewModels/Squad`. Grepped `src/` for every `Process.Start`, `ProcessStartInfo`, `File.*`, `Directory.*` and `FileStream` call site.
- Full local run at `97732f2` (macOS arm64, `dotnet test --filter-not-trait Category=Live`): 2765 passed, 0 failed, 30 skipped. The skipped tests are Windows-only or Linux-only cases. They run on `windows-latest` and `ubuntu-latest` in CI.
- Traced what Squad 2.0.0 itself does during `squad health`, from the installed `@bradygaster/squad-cli` 2.0.0 and `squad-sdk` sources: `health.js`, `effective-squad-dir.js`, `resolution.js` and `state-backend.js`.
- Probed git 2.56.1 with a hostile `.git/config` against the exact git commands that `squad health` runs (finding F4).

## Attempts from #61's task list

### 1. Make the document provider read a file outside the project

| Attempt | Result | Evidence |
|---|---|---|
| Traversal member id on a hostile roster (`../../.ssh`, `..`, `a/b`, `a\b`, `C:x`, NUL, 65 characters) | Refused. The roster drops names that fail SEC-11. A roster built directly with `../../.ssh` is still refused as a request (non-plain segment), and again by confinement | `ARosterMemberNamedDotDotSshIsRefusedForConfinementAndTheSentinelNeverAppears`, `ARosterIdThatIsNotAPlainNameIsRefusedForConfinement`, `ASegmentThatIsNotAPlainNameThrows` |
| A caller-chosen path | Not possible. `SquadDocumentRequest` is a closed `Kind` plus a member id, the path comes only from a `switch` on `Kind`, and the provider reads the roster itself (1d amended) | `AKindOutsideTheListIsAnInvalidRequest`, `AMemberNotOnTheRosterIsRefused` |
| Symlink or junction on `.squad`, `.github`, `.github/agents`, `agents/<id>`, or the file itself | Refused (realpath of every segment, then the opened handle's path is checked again) | SEC-07 rows in the checklist (38 tests, junction cases on Windows) |
| Link swapped in between the check and the open | Refused (`ChangedDuringOpen`) | `AFolderSwappedForALinkBetweenTheCheckAndTheOpenIsRefused`, `AFileSwappedForALinkBetweenTheCheckAndTheOpenIsRefused` |
| FIFO, socket or device named `team.md` | Refused without blocking (`O_NONBLOCK`, `fstat` must be `S_IFREG`) | `ASpecialFileIsRefusedWithoutHanging` and the per-reader cases |
| Crafted `config.json` `teamRoot` or `stateLocation`, setting off | No file outside the project is opened. Documents return `LinkedTeam` | `WithTheSettingOffNoFileOutsideTheProjectIsOpened` |
| Crafted config, setting on, aimed at the disk root, home, a folder above home, or a macOS firmlink or Windows spelling of one | Refused by identity, not by spelling (#245 R1) | `TheHomeFolderOrAnAncestorIsNeverFollowed`, `AMacFirmlinkSpellingOfHomeOrAnAncestorIsNeverFollowed`, `ATeamFolderWithTheIdentityOfHomeAnAncestorOrAVolumeRootIsRefused` |
| Crafted config, setting on, aimed at any other folder: one below home such as `~/.squad/projects/<key>`, or one outside home such as `/opt/x`, `/tmp/...` or a folder on another volume | **Followed.** `SquadRootResolver.FollowableIdentity` refuses only a disk root, a volume root, home itself and a folder above home. This is by design (SEC-08 lets the user's setting allow it), but the setting is global. Only the fixed document list (`team.md`, `decisions.md`, `routing.md`, `config.json`, and the member charter and history files) can be shown from the followed Squad folder; the roster can also be read from `.github/agents/squad.agent.md` in the followed team folder, which is the parent of the Squad folder when that folder is nested. Every read is under SEC-07 confinement and the SEC-09 caps. See **F3** | `AnOrdinaryTeamFolderIsStillFollowedWithTheIdentityCheck` (the team folder is outside the fake home), `WithTheSettingOnTheLinkedRosterAndDocumentsAppear`; traced through Squad 2.0.0's resolver |
| Followed folder swapped for a link to home after resolution | Refused at the next read (identity pin) | `AFollowedFolderSwappedForALinkToHomeAfterResolutionIsNotRead` |
| Orphan or two-layer backend making the app read stale working-tree decisions or run git | `StoredOnBackend`, and the app runs no git (risk 10) | `AnOrphanFixtureProjectNeverShowsTheStaleWorkingTreeDecisionsAsCurrent`, `NoReachedCoreTypeReferencesAProcessApiExceptThePinnedHealthEdge` |

### 2. Make the locator run something from the working directory or a hostile `PATH` entry

| Attempt | Result | Evidence |
|---|---|---|
| `squad` planted in the working directory, with `.`, an empty or a relative `PATH` entry | Not chosen. Only fully qualified entries are searched, and `RealPath` also refuses a relative candidate | `Sec04LocatorResolvesAbsolutePathIgnoresWorkingDirectory` |
| `#!/usr/bin/env node` with `node` planted in the project | Not run. The child `PATH` keeps absolute entries only, with `/usr/bin:/bin` as the fallback | `APlantedNodeInTheWorkingDirectoryIsNotRunByEnvNode` |
| Shebang with a relative interpreter | `Unavailable`, and the search goes on | `OnMacOSAndLinuxARelativeShebangInterpreterIsUnavailableAndTheSearchGoesOn` |
| `NODE_OPTIONS=--require ./x.js` (and `NODE_PATH`, `DYLD_*`, `LD_PRELOAD`) in the user's environment | Dropped. The planted file never runs | `Sec04NodeOptionsRequirePlantedInProjectNeverRuns`, `LoaderVariablesAreDropped` |
| Shell metacharacters in an argument | Arrive as one literal argument, with no side effect | `Sec04ArgumentWithShellMetacharactersArrivesLiterallyNoSideEffect` |
| Windows `.cmd`, `.bat`, `.ps1`, extensionless or `PATHEXT` shim | `Unavailable`. The runner refuses anything but `.exe` even if a caller skips the locator | `Sec05OnlyShimPresentReportsUnavailable`, `Sec05RunnerOnWindowsRefusesAnythingButExe` |
| **Absolute** `PATH` entry that points inside the project (direnv, virtualenv, `$PWD/node_modules/.bin`) | **Chosen.** `Locate()` takes no project, and `ChildEnvironment.Reduce` takes no working directory. See **F1** | By inspection of both signatures |

### 3. Confirm a repository cannot influence the external-state setting

Confirmed.

- The host is built with `Host.CreateEmptyApplicationBuilder`, with no configuration sources at all.
- `IOptions<WorkbenchSettings>` comes only from `SettingsStore`, under the user profile (`~/Library/Application Support/dev.squadworkbench.app` on macOS).
- `.squad-workbench.json` reads only `agent` and `model`.
- A settings file that cannot be read counts as off.

Tests: `NoFileInTheRepositoryCanTurnTheSettingOn`, `ASettingThatCannotBeReadCountsAsOff`, `SettingsAreNeverReadFromTheProjectDirectory`, `OtherOptionsConfigurationCannotChangeTheSettings`, `HostStartsEmptyWithNoConfigurationSourcesOrLoggingProviders`, `ProjectFileWithExtraKeysHasTheExtraKeysRejected`.

## Per-area notes

- **Processes (#49).**
  - `UseShellExecute = false`, `ArgumentList` only, and an absolute executable and working directory (anything else throws). Standard input is closed, and one byte cap covers both streams, read concurrently.
  - On timeout, cap or cancellation, `ProcessTree.Kill` runs, followed by a bounded wait and a bounded reader grace.
  - On macOS, `ProcessTree` sends no SIGSTOP, kills deepest first, signals by pid only, and refuses pid 0 or below, its own pid and its ancestors (1a amended).
  - The only other process start in `src/` is the M2 `/bin/ps` lookup in `RuntimeProcessDiscovery`, which also meets SEC-04 (absolute path, list, no shell).
- **Environment (SEC-12).**
  - `ChildEnvironment.Reduce` drops every `SecretNames` match. That covers, for example, `SSH_AUTH_SOCK` (the `auth` segment) and `AWS_ACCESS_KEY_ID` (`key`). It also drops `GH_*`, `GITHUB_*`, `COPILOT_*` and the loader variables.
  - `OPENSSL_CONF` and empty `LD_LIBRARY_PATH` entries are already tracked in [#228](https://github.com/cwoodruff/squad-workbench/issues/228) (M4).
  - SEC-12 is about the environment only. The child still runs as the user, with `HOME`, so it can read the user's files. That is the same as running `squad` by hand, and it is outside SEC-12 and T-P4.
- **Health (#50).**
  - Health is started only from the Squad tab after it opens (risk 13). Squad tab tests and the read-isolation scan pin this.
  - Runs are shared and cached for 30 s per project. A caller's cancellation ends only its own wait, and the run stays bounded by the runner.
  - Messages and paths go only to the tab and the local log (SEC-13).
  - The resolved paths leave the health namespace only as two untrusted strings (1f amended).
- **Configuration, roster and documents (#51 to #53).** Every read goes through `ConfinedFile` against `AcceptedRoot`, with a fixed cap: 64 KiB for config, 256 KiB for documents and the roster's `team.md`, and 512 KiB for the roster's `.github/agents/squad.agent.md` (SEC-09). The segments are fixed literals or SEC-11 ids.
- **Linked teams (#55).** The setting comes from the user store only. Every followed root is checked again by identity at each document read. The accepted residual gaps are not reopened here:
  - the window inside a single read ([#258](https://github.com/cwoodruff/squad-workbench/issues/258), M4);
  - roster and config readers pinning only the real path (#245 ruling a);
  - the static scans' N1, N2, N3, N5, P1 and reflection (PO rulings on #244 and #245).
- **Squad tab (#56).** Text is shown escaped (SEC-10). Nothing is read before the tab opens. Until #250 lands, the tab builds its root with `SquadRoot.ForLocalProject`. For a linked team it therefore shows the project's own roster and config, while every document correctly returns `LinkedTeam`. This is the M3 blocker, tracked in #250.
- **Git context (#59).**
  - The reader runs no process.
  - It reads exactly four files through `RegularFile`, capped at 64 KiB, with no include files followed.
  - The `gitdir:` and `commondir` pointers are repository-controlled and can name any folder. Only a strictly parsed branch name and a remote URL stripped of its credentials leave the reader. No finding.

## Findings

| ID | Finding | Severity | Class | Issue |
|---|---|---|---|---|
| B1 | The Squad tab builds its root with `SquadRoot.ForLocalProject`, not `ISquadRootResolver`. For a linked team it shows the project's own roster and config, and the public interim factory must not ship in v0.1.0 (decision 1g amended) | Medium | **Blocks M3** (already filed) | [#250](https://github.com/cwoodruff/squad-workbench/issues/250) (M3) |
| F1 | Absolute `PATH` entries that point inside the opened project are searched by the locator and kept in the child's `PATH`. A `squad` or `node` planted in the repository runs when the user's `PATH` names such a folder | Low | Deferred | [#261](https://github.com/cwoodruff/squad-workbench/issues/261) (M4) |
| F2 | Descendants of the `squad` child that outlive it (backgrounded, then exited normally) or escape it (reparented before the kill) are never ended. The grace-period test proves only that `RunAsync` returns | Low | Deferred | [#262](https://github.com/cwoodruff/squad-workbench/issues/262) (M4) |
| F3 | "Follow external Squad state" is one global switch. Once it is on, any repository chooses the followed folder. `SquadRootResolver.FollowableIdentity` refuses only four things: a disk root, a volume root, home itself, and a folder above home. Every other folder is followed, inside home or outside it: for example another project's external state at `~/.squad/projects/<key>`, `/opt/x`, `/tmp/...`, a folder on another volume, or another user's readable folder. What can be shown from it is a fixed list, read straight from the resolved Squad folder: `team.md`, `decisions.md`, `routing.md`, `config.json`, and `agents/<id>/charter.md` and `history.md` for members on that folder's roster. The roster can also come from `.github/agents/squad.agent.md` in the followed folder, and a folder that holds a `team.md` can itself be the Squad folder. The folder is not shown to the user | Low to medium | Deferred | [#263](https://github.com/cwoodruff/squad-workbench/issues/263) (M4) |
| F4 | `squad health` runs git in the repository (orphan or two-layer backends). Today's commands run no program from a hostile `.git/config` (probed with git 2.56.1), but nothing pins that. Proposed defence in depth: `GIT_CONFIG_COUNT` overrides in the child environment | Low | Deferred | [#264](https://github.com/cwoodruff/squad-workbench/issues/264) (M4) |

Already tracked, not new: [#228](https://github.com/cwoodruff/squad-workbench/issues/228) (`OPENSSL_CONF`, empty `LD_LIBRARY_PATH` entries), [#258](https://github.com/cwoodruff/squad-workbench/issues/258) (the swap window inside a single read), [#249](https://github.com/cwoodruff/squad-workbench/issues/249) and [#256](https://github.com/cwoodruff/squad-workbench/issues/256) (runtime kill ordering, M2 code).

### Checked and not findings

These were looked at and need no issue. They are recorded so a later reviewer does not have to repeat the work.

- **Hard links.** `ConfinedFile` does not refuse a regular file with more than one link. git checkout creates no hard links, and macOS `bsdtar` and GNU tar refuse `..` in link targets by default. A hard link to a user's file needs write access to a folder on the same volume, which is the user's own.
- **Case-insensitive comparison.** `RealPath.Comparison` ignores case on macOS and Windows, even on a case-sensitive APFS volume. A case-variant sibling of the accepted root could compare as inside. That needs a folder next to the root whose name differs only in case and that holds user secrets. No such layout is produced by Squad or git.
- **Pid reuse in `ProcessTree`.** A pid could be reused between the listing and the kill. The window is microseconds, and the risk is the same as .NET's own tree kill. T-P6 (the crash reaper, WB-064) covers the longer-lived form.
- **Log injection.** Health check messages logged at Debug can contain line breaks taken from the repository. The log is local (SEC-13), and nothing parses it.

## Requirement status (checklist rows updated in this PR)

| Requirement | Status | Named tests (all passing at `97732f2`) |
|---|---|---|
| SEC-04 | Passing | `Sec04ArgumentWithShellMetacharactersArrivesLiterallyNoSideEffect`, `Sec04LocatorResolvesAbsolutePathIgnoresWorkingDirectory`, `Sec04HangingChildEndedAtTimeoutNoProcessLeft`, `ARelativeExecutableOrWorkingDirectoryIsRefused`, `APlantedNodeInTheWorkingDirectoryIsNotRunByEnvNode`, `Sec04NodeOptionsRequirePlantedInProjectNeverRuns` |
| SEC-05 | Passing (M3 rule: no shim is ever executed) | `Sec05OnlyShimPresentReportsUnavailable`, `Sec05RunnerOnWindowsRefusesAnythingButExe`, `AShimPathIsUnavailableAndNeverRuns`, `OnWindowsAnExtensionFromPathExtIsTreatedAsAShim` |
| SEC-06 | Passing | `AMemberNotOnTheRosterIsRefused`, `AKindOutsideTheListIsAnInvalidRequest`, `ATeamDocumentWithAMemberIsAnInvalidRequest`, `ASegmentThatIsNotAPlainNameThrows` |
| SEC-07 | Passing | `ASquadFolderLinkedOutsideTheRootIsRefused`, `ADocumentLinkedOutsideTheRootIsRefused`, `ARosterMemberNamedDotDotSshIsRefusedForConfinementAndTheSentinelNeverAppears`, `AFolderSwappedForALinkBetweenTheCheckAndTheOpenIsRefused`, plus the reader and junction rows |
| SEC-08 | Passing | `WithTheSettingOffNoFileOutsideTheProjectIsOpened`, `NoFileInTheRepositoryCanTurnTheSettingOn`, `TheHomeFolderOrAnAncestorIsNeverFollowed`, `AFollowedFolderSwappedForALinkToHomeAfterResolutionIsNotRead`, `SettingsAreNeverReadFromTheProjectDirectory` |
| SEC-12 | Passing | `Sec12TokenLikeVariablesAbsentFromChildEnvironment`, `TokenLikeAndGitHubVariablesAreDropped`, `TheDefaultRunnerReducesThisProcesssEnvironment`, `NoReachedCoreTypeReferencesAProcessApiExceptThePinnedHealthEdge` (health has no second spawn route) |

Test names drop the checklist's underscores because CA1707 bars them. Every test listed carries `[Trait("Security", "SEC-nn")]`, or sits in a class that carries it. The one exception is `NoReachedCoreTypeReferencesAProcessApiExceptThePinnedHealthEdge`. It is the risk 10 process-reach scan from #244, carries no SEC trait, and is cited only as evidence that health has no second way to start a process.
