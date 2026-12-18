"""Independent camera-only registration control for the three-way offline experiment."""
import argparse
import json
from pathlib import Path
import cv2
import numpy as np
from quest_threeway_features import INFO, OUT, proj
from quest_threeway_replay import collect, replay, write_table

# Manually identified intersections, top-left camera pixels: slot, depth (0 front,
# 1 casing), x, y. They are distinct physical points from the reference marks.
ANCHORS={
 '163534495':[(0,0,275,440),(5,0,458,495),(9,0,615,542),(12,0,741,580),(16,0,920,634),(19,0,1063,677),
              (0,1,396,267),(5,1,558,307),(9,1,696,343),(12,1,805,371),(16,1,959,410),(19,1,1081,442)],
 '163525615':[(37,0,713,393),(40,0,822,376),(44,0,938,358),(47,0,1009,347),(52,0,1109,332),
              (37,1,598,120),(52,1,1007,149)],
 '173129148':[(0,0,348,200),(9,0,511,247),(12,0,579,267),(16,0,680,296),(19,0,768,321),
              (0,1,456,110),(12,1,689,153),(16,1,787,172),(19,1,873,188)],
 '173156609':[(37,0,173,292),(40,0,331,278),(44,0,539,261),(47,0,693,249),(51,0,896,232),(52,0,946,229),
              (37,1,215,61),(40,1,350,51),(44,1,528,39),(47,1,660,27),(51,1,835,15),(52,1,877,12)],
 '202524517':[(0,0,383,386),(5,0,507,405),(9,0,617,421),(12,0,710,435),(16,0,844,456),(19,0,956,473),
              (0,1,472,282),(5,1,585,292),(9,1,686,302),(12,1,769,310),(16,1,887,321),(19,1,985,330)],
 '202528438':[(37,0,625,444),(40,0,706,416),(44,0,803,382),(47,0,870,360),(52,0,969,325),
              (37,1,534,337),(40,1,610,317),(52,1,857,248)],
}

def main():
    ap=argparse.ArgumentParser()
    ap.add_argument('cache',type=Path)
    args=ap.parse_args()
    audit={}
    for t,anchors in ANCHORS.items():
        data=np.array(anchors,dtype=float)
        def solve(d):
            return cv2.findHomography(d[:,:2],d[:,2:],0)[0]
        h=solve(data)
        INFO[t]['H']=h.tolist()
        # Omit tests that leave just one point on a rail, which no longer defines a homography.
        loo=[]
        for i in range(len(data)):
            train=np.delete(data,i,axis=0)
            if min(np.sum(train[:,1]==z) for z in [0,1])<2:continue
            loo.append(float(np.linalg.norm(proj(solve(train),data[i,:2])-data[i,2:])))
        audit[t]={'H':h.tolist(),'anchors':anchors,'leave_one_anchor_out_px':loo}
    (OUT/'camera-registration.json').write_text(json.dumps(audit,indent=2))
    measurements=collect(args.cache)
    rows,params=replay(measurements)
    write_table(OUT/'camera-registered-errors.csv',rows)
    write_table(OUT/'camera-registered-parameters.csv',params)
    write_table(OUT/'camera-registered-evidence.csv',measurements)
    for m in ['Seed','Current','Canny','TEED']:
        print(m,[[round(float(x),2) for x in np.percentile([r['error_px'] for r in rows if r['method']==m and r['region']==s],[50,90])] for s in ['bass','treble']])
    print('registration LOO median per image:',{t:round(float(np.median(d['leave_one_anchor_out_px'])),2) for t,d in audit.items()})
if __name__=='__main__':main()
