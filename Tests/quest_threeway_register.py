"""Recover the projected white-key plane from digital ink only. Raw labels are kept separate."""
from pathlib import Path
import cv2
import numpy as np
from scipy.ndimage import map_coordinates
from scipy.optimize import least_squares
ROOT=Path(__file__).resolve().parent.parent
OUT=ROOT/'Captures/diagnostics/three-way'
# Two indexed, uninterrupted virtual seams per view. x,y at front then rear, in the PNG.
VIEWS={
 '163534495':('16:35','bass',0,19,[(275,442),(394,270),(1073,682),(1085,437)]),
 '163525615':('16:35','treble',30,52,[(351,453),(239,93),(1117,337),(1012,157)]),
 '173129148':('17:31','bass',0,23,[(345,200),(455,104),(902,363),(989,208)]),
 '173156609':('17:31','treble',37,52,[(172,293),(216,62),(941,238),(855,21)]),
 '202524517':('20:25','bass',0,23,[(381,386),(473,271),(1123,497),(1132,330)]),
 '202528438':('20:25','treble',23,52,[(115,612),(87,445),(966,325),(854,243)])}
WHITE=[n for n in range(21,109) if n%12 in (0,2,4,5,7,9,11)]
def sharp(s): return 0<s<52 and WHITE[s]-WHITE[s-1]==2
def inset(s):
    if not sharp(s): return 0
    pc=(WHITE[s]-1)%12
    return -.09 if pc in (1,6) else .09 if pc in (3,10) else 0
def rear_strip(s):
    return (s+(.28+inset(s) if sharp(s) else 0),s+1+(-.28+inset(s+1) if sharp(s+1) else 0))
def proj(h, xy):
    p=np.asarray(xy,dtype=float); v=np.concatenate([p,np.ones((*p.shape[:-1],1))],axis=-1)@h.T
    return v[...,:2]/v[...,2:]
def photos(t):
    rgb=cv2.imread(str(next((ROOT/'Captures').glob(f'*T{t}Z-*/*-camera.png'))))
    over=cv2.imread(str(next((ROOT/'Captures').glob(f'*T{t}Z-*/*-overlay.png'))))
    delta=np.float32([182,214,14])-rgb
    alpha=np.sum((over.astype(float)-rgb)*delta,axis=2)/np.maximum(1,np.sum(delta*delta,axis=2))
    return rgb,alpha
def register(t):
    _,_,lo,hi,rough=VIEWS[t]
    uv=np.float32([[lo,0],[lo,1],[hi,0],[hi,1]])
    corners=np.float32(rough)
    def H(p):return cv2.findHomography(uv,np.asarray(p).reshape(4,2),0)[0]
    rgb,alpha=photos(t)
    # Sample top lip, casing and uninterrupted white seams. Black tops are raised.
    world=[]
    for s in range(52):
        a,b=rear_strip(s)
        world.extend((x,1) for x in np.linspace(a+.03,b-.03,7))
        world.extend((s+x,0) for x in np.linspace(.07,.93,7))
        if not sharp(s):world.extend((s,z) for z in np.linspace(.04,.97,33))
    world=np.array(world)
    im_pts=proj(H(corners),world)
    use=np.all((im_pts>[15,15])&(im_pts<[1264,944]),axis=1)
    world=world[use]
    dst=cv2.distanceTransform(np.uint8(alpha<.28),cv2.DIST_L2,cv2.DIST_MASK_PRECISE).astype(float)
    def residual(p):
        q=proj(H(p),world)
        r=map_coordinates(dst,[q[:,1],q[:,0]],order=1,mode='nearest')
        return np.r_[r, .06*(p-corners.ravel())]
    # The homography routine uses single precision internally. Use an absolute finite difference.
    def jac(p):
        return np.column_stack([(residual(p+v)-residual(p-v))/.16 for v in np.eye(8)*.08])
    p=least_squares(residual,corners.ravel().astype(float),jac=jac,loss='soft_l1',f_scale=1.7,max_nfev=80).x
    h=H(p)
    return h,np.percentile(residual(p)[:-8],[50,90]),p.reshape(4,2)
if __name__=='__main__':
    OUT.mkdir(exist_ok=True,parents=True)
    import json
    info={}
    for t in VIEWS:
        h,err,p=register(t); print(t,err,p.round(1).tolist(),flush=True)
        info[t]={'H':h.tolist(),'ink_distance_median_p90_px':err.tolist(),'register':VIEWS[t][1],'group':VIEWS[t][0]}
    (OUT/'projections.json').write_text(json.dumps(info,indent=2))
