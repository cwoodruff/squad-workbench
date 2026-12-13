# Copilot SDK session event stream fixtures

Captured by Spike B (WB-008, [docs/spikes/spike-b-events.md](../../../../../docs/spikes/spike-b-events.md)) from one live session in a disposable repository with a cast Squad team (Ash, Backend Developer; Dallas, Test Engineer).

- `Squad.Agents.AI` 2.0.0, `GitHub.Copilot.SDK` 1.0.29, bundled runtime `copilot-runtime` 1.0.107, macOS arm64, 2026-12-12 (local time; the event timestamps are UTC, 2026-12-13).
- Scenario `dispatch-two`: the coordinator was asked to dispatch Ash and Dallas. Ash's command (the marker append) was the only request the harness approved. Dallas's command (an append to `denied.txt`) was rejected.

| File | What it is |
|---|---|
| `dispatch-two.events.jsonl` | **The full event stream**: all 705 `SessionEvent`s the session delivered to `SessionConfig.OnEvent`, in order, one per line. Each line is `{ t, type: "event", data: { seq, eventType, clrType, id, parentId, agentId, ephemeral, timestamp, key, event } }`. `event` is the typed SDK event serialized back to JSON with `System.Text.Json` defaults (properties that were null are absent). `key` holds the fields the harness printed |
| `dispatch-two.traces.jsonl` | The 22 `SquadAgentTraceEvent` envelopes that `Squad.Agents.AI` passed to `OnSubagentTrace` for the same session (`RawEvent` left out) |
| `dispatch-two.permission-01.shell.request.json` | The permission request from Ash's shell call, as the handler received it (approved once) |
| `dispatch-two.permission-02.shell.request.json` | The permission request from Dallas's shell call (rejected) |
| `dispatch-two.run.jsonl` | The harness log: launch checks, session configuration, handler decisions, child process command lines |
| `dispatch-two.result.json` | The file-system result and the SEC-01 verdict the harness computed |
| `dispatch-two.agent-reply.txt` | The text `SquadAgent.RunStreamingAsync` returned, concatenated. It mixes the coordinator's and both members' messages with no separator |

## Redaction

**A raw capture is not safe to commit.** It carries the account's Copilot plan and quota data, GitHub service request IDs and the full system prompts. Run [`redact.py`](redact.py) on every capture before commit, and have a reviewer check its scan result before anything is pushed:

```sh
python3 -I tests/fixtures/runtime/copilot-sdk/events/redact.py tests/fixtures/runtime/copilot-sdk/events          # redact in place, then scan
python3 -I tests/fixtures/runtime/copilot-sdk/events/redact.py --check tests/fixtures/runtime/copilot-sdk/events  # scan only
```

The script takes every `*.json`, `*.jsonl` and `*.txt` file in the directory. It parses each JSON value and walks every string and every key; it does not rely on field names to find secrets. It is idempotent (a second run changes nothing), uses only the Python standard library, and prints counts only, never the removed text. It exits non-zero if the scan finds anything. The list of what the scan looks for is in the script (`MARKERS_*`, `ID_KEYS`, `REMOVE_KEYS`) and in [the spike report](../../../../../docs/spikes/spike-b-events.md#secrets-and-redaction). Account names to look for come from `--account NAME` or `REDACT_ACCOUNT_NAMES` (comma separated); the local user and host names are always included.

Redacted in these files:

| Field | Replaced with |
|---|---|
| System prompts: in a `system.message` event, `data.content`, `data.contentBlocks[].content` and any other string longer than 64 characters | `<system prompt removed: N characters>`. The event and its short fields (`role`, `metadata`, `isStatic`) are kept |
| System prompt segment names and hashes: `session.usage_checkpoint` `promptCacheBreakState[].models.*.system_segments[].segment` / `.hash` | `<removed: system prompt segment>` (token counts kept) |
| Copilot plan and quota data: `assistant.usage` `data.quotaSnapshots`, the whole object | `<removed: Copilot plan and quota data>` |
| Copilot plan status: `aiCreditsStatus` (`assistant.usage`, `session.usage_checkpoint`) | `<removed: Copilot plan data>` |
| GitHub service request IDs: `assistant.usage` `providerCallId`, `session.usage_checkpoint` `request_id` | `GHREQ_REDACTED_nn` |
| Every other UUID: event `id` / `parentId`, `messageId`, `originatingMessageId`, `interactionId`, permission `requestId`, `serviceRequestId`, `github_request_id`, `parentAgentTaskId`, `causalDependencies[]` | `00000000-0000-0000-0001-nnnnnnnnnnnn`, numbered in order of first appearance |
| Disposable project path | `<project>` |
| Build output path of the spike | `<spike-bin>` |
| Root session ID (the one `PermissionInvocation.SessionId` carried) | `00000000-0000-0000-0000-000000000000` |
| Per-member owner session IDs (`permission.requested.data.ownerSessionId`) | `…0000-000000000001` (Ash), `…0000-000000000002` (Dallas) |
| Agent IDs (`agentId` on member events) | `…0000-0000000000a1` (Ash), `…0000-0000000000a2` (Dallas) |
| Tool call IDs | `toolu_REDACTED_nn`, numbered in order of first appearance (01 and 02 are the two `task` dispatches, 03 and 04 the members' `bash` calls) |
| API call IDs (`msg_…`: `apiCallId`, `accounting.usageId`, `model_call_id`) | `msg_REDACTED` |
| `session.start.data.context.headCommit` | forty zeros |

Every replacement is consistent across files, so an event's `parentId` still points at the event before it, and a tool call ID or agent ID can still be followed from one event to the next and into the permission requests. No token, user name, home directory path or environment variable appears in any file. The nonce in the marker line (`60df3717`) is random per run and identifies nothing. The marker file hashes in `dispatch-two.result.json` are hashes of that nonce line.

The run logs were written with a UTF-8 byte order mark; `redact.py` writes the fixtures without one (and writes `<`, `>` and `'` unescaped). The harness has since been changed to write logs without it.
