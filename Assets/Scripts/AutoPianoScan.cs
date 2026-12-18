using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

// Discovery owns the stereo cameras until it hands a numbered surface to the live scanner.
public sealed class AutoPianoScan : IDisposable
{
    readonly KeyNetLayout[] layouts = { new KeyNetLayout(), new KeyNetLayout() };
    readonly PianoSweep sweep = new PianoSweep();
    readonly byte[] model = KeyNetInference.LoadModel();
    readonly List<(PianoCameraView view, KeyNetLayout.Result detection, double time)> history = new();
    internal readonly PianoCenterCalibration Center=new PianoCenterCalibration();
    internal bool UsedCenter {get;private set;}
    internal volatile bool MiddleCPlayed;
    internal volatile int FormatIndex;
    void RefineSeed(PianoSweep.Placement placement,bool centred)
    {
        var original=placement.Corners;
        float limit=centred?Mathf.Min(3.5f,Center.CenterError(original,placement.WhiteCount)+.10f):0;
        bool Agrees(Vector3[] c)=>!centred || Center.CenterError(c,placement.WhiteCount)<=limit;
        var surface=new PianoSurfaceRegistration(placement);
        foreach(var sample in history)surface.Observe(sample.view,sample.detection,out _);
        var registered=surface.Placement.Corners;
        if(Agrees(registered))placement.Corners=registered;
    }
    int firstEye=-1;
    Vector3 referenceOrigin,referenceDirection;
    bool leaned;
    double leanTime;
    internal const string FrameMiddle="Look down at middle C. See the whole white key,\nfrom the tip near you to the dark panel behind it.";
    double firstTime,lastFrame;
    bool retryMiddle;
    internal const string LeanBack="Keep middle C in view. Lean back about 5 cm.";
    Task<Seed> pending;
    bool rightNext, disposed;
    double next;
    struct Seed
    {
        public PianoSegmenter.Result Map;
        public PianoSweep.Placement Placement;
        public string Guidance;
        public bool Centered;
    }
    public string Guidance { get; private set; } = FrameMiddle;
    public PianoSegmenter.Result Map { get; private set; }
    public Vector3[] Corners { get; private set; }
    public int WhiteCount { get; private set; }

    public bool Step(QuestPianoRig rig)
    {
        if (disposed || Map != null) return false;
        if (pending != null)
        {
            if (!pending.IsCompleted) return false;
            var seed = pending.GetAwaiter().GetResult();
            pending = null;
            Guidance = seed.Guidance;
            if (seed.Map != null)
            {
                UsedCenter=seed.Centered;
                Map = seed.Map;
                Corners = seed.Placement.Corners;
                WhiteCount = seed.Placement.WhiteCount;

                return true;
            }
        }
        double now = Time.realtimeSinceStartupAsDouble;
        if (now < next) return false;
        bool right = rightNext && rig.HasRightCamera;
        int eye = right ? 1 : 0;
        rightNext = !right;
        if (!rig.TryReadFrame(right, out var frame, out string reason))
        {
            if (!string.IsNullOrEmpty(reason) && (reason.StartsWith("Allow", StringComparison.Ordinal) || now-lastFrame>2)) Guidance = reason;
            next = now + .025;
            return false;
        }
        lastFrame=now;
        next = now + .065;
        pending = Task.Run(() => Examine(eye, frame, now));
        return false;
    }

    Seed Examine(int eye, PianoCameraFrame frame, double now)
    {
        var detection = layouts[eye].Process(frame.Pixels, frame.Width, frame.Height,
            (frame.Timestamp - new DateTime(1970,1,1)).TotalMilliseconds, model);
        return Fit(eye,frame,now,detection);
    }

    Seed Fit(int eye,PianoCameraFrame frame,double now,KeyNetLayout.Result detection)
    {
        var placement = sweep.Observe(frame.View, detection, now);
        if (detection.Presence >= .60f)
        {
            history.RemoveAll(s => now - s.time > 25 || ((s.view.Origin - frame.Origin).sqrMagnitude < .018f*.018f &&
                Vector3.Dot(s.view.Forward, frame.View.Forward) > .996f));
            if (history.Count >= 48) history.RemoveAt(0);
            history.Add((frame.View, detection, now));
        }
        var view=PianoCenterCalibration.Read(frame.View,detection);
        if(firstEye<0)
        {
            if(view==null && placement==null)return new Seed{Guidance=FrameMiddle};
            firstEye=eye; firstTime=now;referenceOrigin=frame.Origin;
            referenceDirection=Vector3.ProjectOnPlane(frame.View.Forward,Vector3.up).normalized;
            Center.First=view;
        }
        if(eye==firstEye)
        {
            float advance=Vector3.Dot(frame.Origin-referenceOrigin,referenceDirection);
            if(retryMiddle)advance=-advance;
            if(!retryMiddle && view!=null && (Center.First==null || (!leaned && advance<.018f && now-firstTime<.9)) &&
                (Center.First==null || view.Quality>Center.First.Quality)){
                Center.First=view;referenceOrigin=frame.Origin;advance=0;leaned=false;
            }
            if(!leaned && advance>=.045f){leaned=true;leanTime=now;}
            if(leaned && advance>=.035f && Center.First!=null && view!=null)
            {
                var format=PianoKeyboardFormat.Supported[FormatIndex];
                int count=detection.Whole && detection.LowestMidi>=0 ? detection.WhiteKeys : format.Whites;
                int low=detection.Whole && detection.LowestMidi>=0 ? detection.LowestMidi : format.Lowest;
                var central=Center.Fit(view,count,low);
                if(central!=null){
                    RefineSeed(central,true);
                    var layout=Center.InitialMap(central);
                    if(PianoKeySurface.CheckMap(layout,central.Corners))
                        return new Seed{Placement=central,Map=layout,Centered=true};
                }
            }
        }
        if(placement==null && leaned && now-leanTime>2 && eye==firstEye &&
            view!=null && sweep.LookingAtMiddle(frame.View,now))
        {
            // Both ends are known. Use the player's current clear middle view as
            // a new stereo baseline after an unsuccessful centre fit.
            Center.First=view; referenceOrigin=frame.Origin;
            referenceDirection=Vector3.ProjectOnPlane(frame.View.Forward,Vector3.up).normalized;
            firstTime=now; leaned=false; retryMiddle=!retryMiddle;
        }
        if(!leaned && placement==null && retryMiddle)return new Seed{Guidance=LeanBack};
        if(!leaned && placement==null)return new Seed{Guidance=(MiddleCPlayed?"C4 received. ":"")+"Lean forward about 5 cm, keeping middle C in view."};
        if (placement == null) return new Seed { Guidance = Center.First!=null && now-leanTime<2 ?
            "Stay leaned forward. Keep looking at middle C." : sweep.Guidance };
        RefineSeed(placement,false);
        var initial = KeyNetKeyMap.Build(placement, frame, detection);
        var map = PianoKeyFusion.CopyMap(initial);
        var fusion = new PianoKeyFusion(placement, initial);
        foreach (var sample in history)
            if (fusion.Observe(sample.view, sample.detection, out var improved)) map = improved;
        if (!PianoKeySurface.CheckMap(map, placement.Corners, initial))
        {
            // The sweep has independently confirmed the pose and key count. A
            // noisy individual contour should not discard that measured bed.
            map=PianoSegmenter.Layout(placement.WhiteCount,placement.Lowest);
            if(!PianoKeySurface.CheckMap(map,placement.Corners))
                return new Seed { Guidance="Sit back slightly and look across the white keys." };
        }
        return new Seed { Map = map, Placement = placement };
    }

    public void Suspend(QuestPianoRig rig) => rig.SetScanning(false);
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (pending == null) Close();
        else pending.ContinueWith(t => { _ = t.Exception; Close(); }, TaskScheduler.Default);
    }
    void Close() { foreach (var layout in layouts) layout.Dispose(); }
}
