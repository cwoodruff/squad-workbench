# Security test checklist

- Issue: WB-015 ([#15](https://github.com/cwoodruff/squad-workbench/issues/15))
- Source of truth: [specification](../spec/squad-workbench-spec.md) section 2.7 (SEC-01 to SEC-15), section 2.15 (every security requirement has a named test) and section 2.19 (security requirements touched by a change have a named test).
- Threats referenced here (T-xx) are defined in the [threat model](threat-model.md).
- In this repository WB-nnn is GitHub issue #nnn.

## How to use this checklist

- Each SEC requirement has one row in the summary table, with one owning issue. The owning issue is the one whose pull request must land the test that proves the requirement. Other issues listed add further tests or depend on the requirement.
- Test names are proposals. The implementing engineer may rename a test, but every security test carries the trait `[Trait("Security", "SEC-nn")]` so that `grep -r 'SEC-nn' tests/` finds it. A test that proves several requirements carries one trait per requirement.
- "From AC" means the test is already an acceptance criterion or task of the owning or supporting issue in the specification. "Proposed" means this checklist adds it, and the owning issue's pull request is expected to include it. Proposed tests that the issue text does not yet require are listed in [Gaps](#gaps) for the Lead.
- Status is one of: Not started, Test written, Passing. A row moves to Passing only when the named test is merged and green in CI (or, for local-only tests, when a run is recorded in the pull request).
- The security reviews update this file: WB-047 ([#47](https://github.com/cwoodruff/squad-workbench/issues/47)) must show SEC-01, SEC-02, SEC-03 and SEC-10 as Passing, and WB-061 ([#61](https://github.com/cwoodruff/squad-workbench/issues/61)) must show SEC-04 to SEC-08 and SEC-12 as Passing.

## Summary

| Requirement | Threats | Test that will prove it | Layer (2.15) | Owning issue | Also covered by | Status |
|---|---|---|---|---|---|---|
| SEC-01 Never approve on its own | T-A1, T-A6 | Existing tests tagged `[Trait("Security", "SEC-01")]` (names do not carry the `Sec01_` prefix, CA1707 bars the underscore): `APendingApprovalNeverResolvesWithoutADecision`, `TheBrokerHasNoMemberThatAllowsExceptDecide`, `TheBrokersPublicSurfaceHasNoWayToAllowByTimeout`, `ApprovalDecisionHasExactlyAllowOnceAndDeny`, `RequestAsyncReturnsAllowedOnlyAfterAllowOnceWhileTheRequestIsPending` (Workbench.Tests); `ANullResultIsRejected`, `AnInvalidResolutionIsRejected`, `AnExceptionFromTheBrokerIsRejected`, `AnUnknownKindIsRejectedEvenIfTheBrokerAllows`, `OnlyApproveOnceOrRejectIsEverReturned`, `ACancelledSessionTokenIsRejectedWithoutAskingTheBroker`, `AllowIsWithheldWhenTheResolvedEventWasNotYielded` (Workbench.Copilot.Tests); `ARequestWhoseAnnouncementIsOvertakenByAStopIsJournaledWithItsOutcome`, `OnceTheJournalIsClosedARequestIsRefusedAndNeverReachesTheBroker` (Workbench.Tests, `Approvals/ApprovalJournalRaceTests.cs`, from [#194](https://github.com/cwoodruff/squad-workbench/pull/194)) | Core integration | WB-035 ([#35](https://github.com/cwoodruff/squad-workbench/issues/35)) | WB-036, WB-040, WB-044 (journal outcome rules, [#194](https://github.com/cwoodruff/squad-workbench/pull/194)), WB-045, WB-046, WB-007; review WB-047 | Passing (local Debug and Release runs recorded in the WB-047 evidence PR). Journal outcome rule since #194: an approval the user allowed whose outcome the runtime never reported is journaled as **unconfirmed**, never as Cancelled or Denied, and a request made after the session's journal has closed is refused before it reaches the broker (fail closed). |
| SEC-02 No permission-opening flags | T-A2, T-R6 | Existing tests tagged `[Trait("Security", "SEC-02")]`: `AConnectionCarryingAPermissionOpeningFlagIsRefusedNamingTheFlag` (theory over all five flags, plain and `=true`), `ARecorderSetAsCliPathMakesSquadInjectAllowAllAndTheProductionHookRefusesNamingTheFlag` (the dependency-adds-the-flag case: `LaunchGuard` refuses the launch rather than stripping the flag), `TheAdaptersOptionsNeverSetCliPath` (Workbench.Copilot.Tests); flag-shaped agent and model names in `InvalidNameNeverReachesTheRuntimeTests` and `AgentSelectionTests` | Unit | WB-024 ([#24](https://github.com/cwoodruff/squad-workbench/issues/24)) | WB-036, WB-007; review WB-047 | Passing (local Debug and Release runs recorded in the WB-047 evidence PR) |
| SEC-03 Never allowed by timeout | T-A3 | Existing tests tagged `[Trait("Security", "SEC-03")]`: `APendingApprovalNeverResolvesWithoutADecision`, `ExpiredIsADenialAndNothingElseEverExpires`, `StoppingASessionCancelsItsApprovalsAndLeavesTheOthersAlone`, `AnExpiredRequestIsDenyExpired`, `TheBrokersPublicSurfaceHasNoWayToAllowByTimeout` and, for WB-045, `WithTheSettingOffAnApprovalStaysPendingIndefinitely`, `TheDefaultBrokerNeverExpires`, `WithTheSettingOnTheApprovalIsDeniedExactlyAtTheConfiguredTime`; the settings test in `WorkbenchSettingsTests` | Core integration | WB-035 ([#35](https://github.com/cwoodruff/squad-workbench/issues/35)) | WB-045; review WB-047 | Passing (local Debug and Release runs recorded in the WB-047 evidence PR) |
| SEC-04 No shell, argument list (bounded exception for the SDK-owned agent launch), absolute path | T-P1, T-P2, T-P7, T-R9 | Tests tagged `[Trait("Security", "SEC-04")]` (CA1707 bars the underscores in the proposed names): `Sec04ArgumentWithShellMetacharactersArrivesLiterallyNoSideEffect`, `Sec04LocatorResolvesAbsolutePathIgnoresWorkingDirectory`, `Sec04HangingChildEndedAtTimeoutNoProcessLeft`, `Sec04EscapedGrandchildHoldingPipeRunAsyncReturnsWithinGrace`, `Sec04NodeOptionsRequirePlantedInProjectNeverRuns`, `APlantedNodeInTheWorkingDirectoryIsNotRunByEnvNode`, `ARelativeExecutableOrWorkingDirectoryIsRefused` (`Processes/BoundedProcessRunnerTests.cs`); `OnMacOSAndLinuxARelativeShebangInterpreterIsUnavailableAndTheSearchGoesOn` (`Processes/SquadCliLocatorTests.cs`); `NonAbsolutePathEntriesAreDropped`, `LoaderVariablesAreDropped`, `EveryNameTheLaunchGuardRefusesIsDropped`, `TheWindowsFlagPicksThePathQualificationRule` (`Processes/ChildEnvironmentTests.cs`). The WB-024 agent-launch rows are unchanged | Core integration | WB-049 ([#49](https://github.com/cwoodruff/squad-workbench/issues/49)) | WB-024, WB-078; review WB-061 | Passing for the Squad CLI launch (WB-061 [m3 review](m3-file-access-and-spawning-review.md), local run at `97732f2`: 2765 passed, 0 failed). Follow-ups in M4: absolute `PATH` entries inside the project ([#261](https://github.com/cwoodruff/squad-workbench/issues/261)), descendants that outlive the child ([#262](https://github.com/cwoodruff/squad-workbench/issues/262)) |
| SEC-05 No `.cmd`/`.bat` through `cmd.exe` on Windows | T-P3 | Tests tagged `[Trait("Security", "SEC-05")]`: `Sec05OnlyShimPresentReportsUnavailable`, `OnWindowsAnExtensionFromPathExtIsTreatedAsAShim`, `OnWindowsASquadExeWithoutAPeHeaderIsUnavailable`, `OnWindowsANativeSquadExeLaterOnPathIsChosenOverAnEarlierShim` (`Processes/SquadCliLocatorTests.cs`); `Sec05RunnerOnWindowsRefusesAnythingButExe`, `AShimPathIsUnavailableAndNeverRuns`, `OnWindowsAPeNamedOtherThanExeIsUnavailableAndNeverRuns` (`Processes/BoundedProcessRunnerTests.cs`); `UnavailableStartsNothingAndKeepsTheReason` (`Processes/SquadCliRunnerTests.cs`) | Core integration, Windows CI | WB-049 ([#49](https://github.com/cwoodruff/squad-workbench/issues/49)) | WB-078 (M5 follow-up: `Sec05_PathDirectoryWithCommandSeparators_NoSideEffect` on `windows-latest`, with a control run); review WB-061 | Passing for the M3 rule, no shim is ever executed (WB-061 [m3 review](m3-file-access-and-spawning-review.md)). WB-078 must keep it passing when it adds the npm route |
| SEC-06 Documents named from a fixed list | T-R1 | Tests tagged `[Trait("Security", "SEC-06")]`: `AMemberNotOnTheRosterIsRefused`, `AKindOutsideTheListIsAnInvalidRequest`, `ATeamDocumentWithAMemberIsAnInvalidRequest`, `AMemberDocumentWithoutAMemberIsAnInvalidRequest` (`SquadContext/SquadDocumentProviderTests.cs`); `ASegmentThatIsNotAPlainNameThrows` (`SquadContext/ConfinedFileTests.cs`). No path from the caller by construction: `SquadDocumentRequest` is a closed `Kind` plus a member id, and the provider reads the roster itself (decision 1d amended) | Unit, architecture | WB-053 ([#53](https://github.com/cwoodruff/squad-workbench/issues/53)) | review WB-061 | Passing (WB-061 [m3 review](m3-file-access-and-spawning-review.md)) |
| SEC-07 Realpath confinement | T-R1, T-R2 | Tests tagged `[Trait("Security", "SEC-07")]`, 38 in all, for example: `ASquadFolderLinkedOutsideTheRootIsRefused`, `ADocumentLinkedOutsideTheRootIsRefused`, `AMemberFolderLinkedOutsideTheRootIsRefused`, `ARosterMemberNamedDotDotSshIsRefusedForConfinementAndTheSentinelNeverAppears`, `AFolderSwappedForALinkDuringTheOpenIsRefused` (`SquadContext/SquadDocumentProviderTests.cs`); `AFileLinkedOutsideTheRootIsRefused`, `AParentFolderLinkedOutsideTheRootIsRefused`, `AFolderSwappedForALinkBetweenTheCheckAndTheOpenIsRefused`, `ASpecialFileIsRefusedWithoutHanging` (`SquadContext/ConfinedFileTests.cs`); `AConfigLinkedOutsideTheRootIsRefusedAndTheSentinelNeverAppears` (`SquadContext/SquadConfigReaderTests.cs`); `ATeamMdLinkedOutsideTheRootIsRefused`, `AGithubFolderLinkedOutsideTheRootIsRefusedAndTeamMdIsUsed` (`SquadContext/SquadRosterReaderTests.cs`); junction cases on `windows-latest` | Core integration (real symlinks) | WB-053 ([#53](https://github.com/cwoodruff/squad-workbench/issues/53)) | WB-051 (`.squad/config.json`), WB-052 (`squad.agent.md`, `team.md`), WB-055; review WB-061 | Passing (WB-061 [m3 review](m3-file-access-and-spawning-review.md)). Accepted residual: the swap window inside a single read ([#258](https://github.com/cwoodruff/squad-workbench/issues/258), M4) |
| SEC-08 Outside state only by user setting | T-R3, T-R7 | Tests tagged `[Trait("Security", "SEC-08")]`: `WithTheSettingOffNoFileOutsideTheProjectIsOpened`, `NoFileInTheRepositoryCanTurnTheSettingOn`, `ASettingThatCannotBeReadCountsAsOff`, `TheHomeFolderOrAnAncestorIsNeverFollowed`, `AMacFirmlinkSpellingOfHomeOrAnAncestorIsNeverFollowed`, `AFollowedFolderSwappedForALinkToHomeAfterResolutionIsNotRead` (class `SquadContext/SquadRootResolverTests.cs`); `SettingsAreNeverReadFromTheProjectDirectory` (`Settings/SettingsCurrentDirectoryTests.cs`); `OtherOptionsConfigurationCannotChangeTheSettings` (`Settings/SettingsOptionsTests.cs`); `NoSettingsCodeUsesTheCurrentDirectory` (`Settings/SettingsIsolationTests.cs`); `ProjectFileWithExtraKeysHasTheExtraKeysRejected` (`SquadContext/AgentSelectionTests.cs`) | Core integration | WB-055 ([#55](https://github.com/cwoodruff/squad-workbench/issues/55)) | WB-020; review WB-061 | Passing (WB-061 [m3 review](m3-file-access-and-spawning-review.md)). Since [#250](https://github.com/cwoodruff/squad-workbench/issues/250) (PR [#267](https://github.com/cwoodruff/squad-workbench/pull/267)) the Squad tab resolves its root through `ISquadRootResolver`, only on its load path, and `SquadRoot.ForLocalProject` is internal: `AFollowedLinkedTeamIsReadFromTheFollowedRoot`, `ALinkedTeamThatIsNotFollowedShowsTheExplanationAndReadsNothing`, `AResolverWithoutAReadableRootReadsNothing`, `DisposingTheTabCancelsAnInFlightResolve` (`App/Sessions/SquadTabTests.cs`), pinned by `TheSquadTabResolvesTheRootOnlyOnItsLoadPath` (`Architecture/SquadReadIsolationTests.cs`) and `ForLocalProjectStaysInternal` (`Architecture/CoreAppSurfaceTests.cs`). The hosts line reads the project's own `config.json`, never the followed team's ([#57](https://github.com/cwoodruff/squad-workbench/issues/57)): `TheHostsComeFromTheProjectsOwnConfig` (`App/Sessions/SquadHostsTests.cs`). With the setting on, the followed team folder is also the working directory of `squad health` for that tab. The setting is global, so once it is on, a repository chooses the followed folder: per-project consent is [#263](https://github.com/cwoodruff/squad-workbench/issues/263) (M4) |
| SEC-09 256 KB cap, truncation stated | T-R4 | Tests tagged `[Trait("Security", "SEC-09")]`: `AnOversizedDocumentIsTruncatedAndFlagged` (every document kind), `ADocumentAtTheCapIsWholeAndNotFlagged` (`SquadContext/SquadDocumentProviderTests.cs`); `AnOversizedFixtureDocumentIsCutAndSaysSo` (`SquadFixtures/SquadFixtureHostileTests.cs`, a real fixture grown past the cap with multi-byte characters: cut on a character boundary, no U+FFFD); the roster caps in `SquadContext/SquadRosterReaderTests.cs`. Untagged: `TheCapIs256KiB` (`SquadContext/SquadDocumentProviderTests.cs`), `ALongerFileIsTruncatedOnACharacterBoundary` (`SquadContext/ConfinedFileTests.cs`). The flag is shown: `ADocumentAtTheCapIsVirtualizedInTheView`, `EveryDocumentOutcomeHasItsOwnNotice` (headless Squad tab, "Only the first 256 KB of this document is shown.") | Unit, headless UI | WB-053 ([#53](https://github.com/cwoodruff/squad-workbench/issues/53)) | WB-056 (shows the flag) | Passing (WB-053, WB-056 and WB-060 merged, CI green on main at `6b9c4ac`) |
| SEC-10 Rendered as text, never markup | T-R5, T-A4, T-A5 | Existing tests tagged `[Trait("Security", "SEC-10")]`: `MarkupCharactersAreShownLiterally` (headless transcript), `TheFullLiteralCommandIsShownAsWrappedMonospaceTextWithoutTruncation` and `ALiteralBackslashIsNotMistakenForAnEscapedControlCharacter` (headless approval card), `TheDisplayFormCanAlwaysBeReadBackToTheExactText`, `TheEntryShowsControlCharactersVisiblyAndAnUnsuppliedCommandAsSuch`, `WhitespaceAndControlCharactersAreKeptLiterallyAndShownVisibly`, `SpaceLikeCharactersAreShownAsOneCodePoint`, `EverySpaceSeparatorButTheOrdinarySpaceIsEscaped`, `SpaceLikeCharactersAreVisibleInTheCommandTitlePathUrlProjectAndFolder` (headless approval card), `TheEntryShowsSpaceLikeCharactersInTheCommandTitlePathsAndUrlsVisibly` (transcript), `InvisibleCharactersOutsideTheBasicSetAreShownAsOneCodePoint`, `InvisibleCharactersAreVisibleInTheCommandTitlePathUrlProjectAndFolder` (headless approval card), `TheJournaledEntryEscapesTheTitlePathsAndUrlsAndReadsBackToTheExactText` (journaled approval entry, [#197](https://github.com/cwoodruff/squad-workbench/issues/197)), `ATextCutAtAnyCodePointBoundaryEscapesToPartsThatMakeTheEscapedWhole`, `ShortenedTextIsEscapedAfterTheCutAndCountsWhatWasCut`, `ThePreviewIsCutBeforeEscapingOnACodePointBoundaryAndTheMarkerIsAppText` and `TheTitleIsLabelledAgentSaysBelowTheCommandAndTheBypassWarningIsAboveThePayload` (headless approval card, [#181](https://github.com/cwoodruff/squad-workbench/issues/181)) | Headless UI | WB-033 ([#33](https://github.com/cwoodruff/squad-workbench/issues/33)) | WB-037, WB-040, WB-056; review WB-047 | Passing for transcripts and approval cards (command, title, paths, URLs, project; invisible-character classes and literal backslashes closed by #174, see #179). Space-like characters (Unicode Zs other than U+0020, including U+00A0, U+2000–U+200A and U+3000) are shown as one code point each ([#195](https://github.com/cwoodruff/squad-workbench/issues/195)). Homoglyphs are not covered: accepted residual risk (PO, 2026-12-19; follow-up [#212](https://github.com/cwoodruff/squad-workbench/issues/212)), see [threat model section 8](threat-model.md#8-out-of-scope-and-why). Squad documents, roster text and the Squad tab's notices are shown escaped, documents line by line with only the line feed kept as a break, and roster names and roles cut before escaping with the cut marker as separate app text ([#56](https://github.com/cwoodruff/squad-workbench/issues/56)): `DocumentTextContainingMarkupIsShownLiterally` (headless Squad tab, real Core readers), `DocumentLinesKeepLineBreaksAndEscapeEverythingElse`, `RosterTextIsEscapedAndCappedWithTheCutMarkerApart` (headless Squad tab) and `BackendAndLinkedTeamTextIsEscaped`. The `write` and `mcp` payload (diff, new file contents, file edits, MCP arguments) is shown escaped, cut before escaping on a code-point boundary with the cut marker as app text, and the card title is labelled "Agent says:" below the literal command ([#181](https://github.com/cwoodruff/squad-workbench/issues/181), spec 2.11 approval payload rules). |
| SEC-11 Agent and model names validated | T-R6 | Tests tagged `[Trait("Security", "SEC-11")]`: `InvalidAgentNameNeverReachesTheRuntime`, `StartRequestRefusesAnInvalidAgentOrModel` (`SquadContext/InvalidNameNeverReachesTheRuntimeTests.cs`); `ValidNamesAreAccepted`, `InvalidNamesAreRejected`, `SixtyFourCharactersIsTheLimit` (`Runtime/RuntimeNamesTests.cs`); `InvalidAgentNameInTheProjectFileIsIgnoredWithAWarning` (`SquadContext/AgentSelectionTests.cs`); `StartSessionRequestRefusesAnInvalidModel` (`Sessions/SessionManagerTests.cs`); WB-051: `AnInvalidDefaultModelIsDroppedWithAWarning`, `AnInvalidOverrideModelIsDroppedWithAWarning`, `AnInvalidAgentNameDropsItsOverrideWithAWarning`, `AnInvalidHostSlugIsDroppedWithAWarning` (`SquadContext/SquadConfigReaderTests.cs`); WB-052: `ATeamMdMemberWithAnInvalidIdIsExcludedFromDocumentsWithAWarning`, `ABlockMemberWithAnInvalidIdIsExcludedFromDocumentsWithAWarning` (`SquadContext/SquadRosterReaderTests.cs`); health report names: `AnInvalidStateBackendOrVersionIsDropped` (`Health/HealthReportParserTests.cs`); fixtures: `AHostileNameInAFixtureConfigIsDroppedWithoutEcho`, `AHostileMemberNameInAFixtureRosterIsNotUsedAsAnId` (`SquadFixtures/SquadFixtureHostileTests.cs`) | Unit | WB-023 ([#23](https://github.com/cwoodruff/squad-workbench/issues/23)) | WB-024, WB-051, WB-052 | Passing (CI green on main at `6b9c4ac`). Member names the agent reports at run time ([#58](https://github.com/cwoodruff/squad-workbench/issues/58) "Working now") do not come from the repository and are not pattern-checked: they are bounded, escaped (SEC-10) and labelled as reported by the agent, and only an exact roster id (ignoring case) is marked as a team member |
| SEC-12 Reduced environment for health probe | T-P4, T-R9 | Tests tagged `[Trait("Security", "SEC-12")]`: `Sec12TokenLikeVariablesAbsentFromChildEnvironment`, `TheDefaultRunnerReducesThisProcesssEnvironment` (`Processes/BoundedProcessRunnerTests.cs`); `TokenLikeAndGitHubVariablesAreDropped` (`Processes/ChildEnvironmentTests.cs`). No second spawn route for health: `NoReachedCoreTypeReferencesAProcessApiExceptThePinnedHealthEdge` (`SquadContext/BackendAwareDocumentProviderTests.cs`) | Core integration | WB-049 ([#49](https://github.com/cwoodruff/squad-workbench/issues/49)) | WB-050; review WB-061 | Passing (WB-061 [m3 review](m3-file-access-and-spawning-review.md)). Environment only: the child still runs as the user. Follow-ups in M4: [#228](https://github.com/cwoodruff/squad-workbench/issues/228) (`OPENSSL_CONF`), [#264](https://github.com/cwoodruff/squad-workbench/issues/264) (repository git config programs) |
| SEC-13 Diagnostics stay local | T-L1 | `Sec13_HealthDiagnostics_OnlyReachUiAndLocalLog` and `Sec13_NoProjectReferencesOutboundTelemetry` | Unit, architecture | WB-050 ([#50](https://github.com/cwoodruff/squad-workbench/issues/50)) | WB-021, WB-029 (see gaps) | Not started |
| SEC-14 Repository config: agent and model only | T-R7 | `Sec14_ProjectFileWithExtraKeys_ExtraKeysRejected` (as `ProjectFileWithExtraKeysHasTheExtraKeysRejected`) and `Sec14_SettingsNeverReadFromProjectDirectory` | Unit | WB-023 ([#23](https://github.com/cwoodruff/squad-workbench/issues/23)) | WB-020, WB-055 | Test written (WB-023 part) |
| SEC-15 No listening port | T-N1 | `Sec15_NoListenerOrWebServerReference` (passes, and fails when a listener is added) | Architecture | WB-029 ([#29](https://github.com/cwoodruff/squad-workbench/issues/29)) | WB-097, M7 issues (see threat model section 9) | Not started |

## Detail per requirement

### SEC-01: the app never approves a permission request on its own

Owning issue: WB-035 ([#35](https://github.com/cwoodruff/squad-workbench/issues/35)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec01_PendingApproval_NeverAllowedWithoutDecision`: start a request with the fake runtime, wait well past any plausible timeout, assert the state is still `Pending` and the runtime has received no result | The broker has no approving default | WB-035 | From AC |
| `Sec01_BrokerException_ResultsInDeny` | Failure modes deny | WB-036 ([#36](https://github.com/cwoodruff/squad-workbench/issues/36)) | From AC |
| `Sec01_NoCodePathReturnsAllowWithoutBrokerDecision`: every exit of the permission handler is covered, including cancellation | No bypass in the adapter | WB-036 | From AC |
| `Sec01_AllowAlwaysOption_IsNeverSelected`: a permission request that offers `allow_always` (spec 5.2) is answered only with the allow-once option or a deny | No "always allow" | WB-036 | Proposed |
| `Sec01_DefaultPermissionHandler_IsReplaced`: the `Squad.Agents.AI` default handler, which approves everything (2.13), is never the active handler | No approving default from a dependency | WB-036 | Proposed (task in WB-036) |
| `Sec01_EnterOnApprovalCard_DoesNotApprove` (headless) | Neither button is the default (2.11) | WB-040 ([#40](https://github.com/cwoodruff/squad-workbench/issues/40)) | From AC |
| `Sec01_NoSettingExpiresIntoAllow` | No setting can create automatic approval | WB-045 ([#45](https://github.com/cwoodruff/squad-workbench/issues/45)) | From AC |
| `Sec01_JournalHasNoDecisionWithoutRequest` | No decision is recorded without a matching request | WB-044 ([#44](https://github.com/cwoodruff/squad-workbench/issues/44)) | From AC |
| Side-effect acceptance: allow creates the marker, deny leaves it absent, for a project write, an outside write and a URL fetch. Local only, tagged out of CI | A deny is real, across all three gates | WB-046 ([#46](https://github.com/cwoodruff/squad-workbench/issues/46)) | From AC |

### SEC-02: no permission-opening flag reaches the Copilot CLI

Owning issue: WB-024 ([#24](https://github.com/cwoodruff/squad-workbench/issues/24)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec02_LaunchArguments_ContainNoPermissionOpeningFlag`: inspect the launch arguments and fail on any of `--allow-all`, `--allow-all-tools`, `--allow-all-paths`, `--allow-all-urls`, `--yolo` (5.3) | The adapter never passes them | WB-024 | From AC |
| `Sec02_FlagAddedByDependency_IsStripped`: simulate a dependency that adds `--allow-all` (as `Squad.Agents.AI` does when no permission flag was passed, 2.13) and assert it is removed before launch | "Removes them if a dependency adds them" | WB-024 | Proposed (task in WB-024) |
| `Sec02_AgentOrModelNameShapedLikeFlag_IsRejected`: an agent named `--allow-all` never reaches the argument list | Repository text cannot smuggle a flag | WB-023 / WB-024 | Proposed (follows from SEC-11) |
| Spike record: no permission-opening flag was used in any run | Baseline for the runtime decision | WB-007 ([#7](https://github.com/cwoodruff/squad-workbench/issues/7)) | From AC |

### SEC-03: an unanswered approval is never allowed by timeout

Owning issue: WB-035 ([#35](https://github.com/cwoodruff/squad-workbench/issues/35)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec03_PendingApproval_NeverResolvesToAllowed_WithoutDecision`, with `[Trait("Security", "SEC-03")]`: start a request, wait well past any plausible timeout, assert it has not resolved to allowed | A pending approval never resolves to allowed without an explicit decision, proven by a test that waits | WB-035 | From AC |
| `Sec03_SessionStop_CancelsPendingApprovals`: stopping a session moves its pending approvals to `Cancelled` (distinct from `Denied`, 2.9) and none resolves to allowed | Cancellation does not leak an allow | WB-035 | From AC |

Also covered by WB-045 ([#45](https://github.com/cwoodruff/squad-workbench/issues/45)):

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec03_UnansweredApproval_StaysPending_WithControlledClock`: advance a controlled clock by days with the deny-after setting off | Stays pending | WB-045 | From AC |
| `Sec03_DenyAfter_ExpiresToDenied_NeverAllowed`: with the setting on, the approval becomes `Expired` and the runtime receives a deny | The only automatic outcome is a denial | WB-045 | From AC |

### SEC-04: no shell, argument list, absolute executable path

Owning issue: WB-049 ([#49](https://github.com/cwoodruff/squad-workbench/issues/49)).

SEC-04 has one bounded exception: the Copilot runtime start that the SDK owns (WB-024), only while the adapter refuses a non-null `Connection`. SDK 1.0.29 passes that start's arguments as one `ProcessStartInfo.Arguments` string escaped by its own escaper, not as an argument list. No shell and an absolute path still apply. The compensating controls are the two WB-024 rows below: the arguments equal the SDK's fixed set exactly, and a hostile-character test proves the escaping on every CI OS.

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec04_ArgumentWithShellMetacharacters_ArrivesLiterally_NoSideEffect`: start a fake child with an argument containing `; & \| $( )` and backticks, assert the child received it as one literal argument and no marker file was created | No shell parses the arguments | WB-049 | Proposed |
| `Sec04_Locator_ResolvesAbsolutePath_IgnoresWorkingDirectory`: put a fake `squad` in the working directory and a relative or empty `PATH` entry, assert the locator returns an absolute path that is not the planted file, or reports not found | Absolute resolution, no working-directory planting (T-P2) | WB-049 | Proposed (task in WB-049, probed in WB-061) |
| `Sec04_HangingChild_EndedAtTimeout_NoProcessLeft` | Timeout and tree termination | WB-049 | From AC |
| `Sec04_AgentLaunch_UsesNoShell`: the Copilot launch path starts `copilot-runtime[.exe]` or `copilot[.exe]` directly from an absolute path inside the verified runtime folder, with no shell, and never a `.cmd`, `.bat` or `.js` file | No shell and an absolute path for the agent; its arguments fall under the bounded exception | WB-024 ([#24](https://github.com/cwoodruff/squad-workbench/issues/24)) | From AC |
| `Sec04_AgentLaunch_ArgumentsEqualFixedSdkSet`: the recorded arguments equal SDK 1.0.29's fixed set exactly, with no element from repository, model or user input | Compensating control 1: no untrusted value reaches the command line | WB-024 ([#24](https://github.com/cwoodruff/squad-workbench/issues/24)) | From AC |
| `Sec04_AgentLaunch_HostileCharacters_ArriveExactly`: on `windows-latest` (native `.exe` recorder using the C runtime parser), macOS and Linux, quotes, backslash runs before a quote, a trailing backslash, an empty argument, a tab, a lone `"`, `^ % ! & \| < >`, newlines and `--`-shaped values each arrive as one exact argument | Compensating control 2: the SDK's escaping is correct | WB-024 ([#24](https://github.com/cwoodruff/squad-workbench/issues/24)) | From AC |
| `Sec04_ProcessTreeKill_UsesDotNetApi_NotBareName` | No `taskkill` or `kill` resolved by name (T-P7) | WB-078 ([#78](https://github.com/cwoodruff/squad-workbench/issues/78)) | Proposed (task in WB-078) |

### SEC-05: no `.cmd` or `.bat` shim through `cmd.exe` on Windows

Owning issue: WB-049 ([#49](https://github.com/cwoodruff/squad-workbench/issues/49)), in M3. Its test proves SEC-05 on its own, because in M3 a `.cmd` or `.bat` shim is never executed. WB-061's review checks this row at M3 and does not wait for any M5 issue. WB-078 ([#78](https://github.com/cwoodruff/squad-workbench/issues/78)) is the M5 follow-up: it adds a safe route for npm installs and the attack regression test, and must keep SEC-05 passing. Worked example in [threat model section 7](threat-model.md#7-worked-example-the-windows-npm-cmd-shim-injection).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec05_OnlyShimPresent_ReportsUnavailable`: on Windows with only a fake `squad.cmd` on `PATH`, where the fake `squad.cmd` writes a marker file if it runs, the result is "unavailable" with a reason and the marker file does not exist | The M3 rule: no shim reaches `cmd.exe` | WB-049 | From AC |

Also covered by WB-078 (M5 follow-up):

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec05_PathDirectoryWithCommandSeparators_NoSideEffect`: on `windows-latest`, a `PATH` directory whose name contains command separators holds the shim; run health and assert the marker the injected command would create does not exist. **Control run** (proposed, not in WB-078's AC, see [gaps](#gaps)) in the same test, before the real run: start the same shim from the same `PATH` directory the way a caller that applies only SEC-04 would, with `ProcessStartInfo` where `FileName` is the absolute shim path, the arguments go through `ArgumentList`, and `UseShellExecute = false`. Windows runs a `.cmd` or `.bat` started this way through `cmd.exe /c`. Assert the marker file **is** created, then delete it. If the control run does not create the marker, the test fails, because the fixture is not a real attack and a "no side effect" result would prove nothing. The injected payload never appears unquoted on any command line the test itself builds, so the only route by which it can reach `cmd.exe` is the shim's directory name, as in the attack | The attack from 2.20 does not work, and the fixture is shown to be a real attack | WB-078 | From AC (control run proposed, see gaps) |
| `Sec05_NpmInstall_RunsNodeWithEntryScript_NeverTheShim` | The safe route for npm installs | WB-078 | From AC (task) |
| `Sec05_NoCodePathPassesRepositoryOrPathTextToCmdExe` (architecture or code search test) | No other route reopens it | WB-078 | From AC |

### SEC-06: Squad documents are named from a fixed list

Owning issue: WB-053 ([#53](https://github.com/cwoodruff/squad-workbench/issues/53)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec06_MemberNotOnRoster_IsRefused`, including names such as `../x`, `a/b`, an absolute path and an empty string | No request text becomes a path | WB-053 | From AC |
| `Sec06_DocumentProvider_AcceptsNoPathFromCaller`: architecture test that `ISquadDocumentProvider` and the UI take a document kind from a closed set and a roster member, never a string path | Fixed list by construction | WB-053 | Proposed |

### SEC-07: realpath confinement for every Squad-tab read

Owning issue: WB-053 ([#53](https://github.com/cwoodruff/squad-workbench/issues/53)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec07_SymlinkedSquadDirOutsideRoot_IsRefused` | A linked `.squad` that leaves the root is refused | WB-053 | From AC |
| `Sec07_SymlinkedDocumentOutsideRoot_IsRefused` | A linked document that leaves the root is refused | WB-053 | From AC |
| `Sec07_RosterWithTraversalMemberName_IsRefused`: a roster that itself lists a member named `../../.ssh` (or similar traversal); requesting that member's charter or history is refused by realpath confinement, and no file outside the root is opened | Confinement holds even when the roster is hostile (T-R1) | WB-053 | Proposed (see gaps) |
| `Sec07_LinkedTeam_WithSettingOn_StillConfined`: with "follow external Squad state" on, a link inside the external root that leaves it is refused | Confinement holds for external roots too (2.14) | WB-055 ([#55](https://github.com/cwoodruff/squad-workbench/issues/55)) | Proposed (task in WB-055) |

Also covered by WB-051 and WB-052, which read their own files outside `ISquadDocumentProvider`. In each test the outside target holds a sentinel string. The test asserts that the file is refused, that the refusal result is the one the issue states, and that the sentinel never appears in the parsed view, the Squad tab, a warning or the log.

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec07_SymlinkedConfigJsonOutsideRoot_IsRefused`: `.squad/config.json` is a symlink to a file outside the accepted root. The config is reported as refused with a warning and the rest of the Squad tab still works | The config read is confined (file case) | WB-051 ([#51](https://github.com/cwoodruff/squad-workbench/issues/51)) | From AC |
| `Sec07_SymlinkedSquadDirOutsideRoot_ConfigIsRefused`: `.squad` is a symlink to a directory outside the root that holds a `config.json` | The config read is confined (parent directory case) | WB-051 | From AC |
| `Sec07_SymlinkedCapabilitiesFileOutsideRoot_IsRefused`: `.github/agents/squad.agent.md` is a symlink to a file outside the root. The roster falls back to `team.md` and the roster source is shown | The capabilities read is confined (file case) | WB-052 ([#52](https://github.com/cwoodruff/squad-workbench/issues/52)) | From AC |
| `Sec07_SymlinkedTeamMdOutsideRoot_IsRefused`: `.squad/team.md` is a symlink to a file outside the root. With the capabilities file also refused, no roster is loaded and a warning is recorded | The `team.md` read is confined (file case) | WB-052 | From AC |
| `Sec07_SymlinkedRosterParentDirOutsideRoot_IsRefused`, one case each for `.squad`, `.github` and `.github/agents` as a symlink to a directory outside the root | The roster reads are confined (parent directory cases) | WB-052 | From AC |

On Windows the symlink tests may need developer mode or a junction. If a system cannot create the link in CI, the test is skipped with a linked issue, as 2.19 requires.

Proposed, not From AC (see [gaps](#gaps)): on Windows a directory can also be redirected by a junction, which needs neither developer mode nor administrator rights, and confinement code that checks only for symbolic links can miss one. Each directory test (`.squad` for WB-051 and WB-053; `.squad`, `.github` and `.github/agents` for WB-052) should therefore also have a junction case on Windows, in addition to its symlink case. No acceptance criterion requires the junction cases yet.

### SEC-08: outside state only through the user's own setting

Owning issue: WB-055 ([#55](https://github.com/cwoodruff/squad-workbench/issues/55)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec08_SettingOff_NoFileOutsideProjectIsOpened`: with `teamRoot` pointing outside, record every file opened and assert none is outside the project | Default reads stay inside | WB-055 | From AC |
| `Sec08_RepositoryFile_CannotEnableFollowExternalState`: put the setting's key in `.squad-workbench.json`, `.squad/config.json` and any other repository file, assert the effective setting stays off | A repository cannot set it | WB-055 | Proposed (task in WB-055) |
| `Sec14_SettingsNeverReadFromProjectDirectory` (shared with SEC-14) | Settings live in the user profile only | WB-020 ([#20](https://github.com/cwoodruff/squad-workbench/issues/20)) | From AC |

### SEC-09: documents capped at 256 KB with truncation stated

Owning issue: WB-053 ([#53](https://github.com/cwoodruff/squad-workbench/issues/53)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec09_OversizedDocument_TruncatedAt256KB_AndFlagged`, including a file whose 256 KB boundary falls inside a multi-byte character | The cap and the flag | WB-053 | From AC (boundary case proposed) |
| `Sec09_TruncationFlag_IsShown` (headless) | The user is told | WB-056 ([#56](https://github.com/cwoodruff/squad-workbench/issues/56)) | Proposed |

### SEC-10: rendered as text, never interpreted as markup

Owning issue: WB-033 ([#33](https://github.com/cwoodruff/squad-workbench/issues/33)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec10_TranscriptMarkup_ShownLiterally` (headless): transcript text containing XAML-like, HTML and Markdown markup is displayed character for character | Transcripts | WB-033 | From AC |
| `Sec10_ApprovalCommand_ByteForByte_ControlCharactersVisible`: fixture commands with carriage returns, ANSI escapes and bidirectional override characters appear on the card with those characters made visible | Cards cannot hide the command (T-A4) | WB-037 ([#37](https://github.com/cwoodruff/squad-workbench/issues/37)) | From AC (character list proposed) |
| `Sec10_ApprovalCommand_NeverTruncated` (headless) | The full command is visible | WB-040 ([#40](https://github.com/cwoodruff/squad-workbench/issues/40)) | From AC |
| `Sec10_SquadDocumentMarkup_ShownLiterally` (headless) | Squad documents | WB-056 ([#56](https://github.com/cwoodruff/squad-workbench/issues/56)) | From AC |

### SEC-11: agent and model names validated

Owning issue: WB-023 ([#23](https://github.com/cwoodruff/squad-workbench/issues/23)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec11_InvalidAgentName_NeverReachesRuntime`: names with spaces, a leading `-`, control characters, path separators and 65 characters are ignored with a warning | Validation before use as an argument | WB-023 | From AC |
| `Sec11_ValidNames_Accepted`: boundary cases for `^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$` (1 and 64 characters) | The pattern is applied exactly | WB-023 | Proposed |
| `Sec11_InvalidModelNameFromSquadConfig_NotShown`: `defaultModel` and `agentModelOverrides` from `.squad/config.json` that fail the pattern are not shown or used. Built as `AnInvalidDefaultModelIsDroppedWithAWarning`, `AnInvalidOverrideModelIsDroppedWithAWarning` and `AnInvalidAgentNameDropsItsOverrideWithAWarning` (`SquadContext/SquadConfigReaderTests.cs`) | Validation before display | WB-051 ([#51](https://github.com/cwoodruff/squad-workbench/issues/51)) | From AC |
| `Sec11_InvalidRosterId_ExcludedWithWarning`: a roster member whose id fails the pattern, including a traversal id such as `../../.ssh`, is excluded from document access with a warning, and no other member is affected. Built as `ATeamMdMemberWithAnInvalidIdIsExcludedFromDocumentsWithAWarning` and `ABlockMemberWithAnInvalidIdIsExcludedFromDocumentsWithAWarning` (`SquadContext/SquadRosterReaderTests.cs`) | Validation before use as an id | WB-052 ([#52](https://github.com/cwoodruff/squad-workbench/issues/52)) | From AC |

### SEC-12: reduced environment for the health probe

Owning issue: WB-049 ([#49](https://github.com/cwoodruff/squad-workbench/issues/49)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec12_TokenLikeVariables_AbsentFromChildEnvironment`: set variables such as `GITHUB_TOKEN`, `MY_SECRET`, `DB_PASSWORD`, `API_KEY` and mixed-case variants, run a fake `squad` that prints its environment, assert none appear | The filter works | WB-049 | From AC (variable list proposed) |
| `Sec12_HealthRunner_UsesLocatorEnvironment`: the health runner cannot start `squad` with the full environment | No second route | WB-050 ([#50](https://github.com/cwoodruff/squad-workbench/issues/50)) | Proposed |

### SEC-13: health diagnostics stay on the machine

Owning issue: WB-050 ([#50](https://github.com/cwoodruff/squad-workbench/issues/50)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec13_HealthDiagnostics_OnlyReachUiAndLocalLog`: the parsed health result is consumed only by view models and the local logger | No outbound sink exists for diagnostics | WB-050 | Proposed (see gaps) |
| `Sec13_NoProjectReferencesOutboundTelemetry`: architecture test that no project references a telemetry or HTTP client package, and that `HttpClient` is not constructed outside an allowed list that starts empty | Nothing leaves the machine (with NFR-06) | WB-029 ([#29](https://github.com/cwoodruff/squad-workbench/issues/29)) | Proposed (see gaps) |
| `Sec13_TokenLikeValue_MaskedInLog` | Logs do not add a leak (related, NFR-10) | WB-021 ([#21](https://github.com/cwoodruff/squad-workbench/issues/21)) | From AC |

### SEC-14: repository configuration selects agent or model only

Owning issue: WB-023 ([#23](https://github.com/cwoodruff/squad-workbench/issues/23)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec14_ProjectFileWithExtraKeys_ExtraKeysRejected`: `.squad-workbench.json` with a token field, a flag list, a deny-after value and a follow-external-state value. Only agent and model take effect | No credentials, no security settings | WB-023 | From AC |
| `Sec14_SettingsNeverReadFromProjectDirectory` | Security settings come from the user profile only | WB-020 ([#20](https://github.com/cwoodruff/squad-workbench/issues/20)) | From AC |
| `Sec08_RepositoryFile_CannotEnableFollowExternalState` (shared with SEC-08) | The setting most likely to be targeted | WB-055 ([#55](https://github.com/cwoodruff/squad-workbench/issues/55)) | Proposed |

### SEC-15: no listening network port

Owning issue: WB-029 ([#29](https://github.com/cwoodruff/squad-workbench/issues/29)).

| Test | Proves | Issue | Source |
|---|---|---|---|
| `Sec15_NoListenerOrWebServerReference`: fails if any project references a web server package or opens a listening socket, and is shown to fail when a listener is added | No listener | WB-029 | From AC |

## Gaps

Tests this checklist expects but the specification's issue text does not yet require. The issue text is part of the specification (Part 4), so closing these needs the Lead to decide whether to add acceptance criteria through a `spec-change` pull request or to accept the proposed tests as part of the owning issue's normal review. Bishop does not change the specification.

| Requirement | Gap | Suggested owner of the fix |
|---|---|---|
| SEC-13 | No issue has an acceptance criterion that tests SEC-13. WB-050 cites it but only tests parsing | Ripley: add an AC to WB-050, or name WB-029's architecture test as the proof |
| SEC-04 | WB-024 and WB-049 list "without a shell" as a task, but neither has an acceptance criterion that tests it. WB-078's regression test covers Windows only | Ripley: add an AC to WB-049 for the metacharacter and working-directory tests |
| SEC-02 | WB-024's AC tests that no flag is present, but not that a flag added by a dependency is stripped | Ripley: add the stripping test to WB-024's AC |
| SEC-05 | WB-078's AC requires the injection regression test to pass, but not a control run proving that its fixture really triggers the injection when the shim is started the way a SEC-04-only caller would start it (`ProcessStartInfo`, absolute `FileName`, `ArgumentList`, `UseShellExecute = false`) | Ripley: add the control run to WB-078's AC, or accept it as part of WB-078's review |
| SEC-07 | WB-053's ACs cover symlinks only. No AC covers a roster that itself contains a traversal member name such as `../../.ssh`, which passes the "on the roster" check (SEC-06) and must be stopped by realpath confinement (T-R1) | Ripley: add `Sec07_RosterWithTraversalMemberName_IsRefused` to WB-053's AC |
| SEC-07 | The symlink ACs of WB-051, WB-052 and WB-053 name symlinks only. On Windows a directory can also be redirected by a junction, so the junction cases for the directory tests are Proposed | Ripley: add junction cases to the WB-051, WB-052 and WB-053 symlink acceptance criteria |
| SEC-01 | No AC names the `allow_always` option seen in ACP payloads (5.2) | Ripley: add to WB-036 if the runtime decision (WB-011) offers that option |

Closed gaps:

- SEC-07 for files read outside `ISquadDocumentProvider`: `.squad/config.json` (WB-051) and `.github/agents/squad.agent.md` and `.squad/team.md` (WB-052) had no confinement task or test. Closed by the `spec-change` pull request [#120](https://github.com/cwoodruff/squad-workbench/pull/120), which added realpath tasks, refusal results and symlink test criteria to both issues. The rows are in the SEC-07 detail as From AC.
- SEC-11 for names shown in the Squad tab: only WB-023 validated names, while model names from `.squad/config.json` (WB-051) and member names from the roster (WB-052) are shown. Closed by Ripley's ruling on PR [#270](https://github.com/cwoodruff/squad-workbench/pull/270): WB-051 and WB-052 both apply the SEC-11 pattern as built on main. Invalid model, agent and host names in the config are dropped with a warning, and invalid roster ids are excluded from documents with a warning. The tests are in the SEC-11 row of the [Summary](#summary).
