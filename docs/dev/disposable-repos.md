# Disposable Squad test repositories

Working agreement 10 (spec 2.18) says live agent runs happen only in disposable test repositories, never in this repository's working tree. `scripts/disposable-repo.sh` creates those repositories under the OS temp directory and removes them again.

## Requirements

- Bash and git. On Windows, run the script from Git Bash.
- The Squad CLI 2.x on `PATH` (`squad --version`). The `plain` variant does not need it.

The script runs only `git`, `squad init`, `squad health` and `squad --version`. It never starts an agent session. Start any live session yourself, inside the created project.

## Create a project

```sh
scripts/disposable-repo.sh create            # same as: create copilot
```

The command prints the project path on stdout and nothing else, so you can capture it:

```sh
P=$(scripts/disposable-repo.sh create)
cd "$P" && squad health --json
```

| Variant | What you get |
|---|---|
| `copilot` (default) | A git repository with `squad init --client copilot`. Local state backend. |
| `plain` | A git repository with one empty commit and no Squad. |
| `orphan` | A Copilot project created with `--state-backend orphan`. Mutable state lives on the `squad-state` branch, and Squad installs sync hooks in `.git/hooks`. |
| `two-layer` | As `orphan`, with `--state-backend two-layer`. |
| `linked` | Two repositories: `team/` with `squad init --client copilot`, and `project/` created with `squad init --client copilot --mode remote <team>`. The project's `.squad/config.json` has `"teamRoot": "../team"`. The printed path is `project/`. |

```sh
scripts/disposable-repo.sh create orphan
scripts/disposable-repo.sh create linked
```

Each repository starts on `main` with one empty commit. The `squad init` output is left uncommitted, as a user would have it right after running `squad init`.

### What `squad health` reports

A fresh project reports `"status": "fail"` and `squad health` exits 1. The `team`, `registry-charters` and `routing` checks fail because no team has been cast yet, and casting needs a live agent session. The report is still valid `squad-health/v1` JSON with `cliVersion` 2.0.0 and the resolved paths, which is what spec 2.14 asks the app to read. For `orphan` and `two-layer`, the `state-backend` check passes. For `linked`, `resolvedTeamRoot` points at the team repository.

## Where things go

Everything goes under one base directory, by default `$TMPDIR/squad-workbench-disposable` (or `/tmp/squad-workbench-disposable` when `TMPDIR` is not set). Each `create` makes its own run directory there:

```text
squad-workbench-disposable/
  .squad-workbench-disposable      marker file
  linked.Ab12Cd/
    .disposable-manifest           what this run created
    team/
    project/
```

Use `--base DIR` or the `SQUAD_DISPOSABLE_BASE` environment variable to put the base somewhere else. The script refuses, before creating anything, when the base is inside this repository (including its main checkout when you run from a worktree) or inside any other git working tree.

## List and clean up

```sh
scripts/disposable-repo.sh list                    # variant, project path, run directory
scripts/disposable-repo.sh cleanup <run-directory> # remove one run
scripts/disposable-repo.sh cleanup --all           # remove every run, then the base directory
```

Cleanup only removes directories that have a valid manifest. Before deleting a run it removes, through git, any worktree that one of its repositories registered outside the run directory, so worktrees and their branches added during a spike do not survive. When the last run is gone, the base directory goes too. If a `create` fails halfway, the script removes the partial run itself.

Branches such as `squad-state` live inside the disposable repositories, so deleting the run removes them. The script never changes this repository's branches or worktrees.
