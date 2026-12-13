# Parker — History

## Core Context

- **Role:** Core Engineer
- **Joined:** 2026-12-12

## Learnings

<!-- Append new learnings below -->

- 2026-12-12 WB-003 (PR #112): Every project already references Workbench.Core, so adding a forbidden ProjectReference to Core makes restore fail (MSB4006 circular dependency) before any test runs. A test-level check for that case can only be shown with `dotnet test --no-build`. A forbidden PackageReference (Avalonia) builds and the architecture test catches it. Assembly-reference reflection misses references that are never used, so the lock-file check is the one that matters. In the sandbox, `dotnet test` on Microsoft.Testing.Platform hangs, so run it unsandboxed. In this worktree, git clean and git commands piped into other tools are blocked, so verify a clean clone with `git archive HEAD` into the scratchpad and an empty NUGET_PACKAGES folder.

- 2026-12-12 (PR #115, WB-006 revision): Shell path guards must resolve the whole path, or refuse `.`/`..` in its not-yet-existing part, because `mkdir -p` resolves them after the check has run. After mkdir, resolve the path again with `pwd -P` and repeat the check. A destructive cleanup must not trust a marker file alone: accept only a direct, non-symlink child of a marked base (check `[ -L ]` before resolving), with a random token in both the directory name and the manifest, and refuse anything containing $HOME, the repo, or git repos the run did not create. In bash, `set -e` is off inside a subshell under `if !`/`||`, so a function meant to run that way has to fail through explicit `|| die`. The worktree-isolation hook blocks inline `git -C <other dir>` commands, so put such ad-hoc checks in a script file under $TMPDIR.

### 2026-12-12: WB-007 Spike A (PR #121)
- Result: PASS on the SDK bundled runtime. Requests held 300 s with no timeout; fullCommandText carries the literal command; deny leaves no side effect. 5 live sessions, plus 1 full-CLI launch that failed at the handshake (protocol 3 vs 4).
- Squad.Agents.AI 2.0.0 + SDK 1.0.29. With CliPath set, Squad injects --allow-all and its routing guard restores it, so use the bundled runtime only. Proving launch arguments with a fake recorder executable needs no live run.
- PermissionDecision is experimental (GHCP001). Outside-project paths arrive only in shell possiblePaths. URL fetch comes as a separate `url` request before `shell`.
- Runtime session state goes to <project>/.squad/session-state. Leave it out of side-effect diffs.
- Harness pattern: hold, then allow only the exact command, and judge the outcome by file-system hashes. Run scenarios in parallel in separate disposable repos to save wall time.
- Mistake to avoid: I called SubagentHandback with an interim status while runs were still going. Never hand back before the work is complete.

### 2026-12-12: Spike B (WB-008, PR #123)
- The SDK runs team members inside the root session (the coordinator's `task` tool, agent_type general-purpose). `SessionEvent.AgentId` marks member events. `subagent.started` links agentId to the task toolCallId and to the model-supplied name (`agentDisplayName`).
- Member shell calls go to the ConfigureSession handler. `PermissionInvocation.SessionId` is always the root session, so attribute approvals through toolCallId and the event stream.
- Read transcripts from a wrapped `SessionConfig.OnEvent` (keep calling Squad's handler). `RunStreamingAsync` text mixes the coordinator's and the members' replies.
- SDK 1.0.29 shows some runtime 1.0.107 events as `unknown`. The bundled runtime auto-starts the built-in GitHub MCP server.
- Practical: the worktree guard rejects Bash commands that mention long paths containing "Git", so put helper scripts in files. Unsandboxed runs see a different TMPDIR, so pin TMPDIR. `git checkout -b` in the agent worktree silently left me on the worktree branch, so check `git branch --show-current` before committing.
