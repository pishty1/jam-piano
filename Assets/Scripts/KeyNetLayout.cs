using System;
using System.Runtime.InteropServices;
using UnityEngine;

// Own one instance per camera stream. Process is synchronous and intended for a worker thread.
public sealed class KeyNetLayout : IDisposable
{
    [Serializable] public sealed class Key
    {
        public int Semitone;
        public bool Black;
        public Vector2[] Outline;
    }

    [Serializable] public sealed class Result
    {
        public bool Tracked, Fresh, Whole, HasBlackLift;
        public int WhiteKeys, LowestPitchClass = -1, LowestMidi = -1;
        public float Presence, Confidence, Explained, ReprojectionError, BlackDepth;
        // All geometry is in this exposure's raw, bottom-left-origin pixel coordinates.
        // Both corner arrays are ordered front-low, front-high, back-high, back-low.
        public Vector2[] Corners = Array.Empty<Vector2>();
        public Vector3[] PeakCorners = new Vector3[4];
        // Each list contains independent observed peaks. Its matching score array has
        // the same order. An index in one channel does not identify a key in another.
        public Vector2[] FrontGaps, BlackLow, BlackHigh, BackGaps, BlackTopLow, BlackTopHigh, BlackBackLow, BlackBackHigh;
        public float[] FrontGapScores, BlackLowScores, BlackHighScores, BackGapScores;
        public float[] BlackTopLowScores, BlackTopHighScores, BlackBackLowScores, BlackBackHighScores;
        public Key[] Keys = Array.Empty<Key>();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Summary
    {
        public int tracked, fresh, whole, whites, phase, numKeys, gapCount, blackLowCount, blackHighCount, hasBlackLift;
        public float presence, explained, errorPixels, confidence, blackDepth;
    }

    private const string Library = "jam_layout";
    private const int MaxKeys = 128, MaxVertices = 8, MaxLandmarks = 256;
    [DllImport(Library)] private static extern IntPtr jam_layout_create();
    [DllImport(Library)] private static extern void jam_layout_free(IntPtr layout);
    [DllImport(Library)] private static extern int jam_layout_plan(IntPtr layout, int width, int height,
        out int netWidth, out int netHeight);
    [DllImport(Library)] private static extern int jam_layout_prepare(IntPtr layout, IntPtr rgba, int pixelCount,
        [Out] float[] chw, int chwLength);
    [DllImport(Library)] private static extern int jam_layout_decode(IntPtr layout, [In] float[] heatmaps,
        int heatLength, float presence, double milliseconds, out Summary info, [Out] float[] corners,
        [Out] int[] keyInfo, [Out] float[] vertices, [Out] float[] peakCorners, [Out] float[] landmarks);
    [DllImport(Library)] private static extern int jam_layout_landmarks(IntPtr layout,
        [Out] int[] counts, int countLength, [Out] float[] observations, int observationsLength);

    private readonly object gate = new object();
    private IntPtr handle;
    private int frameWidth, frameHeight;
    private bool disposed;
    private float[] searchInput, trackInput;
    private readonly float[] corners = new float[8];
    private readonly int[] keyInfo = new int[MaxKeys * 3];
    private readonly float[] vertices = new float[MaxKeys * MaxVertices * 2];
    private readonly float[] peakCorners = new float[12];
    private readonly float[] landmarks = new float[3 * MaxLandmarks * 2];
    private readonly int[] channelCounts = new int[8];
    private readonly float[] observations = new float[8 * MaxLandmarks * 3];

    public Result Process(Color32[] bottomUp, int width, int height, double milliseconds, byte[] model)
    {
        if (bottomUp == null || width < 2 || height < 2 || bottomUp.LongLength != (long)width * height)
            throw new ArgumentException("Camera frame dimensions do not match its RGBA pixels.");
        lock (gate)
        {
            if (disposed) throw new ObjectDisposedException(nameof(KeyNetLayout));
            if (frameWidth != width || frameHeight != height || handle == IntPtr.Zero)
            {
                ResetNative();
                handle = jam_layout_create();
                frameWidth = width;
                frameHeight = height;
            }
            if (jam_layout_plan(handle, width, height, out int netWidth, out int netHeight) == 0)
                throw new InvalidOperationException("KeyNet could not plan its camera crop.");
            ref float[] chw = ref (netWidth == 256 ? ref searchInput : ref trackInput);
            int count = 3 * netWidth * netHeight;
            if (chw == null || chw.Length != count) chw = new float[count];
            GCHandle pin = GCHandle.Alloc(bottomUp, GCHandleType.Pinned);
            try
            {
                if (jam_layout_prepare(handle, pin.AddrOfPinnedObject(), bottomUp.Length, chw, count) == 0)
                    throw new InvalidOperationException("KeyNet camera preprocessing failed.");
            }
            finally { pin.Free(); }

            var output = KeyNetInference.RunPrepared(chw, netWidth, netHeight, model);
            if (output.Heatmaps == null || jam_layout_decode(handle, output.Heatmaps, output.Heatmaps.Length,
                output.Presence, milliseconds, out Summary info, corners, keyInfo, vertices, peakCorners, landmarks) == 0)
                throw new InvalidOperationException("KeyNet returned invalid landmark heatmaps.");
            if (jam_layout_landmarks(handle, channelCounts, channelCounts.Length, observations, observations.Length) == 0)
                throw new InvalidOperationException("KeyNet could not read this exposure's landmarks.");
            return Unpack(info);
        }
    }

    private Result Unpack(Summary info)
    {
        var result = new Result
        {
            Tracked = info.tracked != 0, Fresh = info.fresh != 0, Whole = info.whole != 0,
            HasBlackLift = info.hasBlackLift != 0,
            WhiteKeys = info.whites, LowestPitchClass = info.phase,
            Presence = info.presence, Explained = info.explained, Confidence = info.confidence,
            ReprojectionError = info.errorPixels, BlackDepth = info.blackDepth
        };
        ReadLandmarks(0, out result.FrontGaps, out result.FrontGapScores);
        ReadLandmarks(1, out result.BlackLow, out result.BlackLowScores);
        ReadLandmarks(2, out result.BlackHigh, out result.BlackHighScores);
        ReadLandmarks(3, out result.BlackTopLow, out result.BlackTopLowScores);
        ReadLandmarks(4, out result.BlackTopHigh, out result.BlackTopHighScores);
        ReadLandmarks(5, out result.BackGaps, out result.BackGapScores);
        ReadLandmarks(6, out result.BlackBackLow, out result.BlackBackLowScores);
        ReadLandmarks(7, out result.BlackBackHigh, out result.BlackBackHighScores);
        for (int i = 0; i < 4; i++)
            result.PeakCorners[i] = new Vector3(peakCorners[3*i], peakCorners[3*i+1], peakCorners[3*i+2]);
        if (!result.Fresh) return result;

        result.Corners = Points(corners, 0, 4);
        result.Keys = new Key[info.numKeys];
        for (int i = 0; i < result.Keys.Length; i++)
        {
            result.Keys[i] = new Key
            {
                Semitone = keyInfo[3*i], Black = keyInfo[3*i + 1] != 0,
                Outline = Points(vertices, 2*i*MaxVertices, keyInfo[3*i+2])
            };
        }
        // The image determines key count and pitch class. These are conventional untransposed
        // ranges; MIDI/board octave shifts cannot be measured from the image.
        if (result.Whole)
        {
            switch (info.whites)
            {
                case 15: case 22: if (info.phase == 0) result.LowestMidi = 48; break;
                case 29: case 36: if (info.phase == 0) result.LowestMidi = 36; break;
                case 45: if (info.phase == 4) result.LowestMidi = 28; break;
                case 52: if (info.phase == 9) result.LowestMidi = 21; break;
            }
        }
        return result;
    }

    private void ReadLandmarks(int channel, out Vector2[] pixels, out float[] scores)
    {
        int count = channelCounts[channel];
        if (count == 0)
        {
            pixels = Array.Empty<Vector2>();
            scores = Array.Empty<float>();
            return;
        }
        pixels = new Vector2[count];
        scores = new float[count];
        int start = channel * MaxLandmarks * 3;
        for (int i = 0; i < count; i++)
        {
            int p = start + 3*i;
            pixels[i] = new Vector2(observations[p], observations[p+1]);
            scores[i] = observations[p+2];
        }
    }

    private static Vector2[] Points(float[] source, int offset, int count)
    {
        if (count == 0) return Array.Empty<Vector2>();
        var points = new Vector2[count];
        for (int i = 0; i < count; i++)
            points[i] = new Vector2(source[offset + 2*i], source[offset + 2*i + 1]);
        return points;
    }

    private void ResetNative()
    {
        if (handle != IntPtr.Zero) jam_layout_free(handle);
        handle = IntPtr.Zero;
    }

    public void Reset()
    {
        lock (gate) ResetNative();
    }

    public void Dispose()
    {
        lock (gate) { ResetNative(); disposed = true; }
    }
}
