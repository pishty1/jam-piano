"""Batch-fit one 88-key surface to posed RGB keyframes. Coordinates are millimetres."""
import argparse
import json
from pathlib import Path

import cv2
import numpy as np
from scipy.optimize import least_squares
from scipy.sparse import csr_matrix

WHITE = [n for n in range(21, 109) if n % 12 in (0, 2, 4, 5, 7, 9, 11)]
BLACK = [s for s in range(1, 52) if WHITE[s] - WHITE[s-1] == 2]
OFFSET = {1: -.09, 3: .09, 6: -.09, 8: 0, 10: .09}


def project(P, pts):
    h = np.asarray(pts) @ P[:, :3].T + P[:, 3]
    with np.errstate(divide='ignore', invalid='ignore'):
        return np.where((h[..., 2] > 0)[..., None], h[..., :2] / h[..., 2:], np.nan)


def vector(v):
    return [v[k] for k in 'xyz']


def load_scan(folder):
    frames = []
    for path in sorted(folder.glob('*.json')):
        d = json.loads(path.read_text())
        if 'projection' not in d:
            continue
        if [k['midi'] for k in d['keys']] != list(range(21,109)):
            raise ValueError('This prototype requires A0 through C8.')
        world = np.array(list(map(vector, d['projection']))).T
        board = np.array(list(map(vector, d['board'])))
        if not frames:
            x, z = board[1]-board[0], board[3]-board[0]
            pitch, depth = np.linalg.norm(x)*1000/52, np.linalg.norm(z)*1000
            y = np.cross(z, x)
            basis = np.eye(4)
            basis[:3, :3] = np.array([x/(52*pitch), y/np.linalg.norm(y)/1000, z/depth]).T
            basis[:3, 3] = board[0]
        frames.append(dict(name=path.stem, image=path.with_suffix('.png'), P=world@basis,
                           eye=np.array(vector(d['eye'])), data=d, world=world))
    if not frames:
        raise ValueError('No complete scan frames')
    return frames, pitch, depth


class Keyboard:
    # q in mm: all shared white boundaries, two ends of each rail, plane height
    # and tilt, shared black foot/width/height, then per-note deviations.
    size = 63 + 4 * len(BLACK)

    def __init__(self, pitch, depth):
        self.pitch, self.depth = pitch, depth

    def geometry(self, q):
        seams = np.arange(53)*self.pitch + q[:53]
        front = np.linspace(q[53], q[54], 53)
        rear = self.depth + np.linspace(q[55], q[56], 53)
        def pt(x, h, z):
            return np.array([x, h+q[57]+q[58]*x/(52*self.pitch)+q[59]*z/self.depth, z])
        lines, shapes, black = {}, {}, {}
        for j, s in enumerate(BLACK):
            dc, dw, df, dh = q[63+4*j:67+4*j]
            midi = WHITE[s]-1
            center = seams[s] + OFFSET[midi%12]*self.pitch + dc
            half = .28*self.pitch + (q[61]+dw)/2
            foot = self.depth*.38 + q[60]+df
            height = 11 + q[62]+dh
            lo, hi = center-half, center+half
            black[s] = lo, hi, foot
            base = np.array([pt(lo,0,foot),pt(hi,0,foot),pt(hi,0,rear[s]),pt(lo,0,rear[s])])
            top = base.copy()
            top[:,1] += height
            top[:2,2] += 2
            shapes[midi] = (base,top)
            lines['tip',s] = base[:2]
            for side, a, b in [('left',0,3),('right',1,2)]:
                # Side silhouettes depend on which face is visible from this camera.
                lines[side,s] = np.array([p[a]+t*(p[b]-p[a]) for p in [base,top] for t in [.25,.70]])
        for s,n in enumerate(WHITE):
            l,r=seams[s:s+2]
            left=black.get(s); right=black.get(s+1)
            pts=[pt(l,0,front[s]),pt(r,0,front[s+1])]
            if right: pts.extend([pt(r,0,right[2]),pt(right[0],0,right[2])])
            pts.append(pt(right[0] if right else r,0,rear[s+1]))
            pts.append(pt(left[1] if left else l,0,rear[s]))
            if left: pts.extend([pt(left[1],0,left[2]),pt(l,0,left[2])])
            shapes[n]=(np.array(pts),)
            lines['front',s]=np.array(pts[:2])
            lines['rear',s]=np.array(pts[4 if right else 2:6 if right else 4])[::-1]
        for s,x in enumerate(seams):
            lines['seam',s]=np.array([pt(x,0,front[s]+u*self.depth) for u in [.06,.29]])
        return lines,shapes


def segment(P, key, line):
    points=project(P,line)
    if len(points)==4:
        # Both rails have the same longitudinal direction. Choose the outer silhouette.
        delta=points[1]-points[0]
        normal=np.array([delta[1],-delta[0]])
        across=project(P,line[0]+[1,0,0])-points[0]
        normal *= np.sign(normal@across)*(1 if key[0]=='right' else -1)
        if (points[2]-points[0])@normal>0:
            return points[2:]
    return points[:2]


def sample(image, loc):
    return cv2.remap(image,loc.astype('float32'),None,cv2.INTER_LINEAR,
                     borderMode=cv2.BORDER_REPLICATE).astype(float)


def observe(frame, lines):
    img=cv2.imread(str(frame['image']),cv2.IMREAD_GRAYSCALE)
    if img is None: raise ValueError(frame['image'])
    h,w=img.shape
    path=frame['image']
    edge=ids=None
    if path.with_suffix('.edges').exists():
        edge=cv2.resize(np.fromfile(path.with_suffix('.edges'),np.uint8).reshape(384,512)[::-1],(w,h))
        ids=cv2.resize(np.fromfile(path.with_suffix('.ids'),np.uint8).reshape(480,640)[::-1],(w,h),interpolation=cv2.INTER_NEAREST)
    elif frame.get('cache') and frame['cache'].exists():
        with np.load(frame['cache']) as data: edge=(data['teed'].astype(float)*255).astype('uint8')
    obs=[]
    P=frame['P']
    for key,line in lines.items():
        kind,s=key
        a,b=segment(P,key,line)
        if not np.isfinite([a,b]).all(): continue
        along=b-a
        length=np.linalg.norm(along)
        if length<6: continue
        normal=np.array([-along[1],along[0]])/length
        world=line[:2].mean(axis=0)
        axis=[1,0,0] if kind in ('seam','left','right') else [0,0,1]
        speed=normal@(project(P,world+axis)-project(P,world))
        if abs(speed)<.25: continue
        normal*=np.sign(speed)
        # Searches for grooves must stay within one physical note identity.
        limit={'seam':9,'left':5,'right':5,'tip':24,'front':9,'rear':10}[kind]
        offsets=np.arange(-limit*abs(speed),limit*abs(speed)+.1,.5)
        mid=a+np.linspace(.23,.77,7)[:,None]*along
        samples=mid[None,:,:]+offsets[:,None,None]*normal
        if np.any(samples<[4,4]) or np.any(samples>[w-5,h-5]): continue
        before=sample(img,samples-2*normal); after=sample(img,samples+2*normal)
        if kind=='seam' and 0<s<52:
            contrast=np.minimum(before,after)-sample(img,samples)
        else:
            sign=1 if kind in ('front','right') or (kind=='seam' and s==0) else -1
            contrast=sign*(after-before)
        score=np.median(contrast,axis=1)
        if edge is not None: score*=.8+.4*np.median(sample(edge,samples),axis=1)/255
        if ids is not None and kind in ('left','right','tip'):
            target=WHITE[s]-21 # note id = MIDI - 21 + 1 for black below WHITE[s]
            inside=1 if kind in ('left','tip') else -1
            matches=np.mean(sample(ids,samples+3*inside*normal).round()==target,axis=1)
            score*=.75+.5*matches
        j=int(np.argmax(score))
        if j in (0,len(score)-1) or score[j]<7: continue
        rival=score[abs(offsets-offsets[j])>max(3,abs(speed)*2.5)]
        if len(rival) and rival.max()>.90*score[j]: continue
        obs.append((key,mid.mean(axis=0)+normal*offsets[j],normal))
    return obs


def line_values(lines, frames, rows):
    # The signed distance to the infinite projected segment removes uncertainty
    # along the edge. Batch all projections and use the correct visible side.
    keys=[row[1] for row in rows]
    xyz=np.array([np.resize(lines[k],(4,3)) for k in keys])
    matrices=np.array([frames[i]['P'] for i,_,_,_ in rows])
    pts=np.einsum('nij,nkj->nki',matrices[:,:,:3],xyz)+matrices[:,None,:,3]
    uv=pts[:,:,:2]/pts[:,:,2:]
    normal=np.array([r[3] for r in rows])
    lifted=np.einsum('ni,ni->n',uv[:,2]-uv[:,0],normal)
    cap=((lifted>0)&np.array([k[0]=='right' for k in keys]))|((lifted<0)&np.array([k[0]=='left' for k in keys]))
    a=np.where(cap[:,None],uv[:,2],uv[:,0]); b=np.where(cap[:,None],uv[:,3],uv[:,1])
    tang=b-a
    n=np.column_stack([-tang[:,1],tang[:,0]])/np.linalg.norm(tang,axis=1)[:,None]
    n*=np.sign(np.sum(n*normal,axis=1))[:,None]
    return np.sum((a-np.array([r[2] for r in rows]))*n,axis=1)


def fit(model, frames, lock_plane=False):
    q=np.zeros(model.size)
    lines,_=model.geometry(q)
    rows=[(i,*r) for i,f in enumerate(frames) for r in observe(f,lines)]
    if not rows: raise ValueError('No training edges')
    # Individual black keys may depart from the family only when independent
    # camera positions support that feature. One reflection cannot shorten a key.
    allowed=np.ones(len(q),bool)
    if lock_plane:
        allowed[[0,52,*range(53,60)]]=False
    for j,s in enumerate(BLACK):
        for k,kinds in enumerate([('left','right'),('left','right'),('tip',),('left','right')]):
            eyes=[frames[i]['eye'] for i,key,_,_ in rows if key[1]==s and key[0] in kinds]
            allowed[63+j*4+k]=any(np.linalg.norm(a-b)>.075 for a in eyes for b in eyes)
    # Millimetre priors, spacing second differences, and ordered-boundary bounds.
    sig=np.r_[[5]*53,[6]*4,[3]*3,[10,3,4],np.tile([1.3,1.5,2.5,2],len(BLACK))]
    bounds=np.r_[[.39*model.pitch]*53,[15]*4,[10]*3,[24,5,5],np.tile([2,2,7,2],len(BLACK))]
    prior=np.vstack([np.diag(1/sig),np.pad(np.diff(np.eye(53),n=2,axis=0)/1.5,((0,0),(0,len(q)-53)))])
    # Re-linearise projective geometry after each bounded robust step.
    for _ in range(3):
        residual=line_values(model.geometry(q)[0],frames,rows)
        jac=np.column_stack([(line_values(model.geometry(q+d)[0],frames,rows)-residual)/.05
                             for d in np.eye(len(q))[allowed]*.05])
        A=csr_matrix(np.vstack([jac,prior[:,allowed]]))
        base=np.r_[residual,prior@q]
        step=least_squares(lambda x:base+A@x,np.zeros(sum(allowed)),jac=lambda x:A.copy(),
                           loss='soft_l1',f_scale=1.5,bounds=(-bounds[allowed]-q[allowed],bounds[allowed]-q[allowed]),
                           max_nfev=40).x
        q[allowed]+=step
        if np.max(abs(step))<.05: break
    return q,len(rows)


def write_model(folder,model,q,transform=None):
    lines, shapes=model.geometry(q)
    if transform is not None:
        shapes={m:[v@transform[:3,:3].T+transform[:3,3] for v in layers] for m,layers in shapes.items()}
    # Save individually named surfaces. White-key cutouts follow the same black
    # footprints used in the optical fit. OBJ coordinates are metres, Y up.
    obj=['# Jam Piano playable surfaces, metres, Y up']
    idx=1
    for note in sorted(shapes):
        layers=shapes[note]
        obj.append(f'o midi_{note}')
        for v in np.concatenate(layers):
            obj.append('v '+' '.join(f'{x/1000:.7f}' for x in v))
        n=len(layers[0])
        if len(layers)==1: obj.append('f '+' '.join(str(idx+i) for i in reversed(range(n))))
        else:
            obj.append('f '+' '.join(str(idx+n+i) for i in reversed(range(n))))
            for i in range(n):
                j=(i+1)%n
                obj.append(f'f {idx+i} {idx+j} {idx+n+j} {idx+n+i}')
        idx+=n*len(layers)
    folder.mkdir(parents=True,exist_ok=True)
    (folder/'keyboard.obj').write_text('\n'.join(obj)+'\n')
    (folder/'geometry.json').write_text(json.dumps(dict(pitch_mm=model.pitch,depth_mm=model.depth,
        plane_transform=(None if transform is None else transform.tolist()),parameters_mm=q.tolist(),keys={m:[v.tolist() for v in vs] for m,vs in shapes.items()}),indent=1))


def original_line(frame,key):
    d=frame['data']; kind,s=key
    idx=WHITE[min(s,51)]-21-(kind in ('left','right','tip'))
    k=d['keys'][idx]
    board=np.array(list(map(vector,d['board'])))
    x=board[1]-board[0]; z=board[3]-board[0]; y=np.cross(z,x); y/=np.linalg.norm(y)
    def chart(uv): return np.array([board[0]+v['x']*x+v['y']*z for v in uv])
    p=chart(k['polygon'])
    if kind=='seam':
        start,end=(p[1],p[2]) if s==52 else (p[0],p[-1])
        fraction=min(1.,.35*np.linalg.norm(z)/max(1e-5,np.linalg.norm(end-start)))
        line=np.array([start+t*fraction*(end-start) for t in [.12,.86]])
    elif kind=='front': line=p[:2]
    elif kind=='rear':
        i=2+2*int(s+1 in BLACK);line=p[i:i+2]
    else:
        foot=chart(k['foot']) if k.get('foot') else p[:2]-.002*z/np.linalg.norm(z)
        if kind=='tip': line=foot
        else:
            side=int(kind=='right'); j=2 if side else 3
            bottom=foot[side]; top=p[side]+k['height']*y
            line=np.array([a+t*(b-a) for a,b in [(bottom,p[j]),(top,p[j]+k['height']*y)] for t in [.25,.70]])
    if kind in ('left','right'):
        # Determine the outward half-plane in the actual board basis.
        uv=project(frame['world'],line)
        tangent=uv[1]-uv[0]
        normal=np.array([tangent[1],-tangent[0]])
        across=project(frame['world'],line[0]+x*.001)-uv[0]
        if ((uv[2]-uv[0])@normal)*np.sign(across@normal)*(1 if kind=='right' else -1)>0:return uv[2:]
        return uv[:2]
    return project(frame['world'],line)


def distance(seg,p):
    a,b=seg
    d=b-a
    return float(abs(d[0]*(p[1]-a[1])-d[1]*(p[0]-a[0]))/np.linalg.norm(d))


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('scan',type=Path)
    parser.add_argument('output',type=Path)
    parser.add_argument('--holdout',required=True,nargs='+',help='Frame stems reserved before fitting')
    args=parser.parse_args()
    frames,pitch,depth=load_scan(args.scan)
    judge=[f for f in frames if f['name'] in args.holdout]
    if len(judge)!=len(set(args.holdout)): raise ValueError('Missing holdout frame')
    train=[f for f in frames if f['name'] not in args.holdout and
           all(np.linalg.norm(f['eye']-j['eye'])>.045 for j in judge)]
    if len(train)<3: raise ValueError('Need more distinct training positions')
    model=Keyboard(pitch,depth)
    q,count=fit(model,train)
    write_model(args.output,model,q)
    seed,_=model.geometry(np.zeros_like(q)); lines,_=model.geometry(q)
    rows=[]
    for f in judge:
        image=cv2.imread(str(f['image']))
        panels=[]
        for title, edges in [('Current fitter',[original_line(f,k) for k in lines]),
                             ('Digital twin',[segment(f['P'],k,line) for k,line in lines.items()])]:
            panel=image.copy()
            for ab in edges:
                if np.isfinite(ab).all() and np.max(abs(ab))<10000:
                    cv2.line(panel,*ab.round().astype(int),(205,220,40),1,cv2.LINE_AA)
            cv2.putText(panel,title,(18,36),cv2.FONT_HERSHEY_SIMPLEX,1,(255,255,255),2,cv2.LINE_AA)
            panels.append(panel)
        cv2.imwrite(str(args.output/(f['name']+'-comparison.jpg')),np.hstack(panels))
        for key,p,_ in observe(f,seed):
            rows.append(dict(frame=f['name'],feature=key[0],slot=key[1],
                current_px=distance(original_line(f,key),p),twin_px=distance(segment(f['P'],key,lines[key]),p)))
    report=dict(train=[f['name'] for f in train],holdout=args.holdout,observations=count,
                reference='automatic raw-image edge candidates',checks=rows)
    # A missing terminal side in a judge is missing evidence, even when most
    # interior seams score well. Never turn a low mean into a verified fit.
    failures=[]
    for s,label in [(0,'A0'),(52,'C8')]:
        end=[r for r in rows if r['feature']=='seam' and r['slot']==s]
        if not end or max(r['twin_px'] for r in end)>3:
            failures.append(label+' outside edge needs confirmation')
    for key in [('tip',15),('tip',17),('front',None),('seam',None),('left',None),('right',None),('rear',None)]:
        group=[r for r in rows if r['feature']==key[0] and (key[1] is None or r['slot']==key[1])]
        if not group or any(r['twin_px']>3 and r['twin_px']>r['current_px']+1 for r in group):
            failures.append(f'{key} has missing or regressing edges')
    report['validation']='needs review' if failures else 'ready for manual review'
    report['reasons']=failures
    (args.output/'comparison.json').write_text(json.dumps(report,indent=1))
    if not rows: raise ValueError('No measurable held-out boundaries')
    for kind in ('seam','front','rear','tip','left','right'):
        group=[r for r in rows if r['feature']==kind]
        if group:
            print(kind,len(group),'median / worst px:',
                  [np.round(np.percentile([r[k] for r in group],[50,100]),2).tolist() for k in ['current_px','twin_px']])


if __name__=='__main__': main()
