#!/bin/bash
# Offline search-order experiment for GitHub.Copilot.SDK 1.0.29 (WB-024 spike, #24).
# macOS arm64 only (RID below). Builds the probe into a scratch folder, then for each case
# places recorder scripts (they append their own path to a marker file and exit) and lets
# the SDK pick an executable. No real runtime, credential or network is used.
# Usage: spikes/wb024-runtime-folder/run.sh
set -u
E=$(mktemp -d "${TMPDIR:-/tmp}/wb024-spike.XXXXXX")
OUT=$E/out
dotnet build "$(cd "$(dirname "$0")" && pwd)/Wb024.RuntimeFolder.csproj" -o "$OUT" >/dev/null || exit 1
export MARKER=$E/marker.txt
unset COPILOT_CLI_PATH COPILOT_SDK_DEFAULT_CONNECTION
RID=osx-arm64

mkrec() { # $1 = path of recorder
  mkdir -p "$(dirname "$1")"
  printf '#!/bin/sh\necho "STARTED $0" >> "%s"\nexit 3\n' "$MARKER" > "$1"
  chmod +x "$1"
}
clean() { rm -rf "$OUT/runtimes" "$OUT/prebuilds" "$OUT/copilot-runtime" "$OUT/copilot" "$OUT/runtime.node" "$OUT/copilot-runtime-dir" "$E/alt" "$MARKER"; }
run() { # $1 = case name, rest = program args
  local name=$1; shift
  echo "=== $name"
  (cd "$OUT" && ./Exp "$@" 2>&1 | grep -E 'RESULT|BaseDirectory|RID=' | sed "s#$E#<E>#g")
  if [ -f "$MARKER" ]; then sed "s#$E#<E>#g" "$MARKER"; else echo "marker: absent"; fi
}

clean; mkrec "$OUT/runtimes/$RID/native/copilot-runtime"; echo x > "$OUT/runtimes/$RID/native/runtime.node"
run "1 baseline: runtimes/<rid>/native/copilot-runtime + runtime.node"

clean; mkdir -p "$OUT/copilot-runtime-dir"; mkrec "$OUT/copilot-runtime-dir/copilot-runtime"; echo x > "$OUT/copilot-runtime-dir/runtime.node"
run "2 own folder <base>/copilot-runtime-dir only"

clean; mkrec "$OUT/copilot-runtime"; echo x > "$OUT/runtime.node"
run "3 app base folder only"

clean
rm -rf "$E"
for d in runtimes/osx/native runtimes/unix/native runtimes/any/native runtimes/osx-arm64 runtimes/$RID/native/prebuilds/darwin-arm64 prebuilds/darwin-arm64 runtimes/$RID/lib/net10.0; do
  mkrec "$OUT/$d/copilot-runtime"; echo x > "$OUT/$d/runtime.node"
done
run "4 RID fallbacks and prebuilds folders only"

clean; mkrec "$OUT/runtimes/$RID/native/Copilot-Runtime"; echo x > "$OUT/runtimes/$RID/native/runtime.node"
run "5 case variant Copilot-Runtime in runtimes/<rid>/native (APFS case-insensitive)"

clean; mkrec "$OUT/runtimes/$RID/native/copilot-runtime.exe"; echo x > "$OUT/runtimes/$RID/native/runtime.node"
run "6 copilot-runtime.exe on macOS"

clean; mkrec "$OUT/runtimes/$RID/native/copilot"; touch "$OUT/runtimes/$RID/native/.copilot-explicit-cli"
run "7 explicit-cli marker: copilot + .copilot-explicit-cli, no copilot-runtime/runtime.node"

clean; mkrec "$OUT/runtimes/$RID/native/copilot-runtime"; : > "$OUT/runtimes/$RID/native/runtime.node"
run "8 empty runtime.node"

clean; mkrec "$OUT/runtimes/$RID/native/copilot-runtime"; echo x > "$OUT/runtimes/$RID/native/runtime.node"
mkdir -p "$E/alt"; mkrec "$E/alt/runtimes/$RID/native/copilot-runtime"; echo x > "$E/alt/runtimes/$RID/native/runtime.node"
run "9 AppContext APP_CONTEXT_BASE_DIRECTORY set to <E>/alt/ (process-wide)" setbase "$E/alt/"

clean; mkrec "$OUT/runtimes/$RID/native/real-runtime"; echo x > "$OUT/runtimes/$RID/native/runtime.node"
mkdir -p "$E/alt"; mkrec "$E/alt/copilot-runtime"
ln -s "$E/alt/copilot-runtime" "$OUT/runtimes/$RID/native/copilot-runtime"
run "10 symlink runtimes/<rid>/native/copilot-runtime -> outside file"
clean
rm -rf "$E"
