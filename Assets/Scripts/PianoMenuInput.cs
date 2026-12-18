using System;
using System.Collections.Generic;

// A menu stroke ends when all keys are lifted. This lets the first note of
// a triad and a slightly rolled chord use the same buttons as single notes.
internal sealed class PianoMenuInput
{
    private readonly HashSet<int> held = new HashSet<int>(), stroke = new HashSet<int>();
    private DateTime chordSince;
    private DateTime singleSince;
    private int singleNote = -1;
    private bool waitForLift;

    internal void ScreenChanged()
    {
        stroke.Clear();
        chordSince = default;
        singleNote = -1;
        waitForLift = held.Count > 0;
    }

    internal void Reset() { held.Clear(); ScreenChanged(); }
    internal bool WantsMenu(DateTime now) => chordSince != default && (now-chordSince).TotalSeconds >= .7;

    internal int HeldSelection(DateTime now) =>
        singleNote >= 0 && (now - singleSince).TotalSeconds >= 1 ? singleNote : -1;

    internal void Key(int note, bool down, DateTime time, bool menuOpen, Action<ISet<int>> choose,
        Action<int> selectOnHold = null)
    {
        if (down ? !held.Add(note) : !held.Remove(note)) return;
        if (down)
        {
            singleNote = !waitForLift && !menuOpen && selectOnHold != null && held.Count == 1 ? note : -1;
            singleSince = time;
        }
        else
        {
            bool selected = !menuOpen && held.Count == 0 && HeldSelection(time) == note;
            singleNote = -1;
            if (selected) selectOnHold?.Invoke(note);
        }
        if (menuOpen && down && !waitForLift) stroke.Add(note);
        chordSince = !menuOpen && !waitForLift && held.Count == 3 && held.Contains(60) && held.Contains(61) && held.Contains(62)
            ? time : default;
        if (held.Count != 0) return;
        waitForLift = false;
        if (menuOpen && stroke.Count > 0) choose(stroke);
        stroke.Clear();
    }
}
