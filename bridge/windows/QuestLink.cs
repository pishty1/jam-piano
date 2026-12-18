using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace JamPiano.Windows;

internal sealed class PairingException : Exception
{
    internal PairingException(string message) : base(message) { }
}

internal sealed class QuestLink : IDisposable
{
    private readonly TcpClient client = new() { NoDelay = true };
    private readonly Channel<byte[]> outgoing = Channel.CreateBounded<byte[]>(256);
    private readonly CancellationTokenSource lifetime = new();
    private readonly bool[,] held = new bool[16,128];
    internal PianoMix Mix { get; private set; } = null!;

    internal async Task Connect(IPAddress address, string code, CancellationToken cancel, int port = 39474)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        await client.ConnectAsync(address, port, timeout.Token);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"JAM2 {code}\n"), timeout.Token);
        var line = new StringBuilder();
        var one = new byte[1];
        while (line.Length < 24)
        {
            await stream.ReadExactlyAsync(one, timeout.Token);
            if (one[0] == '!') throw new PairingException("Check the eight-digit pairing code on the Quest.");
            if (one[0] == '\n') break;
            line.Append((char)one[0]);
        }
        var parts = line.ToString().Split(' ');
        if (one[0] != '\n' || parts.Length != 2 || parts[0] != "JAM2" ||
            !int.TryParse(parts[1], out int rate) || rate < 8000 || rate > 192000)
            throw new PairingException("The headset returned an unsupported audio format.");
        Mix = new PianoMix(rate);
    }

    internal void Send(byte status, int a = 0, int b = 0)
    {
        if (!outgoing.Writer.TryWrite(new[] { status, (byte)a, (byte)b })) Interrupt();
    }

    internal void Midi(int message)
    {
        int command = message & 0xf0, channel = message & 15;
        int note = (message >> 8) & 127, value = (message >> 16) & 127;
        if (command == 0xb0)
        {
            if (note == 64) Mix.Sustain(channel, value >= 64);
            if (note == 120 || note == 123) ResetChannel(channel);
            return;
        }
        if (command != 0x80 && command != 0x90) return;
        bool down = command == 0x90 && value > 0;
        Mix.Note(channel, note, down ? value : 0);
        if (down) { held[channel,note] = true; Send(0x90, note, value); }
        else Release(channel, note);
    }

    private void Release(int channel, int note)
    {
        if (!held[channel,note]) return;
        held[channel,note] = false;
        for (int c = 0; c < 16; c++) if (held[c,note]) return;
        Send(0x80, note);
    }

    private void ResetChannel(int channel)
    {
        Mix.ResetChannel(channel);
        for (int n = 0; n < 128; n++) Release(channel, n);
    }

    internal void KeyboardChanged(bool present)
    {
        for (int c = 0; c < 16; c++) ResetChannel(c);
        Send(0xfe, present ? 1 : 0);
    }

    internal async Task Pump(CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel, lifetime.Token);
        var stream = client.GetStream();
        var writer = Write(stream, stop.Token);
        var reader = Read(stream, stop.Token);
        await Task.WhenAny(writer, reader).ConfigureAwait(false);
        stop.Cancel();
        try { await Task.WhenAll(writer, reader).ConfigureAwait(false); }
        finally { client.Close(); }
    }

    private async Task Write(NetworkStream stream, CancellationToken stop)
    {
        await foreach (var packet in outgoing.Reader.ReadAllAsync(stop).ConfigureAwait(false))
            await stream.WriteAsync(packet, stop).ConfigureAwait(false);
    }

    private async Task Read(NetworkStream stream, CancellationToken stop)
    {
        var packet = new byte[2048];
        while (true)
        {
            await stream.ReadExactlyAsync(packet, stop).ConfigureAwait(false);
            Mix.PushLesson(packet);
        }
    }

    internal void Interrupt() => lifetime.Cancel();
    public void Dispose() { outgoing.Writer.TryComplete(); client.Dispose(); lifetime.Dispose(); }
}
