// Exercise the production registration and camera-wakeup logic without a headset.
using System;
using System.Collections.Generic;
using UnityEngine;

static class SurfaceRegistrationCheck
{
    static readonly Vector3[] Actual = {
        new Vector3(-.42f, .75f, .20f), new Vector3(.42f, .75f, .20f),
        new Vector3(.42f, .75f, .35f), new Vector3(-.42f, .75f, .35f)
    };
    const int Whites = 36;

    static void Require(bool pass, string description)
    {
        if (!pass) throw new Exception(description);
    }

    static PianoCameraView Eye(float x)
    {
        Vector3 origin = new Vector3(x, 1.28f, -.29f);
        var forward = ((Actual[0] + Actual[2])*.5f - origin).normalized;
        var right = Vector3.Cross(Vector3.up, forward).normalized;
        return new PianoCameraView(1280, 960, default, origin, right, Vector3.Cross(forward, right), forward,
            new Vector2(-1f, -.75f), new Vector2(1f, .75f));
    }

    static KeyNetLayout.Result Image(PianoCameraView camera, int min, int max, bool rear)
    {
        var front = new List<Vector2>(); var back = new List<Vector2>();
        for (int seam = min; seam <= max; seam++)
        {
            Vector3 p = Vector3.Lerp(Actual[0], Actual[1], (float)seam / Whites);
            front.Add(camera.Project(p));
            if (rear && seam % 3 == 0) back.Add(camera.Project(p + Actual[3] - Actual[0]));
        }
        return new KeyNetLayout.Result { Presence = .99f, FrontGaps = front.ToArray(), BackGaps = back.ToArray() };
    }

    static void Main()
    {
        Vector3 offset = new Vector3(.002f, .011f, .009f);
        var seed = new PianoSweep.Placement { Corners = Array.ConvertAll(Actual, x => x + offset),
            WhiteCount = Whites, Lowest = 36 };
        var registration = new PianoSurfaceRegistration(seed);
        Vector3 first = seed.Corners[0], last = first;
        var eye = Eye(-.22f);
        for (int i = 0; i < 6; i++)
            Require(!registration.Observe(eye, Image(eye, 1, 34, true), out _), "Repeat frames changed the surface.");
        var cropped = new PianoSurfaceRegistration(seed);
        int moves = 0;
        for (int i = 0; i < 13; i++)
        {
            eye = Eye(-.23f + .041f*i);
            Require(!cropped.Observe(eye, Image(eye, 15, 18, true), out _), "Small ambiguous crop moved the board.");
            if (!registration.Observe(eye, Image(eye, 2, 34, true), out var result)) continue;
            Require(result.WhiteCount == Whites && result.Lowest == 36, "Changed note IDs.");
            Require((result.Corners[0] - last).magnitude < .00251f, "Abrupt surface movement.");
            Require((result.Corners[1] - result.Corners[0] - (Actual[1] - Actual[0])).magnitude < .0001f, "Warped pitch.");
            last = result.Corners[0]; moves++;
        }
        float before = Vector3.Distance(first, Actual[0]), after = Vector3.Distance(last, Actual[0]);
        Require(before > .013f && after < .0016f && moves > 3, "Independent views failed to recover a deliberate surface offset.");
        Require(seed.Corners[0] == first, "Seed was mutated.");

        var gate = new PianoViewCapture();
        var start = Eye(0);
        gate.Stop(start.Origin, start.Forward, 0, true);
        Require(!gate.ShouldCapture(start.Origin, start.Forward, Actual, 10), "Stationary pianist restarted the camera.");
        var side = Eye(.12f);
        Require(gate.ShouldCapture(side.Origin, side.Forward, Actual, 11), "A new viewpoint did not start capture.");
        for (int i=0; i<14; i++) gate.Frame(true);
        Require(!gate.ShouldCapture(side.Origin, side.Forward, Actual, 12), "Finished exposure burst did not stop.");
        Require(!gate.ShouldCapture(start.Origin, start.Forward, Actual, 14), "A previously covered pose restarted capture.");
        Require(!gate.ShouldCapture(Eye(-.2f).Origin, -start.Forward, Actual, 15), "Camera started while looking away.");
        Require(gate.ShouldCapture(Eye(-.2f).Origin, start.Forward, Actual, 16), "New pose lost following visit.");
        Require(!gate.ShouldCapture(Eye(-.2f).Origin, start.Forward, Actual, 21), "Camera stayed on without images.");
        var target = (Actual[0] + Actual[2]) * .5f;
        Require(gate.ShouldCapture(start.Origin, start.Forward, Actual, 22, target), "Guidance could not revisit a previously obscured range.");
        for (int i=0; i<14; i++) gate.Frame(true);
        Require(!gate.ShouldCapture(start.Origin, start.Forward, Actual, 23, target) &&
            !gate.ShouldCapture(start.Origin, start.Forward, Actual, 30, target), "A stationary guidance target kept waking the cameras.");
        Console.WriteLine("Planted keybed offset {0:F1} mm -> {1:F2} mm after {2} bounded corrections; camera burst and rejection checks passed.", before*1000, after*1000, moves);
    }
}
