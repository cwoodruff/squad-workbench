# Spike A: holding a Copilot permission request for a human through the SDK

- Issue: WB-007 ([#7](https://github.com/cwoodruff/squad-workbench/issues/7))
- Spec references: [2.13](../spec/squad-workbench-spec.md#213-runtime-choice-and-spikes), SEC-01, SEC-02, SEC-03, SEC-04 ([2.7](../spec/squad-workbench-spec.md#27-security-requirements)), FR-07, FR-08
- Date: 2026-12-12. macOS 27.3, Apple silicon, .NET SDK 10.0.402.
- Program: [`spikes/spike-a-sdk/`](../../spikes/spike-a-sdk/) (throwaway, not in `Workbench.sln`, isolated with its own `Directory.Build.props` and `Directory.Packages.props`)
- Fixtures: [`tests/fixtures/runtime/copilot-sdk/`](../../tests/fixtures/runtime/copilot-sdk/)

## Result

**PASS against the 2.13 decision rule, on the SDK's bundled runtime.**

| Decision rule condition | Result | Evidence |
|---|---|---|
| A permission request can wait five minutes for a human | Yes. All 7 requests were held for 300.0 to 300.1 seconds. None timed out, and the tool call completed right after the decision (0.1 s in run 1) | `permission.decided.heldSeconds` in each run's `run.jsonl`. The run logs were not committed (only the per-request payloads and `*.result.json` were), and the run directories were deleted at clean-up. The hold durations are therefore recorded only in the PR #121 evidence (the 300.0 to 300.1 s range in its description), not in a fixture in this repository |
| The request carries the literal command | Yes. `fullCommandText` is the exact command line, for example `echo 'SPIKE-A-MARKER 4e96c389' >> marker.txt` | `*.shell.request.json` |
| A denial leaves no side effect | Yes. After a denial the marker file and the outside file were byte-identical (same SHA-256), and the fetched file was absent. Nothing else changed in the project or scratch directory except the runtime's own session state | `marker-deny.result.json`, `outside-url-deny.result.json` |

Recommendation for WB-011: choose Option 1 (`Squad.Agents.AI` on `GitHub.Copilot.SDK`) **with the bundled runtime only**, and treat the limits below as requirements of the adapter. Spike D is not needed to satisfy the decision rule. WB-011 decides whether to run it anyway.

Limits that WB-011 and the adapter issues must carry:

1. **Never set `SquadAgentOptions.CliPath`.** With a full Copilot CLI, `Squad.Agents.AI` 2.0.0 adds `--allow-all`, and the host cannot remove it (see "Full Copilot CLI" below). That breaks SEC-02. The only way to stop Squad adding it is to pass another permission-opening flag, which also breaks SEC-02.
2. **`PermissionDecision` is an evaluation API.** The SDK marks the handler's return type with `[Experimental("GHCP001")]` ("for evaluation purposes only and is subject to change or removal"). The adapter has to suppress GHCP001, and SDK upgrades need the fixtures to be re-captured.
3. **There is no separate "path outside the project" request on the bundled runtime.** A shell command that writes outside the project arrives as one `shell` request. The outside path appears only in `possiblePaths`. The approval card must show `possiblePaths` and `possibleUrls`, not only the command.
4. **Approve once only.** Requests carry `canOfferSessionApproval: true`, and the SDK has `ApproveForSession`, `ApproveForLocation` and `ApprovePermanently` decisions. SEC-01 means the adapter only ever returns `ApproveOnce` or `Reject`.
5. **`readOnly` is not a safety signal.** The runtime labels `echo … >> marker.txt` as `readOnly: true` although it writes a file. The adapter and the approval card must not use or show `readOnly` to decide or to reassure. Use `fullCommandText`, `hasWriteFileRedirection`, `possiblePaths` and `possibleUrls`.
6. **`possiblePaths` is the runtime's parse of the command, not a containment guarantee.** It lists what the runtime's parser picked out of the command text. In `url-allow.02.shell.request.json` it holds a URL (`https://example.com/`) next to the output file. Relative paths stay relative. A `cd`, a shell variable, a subshell, `eval` or a script file can hide the real target from it. The adapter must not treat "every entry of `possiblePaths` is inside the project" as proof that the command stays inside the project.
7. **One command can raise more than one request.** One `curl` raised a `url` request and then a `shell` request with the same `toolCallId` (runs 4 and 5). Each request is decided on its own. An approval of one must never carry across to another, even with the same `toolCallId`.
8. **Squad's default permission handler is `ApproveAll`.** The adapter must set its own handler on every session it creates (through `ConfigureSession`), and a test must assert that the handler on each session is the adapter's, not the default.
9. **Handler failure and cancellation are untested.** What the runtime does when the handler throws, or when the session is cancelled or disposed while a request is held, was not exercised. The handler signature `Func<PermissionRequest, PermissionInvocation, Task<PermissionDecision>>` has no `CancellationToken`, so the adapter has to tie a held request to session cancellation itself (WB-036, SEC-03).
10. **Delegation to team members was not exercised.** In every run the coordinator ran the command itself (only `SubagentSelected` with the name `Squad` was seen). Whether tool calls in team-member (subagent) sessions reach the custom handler, or fall back to Squad's default `ApproveAll`, is unknown. Owners: WB-008 (event stream, team members) and WB-036 (handler routing).

## Packages read from NuGet (2026-12-12)

| Package | Latest stable on nuget.org | Used by the spike | Notes |
|---|---|---|---|
| `Squad.Agents.AI` | **2.0.0** (published 2026-11-19) | 2.0.0 | Its nuspec depends on `GitHub.Copilot.SDK` >= 1.0.29 and `Microsoft.Agents.AI.GitHub.Copilot` >= 1.28.0. The packaged README still says "1.0.0 is the stable package version… GitHub Copilot SDK 1.0.14". That is the disagreement 2.21 mentions. The nuspec is authoritative |
| `GitHub.Copilot.SDK` | **1.0.34** | 1.0.29 | `Squad.Agents.AI` 2.0.0 was built against 1.0.29. Its `buildTransitive/Squad.Agents.AI.props` forces `_MicrosoftAgentsAICopilotSdkVersion=1.0.29`, so the bundled runtime download comes from 1.0.29's build targets. Referencing 1.0.34 next to it would mix two SDK build-target versions. Pinning 1.0.29 keeps them consistent |
| Bundled runtime | n/a | `copilot-runtime` 1.0.107 | Set by `CopilotCliVersion` in SDK 1.0.29's `build/GitHub.Copilot.SDK.props` |

For 2.17 ("exact versions pinned by the Spike A result"): `Squad.Agents.AI` **[2.0.0]** and `GitHub.Copilot.SDK` **[1.0.29]**. WB-011 makes the final call. Moving the SDK to 1.0.34 needs a `Squad.Agents.AI` release built against it, or a deliberate override of Squad's version bridge plus a new spike run.

## What was run

The console program (`SpikeA live`) creates a `SquadAgent` for a disposable project and replaces the permission handler through `SquadAgentOptions.ConfigureSession`. It then sends one prompt asking for one exact shell command or two. It leaves `CliPath` unset, so the SDK's bundled runtime is used (provided `COPILOT_CLI_PATH` and `COPILOT_SDK_DEFAULT_CONNECTION` are unset; see section 8). The permission handler is a test harness:

- It logs every request in full (`request-NN.json`, `run.jsonl`).
- It holds every request for 300 seconds.
- After the hold it returns `PermissionDecision.ApproveOnce()` **only** for the exact request under test: the exact command string, or the exact URL for a `url` request. Everything else gets `PermissionDecision.Reject(...)`.
- In the deny scenarios nothing is the allowed target, so every request is rejected.

It checks the result on the file system, not in the agent's reply (2.15). It takes SHA-256 hashes of the watched files before and after, and diffs every file in the project (excluding `.git`) and in the scratch directory.

Each live run used its own disposable project from `scripts/disposable-repo.sh create copilot`, under `$TMPDIR/squad-workbench-disposable`. The "outside the project" target was a scratch directory created for the run under `$TMPDIR/spike-a-work/scratch-<run>`. The URL was `https://example.com/`. The agent never touched `$HOME` or this repository.

### Live runs

**Five live sessions** were run (prompt sent, model used), plus **one launch of the full Copilot CLI that failed at the protocol handshake** before any session or prompt (run 6). Runs 2 to 5 ran in parallel in separate projects.

| Run | Scenario | Requests (kind, decision after 300 s) | File-system result |
|---|---|---|---|
| 1 | Append marker, allow | `shell`, approve | `marker.txt` changed and contains the nonce line |
| 2 | Append marker, deny | `shell`, reject | `marker.txt` unchanged (same hash) |
| 3 | Append to a file outside the project, allow | `shell`, approve | `<scratch>/outside.txt` changed and contains the nonce line. Nothing else changed |
| 4 | Fetch a URL with curl, allow | `url`, approve, then `shell`, approve | `url-fetch.html` created and contains "Example Domain" |
| 5 | Outside write and URL fetch, deny | `shell`, reject, then `url`, reject | `outside.txt` unchanged, `url-fetch.html` absent |
| 6 | Full Copilot CLI through the SDK alone | none: handshake failed | `SDK protocol version mismatch: SDK supports versions 3-3, but server reports version 4`. No session was created, so no file could change |

In every live session the runtime wrote its own session files under `<project>/.squad/session-state/<session-id>/` (`events.jsonl`, `workspace.yaml`, locks, checkpoints). Squad routes session state into the team root. These files are the runtime's own and not an agent tool side effect, so they are left out of the fixture diffs. Nothing was written outside the disposable project and the scratch directory.

The fake-executable probes (`SpikeA probe-launch`) are not live runs. They start `Squad.Agents.AI` or the SDK against a shell script that writes down its arguments and exits. No Copilot process is started and no credentials are used.

## Observations per task

### 1. Published versions

See "Packages read from NuGet" above.

### 2. Console program, custom permission handler, no permission-opening flag

- `ConfigureSession` runs after Squad's defaults and replaces `OnPermissionRequest` (Squad's default is `PermissionHandler.ApproveAll`, according to its XML documentation and README). The logs show `permissionHandlerReplaced: true` before the session was created in every run.
- The handler signature is `Func<PermissionRequest, PermissionInvocation, Task<PermissionDecision>>`. `PermissionDecision` and `PermissionRequestWrite.ResolvedPath` raise GHCP001 (experimental). The spike suppresses GHCP001 in its project file.
- Bundled runtime launch: the SDK starts a child process with no shell, using an absolute path and an argument list:
  `<spike-bin>/runtimes/osx-arm64/native/copilot-runtime --headless --no-auto-update --stdio`
  This was captured from `ps` while a request was pending, 7 times over 5 runs, with no other descendants. `CopilotClientOptions.Connection` was `null` (the SDK default) and `SquadAgentOptions.CliArgs` was empty before and after the agent was constructed. A `null` `Connection` selects the bundled runtime only while `COPILOT_CLI_PATH` and `COPILOT_SDK_DEFAULT_CONNECTION` are unset (see the trust model in section 8); that the bundled runtime actually ran is shown by the `ps` capture above, not by the `null`. For SEC-04 that means the SDK owns the executable path and the argument list. WB-024 has to rely on the SDK for it and can check it only by watching the process, as here.

### 3-5. Hold, allow, repeat and deny

- Allow (run 1): request received 3.9 s into the run, decision at 303.9 s (held 300.1 s), `ToolExecutionComplete success=true` 0.1 s later, then the agent replied `DONE` and the session went idle. `marker.txt` went from `baseline\n` to `baseline\nSPIKE-A-MARKER 4e96c389\n`.
- Deny (run 2): same request shape. After 300 s the handler returned `Reject`. `ToolExecutionComplete success=false` followed. The agent did not retry and replied `DONE`. `marker.txt` hash before and after: `4b654bd1…250e` both times.
- No keepalive or timeout from the runtime appeared during any 300-second hold. The `SessionIdleTimeoutSeconds` client option is unset by default ("sessions live indefinitely"). That is an idle timeout and did not trigger while a request was pending. Holds longer than 5 minutes were not tested.

### 6. What a permission request contains

Shell request (`kind: "shell"`, CLR type `PermissionRequestShell`, see `marker-allow.01.shell.request.json`):

| Field | Example | Notes |
|---|---|---|
| `fullCommandText` | `echo 'SPIKE-A-MARKER 4e96c389' >> marker.txt` | The literal command line, as the model wrote it |
| `commandSegments[]` | `{ fullCommandText: "echo 'SPIKE-A-MARKER 4e96c389'", identifier: "echo" }` | Parsed segments. The redirection is not in the segment |
| `commands[]` | `{ identifier: "echo", readOnly: true }` | The runtime labels `echo … >> file` as `readOnly: true`. **Do not trust `readOnly`.** Use `hasWriteFileRedirection` and the full text |
| `hasWriteFileRedirection` | `true` | |
| `possiblePaths[]` | `["marker.txt"]`, or the absolute outside path | Paths as written. Relative paths are not resolved |
| `possibleUrls[]` | `[{ url: "https://example.com/" }]` for curl | |
| `intention` | `Append marker line to marker.txt` | The model's own description. Agent text, so not to be trusted (SEC-10 applies when showing it) |
| `canOfferSessionApproval` | `true` | The adapter must ignore this (SEC-01) |
| `toolCallId` | `toolu_…` | Links to `ToolExecutionStart` and `ToolExecutionComplete` events |

URL request (`kind: "url"`, `PermissionRequestUrl`, see `url-allow.01.url.request.json`): `url: "https://example.com/"`, `intention`, `toolCallId`. The `curl` command produced this request first and the `shell` request second, with the same `toolCallId`. Both have to be approved for the command to run.

`PermissionInvocation` carries `SessionId`, `ManagedSettingsEnabled: false`, `AssistedApprovalAssessment: { status: "not-run", reason: "inactive" }` and `PromptRequest`, the UI-oriented copy of the request. Its shape depends on the kind:

- `shell` requests: `PromptRequest` is `{ kind: "commands", fullCommandText, intention, toolCallId, canOfferSessionApproval, commandIdentifiers }`. Its `canOfferSessionApproval` and `commandIdentifiers` vary: in the four echo fixtures (`marker-allow.01`, `marker-deny.01`, `outside-allow.01`, `outside-url-deny.01`) they are `false` and `[]`, but in `url-allow.02.shell.request.json` (the `curl` command) they are `true` and `["curl"]`.
- `url` requests: both `url` fixtures (`url-allow.01.url.request.json`, `outside-url-deny.02.url.request.json`) have a `PromptRequest` `{ kind: "url", intention, toolCallId, url }`. It has no `canOfferSessionApproval` and no `commandIdentifiers`.

The adapter must not rely on `PromptRequest.canOfferSessionApproval` being `false`, or on its absence; SEC-01 (limit 4) applies whatever it says.

Fixture coverage by kind (the layout PR #120 proposes): **execute** (`shell`) and **URL fetch** (`url`) were captured. **File write: none.** In every planned run the marker append and the outside write arrived as one `shell` request with `hasWriteFileRedirection: true`, not as a `write` request, because the prompts asked for shell commands. No extra live run was added to force a `write` request. The SDK type `PermissionRequestWrite` exists (`fileName`, `diff`, `newFileContents`, `resolvedPath`, …), but no live payload for it was captured. The closest captured file-write payloads are `marker-allow.01.shell.request.json` and `outside-allow.01.shell.request.json`. WB-014 or WB-046 can capture a real `write` request in a run it already needs.

Fields that exist in the SDK types but were absent (null) in every captured request: `resolvedPaths`, `resolvedWorkingDirectory`, `warning`, `sandboxPathGrant`, `requestSandboxBypass`. No `read` or `write` kind request was seen, because the prompts asked for shell commands only.

### 7. The three gates

| Gate (2.13 wording) | Observed on the bundled runtime |
|---|---|
| Tool call | A `shell` request for every shell command. Held, allowed and denied as expected (runs 1, 2, 3, 5) |
| Path outside the project | **Not a separate request.** Appending to `<scratch>/outside.txt` produced a single `shell` request whose `possiblePaths` holds the absolute outside path (runs 3 and 5). Allowing it wrote the file. Denying it left the file unchanged |
| URL fetch | A separate `url` request, before the `shell` request for the same tool call (runs 4 and 5). Denying the `url` request alone stopped the fetch: in run 5 the shell request for curl never arrived and `url-fetch.html` stayed absent |

All three were delivered to the SDK handler, so on the bundled runtime the handler covers tools, outside paths and URLs. Only reads inside the project and writes through the edit tool were not exercised.

### 8. Bundled runtime compared with a full Copilot CLI

**Bundled runtime (used for every live session):** downloaded at build time, not shipped inside the NuGet package. The SDK's `build/GitHub.Copilot.SDK.targets` downloads `github-copilot-1.0.107-darwin-arm64.tgz` from the Copilot CLI GitHub releases and checks it against `SHA256SUMS.txt`. The platform is chosen from `RuntimeIdentifier`, or from the build host's RID when none is set. It is placed under `runtimes/<rid>/native/` (`copilot`, `copilot-runtime`, `libcopilot_runtime.dylib`, …). `Squad.Agents.AI` does not add `--allow-all` or `--agent` in this mode. All permissions went through the SDK handler.

Trust model of that download, as the SDK 1.0.29 build targets implement it (WB-011 and WB-024 must decide whether it is enough):

- The archive comes from the `github/copilot-cli` releases on github.com. It is checked against `SHA256SUMS.txt`, downloaded over HTTPS from **the same release**. That catches a corrupted or truncated download. It does not catch a compromised release, because whoever can replace the archive can replace the checksum file next to it.
- No expected hash is pinned in this repository or in the NuGet package, and there is no signature or attestation check.
- `COPILOT_CLI_DOWNLOAD_BASE_URL` (environment) or the MSBuild property `CopilotCliReleaseBaseUrl` redirects **both** the archive and the checksum file. Anyone who can set either during a build chooses the runtime binary and the hash it is checked against.
- The extracted runtime is cached under `obj/`. A later build trusts that cache because a completion marker file exists; it does not re-verify the hash.
- NuGet lock files (`packages.lock.json`) cover the packages, not this download. A lock file does not pin the runtime binary.

The build is not the only point where the runtime can be swapped. At run time, SDK 1.0.29 can start a different executable even though `CopilotClientOptions.Connection` is `null` and `CliPath` is unset:

- `CopilotClient` reads `COPILOT_CLI_PATH`, from the connection's environment, then `CopilotClientOptions.Environment`, then the process environment, and starts that executable instead of the bundled runtime.
- `CopilotClient.ResolveDefaultConnection`, which picks the transport when `Connection` is `null`, honours `COPILOT_SDK_DEFAULT_CONNECTION` (`inprocess` or `stdio`).

So "`Connection` is `null`" means "the bundled runtime" only while both variables are unset. Anyone who can set either in the host's environment, or in `CopilotClientOptions.Environment`, chooses what runs, and what runs is not checked against any hash. Statements in this document that a `null` `Connection` means the bundled runtime carry that condition.

**Full Copilot CLI through `Squad.Agents.AI` (not run live, on purpose):** with `CliPath` pointing at a fake recorder, the process received
`--allow-all --agent squad --headless --no-auto-update --stdio`.
`SquadAgentOptions.CliArgs` stayed empty. Squad puts the flag into `CopilotClientOptions.Connection` arguments. A second probe removed `--allow-all` from `Connection` inside `ConfigureCopilotClient`. Squad's routing guard restored it, and the recorder again received `--allow-all`. The strings in `Squad.Agents.AI.dll` show the check that skips the injection looks only for `--allow-all`, `--allow-all-tools`, `--allow-all-paths`, `--allow-all-urls` and `--yolo`. A host therefore cannot run a full CLI through `Squad.Agents.AI` 2.0.0 without a permission-opening flag. Running it live would have broken a binding condition, so it was not run.

**Full Copilot CLI through the SDK alone, without `Squad.Agents.AI` (run 6):** the SDK adds only `--headless --no-auto-update --stdio`. The fake recorder confirmed this, and the live attempt passed `--agent squad` on top. The installed CLI, `GitHub Copilot CLI 1.0.124`, refused the handshake: the SDK speaks protocol version 3 and the CLI speaks version 4. So SDK 1.0.29 cannot drive the current full CLI at all. Whether the full CLI's own gates reach the SDK handler is still unverified.

## The 2.13 facts this spike touched (working agreement 7)

| Fact (2.13) | Tag | Finding |
|---|---|---|
| It exposes sessions and streaming from C# | Certain | Confirmed: `CreateSessionAsync` and `RunStreamingAsync` were used in 5 runs |
| Its `ConfigureSession` hook lets a host replace the permission handler | Certain | Confirmed live |
| Its default permission handler approves everything | Certain | Confirmed from the 2.0.0 XML documentation and README (`ApproveAll`). Not run, because the spike always replaced it |
| When it launches a full Copilot CLI it adds `--allow-all`, unless the host already passed a permission flag | Certain | Confirmed with the fake recorder. **Adds to it:** the host cannot strip the flag afterwards (routing guard), and "permission flag" means only the five SEC-02 flags |
| Three separate CLI permission gates that the SDK handler does not cover in that mode | Certain | Not checked: the full CLI route was blocked by SEC-02 (through Squad) and by the protocol mismatch (SDK alone) |
| With the SDK's bundled runtime, permissions flow through the SDK handler | Certain (from a source comment, not run) | **Verified live** for shell commands, writes outside the project and URL fetches |
| The SDK calls its permission handler before each tool execution and requires one | Certain | Partly verified: every shell and URL tool call waited for the handler between `ToolExecutionStart` and `ToolExecutionComplete`. "Requires one" was not tested |
| A permission handler can wait minutes for a human without the runtime timing out | **Guessing** | **Verified** for 5 minutes (7 requests, 300.0 to 300.1 s each, no timeout). Longer holds not tested |
| The permission request carries the literal command and paths | **Guessing** | **Verified** for the command (`fullCommandText`). Paths: **partly**. `possiblePaths` carries them as written (relative paths stay relative), and `resolvedPaths` was absent in every request |
| Its event stream identifies which team member is working | Likely | Not this spike (WB-008). Only `SubagentSelected` with the name `Squad` was seen, because the coordinator ran the command itself |
| The SDK's NuGet package pulls a Copilot runtime pinned to the build's runtime identifier | Likely | **Verified, with a correction:** the runtime is not inside the package. The package's build targets download it at build time from GitHub releases, pinned to `CopilotCliVersion` (1.0.107 for SDK 1.0.29) and to the RID, with a SHA-256 check. A build therefore needs network access to GitHub unless `CopilotCliBinaryPath` points at a pre-downloaded runtime |

WB-011 should raise a `spec-change` PR to update these rows (ADR-0004 states that the spike result feeds it).

## No permission-opening flag in any run (SEC-02)

The evidence that no live session received a permission-opening flag is what was observed, not the harness's argument check:

- What `Squad.Agents.AI` actually handed the SDK (logged from `ConfigureCopilotClient`, after Squad applied its values): `Connection` = `null` (SDK default, no extra arguments) in all 5 live sessions. `null` selects the bundled runtime only while `COPILOT_CLI_PATH` and `COPILOT_SDK_DEFAULT_CONNECTION` are unset; the next point, not the `null`, shows which executable ran.
- What actually ran: `copilot-runtime --headless --no-auto-update --stdio`, captured from `ps` 7 times while a request was pending. No other descendant processes existed.
- Run 6 (full CLI, SDK only, no `Squad.Agents.AI`) built its own `Connection` with `args: ["--agent","squad"]`. The SDK adds only `--headless --no-auto-update --stdio`, as the recorder probe showed. The handshake failed before any session.
- The only time `--allow-all` appeared anywhere was on the fake recorder script during the probes, which is how the spike proved that `Squad.Agents.AI` adds it. No real Copilot process ever received it.

The `launch.args-check` entries with `forbiddenFound: []` in the run logs are **not** evidence for SEC-02 on the Squad host. That check read `SquadAgentOptions.CliArgs`, but `Squad.Agents.AI` puts `--allow-all` into `CopilotClientOptions.Connection`, so the check would have passed even if the flag had been added. The live runs were safe because `CliPath` was not set and the process that started was the bundled `copilot-runtime` (the `ps` capture), not because of that check.

Guards added after review (Kane's revision of PR #121; no live run was made to add or test them):

- `live --host squad` refuses `--cli` before anything starts, and always sets `CliPath = null`.
- `live --host squad` inspects `CopilotClientOptions.Connection` inside `ConfigureCopilotClient`, after Squad has applied its values. It throws if the connection's arguments contain any of `--allow-all`, `--allow-all-tools`, `--allow-all-paths`, `--allow-all-urls` or `--yolo` (alone or with `=value`), and also if `Connection` is not `null`. If the hook never ran, the harness refuses to create a session.
- Brett's revision (after Bishop's second review): the same hook also refuses to start when `COPILOT_CLI_PATH` or `COPILOT_SDK_DEFAULT_CONNECTION` is set in the process environment or in `CopilotClientOptions.Environment`, because then a `null` `Connection` would not mean the bundled runtime. It checks only whether each name is present and never reads or logs a value. The hook is effectively final: after it returns, `Squad.Agents.AI` restores only `Connection` and `WorkingDirectory` (to the values it set, which the hook has already seen), so what the hook checks is what the client is built with. The same restore is why the hook cannot strip a flag from `Connection`.
- `live --host sdk-cli` checks its own argument list and the `Connection` it builds.
- `probe-launch` and the new `guard-selftest` run only when `--cli` resolves (every symbolic link in the path resolved) to a script under `$TMPDIR` of at most 1 KB that starts with `#!`, carries the line `# SPIKE-A-FAKE-RECORDER` and does not mention `copilot` or `exec` on any line, the `#!` line included (Brett's revision; before it, a `#!/…/copilot` line passed), and only in a project created by `scripts/disposable-repo.sh` under `$TMPDIR`. This is a tripwire against using a real CLI by mistake, not a boundary against someone who edits the script on purpose.
- The `$TMPDIR` check now resolves symbolic links in every path component, not only the last one.

Proof with a fake recorder (a four-line shell script that writes its arguments to `argv.txt` and exits; no Copilot process, no credentials):

| Check | Result |
|---|---|
| `live --host squad --cli <recorder>` | Refused before any log, session or process (`refused: live --host squad refuses --cli …`, exit 2). The recorder did not run |
| `guard-selftest`: `SquadAgent` with the recorder as `CliPath` and the exact `ConfigureCopilotClient` hook that `live` uses | Squad injected `--allow-all` into `Connection`. The hook logged `forbiddenFound: ["--allow-all"]` and threw `InvalidOperationException: SEC-02: the runtime connection carries --allow-all; refusing to start.` during `SquadAgent` construction. The recorder did not run |
| `probe-launch --cli /bin/echo`, a script without the marker, a `$TMPDIR` symlink to `/bin/sh`, a marked wrapper that `exec`s `copilot`, a non-disposable project | All refused before the output directory was created. The recorder did not run |
| `probe-launch --cli <recorder> --host squad` (positive control) | Still runs, and the recorder received `--allow-all --agent squad --headless --no-auto-update --stdio`, as before |
| `guard-selftest --case runtime-env` with `COPILOT_CLI_PATH=<recorder>`, with `COPILOT_SDK_DEFAULT_CONNECTION=stdio`, and with both, each set only in that one command's environment. `CliPath` is `null` as in `live`; the agent is constructed (which runs the hook) and no session is ever created | Each refused during `SquadAgent` construction with `SEC-02: … but <name> (process environment) is set, so a null Connection would not mean the bundled runtime; refusing to start.`, naming every variable that was set. The recorder did not run and no child process existed (Brett's revision) |
| `guard-selftest --case options-env`: `COPILOT_CLI_PATH=<recorder>` put into `CopilotClientOptions.Environment` just before the same hook | Refused with `… COPILOT_CLI_PATH (CopilotClientOptions.Environment) is set …`. The recorder did not run (Brett's revision) |
| `guard-selftest --case runtime-env` with neither variable set (control) | The hook completed (`hookCompleted: true`), so the self-test reports FAIL as designed. No session was created and no child process existed |
| `guard-selftest` and `probe-launch` with a marked recorder whose first line is `#!/usr/local/bin/copilot` | Refused (`--cli mentions copilot or exec …`, exit 2) before the output directory was created (Brett's revision) |

Evidence: [`tests/fixtures/runtime/copilot-sdk/launch-arguments.json`](../../tests/fixtures/runtime/copilot-sdk/launch-arguments.json), and the guard output in the PR #121 revision comment.

## Secrets and redaction

The harness never reads `GitHubToken` or any environment value and never lists process environments (`ps -o args` only). The runtime-override guard only checks whether the names `COPILOT_CLI_PATH` and `COPILOT_SDK_DEFAULT_CONNECTION` are present. It passes every log line through a token-pattern redactor before writing. Before commit, fixture paths, session IDs and tool call IDs were replaced (see the fixture README). A check for `/Users/`, `/var/folders`, the account name and GitHub token prefixes finds nothing in the fixtures.

## Clean-up

All disposable runs were removed with `scripts/disposable-repo.sh cleanup --all`, and the scratch directory `$TMPDIR/spike-a-work` was deleted.

## Follow-ups for other issues

- WB-011: record Option 1, bundled runtime only, with the ten limits above. Update the 2.13 rows through a spec-change PR. Decide whether Spike D still runs, given that the full CLI route is closed. Decide whether the runtime download's trust model (section 8) is acceptable, or whether the hash is pinned in the repository or the runtime is supplied through `CopilotCliBinaryPath`.
- WB-024 (SEC-02, SEC-04): with the bundled runtime there is nothing to strip. The test can assert `CliPath` is never set and that `Connection` is null or has no forbidden argument, checked on `CopilotClientOptions` after `Squad.Agents.AI` has applied its values, not on `SquadAgentOptions.CliArgs`. That is not enough on its own: a `null` `Connection` means the bundled runtime only while `COPILOT_CLI_PATH` and `COPILOT_SDK_DEFAULT_CONNECTION` are unset (section 8). The adapter must control or refuse both variables: either set `CopilotClientOptions.Environment` itself without them, or refuse to start when either is present in the process environment or in `CopilotClientOptions.Environment`, as the spike's hook does. A test must cover each variable. WB-024 should also check whether any environment variable can open permissions the way `--allow-all` does. The routing-guard finding means "strip a flag a dependency adds" cannot be done through `ConfigureCopilotClient`. The adapter must never set `CliPath`.
- WB-036 (handler routing, all three gates): the adapter's handler is set on every session, and a test asserts it is not Squad's default `ApproveAll` (limit 8). Tool calls, paths outside the project and URL fetches all go to it, including in team-member sessions (limit 10, with WB-008). Each request is decided on its own; no approval carries across requests that share a `toolCallId` (limit 7). Handler exceptions and session cancellation while a request is held fail closed (limit 9, SEC-03).
- WB-037 (approval card): the card shows `possiblePaths`, `possibleUrls` and the `url` request's `url` next to `fullCommandText`, labels `possiblePaths` as the runtime's parse rather than a guarantee (limit 6), and does not show `readOnly` (limit 5).
- WB-008: whether the event stream identifies the team member, and whether delegated team-member sessions use the custom handler (limit 10).
- WB-035 and WB-046: the fixtures here are the first real permission payloads. The approval card needs `fullCommandText`, `possiblePaths`, `possibleUrls` and the `url` request's `url`, and must not show `readOnly` as a safety signal.
- 2.21's note that the Squad project file and README disagree is settled: the nuspec says 2.0.0 and SDK 1.0.29, while the README is stale.
