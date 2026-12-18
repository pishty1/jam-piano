using System;
using System.Collections.Generic;
using UnityEngine;

// Key geometry in metres in the fitted keyboard frame. X increases in pitch, Y is height,
// and Z points to the rear. Picking and the depth-only rendering pass share the same triangles.
internal sealed class PianoKeySurface
{
    internal const float NominalBlackHeight = .013f;
    internal readonly List<Vector3> Vertices = new List<Vector3>(80);
    internal readonly List<int> Indices = new List<int>(150);
    internal readonly List<float> Shades = new List<float>(80);
    internal int SolidIndices, SolidVertices;
    internal Vector3 LabelPosition;
    internal float LabelWidth;
    internal Vector3 WhiteCorner(bool treble,bool rear)
    {
        if(!rear)return Vertices[treble?1:0];
        // Only the rear pair lies at the maximum depth of the top perimeter.
        var best=Vertices[0];
        for(int i=1;i<whiteTopCount;i++)
        {
            var v=Vertices[i];
            if(v.z>best.z+.000001f || (Mathf.Abs(v.z-best.z)<=.000001f && (treble?v.x>best.x:v.x<best.x)))best=v;
        }
        return best;
    }
    private int whiteTopCount;
    internal bool IsBlack => whiteTopCount==0;
    // The playable top can be L-shaped. Find the nearest boundary in both
    // keyboard axes, including the front of raised black keys.
    internal Vector2 ShadowCorrection(Vector3 tip)
    {
        int count=whiteTopCount>0 ? whiteTopCount : 4;
        Vector2 point=new Vector2(tip.x,tip.z), nearest=default;
        bool inside=false;
        float shortest=float.PositiveInfinity;
        for (int i=0;i<count;i++)
        {
            Vector3 a=Vertices[i], b=Vertices[(i+1)%count];
            if ((a.z>tip.z)!=(b.z>tip.z) && tip.x<a.x+(tip.z-a.z)*(b.x-a.x)/(b.z-a.z))
                inside=!inside;
            Vector2 start=new Vector2(a.x,a.z), edge=new Vector2(b.x-a.x,b.z-a.z);
            float t=Mathf.Clamp01(Vector2.Dot(point-start,edge)/Mathf.Max(edge.sqrMagnitude,1e-10f));
            Vector2 delta=start+t*edge-point;
            if (delta.sqrMagnitude<shortest) { shortest=delta.sqrMagnitude; nearest=delta; }
        }
        return inside ? Vector2.zero : nearest;
    }
    internal Vector3 RearLanding;
    internal float RearLandingHalfWidth;
    internal Vector3 ProjectedLanding;
    internal float ProjectedLandingHalfWidth;
    internal Vector3 StripCorner(int i)
    {
        float x = RearLandingHalfWidth * (i < 2 ? -1 : 1);
        float z = Mathf.Min(.002f, RearLandingHalfWidth*.4f) * (i == 1 || i == 2 ? 1 : -1);
        return RearLanding + new Vector3(x,.00035f,z);
    }
    private Vector3 minimum = Vector3.positiveInfinity, maximum = Vector3.negativeInfinity;

    // Before publishing a snapshot, use the same mesh builder as display and picking.
    // During fitting, substitute a valid prior or nominal contour for each malformed
    // key. During a localized repair, any malformed shape rejects the whole change.
    internal static bool CheckMap(PianoSegmenter.Result map, Vector3[] corners, PianoSegmenter.Result prior = null, PianoSegmenter.Key[] previousWidths = null)
    {
        Vector3 across = corners[1] - corners[0], away = corners[3] - corners[0];
        float width = across.magnitude;
        float skew = Vector3.Dot(away, across.normalized);
        float depth = Vector3.ProjectOnPlane(away, across.normalized).magnitude;
        if (!(width > .02f && width < 3f && depth > .035f && depth < .5f)) return false;
        PianoSegmenter.ConstrainTopC(map.Keys);
        PianoSegmenter.Result nominal = null;
        for (int i = 0; i < map.Keys.Length; i++)
        {
            if (map.Keys[i]==null) return false;
            if (Build(map.Keys[i], width, depth, skew) != null) continue;
            if (prior == null) return false;
            var replacement = prior.Keys[i];
            if (Build(replacement, width, depth, skew) == null)
            {
                if (nominal == null)
                    nominal = PianoSegmenter.Layout(Array.FindAll(map.Keys, k => !k.IsBlack).Length, map.Keys[0].Midi);
                replacement = nominal.Keys[i];
                if (Build(replacement, width, depth, skew) == null) return false;
            }
            map.Keys[i] = replacement;
        }
        return PianoSegmenter.GeometryIssue(map.Keys,previousWidths)==null;
    }

    internal static PianoKeySurface Build(PianoSegmenter.Key key, float width, float depth, float skew)
    {
        var uv = key.Polygon;
        if (uv == null || uv.Length < 3 || uv.Length > 32 || (key.IsBlack && uv.Length != 4)) return null;
        var boundary = new Vector3[uv.Length];
        for (int i = 0; i < uv.Length; i++)
        {
            if (!Finite(uv[i]) || uv[i].x < -.04f || uv[i].x > 1.04f || uv[i].y < -.12f || uv[i].y > 1.12f) return null;
            // The unnotched top C has two straight sides. Independent rear seam
            // measurements can otherwise turn it into a wedge on a refined map.
            float x=uv[i].x;
            if(key.Midi==108 && !key.IsBlack && uv.Length==4 && i>=2)
                x=uv[3-i].x;
            // B7 shares C8's left seam. Carry its front edge to the rear too.
            if(key.Midi==107 && !key.IsBlack && (uv.Length==4 || uv.Length==6) && i==2)
                x=uv[1].x;
            boundary[i] = new Vector3(x * width + uv[i].y * skew, 0, uv[i].y * depth);
        }

        var surface = new PianoKeySurface();
        bool valid = key.IsBlack
            ? surface.Black(key, boundary, width, depth, skew)
            : surface.White(boundary);
        return valid ? surface : null;
    }

    // The exposed right seam ends before the raised black key or the casing.
    internal void WhiteSeam(float bedDepth, out Vector3 a, out Vector3 b)
    {
        var front = Vertices[1];
        var end = Vertices[2];
        float fraction = Mathf.Min(.95f,.42f*bedDepth/Mathf.Max(.001f,end.z-front.z));
        a = Vector3.Lerp(front,end,.035f*fraction);
        b = Vector3.Lerp(front,end,fraction);
    }

    internal const float WhiteFrontInset=.00055f;

    private bool White(Vector3[] p)
    {
        float keyWidth = p[1].x - p[0].x;
        if (keyWidth < .004f || keyWidth > .06f) return false;
        Vector3 rear = Vector3.forward;
        // The tracked front is the outside edge. Only the narrow front lip turns down.
        Vector3 frontLeft = p[0], frontRight = p[1];
        p[0] += rear * WhiteFrontInset;
        p[1] += rear * WhiteFrontInset;
        whiteTopCount=p.Length;
        if (!Top(p)) return false;
        Vector3 edgeL = frontLeft - Vector3.up * .00065f, edgeR = frontRight - Vector3.up * .00065f;
        Vector3 lowerL = frontLeft - Vector3.up * .0035f, lowerR = frontRight - Vector3.up * .0035f;
        Quad(p[0], p[1], edgeR, edgeL, .90f);
        Quad(edgeL, edgeR, lowerR, lowerL, .72f);
        FinishSolid();
        Outline(p, Vector3.up, .00060f);
        // Front seams can end at different depths. Follow the board toward the back,
        // then centre the entire label inside the actual polygon at its printing depth.
        float front = Mathf.Max(p[0].z,p[1].z);
        float z = Mathf.Lerp(front,maximum.z,.115f);
        return PlaceWhiteLabel(p,z) || PlaceWhiteLabel(p,Mathf.Lerp(front,maximum.z,.34f));
    }

    private bool PlaceWhiteLabel(Vector3[] p, float centerZ)
    {
        float low = float.NegativeInfinity, high = float.PositiveInfinity;
        for (int row = -1; row <= 1; row++)
        {
            TopSpan(p,centerZ + row*.0035f,out float left,out float right);
            low=Mathf.Max(low,left); high=Mathf.Min(high,right);
        }
        if (!(high-low>.001f)) return false;
        LabelPosition = new Vector3((low+high)*.5f,0,centerZ);
        LabelWidth = (high-low)*.78f;
        return true;
    }

    private static void TopSpan(Vector3[] p,float z,out float left,out float right)
    {
        left = float.PositiveInfinity;
        right = float.NegativeInfinity;
        for (int i=0; i<p.Length; i++)
        {
            Vector3 a=p[i], b=p[(i+1)%p.Length];
            if ((a.z>z) == (b.z>z)) continue;
            float x = a.x + (b.x-a.x) * ((z-a.z)/(b.z-a.z));
            left = Mathf.Min(left,x);
            right = Mathf.Max(right,x);
        }
    }

    private void SetRearLanding(Vector3[] top)
    {
        float front = top[0].z, back = front, rearEdge = front;
        for (int i=0; i<top.Length; i++)
        {
            float z = top[i].z;
            front = Mathf.Min(front,z);
            back = Mathf.Max(back,z);
            rearEdge = Mathf.Max(rearEdge,Mathf.Min(z,top[(i+1)%top.Length].z));
        }
        // Use the shallower corner of the casing edge when the two rear corners
        // differ. A pointed contour still needs a landing inside its rear strip.
        float end = Mathf.Max(rearEdge,Mathf.Lerp(front,back,.85f));
        float depth = end - Mathf.Min(.009f,.09f*(end-front));
        TopSpan(top,depth,out float left,out float right);
        RearLanding = new Vector3((left+right)*.5f,top[0].y,depth);

        // The whole bar footprint fits in the circle bounded by the nearest
        // polygon edge, including the adjacent black-key notches and rear bevel.
        float radiusSquared = float.PositiveInfinity;
        for (int i=0; i<top.Length; i++)
        {
            Vector3 a=top[i], edge=top[(i+1)%top.Length]-a;
            float along = edge.sqrMagnitude > 0 ? Mathf.Clamp01(Vector3.Dot(RearLanding-a,edge)/edge.sqrMagnitude) : 0;
            radiusSquared = Mathf.Min(radiusSquared,(RearLanding-(a+edge*along)).sqrMagnitude);
        }
        RearLandingHalfWidth = .8f*Mathf.Sqrt(radiusSquared);

        // Bring the projected strike line forward while staying on this fitted key.
        float projectedDepth = depth - Mathf.Min(.022f, (depth-front)*.20f);
        TopSpan(top,projectedDepth,out left,out right);
        ProjectedLanding = new Vector3((left+right)*.5f,top[0].y,projectedDepth);
        ProjectedLandingHalfWidth = Mathf.Min(RearLandingHalfWidth,(right-left)*.4f);
    }

    private bool Black(PianoSegmenter.Key key, Vector3[] p, float width, float depth, float skew)
    {
        float height = key.MeasuredHeight > 0 ? key.MeasuredHeight : NominalBlackHeight;
        if (!(height >= .002f && height <= .035f)) return false;
        var across = (p[1] - p[0]).normalized;
        var rear = ((p[2] + p[3]) - (p[0] + p[1])).normalized;
        float keyWidth = Vector3.Distance(p[0], p[1]);
        if (keyWidth < .0035f || keyWidth > .028f || rear.z < .5f) return false;

        var bottom = (Vector3[])p.Clone();
        float forwardRun = Mathf.Min(.0024f, height * .18f);
        bottom[0] -= rear * forwardRun;
        bottom[1] -= rear * forwardRun;
        if (key.FrontBase != null && key.FrontBase.Length == 2)
        {
            // Measured base vertices locate the ends of the sloping nose at white-key height.
            var lo = key.FrontBase[0]; var hi = key.FrontBase[1];
            if (Finite(lo) && Finite(hi) && hi.x > lo.x)
            {
                var a = new Vector3(lo.x * width + lo.y * skew, 0, lo.y * depth);
                var b = new Vector3(hi.x * width + hi.y * skew, 0, hi.y * depth);
                if ((a-p[0]).sqrMagnitude < .000625f && (b-p[1]).sqrMagnitude < .000625f)
                { bottom[0] = a; bottom[1] = b; }
            }
        }

        var top = new Vector3[4];
        var shoulder = new Vector3[4];
        float bevel = Mathf.Min(.00055f, keyWidth * .055f);
        for (int i = 0; i < 4; i++)
        {
            Vector3 lateral = (i == 0 || i == 3) ? across : -across;
            Vector3 lengthwise = i < 2 ? rear : -rear;
            top[i] = p[i] + lateral * bevel + lengthwise * bevel + Vector3.up * height;
            shoulder[i] = p[i] + Vector3.up * (height - bevel);
        }
        // Keep the measured body width. Give a rectangular cap a gently
        // tapered nose, preserving any stronger taper already in the contour.
        float rearWidth = Vector3.Dot(p[2] - p[3], across);
        float tipInset = Mathf.Clamp((keyWidth - rearWidth) * .5f + .0006f, 0, .0006f);
        top[0] += across * tipInset;
        top[1] -= across * tipInset;
        shoulder[0] += across * tipInset;
        shoulder[1] -= across * tipInset;
        if (!Top(top)) return false;
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            Quad(top[i], top[j], shoulder[j], shoulder[i], .89f);
            Quad(shoulder[i], shoulder[j], bottom[j], bottom[i], i == 0 ? .78f : .62f);
        }
        FinishSolid();
        Outline(top, Vector3.up, .00062f);
        Vector3 frontNormal = Vector3.Cross(shoulder[1]-shoulder[0], bottom[0]-shoulder[0]).normalized;
        Ribbon(bottom[0], bottom[1], frontNormal, .00048f);
        Ribbon(bottom[0], shoulder[0], frontNormal, .00043f);
        Ribbon(shoulder[1], bottom[1], frontNormal, .00043f);
        LabelPosition = Vector3.Lerp((top[0]+top[1])*.5f, (top[3]+top[2])*.5f, .36f);
        LabelWidth = keyWidth * .79f;
        return true;
    }

    private static bool Finite(Vector2 p) => !float.IsNaN(p.x) && !float.IsInfinity(p.x) &&
        !float.IsNaN(p.y) && !float.IsInfinity(p.y);

    private void FinishSolid()
    {
        SolidVertices = Vertices.Count;
        SolidIndices = Indices.Count;
        foreach (var vertex in Vertices)
        {
            minimum = Vector3.Min(minimum, vertex);
            maximum = Vector3.Max(maximum, vertex);
        }
    }

    private void Outline(Vector3[] points, Vector3 normal, float width)
    {
        for (int i = 0; i < points.Length; i++)
            Ribbon(points[i], points[(i+1)%points.Length], normal, width);
    }

    private void Ribbon(Vector3 a, Vector3 b, Vector3 normal, float width)
    {
        Vector3 side = Vector3.Cross(normal, b-a).normalized * (.5f * width);
        if (side.sqrMagnitude < 1e-12f) return;
        // Keep the contour fixed to the surface as the viewer moves.
        var bias = normal * .00007f;
        Quad(a-side+bias, a+side+bias, b+side+bias, b-side+bias, 1);
    }

    private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float shade)
    {
        int start = Vertices.Count;
        Vertices.Add(a); Vertices.Add(b); Vertices.Add(c); Vertices.Add(d);
        for (int i = 0; i < 4; i++) Shades.Add(shade);
        Indices.Add(start); Indices.Add(start + 1); Indices.Add(start + 2);
        Indices.Add(start); Indices.Add(start + 2); Indices.Add(start + 3);
    }

    // Ear clipping retains the concave L and T notches. Work in metric X/Z coordinates.
    private bool Top(Vector3[] p)
    {
        var remaining = new List<int>(p.Length);
        float area = 0;
        for (int i = 0; i < p.Length; ++i)
        {
            var before = p[(i+p.Length-1)%p.Length];
            var after = p[(i+1)%p.Length];
            area += Cross(p[i], after);
            if (Mathf.Abs(Cross(p[i]-before, after-p[i])) > 1e-10f) remaining.Add(i);
            Vertices.Add(p[i]); Shades.Add(1f);
        }
        if (remaining.Count < 3 || Mathf.Abs(area) < 1e-7f) return false;
        if (area < 0) remaining.Reverse();
        while (remaining.Count >= 3)
        {
            bool clipped = false;
            for (int i = 0; i < remaining.Count; ++i)
            {
                int a = remaining[(i+remaining.Count-1)%remaining.Count];
                int b = remaining[i], c = remaining[(i+1)%remaining.Count];
                if (Cross(p[b]-p[a], p[c]-p[a]) <= 1e-10f) continue;
                bool occupied = false;
                foreach (int k in remaining)
                {
                    if (k == a || k == b || k == c) continue;
                    if (Cross(p[b]-p[a],p[k]-p[a]) >= -1e-10f &&
                        Cross(p[c]-p[b],p[k]-p[b]) >= -1e-10f &&
                        Cross(p[a]-p[c],p[k]-p[c]) >= -1e-10f) { occupied = true; break; }
                }
                if (occupied) continue;
                Indices.Add(a); Indices.Add(b); Indices.Add(c);
                remaining.RemoveAt(i);
                clipped = true;
                break;
            }
            if (!clipped) return false;
        }
        SetRearLanding(p);
        return true;
    }

    private static float Cross(Vector3 a, Vector3 b) => a.x*b.z - a.z*b.x;

    internal bool TryHit(Ray ray, ref float closest)
    {
        float enter = 0, exit = closest;
        var origin = ray.origin; var direction = ray.direction;
        if (!Slab(origin.x,direction.x,minimum.x,maximum.x,ref enter,ref exit) ||
            !Slab(origin.z,direction.z,minimum.z,maximum.z,ref enter,ref exit) ||
            !Slab(origin.y,direction.y,minimum.y,maximum.y,ref enter,ref exit)) return false;
        bool hit = false;
        for (int i = 0; i < SolidIndices; i += 3)
        {
            Vector3 a = Vertices[Indices[i]];
            Vector3 e1 = Vertices[Indices[i+1]] - a, e2 = Vertices[Indices[i+2]] - a;
            Vector3 h = Vector3.Cross(direction,e2);
            float det = Vector3.Dot(e1,h);
            if (Mathf.Abs(det) < 1e-10f) continue;
            Vector3 delta = origin - a;
            float u = Vector3.Dot(delta,h) / det;
            if (u < 0 || u > 1) continue;
            Vector3 q = Vector3.Cross(delta,e1);
            float v = Vector3.Dot(direction,q) / det;
            if (v < 0 || u + v > 1) continue;
            float t = Vector3.Dot(e2,q) / det;
            if (t >= 0 && t < closest) { closest = t; hit = true; }
        }
        return hit;
    }

    private static bool Slab(float o, float d, float lo, float hi, ref float enter, ref float exit)
    {
        if (Mathf.Abs(d) < 1e-7f) return o >= lo && o <= hi;
        float a = (lo-o)/d, b = (hi-o)/d;
        if (a > b) { float swap=a; a=b; b=swap; }
        enter = Mathf.Max(enter,a); exit = Mathf.Min(exit,b);
        return enter <= exit;
    }
}
