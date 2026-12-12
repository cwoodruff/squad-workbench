#!/usr/bin/env bash
# Regression tests for scripts/disposable-repo.sh (WB-006, PR #115 review).
#
# Everything happens inside one scratch directory under $TMPDIR, with fake git
# repositories and a fake $HOME. No test touches the real $HOME or this
# repository. Only the `plain` variant and hand-made run directories are used,
# so the Squad CLI is not needed.
#
# Usage: scripts/tests/disposable-repo.test.sh
#        DISPOSABLE_REPO_SCRIPT=/path/to/disposable-repo.sh scripts/tests/disposable-repo.test.sh

set -uo pipefail

HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)
SCRIPT=${DISPOSABLE_REPO_SCRIPT:-$HERE/../disposable-repo.sh}
[ -f "$SCRIPT" ] || { echo "script not found: $SCRIPT" >&2; exit 2; }

S=$(mktemp -d "${TMPDIR:-/tmp}/disposable-repo-test.XXXXXX") || exit 2
S=$(cd "$S" && pwd -P)
trap 'rm -rf "$S"' EXIT
if git -C "$S" rev-parse --is-inside-work-tree >/dev/null 2>&1; then
  echo "scratch directory $S is inside a git working tree; refusing to run" >&2
  exit 2
fi

PASS=0
FAIL=0
FAILED=()
T=""
BASE=""
OUT=""
RC=0

# Fresh directory per test, with a fake home.
setup() {
  T="$S/$1"
  mkdir -p "$T/fakehome"
  BASE="$T/base"
}

# Runs the script with a fake HOME and base. Sets RC and OUT (stdout+stderr).
dr() {
  OUT=$(HOME="${DR_HOME:-$T/fakehome}" SQUAD_DISPOSABLE_BASE="${DR_BASE:-$BASE}" bash "$SCRIPT" "$@" 2>&1)
  RC=$?
}

# Makes a fake git repository (no commits needed).
fake_repo() { mkdir -p "$1" && git init -q "$1"; }

# Makes a run directory by hand: $1 = run dir, $2 = token in the manifest.
forge_run() {
  local run=$1 token=$2
  mkdir -p "$run"
  {
    printf '# squad-workbench disposable run v1\n'
    printf 'variant=plain\n'
    printf 'token=%s\n' "$token"
  } >"$run/.disposable-manifest"
  echo keep >"$run/precious.txt"
}

# Creates a real plain run with the script. Prints the run directory.
make_plain_run() {
  dr create plain --base "$BASE"
  [ "$RC" = 0 ] || { echo "setup: create plain failed: $OUT" >&2; return 1; }
  dirname "$(printf '%s\n' "$OUT" | tail -n 1)"
}

check() {
  local name=$1
  shift
  if "$@"; then
    PASS=$((PASS + 1))
    printf 'PASS  %s\n' "$name"
    [ -z "${VERBOSE:-}" ] || printf '      last output: %s\n' "$(printf '%s' "$OUT" | tr '\n' ' ' | cut -c1-300)"
  else
    FAIL=$((FAIL + 1))
    FAILED+=("$name")
    printf 'FAIL  %s\n' "$name"
    printf '      last output: %s\n' "$(printf '%s' "$OUT" | tr '\n' ' ' | cut -c1-300)"
  fi
}

# --- R1: location guard --------------------------------------------------------

t_dotdot_base_refused() {
  setup dotdot
  fake_repo "$T/fakerepo"
  dr create plain --base "$T/nonexist/../fakerepo/x"
  [ "$RC" != 0 ] && [ ! -e "$T/fakerepo/x" ] && [ ! -e "$T/nonexist" ]
}

t_dotdot_env_base_refused() {
  setup dotdot-env
  fake_repo "$T/fakerepo"
  DR_BASE="$T/nonexist/../fakerepo/x" dr create plain
  [ "$RC" != 0 ] && [ ! -e "$T/fakerepo/x" ] && [ ! -e "$T/nonexist" ]
}

t_missing_parent_refused() {
  setup missing-parent
  dr create plain --base "$T/a/b/c"
  [ "$RC" != 0 ] && [ ! -e "$T/a" ]
}

t_base_in_git_tree_refused() {
  setup in-git-tree
  fake_repo "$T/fakerepo"
  dr create plain --base "$T/fakerepo/base"
  [ "$RC" != 0 ] && [ ! -e "$T/fakerepo/base" ]
}

t_copy_outside_repo_fails_closed() {
  setup fail-closed
  mkdir -p "$T/copy"
  cp "$SCRIPT" "$T/copy/disposable-repo.sh"
  OUT=$(HOME="$T/fakehome" SQUAD_DISPOSABLE_BASE="$BASE" bash "$T/copy/disposable-repo.sh" create plain 2>&1)
  RC=$?
  [ "$RC" != 0 ] && [ ! -e "$BASE" ]
}

# --- R2: cleanup confused deputy ---------------------------------------------

t_forged_manifest_outside_base_refused() {
  setup forged-outside
  make_plain_run >/dev/null || return 1
  mkdir -p "$T/victim"
  printf '# squad-workbench disposable run v1\n' >"$T/victim/.disposable-manifest"
  echo keep >"$T/victim/precious.txt"
  dr cleanup "$T/victim"
  [ "$RC" != 0 ] && [ -f "$T/victim/precious.txt" ]
}

t_symlink_in_base_not_followed_all() {
  setup symlink-all
  local real
  real=$(make_plain_run) || return 1
  forge_run "$T/target" 0123456789abcdef
  ln -s "$T/target" "$BASE/plain.0123456789abcdef"
  dr cleanup --all
  [ "$RC" != 0 ] && [ -f "$T/target/precious.txt" ] && [ -L "$BASE/plain.0123456789abcdef" ] \
    && [ ! -e "$real" ]
}

t_symlink_run_not_followed_single() {
  setup symlink-single
  make_plain_run >/dev/null || return 1
  forge_run "$T/target" 0123456789abcdef
  ln -s "$T/target" "$BASE/plain.0123456789abcdef"
  dr cleanup "$BASE/plain.0123456789abcdef"
  [ "$RC" != 0 ] && [ -f "$T/target/precious.txt" ]
}

t_run_containing_home_refused() {
  setup contains-home
  local run
  run=$(make_plain_run) || return 1
  mkdir -p "$run/home"
  echo keep >"$run/home/precious.txt"
  DR_HOME="$run/home" dr cleanup "$run"
  [ "$RC" != 0 ] && [ -f "$run/home/precious.txt" ]
}

t_run_equal_to_home_refused() {
  setup equals-home
  local run
  run=$(make_plain_run) || return 1
  DR_HOME="$run" dr cleanup "$run"
  [ "$RC" != 0 ] && [ -d "$run/project" ]
}

t_run_containing_foreign_repo_refused() {
  setup foreign-repo
  local run
  run=$(make_plain_run) || return 1
  fake_repo "$run/stolen"
  echo keep >"$run/stolen/precious.txt"
  dr cleanup "$run"
  [ "$RC" != 0 ] && [ -f "$run/stolen/precious.txt" ]
}

t_manifest_repo_outside_run_refused() {
  setup repo-outside
  local run
  run=$(make_plain_run) || return 1
  fake_repo "$T/outside"
  printf 'repo=%s\n' "$T/outside" >>"$run/.disposable-manifest"
  dr cleanup "$run"
  [ "$RC" != 0 ] && [ -d "$T/outside/.git" ] && [ -d "$run/project" ]
}

t_token_mismatch_refused() {
  setup token-mismatch
  make_plain_run >/dev/null || return 1
  forge_run "$BASE/plain.0123456789abcdef" fedcba9876543210
  dr cleanup "$BASE/plain.0123456789abcdef"
  [ "$RC" != 0 ] && [ -f "$BASE/plain.0123456789abcdef/precious.txt" ]
}

t_base_without_marker_refused() {
  setup no-marker
  mkdir -p "$T/nomark"
  forge_run "$T/nomark/plain.0123456789abcdef" 0123456789abcdef
  dr cleanup --all --base "$T/nomark"
  [ "$RC" != 0 ] && [ -f "$T/nomark/plain.0123456789abcdef/precious.txt" ]
}

# --- Behaviour that must keep working ----------------------------------------

t_create_list_cleanup_roundtrip() {
  setup roundtrip
  local run1 run2
  run1=$(make_plain_run) || return 1
  run2=$(make_plain_run) || return 1
  dr list
  [ "$RC" = 0 ] && printf '%s' "$OUT" | grep -qF "$run1" && printf '%s' "$OUT" | grep -qF "$run2" || return 1
  dr cleanup "$run1"
  [ "$RC" = 0 ] && [ ! -e "$run1" ] && [ -d "$run2" ] || return 1
  dr cleanup --all
  [ "$RC" = 0 ] && [ ! -e "$BASE" ]
}

t_help_shows_resolved_default_base() {
  setup help
  dr help
  printf '%s' "$OUT" | grep -qF "Default base: $BASE"
}

for t in \
  t_dotdot_base_refused \
  t_dotdot_env_base_refused \
  t_missing_parent_refused \
  t_base_in_git_tree_refused \
  t_copy_outside_repo_fails_closed \
  t_forged_manifest_outside_base_refused \
  t_symlink_in_base_not_followed_all \
  t_symlink_run_not_followed_single \
  t_run_containing_home_refused \
  t_run_equal_to_home_refused \
  t_run_containing_foreign_repo_refused \
  t_manifest_repo_outside_run_refused \
  t_token_mismatch_refused \
  t_base_without_marker_refused \
  t_create_list_cleanup_roundtrip \
  t_help_shows_resolved_default_base; do
  check "${t#t_}" "$t"
done

printf '\n%d passed, %d failed\n' "$PASS" "$FAIL"
[ "$FAIL" = 0 ]
