using System;
using System.Collections.Generic;
using UnityEngine;
using Feature=PianoOpticalCorrection.Feature;

// Draw independent opaque key solids, then score a deliberately wrong displayed keyboard.
class FitValidationCheck
{
    const int N=8, W=640,H=420;
    const float Width=.188f, Depth=.146f;
    static readonly Vector3 Start=new Vector3(-Width/2,0,0);
    static readonly PianoSweep.Placement Place=new PianoSweep.Placement{WhiteCount=N,Lowest=96,
        Corners=new[]{Start,Start+Vector3.right*Width,Start+new Vector3(Width,0,Depth),Start+Vector3.forward*Depth}};
    static readonly PianoSegmenter.Result Truth=PianoSegmenter.Layout(N,96);
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static PianoCameraView Camera(float side,float z,float focus=0,float field=.47f,float focusDepth=.061f,float height=.42f)
    {
        var origin=new Vector3(side,height,z);var f=(new Vector3(focus,0,focusDepth)-origin).normalized;
        var r=Vector3.Cross(Vector3.up,f).normalized;
        return new PianoCameraView(W,H,new DateTime(2026,1,1),origin,r,Vector3.Cross(f,r),f,
            new Vector2(-field,-field*H/W),new Vector2(field,field*H/W));
    }
    static KeyNetLayout.Result Context(PianoCameraView v)
    {
        var gaps=new List<Vector2>();
        for(int s=1;s<N;s++){var p=v.Project(Start+Vector3.right*(Width*s/N));if(v.Contains(p))gaps.Add(p);}
        var corners=new Vector3[4];
        for(int i=0;i<4;i++){var p=v.Project(Place.Corners[i]);if(v.Contains(p))corners[i]=new Vector3(p.x,p.y,.99f);}
        return new KeyNetLayout.Result{Presence=.99f,FrontGaps=gaps.ToArray(),PeakCorners=corners};
    }
    struct Box{public Vector3 Min,Max; public float FrontSlope;}
    static float Hit(Ray ray,Box box)
    {
        float start=0,end=10;
        for(int i=0;i<3;i++)
        {
            float d=ray.direction[i],o=ray.origin[i];
            if(Math.Abs(d)<1e-7){if(o<box.Min[i]||o>box.Max[i])return 10;continue;}
            float a=(box.Min[i]-o)/d,b=(box.Max[i]-o)/d;
            start=Math.Max(start,Math.Min(a,b));end=Math.Min(end,Math.Max(a,b));
        }
        // Trapezoidal black nose. The foot extends 2.34 mm in front of the shoulder.
        float margin=ray.origin.z-box.Min.z-box.FrontSlope*(ray.origin.y-box.Min.y);
        float dFront=ray.direction.z-box.FrontSlope*ray.direction.y;
        if(Mathf.Abs(dFront)<1e-6f){if(margin<0)return 10;}
        else if(dFront>0)start=Math.Max(start,-margin/dFront);else end=Math.Min(end,-margin/dFront);
        return end>=start?start:10;
    }
    static PianoCameraFrame Image(PianoCameraView v,bool blank=false,int displacedSeam=-1,float physicalSeamShift=0)
    {
        var rgba=new Color32[W*H];var boxes=new List<Box>();
        foreach(var k in Truth.Keys)if(k.IsBlack)
        {
            var p=k.Polygon;boxes.Add(new Box{Min=Start+new Vector3(Width*p[0].x,0,Depth*p[0].y-.00234f),FrontSlope=.18f,
                Max=Start+new Vector3(Width*p[1].x,.013f,Depth*p[2].y)});
        }
        for(int y=0;y<H;y++)for(int x=0;x<W;x++)
        {
            byte tone=26;
            if(!blank)
            {
                var ray=v.RayAt(new Vector2(x,y));float t=-ray.origin.y/ray.direction.y;
                var p=ray.GetPoint(t)-Start;
                if(t>0 && p.z>=0 && p.z<=Depth && p.x>=0 && p.x<=Width)
                {
                    float u=p.x*N/Width;int seam=Mathf.RoundToInt(u);
                    float line=seam+(seam==displacedSeam?physicalSeamShift*N/Width:0);
                    tone=seam>0 && seam<N && Mathf.Abs(u-line)<.032f?(byte)41:(byte)203;
                }
                foreach(var black in boxes)if(Hit(ray,black)<t){tone=18;break;}
            }
            rgba[y*W+x]=new Color32(tone,tone,tone,255);
        }
        return new PianoCameraFrame(rgba,v);
    }
    static PianoOpticalCorrection.Measurement Measurement(PianoFitValidation validator, Feature kind, int slot)
    {
        var hits=Array.FindAll(validator.GetOpticalMeasurements(),m=>m.Kind==kind && m.Slot==slot);
        Check(hits.Length==1 && hits[0].IndependentViews>=2,$"Missing corroborated {kind} on white slot {slot}");
        return hits[0];
    }

    // Independent held-out image ruler. On the middle of an isolated raised black
    // shaft, take the midpoint of the bracketing dark/bright pixels. Compare both
    // outlines to this same pixel, regardless of the validator's pass/fail deadband.
    static Vector2 Shaft(PianoSegmenter.Result map,int slot,bool high,float along,PianoCameraView v,out Vector2 normal)
    {
        int w=0;foreach(var k in map.Keys){
            if(!k.IsBlack){w++;continue;}if(w!=slot)continue;
            var verts=PianoKeySurface.Build(k,Width,Depth,0).Vertices;
            var topA=Start+verts[high?1:0];var topB=Start+verts[high?2:3];
            var footA=Start+verts[high?10:11];var footB=Start+verts[high?18:35];
            var p=v.Project(Vector3.Lerp(topA,topB,along));var d=v.Project(topB)-v.Project(topA);
            normal=new Vector2(d.y,-d.x).normalized;
            if(Vector2.Dot(v.Project(topA+(high?1:-1)*Vector3.right*.003f)-v.Project(topA),normal)<0)normal=-normal;
            var foot=v.Project(Vector3.Lerp(footA,footB,along));
            return Vector2.Dot(foot-p,normal)>0?foot:p;
        }
        throw new Exception("Missing black shaft");
    }

    static void JudgeShafts(PianoSegmenter.Result before,PianoSegmenter.Result after,PianoCameraView[] poses,PianoCameraFrame[] images)
    {
        for(int side=0;side<2;side++)
        {
            var original=new List<float>();var corrected=new List<float>();int used=0;
            for(int i=0;i<poses.Length;i++)
            {
                var v=poses[i];var pixels=images[i].Pixels;int old=original.Count;
                foreach(float along in new[]{.30f,.45f,.60f,.75f})
                {
                    var expected=Shaft(Truth,4,side==1,along,v,out var normal);
                    var a=Shaft(before,4,side==1,along,v,out _);var b=Shaft(after,4,side==1,along,v,out _);
                    bool Light(float t){
                        var at=expected+t*normal;
                        return v.Contains(at) && pixels[Mathf.RoundToInt(at.y)*W+Mathf.RoundToInt(at.x)].r>100;
                    }
                    if(Light(-3.5f)||!Light(3.5f))continue;
                    float low=-3.5f,high=3.5f;for(int k=0;k<7;k++){float mid=(low+high)*.5f;if(Light(mid))high=mid;else low=mid;}
                    var edge=expected+normal*((low+high)*.5f);
                    original.Add(Mathf.Abs(Vector2.Dot(a-edge,normal)));corrected.Add(Mathf.Abs(Vector2.Dot(b-edge,normal)));
                }
                if(original.Count>old)used++;
            }
            Check(used>=3 && original.Count>=8,"Too few visible held-out shaft contours");
            original.Sort();corrected.Sort();float prior=original[original.Count/2],next=corrected[corrected.Count/2];
            Check(next<.83f*prior,$"Held-out black shaft did not improve: {prior:F2} -> {next:F2} px");
            Console.WriteLine($"Held-out black {(side==0?"low":"high")} side, {used} poses and {original.Count} cross-sections: {prior:F2} -> {next:F2} px median.");
        }
    }

    static void NeighbourSolveProvenance()
    {
        var training=Camera(0,-.32f);
        var validator=new PianoFitValidation(Place,Truth);validator.RememberTraining(training);
        var altered=PianoSegmenter.Layout(N,96);
        foreach(var key in altered.Keys)if(!key.IsBlack)
            for(int j=0;j<key.Polygon.Length;j++)
                if(Mathf.Abs(key.Polygon[j].x-1f/N)<.0001f)key.Polygon[j].x+=.0045f/Width;
        var independent=new PianoFitValidation(Place,altered);independent.RememberTraining(training);
        foreach(float x in new[]{-.20f,.07f})
        {
            var right=Camera(x,-.14f,.071f,.12f,.023f);
            validator.Observe(Image(right),Context(right));
        }
        var prior=validator.GetOpticalMeasurements();
        Check(prior.Length>0 && !Array.Exists(prior,m=>m.Kind==Feature.FrontGap && m.Slot==1),
            "The solve should have retained evidence from the opposite cropped end only");
        Check(validator.InvalidateChanged(altered)>0,"Unmeasured feature was not marked as moved");
        foreach(float x in new[]{-.20f,.07f})
        {
            // Same head positions as the treble measurements, panned to the bass.
            var left=Camera(x,-.14f,-.071f,.28f,.023f);var frame=Image(left);var d=Context(left);
            validator.Observe(frame,d);independent.Observe(frame,d);
        }
        Check(Measurement(independent,Feature.FrontGap,1).RequiresCorrection,
            "These views should be physically capable of reading the bass displacement");
        Check(!Array.Exists(validator.GetOpticalMeasurements(),m=>m.Kind==Feature.FrontGap && m.Slot==1),
            "A source camera from another range certified a neighbour moved using its observations");
    }

    static void SignedContours()
    {
        var map=PianoSegmenter.Layout(N,96);int white=0;
        foreach(var key in map.Keys)
        {
            if(key.IsBlack)
            {
                if(white!=4 && white!=5)continue;
                for(int i=0;i<key.Polygon.Length;i++)
                {
                    if(white==4)key.Polygon[i].x-=.0038f/Width;
                    if(white==5 && i<2)key.Polygon[i].y-=.0053f/Depth;
                }
                continue;
            }
            if(white==3)for(int i=0;i<2;i++)key.Polygon[i].y+=.0057f/Depth;
            if(white==7 || white==6)for(int i=0;i<key.Polygon.Length;i++)
                if(Mathf.Abs(key.Polygon[i].x-7f/N)<.0001f)key.Polygon[i].x+=.0044f/Width;
            white++;
        }
        var validator=new PianoFitValidation(Place,map);
        validator.RememberTraining(Camera(0,-.32f));
        var poses=new[]{Camera(-.19f,-.27f),Camera(.20f,-.27f),Camera(-.06f,.035f),Camera(.15f,.0f)};
        var frames=Array.ConvertAll(poses,p=>Image(p));
        for(int i=0;i<poses.Length;i++)validator.Observe(frames[i],Context(poses[i]));
        var front=Measurement(validator,Feature.FrontGap,7);var rear=Measurement(validator,Feature.RearGap,7);
        var lip=Measurement(validator,Feature.Lip,3);var lo=Measurement(validator,Feature.BlackLow,4);
        var hi=Measurement(validator,Feature.BlackHigh,4);var nose=Measurement(validator,Feature.BlackNose,5);
        Check(front.Depth01<.24f && rear.Depth01>.55f && Mathf.Abs(front.Metres+.0044f)<.0012f &&
            Mathf.Abs(rear.Metres+.0044f)<.0012f,"Front and rear white seam displacements have the wrong depth, sign or length");
        Check(Mathf.Abs(lip.Metres+.0057f)<.0014f && Mathf.Abs(nose.Metres-.0053f)<.0015f,
            $"Wrong signed depth at white lip {1000*lip.Metres:F2} or raised black nose {1000*nose.Metres:F2} mm");
        Check(Mathf.Abs(lo.Metres-.0038f)<.0014f && Mathf.Abs(hi.Metres-.0038f)<.0014f,
            $"Opposite black silhouette gradients gave incompatible metric signs: {1000*lo.Metres:F2}/{1000*hi.Metres:F2} mm");
        Check(!Measurement(validator,Feature.FrontGap,1).RequiresCorrection && Math.Abs(Measurement(validator,Feature.FrontGap,1).Metres)<.001f,"A clean shared boundary must remain an aligned control");
        Check(PianoOpticalCorrection.TryApply(Place,map,validator.GetOpticalMeasurements(),out var corrected,out _,out _),
            "Signed evidence did not produce a physical contour correction");
        var beforeMap=new PianoFitValidation(Place,map);
        var afterMap=new PianoFitValidation(Place,corrected);
        foreach(var check in new[]{beforeMap,afterMap})
        {
            check.RememberTraining(Camera(0,-.32f));
            foreach(var pose in poses)check.RememberTraining(pose);
        }
        var judges=new[]{Camera(-.28f,.08f,0,.45f,.06f,.34f),Camera(.32f,.11f,0,.45f,.06f,.34f),
            Camera(0,-.58f,0,.33f,.06f,.27f),Camera(-.16f,.19f,0,.39f,.07f,.42f),
            Camera(.02f,-.14f,0,.27f,.07f,.70f),Camera(.34f,-.10f,0,.38f,.06f,.34f)};
        var judgeImages=Array.ConvertAll(judges,j=>Image(j));
        for(int i=0;i<judges.Length;i++)
        {
            var judge=judges[i];var image=judgeImages[i];var landmarks=Context(judge);
            beforeMap.Observe(image,landmarks);afterMap.Observe(image,landmarks);
        }
        JudgeShafts(map,corrected,judges,judgeImages);
        float oldGap=Mathf.Abs(Measurement(beforeMap,Feature.FrontGap,7).Metres);
        float newGap=Mathf.Abs(Measurement(afterMap,Feature.FrontGap,7).Metres);
        Check(oldGap>.0026f && newGap<.82f*oldGap,$"Held-out white seam did not improve: {oldGap*1000:F2} to {newGap*1000:F2} mm");
        Console.WriteLine($"Held-out white seam: {oldGap*1000:F2} -> {newGap*1000:F2} mm.");
        var unreliable=new PianoFitValidation(Place,Truth);unreliable.RememberTraining(Camera(0,-.32f));
        unreliable.Observe(Image(poses[0],false,7,.0035f),Context(poses[0]));
        unreliable.Observe(Image(poses[1],false,7,.0072f),Context(poses[1]));
        Check(!Array.Exists(unreliable.GetOpticalMeasurements(),m=>m.Kind==Feature.FrontGap && m.Slot==7),"Contradictory metric readings prescribed a movement");
        var grazing=new PianoFitValidation(Place,Truth);grazing.RememberTraining(Camera(0,-.32f));
        foreach(var flat in new[]{Camera(-.19f,-.37f,0,.28f,.04f,.021f),Camera(.21f,-.37f,0,.28f,.04f,.022f)})
            grazing.Observe(Image(flat),Context(flat));
        Check(!Array.Exists(grazing.GetOpticalMeasurements(),m=>m.Kind==Feature.Lip),"A nearly edge-on image supplied a front-lip depth correction");
        int before=validator.Status.CheckedEdges;
        Check(validator.InvalidateChanged(map)==0 && validator.Status.CheckedEdges==before && !validator.HasPendingRepair,
            "Publishing an identical snapshot reopened checked edges");
        int moved=validator.InvalidateChanged(Truth);
        Check(moved>4 && moved<validator.Status.TotalEdges && validator.Status.CheckedEdges>0 && validator.Status.CheckedEdges<before &&
            validator.HasPendingRepair,"Actual contour changes must recheck only moved edges and report their count");
        Check(Array.TrueForAll(validator.GetOpticalMeasurements(),m=>m.Kind!=Feature.BlackNose || m.Slot!=5),
            "Pre-correction measurement leaked into the current geometry revision");
        Check(Math.Abs(Measurement(validator,Feature.FrontGap,1).Metres)<.001f,"Unchanged edges lost their independent observations");
        int restoredCount=validator.Status.CheckedEdges;
        for(int i=0;i<poses.Length;i++)validator.Observe(frames[i],Context(poses[i]));
        Check(validator.Status.CheckedEdges==restoredCount && validator.HasPendingRepair,"Solver contributors certified their own changed geometry");
        var shifted=new PianoSweep.Placement {WhiteCount=N,Lowest=96,Corners=Array.ConvertAll(Place.Corners,p=>p+Vector3.right*.003f)};
        Check(validator.InvalidateChanged(shifted,Truth)==validator.Status.TotalEdges &&
            validator.Status.CheckedEdges==0 && validator.GetOpticalMeasurements().Length==0,"Global placement move left stale measurements");
        Console.WriteLine($"Recovered contour corrections in mm: front/rear {front.Metres*1000:F2}/{rear.Metres*1000:F2}, lip {lip.Metres*1000:F2}, black sides {lo.Metres*1000:F2}/{hi.Metres*1000:F2}, nose {nose.Metres*1000:F2}. {moved} moved contours reopened.");
    }

    static void Main()
    {
        NeighbourSolveProvenance();
        SignedContours();
        var wrong=PianoSegmenter.Layout(N,96);
        foreach(var key in wrong.Keys)if(!key.IsBlack)
            for(int i=0;i<key.Polygon.Length;i++)if(Math.Abs(key.Polygon[i].x-7f/N)<.0001f)key.Polygon[i].x+=.20f/N;
        var v=new PianoFitValidation(Place,wrong);
        var train=Camera(0,-.32f);v.RememberTraining(train,Context(train));
        // Mutating the source after freeze must not leak into the independent prediction.
        foreach(var k in wrong.Keys)if(!k.IsBlack)for(int i=0;i<k.Polygon.Length;i++)k.Polygon[i]=Vector2.zero;
        foreach(var lens in new[]{train,Camera(.032f,-.32f),Camera(-.032f,-.32f),Camera(0,-.32f,.055f)})
        {
            var result=v.Observe(Image(lens),Context(lens));
            Check(result.NeedsNewAngle && result.CheckedEdges==0,"Training, two eyes or panning became held-out evidence");
        }
        var prompt=v.Status;
        Check(prompt.MoveDirection.magnitude>=.14f && prompt.MoveDirection.magnitude<=.33f,
            "Reachable non-stereo move missing for a known training pose");
        var a=Camera(-.19f,-.27f);var b=Camera(.20f,-.27f);
        var fa=Image(a);var fb=Image(b);var da=Context(a);var db=Context(b);
        var guide=new PianoFitValidation(Place,Truth);guide.RememberTraining(train);
        guide.GuideFrom(train,7);
        Check(guide.Status.FirstWhite==4 && guide.Status.TargetInView && guide.Status.NeedsNewAngle &&
            !guide.Status.NoSuggestedAngle && guide.Status.MoveDirection.magnitude>=.14f &&
            guide.Status.CheckedEdges==0 && guide.GetFailedNotes().Length==0,
            "Initial training snapshot must point from the suspect treble range to a fresh angle without scoring it");
        var unseen=Camera(.12f,-.25f,1.5f,.08f);
        guide.GuideFrom(unseen,7);
        Check(!guide.Status.TargetInView && !guide.Status.NoSuggestedAngle && !guide.Status.NeedsNewAngle,
            "An unseen target should request framing, not an unreachable angle");
        guide.GuideFrom(a,7);guide.GuideFrom(b,7);guide.GuideFrom(a,7);
        Check(guide.Status.FirstWhite==4 && guide.Status.TargetInView && !guide.Status.NeedsNewAngle &&
            !guide.Status.NoSuggestedAngle && guide.Status.CheckedEdges==0,"Pose-only previews changed independent evidence");
        var reference=new PianoFitValidation(Place,Truth);reference.RememberTraining(train);
        var plainFirst=reference.Observe(fa,da);var guidedFirst=guide.Observe(fa,da);
        Check(guidedFirst.CheckedEdges==plainFirst.CheckedEdges && guidedFirst.FirstWhite==4 && guidedFirst.TargetCheckedEdges==0 && guidedFirst.TargetTotalEdges>0,
            "A guide pose voted, changed observed visits, or suppressed a new independent frame");
        Check(guide.Observe(fb,db).CheckedEdges==reference.Observe(fb,db).CheckedEdges &&
            guide.Status.CheckedEdges>0,"Previewing held-out images' poses invalidated their subsequent optical checks");

        var dense=new PianoFitValidation(Place,Truth);
        // Cover all seated, nearby directions with prior training poses, including raises and diagonals.
        for(int x=-3;x<=3;x++)for(int y=0;y<=3;y++)for(int z=0;z<=3;z++)
            dense.RememberTraining(Camera(.10f*x,-.32f-.10f*z,height:.42f+.10f*y));
        dense.GuideFrom(train,7);
        Check(dense.Status.FirstWhite==4 && dense.Status.TargetInView && dense.Status.NeedsNewAngle &&
            dense.Status.NoSuggestedAngle && dense.Status.MoveDirection.sqrMagnitude==0 && !dense.Status.Complete,
            "A centered range surrounded by prior poses must offer deferral without inventing a direction");
        dense.DeferSection(7);dense.GuideFrom(train);
        Check(dense.Status.FirstWhite==0 && dense.Status.CheckedEdges==0,"Deferral repeated or approved the saturated range");
        dense.DeferSection(0);dense.GuideFrom(train);
        Check(dense.Status.NoMoreTargets && !dense.Status.NoSuggestedAngle && !dense.Status.TargetInView && !dense.Status.Passed,
            "An exhausted, unchecked pass must not present a movement prompt or report a pass");
        var blank=v.Observe(Image(a,true),da);
        Check(blank.LowObservability && blank.CheckedEdges==0 && v.GetFailedNotes().Length==0,"Uniform pixels became a pass/fail");
        v.Observe(fa,da,true);
        v.Observe(fb,db);
        Check(v.GetFailedNotes().Length==0 && v.Status.CheckedEdges==0,"Played-motion frame counted as an independent view");
        var result2=v.Observe(fa,da);
        int[] notes=v.GetFailedNotes();
        Check(Array.IndexOf(notes,107)>=0 && Array.IndexOf(notes,108)>=0,"B7/C8 shifted seam not localized");
        Check(Array.TrueForAll(notes,n=>n==107 || n==108),"Failed note list expanded beyond the planted B7/C8 defect");
        Check(result2.FailedLowMidi==107 && result2.FailedHighMidi==108 && result2.WorstPixels>2.5f,
            "Strongest error should identify the actual white-key pair");
        Check(result2.CheckedEdges>10 && result2.CheckedWhites>0,"Evidence for unchanged neighbouring keys was lost");
        var before=result2.CheckedEdges;
        v.InvalidateNotes(107,108,Truth);
        Check(v.Status.HasPendingRepair && v.HasPendingRepair && v.Status.FirstWhite==4,
            "Repair must prioritize the affected treble range before unrelated unfinished keys");
        Check(v.GetFailedNotes().Length==0 && v.Status.CheckedEdges>0 && v.Status.CheckedEdges<before,
            "Local repair must preserve independent verdicts elsewhere");
        v.Observe(fa,da);v.Observe(fb,db);
        Check(v.Status.CheckedEdges<before,"Old validation poses certified the correction");
        var fromAbove=Camera(-.06f,.035f);var otherAbove=Camera(.15f,.0f);
        v.Observe(Image(fromAbove),Context(fromAbove));
        v.Observe(Image(otherAbove),Context(otherAbove));
        Check(!v.HasPendingRepair && v.Status.CheckedEdges>=before && v.GetFailedNotes().Length==0,
            "Fresh angles did not validate the repaired seam");

        var withheld=new PianoFitValidation(Place,Truth);withheld.RememberTraining(train);
        var partialLeft=Camera(-.20f,-.14f,-.071f,.12f,.023f);
        var partialLeft2=Camera(.07f,-.14f,-.071f,.12f,.023f);
        var partialRight=Camera(.20f,-.14f,.071f,.12f,.023f);
        var partialRight2=Camera(-.07f,-.14f,.071f,.12f,.023f);
        foreach(var eye in new[]{partialLeft,partialLeft2})withheld.Observe(Image(eye),Context(eye));
        int leftEdges=withheld.Status.CheckedEdges;
        Check(leftEdges>0 && leftEdges<withheld.Status.TotalEdges,$"Cropped region needs a partial verdict ({leftEdges}/{withheld.Status.TotalEdges})");
        foreach(var eye in new[]{partialRight,partialRight2})withheld.Observe(Image(eye),Context(eye));
        Check(withheld.Status.CheckedEdges>leftEdges && withheld.GetFailedNotes().Length==0,
            "Different regions could not use their own fresh camera pairs");
        var deferred=new PianoFitValidation(Place,Truth);deferred.RememberTraining(train);
        deferred.DeferSection(0);Check(deferred.Status.FirstWhite==4,"Deferring the bass end did not offer the treble range");
        deferred.DeferSection(7);
        Check(deferred.Status.NoMoreTargets && !deferred.Status.Complete && !deferred.Status.Passed &&
            deferred.Status.CheckedEdges==0 && deferred.Status.CheckedWhites==0,"Skipped areas became observed");
        deferred.InvalidateNotes(107,108,Truth);
        Check(!deferred.Status.NoMoreTargets && deferred.Status.FirstWhite==4,"Local recheck revived the unrelated skipped range");
        Check(deferred.HasPendingRepair,"Reopened range lacks a repair obligation");
        deferred.DeferSection(7);
        Check(!deferred.HasPendingRepair && !deferred.Status.Passed,"Skipping a repair must release the obligation without a pass");
        var pristine=new PianoFitValidation(Place,Truth);pristine.RememberTraining(train);
        foreach(var eye in new[]{a,b,fromAbove,otherAbove})pristine.Observe(Image(eye),Context(eye));
        Check(pristine.Status.Complete && pristine.Status.Passed && pristine.Status.NoMoreTargets &&
            pristine.Status.CheckedWhites==N && pristine.Status.CheckedEdges==pristine.Status.TotalEdges,
            "Independent views of aligned, observable geometry did not complete the whole board");
        var crop=Camera(-.23f,-.10f,-.075f,.14f);
        var clipped=new PianoFitValidation(Place,Truth);clipped.RememberTraining(train);
        clipped.Observe(Image(crop),Context(crop));
        Check(!clipped.Status.Complete && clipped.Status.CheckedWhites<N,"A cropped exposure validated unseen keys");
        Console.WriteLine($"Frozen-map holdout located MIDI {result2.FailedLowMidi}/{result2.FailedHighMidi} at {result2.WorstPixels:F1}px; " +
            $"{before}/{result2.TotalEdges} independent edge verdicts. Repeats, training, moving keys, low contrast and local invalidation passed.");
    }
}
