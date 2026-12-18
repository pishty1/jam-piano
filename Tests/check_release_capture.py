"""Check a built Jam Piano APK for the retired developer capture paths."""

import argparse
from pathlib import Path
from zipfile import ZipFile

METADATA = "assets/bin/Data/Managed/Metadata/global-metadata.dat"
RETIRED = (
    "AlignmentChecks", "CalibrationSessions", "EdgeReview/commands",
    "FingertipPresses", "FitTrainingViews", "FlatHandTrials", "KeyboardCaptures",
    "LandmarkTraining", "TwinScans", "fit-ratings.jsonl", "keyboard-landmark-feedback.jsonl",
    "record-twin", "record-flat-hand", "check-two-views", "disable-calibration-capture",
    "PianoCalibrationCapture", "PianoPhotoShare", "PianoHandoffFit", "PianoTwinRecorder",
    "FingertipHarvest", "FlatHandTrial", "PianoEdgeReview", "PianoScanPrior",
)
EXPECTED = ("saved-keyboard.json", "local.jam.midi.JamUsbMidi", "Jam.WifiPiano")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("apk", type=Path)
    args = parser.parse_args()
    with ZipFile(args.apk) as package:
        metadata = package.read(METADATA)
    missing = [name for name in EXPECTED if name.encode() not in metadata]
    if missing:
        raise SystemExit("Missing expected Jam player features: " + ", ".join(missing))
    found = [name for name in RETIRED if name.encode() in metadata]
    if found:
        raise SystemExit("Developer capture markers in player: " + ", ".join(found))
    print("Jam player metadata retains saved calibration and MIDI support and passes the capture check.")


if __name__ == "__main__":
    main()
