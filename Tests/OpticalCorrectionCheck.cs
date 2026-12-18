using System;
using System.Collections.Generic;
using UnityEngine;
using Feature = PianoOpticalCorrection.Feature;
using Measurement = PianoOpticalCorrection.Measurement;

class OpticalCorrectionCheck
{
    const int Count = 52;
    const float Width = 1.222f, Depth = .145f, Skew = .004f;
    static readonly Vector3[] Corners = {Vector3.zero, Vector3.right * Width, new Vector3(Width + Skew, 0, Depth), new Vector3(Skew, 0, Depth)};
    static readonly PianoSweep.Placement Board = new PianoSweep.Placement { WhiteCount = Count, Lowest = 21, Corners = Corners };
    static void Require(bool b, string msg) { if (!b) throw new Exception(msg); }
    static float Across(Vector2 p) => p.x * Width + p.y * Skew;
    static float Front(int s) => .0038f - .0032f * s / Count;
    static float Rear(int s) => .0030f - .0018f * s / Count;
    static float Lip(int s) => -.0049f + .0010f * s / Count;
    static float Low(int s) => -.0032f + .0015f * s / Count;
    static float High(int s) => .0019f - .0013f * s / Count;
    static float Nose(int s) => .0040f - .0025f * s / Count;
    static int[] Slots(PianoSegmenter.Result map)
    {
        var black = new int[Count + 1]; int white = 0;
        Array.Fill(black, -1);
        for (int i = 0; i < map.Keys.Length; i++) { if (map.Keys[i].IsBlack) black[white] = i; else white++; }
        return black;
    }
    static void Main()
    {
        var source = PianoSegmenter.Layout(Count, 21);
        var black = Slots(source);
        var data = new List<Measurement>();
        for (int s = 1; s < Count; s++)
        {
            if (s % 3 != 2) data.Add(new Measurement(Feature.FrontGap, s, .13f, Mathf.Lerp(Front(s), Rear(s), .13f), 2));
            if (black[s] < 0) data.Add(new Measurement(Feature.RearGap, s, .72f, Mathf.Lerp(Front(s), Rear(s), .72f), 2));
            if (s % 3 != 1) data.Add(new Measurement(Feature.Lip, s, 0f, Lip(s), 3));
            if (black[s] >= 0 && s % 4 != 2)
            {
                data.Add(new Measurement(Feature.BlackLow, s, .67f, Low(s), 2));
                data.Add(new Measurement(Feature.BlackHigh, s, .67f, High(s), 2));
                data.Add(new Measurement(Feature.BlackNose, s, .39f, Nose(s), 3));
            }
        }
        Require(PianoOpticalCorrection.TryApply(Board, source, data, out var map, out _, out _), "Distributed contour evidence was refused");
        var oldWhite = Array.FindAll(source.Keys, k => !k.IsBlack); var newWhite = Array.FindAll(map.Keys, k => !k.IsBlack);
        int n = 0; double initial = 0, corrected = 0; int held = 0; double heldBefore = 0, heldAfter = 0;
        void Score(float truth, float delta, bool unseen)
        {
            initial += truth * truth; corrected += (delta - truth) * (delta - truth); n++;
            if (unseen) { held++; heldBefore += truth * truth; heldAfter += (delta - truth) * (delta - truth); }
        }
        for (int s = 3; s < Count - 3; s++)
        {
            Score(Front(s), Across(newWhite[s].Polygon[0]) - Across(oldWhite[s].Polygon[0]), s % 3 == 2);
            Score(Lip(s), (newWhite[s].Polygon[0].y - oldWhite[s].Polygon[0].y) * Depth, s % 3 == 1);
            Require(newWhite[s - 1].Polygon[1] == newWhite[s].Polygon[0], "White seam crack");
            if (black[s] < 0) continue;
            var oldKey = source.Keys[black[s]]; var newKey = map.Keys[black[s]];
            Score(Low(s), Across(newKey.Polygon[0]) - Across(oldKey.Polygon[0]), s % 4 == 2);
            Score(High(s), Across(newKey.Polygon[2]) - Across(oldKey.Polygon[2]), s % 4 == 2);
            Score(Nose(s), (newKey.Polygon[0].y - oldKey.Polygon[0].y) * Depth, s % 4 == 2);
            Require(newKey.Polygon[0] == newWhite[s - 1].Polygon[3] && newKey.Polygon[1] == newWhite[s].Polygon[newWhite[s].Polygon.Length - 2], "Notch detached from black footprint");
        }
        Console.WriteLine($"Distributed plant: {n} coordinates, RMS {1000 * Math.Sqrt(initial/n):F2} → {1000 * Math.Sqrt(corrected/n):F2} mm. {held} held-out coordinates: {1000*Math.Sqrt(heldBefore/held):F2} → {1000*Math.Sqrt(heldAfter/held):F2} mm.");
        Require(held > 25 && corrected < .12 * initial && heldAfter < .17 * heldBefore, "Failed to recover independent shape");
        Require(PianoKeySurface.CheckMap(map, Corners), "Published map cannot render");
        Require(source.Keys[0].Polygon[0] == Vector2.zero, "Source map changed");

        int slot = Array.FindIndex(black, 15, v => v >= 0); var only = new List<Measurement> { new Measurement(Feature.BlackLow, slot, .62f, .004f, 2) };
        Require(PianoOpticalCorrection.TryApply(Board, source, only, out var local, out int lowMidi, out int highMidi), "Local black edge ignored");
        int note = source.Keys[black[slot]].Midi;
        Require(lowMidi >= note - 1 && highMidi <= note + 1, "One edge dragged unrelated keys");
        Require(local.Keys[black[slot]].Polygon[1] == source.Keys[black[slot]].Polygon[1], "Clean opposite black side moved");
        only.Add(new Measurement(Feature.BlackLow, slot, .62f, -.003f, 3));
        Require(!PianoOpticalCorrection.TryApply(Board, source, only, out _, out _, out _), "Conflicting reports moved a contour");
        only.Clear(); only.Add(new Measurement(Feature.Lip, 19, 0, .003f, 1));
        only.Add(new Measurement(Feature.BlackLow, slot, .60f, .0235f, 3));
        only.Add(new Measurement(Feature.FrontGap, 14, .1f, float.NaN, 3));
        only.Add(new Measurement(Feature.RearGap, 18, .68f, .00015f, 2));
        only.Add(new Measurement(Feature.Lip, 22, 0, .0018f, 3, false));
        Require(!PianoOpticalCorrection.TryApply(Board, source, only, out _, out _, out _), "Repeated pose, wrong key or tiny/invalid evidence moved geometry");
        only.Clear(); only.Add(new Measurement(Feature.Lip, 19, 0, -.004f, 2));
        Require(PianoOpticalCorrection.TryApply(Board, source, only, out local, out _, out _), "Local lip missing");
        var localWhite = Array.FindAll(local.Keys, k => !k.IsBlack);
        for (int i = 0; i < Count; i++)
        {
            bool nearby = Math.Abs(i - 19) <= 1;
            for (int j = 0; j < localWhite[i].Polygon.Length; j++)
                if (!nearby || j >= 2) Require(localWhite[i].Polygon[j] == oldWhite[i].Polygon[j], "Lip depth propagated to an unmeasured rail");
        }
        only.Clear();
        for (int i = 0; i < Count; i += 4)
            only.Add(new Measurement(Feature.Lip, i, 0, (i % 8 == 0 ? 1 : -1) * .004f, 2));
        Require(PianoOpticalCorrection.TryApply(Board, source, only, out local, out _, out _), "Contradictory global shape should retain clear local corrections");
        localWhite = Array.FindAll(local.Keys, k => !k.IsBlack);
        for (int i = 2; i < Count - 1; i += 4)
            Require(localWhite[i].Polygon[0] == oldWhite[i].Polygon[0] && localWhite[i].Polygon[1] == oldWhite[i].Polygon[1],
                "Contradictory local offsets manufactured a board-wide trend");
        Console.WriteLine("Sparse local shapes, shared notches, independent evidence, metric bounds, clean surfaces and exact unchanged distant keys passed.");
    }
}
