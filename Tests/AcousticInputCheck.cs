#if TUTORIAL_HOST
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

// The microphone supplies PCM. Windowing, note transitions and lesson input are
// production code, including reads across the end of the microphone's ring.
namespace UnityEngine
{
    public static class Microphone
    {
        private static readonly string[] Devices = { "Test microphone" };
        public static bool Available = true;
        public static string[] devices => Available ? Devices : Array.Empty<string>();
        public static AudioClip Buffer;
        public static AudioClip Playback;
        private static int playbackFrame;
        public static void Echo(AudioClip clip) { Playback = clip; playbackFrame = 0; }
        private static int cursor;
        public static void GetDeviceCaps(string device, out int min, out int max) { min = max = 48000; }
        public static AudioClip Start(string device, bool loop, int seconds, int rate)
        {
            cursor = 0;
            Buffer = AudioClip.Create("Microphone", seconds * rate, 2, rate, false);
            Buffer.Samples = new float[Buffer.samples * 2];
            return Buffer;
        }
        public static int GetPosition(string device) => cursor;
        public static void End(string device) { Buffer = null; }
        public static void Feed(double start, params int[] notes)
        {
            for (int frame = 0; frame < 960; frame++)
            {
                double t = start + frame / 48000.0, sample = 0;
                foreach (int note in notes)
                {
                    double phase = 2 * Math.PI * 440 * Math.Pow(2, (note - 69) / 12.0) * t;
                    sample += .07 * Math.Sin(phase) + .03 * Math.Sin(2 * phase) + .016 * Math.Sin(3 * phase);
                }
                if (Playback != null)
                {
                    int index = (int)((long)playbackFrame++ * Playback.frequency / 48000);
                    if (index < Playback.samples) sample += .3f * Playback.Samples[index];
                    else Playback = null;
                }
                Buffer.Samples[cursor * 2] = (float)sample;
                Buffer.Samples[cursor * 2 + 1] = (float)(sample * .8);
                cursor = (cursor + 1) % Buffer.samples;
            }
        }
    }
}

internal static class AcousticInputCheck
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    internal static void Run()
    {
        AcousticDetectorCheck.Main();
        CheckRepeatedStrike();
        var p = new PianoPractice();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(PianoPractice).GetMethod("Awake", flags).Invoke(p, null);
        // Keep the USB test independent of the developer network bridge.
        typeof(PianoPractice).GetField("bridgePort", flags).SetValue(p, 0);
        var poll = typeof(PianoPractice).GetMethod("PollAcoustic", flags);
        var pause = typeof(PianoPractice).GetMethod("OnApplicationPause", flags);
        var origin = DateTime.UtcNow;
        float previousTime = Time.unscaledTime;
        int frames = 0;
        void Step(params int[] notes)
        {
            if (Microphone.Buffer != null) Microphone.Feed(frames * .02, notes);
            frames++;
            Time.unscaledTime = frames * .02f;
            poll.Invoke(p, new object[] { origin.AddMilliseconds(20 * frames) });
        }
        void Play(int hops, params int[] chord) { for (int i = 0; i < hops; i++) Step(chord); }
        var attacks = new List<int>();
        p.MidiNotePressed += attacks.Add;
        p.SetConnection(PianoPractice.PianoConnection.Acoustic);
        int hintsRead = 0;
        p.ReadFingerHints = keys => { hintsRead++; keys[60] = true; };
        Play(12);
        Check(p.HasMidiInput && hintsRead > 0 && attacks.Count == 0, "Silent tracked finger emitted an acoustic note");
        var click = typeof(PianoPractice).GetMethod("PlayLocalClick", flags);
        var speaker = (AudioSource)typeof(PianoPractice).GetField("speaker", flags).GetValue(p);
        for (int i = 0; i < 4; i++)
        {
            click.Invoke(p, new object[] { i == 0 });
            Microphone.Echo(speaker.LastClip);
            Play(20);
        }
        Check(attacks.Count == 0, "Hearing its own metronome registered a piano note");
        Play(10, 48, 60, 64);
        Check(p.IsHeld(48) && p.IsHeld(60) && p.IsHeld(64) && attacks.Count == 3,
            "Expected C3, C4 and E4 attacks, heard " + string.Join(",", attacks));
        Play(96, 48, 60, 64);
        Check(attacks.Count == 3, "Held chord retriggered across a microphone ring wrap");
        Play(12);
        Check(!p.HasHeldNotes, "Released acoustic chord remained held");
        Check(!AudioSource.All.Exists(s => s.isPlaying && s.clip?.Name?.StartsWith("MIDI piano ") == true), "Microphone input echoed MIDI synth");
        p.StartExercise(PianoPractice.TwoHandOde);
        p.HearCurrentBar();
        Play(10, 48, 64);
        Check(!p.HasHeldNotes && p.StepIndex == 0, "The built-in bar preview played the lesson by itself");
        p.StartExercise(PianoPractice.AuroraScales);
        Play(12);
        Play(10, 60);
        Check(p.StepIndex == 1 && p.LastPlayedNote == 60, "Acoustic C4 did not advance the scale lesson");
        pause.Invoke(p, new object[] { true });
        Check(Microphone.Buffer == null && !p.HasHeldNotes && !p.HasMidiInput, "Pausing left acoustic input active");
        pause.Invoke(p, new object[] { false });
        Play(12);
        Play(10, 62);
        Check(p.StepIndex == 2, "Resumed microphone failed to advance D4");
        p.SetConnection(PianoPractice.PianoConnection.Usb);
        Check(Microphone.Buffer == null && !p.HasHeldNotes, "Switching to USB left the microphone open");
        Time.unscaledTime = previousTime;
        Console.WriteLine("Acoustic microphone to lesson: silence, chord, ring wrap, release, scale steps, resume and switching passed.");
    }

    private static void CheckRepeatedStrike()
    {
        var notes = new PianoAcousticNotes();
        int presses = 0, lifts = 0;
        var spectrum = new float[128];
        var time = DateTime.UtcNow;
        foreach (float level in new[] { .2f, .22f, .2f, .15f, .11f, .07f, .06f, .17f, .2f, .19f, 0, 0, 0, 0 })
        {
            time = time.AddMilliseconds(20);
            spectrum[60] = level;
            notes.Update(spectrum, time, (n,v,t) => presses++, (n,t) => lifts++);
        }
        Check(presses == 2 && lifts == 2, "A second strike on a decaying string should replay then release the key");
    }
}
#endif
