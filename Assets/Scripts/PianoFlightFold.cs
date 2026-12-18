using System.Collections.Generic;
using UnityEngine;

// A closed strip of foil with a folded cross-section. Each side carries its own
// hinge in UV1 so the same geometry can open at contact without spawning pieces.
internal sealed class PianoFlightFold
{
    internal const float ReleaseSeconds=.52f;
    internal const float LabelHeight=.52f;
    private readonly Transform shape,wave;
    private readonly MeshRenderer foilRenderer,waveRenderer;
    private readonly Mesh mesh;
    private readonly MaterialPropertyBlock props=new();
    private static readonly int Accent=Shader.PropertyToID("_Accent"),Open=Shader.PropertyToID("_Open"),
        Strength=Shader.PropertyToID("_Strength"),Contact=Shader.PropertyToID("_Contact");
    private static readonly Vector2[] profile={
        new(.94f,.084f),new(1,.038f),new(1,-.018f),new(.936f,-.061f),
        new(.81f,-.112f),new(.61f,-.043f),new(.56f,-.004f),new(.56f,.064f),new(.63f,.084f)
    };
    // Inked outside edge, pale cut edge, sloping foil, rolled inner seam and back.
    private static readonly float[] finish={.30f,.16f,.92f,.64f,.46f,.86f,.22f,.42f,.31f};

    internal PianoFlightFold(Transform parent,int pitch,Material foil,Material caustic,Mesh waveMesh)
    {
        mesh=Build(pitch);
        string note=PianoPractice.NoteName(pitch);
        shape=FlightMesh.Place(parent,note+" folded foil",mesh,foil);
        wave=FlightMesh.Place(parent,note+" resonance",waveMesh,caustic);
        foilRenderer=shape.GetComponent<MeshRenderer>();waveRenderer=wave.GetComponent<MeshRenderer>();
        Hide();
    }
    private static Mesh Build(int pitch)
    {
        int sides=PianoScale.CMajor.DegreeOf(pitch) switch {0=>3,1=>5,2=>4,3=>6,4=>7,5=>8,_=>9};
        float radius=sides==3?.47f:sides==4?.414f:.39f;
        var vertices=new List<Vector3>();var normals=new List<Vector3>();var hinges=new List<Vector4>();
        var colors=new List<Color32>();var indices=new List<int>();
        Vector2 Corner(int n)
        {
            float angle=(n*2f/sides+.5f)*Mathf.PI;
            return radius*new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
        }
        for(int side=0;side<sides;side++)
        {
            var a=Corner(side);var b=Corner(side+1);var mid=(a+b)*.5f;var radial=mid.normalized;
            var hinge=new Vector4(mid.x*.78f,mid.y*.78f,radial.x,radial.y);
            Vector3 At(int cut,float along)
            {
                Vector2 xy=Vector2.Lerp(a,b,along)*profile[cut].x;
                float crease=cut==4?(along-.5f)*.068f:0;
                return new Vector3(xy.x,xy.y,profile[cut].y+crease);
            }
            void Face(Vector3 p,Vector3 q,Vector3 r,float foil)
            {
                var normal=Vector3.Cross(q-p,r-p).normalized;
                int start=vertices.Count;
                vertices.Add(p);vertices.Add(q);vertices.Add(r);
                for(int i=0;i<3;i++)
                {
                    normals.Add(normal);hinges.Add(hinge);
                    colors.Add(new Color(foil,0,0,1));indices.Add(start+i);
                }
            }
            for(int cut=0;cut<profile.Length;cut++)
            {
                int next=(cut+1)%profile.Length;
                var l=At(cut,.003f);var r=At(cut,.997f);
                var li=At(next,.003f);var ri=At(next,.997f);
                Face(l,li,r,finish[cut]);Face(r,li,ri,finish[cut]);
                Face(Vector2.Lerp(a,b,.003f)*.78f,li,l,.28f);
                Face(Vector2.Lerp(a,b,.997f)*.78f,r,ri,.28f);
            }
        }
        var result=new Mesh{name="Folded "+sides+"-sided foil"};
        result.SetVertices(vertices);result.SetNormals(normals);result.SetColors(colors);
        result.SetUVs(1,hinges);result.SetTriangles(indices,0);
        // The vertex shader unfolds each side beyond the resting mesh bounds.
        result.bounds=new Bounds(Vector3.zero,Vector3.one*2.8f);
        return result;
    }
    internal static Mesh MakeWaveMesh()
    {
        var mesh=new Mesh{name="Note ripple"};
        mesh.vertices=new[]{new Vector3(-1,-1,0),new Vector3(-1,1,0),new Vector3(1,1,0),new Vector3(1,-1,0)};
        mesh.uv=new[]{Vector2.zero,Vector2.up,Vector2.one,Vector2.right};
        mesh.triangles=new[]{0,1,2,0,2,3};
        return mesh;
    }
    internal void Draw(int pitch,float routeAge,Vector3 center,Quaternion frame,float scale,
        Color color,float anticipation,float release,float strength)
    {
        foilRenderer.enabled=true;
        float sign=PianoScale.CMajor.DegreeOf(pitch)%2==1?-1:1;
        var attitude=Quaternion.Euler(10+13*Mathf.Sin(routeAge*1.4f),
            sign*(18+26*Mathf.Sin(routeAge*1.55f)),sign*(6+routeAge*24));
        shape.SetLocalPositionAndRotation(center,frame*attitude);shape.localScale=Vector3.one*scale;
        props.SetColor(Accent,color);props.SetFloat(Open,Mathf.Max(0,release));
        props.SetFloat(Contact,release>=0?1:anticipation*.15f);props.SetFloat(Strength,strength);
        foilRenderer.SetPropertyBlock(props);
        waveRenderer.enabled=release>=0;
        if(!waveRenderer.enabled)return;
        wave.SetLocalPositionAndRotation(center,frame*Quaternion.Euler(12,-9*sign,0));
        waveRenderer.SetPropertyBlock(props);
    }
    internal void Hide(){foilRenderer.enabled=false;waveRenderer.enabled=false;}
    internal void Dispose()=>Object.Destroy(mesh);
}
