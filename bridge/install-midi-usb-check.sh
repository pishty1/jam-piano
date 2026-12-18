#!/bin/sh
set -eu
bridge_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
label=local.jam.piano.midi-usb
agents_dir="$HOME/Library/LaunchAgents"
mkdir -p "$agents_dir"
plist="$agents_dir/$label.plist"
/usr/bin/python3 - "$plist" "$label" "$bridge_dir" <<'PY'
import plistlib
import sys
from pathlib import Path

plist, label, directory = sys.argv[1:]
Path(plist).write_bytes(plistlib.dumps({
    "Label": label,
    "ProgramArguments": ["/bin/sh", f"{directory}/check-midi-usb.sh"],
    "RunAtLoad": True,
    "StartInterval": 5,
}))
PY
domain="gui/$(id -u)"
if launchctl print "$domain/$label" >/dev/null 2>&1; then
    launchctl bootout "$domain/$label"
fi
launchctl bootstrap "$domain" "$plist"
