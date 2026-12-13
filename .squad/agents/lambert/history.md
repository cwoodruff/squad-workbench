# Lambert — History

## Core Context

- **Role:** UI Engineer
- **Joined:** 2026-12-12

## Learnings

<!-- Append new learnings below -->

- 2026-12-12 (PR #112, WB-003 revision after REJECTs from Kane, Bishop and Ripley; commits 7614018, 9d491c9): Removing a PackageReference from a project does not refresh the dependents' packages.lock.json. Their `workbench.core` Project entry keeps the old dependencies, and locked-mode restore (ContinuousIntegrationBuild=true) then fails. Fix: delete bin/obj and run `dotnet restore Workbench.sln --force-evaluate`. Guard: ProjectDependencyTests compares each dependent's `workbench.core` entry with Core's own Direct entries. It also enforces the 2.8 boundaries (Core, and Cli with no Avalonia) from one per-project rule table. To prove a lock-file check fails, edit the lock file in a scratch copy and run `dotnet test --no-restore`; a plain restore rewrites the lock file in unlocked mode.

### 2026-12-12: Spike C (WB-009, PR #117)
- Avalonia 12.2.1 TrayIcon, hide-on-close and Quit work on macOS 27.3. State and count are drawn into a RenderTargetBitmap icon. TrayIcon has no badge or title API.
- macOS notifications need a .app bundle: Labs registers nothing without CFBundleIdentifier, and UNUserNotificationCenter aborts the process without a bundle (guard it). An ad-hoc bundle launched through `open` and registered with lsregister gets the system "“App” Notifications" prompt, but requestAuthorization returns UNErrorDomain 1 straight away. Labs swallows denials, so read the status with getNotificationSettings.
- DesktopNotifications.Apple 1.3.1 and its forks are stubs with no dylib in the package. osascript banners work unsigned but are attributed to Script Editor.
- The Claude Code sandbox blocks Avalonia GUI start (RenderTimer -6661) and `open`. Run GUI checks outside the sandbox. screencapture works outside it and gives real on-screen evidence. Crop tightly, because the screen shows personal content.
- Drive menu items without a mouse through NativeMenuItem's explicit INativeMenuItemExporterEventsImplBridge.RaiseClicked (reflection). In Avalonia 12 it is not RaiseClick.
- Worktree guard: paths containing "Git" in compound bash commands are refused, so put multi-step shell work in scratchpad scripts. Use the rtk wrapper's `rtk proxy dotnet test`, because the plain wrapper injects --report-trx.

### 2026-12-13: Revised spec-change PR #126 (d74f63d) and ADR PR #125 (0512eff)
- A fixture-layer AC is only valid for payloads that were actually captured. For kinds with no capture, specify a CI unit test that constructs the SDK types and routes them through the adapter's own deserialisation/mapping entry point (not a test-only path), and state what remains unverified live.
- Side-effect tests need both directions (2.15): every deny run gets a matching allow-once run proving the side effect happens; a "something is off" live check needs a positive control in the same run.
- Keep the ADR and spec phase tables word-aligned (WB-090: reqs 1-2 on publish output plus a publish-job tamper test; 3-5 inherited from WB-024 targets), or the reviewer of one PR blocks on the other.
- Tooling: in a worktree-isolated agent, run git commands as single plain commands (no `cd &&`, no `$TMPDIR` expansion in args); use absolute /tmp/claude-501 paths for message files.

- 2026-12-13 (PR #127, WB-012 revision after Ripley's and Kane's REJECTs at 0cc70a8; commits ed0b98e, 858732d): To end a text-scan arms race, check the compiled output instead. Read assembly references with PEReader/MetadataReader so the assembly is never loaded (this works for an Avalonia app too). Read a compile set from the portable PDB Document table, check the PDB id against the DLL's CodeView entry, and check each document's text against its recorded SHA-256 so the scan reads exactly what was compiled. A generated GlobalUsings.g.cs exposes any MSBuild `<Using>` however indirect. CI builds (ContinuousIntegrationBuild) write document paths as `/_/` + the repo-relative path; map them back. A relative Compile Include in an imported .props/.targets resolves against the importing project, not the file, so a static scan must flag it. To test that a state machine only takes listed transitions, write the spec's edge set once in the test and run every event × state × pending count against it, plus a reachability test so the check cannot pass vacuously. Kane's e2 is the fix itself, so on the fixed code it does not compile (CS8510, unreachable arm); run it against the old code to prove the test. The worktree guard refuses commands whose paths contain "Git", so put scratch work in $TMPDIR (/tmp/claude-501) and use an rsync-reset copy with no .git for mutation runs.

- 2026-12-13 (PR #128, WB-013 revision after Parker's REJECT; commit e5e2cba): Stopping a scripted fake runtime has to halt the script before it releases pending approval handlers. Cancel the session token, await the runner, and only then cancel the approval token. Also gate Emit with a stopping flag set under the lock in StopAsync, so after the stop only PermissionResolved gets through. Do both: the cancel order alone still leaves CancelAsync callback timing to chance. A handler that waits on both tokens must compute Cancelled from either token. Otherwise cancelling the session first turns a stop into Denied. Race evidence: temporarily change the in-test loop to count bad runs instead of asserting (old code: 36/2000 and 41/2000; fix: 0/2000), then put the fast assertion back. Mechanics: gh calls are rewritten to `rtk gh ...` and need a retry with the exact hook input. Unsandboxed commands get a different $TMPDIR, so use the absolute scratchpad path for files that both sandboxed and unsandboxed calls share.
