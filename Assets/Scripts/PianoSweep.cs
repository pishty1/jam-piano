using System;
using System.Collections.Generic;
using UnityEngine;

// A sweep stores landmark coordinates and lens poses. No camera images are retained here.
public sealed class PianoSweep
{
    public sealed class Placement
    {
        public Vector3[] Corners;
        public int WhiteCount, Lowest;
        public bool FromSweep;
    }

    private sealed class View
    {
        public PianoCameraView Camera;
        public KeyNetLayout.Result Fit;
        public double Time;
    }

    private sealed class End
    {
        public Vector3 Front, Back;
        public int Votes;
        public double Time;
        public readonly List<EndSample> Samples = new List<EndSample>();
    }

    private struct EndSample
    {
        public Vector3 Front, Back;
        public double Time;
    }

    private readonly List<View> views = new List<View>();
    private readonly End left = new End(), right = new End();
    private Placement previous;
    private double previousTime;
    private double lastWhole = double.NegativeInfinity;
    internal const string LookLeft="Slowly turn left until you see the lowest key.";
    internal const string LookRight="Slowly turn right until you see the highest key.";
    internal const string FindMiddle="Look at middle C. Include its front tip and back edge.";
    internal bool LookingAtMiddle(PianoCameraView camera,double time)
    {
        if (!Recent(left,time) || !Recent(right,time)) return false;
        Vector3 middle=Vector3.Lerp((left.Front+left.Back)*.5f,(right.Front+right.Back)*.5f,.46f);
        return Vector3.Dot(camera.Forward,(middle-camera.Origin).normalized)>.97f;
    }
    private static bool Recent(End end,double time)=>end.Votes>=2 && time-end.Time<20;
    public string Guidance { get; private set; } = LookLeft;

    // White counts, lowest MIDI note at standard octave settings.
    private static readonly int[,] Formats = { {15,48}, {22,48}, {29,36}, {36,36}, {45,28}, {52,21} };

    public Placement Observe(PianoCameraView camera, KeyNetLayout.Result fit, double time)
    {
        while (views.Count != 0 && (views.Count >= 64 || time - views[0].Time > 25))
            views.RemoveAt(0);
        if (fit == null || fit.Presence < .60f)
        { Guidance="Look down until the keys fill your view."; return null; }
        var current = new View { Camera = camera, Fit = fit, Time = time };
        if (WholeObservation(fit)) lastWhole=time;
        Placement candidate = FitWhole(current);
        bool sawLeft = UpdateEnd(0, 3, current, left);
        bool sawRight = UpdateEnd(1, 2, current, right);
        views.Add(current);
        if (candidate == null && time-lastWhole > 2 && Recent(left,time) && Recent(right,time))
            candidate = FitSweep(sawLeft || sawRight);
        if (candidate == null)
        {
            Guidance = Recent(left,time) && !Recent(right,time) ? LookRight
                : Recent(right,time) && !Recent(left,time) ? LookLeft
                : Recent(left,time) && Recent(right,time) ? FindMiddle
                : LookLeft;
            return null;
        }
        // A second camera observation must produce the same board in the same place.
        bool stable = previous != null && time-previousTime < 3 &&
            previous.WhiteCount == candidate.WhiteCount && previous.Lowest == candidate.Lowest;
        float pitch = Vector3.Distance(candidate.Corners[0], candidate.Corners[1]) / candidate.WhiteCount;
        for (int i = 0; stable && i < 4; ++i)
            stable = Vector3.Distance(previous.Corners[i], candidate.Corners[i]) < pitch * .42f;
        if (stable)
            for (int i=0; i<4; i++) candidate.Corners[i] = (previous.Corners[i] + candidate.Corners[i]) * .5f;
        previous = candidate;
        previousTime = time;
        Guidance = "Checking alignment across camera views.";
        return stable ? candidate : null;
    }

    private static bool WholeObservation(KeyNetLayout.Result fit) =>
        fit.Fresh && fit.Whole && fit.LowestMidi >= 0 && fit.Confidence >= .45f &&
        PianoWorldFit.CorroboratesCorners(fit.Corners,fit.PeakCorners,fit.WhiteKeys);

    private Placement FitWhole(View current)
    {
        var f = current.Fit;
        if (!WholeObservation(f)) return null;
        int lowest = f.LowestMidi;
        for (int i = views.Count - 1; i >= 0; --i)
        {
            View other = views[i];
            if (current.Time-other.Time > 3) break;
            var g = other.Fit;
            if (g.WhiteKeys != f.WhiteKeys || g.LowestMidi != lowest ||
                g.LowestPitchClass != f.LowestPitchClass || !WholeObservation(g)) continue;
            if (PianoWorldFit.TryFit(other.Camera, g.Corners, current.Camera, f.Corners, f.WhiteKeys,
                    out Vector3[] corners, out _))
                return new Placement { Corners = corners, WhiteCount = f.WhiteKeys, Lowest = lowest };
        }
        return null;
    }

    private static bool EndVisible(View view, int front, int back)
    {
        var corners = view.Fit.PeakCorners;
        if (corners == null || corners.Length != 4) return false;
        Vector3 a = corners[front], b = corners[back];
        if (Mathf.Min(a.z,b.z) < .32f || Mathf.Max(a.z,b.z) < .46f || Vector2.Distance(a, b) < 9) return false;
        int w = view.Camera.Width, h = view.Camera.Height;
        bool Interior(Vector2 p) => p.x > .025f*w && p.x < .975f*w && p.y > .025f*h && p.y < .975f*h;
        return Interior(a) && Interior(b);
    }

    private bool UpdateEnd(int front, int back, View current, End end)
    {
        if (!EndVisible(current, front, back)) return false;
        var now = current.Fit.PeakCorners;
        var pairs = new List<EndSample>();
        for (int i = views.Count - 1; i >= 0; --i)
        {
            var v = views[i];
            if (current.Time-v.Time > 4) break;
            if (!EndVisible(v, front, back)) continue;
            var then = v.Fit.PeakCorners;
            if (!PianoWorldFit.TryPoint(v.Camera, then[front], current.Camera, now[front], out Vector3 f) ||
                !PianoWorldFit.TryPoint(v.Camera, then[back], current.Camera, now[back], out Vector3 b)) continue;
            Vector3 depth = b - f;
            if (depth.magnitude < .060f || depth.magnitude > .25f || Mathf.Abs(depth.normalized.y) > .22f) continue;
            pairs.Add(new EndSample { Front = f, Back = b, Time = current.Time });
            if (pairs.Count >= 12) break;
        }
        if (pairs.Count == 0) return false;
        // One exposure casts one vote, regardless of how many older rays intersect it.
        // A single mistracked corner no longer deletes a consensus from earlier stereo pairs.
        var samples = end.Samples;
        while (samples.Count > 0 && (samples.Count >= 36 || current.Time-samples[0].Time > 20))
            samples.RemoveAt(0);
        var currentSample = MedianPair(pairs,current.Time);
        samples.Add(currentSample);
        int bestIndex = 0, bestCount = 0;
        float bestCost = float.PositiveInfinity;
        const float radius = .065f;
        for (int i=0; i<samples.Count; i++)
        {
            int count = 0; float cost = 0;
            foreach (var s in samples)
            {
                float d = PairDistance(s,samples[i]);
                if (d > radius) continue;
                count++; cost += d;
            }
            if (count > bestCount || (count == bestCount && cost < bestCost))
            { bestIndex=i; bestCount=count; bestCost=cost; }
        }
        var anchor = samples[bestIndex];
        var cluster = samples.FindAll(s => PairDistance(s,anchor) <= radius);
        var estimate = MedianPair(cluster,current.Time);
        end.Front=estimate.Front; end.Back=estimate.Back;
        end.Votes=cluster.Count;
        bool agrees=PairDistance(currentSample,anchor) <= radius;
        if (agrees) end.Time=current.Time;
        return agrees;
    }

    private static float PairDistance(EndSample a, EndSample b) =>
        Mathf.Max(Vector3.Distance(a.Front,b.Front),Vector3.Distance(a.Back,b.Back));

    private static EndSample MedianPair(List<EndSample> samples,double time)
    {
        var front = new Vector3(); var back = new Vector3();
        var values = new float[samples.Count];
        for (int axis=0; axis<3; axis++)
        {
            for (int i=0; i<samples.Count; i++) values[i]=samples[i].Front[axis];
            Array.Sort(values); front[axis]=(values[(values.Length-1)/2]+values[values.Length/2])*.5f;
            for (int i=0; i<samples.Count; i++) values[i]=samples[i].Back[axis];
            Array.Sort(values); back[axis]=(values[(values.Length-1)/2]+values[values.Length/2])*.5f;
        }
        return new EndSample { Front=front, Back=back, Time=time };
    }

    private struct OutsidePoint
    {
        public float X;
        public int ViewIndex;
        public bool Gap;
    }

    private Placement FitSweep(bool freshEnd)
    {
        var measured = new [] { left.Front, right.Front, right.Back, left.Back };
        Placement winner = null;
        float best = 0, runnerUp = 0;
        var gaps = new List<float>();
        var blackLeft = new List<float>();
        var blackRight = new List<float>();
        var outside = new List<OutsidePoint>();
        int freshGaps = 0, freshLow = 0, freshHigh = 0;
        // All candidate formats share one rectangle. Pool independent spatial evidence
        // from the most recent visit to each end and all intervening overlapping views.
        Vector3 across = (right.Front-left.Front), depth = Vector3.ProjectOnPlane(left.Back-left.Front, across.normalized);
        if (across.magnitude < .18f || depth.sqrMagnitude < .0025f) return null;
        var plane = new Plane(Vector3.Cross(depth, across).normalized, left.Front);
        for (int index = 0; index < views.Count; index++)
        {
            var v = views[index];
            if (index == views.Count-1)
            {
                freshGaps = gaps.Count; freshLow = blackLeft.Count; freshHigh = blackRight.Count;
            }
            Project(v.Camera, v.Fit.FrontGaps, -.12f, .17f, gaps, index, true);
            Project(v.Camera, v.Fit.BlackLow, .12f, .80f, blackLeft, index, false);
            Project(v.Camera, v.Fit.BlackHigh, .12f, .80f, blackRight, index, false);
        }
        if (gaps.Count < 8 || blackLeft.Count + blackRight.Count < 6) return null;
        var distribution = new int[512];
        foreach (float gap in gaps)
            distribution[Mathf.Clamp((int)(gap*distribution.Length),0,distribution.Length-1)]++;
        for (int i = 0; i < Formats.GetLength(0); ++i)
        {
            int count = Formats[i,0], note = Formats[i,1];
            if (!PianoWorldFit.TryRectangle(measured, count, out var corners)) continue;
            // Stereo corner disparity can be noisy by a key-width. The front seams
            // locate the repeating lattice to a fraction of a key; the black groups
            // choose its integer numbering. Both observed ends bound that adjustment.
            FitSpacing(distribution,count,out float spacing,out float phase);
            float score = 0, selected = 0;
            for (int shift = -2; shift <= 2; shift++)
            {
                float offset = phase + shift;
                float movement = Mathf.Abs(offset) + Mathf.Abs(spacing + offset - count);
                if (Mathf.Abs(offset) > 1.55f || Mathf.Abs(spacing + offset - count) > 1.55f) continue;
                if (HasContinuation(outside, count, spacing, offset)) continue;
                float quality = ScoreLayout(gaps, blackLeft, blackRight, count, note,
                    freshEnd, freshGaps, freshLow, freshHigh, spacing, offset) - movement*.014f;
                if (quality > score) { score=quality; selected=offset; }
            }
            if (score > best)
            {
                runnerUp = best;
                best = score;
                Vector3 along = corners[1] - corners[0];
                float first = -selected/spacing, last = (count-selected)/spacing - 1;
                corners[0] += along*first; corners[3] += along*first;
                corners[1] += along*last; corners[2] += along*last;
                winner = new Placement { Corners = corners, WhiteCount = count, Lowest = note, FromSweep = true };
            }
            else runnerUp = Mathf.Max(runnerUp, score);
        }
        return best > .62f && best-runnerUp > .065f ? winner : null;

        void Project(PianoCameraView camera, Vector2[] points, float minDepth, float maxDepth,
            List<float> list, int index, bool gap)
        {
            if (points == null) return;
            foreach (Vector2 point in points)
            {
                var ray = camera.RayAt(point);
                if (!plane.Raycast(ray, out float distance) || distance > 2.5f) continue;
                var delta = ray.GetPoint(distance) - left.Front;
                float y = Vector3.Dot(delta, depth) / depth.sqrMagnitude;
                float x = Vector3.Dot(delta, across) / across.sqrMagnitude;
                if (y <= minDepth || y >= maxDepth) continue;
                if (x >= 0 && x <= 1) list.Add(x);
                else outside.Add(new OutsidePoint { X = x, ViewIndex = index, Gap = gap });
            }
        }
    }

    // Estimate the number of seam periods across the measured rectangle and the
    // fractional position of the first seam. The circular mean wraps naturally at
    // either side of a key. A small histogram keeps this independent of view count.
    private static void FitSpacing(int[] distribution,int whites,out float spacing,out float phase)
    {
        spacing = whites; phase = 0;
        double strongest = 0;
        for (int step=-16; step<=16; step++)
        {
            float cycles = whites+step/8f;
            double angle = 2*Math.PI*cycles/distribution.Length;
            double dx=Math.Cos(angle), dy=Math.Sin(angle);
            double x=Math.Cos(angle*.5), y=Math.Sin(angle*.5), real=0, imag=0;
            foreach (int n in distribution)
            {
                real+=n*x; imag+=n*y;
                double next=x*dx-y*dy; y=x*dy+y*dx; x=next;
            }
            double strength=real*real+imag*imag;
            if (strength <= strongest) continue;
            strongest=strength;
            spacing=cycles;
            phase=(float)(-Math.Atan2(imag,real)/(2*Math.PI));
        }
    }

    // Two repeating white seams, or three separate black-key locations, beyond an
    // endpoint are evidence of a continuing keybed. Each location must recur in
    // two different exposures. One stray peak or one bad frame cannot veto a board.
    private static bool HasContinuation(List<OutsidePoint> points, int whites, float spacing, float offset)
    {
        const int slots = 8;
        var lastView = new int[4*slots];
        var votes = new int[4*slots];
        var confirmed = new int[4];
        foreach (var p in points)
        {
            float key = p.X*spacing + offset;
            float beyond = key < 0 ? -key : key-whites;
            int slot = Mathf.RoundToInt(beyond);
            if (slot < 1 || slot > slots || (p.Gap && Mathf.Abs(beyond-slot) > .27f)) continue;
            int group = (p.Gap ? 0 : 2) + (p.X < 0 ? 0 : 1);
            int bin = group*slots + slot-1;
            if (lastView[bin] == p.ViewIndex+1) continue;
            lastView[bin] = p.ViewIndex+1;
            if (++votes[bin] == 2 && ++confirmed[group] >= (p.Gap ? 2 : 3)) return true;
        }
        return false;
    }

    internal static float ScoreLayout(List<float> gaps, List<float> blackLeft, List<float> blackRight,
        int whites, int midi, bool freshEnd = true, int freshGaps = 0, int freshLow = 0, int freshHigh = 0,
        float spacing = 0, float offset = 0)
    {
        if (spacing <= 0) spacing=whites;
        var gapSlots = new List<float>();
        for (int i = 1; i < whites; ++i) gapSlots.Add(i);
        var lowSlots = new List<float>();
        var highSlots = new List<float>();
        for (int i = 0; i < whites-1; ++i)
        {
            int pc = midi % 12;
            if (pc == 4 || pc == 11) { ++midi; continue; }
            float leftOffset = pc == 2 ? -.25f : pc == 7 ? -.37f : pc == 9 ? -.34f : -.40f;
            lowSlots.Add(i+1+leftOffset); highSlots.Add(i+1+leftOffset+.58f);
            midi += 2;
        }
        float seamFit = Match(gaps, gapSlots, .27f, freshGaps, out int seams, out int newSeams);
        float leftFit = Match(blackLeft, lowSlots, .30f, freshLow, out int lows, out int newLows);
        float rightFit = Match(blackRight, highSlots, .30f, freshHigh, out int highs, out int newHighs);
        if (seams < Mathf.CeilToInt(whites * .38f) || Mathf.Max(lows,highs) < Mathf.Max(3,whites/7)) return 0;
        if (!freshEnd && newSeams < 4 && Mathf.Max(newLows,newHighs) < 3 &&
            !(newSeams >= 2 && newLows+newHighs >= 1)) return 0;
        return .50f*seamFit + .34f*(leftFit+rightFit)*.5f + .16f*Mathf.Min(1, (float)seams / (.7f*whites));

        float Match(List<float> observed, List<float> expected, float tolerance, int freshStart,
            out int covered, out int newCovered)
        {
            covered = 0;
            newCovered = 0;
            if (observed.Count == 0 || expected.Count == 0) return 0;
            var seen = new bool[expected.Count];
            var newSeen = new bool[expected.Count];
            float fit = 0;
            for (int point = 0; point < observed.Count; point++)
            {
                float x = observed[point]*spacing+offset;
                int index = expected.BinarySearch(x);
                if (index < 0)
                {
                    index = Mathf.Min(~index, expected.Count-1);
                    if (index > 0 && Mathf.Abs(expected[index-1]-x) < Mathf.Abs(expected[index]-x)) --index;
                }
                float error = Mathf.Abs(expected[index]-x);
                if (error > tolerance) continue;
                if (!seen[index]) { seen[index] = true; ++covered; }
                if (point >= freshStart && !newSeen[index]) { newSeen[index] = true; ++newCovered; }
                fit += 1 - .4f*error/tolerance;
            }
            return fit/observed.Count;
        }
    }
}
