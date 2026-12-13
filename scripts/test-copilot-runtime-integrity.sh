#!/usr/bin/env bash
# CI build tests for the Copilot runtime integrity checks (WB-024b, #132; ADR-0004 requirement 6).
#
# Copies the build inputs of Workbench.Core and Workbench.Cli (Cli is a referencing project) to a
# scratch directory and, for each binary source (Prefetched, SdkDownload), runs a build with one
# injected fault at a time. Every fault must fail the build with the expected WBRT error code and
# cause; every fault has a positive control, the same build without the fault, that must pass.
# Refusal cases share one control per source (the same command, fault removed), run before and
# after them. Tamper cases run their own control after restoring the tampered file.
#
# Usage: bash scripts/test-copilot-runtime-integrity.sh [work-directory]
# Env:   INTEGRITY_SOURCES  binary sources to test (default "Prefetched SdkDownload")
#
# It never prints the value of an environment variable it did not set itself.

set -uo pipefail

REPO=$(cd -- "$(dirname -- "$0")/.." && pwd)
WORK=${1:-$(mktemp -d "${RUNNER_TEMP:-${TMPDIR:-/tmp}}/wb-runtime-integrity.XXXXXX")}
if command -v cygpath >/dev/null 2>&1; then WORK=$(cygpath -u "$WORK"); fi   # Git Bash on Windows
mkdir -p "$WORK"
SOURCES=${INTEGRITY_SOURCES:-"Prefetched SdkDownload"}
VERSION=1.0.107
SENTINEL="wb-sentinel-$RANDOM$RANDOM"
LOGS="$WORK/logs"
W="$WORK/repo"
PASSED=0
FAILED=0
FAILURES=""

say()  { printf '%s\n' "$*"; }
pass() { PASSED=$((PASSED + 1)); say "  [pass] $1"; }
fail() { FAILED=$((FAILED + 1)); FAILURES="$FAILURES
  - $1"; say "  [FAIL] $1"; }

sha() {
  if command -v sha256sum >/dev/null 2>&1; then sha256sum "$1" | cut -d' ' -f1; else shasum -a 256 "$1" | cut -d' ' -f1; fi
}

# A path MSBuild on this system understands.
native_path() {
  if command -v cygpath >/dev/null 2>&1; then cygpath -w "$1"; else printf '%s' "$1"; fi
}

# Flip the first byte in place: same size, so only the content changes.
flip_byte() {
  perl -e 'open(my $f, "+<", $ARGV[0]) or die "open: $!"; binmode $f; read($f, my $c, 1); seek($f, 0, 0); print $f chr(ord($c) ^ 1); close $f' "$1"
}

case "$(uname -s)-$(uname -m)" in
  Darwin-arm64)         RID=osx-arm64; PLATFORM=darwin-arm64; WRAPPER=copilot-runtime ;;
  Darwin-x86_64)        RID=osx-x64;   PLATFORM=darwin-x64;   WRAPPER=copilot-runtime ;;
  Linux-x86_64)         RID=linux-x64; PLATFORM=linux-x64;    WRAPPER=copilot-runtime ;;
  Linux-aarch64)        RID=linux-arm64; PLATFORM=linux-arm64; WRAPPER=copilot-runtime ;;
  MINGW*-x86_64|MSYS*-x86_64|CYGWIN*-x86_64) RID=win-x64; PLATFORM=win32-x64; WRAPPER=copilot-runtime.exe ;;
  *) say "Unsupported system $(uname -s)-$(uname -m)"; exit 2 ;;
esac

MANIFEST="$REPO/build/copilot-runtime/manifests/$RID.txt"
CORE_CACHE="$W/src/Workbench.Core/obj/Release/net10.0/copilot-cli/$VERSION/$PLATFORM"
CLI_CACHE="$W/src/Workbench.Cli/obj/Release/net10.0/copilot-cli/$VERSION/$PLATFORM"
CORE_NATIVE="$W/src/Workbench.Core/bin/Release/net10.0/runtimes/$RID/native"
CLI_NATIVE="$W/src/Workbench.Cli/bin/Release/net10.0/runtimes/$RID/native"
CORE_PROJECT="$W/src/Workbench.Core/Workbench.Core.csproj"
PROBE=copilot-sdk/index.js          # a root asset on every platform
ENTRY=${WRAPPER%-runtime*}${WRAPPER##*-runtime}   # copilot or copilot.exe, the SDK's entry point alias
PROBE_MISSING=copilot-sdk/index.d.ts

manifest_hash() { awk -v p="$1" '$1 == "sha256" { path = $0; sub(/^[^ ]+ [^ ]+ /, "", path); if (path == p) print $2 }' "$MANIFEST"; }

# ---- Clean environment and workflows ------------------------------------------------------------

say "Copilot runtime integrity build tests: RID $RID, sources: $SOURCES, work $WORK"

if env | cut -d= -f1 | grep -iqE '^_?copilot'; then
  say "The environment sets a Copilot* or _Copilot* variable. These tests need a clean environment (names: $(env | cut -d= -f1 | grep -iE '^_?copilot' | tr '\n' ' '))."
  exit 2
fi

# No workflow that builds (runs dotnet) may set a COPILOT_* variable or pass a Copilot* property
# (WB-024b task). Matched, any case: a YAML key (env:), a shell assignment (NAME=..., export, or a
# line written to the step environment file) and an MSBuild property switch (-p:, /p:, -property:).
# Workflows that never run dotnet (the Squad issue workflows) cannot reach a build.
workflow_violations() {
  local file
  for file in "$1"/*.yml "$1"/*.yaml; do
    [ -f "$file" ] && grep -q 'dotnet' "$file" || continue
    grep -nIiE \
      -e '^[[:space:]]*(-[[:space:]]*)?_?copilot[A-Za-z0-9_]*[[:space:]]*:' \
      -e "(^|[[:space:];\"'])(export[[:space:]]+)?_?copilot[A-Za-z0-9_]*=" \
      -e '[-/](p|property):_?copilot' \
      "$file" | sed "s|^|$(basename "$file"):|"
  done
}
found=$(workflow_violations "$REPO/.github/workflows")
if [ -z "$found" ]; then pass "build workflows set no Copilot* variable or property"; else fail "build workflows set Copilot* inputs: $found"; fi
planted="$WORK/planted-workflow"; mkdir -p "$planted"
printf 'env:\n  COPILOT_CLI_DOWNLOAD_BASE_URL: x\nrun: dotnet build\n' > "$planted/a.yml"
printf 'run: dotnet build -p:CopilotSkipCliDownload=true\n' > "$planted/b.yml"
printf 'run: echo "copilot_cli_path=x" >> "$STEP_ENV_FILE" && dotnet build\n' > "$planted/c.yml"
printf 'run: dotnet build\nscript: const COPILOT_COLOR = 1\n' > "$planted/d.yml"
printf 'env:\n  COPILOT_ASSIGN_TOKEN: x\n' > "$planted/e.yml"
if [ "$(workflow_violations "$planted" | wc -l | tr -d ' ')" = "3" ]; then
  pass "workflow scan finds the 3 planted Copilot inputs, ignores a script constant and a workflow that never builds (positive control)"
else
  fail "workflow scan positive control: $(workflow_violations "$planted")"
fi

# Every project file under src/ and tests/ imports the guard itself, so no environment variable or
# global property can remove it (WBRT017, WBRT009). A project that does not import it is a project
# whose build can skip the checks through ImportDirectoryBuildProps/ImportDirectoryBuildTargets.
GUARD_IMPORT='<Import Project="$(MSBuildThisFileDirectory)../../build/copilot-runtime/CopilotRuntimeGuard.targets" />'
missing_guard() {
  local file
  for file in "$@"; do
    grep -qF -- "$GUARD_IMPORT" "$file" || printf '%s\n' "${file#"$REPO"/}"
  done
}
projects=$(find "$REPO/src" "$REPO/tests" -name '*.csproj' -not -path '*/bin/*' -not -path '*/obj/*')
found=$(missing_guard $projects)
if [ -n "$projects" ] && [ -z "$found" ]; then pass "every project file under src/ and tests/ imports CopilotRuntimeGuard.targets"; else fail "project files without the guard import: $found"; fi
planted="$WORK/planted-project"; mkdir -p "$planted"
printf '<Project Sdk="Microsoft.NET.Sdk">\n</Project>\n' > "$planted/NoGuard.csproj"
if [ "$(missing_guard "$planted/NoGuard.csproj" | wc -l | tr -d ' ')" = "1" ]; then
  pass "guard import scan finds a planted project file without the import (positive control)"
else
  fail "guard import scan positive control"
fi

# ---- Work copy ----------------------------------------------------------------------------------

mkdir -p "$W" "$LOGS"
(cd "$REPO" && tar -cf - --exclude=bin --exclude=obj global.json Directory.Build.props Directory.Build.targets Directory.Packages.props .editorconfig build src/Workbench.Core src/Workbench.Cli) | (cd "$W" && tar -xf -)
if [ -f "$REPO/.cache/copilot-runtime/github-copilot-$VERSION-$PLATFORM.tgz" ]; then
  mkdir -p "$W/.cache/copilot-runtime"
  cp "$REPO/.cache/copilot-runtime/github-copilot-$VERSION-$PLATFORM.tgz" "$W/.cache/copilot-runtime/"
fi
cp "$CORE_PROJECT" "$WORK/Workbench.Core.csproj.orig"

(cd "$W" && dotnet restore src/Workbench.Cli/Workbench.Cli.csproj -p:ContinuousIntegrationBuild=true -nologo) > "$LOGS/restore.log" 2>&1 \
  || { cat "$LOGS/restore.log"; say "restore failed"; exit 2; }

SOURCE=Prefetched
LAST_LOG=""

# build <name> [VAR=value ...] -- [dotnet build arguments ...]
build() {
  local name=$1; shift
  local envs=()
  while [ $# -gt 0 ] && [ "$1" != "--" ]; do envs+=("$1"); shift; done
  [ $# -gt 0 ] && shift
  LAST_LOG="$LOGS/$SOURCE-$name.log"
  (cd "$W" && env ${envs[@]+"${envs[@]}"} dotnet build src/Workbench.Cli/Workbench.Cli.csproj -c Release --no-restore -nologo -v:m -nodeReuse:false \
     -p:WorkbenchCopilotRuntimeSource="$SOURCE" "$@") > "$LAST_LOG" 2>&1
}


# expect_pass <description> <command...>
expect_pass() {
  local description=$1; shift
  if "$@"; then pass "$SOURCE: $description"; else fail "$SOURCE: $description (log: $LAST_LOG)"; tail -n 20 "$LAST_LOG"; fi
}

# expect_fail <description> <pattern...> -- <command...>: fails, and the log matches every pattern.
expect_fail() {
  local description=$1; shift
  local patterns=()
  while [ $# -gt 0 ] && [ "$1" != "--" ]; do patterns+=("$1"); shift; done
  shift
  if "$@"; then fail "$SOURCE: $description: the build passed (log: $LAST_LOG)"; return; fi
  local pattern
  for pattern in "${patterns[@]}"; do
    if ! grep -qE -- "$pattern" "$LAST_LOG"; then
      fail "$SOURCE: $description: failed without naming the cause /$pattern/ (log: $LAST_LOG)"; tail -n 20 "$LAST_LOG"; return
    fi
  done
  if grep -q -- "$SENTINEL" "$LAST_LOG"; then fail "$SOURCE: $description: the log shows an environment value"; return; fi
  pass "$SOURCE: $description"
}

check() { # check <description> <test expression...>
  local description=$1; shift
  if "$@"; then pass "$SOURCE: $description"; else fail "$SOURCE: $description"; fi
}

# Moves both projects' runtime caches aside, so a refused build that downloaded or extracted
# anything would leave a new cache directory behind.
hide_caches()    { mv "$CORE_CACHE" "$WORK/core-cache.hidden"; mv "$CLI_CACHE" "$WORK/cli-cache.hidden"; }
restore_caches() { rm -rf "$CORE_CACHE" "$CLI_CACHE"; mv "$WORK/core-cache.hidden" "$CORE_CACHE"; mv "$WORK/cli-cache.hidden" "$CLI_CACHE"; }
none_exist()     { local path; for path in "$@"; do [ -e "$path" ] && return 1; done; return 0; }
no_new_caches()  { none_exist "$CORE_CACHE" "$CLI_CACHE"; }

# refused <description> <patterns...> -- [VAR=value ...] -- [arguments ...]
refused() {
  local description=$1; shift
  local patterns=()
  while [ "$1" != "--" ]; do patterns+=("$1"); shift; done
  shift
  hide_caches
  expect_fail "$description" "${patterns[@]}" -- build "refused-$(printf '%s' "$description" | tr -c 'A-Za-z0-9' '-')" "$@"
  check "$description: nothing downloaded, extracted or copied before failing" no_new_caches
  restore_caches
}

set_core_property() { # adds a property to the work copy's Core project file
  cp "$WORK/Workbench.Core.csproj.orig" "$CORE_PROJECT"
  perl -0pi -e "s#</Project>#  <PropertyGroup><$1>$2</$1></PropertyGroup>\n</Project>#" "$CORE_PROJECT"
}
reset_core_project() { cp "$WORK/Workbench.Core.csproj.orig" "$CORE_PROJECT"; }

for SOURCE in $SOURCES; do
  say ""
  say "== Binary source: $SOURCE"
  rm -rf "$W/src/Workbench.Core/obj/Release" "$W/src/Workbench.Cli/obj/Release" "$W/src/Workbench.Core/bin" "$W/src/Workbench.Cli/bin"
  reset_core_project

  # Positive control for every refusal case below: the same build with no injected input.
  expect_pass "clean build passes both checks (control)" build control-clean --
  [ -d "$CORE_CACHE" ] && [ -d "$CLI_CACHE" ] || { fail "$SOURCE: no runtime cache after the clean build"; continue; }
  rm -rf "$WORK/pristine-cache"; cp -R "$CORE_CACHE" "$WORK/pristine-cache"
  check "Core output matches the manifest for $PROBE" [ "$(sha "$CORE_NATIVE/$PROBE")" = "$(manifest_hash "$PROBE")" ]

  # ---- Refused inputs (requirement 3; requirement 4 for CopilotCliBinaryPath) ----
  refused "environment COPILOT_CLI_DOWNLOAD_BASE_URL" 'WBRT001' 'COPILOT_CLI_DOWNLOAD_BASE_URL' -- \
    "COPILOT_CLI_DOWNLOAD_BASE_URL=https://$SENTINEL.invalid/releases" --
  refused "environment CopilotCliReleaseBaseUrl" 'WBRT001' 'CopilotCliReleaseBaseUrl' -- \
    "CopilotCliReleaseBaseUrl=https://$SENTINEL.invalid/releases" --
  refused "global property CopilotCliReleaseBaseUrl" 'WBRT002' 'CopilotCliReleaseBaseUrl' -- -- \
    "-p:CopilotCliReleaseBaseUrl=https://example.invalid/releases"
  refused "environment _CopilotCliBinaryPath" 'WBRT001' '_CopilotCliBinaryPath' -- \
    "_CopilotCliBinaryPath=$(native_path "$WORK/$SENTINEL-runtime")" --
  refused "environment CopilotCliBinaryPath" 'WBRT001' 'CopilotCliBinaryPath' -- \
    "CopilotCliBinaryPath=$(native_path "$WORK/$SENTINEL-runtime")" --
  refused "global property CopilotSkipCliDownload" 'WBRT002' 'CopilotSkipCliDownload' -- -- "-p:CopilotSkipCliDownload=true"
  refused "environment CopilotSkipCliDownload" 'WBRT001' 'CopilotSkipCliDownload' -- "CopilotSkipCliDownload=true" --
  refused "environment name in lower case (copilotskipclidownload)" 'WBRT001' 'copilotskipclidownload' -- \
    "copilotskipclidownload=true" --
  refused "environment COPILOT_ prefix with a token-like value" 'WBRT001' 'COPILOT_GITHUB_TOKEN' -- "COPILOT_GITHUB_TOKEN=$SENTINEL" --
  refused "global property CopilotCliVersion 1.0.106" 'WBRT002' 'CopilotCliVersion' -- -- "-p:CopilotCliVersion=1.0.106"
  refused "global property _CopilotPlatform" 'WBRT002' '_CopilotPlatform' -- -- "-p:_CopilotPlatform=linux-x64"
  refused "environment IntermediateOutputPath" 'WBRT001' 'IntermediateOutputPath' -- \
    "IntermediateOutputPath=$(native_path "$WORK/alt-obj")/" --
  check "environment IntermediateOutputPath: no cache in the redirected location" [ ! -e "$WORK/alt-obj/copilot-cli" ]
  refused "environment BaseIntermediateOutputPath" 'WBRT001' 'BaseIntermediateOutputPath' -- \
    "BaseIntermediateOutputPath=$(native_path "$WORK/alt-base-obj")/" --
  check "environment BaseIntermediateOutputPath: no cache in the redirected location" [ ! -e "$WORK/alt-base-obj/Release/net10.0/copilot-cli" ]
  refused "global property _MicrosoftAgentsAICopilotSdkVersion" 'WBRT002' '_MicrosoftAgentsAICopilotSdkVersion' -- -- \
    "-p:_MicrosoftAgentsAICopilotSdkVersion=1.0.14"
  printf '<Project />\n' > "$WORK/custom-after.targets"
  refused "environment CustomAfterDirectoryBuildTargets" 'WBRT001' 'CustomAfterDirectoryBuildTargets' -- \
    "CustomAfterDirectoryBuildTargets=$(native_path "$WORK/custom-after.targets")" --
  refused "global property ImportDirectoryBuildTargets=false" 'WBRT009' 'WBRT018' -- -- "-p:ImportDirectoryBuildTargets=false"
  # The guard checks items, not a property, so setting the old marker property changes nothing.
  printf '#!/bin/sh\necho fake\n' > "$WORK/$SENTINEL-runtime"
  refused "global ImportDirectoryBuildTargets=false with the marker _WorkbenchCopilotRuntimeTargetsImported=true and CopilotCliBinaryPath" \
    'WBRT009' 'WBRT018' -- -- "-p:ImportDirectoryBuildTargets=false" "-p:_WorkbenchCopilotRuntimeTargetsImported=true" \
    "-p:CopilotCliBinaryPath=$(native_path "$WORK/$SENTINEL-runtime")"
  check "marker route: the fake runtime was not copied (Core's $ENTRY still matches the manifest)" [ "$(sha "$CORE_NATIVE/$ENTRY")" = "$(manifest_hash "$ENTRY")" ]
  # Environment only (Bishop's route): with both imports switched off in the environment, neither
  # Directory.Build.props nor Directory.Build.targets runs; the guard each project file imports does.
  # The compile basics those files would set come from the environment too.
  ENV_BASICS=(TargetFramework=net10.0 ImplicitUsings=enable Nullable=enable LangVersion=latest)
  refused "environment ImportDirectoryBuildProps=false and ImportDirectoryBuildTargets=false with CopilotCliBinaryPath" \
    'WBRT017' 'WBRT009' 'WBRT018' -- ImportDirectoryBuildProps=false ImportDirectoryBuildTargets=false "${ENV_BASICS[@]}" \
    "CopilotCliBinaryPath=$(native_path "$WORK/$SENTINEL-runtime")" --
  check "environment import route: the fake runtime was not copied (Core's $ENTRY still matches the manifest)" [ "$(sha "$CORE_NATIVE/$ENTRY")" = "$(manifest_hash "$ENTRY")" ]
  refused "environment ImportDirectoryBuildProps=false alone" 'WBRT017' 'WBRT018' -- ImportDirectoryBuildProps=false "${ENV_BASICS[@]}" --
  expect_pass "the same compile basics from the environment, imports left on (control for the environment import route)" \
    build control-env-basics "${ENV_BASICS[@]}" --
  refused "global property WorkbenchCopilotRuntimeSource=Other" 'WBRT004' -- -- "-p:WorkbenchCopilotRuntimeSource=Other"

  # CopilotCliVersion other than 1.0.107 from a project file (not a global property). Only Core's
  # project changes, so only Core must stop before its cache; Workbench.Cli is still clean.
  set_core_property CopilotCliVersion 1.0.106
  hide_caches
  expect_fail "project-file CopilotCliVersion 1.0.106" 'WBRT005' -- build project-file-version --
  check "project-file CopilotCliVersion 1.0.106: Core downloaded and extracted nothing" \
    none_exist "$CORE_CACHE" "$W/src/Workbench.Core/obj/Release/net10.0/copilot-cli/1.0.106"
  restore_caches
  reset_core_project

  # CopilotSkipCliDownload=true from a project file: the SDK would copy nothing.
  set_core_property CopilotSkipCliDownload true
  rm -rf "$CORE_NATIVE"
  expect_fail "project-file CopilotSkipCliDownload=true with nothing copied" 'WBRT016' -- build skip-project-file --
  check "project-file CopilotSkipCliDownload=true: nothing copied into Core's output" [ ! -e "$CORE_NATIVE" ]
  reset_core_project

  expect_pass "control after the refusal cases" build control-after-refusals --

  # Release build (requirement 4): every build here is -c Release, and the Prefetched source is the
  # release path. CopilotCliBinaryPath as a global property, even set to the very path that path
  # computes, is refused. Its control is the clean Release build above.
  refused "Release build with global CopilotCliBinaryPath set to the computed path" 'WBRT002' 'CopilotCliBinaryPath' -- -- \
    "-p:CopilotCliBinaryPath=$(native_path "$CLI_CACHE/prebuilds/$PLATFORM/$WRAPPER")"

  # ---- Tampering, requirement 1 and 5: the obj/ cache, completion marker intact ----
  printf '\n// tampered\n' >> "$CORE_CACHE/$PROBE"
  check "cache tamper keeps the completion marker" [ -f "$CORE_CACHE/.copilot-runtime-complete" ]
  expect_fail "changed file in Core's obj/ cache" 'WBRT010' "changed: $PROBE" -- build cache-changed --
  check "changed cache file: the SDK did not copy it (Core output unchanged)" [ "$(sha "$CORE_NATIVE/$PROBE")" = "$(manifest_hash "$PROBE")" ]
  rm -rf "$CORE_CACHE"; cp -R "$WORK/pristine-cache" "$CORE_CACHE"
  expect_pass "changed cache file restored (control)" build cache-changed-control --

  printf 'injected\n' > "$CORE_CACHE/extra-injected.js"
  expect_fail "extra file in Core's obj/ cache" 'WBRT010' 'extra: extra-injected.js' -- build cache-extra --
  check "extra cache file: not copied to Core's output" [ ! -e "$CORE_NATIVE/extra-injected.js" ]
  rm -f "$CORE_CACHE/extra-injected.js"
  expect_pass "extra cache file removed (control)" build cache-extra-control --

  rm -f "$CORE_CACHE/$PROBE_MISSING"
  expect_fail "missing file in Core's obj/ cache" 'WBRT010' "missing: $PROBE_MISSING" -- build cache-missing --
  rm -rf "$CORE_CACHE"; cp -R "$WORK/pristine-cache" "$CORE_CACHE"
  expect_pass "missing cache file restored (control)" build cache-missing-control --

  # ---- Tampering, requirement 2: a referencing project's bin/ ----
  # The SDK deletes and copies again the assets it listed in .copilot-runtime-assets on every build,
  # but copies the entry point with SkipUnchangedFiles (and Core's content arrives PreserveNewest).
  # A change that keeps the size and the source's timestamp therefore survives the copy; only the
  # output check sees it.
  flip_byte "$CLI_NATIVE/$ENTRY"
  touch -r "$CLI_CACHE/prebuilds/$PLATFORM/$WRAPPER" "$CLI_NATIVE/$ENTRY"
  expect_fail "changed $ENTRY in Workbench.Cli bin/ (same size and time)" 'WBRT011' 'Workbench\.Cli' "changed: $ENTRY" -- build bin-changed --
  check "changed $ENTRY: the tampered file was still in place when the check ran" [ "$(sha "$CLI_NATIVE/$ENTRY")" != "$(manifest_hash "$ENTRY")" ]
  rm -f "$CLI_NATIVE/$ENTRY"
  expect_pass "changed bin file removed and copied again (control)" build bin-changed-control --

  printf 'injected\n' > "$CLI_NATIVE/extra-injected.dylib"
  expect_fail "extra file in Workbench.Cli bin/" 'WBRT011' 'Workbench\.Cli' 'extra: extra-injected.dylib' -- build bin-extra --
  rm -f "$CLI_NATIVE/extra-injected.dylib"
  expect_pass "extra bin file removed (control)" build bin-extra-control --

done

say ""
say "Passed: $PASSED  Failed: $FAILED  (logs in $LOGS)"
if [ "$FAILED" -gt 0 ]; then
  say "Failures:$FAILURES"
  exit 1
fi
