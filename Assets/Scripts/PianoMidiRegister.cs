using System;
using UnityEngine;

// Compare physical note-ons with fingertip downstrokes in the same headset clock.
public sealed class PianoMidiRegister
{
    private const float BeforeNote = .15f, AfterNote = .09f, ChordInterval = .08f;

    private struct Finger
    {
        public bool Valid;
        public int Note;
        public float PreviousHeight, PeakHeight, LastTime;
    }

    private readonly Finger[] fingers = new Finger[10];
    private readonly float[] strikeTimes = new float[128];
    private int pendingNote = -1, previousNote = -1, votedShift;
    private float noteTime = float.NegativeInfinity, ignoreStrikesThrough = float.NegativeInfinity;
    public bool Confirmed { get; private set; }

    public PianoMidiRegister()
    {
        for (int i = 0; i < strikeTimes.Length; i++) strikeTimes[i] = float.NegativeInfinity;
    }

    public void NoteOn(int note) => NoteOn(note, Time.unscaledTime);

    internal void NoteOn(int note, float now)
    {
        if (Confirmed || note < 0 || note >= strikeTimes.Length) return;
        bool chord = now - noteTime < ChordInterval;
        noteTime = now;
        pendingNote = chord ? -1 : note;
        // A late optical sample from a chord must not be reused for the next note.
        if (chord) ignoreStrikesThrough = now + AfterNote;
    }

    public void Update(QuestPianoRig rig, PianoOverlay overlay)
    {
        if (Confirmed) return;
        float now = Time.unscaledTime;
        for (int i = 0; i < fingers.Length; i++)
        {
            int key = -1;
            float height = 0;
            if (rig.TryGetFingertip(i, out Vector3 tip) && !overlay.FingerKey(tip, out key, out height))
                key = -1;
            Sample(i, key, height, now);
        }
        if (pendingNote >= 0 && now - noteTime >= AfterNote) Resolve(now, overlay.TryShiftRegister);

    }

    internal void Sample(int fingerIndex, int key, float height, float now)
    {
        ref Finger finger = ref fingers[fingerIndex];
        if (key < 0 || key >= strikeTimes.Length || float.IsNaN(height) || float.IsInfinity(height))
        {
            finger.Valid = false;
            return;
        }
        float dt = now - finger.LastTime;
        if (!finger.Valid || key != finger.Note || dt > .12f || dt <= 0)
        {
            finger = new Finger { Valid = true, Note = key, PreviousHeight = height, PeakHeight = height, LastTime = now };
            return;
        }
        finger.PeakHeight = Mathf.Max(height, finger.PeakHeight - .018f*dt);
        if (height < .012f && height < finger.PeakHeight-.005f && finger.PreviousHeight-height > .008f*dt)
        {
            // Keep the physical strike after a hand moves off this key or tracking drops.
            strikeTimes[key] = now;
            finger.PeakHeight = height;
        }
        finger.PreviousHeight = height;
        finger.LastTime = now;
    }

    internal bool Resolve(float now, Func<int,bool> apply)
    {
        if (Confirmed || pendingNote < 0 || now-noteTime < AfterNote) return false;
        int played = pendingNote;
        pendingNote = -1;
        if (now-noteTime > .24f) return false;
        int touched = -1;
        for (int key = played % 12; key < strikeTimes.Length; key += 12)
        {
            float time = strikeTimes[key];
            if (time <= ignoreStrikesThrough || time < noteTime-BeforeNote || time > noteTime+AfterNote) continue;
            if (touched >= 0) return false;
            touched = key;
        }
        if (touched < 0) return false;
        strikeTimes[touched] = float.NegativeInfinity;
        int shift = played - touched;
        if (Mathf.Abs(shift) > 36) return false;
        if (previousNote >= 0 && previousNote != played && votedShift == shift) Confirmed = apply(shift);
        previousNote = played;
        votedShift = shift;
        return Confirmed;
    }
}
