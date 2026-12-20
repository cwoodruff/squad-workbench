# Refreshing the Squad fixtures

When Squad releases a new version, recapture every fixture with it and let the fixture suite (`tests/Workbench.Tests/SquadFixtures/`, WB-060) show what changed. A Squad upgrade should show up as a failing test here, not as a broken Squad tab.

## Squad versions covered

| | Version |
|---|---|
| Oldest version the fixtures were captured from | 2.0.0 |
| Newest version checked with this guide | 2.0.0 |

The same range is in `SquadFixtureSet.MinimumSquadVersion` and `SquadFixtureSet.MaximumSquadVersion`. The suite fails when a fixture in `fixtures.json` names a version outside it, so raise the maximum only after a refresh against that version.

## Before you start

- Squad CLI on `PATH`: `squad --version`. The newest published version: `npm view @bradygaster/squad-cli dist-tags`.
- Bash, git and python3. On Windows, use Git Bash.
- Every project is a disposable repository made by `scripts/disposable-repo.sh` (working agreement 10). No agent session is started. `squad cast` writes the roster without contacting a model.

## 1. Capture

Save this block as a file outside the repository, for example `$TMPDIR/capture-squad-fixtures.sh`, and run it from the repository root with `bash "$TMPDIR/capture-squad-fixtures.sh"`. It writes every fixture in `fixtures.json` to a new folder, in the same layout, with each disposable run directory replaced by `/workspace/<variant>` (the README's rule), and prints the folder. It never writes to `tests/fixtures/squad/`.

```bash
set -euo pipefail
REPO=$PWD
OUT=${OUT:-$(mktemp -d)/squad}
BASE=${TMPDIR:-/tmp}/squad-workbench-disposable
D="$REPO/scripts/disposable-repo.sh"
mkdir -p "$OUT"

# new VARIANT: a disposable project; P is the project, RUN the run directory
new() { P=$("$D" create "$1" --base "$BASE" 2>/dev/null); RUN=$(dirname "$P"); VARIANT=$1; }
# put SRC DEST: copy into $OUT with the run directory replaced by /workspace/<variant>
put() { mkdir -p "$(dirname "$OUT/$2")"; sed "s#$RUN#/workspace/$VARIANT#g" "$1" >"$OUT/$2"; }
# health DEST: squad health --json here, normalized; the exit code goes to $OUT/exit-codes.txt
health() { local code=0; squad health --json </dev/null >"$OUT/.raw" 2>/dev/null || code=$?; put "$OUT/.raw" "$1"; rm "$OUT/.raw"; echo "$1 $code" >>"$OUT/exit-codes.txt"; }
quiet() { "$@" </dev/null >/dev/null 2>&1; }
cast3() { quiet squad cast --name Ripley --role lead; quiet squad cast --name Parker --role backend; quiet squad cast --name Kane --role tester; }
# json_set FILE PATCH: hand edit for the keys no Squad CLI command writes (see README)
json_set() { python3 -c 'import json,sys; p=sys.argv[1]; d=json.load(open(p)); d.update(json.loads(sys.argv[2])); f=open(p,"w"); json.dump(d,f,indent=2); f.write("\n")' "$1" "$2"; }

# A fresh Copilot project: fail, the default config, an empty team.md
new copilot; cd "$P"
health health/fail.json
put .squad/config.json config/default-copilot.json
put .squad/team.md roster/team-empty.md

# A cast Copilot project: pass, info, warn, the complete block, the roster, the config variants
new copilot; cd "$P"
cast3
health health/pass.json
put .github/agents/squad.agent.md capabilities/complete.squad.agent.md
put .squad/team.md roster/team.md
put .squad/routing.md roster/routing.md
cp .squad/team.md "$RUN/team.md"; cp .squad/routing.md "$RUN/routing.md"; cp .squad/config.json "$RUN/config.json"
grep -v -e '^| Rai ' -e '^| Fact Checker ' "$RUN/team.md" >.squad/team.md
health health/info.json
cp "$RUN/team.md" .squad/team.md
awk '{print} /^\| .* \| Parker \|/ {print "| Backend Developer | Kane | — |"}' "$RUN/routing.md" >.squad/routing.md
health health/warn.json
cp "$RUN/routing.md" .squad/routing.md
quiet squad economy on
put .squad/config.json config/economy-legacy.json
cp "$RUN/config.json" .squad/config.json
quiet squad client add claude
put .squad/config.json config/clients.json
cp .squad/config.json "$RUN/clients.json"
json_set .squad/config.json '{"costPolicy":{"maxCategory":"versatile"}}'
put .squad/config.json config/cost-policy-flat.json
cp "$RUN/clients.json" .squad/config.json
json_set .squad/config.json '{"models":{"costPolicy":{"maxCategory":"lightweight"}}}'
put .squad/config.json config/cost-policy-nested.json
cp "$RUN/clients.json" .squad/config.json
quiet squad config model claude-sonnet-5.5
quiet squad config model claude-opus-5.5 --agent kane
put .squad/config.json config/models.json
json_set .squad/config.json '{"modelProfile":"balanced"}'
put .squad/config.json config/model-profile.json

# The pending block: an unreadable casting registry makes squad upgrade keep the placeholder
new copilot; cd "$P"
printf '{ not json' >.squad/casting/registry.json
quiet squad upgrade || true
put .github/agents/squad.agent.md capabilities/pending.squad.agent.md

# No Squad, and each state backend
new plain; cd "$P"
health health/no-squad.json
new plain; cd "$P"
quiet squad init --client copilot --state-backend local --no-vscode-default
health health/state-local.json
put .squad/config.json config/state-local.json
new orphan; cd "$P"
health health/state-orphan.json
put .squad/config.json config/state-orphan.json
new two-layer; cd "$P"
health health/state-two-layer.json
put .squad/config.json config/state-two-layer.json
new plain; cd "$P"
quiet squad init --client copilot --state-backend external-stub --no-vscode-default
cast3
health health/state-external-stub.json
put .squad/config.json config/state-external-stub.json

# A linked project: project/ points at ../team
new linked; cd "$P"
put .squad/config.json config/linked-project.json
put .squad/config.json linked/project/.squad/config.json
put ../team/.squad/config.json linked/team/.squad/config.json
health linked/health-before-cast.json
(cd ../team && quiet squad cast --name Ripley --role lead && quiet squad cast --name Kane --role tester)
quiet squad client sync
health health/linked.json
put ../team/.squad/team.md linked/team/.squad/team.md
put .github/agents/squad.agent.md linked/project/.github/agents/squad.agent.md
(cd "$RUN" && find team project -name .git -prune -o -print | grep -v -e '/skills/' -e '/templates/' | LC_ALL=C sort) >"$OUT/linked/tree.txt"

cd "$REPO"
"$D" cleanup --all --base "$BASE"
echo "Captured into $OUT"
```

## 2. Compare

```bash
OUT=<the folder the capture printed>
diff -r -x README.md -x REFRESHING.md -x fixtures.json -x exit-codes.txt "$OUT" tests/fixtures/squad
cat "$OUT/exit-codes.txt"
```

- The three `team.md` files carry the capture date (`- **Created:** <date>`). A diff on that line alone is not a change.
- Each exit code in `exit-codes.txt` must match the `exitCode` of that report in `fixtures.json`.
- A capture step that no longer works (a command renamed, a status that no longer appears) is a finding: note it in README.md under "What the captures showed" and in the pull request.

## 3. Apply

If nothing but the dates differs, the fixtures still hold for the new version:

1. Raise "Newest version checked with this guide" above and `SquadFixtureSet.MaximumSquadVersion` to the new version.
2. Add a line to the log below.

If the content differs:

1. Copy the changed files from `$OUT` into `tests/fixtures/squad/`, keeping the committed capture dates unless the file changed for another reason.
2. Set `squadVersion` in `fixtures.json` (top level and each changed entry), update `exitCode` where it changed, and update README.md: the version line, the tables and "What the captures showed".
3. Raise the version range above and in `SquadFixtureSet`.
4. Scan the changed files for user names, home-directory and system temp paths, email addresses and tokens (README, "Rules for adding fixtures"). The suite's privacy test checks the common forms, not every form. Remove or scrub anything the scan finds before you commit: replace a path with its `/workspace/<variant>` placeholder, and a name, email or token with a neutral value or delete it. Never commit real user data or secrets, even in a fixture that a test needs.
5. Run `dotnet test --project tests/Workbench.Tests --filter-namespace Workbench.Tests.SquadFixtures`, then the full suite. A failing row is the point of the exercise: it shows where a parser and the new Squad disagree. The expected rows live in `SquadFixtureParserMatrixTests.Rows`, not in separate files. Fix the parser in its own pull request, or update the expected row there when the new output is right and the parser already handles it. Never change an expected row only to make the suite pass.

## Log

| Date | Squad | Result |
|---|---|---|
| 2026-12-20 | 2.0.0 (latest on npm) | Followed end to end for WB-060 (#60) on macOS. All 33 fixtures recaptured. The only differences were the capture dates in the three `team.md` files. Every health exit code matched `fixtures.json`. No fixture changed. |
