package local.jam.midi;

import java.util.ArrayList;
import java.util.Arrays;

public final class UsbDecoderCheck {
    public static void main(String[] args) {
        ArrayList<Integer> events = new ArrayList<>();
        JamUsbMidi.Decoder decoder = new JamUsbMidi.Decoder(events::add);
        // Interleaved realtime, split running status, two channels on one pitch,
        // pedal, all notes off, SysEx and a zero-velocity note-on.
        int[][] chunks = {{0x90,60},{99,64,0xf8,88,0x91,60,55},{0x80,60,12,0x81,60,0},
            {0xb0,64,127,0xb1,64,127,0xb0,64,0,0xb1,64,0,0xb0,123,0},
            {0xf0,0x11,0x7d,0xf7,77,91,0x92,72,120,72,0}};
        for (int[] chunk : chunks) {
            byte[] bytes = new byte[chunk.length];
            for (int i=0; i<bytes.length; i++) bytes[i] = (byte)chunk[i];
            decoder.accept(bytes,0,bytes.length);
        }
        if (!events.equals(Arrays.asList(0x903c63,0x904058,0x903c37,0x803c00,0xb0407f,
                0xb04000,0x804000,0x904878,0x804800))) throw new AssertionError(events);
        System.out.println("USB note, chord, release, pedal and reconnect parser checks passed");
    }
}
