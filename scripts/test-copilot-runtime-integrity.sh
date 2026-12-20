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
CLI_CACHE="$W/src/Workbench.Cli/obj/Release/net10.0/$RID/copilot-cli/$VERSION/$PLATFORM"   # Cli is RID-specific; Core is not
CORE_NATIVE="$W/src/Workbench.Core/bin/Release/net10.0/runtimes/$RID/native"
CLI_NATIVE="$W/src/Workbench.Cli/bin/Release/net10.0/$RID/runtimes/$RID/native"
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

# Every project file in the repository imports the guard itself, so no environment variable or
# global property can remove it (WBRT017, WBRT009); the build also refuses a project that is or
# references Workbench.Core without it (WBRT019, tested below). The scan covers every *.*proj file
# except under spikes/: spikes are throwaway programs outside Workbench.sln (spec 2.19) with their own
# Directory.Build.props, and ADR-0004 lists them as a route the build checks do not cover. XML
# comments are removed first, so a commented-out import does not count, and the import must have no
# Condition attribute.
GUARD_IMPORT_RE='<Import[[:space:]]+Project="\$\(MSBuildThisFileDirectory\)(\.\./)+build/copilot-runtime/CopilotRuntimeGuard\.targets"[[:space:]]*/>'
project_files() { # project_files <root>: every *.*proj file, except spikes/, bin/, obj/, .git/ and the work directory
  find "$1" \( -path "$1/spikes" -o -path "$1/.git" -o -path "$WORK" -o -name bin -o -name obj -o -name node_modules \) -prune \
    -o -type f -name '*.*proj' -print | sort
}
missing_guard() { # missing_guard <root> <file...>: prints each file (relative to root) without an active guard import
  local root=$1 file; shift
  for file in "$@"; do
    perl -0pe 's/<!--.*?-->//gs' "$file" | grep -qE -- "$GUARD_IMPORT_RE" || printf '%s\n' "${file#"$root"/}"
  done
}
projects=$(project_files "$REPO")
found=$(missing_guard "$REPO" $projects)
if [ -n "$projects" ] && [ -z "$found" ]; then
  pass "every project file outside spikes/ imports CopilotRuntimeGuard.targets ($(printf '%s\n' "$projects" | wc -l | tr -d ' ') files)"
else
  fail "project files without the guard import: $found"
fi
planted="$WORK/planted-project"
mkdir -p "$planted/src/A" "$planted/src/F" "$planted/tools/B" "$planted/tools/C" "$planted/spikes/S" "$planted/src/A/bin" "$planted/benchmarks/D"
GUARD_LINE='<Import Project="$(MSBuildThisFileDirectory)../../build/copilot-runtime/CopilotRuntimeGuard.targets" />'
printf '<Project Sdk="Microsoft.NET.Sdk">\n  <!-- %s -->\n  %s\n</Project>\n' "$GUARD_LINE" "$GUARD_LINE" > "$planted/src/A/A.csproj"
printf '<Project Sdk="Microsoft.NET.Sdk">\n</Project>\n' > "$planted/tools/B/B.csproj"
printf '<Project Sdk="Microsoft.NET.Sdk">\n  <!--\n  %s\n  -->\n</Project>\n' "$GUARD_LINE" > "$planted/tools/C/C.fsproj"
printf '<Project Sdk="Microsoft.NET.Sdk">\n  <!-- %s -->\n</Project>\n' "$GUARD_LINE" > "$planted/benchmarks/D/D.vbproj"
printf '<Project Sdk="Microsoft.NET.Sdk">\n  <Import Project="$(MSBuildThisFileDirectory)../../build/copilot-runtime/CopilotRuntimeGuard.targets" Condition="false" />\n</Project>\n' > "$planted/src/F/F.csproj"
printf '<Project Sdk="Microsoft.NET.Sdk">\n</Project>\n' > "$planted/spikes/S/S.csproj"
printf '<Project Sdk="Microsoft.NET.Sdk">\n</Project>\n' > "$planted/src/A/bin/Copy.csproj"
expected_missing=$(printf '%s\n' benchmarks/D/D.vbproj src/F/F.csproj tools/B/B.csproj tools/C/C.fsproj)
found=$(missing_guard "$planted" $(project_files "$planted") | sort)
if [ "$found" = "$expected_missing" ]; then
  pass "guard import scan finds planted projects outside src/ and tests/, a commented-out import (one line and multi-line) and a conditional import; accepts an active import next to a commented one; skips spikes/ and bin/ (positive control)"
else
  fail "guard import scan positive control: found [$(printf '%s' "$found" | tr '\n' ' ')], expected [$(printf '%s' "$expected_missing" | tr '\n' ' ')]"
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

# Two projects outside src/ and tests/ for the WBRT019 tests: Workbench.Probe references Core
# directly, Workbench.Probe2 reaches it only through Workbench.Probe.
PROBE_PROJECT=tools/Workbench.Probe/Workbench.Probe.csproj
PROBE2_PROJECT=tools/Workbench.Probe2/Workbench.Probe2.csproj
PROBE_NATIVE="$W/tools/Workbench.Probe/bin/Release/net10.0/$RID/runtimes/$RID/native"
PROBE2_NATIVE="$W/tools/Workbench.Probe2/bin/Release/net10.0/$RID/runtimes/$RID/native"
write_probe() { # write_probe <project path> <project reference> <guard|no-guard> [rid|no-rid, default rid]
  mkdir -p "$(dirname "$W/$1")"
  {
    printf '<Project Sdk="Microsoft.NET.Sdk">\n'
    printf '  <ItemGroup>\n    <ProjectReference Include="%s" />\n  </ItemGroup>\n' "$2"
    [ "${4:-rid}" = rid ] && printf '  <Import Project="$(MSBuildThisFileDirectory)../../build/copilot-runtime/RidSpecific.props" />\n'
    [ "$3" = guard ] && printf '  <Import Project="$(MSBuildThisFileDirectory)../../build/copilot-runtime/CopilotRuntimeGuard.targets" />\n'
    printf '</Project>\n'
  } > "$W/$1"
}
write_probe "$PROBE_PROJECT" ../../src/Workbench.Core/Workbench.Core.csproj no-guard
write_probe "$PROBE2_PROJECT" ../Workbench.Probe/Workbench.Probe.csproj no-guard
restore_probes() {
  (cd "$W" && dotnet restore "$PROBE2_PROJECT" -nologo) > "$LOGS/restore-probes.log" 2>&1 \
    || { cat "$LOGS/restore-probes.log"; say "restore of the probe projects failed"; exit 2; }
}
restore_probes

SOURCE=Prefetched
LAST_LOG=""

# build <name> [VAR=value ...] -- [dotnet build arguments ...]
build() {
  local name=$1; shift
  local envs=()
  while [ $# -gt 0 ] && [ "$1" != "--" ]; do envs+=("$1"); shift; done
  [ $# -gt 0 ] && shift
  LAST_LOG="$LOGS/$SOURCE-$name.log"
  (cd "$W" && env ${envs[@]+"${envs[@]}"} dotnet build "${BUILD_PROJECT:-src/Workbench.Cli/Workbench.Cli.csproj}" -c Release --no-restore -nologo -v:m -nodeReuse:false \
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

# ---- Archive source helpers (WBRT020, WBRT022) ----
# The download URL and its timeout are fixed in CopilotRuntime.targets and refused as environment
# variables or global properties, so these cases point the work copy's targets at a server on
# 127.0.0.1 instead. Only the work copy changes, and every case restores it.
ARCHIVE_DIR="$W/.cache/copilot-runtime"
ARCHIVE="$ARCHIVE_DIR/github-copilot-$VERSION-$PLATFORM.tgz"
RUNTIME_TARGETS="$W/build/copilot-runtime/CopilotRuntime.targets"
cp "$RUNTIME_TARGETS" "$WORK/CopilotRuntime.targets.orig"
PYTHON=$(command -v python3 || command -v python || true)
DOWNLOAD_TIMEOUT=5     # seconds, set in the work copy for the stalled-download case
STALL_SECONDS=90       # how long the stalling server holds the connection after the headers
SERVER_START_ATTEMPTS=3    # each attempt is a new server process on a new port chosen by the OS
SERVER_START_TIMEOUT=30    # seconds per attempt; a cold Python start on a Windows runner took over 10 s (#235)
cat > "$WORK/serve-archive.py" <<'PY'
# serve-archive.py <serve|stall> <file> <port-file> <stall-seconds> <ready-token>: answers every GET
# on 127.0.0.1 with <file>. "stall" sends the headers and the first KiB, then holds the connection
# open. GET /__ready answers <ready-token> in both modes, so the harness can tell that this server,
# and not something else on the port, is up and serving.
# The modes "wrongtoken", "noport", "noanswer" and "badport" are faults for the harness's own server
# controls (#235). They run only when WB_SERVER_CONTROL=1, which start_server_once passes only for
# SERVER_CONTROL=1, set inside run_server_control; serve_download, the start used by every real case,
# accepts only serve and stall.
import http.server, os, socket, socketserver, sys, time
mode, path, port_file, stall, token = sys.argv[1], sys.argv[2], sys.argv[3], int(sys.argv[4]), sys.argv[5]
CONTROL_MODES = ("wrongtoken", "noport", "noanswer", "badport")
if mode in CONTROL_MODES and os.environ.get("WB_SERVER_CONTROL") != "1":
    sys.stderr.write("serve-archive.py: mode %r is only for the harness's server controls\n" % mode)
    sys.exit(2)
if mode not in ("serve", "stall") + CONTROL_MODES:
    sys.stderr.write("serve-archive.py: unknown mode %r\n" % mode)
    sys.exit(2)
def write_port(text):
    with open(port_file + ".tmp", "w") as f:
        f.write(text)
    os.replace(port_file + ".tmp", port_file)
def hold():
    while True:
        time.sleep(60)
if mode == "badport":       # a port file that is not a port number
    write_port("not-a-port")
    hold()
if mode == "noanswer":      # a port nothing listens on: bound by this process, then closed
    s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    s.bind(("127.0.0.1", 0))
    free_port = s.getsockname()[1]
    s.close()
    write_port(str(free_port))
    hold()
class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path == "/__ready":
            body = (token + "-wrong" if mode == "wrongtoken" else token).encode()
            self.send_response(200)
            self.send_header("Content-Type", "text/plain")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)
            return
        with open(path, "rb") as f:
            data = f.read()
        self.send_response(200)
        self.send_header("Content-Type", "application/octet-stream")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        if mode == "stall":
            self.wfile.write(data[:1024])
            self.wfile.flush()
            time.sleep(stall)
            return
        self.wfile.write(data)
    def log_message(self, *args):
        pass
# socketserver, not http.server.HTTPServer, which looks up the host name and can wait on DNS.
class Server(socketserver.ThreadingMixIn, socketserver.TCPServer):
    daemon_threads = True
server = Server(("127.0.0.1", 0), Handler)
if mode != "noport":        # noport: serves, but never says where
    write_port(str(server.server_address[1]))
server.serve_forever()
PY
SERVER_PID=""
SERVER_PORT=""
SERVER_ERROR=""      # why the last start_server or point_download_at failed
SERVER_RUNS=0        # numbers the server logs: $LOGS/server-<tag><n>.log
SERVER_LOG_TAG=""    # set by each server control, so its logs keep their own names
SERVER_CONTROL=0     # 1 only inside run_server_control: lets the server run its fault modes
stop_server() { # stops only the server this script started
  if [ -n "$SERVER_PID" ]; then kill "$SERVER_PID" 2>/dev/null; wait "$SERVER_PID" 2>/dev/null; fi
  SERVER_PID=""
}
trap stop_server EXIT
server_log_tail() { # server_log_tail <log>: the last lines of the server's stderr, on one line
  local text
  text=$(tail -n 3 "$1" 2>/dev/null | tr '\r\n' '  ' | cut -c1-300)
  printf '%s' "${text:-no output}"
}
probe_server() { # probe_server <port> <token>: the server on <port> answers GET /__ready with <token>
  local url="http://127.0.0.1:$1/__ready" body
  if command -v curl >/dev/null 2>&1; then
    body=$(curl -s --noproxy '*' --max-time 5 "$url" 2>/dev/null)
  else
    body=$("$PYTHON" -c 'import sys, urllib.request
opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
sys.stdout.write(opener.open(sys.argv[1], timeout=5).read().decode())' "$url" 2>/dev/null)
  fi
  [ "$body" = "$2" ]
}
start_server_once() { # start_server_once <mode> <file> <log>: one server process, ready or stopped
  local token="wb-ready-$RANDOM$RANDOM" deadline status port=""
  rm -f "$WORK/server.port" "$WORK/server.port.tmp"
  SERVER_PORT=""
  WB_SERVER_CONTROL=$SERVER_CONTROL "$PYTHON" "$(native_path "$WORK/serve-archive.py")" "$1" "$(native_path "$2")" "$(native_path "$WORK/server.port")" "$STALL_SECONDS" "$token" 2>"$3" &
  SERVER_PID=$!
  deadline=$((SECONDS + SERVER_START_TIMEOUT))
  while :; do
    if ! kill -0 "$SERVER_PID" 2>/dev/null; then
      wait "$SERVER_PID" 2>/dev/null; status=$?
      SERVER_PID=""
      SERVER_ERROR="the server exited with status $status before it answered (stderr: $(server_log_tail "$3"))"
      return 1
    fi
    if [ -z "$port" ] && [ -s "$WORK/server.port" ]; then
      port=$(cat "$WORK/server.port" 2>/dev/null)
      if ! [[ $port =~ ^[0-9]+$ ]]; then
        stop_server
        SERVER_ERROR="the server reported an unreadable port"
        return 1
      fi
    fi
    if [ -n "$port" ] && probe_server "$port" "$token"; then SERVER_PORT=$port; return 0; fi
    if [ "$SECONDS" -ge "$deadline" ]; then
      stop_server
      if [ -z "$port" ]; then
        SERVER_ERROR="no port reported within ${SERVER_START_TIMEOUT}s"
      else
        SERVER_ERROR="port $port did not answer the readiness probe within ${SERVER_START_TIMEOUT}s"
      fi
      SERVER_ERROR="$SERVER_ERROR (stderr: $(server_log_tail "$3"))"
      return 1
    fi
    sleep 0.2
  done
}
start_server() { # start_server <serve|stall> <file>: sets SERVER_PORT once the server answers, or SERVER_ERROR
  local attempt reasons=""
  for attempt in $(seq 1 "$SERVER_START_ATTEMPTS"); do
    SERVER_RUNS=$((SERVER_RUNS + 1))
    if start_server_once "$1" "$2" "$LOGS/server-$SERVER_LOG_TAG$SERVER_RUNS.log"; then
      [ "$attempt" -eq 1 ] || say "  [info] $SOURCE: local server answered on attempt $attempt after: $reasons"
      return 0
    fi
    reasons="${reasons:+$reasons; }attempt $attempt: $SERVER_ERROR"
  done
  SERVER_ERROR="$SERVER_START_ATTEMPTS attempts failed: $reasons"
  return 1
}
point_download_at() { # point_download_at <port>: the work copy downloads from the local server, with a short timeout
  cp "$WORK/CopilotRuntime.targets.orig" "$RUNTIME_TARGETS"
  perl -pi -e "s#<_WorkbenchCopilotReleaseUrl>[^<]*<#<_WorkbenchCopilotReleaseUrl>http://127.0.0.1:$1/v$VERSION<#; s#<_WorkbenchCopilotDownloadTimeoutSeconds>[^<]*<#<_WorkbenchCopilotDownloadTimeoutSeconds>$DOWNLOAD_TIMEOUT<#" "$RUNTIME_TARGETS"
  grep -q "<_WorkbenchCopilotReleaseUrl>http://127.0.0.1:$1/" "$RUNTIME_TARGETS" \
    && grep -q "<_WorkbenchCopilotDownloadTimeoutSeconds>$DOWNLOAD_TIMEOUT<" "$RUNTIME_TARGETS" \
    || { SERVER_ERROR="the release URL or download timeout in the work copy's CopilotRuntime.targets was not replaced"; return 1; }
}
serve_download() { # serve_download <serve|stall> <file>: a ready local server and the work copy pointed at it
  case "$1" in
    serve|stall) ;;
    *) SERVER_ERROR="serve_download: mode '$1' is not a download mode"; return 1 ;;
  esac
  start_server "$1" "$2" && point_download_at "$SERVER_PORT"
}

# ---- Server controls (#235) ----
# Each start guard must fail closed: a fault makes start_server fail with the guard's own reason and
# leaves no server running. Each control runs in a subshell with its own time limit, so a guard that
# stops failing shows up as a failed check, not a hung run. The subshell stops its own server on exit.
run_server_control() { # run_server_control <limit-seconds> <tag> <function...>
  local limit=$1 tag=$2 pid status started=$SECONDS waited=0; shift 2
  (
    trap stop_server EXIT
    trap 'exit 124' TERM
    SERVER_CONTROL=1
    SERVER_LOG_TAG="control-$tag-"
    "$@"
  ) &
  pid=$!
  while kill -0 "$pid" 2>/dev/null && [ $((SECONDS - started)) -lt "$limit" ]; do sleep 0.2; done
  if kill -0 "$pid" 2>/dev/null; then
    kill -TERM "$pid" 2>/dev/null
    while kill -0 "$pid" 2>/dev/null && [ "$waited" -lt 50 ]; do sleep 0.2; waited=$((waited + 1)); done
    kill -0 "$pid" 2>/dev/null && kill -KILL "$pid" 2>/dev/null
    wait "$pid" 2>/dev/null
    say "    $tag: still running after its ${limit}s limit; stopped"
    return 1
  fi
  wait "$pid"; status=$?
  return "$status"
}
# start_rejected <mode> <SERVER_ERROR pattern>: start_server fails with that reason and leaves no server.
start_rejected() {
  local started=0
  if start_server "$1" "$WORK/archive.good"; then started=1; fi
  if [ "$started" -eq 0 ] && [ -z "$SERVER_PID" ] && [ -z "$SERVER_PORT" ] && [[ $SERVER_ERROR == $2 ]]; then return 0; fi
  say "    $1: started=$started pid=${SERVER_PID:-none} port=${SERVER_PORT:-none} error=${SERVER_ERROR:-none}"
  return 1
}
# A server that exits must be reported with its status and stderr, on every attempt.
control_server_exits() {
  SERVER_START_ATTEMPTS=2 SERVER_START_TIMEOUT=5
  start_rejected broken "2 attempts failed: attempt 1: the server exited with status 2*unknown mode*attempt 2: the server exited with status 2*"
}
# The readiness token: a listener that answers /__ready with another token is not this server.
control_wrong_token() {
  SERVER_START_ATTEMPTS=1 SERVER_START_TIMEOUT=8
  start_rejected wrongtoken "1 attempts failed: attempt 1: port [0-9]* did not answer the readiness probe within 8s*"
}
# The start deadline: a server that never reports a port.
control_no_port() {
  SERVER_START_ATTEMPTS=1 SERVER_START_TIMEOUT=2
  start_rejected noport "1 attempts failed: attempt 1: no port reported within 2s*"
}
# The start deadline: a port that never answers the probe.
control_no_answer() {
  SERVER_START_ATTEMPTS=1 SERVER_START_TIMEOUT=8
  start_rejected noanswer "1 attempts failed: attempt 1: port [0-9]* did not answer the readiness probe within 8s*"
}
# The port check: a port file that is not a number is refused at once, not probed.
control_bad_port() {
  SERVER_START_ATTEMPTS=1 SERVER_START_TIMEOUT=8
  start_rejected badport "1 attempts failed: attempt 1: the server reported an unreadable port"
}
# The fault modes are out of reach of the real cases: the server refuses them without
# SERVER_CONTROL=1, and serve_download refuses them even with it.
control_modes_gated() {
  SERVER_START_ATTEMPTS=1 SERVER_START_TIMEOUT=8
  local mode
  for mode in wrongtoken noport noanswer badport; do
    SERVER_CONTROL=0
    start_rejected "$mode" "1 attempts failed: attempt 1: the server exited with status 2*only for the harness's server controls*" || return 1
    SERVER_CONTROL=1
    if serve_download "$mode" "$WORK/archive.good" || [ -n "$SERVER_PID" ] \
      || [[ $SERVER_ERROR != "serve_download: mode '$mode' is not a download mode" ]]; then
      say "    serve_download $mode: pid=${SERVER_PID:-none} error=${SERVER_ERROR:-none}"
      return 1
    fi
  done
}
restore_targets() { cp "$WORK/CopilotRuntime.targets.orig" "$RUNTIME_TARGETS"; }
# No partial download and no lock file left behind (the lock file is deleted when it is released).
no_download_leftovers() { ! ls -a "$ARCHIVE_DIR" | grep -qE '\.download$|^\.lock$'; }

archive_tests() {
  [ -f "$ARCHIVE" ] || { fail "$SOURCE: no archive in $ARCHIVE after the clean build"; return; }
  cp "$ARCHIVE" "$WORK/archive.good"
  cp "$ARCHIVE" "$WORK/archive.tampered"; flip_byte "$WORK/archive.tampered"

  # An archive already in the cache that does not match its committed hash.
  cp "$WORK/archive.tampered" "$ARCHIVE"
  hide_caches
  expect_fail "changed archive in .cache/copilot-runtime/" 'WBRT020' 'the cached archive' -- build archive-cached-changed --
  check "changed cached archive: nothing extracted into a project cache" no_new_caches
  check "changed cached archive: left in place, not replaced or deleted" [ "$(sha "$ARCHIVE")" = "$(sha "$WORK/archive.tampered")" ]
  restore_caches
  cp "$WORK/archive.good" "$ARCHIVE"
  hide_caches
  expect_pass "cached archive restored: both project caches extracted from it (control)" build archive-cached-control --
  check "cached archive restored: Core's cache is complete" [ -f "$CORE_CACHE/.copilot-runtime-complete" ]
  restore_caches

  if [ -z "$PYTHON" ]; then fail "$SOURCE: no python3 or python to serve a local download"; return; fi
  check "local server that exits: reported with its status and stderr, no server left (negative control)" run_server_control 30 exits control_server_exits
  check "local server answering the readiness probe with the wrong token: not taken as ready (negative control)" run_server_control 30 wrong-token control_wrong_token
  check "local server that never reports a port: fails at the start deadline (negative control)" run_server_control 20 no-port control_no_port
  check "local server port that never answers the probe: fails at the start deadline (negative control)" run_server_control 30 no-answer control_no_answer
  check "local server reporting an unreadable port: refused at once (negative control)" run_server_control 20 bad-port control_bad_port
  check "server fault modes: refused outside the server controls and by serve_download (negative control)" run_server_control 60 modes-gated control_modes_gated

  # A downloaded archive that does not match its committed hash.
  rm -f "$ARCHIVE"
  if serve_download serve "$WORK/archive.tampered"; then
    hide_caches
    expect_fail "changed archive downloaded from the release URL" 'WBRT020' 'downloaded from http://127\.0\.0\.1' 'discarded' -- build archive-download-changed --
    check "changed downloaded archive: nothing extracted into a project cache" no_new_caches
    check "changed downloaded archive: not kept in .cache/copilot-runtime/" [ ! -e "$ARCHIVE" ]
    check "changed downloaded archive: no partial download or lock file left" no_download_leftovers
    restore_caches
  else
    fail "$SOURCE: could not start the local server or point the work copy at it: $SERVER_ERROR"
  fi
  stop_server
  if serve_download serve "$WORK/archive.good"; then
    hide_caches
    expect_pass "the matching archive from the same server (control)" build archive-download-control --
    check "matching downloaded archive: kept in .cache/copilot-runtime/" [ "$(sha "$ARCHIVE")" = "$(sha "$WORK/archive.good")" ]
    check "matching downloaded archive: Core's cache is complete" [ -f "$CORE_CACHE/.copilot-runtime-complete" ]
    restore_caches
  else
    fail "$SOURCE: could not start the local server or point the work copy at it: $SERVER_ERROR"
  fi
  stop_server

  # A download that sends its headers and then stalls must time out, not hang the build while it
  # holds the archive lock.
  rm -f "$ARCHIVE"
  if serve_download stall "$WORK/archive.good"; then
    hide_caches
    local started=$SECONDS elapsed
    expect_fail "download that stalls after the headers" 'WBRT022' 'timed out' -- build archive-download-stalled --
    elapsed=$((SECONDS - started))
    check "stalled download: the build gave up in ${elapsed}s (timeout ${DOWNLOAD_TIMEOUT}s; the server stalls ${STALL_SECONDS}s)" [ "$elapsed" -lt 60 ]
    check "stalled download: nothing extracted into a project cache" no_new_caches
    check "stalled download: no archive, partial download or lock file left" eval '[ ! -e "$ARCHIVE" ] && no_download_leftovers'
    restore_caches
  else
    fail "$SOURCE: could not start the local server or point the work copy at it: $SERVER_ERROR"
  fi
  stop_server

  restore_targets
  cp "$WORK/archive.good" "$ARCHIVE"
  expect_pass "control after the archive cases" build control-after-archive --
}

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

  # ---- Requirement 1: a build that copies no runtime fails ----
  # Each of these inputs keeps the SDK's build targets from being imported, so the SDK copies nothing
  # and _CopilotPlatform is empty. They are build-environment routes, out of scope for the build
  # checks (ADR-0004; the adapter's launch-time check in WB-024 covers them), but the output check
  # must still run in every project that is or references Workbench.Core: with no runtime in the
  # output it fails (WBRT014), and with an earlier output it still checks that output (WBRT011).
  mkdir -p "$WORK/empty-nuget-root"
  NO_SDK_ROUTES=(
    "env:ExcludeRestorePackageImports=true"
    "global:-p:ExcludeRestorePackageImports=true"
    "env:ImportProjectExtensionTargets=false"
    "global:-p:ImportProjectExtensionTargets=false"
    "env:NuGetPackageRoot=$(native_path "$WORK/empty-nuget-root")/"
  )
  for route in "${NO_SDK_ROUTES[@]}"; do
    kind=${route%%:*}; value=${route#*:}; name=${value%%=*}; name=${name#-p:}
    if [ "$kind" = env ]; then args=("$value" --); else args=(-- "$value"); fi
    rm -rf "$CORE_NATIVE" "$CLI_NATIVE"
    expect_fail "$kind $name: a build that copies no runtime fails" 'WBRT014' 'Workbench\.Core' -- build "no-sdk-$kind-$name" "${args[@]}"
    check "$kind $name: no runtime in either output" none_exist "$CORE_NATIVE" "$CLI_NATIVE"
    expect_pass "$kind $name: the same build without it copies and verifies the runtime (control)" build "no-sdk-$kind-$name-control" --
    check "$kind $name control: Workbench.Cli output has $ENTRY matching the manifest" [ "$(sha "$CLI_NATIVE/$ENTRY")" = "$(manifest_hash "$ENTRY")" ]
    # With an earlier, verified output in place, the route's build still checks it (WBRT011 comes only
    # from the output check). IncrementalClean removes the runtime files the earlier build wrote, since
    # this build did not write them, so the check reports them missing.
    expect_fail "$kind $name: the output check still runs on an earlier output" 'WBRT011' 'Copilot runtime check \(output\) failed for Workbench\.Core' 'missing: ' -- \
      build "no-sdk-$kind-$name-earlier-output" "${args[@]}"
  done
  expect_pass "control after the no-runtime routes" build control-after-no-sdk --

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

  # On macOS and Linux a backslash is an ordinary file-name character, so a file named
  # copilot-sdk\index.js beside the real copilot-sdk/index.js is a different, extra file. Given the
  # real file's content, it would pass unseen if the check folded the backslash into a separator.
  if [ "$RID" != win-x64 ]; then
    BACKSLASH_NAME='copilot-sdk\index.js'
    cp "$CLI_NATIVE/$PROBE" "$CLI_NATIVE/$BACKSLASH_NAME"
    expect_fail "extra file named copilot-sdk\\index.js in Workbench.Cli bin/ (backslash in the name)" 'WBRT011' 'Workbench\.Cli' 'extra: copilot-sdk\\index\.js' -- build bin-backslash --
    rm -f "$CLI_NATIVE/$BACKSLASH_NAME"
    expect_pass "backslash-named bin file removed (control)" build bin-backslash-control --

    # In the obj/ cache the same name is out of reach: MSBuild's wildcard (used by the SDK's copy and by
    # the check before copy alike) folds it into copilot-sdk/index.js and yields only the real file, so
    # the SDK cannot copy it. What matters is that it never reaches an output, where the check above sees it.
    printf 'injected\n' > "$CORE_CACHE/$BACKSLASH_NAME"
    expect_pass "backslash-named file in Core's obj/ cache: the build copies only the real file" build cache-backslash --
    check "backslash-named cache file: not copied to Core's or Workbench.Cli's output" none_exist "$CORE_NATIVE/$BACKSLASH_NAME" "$CLI_NATIVE/$BACKSLASH_NAME"
    check "backslash-named cache file: Core's $PROBE still matches the manifest" [ "$(sha "$CORE_NATIVE/$PROBE")" = "$(manifest_hash "$PROBE")" ]
    rm -f "$CORE_CACHE/$BACKSLASH_NAME"
  fi

  # ---- The committed archive hash (WBRT020), pre-fetched source only ----
  # The pre-fetched source checks the archive against build/copilot-runtime/archives.sha256 twice:
  # an archive already in .cache/copilot-runtime/, and one it has just downloaded. A mismatch must
  # stop the build before anything is extracted into a project cache.
  if [ "$SOURCE" = Prefetched ]; then
    archive_tests
  fi

  # ---- The build requires the guard import (WBRT019) ----
  # A project outside src/ and tests/ that references Core and forgets the import fails its first
  # normal build, before Core is built or anything is copied into its output.
  write_probe "$PROBE_PROJECT" ../../src/Workbench.Core/Workbench.Core.csproj no-guard
  write_probe "$PROBE2_PROJECT" ../Workbench.Probe/Workbench.Probe.csproj no-guard
  rm -rf "$W/tools/Workbench.Probe/bin" "$W/tools/Workbench.Probe2/bin"
  BUILD_PROJECT=$PROBE_PROJECT expect_fail "tools/ project referencing Core without the guard import" 'WBRT019' 'Workbench\.Probe' -- build probe-no-guard --
  check "tools/ project without the guard: nothing copied into its output" [ ! -e "$PROBE_NATIVE" ]
  write_probe "$PROBE_PROJECT" ../../src/Workbench.Core/Workbench.Core.csproj guard
  BUILD_PROJECT=$PROBE_PROJECT expect_pass "the same tools/ project with the guard import (control)" build probe-guard --
  check "tools/ project with the guard: its output has $ENTRY matching the manifest" [ "$(sha "$PROBE_NATIVE/$ENTRY")" = "$(manifest_hash "$ENTRY")" ]
  # Reaching Core only through another project: caught by the check after Build.
  BUILD_PROJECT=$PROBE2_PROJECT expect_fail "tools/ project referencing Core only through another project, without the guard import" 'WBRT019' 'Workbench\.Probe2' -- build probe2-no-guard --
  write_probe "$PROBE2_PROJECT" ../Workbench.Probe/Workbench.Probe.csproj guard
  BUILD_PROJECT=$PROBE2_PROJECT expect_pass "the same transitive project with the guard import (control)" build probe2-guard --
  check "transitive project with the guard: its output has $ENTRY matching the manifest" [ "$(sha "$PROBE2_NATIVE/$ENTRY")" = "$(manifest_hash "$ENTRY")" ]

  # ---- The build requires the RID-specific import (WBRT031) ----
  # A project that references Core without RidSpecific.props would share runtimes/<rid>/native/ with
  # other packages' natives on Linux and Windows. Both the direct and the transitive project fail.
  write_probe "$PROBE_PROJECT" ../../src/Workbench.Core/Workbench.Core.csproj guard no-rid
  write_probe "$PROBE2_PROJECT" ../Workbench.Probe/Workbench.Probe.csproj guard no-rid
  restore_probes
  rm -rf "$W/tools/Workbench.Probe/bin" "$W/tools/Workbench.Probe2/bin"
  BUILD_PROJECT=$PROBE_PROJECT expect_fail "tools/ project referencing Core without the RID-specific import" 'WBRT031' 'Workbench\.Probe' -- build probe-no-rid --
  check "tools/ project without the RID import: nothing copied into its output" [ ! -d "$W/tools/Workbench.Probe/bin" ]
  write_probe "$PROBE_PROJECT" ../../src/Workbench.Core/Workbench.Core.csproj guard rid
  restore_probes
  BUILD_PROJECT=$PROBE_PROJECT expect_pass "the same tools/ project with the RID-specific import (control)" build probe-rid --
  BUILD_PROJECT=$PROBE2_PROJECT expect_fail "tools/ project referencing Core only through another project, without the RID-specific import" 'WBRT031' 'Workbench\.Probe2' -- build probe2-no-rid --
  write_probe "$PROBE2_PROJECT" ../Workbench.Probe/Workbench.Probe.csproj guard rid
  restore_probes
  BUILD_PROJECT=$PROBE2_PROJECT expect_pass "the same transitive project with the RID-specific import (control)" build probe2-rid --
  check "RID-specific project: the runtime folder holds only the manifest (no Skia, no other package)" [ "$(find "$PROBE2_NATIVE" -type f | wc -l | tr -d ' ')" = "$(grep -c '^sha' "$MANIFEST" | tr -d ' ')" ]

done

say ""
say "Passed: $PASSED  Failed: $FAILED  (logs in $LOGS)"
if [ "$FAILED" -gt 0 ]; then
  say "Failures:$FAILURES"
  exit 1
fi
