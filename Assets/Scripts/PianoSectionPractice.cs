using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// Score positions use quarter-note beats, including each piece’s pickup.
internal sealed class PianoSectionPractice
{
    internal static bool Supports(int piece) => piece==PianoPractice.ChopinWaltz ||
        piece==PianoPractice.RachmaninoffPrelude || piece==PianoPractice.BachInvention;
    private readonly string firstHint,secondHint;
    internal const int MenuChoice = -2;
    internal const int DrillChoice = -7;
    internal bool Continuous { get; }
    internal bool BlindTests { get; private set; } = true;
    internal int PassCount { get; private set; }
    internal bool LastPassed { get; private set; }
    internal int LastScore { get; private set; }
    internal int NotesHit => hits.Count;
    internal int NotesExpected => expected;
    internal void SetBlindTests(bool enabled)
    {
        BlindTests=enabled;
        if (!enabled && FinalTest) { Pause(); round=Round.Recall; }
    }
    private enum Round { Guided, Recall, Blind }
    private Round round;
    internal bool FinalTest => round==Round.Blind;
    internal bool Recall => round==Round.Recall;
    internal bool HideKeyCues => round!=Round.Guided;
    internal bool QuickRetry { get; private set; }
    internal int CountIn { get; }
    private readonly int pickup, barCount;
    internal readonly struct Level
    {
        internal readonly string Name;
        internal readonly bool Review;
        internal readonly float Start, End, FirstAttack, LastAttack;
        internal readonly LessonTwoScore.NoteEvent[] Events;
        internal readonly float[] Attacks;
        internal readonly int[][] Pitches;
        internal readonly string[] PitchHints;
        internal Level(string name,float start,float end,IEnumerable<LessonTwoScore.NoteEvent> events,bool review=false)
        {
            Review=review; Name=name; Start=start; End=end;
            Events=events.Where(e=>e.At>=start && e.At<end).ToArray();
            FirstAttack=Events.Min(e=>e.At);
            LastAttack=Events.Max(e=>e.At);
            var attacks=Events.GroupBy(e=>e.At).OrderBy(group=>group.Key).ToArray();
            Attacks=attacks.Select(group=>group.Key).ToArray();
            Pitches=attacks.Select(group=>group.SelectMany(e=>e.Notes).Distinct().OrderBy(note=>note).ToArray()).ToArray();
            PitchHints=Pitches.Select(notes=>string.Join(" + ",notes.Select(PianoPractice.NoteName))).ToArray();
        }
    }

    internal Level[] Levels { get; private set; }
    internal int Index { get; private set; }
    internal Level Current => Levels[Index];
    internal float Beat { get; private set; }
    internal bool Running { get; private set; }
    internal string Feedback { get; private set; } = "";
    private readonly HashSet<(float beat,int note)> hits = new(), attempted = new();
    private readonly Dictionary<int,float> lastHit = new();
    private DateTime started;
    private float speed;
    private readonly Dictionary<int,float> earlyFlash=new();
    private readonly Dictionary<int,int> penalties=new();
    private float earlyUntil;
    private int expected,early;
    internal float HitFraction => Continuous ? DrillScore/100f : expected==0 ? 0 : (float)hits.Count/expected;
    internal bool WholePiece => !Continuous && Index==Levels.Length-1;
    internal string LevelLabel => Continuous ? Current.Name : WholePiece ? "Whole piece" : Index<2 ? $"Warm-up {Index+1}/2 · {(Current.Events[0].Left?"Left hand":"Right hand")}" :
        $"Section {1+(Index-2)/4}/{(barCount+3)/4} · Step {1+(Index-2)%4}/{Math.Min(4,barCount-4*((Index-2)/4))}";
    internal string Hint => Continuous ? (Index<Levels.Length && Current.Review ? $"Score {DrillGoal}% across the full review." : $"Score {DrillGoal}% at quarter speed, then at half speed.") : Index switch {
        0 => firstHint,
        1 => secondHint,
        _ => "100% accuracy at full speed"
    };
    internal string LastResult { get; private set; }
    private int recallIndex;
    internal string ProgressLine => Continuous ? (Beat<Current.Start ? $"Count {Math.Ceiling(Current.Start-Beat)} · {DrillGoal}% to pass" : Feedback) : Recall ? (recallIndex<Current.Attacks.Length ? Current.PitchHints[recallIndex] : "Phrase complete")
        : FinalTest && BlindCount>=0 ? (BlindCount==0 ? "GO · play now" : BlindCount.ToString())
        : PreparingRetry ? $"Ready · {LastResult}" : Beat<Current.Start ? $"Count {Math.Ceiling(Current.Start-Beat)} · {LastResult ?? "Goal 100%"}" :
        $"{hits.Count}/{expected} notes · Bar {Bar(Math.Min(Beat,Current.End-.001f))+1} · {AttemptTempo}% speed";
    internal int DrillBar => Bar(Beat)+1;
    internal int BarInTake => DrillBar-Bar(Current.Start);
    internal int BarsInTake => Bar(Current.End-.001f)-Bar(Current.Start)+1;
    internal int BeatInBar => Beat<pickup ? 0 : 1+(int)Math.Floor(Beat-pickup)%CountIn;
    internal string PositionLabel => Beat<Current.Start ? $"Count in · {Math.Ceiling(Current.Start-Beat)}" :
        Beat<pickup ? "Pickup" : $"Bar {DrillBar}  ·  {BarInTake} of {BarsInTake}  ·  Beat {BeatInBar}/{CountIn}";
    internal bool Early(int note)=>Running && earlyFlash.TryGetValue(note,out float until) && Beat<until;
    internal bool WarnEarly=>Running && Beat<earlyUntil;
    private int Bar(float beat)=>Math.Max(0,(int)Math.Floor((beat-pickup)/CountIn));

    internal PianoSectionPractice(int piece=PianoPractice.ChopinWaltz,bool continuous=false)
    {
        LessonTwoScore.Passage score;
        var levels=new List<Level>();
        Continuous=continuous;
        if (continuous)
        {
            CountIn=piece is PianoPractice.PetzoldMinuet or PianoPractice.ChopinAPrelude or PianoPractice.ChopinWaltz or PianoPractice.ChopinWaltzB150 ? 3 : 4;
            pickup=piece is PianoPractice.ChopinAPrelude or PianoPractice.ChopinWaltz or PianoPractice.ChopinWaltzB150 ? 1 :
                piece==PianoPractice.RachmaninoffPrelude ? 2 : 0;
            var events=piece==PianoPractice.TwoHandOde ? OdeToJoyScore.DrillEvents() : PianoPractice.ConcertScore(piece,false)[0].Events;
            float length=events.Max(e=>e.End);
            barCount=(int)Math.Ceiling((length-pickup)/CountIn);
            Level Bars(int first,int last,bool review=false)
            {
                string range=first==last ? $"Bar {first}" : $"Bars {first}–{last}";
                return new Level(review ? range+" · review" : range,first==1 ? 0 : pickup+(first-1)*CountIn,
                    Math.Min(length,pickup+last*CountIn),events,review);
            }
            int nextReviewFromStart=8;
            for (int first=1;first<=barCount;first+=4)
            {
                int last=Math.Min(first+3,barCount);
                levels.Add(Bars(first,Math.Min(first+1,last)));
                if (first+2<=last)
                {
                    levels.Add(Bars(first+2,last));
                    levels.Add(Bars(first,last,true));
                }
                if (first>1 && (last==nextReviewFromStart || last==barCount))
                {
                    levels.Add(Bars(1,last,true));
                    nextReviewFromStart*=2;
                }
            }
            Levels=levels.ToArray();
            Feedback=$"25% speed · {DrillGoal}% to pass";
            return;
        }
        void WarmUp(string name,int start,int end,bool left) =>
            levels.Add(new Level("Warm-up · "+name,start,end,score.Events.Where(e=>e.Left==left)));
        switch(piece)
        {
            case PianoPractice.BachInvention:
                score=TwoHandScores.Bach.Passages[0];
                CountIn=4; pickup=0;
                WarmUp("Right-hand subject",0,2,false);
                WarmUp("Left-hand answer",2,4,true);
                firstHint="Enter just after beat one on middle C. Keep the sixteenths even.";
                secondHint="Echo the same figure one octave lower with your left hand.";
                break;
            case PianoPractice.RachmaninoffPrelude:
                score=TwoHandScores.Prelude.Passages[0];
                CountIn=4; pickup=2;
                WarmUp("Left opening octaves",0,6,true);
                WarmUp("Right chord changes",6,10,false);
                firstHint="Play the left-hand octaves together on A, G♯, then low C♯.";
                secondHint="Play each right-hand chord together and keep counting through the rests.";
                break;
            case PianoPractice.ChopinWaltz:
                score=TwoHandScores.Waltz.Passages[0];
                CountIn=3; pickup=1;
                WarmUp("Left bass to chord",1,4,true);
                WarmUp("Right opening figure",0,4,false);
                firstHint="Left hand: bass on one, chord on two and three.";
                secondHint="Right hand: start on F#5, step up to G5 and return.";
                break;
            default: throw new ArgumentOutOfRangeException(nameof(piece));
        }
        barCount=(int)Math.Ceiling((score.Length-pickup)/CountIn);
        for(int bar=1;bar<=barCount;bar+=4)
        {
            int last=Math.Min(bar+3,barCount);
            for(int end=bar;end<=last;end++)
            {
                string range=end==bar?$"Bar {bar}":$"Bars {bar}–{end} together";
                levels.Add(new Level($"Section {(bar+3)/4} · {range}",bar==1?0:pickup+CountIn*(bar-1),
                    Math.Min(score.Length,pickup+CountIn*end),score.Events));
            }
        }
        levels.Add(new Level("Whole piece",0,score.Length,score.Events));
        Levels=levels.ToArray();
    }

    internal int AttemptTempo { get; private set; }
    internal int NextTempo { get; private set; }
    private float startBeat;
    internal const int PairStartTempo=25, PairPassTempo=50;
    private const int AttemptsBeforeSlowdown=10, TempoStep=10;
    private int failedTakes, recoveryTempo;
    internal bool PreparingRetry => QuickRetry && Beat<Current.FirstAttack;
    private static float CountStep(float bps) => bps<.5f ? .25f : bps<1f ? .5f : 1f;
    internal int BlindCount => Beat<Current.FirstAttack
        ? Math.Min(3,(int)Math.Ceiling((Current.FirstAttack-Beat)/CountStep(speed)))
        : Beat<Current.FirstAttack+.4f*speed ? 0 : -1;
    internal void ChangeTempo() { Pause(); round=Round.Guided; }
    internal float OpeningLead => Current.FirstAttack-StartPosition(speed);
    private float StartPosition(float beatsPerSecond) => Recall ? Current.FirstAttack : FinalTest ? Current.FirstAttack-3*CountStep(beatsPerSecond) : QuickRetry
        ? Current.FirstAttack-PianoFallingNotes.ProjectedLeadBeats(beatsPerSecond) : Math.Min(Current.Start-CountIn,Current.FirstAttack-PianoFallingNotes.ProjectedLeadBeats(beatsPerSecond));

    internal void Begin(DateTime now,float beatsPerSecond,int tempoPercent=100)
    {

        recallIndex=0;
        AttemptTempo=tempoPercent;NextTempo=tempoPercent;
        started=now; speed=beatsPerSecond; startBeat=StartPosition(speed); Beat=startBeat; Running=true;
        boundaryStrikes.Clear();
        ResetScore();
        if (Continuous) UpdateDrillCues();
    }
    private void ResetScore()
    {
        expected=Current.Pitches.Sum(notes=>notes.Length);
        hits.Clear(); attempted.Clear(); lastHit.Clear(); penalties.Clear(); earlyFlash.Clear(); early=0; earlyUntil=float.NegativeInfinity;
    }
    internal void Delay(TimeSpan duration){if(Running)started+=duration;}
    internal void Pause() { Running=false; QuickRetry=false; }
    private float Position(DateTime now) => startBeat+(float)(now-started).TotalSeconds*speed;
    internal Action<float> Performance;

    internal double? Press(int note,DateTime now)
    {
        if (!Running) return null;
        if (Recall)
        {
            if (recallIndex>=Current.Attacks.Length) return null;
            var notes=Current.Pitches[recallIndex];
            float onset=Current.Attacks[recallIndex];
            if (Array.IndexOf(notes,note)<0 || !hits.Add((onset,note)))
            {
                Penalize(Bar(onset));
                Performance?.Invoke(0);
                return null;
            }
            Performance?.Invoke(1);
            foreach (int pitch in notes)
                if (!hits.Contains((onset,pitch))) return null;
            recallIndex++;
            Beat=recallIndex<Current.Attacks.Length ? Current.Attacks[recallIndex] : Current.End;
            return null;
        }
        float beat=Position(now);
        if (beat>Current.End+Window) return null;
        float closest=Window;
        LessonTwoScore.NoteEvent match=null;
        foreach(var e in Current.Events)
        {
            float delta=Math.Abs(beat-e.At);
            if(delta<=closest && Array.IndexOf(e.Notes,note)>=0 && !attempted.Contains((e.At,note)))
            { match=e; closest=delta; }
        }
        if (Continuous && Current.End-beat<=Window && UpcomingIndex<Levels.Length)
        {
            var next=UpcomingLevel;
            double offsetSeconds=(beat-Current.End+next.Start-next.FirstAttack)/speed;
            if (Math.Abs(offsetSeconds)<=PianoPractice.OnTimeSeconds && Math.Abs(offsetSeconds)*speed<closest &&
                Array.IndexOf(next.Pitches[0],note)>=0)
            {
                boundaryStrikes.Add((UpcomingIndex,note,now));
                return offsetSeconds;
            }
        }
        if(match==null)
        {
            Performance?.Invoke(0);
            var upcoming=Current.Events.FirstOrDefault(e=>e.At>beat+Window && Array.IndexOf(e.Notes,note)>=0);
            bool tooEarly=upcoming!=null && (beat<Current.Start || upcoming.At-beat<=1);
            if(tooEarly){early++;earlyUntil=beat+speed*.45f;earlyFlash[note]=earlyUntil;}
            int bar=Bar(tooEarly?upcoming.At:Math.Max(Current.Start,Math.Min(beat,Current.End-.001f)));
            Penalize(bar);
            if (tooEarly) return (beat-upcoming.At)/speed;
            for (int i=Current.Events.Length-1;i>=0;i--)
            {
                var past=Current.Events[i];
                if (past.At>beat) continue;
                if (beat-past.At>1) break;
                if (Array.IndexOf(past.Notes,note)>=0 && !hits.Contains((past.At,note))) return (beat-past.At)/speed;
            }
            return null;
        }
        Performance?.Invoke(1-Math.Max(0,closest/speed-.08f)/.22f);
        var due=started.AddTicks((long)Math.Round((match.At-startBeat)*(double)TimeSpan.TicksPerSecond/speed));
        double offset=(now-due).TotalSeconds;
        attempted.Add((match.At,note));
        if (Math.Abs(offset)<=PianoPractice.OnTimeSeconds) hits.Add((match.At,note));
        lastHit[note]=beat;earlyFlash.Remove(note);
        return offset;
    }
    private void Penalize(int bar)
    {
        penalties.TryGetValue(bar,out int count);
        penalties[bar]=count+1;
    }
    private float Window => Math.Min(.32f,.22f*speed);
    internal bool Lit(int note) => Running && lastHit.TryGetValue(note,out float at) && Beat-at<.32f;

    private readonly List<(int level,int note,DateTime time)> boundaryStrikes=new();
    private int DrillScore => 100*hits.Count/Math.Max(1,expected+penalties.Values.Sum());
    private const int DrillGoal=70;
    internal string DrillScoreLabel => $"{DrillScore}% · goal {DrillGoal}%";
    internal int UpcomingIndex => AttemptTempo==PairPassTempo && DrillScore>=DrillGoal ? Index+1 : Index;
    internal Level UpcomingLevel => Levels[UpcomingIndex];

    private bool AdvanceDrill(DateTime now)
    {
        Beat=Position(now);
        while (Beat>=Current.End)
        {
            LastScore=DrillScore;
            int goal=DrillGoal;
            LastPassed=LastScore>=goal;
            LastResult=$"{Current.Name} · {LastScore}%";
            Feedback=LastPassed ? $"{LastResult} · passed" : $"{LastResult} · need {goal}% · retry";
            Performance?.Invoke(LastScore/100f);
            var boundary=started+TimeSpan.FromTicks((long)Math.Round((Current.End-startBeat)*(double)TimeSpan.TicksPerSecond/speed));
            NextTempo=AttemptTempo;
            if (LastPassed) failedTakes=0;
            if (UpcomingIndex!=Index)
            {
                PassCount++;
                Index++;
                if (Index==Levels.Length)
                {
                    Running=false;
                    return true;
                }
                NextTempo=Current.Review ? PairPassTempo : PairStartTempo;
            }
            else if (LastPassed)
            {
                NextTempo=recoveryTempo==0 ? PairPassTempo : recoveryTempo;
                recoveryTempo=NextTempo<PairPassTempo ? Math.Min(PairPassTempo,NextTempo+TempoStep) : 0;
            }
            else if (AttemptTempo>PairStartTempo && ++failedTakes>=AttemptsBeforeSlowdown)
            {
                failedTakes=0;
                recoveryTempo=AttemptTempo;
                NextTempo=Math.Max(PairStartTempo,AttemptTempo-TempoStep);
                Feedback=$"{LastResult} · retry at {NextTempo}% speed";
            }
            speed*=NextTempo/(float)AttemptTempo;
            AttemptTempo=NextTempo;
            if (LastPassed) Feedback+=$" → {Current.Name} at {AttemptTempo}% speed";
            started=boundary;
            startBeat=Current.Start;
            Beat=Position(now);
            ResetScore();
            // Credit an early downbeat to the group it leads into.
            foreach (var strike in boundaryStrikes)
                if (strike.level==Index) Press(strike.note,strike.time);
            boundaryStrikes.Clear();
        }
        return false;
    }

    // Compute the key labels once per tick from the moving score, including
    // approaching attacks and notes still sounding from an earlier beat.
    private readonly float[] cueOnsets=new float[128];
    private void UpdateDrillCues()
    {
        Array.Fill(cueOnsets,float.NaN);
        float lead=.25f*speed;
        void Read(Level level,float offset)
        {
            foreach (var e in level.Events)
            {
                float onset=e.At+offset;
                if (onset>Beat+lead) break;
                if (Math.Min(level.End,e.End)+offset<=Beat) continue;
                foreach (int note in e.Notes) cueOnsets[note]=onset;
            }
        }
        Read(Current,0);
        if (Current.End<=Beat+lead && UpcomingIndex<Levels.Length)
        {
            var next=UpcomingLevel;
            Read(next,Current.End-next.Start);
        }
    }

    internal PianoPractice.KeyAction DrillAction(int note,bool down)
    {
        if (!Running) return PianoPractice.KeyAction.None;
        float onset=cueOnsets[note];
        if (!float.IsNaN(onset))
        {
            bool struck=attempted.Contains((onset,note));
            if (struck && down) return PianoPractice.KeyAction.Hold;
            if (!struck && onset>=Beat-Window)
                return down ? PianoPractice.KeyAction.Lift : PianoPractice.KeyAction.Press;
        }
        return down ? PianoPractice.KeyAction.Lift : PianoPractice.KeyAction.None;
    }

    // True at the end of each attempt. A failed level keeps its index for replay.
    internal bool FinishAttempt(DateTime now)
    {
        if (Continuous)
        {
            if (AdvanceDrill(now)) return true;
            UpdateDrillCues();
            return false;
        }
        if (Recall)
        {
            if (recallIndex<Current.Attacks.Length) return false;
            if (penalties.Count>0)
            {
                LastPassed=false;
                LastScore=100*hits.Count/(expected+penalties.Values.Sum());
                Feedback=LastResult=$"Retry · {LastScore}% · note names";
                Running=false;
                return true;
            }
            LastPassed=true; LastScore=100;
            PassCount++;
            round=BlindTests ? Round.Blind : Round.Guided;
            if (!BlindTests)
            {
                if (AttemptTempo==100) Index++;
                else NextTempo=Math.Min(100,AttemptTempo+10);
                QuickRetry=NextTempo<100;
            }
            Feedback=BlindTests ? "Rehearsal complete · 100% · blind test next" : "Rehearsal complete · 100%";
            LastResult=Feedback;
            Running=false;
            return true;
        }
        Beat=Position(now);
        // Slow practice grades attacks. Leave the final chord its full late window,
        // then repeat without stretching its trailing rest or sustain to quarter speed.
        float finish=AttemptTempo<100
            ? Math.Min(Current.End,Current.LastAttack+.30f*speed) : Current.End;
        if (Beat<finish+Window) return false;
        int percent=100*hits.Count/Math.Max(1,expected+penalties.Values.Sum());
        Performance?.Invoke(percent/100f);
        bool pass=hits.Count==expected && penalties.Count==0;
        int firstWeakBar=-1;
        foreach(var bar in Current.Events.GroupBy(e=>Bar(e.At)))
        {
            var strikes=bar.SelectMany(e=>e.Notes.Select(n=>(e.At,n))).Distinct().ToArray();
            penalties.TryGetValue(bar.Key,out int extra);
            if(extra>0 || strikes.Any(strike=>!hits.Contains(strike)))
            {
                pass=false;
                if(firstWeakBar<0) firstWeakBar=bar.Key;
            }
        }
        Feedback=$"{(pass?"Passed":"Try again")} · {percent}% · {hits.Count}/{expected} notes"+(early>0?$" · {early} early":"");
        LastPassed=pass; LastScore=percent;
        if (pass) PassCount++;
        bool needsTest=Index>=2 && !WholePiece && !FinalTest && pass;
        if (needsTest)
        {
            round=Round.Recall;
            Feedback=$"Passed · {percent}% · note names next";
        }
        else if(pass && AttemptTempo==100) { Index++; round=Round.Guided; }
        else
        {
            round=Round.Guided;
            NextTempo=pass?Math.Min(100,AttemptTempo+10):Math.Max(PianoPractice.MinimumTempo,AttemptTempo-15);
            Feedback=$"{(pass?"Good · repeat":"Try again")} · {percent}% at {AttemptTempo}% speed · next {NextTempo}%"+(early>0?$" · {early} early":"");
        }
        QuickRetry=!HideKeyCues && !(pass && AttemptTempo==100) && NextTempo<100;
        LastResult=needsTest ? Feedback : pass ? (AttemptTempo==100 ? $"Passed · {percent}%" : $"Passed · retry at {NextTempo}% speed") :
            (firstWeakBar>=0 ? $"Retry · work on bar {firstWeakBar+1}" : $"Retry · {percent}%");
        Running=false;
        return true;
    }

    internal bool IsAccentedBeat(int beat) => beat<Current.Start
        ? beat==Current.Start-CountIn : (beat-pickup)%CountIn==0;

    internal AudioClip MakeGuide(float beatsPerSecond,bool metronome=false)
    {
        const int rate=24000;
        var level=Current;
        int Sample(float beats)=>(int)Math.Round(beats*rate/beatsPerSecond);
        var origin=StartPosition(beatsPerSecond);
        // The final performance plays only a count-in. Its metronome runs live.
        var data=new float[Sample((WholePiece ? level.FirstAttack+.25f : level.End)-origin)];
        void Tone(int offset,int length,double hz,float volume)
        {
            int n=Math.Min(length,data.Length-offset);
            double phase=0,increment=2*Math.PI*hz/rate;
            for(int i=0;i<n;i++,phase+=increment)
            {
                float envelope=Math.Min(1f,i/100f)*Math.Min(1f,(n-i)/200f)/(1f+4f*i/rate);
                data[offset+i]+=(float)Math.Sin(phase)*envelope*volume;
            }
        }
        if (HideKeyCues)
        {
            float step=CountStep(beatsPerSecond);
            for(int i=0;i<=3;i++) Tone(Sample(i*step),rate/16,i==3?1300:750,.26f);
        }
        else for(int i=0;i<(QuickRetry?1:CountIn);i++) Tone(Sample(i),rate/16,i==0?1000:750,.23f);
        if (metronome && !WholePiece)
            for (int beat=(int)Math.Ceiling(HideKeyCues || QuickRetry ? level.FirstAttack : level.Start);beat<level.End;beat++)
                if (!HideKeyCues || beat>level.FirstAttack) Tone(Sample(beat-origin),rate/32,IsAccentedBeat(beat)?1500:1100,.32f);
        if (!FinalTest && !WholePiece) foreach(var e in level.Events)
            foreach(int note in e.Notes)
                Tone(Sample(e.At-origin),Sample(Math.Min(e.End,level.End)-e.At),
                    440*Math.Pow(2,(note-69)/12.0),e.Left?.11f:.18f);
        var clip=AudioClip.Create(level.Name,data.Length,1,rate,false);
        clip.SetData(data,0);
        return clip;
    }
}
