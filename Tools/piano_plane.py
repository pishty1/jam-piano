"""Fit the four sides of the playable white surface in a fixed tracking frame."""
import cv2
import numpy as np
from scipy.optimize import least_squares


def board_line(kind, fraction, pitch, depth):
    width = pitch * 52
    if kind in ('bass', 'treble'):
        return np.array([width if kind=='treble' else 0., 0., fraction*depth])
    return np.array([fraction*width, 0., depth if kind=='rear' else 0.])


def outline_samples(frame, pitch, depth):
    from piano_twin import project, sample
    gray=cv2.imread(str(frame['image']),cv2.IMREAD_GRAYSCALE)
    h,w=gray.shape
    hits=[]
    for edge in ('front','rear','bass','treble'):
        terminal=edge in ('bass','treble')
        axis=np.array([1,0,0]) if terminal else np.array([0,0,1])
        tangent=np.array([0,0,1]) if terminal else np.array([1,0,0])
        outward=1 if edge in ('treble','rear') else -1
        # Sample narrow exposed white strips at the rear, avoiding black bodies.
        if terminal: fractions=np.linspace(.08,.85,10)
        else: fractions=(np.arange(52)+.5)/52
        for u in fractions:
            pt=board_line(edge,u,pitch,depth)
            p,px,ptan=project(frame['P'],np.array([pt,pt+axis,pt+tangent]))
            if not np.isfinite([p,px,ptan]).all():continue
            n=np.array([ptan[1]-p[1],p[0]-ptan[0]])
            n/=max(1e-8,np.linalg.norm(n))
            n*=np.sign(n@(px-p))*outward
            speed=abs(n@(px-p))
            if not .25<speed<12:continue
            reach=(2.2*pitch if terminal else 22)*speed
            offsets=np.arange(-reach,reach+.1,.5)
            # Move perpendicular to the edge in the image. Permit a clipped
            # search interval so a partially visible end can still contribute.
            pos=p+offsets[:,None]*n
            inside=(pos[:,0]>10)&(pos[:,0]<w-11)&(pos[:,1]>10)&(pos[:,1]<h-11)
            offsets,pos=offsets[inside],pos[inside]
            if len(pos)<5:continue
            along=(ptan-p)/np.linalg.norm(ptan-p)
            strip=pos[:,None,:]+along*np.array([-2.,0,2.])[None,:,None]
            def light(shift):
                return np.median(sample(gray,strip+shift*n),axis=1)
            slope=light(-1.4)-light(1.4)
            # Reject internal white grooves: the material beyond the casing edge
            # must stay darker even several pixels after the transition.
            far=min(8,max(3,speed*3))
            contrast=light(-far)-light(far)
            score=np.where((slope>9)&(contrast>18),slope+np.minimum(contrast,90)*.38,0)
            if terminal:
                score=np.where((light(far)<.78*light(-far))&(light(1.6*far)<.82*light(-far)),score,0)
            j=np.argmax(score)
            if score[j]<=0 or j in (0,len(pos)-1):continue
            hits.append((edge,pt,pos[j],n))
    # A cropped end can expose only a groove or a black key. Require distributed
    # support for a single straight physical contour before using this view.
    accepted=[]
    for edge in ('bass','treble','front','rear'):
        group=[r for r in hits if r[0]==edge]
        if len(group)<4:continue
        pixels=np.array([r[2] for r in group])
        best=[]
        for i,a in enumerate(pixels):
            for b in pixels[i+1:]:
                axis=b-a
                if np.linalg.norm(axis)<20:continue
                n=np.array([axis[1],-axis[0]])/np.linalg.norm(axis)
                keep=np.flatnonzero(np.abs((pixels-a)@n)<2)
                if len(keep)>len(best):best=keep
        if len(best)<max(4,.5*len(group)):continue
        along=2 if edge in ('bass','treble') else 0
        if np.ptp([group[k][1][along] for k in best]) < (depth*.28 if along==2 else pitch*4):continue
        accepted.extend(group[k] for k in best)
    return accepted


def fit_plane(frames,pitch,depth):
    """Affine planar rectangle, including a free height and two independent tilts.
    Solve in millimetres with balanced influence for each of the four rails."""
    rows=[(i,*r) for i,f in enumerate(frames) for r in outline_samples(f,pitch,depth)]
    if not rows:raise ValueError('No visible keyboard rails')
    names=np.array([r[1] for r in rows])
    ids=np.array([r[0] for r in rows])
    xyz=np.array([r[2] for r in rows]); observed=np.array([r[3] for r in rows]);norm=np.array([r[4] for r in rows])
    matrices=np.array([frames[i]['P'] for i in ids])
    width=52*pitch
    # Physical offsets at the ends, inward/outward movement of the front,
    # widthwise yaw, playable depth, and a plane height at three corners.
    def transform(v):
        m=np.eye(4)
        m[:3,3]=[v[0],v[5],v[2]]
        m[0,0]+=(v[1]-v[0])/width
        m[2,0]+=v[3]/width
        m[0,2]-=v[3]/width
        m[2,2]+=v[4]/depth
        m[1,0]+=v[6]/width
        m[1,2]+=v[7]/depth
        return m
    def residual(v):
        m=transform(v)
        points=xyz@m[:3,:3].T+m[:3,3]
        h=np.einsum('nij,nj->ni',matrices[:,:,:3],points)+matrices[:,:,3]
        return ((h[:,:2]/h[:,2:]-observed)*norm).sum(axis=1)
    weights=np.ones(len(rows))
    for name in set(names):
        counts=np.bincount(ids[names==name],minlength=len(frames))
        for i,c in enumerate(counts):
            if c: weights[(ids==i)&(names==name)]=1/np.sqrt(c*sum(counts>0))
    bounds=np.array([55,55,35,45,35,50,50,35])
    def error(v):
        r=residual(v)
        robust=np.sign(r)*np.sqrt(2*2*(np.hypot(2,r)-2))
        return np.r_[weights*robust,2*v/np.array([19,19,9,14,9,10,12,5])]
    v=least_squares(error,np.zeros(8),bounds=(-bounds,bounds)).x
    r=residual(v)
    views={}
    for name in ('bass','treble','front','rear'):
        independent=[]
        for i in np.unique(ids[names==name]):
            residuals=r[(ids==i)&(names==name)]
            if np.mean(abs(residuals)<=3)<.7:continue
            eye=frames[i]['eye']
            if all(np.linalg.norm(eye-other)>.045 for other in independent):
                independent.append(eye)
        views[name]=len(independent)
    return transform(v),views


def transformed(frame,m):
    return dict(frame,P=frame['P']@m)
