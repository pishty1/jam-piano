#!/bin/bash
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
cache=${JAM_GEOMETRY_CACHE:-/tmp/jam-geometry-opencv}
src="$cache/opencv-4.12.0"
inc=(); for module in core imgproc flann features2d calib3d; do inc+=("-I$src/modules/$module/include"); done
flags=(-std=c++17 -O2 -fvisibility=hidden -fvisibility-inlines-hidden -fPIC -ffunction-sections -fdata-sections)
libs=(-lopencv_calib3d -lopencv_features2d -lopencv_imgproc -lopencv_flann -lopencv_core)
case "${1:?pass mac or android}" in
mac)
 out=${JAM_GEOMETRY_OUT:-"$here/../../Assets/Plugins/macOS/libjam_geometry.dylib"}
 clang++ "${flags[@]}" -arch arm64 -mmacosx-version-min=13.4 -dynamiclib -Wl,-dead_strip -Wl,-exported_symbols_list,"$here/exports-mac.txt" \
   -Wl,-install_name,@rpath/libjam_geometry.dylib "${inc[@]}" "-I$cache/mac" "$here/geometry.cpp" "$here/white.cpp" "$here/canny_seams.cpp" "-L$cache/mac/lib" "${libs[@]}" -lz -framework Accelerate -framework CoreFoundation -o "$out"
 ;;
android)
 out=${JAM_GEOMETRY_OUT:-"$here/../../Assets/Plugins/Android/arm64-v8a/libjam_geometry.so"}
 unity=${UNITY_ANDROID_PLAYER:-/Applications/Unity/Hub/Editor/6000.3.28f1/PlaybackEngines/AndroidPlayer}
 ndk=${ANDROID_NDK_ROOT:-$unity/NDK}; tool="$ndk/toolchains/llvm/prebuilt/darwin-x86_64/bin"
 "$tool/aarch64-linux-android29-clang++" "${flags[@]}" -shared -static-libstdc++ -Wl,-z,defs,-z,max-page-size=16384,--gc-sections,--exclude-libs,ALL,-soname,libjam_geometry.so \
   "${inc[@]}" "-I$cache/android" "$here/geometry.cpp" "$here/white.cpp" "$here/canny_seams.cpp" "-L$cache/android/lib/arm64-v8a" -Wl,--start-group "${libs[@]}" \
   "$cache/android/3rdparty/lib/arm64-v8a/libcpufeatures.a" -Wl,--end-group -lz -ldl -llog -o "$out"
 "$tool/llvm-strip" --strip-unneeded "$out"
 ;;
*) exit 2;;
esac
