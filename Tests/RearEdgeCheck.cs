#if JAM_MARKERLESS_HOST
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

static partial class GeometricRegistrationCheck
{
    internal static void RearEdge()
    {
        int RightRear(int i) => i+1<Map.Keys.Length && Map.Keys[i+1].IsBlack ? 4 : 2;
        var physical = PianoKeyFusion.CopyMap(Map);
        for (int i = 0; i < physical.Keys.Length; i++)
        {
            if (physical.Keys[i].IsBlack) continue;
            var p = physical.Keys[i].Polygon;
            for (int v = RightRear(i); v <= RightRear(i)+1; v++)
                // Keep the observed and still-excluded depths within the valid 10% spread.
                p[v].y = 1f + (-.010f + .008f*(p[v].x-.5f))/Depth;
        }
        var fit = new PianoRearEdgeFit(Map);
        var first = View(-.11f,0,.72f);
        var second = View(.09f,10,.72f);
        var firstFrame = Render(first,Vector3.zero,physicalMap:physical);
        var secondFrame = Render(second,Vector3.zero,physicalMap:physical);
        var excluded = new bool[Count+1];
        for (int s=0; s<8;s++) excluded[s]=true;
        Check(!fit.Observe(firstFrame,Corners,Map,excluded,out _) && fit.NeedsOtherView,"Single view either changed the rear or missed its casing line");
        var repeated = new PianoCameraFrame(firstFrame.Pixels,View(-.11f,4,.72f));
        Check(!fit.Observe(repeated,Corners,Map,excluded,out _),"Stationary replay confirmed its own fit");
        Check(!fit.Observe(firstFrame,Corners,Map,excluded,out _),"Out-of-order exposure confirmed a fit");
        var misleading = new PianoRearEdgeFit(Map);
        misleading.Observe(firstFrame,Corners,Map,excluded,out _);
        Check(!misleading.Observe(Render(second,Vector3.zero),Corners,Map,excluded,out _),"Contradictory second angle moved the rear");
        var wrongPhysical = PianoKeyFusion.CopyMap(physical);
        foreach (var k in wrongPhysical.Keys) if (!k.IsBlack)
            for (int v=2;v<k.Polygon.Length;v++) if(k.Polygon[v].y>.8f) k.Polygon[v].y-=.055f;
        var conflict = new PianoRearEdgeFit(Map);
        conflict.Observe(firstFrame,Corners,Map,excluded,out _);
        Check(!conflict.Observe(Render(second,Vector3.zero,physicalMap:wrongPhysical),Corners,Map,excluded,out _),
            "Different casing edges from two angles were combined");
        Check(fit.Observe(secondFrame,Corners,Map,excluded,out var corrected),"Independent view did not confirm a real casing offset");
        var third = View(.22f,18,.75f); // never seen by the fitter
        var errors = new List<float>();
        var original = new List<float>();
        int slot=0;
        for (int i=0;i<Map.Keys.Length;i++)
        {
            var k=Map.Keys[i]; var q=corrected.Keys[i].Polygon;
            var truth=physical.Keys[i].Polygon;
            for (int v=0; v<q.Length; v++)
            {
                bool fixedPoint = k.IsBlack || v<RightRear(i) || v>RightRear(i)+1 || excluded[slot];
                if (fixedPoint) Check(q[v].Equals(k.Polygon[v]),"Changed a fixed front, notch, black key or excluded strip");
                if (q[v].Equals(k.Polygon[v])) continue;
                Vector2 Pixel(Vector2 uv) => third.Project(Corners[0] + X*(uv.x*Width) + Z*(uv.y*Depth));
                original.Add((Pixel(k.Polygon[v])-Pixel(truth[v])).magnitude);
                errors.Add((Pixel(q[v])-Pixel(truth[v])).magnitude);
            }
            if (!k.IsBlack && i+1<Map.Keys.Length && !Map.Keys[i+1].IsBlack)
                Check(q[RightRear(i)].Equals(corrected.Keys[i+1].Polygon[RightRear(i+1)+1]),"Opened a gap in a shared white rear corner");
            if (!k.IsBlack) slot++;
        }
        Check(errors.Count >= 18,"Too few supported rear vertices moved");
        original.Sort(); errors.Sort();
        Check(errors[(int)(errors.Count*.9f)]<1.4f,"Held-out third angle disagreed with the fitted surface");
        Console.WriteLine($"Casing on a third camera angle: {errors.Count} corrected white rear vertices, median {original[original.Count/2]:F2} -> {errors[errors.Count/2]:F2} px; p90 {errors[(int)(errors.Count*.9f)]:F2} px. Fixed fronts, notches, black keys and excluded keys passed exact comparisons.");
        var stable = Render(View(-.09f,22,.72f),Vector3.zero,physicalMap:physical);
        Check(!fit.Observe(stable,Corners,corrected,excluded,out _),"An already aligned rear kept drifting");

        // Also exercise the actual native front gate, map publication and rear correction together.
        var scanner = new PianoMarkerlessScan(new PianoKeyboardAnchor { Seed=Corners, Display=Corners, Whites=Count }, Map);
        var measure = typeof(PianoMarkerlessScan).GetMethod("Measure",BindingFlags.Instance|BindingFlags.NonPublic);
        object Read(PianoCameraFrame frame) => measure.Invoke(scanner,new object[]{frame,Corners,excluded});
        Read(firstFrame);
        var result = Read(secondFrame);
        Check((bool)result.GetType().GetField("RearChanged").GetValue(result) &&
            result.GetType().GetField("Map").GetValue(result)!=null,"Live coordinator did not publish the confirmed rear edges");
    }
}
#endif
