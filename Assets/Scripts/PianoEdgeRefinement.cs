using System;
using UnityEngine;
using Black = KeyNetKeyMap.Black;

// Sparse observations of physical edges. The retained data are calibrated pixels,
// never image buffers, so a new board registration can reproject the measurements.
public sealed class PianoEdgeRefinement
{
    public readonly struct RegionFit
    {
        public readonly int ComparedEdges, IndependentViews;
        public readonly float ResidualPitch, ResidualPixels;
        internal RegionFit(int edges,int views,float pitch,float pixels)
        {ComparedEdges=edges;IndependentViews=views;ResidualPitch=pitch;ResidualPixels=pixels;}
    }

    private const int Capacity=7;
    private static readonly float[] Stations={.065f,.14f,.25f,.40f,.55f,.70f,.84f};
    private struct Point
    {
        public Vector2 Pixel;
        public float T;
        public bool High, Raised;
    }
    private sealed class Exposure
    {
        public PianoCameraView View;
        public int Count;
        public Point[] Points=new Point[14];
        public bool HasNose;
        public Point Nose;
    }
    private sealed class Track
    {
        public readonly Exposure[] Views=new Exposure[Capacity];
        public int Count, Support;
        public Vector2 Offset;
        public float Residual, Pixels;
        public bool Fresh;
        public bool Unresolved, HasClean;
        public Vector3 FirstClean, Latest;
    }
    private readonly KeyNetKeyMap.Board board;
    private readonly int[] white,black;
    private readonly int count;
    private readonly Track[,] tracks;
    private readonly Vector2[] solutions=new Vector2[Capacity];
    private readonly float[] residuals=new float[Capacity],pixelScales=new float[Capacity];
    private readonly float[] reportPitch,reportPixels;
    private readonly bool[] context;
    private PianoSegmenter.Result model;
    internal bool HasOffsets
    {
        get
        {
            for(int s=1;s<count;s++)for(int k=0;k<2;k++)
                if(tracks[k,s]!=null&&tracks[k,s].Offset.sqrMagnitude>0)return true;
            return false;
        }
    }

    internal PianoEdgeRefinement(KeyNetKeyMap.Board board,int[] white,int[] black,PianoSegmenter.Result model)
    {
        this.board=board;this.white=white;this.black=black;this.model=model;count=white.Length;
        tracks=new Track[2,count+1];context=new bool[count+1];
        reportPitch=new float[count*3];reportPixels=new float[count*3];
    }

    internal void Continue(PianoEdgeRefinement prior)
    {
        if(prior==null||prior.count!=count||prior.model.Keys[0].Midi!=model.Keys[0].Midi||
           Vector3.Distance(prior.board.Origin,board.Origin)>.07f||
           Vector3.Distance(prior.board.Across,board.Across)>.035f||Vector3.Distance(prior.board.Depth,board.Depth)>.018f)return;
        for(int k=0;k<2;k++)for(int s=1;s<count;s++)
        {
            var old=prior.tracks[k,s];if(old==null)continue;
            var t=tracks[k,s]=new Track{Count=old.Count,Unresolved=old.Unresolved};
            Array.Copy(old.Views,t.Views,t.Count); // Exposure is immutable once retained.
        }
        SetModel(model);
    }

    internal void SetModel(PianoSegmenter.Result landmarkMap)
    {
        model=landmarkMap;
        for(int k=0;k<2;k++)for(int s=1;s<count;s++)
            if(tracks[k,s]!=null)Solve(tracks[k,s],s,k==1);
    }

    internal bool Observe(PianoCameraFrame frame,KeyNetLayout.Result detection,byte[] teed=null)
    {
        for(int k=0;k<2;k++)for(int s=1;s<count;s++)
            if(tracks[k,s]!=null)tracks[k,s].Fresh=false;
        if(frame==null||frame.Pixels==null||frame.Width<8||frame.Height<8||
           frame.Pixels.LongLength!=(long)frame.Width*frame.Height||detection==null||
           !(detection.Presence>=.62f)||detection.FrontGaps==null||detection.FrontGaps.Length<2||
           (detection.Fresh&&detection.Whole&&(detection.WhiteKeys!=count||detection.LowestPitchClass!=model.Keys[0].Midi%12)))return false;
        Array.Clear(context,0,context.Length);
        for(int i=0;i<Math.Min(256,detection.FrontGaps.Length);i++)
        {
            if(detection.FrontGapScores!=null&&i<detection.FrontGapScores.Length&&detection.FrontGapScores[i]<.35f)continue;
            if(!board.TryPoint(frame.View,detection.FrontGaps[i],0,out var uv)||Mathf.Abs(uv.y)>.14f)continue;
            int j=Mathf.RoundToInt(uv.x*count);
            if(j>=0&&j<=count&&Mathf.Abs(uv.x*count-j)<.40f)context[j]=true;
        }
        bool changed=false;
        for(int s=1;s<count;s++)
        {
            int nearby=0;
            for(int j=Math.Max(0,s-3);j<=Math.Min(count,s+3);j++)if(context[j])nearby++;
            if(nearby<2)continue;
            for(int kind=0;kind<2;kind++)
            {
                bool isBlack=kind==1;
                if(isBlack&&black[s]<0)continue;
                var exposure=Read(frame,s,isBlack,detection,teed);
                if(exposure==null)continue;
                var track=tracks[kind,s]??(tracks[kind,s]=new Track());
                if(!Store(track,exposure,s))continue;
                Vector2 before=track.Offset;
                Solve(track,s,isBlack);
                track.Fresh=true;
                track.Latest=frame.Origin;
                changed|=(before-track.Offset).sqrMagnitude>.000025f;
            }
        }
        return changed;
    }

    private Exposure Read(PianoCameraFrame frame,int s,bool isBlack,KeyNetLayout.Result detection,byte[] teed)
    {
        var e=new Exposure{View=frame.View};
        int groups=0;
        foreach(float t in Stations)
        {
            if(!Pick(frame,s,isBlack,false,t,teed,out var lo,out float dl))continue;
            if(isBlack)
            {
                if(!Pick(frame,s,true,true,t,teed,out var hi,out float dh)||Mathf.Abs(dl-dh)>.15f)continue;
                // A white surface between these transitions would join unrelated keys.
                float core=Luma(frame,(lo.Pixel+hi.Pixel)*.5f);
                float nearA=Luma(frame,Vector2.Lerp(lo.Pixel,hi.Pixel,.25f));
                float nearB=Luma(frame,Vector2.Lerp(lo.Pixel,hi.Pixel,.75f));
                if(!Finite(core)||Mathf.Max(core,Mathf.Max(nearA,nearB))>112)continue;
                e.Points[e.Count++]=hi;
            }
            e.Points[e.Count++]=lo;
            groups++;
        }
        if(groups<5||e.Points[0].T>.25f||e.Points[e.Count-1].T<.70f)return null;
        if(isBlack)
        {
            // The front face is a separate constraint. A shifted shaft alone is
            // insufficient evidence to move an independently located nose.
            e.HasNose=Nose(frame.View,s,detection.BlackTopLow,detection.BlackTopLowScores,true,out e.Nose)||
                      Nose(frame.View,s,detection.BlackLow,detection.BlackLowScores,false,out e.Nose);
        }
        return e;
    }

    private bool Nose(PianoCameraView view,int s,Vector2[] pts,float[] scores,bool raised,out Point point)
    {
        point=default;if(pts==null)return false;
        var key=model.Keys[black[s]];
        Vector2 refUV=UV(s,true,false,raised,0);
        float best=.39f;bool found=false;
        for(int i=0;i<Math.Min(256,pts.Length);i++)
        {
            if(scores!=null&&i<scores.Length&&scores[i]<.47f)continue;
            if(!board.TryPoint(view,pts[i],raised?Height(key):0,out var uv)||
               Mathf.Abs(uv.y-refUV.y)>.08f)continue;
            float diff=Mathf.Abs(uv.x-refUV.x)*count;
            if(diff>=best)continue;
            best=diff;found=true;point=new Point{Pixel=pts[i],Raised=raised};
        }
        return found;
    }

    private bool Pick(PianoCameraFrame frame,int s,bool blackKey,bool high,float t,byte[] teed,out Point pt,out float shift)
    {
        pt=default;shift=0;
        if(!Projection(frame.View,s,blackKey,high,false,t,out var p,out var n,out float pitch))return false;
        bool raised=false;
        if(blackKey)
        {
            if(!Projection(frame.View,s,true,high,true,t,out var top,out var nt,out float pitchTop))return false;
            if(Vector2.Dot(top-p,n)*(high?1:-1)>=0){p=top;n=nt;pitch=pitchTop;raised=true;}
        }
        float radius=Mathf.Min(23,pitch*(blackKey?.38f:.33f));
        if(!frame.View.Contains(p-n*(radius+5))||!frame.View.Contains(p+n*(radius+5)))return false;
        float flank=Mathf.Clamp(pitch*.078f,1.4f,3.8f);
        float best=0,other=0,at=0;
        // Compare against a second distinct candidate; a shadow followed by
        // a stronger parallel edge should not be selected merely for proximity.
        int steps=(int)Mathf.Ceil(radius*2);
        for(int i=-steps;i<=steps;i++)
        {
            float d=i*.5f;
            float v=Response(frame,p+d*n,n,flank,blackKey,high);
            if(v>0 && teed!=null) v*=.88f+.48f*PianoTeedEdges.Strength(teed,frame,p+d*n)/255f;
            if(v>best){if(Mathf.Abs(d-at)>1.8f*flank)other=Mathf.Max(other,best);best=v;at=d;}
            else if(Mathf.Abs(d-at)>1.8f*flank)other=Mathf.Max(other,v);
        }
        if(best<(blackKey?20:11)||other>best*.84f||Mathf.Abs(at)>radius-.45f)return false;
        pt=new Point{Pixel=p+at*n,T=t,High=high,Raised=raised};shift=at/pitch;
        return true;
    }

    private static float Response(PianoCameraFrame f,Vector2 p,Vector2 n,float flank,bool blackKey,bool high)
    {
        float low=Luma(f,p-n*flank),hi=Luma(f,p+n*flank);
        if(!Finite(low)||!Finite(hi))return 0;
        if(!blackKey)
        {
            float center=Luma(f,p), darker=Mathf.Min(low,hi);
            return darker>42&&center<darker*.85f ? darker-center : 0;
        }
        float dark=high?low:hi,light=high?hi:low;
        float outside=Luma(f,p+(high?1:-1)*n*(flank+1));
        if(!Finite(outside)||dark>100||light<43||dark>light*.70f||outside<dark+17)return 0;
        float inner=Luma(f,p-(high?1:-1)*n*(flank+1));
        if(!Finite(inner)||inner>light*.77f)return 0;
        // Peak at the sharp dark/white interface, including subpixel edges.
        float slope=(Luma(f,p+n*.65f)-Luma(f,p-n*.65f))*(high?1:-1);
        return .55f*(Mathf.Min(light,outside)-Mathf.Max(dark,inner))+.65f*Mathf.Max(0,slope);
    }

    internal static float Luma(PianoCameraFrame f,Vector2 p)
    {
        if(!(p.x>=0&&p.y>=0&&p.x<f.Width-1&&p.y<f.Height-1))return float.NaN;
        int x=(int)p.x,y=(int)p.y,i=x+y*f.Width;float dx=p.x-x,dy=p.y-y;
        var px=f.Pixels;
        return Mathf.Lerp(Mathf.Lerp(Y(px[i]),Y(px[i+1]),dx),Mathf.Lerp(Y(px[i+f.Width]),Y(px[i+f.Width+1]),dx),dy);
    }
    private static float Y(Color32 c)=>(c.r*54+c.g*183+c.b*19)/256f;
    private static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
    private static float Height(PianoSegmenter.Key key)=>key.MeasuredHeight>0?key.MeasuredHeight:PianoKeySurface.NominalBlackHeight;

    private Vector2 UV(int s,bool blackKey,bool high,bool raised,float t)
    {
        if(!blackKey)
        {
            var side=model.Keys[white[s-1]].Polygon;
            Vector2 a=side[1],b=side[2];
            float y=Mathf.Lerp(a.y,Mathf.Min(.29f,b.y-.018f),Mathf.Lerp(.14f,.91f,t));
            return Vector2.LerpUnclamped(a,b,(y-a.y)/Mathf.Max(.025f,b.y-a.y));
        }
        var key=model.Keys[black[s]];int sideIndex=high?1:0;
        var start=key.Polygon[sideIndex];var end=key.Polygon[high?2:3];
        if(!raised)
        {
            if(key.FrontBase!=null&&key.FrontBase.Length==2)start=key.FrontBase[sideIndex];
            else start.y-=Mathf.Min(.0024f,Height(key)*.18f)/board.Depth.magnitude;
        }
        return Vector2.LerpUnclamped(start,end,t);
    }
    private bool Projection(PianoCameraView view,int s,bool blackKey,bool high,bool raised,float t,
        out Vector2 p,out Vector2 n,out float pitch)
    {
        float h=raised?Height(model.Keys[black[s]])-.00045f:0;
        Vector2 a=UV(s,blackKey,high,raised,t),b=UV(s,blackKey,high,raised,t+.1f);
        Vector3 w=board.Origin+board.Across*a.x+board.Depth*a.y+board.Normal*h;
        p=view.Project(w);Vector2 ray=view.Project(w+board.Across*(b.x-a.x)+board.Depth*(b.y-a.y))-p;
        n=new Vector2(ray.y,-ray.x).normalized;
        pitch=Vector2.Dot(view.Project(w+board.Across/count)-p,n);
        if(pitch<0){pitch=-pitch;n=-n;}
        return view.Contains(p)&&pitch>=10&&ray.sqrMagnitude>.28f;
    }

    private bool Store(Track t,Exposure e,int s)
    {
        Vector3 at=board.Origin+board.Across*(s/(float)count)+board.Depth*.5f;
        Vector3 heading=(e.View.Origin-at).normalized;
        int oldest=0;
        for(int i=0;i<t.Count;i++)
        {
            var old=t.Views[i];
            if((old.View.Origin-e.View.Origin).sqrMagnitude<.102f*.102f ||
               Vector3.Dot((old.View.Origin-at).normalized,heading)>.9935f)
            {
                if((old.View.Origin-e.View.Origin).sqrMagnitude>.035f*.035f ||
                   e.Count<old.Count || (e.View.Timestamp-old.View.Timestamp).TotalSeconds<1.2)return false;
                for(int j=0;j<t.Count;j++)if(j!=i &&
                    ((t.Views[j].View.Origin-e.View.Origin).sqrMagnitude<.102f*.102f ||
                     Vector3.Dot((t.Views[j].View.Origin-at).normalized,heading)>.9935f))return false;
                t.Views[i]=e;return true;
            }
            if(old.View.Timestamp<t.Views[oldest].View.Timestamp)oldest=i;
        }
        if(t.Count<Capacity)t.Views[t.Count++]=e;
        else t.Views[oldest]=e;
        return true;
    }

    private bool Difference(PianoCameraView view,int s,bool blackKey,Point q,out float error,out float pitch)
    {
        error=0;if(!Projection(view,s,blackKey,q.High,q.Raised,q.T,out var p,out var n,out pitch))return false;
        error=Vector2.Dot(q.Pixel-p,n)/pitch;
        return Finite(error)&&Mathf.Abs(error)<.52f;
    }

    private bool Fit(Exposure e,int s,bool blackKey,out Vector2 solution,out float residual,out float pixels)
    {
        solution=default;residual=pixels=0;
        float aa=0,ab=0,bb=0,ay=0,by=0;
        for(int i=0;i<e.Count;i++)
        {
            var q=e.Points[i];
            if(!Difference(e.View,s,blackKey,q,out float d,out float pitch))return false;
            float b=blackKey?q.T:0, a=blackKey?1-b:1-UV(s,false,false,false,q.T).y;
            aa+=a*a;ab+=a*b;bb+=b*b;ay+=a*d;by+=b*d;pixels+=pitch;
        }
        if(blackKey)
        {
            float det=aa*bb-ab*ab;if(det<.1f)return false;
            solution=new Vector2((ay*bb-by*ab)/det,(by*aa-ay*ab)/det);
        }
        else solution.x=ay/aa;
        if(Mathf.Abs(solution.x)>.40f||Mathf.Abs(solution.y)>.42f)return false;
        for(int i=0;i<e.Count;i++)
        {
            var q=e.Points[i];Difference(e.View,s,blackKey,q,out float d,out _);
            float predicted=blackKey?Mathf.Lerp(solution.x,solution.y,q.T):solution.x*(1-UV(s,false,false,false,q.T).y);
            residual+=Mathf.Abs(d-predicted);
        }
        residual/=e.Count;pixels/=e.Count;
        if(residual>.073f)return false;
        if(blackKey && Mathf.Abs(solution.x)>.065f &&
           (!e.HasNose||!Difference(e.View,s,true,e.Nose,out float nose,out _)||Mathf.Abs(nose-solution.x)>.13f))
            solution.x=0;
        return true;
    }

    private void Solve(Track track,int s,bool blackKey)
    {
        int n=0;
        for(int i=0;i<track.Count;i++)
            if(Fit(track.Views[i],s,blackKey,out solutions[n],out residuals[n],out pixelScales[n]))n++;
        track.Support=0;track.Residual=track.Pixels=0;track.Offset=Vector2.zero;
        int members=0,mask=0;
        for(int i=0;i<n;i++)
        {
            int m=0,bits=0;
            for(int j=0;j<n;j++)
            {
                Vector2 d=solutions[j]-solutions[i];
                if(Mathf.Max(Mathf.Abs(d.x),Mathf.Abs(d.y))>.102f)continue;
                m++;bits|=1<<j;
            }
            if(m>members){members=m;mask=bits;}
        }
        if(members<2||members*3<track.Count*2)return;
        track.Support=members;
        var mean=Vector2.zero;
        for(int i=0;i<n;i++)if((mask&(1<<i))!=0)mean+=solutions[i];
        mean/=members;
        // Only persistent, independent agreement authorizes a geometry update.
        if(members>=3)
        {
            track.Offset.x=Mathf.Clamp(mean.x,-.34f,.34f);
            track.Offset.y=Mathf.Clamp(mean.y,-.34f,.34f);
            if(blackKey && !ImprovesSilhouettes(track,s,track.Offset))track.Offset=Vector2.zero;
        }
        UpdateResidual(track,s,blackKey,track.Offset);
    }

    private bool ImprovesSilhouettes(Track track,int slot,Vector2 correction)
    {
        if(Mathf.Max(Mathf.Abs(correction.x),Mathf.Abs(correction.y))<.04f)return false;
        int improved=0,worse=0,usable=0;
        for(int i=0;i<track.Count;i++)
        {
            var exposure=track.Views[i];
            float gain=0,pixels=0;int n=0;
            for(int j=0;j<exposure.Count;j++)
            {
                var q=exposure.Points[j];
                if(!Difference(exposure.View,slot,true,q,out float e,out float pitch))continue;
                float delta=Mathf.Abs(e)-Mathf.Abs(e-Mathf.Lerp(correction.x,correction.y,q.T));
                gain+=delta;pixels+=delta*pitch;n++;
            }
            if(n<8)continue;
            usable++;
            if(gain>.02f*n && pixels>.52f*n)improved++;
            if(gain<-.035f*n && pixels<-.85f*n)worse++;
        }
        return improved>=3 && 3*improved>=2*usable && worse==0;
    }

    private void UpdateResidual(Track track,int s,bool blackKey,Vector2 applied)
    {
        if(track.Support<2)return;
        int n=0;
        for(int i=0;i<track.Count;i++)
        {
            var exposure=track.Views[i];
            float error=0,px=0;int valid=0;
            for(int j=0;j<exposure.Count;j++)
            {
                var q=exposure.Points[j];
                if(!Difference(exposure.View,s,blackKey,q,out float d,out float pitch))continue;
                float correction=blackKey?Mathf.Lerp(applied.x,applied.y,q.T):
                    applied.x*(1-UV(s,false,false,false,q.T).y);
                float remaining=Mathf.Abs(d-correction);
                error+=remaining;px+=remaining*pitch;valid++;
            }
            if(valid<5)continue;
            residuals[n]=error/valid;pixelScales[n]=px/valid;n++;
        }
        if(n<2){track.Support=0;return;}
        Array.Sort(residuals,0,n);Array.Sort(pixelScales,0,n);
        // The median over physical camera positions is robust to a single new shadow.
        track.Residual=(residuals[(n-1)/2]+residuals[n/2])*.5f;
        track.Pixels=(pixelScales[(n-1)/2]+pixelScales[n/2])*.5f;
    }

    internal void Apply(float[] front,float[] back,float[] fy,Black[] caps,Black[] bases,PianoSegmenter.Result map)
    {
        for(int s=1;s<count;s++)
        {
            var t=tracks[0,s];if(t==null||t.Offset.x==0)continue;
            float before=front[s];
            float lo=Mathf.Max((s-.39f)/count,front[s-1]+.48f/count);
            float hi=Mathf.Min((s+.39f)/count,front[s+1]-.48f/count);
            if(lo<=hi)front[s]=Mathf.Clamp(before+t.Offset.x/count,lo,hi);
            float actual=(front[s]-before)*count;
            if(Mathf.Abs(actual-t.Offset.x)>.006f)UpdateResidual(t,s,false,new Vector2(actual,0));
        }
        for(int s=1;s<count;s++)
        {
            var t=tracks[1,s];if(t==null||t.Offset.sqrMagnitude==0||black[s]<0)continue;
            Black top=Shift(caps[s],t.Offset),foot=Shift(bases[s],t.Offset);
            if(!Clear(top,caps,s)||!Clear(foot,bases,s))
            {UpdateResidual(t,s,true,Vector2.zero);continue;}
            caps[s]=top;bases[s]=foot;
            var key=map.Keys[black[s]];
            key.Polygon=top.Polygon();key.Center=(top.Low+top.High+top.RearLow+top.RearHigh)*.25f;
            if(key.FrontBase!=null)key.FrontBase=new[]{foot.Low,foot.High};
        }

        bool Clear(Black b,Black[] known,int s)
        {
            float left=black[s-1]<0?Mathf.Max(front[s-1],back[s-1]):Mathf.Max(known[s-1].High.x,known[s-1].BackHigh);
            float right=black[s+1]<0?Mathf.Min(front[s+1],back[s+1]):Mathf.Min(known[s+1].Low.x,known[s+1].BackLow);
            return Mathf.Min(b.Low.x,b.BackLow)>left+.045f/count&&Mathf.Max(b.High.x,b.BackHigh)<right-.045f/count
                && b.Low.y>Mathf.Max(fy[s-1],fy[s])+.025f&&b.High.y>Mathf.Max(fy[s],fy[s+1])+.025f;
        }
    }

    private Black Shift(Black shape,Vector2 delta)
    {
        shape.Low.x+=delta.x/count;shape.High.x+=delta.x/count;
        shape.BackLow+=delta.y/count;shape.BackHigh+=delta.y/count;
        return shape;
    }

    internal void FinishExposure()
    {
        for(int s=1;s<count;s++)for(int k=0;k<2;k++)
        {
            var t=tracks[k,s];if(t==null||!t.Fresh||t.Support<2)continue;
            if(t.Residual>=.12f&&t.Pixels>=2){t.Unresolved=true;t.HasClean=false;}
            else if(t.Unresolved&&t.Residual<=.065f)
            {
                if(!t.HasClean){t.FirstClean=t.Latest;t.HasClean=true;continue;}
                Vector3 at=board.Origin+board.Across*(s/(float)count)+board.Depth*.5f;
                if((t.FirstClean-t.Latest).sqrMagnitude>=.102f*.102f &&
                   Vector3.Dot((t.FirstClean-at).normalized,(t.Latest-at).normalized)<=.9935f)
                    t.Unresolved=false;
            }
            else if(t.Unresolved)t.HasClean=false;
        }
    }

    internal RegionFit Region(int first,int last,out bool fresh)
    {
        fresh=false;int n=0,views=int.MaxValue;bool blockedClear=false,newHigh=false;
        float worstPitch=0,worstPixels=0;
        for(int s=Math.Max(1,first);s<=Math.Min(count-1,last+1);s++)for(int kind=0;kind<2;kind++)
        {
            var t=tracks[kind,s];if(t==null)continue;
            blockedClear|=t.Unresolved;
            if(t.Support<2)continue;
            fresh|=t.Fresh;views=Math.Min(views,t.Support);
            if(t.Residual>=.12f&&t.Pixels>=2)
            {
                newHigh|=t.Fresh;
                if(t.Residual>worstPitch){worstPitch=t.Residual;worstPixels=t.Pixels;}
            }
            for(int i=0;i<=kind;i++){reportPitch[n]=t.Residual;reportPixels[n++]=t.Pixels;}
        }
        if(n==0)return default;
        Array.Sort(reportPitch,0,n);Array.Sort(reportPixels,0,n);
        int p=(3*n-1)/4;
        if(worstPitch>0){fresh=newHigh;return new RegionFit(n,views,worstPitch,worstPixels);}
        if(blockedClear)fresh=false;
        return new RegionFit(n,views,reportPitch[p],reportPixels[p]);
    }
}
