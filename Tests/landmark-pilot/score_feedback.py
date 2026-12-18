"""Score the prediction shown before each edit against the player's confirmation."""
import argparse
import json
from collections import defaultdict
from pathlib import Path
from statistics import mean
from math import dist


def coords(point, axes):
    return [point[k] for k in axes]


def report(root):
    groups = defaultdict(list)
    for path in sorted(root.glob("*/*/*.json")):
        sample = json.loads(path.read_text())
        if not sample["visible"] or not sample.get("tracked", True) or sample.get("checkOnly", False):
            continue
        world = coords(sample["acceptedWorld"], "xyz")
        pixel = coords(sample["acceptedPixel"], "xy")
        mm = 1000 * dist(world, coords(sample["predictedWorld"], "xyz"))
        px = dist(pixel, coords(sample["predictedPixel"], "xy"))
        feature = {2: "black tip", 3: "black side"}.get(sample["side"], "white corner")
        groups[sample["scan"], sample["pass"], feature].append((mm, px))
    print("Scan      Pass  Feature       Visible  Mean edit (mm)  Mean edit (px)")
    for (scan, number, feature), rows in sorted(groups.items()):
        mm, px = zip(*rows)
        print(f"{scan[:8]}  {number:4}  {feature:12}  {len(rows):7}  {mean(mm):14.2f}  {mean(px):14.2f}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("root", type=Path, help="LandmarkTraining directory copied from Quest")
    report(parser.parse_args().root)
