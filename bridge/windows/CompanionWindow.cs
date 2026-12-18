using System.Net;
using System.Net.Sockets;
using NAudio.CoreAudioApi;
using NAudio.Midi;
using NAudio.Wave;

namespace JamPiano.Windows;

internal sealed class CompanionWindow : Form
{
    private readonly TextBox host = new() { PlaceholderText = "192.168.1.42" };
    private readonly TextBox pin = new() { MaxLength = 8, UseSystemPasswordChar = true };
    private readonly ComboBox devices = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Label status = new() { Text = "Disconnected", AutoSize = true };
    private readonly Label input = new() { AutoSize = true };
    private readonly Button connect = new() { Text = "Connect", AutoSize = true };
    private readonly Button disconnect = new() { Text = "Disconnect", AutoSize = true, Enabled = false };
    private readonly System.Windows.Forms.Timer poll = new() { Interval = 1500 };
    private readonly MMDeviceEnumerator outputs = new();
    private MidiIn? keyboard;
    private string[] names = Array.Empty<string>();
    private bool refreshing;
    private CancellationTokenSource? connection;
    private QuestLink? active;
    private string? endpoint;

    internal CompanionWindow()
    {
        Text = "Jam Piano · Windows headphones";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var layout = new TableLayoutPanel { AutoSize = true, Padding = new Padding(18), ColumnCount = 2 };
        Controls.Add(layout);
        void Across(Control c)
        {
            int row = layout.RowCount++;
            layout.Controls.Add(c, 0, row);
            layout.SetColumnSpan(c, 2);
        }
        void Field(string label, Control c)
        {
            int row = layout.RowCount++;
            layout.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            c.Width = 290;
            layout.Controls.Add(c, 1, row);
        }
        Across(new Label { AutoSize = true, MaximumSize = new Size(425, 0), Text =
            "Plug your MIDI keyboard into this PC and select your headphones in Windows Sound settings. On Quest, choose Settings → Piano connection → Keyboard on computer." });
        Field("Quest Wi-Fi address", host);
        Field("Pairing code", pin);
        Field("MIDI keyboard", devices);
        Across(input);
        var buttons = new FlowLayoutPanel { AutoSize = true };
        buttons.Controls.AddRange(new Control[] { connect, disconnect });
        Across(buttons);
        status.MaximumSize = new Size(425, 0);
        Across(status);
        AcceptButton = connect;
        connect.Click += async (_, _) => await Connect();
        disconnect.Click += (_, _) => connection?.Cancel();
        devices.SelectedIndexChanged += (_, _) => { if (!refreshing) OpenKeyboard(); };
        poll.Tick += (_, _) => Poll();
        Shown += (_, _) => { Poll(); poll.Start(); };
    }

    private void Poll()
    {
        try
        {
            var current = Enumerable.Range(0, MidiIn.NumberOfDevices)
                .Select(i => MidiIn.DeviceInfo(i).ProductName).ToArray();
            if (!current.SequenceEqual(names))
            {
                string? selected = devices.SelectedItem as string;
                refreshing = true;
                names = current;
                devices.Items.Clear();
                devices.Items.AddRange(names);
                if (names.Length > 0) devices.SelectedIndex = Math.Max(0, Array.IndexOf(names, selected));
                refreshing = false;
                OpenKeyboard();
            }
            else if (keyboard == null) OpenKeyboard();
        }
        catch (Exception ex) { refreshing = false; input.Text = "MIDI unavailable · " + ex.Message; }

        if (active == null) return;
        active.Send(0xf9);
        try
        {
            using var device = outputs.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (device.ID != endpoint) active.Interrupt();
        }
        catch (Exception) { active.Interrupt(); }
    }

    private void CloseKeyboard()
    {
        var old = keyboard;
        keyboard = null;
        if (old == null) return;
        active?.KeyboardChanged(false);
        old.MessageReceived -= OnMidi;
        old.Dispose();
    }

    private void OpenKeyboard()
    {
        CloseKeyboard();
        if (devices.SelectedIndex < 0) { input.Text = "Plug in a USB MIDI keyboard."; return; }
        try
        {
            keyboard = new MidiIn(devices.SelectedIndex);
            keyboard.MessageReceived += OnMidi;
            keyboard.Start();
            active?.KeyboardChanged(true);
            input.Text = "Keyboard ready";
        }
        catch (Exception)
        {
            CloseKeyboard();
            input.Text = "Keyboard unavailable · close other MIDI apps or select another input.";
        }
    }

    private void OnMidi(object? sender, MidiInMessageEventArgs e)
    {
        var session = Volatile.Read(ref active);
        if (session == null) return;
        int message = e.RawMessage;
        try
        {
            BeginInvoke((Action)(() =>
            {
                if (sender == keyboard && session == active) session.Midi(message);
            }));
        }
        catch (InvalidOperationException) { /* Window closed during MIDI delivery. */ }
    }

    private async Task Connect()
    {
        if (connection != null) return;
        string text = host.Text.Trim(), code = pin.Text;
        if (!IPAddress.TryParse(text, out var address) || address.AddressFamily != AddressFamily.InterNetwork ||
            text.Split('.').Length != 4 || code.Length != 8 || code.Any(c => c < '0' || c > '9'))
        {
            status.Text = "Enter the Quest Wi-Fi address and eight-digit code shown in Jam.";
            return;
        }
        using var run = new CancellationTokenSource();
        connection = run;
        connect.Enabled = host.Enabled = pin.Enabled = false;
        disconnect.Enabled = true;
        try
        {
            while (!run.IsCancellationRequested)
            {
                using var session = new QuestLink();
                try
                {
                    status.Text = "Connecting to Quest…";
                    await session.Connect(address, code, run.Token);
                    using var device = outputs.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    using var player = new WasapiOut(device, AudioClientShareMode.Shared, true, 30);
                    player.Init(session.Mix.ToWaveProvider());
                    player.PlaybackStopped += (_, _) =>
                    {
                        if (active == session) session.Interrupt();
                    };
                    player.Play();
                    endpoint = device.ID;
                    active = session;
                    active.KeyboardChanged(keyboard != null);
                    status.Text = "Connected · " + device.FriendlyName;
                    await session.Pump(run.Token);
                }
                catch (PairingException ex) { status.Text = ex.Message; break; }
                catch (Exception ex) when (!run.IsCancellationRequested)
                {
                    status.Text = "Reconnecting · check Quest Wi-Fi and Windows audio output. " + ex.Message;
                }
                finally { active = null; endpoint = null; }
                await Task.Delay(2000, run.Token);
            }
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested) { }
        catch (Exception) when (run.IsCancellationRequested) { }
        finally
        {
            connection = null;
            if (!IsDisposed)
            {
                if (run.IsCancellationRequested) status.Text = "Disconnected";
                connect.Enabled = host.Enabled = pin.Enabled = true;
                disconnect.Enabled = false;
            }
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        poll.Stop();
        connection?.Cancel();
        CloseKeyboard();
        outputs.Dispose();
        base.OnFormClosing(e);
    }

    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new CompanionWindow());
    }
}
