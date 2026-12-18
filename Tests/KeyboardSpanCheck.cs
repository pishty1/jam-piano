#if JAM_MARKERLESS_HOST
using System;
using System.Linq;
using UnityEngine;

static partial class GeometricRegistrationCheck
{
    internal static void KeyboardSpan()
    {
        var seed=PianoKeyFusion.CopyMap(Map);
        var white=seed.Keys.Where(k=>!k.IsBlack).ToArray();
        void MoveEnd(bool high,float metres)
        {
            var p=white[high?Count-1:0].Polygon;
            var dx=Vector2.right*(metres/Width);
            p[high?1:0]+=dx;
            p[high?2:p.Length-1]+=dx;
        }
        // Reproduce inset outside edges while leaving known interior gaps on target.
        MoveEnd(false,.011f);MoveEnd(true,-.009f);
        var tracker=new PianoKeyboardSpanFit(seed);
        var map=seed;int edits=0;
        int tick=0;
        var held=new bool[Count+1];
        var judge=View(.13f,500,1.18f);
        Vector2 Errors(PianoSegmenter.Result m)
        {
            Vector2 Pixel(Vector2 uv)=>judge.Project(Corners[0]+X*(Width*uv.x)+Z*(Depth*uv.y));
            var w=m.Keys.Where(k=>!k.IsBlack).ToArray();
            var truth=Map.Keys.Where(k=>!k.IsBlack).ToArray();
            return new Vector2(Vector2.Distance(Pixel(w[0].Polygon[0]),Pixel(truth[0].Polygon[0])),
                Vector2.Distance(Pixel(w[Count-1].Polygon[1]),Pixel(truth[Count-1].Polygon[1])));
        }
        void Feed(float side,bool canEdit)
        {
            var view=View(side,++tick*4,1.18f);
            if (!tracker.Observe(Render(view,Vector3.zero),Corners,map,held,out var next)) return;
            Check(canEdit,"Training view published a span");
            edits++;map=next;
        }
        for(int i=0;i<4;i++) Feed(0,false);
        Feed(-.19f,false);
        held[Count]=true;
        foreach(float side in new[]{.20f,.30f,-.33f,.09f,-.12f}) Feed(side,true);
        var initial=Errors(seed);var partial=Errors(map);
        Check(partial.x<initial.x*.45f && partial.y==initial.y,"Bass-only fit lost an excluded end: "+partial);
        held[Count]=false;
        foreach(float side in new[]{-.22f,.19f,-.10f,.27f,-.29f,.075f,.34f,0f})Feed(side,true);
        var final=Errors(map);
        Console.WriteLine($"Keyboard span, unused camera: low {initial.x:F2} -> {final.x:F2} px, high {initial.y:F2} -> {final.y:F2} px; {edits} accepted updates.");
        Check(final.x<1.5f && final.y<1.5f && tracker.EndsChecked,"Missing independently confirmed end: "+final+" "+tracker.Guidance);
        var harmful=Array.ConvertAll(Corners,p=>p+X*.008f);
        Check(tracker.ProtectsEnds(Corners,map) && !tracker.ProtectsEnds(harmful,map),
            "A later rigid pose could undo a checked end");
        for(int i=0;i<map.Keys.Length;i++)
        {
            var k=map.Keys[i];var old=seed.Keys[i];
            if(k.IsBlack) Check(k.Polygon.SequenceEqual(old.Polygon),"Span changed a black cap");
            else if(k!=map.Keys[0] && k!=map.Keys[map.Keys.Length-1])
                Check(Mathf.Abs(k.Polygon[0].x-old.Polygon[0].x)*Width<.002f,"Displaced a stable interior gap");
        }

        // Compress the entire seed, including the interior seams, in the real worker.
        // The camera images still depict the original physical keyboard.
        var small=PianoKeyFusion.CopyMap(Map);
        Vector2 Compress(Vector2 uv)=>new Vector2(.018f+.964f*uv.x,uv.y);
        foreach(var key in small.Keys)
        {
            key.Center=Compress(key.Center);
            key.Polygon=Array.ConvertAll(key.Polygon,Compress);
            if(key.FrontBase!=null)key.FrontBase=Array.ConvertAll(key.FrontBase,Compress);
        }
        using var scanner=new PianoMarkerlessScan(new PianoKeyboardAnchor{Seed=Corners,Display=Corners,Whites=Count},small);
        map=small;int spanUpdates=0;
        foreach(float side in new[]{0f,-.19f,.20f,.09f,-.30f,.29f,0f,-.19f,.20f,.09f,-.30f,.29f})
        {
            var result=scanner.MeasureTarget(Render(View(side,++tick*5,1.18f),Vector3.zero),Corners,null,null);
            Check(result.Corners==null || (result.Corners[0]-Corners[0]).magnitude<.0003f,
                "Span fixture emitted an unexpected pose change");
            if(result.Map!=null)map=result.Map;
            if(result.SpanChanged)spanUpdates++;
        }
        var endsAfter=Errors(map);var endsBefore=Errors(small);
        float InteriorError(PianoSegmenter.Result m)
        {
            var fitted=m.Keys.Where(k=>!k.IsBlack).ToArray();
            var physical=Map.Keys.Where(k=>!k.IsBlack).ToArray();
            return Enumerable.Range(1,Count-1).Average(j=>Mathf.Abs(fitted[j].Polygon[0].x-physical[j].Polygon[0].x))*Width*1000;
        }
        Console.WriteLine($"Continuous span updates {spanUpdates}, unused view low/high {endsBefore} -> {endsAfter} px; interior mean {InteriorError(small):F2} -> {InteriorError(map):F2} mm.");
        Check(spanUpdates>=2 && endsAfter.x<2 && endsAfter.y<2 && InteriorError(map)<InteriorError(small)*.55f,
            "Live scanner did not publish the corrected whole span and interior seams");
    }
}
#endif
