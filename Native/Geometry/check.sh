#!/bin/bash
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
cache=${JAM_GEOMETRY_CACHE:-/tmp/jam-geometry-opencv}
src="$cache/opencv-4.12.0"
inc=();for m in core imgproc flann calib3d features2d;do inc+=("-I$src/modules/$m/include");done
clang++ -std=c++17 -O2 -arch arm64 -mmacosx-version-min=13.4 "${inc[@]}" -I"$cache/mac" "$here/check.cpp" \
 -L"$here/../../Assets/Plugins/macOS" -ljam_geometry -L"$cache/mac/lib" -lopencv_calib3d -lopencv_features2d -lopencv_flann -lopencv_imgproc -lopencv_core \
 -lz -framework CoreFoundation -framework Accelerate -Wl,-rpath,"$here/../../Assets/Plugins/macOS" -o "$cache/check"
"$cache/check"
clang++ -std=c++17 -O2 -arch arm64 -mmacosx-version-min=13.4 "$here/white_check.cpp" \
 -L"$here/../../Assets/Plugins/macOS" -ljam_geometry -Wl,-rpath,"$here/../../Assets/Plugins/macOS" -o "$cache/check-white"
"$cache/check-white"
