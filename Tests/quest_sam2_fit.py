"""Offline benchmark on the 19:43:32 Quest RGB frame (17 black and 24 white prompts).

Install Meta's SAM 2 checkout 2b90b9f5 and its dependencies, including Pillow.
From the quest-piano directory run:
    python Tests/quest_sam2_fit.py --checkpoint /path/to/sam2.1_hiera_tiny.pt

The default image is in Captures; --camera accepts a different path to the same PNG.
The adjacent fixture contains frozen projected box/point prompts, a pinhole camera in
keyboard coordinates (metres, y up, z rearward), and separate raw-image edge marks.
Black slot numbers are MIDI pitches; white slots count from the first visible white.
Scores use the same photograph throughout. Withheld-note transfer alternates notes
in pitch order. The depth-only fit measures image alignment, with no 3-D ground truth.
"""
import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image


def mask_edge(mask, position, axis):
    """Bottommost foreground pixel at x (axis 1) or rightmost at y (axis 0)."""
    index = round(float(position))
    if not 0 <= index < mask.shape[1 if axis == 1 else 0]:
        return np.nan
    line = mask[:, index] if axis == 1 else mask[index, :]
    filled = np.flatnonzero(line)
    return filled[-1] + 0.5 if filled.size else np.nan


def mask_error(mask, marks, axis, minimum):
    errors = [abs(mask_edge(mask, p[1 - axis], axis) - p[axis]) for p in marks]
    found = [e for e in errors if np.isfinite(e)]
    return np.median(found) if len(found) >= minimum else None


def line_y(segments, x):
    """Interpolate image row at x along one or more projected segments."""
    a, b = segments[..., 0, :], segments[..., 1, :]
    return a[..., 1:2] + (x - a[..., 0:1]) * (b[..., 1:2] - a[..., 1:2]) / (b[..., 0:1] - a[..., 0:1])


class Camera:
    def __init__(self, fixture):
        self.eye, self.right, self.up, self.forward, self.principal = (
            np.asarray(fixture[k]) for k in ('eye', 'right', 'up', 'forward', 'principal')
        )
        self.focal = fixture['focal']

    def plane(self, pixels):
        uv = (pixels - self.principal) / self.focal
        rays = self.forward + uv[:, :1] * self.right - uv[:, 1:] * self.up
        return self.eye - rays * (self.eye[1] / rays[:, 1:2])

    def project(self, points):
        q = points - self.eye
        uv = np.stack((q @ self.right, -(q @ self.up)), axis=-1)
        return self.principal + self.focal * uv / (q @ self.forward)[..., None]


def fit_front(mask, obj, camera):
    seed = np.asarray(obj['seed'])
    xs = np.round(seed[0, 0] + np.linspace(.25, .75, 7) * (seed[1, 0] - seed[0, 0])).astype(int)
    ys = np.array([mask_edge(mask, x, 1) for x in xs])
    measured = np.isfinite(ys)
    if measured.sum() < 5:
        return None
    foot = camera.plane(seed)
    grid = np.arange(-.016, .0161, .0001)
    models = foot + grid[:, None, None] * [0, 0, 1]
    residuals = line_y(camera.project(models), xs[measured]) - ys[measured]
    offset = grid[np.argmin(np.median(np.abs(residuals), axis=1))]
    # Reference marks are only consulted after fitting the mask.
    x, y = np.mean(obj['front'], axis=0)
    def error(dz):
        return abs(line_y(camera.project(foot + np.array([0, 0, dz])), x).item() - y)
    return offset, error


def summary(values):
    return ' / '.join(f'{p:.2f}' for p in np.percentile(values, (50, 90, 100))) if len(values) else 'no measurements'


def main():
    import torch
    from sam2.build_sam import build_sam2
    from sam2.sam2_image_predictor import SAM2ImagePredictor

    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument('--checkpoint', required=True, type=Path, help='Meta SAM 2.1 Hiera Tiny checkpoint')
    parser.add_argument('--camera', type=Path, help='local copy of the reference camera PNG')
    args = parser.parse_args()
    directory = Path(__file__).resolve().parent
    fixture = json.loads((directory / 'quest_sam2_fit_fixture.json').read_text())
    capture = fixture['capture']
    image = args.camera or directory.parent / 'Captures' / capture / f'{capture}-camera.png'
    if not image.is_file() or not args.checkpoint.is_file():
        parser.error('Both the reference camera PNG and the Tiny checkpoint must exist.')
    with Image.open(image) as source:
        if source.size != tuple(fixture['size']):
            parser.error('Reference marks require a 1280 × 960 image in its original orientation.')
        rgb = np.array(source.convert('RGB'))
    torch.set_num_threads(4)
    model = build_sam2('configs/sam2.1/sam2.1_hiera_t.yaml', str(args.checkpoint), device='cpu')
    predictor = SAM2ImagePredictor(model)
    camera = Camera(fixture)
    scores = {k: [] for k in ('black front', 'white seam', 'white lip')}
    fits = []
    with torch.inference_mode():
        predictor.set_image(rgb)
        for obj in fixture['keys']:
            masks, _, _ = predictor.predict(point_coords=np.array([obj['point']], np.float32),
                point_labels=np.ones(1, np.int32), box=np.array(obj['box'], np.float32), multimask_output=False)
            mask = masks[0]
            if obj['kind'] == 'white':
                scores['white lip'].append(mask_error(mask, obj['lip'], 1, 2))
                scores['white seam'].append(mask_error(mask, obj['seam'], 0, 2))
            else:
                front = np.asarray(obj['front'])
                xs = np.linspace(*front[:, 0], 13)[3:-3]
                marks = zip(xs, np.interp(xs, front[:, 0], front[:, 1]))
                scores['black front'].append(mask_error(mask, marks, 1, 4))
                fit = fit_front(mask, obj, camera)
                if fit is not None:
                    fits.append(fit)

    print('Mask errors (median / P90 / maximum pixels, calculated across measurable keys)')
    for label, observations in scores.items():
        values = [v for v in observations if v is not None]
        print(f'{label}: {len(values)}/{len(observations)} measured, {sum(v < 2 for v in values)} below 2 px; {summary(values)}')
    before = [error(0) for _, error in fits]
    after = [error(dz) for dz, error in fits]
    print(f'Black foot seed: {summary(before)} px; depth-only fit: {summary(after)} px')
    if len(fits) >= 2:
        offsets = np.array([dz for dz, _ in fits])
        transfer = [error(np.median(offsets[(1-i%2)::2])) for i, (_, error) in enumerate(fits)]
        print(f'{sum(a < b for a, b in zip(after, before))}/{len(fits)} improved; median depth change {1000*np.median(offsets):.2f} mm')
        print(f'Withheld-note shared depth: {summary(transfer)} px')


if __name__ == '__main__':
    main()
