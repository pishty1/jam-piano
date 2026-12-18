"""White seams and front lips in original Quest camera captures.

Requires Pillow and NumPy. Run from quest-piano. Only the shared library receives pixels
from the camera. A same-exposure overlay supplies the initial projected seam and lip lines.
"""
import argparse
import csv
import ctypes as ct
import struct
from dataclasses import dataclass
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw
from quest_camera_benchmark import font, sample


@dataclass
class Frame:
    time: str
    span: tuple
    lip: tuple  # approximate projected UPPER lip rail; used only to locate cyan strokes
    depth: float
    raw_scan: tuple  # independent raw-only white reference scanline
    raw_seams: tuple = ()
    raw_lip: tuple = ()
    first_exterior_front_x: float = None


EXAMPLES=[
    Frame('192352894',(23,1252),(446,.0555),58,(407,.050),(51,109,167,226,284,343,401,459,517,575,633,691,749,808,866,924,983,1041,1098,1157,1217),(440,.050)),
    Frame('173156609',(18,916),(305,-.077),50,(269,-.079),(23,75,127,180,231,283,335,386,437,487,538,588,638,689,738,788,839,888),(305,-.079)),
    Frame('194332673',(348,1276),(301,.191),36,(274,.190),
          (382,405,430,455,481,508,536,565,595,626,659,694,729,766,803,844,885,929,974,1022,1072,1124,1179,1237),
          (302,.19),341),
]


def runs(mask):
    out=np.flatnonzero(np.diff(np.r_[False,mask,False]))
    return zip(out[::2],out[1::2])


def photo(captures,frame):
    p=next(captures.glob(f'*T{frame.time}Z-*'))
    raw,over=[np.asarray(Image.open(next(p.glob(f'*-{kind}.png'))).convert('RGB'),dtype=float)
              for kind in ('camera','overlay')]
    # Isolate digital ink, including dim subpixel strokes near the rasterized corners.
    d=np.array([14,214,182])-raw
    alpha=np.clip(np.sum((over-raw)*d,axis=2)/np.maximum(1,np.sum(d*d,axis=2)),0,1)
    rgb=raw.astype(np.uint8)
    rgba=np.concatenate((rgb,np.full((*rgb.shape[:2],1),255,np.uint8)),axis=2)
    return np.ascontiguousarray(rgba[::-1]),raw@np.array([.2126,.7152,.0722]),alpha


def seeds(alpha,frame):
    a,b=frame.lip
    xmin,xmax=frame.span
    xx=np.arange(xmin,xmax)
    def lip(x): return a+b*x
    def cut(depth):
        sig=sample(alpha,xx,lip(xx)-depth)
        return np.array([np.average(xx[i:j],weights=sig[i:j]) for i,j in runs(sig>.25) if 1<=j-i<=5])
    def toplip(x):
        # First of the two cyan horizontal strokes. The lower is the bottom of
        # the modeled front face; the benchmark labels the physical top-to-face transition.
        seed=lip(x)
        vals=[]
        for dx in (-7.,-4.,4.,7.):
            xx=x+dx; yy=np.arange(int(lip(xx))-6,int(lip(xx))+7,.25)
            sig=sample(alpha,xx,yy)
            sections=[(i,j) for i,j in runs(sig>.27) if 1<=j-i<=13]
            if sections:
                i,j=sections[0]
                vals.append(np.average(yy[i:j],weights=sig[i:j])-b*dx)
        return np.median(vals) if vals else seed
    centres=cut(.7*frame.depth)
    cuts=[(d,cut(d)) for d in np.linspace(.28*frame.depth,.98*frame.depth,17)]
    fronts=[];rears=[]
    for xc in centres:
        points=[]
        for d,v in cuts:
            if not len(v):continue
            x=v[np.argmin(abs(v-xc))]
            if abs(x-xc)<13:
                points.append((x,lip(x)-d))
        if len(points)<9:continue
        X,Y=np.array(points).T
        slope,x0=np.polyfit(Y-Y.mean(),X,1)
        if np.max(np.abs(X-x0-slope*(Y-Y.mean())))>2:continue
        yf=toplip(xc)
        for _ in range(2):
            xf=x0+slope*(yf-Y.mean());yf=toplip(xf)
        yr=yf-frame.depth;xr=x0+slope*(yr-Y.mean())
        fronts.append(np.array([xf,yf])); rears.append(np.array([xr,yr]))
    features=[]
    for j,(front,rear) in enumerate(zip(fronts,rears)):
        neighbour=min(j,len(fronts)-2);pitch=fronts[neighbour+1]-fronts[neighbour]
        if j>0 or frame.first_exterior_front_x is None:
            features.append([*front,*rear,*pitch,*pitch,0,j])
        if j+1<len(fronts):
            f2=fronts[j+1];toward=(rear-front+rears[j+1]-f2)*.5
            features.append([*front,*f2,*pitch,*toward,1,j])
    return np.array(features,np.float32)


def write_fixture(path,rgba,features):
    path.parent.mkdir(parents=True,exist_ok=True)
    height,width=rgba.shape[:2]
    path.write_bytes(struct.pack('<iii',width,height,len(features))+rgba.tobytes()+features.astype('<f4').tobytes())



def raw_reference(gray,frame):
    # Correspondences are marked independently from the original raw PNG: left-to-right
    # dark gaps at this scanline, paired by physical order. No rendered points are used.
    a,b=frame.raw_scan
    lip_a,lip_b=frame.raw_lip
    end_visible=frame.first_exterior_front_x is not None
    reference={}
    raw_front=[frame.first_exterior_front_x] if end_visible else []
    for index,guess in enumerate(frame.raw_seams,start=len(raw_front)):
        centres=[]
        for dy in (range(-8,9,2) if end_visible else (-9,-4,0,4,9)):
            y=a+b*guess+dy
            radius=7.5 if end_visible else 6.
            x=np.arange(guess-radius,guess+radius+.01,.125)
            # Require a dark valley relative to *both* white neighbours. Reject
            # ambiguous boundary picks instead of growing the search toward the overlay.
            flank=3.8 if end_visible else 4.
            response=np.minimum(sample(gray,x-flank,y),sample(gray,x+flank,y))-sample(gray,x,y)
            k=np.argmax(response)
            if k<2 or k>=len(x)-2 or response[k]<(4.5 if end_visible else 6): continue
            w=np.maximum(0,response-response[k]+8);near=abs(x-x[k])<1.6
            centres.append([np.average(x[near],weights=w[near]),y])
        if len(centres)<3:
            raise ValueError(f'Unobservable reference seam {frame.time} slot {index}')
        xy=np.array(centres)
        reference[(0,index)]=xy
        slope,front=np.polyfit(xy[:,1]-xy[:,1].mean(),xy[:,0],1)
        yf=lip_a+lip_b*guess
        raw_front.append(front+slope*(yf-xy[:,1].mean()))
    for i,(lo,hi) in enumerate(zip(raw_front,raw_front[1:])):
        lip=[]
        for u in ((.28,.40,.50,.60,.72) if end_visible else (.30,.50,.70)):
            x=lo+u*(hi-lo); y0=lip_a+lip_b*x
            yy=np.arange(y0-8,y0+8.01,.125)
            # The upper/front transition is bright top to darker fascia. The lower
            # plastic-to-case boundary lies outside this raw-only reference window.
            drop=np.median([sample(gray,x+dx,yy-1.5)-sample(gray,x+dx,yy+1.5) for dx in (-1,0,1)],axis=0)
            k=np.argmax(drop)
            if k<2 or k>=len(yy)-2 or drop[k]<15: continue
            near=abs(yy-yy[k])<1.6;w=np.maximum(0,drop-drop[k]+12)
            lip.append([x,np.average(yy[near],weights=w[near])])
        if len(lip)<2:raise ValueError(f'Unobservable reference lip {frame.time} slot {i}')
        reference[(1,i)]=np.array(lip)
    return reference


def detector(path):
    lib=ct.CDLL(str(path.resolve()))
    f=lib.jam_geometry_white
    f32=np.ctypeslib.ndpointer(dtype=np.float32,flags='C_CONTIGUOUS')
    f.argtypes=[np.ctypeslib.ndpointer(dtype=np.uint8,flags='C_CONTIGUOUS'),ct.c_int,ct.c_int,f32,ct.c_int,f32]
    f.restype=ct.c_int
    def apply(rgba,features):
        features=np.ascontiguousarray(features,np.float32)
        lines=np.zeros((len(features),8),np.float32)
        code=f(rgba,rgba.shape[1],rgba.shape[0],features,len(features),lines)
        if code<0:raise ValueError(f'Native error {code}')
        return lines
    return apply


def fit_shared(features,lines,allow_span):
    # The affine option adds a linear change across image x to the same displacement
    # for every key. No depth trend or independent per-point offset is available.
    ok=(lines[:,7]>0)&np.isfinite(lines).all(axis=1)
    if min(np.sum(ok&(features[:,8]==k)) for k in (0,1))<2:return None
    normals=lines[ok,:2].astype(float)
    mid=.5*(features[ok,:2]+features[ok,2:4])
    delta=lines[ok,2]-np.sum(normals*mid,axis=1)
    matrix=normals
    if allow_span:
        span=(mid[:,0]-640)/640
        matrix=np.column_stack((normals,normals*span[:,None]))
    if np.linalg.cond(matrix)>20:return None
    weights=np.ones(len(delta))
    for _ in range(6):
        t=np.linalg.lstsq(matrix*weights[:,None],delta*weights,rcond=None)[0]
        # Equal per-feature influence initially, then Huber weights for inconsistent detections.
        weights=np.sqrt(np.minimum(1,2/np.maximum(.001,abs(matrix@t-delta))))
    return t


def corrected(feature,t):
    now=feature.copy()
    for j in (0,2):
        shift=t[:2]
        if len(t)==4:shift=shift+t[2:]*(feature[j]-640)/640
        now[j:j+2]+=shift
    return now


def line_error(feature,points):
    start=feature[:2];end=feature[2:4]
    along=end-start
    normal=np.array([-along[1],along[0]])/np.linalg.norm(along)
    return np.median(abs((points-start)@normal))


def benchmark(frame,rgba,features,reference,detect):
    # The two folds have disjoint keyboard regions. Only the included projected seed
    # features are given to the native extractor. No reference coordinates enter the fit.
    rows=[];folds=[];models={}
    for fold in (0,1):
        use=(features[:,9].astype(int)//4)%2==fold
        train=features[use];test=features[~use]
        lines=detect(rgba,train) if detect else None
        t=fit_shared(train,lines,False) if detect else None
        affine=fit_shared(train,lines,True) if detect else None
        models[fold]=affine
        if detect:
            available=lines[:,7]>0
            folds.append(dict(time=frame.time,fold=fold,train_seams=int(sum(train[:,8]==0)),
                native_seams=int(sum(available&(train[:,8]==0))),train_lips=int(sum(train[:,8]==1)),
                native_lips=int(sum(available&(train[:,8]==1))),shift_x=round(t[0],2) if t is not None else '',
                shift_y=round(t[1],2) if t is not None else '',
                affine_x=round(affine[0],2) if affine is not None else '',affine_y=round(affine[1],2) if affine is not None else '',
                span_dx=round(affine[2],2) if affine is not None else '',span_dy=round(affine[3],2) if affine is not None else ''))
        for f in test:
            k,slot=map(int,f[8:10])
            points=reference[(k,slot)]
            rows.append(dict(time=frame.time,fold=fold,kind=('seam','lip')[k],slot=slot,raw_stations=len(points),
                before=round(line_error(f,points),3),
                translation=round(line_error(corrected(f,t),points),3) if t is not None else '',
                affine=round(line_error(corrected(f,affine),points),3) if affine is not None else ''))
    return rows,folds,models


def diagnostic(path,rgba,features,points,model):
    # The C4 and D4 areas fall in the same held-out block. All cyan lines in this
    # illustration were absent from the fitted fold, including their whole key slots.
    crop=(683,388,838,503)
    image=Image.fromarray(rgba[::-1,:,:3]).crop(crop).resize((465,345),Image.Resampling.NEAREST)
    fig=Image.new('RGB',(990,473),'#132228');d=ImageDraw.Draw(fig)
    d.text((22,12),'White-key alignment on held-out notes',fill='white',font=font(24,True))
    d.text((22,49),'Quest camera  /  19:23:52 UTC  /  Same exposure, 3× pixel detail',fill='#b2c8c8',font=font(17))
    for side,label in enumerate(('Captured outline','Shared 2D correction')):
        x0=21+side*492; y0=103
        fig.paste(image,(x0,y0)); d.text((x0,77),label,fill='white',font=font(17,True))
        # Draw into the original crop to clip lines exactly at its edges.
        layer=image.copy();pen=ImageDraw.Draw(layer)
        transform=lambda xy:((xy[0]-crop[0])*3,(xy[1]-crop[1])*3)
        for f in features:
            kind,slot=map(int,f[8:10])
            if slot//4%2!=1:continue
            now=f if side==0 else corrected(f,model)
            pen.line((transform(now[:2]),transform(now[2:4])),fill='#4fd9df',width=2)
            for point in points[kind,slot]:
                x,y=transform(point);pen.ellipse((x-2,y-2,x+2,y+2),fill='#ffbd62')
        fig.paste(layer,(x0,y0))
    d.text((22,451),'Gold dots are measurements from the raw photo. The fit used other four-key regions.',font=font(14),fill='#e4d8ba')
    fig.save(path)


def save(path,rows):
    if not rows:return
    with path.open('w',newline='') as target:
        writer=csv.DictWriter(target,rows[0]);writer.writeheader();writer.writerows(rows)


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--captures',type=Path,default=Path('Captures'))
    p.add_argument('--native',type=Path,help='macOS libjam_geometry.dylib exporting jam_geometry_white')
    p.add_argument('--fixture',type=Path,help='serialize first selected photo and its projected seeds')
    p.add_argument('--time',choices=[f.time for f in EXAMPLES],help='select one capture by its UTC time')
    p.add_argument('--out',type=Path,required=True)
    args=p.parse_args();args.out.mkdir(parents=True,exist_ok=True)
    detect=detector(args.native) if args.native else None
    rows=[];folds=[]
    selected=[v for v in EXAMPLES if not args.time or v.time==args.time]
    for frame in selected:
        rgba,g,alpha=photo(args.captures,frame)
        f=seeds(alpha,frame);ref=raw_reference(g,frame)
        if set(map(tuple,f[:,8:10].astype(int)))!=set(ref):raise ValueError('Seed/reference count mismatch')
        if frame is selected[0] and args.fixture:write_fixture(args.fixture,rgba,f)
        result,metrics,models=benchmark(frame,rgba,f,ref,detect)
        rows.extend(result);folds.extend(metrics)
        for family in ('seam','lip'):
            subset=[r for r in result if r['kind']==family]
            before=[r['before'] for r in subset]
            tx=[r['translation'] for r in subset if r['translation']!=''];aff=[r['affine'] for r in subset if r['affine']!='']
            print(frame.time,family,len(subset),'features;',sum(r['raw_stations'] for r in subset),'raw stations',
                  'median/p90 before',np.round(np.percentile(before,[50,90]),2),
                  'translation',np.round(np.percentile(tx,[50,90]),2) if tx else 'unevaluated',
                  'global affine',np.round(np.percentile(aff,[50,90]),2) if aff else 'unevaluated')
            if detect and frame is EXAMPLES[0] and (len(aff)!=len(subset) or np.median(aff)>=np.median(before)/2):
                raise AssertionError(f'Insufficient cross-region improvement in the 19:23:52 {family} regression')
        for m in metrics:print('fold',m)
        if detect and frame is EXAMPLES[0]:
            # No image evidence from a featureless exposure, even with exactly the same seeds.
            uniform=rgba.copy();uniform[:,:,:3]=90
            blank=detect(uniform,f);assert not np.any(blank[:,7]>0)
            print('Blank-image control: zero accepted lines.')
            diagnostic(args.out/'white-holdout-comparison.png',rgba,f,ref,models[0])
    save(args.out/'white-holdout-features.csv',rows)
    save(args.out/'white-holdout-folds.csv',folds)


if __name__=='__main__':main()
