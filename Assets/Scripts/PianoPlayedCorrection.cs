using System;
using UnityEngine;

// The played key locates its two visible front corners. Move shared vertices with the
// same continuous deformation so the white notches still meet their black neighbours.
internal static class PianoPlayedCorrection
{
    internal static bool TryApply(PianoSegmenter.Result source, Vector3[] corners, int target,
        float lowOffsetPitch, float highOffsetPitch, out PianoSegmenter.Result result, out int lowNote, out int highNote)
    {
        result = null;
        lowNote = highNote = target;
        var key = Array.Find(source.Keys, k => k.Midi == target);
        int whites = Array.FindAll(source.Keys, k => !k.IsBlack).Length;
        if (key == null || whites == 0 || !Finite(lowOffsetPitch) || !Finite(highOffsetPitch)) return false;
        if (Mathf.Max(Mathf.Abs(lowOffsetPitch), Mathf.Abs(highOffsetPitch)) < .025f) return false;
        float pitch = 1f / whites;
        float left = key.Polygon[0].x, right = key.Polygon[1].x;
        float low = Mathf.Clamp(lowOffsetPitch, -.30f, .30f) * pitch;
        float high = Mathf.Clamp(highOffsetPitch, -.30f, .30f) * pitch;
        if (right + high - (left + low) < .68f * (right - left)) return false;
        float margin = .60f * pitch;
        float front = (key.Polygon[0].y + key.Polygon[1].y) * .5f;
        Vector2 Move(Vector2 point)
        {
            float x = point.x;
            float lateral = x < left ? low * Mathf.Clamp01(1f - (left - x) / margin)
                : x > right ? high * Mathf.Clamp01(1f - (x - right) / margin)
                : Mathf.Lerp(low, high, Mathf.InverseLerp(left, right, x));
            // A moving front lip provides no measurement of the far back edge.
            float weight = 1f - Mathf.InverseLerp(front, 1f, point.y);
            return new Vector2(x + lateral * weight, point.y);
        }

        var copy = PianoKeyFusion.CopyMap(source);
        foreach (var k in copy.Keys)
        {
            bool changed = false;
            for (int i = 0; i < k.Polygon.Length; ++i)
            {
                var p = Move(k.Polygon[i]);
                changed |= p != k.Polygon[i];
                k.Polygon[i] = p;
            }
            if (k.FrontBase != null)
                for (int i = 0; i < k.FrontBase.Length; ++i)
                {
                    var p = Move(k.FrontBase[i]);
                    changed |= p != k.FrontBase[i];
                    k.FrontBase[i] = p;
                }
            if (!changed) continue;
            k.Center = Move(k.Center);
            lowNote = Math.Min(lowNote, k.Midi);
            highNote = Math.Max(highNote, k.Midi);
        }
        if (!PianoKeySurface.CheckMap(copy, corners)) return false;
        result = copy;
        return true;
    }

    private static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
}
