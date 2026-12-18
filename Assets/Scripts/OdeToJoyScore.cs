using System;
using System.Collections.Generic;
using UnityEngine;

// Beethoven's 16-bar theme, transposed to C from the Mutopia Ode to Joy score.
// Durations are eighth notes. The single bass note per bar is Jam's beginner arrangement.
internal static class OdeToJoyScore
{
    internal const int Tempo = 72;

    internal sealed class Bar
    {
        internal int Start { get; private set; }
        internal readonly int Bass;
        internal readonly int[] Notes, Eighths;
        internal readonly string Phrase, Hint;

        internal Bar(int bass, int[] notes, int[] eighths, string hint)
        {
            Bass = bass;
            Notes = notes;
            Eighths = eighths;
            Hint = hint;
            Phrase = string.Join(" ", Array.ConvertAll(notes, n => PianoPractice.NoteName(n)[0].ToString()));
        }

        internal void AppendTo(List<int> melody)
        {
            Start = melody.Count;
            melody.AddRange(Notes);
        }
    }

    private static readonly int[] opening = {64,64,65,67}, descent = {67,65,64,62}, climb = {60,60,62,64};
    private static readonly int[] quarters = {2,2,2,2}, dotted = {3,1,4}, quickPair = {2,1,1,2,2};
    private static readonly int[] ending = {62,60,60};

    internal static readonly Bar[] Bars = {
        new Bar(48,opening,quarters,"Place your right thumb on middle C (C4), one finger per white key."),
        new Bar(55,descent,quarters,"Repeat G, then come down one white key at a time."),
        new Bar(48,climb,quarters,"Play C twice with your thumb, then climb to D and E."),
        new Bar(55,new[]{64,62,62},dotted,"Play E on 1, a short D on the “and” of 2, then D on 3. Hold through 4."),
        new Bar(48,opening,quarters,"The opening returns. Play each E separately."),
        new Bar(55,descent,quarters,"Hold the left G while the right hand walks down."),
        new Bar(53,climb,quarters,"Keep your right thumb on C as the bass moves to F."),
        new Bar(48,ending,dotted,"Play the short C on the “and” of 2. Play C again on beat 3."),
        new Bar(55,new[]{62,62,64,60},quarters,"The middle phrase starts with two Ds."),
        new Bar(48,new[]{62,64,65,64,60},quickPair,"Play E and F on beat 2 and its “and”. Land on E on beat 3."),
        new Bar(55,new[]{62,64,65,64,62},quickPair,"Repeat the quick E and F. This time the bar ends on D."),
        new Bar(50,new[]{60,62,55},new[]{2,2,4},"After D, move your right thumb down to G below middle C for two beats."),
        new Bar(48,opening,quarters,"Return your right middle finger to E for the last phrase."),
        new Bar(55,descent,quarters,"Keep the right-hand notes even as you descend."),
        new Bar(53,climb,quarters,"Hold F with your left hand and begin the climb on middle C."),
        new Bar(48,ending,dotted,"Land on C with both hands. Let the last melody note ring for two beats.")
    };
    internal static readonly int[] FullMelody, StartEighths;

    static OdeToJoyScore()
    {
        var notes = new List<int>();
        foreach (var bar in Bars) bar.AppendTo(notes);
        FullMelody = notes.ToArray();
        StartEighths = new int[FullMelody.Length + 1];
        foreach (var bar in Bars)
            for (int i=0; i<bar.Eighths.Length; i++)
            {
                int step = bar.Start+i;
                StartEighths[step+1] = StartEighths[step] + bar.Eighths[i];
            }
    }

    internal static LessonTwoScore.NoteEvent[] DrillEvents()
    {
        var events=new List<LessonTwoScore.NoteEvent>();
        foreach (var bar in Bars)
        {
            events.Add(new LessonTwoScore.NoteEvent(StartEighths[bar.Start]*.5f,4,true,bar.Bass));
            for (int i=0;i<bar.Notes.Length;i++)
                events.Add(new LessonTwoScore.NoteEvent(StartEighths[bar.Start+i]*.5f,bar.Eighths[i]*.5f,false,bar.Notes[i]));
        }
        return events.ToArray();
    }

    internal static string RightFinger(int note)
    {
        switch (note)
        {
            case 55: case 60: return "thumb";
            case 62: return "index finger";
            case 64: return "middle finger";
            case 65: return "ring finger";
            case 67: return "little finger";
            default: throw new ArgumentOutOfRangeException(nameof(note));
        }
    }

    internal static string LeftFinger(int note)
    {
        switch (note)
        {
            case 48: return "little finger";
            case 50: return "ring finger";
            case 53: return "index finger";
            case 55: return "thumb";
            default: throw new ArgumentOutOfRangeException(nameof(note));
        }
    }

    internal static AudioClip Preview(int index, bool bothHands, int tempoPercent = 100)
    {
        const int rate = 24000;
        int halfBeat = (int)Math.Round(rate * 3000.0 / (Tempo * tempoPercent));
        var bar = Bars[index];
        var samples = new float[8 * halfBeat];
        if (bothHands) AddNote(bar.Bass, 0, samples.Length, .38f, .90f);
        int start = 0;
        for (int i=0; i<bar.Notes.Length; i++)
        {
            int duration = halfBeat * bar.Eighths[i];
            AddNote(bar.Notes[i], start, duration, bothHands ? .58f : .75f, 2.6f);
            start += duration;
        }
        var clip = AudioClip.Create("Ode to Joy bar " + (index+1), samples.Length, 1, rate, false);
        clip.SetData(samples, 0);
        return clip;

        void AddNote(int note, int from, int duration, float level, float decay)
        {
            int sounding = duration - rate/30;
            float omega = 2f * Mathf.PI * 440f * Mathf.Pow(2f, (note-69)/12f);
            for (int j=0; j<sounding; j++)
            {
                float t = (float)j/rate;
                float envelope = Mathf.Min(1f,t*150f) * Mathf.Exp(-decay*t) * Mathf.Min(1f,(sounding-j)/360f);
                samples[from+j] += level*envelope*(Mathf.Sin(omega*t) + .18f*Mathf.Sin(2f*omega*t));
            }
        }
    }
}
