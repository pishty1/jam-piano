using System;
using System.Collections.Generic;
using UnityEngine;

// The two hand parts share a score clock of 384 ticks per quarter note.
internal static class TwoHandScores
{
    // Mutopia-2013/03/23-511, public domain, Roland Goretzki’s Peters edition.
    // Bars 33–63 play twice with alternate endings.
    internal static class Waltz
    {
        internal static readonly LessonTwoScore.Passage[] Passages = { Load("ChopinBMinorWaltz", "Walzer h-moll") };
    }
    internal static class Prelude
    {
        internal static readonly LessonTwoScore.Passage[] Passages = { Load("RachmaninoffPrelude", "Prelude in C-sharp minor") };
    }

    internal static class Bach
    {
        internal static readonly LessonTwoScore.Passage[] Passages = { Load("BachInvention", "Invention No. 1") };
    }

    internal static class Gnossienne
    {
        internal static readonly LessonTwoScore.Passage[] Passages = { Load("SatieGnossienne", "Gnossienne No. 1") };
    }

    internal static class LargoTheme
    {
        internal static readonly LessonTwoScore.Passage[] Passages = { Load("DvorakLargoTheme", "New World Largo theme") };
    }
    internal static class Minuet
    {
        internal static readonly LessonTwoScore.Passage[] Passages = { Load("PetzoldMinuet", "Minuet in G · first section") };
    }

    internal const int OpeningChoice=-6;
    internal static int OpeningBars(int piece)=>piece switch {
        PianoPractice.BachCPrelude=>4, PianoPractice.ChopinWaltzB150=>16, _=>0
    };
    internal static class APrelude
    {
        internal static readonly LessonTwoScore.Passage[] Passages = { Load("ChopinPreludeOp28No7","Prelude in A major") };
    }
    internal static class CPrelude
    {
        internal static readonly LessonTwoScore.Passage[] Passages = { Load("BachCPrelude","Prelude in C major") };
        internal static readonly LessonTwoScore.Passage[] Opening = {
            FirstBars(Passages[0],OpeningBars(PianoPractice.BachCPrelude)*4)
        };
    }
    internal static class AWaltz
    {
        internal static readonly LessonTwoScore.Passage[] Passages = { Load("ChopinWaltzB150","Waltz in A minor") };
        internal static readonly LessonTwoScore.Passage[] Opening = {
            FirstBars(Passages[0],1+OpeningBars(PianoPractice.ChopinWaltzB150)*3)
        };
    }

    private static LessonTwoScore.Passage FirstBars(LessonTwoScore.Passage full,int endBeat)
    {
        // Both excerpts end at a release in the full score.
        var events=Array.FindAll(full.Events,e=>e.At<endBeat);
        return Passage(full.Name,events);
    }
    private static LessonTwoScore.Passage Passage(string title,LessonTwoScore.NoteEvent[] events)=>
        new LessonTwoScore.Passage(title,new[] {new LessonTwoScore.Change(0,"Two hands")},events);

    private static LessonTwoScore.Passage Load(string resource, string title)
    {
        var score = Resources.Load<TextAsset>(resource);
        var events = new List<LessonTwoScore.NoteEvent>();
        foreach (string row in score.text.Split(new[] {'\n'}, StringSplitOptions.RemoveEmptyEntries))
        {
            if (row.StartsWith("#")) continue;
            int[] fields = Array.ConvertAll(row.Split(' '), int.Parse);
            events.Add(LessonTwoScore.NoteEvent.FromTicks(fields[0], fields[1],
                fields[2] == 1, fields[3..]));
        }
        return Passage(title,events.ToArray());
    }
}
