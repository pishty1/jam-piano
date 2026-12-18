using System;
using UnityEngine;
using Black = KeyNetKeyMap.Black;
using Feature = PianoScanCoverage.Landmark;

// Multi-view refinement of a numbered, fixed keyboard. Only raw model peaks can vote.
// Fixed-size independent ray samples are retained per physical landmark or pair.
public sealed class PianoKeyFusion
{
    private const int Capacity = 10;
    private const float NominalLift = PianoOverlay.BlackHeight;
    private enum Channel { FrontGap, RearGap, BaseLow, BaseHigh, TopLow, TopHigh, RearLow, RearHigh, Count }

    private struct Peak
    {
        public Vector2 UV, Slope;
        public float Score;
        public bool Ambiguous;
        public bool Valid => Score > 0 && !Ambiguous;
    }

    private struct Pair
    {
        // UV positions and slopes of two (low/high) rays. Slopes are change in UV per metre of lift.
        public Vector4 UV, Slope;
        public float Weight;
        public Vector3 Origin;
    }

    private sealed class Track
    {
        public readonly Pair[] Samples = new Pair[Capacity];
        public int Count;
        public bool Fitted;
        public Vector4 Mean, Slope;
        public float Height, HeightError;
    }

    private readonly KeyNetKeyMap.Board board;
    private readonly PianoSegmenter.Result initial;
    private readonly int count;
    private readonly float width, depth, pitch;
    private readonly int[] white, black;
    private readonly float[] front, rear, frontLip, rearLip;
    private readonly Black[] shapes;
    private readonly Track[,] tracks;
    private readonly Peak[,] peaks;
    private readonly PianoScanCoverage coverage;
    private readonly PianoEdgeRefinement imageEdges;
    private bool publishRestoredEdges;
    private readonly Vector3[] acceptedOrigins=new Vector3[96];
    public int AcceptedViews { get; private set; }
    public int RefinedSeams { get; private set; }
    public int RefinedBlackKeys { get; private set; }

    public static PianoSegmenter.Result CopyMap(PianoSegmenter.Result source)
    {
        var copy = new PianoSegmenter.Result {
            Confidence = source.Confidence, HasImageEvidence = source.HasImageEvidence, FoundWhiteSeams = source.FoundWhiteSeams,
            FoundBlackKeys = source.FoundBlackKeys, Status = source.Status, BlackParallaxCorrected = source.BlackParallaxCorrected,
            MeasuredSeams = source.MeasuredSeams == null ? null : (bool[])source.MeasuredSeams.Clone(),
            Keys = new PianoSegmenter.Key[source.Keys.Length]
        };
        for (int i = 0; i < copy.Keys.Length; i++)
        {
            var k = source.Keys[i];
            copy.Keys[i] = new PianoSegmenter.Key { Midi=k.Midi, IsBlack=k.IsBlack, Center=k.Center,
                Observed=k.Observed, TipMeasured=k.TipMeasured, MeasuredHeight=k.MeasuredHeight,
                FrontBase=k.FrontBase == null ? null : (Vector2[])k.FrontBase.Clone(), Polygon=(Vector2[])k.Polygon.Clone() };
        }
        return copy;
    }

    public PianoKeyFusion(PianoSweep.Placement placement, PianoSegmenter.Result initial)
    {
        this.initial = CopyMap(initial);
        count = placement.WhiteCount;
        Vector3[] c = placement.Corners;
        var b = new KeyNetKeyMap.Board { Origin=c[0], Across=c[1]-c[0], Depth=c[3]-c[0] };
        b.Normal = Vector3.Cross(b.Depth,b.Across).normalized;
        board = b;
        width = b.Across.magnitude; depth = b.Depth.magnitude; pitch=width/count;
        if (count < 2 || count > 75 || pitch < .009f || pitch > .045f || depth < .05f || depth > .35f)
            throw new ArgumentException("Invalid piano bounds for multi-view refinement.");
        white=new int[count]; black=new int[count+1]; front=new float[count+1]; rear=new float[count+1];
        frontLip=new float[count+1];rearLip=new float[count+1];
        for(int i=0;i<=count;i++)rearLip[i]=1;
        shapes=new Black[count+1]; tracks=new Track[(int)Feature.Count,count+1]; peaks=new Peak[(int)Channel.Count,count+1];
        for (int s=0;s<=count;s++) black[s]=-1;
        int w=0;
        for (int i=0;i<this.initial.Keys.Length;i++)
        {
            var key=this.initial.Keys[i];
            // The output geometry uses physical key order even if the display MIDI register has shifted.
            key.Midi=placement.Lowest+i;
            if (key.IsBlack) { black[w]=i; shapes[w]=new Black(key.Polygon); continue; }
            white[w]=i; front[w]=key.Polygon[0].x;frontLip[w]=key.Polygon[0].y;
            frontLip[w+1]=key.Polygon[1].y;
            w++;
        }
        if (w != count) throw new ArgumentException("Piano map key count disagrees with the placement.");
        coverage=new PianoScanCoverage(board,black,Capacity);
        imageEdges=new PianoEdgeRefinement(board,white,black,this.initial);
        var firstWhite=this.initial.Keys[white[0]].Polygon;
        var lastWhite=this.initial.Keys[white[count-1]].Polygon;
        front[count]=lastWhite[1].x;
        rear[0]=firstWhite[firstWhite.Length-1].x;rearLip[0]=firstWhite[firstWhite.Length-1].y;
        rear[count]=lastWhite[2].x;rearLip[count]=lastWhite[2].y;
        for (int s=1;s<count;s++)
        {
            // At black keys continue the existing shared front seam through the notch cut.
            // This preserves the original topology wherever this pass receives no evidence.
            Vector2 end=this.initial.Keys[white[s-1]].Polygon[2];
            if(black[s]<0){rear[s]=end.x;rearLip[s]=end.y;}
            else rear[s]=front[s]+(end.x-front[s])*(1-frontLip[s])/Mathf.Max(.04f,end.y-frontLip[s]);
        }
    }

    public PianoScanCoverage.Snapshot GetCoverage(PianoCameraView view,bool guideActive=true) =>
        coverage.Select(view,guideActive);

    public void ContinueCoveragePass(PianoKeyFusion previous)
    {
        if(previous!=null && initial.Keys[0].Midi==previous.initial.Keys[0].Midi)
        {
            coverage.ContinuePass(previous.coverage);
            imageEdges.Continue(previous.imageEdges);
            publishRestoredEdges=imageEdges.HasOffsets;
        }
    }

    public PianoEdgeRefinement.RegionFit GetEdgeFit(int firstWhite,int lastWhite) =>
        imageEdges.Region(firstWhite,lastWhite,out _);

    public bool ObserveEdges(PianoCameraFrame frame,KeyNetLayout.Result detection,out PianoSegmenter.Result map, byte[] teed=null)
    {
        bool changed=imageEdges.Observe(frame,detection,teed)||publishRestoredEdges;
        publishRestoredEdges=false;
        map=changed?Assemble(true):null;
        imageEdges.FinishExposure();
        for(int b=0;b<coverage.ContourBandCount;b++)
        {
            coverage.GetContourBand(b,out int first,out int last);
            var fit=imageEdges.Region(first,last,out bool fresh);
            if(fresh)coverage.ReportContourResidual(first,last,fit.ResidualPitch,fit.ResidualPixels,
                fit.IndependentViews,fit.ComparedEdges);
        }
        return changed;
    }

    public bool Observe(PianoCameraView view, KeyNetLayout.Result detection, out PianoSegmenter.Result map)
    {
        map=null;
        if (detection==null || !(detection.Presence>=.60f) ||
            (detection.Fresh && detection.Whole && (detection.WhiteKeys!=count ||
             detection.LowestPitchClass!=initial.Keys[0].Midi%12))) return false;
        coverage.BeginExposure();
        Array.Clear(peaks,0,peaks.Length);
        Read(Channel.FrontGap,detection.FrontGaps,detection.FrontGapScores);
        Read(Channel.RearGap,detection.BackGaps,detection.BackGapScores);
        Read(Channel.BaseLow,detection.BlackLow,detection.BlackLowScores);
        Read(Channel.BaseHigh,detection.BlackHigh,detection.BlackHighScores);
        Read(Channel.TopLow,detection.BlackTopLow,detection.BlackTopLowScores);
        Read(Channel.TopHigh,detection.BlackTopHigh,detection.BlackTopHighScores);
        Read(Channel.RearLow,detection.BlackBackLow,detection.BlackBackLowScores);
        Read(Channel.RearHigh,detection.BlackBackHigh,detection.BlackBackHighScores);
        if(detection.PeakCorners!=null && detection.PeakCorners.Length==4)
        {
            End(detection.PeakCorners[0],0,false);End(detection.PeakCorners[1],count,false);
            End(detection.PeakCorners[2],count,true);End(detection.PeakCorners[3],0,true);
        }
        bool accepted=false, changed=false;
        for (int s=0;s<=count;s++)
        {
            // Require local keyboard context. A lone shadow or fingertip cannot vote.
            int covered=0; bool hasBlack=false, hasWhite=false;
            for (int j=Math.Max(1,s-3);j<=Math.Min(count-1,s+3);j++)
            {
                bool gap=Valid(Channel.FrontGap,j)||Valid(Channel.RearGap,j);
                bool pair=ValidPair(Channel.BaseLow,j)||ValidPair(Channel.TopLow,j)||ValidPair(Channel.RearLow,j);
                if(gap||pair) covered++;
                hasWhite|=gap; hasBlack|=pair;
            }
            if (covered<3 || !hasWhite || !hasBlack) continue;
            Vote(Feature.FrontGap,Channel.FrontGap,Channel.FrontGap,s);
            if (black[s]<0) Vote(Feature.RearGap,Channel.RearGap,Channel.RearGap,s);
            else
            {
                Vote(Feature.Base,Channel.BaseLow,Channel.BaseHigh,s);
                Vote(Feature.Top,Channel.TopLow,Channel.TopHigh,s);
                Vote(Feature.Rear,Channel.RearLow,Channel.RearHigh,s);
            }
        }
        coverage.RecordUsefulViews(view);
        if(accepted) RecordView(view.Origin);
        if(!changed) return false;
        imageEdges.SetModel(Assemble(false));
        map=Assemble(true);
        publishRestoredEdges=false;
        return true;

        void End(Vector3 p,int slot,bool atRear)
        {
            if(!(p.z>=.40f && p.z<=1.001f) || !board.TryPoint(view,p,0,out Vector2 uv) ||
                Mathf.Abs(uv.x*count-slot)>.30f || Mathf.Abs(uv.y-(atRear?1:0))>.13f) return;
            peaks[(int)(atRear?Channel.RearGap:Channel.FrontGap),slot]=new Peak{UV=uv,Score=p.z};
        }

        void Read(Channel channel,Vector2[] pixels,float[] scores)
        {
            if(pixels==null) return;
            bool frontGap=channel==Channel.FrontGap, rearGap=channel==Channel.RearGap;
            bool seam=frontGap||rearGap;
            bool top=channel>=Channel.TopLow;
            bool atRear=rearGap||channel>=Channel.RearLow;
            bool low=channel==Channel.BaseLow||channel==Channel.TopLow||channel==Channel.RearLow;
            float lift=top?NominalLift:0;
            int n=Math.Min(256,pixels.Length);
            for(int i=0;i<n;i++)
            {
                float score=scores==null || scores.Length!=pixels.Length ? .5f : scores[i];
                if(!(score>=.32f && score<=1.001f) || !board.TryPoint(view,pixels[i],lift,out Vector2 uv)) continue;
                float y=atRear?1:0;
                if((frontGap||atRear) && Mathf.Abs(uv.y-y)>.105f) continue;
                int near=Mathf.RoundToInt(uv.x*count), slot=-1;
                for(int j=Math.Max(1,near-1);j<=Math.Min(count-1,near+1);j++)
                {
                    if ((!seam && black[j]<0) || (rearGap && black[j]>=0)) continue;
                    Black shape=shapes[j];
                    float x=frontGap?front[j]:rearGap?rear[j]:atRear?(low?shape.BackLow:shape.BackHigh):(low?shape.Low.x:shape.High.x);
                    float targetY=seam||atRear?y:(low?shape.Low.y:shape.High.y);
                    if(Mathf.Abs(uv.x-x)>.29f/count || Mathf.Abs(uv.y-targetY)>.17f) continue;
                    if(slot>=0) {slot=-1;break;}
                    slot=j;
                }
                if(slot<0)continue;
                Vector3 world=board.Origin+board.Across*uv.x+board.Depth*uv.y+board.Normal*lift;
                if ((view.Project(world+board.Across/count)-pixels[i]).sqrMagnitude<30.25f)continue;
                var direction=view.RayAt(pixels[i]).direction;
                float vertical=Vector3.Dot(direction,board.Normal);
                Vector2 slope=top?board.Axes(direction/vertical):Vector2.zero;
                ref Peak existing=ref peaks[(int)channel,slot];
                if(existing.Score>0 && (Mathf.Abs(existing.UV.x-uv.x)>.065f/count || Mathf.Abs(existing.UV.y-uv.y)>.035f))
                    existing.Ambiguous=true;
                if(score>existing.Score) {existing.UV=uv;existing.Slope=slope;existing.Score=score;}
            }
        }

        void Vote(Feature feat,Channel lo,Channel hi,int s)
        {
            bool seam=lo==hi;
            if(seam?!Valid(lo,s):!ValidPair(lo,s))return;
            Peak a=peaks[(int)lo,s],b=peaks[(int)hi,s];
            var sample=new Pair{UV=Pack(a.UV,b.UV),Slope=Pack(a.Slope,b.Slope),Weight=Mathf.Min(a.Score,b.Score),Origin=view.Origin};
            Track t=tracks[(int)feat,s]??(tracks[(int)feat,s]=new Track());
            Vector2 mid=(a.UV+b.UV)*.5f;
            Vector3 location=board.Origin+board.Across*mid.x+board.Depth*mid.y;
            coverage.Sighted(s,view.Timestamp);
            if(!Insert(t,sample,location,out bool independent))return;
            accepted|=independent;
            changed|=Estimate(t,feat==Feature.Top||feat==Feature.Rear);
            UpdateCoverage(t,feat,s,location);
        }
    }

    private void UpdateCoverage(Track track,Feature feature,int slot,Vector3 point)
    {
        int support=0;
        bool wide=false;
        // Before a robust fit exists, use a real sample as the reference. Contradictory
        // sightings can count as seen, but cannot complete either a seam or a black key.
        Vector4 anchor=track.Fitted?track.Mean:track.Samples[0].UV;
        for(int i=0;i<track.Count;i++)
        {
            var a=track.Samples[i];
            if(!Agree(anchor,a.UV))continue;
            coverage.SetInlierOrigin(feature,slot,support,a.Origin);
            support++;
            if(wide||!track.Fitted)continue;
            Vector3 ray=(a.Origin-point).normalized;
            for(int j=0;j<i;j++)
            {
                var b=track.Samples[j];
                // A stationary stereo pair, a nod, or straight travel along the same ray
                // cannot certify useful parallax for an individual landmark.
                if((a.Origin-b.Origin).sqrMagnitude>=.105f*.105f && Agree(anchor,b.UV) &&
                   Vector3.Dot(ray,(b.Origin-point).normalized)<.9925f){wide=true;break;}
            }
        }
        bool corroborated=track.Fitted && support>=3 && 3*support>=2*track.Count;
        float quality=corroborated ? (wide?1f:.72f) : support==0?0:support==1?.25f:.5f;
        coverage.Measured(feature,slot,quality,support);
    }

    private bool Valid(Channel c,int s)=>peaks[(int)c,s].Valid;
    private void RecordView(Vector3 origin)
    {
        Vector3 center=board.Origin+.5f*(board.Across+board.Depth);
        Vector3 angle=(origin-center).normalized;
        for(int i=0;i<AcceptedViews;i++)
            if((acceptedOrigins[i]-origin).sqrMagnitude<.035f*.035f ||
               Vector3.Dot((acceptedOrigins[i]-center).normalized,angle)>.9987f)return;
        if(AcceptedViews<acceptedOrigins.Length)acceptedOrigins[AcceptedViews++]=origin;
    }
    private bool ValidPair(Channel c,int s)
    {
        Peak a=peaks[(int)c,s], b=peaks[(int)c+1,s];
        float span=(b.UV.x-a.UV.x)*count;
        return a.Valid&&b.Valid&&span>.29f&&span<.84f&&Mathf.Abs(a.UV.y-b.UV.y)<.075f;
    }
    private static Vector4 Pack(Vector2 a,Vector2 b)=>new Vector4(a.x,a.y,b.x,b.y);
    private Vector4 Metres(Vector4 uv)=>new Vector4(uv.x*width,uv.y*depth,uv.z*width,uv.w*depth);

    private bool Insert(Track t,Pair sample,Vector3 at,out bool independent)
    {
        independent=false;
        Vector3 heading=(sample.Origin-at).normalized;
        int weakest=0, same=-1;
        for(int i=0;i<t.Count;i++)
        {
            Pair old=t.Samples[i];
            if((old.Origin-sample.Origin).sqrMagnitude<.035f*.035f ||
               Vector3.Dot((old.Origin-at).normalized,heading)>.9987f)
            {
                // A new lens pose between two old poses cannot replace one and
                // inadvertently become a second vote for the other.
                if(same>=0)return false;
                same=i;
            }
            if(old.Weight<t.Samples[weakest].Weight)weakest=i;
        }
        if(same>=0)
        {
            // The model's close tracking crop often measures the same angle more
            // clearly than its initial whole-frame search. Keep just the better reading.
            if(sample.Weight<t.Samples[same].Weight+.12f || (t.Fitted&&!Agree(sample.UV,t.Mean)))return false;
            t.Samples[same]=sample;
            return true;
        }
        if(t.Count<Capacity) t.Samples[t.Count++]=sample;
        else if(sample.Weight>t.Samples[weakest].Weight+.08f)t.Samples[weakest]=sample;
        else return false;
        independent=true;
        return true;
    }

    private bool Agree(Vector4 a,Vector4 b)
    {
        Vector4 d=Metres(a-b);
        return Mathf.Max(Mathf.Abs(d.x),Mathf.Abs(d.z))<=.115f*pitch &&
               Mathf.Max(Mathf.Abs(d.y),Mathf.Abs(d.w))<=.0045f;
    }

    private bool Estimate(Track t,bool raised)
    {
        if(t.Count<3)return false;
        int best=0,mask=0;
        float bestCost=float.PositiveInfinity;
        for(int i=0;i<t.Count;i++)
        {
            int support=0,bits=0;
            float cost=0;
            for(int j=0;j<t.Count;j++) if(Agree(t.Samples[i].UV,t.Samples[j].UV))
            {support++;bits|=1<<j;cost+=Metres(t.Samples[i].UV-t.Samples[j].UV).sqrMagnitude;}
            if(support>best || (support==best&&cost<bestCost)){best=support;mask=bits;bestCost=cost;}
        }
        if(best<3 || best*3<t.Count*2)return false;
        Vector4 mean=Vector4.zero, slope=Vector4.zero;
        float weight=0;
        for(int i=0;i<t.Count;i++) if((mask&(1<<i))!=0)
        {
            var p=t.Samples[i];
            mean+=p.UV*p.Weight;slope+=p.Slope*p.Weight;weight+=p.Weight;
        }
        mean/=weight;slope/=weight;
        if(t.Fitted&&!Agree(t.Mean,mean))return false;
        float oldHeight=t.Height;
        if(raised)
        {
            // For each ray, moving its intersection plane up by h changes its UV
            // linearly. Choose h that makes the two real endpoints coincide across views.
            float numerator=0,denominator=0,variance=0;
            for(int i=0;i<t.Count;i++)if((mask&(1<<i))!=0)
            {
                var p=t.Samples[i];
                Vector4 ds=Metres(p.Slope-slope), du=Metres(p.UV-mean);
                numerator+=Vector4.Dot(ds,du);denominator+=ds.sqrMagnitude;variance+=du.sqrMagnitude;
            }
            if(denominator>.10f)
            {
                float delta=-numerator/denominator, h=NominalLift+delta;
                float rms=Mathf.Sqrt(Mathf.Max(0,variance+delta*numerator)/(4*best-5));
                float error=Mathf.Max(.0006f,rms)/Mathf.Sqrt(denominator);
                if(h>=.005f&&h<=.023f&&rms<.002f&&error<=.0025f&&
                   (t.Height<=0 || Mathf.Abs(h-t.Height)<.0035f) &&
                   (t.HeightError<=0 || error<=1.35f*t.HeightError))
                {t.Height=h;t.HeightError=error;}
            }
        }
        bool changed=!t.Fitted||Metres(t.Mean-mean).sqrMagnitude>.00035f*.00035f||
                     Mathf.Abs(t.Height-oldHeight)>.0005f;
        if(changed){t.Mean=mean;t.Slope=slope;t.Fitted=true;}
        return changed;
    }

    private PianoSegmenter.Result Assemble(bool optical)
    {
        var map=CopyMap(initial);
        var f=(float[])front.Clone();var r=(float[])rear.Clone();
        var fy=(float[])frontLip.Clone();var ry=(float[])rearLip.Clone();
        var supportedLip = new bool[count+1];
        var caps=(Black[])shapes.Clone();
        var bases=(Black[])shapes.Clone();
        for(int s=1;s<count;s++)
        {
            if(black[s]<0)continue;
            var originalBase=map.Keys[black[s]].FrontBase;
            if(originalBase!=null){bases[s].Low=originalBase[0];bases[s].High=originalBase[1];}
        }
        if(map.MeasuredSeams==null)map.MeasuredSeams=new bool[count+1];
        RefinedSeams=RefinedBlackKeys=0;
        for(int s=0;s<=count;s++)
        {
            var a=Fitted(Feature.FrontGap,s);var b=Fitted(Feature.RearGap,s);
            if(a==null&&b==null)continue;
            // Each accepted coordinate remains in its own nonoverlapping white-key interval.
            if(a!=null)
            {
                f[s]=Mathf.Clamp(a.Mean.x,(s-.34f)/count,(s+.34f)/count);
                fy[s]=Mathf.Clamp(a.Mean.y,-.12f,.12f);
                supportedLip[s]=true;
            }
            if(b!=null){r[s]=Mathf.Clamp(b.Mean.x,(s-.34f)/count,(s+.34f)/count);ry[s]=Mathf.Clamp(b.Mean.y,.88f,1.12f);}
            map.MeasuredSeams[s]=true;
            if(s>0&&s<count)RefinedSeams++;
        }
        for(int s=1;s<count;s++)
        {
            if(black[s]<0)continue;
            var key=map.Keys[black[s]];
            var baseTrack=Fitted(Feature.Base,s);var topTrack=Fitted(Feature.Top,s);var rearTrack=Fitted(Feature.Rear,s);
            float height=MeasuredHeight(topTrack,rearTrack);
            float delta=(height>0?height:NominalLift)-NominalLift;
            Black top=shapes[s];
            if(topTrack!=null){var p=topTrack.Mean+topTrack.Slope*delta;top.Low=new Vector2(p.x,p.y);top.High=new Vector2(p.z,p.w);}
            else if(baseTrack!=null){top.Low=new Vector2(baseTrack.Mean.x,baseTrack.Mean.y);top.High=new Vector2(baseTrack.Mean.z,baseTrack.Mean.w);}
            if(rearTrack!=null)
            {
                var p=rearTrack.Mean+rearTrack.Slope*delta;top.BackLow=p.x;top.BackHigh=p.z;
                top.BackLowY=Mathf.Clamp(p.y,.88f,1.12f);top.BackHighY=Mathf.Clamp(p.w,.88f,1.12f);
            }
            Black footprint=top;
            if(baseTrack!=null){var p=baseTrack.Mean;footprint.Low=new Vector2(p.x,p.y);footprint.High=new Vector2(p.z,p.w);}
            else if(key.FrontBase!=null){footprint.Low=key.FrontBase[0];footprint.High=key.FrontBase[1];}
            if(!ClearOfNeighbours(top,caps,s)||!ClearOfNeighbours(footprint,bases,s))
            {
                // Black corners and the white front rail have independent observations.
                // Only reject this black update, keeping its known, noncrossing footprint.
                continue;
            }
            if(baseTrack!=null||topTrack!=null||rearTrack!=null){key.Observed=true;RefinedBlackKeys++;}
            if(baseTrack!=null)key.FrontBase=new[]{footprint.Low,footprint.High};
            if(height>0)key.MeasuredHeight=height;
            caps[s]=top;bases[s]=footprint;
            key.Polygon=top.Polygon();
            key.Center=(key.Polygon[0]+key.Polygon[1]+key.Polygon[2]+key.Polygon[3])*.25f;
        }
        InterpolateShortLipGaps(f,fy,supportedLip);
        if(optical)imageEdges.Apply(f,r,fy,caps,bases,map);
        map.FoundWhiteSeams=map.FoundBlackKeys=0;
        for(int i=0;i<count;i++)
        {
            var key=map.Keys[white[i]];
            key.Polygon=KeyNetKeyMap.WhiteOutline(i,f,r,black[i]>=0?bases[i]:(Black?)null,
                black[i+1]>=0?bases[i+1]:(Black?)null,fy,ry);
            key.Center=new Vector2((f[i]+f[i+1])*.5f,Mathf.Lerp((fy[i]+fy[i+1])*.5f,(ry[i]+ry[i+1])*.5f,.17f));
            key.Observed=map.MeasuredSeams[i]||map.MeasuredSeams[i+1];
            if(i>0&&map.MeasuredSeams[i])map.FoundWhiteSeams++;
            if(black[i]>=0&&map.Keys[black[i]].Observed)map.FoundBlackKeys++;
        }
        PianoSegmenter.ClearBlackKeyOpenings(map.Keys);
        map.HasImageEvidence=initial.HasImageEvidence||RefinedSeams+RefinedBlackKeys>0;
        map.Status=$"Refined {RefinedSeams} white seams and {RefinedBlackKeys} black keys from multiple views.";
        return map;

        bool ClearOfNeighbours(Black candidate,Black[] existing,int s)
        {
            float low=Mathf.Min(candidate.Low.x,candidate.BackLow), high=Mathf.Max(candidate.High.x,candidate.BackHigh);
            if(!(candidate.Low.x < candidate.High.x && candidate.BackLow < candidate.BackHigh &&
                candidate.Low.y > Mathf.Max(fy[s-1],fy[s])+.025f && candidate.High.y > Mathf.Max(fy[s],fy[s+1])+.025f &&
                candidate.Low.y < candidate.RearLow.y-.10f && candidate.High.y < candidate.RearHigh.y-.10f &&
                Mathf.Abs(candidate.Low.y-candidate.High.y)<.12f))return false;
            float margin=.025f/count;
            float left=black[s-1]<0 ? Mathf.Max(f[s-1],r[s-1]) : Mathf.Max(existing[s-1].High.x,existing[s-1].BackHigh);
            float right=black[s+1]<0 ? Mathf.Min(f[s+1],r[s+1]) : Mathf.Min(existing[s+1].Low.x,existing[s+1].BackLow);
            return low>left+margin && high<right-margin;
        }
    }

    // Fill only the depth of a missing front edge. A fitted rear seam or a template
    // never counts as a front anchor, and inferred points cannot anchor further gaps.
    private void InterpolateShortLipGaps(float[] x,float[] y,bool[] supported)
    {
        int left=-1;
        for(int right=0;right<=count;right++)
        {
            if(!supported[right])continue;
            int slots=right-left;
            if(left>=0 && slots>=2 && slots<=3 && Mathf.Abs(y[right]-y[left])*depth<=.003f &&
               x[right]>x[left] && (x[right]-x[left])*width<=(slots+.6f)*pitch &&
               SharedLipViews(tracks[(int)Feature.FrontGap,left],tracks[(int)Feature.FrontGap,right]))
            {
                bool consistent=true;
                for(int s=left+1;s<right;s++)
                {
                    float estimate=Mathf.Lerp(y[left],y[right],(x[s]-x[left])/(x[right]-x[left]));
                    if(Mathf.Abs(estimate-y[s])*depth>.018f || x[s]<=x[left] || x[s]>=x[right])
                        consistent=false;
                    var track=tracks[(int)Feature.FrontGap,s];
                    if(track==null)continue;
                    if(track.Fitted) {consistent=false;continue;}
                    // A credible contrary reading or two independent disagreeing sightings
                    // warrant leaving the original edge in place.
                    int contrary=0;
                    for(int j=0;j<track.Count;j++)
                    {
                        var sample=track.Samples[j];
                        if(Mathf.Abs(sample.UV.y-estimate)*depth<=.006f)continue;
                        contrary++;
                        if(sample.Weight>=.68f || contrary>=2)consistent=false;
                    }
                }
                if(consistent)
                    for(int s=left+1;s<right;s++)y[s]=Mathf.Lerp(y[left],y[right],(x[s]-x[left])/(x[right]-x[left]));
            }
            left=right;
        }
    }

    private bool SharedLipViews(Track a,Track b)
    {
        int used=0, shared=0;
        for(int i=0;i<a.Count;i++)
        {
            var p=a.Samples[i];
            if(!Agree(a.Mean,p.UV))continue;
            for(int j=0;j<b.Count;j++)
            {
                var q=b.Samples[j];
                if((used&(1<<j))!=0 || !Agree(b.Mean,q.UV) || (p.Origin-q.Origin).sqrMagnitude>.025f*.025f ||
                   Mathf.Abs(p.UV.y-q.UV.y)*depth>.0045f)continue;
                used|=1<<j;
                if(++shared>=2)return true;
                break;
            }
        }
        return false;
    }

    private Track Fitted(Feature feature,int seam)
    {
        var track=tracks[(int)feature,seam];
        return track!=null&&track.Fitted?track:null;
    }

    private static float MeasuredHeight(Track frontTop,Track backTop)
    {
        float a=frontTop?.Height??0, b=backTop?.Height??0;
        if(a<=0)return b;
        if(b<=0)return a;
        if(Mathf.Abs(a-b)>.0035f)return 0;
        float wa=1/(frontTop.HeightError*frontTop.HeightError), wb=1/(backTop.HeightError*backTop.HeightError);
        return (a*wa+b*wb)/(wa+wb);
    }
}
