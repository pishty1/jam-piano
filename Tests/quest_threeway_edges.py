"""Generate full-resolution, raw-camera-only evidence. Pass the official xavysp/TEED checkout."""
import argparse
import csv
import hashlib
import sys
import time
from pathlib import Path

import cv2
import numpy as np
import torch

ROOT = Path(__file__).resolve().parent.parent

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('teed', type=Path)
    ap.add_argument('cache', type=Path)
    args = ap.parse_args()
    args.cache.mkdir(parents=True, exist_ok=True)
    sys.path.insert(0, str(args.teed.resolve()))
    from ted import TED
    weights = args.teed / 'checkpoints/BIPED/5/5_model.pth'
    device = 'mps' if torch.backends.mps.is_available() else 'cpu'
    model = TED().eval()
    model.load_state_dict(torch.load(weights, map_location='cpu', weights_only=True), strict=True)
    model.to(device)
    print(device, sum(p.numel() for p in model.parameters()), hashlib.sha256(weights.read_bytes()).hexdigest(), flush=True)
    records = []
    for p in sorted((ROOT/'Captures').glob('jam-*/*-camera.png')):
        im = cv2.imread(str(p))
        stamp = p.name[13:22]
        start = time.perf_counter()
        gray = cv2.cvtColor(im, cv2.COLOR_BGR2GRAY)
        canny = cv2.Canny(cv2.GaussianBlur(gray, (3,3), .8), 20, 60, L2gradient=True)
        ct = time.perf_counter()-start
        start = time.perf_counter()
        x = (im.astype(np.float32) - np.float32([104.007,116.669,122.679])).transpose(2,0,1).copy()
        with torch.inference_mode():
            edge = torch.sigmoid(model(torch.from_numpy(x)[None].to(device))[-1])[0,0].cpu().numpy()
        tt = time.perf_counter()-start
        assert edge.shape == gray.shape and np.isfinite(edge).all() and edge.max()>edge.min()
        np.savez_compressed(args.cache/(stamp+'.npz'), teed=edge.astype(np.float16), canny=canny)
        records.append((stamp, round(ct*1000,2),round(tt*1000,2)))
        print(stamp,records[-1][1:],flush=True)
    with (args.cache/'timings.csv').open('w') as f:
        w=csv.writer(f); w.writerow(['capture','canny_ms','teed_ms']); w.writerows(records)
if __name__=='__main__': main()
