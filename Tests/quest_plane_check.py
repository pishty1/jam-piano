"""Fit only the board to the stored Quest exposures and validate before refining keys."""
import json
from pathlib import Path
import sys
import cv2
import numpy as np

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'Tools'))
from piano_twin import Keyboard, distance, fit, load_scan, original_line, project, segment, write_model
from piano_plane import fit_plane, transformed

DATA=ROOT/'Captures/diagnostics'
# Raw pixel references in the two low exposures. The front-rail samples were
# taken at the top-to-lip transition and the C8 samples at the key-to-case edge.
LOW={
    'f82':('016',[(26,446,510),(34,685,525),(42,823,534),(48,894,540)],[(903,475),(916,510)]),
    'b9d':('014',[(18,449,408),(26,696,527),(34,828,590),(42,909,629),(48,953,650)],[(969,621),(976,645)])
}


def evaluate(prefix,name,marks):
    frames,pitch,depth=load_scan(next((DATA/'twin-scans').glob(prefix+'*')))
    judges={r['frame'] for r in marks}
    train=[f for f in frames if all(np.linalg.norm(f['eye']-j['eye'])>.045 for j in frames if j['name'] in judges)]
    plane,coverage=fit_plane(train,pitch,depth)
    model=Keyboard(pitch,depth)
    q=np.zeros(model.size);lines,_=model.geometry(q)
    low_checks=[]
    results=[];fold=DATA/'plane-first'/name;fold.mkdir(parents=True,exist_ok=True)
    for f in frames:
        if f['name'] not in judges:continue
        P=f['P']@plane
        panels=[]
        for title,matrix in [('Current fitter',None),('Plane first',P)]:
            im=cv2.imread(str(f['image']))
            for key,line in lines.items():
                if key[0] not in ('front','rear') and key not in [('seam',0),('seam',52)]:continue
                ends=original_line(f,key) if matrix is None else segment(matrix,key,line)
                if np.isfinite(ends).all() and np.max(abs(ends))<30000:
                    cv2.line(im,*ends.round().astype(int),(215,221,15),2,cv2.LINE_AA)
            for r in marks:
                if r['frame']==f['name']:
                    cv2.drawMarker(im,tuple(np.rint(r['camera_pixel']).astype(int)),(55,125,255),cv2.MARKER_CROSS,12,1)
            cv2.putText(im,title,(14,40),cv2.FONT_HERSHEY_SIMPLEX,1,(255,255,255),2)
            panels.append(im)
        cv2.imwrite(str(fold/(f['name']+'.jpg')),np.hstack(panels))
        for r in marks:
            if r['frame']!=f['name']:continue
            key=r['feature'],r['slot']
            point=np.array(r['camera_pixel'])
            if key[0]=='front':
                here=lines[key].mean(axis=0)
                eye=np.linalg.solve(P[:,:3],-P[:,3])
                delta=eye-here
                elevation=np.degrees(np.arctan2(delta[1],np.linalg.norm(delta[[0,2]])))
                if 0<elevation<=30:low_checks.append(f['name'])
            results.append(dict(frame=f['name'],feature=key[0],slot=key[1],pixel=point.tolist(),
                current_px=distance(original_line(f,key),point),plane_px=distance(segment(P,key,lines[key]),point)))
    # Apply the preexisting three-pixel acceptance tolerance to each landmark.
    # A low rail average cannot certify an outside edge that was never seen.
    reasons=[]
    if not low_checks:reasons.append('No front-rail check at a camera elevation of 30 degrees or lower')
    for side,label in [(0,'bass'),(52,'treble')]:
        if coverage[label]<2:reasons.append(f'{label} end has fewer than two supporting training views')
        if not any(r['feature']=='seam' and r['slot']==side for r in results): reasons.append(f'{label} end lacks a held-out check')
    for r in results:
        if r['plane_px']>3:reasons.append(f"{r['frame']} {r['feature']} {r['slot']} exceeds 3 px")
    refined=False
    if not reasons:
        q,_=fit(model,[transformed(f,plane) for f in train],lock_plane=True)
        refined=True
    write_model(fold,model,q,plane)
    report=dict(train=[f['name'] for f in train],holdout=sorted(judges),coverage=coverage,
                low_angle_checks=sorted(set(low_checks)),refined=refined,plane_transform=plane.tolist(),checks=results,reasons=reasons)
    (fold/'result.json').write_text(json.dumps(report,indent=2))
    for r in results: print(name,r['frame'],r['feature'],r['slot'],round(r['current_px'],1),round(r['plane_px'],1))
    return report


if __name__=='__main__':
    known=json.loads((DATA/'digital-twin/fresh/raw-landmark-check.json').read_text())
    rails=[r for r in known if r['feature']=='front' or (r['feature']=='seam' and r['slot'] in [0,52])]
    evaluate('f82','previous-angles',rails)
    for prefix,(frame,front,end) in LOW.items():
        marks=[dict(frame=frame,feature='front',slot=s,camera_pixel=[x,y]) for s,x,y in front]
        marks.extend(dict(frame=frame,feature='seam',slot=52,camera_pixel=[x,y]) for x,y in end)
        if prefix=='f82':marks.extend(r for r in rails if r['frame'] in ['009','003'])
        evaluate(prefix,'low-'+prefix,marks)
