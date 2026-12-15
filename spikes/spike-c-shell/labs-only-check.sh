#!/bin/zsh
# H6 labs-only check (issue #43). Run from a normal macOS Terminal (not a sandbox).
# Builds the ad-hoc bundle, registers it, launches it, sends ONLY the Avalonia.Labs.Notifications
# notification (`labscheck`), and prints what to observe. No native send is made: the only native
# calls are read-only (permission state, delivered count).
#
# usage: ./labs-only-check.sh [work-dir]       (default /tmp/spikec-labs)
#        ./labs-only-check.sh reset            (forget permission, unregister, clean up)
set -euo pipefail
here=${0:A:h}
bid=local.spike.workbench-shell-c
lsreg=/System/Library/Frameworks/CoreServices.framework/Frameworks/LaunchServices.framework/Support/lsregister

if [[ ${1:-} == reset ]]; then
  pkill -f 'SpikeC.app/Contents/MacOS/SpikeC' 2>/dev/null || true
  # Resets the notification permission for this one bundle id only.
  tccutil reset All $bid 2>&1 || true
  $lsreg -u /tmp/spikec-labs/SpikeC.app 2>/dev/null || true
  rm -rf /tmp/spikec-labs /tmp/spikec-labs.ctl /tmp/spikec-labs.log
  echo "Reset done. If 'Spike C' is still listed in System Settings > Notifications, select it there"
  echo "and set 'Allow Notifications' off, or remove it; the entry is harmless."
  exit 0
fi

work=${1:-/tmp/spikec-labs}
ctl=/tmp/spikec-labs.ctl
log=/tmp/spikec-labs.log

"$here/make-bundle.sh" "$work" adhoc
$lsreg -f "$work/SpikeC.app"
rm -f "$log" "$ctl"; : > "$ctl"
open -n "$work/SpikeC.app" --args --control "$ctl" --log "$log"
until grep -q "control channel polling" "$log" 2>/dev/null; do sleep 0.5; done
grep -E "labs: NativeNotificationManager|main bundle|bundle" "$log" || true

cat <<'MSG'

About to send ONE notification through Avalonia.Labs.Notifications only.
Before you continue:
  1. System Settings > Notifications > "Spike C": notifications ALLOWED (alerts or banners).
     If "Spike C" is not listed yet, press Enter anyway: the first send may show the permission prompt
     (click Allow), then run `echo "labscheck" >> /tmp/spikec-labs.ctl` once more.
  2. Focus modes / Do Not Disturb off, so a banner is not hidden.
MSG
read -r "?Press Enter to send the Labs-only notification, then WATCH THE SCREEN (top right)... "
echo "labscheck" >> "$ctl"
sleep 6
echo
echo "---- what the app recorded ($log) ----"
grep -E "labs:|check:" "$log" || true
cat <<'MSG'

---- record these three things ----
  A. Banner titled "Spike C" (text "H6 labs-only check") appeared on screen?  YES / NO
  B. 'check: BEFORE permission' and 'check: AFTER permission' lines above (ALLOWED / DENIED / NOT DETERMINED)
  C. 'check: AFTER delivered notifications' count (1 or more = it reached Notification Center)
Also look in Notification Center (click the clock) if you missed the banner.
Optional (H7): click the banner and look for 'labs: NotificationCompleted ... activated=True'.

Quit the app:  echo "quit" >> /tmp/spikec-labs.ctl      Reset:  ./labs-only-check.sh reset
MSG
