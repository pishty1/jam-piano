# /// script
# requires-python = ">=3.11"
# dependencies = ["numpy", "scipy"]
# ///
"""Run with uv run Tools/replay_fingertips.py from the Quest Piano project."""

import argparse
import json
from collections import defaultdict
from datetime import datetime
from pathlib import Path

import numpy as np
from scipy.optimize import minimize
from scipy.special import logsumexp


ARCHIVE = Path(__file__).resolve().parents[1] / "Captures" / "CalibrationArchive"
NO_KEY = -1


def load_sessions(archive):
    sessions = defaultdict(dict)
    for path in sorted(archive.glob("*/FingertipPresses/*/*.json")):
        batch = json.loads(path.read_text())
        if batch["schema"] != "jam.fingertip-press.v1":
            continue
        rows = sessions[batch["session"]]
        for row in batch["presses"]:
            index = row["sequence"]
            if index in rows and rows[index] != row:
                raise ValueError(f"Conflicting copies of sequence {index} in {path}")
            rows[index] = row
    return sorted(
        (sorted(rows.values(), key=lambda row: row["receivedUtc"]) for rows in sessions.values()),
        key=lambda rows: rows[0]["receivedUtc"],
    )


def isolated(rows):
    times = [datetime.fromisoformat(row["receivedUtc"].replace("Z", "+00:00")).timestamp() for row in rows]
    for i, row in enumerate(rows):
        if i and times[i] - times[i - 1] <= 0.075:
            continue
        if i + 1 < len(times) and times[i + 1] - times[i] <= 0.075:
            continue
        if not row["menu"] and row["status"] != "outside_play":
            yield row


def observations(rows):
    # Slot ten is the possibility that no observed fingertip hovers over the played key.
    features = np.zeros((len(rows), 11, 8))
    notes = np.full((len(rows), 11), NO_KEY)
    available = np.zeros((len(rows), 11), dtype=bool)
    available[:, 10] = True
    for row_index, row in enumerate(rows):
        if row["priorMs"] <= 0:
            continue
        for start in (0, 5):
            movements = {}
            for slot, finger in enumerate((row["fingers"] or [])[start:start + 5], start):
                if finger["tracked"] and finger["hasPrior"]:
                    movements[slot] = np.array([
                        (finger["local"][axis] - finger["priorLocal"][axis]) / (row["priorMs"] / 1000)
                        for axis in "xyz"
                    ])
            if not movements:
                continue
            hand = np.median(list(movements.values()), axis=0)
            for slot, motion in movements.items():
                finger = row["fingers"][slot]
                if finger["hoverMidi"] < 0:
                    continue
                relative = motion - hand
                height = np.clip(finger["height"] / 0.01, -4, 4)  # units of 10 mm
                down = np.clip(-motion[1] / 0.1, -4, 4)  # units of 0.1 m/s
                relative_down = np.clip(-relative[1] / 0.1, -4, 4)
                lateral = min(np.hypot(motion[0], motion[2]) / 0.1, 4)
                relative_lateral = min(np.hypot(relative[0], relative[2]) / 0.1, 4)
                features[row_index, slot] = (
                    1, height, abs(height), down, abs(down), relative_down, lateral, relative_lateral
                )
                notes[row_index, slot] = finger["hoverMidi"]
                available[row_index, slot] = True
    return features, notes, available


def fit(data, rows):
    features, notes, available = data
    actual = np.array([row["actualMidi"] for row in rows])
    matches = available & (notes == actual[:, None])
    matches[:, 10] = ~matches.any(axis=1)

    def objective(weights):
        # MIDI labels the key. Several fingers may explain it, so sum their probabilities.
        scores = np.where(available, features @ weights, -np.inf)
        normalizer = logsumexp(scores, axis=1)
        target = logsumexp(np.where(matches, scores, -np.inf), axis=1)
        difference = np.exp(scores - normalizer[:, None]) - np.exp(
            np.where(matches, scores, -np.inf) - target[:, None]
        )
        loss = (normalizer - target).mean() + 0.0005 * (weights @ weights)
        gradient = np.einsum("ij,ijk->k", difference, features) / len(rows) + 0.001 * weights
        return loss, gradient

    result = minimize(objective, np.zeros(features.shape[2]), jac=True, method="L-BFGS-B")
    if not result.success:
        raise RuntimeError(result.message)
    return result.x


def predictions(data, weights):
    features, notes, available = data
    scores = np.where(available, features @ weights, -np.inf)
    probabilities = np.exp(scores - logsumexp(scores, axis=1)[:, None])
    output = []
    for pitches, valid, probs in zip(notes, available, probabilities):
        by_note = defaultdict(float)
        for pitch, prob in zip(pitches[valid & (pitches >= 0)], probs[valid & (pitches >= 0)]):
            by_note[pitch] += prob
        if not by_note:
            output.append((NO_KEY, 0.0))
            continue
        key = max(by_note, key=by_note.get)
        output.append((key, by_note[key]))
    return output


def baseline(row):
    return row["predictedMidi"]


def report(name, keys, rows):
    count = sum(key != NO_KEY for key in keys)
    correct = sum(key == row["actualMidi"] for key, row in zip(keys, rows))
    accuracy = f"{correct / count:.1%}" if count else "n/a"
    print(f"{name}: {correct}/{count} exact ({accuracy}), {count}/{len(rows)} coverage ({count / len(rows):.1%})")


def evaluate(archive, holdout):
    sessions = load_sessions(archive)
    if not 0 < holdout < len(sessions):
        raise ValueError(f"Need training and held-out sessions, found {len(sessions)} sessions")
    training = [r for session in sessions[:-holdout] for r in isolated(session)]
    held = [list(isolated(session)) for session in sessions[-holdout:]]
    if not training or any(not rows for rows in held):
        raise ValueError("The archive split has no eligible isolated presses in one or more sets")
    train_data = observations(training)
    weights = fit(train_data, training)
    confidences = sorted((prob for _, prob in predictions(train_data, weights)), reverse=True)
    committed = sum(baseline(row) != NO_KEY for row in training)
    if not 0 < committed < len(confidences):
        raise ValueError("Need both predictions and abstentions to match baseline coverage")
    threshold = (confidences[committed - 1] + confidences[committed]) / 2
    print(f"{len(sessions)} sessions, {sum(map(len, sessions))} delivered attacks")
    print(f"Earlier {len(sessions) - holdout} sessions: {len(training)} isolated play rows, cutoff {threshold:.3f}")
    all_keys, all_budget_keys, all_rows = [], [], []
    for rows in held:
        predictions_here = predictions(observations(rows), weights)
        keys = [key if prob >= threshold else NO_KEY for key, prob in predictions_here]
        # An offline comparison at identical coverage. Only the number of historical
        # predictions is used to set the budget. The live cutoff above stays frozen.
        budget = sum(baseline(row) != NO_KEY for row in rows)
        ranked = sorted(range(len(rows)), key=lambda i: predictions_here[i][1], reverse=True)
        budget_keys = [NO_KEY] * len(rows)
        for i in ranked[:budget]:
            budget_keys[i] = predictions_here[i][0]
        print(f"Held-out session starting {rows[0]['receivedUtc']}")
        report("Recorded", [baseline(row) for row in rows], rows)
        report("Replay", keys, rows)
        report("Replay at recorded coverage", budget_keys, rows)
        all_keys.extend(keys)
        all_budget_keys.extend(budget_keys)
        all_rows.extend(rows)
    print("Combined held-out isolated presses")
    report("Recorded", [baseline(row) for row in all_rows], all_rows)
    report("Replay", all_keys, all_rows)
    report("Replay at recorded coverage", all_budget_keys, all_rows)
    offsets = [
        np.hypot(f["offset"]["x"], f["offset"]["y"]) * 1000
        for session in sessions for row in session if row["projection"]
        for f in row["fingers"] or [] if f["tracked"] and f["hoverMidi"] >= 0
    ]
    if offsets:
        median, p95 = np.percentile(offsets, [50, 95])
        print(f"Applied planar offset on projected hover samples: median {median:.1f} mm, 95th percentile {p95:.1f} mm")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, default=ARCHIVE)
    parser.add_argument("--holdout", type=int, default=2, help="Number of latest whole sessions to hold out")
    args = parser.parse_args()
    evaluate(args.archive, args.holdout)
