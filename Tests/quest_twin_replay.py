"""Preliminary archived-image control. These camera poses are estimated from white rails."""
import argparse
import csv
import json
import sys
from pathlib import Path
import cv2
import numpy as np
from scipy.optimize import least_squares
from quest_threeway_landmarks import ANCHORS
from quest_threeway_features import OUT,ROOT,features
sys.path.insert(0,str(ROOT/'Tools'))
from piano_twin import Keyboard,fit,project,write_model,segment,distance

MIDDLE='124121752'
# Raw-only rail intersections for camera registration. No tip observations used.
MID_ANCHORS=[(9,0,209,520),(12,0,324,541),(23,0,815,638),(26,0,974,668),
             (9,1,315,302),(12,1,419,312),(23,1,857,368),(26,1,997,385)]
# Other image locations on the raw and the current overlay, in the same exposure.
MID_POINTS=[('tip',15,(481,482),(518,397)),('tip',17,(555,495),(584,455)),
            *[('seam',s,(x,575),(u,575)) for s,x,u in
              [(17,531.5,518.5),(18,578.5,562),(19,626.5,611.5),(20,674.5,658.5),(21,723.5,703.5)]],
            *[('front',s,(x,y),(x,v)) for s,x,y,v in
              [(7,150,508,513),(17,550,586,588),(22,800,635,638),(26,1000,674,675),(30,1200,712,714)]]]


def camera(anchors):
    anchors=np.array(anchors)
    chart=np.c_[anchors[:,0]*23.5,anchors[:,0]*0,anchors[:,1]*150.]
    coords=anchors[:,2:].astype(float)
    def K(f): return np.array([[f,0,639.5],[0,f,479.5],[0,0,1.]])
    ok,r,t=cv2.solvePnP(chart,coords,K(800),None)
    if not ok: raise ValueError('Camera pose unavailable')
    def residual(p):
        pixels=cv2.projectPoints(chart,p[:3],p[3:6],K(p[-1]),None)[0].reshape(-1,2)
        return (pixels-coords).ravel()
    p=least_squares(residual,np.r_[r.ravel(),t.ravel(),800.],
                    bounds=([-np.inf]*6+[480],[np.inf]*6+[1400]),loss='soft_l1').x
    R=cv2.Rodrigues(p[:3])[0]; eye=-R.T@p[3:6]
    if eye[1]<0: R[:,1]*=-1;eye[1]*=-1
    return K(p[-1])@np.c_[R,p[3:6]],eye/1000


def main():
    ap=argparse.ArgumentParser(description=__doc__);ap.add_argument('output',type=Path)
    ap.add_argument('--edges',type=Path)
    args=ap.parse_args();frames={}
    for tag,anchors in {**ANCHORS,MIDDLE:MID_ANCHORS}.items():
        P,eye=camera(anchors)
        path=next((ROOT/'Captures').glob(f'*T{tag}Z-*/*-camera.png'))
        frames[tag]=dict(name=tag,P=P,eye=eye,image=path,cache=args.edges/(tag+'.npz') if args.edges else None)
    train=['163534495','163525615','173129148','173156609']
    judges=['202524517','202528438',MIDDLE]
    model=Keyboard(23.5,150)
    q,count=fit(model,[frames[k] for k in train])
    write_model(args.output,model,q)
    lines,_=model.geometry(q)
    checks=[]
    def add(t,key,physical,baseline):
        P=frames[t]['P']
        twin=distance(segment(P,key,lines[key]),physical)
        checks.append(dict(frame=t,feature=key[0],slot=key[1],current_px=baseline,twin_px=twin))
    with (OUT/'reference.csv').open() as f:
        for row in csv.DictReader(f):
            t=row['capture']
            if t not in judges: continue
            key=(row['feature'],int(row['slot']))
            px=np.array([float(row['x']),float(row['y'])])
            virtual=features(t)[key]
            add(t,key,px,distance([virtual.a,virtual.b],px))
    for kind,s,xy,uv in MID_POINTS:
        key=(kind,s);edge=segment(frames[MIDDLE]['P'],key,lines[key])
        # Parallel local edge through the manually picked cyan feature.
        add(MIDDLE,key,np.array(xy),distance([uv,np.array(uv)+edge[1]-edge[0]],xy))
    for t in judges:
        img=cv2.imread(str(frames[t]['image']))
        for k,line in lines.items():
            ab=segment(frames[t]['P'],k,line)
            if np.isfinite(ab).all() and np.max(abs(ab))<10000:
                cv2.line(img,*ab.round().astype(int),(200,205,20),1,cv2.LINE_AA)
        cv2.imwrite(str(args.output/(t+'-twin.png')),img)
    report=dict(train=train,held_out=judges,training_edges=count,checks=checks,
                pose='Estimated from separate physical white rail landmarks in each image. Nominal metric scale.')
    (args.output/'archive-comparison.json').write_text(json.dumps(report,indent=1))
    for tag in judges:
        rows=[r for r in checks if r['frame']==tag]
        print(tag,'median / worst px',[[round(float(v),1) for v in np.percentile([r[k] for r in rows],[50,100])] for k in ('current_px','twin_px')])
    print('Middle notes:',checks[-len(MID_POINTS):][:2])


if __name__=='__main__': main()
