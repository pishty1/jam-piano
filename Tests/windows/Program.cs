using System.Net;
using JamPiano.Windows;

namespace UnityEngine
{
    public class MonoBehaviour { }
    public class AudioListener { }
    public sealed class RequireComponentAttribute : Attribute { public RequireComponentAttribute(Type type) { } }
}

internal static class Program
{
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    private static async Task Main()
    {
        // The piano and the stereo lesson must use the same physical render stream.
        var blend = new PianoMix(48000);
        var block = new byte[2048];
        for (int i = 0; i < block.Length; i += 4) { block[i+1] = 32; block[i+3] = 224; }
        var output = new float[1024];
        float Attack(int velocity)
        {
            blend.ResetChannel(0);
            blend.Note(0, 60, velocity);
            blend.PushLesson(block);
            blend.Read(output, 0, output.Length);
            for (int i = 0; i < output.Length; i += 2)
                Check(Math.Abs(output[i]-output[i+1]-.5f) < .0001f, "Local piano changed stereo separation");
            return output.Where((v,i) => i%2 == 0).Max() - .25f;
        }
        float soft = Attack(30), loud = Attack(120);
        Check(soft > .01f && loud > soft * 2, "Keyboard velocity must change the combined headphone output");

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        string code = PianoMacSession.NewCode();
        var quest = new PianoMacSession(code, 48000);
        try
        {
            using var rejected = new QuestLink();
            try
            {
                await rejected.Connect(IPAddress.Loopback, code == "00000000" ? "00000001" : "00000000", deadline.Token);
                throw new Exception("An invalid code was accepted");
            }
            catch (PairingException) { }

            for (int attempt = 0; attempt < 2; attempt++)
            {
                using var pc = new QuestLink();
                await pc.Connect(IPAddress.Loopback, code, deadline.Token);
                var pump = pc.Pump(deadline.Token);
                async Task Packet(int expected)
                {
                    while (!deadline.IsCancellationRequested)
                    {
                        if (quest.Messages.TryDequeue(out var received))
                        {
                            Check(received.Packet == expected, $"Expected {expected:X6}, received {received.Packet:X6}");
                            return;
                        }
                        await Task.Delay(5, deadline.Token);
                    }
                    deadline.Token.ThrowIfCancellationRequested();
                }
                pc.KeyboardChanged(true);
                await Packet(0xfe0100);
                var stereo = new float[1024];
                for (int i = 0; i < stereo.Length; i += 2) { stereo[i] = .6f; stereo[i+1] = -.25f; }
                quest.Output.Capture(stereo, 2);
                var heard = new float[1024];
                do
                {
                    await Task.Delay(5, deadline.Token);
                    pc.Mix.Read(heard, 0, heard.Length);
                } while (heard[0] == 0);
                Check(heard[0] > .59f && heard[1] < -.24f && heard[^2] == heard[0], "Stereo PCM transfer");

                pc.Midi(0x643c90);
                await Packet(0x903c64);
                pc.Midi(0x7f40b0);
                pc.Midi(0x003c80);
                await Packet(0x803c00);
                for (int i = 0; i < 20; i++) pc.Mix.Read(heard, 0, heard.Length);
                Check(heard.Max() > .02f, "Piano must sustain locally after Quest gets note-off");
                pc.Midi(0x0040b0);
                for (int i = 0; i < 50; i++) pc.Mix.Read(heard, 0, heard.Length);
                Check(heard.All(v => v == 0), "Pedal release must damp the voice");
                pc.Midi(0x274090);
                await Packet(0x904027);
                pc.KeyboardChanged(false);
                await Packet(0x804000);
                await Packet(0xfe0000);
                pc.Mix.Read(heard, 0, heard.Length);
                Check(heard.All(v => v == 0), "Unplug must silence the piano");
                pc.Interrupt();
                try { await pump; } catch (OperationCanceledException) { }
                await Packet(0xff0000);
            }
        }
        finally { quest.Stop(); }
        Console.WriteLine("Windows companion passed pairing, stereo playback, velocity packets, local piano, sustain, unplug and reconnect against the Quest server.");
    }
}
