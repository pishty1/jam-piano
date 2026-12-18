using System;
using System.Collections.Generic;
using UnityEngine;

// A time and movement budget for asking the player to inspect an unresolved section.
// Deferral ends the request. Only the optical validator awards edge verdicts.
public sealed class PianoCheckEffort
{
    public enum Stage { Continue, LastLook, Defer }

    private sealed class Section
    {
        public int LastWhite, GreatestChecked = -1, PosesAtProgress;
        public readonly List<Vector3> Poses = new List<Vector3>(8);
        public double Active, Stalled, NoAngle, WarningAt = -1;
        public bool Deferred;
    }

    private readonly Dictionary<int, Section> sections = new Dictionary<int, Section>();
    private int lastActive = -1;
    private double lastTick;

    private Section GetSection(int first)
    {
        if (!sections.TryGetValue(first, out var section))
            sections.Add(first, section = new Section { LastWhite = first });
        return section;
    }

    // Scene ticks can stop during exercise or sleep. Never charge the missing interval.
    public void Suspend() { lastActive = -1; }

    public void Reset()
    {
        Suspend();
        sections.Clear();
        requested = 0;
    }

    // Reopen all known sections touched by an actual optical geometry correction.
    // Keep the MIDI request limit for the overall pass.
    public void Reopen(int firstWhite, int lastWhite)
    {
        if (firstWhite < 0 || lastWhite < firstWhite) return;
        var changed = new List<int>();
        foreach (var pair in sections)
            if (pair.Key <= lastWhite && pair.Value.LastWhite >= firstWhite) changed.Add(pair.Key);
        foreach (int first in changed)
        {
            sections.Remove(first);
            if (lastActive == first) Suspend();
        }
    }

    // Call for a real captured image with the requested section in frame.
    // A second eye, a head turn, a step along the same ray, and returning to a prior
    // location do not provide additional independent attempts at the same section.
    public void RecordView(int firstWhite, Vector3 origin, Vector3 targetCenter)
    {
        if (firstWhite < 0) return;
        var section = GetSection(firstWhite);
        Vector3 sightline = origin - targetCenter;
        if (section.Deferred || section.Poses.Count >= 16 || !(sightline.sqrMagnitude > .01f)) return;
        foreach (var p in section.Poses)
            if ((p - origin).sqrMagnitude < .13f * .13f ||
                Vector3.Dot((p - targetCenter).normalized, sightline.normalized) >= .989f) return;
        section.Poses.Add(origin);
    }

    // Call on scene ticks, including stationary pauses between camera bursts.
    // 'looking' means active calibration, head aimed at this range and keys at rest.
    // 'checkedEdges' is the number of independently resolved edges in this range.
    public Stage Tick(int firstWhite, int checkedEdges, double now, bool looking, bool noSuggestedAngle, int lastWhite = -1)
    {
        if (firstWhite < 0 || !looking || double.IsNaN(now) || double.IsInfinity(now))
        {
            Suspend();
            return Stage.Continue;
        }
        var section = GetSection(firstWhite);
        section.LastWhite = Math.Max(section.LastWhite, lastWhite);
        if (section.Deferred)
        {
            Suspend();
            return Stage.Defer;
        }

        double dt = lastActive == firstWhite ? now - lastTick : 0;
        if (dt < 0 || dt > 1) dt = 0;
        lastActive = firstWhite;
        lastTick = now;
        section.Active += dt;
        section.Stalled += dt;
        section.NoAngle = noSuggestedAngle ? section.NoAngle + dt : 0;
        if (checkedEdges > section.GreatestChecked)
        {
            if (section.GreatestChecked >= 0)
            {
                section.Stalled = section.NoAngle = 0;
                section.PosesAtProgress = section.Poses.Count;
                section.WarningAt = -1;
            }
            section.GreatestChecked = checkedEdges;
        }

        int newPoses = section.Poses.Count - section.PosesAtProgress;
        bool warn = section.NoAngle >= 1.5 || section.Stalled >= 7 ||
            (newPoses >= 3 && section.Stalled >= 3) || (section.Active >= 25 && section.Stalled >= 3);
        if (warn && section.WarningAt < 0) section.WarningAt = section.Active;
        if (section.WarningAt < 0) return Stage.Continue;
        bool exhausted = section.NoAngle >= 4 || section.Stalled >= 13 ||
            (newPoses >= 4 && section.Stalled >= 6) || (section.Active >= 30 && section.Stalled >= 6);
        if (!exhausted || section.Active - section.WarningAt < 2) return Stage.LastLook;
        section.Deferred = true;
        return Stage.Defer;
    }

    private const int MaxPrompts = 2;
    private readonly int[] requestedLow = new int[MaxPrompts], requestedHigh = new int[MaxPrompts];
    private readonly bool[] failed = new bool[128];
    private int requested;

    // Call once the optical pass has no remaining target, with MIDI available and a study
    // ready to start. Returning a note spends its request even if the user later skips.
    public bool TryChooseNote(int[] failedNotes, int worstLow, int worstHigh, int keyCount, out int note)
    {
        note = -1;
        if (requested >= MaxPrompts || failedNotes == null || failedNotes.Length == 0 || keyCount < 2) return false;
        Array.Clear(failed, 0, failed.Length);
        int distinct = 0;
        int limit = Math.Min(6, Math.Max(2, keyCount / 12));
        foreach (int n in failedNotes)
        {
            if (n < 0 || n >= failed.Length || failed[n]) continue;
            failed[n] = true;
            if (++distinct > limit) return false;
        }
        int candidate = -1, candidateLow = -1, candidateHigh = -1, regions = 0;
        for (int low = 0; low < failed.Length; low++)
        {
            if (!failed[low]) continue;
            int high = low;
            // A white seam can mark two notes a whole tone apart. Group both endpoints.
            for (int next = low + 1; next < failed.Length && next <= high + 2; next++)
                if (failed[next]) high = next;
            if (++regions > MaxPrompts || high - low > 5) return false;
            bool alreadyRequested = false;
            for (int i = 0; i < requested; i++)
                if (requestedLow[i] <= high + 2 && requestedHigh[i] >= low - 2) alreadyRequested = true;
            if (!alreadyRequested)
            {
                int worst = worstLow >= low && worstLow <= high && failed[worstLow] ? worstLow :
                    worstHigh >= low && worstHigh <= high && failed[worstHigh] ? worstHigh : -1;
                if (candidate < 0 || worst >= 0)
                {
                    candidate = worst >= 0 ? worst : low;
                    candidateLow = low;
                    candidateHigh = high;
                }
            }
            low = high;
        }
        if (candidate < 0) return false;
        requestedLow[requested] = candidateLow;
        requestedHigh[requested++] = candidateHigh;
        note = candidate;
        return true;
    }
}
