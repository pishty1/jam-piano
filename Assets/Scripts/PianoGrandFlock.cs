using UnityEngine;
using UnityEngine.Rendering;

// Only the keyboard envelopes cross from CPU to GPU. Positions and velocities
// stay in ping-pong buffers shared by the compute and stereo render passes.
internal sealed class PianoGrandFlock
{
    internal const int Count=3072;
    readonly GameObject root;
    readonly Material material;
    readonly ComputeShader program;
    readonly Mesh mesh;
    ComputeBuffer previous,next;
    readonly ComputeBuffer field,facing;
    readonly Vector4[] keys=new Vector4[128];
    readonly PianoVoiceLeading leading=new PianoVoiceLeading();
    readonly Vector4[] strikes=new Vector4[128];
    readonly float[] lastAttack=new float[128];
    readonly int[] familySource=new int[12];
    readonly PianoFlockTrails trails;
    readonly int tune,fly;
    int run=-1,frame,observedMask,observedBass,observedTarget,candidateRoot,candidateShape;
    int chordMask,chordBass,chordRoot,shape;
    float bassWave,treble,phase,lastHarmony,changedAt,canopy,skyHue;
    // Per note name: number of sounding keys, then the two newest strike envelopes.
    internal readonly Vector4[] ChartPitches=new Vector4[12];
    internal Vector4 Sky=>new Vector4(bassWave,treble,canopy,skyHue/360f);

    internal PianoGrandFlock(Transform parent,System.Func<int,PianoKeySurface> surface=null)
    {
        program=Object.Instantiate(Resources.Load<ComputeShader>("JamGrandFlock"));
        tune=program.FindKernel("Tune");fly=program.FindKernel("Fly");
        previous=new ComputeBuffer(Count,32);next=new ComputeBuffer(Count,32);field=new ComputeBuffer(128,16);
        // Only the bird owning an index reads and writes its visual yaw and pitch.
        facing=new ComputeBuffer(Count,2*sizeof(float));
        program.SetBuffer(fly,"_Facing",facing);
        root=new GameObject("Symphonic flock");
        root.transform.SetParent(parent,false);
        trails=new PianoFlockTrails(root.transform,surface);
        mesh=new Mesh{name="Symphonic flock wings"};
        Vector3[] wing={new Vector3(0,0,2),new Vector3(-1.3f,.1f,-.6f),new Vector3(0,.5f,0),new Vector3(1.3f,.1f,-.6f),new Vector3(0,0,-3.5f)};
        int[] faces={0,1,2,0,2,3,1,4,2,2,4,3};
        var vertices=new Vector3[Count*wing.Length];
        var uv=new Vector2[vertices.Length];
        var indices=new int[Count*faces.Length];
        for(int i=0;i<Count;i++)
        {
            for(int j=0;j<wing.Length;j++){
                vertices[i*wing.Length+j]=wing[j];
                uv[i*wing.Length+j]=new Vector2(i,j==0?1:j==2?.55f:0);
            }
            for(int j=0;j<faces.Length;j++)indices[i*faces.Length+j]=i*wing.Length+faces[j];
        }
        mesh.vertices=vertices;mesh.uv=uv;mesh.triangles=indices;
        mesh.bounds=new Bounds(Vector3.zero,Vector3.one*25);mesh.UploadMeshData(true);
        root.AddComponent<MeshFilter>().sharedMesh=mesh;
        material=new Material(Resources.Load<Shader>("JamGrandBird"));
        material.SetBuffer("_Facing",facing);
        var renderer=root.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=material;renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
    }

    internal static Vector3 Center(float width,float depth) => new Vector3(width*.5f,1.65f,depth+4.3f);

    internal void Draw(PianoPractice music,float width,float depth,float clearing=0)
    {
        bool reset=!root.activeSelf || run!=music.RunId || frame==0;
        root.SetActive(true);run=music.RunId;
        root.transform.localPosition=Center(width,depth);
        float dt=Mathf.Min(.05f,Time.unscaledDeltaTime),now=Time.unscaledTime;
        if(reset){
            phase=canopy=skyHue=0;
            observedMask=-1;shape=chordMask=chordRoot=0;chordBass=-1;
            lastHarmony=float.NegativeInfinity;
            leading.Reset();
            System.Array.Fill(lastAttack,float.NegativeInfinity);
        }
        System.Array.Fill(familySource,-1);
        System.Array.Clear(ChartPitches,0,ChartPitches.Length);
        phase+=dt;bassWave=treble=0;
        int held=0,lowest=-1;
        for(int i=0;i<keys.Length;i++)
        {
            var voice=music.AuroraVoices[i];
            float energy=voice.strength*Mathf.Clamp01(1-Mathf.Max(0,now-voice.release)*1.8f);
            float attack=voice.strength*Mathf.Clamp01(1-(now-voice.attack)*2.5f);
            keys[i]=new Vector4(energy,attack,0,0);
            // An exact pitch always keeps its own attack, even in a doubled octave.
            float age=now-voice.attack;
            strikes[i]=new Vector4(age,voice.strength,i,voice.attack!=lastAttack[i]?1:0);
            lastAttack[i]=voice.strength>0?voice.attack:float.NegativeInfinity;
            int pc=i%12;
            if(voice.strength>0){
                AddChartStrike(ref ChartPitches[pc],age);
                if(voice.previousAttack is float previousTime)
                    AddChartStrike(ref ChartPitches[pc],now-previousTime);
            }
            if(voice.strength>0 && age>=0 && age<.55f){
                int other=familySource[pc];
                if(other<0 || voice.attack>music.AuroraVoices[other].attack ||
                    (voice.attack==music.AuroraVoices[other].attack && voice.strength>strikes[other].y))
                    familySource[pc]=i;
            }
            if(i<55)bassWave=Mathf.Max(bassWave,attack);
            if(i>=72)treble=Mathf.Max(treble,attack);
            leading.Held[i]=voice.strength>0 && now<voice.release;
            if(!leading.Held[i])continue;
            ChartPitches[pc].x++;
            ChartPitches[pc].w=(int)ChartPitches[pc].w | (1<<PianoTonnetzChart.Octave(i));
            held|=1<<(i%12);
            if(lowest<0)lowest=i%12;
        }
        for(int pc=0;pc<12;pc++)
            if(ChartPitches[pc].x==0 && familySource[pc]>=0)
                ChartPitches[pc].w=1<<PianoTonnetzChart.Octave(familySource[pc]);
        int preferred=music.ExploredScale?.IsJam==true?music.ExploredScale.JamBassPitch(Mathf.Max(0,music.ExploredChord)):-1;
        UpdateHarmony(held,lowest,preferred,now,dt);
        leading.Observe(now,candidateShape!=0,candidateRoot);
        float progress=leading.Progress(now);
        for(int n=0;n<keys.Length;n++){
            keys[n].z=leading.Destination[n]+1;
            keys[n].w=leading.Arrival[n]?1:0;
            int source=familySource[n%12];
            if(source>=0 && (strikes[n].y<=0 || strikes[n].x>=.55f))strikes[n]=strikes[source];
        }
        program.SetVectorArray("_Strikes",strikes);
        program.SetFloat("_LessonClearing",clearing);
        program.SetInt("_Count",Count);
        program.SetInt("_Resolution",(int)leading.Resolution);
        program.SetFloat("_Travel",progress);
        program.SetVectorArray("_Keys",keys);
        program.SetInt("_Root",chordRoot);program.SetInt("_Chord",chordMask);program.SetInt("_Shape",shape);
        program.SetInt("_BassClass",chordBass);program.SetInt("_Frame",frame++);
        program.SetInt("_Reset",reset?1:0);program.SetFloat("_Dt",dt);program.SetFloat("_TimeNow",phase);
        program.SetFloat("_Bass",bassWave);program.SetFloat("_Treble",treble);
        program.SetBuffer(tune,"_Field",field);program.Dispatch(tune,2,1,1);
        program.SetBuffer(fly,"_Field",field);program.SetBuffer(fly,"_Previous",previous);
        program.SetBuffer(fly,"_Next",next);program.Dispatch(fly,Count/64,1,1);
        (previous,next)=(next,previous);
        material.SetBuffer("_Birds",previous);
        trails.Draw(music,root.transform.localPosition,width,depth,now,leading);
    }

    static void AddChartStrike(ref Vector4 pitch,float age)
    {
        float pulse=1-age/.45f;
        if(pulse>pitch.y){
            pitch.z=pitch.y;
            pitch.y=pulse;
        }else if(pulse>pitch.z) pitch.z=pulse;
    }

    void UpdateHarmony(int held,int bass,int target,float now,float dt)
    {
        if(held!=observedMask || bass!=observedBass || target!=observedTarget){
            observedMask=held;observedBass=bass;observedTarget=target;changedAt=now;
            candidateShape=0;
            if(PianoPractice.TryRecognizeChord(held,bass,target,out candidateRoot,out string quality)){
                candidateShape=quality switch {
                    "" or "6" or "add9"=>1, "m" or "m6" or "madd9"=>2,
                    "sus2" or "sus4" or "7sus4"=>3, "dim" or "aug" or "dim7" or "m7b5"=>4,
                    "5"=>0, _=>5
                };
            }
        }
        if(candidateShape!=0){
            lastHarmony=now;
            if(shape==0 || now-changedAt>=.10f){
                shape=candidateShape;chordRoot=candidateRoot;chordMask=held;chordBass=bass;
            }
        }else if(now-lastHarmony>=.16f){
            shape=chordMask=0;chordBass=-1;
        }
        float blend=1-Mathf.Exp(-7*dt);
        if(canopy<.001f)skyHue=chordRoot*30;
        else skyHue=Mathf.Repeat(Mathf.LerpAngle(skyHue,chordRoot*30,blend),360);
        canopy=Mathf.Lerp(canopy,shape==0?0:.85f,blend);
    }
    private struct BirdSample { public Vector4 pose,motion; }

    // Read back only after the opt-in benchmark, outside its timing window.
    internal string CheckSimulation()
    {
        var birds=new BirdSample[Count];
        previous.GetData(birds);
        int moving=0;
        for(int i=0;i<Count;i++)
        {
            var velocity=birds[i].motion;
            float speed2=velocity.x*velocity.x+velocity.y*velocity.y+velocity.z*velocity.z;
            if(speed2>.000001f && speed2<16 && Mathf.Abs(birds[i].pose.x)<12)moving++;
        }
        return moving+"/"+Count+" moving in bounds";
    }
    // Device replay probe, outside the frame-timing window.
    internal float MeanSpeed(int pitch,bool exact=false)
    {
        var birds=new BirdSample[Count];
        previous.GetData(birds);
        float speed=0;int matches=0;
        for(int i=0;i<Count;i++){
            int note=21+i%88;
            if((exact?note:note%12)!=pitch)continue;
            Vector4 v=birds[i].motion;
            speed+=Mathf.Sqrt(v.x*v.x+v.y*v.y+v.z*v.z);
            matches++;
        }
        return speed/matches;
    }
    internal void Hide(){root.SetActive(false);}
    internal void Dispose(){
        trails.Dispose();
        previous.Release();next.Release();field.Release();facing.Release();
        Object.Destroy(mesh);Object.Destroy(material);Object.Destroy(program);Object.Destroy(root);
    }
}
