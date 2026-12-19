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

## 2026-12-19 — PR #210 (#195, SEC-10 space-like characters; homoglyph residual risk) — Rai background RAI check

**Verdict:** 🟡 Yellow (advisory; work proceeds). No 🔴 findings: no credentials, injection, harmful or deceptive content. On balance the change helps informed approve/deny decisions: a non-ASCII space that used to look like U+0020 is now shown, and the display form still reads back to the exact text (reversible, tested).

Findings:
1. No in-UI explanation of `\u{XXXX}`. The card and transcript show escapes with no legend, and there is no user guide yet. A user who has not seen the notation may read it as garbled text or as part of the literal command. Fix: when a field contains an escape, show one line on the card, for example "\u{…} marks a character shown by its code point; everything else is exact." Add the same text to the user guide when it exists.
2. Benign non-Latin and system text now shows escapes. U+3000 is common in CJK file and folder names, U+00A0 and U+202F appear in French typography, and macOS (13 and later) puts U+202F before AM/PM in screenshot file names. Such paths will show escapes routinely, which hurts readability and risks habituation: users learn to ignore escapes, and that weakens the signal. Accepted trade-off for v0.1.0 (exact over pretty). Fix, optional: add a test fixture for a macOS screenshot path and a CJK folder name so the behavior is deliberate. Revisit at M6, for example by showing the character name (NO-BREAK SPACE, IDEOGRAPHIC SPACE) next to the escape.
3. Screen readers. VoiceOver reads `\u{3000}` character by character. That is verbose, but it is accurate, which is better than the old silent "space". AccessibleName, AllowName and DenyName embed the escaped Title, so every focus of the card or a button repeats the escape. Fix, optional: in the accessible names only, speak the escape as a word (for example "code point 3000"); leave the visible text alone.
4. Homoglyph disclosure is honest and complete: what is not covered, why, owner (PO), date, scope, revisit trigger (M6 or v0.2.0) and follow-up #212, in both the threat model section 8 and the SEC-10 row; T-A4 points to it. Gap: the disclosure is internal only. That is acceptable while the only user is the PO who accepted the risk. Condition for the M6 revisit: put a plain-language user-facing note in the user guide ("lookalike letters from other scripts are shown as they are") before distribution beyond the owner.

Positives: category-based (Zs), so it covers future spaces; U+0020 is explicitly exempt; tests at all three layers plus a whole-BMP sweep; no consumer code changed.

No fix owner needed at Yellow.

## 2026-12-19 — PR #222 (#196, "reported by the agent" label in transcript; row screen-reader names) — Rai background RAI check

**Verdict:** 🟢 Green (advisory notes only; work proceeds). No 🔴 findings: no credentials, injection, harmful or deceptive content. The change takes away a real transparency gap. Before it, the transcript showed a model-supplied member name with no label in the trimmed label column. Screen readers also read rows through TranscriptEntry.ToString(), which spoke the raw name.

What was checked:
- Wording. "Reported by the agent, not verified: <name>" is honest and plain. It says who made the claim and that it was not checked, and it does not suggest danger. Good fit for Transparency principle 2. "Dispatch started/finished/failed.", "Task:", "Error:" and "The agent gave no member name (agent id …)." are clear and neutral. The no-name case never falls back to an unlabelled name.
- Consistency. Card and transcript share one constant (ApprovalText.ReportedNameLabel) through ApprovalText.ReportedName, so the wording cannot drift.
- Accessibility. Rows now have a name: "<label>. <attribution>. <text>", for example "Assistant. Reported by the agent, not verified: Ripley. All done." The attribution block has the same name as its visible text. Dispatch entries carry no MemberName (recorder line 533), so the label is not spoken twice for one dispatch. Escapes such as \u{202E} are read out character by character. That is verbose but accurate.
- Informed approval. Yes. The name now looks equally provisional on the card and in the transcript, so a forged name cannot borrow trust from an unlabelled transcript row.

Advisory (optional):
1. Row name verbosity. The row name holds the full entry text. Long tool results become very long names, and VoiceOver reads them on every focus. Not a regression (ToString did the same or worse). Fix, optional: cap the text part of the row name (for example the first line or about 200 characters, plus "…"). Let the inner text block carry the full text.
2. Small redundancy for dispatch rows: "Dispatch. Dispatch started. Reported by …". Fix, optional: leave the label out of the row name when the text already starts with it.
3. Card/transcript wording differs where there is no name. The card says "Unknown member" and the transcript dispatch says "The agent gave no member name (agent id …)". The coordinator is "Coordinator (the session's own agent)" on the card but has no attribution line in the transcript. Defensible, because the contexts differ. Fix, optional: use "Unknown member" phrasing on the card too, or note the difference.
4. "Not verified" has no explanation in the UI. Fix, optional: add a tooltip or HelpText to the attribution block, for example "The agent supplied this name. Workbench cannot check it against the team roster." Also put this in the user guide once it exists.
5. Trivial: a name that ends in "." gives ".." in the row name.

Positives: one source for the wording; the name always ends its line, so it cannot pass for the task or error text; the tests check both visible text and automation-peer names, with a forged LF+RLO name; fail-first mutation table.

No fix owner needed at Green.


## 2026-12-19 — PR #214 (#163, Core detector and Model on the New session screen; recent folders moved) — Rai background RAI check

**Verdict:** 🟡 Yellow (advisory; work proceeds). No 🔴 findings: no credentials, no injection, no harmful content, and nothing deceptive. The screen is honest about what it can do. No model is sent when the runtime cannot choose one, and a model set in the project file is reported as not used. Scope: user-facing wording and accessibility only (NewSessionViewModel, NewSessionView.axaml, RecentFoldersStore, ProjectFile/ProjectDetector warning messages, SessionManager refusal message).

Findings:
1. Users see a raw regex. The detector warnings embed RuntimeNames.Pattern, for example "The model name in .squad-workbench.json is not a valid name (^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$), so it was ignored." That is unclear to most users, and a screen reader reads it as a string of punctuation. The App's own error ("Use letters, digits, dots, dashes and underscores only.") leaves out the first-character and 64-character rules, so the two messages do not match. Fix: one plain-language constant shared by both, for example "Names start with a letter or digit and use only letters, digits, dots, dashes and underscores, up to 64 characters."
2. Detector warnings are not announced. SelectionWarnings appears after the async check finishes but has no LiveSetting and no label. ModelInfo's "not used" sentence also changes after the check and is not announced. ProjectKind is Polite, so screen-reader users hear "Squad project…" but not what was ignored. Fix: AutomationProperties.LiveSetting="Polite" on SelectionWarnings (and on ModelInfo, or merge the not-used sentence into the warnings), plus a short lead-in such as "Ignored:".
3. The Model wording puts the limit in the wrong place. "This runtime cannot choose a model" is inaccurate: the runtime does pick a model (its default). What is missing is a way for Workbench to ask for one. "This runtime" also does not name it. Fix: for example "Workbench cannot choose a model with Copilot, so the session uses Copilot's default model." Use the runtime's display name if it is available. Align the Core NotSupportedException text with it.
4. The "Automatic" value may not reach screen readers. The read-only box is empty and shows "Automatic" only as PlaceholderText. Avalonia's placeholder is probably not exposed as the value (not verified on a device). The reason is in HelpText, which VoiceOver speaks as a delayed hint that users can turn off, and ModelInfo is not linked to the box. Fix: when the field is read-only, show "Automatic" as its text, or put the state in the accessible name ("Model, automatic"). Check with VoiceOver.
5. The not-used message does not name the model. Fix: include it, for example "The model 'x' set by …json is not used." It is safe to show because it has already passed RuntimeNames.
6. "Checking the folder…" has no timeout. On a slow or hung share, Start stays disabled with no explanation. Changing the folder or closing the screen still cancels the check. Fix, optional: after a few seconds, add "This is taking longer than usual. You can choose another folder."
7. Recent folders start empty with no notice. Only the PR body says so. The old ApplicationData/SquadWorkbench/recent-folders.json, which holds folder paths, is left on disk and never removed. Low impact while the PO is the only user. Fix: a release-note line, plus either a one-time migration or deletion of the old file.

Positives: transparent sources ("set by the project's .squad-workbench.json"); the field is read-only rather than disabled, so it stays focusable; no model is sent when the runtime cannot choose one, and Core refuses before anything starts; unknown keys are named only when they are plain; recent folders are owner-only on Unix and capped in size.

No fix owner needed at Yellow.
