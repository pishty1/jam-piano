"""Blinded raw-camera landmark picks in the orthonormal crop coordinates of atlas()."""
import csv
import cv2
import numpy as np
from quest_threeway_features import INFO, OUT, SLOTS, KINDS, raw, features, samples

# Each (tangent pixel, normal pixel) was read from the raw-only enlarged crops.
# Missing/ambiguous physical boundaries are withheld for every method.
MARKS = {
 '163534495': [[(0,-4),(0,-5),(0,-6)],[(0,0),(0,.5),(0,.5)],
               [(-7,2),(-4,2),(-5,1)],[(-6,-9),(-4,-10),(-5,-10)]],
 '163525615': [[(0,-8),(0,-8),None],[(0,5),(0,5),(-9,4)],
               [(-8,4),None,(-12,6)],[(-4,-9),(-9,-6),(-6,-5)]],
 '173129148': [[None,(0,1),(0,1)],[(0,0),(0,0),(0,0)],
               [None,None,(-4,2)],[(-3,-5),(-2,-6),(-3,-6)]],
 '173156609': [[(0,-1),(0,4),(0,16)],[(0,3),(0,4),(0,5)],
               [(0,3),(6,8),(7,12)],[(0,-9),(-2,-6),(14,-4)]],
 '202524517': [[(0,1),(0,0),(0,-1)],[(0,0),(0,0),(0,-1)],
               [(-5,-10),(-5,-11),(-5,-12)],[(0,-10),(-2,-11),(-4,-12)]],
 '202528438': [[(0,1),(0,1),None],[(0,0),(0,1),(0,1)],
               [(4,-10),(6,-8),(-1,-7)],[(0,-10),(3,-8),(7,-7)]],
}
def make():
    rows=[]
    for t,mark in MARKS.items():
        fs=features(t)
        gray=cv2.cvtColor(raw(t),cv2.COLOR_BGR2GRAY).astype('float32')
        for k,items in zip(KINDS,mark):
            for s,pick in zip(SLOTS[INFO[t]['register']][k],items):
                if pick is None:continue
                f=fs[k,s]
                u,offset=pick
                ds=offset+np.arange(-2.25,2.26,.125)
                def profile(shift):
                    return np.median(samples(gray,f,ds+shift,u+np.arange(-1,1.1,.5)),axis=1)
                if k=='seam':
                    strength=(profile(-2.5)+profile(2.5))/2-profile(0)
                else:
                    sign=1 if k=='front' else -1
                    strength=sign*(profile(1.1)-profile(-1.1))
                # Break flat response ties nearest the human mark.
                best=np.argmax(strength-.04*abs(ds-offset))
                offset=float(ds[best])
                pixel=f.center+f.tangent*u+f.normal*offset
                rows.append(dict(capture=t,region=f.region,feature=k,slot=s,
                                 x=pixel[0],y=pixel[1],nx=f.normal[0],ny=f.normal[1],
                                 reference_offset=offset,raw_contrast=float(strength[best])))
    with (OUT/'reference.csv').open('w') as stream:
        writer=csv.DictWriter(stream,fieldnames=rows[0]);writer.writeheader();writer.writerows(rows)
if __name__=='__main__':make()
