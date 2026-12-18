using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// An image line and the optical centre define a plane. Two views of the same
// physical rail recover its 3D line without matching individual repetitive seams.
internal sealed class PianoCenterCalibration
{
    internal struct Rail
    {
        public Vector2 A,B;
        public float Distance(Vector2 p) => Mathf.Abs((p.x-A.x)*(B.y-A.y)-(p.y-A.y)*(B.x-A.x))/(B-A).magnitude;
    }
    internal sealed class View
    {
        public PianoCameraView Camera;
        public Rail Front,Rear;
        public Vector2[] Gaps,Black,High,TopLow,TopHigh;
        public int Quality;
    }
    internal View First,Second;
    int middleSlot;
    internal static View Read(PianoCameraView camera, KeyNetLayout.Result fit)
    {
        if(fit==null || fit.Presence<.6f)return null;
        bool Line(Vector2[] raw,out Rail rail,out Vector2[] inliers)
        {
            rail=default;inliers=Array.Empty<Vector2>();
            if(raw==null)return false;
            var pts=raw.Where(p=>camera.Contains(p) && Mathf.Abs(p.x-camera.Width*.5f)<camera.Width*.33f)
                       .OrderBy(p=>p.x).ToArray();
            int best=0;float longest=0;
            for(int i=0;i<pts.Length;i++)for(int j=i+1;j<pts.Length;j++)
            {
                float span=pts[j].x-pts[i].x;
                if(span<camera.Width*.12f || Mathf.Abs(pts[j].y-pts[i].y)>span*.55f)continue;
                var line=new Rail{A=pts[i],B=pts[j]};
                int n=0;foreach(var p in pts)if(line.Distance(p)<3)n++;
                if(n>best || (n==best && span>longest)){rail=line;best=n;longest=span;}
            }
            if(best<3)return false;
            var selected=rail;
            inliers=pts.Where(p=>selected.Distance(p)<3).ToArray();
            // Use the consensus to estimate slope; the winning pair only selects the inliers.
            float meanX=inliers.Average(p=>p.x),meanY=inliers.Average(p=>p.y);
            float covariance=0,variance=0;
            foreach(var p in inliers){
                covariance+=(p.x-meanX)*(p.y-meanY);
                variance+=(p.x-meanX)*(p.x-meanX);
            }
            float slope=covariance/variance;
            Vector2 OnLine(float x)=>new Vector2(x,meanY+slope*(x-meanX));
            rail=new Rail{A=OnLine(inliers[0].x),B=OnLine(inliers[inliers.Length-1].x)};
            return true;
        }
        if(!Line(fit.FrontGaps,out var front,out var gaps) || gaps.Length<6 ||
           !Line(fit.BackGaps,out var rear,out var backs))return null;
        var blacks=fit.BlackLow??Array.Empty<Vector2>();
        return new View{Camera=camera,Front=front,Rear=rear,Gaps=gaps,Black=blacks,High=fit.BlackHigh,TopLow=fit.BlackTopLow,TopHigh=fit.BlackTopHigh,
            Quality=gaps.Length+backs.Length};
    }

    static Plane Sight(View v,Rail line)
    {
        var a=v.Camera.RayAt(line.A);var b=v.Camera.RayAt(line.B);
        return new Plane(Vector3.Cross(a.direction,b.direction).normalized,a.origin);
    }
    static bool RailPoint(View v,Vector2 pixel,Plane plane,out Vector3 p)
    {
        var ray=v.Camera.RayAt(pixel);p=default;
        if(!plane.Raycast(ray,out float t) || t<.18f || t>1.8f)return false;
        p=ray.GetPoint(t);return true;
    }
    static float Median(List<float> xs){xs.Sort();return xs[xs.Count/2];}

    internal PianoSweep.Placement Fit(View next,int count,int lowest)
    {
        var v=First;
        var f=Sight(next,next.Front);var r=Sight(next,next.Rear);
        // Nearly coincident sight planes cannot constrain metric key depth reliably.
        const float minPlaneSine=.025f;
        if(Vector3.Cross(Sight(v,v.Front).normal,f.normal).magnitude<minPlaneSine ||
           Vector3.Cross(Sight(v,v.Rear).normal,r.normal).magnitude<minPlaneSine)return null;
        if(!RailPoint(v,v.Front.A,f,out var a) || !RailPoint(v,v.Front.B,f,out var b) ||
           !RailPoint(v,v.Rear.A,r,out var c) || !RailPoint(v,v.Rear.B,r,out var d))return null;
        var across=(b-a).normalized;
        if(Vector3.Dot(across,(d-c).normalized)<.996f || Mathf.Abs(across.y)>.18f)return null;
        across=(across+(d-c).normalized).normalized;
        var depth=Vector3.ProjectOnPlane((c+d)*.5f-(a+b)*.5f,across);
        if(depth.magnitude<.08f || depth.magnitude>.21f || Mathf.Abs(depth.normalized.y)>.24f)return null;
        var gaps=new List<float>();
        foreach(var p in v.Gaps)if(RailPoint(v,p,f,out var w))gaps.Add(Vector3.Dot(w-a,across));
        gaps.Sort();
        var otherGaps=new List<float>();
        var firstPlane=Sight(v,v.Front);
        foreach(var p in next.Gaps)
            if(RailPoint(next,p,firstPlane,out var w))otherGaps.Add(Vector3.Dot(w-a,across));
        otherGaps.Sort();
        float pitchA=KeyPitch(gaps),pitchB=KeyPitch(otherGaps);
        if(pitchA<=0 || pitchB<=0 || Mathf.Abs(pitchA-pitchB)>.05f*Mathf.Min(pitchA,pitchB))return null;
        float pitch=(pitchA+pitchB)*.5f;
        var plane=new Plane(Vector3.Cross(depth,across).normalized,a);
        var black=new List<float>();
        foreach(var p in v.Black)if(RailPoint(v,p,plane,out var w))black.Add(Vector3.Dot(w-a,across)/pitch);
        if(black.Count<4)return null;
        float gazeX=v.Camera.Width*.5f;
        var aim=Vector2.LerpUnclamped(v.Front.A,v.Front.B,(gazeX-v.Front.A.x)/(v.Front.B.x-v.Front.A.x));
        if(!RailPoint(v,aim,f,out var centre))return null;
        float aimSlot=Vector3.Dot(centre-a,across)/pitch;
        // BlackLow is the bass-side tip. To the right of C the black seams are 1,2,4,5,6.
        var candidates=new List<(float slot,float error)>();
        foreach(float gap in gaps){
            float slot=gap/pitch;
            if(Mathf.Abs(slot+.5f-aimSlot)>3.5f)continue;
            float cost=0;
            foreach(float x in black){
                float s=x-slot+.28f;
                int seam=Mathf.RoundToInt(s), pc=((seam%7)+7)%7;
                cost+=Mathf.Min(.5f,Mathf.Abs(s-seam))+(pc==0 || pc==3 ? 1f:0);
            }
            candidates.Add((slot,cost/black.Count));
        }
        candidates.Sort((l,h)=>l.error.CompareTo(h.error));
        if(candidates.Count<2 || candidates[0].error>.48f || candidates[1].error-candidates[0].error<.035f)return null;
        middleSlot=0;
        for(int n=lowest;n<60;n++){int pc=n%12;if(pc!=1&&pc!=3&&pc!=6&&pc!=8&&pc!=10)middleSlot++;}
        var first=a+across*(pitch*(candidates[0].slot-middleSlot));
        var last=first+across*(count*pitch);
        var board=new[]{first,last,last+depth,first+depth};
        Second=next;
        if(CenterError(board,count)>3.5f || SeamError(Second,board,count)>3.5f)return null;
        return new PianoSweep.Placement{Corners=board,WhiteCount=count,Lowest=lowest};
    }

    static float KeyPitch(List<float> gaps)
    {
        var pitches=new List<float>();
        for(int i=1;i<gaps.Count;i++){float dx=gaps[i]-gaps[i-1];if(dx>.014f && dx<.028f)pitches.Add(dx);}
        if(pitches.Count<4)return 0;
        float pitch=Median(pitches);
        // Use distant gap pairs to reduce end-to-end amplification of pixel noise.
        var longPitches=new List<float>();
        for(int i=0;i<gaps.Count;i++)for(int j=i+1;j<gaps.Count;j++){
            float dx=gaps[j]-gaps[i];int n=Mathf.RoundToInt(dx/pitch);
            if(n>=4 && Mathf.Abs(dx/pitch-n)<.22f)longPitches.Add(dx/n);
        }
        if(longPitches.Count>0)pitch=Median(longPitches);
        return pitch;
    }

    internal PianoSegmenter.Result InitialMap(PianoSweep.Placement placement)
    {
        int count=placement.WhiteCount;
        var map=PianoSegmenter.Layout(count,placement.Lowest);
        var p=placement.Corners;
        var board=new KeyNetKeyMap.Board{Origin=p[0],Across=p[1]-p[0],Depth=p[3]-p[0]};
        board.Normal=Vector3.Cross(board.Depth,board.Across).normalized;
        bool Measure(View view,out float width,out float tip)
        {
            width=tip=0;
            float measuredWidth=0,measuredTip=0;
            bool TryPairs(Vector2[] lows,Vector2[] highs,float height)
            {
                if(lows==null || highs==null)return false;
                var widths=new List<float>();
                var tips=new List<float>();
                var used=new HashSet<int>();
                foreach(var low in lows)
                {
                    if(Mathf.Abs(low.x-view.Camera.Width*.5f)>view.Camera.Width*.33f ||
                        !board.TryPoint(view.Camera,low,height,out var left) || left.y<.16f || left.y>.65f)continue;
                    int match=-1;
                    float best=float.PositiveInfinity;
                    Vector2 right=default;
                    for(int i=0;i<highs.Length;i++)
                    {
                        if(used.Contains(i) || !board.TryPoint(view.Camera,highs[i],height,out var uv))continue;
                        float w=(uv.x-left.x)*count;
                        if(w<.36f || w>.78f || Mathf.Abs(uv.y-left.y)>.055f)continue;
                        float error=Mathf.Abs(uv.y-left.y);
                        if(error<best){match=i;best=error;right=uv;}
                    }
                    if(match<0)continue;
                    used.Add(match);
                    widths.Add((right.x-left.x)*count);
                    tips.Add((right.y+left.y)*.5f);
                }
                if(widths.Count<3)return false;
                measuredWidth=Median(widths);measuredTip=Median(tips);
                return true;
            }
            if(!TryPairs(view.TopLow,view.TopHigh,PianoKeySurface.NominalBlackHeight) &&
                !TryPairs(view.Black,view.High,0))return false;
            width=measuredWidth;tip=measuredTip;return true;
        }
        if(Measure(First,out var w1,out var t1) && Measure(Second,out var w2,out var t2) &&
            Mathf.Abs(w1-w2)<.09f && Mathf.Abs(t1-t2)<.07f)
            PianoSegmenter.SetBlackDimensions(map,(w1+w2)*.5f/count,(t1+t2)*.5f);
        return map;
    }

    // Stored camera poses and lines are converted once into the keyboard anchor frame.
    internal void Anchor(Transform frame)
    {
        var pose=new Pose(frame.position,frame.rotation);
        First.Camera=First.Camera.RelativeTo(pose);Second.Camera=Second.Camera.RelativeTo(pose);
    }
    float SeamError(View view,Vector3[] board,int count)
    {
        var errors=new List<float>();
        for(int offset=-4;offset<=4;offset++){
            var p=view.Camera.Project(Vector3.LerpUnclamped(board[0],board[1],(middleSlot+offset)/(float)count));
            if(!view.Camera.Contains(p))continue;
            float best=float.PositiveInfinity;
            foreach(var gap in view.Gaps)best=Mathf.Min(best,Vector2.Distance(p,gap));
            errors.Add(best);
        }
        return errors.Count>=5?Median(errors):float.PositiveInfinity;
    }
    internal float CenterError(Vector3[] board,int count)
    {
        float worst=0;
        foreach(var view in new[]{First,Second})
            foreach(int offset in new[]{-2,0,2}){
                var front=Vector3.LerpUnclamped(board[0],board[1],(middleSlot+offset)/(float)count);
                var fp=view.Camera.Project(front);
                var rear=front+board[3]-board[0];
                worst=Mathf.Max(worst,view.Front.Distance(fp),view.Rear.Distance(view.Camera.Project(rear)));
            }
        return Mathf.Max(worst,SeamError(First,board,count),SeamError(Second,board,count));
    }

    sealed class EndView
    {
        public PianoCameraView Camera;
        public readonly List<Vector2> Slots=new List<Vector2>(), Pixels=new List<Vector2>(), Normals=new List<Vector2>();
        public float Error(Vector3[] board)
        {
            float sum=0;
            for(int i=0;i<Slots.Count;i++)
                sum+=Mathf.Abs(Vector2.Dot(Camera.Project(Point(board,Slots[i]))-Pixels[i],Normals[i]));
            return sum/Slots.Count;
        }
    }
    readonly EndView[] observed=new EndView[2];
    readonly EndView[] confirmed=new EndView[2];
    static Vector3 Point(Vector3[] b,Vector2 uv)=>b[0]+(b[1]-b[0])*uv.x+(b[3]-b[0])*uv.y;
    static EndView ReadEnd(PianoCameraFrame frame,Vector3[] board,int count,int end)
    {
        var v=new EndView{Camera=frame.View};
        int side=0,front=0,rear=0;
        bool Probe(Vector2 slot,Vector2 outward)
        {
            var p=frame.Project(Point(board,slot));
            var tangentSlot=new Vector2(-outward.y,outward.x);
            var tangent=(frame.Project(Point(board,slot+tangentSlot))-p).normalized;
            var dir=new Vector2(-tangent.y,tangent.x);
            if(Vector2.Dot(dir,frame.Project(Point(board,slot+outward))-p)<0)dir=-dir;
            // The lateral endpoint can be a substantial fraction of a key away after
            // extrapolation from middle C. Scale its search with visible key width.
            float pitchPixels=Vector2.Distance(p,frame.Project(Point(board,slot+new Vector2(1f/count,0))));
            float keyDepthPixels=Vector2.Distance(p,frame.Project(Point(board,slot+Vector2.up)));
            int radius=outward.x==0?Mathf.Clamp(Mathf.RoundToInt(.10f*keyDepthPixels),9,24):
                Mathf.Clamp(Mathf.RoundToInt(.8f*pitchPixels),9,36);
            int margin=radius+5;
            if(!frame.View.Contains(p-margin*dir)||!frame.View.Contains(p+margin*dir)||dir.sqrMagnitude<.9f)return false;
            int Bright(int offset){
                var q=p+dir*offset;
                var c=frame.Pixels[Mathf.RoundToInt(q.y)*frame.Width+Mathf.RoundToInt(q.x)];
                return (77*c.r+150*c.g+29*c.b)>>8;
            }
            int best=-1,k=0;
            for(int j=-radius;j<=radius;j++){
                int contrast=Math.Min(Bright(j-2),Bright(j-4))-Math.Max(Bright(j+2),Bright(j+4));
                if(contrast>best){best=contrast;k=j;}
            }
            if(best<24 || Mathf.Abs(k)==radius)return false;
            v.Slots.Add(slot);v.Normals.Add(dir);v.Pixels.Add(p+k*dir);return true;
        }
        float inward=end==0?1:-1;
        foreach(float z in new[]{.18f,.35f,.55f,.72f,.86f})
            if(Probe(new Vector2(end,z),new Vector2(-inward/count,0)))side++;
        for(int j=0;j<6;j++){
            float x=end+inward*(j+.5f)/count;
            if(Probe(new Vector2(x,0),new Vector2(0,-.1f)))front++;
            if(Probe(new Vector2(x,1),new Vector2(0,.1f)))rear++;
        }
        return side>=3 && front>=3 && rear>=3?v:null;
    }
    internal Vector3[] Refine(PianoCameraFrame frame,Vector3[] board,int count,out string status,out string prompt)
    {
        Vector3[] chosen=board;
        var pivot=Vector3.Lerp(board[0],board[1],(middleSlot+.5f)/count);
        var across=(board[1]-board[0]).normalized;
        var back=(board[3]-board[0]).normalized;
        var up=Vector3.Cross(back,across).normalized;
        float baseline=CenterError(board,count);
        for(int e=0;e<2;e++){
            var evidence=ReadEnd(frame,board,count,e);
            if(evidence==null)continue;
            observed[e]=evidence;
            if(evidence.Error(board)>3f)confirmed[e]=null;
            var opposite=observed[1-e];
            float best=evidence.Error(chosen);
            void Consider(Vector3[] candidate){
                if(opposite==null || opposite.Error(candidate)>opposite.Error(board)+.05f)return;
                float err=evidence.Error(candidate);
                if(err+.12f>=best || CenterError(candidate,count)>Mathf.Min(baseline+.20f,3.5f))return;
                if(confirmed.Any(v=>v!=null && v.Error(candidate)>Mathf.Min(3f,v.Error(board)+.15f)))return;
                chosen=candidate;best=err;
            }
            foreach(var axis in new[]{across,up,back})foreach(float sign in new[]{-1f,1f}){
                var rotation=Quaternion.AngleAxis(.15f*sign,axis);
                Consider(Array.ConvertAll(board,p=>pivot+rotation*(p-pivot)));
                Consider(Array.ConvertAll(board,p=>p+axis*(.001f*sign)));
            }
            // Scale is identifiable across the span only once both physical ends
            // have supplied evidence. Keep one uniform pitch, anchored at middle C.
            if(opposite!=null){
                foreach(float sign in new[]{-1f,1f}){
                    var wider=Array.ConvertAll(board,p=>p+across*(Vector3.Dot(p-pivot,across)*.0015f*sign));
                    var deeper=(Vector3[])board.Clone();
                    deeper[2]+=back*(.001f*sign);
                    deeper[3]+=back*(.001f*sign);
                    foreach(var candidate in new[]{wider,deeper})
                        if(opposite.Error(candidate)+.05f<opposite.Error(board))Consider(candidate);
                }
            }
            if(best<=2.5f && CenterError(chosen,count)<=3.5f)confirmed[e]=evidence;
        }
        for(int e=0;e<2;e++)
            if(confirmed[e]!=null && confirmed[e].Error(chosen)>3f)confirmed[e]=null;
        status="Center fit · bass "+(confirmed[0]!=null?"checked":"unchecked")+" · treble "+(confirmed[1]!=null?"checked":"unchecked");
        prompt = observed[0] == null ? "Look at the leftmost key." :
            observed[1] == null ? "Look at the rightmost key." : null;
        return chosen;
    }
}
