using System;

internal static class PianoAcousticHands
{
    // Allow for physical key travel and uncertainty in the tracked finger pad.
    private const float BelowKey = .015f;
    private const float AboveKey = .018f;

    internal static void Fill(QuestPianoRig rig, PianoOverlay overlay, bool[] hints)
    {
        Array.Clear(hints, 0, hints.Length);
        if (!rig || overlay == null || !overlay.HasTrackedSurface) return;

        for (int finger = 0; finger < 10; finger++)
        {
            if (!rig.TryGetFingertip(finger, out var tip)) continue;
            var pad = rig.EstimateFingerPad(finger, tip);
            if (overlay.FingerKey(pad, out int note, out float height) &&
                height >= -BelowKey && height <= AboveKey && (uint)note < hints.Length)
                hints[note] = true;
        }
    }
}
