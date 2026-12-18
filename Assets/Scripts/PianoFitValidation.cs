using System;
using System.Collections.Generic;
using UnityEngine;

// A fixed display snapshot plus a disjoint set of camera exposures. This object never fits a key.
public sealed class PianoFitValidation
{
    public readonly struct Report
    {
        public readonly int TotalSections, CheckedSections, PassedSections, FailedSections;
        public readonly int CheckedWhites, TotalWhites, CheckedEdges, TotalEdges, TargetCheckedEdges, TargetTotalEdges;
        public readonly int FirstWhite, LastWhite, FailedLowMidi, FailedHighMidi;
        public readonly float WorstPixels;
        public readonly Vector3 TargetCenter, MoveDirection;
        public readonly bool NeedsNewAngle, LowObservability, Complete, Passed, NoMoreTargets, HasPendingRepair;
        public readonly bool TargetInView, NoSuggestedAngle;
        internal Report(int sections,int completeSections,int passedSections,int failedSections,int checkedWhites,
            int whites,int checkedEdges,int edges,int first,int last,Vector3 center,int low,int high,float pixels,
            bool needsAngle,bool lowVisibility,Vector3 move,bool pendingRepair,bool targetInView,bool noSuggestedAngle,int targetChecked,int targetTotal)
        {
            TotalSections=sections;CheckedSections=completeSections;PassedSections=passedSections;FailedSections=failedSections;
            CheckedWhites=checkedWhites;TotalWhites=whites;CheckedEdges=checkedEdges;TotalEdges=edges;
            FirstWhite=first;LastWhite=last;TargetCenter=center;FailedLowMidi=low;FailedHighMidi=high;
            WorstPixels=pixels;NeedsNewAngle=needsAngle;LowObservability=lowVisibility;MoveDirection=move;NoMoreTargets=first<0;HasPendingRepair=pendingRepair;
            TargetInView=targetInView;NoSuggestedAngle=noSuggestedAngle;TargetCheckedEdges=targetChecked;TargetTotalEdges=targetTotal;
            Complete=edges>0 && checkedEdges==edges;Passed=Complete && failedSections==0;
        }
    }

    private enum Shape { Gap, Lip, LeftEnd, RightEnd, BlackLow, BlackHigh, BlackNose }
    private struct Vote
    {
        public Vector3 Origin;
        public float Pixels, Metres;
        public bool MetricReliable;
        public int Sign; // 0 is aligned; +/- indicates a reliably displaced contour.
    }
    private sealed class Edge
    {
        public Shape Shape;
        public int First,Last,LowMidi,HighMidi;
        public Vector3 A,B,BaseA,BaseB;
        public readonly List<Vote> Votes=new List<Vote>(5);
        public readonly List<Vector3> Excluded=new List<Vector3>();
        public bool Repair, RearGap;
        public int MetricViews;
        public float Metres;
        public int Verdict; // 0 unknown, 1 passed, -1 failed
        public float Error;
        public Vector3 Mid => (A+B)*.5f;
        public bool Raised => Shape==Shape.BlackLow || Shape==Shape.BlackHigh || Shape==Shape.BlackNose;
    }

    private Vector3 origin,across,away,up,side,back;
    private float width,depth,skew;
    private readonly int count,sections,phase;
    private readonly List<Vector3>[] training,observed;
    private readonly bool[] deferred;
    private readonly bool[] context, visible, novel, queried, resolved, failed, repairBands;
    private readonly float[] shifts=new float[5], scales=new float[5], metres=new float[5], response=new float[97];
    private List<Edge> edges;
    private bool hasTraining;
    private int preferredBand=-1,stickyBand=-1;
    private int[] failedNotes=Array.Empty<int>();
    public Report Status { get; private set; }
    public bool HasPendingRepair => Status.HasPendingRepair;

    public PianoFitValidation(PianoSweep.Placement placement,PianoSegmenter.Result frozenDisplayedMap)
    {
        if(placement==null || placement.Corners==null || placement.Corners.Length!=4)throw new ArgumentException("Missing board placement.");
        count=placement.WhiteCount;phase=placement.Lowest%12;
        if(count<2 || count>75)throw new ArgumentException("Invalid white-key count.");
        SetPlane(placement.Corners);
        sections=(count+5)/6;
        training=new List<Vector3>[sections];observed=new List<Vector3>[sections];deferred=new bool[sections];
        for(int i=0;i<sections;i++){training[i]=new List<Vector3>();observed[i]=new List<Vector3>();}
        context=new bool[count+1];visible=new bool[sections];novel=new bool[sections];queried=new bool[sections];
        resolved=new bool[count];failed=new bool[count];repairBands=new bool[sections];
        edges=Freeze(frozenDisplayedMap);Status=Summarize(default,false,false);
    }

    private void SetPlane(Vector3[] corners)
    {
        var span=corners[1]-corners[0];var rail=corners[3]-corners[0];
        var x=span.normalized;var normal=Vector3.Cross(rail,span).normalized;var z=Vector3.Cross(x,normal);
        float length=span.magnitude,d=Vector3.Dot(rail,z);
        if(!(length>0 && d>0))throw new ArgumentException("Invalid keyboard plane.");
        origin=corners[0];across=span;away=rail;width=length;side=x;up=normal;back=z;depth=d;skew=Vector3.Dot(rail,x);
    }

    private Vector3 World(Vector3 local) => origin+side*local.x+up*local.y+back*local.z;
    private Vector3 At(float white,float t) => origin+across*(white/count)+away*t;
    private int First(int section) => section*count/sections;
    private int Last(int section) => (section+1)*count/sections-1;
    private int Section(int white) => ((white+1)*sections-1)/count;
    private Vector3 Center(int section) => At((First(section)+Last(section)+1)*.5f,.47f);
    public int[] GetFailedNotes() => (int[])failedNotes.Clone();

    // Metres are signed along physical treble or rearward directions. A near-zero
    // agreed measurement is a control for the correction solver. Unread edges are absent.
    public PianoOpticalCorrection.Measurement[] GetOpticalMeasurements()
    {
        var result=new List<PianoOpticalCorrection.Measurement>();
        foreach(var e in edges)
        {
            if(e.MetricViews<2)continue;
            PianoOpticalCorrection.Feature feature;
            switch(e.Shape)
            {
                case Shape.Gap: feature=e.RearGap?PianoOpticalCorrection.Feature.RearGap:PianoOpticalCorrection.Feature.FrontGap;break;
                case Shape.Lip: feature=PianoOpticalCorrection.Feature.Lip;break;
                case Shape.LeftEnd: feature=PianoOpticalCorrection.Feature.LeftEnd;break;
                case Shape.RightEnd: feature=PianoOpticalCorrection.Feature.RightEnd;break;
                case Shape.BlackLow: feature=PianoOpticalCorrection.Feature.BlackLow;break;
                case Shape.BlackHigh: feature=PianoOpticalCorrection.Feature.BlackHigh;break;
                default: feature=PianoOpticalCorrection.Feature.BlackNose;break;
            }
            int slot=e.Shape==Shape.RightEnd?count:e.Last;
            float depth01=Mathf.Clamp01(Vector3.Dot(e.Mid-origin,back)/depth);
            result.Add(new PianoOpticalCorrection.Measurement(feature,slot,depth01,e.Metres,e.MetricViews,e.Verdict<0));
        }
        return result.ToArray();
    }

    // Convert the latest camera pose into a direction for the first independent
    // check. A guide pose has no pixels and never enters training or observation history.
    public void GuideFrom(PianoCameraView view,int preferredWhite=-1)
    {
        preferredBand=preferredWhite>=0 && preferredWhite<count ? Section(preferredWhite) : -1;
        UpdateView(view);
        Status=Summarize(view,false,false);
    }

    public void DeferSection(int whiteIndex)
    {
        if(whiteIndex<0 || whiteIndex>=count)return;
        int section=Section(whiteIndex);
        deferred[section]=true;
        foreach(var e in edges)
            if(Section(e.First)<=section && Section(e.Last)>=section)e.Repair=false;
        Status=Summarize(default,false,false);
    }

    private List<Edge> Freeze(PianoSegmenter.Result map)
    {
        if(map==null || map.Keys==null || map.Keys.Length==0)throw new ArgumentException("Missing displayed keys.");
        var list=new List<Edge>(map.Keys.Length*3);
        var wk=new PianoKeySurface[count];var wm=new int[count];var topSize=new int[count];int w=0;
        var blackSlots=new bool[count+1];PianoSegmenter.Result fallback=null;
        for(int i=0;i<map.Keys.Length;i++)
        {
            var key=map.Keys[i];var rendered=key;var shape=PianoKeySurface.Build(rendered,width,depth,skew);
            if(shape==null)
            {
                if(fallback==null)fallback=PianoSegmenter.Layout(count,map.Keys[0].Midi);
                rendered=fallback.Keys[i];shape=PianoKeySurface.Build(rendered,width,depth,skew);
            }
            if(shape==null)throw new ArgumentException("Invalid displayed key surface.");
            var v=shape.Vertices;
            if(!key.IsBlack)
            {
                if(w==count)throw new ArgumentException("White-key count mismatch.");
                wk[w]=shape;wm[w]=key.Midi;topSize[w]=rendered.Polygon.Length;w++;continue;
            }
            if(w==0 || w==count)throw new ArgumentException("Unpaired black key.");
            blackSlots[w]=true;
            // Each black side contains a bevel quad then a sidewall quad. The second
            // quad supplies the actual foot; which contour is outermost depends on the eye.
            void Black(Shape kind,int i0,int i1,int iBase0,int iBase1)
            {
                list.Add(new Edge{Shape=kind,First=w-1,Last=w,LowMidi=key.Midi,HighMidi=key.Midi,
                    A=World(v[i0]),B=World(v[i1]),BaseA=World(v[iBase0]),BaseB=World(v[iBase1])});
            }
            Black(Shape.BlackLow,0,3,11,35);Black(Shape.BlackHigh,1,2,10,18);
            Black(Shape.BlackNose,0,1,11,10);
        }
        if(w!=count)throw new ArgumentException("White-key count mismatch.");
        void Add(Shape kind,int low,int high,Vector3 a,Vector3 b,bool rearGap=false)
        {
            list.Add(new Edge{Shape=kind,RearGap=rearGap,First=low,Last=high,LowMidi=wm[low],HighMidi=wm[high],A=World(a),B=World(b)});
        }
        for(int i=0;i<count;i++)
        {
            var v=wk[i].Vertices;Add(Shape.Lip,i,i,v[0],v[1]);
            if(i==0)Add(Shape.LeftEnd,0,0,v[0],v[topSize[0]-1]);
            if(i==count-1)Add(Shape.RightEnd,i,i,v[1],v[2]);
            if(i==0)continue;
            var previous=wk[i-1].Vertices;
            // Use the exact high contour of the displayed lower white key, including
            // its measured front skew. Sample below the first black-key notch.
            Vector3 a=previous[1],b=previous[2];
            float use=Mathf.Min(.95f,.28f*depth/Mathf.Max(.001f,b.z-a.z));
            Add(Shape.Gap,i-1,i,a,Vector3.Lerp(a,b,use));
            if(!blackSlots[i] && b.z-a.z>.65f*depth)
                Add(Shape.Gap,i-1,i,Vector3.Lerp(a,b,.45f),Vector3.Lerp(a,b,.90f),true);
        }
        return list;
    }

    // Exclude a training camera anywhere its sensor could have seen this physical range.
    // Conservative pose compression never evicts historical examples.
    public void RememberTraining(PianoCameraView view)
    {
        hasTraining=true;
        for(int b=0;b<sections;b++)
        {
            if(!VisibleSection(view,b))continue;
            AddPose(training[b],view.Origin);
        }
        bool changed=false;
        foreach(var e in edges)
        {
            if(e.Votes.Count==0 || (!VisibleSection(view,Section(e.First)) && !VisibleSection(view,Section(e.Last))))continue;
            changed|=ExcludeVotes(e,view.Origin);
        }
        if(changed)Status=Summarize(default,false,false);
    }

    public void RememberTraining(PianoCameraView view,KeyNetLayout.Result detection) => RememberTraining(view);

    private static void AddPose(List<Vector3> poses,Vector3 origin)
    {
        foreach(var p in poses)if((p-origin).sqrMagnitude<.018f*.018f)return;
        poses.Add(origin);
    }

    // A played-key repair changes only the named geometry. Keep neighbouring
    // unchanged features eligible even if they were visible in this camera.
    public void RememberTraining(PianoCameraView view,int lowMidi,int highMidi)
    {
        hasTraining=true;
        bool changed=false;
        foreach(var e in edges)
        {
            if(!Touches(e,lowMidi,highMidi))continue;
            AddPose(e.Excluded,view.Origin);
            changed|=ExcludeVotes(e,view.Origin);
        }
        if(changed)Status=Summarize(default,false,false);
    }

    private static bool ExcludeVotes(Edge e,Vector3 origin)
    {
        int removed=e.Votes.RemoveAll(v=>!Separate(v.Origin,origin,e.Mid));
        if(removed==0)return false;
        Verdict(e);
        return true;
    }

    private static bool Touches(Edge e,int low,int high) =>
        (e.LowMidi>=low&&e.LowMidi<=high)||(e.HighMidi>=low&&e.HighMidi<=high);

    private bool VisibleSection(PianoCameraView view,int b)
    {
        for(int w=First(b);w<=Last(b);w++)
            if(view.Contains(view.Project(At(w+.5f,.18f))) || view.Contains(view.Project(At(w+.5f,.72f))))return true;
        return false;
    }

    private static bool Separate(Vector3 a,Vector3 b,Vector3 anchor)
    {
        // Exceeds a stationary Quest stereo baseline. Both translation and angle must
        // clear their threshold, even after allowing 18 mm training-pose compression.
        return (a-b).sqrMagnitude>=.13f*.13f &&
            Vector3.Dot((a-anchor).normalized,(b-anchor).normalized)<.989f;
    }

    private bool HeldOut(Vector3 position,int section)
    {
        if(!hasTraining)return false;
        Vector3 center=Center(section);
        foreach(var p in training[section])if(!Separate(p,position,center))return false;
        return true;
    }

    private void UpdateView(PianoCameraView view)
    {
        for(int b=0;b<sections;b++)
        {
            visible[b]=view.Width>0 && VisibleSection(view,b);
            novel[b]=visible[b] && HeldOut(view.Origin,b);
        }
    }

    private static bool FreshForEdge(Edge edge,Vector3 position)
    {
        foreach(var p in edge.Excluded)if(!Separate(p,position,edge.Mid))return false;
        foreach(var v in edge.Votes)if(!Separate(v.Origin,position,edge.Mid))return false;
        return true;
    }

    public void InvalidateNotes(int lowMidi,int highMidi,PianoSegmenter.Result updatedMap) =>
        ReplaceGeometry(updatedMap,lowMidi,highMidi,false);

    public int InvalidateChanged(PianoSegmenter.Result updatedMap) => ReplaceGeometry(updatedMap,1,0,true);

    public int InvalidateChanged(PianoSweep.Placement updatedPlacement,PianoSegmenter.Result updatedMap)
    {
        if(updatedPlacement==null || updatedPlacement.Corners==null || updatedPlacement.Corners.Length!=4 ||
            updatedPlacement.WhiteCount!=count || updatedPlacement.Lowest!=updatedMap?.Keys?[0].Midi)
            throw new ArgumentException("A correction must preserve the keyboard layout.");
        var oldCorners=new[]{origin,origin+across,origin+across+away,origin+away};
        SetPlane(updatedPlacement.Corners);
        try{return InvalidateChanged(updatedMap);}
        catch{SetPlane(oldCorners);throw;}
    }

    private int ReplaceGeometry(PianoSegmenter.Result updatedMap,int lowMidi,int highMidi,bool optical)
    {
        var next=Freeze(updatedMap);
        if(next.Count!=edges.Count)throw new ArgumentException("Keyboard topology changed during a local repair.");
        var correctionViews=new List<Vector3>();
        for(int i=0;i<edges.Count;i++)
        {
            var a=edges[i];var b=next[i];
            if(a.Shape!=b.Shape || a.RearGap!=b.RearGap || a.LowMidi!=b.LowMidi || a.HighMidi!=b.HighMidi)
                throw new ArgumentException("Keyboard register changed during a local repair.");
            // A rail or interpolated neighbour may be changed using another edge's rays.
            if(optical && a.MetricViews>=2)foreach(var vote in a.Votes)AddPose(correctionViews,vote.Origin);
        }
        int movedEdges=0;
        for(int i=0;i<edges.Count;i++)
        {
            var a=edges[i];var b=next[i];
            bool affected=Touches(a,lowMidi,highMidi);
            bool moved=(a.A-b.A).sqrMagnitude>1e-10f || (a.B-b.B).sqrMagnitude>1e-10f ||
                (a.BaseA-b.BaseA).sqrMagnitude>1e-10f || (a.BaseB-b.BaseB).sqrMagnitude>1e-10f;
            if(moved)movedEdges++;
            if(!affected&&!moved)next[i]=a;
            else
            {
                // A previous validation exposure may have informed the correction. Its
                // rays cannot certify that change; preserve other sections' held-out votes.
                b.Repair=true;
                b.Excluded.AddRange(a.Excluded);
                foreach(var v in a.Votes)AddPose(b.Excluded,v.Origin);
                foreach(var position in correctionViews)AddPose(b.Excluded,position);
                for(int section=Section(a.First);section<=Section(a.Last);section++)deferred[section]=false;
            }
        }
        edges=next;Status=Summarize(default,false,false);
        return movedEdges;
    }

    private void ReadContext(PianoCameraView view,KeyNetLayout.Result d)
    {
        Array.Clear(context,0,context.Length);
        var board=new KeyNetKeyMap.Board{Origin=origin,Across=across,Depth=away,Normal=up};
        void Mark(Vector2 p,float score)
        {
            if(score<.34f || !view.Contains(p) || !board.TryPoint(view,p,0,out var uv) ||
                uv.y<-.17f || uv.y>.17f)return;
            int s=Mathf.RoundToInt(uv.x*count);
            if(s>=0 && s<=count && Mathf.Abs(uv.x*count-s)<.47f)context[s]=true;
        }
        if(d.FrontGaps!=null)for(int i=0;i<Math.Min(256,d.FrontGaps.Length);i++)
            Mark(d.FrontGaps[i],d.FrontGapScores!=null&&i<d.FrontGapScores.Length?d.FrontGapScores[i]:1);
        if(d.PeakCorners!=null && d.PeakCorners.Length==4)
            for(int i=0;i<2;i++)Mark(d.PeakCorners[i],d.PeakCorners[i].z);
    }

    public Report Observe(PianoCameraFrame frame,KeyNetLayout.Result detection,bool playedMotion=false)
    {
        if(playedMotion || frame==null || frame.Pixels==null || frame.Width<12 || frame.Height<12 ||
           frame.Pixels.LongLength!=(long)frame.Width*frame.Height)return Status;
        var view=frame.View;
        UpdateView(view);Array.Clear(queried,0,queried.Length);
        bool contextOK=detection!=null && detection.Presence>=.60f &&
            !(detection.Fresh&&detection.Whole&&(detection.WhiteKeys!=count ||
              (detection.LowestPitchClass>=0 && detection.LowestPitchClass!=phase)));
        int blockedAngles=0,unread=0;
        if(contextOK)ReadContext(view,detection);
        if(contextOK)foreach(var edge in edges)
        {
            int b=Section(edge.First),r=Section(edge.Last);
            if((deferred[b]&&deferred[r]) || !novel[b] || !novel[r] || (edge.Verdict!=0 && edge.MetricViews>=2) || !view.Contains(view.Project(edge.Mid)))continue;
            int landmarks=0;
            for(int j=Math.Max(0,edge.First-2);j<=Math.Min(count,edge.Last+3);j++)if(context[j])landmarks++;
            if(landmarks<2)continue;
            // A validation verdict also needs independent test poses. Reprocessing the
            // same exposure or changing lenses cannot turn a single reading into two.
            if(!FreshForEdge(edge,view.Origin)){blockedAngles++;continue;}
            if(!ReadEdge(frame,edge,out var v)){unread++;continue;}
            queried[b]=queried[r]=true;
            if(edge.Votes.Count==6)edge.Votes.RemoveAt(0);
            edge.Votes.Add(v);
            Verdict(edge);
        }
        if(contextOK)for(int b=0;b<sections;b++)
        {
            if(!novel[b] || observed[b].Count>=6)continue;
            bool distinct=true;foreach(var p in observed[b])if(!Separate(p,view.Origin,Center(b))){distinct=false;break;}
            if(distinct)observed[b].Add(view.Origin);
        }
        bool anyFresh=Array.Exists(novel,v=>v),anyVisible=Array.Exists(visible,v=>v),read=Array.Exists(queried,v=>v);
        if(preferredBand>=0 && queried[preferredBand])preferredBand=-1;
        bool angle=(anyVisible&&!anyFresh)||(blockedAngles>0&&!read&&blockedAngles>=unread);
        return Status=Summarize(view,angle,anyFresh&&!read&&!angle);
    }

    private static void Verdict(Edge edge)
    {
        int good=0,negative=0,positive=0;float sumNeg=0,sumPos=0;
        foreach(var v in edge.Votes)
        {
            if(v.Sign==0)good++;
            else if(v.Sign<0){negative++;sumNeg+=v.Pixels;}
            else{positive++;sumPos+=v.Pixels;}
        }
        edge.Verdict=0;edge.Error=0;edge.MetricViews=0;edge.Metres=0;
        if(negative>=2 || positive>=2){edge.Verdict=-1;edge.Error=negative>=2?sumNeg/negative:sumPos/positive;}
        else if(good>=2)edge.Verdict=1;
        if(edge.Verdict==0)return;
        // A same-sided pixel error can have a different physical magnitude in two
        // views, for example when an occluder crosses the key. Only prescribe a move
        // when a majority of independent votes also agree in board metric space.
        int sign=edge.Verdict>0?0:negative>=2?-1:1;
        foreach(var center in edge.Votes)
        {
            if(center.Sign!=sign || !center.MetricReliable)continue;
            int members=0;float sum=0;
            foreach(var other in edge.Votes)
            {
                float tolerance=.0012f+.18f*Mathf.Min(Mathf.Abs(other.Metres),Mathf.Abs(center.Metres));
                if(other.MetricReliable && other.Sign==sign && Mathf.Abs(other.Metres-center.Metres)<=tolerance)
                {sum+=other.Metres;members++;}
            }
            if(members>=2 && members*2>edge.Votes.Count && members>edge.MetricViews)
            {edge.MetricViews=members;edge.Metres=sum/members;}
        }
    }

    private bool ReadEdge(PianoCameraFrame f,Edge e,out Vote vote)
    {
        vote=default;int n=0,first=5,last=-1;
        for(int i=0;i<5;i++)
        {
            float t=.13f+i*.185f;Vector3 world=Vector3.Lerp(e.A,e.B,t);
            Vector2 p=f.Project(world),line=f.Project(e.B)-f.Project(e.A);
            if(!f.View.Contains(p) || line.sqrMagnitude<20)continue;
            Vector2 normal=new Vector2(line.y,-line.x).normalized;
            Vector3 bright=e.Shape==Shape.Lip?back:e.Shape==Shape.BlackNose?-back:
                e.Shape==Shape.BlackLow || e.Shape==Shape.RightEnd?-side:side;
            if(Vector2.Dot(normal,f.Project(world+bright*.012f)-p)<0)normal=-normal;
            if(e.Raised)
            {
                var foot=Vector3.Lerp(e.BaseA,e.BaseB,t);var basePixel=f.Project(foot);
                if(!f.View.Contains(basePixel))continue;
                if(Vector2.Dot(basePixel-p,normal)>0){p=basePixel;world=foot;}
            }
            Vector2 localPitch=f.Project(world+across/count)-p;
            bool longitudinal=e.Shape==Shape.Lip || e.Shape==Shape.BlackNose;
            Vector3 axis=longitudinal?back:side;
            float pitch=longitudinal?localPitch.magnitude:Mathf.Abs(Vector2.Dot(localPitch,normal));
            if(!(pitch>=11))continue;
            // Project a positive physical displacement at the visible shoulder or foot.
            // A small normal component makes metric recovery unstable at grazing angles.
            const float probe=.004f;
            var gradient=(f.Project(world+axis*probe)-f.Project(world-axis*probe))/(2*probe);
            float sensitivity=Vector2.Dot(gradient,normal),physicalPitch=width/count;
            if(!(Mathf.Abs(sensitivity)*physicalPitch>=Mathf.Max(6,.28f*pitch)) ||
                Mathf.Abs(sensitivity)<.4f*gradient.magnitude)continue;
            if(!Pick(f,p,normal,pitch,e.Shape==Shape.Gap,out float offset))continue;
            // Invert the pinhole projection along this single world axis, including
            // the change in camera depth from the displacement.
            float eyeDepth=Vector3.Dot(world-f.Origin,f.View.Forward);
            float change=Vector3.Dot(axis,f.View.Forward)/eyeDepth;
            float derivative=sensitivity*(1-probe*probe*change*change);
            float delta=offset/(derivative-offset*change);
            if(!(Mathf.Abs(delta)<=.47f*physicalPitch))continue;
            metres[n]=delta;shifts[n]=offset;scales[n++]=pitch;first=Math.Min(first,i);last=i;
        }
        if(n<3 || last-first<3)return false;
        Array.Sort(shifts,0,n);Array.Sort(scales,0,n);float px=shifts[n/2],scale=scales[n/2];
        if(shifts[n-1]-shifts[0]>Mathf.Max(2.8f,scale*.095f))return false;
        Array.Sort(metres,0,n);float metric=metres[n/2];
        bool metricReliable=metres[n-1]-metres[0]<=.00145f+.19f*Mathf.Abs(metric);
        float relative=Mathf.Abs(px)/scale;int sign;
        if(relative>=.115f && Mathf.Abs(px)>=2.5f)sign=metric>0?1:-1;
        else if(relative<=.067f || Mathf.Abs(px)<=1.35f)sign=0;
        else return false;
        vote=new Vote{Origin=f.Origin,Metres=metric,MetricReliable=metricReliable,Pixels=Mathf.Abs(px),Sign=sign};return true;
    }

    private bool Pick(PianoCameraFrame f,Vector2 predicted,Vector2 normal,float pitch,bool gap,out float offset)
    {
        offset=0;int steps=Math.Min(42,(int)(Mathf.Min(21,pitch*.37f)*2));float flank=Mathf.Clamp(.082f*pitch,1.65f,3.8f);
        if(steps<6 || !f.View.Contains(predicted-normal*(steps*.5f+flank+2)) ||
           !f.View.Contains(predicted+normal*(steps*.5f+flank+2)))return false;
        float best=0;int strongest=steps;
        for(int i=-steps;i<=steps;i++)
        {
            Vector2 p=predicted+normal*(i*.5f);
            float low=Luma(f,p-normal*flank),high=Luma(f,p+normal*flank),mid=Luma(f,p);
            float strength;
            if(gap)strength=Mathf.Min(low,high)>46 ? Mathf.Min(low,high)-mid : 0;
            else
            {
                float slope=Luma(f,p+normal*.7f)-Luma(f,p-normal*.7f);
                strength=high>=46 ? .45f*(high-low)+.7f*Mathf.Max(0,slope) : 0;
            }
            response[i+steps]=strength;
            if(strength>best){best=strength;strongest=i+steps;}
        }
        if(best<(gap?8:17) || strongest==0 || strongest==steps*2)return false;
        float alternate=0;
        for(int i=0;i<=steps*2;i++)if(Math.Abs(i-strongest)*.5f>flank*1.8f)alternate=Mathf.Max(alternate,response[i]);
        if(alternate>best*.82f)return false;
        offset=(strongest-steps)*.5f;return true;
    }

    private static float Luma(PianoCameraFrame f,Vector2 p)
    {
        int x=(int)p.x,y=(int)p.y;
        if(x<0||y<0||x>=f.Width-1||y>=f.Height-1)return 0;
        int i=y*f.Width+x;float dx=p.x-x,dy=p.y-y;
        var q=f.Pixels;
        return Mathf.Lerp(Mathf.Lerp(Y(q[i]),Y(q[i+1]),dx),Mathf.Lerp(Y(q[i+f.Width]),Y(q[i+f.Width+1]),dx),dy);
    }
    private static float Y(Color32 c) => (54*c.r+183*c.g+19*c.b)/256f;

    private Report Summarize(PianoCameraView view,bool angle,bool unclear)
    {
        Array.Clear(repairBands,0,repairBands.Length);
        for(int w=0;w<count;w++){resolved[w]=true;failed[w]=false;}
        int checks=0,low=-1,high=-1;float worst=0;
        var notes=new SortedSet<int>();
        foreach(var e in edges)
        {
            if(e.Verdict==0)
            {
                resolved[e.First]=resolved[e.Last]=false;
                if(e.Repair)for(int b=Section(e.First);b<=Section(e.Last);b++)if(!deferred[b])repairBands[b]=true;
                continue;
            }
            checks++;
            if(e.Verdict>0)continue;
            failed[e.First]=failed[e.Last]=true;
            notes.Add(e.LowMidi);notes.Add(e.HighMidi);
            if(e.Error>worst){worst=e.Error;low=e.LowMidi;high=e.HighMidi;}
        }
        failedNotes=new int[notes.Count];notes.CopyTo(failedNotes);
        int done=0,pass=0,bad=0,checkedWhites=0,target=-1;float best=float.NegativeInfinity;
        for(int b=0;b<sections;b++)
        {
            bool all=true,hasFailure=false;
            for(int w=First(b);w<=Last(b);w++){all&=resolved[w];hasFailure|=failed[w];if(resolved[w])checkedWhites++;}
            if(hasFailure)bad++;
            if(all){done++;if(!hasFailure)pass++;continue;}
            if(deferred[b])continue;
            float score=.25f*(view.Width>0?Vector3.Dot(view.Forward,(Center(b)-view.Origin).normalized):0)
                -.28f*observed[b].Count;
            if(view.Width>0 && visible[b])score+=.08f;
            if(b==stickyBand)score+=3f;
            if(b==preferredBand)score+=5f;
            if(repairBands[b])score+=10f;
            if(score>best){best=score;target=b;}
        }
        stickyBand=target;
        int targetChecked=0,targetTotal=0;
        if(target>=0)foreach(var edge in edges)
        {
            if(Section(edge.First)>target || Section(edge.Last)<target)continue;
            targetTotal++;
            if(edge.Verdict!=0)targetChecked++;
        }
        Vector3 move=Vector3.zero;
        bool inView=target>=0 && view.Width>0 && visible[target] && view.Contains(view.Project(Center(target)));
        bool noSuggestedAngle=false;
        if(inView && hasTraining)
        {
            bool needs=angle || !novel[target],canRead=false;
            if(novel[target])foreach(var e in edges)
            {
                int first=Section(e.First),last=Section(e.Last);
                if(e.Verdict!=0 || first>target || last<target || !view.Contains(view.Project(e.Mid)))continue;
                if(novel[first] && novel[last] && FreshForEdge(e,view.Origin))canRead=true;
                else needs=true;
            }
            if(needs || unclear)move=Suggest(view,target);
            noSuggestedAngle=needs && !canRead && move.sqrMagnitude==0;
            angle=needs;
        }
        else angle=false;
        return new Report(sections,done,pass,bad,checkedWhites,count,checks,edges.Count,
            target<0?-1:First(target),target<0?-1:Last(target),target<0?Vector3.zero:Center(target),low,high,worst,angle,unclear,move,
            Array.Exists(repairBands,p=>p),inView,noSuggestedAngle,targetChecked,targetTotal);
    }

    private Vector3 Suggest(PianoCameraView view,int band)
    {
        Vector3 center=Center(band),best=Vector3.zero;float bestScore=float.NegativeInfinity;
        for(int step=0;step<4;step++)
        for(int dir=0;dir<7;dir++)
        {
            Vector3 axis=dir==0?-side:dir==1?side:dir==2?up:dir==3?-back:
                dir==4?(-side+.55f*up).normalized:dir==5?(side+.55f*up).normalized:(up-.60f*back).normalized;
            Vector3 move=axis*(.15f+.055f*step),at=view.Origin+move;
            float height=Vector3.Dot(at-center,up);
            if(height<.12f || height>1.45f || Vector3.Dot(at-center,back)>.04f)continue;
            if(!HeldOut(at,band))continue;
            bool lowerEligible=band==0 || HeldOut(at,band-1);
            bool upperEligible=band==sections-1 || HeldOut(at,band+1);
            int available=0,required=0;
            foreach(var e in edges)
            {
                int first=Section(e.First),last=Section(e.Last);
                if(e.Verdict!=0 || first>band || last<band)continue;
                required++;
                if((first==band || lowerEligible) && (last==band || upperEligible) && FreshForEdge(e,at))available++;
            }
            if(available==0)continue;
            float score=available/(float)required-.33f*move.magnitude-.08f*Mathf.Abs(Vector3.Dot((at-center).normalized,side))-
                (dir==3?.045f:dir>=4?.025f:0);
            if(score>bestScore){bestScore=score;best=move;}
        }
        return best;
    }
}
