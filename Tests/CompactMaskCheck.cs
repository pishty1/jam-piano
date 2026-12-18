#if JAM_MARKERLESS_HOST
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

static partial class GeometricRegistrationCheck
{
    internal static void PartialBlackSides()
    {
        var fit=new PianoBlackSideFit();
        var when=new DateTime(2026,1,1);
        var reading=new PianoBlackSideFit.Reading { Time=when, Visible=1, Ray=Vector3.up,
            Offset=new Vector2(.004f,0), Slope=Vector2.zero };
        Check(!fit.Confirm(reading,out _,out _) && fit.NeedsRepeat,"Single exposure moved a black side");
        Check(!fit.Confirm(reading,out _,out _),"Duplicate exposure certified a side");
        reading.Time=when.AddSeconds(1);
        Check(fit.Confirm(reading,out var move,out float lift) && move.x>.0035f && move.y==0 && lift==0,
            "Visible grounded edge waited for the occluded side or moved it");
        fit.Rebase(move,lift);
        reading.Offset=Vector2.zero;reading.Time=when.AddSeconds(2);
        Check(!fit.Confirm(reading,out _,out _),"A converged edge moved again");

        fit.Clear();reading.Visible=2;reading.Offset=new Vector2(0,-.004f);reading.Slope=new Vector2(0,.65f);
        fit.Confirm(reading,out _,out _);reading.Time=when.AddSeconds(3);
        Check(!fit.Confirm(reading,out _,out _),"Height ambiguity moved an isolated far silhouette");
        fit.Clear();reading.Visible=3;reading.Slope=new Vector2(.05f,0);reading.Offset=new Vector2(.0035f,-.003f);
        fit.Confirm(reading,out _,out _);reading.Time=when.AddSeconds(4);
        Check(fit.Confirm(reading,out move,out lift) && move.x>.0025f && move.y<-.0025f && lift==0,
            "Confirmed opposing sides did not tighten the footprint");
        fit.Clear();
        // Four partial views expose alternate silhouettes. A fifth, full view
        // independently tests both lateral sides and the shared physical height.
        var lateral=new Vector2(-.002f,.0025f);
        const float heightError=.003f;
        PianoBlackSideFit.Reading Side(int i,int visible,Vector2 slope)
        {
            float angle=(i-2)*.14f;
            return new PianoBlackSideFit.Reading{Visible=visible,Time=when.AddSeconds(10+i),
                Origin=new Vector3(.09f*i,.4f,0),Ray=new Vector3(Mathf.Sin(angle),Mathf.Cos(angle),0),
                Slope=slope,Offset=lateral+slope*heightError};
        }
        fit.Confirm(Side(0,1,new Vector2(-.7f,0)),out _,out _);
        fit.Confirm(Side(1,2,new Vector2(0,.7f)),out _,out _);
        fit.Confirm(Side(2,1,Vector2.zero),out _,out _);
        fit.Confirm(Side(3,2,Vector2.zero),out _,out _);
        var full=Side(4,3,new Vector2(.5f,0));
        Check(fit.Confirm(full,out move,out lift) && (lateral-move).magnitude<.0001f &&
            Mathf.Abs(lift-heightError)<.0001f,"Partial angles did not recover width and height on the fresh view");
        Console.WriteLine("Independent visible side, duplicate exposure, converged stop, ambiguous height and oversized footprint passed.");
    }

    internal static void OversizedFootprint()
    {
        var seed=PianoKeyFusion.CopyMap(Map);
        int index=Array.FindIndex(seed.Keys,k=>k.Midi==66);
        var key=seed.Keys[index];
        float grow=.0028f/Width;
        var low=seed.Keys[index-1].Polygon;
        var high=seed.Keys[index+1].Polygon;
        for(int side=0;side<2;side++)
        {
            var outward=Vector2.right*((side==0?-1:1)*grow);
            key.Polygon[side]+=outward;
            key.Polygon[3-side]+=outward;
            if(key.FrontBase!=null)key.FrontBase[side]+=outward;
            if(side==0){low[3]+=outward;low[4]+=outward;}
            else {high[high.Length-2]+=outward;high[high.Length-3]+=outward;}
        }
        using var teed=new PianoTeedModel(File.ReadAllBytes("Assets/Resources/TeedPreview.bytes"));
        using var masks=new PianoKeyMasks(File.ReadAllBytes("Assets/Resources/PianoKeyMasks.bytes"),seed);
        var sampling=new PianoTeedSampler(teed);
        var fitter=new PianoLiveBlackTips(seed);
        var latest=seed;
        var support=new bool[Count+1];
        support[seed.Keys.Take(index).Count(k=>!k.IsBlack)]=true;
        int revisions=0;
        for(int step=0;step<6;step++)
        {
            var frame=Render(View(-.12f,step*12,.75f),Vector3.zero);
            var heat=sampling.Measure(frame,true);
            Check(heat!=null && masks.Measure(frame,Corners),"Missing fixed-view image evidence");
            if(!fitter.ObserveSides(frame,Corners,null,heat,masks,out var next,support))continue;
            Check(step>0,"Single mask changed key width");
            latest=next;revisions++;
        }
        float Span(PianoSegmenter.Result map)=>Width*(map.Keys[index].Polygon[1].x-map.Keys[index].Polygon[0].x);
        var final=latest.Keys[index];
        float before=Span(seed)-Span(Map),after=Mathf.Abs(Span(latest)-Span(Map));
        Check(revisions>0 && after<before*.55f && final.MeasuredHeight==key.MeasuredHeight,"Fixed view failed to tighten oversized sides");
        for(int n=0;n<seed.Keys.Length;n++)
        {
            if(n==index)continue;
            var initial=seed.Keys[n].Polygon;var fitted=latest.Keys[n].Polygon;
            for(int v=0;v<fitted.Length;v++)
            {
                if(n==index-1 && (v==3 || v==4) || n==index+1 && (v==fitted.Length-2 || v==fitted.Length-3))continue;
                Check(initial[v]==fitted[v],"Side repair moved a protected seam, front or remote key");
            }
        }
        var judge=View(.19f,130,.85f);
        float Error(PianoSegmenter.Result candidate)
        {
            var mesh=PianoKeySurface.Build(candidate.Keys[index],Width,Depth,0);
            var truth=PianoKeySurface.Build(Map.Keys[index],Width,Depth,0);
            Vector2 Pixel(Vector3 v)=>judge.Project(Corners[0]+X*v.x+Y*v.y+Z*v.z);
            float sum=0;
            for(int j=0;j<4;j++)sum+=Vector2.Distance(Pixel(mesh.Vertices[j]),Pixel(truth.Vertices[j]));
            return sum/4;
        }
        Check(Error(latest)<.6f*Error(seed),"Tightened width failed at the unused angle");
        Console.WriteLine($"Oversized F#4, stationary fit {revisions} revisions: width error {before*1000:F2} -> {after*1000:F2} mm, unused-view cap {Error(seed):F2} -> {Error(latest):F2} px. White fronts and gaps unchanged.");
    }

    internal static void ContinuousBlackRepairs()
    {
        var seed=PianoKeyFusion.CopyMap(Map);
        int sharp=Array.FindIndex(seed.Keys,k=>k.Midi==66), tip=Array.FindIndex(seed.Keys,k=>k.Midi==82);
        // Leave the cap straddling its white-key seam after displacement.
        var shift=Vector2.left*(.0035f/Width);
        var key=seed.Keys[sharp];
        for(int i=0;i<4;i++)key.Polygon[i]+=shift;
        key.Center+=shift;
        var l=seed.Keys[sharp-1].Polygon;var r=seed.Keys[sharp+1].Polygon;
        l[3]+=shift;l[4]+=shift;r[r.Length-2]+=shift;r[r.Length-3]+=shift;
        if(key.FrontBase!=null)for(int i=0;i<2;i++)key.FrontBase[i]+=shift;
        // Lengthen only the nose and keep its white notches watertight.
        var foot=Vector2.down*(.011f/Depth);
        key=seed.Keys[tip];key.Polygon[0]+=foot;key.Polygon[1]+=foot;
        key.Center+=foot*.5f;
        if(key.FrontBase!=null)for(int i=0;i<2;i++)key.FrontBase[i]+=foot;
        l=seed.Keys[tip-1].Polygon;r=seed.Keys[tip+1].Polygon;
        l[2]+=foot;l[3]+=foot;r[r.Length-1]+=foot;r[r.Length-2]+=foot;
        // Several adjacent white fronts are wrong in the same frames as the black keys.
        var whites=Array.FindAll(seed.Keys,k=>!k.IsBlack);
        for(int i=1;i<whites.Length;i++)
        {
            if(whites[i].Midi<60 || whites[i].Midi>77)continue;
            var front=Vector2.down*(.0045f/Depth);
            whites[i].Polygon[0]+=front;
            whites[i-1].Polygon[1]+=front;
        }
        Check(PianoKeySurface.CheckMap(seed,Corners),"Bad seed in continuous-fit fixture");
        using var teed=new PianoTeedModel(File.ReadAllBytes("Assets/Resources/TeedPreview.bytes"));
        using var scanner=new PianoMarkerlessScan(new PianoKeyboardAnchor{Seed=Corners,Display=Corners,Whites=Count},
            seed,teed,File.ReadAllBytes("Assets/Resources/PianoKeyMasks.bytes"));
        var measure=typeof(PianoMarkerlessScan).GetMethod("Measure",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
        var latest=seed;int revisions=0,combined=0;var angles=new[]{-.20f,-.20f,.20f,-.06f,.31f,.06f,-.20f,.20f,-.06f,.31f,.06f};
        var judge=View(.13f,400,.86f);
        float Error(PianoSegmenter.Result fit,int index,int a,int b)
        {
            Vector2 Project(Vector3 v)=>judge.Project(Corners[0]+X*v.x+Y*v.y+Z*v.z);
            var kp=PianoKeySurface.Build(fit.Keys[index],Width,Depth,0);
            var actual=PianoKeySurface.Build(Map.Keys[index],Width,Depth,0);
            return .5f*(Vector2.Distance(Project(kp.Vertices[a]),Project(actual.Vertices[a]))+
                Vector2.Distance(Project(kp.Vertices[b]),Project(actual.Vertices[b])));
        }
        for(int i=0;i<angles.Length;i++)
        {
            var frame=Render(View(angles[i],i*50,.8f),Vector3.zero);
            var report=measure.Invoke(scanner,new object[]{frame,Corners,null});
            T Get<T>(string field)=>(T)report.GetType().GetField(field).GetValue(report);
            var next=Get<PianoSegmenter.Result>("Map");
            if(next!=null)latest=next;
            int steps=Get<int>("BlackTipEdits")+Get<int>("BlackSideEdits");
            if(steps>0)revisions++;
            if(steps>0&&Get<bool>("WhiteChanged"))combined++;
        }
        float sideBefore=Error(seed,sharp,0,1),sideAfter=Error(latest,sharp,0,1);
        float tipBefore=Error(seed,tip,10,11),tipAfter=Error(latest,tip,10,11);
        Console.WriteLine($"Continuous scanner, held-out F#4 sides {sideBefore:F2} -> {sideAfter:F2} px, A#5 foot {tipBefore:F2} -> {tipAfter:F2} px; {revisions} black revisions, {combined} concurrent white repairs.");
        Check(combined>0,"A white-key repair starved black-key updates");
        Check(revisions>=2 && sideAfter<sideBefore*.65f && tipAfter<tipBefore*.6f,"Displaced black sides or front failed to converge");

        using var manual = new PianoMarkerlessScan(new PianoKeyboardAnchor{Seed=Corners,Display=Corners,Whites=Count},
            seed,teed,File.ReadAllBytes("Assets/Resources/PianoKeyMasks.bytes"));
        manual.RequestRefinement(82,0);
        manual.RequestRefinement(64,1);
        manual.RequestRefinement(64,2);
        latest=seed;
        for(int i=0;i<angles.Length;i++)
        {
            var result=manual.MeasureTarget(Render(View(angles[i],i*12,.8f),Vector3.zero),Corners,null,manual.Selected);
            Check(result.Corners==null && !result.WhiteChanged && !result.RearChanged,"Selecting A#5 moved the white keyboard");
            if(result.Map!=null)latest=result.Map;
        }
        float selectedTipError=Error(latest,tip,10,11);
        Check(manual.Selected.Note==82 && selectedTipError<.65f*tipBefore,"Selected black foot failed to improve at unused angle");
        for(int i=0;i<seed.Keys.Length;i++)
            if(Math.Abs(i-tip)>1)Check(latest.Keys[i].Polygon.SequenceEqual(seed.Keys[i].Polygon),"Selecting A#5 edited a remote key");

        manual.AdvanceSelection(13);
        Check(manual.Selected?.Note==64,"Second selected note lost");
        int white=manual.Selected.Key;
        var beforeWhite=latest;
        for(int i=0;i<angles.Length;i++)
        {
            var result=manual.MeasureTarget(Render(View(angles[i],140+i*8,.8f),Vector3.zero),Corners,null,manual.Selected);
            Check(result.Corners==null && result.BlackTipEdits==0 && result.BlackSideEdits==0 && !result.RearChanged,"Selecting E4 moved unrelated geometry");
            if(result.Map!=null)latest=result.Map;
        }
        var original=Map.Keys[white].Polygon;
        float WhiteError(PianoSegmenter.Result fit) => (Math.Abs(fit.Keys[white].Polygon[0].y-original[0].y)
            +Math.Abs(fit.Keys[white].Polygon[1].y-original[1].y))*.5f*Depth*1000;
        Check(WhiteError(latest)<.75f*WhiteError(beforeWhite),"Selected white front did not improve");
        for(int i=0;i<seed.Keys.Length;i++)
            if(seed.Keys[i].IsBlack || Math.Abs(i-white)>2)
                Check(latest.Keys[i].Polygon.SequenceEqual(beforeWhite.Keys[i].Polygon),"Selected white changed an unrelated key");
        manual.AdvanceSelection(26);
        Check(manual.Selected==null,"Duplicate note extended the queue");
        manual.RequestRefinement(126,30);
        Check(manual.Selected==null,"An unmapped MIDI note selected a key");
        manual.RequestRefinement(66,32);manual.ClearSelections();
        Check(manual.Selected==null && manual.SelectionStatus(32)==null,"Cancelling did not clear panel and selection");
        Console.WriteLine($"Selected A#5 held-out foot {tipBefore:F2} -> {selectedTipError:F2} px, queued E4 front {WhiteError(beforeWhite):F2} -> {WhiteError(latest):F2} mm. Remote polygons stayed fixed.");
    }

    internal static void CompactMasksAcrossViews()
    {
        var seed=PianoKeyFusion.CopyMap(Map);
        for(int i=1;i+1<seed.Keys.Length;i++)
        {
            var key=seed.Keys[i];
            if(!key.IsBlack)continue;
            key.MeasuredHeight=.010f;
            var left=Vector2.right*(.0016f/Width);
            var right=Vector2.right*(.003f/Width);
            key.Polygon[0]+=left;key.Polygon[3]+=left;key.Polygon[1]+=right;key.Polygon[2]+=right;
            if(key.FrontBase!=null){key.FrontBase[0]+=left;key.FrontBase[1]+=right;}
            var low=seed.Keys[i-1].Polygon;var high=seed.Keys[i+1].Polygon;
            low[3]+=left;low[4]+=left;high[high.Length-2]+=right;high[high.Length-3]+=right;
        }
        using var teed=new PianoTeedModel(File.ReadAllBytes("Assets/Resources/TeedPreview.bytes"));
        using var masks=new PianoKeyMasks(File.ReadAllBytes("Assets/Resources/PianoKeyMasks.bytes"),seed);
        var sampler=new PianoTeedSampler(teed);
        var fit=new PianoLiveBlackTips(seed);
        var latest=seed;
        int step=0,revisions=0;var held=new bool[Count+1];held[Count/2]=true;
        foreach(float side in new[]{-.29f,-.29f,.22f,-.085f,.32f,.08f,-.20f,.20f,.32f})
        {
            var view=View(side,step*46,.68f);step++;
            var frame=Render(view,Vector3.zero);
            var heat=sampler.Measure(frame);
            Check(heat!=null && masks.Measure(frame,Corners) && masks.Seen>=12,"Missing trained mask predictions");
            if(fit.ObserveSides(frame,Corners,held,heat,masks,out var next))
            {
                if(step<4)
                    Check(next.Keys.Where(k=>k.IsBlack).All(k=>k.MeasuredHeight==.010f),"Repeated pose certified a height change");
                latest=next;revisions++;
            }
        }
        var before=new List<float>();var after=new List<float>();int slot=0,heights=0;
        var judge=View(-.36f,480,.78f);
        for(int i=0;i<seed.Keys.Length;i++)
        {
            var key=latest.Keys[i];
            if(!key.IsBlack){
                Check(key.Polygon[0]==seed.Keys[i].Polygon[0]&&key.Polygon[1]==seed.Keys[i].Polygon[1],"Moved a white front");
                slot++;continue;
            }
            if(held[slot]||held[slot-1])Check(key.Polygon.SequenceEqual(seed.Keys[i].Polygon),"Moved held key");
            if(key.Polygon.SequenceEqual(seed.Keys[i].Polygon))continue;
            if(key.MeasuredHeight>.0105f)heights++;
            Vector2 At(PianoSegmenter.Key k,int corner){
                var uv=k.Polygon[corner];
                return judge.Project(Corners[0]+X*(uv.x*Width)+Z*(uv.y*Depth)+Y*(k.MeasuredHeight>0?k.MeasuredHeight:.013f));
            }
            for(int j=0;j<4;j++){var truth=At(Map.Keys[i],j);
                before.Add(Vector2.Distance(At(seed.Keys[i],j),truth));after.Add(Vector2.Distance(At(key,j),truth));}
        }
        Console.WriteLine($"Compact masks + TEED: {revisions} revisions, {heights} lifted keys, {before.Count} corners checked.");
        Check(before.Count>=8 && heights>=1,"Joint mask/edge measurements did not reshape raised keys");
        Console.WriteLine($"Unused viewpoint black cap mean error {before.Average():F2} -> {after.Average():F2} px.");
        Check(after.Average()<.85*before.Average(),"Cap fit failed from a held-out view");
    }
}
#endif
