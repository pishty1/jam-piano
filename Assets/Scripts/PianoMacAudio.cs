using System;
using System.Threading;
using UnityEngine;

// The listener filter sees the final game mix, including new lessons and effects.
// Its audio thread only fills preallocated slots and signals the network writer.
[RequireComponent(typeof(AudioListener))]
public sealed class PianoMacAudio : MonoBehaviour
{
    internal volatile PianoMacSession Route;
    internal volatile bool MacOnly;

    private void OnAudioFilterRead(float[] data, int channels)
    {
        var route = Route;
        if (!MacOnly) return;
        route?.Output?.Capture(data, channels);
        Array.Clear(data, 0, data.Length);
    }

    internal sealed class Blocks
    {
        internal const int Bytes = 2048; // 512 stereo frames of signed little-endian PCM16
        private readonly byte[][] slots = new byte[8][];
        internal readonly AutoResetEvent Ready = new(false);
        private int produced, consumed, offset;
        internal Blocks()
        {
            for (int i = 0; i < slots.Length; i++) slots[i] = new byte[Bytes];
        }
        internal void Capture(float[] data, int channels)
        {
            if (channels < 1) return;
            for (int i = 0; i < data.Length; i += channels)
            {
                if (produced - Volatile.Read(ref consumed) >= slots.Length) return;
                byte[] slot = slots[produced & 7];
                Put(slot, data[i]);
                Put(slot, channels > 1 ? data[i+1] : data[i]);
                if (offset == Bytes)
                {
                    offset = 0;
                    Volatile.Write(ref produced, unchecked(produced+1));
                    Ready.Set();
                }
            }
        }
        private void Put(byte[] slot, float sample)
        {
            int s = (int)(Math.Max(-1f, Math.Min(1f, sample)) * 32767f);
            slot[offset++] = (byte)s;
            slot[offset++] = (byte)(s >> 8);
        }
        internal byte[] Next => consumed == Volatile.Read(ref produced) ? null : slots[consumed & 7];
        internal void Sent() => Volatile.Write(ref consumed, unchecked(consumed+1));
    }
}
