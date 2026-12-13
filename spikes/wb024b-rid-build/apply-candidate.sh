#!/bin/bash
# WB-024b spike (#132): applies the candidate build change to a COPY of the source tree (for
# example a `git archive` of PR #138's branch), never to a working checkout. Then regenerates
# the lock files, because adding RuntimeIdentifiers changes them (NU1004 in locked mode otherwise).
# Usage: spikes/wb024b-rid-build/apply-candidate.sh <tree-copy>
set -eu
T=$(cd "${1:?tree copy}" && pwd)
[ -d "$T/.git" ] && { echo "refusing: $T is a git checkout; pass a copy" >&2; exit 2; }
for p in App Cli; do
  f=$T/src/Workbench.$p/Workbench.$p.csproj
  grep -q '<RuntimeIdentifiers>' "$f" && continue
  python3 - "$f" <<'EOF'
import sys
p = sys.argv[1]
s = open(p).read()
add = '''  <!-- WB-024b candidate: RID-specific output, so NuGet natives land in the app root and
       runtimes/<rid>/native/ holds only the Copilot runtime. -->
  <PropertyGroup>
    <RuntimeIdentifiers>osx-arm64;linux-x64;win-x64</RuntimeIdentifiers>
    <RuntimeIdentifier Condition="'$(RuntimeIdentifier)' == ''">$(NETCoreSdkPortableRuntimeIdentifier)</RuntimeIdentifier>
    <SelfContained>false</SelfContained>
  </PropertyGroup>

'''
i = s.index('  <ItemGroup>')
open(p, 'w').write(s[:i] + add + s[i:])
EOF
done
cd "$T" && dotnet restore Workbench.sln --force-evaluate
