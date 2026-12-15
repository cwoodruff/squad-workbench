# Spike C result: tray icon, hide to tray and one notification

- Issue: [#9](https://github.com/cwoodruff/squad-workbench/issues/9) (WB-009)
- Specification: [2.12](../spec/squad-workbench-spec.md#212-platform-matrix), FR-10, FR-11, FR-12, definition of done [2.19](../spec/squad-workbench-spec.md#219-definition-of-done)
- Date: 2026-12-12
- Author: Lambert (UI Engineer)
- Updated: 2026-12-13 by Brett (Platform Engineer): check H6 result from the Product Owner's run, and the Windows checks carried to M5
- Throwaway code: [`spikes/spike-c-shell/`](../../spikes/spike-c-shell/). It is committed because it reproduces every result below. It is not in `Workbench.sln`, and nothing under `src/` references it.

## Summary

| Question | Answer |
|---|---|
| Does Avalonia 12.2.1's built-in tray icon, menu and hide-on-close work? | **Yes on macOS** (observed). Windows and Linux: not tested. |
| Does the process stay alive with the window hidden, and does Quit end it? | **Yes on macOS** (observed, more than 2 minutes hidden, exit code 0 on Quit). |
| Can the tray icon change between three states at run time? | **Yes on macOS** (observed on screen, see the images below). |
| Can a pending count be shown on the tray icon? | **macOS: yes**, drawn into the icon bitmap (observed). **Windows and Linux: probably, the same way, not tested.** Avalonia's `TrayIcon` has no badge or text property on any system. |
| macOS notification approach | **Recommended: `Avalonia.Labs.Notifications` 12.2.0 inside a `.app` bundle**, but its delivery on macOS is **unproven** until a test isolates it. Check H6 passed on 2026-12-13: a registered ad-hoc bundle delivered banners once notifications were allowed, but both `notify un` and `notify labs` were sent, so it is unknown which backend delivered them. Labs does nothing outside a bundle. The DesktopNotifications Apple packages are not viable. The `osascript` stopgap (for the case where H6 failed) is superseded: H6 passed. |
| Windows notification approach | **`Avalonia.Labs.Notifications` 12.2.0**, not tested. Read from source only. |
| Is a signed bundle needed on macOS? | **A bundle is required. Developer ID signing is required for distribution (2.12 "Trust"), not for notifications.** A registered ad-hoc bundle delivered banners once notifications were allowed (check H6 passed). Developer ID signing was not tried (it needs the Product Owner's sign-off, agreement 6). |

## Environment

| Item | Value |
|---|---|
| Machine | Apple silicon (arm64), macOS 27.3 (build 26C60), one built-in display with a notch and two external displays |
| .NET SDK | 10.0.402 (from `global.json`), runtime 10.0.13 |
| Avalonia | 12.2.1 (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`) |
| Windows | Not available: no machine or virtual machine |
| Linux desktop | Not available |

## Packages tried

Names and versions were read from nuget.org on 2026-12-12 before use. They are pinned only in [`spikes/Directory.Packages.props`](../../spikes/Directory.Packages.props). That file, together with [`spikes/Directory.Build.props`](../../spikes/Directory.Build.props), stops MSBuild from importing the root files for anything under `spikes/`, so none of these packages reaches `src/` or the root `Directory.Packages.props` (agreement 9). The root solution still builds, and its 8 tests pass.

| Package | Version | What it is |
|---|---|---|
| `Avalonia.Labs.Notifications` | 12.2.0 (latest) | AvaloniaUI's MIT "Labs" package. Its `net8.0` assembly contains three desktop backends: Apple (`UNUserNotificationCenter` through the Objective-C runtime), Windows (WinRT toast notifications with a COM activator) and Linux (`org.freedesktop.portal.Notification` over D-Bus, through `Tmds.DBus.Protocol` 0.94.1). Depends on Avalonia 12.1.0 or later. Source: AvaloniaUI/Avalonia.Labs, branch `release/12.2.0`. |
| `DesktopNotifications` + `DesktopNotifications.Apple` | 1.3.1 (latest) | The "best-known third-party library" from 2.2 (pr8x/DesktopNotifications). The upstream repository has been archived since 2023-11. Its README lists macOS as unsupported. |
| `DesktopNotificationsFixed.Apple` | 1.0.0 | A fork (loyvsc/DesktopNotificationsFixed) with an Apple package. Inspected but not referenced: its Apple source is identical to upstream. |
| `DesktopNotificationsNet8.Apple` | 1.3.3 | Another fork. Inspected but not referenced: the package holds only a `net8.0-windows` assembly, so it cannot load on macOS at all. |
| `DesktopNotifications.Avalonia` | 1.3.1 | Not used. It depends on Avalonia 0.10.11, and its `SetupDesktopNotifications` sets the manager to `null` on macOS ("TODO: OSX once implemented"). |

## What was built

A code-only Avalonia app (no XAML) with:

- a 420x260 window whose `Closing` handler cancels the close and calls `Hide()` unless Quit is in progress, with `ShutdownMode.OnExplicitShutdown`;
- a `TrayIcon` with a `NativeMenu`: Open, Needs you, spike-only items for each state and for notifications, and Quit;
- three icon states (idle grey, running blue, needs-you orange-red) rendered at run time into a 64x64 `RenderTargetBitmap`, with the pending count drawn on top ("9+" above 9);
- every notification backend: Labs, DesktopNotifications.Apple, `UNUserNotificationCenter` through native calls, the deprecated `NSUserNotificationCenter` through native calls, and `osascript`;
- a control file the app polls, so it can be driven without a mouse. Menu items are invoked through `INativeMenuItemExporterEventsImplBridge.RaiseClicked`, the method the native menu exporter calls when a user picks an item;
- a log of every API return value, plus a dump of the process's own windows (`CGWindowListCopyWindowInfo`).

## macOS

### Shell: tray, hide to tray, Quit

| Behaviour | How it was checked | Result |
|---|---|---|
| App starts outside the sandbox | Process start, log | Works. Inside the Claude Code sandbox, Avalonia.Native fails with `InvalidOperationException: Avalonia.Native was not able to start the RenderTimer. Native error code is: -6661`. That is the sandbox, not Avalonia. Every run below was outside it. |
| Tray icon appears | Screenshot of the menu bar | **Seen** on both external displays. **Not visible on the built-in display**: with a crowded menu bar, the item is pushed behind the notch (a menu bar manager is also installed on this machine). Several app-owned, off-screen 30 or 39 pixel high windows, one set per display, appear in `CGWindowList`. The window dump alone cannot prove the icon is visible. |
| Three states at run time | Screenshots after each state change | **Seen**: ![idle](spike-c-shell/tray-idle.png) idle, ![running](spike-c-shell/tray-running.png) running, ![needs you with count](spike-c-shell/tray-needs12.png) needs you with count 12 ("9+"). A count of 3 was also seen. |
| Pending count on the icon | Same | **Works** when drawn into the bitmap. `TrayIcon` has no title or badge property. Showing text next to the icon (the `NSStatusItem` button title) would need native code. Icons are full colour, not template images, so they do not adapt to a light or dark menu bar. |
| Tooltip | `TrayIcon.ToolTipText` set and read back | Set. Hovering to see it is check H3. |
| Close hides the window | `Window.Close()`, then `IsVisible` and `CGWindowList` | `Closing` cancelled, `IsVisible=False`, the main window's `kCGWindowIsOnscreen` changed from true to false. The close came from code, not from the red button (check H2). |
| Process stays alive hidden | `kill -0` and `ps` | Alive more than 2 minutes in the first run and more than 30 seconds in later runs with the window hidden. |
| Open from the tray menu | `RaiseClicked` on "Open" | Window shown, `IsVisible=True`. |
| Quit from the tray menu | `RaiseClicked` on "Quit" | `lifetime Exit code=0`, process gone, no `SpikeC` process left. |
| Cmd+Q, Dock icon, logout | Not exercised | `ShutdownRequested` is logged but was never raised (checks H4, H5). |

### Notifications

Four run configurations were used. "Unsigned bundle" means `make-bundle.sh` without signing: the `.app` has no seal of its own, though its executable keeps the ad-hoc linker signature the .NET SDK applies to every arm64 apphost (`Identifier=apphost`, `Signature=adhoc`, `Info.plist=not bound`). "Ad-hoc bundle" means `codesign --force --deep --sign -`, which needs no certificate (`Identifier=local.spike.workbench-shell-c`, sealed resources, `TeamIdentifier=not set`).

| Approach | Not bundled (`bin/Release/net10.0/SpikeC`) | Unsigned bundle in a temp folder, run directly | Ad-hoc bundle, launched with `open`, registered with `lsregister` |
|---|---|---|---|
| **1. `Avalonia.Labs.Notifications` 12.2.0** | `NativeNotificationManager.Current` is `null`. `WithAppNotifications` quietly registers nothing when `CFBundleGetIdentifier` returns null. Nothing shown, no error. | Manager registered (`AppleNativeNotificationManager`). `Show()` returns. The library discards a denied authorization without raising an error. | Same. The system showed its permission prompt "“Spike C” Notifications" (image below), so the app reaches the real system flow. |
| **2. `DesktopNotifications.Apple` 1.3.1 (and its forks)** | `DllNotFoundException`: `DesktopNotifications.Apple.Native.dylib` is not in the package. `Capabilities=None`. | Same | Same (from the earlier bundle runs) |
| Source review of the same | The managed code calls one native `ShowNotification()` that takes no arguments. The Objective-C side posts a hard-coded "Hello World" with the deprecated `NSUserNotificationCenter`. Not viable. | | |
| **3a. Native `UNUserNotificationCenter`** (own Objective-C runtime calls) | Not called. `currentNotificationCenter` raises an Objective-C exception and aborts the process when there is no main bundle, so the spike guards it. | `requestAuthorization` completes in about 2 ms: `granted=False`, `UNErrorDomain code=1` ("not allowed"). Settings: `authorizationStatus=0` (not determined). | `granted=False`, `UNErrorDomain code=1 'Notifications are not allowed for this application'`. Settings: `authorizationStatus=1` (denied), `alertStyle=1` (banner), `badgeSetting=2`, `notificationCenterSetting=2`. The prompt above was on screen at the same time. |
| **3b. Native `NSUserNotificationCenter`** (deprecated) | `defaultUserNotificationCenter` returns nil | `deliverNotification` returns, `deliveredNotifications.count=1`. Not seen on screen. | Returns, `count=0`. No banner in the screenshot. Not viable. |
| **3c. `osascript -e 'display notification …'`** | Exit 0 | Exit 0 | Exit 0, **banner seen** (image below). It shows Script Editor's icon and is attributed to Script Editor, not to the app. |

![macOS permission prompt for the ad-hoc bundle](spike-c-shell/macos-permission-prompt.png)

![osascript banner](spike-c-shell/macos-osascript-banner.png)

What this shows:

- **A bundle is mandatory.** Without a main bundle identifier, Labs registers nothing, `UNUserNotificationCenter` cannot even be created, and `NSUserNotificationCenter` returns nil. `dotnet run` during development will never show a notification. `INotificationService.IsSupported` (2.10) must report false in that case.
- **A registered ad-hoc bundle delivers notifications once allowed.** After Launch Services registration, the system created a settings entry for the app and displayed its prompt. In the spike run the request still returned "not allowed" straight away, with status "denied", while the prompt was waiting, because no one was there to click "Allow". Check H6 has since passed on the Product Owner's Mac (see "H6 result" below): once notifications were allowed, banners were delivered. Which backend delivered them is unknown. Developer ID signing is therefore needed only for distribution (2.12 "Trust"), not for notifications.
- **Labs hides the outcome.** Its `Show()` returns nothing, and a denied authorization is dropped without an exception. The product needs its own authorization status check (or a small change upstream) so the UI can say why notifications are off.
- **`osascript` works today, unsigned, outside a bundle.** It is a weak fallback: the banner belongs to Script Editor, clicking it opens Script Editor rather than the app, there are no actions, it depends on Script Editor's own notification permission, and it spawns a process for every notification (SEC process-spawning rules would apply). It was kept as a stopgap in case H6 failed and signing was not yet available. **Superseded:** H6 passed, so this fallback is no longer needed.

### macOS recommendation

1. Use `Avalonia.Labs.Notifications` behind `INotificationService`, on macOS only when the app runs from a `.app` bundle. Its delivery on macOS is unproven: H6 does not show which backend delivered the banners, so a test that sends only `notify labs` (after permission is granted) must confirm it. This needs a `spec-change` pull request to add it to 2.17 (agreement 9). It is a "Labs" package, with no stability promise, so pin it exactly and keep it behind the interface.
2. Report `IsSupported=false`, and say why, when there is no bundle identifier or authorization is denied. Read the status with `getNotificationSettingsWithCompletionHandler`, because Labs does not expose it.
3. Keep the tray icon as the primary "needs you" signal (as 2.12 already says). Add a fallback for when the tray icon is hidden behind the notch, for example a Dock badge or bringing the window forward.
4. Check H6 passed: a registered ad-hoc bundle delivered banners once notifications were allowed (backend unknown), so macOS notifications do not wait for Developer ID signing. Developer ID signing is needed only for distribution (2.12 "Trust", Product Owner sign-off, agreement 6), not for notifications.

## Windows

**Not tested.** No Windows machine or virtual machine was available. The table lists what was read from source and what remains.

**Carried to M5.** By the Product Owner's decision, the Spike C Windows checks (every row below, check H9) are carried to M5.

| Behaviour | Status | Notes and what to verify |
|---|---|---|
| Tray icon, menu on right-click | Not tested | Built into Avalonia. Verify that the icon appears, that right-click opens the menu, and what left-click does (`Clicked` is logged). |
| Close hides, process stays alive, Quit ends it | Not tested | Same code path as macOS. Verify the process in Task Manager after closing the window. |
| Three states at run time | Not tested | Verify that `TrayIcon.Icon` updates without the icon flickering or moving position. |
| Pending count on the tray icon | Not tested, probably yes | The same drawn-bitmap method should work. Tray icons are 16x16 at 100% scaling, so only one digit or "9+" will be legible. A taskbar overlay badge only applies to a visible taskbar button, and the window is hidden. |
| `Avalonia.Labs.Notifications` | Not tested | Windows 10 1809 (build 17763) or later. For an unpackaged app it generates an AppUserModelID and registers a COM activator (`DisableComServer` turns that off; then no click callbacks arrive). Verify that the toast appears, which app name and icon it shows, what it writes under the user's registry, and that clicking it raises `NotificationCompleted`. |
| `DesktopNotifications.Windows` 1.3.1 | Not tested, not recommended | Works on Windows according to its README, but upstream is archived and the Avalonia glue targets Avalonia 0.10. It creates a Start menu shortcut to register the app. |

**Windows recommendation:** `Avalonia.Labs.Notifications`, pending a run on Windows. One package for macOS, Windows and Linux keeps `INotificationService` thin.

## Linux

**Not tested.** No Linux desktop was available.

| Behaviour | Status | Notes and what to verify |
|---|---|---|
| Tray icon | Not tested | Avalonia uses StatusNotifierItem over D-Bus. GNOME needs the AppIndicator extension. The app must run without a tray (2.12). Verify on KDE Plasma and on GNOME, with and without the extension. |
| Close hides, Quit ends it | Not tested | Same code path. Without a tray host, hiding the window strands the app: the product must not hide on close when no tray is available. |
| Three states and pending count | Not tested, probably yes where a tray host exists | Same drawn-bitmap method. |
| `Avalonia.Labs.Notifications` | Not tested | Uses the `org.freedesktop.portal.Notification` portal. Outside Flatpak or Snap, `AppId` must match an installed `.desktop` file and needs xdg-desktop-portal 1.19 or later; otherwise the portal infers an empty ID. Verify on a current Ubuntu and Fedora. |
| `DesktopNotifications.FreeDesktop` 1.3.1 | Not tested | Uses `org.freedesktop.Notifications` directly, which needs no `.desktop` file, but upstream is archived. |

## Pending count on the tray icon, per system

| System | Can a count be shown? | Evidence |
|---|---|---|
| macOS | **Yes**, drawn into the icon bitmap. Text beside the icon would need native code. | Observed on screen |
| Windows | **Probably yes**, drawn into the icon, legible for 1 to 9 and "9+" only | Not tested |
| Linux | **Probably yes where a tray host exists**, drawn into the icon | Not tested |

## Checks that need a human on screen

I could not click the tray icon, read a tooltip, press keys or answer the system prompt. Each item below needs the Product Owner (or a tester) at the machine. To reproduce, see "How to reproduce" below.

| # | System | Check | Pass when |
|---|---|---|---|
| H1 | macOS | Click the tray icon on an external display (or on the built-in display with a shorter menu bar) | The menu opens with Open, Needs you, the spike items and Quit, and each item does what its name says |
| H2 | macOS | Click the window's red close button | The window disappears, the tray icon stays, the process stays alive |
| H3 | macOS | Hover the tray icon after changing state | The tooltip shows the state and the count |
| H4 | macOS | Press Cmd+Q with the window focused, and choose Quit from the app menu | Decide the intended behaviour. The spike logs `ShutdownRequested` and does not cancel it, so the process probably ends; FR-11 may want this treated as Quit with confirmation |
| H5 | macOS | Click the Dock icon while the window is hidden, and run once with `--accessory` | Decide whether the Dock icon should reopen the window or whether the app should hide from the Dock entirely. The spike handles neither |
| H6 | macOS | Register the ad-hoc bundle with `lsregister -f`, launch it, send `notify un` to trigger the permission prompt, click "Allow" on the "“Spike C” Notifications" prompt, then send `notify un` and `notify labs` | A banner titled "Spike C" with the app's own icon appears. **Passed** on 2026-12-13 (see "H6 result" below): macOS notifications work without Developer ID signing. Developer ID signing is still required for distribution (2.12 "Trust") |
| H7 | macOS | Click a Labs or native banner after H6 passes | The `labs: NotificationCompleted` line appears in the log with `activated=True` |
| H8 | macOS | Light and dark menu bar | Decide whether coloured state icons are acceptable or template icons with a separate count are needed |
| H9 | Windows | Every row in the Windows table (carried to M5) | As described in each row |
| H10 | Linux | Every row in the Linux table, on KDE Plasma and on GNOME with and without the AppIndicator extension | As described in each row |

### H6 result

**Passed** on 2026-12-13. Run on the Product Owner's Mac (macOS 27.3, arm64).

| Attempt | Bundle | Result |
|---|---|---|
| First | Main bundle identifier `local.spike.workbench-shell-c` in the log | `authorizationStatus=0` (not determined), `granted=False`, `UNErrorDomain code=1`. No prompt, and no entry in System Settings > Notifications. |
| Second | Ad-hoc signed (`make-bundle.sh <dir> adhoc`) and registered with `lsregister -f <path>/SpikeC.app` | The permission prompt appeared. Once notifications were allowed, banners were delivered. |

**Which backend delivered the banners is unknown.** Both `notify un` (native `UNUserNotificationCenter`) and `notify labs` (`Avalonia.Labs.Notifications`) were sent, and the result does not say which produced them. H6 therefore does not prove that Labs delivers notifications on macOS; that stays unproven until a test sends only `notify labs` after permission is granted.

The app asks for permission only when it receives `notify un`.

H7 (clicking a banner activates the app) was not reported and is **still open**.

Leftovers on this machine from the spike: System Settings > Notifications now lists "Spike C" (bundle identifier `local.spike.workbench-shell-c`), and the Launch Services database has a record for the deleted bundle. Both are harmless and can be removed from System Settings.

## How to reproduce

```sh
cd spikes/spike-c-shell
dotnet build -c Release                       # needs network for the first restore
rm -f /tmp/spikec.log                         # the log is appended to, so start clean before each launch
./bin/Release/net10.0/SpikeC --control /tmp/spikec.ctl --log /tmp/spikec.log &
until grep -q "control channel polling" /tmp/spikec.log 2>/dev/null; do sleep 0.5; done   # lines written before this are skipped
echo "state needs" >> /tmp/spikec.ctl          # commands: close, show, state idle|running|needs,
echo "count 3"     >> /tmp/spikec.ctl          # count N, notify all|labs|dn-apple|un|ns|osascript,
echo "close"       >> /tmp/spikec.ctl          # status, menu <item header>, quit
echo "menu Quit"   >> /tmp/spikec.ctl

./make-bundle.sh /tmp/spikec adhoc            # self-contained .app, ad-hoc signed (omit "adhoc" for unsigned)
/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister -f /tmp/spikec/SpikeC.app
rm -f /tmp/spikec.log
open -n /tmp/spikec/SpikeC.app --args --control /tmp/spikec.ctl --log /tmp/spikec.log
until grep -q "control channel polling" /tmp/spikec.log 2>/dev/null; do sleep 0.5; done
echo "notify un"   >> /tmp/spikec.ctl          # triggers the permission prompt
```

Register the bundle with `lsregister -f` before launching it. Wait until the log shows `control channel polling`: the app starts reading the control file at its current length, so a line written before that is skipped. Then send `notify un`: the app asks for notification permission only when it receives that command. Click "Allow" on the prompt, then send `notify un` or `notify labs` again (check H6). To isolate the Labs backend, send only `notify labs` after permission is granted.

Run it from a normal terminal: the Claude Code sandbox blocks both the GUI and `open`.

## Recommendation

1. **Tray and hide to tray: proceed with Avalonia's built-in `TrayIcon`** for FR-10 and FR-11. The pattern is `ShutdownMode.OnExplicitShutdown`, a cancelled `Window.Closing` that calls `Hide()`, and Quit through `IClassicDesktopStyleApplicationLifetime.Shutdown()`. Draw state and count into the icon at run time.
2. **Notifications (FR-12): `Avalonia.Labs.Notifications` on all three systems**, behind `INotificationService`, after a `spec-change` pull request adds it to 2.17. On macOS it requires a `.app` bundle. Its delivery on macOS is **unproven**: check H6 passed, but both the native `UNUserNotificationCenter` and Labs commands were sent, so it is unknown which delivered the banners. A test that sends only `notify labs` must confirm Labs before it is relied on. H6 does show that notifications do not need Developer ID signing; signing is still required for distribution (2.12 "Trust").
3. **Not viable:** `DesktopNotifications.Apple` 1.3.1 and its forks (no native library shipped, hard-coded content, archived upstream), and `NSUserNotificationCenter` (deprecated, nothing seen).
4. **Spec follow-ups for Ripley** (agreement 8, not changed here): 2.12 should say macOS notifications need a `.app` bundle and that development runs have none; 2.12's Windows and Linux rows say "third-party library", while the recommended package is AvaloniaUI's own Labs package; the tray icon can be hidden behind the notch on MacBooks, which weakens "the tray is the primary signal".

## H6 labs-only check (issue #43)

**Status: prepared, not yet run.** Result to be recorded by the Product Owner. Decision #43 option B: before the `spec-change` PR for 2.17, prove that `Avalonia.Labs.Notifications` alone delivers on macOS. The code lives in the spike area only; nothing is added to `src/` (2.17, agreement 9).

What it does: a new control command `labscheck` sends ONLY the Labs notification (`notify labs` path). It makes no native `requestAuthorization` call and adds no native request. Its only native calls are read-only: it logs the permission state and the delivered-notification count before and 3 s after the send.

Run on the Mac, from a normal Terminal (clone or worktree of this branch):

```sh
cd spikes/spike-c-shell
./labs-only-check.sh              # builds the ad-hoc bundle, registers it, launches it, waits for Enter, sends, prints the log
echo "quit" >> /tmp/spikec-labs.ctl   # when done
./labs-only-check.sh reset        # forget permission (tccutil reset All local.spike.workbench-shell-c), unregister, delete temp files
```

Needs network for the first restore. Manual equivalent: `./make-bundle.sh /tmp/spikec-labs adhoc`, `lsregister -f /tmp/spikec-labs/SpikeC.app`, `open -n ... --args --control /tmp/spikec-labs.ctl --log /tmp/spikec-labs.log`, wait for `control channel polling`, then `echo "labscheck" >> /tmp/spikec-labs.ctl`.

Notifications must be allowed for "Spike C" (System Settings > Notifications) before the send. From H6 the entry exists on the PO's Mac. After a reset, the entry may not exist until something requests permission; the app does not request it for this check, so if the first Labs send shows the prompt, Labs itself requests permission (itself a useful finding): click Allow and send `labscheck` again.

Record, in this section:

| Observation | Where | Result |
|---|---|---|
| A. Banner "Spike C" / "H6 labs-only check" shown | screen, or Notification Center | YES / NO |
| B. Permission BEFORE and AFTER | `check: BEFORE/AFTER permission = ...` | ALLOWED / DENIED / NOT DETERMINED |
| C. Delivered count AFTER | `check: AFTER delivered notifications ... = N` | N |
| D. (optional, H7) click the banner | `labs: NotificationCompleted ... activated=True` | yes / no |

Reading it: banner YES with permission ALLOWED proves Labs delivers on macOS, so the 2.17 `spec-change` PR can proceed. Banner NO with ALLOWED and count 0 means Labs does not deliver (the earlier banners came from `notify un`), so the recommendation must change. NOT DETERMINED or DENIED means the check was invalid: allow notifications and rerun.
