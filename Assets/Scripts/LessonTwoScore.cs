using System;
using System.Collections.Generic;
using System.Linq;

// Times in the exported score are practice beats relative to each passage.
internal static partial class LessonTwoScore
{
    internal sealed class NoteEvent
    {
        internal readonly float At, End;
        internal readonly bool Left;
        internal readonly int[] Notes;
        internal NoteEvent(float at, float length, bool left, params int[] notes)
            : this(left, notes, at, at + length) { }

        private NoteEvent(bool left, int[] notes, float at, float end)
        { At = at; End = end; Left = left; Notes = notes; }

        internal static NoteEvent FromTicks(int start, int duration, bool left, int[] notes)
        {
            // Adjacent notes must share the same float at their tick boundary.
            return new NoteEvent(left, notes, start/384f, (start+duration)/384f);
        }
    }

    internal sealed class Change
    {
        internal readonly float At;
        internal readonly string Name;
        internal Change(float at, string name) { At = at; Name = name; }
    }

    internal sealed class Step
    {
        internal readonly float Beat;
        internal readonly int[] Left, Right, Strike;
        internal readonly string Chord, Prompt;
        internal Step(float at, List<NoteEvent> held, Change[] chart)
        {
            Beat = at;
            Chord = chart.Last(c => c.At <= at).Name;
            int[] Notes(IEnumerable<NoteEvent> rows) => rows.SelectMany(e => e.Notes).Distinct().OrderBy(n => n).ToArray();
            Left = Notes(held.Where(e => e.Left));
            Right = Notes(held.Where(e => !e.Left));
            Strike = Notes(held.Where(e => e.At == at));
            Prompt = "Play " + string.Join(" + ", Strike.Select(PianoPractice.NoteName));
        }
        internal int Hand(int note) => Array.IndexOf(Left,note) >= 0 ? 1 : Array.IndexOf(Right,note) >= 0 ? 2 : 0;
    }

    internal sealed class Passage
    {
        internal readonly string Name;
        internal readonly NoteEvent[] Events;
        private readonly float[] latestEnds;
        internal readonly Step[] Steps;
        internal readonly float Length;
        internal int FirstStep;
        internal float StartBeat;
        internal Passage(string name, Change[] chart, NoteEvent[] events)
        {
            Name = name;
            Events = events.OrderBy(e => e.At).ToArray();
            latestEnds = new float[Events.Length];
            var held = new List<NoteEvent>();
            var steps = new List<Step>();
            float end = 0;
            for (int i = 0; i < Events.Length;)
            {
                float at = Events[i].At;
                held.RemoveAll(e => e.End <= at);
                do
                {
                    var note = Events[i];
                    end = Math.Max(end, note.End);
                    latestEnds[i++] = end;
                    if (note.End > at) held.Add(note);
                } while (i < Events.Length && Events[i].At == at);
                steps.Add(new Step(at, held, chart));
            }
            Steps = steps.ToArray();
            Length = end;
        }

        // A sustained voice can start before several shorter, already-ended notes.
        internal int FirstSoundingOrFuture(float beat)
        {
            int lo = 0, hi = latestEnds.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (latestEnds[mid] <= beat) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }
    }

    internal static readonly int Count;
    internal static readonly float EndBeat;
    static LessonTwoScore()
    {
        int count = 0;
        float beat = 0;
        foreach (var p in Passages)
        {
            p.FirstStep = count;
            p.StartBeat = beat;
            count += p.Steps.Length;
            beat += p.Length;
        }
        Count = count;
        EndBeat = beat;
    }
    internal static Passage At(int absoluteStep)
    {
        for (int i = Passages.Length - 1; i > 0; i--)
            if (absoluteStep >= Passages[i].FirstStep) return Passages[i];
        return Passages[0];
    }
}
