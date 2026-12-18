#!/bin/sh
set -eu
cd "$(dirname "$0")/.."

case "${1:-}" in
    --preview) archive=jam-piano-mac-preview.zip ;;
    --release)
        : "${JAM_MAC_SIGN_IDENTITY:?Set the Developer ID Application signing identity}"
        : "${JAM_MAC_NOTARY_PROFILE:?Set the notarytool Keychain profile}"
        archive=jam-piano-mac.zip ;;
    *) echo "Usage: $0 --preview | --release" >&2; exit 2 ;;
esac

./bridge/build-companion.sh
stage=$(mktemp -d Build/.mac-package.XXXXXX)
trap 'rm -rf "$stage"' EXIT
app="$stage/Jam Piano Mac.app"
ditto "Build/Jam Piano Mac.app" "$app"
exe="$app/Contents/MacOS/JamPianoMac"
archs=$(xcrun lipo -archs "$exe")
for arch in arm64 x86_64; do
    case " $archs " in
        *" $arch "*) ;;
        *) echo "Missing Mac architecture: $arch" >&2; exit 1 ;;
    esac
done

if [ "$1" = --release ]; then
    codesign --force --options runtime --timestamp --sign "$JAM_MAC_SIGN_IDENTITY" "$app"
    codesign -dv --verbose=4 "$app" 2>&1 | grep -q '^Authority=Developer ID Application:'
    ditto -c -k --keepParent "$app" "$stage/submission.zip"
    xcrun notarytool submit "$stage/submission.zip" --keychain-profile "$JAM_MAC_NOTARY_PROFILE" --wait
    xcrun stapler staple "$app"
fi
ditto -c -k --keepParent "$app" "$stage/$archive"
mkdir "$stage/check"
ditto -x -k "$stage/$archive" "$stage/check"
restored="$stage/check/Jam Piano Mac.app"
codesign --verify --strict --all-architectures "$restored"
if [ "$1" = --release ]; then
    xcrun stapler validate "$restored"
    spctl --assess --type execute "$restored"
fi
mv "$stage/$archive" "Build/$archive"
echo "Prepared Build/$archive"
