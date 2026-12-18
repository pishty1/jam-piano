using System;
using System.Collections.Generic;
using UnityEngine;

// The casing hides the far end of the white playing surface. Fit its visible
// intersection with that plane. Every sample is in the frozen keyboard frame.
internal sealed class PianoRearEdgeFit
{
    struct Strip
    {
        public bool Seen;
        public float X, Depth, PixelScale, CurrentDepth;
    }

    sealed class Rail
    {
        public Strip[] Strips;
        public Vector3 Eye;
        public DateTime Time;
        public float Intercept, Slope;
        public float At(float x) => Intercept + x * Slope;
    }

    readonly int[] white, rearRight;
    readonly List<Rail> candidates = new List<Rail>(6);
    Vector3[] lastBoard;
    DateTime lastExposure;
    internal bool NeedsOtherView { get; private set; }

    internal PianoRearEdgeFit(PianoSegmenter.Result map)
    {
        var indices = new List<int>();
        var vertices = new List<int>();
        for (int i = 0; i < map.Keys.Length; i++)
        {
            if (map.Keys[i].IsBlack) continue;
            indices.Add(i);
            vertices.Add(i + 1 < map.Keys.Length && map.Keys[i + 1].IsBlack ? 4 : 2);
        }
        white = indices.ToArray();
        rearRight = vertices.ToArray();
    }

    internal void Reset()
    {
        candidates.Clear();
        lastBoard = null;
        NeedsOtherView = false;
    }

    internal bool Observe(PianoCameraFrame frame, Vector3[] corners, PianoSegmenter.Result map,
        bool[] excluded, out PianoSegmenter.Result corrected)
    {
        corrected = null;
        NeedsOtherView = false;
        if (frame?.Pixels == null || frame.Width < 16 || frame.Height < 16 ||
            (long)frame.Width * frame.Height != frame.Pixels.Length || corners?.Length != 4 ||
            frame.Timestamp <= lastExposure) return false;
        lastExposure = frame.Timestamp;
        if (lastBoard != null)
            for (int i = 0; i < 4; i++)
                if ((lastBoard[i] - corners[i]).sqrMagnitude > .00075f * .00075f) { Reset(); break; }
        if (lastBoard == null) lastBoard = (Vector3[])corners.Clone();
        candidates.RemoveAll(r => (frame.Timestamp - r.Time).TotalSeconds > 30);
        var across = corners[1] - corners[0];
        var away = corners[3] - corners[0];
        var right = across.normalized;
        var up = Vector3.Cross(away, right).normalized;
        var back = Vector3.Cross(right, up);
        float width = across.magnitude, depth = Vector3.Dot(away, back), skew = Vector3.Dot(away, right);
        if (!(depth > .06f && depth < .32f && width > .1f && Vector3.Dot(frame.Origin - corners[0], up) > .10f))
            return false;

        Vector3 World(Vector2 uv) => corners[0] + across * uv.x + away * uv.y;
        var view = new Rail { Strips = new Strip[white.Length], Eye = frame.Origin, Time = frame.Timestamp };
        for (int s = 0; s < white.Length; s++)
        {
            if (excluded != null && s < excluded.Length && excluded[s]) continue;
            var p = map.Keys[white[s]].Polygon;
            int r = rearRight[s];
            if (p.Length <= r + 1) continue;
            Vector3 left = World(p[r+1]), end = World(p[r]), mid = (left + end) * .5f;
            Vector2 a = frame.Project(left), b = frame.Project(end), center = frame.Project(mid);
            Vector2 derivative = (frame.Project(mid + back * .002f) - frame.Project(mid - back * .002f)) / .004f;
            if (!TryImage(frame, a, b, derivative, Mathf.Min(.032f, .22f * depth), out float delta, out float speed)) continue;
            var ray = frame.RayAt(center + derivative * delta);
            float divisor = Vector3.Dot(ray.direction, up);
            if (divisor >= -.12f) continue;
            Vector3 hit = ray.GetPoint(Vector3.Dot(corners[0] - ray.origin, up) / divisor) - corners[0];
            view.Strips[s] = new Strip { Seen = true, X = Vector3.Dot(hit, right), Depth = Vector3.Dot(hit, back),
                PixelScale = speed, CurrentDepth = Vector3.Dot(mid - corners[0], back) };
        }
        if (!Fit(view)) return false;
        int off = Array.FindAll(view.Strips, p => p.Seen && Mathf.Abs(p.Depth-p.CurrentDepth)*p.PixelScale > 1.5f).Length;
        NeedsOtherView = off >= 3;

        // Keep the training line frozen. The second exposure judges its prediction
        // on the same physical strips and never contributes to that prediction.
        if (NeedsOtherView)
            for (int i = candidates.Count - 1; i >= 0; i--)
            {
                var prior = candidates[i];
                if ((view.Time - prior.Time).TotalSeconds < .15 || (view.Eye - prior.Eye).sqrMagnitude < .055f * .055f) continue;
                var supported = new bool[white.Length];
                int overlap = 0, pass = 0, improved = 0;
                for (int s = 0; s < white.Length; s++)
                {
                    var p = view.Strips[s];
                    if (!p.Seen || !prior.Strips[s].Seen) continue;
                    var point = corners[0] + right*p.X + back*p.Depth;
                    if (Vector3.Dot((view.Eye-point).normalized,(prior.Eye-point).normalized) > .99756f) continue; // 4 degrees
                    overlap++;
                    float error = Mathf.Abs(prior.At(p.X) - p.Depth) * p.PixelScale;
                    float before = Mathf.Abs(p.CurrentDepth - p.Depth) * p.PixelScale;
                    if (error > 1.8f || error > before + .20f) continue;
                    supported[s] = true;
                    pass++;
                    if (before > 1.5f && error + .8f < before) improved++;
                }
                if (improved < 3 || pass * 4 < overlap * 3) continue;
                var copy = Clip(map, prior, supported, view, width, depth, skew);
                if (copy == null || !PianoKeySurface.CheckMap(copy, corners)) continue;
                corrected = copy;
                // The line is still valid for other strips. Retire just the evidence used.
                foreach (var old in candidates)
                    for (int s = 0; s < supported.Length; s++)
                        if (supported[s]) old.Strips[s].Seen = false;
                NeedsOtherView = false;
                return true;
            }

        // Keep the first reading from a position unless the new crop adds coverage.
        foreach (var old in candidates)
        {
            if ((old.Eye-view.Eye).sqrMagnitude > .035f*.035f) continue;
            bool adds = false;
            for (int s = 0; s < white.Length; s++) adds |= view.Strips[s].Seen && !old.Strips[s].Seen;
            if (!adds) return false;
        }
        if (candidates.Count == 6) candidates.RemoveAt(0);
        candidates.Add(view);
        return false;
    }

    static bool Fit(Rail view)
    {
        var values = new List<float>();
        var pts = view.Strips;
        int count = 0;
        for (int i = 0; i < pts.Length; i++)
        {
            if (!pts[i].Seen) continue;
            count++;
            for (int j = i + 2; j < pts.Length; j++)
                if (pts[j].Seen && pts[j].X - pts[i].X > .03f)
                    values.Add((pts[j].Depth - pts[i].Depth) / (pts[j].X - pts[i].X));
        }
        if (count < 3 || values.Count == 0) return false;
        values.Sort();
        view.Slope = values[values.Count/2];
        if (Mathf.Abs(view.Slope) > .10f) return false;
        values.Clear();
        foreach (var p in pts) if (p.Seen) values.Add(p.Depth - view.Slope*p.X);
        values.Sort();
        view.Intercept = values[values.Count/2];
        int inliers = 0;
        for (int i = 0; i < pts.Length; i++)
        {
            if (!pts[i].Seen) continue;
            pts[i].Seen = Mathf.Abs(pts[i].Depth - view.At(pts[i].X)) * pts[i].PixelScale <= 1.8f;
            if (pts[i].Seen) inliers++;
        }
        return inliers >= 3 && inliers * 3 >= count * 2;
    }

    PianoSegmenter.Result Clip(PianoSegmenter.Result map, Rail line, bool[] supported, Rail check, float width, float depth, float skew)
    {
        var copy = PianoKeyFusion.CopyMap(map);
        bool changed = false;
        float X(Vector2 p) => p.x*width + p.y*skew;
        for (int s = 0; s < white.Length; s++)
        {
            if (!supported[s]) continue;
            var p = copy.Keys[white[s]].Polygon;
            int r = rearRight[s];
            for (int side = 0; side < 2; side++)
            {
                int v = r + side, neighbor = s + (side == 0 ? 1 : -1);
                bool shared = neighbor >= 0 && neighbor < white.Length && Math.Abs(white[neighbor]-white[s]) == 1;
                if (shared && !supported[neighbor]) continue;
                if (shared && side == 1) continue; // assigned to both keys by the lower key
                var old = p[v];
                var foot = p[side == 0 ? r-1 : (v+1)%p.Length];
                float z = old.y*depth, dz = (old.y-foot.y)*depth;
                float denominator = dz - line.Slope*(X(old)-X(foot));
                if (denominator <= .025f) continue;
                var next = old + (old-foot)*((line.At(X(old))-z)/denominator);
                if (next.y < .78f || next.y > 1.11f || next.y < foot.y+.08f) continue;
                if (Mathf.Abs(next.y-old.y)*depth*check.Strips[s].PixelScale < .65f) continue;
                p[v] = next;
                if (shared) copy.Keys[white[neighbor]].Polygon[rearRight[neighbor]+1] = next;
                changed = true;
            }
        }
        return changed ? copy : null;
    }

    // Four rays start inside the projected white strip. Require the same bright-to-dark
    // transition on both halves, a sustained interior and exterior, and a unique peak.
    internal static bool TryImage(PianoCameraFrame f, Vector2 a, Vector2 b, Vector2 d, float range,
        out float delta, out float speed)
    {
        delta = speed = 0;
        var edge = b-a;
        float length = edge.magnitude;
        if (!(length >= 5 && length < 220)) return false;
        var n = new Vector2(-edge.y,edge.x)/length;
        if (Vector2.Dot(n,d) < 0) n = -n;
        speed = Vector2.Dot(n,d);
        if (!(speed > 145 && speed < 6500 && speed > .28f*d.magnitude && speed*range > 2.5f)) return false;
        int steps = Mathf.Clamp(Mathf.CeilToInt(range*speed/.65f), 5, 85);
        float stride = range/steps, pxPerStep = speed*stride;
        Span<float> peaks = stackalloc float[4];
        Span<float> scores = stackalloc float[171];
        int valid = 0;
        for (int j = 0; j < 4; j++)
        {
            var origin = Vector2.Lerp(a,b,.20f+.20f*j);
            int best = 0;
            for (int k = 0; k <= 2*steps; k++)
            {
                var p = origin + d*((k-steps)*stride);
                float score = 0;
                if (p.x >= 6 && p.y >= 6 && p.x < f.Width-7 && p.y < f.Height-7)
                {
                    float light = Luma(f,p-n*3.4f), dark = Luma(f,p+n*3.4f);
                    float contrast = light-dark;
                    if (light > 44 && contrast > Mathf.Max(21f,light*.24f) &&
                        Luma(f,p-n*5.2f) > dark+contrast*.60f && Luma(f,p+n*5.2f) < light-contrast*.60f)
                    {
                        float gradient = Luma(f,p-n*1.05f)-Luma(f,p+n*1.05f);
                        if (gradient > Mathf.Max(9f,contrast*.20f)) score = gradient + .10f*contrast;
                    }
                }
                scores[k] = score;
                if (score > scores[best]) best = k;
            }
            if (best == 0 || best == 2*steps || scores[best] <= 0) continue;
            bool ambiguous = false;
            for (int k = 0; k <= 2*steps; k++)
                if (Mathf.Abs(k-best)*pxPerStep > 3.5f && scores[k] > scores[best]*.83f) { ambiguous = true; break; }
            if (ambiguous) continue;
            float lo = scores[best-1], hi = scores[best+1];
            float bend = 2*scores[best]-lo-hi;
            float fraction = bend > .001f ? Mathf.Clamp((hi-lo)/ (2*bend),-.5f,.5f) : 0;
            peaks[j] = (best-steps+fraction)*stride;
            valid |= 1 << j;
        }
        int votes = 0;
        for (int j = 0; j < 4; j++)
        {
            if ((valid & (1<<j)) == 0) continue;
            int count = 0, mask = 0;
            float sum = 0;
            for (int k = 0; k < 4; k++)
                if ((valid & (1<<k)) != 0 && Mathf.Abs(peaks[j]-peaks[k])*speed < 1.7f)
                { count++; mask |= 1<<k; sum += peaks[k]; }
            if (count <= votes || (mask & 3) == 0 || (mask & 12) == 0) continue;
            votes = count;
            delta = sum/count;
        }
        return votes >= 3;
    }

    static float Luma(PianoCameraFrame f, Vector2 p)
    {
        int x = (int)p.x, y = (int)p.y, i = y*f.Width+x;
        float u = p.x-x, v = p.y-y;
        float Tone(Color32 c) => (54*c.r + 183*c.g + 19*c.b)/256f;
        var px = f.Pixels;
        float a = Tone(px[i])*(1-u) + Tone(px[i+1])*u;
        float b = Tone(px[i+f.Width])*(1-u) + Tone(px[i+f.Width+1])*u;
        return a*(1-v)+b*v;
    }
}
