#!/usr/bin/env bash
# Creates and removes disposable Squad test repositories outside this repository.
#
# Working agreement 10 (spec 2.18): live agent runs happen only in disposable
# test repositories, never in this repository's working tree. This script
# creates those repositories under the OS temp directory, records everything it
# creates in a manifest, and removes it again on cleanup.
#
# It only ever runs `git` and the Squad subcommands `init`, `health` and
# `--version`. It never starts an agent session.
#
# Usage: see `scripts/disposable-repo.sh help` or docs/dev/disposable-repos.md.

set -euo pipefail

readonly MANIFEST_NAME=".disposable-manifest"
readonly MANIFEST_MAGIC="# squad-workbench disposable run v1"
readonly BASE_MARKER=".squad-workbench-disposable"
readonly VARIANTS="copilot plain orphan two-layer linked"

log() { printf '%s\n' "$*" >&2; }
die() { printf 'disposable-repo: %s\n' "$*" >&2; exit 1; }

usage() {
  cat >&2 <<'EOF'
Usage:
  scripts/disposable-repo.sh create [VARIANT] [--base DIR]
  scripts/disposable-repo.sh list [--base DIR]
  scripts/disposable-repo.sh cleanup RUN_DIR | --all [--base DIR]
  scripts/disposable-repo.sh help

Variants (default: copilot):
  copilot    git repository + `squad init --client copilot` (local state)
  plain      git repository with no Squad
  orphan     Copilot project with `--state-backend orphan` (squad-state branch)
  two-layer  Copilot project with `--state-backend two-layer`
  linked     a team repository + a Copilot project linked to it with
             `squad init --mode remote <team>` (teamRoot in .squad/config.json)

create prints the project path on stdout (the only stdout line).
Default base: ${TMPDIR:-/tmp}/squad-workbench-disposable
Override with --base DIR or SQUAD_DISPOSABLE_BASE. The base must be outside
this repository and outside any git working tree.
EOF
}

# Physical absolute path of $1, which need not exist yet. Resolves symlinks in
# the longest existing prefix (for example /tmp -> /private/tmp on macOS).
phys_path() {
  local p=$1 rest=""
  case "$p" in /*) ;; *) p="$PWD/$p" ;; esac
  while [ ! -d "$p" ]; do
    rest="/$(basename "$p")$rest"
    p=$(dirname "$p")
  done
  printf '%s%s\n' "$(cd "$p" && pwd -P)" "$rest"
}

# True when $1 is $2 or below it. Both must be physical absolute paths.
is_within() {
  case "$1/" in "$2"/*) return 0 ;; *) return 1 ;; esac
}

# Nearest existing directory at or above $1.
existing_ancestor() {
  local p=$1
  while [ ! -d "$p" ]; do p=$(dirname "$p"); done
  printf '%s\n' "$p"
}

SCRIPT_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)

# Working trees of this repository: the checkout the script runs from and, when
# that is a linked worktree, the main checkout (which contains .claude/worktrees).
workbench_roots() {
  local top common
  top=$(git -C "$SCRIPT_DIR" rev-parse --show-toplevel 2>/dev/null) || return 0
  phys_path "$top"
  common=$(git -C "$SCRIPT_DIR" rev-parse --path-format=absolute --git-common-dir 2>/dev/null) || return 0
  if [ "$(basename "$common")" = ".git" ]; then
    phys_path "$(dirname "$common")"
  fi
}

# Refuses (exits) when $1 is inside this repository or inside any git working
# tree. Runs before anything is created, so a refused call creates nothing.
assert_safe_location() {
  local target root anc
  target=$(phys_path "$1")
  while IFS= read -r root; do
    [ -n "$root" ] || continue
    if is_within "$target" "$root"; then
      die "refusing to create anything inside this repository ($root): $target (working agreement 10)"
    fi
  done < <(workbench_roots)
  anc=$(existing_ancestor "$target")
  if git -C "$anc" rev-parse --is-inside-work-tree >/dev/null 2>&1; then
    die "refusing to create anything inside a git working tree ($(git -C "$anc" rev-parse --show-toplevel)): $target"
  fi
}

default_base() {
  printf '%s\n' "${SQUAD_DISPOSABLE_BASE:-${TMPDIR:-/tmp}/squad-workbench-disposable}"
}

# Runs an allow-listed Squad subcommand with stdin closed so nothing prompts.
squad_safe() {
  case "${1:-}" in
    init | health | --version) ;;
    *) die "internal: squad subcommand '${1:-}' is not allowed (no live sessions)" ;;
  esac
  squad "$@" </dev/null
}

require_squad2() {
  command -v squad >/dev/null 2>&1 || die "the Squad CLI is not on PATH (install @bradygaster/squad-cli 2.x)"
  local v
  v=$(squad_safe --version 2>/dev/null | tail -n 1 | tr -d '[:space:]')
  case "$v" in
    2.*) ;;
    *) die "Squad 2.x required, found '${v:-unknown}'" ;;
  esac
}

# Creates an empty git repository with one empty commit at $1.
make_git_repo() {
  local dir=$1
  git init -q -b main "$dir"
  # Repo-local settings only: a test identity when none is configured, and no
  # commit signing so a signing prompt can never block the script.
  git -C "$dir" config user.name >/dev/null 2>&1 || git -C "$dir" config user.name "Squad Disposable"
  git -C "$dir" config user.email >/dev/null 2>&1 || git -C "$dir" config user.email "disposable@example.invalid"
  git -C "$dir" config commit.gpgsign false
  git -C "$dir" commit -q --allow-empty -m "chore: initial empty commit"
}

# Removes the base directory when only our marker is left in it.
prune_base() {
  local base=$1
  if [ -f "$base/$BASE_MARKER" ] && [ -z "$(ls -A "$base" | grep -vx "$BASE_MARKER" || true)" ]; then
    rm -f "$base/$BASE_MARKER"
    rmdir "$base"
    log "Removed $base"
  fi
}

record() { printf '%s=%s\n' "$1" "$2" >>"$RUN_DIR/$MANIFEST_NAME"; }

squad_init_in() {
  local dir=$1
  shift
  log "  squad init $* (in $dir)"
  (cd "$dir" && squad_safe init "$@" >/dev/null) || die "squad init failed in $dir"
}

cmd_create() {
  local variant="copilot" base=""
  while [ $# -gt 0 ]; do
    case "$1" in
      --base) [ $# -ge 2 ] || die "--base needs a directory"; base=$2; shift 2 ;;
      -h | --help) usage; exit 0 ;;
      -*) die "unknown option: $1" ;;
      *) variant=$1; shift ;;
    esac
  done
  case " $VARIANTS " in *" $variant "*) ;; *) die "unknown variant '$variant' (one of: $VARIANTS)" ;; esac
  [ -n "$base" ] || base=$(default_base)

  assert_safe_location "$base"
  [ "$variant" = "plain" ] || require_squad2

  base=$(phys_path "$base")
  mkdir -p "$base"
  [ -e "$base/$BASE_MARKER" ] || printf 'Disposable Squad repositories. Remove with scripts/disposable-repo.sh cleanup --all\n' >"$base/$BASE_MARKER"

  RUN_DIR=$(mktemp -d "$base/$variant.XXXXXX")
  RUN_DIR=$(phys_path "$RUN_DIR")
  {
    printf '%s\n' "$MANIFEST_MAGIC"
    printf 'created=%s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    printf 'variant=%s\n' "$variant"
  } >"$RUN_DIR/$MANIFEST_NAME"

  # If anything below fails (set -e or die), remove the partial run so nothing
  # is left behind.
  CREATE_DONE=0
  trap 'if [ "$CREATE_DONE" = 0 ]; then rm -rf "$RUN_DIR"; log "creation failed; removed $RUN_DIR"; prune_base "$(dirname "$RUN_DIR")"; fi' EXIT

  local project="$RUN_DIR/project"
  log "Creating '$variant' in $RUN_DIR"
  case "$variant" in
    plain)
      make_git_repo "$project"
      ;;
    copilot)
      make_git_repo "$project"
      squad_init_in "$project" --client copilot --no-vscode-default
      ;;
    orphan | two-layer)
      make_git_repo "$project"
      squad_init_in "$project" --client copilot --state-backend "$variant" --no-vscode-default
      ;;
    linked)
      local team="$RUN_DIR/team"
      make_git_repo "$team"
      squad_init_in "$team" --client copilot --no-vscode-default
      record repo "$team"
      record team "$team"
      make_git_repo "$project"
      # Squad writes teamRoot relative to the project ("../team"). Squad 2.0
      # still creates .vscode/ in remote mode despite --no-vscode-default.
      squad_init_in "$project" --client copilot --no-vscode-default --mode remote "$team"
      ;;
  esac
  record repo "$project"
  record project "$project"
  CREATE_DONE=1

  log "Done. Inspect with: (cd \"$project\" && squad health --json)"
  log "Remove with: scripts/disposable-repo.sh cleanup \"$RUN_DIR\""
  printf '%s\n' "$project"
}

# Lists run directories (one per line) under base that carry a valid manifest.
run_dirs() {
  local base=$1 d
  [ -d "$base" ] || return 0
  for d in "$base"/*/; do
    d=${d%/}
    [ -f "$d/$MANIFEST_NAME" ] || continue
    [ "$(head -n 1 "$d/$MANIFEST_NAME")" = "$MANIFEST_MAGIC" ] || continue
    printf '%s\n' "$d"
  done
}

manifest_get() { sed -n "s/^$2=//p" "$1/$MANIFEST_NAME"; }

cmd_list() {
  local base=""
  while [ $# -gt 0 ]; do
    case "$1" in
      --base) [ $# -ge 2 ] || die "--base needs a directory"; base=$2; shift 2 ;;
      *) die "unknown argument: $1" ;;
    esac
  done
  [ -n "$base" ] || base=$(default_base)
  base=$(phys_path "$base")
  local d found=0
  while IFS= read -r d; do
    found=1
    printf '%s\t%s\t%s\n' "$(manifest_get "$d" variant)" "$(manifest_get "$d" project)" "$d"
  done < <(run_dirs "$base")
  [ "$found" = 1 ] || log "No disposable repositories under $base"
}

remove_run() {
  local run root repo wt
  run=$(phys_path "$1")
  [ -f "$run/$MANIFEST_NAME" ] && [ "$(head -n 1 "$run/$MANIFEST_NAME")" = "$MANIFEST_MAGIC" ] \
    || die "not a disposable run directory (no manifest): $run"
  while IFS= read -r root; do
    [ -n "$root" ] || continue
    is_within "$run" "$root" && die "refusing to remove anything inside this repository: $run"
  done < <(workbench_roots)

  # Worktrees a spike added outside the run directory would survive rm -rf and
  # leave dangling branches; remove them through git first.
  while IFS= read -r repo; do
    [ -d "$repo/.git" ] || continue
    while IFS= read -r wt; do
      wt=$(phys_path "$wt")
      if ! is_within "$wt" "$run"; then
        log "  removing external worktree $wt"
        git -C "$repo" worktree remove --force "$wt"
      fi
    done < <(git -C "$repo" worktree list --porcelain | sed -n 's/^worktree //p')
  done < <(manifest_get "$run" repo)

  rm -rf "$run"
  log "Removed $run"
}

cmd_cleanup() {
  local base="" all=0 target=""
  while [ $# -gt 0 ]; do
    case "$1" in
      --all) all=1; shift ;;
      --base) [ $# -ge 2 ] || die "--base needs a directory"; base=$2; shift 2 ;;
      -*) die "unknown option: $1" ;;
      *) target=$1; shift ;;
    esac
  done
  [ -n "$base" ] || base=$(default_base)
  base=$(phys_path "$base")

  if [ "$all" = 1 ]; then
    [ -z "$target" ] || die "give either RUN_DIR or --all, not both"
    local d
    while IFS= read -r d; do remove_run "$d"; done < <(run_dirs "$base")
  else
    [ -n "$target" ] || die "cleanup needs RUN_DIR or --all"
    remove_run "$target"
    base=$(dirname "$(phys_path "$target")")
  fi

  prune_base "$base"
}

main() {
  local cmd=${1:-help}
  [ $# -eq 0 ] || shift
  case "$cmd" in
    create) cmd_create "$@" ;;
    list) cmd_list "$@" ;;
    cleanup) cmd_cleanup "$@" ;;
    help | -h | --help) usage ;;
    *) usage; exit 2 ;;
  esac
}

main "$@"
