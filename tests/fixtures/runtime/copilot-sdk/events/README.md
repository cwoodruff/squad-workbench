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

Redactions, applied before commit:

| Field | Replaced with |
|---|---|
| Disposable project path | `<project>` |
| Build output path of the spike | `<spike-bin>` |
| Root session ID (the one `PermissionInvocation.SessionId` carried) | `00000000-0000-0000-0000-000000000000` |
| Per-member owner session IDs (`permission.requested.data.ownerSessionId`) | `…0001` (Ash), `…0002` (Dallas) |
| Agent IDs (`agentId` on member events) | `…00a1` (Ash), `…00a2` (Dallas) |
| Tool call IDs | `toolu_REDACTED_nn`, numbered in order of first appearance (01 and 02 are the two `task` dispatches, 03 and 04 the members' `bash` calls) |
| API call IDs (`msg_…`) | `msg_REDACTED` |
| `session.start.data.context.headCommit` | forty zeros |
| `system.message.data.content` (the runtime's and Squad's system prompts) | `<system prompt removed from the fixture: N characters>`. The event and its other fields are kept |

The redactions are consistent across files, so a tool call ID or agent ID can still be followed from one event to the next and into the permission requests. Event `id` and `parentId` values, message IDs, request IDs and interaction IDs are random per run and were kept so the event chain stays intact. No token, user name, home directory path or environment variable appears in any file. The nonce in the marker line (`60df3717`) is random per run and identifies nothing.

The run logs were written with a UTF-8 byte order mark; the fixtures were written without one. The harness has since been changed to write logs without it.
