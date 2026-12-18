using System;
using System.Collections.Generic;

// Cue times are in score beats ahead of the strike. Practice owns grading;
// this cursor can approach the requested note, but cannot advance the lesson.
internal sealed class PianoFallingNotes
{
    internal const float Window = 5f * OdeToJoyScore.Tempo / 60f; // Five seconds of travel at practice tempo.
    internal const float ProjectedTravelSeconds=2f;
    internal static float ProjectedLeadBeats(float beatsPerSecond)=>ProjectedTravelSeconds*beatsPerSecond;
    internal const float DropHeight = 1.7f; // Metres above the rear landing on each key.
    private const float TailMetresPerBeat = .045f;
    private const float KeyLightBeats = 3f;
    internal struct Cue
    {
        internal int Midi, Order;
        internal float StartBeat, EntranceWindow;
        internal bool Bass, ShowLanding, StrikeCue;
        internal float Bottom, Top;
        internal float Height => DropHeight * Bottom / Window;
        // Travel spans the overhead lane. Duration has a shorter scale so a held
        // bass note stays legible beside a series of short melody notes.
        internal float TailHeight => Math.Min(DropHeight, Height + TailMetresPerBeat * (Top - Bottom));
        internal float Approach => Math.Max(0f, 1f - Bottom / KeyLightBeats);
    }
    internal readonly List<Cue> Visible = new List<Cue>(12);
    private readonly Cue[] nearest = new Cue[128];
    internal bool TryLanding(int note, out Cue cue)
    {
        cue = nearest[note];
        return cue.Top > cue.Bottom;
    }
    private readonly Cue[] nextAttack = new Cue[128];
    internal bool TryNextAttack(int note, out Cue cue)
    {
        cue = nextAttack[note];
        return cue.Order == 1;
    }

    private int run = -1;
    private float practiceBeat, strikeWindowBeats;

    private float openingBeat, openingLead, openingEnd;
    private bool showEntrance;
    private void SetOpening(float firstBeat,float lead,float nearWindow)
    {
        openingBeat=firstBeat;
        openingLead=lead;
        openingEnd=firstBeat+nearWindow;
    }

    private DateTime lastGuidedFrame;
    private float guidedBeat;
    internal float ProjectedWindow { get; private set; }

    private float GuidedBeat(PianoPractice music, DateTime now)
    {
        float target = music.GuidedCursor(now);
        float targetWindow = ProjectedLeadBeats(music.BeatsPerSecond);
        if (lastGuidedFrame == default || music.MenuOpen)
        {
            guidedBeat = target;
            ProjectedWindow = targetWindow;
        }
        else
        {
            // An early chord can shift the grading clock forward by several beats.
            // Keep cue travel continuous, then ease back to the score's pace.
            float seconds = Math.Max(0f, (float)(now - lastGuidedFrame).TotalSeconds);
            float stride = seconds * music.BeatsPerSecond;
            float gap = Math.Max(0f, target - guidedBeat - stride);
            float catchUp = Math.Min(stride, gap * (1f - (float)Math.Exp(-seconds * 8f)));
            float nextBeat = Math.Max(guidedBeat, Math.Min(target, guidedBeat + stride + catchUp));

            // A visible tip is (onset - guidedBeat) / ProjectedWindow up the lane.
            // Shrink the window more slowly than the notes approach, so its far
            // edge never overtakes an airborne note, including while waiting.
            float windowStep = .5f * (nextBeat - guidedBeat);
            ProjectedWindow += Math.Clamp(targetWindow - ProjectedWindow, -windowStep, windowStep);
            guidedBeat = nextBeat;
        }
        lastGuidedFrame = music.MenuOpen ? default : now;
        return guidedBeat;
    }

    internal void Update(PianoPractice music, float elapsed, DateTime? frameTime=null)
    {
        strikeWindowBeats=.12f*music.BeatsPerSecond;
        if (!music.GuidedMastery || music.PreviewBeat >= 0)
            ProjectedWindow = ProjectedLeadBeats(music.BeatsPerSecond);
        UpdateVisible(music, elapsed, frameTime ?? DateTime.UtcNow);
        Array.Clear(nextAttack, 0, nextAttack.Length);
        foreach (var cue in Visible)
            if (cue.Order == 1) nextAttack[cue.Midi] = cue;
    }

    private void UpdateVisible(PianoPractice music, float elapsed, DateTime now)
    {
        Visible.Clear();
        Array.Clear(nearest, 0, nearest.Length);
        if (!music.IsPracticing || music.IsAuroraLesson || music.Flight!=null) { run = -1; return; }
        showEntrance=music.PreviewBeat<0;
        if(music.Phrase!=null)
        {
            var phrase=music.Phrase;
            if(!phrase.Written || music.MenuOpen)return;
            SetOpening(phrase.Offset(0),ProjectedWindow+phrase.Offset(0),ProjectedWindow);
            float cursor=phrase.Cursor(now,music.BeatsPerSecond);
            for(int i=0;i<phrase.Count;i++)
            {
                float start=phrase.Offset(i);
                if(start>cursor+Window)continue;
                Add(phrase.Pitch(i),false,start,start+.24f,cursor,true);
                if(phrase.Octaves)Add(phrase.Pitch(i)-12,true,start,start+.24f,cursor,true);
            }
            MarkOrder(Visible,cursor);
            return;
        }
        if(music.Sections!=null)
        {
            var section=music.Sections;
            if(!section.Running || section.HideKeyCues)return;
            SetOpening(section.Current.FirstAttack,section.OpeningLead,ProjectedWindow);
            float cursor=section.Beat;
            void ShowLevel(PianoSectionPractice.Level level,float offset)
            {
                foreach(var e in level.Events)
                {
                    if(e.At+offset>cursor+Window || e.End+offset<=cursor)continue;
                    foreach(int note in e.Notes)
                        Add(note,e.Left,e.At+offset,Math.Min(e.End,level.End)+offset,cursor,true);
                }
            }
            ShowLevel(section.Current,0);
            if (section.Continuous && cursor+Window>=section.Current.End && section.UpcomingIndex<section.Levels.Length)
            {
                var next=section.UpcomingLevel;
                ShowLevel(next,section.Current.End-next.Start);
            }
            MarkOrder(Visible,cursor);
            return;
        }
        int step = music.StepIndex, end = music.StepCount;
        float onset = music.BeatAt(step);
        if (music.RunId != run)
        {
            run = music.RunId;
            lastGuidedFrame = default;
            SetOpening(onset,music.GuidedMastery ? music.OpeningLead : Window,ProjectedLeadBeats(music.BeatsPerSecond));
            practiceBeat = onset - Window;
        }

        float beat;
        int bar = music.CurrentBar;
        float preview = music.PreviewBeat;
        if (preview >= 0)
        {
            lastGuidedFrame = default;
            var measure = OdeToJoyScore.Bars[bar];
            beat = 4*bar + preview;
            step = measure.Start;
            end = step+measure.Notes.Length;
            while (step+1 < end && music.BeatAt(step+1) <= beat) step++;
        }
        else if (music.GuidedMastery)
            beat=GuidedBeat(music, now);
        else
        {
            // An early correct press lands its cue immediately. A press and release
            // between rendered frames is accounted for by the previous step's onset.
            if (step > 0) practiceBeat = Math.Max(practiceBeat, music.BeatAt(step-1));
            float limit = onset;
            if (music.TargetAccepted)
            {
                practiceBeat = Math.Max(practiceBeat,onset);
                limit = music.BeatAt(step+1);
            }
            practiceBeat = Math.Min(limit, practiceBeat + Math.Max(0,elapsed) * music.BeatsPerSecond);
            if (limit-practiceBeat<.00001f) practiceBeat=limit;
            beat = practiceBeat;
            if (!music.MenuOpen)
                music.TrackLanding(Math.Max(0,onset-beat)/music.BeatsPerSecond, now);
        }

        music.Pulse(beat,elapsed);
        if (music.IsChordLesson)
        {
            // Sustained voices can start before the current attack checkpoint.
            var current = music.ChordPassage;
            for (int j=Array.IndexOf(music.ChordPassages,current); j<=music.LastPassage; j++)
            {
                var passage = music.ChordPassages[j];
                if (passage.StartBeat > beat + Window) break;
                for (int k=passage.FirstSoundingOrFuture(beat-passage.StartBeat); k<passage.Events.Length; k++)
                {
                    var group = passage.Events[k];
                    float start = passage.StartBeat + group.At;
                    float finish = passage.StartBeat + group.End;
                    if (start > beat + Window) break;
                    if (finish <= beat) continue;
                    // Pedalled bass may still sound while the hands travel to the new chord.
                    if (music.ExerciseIndex==PianoPractice.RachmaninoffPrelude && start<onset && beat>=start) continue;
                    foreach (int note in group.Notes) Add(note,group.Left,start,finish,beat,start<=onset && finish>onset);
                }
            }
            MarkOrder(Visible,beat);
            return;
        }
        if (music.IsOdeLesson && preview < 0)
        {
            // A released early melody note can still be travelling to its key.
            while (step > 0 && music.BeatAt(step-1) > beat) step--;
            while (bar > 0 && 4*(bar-1) > beat) bar--;
        }
        for (int i=step; i<end && music.BeatAt(i)<=beat+Window; i++)
            Add(music.NoteAt(i), false, music.BeatAt(i), music.BeatAt(i+1), beat, i==step);
        if (music.IsTwoHandLesson)
        {
            int lastBar = preview >= 0 ? bar+1 : OdeToJoyScore.Bars.Length;
            for (int i=bar; i<lastBar && 4*i<=beat+Window; i++)
                Add(OdeToJoyScore.Bars[i].Bass, true, 4*i, 4*(i+1), beat, i==bar);
        }
        MarkOrder(Visible,beat);
    }

    // Rank attacks across both hands in score time. A sustained note can have
    // the same visible bottom as a new attack, but it must never take its place.
    internal static void MarkOrder(List<Cue> cues,float beat)
    {
        const float epsilon=.00001f;
        float previous=float.NegativeInfinity;
        float limit=beat+2;
        for(int rank=1;rank<=3;rank++)
        {
            float next=float.PositiveInfinity;
            foreach(var cue in cues)
                if(cue.StartBeat>=beat-epsilon && cue.StartBeat>previous+epsilon && cue.StartBeat<=limit+epsilon)
                    next=Math.Min(next,cue.StartBeat);
            if(float.IsPositiveInfinity(next)) break;
            for(int i=0;i<cues.Count;i++)
            {
                var cue=cues[i];
                if(Math.Abs(cue.StartBeat-next)>epsilon) continue;
                cue.Order=rank;
                cues[i]=cue;
            }
            previous=next;
            limit=next+.5f;
        }
    }

    private void Add(int note, bool bass, float start, float end, float beat, bool showLanding)
    {
        float bottom = Math.Max(0,start-beat);
        // Leave daylight between successive attacks on the same key.
        float top = end-beat-Math.Min(.08f,(end-start)*.2f);
        if (top-bottom < .012f) return;
        var cue = new Cue { Midi=note, StartBeat=start, Bass=bass, ShowLanding=showLanding, StrikeCue=beat>=start && beat-start<strikeWindowBeats, Bottom=bottom, Top=top };
        if (showEntrance && start>=openingBeat && start<=openingEnd && openingLead>0)
            cue.EntranceWindow=Math.Min(Window,openingLead+start-openingBeat);
        Visible.Add(cue);
        // Repeated attacks share a physical key. The nearest attack drives its light.
        var prior = nearest[note];
        if (prior.Top == 0 || bottom < prior.Bottom || (bottom == prior.Bottom && bass))
            nearest[note] = cue;
    }
}
