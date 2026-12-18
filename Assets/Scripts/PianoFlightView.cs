using UnityEngine;

// The XR rig stays at the piano. Move the nearby debris opposite a virtual trailing
// camera so tracked head translations and rotations remain one-to-one.
internal sealed class PianoFlightView
{
    private readonly Transform root,travel,sky;
    private readonly Transform[] sectors=new Transform[3];
    private readonly Material surfaceMaterial,skyMaterial,foilMaterial,rippleMaterial,beatMaterial;
    private readonly Mesh waveMesh;
    private readonly PianoFlightFold[] folds=new PianoFlightFold[15];
    private static readonly string[] degreeNames={"C","D","E","F","G","A","B"};
    private static readonly int BeatLights=Shader.PropertyToID("_BeatLights");
    private static readonly int DustMotion=Shader.PropertyToID("_DustMotion");
    private static readonly int SunDir=Shader.PropertyToID("_SunDir");
    private readonly Mesh debris;
    private readonly PianoFlightGlider glider;
    private readonly FlightMesh actors=new("Guide star and score",true);
    private readonly FlightMesh trail=new("Played timing stars",true);
    private readonly TextMesh[] noteLabels=new TextMesh[15];
    private readonly TextMesh cue;
    private readonly TextMesh[] rhythmNotes=new TextMesh[8];
    private static readonly Color ivory=FlightMesh.Rgb(0xffefcd),fold=FlightMesh.Rgb(0xb0d8d8),
        blue=FlightMesh.Rgb(0x557f90),orange=FlightMesh.Rgb(0xf09762),mint=FlightMesh.Rgb(0x92ffce),
        lavender=FlightMesh.Rgb(0xe7b4ff),gold=FlightMesh.Rgb(0xffdd85),ink=FlightMesh.Rgb(0x263e50);
    private static readonly string[] counts={"1","2","3","4"};
    private const float Speed=2.0f, GateHeight=.11f, GateDistance=5.30f;
    private bool placed;

    internal PianoFlightView(Transform parent)
    {
        root=new GameObject("Paper Flight space").transform;root.SetParent(parent,false);
        travel=new GameObject("Chase path").transform;travel.SetParent(root,false);
        surfaceMaterial=new Material(Resources.Load<Shader>("FlightSurface"));
        skyMaterial=new Material(Resources.Load<Shader>("FlightSpaceSky"));
        skyMaterial.SetTexture("_SkyTex",Resources.Load<Texture2D>("FlightCelestialSky"));
        skyMaterial.SetTexture("_DustTex",Resources.Load<Texture2D>("FlightCosmicDust"));
        debris=PianoFlightSpace.BuildField();
        for(int i=0;i<sectors.Length;i++)
            sectors[i]=FlightMesh.Place(travel,"Orbital debris",debris,surfaceMaterial);
        var dome=GameObject.CreatePrimitive(PrimitiveType.Sphere);
        dome.name="Celestial sky";sky=dome.transform;sky.SetParent(root,false);sky.localScale=Vector3.one*180;
        var collider=dome.GetComponent<Collider>();collider.enabled=false;Object.Destroy(collider);
        dome.GetComponent<Renderer>().sharedMaterial=skyMaterial;
        FlightMesh.Place(travel,"Flight score",actors.Mesh,surfaceMaterial);
        FlightMesh.Place(travel,"Timing constellation",trail.Mesh,surfaceMaterial);
        glider=new PianoFlightGlider(travel,surfaceMaterial);
        cue=Text(root,.067f);cue.transform.localPosition=new Vector3(0,.71f,2.55f);
        for(int i=0;i<rhythmNotes.Length;i++)rhythmNotes[i]=Text(root,.058f);
        foilMaterial=new Material(Resources.Load<Shader>("PaperFlightFoil"));
        rippleMaterial=new Material(Resources.Load<Shader>("PaperFlightRipple"));waveMesh=PianoFlightFold.MakeWaveMesh();
        beatMaterial=new Material(Resources.Load<Shader>("PaperFlightBeatLights"));
        var lights=FlightMesh.Place(root,"Eight-beat lights",waveMesh,beatMaterial);
        lights.localPosition=new Vector3(0,-.36f,3.55f);
        lights.localScale=new Vector3(.87f,.118f,1);
        for(int i=0;i<folds.Length;i++)
        {
            folds[i]=new PianoFlightFold(travel,PianoFlight.ScalePitch(i),foilMaterial,rippleMaterial,waveMesh);
            noteLabels[i]=Text(travel,.19f);
        }
    }
    private static TextMesh Text(Transform parent,float size)
    {
        var t=QuestPianoApp.Label(parent," ",size,Color.white,TextAnchor.MiddleCenter);
        return t;
    }
    internal void Hide()
    {
        if(root && root.gameObject.activeSelf)root.gameObject.SetActive(false);
        placed=false;
    }
    internal void Dispose()
    {
        Hide();glider.Dispose();Object.Destroy(debris);Object.Destroy(actors.Mesh);Object.Destroy(trail.Mesh);
        foreach(var shape in folds)shape.Dispose();
        Object.Destroy(beatMaterial);Object.Destroy(waveMesh);Object.Destroy(foilMaterial);Object.Destroy(rippleMaterial);
        Object.Destroy(surfaceMaterial);Object.Destroy(skyMaterial);Object.Destroy(root.gameObject);
    }

    internal void Draw(PianoFlight flight,Vector3 eye,Vector3 forward,bool paused,float beatsPerSecond)
    {
        if(!placed)
        {
            root.SetPositionAndRotation(eye,Quaternion.LookRotation(forward,Vector3.up));
            root.gameObject.SetActive(true);placed=true;
        }
        float beat=flight.Beat;
        // Wrap at a matching bend before coordinate precision drops in a long cruise.
        float z=Mathf.Repeat((flight.CourseBeat+4)*Speed,PianoFlightSpace.Tile);
        Vector3 plane=PianoFlightSpace.Path(z);
        Chase(z,out var chase,out var chaseRotation);
        Vector3 direction=(PianoFlightSpace.Path(z+1.3f)-PianoFlightSpace.Path(z-.7f)).normalized;
        travel.localRotation=Quaternion.Inverse(chaseRotation);travel.localPosition=travel.localRotation*-chase;
        sky.localRotation=travel.localRotation;
        foilMaterial.SetVector(SunDir,travel.TransformDirection(new Vector3(.83f,.48f,-.32f)));
        for(int i=0;i<3;i++)sectors[i].localPosition=Vector3.forward*((i-1)*PianoFlightSpace.Tile);
        actors.Clear();
        float turn=PianoFlightSpace.Path(z+2).x+PianoFlightSpace.Path(z-2).x-2*plane.x;
        Quaternion attitude=Quaternion.LookRotation(direction,Vector3.up)*Quaternion.Euler(-5,0,Mathf.Clamp(-turn*55,-10,10));
        glider.Draw(plane,attitude);
        DrawBeatLights(flight,beatsPerSecond,paused);
        Wake(flight,plane,attitude);
        DrawTimingTrail(flight,plane,attitude,chaseRotation,beatsPerSecond);
        // Fixed to the forward route at a comfortable depth. Looking down at the
        // physical keys never moves the target or changes MIDI scoring.
        Vector3 gate=Gate(chase,chaseRotation);
        bool open=false;
        for(int slot=0;slot<folds.Length;slot++)
        {
            int i=0;
            while(i<flight.TargetCount && PianoFlight.ScaleIndex(flight.Pitch(i))!=slot)i++;
            if(i==flight.TargetCount || !DrawFold(flight,i,slot,z,gate,chaseRotation,beatsPerSecond))
            {
                folds[slot].Hide();noteLabels[slot].gameObject.SetActive(false);
                continue;
            }
            open|=flight.InGate(i) && float.IsNegativeInfinity(flight.ClearedAt[i]);
        }
        if(flight.TargetCount>0)
        {
            float size=open?.105f:.069f;
            Star(actors,gate+chaseRotation*Vector3.forward*.055f,chaseRotation,size,open?ivory:gold);
        }
        string prompt=paused?"Paused":flight.CountingIn?
            (flight.MetronomeCount==0?flight.HandCue:flight.HandCue+"   "+counts[flight.MetronomeCount-1]):
            beat-flight.FeedbackBeat<.65f && flight.Feedback.Length>0?flight.Feedback:
            beat<1.35f && flight.Transition.Length>0?flight.Transition:flight.Instruction;
        QuestPianoApp.Put(cue,prompt,1.23f);
        bool score=flight.TargetCount>0 && !paused;
        for(int i=0;i<rhythmNotes.Length;i++)
        {
            var slot=rhythmNotes[i];slot.gameObject.SetActive(score && i<flight.CallLength);
            if(!slot.gameObject.activeSelf)continue;
            slot.transform.localPosition=new Vector3((i-(flight.CallLength-1)*.5f)*.14f,.597f,2.55f);
            int pitch=0;
            for(int n=0;n<flight.TargetCount;n++)if(flight.CallBeat(n)==i)pitch=flight.Pitch(n);
            slot.color=pitch==0?fold:PitchColor(pitch);
            QuestPianoApp.Put(slot,pitch==0?"–":degreeNames[PianoScale.CMajor.DegreeOf(pitch)],.12f);
        }
        // The compact score shows the four beat positions, including rests.
        Vector3 Hud(float x,float y)=>chase+chaseRotation*new Vector3(x,y,2.60f);
        if(score && beat>=0)
        {
            float x=((Mathf.FloorToInt(beat)%flight.CallLength)-(flight.CallLength-1)*.5f)*.1425f;
            actors.Quad(Hud(x-.034f,.551f),Hud(x+.034f,.551f),Hud(x+.034f,.541f),Hud(x-.034f,.541f),gold);
        }
        actors.Upload();
    }

    private void DrawBeatLights(PianoFlight flight,float bps,bool paused)
    {
        int count=flight.MetronomeCount;
        float pulse=0,approach=0;
        if(!paused && count>0)
        {
            float phase=flight.BeatPhase;
            float decay=Mathf.Min(.62f,(count==8?.43f:.28f)*bps);
            pulse=1-Mathf.SmoothStep(0,1,phase/decay);
            float lead=Mathf.Min(.32f,.36f*bps);
            if(!flight.CountingIn || count<4)
                approach=Mathf.SmoothStep(0,1,(phase-1+lead)/lead);
        }
        beatMaterial.SetVector(BeatLights,new Vector4(paused?-1:count-1,pulse,approach,flight.CountingIn?1:0));
    }

    private static void Star(FlightMesh mesh,Vector3 p,Quaternion frame,float r,Color color)
    {
        Vector3 x=frame*Vector3.right*r,y=frame*Vector3.up*r;
        for(int i=-1;i<=1;i+=2)
        for(int j=-1;j<=1;j+=2)
        {
            var shoulder=p+(x*i+y*j)*.22f;
            mesh.Face(p,p+x*i,shoulder,color);mesh.Face(p,shoulder,p+y*j*1.22f,color);
        }
        x*=.27f;y*=.29f;
        mesh.Quad(p+x,p+y,p-x,p-y,ivory);
    }

    private void DrawTimingTrail(PianoFlight flight,Vector3 plane,Quaternion attitude,Quaternion frame,float bps)
    {
        trail.Clear();
        // A star is born at the fold and falls into the wake. Adjacent played
        // beats join; a silent beat leaves space between the constellations.
        const float life=4.5f;
        int nearest=Mathf.FloorToInt(flight.CourseBeat+.5f);
        Vector3 previous=default;
        int previousBeat=int.MinValue;
        float newest=2,older=2;
        for(int due=nearest-5;due<=nearest;due++)
        {
            var mark=flight.StarAt(due);
            float age=flight.CourseBeat-mark.Attack;
            if(mark.Grade==PianoFlight.Timing.Empty || age<0 || age>=life)continue;
            bool onTime=mark.Grade==PianoFlight.Timing.Center;
            if(onTime && age<1.6f){older=newest;newest=age;}
            float drift=onTime?0:Mathf.Sign(mark.ErrorSeconds)*Mathf.Lerp(.19f,.36f,Mathf.Clamp01((Mathf.Abs(mark.ErrorSeconds)-.10f)/.22f));
            float emerge=Mathf.SmoothStep(0,1,age/.32f);
            var star=plane+attitude*new Vector3(drift*(.64f+.36f*emerge),.067f-age*.057f,-.42f-age*.218f);
            Color tint=onTime?FlightMesh.Rgb(0x88ecff):mark.Grade==PianoFlight.Timing.Early?orange:lavender;
            float fade=1-Mathf.SmoothStep(0,1,(age-3.25f)/1.25f);
            Color lit=Color.Lerp(FlightMesh.Rgb(0x1e2a40),tint,fade);
            if(previousBeat==due-1)
            {
                Vector3 offset=frame*Vector3.right*.0045f;
                trail.Quad(previous-offset,previous+offset,star+offset,star-offset,Color.Lerp(ink,lit,.72f));
            }
            Star(trail,star,frame,.042f*fade*(1+.58f*Mathf.Exp(-age*9)),lit);
            previous=star;previousBeat=due;

            float t=age/(.38f*bps);
            if(t>=1)continue;
            // A pair of highlights runs along the paper from the tail seam to
            // the tips after a played note.
            for(int side=-1;side<=1;side+=2)
            {
                Vector3 seam=new Vector3(.08f*side,.042f,-.277f);
                Vector3 tip=PianoFlightGlider.TrailSocket(side)+Vector3.up*.024f;
                Vector3 at=plane+attitude*Vector3.Lerp(seam,tip,t);
                Vector3 back=plane+attitude*Vector3.Lerp(seam,tip,Mathf.Max(0,t-.43f));
                Vector3 edge=attitude*Vector3.forward*(.018f*(1-t));
                trail.Quad(back-edge,back+edge,at+edge,at-edge,lit);
                Star(trail,at,frame,.032f*(1-t),lit);
            }
        }
        // Both waves have faded before a third centered strike can arrive.
        // Sampling the musical clock keeps the slow drift continuous across phrases.
        float phase=Mathf.Repeat(flight.CourseBeat,48f)*(2*Mathf.PI/48f);
        skyMaterial.SetVector(DustMotion,new Vector4(Mathf.Cos(phase),Mathf.Sin(phase),newest,older));
        trail.Upload();
    }

    internal static Color PitchColor(int pitch)=>PianoScale.CMajor.DegreeOf(pitch) switch {
        0=>mint,1=>FlightMesh.Rgb(0xa9d9ff),2=>gold,3=>lavender,4=>FlightMesh.Rgb(0xffad87),
        5=>FlightMesh.Rgb(0xd2ed9a),6=>FlightMesh.Rgb(0xf1a7be),_=>fold
    };
    private void Wake(PianoFlight flight,Vector3 plane,Quaternion attitude)
    {
        foreach(var stroke in flight.Ribbon)
        {
            float last=Mathf.Min(stroke.End,flight.Beat);
            float age=flight.Beat-last;
            if(age>1.15f)continue;
            float first=Mathf.Max(stroke.Start,last-.68f);
            Color color=Color.Lerp(blue,PitchColor(stroke.Pitch),.20f+.80f*stroke.Resonance);
            for(int side=-1;side<=1;side+=2)
            {
                Vector3 At(float emitted)
                {
                    Vector3 socket=PianoFlightGlider.TrailSocket(side);
                    return plane+attitude*(socket+Vector3.back*((flight.Beat-emitted)*Speed));
                }
                Vector3 prev=At(last);
                for(int i=1;i<=6;i++)
                {
                    float t=i/6f;
                    Vector3 next=At(Mathf.Lerp(last,first,t));
                    float width=(.005f+.012f*stroke.Resonance)*(1-age/1.15f);
                    Vector3 a=Vector3.up*(width*(1-(i-1)/6f)),b=Vector3.up*(width*(1-t));
                    actors.Quad(prev+a,next+b,next-b,prev-a,color);
                    prev=next;
                }
            }
        }
    }

    private static void Chase(float z,out Vector3 position,out Quaternion rotation)
    {
        position=PianoFlightSpace.Path(z-3f)+Vector3.up*.80f;
        var gaze=PianoFlightSpace.Path(z+.85f)-PianoFlightSpace.Path(z-3f);
        rotation=Quaternion.LookRotation(Vector3.ProjectOnPlane(gaze,Vector3.up),Vector3.up);
    }
    private static Vector3 Gate(Vector3 chase,Quaternion frame)=>chase+frame*new Vector3(0,GateHeight,GateDistance);

    private bool DrawFold(PianoFlight flight,int index,int slot,float z,Vector3 gate,Quaternion frame,float bps)
    {
        int pitch=flight.Pitch(index);
        float age=flight.PassAge(index),release=-1,strength=0;
        bool hit=!float.IsNegativeInfinity(flight.ClearedAt[index]);
        if(hit)
        {
            float elapsed=Mathf.Max(0,flight.Beat-flight.ClearedAt[index]);
            release=elapsed/(bps*PianoFlightFold.ReleaseSeconds);
            if(release>=1)return false;
            // Keep the opening foil and ripple where this strike happened in space.
            Chase(z-elapsed*Speed,out var oldChase,out frame);
            gate=Gate(oldChase,frame);
            age=flight.ClearedAt[index]-(flight.CallLength+flight.CallBeat(index));strength=flight.Centering(index);
        }
        else if(age < -PianoFlight.ApproachBeats || age > PianoFlight.ExitBeats)return false;
        var offset=PianoFlight.TargetOffset(pitch,age);
        Vector3 center=gate+frame*new Vector3(offset.x,offset.y,offset.z);
        float scale=Mathf.SmoothStep(0,1,(age+PianoFlight.ApproachBeats)/.32f);
        Color accent=PitchColor(pitch);
        folds[slot].Draw(pitch,age,center,frame,scale,accent,1-Mathf.Clamp01(Mathf.Abs(age)/.35f),release,strength);
        var label=noteLabels[slot];
        label.gameObject.SetActive(!hit && scale>.42f);
        if(!label.gameObject.activeSelf)return true;
        Vector3 loc=center+Vector3.up*PianoFlightFold.LabelHeight;
        label.transform.SetLocalPositionAndRotation(loc,frame);
        label.color=flight.InGate(index)?Color.white:accent;
        string caption=flight.Label(index);
        float halfWidth=caption.Length>2?.33f:.143f;
        QuestPianoApp.Put(label,caption,halfWidth*1.94f);
        Vector3 right=frame*Vector3.right*halfWidth,up=Vector3.up*.092f,backing=frame*Vector3.forward*.033f;
        actors.Quad(loc-right-up+backing,loc+right-up+backing,loc+right+up+backing,loc-right+up+backing,ink);
        return true;
    }
}
