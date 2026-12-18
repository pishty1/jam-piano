"""Compare endpoint localization with and without offline DINOv3 feature distillation."""
import argparse
import copy
import json
from pathlib import Path

import cv2
import numpy as np
import timm
import torch
from scipy.optimize import least_squares
from scipy.spatial.transform import Rotation
from safetensors.torch import load_file
from torch import nn
from torch.nn import functional as F

# Raw 1280x960 coordinates on the white playing surface. Each pair is front, rear.
MARKS = {
    "517d": {
        3: (0, [(479, 387), (582, 293)]), 6: (0, [(492, 420), (602, 288)]),
        8: (0, [(519, 274), (603, 106)]), 12: (1, [(962, 381), (812, 275)]),
        14: (1, [(953, 458), (799, 273)]), 34: (1, [(1235, 413), (1151, 195)])},
    "a13c": {
        2: (0, [(99, 394), (235, 259)]), 14: (1, [(1202, 211), (1011, 103)])}
}
SIZE = 128


def seeds(header):
    matrix = np.array([[c[k] for c in header["projection"]] for k in "xyz"])
    board = np.array([[p[k] for k in "xyz"] + [1] for p in header["board"]])
    pixel = board @ matrix.T
    return pixel[:, :2] / pixel[:, 2:3]


def crop(image, point):
    origin = np.rint(point).astype(int) - SIZE // 2
    patch = cv2.warpAffine(image, np.float32([[1, 0, -origin[0]], [0, 1, -origin[1]]]),
                           (SIZE, SIZE), borderMode=cv2.BORDER_REPLICATE)
    return patch, origin


class Student(nn.Module):
    def __init__(self):
        super().__init__()
        layers = []
        for c, out, stride in [(1, 12, 2), (12, 24, 2), (24, 32, 1), (32, 32, 1)]:
            layers.extend([nn.Conv2d(c, out, 3, stride, 1), nn.BatchNorm2d(out), nn.ReLU()])
        self.encoder = nn.Sequential(*layers)
        self.head = nn.Conv2d(32, 1, 1)

    def forward(self, x):
        return self.head(self.encoder(x)).flatten(1)


def tensor(patches):
    return torch.from_numpy(np.stack(patches)).float()[:, None] / 255


def labeled(root, prefix):
    session = next(root.glob(prefix + "*"))
    result = []
    for frame, (side, marks) in MARKS[prefix].items():
        path = session / f"{frame:03}.json"
        initial = seeds(json.loads(path.read_text()))
        image = cv2.imread(str(path.with_suffix(".png")), 0)
        for corner, mark in zip((side, 3-side), marks):
            result.append((image, np.array(mark), initial[corner]))
    return result


def feedback_samples(root, held_out_scan):
    groups = [[], []]
    for path in sorted(root.glob("*/*/*.json")):
        label = json.loads(path.read_text())
        if not label["visible"] or not label.get("tracked", True) or label.get("checkOnly", False):
            continue
        image = cv2.imread(str(path.with_suffix(".png")), cv2.IMREAD_GRAYSCALE)
        if image is None or image.shape != (label["height"], label["width"]):
            raise ValueError(f"Missing or mismatched exposure for {path}")
        mark, seed = (np.array([label[field]["x"], label[field]["y"]])
                      for field in ("acceptedPixel", "predictedPixel" if label.get("schema", 1) >= 2 else "initialPixel"))
        # Score initial placement on the first pass. Keep all repeats of a
        # held-out scan outside training, including its later refinements.
        held_out = label["scan"] == held_out_scan
        if held_out and label["pass"] != 1:
            continue
        groups[int(held_out)].append((image, mark, seed))
        if held_out or label.get("schema", 1) < 2:
            continue
        # The confirmed landmark is fixed in keyboard-anchor metres. Reproject
        # that label into a distinct earlier camera view from the same edit.
        before_path = root.parent / "FitTrainingViews" / label["scan"] / label["session"] / (label["pair"] + "-before.json")
        if not before_path.is_file():
            continue
        before = json.loads(before_path.read_text())
        if not before["tracked"] or not before["visible"] or before["room"] != label["room"]:
            continue
        xyz = lambda point: np.array([point[k] for k in "xyz"])
        local = xyz(label["acceptedLocal"])
        q = before["anchorRotation"]
        world = xyz(before["anchorPosition"]) + Rotation.from_quat([q[k] for k in "xyzw"]).apply(local)
        matrix = np.array([xyz(col) for col in before["projection"]]).T
        uv = matrix @ np.r_[world, 1.]
        if uv[2] <= .015:
            continue
        point = uv[:2] / uv[2]
        if not (0 <= point[0] < before["width"] and 0 <= point[1] < before["height"]):
            continue
        if np.linalg.norm(point - mark) < 4:
            continue
        prior = cv2.imread(str(before_path.with_suffix(".png")), cv2.IMREAD_GRAYSCALE)
        if prior is None or prior.shape != (before["height"], before["width"]):
            raise ValueError(f"Missing or mismatched exposure for {before_path}")
        prior_seed = np.array([before["predictedPixel"][k] for k in "xy"])
        groups[0].append((prior, point, prior_seed))
    if not all(groups):
        raise ValueError("Need visible training examples and a separate held-out scan")
    return groups


def distill(student, root, weights, rng):
    teacher = timm.create_model("vit_small_patch16_dinov3.lvd1689m", pretrained=False)
    teacher.load_state_dict(load_file(str(weights)))
    teacher.eval()
    patches = []
    files = [p for p in sorted(root.glob("*/*.json")) if p.stem.isdigit()
             and not p.parent.name.startswith("a13c")]
    for path in rng.permutation(files):
        if len(patches) >= 256:
            break
        image = cv2.imread(str(path.with_suffix(".png")), 0)
        if image is None:
            continue
        for corner in seeds(json.loads(path.read_text())):
            if np.all(corner >= 0) and np.all(corner < image.shape[::-1]):
                patch, _ = crop(image, corner + rng.uniform(-20, 20, 2))
                patches.append(patch)
    x = tensor(patches)
    mean = torch.tensor([.485, .456, .406])[None, :, None, None]
    std = torch.tensor([.229, .224, .225])[None, :, None, None]
    with torch.no_grad():
        targets = []
        for batch in x.split(16):
            tokens = teacher.forward_features((batch - mean) / std)[:, teacher.num_prefix_tokens:]
            targets.append(tokens.transpose(1, 2).reshape(len(batch), -1, 8, 8))
        targets = torch.cat(targets)
        targets = (targets - targets.mean((0, 2, 3), keepdim=True)) / targets.std((0, 2, 3), keepdim=True).clamp_min(.01)
    adapter = nn.Conv2d(32, targets.shape[1], 1)
    optimizer = torch.optim.Adam([*student.encoder.parameters(), *adapter.parameters()], lr=.001)
    for _ in range(140):
        ids = rng.integers(len(x), size=16)
        predicted = adapter(F.avg_pool2d(student.encoder(x[ids]), 4))
        loss = 1 - F.cosine_similarity(predicted, targets[ids], dim=1).mean()
        optimizer.zero_grad()
        loss.backward()
        optimizer.step()
    return len(x)


def train(student, samples):
    rng = np.random.default_rng(72)
    optimizer = torch.optim.Adam(student.parameters(), lr=.001)
    for _ in range(180):
        patches, labels = [], []
        for index in rng.integers(len(samples), size=16):
            image, mark, _ = samples[index]
            patch, origin = crop(image, mark + rng.uniform(-38, 38, 2))
            transform = cv2.getRotationMatrix2D((64, 64), rng.uniform(-30, 30), rng.uniform(.85, 1.15))
            patch = cv2.warpAffine(patch, transform, (SIZE, SIZE), borderMode=cv2.BORDER_REPLICATE)
            pt = transform @ np.r_[mark-origin, 1]
            if rng.random() < .5:
                patch = patch[:, ::-1]
                pt[0] = SIZE-1-pt[0]
            col, row = np.clip(np.rint(pt/4).astype(int), 0, 31)
            patches.append(np.clip(patch*rng.uniform(.75, 1.25), 0, 255).astype('uint8'))
            labels.append(row*32 + col)
        loss = F.cross_entropy(student(tensor(patches)), torch.tensor(labels))
        optimizer.zero_grad()
        loss.backward()
        optimizer.step()


def evaluate(student, samples):
    errors = []
    student.eval()
    with torch.no_grad():
        for image, mark, initial in samples:
            patch, origin = crop(image, initial)
            idx = student(tensor([patch])).argmax().item()
            estimate = origin + 4*np.array([idx%32, idx//32])
            errors.append(round(float(np.linalg.norm(estimate-mark)), 2))
    return errors


def assess_twin(student, root):
    """Fit one rectangle to model outputs across independently selected end views."""
    session = next(root.glob("a13c*"))
    observations = []
    for idx, side in [(0, 0), (1, 0), (3, 0), (10, 1), (16, 1), (18, 1)]:
        path = session / f"{idx:03}.json"
        h = json.loads(path.read_text())
        image = cv2.imread(str(path.with_suffix(".png")), 0)
        matrix = np.array([[c[k] for c in h["projection"]] for k in "xyz"])
        seed = seeds(h)
        for corner in (side, 3-side):
            patch, origin = crop(image, seed[corner])
            with torch.no_grad():
                index = student(tensor([patch])).argmax().item()
            pixel = origin + 4*np.array([index%32, index//32])
            observations.append((matrix, corner, pixel))
    initial = np.array([[p[k] for k in "xyz"] for p in h["board"]])
    width, depth = initial[1]-initial[0], initial[3]-initial[0]
    w, d = np.linalg.norm(width), np.linalg.norm(depth)
    basis = np.stack([width/w, np.cross(depth/d, width/w), depth/d], axis=1)
    params = np.r_[initial[0], Rotation.from_matrix(basis).as_rotvec(), w, d]

    def corners(x):
        u, v = Rotation.from_rotvec(x[3:6]).apply([[x[6], 0, 0], [0, 0, x[7]]])
        return x[:3] + np.array([np.zeros(3), u, u+v, v])

    def residuals(x, evidence):
        board = corners(x)
        out = []
        for matrix, corner, pixel in evidence:
            uv = matrix @ np.r_[board[corner], 1.]
            out.extend(uv[:2]/uv[2]-pixel)
        return out

    # Compare successive fits in the same evaluation cameras to remove apparent
    # motion caused solely by the user looking elsewhere.
    fits = []
    for end in (8, 10, 12):
        fit = least_squares(residuals, params, args=(observations[:end],), loss="soft_l1", f_scale=2)
        fits.append(corners(fit.x))
    board = fits[-1]
    jumps = []
    errors = []
    for idx, (side, marks) in MARKS["a13c"].items():
        h = json.loads((session / f"{idx:03}.json").read_text())
        matrix = np.array([[c[k] for c in h["projection"]] for k in "xyz"])
        for corner, mark in zip((side, 3-side), marks):
            uv = matrix @ np.r_[board[corner], 1.]
            errors.append(round(float(np.linalg.norm(uv[:2]/uv[2]-mark)), 2))
            sequence = [matrix @ np.r_[candidate[corner], 1.] for candidate in fits]
            pixels = np.array([q[:2]/q[2] for q in sequence])
            jumps.extend(np.linalg.norm(np.diff(pixels, axis=0), axis=1).tolist())
    return errors, round(max(jumps), 2)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("sweeps", type=Path)
    parser.add_argument("weights", type=Path)
    parser.add_argument("--feedback", type=Path)
    parser.add_argument("--hold-out-scan")
    parser.add_argument("--output", type=Path)
    args = parser.parse_args()
    if args.feedback and not (args.hold_out_scan and args.output):
        parser.error("--feedback requires --hold-out-scan and --output")
    output = args.output or Path(__file__).parent
    output.mkdir(exist_ok=True, parents=True)
    torch.set_num_threads(4)
    torch.manual_seed(72)
    plain = Student()
    distilled = copy.deepcopy(plain)
    patches = distill(distilled, args.sweeps, args.weights, np.random.default_rng(72))
    test = labeled(args.sweeps, "a13c")
    training = labeled(args.sweeps, "517d")
    if args.feedback:
        extra, test = feedback_samples(args.feedback, args.hold_out_scan)
        training += extra
    results = {"unlabeled_crops": patches, "saved_seed_px": [round(float(np.linalg.norm(m-p)), 2) for _, m, p in test]}
    for name, model in [("supervised", plain), ("distilled", distilled)]:
        train(model, training)
        results[name+"_px"] = evaluate(model, test)
        results[name+"_twin_px"], results[name+"_max_step_px"] = assess_twin(model, args.sweeps)
        torch.save(model.state_dict(), output / (name+".pt"))
    print(json.dumps(results, indent=2))
