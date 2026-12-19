#!/usr/bin/env bash
# Checks the specification, the GitHub issues and the ADRs for drift (#209).
#
# Three checks, each printed as its own section:
#
#   1. Links: every relative link and every link into this repository's
#      blob/main tree in the specification and in docs/adr/*.md points at a
#      file that exists, and every #anchor in it matches a heading (GitHub
#      slug rules) or an explicit <a id> / <a name> in the target file.
#   2. Counts: the section 3.3 table matches the Part 4 blocks per milestone
#      (issues, human-owned, conditional), and each block's "Milestone" line
#      matches the milestone section it sits in. With GitHub: the issues in
#      each GitHub milestone are exactly the Part 4 blocks of that milestone,
#      compared by issue number, with no exclusions (section 1.9).
#   3. Issues (GitHub only): each Part 4 block is rebuilt as an issue under
#      the section 1.7 and 1.8 rules (title, milestone, labels, body from
#      "Context" plus the footer, with WB-nnn replaced by "#n (WB-nnn)" in
#      the Depends on, Related and Blocks lines) and compared with the live
#      issue. The issue must carry the block's labels plus `squad` (and
#      `human` for owner role human), and no type:, priority:, release:,
#      conditional or human label the block does not give it. A ticked
#      checkbox counts as unticked. Body drift is shown as a unified diff,
#      spec first, issue second.
#
# WB-nnn is issue #nnn unless the block has an "Issue: #n" line.
#
# It only reads: git, the files in this repository, and `gh issue list`. It
# never edits an issue or a file. Requires bash 3.2 or later, a POSIX awk
# (BSD awk, gawk, or mawk 1.3.4 as on Ubuntu 22.04: no regex intervals), diff, and
# for the GitHub checks the GitHub CLI signed in with read access.
#
# Usage: scripts/spec-check.sh [--offline] [--repo OWNER/REPO] [--no-diff]
#   --offline   skip everything that needs GitHub (checks 1 and 2 local part)
#   --repo      repository to compare with (default: gh's choice for this clone)
#   --no-diff   list drifting issues without printing their diffs
#
# Exit status: 0 no drift, 1 drift found, 2 could not run.
# Env: SPEC_CHECK_GH  GitHub CLI to run (default gh; the tests use a fake)

set -uo pipefail

REPO_ROOT=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd -P)
SPEC_REL="docs/spec/squad-workbench-spec.md"
ADR_REL="docs/adr"
GH=${SPEC_CHECK_GH:-gh}

OFFLINE=0
SHOW_DIFF=1
GH_REPO=""

die() { printf 'spec-check: %s\n' "$*" >&2; exit 2; }

usage() {
  cat >&2 <<'EOF'
Usage: scripts/spec-check.sh [--offline] [--repo OWNER/REPO] [--no-diff]
  --offline   skip everything that needs GitHub
  --repo      repository to compare with (default: gh's choice for this clone)
  --no-diff   list drifting issues without printing their diffs
Exit status: 0 no drift, 1 drift found, 2 could not run.
EOF
}

while [ $# -gt 0 ]; do
  case $1 in
    --offline) OFFLINE=1 ;;
    --no-diff) SHOW_DIFF=0 ;;
    --repo) [ $# -ge 2 ] || die "--repo needs OWNER/REPO"; GH_REPO=$2; shift ;;
    --repo=*) GH_REPO=${1#--repo=} ;;
    -h|--help|help) usage; exit 0 ;;
    *) usage; die "unknown argument: $1" ;;
  esac
  shift
done

cd "$REPO_ROOT" || die "cannot enter $REPO_ROOT"
[ -f "$SPEC_REL" ] || die "specification not found: $SPEC_REL"
[ -d "$ADR_REL" ] || die "ADR directory not found: $ADR_REL"

WORK=$(mktemp -d "${TMPDIR:-/tmp}/spec-check.XXXXXX") || die "cannot create a scratch directory"
trap 'rm -rf "$WORK"' EXIT
mkdir -p "$WORK/expected" "$WORK/live"

# Spec text, issue titles and issue bodies are printed, and an issue can be
# written by anyone. clean replaces control characters other than tab and
# newline with "?", so an escape sequence in them cannot rewrite the terminal.
clean() { LC_ALL=C tr '\000-\010\013-\037\177' '?'; }

DRIFT=0
ok()    { printf '  [ok]      %s\n' "$1"; }
drift() { printf '  [drift]   %s\n' "$1" | clean; DRIFT=$((DRIFT + 1)); }
skip()  { printf '  [skipped] %s\n' "$1"; }

# Owner/repo of this repository's GitHub URLs, from --repo or the origin remote.
repo_slug() {
  if [ -n "$GH_REPO" ]; then printf '%s\n' "$GH_REPO"; return; fi
  git remote get-url origin 2>/dev/null |
    sed -E -n 's#^(https://github\.com/|git@github\.com:|ssh://git@github\.com/)([^/]+/[^/]+)$#\2#p' |
    sed 's/\.git$//'
}
SLUG=$(repo_slug)

head_ref=$(git rev-parse --short HEAD 2>/dev/null || echo unknown)
printf 'spec-check at %s (%s)\n' "$head_ref" "${GH_REPO:-${SLUG:-local only}}"

# ---------------------------------------------------------------------------
# 1. Links
# ---------------------------------------------------------------------------
printf '\nLinks in the specification and the ADRs\n'

# Link text is untrusted input: a spec-change PR can put anything in a link
# target. So the link check runs in three steps, and no step hands a link to a
# shell or opens a path that has not been checked first.
#   a. awk reads the links and resolves each to a path relative to the
#      repository root (links.tsv). A path that leaves the repository, or a
#      target with a control character, is reported, never looked up.
#   b. bash looks up each distinct path with `test` on a quoted variable
#      (paths.tsv: f regular file, o exists but is not a regular file, n none).
#   c. awk reports missing files and reads headings only from regular files.
# links.tsv: L file line target path fragment | X (external) | E file line target reason
awk -v slug="$SLUG" '
# Normalize a relative path: drop "." segments and resolve "..". A ".." that
# would climb above the repository root is kept, so the caller can refuse it.
function normpath(p,   n, parts, out, i, k) {
  n = split(p, parts, "/"); k = 0
  for (i = 1; i <= n; i++) {
    if (parts[i] == "" || parts[i] == ".") continue
    if (parts[i] == "..") { if (k > 0 && out[k] != "..") k--; else out[++k] = ".."; continue }
    out[++k] = parts[i]
  }
  p = ""
  for (i = 1; i <= k; i++) p = p (i > 1 ? "/" : "") out[i]
  return p
}

function dirname(p) { if (p !~ /\//) return ""; sub(/\/[^\/]*$/, "", p); return p }

# Control characters (a tab, say) would break the record, so show them as "?".
function shown(s) { gsub(/[[:cntrl:]]/, "?", s); return s }

FNR == 1 { fence = 0 }
{
  sub(/\r$/, "")
  if ($0 ~ /^ ? ? ?(```|~~~)/) { fence = !fence; next }
  if (fence) next
  line = $0
  gsub(/`[^`]*`/, "", line)            # links inside code spans are not links
  while (match(line, /\]\([^) ]+( "[^"]*")?\)/)) {
    target = substr(line, RSTART + 2, RLENGTH - 3)
    line = substr(line, RSTART + RLENGTH)
    sub(/ ".*$/, "", target)
    if (target ~ /[[:cntrl:]]/) { printf "E\t%s\t%d\t%s\t%s\n", FILENAME, FNR, shown(target), "control character in the link target"; continue }
    path = target; frag = ""
    if (index(target, "#")) { path = substr(target, 1, index(target, "#") - 1); frag = substr(target, index(target, "#") + 1) }
    if (path ~ /^(https?:|mailto:)/) {
      prefix = "https://github.com/" slug "/blob/main/"
      if (slug == "" || index(path, prefix) != 1) { print "X"; continue }
      resolved = normpath(substr(path, length(prefix) + 1))
    } else if (path == "") {
      resolved = FILENAME
    } else {
      resolved = normpath((dirname(FILENAME) == "" ? "" : dirname(FILENAME) "/") path)
    }
    if (resolved == ".." || resolved ~ /^\.\.\//) { printf "E\t%s\t%d\t%s\t%s\n", FILENAME, FNR, target, "outside the repository: " resolved; continue }
    if (resolved == "") resolved = "."
    printf "L\t%s\t%d\t%s\t%s\t%s\n", FILENAME, FNR, target, resolved, frag
  }
}
' "$SPEC_REL" "$ADR_REL"/*.md > "$WORK/links.tsv" || die "could not read the links in the specification and the ADRs"

# Every path here is relative to the repository root (the current directory),
# inside it, and free of tabs and newlines. "./" keeps a leading "-" from
# reading as an option.
awk -F'\t' '$1 == "L" { print $5 }' "$WORK/links.tsv" | LC_ALL=C sort -u |
  while IFS= read -r p; do
    if [ -f "./$p" ]; then k=f; elif [ -e "./$p" ]; then k=o; else k=n; fi
    printf '%s\t%s\n' "$k" "$p"
  done > "$WORK/paths.tsv"

awk -F'\t' '
function trim(s) { sub(/^[ \t]+/, "", s); sub(/[ \t]+$/, "", s); return s }

# GitHub heading slug: rendered text, lower case, ASCII letters, digits,
# spaces, "-" and "_" kept, everything else dropped, spaces become "-".
function ghslug(t,   s) {
  gsub(/`/, "", t)
  while (match(t, /\[[^]]*\]\([^)]*\)/)) {
    s = substr(t, RSTART, RLENGTH); sub(/^\[/, "", s); sub(/\]\(.*$/, "", s)
    t = substr(t, 1, RSTART - 1) s substr(t, RSTART + RLENGTH)
  }
  gsub(/\*/, "", t)
  t = tolower(t)
  gsub(/[^a-z0-9 _-]/, "", t)
  gsub(/ /, "-", t)
  return t
}

# Load the anchors of a markdown file into ANCH[file SUBSEP anchor]. Only
# called for a path that step b found to be a regular file in the repository.
function load_anchors(file,   line, fence, t, s, n, seen) {
  if (file in LOADED) return
  LOADED[file] = 1
  fence = 0
  while ((getline line < file) > 0) {
    sub(/\r$/, "", line)
    if (line ~ /^ ? ? ?(```|~~~)/) { fence = !fence; continue }
    if (fence) continue
    while (match(line, /<a (id|name)="[^"]+"/)) {
      s = substr(line, RSTART, RLENGTH); sub(/^<a (id|name)="/, "", s); sub(/"$/, "", s)
      ANCH[file SUBSEP s] = 1
      line = substr(line, RSTART + RLENGTH)
    }
    if (line !~ /^##?#?#?#?#? /) continue
    t = line; sub(/^#+ +/, "", t); sub(/ +#+ *$/, "", t)
    s = ghslug(trim(t))
    n = seen[s]++
    ANCH[file SUBSEP (n ? s "-" n : s)] = 1
  }
  close(file)
}

function report(file, lineno, target, why) {
  printf "  [drift]   %s:%d: %s (%s)\n", file, lineno, target, why
  bad++
}

FILENAME == ARGV[1] { kind[$2] = $1; next }
$1 == "X" { total++; external++; next }
$1 == "E" { total++; report($2, $3, $4, $5); next }
$1 == "L" {
  total++
  file = $2; lineno = $3; target = $4; resolved = $5; frag = $6
  if (kind[resolved] == "n") { report(file, lineno, target, "no such file: " resolved); next }
  if (frag == "" || resolved !~ /\.md$/) { checked++; next }
  if (kind[resolved] == "f") load_anchors(resolved)
  if (!((resolved SUBSEP frag) in ANCH)) { report(file, lineno, target, "no heading with anchor #" frag " in " resolved); next }
  checked++; anchors++
}
END {
  printf "  %d links read: %d resolved (%d with an anchor), %d broken, %d external not checked\n", total, checked, anchors, bad, external
  exit bad > 0
}
' "$WORK/paths.tsv" "$WORK/links.tsv" | clean
[ $? -eq 0 ] && ok "every repository link and anchor resolves" || DRIFT=$((DRIFT + 1))

# ---------------------------------------------------------------------------
# Parse Part 4 and section 3.3
# ---------------------------------------------------------------------------
# blocks.tsv: id, issue, section milestone, block milestone, title, owner, conditional, labels
# table.tsv:  milestone, issues, human, conditional (the Total row is "Total")
# expected/<issue>.body: the issue body rebuilt under sections 1.7 and 1.8
awk -v spec="$SPEC_REL" -v out="$WORK" '
function trim(s) { sub(/^[ \t]+/, "", s); sub(/[ \t]+$/, "", s); return s }

function close_block(   i) {
  if (cur == "") return
  # trailing blank lines are not part of the copied text
  while (nbody[cur] > 0 && body[cur, nbody[cur]] ~ /^[ \t]*$/) nbody[cur]--
  cur = ""
}

# "#n (WB-nnn)" for every WB id in s, rest of the text kept.
function link_ids(s,   r, id) {
  r = ""
  while (match(s, /WB-[0-9]+[a-z]?/)) {
    id = substr(s, RSTART, RLENGTH)
    r = r substr(s, 1, RSTART - 1) ((id in num) ? "#" num[id] " (" id ")" : "#? (" id ")")
    s = substr(s, RSTART + RLENGTH)
  }
  return r s
}

{ sub(/\r$/, "") }

/^## 3\.3 / { in33 = 1; next }
in33 && /^## / { in33 = 0 }
in33 && /^\|/ && $0 !~ /^\|[- |]+\|$/ {
  n = split($0, c, "|")
  m = trim(c[2])
  if (m == "Milestone") next
  printf "%s\t%s\t%s\t%s\n", m, trim(c[4]), trim(c[5]), trim(c[6]) > (out "/table.tsv")
  next
}

/^# Part 4\./ { in4 = 1; next }
/^# Part 5\./ { close_block(); in4 = 0; next }
!in4 { next }

/^ ? ? ?(```|~~~)/ { fence = !fence }
!fence && /^## Milestone / { close_block(); section = substr($0, 14); next }
!fence && /^### \[WB-[0-9]+[a-z]?\] / {
  close_block()
  cur = $0; sub(/^### \[/, "", cur); sub(/\].*$/, "", cur)
  t = $0; sub(/^### \[[^]]*\] /, "", t)
  order[++nblocks] = cur
  title[cur] = t; sect[cur] = section; inbody[cur] = 0; nbody[cur] = 0
  next
}
!fence && (/^##?#? / || /^---[ \t]*$/) { close_block(); next }
cur == "" { next }

!inbody[cur] && /^\*\*Context\*\*/ { inbody[cur] = 1 }
inbody[cur] { body[cur, ++nbody[cur]] = $0; next }
/^- [A-Za-z ]+: / {
  k = $0; sub(/^- /, "", k); v = k; sub(/:.*$/, "", k); sub(/^[^:]*: /, "", v)
  meta[cur, k] = v
}

END {
  close_block()
  for (i = 1; i <= nblocks; i++) {
    id = order[i]
    if ((id, "Issue") in meta && match(meta[id, "Issue"], /#[0-9]+/)) num[id] = substr(meta[id, "Issue"], RSTART + 1, RLENGTH - 1)
    else if (id ~ /^WB-[0-9]+$/) { n = substr(id, 4); num[id] = n + 0 }
  }
  for (i = 1; i <= nblocks; i++) {
    id = order[i]
    labels = meta[id, "Labels"]; gsub(/`/, "", labels); gsub(/, */, ",", labels)
    cond = ("," labels ",") ~ /,conditional,/ ? 1 : 0
    printf "%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n", id, ((id in num) ? num[id] : "?"), sect[id], meta[id, "Milestone"], title[id], meta[id, "Owner role"], cond, labels > (out "/blocks.tsv")
    if (!(id in num)) continue
    f = out "/expected/" num[id] ".body"
    for (j = 1; j <= nbody[id]; j++) print body[id, j] > f
    print "" > f
    print "---" > f
    print "Specification: " spec ", issue " id > f
    print "Spec references: " meta[id, "Spec refs"] > f
    print "Owner role: " meta[id, "Owner role"] > f
    if ((id, "Reviewer") in meta) print "Reviewer: " meta[id, "Reviewer"] > f
    dep = ((id, "Depends on") in meta) ? meta[id, "Depends on"] : "none"
    print "Depends on: " link_ids(dep) > f
    if ((id, "Related") in meta) print "Related: " link_ids(meta[id, "Related"]) > f
    if ((id, "Blocks") in meta) print "Blocks: " link_ids(meta[id, "Blocks"]) > f
    print "Definition of done: specification section 2.19" > f
    close(f)
  }
}
' "$SPEC_REL" || die "could not parse $SPEC_REL"

[ -s "$WORK/blocks.tsv" ] || die "no Part 4 issue blocks found in $SPEC_REL"
[ -s "$WORK/table.tsv" ] || die "no section 3.3 table found in $SPEC_REL"

# ---------------------------------------------------------------------------
# 2. Counts
# ---------------------------------------------------------------------------
printf '\nSection 3.3 counts against the Part 4 blocks\n'

awk -F'\t' '
FNR == NR { tm[++nt] = $1; ti[$1] = $2; th[$1] = $3; tc[$1] = $4; next }
{
  if ($2 == "?") { printf "  [drift]   %s has a suffix and no \"Issue: #n\" line, so it maps to no issue\n", $1; bad++ }
  if ($3 != $4) { printf "  [drift]   %s sits under \"%s\" but its Milestone line says \"%s\"\n", $1, $3, $4; bad++ }
  n[$3]++; h[$3] += ($6 == "human"); c[$3] += $7
  if (!($3 in seen)) { seen[$3] = 1; order[++ns] = $3 }
  N++; H += ($6 == "human"); C += $7
}
END {
  for (i = 1; i <= ns; i++) {
    m = order[i]
    if (!(m in ti)) { printf "  [drift]   %s: %d blocks, but section 3.3 has no row for it\n", m, n[m]; bad++; continue }
    if (ti[m] != n[m] || th[m] != h[m] || tc[m] != c[m]) {
      printf "  [drift]   %s: section 3.3 says %s/%s/%s, Part 4 has %d/%d/%d (issues/human/conditional)\n", m, ti[m], th[m], tc[m], n[m], h[m], c[m]; bad++
    } else printf "  [ok]      %s: %d issues, %d human, %d conditional\n", m, n[m], h[m], c[m]
  }
  for (i = 1; i <= nt; i++) if (tm[i] != "Total" && !(tm[i] in seen)) { printf "  [drift]   section 3.3 row \"%s\" has no Part 4 section\n", tm[i]; bad++ }
  if (!("Total" in ti)) { printf "  [drift]   section 3.3 has no Total row\n"; bad++ }
  else if (ti["Total"] != N || th["Total"] != H || tc["Total"] != C) {
    printf "  [drift]   Total: section 3.3 says %s/%s/%s, Part 4 has %d/%d/%d\n", ti["Total"], th["Total"], tc["Total"], N, H, C; bad++
  } else printf "  [ok]      Total: %d issues, %d human, %d conditional\n", N, H, C
  exit bad
}
' "$WORK/table.tsv" "$WORK/blocks.tsv" | clean
DRIFT=$((DRIFT + $?))

if [ "$OFFLINE" -eq 1 ]; then
  printf '\nGitHub milestones and issues\n'
  skip "--offline: GitHub milestones, labels, titles and bodies not compared"
  printf '\n'
  if [ "$DRIFT" -eq 0 ]; then echo "No drift found (local checks only)."; exit 0; fi
  echo "$DRIFT drift finding(s) (local checks only)."; exit 1
fi

# ---------------------------------------------------------------------------
# Fetch every issue once
# ---------------------------------------------------------------------------
command -v "$GH" >/dev/null 2>&1 || die "GitHub CLI not found ($GH); use --offline for the local checks"
# Issue text comes from anyone who can open an issue, so the stream gh prints
# is framed in a way issue text cannot imitate: each issue is one header line
# (number, state, milestone, labels, title, then the number of body lines),
# followed by exactly that many body lines. Control characters in the header
# fields (a tab or newline in a title, say) are replaced with "?" by jq, so a
# header always has 7 fields. A body line that looks like a header is still
# read as body text, because the count, not the content, ends the body.
set -- issue list --state all --limit 2000 --json number,title,state,milestone,labels,body \
  --jq 'def clean: gsub("[\\x00-\\x1f\\x7f]"; "?");
        def nlines: if . == "" then 1 else (split("\n") | length) end;
        .[] | (.body // "") as $b
        | "\u001eISSUE\t\(.number)\t\(.state | clean)\t\(.milestone.title // "" | clean)\t\([.labels[].name] | join(",") | clean)\t\(.title | clean)\t\($b | nlines)", $b'
[ -n "$GH_REPO" ] && set -- "$@" --repo "$GH_REPO"
"$GH" "$@" > "$WORK/gh.out" 2> "$WORK/gh.err" || {
  clean < "$WORK/gh.err" | sed 's/^/  /' >&2
  die "gh issue list failed; check 'gh auth status', or use --offline"
}

# live.tsv: number, state, milestone, labels, title; live/<n>.body: the body
# Anything unexpected stops the run (exit 2): a line where a header should be,
# a header without exactly 7 fields, an issue number or line count that is not
# a number, an issue listed twice, or a stream that ends inside a body. Only a
# number that passed the check is used in a file name.
awk -v out="$WORK" '
function fail(why) {
  printf "spec-check: unexpected gh output at line %d: %s\n", NR, why > "/dev/stderr"
  failed = 1; exit 2
}
{ sub(/\r$/, "") }
left > 0 { print > f; if (--left == 0) close(f); next }
{
  if (substr($0, 1, 7) != "\036ISSUE\t") fail("expected an issue header")
  n = split(substr($0, 2), c, "\t")
  if (n != 7) fail("the header has " n " fields, expected 7")
  if (c[2] !~ /^[1-9][0-9]*$/) fail("the issue number is not a number")
  if (c[7] !~ /^[1-9][0-9]*$/) fail("the line count is not a number")
  if (c[2] in seen) fail("issue #" c[2] " is listed twice")
  seen[c[2]] = 1
  printf "%s\t%s\t%s\t%s\t%s\n", c[2], c[3], c[4], c[5], c[6] > (out "/live.tsv")
  num = c[2]; f = out "/live/" num ".body"; left = c[7] + 0
  printf "" > f
}
END {
  if (failed) exit 2
  if (left > 0) { printf "spec-check: gh output ends inside the body of #%s (%d lines missing)\n", num, left > "/dev/stderr"; exit 2 }
}
' "$WORK/gh.out" || die "could not read the issue list gh returned"
[ -s "$WORK/live.tsv" ] || die "gh returned no issues"

# ---------------------------------------------------------------------------
# 2 (continued). GitHub milestones against Part 4
# ---------------------------------------------------------------------------
printf '\nGitHub milestones against the Part 4 blocks\n'

awk -F'\t' '
# Space-separated issue numbers of list a, sorted, each with its WB id when known.
function sorted(a, cnt,   i, j, t, s) {
  for (i = 2; i <= cnt; i++) { t = a[i]; for (j = i - 1; j >= 1 && a[j] + 0 > t + 0; j--) a[j + 1] = a[j]; a[j + 1] = t }
  s = ""
  for (i = 1; i <= cnt; i++) s = s " #" a[i] ((a[i] in wbid) ? " (" wbid[a[i]] ")" : "")
  return s
}
FNR == NR { if ($2 != "?") { want[$3, $2] = 1; wbid[$2] = $1; if (!($3 in ms)) { ms[$3] = 1; order[++nm] = $3 } } next }
{ have[$3, $1] = 1; n[$3]++ }
END {
  for (i = 1; i <= nm; i++) {
    m = order[i]; ne = 0; nmiss = 0
    split("", extra); split("", missing)
    for (k in have) { split(k, p, SUBSEP); if (p[1] == m && !((m, p[2]) in want)) extra[++ne] = p[2] }
    for (k in want) { split(k, p, SUBSEP); if (p[1] == m && !((m, p[2]) in have)) missing[++nmiss] = p[2] }
    if (ne)    { printf "  [drift]   %s: issues in this GitHub milestone with no Part 4 block here:%s\n", m, sorted(extra, ne); bad++ }
    if (nmiss) { printf "  [drift]   %s: Part 4 blocks whose issue is not in this GitHub milestone:%s\n", m, sorted(missing, nmiss); bad++ }
    if (!ne && !nmiss) printf "  [ok]      %s: %d issues on GitHub, the same issue numbers as Part 4\n", m, n[m]
  }
  exit bad
}
' "$WORK/blocks.tsv" "$WORK/live.tsv" | clean
DRIFT=$((DRIFT + $?))

# ---------------------------------------------------------------------------
# 3. Issues rebuilt from their blocks
# ---------------------------------------------------------------------------
printf '\nIssues rebuilt from their spec blocks (sections 1.7 and 1.8)\n'

# Normalize a body for comparison: a ticked checkbox counts as unticked (ticking
# is progress, not drift), and trailing blank lines are dropped.
normalize() { awk '{ if (match($0, /^[ \t]*[-*] \[[xX]\] /)) $0 = substr($0, 1, RLENGTH - 4) "[ ] " substr($0, RLENGTH + 1); l[NR] = $0 } END { n = NR; while (n > 0 && l[n] ~ /^[ \t]*$/) n--; for (i = 1; i <= n; i++) print l[i] }' "$1"; }

same=0
# Fields are read with cut, because read with a tab IFS merges empty fields.
field() { printf '%s\n' "$1" | cut -f "$2"; }
# Label lists are split on commas only, with globbing off, so a label such as
# "*" or "good first issue" stays one literal label. Sets LABELS.
split_labels() { local IFS=,; set -f; LABELS=($1); set +f; }
while IFS= read -r row; do
  id=$(field "$row" 1); num=$(field "$row" 2); sect=$(field "$row" 3)
  title=$(field "$row" 5); owner=$(field "$row" 6); labels=$(field "$row" 8)
  [ "$num" = "?" ] && continue
  live=$(awk -F'\t' -v n="$num" '$1 == n' "$WORK/live.tsv")
  if [ -z "$live" ]; then drift "#$num ($id): no such issue on GitHub"; continue; fi
  state=$(field "$live" 2); lmile=$(field "$live" 3); llabels=$(field "$live" 4); ltitle=$(field "$live" 5)
  problems=""
  [ "$ltitle" = "[$id] $title" ] || problems="$problems; title is \"$ltitle\", spec says \"[$id] $title\""
  [ "$lmile" = "$sect" ] || problems="$problems; milestone is \"${lmile:-none}\", spec says \"$sect\""
  missing=""
  split_labels "$labels"
  for l in squad ${LABELS[@]+"${LABELS[@]}"}; do
    case ",$llabels," in *",$l,"*) ;; *) missing="$missing $l" ;; esac
  done
  [ "$owner" = human ] && case ",$llabels," in *",human,"*) ;; *) missing="$missing human" ;; esac
  [ -n "$missing" ] && problems="$problems; missing labels:$missing"
  # Labels that section 1.7 sets must not be on the issue unless the block has them.
  extra=""
  split_labels "$llabels"
  for l in ${LABELS[@]+"${LABELS[@]}"}; do
    case $l in type:*|priority:*|release:*|conditional|human) ;; *) continue ;; esac
    [ "$l" = human ] && [ "$owner" = human ] && continue
    case ",$labels," in *",$l,"*) ;; *) extra="$extra $l" ;; esac
  done
  [ -n "$extra" ] && problems="$problems; labels not in the spec block:$extra"
  normalize "$WORK/expected/$num.body" > "$WORK/e"
  normalize "$WORK/live/$num.body" > "$WORK/l"
  if ! cmp -s "$WORK/e" "$WORK/l"; then
    problems="$problems; body differs from the spec block"
  fi
  if [ -z "$problems" ]; then same=$((same + 1)); continue; fi
  drift "#$num ($id, $(printf '%s' "$state" | tr 'A-Z' 'a-z'))${problems#;}"
  if [ "$SHOW_DIFF" -eq 1 ] && ! cmp -s "$WORK/e" "$WORK/l"; then
    diff -u --label "spec $id" --label "issue #$num" "$WORK/e" "$WORK/l" | clean | sed 's/^/      /'
  fi
done < "$WORK/blocks.tsv"
ok "$same issues match their spec block (title, milestone, labels and body)"

printf '\n'
if [ "$DRIFT" -eq 0 ]; then echo "No drift found."; exit 0; fi
echo "$DRIFT drift finding(s)."
exit 1
