#!/bin/bash
set -eu
cd "$(dirname "$0")/.."
s="${UNITY_SCRIPTING:-/Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents/Resources/Scripting}"
tmpdir=$(mktemp -d)
trap 'rm -rf "$tmpdir"' EXIT
node Tools/export-lesson-two.mjs --check
node --input-type=module > "$tmpdir/score.tsv" <<'JS'
import {passages, stepsFor} from './Tools/lesson-two.mjs';
for (const p of passages)
  for (const s of stepsFor(p)) console.log([p.name,s.at,s.chord,s.left,s.right,s.press].join('\t'));
JS
"$s/NetCoreRuntime/dotnet" "$s/DotNetSdkRoslyn/csc.dll" -nologo -langversion:9 -define:TUTORIAL_HOST "-reference:$s/NetStandard/ref/2.1.0/netstandard.dll" -main:TutorialPracticeCheck -out:"$tmpdir/tutorial.exe" Tests/{TutorialPracticeCheck,AcousticInputCheck,AcousticDetectorCheck}.cs Assets/Scripts/{PianoAcousticDetector,PianoAcousticMicrophone,PianoAcousticNotes,PianoVoiceLeading,PianoMacAudio,PianoMacSession,PianoMidiSound,PianoStringSample,PianoPractice,PianoFlight,PianoPhraseLab,PianoScaleListener,PianoSectionPractice,PianoTonnetz,PianoScale,PianoJamFlick,PianoMenuInput,OdeToJoyScore,PianoFallingNotes,LessonTwoData,LessonTwoScore,TwoHandScores}.cs
MONO_PATH="$s/MonoBleedingEdge/lib/mono/unityjit-macos" "$s/MonoBleedingEdge/bin/mono" "$tmpdir/tutorial.exe" "$tmpdir/score.tsv"
