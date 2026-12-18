using System.Buffers.Binary;
using NAudio.Wave;

namespace JamPiano.Windows;

// Keep the keyboard on the PC's playback clock, even if a lesson packet arrives late.
internal sealed class PianoMix : ISampleProvider
{
    private sealed class Voice
    {
        public int Key;
        public double Position, Step;
        public float Gain;
        public bool Held;
        public long Age;
    }

    private static readonly Lazy<float[][]> Bank = new(() =>
        Enumerable.Range(0, 11).Select(o => PianoStringSample.Create(o * 12 + 5)).ToArray());
    private readonly float[][] samples = Bank.Value;
    private readonly Voice[] voices = Enumerable.Range(0, 48).Select(_ => new Voice()).ToArray();
    private readonly bool[] pedal = new bool[16];
    private readonly float[] lesson = new float[8 * 1024];
    private readonly object gate = new();
    private readonly float release;
    private int read, queued;
    private long age;
    public WaveFormat WaveFormat { get; }

    public PianoMix(int rate)
    {
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);
        release = (float)Math.Exp(-1.0 / (.042 * rate));
    }

    public void PushLesson(byte[] packet)
    {
        lock (gate)
        {
            int count = packet.Length / 2;
            int drop = Math.Max(0, queued + count - lesson.Length);
            read = (read + drop) % lesson.Length;
            queued -= drop;
            for (int i = 0; i < count; i++)
                lesson[(read + queued + i) % lesson.Length] =
                    BinaryPrimitives.ReadInt16LittleEndian(packet.AsSpan(i * 2)) / 32768f;
            queued += count;
        }
    }

    public void Note(int channel, int note, int velocity)
    {
        lock (gate)
        {
            int key = channel * 128 + note;
            var voice = Array.Find(voices, v => v.Gain > 0 && v.Key == key);
            if (velocity == 0) { if (voice != null) voice.Held = false; return; }
            voice ??= Array.Find(voices, v => v.Gain == 0) ?? voices.MinBy(v => v.Age)!;
            voice.Key = key;
            voice.Position = 0;
            voice.Step = PianoStringSample.Rate * Math.Pow(2, (note % 12 - 5) / 12.0) / WaveFormat.SampleRate;
            voice.Gain = .46f * MathF.Pow(velocity / 127f, .8f);
            voice.Held = true;
            voice.Age = ++age;
        }
    }

    public void Sustain(int channel, bool down) { lock (gate) pedal[channel] = down; }

    public void ResetChannel(int channel)
    {
        lock (gate)
        {
            pedal[channel] = false;
            foreach (var v in voices) if (v.Key / 128 == channel) v.Gain = 0;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        lock (gate)
        {
            int copied = Math.Min(queued, count);
            int first = Math.Min(copied, lesson.Length - read);
            Array.Copy(lesson, read, buffer, offset, first);
            Array.Copy(lesson, 0, buffer, offset + first, copied - first);
            Array.Clear(buffer, offset + copied, count - copied);
            read = (read + copied) % lesson.Length;
            queued -= copied;
            foreach (var v in voices)
            {
                if (v.Gain == 0) continue;
                var sample = samples[v.Key % 128 / 12];
                for (int i = offset; i + 1 < offset + count; i += 2)
                {
                    int at = (int)v.Position;
                    if (at + 1 >= sample.Length || v.Gain < .0008f) { v.Gain = 0; break; }
                    float value = (sample[at] + (sample[at + 1] - sample[at]) * (float)(v.Position - at)) * v.Gain;
                    buffer[i] += value;
                    buffer[i + 1] += value;
                    v.Position += v.Step;
                    if (!v.Held && !pedal[v.Key / 128]) v.Gain *= release;
                }
            }
            for (int i = offset; i < offset + count; i++) buffer[i] = Math.Clamp(buffer[i], -1f, 1f);
        }
        return count;
    }
}
