using System;
using UnityEngine;

// Worker-owned guidance for a fixed, numbered physical keyboard. The renderer receives
// only a value snapshot. A white key's coverage includes its adjacent black-key surfaces.
public sealed class PianoScanCoverage
{
    public enum Action { Look, MoveLow, MoveHigh, MoveUp, Hold, Complete, FinishedPass, UnresolvedAlignment }
    internal enum Landmark { FrontGap, RearGap, Base, Top, Rear, Count }

    public readonly struct Snapshot
    {
        public readonly int FirstWhite, LastWhite, SeenWhites, CoveredWhites, TotalWhites;
        public readonly Vector3 TargetCenter, MoveDirection;
        public readonly Action Advice;
        public readonly bool CheckingAlignment;
        public readonly int ResidualRegions, WorstFirstWhite, WorstLastWhite;
        public readonly float WorstResidualPixels;
        public bool HasTarget => TotalWhites > 0 && FirstWhite >= 0;

        internal Snapshot(int first,int last,int seen,int covered,int total,Vector3 center,Vector3 direction,Action advice,
            bool checkingAlignment,int residualRegions,int worstFirst,int worstLast,float worstPixels)
        {
            FirstWhite=first; LastWhite=last; SeenWhites=seen; CoveredWhites=covered; TotalWhites=total;
            TargetCenter=center; MoveDirection=direction; Advice=advice;
            CheckingAlignment=checkingAlignment; ResidualRegions=residualRegions; WorstFirstWhite=worstFirst;
            WorstLastWhite=worstLast; WorstResidualPixels=worstPixels;
        }
    }

    private struct Evidence
    {
        public float Quality;
        public int Origins;
    }

    // A pass records what the player has already tried, independently of what we can
    // prove about individual key surfaces. New camera data still reaches the estimator.
    private sealed class Region
    {
        public readonly Vector3[] UsefulOrigins=new Vector3[3];
        public int Views, Attempts, NoProgress, Exposures;
        public double VisibleSeconds;
        public float StartDeficit;
        public bool Retired;
        public bool EdgeMismatch, EdgeReviewClosed, EdgeCheckedOnMap;
        public float EdgePitch, EdgePixels;
        public int EdgeVisits;
    }

    private readonly KeyNetKeyMap.Board board;
    private readonly Vector3 across;
    private readonly int count, bands;
    private readonly int[] black;
    private readonly Evidence[,] evidence;
    private readonly Vector3[,,] origins;
    private readonly long[] sighting;
    private readonly bool[] exposureSightings;
    private readonly float[] keyQuality, deficit;
    private readonly Region[] regions;
    private int target=-1;
    private int edgeTarget=-1, edgeVisitCount, edgeFrames, residualRegions, worstBand=-1;
    private float startEdgePitch;
    private double edgeLastFrame, edgeFramedSeconds;
    private Vector3 edgeStartOrigin;
    private bool edgeMoved, alignmentPassClosed;
    private double lastFramed=double.NaN, holdUntil;
    private Vector3 startPose;
    private Action lastMove=Action.Look;

    internal PianoScanCoverage(KeyNetKeyMap.Board board,int[] black,int capacity)
    {
        this.board=board;
        this.black=black;
        count=black.Length-1;
        across=board.Across.normalized;
        bands=Math.Max(1,(count+5)/6);
        keyQuality=new float[count];
        evidence=new Evidence[(int)Landmark.Count,count+1];
        origins=new Vector3[(int)Landmark.Count,count+1,capacity];
        sighting=new long[count+1];
        exposureSightings=new bool[count+1];
        deficit=new float[bands];
        regions=new Region[bands];
        for(int b=0;b<bands;b++)regions[b]=new Region();
    }

    internal int ContourBandCount => bands;
    internal void GetContourBand(int band,out int firstWhite,out int lastWhite)
    { firstWhite=First(band);lastWhite=Last(band); }

    // Each report describes the same whole band on the currently displayed geometry.
    // Slots outside the supplied band, missing contours, and single-view successes cannot clear a defect.
    internal void ReportContourResidual(int firstWhite,int lastWhite,float residualPitch,float residualPixels,
        int independentViews,int comparedEdges)
    {
        if(independentViews<2 || comparedEdges<2 || !(residualPitch>=0) || !(residualPixels>=0) ||
           float.IsInfinity(residualPitch) || float.IsInfinity(residualPixels))return;
        for(int b=0;b<bands;b++)
        {
            if(firstWhite!=First(b) || lastWhite!=Last(b))continue;
            Region r=regions[b];
            r.EdgePitch=residualPitch;r.EdgePixels=residualPixels;r.EdgeCheckedOnMap=true;
            if(residualPitch>=.12f && residualPixels>=2.5f)r.EdgeMismatch=true;
            else if(residualPitch<=.065f || residualPixels<=1.5f)
            {
                if(r.EdgeMismatch && r.EdgeVisits>0)r.EdgeReviewClosed=true;
                r.EdgeMismatch=false;
            }
            return;
        }
    }

    internal void BeginExposure() => Array.Clear(exposureSightings,0,exposureSightings.Length);

    internal void Sighted(int slot,DateTime time)
    {
        sighting[slot]=time.Ticks;
        exposureSightings[slot]=true;
    }

    internal void RecordUsefulViews(PianoCameraView view)
    {
        for(int band=0;band<bands;band++)
        {
            if(regions[band].Retired)continue;
            int first=First(band),last=Last(band);
            int low=Math.Max(1,first),high=Math.Min(count-1,last+1),hits=0;
            int left=high,right=low;
            for(int slot=low;slot<=high;slot++)
                if(exposureSightings[slot]){hits++;left=Math.Min(left,slot);right=Math.Max(right,slot);}
            // One visible seam beside an occluded section does not constitute a visit
            // to that section. Require landmarks spread through the actual key range.
            if(hits<Math.Min(3,high-low+1)||2*(right-left)<high-low||
               !Framed(view,first,last))continue;
            AddOrigin(band,view.Origin);
        }
    }

    private void AddOrigin(int band,Vector3 origin)
    {
        Region r=regions[band];
        if(r.Views==r.UsefulOrigins.Length)return;
        Vector3 center=At((First(band)+Last(band)+1)*.5f);
        Vector3 direction=(origin-center).normalized;
        for(int i=0;i<r.Views;i++)
        {
            Vector3 previous=r.UsefulOrigins[i];
            if((origin-previous).sqrMagnitude<.11f*.11f ||
               Vector3.Dot(direction,(previous-center).normalized)>.993f)return;
        }
        r.UsefulOrigins[r.Views++]=origin;
        if(r.Views==r.UsefulOrigins.Length)r.Retired=true;
    }

    internal void ContinuePass(PianoScanCoverage previous)
    {
        if(previous.count!=count || Vector3.Distance(previous.board.Origin,board.Origin)>.08f ||
           Vector3.Distance(previous.board.Across,board.Across)>.04f ||
           Vector3.Distance(previous.board.Depth,board.Depth)>.025f)return;
        for(int b=0;b<bands;b++)
        {
            Region old=previous.regions[b], r=regions[b];
            for(int i=0;i<old.Views;i++)AddOrigin(b,old.UsefulOrigins[i]);
            r.Retired|=old.Retired;
            r.Attempts=old.Attempts;r.NoProgress=old.NoProgress;r.Exposures=old.Exposures;
            r.VisibleSeconds=old.VisibleSeconds;r.StartDeficit=old.StartDeficit;
            // Keep the last independently measured status. A small registration update is
            // not evidence of a fix; test the rebuilt map before asking for another look.
            r.EdgeMismatch=old.EdgeMismatch;r.EdgePitch=old.EdgePitch;r.EdgePixels=old.EdgePixels;
            r.EdgeVisits=old.EdgeVisits;r.EdgeReviewClosed=old.EdgeReviewClosed;
        }
        edgeVisitCount=previous.edgeVisitCount;alignmentPassClosed=previous.alignmentPassClosed;
        edgeTarget=previous.edgeTarget;edgeLastFrame=previous.edgeLastFrame;
        edgeFrames=previous.edgeFrames;edgeFramedSeconds=previous.edgeFramedSeconds;
        edgeStartOrigin=previous.edgeStartOrigin;startEdgePitch=previous.startEdgePitch;edgeMoved=previous.edgeMoved;
        target=previous.target; lastFramed=previous.lastFramed;
        holdUntil=previous.holdUntil;startPose=previous.startPose;lastMove=previous.lastMove;
    }

    internal void SetInlierOrigin(Landmark feature,int slot,int index,Vector3 camera)
        => origins[(int)feature,slot,index]=camera;

    internal void Measured(Landmark feature,int slot,float quality,int inliers)
    {
        evidence[(int)feature,slot]=new Evidence{Quality=quality,Origins=inliers};
    }

    private float Q(Landmark feature,int slot) => evidence[(int)feature,slot].Quality;

    private float Boundary(int slot,out bool seen)
    {
        // The outer board limits were already established by placement. For an end key,
        // require its interior boundary to meet the same standard as the other keys.
        if(slot==0||slot==count){seen=false;return 1;}
        float seam=Q(Landmark.FrontGap,slot), surface;
        if(black[slot]<0)
        {
            surface=Q(Landmark.RearGap,slot);
            seen=seam>0||surface>0;
        }
        else
        {
            float foot=Q(Landmark.Base,slot), raised=Mathf.Max(Q(Landmark.Top,slot),Q(Landmark.Rear,slot));
            seen=seam>0||foot>0||raised>0;
            // Both a bottom pair and an elevated pair must agree across views. Weighted
            // partial credit lets a new view improve priority without certifying the key.
            surface=(foot+raised)*.5f;
        }
        return (seam+surface)*.5f;
    }

    private int First(int band) => band*count/bands;
    private int Last(int band) => (band+1)*count/bands-1;
    private Vector3 At(float white) => board.Origin+board.Across*(white/count)+board.Depth*.53f;

    private bool Framed(PianoCameraView view,int first,int last) =>
        InFrame(view,At(first+.45f))&&InFrame(view,At(last+.55f));

    private bool LookingAtTarget(PianoCameraView view,int first,int last)
    {
        if(!Framed(view,first,last))return false;
        Vector2 p=view.Project(At((first+last+1)*.5f));
        return p.x>=.16f*view.Width && p.x<=.84f*view.Width && p.y>=.15f*view.Height && p.y<=.85f*view.Height;
    }

    private void TargetBounds(int band,out int first,out int last)
    {
        first=First(band);last=Last(band);
        while(first<last&&keyQuality[first]>=.999f)first++;
        while(last>first&&keyQuality[last]>=.999f)last--;
    }

    private bool CountPrompt(PianoCameraView view,double now,bool active)
    {
        if(!active || target<0 || regions[target].Retired){lastFramed=double.NaN;return false;}
        TargetBounds(target,out int first,out int last);
        if(!LookingAtTarget(view,first,last)){lastFramed=double.NaN;return false;}
        Region r=regions[target];
        if(r.Exposures==0)r.StartDeficit=deficit[target];
        if(now<=lastFramed)return false;
        // Time off camera (including camera sleep) conveys no evidence of an attempt.
        // Cap each consecutive exposure interval so a long gap cannot spend the budget.
        double gap=now-lastFramed;
        if(gap>0 && gap<=1.5)r.VisibleSeconds+=Math.Min(gap,.65);
        lastFramed=now;
        r.Exposures++;
        if(r.VisibleSeconds<1.6 || r.Exposures<4)return false;
        r.Attempts++;
        if(deficit[target]>=r.StartDeficit-.035f)r.NoProgress++;
        if(r.NoProgress>=2 || r.Attempts>=3)r.Retired=true;
        r.Exposures=0;r.VisibleSeconds=0;
        return true;
    }

    internal Snapshot Select(PianoCameraView view,bool guideActive)
    {
        int seen=0,covered=0;
        float left=Boundary(0,out bool leftSeen);
        for(int k=0;k<count;k++)
        {
            float right=Boundary(k+1,out bool rightSeen);
            if(leftSeen||rightSeen)seen++;
            keyQuality[k]=k==0?right:k+1==count?left:(left+right)*.5f;
            if(keyQuality[k]>=.999f)covered++;
            left=right;leftSeen=rightSeen;
        }
        double now=view.Timestamp.Ticks/(double)TimeSpan.TicksPerSecond;
        FindResiduals();
        if(TryEdgeReview(view,now,guideActive))
            return Guide(view,now,seen,covered,First(edgeTarget),Last(edgeTarget),true);
        if(alignmentPassClosed && residualRegions>0)
            return Status(-1,-1,seen,covered,Vector3.zero,Vector3.zero,Action.UnresolvedAlignment);
        if(residualRegions>0 && (!guideActive || (edgeTarget>=0 && !regions[edgeTarget].EdgeCheckedOnMap)))
            return Status(-1,-1,seen,covered,Vector3.zero,Vector3.zero,Action.Hold);
        if(covered==count)
        {
            target=-1;lastFramed=double.NaN;
            foreach(var region in regions)region.Retired=true;
            return Status(-1,-1,seen,covered,Vector3.zero,Vector3.zero,residualRegions>0?Action.Hold:Action.Complete);
        }

        for(int b=0;b<bands;b++)
        {
            float sum=0,worst=0;
            for(int k=First(b);k<=Last(b);k++)
            {
                float missing=1-keyQuality[k];
                sum+=missing;
                worst=Mathf.Max(worst,missing);
            }
            deficit[b]=.65f*sum/(Last(b)-First(b)+1)+.35f*worst;
            if(deficit[b]<.0001f)regions[b].Retired=true;
        }
        bool attempted=CountPrompt(view,now,guideActive);
        int chosen=-1;
        int fewest=int.MaxValue;
        float best=float.NegativeInfinity;
        for(int b=0;b<bands;b++)
        {
            Region r=regions[b];
            if(r.Retired)continue;
            // Give every unattempted section its turn before a second guided visit.
            if(r.Attempts>fewest)continue;
            var center=At((First(b)+Last(b)+1)*.5f);
            float facing=Vector3.Dot(view.Forward,(center-view.Origin).normalized);
            float score=deficit[b]+.065f*facing-.09f*r.Views;
            if(b==target&&!attempted)score+=.16f;
            if(r.Attempts<fewest || score>best){fewest=r.Attempts;best=score;chosen=b;}
        }
        if(chosen<0)
        {
            target=-1;lastFramed=double.NaN;
            return Status(-1,-1,seen,covered,Vector3.zero,Vector3.zero,Action.FinishedPass);
        }
        if(chosen!=target||attempted)
        {
            target=chosen;lastFramed=double.NaN;holdUntil=0;lastMove=Action.Look;
        }

        TargetBounds(target,out int first,out int last);
        return Guide(view,now,seen,covered,first,last,false);
    }

    private Snapshot Guide(PianoCameraView view,double now,int seen,int covered,int first,int last,bool checkingEdges)
    {
        Vector3 centerPoint=At((first+last+1)*.5f);
        bool inFrame=LookingAtTarget(view,first,last);
        Vector3 direction=Vector3.zero;
        Action advice=Action.Look;
        if(inFrame)
        {
            bool current=false;
            for(int s=Math.Max(1,first);s<=Math.Min(count-1,last+1);s++)
                current|=sighting[s]!=0 && sighting[s]==view.Timestamp.Ticks;
            if(lastMove!=Action.Look)
            {
                Vector3 delta=view.Origin-startPose;
                // Clear a movement request only after more than a Quest stereo baseline.
                // A rotation or switching eyes cannot be mistaken for the requested lean.
                if(Vector3.Dot(delta,Direction(lastMove))>=.105f || delta.sqrMagnitude>=.17f*.17f)
                {
                    lastMove=Action.Look;
                    if(current)holdUntil=now+.65;
                }
            }
            if(current&&now<holdUntil)advice=Action.Hold;
            else
            {
                if(lastMove==Action.Look)
                {
                    var eye=view.Origin-centerPoint;
                    float side=Vector3.Dot(eye,across);
                    // A grazing view hides the far side of a raised key. First get above
                    // the keys. From a clear elevation, obtain the missing lateral angle.
                    if(Vector3.Dot(eye.normalized,board.Normal)<.46f)lastMove=Action.MoveUp;
                    else
                    {
                        float low=ViewValue(view.Origin-across*.145f,first,last,centerPoint);
                        float high=ViewValue(view.Origin+across*.145f,first,last,centerPoint);
                        lastMove=Mathf.Abs(high-low)<.012f ? (side>0?Action.MoveLow:Action.MoveHigh) :
                            (high>low?Action.MoveHigh:Action.MoveLow);
                    }
                    startPose=view.Origin;
                }
                advice=lastMove;
                direction=Direction(advice);
            }
        }
        else {lastMove=Action.Look;holdUntil=0;}
        return Status(first,last,seen,covered,centerPoint,direction,advice,checkingEdges);
    }

    private Snapshot Status(int first,int last,int seen,int covered,Vector3 center,Vector3 direction,
        Action action,bool checkingEdges=false)
    {
        return new Snapshot(first,last,seen,covered,count,center,direction,action,checkingEdges,residualRegions,
            worstBand<0?-1:First(worstBand),worstBand<0?-1:Last(worstBand),worstBand<0?0:regions[worstBand].EdgePixels);
    }

    private void FindResiduals()
    {
        residualRegions=0;worstBand=-1;
        for(int b=0;b<bands;b++)
        {
            if(!regions[b].EdgeMismatch)continue;
            residualRegions++;
            if(worstBand<0 || regions[b].EdgePitch>regions[worstBand].EdgePitch)worstBand=b;
        }
    }

    private bool TryEdgeReview(PianoCameraView view,double now,bool active)
    {
        if(alignmentPassClosed)return false;
        if(edgeTarget>=0)
        {
            Region r=regions[edgeTarget];
            if(!r.EdgeMismatch)
            {
                edgeTarget=-1;
                lastMove=Action.Look;holdUntil=0;
            }
            else if(!active || !r.EdgeCheckedOnMap)
            {
                // Practice and unvalidated placement revisions cannot spend a review.
                edgeLastFrame=double.NaN;
                return false;
            }
            else
            {
                if(LookingAtTarget(view,First(edgeTarget),Last(edgeTarget)))
                {
                    if(now>edgeLastFrame || double.IsNaN(edgeLastFrame))edgeFrames++;
                    double elapsed=now-edgeLastFrame;
                    if(elapsed>0 && elapsed<=1.5)edgeFramedSeconds+=Math.Min(.65,elapsed);
                    edgeLastFrame=now;
                    var center=At((First(edgeTarget)+Last(edgeTarget)+1)*.5f);
                    var oldRay=(edgeStartOrigin-center).normalized;
                    var ray=(view.Origin-center).normalized;
                    if((view.Origin-edgeStartOrigin).sqrMagnitude>=.11f*.11f && Vector3.Dot(oldRay,ray)<.993f)
                        edgeMoved=true;
                }
                else edgeLastFrame=double.NaN;
                // Offscreen or sleeping time cannot spend an invitation. Looking straight at
                // the range for four seconds is a fair attempt even if the missing edge stays hidden.
                // With real parallax the shorter window gives correction time to settle.
                if(edgeFrames<4 || edgeFramedSeconds<(edgeMoved?1.6:4.0))return true;
                bool improving=edgeMoved && r.EdgePitch<=startEdgePitch-Math.Max(.025f,startEdgePitch*.20f);
                if(!improving || r.EdgeVisits>=2)r.EdgeReviewClosed=true;
                edgeTarget=-1;
                lastMove=Action.Look;holdUntil=0;
            }
        }
        if(residualRegions==0 || !active)return false;
        int next=-1;
        bool awaitingCheck=false;
        for(int b=0;b<bands;b++)
        {
            var r=regions[b];
            if(!r.EdgeMismatch || r.EdgeReviewClosed || r.EdgeVisits>=2)continue;
            if(!r.EdgeCheckedOnMap){awaitingCheck=true;continue;}
            if(next<0 || r.EdgeVisits<regions[next].EdgeVisits ||
               (r.EdgeVisits==regions[next].EdgeVisits && r.EdgePitch>regions[next].EdgePitch))next=b;
        }
        // A terminal unresolved result stays quiet even if later frames confirm it again.
        // Fresh validated corrections can still update the report and the geometry.
        if(next<0 && awaitingCheck && edgeVisitCount<3)return false;
        if(next<0 || edgeVisitCount>=3)
        {
            alignmentPassClosed=true;
            target=-1;lastFramed=double.NaN;
            return false;
        }
        edgeTarget=next;edgeVisitCount++;regions[next].EdgeVisits++;
        startEdgePitch=regions[next].EdgePitch;edgeStartOrigin=view.Origin;
        edgeFrames=0;edgeFramedSeconds=0;edgeLastFrame=double.NaN;edgeMoved=false;
        lastFramed=double.NaN;holdUntil=0;lastMove=Action.Look;
        return true;
    }

    private Vector3 Direction(Action move) => move==Action.MoveUp?board.Normal:move==Action.MoveLow?-across:across;

    private float ViewValue(Vector3 candidate,int first,int last,Vector3 center)
    {
        float sum=0,weight=0;
        for(int s=Math.Max(1,first);s<=Math.Min(last+1,count-1);s++)
        {
            Vector3 at=At(s);
            Vector3 heading=(candidate-at).normalized;
            for(int f=0;f<(int)Landmark.Count;f++)
            {
                var e=evidence[f,s];
                if(e.Origins==0)continue;
                float nearest=1;
                for(int j=0;j<e.Origins;j++)
                {
                    Vector3 old=origins[f,s,j];
                    float baseline=(candidate-old).sqrMagnitude/(.145f*.145f);
                    float angle=(1-Vector3.Dot(heading,(old-at).normalized))/.018f;
                    nearest=Mathf.Min(nearest,Mathf.Clamp01(Mathf.Min(baseline,angle)));
                }
                // A new angle on unresolved landmarks takes precedence. When those
                // landmarks are completely hidden, nearby observed key faces guide the move.
                float w=e.Quality>=.999f?.035f:1-e.Quality;
                sum+=w*nearest;
                weight+=w;
            }
        }
        // Approaching square-on reduces lateral occlusion when both poses add similar evidence.
        float oblique=Mathf.Abs(Vector3.Dot((candidate-center).normalized,across));
        return (weight>0?sum/weight:0)-.45f*oblique*oblique;
    }

    private static bool InFrame(PianoCameraView view,Vector3 point)
    {
        Vector2 p=view.Project(point);
        return view.Contains(p)&&p.x>.045f*view.Width&&p.x<.955f*view.Width&&p.y>.045f*view.Height&&p.y<.955f*view.Height;
    }
}
