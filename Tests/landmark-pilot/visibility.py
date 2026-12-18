"""Offline sequential replay of corner visibility on a held-out Quest sweep."""
import argparse
import json
from pathlib import Path

import cv2
import numpy as np
import torch
from scipy.optimize import least_squares, minimize
from scipy.spatial.transform import Rotation
from scipy.special import expit

from train import MARKS, Student, crop, labeled, tensor

HERE = Path(__file__).parent
SIZE = 128


def read_view(path):
    h = json.loads(path.read_text())
    matrix = np.array([[p[k] for p in h['projection']] for k in 'xyz'])
    board = np.array([[p[k] for k in 'xyz'] for p in h['board']])
    return cv2.imread(str(path.with_suffix('.png')), 0), matrix, board


def project(matrix, board):
    coords = board @ matrix[:, :3].T + matrix[:, 3]
    return coords[:, :2] / coords[:, 2:3], coords[:, 2]


def hand_texture(captures, capture, point):
    file, = captures.glob(f'*{capture}/*camera.png')
    image = cv2.imread(str(file), 0)
    return cv2.getRectSubPix(image, (90, 90), point)


def obscure(patch, point, texture, angle):
    result = patch.copy()
    centre = tuple(np.rint(point).astype(int))
    mask = np.zeros_like(patch)
    cv2.ellipse(mask, centre, (40, 34), angle, 0, 360, 255, -1)
    tx = cv2.warpAffine(texture, np.float32([[1, 0, centre[0]-45], [0, 1, centre[1]-45]]),
                        (SIZE, SIZE), borderMode=cv2.BORDER_REPLICATE)
    result[mask > 0] = tx[mask > 0]
    return result


@torch.no_grad()
def predictions(model, patches):
    features, points = [], []
    for start in range(0, len(patches), 32):
        batch = tensor(patches[start:start+32])
        encoded = model.encoder(batch)
        logits = model.head(encoded).flatten(1)
        ids = logits.argmax(1)
        for i, index in enumerate(ids.tolist()):
            row, col = divmod(index, 32)
            heat = logits[i].reshape(32, 32).numpy().copy()
            peak = heat[row, col]
            heat[max(0,row-2):row+3, max(0,col-2):col+3] = -np.inf
            features.append(np.r_[encoded[i, :, row, col].numpy(), peak, peak-heat.max()])
            points.append([4*col, 4*row])
    return np.array(features), np.array(points)


def examples(root, captures, prefix, count, rng):
    capture, pt = ('01bb251e', (438., 742.)) if prefix == '517d' else ('3d97cd29', (899., 680.))
    texture = hand_texture(captures, capture, pt)
    cases = []
    samples = labeled(root, prefix)
    for frame, (img, mark, _) in enumerate(samples):
        for _ in range(count):
            patch, origin = crop(img, mark + rng.uniform(-24, 24, 2))
            truth = mark-origin
            cases.append((frame, patch, truth, 'visible'))
            cases.append((frame, obscure(patch, truth, texture, rng.uniform(-60, 60)), None, 'covered'))
            # Interior or casing from the same exposure, with no labeled end in the patch.
            candidates = [mark + [dx, dy] for dx in (-185, 185) for dy in (-100, 105)]
            ends = [m for _, m, _ in samples[frame//2*2:frame//2*2+2]]
            for pos in rng.permutation(candidates):
                if np.all(pos >= 64) and np.all(pos < np.array(img.shape[::-1])-64) and all(np.max(abs(pos-m)) > 90 for m in ends):
                    other, _ = crop(img, pos)
                    cases.append((frame, other, None, 'background'))
                    break
    return cases


def calibration(model, cases):
    x, pts = predictions(model, [c[1] for c in cases])
    labels = np.array([float(kind == 'visible' and np.linalg.norm(p-truth) <= 8)
                       for (_, _, truth, kind), p in zip(cases, pts)])
    # Reserve a complete bass and treble exposure from the training sweep for threshold selection.
    train = np.array([c[0]//2 not in (1, 4) for c in cases])
    mean, scale = x[train].mean(0), x[train].std(0).clip(.01)
    def design(values):
        return np.column_stack(((values-mean)/scale, np.ones(len(values))))
    a = design(x)[train]
    y = labels[train]
    def objective(w):
        z = a @ w
        return np.logaddexp(0,z).sum()-y@z+.5*(w[:-1]@w[:-1]), a.T@(expit(z)-y)+np.r_[w[:-1],0]
    weights = minimize(objective, np.zeros(a.shape[1]), jac=True, method='L-BFGS-B').x
    score = lambda values: expit(design(values)@weights)
    threshold = min(1., score(x[(~train)&(labels==0)]).max()+.0001)
    return score, threshold


def rectangle(params):
    across, back = Rotation.from_rotvec(params[3:6]).apply([[params[6],0,0],[0,0,params[7]]])
    return params[:3] + np.array([np.zeros(3), across, across+back, back])


def refit(board, evidence):
    width, depth = board[1]-board[0], board[3]-board[0]
    w, d = np.linalg.norm(width), np.linalg.norm(depth)
    basis = np.stack([width/w,np.cross(depth/d,width/w),depth/d],axis=1)
    initial = np.r_[board[0],Rotation.from_matrix(basis).as_rotvec(),w,d]
    matrices, indices, pixels = map(np.array, zip(*evidence))
    def residuals(params):
        pts = rectangle(params)[indices]
        uv = np.einsum('nij,nj->ni',matrices[:,:,:3],pts)+matrices[:,:,3]
        return (uv[:,:2]/uv[:,2:3]-pixels).ravel()
    fit = least_squares(residuals, initial, loss='soft_l1', f_scale=2)
    if np.linalg.matrix_rank(fit.jac)<8 or np.linalg.cond(fit.jac)>1e4:
        return board
    return rectangle(fit.x)


def replay(model, score, threshold, root, captures, hide, corroborate=True):
    folder = next(root.glob('a13c*'))
    marks = MARKS['a13c']
    texture = hand_texture(captures, '3d97cd29', (899.,680.))
    board = None
    evidence = []
    counts = dict(outside=0, near_border=0, considered=0, accepted=0, hidden_accepted=0)
    max_hidden_motion = 0.
    hold_start = None
    files = sorted(folder.glob('[0-9][0-9][0-9].json'))
    sequence = [(file, hide == 'early' and 15 <= int(file.stem) <= 19) for file in files]
    if hide in ('after_fit', 'after_fit_single'):
        # Revisit both ends after the sweep using identical recorded cameras,
        # first with a hand-texture occluder, then clear again.
        revisit = [files[i] for i in (0,1,3,10,16,18)]
        sequence.extend((file, covered) for covered in (True,False) for file in revisit)
    updates = 0
    before_outage = None
    after_outage = 0
    for file, covered in sequence:
        idx = int(file.stem)
        if idx in marks:
            continue
        image, matrix, seed = read_view(file)
        if board is None:
            board = seed

        # Counterfactual five-frame outage after viewing both ends. Cover all
        # in-frame endpoints on the source image before extracting model inputs.

        if covered:
            if hold_start is None:
                hold_start = board.copy()
                before_outage = updates
            sites, z = project(matrix, seed)
            for site, depth in zip(sites,z):
                if depth<=0 or np.any(site<0) or np.any(site>=image.shape[::-1]):
                    continue
                patch, origin = crop(image, site)
                mixed = obscure(patch, site-origin, texture, 15.)
                x,y = origin
                left, top = max(0,x),max(0,y)
                right,bottom = min(image.shape[1],x+SIZE),min(image.shape[0],y+SIZE)
                image[top:bottom,left:right]=mixed[top-y:bottom-y,left-x:right-x]
        pixels, z = project(matrix, board)
        fresh = []
        for corner,(site,depth) in enumerate(zip(pixels,z)):
            if depth<=0 or np.any(site<0) or np.any(site>=image.shape[::-1]):
                counts['outside']+=1
                continue
            if np.any(site<64) or np.any(site>=np.array(image.shape[::-1])-64):
                counts['near_border']+=1
                continue
            patch, origin = crop(image,site)
            x, pts = predictions(model,[patch])
            counts['considered']+=1
            if score(x)[0]<threshold or np.linalg.norm(origin+pts[0]-site)>36:
                continue
            fresh.append((matrix,corner,origin+pts[0]))
        if corroborate and updates:
            # A one-corner observation cannot check the direction or length of
            # the physical end. Require both tips to agree with its fitted span.
            supported = set()
            for front,rear in ((0,3),(1,2)):
                points = {corner:pt for _,corner,pt in fresh}
                if front in points and rear in points:
                    delta = points[rear]-points[front] - (pixels[rear]-pixels[front])
                    if np.linalg.norm(delta) <= 8:
                        supported.update((front,rear))
            fresh = [e for e in fresh if e[1] in supported]
        counts['accepted']+=len(fresh)
        if covered:
            counts['hidden_accepted']+=len(fresh)
        evidence.extend(fresh)
        if fresh and all(sum(e[1]==c for e in evidence)>=2 for c in range(4)):
            candidate = refit(board,evidence)
            if np.any(candidate != board):
                updates += 1
                if hold_start is not None and not covered:
                    after_outage += 1
            board = candidate
        if covered:
            max_hidden_motion=max(max_hidden_motion,float(np.linalg.norm(board-hold_start,axis=1).max()*1000))
    errors=[]
    for idx,(side,truth) in marks.items():
        _,matrix,_=read_view(folder/f'{idx:03}.json')
        pts,_=project(matrix,board)
        errors.extend(np.linalg.norm(pts[[side,3-side]]-truth,axis=1).round(2).tolist())
    return dict(**counts,updates=updates,updates_before_outage=before_outage,updates_after_outage=after_outage,peak_hidden_displacement_mm=round(max_hidden_motion,3),held_out_errors_px=errors)


if __name__=='__main__':
    args=argparse.ArgumentParser()
    args.add_argument('sweeps',type=Path)
    args.add_argument('captures',type=Path)
    a=args.parse_args()
    torch.set_num_threads(2)
    model=Student().eval()
    model.load_state_dict(torch.load(HERE/'distilled.pt',weights_only=True))
    banks={}
    for prefix in ['517d','a13c']:
        banks[prefix]=examples(a.sweeps,a.captures,prefix,16,np.random.default_rng(47))
    score,threshold=calibration(model,banks['517d'])
    cases=banks['a13c']
    x,pts=predictions(model,[c[1] for c in cases])
    accept=score(x)>=threshold
    report={'visibility_threshold':float(threshold)}
    for kind in ['visible','covered','background']:
        ids=[i for i,c in enumerate(cases) if c[3]==kind]
        report[kind]={'accepted':int(accept[ids].sum()),'tested':len(ids)}
    for scenario in ('original', 'early', 'after_fit_single', 'after_fit'):
        report[scenario]=replay(model,score,threshold,a.sweeps,a.captures,scenario,scenario!="after_fit_single")
    print(json.dumps(report,indent=2))
    (HERE/'visibility-results.json').write_text(json.dumps(report,indent=2)+'\n')
