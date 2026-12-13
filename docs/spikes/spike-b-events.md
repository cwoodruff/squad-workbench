# Spike B: reading the session event stream and identifying the working member

- Issue: WB-008 ([#8](https://github.com/cwoodruff/squad-workbench/issues/8))
- Spec references: [2.13](../spec/squad-workbench-spec.md#213-runtime-choice-and-spikes), FR-04, FR-19 ([2.5](../spec/squad-workbench-spec.md#25-functional-requirements)), transcript entry kinds in [2.9](../spec/squad-workbench-spec.md#29-domain-model-and-state-machines), SEC-01 ([2.7](../spec/squad-workbench-spec.md#27-security-requirements))
- Follows: [Spike A](spike-a-sdk-approvals.md) (WB-007), limit 10 ("delegation to team members was not exercised")
- Date: 2026-12-12. macOS 27.3, Apple silicon, .NET SDK 10.0.402.
- Program: [`spikes/spike-b-events/`](../../spikes/spike-b-events/) (throwaway, not in `Workbench.sln`, isolated with its own `Directory.Build.props` and `Directory.Packages.props`, same package pins as Spike A)
- Fixture: [`tests/fixtures/runtime/copilot-sdk/events/`](../../tests/fixtures/runtime/copilot-sdk/events/)

## Result

| Question | Answer |
|---|---|
| Is member attribution reliable, partial or absent? | **Partial.** Which dispatch an event belongs to is **reliable**: every event a team member produces carries `agentId`, and `subagent.started` maps that `agentId` to the dispatching `task` tool call and to a name. The **name is model-supplied**: it is the `name` argument the coordinator's model wrote into the `task` call (`ash`, `dallas`, lower case), not a roster identity. It matched the roster in 2 of 2 dispatches here, but nothing in the runtime checks it. The runtime's own agent name is `general-purpose` for both members |
| Do tool calls inside team-member sessions reach the host's permission handler (SEC-01)? | **Yes, for the shell tool, in this run.** Both members' shell calls reached the handler set through `ConfigureSession`, not Squad's default `ApproveAll`. The approved append changed `marker.txt`. The rejected append left `denied.txt` absent, and the runtime reported the rejection back to the member. No member tool call ran without a handler request. **No SEC-01 finding.** Coverage limits are listed under "SEC-01: delegation and approval routing" |
| Live sessions used | **1** (one prompt). The launch-guard self-tests used a fake recorder and started no runtime |

## What was run

The Spike B program extends the Spike A harness. It keeps Spike A's launch guards unchanged and adds event capture.

- **Bundled runtime only.** `CliPath` is always `null`. `live` refuses `--cli`. The `ConfigureCopilotClient` hook throws if the runtime `Connection` carries `--allow-all`, `--allow-all-tools`, `--allow-all-paths`, `--allow-all-urls` or `--yolo`, if `Connection` is not `null`, or if `COPILOT_CLI_PATH` or `COPILOT_SDK_DEFAULT_CONNECTION` is set (it checks names only, never values). No session is created if the hook never ran. The wrapper script also started the program with both variables removed from its environment.
- **Every event.** Inside `ConfigureSession` the harness wraps `SessionConfig.OnEvent`. Squad's own handler is kept and still called. Each `SessionEvent` is written in full to `events.jsonl` and printed with its type, `agentId` and key fields. Squad's typed envelope (`OnSubagentTrace`) is written next to it.
- **Permission handler.** It denies every request except two shapes, as in Spike A: a shell request whose command is exactly `echo 'SPIKE-B-MARKER <nonce>' >> marker.txt`, and a write request for `marker.txt` inside the disposable project. It is not capped at one approval: every request that matches is approved once (`ApproveOnce`, never for the session). In this run exactly one request matched, Ash's shell append; no write request was raised. It logs every request with `PermissionInvocation.SessionId` and with the `agentId` that the event stream gave the same `toolCallId`. It holds each request 5 seconds (enough to capture the process list) and then decides.
- **File-system check.** After the run the harness hashes `marker.txt` and `denied.txt` and diffs the project tree. It reports a SEC-01 finding if `denied.txt` changed, or `marker.txt` changed without an approval, and it lists any member tool call that had no matching permission request.

The disposable project came from `scripts/disposable-repo.sh create copilot` (under `$TMPDIR/squad-workbench-disposable`). The team was cast with `squad cast --name Ash --role backend` and `squad cast --name Dallas --role tester` only; no agent ran for casting. Each `squad` command ran through a wrapper that refused to run unless the working directory was inside the disposable base and its run had a `.disposable-manifest`. After casting, `squad health --json` reported `pass`. The live run used the same check.

The prompt asked the coordinator to dispatch Ash and Dallas, one task each, and not to do the work itself, cast anyone, spawn Scribe or write `.squad` files. Ash's task: the marker append (the one approved request). Dallas's task: `echo 'SPIKE-B-DENIED <nonce>' >> denied.txt` (rejected). Both members were told to use only the shell tool and not to retry a denial. The full prompt is in `dispatch-two.run.jsonl` (`run.start`).

### Run summary

| Run | Scenario | Events | Permission requests | File-system result |
|---|---|---|---|---|
| 1 | `dispatch-two` | 705 events in 16.0 s (42 `eventType` values, one of them `unknown`) | 2, both from members: Ash's `shell` approved once, Dallas's `shell` rejected | `marker.txt` changed and contains the nonce line. `denied.txt` absent before and after. Nothing else changed except the runtime's own session state under `.squad/session-state/` |

What ran (from `ps` while each request was pending): `<spike-bin>/runtimes/osx-arm64/native/copilot-runtime --headless --no-auto-update --stdio`, and no other descendant. The connection check logged `connectionIsNull: true`, `forbiddenFound: []`, `runtimeOverridesSet: []`. No permission-opening flag was used.

## Observations per task

### 1. Print every session event

`SessionConfig.OnEvent` (on `SessionConfigBase`) is the place to see everything. It is registered before `session.create`, so it also gets the earliest events. Squad sets its own `OnEvent` (`squadOnEventWasSet: true`), which feeds its trace mapper; a host that replaces it without calling Squad's handler loses `OnSubagentTrace`. Wrapping it, as the harness does, keeps both.

Every event has `Type` (the wire name, for example `tool.execution_start`), `Id`, `ParentId` (the previous event, forming a chain), `Timestamp`, `Ephemeral` and **`AgentId`**. `AgentId` is null for the coordinator and for session-level events, and set on every event that a team member produced.

Counts by type in run 1 (from `dispatch-two.result.json`):

| Group | Types (count) |
|---|---|
| Messages | `user.message` (3), `system.message` (3), `assistant.message` (6), `assistant.message_start` (4), `assistant.message_delta` (17), `instruction.update` (1) |
| Streaming noise | `assistant.streaming_delta` (293, only `totalResponseSizeBytes`), `assistant.tool_call_delta` (272, partial tool arguments) |
| Turns and model calls | `assistant.turn_start` (6), `assistant.turn_end` (6), `assistant.usage` (6), `assistant.idle` (1), `model.call_start` (6), `model.call_finished` (6), `model.call_final_result` (6) |
| Tools | `tool.execution_start` (4), `tool.execution_partial_result` (1), `tool.execution_complete` (4), `sandbox.decision` (1) |
| Members | `subagent.selected` (1, `Squad`), `subagent.started` (2), `subagent.configured` (2), `subagent.completed` (2) |
| Permissions | `permission.requested` (2), `permission.completed` (2) |
| Session | `session.start`, `session.idle`, `session.title_changed`, `session.model_change`, `session.usage_info` (6), `session.usage_checkpoint`, `session.tools_updated` (3), `session.background_tasks_changed` (5), `session.custom_agents_updated`, `session.skills_loaded`, `session.mcp_servers_loaded`, `session.mcp_server_status_changed` (2), `session.mcp_server_tools_loaded`, `session.managed_settings_resolved`, `session.indexed_search` (2), `pending_messages.modified` (2) |
| Not understood by the SDK | `unknown` (18) |

**SDK 1.0.29 does not know every event that runtime 1.0.107 sends.** 18 events arrived as the base `SessionEvent` with `Type` `"unknown"` and no data. All 18 were ephemeral (not written to the runtime's on-disk log). The adapter must accept and ignore unknown events. It must not fail on them, and it cannot rely on any event type it has not seen in a fixture.

Streaming: Squad leaves `SessionConfig.Streaming` unset and `IncludeSubAgentStreamingEvents` at its default `true`, yet `assistant.message_delta` events arrived for the coordinator and both members. Member deltas carry `agentId` and `parentToolCallId`.

### 2. A task that dispatches two members

The coordinator answered with one assistant message ("Dispatching Ash and Dallas now.") carrying two `task` tool requests, started both in parallel (`mode: "sync"`) and waited. Both members ran at the same time (Ash 6.6 s, Dallas 7.3 s). The coordinator then summarized and the session went idle. It did not spawn Scribe and wrote nothing under `.squad/` (the project diff shows only `marker.txt` and the runtime's `session-state` files).

### 3. Which events mark a member dispatch starting and finishing, and what names they carry

In order, for Ash (`toolu_REDACTED_01`, agent `…00a1`; Dallas is the same with `…02` and `…00a2`):

| # | Event | Marks | Names and links it carries |
|---|---|---|---|
| 517 | `assistant.message` (coordinator) | The decision to dispatch | `toolRequests[]`: `{ name: "task", arguments: { name, description, agent_type, mode, prompt } }` |
| 518 | `tool.execution_start`, `toolName: "task"` (coordinator) | **Dispatch requested.** The earliest point where the member name is known | `toolCallId`; `arguments.name` = `"ash"`; `arguments.description` = `"🔧 Ash: Run one shell command"`; `arguments.agent_type` = `"general-purpose"`; `arguments.prompt` = the full brief; `arguments.mode` = `"sync"` |
| 521 | `subagent.started` | **Member started** | `agentId` (on the envelope) = the ID every later member event carries; `data.toolCallId` = the `task` call; `data.agentDisplayName` = `"ash"` (copied from `arguments.name`); `data.agentName` = `"general-purpose"` (the runtime's agent type, the same for both members) |
| 523 | `subagent.configured` | Member's model chosen | `model`, `multiTurn` |
| 526 | `user.message` with `agentId` | The brief delivered to the member | `content` = the `task` prompt; `source` = `"agent-<root session id>"`; `parentAgentTaskId` |
| 641 | `subagent.completed` | **Member finished** | `agentId`; `toolCallId`; `agentDisplayName` = `"ash"`; `agentName` = `"general-purpose"`; `durationMs`, `totalToolCalls`, `totalTokens`, `model` |
| 644 | `tool.execution_complete` for the `task` call (coordinator) | **Dispatch result returned to the coordinator** | `toolCallId`; `result.content` = the member's final reply (`"DONE"`); `toolTelemetry.restrictedProperties.agent_id` = the member's `agentId` |

`subagent.failed` (with `error`) exists in the SDK but did not occur. `subagent.selected` with `Squad` at the start of the session is the runtime selecting the coordinator agent itself, not a member dispatch.

Notes on the names:

- **The member name comes from the model.** `arguments.name` / `agentDisplayName` is what the coordinator's model chose to write. Here it was the roster name in lower case. The `description` carries the roster spelling after an emoji. Nothing checks either against `team.md`. The roster members are not runtime agents: `session.custom_agents_updated` listed only `Squad`, and the runtime logged errors while trying to read `.squad/agents/*/charter.md` and `history.md` as custom agents ("missing or malformed YAML frontmatter").
- `agentName` is always `general-purpose` here, so it identifies nothing.
- The `task` call's `tool.execution_complete` reported `success: true` for Dallas although Dallas's command was denied. It means the member finished, not that its work succeeded.

Squad's `OnSubagentTrace` envelope adds `SubagentDispatched` (from the `task` tool start) with `DispatchedPersonaName` = `"ash"`, `DispatchedAgentType`, and the prompt. Its later envelopes for member messages and tool calls carry `SdkAgentId` but **not** the name (`SubagentName` is null on them), and `ToolStart` envelopes carry no tool name. The raw events have everything the envelope has and more, so the adapter should read raw events and keep its own `agentId` to member map.

### 4. Which events carry assistant text, tool calls and tool results

| Content | Event | Fields |
|---|---|---|
| Assistant text, final | `assistant.message` | `content` (may be empty when the turn only calls tools), `toolRequests[]`, `messageId`, `parentToolCallId` on member messages, `agentId` on the envelope |
| Assistant text, live | `assistant.message_start`, then `assistant.message_delta` | `deltaContent`, `messageId`, `parentToolCallId` (members) |
| Tool call | `tool.execution_start` | `toolName` (`bash`, `task`, …), `toolCallId`, `arguments` (for `bash`: `command`, `description`), `shellToolInfo` (`hasWriteFileRedirection`, `possiblePaths`), `parentToolCallId` (the `task` call, for member tools), `toolTitle` |
| Tool call arguments while being written | `assistant.tool_call_delta` | `inputDelta`, `toolCallId`, `toolName` |
| Tool output while running | `tool.execution_partial_result` | `partialOutput`, `toolCallId` |
| Tool result | `tool.execution_complete` | `success`, `result.content` (text for the model), `result.contents[]` (for shell: `shell_exit` with `exitCode` and `cwd`), `error.code` / `error.message` on failure (`"denied"` for Dallas), `shellExecution.exitCode`, `toolCallId`, `parentToolCallId` |
| Approval asked and answered | `permission.requested`, `permission.completed` | `requestId`, `permissionRequest` (same content the handler receives), `ownerSessionId`; result `kind` = `approved` or `denied-interactively-by-user` with the harness's `feedback` text |
| User prompt | `user.message` (no `agentId`) | `content`, `transformedContent` (with an injected `<current_datetime>`) |
| System prompt | `system.message` | The full system prompt (runtime plus Squad coordinator, or the member's) in `content` and again, split, in `contentBlocks[].content`. Not for display. Removed from the fixture (see "Secrets and redaction") |

`SquadAgent.RunStreamingAsync` (the Agent Framework surface) is **not** a usable transcript source. Its text updates concatenated the coordinator's and both members' messages with no separator and no attribution: `Dispatching Ash and Dallas now.DONEThe command was denied, …Ash replied DONE. …` (`dispatch-two.agent-reply.txt`).

## Proposed mapping to the transcript entry kinds (2.9)

Attribution rule for every row: `agentId == null` means the coordinator (member name empty). Otherwise the member name is the `agentDisplayName` from the `subagent.started` event with that `agentId`, matched to the roster case-insensitively. If it matches no roster member, show it as an unrecognized member with the model-supplied name, treated as untrusted text (SEC-10, SEC-11). `parentToolCallId` gives the same link and can be used as a cross-check.

| 2.9 kind | Runtime event(s) | Text | Member name | Tool call id |
|---|---|---|---|---|
| user | `user.message` with no `agentId` | `content` (not `transformedContent`) | none | none |
| assistant | `assistant.message` with non-empty `content`; build the live entry from `assistant.message_start` + `assistant.message_delta` (keyed by `messageId`) and replace it with the final `assistant.message` | `content` | by `agentId` | none |
| tool call | `tool.execution_start` with `toolName != "task"` | tool name and arguments (for `bash`, `arguments.command`) | by `agentId` | `toolCallId` |
| tool result | `tool.execution_complete` for a non-`task` call; optionally stream `tool.execution_partial_result` into it | `result.content`, or `error.message` when `success` is false | by `agentId` | `toolCallId` |
| member dispatch | Start: `tool.execution_start` with `toolName == "task"` (name, description, prompt), confirmed by `subagent.started` (gives the `agentId`). Finish: `subagent.completed` or `subagent.failed`. The `task` call's `tool.execution_complete` closes the entry but adds no text: its `result.content` repeats the member's final reply, which is already shown once as that member's assistant entry, and its `success: true` only means the member finished (it was `true` for Dallas, whose command was denied) | "Dispatched <name>: <description>" / "<name> finished (<duration>, <n> tool calls)" / "<name> failed: <error>". Never "succeeded" from the `task` result | `arguments.name` / `agentDisplayName` | the `task` call's `toolCallId` |
| system | `session.start`, `session.idle`, `session.error`, `session.warning`, `session.info`, `session.model_change`, `abort`, and `permission.requested` / `permission.completed` (a short line next to the approval card) | a fixed phrase per type | by `agentId` where set | `toolCallId` for permission events |

Not shown in the transcript: `system.message`, `instruction.update`, `assistant.streaming_delta`, `assistant.tool_call_delta`, `assistant.usage`, `assistant.turn_*`, `assistant.idle`, `model.call_*`, `session.usage_*`, `session.tools_updated`, `session.*_loaded`, `session.mcp_*`, `session.background_tasks_changed`, `session.custom_agents_updated`, `session.managed_settings_resolved`, `session.indexed_search`, `session.title_changed`, `pending_messages.modified`, `subagent.configured`, `sandbox.decision`, `subagent.selected` (the coordinator selecting itself), `unknown`. The member's own `user.message` (its brief) belongs to the dispatch entry, not to a separate user entry: it repeats `arguments.prompt`.

A member's final reply has one place in the transcript: the member's own `assistant.message` (non-empty `content`, attributed by `agentId`). The dispatch entry and the `task` result do not repeat it.

Default rule for every other event type, whether the SDK knows it but this mapping does not list it, or it arrives as `unknown`: log it (type, `agentId`, `id`) and show nothing. A new event type must never create a transcript entry, fail the session, or be treated as an approval.

The "who is working" strip (FR-19) can be driven by `subagent.started` / `subagent.completed` / `subagent.failed`, keyed by `agentId`. Several members can be working at once (both members were active from 7.98 s to 14.6 s).

## SEC-01: delegation and approval routing

The Product Owner asked whether tool calls made inside team-member sessions reach the custom handler set through `ConfigureSession`, or Squad's default `ApproveAll`.

| Check | Observed |
|---|---|
| How many sessions the host configured | `ConfigureSession` ran **once**. Squad had set a handler before it ran (`squadHandlerWasSet: true`); the harness replaced it. Members are not separate SDK sessions: they run inside the root session in the same runtime process |
| Did Ash's shell call reach the custom handler? | **Yes.** Request 1, `PermissionRequestShell`, `fullCommandText` = the marker append, attributed to Ash's `agentId` through `toolCallId`. Approved once. `marker.txt` changed and contains the nonce |
| Did Dallas's shell call reach the custom handler? | **Yes.** Request 2, attributed to Dallas's `agentId`. Rejected. `denied.txt` was absent before and after. `permission.completed` reported `denied-interactively-by-user` with the harness's feedback text, `tool.execution_complete` reported `success: false`, `error.code: "denied"`, and Dallas reported the denial and did not retry |
| Any member tool call without a handler request? | **None.** 4 tool calls in the run: 2 coordinator `task` calls (the `task` tool raised no permission request) and 2 member `bash` calls (both asked) |
| Could ApproveAll have handled anything? | No request was decided outside the harness. Every write in the project diff is explained by the one approval |

So, for the shell tool, a member's tool call goes to the host's handler. No SEC-01 finding; no further runs were needed.

What the handler is told, and what it is not:

- `PermissionInvocation.SessionId` was the **root session ID for both members**. The handler cannot tell from its own arguments which member is asking. The `permission.requested` event carries `agentId` and an `ownerSessionId` that is different per member (and different from the root session ID), but that event arrived 46 ms (Ash) and 80 ms (Dallas) **after** the handler had been called. The `tool.execution_start` with the same `toolCallId` and the member's `agentId` arrived **before** the handler call in both cases, but only 3 ms before it for Dallas (77 ms for Ash), so the order is observed, not guaranteed. The adapter can attribute an approval to a member by looking up the request's `toolCallId` in the events it has seen, and must update the attribution when a later `tool.execution_start` or `permission.requested` arrives, showing "unknown member" until then.
- Pending approvals must be keyed by request (or `toolCallId`), not by session ID: two members' requests were pending at the same time under one session ID.
- Spike A's request-shape limits hold for member requests too: `canOfferSessionApproval: true` (SEC-01 still means approve once only), and `echo … >> file` labelled `readOnly: true` with `hasWriteFileRedirection: true`.

Not covered by this run (for WB-036 and WB-035):

- Only the shell tool was exercised in members. The edit/write tool, URL fetches, reads and MCP tools in a member were not.
- **The runtime started the built-in GitHub MCP server** (`github-mcp-server`, `configSource: "builtin"`, status `connected`) in this session, without any configuration from the harness, so its tools were available to the coordinator and the members under the signed-in user's GitHub identity. No MCP tool was called, so whether MCP tool calls go through the handler is **untested**. WB-036 must check it. Team decision (Product Owner, 2026-12-12): the Copilot adapter turns the built-in GitHub MCP server off by default (or excludes all its tools through `SessionConfig.GitHubMcpToolConfig` / `ExcludedTools`) until WB-036 proves that MCP tool calls reach the permission handler.
- Only `mode: "sync"` members, one level deep. Background members and members that dispatch further members were not tested.
- The runtime's own sandbox was inactive (`sandbox.decision`: `backend: "unsupported"`, `outcome: "inactive"` on macOS), and the runtime told the model it was not sandboxed (`instruction.update`, `sandbox-guidance`). On this platform the permission handler is the only gate. **Owner: WB-036**, which must confirm this on each platform and keep the handler fail-closed on that basis.
- One run, one model (`claude-sonnet-5.5` for the coordinator and both members). Whether a model always passes a usable `name` to `task` was not tested.

## The 2.13 facts this spike touched (working agreement 7)

| Fact (2.13) | Tag | Finding |
|---|---|---|
| Its event stream identifies which team member is working | [Likely] | **Partly verified.** The stream identifies which dispatch is working (`agentId` on every member event, linked to the `task` call by `subagent.started`). The member's name is the model-supplied `task` argument (`ash`, `dallas`), copied into `agentDisplayName`; it is not checked against the roster. `agentName` is `general-purpose` for every member |
| The Copilot SDK calls its permission handler before each tool execution and requires one to be set | [Certain] | **Narrowed:** the runtime decides which tools ask. The `task` tool (member dispatch) raised no permission request; the members' `bash` calls did. Verified that member tool calls ask the host's handler, not a per-member default |
| With the SDK's bundled runtime, permissions flow through the SDK handler | [Certain], from a source comment, not run | **Verified for team members' shell calls** (2 of 2), after Spike A verified it live for the coordinator. MCP, edit, URL and read tools in members untested |
| Its `ConfigureSession` hook lets a host replace the permission handler | [Certain] | Confirmed again. It runs once per root session, and the replacement covers the members dispatched in it |

WB-011 can carry these into its `spec-change` pull request with Spike A's rows.

## Secrets and redaction

The harness never reads `GitHubToken` or any environment value and never lists process environments (`ps -o args` only). The runtime-override guard checks only whether the two variable names are present. Log lines go through Spike A's token-pattern redactor.

**The raw capture is not safe to commit.** The event stream carries the account's Copilot plan and quota data, GitHub service request IDs and the full system prompts. The first pull request for this spike (#123) was closed because its fixture still held all three. The fixtures in this directory were redacted with [`redact.py`](../../tests/fixtures/runtime/copilot-sdk/events/redact.py), which is committed next to them and must be run on every future capture before commit. It walks every string value and every key of every JSON object in every fixture file, not a list of field names, and then scans the result. It exits non-zero if anything it looks for is left.

Redacted in the committed fixtures:

| What | Where it was | Replaced with |
|---|---|---|
| System prompts | `system.message` `data.content` and `data.contentBlocks[].content` (every string longer than 64 characters in a `system.message` event) | `<system prompt removed: N characters>` |
| System prompt segment names and hashes | `session.usage_checkpoint` `promptCacheBreakState[].models.*.system_segments[]` (`segment`, `hash`; token counts kept) | `<removed: system prompt segment>` |
| Copilot plan and quota data | `assistant.usage` `data.quotaSnapshots` (the whole object, 6 events) | `<removed: Copilot plan and quota data>` |
| Copilot plan status | `aiCreditsStatus` in `assistant.usage` and `session.usage_checkpoint` | `<removed: Copilot plan data>` |
| GitHub service request IDs | `assistant.usage` `providerCallId`, `session.usage_checkpoint` `request_id` | `GHREQ_REDACTED_nn` |
| Every UUID not already a placeholder: event `id` / `parentId`, `messageId`, `originatingMessageId`, `interactionId`, permission `requestId`, `serviceRequestId`, `github_request_id`, `parentAgentTaskId`, `causalDependencies[]` | all files | `00000000-0000-0000-0001-nnnnnnnnnnnn`, the same value for the same ID everywhere, so the event chain still links |
| Project and build paths, root and member session IDs, agent IDs, tool call IDs, API call IDs (`msg_…`), the disposable repository's commit | first redaction pass, kept as they were | `<project>`, `<spike-bin>`, `00000000-0000-0000-0000-…` placeholders, `toolu_REDACTED_nn`, `msg_REDACTED`, forty zeros |

The scan (run with `--check`) fails on any of: `<environment_context>`, `git_commit_trailer`, `<skill>`, `You are GitHub Copilot`, `premium_interactions`, `entitlement`, a `quotaSnapshots` value that contains numbers, `/Users/`, `/private/`, `/var/folders`, GitHub token prefixes, the account name (the local user and host names are always included; more come from `--account` or `REDACT_ACCOUNT_NAMES`), any UUID that is not a placeholder, a GitHub request ID, a `msg_`/`req_`/`toolu_`/`call_` ID that is not a placeholder, a non-placeholder value in a request, provider, service or interaction ID field, and any string longer than 4,000 characters (or any unremoved text longer than 64) in a `system.message` event. Result on the committed fixtures: 7 files, all clean.

## Guards re-checked without a live session

With a fake recorder script under `$TMPDIR` (it writes its arguments to `argv.txt` and exits; no Copilot process, no credentials):

| Check | Result |
|---|---|
| `guard-selftest --case allow-all` (Squad given the recorder as `CliPath`, so it adds `--allow-all`) | PASS: the hook refused, the recorder did not run |
| `guard-selftest --case runtime-env` with `COPILOT_CLI_PATH`, then with `COPILOT_SDK_DEFAULT_CONNECTION=stdio` | PASS both: refused naming the variable |
| `guard-selftest --case options-env` (`COPILOT_CLI_PATH` in `CopilotClientOptions.Environment`) | PASS: refused |
| `guard-selftest --case runtime-env` with nothing set (control) | FAIL as designed: the hook completed |
| `live --cli /bin/echo` | Refused before anything started (exit 2) |
| `live --project $HOME` | Refused: not under `$TMPDIR` (exit 2) |

`argv.txt` never appeared, so the recorder never ran.

## Clean-up

The disposable run was removed with `scripts/disposable-repo.sh cleanup --all`. The harness output directory under `$TMPDIR` was deleted after the fixtures were written. No `copilot-runtime` process was left (`processes.after-run` lists only `ps` itself).

## Follow-ups for other issues

- **WB-011:** record that the event stream identifies dispatches reliably and member names only as model-supplied text; update the 2.13 rows above with Spike A's.
- **WB-036 (handler routing):** add member coverage to the routing tests: edit/write, URL, read and MCP tools inside a member, background members, nested dispatch. Prove whether MCP tool calls reach the handler. Own the inactive macOS runtime sandbox (confirm per platform; the handler is the only gate where it is inactive).
- **Built-in GitHub MCP server (team decision, Product Owner, 2026-12-12):** the Copilot adapter disables it by default, or excludes all its tools (`GitHubMcpToolConfig` / `ExcludedTools`), until WB-036 proves MCP tool calls are routed through the handler. Bishop adds the threat-model and checklist row; WB-011 and WB-024 carry it.
- **WB-035 / WB-037 (approvals and the approval card):** attribute a request to a member through `toolCallId` and the events already received, not through `PermissionInvocation.SessionId`; key pending approvals by request; show the member name as untrusted text.
- **Transcript and event model issues (FR-04, FR-19):** use the raw `OnEvent` stream (wrapping Squad's handler so `OnSubagentTrace` keeps working), not `RunStreamingAsync` text; log and do not show `unknown` and unmapped events; use the mapping above; use `dispatch-two.events.jsonl` as the replay fixture.
- **Every future capture:** run `redact.py` before commit and have a reviewer confirm the scan result before anything is pushed to this public repository.
- **SDK upgrades:** 18 events from runtime 1.0.107 were `unknown` to SDK 1.0.29. Re-capture this fixture when the SDK or runtime version changes.
