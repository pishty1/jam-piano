package local.jam.midi;

import android.content.Context;
import android.media.midi.*;
import android.os.Handler;
import android.os.HandlerThread;
import java.io.IOException;
import java.util.Arrays;

// The MIDI service owns USB enumeration and device access. Only physical USB
// outputs are eligible, so virtual synths and Bluetooth devices cannot loop back.
public final class JamUsbMidi {
    private final MidiManager manager;
    private final HandlerThread thread = new HandlerThread("Jam USB MIDI");
    private final Handler handler;
    private final int[] queue = new int[2048];
    private int read, size;
    private volatile boolean stopped;
    private MidiDeviceInfo selected;
    private MidiDevice device;
    private MidiOutputPort port;
    private final MidiManager.DeviceCallback devices = new MidiManager.DeviceCallback() {
        @Override public void onDeviceAdded(MidiDeviceInfo info) { scan(); }
        @Override public void onDeviceRemoved(MidiDeviceInfo info) {
            if (selected != null && info.getId() == selected.getId()) closeDevice();
            scan();
        }
    };

    public JamUsbMidi(Context context) {
        manager = context.getSystemService(MidiManager.class);
        thread.start();
        handler = new Handler(thread.getLooper());
        handler.post(() -> { if (manager != null && !stopped) {
            manager.registerDeviceCallback(devices, handler);
            scan();
        }});
    }

    private void scan() {
        if (stopped || selected != null) return;
        for (MidiDeviceInfo info : manager.getDevices()) {
            if (info.getType() != MidiDeviceInfo.TYPE_USB || info.getOutputPortCount() == 0) continue;
            selected = info;
            manager.openDevice(info, opened -> {
                if (stopped || selected != info) { close(opened); return; }
                device = opened;
                port = device == null ? null : device.openOutputPort(0);
                if (port == null) {
                    closeDevice();
                    handler.postDelayed(this::scan, 1500);
                    return;
                }
                final MidiOutputPort active = port;
                final Decoder decoder = new Decoder(JamUsbMidi.this::enqueue);
                enqueue(0xfe0100);
                port.connect(new MidiReceiver() {
                    @Override public void onSend(byte[] data, int offset, int count, long timestamp) {
                        synchronized (JamUsbMidi.this) {
                            if (!stopped && port == active) decoder.accept(data, offset, count);
                        }
                    }
                });
            }, handler);
            return;
        }
    }

    private static void close(java.io.Closeable resource) {
        if (resource != null) try { resource.close(); } catch (IOException ignored) { }
    }
    private void closeDevice() {
        final MidiOutputPort previous;
        synchronized (this) {
            previous = port;
            port = null;
            selected = null;
            enqueue(0xff0000);
        }
        close(previous);
        close(device);
        device = null;
    }
    public void stop() {
        stopped = true;
        handler.post(() -> {
            if (manager != null) manager.unregisterDeviceCallback(devices);
            closeDevice();
            thread.quitSafely();
        });
    }
    public synchronized int poll() {
        if (size == 0) return 0;
        int value = queue[read];
        read = (read + 1) % queue.length;
        size--;
        return value;
    }
    private synchronized void enqueue(int value) {
        if (size == queue.length) {
            read = 0;
            size = 1;
            queue[0] = 0xfc0000; // Reset held notes after a stalled render thread.
        }
        queue[(read + size++) % queue.length] = value;
    }

    static final class Decoder {
        private final java.util.function.IntConsumer output;
        private int pedals;
        Decoder(java.util.function.IntConsumer output) { this.output = output; }
        private void enqueue(int packet) { output.accept(packet); }
        private void pedal(int channel, boolean down) {
            int old = pedals;
            pedals = down ? pedals | channel : pedals & ~channel;
            if ((old == 0) != (pedals == 0)) enqueue(0xb04000 | (pedals != 0 ? 127 : 0));
        }
        final int[] channelsDown = new int[128];
        int status, first = -1;
        void accept(byte[] data, int offset, int count) {
            for (int i = offset; i < offset + count; i++) {
                int b = data[i] & 255;
                if (b >= 0xf8) {
                    if (b == 0xff) { Arrays.fill(channelsDown, 0); pedals = 0; enqueue(0xfc0000); }
                    continue;
                }
                if (b >= 128) { status = b < 0xf0 ? b : 0; first = -1; continue; }
                int kind = status & 0xf0;
                if (status == 0 || kind == 0xc0 || kind == 0xd0) continue;
                if (first < 0) { first = b; continue; }
                int key = first, channel = 1 << (status & 15);
                first = -1;
                if (kind == 0x90 && b > 0) {
                    channelsDown[key] |= channel;
                    enqueue(0x900000 | key << 8 | b);
                } else if (kind == 0x80 || kind == 0x90) {
                    lift(key, channel);
                } else if (kind == 0xb0 && (key == 64 || key == 121)) {
                    pedal(channel, key == 64 && b >= 64);
                } else if (kind == 0xb0 && (key == 120 || key == 123)) {
                    pedal(channel, false);
                    for (int n = 0; n < 128; n++) lift(n, channel);
                }
            }
        }
        private void lift(int key, int channel) {
            if ((channelsDown[key] & channel) == 0) return;
            channelsDown[key] &= ~channel;
            if (channelsDown[key] == 0) enqueue(0x800000 | key << 8);
        }
    }
}
