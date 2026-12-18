using System;
using System.Collections.Generic;
using UnityEngine;

// At a side seen against white, the far silhouette is the raised cap and the near
// silhouette is the foot. A stationary 2-D silhouette cannot determine key height.
internal sealed class PianoBlackSideFit
{
    internal struct Reading
    {
        internal Vector3 Origin, Ray;
        internal Vector2 Offset, Slope;
        internal DateTime Time;
        internal int Visible;
        internal bool Has(int side) => (Visible & (1<<side))!=0;
    }
    readonly List<Reading> views = new List<Reading>(8);
    Reading previous;
    internal bool NeedsRepeat { get; private set; }
    internal void Clear() { views.Clear();previous=default;NeedsRepeat=false; }

    internal void Rebase(Vector2 appliedSides,float appliedHeight)
    {
        previous.Offset-=appliedSides+previous.Slope*appliedHeight;
        for(int i=0;i<views.Count;i++)
        {
            var view=views[i];
            view.Offset-=appliedSides+view.Slope*appliedHeight;
            views[i]=view;
        }
    }

    internal bool Confirm(Reading fresh,out Vector2 sides,out float height)
    {
        sides=Vector2.zero;height=0;
        NeedsRepeat=false;
        if(fresh.Visible==0 || fresh.Time<=previous.Time)return false;
        var earlier=previous;
        previous=fresh;
        // Repeat observations can locate a grounded side even when height is unobservable.
        // Incomplete views can train the side/height solve. A fresh full silhouette judges it.
        if(ConfirmHeight(fresh,out sides,out height))return true;
        sides=Vector2.zero;
        height=0;
        // A failed independent judge must not then be counted as a stationary repeat.
        if(earlier.Visible!=0 && (earlier.Origin-fresh.Origin).sqrMagnitude>.04f*.04f &&
            Vector3.Dot(earlier.Ray,fresh.Ray)<.998f)return false;
        double elapsed=(fresh.Time-earlier.Time).TotalSeconds;
        if(elapsed<.20 || elapsed>5 || (fresh.Visible & earlier.Visible)==0)
        {
            NeedsRepeat=Mathf.Max(Mathf.Abs(fresh.Offset.x),Mathf.Abs(fresh.Offset.y))>.0012f;
            return false;
        }
        float grounded=0;
        int groundSide=-1;
        for(int side=0;side<2;side++)
        {
            if(!fresh.Has(side) || !earlier.Has(side))continue;
            float a=earlier.Offset[side], b=fresh.Offset[side];
            if(a*b<=0 || Mathf.Abs(a-b)>.0018f)continue;
            float repeated=Mathf.Sign(b)*Mathf.Min(Mathf.Abs(a),Mathf.Abs(b));
            // Reserve the displacement that a plausible height error could explain.
            float slope=Mathf.Max(Mathf.Abs(fresh.Slope[side]),Mathf.Abs(earlier.Slope[side]));
            sides[side]=Mathf.Sign(repeated)*Mathf.Max(0,Mathf.Abs(repeated)-slope*.010f);
            if(slope<.03f) {groundSide=side;grounded=sides[side];}
        }
        if(groundSide>=0 && fresh.Visible==3 && earlier.Visible==3)
        {
            int far=1-groundSide;
            // The two silhouettes corroborate a translation. Never drag the other side
            // farther than the motion it independently shows on both exposures.
            float other=fresh.Offset[far],old=earlier.Offset[far];
            if(grounded*other>0 && grounded*old>0 && Mathf.Abs(old-other)<.0018f &&
                Mathf.Abs(grounded-other)<.0018f)
                sides[far]=Mathf.Sign(other)*Mathf.Min(Mathf.Abs(grounded),Mathf.Min(Mathf.Abs(old),Mathf.Abs(other)));
        }
        return Mathf.Max(Mathf.Abs(sides.x),Mathf.Abs(sides.y))>=.00065f;
    }

    bool ConfirmHeight(Reading fresh,out Vector2 sides,out float height)
    {
        sides=Vector2.zero;height=0;
        views.RemoveAll(v=>(fresh.Time-v.Time).TotalSeconds>120 ||
            (v.Origin-fresh.Origin).sqrMagnitude<.032f*.032f || Vector3.Dot(v.Ray,fresh.Ray)>.9985f);
        bool accepted=false;
        if(fresh.Visible==3 && views.Count>=2)
        {
            // Each side has its own intercept. Both slopes describe the same lift.
            // Fit earlier observations only. Try dropping one view to handle a shadow.
            int bestVotes=0;float bestError=float.PositiveInfinity;
            for(int omit=-1;omit<(views.Count>=4?views.Count:0);omit++)
            {
                Vector2 average=Vector2.zero,meanSlope=Vector2.zero,counts=Vector2.zero;
                for(int i=0;i<views.Count;i++) if(i!=omit)
                    for(int s=0;s<2;s++) if(views[i].Has(s))
                    {
                        average[s]+=views[i].Offset[s]; meanSlope[s]+=views[i].Slope[s]; counts[s]++;
                    }
                if(counts.x<2 || counts.y<2)continue;
                for(int s=0;s<2;s++){average[s]/=counts[s];meanSlope[s]/=counts[s];}
                float energy=0,product=0;
                for(int i=0;i<views.Count;i++) if(i!=omit)
                    for(int s=0;s<2;s++) if(views[i].Has(s))
                    {
                        float dv=views[i].Slope[s]-meanSlope[s];
                        energy+=dv*dv;product+=dv*(views[i].Offset[s]-average[s]);
                    }
                if(energy<=.11f && Mathf.Max(Mathf.Abs(meanSlope.x),Mathf.Abs(meanSlope.y))>=.23f)continue;
                float h=energy>.11f?product/energy:0;
                if(Mathf.Abs(h)>.0065f)continue;
                var xy=average-meanSlope*h;
                int votes=0;float error=0;
                foreach(var v in views)
                {
                    var residual=v.Offset-xy-v.Slope*h;
                    float worst=Mathf.Max(v.Has(0)?Mathf.Abs(residual.x):0,v.Has(1)?Mathf.Abs(residual.y):0);
                    if(worst>.0019f)continue;
                    votes++;error+=worst*worst;
                }
                if(votes*4<views.Count*3 || votes<bestVotes || (votes==bestVotes && error>=bestError))continue;
                bestVotes=votes;bestError=error;sides=xy;height=h;
            }
            var holdout=fresh.Offset-sides-fresh.Slope*height;
            accepted=bestVotes>=2 && Mathf.Max(Mathf.Abs(holdout.x),Mathf.Abs(holdout.y))<.0017f &&
                (fresh.Offset.sqrMagnitude>.00065f*.00065f || Mathf.Abs(height)>.001f);
        }
        if(views.Count==8)views.RemoveAt(0);
        views.Add(fresh);
        return accepted;
    }

    internal bool PreservesAlignedSides(Vector2 movement,float height)
    {
        foreach(var v in views)
            for(int side=0;side<2;side++) if(v.Has(side))
            {
                float before=Mathf.Abs(v.Offset[side]);
                float after=Mathf.Abs(v.Offset[side]-movement[side]-v.Slope[side]*height);
                if(before<.0015f && after>Mathf.Max(.0015f,before+.0006f))return false;
            }
        return true;
    }

    internal static bool Read(PianoCameraFrame frame,byte[] heat,PianoKeyMasks masks,PianoSegmenter.Key key,
        int index,out Reading reading)
    {
        reading=new Reading { Offset=Vector2.zero,Slope=Vector2.zero };
        var board=masks.Board;
        var up=board.Normal;var across=board.Across.normalized;
        float pitch=board.Across.magnitude/masks.Count;
        float lift=key.MeasuredHeight>0 ? key.MeasuredHeight : PianoKeySurface.NominalBlackHeight;
        var mid=board.Origin+board.Across*key.Center.x+board.Depth*key.Center.y;
        reading.Origin=frame.Origin;reading.Ray=(frame.Origin-mid).normalized;reading.Time=frame.Timestamp;
        if(Vector3.Dot(frame.Origin-mid,up)<.12f)return false;
        for(int side=0;side<2;side++)
        {
            var front=key.Polygon[side];
            var rear=key.Polygon[3-side];
            var onSide=board.Origin+board.Across*((front.x+rear.x)*.5f)+board.Depth*((front.y+rear.y)*.5f);
            bool raised=Vector3.Dot(frame.Origin-onSide,across)*(side==0?-1:1)<0;
            if(!raised && key.FrontBase?.Length==2)front=key.FrontBase[side];
            bool Strip(float t,out float shift,out float slope)
            {
                shift=0;slope=0;
                Vector3 World(float position)
                {
                    var uv=Vector2.Lerp(front,rear,position);
                    return board.Origin+board.Across*uv.x+board.Depth*uv.y+(raised?up*lift:Vector3.zero);
                }
                var at=World(t);
                if(!masks.TrySideGuide(frame,index,side,at,out var guide))return false;
                var a=frame.Project(World(t-.10f)+across*guide);
                var b=frame.Project(World(t+.10f)+across*guide);
                var direction=(frame.Project(at+across*.002f)-frame.Project(at-across*.002f))/.004f;
                int sign=side==0?1:-1;
                if(!PianoTeedEdges.Offset(frame,heat,a,b,direction*sign,pitch,
                    PianoTeedEdges.Kind.BlackFoot,out float step,.16f*pitch))return false;
                shift=guide+step*sign;
                var edge=at+across*shift;
                var inside=frame.Project(edge+across*(sign*.11f*pitch));
                var outside=frame.Project(edge-across*(sign*.11f*pitch));
                if(!frame.View.Contains(inside) || !frame.View.Contains(outside))return false;
                // Require the same dark key against its lighter neighbour at both stations.
                // TEED can also respond to a finger, shadow or engraving.
                float dark=PianoEdgeRefinement.Luma(frame,inside),light=PianoEdgeRefinement.Luma(frame,outside);
                if(light-dark<16 || dark>.76f*light)return false;
                Color32 inner=frame.Pixels[Mathf.RoundToInt(inside.y)*frame.Width+Mathf.RoundToInt(inside.x)];
                Color32 outer=frame.Pixels[Mathf.RoundToInt(outside.y)*frame.Width+Mathf.RoundToInt(outside.x)];
                float si=Mathf.Max(1,inner.r+inner.g+inner.b),so=Mathf.Max(1,outer.r+outer.g+outer.b);
                if(dark>26 && inner.r/si-outer.r/so>.075f && inner.b/si-outer.b/so<-.018f)return false;
                var normal=new Vector2(a.y-b.y,b.x-a.x).normalized;
                var vertical=(frame.Project(at+up*.002f)-frame.Project(at-up*.002f))/.004f;
                slope=raised?Vector2.Dot(vertical,normal)/Vector2.Dot(direction,normal):0;
                return Mathf.Abs(shift)<.48f*pitch;
            }
            if(!Strip(.29f,out float frontShift,out float frontSlope) ||
                !Strip(.68f,out float rearShift,out float rearSlope) ||
                Mathf.Abs(frontShift-rearShift)>.0025f)continue;
            reading.Visible|=1<<side;
            reading.Offset[side]=(frontShift+rearShift)*.5f;
            reading.Slope[side]=(frontSlope+rearSlope)*.5f;
        }
        return reading.Visible!=0;
    }
}
