using System;
using UnityEngine;

internal static class CornerCalibrationCheck
{
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    public static void Main()
    {
        var right = new Vector3(.96f, .012f, -.19f).normalized;
        var back = Vector3.ProjectOnPlane(new Vector3(.19f,.035f,.96f), right).normalized;
        var bass = new Vector3(1.42f, .92f, -1.2f);
        Vector3 span = right * 1.218f, depth = back * .147f;
        var truth = new[] { bass, bass + span, bass + span + depth, bass + depth };
        var marks = (Vector3[])truth.Clone();
        marks[2] += .012f * back;
        marks[3] -= .003f * right;
        Check(PianoCornerCalibration.TryFit(marks, 52, out var corners), "Good controller seed rejected.");
        var front = corners[1] - corners[0]; var side = corners[3] - corners[0];
        Check(Math.Abs(Vector3.Dot(front.normalized,side.normalized)) < .00001f, "Board not rectangular");
        Check(Vector3.Distance(corners[2],corners[0]+front+side)<.00001f, "Rails not shared");
        Check(Math.Abs(side.magnitude-.153f)<.001f, "Both depth measurements must contribute");
        var centroid = (marks[0]+marks[1]+marks[2]+marks[3]) * .25f;
        Check(Vector3.Distance(centroid,(corners[0]+corners[2])*.5f)<.00001f, "Center lost");
        foreach (var i in new[] { 0,1,2,3 })
        {
            var wrong = (Vector3[])truth.Clone(); wrong[i] += .12f * Vector3.up;
            Check(!PianoCornerCalibration.TryFit(wrong,52,out _), "Twisted plane accepted");
        }
        Check(!PianoCornerCalibration.TryFit(new[]{truth[0],truth[3],truth[2],truth[1]},52,out _), "Reversed endpoints accepted");
        var small = new[]{bass,bass + right*.187f,bass+right*.187f+depth,bass+depth};
        Check(PianoCornerCalibration.TryFit(small,8,out _),"Octave fallback rejected");
        Console.WriteLine("Four-corner measurement, equal treatment of both rails, range, twist, orientation and octave checks passed.");
    }
}
