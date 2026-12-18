using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

// The pianoCV geometry core supplies ImageNet-normalized, top-down RGB in planar (CHW) order.
// Load the model resource on Unity's main thread, then pass its bytes to RunPrepared on a worker.
public static class KeyNetInference
{
    public sealed class Output
    {
        public readonly float[] Heatmaps;
        public readonly float Presence;
        public readonly int Width, Height;

        internal Output(float[] heatmaps, float presence, int width, int height)
        {
            Heatmaps = heatmaps;
            Presence = presence;
            Width = width;
            Height = height;
        }
    }

    private const string Native = "jam_keynet";
    private static readonly object Gate = new object();
    private static byte[] resource, sessionModel;
    private static IntPtr session;

    [DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr jam_keynet_open([In] byte[] bytes, int length, StringBuilder error, int capacity);

    [DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
    private static extern int jam_keynet_run(IntPtr net, [In] float[] rgb, int w, int h,
        [Out] float[] heat, int count, out float presence, StringBuilder error, int capacity);

    [DllImport(Native, CallingConvention = CallingConvention.Cdecl)]
    private static extern void jam_keynet_close(IntPtr net);

    public static byte[] LoadModel()
    {
        lock (Gate)
        {
            if (resource != null) return resource;
            var asset = Resources.Load<TextAsset>("KeyNetModel");
            if (!asset) throw new InvalidOperationException("The bundled KeyNet model is missing.");
            resource = asset.bytes;
            Application.quitting -= Release;
            Application.quitting += Release;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= Release;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += Release;
#endif
            return resource;
        }
    }

    // Outputs are the ONNX model's raw heatmaps and scalar presence, with no additional sigmoid.
    public static Output RunPrepared(float[] rgbChw, int netWidth, int netHeight, byte[] modelBytes)
    {
        if (modelBytes == null || modelBytes.Length == 0) throw new ArgumentException("No KeyNet model supplied.");
        if (netWidth <= 0 || netHeight <= 0 || netWidth > 2048 || netHeight > 2048 ||
            netWidth % 32 != 0 || netHeight % 32 != 0 || rgbChw == null || rgbChw.Length != 3 * netWidth * netHeight)
            throw new ArgumentException("KeyNet expects three CHW planes with dimensions divisible by 32.");

        lock (Gate)
        {
            var error = new StringBuilder(512);
            if (session == IntPtr.Zero || !ReferenceEquals(modelBytes, sessionModel))
            {
                IntPtr next = jam_keynet_open(modelBytes, modelBytes.Length, error, error.Capacity);
                if (next == IntPtr.Zero) throw new InvalidOperationException("KeyNet model load failed. " + error);
                if (session != IntPtr.Zero) jam_keynet_close(session);
                session = next;
                sessionModel = modelBytes;
            }

            int width = netWidth / 2, height = netHeight / 2;
            var heatmaps = new float[12 * width * height];
            if (jam_keynet_run(session, rgbChw, netWidth, netHeight, heatmaps, heatmaps.Length,
                out float presence, error, error.Capacity) == 0)
                throw new InvalidOperationException("KeyNet inference failed. " + error);
            return new Output(heatmaps, presence, width, height);
        }
    }

    public static void Release()
    {
        lock (Gate)
        {
            if (session != IntPtr.Zero) jam_keynet_close(session);
            session = IntPtr.Zero;
            sessionModel = null;
            resource = null;
        }
    }
}
