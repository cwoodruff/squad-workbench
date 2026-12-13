# ADR-0004: Agent runtime

- Specification decision: D4
- Status: **Decided** by WB-011 ([#11](https://github.com/cwoodruff/squad-workbench/issues/11)) on 2026-12-13, applying the [section 2.13](../spec/squad-workbench-spec.md#213-runtime-choice-and-spikes) decision rule to Spike A and Spike B. Section 2.4 still says "Pending spikes, see 2.13" until the `spec-change` pull request that WB-011 raises is approved by the Product Owner.
- Deciding issues: **WB-007** ([#7](https://github.com/cwoodruff/squad-workbench/issues/7), Spike A), **WB-008** ([#8](https://github.com/cwoodruff/squad-workbench/issues/8), Spike B). **WB-010** ([#10](https://github.com/cwoodruff/squad-workbench/issues/10), Spike D) was closed as not planned by the Product Owner on 2026-12-12 because Spike A passed.
- Evidence: [Spike A: holding a Copilot permission request for a human through the SDK](../spikes/spike-a-sdk-approvals.md) and [Spike B: reading the session event stream and identifying the working member](../spikes/spike-b-events.md), with the fixtures in [`tests/fixtures/runtime/copilot-sdk/`](../../tests/fixtures/runtime/copilot-sdk/)
- Source: [Specification section 2.4, Decisions](../spec/squad-workbench-spec.md#24-decisions), row D4, and [section 2.13, Runtime choice and spikes](../spec/squad-workbench-spec.md#213-runtime-choice-and-spikes)

## Context

The app starts GitHub Copilot sessions and must put every tool approval in front of a human, with the literal command, and never approve on the human's behalf ([2.3](../spec/squad-workbench-spec.md#23-goals-and-non-goals)). Section 2.13 describes two ways to drive a session.

**Option 1: Copilot SDK through `Squad.Agents.AI`.** The Squad repository ships `Squad.Agents.AI`, a NuGet package that wraps a Squad team as a Microsoft Agent Framework agent on the GitHub Copilot SDK for .NET. Its `ConfigureSession` hook lets a host replace the permission handler, and its default permission handler approves everything.

**Option 2: Agent Client Protocol.** squad-hub drives `copilot --acp` over standard input and output with JSON-RPC. There is no C# client in this project, so it would be written here.

Constraints that hold for both options: the app must start the session and cannot attach to one started elsewhere, and live runs need a signed-in Copilot user and consume the user's entitlement, so CI never runs live sessions.

## Decision rule applied

Section 2.13: "Run Spike A first. If a permission request can wait five minutes for a human, carries the literal command, and a denial leaves no side effect, choose Option 1. Otherwise run Spike D and choose Option 2."

| Condition | Result on the SDK's bundled runtime | Evidence |
|---|---|---|
| A permission request can wait five minutes for a human | **Yes, for the coordinator's requests.** 7 coordinator `shell` and `url` requests over 5 live sessions, each held 300.0 to 300.1 s, no timeout; the tool call completed right after the decision. Members' requests were held 5 seconds only (Spike B) | [Spike A, Result](../spikes/spike-a-sdk-approvals.md#result) and [3-5](../spikes/spike-a-sdk-approvals.md#3-5-hold-allow-repeat-and-deny) |
| The request carries the literal command | **Yes.** `fullCommandText` is the exact command line | [Spike A, 6](../spikes/spike-a-sdk-approvals.md#6-what-a-permission-request-contains); `*.shell.request.json` fixtures |
| A denial leaves no side effect | **Yes.** Marker and outside file byte-identical after a denial (same SHA-256); fetched file absent | `marker-deny.result.json`, `outside-url-deny.result.json` |
| (Added by the Product Owner for Spike B) Team members' tool calls reach the host's handler, not Squad's default `ApproveAll` | **Yes, for the shell tool.** Both members' shell calls reached the `ConfigureSession` handler; the approved one changed `marker.txt`, the rejected one left `denied.txt` absent. No SEC-01 finding | [Spike B, SEC-01](../spikes/spike-b-events.md#sec-01-delegation-and-approval-routing); `events/dispatch-two.*` fixtures |

All three conditions of the rule hold, so the rule selects Option 1. Spike D is not run (WB-010 closed as not planned; the Product Owner can reopen it if Option 1 later fails, for example if the experimental GHCP001 API changes).

## Decision

**Option 1: GitHub Copilot SDK for .NET through `Squad.Agents.AI`, on the SDK's bundled runtime only.**

| Item | Decided value |
|---|---|
| Host library | `Squad.Agents.AI` **[2.0.0]** |
| SDK | `GitHub.Copilot.SDK` **[1.0.29]**, the version `Squad.Agents.AI` 2.0.0 was built against. Its `buildTransitive` props force the SDK build targets to 1.0.29, so pinning 1.0.34 (latest stable) would mix two build-target versions. Moving the SDK needs a `Squad.Agents.AI` release built against the new version, or a deliberate override plus a new spike run |
| Runtime | The SDK's bundled `copilot-runtime` **1.0.107** (`CopilotCliVersion` in SDK 1.0.29's build props), started by the SDK as `<app>/runtimes/<rid>/native/copilot-runtime --headless --no-auto-update --stdio` |
| Pinned where | Root [`Directory.Packages.props`](../../Directory.Packages.props), exact `[x.y.z]` versions. No project references them yet; whichever of WB-024 ([#24](https://github.com/cwoodruff/squad-workbench/issues/24)) and WB-024b ([#132](https://github.com/cwoodruff/squad-workbench/issues/132)) merges first adds the `PackageReference` to `Workbench.Core` and commits the lock-file change, and the other rebases onto it (Product Owner ruling S1, 2026-12-13). Because `CentralPackageTransitivePinningEnabled` is `false`, the SDK pin takes effect only when that issue references `GitHub.Copilot.SDK` directly next to `Squad.Agents.AI`; it does that so the lock file records 1.0.29 by a direct pin, not by NuGet's lowest-match rule |
| Full Copilot CLI | **Not used.** The adapter never sets `SquadAgentOptions.CliPath`. With a full CLI, `Squad.Agents.AI` 2.0.0 adds `--allow-all` to the connection arguments and its routing guard restores the flag if the host removes it, so SEC-02 cannot be met on that route. SDK 1.0.29 (protocol 3) also cannot drive the installed full CLI 1.0.124 (protocol 4) |
| Runtime substitution | **Refused.** With `CopilotClientOptions.Connection` `null` and `CliPath` unset, SDK 1.0.29 still starts another executable if `COPILOT_CLI_PATH` is set, and picks another transport if `COPILOT_SDK_DEFAULT_CONNECTION` is set. The adapter controls both: it refuses to start when either name is present in the process environment or in `CopilotClientOptions.Environment`, checking names only and never reading or logging a value, as the spike harness does |

### How the executable path is resolved (WB-024 AC)

The SDK owns the executable path and argument list. With `Connection` `null`, `CliPath` unset and neither override variable present, it starts the bundled runtime from the absolute path `<AppContext.BaseDirectory>/runtimes/<rid>/native/copilot-runtime`, with an argument list and no shell (captured from `ps` 7 times in Spike A and again in Spike B). The adapter cannot pass that path itself; it checks the inputs that select it (`CliPath`, `Connection`, the two variables) inside `ConfigureCopilotClient`, which is effectively final: after it returns, `Squad.Agents.AI` restores only `Connection` and `WorkingDirectory`, to values the hook has already seen.

### Runtime binary source: open item

The SDK's build targets download `github-copilot-1.0.107-<platform>.tgz` from the `github/copilot-cli` releases at build time and check it against `SHA256SUMS.txt` **from the same release**. That catches corruption, not a compromised release. Nothing pins the expected hash in this repository or the NuGet package, there is no signature check, `COPILOT_CLI_DOWNLOAD_BASE_URL` or `CopilotCliReleaseBaseUrl` redirects both the archive and the checksum, the extracted copy under `obj/` is trusted on a marker file without re-checking, and lock files do not cover it ([Spike A, section 8](../spikes/spike-a-sdk-approvals.md#8-bundled-runtime-compared-with-a-full-copilot-cli)).

#### What SDK 1.0.29's build targets do

Read from `build/GitHub.Copilot.SDK.targets` in the 1.0.29 package on 2026-12-13; line numbers refer to that file.

- **Targets.** `_DownloadCopilotCli` (line 91) downloads, checks and extracts the bundle into the cache `$(IntermediateOutputPath)copilot-cli\<version>\<platform>` (line 96). `_CopyCopilotCliToOutput` (line 176, after `Build`) copies from it to `$(OutDir)runtimes\<rid>\native` (line 180). `_RegisterCopilotCliForCopy` (line 230, before `GetCopyToOutputDirectoryItems` and `GetCopyToPublishDirectoryItems`) registers the same files as content, so they reach referencing projects and publish output. Both copy targets depend on `_DownloadCopilotCli`.
- **What lands in `runtimes/<rid>/native/`.** `copilot` (`copilot.exe` on Windows), copied from `_CopilotCliBinaryPath` (lines 211, 250); `copilot-runtime` (`copilot-runtime.exe`), through the prebuilds glob (lines 204-205, 247-249); `runtime.node`, renamed to `libcopilot_runtime.dylib`, `libcopilot_runtime.so` or `copilot_runtime.dll` (lines 212, 260-264); every other root and prebuild asset in the cache that the exclude lists do not name (lines 202-205, 213-218, 244-249, 265-272); and the SDK's own `.copilot-runtime-assets` list (lines 219-222) and, when `CopilotCliBinaryPath` is set, its `.copilot-explicit-cli` marker (lines 208-209, 254-258).
- **`CopilotSkipCliDownload=true` without `CopilotCliBinaryPath`.** Nothing is downloaded, checked or copied: `_DownloadCopilotCli` is skipped (line 91), and so are `_CopyCopilotCliToOutput` and `_RegisterCopilotCliForCopy` (lines 176, 230).
- **`CopilotCliBinaryPath` set.** The download and the checksum are skipped (line 91), but both copy targets still run (lines 176, 230). The named file is copied only as `copilot` (lines 85, 211, 250). `runtime.node`, `copilot-runtime` and every root and prebuild asset are still copied from the `obj/` cache, whatever it holds (lines 178, 185-186, 201-206, 212-218, 232-235, 244-249, 260-272). The property therefore controls only the `copilot` file.
- **`_CopilotCliBinaryPath` from the environment.** The SDK assigns this private property only when `CopilotCliBinaryPath` is set (line 85) or when it is empty (lines 99, 179, 233), so a value from the environment survives. The file it names is copied as `copilot` (lines 211, 250) while the normal download and checksum still run (the condition on line 91 does not test it).
- **Version.** `CopilotCliVersion` is taken from the SDK's props (1.0.107) only when it is empty (line 5). Any other value selects another release and another cache directory (lines 96, 104, 107).
- **Cache location and reuse.** The cache path is built from `IntermediateOutputPath` (lines 96, 178, 232), so `IntermediateOutputPath` or `BaseIntermediateOutputPath` moves the cache. A cached bundle is reused whenever the wrapper, `runtime.node` and `.copilot-runtime-complete` exist (line 115). Nothing re-hashes it, so a file changed in the cache after the first build is copied to the output unchecked.
- **Download source.** `CopilotCliReleaseBaseUrl`, or `COPILOT_CLI_DOWNLOAD_BASE_URL` when that is empty (line 61), sets where both the archive and `SHA256SUMS.txt` come from (lines 110-114).
- **Environment and global properties.** MSBuild reads every environment variable as a property of the same name, so any of these properties set in a developer shell or a CI step changes the build without any file in the repository changing. A global property (`/p:` on the command line, or one passed by a calling build) overrides every value a project file or a target assigns, including the SDK's own assignments above.
- **Copy to referencing projects and publish.** The registered items use `PreserveNewest` (lines 252-253, 256-257, 262-263, 267-268, 271-272), so a file in a referencing project's `bin/` that is newer than its source is not replaced: a tampered file there survives later builds.

#### Requirements for WB-024 and WB-090

WB-011 does **not** decide between "build-time download" and "pre-fetched binary with a committed hash", and does not design the MSBuild check. That is supply-chain and CI work for the Platform Engineer and the Security reviewer, and it does not block the runtime choice. Whichever source is chosen, the mechanism must meet these requirements and prove them with tests:

1. **Full manifest.** A committed manifest per RID lists the path and SHA-256 of every file under `runtimes/<rid>/native/`. The check fails on any extra, missing or changed file, so a build that copies nothing (for example under `CopilotSkipCliDownload`) fails.
2. **Final contents.** Two checks, each separate from the one in requirement 5:
   - **Launch-time check (authoritative, WB-024).** Before it starts the runtime, the Copilot adapter verifies every file under `<AppContext.BaseDirectory>/runtimes/<rid>/native/` against the committed manifest for its RID (`build/copilot-runtime/manifests/<rid>.txt`, lines of the form `sha256 <hex> <path>`). It refuses to start, naming the file, if any file is missing, extra or changed, and no child process is started. This is the authoritative integrity control: it runs on every launch, whatever build or publish produced the output, so it catches a runtime file that any route around the build-time checks has changed, added or removed (Product Owner decision, 2026-12-13). It relies on the adapter and the manifest it reads being the ones the repository contains.
   - **Output check (defence in depth, WB-024b and WB-090).** A build-time check verifies the final `runtimes/<rid>/native/` contents in the build output, including the output of every referencing project, and in the publish output.
3. **Refused inputs.** The build fails if any property whose name starts with `Copilot` or `_Copilot` (MSBuild property names are case-insensitive, so this includes `COPILOT_CLI_DOWNLOAD_BASE_URL`) is set in the environment or as a global property, if `CopilotCliVersion` is anything other than `1.0.107`, or if `IntermediateOutputPath` or `BaseIntermediateOutputPath` comes from the environment. The only exception is the release path in requirement 4.
4. **Release exception.** `CopilotCliBinaryPath` is accepted only when it is not a global property and equals the path the repository's release target computed. The release target fills the `obj/` cache from the pre-fetched archive after verifying that archive against its committed hash, and the full manifest check (requirement 1) still runs on that build.
5. **Placement.** The first check, on the files the SDK is about to copy, runs after `_DownloadCopilotCli` and is wired `BeforeTargets` on both `_CopyCopilotCliToOutput` and `_RegisterCopilotCliForCopy`. The second check, on the final output, is requirement 2.
6. **CI build tests.** Each refusal in requirements 3 and 4 and each tampering case (a changed file in the `obj/` cache, a changed file in a referencing project's `bin/`, `_CopilotCliBinaryPath` set in the environment) has a CI build test that shows the build fails.

**Threat model for the build-time checks** (Product Owner decision, 2026-12-13). Requirements 1, 3 to 6 and the output check in requirement 2 are defence in depth. Anyone who controls the build environment, through environment variables or global properties, is **out of scope** for them: such a person can change what MSBuild imports and runs, so a route of that kind is not a defect in the build-time checks. The launch-time check in requirement 2 is the control that covers it.

| Phase | Owner | What it must decide and prove |
|---|---|---|
| Every launch of the runtime (M1 onwards) | **WB-024** ([#24](https://github.com/cwoodruff/squad-workbench/issues/24)), the adapter | The launch-time check in requirement 2, the authoritative integrity control, plus a CI unit test that a missing, extra or changed runtime file refuses the start and names the file, with a positive control |
| Development and CI builds (M1 to M5) | **WB-024b** ([#132](https://github.com/cwoodruff/squad-workbench/issues/132)), split from WB-024 by Product Owner ruling S1 (2026-12-13) | Which source the build uses, and requirements 1 and 3 to 6 and the output check in requirement 2 for developer and CI builds, whichever source is chosen, as defence in depth. A person who controls the build environment is out of scope |
| Published outputs (M6) | **WB-090** ([#90](https://github.com/cwoodruff/squad-workbench/issues/90)) | Requirement 1 and the output check in requirement 2 on the publish output of each RID it publishes, as defence in depth, plus a CI test that a changed, extra or missing file in a published `runtimes/<rid>/native/` fails the publish job, naming the cause. Requirements 3 to 5 are inherited from WB-024b's build targets, which also run on publish |

Until WB-024b settles it, the build-time download with the SDK's own check is what runs, and no live session uses a runtime from a redirected base URL, a skipped download, an overridden version or a substituted binary. This stays an **open item** owned by WB-024b ([#132](https://github.com/cwoodruff/squad-workbench/issues/132)) (development and CI builds) and WB-090 (published outputs).

## What the chosen runtime can and cannot do (`RuntimeCapabilities`)

These are the values the Copilot adapter reports through `RuntimeCapabilities` ([2.10](../spec/squad-workbench-spec.md#210-contracts)), so the UI can hide or disable what the runtime cannot do and say why. Names are proposals for WB-012 ([#12](https://github.com/cwoodruff/squad-workbench/issues/12)), which owns the type, and WB-024 ([#24](https://github.com/cwoodruff/squad-workbench/issues/24)) reports them; the values are what WB-011 decides. "Unverified" means the adapter reports it as unsupported until the named issue proves it.

| Capability | Value for the Copilot SDK adapter | Basis |
|---|---|---|
| `Approvals` | **Supported for the requests the runtime raises.** Verified to reach the host's handler only for `shell` and `url` requests: the coordinator's shell and URL requests (Spike A) and members' shell requests (Spike B). The 5-minute hold was verified only for the coordinator's shell and URL requests (Spike A, 7 requests, 300.0 to 300.1 s); members' shell requests reached the handler and were held 5 seconds (Spike B), so a 5-minute hold of a member's request is untested. Holds longer than 5 minutes are untested. `read`, `write`, `mcp` and the other kinds are **unverified** (WB-036). The runtime, not the host, decides which tool calls raise a request at all: the `task` dispatch in Spike B raised none. The host therefore cannot require an approval for every tool call; it can only decide every request it receives | Spike A, Spike B |
| `ApprovalDecisions` | **Allow once and deny only.** The SDK offers `ApproveForSession`, `ApproveForLocation` and `ApprovePermanently`, and requests carry `canOfferSessionApproval: true`. The adapter never returns them (SEC-01, D11) | Spike A limit 4 |
| `SessionScopedApprovals` | **None.** Not offered, whatever the request says | SEC-01 |
| `ApprovalGates` | **Shell and URL verified** (coordinator and members' shell calls; coordinator URL fetches). A path outside the project is **not** a separate request: it appears only in the shell request's `possiblePaths`. SDK 1.0.29 defines these permission kinds: `shell`, `url`, `read`, `write`, `mcp`, `custom-tool`, `hook`, `memory`, `workflow`, `extension-env-access`, `extension-management`, `extension-permission-access`. Only `shell` and `url` were seen; every other kind is **unverified** (WB-036). A kind the adapter does not recognise is shown as an unknown request and denied, never approved | Spike A section 7, Spike B, SDK 1.0.29 XML docs |
| `LiteralCommand` | **Supported** (`fullCommandText`) | Spike A |
| `ResolvedPaths` | **Not supported.** `possiblePaths` and `possibleUrls` are the runtime's parse of the command text, relative paths stay relative, and `resolvedPaths` was absent in every request. They are hints, not a containment guarantee | Spike A limits 3 and 6 |
| `ToolSafetyHint` | **Not used.** `readOnly` is wrong for `echo … >> file`; it is never used to decide or shown to reassure | Spike A limit 5 |
| `ApprovalRequestKey` | **An `ApprovalId` the adapter mints for each invocation of the permission handler**, never the session ID and never `toolCallId`. `toolCallId` is kept only to correlate a request with its tool call and to attribute it to a member; it may repeat (one `curl` raised a `url` and then a `shell` request with the same `toolCallId`). Several approvals can be pending at once under one session ID (two members' requests in Spike B) | Spike A limit 7, Spike B, [2.10](../spec/squad-workbench-spec.md#210-contracts) `Decide(ApprovalId, …)` |
| `HandlerCancellation` | **No cancellation token.** The handler signature `Func<PermissionRequest, PermissionInvocation, Task<PermissionDecision>>` has none. The adapter ties a held request to session cancellation itself and denies on handler or broker failure; what the runtime does when the handler throws or the session is disposed mid-hold is unverified (WB-036, SEC-03) | Spike A limit 9 |
| `MemberAttribution` | **Partial.** Which dispatch an event belongs to is reliable (`agentId` on every member event, linked to the `task` call by `subagent.started`). The member **name is model-supplied** (`task` argument `name`, copied to `agentDisplayName`), matched to the roster case-insensitively, and shown as an unrecognised member, as untrusted text, when it matches nobody. `agentName` is always `general-purpose`. `PermissionInvocation.SessionId` is the root session for every member, so an approval is attributed through its `toolCallId` and the events already seen, showing "unknown member" until one arrives | Spike B |
| `ModelSelection` | **Unverified; reported as unsupported** until WB-024 proves it. SDK 1.0.29's XML documentation lists `CopilotSession.SetModelAsync`, `CopilotClient.ListModelsAsync` and a per-message `MessageOptions.AgentMode` (`Interactive`, `Plan`, `Autopilot`, `Shell`). None was exercised, and whether `Squad.Agents.AI` lets the host reach them on its session was not checked | SDK 1.0.29 XML docs, read 2026-12-13 |
| `ModeSelection` | **Unverified; reported as unsupported** until WB-024 proves it. As above. `Autopilot` must never be offered unless a test proves it does not bypass the permission handler | SDK 1.0.29 XML docs |
| `Steering` (input while a turn runs) | **Unverified; reported as unsupported.** The SDK has `SendAsync` and a steering queue (`QueueApi.AppendSteeringAsync`), but neither spike sent input mid-turn. WB-038 proves follow-up input | SDK 1.0.29 XML docs |
| `EventStream` | **Raw `SessionConfig.OnEvent`**, wrapped so Squad's own handler (and `OnSubagentTrace`) keeps working. `RunStreamingAsync` text is not a transcript source (it concatenates coordinator and member text without attribution). Events map to transcript entries by [Spike B's proposed mapping](../spikes/spike-b-events.md#proposed-mapping-to-the-transcript-entry-kinds-29); every event type that mapping does not list, and every `unknown` event (18 from runtime 1.0.107 were `unknown` to SDK 1.0.29), follows its default rule: logged (type, `agentId`, `id`) and not shown, never creating an entry, failing the session or counting as an approval. The `task` tool's `success: true` means only that the member finished (it was `true` for a member whose command was denied), so it is never shown as success | Spike B |
| `BuiltInGitHubMcpServer` | **Off by default.** The runtime started `github-mcp-server` under the user's GitHub identity without any configuration. The adapter disables it, or excludes all its tools through `GitHubMcpToolConfig` / `ExcludedTools`, until WB-036 proves MCP tool calls reach the handler (Product Owner decision, 2026-12-12) | Spike B |
| `ProcessIds` | **Unverified.** Both spikes observed `copilot-runtime` as a single process with no descendants, in Spike B even while `github-mcp-server` was reported `connected`. The PID was obtained only by watching processes (`ps`); neither spike got it from the SDK. SDK 1.0.29's RPC types have `Pid` fields that are a starting point for WB-024: `HostStartResult.Pid` ("separate host process ID, when provided by a legacy runtime"; absent for in-process listeners) and `TaskInfoShell.Pid` ("process ID when available"). The contract in WB-012 keeps `IRuntimeSession.ProcessIds`, but the adapter does not get it for free from the SDK. Owned by WB-024 (adapter) and WB-064 (orphan reaping); reported as unavailable until proven | [Spike A, 2](../spikes/spike-a-sdk-approvals.md#2-console-program-custom-permission-handler-no-permission-opening-flag), [Spike B, run summary](../spikes/spike-b-events.md#run-summary); SDK 1.0.29 XML docs |
| `RuntimeSandbox` | **Inactive on macOS** (`sandbox.decision` `outcome: "inactive"`); the permission handler is the only gate. Other platforms unconfirmed (WB-036) | Spike B |

## Consequences

- Everything after milestone M0 is written against `ISessionRuntime`, so only the adapter issues depend on this choice ([2.13](../spec/squad-workbench-spec.md#213-runtime-choice-and-spikes)).
- The Copilot adapter lives in `Workbench.Core/Runtime/Copilot` and is the only code that references the Copilot SDK or `Squad.Agents.AI` ([2.8](../spec/squad-workbench-spec.md#28-architecture), NFR-08).
- SEC-02 on this route means: the adapter never sets `CliPath`; it refuses to start if any permission-opening flag (`--allow-all`, `--allow-all-tools`, `--allow-all-paths`, `--allow-all-urls`, `--yolo`, alone or with `=value`) is in the runtime connection arguments as seen in `ConfigureCopilotClient`, or if `Connection` is not `null`; and it refuses `COPILOT_CLI_PATH` and `COPILOT_SDK_DEFAULT_CONNECTION`. "Remove the flag if a dependency adds it" cannot be done: Squad's routing guard restores it. The `spec-change` pull request from WB-011 rewords SEC-02 and WB-024 to match.
- The adapter sets its own permission handler on every session through `ConfigureSession` (Squad's default is `ApproveAll`), and a test asserts it is the adapter's.
- `PermissionDecision` is `[Experimental("GHCP001")]`. The adapter suppresses GHCP001 in its own project only, and every SDK or runtime upgrade re-captures the fixtures (Spike A and Spike B both) and re-runs `redact.py` before commit.
- The runtime writes its own session state into `<project>/.squad/session-state/` (Spike A, live runs, and Spike B: the only project change besides the task's own files). Diffs, clean-up and "what changed" views must expect it.
- The 2.13 facts the spikes corrected (paths only partly carried, runtime downloaded rather than packaged, the handler asked for the tools the runtime chooses, members identified partly) and the 5.2 payload shape for this route go through the same `spec-change` pull request.

## Open items

| Item | Owner |
|---|---|
| Runtime binary source and committed hash (above) | WB-024b (#132), WB-090 |
| MCP tool calls, edit/write, read and URL tools inside members, the other permission kinds SDK 1.0.29 defines, background and nested members, handler exception and cancellation while held. Also whether SDK 1.0.29 delivers a permission kind it does not recognise to the handler at all, or fails to deserialise it | WB-036 |
| A real `write`-kind permission payload (none captured yet) | WB-046 or WB-036, in a run they already need |
| Holds longer than 5 minutes; a 5-minute hold of a member's request | WB-046 |
| Model and mode selection, steering | WB-024, WB-038, WB-066 |
| Whether the SDK exposes the runtime's process ID and its descendants (`ProcessIds`) | WB-024, WB-064 |
| Whether any other environment variable (for example `NODE_OPTIONS`) can open permissions or redirect the runtime | WB-024 |

## References

- [Spike A: SDK approvals](../spikes/spike-a-sdk-approvals.md) (WB-007, PR [#121](https://github.com/cwoodruff/squad-workbench/pull/121))
- [Spike B: event stream and member attribution](../spikes/spike-b-events.md) (WB-008, PR [#124](https://github.com/cwoodruff/squad-workbench/pull/124))
- WB-010 ([#10](https://github.com/cwoodruff/squad-workbench/issues/10)), closed as not planned
- [2.4 Decisions](../spec/squad-workbench-spec.md#24-decisions)
- [2.7 Security requirements](../spec/squad-workbench-spec.md#27-security-requirements)
- [2.8 Architecture](../spec/squad-workbench-spec.md#28-architecture)
- [2.10 Contracts](../spec/squad-workbench-spec.md#210-contracts)
- [2.13 Runtime choice and spikes](../spec/squad-workbench-spec.md#213-runtime-choice-and-spikes)
- [2.17 Technology and conventions](../spec/squad-workbench-spec.md#217-technology-and-conventions)
- [2.20 Risks](../spec/squad-workbench-spec.md#220-risks)
- [2.21 What has not been verified](../spec/squad-workbench-spec.md#221-what-has-not-been-verified)
