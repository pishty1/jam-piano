using System;

// Owned by the main thread. A MIDI acknowledgement remains available even when the
// camera cannot deliver an image. Only the optical study can approve a map change.
internal sealed class PianoPlayedNotePrompt
{
    private const int RetryLimit = 3;
    private const double OpticalGraceSeconds = 1.25;
    private int target = -1, lastCanonical = -1;
    private DateTime thirdRelease, fourthRelease;
    public int Completed { get; private set; }
    public int LastHeard { get; private set; } = -1;
    public bool Held { get; private set; }
    public bool Released { get; private set; }

    public void Reset(int note)
    {
        target = note;
        Completed = 0;
        lastCanonical = LastHeard = -1;
        Held = Released = false;
        thirdRelease = fourthRelease = default;
    }

    public void CancelHold() { Held = false; }

    public void Receive(int canonical, int physical, DateTime utc, bool down)
    {
        if (target < 0) return;
        if (down)
        {
            lastCanonical = canonical;
            LastHeard = physical;
            Released = false;
            if (canonical == target) Held = true;
            return;
        }
        if (lastCanonical == canonical) Released = true;
        if (canonical != target || !Held) return;
        Held = false;
        ++Completed;
        // Keep the deadline from the qualifying release. Further tapping must not
        // postpone the outcome while the camera is unable to see a usable edge.
        if (Completed == RetryLimit) thirdRelease = utc;
        if (Completed == RetryLimit + 1) fourthRelease = utc;
    }

    public bool ShouldDefer(DateTime now, bool hasOneOpticalPress)
    {
        var release = hasOneOpticalPress ? fourthRelease : thirdRelease;
        return release != default && (now - release).TotalSeconds >= OpticalGraceSeconds;
    }
}
