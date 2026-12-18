#!/bin/bash
set -euo pipefail
platform=${1:?pass mac or android}
cache=${JAM_GEOMETRY_CACHE:-/tmp/jam-geometry-opencv}
unity=${UNITY_ANDROID_PLAYER:-/Applications/Unity/Hub/Editor/6000.3.28f1/PlaybackEngines/AndroidPlayer}
ndk=${ANDROID_NDK_ROOT:-$unity/NDK}
cmake=${CMAKE:-$unity/SDK/cmake/3.22.1/bin/cmake}
ninja=${NINJA:-$unity/SDK/cmake/3.22.1/bin/ninja}
mkdir -p "$cache"
archive="$cache/source.tar.gz"
if [ ! -f "$archive" ]; then curl --retry 3 -fsSL https://codeload.github.com/opencv/opencv/tar.gz/refs/tags/4.12.0 -o "$archive"; fi
echo "44c106d5bb47efec04e531fd93008b3fcd1d27138985c5baf4eafac0e1ec9e9d  $archive" | shasum -a 256 -c -
src="$cache/opencv-4.12.0"
if [ ! -d "$src" ]; then tar -xzf "$archive" -C "$cache"; fi
common=(-GNinja "-DCMAKE_MAKE_PROGRAM=$ninja" -DCMAKE_BUILD_TYPE=Release -DCMAKE_POSITION_INDEPENDENT_CODE=ON -DBUILD_LIST=core,imgproc,calib3d
 -DBUILD_SHARED_LIBS=OFF -DBUILD_TESTS=OFF -DBUILD_PERF_TESTS=OFF -DBUILD_EXAMPLES=OFF -DBUILD_opencv_apps=OFF
 -DBUILD_JAVA=OFF -DBUILD_ANDROID_PROJECTS=OFF -DBUILD_ANDROID_EXAMPLES=OFF -DBUILD_DOCS=OFF -DENABLE_PIC=ON
 -DWITH_IPP=OFF -DWITH_ITT=OFF -DWITH_LAPACK=OFF -DWITH_OPENCL=OFF -DWITH_OPENMP=OFF -DWITH_TBB=OFF -DWITH_EIGEN=OFF
 -DWITH_TIFF=OFF -DWITH_FFMPEG=OFF -DWITH_GSTREAMER=OFF -DWITH_PROTOBUF=OFF -DWITH_ADE=OFF -DWITH_CAROTENE=OFF -DWITH_KLEIDICV=OFF
 -DCPU_DISPATCH= -DCV_ENABLE_INTRINSICS=OFF)
case "$platform" in
 mac) common+=(-DCMAKE_OSX_ARCHITECTURES=arm64 -DCMAKE_OSX_DEPLOYMENT_TARGET=13.4);;
 android) common+=("-DCMAKE_TOOLCHAIN_FILE=$ndk/build/cmake/android.toolchain.cmake" "-DANDROID_NDK=$ndk" -DANDROID_ABI=arm64-v8a -DANDROID_PLATFORM=android-29 -DANDROID_STL=c++_static -DWITH_ANDROID_MEDIANDK=OFF);;
 *) exit 2;;
esac
build="$cache/$platform"
"$cmake" -S "$src" -B "$build" "${common[@]}"
"$cmake" --build "$build" --target opencv_calib3d --parallel "${JAM_BUILD_JOBS:-5}"
