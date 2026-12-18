using UnityEngine;

public static class PianoCornerCalibration
{
    // Order follows the perimeter from the bass/front corner toward the treble end.
    // Average opposing rails so each of the four controller measurements contributes.
    public static bool TryFit(Vector3[] marks, int whites, out Vector3[] fitted)
    {
        fitted = null;
        if (marks == null || marks.Length != 4 || whites < 2) return false;
        Vector3 front = marks[1] - marks[0], rear = marks[2] - marks[3];
        Vector3 bass = marks[3] - marks[0], treble = marks[2] - marks[1];
        Vector3 across = (front + rear) * .5f;
        Vector3 back = Vector3.ProjectOnPlane((bass + treble) * .5f, across.normalized);
        float pitch = across.magnitude / whites;
        if (!(pitch >= .011f && pitch <= .040f && back.magnitude >= .060f && back.magnitude <= .28f &&
            Vector3.Cross(back.normalized, across.normalized).y > .72f)) return false;
        Vector3 center = (marks[0] + marks[1] + marks[2] + marks[3]) * .25f;
        Vector3 left = center - (across + back) * .5f;
        var rectangle = new[] { left, left + across, left + across + back, left + back };
        for (int i = 0; i < 4; i++)
            if (!((rectangle[i] - marks[i]).sqrMagnitude <= .022f * .022f)) return false;
        fitted = rectangle;
        return true;
    }
}
