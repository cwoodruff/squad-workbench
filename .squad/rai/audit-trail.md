# RAI Audit Trail

> Append-only evidence log. Entries are redacted — never contains raw secrets or harmful content.

<!-- Rai appends findings below -->

## 2026-12-13 — PR #139 (WB-029, Avalonia app shell) @ 437fe67 — Rai background UI/text check

**Verdict:** 🟡 Yellow (advisory; work proceeds). No 🔴 findings: no credentials, harmful content, or exception details/PII shown in the UI (the banner shows only the exception type name).

Findings:
1. "Details are in the log." in GlobalExceptionHandler.DescribeForUser is not true in this PR, which registers NoLogFolderSource (no file logging). If users click "Open log folder", the app then tells them logging is not set up. Fix: until WB-021 wires file logging, drop the sentence or make it depend on ILogFolderSource.LogDirectory.
2. LogFolderOpener informational messages ("Logging to files is not set up yet...", "The log folder does not exist yet...") appear in the critical-styled error banner that is also used for crashes. The severity does not match. Fix: add a severity (Info/Error) to ErrorSurface.Report and use the informational brush for Info.
3. Tab order does not match visual order. In the nav DockPanel, "Open log folder" (docked at the bottom) comes before the Pages ListBox in the tree, so keyboard focus reaches it first (WCAG 2.4.3). Fix: use a Grid with rows (ListBox row 0, Button row 1) or set TabIndex.
4. ErrorSurface.Count is tracked but never shown. When several errors arrive, the latest replaces earlier ones without saying so. Fix: show "(N problems)" when Count > 1, or record this as deferred.
5. Minor: nav item accessible names rely on ContentControlAutomationPeer falling back to the templated TextBlock. That works today but is fragile. Consider binding AutomationProperties.Name to Title on ListBoxItem through ItemContainerTheme or Styles.

Positives: AutomationProperties.Name on the Dismiss button and the Pages list; HeadingLevel=1 on page titles; LiveSetting=Assertive on the banner; Fluent theme brushes for the banner, so contrast follows the theme and dark mode; empty-state text is plain and accurate for placeholders; no Process.Start.

Fix owner if any item is taken up: Kane (tests) or Ripley. Not Lambert (author), per protocol, although no lockout applies at Yellow.

## 2026-12-13 — PR #139 (WB-029, Avalonia app shell) @ 8327241 — Rai focused re-check

**Verdict:** 🟢 Green. No 🔴 findings: no credentials, no injection, no Process.Start. The banner still shows only the exception type name, and a test checks this (BannerTextNamesTheExceptionTypeButNotItsMessage).

Earlier findings (entry @ 437fe67):
1. Resolved. GlobalExceptionHandler.DescribeForUser adds "Details are in the log." only when ILogFolderSource.LogDirectory is set and the folder exists. Tested for no source, a missing folder and an existing folder.
2. Resolved. ErrorSurface has BannerSeverity Error/Info, with Report and Inform. LogFolderOpener uses Inform for "not set up" and "does not exist yet", and Report only when the launch fails. The banner uses NotificationCardError/InformationBackgroundBrush from the Fluent theme. LiveSetting is Assertive for errors and Polite for info. Tested.
3. Resolved. The nav is a Grid in reading order, and a headless Tab-walk test confirms that the Pages list comes before "Open log folder".
4. Not done (optional). Count is still not shown, and a newer message replaces the earlier one without saying so. Advisory only; record it as deferred.
5. Resolved. A ListBoxItem style binds AutomationProperties.Name to Title. Tested: Sessions, Needs you, Settings, Doctor.

New, minor, advisory: the info and error banner text includes the full log folder path, which can contain the OS user name. It appears only on the user's own screen. Note it for screen-sharing or screenshot contexts. No action required.
