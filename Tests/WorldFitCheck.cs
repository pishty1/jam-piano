// Run with the Unity editor's Mono C# compiler and UnityEngine.CoreModule reference.
using System;
using UnityEngine;

class WorldFitCheck
{
    static PianoCameraView Eye(Vector3 origin, Vector3 target)
    {
        Vector3 f = (target - origin).normalized;
        Vector3 r = Vector3.Cross(Vector3.up, f).normalized;
        Vector3 u = Vector3.Cross(f, r);
        return new PianoCameraView(1024, 768, DateTime.UtcNow, origin, r, u, f,
            new Vector2(-.91f, -.68f), new Vector2(1.02f, .81f));
    }

    static Vector2[] Image(PianoCameraView eye, Vector3[] rect)
    {
        return Array.ConvertAll(rect, eye.Project);
    }

    static void Check(bool pass, string message)
    {
        if (!pass) throw new Exception(message);
    }

    static void Main()
    {
        Vector3 start = new Vector3(-.62f, .72f, .3f);
        Vector3 across = new Vector3(1.186f, .006f, .09f);
        Vector3 away = new Vector3(-.011f, .008f, .15f);
        Vector3 center = start + (across + away) * .5f;
        var physical = new[] { start, start + across, start + across + away, start + away };
        var left = Eye(new Vector3(-.03f, 1.31f, -.45f), center);
        var right = Eye(new Vector3(.038f, 1.306f, -.452f), center);
        var a = Image(left, physical);
        var b = Image(right, physical);
        var peaks = Array.ConvertAll(a, p => new Vector3(p.x + 1f, p.y - .5f, .8f));
        Check(PianoWorldFit.CorroboratesCorners(a, peaks, 52), "raw corner agreement");
        var shifted = Array.ConvertAll(a, p => p + (a[1] - a[0]) / 52);
        Check(!PianoWorldFit.CorroboratesCorners(shifted, peaks, 52), "one-key temporal tracking drift");
        Check(PianoWorldFit.TryFit(left, a, right, b, 52, out var fit, out _), "valid stereo");
        for (int i = 0; i < 4; i++)
            Check(Vector3.Distance(fit[i], physical[i]) < .001f, "millimetre reconstruction");
        Check(!PianoWorldFit.TryFit(left, a, left, a, 52, out _, out _), "same camera center");
        Check(!PianoWorldFit.TryFit(left, a, right, b, 8, out _, out _), "incorrect physical key scale");
        b[2].y += 24;
        Check(!PianoWorldFit.TryFit(left, a, right, b, 52, out _, out _), "occluded corner");
        b = Image(right, physical);
        b[1].x += .7f;
        b[3].y -= .6f;
        Check(PianoWorldFit.TryFit(left, a, right, b, 52, out fit, out _), "noisy stereo");
        for (int i = 0; i < 4; i++)
            Check(Vector3.Distance(fit[i], physical[i]) < .014f, "noisy stereo error");

        var later = Eye(new Vector3(.12f, 1.29f, -.40f), center + .05f * Vector3.right);
        Check(PianoWorldFit.TryFit(left, a, later, Image(later, physical), 52, out fit, out _), "moving headset");
        Check(PianoWorldFit.TryPoint(left, a[0], later, later.Project(start), out var endpoint) &&
            Vector3.Distance(endpoint, start) < .001f, "independent endpoint");
        Check(!PianoWorldFit.TryPoint(left, new Vector2(-1, 200), later, later.Project(start), out _), "offscreen");
        Vector3[] folded = (Vector3[])physical.Clone();
        folded[2] -= Vector3.up * .1f;
        Check(!PianoWorldFit.TryRectangle(folded, 52, out _), "nonplanar keybed");
        Console.WriteLine("Stereo, moving head, independent endpoints, noisy projection and rejection checks passed.");
    }
}
