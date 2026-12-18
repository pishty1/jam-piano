using System;
using System.Collections.Generic;
using UnityEngine;

// Number gaps inward from a visible physical end. Store positions in white-key pitches
// in the anchor plane, so observations of one end survive visits to the other end.
internal sealed class PianoKeyboardSpanFit
{
    sealed class Reading
    {
        public Vector3 Eye, Ray;
        public PianoCameraView View;
        public Vector2 Pixel, Normal;
        public DateTime Time;
        public float X, PixelsPerPitch;
    }

    readonly int[] whites;
    readonly List<Reading>[] tracks;
    readonly List<Reading>[] guards={new List<Reading>(6),new List<Reading>(6)};
    readonly bool[] checkedEnd = new bool[2];
    readonly bool[] seenEnd = new bool[2];
    readonly float[] front, measurement, scale, target, fit, weights, diagonal, link;
    readonly List<float> pitches = new List<float>();
    DateTime lastTime;
    Vector3[] boardPose;
    int Count => whites.Length;
    internal bool EndsChecked => checkedEnd[0] && checkedEnd[1];
    internal string Guidance
    {
        get
        {
            if (EndsChecked) return null;
            if (seenEnd[0] && !checkedEnd[0]) return "Lean sideways with the lowest white key in view";
            if (seenEnd[1] && !checkedEnd[1]) return "Lean sideways with the highest white key in view";
            if (checkedEnd[0]) return "Look at the outside of the highest white key";
            if (checkedEnd[1]) return "Look at the outside of the lowest white key";
            return null;
        }
    }

    internal PianoKeyboardSpanFit(PianoSegmenter.Result map)
    {
        var indices = new List<int>();
        for (int i=0; i<map.Keys.Length; i++) if (!map.Keys[i].IsBlack) indices.Add(i);
        whites = indices.ToArray();
        tracks = new List<Reading>[Count+1];
        for (int i=0; i<tracks.Length; i++) tracks[i] = new List<Reading>(6);
        front = new float[Count+1]; measurement = new float[Count+1];
        scale = new float[Count+1]; target = new float[Count+1];
        fit=new float[Count+1]; weights=new float[Count+1]; diagonal=new float[Count+1]; link=new float[Count+1];
    }

    internal void Reset()
    {
        foreach (var track in tracks) track.Clear();
        Array.Clear(checkedEnd,0,2); Array.Clear(seenEnd,0,2);
        boardPose = null;
    }

    internal bool Observe(PianoCameraFrame frame, Vector3[] corners, PianoSegmenter.Result map,
        bool[] excluded, out PianoSegmenter.Result adjusted)
    {
        adjusted = null;
        if (Count<4 || frame.Timestamp<=lastTime) return false;
        lastTime=frame.Timestamp;
        if (boardPose!=null)
            for (int i=0;i<4;i++) if ((boardPose[i]-corners[i]).sqrMagnitude>.00075f*.00075f) { Reset(); break; }
        boardPose ??= (Vector3[])corners.Clone();
        var origin=corners[0]; var across=corners[1]-origin; var depth=corners[3]-origin;
        var step=across/Count; float pitch=step.magnitude;
        if (!(pitch>.012f && pitch<.035f && Vector3.Dot(frame.Origin-origin,Vector3.Cross(depth,across).normalized)>.12f)) return false;
        for (int s=0;s<Count;s++) front[s]=map.Keys[whites[s]].Polygon[0].x*Count;
        front[Count]=map.Keys[whites[Count-1]].Polygon[1].x*Count;
        for (int s=0;s<=Count;s++) { measurement[s]=float.NaN; target[s]=front[s]; }
        Vector3 World(float x,float z) => origin + x*step + z*depth;

        for (int side=0;side<2;side++)
        {
            int dir=side==0?1:-1, end=side==0?0:Count;
            if (Excluded(end)) continue;
            var shape=map.Keys[whites[side==0?0:Count-1]].Polygon;
            var f=shape[side==0?0:1]; var r=shape[side==0?shape.Length-1:2];
            Vector3 Station(float t) { var p=Vector2.Lerp(f,r,t); return World(p.x*Count,p.y); }
            var mid=Station(.21f);
            var axis=-dir*across.normalized;
            var derivative=(frame.Project(mid+axis*.002f)-frame.Project(mid-axis*.002f))/.004f;
            if (!PianoRearEdgeFit.TryImage(frame,frame.Project(Station(.06f)),frame.Project(Station(.36f)),
                derivative,1.22f*pitch,out float delta,out float speed)) continue;
            float x=front[end]-dir*delta/pitch;
            // A groove has light keys on both sides. The casing stays dark outside.
            float outside=PianoEdgeRefinement.Luma(frame,frame.Project(World(x-dir*.28f,.20f)));
            float inside=PianoEdgeRefinement.Luma(frame,frame.Project(World(x+dir*.28f,.20f)));
            if (!(inside-outside>Mathf.Max(19f,inside*.22f))) continue;
            // A lip, shadow or piece of furniture alone cannot establish note identity.
            // Require two numbered grooves at plausible physical spacing.
            int found=0, misses=0;
            for (int k=1;k<=Count/2;k++)
            {
                int s=end+dir*k;
                if (Excluded(s)) break;
                if (!ReadGroove(frame,World,x+dir,k==1?.44f:.31f,out float groove,out float pixels))
                {
                    // A faint or occluded groove does not renumber its neighbours.
                    if (++misses>1) break;
                    x+=dir;
                    continue;
                }
                misses=0;
                if (Mathf.Abs(groove-front[s])>1.20f) break;
                if (float.IsNaN(measurement[s]) || Mathf.Abs(measurement[s]-groove)*pixels<=2f)
                {measurement[s]=groove; scale[s]=pixels;}
                else measurement[s]=float.NaN;
                x=groove; found++;
            }
            if (found<2)
            {
                for(int k=1;k<=Math.Min(Count/2,4);k++) measurement[end+dir*k]=float.NaN;
                continue;
            }
            seenEnd[side]=true;
            measurement[end]=front[end]-dir*delta/pitch;
            scale[end]=speed*pitch;
        }

        // All training measurements come from earlier, separated poses. Fit the entire
        // ordered set of boundaries before letting the incoming exposure judge any of them.
        Array.Clear(weights,0,weights.Length);
        Span<float> samples=stackalloc float[6];
        for (int s=0;s<=Count;s++)
        {
            var track=tracks[s];
            track.RemoveAll(v=>(frame.Timestamp-v.Time).TotalSeconds>120);
            if (float.IsNaN(measurement[s])) continue;
            var ray=(frame.Origin-World(measurement[s],.2f)).normalized;

            int count=0;
            foreach (var v in track) if (Separate(v,frame.Origin,ray)) samples[count++]=v.X;
            if (count<2) continue;
            float median=Median(samples,count), sum=0;
            int votes=0;
            foreach (var v in track)
            {
                if (!Separate(v,frame.Origin,ray) || Mathf.Abs(v.X-median)*v.PixelsPerPitch>2.5f) continue;
                float w=Mathf.Clamp(v.PixelsPerPitch*v.PixelsPerPitch/400f,.25f,9f);
                sum+=w*v.X; weights[s]+=w; votes++;
            }
            if (votes<2 || votes*4<count*3) { weights[s]=0; continue; }
            fit[s]=sum/weights[s];
        }
        FitSpacing();
        bool changed=false;
        for (int s=0;s<=Count;s++)
        {
            if (float.IsNaN(measurement[s])) continue;
            var point=World(measurement[s],.2f);
            var fresh=new Reading { Eye=frame.Origin, Ray=(frame.Origin-point).normalized, Time=frame.Timestamp,
                View=frame.View, X=measurement[s], PixelsPerPitch=scale[s] };
            int side=s==0?0:s==Count?1:-1;
            if (side>=0)
            {
                var polygon=map.Keys[whites[side==0?0:Count-1]].Polygon;
                var uv=Vector2.Lerp(polygon[side==0?0:1],polygon[side==0?polygon.Length-1:2],.21f);
                var hit=World(uv.x*Count+fresh.X-front[s],uv.y);
                fresh.Pixel=frame.Project(hit);
                var tangent=frame.Project(hit+.08f*depth)-fresh.Pixel;
                fresh.Normal=new Vector2(tangent.y,-tangent.x).normalized;
            }
            float before=Mathf.Abs(fresh.X-front[s])*fresh.PixelsPerPitch;
            if (side>=0 && before>3f) checkedEnd[side]=false;
            if (weights[s]>0)
            {
                float error=Mathf.Abs(fit[s]-fresh.X)*fresh.PixelsPerPitch;
                if (error<=2f && before<=2f && side>=0)
                {
                    checkedEnd[side]=true;
                    var guard=guards[side];
                    guard.Clear();
                    foreach (var v in tracks[s])
                        if (Mathf.Abs(v.X-front[s])*v.PixelsPerPitch<=2f && Separate(v,fresh.Eye,fresh.Ray))
                            guard.Add(v);
                    guard.Add(fresh);
                }
                if (error<=2f && before>1.45f && error+.65f<before)
                {
                    target[s]=Mathf.MoveTowards(front[s],fit[s],.22f);
                    changed=true;
                }
            }
            var track=tracks[s];
            int near=track.FindIndex(v=>!Separate(v,fresh.Eye,fresh.Ray));
            if (near<0)
            {
                if (track.Count==6) track.RemoveAt(0);
                track.Add(fresh);
            }
            else if ((fresh.Time-track[near].Time).TotalSeconds>2)
                track[near]=fresh;
        }
        if (!changed) return false;
        for (int s=0;s<Count;s++)
        {
            float w=target[s+1]-target[s], old=front[s+1]-front[s];
            if ((w<.55f && w<old-.001f) || (w>1.56f && w>old+.001f)) return false;
        }
        var copy=PianoKeyFusion.CopyMap(map);
        for (int s=0;s<=Count;s++)
        {
            float dx=(target[s]-front[s])/Count;
            if (Mathf.Abs(dx)<1e-7f) continue;
            var left=s>0?copy.Keys[whites[s-1]]:null;
            var right=s<Count?copy.Keys[whites[s]]:null;
            var move=Vector2.right*dx;
            if (left!=null) {left.Polygon[1]+=move;left.Center+=move*.5f;}
            if (right!=null) {right.Polygon[0]+=move;right.Center+=move*.5f;}
            if (left==null) right.Polygon[right.Polygon.Length-1]+=move;
            else if (right==null) left.Polygon[2]+=move;
            else if (whites[s]==whites[s-1]+1)
                right.Polygon[right.Polygon.Length-1]=left.Polygon[2]+=move;
            else
            {
                var lp=left.Polygon;var rp=right.Polygon;
                if (lp.Length<6 || rp.Length<6) return false;
                // A single displaced white seam can slide beneath a stationary cap.
                // Move the cap only when a neighbouring measurement corroborates the drift.
                float stepChange=target[s]-front[s];
                bool agrees(int neighbour) => stepChange*(target[neighbour]-front[neighbour])>0;
                if (!agrees(s-1) && !agrees(s+1))
                {
                    var a=lp[3]; var b=rp[rp.Length-2];
                    if (b.x-a.x<.0035f/across.magnitude) return false;
                    float t=Mathf.Clamp((lp[2].x+dx-a.x)/(b.x-a.x),.04f,.96f);
                    lp[2]=rp[rp.Length-1]=Vector2.Lerp(a,b,t);
                    continue;
                }
                // A change in pitch spacing translates the cap and both neighbouring
                // notches together, preserving their measured widths and clearances.
                var black=copy.Keys[whites[s]-1];
                for(int j=0;j<black.Polygon.Length;j++) black.Polygon[j]+=move;
                if(black.FrontBase!=null)
                    for(int j=0;j<black.FrontBase.Length;j++) black.FrontBase[j]+=move;
                black.Center+=move;
                for(int j=2;j<=4;j++) lp[j]+=move;
                for(int j=rp.Length-3;j<rp.Length;j++) rp[j]+=move;
            }
        }
        if (!PianoKeySurface.CheckMap(copy,corners,previousWidths:map.Keys)) return false;
        adjusted=copy;
        return true;

        bool Excluded(int slot) => excluded!=null && excluded[slot];
    }

    // Minimise measured boundary error plus a weak common-pitch constraint between
    // adjacent measured seams. The two end-key widths are independent parameters.
    void FitSpacing()
    {
        pitches.Clear();
        for (int s=1;s<Count-1;s++)
            if (weights[s]>0 && weights[s+1]>0) pitches.Add(fit[s+1]-fit[s]);
        pitches.Sort();
        float pitch=pitches.Count==0?1f:Mathf.Clamp(pitches[pitches.Count/2],.85f,1.15f);
        Array.Clear(link,0,link.Length);
        for (int s=0;s<=Count;s++)
        {
            diagonal[s]=weights[s]>0?weights[s]:1f;
            fit[s]=weights[s]>0?fit[s]*weights[s]:front[s];
        }
        for (int s=1;s<Count-1;s++)
        {
            float w=.08f*Mathf.Min(weights[s],weights[s+1]);
            link[s]=w; diagonal[s]+=w; diagonal[s+1]+=w;
            fit[s]-=w*pitch; fit[s+1]+=w*pitch;
        }
        // Tridiagonal normal equations for the chain of key boundaries.
        for (int s=1;s<=Count;s++)
        {
            float factor=link[s-1]/diagonal[s-1];
            diagonal[s]-=factor*link[s-1]; fit[s]+=factor*fit[s-1];
        }
        for (int s=Count;s>=0;s--)
            fit[s]=(fit[s]+(s<Count?link[s]*fit[s+1]:0))/diagonal[s];
    }

    internal bool ProtectsEnds(Vector3[] candidate,PianoSegmenter.Result map)
    {
        for (int side=0;side<2;side++)
        {
            var p=map.Keys[whites[side==0?0:Count-1]].Polygon;
            var uv=Vector2.Lerp(p[side==0?0:1],p[side==0?p.Length-1:2],.21f);
            var world=candidate[0]+(candidate[1]-candidate[0])*uv.x+(candidate[3]-candidate[0])*uv.y;
            int bad=0;
            foreach (var v in guards[side])
                if (!(Mathf.Abs(Vector2.Dot(v.Normal,v.View.Project(world)-v.Pixel))<=2.5f)) bad++;
            if (bad>0 && bad*3>=guards[side].Count) return false;
        }
        return true;
    }

    static bool Separate(Reading a,Vector3 eye,Vector3 ray) =>
        (a.Eye-eye).sqrMagnitude>.04f*.04f && Vector3.Dot(a.Ray,ray)<.998f;

    static float Median(Span<float> xs,int count)
    {
        for (int j=1;j<count;j++)
        {
            float value=xs[j]; int i=j;
            while (i>0 && xs[i-1]>value) {xs[i]=xs[i-1];i--;}
            xs[i]=value;
        }
        return .5f*(xs[(count-1)/2]+xs[count/2]);
    }

    // Match the same thin dark groove at separated depths on the white tops.
    internal static bool ReadGroove(PianoCameraFrame frame,Func<float,float,Vector3> world,float expected,
        float range,out float position,out float pixels)
    {
        position=pixels=0;
        Span<float> estimates=stackalloc float[5];
        int count=0;
        for (int j=0;j<5;j++)
        {
            float z=.055f+j*.048f;
            var center=frame.Project(world(expected,z));
            var axis=frame.Project(world(expected+.5f,z))-frame.Project(world(expected-.5f,z));
            var tangent=frame.Project(world(expected,z+.05f))-frame.Project(world(expected,z-.05f));
            var normal=new Vector2(tangent.y,-tangent.x).normalized;
            float speed=Mathf.Abs(Vector2.Dot(axis,normal));
            if (!(speed>=8 && speed<200)) continue;
            int steps=Mathf.Clamp(Mathf.CeilToInt(range*speed/.5f),6,80);
            float best=0,xBest=0,other=0;
            for (int k=-steps;k<=steps;k++)
            {
                float x=(float)k*range/steps;
                var p=center+x*axis;
                float flank=Mathf.Clamp(speed*.14f,2,5);
                float l=PianoEdgeRefinement.Luma(frame,p-normal*flank);
                float r=PianoEdgeRefinement.Luma(frame,p+normal*flank);
                float tone=PianoEdgeRefinement.Luma(frame,p);
                float contrast=Mathf.Min(l,r)-tone;
                if (!(Mathf.Min(l,r)>44 && contrast>Mathf.Max(7,.055f*Mathf.Min(l,r)))) continue;
                if (contrast>best)
                {
                    if (Mathf.Abs(x-xBest)>.12f) other=best;
                    best=contrast;xBest=x;
                }
                else if (Mathf.Abs(x-xBest)>.12f) other=Mathf.Max(other,contrast);
            }
            if (best==0 || other>.8f*best || Mathf.Abs(xBest)>=range) continue;
            estimates[count++]=expected+xBest;
            pixels=Mathf.Max(pixels,speed);
        }
        if (count<2) return false;
        for (int j=0;j<count;j++) for (int k=j+1;k<count;k++)
            if (Mathf.Abs(estimates[j]-estimates[k])*pixels<1.75f)
            {position=(estimates[j]+estimates[k])*.5f;return true;}
        return false;
    }
}
