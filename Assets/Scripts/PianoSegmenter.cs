// Corners and pixels use Unity's bottom-left image origin.
// Rectified coordinates run left to right and front (player) to back.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

public static class PianoSegmenter
{
    [Serializable]
    public sealed class Key
    {
        public int Midi;
        public bool IsBlack;
        public Vector2[] Polygon;
        public Vector2 Center;
        public bool Observed;
        // A positive value is a measured height in metres above the white-key plane.
        public float MeasuredHeight;
        // Low and high bottom corners of the black key's front face, in board UV.
        public Vector2[] FrontBase;
        internal bool TipMeasured;
    }

    [Serializable]
    public sealed class Result
    {
        public Key[] Keys = new Key[0];
        public float Confidence;
        public bool HasImageEvidence;
        public int FoundWhiteSeams;
        public int FoundBlackKeys;
        internal bool[] MeasuredSeams;
        public string Status;
        internal bool BlackParallaxCorrected;
    }

    const int SamplesPerWhite = 28;
    const int Rows = 40;

    struct BlackShape
    {
        public float Left, Right, Tip;
        public bool Exists, Observed, TipMeasured;
    }

    // Homography mapping the unit square onto the selected image quadrilateral.
    struct Projection
    {
        readonly Vector2 origin, across, back;
        readonly float w, g, h;

        public Projection(Vector2[] q)
        {
            w = 1;
            origin = q[0];
            Vector2 u = q[1] - q[2], v = q[3] - q[2];
            Vector2 bend = q[0] - q[1] + q[2] - q[3];
            float den = Cross(u, v);
            g = Cross(bend, v) / den;
            h = Cross(u, bend) / den;
            across = (1f + g) * q[1] - origin;
            back = (1f + h) * q[3] - origin;
        }

        // Homogeneous pixels carry signed camera depth even when an end is behind the lens.
        public Projection(Vector3 a, Vector3 b, Vector3 d)
        {
            origin = new Vector2(a.x,a.y);
            across = new Vector2(b.x-a.x,b.y-a.y);
            back = new Vector2(d.x-a.x,d.y-a.y);
            w = a.z; g = b.z-a.z; h = d.z-a.z;
        }

        // Intersect an image line with a fixed depth on the white-key plane.
        public float SeamAt(Vector2 normal, float constant, float depth)
        {
            float denominator = Vector2.Dot(normal, across) - constant * g;
            if (Mathf.Abs(denominator) < .00001f) return float.NaN;
            return (constant * (w + h * depth) - Vector2.Dot(normal, origin + back * depth)) / denominator;
        }

        public Vector2 At(float x, float y)
        {
            float depth = w + g*x + h*y;
            return depth > .000001f ? (origin + across*x + back*y)/depth : new Vector2(float.NaN,float.NaN);
        }
    }

    static float Cross(Vector2 u, Vector2 v) { return u.x * v.y - u.y * v.x; }

    static bool ValidCorners(Vector2[] corners)
    {
        if (corners == null || corners.Length != 4) return false;
        float first = 0;
        for (int i = 0; i < 4; i++)
        {
            Vector2 u = corners[(i + 1) % 4] - corners[i];
            Vector2 v = corners[(i + 2) % 4] - corners[(i + 1) % 4];
            float cross = Cross(u, v);
            if (float.IsNaN(cross) || float.IsInfinity(cross) || Mathf.Abs(cross) < 1f) return false;
            if (i == 0) first = cross;
            if ((cross > 0) != (first > 0)) return false;
        }
        return true;
    }

    static bool White(int midi)
    {
        int pitch = midi % 12;
        return pitch != 1 && pitch != 3 && pitch != 6 && pitch != 8 && pitch != 10;
    }

    static int[] Notes(int count, int low)
    {
        if (count < 1 || count > 75 || low < 0 || low > 127 || !White(low)) return null;
        int[] notes = new int[count];
        int n = 0;
        for (int pitch = low; pitch < 128 && n < count; pitch++)
            if (White(pitch)) notes[n++] = pitch;
        return n == count ? notes : null;
    }

    static float Brightness(Color32 p)
    {
        return p.r * 0.299f + p.g * 0.587f + p.b * 0.114f;
    }

    static float Pixel(Color32[] image, int width, int height, Vector2 p)
    {
        if (!(p.x >= 0 && p.x < width - 1 && p.y >= 0 && p.y < height - 1)) return float.NaN;
        int x = (int)p.x, y = (int)p.y, at = y * width + x;
        float fx = p.x - x, fy = p.y - y;
        float a = Mathf.Lerp(Brightness(image[at]), Brightness(image[at + 1]), fx);
        float b = Mathf.Lerp(Brightness(image[at + width]), Brightness(image[at + width + 1]), fx);
        return Mathf.Lerp(a, b, fy);
    }

    static float[] Band(float[,] grid, int start, int end)
    {
        int columns = grid.GetLength(1);
        var line = new float[columns];
        var values = new float[end - start + 1];
        for (int x = 0; x < columns; x++)
        {
            int n = 0;
            for (int row = start; row <= end; row++)
            {
                float value = grid[row, x];
                if (!float.IsNaN(value)) values[n++] = value;
            }
            if (n * 2 < values.Length) { line[x] = float.NaN; continue; }
            Array.Sort(values, 0, n);
            line[x] = values[n / 2];
        }
        return line;
    }

    // A seam must form a narrow dark valley with brighter key surfaces on both sides.
    static bool FindSeam(float[] front, int nominal, out float position)
    {
        position = nominal;
        int radius = SamplesPerWhite / 3;
        float strongest = 8;
        int winner = -1;
        for (int x = nominal - radius; x <= nominal + radius; x++)
        {
            if (float.IsNaN(front[x - 4]) || float.IsNaN(front[x + 4])) continue;
            float dip = Mathf.Min(front[x - 4], front[x + 4]) - front[x];
            float score = dip - Mathf.Abs(x - nominal) * 0.23f;
            if (score > strongest) { strongest = score; winner = x; }
        }
        if (winner < 0) return false;
        // Centre sub-pixel valleys, including two or three equally dark samples.
        float baseLevel = Mathf.Min(front[winner - 4], front[winner + 4]);
        float sum = 0, moment = 0;
        for (int x = winner - 2; x <= winner + 2; x++)
        {
            float w = Mathf.Max(0, baseLevel - front[x] - 4);
            if (float.IsNaN(w)) continue;
            sum += w;
            moment += w * x;
        }
        position = sum > 0 ? moment / sum : winner;
        return true;
    }

    static BlackShape DefaultBlack(float seam, float pitch, int midi)
    {
        // The two- and three-black-key groups are spread around their white-key seams.
        int pc = midi % 12;
        float inset = pc == 1 || pc == 6 ? -0.09f : pc == 3 || pc == 10 ? 0.09f : 0;
        float center = seam + inset * pitch;
        return new BlackShape { Exists = true, Left = center - 0.28f * pitch,
            Right = center + 0.28f * pitch, Tip = 0.38f };
    }

    static bool FindBlack(float[] rear, float[,] grid, ref BlackShape key)
    {
        int scale = rear.Length - 1;
        int center = Mathf.RoundToInt((key.Left + key.Right) * 0.5f * scale);
        int shoulder = SamplesPerWhite / 2;
        int a = center - shoulder, b = center + shoulder;
        if (a < 0 || b >= rear.Length || float.IsNaN(rear[a]) || float.IsNaN(rear[b])) return false;
        float white = Mathf.Min(rear[a], rear[b]);
        int darkest = center;
        float dark = float.PositiveInfinity;
        // Search the central third of a white key for the black surface.
        for (int x = center - 4; x <= center + 4; x++)
        {
            if (rear[x] < dark) { dark = rear[x]; darkest = x; }
        }
        if (white - dark < 20) return false;
        float threshold = (white + dark) * 0.5f;
        int left = darkest, right = darkest;
        while (left > a && rear[left - 1] < threshold) left--;
        while (right < b && rear[right + 1] < threshold) right++;
        int span = right - left + 1;
        if (span < 0.28f * SamplesPerWhite || span > 0.85f * SamplesPerWhite) return false;
        if (left == a || right == b || float.IsNaN(rear[left - 1]) || float.IsNaN(rear[right + 1])) return false;
        key.Left = (left - 0.5f) / scale;
        key.Right = (right + 0.5f) / scale;
        key.Observed = true;

        // Follow the observed surface toward the player to locate the black-key tip.
        int middle = (left + right) / 2;
        int inset = Math.Max(2, span / 4);
        int consecutive = 0;
        for (int row = 4; row < Rows - 4; row++)
        {
            float outside = Mathf.Min(grid[row, a], grid[row, b]);
            // Both sides of the key body must be dark. A white seam often runs
            // directly beneath its centre and must not be mistaken for the tip.
            float inside = Mathf.Max(grid[row, middle - inset], grid[row, middle + inset]);
            consecutive = outside - inside > Mathf.Max(15, (white - dark) * .4f) ? consecutive + 1 : 0;
            if (consecutive == 3)
            {
                key.Tip = Mathf.Clamp((row - 2.5f) / Rows, 0.12f, 0.78f);
                key.TipMeasured = true;
                break;
            }
        }
        return true;
    }

    public static Result Layout(int whiteCount, int lowestMidi)
    {
        return Detect(null, 0, 0, null, whiteCount, lowestMidi);
    }

    // Applied to a private candidate map. Rear edges, widths and bevels stay fixed.
    internal static bool AdjustBlackWidth(Result map,float totalChange)
    {
        var half=Vector2.right*(totalChange*.5f);
        var keys=map.Keys;
        for(int i=0;i<keys.Length;i++)
        {
            var k=keys[i];
            if(!k.IsBlack)continue;
            if(i==0 || i+1>=keys.Length || k.Polygon.Length!=4)return false;
            var low=keys[i-1].Polygon;
            var high=keys[i+1].Polygon;
            if(low.Length<6 || high.Length<6)return false;
            var p=k.Polygon;
            float pitch=((low[1].x-low[0].x)+(high[1].x-high[0].x))*.5f;
            float front=p[1].x-p[0].x+totalChange,rear=p[2].x-p[3].x+totalChange;
            if(Mathf.Min(front,rear)<.30f*pitch || Mathf.Max(front,rear)>.82f*pitch)return false;
            p[0]-=half;p[3]-=half;p[1]+=half;p[2]+=half;
            if(k.FrontBase?.Length==2){k.FrontBase[0]-=half;k.FrontBase[1]+=half;}
            low[3]-=half;low[4]-=half;
            high[high.Length-2]+=half;high[high.Length-3]+=half;
        }
        return true;
    }

    // The last C has no black neighbour. Extend the B/C seam by one measured
    // white-key pitch so a casing edge cannot independently stretch this key.
    internal static void ConstrainTopC(Key[] keys)
    {
        if (keys == null || keys.Length < 2) return;
        var c = keys[keys.Length-1];
        var b = keys[keys.Length-2];
        if (c?.Midi != 108 || b?.Midi != 107 || c.IsBlack || b.IsBlack ||
            c.Polygon?.Length != 4 || !(b.Polygon?.Length == 4 || b.Polygon?.Length == 6)) return;
        var seam = b.Polygon[1];
        float pitch = seam.x - b.Polygon[0].x;
        float rear = b.Polygon[2].y;
        if (!(pitch > 0 && rear > seam.y)) return;
        c.Polygon[0] = seam;
        c.Polygon[1] = new Vector2(seam.x + pitch, seam.y);
        c.Polygon[2] = new Vector2(seam.x + pitch, rear);
        c.Polygon[3] = new Vector2(seam.x, rear);
        c.Center.x = seam.x + .5f*pitch;
    }

    // Compare dimensions in board coordinates so the same checks work for a
    // shorter keyboard, a smaller instrument, and a rotated room anchor.
    internal static string GeometryIssue(Key[] keys, Key[] previousKeys = null)
    {
        if (keys == null || keys.Length == 0) return "Missing keys";
        var widths = new List<float>();
        var depths = new List<float>();
        float Depth(Key k)
        {
            float back = k.Polygon[2].y;
            foreach (var vertex in k.Polygon) back = Math.Max(back,vertex.y);
            return back - (k.Polygon[0].y + k.Polygon[1].y)*.5f;
        }
        for (int i=0;i<keys.Length;i++)
        {
            var k = keys[i];
            if (k == null || k.Polygon == null || k.Polygon.Length < 4) return "Missing key contour";
            if (k.Midi < 0 || k.Midi > 127 || k.IsBlack == White(k.Midi) ||
                (i>0 && k.Midi != keys[i-1].Midi+1)) return $"Unexpected key order at MIDI {k.Midi}";
            foreach (var v in k.Polygon)
                if (float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsInfinity(v.x) || float.IsInfinity(v.y))
                    return $"Invalid vertex at MIDI {k.Midi}";
            if (!k.IsBlack)
            {
                widths.Add(k.Polygon[1].x-k.Polygon[0].x);
                depths.Add(Depth(k));
            }
        }
        if (widths.Count==0 || keys[0].IsBlack || keys[keys.Length-1].IsBlack) return "Missing outer white key";
        widths.Sort(); depths.Sort();
        float pitch=widths[widths.Count/2], depth=depths[depths.Count/2];
        if (!(pitch>0 && depth>0)) return "Invalid white-key spacing or depth";
        Key previous=null;
        foreach (var k in keys)
        {
            var p=k.Polygon;
            float w=(p[1].x-p[0].x)/pitch, d=Depth(k)/depth;
            if (k.IsBlack)
            {
                if (p.Length!=4 || w<.30f || w>.82f || d<.35f || d>.85f ||
                    p[0].x>=previous.Polygon[1].x || p[1].x<=previous.Polygon[1].x)
                    return $"Black key size or position at MIDI {k.Midi}";
                continue;
            }
            // An independently measured end may need several bounded steps to recover.
            // Permit an existing end-width error only while it stays equal or improves.
            float widthTolerance=.12f;
            if (previousKeys?.Length==keys.Length && (k==keys[0] || k==keys[keys.Length-1]))
            {
                var old=previousKeys[k==keys[0]?0:keys.Length-1];
                if(old?.Midi==k.Midi && old.Polygon?.Length>=4)
                    widthTolerance=Math.Max(widthTolerance,Math.Abs((old.Polygon[1].x-old.Polygon[0].x)/pitch-1));
            }
            if (Math.Abs(w-1)>widthTolerance || Math.Abs(d-1)>.10f) return $"White key size at MIDI {k.Midi}";
            if (previous!=null && Math.Abs(p[0].x-previous.Polygon[1].x)>.08f*pitch)
                return $"White key seam at MIDI {k.Midi}";
            previous=k;
        }
        return null;
    }

    internal static bool ShiftBlackTips(Result map,float step)
    {
        var keys=map.Keys;
        var delta=Vector2.up*step;
        for(int i=0;i<keys.Length;i++)
        {
            var k=keys[i];
            if(!k.IsBlack)continue;
            if(i==0 || i+1==keys.Length || k.Polygon.Length!=4)return false;
            var low=keys[i-1].Polygon;
            var high=keys[i+1].Polygon;
            if(low.Length<6 || high.Length<6)return false;
            for(int j=0;j<2;j++)
            {
                float y=k.Polygon[j].y+step;
                if(!(y>.12f && y<.78f))return false;
                k.Polygon[j]+=delta;
                if(k.FrontBase?.Length==2)k.FrontBase[j]+=delta;
                low[2+j]+=delta;
                high[high.Length-1-j]+=delta;
            }
            k.Center+=delta*.5f;
        }
        return true;
    }

    internal static void SetBlackDimensions(Result map,float width,float tip)
    {
        var keys=map.Keys;
        foreach(var k in keys)
        {
            if(!k.IsBlack)continue;
            float x=k.Center.x;
            k.Polygon=BlackPolygon(x-width*.5f,x+width*.5f,tip);
            k.Center=new Vector2(x,(1+tip)*.5f);
        }
        for(int i=0;i<keys.Length;i++)
        {
            var key=keys[i];
            if(!key.IsBlack)key.Polygon=WhitePolygon(key.Polygon[0].x,key.Polygon[1].x,
                AdjacentBlack(keys,i-1),AdjacentBlack(keys,i+1));
        }
        ClearBlackKeyOpenings(keys);
    }

    static Vector2[] WhitePolygon(float l, float r, BlackShape leftBlack, BlackShape rightBlack)
    {
        var p = new List<Vector2>(8) { new Vector2(l, 0), new Vector2(r, 0) };
        if (rightBlack.Exists) { p.Add(new Vector2(r, rightBlack.Tip)); p.Add(new Vector2(rightBlack.Left, rightBlack.Tip)); }
        p.Add(new Vector2(rightBlack.Exists ? rightBlack.Left : r, 1));
        p.Add(new Vector2(leftBlack.Exists ? leftBlack.Right : l, 1));
        if (leftBlack.Exists) { p.Add(new Vector2(leftBlack.Right, leftBlack.Tip)); p.Add(new Vector2(l, leftBlack.Tip)); }
        return p.ToArray();
    }

    static Vector2[] BlackPolygon(float left, float right, float tip)
    {
        return new[] { new Vector2(left, tip), new Vector2(right, tip), new Vector2(right, 1), new Vector2(left, 1) };
    }

    // Keep the exposed white stem outside its neighbour's body. Both the
    // nominal layout and the companion send the notch corners in perimeter order.
    internal static void ClearBlackKeyOpenings(Key[] keys)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i].IsBlack) continue;
            var p = keys[i].Polygon;
            var left = i > 0 && keys[i-1].IsBlack ? keys[i-1] : null;
            var right = i+1 < keys.Length && keys[i+1].IsBlack ? keys[i+1] : null;
            if (p == null || p.Length != 4 + (left == null ? 0 : 2) + (right == null ? 0 : 2)) continue;
            float gap = (p[1].x - p[0].x) * .03f;
            if (right?.Polygon?.Length == 4)
            {
                float side = right.Polygon[0].x;
                if (right.FrontBase?.Length == 2) side = Mathf.Min(side,right.FrontBase[0].x);
                p[3].x = Mathf.Min(p[3].x,side-gap);
                p[4].x = Mathf.Min(p[4].x,right.Polygon[3].x-gap);
            }
            if (left?.Polygon?.Length == 4)
            {
                int n = p.Length;
                float side = left.Polygon[1].x;
                if (left.FrontBase?.Length == 2) side = Mathf.Max(side,left.FrontBase[1].x);
                p[n-2].x = Mathf.Max(p[n-2].x,side+gap);
                p[n-3].x = Mathf.Max(p[n-3].x,left.Polygon[2].x+gap);
            }
        }
    }

    static BlackShape AdjacentBlack(Key[] keys, int index)
    {
        if (index < 0 || index >= keys.Length || !keys[index].IsBlack) return default(BlackShape);
        var p = keys[index].Polygon;
        return new BlackShape { Exists = true, Left = p[0].x, Right = p[1].x, Tip = p[0].y };
    }

    // Re-intersect each measured ray with the black-key top, parallel to the
    // white-key plane. The virtual camera position uses normalized keyboard x/y.
    // Both heights are signed metres above the physical white-key plane.
    public static void CorrectBlackParallax(Result map, Vector2 cameraOnKeyboard, float cameraHeight, float blackHeight)
    {
        if (map == null || !map.HasImageEvidence || map.BlackParallaxCorrected) return;
        float fraction = blackHeight / cameraHeight;
        if (!(blackHeight > 0 && fraction > 0 && fraction < .2f)) return;
        var keys = map.Keys;
        bool changed = false;
        for (int i = 1; i + 1 < keys.Length; i++)
        {
            var key = keys[i];
            if (!key.IsBlack || !key.Observed) continue;
            var p = key.Polygon;
            float l = Mathf.Lerp(p[0].x, cameraOnKeyboard.x, fraction);
            float r = Mathf.Lerp(p[1].x, cameraOnKeyboard.x, fraction);
            float tip = key.TipMeasured ? Mathf.Lerp(p[0].y, cameraOnKeyboard.y, fraction) : p[0].y;
            float seam = keys[i - 1].Polygon[1].x;
            var prev = AdjacentBlack(keys, i - 2);
            var next = AdjacentBlack(keys, i + 2);
            float min = prev.Exists ? prev.Right : keys[i - 1].Polygon[0].x;
            float max = next.Exists ? next.Left : keys[i + 1].Polygon[1].x;
            // Reject implausible camera estimates instead of moving a surface into
            // another note, inverting a white notch or erasing the visible key front.
            if (!(l > min && l < seam && r > seam && r < max && tip > .1f && tip < .9f)) continue;
            key.Polygon = BlackPolygon(l, r, tip);
            key.Center = new Vector2((l + r) * .5f, (tip + 1f) * .5f);
            changed = true;
        }
        if (!changed) return;
        for (int i = 0; i < keys.Length; i++)
        {
            var key = keys[i];
            if (key.IsBlack) continue;
            key.Polygon = WhitePolygon(key.Polygon[0].x, key.Polygon[1].x,
                AdjacentBlack(keys, i - 1), AdjacentBlack(keys, i + 1));
        }
        PianoSegmenter.ClearBlackKeyOpenings(keys);
        map.BlackParallaxCorrected = true;
    }

    [DllImport("jam_geometry", CallingConvention=CallingConvention.Cdecl)]
    internal static extern int jam_canny_seams(IntPtr pixels, int width, int height, [In] float[] features,
        int count, [In,Out] float[] lines, IntPtr preview);

    // The original profile measures a gap in a rectified front band. A paired Canny
    // line can recover a faint gap, or corroborate and refine an existing measurement.
    static bool[] FuseCanny(Color32[] pixels, int width, int height, Projection projection, float[] edges, bool[] seen)
    {
        int whites = edges.Length - 1, count = whites - 1;
        if (count == 0 || width < 32 || height < 32) return null;
        var rows = new float[count * 10];
        var lines = new float[count * 8];
        for (int slot = 1; slot < whites; slot++)
        {
            float u = (float)slot / whites;
            var a = projection.At(u, .015f);
            var b = projection.At(u, .32f);
            var pitch = projection.At(u + .5f / whites, .16f) - projection.At(u - .5f / whites, .16f);
            int i = (slot-1) * 10;
            rows[i] = a.x; rows[i+1] = height-1-a.y;
            rows[i+2] = b.x; rows[i+3] = height-1-b.y;
            rows[i+4] = rows[i+6] = pitch.x;
            rows[i+5] = rows[i+7] = -pitch.y;
            rows[i+9] = slot;
        }
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            if (jam_canny_seams(pin.AddrOfPinnedObject(),width,height,rows,count,lines,IntPtr.Zero) <= 0) return null;
        }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
        finally { pin.Free(); }

        var supported = new bool[whites+1];
        for (int slot = 1; slot < whites; slot++)
        {
            int i = (slot-1) * 8;
            if (lines[i+7] <= 0) continue;
            var normal = new Vector2(lines[i], -lines[i+1]);
            float constant = lines[i+2] - lines[i+1]*(height-1);
            float near = projection.SeamAt(normal,constant,.07f), far = projection.SeamAt(normal,constant,.25f);
            float seam = (near+far)*.5f;
            if (!(Mathf.Abs(near-far)*whites <= .10f && Mathf.Abs(seam*whites-slot) <= .32f)) continue;
            if (seen[slot] && Mathf.Abs(seam-edges[slot])*whites > .12f) continue;
            edges[slot] = seen[slot] ? Mathf.Lerp(edges[slot],seam,.65f) : seam;
            seen[slot] = supported[slot] = true;
        }
        return supported;
    }

    public static Result Detect(Color32[] pixels, int width, int height, Vector2[] corners,
                                int whiteCount, int lowestMidi)
    {
        return Detect(pixels,width,height,corners,whiteCount,lowestMidi,out _);
    }

    internal static Result Detect(Color32[] pixels, int width, int height, Vector2[] corners,
                                  int whiteCount, int lowestMidi, out bool[] cannySeams)
    {
        Projection? projection = ValidCorners(corners) ? new Projection(corners) : (Projection?)null;
        return Detect(pixels,width,height,projection,whiteCount,lowestMidi,out cannySeams);
    }

    internal static Result DetectTracked(Color32[] pixels, int width, int height, Vector3[] homogeneous,
                                         int whiteCount, int lowestMidi, out bool[] cannySeams)
    {
        // Keep the measured fourth corner whenever the entire bed is in front of the lens.
        var q = new Vector2[4];
        bool inFront = true;
        for (int i=0; i<4; i++)
        {
            var p = homogeneous[i];
            if (p.z<=.000001f) { inFront=false; break; }
            q[i] = new Vector2(p.x/p.z,p.y/p.z);
        }
        if (inFront) return Detect(pixels,width,height,q,whiteCount,lowestMidi,out cannySeams);
        var plane = new Projection(homogeneous[0],homogeneous[1],homogeneous[3]);
        return Detect(pixels,width,height,plane,whiteCount,lowestMidi,out cannySeams);
    }

    private static Result Detect(Color32[] pixels, int width, int height, Projection? projection,
                                 int whiteCount, int lowestMidi, out bool[] cannySeams)
    {
        cannySeams = null;
        var result = new Result();
        int[] notes = Notes(whiteCount, lowestMidi);
        if (notes == null)
        {
            result.Status = "Choose a white starting note and a key range within MIDI 0–127.";
            return result;
        }
        int scale = whiteCount * SamplesPerWhite;
        float[,] grid = null;
        float[] front = null, rear = null;
        if (pixels != null && width > 1 && height > 1 && (long)width * height <= pixels.Length && projection.HasValue)
        {
            grid = new float[Rows + 1, scale + 1];
            var map = projection.Value;
            for (int row = 0; row <= Rows; row++)
                for (int x = 0; x <= scale; x++)
                    grid[row, x] = Pixel(pixels, width, height, map.At((float)x / scale, (float)row / Rows));
            front = Band(grid, 4, 11);
            rear = Band(grid, 28, 35);
        }

        var edges = new float[whiteCount + 1];
        var seen = new bool[edges.Length];
        var blacks = new BlackShape[edges.Length];
        int blackCount = 0;
        for (int i = 0; i <= whiteCount; i++)
        {
            int nominal = i * SamplesPerWhite;
            float sample = nominal;
            if (i > 0 && i < whiteCount && grid != null)
            {
                seen[i] = FindSeam(front, nominal, out sample);
            }
            edges[i] = sample / scale;
        }
        if (grid != null) cannySeams = FuseCanny(pixels,width,height,projection.Value,edges,seen);
        for (int i = 1; i < whiteCount; i++)
        {
            if (seen[i]) result.FoundWhiteSeams++;
            if (notes[i] - notes[i - 1] != 2) continue;
            blackCount++;
            BlackShape black = DefaultBlack(edges[i], 1f / whiteCount, notes[i - 1] + 1);
            if (grid != null && FindBlack(rear, grid, ref black)) result.FoundBlackKeys++;
            blacks[i] = black;
        }

        var keys = new List<Key>(whiteCount + blackCount);
        for (int i = 0; i < whiteCount; i++)
        {
            float l = edges[i], r = edges[i + 1];
            var leftBlack = blacks[i];
            var rightBlack = blacks[i + 1];
            // Draw the true exposed white surface, with a notch for each neighbouring black key.
            keys.Add(new Key { Midi = notes[i], IsBlack = false, Polygon = WhitePolygon(l, r, leftBlack, rightBlack),
                Center = new Vector2((l + r) * .5f, .17f), Observed = seen[i] || seen[i + 1] });
            if (!rightBlack.Exists) continue;
            float bl = rightBlack.Left, br = rightBlack.Right, tip = rightBlack.Tip;
            keys.Add(new Key { Midi = notes[i] + 1, IsBlack = true, Observed = rightBlack.Observed,
                Polygon = BlackPolygon(bl, br, tip), TipMeasured = rightBlack.TipMeasured,
                Center = new Vector2((bl + br) * .5f, (tip + 1f) * .5f) });
        }
        result.Keys = keys.ToArray();
        ClearBlackKeyOpenings(result.Keys);
        result.MeasuredSeams = seen;
        int measured = result.FoundWhiteSeams + result.FoundBlackKeys;
        result.HasImageEvidence = measured > 0;
        result.Confidence = (float)measured / Math.Max(1, whiteCount - 1 + blackCount);
        result.Status = result.HasImageEvidence
            ? string.Format("Measured {0}/{1} white seams and {2}/{3} black keys.", result.FoundWhiteSeams, whiteCount - 1, result.FoundBlackKeys, blackCount)
            : "Using calibrated key spacing. No key edges measured.";
        return result;
    }
}
