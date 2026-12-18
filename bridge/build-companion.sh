#!/bin/sh
set -eu
cd "$(dirname "$0")"
stage=$(mktemp -d)
trap 'rm -rf "$stage"' EXIT
cp PianoMidi.swift "$stage/main.swift"
app="../Build/Jam Piano Mac.app"
mkdir -p "$app/Contents/MacOS"
for arch in arm64 x86_64; do
    xcrun swiftc -O -D JAM_MAC_COMPANION -target "$arch-apple-macos12.0" "$stage/main.swift" MacHeadphones.swift -o "$stage/$arch"
done
xcrun lipo -create "$stage/arm64" "$stage/x86_64" -output "$app/Contents/MacOS/JamPianoMac"
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>local.jam.piano.mac</string>
<key>CFBundleName</key><string>Jam Piano Mac</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleExecutable</key><string>JamPianoMac</string>
<key>CFBundleVersion</key><string>1</string>
<key>CFBundleShortVersionString</key><string>1.0</string>
<key>LSMinimumSystemVersion</key><string>12.0</string>
<key>NSLocalNetworkUsageDescription</key><string>Connect to your Quest to play Jam Piano through this Mac and send keyboard notes to the lesson.</string>
</dict></plist>
PLIST
codesign --force --sign - "$app"
