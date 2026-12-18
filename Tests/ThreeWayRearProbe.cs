using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

// Replay the app's casing-edge measurement at the same locations as the edge detectors.
class ThreeWayRearProbe {
    static void Main(string[] args) {
        foreach (string probes in Directory.GetFiles(args[0], "*.probes")) {
            byte[] bytes = File.ReadAllBytes(Path.ChangeExtension(probes, "rgba"));
            var pixels = new Color32[1280 * 960];
            var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try { Marshal.Copy(bytes, 0, pin.AddrOfPinnedObject(), bytes.Length); }
            finally { pin.Free(); }
            var view = new PianoCameraView(1280, 960, DateTime.UtcNow, Vector3.zero,
                Vector3.right, Vector3.up, Vector3.forward, -Vector2.one, Vector2.one);
            var frame = new PianoCameraFrame(pixels, view);
            using var output = new StreamWriter(Path.ChangeExtension(probes, "rear"));
            foreach (string row in File.ReadLines(probes)) {
                var t = Array.ConvertAll(row.Split(' '), s => float.Parse(s, CultureInfo.InvariantCulture));
                Vector2 ImagePoint(int index) => new Vector2(t[index], 959 - t[index + 1]);
                var derivative = new Vector2(t[7], -t[8]);
                if (PianoRearEdgeFit.TryImage(frame, ImagePoint(1), ImagePoint(3), derivative,
                    .032f, out float delta, out _))
                    output.WriteLine(FormattableString.Invariant($"{t[0]} {t[5] + delta * t[7]} {t[6] + delta * t[8]}"));
            }
        }
    }
}
