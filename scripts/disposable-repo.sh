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
# Requires bash 3.2 or later and git 2.31 or later (rev-parse --path-format).
#
# Usage: see `scripts/disposable-repo.sh help` or docs/dev/disposable-repos.md.

set -euo pipefail

readonly MANIFEST_NAME=".disposable-manifest"
readonly MANIFEST_MAGIC="# squad-workbench disposable run v1"
readonly BASE_MARKER=".squad-workbench-disposable"
readonly VARIANTS="copilot plain orphan two-layer linked"
# A run directory is named <variant>.<token>; the token is also in its manifest.
readonly RUN_NAME_RE='^(copilot|plain|orphan|two-layer|linked)\.([0-9a-f]{16})$'

log() { printf '%s\n' "$*" >&2; }
die() { printf 'disposable-repo: %s\n' "$*" >&2; exit 1; }

default_base() {
  printf '%s\n' "${SQUAD_DISPOSABLE_BASE:-${TMPDIR:-/tmp}/squad-workbench-disposable}"
}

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
Override the base with --base DIR or SQUAD_DISPOSABLE_BASE. The base must be
outside this repository and outside any git working tree, and its parent
directory must already exist. cleanup only removes run directories directly
under the base, so pass the same --base to cleanup that you passed to create.
EOF
  printf 'Default base: %s\n' "$(default_base)" >&2
}

# Physical absolute path of $1, which need not exist yet. Resolves symlinks and
# "." / ".." in the longest existing prefix (for example /tmp -> /private/tmp on
# macOS). Fails when the part that does not exist yet contains "." or "..":
# mkdir would resolve those after the location checks had looked at the path.
phys_path() {
  local p=$1 rest="" name
  case "$p" in /*) ;; *) p="$PWD/$p" ;; esac
  while [ ! -d "$p" ]; do
    name=$(basename "$p")
    case "$name" in . | ..) return 1 ;; esac
    rest="/$name$rest"
    p=$(dirname "$p")
  done
  p=$(cd "$p" && pwd -P) || return 1
  if [ "$p" = "/" ] && [ -n "$rest" ]; then
    printf '%s\n' "$rest"
  else
    printf '%s%s\n' "$p" "$rest"
  fi
}

# True when $1 is $2 or below it. Both must be physical absolute paths.
is_within() {
  [ "$2" = "/" ] && return 0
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
# Fails when they cannot be determined; callers then refuse (fail closed).
workbench_roots() {
  local top common
  top=$(git -C "$SCRIPT_DIR" rev-parse --show-toplevel 2>/dev/null) || return 1
  [ -n "$top" ] || return 1
  phys_path "$top" || return 1
  common=$(git -C "$SCRIPT_DIR" rev-parse --path-format=absolute --git-common-dir 2>/dev/null) || return 1
  case "$common" in /*) ;; *) return 1 ;; esac
  if [ "$(basename "$common")" = ".git" ]; then
    phys_path "$(dirname "$common")" || return 1
  fi
}

# Physical path of $HOME, or nothing when HOME is unset or empty.
home_phys() {
  [ -n "${HOME:-}" ] || return 0
  phys_path "$HOME" 2>/dev/null || printf '%s\n' "$HOME"
}

# Prints the reason and returns 1 when $1 (physical) is /, is or contains
# $HOME, or is inside or contains this repository.
check_not_dangerous() {
  local target=$1 roots root home
  [ "$target" != "/" ] || { printf 'refusing to use /\n'; return 1; }
  roots=$(workbench_roots) || {
    printf 'cannot determine this repository'"'"'s root (git 2.31 or later is required); refusing\n'
    return 1
  }
  while IFS= read -r root; do
    [ -n "$root" ] || continue
    if is_within "$target" "$root"; then
      printf 'refusing to use anything inside this repository (%s): %s (working agreement 10)\n' "$root" "$target"
      return 1
    fi
    if is_within "$root" "$target"; then
      printf 'refusing to use a directory that contains this repository (%s): %s\n' "$root" "$target"
      return 1
    fi
  done <<<"$roots"
  home=$(home_phys)
  if [ -n "$home" ] && is_within "$home" "$target"; then
    printf 'refusing to use a directory that is or contains $HOME (%s): %s\n' "$home" "$target"
    return 1
  fi
}

# Checks a directory the script will create in or delete ($1, physical). Prints
# the reason and returns 1 when check_not_dangerous fails or $1 is inside any
# git working tree.
check_location() {
  local target=$1 anc top
  check_not_dangerous "$target" || return 1
  anc=$(existing_ancestor "$target")
  if git -C "$anc" rev-parse --is-inside-work-tree >/dev/null 2>&1; then
    top=$(git -C "$anc" rev-parse --show-toplevel 2>/dev/null || printf '?')
    printf 'refusing to use anything inside a git working tree (%s): %s\n' "$top" "$target"
    return 1
  fi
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

# 16 random hex characters.
random_token() {
  local t
  t=$(od -An -N8 -tx1 /dev/urandom | tr -d ' \n')
  [[ "$t" =~ ^[0-9a-f]{16}$ ]] || die "could not read /dev/urandom"
  printf '%s\n' "$t"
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

# True when $1 (a base directory) carries our marker as a regular file.
has_base_marker() {
  [ -f "$1/$BASE_MARKER" ] && [ ! -L "$1/$BASE_MARKER" ]
}

# Removes the base directory when only our marker is left in it.
prune_base() {
  local base=$1
  if has_base_marker "$base" && [ -z "$(ls -A "$base" | grep -vx "$BASE_MARKER" || true)" ]; then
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

# Resolves, checks and (if needed) creates the base directory. Sets BASE.
# Creates at most one directory (the base itself), and only after the checks;
# then resolves it again and repeats the checks before anything is written.
prepare_base() {
  local given=$1 base parent real reason created=0
  base=$(phys_path "$given") \
    || die "the part of the base path that does not exist yet may not contain '.' or '..': $given"
  reason=$(check_location "$base") || die "$reason"
  parent=$(dirname "$base")
  [ -d "$parent" ] || die "the parent of the base directory must exist (create it yourself first): $parent"
  if [ -L "$base" ]; then
    die "the base directory may not be a symlink: $base"
  elif [ -d "$base" ]; then
    if ! has_base_marker "$base" && [ -n "$(ls -A "$base")" ]; then
      die "refusing to use a non-empty directory without the $BASE_MARKER marker as the base: $base"
    fi
  else
    mkdir "$base" || die "could not create the base directory: $base"
    created=1
  fi
  real=$(cd "$base" && pwd -P) || real=""
  if [ "$real" != "$base" ]; then
    [ "$created" = 0 ] || rmdir "$base" 2>/dev/null || true
    die "the base directory resolved to a different path after it was created ($real): $base"
  fi
  if ! reason=$(check_location "$real"); then
    [ "$created" = 0 ] || rmdir "$base" 2>/dev/null || true
    die "$reason"
  fi
  [ ! -L "$real/$BASE_MARKER" ] || die "the base marker may not be a symlink: $real/$BASE_MARKER"
  [ -e "$real/$BASE_MARKER" ] \
    || printf 'Disposable Squad repositories. Remove with scripts/disposable-repo.sh cleanup --all\n' >"$real/$BASE_MARKER"
  BASE=$real
}

cmd_create() {
  local variant="copilot" base="" token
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

  [ "$variant" = "plain" ] || require_squad2
  prepare_base "$base"
  base=$BASE

  token=$(random_token)
  RUN_DIR="$base/$variant.$token"
  # If anything below fails (set -e or die), remove the partial run so nothing
  # is left behind.
  CREATE_DONE=0
  mkdir "$RUN_DIR" || { prune_base "$base"; die "could not create $RUN_DIR"; }
  trap 'if [ "$CREATE_DONE" = 0 ]; then rm -rf "$RUN_DIR"; log "creation failed; removed $RUN_DIR"; prune_base "$(dirname "$RUN_DIR")"; fi' EXIT
  {
    printf '%s\n' "$MANIFEST_MAGIC"
    printf 'created=%s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)"
    printf 'variant=%s\n' "$variant"
    printf 'token=%s\n' "$token"
  } >"$RUN_DIR/$MANIFEST_NAME"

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
  log "Remove with: scripts/disposable-repo.sh cleanup --base \"$base\" \"$RUN_DIR\""
  printf '%s\n' "$project"
}

manifest_get() { sed -n "s/^$2=//p" "$1/$MANIFEST_NAME"; }

# Resolves and checks the base for list and cleanup. Sets BASE. Refuses a base
# that lacks the marker, so a directory is never treated as a base by accident.
existing_base() {
  local given=$1 base reason
  base=$(phys_path "$given") || die "invalid base path: $given"
  [ -d "$base" ] || { BASE=""; return 0; }
  [ ! -L "$base" ] || die "the base directory may not be a symlink: $base"
  has_base_marker "$base" || die "not a disposable base directory (no $BASE_MARKER marker): $base"
  reason=$(check_location "$base") || die "$reason"
  BASE=$base
}

# Validates $1 as a run directory directly under base $2 and prints its
# physical path. Never follows a symlink. Exits (die) when it is not a run.
validated_run() {
  local given=$1 base=$2 parent name run variant token m
  while [ "${given%/}" != "$given" ] && [ "$given" != "/" ]; do given=${given%/}; done
  [ ! -L "$given" ] || die "refusing to follow a symlink: $given"
  [ -d "$given" ] || die "not a directory: $given"
  parent=$(cd "$(dirname "$given")" && pwd -P) || die "cannot resolve $given"
  name=$(basename "$given")
  run="$parent/$name"
  [ "$parent" = "$base" ] || die "not a run directory directly under the base $base: $run"
  [[ "$name" =~ $RUN_NAME_RE ]] || die "not a disposable run directory name (<variant>.<token>): $run"
  variant=${BASH_REMATCH[1]}
  token=${BASH_REMATCH[2]}
  m="$run/$MANIFEST_NAME"
  [ -f "$m" ] && [ ! -L "$m" ] && [ "$(head -n 1 "$m")" = "$MANIFEST_MAGIC" ] \
    || die "not a disposable run directory (no valid manifest): $run"
  [ "$(manifest_get "$run" token)" = "$token" ] \
    || die "manifest token does not match the run directory name: $run"
  [ "$(manifest_get "$run" variant)" = "$variant" ] \
    || die "manifest variant does not match the run directory name: $run"
  printf '%s\n' "$run"
}

# Removes one run. Every failure exits through die, never through set -e, so
# callers can run this in a subshell and carry on (set -e is off there).
remove_run() {
  local run base=$2 reason repo rp g top common r ok wt
  run=$(validated_run "$1" "$base") || exit 1
  reason=$(check_location "$run") || die "$reason"

  # Repositories the manifest names must be inside the run.
  local repos=()
  while IFS= read -r repo; do
    [ -n "$repo" ] || continue
    rp=$(phys_path "$repo") || die "invalid repo path in the manifest of $run: $repo"
    if [ "$rp" = "$run" ] || ! is_within "$rp" "$run"; then
      die "refusing: the manifest of $run names a repository outside the run: $repo"
    fi
    repos+=("$rp")
  done < <(manifest_get "$run" repo)

  # The run may contain no git repository other than the ones it created
  # (and linked worktrees of them).
  while IFS= read -r g; do
    [ -n "$g" ] || continue
    top=$(dirname "$g")
    ok=0
    for r in ${repos[@]+"${repos[@]}"}; do [ "$top" = "$r" ] && ok=1; done
    if [ "$ok" = 0 ] && [ -f "$g" ] && [ ! -L "$g" ]; then
      common=$(git -C "$top" rev-parse --path-format=absolute --git-common-dir 2>/dev/null) || common=""
      if [ -n "$common" ] && common=$(phys_path "$common"); then
        for r in ${repos[@]+"${repos[@]}"}; do [ "$common" = "$r/.git" ] && ok=1; done
      fi
    fi
    [ "$ok" = 1 ] || die "refusing: $run contains a git repository it did not create: $top"
  done < <(find "$run" -name .git -prune -print)

  # Worktrees a spike added outside the run directory would survive rm -rf and
  # leave dangling branches; remove them through git first.
  for repo in ${repos[@]+"${repos[@]}"}; do
    [ -d "$repo/.git" ] && [ ! -L "$repo/.git" ] || continue
    while IFS= read -r wt; do
      [ -n "$wt" ] || continue
      wt=$(phys_path "$wt") || die "invalid worktree path registered in $repo"
      if ! is_within "$wt" "$run"; then
        reason=$(check_not_dangerous "$wt") || die "refusing to remove external worktree: $reason"
        log "  removing external worktree $wt"
        git -C "$repo" worktree remove --force "$wt" || die "could not remove worktree $wt"
      fi
    done < <(git -C "$repo" worktree list --porcelain | sed -n 's/^worktree //p')
  done

  rm -rf "$run" || die "could not remove $run"
  log "Removed $run"
}

cmd_list() {
  local base=""
  while [ $# -gt 0 ]; do
    case "$1" in
      --base) [ $# -ge 2 ] || die "--base needs a directory"; base=$2; shift 2 ;;
      *) die "unknown argument: $1" ;;
    esac
  done
  [ -n "$base" ] || base=$(default_base)
  existing_base "$base"
  [ -n "$BASE" ] || { log "No disposable repositories under $base"; return 0; }
  base=$BASE
  local d run found=0
  for d in "$base"/*; do
    [ -e "$d" ] || [ -L "$d" ] || continue
    run=$( (validated_run "$d" "$base") 2>/dev/null) || continue
    found=1
    printf '%s\t%s\t%s\n' "$(manifest_get "$run" variant)" "$(manifest_get "$run" project)" "$run"
  done
  [ "$found" = 1 ] || log "No disposable repositories under $base"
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
  existing_base "$base"
  [ -n "$BASE" ] || die "no disposable base directory at $base"
  base=$BASE

  if [ "$all" = 1 ]; then
    [ -z "$target" ] || die "give either RUN_DIR or --all, not both"
    local d failed=0
    for d in "$base"/*; do
      [ -e "$d" ] || [ -L "$d" ] || continue
      if ! (remove_run "$d" "$base"); then failed=$((failed + 1)); fi
    done
    prune_base "$base"
    [ "$failed" = 0 ] || die "$failed entr$([ "$failed" = 1 ] && echo y || echo ies) under $base could not be removed (see above)"
  else
    [ -n "$target" ] || die "cleanup needs RUN_DIR or --all"
    remove_run "$target" "$base"
    prune_base "$base"
  fi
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
