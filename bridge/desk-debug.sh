#!/bin/sh
# Run "on" while debugging a USB-connected Quest. "off" restores headset sleep.
set -eu
action=${1:-}
case "$action" in on|off) ;; *) echo "Usage: desk-debug.sh on|off" >&2; exit 2;; esac
adb_bin=${ADB:-$(command -v adb || true)}
for candidate in "$HOME/Library/Android/sdk/platform-tools/adb" /Applications/Unity/Hub/Editor/*/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb; do
    if [ -z "$adb_bin" ] && [ -x "$candidate" ]; then adb_bin=$candidate; fi
done
[ -n "$adb_bin" ] || { echo "Set ADB to the platform-tools adb executable." >&2; exit 1; }
serial=${ANDROID_SERIAL:-$("$adb_bin" -d get-serialno)}
device() { "$adb_bin" -s "$serial" shell "$@"; }
state_dir="${TMPDIR:-/tmp}/jam-piano-desk-$serial"
if [ "$action" = off ]; then
    if command -v launchctl >/dev/null 2>&1; then launchctl remove "local.jam.questpiano.desk-$serial" 2>/dev/null || true; fi
    rm -f "$state_dir/active"
    device am broadcast -a com.oculus.vrpowermanager.automation_disable
    if [ -f "$state_dir/power" ]; then
        original=$(cat "$state_dir/power")
        if [ "$original" = null ]; then device settings delete global stay_on_while_plugged_in
        else device settings put global stay_on_while_plugged_in "$original"; fi
        rm -f "$state_dir/power"
    fi
    exit
fi

mkdir -p "$state_dir"
if [ ! -f "$state_dir/power" ]; then device settings get global stay_on_while_plugged_in | tr -d '\r' > "$state_dir/power"; fi
token=$$
echo "$token" > "$state_dir/active"
device settings put global stay_on_while_plugged_in 3
device input keyevent KEYCODE_WAKEUP
# Refresh the developer proximity override only while this USB session is active.
while [ "$(cat "$state_dir/active" 2>/dev/null || true)" = "$token" ]; do
    device am broadcast -a com.oculus.vrpowermanager.prox_close >/dev/null
    sleep 180
done
