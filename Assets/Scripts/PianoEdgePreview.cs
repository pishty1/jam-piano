using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;

// One worker and one reusable exposure buffer. Mode changes invalidate any result in flight.
internal sealed class PianoEdgePreview : IDisposable
{
    internal enum Detector { Off, TEED, Canny, TunedCanny, KeyMasks, RaisedFit = 6, Fitter = 7 }
    private const int Width = 512, Height = 384;
    private const string Preference = "jam.surfaceEdgeDetector.v4";
    private readonly QuestPianoRig rig;
    private readonly PianoOverlay overlay;
    private readonly Material projection;
    private readonly float[] seams=new float[76*10], measured=new float[76*8];
    private int placement = -1, seamCount, paired;
    private readonly Texture2D texture,maskTexture,maskPalette;
    private Matrix4x4 maskProjection;
    private DateTime lastMaskExposure;
    private double maskPeriod;
    private bool EdgeCamera => Mode!=Detector.Off && Mode!=Detector.Fitter && Mode!=Detector.RaisedFit && Mode!=Detector.KeyMasks;
    private readonly byte[] rgba = new byte[Width*Height*4], edges = new byte[Width*Height];
    private readonly PianoTeedModel teed;
    private Color32[] reusable;
    private Task<double> job;
    private PianoCameraView exposure;
    private int generation, jobGeneration;
    private bool suspended, fault, displayRequested = true;
    private double next, shownUntil;
    private string status;

    internal Detector Mode { get; private set; }
    private bool TunesSeams => Mode==Detector.TunedCanny;
    internal string Caption => Mode==Detector.RaisedFit ? "Raised keyboard fit" : Mode == Detector.Fitter ? "Fitter outlines" : Mode == Detector.Off ? "Fitter off" : (Mode==Detector.KeyMasks ? "Raw SAM 2 masks" : TunesSeams ? "Tuned Canny" : Mode.ToString()) + "  ·  " + status;

    internal PianoEdgePreview(QuestPianoRig rig, PianoOverlay overlay, PianoTeedModel teed)
    {
        this.teed=teed;
        this.rig=rig;
        this.overlay=overlay;
        var shader=Resources.Load<Shader>("PianoEdgePreview");
        projection=new Material(shader);
        texture=new Texture2D(Width,Height,TextureFormat.RGBA32,false) {
            wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Bilinear };
        projection.mainTexture=texture;
        maskTexture=new Texture2D(PianoKeyMasks.PreviewWidth,PianoKeyMasks.PreviewHeight,TextureFormat.R8,false,true) {
            wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Point };
        maskPalette=new Texture2D(PianoPhoto.MaskPalette.Length,1,TextureFormat.RGBA32,false) {
            wrapMode=TextureWrapMode.Repeat, filterMode=FilterMode.Point };
        maskPalette.SetPixels32(PianoPhoto.MaskPalette);
        maskPalette.Apply();
        projection.SetTexture("_KeyIds",maskTexture);
        projection.SetTexture("_Palette",maskPalette);
        int saved=PlayerPrefs.GetInt(Preference,(int)Detector.Off);
        Mode=Enum.IsDefined(typeof(Detector),saved) ? (Detector)saved : Detector.Off;
        if(PlayerPrefs.HasKey("Jam.ShowFitter"))
        {
            if(Mode==Detector.Off && PlayerPrefs.GetInt("Jam.ShowFitter")!=0) Mode=Detector.Fitter;
            PlayerPrefs.SetInt(Preference,(int)Mode);
            PlayerPrefs.DeleteKey("Jam.ShowFitter");
            PlayerPrefs.Save();
        }
        ResetView();
    }

    internal void Cycle(bool fitterOnly)
    {
        if(fitterOnly) Mode=Mode==Detector.Fitter ? Detector.Off : Detector.Fitter;
        else switch(Mode)
        {
            case Detector.TunedCanny: Mode=Detector.Canny; break;
            case Detector.Canny: Mode=Detector.TEED; break;
            case Detector.TEED: Mode=Detector.RaisedFit; break;
            case Detector.KeyMasks: Mode=Detector.TunedCanny; break;
            case Detector.RaisedFit: Mode=Detector.Off; break;
            case Detector.Fitter: Mode=Detector.KeyMasks; break;
            default: Mode=Detector.Fitter; break;
        }
        PlayerPrefs.SetInt(Preference,(int)Mode);
        PlayerPrefs.Save();
        ResetView();
    }

    internal void Suspend(bool value)
    {
        suspended=value;
        ResetView();
    }

    internal void ResetView()
    {
        generation++;
        rig.SetEdgeCapture(false);
        overlay.SetCameraInk(false);
        overlay.SetFitterVisible(Mode==Detector.Fitter);
        overlay.SetRawMaskView(displayRequested && !suspended && Mode==Detector.KeyMasks);
        placement=overlay.SurfaceGeneration;
        fault=false;
        shownUntil=next=maskPeriod=0;
        lastMaskExposure=default;
        projection.SetFloat("_ShowMasks",Mode==Detector.KeyMasks?1:0);
        projection.renderQueue=Mode==Detector.KeyMasks ? (int)UnityEngine.Rendering.RenderQueue.Transparent-1 :
            (int)UnityEngine.Rendering.RenderQueue.Transparent+12;
        status=overlay.HasTrackedSurface ? "Waiting for camera" : "Place keyboard";
        if (displayRequested && !suspended && EdgeCamera && overlay.HasTrackedSurface) rig.SetEdgeCapture(true);
    }

    internal void ReceiveMasks(PianoCameraView view,byte[] ids,int count,double now)
    {
        if(!displayRequested || suspended || Mode!=Detector.KeyMasks || !overlay.HasTrackedSurface)return;
        if(placement!=overlay.SurfaceGeneration)ResetView();
        double age=(DateTime.UtcNow-view.Timestamp).TotalSeconds;
        if(count<=0 || ids==null || age<-.1 || age>=1){shownUntil=0;status="Waiting for visible keys";return;}
        double interval=(view.Timestamp-lastMaskExposure).TotalSeconds;
        if(lastMaskExposure!=default && interval>0 && interval<3)
            maskPeriod=maskPeriod>0?.7*maskPeriod+.3*interval:interval;
        else maskPeriod=0;
        lastMaskExposure=view.Timestamp;
        maskTexture.LoadRawTextureData(ids);
        maskTexture.Apply(false,false);
        maskProjection=view.TextureProjection();
        shownUntil=now+1-age;
        status=maskPeriod>0 ? $"{count} keys · {1/maskPeriod:F1} Hz" : $"{count} keys";
    }

    internal void Tick(double now,Transform maskReference,bool showPreview)
    {
        try
        {
            if (displayRequested!=showPreview || placement!=overlay.SurfaceGeneration)
            {
                displayRequested=showPreview;
                ResetView();
            }
            if (job!=null && job.IsCompleted)
            {
                var done=job;
                job=null;
                if (generation==jobGeneration)
                {
                    double ms=done.GetAwaiter().GetResult();
                    double age=(DateTime.UtcNow-exposure.Timestamp).TotalSeconds;
                    if (overlay.HasTrackedSurface && age>=-.10 && age<1.0)
                    {
                        texture.LoadRawTextureData(rgba);
                        texture.Apply(false,false);
                        projection.SetMatrix("_Exposure",exposure.TextureProjection());
                        shownUntil=now+Math.Min(.8,1.0-Math.Max(0,age));
                        status="On keys";

                    }
                }
                else { _=done.Exception; }
            }
            if (!displayRequested || suspended || fault || Mode==Detector.Off || Mode==Detector.Fitter || Mode==Detector.RaisedFit || !overlay.HasTrackedSurface) return;
            if(Mode==Detector.KeyMasks)
            {
                if(now<shownUntil && maskReference)
                {
                    projection.SetMatrix("_Exposure",maskProjection*maskReference.worldToLocalMatrix);
                    overlay.DrawRawMasks(projection);
                }
                else status="Waiting for visible keys";
                return;
            }
            bool fresh=now<shownUntil;
            overlay.SetCameraInk(fresh);
            if (fresh) overlay.DrawCameraEdges(projection);
            else status="Waiting for camera";
            if (job!=null || now<next) return;
            if (!rig.TryReadEdgeFrame(reusable,out var frame,out string reason))
            {
                if (!fresh) status=reason;
                return;
            }
            exposure=frame.View;
            reusable=frame.Pixels;
            seamCount=TunesSeams ? overlay.PrepareCameraSeams(exposure,seams,Width,Height) : 0;
            jobGeneration=generation;
            var detector=Mode;
            next=now+.16;
            job=Task.Run(()=>Process(frame,detector));
        }
        catch (Exception e)
        {
            fault=true;
            overlay.SetCameraInk(false);
            rig.SetEdgeCapture(false);
            status="Unavailable · switch to retry";
            Debug.LogError("Jam Piano live edge preview: "+e);
        }
    }

    private double Process(PianoCameraFrame frame,Detector detector)
    {
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var pin=GCHandle.Alloc(frame.Pixels,GCHandleType.Pinned);
        try
        {
            if (PianoTeedModel.jam_edge_preview_rgba(pin.AddrOfPinnedObject(),frame.Width,frame.Height,rgba,
                    Width,Height,detector==Detector.TEED?0:1)==0) throw new InvalidOperationException("Camera resize failed");
        }
        finally { pin.Free(); }
        paired=0;
        if (detector==Detector.TunedCanny && seamCount>0)
        {
            Array.Clear(measured,0,seamCount*8);
            var reduced=GCHandle.Alloc(rgba,GCHandleType.Pinned);
            try
            {
                var address=reduced.AddrOfPinnedObject();
                paired=PianoSegmenter.jam_canny_seams(address,Width,Height,seams,seamCount,measured,address);
                if (paired<0) throw new InvalidOperationException("White-key seam detection failed");
            }
            finally { reduced.Free(); }
        }
        if (detector==Detector.TEED)
        {
            if (!teed.Infer(rgba,edges))throw new InvalidOperationException("TEED model unavailable");
            for (int i=0;i<edges.Length;i++) rgba[i*4+3]=edges[i];
        }
        return timer.Elapsed.TotalMilliseconds;
    }

    public void Dispose()
    {
        rig.SetEdgeCapture(false);
        if(job!=null) _=job.ContinueWith(t=>{_=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);
        overlay.SetCameraInk(false);
        UnityEngine.Object.Destroy(projection);
        UnityEngine.Object.Destroy(texture);
        UnityEngine.Object.Destroy(maskTexture);
        UnityEngine.Object.Destroy(maskPalette);
    }
}
