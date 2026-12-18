using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

// A Mac initiates pairing with the address and session code shown in the headset.
// Handshake lines are ASCII. After acceptance, Quest sends stereo PCM16LE, and
// the Mac sends three-byte note, input-status and heartbeat messages.
internal sealed class PianoMacSession
{
    internal const int Port = 39474;
    internal readonly ConcurrentQueue<(int Packet, DateTime Received)> Messages = new();
    internal volatile PianoMacAudio.Blocks Output;
    internal volatile string Status;
    internal readonly string Code;
    internal int SampleRate => rate;
    private readonly int rate;
    private readonly object gate = new();
    private readonly TcpListener listener;
    private TcpClient peer;
    private volatile bool stopped;

    internal static string NewCode()
    {
        using var rng = RandomNumberGenerator.Create();
        byte[] random = new byte[4];
        rng.GetBytes(random);
        return (BitConverter.ToUInt32(random, 0) % 100000000).ToString("D8");
    }
    internal static string Address()
    {
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up || adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
                if (unicast.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(unicast.Address))
                    return unicast.Address.ToString();
        }
        return "Join Wi-Fi";
    }
    internal PianoMacSession(string code, int rate)
    {
        this.rate = rate;
        Code = code;
        listener = new TcpListener(IPAddress.Any, Port);
        listener.Start(1);
        Status = "Waiting for computer";
        new Thread(Listen) { IsBackground = true, Name = "Jam Mac Wi-Fi" }.Start();
    }
    internal void Stop()
    {
        lock (gate)
        {
            stopped = true;
            listener.Stop();
            peer?.Close();
        }
    }
    private void Listen()
    {
        while (!stopped)
        {
            try
            {
                using var client = listener.AcceptTcpClient();
                lock (gate)
                {
                    if (stopped) return;
                    peer = client;
                }
                Session(client);
            }
            catch (SocketException) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            finally { lock (gate) peer = null; }
        }
    }
    private void Session(TcpClient client)
    {
        client.NoDelay = true;
        client.SendBufferSize = 8192;
        client.SendTimeout = 1500;
        client.ReceiveTimeout = 3000;
        var stream = client.GetStream();
        byte[] hello = Encoding.ASCII.GetBytes("JAM2 " + Code + "\n");
        var received = new byte[hello.Length];
        if (!Read(stream, received)) return;
        int diff = 0;
        for (int i=0; i<hello.Length; i++) diff |= hello[i] ^ received[i];
        if (diff != 0)
        {
            stream.WriteByte((byte)'!');
            Thread.Sleep(250);
            return;
        }
        byte[] reply = Encoding.ASCII.GetBytes("JAM2 " + rate + "\n");
        stream.Write(reply, 0, reply.Length);
        client.ReceiveTimeout = 9000;
        var audio = new PianoMacAudio.Blocks();
        Output = audio;
        Status = "Computer headphones connected";
        var writer = new Thread(() => SendAudio(client, stream, audio)) { IsBackground = true, Name = "Jam lesson audio" };
        writer.Start();
        try
        {
            var packet = new byte[3];
            while (!stopped && Read(stream, packet))
            {
                int type = packet[0];
                if (type == 0xf9) continue;
                if (type != 0x80 && type != 0x90 && type != 0xfe) break;
                if (packet[1] >= 128 || packet[2] >= 128) break;
                Messages.Enqueue(((type << 16) | (packet[1] << 8) | packet[2], DateTime.UtcNow));
            }
        }
        finally
        {
            Output = null;
            client.Close();
            audio.Ready.Set();
            writer.Join();
            Status = "Waiting for computer";
            Messages.Enqueue((0xff0000, DateTime.UtcNow));
        }
    }
    private void SendAudio(TcpClient client, NetworkStream stream, PianoMacAudio.Blocks audio)
    {
        try
        {
            while (!stopped && Output == audio)
            {
                byte[] block = audio.Next;
                if (block == null) { audio.Ready.WaitOne(100); continue; }
                stream.Write(block, 0, block.Length);
                audio.Sent();
            }
        }
        catch (IOException) { client.Close(); }
        catch (SocketException) { client.Close(); }
        catch (ObjectDisposedException) { }
    }
    private static bool Read(Stream stream, byte[] bytes)
    {
        for (int used=0; used < bytes.Length;)
        {
            int n = stream.Read(bytes, used, bytes.Length-used);
            if (n == 0) return false;
            used += n;
        }
        return true;
    }
}
