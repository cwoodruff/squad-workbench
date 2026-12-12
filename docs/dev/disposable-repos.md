# Disposable Squad test repositories

Working agreement 10 (spec 2.18) says live agent runs happen only in disposable test repositories, never in this repository's working tree. `scripts/disposable-repo.sh` creates those repositories under the OS temp directory and removes them again.

## Requirements

- Bash 3.2 or later and git 2.31 or later (the script uses `git rev-parse --path-format=absolute`). On Windows, run the script from Git Bash.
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
  linked.0f3a9c1d2b7e6a45/       <variant>.<random token>
    .disposable-manifest           what this run created, including the token
    team/
    project/
```

Use `--base DIR` or the `SQUAD_DISPOSABLE_BASE` environment variable to put the base somewhere else. The script refuses, before creating anything, when:

- the base is inside this repository (including its main checkout when you run from a worktree) or inside any other git working tree;
- the base is `/`, is or contains `$HOME`, or contains this repository;
- the part of the path that does not exist yet contains `.` or `..`;
- the parent of the base does not exist (the script creates at most the base directory itself, never a chain of parents);
- the base already exists, is not empty and has no `.squad-workbench-disposable` marker;
- the script cannot work out this repository's root (for example, a copy of the script outside the repository, or git older than 2.31).

After creating the base it resolves it again and repeats the checks before writing anything into it.

## List and clean up

```sh
scripts/disposable-repo.sh list                    # variant, project path, run directory
scripts/disposable-repo.sh cleanup <run-directory> # remove one run
scripts/disposable-repo.sh cleanup --all           # remove every run, then the base directory
```

`list` and `cleanup` use the same base as `create` (`--base`, `SQUAD_DISPOSABLE_BASE` or the default), so pass the same `--base` you created with. `create` prints the exact cleanup command.

Cleanup removes a directory only when all of these hold:

- the base carries the `.squad-workbench-disposable` marker;
- the directory is a direct child of the base and is not a symlink (symlinks are never followed);
- its name is `<variant>.<token>` and its manifest has the same variant and token;
- it is not `/`, does not contain `$HOME` or this repository, and is not inside a git working tree;
- every repository its manifest names is inside it, and it contains no other git repository.

Before deleting a run it removes, through git, any worktree that one of its repositories registered outside the run directory, so worktrees and their branches added during a spike do not survive. When the last run is gone, the base directory goes too. `cleanup --all` carries on past an entry it refuses, reports it and exits 1. If a `create` fails halfway, the script removes the partial run itself.

## Tests

`scripts/tests/disposable-repo.test.sh` checks the location guard and the cleanup refusals. It works entirely inside a scratch directory under `$TMPDIR` with fake repositories and a fake `$HOME`, and needs only bash and git (no Squad CLI). Set `DISPOSABLE_REPO_SCRIPT` to run it against another copy of the script.

Branches such as `squad-state` live inside the disposable repositories, so deleting the run removes them. The script never changes this repository's branches or worktrees.
