using System.Collections.Generic;
using UnityEngine;

// During practice, wake the camera only for short visits to new parts or angles of the piano.
public sealed class PianoViewCapture
{
    private struct Visit
    {
        public Vector3 Position, Forward;
        public bool SawKeys;
    }

    private readonly List<Visit> visits = new List<Visit>(32);
    private Vector3 lastPosition, lastForward;
    private double started, readyAfter;
    private bool active, hasLast, sawKeys;
    private int exposures;

    public void Stop(Vector3 position, Vector3 forward, double now, bool sawKeyboard)
    {
        active = false;
        hasLast = true;
        lastPosition = position;
        lastForward = forward;
        readyAfter = now + .45;
        if (visits.Count == 32) visits.RemoveAt(0);
        visits.Add(new Visit { Position = position, Forward = forward, SawKeys = sawKeyboard });
    }

    public void Frame(bool hasKeyboard)
    {
        exposures++;
        sawKeys |= hasKeyboard;
    }

    public void Suspend()
    {
        active = false;
        hasLast = false;
    }

    public void NewPass()
    {
        Suspend();
        visits.Clear();
        readyAfter = 0;
    }

    public bool ShouldCapture(Vector3 position, Vector3 forward, Vector3[] corners, double now, Vector3? target = null)
    {
        Vector3 left = (corners[0] + corners[3]) * .5f;
        Vector3 span = corners[1] - corners[0];
        bool looking = false;
        for (int i = 0; i <= 6; i++)
        {
            Vector3 delta = left + span * (i / 6f) - position;
            if (Vector3.Dot(forward, delta.normalized) > .71f) { looking = true; break; }
        }
        if (active)
        {
            if (looking && now - started < 4 && exposures < 14) return true;
            Stop(position, forward, now, sawKeys);
        }
        if (!looking) { hasLast = false; return false; }
        if (now < readyAfter) return false;
        if (hasLast && Similar(position, forward, lastPosition, lastForward)) return false;
        // A previous visit may have seen other keys while the requested section was
        // obscured. Let a deliberate lean or turn toward that section open a new burst.
        bool returningToTarget = target.HasValue && Vector3.Dot(forward, (target.Value-position).normalized) > .94f &&
            ((position-lastPosition).sqrMagnitude >= .085f*.085f || Vector3.Dot(forward, lastForward) < .96f);
        if (!returningToTarget)
            foreach (var visit in visits)
                if (visit.SawKeys && Similar(position, forward, visit.Position, visit.Forward)) return false;

        active = true;
        started = now;
        exposures = 0;
        sawKeys = false;
        return true;
    }

    private static bool Similar(Vector3 a, Vector3 facingA, Vector3 b, Vector3 facingB) =>
        (a - b).sqrMagnitude < .045f * .045f && Vector3.Dot(facingA, facingB) > .985f;
}
