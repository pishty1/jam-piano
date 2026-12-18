using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Key strikes and voice-leading arcs share a single stereo mesh for the active flock.
internal sealed class PianoFlockTrails
{
    readonly Func<int,PianoKeySurface> surface;
    readonly Mesh mesh;
    readonly Material ink;
    readonly List<Vector3> vertices=new(256);
    readonly List<Color32> colors=new(256);
    readonly List<int> indices=new(384);
    readonly Color[] palette=new Color[12];

    internal PianoFlockTrails(Transform flock,Func<int,PianoKeySurface> surface)
    {
        this.surface=surface;
        var trails=new GameObject("Flock note trails");
        trails.transform.SetParent(flock,false);
        mesh=new Mesh {name="Flock note trails"};
        mesh.MarkDynamic();
        trails.AddComponent<MeshFilter>().sharedMesh=mesh;
        ink=new Material(Resources.Load<Shader>("JamFlockTrails"));
        var renderer=trails.AddComponent<MeshRenderer>();
        renderer.sharedMaterial=ink;
        renderer.shadowCastingMode=ShadowCastingMode.Off;
        renderer.receiveShadows=false;
        for(int pc=0;pc<12;pc++)palette[pc]=Color.HSVToRGB(pc/12f,.70f,1);
    }

    internal Vector3? KeyOrigin(int note,float width,float depth)
    {
        if(surface!=null)return surface(note)?.RearLanding;
        // The standalone replay uses a nominal 88-key bed.
        if(note<21 || note>108)return null;
        return new Vector3(Mathf.InverseLerp(21,108,note)*width,0,depth);
    }

    internal void Draw(PianoPractice music,Vector3 flockOffset,float width,float depth,float now,
        PianoVoiceLeading leading=null)
    {
        vertices.Clear();colors.Clear();indices.Clear();
        float travel=leading?.Progress(now)??1;
        for(int note=0;note<music.AuroraVoices.Length;note++){
            var voice=music.AuroraVoices[note];
            float age=(now-voice.attack)/.34f;
            if(voice.strength>0 && age>=0 && age<1 && KeyOrigin(note,width,depth) is Vector3 origin){
                Vector3 start=origin-flockOffset+Vector3.up*.012f;
                Vector3 direction=new Vector3(0,.22f,.52f)*(.5f+.5f*voice.strength);
                float head=.06f+.94f*age;
                float size=(.003f+.005f*voice.strength)*(1-age*age);
                Color color=palette[note%12]*(.55f+.45f*voice.strength);
                Segment(start+direction*Mathf.Max(0,head-.28f),start+direction*head,
                    size*.25f,size,color*.4f,Color.Lerp(color,Color.white,.35f));
            }
            if(travel>=1)continue;
            int dest=leading.Destination[note];
            if(dest<0 || dest==note)continue;
            // Trace only a moving voice. Shared tones keep their place in the flock.
            float end=Mathf.SmoothStep(0,1,Mathf.Clamp01(travel*1.25f));
            float begin=Mathf.Max(0,end-.38f);
            float thickness=.024f*Mathf.Clamp01((1-travel)*5);
            Vector3 prior=Arc(note,dest,begin);
            for(int i=1;i<=6;i++){
                float part=i/6f;
                Vector3 next=Arc(note,dest,Mathf.Lerp(begin,end,part));
                Color tail=palette[note%12],tip=Color.Lerp(palette[dest%12],Color.white,.65f);
                Segment(prior,next,thickness*(i-1)/6f,thickness*part,
                    Color.Lerp(tail,tip,(i-1)/6f),Color.Lerp(tail,tip,part));
                prior=next;
            }
        }
        if(vertices.Count==0 && mesh.vertexCount==0)return;
        mesh.Clear();
        if(vertices.Count==0)return;
        mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetTriangles(indices,0);
    }

    static Vector3 Arc(int from,int to,float t)
    {
        float arch=Mathf.Sin(Mathf.PI*t);
        return new Vector3((Mathf.Lerp(from,to,t)-60)*.072f,
            .37f+arch*(.36f+Mathf.Min(Mathf.Abs(to-from)*.08f,1.3f)),.45f*arch);
    }

    void Segment(Vector3 from,Vector3 to,float tail,float head,Color start,Color end)
    {
        Vector3 delta=to-from;
        if(delta.sqrMagnitude<.00000001f)return;
        Vector3 side=new Vector3(delta.y,-delta.x,0).normalized;
        int i=vertices.Count;
        vertices.Add(from-side*tail);vertices.Add(from+side*tail);
        vertices.Add(to+side*head);vertices.Add(to-side*head);
        colors.Add(start);colors.Add(start);colors.Add(end);colors.Add(end);
        indices.Add(i);indices.Add(i+1);indices.Add(i+2);
        indices.Add(i);indices.Add(i+2);indices.Add(i+3);
    }

    internal void Dispose(){UnityEngine.Object.Destroy(mesh);UnityEngine.Object.Destroy(ink);}
}
