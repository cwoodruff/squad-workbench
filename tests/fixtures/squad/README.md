# Squad 2.0 fixtures

Real files and command output captured from Squad CLI **2.0.0** (`squad --version` printed `2.0.0`; every health report also carries `"cliVersion": "2.0.0"`). Parsers for health reports, configuration, capabilities blocks and rosters (WB-050 to WB-052, WB-060) are tested against these files, not against hand-typed examples (spec 2.14, 2.15, 5.1).

Captured on 2026-12-12 on macOS for issue WB-014 (#14).

The fixture suite in `tests/Workbench.Tests/SquadFixtures/` (WB-060, #60) runs every file listed in `fixtures.json` through every Squad parser. To recapture the fixtures when Squad releases a new version, follow [REFRESHING.md](REFRESHING.md), which also records the Squad versions the suite covers.

## How they were made

- Every project was a disposable repository created with `scripts/disposable-repo.sh create <variant>` outside this repository and removed afterwards with `scripts/disposable-repo.sh cleanup --all` (working agreement 10, spec 2.18).
- No agent session was started. The roster was populated with `squad cast --name <Name> --role <role>`, which writes the charter, history, casting registry, `team.md`, `routing.md` and the capabilities block without contacting a model.
- Health output was never edited. Where a status needed a particular project state, the *input* file (`team.md`, `routing.md`, `config.json` or `casting/registry.json`) was edited as an ordinary file in the disposable project and `squad health --json` was then run. Each such edit is listed below and in `fixtures.json`.
- After capture, the disposable run directory (`$TMPDIR/.../squad-workbench-disposable/<variant>.<token>`) was replaced with the neutral placeholder `/workspace/<variant>` in every file, so paths read `/workspace/copilot/project`, `/workspace/linked/team` and so on. Nothing else was changed.

`fixtures.json` is the machine-readable version of the table below: one entry per file with the Squad version, the variant, the commands in order, any hand edit and, for health reports, the process exit code.

## Files

All files: Squad 2.0.0.

### Health reports (`squad health --json`)

| File | Top-level status | Non-pass checks | Exit | How it was produced |
|---|---|---|---|---|
| `health/pass.json` | pass | state-backend and env-vars `skip` | 0 | `create copilot`, then `squad cast` Ripley (lead), Parker (backend), Kane (tester) |
| `health/info.json` | pass | team `info` | 0 | As pass, then the Rai and Fact Checker rows deleted from `team.md` (their `agents/` directories stay) |
| `health/warn.json` | pass | routing `warn` | 0 | As pass, then the row `\| Backend Developer \| Kane \| — \|` added to `routing.md` |
| `health/fail.json` | fail | team, registry-charters, routing `fail` | 1 | `create copilot` with no cast (a freshly initialised project) |
| `health/no-squad.json` | fail | team, registry-charters, routing `fail` | 1 | `create plain` (git repository, no Squad) |
| `health/state-local.json` | fail | state-backend `pass` (configured) | 1 | `create plain`, then `squad init --client copilot --state-backend local --no-vscode-default` |
| `health/state-orphan.json` | fail | state-backend `pass`, `metadata.stateBackend` `orphan` | 1 | `create orphan` |
| `health/state-two-layer.json` | fail | state-backend `pass`, `metadata.stateBackend` `two-layer` | 1 | `create two-layer` |
| `health/state-external-stub.json` | pass | state-backend `pass` ("Configured external-stub state backend is reachable") but `metadata.stateBackend` `local` | 0 | `create plain`, then `squad init --client copilot --state-backend external-stub --no-vscode-default`, then `squad cast` Ripley (lead), Parker (backend), Kane (tester) |
| `health/linked.json` | pass | none besides `skip` | 0 | `create linked`, `squad cast` Ripley and Kane in `team/`, `squad client sync` in `project/`, health run in `project/` |

### Configuration (`.squad/config.json`)

| File | Keys covered | How it was produced |
|---|---|---|
| `config/default-copilot.json` | `version`, `clients` (no `stateBackend`: local by default) | `create copilot` |
| `config/state-local.json` | `stateBackend: local` | `squad init --client copilot --state-backend local` |
| `config/state-orphan.json` | `stateBackend: orphan` | `create orphan` (`--state-backend orphan`) |
| `config/state-two-layer.json` | `stateBackend: two-layer` | `create two-layer` (`--state-backend two-layer`) |
| `config/state-external-stub.json` | `stateBackend: external-stub` | `squad init --client copilot --state-backend external-stub` (unchanged by the three casts) |
| `config/clients.json` | `clients: [copilot, claude]` | `squad client add claude` |
| `config/models.json` | `defaultModel`, `agentModelOverrides` | `squad config model claude-sonnet-5.5`, `squad config model claude-opus-5.5 --agent kane` |
| `config/model-profile.json` | `modelProfile: balanced` plus the keys above | **Hand edit**: Squad 2.0.0 has no CLI command that writes `modelProfile` (the SDK's `writeModelProfile` has no CLI caller) |
| `config/economy-legacy.json` | `economyMode: true` (legacy boolean) | `squad economy on` |
| `config/cost-policy-flat.json` | `costPolicy.maxCategory: versatile` | **Hand edit**: no CLI command writes `costPolicy` |
| `config/cost-policy-nested.json` | `models.costPolicy.maxCategory: lightweight` | **Hand edit**: no CLI command writes `models.costPolicy` |
| `config/linked-project.json` | `teamRoot: "../team"`, `projectKey: null` | `create linked` (`squad init --mode remote <team>`) |

No Squad 2.0.0 CLI command writes `modelProfile` or `costPolicy` (flat or nested); the SDK reads them. These three files show the shape the SDK reads, not a file any CLI command produced.

### Capabilities blocks (`.github/agents/squad.agent.md`)

| File | Block | How it was produced |
|---|---|---|
| `capabilities/complete.squad.agent.md` | `<!-- squad:capabilities schema=1 specialists=3 taskTypes=3 hints=3 -->` | The whole agent file from the pass project after the three casts |
| `capabilities/pending.squad.agent.md` | `<!-- squad:capabilities schema=1 status=pending -->` | `create copilot`, `.squad/casting/registry.json` overwritten with invalid JSON, then `squad upgrade`. The upgrade rewrote the file from the template and warned "Could not refresh squad.agent.md team capabilities", leaving the template's pending placeholder |

Both are full files, so a parser can be tested on finding the block inside the real document (between `<!-- SQUAD:TEAM-CAPABILITIES:BEGIN -->` and `<!-- SQUAD:TEAM-CAPABILITIES:END -->`).

### Roster

| File | Content |
|---|---|
| `roster/team.md` | Three members plus the built-in support agents table (Scribe, Ralph, Rai, Fact Checker) |
| `roster/team-empty.md` | `team.md` straight after `squad init`: coordinator row, empty Members table |
| `roster/routing.md` | `routing.md` from the same project as `roster/team.md` |

### Linked project layout

| File | Content |
|---|---|
| `linked/tree.txt` | Every path under the team and project repositories (without `.git`, `skills/` and `templates/` entries) after the team was cast |
| `linked/project/.squad/config.json` | The project's config with `teamRoot: "../team"` |
| `linked/team/.squad/config.json` | The team repository's own config |
| `linked/team/.squad/team.md` | The team's roster (Ripley, Kane) |
| `linked/project/.github/agents/squad.agent.md` | The project's own agent file after the team was cast (Ripley, Kane in `team/`) and after `squad client sync` in `project/`. Its block is still `<!-- squad:capabilities schema=1 specialists=0 taskTypes=0 hints=0 -->`, while the team repository's own file at the same point reads `specialists=2 taskTypes=2 hints=2` |
| `linked/health-before-cast.json` | Health from `project/` before the team was cast (exit 1) |

## What the captures showed

- A freshly initialised project reports `fail` (empty Members table, empty casting registry, no routing rules). `fail` needs no edit.
- A directory with no Squad does not make `squad health --json` error: it prints a full `squad-health/v1` report with status `fail`, exit 1, and messages such as `.squad/team.md not found`. Its status is the same as a fresh project's; only the messages differ. Detect "no Squad" from the directory (spec 2.14), not from the report.
- `info` in 2.0.0 comes only from the `team` check: an optional built-in (`rai`, `fact-checker`) has an `agents/<id>` directory but no row in `team.md`. `squad cast` adds those rows itself, so a CLI-only project never shows `info` without the edit above.
- `warn` comes from `routing` (duplicate or conflicting work types) or from `registry-charters` (a charter without the 2.0 `## Identity` block). The routing case is captured. The charter case was tried by renaming the `## Identity` heading and still reported `pass`, so no charter `warn` fixture exists.
- With `info` or `warn` the top-level status stays `pass` and the exit code is 0.
- `external-stub` is accepted by `squad init --state-backend external-stub` and written to `config.json` as `"stateBackend": "external-stub"`, although `squad init --help` lists only `local|orphan|two-layer`. Health then reports a mismatch: the `state-backend` check message names the configured backend ("Configured external-stub state backend is reachable") while `metadata.stateBackend` is `local` (`health/state-external-stub.json`). `config.json` and the check message name the configured backend. When the two disagree, the Workbench follows the health report's `metadata.stateBackend` (decision 1f, `health/state-external-stub.json`).
- Legacy `external` normalises to `external-stub`: `squad init --state-backend external` writes `"stateBackend": "external-stub"`, and a `config.json` edited to `"stateBackend": "external"` gives the same health report (check message names `external-stub`, metadata `local`). Neither of these was kept as a fixture; they differ from the captured files only as described.
- `orphan` and `two-layer` init create a `squad-state` branch and report `metadata.stateBackend` accordingly. A linked project reports `metadata.stateBackend: local` and resolves `resolvedTeamRoot` and `resolvedSquadDir` to the team repository.
- A linked project has no `team.md`, `routing.md`, `agents/` or `casting/` of its own (see `linked/tree.txt`), matching spec 2.14. Its own `squad.agent.md` kept `specialists=0` after the team was cast, even after `squad client sync` (`linked/project/.github/agents/squad.agent.md`), so the project's capabilities block can be stale for a linked team: `specialists=0` there does not mean the team is empty.

## Not captured

- **`stateLocation`** (external state). It is written by `squad externalize`, which moves state into platform-local storage under the user profile. That is outside a disposable repository, so it was not run.
- **`registry-charters` `warn`**: see above.
- **`hydrafusion`, `quality-first` and `economy` model profiles**: only `balanced` was written; the other values differ only in the string.

## Rules for adding fixtures

- Produce them in a disposable repository with the Squad CLI, never by typing them.
- Never hand-edit command output. If a project state needs an edit, edit the input file and record it in `fixtures.json` and here.
- Replace run directories with `/workspace/<variant>` and scan for user names, home-directory and system temp paths (the macOS and Linux home roots, the macOS private and per-user temp folders), email addresses and tokens before committing.
- Record the Squad version and the commands for every file.
