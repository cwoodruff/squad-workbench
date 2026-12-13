#!/bin/bash
# WB-024b spike (#132, #24): does a RID-specific build leave runtimes/<rid>/native/ holding only
# the Copilot runtime, with the Avalonia natives in the app root, and does the app still work?
#
# Usage: spikes/wb024b-rid-build/run.sh <source-tree> [out-dir]
#   <source-tree>  a checkout or `git archive` of a branch where Workbench.Core references
#                  GitHub.Copilot.SDK (PR #138, squad/132-runtime-binary-integrity). main does not
#                  reference the SDK yet, so it has no runtime to place.
#   [out-dir]      defaults to a new folder under $TMPDIR.
#
# Offline apart from NuGet and the pinned runtime archives #138's targets fetch (WB-024b). No live
# Copilot run (WA6): the only "runtime" ever started is a recorder script this script writes.
# Linux run of the probe: set DOCKER_LINUX=1 (needs docker with linux/amd64 emulation and network
# for the image and fontconfig).
set -u
SRC=$(cd "${1:?source tree}" && pwd)
OUT=${2:-$(mktemp -d "${TMPDIR:-/tmp}/wb024b.XXXXXX")}
HERE=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$OUT"
REPORT=$OUT/report.txt
: > "$REPORT"
log() { echo "$*" | tee -a "$REPORT"; }

# Root files that are native (not a managed assembly, not metadata).
root_natives() {
  for f in "$1"/*; do
    [ -f "$f" ] || continue
    case "$f" in *.pdb|*.json|*.xml) continue ;; esac
    if file -b "$f" | grep -q 'Mono/.Net assembly'; then continue; fi
    basename "$f"
  done
}

listing() { # $1 = output folder, $2 = rid
  log "  root natives:"
  root_natives "$1" | sed 's/^/    /' | tee -a "$REPORT"
  log "  runtimes/ subfolders: $( (cd "$1" && ls -d runtimes/*/native 2>/dev/null) | tr '\n' ' ')"
  if [ -n "$2" ] && [ -d "$1/runtimes/$2/native" ]; then
    log "  runtimes/$2/native/ (top level):"
    (cd "$1/runtimes/$2/native" && ls -A) | sed 's/^/    /' | tee -a "$REPORT"
    log "  Avalonia/Skia/HarfBuzz/ANGLE files under runtimes/$2/native/: $( (cd "$1/runtimes/$2/native" && ls -A | grep -iE 'skia|harfbuzz|avalonia|glesv2|egl') | tr '\n' ' ')"
  fi
}

build() { # $1 = project dir, $2 = name, $3 = rid or ""
  local o=$OUT/$2-${3:-portable}
  log "=== $2 ${3:-(no RuntimeIdentifier)}"
  if dotnet build "$1" -c Release ${3:+-r $3} -o "$o" > "$o.log" 2>&1; then log "  build: ok"; else log "  build: FAILED (see $o.log)"; tail -5 "$o.log" | tee -a "$REPORT"; return; fi
  grep -hoE 'error WBRT[0-9]+[^[]*' "$o.log" | sort -u | tee -a "$REPORT"
  listing "$o" "${3:-$(dotnet --info | awk '/^ RID:/{print $2}')}"
}

dotnet build "$SRC/src/Workbench.Core/Workbench.Core.csproj" -c Release > "$OUT/core.log" 2>&1 || log "Core build FAILED"
for rid in "" osx-arm64 linux-x64 win-x64; do
  build "$SRC/src/Workbench.App/Workbench.App.csproj" App "$rid"
  build "$SRC/src/Workbench.Cli/Workbench.Cli.csproj" Cli "$rid"
done

# The probe: Avalonia headless with real Skia drawing and HarfBuzz shaping, plus the SDK's lookup.
for rid in osx-arm64 linux-x64 win-x64; do
  log "=== probe $rid"
  dotnet build "$HERE/Wb024b.RidProbe.csproj" -r "$rid" -o "$OUT/probe-$rid" > "$OUT/probe-$rid.log" 2>&1 && log "  build: ok" || log "  build: FAILED"
  listing "$OUT/probe-$rid" "$rid"
done

HOST_RID=$(dotnet --info | awk '/^ RID:/{print $2}')
P=$OUT/probe-$HOST_RID
if [ -x "$P/RidProbe" ]; then
  log "=== probe natives on $HOST_RID"
  (cd "$P" && timeout 120 ./RidProbe natives) 2>&1 | sed "s#$OUT#<OUT>#g" | tee -a "$REPORT"

  # Recorder: a script that appends its own path to a marker file and exits, never a runtime.
  export MARKER=$OUT/marker.txt
  unset COPILOT_CLI_PATH COPILOT_SDK_DEFAULT_CONNECTION
  mkrec() { mkdir -p "$(dirname "$1")"; printf '#!/bin/sh\necho "STARTED $0" >> "%s"\nexit 3\n' "$MARKER" > "$1"; chmod +x "$1"; }
  for case in rid-native root; do
    rm -rf "$P/runtimes/$HOST_RID/native/copilot-runtime" "$P/runtimes/$HOST_RID/native/runtime.node" "$P/copilot-runtime" "$P/runtime.node" "$MARKER"
    if [ "$case" = rid-native ]; then d=$P/runtimes/$HOST_RID/native; else d=$P; fi
    mkrec "$d/copilot-runtime"; echo x > "$d/runtime.node"
    log "=== recorder in ${d#$P/} (case $case)"
    (cd "$P" && timeout 60 ./RidProbe copilot) 2>&1 | grep -E 'RESULT|RID=' | sed "s#$OUT#<OUT>#g" | tee -a "$REPORT"
    if [ -f "$MARKER" ]; then sed "s#$OUT#<OUT>#g" "$MARKER" | tee -a "$REPORT"; else log "marker: absent"; fi
  done
  rm -rf "$P/runtimes/$HOST_RID/native/copilot-runtime" "$P/runtimes/$HOST_RID/native/runtime.node" "$P/copilot-runtime" "$P/runtime.node"
fi

if [ "${DOCKER_LINUX:-0}" = 1 ]; then
  log "=== probe on linux-x64 (docker, linux/amd64): natives, then recorder in runtimes/linux-x64/native"
  L=$OUT/probe-linux-x64
  mkdir -p "$L/runtimes/linux-x64/native"
  printf '#!/bin/sh\necho "STARTED $0" >> /tmp/marker\nexit 3\n' > "$L/runtimes/linux-x64/native/copilot-runtime"
  chmod +x "$L/runtimes/linux-x64/native/copilot-runtime"; echo x > "$L/runtimes/linux-x64/native/runtime.node"
  docker run --rm --platform linux/amd64 -v "$L:/app:ro" mcr.microsoft.com/dotnet/runtime:10.0 \
    sh -c 'apt-get update -qq >/dev/null && apt-get install -y -qq libfontconfig1 >/dev/null 2>&1; cd /app && timeout 120 ./RidProbe natives; timeout 60 ./RidProbe copilot | grep RESULT; cat /tmp/marker 2>/dev/null || echo "marker: absent"' 2>&1 \
    | grep -E 'BaseDirectory|RID=|RESULT|LOADED|STARTED|marker' | tee -a "$REPORT"
  rm -rf "$L/runtimes"
fi
log "report: $REPORT"
