#!/bin/sh
set -eu
bridge_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
port=${1:-39473}
case "$port" in ''|*[!0-9]*) echo "Expected a TCP port from 1 to 65535" >&2; exit 2;; esac
if [ "$port" -lt 1 ] || [ "$port" -gt 65535 ]; then
    echo "Expected a TCP port from 1 to 65535" >&2
    exit 2
fi
if [ "${PIANO_SKIP_REVERSE:-0}" != 1 ]; then
    adb_bin=${ADB:-$(command -v adb || true)}
    for candidate in "$HOME/Library/Android/sdk/platform-tools/adb" /Applications/Unity/Hub/Editor/*/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb; do
        if [ -z "$adb_bin" ] && [ -x "$candidate" ]; then adb_bin=$candidate; fi
    done
    if [ -z "$adb_bin" ] || ! "$adb_bin" reverse "tcp:$port" "tcp:$port"; then
        echo "After connecting the Quest over USB, run: adb reverse tcp:$port tcp:$port" >&2
    fi
fi
exec /usr/bin/xcrun swift "$bridge_dir/PianoMidi.swift" "$port"
