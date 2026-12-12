# Copilot SDK permission request fixtures

Captured by Spike A (WB-007, [docs/spikes/spike-a-sdk-approvals.md](../../../../docs/spikes/spike-a-sdk-approvals.md)) from live sessions in disposable repositories.

- `Squad.Agents.AI` 2.0.0, `GitHub.Copilot.SDK` 1.0.29, bundled runtime `copilot-runtime` 1.0.107, macOS arm64, 2026-12-12.
- Each `*.request.json` is one call to the session's `OnPermissionRequest` handler: `request` is the typed `PermissionRequest` and `invocation` is the `PermissionInvocation`, both serialized back to JSON with `System.Text.Json` defaults (properties that were null are absent).
- `launch-*.json` record the launch arguments observed for each host.

Redactions, applied before commit:

| Field | Replaced with |
|---|---|
| Disposable project path | `<project>` |
| Scratch directory outside the project | `<scratch>` |
| Session ID (`invocation.SessionId`) | `00000000-0000-0000-0000-000000000000` |
| Tool call ID | `toolu_REDACTED_nn` |
| Build output path of the spike | `<spike-bin>` |

No token, user name or environment variable appears in any file. The nonce in each marker line is random per run and identifies nothing.
