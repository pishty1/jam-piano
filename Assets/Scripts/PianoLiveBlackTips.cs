using System;
using System.Collections.Generic;
using UnityEngine;

// Worker-owned. The caller admits only exposures with a locally stable white playing
// surface. The measured feature is the black front face at the white surface height.
public sealed class PianoLiveBlackTips
{
    struct Sample
    {
        public Vector3 Origin;
        public DateTime Time;
        public float Offset;
    }

    sealed class Tip
    {
        public int Key, Slot;
        public readonly PianoBlackSideFit Sides = new PianoBlackSideFit();
        public readonly PianoTeedEdges.Track Teed=new PianoTeedEdges.Track();
        public readonly List<Sample> History = new List<Sample>(6);
        public Vector3 Low, High, CapLow, CapHigh;
        public bool Valid, Changed, Stationary;
        public float Applied, Residual, Step;
    }

    readonly List<Tip> tips = new List<Tip>();
    readonly int whites;
    PianoLocalWhiteShape whiteShape;
    readonly PianoKeyboardSpanFit spanFit;
    readonly PianoRearEdgeFit rearEdge;
    PianoSegmenter.Result current;
    Vector3[] priorCorners;
    DateTime lastTime;
    public int RefinedTips { get; private set; }
    public int LastVisibleTips { get; private set; }
    internal readonly List<int> LastTipNotes=new List<int>(), LastSideNotes=new List<int>();
    public bool Observe(PianoCameraFrame frame, Vector3[] corners, out PianoSegmenter.Result corrected,
        bool[] excludedWhiteSlots=null, byte[] teed=null)
        => Observe(frame,corners,out corrected,excludedWhiteSlots,teed,null,null);

    public PianoLiveBlackTips(PianoSegmenter.Result source)
    {
        current = PianoKeyFusion.CopyMap(source);
        whiteShape = new PianoLocalWhiteShape(current);
        spanFit = new PianoKeyboardSpanFit(current);
        rearEdge = new PianoRearEdgeFit(current);
        for (int i = 0; i < current.Keys.Length; i++)
        {
            if (!current.Keys[i].IsBlack) { whites++; continue; }
            if (i > 0 && i + 1 < current.Keys.Length && !current.Keys[i-1].IsBlack && !current.Keys[i+1].IsBlack)
                tips.Add(new Tip { Key = i, Slot = whites });
        }
    }

    public int LastAdjustedWhiteSeams => whiteShape.AdjustedSeams;
    public int LastAdjustedWhiteLipCorners => whiteShape.AdjustedLipCorners;

    // Both color families share one map. A later black-foot edit therefore cuts
    // its notch against the latest white seam, even if that seam moved this frame.
    public bool ApplyWhiteEdges(Vector3[] corners, PianoWhiteEdgeAdjustment[] adjustments,
        out PianoSegmenter.Result corrected, int selectedWhiteSlot = -1)
    {
        corrected = null;
        if (!whiteShape.Apply(current, corners, adjustments, out var map, selectedWhiteSlot)) return false;
        current = map;
        // White-only deformation preserves all cached black measurement surfaces.
        corrected = PianoKeyFusion.CopyMap(current);
        return true;
    }

    internal bool ProtectsEnds(Vector3[] candidate) => spanFit.ProtectsEnds(candidate,current);
    internal PianoSegmenter.Result Current => current;
    internal bool EndsChecked => spanFit.EndsChecked;
    internal string SpanGuidance => spanFit.Guidance;

    internal bool ObserveSpan(PianoCameraFrame frame, Vector3[] corners, bool[] excluded, out PianoSegmenter.Result corrected)
    {
        corrected=null;
        if (!spanFit.Observe(frame,corners,current,excluded,out var map)) return false;
        current=map;
        // Subsequent seam corrections are bounded around the newly measured span.
        whiteShape=new PianoLocalWhiteShape(current);
        corrected=PianoKeyFusion.CopyMap(current);
        return true;
    }

    public bool RearNeedsOtherView => rearEdge.NeedsOtherView;
    public void ResetRearViews() => rearEdge.Reset();

    public bool ObserveRear(PianoCameraFrame frame, Vector3[] corners, bool[] excluded, out PianoSegmenter.Result corrected)
    {
        corrected = null;
        if (!rearEdge.Observe(frame, corners, current, excluded, out var map)) return false;
        current = map;
        corrected = PianoKeyFusion.CopyMap(current);
        return true;
    }

    // Keep the committed map and exposure watermark. Old pixels cannot become new votes.
    public void ResetViews()
    {
        LastVisibleTips = 0;
        foreach (var tip in tips) tip.History.Clear();
    }

    internal void ResetRegistration()
    {
        ResetViews();
        priorCorners=null;
        spanFit.Reset();
        foreach(var tip in tips){tip.Sides.Clear();tip.Teed.Clear();}
    }

    internal bool Observe(PianoCameraFrame frame, Vector3[] displayedCorners, out PianoSegmenter.Result corrected,
        bool[] excludedWhiteSlots, byte[] teed, PianoKeyMasks masks, bool[] supported, int selectedKey = -1)
    {
        corrected = null;
        LastTipNotes.Clear();
        LastVisibleTips = 0;
        if (frame?.Pixels == null || frame.Width < 12 || frame.Height < 12 ||
            (long)frame.Width * frame.Height != frame.Pixels.Length || displayedCorners?.Length != 4 ||
            frame.Timestamp <= lastTime || (frame.Timestamp-lastTime).TotalSeconds < .09) return false;
        if ((frame.Timestamp-lastTime).TotalSeconds > 15) ResetViews();
        lastTime = frame.Timestamp;
        Vector3 start = displayedCorners[0], across = displayedCorners[1]-start, away = displayedCorners[3]-start;
        float width = across.magnitude;
        Vector3 right = across.normalized, up = Vector3.Cross(away, right).normalized, back = Vector3.Cross(right, up);
        float depth = Vector3.Dot(away, back), skew = Vector3.Dot(away, right);
        if (!(width > .10f && width < 3 && depth > .06f && depth < .32f && whites > 1)) return false;
        float pitch = width / whites;
        if (!(pitch > .012f && pitch < .035f)) return false;
        bool moved = priorCorners == null;
        if (!moved) for (int i=0; i<4; i++) moved |= (displayedCorners[i]-priorCorners[i]).sqrMagnitude > .0012f*.0012f;
        if (moved)
        {
            ResetViews();
            priorCorners = (Vector3[])displayedCorners.Clone();
            foreach (var tip in tips) { tip.Teed.Clear(); Cache(tip, width, depth, skew); }
        }
        if (Vector3.Dot(frame.Origin-start, up) < .10f) return false;

        Vector3 World(Vector3 p) => start + right*p.x + up*p.y + back*p.z;
        bool Excluded(int slot) => excludedWhiteSlots != null && slot >= 0 && slot < excludedWhiteSlots.Length && excludedWhiteSlots[slot];
        foreach (var tip in tips)
        {
            tip.Stationary = false;
            tip.Residual = tip.Step = 0;
            if (Excluded(tip.Slot-1) || Excluded(tip.Slot)) { tip.History.Clear(); tip.Teed.Clear(); continue; }
            if (!tip.Valid || (supported!=null && !supported[tip.Slot])) continue;
            Vector3 a = World(tip.Low), b = World(tip.High), mid = (a+b)*.5f;
            if (Vector3.Dot(frame.Origin-mid, back) > -.045f) continue;
            Vector2 p = frame.Project(a), q = frame.Project(b);
            if (!frame.View.Contains(p) || !frame.View.Contains(q)) continue;
            Vector2 da = (frame.Project(a+back*.002f)-frame.Project(a-back*.002f))/.004f;
            Vector2 db = (frame.Project(b+back*.002f)-frame.Project(b-back*.002f))/.004f;
            float range = Mathf.Min(.019f,pitch*.80f);
            bool measured=TryImage(frame,p,q,da,db,frame.Project(World(tip.CapLow)),frame.Project(World(tip.CapHigh)),
                range,out float delta);
            float guide=0, along=.5f, predicted=0;
            Vector3 sampleA=a,sampleB=b, sampleShift=Vector3.zero;
            bool guided=masks!=null && masks.TryFrontSample(tip.Key,a,b,out along,out predicted);
            if(guided)
            {
                sampleShift=(b-a)*(along-.5f);
                guide=(predicted-masks.Board.UV(mid+sampleShift).y)*depth;
                var center=mid+sampleShift;
                sampleA=center-(b-a)*.34f; sampleB=center+(b-a)*.34f;
            }
            // Sample the physical foot around the columns used by the trained mask.
            // Shortening an obliquely viewed tip can also shift its projection sideways.
            var ga=frame.Project(sampleA+back*guide);var gb=frame.Project(sampleB+back*guide);
            bool neural=Mathf.Abs(guide)<=range && teed!=null;
            float residual=0;
            neural=neural && PianoTeedEdges.Offset(frame,teed,ga,gb,(da+db)*.5f,pitch,
                PianoTeedEdges.Kind.BlackFoot,out residual,guided?.0045f:float.PositiveInfinity);
            float observed=guide+residual;
            if(guided && neural && measured && Mathf.Abs(delta-observed)>=.0025f)
            {
                // The broad search can land on the bevel. Check the candidate foot using
                // the camera's two white flanks before choosing between conflicting edges.
                var shift=sampleShift+back*guide;
                if(TryImage(frame,frame.Project(a+shift),frame.Project(b+shift),da,db,
                    frame.Project(World(tip.CapLow)+shift),frame.Project(World(tip.CapHigh)+shift),
                    .0045f,out float local) &&
                    Mathf.Abs(local-residual)<.0025f) delta=guide+local;
                else continue;
            }
            if(neural && Mathf.Abs(observed)<=range && (!measured || Mathf.Abs(delta-observed)<.0025f)
                && tip.Teed.Confirm(frame,mid,tip.Applied+observed,out float target))
            {
                float shift=target-tip.Applied;
                if(Mathf.Abs(shift)>=.0012f && Mathf.Abs(observed-shift)<Mathf.Abs(observed))
                    tip.Step=Mathf.Clamp(shift,-.0045f,.0045f);
            }
            if(!measured)continue;
            LastVisibleTips++;
            tip.Residual = delta;
            var h = tip.History;
            h.RemoveAll(v => (frame.Timestamp-v.Time).TotalSeconds > 15);
            if (h.Count == 6) h.RemoveAt(0);
            h.Add(new Sample { Time=frame.Timestamp, Origin=frame.Origin, Offset=tip.Applied+delta });
            if (Mathf.Abs(delta)<.0013f) continue;

            int agree=0; bool independent=false; float sum=0;
            float tolerance=Mathf.Min(.0033f,.0016f+.13f*Mathf.Abs(delta));
            for (int j=0;j<h.Count;j++)
            {
                if (Mathf.Abs(h[j].Offset-tip.Applied-delta)>tolerance) continue;
                agree++; sum+=h[j].Offset-tip.Applied;
                if ((frame.Timestamp-h[j].Time).TotalSeconds>=.14 &&
                    (frame.Origin-h[j].Origin).sqrMagnitude>=.042f*.042f &&
                    Vector3.Cross((frame.Origin-mid).normalized,(h[j].Origin-mid).normalized).sqrMagnitude>.035f*.035f)
                    independent=true;
            }
            if (agree*2<=h.Count) continue;
            if (independent && agree>=2) tip.Step=tip.Step!=0 ? .5f*(tip.Step+Mathf.Clamp(sum/agree,-.0045f,.0045f)) : Mathf.Clamp(sum/agree,-.012f,.012f);
            if (agree>=3 && (frame.Timestamp-h[0].Time).TotalSeconds>=.22) tip.Stationary=true;
        }

        // A stationary exposure cannot resolve arbitrary pose/depth ambiguity on one note.
        // With white registration held, corroborate the same metric discrepancy on separate noses.
        foreach (var tip in tips)
        {
            if (!tip.Stationary || tip.Step != 0) continue;
            int count=0, low=tip.Slot, high=tip.Slot;
            foreach (var peer in tips)
            {
                if (!peer.Stationary || Mathf.Sign(peer.Residual)!=Mathf.Sign(tip.Residual) ||
                    Mathf.Abs(peer.Residual-tip.Residual)>.0024f+.24f*Mathf.Abs(tip.Residual)) continue;
                count++; low=Math.Min(low,peer.Slot); high=Math.Max(high,peer.Slot);
            }
            if (count>=3 && high-low>=3) tip.Step=Mathf.Clamp(tip.Residual,-.0045f,.0045f);
        }
        PianoSegmenter.Result copy = null;
        foreach (var tip in tips)
        {
            // Peer observations can corroborate the target. Only commit its own geometry.
            if (selectedKey >= 0 && tip.Key != selectedKey) { tip.Step = 0; continue; }
            float target = Mathf.Clamp(tip.Applied + tip.Step, -.018f, .018f);
            tip.Step = target-tip.Applied;
            if (Mathf.Abs(tip.Step)<.0012f) {tip.Step=0;continue;}
            if (copy==null) copy=PianoKeyFusion.CopyMap(current);
            if (!Change(copy,tip,width,depth,skew)) tip.Step=0;
        }
        if (copy==null || !tips.Exists(t=>t.Step!=0) || !PianoKeySurface.CheckMap(copy,displayedCorners)) return false;
        current=copy;
        foreach(var tip in tips) if(tip.Step!=0)
        {
            tip.Applied+=tip.Step;
            LastTipNotes.Add(copy.Keys[tip.Key].Midi);
            if(!tip.Changed){tip.Changed=true;RefinedTips++;}
            tip.History.Clear();
            Cache(tip,width,depth,skew);
        }
        corrected=PianoKeyFusion.CopyMap(current);
        return true;
    }

    internal bool NeedsSideCheck { get; private set; }

    internal bool ObserveSides(PianoCameraFrame frame,Vector3[] corners,bool[] excluded,byte[] heat,
        PianoKeyMasks masks,out PianoSegmenter.Result updated,bool[] supported=null,int selectedKey=-1)
    {
        updated=null;
        LastSideNotes.Clear();
        NeedsSideCheck=false;
        float width=masks.Board.Across.magnitude;
        PianoSegmenter.Result copy=null;
        var changed=new List<(Tip tip,Vector2 lateral,float height)>();
        foreach(var tip in tips)
        {
            if(excluded!=null && (excluded[tip.Slot] || excluded[tip.Slot-1])){tip.Sides.Clear();continue;}
            if(selectedKey>=0 && tip.Key!=selectedKey)continue;
            if(supported!=null && !supported[tip.Slot])continue;
            var key=current.Keys[tip.Key];
            if(!PianoBlackSideFit.Read(frame,heat,masks,key,tip.Key,out var obs))continue;
            bool confirmed=tip.Sides.Confirm(obs,out var sides,out float dh);
            NeedsSideCheck|=tip.Sides.NeedsRepeat;
            if(!confirmed)continue;
            float height=key.MeasuredHeight>0?key.MeasuredHeight:PianoKeySurface.NominalBlackHeight;
            if(height+dh<.005f || height+dh>.023f || Mathf.Max(Mathf.Abs(sides.x),Mathf.Abs(sides.y))>.45f*width/whites)continue;
            if(Mathf.Max(Mathf.Abs(sides.x),Mathf.Abs(sides.y),Mathf.Abs(dh))<.00065f)continue;
            var left=current.Keys[tip.Key-1].Polygon;var right=current.Keys[tip.Key+1].Polygon;
            if(left.Length<6 || right.Length<6)continue;
            // Retain the white fronts, rear casing depths and shared seam below the nose.
            Vector2 lo=Vector2.right*(Mathf.Clamp(sides.x,-.0035f,.0035f)/width);
            Vector2 hi=Vector2.right*(Mathf.Clamp(sides.y,-.0035f,.0035f)/width);
            if(left[3].x+lo.x>=left[2].x || right[right.Length-2].x+hi.x<=right[right.Length-1].x)continue;
            float lifted=Mathf.Abs(dh)>.0005f?Mathf.Clamp(dh,-.0025f,.0025f):0;
            var lateral=new Vector2(lo.x,hi.x)*width;
            // Judge the actual bounded move against the fresh view, including height parallax.
            var remaining=obs.Offset-lateral-obs.Slope*lifted;
            if(!tip.Sides.PreservesAlignedSides(lateral,lifted) || remaining.sqrMagnitude>=obs.Offset.sqrMagnitude ||
                Mathf.Abs(remaining.x)>Mathf.Abs(obs.Offset.x)+.0002f ||
                Mathf.Abs(remaining.y)>Mathf.Abs(obs.Offset.y)+.0002f)continue;
            // Avoid collapsing a black key onto the white seam under its foot.
            float pitch=width/whites;
            float widthChange=lateral.y-lateral.x;
            float front=(key.Polygon[1].x-key.Polygon[0].x)*width;
            float rear=(key.Polygon[2].x-key.Polygon[3].x)*width;
            if(widthChange<0 && Mathf.Min(front,rear)+widthChange<.30f*pitch ||
                widthChange>0 && Mathf.Max(front,rear)+widthChange>.82f*pitch)continue;
            copy??=PianoKeyFusion.CopyMap(current);
            var next=copy.Keys[tip.Key];
            next.Polygon[0]+=lo;next.Polygon[3]+=lo;next.Polygon[1]+=hi;next.Polygon[2]+=hi;
            next.Center+=(lo+hi)*.5f;
            if(next.FrontBase?.Length==2){next.FrontBase[0]+=lo;next.FrontBase[1]+=hi;}
            if(lifted!=0)next.MeasuredHeight=height+lifted;
            var low=copy.Keys[tip.Key-1].Polygon;var high=copy.Keys[tip.Key+1].Polygon;
            low[3]+=lo;low[4]+=lo;high[high.Length-2]+=hi;high[high.Length-3]+=hi;
            changed.Add((tip,lateral,lifted));
        }
        if(copy==null || !PianoKeySurface.CheckMap(copy,corners))return false;
        current=copy;
        NeedsSideCheck=true;
        float skew=Vector3.Dot(masks.Board.Depth,masks.Board.Across.normalized);
        float depth=Vector3.ProjectOnPlane(masks.Board.Depth,masks.Board.Across.normalized).magnitude;
        foreach(var edit in changed)
        {
            var tip=edit.tip;
            LastSideNotes.Add(current.Keys[tip.Key].Midi);
            tip.Sides.Rebase(edit.lateral,edit.height);
            tip.History.Clear();tip.Teed.Clear();Cache(tip,width,depth,skew);
        }
        updated=PianoKeyFusion.CopyMap(current);
        return true;
    }

    void Cache(Tip tip,float width,float depth,float skew)
    {
        var mesh=PianoKeySurface.Build(current.Keys[tip.Key],width,depth,skew);
        tip.Valid=mesh!=null;
        if(mesh==null)return;
        tip.Low=mesh.Vertices[11];tip.High=mesh.Vertices[10];
        tip.CapLow=mesh.Vertices[0];tip.CapHigh=mesh.Vertices[1];
    }

    static bool Change(PianoSegmenter.Result copy, Tip tip,float width,float depth,float skew)
    {
        var key=copy.Keys[tip.Key];
        var lo=copy.Keys[tip.Key-1].Polygon;var hi=copy.Keys[tip.Key+1].Polygon;
        if(lo.Length<6||hi.Length<6)return false;
        Vector2 UV(Vector3 point) => new Vector2((point.x-point.z/depth*skew)/width,point.z/depth);
        Vector2 RearShift(float dz) => new Vector2(-dz/depth*skew/width,dz/depth);
        Vector2 a=UV(tip.Low)+RearShift(tip.Step),b=UV(tip.High)+RearShift(tip.Step);
        float PhysicalX(Vector2 p) => p.x*width+p.y*skew;
        float span=PhysicalX(b)-PhysicalX(a);
        if (!(span>.0035f && span<.028f && a.y>lo[1].y+.10f && b.y>hi[0].y+.10f &&
              a.y<lo[4].y-.16f && b.y<hi[hi.Length-3].y-.16f)) return false;
        float u=(PhysicalX(lo[2])-PhysicalX(a))/span;
        if (!(u>.01f && u<.99f))return false;
        var cut=Vector2.Lerp(a,b,u);
        // Only the lower foot is observed. Retain the existing cap unless its nose
        // would overhang the foot or its bevel run would exceed 40% of its height.
        float height=key.MeasuredHeight>0?key.MeasuredHeight:PianoKeySurface.NominalBlackHeight;
        for(int i=0;i<2;i++)
        {
            float run=(key.Polygon[i].y-(i==0?a.y:b.y))*depth;
            key.Polygon[i]+=RearShift(Mathf.Clamp(run,.0002f,Mathf.Min(.0055f,.40f*height))-run);
        }
        key.FrontBase=new[]{a,b};
        key.Center=(key.Polygon[0]+key.Polygon[1]+key.Polygon[2]+key.Polygon[3])*.25f;
        lo[2]=hi[hi.Length-1]=cut;
        lo[3]=a; hi[hi.Length-2]=b;
        return true;
    }

    // Coordinates and signed derivatives use the original calibrated bottom-up exposure.
    // Search along the projected physical depth axis; evaluate contrast perpendicular
    // to the foot to avoid slipping along a foreshortened or slanted key.
    internal static bool TryImage(PianoCameraFrame f, Vector2 a,Vector2 b,Vector2 da,Vector2 db,
        Vector2 capA,Vector2 capB,float range,out float displacement)
    {
        displacement=0;
        Vector2 edge=b-a,d=(da+db)*.5f;
        float length=edge.magnitude;
        if (!(length>=8 && length<220 && d.magnitude>140 && d.magnitude<6500))return false;
        Vector2 n=new Vector2(-edge.y,edge.x)/length;
        if(Vector2.Dot(n,d)<0)n=-n;
        float speed=Vector2.Dot(n,d);
        if (!(speed>160 && speed>d.magnitude*.35f && speed*range>2 &&
             Vector2.Dot((capA+capB-a-b)*.5f,n)>1.2f))return false;
        Span<float> winners=stackalloc float[6];
        Span<float> ordered=stackalloc float[6];
        Span<float> strengths=stackalloc float[145];
        int count=0, mask=0;
        float flank=Mathf.Clamp(length*.10f,1.45f,3.5f);
        int steps=Mathf.Clamp(Mathf.CeilToInt(range*speed/.55f),4,72);
        float step=range/steps;
        for(int j=0;j<6;j++)
        {
            // Leave the center of the exposed white seam out of the foot measurement.
            float u=j<3 ? .16f+j*.105f : .63f+(j-3)*.105f;
            Vector2 p=Vector2.Lerp(a,b,u), g=Vector2.Lerp(da,db,u);
            if(!Inside(p-g*range,flank*2+2) || !Inside(p+g*range,flank*2+2))continue;
            float best=0, alternate=0;int index=0;
            for(int k=-steps;k<=steps;k++)
            {
                float strength=Response(p+g*(k*step));
                strengths[k+steps]=strength;
                if(strength>best){best=strength;index=k;}
            }
            if(best<15 || Math.Abs(index)>=steps)continue;
            for(int k=-steps;k<=steps;k++)
                if(Mathf.Abs((k-index)*step*speed)>Mathf.Max(3f,flank*1.5f))
                    alternate=Mathf.Max(alternate,strengths[k+steps]);
            if(alternate>.82f*best) continue;
            winners[j]=index*step; mask|=1<<j;
            int pos=count++;
            while(pos>0 && ordered[pos-1]>winners[j]) { ordered[pos]=ordered[pos-1];pos--; }
            ordered[pos]=winners[j];
        }
        if(count<4)return false;
        float median=(ordered[(count-1)/2]+ordered[count/2])*.5f;
        int support=0, inliers=0;
        for(int j=0;j<6;j++)
            if((mask&(1<<j))!=0 && Mathf.Abs(winners[j]-median)<Mathf.Max(.0018f,1.6f/speed))
            { support++; inliers|=1<<j; }
        if(support<4 || support*4<count*3 || (inliers&3)==0 || (inliers&48)==0)return false;
        Vector2 left=a+da*median,right=b+db*median;
        Vector2 t=right-left, center=(right+left)*.5f;
        // A cabinet rail or covered group has no two exposed white flanks around this
        // individual dark key. Compare to local white levels to tolerate warm lighting.
        Vector2 leftFlank=left-t*.30f+n*flank, rightFlank=right+t*.30f+n*flank;
        if(!Inside(leftFlank,2)||!Inside(rightFlank,2)||!Inside(center+n*flank*3,2))return false;
        float l=Luma(leftFlank),r=Luma(rightFlank),black=Luma(center+n*flank*2.1f);
        if(Mathf.Min(l,r)<black+15 || Mathf.Min(l,r)<.51f*Mathf.Max(l,r))return false;
        // Dark, colored occluders can have the same intensity drop as the piano nose.
        // Compare material chromaticity with neighboring white under the same illuminant.
        // Neutral shadows and black plastic have approximately the local white color.
        Vector2 neutral=(Chroma(leftFlank)+Chroma(rightFlank))*.5f;
        Vector2 rear=n*(flank*2.1f),front=n*(flank*2f);
        float outsideWhite=0;
        int usable=0, usableMask=0;
        for(int j=0;j<6;j++)
        {
            if((inliers&(1<<j))==0)continue;
            float u=j<3?.16f+j*.105f:.63f+(j-3)*.105f;
            Vector2 p=Vector2.Lerp(left,right,u);
            if(!Inside(p+rear,2)||!Inside(p-front,2))continue;
            outsideWhite=Mathf.Max(outsideWhite,Luma(p-front));
            Vector2 tint=Chroma(p+rear)-neutral;
            if(Luma(p+rear)>26 && (tint.x>.075f && tint.y<-.018f || tint.sqrMagnitude>.030f))continue;
            usable++;usableMask|=1<<j;
        }
        if(usable<3 || (usableMask&7)==0 || (usableMask&56)==0 || outsideWhite<.60f*Mathf.Min(l,r))return false;
        displacement=median;
        return true;

        bool Inside(Vector2 p,float margin)=> p.x>=margin && p.y>=margin && p.x < f.Width-1-margin && p.y < f.Height-1-margin;
        Vector2 Chroma(Vector2 p)
        {
            Color32 c=f.Pixels[Mathf.RoundToInt(p.y)*f.Width+Mathf.RoundToInt(p.x)];
            float sum=Mathf.Max(1,c.r+c.g+c.b);
            return new Vector2(c.r/sum,c.b/sum);
        }
        float Luma(Vector2 p)
        {
            int x=(int)p.x,y=(int)p.y;
            float fx=p.x-x,fy=p.y-y;int offset=y*f.Width+x;
            float Tone(Color32 c)=>(54*c.r+183*c.g+19*c.b)/256f;
            var px=f.Pixels;
            float bottom=Tone(px[offset])*(1-fx)+Tone(px[offset+1])*fx;
            float top=Tone(px[offset+f.Width])*(1-fx)+Tone(px[offset+f.Width+1])*fx;
            return bottom*(1-fy)+top*fy;
        }
        float Response(Vector2 p)
        {
            float inside=Luma(p+n*flank),outside=Luma(p-n*flank);
            float contrast=outside-inside;
            if(outside<35 || contrast<Mathf.Max(16f,outside*.23f) || inside>outside*.73f)return 0;
            float deeper=Luma(p+n*(flank*1.9f)), further=Luma(p-n*(flank*1.9f));
            if(deeper>outside-.65f*contrast || further<inside+.60f*contrast)return 0;
            float gradient=Luma(p-n*.83f)-Luma(p+n*.83f);
            if(gradient<Mathf.Max(7f,.16f*contrast))return 0;
            return gradient*.78f+contrast*.22f;
        }
    }
}
