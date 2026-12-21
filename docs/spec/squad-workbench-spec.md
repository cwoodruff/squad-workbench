# Squad-Workbench: specification, delivery plan and bootstrap prompt

Version 1.0, prepared 2026-12-12. This file is the single source of truth for Squad-Workbench. It is written to be read by Claude Code running the Squad 2.0 coordinator, and by the humans who own the project.

Confidence tags used in this file: [Certain] means it was read in source or documentation, or it was run. [Likely] means a strong inference that was not executed. [Guessing] means a gap was filled. Requirements written with "must" are decisions, not claims, and carry no tag.

## How this file is organized

| Part | What it is | Who uses it |
|---|---|---|
| Part 0 | How the owner uses this file | Human |
| Part 1 | Bootstrap prompt: store the plan, create labels, milestones and issues, then stop | Squad coordinator |
| Part 2 | Product specification | Everyone |
| Part 3 | Delivery plan: milestones, exit criteria, releases | Everyone |
| Part 4 | Backlog: every issue, in creation order | Squad coordinator, then the team |
| Part 5 | Appendices: reference facts, payload shapes, sources | Everyone |

---

# Part 0. For the owner: how to use this file

## 0.1 What you need installed

- Git and the GitHub CLI (`gh`), signed in with `gh auth login`.
- Node.js 22.5 or later and Squad 2.0 or later: `npm install -g @bradygaster/squad-cli`, then `squad --version`.
- Claude Code, signed in.
- .NET SDK 10.0.405 exactly (section 2.17). Not needed for the bootstrap, needed from milestone M0 onward.
- GitHub Copilot CLI with a Copilot entitlement. The product supervises Copilot sessions, so the spikes and all live tests need it. Not needed for the bootstrap.

## 0.2 One-time repository setup

Run these yourself. They are deliberately not part of the bootstrap prompt, because creating a repository and choosing its visibility are your decisions.

```bash
mkdir squad-workbench && cd squad-workbench
git init
mkdir -p docs/spec
# copy this file to docs/spec/squad-workbench-spec.md
git add docs/spec/squad-workbench-spec.md
git commit -m "docs: add Squad-Workbench specification"
gh repo create squad-workbench --private --source . --remote origin --push
squad init --client claude
git add -A && git commit -m "chore: initialize Squad" && git push
```

Then start Claude Code with the Squad coordinator:

```bash
claude --agent squad --mcp-config .mcp.json
```

Claude Code asks you to approve the `squad_state` MCP server the first time. Approve it.

## 0.3 Prompt 1: set up the team

Paste this as your first message:

```text
I'm starting a new project. Set up the team.

Here's what I'm building: Squad-Workbench, a cross-platform desktop app (Avalonia 12, .NET 10, C#) that starts and supervises GitHub Copilot CLI sessions for Squad projects, shows live transcripts, and lets a human approve or deny each tool call. The full specification is in docs/spec/squad-workbench-spec.md.

I want these roles: a Lead and architect, a Core engineer for the .NET engine, a UI engineer for Avalonia and MVVM, a Platform engineer for operating system integration, CI and packaging, a Tester, and a Security reviewer. Add me as a human team member with the role Product Owner. I sign off on every milestone exit and on anything that publishes, tags or releases.

Do not start any work yet.
```

Review the proposed team and confirm it.

## 0.4 Prompt 2: run the bootstrap

```text
Read docs/spec/squad-workbench-spec.md in full. It is about 3,600 lines, so read it in consecutive parts until you have read every line, and tell me the last line number you read. Then execute Part 1 (Bootstrap) exactly as written, and nothing else. Do not write product code. Do not start any issue. When Part 1 is complete, give me the final report it asks for and stop.
```

## 0.5 Prompt 3: start work, only after you have reviewed the backlog

Work is gated by the `go:yes` label. Nothing in this project starts until you apply it. When you are ready to release milestone M0:

```bash
gh issue list --milestone "M0 Foundations and spikes" --state open --limit 200 --json number --jq '.[].number' \
  | xargs -I{} gh issue edit {} --add-label "go:yes"
```

Then tell the team:

```text
Team, milestone M0 is released. Work the open issues in "M0 Foundations and spikes" that carry go:yes, in dependency order. One branch and one pull request per issue. Follow docs/spec/squad-workbench-spec.md. Stop at the milestone exit review and wait for my sign-off.
```

Repeat for each milestone.

---

# Part 1. Bootstrap prompt

You are the Squad coordinator for the Squad-Workbench repository. This part is your complete instruction for the bootstrap session. Read the whole file before acting, including every issue block in Part 4. Do not work from a summary of it.

## 1.1 Goal

When you finish, the repository contains this specification unchanged, GitHub contains every label, milestone and issue defined in this file, and no product work has started.

## 1.2 Hard rules

1. **Planning only.** Do not create source code, project files, solution files, workflows for the product, or implementation branches. Do not run `dotnet new`. Do not start, assign for execution, or partially complete any issue.
2. **Do not rewrite this file.** It is already committed at `docs/spec/squad-workbench-spec.md`. Do not paraphrase, summarize, reformat or regenerate it. If you find a defect in it, record the defect in your final report and leave the file alone.
3. **Create issues exactly as written.** Issue titles, bodies, labels and milestones come from Part 4. Do not merge, split, reword, reorder or drop issues. Do not invent new ones.
4. **No `go:` labels.** Do not apply `go:yes`, `go:no` or `go:needs-research` to any issue. The Product Owner applies `go:yes` to release work.
5. **Be idempotent.** Before creating a label, milestone or issue, check whether it already exists. An issue exists if an open or closed issue has a title that starts with the same `[WB-nnn]` prefix. Running Part 1 twice must not create duplicates.
6. **Use the GitHub CLI.** Use `gh` for all GitHub changes. Do not use a browser. Do not automate anything other than what this part lists.
7. **Stop on doubt.** If a command fails in a way you cannot resolve by retrying, or a prerequisite is missing, stop and report. Do not improvise a substitute.
8. **Do not enable automation that starts work.** Do not run `squad watch --execute`. Do not add the `copilot-auto-assign` marker to `team.md`. Do not assign issues to the Copilot coding agent.

## 1.3 Step 1: check prerequisites

Run and record the results:

```bash
gh auth status
gh repo view --json nameWithOwner,hasIssuesEnabled,defaultBranchRef
squad --version
git status --short
```

Stop and report if `gh` is not authenticated, issues are disabled, Squad is older than 2.0.0, or `docs/spec/squad-workbench-spec.md` is missing or has uncommitted changes.

## 1.4 Step 2: confirm the team and record the working agreements

1. Read `.squad/team.md`. Confirm the roster covers these owner roles: `lead`, `core`, `ui`, `platform`, `tester`, `security`, `docs`. Scribe covers `docs` if no separate member exists. If a role has no member, map it to the Lead and say so in the final report.
2. Confirm a human member with the role Product Owner is on the roster. If not, stop and ask the owner to add one.
3. Record each working agreement in section 2.18 as a team decision, using Squad's own decision tooling, not by hand-editing files under `.squad/`.
4. Build the role map: owner role to team member name to `squad:{member}` label. You will use it in Step 5.

## 1.5 Step 3: create labels

Run `gh label list --limit 200` first. Create each label in this table only if it does not already exist, with `gh label create "<name>" --color <hex> --description "<text>"`. Do not change a label that already exists, including labels Squad created.

| Label | Color | Description |
|---|---|---|
| `squad` | `008672` | In the Squad backlog |
| `type:feature` | `6f42c1` | New capability |
| `type:spike` | `6f42c1` | Time-boxed investigation with a written result |
| `type:chore` | `6f42c1` | Tooling, CI, maintenance |
| `type:docs` | `6f42c1` | Documentation |
| `type:bug` | `6f42c1` | Defect |
| `priority:p0` | `d93f0b` | Blocks the milestone |
| `priority:p1` | `fbca04` | Needed for the milestone |
| `priority:p2` | `d4c5f9` | Wanted, can slip |
| `release:v0.1.0` | `0366d6` | macOS daily driver |
| `release:v0.2.0` | `0366d6` | Windows and Linux verified |
| `release:v0.3.0` | `0366d6` | Packaged and installable |
| `release:backlog` | `0366d6` | Optional, not scheduled |
| `area:core` | `1d76db` | Workbench.Core domain and services |
| `area:runtime` | `1d76db` | Agent runtime adapters |
| `area:squad` | `1d76db` | Squad 2.0 integration |
| `area:app` | `1d76db` | Avalonia app and view models |
| `area:platform` | `1d76db` | Operating system integration |
| `area:ci` | `1d76db` | Build and continuous integration |
| `area:security` | `1d76db` | Security rules and reviews |
| `area:docs` | `1d76db` | Documentation |
| `area:packaging` | `1d76db` | Packaging, signing, release |
| `os:macos` | `c5def5` | macOS specific |
| `os:windows` | `c5def5` | Windows specific |
| `os:linux` | `c5def5` | Linux specific |
| `conditional` | `e4e669` | Scope depends on a decision or spike result named in the issue |
| `human` | `b60205` | Needs action or sign-off from the Product Owner |
| `spec-change` | `b60205` | Proposes a change to the specification |

Also create one `squad:{member}` label for each team member in the role map, color `008672`, if Squad has not already created it.

## 1.6 Step 4: create milestones

Create the eight milestones in Part 3, section 3.2. Use the exact titles. Use the "Goal" and "Exit criteria" text as the milestone description. Do not set due dates.

```bash
gh api repos/{owner}/{repo}/milestones -f title="<title>" -f description="<description>"
```

## 1.7 Step 5: create issues

Create the issues in Part 4 in the order they appear. For each issue block:

1. **Title:** `[WB-nnn] <title>`, exactly as in the block heading.
2. **Body:** copy the block from its "Context" heading through the end of its "Acceptance criteria" list, verbatim. Then append this footer, filling in the values from the block:

```text
---
Specification: docs/spec/squad-workbench-spec.md, issue WB-nnn
Spec references: <the block's "Spec refs" value>
Owner role: <the block's "Owner role" value>
Reviewer: <the block's "Reviewer" value>
Depends on: <the block's "Depends on" value, or "none">
Related: <the block's "Related" value>
Blocks: <the block's "Blocks" value>
Definition of done: specification section 2.19
```

   The "Reviewer", "Related" and "Blocks" lines are optional: emit each one only when the block has that line, copying its value verbatim, and leave it out otherwise. A block's "Issue" line is not a footer line; it records the issue number an issue added after the bootstrap already has, for the map in Step 6.

3. **Labels:** `squad`, plus every label on the block's "Labels" line, plus the `squad:{member}` label for the block's owner role from your role map. For owner role `human`, use the `human` label and no `squad:{member}` label.
4. **Milestone:** the block's "Milestone" value.
5. **Assignee:** for owner role `human`, assign the issue to the authenticated user (`gh api user --jq .login`). Otherwise leave it unassigned.

Write each body to a temporary file and use `gh issue create --title "<title>" --body-file <file> --label "<a>,<b>" --milestone "<title>"`. Create issues one at a time. If GitHub returns a secondary rate limit error, wait as long as the error says, then continue from the next issue that does not exist yet.

## 1.8 Step 6: link dependencies and write the map

1. Build a table of `WB-nnn` to GitHub issue number.
2. For every issue with dependencies, edit its body so the footer's "Depends on" line lists issue numbers, for example `Depends on: #12 (WB-003), #19 (WB-010)`. Do the same in the "Related" and "Blocks" lines: replace each `WB-nnn` with `#n (WB-nnn)` and keep the rest of the text, for example `Blocks: #24 (WB-024) must not merge before this issue`.
3. Write `docs/spec/backlog-map.md` containing a table with columns: ID, issue number, title, milestone, owner role, team member. Commit it to the default branch with the message `docs: add backlog map` and push. If Squad's tooling changed files under `.squad/` in Step 2, commit those separately with the message `chore: record working agreements`.

## 1.9 Step 7: verify

Check all of the following and include the results in your report:

- The issue of every Part 4 block is in that block's milestone, and the number of Part 4 blocks per milestone matches the table in section 3.3. Follow-up issues (below) are not counted.
- Every issue has exactly one `type:` label, one `priority:` label, one `release:` label and one milestone.
- No issue has a `go:` label.
- Every issue with owner role `human` is assigned to the Product Owner and has the `human` label.
- Every dependency in every footer points at an existing issue number.
- The only files you committed are `docs/spec/backlog-map.md` and any team state files that Squad's own tooling wrote under `.squad/` while recording the working agreements. `git status` shows nothing else changed.

**Follow-up issues (Product Owner decision, 2026-12-21, #251).** At bootstrap every issue comes from a Part 4 block. Later, review follow-ups, retro actions and other issues are filed into milestones without one. A follow-up issue is any issue that is not the issue of a Part 4 block. It counts as scope of its milestone even though Part 4 has no block for it: the milestone is not complete while it is open, unless the Product Owner moves it or closes it. It needs no Part 4 block, it is not counted in section 3.3, and its presence in a milestone is not drift. When this check is run after bootstrap (for example by `scripts/spec-check.sh`), the first item above compares only the Part 4 blocks with their issues and passes over follow-up issues.

## 1.10 Step 8: report and stop

Give the Product Owner a report with: the prerequisite results, the role map, counts of labels, milestones and issues created versus already present, the verification results, any role you mapped to the Lead, any defect you found in this file, and any step you could not complete. Then stop. Do not begin milestone M0.

---

# Part 2. Product specification

## 2.1 Vision

Squad-Workbench is a desktop app for one person on one machine. It starts GitHub Copilot CLI sessions for Squad projects, keeps them running while its window is closed, shows what each session is doing, and puts every tool approval in front of a human with the literal command on screen. It understands Squad 2.0 team state and shows it next to the session.

## 2.2 Background and rationale

### Where the idea comes from

squad-hub (`swigerb/squad-hub`, MIT license, v0.7.4 at commit `73a02a7`) is a Node tool that supervises `copilot --acp` sessions across many devices through a hosted hub. Squad-Workbench takes its ideas for a single machine. It is a separate project, not a fork.

| Fact about squad-hub | Confidence |
|---|---|
| Cross-platform Node with zero dependencies, developed on Windows, CI on Ubuntu and Windows only | [Certain] |
| Its macOS autostart path was never verified on a real Mac, per its own source comment | [Certain] |
| About 21,000 lines of source and 78,000 lines of tests. About half the source serves multi-machine, multi-user and cloud use | [Likely] |
| Its Squad-aware code was last aligned to Squad 0.13.1 and rejects Squad 2.0 health output that contains `info` or `warn` | [Certain] |
| It found no supported way to attach to a Copilot process someone launched by hand, so it always starts the session itself | [Certain] |

### Build or reuse

| Path | What you get | Effort | Confidence |
|---|---|---|---|
| Upstream pull requests to squad-hub | Squad 2.0 fixes in its maintainer's repository | Days | [Likely] |
| Fork squad-hub | Everything it does today, still Node | Zero to start, then the same days | [Likely] |
| Squad-Workbench on macOS | Avalonia app used daily on one Mac | Several weeks of part-time work | [Guessing] |
| Squad-Workbench on three systems | The same, verified and packaged for Windows and Linux | Roughly half as much again | [Guessing] |
| Parity with squad-hub | A rebuild of everything above | Months. Out of scope | [Guessing] |

The owner chose Squad-Workbench with Avalonia, cross-platform. This specification covers the focused product, not parity.

### What is given up

Answering approvals from a phone, cloud devices, and multi-user hosting are squad-hub's headline features. Squad-Workbench v1 has none of them. Section 2.8 keeps the core free of UI dependencies so a second front end stays possible.

### Avalonia facts this plan relies on

| Fact | Detail | Confidence |
|---|---|---|
| Current release | 12.2.x on NuGet. 12.0 shipped in 2026, 12.2 was announced 2026-11-23 | [Certain] |
| .NET version | Avalonia 12 supports .NET 8 and later and recommends .NET 10 | [Certain] |
| Desktop targets | Windows, macOS, Linux. A native Wayland backend arrived in 12.1 | [Certain] |
| Tray icon | Built in. Supported on Windows, macOS and some Linux desktops. GNOME may need an extension | [Certain] |
| OS notifications | Not in the core package. The docs cover in-app toasts only. The best-known third-party library lists Windows and Linux but not macOS. An `Avalonia.Labs.Notifications` package and a fork with an Apple package exist. Spike C and the #177 run showed that Labs alone does not authorize or deliver on macOS (see 2.12) | [Certain] |
| Bindings | Compiled bindings are the default in 12 | [Certain] |
| UI testing | The headless platform works with xUnit v3 and NUnit v4 | [Certain] |
| Packaging | `dotnet publish` plus manual bundling is free. Avalonia's Parcel tool puts code signing, notarization and cross-platform packaging in its paid edition | [Certain] |
| macOS distribution | Apps shipped outside the App Store need a signed, notarized `.app` bundle | [Certain] |

## 2.3 Goals and non-goals

### Goals for v1

1. Start, watch, steer and stop Copilot CLI sessions in Squad projects from a desktop app.
2. Put every tool approval in front of a human, with the literal command and the paths it touches, and never approve on the human's behalf.
3. Keep sessions alive while the window is closed, and never leave an agent process running without a supervisor.
4. Show Squad 2.0 team state correctly: roster, documents, models, health, state backend, configured hosts.
5. Run on macOS, Windows and Linux from one C# codebase, with macOS as the daily driver.

### Non-goals for v1

- Remote or phone access, a hosted hub, or any network listener.
- Multiple users, sign-in, device tokens.
- Cloud devices, Azure Container Apps dispatch, Teams cards, web push.
- Supervising hosts other than GitHub Copilot.
- "Always allow" approval rules or any automatic approval.
- Editing Squad team files. The Squad tab is read-only.
- Attaching to sessions started outside the app.
- Markdown or HTML rendering of transcripts.

## 2.4 Decisions

Each decision has a default so work is never blocked. Issue WB-002 asks the Product Owner to confirm or change the ones marked "assumed".

| ID | Decision | Default | Status |
|---|---|---|---|
| D1 | UI framework | Avalonia 12.2.x, MIT core packages only, no paid components | Decided by owner |
| D2 | Target framework | .NET 10 | Decided in this spec |
| D3 | Platforms and tiers | macOS tier 1 (used daily, every release verified by hand). Windows tier 2 (CI plus a manual smoke run per release from v0.2.0). Linux tier 3 (CI plus best-effort smoke run on one mainstream distribution) | Decided by owner: confirmed by the Product Owner, Chris Woodruff, on 2026-12-13 (WB-002) |
| D4 | Agent runtime | GitHub Copilot SDK for .NET through `Squad.Agents.AI` if Spike A passes. Otherwise a C# client for the Agent Client Protocol against `copilot --acp` | Decided by WB-011: Option 1, the Copilot SDK through `Squad.Agents.AI` on the SDK's bundled runtime only, see 2.13 |
| D5 | Hosts | GitHub Copilot only, behind the `ISessionRuntime` adapter | Decided by owner: confirmed by the Product Owner, Chris Woodruff, on 2026-12-13 (WB-002) |
| D6 | Distribution | Personal use first. Signing and notarization happen only if the owner decides to distribute | Decided by owner: confirmed by the Product Owner, Chris Woodruff, on 2026-12-13 (WB-002) |
| D7 | License | MIT | Decided by owner: confirmed by the Product Owner, Chris Woodruff, on 2026-12-13 (WB-002) |
| D8 | App identity | Display name "Squad Workbench", repository `squad-workbench`, application id `dev.squadworkbench.app`, root namespace `Workbench` | Decided by owner: confirmed by the Product Owner, Chris Woodruff, on 2026-12-13 (WB-002) |
| D9 | Journal storage | JSON Lines files, one per session, no database | Decided in this spec |
| D10 | MVVM library | CommunityToolkit.Mvvm with compiled bindings | Decided in this spec |
| D11 | Approval choices in v1 | "Allow once" and "Deny" only. Pending approvals never time out into an allow | Decided in this spec |
| D12 | Relationship to squad-hub | Independent project. Ideas are reused. Any ported code keeps the original MIT copyright notice in a `NOTICE` file. The maintainer is told about the project and about the Squad 2.0 health bug | Decided by owner: confirmed by the Product Owner, Chris Woodruff, on 2026-12-13 (WB-002) |

## 2.5 Functional requirements

| ID | Requirement |
|---|---|
| FR-01 | The user can start a session by choosing a folder and entering a prompt. Agent and model can be left on automatic |
| FR-02 | In a Squad project the app selects the `squad` agent automatically. If the runtime does not offer that agent, the session runs the default agent and the UI says so. It never substitutes silently |
| FR-03 | The app shows one list of all sessions with status, project, elapsed time and what each is waiting for |
| FR-04 | The app shows a live transcript per session as plain text |
| FR-05 | The user can stop a session. Stopping ends the agent's whole process tree |
| FR-06 | The user can send follow-up input to a session that is waiting for a reply |
| FR-07 | Every permission request from the agent appears as an approval card with the tool kind, the literal command or target, and the paths or URLs involved |
| FR-08 | The user can answer an approval with "Allow once" or "Deny". The agent proceeds or is refused accordingly, and a denied command produces no side effect |
| FR-09 | A "Needs you" inbox lists every pending approval and every session waiting for a reply, across all sessions, and each can be answered there |
| FR-10 | A tray icon shows three states: idle, running, needs you. Its menu opens the window, opens the inbox, and quits |
| FR-11 | Closing the main window hides it. Sessions keep running. Quitting is a separate, explicit action that asks for confirmation when sessions are running |
| FR-12 | The app raises an operating system notification when something needs the user, on systems where section 2.12 says it is supported |
| FR-13 | The Squad tab shows the roster with roles, taken from Squad's generated capabilities block when it is complete and from `team.md` otherwise, and labels which source was used |
| FR-14 | The Squad tab shows these documents read-only: team, decisions, routing, config, and each member's charter and history |
| FR-15 | The Squad tab shows the model summary: default model, per-member overrides, `modelProfile`, cost ceiling, legacy economy mode |
| FR-16 | The app shows Squad health from `squad health --json`, with a result per check and all five statuses |
| FR-17 | When the project's state backend is not `local`, the app says that decisions and history live on that backend and does not present stale working-tree files as current |
| FR-18 | The app shows the hosts configured for the project and warns when GitHub Copilot is not one of them |
| FR-19 | When the runtime exposes it, the app shows which team member is currently working in a session |
| FR-20 | The Info tab shows session metadata and git context: repository, branch, working directory, agent, model |
| FR-21 | A doctor screen and a `doctor` command check the whole setup and name the specific reason for each failure |
| FR-22 | The user can enable start at login on each supported system |
| FR-23 | Sessions are journaled to disk. After a restart the app lists past sessions and their transcripts read-only |
| FR-24 | On startup the app finds agent processes left by a previous run and ends them |
| FR-25 | The app runs several sessions at once, up to a configurable limit |
| FR-26 | Where the runtime supports it, the user can choose the model and mode for the next message |
| FR-27 | A settings screen covers: session limit, start at login, notifications, follow external Squad state, optional deny-after timeout, log level |
| FR-28 | Only one instance of the app runs per user. Starting a second one brings the first to the front |
| FR-29 | A command-line harness can start a session, print its events and answer approvals from the terminal, using the same core as the app |

## 2.6 Non-functional requirements

| ID | Requirement |
|---|---|
| NFR-01 | `Workbench.Core` has no reference to Avalonia or any UI package |
| NFR-02 | All core behavior is testable with a fake runtime and no network, no Copilot entitlement and no Squad CLI |
| NFR-03 | CI builds and runs the test suite on macOS, Windows and Ubuntu on every pull request |
| NFR-04 | A transcript of 50,000 entries scrolls without visible stutter, and memory per session is capped by a configurable buffer |
| NFR-05 | No agent process outlives the app without a supervisor. This is verified by test, not assumed |
| NFR-06 | The app sends no telemetry and opens no listening socket |
| NFR-07 | Every third-party dependency is pinned to an exact version through central package management |
| NFR-08 | The runtime adapter is the only code that references the Copilot SDK or `Squad.Agents.AI` |
| NFR-09 | Every screen is usable from the keyboard, and interactive controls have accessible names |
| NFR-10 | Logs are structured, written to a per-user log directory, and never contain secrets or full environment dumps |
| NFR-11 | Nullable reference types are enabled and warnings are errors in every project |

## 2.7 Security requirements

The app starts agents that can run commands on the user's machine. These rules are requirements, and each has at least one test.

| ID | Requirement |
|---|---|
| SEC-01 | The app never approves a permission request on its own. There is no "allow all" mode, no "always allow", and no default that approves |
| SEC-02 | The runtime adapter never passes `--allow-all`, `--allow-all-tools`, `--allow-all-paths`, `--allow-all-urls` or `--yolo` to the Copilot runtime. It never sets `CliPath`, and refuses to start if any of these flags is in the runtime connection arguments, if a runtime connection other than the SDK default is configured, or if `COPILOT_CLI_PATH` or `COPILOT_SDK_DEFAULT_CONNECTION` is set. It refuses these variables rather than overriding them, because the SDK falls back to the process environment |
| SEC-03 | A pending approval that is never answered stays pending or is denied. It is never allowed by timeout |
| SEC-04 | Child processes are started without a shell, with arguments passed as a list, from an executable path resolved to an absolute path. One bounded exception: the Copilot runtime start that the SDK owns (WB-024), and only while the adapter refuses a non-null `Connection`, may pass its arguments as one string escaped by the SDK instead of a list. No shell and an absolute path still apply to it. The compensating controls are WB-024's launch-inspection test, which asserts the arguments equal the SDK's fixed set exactly with no element from repository, model or user input, and WB-024's hostile-character test, which proves the SDK's escaping on every CI OS, including `windows-latest` with a native recorder. Any other launch, or that launch with a `Connection` allowed, gets no exception |
| SEC-05 | On Windows the app does not execute `.cmd` or `.bat` shims through `cmd.exe` with untrusted text in the command line. If a safe invocation cannot be proven, the feature reports itself unavailable and says why |
| SEC-06 | The UI and core name Squad documents from a fixed list. No part of a request is used as a file path |
| SEC-07 | Every file read for the Squad tab is resolved with realpath and must stay inside the accepted root. Links that leave it are refused |
| SEC-08 | By default the app reads Squad state only inside the opened project. Following a team root or state directory outside the project requires the user's own setting, which a repository cannot set |
| SEC-09 | Documents are capped at 256 KB and say so when truncated |
| SEC-10 | Agent output, repository content and Squad documents are rendered as text and never interpreted as markup |
| SEC-11 | Agent and model names taken from a repository are validated against `^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$` before they are used as arguments or shown |
| SEC-12 | The health probe runs with a reduced environment that excludes variables whose names look like tokens, secrets, passwords or keys |
| SEC-13 | Health diagnostics and messages can contain local paths. They are shown locally and never written to anything that leaves the machine |
| SEC-14 | A configuration file inside a repository can select an agent or model. It can never carry credentials or change security settings |
| SEC-15 | The app does not listen on any network port |

## 2.8 Architecture

One process, modular monolith, no database server, no background service.

### Solution layout

| Project | Contents | References Avalonia |
|---|---|---|
| `src/Workbench.Core` | Domain model, Sessions, Approvals, SquadContext, Health, Journal, Settings, runtime adapter contracts and the Copilot adapter | No |
| `src/Workbench.App` | Avalonia views and view models, tray icon, per-system services for notifications and autostart, composition root | Yes |
| `src/Workbench.Cli` | Command-line harness and `doctor` command | No |
| `tests/Workbench.Tests` | Core tests with the fake runtime, fixture tests, headless UI tests | Headless only |

Rules:

- `Workbench.Core` depends on nothing in the other projects.
- The Copilot adapter lives in `Workbench.Core/Runtime/Copilot` and is the only place that references the SDK packages.
- Operating system services are interfaces in Core with implementations in App, selected at startup by operating system.
- Modules are folders and namespaces with internal types by default. There is no plugin system and no inter-process communication.

### Modules in Core

| Module | Job |
|---|---|
| Sessions | Owns agent sessions through `ISessionRuntime`. Holds the session registry and lifecycle |
| Approvals | Holds pending permission requests, records decisions, applies the timeout policy |
| SquadContext | Read-only team view from `.squad/` and from Squad's health metadata |
| Health | Runs `squad health --json` safely and parses it |
| Journal | Append-only session log and child process records on disk |
| Settings | Per-user settings file, schema and defaults |
| Diagnostics | Logging and the doctor checks |

### App behavior

- **Tray-resident.** The process stays alive with the window hidden. This is how the owner of an agent outlives the view without a separate daemon.
- **Explicit quit.** Quit asks for confirmation when sessions are running, then stops each session and ends its process tree.
- **Crash recovery.** On start the app reads the journal's process records and ends anything left over.
- **Threading.** Runtime events arrive on background threads. View models receive them on the UI thread through one marshaling point, batched so a fast stream cannot flood the UI.

## 2.9 Domain model and state machines

### Session

Fields: id, working directory, repository root, project kind (Squad or plain), requested agent, effective agent, model, status, created and ended times, waiting reason, last activity, exit reason.

```text
Starting -> Running
Running -> AwaitingApproval -> Running
Running -> AwaitingInput -> Running
Running | AwaitingApproval | AwaitingInput -> Stopping -> Stopped
Running -> Completed
Starting | Running | AwaitingApproval | AwaitingInput -> Failed
```

Rules: a session in `AwaitingApproval` has at least one pending approval. Stopping a session cancels its pending approvals. `Completed`, `Stopped` and `Failed` are terminal.

**Stop during start** (WB-026 ruling S3, WB-024 S5, ADR-0004, #187, #48). A stop while the session is `Starting`, before the runtime process is claimed, cancels the start. The adapter cancels the first send, rejects the permission requests it holds and disposes the agent. It then waits up to 10 s for the first turn to settle, and only then sweeps: every new process that runs the verified runtime path and has this process as its parent is killed with its tree and confirmed gone, within 5 s.

- If the turn settled, the sweep succeeded and no process survived, the session ends `Starting -> Failed` with exit reason `StoppedBeforeStart`.
- If the turn has not settled within 10 s, a sweep fails, or a process survives the kill, the stop cannot be confirmed. The session ends `Starting -> Failed` with exit reason `StartFailed`, and its message says that the stop cannot be confirmed and why. It never ends `Stopped`.
- In that case a late clean-up keeps the adapter-wide start lock and keeps sweeping until the turn has settled and a sweep finds no process left. Until then **every new session start in the app is refused**, and the refusal names the reason: the earlier turn has not ended, the check for its processes failed, or which process survived. Separately, a start that cannot take the start lock within 5 s is refused and says so. This fails closed across sessions on purpose: while the clean-up runs, a new runtime child could not be told apart from the stopped start's. Quit during this window is tracked by #203.

### Approval

Fields: id, session id, tool call id, tool kind, title, literal command or target, paths, URLs, payload, sandbox bypass request and reason, MCP server display name, requested time, decision, decided time.

The payload is what a `write` or `mcp` request writes or sends (2.11, approval payload rules): its source (diff, new file contents, file edits or MCP arguments), its text, and whether the runtime sent it. The transcript and journal entry for a request records the payload's source, whether it was sent and its length, and the sandbox bypass line, but not the payload text: file contents can hold secrets and can be 256 KB.

```text
Pending -> Allowed
Pending -> Denied
Pending -> Expired     (only when the optional deny-after timeout is set; treated as Denied)
Pending -> Cancelled   (session stopped or failed)
```

**Journal outcomes** (WB-044, FR-23, #180, #48). Every request the broker registered for a session is journaled with an outcome before the session's journal is completed, however a decision or a stop raced the runtime's events:

- When the session closes, the app disposes the runtime and waits up to 30 s for the session's event pump to apply what is left in the runtime's event stream. It then journals every approval that is still open. A request the adapter never announced is journaled from what was put to the broker.
- An outcome the runtime never reported is journaled from the broker's result: Denied, Expired or Cancelled as that outcome, and no result yet as Cancelled.
- An Allowed decision with no runtime report is journaled as **unconfirmed**: the user allowed it, and the runtime's outcome was not recorded. It is never journaled as Cancelled or Denied. "Unconfirmed" is journal text on an Allowed decision, not a new state; the state machine above is unchanged.
- A request made after the session's journal has closed is refused before it reaches the broker, so no approval is ever pending without a journal to record it (SEC-01 fails closed).

### Transcript entry

Fields: sequence number, time, kind (user, assistant, tool call, tool result, system, member dispatch, approval), text, optional member name, optional tool call id.

## 2.10 Contracts

These shapes are normative in intent, not in exact signature. The Core engineer may adjust names in the pull request that introduces them.

```csharp
public interface ISessionRuntime
{
    RuntimeCapabilities Capabilities { get; }
    Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct);
}

public interface IRuntimeSession : IAsyncDisposable
{
    IAsyncEnumerable<RuntimeEvent> Events { get; }
    Task SendAsync(string input, CancellationToken ct);
    Task StopAsync(CancellationToken ct);
    IReadOnlyCollection<int> ProcessIds { get; }
}

public interface IApprovalBroker
{
    Task<ApprovalDecision> RequestAsync(ApprovalRequest request, CancellationToken ct);
    IReadOnlyList<ApprovalRequest> Pending { get; }
    void Decide(ApprovalId id, ApprovalDecision decision);
}

public interface ISquadHealthRunner { Task<HealthResult> RunAsync(string projectDir, CancellationToken ct); }
public interface ISquadDocumentProvider { Task<DocumentResult> ReadAsync(string projectDir, SquadDocument doc, CancellationToken ct); }
public interface IJournal { /* append session events, record and clear process ids, list past sessions */ }
public interface INotificationService { bool IsSupported { get; } Task NotifyAsync(Notification n); }
public interface IAutostartService { bool IsSupported { get; } Task<bool> IsEnabledAsync(); Task SetEnabledAsync(bool on); }
```

`RuntimeCapabilities` reports what the adapter can do: approvals, steering, model selection, member attribution. The UI hides or disables what the runtime cannot do and says why.

Two M1 changes to these shapes are specified in their issues rather than above: WB-012b changes `IApprovalBroker.RequestAsync` to return `Task<ApprovalResolution>` (`Decision` and `State`), and WB-024 adds `SessionStartRequest.Prompt` and `IRuntimeSession.Agent` (`AgentResolution`).

## 2.11 User experience

| Screen | Contents |
|---|---|
| Sessions | List grouped by state: needs you, running, finished. Each row: project, prompt summary, status, waiting reason, elapsed time. A "New session" button |
| New session | Folder picker, prompt box, agent and model (automatic by default), start |
| Session detail | Tabs: Transcript, Squad, Info. Pending approvals appear inline above the transcript. Input box enabled when the session awaits a reply. Stop button |
| Needs you | Every pending approval and awaiting session. Each approval card: tool kind, title (labelled as agent text), literal command in monospace, paths, URLs, payload with its source (`write` and `mcp`), sandbox bypass warning and reason (`write`), server display name (`mcp`), session and project, "Allow once", "Deny" |
| Settings | The items in FR-27 |
| Doctor | One row per check with ok, warning or failure and the specific reason |
| Tray | Icon state, pending count where the system allows it, menu: Open, Needs you, Quit |

UX rules: an approval card always shows the full literal command, wrapped, never truncated. "Deny" and "Allow once" are never the default button. Destructive or irreversible actions ask once.

The card title is text from the model or the MCP server. It is labelled "Agent says:" and shown below the literal command, never above it as the headline.

Approval payload rules. "Allow once" is enabled only when the whole action is on the card, so these extend the rule that the command is never truncated:

- The payload of a `write` request is the runtime's diff when it is non-empty, otherwise the new file contents when sent, otherwise the file edits when sent (for each edit, the content to be written; a deletion says so). An empty diff counts as not sent: the runtime's schema requires the diff field on every `write` request, so a conforming request always carries one, possibly empty (5.2). The payload of an `mcp` request is its arguments as JSON text: the raw JSON as received, or a lossless serialization of it, never rebuilt through a dictionary (duplicate keys would collapse) or through floating-point numbers (large integers would change). The card shows one source and names it. The payload is shown in monospace, wrapped, and escaped under SEC-10.
- **Line feeds in a diff** (Product Owner decision, 2026-12-21, #62). When the payload shown is the runtime's diff, each line feed (U+000A) is a real line break: the text is split at every line feed and each line is its own row, so n line feeds give n + 1 rows, the last of which can be empty. Empty rows are shown, never collapsed. The line feed itself is not shown as `\n`. Every other character keeps its SEC-10 escape: a carriage return stays `\r` (a CRLF diff shows `\r` at the end of each row), and U+2028, U+2029, U+0085, the vertical tab, the form feed and every other line or paragraph separator stay escaped. A line too long for its row wraps, and when a long line is split into chunks so that the card can render it (T-A8), a continuation is never shown as a new line. Lengths, the 2,000-character preview and its cut still count the raw text, with each line feed as one character. The rule applies on both card surfaces. New file contents, file edits and MCP arguments are not changed by it.
- When a `write` request carries file edits, the card shows every path in them, whichever source is shown as the payload: for each edit, its before path and its after path. A move shows both, labelled as source and destination. An edit with no before side is labelled as a creation, and an edit with no after side as a deletion. These paths are part of the card's paths and follow the rules for paths, including the 2,000-character refusal.
- A payload of at most 2,000 characters is shown whole. A longer payload shows its first 2,000 characters, a cut marker that says how many characters are not shown, and a "Show all" control. "Allow once" stays disabled until "Show all" has put the whole payload on the card, and its accessible name says why. "Deny" is always enabled. The gate is enforced in the allow command itself, keyed by the approval id, not only by the button's enabled state, so a recycled card or an automation peer cannot get around it. It applies on both card surfaces: Needs you and the inline cards in session detail.
- Payload lengths count characters of the raw text before SEC-10 escaping, in UTF-16 code units, as the 2,000-character command refusal counts them.
- A payload longer than 262,144 characters (the SEC-09 figure) is refused unseen and denied, as a command longer than 2,000 characters is. The card says why and gives the length. A payload at the ceiling, in the worst case after escaping, must render without blocking the UI, so that "Deny" stays usable under a flood (T-A8). If it cannot, the ceiling is lowered through a spec change.
- When the runtime sends no payload, the card says that the runtime did not send it and offers only "Deny". For `write` that means an empty or missing diff with no new file contents and no file edits. For `mcp` it means no arguments. New file contents that were sent and are empty, or a file edit whose after side has empty content, are shown as an empty file and can be allowed. MCP arguments sent as `{}` are shown and can be allowed.
- When a `write` request asks to bypass the sandbox, the card shows the app's warning line "Asks to write outside the sandbox" above the payload, and the runtime's reason below it as agent text. The app never applies the sandbox path grant that the runtime offers.
- For `mcp`, the server name is the identity, shown in the literal target. A server display name, when sent, is shown next to it with a label, never in its place. The runtime's read-only flag and permission recommendation are never shown and never used to decide.

Shortening untrusted text for display, on the card, in the transcript or in a notification, cuts the raw text on a code-point boundary before SEC-10 escaping, never after, so that no escape is split. The cut marker is app text outside the escaped text, styled differently from it, and says how many characters were cut.

## 2.12 Platform matrix

| Concern | macOS | Windows | Linux |
|---|---|---|---|
| Tier | 1 | 2 | 3 |
| Tray icon | Built in, click opens the menu | Built in, right-click opens the menu | Works on some desktops only. The app must run without it |
| OS notifications | App-owned native `UNUserNotificationCenter` interop in `Workbench.App` (authorization, post, delegate and click handling), only from inside a `.app` bundle (see the notifications note below). Spike C (H6) delivered banners after a native authorization request. Labs alone does not request authorization: on a clean install it showed no prompt, no Settings entry and no banner (PR #177 run) | `Avalonia.Labs.Notifications`, to be verified in WB-080 | `Avalonia.Labs.Notifications`, to be verified in WB-081 |
| Autostart | LaunchAgent plist | Task Scheduler or Startup entry | systemd user unit or XDG autostart file |
| Starting `squad` | Direct | npm installs a `.cmd` shim. See SEC-05 | Direct |
| Ending an agent | Process tree kill | Process tree kill | Process tree kill |
| Package | `.app` in a DMG | Installer | DEB, AppImage or tarball |
| Trust | Developer ID and notarization | Code signing certificate | None required |
| Settings and logs | Under the user's Application Support and Logs | Under `%APPDATA%` and `%LOCALAPPDATA%` | Under `$XDG_CONFIG_HOME` and `$XDG_STATE_HOME` with the usual fallbacks |

Notifications on macOS: they require the app to run inside a `.app` bundle. A build started with `dotnet run` has no bundle, cannot show a notification, and must report `unsupported` rather than fail or stay silent. On macOS the app owns the whole path through a small native interop in `Workbench.App`: it requests authorization itself before the first notification, posts through `UNUserNotificationCenter`, handles the delegate and banner clicks, and reads the real status with `getNotificationSettingsWithCompletionHandler`. Settings and Doctor show allowed, denied or not determined (denied explains how to enable it in System Settings > Notifications), or an unsupported state with its reason (no `.app` bundle, or the platform check failed). The status is shown as "unknown, notifications may be off in System Settings > Notifications" only if the status read itself fails, and never as "on" or "allowed" in that case. `Avalonia.Labs.Notifications` is not used on macOS because it does not request authorization (PR #177 run: status stayed not determined, no prompt, delivered count 0). Developer ID signing is not needed to deliver a notification but is still needed to distribute the app (Trust row). The Windows and Linux cells are unverified (WB-080, WB-081).

Notes: the tray is the primary "needs you" signal on every system because notifications are the weakest row. squad-hub's `src/service-install.js` is a working reference for all three autostart mechanisms. [Certain] On Windows and Linux, .NET's `Process.Kill(entireProcessTree: true)` ends the whole process tree. [Certain] On macOS that call is unsafe and must not be used: it sends SIGSTOP to the whole tree, then SIGKILLs the root first. When an orphaned root (reparented to launchd) exits while its stopped children share our process group, the kernel sends SIGHUP and SIGCONT to every member of the group, which can end Workbench and anything else in its group. [Certain], captured with dtrace on a CI macOS runner and reproduced locally (#233). Every tree kill in Workbench code therefore goes through Core's `ProcessTree.Kill`. Off macOS it calls `Process.Kill(entireProcessTree: true)`. On macOS it never sends SIGSTOP. It lists descendants with `proc_listchildpids` while the root is alive, SIGKILLs the deepest first, and repeats until a pass finds none. Then it SIGKILLs the root. It signals by process id only, never by name (SEC-04). It refuses a pid of 0 or less, Workbench's own process and Workbench's ancestors. A tree kill inside a dependency (the Copilot SDK's client dispose) is tracked by #240.

## 2.13 Runtime choice and spikes

### Option 1: Copilot SDK through Squad.Agents.AI

The Squad repository ships `Squad.Agents.AI`, a NuGet package that wraps a Squad team as a Microsoft Agent Framework agent on the GitHub Copilot SDK for .NET. [Certain]

| Fact | Confidence |
|---|---|
| It exposes sessions and streaming from C# | [Certain], verified live in Spike A |
| Its `ConfigureSession` hook lets a host replace the permission handler. It runs once per root session. The replacement also receives the shell calls of team members dispatched in that session; members' other tool kinds are not yet verified (WB-036) | [Certain] for the coordinator and for members' shell calls, verified live in Spike A and Spike B |
| Its default permission handler approves everything | [Certain] |
| When it launches a full Copilot CLI (`CliPath` set) it adds `--allow-all`, unless the host already passed one of the five SEC-02 flags. The host cannot strip the flag afterwards: Squad's routing guard restores it | [Certain], verified with a fake executable in Spike A |
| Its source describes three separate CLI permission gates (tools, paths, URLs) that the SDK handler does not cover in that mode | [Certain] as a reading of the source. Not run: the full CLI route is closed by SEC-02 |
| With the SDK's bundled runtime, permissions flow through the SDK handler | [Certain], verified live for the coordinator's shell and URL requests (Spike A) and for team members' shell calls (Spike B). Edit, write, read and MCP tools not yet verified (WB-036) |
| The runtime decides which tool calls ask the permission handler. Shell commands and URL fetches asked; the `task` tool that dispatches a team member did not. A request that is raised waits for the handler | [Certain], verified live in Spike A and Spike B. Whether the SDK requires a handler to be set was not tested |
| A permission handler can wait minutes for a human without the runtime timing out | [Certain] for five minutes, verified live in Spike A. Longer holds not tested |
| The permission request carries the literal command (`fullCommandText`). Paths and URLs come only as the runtime's parse of the command text (`possiblePaths`, `possibleUrls`): relative paths stay relative, and a path outside the project raises no separate request | [Certain] for the command, verified live in Spike A. Paths only partly: they are hints, not a containment guarantee |
| Its event stream identifies which member dispatch an event belongs to (`agentId`). The member's name is the model-supplied `task` argument, not checked against the roster | [Certain] for the dispatch, verified live in Spike B. The name is model-supplied text |
| The SDK's build targets download the Copilot runtime at build time from the `github/copilot-cli` releases, pinned to the SDK's `CopilotCliVersion` (1.0.107 for SDK 1.0.29) and to the runtime identifier, and check it against `SHA256SUMS.txt` from the same release. The runtime is not inside the NuGet package | [Certain], read from SDK 1.0.29's build targets and observed in Spike A |
| With no connection configured and `CliPath` unset, the SDK still starts another executable if `COPILOT_CLI_PATH` is set, and picks another transport if `COPILOT_SDK_DEFAULT_CONNECTION` is set | [Certain], read from SDK 1.0.29 in Spike A |
| The runtime starts GitHub's built-in MCP server under the signed-in user's identity unless the host turns it off | [Certain], observed in Spike B. Whether MCP tool calls reach the permission handler is not verified (WB-036) |

### Option 2: Agent Client Protocol

squad-hub drives `copilot --acp` over standard input and output with JSON-RPC. It is proven to deliver permission requests with the literal command and with `allow_once` and `allow_always` options. [Certain] There is no C# client in this project yet, so it would be written here.

### Decision rule

Run Spike A first. If a permission request can wait five minutes for a human, carries the literal command, and a denial leaves no side effect, choose Option 1. Otherwise run Spike D and choose Option 2. Record the result as an architecture decision record. Everything after milestone M0 is written against `ISessionRuntime`, so only the adapter issues change.

### Result

Spike A met all three conditions on the SDK's bundled runtime, and Spike B showed team members' shell calls reaching the host's handler. WB-011 chose Option 1 on the bundled runtime only, with `Squad.Agents.AI` 2.0.0 and `GitHub.Copilot.SDK` 1.0.29 (runtime 1.0.107). Spike D was not run. The record, the limits the adapter carries and the `RuntimeCapabilities` values are in `docs/adr/0004-agent-runtime.md`. The spike results are in `docs/spikes/spike-a-sdk-approvals.md` and `docs/spikes/spike-b-events.md`.

### Constraints that hold for both options

- The app must start the session. It cannot attach to one started elsewhere.
- Live runs need a signed-in Copilot user and consume the user's entitlement. CI never runs live sessions.

## 2.14 Squad 2.0 integration

All facts in this section were read in Squad source at tag `v2.0.0`. [Certain] unless tagged otherwise.

### Detecting a Squad project

A directory is a Squad project if it or an ancestor up to the repository root contains `.squad/` or `.github/agents/squad.agent.md`. The walk stops at the repository root and never enters the user's home directory as an ancestor.

### Ask Squad, do not re-implement it

Squad resolves the team root, squad directory and state backend with rules that changed between 0.13 and 2.0 and differ per operating system. The app must take `resolvedTeamRoot`, `resolvedSquadDir` and `stateBackend` from `squad health --json` metadata when the Squad CLI is available, and fall back to the project's own `.squad/` when it is not. It must not carry its own copy of Squad's resolver.

### Health

- Command: `squad health --json`, available from Squad 0.13.
- Schema name `squad-health/v1`. Top-level status is `pass` or `fail`.
- Five checks: `team`, `registry-charters`, `routing`, `state-backend`, `env-vars`.
- Per-check status is one of `pass`, `info`, `warn`, `fail`, `skip`. `info` and `warn` were added in 2.0 without a schema rename.
- The process exits 1 when a check fails and still prints valid JSON. A non-zero exit with a valid report is a result, not an outage.
- Unknown extra fields must be ignored. Unknown check ids or statuses must be shown as "unknown", not cause the whole report to be rejected.

### Documents

| Document | File under the squad directory | Mutable state |
|---|---|---|
| team | `team.md` | No |
| routing | `routing.md` | No |
| config | `config.json` | No |
| charter:member | `agents/<member>/charter.md` | No |
| decisions | `decisions.md` | Yes |
| history:member | `agents/<member>/history.md` | Yes |

With `stateBackend` set to `orphan` or `two-layer`, mutable state lives on git refs such as the `squad-state` branch and the working-tree copies can be stale or absent.

### Roster

Squad generates a Team Capabilities block in `.github/agents/squad.agent.md`, introduced by a comment that starts `<!-- squad:capabilities schema=1`. A block marked `status=pending` is a placeholder and must be treated as absent. When the block is missing, pending or malformed, the roster comes from the table in `team.md`. Projects initialized only for hosts other than Copilot have no such file.

### Configuration keys read from `.squad/config.json`

`defaultModel`, `agentModelOverrides`, `modelProfile` (`quality-first`, `balanced`, `economy`, `hydrafusion`), `economyMode` (legacy boolean), `costPolicy.maxCategory` or `models.costPolicy.maxCategory` (`lightweight`, `versatile`, `powerful`), `clients` (host slugs), `stateBackend`, `teamRoot`, `stateLocation`, `projectKey`. Unrecognized values are ignored, not echoed.

### Linked and external teams

A project can point at a team elsewhere through `teamRoot` or keep state outside the repository. In Squad 2.0 a linked project has no local roster or charters.

- **Setting off (not followed).** With the user's "follow external Squad state" setting off, the app explains that the team is linked from a folder outside the project and names the setting that would show it. Nothing about the team is read: no roster (not even the project's own capabilities block, which in a linked project describes no members), no documents, no config notices, and `squad health` is not run. The roster, the config notices and the health line each say "Nothing is read", and each document tab shows the linked explanation (#250 ruling, WB-055, SEC-08).
- **Setting on (followed).** The app reads the roster, the documents and the configuration from the resolved paths, still under SEC-07.
- **Hosts.** The hosts line and the New session hosts warning (FR-18, WB-057) always read `clients` from the project's own `.squad/config.json`, never from the linked team's, whether the team is followed or not: `clients` says which hosts this project was set up for (#57 ruling). So a linked project that is not followed still shows its hosts.

## 2.15 Testing strategy

| Layer | What | Where it runs |
|---|---|---|
| Unit | Domain rules, state machines, parsers | CI, three systems |
| Fixture | Real captured outputs: health reports, config files, capabilities blocks, permission payloads | CI, three systems |
| Core integration | Sessions, approvals, journal and recovery against the fake runtime and a scripted fake agent process | CI, three systems |
| CI build test | Builds or publishes the solution under crafted MSBuild properties, environment or output, and asserts the build, publish or check step fails naming the cause, or passes | CI, three systems |
| Headless UI | View models and views for the approval flow and session list | CI, three systems |
| Side-effect acceptance | A real agent is asked to create a marker file. Allow must create it, deny must not | Local only, needs Copilot |
| Manual smoke | Full approval cycle on each supported system | Local, per release |

Rules:

- Assert side effects, not replies. An agent that ran a denied command would report the denial just as convincingly.
- Every security requirement in 2.7 has a named test.
- A test that needs Copilot or the Squad CLI is tagged and excluded from CI.
- When a bug is fixed, a test that fails without the fix is added in the same pull request.

## 2.16 CI and release

- One workflow builds and tests on `macos-latest`, `windows-latest` and `ubuntu-latest` for every pull request and every push to the default branch.
- Formatting and analyzers run in CI and fail the build.
- A release workflow builds per runtime identifier on a version tag. It is added in milestone M6.
- Version numbers follow SemVer. Releases: v0.1.0 at the end of M4, v0.2.0 at the end of M5, v0.3.0 at the end of M6.
- Tagging and publishing are human sign-off gates.

## 2.17 Technology and conventions

| Item | Choice |
|---|---|
| Language and runtime | C# on .NET 10 |
| SDK | .NET SDK 10.0.405 exactly, pinned in `global.json` with roll-forward disabled (`"rollForward": "disable"`). The analyzer hash guard (WB-012c, #140) pins the source generators each accepted SDK build ships, so adopting a new SDK is a deliberate pull request that adds that SDK's reviewed pins |
| UI | Avalonia 12.2.x, Fluent theme, compiled bindings |
| MVVM | CommunityToolkit.Mvvm |
| Hosting | Microsoft.Extensions.Hosting, DependencyInjection, Logging, Options |
| Tests | xUnit v3, Avalonia.Headless |
| Agent runtime | `Squad.Agents.AI` 2.0.0 and `GitHub.Copilot.SDK` 1.0.29, pinned from the Spike A result (D4) |
| OS notifications | Windows and Linux: `Avalonia.Labs.Notifications` 12.2.0 (unverified there, WB-080, WB-081). macOS: app-owned `UNUserNotificationCenter` interop in `Workbench.App`, with no additional package; `AllowUnsafeBlocks` is enabled for `Workbench.App` only. Both behind `INotificationService` (FR-12, WB-043). No other notification package |
| Storage | JSON Lines and JSON files. No database |
| Packages | Central package management, exact versions, lock files committed |

Conventions: file-scoped namespaces, nullable enabled, warnings as errors, `internal` by default, async all the way with cancellation tokens, no static mutable state, no service locator. Branches are named `squad/{issue-number}-{slug}`. One issue per pull request. Commit messages follow Conventional Commits.

## 2.18 Working agreements

The coordinator records each of these as a team decision during bootstrap.

1. `docs/spec/squad-workbench-spec.md` is the source of truth. Work that contradicts it is wrong until the specification is changed.
2. The specification changes only through a pull request labeled `spec-change` that the Product Owner approves.
3. No issue is started unless it carries `go:yes` and every issue it depends on is closed.
4. One issue, one branch, one pull request. The pull request links the issue and lists which acceptance criteria it meets.
5. Every code change is reviewed by a team member who did not write it. Changes under `area:security` or that touch process spawning, file access or approvals also need the Security reviewer.
6. Milestone exit reviews, tags, releases, publishing, signing and anything that spends money or uses credentials wait for the Product Owner's explicit sign-off. A request to do the work is not the sign-off.
7. Facts tagged [Likely] or [Guessing] in this file are hypotheses. The issue that depends on one verifies it first and records what it found.
8. When an issue turns out to be wrong or too large, the team stops, comments on the issue with what was learned, and asks the Product Owner. It does not silently change scope.
9. Nobody adds a dependency that is not named in section 2.17 without a `spec-change` pull request.
10. Live agent runs during development happen only in disposable test repositories, never in this repository's working tree.

## 2.19 Definition of done

An issue is done when all of these hold:

- Every acceptance criterion is met and checked off in the pull request.
- New behavior has tests at the right layer from 2.15, and CI is green on all three systems.
- Security requirements touched by the change have a named test.
- No new warnings, no skipped tests without a linked issue.
- User-visible behavior is reflected in the user guide once it exists.
- The pull request was reviewed under working agreement 5 and merged by squash.
- For spikes: a written result is committed under `docs/spikes/` with what was tried, what was observed, and the recommendation.

## 2.20 Risks

| Risk | Why it matters | Mitigation |
|---|---|---|
| Approvals cannot be made to wait on the SDK route | Approvals are the whole point | Spike A, with the Agent Client Protocol as fallback |
| Backlog written before the runtime decision | Issues after M0 could assume the wrong adapter | Everything after M0 targets `ISessionRuntime`. Each exit review re-baselines the remaining backlog |
| Cross-platform cost outruns the benefit | Three systems to test, package and sign | Tiers in D3, CI on all three from the first commit, a dedicated pass in M5 |
| macOS notifications are harder than expected | No proven library, and a signed bundle is likely required | Tray icon is the primary signal |
| Windows process spawning | squad-hub found a real command injection through the npm shim | SEC-04 and SEC-05, with a regression test that runs the attack |
| Copilot SDK and Squad package churn | Breaking changes land often | Exact pins, adapter isolation, fixtures |
| No phone approvals | It was squad-hub's headline feature | Accepted for v1. Core has no UI dependency |
| Long transcripts | A fast stream can make a desktop list sluggish | Virtualized list, plain text, bounded buffer, batched updates |
| Scope creep toward parity | Months of work | The non-goals in 2.3 |
| Solo maintenance | One human reviewer | Small surface, no network listener, mandatory agent review plus human exit gates |

## 2.21 What has not been verified

- Superseded by Spike A and Spike B (2.13, Result): live Copilot sessions were run through `Squad.Agents.AI` and the Copilot SDK. Only the behaviour those spikes name was verified; the rest of this plan was not run against them.
- The tray and notification rows in 2.12 come from documentation, not from testing.
- Whether hosts other than Copilot expose a usable approval surface was not checked.
- One web search found no existing product named "Squad Workbench". That is not a trademark check.
- The published versions of `Squad.Agents.AI` and `GitHub.Copilot.SDK` were read from NuGet at Spike A. `Squad.Agents.AI` 2.0.0 requires `GitHub.Copilot.SDK` 1.0.29 or later (its nuspec, which is authoritative). Its packaged README, which still names version 1.0.0 and SDK 1.0.14, is stale.

---

# Part 3. Delivery plan

## 3.1 Shape of the plan

Eight milestones. Each ends with an exit review issue owned by the Product Owner. The exit review confirms the exit criteria, re-baselines the remaining backlog against what was learned, and is the only place a milestone is declared complete.

## 3.2 Milestones

### M0 Foundations and spikes

- **Goal:** settle the open decisions, prove the runtime can hold an approval for a human, prove the Avalonia shell basics, and stand up the repository, CI and test tooling.
- **Exit criteria:** runtime decision recorded. Spike results committed. CI green on three systems for an empty solution. Fake runtime and real fixtures available. Threat model written.
- **Release:** v0.1.0

### M1 Walking skeleton

- **Goal:** start one real session from the app, watch its transcript, stop it, with nothing left running.
- **Exit criteria:** a real Squad task run from the app on macOS. Process tree ends on stop. Journal records the session. CI green on three systems.
- **Release:** v0.1.0

### M2 Approvals

- **Goal:** every tool approval reaches a human and is answered from the app.
- **Exit criteria:** an agent stalls for approval, the tray shows it, the user answers, the agent continues. Deny leaves no side effect. Security review passed.
- **Release:** v0.1.0

### M3 Squad tab and health

- **Goal:** show Squad 2.0 team state correctly next to the session.
- **Exit criteria:** roster, documents, models, hosts, state backend and health are correct on fixtures from real Squad 2.0 projects, including linked and non-local backend cases.
- **Release:** v0.1.0

### M4 Daily-driver hardening on macOS

- **Goal:** make it the tool the owner uses instead of a terminal.
- **Exit criteria:** one week of daily use on macOS with no orphaned agents and no lost approvals. Crash recovery works. Doctor, settings, autostart and single instance are in. v0.1.0 tagged.
- **Release:** v0.1.0

### M5 Windows and Linux pass

- **Goal:** verify and fix the app on Windows and Linux.
- **Exit criteria:** one full approval cycle completed by hand on each system that will be called supported. The Windows spawn regression test passes. Support matrix published. v0.2.0 tagged.
- **Release:** v0.2.0

### M6 Packaging and distribution

- **Goal:** an installable build per system.
- **Exit criteria:** a clean machine on each supported system installs and runs the app. Release workflow produces artifacts and checksums. Signing done if D6 says to distribute. v0.3.0 tagged.
- **Release:** v0.3.0

### M7 Optional

- **Goal:** hold ideas that are out of scope for v1 so they are not lost.
- **Exit criteria:** none. Issues here are not scheduled and stay closed to work until the Product Owner promotes one.
- **Release:** backlog

## 3.3 Issue counts

| Milestone | Release | Issues | Human-owned | Conditional |
|---|---|---|---|---|
| M0 Foundations and spikes | v0.1.0 | 18 | 2 | 2 |
| M1 Walking skeleton | v0.1.0 | 21 | 2 | 0 |
| M2 Approvals | v0.1.0 | 14 | 1 | 1 |
| M3 Squad tab and health | v0.1.0 | 14 | 1 | 1 |
| M4 Daily-driver hardening on macOS | v0.1.0 | 15 | 2 | 1 |
| M5 Windows and Linux pass | v0.2.0 | 12 | 1 | 0 |
| M6 Packaging and distribution | v0.3.0 | 11 | 1 | 2 |
| M7 Optional | backlog | 8 | 0 | 0 |
| Total | | 113 | 10 | 7 |

The table counts the issue blocks in Part 4, so it includes issues added after the bootstrap: WB-012b and WB-024b in M1 (the Product Owner's rulings of 2026-12-13), WB-012c and WB-022b in M1 (the Product Owner's decisions of 2026-12-13), and WB-015b in M0, the checklist fix opened as #119 during M0. WB-017 is counted in M1, where the Product Owner moved it on 2026-12-13. The check in section 1.9 compares it with the Part 4 blocks and their issues, whenever they were created. Follow-up issues (section 1.9) are milestone scope but are not counted here.

## 3.4 Dependency rules

- An issue depends only on issues in the same or an earlier milestone.
- Within a milestone, work the issues in dependency order. Issues with no unmet dependencies can run in parallel.
- Issues labeled `conditional` state the decision or spike result that decides their scope. If the condition goes the other way, the issue is closed as not planned at the exit review, with a comment.

---

# Part 4. Backlog

Every block below becomes one GitHub issue during bootstrap. The block heading is the issue title. The issue body is the text from "Context" through the end of "Acceptance criteria".

## Milestone M0 Foundations and spikes

### [WB-001] Record the decisions in section 2.4 as architecture decision records

- Milestone: M0 Foundations and spikes
- Labels: `type:docs`, `priority:p0`, `release:v0.1.0`, `area:docs`
- Owner role: lead
- Depends on: none
- Spec refs: 2.4, 2.18

**Context**

Section 2.4 lists twelve decisions with defaults. They need to live in the repository as individual records so later changes are visible and reviewable.

**Tasks**

- [ ] Create `docs/adr/` with a short README that explains the format and numbering
- [ ] Write one record per decision D1 to D12 with context, decision, status and consequences
- [ ] Mark each record "decided" or "assumed" exactly as section 2.4 does
- [ ] Link every record back to the specification section it comes from

**Acceptance criteria**

- [ ] Twelve records exist under `docs/adr/` and match section 2.4
- [ ] Assumed decisions are clearly marked and name WB-002 as the confirmation step
- [ ] No record contradicts the specification

### [WB-002] Product Owner: confirm or change the assumed decisions

- Milestone: M0 Foundations and spikes
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:docs`, `conditional`, `human`
- Owner role: human
- Depends on: WB-001
- Spec refs: 2.4

**Context**

Decisions D3, D5, D6, D7, D8 and D12 are assumptions made so the backlog could be written. The Product Owner confirms or changes each one before the spikes finish.

**Tasks**

- [ ] Read the six assumed records
- [ ] Answer each one: confirm, or state the change
- [ ] Decide the platform tiers in D3, and whether anyone will run this on Windows or Linux
- [ ] Decide in D6 whether other people will install the app, which controls signing work in M6
- [ ] Confirm license, app name, application id and repository name

**Acceptance criteria**

- [ ] Every assumed record is updated to "decided" with the Product Owner named
- [ ] Any change that affects other sections is raised as a `spec-change` pull request
- [ ] Issues labeled `conditional` that depend on D6 have a comment stating the outcome

### [WB-003] Create the solution, the four projects and the build conventions

- Milestone: M0 Foundations and spikes
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:core`, `area:ci`
- Owner role: core
- Depends on: WB-001
- Spec refs: 2.8, 2.17, NFR-01, NFR-07, NFR-11

**Context**

The spikes and every later issue need a buildable solution with the project boundaries from section 2.8 enforced from the first commit.

**Tasks**

- [ ] Create `Workbench.sln` with `src/Workbench.Core`, `src/Workbench.App`, `src/Workbench.Cli` and `tests/Workbench.Tests`, all targeting .NET 10
- [ ] Add `Directory.Build.props` with nullable enabled, warnings as errors, file-scoped namespaces and analyzers
- [ ] Add central package management with exact versions and commit lock files
- [ ] Add `.editorconfig` and `.gitattributes` that normalize line endings
- [ ] Add an architecture test that fails if `Workbench.Core` references Avalonia or either of the other projects
- [ ] Make `Workbench.App` start an empty Avalonia window and `Workbench.Cli` print its version

**Acceptance criteria**

- [ ] `dotnet build` and `dotnet test` succeed from a clean clone on macOS
- [ ] The architecture test fails when a forbidden reference is added and passes when it is removed
- [ ] No package is referenced without an exact version

### [WB-004] Add CI that builds and tests on macOS, Windows and Ubuntu

- Milestone: M0 Foundations and spikes
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:ci`
- Owner role: platform
- Depends on: WB-003
- Spec refs: 2.16, NFR-03

**Context**

Cross-platform is protected from the first commit by building and testing on all three systems for every pull request.

**Tasks**

- [ ] Add one workflow with a matrix of `macos-latest`, `windows-latest` and `ubuntu-latest`
- [ ] Restore with locked mode, build in Release, run tests, upload test results
- [ ] Run formatting and analyzers and fail on violations
- [ ] Exclude tests tagged as needing Copilot or the Squad CLI
- [ ] Require the workflow on the default branch through a branch protection note for the Product Owner to apply

**Acceptance criteria**

- [ ] A pull request shows three passing jobs
- [ ] A deliberate formatting error fails CI
- [ ] Tests tagged live do not run in CI
- [ ] The README shows the build status

### [WB-005] Write the developer setup guide and a prerequisite check script

- Milestone: M0 Foundations and spikes
- Labels: `type:docs`, `priority:p1`, `release:v0.1.0`, `area:docs`, `area:platform`
- Owner role: platform
- Depends on: WB-003
- Spec refs: 0.1, 2.17

**Context**

Humans and agents need one place that says what must be installed and one command that checks it.

**Tasks**

- [ ] Write `docs/dev/setup.md` covering the .NET 10 SDK, Copilot CLI, Squad CLI, GitHub CLI and Claude Code, per operating system
- [ ] Add a cross-platform script under `scripts/` that reports the version of each tool and whether Copilot is signed in
- [ ] Document how to run the app, the command-line harness and the tests
- [ ] Document which tests are local only and why

**Acceptance criteria**

- [ ] A new contributor can go from clone to a running empty app using only the guide
- [ ] The script exits non-zero and names what is missing when a prerequisite is absent
- [ ] The guide matches section 0.1

### [WB-006] Add a script that creates disposable Squad test repositories

- Milestone: M0 Foundations and spikes
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:ci`, `area:squad`
- Owner role: tester
- Depends on: WB-003
- Spec refs: 2.15, 2.18

**Context**

Working agreement 10 forbids live agent runs in this repository. Spikes and acceptance tests need throwaway Squad projects that can be created and deleted on demand.

**Tasks**

- [ ] Add a script that creates a temporary git repository, runs `squad init` for the Copilot client, and prints its path
- [ ] Add variants: a plain repository with no Squad, a project with a non-local state backend, and a linked project
- [ ] Add a cleanup command that removes everything the script created
- [ ] Document usage in `docs/dev/setup.md`

**Acceptance criteria**

- [ ] One command produces a fresh Squad 2.0 project outside this repository
- [ ] Each variant is created without manual steps
- [ ] Cleanup leaves no directories or branches behind

### [WB-007] Spike A: hold a Copilot permission request for a human through the SDK

- Milestone: M0 Foundations and spikes
- Labels: `type:spike`, `priority:p0`, `release:v0.1.0`, `area:runtime`, `area:security`
- Owner role: core
- Depends on: WB-003, WB-006
- Spec refs: 2.13, SEC-01, SEC-02, FR-07, FR-08

**Context**

The whole product depends on a permission request waiting for a human. Section 2.13 lists this as unproven on the SDK route. This spike settles it.

**Tasks**

- [ ] Read the published versions of `Squad.Agents.AI` and `GitHub.Copilot.SDK` on NuGet and record them
- [ ] Write a console program that starts a Squad session in a disposable repository with a custom permission handler and no permission-opening flags
- [ ] Ask the agent to append a marker line to a file
- [ ] Hold the request for five minutes, then allow it, and confirm the file changed
- [ ] Repeat and deny, and confirm the file did not change
- [ ] Record exactly what the permission request contains: tool kind, literal command, paths, URLs
- [ ] Check all three gates: a tool call, a path outside the project, and a URL fetch
- [ ] Record whether the bundled runtime or a full Copilot CLI was used and how each behaves

**Acceptance criteria**

- [ ] A written result exists at `docs/spikes/spike-a-sdk-approvals.md` with observations for each task
- [ ] The result states pass or fail against the decision rule in section 2.13
- [ ] Captured request payloads are saved as fixtures with secrets removed
- [ ] Committed permission payload fixtures under `tests/fixtures/runtime/copilot-sdk/` include at least one execute (`shell`) request, one execute request that writes a file (including a path outside the project, shown in `possiblePaths`), and one URL-fetch (`url`) request, with secrets removed
- [ ] No permission-opening flag was used in any run

### [WB-008] Spike B: read the session event stream and identify the working member

- Milestone: M0 Foundations and spikes
- Labels: `type:spike`, `priority:p1`, `release:v0.1.0`, `area:runtime`, `area:squad`
- Owner role: core
- Depends on: WB-007
- Spec refs: 2.13, FR-19, FR-04

**Context**

The transcript and the "who is working" strip both depend on what the runtime event stream contains.

**Tasks**

- [ ] Extend the Spike A program to print every session event with its type and key fields
- [ ] Run a task that makes the coordinator dispatch at least two team members
- [ ] Record which events mark a member dispatch starting and finishing, and what names they carry
- [ ] Record which events carry assistant text, tool calls and tool results
- [ ] Save a full event stream as a fixture

**Acceptance criteria**

- [ ] A written result exists at `docs/spikes/spike-b-events.md`
- [ ] The result says whether member attribution is reliable, partial or absent
- [ ] A mapping from runtime events to the transcript entry kinds in section 2.9 is proposed
- [ ] An event stream fixture is committed

### [WB-009] Spike C: Avalonia tray icon, hide to tray and one notification

- Milestone: M0 Foundations and spikes
- Labels: `type:spike`, `priority:p0`, `release:v0.1.0`, `area:app`, `area:platform`, `os:macos`, `os:windows`
- Owner role: ui
- Depends on: WB-003
- Spec refs: 2.12, FR-10, FR-11, FR-12

**Context**

The app model in section 2.8 assumes a tray-resident process. The notification row in section 2.12 is unproven on macOS.

**Tasks**

- [ ] Build a throwaway Avalonia 12.2 app with a tray icon, a menu, and a window that hides on close
- [ ] Verify the process stays alive with the window hidden and that Quit ends it
- [ ] Change the tray icon between three states at run time
- [ ] Try an operating system notification on macOS with `Avalonia.Labs.Notifications`, then with the notification library fork, then with native code, and record what works unsigned and what needs a signed bundle
- [ ] Run the same app on a Windows machine or virtual machine and record tray and notification behavior
- [ ] Record Linux findings if a Linux desktop is available, otherwise say it was not tested

**Acceptance criteria**

- [ ] A written result exists at `docs/spikes/spike-c-shell.md` with a table per operating system
- [ ] The result names the notification approach to use on macOS and on Windows, or says none is viable
- [ ] The result says whether a pending count can be shown on the tray icon on each system
- [ ] Throwaway code is not merged into `src/`

### [WB-010] Spike D: minimal C# client for the Agent Client Protocol

- Milestone: M0 Foundations and spikes
- Labels: `type:spike`, `priority:p1`, `release:v0.1.0`, `area:runtime`, `conditional`
- Owner role: core
- Depends on: WB-007
- Spec refs: 2.13, 5.2

**Context**

Fallback for the runtime decision. Do this only if Spike A fails the decision rule. If Spike A passes, close this issue as not planned at the exit review.

**Tasks**

- [ ] Start `copilot --acp` as a child process in a disposable repository
- [ ] Implement just enough JSON-RPC over standard input and output to initialize, create a session, send a prompt and read updates
- [ ] Receive a permission request, hold it five minutes, answer allow once, and confirm the side effect
- [ ] Repeat with a denial and confirm no side effect
- [ ] Record how agent selection and model selection are requested over the protocol

**Acceptance criteria**

- [ ] A written result exists at `docs/spikes/spike-d-acp.md`
- [ ] The result states pass or fail against the decision rule in section 2.13
- [ ] Committed permission payload fixtures under `tests/fixtures/runtime/acp/` include at least one execute, one file-write and one URL-fetch request, as the Agent Client Protocol represents them, with secrets removed
- [ ] An estimate of the work to make this a production adapter is included

### [WB-011] Record the runtime decision

- Milestone: M0 Foundations and spikes
- Labels: `type:docs`, `priority:p0`, `release:v0.1.0`, `area:runtime`, `area:docs`
- Owner role: lead
- Depends on: WB-007, WB-008, WB-010
- Spec refs: 2.13, 2.4

**Context**

Decision D4 is pending. Everything in M1 that touches the adapter needs it settled and written down.

**Tasks**

- [ ] Apply the decision rule in section 2.13 to the spike results
- [ ] Update the D4 record with the chosen option, pinned package versions and the evidence
- [ ] List what the chosen runtime cannot do, as `RuntimeCapabilities` values
- [ ] Comment on every `conditional` issue whose scope this decides
- [ ] Raise a `spec-change` pull request if the spikes contradict any fact in section 2.13

**Acceptance criteria**

- [ ] The D4 record is "decided" and cites the spike documents
- [ ] Package versions for the adapter are pinned in central package management
- [ ] Each affected conditional issue has a comment stating its outcome

### [WB-012] Define the runtime adapter contracts and runtime events

- Milestone: M0 Foundations and spikes
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`, `area:runtime`
- Owner role: core
- Depends on: WB-011
- Spec refs: 2.10, 2.9, NFR-08

**Context**

All work after M0 targets `ISessionRuntime`. The contracts must exist before the fake runtime and the real adapter can be written in parallel.

**Tasks**

- [ ] Add `ISessionRuntime`, `IRuntimeSession`, `SessionStartRequest`, `RuntimeCapabilities` and the `RuntimeEvent` hierarchy to `Workbench.Core`
- [ ] Cover these events: text, tool call started and finished, permission requested, awaiting input, member dispatch started and finished, completed, failed
- [ ] Add `IApprovalBroker` and the approval request and decision types
- [ ] Document each type with what the adapter must guarantee, including ordering and cancellation

**Acceptance criteria**

- [ ] The contracts compile with no reference to any SDK package
- [ ] Every runtime event maps to a transcript entry kind or a state change in section 2.9
- [ ] The Lead has reviewed the contracts against both runtime options

### [WB-013] Build the fake runtime and scenario scripts for tests

- Milestone: M0 Foundations and spikes
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`, `area:runtime`, `area:ci`
- Owner role: tester
- Depends on: WB-012
- Spec refs: 2.15, NFR-02

**Context**

CI cannot run live sessions. Core integration tests need a runtime that plays scripted scenarios deterministically.

**Tasks**

- [ ] Implement `FakeSessionRuntime` that emits a scripted list of runtime events with controllable timing
- [ ] Support scenarios: plain completion, one approval, several concurrent approvals, awaiting input, failure, and a hang
- [ ] Add a tiny fake agent executable that spawns a child process, so process tree termination can be tested for real
- [ ] Provide helpers that assert on state transitions and on the order of events

**Acceptance criteria**

- [ ] A test can run a full session with an approval using only the fake runtime
- [ ] The fake agent process and its child are both gone after a stop, verified on all three systems in CI
- [ ] Scenarios are data, not code copied between tests

### [WB-014] Capture real fixtures from Squad 2.0 projects

- Milestone: M0 Foundations and spikes
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:squad`, `area:ci`
- Owner role: tester
- Depends on: WB-006
- Spec refs: 2.14, 5.1, 2.15

**Context**

Parsers must be tested against what Squad 2.0 actually writes, not against examples typed from memory.

**Tasks**

- [ ] Capture `squad health --json` from: a healthy project, a project that reports `info`, one that reports `warn`, one that fails, and a directory with no squad
- [ ] Capture `.squad/config.json` variants covering model profile, cost policy, clients and each state backend
- [ ] Capture a complete and a pending capabilities block, and a `team.md` roster
- [ ] Capture a linked project layout
- [ ] Remove user names and absolute paths, and record the Squad version each fixture came from
- [ ] Store everything under `tests/fixtures/squad/` with a README

**Acceptance criteria**

- [ ] Each listed case has a fixture file
- [ ] Every fixture names the Squad version that produced it
- [ ] No fixture contains a real user name, token or home directory path

### [WB-015] Write the threat model and the security test checklist

- Milestone: M0 Foundations and spikes
- Labels: `type:docs`, `priority:p0`, `release:v0.1.0`, `area:security`, `area:docs`
- Owner role: security
- Depends on: WB-001
- Spec refs: 2.7

**Context**

The app starts agents that run commands and reads files chosen by repository content. The security requirements need an explicit model and a named test for each.

**Tasks**

- [ ] Write `docs/security/threat-model.md`: assets, trust boundaries, and threats from a hostile repository, a hostile agent output, and a hostile PATH
- [ ] Map every requirement SEC-01 to SEC-15 to the threat it answers
- [ ] Create `docs/security/checklist.md` listing the test that will prove each requirement and the issue that adds it
- [ ] Describe the Windows shim injection found in squad-hub as a worked example

**Acceptance criteria**

- [ ] Every SEC requirement appears in the checklist with an owning issue
- [ ] The threat model names what is out of scope and why
- [ ] The Lead and the Product Owner have read it

### [WB-015b] Fix SEC-05 and SEC-07 rows in the security checklist

- Milestone: M0 Foundations and spikes
- Issue: #119 (the suffixed ID does not follow WB-N = #N)
- Labels: `type:docs`, `priority:p2`, `release:v0.1.0`, `area:security`, `area:docs`
- Owner role: security
- Depends on: WB-015
- Spec refs: 2.7, SEC-05, SEC-07

**Context**

Bishop's triage of four automated review comments on PR #111 (WB-015) found real gaps in `docs/security/checklist.md` and one wording issue in `docs/security/threat-model.md`. The Product Owner approved fixing them on 2026-12-12 (see `.squad/decisions.md`).

**Tasks**

- [ ] SEC-05: make WB-049 the M3 owning issue with `Sec05_OnlyShimPresent_ReportsUnavailable` as the owning test, move WB-078's `Sec05_PathDirectoryWithCommandSeparators_NoSideEffect` to "Also covered by" as the M5 follow-up, and update the SEC-05 detail header, so WB-061's review no longer depends on an M5 test
- [ ] SEC-05: add a control run to the WB-078 attack test that proves the fixture really triggers the injection when executed directly through `cmd.exe`
- [ ] SEC-07: add proposed rows for symlinked `config.json` (WB-051) and symlinked `squad.agent.md` / `team.md` (WB-052) refused before open, add WB-051 and WB-052 to "Also covered by", and update the gaps section to point at the spec-change that adds the criteria
- [ ] threat-model.md: reword the batch-file injection sentence so it states the unquoted-command-line prerequisite, keeping the `[Inferred]` label

**Acceptance criteria**

- [ ] WB-061's SEC-05 row can pass at M3 without any M5 issue
- [ ] Every Squad-tab file read has a SEC-07 test row
- [ ] The SEC-05 attack test is shown to be a real attack by its control run
- [ ] No other checklist row changes meaning

### [WB-016] Add license, notice, contribution and security files

- Milestone: M0 Foundations and spikes
- Labels: `type:docs`, `priority:p1`, `release:v0.1.0`, `area:docs`
- Owner role: docs
- Depends on: WB-001
- Spec refs: 2.4, 2.18

**Context**

The repository needs its legal and process files before code lands.

**Tasks**

- [ ] Add `LICENSE` per decision D7
- [ ] Add `NOTICE` with the attribution rule from decision D12, empty of entries until code is ported
- [ ] Add `README.md` with what the project is, its status, and links to the specification and setup guide
- [ ] Add `CONTRIBUTING.md` restating the working agreements, and `SECURITY.md` with how to report a problem
- [ ] Add a pull request template with the acceptance criteria and definition of done checklist

**Acceptance criteria**

- [ ] All five files exist and agree with the specification
- [ ] The pull request template is applied to new pull requests
- [ ] The README does not claim any feature that does not exist yet

### [WB-018] Milestone M0 exit review

- Milestone: M0 Foundations and spikes
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:docs`, `human`
- Owner role: human
- Depends on: WB-002, WB-004, WB-005, WB-007, WB-008, WB-009, WB-010, WB-011, WB-012, WB-013, WB-014, WB-015, WB-016
- Spec refs: 3.2, 2.18

**Context**

The Product Owner confirms M0 is complete and re-baselines the remaining backlog against what the spikes found.

**Tasks**

- [ ] Check each exit criterion for M0 in section 3.2
- [ ] Read the three or four spike results and the runtime decision
- [ ] Close conditional issues whose condition went the other way, with a comment
- [ ] Review M1 to M6 issues for anything the spikes invalidated and raise `spec-change` pull requests as needed
- [ ] Decide whether to release M1 by applying `go:yes`

**Acceptance criteria**

- [ ] Every M0 exit criterion is confirmed in a comment on this issue
- [ ] The remaining backlog has been reviewed and any changes are recorded
- [ ] The Product Owner has stated in writing that M0 is complete

## Milestone M1 Walking skeleton

### [WB-019] Implement the session domain model and state machine

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`
- Owner role: core
- Depends on: WB-012
- Spec refs: 2.9, FR-03

**Context**

Sessions, their states and transcript entries are the vocabulary every other module uses.

**Tasks**

- [ ] Implement `Session`, `SessionId`, `SessionStatus` and the transition rules in section 2.9
- [ ] Implement `TranscriptEntry` with the kinds in section 2.9
- [ ] Reject illegal transitions with a clear error
- [ ] Raise a domain event on every state change

**Acceptance criteria**

- [ ] Every legal transition has a test and every illegal one is rejected by a test
- [ ] Terminal states cannot be left
- [ ] The types have no dependency on any runtime or UI package

### [WB-020] Implement the per-user settings store

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:core`, `area:platform`
- Owner role: core
- Depends on: WB-003
- Spec refs: FR-27, 2.12, SEC-08, SEC-14

**Context**

Settings hold security-relevant choices that a repository must not be able to change, so they live in the user profile only.

**Tasks**

- [ ] Define the settings schema with defaults: session limit, start at login, notifications, follow external Squad state (off), deny-after timeout (off), log level
- [ ] Resolve the settings directory per operating system as in section 2.12
- [ ] Load, validate and save atomically, and fall back to defaults on a corrupt file while keeping a backup
- [ ] Expose settings through the options pattern with change notification

**Acceptance criteria**

- [ ] A corrupt settings file does not stop the app and is preserved as a backup
- [ ] No code path reads settings from inside a project directory
- [ ] Paths resolve correctly on all three systems in CI

### [WB-021] Add structured logging with redaction

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:core`, `area:security`
- Owner role: core
- Depends on: WB-003
- Spec refs: NFR-10, SEC-13

**Context**

Diagnosing agent sessions needs logs, and those logs must never leak secrets.

**Tasks**

- [ ] Configure Microsoft.Extensions.Logging with a rolling file sink in the per-user log directory
- [ ] Add a redactor that masks values of variables and arguments whose names look like tokens, secrets, passwords or keys
- [ ] Never log full environment blocks or full transcripts at default level
- [ ] Add a log level setting and a way to open the log folder

**Acceptance criteria**

- [ ] A test proves a token-like value passed through the logger is masked
- [ ] Logs rotate and are capped in size
- [ ] Default logging contains no transcript text

### [WB-022] Implement the journal: session events and child process records

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`
- Owner role: core
- Depends on: WB-019, WB-020
- Spec refs: 2.8, FR-23, FR-24, NFR-05

**Context**

The journal is what lets a restart show history and lets startup find agent processes left by a crash.

**Tasks**

- [ ] Write one JSON Lines file per session with a header and appended transcript entries and state changes
- [ ] Write a separate process record with the process ids each session owns, updated on start and cleared on clean exit
- [ ] Flush so that a crash loses at most the last entry
- [ ] Tolerate a truncated last line when reading
- [ ] Version the format in the header

**Acceptance criteria**

- [ ] Killing the test host mid-write leaves a journal that reads back without error
- [ ] Process records are present while a session runs and absent after a clean stop
- [ ] The format version is checked on read

### [WB-023] Detect Squad projects, repository roots and the agent to request

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`, `area:squad`, `area:security`
- Owner role: core
- Depends on: WB-019
- Spec refs: 2.14, FR-01, FR-02, SEC-11, SEC-14

**Context**

Starting a session needs to know whether the folder is a Squad project and which agent to ask for, without being steered by an unrelated ancestor directory.

**Tasks**

- [ ] Walk up from the chosen folder to the repository root looking for `.squad/` or `.github/agents/squad.agent.md`
- [ ] Stop at the repository root and never treat the home directory as an ancestor match
- [ ] Apply the precedence: explicit choice by the user, then a project file `.squad-workbench.json` that may set agent and model only, then Squad detection, then the default agent
- [ ] Validate agent and model names against the pattern in SEC-11 and ignore invalid ones with a warning

**Acceptance criteria**

- [ ] A Squad marker in an unrelated parent folder is not picked up
- [ ] A project file containing anything other than agent and model is rejected for those extra keys
- [ ] An invalid agent name never reaches the runtime, proven by test

### [WB-022b] Shared safe file open: move RegularFile to a shared namespace and use it for journal and process-record reads

- Milestone: M1 Walking skeleton
- Issue: #146 (the suffixed ID does not follow WB-N = #N)
- Labels: `type:chore`, `priority:p1`, `release:v0.1.0`, `area:core`, `area:security`
- Owner role: core
- Reviewer: Ripley (lead) and Bishop (security)
- Depends on: WB-022, WB-023
- Spec refs: 2.8, FR-24, SEC-14

**Context**

Opened by the Product Owner's decision of 2026-12-13, following the review of PR #144 (WB-022). Core has two ways to open a file for reading only when it is a regular file:

- `RegularFile.OpenForRead` in `Workbench.Core.SquadContext` (WB-023, PR #142). On macOS and Linux it opens with `O_NOFOLLOW | O_NONBLOCK` and checks the open handle with `fstat`, so a FIFO never blocks and nothing can be swapped in between the check and the read. On Windows it opens with `FileShare.Read` only.
- `JournalFiles.OpenRegularForRead` (WB-022, PR #144). It checks the path (lstat), then refuses an empty file, which is what keeps it from opening a FIFO or device, and checks the stream again. It opens with `FileShare.ReadWrite | FileShare.Delete`, because a journal is read while its session still writes it.

The path-based check leaves a window between check and open. That window needs a process already running as the user, which threat model section 8 puts out of scope, so this is hardening, not a gap in WB-022's acceptance criteria. One safe-open primitive is still easier to review and to keep right than two.

**Tasks**

- [ ] Move `RegularFile` from `Workbench.Core.SquadContext` to a shared internal namespace, for example `Workbench.Core.IO`, keeping it `internal`
- [ ] Add a share-mode parameter to `RegularFile.OpenForRead`, so a caller can ask for `FileShare.ReadWrite | FileShare.Delete`. `ProjectFile` keeps `FileShare.Read`
- [ ] Use it in `JournalFiles.OpenRegularForRead`, which `JournalReader` and the process-record reads in `ProcessRecordStore` both call, with `FileShare.ReadWrite | FileShare.Delete`
- [ ] On macOS and Linux, make the journal's regular-file check on the open handle (`O_NOFOLLOW | O_NONBLOCK` and `fstat`) instead of on the path and the zero-size rule. Keep the size limit and the existing exceptions: `JournalFormatException` with `NotAJournal` or `TooLarge`, and `FileNotFoundException` for a missing file
- [ ] Keep the WB-023 tests (PR #142) passing unchanged in what they assert, including the FIFO and socket tests in `ProjectFileTests`

**Acceptance criteria**

- [ ] `RegularFile` no longer lives in `Workbench.Core.SquadContext`, and `ProjectFile`, `JournalReader` and `ProcessRecordStore` all read through it
- [ ] On macOS and Linux, a FIFO named as a journal file and a FIFO named as a process record are refused as `NotAJournal` without blocking, with no writer attached, proven by tests that finish within a time limit. The refusal comes from the handle check (`O_NONBLOCK` and `fstat`), not from the file's size
- [ ] A journal can still be read while another handle has it open for writing, on every operating system in CI
- [ ] Every WB-022 and WB-023 test passes unchanged in what it asserts

### [WB-012b] Approval broker: RequestAsync returns ApprovalResolution(Decision, State)

- Milestone: M1 Walking skeleton
- Issue: #133 (the suffixed ID does not follow WB-N = #N)
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`, `area:security`
- Owner role: core
- Depends on: WB-012
- Blocks: WB-024 must not merge before this issue
- Spec refs: 2.10, SEC-01, SEC-03

**Context**

Opened by the Product Owner's ruling S4 on the M1 design review (2026-12-13). WB-012's `PermissionResolved` can report `ApprovalState.Expired`, but `IApprovalBroker.RequestAsync` returns only an `ApprovalDecision` (`AllowOnce` or `Deny`). An adapter therefore cannot tell a request that expired (the deny-after timeout, WB-045) from one a human denied, and the WB-013 fake reports every deny that did not come from the end of the session as `Denied`. This gap was recorded during the review of PR #128 (WB-013).

The ruling: `RequestAsync` returns an `ApprovalResolution(Decision, State)`, so the adapter learns the decision and the final `ApprovalState` from one atomic result instead of reading the outcome back from the broker. The change must land before WB-024 (#24) merges, so the Copilot adapter's permission handler is written once against the new contract, and before WB-035 implements the real broker.

The fail-closed rules do not change. The only path to allow is still a non-null `AllowOnce` decision from `RequestAsync` followed by a successfully yielded `PermissionResolved`; every other exit from the handler is deny (SEC-01, SEC-03).

**Tasks**

- [ ] Add `ApprovalResolution` in `src/Workbench.Core/Approvals/` with `Decision` (`ApprovalDecision`) and `State` (`ApprovalState`), and document the valid pairs: `AllowOnce` only with `Allowed`; `Deny` with `Denied`, `Expired` or `Cancelled`; never `Pending`
- [ ] Change `IApprovalBroker.RequestAsync` to return `Task<ApprovalResolution>`, and update its documentation: an always-denied kind completes at once as `Deny`/`Denied`; a cancelled token completes as `Deny`/`Cancelled` without throwing; the deny-after timeout completes as `Deny`/`Expired`
- [ ] Update the adapter guarantees in the `IApprovalBroker` remarks: `PermissionResolved.Outcome` is taken from `State`, and allow is still decided only by `Decision == ApprovalDecision.AllowOnce` on a non-null result, never from `State` alone and never by `!= Deny`
- [ ] Update `FakeApprovalBroker`, `FakeRuntimeSession` and `FakeSessionRuntime` (and the scenario driver where it reads the decision) so the fake reports the state the broker recorded, and so a fake broker that can expire a request reports `Expired`
- [ ] Update the WB-012 contract tests (`tests/Workbench.Tests/Approvals/ApprovalContractTests.cs`) and the WB-013 fake tests to the new return type
- [ ] Keep every existing fail-closed test passing unchanged in what it asserts

**Acceptance criteria**

- [ ] A contract test shows `RequestAsync` returns `AllowOnce`/`Allowed` only after `Decide(id, AllowOnce)` while the request is pending
- [ ] Contract tests show `Deny`/`Denied` for a human deny and for an always-denied kind, `Deny`/`Cancelled` for a cancelled token (no exception), and `Deny`/`Expired` for an expired request in a fake that can expire one
- [ ] A test shows the fake runtime's `PermissionResolved.Outcome` equals the resolution's `State` for each of the four outcomes
- [ ] A test shows a result with `State` `Allowed` but `Decision` `Deny`, a null result, and a null `Decision` are each treated as deny by the fake adapter path
- [ ] No other behaviour of `IApprovalBroker` changes: `Pending`, `Decide` and the ordering guarantees keep their existing tests
- [ ] Kane and Bishop have reviewed the change

### [WB-012c] Allow named BCL source generators in Core's compile-set guard

- Milestone: M1 Walking skeleton
- Issue: #140 (the suffixed ID does not follow WB-N = #N)
- Labels: `type:chore`, `priority:p2`, `release:v0.1.0`, `area:core`, `area:security`
- Owner role: tester
- Reviewer: Ripley (lead) and Bishop (security)
- Depends on: WB-012
- Related: WB-020, WB-021, WB-090 must not decide on trimming before this issue lands
- Spec refs: 2.15, 2.17

**Context**

Opened by the Product Owner's decision of 2026-12-13, following the Lead's rulings on PR #135 (WB-021, Q3) and PR #136 (WB-020, Q1). Core's compile-set guard (`CompileSetViolations` in `tests/Workbench.Tests/Architecture/ProjectDependencyTests.CompiledOutput.cs`, added by WB-012) reads the source documents in Core's portable PDB and allows a document under `obj/` only when it is one of the build's generated files named in `GeneratedBuildFileSuffixes`. A Roslyn source generator's output is therefore a violation, so Core cannot use `[GeneratedRegex]`, a source-generated `JsonSerializerContext` or `[LoggerMessage]`.

This issue allow-lists exactly three first-party generators. None of them is a new dependency under the 2.17 package rules (team working agreement WA9): the Regex and System.Text.Json generators ship in the targeting pack, and the logging generator ships in `Microsoft.Extensions.Logging.Abstractions`, which WB-020 and WB-021 add to Core (both allowed by the 2.17 Hosting row).

| Generator assembly | Used by |
|---|---|
| `System.Text.RegularExpressions.Generator` | `[GeneratedRegex]` |
| `System.Text.Json.SourceGeneration` | `JsonSerializerContext` subclasses |
| `Microsoft.Extensions.Logging.Generators` | `[LoggerMessage]` |

Allow-listing a generator does not exempt its output from the guard's other rules. Generated documents still go through the SDK-namespace scan and the checksum check, so a generator cannot be used to bring SDK text into Core outside `src/Workbench.Core/Runtime/Copilot`.

Until this lands, the workarounds already merged or in review stay: run-time `Regex` in WB-021 and the reflection-based System.Text.Json serializer in WB-020. Moving `SettingsJsonContext` (WB-020) and the WB-021 regexes to the generators is optional later work and is **not** in this issue. The issue does not block M1, but it must land before WB-090 decides on trimming.

**Tasks**

- [ ] In `CompileSetViolations`, admit a document under Core's `obj/` when its path in Core's PDB contains the generator path the compiler gives generated documents (`<generator assembly>/<generator type>/<hint name>`) for one of the three generators above, and for no other. Match on the whole path segments, not on a substring of the file name
- [ ] Keep the checksum check and the SDK-namespace scan applied to every admitted generated document, exactly as for hand-written files
- [ ] Record the allow-list in one place in the test file, with a comment naming the package or targeting pack each generator ships in
- [ ] Add compile-set test cases (in the style of `CompileSetCheckFlagsOutsideFilesAndSdkTextOutsideTheAdapter`) for an allowed generator's document, an unknown generator's document, an allowed generator's document whose text names an SDK namespace, and an allowed generator's document whose text no longer matches its hash
- [ ] Update the guard's remarks to describe the allow-list

**Acceptance criteria**

- [ ] A document from each of the three allowed generators passes the compile-set check, proven by a test case per generator
- [ ] Positive control: a generated document from a generator not on the list still fails, and the violation names its path
- [ ] A document from an allowed generator whose text names an SDK namespace still fails the SDK-namespace scan
- [ ] A document from an allowed generator whose text does not match its recorded SHA-256 still fails the checksum check
- [ ] A file in `obj/` that only imitates a generator path in its file name, without the generator path segments, still fails
- [ ] `CoreCompilesOnlyItsOwnSourcesAndOnlyTheAdapterNamesTheSdk` still passes on the real build, and no other rule of the guard changes meaning
- [ ] No production code changes in this issue
- [ ] Ripley and Bishop have reviewed the change

### [WB-024] Copilot adapter: start a session with a prompt

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:runtime`
- Owner role: core
- Depends on: WB-011, WB-012, WB-019, WB-023, WB-012b
- Related: WB-024b holds the runtime-binary tasks split from this issue, and must merge before this issue
- Spec refs: 2.13, FR-01, FR-02, SEC-02, SEC-04, NFR-08, ADR-0004

**Context**

The first real adapter behind `ISessionRuntime`, built on the runtime chosen in the D4 record.

Scope changes by the Product Owner's rulings on the M1 design review (2026-12-13):

- **S1.** The runtime-binary work (ADR-0004 requirements 1 to 6: binary source, per-RID manifest, copy-time and final-output checks, refused build inputs, release exception and their CI build tests) moved to #132 (WB-024b, Brett, Bishop reviewing).
- **S2.** This issue also covers the adapter's own permission handler on every session, SDK event translation to `RuntimeEvent`, the contract additions `SessionStartRequest.Prompt` and `IRuntimeSession.Agent`, and the test projects `tests/Workbench.Copilot.Tests` and `tests/Workbench.Recorder`. SEC-01 and ADR-0004 already require these, so there is no spec change.
- **S4.** The permission handler is written against `IApprovalBroker.RequestAsync` returning `ApprovalResolution(Decision, State)`, from #133 (WB-012b). This issue does not merge before #133.
- **Runtime integrity (Product Owner decisions, 2026-12-13).** This issue adds the launch-time check in ADR-0004 requirement 2, the authoritative integrity control for changes to runtime files after the build: before every start of the runtime, the adapter verifies the runtime's own folder strictly against the per-RID manifest compiled into the adapter assembly, and refuses to start if the folder is missing, the RID has no embedded manifest, or a file is missing, extra or changed. The build-time checks in #132 (WB-024b) remain as defence in depth. Anyone who can run commands during the build is out of scope for both. The manifests are the ones #132 commits under `build/copilot-runtime/manifests/`, and #132 makes the build change that places the runtime in its own folder, so this issue does not merge before #132 (a merge-order rule, the same as S4 for #133), and #132 adds the `PackageReference` (S1). This issue does not depend on #132 to start: its spike comes first and needs nothing from #132.
- **Runtime folder hypothesis (working agreement 7).** [Guessing] SDK 1.0.29 can start its bundled runtime from a folder other than `runtimes/<rid>/native/` without `CliPath`, `COPILOT_CLI_PATH` or a non-null `Connection`. This issue verifies it first, in a short spike, and records the result on this issue and in ADR-0004. If the SDK cannot, stop and ask the Product Owner on this issue. #132 moves the runtime only after that result is recorded. The order is: this issue's spike, then #132, then this issue merges. The spike also records every location the SDK searches for the runtime executable, in order, so the check can be tied to the executable that is actually started (ADR-0004 requirement 2).
- **S5 (runtime process ids; Product Owner approved 2026-12-15, ADR-0004 addendum).** The SDK does not expose the runtime's process id and starts the runtime lazily on the first turn, so discovery during session creation finds nothing. The adapter sends the user's first prompt without awaiting it, then claims exactly one new process that runs the verified runtime path and whose parent is this process, within 5 s. Zero, more than one, or an unreadable parent refuses the start and disposes the agent. Permission requests raised between the first send and the claim are held inside the handler (no approval card exists) and rejected if the claim fails or a stop comes first. A stop before the claim cancels the start, disposes the agent and sweeps for any new process with the verified path and this process as parent, so a stop is never a no-op. Process ids are read by parentage on macOS only; on Windows and Linux `ProcessIds` is unavailable and a session start is refused (fail closed) until WB-036 verifies them. Do not invent a value.

**Tasks**

- [ ] Implement `StartAsync` for the chosen runtime with working directory, prompt, requested agent and optional model
- [ ] Report the effective agent, and report clearly when the requested agent was not available
- [ ] Use the SDK's bundled runtime only and never set `CliPath` (D4)
- [ ] In the `ConfigureCopilotClient` hook, after `Squad.Agents.AI` has applied its values, refuse to start if `CopilotClientOptions.Connection` is not null or carries any permission-opening flag. Check `CopilotClientOptions`, not `SquadAgentOptions.CliArgs`
- [ ] Refuse to start when `COPILOT_CLI_PATH` or `COPILOT_SDK_DEFAULT_CONNECTION` is present, even with an empty value, in the process environment or in `CopilotClientOptions.Environment` (a connection's own environment is covered by refusing a non-null `Connection`). Check names only, ignoring case on every platform because Windows environment names are case-insensitive, and never read or log a value
- [ ] Check whether other environment variables the runtime or Node reads, such as `NODE_OPTIONS`, can open permissions or redirect the runtime. Refuse each one that can, and record the result in the D4 record
- [ ] First, in a short spike, verify that the SDK can start its bundled runtime from a folder used only by the runtime, without `CliPath`, `COPILOT_CLI_PATH` or a non-null `Connection`. Record the result on this issue and in ADR-0004 ("How the executable path is resolved"), with every location the SDK searches for the runtime executable, in order, including RID fallbacks and `prebuilds` folders. Record each location as full paths that include every file name the SDK tries there, with `.exe` on Windows, and how the SDK compares those names. If it cannot, stop and ask the Product Owner on this issue
- [ ] Compile the manifest for each RID into the adapter assembly, as an embedded resource or generated code, from the committed `build/copilot-runtime/manifests/<rid>.txt` (lines `<algorithm> <hex> <path>`, paths relative to the runtime folder; `<algorithm>` is `sha256` or `sha256-sorted-lines`, with the canonical form ADR-0004 requirement 2 defines exactly, and the check supports both; any other algorithm, or a malformed line, refuses the start). Never read a manifest from the file system at run time
- [ ] Before every start of the runtime, not once per process, verify the runtime folder, derived the same way the SDK resolves the executable it starts, against the embedded manifest for the current RID. Refuse to start, naming the cause, and start no child process if the folder is missing, the RID has no embedded manifest, any file is missing, extra or changed, or an entry in the folder is a symbolic link, junction or other reparse point (do not follow it). The check is recursive, and a directory that no manifest path needs, including an empty one, counts as extra (ADR-0004 requirement 2)
- [ ] Compare paths as ADR-0004 requirement 2 ("Path comparison") defines: manifest paths use `/`; a relative path found on disk is converted only from the platform's own directory separator, so on macOS and Linux a `\` stays a literal character in a file name; comparison is ordinal and case-sensitive on every platform; two entries on disk that map to one manifest path count as an extra entry. The `\` to `/` replacement applies only to the content of a `sha256-sorted-lines` file, never to paths
- [ ] Make sure the runtime is never started from any other location the SDK searches: if the spike shows the SDK would start an executable from another location before the verified folder, refuse to start whenever a runtime executable is present there. A runtime executable is present when any entry, whether a file, a link or a directory, exists under any of the file names the SDK tries at that location, with names compared the way the SDK compares them (ADR-0004 requirement 2)
- [ ] Disable GitHub's built-in MCP server by default by adding `github-mcp-server` to `SessionConfig.DisabledMcpServers`, rather than excluding its tools by name, until WB-036 proves that MCP tool calls reach the permission handler
- [ ] Install the adapter's own permission handler through `ConfigureSession` on every session, including resumed sessions (Squad's default is `ApproveAll`). It mints an `ApprovalId` per invocation, calls `IApprovalBroker.RequestAsync` (returning `ApprovalResolution`, #133), and follows the broker's "only path to allow" rule: every other exit is deny, and a per-request linked cancellation is cancelled on any handler failure
- [ ] Translate SDK session events into `RuntimeEvent` for at least `AssistantText`, `SessionNotice` (started), `AwaitingInput`, `SessionCompleted` and `SessionFailed`. Unknown or unmapped SDK events are logged (type, `agentId`, `id`) and never yielded (ADR-0004 `EventStream`). WB-025 completes the mapping
- [ ] Add `SessionStartRequest.Prompt` (required) and `IRuntimeSession.Agent` (`AgentResolution` with requested, effective and fell-back) to the WB-012 contracts, and update `FakeSessionRuntime` and `FakeRuntimeSession` to match
- [ ] Add `tests/Workbench.Copilot.Tests`, the only test assembly allowed to reference SDK types, with an explicit allow-list entry and a positive control in the architecture guard, and `tests/Workbench.Recorder`, a test-only executable with no references, for the `CliPath` recorder test
- [ ] Start the agent without a shell and, after sending the first prompt, claim the runtime process by parentage and record its id (see S5 above); refuse the start where the id cannot be established (macOS only until WB-036)
- [ ] Keep all SDK or protocol types inside the adapter namespace
- [ ] Report `RuntimeCapabilities` truthfully

**Acceptance criteria**

- [ ] A live local test starts a session in a disposable repository and receives output
- [ ] A CI unit test fails if the adapter's `SquadAgentOptions.CliPath` is anything but null
- [ ] A CI core-integration test sets `CliPath` to a recorder executable (an `.exe` on Windows) inside the test only, and uses the production `ConfigureCopilotClient` hook. `Squad.Agents.AI` injects `--allow-all`, and the adapter refuses to start naming the flag. The recorder never writes its argument file and no child process is started
- [ ] A CI unit test of the same hook refuses a non-null `Connection`, and a `Connection` carrying each permission-opening flag, alone and with `=value`, with the same observables: refusal reason recorded, no child process started
- [ ] A CI core-integration test per variable (`COPILOT_CLI_PATH`, `COPILOT_SDK_DEFAULT_CONNECTION`) and per place (process environment, `CopilotClientOptions.Environment`, a connection's environment), with a set value, an empty value and a lower-case name, shows the adapter refusing before any child process starts. The value is a sentinel string that appears in no log line, exception message or diagnostics output. Tests that change the process environment run in a non-parallel collection or in a child process; empty-value cases run in a child process started with `ProcessStartInfo.Environment`, because an empty string passed to `Environment.SetEnvironmentVariable` deletes the variable in .NET
- [ ] The spike result on whether the SDK can start the runtime from its own folder, with every location the SDK searches for the runtime executable, in order, including RID fallbacks and `prebuilds` folders, is recorded on this issue and in ADR-0004 before the launch-time check is built
- [ ] A CI unit test of the launch-time manifest check shows that a missing, an extra and a changed runtime file, each against the manifest, a missing runtime folder, a RID with no embedded manifest, a manifest line with an unknown algorithm, an extra directory (including an empty one, at any depth), a symbolic link in the folder and, on Windows, a directory junction in the folder each refuse the start, name the cause in the refusal reason and start no child process. A positive control, a runtime folder that matches the manifest, passes the check, including when a `sha256-sorted-lines` file such as `.copilot-runtime-assets` has its lines reordered or duplicated or has CRLF line endings
- [ ] On macOS and Linux, a CI unit test places a file whose name contains `\` (for example `copilot-sdk\index.js`) next to the real file it would collapse onto (`copilot-sdk/index.js`), and the launch-time check refuses the start, naming the file as extra, and starts no child process
- [ ] On Linux, a CI unit test places a file whose name differs from a manifest path only in case, and the launch-time check refuses the start, naming the cause, and starts no child process
- [ ] A CI test places a runtime executable at each location the spike recorded other than the verified folder, at minimum the old `runtimes/<rid>/native/`, with the verified folder intact, and shows that the placed executable is never started or that the adapter refuses to start, naming the cause. The placed executable is a recorder that leaves a marker file when it starts, and "never started" means the marker is absent
- [ ] A CI test shows that changing a manifest file next to the runtime, or placing a new one there, has no effect on the check
- [ ] A CI build test shows the embedded manifest for each RID equals the committed `build/copilot-runtime/manifests/<rid>.txt` byte for byte
- [ ] A CI test on macOS, Windows and Linux runs the production launch-time check, with the embedded manifest, against the real build output of `Workbench.Core`, `Workbench.App` and `Workbench.Cli`, and it passes
- [ ] A CI unit test asserts that the session configuration the adapter builds lists `github-mcp-server` in `DisabledMcpServers`. A live local test (`Category=Live`) in a disposable repository shows no `session.mcp_servers_loaded` or `session.mcp_server_status_changed` event reporting `github-mcp-server` as connected
- [ ] A CI test shows the session configuration the adapter builds, for a new and a resumed session, installs the adapter's permission handler and not Squad's `ApproveAll`
- [ ] CI tests of the permission handler show allow is returned to the runtime only for an `AllowOnce` resolution whose `PermissionResolved` was yielded, and deny for a `Deny` resolution, a null result, an exception at each step, a faulted or cancelled task and a cancelled session token. `PermissionResolved.Outcome` equals the resolution's `State`. The handler never returns a session, location or permanent approval
- [ ] CI tests feed recorded SDK event JSON through the translator and get the expected `RuntimeEvent`s; an unknown event type is logged and not yielded, and does not fail the session
- [ ] The fake runtime and its tests compile and pass with `SessionStartRequest.Prompt` and `IRuntimeSession.Agent`, and a test shows the adapter reports the requested and effective agent and `FellBack` when the requested agent was not available
- [ ] The architecture guard allows SDK references only in `Workbench.Core/Runtime/Copilot` and `tests/Workbench.Copilot.Tests`, has a positive control for the allow-list, and covers the `Microsoft.Agents.*` and `Microsoft.Extensions.AI*` namespaces
- [ ] The agent process is started without a shell, from an executable path resolved to an absolute path, with its arguments escaped by the SDK (SDK 1.0.29 joins them into one `ProcessStartInfo.Arguments` string with its own escaper, not `ArgumentList`), proven by a test that inspects the launch. The test also asserts that the started executable's path is inside the runtime folder the launch-time check verified for that start
- [ ] The launch-inspection test asserts that the started file is `copilot-runtime` or `copilot` (`copilot-runtime.exe` or `copilot.exe` on Windows, where it is also a PE executable), and never a `.cmd`, `.bat` or `.js` file. Windows runs a `.cmd` or `.bat` file through `cmd.exe`, and a `.js` file would mean `node` was resolved from `PATH`
- [ ] The launch-inspection test asserts that the recorded arguments equal SDK 1.0.29's fixed set exactly, in order: `--headless --no-auto-update [--log-level <level>] --stdio [--auth-token-env COPILOT_SDK_AUTH_TOKEN] [--no-auto-login] [--session-idle-timeout <n>]`, with each optional element present or absent exactly as the adapter configures it and nothing before or after the set (the adapter refuses a non-null `Connection`, so there are no `Connection.Args`). No element comes from repository, model or user input: each optional value is a constant of the adapter. An SDK update that changes the set fails this test until this criterion, SEC-04 and ADR-0004 are updated
- [ ] A CI test on `windows-latest`, macOS and Linux passes arguments containing hostile characters through the SDK's escaping to a recorder executable, and shows that the recorder receives each argument exactly, as one argument, with nothing split, merged or added. On Windows the recorder is a native `.exe` whose `argv` comes from the standard Windows C runtime (MSVC/UCRT) command-line parser, because there the child parses the `Arguments` string itself; on macOS and Linux .NET splits the string again with its own parser, so a pass there proves nothing about Windows. The inputs are: double and single quotes, spaces, newlines, a tab, values shaped like `--` flags, backslashes before a quote (`a\"b`, `a\\"b`), a trailing backslash (`C:\dir\`), runs of two, three and four backslashes before the closing quote, an empty-string argument, a lone `"`, and each of `^ % ! & | < >`, alone and inside a longer argument. The last group matters only under `cmd.exe`, so their exact arrival also shows that no shell is involved
- [ ] If the runtime library owns the executable path, the D4 record from WB-011 states how the path is resolved
- [ ] The architecture test confirms no SDK type leaks outside the adapter

### [WB-024b] Runtime binary integrity: per-RID manifest, refused build inputs and CI build tests

- Milestone: M1 Walking skeleton
- Issue: #132 (the suffixed ID does not follow WB-N = #N)
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:platform`, `area:security`
- Owner role: platform
- Reviewer: Bishop (security)
- Depends on: WB-004, WB-011, WB-012
- Related: WB-024, WB-090
- Blocks: WB-024 must not merge before this issue
- Spec refs: 2.13, 2.17, ADR-0004

**Context**

Split from WB-024 (#24) by the Product Owner's ruling S1 on the M1 design review (2026-12-13). #24 keeps the Copilot adapter; this issue covers the runtime binary that the SDK places under `runtimes/<rid>/native/`. It implements requirements 1 to 6 in [ADR-0004, "Requirements for WB-024 and WB-090"](https://github.com/cwoodruff/squad-workbench/blob/main/docs/adr/0004-agent-runtime.md#requirements-for-wb-024-and-wb-090), except the launch-time check in requirement 2, which belongs to #24, and their CI build tests, for development and CI builds (M1 to M5). ADR-0004 calls this Platform and Security work: Brett owns it and Bishop reviews it.

**Defence in depth (Product Owner decisions, 2026-12-13).** The authoritative integrity control for changes to runtime files after the build is the adapter's launch-time manifest check in #24 (WB-024, ADR-0004 requirement 2). The build-time checks in this issue remain as defence in depth. Threat model: anyone who can run commands during the build, including anyone who controls the build environment (environment variables or global properties), is out of scope for both these checks and the launch-time check. The refusals in requirement 3 still apply, but a route that needs one of those is not a defect in this issue's checks; record it where it is known. Release builds run on CI from a clean checkout.

**Runtime folder (Product Owner decision, 2026-12-13).** This issue owns the build change that places the Copilot runtime in a folder used only by the runtime, from which the SDK starts it, because the build targets are here. The adapter's launch-time check verifies that folder strictly. The move waits for WB-024's spike result, recorded on #24, to show the SDK can start the runtime from there (a hypothesis under working agreement 7); if it cannot, the team stops and asks the Product Owner. It waits for that recorded result, not for #24 to merge: #24 must not merge before this issue, so the order is #24's spike, then this issue, then #24 merges.

SDK 1.0.29's build targets download the runtime bundle at build time and check it only against `SHA256SUMS.txt` from the same release. Nothing pins the expected hash in this repository, the download source, version and cache location can be changed from the environment or a global property, and a cached or copied file is never re-checked ([ADR-0004, "What SDK 1.0.29's build targets do"](https://github.com/cwoodruff/squad-workbench/blob/main/docs/adr/0004-agent-runtime.md#what-sdk-1029s-build-targets-do)). Until this issue lands, only the SDK's own checksum runs, and live runs need a clean environment (no `Copilot*` or `_Copilot*` property or variable set).

WB-090 (#90) inherits requirements 3 to 5 from the build targets this issue adds, and adds requirements 1 and 2 on publish output in M6.

The `GitHub.Copilot.SDK` and `Squad.Agents.AI` `PackageReference` in `Workbench.Core` is added by whichever of #24 and this issue merges first; the other rebases onto it. Adding it starts a runtime download in every build on all three systems, so CI caches it.

**Tasks**

- [ ] Decide the runtime binary source (build-time download or a pre-fetched runtime) and record the choice and its reason in ADR-0004
- [ ] For either source, commit a SHA-256 manifest per runtime identifier, for at least `osx-arm64`, `win-x64` and `linux-x64`, listing every file the SDK places under `runtimes/<rid>/native/`: `copilot[.exe]` (copied from `_CopilotCliBinaryPath`), the `copilot-runtime` wrapper, `runtime.node` under its platform library name, every root and prebuild asset, and the SDK's `.copilot-runtime-assets` and `.copilot-explicit-cli` files where present (requirement 1)
- [ ] Check the files the SDK is about to copy against the manifest in a target that runs after `_DownloadCopilotCli` and is wired `BeforeTargets` on both `_CopyCopilotCliToOutput` and `_RegisterCopilotCliForCopy`. Fail on any extra, missing or changed file, so a skipped download that copies nothing fails (requirements 1 and 5)
- [ ] Verify the final `runtimes/<rid>/native/` contents against the manifest, in a check separate from the one above, in the build output of `Workbench.Core` and of every referencing project (`Workbench.App`, `Workbench.Cli` and each test project), because `PreserveNewest` leaves a tampered file in place. The adapter's launch-time check in #24 compiles the same manifests into the adapter assembly and does not replace this check (requirement 2)
- [ ] Once WB-024's spike on #24 shows the SDK can start the runtime from it, place the runtime in a folder used only by the runtime, in the output of `Workbench.Core` and of every referencing project, so that the SDK starts it from there. From then on the output check verifies that folder strictly, with no allowance for other packages' files. If the spike shows the SDK cannot, stop and ask the Product Owner on this issue
- [ ] Fail the build when any `Copilot*` or `_Copilot*` property, or `COPILOT_CLI_DOWNLOAD_BASE_URL`, is set in the environment or as a global property (an environment `_CopilotCliBinaryPath` survives the SDK's own assignments and is copied to output), when `CopilotCliVersion` is not 1.0.107, or when `IntermediateOutputPath` or `BaseIntermediateOutputPath` comes from the environment. Property names are compared without regard to case (requirement 3)
- [ ] Release exception: the repository's release target may set `CopilotCliBinaryPath` only when it is not a global property and equals the path that target computed. The release target fills the `obj/` cache from the pre-fetched archive after verifying it against its committed hash, and the full manifest check still runs on release builds (requirement 4)
- [ ] Add CI build tests for every refusal and tampering case in the acceptance criteria, run on all three systems (requirement 6)
- [ ] Make sure no CI workflow sets a `COPILOT_*` variable or a `Copilot*` property, and cache the runtime download in CI
- [ ] Record in the PR any route that can still bypass the checks (for example an environment-driven MSBuild import), and say whether it is out of scope (it needs commands run during the build) or a change to runtime files after the build, for which the launch-time check in #24 is the backstop, with the WB-090 publish check as a further build-time check for published outputs

**Acceptance criteria**

- [ ] A committed manifest per runtime identifier lists the path and SHA-256 of every file under `runtimes/<rid>/native/`, and a clean build on each CI system passes both checks
- [ ] CI build tests fail the build, naming the cause, for each of: an extra, missing or changed runtime file against the manifest; `CopilotSkipCliDownload=true` with nothing copied; a tampered runtime in the `obj/` cache with its completion marker intact; a tampered file under `runtimes/<rid>/native/` in a referencing project's `bin/`; an environment `_CopilotCliBinaryPath`; `CopilotCliBinaryPath` passed as a global property on a release build; each other forbidden property, environment variable and `CopilotCliVersion` value named in the tasks. The cache and download cases fail before the SDK's copy targets run. They hold for both binary sources
- [ ] Each build test has a positive control: the same build without the injected fault passes
- [ ] A clean build of `Workbench.Core` and `Workbench.App` on each CI system places the runtime in its own folder, which holds only the files in the manifest
- [ ] ADR-0004 records the chosen binary source, and its "Runtime binary source: open item" section names this issue as the owner for development and CI builds
- [ ] Bishop has reviewed the targets and the build tests

### [WB-025] Map runtime events to transcript entries with a bounded buffer

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`, `area:runtime`
- Owner role: core
- Depends on: WB-024, WB-019, WB-022
- Spec refs: 2.9, FR-04, NFR-04

**Context**

Runtime events must become ordered transcript entries that the UI, the journal and tests all read the same way.

**Tasks**

- [ ] Translate each runtime event into transcript entries and state changes using the mapping from Spike B
- [ ] Assign a strictly increasing sequence number per session
- [ ] Keep a bounded in-memory buffer per session and rely on the journal for the rest
- [ ] Append every entry to the journal
- [ ] Handle unknown runtime events by recording a system entry, never by failing the session

**Acceptance criteria**

- [ ] Entries arrive in order with no gaps under a fast scripted stream
- [ ] Memory per session stays under the configured cap in a 50,000 entry test
- [ ] An unknown event type does not break the session

### [WB-026] Stop a session and end its whole process tree

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`, `area:runtime`
- Owner role: core
- Depends on: WB-024, WB-013
- Spec refs: FR-05, NFR-05

**Context**

An agent that keeps running after the user stopped it is the worst failure this app can have.

Product Owner ruling S3 on the M1 design review (2026-12-13): a stop while the session is `Starting` cancels `StartAsync` and ends the session as `Failed` with exit reason `StoppedBeforeStart`. If `StartAsync` returns anyway, the stop goes through `Stopping` to `Stopped`. The state machine in section 2.9 is unchanged: `Starting -> Failed` is already allowed.

**Tasks**

- [ ] Implement stop: ask the runtime to cancel, wait a short grace period, then kill the entire process tree
- [ ] Move the session through `Stopping` to `Stopped` and cancel anything pending
- [ ] Confirm every recorded process id is gone before reporting stopped
- [ ] A stop before the runtime process is claimed (S5) cancels the start, disposes the agent and sweeps for new processes of the verified path whose parent is this process, confirming them gone before reporting stopped; held permission requests are rejected
- [ ] Make stop safe to call twice and safe during startup

**Acceptance criteria**

- [ ] With the fake agent, parent and child processes are gone after stop on all three systems (the real runtime: macOS only until WB-036)
- [ ] Stop during `Starting` leaves no process behind
- [ ] A session never reports `Stopped` while a recorded process is alive
- [ ] Verified on macOS only until WB-036: on Windows and Linux the adapter reports no process ids and refuses to start a session, so no session exists whose process tree stop cannot end

### [WB-027] Implement the session manager

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`
- Owner role: core
- Depends on: WB-019, WB-013, WB-022, WB-025, WB-026
- Spec refs: 2.8, FR-03, FR-25

**Context**

One service owns all live sessions, enforces the limit and is what the app and the command-line harness both talk to.

**Tasks**

- [ ] Implement start, get, list, stop and stop-all
- [ ] Publish session added, changed and removed notifications
- [ ] Enforce the configured session limit with a clear refusal
- [ ] Dispose sessions and runtimes cleanly on shutdown
- [ ] Make every operation safe under concurrent calls
- [ ] Write the session's process record (WB-022) once the runtime reports its processes, update it when that set changes, and clear it only after WB-026's stop confirms every recorded process is gone. This applies to stop, stop-all and shutdown

**Acceptance criteria**

- [ ] Core integration tests cover start, complete, fail and stop using the fake runtime
- [ ] Starting one more session than the limit is refused with a reason
- [ ] Shutdown with running sessions leaves no process behind
- [ ] With the fake runtime, the session's process record exists while the session runs and is absent after a clean stop and after shutdown

### [WB-028] Build the command-line harness

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:core`
- Owner role: core
- Depends on: WB-027
- Spec refs: FR-29

**Context**

A terminal front end on the same core proves the core is independent of the UI and gives agents and humans a fast way to exercise it.

**Tasks**

- [ ] Add a `run` command that starts a session in a folder with a prompt and prints transcript entries as they arrive
- [ ] Print the effective agent and any fallback notice
- [ ] Exit with a code that reflects completed, failed or stopped
- [ ] Handle Ctrl+C by stopping the session and ending its process tree

**Acceptance criteria**

- [ ] The harness runs a full fake-runtime session in CI
- [ ] Ctrl+C leaves no process behind
- [ ] The harness references `Workbench.Core` only

### [WB-029] Build the Avalonia app shell and composition root

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:app`
- Owner role: ui
- Depends on: WB-003, WB-009
- Spec refs: 2.8, 2.11, 2.17, SEC-15, NFR-06

**Context**

The app needs its startup, dependency injection, navigation and theme before any screen is built.

**Tasks**

- [ ] Set up the Avalonia application with the Fluent theme and compiled bindings
- [ ] Build the composition root with Microsoft.Extensions.Hosting and register core services
- [ ] Create the main window with navigation between Sessions, Needs you, Settings and Doctor
- [ ] Add a global exception handler that logs and shows a non-fatal error surface
- [ ] Select operating system services at startup
- [ ] Add a test that fails if any project references a web server package or opens a listening socket

**Acceptance criteria**

- [ ] The app starts on macOS and shows the navigation with empty screens
- [ ] An unhandled exception in a view model is logged and does not crash the app
- [ ] No view contains business logic
- [ ] The no-listener test passes and fails when a listener is added

### [WB-030] Add the UI thread marshaling and update batching layer

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:app`
- Owner role: ui
- Depends on: WB-029, WB-027
- Spec refs: 2.8, NFR-04

**Context**

Runtime events arrive on background threads and can be fast. One layer moves them to the UI thread in batches so no view model touches threads directly.

**Tasks**

- [ ] Subscribe to session manager notifications and transcript entries
- [ ] Batch updates on a short timer and apply them on the UI thread
- [ ] Expose observable collections for sessions and for each transcript
- [ ] Guarantee ordering is preserved through batching

**Acceptance criteria**

- [ ] A scripted stream of 10,000 entries reaches the view model in order
- [ ] No view model method is called off the UI thread, checked by an assertion in debug builds
- [ ] The UI stays responsive during the stream in a headless test

### [WB-031] Build the Sessions screen

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:app`
- Owner role: ui
- Depends on: WB-030
- Spec refs: 2.11, FR-03

**Context**

The home screen: every session, its state and what it is waiting for.

**Tasks**

- [ ] Show sessions grouped as needs you, running and finished
- [ ] Show project, prompt summary, status, waiting reason and elapsed time per row
- [ ] Open the session detail on selection
- [ ] Show an empty state that explains how to start a session

**Acceptance criteria**

- [ ] Rows update live as session state changes
- [ ] Groups reorder correctly when a session moves between states
- [ ] The list is fully usable from the keyboard

### [WB-032] Build the New session flow

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:app`
- Owner role: ui
- Depends on: WB-031, WB-023
- Spec refs: 2.11, FR-01, FR-02

**Context**

Starting a session from the app: pick a folder, write a prompt, go.

**Tasks**

- [ ] Add a folder picker, a multi-line prompt box and agent and model fields that default to automatic
- [ ] Show whether the folder is a Squad project and which agent will be requested
- [ ] Remember recent folders
- [ ] Show a clear notice in the session when the requested agent was not available and the default was used

**Acceptance criteria**

- [ ] A session starts in the chosen folder with the entered prompt
- [ ] The detected project kind is shown before starting
- [ ] The fallback notice appears when the `squad` agent is not offered

### [WB-033] Build the session detail screen with a live transcript

- Milestone: M1 Walking skeleton
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:app`
- Owner role: ui
- Depends on: WB-030, WB-025
- Spec refs: 2.11, FR-04, FR-05, SEC-10, NFR-04

**Context**

Where the user watches a session work.

**Tasks**

- [ ] Add the session detail screen with Transcript, Squad and Info tabs, the last two empty for now
- [ ] Render transcript entries as plain text in a virtualized list with distinct styling per entry kind
- [ ] Follow the tail while the user is at the bottom and stop following when they scroll up
- [ ] Add a Stop button with confirmation
- [ ] Never interpret entry text as markup

**Acceptance criteria**

- [ ] A 50,000 entry transcript scrolls without visible stutter on macOS
- [ ] Text containing markup characters is shown literally, proven by a headless test
- [ ] Stop ends the session and the screen shows the final state

### [WB-017] Product Owner: tell the squad-hub maintainer and report the health bug

- Milestone: M1 Walking skeleton
- Labels: `type:chore`, `priority:p2`, `release:v0.1.0`, `area:docs`, `human`
- Owner role: human
- Depends on: none
- Spec refs: 2.2, 2.4

**Context**

Squad-Workbench reuses squad-hub ideas. Decision D12 says the maintainer is told, and squad-hub has a confirmed bug with Squad 2.0 health output that is worth reporting either way.

**Tasks**

- [ ] Open an issue on `swigerb/squad-hub` describing that its health parser rejects reports containing `info` or `warn` statuses from Squad 2.0
- [ ] Tell the maintainer about Squad-Workbench and that it is an independent project
- [ ] Record the link to the upstream issue in the D12 record

**Acceptance criteria**

- [ ] The upstream issue exists and is linked from the D12 record
- [ ] The maintainer has been told about the project

### [WB-034] Milestone M1 exit review

- Milestone: M1 Walking skeleton
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:docs`, `human`
- Owner role: human
- Depends on: WB-020, WB-021, WB-028, WB-032, WB-033, WB-027
- Spec refs: 3.2, 2.18

**Context**

The Product Owner confirms the walking skeleton works end to end on macOS.

**Tasks**

- [ ] Start a real Squad task from the app in a disposable repository and watch it finish
- [ ] Stop a running session and confirm with the operating system that no agent process remains
- [ ] Check each exit criterion for M1 in section 3.2
- [ ] Re-baseline the M2 to M6 backlog
- [ ] Decide whether to release M2

**Acceptance criteria**

- [ ] Every M1 exit criterion is confirmed in a comment on this issue
- [ ] The Product Owner has stated in writing that M1 is complete

## Milestone M2 Approvals

### [WB-035] Implement the approval domain and broker

- Milestone: M2 Approvals
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`, `area:security`
- Owner role: core
- Depends on: WB-019, WB-027, WB-012b
- Spec refs: 2.9, 2.10, FR-07, FR-08, SEC-01, SEC-03

**Context**

Approvals are the reason this product exists. The broker holds each request until a human decides.

**Tasks**

- [ ] Implement `ApprovalRequest`, `ApprovalDecision` and the state machine in section 2.9
- [ ] Implement `IApprovalBroker`: a request returns a task that completes only when a decision is made or the session ends
- [ ] Move the owning session to `AwaitingApproval` and back
- [ ] Cancel pending approvals when their session stops or fails
- [ ] Support several pending approvals per session and across sessions

**Acceptance criteria**

- [ ] A pending approval never resolves to allowed without an explicit decision, proven by a test that waits
- [ ] Stopping a session cancels its approvals
- [ ] Concurrent approvals are each answered independently

### [WB-036] Copilot adapter: route permission requests to the approval broker

- Milestone: M2 Approvals
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:runtime`, `area:security`
- Owner role: core
- Depends on: WB-035, WB-024
- Spec refs: 2.13, FR-07, FR-08, SEC-01, SEC-02

**Context**

Connects the runtime permission mechanism to the broker so the agent really waits for the human.

**Tasks**

- [ ] Replace any default permission handler with one that calls the approval broker and awaits the decision, on every session the adapter creates (`Squad.Agents.AI`'s default is `ApproveAll`)
- [ ] Translate allow once and deny into the runtime result types
- [ ] On adapter or broker failure, deny
- [ ] Make sure cancellation of the session unblocks the handler. The handler signature has no cancellation token, so tie each held request to the session's cancellation
- [ ] Prove which tool kinds reach the handler, for the coordinator and for team members: shell, edit or write, URL fetch, read and MCP tools. The full-CLI permission gates (tools, paths, URLs) do not apply: that route is closed by SEC-02
- [ ] Show a request of a kind the adapter does not recognise (5.2) as unknown and deny it
- [ ] Mint an `ApprovalId` in the adapter for each handler invocation and key pending approvals by it, never by session id or `toolCallId`. `toolCallId` is for correlation with events and member attribution only, because one `toolCallId` can raise several requests
- [ ] Attribute each approval to a team member from the event stream (`toolCallId` to `agentId` to the `subagent.started` name), showing an unknown member until one is known
- [ ] Bring MCP servers configured by the repository or the user, hooks, extensions and custom agents into the threat model

**Acceptance criteria**

- [ ] A live local test shows the agent blocked until the decision is made
- [ ] A broker exception, or an exception inside the handler, results in a denial, proven by a CI unit test that invokes the handler directly
- [ ] A CI unit test of the `ConfigureSession` hook asserts that every session configuration it receives gets the adapter's permission handler, not `ApproveAll`, and the live tests in this issue record each request arriving at the adapter's handler
- [ ] Cancelling or disposing a session while a request is held completes the handler with a denial, proven by a CI unit test that invokes the handler directly
- [ ] A live local test (`Category=Live`) in a disposable repository configures a local test MCP server whose only tool writes a marker file, with GitHub's built-in server still disabled. It passes only if the handler receives a request of kind `mcp` for that tool, deny leaves no marker and allow once creates it. If no request reaches the handler, the test fails and the built-in server stays disabled (WB-024). The same run is the positive control for WB-024's live MCP-off check: the local test server shows as connected in a `session.mcp_servers_loaded` or `session.mcp_server_status_changed` event while `github-mcp-server` does not
- [ ] Live local tests (`Category=Live`), for the coordinator and for a dispatched member, force each of edit or write, URL fetch and read by limiting the session's available tools to that one (plus `task` for the member), because writes otherwise arrive as shell. Each records the request kind and, for the member, its `agentId`, and runs once with deny and once with allow once. Deny leaves no side effect: no file written, no request reaching a local test listener, sentinel content absent from later events. Allow once shows the side effect happens: the file is written, the local test listener is hit, the sentinel content appears in the transcript (2.15: allow must create it, deny must not). A write or URL fetch that raises no request fails the test, and the adapter excludes that tool by default until it does. A read that raises no request is recorded in `RuntimeCapabilities`
- [ ] A CI unit test constructs each SDK 1.0.29 `PermissionRequest*` type (shell, url, read, write, mcp, custom-tool, hook, memory, workflow, extension-env-access, extension-management, extension-permission-access), using the captured Spike A shell and url fixtures where they exist, and feeds each, plus a request with an unrecognised kind, through the adapter's own deserialisation and mapping entry point, not a test-only path. Each known kind maps as specified; the unrecognised kind is shown as unknown and denied, never approved. The same CI unit test also deserialises a JSON permission request with an unrecognised `kind` through the SDK's own JSON contract (SDK 1.0.29 falls back to the base `PermissionRequest`, `UnknownDerivedTypeHandling = FallBackToBaseType`) and feeds the result to the adapter's production entry point; it is shown as unknown and denied, never approved. If an SDK upgrade changes that fallback (throws or drops the request), the test fails
- [ ] A CI fixture test with the Spike A `url-allow` pair (a `url` then a `shell` request sharing one `toolCallId`) shows two approvals with distinct `ApprovalId`s, decided independently, each attributed to an unknown member because that capture has no event stream
- [ ] A CI fixture test with Spike B's two `dispatch-two` requests, pending under one session id, shows them decided independently and attributed to Ash and Dallas, with the attribution derived from `dispatch-two.events.jsonl`
- [ ] No code path returns an approval without a broker decision

### [WB-037] Extract and present the literal command, paths and URLs for an approval

- Milestone: M2 Approvals
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`, `area:runtime`, `area:security`
- Owner role: core
- Depends on: WB-036, WB-007, WB-011
- Spec refs: FR-07, SEC-10, 5.2

**Context**

The human can only decide well if the card shows exactly what will run.

Note: payloads on the Copilot SDK route may have a different shape from the Agent Client Protocol table in 5.2. Map from the captured fixtures of the selected route.

**Tasks**

- [ ] Map the runtime permission request to tool kind, title, literal command or target, paths and URLs
- [ ] Preserve the command text exactly, including whitespace and control characters made visible
- [ ] Mark fields the runtime did not supply as unknown, never as empty
- [ ] Test against the permission payload fixtures of the runtime route WB-011 selects: `tests/fixtures/runtime/copilot-sdk/` (WB-007) or `tests/fixtures/runtime/acp/` (WB-010)

**Acceptance criteria**

- [ ] The command on the card is byte-for-byte what the runtime reported, with control characters shown visibly
- [ ] A request with no command still produces a card that says what is being asked
- [ ] Fixture tests use the fixtures of the runtime route WB-011 selects and cover execute, execute-with-write and URL fetch requests as that route represents them

### [WB-038] Detect awaiting input and send follow-up input

- Milestone: M2 Approvals
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:core`, `area:runtime`, `area:app`
- Owner role: core
- Depends on: WB-025, WB-027, WB-033
- Spec refs: FR-06

**Context**

A session that finishes a turn and waits for the user is the second thing that needs attention, after approvals.

**Tasks**

- [ ] Detect the awaiting-input condition from runtime events and move the session to `AwaitingInput`
- [ ] Implement `SendAsync` in the adapter and expose it through the session manager
- [ ] Enable the input box in the session detail only while the session awaits input
- [ ] Record the user message in the transcript and journal

**Acceptance criteria**

- [ ] A fake-runtime scenario goes Running, AwaitingInput, Running and completes
- [ ] Sending input while the session is not awaiting is refused with a reason
- [ ] The user message appears in the transcript in order

### [WB-039] Aggregate everything that needs the user

- Milestone: M2 Approvals
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`
- Owner role: core
- Depends on: WB-035, WB-038
- Spec refs: FR-09

**Context**

One query answers "what needs me right now" for the inbox, the tray and notifications.

**Tasks**

- [ ] Expose a single observable list of pending approvals and sessions awaiting input across all sessions
- [ ] Order by oldest first
- [ ] Publish a count and a changed notification
- [ ] Keep it consistent when sessions stop or fail

**Acceptance criteria**

- [ ] The list and count are correct under concurrent sessions in tests
- [ ] An item disappears as soon as it is answered or its session ends

### [WB-040] Build the Needs you inbox and inline approval cards

- Milestone: M2 Approvals
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:app`, `area:security`
- Owner role: ui
- Depends on: WB-039, WB-037, WB-033
- Spec refs: 2.11, FR-07, FR-08, FR-09, SEC-10

**Context**

Where the human reads the command and decides.

**Tasks**

- [ ] Build the approval card: tool kind, title, literal command in monospace and wrapped, paths, URLs, session and project
- [ ] Add "Allow once" and "Deny" with neither as the default button
- [ ] Show cards in the Needs you screen and inline at the top of the session detail
- [ ] Show sessions awaiting input in the inbox with a jump to the session
- [ ] Disable the buttons the moment a decision is sent and show the outcome

**Acceptance criteria**

- [ ] The full command is always visible without truncation
- [ ] Pressing Enter on a card does not approve
- [ ] A decision made in one place removes the card everywhere

### [WB-041] Add the tray icon with three states and a menu

- Milestone: M2 Approvals
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:app`, `area:platform`
- Owner role: ui
- Depends on: WB-029, WB-039, WB-009
- Spec refs: FR-10, 2.12

**Context**

The tray icon is the primary signal that something needs the user.

**Tasks**

- [ ] Add a tray icon with idle, running and needs-you states driven by the session manager and the needs-you count
- [ ] Add the menu: Open, Needs you, Quit
- [ ] Show the pending count where Spike C found it possible
- [ ] Open or focus the main window from the tray
- [ ] Start the app correctly when no tray is available

**Acceptance criteria**

- [ ] The icon changes state within a second of the underlying change
- [ ] Every menu item works on macOS
- [ ] The app starts and is usable when the tray cannot be created

### [WB-042] Hide to tray on close and add the explicit quit flow

- Milestone: M2 Approvals
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:app`
- Owner role: ui
- Depends on: WB-041, WB-026
- Spec refs: FR-11, NFR-05

**Context**

Sessions must survive closing the window, and quitting must never orphan an agent.

**Tasks**

- [ ] Closing the main window hides it and keeps the process and sessions alive
- [ ] Quit with no running sessions exits at once
- [ ] Quit with running sessions asks for confirmation, then stops every session and ends each process tree before exit
- [ ] If there is no tray, closing the window follows the quit flow so the app cannot become unreachable
- [ ] Handle operating system shutdown and sign-out by stopping sessions

**Acceptance criteria**

- [ ] A session keeps producing transcript entries while the window is hidden
- [ ] After a confirmed quit no agent process remains
- [ ] With no tray available the app can always be reached or is exited cleanly

### [WB-043] Add the notification service and the macOS implementation

- Milestone: M2 Approvals
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:platform`, `area:app`, `os:macos`, `conditional`
- Owner role: platform
- Depends on: WB-009, WB-039, WB-020
- Spec refs: FR-12, 2.12

**Context**

A notification is a bonus signal on top of the tray. This issue adds the abstraction and whatever Spike C proved on macOS.

**Tasks**

- [ ] Implement `INotificationService` in Core with a null implementation that reports unsupported
- [ ] Implement the macOS service with app-owned native `UNUserNotificationCenter` interop in `Workbench.App` (2.17): request authorization before the first notification, post, and handle the delegate and banner click. No new package; `AllowUnsafeBlocks` applies to `Workbench.App` only. Active only inside a `.app` bundle and reporting `unsupported` otherwise
- [ ] Read the real authorization status with `getNotificationSettingsWithCompletionHandler` and expose it to Settings and Doctor
- [ ] Bishop reviews the unsafe interop before merge (mandatory)
- [ ] Notify when an approval arrives and when a session starts awaiting input, at most once per item
- [ ] Respect the notifications setting
- [ ] Never include the full command text in a notification

**Acceptance criteria**

- [ ] On a clean macOS install the first notification triggers the system permission prompt, the app appears in System Settings > Notifications, and an approval produces a banner
- [ ] A manual clean-install macOS run by the Product Owner confirms the three points above and is recorded; this is a gate for closing the issue
- [ ] On macOS a pending approval produces one notification once authorization is granted
- [ ] When unsupported (including a macOS run outside a `.app` bundle) the app says so in Settings and Doctor, with the reason
- [ ] Settings and Doctor show the real status (allowed, denied, not determined); denied shows how to enable it; "unknown" appears only if the status read fails, and never as allowed
- [ ] Bishop's review of the unsafe interop is recorded on the pull request
- [ ] Turning the setting off stops notifications

### [WB-044] Record approval requests and decisions in the journal

- Milestone: M2 Approvals
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:core`, `area:security`
- Owner role: core
- Depends on: WB-022, WB-035
- Spec refs: FR-23, SEC-01

**Context**

An audit trail of what was asked and what the human decided, per session.

**Tasks**

- [ ] Append each approval request and its decision to the session journal with times
- [ ] Include the literal command and paths as shown on the card
- [ ] Show approvals in the transcript as their own entry kind
- [ ] Mark approvals that were cancelled or expired

**Acceptance criteria**

- [ ] Reading a journal back shows every approval and its outcome in order
- [ ] No decision is recorded without a matching request

### [WB-045] Add the optional deny-after timeout

- Milestone: M2 Approvals
- Labels: `type:feature`, `priority:p2`, `release:v0.1.0`, `area:core`, `area:security`
- Owner role: core
- Depends on: WB-035, WB-020
- Spec refs: FR-27, SEC-03, 2.9

**Context**

Some users will want unanswered approvals to be refused after a while. The only automatic outcome ever allowed is a denial.

**Tasks**

- [ ] Add a setting, off by default, for the number of minutes after which a pending approval expires
- [ ] Treat `Expired` as a denial toward the runtime
- [ ] Show on the card when it will expire
- [ ] Make it impossible to configure an automatic allow

**Acceptance criteria**

- [ ] With the setting off an approval stays pending indefinitely in a test with a controlled clock
- [ ] With the setting on the approval is denied at the configured time
- [ ] There is no setting, flag or code path that expires into an allow

### [WB-046] Add side-effect acceptance tests for allow and deny

- Milestone: M2 Approvals
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:ci`, `area:security`, `area:runtime`
- Owner role: tester
- Depends on: WB-040, WB-036, WB-006
- Spec refs: 2.15, SEC-01, FR-08

**Context**

A reply saying "denied" proves nothing. These tests check the file system.

**Tasks**

- [ ] Write a local-only test that asks a real agent to append a marker to a file in a disposable repository
- [ ] Allow the request and assert the marker is present
- [ ] Deny the request and assert the marker is absent
- [ ] Repeat for a write outside the project and for a URL fetch
- [ ] Hold a dispatched team member's permission request for five minutes, then answer it, once with allow and once with deny. Spike A verified five-minute holds only for the coordinator; Spike B held members' requests for five seconds (ADR-0004)
- [ ] Document how to run the suite and how long it takes

**Acceptance criteria**

- [ ] The suite passes locally on macOS against a live Copilot session
- [ ] Each test asserts on a side effect, not on agent text
- [ ] A live local test (`Category=Live`) holds a team member's request for five minutes before answering it: allow creates the marker, deny does not
- [ ] The suite is tagged so CI skips it

### [WB-047] Security review of the approval path

- Milestone: M2 Approvals
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:security`
- Owner role: security
- Depends on: WB-040, WB-036, WB-044, WB-045, WB-046, WB-042
- Spec refs: 2.7, SEC-01, SEC-02, SEC-03, SEC-04, SEC-10

**Context**

An independent pass over the code that decides whether commands run.

**Tasks**

- [ ] Review every path from runtime permission request to decision for a way to approve without a human
- [ ] Confirm no permission-opening flag can reach the Copilot CLI
- [ ] Confirm failure modes deny
- [ ] Confirm command text cannot be hidden, truncated or reinterpreted on the card
- [ ] File a bug for each finding and re-review the fixes

**Acceptance criteria**

- [ ] A written review is committed under `docs/security/`
- [ ] Every finding has an issue and is fixed or explicitly accepted by the Product Owner
- [ ] The checklist rows for SEC-01, SEC-02, SEC-03 and SEC-10 name passing tests

### [WB-048] Milestone M2 exit review

- Milestone: M2 Approvals
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:docs`, `human`
- Owner role: human
- Depends on: WB-047, WB-041, WB-043
- Spec refs: 3.2, 2.18

**Context**

The Product Owner confirms approvals work end to end.

**Tasks**

- [ ] Run a real task that needs an approval, hide the window, and answer from the tray
- [ ] Deny a command and confirm nothing changed on disk
- [ ] Read the security review
- [ ] Check each exit criterion for M2 in section 3.2
- [ ] Re-baseline the M3 to M6 backlog and decide whether to release M3

**Acceptance criteria**

- [ ] Every M2 exit criterion is confirmed in a comment on this issue
- [ ] The Product Owner has stated in writing that M2 is complete

## Milestone M3 Squad tab and health

### [WB-049] Locate and safely start the Squad CLI

- Milestone: M3 Squad tab and health
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:platform`, `area:squad`, `area:security`
- Owner role: platform
- Depends on: WB-021
- Spec refs: SEC-04, SEC-05, SEC-12, 2.12

**Context**

Health and doctor both run the `squad` command. Finding and starting it safely is its own problem, especially on Windows.

**Tasks**

- [ ] Resolve `squad` on PATH to an absolute path and record what kind of file it is
- [ ] Start it without a shell, with an argument list and a reduced environment
- [ ] Enforce a timeout and an output size cap, and end the process tree on timeout
- [ ] On Windows, detect `.cmd` and `.bat` shims and do not execute them until M5 adds a proven-safe route. Report unavailable with the reason
- [ ] Return a specific reason for each failure: not found, timed out, too much output, crashed

**Acceptance criteria**

- [ ] A hanging fake `squad` is ended at the timeout with no process left
- [ ] Token-like environment variables are absent from the child environment, proven by test
- [ ] On Windows with only a shim present the result is "unavailable" with a reason, not an execution
- [ ] No shell is used on any system. Arguments containing shell metacharacters are passed literally and cause no side effect, proven by test
- [ ] With a fake `squad` planted in the working directory, in a relative PATH entry and in an empty PATH entry, the locator returns an absolute path that is not the planted file, or reports not found, proven by test

### [WB-050] Run and parse Squad health

- Milestone: M3 Squad tab and health
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:squad`, `area:core`
- Owner role: core
- Depends on: WB-049, WB-014
- Spec refs: 2.14, 5.1, FR-16, SEC-13

**Context**

Squad 2.0 health is the app's source for check results and for resolved paths. squad-hub broke on exactly this output, so it is fixture-driven here.

**Tasks**

- [ ] Run `squad --version` and `squad health --json` through the locator
- [ ] Accept schema `squad-health/v1` with statuses pass, info, warn, fail and skip
- [ ] Treat exit code 1 with a valid report as a result
- [ ] Show unknown check ids or statuses as unknown instead of rejecting the report, and ignore unknown fields
- [ ] Read `stateBackend`, `resolvedTeamRoot` and `resolvedSquadDir` from metadata
- [ ] Cache per project with a short lifetime and never block session start on it

**Acceptance criteria**

- [ ] Every health fixture from WB-014 parses to the expected result
- [ ] A report with a made-up status still renders, with that check shown as unknown
- [ ] Session start time is unaffected when `squad` hangs
- [ ] A test proves parsed health results and messages reach only the Squad tab view models and the local log
- [ ] An architecture test fails if any project directly references a telemetry or HTTP client package, or constructs HttpClient outside an allowed list that starts empty, and passes when the reference is removed

### [WB-051] Read Squad configuration: models, profile, hosts and backend

- Milestone: M3 Squad tab and health
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:squad`, `area:core`
- Owner role: core
- Depends on: WB-014, WB-023
- Spec refs: 2.14, FR-15, FR-17, FR-18, SEC-07, SEC-11

**Context**

The model summary, host list and backend label all come from `.squad/config.json`.

**Tasks**

- [ ] Parse the keys listed in section 2.14 tolerantly
- [ ] Accept cost policy both flat and nested under `models`
- [ ] Ignore unrecognized values without echoing them
- [ ] Expose a typed, read-only view
- [ ] Never throw on a malformed file. Report it as unreadable
- [ ] Validate agent names (the keys of `agentModelOverrides`) and model names (`defaultModel` and override values) against the pattern in SEC-11 before they are shown or used, and ignore invalid ones with a warning
- [ ] Resolve `.squad/config.json` with realpath and refuse it if the file or the `.squad` directory is a symlink that leaves the accepted root (SEC-07)
- [ ] Report a refused config as refused with a warning, and keep the rest of the Squad tab working

**Acceptance criteria**

- [ ] All config fixtures parse to the expected view
- [ ] A malformed config yields "unreadable" and the rest of the Squad tab still works
- [ ] An unknown `maxCategory` is not shown
- [ ] An agent name or model name that fails the SEC-11 pattern, in `defaultModel` or in an `agentModelOverrides` key or value, is neither shown nor used, and a warning is recorded, proven by test
- [ ] A refused config is reported as refused with a warning, and the rest of the Squad tab still works
- [ ] A `.squad/config.json` symlinked to a file outside the accepted root, and a `.squad` directory symlinked to a directory outside it, are each refused, and sentinel content from the outside file never appears, proven by test
- [ ] On Windows, a `.squad` directory junction to a directory outside the accepted root is refused in the same way, proven by test

### [WB-052] Parse the team roster from the capabilities block or team.md

- Milestone: M3 Squad tab and health
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:squad`, `area:core`
- Owner role: core
- Depends on: WB-014, WB-023
- Spec refs: 2.14, FR-13, SEC-07, SEC-11

**Context**

Squad derives the authoritative roster into a generated block. The app prefers it and falls back to `team.md`.

**Tasks**

- [ ] Parse the capabilities block from `.github/agents/squad.agent.md`: members, roles, authority and routing hints
- [ ] Treat a block marked pending, missing or malformed as absent
- [ ] Parse the roster table in `team.md` by header names, not column positions
- [ ] Record which source produced the roster
- [ ] Tolerate both line ending styles
- [ ] Validate each member's identifier, the `agents/<member>/` directory name used in paths and arguments, against the pattern in SEC-11
- [ ] Keep display names as written and show them as plain text (SEC-10)
- [ ] Exclude a member whose identifier fails from document access with a warning, and still load the rest of the roster
- [ ] Resolve `.github/agents/squad.agent.md` and `.squad/team.md` with realpath and refuse either if the file or a parent directory (`.squad`, `.github`, `.github/agents`) is a symlink that leaves the accepted root (SEC-07)
- [ ] Fall back to `team.md` when the capabilities file is refused, and show the roster source. If both are refused, load no roster and record a warning

**Acceptance criteria**

- [ ] Complete, pending and malformed block fixtures each behave as specified
- [ ] A `team.md` with reordered or extra columns still parses
- [ ] The roster source is exposed for the UI
- [ ] A member whose identifier fails the SEC-11 pattern, including a traversal identifier such as `../../.ssh`, is excluded from document access with a warning, and no other member is affected, proven by test
- [ ] A roster with display names containing spaces or `@`, such as "Fact Checker" and "@copilot", loads in full, proven by test
- [ ] A refused capabilities file falls back to `team.md` with the roster source shown. If both are refused, there is no roster and a warning
- [ ] `.github/agents/squad.agent.md` or `.squad/team.md` symlinked to a file outside the accepted root, and `.squad`, `.github` or `.github/agents` symlinked to a directory outside it, are each refused, and sentinel content from the outside file never appears, proven by test
- [ ] On Windows, `.squad`, `.github` or `.github/agents` as a directory junction to a directory outside the accepted root is each refused in the same way, proven by test

### [WB-053] Provide Squad documents by name with confinement

- Milestone: M3 Squad tab and health
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:squad`, `area:core`, `area:security`
- Owner role: core
- Depends on: WB-051, WB-052
- Spec refs: 2.14, FR-14, SEC-06, SEC-07, SEC-09

**Context**

The UI asks for a document by name. The core decides which file that is and refuses anything that escapes the accepted root.

**Tasks**

- [ ] Implement `ISquadDocumentProvider` for team, decisions, routing, config, charter and history
- [ ] Accept a member name only if it is on the parsed roster
- [ ] Resolve the file with realpath and require it to stay inside the accepted root
- [ ] Cap content at 256 KB and flag truncation
- [ ] Return a typed result: found, absent, refused, with a reason

**Acceptance criteria**

- [ ] A symlinked `.squad` or document that points outside the root is refused, proven by test
- [ ] On Windows, a `.squad` directory junction that points outside the root is refused, proven by a CI unit test on `windows-latest`. The test creates the junction with P/Invoke or `mklink /J` in its own setup; that test helper is outside the rule against running `cmd.exe`
- [ ] A CI unit test builds the roster directly, bypassing the SEC-11 name check, with a member named `../../.ssh` and a sentinel file at the path it resolves to outside the root. The request is refused with confinement as the reason, and the sentinel content never appears in the result
- [ ] A member name that is not on the roster is refused
- [ ] An oversized document is truncated and flagged

### [WB-054] Make decisions and history aware of the state backend

- Milestone: M3 Squad tab and health
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:squad`, `area:core`
- Owner role: core
- Depends on: WB-053, WB-050
- Spec refs: 2.14, FR-17

**Context**

With a non-local backend the working-tree copies of decisions and history can be stale. The app must not present them as current.

**Tasks**

- [ ] Determine the backend from health metadata, falling back to `config.json`
- [ ] For non-local backends, return decisions and history as "stored on the backend" with the backend name
- [ ] For the `orphan` backend, optionally read the document from the `squad-state` branch with a bounded git command run through the same safe process rules
- [ ] Leave `two-layer` as labeled only

**Acceptance criteria**

- [ ] A project fixture with the `orphan` backend never shows a stale working-tree decision as current
- [ ] The label names the backend
- [ ] If the git read is implemented it has a timeout, an output cap and a test

### [WB-055] Handle linked and external Squad teams

- Milestone: M3 Squad tab and health
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:squad`, `area:core`, `area:security`
- Owner role: core
- Depends on: WB-053, WB-050, WB-020
- Spec refs: 2.14, SEC-08, FR-13, FR-14

**Context**

A project can point at a team outside its own folder. Following that pointer is a trust decision that belongs to the user, not the repository.

**Tasks**

- [ ] Detect when the resolved team root or squad directory is outside the opened project
- [ ] With the setting off, read nothing outside the project and return a "linked team" explanation
- [ ] With the setting on, read from the resolved paths under the same confinement rules
- [ ] Never let any file inside a repository turn the setting on

**Acceptance criteria**

- [ ] With the setting off no file outside the project is opened, proven by test
- [ ] With the setting on the linked roster and documents appear
- [ ] The explanation tells the user which setting to change

### [WB-056] Build the Squad tab

- Milestone: M3 Squad tab and health
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:app`, `area:squad`
- Owner role: ui
- Depends on: WB-052, WB-053, WB-051, WB-050, WB-033
- Spec refs: 2.11, FR-13, FR-14, FR-15, FR-16, SEC-10

**Context**

Shows the team next to the session.

**Tasks**

- [ ] Show the roster with roles and the roster source
- [ ] Add document tabs for team, decisions, routing and models, and open a member to read charter or history
- [ ] Show the model summary including profile, cost ceiling and economy mode
- [ ] Show health per check with all five statuses and the reason when unavailable
- [ ] Load nothing until it is opened, and render every document as plain text

**Acceptance criteria**

- [ ] The tab is hidden for a folder that is not a Squad project
- [ ] Each health status has a distinct, accessible presentation
- [ ] Document text containing markup is shown literally

### [WB-057] Show configured hosts and warn when Copilot is not one

- Milestone: M3 Squad tab and health
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:app`, `area:squad`
- Owner role: ui
- Depends on: WB-051, WB-032, WB-056
- Spec refs: FR-18, FR-02

**Context**

Squad 2.0 projects can be set up for hosts other than Copilot. The app only drives Copilot and should say so before the user wonders why the agent is missing.

**Tasks**

- [ ] Show the hosts from `clients` in the Squad tab
- [ ] In the New session flow, warn when `clients` exists and does not include Copilot
- [ ] Suggest the Squad command that adds the Copilot client
- [ ] Do not block starting the session

**Acceptance criteria**

- [ ] A fixture project configured only for another host shows the warning
- [ ] A project with no `clients` key shows no warning
- [ ] The session can still be started

### [WB-058] Show which team member is working

- Milestone: M3 Squad tab and health
- Labels: `type:feature`, `priority:p2`, `release:v0.1.0`, `area:app`, `area:runtime`, `area:squad`, `conditional`
- Owner role: ui
- Depends on: WB-025, WB-056, WB-011
- Spec refs: FR-19, 2.13

**Context**

Scope depends on Spike B. If the runtime does not attribute work to members reliably, close this as not planned.

**Tasks**

- [ ] Map member dispatch events to roster members
- [ ] Show a strip in the session detail with active members and what each was asked to do
- [ ] Mark transcript entries with the member where known
- [ ] Hide the strip when the runtime reports no member attribution

**Acceptance criteria**

- [ ] With a fixture event stream the right members light up at the right times
- [ ] When attribution is unavailable nothing misleading is shown

### [WB-059] Build the Info tab with session and git context

- Milestone: M3 Squad tab and health
- Labels: `type:feature`, `priority:p2`, `release:v0.1.0`, `area:app`, `area:core`
- Owner role: ui
- Depends on: WB-033, WB-023
- Spec refs: FR-20

**Context**

Answers "where is this session running and as what".

**Tasks**

- [ ] Read repository root, branch and remote from the git directory without running git, handling worktrees
- [ ] Show working directory, requested and effective agent, model, start time, runtime and its capabilities
- [ ] Show the journal file location with an open-folder action

**Acceptance criteria**

- [ ] Branch and repository are correct for a normal clone and for a worktree
- [ ] A folder that is not a repository shows that plainly

### [WB-060] Add the fixture test suite for Squad 2.0 parsing

- Milestone: M3 Squad tab and health
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:squad`, `area:ci`
- Owner role: tester
- Depends on: WB-052, WB-053, WB-051, WB-050, WB-054, WB-055
- Spec refs: 2.15, 2.14

**Context**

One suite that runs every Squad fixture through every parser, so a Squad upgrade shows up as a failing test instead of a broken tab.

**Tasks**

- [ ] Add table-driven tests that pair each fixture with its expected result
- [ ] Cover health, config, roster, documents, backends and linked layouts
- [ ] Add a short guide for refreshing fixtures when Squad releases a new version
- [ ] Record the Squad version range the suite covers

**Acceptance criteria**

- [ ] Every fixture from WB-014 is exercised by at least one test
- [ ] The suite runs in CI on all three systems
- [ ] The refresh guide has been followed once end to end

### [WB-061] Security review of file access and process spawning

- Milestone: M3 Squad tab and health
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:security`
- Owner role: security
- Depends on: WB-053, WB-055, WB-050, WB-049, WB-054
- Spec refs: 2.7, SEC-04, SEC-05, SEC-06, SEC-07, SEC-08, SEC-12

**Context**

An independent pass over everything that reads repository-controlled paths or starts a process.

**Tasks**

- [ ] Try to make the document provider read a file outside the project through links, traversal and crafted config
- [ ] Try to make the locator execute something from the working directory or a hostile PATH entry
- [ ] Confirm the external-state setting cannot be influenced by a repository
- [ ] File a bug for each finding and re-review the fixes

**Acceptance criteria**

- [ ] A written review is committed under `docs/security/`
- [ ] Every finding has an issue and is fixed or explicitly accepted by the Product Owner
- [ ] The checklist rows for SEC-04 to SEC-08 and SEC-12 name passing tests

### [WB-062] Milestone M3 exit review

- Milestone: M3 Squad tab and health
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:docs`, `human`
- Owner role: human
- Depends on: WB-056, WB-057, WB-059, WB-060, WB-061, WB-058
- Spec refs: 3.2, 2.18

**Context**

The Product Owner confirms the Squad view is correct on real projects.

**Tasks**

- [ ] Open the Squad tab on a real Squad 2.0 project and compare it with the files
- [ ] Check a linked project and a non-local backend project
- [ ] Read the security review
- [ ] Check each exit criterion for M3 in section 3.2
- [ ] Re-baseline the M4 to M6 backlog and decide whether to release M4

**Acceptance criteria**

- [ ] Every M3 exit criterion is confirmed in a comment on this issue
- [ ] The Product Owner has stated in writing that M3 is complete

## Milestone M4 Daily-driver hardening on macOS

### [WB-063] Show past sessions from the journal

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:core`, `area:app`
- Owner role: core
- Depends on: WB-022, WB-031, WB-044
- Spec refs: FR-23

**Context**

After a restart the user should still be able to read what happened.

**Tasks**

- [ ] List past sessions from journal files on startup
- [ ] Open a past session read-only with its transcript and approvals
- [ ] Add retention by age and by total size, with defaults in settings
- [ ] Handle journals written by an older format version

**Acceptance criteria**

- [ ] After a restart finished sessions appear and open
- [ ] Retention removes the oldest journals first and never a running session's
- [ ] An older-version journal opens or is skipped with a logged reason

### [WB-064] Recover from a crash and reap orphaned agents on startup

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`, `area:security`
- Owner role: core
- Depends on: WB-022, WB-026
- Spec refs: FR-24, NFR-05

**Context**

If the app dies, agents it started may still be running with nobody watching. Startup must find and end them.

**Tasks**

- [ ] On startup read the process records left by the previous run
- [ ] For each recorded process, confirm it is the same process and not a reused id before ending its tree
- [ ] Mark the affected sessions as failed with the reason "app exited unexpectedly"
- [ ] Clear the records
- [ ] Log what was reaped

**Acceptance criteria**

- [ ] Killing the app during a fake-agent session and restarting leaves no fake agent running, on all three systems
- [ ] A reused process id belonging to an unrelated process is never killed, proven by test
- [ ] The affected session shows the failure reason

### [WB-065] Harden multiple concurrent sessions

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:core`, `area:app`
- Owner role: core
- Depends on: WB-027, WB-031, WB-040
- Spec refs: FR-25

**Context**

Daily use means several sessions at once, in the same and in different projects.

**Tasks**

- [ ] Test and fix running several sessions concurrently, including two in the same repository
- [ ] Warn when starting a second session in a working tree that already has one
- [ ] Make the session limit visible where it blocks the user
- [ ] Check memory and handle use with the limit reached

**Acceptance criteria**

- [ ] Five concurrent fake sessions with interleaved approvals complete correctly
- [ ] The same-working-tree warning appears
- [ ] Reaching the limit explains itself in the UI

### [WB-066] Choose model and mode for the next message

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:feature`, `priority:p2`, `release:v0.1.0`, `area:app`, `area:runtime`, `conditional`
- Owner role: ui
- Depends on: WB-038, WB-051, WB-011
- Spec refs: FR-26

**Context**

Scope depends on what the chosen runtime exposes. If it cannot change model or mode mid-session, close this as not planned.

**Tasks**

- [ ] Read from `RuntimeCapabilities` whether model and mode can be set
- [ ] Offer the choices next to the input box when the session awaits input
- [ ] Explain why the controls are unavailable when they are
- [ ] Record the choice in the transcript

**Acceptance criteria**

- [ ] With a runtime that supports it the next message uses the chosen model
- [ ] With one that does not the controls are disabled with a stated reason

### [WB-067] Build doctor as a command and a screen

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:core`, `area:app`, `area:squad`
- Owner role: core
- Depends on: WB-050, WB-049, WB-028, WB-029
- Spec refs: FR-21, 2.11

**Context**

One place that says why something does not work, with the specific reason.

**Tasks**

- [ ] Check: .NET runtime, Copilot CLI present and signed in, Squad CLI present and version, tray available, notifications supported, autostart state, settings and journal directories writable, Squad health for a chosen project
- [ ] Return ok, warning or failure per check with a reason and a suggested fix
- [ ] Add `doctor` to the command-line harness with an exit code that reflects failures only
- [ ] Add the Doctor screen with a re-run action

**Acceptance criteria**

- [ ] Removing the Copilot CLI from PATH produces a failure that names it
- [ ] Warnings do not change the exit code
- [ ] The screen and the command report the same results

### [WB-068] Enforce a single instance per user

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `area:platform`, `area:app`
- Owner role: platform
- Depends on: WB-029, WB-041
- Spec refs: FR-28

**Context**

Two instances would both try to own sessions and both run crash recovery against each other.

**Tasks**

- [ ] Take a per-user lock at startup using a mechanism that works on all three systems
- [ ] When a second instance starts, signal the first to show its window, then exit
- [ ] Make sure crash recovery never runs while another instance holds the lock
- [ ] Release the lock on every exit path

**Acceptance criteria**

- [ ] Starting the app twice shows one tray icon and brings the first window forward
- [ ] A stale lock from a crash does not block startup
- [ ] The second instance never touches the journal

### [WB-069] Add start at login, macOS first

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:platform`, `os:macos`
- Owner role: platform
- Depends on: WB-020, WB-068
- Spec refs: FR-22, 2.12

**Context**

The app is only useful if it is running. Start at login makes that the default state.

**Tasks**

- [ ] Implement `IAutostartService` in Core with a null implementation
- [ ] Implement the macOS LaunchAgent: write, load, unload and report status
- [ ] Make enable and disable idempotent
- [ ] Start hidden to the tray when launched at login
- [ ] Surface the state in Settings and Doctor

**Acceptance criteria**

- [ ] Enable, sign out and in, and the app is running in the tray
- [ ] Enabling twice and disabling twice both succeed
- [ ] Disable removes the LaunchAgent file

### [WB-070] Build the Settings screen

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:app`
- Owner role: ui
- Depends on: WB-020, WB-029, WB-069, WB-043, WB-045
- Spec refs: FR-27, 2.11

**Context**

Every setting in FR-27, in one screen.

**Tasks**

- [ ] Add controls for session limit, start at login, notifications, follow external Squad state, deny-after timeout, log level and journal retention
- [ ] Explain the risk next to the external-state setting
- [ ] Disable controls the platform does not support and say why
- [ ] Apply changes without a restart where possible

**Acceptance criteria**

- [ ] Each setting persists across a restart
- [ ] Unsupported features are disabled with a reason, not hidden
- [ ] Turning on external state requires an explicit confirmation

### [WB-071] Design and implement user-facing failure states

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:feature`, `priority:p1`, `release:v0.1.0`, `area:app`, `area:core`
- Owner role: ui
- Depends on: WB-032, WB-040, WB-067
- Spec refs: FR-02, FR-21

**Context**

Most first-run problems are the same few: Copilot not installed, not signed in, agent missing, folder not a repository. Each should explain itself.

**Tasks**

- [ ] Map known runtime failures to plain explanations with a next step: CLI missing, authentication required, agent not offered, model unavailable, runtime crashed
- [ ] Show the explanation in the session and link to Doctor
- [ ] Keep the raw error available for copying
- [ ] Make a failed start leave no half-created session

**Acceptance criteria**

- [ ] Each listed failure can be triggered in a test and shows its explanation
- [ ] No failure shows only a stack trace
- [ ] A failed start leaves the session list clean

### [WB-072] Add headless UI tests for the core flows

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:chore`, `priority:p1`, `release:v0.1.0`, `area:ci`, `area:app`
- Owner role: tester
- Depends on: WB-040, WB-031, WB-056
- Spec refs: 2.15, NFR-09

**Context**

Protects the flows that matter from UI regressions on all three systems.

**Tasks**

- [ ] Set up Avalonia.Headless with xUnit v3
- [ ] Cover: start a session, see transcript entries, approve, deny, steer, stop
- [ ] Cover the tray state changes through the view model
- [ ] Assert that Enter never activates Allow once

**Acceptance criteria**

- [ ] The headless suite runs in CI on all three systems
- [ ] A change that makes Allow once the default button fails a test

### [WB-073] Performance pass on transcripts and memory

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:chore`, `priority:p1`, `release:v0.1.0`, `area:app`, `area:core`
- Owner role: ui
- Depends on: WB-033, WB-065
- Spec refs: NFR-04

**Context**

Long agent runs produce long transcripts. This pass measures and fixes before daily use exposes it.

**Tasks**

- [ ] Build a repeatable benchmark that streams 50,000 entries into a session
- [ ] Measure scroll smoothness, CPU while streaming, and memory per session
- [ ] Fix what misses the targets and tune batch size and buffer cap
- [ ] Record the numbers in `docs/dev/performance.md`

**Acceptance criteria**

- [ ] The benchmark is committed and runnable
- [ ] Measured numbers and targets are recorded
- [ ] Memory per session stays under the configured cap

### [WB-074] Keyboard navigation and accessible names

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:feature`, `priority:p2`, `release:v0.1.0`, `area:app`
- Owner role: ui
- Depends on: WB-056, WB-040, WB-070
- Spec refs: NFR-09

**Context**

Every screen usable without a mouse, and readable by assistive technology.

**Tasks**

- [ ] Define tab order and shortcuts for the main actions
- [ ] Give every interactive control an accessible name
- [ ] Make approval cards announce tool kind and command
- [ ] Check contrast in light and dark themes

**Acceptance criteria**

- [ ] Every screen can be operated from the keyboard alone
- [ ] A walkthrough with the macOS screen reader completes an approval

### [WB-075] Write the user guide

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:docs`, `priority:p1`, `release:v0.1.0`, `area:docs`
- Owner role: docs
- Depends on: WB-070, WB-067, WB-071
- Spec refs: 2.19

**Context**

What the app does, how approvals work, and what it will never do on its own.

**Tasks**

- [ ] Write `docs/user-guide.md`: install from source, first session, approvals, the tray, the Squad tab, settings, doctor, troubleshooting
- [ ] State plainly that the app never approves anything automatically
- [ ] Document the external-state setting and its risk
- [ ] Add screenshots made from fixture data, labeled as such

**Acceptance criteria**

- [ ] A new user can run a first approved task using only the guide
- [ ] Screenshots contain no real project data

### [WB-076] Product Owner: one week of daily use on macOS

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:docs`, `human`
- Owner role: human
- Depends on: WB-064, WB-067, WB-069, WB-070, WB-071, WB-063, WB-065, WB-068
- Spec refs: 3.2

**Context**

The exit criterion for M4 is real use, not a demo.

**Tasks**

- [ ] Use the app instead of a terminal for Squad work for one week
- [ ] File a bug for every problem with steps to reproduce
- [ ] Note every time an approval was missed, late or confusing
- [ ] Check after each day that no agent process was left running

**Acceptance criteria**

- [ ] A week of use is recorded in a comment with the bugs filed
- [ ] No orphaned agent and no lost approval occurred in the final three days
- [ ] Every p0 bug found is closed

### [WB-077] Milestone M4 exit review and v0.1.0 tag

- Milestone: M4 Daily-driver hardening on macOS
- Labels: `type:chore`, `priority:p0`, `release:v0.1.0`, `area:docs`, `area:packaging`, `human`
- Owner role: human
- Depends on: WB-076, WB-072, WB-073, WB-074, WB-075, WB-066
- Spec refs: 3.2, 2.16, 2.18

**Context**

The Product Owner confirms the macOS daily driver and signs off the first tag.

**Tasks**

- [ ] Check each exit criterion for M4 in section 3.2
- [ ] Confirm CI is green on all three systems
- [ ] Approve tagging v0.1.0. Tagging waits for this sign-off
- [ ] Re-baseline the M5 and M6 backlog using decision D3
- [ ] Decide whether to release M5

**Acceptance criteria**

- [ ] Every M4 exit criterion is confirmed in a comment on this issue
- [ ] v0.1.0 is tagged after the written sign-off
- [ ] The Product Owner has stated in writing that M4 is complete

## Milestone M5 Windows and Linux pass

### [WB-078] Windows: start the Squad CLI safely, including npm shims

- Milestone: M5 Windows and Linux pass
- Labels: `type:feature`, `priority:p0`, `release:v0.2.0`, `area:platform`, `area:security`, `area:squad`, `os:windows`
- Owner role: platform
- Depends on: WB-049, WB-050, WB-061
- Spec refs: SEC-04, SEC-05, 2.12

**Context**

npm installs `squad` as a `.cmd` shim on Windows. squad-hub found a command injection through that path. This issue makes health and doctor work on Windows without reopening it.

**Tasks**

- [ ] Prefer a standalone `squad.exe` when present
- [ ] For an npm install, resolve the shim to its Node entry script and run `node` with an argument list, never the shim
- [ ] If neither route can be proven safe, report unavailable with the reason
- [ ] End process trees with the .NET API, not by calling an executable by bare name
- [ ] Add a regression test with a PATH directory whose name contains command separators and assert no side effect

**Acceptance criteria**

- [ ] Health and doctor work on Windows with a standalone install and with an npm install
- [ ] The injection regression test passes on `windows-latest`
- [ ] The regression test (CI, `windows-latest`) includes a control run. The marker is a file that only the injected command writes, absent before each run and deleted between the control run and the real run. Both runs use the same shim, the same `PATH` directory and the same arguments. The control run, started the way a caller that applies only SEC-04 would (`ProcessStartInfo` with the absolute shim path as `FileName`, arguments through `ArgumentList`, `UseShellExecute = false`), creates the marker, and the test fails if it does not. The real run then leaves no marker
- [ ] No code path passes repository or PATH text through `cmd.exe`

### [WB-079] Windows: start at login

- Milestone: M5 Windows and Linux pass
- Labels: `type:feature`, `priority:p1`, `release:v0.2.0`, `area:platform`, `os:windows`
- Owner role: platform
- Depends on: WB-069
- Spec refs: FR-22, 2.12

**Context**

The Windows implementation of the autostart service.

**Tasks**

- [ ] Implement enable, disable and status without requiring administrator rights
- [ ] Quote paths containing spaces correctly
- [ ] Start hidden to the tray
- [ ] Make enable and disable idempotent

**Acceptance criteria**

- [ ] Enable, sign out and in, and the app is running in the tray on Windows
- [ ] It works from a path that contains spaces

### [WB-080] Windows: notifications

- Milestone: M5 Windows and Linux pass
- Labels: `type:feature`, `priority:p2`, `release:v0.2.0`, `area:platform`, `os:windows`
- Owner role: platform
- Depends on: WB-043
- Spec refs: FR-12, 2.12

**Context**

The Windows implementation of the notification service, using the approach Spike C selected.

**Tasks**

- [ ] Implement the service with the chosen library
- [ ] Handle the registration the operating system requires
- [ ] Open the Needs you screen when the notification is activated
- [ ] Report unsupported cleanly when registration fails
- [ ] Verify Avalonia.Labs.Notifications on Windows: toast app name and icon, registry and COM side effects, and the click callback. If it fails, fall back to a direct toast implementation

**Acceptance criteria**

- [ ] A pending approval raises one Windows notification
- [ ] Activating it opens the app on the inbox
- [ ] Failure to register degrades to tray only with a Doctor warning
- [ ] A manual check on a Windows 10 1809 or later machine (not CI) is recorded in a "Windows notification results" section of docs/spikes/spike-c-shell.md: the observed app name and icon, the registry keys and COM registration written, whether clicking raised `NotificationCompleted`, and which implementation was chosen and why

### [WB-081] Windows: tray, window and single-instance behavior

- Milestone: M5 Windows and Linux pass
- Labels: `type:feature`, `priority:p1`, `release:v0.2.0`, `area:app`, `area:platform`, `os:windows`
- Owner role: ui
- Depends on: WB-041, WB-042, WB-068
- Spec refs: FR-10, FR-11, FR-28, 2.12

**Context**

Tray conventions differ on Windows: left click acts, right click opens the menu.

**Tasks**

- [ ] Make left click open the window and right click open the menu
- [ ] Verify hide to tray, quit flow and operating system shutdown handling
- [ ] Verify single instance and bring-to-front
- [ ] Fix scaling and theme issues found on Windows
- [ ] Complete Spike C's Windows tray checks (H9 in docs/spikes/spike-c-shell.md) if not done earlier

**Acceptance criteria**

- [ ] All tray and quit behaviors pass a manual checklist on Windows
- [ ] Signing out of Windows with a session running leaves no agent process
- [ ] Each H9 Windows row in docs/spikes/spike-c-shell.md has a recorded result from a manual run on Windows

### [WB-082] Linux: detect a missing tray and fall back

- Milestone: M5 Windows and Linux pass
- Labels: `type:feature`, `priority:p1`, `release:v0.2.0`, `area:app`, `area:platform`, `os:linux`
- Owner role: ui
- Depends on: WB-041, WB-042
- Spec refs: FR-10, FR-11, 2.12

**Context**

Many Linux desktops have no tray. The app must stay reachable.

**Tasks**

- [ ] Detect whether the tray icon was actually registered
- [ ] Without a tray, keep a normal taskbar window and make close follow the quit flow
- [ ] Tell the user in Doctor how to get a tray on common desktops
- [ ] Test under X11 and Wayland where available

**Acceptance criteria**

- [ ] On a desktop without a tray the app is always reachable or exits cleanly
- [ ] Doctor reports the tray state with advice

### [WB-083] Linux: start at login

- Milestone: M5 Windows and Linux pass
- Labels: `type:feature`, `priority:p2`, `release:v0.2.0`, `area:platform`, `os:linux`
- Owner role: platform
- Depends on: WB-069
- Spec refs: FR-22, 2.12

**Context**

The Linux implementation of the autostart service.

**Tasks**

- [ ] Choose between an XDG autostart file and a systemd user unit and record why
- [ ] Implement enable, disable and status
- [ ] Quote paths correctly for the chosen mechanism
- [ ] Report unsupported when neither mechanism is available

**Acceptance criteria**

- [ ] Enable, log out and in, and the app is running on the test distribution
- [ ] Disable removes what enable wrote

### [WB-084] Linux: notifications

- Milestone: M5 Windows and Linux pass
- Labels: `type:feature`, `priority:p2`, `release:v0.2.0`, `area:platform`, `os:linux`
- Owner role: platform
- Depends on: WB-043
- Spec refs: FR-12, 2.12

**Context**

The Linux implementation of the notification service over the desktop notification bus.

**Tasks**

- [ ] Implement the service with the chosen library
- [ ] Report unsupported when no notification server answers
- [ ] Open the Needs you screen on activation where the server supports actions

**Acceptance criteria**

- [ ] A pending approval raises a notification on the test distribution
- [ ] No notification server degrades to tray or window only with a Doctor warning

### [WB-085] Fix cross-platform path, casing, line ending and locking issues

- Milestone: M5 Windows and Linux pass
- Labels: `type:chore`, `priority:p1`, `release:v0.2.0`, `area:core`, `area:platform`
- Owner role: core
- Depends on: WB-063, WB-053, WB-020
- Spec refs: 2.12, NFR-03

**Context**

CI on three systems catches a lot but not everything. This is the sweep for what only shows up in use.

**Tasks**

- [ ] Audit path comparisons for case sensitivity and separators
- [ ] Audit file writes for sharing and locking behavior on Windows
- [ ] Confirm parsers accept both line ending styles everywhere
- [ ] Confirm settings, logs and journals land in the directories in section 2.12 on each system
- [ ] Add tests for each fix

**Acceptance criteria**

- [ ] Every fix has a test that fails without it on the affected system
- [ ] Directory locations match section 2.12 on all three systems

### [WB-086] Windows: manual smoke run of a full approval cycle

- Milestone: M5 Windows and Linux pass
- Labels: `type:chore`, `priority:p0`, `release:v0.2.0`, `area:ci`, `area:platform`, `os:windows`
- Owner role: tester
- Depends on: WB-078, WB-079, WB-080, WB-081, WB-085
- Spec refs: 3.2, 2.15

**Context**

Tier 2 means a human has watched it work on Windows.

**Tasks**

- [ ] Write a manual checklist covering install from source, start a session, approve, deny, steer, stop, hide, quit, crash recovery, autostart, doctor
- [ ] Run it on Windows 11 with a live Copilot session
- [ ] Run the side-effect acceptance suite on Windows
- [ ] File a bug for every failure

**Acceptance criteria**

- [ ] The checklist is committed and every item is marked with a result
- [ ] The side-effect suite passes on Windows
- [ ] Every p0 bug found is closed

### [WB-087] Linux: manual smoke run of a full approval cycle

- Milestone: M5 Windows and Linux pass
- Labels: `type:chore`, `priority:p1`, `release:v0.2.0`, `area:ci`, `area:platform`, `os:linux`
- Owner role: tester
- Depends on: WB-082, WB-083, WB-084, WB-085
- Spec refs: 3.2, 2.15

**Context**

Tier 3 means best effort on one mainstream distribution, with honest notes about what was not tested.

**Tasks**

- [ ] Run the manual checklist on one current mainstream distribution
- [ ] Record desktop environment, display server and what was not tested
- [ ] Run the side-effect acceptance suite
- [ ] File a bug for every failure

**Acceptance criteria**

- [ ] The checklist results are committed with the environment recorded
- [ ] Known gaps are listed, not hidden

### [WB-088] Publish the support matrix

- Milestone: M5 Windows and Linux pass
- Labels: `type:docs`, `priority:p1`, `release:v0.2.0`, `area:docs`
- Owner role: docs
- Depends on: WB-086, WB-087
- Spec refs: 2.4, 2.12

**Context**

Tell users exactly what is supported where.

**Tasks**

- [ ] Write `docs/support-matrix.md` from the smoke run results
- [ ] State the tier of each system and what each tier promises
- [ ] List features that are unavailable or degraded per system
- [ ] Link it from the README and the user guide

**Acceptance criteria**

- [ ] The matrix matches the smoke run results
- [ ] No feature is claimed on a system where it was not verified

### [WB-089] Milestone M5 exit review and v0.2.0 tag

- Milestone: M5 Windows and Linux pass
- Labels: `type:chore`, `priority:p0`, `release:v0.2.0`, `area:docs`, `area:packaging`, `human`
- Owner role: human
- Depends on: WB-088
- Spec refs: 3.2, 2.16, 2.18

**Context**

The Product Owner decides which systems are called supported and signs off the tag.

**Tasks**

- [ ] Read the smoke run results and the support matrix
- [ ] Decide which systems are supported in v0.2.0
- [ ] Check each exit criterion for M5 in section 3.2
- [ ] Approve tagging v0.2.0. Tagging waits for this sign-off
- [ ] Re-baseline M6 using decision D6

**Acceptance criteria**

- [ ] Every M5 exit criterion is confirmed in a comment on this issue
- [ ] v0.2.0 is tagged after the written sign-off

## Milestone M6 Packaging and distribution

### [WB-090] Add per-target publish profiles and version stamping

- Milestone: M6 Packaging and distribution
- Labels: `type:chore`, `priority:p0`, `release:v0.3.0`, `area:packaging`, `area:ci`
- Owner role: platform
- Depends on: WB-003, WB-024, WB-024b
- Spec refs: 2.16, 2.13

**Context**

Each target needs its own self-contained build, because the agent runtime is tied to the runtime identifier.

**Tasks**

- [ ] Add publish profiles for `osx-arm64`, `osx-x64`, `win-x64`, `win-arm64` and `linux-x64`
- [ ] Publish self-contained and decide on trimming after testing that nothing breaks
- [ ] Stamp the version from the git tag into the app and the About text
- [ ] Verify the agent runtime the adapter needs is present in each output and matches the per-file SHA-256 manifest committed for its runtime identifier (D4, WB-024b)

**Acceptance criteria**

- [ ] Each profile produces a runnable folder on its system
- [ ] The CI publish job checks `runtimes/<rid>/native/` in each published output against the committed manifest for its runtime identifier, and fails on any extra, missing or changed file
- [ ] A CI build test proves the publish-output check works: for each runtime identifier the job publishes, the publish-output check step (the command or MSBuild target the publish job runs) is run against a published `runtimes/<rid>/native/` with a changed file, an extra file and a missing file, and each case makes the check step exit non-zero, naming the cause, which fails the publish job. One publish-mode case proves the inheritance: a forbidden property or environment variable from WB-024b makes `dotnet publish` fail, naming the cause. The refused properties and environment, the release exception and the check placement are inherited from WB-024b's build targets, which also run on publish
- [ ] The app reports the tagged version
- [ ] A session can start from each published output that was tested

### [WB-091] macOS: app bundle and disk image

- Milestone: M6 Packaging and distribution
- Labels: `type:feature`, `priority:p0`, `release:v0.3.0`, `area:packaging`, `os:macos`
- Owner role: platform
- Depends on: WB-090
- Spec refs: 2.12

**Context**

macOS expects an `.app` bundle.

**Tasks**

- [ ] Create the bundle structure with `Info.plist`, application id from decision D8 and an icon
- [ ] Mark it as an agent-style app if the tray-only launch at login needs it
- [ ] Produce a disk image
- [ ] Script the whole thing so CI can run it

**Acceptance criteria**

- [ ] The bundle launches by double click on a clean Mac, with the expected unsigned warning if unsigned
- [ ] The script runs without manual steps

### [WB-092] macOS: sign and notarize

- Milestone: M6 Packaging and distribution
- Labels: `type:chore`, `priority:p1`, `release:v0.3.0`, `area:packaging`, `area:security`, `os:macos`, `conditional`, `human`
- Owner role: platform
- Depends on: WB-091
- Spec refs: 2.4, 2.12

**Context**

Only if decision D6 says the app will be distributed. Otherwise close as not planned. Needs the Product Owner's Apple Developer ID. Agents never handle the credentials directly: they are provided as CI secrets by the Product Owner.

**Tasks**

- [ ] Product Owner enrolls and adds the signing identity and notarization credentials as repository secrets
- [ ] Sign with the hardened runtime, including nested executables
- [ ] Notarize and staple
- [ ] Verify on a clean Mac that the app opens with no warning
- [ ] Re-test notifications now that the bundle is signed

**Acceptance criteria**

- [ ] A downloaded build opens on a clean Mac without a security warning
- [ ] No credential appears in the repository or in logs

### [WB-093] Windows: installer

- Milestone: M6 Packaging and distribution
- Labels: `type:feature`, `priority:p0`, `release:v0.3.0`, `area:packaging`, `os:windows`
- Owner role: platform
- Depends on: WB-090
- Spec refs: 2.12

**Context**

A normal install and uninstall on Windows.

**Tasks**

- [ ] Choose the installer technology and record why
- [ ] Install per user without administrator rights
- [ ] Add Start menu entry and uninstaller
- [ ] Make sure uninstall removes autostart
- [ ] Script it for CI

**Acceptance criteria**

- [ ] Install, run and uninstall work on a clean Windows machine
- [ ] Uninstall leaves no autostart entry

### [WB-094] Windows: code signing

- Milestone: M6 Packaging and distribution
- Labels: `type:chore`, `priority:p2`, `release:v0.3.0`, `area:packaging`, `area:security`, `os:windows`, `conditional`, `human`
- Owner role: platform
- Depends on: WB-093
- Spec refs: 2.4, 2.12

**Context**

Only if decision D6 says the app will be distributed. Otherwise close as not planned. The certificate is provided by the Product Owner as a CI secret.

**Tasks**

- [ ] Product Owner obtains the certificate and adds it as a repository secret
- [ ] Sign the executables and the installer
- [ ] Verify the signature on a clean machine

**Acceptance criteria**

- [ ] The installer shows the publisher name on a clean Windows machine
- [ ] No credential appears in the repository or in logs

### [WB-095] Linux: package

- Milestone: M6 Packaging and distribution
- Labels: `type:feature`, `priority:p1`, `release:v0.3.0`, `area:packaging`, `os:linux`
- Owner role: platform
- Depends on: WB-090
- Spec refs: 2.12

**Context**

One installable format for the tested distribution, plus a plain archive.

**Tasks**

- [ ] Choose the format and record why
- [ ] Include a desktop entry and icon
- [ ] Produce a plain archive as well
- [ ] Script it for CI

**Acceptance criteria**

- [ ] The package installs, runs and uninstalls on the tested distribution
- [ ] The archive runs after extraction

### [WB-096] Add the release workflow

- Milestone: M6 Packaging and distribution
- Labels: `type:chore`, `priority:p0`, `release:v0.3.0`, `area:ci`, `area:packaging`
- Owner role: platform
- Depends on: WB-091, WB-093, WB-095
- Spec refs: 2.16

**Context**

A version tag produces every artifact with checksums, as a draft the Product Owner publishes.

**Tasks**

- [ ] Trigger on version tags
- [ ] Build each target on its own runner and attach artifacts
- [ ] Generate checksums
- [ ] Create a draft GitHub Release with generated notes
- [ ] Never publish automatically

**Acceptance criteria**

- [ ] Pushing a test tag on a fork or branch produces all artifacts and a draft release
- [ ] Publishing requires a human action

### [WB-097] Decide the update strategy

- Milestone: M6 Packaging and distribution
- Labels: `type:spike`, `priority:p2`, `release:v0.3.0`, `area:packaging`, `area:docs`
- Owner role: lead
- Depends on: WB-090
- Spec refs: 2.3, NFR-06

**Context**

The app makes no network calls of its own today. An update check would be the first.

**Tasks**

- [ ] Compare: no update mechanism, a manual check that opens the releases page, and an updater library
- [ ] Weigh each against the no-telemetry and no-listener requirements
- [ ] Record the decision. Implementation, if any, is a new issue raised through `spec-change`

**Acceptance criteria**

- [ ] A decision record exists with the options and the reason
- [ ] No update code is merged under this issue

### [WB-098] Clean-machine install tests

- Milestone: M6 Packaging and distribution
- Labels: `type:chore`, `priority:p0`, `release:v0.3.0`, `area:packaging`, `area:ci`
- Owner role: tester
- Depends on: WB-096
- Spec refs: 3.2

**Context**

The exit criterion: it installs and runs where nothing was set up for it.

**Tasks**

- [ ] On a clean machine or virtual machine per supported system, install from the release artifact
- [ ] Run the first-session path from the user guide
- [ ] Record what the user has to install separately and confirm the guide says so
- [ ] File a bug for every failure

**Acceptance criteria**

- [ ] Results are committed per system
- [ ] The user guide's prerequisites match what was actually needed

### [WB-099] Finish release documentation

- Milestone: M6 Packaging and distribution
- Labels: `type:docs`, `priority:p1`, `release:v0.3.0`, `area:docs`, `area:packaging`
- Owner role: docs
- Depends on: WB-098
- Spec refs: 2.4

**Context**

What a stranger needs to trust and use a release.

**Tasks**

- [ ] Update the README with install instructions per system
- [ ] Add a changelog covering v0.1.0 to v0.3.0
- [ ] Generate third-party notices for every dependency
- [ ] Update `NOTICE` if any squad-hub code was ported

**Acceptance criteria**

- [ ] Install instructions match the clean-machine results
- [ ] Every shipped dependency appears in the notices

### [WB-100] Milestone M6 exit review and v0.3.0 tag

- Milestone: M6 Packaging and distribution
- Labels: `type:chore`, `priority:p0`, `release:v0.3.0`, `area:docs`, `area:packaging`, `human`
- Owner role: human
- Depends on: WB-099, WB-097, WB-092, WB-094
- Spec refs: 3.2, 2.16, 2.18

**Context**

The Product Owner signs off the first packaged release.

**Tasks**

- [ ] Check each exit criterion for M6 in section 3.2
- [ ] Review the draft release and its artifacts
- [ ] Approve tagging v0.3.0 and publishing the release. Both wait for this sign-off
- [ ] Decide which M7 items, if any, to promote

**Acceptance criteria**

- [ ] Every M6 exit criterion is confirmed in a comment on this issue
- [ ] v0.3.0 is tagged and published after the written sign-off

## Milestone M7 Optional

### [WB-101] Design spike: approvals from a phone

- Milestone: M7 Optional
- Labels: `type:spike`, `priority:p2`, `release:backlog`, `area:core`, `area:security`
- Owner role: lead
- Depends on: none
- Spec refs: 2.3, 2.2

**Context**

The largest thing given up versus squad-hub. Not scheduled. Any design must keep the rule that the human decides and must justify opening a network surface.

**Tasks**

- [ ] Compare a small authenticated HTTP endpoint on Core, a relay service, and an Avalonia mobile build
- [ ] Write the threat model for each
- [ ] Estimate the work
- [ ] Recommend one or recommend not doing it

**Acceptance criteria**

- [ ] A design document exists with a recommendation and a threat model
- [ ] No network listener is added under this issue

### [WB-102] Spike: a second runtime adapter for Claude Code

- Milestone: M7 Optional
- Labels: `type:spike`, `priority:p2`, `release:backlog`, `area:runtime`
- Owner role: core
- Depends on: none
- Spec refs: 2.4, 2.13

**Context**

Squad 2.0 supports seven hosts. This checks whether Claude Code can be supervised through the same contract.

**Tasks**

- [ ] Find how Claude Code exposes sessions, streaming and tool approvals to a host program
- [ ] Prototype an adapter behind `ISessionRuntime`
- [ ] Run the allow and deny side-effect test against it
- [ ] Report which `RuntimeCapabilities` it can honor

**Acceptance criteria**

- [ ] A written result says whether the adapter is feasible and what it cannot do
- [ ] The prototype is not merged into `src/`

### [WB-103] MCP server that exposes sessions read-only

- Milestone: M7 Optional
- Labels: `type:feature`, `priority:p2`, `release:backlog`, `area:core`
- Owner role: core
- Depends on: none
- Spec refs: 2.3, SEC-01

**Context**

Lets an agent ask the workbench about sessions and transcripts. There is deliberately no approve tool.

**Tasks**

- [ ] Expose list sessions, read transcript and read pending approvals over a local standard input and output MCP server
- [ ] Provide no tool that answers an approval
- [ ] Document how to register it

**Acceptance criteria**

- [ ] An MCP client can list sessions and read a transcript
- [ ] No tool can change an approval, proven by test

### [WB-104] Spec Kit artifacts panel

- Milestone: M7 Optional
- Labels: `type:feature`, `priority:p2`, `release:backlog`, `area:app`, `area:squad`
- Owner role: ui
- Depends on: none
- Spec refs: 2.3

**Context**

Show Spec Kit specification, plan and task files next to the Squad tab for projects that use spec-driven development.

**Tasks**

- [ ] Detect Spec Kit artifacts in a project
- [ ] Show them read-only under the same document rules as Squad documents
- [ ] Link tasks to sessions where a mapping exists

**Acceptance criteria**

- [ ] A project with Spec Kit artifacts shows them
- [ ] The same confinement and size rules apply

### [WB-105] OpenTelemetry export

- Milestone: M7 Optional
- Labels: `type:feature`, `priority:p2`, `release:backlog`, `area:core`, `area:runtime`
- Owner role: core
- Depends on: none
- Spec refs: 2.13, NFR-06

**Context**

The Squad package emits spans per member dispatch. Exporting them to a local collector would give a timeline view. Off by default because it sends data out of the process.

**Tasks**

- [ ] Add an opt-in exporter to a user-configured local endpoint
- [ ] Export session and member dispatch spans only, with no command text
- [ ] Document use with a local dashboard

**Acceptance criteria**

- [ ] Nothing is exported unless the user turns it on and sets an endpoint
- [ ] Exported data contains no command text or file contents

### [WB-106] Design: scoped approval rules

- Milestone: M7 Optional
- Labels: `type:spike`, `priority:p2`, `release:backlog`, `area:security`, `area:core`
- Owner role: security
- Depends on: none
- Spec refs: 2.4, SEC-01

**Context**

Decision D11 limits v1 to allow once and deny. Users will ask for "always allow this". This is a design exercise only.

**Tasks**

- [ ] Describe what a safe rule could match on and what it must never match on
- [ ] Describe how rules are shown, audited and revoked
- [ ] Recommend whether to build it

**Acceptance criteria**

- [ ] A design document exists with a recommendation
- [ ] No rule engine is merged under this issue

### [WB-107] Link pull requests to sessions

- Milestone: M7 Optional
- Labels: `type:feature`, `priority:p2`, `release:backlog`, `area:core`, `area:app`
- Owner role: core
- Depends on: none
- Spec refs: 2.3

**Context**

When a session opens a pull request, show it on the session so finished work is easy to find.

**Tasks**

- [ ] Detect a pull request created during a session from the transcript or from git state
- [ ] Show the link in the session list and Info tab
- [ ] Do not call the GitHub API without a `spec-change` that allows the network call

**Acceptance criteria**

- [ ] A session that opened a pull request shows its link
- [ ] No new network call was added without a specification change

### [WB-108] Safe Markdown rendering for transcripts

- Milestone: M7 Optional
- Labels: `type:feature`, `priority:p2`, `release:backlog`, `area:app`, `area:security`
- Owner role: ui
- Depends on: none
- Spec refs: 2.3, SEC-10

**Context**

v1 shows plain text. Rendering Markdown would read better and is a risk if done carelessly.

**Tasks**

- [ ] Choose a renderer that cannot execute or load anything
- [ ] Render a safe subset only: headings, lists, code, emphasis
- [ ] Never render links as clickable without showing the full target
- [ ] Keep approval cards plain text regardless

**Acceptance criteria**

- [ ] Rendered transcripts load no remote content, proven by test
- [ ] Approval cards are still plain text


---

# Part 5. Appendices

## 5.1 Health report shape

Read from `packages/squad-cli/src/cli/commands/health.ts` at Squad `v2.0.0`. [Certain]

```json
{
  "schema": "squad-health/v1",
  "metadata": {
    "cliVersion": "2.0.0",
    "sdkVersion": "2.0.0",
    "stateBackend": "local",
    "resolvedTeamDir": "/path/to/team-root",
    "resolvedTeamRoot": "/path/to/team-root",
    "resolvedSquadDir": "/path/to/team-root/.squad",
    "bridgeVersion": "…",
    "launchMode": "cli"
  },
  "status": "pass",
  "checks": [
    { "id": "team", "status": "info", "message": "…", "diagnostics": ["…"] },
    { "id": "registry-charters", "status": "pass", "message": "…" },
    { "id": "routing", "status": "warn", "message": "…", "diagnostics": ["…"] },
    { "id": "state-backend", "status": "pass", "message": "…" },
    { "id": "env-vars", "status": "skip", "message": "…" }
  ]
}
```

The values above are illustrative. Capture real reports in WB-014 and treat those as the fixtures.

## 5.2 Permission request shape on the Agent Client Protocol

Observed in squad-hub's `spike/q1-permission-payload.json` (MIT, copyright Brian Swiger). [Certain] for the fields listed, which are the ones that were read. Capture fresh payloads in WB-007 (Copilot SDK route) and WB-010 (Agent Client Protocol route, if it runs) before relying on anything else.

| Field | Meaning |
|---|---|
| `sessionId` | The agent session |
| `toolCall.toolCallId` | Identifier that ties the request to the tool call |
| `toolCall.title` | Short human-readable title |
| `toolCall.kind` | For example `execute` |
| `toolCall.status` | `pending` |
| `toolCall.rawInput.command` and `commands` | The literal command text |
| `options[]` | Choices with `optionId`, `kind` and `name`. `allow_once` and `allow_always` were observed |

### Copilot SDK route

The route D4 chose. Captured in Spike A (WB-007) and Spike B (WB-008) with `GitHub.Copilot.SDK` 1.0.29 and runtime 1.0.107. [Certain] for the fields listed. Fixtures: `tests/fixtures/runtime/copilot-sdk/` (Spike A, one file per request) and `tests/fixtures/runtime/copilot-sdk/events/` (Spike B, requests from team members). Re-capture them when the SDK or runtime version changes.

| Field | Meaning |
|---|---|
| `kind` | SDK 1.0.29 defines `shell`, `url`, `read`, `write`, `mcp`, `custom-tool`, `hook`, `memory`, `workflow`, `extension-env-access`, `extension-management` and `extension-permission-access`. Only `shell` and `url` have been captured. A kind the adapter does not recognise is shown as unknown and denied, never approved |
| `fullCommandText` | `shell`: the literal command line, as the model wrote it |
| `hasWriteFileRedirection` | `shell`: the command redirects output into a file |
| `possiblePaths`, `possibleUrls` | `shell`: the runtime's parse of the command text. Relative paths stay relative, and a `cd`, a variable, a subshell or a script can hide the real target. Hints for the card, not a containment guarantee. A path outside the project raises no separate request |
| `url` | `url`: the address to be fetched |
| `intention` | The model's description of the call. Agent text, shown under SEC-10 |
| `toolCallId` | Ties the request to `tool.execution_start` and `tool.execution_complete`, and through them to the team member (`agentId`) |
| `commands[].readOnly` | Not a safety signal: it was `true` for `echo … >> file`. Never used to decide or shown to reassure |
| `canOfferSessionApproval` | Ignored. Only allow once and deny are returned (SEC-01) |

The `write` and `mcp` fields below are read from the SDK 1.0.29 XML documentation and the bundled runtime 1.0.107's `session-events.schema.json`, not captured: neither kind has a live capture yet (WB-036). [Read, not run.] Tests use constructed SDK types sent through `SessionEvent.FromJson`. The payload is the runtime's own preview of the action, the best description available, not a guarantee of what the tool does.

| Field | Meaning |
|---|---|
| `fileName` | `write`: the file being written. The literal target |
| `diff` | `write`: a unified diff. A required string in the bundled runtime 1.0.107's `session-events.schema.json` (required: `kind`, `intention`, `fileName`, `diff`, `canOfferSessionApproval`), so it is always present and may be empty. Neither the SDK nor the schema documents it as complete. First in the payload order when non-empty; an empty diff counts as not sent (2.11) |
| `newFileContents` | `write`: the complete contents of a newly created file. Second in the payload order |
| `fileEdits` | `write`: at least one entry, each with an optional `before` and `after` side carrying `path` and `content`. Documented as complete, and omitted when a complete preview is unavailable, including pre-read sandbox requests and non-UTF-8 files. A missing side means creation or deletion, not unavailable content. Different before and after paths describe a move, so one request can write paths other than `fileName`. Third in the payload order. Every path in it is shown on the card (2.11) |
| `requestSandboxBypass`, `requestSandboxBypassReason` | `write`: the write would run outside the sandbox if allowed. Shown as a warning line, with the reason as agent text |
| `sandboxPathGrant` | `write`: a sandbox policy edit offered with a bypass request. Never applied |
| `serverName`, `toolName` | `mcp`: the identity of the tool. The literal target |
| `serverDisplayName` | `mcp`: a label from the runtime's connector catalog. Shown next to `serverName`, never in its place |
| `toolTitle` | `mcp`: the tool's title, from the server. Shown as the card title, labelled as agent text |
| `args` | `mcp`: the tool arguments, opaque JSON in the schema (`x-opaque-json`). Shown as the payload, as raw JSON text, never rebuilt (2.11) |
| `readOnly`, `permissionRecommendation` | `mcp`: not a safety signal, like `commands[].readOnly`. Never used to decide or shown to reassure |

A `curl` command raised a `url` request and then a `shell` request with the same `toolCallId`. Each request is decided on its own, and an approval never carries across requests. `PermissionInvocation.SessionId` is the root session for every team member, so the adapter keys each approval by an `ApprovalId` it mints per handler invocation and uses `toolCallId` only to correlate with events and attribute the request to a member.

## 5.3 Copilot CLI permission flags

From comments in `src/Squad.Agents.AI/SquadAgent.cs`. [Certain] as a reading of that source. The Copilot CLI has three independent permission gates: tools (`--allow-all-tools`), paths (`--allow-all-paths`) and URLs (`--allow-all-urls`). `--allow-all` and `--yolo` open all of them. SEC-02 forbids every one of these.

## 5.4 Squad label and branch conventions used here

From Squad's label documentation and issue lifecycle template. [Certain] The `go:`, `release:`, `type:` and `priority:` namespaces allow one label each per issue, enforced by Squad's label workflow where it is installed. `squad:{member}` assigns an issue to a team member, and Squad's triage workflow skips issues that already carry one. Branches are named `squad/{issue-number}-{slug}`.

## 5.5 Sources

- squad-hub at `73a02a7`: `README.md`, `src/service-install.js`, `src/squad-health.js`, `src/squad-context.js`, `src/agent-select.js`, `.github/workflows/`, `spike/q1-permission-payload.json`, `.squad/decisions/inbox/0.13-alignment-summary.md`, `LICENSE`
- github/squad at `v2.0.0`: `README.md`, `CHANGELOG.md`, `docs/SQUAD-2.0-OVERVIEW.md`, the docs pages for PRD mode, GitHub Issues mode, labels, human team members and using Squad across clients, `templates/workflows/`, `templates/issue-lifecycle.md`, `src/Squad.Agents.AI/`, `packages/squad-cli/src/cli/commands/health.ts`, `packages/squad-sdk/src/resolution.ts`, `packages/squad-sdk/src/state-backend.ts`, `packages/squad-sdk/src/tools/index.ts`
- Avalonia: the 12.0, 12.1 and 12.2 release posts, the breaking changes page for 12, the TrayIcon, supported platforms, notifications and macOS deployment docs, the Parcel product page, the NuGet listing
- The DesktopNotifications project README, the Velopack signing docs, and the NuGet listing for `GitHub.Copilot.SDK`
