using System;
using System.Collections.Generic;
using System.Diagnostics;

internal static class AcousticDetectorCheck
{
    private static readonly double[] PianoPartials = { 1, .54, .32, .19, .13, .09, .07, .045 };

    private static void Add(float[] samples, int rate, int note, double gain, double[] partials, double phase, double tuning = 1)
    {
        double fundamental = 440 * Math.Pow(2, (note - 69) / 12.0) * tuning;
        for (int p = 1; p <= partials.Length; p++)
        {
            double hz = fundamental * p * Math.Sqrt(1 + .00003 * p * p);
            if (hz >= .48 * rate) continue;
            double step = 2 * Math.PI * hz / rate;
            for (int i = 0; i < samples.Length; i++)
                samples[i] += (float)(gain * partials[p - 1] * Math.Sin(step * i + .24 * p * p + phase * p));
        }
    }

    private static float[] Check(PianoAcousticDetector detector, float[] signal, int[] notes, bool[] hints = null,
        int first = 21, int last = 108)
    {
        var output = new float[128];
        Array.Fill(output, .1f); // silence must clear prior results
        detector.Analyze(signal, first, last, hints, output);
        var actual = new List<int>();
        for (int n = 0; n < 128; n++) if (output[n] > 0) actual.Add(n);
        if (!new HashSet<int>(notes).SetEquals(actual))
            throw new Exception("Expected [" + string.Join(",", notes) + "], got [" + string.Join(",", actual) + "]");
        return output;
    }

    public static void Main()
    {
        foreach (int rate in new[] { 24000, 44100, 48000 })
        {
            var detector = new PianoAcousticDetector(rate);
            var buffer = new float[detector.WindowSize];
            var hints = new bool[128];
            hints[61] = true;
            Check(detector, buffer, Array.Empty<int>(), hints);
            var random = new Random(1041);
            for (int i = 0; i < buffer.Length; i++) buffer[i] = .02f * (float)(random.NextDouble() - .5);
            Check(detector, buffer, Array.Empty<int>(), hints);
            Array.Clear(buffer, 0, buffer.Length);
            buffer[buffer.Length / 2] = .5f;
            Check(detector, buffer, Array.Empty<int>(), hints);

            foreach (int note in new[] { 21, 33, 48, 60, 61, 76, 88, 100, 108 })
            {
                Array.Clear(buffer, 0, buffer.Length);
                Add(buffer, rate, note, .1, PianoPartials, .4, 1.002);
                Check(detector, buffer, new[] { note }, hints);
            }
            Array.Clear(buffer, 0, buffer.Length);
            Add(buffer, rate, 45, .12, new[] { .3, 1.0, .45, .29, .18, .11 }, .7);
            Check(detector, buffer, new[] { 45 });
            // Bass strings can put most of their energy above both the first
            // and the second partial.
            Array.Clear(buffer, 0, buffer.Length);
            Add(buffer, rate, 24, .12, new[] { .005, .003, .54, 1.0, .44, .31, .12 }, .7);
            Check(detector, buffer, new[] { 24 });
            Array.Clear(buffer, 0, buffer.Length);
            Add(buffer, rate, 60, .1, PianoPartials, .1);
            Add(buffer, rate, 64, .08, PianoPartials, .3);
            Add(buffer, rate, 67, .09, PianoPartials, .9);
            Add(buffer, rate, 38, .11, PianoPartials, .4);
            Check(detector, buffer, new[] { 38, 60, 64, 67 });
            Array.Clear(buffer, 0, buffer.Length);
            Add(buffer, rate, 60, .1, PianoPartials, .1);
            Add(buffer, rate, 61, .09, PianoPartials, .6);
            Add(buffer, rate, 62, .08, PianoPartials, .9);
            hints[60] = hints[62] = true;
            Check(detector, buffer, new[] { 60, 61, 62 }, hints);
            Array.Clear(buffer, 0, buffer.Length);
            Add(buffer, rate, 48, .11, PianoPartials, .4);
            Add(buffer, rate, 60, .14, PianoPartials, .45);
            Check(detector, buffer, new[] { 48, 60 }, hints);
            Array.Clear(buffer, 0, buffer.Length);
            Add(buffer, rate, 52, .1, PianoPartials, .4);
            Check(detector, buffer, Array.Empty<int>(), null, 60, 62);
            Array.Clear(buffer, 0, buffer.Length);
            Add(buffer, rate, 60, .015, PianoPartials, .4);
            float quiet = Check(detector, buffer, new[] { 60 })[60];
            for (int i = 0; i < buffer.Length; i++) buffer[i] *= 5;
            float loud = Check(detector, buffer, new[] { 60 })[60];
            if (loud < quiet * 4.8f || loud > quiet * 5.2f) throw new Exception("Strike envelope lost level changes.");
            if (detector.StrikeOnset) throw new Exception("A sustained tone should not continuously signal a new hammer attack.");
            for (int i = 0; i < buffer.Length / 2; i++) buffer[i] *= .1f;
            detector.Analyze(buffer, 21, 108, null, new float[128]);
            if (!detector.StrikeOnset) throw new Exception("A fresh hammer attack should produce onset evidence.");
            var timer = Stopwatch.StartNew();
            var strengths = new float[128];
            for (int i = 0; i < 30; i++) detector.Analyze(buffer, 21, 108, hints, strengths);
            Console.WriteLine(rate + " Hz acoustic checks passed, " + timer.Elapsed.TotalMilliseconds / 30 + " ms/analysis on this host.");
        }
    }
}
