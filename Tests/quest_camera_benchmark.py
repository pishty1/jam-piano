"""Evaluate saved Quest photos without overlays, camera pose metadata or inferred physical accuracy.

Run with Python, NumPy and Pillow from quest-piano:
  python Tests/quest_camera_benchmark.py --out Captures/diagnostics
  python Tests/quest_camera_benchmark.py --out Captures/diagnostics --native /path/to/libjam_geometry.dylib

Coordinates are native PNG pixels, origin at top left. Each section has analyst-selected adjacent
white seams and one black silhouette. The two oblique bass regions lacking a clear sequence of
white seams use two identifiable A-sharps one octave apart and are explicitly marked as proxies.
The middle-only photo has no physical endpoint with which to verify its absolute octave: MIDI
numbers there identify relative keys in the supplied template. Each optional native seed uses
three key centres outside the two scored keys. Its nominal projection has no metric pose.

"""
import argparse
import csv
import ctypes as ct
from dataclasses import dataclass
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont


@dataclass
class Zone:
    name: str
    seams: tuple
    nose: tuple  # approximate visible nose centre, canonical MIDI
    octave: tuple = ()  # for unresolved seams, approximate centres of octave-spaced black noses


@dataclass
class Photo:
    stamp: str
    seam_line: tuple  # y = intercept + slope*x
    nose_line: tuple
    rear_x: tuple     # rough rear x = offset + scale * nose x
    rear_line: tuple  # rough rear y = offset + scale * rear x
    anchors: tuple    # three raw, manually identified nose centres for optional projected-layout seed
    visible: tuple
    zones: tuple


PHOTOS = [
    Photo('163520595',(712,-.225),(660,-.22),(23,.905),(500,-.208),
          ((51,62),(73,640),(99,1232)),(49,99),(
              Zone('near',(51,101,149,199,247,296),(146,628,54)),
              Zone('far',(951,991,1031,1070,1109,1147),(1082,425,92)))),
    Photo('163525615',(449,-.12),(341,-.074),(-68,.99),(77,.075),
          ((66,55),(85,705),(106,1040)),(66,106),(
              Zone('near',(94,181,261,333),(156,334,68)),
              Zone('far',(872,901),(869,283,94)))),
    Photo('163529255',(194,.119),(216,.013),(-10,1.12),(222,-.187),
          ((22,590),(34,772),(49,1208)),(22,49),(
              Zone('far',(654,680,707,737),(660,223,27)),
              Zone('near',(1036,1099,1168,1247),(1086,233,46)))),
    Photo('163534495',(330,.29),(286,.285),(96,.928),(178,.237),
          ((22,360),(39,730),(58,1221)),(22,58),(
              Zone('far',(326,362,398,434,472,510),(420,402,25)),
              Zone('near',(972,1018,1066,1115,1164,1215),(1164,620,56)))),
    Photo('171150008',(112,.212),(95,.162),(96,.96),(37,.083),
          ((22,302),(39,545),(63,1147)),(22,66),(
              Zone('far',(),(404,164,30),((302,146),(460,174))),
              Zone('near',(937,991,1048,1109,1174),(1074,274,61)))),
    Photo('173129148',(78,.286),(75,.251),(45,1.035),(37,.179),
          ((22,405),(39,600),(70,1198)),(22,70),(
              Zone('far',(),(455,185,27),((405,174),(534,207))),
              Zone('near',(992,1033,1076,1121,1169,1219),(1145,361,68)))),
    Photo('173156609',(269,-.079),(217,-.072),(27,.925),(80,-.079),
          ((78,30),(90,381),(104,778)),(78,106),(
              Zone('near',(23,75,128,180,231,283),(145,212,82)),
              Zone('far',(689,738,788,838,888),(833,156,106)))),
]


def sample(gray, x, y):
    x, y = np.broadcast_arrays(np.asarray(x, dtype=float), np.asarray(y, dtype=float))
    i = np.clip(np.floor(x).astype(int), 0, gray.shape[1]-2)
    j = np.clip(np.floor(y).astype(int), 0, gray.shape[0]-2)
    dx, dy = x-i, y-j
    return ((1-dx)*(1-dy)*gray[j,i] + dx*(1-dy)*gray[j,i+1] +
            (1-dx)*dy*gray[j+1,i] + dx*dy*gray[j+1,i+1])


def locate_nose(gray, guess, slope, manual=None):
    """Intersect two local side profiles with the dark-foot/white-bed transition.

    The analyst's click picks identity, not the answer. Corners are based on the outline;
    the black-on-black shoulder, actual key height and metric accuracy are unlabelled.
    """
    cx, cy = guess[:2]
    if manual is not None:
        # Adjacent dark shafts merge just above these tiny exposed ends. These integer
        # image coordinates were marked in a nearest-neighbour enlargement of the raw PNG.
        return np.array(manual, dtype=float),float('nan'),float('nan')
    x = np.linspace(cx-63, cx+63, 505)
    line = cy + (x-cx)*slope
    prof = np.median([sample(gray,x,line+d) for d in (-5,-6,-7)],axis=0)
    threshold = .5*(np.percentile(prof, 15) + np.percentile(prof, 80))
    bounds = np.flatnonzero(np.diff(np.r_[False, prof < threshold, False]))
    runs = [(x[a], x[b-1]) for a,b in zip(bounds[::2],bounds[1::2]) if x[b-1]-x[a] >= 5]
    low, high = min(runs, key=lambda pair: abs(np.mean(pair)-cx))

    # Refine the front independently on both halves. The centre white seam often meets
    # the nose; exclude it and the sidewall corners when measuring the front transition.
    scan_x = np.r_[np.linspace(low+.18*(high-low),low+.37*(high-low),5),
                   np.linspace(low+.63*(high-low),low+.82*(high-low),5)]
    v_grid = np.arange(-12.,13.,.25)
    front = []
    for xx in scan_x:
        yy = cy+(xx-cx)*slope+v_grid
        vals = sample(gray,xx,yy)
        jump = np.interp(v_grid+1,v_grid,vals)-np.interp(v_grid-1,v_grid,vals)
        j = np.argmax(jump[8:-8])+8
        if jump[j]>=10:
            front.append((xx,yy[j]))
    if len(front)<5:
        raise ValueError(f'Unresolved front near {cx},{cy}')
    fx, fy = np.array(front).T
    tilt, intercept = np.polyfit(fx,fy,1)
    if abs(tilt-slope)>.42:
        raise ValueError(f'Inconsistent nose orientation near {cx},{cy}')

    # At 2-7 px behind the visible foot, estimate each side at half local contrast.
    # The 10-90% radiometric transition is a resolution/blur descriptor, not error.
    edges = []
    transitions, contrasts = [], []
    for side, hint in [(-1,low),(1,high)]:
        points = []
        for depth in (2.5,3.5,4.5,5.5,6.5):
            xs = np.arange(hint-6,hint+6.01,.1)
            ys = tilt*xs+intercept-depth
            vals = sample(gray,xs,ys)
            outside, inside = (vals[:12],vals[-12:]) if side==-1 else (vals[-12:],vals[:12])
            dark, light = np.median(inside), np.median(outside)
            if light-dark<18:
                continue
            # Walk from dark to light. Take nearest transition to independently seeded side.
            amp = (vals-dark)/(light-dark)
            if side==-1:
                amp, xs = amp[::-1], xs[::-1]
            def crossing(f):
                ix = np.flatnonzero((amp[:-1]<f)&(amp[1:]>=f))
                if len(ix)==0:
                    return np.nan
                k = ix[np.argmin(abs(xs[ix]-hint))]
                return xs[k]+(xs[k+1]-xs[k])*(f-amp[k])/(amp[k+1]-amp[k])
            a, middle, b = [crossing(f) for f in (.1,.5,.9)]
            if np.isfinite([a,middle,b]).all():
                transitions.append(abs(a-b)*np.hypot(1,tilt))
                contrasts.append(light-dark)
                points.append((depth,middle))
        if len(points)<3:
            raise ValueError(f'Unresolved side near {cx},{cy}')
        depth, location = np.array(points).T
        # Extrapolate those short side segments to the nose; curved bevels limit interpretation.
        _, side_x = np.polyfit(depth,location,1)
        edges.append(np.array([side_x,tilt*side_x+intercept]))
    return np.array(edges),float(np.median(transitions)),float(np.median(contrasts))


def white_seams(gray, zone, rail):
    a,b = rail
    centres, contrast = [], []
    for guess in zone.seams:
        x = np.arange(guess-3,guess+3.01,.1)
        p = np.median([sample(gray,x,a+b*x+off) for off in (-1,0,1)],axis=0)
        j = np.argmin(p)
        xx = x[j]; yy = a+b*xx
        shoulder = min(np.median(sample(gray,xx+np.arange(3,7),yy+b*np.arange(3,7))),
                       np.median(sample(gray,xx-np.arange(3,7),yy-b*np.arange(3,7))))
        centres.append([xx,yy]);contrast.append(shoulder-p[j])
    return np.array(centres),np.array(contrast)


def nominal_slot(note):
    # Canonical black key centres in units of a white pitch. Only a coarse initialization.
    return 7*(note//12) + {1:.90,3:2.10,6:3.87,8:5.,10:6.13}[note%12]


def projected_layout(photo):
    midi = np.array([n for n in range(photo.visible[0],photo.visible[1]+1)
                     if n%12 in (1,3,6,8,10)],np.int32)
    slots = np.array([nominal_slot(n) for n,_ in photo.anchors])
    xs = np.array([x for _,x in photo.anchors])
    a,b,c = np.linalg.solve(np.array([np.ones(3),slots,-slots*xs]).T,xs)
    y0,ys = photo.nose_line
    x0,xs = photo.rear_x
    yr0,yrs = photo.rear_line
    def point(slot, rear):
        x = (a+b*slot)/(1+c*slot)
        if rear:
            x=x0+xs*x
            return [x,yr0+yrs*x]
        return [x,y0+ys*x]
    quads=[]
    for n in midi:
        s=nominal_slot(n)
        quads.append([point(s-.28,False),point(s+.28,False),point(s+.28,True),point(s-.28,True)])
    return midi,np.array(quads,np.float32)


def native_detector(path):
    lib=ct.CDLL(str(Path(path).resolve()))
    func=lib.jam_geometry_detect
    f32=np.ctypeslib.ndpointer(dtype=np.float32,flags='C_CONTIGUOUS')
    func.argtypes=[np.ctypeslib.ndpointer(dtype=np.uint8,flags='C_CONTIGUOUS'),ct.c_int,ct.c_int,
                   f32,np.ctypeslib.ndpointer(dtype=np.int32,flags='C_CONTIGUOUS'),ct.c_int,f32,f32]
    func.restype=ct.c_int
    def detect(image,midi,quads):
        rgba=np.ascontiguousarray(np.array(image.convert('RGBA'))[::-1])
        observed=np.zeros((len(midi),4,3),np.float32); stats=np.zeros(32,np.float32)
        code=func(rgba,image.width,image.height,quads,midi,len(midi),observed,stats)
        return code,observed
    return detect


def font(size,bold=False):
    for name in (('Arial Bold.ttf' if bold else 'Arial.ttf'),
                 ('DejaVuSans-Bold.ttf' if bold else 'DejaVuSans.ttf')):
        try: return ImageFont.truetype(name,size)
        except OSError: pass
    return ImageFont.load_default(size=size)


def make_figure(out, indexed):
    # Two 3x native-pixel crops from the same raw image, with scaling kept identical.
    rgb,near,far = indexed[1]
    fig=Image.new('RGB',(950,406),'#112126'); draw=ImageDraw.Draw(fig)
    draw.text((24,18),'What one Quest camera frame resolves',font=font(27,True),fill='white')
    draw.text((25,59),'16:35:25 UTC   /   Original 1280 × 960   /   Both crops enlarged 3×',font=font(17),fill='#bbd1d2')
    for col,entry in enumerate([near,far]):
        row,edges,centres=entry
        cx,cy=edges.mean(0); left=int(cx)-71; top=int(cy)-28; scale=3
        crop=rgb.crop((left,top,left+142,top+70)).resize((426,210),Image.Resampling.NEAREST)
        x0=25+col*475;y0=99;fig.paste(crop,(x0,y0))
        for x,y in edges:
            xx=x0+(x-left)*scale;yy=y0+(y-top)*scale
            draw.ellipse((xx-4,yy-4,xx+4,yy+4),outline='#60f3d8',width=2)
        name='Near' if col==0 else 'Far'
        draw.text((x0,321),f"{name}   {row['nose_px']} px nose",font=font(20,True),fill='#8ce6d7')
        draw.text((x0,350),f"Adjacent white-key pitch   {row['pitch_px']} px",font=font(16),fill='white')
    draw.text((25,380),'Mint circles mark the measured dark foot. The raised top meets the foot at a different contour.',font=font(15),fill='#bbd1d2')
    fig.save(out/'quest-camera-visibility.png')


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--captures',type=Path,default=Path('Captures'))
    p.add_argument('--out',type=Path,required=True)
    p.add_argument('--native',type=Path)
    p.add_argument('--seed-shift',type=float,default=0.,
                   help='Shift native initial quads horizontally in units of local white pitch (e.g. 0.15)')
    args=p.parse_args(); args.out.mkdir(parents=True,exist_ok=True)
    detect=native_detector(args.native) if args.native else None
    rows=[];native_rows=[];native_frames=[];indexed=[]
    for photo in PHOTOS:
        files=list(args.captures.glob(f'jam-*T{photo.stamp}Z-*/*-camera.png'))
        if len(files)!=1: raise ValueError(f'Expected one raw photo for {photo.stamp}')
        image=Image.open(files[0]).convert('RGB')
        if image.size!=(1280,960): raise ValueError('Unexpected raw resolution')
        gray=np.asarray(image)@np.array([.2126,.7152,.0722])
        midi,seed=projected_layout(photo)
        if detect:
            pitch=np.linalg.norm(seed[:,1]-seed[:,0],axis=1)/.56
            seed[:,:,0]+=args.seed_shift*pitch[:,None]
            code,observed=detect(image,midi,seed)
            native_frames.append(dict(time_utc=photo.stamp,model_keys=len(midi),returned_keys=code,
                visible_nose_corners=int(np.sum(observed[:,:2,2]>0)),rear_corners_reported=int(np.sum(observed[:,2:,2]>0))))
        two=[]
        # These two 10 px distal feet are visible at the base; there is insufficient
        # independent sidewall length to fit and extrapolate the two side profiles.
        hand = {(455,185):((450,184),(460,187)),(534,207):((529,205),(539,207))} if photo.stamp=='173129148' else {}
        for zone in photo.zones:
            edge,transition,contrast=locate_nose(gray,zone.nose,photo.seam_line[1],hand.get(zone.nose[:2]))
            shifts = []
            if zone.nose[:2] not in hand:
                # Repeat the independent raw-label calculation with small changes to its
                # coarse ROI. This measures annotation sensitivity, not true corner error.
                x0,y0=zone.nose[:2]
                for dx,dy in ((1,0),(-1,0),(2,1),(-2,-1),(0,2),(0,-2)):
                    try:
                        shifted=locate_nose(gray,(x0+dx,y0+dy),photo.seam_line[1])[0]
                    except ValueError:
                        continue
                    shifts.extend(np.linalg.norm(shifted-edge,axis=1))
            centres,dips=white_seams(gray,zone,photo.seam_line)
            if len(centres)>1:
                pitch=np.median(np.linalg.norm(np.diff(centres,axis=0),axis=1))
                method='direct adjacent white gaps'
            else:
                ends=[locate_nose(gray,g,photo.seam_line[1],hand.get(g))[0].mean(0) for g in zone.octave]
                pitch=np.linalg.norm(ends[1]-ends[0])/7
                method='octave span / 7; individual white gaps unresolved'
            row=dict(time_utc=photo.stamp,region=zone.name,pitch_px=round(pitch,1),pitch_method=method,
                     seams=len(centres),median_gap_luma_dip=round(float(np.median(dips)),1) if len(dips) else '',
                     nose_px=round(np.linalg.norm(edge[1]-edge[0]),1),
                     reference_method='raw contour fit' if zone.nose[:2] not in hand else 'integer hand-marked silhouette',
                     ref_roi_perturb_p90_px=round(np.percentile(shifts,90),2) if shifts else '',
                     ref_roi_perturb_max_px=round(max(shifts),2) if shifts else '',side_transition_10_90_px=round(transition,1) if np.isfinite(transition) else '',
                     side_contrast_luma=round(contrast,1) if np.isfinite(contrast) else '',left_x=round(edge[0,0],2),left_y=round(edge[0,1],2),
                     right_x=round(edge[1,0],2),right_y=round(edge[1,1],2))
            rows.append(row);two.append((row,edge,centres))
            if detect:
                idx=np.where(midi==zone.nose[2])[0][0]
                for side in range(2):
                    x,y,confidence=observed[idx,side]
                    baseline=np.linalg.norm(seed[idx,side]-edge[side])
                    native_rows.append(dict(time=photo.stamp,region=zone.name,midi=zone.nose[2],corner=['low','high'][side],
                       return_code=code,seed_error_px=round(baseline,2),confidence=round(float(confidence),3),
                       detected_error_px=round(np.linalg.norm([x-edge[side,0],y-edge[side,1]]),2) if confidence>0 else ''))
        indexed.append((image,*two))
    def save(name,data):
        with (args.out/name).open('w',newline='') as f:
            w=csv.DictWriter(f,data[0]);w.writeheader();w.writerows(data)
    save('quest-camera-measurements.csv',rows);make_figure(args.out,indexed)
    if native_rows:
        save('quest-camera-detections.csv',native_rows)
        save('quest-camera-frame-results.csv',native_frames)
    for r in rows:
        print(r['time_utc'],r['region'],r['pitch_px'],r['nose_px'],r['side_transition_10_90_px'],r['pitch_method'])


if __name__=='__main__':
    main()
