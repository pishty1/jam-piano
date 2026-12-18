#!/bin/bash
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
for platform in mac android; do
    "$here/opencv.sh" "$platform"
    "$here/link.sh" "$platform"
done
python3 "$here/notices.py"
"$here/check.sh"
