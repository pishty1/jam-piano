#!/bin/bash
# Run against the Unity editor version pinned by the piano project on macOS.
set -eu
cd "$(dirname "$0")/.."
version=$(sed -n 's/^m_EditorVersion: //p' ProjectSettings/ProjectVersion.txt)
s="${UNITY_EDITOR_ROOT:-/Applications/Unity/Hub/Editor/$version}/Unity.app/Contents/Resources/Scripting"
mods="$s/Managed/UnityEngine"
out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT
"$s/NetCoreRuntime/dotnet" "$s/DotNetSdkRoslyn/csc.dll" -nologo -langversion:9 -define:JAM_MARKERLESS_HOST \
    "-reference:$s/NetStandard/ref/2.1.0/netstandard.dll,$mods/UnityEngine.CoreModule.dll" \
    "-out:$out/MarkerlessSectionCheck.exe" -main:ThreeWayRearProbe Tests/ThreeWayRearProbe.cs \
    Tests/{MarkerlessSectionCheck,KeyboardSpanCheck,CompactMaskCheck,GeometricRegistrationCheck,RearEdgeCheck}.cs \
    Assets/Scripts/{PianoMarkerlessScan,PianoCenterCalibration,PianoKeyMasks,PianoBlackSideFit,PianoKeyboardSpanFit,PianoSurfaceHeight,PianoTeedEdges,PianoGeometricRegistration,PianoLocalWhiteShape,PianoRearEdgeFit,PianoLiveBlackTips,PianoKeySurface,PianoWorldFit,PianoSegmenter,KeyNetLayout,KeyNetInference,PianoKeyFusion,PianoEdgeRefinement,PianoScanCoverage,PianoSweep,PianoSurfaceRegistration,PianoViewCapture,KeyNetKeyMap}.cs
MONO_PATH="$mods:$s/MonoBleedingEdge/lib/mono/unityjit-macos" DYLD_LIBRARY_PATH="$PWD/Assets/Plugins/macOS" \
    "$s/MonoBleedingEdge/bin/mono" "$out/MarkerlessSectionCheck.exe" "$1"
