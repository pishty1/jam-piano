using System;
using UnityEngine;

// The registration worker supplies corroborated metric residuals against this map.
// Each physical seam has one position shared by the two adjacent white polygons.
internal sealed class PianoLocalWhiteShape
{
    readonly int[] white;
    readonly Vector2[] originalFront;
    PianoWhiteEdgeAdjustment[] consumed;
    internal int AdjustedSeams { get; private set; }
    internal int AdjustedLipCorners { get; private set; }

    internal PianoLocalWhiteShape(PianoSegmenter.Result initial)
    {
        int count=0;
        foreach (var key in initial.Keys) if (!key.IsBlack) count++;
        white = new int[count];
        originalFront = new Vector2[white.Length + 1];
        int slot = 0;
        for (int i = 0; i < initial.Keys.Length; i++)
        {
            var key = initial.Keys[i];
            if (key.IsBlack) continue;
            white[slot] = i;
            originalFront[slot++] = key.Polygon[0];
            originalFront[slot] = key.Polygon[1];
        }
    }

    internal bool Apply(PianoSegmenter.Result source, Vector3[] corners, PianoWhiteEdgeAdjustment[] edges,
        out PianoSegmenter.Result adjusted, int selectedWhiteSlot = -1)
    {
        adjusted = null;
        AdjustedSeams = AdjustedLipCorners = 0;
        if (edges == null || edges.Length == 0 || ReferenceEquals(consumed, edges) || corners?.Length != 4 || white.Length < 2)
            return false;
        if (!Array.Exists(edges,e=>Mathf.Abs(e.Metres)>=.0004f)) return false;
        int n = white.Length;
        var across = corners[1]-corners[0]; var away = corners[3]-corners[0];
        float width = across.magnitude, skew = Vector3.Dot(away, across.normalized);
        float depth = Vector3.ProjectOnPlane(away, across.normalized).magnitude, pitch = width/n;
        if (!(depth > .06f && depth < .32f && pitch > .012f && pitch < .035f)) return false;
        var gap = new float[n+1]; var lip = new float[n];
        var gapSeen = new byte[n+1]; var lipSeen = new byte[n];
        foreach (var e in edges)
        {
            bool isGap = e.Kind == 0;
            if (e.Kind != 1 && !isGap || e.Slot < (isGap ? 1 : 0) || e.Slot >= n) continue;
            if (!(Mathf.Abs(e.Metres) <= (isGap ? .34f*pitch : .014f))) continue;
            var offset = isGap ? gap : lip; var seen = isGap ? gapSeen : lipSeen;
            if (seen[e.Slot] != 0 && Mathf.Abs(offset[e.Slot]-e.Metres) > .00065f)
                seen[e.Slot] = 2;
            else if (seen[e.Slot] == 0)
            { offset[e.Slot] = e.Metres; seen[e.Slot] = 1; }
        }
        float X(Vector2 p) => width*p.x+skew*p.y;
        Vector2 Move(Vector2 p, float dx, float dz)
        {
            float dy = dz/depth;
            return p + new Vector2((dx-skew*dy)/width,dy);
        }
        for (int attempt=0; attempt<3; attempt++)
        {
            float gain = .90f / (1<<attempt);
            var copy = PianoKeyFusion.CopyMap(source);
            int changedSeams=0, changedLips=0;
            for (int s=0; s<=n; s++)
            {
                if (selectedWhiteSlot >= 0 && s != selectedWhiteSlot && s != selectedWhiteSlot + 1) continue;
                var lower = s>0 ? copy.Keys[white[s-1]].Polygon : null;
                var upper = s<n ? copy.Keys[white[s]].Polygon : null;
                Vector2 front = upper != null ? upper[0] : lower[1];
                float dx = 0, dz = 0;
                if (gapSeen[s] == 1)
                {
                    float prior = X(front)-X(originalFront[s]);
                    dx = Mathf.Clamp(prior+Mathf.Clamp(gain*gap[s],-.15f*pitch,.15f*pitch),-.23f*pitch,.23f*pitch)-prior;
                    bool notch = white[s] != white[s-1]+1;
                    if (notch && dx != 0)
                    {
                        if (lower.Length < 6 || upper.Length < 6) continue;
                        Vector2 lowFoot = lower[3], highFoot = upper[upper.Length-2];
                        float span = X(highFoot)-X(lowFoot), x = X(lower[2]);
                        if (!(span > .0035f && span < .030f && x > X(lowFoot) && x < X(highFoot))) continue;
                        // Clamp the shared cut to the measured black front footprint;
                        // moving a white gap never changes either black side or its depth.
                        float pad = Mathf.Min(.00065f,.055f*span);
                        float limited = Mathf.Clamp(x+dx, X(lowFoot)+pad, X(highFoot)-pad)-x;
                        dx = limited*dx > 0 ? Mathf.Sign(dx)*Mathf.Min(Mathf.Abs(dx),Mathf.Abs(limited)) : 0;
                        if (Mathf.Abs(dx) >= .00035f)
                        {
                            var cut = Vector2.Lerp(lowFoot, highFoot, (x+dx-X(lowFoot))/span);
                            lower[2] = upper[upper.Length-1] = cut;
                        }
                    }
                    else if (!notch && Mathf.Abs(dx) >= .00035f)
                    {
                        // The uninterrupted seam is a single line on the white playing surface.
                        lower[2] = upper[upper.Length-1] = Move(lower[2],dx,0);
                    }
                }
                if (s==0 && lipSeen[0]==1) dz=lip[0];
                else if (s==n && lipSeen[n-1]==1) dz=lip[n-1];
                else if (s>0 && s<n && lipSeen[s-1]==1 && lipSeen[s]==1)
                {
                    // A front corner belongs to two lip segments. Leave it in place at
                    // a missing, already aligned or contradictory neighbouring segment.
                    float a=lip[s-1], b=lip[s];
                    if (a*b>0 && Mathf.Min(Mathf.Abs(a),Mathf.Abs(b))>=.0004f &&
                        Mathf.Abs(a-b)<=.0027f+.15f*Mathf.Min(Mathf.Abs(a),Mathf.Abs(b)))
                        dz=.5f*(a+b);
                }
                if (dz!=0)
                {
                    float prior=(front.y-originalFront[s].y)*depth;
                    dz=Mathf.Clamp(prior+Mathf.Clamp(dz*gain,-.0045f,.0045f),-.009f,.009f)-prior;
                }
                if (Mathf.Abs(dx)<.00035f) dx=0;
                if (Mathf.Abs(dz)<.00035f) dz=0;
                if (dx==0 && dz==0) continue;
                var moved=Move(front,dx,dz);
                if (lower!=null) lower[1]=moved;
                if (upper!=null) upper[0]=moved;
                if (dx!=0)changedSeams++;
                if (dz!=0)changedLips++;
            }
            if (changedSeams+changedLips==0) return false;
            bool safe=true;
            foreach (int index in white)
            {
                var key=copy.Keys[index];var old=source.Keys[index];
                float frontWidth=X(key.Polygon[1])-X(key.Polygon[0]);
                float priorWidth=X(old.Polygon[1])-X(old.Polygon[0]);
                if (frontWidth<Mathf.Min(.58f*pitch,priorWidth)-.000001f ||
                    frontWidth>Mathf.Max(1.43f*pitch,priorWidth)+.000001f) { safe=false;break; }
                var delta=(key.Polygon[0]-old.Polygon[0]+key.Polygon[1]-old.Polygon[1])*.5f;
                if (delta!=Vector2.zero) key.Center=old.Center+delta*.83f;
            }
            if (!safe || !PianoKeySurface.CheckMap(copy,corners)) continue;
            consumed=edges; adjusted=copy; AdjustedSeams=changedSeams; AdjustedLipCorners=changedLips;
            return true;
        }
        return false;
    }
}
