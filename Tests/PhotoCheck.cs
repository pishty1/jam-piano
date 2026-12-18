using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

class PhotoCheck
{
    const int W=128, H=96;

    static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }

    static Vector3 At(PianoCameraView view,float x,float y,float depth)
    {
        Ray ray=view.RayAt(new Vector2(x,y));
        return ray.origin+ray.direction*(depth/Vector3.Dot(ray.direction,view.Forward));
    }

    static PianoPhoto.KeyMesh Quad(PianoCameraView view,int left,int bottom,int right,int top,float z,int state,bool addLine,string label=null,bool isBlack=false)
    {
        var s=new PianoKeySurface();
        s.Vertices.Add(At(view,left,bottom,z)); s.Vertices.Add(At(view,right,bottom,z));
        s.Vertices.Add(At(view,right,top,z)); s.Vertices.Add(At(view,left,top,z));
        s.Indices.AddRange(new[]{0,1,2,0,2,3}); s.SolidIndices=6; s.SolidVertices=4;
        if (addLine)
        {
            s.Vertices.Add(At(view,left,57.8f,z)); s.Vertices.Add(At(view,left,58.2f,z));
            s.Vertices.Add(At(view,right,58.2f,z)); s.Vertices.Add(At(view,right,57.8f,z));
        }
        s.LabelPosition=At(view,.5f*(left+right),.5f*(top+bottom),z);
        s.LabelWidth=Vector3.Distance(At(view,left,top,z),At(view,right,top,z))*.78f;
        return new PianoPhoto.KeyMesh(s,Matrix4x4.identity,state,label,isBlack);
    }

    static int Uint(byte[] s,int i) => (s[i]<<24)|(s[i+1]<<16)|(s[i+2]<<8)|s[i+3];

    // Decode the exported 8-bit RGB image independently of the writing path.
    static byte[] Pixels(string path)
    {
        byte[] s=File.ReadAllBytes(path);
        Check(s[0]==137 && Uint(s,16)==W && Uint(s,20)==H && s[24]==8 && s[25]==2,"PNG header");
        int chunk=8;
        while (chunk<s.Length && System.Text.Encoding.ASCII.GetString(s,chunk+4,4)!="IDAT") chunk+=12+Uint(s,chunk);
        int compressed=Uint(s,chunk);
        using(var input=new MemoryStream(s,chunk+10,compressed-6))
        using(var deflater=new DeflateStream(input,CompressionMode.Decompress))
        using(var output=new MemoryStream())
        {
            deflater.CopyTo(output);
            byte[] rows=output.ToArray(), result=new byte[W*H*3];
            Check(rows.Length==(1+W*3)*H,"scanline count");
            for (int y=0;y<H;y++)
            {
                int src=y*(1+W*3);
                Check(rows[src]==1,"Sub filter");
                for (int x=0;x<W*3;x++)
                {
                    int i=y*W*3+x;
                    result[i]=unchecked((byte)(rows[src+1+x]+(x>=3?result[i-3]:0)));
                }
            }
            return result;
        }
    }

    static byte Channel(byte[] rgb,int x,int bottomUpY,int channel) => rgb[3*((H-1-bottomUpY)*W+x)+channel];

    static void Main()
    {
        string dir=Path.Combine(Path.GetTempPath(),"jam-photo-"+Guid.NewGuid().ToString("N"));
        var view=new PianoCameraView(W,H,DateTime.UtcNow,new Vector3(.18f,.21f,.06f),Vector3.right,
            Vector3.up,Vector3.forward,new Vector2(-.63f,-.31f),new Vector2(.47f,.54f));
        var pixels=new Color32[W*H];
        for (int y=0;y<H;y++) for (int x=0;x<W;x++)
            pixels[y*W+x]=new Color32((byte)x,(byte)(y*2),(byte)(x^y),255);
        var frame=new PianoCameraFrame(pixels,view);
        var rear=Quad(view,20,23,110,82,1.2f,0,true);
        var front=Quad(view,45,48,92,72,.65f,2,false);
        var geometry=new PianoPhoto.Snapshot(new[]{front,rear});
        try
        {
            var pair=PianoPhoto.Save(frame,geometry,dir,"test");
            var camera=Pixels(pair.CameraPath); var overlay=Pixels(pair.OverlayPath);
            for (int y=0;y<H;y++) for (int x=0;x<W;x++)
            {
                Color32 source=pixels[y*W+x];
                Check(Channel(camera,x,y,0)==source.r && Channel(camera,x,y,1)==source.g &&
                      Channel(camera,x,y,2)==source.b,"raw orientation/data");
            }
            int visible=0,hidden=0;
            for (int x=24;x<105;x++)
            {
                if (x<42 || x>95)
                {
                    Check(Channel(overlay,x,58,1)>195 && Channel(overlay,x,60,1)==120,"visible projected contour");
                    visible++;
                }
                if (x>=48 && x<=88)
                {
                    int blendedGreen=(179*116+76*181+127)/255;
                    Check(Channel(overlay,x,58,1)==blendedGreen,"rear contour leaks through nearer key");
                    hidden++;
                }
            }
            var ids=new byte[W*H];
            for(int y=0;y<H;y++)for(int x=0;x<W;x++) ids[y*W+x]=(byte)(x<35?1:x<70?2:0);
            var masked=PianoPhoto.Save(frame,geometry,dir,"model",ids,W,H);
            var predicted=Pixels(masked.OverlayPath);
            Check(Convert.ToBase64String(camera)==Convert.ToBase64String(Pixels(masked.CameraPath)),"model changed raw exposure");
            foreach(int x in new[]{30,40,100,12})
            {
                bool inside=x==30 || x==40;
                for(int ch=0;ch<3;ch++)
                {
                    int source=Channel(overlay,x,40,ch);
                    int expected=source;
                    if(inside)
                    {
                        var tint=PianoPhoto.MaskPalette[ids[40*W+x]-1];
                        int component=ch==0?tint.r:ch==1?tint.g:tint.b;
                        expected=(source*(255-tint.a)+component*tint.a+127)/255;
                    }
                    Check(Channel(predicted,x,40,ch)==expected,"incorrect per-note photo tint or spill at "+x);
                }
            }
            var labels=new PianoPhoto.Snapshot(new[]{Quad(view,16,20,78,62,.5f,0,false,"C#4",true),
                 Quad(view,17,21,77,61,1f,0,false,"D4"),Quad(view,98,20,103,63,.7f,0,false,"G4")});
            var labelPixels=Pixels(PianoPhoto.Save(frame,labels,dir,"labels").OverlayPath);
            int glyphs=0;
            for (int y=0;y<H;y++) for (int x=0;x<W;x++)
            {
                byte r=Channel(labelPixels,x,y,0), g=Channel(labelPixels,x,y,1), b=Channel(labelPixels,x,y,2);
                if (r==17 && g==38 && b==39) throw new Exception("hidden or narrow white label drawn");
                if (r!=238 || g!=251 || b!=247) continue;
                Check(x>16 && x<78 && y>20 && y<62,"label outside its visible surface");
                glyphs++;
            }
            Check(glyphs>20,"readable black label missing");
            var empty=PianoPhoto.Save(frame,null,dir,"empty");
            Check(Convert.ToBase64String(File.ReadAllBytes(empty.CameraPath))==
                Convert.ToBase64String(File.ReadAllBytes(empty.OverlayPath)),"empty geometry pair differs");
            string collision=Path.Combine(dir,"busy-overlay.png");
            File.WriteAllText(collision,"existing");
            bool failed=false;
            try { PianoPhoto.Save(frame,null,dir,"busy"); } catch(IOException) { failed=true; }
            Check(failed && File.ReadAllText(collision)=="existing" && !File.Exists(Path.Combine(dir,"busy-camera.png")),
                "commit collision left a partial pair");
            Check(Directory.GetFiles(dir,"*.tmp").Length==0,"temporary files remained");
            Console.WriteLine($"Exact {W*H} pixel RGB round trip; {visible} visible and {hidden} occluded contour samples; label occlusion/size and empty/collision publication passed.");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
    }
}
