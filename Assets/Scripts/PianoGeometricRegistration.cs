using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

// Kind 0 is a shared white seam (positive toward treble). Kind 1 is the front
// lip of a white key (positive toward the rear). Distances are relative to the
// currently displayed surface, in metres along those physical keyboard axes.
public readonly struct PianoWhiteEdgeAdjustment
{
    public readonly int Kind,Slot;
    public readonly float Metres;
    public PianoWhiteEdgeAdjustment(int kind,int slot,float metres){Kind=kind;Slot=slot;Metres=metres;}
}

public sealed class PianoGeometricRegistration
{
    [DllImport("jam_geometry", CallingConvention=CallingConvention.Cdecl)]
    private static extern int jam_geometry_fit_lines(IntPtr pixels,int width,int height,
        [In] float[] intrinsics,[In] float[] seed,[In] float[] blackXYZ,[In] int[] midi,int keys,
        [Out] float[] pose,[Out] float[] observed,[Out] float[] stats,[Out] float[] lines);

    [DllImport("jam_geometry", CallingConvention=CallingConvention.Cdecl)]
    private static extern int jam_geometry_white(IntPtr pixels,int width,int height,[In] float[] features,int count,[Out] float[] output);

    private struct Pose
    {
        public Vector3 Center,Right,Back,Up;
        public Vector3 World(Vector3 local) => Center+Right*local.x+Back*local.y+Up*local.z;
        public Vector3 Local(Vector3 world)
        {
            var delta=world-Center;
            return new Vector3(Vector3.Dot(delta,Right),Vector3.Dot(delta,Back),Vector3.Dot(delta,Up));
        }
    }

    // OpenCV camera coordinates are x right, y down and z forward. The keyboard uses
    // x treble, y toward the back and z up. These two coordinate systems are right-handed.
    internal readonly struct Lens
    {
        public readonly Vector3 Origin,Right,Down,Forward;
        public readonly float Fx,Fy,Cx,Cy;
        public Lens(PianoCameraView view)
        {
            Origin=view.Origin;Forward=view.Forward;
            var l=view.RayAt(Vector2.zero).direction;
            var r=view.RayAt(new Vector2(view.Width-1,0)).direction;
            var t=view.RayAt(new Vector2(0,view.Height-1)).direction;
            l/=Vector3.Dot(l,Forward);r/=Vector3.Dot(r,Forward);t/=Vector3.Dot(t,Forward);
            var horizontal=r-l;var vertical=t-l;
            Right=horizontal.normalized;Down=-vertical.normalized;
            Fx=(view.Width-1)/horizontal.magnitude;Fy=(view.Height-1)/vertical.magnitude;
            Cx=-Vector3.Dot(l,Right)*Fx;Cy=view.Height-1-Vector3.Dot(l,Down)*Fy;
        }
        public Vector3 ToWorld(Vector3 cv) => Right*cv.x+Down*cv.y+Forward*cv.z;
        public Vector3 ToCamera(Vector3 worldDirection) =>
            new Vector3(Vector3.Dot(worldDirection,Right),Vector3.Dot(worldDirection,Down),Vector3.Dot(worldDirection,Forward));
    }

    private struct ModelEdge
    {
        public Vector3 A,B;
        public int Kind,Slot;
    }
    private struct Observation
    {
        public Vector3 A,B;
        public Vector2 Normal;
        public float Constant,Weight;
        public int Kind,Slot;
    }
    private sealed class Sample
    {
        public PianoCameraView View;
        public Lens Camera;
        public Observation[] Edges;
        public Pose BlackPose;
        public bool HasBlackPose,BlackConflict,ConfirmedRegion;
        public int[] Counts=new int[2];
        public float Pitch,ReferenceError;
    }
    private sealed class Proposal
    {
        public Pose Pose;
        public Sample A,B;
        public bool[,] Seen;
        
    }

    private struct Reading
    {
        public DateTime Time;
        public PianoCameraView View;
        public float Metres;
    }

    private readonly PianoSurfaceHeight surfaceHeight;
    private readonly float[] heightSeeds, lipHeights, lipBySlot, depthRatio;
    internal float HeightChange { get; private set; }
    private readonly Pose seed;
    private Pose displayed;
    private readonly List<Reading>[] recent;
    private readonly PianoTeedEdges.Track[] teedTracks;
    internal int TeedSeen {get;private set;}
    internal int TeedConfirmed {get;private set;}
    internal PianoKeyMasks ExposureMasks;
    private bool blackConflict;
    // A black key lies between two white slots. Record support at that key in this exposure.
    internal bool[] BlackSlotSupported { get; }
    private readonly byte[] localSupport;
    private readonly PianoCameraView[][] correctionViews;
    private readonly List<PianoCameraView> lastLocalViews=new List<PianoCameraView>();
    private readonly List<Sample> guards=new List<Sample>();
    public PianoWhiteEdgeAdjustment[] LocalWhiteEdges {get;private set;}=Array.Empty<PianoWhiteEdgeAdjustment>();
    public int LiveUpdateCount {get;private set;}
    public bool LastLiveUsedGaps {get;private set;}
    public bool LastLiveUsedLips {get;private set;}
    private readonly Vector3[] corners=new Vector3[4];
    private readonly ModelEdge[] model;
    private readonly float[] blackXYZ,intrinsics=new float[4],seedMatrix=new float[12],poseMatrix=new float[12],observed,rawLines,stats=new float[12];
    private readonly float[] request,whiteLines,errorScratch;
    private readonly int[] midi;
    private readonly int whites;
    private readonly float width,pitch,physicalDepth,skew;
    private readonly List<Sample> history=new List<Sample>(10);
    private Proposal pending;
    private bool unavailable;
    private int badFrames;
    private DateTime badSince,lastBad,lastExposure;
    internal Func<Vector3[],bool> ProtectsEnds { get; set; }
    public bool Verified {get;private set;}
    public bool LateralOnly => false;
    public int VerificationCount {get;private set;}
    public int IndependentViews {get;private set;}
    public int PairedSeamCount {get;private set;}
    public int WhiteGapCount {get;private set;}
    public int WhiteLipCount {get;private set;}
    public float WhiteGapResidualPixels {get;private set;}
    public float WhiteLipResidualPixels {get;private set;}
    public float ResidualPixels {get;private set;}
    public string Status {get;private set;}="Looking for white-key gaps and front edges.";

    public PianoGeometricRegistration(Vector3[] seedCorners,PianoSegmenter.Result map,Vector3[] displayedCorners=null)
    {
        if(seedCorners==null || seedCorners.Length!=4 || map?.Keys==null)throw new ArgumentException("Missing keyboard geometry.");
        var across=seedCorners[1]-seedCorners[0];var depth=seedCorners[3]-seedCorners[0];
        width=across.magnitude;var x=across.normalized;var up=Vector3.Cross(depth,x).normalized;var back=Vector3.Cross(x,up);
        physicalDepth=Vector3.Dot(depth,back);skew=Vector3.Dot(depth,x);
        whites=Array.FindAll(map.Keys,k=>!k.IsBlack).Length;
        if(whites<2 || !(width>.03f && physicalDepth>.035f))throw new ArgumentException("Invalid piano bounds.");
        pitch=width/whites;
        surfaceHeight=new PianoSurfaceHeight(whites,pitch);
        heightSeeds=new float[whites];lipHeights=new float[whites];lipBySlot=new float[whites];depthRatio=new float[whites];
        BlackSlotSupported=new bool[whites+1];
        localSupport=new byte[whites+1];
        seed=new Pose{Center=(seedCorners[0]+seedCorners[1]+seedCorners[2]+seedCorners[3])*.25f,Right=x,Back=back,Up=up};
        for(int i=0;i<4;i++)corners[i]=seed.Local(seedCorners[i]);
        model=MakeModel(map,out blackXYZ,out midi);
        observed=new float[blackXYZ.Length];rawLines=new float[midi.Length*4*10];
        request=new float[model.Length*10];whiteLines=new float[model.Length*8];
        errorScratch=new float[model.Length];
        teedTracks=new PianoTeedEdges.Track[model.Length];
        correctionViews=new PianoCameraView[model.Length][];
        recent=new List<Reading>[model.Length];for(int i=0;i<recent.Length;i++)recent[i]=new List<Reading>(3);
        displayed=seed;
        if(displayedCorners!=null && displayedCorners.Length==4)
        {
            var a=(displayedCorners[1]-displayedCorners[0]).normalized;
            var n=Vector3.Cross(displayedCorners[3]-displayedCorners[0],a).normalized;
            var resumed=new Pose{Center=(displayedCorners[0]+displayedCorners[1]+displayedCorners[2]+displayedCorners[3])*.25f,
                Right=a,Back=Vector3.Cross(a,n),Up=n};
            if(Allowed(seed,resumed,.83f,.051f,.042f))displayed=resumed;
        }
    }

    private ModelEdge[] MakeModel(PianoSegmenter.Result map,out float[] black,out int[] numbers)
    {
        var xyz=new List<Vector3>();var notes=new List<int>();var segments=new List<ModelEdge>();int w=0;
        Vector3 Local(Vector3 v) => corners[0]+new Vector3(v.x,v.z,v.y);
        foreach(var key in map.Keys)
        {
            var surface=PianoKeySurface.Build(key,width,physicalDepth,skew);
            if(surface==null)throw new ArgumentException("Invalid key surface.");
            var v=surface.Vertices;
            if(key.IsBlack){notes.Add(key.Midi);for(int j=0;j<4;j++)xyz.Add(Local(v[j]));continue;}
            segments.Add(new ModelEdge{A=Local(v[0]),B=Local(v[1]),Kind=1,Slot=w});
            if(++w>=whites)continue;
            surface.WhiteSeam(physicalDepth,out var a,out var b);
            segments.Add(new ModelEdge{A=Local(a),B=Local(b),Kind=0,Slot=w});
        }
        numbers=notes.ToArray();black=new float[xyz.Count*3];
        for(int i=0;i<xyz.Count;i++){black[3*i]=xyz[i].x;black[3*i+1]=xyz[i].y;black[3*i+2]=xyz[i].z;}
        return segments.ToArray();
    }

    private int Row(int kind,int slot) => 2*slot-(kind==0?1:0);

    public void UpdateModel(PianoSegmenter.Result map)
    {
        var updated=MakeModel(map,out var black,out var notes);
        if(updated.Length!=model.Length || notes.Length!=midi.Length || !Array.TrueForAll(notes,n=>Array.IndexOf(midi,n)>=0))
            throw new ArgumentException("Updated keyboard must retain its note identities.");
        Array.Copy(black,blackXYZ,black.Length);
        LocalWhiteEdges=Array.Empty<PianoWhiteEdgeAdjustment>();
        var sourceViews=lastLocalViews.ToArray();
        lastLocalViews.Clear();
        var changed=new bool[model.Length];bool any=false;
        for(int i=0;i<model.Length;i++){
            if((model[i].A-updated[i].A).sqrMagnitude<1e-10f && (model[i].B-updated[i].B).sqrMagnitude<1e-10f)continue;
            changed[i]=true;any=true;model[i]=updated[i];recent[i].Clear();teedTracks[i]?.Clear();correctionViews[i]=sourceViews;
        }
        if(!any)return;
        // Pixels for changed lines describe the old projection; retain independent
        // observations for every unaffected slot, including the opposite end.
        pending=null;Verified=false;
        foreach(var list in new[]{history,guards})
            for(int i=list.Count-1;i>=0;i--){
                var s=list[i];s.Edges=Array.FindAll(s.Edges,e=>!changed[Row(e.Kind,e.Slot)]);
                s.Counts=new int[2];foreach(var e in s.Edges)s.Counts[e.Kind]++;
                if(s.Edges.Length<2)list.RemoveAt(i);
            }
    }

    // Note identities stay tied to the original numbered keyboard. Later scheduled camera bursts
    // can update the displayed pose from independent fresh estimates of those same identities.
    public bool Observe(PianoCameraFrame frame,out Vector3[] acceptedCorners,bool[] excludedWhiteSlots=null,byte[] teed=null,
        bool localOnly=false)
    {
        HeightChange=0;
        acceptedCorners=null;LocalWhiteEdges=Array.Empty<PianoWhiteEdgeAdjustment>();lastLocalViews.Clear();
        PairedSeamCount=TeedSeen=TeedConfirmed=0;
        Array.Clear(BlackSlotSupported,0,BlackSlotSupported.Length);
        if(unavailable || frame?.Pixels==null || frame.Width<32 || frame.Height<24 ||
            frame.Pixels.LongLength!=(long)frame.Width*frame.Height)return false;
        var lens=new Lens(frame.View);
        intrinsics[0]=lens.Fx;intrinsics[1]=lens.Fy;intrinsics[2]=lens.Cx;intrinsics[3]=lens.Cy;
        Matrix(lens,displayed,seedMatrix);
        Prepare(frame.View,request);
        var pin=GCHandle.Alloc(frame.Pixels,GCHandleType.Pinned);
        int blackFit=0,white;
        bool hasExclusions=excludedWhiteSlots!=null && Array.IndexOf(excludedWhiteSlots,true)>=0;
        try
        {
            white=jam_geometry_white(pin.AddrOfPinnedObject(),frame.Width,frame.Height,request,model.Length,whiteLines);
            if(white>=0)
            {
                int paired=PianoSegmenter.jam_canny_seams(pin.AddrOfPinnedObject(),frame.Width,frame.Height,request,model.Length,whiteLines,IntPtr.Zero);
                PairedSeamCount=Math.Max(0,paired);
                white=Math.Max(white,paired);
            }
            if(white>0 && !hasExclusions && midi.Length>=3)
                blackFit=jam_geometry_fit_lines(pin.AddrOfPinnedObject(),frame.Width,frame.Height,intrinsics,seedMatrix,blackXYZ,midi,midi.Length,poseMatrix,observed,stats,rawLines);
        }
        catch(DllNotFoundException){unavailable=true;Verified=false;Status="Camera pose estimation unavailable.";return false;}
        catch(EntryPointNotFoundException){unavailable=true;Verified=false;Status="White-edge detection unavailable.";return false;}
        finally{pin.Free();}
        if(white<0){Array.Clear(whiteLines,0,whiteLines.Length);}
        if(hasExclusions)for(int i=0;i<model.Length;i++){
            int slot=model[i].Slot;
            if(slot<excludedWhiteSlots.Length && excludedWhiteSlots[slot])whiteLines[i*8+7]=0;
        }
        var prior=displayed;
        bool accepted=ObserveSolution(frame.View,lens,blackFit==1?poseMatrix:null,whiteLines,out acceptedCorners,localOnly);
        bool shifted=Distance(prior,displayed)>.00010f;
        if(shifted)surfaceHeight.Reset();
        else if(!localOnly && TrySurfaceHeight(frame,excludedWhiteSlots,out var lifted))
        {
            acceptedCorners=lifted;
            accepted=true;
            shifted=true;
        }
        if(blackConflict || shifted)
        {
            foreach(var track in teedTracks)track?.Clear();
        }
        else if(teed!=null) ApplyTeed(frame,teed,excludedWhiteSlots);
        return accepted;
    }

    private bool TrySurfaceHeight(PianoCameraFrame frame,bool[] excluded,out Vector3[] adjusted)
    {
        adjusted=null;
        if(!surfaceHeight.NeedsView(frame))return false;
        var board=new Vector3[4];
        for(int i=0;i<4;i++)board[i]=displayed.World(corners[i]);
        for(int slot=1;slot<whites;slot++)
            heightSeeds[slot]=(model[Row(0,slot)].A.x-corners[0].x)/pitch;
        // Measure the signed distance to the physical lip along the board normal.
        // A single image confounds height and depth, so corroborate with groove parallax.
        int count=0;
        Array.Clear(depthRatio,0,depthRatio.Length);
        for(int slot=0;slot<whites;slot+=2)
        {
            if(excluded!=null && excluded[slot])continue;
            var edge=model[Row(1,slot)];
            var a=displayed.World(edge.A);var b=displayed.World(edge.B);var mid=(a+b)*.5f;
            if(!frame.View.Contains(frame.Project(mid)))continue;
            var d=(frame.Project(mid-displayed.Back*.002f)-frame.Project(mid+displayed.Back*.002f))/.004f;
            var ab=frame.Project(b)-frame.Project(a);var n=new Vector2(-ab.y,ab.x).normalized;
            if(Vector2.Dot(n,d)<0)n=-n;
            float vertical=Vector2.Dot(n,frame.Project(mid+displayed.Up*.002f)-frame.Project(mid-displayed.Up*.002f))/.004f;
            if(Mathf.Abs(vertical)<150f)continue;
            if(!PianoRearEdgeFit.TryImage(frame,frame.Project(a),frame.Project(b),d,.04f,out float offset,out float speed))continue;
            depthRatio[slot]=speed/vertical;
            lipHeights[count++]=lipBySlot[slot]=offset*speed/vertical;
        }
        if(count<3)return false;
        Array.Sort(lipHeights,0,count);
        float lip=lipHeights[count/2];
        int compatible=0;
        for(int i=0;i<count;i++)if(Mathf.Abs(lipHeights[i]-lip)<.004f)compatible++;
        if(compatible*3<count*2)return false;
        if(!surfaceHeight.Observe(frame,board,heightSeeds,excluded,out float height,lip,lipBySlot,depthRatio))return false;
        var candidate=displayed;
        float step=Mathf.Clamp(height,-.012f,.012f);
        candidate.Center+=step*displayed.Up;
        if(!Safe(candidate))return false;
        for(int i=0;i<4;i++)board[i]=candidate.World(corners[i]);
        if(ProtectsEnds!=null && !ProtectsEnds(board))return false;
        foreach(var g in guards)
        {
            if(!g.ConfirmedRegion)continue;
            var old=Score(g,displayed);var next=Score(g,candidate);
            float before=g.Edges[0].Kind==0?old.Gap:old.Lip;
            float after=g.Edges[0].Kind==0?next.Gap:next.Lip;
            if(after>Mathf.Max(2f,before+.7f))return false;
        }
        // Single-view matches recorded near a hovering plane cannot establish its height.
        // Reacquire these hints at the newly measured plane.
        guards.RemoveAll(g=>!g.ConfirmedRegion);
        displayed=candidate;adjusted=board;HeightChange=step;
        Verified=false;InViewOnly=false;pending=null;history.Clear();surfaceHeight.Reset();
        foreach(var votes in recent)votes.Clear();
        LocalWhiteEdges=Array.Empty<PianoWhiteEdgeAdjustment>();
        lastLocalViews.Clear();
        Status="Adjusted keyboard height";
        return true;
    }

    private void ApplyTeed(PianoCameraFrame frame,byte[] heat,bool[] excluded)
    {
        var changes=new List<PianoWhiteEdgeAdjustment>(LocalWhiteEdges);
        bool moved=false;
        for(int i=0;i<model.Length;i++)
        {
            var edge=model[i];int slot=edge.Slot,kind=edge.Kind;
            if(excluded!=null && slot<excluded.Length && excluded[slot])continue;
            Vector3 a=displayed.World(edge.A),b=displayed.World(edge.B),mid=(a+b)*.5f;
            var axis=kind==0?displayed.Right:displayed.Back;
            Vector2 derivative=(frame.Project(mid+axis*.002f)-frame.Project(mid-axis*.002f))/.004f;
            if(!PianoTeedEdges.Offset(frame,heat,frame.Project(a),frame.Project(b),derivative,pitch,
                kind==0?PianoTeedEdges.Kind.Gap:PianoTeedEdges.Kind.Front,out float delta))continue;
            int o=i*8;
            if(whiteLines[o+7]>=.53f)
            {
                var n=new Vector2(whiteLines[o],-whiteLines[o+1]);
                float c=whiteLines[o+2]-whiteLines[o+1]*(frame.Height-1);
                float speed=Vector2.Dot(n,derivative);
                if(Mathf.Abs(speed)<100 || Mathf.Abs((c-Vector2.Dot(n,frame.Project(mid)))/speed-delta)>.002f)continue;
            }
            if(ExposureMasks!=null && !ExposureMasks.AgreesWithWhite(kind,slot,mid+axis*delta))continue;
            TeedSeen++;
            var track=teedTracks[i]??(teedTracks[i]=new PianoTeedEdges.Track());
            if(!track.Confirm(frame,mid,delta,out float correction))continue;
            TeedConfirmed++;
            if(Mathf.Abs(correction)<.00075f)correction=0;
            int old=changes.FindIndex(v=>v.Kind==kind && v.Slot==slot);
            if(old>=0)
            {
                float raw=changes[old].Metres;
                if(Mathf.Abs(raw-correction)>.0016f || raw*correction<0)continue;
                correction=.5f*(raw+correction);
            }
            var next=new PianoWhiteEdgeAdjustment(kind,slot,correction);
            if(old>=0)changes[old]=next;else changes.Add(next);
            if(Mathf.Abs(correction)>=.0004f){moved=true;track.RememberSources(lastLocalViews,delta); }
        }
        if(!moved)return;
        LocalWhiteEdges=changes.ToArray();
        InViewOnly=true;Verified=false;
    }

    internal void SeedMatrix(PianoCameraView view,float[] matrix) => Matrix(new Lens(view),seed,matrix);
    private static void Matrix(Lens lens,Pose pose,float[] matrix)
    {
        var x=lens.ToCamera(pose.Right);var y=lens.ToCamera(pose.Back);var z=lens.ToCamera(pose.Up);
        var t=lens.ToCamera(pose.Center-lens.Origin);
        for(int i=0;i<3;i++){matrix[4*i]=x[i];matrix[4*i+1]=y[i];matrix[4*i+2]=z[i];matrix[4*i+3]=t[i];}
    }
    internal void Prepare(PianoCameraView view,float[] target)
    {
        for(int i=0;i<model.Length;i++)
        {
            var edge=model[i];
            view.WriteFeature(target,10*i,displayed.World(edge.A),displayed.World(edge.B),displayed.Right*pitch,
                displayed.Back*pitch,edge.Kind,edge.Slot,view.Width,view.Height);
        }
    }

    private static Vector3 Column(float[] m,int i) => new Vector3(m[i],m[i+4],m[i+8]);
    private bool Allowed(Pose from,Pose pose,float pitches,float depth,float height)
    {
        if(!(Vector3.Dot(from.Right,pose.Right)>.993f && Vector3.Dot(from.Back,pose.Back)>.993f))return false;
        foreach(var p in corners)
        {
            var move=pose.World(p)-from.World(p);
            if(!(Mathf.Abs(Vector3.Dot(move,from.Right))<=pitches*pitch &&
                Mathf.Abs(Vector3.Dot(move,from.Back))<=depth && Mathf.Abs(Vector3.Dot(move,from.Up))<=height))return false;
        }
        return true;
    }
    private bool Safe(Pose pose) => Allowed(seed,pose,.83f,.051f,.042f) && Allowed(displayed,pose,.48f,.030f,.025f);

    private float Distance(Pose a,Pose b)
    {
        float max=0;foreach(var p in corners)max=Mathf.Max(max,Vector3.Distance(a.World(p),b.World(p)));
        return max;
    }
    private bool Independent(PianoCameraView a,PianoCameraView b)
    {
        return (a.Origin-b.Origin).sqrMagnitude>=.115f*.115f &&
            Vector3.Dot((a.Origin-seed.Center).normalized,(b.Origin-seed.Center).normalized)<.993f;
    }
    private Sample Read(PianoCameraView view,Lens lens,float[] pixels)
    {
        var sample=new Sample{View=view,Camera=lens};
        var rows=new List<Observation>();float scale=0;
        for(int i=0;i<model.Length;i++)
        {
            int o=8*i;float confidence=pixels[o+7];if(!(confidence>=.38f && confidence<=1.001f))continue;
            var edge=model[i];var a=displayed.World(edge.A);var b=displayed.World(edge.B);
            var pa=view.Project(a);var pb=view.Project(b);var predicted=pb-pa;
            var n=new Vector2(pixels[o],-pixels[o+1]);float norm=n.magnitude;
            if(!(norm>.96f&&norm<1.04f) || !(predicted.sqrMagnitude>=32))continue;
            n/=norm;float c=(pixels[o+2]-pixels[o+1]*(view.Height-1))/norm;
            var lo=new Vector2(pixels[o+3],view.Height-1-pixels[o+4]);
            var hi=new Vector2(pixels[o+5],view.Height-1-pixels[o+6]);
            if(!view.Contains(lo)||!view.Contains(hi)||!(Mathf.Abs(Vector2.Dot(predicted.normalized,n))<.31f))continue;
            var mid=(a+b)*.5f;var center=view.Project(mid);
            var dp=view.Project(mid+displayed.Right*pitch)-center;
            var positive=edge.Kind==0?dp:view.Project(mid+displayed.Back*pitch)-center;
            if(!(dp.magnitude>=10 && Vector2.Dot(n,positive)>.22f*positive.magnitude))continue;
            // Evaluate only the part of the physical segment supported by measured pixels.
            float rangeA=Vector2.Dot(lo-pa,predicted)/predicted.sqrMagnitude,rangeB=Vector2.Dot(hi-pa,predicted)/predicted.sqrMagnitude;
            float t0=Mathf.Clamp01(Mathf.Min(rangeA,rangeB)),t1=Mathf.Clamp01(Mathf.Max(rangeA,rangeB));
            if(t1-t0<.24f)continue;
            float za=Vector3.Dot(a-view.Origin,view.Forward),zb=Vector3.Dot(b-view.Origin,view.Forward);
            float Along(float t)=>t*za/((1-t)*zb+t*za);
            rows.Add(new Observation{A=Vector3.Lerp(edge.A,edge.B,Along(t0)),B=Vector3.Lerp(edge.A,edge.B,Along(t1)),
                Kind=edge.Kind,Slot=edge.Slot,Normal=n,Constant=c,Weight=confidence});
            scale+=dp.magnitude;sample.Counts[edge.Kind]++;
        }
        sample.Edges=rows.ToArray();sample.Pitch=rows.Count>0?scale/rows.Count:0;
        return sample;
    }

    private struct Error
    {
        public float Gap,Lip,GapBias,LipBias;
    }
    private Error Score(Sample sample,Pose pose)
    {
        var e=new Error();
        for(int kind=0;kind<2;kind++)
        {
            int n=0;
            foreach(var l in sample.Edges)if(l.Kind==kind)
            {
                float ra=Vector2.Dot(l.Normal,sample.View.Project(pose.World(l.A)))-l.Constant;
                float rb=Vector2.Dot(l.Normal,sample.View.Project(pose.World(l.B)))-l.Constant;
                errorScratch[n++]=(ra+rb)*.5f;
            }
            if(n==0)continue;
            Array.Sort(errorScratch,0,n);
            float bias=Mathf.Abs(errorScratch[n/2]);int j=0;
            foreach(var l in sample.Edges)if(l.Kind==kind)
            {
                float ra=Vector2.Dot(l.Normal,sample.View.Project(pose.World(l.A)))-l.Constant;
                float rb=Vector2.Dot(l.Normal,sample.View.Project(pose.World(l.B)))-l.Constant;
                errorScratch[j++]=.5f*(Mathf.Abs(ra)+Mathf.Abs(rb));
            }
            Array.Sort(errorScratch,0,n);float value=errorScratch[(3*n-1)/4];
            if(kind==0){e.Gap=value;e.GapBias=bias;}else{e.Lip=value;e.LipBias=bias;}
        }
        return e;
    }
    private static bool Pass(Error e,float pixelPitch)
    {
        float limit=Mathf.Clamp(.069f*pixelPitch,1.55f,2.8f),bias=Mathf.Clamp(.045f*pixelPitch,1.20f,2.0f);
        return e.Gap<=limit && e.Lip<=limit && e.GapBias<=bias && e.LipBias<=bias;
    }
    private static float Loss(Error e) => e.Gap+e.Lip+.3f*(e.GapBias+e.LipBias);

    // The two edge families receive equal weight per camera, regardless of how
    // many segments were visible. Huber weights limit the influence of individual
    // shadows, highlights or partially depressed keys.
    private bool Solve(Sample a,Sample b,bool translationOnly,out Pose pose)
    {
        pose=displayed;
        if(!translationOnly)foreach(var source in new[]{a,b})if(source.HasBlackPose)
        {
            var q=source.BlackPose;
            if(Loss(Score(a,q))+Loss(Score(b,q))<Loss(Score(a,pose))+Loss(Score(b,pose)))pose=q;
        }
        int size=translationOnly?3:6;var h=new double[6,7];var gradient=new double[6];var perturb=new float[6];
        for(int step=0;step<7;step++)
        {
            Array.Clear(h,0,h.Length);
            // The metric prior chooses the smallest change on weakly observable axes.
            for(int i=0;i<size;i++)h[i,i]=i<3?.030:.018;
            foreach(var sample in new[]{a,b})
            foreach(var l in sample.Edges)
            {
                float weight=l.Weight/sample.Counts[l.Kind];
                for(int k=0;k<2;k++)
                {
                    var local=k==0?l.A:l.B;var world=pose.World(local);var ray=world-sample.View.Origin;
                    var eye=sample.Camera.ToCamera(ray);if(!(eye.z>.03f))return false;
                    var g=(sample.Camera.Right*(l.Normal.x*sample.Camera.Fx)-sample.Camera.Down*(l.Normal.y*sample.Camera.Fy))/eye.z
                        -sample.Camera.Forward*((l.Normal.x*sample.Camera.Fx*eye.x-l.Normal.y*sample.Camera.Fy*eye.y)/(eye.z*eye.z));
                    gradient[0]=Vector3.Dot(g,pose.Right)*.01;gradient[1]=Vector3.Dot(g,pose.Back)*.01;gradient[2]=Vector3.Dot(g,pose.Up)*.01;
                    if(size==6)
                    {
                        var rot=Vector3.Cross(world-pose.Center,g);
                        gradient[3]=Vector3.Dot(rot,pose.Right)*.04;gradient[4]=Vector3.Dot(rot,pose.Back)*.04;gradient[5]=Vector3.Dot(rot,pose.Up)*.04;
                    }
                    float residual=Vector2.Dot(l.Normal,sample.View.Project(world))-l.Constant;
                    double w=weight*Math.Min(1,1.7/Math.Max(.001,Math.Abs(residual)));
                    for(int i=0;i<size;i++){
                        h[i,size]-=w*gradient[i]*residual;
                        for(int j=0;j<size;j++)h[i,j]+=w*gradient[i]*gradient[j];
                    }
                }
            }
            for(int i=0;i<size;i++)
            {
                int pivot=i;for(int j=i+1;j<size;j++)if(Math.Abs(h[j,i])>Math.Abs(h[pivot,i]))pivot=j;
                if(!(Math.Abs(h[pivot,i])>1e-8))return false;
                for(int k=i;k<=size;k++){double temp=h[i,k];h[i,k]=h[pivot,k];h[pivot,k]=temp;}
                double scale=h[i,i];for(int k=i;k<=size;k++)h[i,k]/=scale;
                for(int j=0;j<size;j++)if(j!=i){
                    double factor=h[j,i];for(int k=i;k<=size;k++)h[j,k]-=factor*h[i,k];
                }
            }
            float max=0;for(int i=0;i<size;i++){perturb[i]=(float)h[i,size];max=Mathf.Max(max,Mathf.Abs(perturb[i]));}
            if(!(max>=0 && max<300))return false;
            if(max<.0005f)break;
            float gain=Mathf.Min(1,1.4f/max);
            pose.Center+=(pose.Right*perturb[0]+pose.Back*perturb[1]+pose.Up*perturb[2])*(.01f*gain);
            if(size==6)
            {
                var rot=(pose.Right*perturb[3]+pose.Back*perturb[4]+pose.Up*perturb[5])*(.04f*gain);
                float angle=rot.magnitude;
                if(angle>1e-7f){
                    var v=rot*((float)Math.Sin(angle*.5f)/angle);var q=new Quaternion(v.x,v.y,v.z,(float)Math.Cos(angle*.5f));
                    pose.Right=q*pose.Right;pose.Back=q*pose.Back;pose.Up=q*pose.Up;
                }
            }
        }
        return Safe(pose) && Pass(Score(a,pose),a.Pitch) && Pass(Score(b,pose),b.Pitch);
    }

    private bool[,] Coverage(params Sample[] samples)
    {
        var seen=new bool[2,whites+1];
        foreach(var s in samples)foreach(var l in s.Edges)seen[l.Kind,l.Slot]=true;
        return seen;
    }
    private bool BroadOverlap(params Sample[] samples)
    {
        // Both training exposures must cover substantial spans. Their outer keys may
        // differ from parallax and occlusion; the held-out image must itself see both
        // ends and interior, with matching physical slots also seen by training.
        var pair=Coverage(samples[0],samples[1]);
        for(int i=0;i<2;i++)for(int k=0;k<2;k++){
            int lo=whites,hi=-1;foreach(var e in samples[i].Edges)if(e.Kind==k){lo=Math.Min(lo,e.Slot);hi=Math.Max(hi,e.Slot);}
            if(hi-lo<.44f*(whites-1))return false;
        }
        if(samples.Length==3){
            var held=Coverage(samples[2]);
            for(int k=0;k<2;k++)for(int j=0;j<=whites;j++)pair[k,j]&=held[k,j];
        }
        return Broad(pair);
    }
    private bool Broad(bool[,] seen)
    {
        for(int kind=0;kind<2;kind++)
        {
            int[] bands=new int[3];int first=whites,last=0;
            for(int i=0;i<=whites;i++)if(seen[kind,i]){
                bands[Math.Min(2,3*i/whites)]++;first=Math.Min(first,i);last=Math.Max(last,i);
            }
            int perBand=whites>=15?2:1;
            int endMargin=Math.Max(2,(int)Math.Ceiling(whites*.14f));
            if(first>endMargin || last<whites-1-endMargin)return false;
            if(bands[0]<perBand || bands[1]<perBand || bands[2]<perBand || last-first<.67f*(whites-1))return false;
        }
        return true;
    }
    private bool Shared(Sample a,Sample b,Sample c=null)
    {
        var aa=Coverage(a);var bb=Coverage(b);var cc=c==null?null:Coverage(c);
        for(int kind=0;kind<2;kind++)
        {
            int n=0,first=whites,last=0;
            for(int i=0;i<=whites;i++)if(aa[kind,i]&&bb[kind,i]&&(cc==null||cc[kind,i])){
                n++;first=Math.Min(first,i);last=Math.Max(last,i);
            }
            int minimum=Math.Min(6,whites-1);
            if(n<minimum || last-first<minimum-1)return false;
        }
        return true;
    }
    private bool Integrity(Sample hold,Pose pose,bool whole)
    {
        if(!Pass(Score(hold,pose),hold.Pitch))return false;
        // A good pooled quartile must not hide a consistently displaced visible range.
        foreach(int band in new[]{0,1,2}){
            var slice=new List<Observation>();var counts=new int[2];
            foreach(var edge in hold.Edges)if(Math.Min(2,edge.Slot*3/whites)==band){slice.Add(edge);counts[edge.Kind]++;}
            if(counts[0]<2 || counts[1]<2){if(whole)return false;continue;}
            var part=new Sample{View=hold.View,Edges=slice.ToArray()};
            if(!Pass(Score(part,pose),hold.Pitch))return false;
        }
        return true;
    }
    private bool IsHeadPose(Lens lens,float[] m,out Pose pose)
    {
        pose=default;if(m==null||m.Length<12)return false;
        var x=Column(m,0);var y=Column(m,1);var z=Column(m,2);
        if(!(Mathf.Abs(x.sqrMagnitude-1)<.005f && Mathf.Abs(y.sqrMagnitude-1)<.005f &&
            Mathf.Abs(z.sqrMagnitude-1)<.005f && Vector3.Dot(Vector3.Cross(x,y),z)>.998f))return false;
        pose=new Pose{Center=lens.Origin+lens.ToWorld(Column(m,3)),Right=lens.ToWorld(x),Back=lens.ToWorld(y),Up=lens.ToWorld(z)};
        return Safe(pose);
    }

    public bool InViewOnly {get;private set;}
    private void Feedback(Sample sample,Error score)
    {
        WhiteGapCount=sample.Counts[0];WhiteLipCount=sample.Counts[1];
        WhiteGapResidualPixels=score.Gap;WhiteLipResidualPixels=score.Lip;
        ResidualPixels=Mathf.Max(score.Gap,score.Lip);
        double elapsed=(sample.View.Timestamp-badSince).TotalSeconds;
        bool measured=WhiteGapCount>=3 && WhiteLipCount>=3;
        bool off=measured?!Pass(score,sample.Pitch):
            (WhiteGapCount>=3 && score.Gap>3) || (WhiteLipCount>=3 && score.Lip>3);
        if(measured && !off){badFrames=0;return;}
        if(badFrames==0 || sample.View.Timestamp<lastBad){badSince=sample.View.Timestamp;elapsed=0;badFrames=0;}
        if(sample.View.Timestamp!=lastBad){lastBad=sample.View.Timestamp;badFrames++;}
        if(badFrames>=3 && elapsed>=(off?.5:3.0))Verified=false;
        Status=off?"The displayed white edges are offset. Checking another view.":
            "Looking for both white-key gaps and front edges.";
    }

    private static Sample Slice(Sample s,Observation[] rows)
    {
        var part=new Sample{View=s.View,Camera=s.Camera,Pitch=s.Pitch,Edges=rows,ConfirmedRegion=s.ConfirmedRegion};
        foreach(var e in rows)part.Counts[e.Kind]++;
        return part;
    }

    // Keep up to three different sightlines per six-key region and edge family.
    // These compact optical references live for the anchor's lifetime.
    private void Remember(Sample sample,bool confirmed=false)
    {
        for(int group=0;group<=(whites-1)/6;group++)for(int kind=0;kind<2;kind++)
        {
            var rows=Array.FindAll(sample.Edges,e=>e.Slot/6==group && e.Kind==kind && e.Weight>=.58f &&
                PixelError(e,sample,displayed)<=Mathf.Clamp(.052f*sample.Pitch,1.45f,2.25f));
            if(rows.Length<2)continue;
            var part=Slice(sample,rows);part.ConfirmedRegion=confirmed;var err=Score(part,displayed);part.ReferenceError=kind==0?err.Gap:err.Lip;int peers=0,index=-1;
            for(int i=0;i<guards.Count;i++){
                var g=guards[i];if(g.Edges[0].Kind!=kind || g.Edges[0].Slot/6!=group)continue;
                peers++;
                if(Vector3.Distance(g.View.Origin,sample.View.Origin)<.075f && Vector3.Dot(g.View.Forward,sample.View.Forward)>.976f){
                    index=i;break;
                }
            }
            if(index>=0){
                // Do not erase separately supported slots simply because they are cropped now.
                var old=guards[index].Edges;
                if(confirmed && Array.TrueForAll(old,e=>Array.Exists(rows,r=>r.Slot==e.Slot)))guards[index].ConfirmedRegion=true;
                part.ConfirmedRegion|=guards[index].ConfirmedRegion;
                if(rows.Length>old.Length && Array.TrueForAll(old,e=>Array.Exists(rows,r=>r.Slot==e.Slot)))guards[index]=part;
            }else if(peers<3)guards.Add(part);
        }
    }

    public void CopyProtectionFrom(PianoGeometricRegistration prior)
    {
        if(prior==null || prior==this || prior.whites!=whites || (prior.seed.Center-seed.Center).sqrMagnitude>1e-9f ||
            Vector3.Dot(prior.seed.Right,seed.Right)<.99999f || Vector3.Dot(prior.seed.Back,seed.Back)<.99999f)return;
        for(int i=0;i<model.Length;i++)
            if((model[i].A-prior.model[i].A).sqrMagnitude<1e-10f && (model[i].B-prior.model[i].B).sqrMagnitude<1e-10f)
                correctionViews[i]=prior.correctionViews[i];
        foreach(var g in prior.guards){
            var keep=Array.FindAll(g.Edges,e=>{
                int i=Row(e.Kind,e.Slot);
                return (model[i].A-prior.model[i].A).sqrMagnitude<1e-10f && (model[i].B-prior.model[i].B).sqrMagnitude<1e-10f;
            });
            if(keep.Length>=2){var copy=Slice(g,keep);copy.ReferenceError=g.ReferenceError;guards.Add(copy);}
        }
    }

    private Sample IndependentShapeEvidence(Sample hold)
    {
        bool IndependentEdge(Observation e){
            var used=correctionViews[Row(e.Kind,e.Slot)];
            return used==null || !Array.Exists(used,v=>!Independent(v,hold.View));
        }
        // A repaired seam cannot verify itself from its source viewpoint. The other
        // physical edges in the same exposure can still check a rigid placement.
        return Array.TrueForAll(hold.Edges,IndependentEdge) ? hold : Slice(hold,Array.FindAll(hold.Edges,IndependentEdge));
    }

    private float PixelError(Observation e,Sample sample,Pose pose)
    {
        var a=sample.View.Project(pose.World(e.A));var b=sample.View.Project(pose.World(e.B));
        return .5f*(Mathf.Abs(Vector2.Dot(e.Normal,a)-e.Constant)+Mathf.Abs(Vector2.Dot(e.Normal,b)-e.Constant));
    }

    private bool ProtectsRegions(Pose candidate,Sample a,Sample b,Sample c,List<Sample> obsolete)
    {
        foreach(var g in guards){
            int kind=g.Edges[0].Kind;
            float At(Sample part,Pose pose){var err=Score(part,pose);return kind==0?err.Gap:err.Lip;}
            float before=At(g,displayed),after=At(g,candidate);
            if(after<=Mathf.Max(1.50f,g.ReferenceError+.70f) || after+.25f<before)continue;
            // A real rigid drift can obsolete a reference. Reacquire the same edges
            // near its old viewpoint AND from a separate position. A remote view
            // or another set of pitches cannot overrule the stored physical pixels.
            int confirms=0;bool revisited=false;
            foreach(var s in new[]{a,b,c}){
                var overlap=Array.FindAll(s.Edges,e=>e.Kind==kind && e.Weight>=.53f && Array.Exists(g.Edges,old=>e.Slot==old.Slot));
                if(overlap.Length<Math.Max(2,(3*g.Edges.Length+3)/4))continue;
                var part=Slice(s,overlap);float now=At(part,displayed),next=At(part,candidate);
                if(next>.069f*s.Pitch+1 || now-next<.70f)continue;
                confirms++;
                revisited|=Vector3.Distance(g.View.Origin,s.View.Origin)<=.080f && Vector3.Dot(g.View.Forward,s.View.Forward)>.973f;
            }
            if(confirms<2 || !revisited)return false;
            obsolete.Add(g);
        }
        return true;
    }

    internal bool ObserveSolution(PianoCameraView view,Lens lens,float[] matrix,float[] white,out Vector3[] acceptedCorners,
        bool localOnly=false)
    {
        acceptedCorners=null;LocalWhiteEdges=Array.Empty<PianoWhiteEdgeAdjustment>();lastLocalViews.Clear();
        if(white==null || white.Length!=whiteLines.Length || view.Timestamp<=lastExposure)return false;
        lastExposure=view.Timestamp;
        var test=Read(view,lens,white);test.HasBlackPose=IsHeadPose(lens,matrix,out test.BlackPose);
        // An unreliable black height/depth estimate cannot establish note identity.
        // A contradictory pitch position or flipped axis, however, vetoes a live move.
        test.BlackConflict=matrix!=null && !test.HasBlackPose &&
            (Vector3.Dot(displayed.Right,test.BlackPose.Right)<.98f ||
             Mathf.Abs(Vector3.Dot(test.BlackPose.Center-displayed.Center,displayed.Right))>.55f*pitch);
        blackConflict=test.BlackConflict;
        var before=Score(test,displayed);Feedback(test,before);Remember(test);
        Array.Clear(localSupport,0,localSupport.Length);
        Array.Clear(BlackSlotSupported,0,BlackSlotSupported.Length);
        if(!blackConflict)
        {
            foreach(var edge in test.Edges)
            {
                if(edge.Weight<.53f)continue;
                var midpoint=view.Project(displayed.World((edge.A+edge.B)*.5f));
                float error=Mathf.Abs(Vector2.Dot(edge.Normal,midpoint)-edge.Constant);
                // One nearby gap and one front lip constrain the local white plane.
                // A large disagreement at the shared seam or either lip vetoes this slot.
                for(int slot=Math.Max(1,edge.Slot-(edge.Kind==0?1:0)); slot<=Math.Min(whites-1,edge.Slot+1); slot++)
                {
                    if(error<=3.5f)localSupport[slot]|=(byte)(1<<edge.Kind);
                    else if(error>7 && (edge.Kind==1 || edge.Slot==slot))localSupport[slot]|=4;
                }
            }
            for(int slot=1;slot<whites;slot++)BlackSlotSupported[slot]=localSupport[slot]==3;
        }
        bool Old(Sample s)=>(view.Timestamp-s.View.Timestamp).TotalSeconds>45 || s.View.Timestamp>view.Timestamp;
        history.RemoveAll(s=>Old(s));
        if(pending!=null && (Old(pending.A)||Old(pending.B)))pending=null;
        if(localOnly)return CollectLocal(test);
        int needed=Math.Min(6,whites-1);
        if(test.Counts[0]<needed || test.Counts[1]<needed)return CollectLocal(test);
        Sample judge=null;
        if(pending!=null && Independent(pending.A.View,view) && Independent(pending.B.View,view))
            judge=IndependentShapeEvidence(test);
        if(judge!=null && Shared(pending.A,pending.B,judge))
        {
            var proposal=pending;pending=null;var a=proposal.A;var b=proposal.B;
            bool whole=proposal.Seen!=null && BroadOverlap(a,b,judge);
            Pose candidate=whole?proposal.Pose:displayed;
            bool PassesJudge(Pose pose) => Integrity(judge,pose,whole) && (judge==test || Integrity(test,pose,whole));
            bool already=PassesJudge(displayed) && Integrity(a,displayed,false) && Integrity(b,displayed,false);
            if(already)candidate=displayed;
            var obsolete=new List<Sample>();
            if((already || whole) && Integrity(a,candidate,false) && Integrity(b,candidate,false) && PassesJudge(candidate) &&
                (already || ProtectsRegions(candidate,a,b,judge,obsolete)))
            {
                var judgeBefore=judge==test?before:Score(judge,displayed);
                var after=Score(judge,candidate);
                bool improves=already || (after.Gap<=judgeBefore.Gap+.42f && after.Lip<=judgeBefore.Lip+.42f &&
                    Loss(after)+.42f<Loss(judgeBefore));
                var candidateCorners=new Vector3[4];
                for(int i=0;i<4;i++)candidateCorners[i]=candidate.World(corners[i]);
                if(improves && (already || ProtectsEnds==null || ProtectsEnds(candidateCorners)))
                {
                    bool changed=Distance(displayed,candidate)>.00010f;
                    bool publish=whole && (VerificationCount==0 || changed);
                    displayed=candidate;
                    foreach(var g in obsolete)guards.Remove(g);
                    foreach(var e in judge.Edges)correctionViews[Row(e.Kind,e.Slot)]=null;
                    foreach(var s in new[]{a,b,judge})Remember(s,true);
                    if(changed)foreach(var votes in recent)votes.Clear();
                    Verified=true;InViewOnly=!whole;VerificationCount++;IndependentViews=3;
                    Feedback(test,judge==test?after:Score(test,candidate));badFrames=0;history.Clear();
                    Status=whole?"White gaps and front edges verified across the keyboard.":"White gaps and front edges checked in view.";
                    if(publish)acceptedCorners=candidateCorners;
                    return publish;
                }
            }
        }
        Sample best=null;float distance=0;bool broadPair=false;
        foreach(var old in history){
            float span=(view.Origin-old.View.Origin).sqrMagnitude;
            if(!Independent(old.View,view) || !Shared(old,test))continue;
            bool distributed=BroadOverlap(old,test);
            if((distributed&&!broadPair) || (distributed==broadPair&&span>distance)){distance=span;best=old;broadPair=distributed;}
        }
        if(pending==null && best!=null)
        {
            var seen=Coverage(best,test);bool wide=BroadOverlap(best,test);
            Pose fit=displayed;
            if(wide ? Solve(best,test,false,out fit) : Integrity(best,displayed,false) && Integrity(test,displayed,false))
                pending=new Proposal{A=best,B=test,Pose=fit,Seen=wide?seen:null};
        }
        bool stored=false;
        for(int i=0;i<history.Count;i++){
            var s=history[i];
            if(Independent(s.View,view) || Vector3.Dot(s.View.Forward,view.Forward)<.96f)continue;
            if(test.Edges.Length>=s.Edges.Length)history[i]=test;
            stored=true;break;
        }
        if(!stored){if(history.Count==10)history.RemoveAt(0);history.Add(test);}
        IndependentViews=pending!=null?2:best!=null?2:1;
        if(!Verified && Pass(before,test.Pitch))Status=pending!=null?"Checking white edges from a fresh position.":"Comparing white edges across camera positions.";
        return CollectLocal(test);
    }

    private bool Metric(Observation e,Sample s,out float metres,out float pixels)
    {
        metres=pixels=0;
        var a=displayed.World(e.A);var b=displayed.World(e.B);var mid=(a+b)*.5f;
        float ra=e.Constant-Vector2.Dot(e.Normal,s.View.Project(a)),rb=e.Constant-Vector2.Dot(e.Normal,s.View.Project(b));
        if(Mathf.Abs(ra-rb)>Mathf.Max(2.4f,.10f*s.Pitch))return false;
        var axis=e.Kind==0?displayed.Right:displayed.Back;
        const float probe=.003f;
        float derivative=Vector2.Dot(e.Normal,s.View.Project(mid+axis*probe)-s.View.Project(mid-axis*probe))/(2*probe);
        if(!(derivative*pitch>=Mathf.Max(6,.22f*s.Pitch)))return false;
        pixels=(ra+rb)*.5f;metres=pixels/derivative;
        return Mathf.Abs(metres)<=(e.Kind==0?.46f*pitch:.025f);
    }

    private bool CollectLocal(Sample s)
    {
        if(s.BlackConflict){foreach(var h in recent)h.Clear();return false;}
        var values=new float?[2,whites+1];var multi=new bool[2,whites+1];
        foreach(var e in s.Edges){
            if(e.Weight<.53f || s.Counts[e.Kind]<5 || !Metric(e,s,out float m,out float px))continue;
            if(s.HasBlackPose){
                var mid=(e.A+e.B)*.5f;
                if(Mathf.Abs(Vector3.Dot(s.BlackPose.World(mid)-displayed.World(mid),displayed.Right))>.55f*pitch)continue;
            }
            if(Mathf.Abs(px)<Mathf.Clamp(s.Pitch*.045f,1.45f,2.15f) || Mathf.Abs(m)<.0006f)m=0;
            var h=recent[Row(e.Kind,e.Slot)];
            h.RemoveAll(q=>(s.View.Timestamp-q.Time).TotalSeconds>2.5);
            if(h.Count>0 && (s.View.Timestamp-h[h.Count-1].Time).TotalSeconds<.075)continue;
            if(h.Count==3)h.RemoveAt(0);
            h.Add(new Reading{Time=s.View.Timestamp,View=s.View,Metres=m});
            if(h.Count<3)continue;
            float min=Mathf.Min(h[0].Metres,Mathf.Min(h[1].Metres,m)),max=Mathf.Max(h[0].Metres,Mathf.Max(h[1].Metres,m));
            if(max-min>.0013f+.18f*Mathf.Min(Mathf.Abs(min),Mathf.Abs(max)) || min*max<0)continue;
            values[e.Kind,e.Slot]=h[0].Metres+h[1].Metres+m-min-max;
            multi[e.Kind,e.Slot]=Vector3.Distance(h[0].View.Origin,h[2].View.Origin)>.10f;
        }
        var changes=new List<PianoWhiteEdgeAdjustment>();bool gaps=false,lips=false;
        for(int k=0;k<2;k++)for(int j=0;j<=whites;j++){
            var value=values[k,j];if(!value.HasValue)continue;
            float m=value.Value;
            // A single viewpoint needs agreement on neighbouring independent physical
            // contours. A clean slot between two faulty slots breaks that support.
            int support=0;
            for(int dir=-1;dir<=1;dir+=2)for(int d=1;d<=3;d++){
                int slot=j+dir*d;if(slot<0 || slot>whites)break;
                var neighbour=values[k,slot];if(!neighbour.HasValue)continue;
                if(neighbour.Value*m<=0 || Mathf.Abs(neighbour.Value-m)>.0023f+.16f*Mathf.Abs(m))break;
                support++;
            }
            if(m!=0 && !multi[k,j] && support<2)continue;
            changes.Add(new PianoWhiteEdgeAdjustment(k,j,m));
            if(m!=0){if(k==0)gaps=true;else lips=true;}
        }
        if(gaps||lips){
            LocalWhiteEdges=changes.ToArray();LastLiveUsedGaps=gaps;LastLiveUsedLips=lips;
            InViewOnly=true;Verified=false;LiveUpdateCount++;
            Status="Refining the visible white-key edges.";
            foreach(var e in changes){
                var votes=recent[Row(e.Kind,e.Slot)];
                if(e.Metres!=0)foreach(var reading in votes)
                    if(!lastLocalViews.Exists(v=>v.Timestamp==reading.Time))lastLocalViews.Add(reading.View);
                votes.Clear();
            }
        }
        // Only an independently checked, broadly supported rigid pose may return corners.
        return false;
    }
}
