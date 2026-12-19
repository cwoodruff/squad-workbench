#!/usr/bin/env bash
# Regression tests for scripts/spec-check.sh (#209).
#
# Each test builds a small fake repository under $TMPDIR (a spec with a
# section 3.3 table and Part 4 blocks, two ADRs) with a copy of the script, and
# a fake `gh` that turns a canned issue list into the JSON GitHub returns and
# applies the script's own --jq filter to it with jq, so the filter is tested
# too. The issue bodies below are written by hand from the section 1.7 and 1.8
# rules, not produced by the script, so the rebuild is checked against an
# independent copy. Nothing touches GitHub or this repository.
#
# Requires jq (macOS 15 and later ship it; Ubuntu runners have it).
#
# Usage: scripts/tests/spec-check.test.sh
#        SPEC_CHECK_SCRIPT=/path/to/spec-check.sh scripts/tests/spec-check.test.sh

set -uo pipefail

HERE=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)
SCRIPT=${SPEC_CHECK_SCRIPT:-$HERE/../spec-check.sh}
[ -f "$SCRIPT" ] || { echo "script not found: $SCRIPT" >&2; exit 2; }
command -v jq >/dev/null 2>&1 || { echo "jq not found: the fake gh needs it to apply the script's --jq filter" >&2; exit 2; }

S=$(mktemp -d "${TMPDIR:-/tmp}/spec-check-test.XXXXXX") || exit 2
S=$(cd "$S" && pwd -P)
trap 'rm -rf "$S"' EXIT

PASS=0
FAIL=0
FAILED=()
T=""
OUT=""
RC=0
RS=$(printf '\036')

# --- fixture -----------------------------------------------------------------

write_spec() {
  cat > "$T/docs/spec/squad-workbench-spec.md" <<'EOF'
# Test spec

## 1.7 Step 5: create issues

Rules live in the real spec.

## 3.3 Issue counts

| Milestone | Release | Issues | Human-owned | Conditional |
|---|---|---|---|---|
| M0 First | v0.1.0 | 2 | 1 | 0 |
| M1 Second | v0.1.0 | 1 | 0 | 1 |
| Total | | 3 | 1 | 1 |

Prose with a link to [the counts](#33-issue-counts).

---

# Part 4. Backlog

## Milestone M0 First

### [WB-001] Write the first thing

- Milestone: M0 First
- Labels: `type:docs`, `priority:p0`, `release:v0.1.0`
- Owner role: lead
- Depends on: none
- Spec refs: 2.4

**Context**

The first thing.

```text
### [WB-999] not a block, inside a fence
```

**Tasks**

- [ ] Do it

**Acceptance criteria**

- [ ] It is done

### [WB-002] Product Owner: approve the first thing

- Milestone: M0 First
- Labels: `type:chore`, `priority:p1`, `release:v0.1.0`, `human`
- Owner role: human
- Depends on: WB-001
- Spec refs: 2.4

**Context**

Approve it.

**Acceptance criteria**

- [ ] Approved

## Milestone M1 Second

### [WB-003b] A suffixed follow-up

- Milestone: M1 Second
- Issue: #40 (the suffixed ID does not follow WB-N = #N)
- Labels: `type:feature`, `priority:p0`, `release:v0.1.0`, `conditional`
- Owner role: core
- Reviewer: Bishop (security)
- Depends on: WB-001, WB-002
- Related: WB-002
- Blocks: WB-001 must not merge before this issue
- Spec refs: 2.13, ADR-0001

**Context**

Follow-up.

**Acceptance criteria**

- [ ] Followed up

---

# Part 5. Appendices
EOF
}

write_adrs() {
  cat > "$T/docs/adr/0001-first.md" <<'EOF'
# ADR-0001: First

See [section 3.3](../spec/squad-workbench-spec.md#33-issue-counts), [WB-003b](../spec/squad-workbench-spec.md#wb-003b-a-suffixed-follow-up),
[the second record](0002-second.md#decision), [it on GitHub](https://github.com/acme/widget/blob/main/docs/adr/0002-second.md#decision-1)
and [an outside page](https://example.com/x#y). `[not a link](#nowhere)`

## Decision

Text.
EOF
  cat > "$T/docs/adr/0002-second.md" <<'EOF'
# ADR-0002: Second

## Decision

## Decision

<a id="custom-anchor"></a>
Back to [the first](0001-first.md#decision) and [here](#custom-anchor).
EOF
}

body1() {
  cat <<'EOF'
**Context**

The first thing.

```text
### [WB-999] not a block, inside a fence
```

**Tasks**

- [ ] Do it

**Acceptance criteria**

- [ ] It is done

---
Specification: docs/spec/squad-workbench-spec.md, issue WB-001
Spec references: 2.4
Owner role: lead
Depends on: none
Definition of done: specification section 2.19
EOF
}

body2() {
  cat <<'EOF'
**Context**

Approve it.

**Acceptance criteria**

- [ ] Approved

---
Specification: docs/spec/squad-workbench-spec.md, issue WB-002
Spec references: 2.4
Owner role: human
Depends on: #1 (WB-001)
Definition of done: specification section 2.19
EOF
}

body40() {
  cat <<'EOF'
**Context**

Follow-up.

**Acceptance criteria**

- [ ] Followed up

---
Specification: docs/spec/squad-workbench-spec.md, issue WB-003b
Spec references: 2.13, ADR-0001
Owner role: core
Reviewer: Bishop (security)
Depends on: #1 (WB-001), #2 (WB-002)
Related: #2 (WB-002)
Blocks: #1 (WB-001) must not merge before this issue
Definition of done: specification section 2.19
EOF
}

# One issue of the fixture: a header line, then the body up to the next header.
# The fake gh turns these into the JSON that GitHub returns (to-json.jq). A
# tab after the fifth field stays in the title.
record() { # number state milestone labels title
  printf '@@ISSUE@@\t%s\t%s\t%s\t%s\t%s\n' "$1" "$2" "$3" "$4" "$5"
}

write_issues() {
  {
    record 1 CLOSED "M0 First" "squad,type:docs,priority:p0,release:v0.1.0,squad:ripley" "[WB-001] Write the first thing"
    body1
    record 2 OPEN "M0 First" "squad,type:chore,priority:p1,release:v0.1.0,human" "[WB-002] Product Owner: approve the first thing"
    body2
    record 40 OPEN "M1 Second" "squad,type:feature,priority:p0,release:v0.1.0,conditional,squad:parker,go:yes" "[WB-003b] A suffixed follow-up"
    body40
  } > "$T/issues.out"
}

write_fake_gh() {
  # The fixture as `gh issue list --json number,title,state,milestone,labels,body`
  # sees it. A number that is not numeric stays a string, so a test can feed
  # the script a header gh itself would never print.
  cat > "$T/to-json.jq" <<'EOF'
split("\n") | (if .[-1] == "" then .[:-1] else . end)
| reduce .[] as $l ([];
    if ($l | startswith("@@ISSUE@@\t")) then . + [{h: ($l | rtrimstr("\r") | split("\t")), b: []}]
    else .[-1].b += [$l] end)
| map({
    number: (.h[1] | (tonumber? // .)),
    state: .h[2],
    milestone: (if .h[3] == "" then null else {title: .h[3]} end),
    labels: (.h[4] | split(",") | map(select(. != "")) | map({name: .})),
    title: (.h[5:] | join("\t")),
    body: (.b | join("\n"))
  })
EOF
  cat > "$T/fake-gh" <<'EOF'
#!/usr/bin/env bash
printf '%s\n' "$*" > "$FAKE_DIR/gh.args"
if [ -n "${FAKE_GH_FAIL:-}" ]; then echo "HTTP 401: Bad credentials" >&2; exit 1; fi
filter=""
while [ $# -gt 0 ]; do case $1 in --jq) filter=$2; shift ;; esac; shift; done
[ -n "$filter" ] || { echo "fake gh: no --jq filter" >&2; exit 1; }
# FAKE_GH_AWK: an awk program that rewrites what gh prints (a broken stream).
jq -R -s -f "$FAKE_DIR/to-json.jq" "$FAKE_DIR/issues.out" | jq -r "$filter" |
  awk "${FAKE_GH_AWK:-1}"
EOF
  chmod +x "$T/fake-gh"
}

setup() {
  T="$S/$1"
  mkdir -p "$T/scripts" "$T/docs/spec" "$T/docs/adr" "$T/tmp"
  cp "$SCRIPT" "$T/scripts/spec-check.sh"
  git -C "$T" init -q
  git -C "$T" remote add origin https://github.com/acme/widget.git
  write_spec; write_adrs; write_issues; write_fake_gh
}

run() {
  # TMPDIR inside the test folder, so a file written outside the script's
  # scratch folder lands where the test can find it.
  OUT=$(cd "$T" && TMPDIR="$T/tmp" FAKE_DIR="$T" SPEC_CHECK_GH="$T/fake-gh" bash scripts/spec-check.sh "$@" 2>&1)
  RC=$?
}

# Replace text in a fixture file: file, old, new (literal, first match per line).
edit() {
  awk -v o="$2" -v n="$3" '{ i = index($0, o); if (i) $0 = substr($0, 1, i - 1) n substr($0, i + length(o)); print }' "$T/$1" > "$T/$1.tmp" && mv "$T/$1.tmp" "$T/$1"
}

# --- assertions ----------------------------------------------------------------

check() { # name, condition result (0 = pass)
  if [ "$2" -eq 0 ]; then PASS=$((PASS + 1)); else FAIL=$((FAIL + 1)); FAILED+=("$1"); printf 'FAIL %s\n%s\n\n' "$1" "$OUT" | sed 's/^/  /'; fi
}
rc_is()     { [ "$RC" -eq "$2" ]; check "$1: exit $2 (got $RC)" $?; }
has()       { printf '%s' "$OUT" | grep -qF -- "$2"; check "$1: output has '$2'" $?; }
lacks()     { ! printf '%s' "$OUT" | grep -qF -- "$2"; check "$1: output lacks '$2'" $?; }

# --- tests ---------------------------------------------------------------------

setup clean-offline
run --offline
rc_is clean-offline 0
has clean-offline "0 broken"
has clean-offline "[ok]      M0 First: 2 issues, 1 human, 0 conditional"
has clean-offline "[ok]      Total: 3 issues, 1 human, 1 conditional"
has clean-offline "[skipped]"
lacks clean-offline "WB-999"

setup clean-online
run
rc_is clean-online 0
has clean-online "[ok]      M1 Second: 1 issues on GitHub, the same issue numbers as Part 4"
has clean-online "[ok]      3 issues match their spec block"
has clean-online "No drift found."

setup ticked-checkbox
edit issues.out "- [ ] Do it" "- [x] Do it"
run
rc_is ticked-checkbox 0

setup crlf-and-trailing-newlines
awk '{ printf "%s\r\n", $0 } END { printf "\r\n\r\n" }' "$T/issues.out" > "$T/x" && mv "$T/x" "$T/issues.out"
run
rc_is crlf-and-trailing-newlines 0

setup repo-flag
run --repo acme/widget
rc_is repo-flag 0
grep -q -- '--repo acme/widget' "$T/gh.args"; check "repo-flag: passed to gh" $?

setup broken-anchor
edit docs/adr/0001-first.md "0002-second.md#decision)" "0002-second.md#decisions)"
run --offline
rc_is broken-anchor 1
has broken-anchor "docs/adr/0001-first.md:4: 0002-second.md#decisions (no heading with anchor #decisions in docs/adr/0002-second.md)"

setup duplicate-heading-anchor
edit docs/adr/0001-first.md "0002-second.md#decision-1)" "0002-second.md#decision-2)"
run --offline
rc_is duplicate-heading-anchor 1
has duplicate-heading-anchor "#decision-2"

setup missing-file
edit docs/adr/0002-second.md "(0001-first.md#decision)" "(0003-third.md)"
run --offline
rc_is missing-file 1
has missing-file "no such file: docs/adr/0003-third.md"

setup stale-count
edit docs/spec/squad-workbench-spec.md "| M0 First | v0.1.0 | 2 | 1 | 0 |" "| M0 First | v0.1.0 | 3 | 1 | 0 |"
run --offline
rc_is stale-count 1
has stale-count "M0 First: section 3.3 says 3/1/0, Part 4 has 2/1/0"

setup stale-total
edit docs/spec/squad-workbench-spec.md "| Total | | 3 | 1 | 1 |" "| Total | | 3 | 2 | 1 |"
run --offline
rc_is stale-total 1
has stale-total "Total: section 3.3 says 3/2/1, Part 4 has 3/1/1"

setup milestone-line
edit docs/spec/squad-workbench-spec.md "- Milestone: M1 Second" "- Milestone: M0 First"
run --offline
rc_is milestone-line 1
has milestone-line 'WB-003b sits under "M1 Second" but its Milestone line says "M0 First"'

setup suffix-without-issue-line
edit docs/spec/squad-workbench-spec.md "- Issue: #40" "- Note: #40"
run --offline
rc_is suffix-without-issue-line 1
has suffix-without-issue-line 'WB-003b has a suffix and no "Issue: #n" line'

setup body-drift
edit issues.out "- [ ] Approved" "- [ ] Approved by someone"
run
rc_is body-drift 1
has body-drift "#2 (WB-002, open) body differs from the spec block"
has body-drift "+- [ ] Approved by someone"
run --no-diff
lacks body-drift "+- [ ] Approved by someone"

setup footer-not-relinked
edit issues.out "Depends on: #1 (WB-001), #2 (WB-002)" "Depends on: WB-001, WB-002"
run
rc_is footer-not-relinked 1
has footer-not-relinked "#40 (WB-003b, open) body differs"

setup spec-changed-issue-not
edit docs/spec/squad-workbench-spec.md "Follow-up." "Follow-up, rescoped."
run
rc_is spec-changed-issue-not 1
has spec-changed-issue-not "-Follow-up, rescoped."

setup issue-in-wrong-milestone
edit issues.out "40	OPEN	M1 Second" "40	OPEN	M0 First"
run
rc_is issue-in-wrong-milestone 1
has issue-in-wrong-milestone "M0 First: issues in this GitHub milestone with no Part 4 block here: #40 (WB-003b)"
has issue-in-wrong-milestone "M1 Second: Part 4 blocks whose issue is not in this GitHub milestone: #40 (WB-003b)"
has issue-in-wrong-milestone 'milestone is "M0 First", spec says "M1 Second"'

setup extra-issue-in-milestone
{ record 77 OPEN "M1 Second" "squad,type:chore" "Retro: something"; echo "Body."; } >> "$T/issues.out"
run
rc_is extra-issue-in-milestone 1
has extra-issue-in-milestone "M1 Second: issues in this GitHub milestone with no Part 4 block here: #77"

setup missing-issue
awk '/^@@ISSUE@@\t40\t/ { skip = 1; next } /^@@ISSUE@@/ { skip = 0 } !skip' "$T/issues.out" > "$T/x" && mv "$T/x" "$T/issues.out"
run
rc_is missing-issue 1
has missing-issue "#40 (WB-003b): no such issue on GitHub"

setup title-drift
edit issues.out "[WB-001] Write the first thing" "[WB-001] Write the first thing again"
run
rc_is title-drift 1
has title-drift 'title is "[WB-001] Write the first thing again"'

setup missing-label
edit issues.out "squad,type:chore,priority:p1,release:v0.1.0,human" "squad,type:chore,priority:p1,release:v0.1.0"
run
rc_is missing-label 1
has missing-label "missing labels: human"

setup extra-type-label
edit issues.out "squad,type:docs,priority:p0" "squad,type:docs,type:chore,priority:p0"
run
rc_is extra-type-label 1
has extra-type-label "labels not in the spec block: type:chore"

setup human-label-from-owner-role
# The block's Labels line no longer lists `human`; owner role human still requires it.
edit docs/spec/squad-workbench-spec.md "\`release:v0.1.0\`, \`human\`" "\`release:v0.1.0\`"
edit issues.out "squad,type:chore,priority:p1,release:v0.1.0,human" "squad,type:chore,priority:p1,release:v0.1.0"
run
rc_is human-label-from-owner-role 1
has human-label-from-owner-role "#2 (WB-002, open) missing labels: human"

setup link-in-fence-skipped
cat >> "$T/docs/adr/0001-first.md" <<'EOF'

```markdown
See [a missing file](nowhere.md) and [a missing anchor](#nowhere).
```

~~~
[also missing](nowhere-either.md)
~~~
EOF
run --offline
rc_is link-in-fence-skipped 0
lacks link-in-fence-skipped "nowhere"

# A link target is text from a spec-change PR: it must never reach a shell.
# Each target below breaks out of the quoting the first version of the link
# check used (system("test -e \"" p "\"")) or tries to. None may create a file.
setup hostile-link-targets
cat >> "$T/docs/adr/0001-first.md" <<'EOF'

[a](a";touch${IFS}PWNED-a;") [b](b";touch${IFS}PWNED-b;#frag) [c](c$(touch${IFS}PWNED-c)
[d](d"`touch${IFS}PWNED-d;") [e](e';touch${IFS}PWNED-e;') [f](f";touch${IFS}PWNED-f;echo${IFS}")
[g](https://github.com/acme/widget/blob/main/g";touch${IFS}PWNED-g;") [h](h"|touch${IFS}PWNED-h|")
[i](i"&&touch${IFS}PWNED-i&&") [j](j";touch${IFS}PWNED-j;".md#x) [k](-e)
EOF
printf '[t](t\t";touch${IFS}PWNED-t;")\n' >> "$T/docs/adr/0001-first.md"
run --offline
rc_is hostile-link-targets 1
markers=$(find "$S" -name 'PWNED*' 2>/dev/null | sed "s#^$S/##" | tr '\n' ' ')
[ -z "$markers" ]; check "hostile-link-targets: no command ran (found: ${markers:-none})" $?
has hostile-link-targets 'a";touch${IFS}PWNED-a;" (no such file: docs/adr/a";touch${IFS}PWNED-a;")'
has hostile-link-targets 'b";touch${IFS}PWNED-b;#frag (no such file: docs/adr/b";touch${IFS}PWNED-b;)'
has hostile-link-targets '(no such file: g";touch${IFS}PWNED-g;")'
has hostile-link-targets '(no such file: docs/adr/-e)'
has hostile-link-targets 't?";touch${IFS}PWNED-t;" (control character in the link target)'
has hostile-link-targets "12 broken"

# A link may not climb out of the repository: what exists outside it depends
# on the machine, so the result would too.
setup link-outside-repository
echo "# Outside" > "$S/outside-repository.md"
cat >> "$T/docs/adr/0001-first.md" <<'EOF'

[out](../../../outside-repository.md) [deeper](../../../../../../../../../../../../etc/hosts)
[blob](https://github.com/acme/widget/blob/main/../outside-repository.md) [root](../../)
EOF
run --offline
rc_is link-outside-repository 1
has link-outside-repository "../../../outside-repository.md (outside the repository: ../outside-repository.md)"
has link-outside-repository "(outside the repository: ../../../../../../../../../../etc/hosts)"
has link-outside-repository "(outside the repository: ../outside-repository.md)"
has link-outside-repository "3 broken"
rm -f "$S/outside-repository.md"

# Issue text is written by anyone who can open an issue on a public
# repository. A body that imitates the script's own record header must stay
# body text: it may not write a file outside the scratch folder (#216 R1) or
# add an issue row.
setup hostile-issue-body
{
  record 77 OPEN "" "" "Outsider"
  echo "Looks harmless."
  printf '%sISSUE\t../../ESCAPED-BY-ISSUE-BODY\tOPEN\t\t\tx\n' "$RS"
  echo "attacker-chosen content"
  printf '%sISSUE\t99\tOPEN\tM1 Second\tsquad\t[WB-099] Injected\n' "$RS"
  echo "injected body"
  printf '%sISSUE\t2\tOPEN\tM0 First\tsquad\t[WB-002] Forged\n' "$RS"
  echo "forged body"
} >> "$T/issues.out"
run
escaped=$(find "$S" -name 'ESCAPED-BY-ISSUE-BODY*' 2>/dev/null | sed "s#^$S/##" | tr '\n' ' ')
[ -z "$escaped" ]; check "hostile-issue-body: no file outside the scratch folder (found: ${escaped:-none})" $?
rc_is hostile-issue-body 0
has hostile-issue-body "[ok]      M1 Second: 1 issues on GitHub, the same issue numbers as Part 4"
has hostile-issue-body "[ok]      3 issues match their spec block"
lacks hostile-issue-body "#99"
lacks hostile-issue-body "Forged"

# gh never prints these, but if a header is wrong the run must stop (exit 2)
# rather than build a path from it or report on part of the issues.
setup gh-output-bad-number
record "../NOT-A-NUMBER" OPEN "" "" "Not a number" >> "$T/issues.out"
echo "Body." >> "$T/issues.out"
run
rc_is gh-output-bad-number 2
has gh-output-bad-number "issue number is not a number"
stray=$(find "$T/tmp" -name 'NOT-A-NUMBER*' 2>/dev/null | sed "s#^$S/##" | tr '\n' ' ')
[ -z "$stray" ]; check "gh-output-bad-number: no file written for it (found: ${stray:-none})" $?

setup gh-output-duplicate-number
{ record 2 OPEN "M0 First" "squad" "[WB-002] Again"; echo "Again."; } >> "$T/issues.out"
run
rc_is gh-output-duplicate-number 2
has gh-output-duplicate-number "issue #2 is listed twice"

setup gh-output-not-a-record
FAKE_GH_AWK='NR == 1 { print "unexpected first line" } 1' run
rc_is gh-output-not-a-record 2
has gh-output-not-a-record "expected an issue header"
lacks gh-output-not-a-record "No drift found."

setup gh-output-extra-field
FAKE_GH_AWK='NR == 1 { $0 = $0 "\tx" } 1' run
rc_is gh-output-extra-field 2
has gh-output-extra-field "fields, expected 7"

setup gh-output-bad-count
FAKE_GH_AWK='NR == 1 { sub(/\t[0-9]+$/, "\tmany") } 1' run
rc_is gh-output-bad-count 2
has gh-output-bad-count "line count is not a number"

setup gh-output-truncated
FAKE_GH_AWK='{ l[NR] = $0 } END { for (i = 1; i < NR; i++) print l[i] }' run
rc_is gh-output-truncated 2
has gh-output-truncated "ends inside the body of #40"
lacks gh-output-truncated "No drift found."

# An ADR file name is part of a PR too: it must stay one argument to awk.
setup adr-name-with-space
printf '# ADR-0003\n\nSee [nothing](missing.md).\n' > "$T/docs/adr/0003 third.md"
printf '# ADR-0004\n\nSee [nothing](missing-too.md).\n' > "$T/docs/adr/x=y.md"
run --offline
rc_is adr-name-with-space 1
has adr-name-with-space "docs/adr/0003 third.md:3: missing.md (no such file: docs/adr/missing.md)"
has adr-name-with-space "docs/adr/x=y.md:3: missing-too.md (no such file: docs/adr/missing-too.md)"

# A label is a literal name, never a glob or a pattern.
setup star-label
edit docs/spec/squad-workbench-spec.md "\`priority:p0\`, \`release:v0.1.0\`" "\`priority:p0\`, \`*\`, \`release:v0.1.0\`"
run
rc_is star-label 1
has star-label "#1 (WB-001, closed) missing labels: *"
lacks star-label "missing labels: docs"

# Control characters in spec text, issue titles and issue bodies are shown as
# "?", so an escape sequence cannot rewrite what the reviewer sees.
setup control-characters-shown
ESC=$(printf '\033')
edit issues.out "[WB-001] Write the first thing" "[WB-001] Write ${ESC}[2Jthe	first thing"
edit issues.out "- [ ] Approved" "- [ ] Approved ${ESC}]52;c;cHduZWQ=${ESC}\\"
edit docs/spec/squad-workbench-spec.md "- Milestone: M1 Second" "- Milestone: M1 ${ESC}[31mSecond"
edit docs/spec/squad-workbench-spec.md "### [WB-002] Product Owner: approve" "### [WB-002] Product Owner: ${ESC}[8mapprove"
run
rc_is control-characters-shown 1
has control-characters-shown 'title is "[WB-001] Write ?[2Jthe?first thing"'
has control-characters-shown '+- [ ] Approved ?]52;c;cHduZWQ=?\'
has control-characters-shown 'its Milestone line says "M1 ?[31mSecond"'
has control-characters-shown 'spec says "[WB-002] Product Owner: ?[8mapprove the first thing"'
! printf '%s' "$OUT" | grep -q "$ESC"; check "control-characters-shown: no escape character in the output" $?

setup gh-fails
FAKE_GH_FAIL=1 run
rc_is gh-fails 2
has gh-fails "gh issue list failed"

setup bad-argument
run --bogus
rc_is bad-argument 2
has bad-argument "unknown argument: --bogus"

echo
echo "spec-check tests: $PASS passed, $FAIL failed"
if [ "$FAIL" -gt 0 ]; then printf '  - %s\n' "${FAILED[@]}"; exit 1; fi
exit 0
