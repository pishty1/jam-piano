using UnityEngine;

internal sealed class PianoImmersiveStage
{
    private readonly Transform sky;
    private readonly Material skyInk;
    private static readonly int Harmony=Shader.PropertyToID("_Harmony"), Beat=Shader.PropertyToID("_Beat");
    private PianoScale chartScale;
    private readonly Vector4[] scaleNotes=new Vector4[12];
    private float harmony=.5f,beat;
    private int run=-1;
    private PianoOverlay.World current;
    private PianoGrandFlock grandFlock;
    internal PianoTonnetzChart Chart { get; private set; }
    private readonly System.Func<int,PianoKeySurface> surface;

    internal PianoImmersiveStage(Transform keyboard,System.Func<int,PianoKeySurface> surface=null)
    {
        this.surface=surface;
        skyInk=new Material(Resources.Load<Shader>("JamAuroraSky"));
        skyInk.SetTexture("_ChartNotes",Resources.Load<Texture2D>("FlockChartNotes"));
        var octaveColors=new Vector4[PianoTonnetzChart.OctaveColors.Length];
        for(int i=0;i<octaveColors.Length;i++){
            Color color=PianoTonnetzChart.OctaveColors[i];
            octaveColors[i]=QualitySettings.activeColorSpace==ColorSpace.Linear ? color.linear : color;
        }
        skyInk.SetVectorArray("_OctaveColors",octaveColors);
        sky=Surface(keyboard,"Aurora sky",PrimitiveType.Sphere,skyInk);
        sky.localScale=Vector3.one*24;
    }

    private static Transform Surface(Transform parent,string name,PrimitiveType shape,Material ink)
    {
        var go=GameObject.CreatePrimitive(shape);
        go.name=name;
        var collider=go.GetComponent<Collider>();
        collider.enabled=false;
        Object.Destroy(collider);
        go.transform.SetParent(parent,false);
        var renderer=go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial=ink;
        renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows=false;
        return go.transform;
    }

    internal void Draw(float width,float depth,PianoPractice music,PianoAurora aurora,PianoOverlay.World world)
    {
        if(!SystemInfo.supportsComputeShaders) world=PianoOverlay.World.Aurora;
        if(current!=world)
        {
            current=world;
            if(world==PianoOverlay.World.GrandFlock)skyInk.EnableKeyword("JAM_FLOCK");
            else skyInk.DisableKeyword("JAM_FLOCK");
        }
        if(run!=music.RunId){run=music.RunId;harmony=.5f;beat=0;}
        float dt=Mathf.Min(.1f,Time.unscaledDeltaTime);
        harmony=Mathf.Lerp(harmony,music.PerformanceHarmony,1-Mathf.Exp(-3*dt));
        beat+=dt*music.BeatsPerSecond;
        sky.localPosition=new Vector3(width*.5f,.65f,-.35f);
        if(world==PianoOverlay.World.GrandFlock)
        {
            grandFlock??=new PianoGrandFlock(sky.parent,surface);
            if(music.Tonnetz!=null)Chart??=new PianoTonnetzChart(sky,skyInk);
            var flockCenter=PianoGrandFlock.Center(width,depth);
            float clearing=Chart?.Draw(music,flockCenter) ?? 0;
            grandFlock.Draw(music,width,depth,clearing);
            skyInk.SetVector("_Flock",grandFlock.Sky);
            skyInk.SetVectorArray("_ChartPitches",grandFlock.ChartPitches);
            var scale=music.ExploredScale;
            UpdateChartScale(music.Tonnetz!=null || scale?.IsJam==true ? scale : null);
            skyInk.SetFloat(Beat,beat);
            return;
        }
        Chart?.Hide();
        grandFlock?.Hide();
        skyInk.SetTexture("_Notes",aurora!=null ? aurora.SkyNotes : Texture2D.blackTexture);
        skyInk.SetFloat(Harmony,harmony);
        skyInk.SetFloat(Beat,aurora?.Phase??beat);
        skyInk.SetFloat("_Echo",aurora?.Echo??0);
        skyInk.SetVector("_Motion",aurora?.Motion??Vector4.zero);
    }

    private void UpdateChartScale(PianoScale scale)
    {
        if(scale==chartScale)return;
        chartScale=scale;
        System.Array.Clear(scaleNotes,0,scaleNotes.Length);
        if(scale!=null){
            int tonic=scale.RootNote(0);
            for(int degree=0;degree<scale.NoteCount;degree++){
                int note=scale.RootNote(degree);
                int next=degree+1<scale.NoteCount ? scale.RootNote(degree+1) : tonic+12;
                for(int n=note;n<next;n++){
                    int pitch=n%12;
                    float step=degree+(float)(n-note)/(next-note);
                    // Offset the MIDI octave to start the color cycle at the jam tonic.
                    float offset=step/scale.NoteCount-(pitch<tonic%12 ? 1 : 0);
                    scaleNotes[pitch]=new Vector4(offset,n==note?1:0,n==tonic?1:0,0);
                }
            }
        }
        skyInk.SetVectorArray("_ScaleNotes",scaleNotes);
    }

    internal void SetVisible(bool value)
    {
        sky.gameObject.SetActive(value);
        if(!value){ Chart?.Hide(); grandFlock?.Hide(); }
    }

    internal void Dispose()
    {
        grandFlock?.Dispose();
        Object.Destroy(skyInk);
    }
}
