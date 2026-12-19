#!/usr/bin/env bash
# Repeat-run for the concurrency test classes (#207, retro 2026-12-19).
#
# Runs the Approvals, Sessions and Journal test classes and the Copilot adapter tests several times
# in a row, so a race that fails one run in ten is caught before review instead of by a reviewer
# looping a class by hand. Each run keeps its full output (live test output included) and a TRX
# file. When a run fails, its log is printed, so the failing assertion text is in the CI log.
#
# Usage: scripts/repeat-concurrency-tests.sh [results-dir]
#
# Settings (environment variables):
#   REPEAT_ITERATIONS      how many runs at most (default 20)
#   REPEAT_BUDGET_SECONDS  wall-clock budget (default 900). No run starts once the next one would
#                          end past the budget, judged by the slowest run so far. Stopping early is
#                          reported as a warning, not a failure: the cap bounds CI time.
#   REPEAT_RUN_TIMEOUT     timeout for one run, Microsoft Testing Platform syntax (default 5m)
#   REPEAT_CONFIGURATION   build configuration to run (default Debug; build it first)
#
# Excluded: RealProcessStopTests. Each of its tests waits out real process-tree grace periods
# (about 35 s each, 106 s for the class on macOS), so 20 runs would cost more than half an hour on
# every system. It still runs once in CI's Test step.
#
# Exit code: 0 when every run passed, 1 when any run failed, 2 on a usage error.

set -uo pipefail

results_dir="${1:-TestResults/repeat}"
iterations="${REPEAT_ITERATIONS:-20}"
budget="${REPEAT_BUDGET_SECONDS:-900}"
run_timeout="${REPEAT_RUN_TIMEOUT:-5m}"
configuration="${REPEAT_CONFIGURATION:-Debug}"

case "$iterations$budget" in
  *[!0-9]*) echo "REPEAT_ITERATIONS and REPEAT_BUDGET_SECONDS must be whole numbers" >&2; exit 2 ;;
esac
if [ "$iterations" -lt 1 ]; then
  echo "REPEAT_ITERATIONS must be at least 1" >&2
  exit 2
fi

filters=(
  --filter-namespace Workbench.Tests.Approvals
  --filter-namespace Workbench.Tests.Sessions
  --filter-namespace Workbench.Tests.Journal
  --filter-namespace Workbench.Copilot.Tests
  --filter-not-class Workbench.Tests.Sessions.RealProcessStopTests
  --filter-not-trait Category=Live
)

mkdir -p "$results_dir"

ran=0
failed=0
failed_runs=()
slowest=0
start=$SECONDS

for ((i = 1; i <= iterations; i++)); do
  elapsed=$((SECONDS - start))
  if [ "$ran" -gt 0 ] && [ $((elapsed + slowest)) -gt "$budget" ]; then
    break
  fi

  log="$results_dir/run-$i.log"
  run_start=$SECONDS
  dotnet test --solution Workbench.sln \
    --configuration "$configuration" \
    --no-build \
    "${filters[@]}" \
    --show-live-output on \
    --timeout "$run_timeout" \
    --results-directory "$results_dir/run-$i" \
    --report-xunit-trx \
    >"$log" 2>&1
  status=$?
  run_seconds=$((SECONDS - run_start))
  [ "$run_seconds" -gt "$slowest" ] && slowest=$run_seconds
  ran=$((ran + 1))

  if [ "$status" -eq 0 ]; then
    echo "run $i/$iterations passed (${run_seconds}s)"
  else
    failed=$((failed + 1))
    failed_runs+=("$i")
    echo "run $i/$iterations FAILED (exit $status, ${run_seconds}s); full log follows"
    echo "::group::run $i log"
    cat "$log"
    echo "::endgroup::"
    # The failing tests and their assertion text, outside the group so they are visible at once.
    # A failed test is a "failed <name>" line followed by indented lines (assertion, stack).
    awk '/^failed / { keep = 1; print; next } keep && /^[ \t]/ { print; next } { keep = 0 }' "$log"
    echo "::error title=Concurrency repeat-run::run $i of $iterations failed; see the log above or the repeat-run artifact"
  fi
done

total=$((SECONDS - start))
summary="Concurrency repeat-run: $ran of $iterations runs, $failed failed, ${total}s (budget ${budget}s, $configuration)."
if [ "$failed" -gt 0 ]; then
  summary="$summary Failed runs: ${failed_runs[*]}."
fi
echo "$summary"

if [ "$ran" -lt "$iterations" ]; then
  echo "::warning title=Concurrency repeat-run::stopped after $ran of $iterations runs to stay inside the ${budget}s budget"
fi

if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
  echo "$summary" >>"$GITHUB_STEP_SUMMARY"
fi

[ "$failed" -eq 0 ]
