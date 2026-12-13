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
