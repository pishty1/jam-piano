using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

[DefaultExecutionOrder(-20)]
public sealed class PianoPractice : MonoBehaviour
{
    public const int TwoHandOde = 0, GuideTones = 1, LessonTwo = 2, AMajorScale = 3, ChopinWaltz = 4, RachmaninoffPrelude = 5, SatieGnossienne = 6, BachInvention = 7, AuroraScales = 8, PaperFlight = 9, DvorakLargo = 10, PetzoldMinuet = 11, ChopinAPrelude = 12, BachCPrelude = 13, ChopinWaltzB150 = 14;
    public string[] ExerciseNames { get; } = { "Ode to Joy · Two hands", "Minor guide tones", "Progression in C", PianoScale.AMajor.Name, "Walzer h-moll · Chopin", "Prelude in C# minor · Rachmaninoff", "Gnossienne No. 1 · Satie", "Invention No. 1 · Bach", "Aurora · Scale explorer", "Paper Flight · Improvisation", "New World Largo · Dvořák", "Minuet in G · Petzold", "Prelude in A · Chopin Op. 28 No. 7", "Prelude in C · Bach BWV 846", "Waltz in A minor · Chopin B.150" };
    // Each octave ends with open-ended improvisation. C3 is outside both guided runs.
    private static readonly int[] auroraNotes = {60,62,64,65,67,69,71,72,48, 60,62,63,65,67,68,70,72,48};
    internal bool IsAuroraLesson => IsPracticing && ExerciseIndex == AuroraScales;
    private bool AuroraMinor => StepIndex >= 9;
    private bool AuroraExplore => StepIndex == 8 || StepIndex == 17;
    private string AuroraPrompt()
    {
        if (AuroraExplore)
            return AuroraMinor ? "Try C–Eb–G. See the folds reverse? C3 to finish."
                               : "Try C–E–G. Watch the folds travel. C3 to switch.";
        string pitch = TargetNote == 63 ? "Eb4" : TargetNote == 68 ? "Ab4" : TargetNote == 70 ? "Bb4" : NoteName(TargetNote);
        return $"Play {pitch}  ·  {StepIndex % 9 + 1}/8";
    }
    private void PlayAuroraNote(int note)
    {
        if (releaseBeforeStart) return;
        if (note == TargetNote)
        {
            if (StepIndex == 8) Tonality.Reset();
            AdvanceTutorial();
        }
        else Status = AuroraPrompt();
    }
    private static readonly int[] guideNotes = {67, 67, 66, 67};
    private static readonly int[] scaleFingers = {1,2,3,1,2,3,4,5,4,3,2,1,3,2,1};
    public bool IsScale => IsPracticing && ExerciseIndex == AMajorScale;
    private PianoScale exploredScale;
    internal PianoTonnetz Tonnetz { get; private set; }
    internal PianoScale ExploredScale { get => Tonnetz?.Scale ?? exploredScale; private set => exploredScale=value; }
    internal PianoScale DisplayScale => ExploredScale ?? (IsPracticing ? ExerciseIndex switch {
        ChopinWaltz => PianoScale.BMinor, RachmaninoffPrelude => PianoScale.CsMinor,
        SatieGnossienne => PianoScale.FMinor, BachInvention or TwoHandOde or DvorakLargo or BachCPrelude => PianoScale.CMajor,
        AMajorScale or ChopinAPrelude => PianoScale.AMajor, PetzoldMinuet => PianoScale.GMajor,
        ChopinWaltzB150 => PianoScale.AMinor, _ => null
    } : null);
    internal int ExploredChord { get; private set; } = -1;
    private DateTime gesturePausedAt;
    internal bool GesturePaused => gesturePausedAt!=default;
    internal void SetGesturePause(bool value,DateTime now)
    {
        if(value==GesturePaused)return;
        if(value)
        {
            if(!IsTutorial || MenuOpen || HasHeldNotes)return;
            gesturePausedAt=now;
            pendingTiming=StrikeTiming.None;
            accompaniment?.Pause();
            speaker?.Pause();
            return;
        }
        var duration=now-gesturePausedAt;
        gesturePausedAt=default;
        if(landingStep>=0)landingDue+=duration;
        if(correctSince!=default)correctSince+=duration;
        if(pointedGuide>=0)pointedUntil+=duration;
        Flight?.Delay(duration);
        Phrase?.Delay(duration);
        Sections?.Delay(duration);
        if(sectionRestEnds!=default)sectionRestEnds+=duration;
        accompaniment?.UnPause();
        speaker?.UnPause();
    }
    public bool MenuOpen { get; private set; }
    private int passageChoice = -1, firstChordStep;
    private readonly bool[] freshAttacks = new bool[128], pointedChord = new bool[128];
    private bool OpeningOnly => passageChoice==TwoHandScores.OpeningChoice;
    private LessonTwoScore.Passage[] ConcertPassages => ConcertScore(ExerciseIndex,OpeningOnly);
    internal static LessonTwoScore.Passage[] ConcertScore(int piece,bool openingOnly) => piece switch {
        ChopinWaltz => TwoHandScores.Waltz.Passages,
        BachInvention => TwoHandScores.Bach.Passages,
        SatieGnossienne => TwoHandScores.Gnossienne.Passages,
        RachmaninoffPrelude => TwoHandScores.Prelude.Passages,
        DvorakLargo => TwoHandScores.LargoTheme.Passages,
        PetzoldMinuet => TwoHandScores.Minuet.Passages,
        ChopinAPrelude => TwoHandScores.APrelude.Passages,
        BachCPrelude => openingOnly ? TwoHandScores.CPrelude.Opening : TwoHandScores.CPrelude.Passages,
        ChopinWaltzB150 => openingOnly ? TwoHandScores.AWaltz.Opening : TwoHandScores.AWaltz.Passages,
        _ => null
    };
    internal static int PieceNoteCount(int piece)
    {
        if (piece==TwoHandOde) return OdeToJoyScore.FullMelody.Length + OdeToJoyScore.Bars.Length;
        int notes=0;
        foreach (var passage in ConcertScore(piece,false))
            foreach (var attack in passage.Events)
                notes+=attack.Notes.Length;
        return notes;
    }
    internal LessonTwoScore.Passage[] ChordPassages => ConcertPassages ?? LessonTwoScore.Passages;
    private LessonTwoScore.Passage PassageAt(int step) => IsConcertPiece ? ChordPassages[0] : LessonTwoScore.At(firstChordStep + step);
    internal LessonTwoScore.Passage ChordPassage => PassageAt(StepIndex);
    internal LessonTwoScore.Step ChordStep => ChordPassage.Steps[firstChordStep + StepIndex - ChordPassage.FirstStep];
    internal int LastPassage => passageChoice >= 0 ? passageChoice : ChordPassages.Length - 1;
    private bool IsConcertPiece => ConcertPassages != null;
    internal bool IsChordLesson => IsPracticing && (ExerciseIndex == LessonTwo || IsConcertPiece);

    // Jam's first guide-tone route in the source key, with the practice voicings
    // from curriculum.js. Each row starts with the bass, followed by the upper voices.
    private static readonly int[][] guideChords = {
        new[] { 45, 60, 63, 67, 69 }, new[] { 38, 60, 62, 67, 69 },
        new[] { 38, 60, 62, 66, 69 }, new[] { 43, 62, 64, 67, 70 }
    };
    private static readonly string[] guideStages = {
        "1/4 · Am7♭5 · Approach", "2/4 · D7sus4 · Dominant",
        "3/4 · D7 · Dominant", "4/4 · Gm6 · Home"
    };
    private static readonly string[] guideHints = {
        "G is the seventh of Am7♭5.", "Play G again as the suspended fourth.",
        "Move down to F♯, the third of D7.", "Return to G. Listen for E in Gm6."
    };
    public bool IsTwoHandLesson => IsPracticing && ExerciseIndex == TwoHandOde;
    public bool IsOdeLesson => IsTwoHandLesson;
    public bool IsTutorial => IsPracticing;
    public bool TutorialCompleted { get; private set; }
    internal int RunId { get; private set; }
    internal bool TargetAccepted => waitingForRelease || (IsChordLesson && correctSince != default);
    internal int CurrentBar => odeBar;
    internal int NoteAt(int step)
    {
        if (ExerciseIndex == AuroraScales) return auroraNotes[step];
        if (IsScale) return PianoScale.AMajor.ExerciseNote(step);
        if (!IsChordLesson) return ExerciseIndex == TwoHandOde ? OdeToJoyScore.FullMelody[step] : guideNotes[step];
        var p = PassageAt(step);
        return p.Steps[firstChordStep + step - p.FirstStep].Strike[0];
    }
    internal float BeatAt(int step)
    {
        if (!IsChordLesson) return IsOdeLesson ? .5f * OdeToJoyScore.StartEighths[step] : step;
        var p = step == StepCount ? ChordPassages[LastPassage] : PassageAt(step);
        return p.StartBeat + (step == StepCount ? p.Length : p.Steps[firstChordStep + step - p.FirstStep].Beat);
    }
    internal const int MinimumTempo = 25;
    internal int TempoPercent { get; private set; } = 100;
    internal int StartingTempo { get; private set; }=100;
    private int strugglingSteps,cleanSteps,wrongPresses;
    private const int ScaleTempo = 80;
    internal float BeatsPerSecond => (IsScale && Metronome ? ScaleTempo : OdeToJoyScore.Tempo) * TempoPercent / 6000f;

    internal void SetTempo(int percent)
    {
        if (percent != MinimumTempo && percent != 50 && percent != 75) percent = 100;
        StartingTempo=percent;
        if (IsPracticing && Sections?.Continuous==true) return;
        cleanSteps=strugglingSteps=wrongPresses=0;
        if (percent == TempoPercent) return;
        TempoPercent = percent;
        Sections?.ChangeTempo();
        if (accompaniment != null && accompaniment.clip != null)
        {
            accompaniment.Stop();
            accompaniment.clip = null;
        }
        ClearTempoPreviews();
    }

    private void ClearTempoPreviews()
    {
        for (int i = 0; i < odePreviews.Length; i++)
        {
            if (odePreviews[i] != null) Destroy(odePreviews[i]);
            odePreviews[i] = null;
        }
    }

    internal float PreviewBeat
    {
        get
        {
            if (GesturePaused || !IsOdeLesson || accompaniment == null || accompaniment.clip == null || !accompaniment.isPlaying)
                return -1f;
            return Math.Min(3.99999f, (float)accompaniment.timeSamples/accompaniment.clip.frequency * BeatsPerSecond);
        }
    }
    private int odeBar;
    private OdeToJoyScore.Bar Bar => OdeToJoyScore.Bars[odeBar];
    public int BassTarget => IsTwoHandLesson ? Bar.Bass : -1;
    internal PianoFlight Flight { get; private set; }
    internal bool FlightSoundEnabled { get; private set; } = true;
    private AudioSource flightDrone;
    private readonly AudioClip[] flightHarmonics=new AudioClip[15];
    internal void SetFlightSound(bool enabled)
    {
        FlightSoundEnabled = enabled;
        if (!enabled) flightDrone?.Stop();
    }

    private void PlayFlightCall(int pitch) => PlayTone(speaker,pitch,.35f);

    private void StrikeFlightNote(int pitch,bool controller=false)
    {
        float precision=Flight.Press(pitch,BeatsPerSecond,controller);
        if(precision<0 || !FlightSoundEnabled || AcousticMode || (!controller && !WifiMode && !MidiSoundEnabled) || speaker==null)return;
        int index=PianoFlight.ScaleIndex(pitch);
        speaker.PlayOneShot(flightHarmonics[index],.075f+.10f*precision);
    }

    private void PrepareFlightHarmonics()
    {
        if(flightHarmonics[0]!=null)return;
        // Prepare during entry so the first successful strike can sound immediately.
        for(int index=0;index<flightHarmonics.Length;index++)
        {
            int pitch=PianoFlight.ScalePitch(index);
            const int rate=24000;
            var samples=new float[rate/2];
            double hz=440*Math.Pow(2,(pitch-69)/12.0);
            for(int i=0;i<samples.Length;i++)
            {
                double t=(double)i/rate,phase=2*Math.PI*hz*t;
                double envelope=(1-Math.Exp(-t*85))*Math.Exp(-t*10)*Math.Min(1,(samples.Length-i)/360.0);
                samples[i]=(float)(envelope*(.70*Math.Sin(phase*2)+.19*Math.Sin(phase*3)+.11*Math.Sin(phase*4)));
            }
            var clip=AudioClip.Create("Foil "+NoteName(pitch),samples.Length,1,rate,false);
            clip.SetData(samples,0);flightHarmonics[index]=clip;
        }
    }

    private void UpdateFlightSound()
    {
        bool audible = Flight != null && IsTutorial && FlightSoundEnabled && !AcousticMode &&
            !paused && !MenuOpen && !GesturePaused && !releaseBeforeStart;
        if (!audible && (flightDrone == null || !flightDrone.isPlaying)) return;
        if (audible && flightDrone == null)
        {
            flightDrone = gameObject.AddComponent<AudioSource>();
            flightDrone.playOnAwake = false;
            flightDrone.spatialBlend = 0f;
            flightDrone.loop = true;
            flightDrone.clip = Resources.Load<AudioClip>("FlightDrone");
        }
        if (audible && !flightDrone.isPlaying)
        {
            flightDrone.volume = 0;
            flightDrone.Play();
        }
        // Keep the harmony in tune at every tempo. The two amplitude envelopes
        // follow the same beat cursor as the hoops, including after a restart.
        double phase = (Flight?.Beat ?? 0) * 2 * Math.PI;
        float target = audible ? (float)(.095 + .018*Math.Cos(phase) - .02*Math.Cos(phase/4)) : 0;
        float step = Time.unscaledDeltaTime * .25f;
        flightDrone.volume += Math.Clamp(target-flightDrone.volume,-step,step);
        if (!audible && flightDrone.volume == 0) flightDrone.Stop();
    }
    internal PianoPhraseLab Phrase {get;private set;}
    internal PianoSectionPractice Sections { get; private set; }
    private AudioClip sectionGuide;
    private int guideIndex=-1,guideTempo;
    private bool guideQuickRetry, guideBlind;
    private string BarStage(int beatsPerBar,int bars,int pickup=0) => ChordStep.Beat<pickup ? "Pickup" :
        $"Bar {1+(int)((ChordStep.Beat-pickup)/beatsPerBar)} / {bars}";
    private string ChordStage => ExerciseIndex switch {
        BachInvention => BarStage(4,22), RachmaninoffPrelude => BarStage(4,61,2),
        ChopinWaltz => BarStage(3,176,1), DvorakLargo => BarStage(4,8), PetzoldMinuet => BarStage(3,16),
        ChopinAPrelude => BarStage(3,16,1),
        BachCPrelude => BarStage(4,OpeningOnly?TwoHandScores.OpeningBars(ExerciseIndex):35),
        ChopinWaltzB150 => BarStage(3,OpeningOnly?TwoHandScores.OpeningBars(ExerciseIndex):80,1),
        _ => ChordPassage.Name
    };
    public string TutorialStage => Flight!=null ? Flight.Stage : IsAuroraLesson ? (AuroraMinor ? "2/2 · C natural minor" : "1/2 · C major") : Phrase!=null ? Phrase.Title : IsTutorial && Sections!=null ? Sections.Current.Name
        : IsChordLesson ? ChordStage : IsScale ? $"{(StepIndex < 8 ? "Ascending" : "Descending")}  ·  {StepIndex+1}/{StepCount}"
        : IsOdeLesson ? $"Bar {odeBar+1}/{OdeToJoyScore.Bars.Length} · {Bar.Phrase}" : IsTutorial ? guideStages[StepIndex] : "";
    public string TutorialHint => Flight!=null ? Flight.Instruction : IsAuroraLesson ? AuroraPrompt() : Phrase!=null ? Phrase.Prompt : Sections!=null ? Sections.Hint : IsScale ? (StepIndex==3 ? "Pass your thumb under to D4." : StepIndex==12 ? "Cross finger 3 over your thumb to C#4." : "A major uses C#, F# and G#. Right thumb is finger 1.")
        : IsChordLesson ? $"{ChordStep.Chord}  ·  {ChordStep.Prompt}  ·  {StepIndex+1}/{StepCount}" + (GuidedMastery ? " · "+TakeCaption : "")
        : IsOdeLesson ? Bar.Hint+" · "+TakeCaption : IsTutorial ? guideHints[StepIndex] : "";
    public string CompletionSummary => (LastTakeScore==100 ? "100% · " : "") + CompletionDescription;
    private string CompletionDescription => Sections!=null && Sections.Index==Sections.Levels.Length ? $"Passed · {Sections.LastScore}% · All {Sections.Levels.Length} levels complete" : ExerciseIndex == AuroraScales ? "You explored C major and C minor in the aurora." : ExerciseIndex == BachInvention ? "You played both voices of Bach’s C major invention." : ExerciseIndex == SatieGnossienne ? "You played Gnossienne No. 1 with both hands." : ExerciseIndex == RachmaninoffPrelude ? "You played the complete C-sharp minor prelude." : ExerciseIndex == ChopinWaltz ? "You played the complete B minor waltz with both hands." : ExerciseIndex == AMajorScale ? "You played A major up and down one octave."
        : ExerciseIndex == DvorakLargo ? "You played the eight-bar Largo theme."
        : ExerciseIndex == PetzoldMinuet ? "You played the first section of the Minuet in G."
        : ExerciseIndex == ChopinAPrelude ? "You played all 16 bars of Chopin’s A major prelude."
        : ExerciseIndex == BachCPrelude ? (OpeningOnly ? "You played the four-bar opening." : "You played Bach’s complete C major prelude.")
        : ExerciseIndex == ChopinWaltzB150 ? (OpeningOnly ? "You played the opening 16 bars of the waltz." : "You played Chopin’s A minor waltz.")
        : ExerciseIndex == TwoHandOde ? "You played all 16 bars with both hands."
        : ExerciseIndex == LessonTwo ? passageChoice < 0 ? "You played all 16 chord passages." : LessonTwoScore.Passages[passageChoice].Name
        : "You played G, G, F♯, G over all four chords.";
    public string CompletionHint => ExerciseIndex == AuroraScales ? "Replay and try the same rhythm in both scales." : ExerciseIndex == SatieGnossienne ? "Let the bass ring while your left hand moves up to the chord." : ExerciseIndex == ChopinWaltz ? "Repeat with a gentle pulse in three." : ExerciseIndex == AMajorScale ? "Repeat with an even pulse through the thumb crossing."
        : ExerciseIndex == DvorakLargo ? "Hold the bass while the melody moves."
        : ExerciseIndex == PetzoldMinuet ? "Count one, two, three with each bass note on one."
        : ExerciseIndex == ChopinAPrelude ? "Let the top note sing above each chord."
        : ExerciseIndex == BachCPrelude ? "Keep the sixteenths even as the chord changes."
        : ExerciseIndex == ChopinWaltzB150 ? "Lean on the bass, then play two lighter chords."
        : ExerciseIndex == GuideTones ? "The F♯ in D7 resolves up to G in Gm6."
        : ExerciseIndex == LessonTwo ? "Open the menu to practise another passage." : "Play it again with a steady count of four.";

    public int ExerciseIndex { get; private set; }
    public string ExerciseName => ExerciseNames[ExerciseIndex];
    public bool IsPracticing { get; private set; }
    public int StepIndex { get; private set; }
    public int StepCount => ExerciseIndex==PaperFlight ? PianoFlight.GuidedCount : ExerciseIndex == AuroraScales ? auroraNotes.Length : IsConcertPiece ? ChordPassages[0].Steps.Length : ExerciseIndex == LessonTwo
        ? (passageChoice < 0 ? LessonTwoScore.Count : LessonTwoScore.Passages[passageChoice].Steps.Length)
        : ExerciseIndex == AMajorScale ? 2*PianoScale.Degrees+1 : ExerciseIndex == TwoHandOde ? OdeToJoyScore.FullMelody.Length : guideNotes.Length;
    public int TargetNote => Flight!=null ? -1 : IsPracticing ? NoteAt(StepIndex) : -1;
    public int LastPlayedNote { get; private set; } = -1;
    public string Status { get; private set; } = "Free play";
    public string MidiStatus { get; private set; } = "Plug keyboard into Quest";

    [SerializeField] private int bridgePort = 39473;
    public int BridgePort
    {
        get => bridgePort;
        set
        {
            if (value < 1 || value > 65535) throw new ArgumentOutOfRangeException(nameof(value));
            if (value == bridgePort) return;
            bridgePort = value;
            CloseBridge();
            if (isActiveAndEnabled && !paused) OpenBridge();
        }
    }

    private readonly bool[] held = new bool[128];
    private readonly float[] auditionEnds = new float[128];
    private readonly AudioClip[] tones = new AudioClip[128];
    private readonly AudioClip[] odePreviews = new AudioClip[OdeToJoyScore.Bars.Length];
    private int controllerBass = -1;
    private AudioSource speaker, accompaniment, pausedAudition;
    private PianoMidiSound midiSound;
    internal bool MidiSoundEnabled { get; private set; }=true;
    internal void SetMidiSound(bool enabled)
    {
        MidiSoundEnabled=enabled;
        if (!enabled) midiSound?.Silence();
    }
    private bool waitingForRelease, releaseBeforeStart;
    private int pointedGuide = -1;
    internal float Energy { get; private set; }
    internal float PerformanceHarmony { get; private set; } = .5f;
    private void ObservePerformance(float quality)
    {
        PerformanceHarmony += .25f * (Math.Clamp(quality,0f,1f) - PerformanceHarmony);
    }

    internal bool GuidedMastery => IsPracticing && (IsConcertPiece || IsOdeLesson) && Sections==null && Phrase==null;
    internal int TakeNumber { get; private set; }
    internal int LastTakeScore { get; private set; }
    internal string TakeCaption => TakeNumber==1 ? "Goal 100%" : $"Take {TakeNumber} · last {LastTakeScore}%";
    private int cleanCheckpoints, attackCount;
    private bool checkpointFault;
    private readonly bool[] scoredPitches=new bool[128];
    private DateTime lastRequiredAttack, previewStarted;
    internal const double OnTimeSeconds=.080;
    private DateTime landingDue;
    private static TimeSpan BeatDuration(float beats,float speed) =>
        TimeSpan.FromTicks((long)Math.Round(beats*(double)TimeSpan.TicksPerSecond/speed));

    internal float OpeningLead => TakeNumber>1 ? PianoFallingNotes.ProjectedLeadBeats(BeatsPerSecond) : PianoFallingNotes.Window;

    private void ArmGuidedClock(DateTime now)
    {
        if (previewStarted!=default && PreviewBeat<0)
        {
            if (landingStep==StepIndex && now>previewStarted) landingDue+=now-previewStarted;
            previewStarted=default;
        }
        if (landingStep==StepIndex || releaseBeforeStart || MenuOpen || GesturePaused || paused || PreviewBeat>=0) return;
        landingDue=now+BeatDuration(OpeningLead,BeatsPerSecond);
        landingStep=StepIndex;
    }

    internal float GuidedCursor(DateTime now)
    {
        ArmGuidedClock(now);
        float onset=BeatAt(StepIndex);
        if (landingStep!=StepIndex) return onset-OpeningLead;
        if (GesturePaused) now=gesturePausedAt;
        var anchor=TargetAccepted && checkpointFault && lastRequiredAttack!=default ? lastRequiredAttack : landingDue;
        float beat=onset+(float)(now-anchor).TotalSeconds*BeatsPerSecond;
        return Math.Min(beat,TargetAccepted ? BeatAt(StepIndex+1) : onset);
    }

    private void ResetCheckpoint()
    {
        Array.Clear(scoredPitches,0,scoredPitches.Length);
        attackCount=0;
        checkpointFault=false;
        lastRequiredAttack=default;
    }
    private int landingStep = -1, rewardedStep = -1;
    private double worstAttack;
    private bool wrongAttack;

    internal enum StrikeTiming { None, Early, OnBeat, Late }
    private readonly StrikeTiming[] timing = new StrikeTiming[128];
    private readonly float[] strikeTime = new float[128];
    internal const float EffectSeconds = .86f;
    internal StrikeTiming StrikeAt(int note, out float progress)
    {
        progress = (Time.unscaledTime-strikeTime[note])/EffectSeconds;
        return progress>=0 && progress<1 ? timing[note] : StrikeTiming.None;
    }

    internal int LastStrikeNote { get; private set; }
    private double displayedOffset;
    private float judgmentStarted;
    private void MarkStrike(int note, double? seconds)
    {
        if (!seconds.HasValue) return;
        // Give a chord one caption. Keep the largest timing error within the chord.
        if (timing[LastStrikeNote]==StrikeTiming.None || Time.unscaledTime-judgmentStarted>.045f || Math.Abs(seconds.Value)>=displayedOffset)
        {
            LastStrikeNote=note;
            displayedOffset=Math.Abs(seconds.Value);
            judgmentStarted=Time.unscaledTime;
        }
        timing[note] = seconds < -OnTimeSeconds ? StrikeTiming.Early : seconds > OnTimeSeconds ? StrikeTiming.Late : StrikeTiming.OnBeat;
        strikeTime[note] = Time.unscaledTime;
        if (!IsTutorial || MenuOpen || GesturePaused) return;
        // A chord produces a single earcon for its largest timing error.
        if (pendingTiming==StrikeTiming.None)
        {
            timingSoundDue=Time.unscaledTime+.025f;
            pendingOffset=0;
        }
        if (Math.Abs(seconds.Value)>=pendingOffset)
        {
            pendingTiming=timing[note];
            pendingOffset=Math.Abs(seconds.Value);
        }
    }

    private readonly AudioClip[] timingSounds=new AudioClip[4];
    private StrikeTiming pendingTiming;
    private double pendingOffset;
    private float timingSoundDue;
    private void LateUpdate()
    {
        if (pendingTiming==StrikeTiming.None || Time.unscaledTime<timingSoundDue) return;
        var kind=pendingTiming;
        pendingTiming=StrikeTiming.None;
        if (speaker==null || MenuOpen || GesturePaused || paused || !IsTutorial || AcousticMode) return;
        int index=(int)kind;
        if (timingSounds[index]==null) timingSounds[index]=MakeTimingSound(kind);
        speaker.PlayOneShot(timingSounds[index],.17f);
    }

    private static AudioClip MakeTimingSound(StrikeTiming kind)
    {
        const int rate=24000;
        bool onTime=kind==StrikeTiming.OnBeat;
        var data=new float[onTime ? 720 : 1680];
        double phase=0;
        for(int i=0;i<data.Length;i++)
        {
            double t=(double)i/data.Length;
            double hz=onTime ? 1250 : kind==StrikeTiming.Early ? 680+600*t : 1280-600*t;
            phase+=2*Math.PI*hz/rate;
            data[i]=(float)(Math.Sin(phase)*Math.Min(1,i/48.0)*Math.Exp(-(onTime ? 6 : 2)*t)*Math.Min(1,(data.Length-1-i)/96.0));
        }
        var clip=AudioClip.Create("Timing "+kind,data.Length,1,rate,false);
        clip.SetData(data,0);
        return clip;
    }

    internal bool BlindTests { get; private set; } = true;
    internal void SetBlindTests(bool enabled)
    {
        BlindTests=enabled;
        Sections?.SetBlindTests(enabled);
    }

    internal bool Metronome { get; private set; }
    private AudioClip click, acousticClick;
    private double nextScaleClick = double.NaN;
    private int lastPulse = int.MinValue;
    internal void SetMetronome(bool enabled)
    {
        if (Metronome==enabled) return;
        Metronome=enabled;
        nextScaleClick=double.NaN;
        lastPulse=int.MinValue; previousBeat=float.NaN; stalledBeats=0;
        ClearSectionGuide();
    }

    private float previousBeat=float.NaN, stalledBeats;
    internal float GuidedBeat {get;private set;}
    internal void Pulse(float beat, float elapsed=0)
    {
        GuidedBeat=beat;
        if (IsScale || !Metronome || MenuOpen || releaseBeforeStart || speaker==null) return;
        // The note cursor parks while a guided lesson waits for a strike.
        // Keep time there, and resynchronize when the score starts moving again.
        if (previousBeat==beat) stalledBeats+=elapsed*BeatsPerSecond;
        else stalledBeats=0;
        previousBeat=beat;
        int pulse=(int)Math.Floor(beat+stalledBeats);
        if (pulse==lastPulse) return;
        bool crossed=lastPulse!=int.MinValue && pulse>lastPulse;
        lastPulse=pulse;
        if (crossed) PlayMetronomeClick();
    }

    private void TickScaleMetronome(double now)
    {
        if (!Metronome || MenuOpen || GesturePaused || paused || releaseBeforeStart ||
            (ExploredScale==null && !IsScale && !IsAuroraLesson))
        {
            nextScaleClick=double.NaN;
            return;
        }
        if (now<nextScaleClick) return;
        double period=IsScale ? 1.0/BeatsPerSecond : 60.0/ScaleTempo;
        if (double.IsNaN(nextScaleClick) || now-nextScaleClick>=period) nextScaleClick=now;
        nextScaleClick+=period;
        PlayMetronomeClick();
    }

    private void PlayMetronomeClick()
    {
        LegacyAudio?.SendBeat(false);
        PlayLocalClick(false);
    }
    private void PlayCountIn(bool accent)
    {
        if (LegacyAudio?.SendBeat(accent) != true) PlayLocalClick(accent);
    }
    private void PlayLocalClick(bool accent)
    {
        bool acoustic = AcousticMode;
        var selected = acoustic ? acousticClick : click;
        if (selected==null)
        {
            const int rate=24000;
            // A short unpitched tick keeps the microphone from hearing the
            // regular metronome's sustained 1450 Hz tone as a piano note.
            var samples=new float[acoustic ? 120 : 720];
            uint noise = 3709;
            float previous = 0;
            for(int i=0;i<samples.Length;i++)
            {
                if (acoustic)
                {
                    noise = unchecked(noise * 1664525u + 1013904223u);
                    float value = (noise >> 8) / 16777216f;
                    samples[i] = (value - previous) * (float)Math.Exp(-i / 25.0);
                    previous = value;
                }
                else samples[i]=(float)(Math.Sin(i*2*Math.PI*1450/rate)*Math.Exp(-i/120.0)*Math.Min(1,i/12.0));
            }
            selected=AudioClip.Create("Practice click",samples.Length,1,rate,false);
            selected.SetData(samples,0);
            if (acoustic) acousticClick = selected;
            else click = selected;
        }
        speaker?.PlayOneShot(selected, accent ? .58f : .38f);
    }

    internal void TrackLanding(float secondsLeft, DateTime frame)
    {
        if (GuidedMastery && landingStep==StepIndex) return;
        if (landingStep != StepIndex)
        {
            landingDue = frame.AddSeconds(secondsLeft);
            landingStep = StepIndex;
        }
        else if (secondsLeft > 0) landingDue = frame.AddSeconds(secondsLeft);
    }

    private void RateAttack(int note, DateTime received)
    {
        if (!IsTutorial || releaseBeforeStart || MenuOpen || PreviewBeat >= 0) return;
        bool wanted = IsChordLesson ? ChordStep.Hand(note)!=0 : note==TargetNote || note==BassTarget;
        if (GuidedMastery)
        {
            ArmGuidedClock(received);
            wanted=IsChordLesson ? Array.IndexOf(ChordStep.Strike,note)>=0 :
                note==TargetNote || (StepIndex==Bar.Start && note==BassTarget);
            if (wanted)
            {
                double offset=(received-landingDue).TotalSeconds;
                checkpointFault |= scoredPitches[note] || Math.Abs(offset)>OnTimeSeconds;
                if (!scoredPitches[note]) attackCount++;
                scoredPitches[note]=true;
                lastRequiredAttack=received;
                MarkStrike(note,offset);
            }
            else checkpointFault=true;
        }
        if (!wanted)
        {
            ObservePerformance(0);
            Energy = Math.Max(0,Energy-.24f);
            wrongAttack = true;
            if(++wrongPresses>=3){AdjustGuidedTempo(-10);wrongPresses=0;}
        }
        else if (landingStep==StepIndex && rewardedStep!=StepIndex)
        {
            double offset=(received-landingDue).TotalSeconds;
            worstAttack = Math.Max(worstAttack,Math.Abs(offset));
            if (!GuidedMastery && (!IsChordLesson || Array.IndexOf(ChordStep.Strike,note)>=0)) MarkStrike(note,offset);
        }
    }

    private void RewardTiming()
    {
        if (rewardedStep==StepIndex || landingStep!=StepIndex) return;
        rewardedStep=StepIndex;
        if (wrongAttack) return;
        ObservePerformance((float)(1-Math.Max(0,worstAttack-.08)/.24));
        float gain = worstAttack<=.08 ? .15f : worstAttack<=.18 ? .06f : worstAttack<=.3 ? .015f : -.10f;
        Energy=Math.Clamp(Energy+gain,0f,1f);
    }

    private DateTime correctSince, pointedUntil;
    private BridgeReader reader;
    internal enum PianoConnection { Usb, Computer, Acoustic }
    internal PianoConnection Connection { get; private set; }
    internal bool AcousticMode => Connection == PianoConnection.Acoustic;
    private bool usbConnected, bridgeConnected, bridgeHasKeys;
    private PianoAcousticMicrophone microphone;
    private PianoAcousticDetector acousticDetector;
    private readonly PianoAcousticNotes acousticNotes = new();
    private int acousticRate;
    private float[] acousticWindow;
    private readonly bool[] acousticHints = new bool[128];
    private readonly float[] strengths = new float[128], ignoreToneUntil = new float[128];
    private float lastWindowAt, previewTailUntil;
    private Action<int,int,DateTime> acousticPress;
    private Action<int,DateTime> acousticLift;
    internal Action<bool[]> ReadFingerHints;
    internal int AcousticLow = 21, AcousticHigh = 108;
    private PianoMacSession mac;
    private PianoMacAudio macAudio;
    private string pairingCode, wifiAddress;
    private float nextAddressCheck;
#if UNITY_ANDROID && !UNITY_EDITOR
    private AndroidJavaObject usbMidi;
#endif
    internal bool WifiMode => Connection == PianoConnection.Computer;
    internal string ConnectionHelp
    {
        get
        {
            if (AcousticMode) return MidiStatus + "\nUse headphones for the clearest piano input";
            if (!WifiMode) return MidiStatus;
            string status = mac != null && mac.Output == null ? $"{wifiAddress}   ·   Code {pairingCode}" : MidiStatus;
            return "Get the companion: pishty.uk/jam-piano/\n" + status;
        }
    }
    private BridgeReader LegacyAudio => Connection == PianoConnection.Usb && !usbConnected ? reader : null;
    internal void SetConnection(PianoConnection value)
    {
        if (Connection == value)
        {
            if (AcousticMode) microphone?.Retry();
            if (!WifiMode || mac != null) return;
        }
        CloseBridge();
        microphone?.SetEnabled(false);
        Connection = value;
        if (macAudio != null) macAudio.MacOnly = WifiMode;
        pairingCode = null;
        PlayerPrefs.SetInt("Jam.PianoConnection", (int)value);
        PlayerPrefs.Save();
        if (isActiveAndEnabled && !paused) OpenBridge();
    }
    private bool paused;

    private void Awake()
    {
        int saved = PlayerPrefs.GetInt("Jam.PianoConnection", PlayerPrefs.GetInt("Jam.WifiPiano", 0));
        Connection = saved >= 0 && saved <= (int)PianoConnection.Acoustic ? (PianoConnection)saved : PianoConnection.Usb;
        acousticPress = NoteOn;
        acousticLift = NoteOff;
        midiSound=new PianoMidiSound(gameObject);
        speaker = gameObject.AddComponent<AudioSource>();
        speaker.playOnAwake = false;
        speaker.spatialBlend = 0f;
        accompaniment = gameObject.AddComponent<AudioSource>();
        accompaniment.playOnAwake = false;
        accompaniment.spatialBlend = 0f;
    }

    private void OnEnable() { AudioSettings.OnAudioConfigurationChanged += AudioRouteChanged; if (!paused) OpenBridge(); }
    private void AudioRouteChanged(bool changed)
    {
        if (!paused && mac != null && mac.SampleRate != AudioSettings.outputSampleRate)
        {
            CloseBridge();
            OpenBridge();
        }
    }
    private void OnDisable() { AudioSettings.OnAudioConfigurationChanged -= AudioRouteChanged; flightDrone?.Stop(); Flight?.RestartRound(); CloseBridge(); }
    private void OnApplicationPause(bool isPaused)
    {
        paused = isPaused;
        if (paused) { flightDrone?.Stop(); Flight?.RestartRound(); Sections?.Pause(); if (accompaniment!=null) accompaniment.Stop(); CloseBridge(); }
        else if (isActiveAndEnabled) OpenBridge();
    }

    private void OnDestroy()
    {
        microphone?.Dispose();
        ClearSectionGuide();
        midiSound?.Dispose();
        if (click!=null) Destroy(click);
        if (acousticClick!=null) Destroy(acousticClick);
        foreach(var cue in timingSounds) if(cue!=null) Destroy(cue);
        foreach (var clip in tones)
            if (clip != null) Destroy(clip);
        foreach (var clip in flightHarmonics)
            if (clip != null) Destroy(clip);
        foreach (var clip in odePreviews)
            if (clip != null) Destroy(clip);
    }

    public void StartExercise(int index, int passage = -1) => BeginExercise(index,passage,false);

    private void BeginExercise(int index,int passage,bool retry)
    {
        if (index < 0 || index >= ExerciseNames.Length) return;
        if (index == LessonTwo && (passage < -1 || passage >= LessonTwoScore.Passages.Length)) return;
        SetGesturePause(false,DateTime.UtcNow);
        Tonnetz = null;
        ExploredScale = null;
        ExploredChord = -1;
        MenuOpen = false;
        ClearSectionGuide();
        TempoPercent=StartingTempo;cleanSteps=strugglingSteps=wrongPresses=0;ClearTempoPreviews();
        Flight = index == PaperFlight ? new PianoFlight(passage) : null;
        if(Flight!=null)PrepareFlightHarmonics();
        Phrase=PianoSectionPractice.Supports(index) && passage==PianoPhraseLab.Choice ? new PianoPhraseLab(index){Performance=ObservePerformance,Strike=MarkStrike} : null;
        Sections=passage==PianoSectionPractice.DrillChoice && (index==TwoHandOde || ConcertScore(index,false)!=null)
            ? new PianoSectionPractice(index,true){Performance=ObservePerformance} : PianoSectionPractice.Supports(index) && passage==PianoSectionPractice.MenuChoice ? new PianoSectionPractice(index){Performance=ObservePerformance} : null;
        if (Sections?.Continuous==true) TempoPercent=PianoSectionPractice.PairStartTempo;
        Sections?.SetBlindTests(BlindTests);
        sectionNeedsRest=false;
        sectionRestEnds=default;
        passageChoice = index switch {
            LessonTwo => passage,
            PaperFlight when passage==PianoFlight.CruiseChoice || passage==PianoFlight.ScaleChoice => passage,
            _ when passage==TwoHandScores.OpeningChoice && TwoHandScores.OpeningBars(index)>0 => passage,
            _ => -1
        };
        firstChordStep = passageChoice >= 0 ? LessonTwoScore.Passages[passageChoice].FirstStep : 0;
        ClearTutorialInput(retry);
        if (accompaniment != null) accompaniment.Stop();
        TutorialCompleted = false;
        ExerciseIndex = index;
        PerformanceHarmony=.5f;
        Energy=0; landingStep=rewardedStep=-1; worstAttack=0; wrongAttack=false;
        previewStarted=default;
        TakeNumber=retry ? TakeNumber+1 : 1;
        if (!retry) LastTakeScore=-1;
        cleanCheckpoints=0;
        ResetCheckpoint();
        RunId++;
        StepIndex = 0;
        odeBar = 0;
        IsPracticing = true;
        releaseBeforeStart = HasHeldNotes;
        BeginTutorialStep();
        if (releaseBeforeStart) Status = "Release the keys to begin.";
    }

    public void SetMenuOpen(bool open)
    {
        if (MenuOpen == open) return;
        SetGesturePause(false,DateTime.UtcNow);
        if (open) Flight?.RestartRound();
        Phrase?.Reset();
        Sections?.Pause();
        if (open) InterruptGuidedCheckpoint();
        if (open) Array.Copy(held, heldBeforeMenu, held.Length);
        MenuOpen = open; landingStep=-1; worstAttack=0; wrongAttack=false;
        ClearTutorialInput();
        if (accompaniment != null) accompaniment.Stop();
        if (open || !IsPracticing) return;
        releaseBeforeStart = HasHeldNotes;
        BeginTutorialStep();
        if (releaseBeforeStart) Status = "Release the keys to resume.";
    }

    public void RepeatExercise() => StartExercise(ExerciseIndex, Phrase!=null ? PianoPhraseLab.Choice : Sections?.Continuous==true ? PianoSectionPractice.DrillChoice : Sections!=null ? PianoSectionPractice.MenuChoice : passageChoice);

    internal void ExploreScale(PianoScale scale, int chord)
    {
        if (scale == null || chord < -1 || chord >= scale.NoteCount) return;
        StopExercise();
        ExploredScale = scale;
        ExploredChord = chord;
    }

    internal void StartTonnetz()
    {
        StopExercise();
        Tonnetz=new PianoTonnetz();
    }

    internal int PlayedPitchMask()
    {
        int mask=0;
        for(int note=0;note<held.Length;note++)
            if(IsHeld(note)) mask|=1<<(note%12);
        return mask;
    }

    internal void CycleJam(bool changeRoot,int direction=1)
    {
        if(ExploredScale?.IsJam!=true || MenuOpen || Math.Abs(direction)!=1)return;
        ChangeJam(ExploredScale.NextJam(changeRoot,direction));
    }

    private int changedPitches;
    private float changedAt;
    internal void ChangeJam(PianoScale scale)
    {
        if(ExploredScale?.IsJam!=true || !scale.IsJam || MenuOpen)return;
        changedPitches=ExploredScale.PitchMask ^ scale.PitchMask;
        changedAt=Time.unscaledTime;
        ExploredScale=scale;
        ExploredChord=0;
    }

    internal int JamPulse(int note,float now)
    {
        float age=now-changedAt;
        if (MenuOpen || ExploredScale?.IsJam!=true || (changedPitches & (1<<(note%12)))==0 ||
            age<0 || age>=.70f || (age>=.24f && age<.36f))return 0;
        return ExploredScale.DegreeOf(note)>=0 ? 1 : -1;
    }

    static int ChordMask(params int[] steps)
    {
        int mask=0;
        foreach(int step in steps)mask|=1<<step;
        return mask;
    }
    static readonly (string suffix,int mask)[] chordForms={
        ("",ChordMask(0,4,7)),("m",ChordMask(0,3,7)),("dim",ChordMask(0,3,6)),("aug",ChordMask(0,4,8)),
        ("sus2",ChordMask(0,2,7)),("sus4",ChordMask(0,5,7)),("7",ChordMask(0,4,7,10)),
        ("maj7",ChordMask(0,4,7,11)),("m7",ChordMask(0,3,7,10)),("m7b5",ChordMask(0,3,6,10)),
        ("dim7",ChordMask(0,3,6,9)),("m(maj7)",ChordMask(0,3,7,11)),("6",ChordMask(0,4,7,9)),
        ("m6",ChordMask(0,3,7,9)),("add9",ChordMask(0,2,4,7)),("madd9",ChordMask(0,2,3,7)),
        ("9",ChordMask(0,2,4,7,10)),("maj9",ChordMask(0,2,4,7,11)),("m9",ChordMask(0,2,3,7,10)),
        ("7sus4",ChordMask(0,5,7,10)),("5",ChordMask(0,7))
    };
    static readonly string[] pitchNames={"C","Db","D","Eb","E","F","F#","G","Ab","A","Bb","B"};
    int lastChordMask=-1,lastChordBass,lastChordTarget;
    string playedChord;
    internal string PlayedJamChord()
    {
        var scale=DisplayScale;
        if(scale==null || MenuOpen)return null;
        int mask=0,bass=-1;
        for(int n=0;n<held.Length;n++)
        {
            if(!held[n])continue;
            if(bass<0)bass=n%12;
            mask|=1<<(n%12);
        }
        int target=scale.JamBassPitch(Math.Max(0,ExploredChord));
        if(mask==lastChordMask && bass==lastChordBass && target==lastChordTarget)return playedChord;
        lastChordMask=mask;lastChordBass=bass;lastChordTarget=target;playedChord=null;
        if(TryRecognizeChord(mask,bass,target,out int chordRoot,out string quality))
            playedChord=pitchNames[chordRoot]+quality+(bass==chordRoot?"":"/"+pitchNames[bass]);
        return playedChord;
    }

    internal static bool TryRecognizeChord(int mask,int bass,int target,out int chordRoot,out string quality)
    {
        chordRoot=-1;
        quality=null;
        int best=-1;
        for(int root=0;root<12;root++)
        {
            int relative=((mask>>root)|(mask<<(12-root)))&4095;
            foreach(var form in chordForms)
            {
                if(relative!=form.mask)continue;
                int rank=(root==target?2:0)+(root==bass?1:0);
                if(rank<=best)continue;
                best=rank;
                chordRoot=root;
                quality=form.suffix;
            }
        }
        return chordRoot>=0;
    }

    internal void SelectChordRoot(int midi)
    {
        if (ExploredChord < 0 || ExploredScale.IsJam) return;
        int degree = ExploredScale.DegreeOf(midi);
        if (degree >= 0) ExploredChord = degree;
    }
    public void StopExercise()
    {
        SetGesturePause(false,DateTime.UtcNow);
        ClearSectionGuide();
        Flight=null; Phrase=null; Sections=null;
        Tonnetz = null;
        ExploredScale = null;
        ExploredChord = -1;
        MenuOpen = false;
        IsPracticing = false;
        TutorialCompleted = false;
        ClearTutorialInput();
        if (accompaniment != null) accompaniment.Stop();
        Status = "Free play";
    }

    // A note started during pause can stay depressed across resume without
    // becoming a tutorial attack. Its physical release ends the preview.
    private readonly bool[] pauseKeys=new bool[128];
    private readonly bool[] heldBeforeMenu = new bool[128];
    private readonly float[] minimumPressUntil=new float[128];
    internal bool KeyDownForDisplay(int note) =>
        (!MenuOpen || !heldBeforeMenu[note]) &&
        ((MenuOpen ? held[note] : pauseKeys[note] || IsHeld(note)) || Time.unscaledTime<minimumPressUntil[note]);

    public bool HasHeldNotes => Array.IndexOf(held, true) >= 0;

    public bool IsHeld(int midiNote) => ValidNote(midiNote) &&
        (held[midiNote] || pointedChord[midiNote] || midiNote == controllerBass || Time.unscaledTime < auditionEnds[midiNote]);

    internal enum KeyAction { None, Lift, Hold, Press }

    private bool MustHoldChordKey(int note, bool attack) =>
        ExerciseIndex!=RachmaninoffPrelude && (attack || ExerciseIndex!=SatieGnossienne || note>48);

    internal KeyAction ActionForKey(int note)
    {
        bool down = held[note] || pointedChord[note];
        if (releaseBeforeStart) return down ? KeyAction.Lift : KeyAction.None;
        if (Sections?.Continuous==true) return Sections.DrillAction(note,IsHeld(note));
        if (IsOdeLesson)
        {
            down |= pointedGuide==note || controllerBass==note;
            if (note!=TargetNote && note!=BassTarget) return down ? KeyAction.Lift : KeyAction.None;
            if (!down) return KeyAction.Press;
            if (note==TargetNote && waitingForRelease ||
                !scoredPitches[note] && (note==TargetNote || StepIndex==Bar.Start)) return KeyAction.Lift;
            return KeyAction.Hold;
        }
        var step = ChordStep;
        if (step.Hand(note)==0) return down ? KeyAction.Lift : KeyAction.None;
        bool attack = Array.IndexOf(step.Strike,note)>=0;
        if (attack && !freshAttacks[note]) return down ? KeyAction.Lift : KeyAction.Press;
        if (!MustHoldChordKey(note,attack)) return KeyAction.None;
        return down ? KeyAction.Hold : KeyAction.Press;
    }

    internal bool ShowPlayed(int note)
    {
        if (!IsTutorial) return IsHeld(note);
        if (Flight!=null || Phrase!=null || IsAuroraLesson) return IsHeld(note);
        if (Sections!=null) return Sections.Lit(note);
        if (releaseBeforeStart) return false;
        if (!IsChordLesson) return (note == TargetNote || note == BassTarget) && IsHeld(note);
        var step = ChordStep;
        if (Array.IndexOf(step.Strike,note) >= 0) return freshAttacks[note];
        return step.Hand(note) != 0 && IsHeld(note);
    }

    public bool HasMidiInput { get; private set; }
    public event Action MidiInputReset, TutorialFinished;
    public event Action<int> MidiNotePressed;
    public event Action<int> MidiNoteReleased;
    public event Action<int, DateTime, bool> MidiKeyChanged;

    // Keep one independent envelope per pitch. MIDI timestamps can arrive in
    // the same update for an entire chord; each voice must survive that batch.
    internal struct AuroraVoice
    {
        internal float attack,release,strength;
        internal float? previousAttack;
    }
    internal readonly AuroraVoice[] AuroraVoices=new AuroraVoice[128];
    internal readonly PianoScaleListener Tonality=new PianoScaleListener();
    private void LightNote(int pitch,int velocity,bool tap)
    {
        if(MenuOpen || (!IsTutorial && ExploredScale==null) || (IsTutorial && releaseBeforeStart))return;
        float now=Time.unscaledTime;
        Tonality.Press(pitch,now);
        var previous=AuroraVoices[pitch];
        AuroraVoices[pitch]=new AuroraVoice {attack=now, previousAttack=previous.strength>0 ? previous.attack : (float?)null,
            release=tap && !held[pitch] ? now+.18f : float.PositiveInfinity,
            strength=Math.Min(127,velocity)/127f};
    }

    public void NoteOn(int midiNote, int velocity) => NoteOn(midiNote, velocity, DateTime.UtcNow);

    private void NoteOn(int midiNote, int velocity, DateTime received)
    {
        if (!ValidNote(midiNote)) return;
        if (velocity <= 0) { NoteOff(midiNote, received); return; }
        if (GesturePaused)
        {
            HasMidiInput=true;
            pauseKeys[midiNote]=true;
            minimumPressUntil[midiNote]=Time.unscaledTime+.055f;
            if (MidiSoundEnabled && Connection == PianoConnection.Usb) midiSound?.Press(midiNote,velocity);
            MidiNotePressed?.Invoke(midiNote);
            return;
        }
        if (pauseKeys[midiNote]) return;
        bool wasInMenu = MenuOpen;
        bool newAttack = !held[midiNote];
        if (IsTutorial) TickTutorial(received);
        HasMidiInput = true;
        controllerBass = -1;
        if (IsChordLesson && !releaseBeforeStart && !wasInMenu && !held[midiNote]) freshAttacks[midiNote] = true;
        if (Phrase!=null && IsTutorial && !wasInMenu && !releaseBeforeStart && !held[midiNote]) Phrase.Press(midiNote,received,BeatsPerSecond,velocity);
        if (!held[midiNote] && Sections!=null && !wasInMenu) MarkStrike(midiNote,Sections.Press(midiNote,received));
        else if (Flight==null && !held[midiNote] && Sections==null && Phrase==null && !IsAuroraLesson) RateAttack(midiNote,received);
        if (wasInMenu && newAttack) heldBeforeMenu[midiNote]=false;
        minimumPressUntil[midiNote]=Time.unscaledTime+.055f;
        held[midiNote] = true;
        MidiKeyChanged?.Invoke(midiNote, received, true);
        if (wasInMenu || MenuOpen) return;
        if(Tonnetz!=null) ReadMapChord(midiNote);
        if (ExploredScale?.IsJam == true && midiNote < 60)
        {
            int degree=ExploredScale.DegreeOf(midiNote);
            if(ExploredScale.IsNeoSoulTrack)
            {
                int chord=ExploredScale.NeoSoulChord(midiNote%12);
                if(chord>=0)ExploredChord=chord;
            }
            else if(degree==0 || (degree==3 && ExploredScale.HasScaleChords && !ExploredScale.IsOneChordJam))ExploredChord=degree;
        }
        LightNote(midiNote,velocity,false);
        if (MidiSoundEnabled && Connection == PianoConnection.Usb) midiSound?.Press(midiNote,velocity);
        MidiNotePressed?.Invoke(midiNote);
        if (IsTutorial)
        {
            LastPlayedNote = midiNote;
            if (Flight!=null && newAttack && !releaseBeforeStart) StrikeFlightNote(midiNote);
            else if (IsAuroraLesson && newAttack) PlayAuroraNote(midiNote);
            else ReadTutorialInput(received);
        }
        else Submit(midiNote);
    }

    private void ReadMapChord(int changedNote)
    {
        int mask=0;
        for(int note=0;note<held.Length;note++) if(held[note]) mask|=1<<(note%12);
        if(TryRecognizeChord(mask,changedNote%12,Tonnetz.Tonic,out int root,out string quality) &&
            (quality=="" || quality=="m")) Tonnetz.ChooseChord(root,quality=="m");
    }

    public void NoteOff(int midiNote) => NoteOff(midiNote, DateTime.UtcNow);

    private void NoteOff(int midiNote, DateTime received)
    {
        if (!ValidNote(midiNote)) return;
        if (GesturePaused || pauseKeys[midiNote])
        {
            pauseKeys[midiNote]=false;
            midiSound?.Lift(midiNote);
            return;
        }
        bool wasInMenu = MenuOpen;
        if (IsTutorial) TickTutorial(received);
        HasMidiInput = true;
        if(float.IsPositiveInfinity(AuroraVoices[midiNote].release))AuroraVoices[midiNote].release=Time.unscaledTime;
        midiSound?.Lift(midiNote);
        held[midiNote] = false;
        if (ExerciseIndex!=RachmaninoffPrelude) freshAttacks[midiNote] = false;
        MidiKeyChanged?.Invoke(midiNote, received, false);
        if (wasInMenu || MenuOpen) return;
        if(Tonnetz?.Guided==true) ReadMapChord(midiNote);
        Flight?.Release(midiNote);
        MidiNoteReleased?.Invoke(midiNote);
        if (IsTutorial) ReadTutorialInput(received);
    }

    public void Audition(int midiNote)
    {
        if (MenuOpen || !ValidNote(midiNote)) return;
        if (GesturePaused)
        {
            minimumPressUntil[midiNote]=Time.unscaledTime+.22f;
            if (pausedAudition==null)
            {
                pausedAudition=gameObject.AddComponent<AudioSource>();
                pausedAudition.playOnAwake=false;
                pausedAudition.spatialBlend=0f;
            }
            PlayTone(pausedAudition,midiNote,.32f);
            return;
        }
        LightNote(midiNote,80,true);
        if (Flight!=null && IsTutorial)
        {
            TickTutorial(DateTime.UtcNow);
            if (!IsTutorial || releaseBeforeStart) return;
            auditionEnds[midiNote] = Time.unscaledTime+.22f;
            StrikeFlightNote(midiNote,true);
            PlayTone(speaker,midiNote,.32f);
            return;
        }
        if (IsAuroraLesson)
        {
            auditionEnds[midiNote]=Time.unscaledTime+.32f;
            PlayTone(speaker,midiNote,.32f);
            PlayAuroraNote(midiNote);
            return;
        }
        if (Phrase!=null && IsTutorial) { Phrase.Press(midiNote,DateTime.UtcNow,BeatsPerSecond); PlayTone(speaker,midiNote,.32f); return; }
        if (Sections!=null && IsTutorial)
        {
            minimumPressUntil[midiNote]=Time.unscaledTime+.14f;
            var now=DateTime.UtcNow;
            if (Sections.Continuous) TickTutorial(now);
            if (IsTutorial) MarkStrike(midiNote,Sections.Press(midiNote,now));
            PlayTone(speaker,midiNote,.32f);
            return;
        }
        if (IsChordLesson)
        {
            PlayTone(speaker, midiNote, .32f);
            if (releaseBeforeStart) return;
            var now = DateTime.UtcNow;
            TickTutorial(now);
            if (!IsChordLesson) return;
            pointedChord[midiNote] = !pointedChord[midiNote];
            if (pointedChord[midiNote]) RateAttack(midiNote,now);
            freshAttacks[midiNote] = pointedChord[midiNote];
            LastPlayedNote = midiNote;
            ReadTutorialInput(now);
            return;
        }
        float duration=IsTutorial ? .44f : .32f;
        bool bassTap = IsTwoHandLesson && !releaseBeforeStart && midiNote == BassTarget;
        // The controller bass stays highlighted exactly until the bar changes.
        auditionEnds[midiNote] = bassTap ? 0f : Time.unscaledTime + duration;
        PlayTone(speaker, midiNote, .32f);
        if (IsTutorial)
        {
            DateTime now = DateTime.UtcNow;
            TickTutorial(now);
            RateAttack(midiNote,now);
            if (bassTap)
            {
                controllerBass = midiNote;
                LastPlayedNote = midiNote;
                ReadTutorialInput(now);
                return;
            }
            pointedGuide = midiNote;
            pointedUntil = now.AddSeconds(duration);
            LastPlayedNote = midiNote;
            ReadTutorialInput(now);
            if (IsOdeLesson || IsScale)
            {
                // Each trigger press is one tap. Quick repeated notes can be played in rhythm.
                pointedGuide = -1;
                ReadTutorialInput(now);
            }
        }
        else Submit(midiNote);
    }

    public static string NoteName(int midiNote) => ValidNote(midiNote)
        ? names[midiNote % 12] + (midiNote / 12 - 1)
        : "—";
    private static readonly string[] names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
    private static bool ValidNote(int note) => note >= 0 && note < 128;

    private void PlayPhraseTone(int pitch,float gain)
    {
        if(LegacyAudio?.SendPitch(pitch,gain)!=true) PlayTone(accompaniment,pitch,gain);
    }

    private void PlayTone(AudioSource source, int note, float level)
    {
        if (source == null) return;
        if (tones[note] == null) tones[note] = CreateTone(note);
        source.PlayOneShot(tones[note], level);
        if (AcousticMode) ignoreToneUntil[note] = Time.unscaledTime + .55f;
    }

    private string TutorialPrompt()
    {
        if (Flight!=null) return Flight.Instruction;
        if (IsAuroraLesson) return AuroraPrompt();
        if (Phrase!=null) return Phrase.Prompt;
        if (Sections!=null) return $"{Sections.CountIn} beats in · play along";
        if (IsScale) return $"Play {NoteName(TargetNote)} with right finger {scaleFingers[StepIndex]}.";
        if (IsChordLesson) return ChordStep.Prompt;
        if (!IsOdeLesson) return "Hold " + NoteName(TargetNote) + " alone, then release.";
        return $"Left {NoteName(BassTarget)} ({OdeToJoyScore.LeftFinger(BassTarget)}) · Right {NoteName(TargetNote)} ({OdeToJoyScore.RightFinger(TargetNote)})";
    }

    private void BeginTutorialStep()
    {
        if (ExerciseIndex == GuideTones && accompaniment != null)
        {
            accompaniment.Stop();
            accompaniment.volume = 1f;
            var chord = guideChords[StepIndex];
            for (int i = 0; i < chord.Length; i++) PlayTone(accompaniment, chord[i], i == 0 ? .13f : .067f);
        }
        Status = TutorialPrompt();
    }

    public void HearCurrentBar() => PreviewBar(DateTime.UtcNow);
    private void PreviewBar(DateTime now)
    {
        if (GesturePaused || Sections!=null || !IsOdeLesson || accompaniment == null) return;
        if (odePreviews[odeBar] == null) odePreviews[odeBar] = OdeToJoyScore.Preview(odeBar, IsTwoHandLesson, TempoPercent);
        accompaniment.Stop();
        if (previewStarted==default) previewStarted=now;
        accompaniment.clip = odePreviews[odeBar];
        accompaniment.volume = .38f;
        accompaniment.Play();
    }

    private void ClearSectionGuide()
    {
        if(sectionGuide!=null)
        {
            if(accompaniment!=null) { accompaniment.Stop(); accompaniment.clip=null; }
            Destroy(sectionGuide);
            sectionGuide=null;
        }
        guideIndex=-1;
    }

    private int sectionPulse;
    private bool sectionNeedsRest;
    private DateTime sectionRestEnds;

    private void TickSection(DateTime now)
    {
        if(!Sections.Running)
        {
            if(HasHeldNotes)
            {
                sectionRestEnds=default;
                Status="Release the keys for the count-in";
                return;
            }
            if(sectionNeedsRest)
            {
                if(sectionRestEnds==default)sectionRestEnds=now.AddSeconds(3);
                if(now<sectionRestEnds)
                {
                    Status="Next wave in "+Math.Ceiling((sectionRestEnds-now).TotalSeconds);
                    return;
                }
                sectionNeedsRest=false;
                sectionRestEnds=default;
            }
            releaseBeforeStart=false;
            if(accompaniment!=null && !AcousticMode && !Sections.Recall && !Sections.Continuous)
            {
                if(guideIndex!=Sections.Index || guideTempo!=TempoPercent || guideQuickRetry!=Sections.QuickRetry || guideBlind!=Sections.FinalTest)
                {
                    ClearSectionGuide();
                    sectionGuide=Sections.MakeGuide(BeatsPerSecond,Metronome);
                    guideIndex=Sections.Index;
                    guideTempo=TempoPercent;
                    guideQuickRetry=Sections.QuickRetry;
                    guideBlind=Sections.FinalTest;
                }
                accompaniment.clip=sectionGuide;
                accompaniment.volume=.65f;
                accompaniment.Play();
                now=DateTime.UtcNow;
            }
            Sections.Begin(now,BeatsPerSecond,TempoPercent);
            sectionPulse=int.MinValue;
        }
        if(Sections.FinishAttempt(now))
        {
            if (accompaniment!=null) accompaniment.Stop();
            TempoPercent=Sections.NextTempo;
            if(Sections.Index==Sections.Levels.Length)
            {
                IsPracticing=false;
                TutorialCompleted=true;
                Status=Sections.Feedback;
                TutorialFinished?.Invoke();
            }
            else
            {
                sectionNeedsRest=true;
                sectionRestEnds=HasHeldNotes ? default : now.AddSeconds(3);
                Status=Sections.Feedback;
            }
            return;
        }
        if (Sections.Continuous) TempoPercent=Sections.AttemptTempo;
        if (Sections.Recall) { Status=Sections.ProgressLine; return; }
        int pulse=(int)Math.Floor(Sections.Beat);
        if (Sections.HideKeyCues && Sections.BlindCount>0)
        {
            int countToken=int.MinValue+Sections.BlindCount;
            if(sectionPulse!=countToken) PlayCountIn(false);
            sectionPulse=countToken;
            Status=Sections.ProgressLine;
            return;
        }
        if (Sections.HideKeyCues && Sections.BlindCount==0 && sectionPulse<=int.MinValue+3)
        {
            PlayCountIn(true);
            sectionPulse=pulse;
        }
        if (Sections.PreparingRetry)
        {
            if (sectionPulse==int.MinValue) PlayCountIn(true);
            sectionPulse=pulse;
            Status="Ready · play again";
            return;
        }
        if (Sections.WholePiece && Metronome && pulse>=Sections.Current.FirstAttack && sectionPulse!=pulse)
            PlayMetronomeClick();
        else if ((Metronome || Sections.Beat<Sections.Current.Start) && sectionPulse!=pulse)
            PlayCountIn(Sections.IsAccentedBeat(pulse));
        sectionPulse=pulse;
        int remaining=(int)Math.Ceiling(Sections.Current.Start-Sections.Beat);
        Status=Sections.Continuous && remaining<=0 ? Sections.Feedback : remaining>0 ? $"{Sections.Feedback}   Count in {remaining}".TrimStart() : Sections.WarnEarly ? "Too early · wait for the beat" : $"Play along · {TempoPercent}%";
    }

    private void InterruptGuidedCheckpoint()
    {
        if (!GuidedMastery) return;
        if (landingStep==StepIndex && (attackCount>0 || (previewStarted==default && DateTime.UtcNow>landingDue.AddSeconds(OnTimeSeconds))))
            checkpointFault=true;
        previewStarted=default;
        landingStep=-1;
    }

    private void ClearTutorialInput(bool keepStrikeFeedback=false)
    {
        changedPitches=0;
        Tonality.Reset();
        Array.Clear(AuroraVoices,0,AuroraVoices.Length);
        Array.Clear(minimumPressUntil,0,minimumPressUntil.Length);
        midiSound?.Silence();
        lastPulse=int.MinValue; previousBeat=float.NaN; stalledBeats=0;
        if (!keepStrikeFeedback) { Array.Clear(timing,0,timing.Length); pendingTiming=StrikeTiming.None; }
        correctSince = default;
        Array.Clear(freshAttacks, 0, freshAttacks.Length);
        Array.Clear(pointedChord, 0, pointedChord.Length);
        waitingForRelease = releaseBeforeStart = false;
        pointedGuide = controllerBass = -1;
    }

    // Use the timestamps of input transitions, even when multiple MIDI messages
    // arrive in the same Unity frame. A held G cannot satisfy the second G.
    private void TickTutorial(DateTime now)
    {
        if (paused || GesturePaused || MenuOpen) return;
        if (Flight!=null && IsTutorial)
        {
            if (releaseBeforeStart && HasHeldNotes) return;
            releaseBeforeStart = false;
            Flight.Tick(now,BeatsPerSecond,PlayMetronomeClick,PlayFlightCall);
            StepIndex = Flight.Round;
            Status = Flight.Instruction;
            return;
        }
        if (Phrase!=null && IsTutorial)
        {
            if(releaseBeforeStart && HasHeldNotes)return;
            releaseBeforeStart=false;
            Phrase.Tick(now,BeatsPerSecond,PlayPhraseTone);
            Status=Phrase.Prompt;
            if(Phrase.Complete){IsPracticing=false;TutorialCompleted=true;Status="Variation complete";TutorialFinished?.Invoke();}
            return;
        }
        if (Sections!=null && IsTutorial)
        {
            TickSection(now);
            return;
        }
        if (GuidedMastery) ArmGuidedClock(now);
        if (IsChordLesson)
        {
            double holdSeconds = IsConcertPiece ? Math.Min(.15,(BeatAt(StepIndex+1)-BeatAt(StepIndex))*.5f/BeatsPerSecond) : .35;
            if (correctSince != default && (now-correctSince).TotalSeconds >= holdSeconds)
            {
                correctSince = default;
                Array.Clear(freshAttacks, 0, freshAttacks.Length);
                AdvanceTutorial(now);
                for (int i=0; i<pointedChord.Length; i++)
                    if (pointedChord[i] && (!IsChordLesson || ChordStep.Hand(i)==0 || Array.IndexOf(ChordStep.Strike,i)>=0))
                        pointedChord[i] = false;
            }
            return;
        }
        if (pointedGuide >= 0 && now >= pointedUntil)
        {
            ConfirmGuideHold(pointedUntil);
            pointedGuide = -1;
            ReadTutorialInput(pointedUntil);
        }
        ConfirmGuideHold(now);
    }

    private void ConfirmGuideHold(DateTime now)
    {
        if (!IsTutorial || correctSince == default || (now-correctSince).TotalSeconds < .30) return;
        correctSince = default;
        waitingForRelease = true;
        Status = "Correct. Release to continue.";
    }

    private void ReadTutorialInput(DateTime now)
    {
        if (!IsTutorial || Flight!=null || Sections!=null || Phrase!=null) return;
        int count=0, note=-1;
        for (int i=0; i<held.Length; i++) if (held[i] || i==pointedGuide) { count++; note=i; }
        if (releaseBeforeStart)
        {
            if (HasHeldNotes) return;
            releaseBeforeStart = false;
            Status = TutorialPrompt();
            return;
        }
        if (IsAuroraLesson) return;
        if (IsChordLesson)
        {
            ReadChord(now);
            return;
        }
        if (IsTwoHandLesson)
        {
            ReadBothHands(count,now);
            return;
        }
        if (IsScale)
        {
            if (waitingForRelease)
            {
                if (held[TargetNote] || pointedGuide == TargetNote) return;
                AdvanceTutorial();
                if (!IsScale) return;
            }
            if (count==1 && note==TargetNote)
            {
                RewardTiming();
                waitingForRelease = true;
                Status = "Lift " + NoteName(note) + " to continue.";
            }
            else Status = count>0 ? "Try " + NoteName(TargetNote) + " on its own." : TutorialPrompt();
            return;
        }
        if (waitingForRelease)
        {
            if (count == 0) AdvanceTutorial();
            return;
        }
        if (count==1 && note==TargetNote)
        {
            if (correctSince==default) correctSince=now;
            Status = "Hold " + NoteName(note) + " briefly.";
        }
        else
        {
            bool shortHold=correctSince!=default;
            correctSince=default;
            if (count>1) Status="Release the chord. Play " + NoteName(TargetNote) + " alone.";
            else if (count==1) Status="Heard " + NoteName(note) + " · Try " + NoteName(TargetNote);
            else Status=(shortHold ? "Try again. " : "") + TutorialPrompt();
        }
    }

    private void ReadChord(DateTime now)
    {
        var step = ChordStep;
        string issue = null;
        for (int note=0; note<held.Length; note++)
        {
            if ((held[note] || pointedChord[note]) && step.Hand(note) == 0)
            { issue = "Release " + NoteName(note); break; }
        }
        if (issue == null && ExerciseIndex!=RachmaninoffPrelude)
        {
            foreach (var part in new[] { step.Left, step.Right })
                foreach (int note in part)
                {
                    // In Satie the pedal carries the low bass while the left hand moves up.
                    if (!MustHoldChordKey(note,Array.IndexOf(step.Strike,note)>=0)) continue;
                    if (!held[note] && !pointedChord[note] && issue == null) issue = "Add " + NoteName(note);
                }
        }
        if (issue == null)
            foreach (int note in step.Strike)
                if (!freshAttacks[note])
                {
                    issue = ExerciseIndex==RachmaninoffPrelude
                        ? (step.Hand(note)==1 ? "Left hand: " : "Right hand: ") + NoteName(note)
                        : "Play " + NoteName(note) + " again";
                    break;
                }
        if (issue != null) { correctSince = default; Status = issue; return; }
        if (correctSince == default) correctSince = now;
        Status = ExerciseIndex==RachmaninoffPrelude ? "Chord complete" : "Correct. Hold briefly.";
    }

    // MIDI notes may arrive in either order. Once a pair sounds together, lifting
    // the right key advances the melody while the left can sustain for the whole bar.
    private void ReadBothHands(int heldCount,DateTime now)
    {
        if (waitingForRelease)
        {
            if (held[TargetNote] || pointedGuide == TargetNote) return;
            AdvanceTutorial(now);
            if (!IsTwoHandLesson || releaseBeforeStart) return;
        }
        bool bassDown = held[BassTarget] || controllerBass == BassTarget;
        bool melodyDown = held[TargetNote] || pointedGuide == TargetNote;
        int expectedHeld = (held[BassTarget] ? 1 : 0) + (melodyDown ? 1 : 0);
        if (heldCount > expectedHeld)
        {
            Status = "Lift the extra key. " + TutorialPrompt();
            return;
        }
        if (bassDown && melodyDown && (StepIndex!=Bar.Start || scoredPitches[BassTarget]) && scoredPitches[TargetNote])
        {
            if (accompaniment != null) accompaniment.Stop();
            RewardTiming();
            waitingForRelease = true;
            bool endOfBar = StepIndex+1 == Bar.Start+Bar.Notes.Length;
            Status = endOfBar ? "Lift the melody key to finish this bar." : "Keep holding the bass. Lift the melody key.";
        }
        else if (bassDown && melodyDown && StepIndex==Bar.Start && !scoredPitches[BassTarget])
            Status = "Play left " + NoteName(BassTarget) + " again for this bar.";
        else if (melodyDown) Status = "Keep the melody down and add left " + NoteName(BassTarget) + ".";
        else if (bassDown) Status = $"Hold left {NoteName(BassTarget)} · Play right {NoteName(TargetNote)} ({OdeToJoyScore.RightFinger(TargetNote)})";
        else Status = TutorialPrompt();
    }

    private void AdjustGuidedTempo(int change)
    {
        int next=Math.Clamp(TempoPercent+change,MinimumTempo,StartingTempo);
        cleanSteps=strugglingSteps=0;
        if(next==TempoPercent)return;
        TempoPercent=next;
        ClearTempoPreviews();
    }

    private void AdvanceTutorial(DateTime now=default)
    {
        waitingForRelease = false;
        if(landingStep==StepIndex)
        {
            bool struggled=wrongAttack || worstAttack>.30;
            strugglingSteps=struggled?strugglingSteps+1:0;
            cleanSteps=!struggled && worstAttack<=.18?cleanSteps+1:0;
            if(strugglingSteps>=2)AdjustGuidedTempo(-10);
            else if(cleanSteps>=4)AdjustGuidedTempo(5);
        }
        wrongPresses=0;
        RewardTiming();
        worstAttack=0; wrongAttack=false;
        bool mastery=GuidedMastery;
        if (mastery)
        {
            int required=IsChordLesson ? ChordStep.Strike.Length : StepIndex==Bar.Start ? 2 : 1;
            bool clean=!checkpointFault && attackCount==required;
            if (clean) cleanCheckpoints++;
            var anchor=landingDue;
            if (!clean && lastRequiredAttack!=default) anchor=lastRequiredAttack;
            landingDue=anchor+BeatDuration(BeatAt(StepIndex+1)-BeatAt(StepIndex),BeatsPerSecond);
            landingStep=StepIndex+1;
            ResetCheckpoint();
        }
        StepIndex++;
        if (StepIndex == StepCount)
        {
            if (mastery)
            {
                LastTakeScore=100*cleanCheckpoints/StepCount;
                if (cleanCheckpoints!=StepCount)
                {
                    BeginExercise(ExerciseIndex,passageChoice,true);
                    Status=TakeCaption;
                    ArmGuidedClock(now);
                    return;
                }
            }
            controllerBass = -1;
            IsPracticing = false;
            TutorialCompleted = true;
            if (accompaniment != null) accompaniment.Stop();
            Status = CompletionSummary;
            TutorialFinished?.Invoke();
            return;
        }
        if (IsOdeLesson && StepIndex == Bar.Start + Bar.Notes.Length)
        {
            odeBar++;
            controllerBass = -1;
        }
        BeginTutorialStep();
    }

    private void Submit(int note)
    {
        LastPlayedNote = note;
        string name = NoteName(note);
        Status = name;
    }

    private static AudioClip CreateTone(int note)
    {
        const int rate = 24000;
        float[] samples = new float[rate / 2];
        float frequency = 440f * Mathf.Pow(2f, (note - 69) / 12f);
        for (int i = 0; i < samples.Length; i++)
        {
            float t = (float)i / rate;
            float phase = 2f * Mathf.PI * frequency * t;
            float envelope = Mathf.Min(t * 160f, 1f) * Mathf.Exp(-8f * t)
                * Mathf.Min((samples.Length - i) / 240f, 1f);
            samples[i] = (Mathf.Sin(phase) + 0.22f * Mathf.Sin(2f * phase)) * 0.8f * envelope;
        }
        AudioClip clip = AudioClip.Create("Practice " + NoteName(note), samples.Length, 1, rate, false);
        clip.SetData(samples, 0);
        return clip;
    }

    private void OpenBridge()
    {
        if (AcousticMode)
        {
            microphone ??= new PianoAcousticMicrophone();
            microphone.SetEnabled(true);
            microphone.SetPaused(false);
            MidiStatus = microphone.Status;
            return;
        }
        if (WifiMode)
        {
            if (mac != null) return;
            try
            {
                var listener = FindFirstObjectByType<AudioListener>();
                if (listener == null) throw new InvalidOperationException("Headset audio is unavailable");
                macAudio = listener.GetComponent<PianoMacAudio>() ?? listener.gameObject.AddComponent<PianoMacAudio>();
                macAudio.MacOnly = true;
                pairingCode ??= PianoMacSession.NewCode();
                mac = new PianoMacSession(pairingCode, AudioSettings.outputSampleRate);
                macAudio.Route = mac;
                nextAddressCheck = 0;
                MidiStatus = "Waiting for computer";
            }
            catch (Exception ex) { MidiStatus = "Wi-Fi unavailable · reselect to retry"; Debug.LogWarning(ex.Message); }
            return;
        }
#if UNITY_ANDROID && !UNITY_EDITOR
        if (usbMidi == null)
        {
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                usbMidi = new AndroidJavaObject("local.jam.midi.JamUsbMidi", activity);
            }
            catch (AndroidJavaException e) { Debug.LogWarning("USB MIDI: " + e.Message); }
        }
#endif
        if (reader == null && bridgePort > 0 && bridgePort <= 65535)
            reader = new BridgeReader(bridgePort);
        MidiStatus = "Plug keyboard into Quest";
    }

    private void CloseBridge()
    {
        InterruptGuidedCheckpoint();
        microphone?.SetPaused(true);
        acousticNotes.Reset();
        Array.Clear(ignoreToneUntil, 0, ignoreToneUntil.Length);
        lastWindowAt = float.NegativeInfinity;
        if (macAudio != null) macAudio.Route = null;
        mac?.Stop();
        mac = null;
#if UNITY_ANDROID && !UNITY_EDITOR
        if (usbMidi != null) { usbMidi.Call("stop"); usbMidi.Dispose(); usbMidi = null; }
#endif
        reader?.Stop();
        reader = null;
        usbConnected = bridgeConnected = bridgeHasKeys = false;
        midiSound?.Silence();
        HasMidiInput = false;
        Array.Clear(held, 0, held.Length);
        Array.Clear(pauseKeys, 0, pauseKeys.Length);
        MidiInputReset?.Invoke();
        ClearTutorialInput();
        if (IsTutorial) Status = TutorialPrompt();
        Array.Clear(auditionEnds, 0, auditionEnds.Length);
        MidiStatus = "Plug keyboard into Quest";
    }

    private void Update()
    {
        TickScaleMetronome(Time.unscaledTime);
        midiSound?.Tick(Time.unscaledDeltaTime);
        if (mac != null && mac.Output == null && Time.unscaledTime >= nextAddressCheck)
        {
            nextAddressCheck = Time.unscaledTime + 2;
            try { wifiAddress = PianoMacSession.Address(); }
            catch (Exception) { wifiAddress = "See headset Wi-Fi IP"; }
        }
#if UNITY_ANDROID && !UNITY_EDITOR
        if (usbMidi != null)
        {
            for (int i=0; i<256; i++)
            {
                int packet = usbMidi.Call<int>("poll");
                if (packet == 0) break;
                int type = packet >> 16;
                if (type == 0xfe || type == 0xff)
                {
                    ResetMidiKeys();
                    usbConnected = type == 0xfe;
                    UpdateConnectionStatus();
                }
                else if (usbConnected) DispatchMidi(packet, DateTime.UtcNow);
            }
        }
#endif
        if (AcousticMode && !paused && microphone != null) PollAcoustic(DateTime.UtcNow);
        var input = WifiMode ? mac?.Messages : reader?.Messages;
        while (input != null && input.TryDequeue(out var message))
        {
            int type = message.Packet >> 16;
            if (type == 0xfe || type == 0xff)
            {
                bridgeConnected = type == 0xfe;
                bridgeHasKeys = bridgeConnected && (message.Packet & 0xff00) != 0;
                if (!usbConnected && !bridgeHasKeys) ResetMidiKeys();
                UpdateConnectionStatus();
            }
            else if (!usbConnected) DispatchMidi(message.Packet, message.Received);
        }
        if (IsTutorial) TickTutorial(DateTime.UtcNow);
        UpdateFlightSound();
    }

    private void UpdateConnectionStatus()
    {
        HasMidiInput = usbConnected || bridgeHasKeys;
        MidiStatus = usbConnected ? "USB keyboard connected" :
            bridgeConnected ? (bridgeHasKeys ? "Computer keyboard connected" : "Computer connected · plug in keyboard") :
            WifiMode ? "Waiting for computer" : "Plug keyboard into Quest";
    }

    private void PollAcoustic(DateTime now)
    {
        int sampleRate = microphone.SampleRate;
        if (acousticRate != sampleRate)
        {
            acousticRate = sampleRate;
            acousticDetector = new PianoAcousticDetector(sampleRate);
            acousticWindow = new float[acousticDetector.WindowSize];
        }
        bool fresh = microphone.TryRead(acousticWindow);
        MidiStatus = microphone.Status;
        if (HasMidiInput && (!microphone.Capturing || Time.unscaledTime - lastWindowAt > .25f))
        {
            acousticNotes.Reset();
            ResetMidiKeys();
            HasMidiInput = false;
        }
        if (!fresh || sampleRate != microphone.SampleRate) return;
        lastWindowAt = Time.unscaledTime;
        HasMidiInput = true;
        Array.Clear(acousticHints, 0, acousticHints.Length);
        ReadFingerHints?.Invoke(acousticHints);
        DateTime captured = now.AddSeconds(-.5 * acousticWindow.Length / sampleRate);
        if (PreviewBeat >= 0) previewTailUntil = Time.unscaledTime + .12f;
        if (Time.unscaledTime < previewTailUntil) Array.Clear(strengths, 0, strengths.Length);
        else
        {
            acousticDetector.Analyze(acousticWindow, AcousticLow, AcousticHigh, acousticHints, strengths);
            for (int note = 0; note < strengths.Length; note++)
                if (Time.unscaledTime < ignoreToneUntil[note]) strengths[note] = 0;
        }
        acousticNotes.Update(strengths, captured, acousticPress, acousticLift, acousticDetector.StrikeOnset, acousticHints);
    }

    private void DispatchMidi(int packet, DateTime received)
    {
        int value = (packet >> 8) & 127;
        switch (packet >> 16)
        {
            case 0x90: NoteOn(value, packet & 127, received); break;
            case 0x80: NoteOff(value, received); break;
            case 0xb0: if (value == 64) midiSound?.Sustain((packet & 127) >= 64); break;
            case 0xfc: ResetMidiKeys(); break;
        }
    }
    private void ResetMidiKeys()
    {
        InterruptGuidedCheckpoint();
        Flight?.RestartRound();
        midiSound?.Silence();
        Array.Clear(held, 0, held.Length);
        Array.Clear(pauseKeys, 0, pauseKeys.Length);
        MidiInputReset?.Invoke();
        ClearTutorialInput();
        if (IsTutorial) Status = TutorialPrompt();
    }

    // One reader and queue per active session keeps old socket events out after resume.
    private sealed class BridgeReader
    {
        public readonly ConcurrentQueue<(int Packet, DateTime Received)> Messages =
            new ConcurrentQueue<(int, DateTime)>();
        private readonly int port;
        private readonly object gate = new object();
        private volatile bool stopped;
        private TcpClient client;

        internal BridgeReader(int port)
        {
            this.port = port;
            new Thread(Read) { IsBackground = true, Name = "Piano MIDI input" }.Start();
        }

        private static readonly byte[] BeatPacket={0xF8}, AccentPacket={0xFA};
        internal bool SendBeat(bool accent) => Send(accent ? AccentPacket : BeatPacket);
        internal bool SendPitch(int pitch,float gain) =>
            Send(new[]{(byte)0x90,(byte)pitch,(byte)Math.Max(1,Math.Min(127,(int)(gain*255)))});
        private bool Send(byte[] packet)
        {
            lock (gate)
            {
                try
                {
                    var socket=client?.Client;
                    if (socket!=null && socket.Connected && socket.Poll(0,SelectMode.SelectWrite))
                        return socket.Send(packet)==packet.Length;
                }
                catch (ObjectDisposedException) { }
                catch (SocketException) { }
                return false;
            }
        }

        internal void Stop()
        {
            lock (gate)
            {
                stopped = true;
                client?.Close();
            }
        }

        private void Read()
        {
            byte[] frame = new byte[3];
            while (!stopped)
            {
                bool connected = false;
                using (var socket = new TcpClient(AddressFamily.InterNetwork))
                {
                    try
                    {
                        lock (gate)
                        {
                            if (stopped) return;
                            client = socket;
                        }
                        socket.Connect(IPAddress.Loopback, port);
                        connected = true;
                        var stream = socket.GetStream();
                        while (!stopped)
                        {
                            int used = 0;
                            while (used < frame.Length)
                            {
                                int count = stream.Read(frame, used, frame.Length - used);
                                if (count == 0) throw new EndOfStreamException();
                                used += count;
                            }
                            Messages.Enqueue(((frame[0] << 16) | (frame[1] << 8) | frame[2], DateTime.UtcNow));
                        }
                    }
                    catch (IOException) { }
                    catch (SocketException) { }
                    catch (ObjectDisposedException) { }
                    finally
                    {
                        lock (gate) client = null;
                        if (connected) Messages.Enqueue((0xFF0000, DateTime.UtcNow));
                    }
                }
                if (!stopped) Thread.Sleep(1000);
            }
        }
    }
}
