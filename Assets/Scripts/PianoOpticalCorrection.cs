using System;
using System.Collections.Generic;
using UnityEngine;

// Signed observations refer to displayed contours in the fixed keyboard frame. Only
// the validator can establish independence. No camera exposure is retained here.
public static class PianoOpticalCorrection
{
    public enum Feature { FrontGap, RearGap, Lip, LeftEnd, RightEnd, BlackLow, BlackHigh, BlackNose }

    public readonly struct Measurement
    {
        public readonly Feature Kind;
        public readonly int Slot, IndependentViews;
        public readonly float Depth01, Metres;
        public readonly bool RequiresCorrection;

        // Slot is the white boundary index, except for Lip, where it is the white key index.
        // For lateral edges positive is toward higher pitches. For noses/lips it is toward the rear.
        public Measurement(Feature feature, int slot, float depth01, float metres, int independentViews, bool? requiresCorrection = null)
        {
            Kind = feature; Slot = slot; Depth01 = depth01; Metres = metres; IndependentViews = independentViews;
            RequiresCorrection = requiresCorrection ?? Mathf.Abs(metres) >= .001f;
        }
    }

    private struct Sample
    {
        public bool Known, Conflict;
        public float Metres, Depth;
    }

    // Each family has a different physical meaning. A black shaft can be misplaced while
    // both adjoining white seams are exact. Only span a missing region when a robust
    // affine trend is present on this same family across a large part of the instrument.
    private sealed class Field
    {
        private readonly Sample[] samples;
        private bool trend;
        private float slope, intercept;
        private int first, last;

        public Field(int count) { samples = new Sample[count + 1]; }
        public void Add(int slot, float metres, float depth)
        {
            ref var point = ref samples[slot];
            if (point.Conflict) return;
            if (point.Known && Mathf.Abs(point.Metres - metres) > .0015f)
            {
                point.Known = false; point.Conflict = true; return;
            }
            if (!point.Known) point = new Sample { Known = true, Metres = metres, Depth = depth };
        }
        public Sample Direct(int slot) => samples[slot];

        public void Fit()
        {
            int count = samples.Length - 1;
            var slots = new List<int>();
            for (int i = 0; i <= count; i++) if (samples[i].Known) slots.Add(i);
            if (slots.Count < Math.Max(6, Math.Min(12, count / 4))) return;
            var values = new List<float>();
            foreach (int i in slots) foreach (int j in slots)
                if (j - i >= Math.Max(2, count / 6)) values.Add((samples[j].Metres - samples[i].Metres) / (j - i));
            if (values.Count == 0) return;
            slope = Median(values);
            values.Clear();
            foreach (int i in slots) values.Add(samples[i].Metres - slope * i);
            intercept = Median(values);
            int inliers = 0, regions = 0;
            first = count; last = 0;
            foreach (int i in slots)
            {
                if (Mathf.Abs(samples[i].Metres - (intercept + i * slope)) > .00135f) continue;
                first = Math.Min(first, i); last = Math.Max(last, i); inliers++;
                regions |= 1 << Math.Min(3, 4 * i / count);
            }
            // Require agreement in both end quarters and at least one interior quarter.
            trend = inliers >= 6 && inliers >= .78f * slots.Count && (regions & 9) == 9 && (regions & 6) != 0;
        }
        private static float Median(List<float> values)
        {
            values.Sort(); return (values[(values.Count - 1) / 2] + values[values.Count / 2]) * .5f;
        }
        public bool Read(int slot, float defaultDepth, out float metres, out float depth)
        {
            var p = samples[slot]; depth = p.Known ? p.Depth : defaultDepth; metres = 0;
            if (p.Conflict) return false;
            if (p.Known) metres = p.Metres;
            else if (trend && slot >= first && slot <= last) metres = intercept + slope * slot;
            else
            {
                // A curved rail can depart from the global affine model. Bridge at most
                // two missing slots with nearby agreeing measurements of this contour.
                int lo = slot - 1, hi = slot + 1;
                while (lo >= 0 && slot - lo <= 2 && !samples[lo].Known && !samples[lo].Conflict) lo--;
                while (hi < samples.Length && hi - slot <= 2 && !samples[hi].Known && !samples[hi].Conflict) hi++;
                if (lo < 0 || hi >= samples.Length || hi - lo > 3 || !samples[lo].Known || !samples[hi].Known ||
                    Mathf.Abs(samples[lo].Metres - samples[hi].Metres) > .0013f) return false;
                float t = (float)(slot - lo) / (hi - lo);
                metres = Mathf.Lerp(samples[lo].Metres, samples[hi].Metres, t);
                depth = Mathf.Lerp(samples[lo].Depth, samples[hi].Depth, t);
            }
            if (Mathf.Abs(metres) < .00065f) metres = 0;
            return true;
        }
    }

    public static bool TryApply(PianoSweep.Placement placement, PianoSegmenter.Result source,
        IReadOnlyList<Measurement> measurements, out PianoSegmenter.Result corrected, out int lowMidi, out int highMidi)
    {
        corrected = null; lowMidi = highMidi = -1;
        if (placement?.Corners == null || placement.Corners.Length != 4 || source?.Keys == null || measurements == null || measurements.Count == 0) return false;
        int count = placement.WhiteCount;
        if (count < 2 || count > 75) return false;
        Vector3 across = placement.Corners[1] - placement.Corners[0], away = placement.Corners[3] - placement.Corners[0];
        float width = across.magnitude, skew = Vector3.Dot(away, across.normalized);
        float depth = Vector3.ProjectOnPlane(away, across.normalized).magnitude, pitch = width / count;
        if (!(pitch > .009f && pitch < .045f && depth > .05f && depth < .35f)) return false;
        var whites = new int[count]; var blacks = new int[count + 1];
        for (int s = 0; s <= count; s++) blacks[s] = -1;
        int w = 0;
        for (int k = 0; k < source.Keys.Length; k++)
        {
            var key = source.Keys[k];
            if (key?.Polygon == null || key.Polygon.Length < 4) return false;
            if (key.IsBlack)
            {
                if (w == 0 || w >= count || blacks[w] >= 0 || key.Polygon.Length != 4) return false;
                blacks[w] = k;
            }
            else { if (w == count) return false; whites[w++] = k; }
        }
        if (w != count) return false;
        for (int i = 0; i < count; i++)
            if (source.Keys[whites[i]].Polygon.Length != 4 + (blacks[i] >= 0 ? 2 : 0) + (blacks[i + 1] >= 0 ? 2 : 0)) return false;

        var fields = new Field[(int)Feature.BlackNose + 1];
        for (int i = 0; i < fields.Length; i++) fields[i] = new Field(count);
        foreach (var m in measurements)
        {
            if ((uint)m.Kind >= fields.Length || m.Slot < 0 || m.Slot > count || m.IndependentViews < 2 ||
                !(m.Depth01 >= -.12f && m.Depth01 <= 1.12f)) continue;
            if ((m.Kind == Feature.Lip && m.Slot == count) || (m.Kind >= Feature.BlackLow && blacks[m.Slot] < 0) ||
                (m.Kind == Feature.LeftEnd && m.Slot != 0) || (m.Kind == Feature.RightEnd && m.Slot != count)) continue;
            bool lengthwise = m.Kind == Feature.Lip || m.Kind == Feature.BlackNose;
            float limit = lengthwise ? Mathf.Min(.015f, .65f * pitch) : Mathf.Min(.0105f, .45f * pitch);
            if (!(Mathf.Abs(m.Metres) <= limit)) continue;
            fields[(int)m.Kind].Add(m.Slot, m.RequiresCorrection ? m.Metres : 0, m.Depth01);
        }
        foreach (var field in fields) field.Fit();
        var dxFront = new float[count + 1]; var dxRear = new float[count + 1];
        var lip = new float[count + 1];
        for (int s = 0; s <= count; s++)
        {
            bool front = fields[(int)Feature.FrontGap].Read(s, .14f, out float df, out float yf);
            bool rear = fields[(int)Feature.RearGap].Read(s, .68f, out float dr, out float yr);
            bool end = fields[(int)(s == 0 ? Feature.LeftEnd : Feature.RightEnd)].Read(s, .5f, out float de, out _);
            if (end && (s == 0 || s == count)) { dxFront[s] = dxRear[s] = de; }
            else if (front || rear)
            {
                if (!front) { df = 0; yf = 0; }
                if (!rear) { dr = 0; yr = 1; }
                if (yr - yf >= .24f)
                {
                    float slope = (dr - df) / (yr - yf);
                    dxFront[s] = df - yf * slope; dxRear[s] = dr + (1 - yr) * slope;
                }
            }
            float left = 0, right = 0;
            bool lo = s > 0 && fields[(int)Feature.Lip].Read(s - 1, 0, out left, out _);
            bool hi = s < count && fields[(int)Feature.Lip].Read(s, 0, out right, out _);
            if (lo || hi) lip[s] = lo && hi ? (left + right) * .5f : lo ? left : right;
        }
        float maxX = Mathf.Min(.006f, .25f * pitch);
        float PhysicalX(Vector2 p) => p.x * width + p.y * skew;
        Vector2 Move(Vector2 p, float dx, float dz, float gain)
        {
            float dy = gain * Mathf.Clamp(dz, -.008f, .008f) / depth;
            return new Vector2(p.x + (gain * Mathf.Clamp(dx, -maxX, maxX) - dy * skew) / width, p.y + dy);
        }
        float Gap(int s, float y) => Mathf.Lerp(dxFront[s], dxRear[s], Mathf.Clamp01(y));
        float Black(Feature kind, int s) => fields[(int)kind].Read(s, .6f, out var m, out _) ? m : 0;

        // Use identical updates for shared white seams, black footprints and their white notches.
        // If a large simultaneous change would invalidate a narrow key, retry a smaller metric step.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            float gain = .85f / (1 << attempt);
            var copy = PianoKeyFusion.CopyMap(source);
            for (int s = 0; s <= count; s++)
            {
                var lower = s > 0 ? copy.Keys[whites[s - 1]].Polygon : null;
                var upper = s < count ? copy.Keys[whites[s]].Polygon : null;
                if (lower != null) lower[1] = Move(lower[1], Gap(s, lower[1].y), lip[s], gain);
                if (upper != null) upper[0] = Move(upper[0], Gap(s, upper[0].y), lip[s], gain);
                if (blacks[s] < 0)
                {
                    if (lower != null) lower[2] = Move(lower[2], Gap(s, lower[2].y), 0, gain);
                    if (upper != null) upper[upper.Length - 1] = Move(upper[upper.Length - 1], Gap(s, upper[upper.Length - 1].y), 0, gain);
                    continue;
                }
                var key = copy.Keys[blacks[s]];
                float low = Black(Feature.BlackLow, s), high = Black(Feature.BlackHigh, s), nose = Black(Feature.BlackNose, s);
                for (int j = 0; j < 4; j++)
                    key.Polygon[j] = Move(key.Polygon[j], j == 0 || j == 3 ? low : high, j < 2 ? nose : 0, gain);
                if (key.FrontBase?.Length == 2)
                {
                    key.FrontBase[0] = Move(key.FrontBase[0], low, nose, gain);
                    key.FrontBase[1] = Move(key.FrontBase[1], high, nose, gain);
                }
                lower[3] = Move(lower[3], low, nose, gain);
                lower[4] = Move(lower[4], low, 0, gain);
                upper[upper.Length - 2] = Move(upper[upper.Length - 2], high, nose, gain);
                upper[upper.Length - 3] = Move(upper[upper.Length - 3], high, 0, gain);
                Vector2 a = lower[3], b = upper[upper.Length - 2];
                Vector2 cut = lower[2];
                if (low != 0 || high != 0 || nose != 0 || Gap(s, cut.y) != 0)
                {
                    float span = PhysicalX(b) - PhysicalX(a);
                    if (span > .002f)
                    {
                        float x = PhysicalX(cut) + gain * Mathf.Clamp(Gap(s, cut.y), -maxX, maxX);
                        cut = Vector2.Lerp(a, b, Mathf.Clamp((x - PhysicalX(a)) / span, .035f, .965f));
                        lower[2] = upper[upper.Length - 1] = cut;
                    }
                }
            }
            int first = 128, last = -1; bool safe = true;
            for (int i = 0; i < copy.Keys.Length; i++)
            {
                var k = copy.Keys[i]; var prior = source.Keys[i]; var p = k.Polygon;
                float narrow = (PhysicalX(p[1]) - PhysicalX(p[0])) / (PhysicalX(prior.Polygon[1]) - PhysicalX(prior.Polygon[0]));
                if (!(narrow >= .65f && narrow <= 1.38f)) { safe = false; break; }
                bool changed = false;
                for (int j = 0; j < p.Length; j++) changed |= p[j] != prior.Polygon[j];
                if (!changed) continue;
                var frontShift = (p[0] + p[1] - prior.Polygon[0] - prior.Polygon[1]) * .5f;
                k.Center = k.IsBlack ? (p[0] + p[1] + p[2] + p[3]) * .25f : prior.Center + frontShift * .83f;
                first = Math.Min(first, k.Midi); last = Math.Max(last, k.Midi);
            }
            if (!safe) continue;
            if (last < first) return false;
            for (int s = 1; s < count && safe; s++)
            {
                if (blacks[s] < 0) continue;
                var k = copy.Keys[blacks[s]];
                var lower = copy.Keys[whites[s - 1]].Polygon;
                var upper = copy.Keys[whites[s]].Polygon;
                // Keep both the top and the shared white-height notch inside their
                // adjacent whites. Independently valid meshes alone can still overlap.
                if (PhysicalX(k.Polygon[1]) - PhysicalX(k.Polygon[0]) < .20f * pitch ||
                    PhysicalX(k.Polygon[2]) - PhysicalX(k.Polygon[3]) < .20f * pitch ||
                    PhysicalX(upper[upper.Length - 2]) - PhysicalX(lower[3]) < .20f * pitch ||
                    PhysicalX(lower[3]) <= PhysicalX(lower[0]) + .12f * pitch ||
                    PhysicalX(upper[upper.Length - 2]) >= PhysicalX(upper[1]) - .12f * pitch ||
                    (lower[2] - upper[upper.Length - 1]).sqrMagnitude > 1e-8f) safe = false;
                if (blacks[s - 1] >= 0)
                {
                    var prior = copy.Keys[blacks[s - 1]].Polygon;
                    if (PhysicalX(k.Polygon[0]) - PhysicalX(prior[1]) < .10f * pitch ||
                        PhysicalX(k.Polygon[3]) - PhysicalX(prior[2]) < .10f * pitch) safe = false;
                }
            }
            if (!safe) continue;
            if (!PianoKeySurface.CheckMap(copy, placement.Corners)) continue;
            if (!Improves(source, copy, whites, blacks, fields, width, skew, depth)) continue;
            corrected = copy; lowMidi = first; highMidi = last; return true;
        }
        return false;
    }

    // Compare the signed change actually realized by the shared polygons against the
    // observations. In particular, opposing white lips cannot both move a common vertex.
    private static bool Improves(PianoSegmenter.Result source, PianoSegmenter.Result result, int[] whites, int[] blacks,
        Field[] fields, float width, float skew, float depth)
    {
        float ResidualCoordinate(PianoSegmenter.Result map, Feature kind, int slot, float y)
        {
            Vector2[] p;
            if (kind == Feature.Lip || kind == Feature.BlackNose)
            {
                p = map.Keys[kind == Feature.Lip ? whites[slot] : blacks[slot]].Polygon;
                return (p[0].y + p[1].y) * .5f * depth;
            }
            Vector2 a, b;
            if (kind == Feature.BlackLow || kind == Feature.BlackHigh)
            {
                p = map.Keys[blacks[slot]].Polygon;
                bool low = kind == Feature.BlackLow; a = p[low ? 0 : 1]; b = p[low ? 3 : 2];
            }
            else if (slot > 0)
            {
                p = map.Keys[whites[slot - 1]].Polygon; a = p[1]; b = p[2];
            }
            else { p = map.Keys[whites[0]].Polygon; a = p[0]; b = p[p.Length - 1]; }
            float t = Mathf.InverseLerp(a.y, b.y, y);
            return Mathf.Lerp(a.x * width + a.y * skew, b.x * width + b.y * skew, t);
        }
        float before = 0, after = 0; int useful = 0;
        for (int k = 0; k < fields.Length; k++) for (int s = 0; s <= whites.Length; s++)
        {
            var point = fields[k].Direct(s);
            if (!point.Known) continue;
            float change = ResidualCoordinate(result, (Feature)k, s, point.Depth) - ResidualCoordinate(source, (Feature)k, s, point.Depth);
            if (Mathf.Abs(point.Metres) < .00075f && Mathf.Abs(change) > .0014f) return false;
            if (Mathf.Abs(point.Metres) >= .001f && point.Metres * change < 0 && Mathf.Abs(change) > .0008f) return false;
            if (Mathf.Abs(change) > .00045f && Mathf.Abs(point.Metres) > .00095f) useful++;
            before += Mathf.Abs(point.Metres); after += Mathf.Abs(point.Metres - change);
        }
        return useful > 0 && after < before * .91f && before - after > .0006f;
    }
}
