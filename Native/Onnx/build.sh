#!/bin/bash
# Rebuild the tracked Quest arm64 and Apple Silicon plug-ins on this Mac.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd)
project=$(cd "$here/../.." && pwd)
cache=${KEYNET_CACHE:-"${TMPDIR:-/tmp}/jam-keynet-dist"}
ndk=${ANDROID_NDK_ROOT:-"/Applications/Unity/Hub/Editor/6000.3.28f1/PlaybackEngines/AndroidPlayer/NDK"}
android="$project/Assets/Plugins/Android/arm64-v8a"
mac="$project/Assets/Plugins/macOS"
notices="$project/Assets/StreamingAssets/KeyNetLicenses"
mkdir -p "$cache" "$android" "$mac" "$notices" "$project/Assets/Resources"

fetch() {
  local url="$1" path="$2" digest="$3"
  if [[ ! -f "$path" ]] || [[ $(shasum -a 256 "$path" | cut -d' ' -f1) != "$digest" ]]; then
    curl -fLsS --retry 2 "$url" -o "$path.download"
    [[ $(shasum -a 256 "$path.download" | cut -d' ' -f1) == "$digest" ]] || { echo "Checksum mismatch: $url" >&2; exit 1; }
    mv "$path.download" "$path"
  fi
}
fetch "https://repo.maven.apache.org/maven2/com/microsoft/onnxruntime/onnxruntime-android/1.23.2/onnxruntime-android-1.23.2.aar" "$cache/ort-android.aar" 82048d1f462218adae4ba76477089ab0ba76093d84f733540066db1a8ba6b827
fetch "https://api.nuget.org/v3-flatcontainer/microsoft.ml.onnxruntime/1.23.2/microsoft.ml.onnxruntime.1.23.2.nupkg" "$cache/ort.nupkg" 25fe172f7fcdf34f2b5b02c8b997f6b88abc282956849d4af4335af23d0c4e4a
fetch "https://huggingface.co/mattf/pianoCV/resolve/7e7dd57b1a2f77d5f4e29a9e244f7911e9022986/keynet.onnx" "$project/Assets/Resources/KeyNetModel.bytes" 6ad778f91457ccb71d630ff32c180b43d8d29b4bd9bc1ff9186d762cd95c9c29
unzip -oq "$cache/ort-android.aar" 'headers/*' -d "$cache"
unzip -p "$cache/ort-android.aar" jni/arm64-v8a/libonnxruntime.so > "$android/libonnxruntime.so"
unzip -p "$cache/ort.nupkg" runtimes/osx-arm64/native/libonnxruntime.dylib > "$mac/libonnxruntime.dylib"
unzip -p "$cache/ort.nupkg" LICENSE > "$notices/ONNX-Runtime.txt"
unzip -p "$cache/ort.nupkg" ThirdPartyNotices.txt > "$notices/ONNX-ThirdPartyNotices.txt"

"$ndk/toolchains/llvm/prebuilt/darwin-x86_64/bin/aarch64-linux-android26-clang" -std=c11 -O2 -fPIC -fvisibility=hidden -Wall -Wextra -Werror -shared -Wl,-z,max-page-size=16384 -Wl,-z,defs \
  -I"$cache/headers" "$here/keynet.c" -L"$android" -lonnxruntime -o "$android/libjam_keynet.so"
install_name_tool -id '@loader_path/libonnxruntime.dylib' "$mac/libonnxruntime.dylib"
codesign -f -s - "$mac/libonnxruntime.dylib"
xcrun clang -arch arm64 -mmacosx-version-min=13.4 -std=c11 -O2 -fvisibility=hidden -Wall -Wextra -Werror -dynamiclib \
  -Wl,-install_name,@rpath/libjam_keynet.dylib -I"$cache/headers" "$here/keynet.c" -L"$mac" -lonnxruntime -o "$mac/libjam_keynet.dylib"
codesign -f -s - "$mac/libjam_keynet.dylib"
