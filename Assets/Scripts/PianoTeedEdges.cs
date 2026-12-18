using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

// One ONNX session for previews and calibration. Each consumer owns its exposure buffers.
internal sealed class PianoTeedModel : IDisposable
{
    internal const int Width=512, Height=384;
    readonly byte[] model;
    readonly object gate=new object();
    IntPtr session;
    bool failed, disposed;
    [DllImport("jam_geometry",CallingConvention=CallingConvention.Cdecl)]
    internal static extern int jam_edge_preview_rgba(IntPtr pixels,int width,int height,[Out] byte[] rgba,int w,int h,int canny);
    [DllImport("jam_keynet",CallingConvention=CallingConvention.Cdecl)]
    static extern IntPtr jam_keynet_open([In] byte[] model,int length,StringBuilder error,int capacity);
    [DllImport("jam_keynet",CallingConvention=CallingConvention.Cdecl)]
    static extern void jam_keynet_close(IntPtr session);
    [DllImport("jam_keynet",CallingConvention=CallingConvention.Cdecl)]
    static extern int jam_teed_edges(IntPtr session,[In] byte[] rgba,[Out] byte[] edges,int w,int h,StringBuilder error,int capacity);

    internal PianoTeedModel(byte[] bytes) { model=bytes; }
    internal bool Infer(byte[] rgba,byte[] edges)
    {
        lock(gate)
        {
            if(disposed || failed || model==null)return false;
            try
            {
                var error=new StringBuilder(512);
                if(session==IntPtr.Zero)session=jam_keynet_open(model,model.Length,error,error.Capacity);
                if(session!=IntPtr.Zero && jam_teed_edges(session,rgba,edges,Width,Height,error,error.Capacity)!=0)return true;
                throw new InvalidOperationException(error.ToString());
            }
            catch(Exception ex) { failed=true; Debug.LogWarning("Jam Piano TEED unavailable: "+ex.Message);return false; }
        }
    }
    public void Dispose()
    {
        lock(gate){disposed=true;if(session!=IntPtr.Zero)jam_keynet_close(session);session=IntPtr.Zero;}
    }
}

internal sealed class PianoTeedSampler
{
    readonly PianoTeedModel model;
    readonly byte[] rgba=new byte[PianoTeedModel.Width*PianoTeedModel.Height*4];
    readonly byte[] edges=new byte[PianoTeedModel.Width*PianoTeedModel.Height];
    PianoCameraView last;
    internal PianoTeedSampler(PianoTeedModel model) { this.model=model; }
    internal byte[] Measure(PianoCameraFrame f,bool recheckSides=false)
    {
        double dt=(f.Timestamp-last.Timestamp).TotalSeconds;
        double stationaryInterval=recheckSides ? .85 : 4;
        if(last.Width!=0 && (dt<.45 || (dt<stationaryInterval && (f.Origin-last.Origin).sqrMagnitude<.032f*.032f &&
            Vector3.Dot(f.View.Forward,last.Forward)>.987f)))return null;
        last=f.View;
        var pin=GCHandle.Alloc(f.Pixels,GCHandleType.Pinned);
        try
        {
            if(PianoTeedModel.jam_edge_preview_rgba(pin.AddrOfPinnedObject(),f.Width,f.Height,rgba,
                PianoTeedModel.Width,PianoTeedModel.Height,0)==0)return null;
        }
        finally {pin.Free();}
        return model.Infer(rgba,edges)?edges:null;
    }
}

internal static class PianoTeedEdges
{
    internal enum Kind { Gap, Front, BlackFoot }

    // Input pixels and model output both run bottom to top. Keep the actual camera
    // exposure as the fine measurement; a thick neural contour can span several pixels.
    internal static float Strength(byte[] heat,PianoCameraFrame f,Vector2 p)
    {
        const int w=PianoTeedModel.Width,h=PianoTeedModel.Height;
        float x=(p.x+.5f)*w/f.Width-.5f,y=(p.y+.5f)*h/f.Height-.5f;
        if(!(x>=0 && y>=0 && x<w-1 && y<h-1))return 0;
        int i=(int)x+w*(int)y;float dx=x-(int)x,dy=y-(int)y;
        return Mathf.Lerp(Mathf.Lerp(heat[i],heat[i+1],dx),Mathf.Lerp(heat[i+w],heat[i+w+1],dx),dy);
    }

    internal static bool Offset(PianoCameraFrame f,byte[] heat,Vector2 a,Vector2 b,Vector2 perMetre,
                                float pitch,Kind kind,out float metres,float maxOffset=float.PositiveInfinity)
    {
        metres=0;
        Vector2 along=b-a;
        if(heat==null || !f.View.Contains(a) || !f.View.Contains(b) || along.sqrMagnitude<36)return false;
        var n=new Vector2(along.y,-along.x).normalized;
        float speed=Vector2.Dot(perMetre,n);
        if(speed<0){n=-n;speed=-speed;}
        float projected=speed*pitch;
        if(!(projected>=9 && speed>.30f*perMetre.magnitude))return false;
        float radius=Mathf.Min(18,projected*(kind==Kind.Gap?.31f:.42f));
        radius=Mathf.Min(radius,maxOffset*speed);
        if(radius<1.5f)return false;
        float flank=Mathf.Clamp(projected*.082f,1.6f,4);
        Span<float> scores=stackalloc float[75];
        Span<float> winners=stackalloc float[9];
        int steps=Mathf.FloorToInt(radius*2), count=0, stations=0;
        for(int j=0;j<9;j++)
        {
            var p=Vector2.Lerp(a,b,.12f+.095f*j);
            if(!f.View.Contains(p+n*(radius+flank+2))||!f.View.Contains(p-n*(radius+flank+2)))continue;
            float best=0;int peak=0;
            for(int k=-steps;k<=steps;k++)
            {
                var q=p+n*(.5f*k);
                float neural=Strength(heat,f,q);
                float score=0;
                if(neural>=27)
                {
                    float l=PianoEdgeRefinement.Luma(f,q-n*flank),r=PianoEdgeRefinement.Luma(f,q+n*flank);
                    float contrast=kind==Kind.Gap ? Mathf.Min(l,r)-PianoEdgeRefinement.Luma(f,q) :
                        (kind==Kind.Front?r-l:l-r);
                    if(contrast>=(kind==Kind.Gap?4:8))
                    {
                        // The derivative localizes a step within the broad TEED ridge.
                        float derivative=kind==Kind.Gap?contrast:
                            (PianoEdgeRefinement.Luma(f,q+n*.75f)-PianoEdgeRefinement.Luma(f,q-n*.75f))*(kind==Kind.Front?1:-1);
                        score=neural*(Mathf.Min(contrast,95)+Mathf.Min(65,Mathf.Max(0,derivative))*.9f);
                    }
                }
                scores[k+steps]=score;
                if(score>best){best=score;peak=k;}
            }
            if(best<=0 || Math.Abs(peak)>=steps)continue;
            bool ambiguous=false;
            for(int k=-steps;k<=steps;k++)if(Math.Abs(k-peak)>2*Mathf.Max(2.6f,flank) && scores[k+steps]>.84f*best){ambiguous=true;break;}
            if(ambiguous)continue;
            winners[count++]=peak*.5f;stations|=1<<j;
        }
        if(count<5 || (stations&7)==0 || (stations&448)==0)return false;
        // Nine bounded samples; sorting a span avoids allocations on the camera worker.
        for(int i=1;i<count;i++){float v=winners[i];int k=i;while(k>0&&winners[k-1]>v){winners[k]=winners[k-1];k--;}winners[k]=v;}
        float mid=winners[count/2],sum=0;int votes=0;
        for(int i=0;i<count;i++)if(Mathf.Abs(winners[i]-mid)<=Mathf.Max(1.3f,.05f*projected)){sum+=winners[i];votes++;}
        if(votes<5 || votes*4<count*3)return false;
        metres=sum/(votes*speed);
        return true;
    }

    // Keep measurements from distinct eye positions. A third angle judges the
    // displacement predicted by two earlier views. Repeated frames cannot add votes.
    internal sealed class Track
    {
        struct Vote { internal PianoCameraView View; internal Vector3 Ray; internal float Target; }
        readonly Vote[] views=new Vote[6];
        int count;
        internal void Clear(){count=0;}
        internal void RememberSources(List<PianoCameraView> used,float target)
        {
            for(int i=0;i<count;i++)
            {
                var view=views[i].View;
                if(Mathf.Abs(views[i].Target-target)<=.0014f && !used.Exists(v=>v.Timestamp==view.Timestamp))used.Add(view);
            }
        }
        internal bool Confirm(PianoCameraFrame frame,Vector3 point,float target,out float fit)
        {
            fit=0;
            var next=new Vote{View=frame.View,Ray=(frame.Origin-point).normalized,Target=target};
            for(int i=count-1;i>=0;i--)
                if((next.View.Timestamp-views[i].View.Timestamp).TotalSeconds>120)views[i]=views[--count];
            for(int i=count-1;i>=0;i--)
            {
                if(next.View.Timestamp<=views[i].View.Timestamp)return false;
                if((next.View.Origin-views[i].View.Origin).sqrMagnitude<.045f*.045f ||
                    Vector3.Dot(next.Ray,views[i].Ray)>.9982f)
                    views[i]=views[--count];
            }
            int matches=0;float sum=0;
            for(int i=0;i<count;i++)if(Mathf.Abs(views[i].Target-target)<=.0014f)
            {matches++;sum+=views[i].Target;}
            bool ok=matches>=2 && 3*(matches+1)>=2*(count+1);
            if(ok)fit=sum/matches;
            int replace=count;
            if(count<views.Length)count++;
            else {replace=0;for(int i=1;i<count;i++)if(views[i].View.Timestamp<views[replace].View.Timestamp)replace=i;}
            views[replace]=next;
            return ok;
        }
    }
}
