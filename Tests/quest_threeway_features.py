"""Image coordinates and physical feature identities shared by the three methods."""
import json
from dataclasses import dataclass
from pathlib import Path
import cv2
import numpy as np
from quest_threeway_register import ROOT, OUT, WHITE, sharp, inset, rear_strip, proj

KINDS = ('seam', 'front', 'rear', 'tip')
INFO = json.loads((OUT/'projections.json').read_text())

@dataclass
class Feature:
    kind: str
    slot: int
    uv: np.ndarray
    a: np.ndarray
    b: np.ndarray
    center: np.ndarray
    tangent: np.ndarray
    normal: np.ndarray
    jac: float
    pitch: np.ndarray
    region: str

def raw(t):
    path = next((ROOT/'Captures').glob(f'*T{t}Z-*/*-camera.png'))
    return cv2.imread(str(path))

def features(t):
    h = np.array(INFO[t]['H'])
    def p(x,z): return proj(h,[x,z])
    out = {}
    for s in range(52):
        x0,x1 = rear_strip(s)
        black = s+inset(s)
        spans = {'front':((s,0),(s+1,0)), 'rear':((x0,1),(x1,1))}
        if s: spans['seam'] = ((s,.012),(s,.32))
        if sharp(s): spans['tip'] = ((black-.28,.38),(black+.28,.38))
        for kind, (u,v) in spans.items():
            uv = (np.array(u)+v)/2
            a,b = p(*u), p(*v)
            c = p(*uv)
            if not np.all((np.array([a,b,c])>[3,3]) & (np.array([a,b,c])<[1276,956])): continue
            tangent = b-a
            tangent = tangent/np.linalg.norm(tangent)
            normal = np.array([-tangent[1],tangent[0]])
            axis = np.array([1.,0.]) if kind=='seam' else np.array([0.,1.])
            j = (p(*(uv+.001*axis))-p(*(uv-.001*axis)))@normal/.002
            if j<0: normal,j = -normal,-j
            pitch = p(*(uv+[.5,0]))-p(*(uv-[.5,0]))
            out[kind,s] = Feature(kind,s,uv,a,b,c,tangent,normal,j,pitch,INFO[t]['register'])
    return out

def samples(im,f,dist,along):
    xy = f.center + np.asarray(dist)[:,None,None]*f.normal + np.asarray(along)[None,:,None]*f.tangent
    return cv2.remap(im,np.float32(xy),None,cv2.INTER_LINEAR,borderMode=cv2.BORDER_REPLICATE)

# Fixed physical identities, chosen to cover near-end and more interior keys.
SLOTS = {'bass': {'seam':[2,7,13], 'front':[0,7,13], 'rear':[0,7,13], 'tip':[1,8,13]},
         'treble': {'seam':[39,45,50], 'front':[38,45,51], 'rear':[38,45,51], 'tip':[38,45,50]}}

def atlas(output):
    output.mkdir(parents=True,exist_ok=True)
    from PIL import Image,ImageDraw,ImageFont
    for t,row in INFO.items():
        im = raw(t)
        fdict=features(t)
        chart=Image.new('RGB',(740,690),'#202124')
        draw=ImageDraw.Draw(chart)
        for i,kind in enumerate(KINDS):
            for k,slot in enumerate(SLOTS[row['register']][kind]):
                x,y = 6+k*245,10+i*168
                draw.text((x,y),f'{kind} {slot}',fill='white')
                f=fdict.get((kind,slot))
                if f is None: continue
                # Axis ticks correspond to raw pixels; the centre strip is the labelled position.
                along = np.arange(-22,22.01,1/3)
                dist = np.arange(-27,27.01,.4)
                patch = samples(im,f,dist,along)
                chart.paste(Image.fromarray(patch[:,:,::-1]),(x+36,y+20))
                cx=x+36+66
                for off in range(-25,26,5):
                    yp=y+20+int((off+27)*2.5)
                    draw.text((x,yp-5),str(off),fill='white')
                    draw.line((x+30,yp,x+35,yp),fill='cyan')
                draw.line((cx,y+16,cx,y+20),fill='cyan')
                draw.line((cx,y+155,cx,y+160),fill='cyan')
        chart.save(output/(t+'-atlas.png'))
if __name__=='__main__':
    import argparse
    parser=argparse.ArgumentParser(description='Export raw-only scoring patches for visual inspection.')
    parser.add_argument('output', type=Path)
    atlas(parser.parse_args().output)
