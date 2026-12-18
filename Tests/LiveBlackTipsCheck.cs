using System;
using System.Collections.Generic;
using UnityEngine;

// Independent raycast of opaque physical solids; projected image widths and edge offsets
// vary with viewpoint. The truths below are physical dimensions in metres.
class LiveBlackTipsCheck
{
    const int N=11,W=560,H=320;
    const float Width=N*.0235f,Depth=.145f, Offset=-.009f;
    static readonly Vector3 Start=new Vector3(-Width*.5f,0,0);
    static readonly Vector3[] Corners={Start,Start+Vector3.right*Width,Start+new Vector3(Width,0,Depth),Start+Vector3.forward*Depth};
    static readonly PianoSegmenter.Result Truth=PianoSegmenter.Layout(N,48);
    static readonly DateTime StartTime=new DateTime(2026,1,1);
    static void Check(bool ok,string why){if(!ok)throw new Exception(why);}
    static PianoCameraView Camera(float x,int tick)
    {
        var origin=new Vector3(x,.36f,-.22f);var f=(new Vector3(0,0,.067f)-origin).normalized;
        var r=Vector3.Cross(Vector3.up,f).normalized;
        return new PianoCameraView(W,H,StartTime.AddMilliseconds(tick*250),origin,r,Vector3.Cross(f,r),f,
            new Vector2(-.41f,-.41f*H/W),new Vector2(.41f,.41f*H/W));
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
    static PianoCameraFrame Image(PianoCameraView v,float shift, int isolated=-1,bool blank=false,bool rail=false,bool colored=false)
    {
        var rgba=new Color32[W*H];var boxes=new List<Box>();
        foreach(var k in Truth.Keys)if(k.IsBlack)
        {
            var p=k.Polygon;boxes.Add(new Box{Min=Start+new Vector3(Width*p[0].x,0,Depth*p[0].y-.00234f+(isolated<0 || isolated==k.Midi ? shift : 0)),FrontSlope=.18f,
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
                    float line=seam;
                    tone=seam>0 && seam<N && Mathf.Abs(u-line)<.032f?(byte)41:(byte)203;
                }
                if(rail){if(p.z>.065f)tone=18;}else foreach(var black in boxes)if(Hit(ray,black)<t){tone=18;break;}
            }
            rgba[y*W+x]=colored && tone==18 ? new Color32(123,72,53,255) : new Color32(tone,tone,tone,255);
        }
        return new PianoCameraFrame(rgba,v);
    }

    static void Main()
    {
        var fit=new PianoLiveBlackTips(Truth);var exposure=Image(Camera(.03f,1),Offset);
        // Shift a shared white seam just before the black front it meets. Black observations
        // still see the same physical foot and must recut the notch at its latest seam X.
        var whiteBatch=new[]{new PianoWhiteEdgeAdjustment(0,4,.0016f)};
        Check(fit.ApplyWhiteEdges(Corners,whiteBatch,out var firstWhite),"initial local white correction missing");
        // A repeated timestamp cannot authorize any physical change.
        for(int j=0;j<5;j++) Check(!fit.Observe(exposure,Corners,out _),"replayed pixels credited");
        for(int j=2;j<=3;j++) Check(!fit.Observe(new PianoCameraFrame(exposure.Pixels,Camera(.03f,j)),Corners,out _) || j==3,"one additional frame changed geometry");
        Check(fit.RefinedTips>=3,"stationary, independently observed black keys failed to adjust; visible="+fit.LastVisibleTips);
        PianoSegmenter.Result updated=null;
        for(int j=4;j<=8;j++) if(fit.Observe(new PianoCameraFrame(exposure.Pixels,Camera(.03f,j)),Corners,out var map)) updated=map;
        Check(updated!=null,"second bounded correction never applied");
        float sum=0;int tested=0;
        for(int i=1;i<Truth.Keys.Length-1;i++)
        {
            var k=updated.Keys[i];var src=Truth.Keys[i];
            if(!k.IsBlack){Check(k.Polygon[0]==firstWhite.Keys[i].Polygon[0] && k.Polygon[1]==firstWhite.Keys[i].Polygon[1],"black foot update overwrote latest white fronts");continue;}
            if(k.FrontBase==null)continue;
            var verts=PianoKeySurface.Build(k,Width,Depth,0).Vertices;
            float expected=src.Polygon[0].y*Depth-.00234f+Offset;
            sum+=Math.Abs(verts[11].z-expected);tested++;
            Check(k.Polygon[2]==src.Polygon[2] && k.Polygon[3]==src.Polygon[3] && k.MeasuredHeight==src.MeasuredHeight,"black cap rear or height moved");
            var low=updated.Keys[i-1].Polygon;var high=updated.Keys[i+1].Polygon;
            Check(low[3]==k.FrontBase[0] && high[high.Length-2]==k.FrontBase[1] && low[2]==high[high.Length-1],"nonreciprocal white notch");
        }
        Console.WriteLine($"Stationary: {tested} individually observed noses, mean error 9.00 -> {1000*sum/tested:F2} mm");
        Check(tested>=3 && sum/tested<.0022f,"insufficient accuracy after bounded update");
        foreach(var k in Truth.Keys)Check(k.FrontBase==null,"source was mutated");
        var laterBatch=new[]{new PianoWhiteEdgeAdjustment(1,2,-.002f),new PianoWhiteEdgeAdjustment(1,3,-.002f)};
        Check(fit.ApplyWhiteEdges(Corners,laterBatch,out var final),"white change after black update lost");
        for(int i=0;i<updated.Keys.Length;i++) if(updated.Keys[i].FrontBase!=null)
        {
            Check(updated.Keys[i].FrontBase[0]==final.Keys[i].FrontBase[0] && updated.Keys[i].FrontBase[1]==final.Keys[i].FrontBase[1],"white deformation discarded refined foot");
            foreach(int j in new[]{0,1,2,3})Check(updated.Keys[i].Polygon[j]==final.Keys[i].Polygon[j],"white deformation changed previously refined cap");
        }
        Console.WriteLine("White-to-black-to-white updates retain the previously committed geometry from each family.");

        int midi=Array.Find(Truth.Keys,k=>k.IsBlack && k.Midi>=55).Midi;
        int index=Array.FindIndex(Truth.Keys,k=>k.Midi==midi);
        var isolated=new PianoLiveBlackTips(Truth);
        var one=Image(Camera(-.06f,1),Offset,midi);
        for(int t=1;t<=4;t++)
            Check(!isolated.Observe(new PianoCameraFrame(one.Pixels,Camera(-.06f,t)),Corners,out _),"isolated stationary key moved");
        var other=Image(Camera(.065f,5),Offset,midi);
        Check(isolated.Observe(other,Corners,out var two) && two.Keys[index].FrontBase!=null,"true independent view did not confirm isolated offset");
        float measured=PianoKeySurface.Build(two.Keys[index],Width,Depth,0).Vertices[11].z;
        float error=measured-(Truth.Keys[index].Polygon[0].y*Depth-.00234f+Offset);
        Check(Math.Abs(error)<.0018f,"independent view foot error");
        Console.WriteLine($"Isolated note {midi}: two camera positions, signed error {1000*error:F2} mm");

        foreach(var kind in new[]{"blank","rail","skin","excluded","reset"})
        {
            var reject=new PianoLiveBlackTips(Truth);
            var blocked=new bool[N];for(int i=0;i<N;i++)blocked[i]=kind=="excluded";
            var neg=kind=="blank"||kind=="rail"||kind=="skin"?Image(Camera(0,1),Offset,-1,kind=="blank",kind=="rail",kind=="skin"):Image(Camera(0,1),Offset);
            for(int t=1;t<=5;t++)
            {
                if(kind=="reset")reject.ResetViews();
                Check(!reject.Observe(new PianoCameraFrame(neg.Pixels,Camera(0,t)),Corners,out _,blocked),kind+" false update");
            }
        }
        Console.WriteLine("Duplicate timestamps, isolated stationary target, blank, wide rail, colored occluders, sounding notes and reset history withheld.");
    }
}
