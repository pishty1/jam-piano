// Independent synthetic camera rays through known physical white seams, black feet and raised tops.
using System;
using System.Collections.Generic;
using UnityEngine;

class KeyFusionCheck
{
    const int Count=8;
    const float Width=.188f, Depth=.153f, TrueHeight=.0165f;
    static readonly Vector3 Origin=new Vector3(-.094f,.73f,.14f);
    static readonly PianoSegmenter.Result Template=PianoSegmenter.Layout(Count,60);
    static readonly int[] BlackIndex={-1,1,3,-1,6,8,10,-1,-1};
    static void Check(bool condition,string name){if(!condition)throw new Exception(name);}
    static float Front(int s)=>s/(float)Count+(s%2==0?-.105f:.09f)/Count;
    static float Lip(int s)=>.046f+.009f*Mathf.Sin(s*.7f);
    static float Back(int s)=>s/(float)Count+.13f/Count;
    static Vector2[] Top(int s)
    {
        var p=Template.Keys[BlackIndex[s]].Polygon;
        float shift=(s%2==0?.058f:-.038f)/Count;
        return new[] {new Vector2(p[0].x+shift,p[0].y+.028f),new Vector2(p[1].x+shift,p[1].y+.035f),
            new Vector2(p[2].x+.065f/Count,.977f),new Vector2(p[3].x+.065f/Count,.980f)};
    }
    static Vector2[] Base(int s)
    {
        var p=Top(s);
        return new[]{new Vector2(p[0].x-.009f/Count,p[0].y-.025f),new Vector2(p[1].x+.009f/Count,p[1].y-.025f)};
    }
    static Vector3 World(Vector2 p,float h)=>Origin+new Vector3(Width*p.x,h,Depth*p.y);
    static PianoCameraView Eye(float lateral)
    {
        Vector3 at=new Vector3(lateral,1.27f,-.29f);
        Vector3 f=(World(new Vector2(.5f,.5f),0)-at).normalized;
        Vector3 r=Vector3.Cross(Vector3.up,f).normalized;
        return new PianoCameraView(1280,960,DateTime.UtcNow,at,r,Vector3.Cross(f,r),f,new Vector2(-.84f,-.65f),new Vector2(.84f,.65f));
    }
    static PianoSweep.Placement Placement()=>new PianoSweep.Placement { Lowest=60, WhiteCount=Count,
        Corners=new[]{World(Vector2.zero,0),World(Vector2.right,0),World(Vector2.one,0),World(Vector2.up,0)} };

    static KeyNetLayout.Result Detect(PianoCameraView view,int first,int last,float wrong=0,float pixelJitter=.12f)
    {
        var lists=new List<Vector2>[8]; for(int i=0;i<8;i++)lists[i]=new List<Vector2>();
        int seq=0;
        void Add(int channel,Vector2 uv,float h)
        {
            uv.x+=wrong/Count;
            Vector2 p=view.Project(World(uv,h));
            // 0.12 pixel jitter at 1280x960 with deterministic direction differences across the lenses.
            p.x+=pixelJitter*Mathf.Sin(++seq*1.91f+view.Origin.x*15);
            p.y+=.92f*pixelJitter*Mathf.Cos(seq*.76f-view.Origin.x*22);
            lists[channel].Add(p);
        }
        for(int s=first;s<=last;s++)
        {
            Add(0,new Vector2(Front(s),Lip(s)),0);
            if(BlackIndex[s]<0) {Add(1,new Vector2(Back(s),.968f),0);continue;}
            var top=Top(s);var foot=Base(s);
            Add(2,foot[0],0);Add(3,foot[1],0);Add(4,top[0],TrueHeight);Add(5,top[1],TrueHeight);
            Add(6,top[3],TrueHeight);Add(7,top[2],TrueHeight);
        }
        return new KeyNetLayout.Result { Presence=.98f,FrontGaps=lists[0].ToArray(),BackGaps=lists[1].ToArray(),
            BlackLow=lists[2].ToArray(),BlackHigh=lists[3].ToArray(),BlackTopLow=lists[4].ToArray(),BlackTopHigh=lists[5].ToArray(),
            BlackBackLow=lists[6].ToArray(),BlackBackHigh=lists[7].ToArray() };
    }

    static float Rms(PianoSegmenter.Result map)
    {
        int n=0,w=0; float squared=0;
        void Compare(Vector2 a,Vector2 b)
        {var delta=a-b;squared+=delta.x*delta.x*Width*Width+delta.y*delta.y*Depth*Depth;n++;}
        for(int i=0;i<map.Keys.Length;i++)
        {
            var key=map.Keys[i];
            if(!key.IsBlack){
                if(w>0)Compare(key.Polygon[0],new Vector2(Front(w),Lip(w)));
                if(w+1<Count&&BlackIndex[w+1]<0)Compare(key.Polygon[2],new Vector2(Back(w+1),.968f));
                w++; continue;
            }
            var top=Top(w);
            for(int j=0;j<4;j++)Compare(key.Polygon[j],top[j]);
            var foot=Base(w);
            for(int j=0;j<2;j++)Compare(key.FrontBase==null?key.Polygon[j]:key.FrontBase[j],foot[j]);
        }
        return 1000*Mathf.Sqrt(squared/n);
    }

    static void ShortLipGaps()
    {
        Vector2 Corner(PianoSegmenter.Result map,int seam)
        {
            int w=0;
            foreach(var key in map.Keys)
                if(!key.IsBlack && w++==seam)return key.Polygon[0];
            throw new Exception("Missing white key");
        }
        PianoSegmenter.Result Scan(int first,int last,bool disagrees=false,bool contrary=false,bool disjoint=false)
        {
            var estimator=new PianoKeyFusion(Placement(),Template);
            PianoSegmenter.Result output=null;int index=0;
            foreach(float x in new[]{-.30f,-.21f,-.12f,-.03f,.06f,.15f,.24f,.33f})
            {
                var eye=Eye(x);var d=Detect(eye,1,7);var gaps=new List<Vector2>();
                for(int s=1;s<=7;s++)
                {
                    if(s>=first && s<=last) {
                        if(contrary && index==0)gaps.Add(eye.Project(World(new Vector2(Front(s),-.038f),0)));
                        continue;
                    }
                    if(disjoint && ((s==first-1 && index>=4)||(s==last+1 && index<4)))continue;
                    gaps.Add(disagrees && s==last+1 ? eye.Project(World(new Vector2(Front(s),-.021f),0)) : d.FrontGaps[s-1]);
                }
                d.FrontGaps=gaps.ToArray();d.BackGaps=null;
                if(contrary&&index==0)d.FrontGapScores=Array.ConvertAll(d.FrontGaps,p=>.92f);
                if(estimator.Observe(eye,d,out var next))output=next;
                index++;
            }
            Check(output!=null,"Missing gap fixture");
            Check(estimator.RefinedSeams==7-(last-first+1)&&output.FoundWhiteSeams==estimator.RefinedSeams,
                "Inferred front edges cannot increase evidence counts");
            for(int s=first;s<=last;s++) Check(!output.MeasuredSeams[s],"Missing seam must stay inferred");
            return output;
        }
        foreach(int n in new[]{1,2})
        {
            int first=4,last=first+n-1;var map=Scan(first,last);
            Vector2 a=Corner(map,first-1),b=Corner(map,last+1);
            for(int s=first;s<=last;s++)
            {
                Vector2 hit=Corner(map,s);
                float expected=Mathf.Lerp(a.y,b.y,(hit.x-a.x)/(b.x-a.x));
                Check(Mathf.Abs(hit.y-expected)*Depth<.00005f&&hit.x==s/(float)Count,"Fill depth while retaining original X");
            }
            Check(Mathf.Abs(a.y-Lip(first-1))*Depth<.0003f&&Mathf.Abs(b.y-Lip(last+1))*Depth<.0003f,
                "Measured neighbours stay unchanged");
        }
        Check(Corner(Scan(3,5),4).y==0,"Three-slot hole stays open");
        Check(Corner(Scan(1,1),1).y==0,"No extrapolation at an unsupported end");
        Check(Corner(Scan(4,4,disagrees:true),4).y==0,"Front rails with different depths are not joined");
        Check(Corner(Scan(4,4,contrary:true),4).y==0,"Conflicting local measurement keeps prior edge");
        Check(Corner(Scan(4,4,disjoint:true),4).y==0,"No overlapping reliable views");
    }

    static void ScanCoverage()
    {
        var fusion = new PianoKeyFusion(Placement(), Template);
        var eye = Eye(-.16f);
        var empty = fusion.GetCoverage(eye);
        Check(empty.HasTarget && empty.SeenWhites == 0 && empty.CoveredWhites == 0, "A template cannot supply scan coverage");
        var stereo = new PianoKeyFusion(Placement(), Template);
        for (int i = 0; i < 12; i++)
        {
            var lens = Eye(i % 2 == 0 ? -.032f : .032f);
            stereo.Observe(lens, Detect(lens, 1, Count-1), out _);
        }
        Check(stereo.GetCoverage(Eye(0)).CoveredWhites == 0, "A stationary stereo pair cannot finish a section");
        var still=new PianoKeyFusion(Placement(),Template);
        var middle=World(new Vector2(.5f,.5f),0);
        for(int i=0;i<120;i++)
        {
            var lens=GuidedView(middle,i%2==0?-.032f:.032f,.25*i,false,.05f*Mathf.Sin(i*.23f));
            still.Observe(lens,Detect(lens,1,Count-1),out _);
            var rotated=still.GetCoverage(lens);
            Check(rotated.CoveredWhites==0 && rotated.Advice!=PianoScanCoverage.Action.Complete,
                "Rotating a stationary stereo pair cannot supply the missing parallax");
        }
        foreach (float previousSide in new[] { -.15f, .15f })
        {
            var oneSide = new PianoKeyFusion(Placement(), Template);
            var previous = Eye(previousSide);
            oneSide.Observe(previous, Detect(previous, 1, Count-1), out _);
            var request = oneSide.GetCoverage(Eye(0));
            Check(previousSide * request.MoveDirection.x < 0, "Lean toward a fresh angle for the bracketed keys");
        }
        var grazing = new PianoCameraView(1280, 960, eye.Timestamp, new Vector3(0, Origin.y + .08f, -.6f),
            Vector3.right, Vector3.up, Vector3.forward, new Vector2(-1,-.8f), new Vector2(1,.8f));
        var lowView = new PianoKeyFusion(Placement(), Template).GetCoverage(grazing);
        Check(lowView.Advice == PianoScanCoverage.Action.MoveUp && lowView.MoveDirection.y > .9f,
            "A shallow view needs a higher viewpoint");
        for (int i = 0; i < 12; i++) fusion.Observe(eye, Detect(eye, 1, 4), out _);
        var same = fusion.GetCoverage(eye);
        Check(same.SeenWhites > 0 && same.SeenWhites < Count && same.CoveredWhites == 0,
            "One repeated position sees some keys and supplies no multi-angle coverage");

        void Visit(float lateral, int first, int last)
        {
            eye = Eye(lateral);
            var detection = Detect(eye, first, last);
            var corners = Placement().Corners;
            detection.PeakCorners = new Vector3[4];
            for (int i = 0; i < corners.Length; i++)
                if ((i == 0 || i == 3) ? first == 1 : last == Count-1)
                {
                    var pixel = eye.Project(corners[i]);
                    detection.PeakCorners[i] = new Vector3(pixel.x, pixel.y, .96f);
                }
            fusion.Observe(eye, detection, out _);
        }
        foreach (float x in new[] { -.30f, -.16f, 0f, .16f, .30f }) Visit(x, 1, 4);
        var partial = fusion.GetCoverage(eye);
        Check(partial.CoveredWhites > 0 && partial.CoveredWhites < Count && partial.HasTarget &&
            partial.LastWhite >= 4, "Highlight a section that still needs views");
        Check(partial.FirstWhite >= 0 && partial.LastWhite < Count && partial.FirstWhite <= partial.LastWhite,
            "Bracket stays within the physical keyboard");
        var right = Vector3.Cross(Vector3.up, eye.Forward).normalized;
        var away = new PianoCameraView(eye.Width, eye.Height, eye.Timestamp, eye.Origin, -right, Vector3.Cross(eye.Forward, right),
            -eye.Forward, new Vector2(-.84f,-.65f), new Vector2(.84f,.65f));
        Check(fusion.GetCoverage(away).Advice == PianoScanCoverage.Action.Look, "Off-screen keys need a look prompt");

        foreach (float x in new[] { -.30f, -.16f, 0f, .16f, .30f }) Visit(x, 1, Count-1);
        var complete = fusion.GetCoverage(eye);
        Check(!complete.HasTarget && complete.CoveredWhites == Count &&
            complete.Advice == PianoScanCoverage.Action.Complete, "Clear the bracket when all areas have angular coverage");
    }

    static PianoCameraView GuidedView(Vector3 focus, float side, double seconds, bool lookAway=false, float pan=0, float halfField=.32f)
    {
        var at=focus+new Vector3(side,.43f,-.43f);
        var forward=(focus+Vector3.right*pan-at).normalized;
        if(lookAway)forward=-forward;
        var right=Vector3.Cross(Vector3.up,forward).normalized;
        return new PianoCameraView(1280,960,new DateTime(2026,1,1).AddSeconds(seconds),at,right,
            Vector3.Cross(forward,right),forward,new Vector2(-halfField,-.26f),new Vector2(halfField,.26f));
    }

    // A full-size board whose front seams and black feet are visible. The rear rail and
    // raised black corners are occluded everywhere. No key can meet the full evidence test.
    static void IncompleteScanPass()
    {
        const int whites=52;
        PianoCameraView Capture(Vector3 focus,float side,double t,bool away=false,float pan=0) =>
            GuidedView(focus,side,t,away,pan,.15f);
        var origin=new Vector3(-.611f,.72f,.10f);
        var span=Vector3.right*1.222f;var depth=Vector3.forward*.146f;
        var nominal=PianoSegmenter.Layout(whites,21);
        PianoSweep.Placement Place(float correction)
        {
            var a=origin+Vector3.forward*correction;
            return new PianoSweep.Placement{Lowest=21,WhiteCount=whites,Corners=new[]{a,a+span,a+span+depth,a+depth}};
        }
        KeyNetLayout.Result Occluded(PianoCameraView view)
        {
            var front=new List<Vector2>();var low=new List<Vector2>();var high=new List<Vector2>();
            void See(List<Vector2> points,Vector2 uv)
            {
                // A completely obscured middle section cannot be retired using passive detections.
                if(uv.x>=.36f && uv.x<=.56f)return;
                var px=view.Project(origin+uv.x*span+uv.y*depth);
                if(view.Contains(px))points.Add(px);
            }
            int white=0;
            foreach(var key in nominal.Keys)
            {
                if(key.IsBlack){See(low,key.Polygon[0]);See(high,key.Polygon[1]);}
                else {if(white>0)See(front,new Vector2(white/(float)whites,0));white++;}
            }
            return new KeyNetLayout.Result{Presence=.98f,FrontGaps=front.ToArray(),BlackLow=low.ToArray(),BlackHigh=high.ToArray()};
        }
        var estimator=new PianoKeyFusion(Place(0),nominal);
        estimator.ContinueCoveragePass(null);
        var focus=origin+.5f*(span+depth);double time=0;
        var request=estimator.GetCoverage(Capture(focus,0,time));
        for(int i=0;i<120;i++)
        {
            var away=Capture(request.TargetCenter,0,time+=.5,true);
            estimator.Observe(away,new KeyNetLayout.Result(),out _);
            request=estimator.GetCoverage(away);
            Check(request.HasTarget && request.Advice==PianoScanCoverage.Action.Look &&
                request.CoveredWhites==0,"Elapsed time looking away cannot discharge a scan pass");
        }

        // Pose translations from the two lenses plus panning supply no valid broad-baseline
        // evidence. The request timer is deliberately paused while the user is practising.
        var fixedPoint=request.TargetCenter;
        for(int i=0;i<180;i++)
        {
            var lens=Capture(fixedPoint,i%2==0?-.032f:.032f,time+=.3,false,.04f*Mathf.Sin(i*.1f));
            estimator.Observe(lens,Occluded(lens),out _);
            request=estimator.GetCoverage(lens,false);
            Check(request.CoveredWhites==0,"Two eyes, many rotations and elapsed time cannot corroborate geometry");
        }
        request=estimator.GetCoverage(Capture(fixedPoint,0,time+=.25));
        Check(request.HasTarget,"Pausing scan guidance must leave a pass to finish");

        var requestedWhites=new bool[whites];
        int exposures=0, corrections=0;
        float[] sides={0,-.19f,0,.19f};
        var recent=new Queue<KeyValuePair<PianoCameraView,KeyNetLayout.Result>>();
        for(;exposures<1800 && request.HasTarget;exposures++)
        {
            for(int w=request.FirstWhite;w<=request.LastWhite;w++)requestedWhites[w]=true;
            // Look directly at the requested section, allow several exposures at each pose,
            // then move by more than the stereo baseline. The missing features stay missing.
            var lens=Capture(request.TargetCenter,sides[(exposures/6)%sides.Length],time+=.35);
            var partial=Occluded(lens);
            estimator.Observe(lens,partial,out _);
            recent.Enqueue(new KeyValuePair<PianoCameraView,KeyNetLayout.Result>(lens,partial));
            if(recent.Count>24)recent.Dequeue();
            if(exposures>0 && exposures%32==0)
            {
                var rebuilt=new PianoKeyFusion(Place((++corrections%2)*.002f),nominal);
                rebuilt.ContinueCoveragePass(estimator);
                foreach(var pair in recent)rebuilt.Observe(pair.Key,pair.Value,out _);
                estimator=rebuilt;
            }
            request=estimator.GetCoverage(lens);
            Check(request.CoveredWhites==0,"Attempted views must not fabricate complete key measurements");
        }
        Check(Array.TrueForAll(requestedWhites,v=>v),"The pass should offer every unresolved keyboard area");
        Check(!request.HasTarget && request.Advice==PianoScanCoverage.Action.FinishedPass &&
            request.SeenWhites>0 && request.CoveredWhites==0,"Exhausted partial coverage should end honestly");
        for(int i=0;i<36;i++)
        {
            var lens=Capture(focus,.2f*Mathf.Sin(i),time+=.5);
            estimator.Observe(lens,Occluded(lens),out _);
            Check(estimator.GetCoverage(lens).Advice==PianoScanCoverage.Action.FinishedPass,
                "New exposures of the same occluded board must not restart guidance");
        }
        // Surface registration can rebuild the estimator even after the last visible prompt.
        var corrected=new PianoKeyFusion(Place(.002f),nominal);
        corrected.ContinueCoveragePass(estimator);
        var inherited=corrected.GetCoverage(Capture(focus,0,time+=.5));
        Check(inherited.Advice==PianoScanCoverage.Action.FinishedPass && !inherited.HasTarget,
            "Small pose correction restarted an already attempted pass");
        Check(inherited.CoveredWhites==0 && inherited.SeenWhites==0,
            "Pass bookkeeping must not promote old observations into fresh geometry");
        var newScan=new PianoKeyFusion(Place(.002f),nominal);
        Check(newScan.GetCoverage(Capture(focus,0,time)).HasTarget,"A genuine rescan must start a fresh pass");
        Console.WriteLine($"Occluded 88-key fixture finished its pass after {exposures} prompted exposures; " +
            $"{corrections} placement updates, {request.SeenWhites}/{whites} white keys seen, {request.CoveredWhites}/{whites} fully measured.");
    }

    static void UnseenAreaIsStillRequested()
    {
        const int whites=Count;
        Vector3 across=Vector3.right*Width, back=Vector3.forward*Depth;
        var fusion=new PianoKeyFusion(Placement(),Template);
        double time=0;
        var first=fusion.GetCoverage(GuidedView(Origin+.21f*across+.5f*back,0,time,false,0,.102f));
        Check(first.TotalWhites==whites,"Wrong keyboard for the missed-area fixture");
        var requested=first;
        var blank=new KeyNetLayout.Result();
        PianoScanCoverage.Snapshot Expose(Vector3 focus)
        {
            var view=GuidedView(focus,0,time+=.30,false,0,.102f);
            fusion.Observe(view,blank,out _);
            return fusion.GetCoverage(view);
        }
        for(int i=0;i<100 && first.FirstWhite==requested.FirstWhite;i++) requested=Expose(first.TargetCenter);
        Check(requested.HasTarget && requested.FirstWhite!=first.FirstWhite,
            "Repeated, fruitless visits to the first area should offer the other area");
        int awaiting=requested.FirstWhite;
        for(int i=0;i<100;i++) requested=Expose(first.TargetCenter);
        Check(requested.HasTarget && requested.FirstWhite==awaiting &&
            requested.Advice==PianoScanCoverage.Action.Look,
            "Looking only at the previous section cannot retire the unvisited section");
        int exposures=0;
        while(requested.HasTarget && exposures++<240) requested=Expose(requested.TargetCenter);
        Check(requested.Advice==PianoScanCoverage.Action.FinishedPass && requested.SeenWhites==0 &&
            requested.CoveredWhites==0,"Scanning each featureless section should stop the guidance, with no invented observations");
        foreach(float side in new[]{-.28f,-.14f,0f,.14f,.28f})
        {
            var view=GuidedView(Origin+.5f*(across+back),side,time+=.5);
            fusion.Observe(view,Detect(view,1,Count-1),out _);
            requested=fusion.GetCoverage(view);
        }
        Check(requested.Advice==PianoScanCoverage.Action.Complete && requested.CoveredWhites==whites &&
            !requested.HasTarget,"Later usable observations should upgrade a finished partial pass to measured coverage");
    }

    static void Main()
    {
        ShortLipGaps();
        ScanCoverage();
        IncompleteScanPass();
        UnseenAreaIsStillRequested();
        var initial=PianoSegmenter.Layout(Count,60);
        float before=Rms(initial);
        var fusion=new PianoKeyFusion(Placement(),initial);
        initial.Keys[0].Midi=72;initial.Keys[0].Polygon[0]=new Vector2(-1,-1);
        var first=Eye(-.19f);
        for(int i=0;i<8;i++)
            Check(!fusion.Observe(first,Detect(first,1,4),out _),"Repeated pose cannot triangulate");
        Check(fusion.AcceptedViews==1,"Only one independent viewpoint");
        var none=new KeyNetLayout.Result{Fresh=true,Whole=true,Presence=1,WhiteKeys=52,LowestPitchClass=9};
        Check(!fusion.Observe(Eye(.17f),none,out _),"Reject different fitted keyboard");
        var assumed=new KeyNetLayout.Result{Presence=.99f,Fresh=true,WhiteKeys=Count,LowestPitchClass=0,
            Confidence=1,Keys=new KeyNetLayout.Key[13]};
        Check(!fusion.Observe(Eye(.17f),assumed,out _) && fusion.AcceptedViews==1,"No votes from templates");

        PianoSegmenter.Result latest=null;
        foreach(float x in new[]{-.09f,.04f,.17f,.28f}){
            var eye=Eye(x);
            if(fusion.Observe(eye,Detect(eye,1,4),out var next))latest=next;
        }
        Check(latest!=null && fusion.RefinedSeams==4 && fusion.RefinedBlackKeys==3,"Partial left coverage");
        Check(latest.Keys[0].Midi==60 && latest.Keys[0].Polygon[0]==Vector2.zero,"Independent initial snapshot");
        Check(latest.Keys[10].MeasuredHeight==0 && !latest.Keys[10].Observed,"Occluded key retains prior geometry");

        foreach(float x in new[]{-.19f,-.09f,.04f,.17f,.28f}){
            var eye=Eye(x);if(fusion.Observe(eye,Detect(eye,4,7),out var next))latest=next;
        }
        Check(fusion.RefinedSeams==7 && fusion.RefinedBlackKeys==5,"Combined coverage");
        // Key faces are independent of the disposable render snapshot.
        float height=latest.Keys[1].MeasuredHeight;
        Check(Math.Abs(height-TrueHeight)<.0015f,"Height from independent top rays: "+height);
        float after=Rms(latest);
        Check(after<.85f && after<before*.5f,"World-space landmark improvement");
        Check(Math.Abs(latest.Keys[0].Polygon[1].y-Lip(1))*Depth<.001f &&
            latest.Keys[0].Polygon[1]==latest.Keys[2].Polygon[0],"Shared front lip follows measured depth");
        for(int s=1;s<Count;s++)if(BlackIndex[s]>=0)
        {
            int i=BlackIndex[s]; var key=latest.Keys[i];var left=latest.Keys[i-1].Polygon; var right=latest.Keys[i+1].Polygon;
            Check(key.FrontBase!=null && left[3]==key.FrontBase[0]&&right[right.Length-2]==key.FrontBase[1],"Joined front face and notches");
            Check(key.Polygon[0].x < key.Polygon[1].x && left[1].x>left[0].x,"Positive key width");
        }
        float frozen=latest.Keys[0].Polygon[1].x;
        foreach(float x in new[]{-.34f,-.26f,.40f}) {
            var eye=Eye(x);if(fusion.Observe(eye,Detect(eye,1,7,-.22f),out var next))latest=next;
        }
        Check(Math.Abs(latest.Keys[0].Polygon[1].x-frozen)<.02f/Count,"Contradictory views cannot flip an accepted seam");
        var shadow=Detect(Eye(.49f),1,7);
        shadow.BlackLow=shadow.BlackHigh=shadow.BlackTopLow=shadow.BlackTopHigh=shadow.BlackBackLow=shadow.BlackBackHigh=null;
        int accepted=fusion.AcceptedViews;
        Check(!fusion.Observe(Eye(.49f),shadow,out _)&&fusion.AcceptedViews==accepted,"Isolated seam-like pattern rejected");
        var occluded = new PianoKeyFusion(Placement(),Template);
        foreach(float x in new[]{-.18f,-.06f,.08f,.21f}){
            var eye=Eye(x);var d=Detect(eye,1,7);
            // Competing peaks from the true front lip and a nearby occluder in every frame.
            // The ambiguous seam must remain inferred even when other keys are clear.
            var competing=new List<Vector2>(d.FrontGaps);
            competing.Add(eye.Project(World(new Vector2(Front(1),Lip(1)-.067f),0)));
            d.FrontGaps=competing.ToArray();
            if(occluded.Observe(eye,d,out var next))latest=next;
        }
        Check(Math.Abs(latest.Keys[0].Polygon[1].y)<.0001f&&!latest.MeasuredSeams[1],"Ambiguous front-lip depth stays inferred");
        var clearer=new PianoKeyFusion(Placement(),Template);
        var weak=Detect(first,1,7,-.20f);
        weak.FrontGapScores=Array.ConvertAll(weak.FrontGaps,p=>.35f);
        var strong=Detect(first,1,7);
        strong.FrontGapScores=Array.ConvertAll(strong.FrontGaps,p=>.92f);
        clearer.Observe(first,weak,out _);
        Check(!clearer.Observe(first,strong,out _) && clearer.AcceptedViews==1,"Strong repeat is one independent view");
        foreach(float x in new[]{-.08f,.06f}){
            var eye=Eye(x);if(clearer.Observe(eye,Detect(eye,1,7),out var next))latest=next;
        }
        Check(latest.MeasuredSeams[1],"Improved same-angle score replaces the erroneous first reading");
        var noisy=new PianoKeyFusion(Placement(),Template);
        foreach(float x in new[]{-.21f,-.13f,-.045f,.045f,.13f,.22f,.31f,.40f}){
            var eye=Eye(x);if(noisy.Observe(eye,Detect(eye,1,7,0,1.15f),out var next))latest=next;
        }
        float noisyError=Rms(latest);
        Check(noisy.RefinedSeams>=6&&noisy.RefinedBlackKeys>=4&&noisyError<before*.60f,"Refinement under pixel-scale detection noise");
        Console.WriteLine($"Key fusion RMS {before:F3} mm -> {after:F3} mm at 0.12px jitter, {noisyError:F3} mm at 1.15px jitter. Black height {height*1000:F2} mm for a 16.50 mm surface.");
    }
}
