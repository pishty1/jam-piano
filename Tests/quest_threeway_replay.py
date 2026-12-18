"""Compare transferable keyboard shape corrections, conditional on each saved projection."""
import argparse
import csv
import subprocess
import tempfile
from collections import defaultdict
from pathlib import Path
import cv2
import numpy as np
from PIL import Image
from scipy.optimize import least_squares
from quest_camera_benchmark import native_detector
from quest_white_geometry_benchmark import detector
from quest_threeway_features import INFO, KINDS, OUT, ROOT, WHITE, features, proj, raw, samples

METHODS=('Current','Canny','TEED')
LIB=ROOT/'Assets/Plugins/macOS/libjam_geometry.dylib'

def write_table(path,rows):
    with path.open('w') as f:
        w=csv.DictWriter(f,fieldnames=rows[0])
        w.writeheader()
        w.writerows(rows)

def native_evidence(work):
    white=detector(LIB)
    black=native_detector(LIB)
    data={}
    for t in INFO:
        fs=features(t)
        h=np.array(INFO[t]['H'])
        rgb=raw(t)
        rgba=np.ascontiguousarray(cv2.cvtColor(rgb,cv2.COLOR_BGR2RGBA)[::-1])
        rgba.tofile(work/(t+'.rgba'))
        obs={}
        keys=[]
        rows=[]
        for key,f in fs.items():
            if f.kind not in ('seam','front'):continue
            direction=f.pitch if f.kind=='seam' else proj(h,f.uv+[0,.15])-f.center
            keys.append(key)
            rows.append([*f.a,*f.b,*f.pitch,*direction,int(f.kind=='front'),f.slot])
        lines=white(rgba,rows)
        for key,line in zip(keys,lines):
            if not line[-1]:continue
            f=fs[key]
            obs[key]=float((line[2]-line[:2]@f.center)/(line[:2]@f.normal))
        tips=[f for f in fs.values() if f.kind=='tip']
        quads=np.ascontiguousarray([[f.a,f.b,proj(h,[f.uv[0]+.28,1]),proj(h,[f.uv[0]-.28,1])] for f in tips],np.float32)
        midi=np.array([WHITE[f.slot]-1 for f in tips],np.int32)
        code, observed=black(Image.fromarray(rgb[:,:,::-1]),midi,quads)
        if code<0:raise ValueError(f'native black geometry error {code}')
        for f,quad in zip(tips,observed):
            if np.all(quad[:2,2]>0):
                obs['tip',f.slot]=float((quad[:2,:2].mean(axis=0)-f.center)@f.normal)
        with (work/(t+'.probes')).open('w') as stream:
            for f in fs.values():
                if f.kind!='rear':continue
                d=(proj(h,f.uv+[0,.002/.15])-proj(h,f.uv-[0,.002/.15]))/.004
                print(f.slot,*f.a,*f.b,*f.center,*d,file=stream)
        data[t]=obs
    subprocess.run(['bash',str(ROOT/'Tests/quest_threeway_rear.sh'),str(work)],check=True)
    for t in INFO:
        fs=features(t)
        for row in (work/(t+'.rear')).read_text().splitlines():
            s,x,y=map(float,row.split())
            f=fs['rear',int(s)]
            data[t]['rear',int(s)]=float((np.array([x,y])-f.center)@f.normal)
    return data

def edge_offset(im,f):
    # Search the local strip for a coherent line near the proposed physical boundary.
    pitch=np.linalg.norm(f.pitch)
    bound=min(22., (.35 if f.kind=='seam' else .45)*pitch)
    ds=np.arange(-np.floor(bound),np.floor(bound)+.25,.5)
    length=np.linalg.norm(f.b-f.a)
    along=np.linspace(-.31,.31,11)*length
    if f.kind=='tip':along=along[np.abs(along)>.09*length]
    stripe=samples(im,f,ds,along)
    support=np.median(stripe,axis=1)
    j=int(np.argmax(support))
    if j==0 or j==len(ds)-1 or support[j]<.105:return None
    # Reject a competing boundary well away from the strongest one.
    distant=np.abs(ds-ds[j])>max(3.5,pitch*.09)
    if np.any(distant) and np.max(support[distant])>.89*support[j]:return None
    return float(ds[j])

def collect(cache):
    with tempfile.TemporaryDirectory() as tmp: native=native_evidence(Path(tmp))
    all_rows=[]
    for t,info in INFO.items():
        fs=features(t)
        with np.load(cache/(t+'.npz')) as z:
            maps={'Canny':z['canny'].astype('float32')/255,'TEED':z['teed'].astype('float32')}
        # Identical one-pixel smoothing and line reader on both edge confidence maps.
        maps={k:cv2.GaussianBlur(v,(5,5),.9) for k,v in maps.items()}
        for key,f in fs.items():
            for method in METHODS:
                off=native[t].get(key) if method=='Current' else edge_offset(maps[method],f)
                if off is not None and np.isfinite(off):
                    all_rows.append(dict(capture=t,group=info['group'],region=info['register'],method=method,
                                         feature=f.kind,slot=f.slot,normal_px=off,jac=f.jac,u=f.uv[0]))
    return all_rows

def fit(rows,kind):
    # End parameters interpolate across the same board; a feature with no evidence keeps its seed.
    # Balance views so a close-up with more detections cannot dominate another exposure.
    if not rows:return np.zeros(2)
    counts=defaultdict(int)
    for r in rows:counts[r['capture']]+=1
    u=np.array([r['u']/52 for r in rows])
    design=np.column_stack([1-u,u])
    jac=np.array([r['jac'] for r in rows])
    offset=np.array([r['normal_px'] for r in rows])
    weight=np.array([1/counts[r['capture']] for r in rows])
    bound=.4 if kind=='seam' else .18
    def residual(p):
        error=(design@p)*jac-offset
        # Smooth Huber in pixel units, then weight each contributing image equally.
        robust=np.sign(error)*np.sqrt(2*(np.hypot(2.,error)-2.)*2.)
        return np.r_[np.sqrt(weight)*robust, .35*p/bound]
    return least_squares(residual,np.zeros(2),bounds=(-bound,bound)).x

def replay(evidence):
    with (OUT/'reference.csv').open() as f:ref=list(csv.DictReader(f))
    groups=sorted({v['group'] for v in INFO.values()})
    results=[]; parameters=[]
    by_capture={t:features(t) for t in INFO}
    for group in groups:
        for method in ('Seed',*METHODS):
            for k in KINDS:
                train=[r for r in evidence if r['method']==method and r['group']!=group and r['feature']==k]
                par=fit(train,k)
                parameters.append(dict(holdout=group,method=method,feature=k,train_observations=len(train),
                                       bass_delta=par[0],treble_delta=par[1]))
                for r in ref:
                    t=r['capture']
                    if INFO[t]['group']!=group or r['feature']!=k:continue
                    s=int(r['slot'])
                    f=by_capture[t][k,s]
                    h=np.array(INFO[t]['H'])
                    delta=np.interp(f.uv[0],[0,52],par)
                    axis=np.array([1,0]) if k=='seam' else np.array([0,1])
                    # Score signed point-to-line distance at the physical reference, including perspective.
                    endpoints=proj(np.linalg.inv(h),np.array([f.a,f.b]))
                    a,b=proj(h,endpoints+delta*axis)
                    tangent=(b-a)/np.linalg.norm(b-a)
                    normal=np.array([-tangent[1],tangent[0]])
                    if normal@f.normal<0:normal=-normal
                    xy=np.array([float(r['x']),float(r['y'])]);err=float((xy-a)@normal)
                    projection=xy-err*normal
                    results.append(dict(group=group,capture=t,region=INFO[t]['register'],method=method,feature=k,
                                        slot=s,error_px=abs(err),signed_error_px=err,reference_x=xy[0],
                                        reference_y=xy[1],prediction_x=projection[0],prediction_y=projection[1]))
    return results,parameters


def main():
    ap=argparse.ArgumentParser()
    ap.add_argument('cache',type=Path)
    args=ap.parse_args()
    evidence=collect(args.cache)
    write_table(OUT/'fit-evidence.csv',evidence)
    results,parameters=replay(evidence)
    write_table(OUT/'held-out-errors.csv',results)
    write_table(OUT/'fitted-parameters.csv',parameters)
    for m in ('Seed',*METHODS):
        print(m)
        for g in ('ALL','16:35','17:31','20:25'):
            print(g,[np.round(np.percentile([r['error_px'] for r in results if r['method']==m and r['region']==side and (g=='ALL' or r['group']==g)],[50,90]),2).tolist() for side in ('bass','treble')])
if __name__=='__main__':main()
