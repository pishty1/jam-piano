using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

class LocalWhiteShapeCheck
{
    const int Count=22;
    const float Pitch=.0235f, Width=Count*Pitch, Depth=.148f, Skew=.0035f;
    static readonly Vector3[] Board={Vector3.zero,new Vector3(Width,0,0),new Vector3(Width+Skew,0,Depth),new Vector3(Skew,0,Depth)};
    static void Require(bool ok,string why){if(!ok)throw new Exception(why);}
    static float Across(Vector2 p)=>p.x*Width+p.y*Skew;
    static Vector3 Difference(Vector2 a,Vector2 b)=>new Vector3(Across(a)-Across(b),0,(a.y-b.y)*Depth);
    static PianoWhiteEdgeAdjustment Gap(int slot,float m)=>new PianoWhiteEdgeAdjustment(0,slot,m);
    static PianoWhiteEdgeAdjustment Lip(int slot,float m)=>new PianoWhiteEdgeAdjustment(1,slot,m);
    static void Main()
    {
        var initial=PianoSegmenter.Layout(Count,48);
        var solver=new PianoLiveBlackTips(initial);
        var white=new List<int>();
        for(int i=0;i<initial.Keys.Length;i++)if(!initial.Keys[i].IsBlack)white.Add(i);
        int notch=5;
        while(white[notch]==white[notch-1]+1)notch++;
        int plain=11;
        while(white[plain]!=white[plain-1]+1)plain++;
        var data=new[]{Gap(notch,.0025f),Gap(plain,-.002f),Lip(12,-.003f),Lip(13,-.003f),Lip(14,-.003f)};
        Require(solver.ApplyWhiteEdges(Board,data,out var map),"supported local white edges were ignored");
        Require(solver.LastAdjustedWhiteSeams==2 && solver.LastAdjustedWhiteLipCorners==2,"unsupported vertices updated");
        Require(!solver.ApplyWhiteEdges(Board,data,out _),"same residual batch applied twice");
        Require(PianoKeySurface.CheckMap(map,Board),"shape cannot render");
        var frontErrors=new List<float>();
        for(int s=0;s<=Count;s++)
        {
            Vector2 Front(PianoSegmenter.Result m)=>s==Count?m.Keys[white[s-1]].Polygon[1]:m.Keys[white[s]].Polygon[0];
            var shift=Difference(Front(map),Front(initial));
            float dx=s==notch?.0025f:s==plain?-.002f:0, dz=s==13||s==14?-.003f:0;
            if(dx!=0 || dz!=0)frontErrors.Add((shift-new Vector3(dx,0,dz)).magnitude);
            else Require(Front(map)==Front(initial),"unknown front boundary moved");
            Require(Math.Abs(shift.x-dx)<.00032f && Math.Abs(shift.z-dz)<.00032f,"metric offset in wrong plane axis");
            if(s>0 && s<Count)
            {
                var a=map.Keys[white[s-1]].Polygon; var b=map.Keys[white[s]].Polygon;
                Require(a[1]==b[0] && a[2]==b[b.Length-1],"crack in shared white seam");
                var before=initial.Keys[white[s-1]].Polygon;
                if(s==notch || s==plain)Require(Math.Abs(Across(a[2])-Across(before[2])-dx)<.00030f,"observed seam did not extend over playing surface");
                else Require(a[2]==before[2],"unmeasured seam end moved");
                if(white[s]!=white[s-1]+1)
                {
                    var black=map.Keys[white[s]-1];var prior=initial.Keys[white[s]-1];
                    Require(a[3]==before[3] && b[b.Length-2]==initial.Keys[white[s]].Polygon[b.Length-2],"black notch footprint changed");
                    for(int j=0;j<4;j++)Require(black.Polygon[j]==prior.Polygon[j],"white fit altered black shape");
                }
            }
        }
        Require(!solver.ApplyWhiteEdges(Board,new[]{Gap(0,.002f),Gap(Count,.002f),Gap(2,float.NaN),Gap(3,.023f),Gap(4,.004f),Gap(4,-.004f),Lip(8,.004f),Lip(9,0)},out _),
            "unknown, ambiguous, pinned, or out-of-range evidence moved a key");
        float maximum=0;
        for(int k=0;k<10;k++)
        {
            if(solver.ApplyWhiteEdges(Board,new[]{Gap(plain,.003f)},out var latest))map=latest;
            var delta=Difference(map.Keys[white[plain]].Polygon[0],initial.Keys[white[plain]].Polygon[0]);maximum=Math.Max(maximum,delta.x);
        }
        Require(maximum<=.23f*Pitch+1e-6f,"total local displacement unbounded");
        Console.WriteLine($"Two observed gaps and two supported lip corners: RMS metric error {1000*Math.Sqrt(frontErrors.ConvertAll(v=>v*v).ToArray().Sum()/frontErrors.Count):F3} mm. Unsupported/distant contours fixed; cumulative bound {1000*maximum:F2} mm.");
    }
}
