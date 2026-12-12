#!/bin/zsh
# Builds an unsigned SpikeC.app around a self-contained publish, so the process has a main bundle
# identifier (Avalonia.Labs.Notifications and UNUserNotificationCenter need one).
#
# usage: ./make-bundle.sh <output-dir> [adhoc]
#   adhoc   also ad-hoc sign the bundle (codesign -s -). Uses no certificate or credential.
set -euo pipefail
here=${0:A:h}
out=${1:?output directory}
mode=${2:-unsigned}
rid=osx-$(uname -m | sed 's/x86_64/x64/')

dotnet publish "$here/SpikeC.Shell.csproj" -c Release -r $rid --self-contained true -o "$out/publish" >/dev/null

app="$out/SpikeC.app"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp -R "$out/publish/." "$app/Contents/MacOS/"
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key><string>local.spike.workbench-shell-c</string>
  <key>CFBundleName</key><string>SpikeC</string>
  <key>CFBundleDisplayName</key><string>Spike C</string>
  <key>CFBundleExecutable</key><string>SpikeC</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>0.0.1</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST

if [[ $mode == adhoc ]]; then
  codesign --force --deep --sign - "$app"
fi
codesign -dv "$app" 2>&1 | sed 's/^/codesign: /' || true
echo "$app"
