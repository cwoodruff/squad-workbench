# Squad-Workbench threat model

- Issue: WB-015 ([#15](https://github.com/cwoodruff/squad-workbench/issues/15))
- Source of truth: [specification](../spec/squad-workbench-spec.md), sections 2.3, 2.7, 2.8, 2.12, 2.13, 2.14, 2.15, 2.20 and 5.3. Where this document and the specification disagree, the specification wins (working agreement 1).
- Companion: [security test checklist](checklist.md), one row per requirement SEC-01 to SEC-15 with the test that proves it and the issue that adds it.
- Status: written before any code exists. Nothing here was tested. It is re-read at each security review (WB-047, WB-061) and at each milestone exit.

## 1. What the app is, from a security point of view

Squad-Workbench is a desktop app for one person on one machine (spec 2.1). It:

1. Starts GitHub Copilot CLI agents in a folder the user picks. Those agents can run commands, write files and fetch URLs on the user's machine, gated by permission requests (2.13, 5.3).
2. Puts each permission request in front of the human as an approval card, and answers it only with the human's "Allow once" or "Deny" (D11, FR-07, FR-08).
3. Reads Squad team state from the repository (`.squad/`, `.github/agents/squad.agent.md`, `.squad-workbench.json`) and runs the `squad` CLI for health (2.14).
4. Keeps a journal, logs and per-user settings on disk (2.8, 2.12).

It runs as the user, opens no listening socket and sends no telemetry (NFR-06, SEC-15). It has no server, no database server and no background service (2.8).

The core security claim of the product is goal 2 in section 2.3: every tool approval reaches a human with the literal command and paths, and the app never approves on the human's behalf.

## 2. Assets

| ID | Asset | Why it matters |
|---|---|---|
| A1 | The integrity of the user's machine: files, repositories, installed software | An agent that runs a command the human did not allow can change or destroy any of it |
| A2 | The human approval decision | The product exists to make this decision real. A decision made by anything other than the human, or made on a misleading card, is a failure even if nothing bad runs |
| A3 | Credentials in the user's environment and profile: the Copilot sign-in, GitHub tokens, cloud keys and other secrets in environment variables | A child process that receives them, or a log that records them, can leak them |
| A4 | Files outside the opened project: the home directory, SSH keys, other repositories | The Squad tab reads files. Repository content must not be able to point those reads elsewhere |
| A5 | Local private data: paths (which contain the user name), transcripts, journal, logs, health diagnostics | Shown locally only. Must not leave the machine (SEC-13, NFR-06, NFR-10) |
| A6 | The per-user security settings: "follow external Squad state", deny-after timeout, session limit | A repository that can change them can widen its own reach (SEC-08, SEC-14) |
| A7 | Supervision of agent processes | An agent running with nobody watching cannot have its approvals answered and cannot be stopped from the UI (goal 3, NFR-05) |

## 3. Actors

| Actor | Trust | Notes |
|---|---|---|
| The human user | Trusted | The only party allowed to make an approval decision or change a security setting |
| The app's own code | Trusted, but must be proven by test | Includes the Copilot adapter, which is the only code that references the SDK (NFR-08) |
| Third-party packages (`Squad.Agents.AI`, `GitHub.Copilot.SDK`, Avalonia, others in 2.17) | Trusted code with unsafe defaults | `Squad.Agents.AI`'s default permission handler approves everything, and it adds `--allow-all` when launching a full Copilot CLI unless the host passed a permission flag (2.13, [Certain]) |
| Repository content | Untrusted | The user may open any folder, including a cloned repository written by someone else |
| Agent output | Untrusted | The agent's text, tool titles, commands and permission payloads are shaped by the model, which reads repository content and the web and can be steered by prompt injection |
| The process environment: `PATH`, the working directory, environment variables | Partly untrusted | `PATH` can contain directories the user does not control or did not expect, and relative entries resolve against the working directory, which is the repository |
| The `squad` CLI, `copilot` CLI, `node`, `git` as found on the machine | Trusted to be what they claim only after resolution to an absolute path | The app cannot vouch for what is on disk, but it can stop text from the repository or `PATH` from changing how they are started |

## 4. Trust boundaries

```text
                    +-------------------------------------------------------------+
   human  <--TB1--> |  Squad-Workbench process (Core + App)                       |
   (trusted)        |                                                             |
                    |   per-user settings, journal, logs  <--TB5--> user profile  |
                    |                                                             |
                    |   SquadContext / document reads   <--TB2--> repository      |
                    |                                              (untrusted)    |
                    |   Copilot adapter + approval broker <--TB3--> agent runtime |
                    |                                         and agent output    |
                    |                                              (untrusted)    |
                    |   process launcher / locator      <--TB4--> PATH, env,      |
                    |                                         child processes     |
                    |   third-party packages            <--TB7--  (unsafe         |
                    |                                              defaults)      |
                    +-----------------------------+-------------------------------+
                                                  |
                                 TB6: no listener, no telemetry. [Inferred] The
                                 agent runtime talks to GitHub itself, outside
                                 the app (to be confirmed by WB-007/WB-011).
```

| ID | Boundary | What crosses it | Direction of distrust |
|---|---|---|---|
| TB1 | Human and UI | Approval decisions, settings, prompts. Cards, transcripts and documents shown to the human | The UI must show untrusted content so it cannot impersonate the app (SEC-10) |
| TB2 | App and repository content | `.squad/` documents, `config.json`, the capabilities block, `.squad-workbench.json`, symlinks, file sizes | Repository to app |
| TB3 | App and agent runtime | Runtime events, transcript text, permission requests with commands, paths and URLs, the options offered | Agent to app |
| TB4 | App and the processes it starts | Executable resolution through `PATH`, argument lists, the environment passed down, stdout and stderr, exit codes | Environment to app, and app to child (credentials) |
| TB5 | App and its own files in the user profile | Settings, journal, process records, logs | Trusted, but must never be read from a project directory (WB-020) |
| TB6 | Machine and network | Nothing from the app itself. **[Inferred]** The agent runtime's own traffic to GitHub is outside this model; spec 2.13 does not state this, to be confirmed by WB-007 and WB-011 | Network to app: closed by SEC-15 |
| TB7 | App and third-party packages | Permission handlers, launch flags, default behavior | Package defaults are treated as hostile to A2 |

## 5. Threats

Threat IDs are stable so that the checklist, reviews and bug reports can cite them. Each threat lists the requirement that answers it. A requirement can answer several threats, and section 6 gives the reverse map.

### 5.1 Hostile repository (TB2)

The user opens a folder whose contents were written by someone else. The attacker controls every file in it, including symlinks, and the names, sizes and contents of Squad files.

| ID | Threat | Example | Answered by |
|---|---|---|---|
| T-R1 | Path traversal through a document or member name | A roster row names a member `../../.ssh`, so `agents/<member>/history.md` points outside `.squad/` | SEC-06, SEC-07 |
| T-R2 | Symlink escape | `.squad` or `.squad/decisions.md` is a symlink to `~/.ssh/id_ed25519` or to another repository | SEC-07 |
| T-R3 | Configuration that redirects reads outside the project | `config.json` sets `teamRoot` or `stateLocation` to the home directory, so the Squad tab reads and displays files from there | SEC-08 |
| T-R4 | Resource exhaustion through oversized documents | A multi-gigabyte `decisions.md` freezes the UI or exhausts memory | SEC-09 |
| T-R5 | Markup or control characters in documents that spoof the UI | A document contains markup that would render as a fake "Allow" button, a hidden region, or a link, or terminal control characters that hide text | SEC-10 |
| T-R6 | Argument injection through agent or model names | `.squad-workbench.json` sets the agent to `--allow-all` or a model to `x --yolo`, or a name with control characters that misleads the UI | SEC-11, SEC-02 |
| T-R7 | Repository file that changes security settings or carries credentials | `.squad-workbench.json` adds `followExternalState: true`, a deny-after setting, extra CLI flags, or a token | SEC-14, SEC-08 |
| T-R8 | Squad marker in an unrelated ancestor | A `.squad/` in the home directory or a parent folder makes an unrelated folder look like a Squad project and steers agent choice | Spec 2.14 detection rule (WB-023). Not a numbered SEC requirement. See section 6 |
| T-R9 | Repository content that steers the `squad` CLI during the health probe | The health probe runs `squad health --json` in the repository. Whatever the CLI reads there, the child must not receive the user's secrets | SEC-12, SEC-04 |
| T-R10 | Prompt injection of the agent through repository content | A README instructs the agent to run `curl … \| sh` | Not prevented by the app. Contained by SEC-01 to SEC-03: the command still needs a human "Allow once", and the card shows it literally (SEC-10). See section 8 |

### 5.2 Hostile agent output (TB3)

The agent's text and its permission requests are untrusted. A model steered by prompt injection, or a misbehaving runtime, controls them.

| ID | Threat | Example | Answered by |
|---|---|---|---|
| T-A1 | Approval without a human | A default permission handler in a dependency approves everything. A code path returns "allow" on error. An "allow always" option offered by the runtime is selected | SEC-01 |
| T-A2 | Permission gates opened at launch | `--allow-all`, `--allow-all-tools`, `--allow-all-paths`, `--allow-all-urls` or `--yolo` reaches the Copilot CLI, so no permission request is ever raised. `Squad.Agents.AI` adds `--allow-all` by default when it launches a full CLI | SEC-02 |
| T-A3 | Approval by timeout or inattention | The user is away. A pending request resolves to allow after a delay | SEC-03 |
| T-A4 | Misleading approval card | The command text contains markup, control characters, a carriage return that hides the real command, or is long enough to be truncated so the dangerous part is off screen | SEC-10 (with the UX rule in 2.11 that the command is never truncated). The payload of a `write` or `mcp` request (file content, diff, MCP arguments) follows the 2.11 approval payload rules: shown whole up to 2,000 characters, otherwise cut with a marker and "Show all", "Allow once" offered only once the whole payload is on the card, refused unseen above 262,144 characters, deny-only when the runtime sent none ([#181](https://github.com/cwoodruff/squad-workbench/issues/181)). That the whole payload was shown is not proof it was read: see the section 8 row. Homoglyphs and lookalike characters are an accepted residual risk: see the homoglyph row in section 8 |
| T-A5 | Transcript that impersonates the app | Agent text formatted to look like a system message or an approval prompt | SEC-10 |
| T-A6 | Accidental approval | Focus lands on "Allow once" and the user presses Enter | SEC-01, UX rule in 2.11 (neither button is the default) |
| T-A7 | Agent process outlives supervision | The app crashes or quits and the agent keeps running with pending or future tool calls nobody sees | Goal 3, NFR-05, FR-24. Not a numbered SEC requirement. See section 6 |
| T-A8 | Flood of output | A fast stream makes the UI unusable, so approvals cannot be read | NFR-04 (bounded buffer, batching). Not a numbered SEC requirement |

### 5.3 Hostile PATH and process environment (TB4)

The app starts `copilot`, `squad`, and possibly `node` and `git`. It finds them through `PATH` and starts them in the repository's working directory.

| ID | Threat | Example | Answered by |
|---|---|---|---|
| T-P1 | Shell interpretation of arguments | A prompt, path or name containing `;`, `&`, `\|`, `$( )` or backticks is executed when the command line goes through a shell | SEC-04 |
| T-P2 | Executable planted in the working directory or a relative PATH entry | The repository contains `squad.exe` or `copilot.cmd`. A relative or empty `PATH` entry, or the Windows current-directory search, resolves to it | SEC-04 (absolute path resolution). Probed in WB-061 |
| T-P3 | Windows npm `.cmd` shim run through `cmd.exe` | Text from the repository or from `PATH` lands on a `cmd.exe` command line and is parsed as commands. This is the class squad-hub found. See section 7 | SEC-05, SEC-04 |
| T-P4 | Credential leak to child processes | The `squad` CLI, or whatever answers to that name on `PATH`, receives `GITHUB_TOKEN`, cloud keys or passwords from the app's environment | SEC-12 |
| T-P5 | Hanging or chatty child | A fake or broken `squad` never exits or prints unbounded output | WB-049 timeout and output cap, under SEC-04's process rules. Not a numbered SEC requirement |
| T-P6 | Killing the wrong process | A reused process id from a previous run belongs to an unrelated process, which the crash reaper ends | WB-064. Not a numbered SEC requirement |
| T-P7 | Process tree termination through a name lookup | Ending a tree by calling `taskkill` or `kill` by bare name runs whatever answers to that name on `PATH` | SEC-04. WB-078 requires the .NET API |

### 5.4 Local leakage and network exposure

| ID | Threat | Example | Answered by |
|---|---|---|---|
| T-L1 | Local paths and diagnostics leave the machine | Health diagnostics with home directory paths are sent in telemetry, an update check, an exporter, or an automatically filed report | SEC-13, NFR-06 |
| T-L2 | Secrets in logs | A token passed as an argument or environment variable is written to the log file | NFR-10 (WB-021 redaction). Related to SEC-12 and SEC-13 |
| T-L3 | Secrets in test fixtures | A captured health report or permission payload committed with a real token or user name | WB-014 and WB-007 acceptance criteria |
| T-N1 | Network listener | Any listening socket, even on localhost, lets another local or remote process read sessions or answer approvals | SEC-15, NFR-06 |

## 6. Requirement to threat map

Every security requirement in spec section 2.7, with the threats it answers and the asset it protects.

| Requirement | Text (abridged from 2.7) | Threats answered | Assets |
|---|---|---|---|
| SEC-01 | The app never approves on its own. No "allow all", no "always allow", no approving default | T-A1, T-A6, and the containment of T-R10 | A1, A2 |
| SEC-02 | The adapter never passes `--allow-all`, `--allow-all-tools`, `--allow-all-paths`, `--allow-all-urls` or `--yolo`, and removes them if a dependency adds them | T-A2, T-R6 | A1, A2 |
| SEC-03 | An unanswered approval stays pending or is denied, never allowed by timeout | T-A3 | A1, A2 |
| SEC-04 | No shell, argument list, absolute executable path | T-P1, T-P2, T-P7, T-R9 | A1, A3 |
| SEC-05 | On Windows, no `.cmd` or `.bat` shim through `cmd.exe` with untrusted text. If safety cannot be proven, report unavailable | T-P3 | A1, A3 |
| SEC-06 | Squad documents are named from a fixed list. No part of a request is a file path | T-R1 | A4 |
| SEC-07 | Every Squad-tab read is realpath-resolved and must stay inside the accepted root. Escaping links are refused | T-R1, T-R2 | A4 |
| SEC-08 | By default, Squad state is read only inside the project. Following an outside team root needs the user's own setting, which a repository cannot set | T-R3, T-R7 | A4, A6 |
| SEC-09 | Documents capped at 256 KB, with truncation stated | T-R4 | A7 (a frozen UI cannot answer approvals), availability |
| SEC-10 | Agent output, repository content and Squad documents are rendered as text, never as markup | T-R5, T-A4, T-A5 | A2 |
| SEC-11 | Agent and model names from a repository match `^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$` before use as arguments or display | T-R6 | A1, A2 |
| SEC-12 | The health probe runs with a reduced environment without token, secret, password or key variables | T-P4, T-R9 | A3 |
| SEC-13 | Health diagnostics and messages are shown locally and never written to anything that leaves the machine | T-L1 | A5 |
| SEC-14 | A repository configuration file can select an agent or model only. It never carries credentials or changes security settings | T-R7 | A3, A6 |
| SEC-15 | No listening network port | T-N1 | A2, A5 |

Threats answered by other parts of the specification rather than a SEC requirement: T-R8 (2.14 detection rule, WB-023), T-A7 (NFR-05, FR-24, WB-026, WB-064), T-A8 (NFR-04, WB-025, WB-030), T-P5 (WB-049), T-P6 (WB-064), T-L2 (NFR-10, WB-021), T-L3 (WB-007, WB-014). They are listed so the reviews in WB-047 and WB-061 check them too. They are not added to the SEC list, because changing 2.7 needs a `spec-change` pull request (working agreement 2).

## 7. Worked example: the Windows npm `.cmd` shim injection

### 7.1 What the specification states

Only these facts come from the specification. Nothing in this section claims more about squad-hub's code or its fix.

- On Windows, npm installs `squad` as a `.cmd` shim (2.12, "Starting `squad`" row; WB-078 context).
- squad-hub found a real command injection through the npm shim (2.20, "Windows process spawning" risk; WB-078 context: "squad-hub found a command injection through that path").
- The mitigation is SEC-04 and SEC-05, "with a regression test that runs the attack" (2.20).
- SEC-05: on Windows the app does not execute `.cmd` or `.bat` shims through `cmd.exe` with untrusted text in the command line. If a safe invocation cannot be proven, the feature reports itself unavailable and says why.
- WB-078's regression test uses "a PATH directory whose name contains command separators" and asserts no side effect, and its acceptance criteria say no code path passes repository or PATH text through `cmd.exe`.

The specification does not say which text squad-hub passed, which API it used, or how it fixed the bug. This document does not either.

### 7.2 Why the class exists (inferred, general Windows behavior, not a claim about squad-hub)

The following is general knowledge about Windows, marked **[Inferred]** because the specification does not state it and none of it has been tested in this project.

- **[Inferred]** A `.cmd` or `.bat` file is not a native executable. Windows runs it through `cmd.exe`, even when the caller asked to start the file directly without a shell. The caller's argument list is flattened into one command line, and `cmd.exe` parses that line with its own rules: `&`, `|`, `<`, `>`, `^`, `%` and quotes have meaning, and the escaping rules differ from the rules a C or .NET program uses to split its arguments.
- **[Inferred]** Because of that, "no shell, argument list" (SEC-04) is not enough on its own on Windows when the target is a shim. A careful argument list can still be reinterpreted by `cmd.exe`.
- **[Inferred]** An npm shim typically contains the path to its own directory and to the package's Node entry script, then calls `node` with them. Text that reaches the `cmd.exe` line can therefore come from three places: the arguments the app passes, the directory the shim was found in (which comes from `PATH`), and the working directory (the repository).
- **[Inferred]** That matches the shape of WB-078's regression test: a `PATH` directory whose name contains command separators. The attack has one prerequisite: the directory name reaches the command line that `cmd.exe` parses unquoted. When that happens, the part after the separator runs as a command. Quoting by the caller is not a fix: when `cmd.exe /c` is given a caller-quoted command line and the quoted part contains any of `& < > ( ) @ ^ |`, it strips the outer quotes before parsing, so the name reaches the parser unquoted anyway. `%` is expanded even inside quotes. This is why WB-078's test needs a control run: it starts the shim the way a caller that applies only SEC-04 would (`ProcessStartInfo` with `FileName` set to the absolute shim path, arguments through `ArgumentList`, `UseShellExecute = false`), which Windows runs through `cmd.exe /c`, and asserts that the marker file is created, so the fixture is shown to be a real attack (see the [checklist](checklist.md#sec-05-no-cmd-or-bat-shim-through-cmdexe-on-windows)).

### 7.3 How the threat maps onto this model

| Element | In this example |
|---|---|
| Boundary | TB4, the process launcher and `PATH` |
| Attacker | Whoever controls a `PATH` directory name or the text passed as an argument. For Squad-Workbench the arguments are fixed (`health --json`, `--version`), so the remaining input is `PATH` and the working directory |
| Asset | A1 (arbitrary command execution as the user) and A3 (the executed command inherits whatever environment the shim received) |
| Threat ID | T-P3, with T-P2 and T-P7 nearby |

### 7.4 What Squad-Workbench does about it

1. **M3, all systems (WB-049, [#49](https://github.com/cwoodruff/squad-workbench/issues/49)).** Resolve `squad` to an absolute path and record the file kind. On Windows, if the only thing found is a `.cmd` or `.bat` shim, do not run it. Report health and doctor as unavailable with the reason. This is SEC-05's fallback, chosen first on purpose: an unavailable health check costs a feature, an injection costs the machine.
2. **M5, Windows (WB-078, [#78](https://github.com/cwoodruff/squad-workbench/issues/78)).** Prefer a standalone `squad.exe`. For an npm install, resolve the shim to its Node entry script and run `node` (itself resolved to an absolute path) with an argument list, never the shim. If neither route can be proven safe, stay unavailable. End process trees with the .NET API, not by running an executable by bare name.
3. **Regression test (WB-078).** On `windows-latest`, put a directory whose name contains command separators on `PATH`, place the shim there, run the health probe, and assert that no side effect occurred (for example, that a marker file the injected command would create does not exist). This follows 2.15: assert side effects, not output.
4. **Review (WB-061, [#61](https://github.com/cwoodruff/squad-workbench/issues/61)).** Try to make the locator execute something from the working directory or a hostile `PATH` entry.

### 7.5 What to learn from it

- A rule that holds on two systems can fail on the third. **[Inferred]** On Windows, SEC-04 alone may look complete while a shim still hands its text to `cmd.exe`, which is why SEC-05 exists as a separate requirement.
- WB-078's regression test puts the attack in a `PATH` directory whose name contains command separators, not in anything the user types. Threats from `PATH` and the working directory deserve the same suspicion as threats from repository files.
- "Unavailable, and here is why" is an acceptable security outcome. SEC-05 makes it the default until a safe route is proven.

## 8. Out of scope, and why

These are deliberately not defended by v1. Each is tied to a non-goal in spec section 2.3 where one applies. A promoted M7 issue that reopens one of them must update this document first.

| Out of scope | Why | Tie to 2.3 or spec |
|---|---|---|
| Remote attackers reaching the app over the network | There is no listener, hosted hub, or remote access, so there is nothing to attack remotely. SEC-15 and the WB-029 test keep it that way | Non-goal: remote or phone access, hosted hub, any network listener |
| Other users on the same machine, sign-in, device tokens, multi-tenant isolation | One person on one machine. There are no accounts to protect | Non-goal: multiple users, sign-in, device tokens |
| Cloud devices, Azure Container Apps dispatch, Teams cards, web push | Not built, so not modeled | Non-goal: cloud devices and related items |
| Hosts other than GitHub Copilot and their approval surfaces | Only the Copilot adapter exists. Spec 2.21 notes other hosts' approval surfaces were not checked | Non-goal: supervising hosts other than Copilot. D5 |
| Safety of "always allow" or scoped rules | There are none. Any rule engine would change SEC-01 and needs its own model (WB-106 is design only) | Non-goal: "always allow" rules or any automatic approval. D11 |
| Integrity of writes to Squad team files | The Squad tab is read-only, so there is no write path to defend | Non-goal: editing Squad team files |
| Sessions started outside the app | The app cannot attach to them and does not supervise them (2.13) | Non-goal: attaching to sessions started outside the app |
| Safe rendering of Markdown or HTML | Transcripts and documents are plain text (SEC-10). Rendering would need a new threat review (WB-108) | Non-goal: Markdown or HTML rendering of transcripts |
| What a command does after the human allows it | The human's "Allow once" is the authority. The app's job is to make the decision informed (literal command, paths, URLs) and real (deny leaves no side effect). A convincing but harmful command that the human allows is residual risk | Goal 2 in 2.3 |
| A payload shown whole but not read | The approval payload rules (2.11) make "Allow once" wait until the whole `write` or `mcp` payload is on the card, up to 262,144 characters. They cannot make the human read it: a harmful line deep in a long diff or argument list can be scrolled past. The same holds for a long command, which 2.11 shows whole and wrapped with no proof of reading. The card states the payload's length and asks for an explicit "Show all" before "Allow once", which is as far as the card can go. The payload is also the runtime's own preview of the action (5.2), not a guarantee of what the tool does. Recorded with the spec-change [#224](https://github.com/cwoodruff/squad-workbench/pull/224) (Product Owner approval, Bishop review) and implemented in [#181](https://github.com/cwoodruff/squad-workbench/issues/181) | Goal 2 in 2.3; T-A4 |
| Homoglyphs and lookalike characters in commands, paths and URLs | A command, path or URL host can use characters that look like others but are different code points (Cyrillic `а` for Latin `a`, fullwidth forms, mixed scripts), so the card is literal but misread. This is the remaining part of T-A4, and a way for T-R10 to dress up a harmful command. SEC-10 makes invisible, control and space-like characters visible as code points, but visible lookalike letters are shown as they are, with no mixed-script or confusable flag. **Accepted residual risk** by the Product Owner on 2026-12-19 ([#195](https://github.com/cwoodruff/squad-workbench/issues/195), option 3, on the recommendation of Ripley and Bishop). Scope: v0.1.0, macOS, the approval card, the transcript and Squad documents. Revisit before distribution beyond the owner (M6) or at v0.2.0 planning, whichever comes first. No spec-change: SEC-10's text is unchanged. Follow-up [#212](https://github.com/cwoodruff/squad-workbench/issues/212) (M4) shows the ASCII (punycode) form of non-ASCII URL hosts on the card and in the transcript's approval entry. UTS #39 mixed-script and confusable flagging for paths and commands is optional and unscheduled | Goal 2 in 2.3; T-A4, T-R10 |
| Prompt injection of the agent itself (T-R10) | The app cannot control what the model decides to request. It contains the result through SEC-01 to SEC-03 and SEC-10 | Goal 2 in 2.3 |
| The agent runtime's own network traffic, the Copilot service, and the user's GitHub account security | **[Inferred]** Outside the process boundary. The runtime authenticates and talks to GitHub without the app in the path. Spec 2.13 does not state this; to be confirmed by WB-007 and WB-011 | Inferred; 2.13 constraints say only that the app starts the session and that live runs need a signed-in Copilot user |
| Malware or another process already running as the user, or an administrator | It can read the user's files, settings and journal directly and inject into the app. No desktop app running as the user can defend against it | Follows from 2.1 (one person, one machine) |
| Physical access to an unlocked machine | Same reason | Follows from 2.1 |
| A compromised build of a pinned dependency or of the `copilot` or `squad` binaries themselves | Partly addressed by exact pins and lock files (NFR-07, 2.17) and by signing in M6, but not modeled further. The app trusts the binary it resolved, and defends only how it is started and what it is given | NFR-07, D6 |
| Code signing, notarization and update channel integrity | Distribution is personal use first (D6). An update mechanism does not exist (WB-097 decides) | D6, WB-097 |

## 9. Optional work that would change this model

Each of these M7 issues touches a boundary above. None may be promoted without a revision of this document reviewed by the Security reviewer.

| Issue | What changes |
|---|---|
| WB-101 ([#101](https://github.com/cwoodruff/squad-workbench/issues/101)) approvals from a phone | Opens TB6. Conflicts with SEC-15 and the first non-goal |
| WB-103 ([#103](https://github.com/cwoodruff/squad-workbench/issues/103)) read-only MCP server | Adds a new caller over standard input and output. Must have no approve tool (SEC-01) and exposes transcripts and paths (SEC-13) |
| WB-105 ([#105](https://github.com/cwoodruff/squad-workbench/issues/105)) OpenTelemetry export | Sends data out of the process. Must not carry command text or diagnostics with paths (SEC-13, NFR-06) |
| WB-106 ([#106](https://github.com/cwoodruff/squad-workbench/issues/106)) scoped approval rules | Changes SEC-01 and D11 |
| WB-107 ([#107](https://github.com/cwoodruff/squad-workbench/issues/107)) link pull requests | A GitHub API call would be the app's first network call |
| WB-108 ([#108](https://github.com/cwoodruff/squad-workbench/issues/108)) Markdown rendering | Changes SEC-10 |
| WB-097 ([#97](https://github.com/cwoodruff/squad-workbench/issues/97)) update strategy | An update check would be the app's first network call |

## 10. Assumptions this model depends on

These come from the specification and are not yet verified. If one fails, the model must be revised.

| Assumption | Spec tag | Verified by |
|---|---|---|
| A permission handler can hold a request for minutes without the runtime timing out | [Guessing], 2.13 | WB-007 |
| The permission request carries the literal command and paths | [Guessing], 2.13 | WB-007, WB-037 |
| With the SDK's bundled runtime, permissions flow through the SDK handler | [Certain] from a source comment, not run, 2.13. **[Inferred], unverified:** that this covers all three gates (tools, paths, URLs); to be verified by WB-007 | WB-007, WB-036 |
| The Copilot CLI has the three gates and five opening flags named in 5.3 | [Certain] as a reading of `Squad.Agents.AI` source, 5.3. **[Inferred], unverified:** that these are the only gates and flags; 5.3 does not claim completeness. To be verified by WB-007 | WB-007, WB-024 |
| `Process.Kill(entireProcessTree: true)` ends the whole tree on Windows and Linux. On macOS it is unsafe: its SIGSTOP plus an orphaned root's exit SIGHUPs our process group, so macOS uses `ProcessTree.Kill` (no SIGSTOP, deepest first, refuses pid ≤ 0, Workbench and its ancestors) | [Certain], 2.12 (macOS correction: #233) | WB-013, WB-026 |
