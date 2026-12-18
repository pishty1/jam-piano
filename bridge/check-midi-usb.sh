#!/bin/sh
# Called periodically by the Mac user's LaunchAgent.
set -eu
adb_bin=${ADB:-$(command -v adb || true)}
for candidate in "$HOME/Library/Android/sdk/platform-tools/adb" /Applications/Unity/Hub/Editor/*/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb; do
    if [ -z "$adb_bin" ] && [ -x "$candidate" ]; then adb_bin=$candidate; fi
done
[ -n "$adb_bin" ] || exit 0
devices=$("$adb_bin" devices -l) || exit 1
printf '%s\n' "$devices" | awk '$2 == "device" && /usb:/ && / model:Quest[^ ]*/ {print $1}' |
while IFS= read -r serial; do
    routes=$("$adb_bin" -s "$serial" reverse --list) || continue
    if ! printf '%s\n' "$routes" | awk '$2 == "tcp:39473" && $3 == "tcp:39473" {found=1} END {exit !found}'; then
        "$adb_bin" -s "$serial" reverse tcp:39473 tcp:39473
    fi
done
