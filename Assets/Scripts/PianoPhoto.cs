using System;
using System.IO;
using System.IO.Compression;
using UnityEngine;

/// <summary>Composes the actual displayed key surfaces over the calibrated camera exposure.</summary>
public static class PianoPhoto
{
    internal static readonly Color32[] MaskPalette = {
        new Color32(52,211,217,112), new Color32(250,148,102,112), new Color32(109,169,254,112),
        new Color32(190,216,113,112), new Color32(235,132,195,112), new Color32(147,153,242,112)
    };

#if UNITY_EDITOR || !UNITY_5_3_OR_NEWER
    public sealed class Snapshot
    {
        internal readonly KeyMesh[] Keys;
        internal Vector3? CalibrationCorner;
        internal Snapshot(KeyMesh[] keys) { Keys = keys; }
    }

    public readonly struct Files
    {
        public readonly string OverlayPath, CameraPath;
        internal Files(string overlay, string camera) { OverlayPath = overlay; CameraPath = camera; }
    }

    // Solid triangles establish visibility. Each four-vertex ribbon after them is a displayed contour.
    internal sealed class KeyMesh
    {
        internal readonly Vector3[] WorldVertices;
        internal readonly int[] Triangles;
        internal readonly int SolidVertices, State, FaceAlpha, RimAlpha;
        internal readonly Color32 Tint;
        internal readonly Vector3[] Strip;
        internal readonly int StripAlpha;
        internal readonly string Label;
        internal readonly bool IsBlack;
        internal readonly Vector3 LabelLeft, LabelRight;

        internal KeyMesh(PianoKeySurface surface, Matrix4x4 localToWorld, int state, string label = null, bool isBlack = false,
            int faceAlpha = 76, int rimAlpha = 255, Color32? cueTint = null, int stripAlpha = 0)
        {
            WorldVertices = new Vector3[surface.Vertices.Count];
            for (int i = 0; i < WorldVertices.Length; i++)
                WorldVertices[i] = localToWorld.MultiplyPoint3x4(surface.Vertices[i]);
            Triangles = new int[surface.SolidIndices];
            surface.Indices.CopyTo(0, Triangles, 0, Triangles.Length);
            SolidVertices = surface.SolidVertices;
            State = state;
            Tint = cueTint ?? (state switch {
                4 => new Color32(189,125,255,255),
                3 => new Color32(28,225,158,255),
                2 => new Color32(255,181,54,255),
                1 => new Color32(79,194,255,255),
                _ => new Color32(14,214,182,255)
            });
            StripAlpha = stripAlpha;
            if (stripAlpha > 0)
            {
                Strip = new Vector3[4];
                for(int i=0;i<4;i++) Strip[i]=localToWorld.MultiplyPoint3x4(surface.StripCorner(i));
            }
            FaceAlpha = faceAlpha;
            RimAlpha = rimAlpha;
            Label = label;
            IsBlack = isBlack;
            var half = Vector3.right * (surface.LabelWidth * .5f);
            LabelLeft = localToWorld.MultiplyPoint3x4(surface.LabelPosition - half);
            LabelRight = localToWorld.MultiplyPoint3x4(surface.LabelPosition + half);
        }
    }

    // All arguments are managed, detached values. The two names become visible in camera/overlay order.
    public static Files Save(PianoCameraFrame frame, Snapshot geometry, string directory, string stem,
        byte[] keyIds=null,int maskWidth=0,int maskHeight=0)
    {
        if (frame == null || frame.Width < 2 || frame.Height < 2 || frame.Pixels == null ||
            frame.Pixels.Length != checked(frame.Width * frame.Height))
            throw new ArgumentException("The camera exposure is incomplete.", nameof(frame));
        if (string.IsNullOrWhiteSpace(stem) || Path.GetFileName(stem) != stem ||
            stem.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("A photo filename stem is required.", nameof(stem));
        if(keyIds!=null && (maskWidth<=0 || maskHeight<=0 || keyIds.LongLength!=(long)maskWidth*maskHeight))
            throw new ArgumentException("Incomplete per-key mask image",nameof(keyIds));
        Directory.CreateDirectory(directory);
        string root = Path.GetFullPath(directory);
        var paths = new Files(Path.Combine(root, stem + "-overlay.png"), Path.Combine(root, stem + "-camera.png"));
        string temporary = Path.Combine(root, "." + stem + "-" + Guid.NewGuid().ToString("N"));
        string raw = temporary + "-camera.tmp", overlay = temporary + "-overlay.tmp";
        bool publishedCamera = false;
        try
        {
            WritePng(raw, frame, null);
            var layer = geometry != null && geometry.Keys.Length != 0 ? new Layer(frame.View, geometry, keyIds,maskWidth,maskHeight) : null;
            if (layer == null) File.Copy(raw, overlay);
            else WritePng(overlay, frame, layer);
            File.Move(raw, paths.CameraPath);
            publishedCamera = true;
            File.Move(overlay, paths.OverlayPath);
            return paths;
        }
        catch
        {
            if (publishedCamera) Delete(paths.CameraPath);
            throw;
        }
        finally
        {
            Delete(raw);
            Delete(overlay);
        }
    }

    private static void Delete(string name)
    {
        try { File.Delete(name); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed class Layer
    {
        private const float Near = .015f;
        private readonly PianoCameraView view;
        private readonly Snapshot geometry;
        private readonly float[] inverseDepth;
        private readonly byte[] owner, rim, rimOwner, lettering;

        private readonly Vector3[][] projectedStrips;
        private readonly byte[] keyIds;
        private readonly int maskWidth,maskHeight;
        private int crossX=-100,crossY=-100;
        internal Layer(PianoCameraView view, Snapshot geometry,byte[] keyIds,int maskWidth,int maskHeight)
        {
            this.view = view;
            this.geometry = geometry;
            this.keyIds=keyIds;this.maskWidth=maskWidth;this.maskHeight=maskHeight;
            if(geometry.CalibrationCorner.HasValue)
            {
                var pixel=view.Project(geometry.CalibrationCorner.Value);
                if(view.Contains(pixel)){crossX=Mathf.RoundToInt(pixel.x);crossY=Mathf.RoundToInt(pixel.y);}
            }
            if(keyIds!=null)return;
            int n = checked(view.Width * view.Height);
            inverseDepth = new float[n];
            owner = new byte[n];
            rim = new byte[n];
            rimOwner = new byte[n];
            lettering = new byte[n];
            projectedStrips = new Vector3[geometry.Keys.Length][];
            var clipped = new Vector3[4];
            for (int k = 0; k < geometry.Keys.Length; k++)
            {
                var key = geometry.Keys[k];
                var strip=key.Strip;
                if(strip!=null)
                {
                    var screen = projectedStrips[k] = new Vector3[4];
                    for(int j=0;j<4;j++)
                        screen[j]=Depth(strip[j])>=Near ? Project(strip[j],Depth(strip[j])) : Vector3.zero;
                }
                var projected = new Vector3[key.SolidVertices];
                var depths = new float[key.SolidVertices];
                for (int i = 0; i < projected.Length; i++)
                {
                    depths[i] = Depth(key.WorldVertices[i]);
                    if (depths[i] >= Near) projected[i] = Project(key.WorldVertices[i], depths[i]);
                }
                for (int i = 0; i < key.Triangles.Length; i += 3)
                {
                    int a = key.Triangles[i], b = key.Triangles[i+1], c = key.Triangles[i+2];
                    byte id = (byte)(k+1);
                    if (depths[a]>=Near && depths[b]>=Near && depths[c]>=Near)
                    {
                        Triangle(projected[a], projected[b], projected[c], id);
                        continue;
                    }
                    // Clip solids crossing the eye plane before perspective division.
                    int count = 0, previous = c;
                    for (int j = 0; j < 3; j++)
                    {
                        int next = key.Triangles[i+j];
                        if ((depths[next] >= Near) != (depths[previous] >= Near))
                            clipped[count++] = Project(AtNear(key.WorldVertices[previous], key.WorldVertices[next],
                                depths[previous], depths[next]), Near);
                        if (depths[next] >= Near) clipped[count++] = projected[next];
                        previous = next;
                    }
                    for (int j = 2; j < count; j++) Triangle(clipped[0], clipped[j-1], clipped[j], id);
                }
            }
            for (int k = 0; k < geometry.Keys.Length; k++)
            {
                var key = geometry.Keys[k];
                for (int i = key.SolidVertices; i+3 < key.WorldVertices.Length; i += 4)
                {
                    var v = key.WorldVertices;
                    DrawRim((v[i]+v[i+1])*.5f, (v[i+2]+v[i+3])*.5f, (byte)(k+1));
                }
                DrawLabel(key, (byte)(k+1));
            }
        }

        private void DrawLabel(KeyMesh key, byte id)
        {
            if (string.IsNullOrEmpty(key.Label) || Depth(key.LabelLeft)<Near || Depth(key.LabelRight)<Near) return;
            var a=view.Project(key.LabelLeft);
            var b=view.Project(key.LabelRight);
            int columns=4*key.Label.Length-1;
            var center=view.Project((key.LabelLeft+key.LabelRight)*.5f);
            float space=Math.Abs(b.x-a.x);
            // Prefer horizontal names. A black key's long shaft can fit a name that
            // would cross both neighbouring white keys when printed horizontally.
            for (int orientation=0; orientation<(key.IsBlack ? 2 : 1); orientation++)
            {
                bool turned=orientation==1;
                int across=turned ? 5 : columns;
                int down=turned ? columns : 5;
                for (int scale=Math.Min(3,(int)(space/across)); scale>=1; scale--)
                {
                    int width=across*scale, height=down*scale;
                    int left=(int)Math.Round(center.x-(width-1)*.5f), top=(int)Math.Round(center.y+(height-1)*.5f);
                    if (!FitsLabel(left,top,width,height,id)) continue;
                    Letter(key,scale,left,top,turned);
                    return;
                }
            }
        }

        private bool FitsLabel(int left,int top,int width,int height,byte id)
        {
            if (left<1 || top>=view.Height-1 || left+width>=view.Width || top-height<0) return false;
            // Keep a one-pixel clear margin around all lettering, including occluded keys.
            for (int y=top-height; y<=top+1; y++)
            for (int x=left-1; x<=left+width; x++)
                if (owner[y*view.Width+x]!=id) return false;
            return true;
        }

        private void Letter(KeyMesh key,int scale,int left,int top,bool turned)
        {
            byte ink=(byte)(key.IsBlack ? 2 : 1);
            for (int c=0; c<key.Label.Length; c++)
            {
                int bits=Glyph(key.Label[c]);
                for (int row=0; row<5; row++)
                for (int col=0; col<3; col++)
                {
                    if ((bits & (1<<(14-3*row-col)))==0) continue;
                    for (int j=0;j<scale;j++)
                    for (int i=0;i<scale;i++)
                    {
                        int u=(4*c+col)*scale+i, v=row*scale+j;
                        int x=left+(turned ? 5*scale-1-v : u);
                        int y=top-(turned ? u : v);
                        lettering[y*view.Width+x]=ink;
                    }
                }
            }
        }

        // A compact pixel alphabet keeps one-pixel stems distinct at sensor resolution.
        private static int Glyph(char c)
        {
            switch(c)
            {
                case 'A': return 0b010_101_111_101_101;
                case 'B': return 0b110_101_110_101_110;
                case 'C': return 0b011_100_100_100_011;
                case 'D': return 0b110_101_101_101_110;
                case 'E': return 0b111_100_110_100_111;
                case 'F': return 0b111_100_110_100_100;
                case 'G': return 0b011_100_101_101_011;
                case '#': return 0b101_111_101_111_101;
                case '-': return 0b000_000_111_000_000;
                case '0': return 0b111_101_101_101_111;
                case '1': return 0b010_110_010_010_111;
                case '2': return 0b110_001_010_100_111;
                case '3': return 0b110_001_010_001_110;
                case '4': return 0b101_101_111_001_001;
                case '5': return 0b111_100_110_001_110;
                case '6': return 0b011_100_111_101_111;
                case '7': return 0b111_001_010_010_010;
                case '8': return 0b111_101_111_101_111;
                case '9': return 0b111_101_111_001_110;
                default: return 0;
            }
        }

        private float Depth(Vector3 p) => Vector3.Dot(view.Forward, p-view.Origin);

        private Vector3 Project(Vector3 p, float depth)
        {
            var xy = view.Project(p);
            return new Vector3(xy.x, xy.y, 1f/depth);
        }

        private static Vector3 AtNear(Vector3 a, Vector3 b, float za, float zb) =>
            a + (b-a) * ((Near-za)/(zb-za));

        private static float Edge(Vector3 a, Vector3 b, float x, float y) =>
            (b.x-a.x)*(y-a.y) - (b.y-a.y)*(x-a.x);

        private void Triangle(Vector3 a, Vector3 b, Vector3 c, byte id)
        {
            float area = Edge(a,b,c.x,c.y);
            if (Math.Abs(area) < .0001f || float.IsNaN(area)) return;
            int x0 = (int)Math.Ceiling(Math.Max(0, Math.Min(a.x,Math.Min(b.x,c.x))));
            int y0 = (int)Math.Ceiling(Math.Max(0, Math.Min(a.y,Math.Min(b.y,c.y))));
            int x1 = (int)Math.Floor(Math.Min(view.Width-1, Math.Max(a.x,Math.Max(b.x,c.x))));
            int y1 = (int)Math.Floor(Math.Min(view.Height-1, Math.Max(a.y,Math.Max(b.y,c.y))));
            // Project() maps integer pixel coordinates to pixel centres.
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float u = Edge(b,c,x,y)/area, v = Edge(c,a,x,y)/area, w = 1-u-v;
                if (u < -.00001f || v < -.00001f || w < -.00001f) continue;
                float z = u*a.z + v*b.z + w*c.z;
                int index = y*view.Width+x;
                if (z <= inverseDepth[index]) continue;
                inverseDepth[index] = z;
                owner[index] = id;
            }
        }

        private void DrawRim(Vector3 start, Vector3 end, byte id)
        {
            float za = Depth(start), zb = Depth(end);
            if (za < Near && zb < Near) return;
            if (za < Near) { start = AtNear(start,end,za,zb); za = Near; }
            else if (zb < Near) { end = AtNear(start,end,za,zb); zb = Near; }
            Vector3 a = Project(start,za), b = Project(end,zb);
            float dx = b.x-a.x, dy = b.y-a.y, length2 = dx*dx+dy*dy;
            if (!(length2 > .0001f)) return;
            float radius = Math.Max(.85f, view.Width/1150f);
            int x0 = (int)Math.Ceiling(Math.Max(0,Math.Min(a.x,b.x)-radius));
            int x1 = (int)Math.Floor(Math.Min(view.Width-1,Math.Max(a.x,b.x)+radius));
            int y0 = (int)Math.Ceiling(Math.Max(0,Math.Min(a.y,b.y)-radius));
            int y1 = (int)Math.Floor(Math.Min(view.Height-1,Math.Max(a.y,b.y)+radius));
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float t = Math.Max(0, Math.Min(1, ((x-a.x)*dx+(y-a.y)*dy)/length2));
                float ex = x-a.x-t*dx, ey = y-a.y-t*dy;
                float distance2 = ex*ex+ey*ey;
                if (distance2 >= radius*radius) continue;
                int index = y*view.Width+x;
                float z = a.z+(b.z-a.z)*t;
                // At a shared projected edge the sampled pixel centre can be slightly
                // forward of the ribbon centreline. The tolerance is 0.3 mm in depth.
                if (inverseDepth[index] > z + .0003f*z*z) continue;
                byte strength = (byte)(235*Math.Min(1, (radius-Math.Sqrt(distance2))*1.5f));
                if (strength <= rim[index]) continue;
                rim[index] = strength;
                rimOwner[index] = id;
            }
        }

        internal Color32 Pixel(int x, int y, int index, Color32 value)
        {
            if(keyIds!=null)
            {
                int u=(int)((x+.5f)*maskWidth/view.Width),v=(int)((y+.5f)*maskHeight/view.Height);
                int predicted=keyIds[v*maskWidth+u];
                if(predicted==0)return value;
                var color=MaskPalette[(predicted-1)%MaskPalette.Length];
                return Blend(value,color,color.a);
            }
            if((x==crossX && Math.Abs(y-crossY)<=6) || (y==crossY && Math.Abs(x-crossX)<=6))
                return new Color32(0,255,255,255);
            byte glyph=lettering[index];
            if (glyph==1) return new Color32(17,38,39,255);
            if (glyph==2) return new Color32(238,251,247,255);
            int id = owner[index], outline = rim[index], lineId = rimOwner[index];
            if (id != 0)
            {
                var key = geometry.Keys[id-1];
                if (key.State != 0) value = Blend(value,key.Tint,key.FaceAlpha);
                if (key.Strip != null && InsideStrip(projectedStrips[id-1],x,y))
                    value = Blend(value,key.Tint,key.StripAlpha);
                // Capture the visible silhouettes of the white lips and black sidewalls,
                // including contours where a raised key hides the key behind it.
                if (outline < 120 &&
                    ((x > 0 && owner[index-1] != id) || (x+1 < view.Width && owner[index+1] != id) ||
                     (y > 0 && owner[index-view.Width] != id) || (y+1 < view.Height && owner[index+view.Width] != id)))
                { outline = 120; lineId = id; }
            }
            if (outline == 0) return value;
            var line = geometry.Keys[lineId-1];
            return Blend(value,line.Tint,(outline * line.RimAlpha + 127) / 255);
        }

        private static bool InsideStrip(Vector3[] q,int x,int y)
        {
            bool positive=false,negative=false;
            for(int i=0;i<4;i++)
            {
                if(q[i].z<=0) return false;
                float edge=Edge(q[i],q[(i+1)%4],x,y);
                positive |= edge>0;
                negative |= edge<0;
            }
            return positive != negative;
        }

        private static Color32 Blend(Color32 c, Color32 tint, int alpha)
        {
            int keep = 255-alpha;
            return new Color32((byte)((keep*c.r+alpha*tint.r+127)/255), (byte)((keep*c.g+alpha*tint.g+127)/255),
                (byte)((keep*c.b+alpha*tint.b+127)/255), 255);
        }
    }

    // A managed RGB PNG encoder allows captures on a worker, including headless test runners.
    internal static void SaveRaw(string path, PianoCameraFrame frame) => WritePng(path, frame, null);

    private static void WritePng(string path, PianoCameraFrame frame, Layer layer)
    {
        int width = frame.Width, height = frame.Height;
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var compressed = new MemoryStream())
        {
            file.Write(new byte[]{137,80,78,71,13,10,26,10},0,8);
            var header = new byte[13];
            Put32(header,0,(uint)width); Put32(header,4,(uint)height);
            header[8]=8; header[9]=2;
            Chunk(file,"IHDR",header,13);
            compressed.WriteByte(0x78); compressed.WriteByte(0x01);
            uint a=1, b=0;
            var row = new byte[1 + width*3];
            row[0]=1; // PNG Sub filter preserves camera detail and compresses the sensor data.
            using (var deflater = new DeflateStream(compressed, System.IO.Compression.CompressionLevel.Fastest, true))
            {
                for (int y = height-1; y >= 0; y--)
                {
                    Color32 previous = default;
                    int offset=y*width;
                    for (int x=0; x<width; x++)
                    {
                        Color32 p=frame.Pixels[offset+x];
                        if (layer!=null) p=layer.Pixel(x,y,offset+x,p);
                        int i=1+x*3;
                        row[i]=unchecked((byte)(p.r-previous.r));
                        row[i+1]=unchecked((byte)(p.g-previous.g));
                        row[i+2]=unchecked((byte)(p.b-previous.b));
                        previous=p;
                    }
                    // Reduce periodically to keep both Adler sums within 32 bits.
                    for (int first=0; first<row.Length; first+=4096)
                    {
                        int last=Math.Min(row.Length, first+4096);
                        for (int i=first; i<last; i++) { a+=row[i]; b+=a; }
                        a%=65521; b%=65521;
                    }
                    deflater.Write(row,0,row.Length);
                }
            }
            var checksum = new byte[4];
            Put32(checksum,0,(b<<16)|a);
            compressed.Write(checksum,0,4);
            Chunk(file,"IDAT",compressed.GetBuffer(),checked((int)compressed.Length));
            Chunk(file,"IEND",Array.Empty<byte>(),0);
        }
    }

    private static readonly uint[] CrcTable = MakeCrcTable();
    private static uint[] MakeCrcTable()
    {
        var table=new uint[256];
        for (uint i=0;i<256;i++)
        {
            uint value=i;
            for (int bit=0;bit<8;bit++) value=(value&1)==0 ? value>>1 : (value>>1)^0xedb88320u;
            table[i]=value;
        }
        return table;
    }

    private static void Put32(byte[] bytes,int i,uint value)
    {
        bytes[i]=(byte)(value>>24); bytes[i+1]=(byte)(value>>16);
        bytes[i+2]=(byte)(value>>8); bytes[i+3]=(byte)value;
    }

    private static void Chunk(Stream file,string name,byte[] data,int length)
    {
        var word=new byte[4];
        Put32(word,0,(uint)length); file.Write(word,0,4);
        uint crc=uint.MaxValue;
        foreach(char c in name){file.WriteByte((byte)c);crc=CrcTable[(crc^(byte)c)&255]^(crc>>8);}
        file.Write(data,0,length);
        for (int i=0;i<length;i++) crc=CrcTable[(crc^data[i])&255]^(crc>>8);
        Put32(word,0,~crc); file.Write(word,0,4);
    }
#endif
}
