using System;
using System.Collections.Generic;
using UnityEngine;

// Fit a rigid rectangular white-key bed to triangulated, numbered physical seams.
// Local differences between individual keys remain the responsibility of key fusion.
public sealed class PianoSurfaceRegistration
{
    private const int MaxViews=16;
    private const float StepMetres=.00248f;
    private struct Peak { public Vector2 Pixel; public float Score; public bool Ambiguous; public bool Valid=>Score>0&&!Ambiguous; }
    private sealed class View
    {
        public PianoCameraView Camera;
        public Peak[] Points;
        public float Quality;
    }
    private struct Mark
    {
        public int Index, Mask;
        public float U,V,Weight;
        public Vector3 World;
    }
    private struct Bed
    {
        public Vector3 Center,Across,Depth;
        public Vector3 At(float u,float v)=>Center+Across*(u-.5f)+Depth*(v-.5f);
        public Vector3[] Corners()=>new[]{At(0,0),At(1,0),At(1,1),At(0,1)};
    }
    private readonly PianoSweep.Placement seed;
    private readonly Bed original;
    private Bed current;
    private Bed destination;
    private bool hasDestination,globalDestination;
    private readonly int count;
    private readonly bool[] black;
    private readonly List<View> views=new List<View>(MaxViews);
    private readonly List<Vector3> exclusions=new List<Vector3>(64);
    private bool exclusionsFull;
    private readonly List<Mark> marks;
    private readonly Vector3[] triangulations=new Vector3[MaxViews*(MaxViews-1)/2];
    private readonly int[] pairMasks=new int[MaxViews*(MaxViews-1)/2];
    private readonly float[] sorted=new float[MaxViews*(MaxViews-1)/2];
    private readonly Vector3[] independent=new Vector3[MaxViews];

    public PianoSweep.Placement Placement { get; private set; }
    public bool FitReady { get; private set; }
    public int TrainingViews { get; private set; }
    public int FitVersion { get; private set; }

    public PianoSurfaceRegistration(PianoSweep.Placement placement)
    {
        seed=Placement=placement;count=placement.WhiteCount;
        var c=placement.Corners;
        original=current=new Bed{Center=(c[0]+c[1]+c[2]+c[3])*.25f,Across=c[1]-c[0],Depth=c[3]-c[0]};
        marks=new List<Mark>(2*(count+1));black=new bool[count+1];
        int w=0;
        for(int note=placement.Lowest;w<count;note++)
        {
            int pc=note%12;
            if(pc==1||pc==3||pc==6||pc==8||pc==10)black[w]=true;
            else w++;
        }
    }

    // Call before Observe. Excludes every pose contributing to this registration,
    // including old poses removed from the bounded correspondence window.
    public bool IsFreshAngle(PianoCameraView camera)
    {
        if(!FitReady||exclusionsFull||camera.Width<2||camera.Height<2)return false;
        foreach(var p in exclusions)if(!Separate(p,camera.Origin,current.Center))return false;
        return true;
    }

    public bool Observe(PianoCameraView camera,KeyNetLayout.Result detection,out PianoSweep.Placement result)
    {
        result=Placement;
        if(detection==null||!(detection.Presence>=.65f)||
           (detection.FrontGaps?.Length??0)<4&&(detection.BackGaps?.Length??0)<2)return false;
        if(detection.Fresh&&detection.Whole && ((detection.WhiteKeys>0&&detection.WhiteKeys!=count)||
           (detection.LowestPitchClass>=0&&detection.LowestPitchClass!=seed.Lowest%12)))return false;
        var now=new View{Camera=camera,Points=new Peak[2*(count+1)]};
        if(!AddCorners(now,detection.PeakCorners,detection.Fresh&&detection.Whole&&detection.WhiteKeys==count)||
           WrongPhase(now,detection,out bool numbered))return false;
        int fronts=Index(now,detection.FrontGaps,detection.FrontGapScores,0);
        int backs=Index(now,detection.BackGaps,detection.BackGapScores,1);
        // One visible rail still measures useful rays when a physical end or the
        // black-key grouping independently anchors their seam identities.
        if(fronts<4||backs<2)
        {
            bool end=now.Points[0].Score>=.65f||now.Points[count].Score>=.65f||
                now.Points[count+1].Score>=.65f||now.Points[2*count+1].Score>=.65f;
            if((fronts<4&&backs<2)||(!end&&!numbered))return false;
        }
        if(!Retain(now))return hasDestination&&SupportsDestination(now)&&Advance(out result);
        int all=(1<<views.Count)-1;
        if(Distinct(all,current.Center)<3)return false;
        marks.Clear();
        for(int index=0;index<2*(count+1);index++)
            if(Triangulate(index,out var mark))marks.Add(mark);
        Bed candidate=current;int contributors=0;
        bool global=Distributed(null)&&Fit(out candidate,out contributors);
        if(!global && !Translate(out candidate,out contributors))
            return hasDestination&&SupportsDestination(now)&&Advance(out result);

        // A separately observed end or an entire pitch pattern must never be
        // reassigned just to reduce reprojection error on one half of the board.
        if(!Physical(candidate))return false;
        float previous=Reprojection(current),next=Reprojection(candidate);
        if(!(next>=0&&next<=previous+.035f))return false;
        float max=Distance(current,candidate);
        if(max>.0012f && (next>=previous-.025f || next>previous*.995f))return false;
        TrainingViews=Distinct(contributors,candidate.Center);
        if(TrainingViews<3)return false;
        Exclude(contributors);
        destination=candidate;hasDestination=true;globalDestination=global;
        return Advance(out result);
    }

    private bool Retain(View incoming)
    {
        for(int i=0;i<views.Count;i++)
        {
            var prior=views[i];
            if((prior.Camera.Origin-incoming.Camera.Origin).sqrMagnitude>=.033f*.033f||
               Vector3.Dot(prior.Camera.Forward,incoming.Camera.Forward)<=.982f)continue;
            int extra=0,lost=0;
            for(int k=0;k<prior.Points.Length;k++)
            {
                bool oldPoint=prior.Points[k].Valid,newPoint=incoming.Points[k].Valid;
                if(newPoint&&!oldPoint)extra++;
                if(oldPoint&&!newPoint)lost++;
            }
            if(extra<=1 && incoming.Quality<=prior.Quality*1.10f)return false;
            if(lost<=1 && incoming.Quality>prior.Quality*1.10f){views[i]=incoming;return true;}
        }
        views.Add(incoming);
        if(views.Count<=MaxViews)return true;
        // Preserve scarce rail/position combinations. A look around from one
        // chair position cannot evict the only rays from the far side of a sweep.
        int weakest=0;float minimum=float.PositiveInfinity;
        var sameAngle=new bool[views.Count];
        for(int i=0;i<views.Count;i++)
        {
            var item=views[i];float value=0;
            for(int j=0;j<views.Count;j++)
                sameAngle[j]=!Separate(views[j].Camera.Origin,item.Camera.Origin,current.Center);
            for(int k=0;k<item.Points.Length;k++)
            {
                if(!item.Points[k].Valid)continue;
                int repeated=0,other=0;
                for(int j=0;j<views.Count;j++)
                    if(j!=i && views[j].Points[k].Valid)
                    {if(sameAngle[j])repeated++;else other++;}
                value+=item.Points[k].Score/((1+3*repeated)*(1+.18f*other));
            }
            if(value<minimum){minimum=value;weakest=i;}
        }
        views.RemoveAt(weakest);
        return weakest!=MaxViews;
    }

    private bool Advance(out PianoSweep.Placement result)
    {
        result=Placement;float max=Distance(current,destination);
        if(max<=.0012f){FitReady=globalDestination;hasDestination=false;return false;}
        float amount=Mathf.Min(1,StepMetres/max);
        current=new Bed{Center=Vector3.Lerp(current.Center,destination.Center,amount),
            Across=Vector3.Lerp(current.Across,destination.Across,amount),
            Depth=Vector3.Lerp(current.Depth,destination.Depth,amount)};
        bool reached=Distance(current,destination)<=.0012f;
        FitReady=globalDestination&&reached;
        if(reached)hasDestination=false;
        FitVersion++;
        result=Placement=new PianoSweep.Placement {Corners=current.Corners(),WhiteCount=count,Lowest=seed.Lowest,FromSweep=seed.FromSweep};
        return true;
    }

    // Additional samples may ease a board toward a previously proven pose. They
    // are not new training angles, and cannot establish or certify a fit by themselves.
    private bool SupportsDestination(View v)
    {
        float from=0,to=0;int n=0;
        for(int i=0;i<v.Points.Length;i++)
        {
            if(!v.Points[i].Valid)continue;
            float u=(i%(count+1))/(float)count,y=i/(count+1);
            var p=v.Points[i].Pixel;
            from+=Mathf.Min(14,Vector2.Distance(v.Camera.Project(current.At(u,y)),p));
            to+=Mathf.Min(14,Vector2.Distance(v.Camera.Project(destination.At(u,y)),p));n++;
        }
        return n>=6&&to<=from+.35f*n;
    }

    // With uneven end coverage a large span can prove translation, but not scale.
    // Preserve both axes, require tightly shared signed world offsets across both rails,
    // and withhold FitReady until the full bed itself can be independently constrained.
    private bool Translate(out Bed fitted,out int contributors)
    {
        fitted=current;contributors=0;
        if(marks.Count<9)return false;
        Vector3 total=default;int fronts=0,backs=0;float lo=1,hi=0;
        foreach(var m in marks)
        {
            total+=m.World-current.At(m.U+.5f,m.V+.5f);
            if(m.V<0)fronts++;else backs++;
            lo=Mathf.Min(lo,m.U);hi=Mathf.Max(hi,m.U);
        }
        if(fronts<5||backs<3||hi-lo<.54f)return false;
        Vector3 mean=total/marks.Count,filtered=default;int n=0;
        foreach(var m in marks)
        {
            Vector3 delta=m.World-current.At(m.U+.5f,m.V+.5f);
            if((delta-mean).sqrMagnitude>.0023f*.0023f)continue;
            filtered+=delta;contributors|=m.Mask;n++;
        }
        if(n<.85f*marks.Count)return false;
        fitted.Center+=filtered/n;return true;
    }

    private bool UV(PianoCameraView camera,Vector2 p,out Vector2 uv)
    {
        uv=default;if(!camera.Contains(p))return false;
        Vector3 normal=Vector3.Cross(current.Depth,current.Across).normalized;
        Ray ray=camera.RayAt(p);float dot=Vector3.Dot(ray.direction,normal);
        if(dot>=-.13f)return false;
        float distance=Vector3.Dot(current.Center-ray.origin,normal)/dot;
        if(!(distance>.06f&&distance<2.7f))return false;
        Vector3 d=ray.GetPoint(distance)-current.At(0,0);
        float aa=current.Across.sqrMagnitude,bb=current.Depth.sqrMagnitude,ab=Vector3.Dot(current.Across,current.Depth);
        float a=Vector3.Dot(d,current.Across),b=Vector3.Dot(d,current.Depth),det=aa*bb-ab*ab;
        uv=new Vector2((a*bb-b*ab)/det,(b*aa-a*ab)/det);
        return true;
    }

    private int Index(View view,Vector2[] pixels,float[] scores,int row)
    {
        if(pixels==null)return 0;
        int start=row*(count+1),total=0;
        for(int i=0;i<Math.Min(pixels.Length,256);i++)
        {
            float score=scores==null||i>=scores.Length?.7f:scores[i];
            if(!(score>=.29f&&score<=1.01f)||!UV(view.Camera,pixels[i],out var uv)||Mathf.Abs(uv.y-row)>.19f)continue;
            float x=uv.x*count;int s=Mathf.RoundToInt(x);
            if(s<=0||s>=count||Mathf.Abs(s-x)>.415f)continue;
            ref Peak at=ref view.Points[start+s];
            if(at.Score>0&&(at.Pixel-pixels[i]).sqrMagnitude>9)at.Ambiguous=true;
            if(at.Score<score){at.Score=score;at.Pixel=pixels[i];}
        }
        for(int s=1;s<count;s++)if(view.Points[start+s].Valid){total++;view.Quality+=view.Points[start+s].Score;}
        return total;
    }

    private bool AddCorners(View view,Vector3[] corners,bool whole)
    {
        if(corners==null||corners.Length!=4)return true;
        float[] mismatch=new float[4];
        for(int i=0;i<4;i++)
        {
            var c=corners[i];if(!(c.z>=.48f&&c.z<=1.01f)||!UV(view.Camera,c,out var uv))continue;
            int row=i>=2?1:0,slot=i==1||i==2?count:0;
            if(Mathf.Abs(uv.y-row)>.19f)continue;
            float d=uv.x*count-slot;
            if(Mathf.Abs(d)>.44f)
            {
                if(whole&&c.z>=.70f&&Mathf.Abs(d)>.62f)return false;
                if(c.z>.65f&&Mathf.Abs(d)<2.0f)mismatch[i]=d;
                continue;
            }
            view.Points[row*(count+1)+slot]=new Peak{Pixel=c,Score=c.z};
            view.Quality+=c.z;
        }
        return !ShiftedEnd(0,3)&&!ShiftedEnd(1,2);

        bool ShiftedEnd(int a,int b)=>Mathf.Abs(mismatch[a])>.58f&&Mathf.Abs(mismatch[b])>.58f&&
            Mathf.Abs(mismatch[a]-mismatch[b])<.32f;
    }

    private bool WrongPhase(View view,KeyNetLayout.Result fit,out bool numbered)
    {
        numbered=false;
        var observedBlack=new bool[count+1];var whiteBack=new bool[count+1];
        var highs=new Vector2[Math.Min(fit.BlackHigh?.Length??0,128)];int n=0;
        for(int i=0;i<highs.Length;i++)if(UV(view.Camera,fit.BlackHigh[i],out var uv)&&uv.y>.13f&&uv.y<.82f)highs[n++]=uv;
        for(int i=0;i<Math.Min(fit.BlackLow?.Length??0,128);i++)
        {
            if(!UV(view.Camera,fit.BlackLow[i],out var lo))continue;
            float best=.19f;int match=-1;
            for(int j=0;j<n;j++)
            {
                float span=(highs[j].x-lo.x)*count;
                if(span<.33f||span>.85f||Mathf.Abs(highs[j].y-lo.y)>.085f)continue;
                float error=Mathf.Abs(span-.57f)+Mathf.Abs(highs[j].y-lo.y);
                if(error<best){best=error;match=j;}
            }
            if(match<0)continue;
            float center=(lo.x+highs[match].x)*.5f*count;
            int s=Mathf.RoundToInt(center);if(s>0&&s<count&&Mathf.Abs(s-center)<.40f)observedBlack[s]=true;
        }
        int nb=0,nw=0;
        foreach(var p in fit.BackGaps??Array.Empty<Vector2>())
        {
            if(!UV(view.Camera,p,out var uv)||Mathf.Abs(uv.y-1)>.19f)continue;
            float x=uv.x*count;int s=Mathf.RoundToInt(x);
            if(s>0&&s<count&&Mathf.Abs(s-x)<.38f)whiteBack[s]=true;
        }
        for(int s=1;s<count;s++){if(observedBlack[s])nb++;if(whiteBack[s])nw++;}
        if((nb<3||nw<2)&&nb+nw<7)return false;
        float zero=Score(0),alternative=Math.Max(Score(-1),Score(1));
        numbered=zero>=.82f && zero>alternative+.12f;
        return zero<.72f && alternative>zero+.20f;
        float Score(int shift)
        {
            int good=0,total=0;
            for(int s=1;s<count;s++)
            {
                int j=s+shift;if(j<=0||j>=count)continue;
                if(observedBlack[s]){total++;if(black[j])good++;}
                if(whiteBack[s]){total++;if(!black[j])good++;}
            }
            return total>0?(float)good/total:0;
        }
    }

    private bool Triangulate(int index,out Mark mark)
    {
        mark=default;int n=0;int row=index/(count+1);float u=(index%(count+1))/(float)count;
        Vector3 expected=current.At(u,row);
        for(int a=0;a<views.Count;a++)
        {
            var pa=views[a].Points[index];if(!pa.Valid)continue;
            for(int b=0;b<a;b++)
            {
                var pb=views[b].Points[index];if(!pb.Valid)continue;
                var ca=views[a].Camera;var cb=views[b].Camera;
                if(!Separate(ca.Origin,cb.Origin,expected)||
                    !PianoWorldFit.TryPoint(ca,pa.Pixel,cb,pb.Pixel,out var point)||
                    (point-expected).sqrMagnitude>.046f*.046f)continue;
                triangulations[n]=point;pairMasks[n++]=(1<<a)|(1<<b);
            }
        }
        if(n<3)return false;
        Vector3 med=default;
        for(int axis=0;axis<3;axis++)
        {
            for(int i=0;i<n;i++)sorted[i]=triangulations[i][axis];
            Array.Sort(sorted,0,n);
            med[axis]=(sorted[(n-1)/2]+sorted[n/2])*.5f;
        }
        Vector3 sum=Vector3.zero;int inliers=0,mask=0;
        for(int i=0;i<n;i++)
        {
            if((triangulations[i]-med).sqrMagnitude>.0075f*.0075f)continue;
            sum+=triangulations[i];inliers++;mask|=pairMasks[i];
        }
        if(inliers*2<=n || inliers<2 || Distinct(mask,expected)<3)return false;
        var world=sum/inliers;
        float quality=0;int rays=0;
        for(int i=0;i<views.Count;i++)if((mask&(1<<i))!=0)
        {
            var peak=views[i].Points[index];
            if((views[i].Camera.Project(world)-peak.Pixel).sqrMagnitude>3.6f*3.6f){mask&=~(1<<i);continue;}
            quality+=peak.Score;rays++;
        }
        if(rays<3||Distinct(mask,world)<3)return false;
        mark=new Mark{Index=index,U=u-.5f,V=row-.5f,World=world,Mask=mask,
            Weight=quality/rays*(u==0||u==1?1.65f:1f)};
        return true;
    }

    private static bool Separate(Vector3 a,Vector3 b,Vector3 at) =>
        (a-b).sqrMagnitude>=.09f*.09f && Vector3.Dot((a-at).normalized,(b-at).normalized)<.995f;

    private int Distinct(int mask,Vector3 at)
    {
        int n=0;
        for(int i=0;i<views.Count;i++)
        {
            if((mask&(1<<i))==0)continue;
            Vector3 p=views[i].Camera.Origin;bool newPose=true;
            for(int j=0;j<n;j++)if(!Separate(p,independent[j],at)){newPose=false;break;}
            if(newPose)independent[n++]=p;
        }
        return n;
    }

    private void Exclude(int mask)
    {
        for(int i=0;i<views.Count;i++)if((mask&(1<<i))!=0)
        {
            Vector3 p=views[i].Camera.Origin;
            if(exclusions.Exists(v=>(v-p).sqrMagnitude<.020f*.020f))continue;
            if(exclusions.Count>=96){exclusionsFull=true;return;}
            exclusions.Add(p);
        }
    }

    private bool Distributed(Bed? fitted)
    {
        int nf=0,nb=0;
        float frontMin=1,frontMax=-1,backMin=1,backMax=-1;
        foreach(var m in marks)
        {
            if(fitted.HasValue&&(fitted.Value.At(m.U+.5f,m.V+.5f)-m.World).sqrMagnitude>.008f*.008f)continue;
            float u=m.U+.5f;
            if(m.V<0){nf++;frontMin=Math.Min(frontMin,u);frontMax=Math.Max(frontMax,u);}
            else {nb++;backMin=Math.Min(backMin,u);backMax=Math.Max(backMax,u);}
        }
        return nf>=Math.Max(4,Math.Min(8,count/6)) && nb>=Math.Min(3,Math.Max(2,count/8)) &&
            frontMin<=.26f && frontMax>=.74f && frontMax-frontMin>=.55f &&
            backMin<=.42f && backMax>=.58f && backMax-backMin>=.36f;
    }

    // Joint signed 3D fit, with one vote per physical landmark irrespective of how
    // many camera pairs saw it. U is the measured seam's fixed white-key identity,
    // V the physical front/rear rail. Both spans and their orientations are free.
    private bool Fit(out Bed fitted,out int contributors)
    {
        fitted=current;contributors=0;
        for(int pass=0;pass<4;pass++)
        {
            float a=0,b=0,c=0,d=0,e=0,f=0;
            Vector3 r0=default,r1=default,r2=default;
            foreach(var m in marks)
            {
                float error=Vector3.Distance(fitted.At(m.U+.5f,m.V+.5f),m.World);
                if(pass>=2&&error>.012f)continue;
                float w=m.Weight*Mathf.Min(1,(pass==0?.010f:.0035f)/Mathf.Max(.0001f,error));
                a+=w;b+=w*m.U;c+=w*m.V;d+=w*m.U*m.U;e+=w*m.U*m.V;f+=w*m.V*m.V;
                r0+=w*m.World;r1+=w*m.U*m.World;r2+=w*m.V*m.World;
            }
            float aa=d*f-e*e,ab=c*e-b*f,ac=b*e-c*d,dd=a*f-c*c,de=b*c-a*e,ff=a*d-b*b;
            float det=a*aa+b*ab+c*ac;
            if(!(det>.0001f))return false;
            fitted.Center=(aa*r0+ab*r1+ac*r2)/det;
            fitted.Across=(ab*r0+dd*r1+de*r2)/det;
            fitted.Depth=(ac*r0+de*r1+ff*r2)/det;
            // A rigid keyboard does not shear. Preserve measured depth length along
            // its perpendicular projection rather than fitting two independent rails.
            fitted.Depth=Vector3.ProjectOnPlane(fitted.Depth,fitted.Across.normalized);
        }
        if(!Distributed(fitted))return false;
        int inliers=0;
        foreach(var m in marks)
        {
            if((fitted.At(m.U+.5f,m.V+.5f)-m.World).sqrMagnitude>.008f*.008f)continue;
            contributors|=m.Mask;inliers++;
        }
        return 3*inliers>=2*marks.Count;
    }

    private float Reprojection(Bed bed)
    {
        float sum=0,weight=0;
        foreach(var m in marks)
        {
            if((m.World-bed.At(m.U+.5f,m.V+.5f)).sqrMagnitude>.065f*.065f)return float.PositiveInfinity;
            Vector3 w=bed.At(m.U+.5f,m.V+.5f);
            float loss=0;int n=0;
            for(int i=0;i<views.Count;i++)if((m.Mask&(1<<i))!=0)
            {
                Vector2 p=views[i].Camera.Project(w);
                if(float.IsNaN(p.x)||float.IsInfinity(p.x))return float.PositiveInfinity;
                loss+=Mathf.Min(18,Vector2.Distance(p,views[i].Points[m.Index].Pixel));n++;
            }
            if(n==0)continue;
            sum+=m.Weight*loss/n;weight+=m.Weight;
        }
        return weight>0?sum/weight:float.PositiveInfinity;
    }

    private bool Physical(Bed fit)
    {
        float span=original.Across.magnitude,depth=original.Depth.magnitude,pitch=span/count;
        float w=fit.Across.magnitude/span,h=fit.Depth.magnitude/depth;
        if(!(w>=.962f&&w<=1.038f&&h>=.82f&&h<=1.18f)||
           Vector3.Dot(fit.Across.normalized,original.Across.normalized)<.997f ||
           Vector3.Dot(fit.Depth.normalized,original.Depth.normalized)<.99f)return false;
        Vector3 normal=Vector3.Cross(original.Depth,original.Across).normalized;
        for(int i=0;i<4;i++)
        {
            float u=i%2,v=i/2;
            Vector3 delta=fit.At(u,v)-original.At(u,v);
            if(delta.sqrMagnitude>.044f*.044f||Mathf.Abs(Vector3.Dot(delta,normal))>.030f||
               Mathf.Abs(Vector3.Dot(delta,original.Across.normalized))>.44f*pitch)return false;
        }
        return true;
    }

    private static float Distance(Bed a,Bed b)
    {
        float largest=0;
        for(int i=0;i<4;i++)largest=Mathf.Max(largest,(a.At(i%2,i/2)-b.At(i%2,i/2)).sqrMagnitude);
        return Mathf.Sqrt(largest);
    }
}
