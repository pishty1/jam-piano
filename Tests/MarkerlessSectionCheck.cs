#if JAM_MARKERLESS_HOST
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

// Extends the native registration fixture to exercise the real coordinator and its
// published geometry. The two camera crops share no keys. See run_markerless_section_check.sh.
static partial class GeometricRegistrationCheck
{
    internal static void SurfaceHeightCheck()
    {
        foreach(var offset in new[]{Y*-.010f,Y*.010f,Vector3.zero,Z*.010f})
        {
            float truth=Vector3.Dot(offset,Y);
            var reg=new PianoGeometricRegistration(Corners,Map);
            int steps=0,tick=0;float moved=0;
            var freshCorners=Corners;
            foreach(float side in new[]{0f,0f,0f,-.095f,.11f,-.21f,.21f,.03f,-.31f,.30f,.13f})
            {
                var frame=Render(View(side,++tick*4,1.05f),offset);
                reg.Observe(frame,out var result);
                if(result!=null)freshCorners=result;
                if(reg.HeightChange!=0){steps++;moved+=reg.HeightChange;}
                if(tick<=3)Check(reg.HeightChange==0,"Stationary height drift");
            }
            float error=Vector3.Dot(freshCorners[0]-Corners[0],Y)-truth;
            Console.WriteLine($"Live height reference {truth*1000:F0} mm, depth offset {Vector3.Dot(offset,Z)*1000:F0} mm, correction {moved*1000:F1} mm, final error {error*1000:F1} mm");
            Check(Mathf.Abs(error)<.002f && (Mathf.Abs(truth)<.0001f?steps==0:steps>0),"White-key height correction did not converge");
        }
    }

    internal static void RevisitAfterLocalRepair()
    {
        var fit=new PianoGeometricRegistration(Corners,Map);
        // Repair several central seams while the player is at the middle viewpoint.
        const int start=12, end=22;
        for(int i=0;i<3;i++)
        {
            var visit=View(0,3*i);
            fit.ObserveSolution(visit,new PianoGeometricRegistration.Lens(visit),null,
                Lines(visit,false,start:start,limit:end,omitKind:1,worldOffset:X*.0035f),out _,true);
        }
        var shaper=new PianoLocalWhiteShape(Map);
        Check(shaper.Apply(Map,Corners,fit.LocalWhiteEdges,out var repaired),"Missing local repair in revisit fixture");
        fit.UpdateModel(repaired);

        bool Observe(float side,int step,int first,int last,out Vector3[] recovered)
        {
            var view=View(side,step,1.15f);
            return fit.ObserveSolution(view,new PianoGeometricRegistration.Lens(view),null,
                Lines(view,true,start:first,limit:last,physicalMap:repaired),out recovered);
        }
        Check(!Observe(-.23f,10,0,Count,out _) && !Observe(.24f,20,0,Count,out _),"Training views accepted a pose");
        Check(!Observe(0,30,start+2,end-2,out _) && !fit.Verified,"Repaired seams verified themselves from their source viewpoint");
        Check(Observe(0,31,0,Count,out var corners) && fit.Verified && !fit.InViewOnly,
            "Unchanged edges across the keyboard failed to confirm the pose from the revisited viewpoint");
        var unused=View(.13f,45,1.15f);
        float before=0,after=0;
        for(int i=0;i<4;i++)
        {
            var physical=unused.Project(Truth(Corners[i]));
            before+=(unused.Project(Corners[i])-physical).sqrMagnitude;
            after+=(unused.Project(corners[i])-physical).sqrMagnitude;
        }
        before=Mathf.Sqrt(before/4);after=Mathf.Sqrt(after/4);
        Check(before>3 && after<.5f,"Incorrect rigid pose from an unused viewpoint after local seam repair");
        Console.WriteLine($"Revisited viewpoint after central seam edits: unused-view corner RMS {before:F2} -> {after:F3} px.");
    }

    internal static void TeedAcrossViews()
    {
        var rawModel=System.IO.File.ReadAllBytes("Assets/Resources/TeedPreview.bytes");
        using var teed=new PianoTeedModel(rawModel);
        var sampler=new PianoTeedSampler(teed);
        var registration=new PianoGeometricRegistration(Corners,Map);
        var measure=typeof(PianoGeometricRegistration).GetMethod("ApplyTeed",BindingFlags.Instance|BindingFlags.NonPublic);
        var delta=X*.0032f+Z*.0025f;
        var held=new bool[Count+1];held[Count/2]=true;
        // Inject only TEED-supported measurements so another detector cannot pass this check.
        foreach(var step in new[]{(-.15f,0),(-.15f,60),(0f,70),(.14f,80)})
        {
            var v=View(step.Item1,step.Item2,.62f);
            var frame=Render(v,delta);
            var heat=sampler.Measure(frame);
            Check(heat!=null,"Missing real TEED heatmap");
            measure.Invoke(registration,new object[]{frame,heat,held});
            if(step.Item2<80)Check(registration.LocalWhiteEdges.Length==0,"Repeated position voted as a new angle");
        }
        var edits=registration.LocalWhiteEdges;
        Check(registration.TeedConfirmed>0 && edits.Length>0,"Three camera angles recovered no TEED boundaries");
        Check(!edits.Any(e=>e.Slot==Count/2),"TEED moved a MIDI-excluded slot");
        var shaper=new PianoLocalWhiteShape(Map);
        Check(shaper.Apply(Map,Corners,edits,out var map),"Confirmed TEED edges did not update fitted masks");
        var judge=View(-.28f,92,.72f);
        var before=new List<float>();var after=new List<float>();
        for(int k=0;k<Map.Keys.Length;k++)if(!Map.Keys[k].IsBlack)
        {
            var old=Map.Keys[k].Polygon[0];var actual=map.Keys[k].Polygon[0];
            if(actual!=old){
                Vector3 World(Vector2 uv)=>Corners[0]+X*(Width*uv.x)+Z*(Depth*uv.y);
                var truth=judge.Project(World(old)+delta);
                before.Add(Vector2.Distance(judge.Project(World(old)),truth));
                after.Add(Vector2.Distance(judge.Project(World(actual)),truth));
            }
        }
        Check(after.Count>=3 && after.Average()<.82*before.Average(),"Updated masks failed at the unused angle");
        Console.WriteLine($"TEED alone: {after.Count} moved white front corners, held-out mean {before.Average():F2} -> {after.Average():F2} camera pixels");
    }

    internal static void AlternatingNativeSections()
    {
        PianoCameraView Section(int side, int step)
        {
            var target = Center + X * (.26f * side);
            var eye = target + Y * .46f - Z * .34f;
            var forward = (target-eye).normalized;
            var right = Vector3.Cross(Vector3.up,forward).normalized;
            return new PianoCameraView(W,H,new DateTime(2026,1,1).AddSeconds(step*.30),eye,right,
                Vector3.Cross(forward,right),forward,new Vector2(-.285f,-.21375f),new Vector2(.285f,.21375f));
        }

        Vector2 Error(PianoSegmenter.Result map, PianoCameraView view, Vector2 shift)
        {
            var lateral = new List<float>();
            var depth = new List<float>();
            for (int i=0; i<map.Keys.Length; i++)
            {
                if (map.Keys[i].IsBlack) continue;
                var reference = Map.Keys[i].Polygon[0];
                var p = Corners[0] + X*(reference.x*Width) + Z*.003f;
                var screen = view.Project(p);
                if (screen.x<45 || screen.x>W-45 || screen.y<8 || screen.y>H-9) continue;
                var change = map.Keys[i].Polygon[0]-reference;
                lateral.Add(Math.Abs(change.x*Width-shift.x));
                depth.Add(Math.Abs(change.y*Depth-shift.y));
            }
            Check(lateral.Count>=8,"Camera crop too narrow to judge a keyboard section");
            lateral.Sort(); depth.Sort();
            return new Vector2(lateral[lateral.Count/2],depth[depth.Count/2]);
        }

        var scanner = new PianoMarkerlessScan(new PianoKeyboardAnchor { Seed=Corners, Display=Corners, Whites=Count },Map);
        var measure = typeof(PianoMarkerlessScan).GetMethod("Measure",BindingFlags.Instance|BindingFlags.NonPublic);
        var current = Map;
        int step=0;
        for (int visit=0; visit<6; visit++)
        {
            int side=visit%2==0 ? -1 : 1;
            // The last two visits introduce a new local discrepancy at the previously aligned keys.
            var shift = (visit<4 ? .0038f : -.0011f)*side*Vector2.one;
            var camera = Section(side,step);
            var pixels = Render(camera,X*shift.x+Z*shift.y).Pixels;
            int whiteChanges=0;
            for (int j=0; j<14; j++,step++)
            {
                var frame = new PianoCameraFrame(pixels,Section(side,step));
                var result = measure.Invoke(scanner,new object[]{frame,Corners,null});
                T Read<T>(string name) => (T)result.GetType().GetField(name).GetValue(result);
                Check(Read<Vector3[]>("Corners")==null && !Read<bool>("Verified"),"A partial camera view moved or verified the entire keyboard");
                Check(Read<int>("GapCount")>=6 && Read<int>("LipCount")>=6,"Fresh native edges were missing on this visit");
                if (Read<bool>("WhiteChanged")) whiteChanges++;
                var next = Read<PianoSegmenter.Result>("Map");
                if (next==null) continue;
                Check(PianoKeySurface.CheckMap(next,Corners),"Published invalid key surfaces");
                for (int i=0; i<next.Keys.Length; i++)
                {
                    float boardX=(Map.Keys[i].Center.x-.5f)*Width;
                    if (side*boardX>.045f) continue;
                    Check(next.Keys[i].Polygon.SequenceEqual(current.Keys[i].Polygon),"Off-screen keys moved");
                }
                current=next;
            }
            Vector2 error = Error(current,camera,shift);
            Check(error.x<.0021f && error.y<.0021f,"Returning white contours missed the physical target: "+error);
            if (visit==2 || visit==3) Check(whiteChanges==0,"A stable rechecked section continued changing");
            else Check(whiteChanges>0,"Fresh evidence did not repair the observed section");
            Console.WriteLine($"Section {side} visit {visit/2+1}, {whiteChanges} white repairs, median lateral/depth error {1000*error.x:F2}/{1000*error.y:F2} mm");
        }
    }
}

// Unity and headset acquisition are replaced only outside the Measure boundary. Camera
// pixels, tracked projections, native CV, mesh fitting and the scanner worker are real.
class MarkerlessSectionCheck { public static void Main() { GeometricRegistrationCheck.SurfaceHeightCheck(); GeometricRegistrationCheck.KeyboardSpan(); GeometricRegistrationCheck.RevisitAfterLocalRepair(); GeometricRegistrationCheck.PartialBlackSides(); GeometricRegistrationCheck.OversizedFootprint(); GeometricRegistrationCheck.ContinuousBlackRepairs(); GeometricRegistrationCheck.CompactMasksAcrossViews(); GeometricRegistrationCheck.TeedAcrossViews(); GeometricRegistrationCheck.RearEdge(); GeometricRegistrationCheck.AlternatingNativeSections(); } }
public sealed class PianoKeyboardAnchor
{
    public Vector3[] Seed,Display;
    public int Whites;
    public Transform Frame => null;
    public void SetDisplay(Vector3[] board) => Display=board;
    public void SaveCheckedDisplay() => throw new NotSupportedException();
}
public sealed class QuestPianoRig
{
    public Transform Head => null;
    public void SetScanning(bool enabled,bool right=false) => throw new NotSupportedException();
    public bool TryReadFrame(bool right,out PianoCameraFrame frame,out string reason,Transform relative,Color32[] buffer) => throw new NotSupportedException();
}
public sealed class PianoPractice { public int RunId { get; set; } public static string NoteName(int n)=>n.ToString(); public bool IsHeld(int note) => throw new NotSupportedException(); }
public static class PianoOverlay { public const float BlackHeight=.013f; }
#endif
