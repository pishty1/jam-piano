using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Shared vertex-colour mesh builder for the glider, star trail and nearby debris.
internal sealed class FlightMesh
{
    internal readonly Mesh Mesh;
    private readonly List<Vector3> points=new();
    private readonly List<Color32> colors=new();
    private readonly List<int> triangles=new();
    internal FlightMesh(string name,bool dynamic=false)
    {
        Mesh=new Mesh{name=name};
        if(dynamic)Mesh.MarkDynamic();
    }
    internal void Clear(){points.Clear();colors.Clear();triangles.Clear();}
    internal void Face(Vector3 a,Vector3 b,Vector3 c,Color color)
    {
        int i=points.Count;
        Color32 tint=color;
        points.Add(a);points.Add(b);points.Add(c);
        colors.Add(tint);colors.Add(tint);colors.Add(tint);
        triangles.Add(i);triangles.Add(i+1);triangles.Add(i+2);
    }
    internal void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color color){Face(a,b,c,color);Face(a,c,d,color);}
    internal void Upload()
    {
        Mesh.Clear();
        if(points.Count>65535)Mesh.indexFormat=IndexFormat.UInt32;
        Mesh.SetVertices(points);Mesh.SetColors(colors);Mesh.SetTriangles(triangles,0);
    }
    internal static Transform Place(Transform parent,string name,Mesh mesh,Material material)
    {
        var go=new GameObject(name);go.transform.SetParent(parent,false);
        go.AddComponent<MeshFilter>().sharedMesh=mesh;
        var renderer=go.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;
        renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
        return go.transform;
    }
    internal static Color Rgb(int rgb)=>new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
}

internal static class PianoFlightSpace
{
    internal const float Tile=128;
    internal static Vector3 Path(float z)
    {
        float a=z*(2*Mathf.PI/Tile);
        return new Vector3(1.15f*Mathf.Sin(a)+.6f*Mathf.Sin(2*a-.45f),.25f*Mathf.Sin(a+.2f),z);
    }

    // Unconnected clusters at different depths provide translational parallax.
    // All three sectors use one static mesh and material.
    internal static Mesh BuildField()
    {
        var mesh=new FlightMesh("Drifting ice and stone");
        var rng=new System.Random(1743);
        float Range(float low,float high)=>Mathf.Lerp(low,high,(float)rng.NextDouble());
        var sun=new Vector3(.83f,.48f,-.32f).normalized;
        float g=(1+Mathf.Sqrt(5))/2;
        Vector3[] ico={new(-1,g,0),new(1,g,0),new(-1,-g,0),new(1,-g,0),new(0,-1,g),new(0,1,g),
            new(0,-1,-g),new(0,1,-g),new(g,0,-1),new(g,0,1),new(-g,0,-1),new(-g,0,1)};
        int[] faces={0,11,5,0,5,1,0,1,7,0,7,10,0,10,11,1,5,9,5,11,4,11,10,2,10,7,6,7,1,8,
            3,9,4,3,4,2,3,2,6,3,6,8,3,8,9,4,9,5,2,4,11,6,2,10,8,6,7,9,8,1};
        var corners=new Vector3[12];
        Color dark=FlightMesh.Rgb(0x101a2a),nickel=FlightMesh.Rgb(0x75899c),umber=FlightMesh.Rgb(0x9a837d);
        for(int cluster=0;cluster<31;cluster++)
        {
            float bearing=Range(0,Mathf.PI*2),distance=Range(9,36);
            var center=new Vector3(Mathf.Cos(bearing)*distance,Mathf.Sin(bearing)*distance,Range(0,Tile));
            for(int rock=0;rock<4;rock++)
            {
                var p=center+new Vector3(Range(-3,3),Range(-2,2),Range(-3,3));
                p.z=Mathf.Repeat(p.z,Tile);
                float r=rock==0?Range(.55f,1.42f):Range(.10f,.47f);
                var stretch=new Vector3(r*Range(1,1.65f),r*Range(.62f,1),r);
                var rotation=Quaternion.Euler(Range(0,180),Range(0,180),Range(0,180));
                Color bright=Color.Lerp(nickel,umber,Range(0,1));
                for(int i=0;i<corners.Length;i++)
                    corners[i]=p+rotation*Vector3.Scale(ico[i].normalized*Range(.79f,1.12f),stretch);
                for(int i=0;i<faces.Length;i+=3)
                {
                    var a=corners[faces[i]];var b=corners[faces[i+1]];var c=corners[faces[i+2]];
                    var n=Vector3.Cross(b-a,c-a).normalized;
                    float lit=Mathf.Max(0,Vector3.Dot(n,sun));
                    mesh.Face(a,b,c,Color.Lerp(dark,bright,lit*Range(.73f,1)));
                }
            }
        }
        for(int i=0;i<360;i++)
        {
            var p=new Vector3(Range(-28,28),Range(-19,19),Range(0,Tile));
            if(Mathf.Abs(p.x)<3.8f && Mathf.Abs(p.y)<3.1f)continue;
            float w=Range(.013f,.046f);
            Color fleck=Color.Lerp(nickel,FlightMesh.Rgb(0xc9dbe3),Range(0,1));
            mesh.Face(p+Vector3.up*w,p+Vector3.left*w*.64f,p-Vector3.up*w-Vector3.forward*w*1.5f,fleck);
        }
        mesh.Upload();return mesh.Mesh;
    }
}
