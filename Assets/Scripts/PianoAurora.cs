using UnityEngine;

// Samples played notes into a texture for the surrounding sky.
internal sealed class PianoAurora
{
    private const int Bands=5;
    private readonly System.Func<int,PianoKeySurface> surface;
    private const int Resolution=256;
    private readonly Color[] field=new Color[Resolution];
    private readonly Color[,] ripples=new Color[Bands,Resolution];
    private readonly Color32[] pixels=new Color32[Resolution*(Bands+1)];
    private Texture2D skyNotes;
    internal Texture2D SkyNotes
    {
        get
        {
            if(!skyNotes)
            {
                skyNotes=new Texture2D(Resolution,Bands+1,TextureFormat.RGBA32,false,true)
                    {wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
                UploadField();
            }
            return skyNotes;
        }
    }

    private void UploadField()
    {
        for(int i=0;i<Resolution;i++)pixels[i]=field[i];
        for(int band=0;band<Bands;band++)
            for(int i=0;i<Resolution;i++)
                pixels[(band+1)*Resolution+i]=ripples[band,i];
        skyNotes.SetPixels32(pixels);
        skyNotes.Apply(false,false);
    }

    private void SampleNotes(PianoPractice music,float width,float now)
    {
        System.Array.Clear(field,0,field.Length);
        System.Array.Clear(ripples,0,ripples.Length);
        bool jam=music.ExploredScale?.IsJam==true;
        for(int note=0;note<128;note++)
        {
            var voice=music.AuroraVoices[note];
            float released=Mathf.Max(0,now-voice.release);
            if(voice.strength<=0 || released>=.85f)continue;
            var key=surface(note);
            if(key==null)continue;
            float age=Mathf.Max(0,now-voice.attack);
            float register=Mathf.InverseLerp(21,108,note);
            float center=key.LabelPosition.x/width*(Resolution-1);
            float spread=Mathf.Lerp(8f,3f,register)+Mathf.Min(age,.5f)*9;
            if(jam)spread*=1.6f;
            float intensity=(.23f+.77f*voice.strength)*Mathf.Pow(1-released/.85f,2)*
                (.45f+.55f*Mathf.Exp(-2.3f*age));
            Color hue=Color.HSVToRGB((note%12)/12f,.76f,1);
            // Launch a pair of crests at the key. Each successive curtain catches
            // the strike a little later, like a wave moving away from the player.
            for(int band=0;band<Bands;band++)
            {
                float travel=age-band*.055f;
                if(travel<0 || travel>=.70f)continue;
                float radius=travel*Mathf.Lerp(38,74,register);
                float breadth=Mathf.Lerp(10,6,register)+travel*4;
                if(jam)breadth*=1.6f;
                float power=(.35f+.65f*voice.strength)*(1-travel/.70f);
                if(jam)power*=1.55f;
                int low=Mathf.Max(0,Mathf.FloorToInt(center-radius-breadth));
                int high=Mathf.Min(Resolution-1,Mathf.CeilToInt(center+radius+breadth));
                for(int i=low;i<=high;i++)
                {
                    float crest=Mathf.Clamp01(1-Mathf.Abs(Mathf.Abs(i-center)-radius)/breadth);
                    ripples[band,i]+=new Color(hue.r,hue.g,hue.b,1)*(crest*crest*power);
                }
            }
            for(int i=Mathf.Max(0,Mathf.FloorToInt(center-spread));i<=Mathf.Min(Resolution-1,center+spread);i++)
            {
                float distance=Mathf.Abs(i-center)/spread;
                float wave=.75f+.25f*Mathf.Cos(distance*6-age*Mathf.Lerp(5,15,register));
                float light=(jam?1.45f:1f)*intensity*(1-distance)*(1-distance)*wave;
                field[i]+=new Color(hue.r,hue.g,hue.b,1)*light;
            }
        }
        if(skyNotes)UploadField();
    }

    private float phase,harmony,lastDraw,echoVelocity;
    internal float Phase=>phase;
    internal float Echo {get;private set;}
    // Motion components: lift, downward sweep, twisting folds, rolling pulse.
    internal Vector4 Motion {get;private set;}
    private static readonly Vector4[] motions={new Vector4(1,0,0,0),new Vector4(0,1,0,0),
        new Vector4(0,0,1,0),new Vector4(.4f,0,0,1),new Vector4(0,.2f,.45f,.6f)};

    private int run=-1;
    internal PianoAurora(System.Func<int,PianoKeySurface> surface) { this.surface=surface; }
    internal void Dispose(){if(skyNotes)Object.Destroy(skyNotes);}

    internal void Update(PianoPractice music,float width)
    {
        float now=Time.unscaledTime;
        if(run==music.RunId && now-lastDraw<1f/30f)return;
        float dt=run==music.RunId?Mathf.Min(now-lastDraw,.1f):0;
        if(run!=music.RunId){phase=0;harmony=.5f;Echo=echoVelocity=0;Motion=Vector4.zero;run=music.RunId;}
        harmony=Mathf.Lerp(harmony,music.PerformanceHarmony,1-Mathf.Exp(-3*dt));
        phase+=dt*music.BeatsPerSecond*Mathf.PI*.5f;
        lastDraw=now;
        SampleNotes(music,width,now);
        float attack=0;
        foreach(var voice in music.AuroraVoices)
            if(voice.strength>0)attack+=voice.strength*Mathf.Exp(-4*(now-voice.attack));
        Echo=Mathf.SmoothDamp(Echo,Mathf.Clamp01(attack),ref echoVelocity,music.ExploredScale?.IsJam==true?.10f:.32f,10,dt);
        int mode=music.Tonality.Mode;
        Motion=Vector4.Lerp(Motion,mode>=0?motions[mode]:Vector4.zero,1-Mathf.Exp(-2*dt));
    }
}
