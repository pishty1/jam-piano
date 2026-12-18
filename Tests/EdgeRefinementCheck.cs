// Host-runnable calibrated 3D fixture. Raw pixels come from projecting visible
// white gaps, raised black tops and their four sidewalls through each lens.
using System;
using System.Collections.Generic;
using UnityEngine;

static class EdgeRefinementCheck
{
    const int Count=8, W=800, H=530;
    const float Width=.188f,Depth=.151f, Lift=.013f;
    static Vector3 World(Vector2 p,float h)=>new Vector3(Width*(p.x-.5f),h,Depth*p.y);
    static Vector2[] Template(int s)=>Model.Keys[Black[s]].Polygon;
    static readonly int[] Black={-1,1,3,-1,6,8,10,-1,-1};
    static readonly PianoSegmenter.Result Model=PianoSegmenter.Layout(Count,60);
    static float FrontDx(int s)=>s%2==0?-.135f:.14f;
    static float RearDx(int s)=>s%2==0?-.20f:.22f;
    static float Gap(int s)=>(s%2==0?-.135f:.12f)/Count;
    static readonly PianoSweep.Placement Placement=new PianoSweep.Placement { Lowest=60,WhiteCount=Count,
        Corners=new[]{World(Vector2.zero,0),World(Vector2.right,0),World(Vector2.one,0),World(Vector2.up,0)} };
    static PianoCameraView Eye(float x,int idx,bool higher=false)
    {
        Vector3 at=higher?new Vector3(x,.60f,-.18f):new Vector3(x,.46f,-.34f);
        Vector3 f=(World(new Vector2(.5f,.5f),0)-at).normalized;
        Vector3 r=Vector3.Cross(Vector3.up,f).normalized;
        return new PianoCameraView(W,H,new DateTime(2026,3,1).AddSeconds(2*idx),at,r,Vector3.Cross(f,r),f,
            new Vector2(-.32f,-.25f),new Vector2(.32f,.25f));
    }
    static void Quad(Color32[] pix,PianoCameraView view,Vector3 a,Vector3 b,Vector3 c,Vector3 d,byte grey)
    {
        Vector2[] p={view.Project(a),view.Project(b),view.Project(c),view.Project(d)};
        float lo=W,hi=0,bot=H,top=0;
        foreach(var q in p){lo=Math.Min(lo,q.x);hi=Math.Max(hi,q.x);bot=Math.Min(bot,q.y);top=Math.Max(top,q.y);}
        for(int y=Math.Max(0,(int)bot);y<=Math.Min(H-1,(int)Math.Ceiling(top));y++)
        for(int x=Math.Max(0,(int)lo);x<=Math.Min(W-1,(int)Math.Ceiling(hi));x++)
        {
            bool plus=false,minus=false;
            for(int i=0;i<4;i++)
            {
                var l=p[i];var v=p[(i+1)%4]-l;float side=v.x*(y-l.y)-v.y*(x-l.x);
                plus|=side>0;minus|=side<0;
            }
            if(!(plus&&minus))pix[y*W+x]=new Color32(grey,grey,grey,255);
        }
    }
    static PianoCameraFrame Render(PianoCameraView view,out KeyNetLayout.Result detection,bool hide=false,bool disagreeTip=false)
    {
        var pixels=new Color32[W*H];var gaps=new List<Vector2>();var lows=new List<Vector2>();
        Quad(pixels,view,Placement.Corners[0],Placement.Corners[1],Placement.Corners[2],Placement.Corners[3],184);
        for(int s=1;s<Count;s++)
        {
            var f=new Vector2(s/(float)Count+Gap(s),0);var r=new Vector2(s/(float)Count,1);
            var half=new Vector2(.00058f/Width,0);
            Quad(pixels,view,World(f-half,0),World(f+half,0),World(r+half,0),World(r-half,0),64);
            gaps.Add(view.Project(World(f,0)));
        }
        for(int s=1;s<Count;s++)if(Black[s]>=0)
        {
            var template=Template(s);var top=new Vector3[4];var foot=new Vector3[4];
            for(int i=0;i<4;i++)
            {
                Vector2 q=template[i];q.x+=(i<2?FrontDx(s):RearDx(s))/Count;
                top[i]=World(q,Lift);
                if(i<2)q.y-=.00234f/Depth;
                foot[i]=World(q,0);
            }
            for(int i=0;i<4;i++)Quad(pixels,view,foot[i],foot[(i+1)%4],top[(i+1)%4],top[i],18);
            Quad(pixels,view,top[0],top[1],top[2],top[3],32);
            lows.Add(view.Project(disagreeTip ? World(template[0],Lift) : top[0]));
        }
        if(hide)for(int i=0;i<pixels.Length;i++)pixels[i]=new Color32(90,90,90,255);
        detection=new KeyNetLayout.Result{Presence=.99f,FrontGaps=gaps.ToArray(),BlackTopLow=lows.ToArray()};
        return new PianoCameraFrame(pixels,view);
    }
    static void Assert(bool v,string why){if(!v)throw new Exception(why);}
    static void Main()
    {
        var fusion=new PianoKeyFusion(Placement,Model);
        var staticRig=new PianoKeyFusion(Placement,Model);
        var occluded=new PianoKeyFusion(Placement,Model);
        var contrary=new PianoKeyFusion(Placement,Model);
        PianoSegmenter.Result fitted=null,tipMap=null;float[] positions={-.26f,-.12f,.045f,.20f,.325f,-.20f,-.045f,.12f,.26f};
        int index=0;
        foreach(float x in positions)
        {
            var view=Eye(x,index,index>=5);index++;
            var frame=Render(view,out var fit);
            if(fusion.ObserveEdges(frame,fit,out var map))fitted=map;
            var hidden=Render(view,out var hiddenFit,true);
            Assert(!occluded.ObserveEdges(hidden,hiddenFit,out _),"featureless occlusion moved a key");
            var contradiction=Render(view,out var conflict,false,true);
            if(contrary.ObserveEdges(contradiction,conflict,out var partial))tipMap=partial;
        }
        Assert(fitted!=null,"no independent contour correction");
        for(int i=0;i<8;i++)
        {
            var eye=Eye(i%2==0?-.032f:.032f,i);var image=Render(eye,out var fit);
            Assert(!staticRig.ObserveEdges(image,fit,out _),"stationary stereo refined geometry");
        }
        float baseBlack=0,afterBlack=0,baseWhite=0,afterWhite=0;int blackN=0,whites=0,whiteIndex=0;
        for(int i=0;i<fitted.Keys.Length;i++)
        {
            var key=fitted.Keys[i];
            if(!key.IsBlack)
            {
                if(whiteIndex>0)
                {float truth=whiteIndex/(float)Count+Gap(whiteIndex);baseWhite+=Mathf.Abs(Gap(whiteIndex));
                afterWhite+=Mathf.Abs(key.Polygon[0].x-truth);whites++;}
                whiteIndex++;continue;
            }
            int slot=whiteIndex;
            for(int j=0;j<4;j++)
            {
                float dx=(j<2?FrontDx(slot):RearDx(slot))/Count;
                float err=key.Polygon[j].x-Template(slot)[j].x-dx;
                baseBlack+=Mathf.Abs(dx);afterBlack+=Mathf.Abs(err);blackN++;
            }
            var surf=PianoKeySurface.Build(key,Width,Depth,0);Assert(surf!=null,"invalid adjusted black surface");
        }
        foreach(var key in fitted.Keys)Assert(PianoKeySurface.Build(key,Width,Depth,0)!=null,"invalid adjusted key");
        float factor=1000*Width;
        Console.WriteLine($"Physical mean absolute error, white x {factor*baseWhite/whites:F2} -> {factor*afterWhite/whites:F2} mm; black side x {factor*baseBlack/blackN:F2} -> {factor*afterBlack/blackN:F2} mm.");
        Assert(afterWhite<.60f*baseWhite&&afterBlack<.65f*baseBlack,"insufficient physical improvement");
        Assert(tipMap!=null,"shaft could not improve under contrary nose evidence");
        Assert(Mathf.Abs(tipMap.Keys[1].Polygon[0].x-Model.Keys[1].Polygon[0].x)<.04f/Count,"shaft overrode contrary nose measurement");
        var summary=fusion.GetEdgeFit(0,Count-1);
        Console.WriteLine($"Measured {summary.ComparedEdges} edges; worst band residual {summary.ResidualPitch:F3} pitch ({summary.ResidualPixels:F2} px).");
        Assert(summary.ComparedEdges>=4&&summary.IndependentViews>=2&&summary.ResidualPitch<.065f,"regional physical residuals");
        var next=new PianoKeyFusion(Placement,Model);next.ContinueCoveragePass(fusion);
        Assert(next.GetEdgeFit(0,Count-1).ComparedEdges>=4,"sparse evidence lost across registration replay");
        Assert(next.ObserveEdges(null,null,out var replayed)&&replayed!=null,"restored geometry must publish even when replay emits no landmark fit");
    }
}
