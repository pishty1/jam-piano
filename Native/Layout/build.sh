#!/bin/sh
set -eu
src=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
project=$(CDPATH= cd -- "$src/../.." && pwd)
cd "$src"
cargo build --locked --release
mkdir -p "$project/Assets/Plugins/macOS"
cp target/release/libjam_layout.dylib "$project/Assets/Plugins/macOS/"

ndk=${ANDROID_NDK_ROOT:-}
if [ -z "$ndk" ]; then
    for candidate in /Applications/Unity/Hub/Editor/*/PlaybackEngines/AndroidPlayer/NDK; do
        if [ -d "$candidate" ]; then ndk=$candidate; fi
    done
fi
linker="$ndk/toolchains/llvm/prebuilt/darwin-x86_64/bin/aarch64-linux-android29-clang"
if [ ! -x "$linker" ]; then echo "Set ANDROID_NDK_ROOT to your Android NDK." >&2; exit 1; fi
export CARGO_TARGET_AARCH64_LINUX_ANDROID_LINKER="$linker"
export CARGO_TARGET_AARCH64_LINUX_ANDROID_RUSTFLAGS="-C link-arg=-Wl,-z,max-page-size=16384"
rustup target add aarch64-linux-android
cargo build --locked --target aarch64-linux-android --release
mkdir -p "$project/Assets/Plugins/Android/arm64-v8a"
cp target/aarch64-linux-android/release/libjam_layout.so "$project/Assets/Plugins/Android/arm64-v8a/"
