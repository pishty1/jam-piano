// Run with Tests/run_tutorial_check.sh. Unity audio
// calls are recorded below; the grading, MIDI input, controller audition and tone
// synthesis paths are the production implementation.
#if TUTORIAL_HOST
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

class TutorialPracticeCheck
{
    static readonly DateTime Epoch=DateTime.UtcNow;
    static void Require(bool ok,string why){if(!ok)throw new Exception(why);}
    static object Call(object target,string name,Type[] sig,params object[] args) =>
        target.GetType().GetMethod(name,BindingFlags.Instance|BindingFlags.NonPublic,null,sig,null).Invoke(target,args);
    static void Press(PianoPractice p,int note,int ms) => Call(p,"NoteOn",new[]{typeof(int),typeof(int),typeof(DateTime)},note,96,Epoch.AddMilliseconds(ms));
    static void Lift(PianoPractice p,int note,int ms) => Call(p,"NoteOff",new[]{typeof(int),typeof(DateTime)},note,Epoch.AddMilliseconds(ms));
    static void Tick(PianoPractice p,int ms)=>Call(p,"TickTutorial",new[]{typeof(DateTime)},Epoch.AddMilliseconds(ms));
    static void Main(string[] args)
    {
        var p=new PianoPractice();
        Call(p,"Awake",Type.EmptyTypes);
        var backing=AudioSource.All[1];
        p.StartExercise(PianoPractice.GuideTones);
        Require(p.ExerciseNames.SequenceEqual(new[] {"Ode to Joy · Two hands","Minor guide tones","Progression in C","A major","Walzer h-moll · Chopin","Prelude in C# minor · Rachmaninoff","Gnossienne No. 1 · Satie","Invention No. 1 · Bach","Aurora · Scale explorer","Paper Flight · Improvisation","New World Largo · Dvořák","Minuet in G · Petzold","Prelude in A · Chopin Op. 28 No. 7","Prelude in C · Bach BWV 846","Waltz in A minor · Chopin B.150"}) && p.ExerciseName=="Minor guide tones" && p.IsTutorial && p.TargetNote==67,"guide tone exercise unavailable");
        Require(!p.HasMidiInput && p.StepIndex==0 && p.LastPlayedNote==-1 && !p.HasHeldNotes,"backing input graded");
        Require(p.TutorialStage.Contains("Am7♭5") && p.TutorialHint.Contains("seventh"),"opening chord or educational hint missing");
        Press(p,65,0);Tick(p,340);Lift(p,65,370);
        Require(p.StepIndex==0,"wrong note advanced");
        Press(p,67,400);Lift(p,67,650);
        Require(p.StepIndex==0 && p.Status.Contains("Try again"),"too short hold credited");
        Press(p,67,700);Press(p,64,710);Tick(p,1100);Lift(p,67,1120);Lift(p,64,1130);
        Require(p.StepIndex==0,"whole chord graded");
        Press(p,67,1200);Tick(p,1550);Press(p,67,1570);Tick(p,1990);
        Require(p.Status.Contains("Release") && p.StepIndex==0 && backing.Notes.Count==5,"held G advanced into the second G");
        Lift(p,67,2000);
        Require(p.StepIndex==1 && p.TargetNote==67 && p.TutorialStage.Contains("D7sus4"),"next chord incorrect");
        Tick(p,2500);Require(p.StepIndex==1 && backing.Notes.Count==10,"backing advanced tutorial");
        Press(p,67,2600);Lift(p,67,2950);
        Require(p.StepIndex==2 && p.TargetNote==66 && p.TutorialStage.Contains("D7"),"rearticulated G failed");
        Press(p,66,3000);Lift(p,66,3400);
        Require(p.StepIndex==3 && p.TargetNote==67 && p.TutorialStage.Contains("Gm6"),"resolution target incorrect");
        Press(p,67,3500);Tick(p,3810);Require(!p.TutorialCompleted,"complete before release");
        Lift(p,67,3900);
        Require(!p.IsPracticing && p.TutorialCompleted && p.StepIndex==4,"completion missing");
        int[] original={45,60,63,67,69,38,60,62,67,69,38,60,62,66,69,43,62,64,67,70};
        Require(backing.Notes.SequenceEqual(original.Select(PianoPractice.NoteName)),"wrong voicings, missing bass, or extra chord attack");
        Require(backing.Levels.Count(v=>v<.08f)==16 && backing.Levels.Max()<.2f,"unbounded backing volume");
        p.RepeatExercise();
        Require(p.IsTutorial && !p.TutorialCompleted && p.StepIndex==0,"replay broken");
        // Controller plays a single simulated input for a finite duration and needs no USB bridge.
        p.Audition(67);Call(p,"TickTutorial",new[]{typeof(DateTime)},DateTime.UtcNow.AddSeconds(.6));
        Require(p.StepIndex==1 && AudioSource.All[0].Notes.Last()=="G4","pointed key failed");
        p.StopExercise();Press(p,60,5000);
        p.StartExercise(PianoPractice.GuideTones);
        Press(p,67,5300);Tick(p,5750);Lift(p,60,5800);Lift(p,67,5810);
        Require(p.StepIndex==0,"exercise start counted an already held chord");
        Press(p,67,5900);Call(p,"ResetMidiKeys",Type.EmptyTypes);Tick(p,6300);
        Require(p.StepIndex==0 && !p.HasHeldNotes,"disconnect credited held response");
        p.StopExercise();Require(!p.IsPracticing && !p.TutorialCompleted,"stop failed");
        p.StartExercise(PianoPractice.AuroraScales);
        p.Audition(61);
        Require(p.StepIndex==0,"Unexpected pitch advanced the aurora lesson");
        foreach(int n in new[]{60,62,64,65,67,69,71,72}) { p.NoteOn(n,90); p.NoteOff(n); }
        Require(p.StepIndex==8 && p.Tonality.Mode==0 && p.Tonality.Root==0,"Major observation");
        p.Audition(67);
        Require(p.StepIndex==8,"Improvisation advanced without player confirmation");
        p.Audition(48);
        foreach(int n in new[]{60,62,63,65,67,68,70,72}) p.Audition(n);
        Require(p.StepIndex==17 && p.Tonality.Mode==1 && p.Tonality.Root==0,"Minor observation");
        p.Audition(48);
        Require(p.TutorialCompleted,"Aurora lesson did not finish");
        p.StartExercise(PianoPractice.AuroraScales);
        p.SetGesturePause(true,Epoch);
        Time.unscaledTime+=1;
        Press(p,60,1000);
        Require(p.KeyDownForDisplay(60) && !p.IsHeld(60),"Paused MIDI key should animate independently of the lesson");
        Time.unscaledTime+=1;
        Require(p.KeyDownForDisplay(60),"Held paused note lost its animation");
        Lift(p,60,1100);
        Require(!p.KeyDownForDisplay(60),"Released paused note stayed down");
        p.Audition(70);
        Require(p.KeyDownForDisplay(70) && !p.IsHeld(70),"Paused controller tap should animate");
        Time.unscaledTime+=1;
        Require(!p.KeyDownForDisplay(70),"Paused controller animation stayed down");
        Press(p,65,1200);Tick(p,5000);
        Require(p.GesturePaused && p.StepIndex==0,"Pause graded a note");
        p.SetGesturePause(false,Epoch.AddSeconds(6));
        Require(p.KeyDownForDisplay(65) && !p.IsHeld(65),"Resume adopted a paused note as tutorial input");
        Lift(p,65,6050);
        Time.unscaledTime+=1;
        Require(!p.KeyDownForDisplay(65) && p.StepIndex==0,"Paused note release advanced the lesson");
        Time.unscaledTime=0;
        Press(p,60,6100);Lift(p,60,6200);
        Require(p.StepIndex==1,"Resume lost tutorial position");
        p.StartExercise(PianoPractice.RachmaninoffPrelude,PianoSectionPractice.MenuChoice);
        p.Sections.Begin(Epoch,2);
        p.SetGesturePause(true,Epoch.AddSeconds(.25));
        Tick(p,20250);
        p.SetGesturePause(false,Epoch.AddSeconds(20.25));
        float prior=p.Sections.Beat;
        Tick(p,20500);
        Require(p.Sections.Running && Math.Abs(p.Sections.Beat-prior-1)<.001,
            "Play-along counted paused time or restarted the attempt");
        p.StopExercise();
        CheckFlight();
        CheckScaleAndMenu(p);
        CheckScaleExplorer(p);
        CheckTonnetz(p);
        CheckFunkJam();
        CheckJamBrowser();
        CheckRefinementGesture();
        CheckLessonTwo(p,args[0]);
        var leading=new PianoVoiceLeading();
        leading.Reset();
        void Chord(float t,params int[] notes){
            Array.Clear(leading.Held,0,128);
            foreach(int n in notes)leading.Held[n]=true;
            leading.Observe(t,true);leading.Observe(t+.11f,true);
        }
        Chord(0,60,64,67);Chord(.3f,60,63,67);
        Require(leading.Destination[60]==60 && leading.Destination[64]==63 && leading.Destination[67]==67,"Chromatic voice leading");
        Chord(.6f,63,67,72);
        Require(leading.Destination[60]==72 && leading.Arrival[72],"Octave inversion");
        leading.Observe(4,false);Chord(4.2f,50,54,57);
        Require(leading.Destination[63]<0 && !leading.Arrival[50],"Stale chord across rest");
        void Voicing(float t,int root,params int[] pitches){
            Array.Clear(leading.Held,0,128);
            foreach(int n in pitches)leading.Held[n]=true;
            leading.Observe(t,true,root);leading.Observe(t+.12f,true,root);
        }
        leading.Reset();
        Voicing(0,7,55,59,62,65);Voicing(.4f,0,48,55,63);
        Require(leading.Resolution==PianoVoiceLeading.Release.Dominant,"G7 to C minor release");
        Voicing(.8f,0,48,53,55);Voicing(1.2f,0,48,52,55);
        Require(leading.Resolution==PianoVoiceLeading.Release.Suspension,"Csus4 to C release");
        Voicing(1.6f,0,52,55,60);
        Require(leading.Resolution==PianoVoiceLeading.Release.None,"Inversion retriggered cadence");
        CheckContinuousDrill();
        CheckChopinSections();
        CheckGuidedTempo();
        foreach(int piece in new[]{PianoPractice.ChopinWaltz,PianoPractice.RachmaninoffPrelude,PianoPractice.BachInvention})
        {
            CheckPhraseLab(piece);
            CheckFastRetry(piece);
            CheckWaveRest(piece);
            CheckOptionalBlind(piece);
        }
        CheckStrikeFeedback();
        CheckDigitalPiano();
        AcousticInputCheck.Run();
        CheckConcertPiece(PianoPractice.ChopinWaltz,836);
        CheckLevels(PianoPractice.RachmaninoffPrelude,TwoHandScores.Prelude.Passages[0],61,true,"16/16 · Step 1/1");
        CheckLevels(PianoPractice.BachInvention,TwoHandScores.Bach.Passages[0],22,false,"6/6 · Step 2/2");
        CheckConcertPiece(PianoPractice.RachmaninoffPrelude,544);
        CheckConcertPiece(PianoPractice.SatieGnossienne,416,"Gnossienne No. 1");
        CheckConcertPiece(PianoPractice.BachInvention,335,"Bar 1 / 22");
        CheckConcertPiece(PianoPractice.DvorakLargo,22,"Bar 1 / 8");
        CheckConcertPiece(PianoPractice.PetzoldMinuet,64,"Bar 1 / 16");
        CheckConcertPiece(PianoPractice.ChopinAPrelude,48);
        CheckConcertPiece(PianoPractice.BachCPrelude,64,"Bar 1 / 4",TwoHandScores.OpeningChoice);
        CheckConcertPiece(PianoPractice.BachCPrelude,545,"Bar 1 / 35");
        CheckConcertPiece(PianoPractice.ChopinWaltzB150,70,"Pickup",TwoHandScores.OpeningChoice);
        CheckConcertPiece(PianoPractice.ChopinWaltzB150,381);
        Console.WriteLine("Chopin Op. 28 No. 7, Bach BWV 846 and Chopin B.150 passed every guided step, ending and replay, including both opening excerpts.");
        var listener=new PianoScaleListener();
        var families=new[]{new[]{0,2,4,5,7,9,11},new[]{0,2,3,5,7,8,10},new[]{0,2,3,5,7,8,11},
            new[]{0,2,3,5,7,9,10},new[]{0,2,4,5,7,9,10}};
        for(int family=0;family<families.Length;family++)
            for(int tonic=0;tonic<12;tonic++)
            {
                listener.Reset();
                float time=0;
                foreach(int step in families[family])listener.Press(48+tonic+step,time+=.25f);
                listener.Press(60+tonic,time+.25f);
                Require(listener.Mode==family && listener.Root==tonic,"Tonal family or transposition mismatch");
            }
        listener.Reset();
        for(int i=0;i<12;i++)listener.Press(60+i,i*.2f);
        Require(listener.Mode<0,"Chromatic passage should remain undecided");
        CheckEnergy();
        var auroraPractice=new PianoPractice();
        auroraPractice.StartExercise(PianoPractice.AMajorScale);
        auroraPractice.NoteOn(60,30);auroraPractice.NoteOn(72,110);
        var voices=auroraPractice.AuroraVoices;
        Require(voices[60].strength>0 && voices[72].strength>voices[60].strength,"Octaves retain separate voices and dynamics");
        auroraPractice.NoteOff(60);
        Require(!float.IsPositiveInfinity(voices[60].release) && float.IsPositiveInfinity(voices[72].release),"Release only one chord voice");
        auroraPractice.NoteOn(60,127);
        Require(voices[60].strength==1 && float.IsPositiveInfinity(voices[60].release),"Repeated note restarts the envelope");
        auroraPractice.SetMenuOpen(true);
        auroraPractice.NoteOn(67,90);
        Require(voices.All(v=>v.strength==0),"Menu notes and earlier trails stay out of the aurora");
        CheckRhythmStreak();
        CheckTwoHands(p,backing);
        CheckOdeRetry();
        CheckEarlyLargoChord();
        CheckProjectedSlowdown();
        CheckFallingNotes(p,backing);
        Console.WriteLine("Four original five-note voicings played once; 300ms single-note hold/release, retries, repeated G, replay, controller audition, disconnect and tutorial catalog passed.");
    }
    static void CheckPhraseLab(int piece)
    {
        var p=new PianoPractice();
        p.StartExercise(piece,PianoPhraseLab.Choice);
        var lab=p.Phrase;
        int home=piece==PianoPractice.BachInvention?60:piece==PianoPractice.ChopinWaltz?59:61;
        int ms=0;
        void Play(int note) { Press(p,note,ms); Lift(p,note,ms+1); }
        void Ready()
        {
            do {ms+=10;Tick(p,ms);Require(ms<150000,"Phrase lab stalled");}
            while(lab.Listening && !p.TutorialCompleted);
        }
        foreach(var ending in new[]{home+2,home,home})
        {
            Ready();
            Require(lab.Lit(home),"Missing exploration palette");
            for(int j=0;j<lab.Count;j++){ms+=120;Play(j==lab.Count-1?ending:home+7);}
        }
        for(int pass=0;pass<(piece==PianoPractice.RachmaninoffPrelude?3:2);pass++)
        {
            Ready();
            Require(lab.Written==(pass>0),"Only the written phrase should identify exact pitches");
            if(pass==1)
            {
                while(lab.Cursor(Epoch.AddMilliseconds(ms),p.BeatsPerSecond)<-.15f*p.BeatsPerSecond){ms+=5;Tick(p,ms);}
                int note=lab.Target; Play(note);
                Require(lab.Listening && p.StrikeAt(note,out _)==PianoPractice.StrikeTiming.Early,"Written motif should replay an early attack");
                Ready();
            }
            for(int i=0;i<lab.Count;i++)
            {
                while(lab.Cursor(Epoch.AddMilliseconds(ms),p.BeatsPerSecond)<lab.Offset(i)){ms+=5;Tick(p,ms);}
                if(pass==2)Play(lab.Pitch(i)-12);
                Play(pass==0?home:lab.Pitch(i));
            }
        }
        Ready();
        Require(lab.Title=="Make it yours","Missing variation");
        for(int j=0;j<lab.Count;j++){ms+=140;Play(home+7);}
        Ready();ms+=10;Tick(p,ms);
        Require(p.TutorialCompleted,"Phrase lab did not finish");
        p.RepeatExercise();Require(p.Phrase.Title=="Find home","Wrong replay mode");
    }

    static void CheckWaveRest(int piece)
    {
        var music=new PianoPractice();
        music.StartExercise(piece,PianoSectionPractice.MenuChoice);
        Tick(music,0);
        Require(music.Sections.Running,"First wave should start immediately");
        Press(music,60,100);
        Tick(music,60000);
        Require(!music.Sections.Running,"Graded wave should finish");
        Tick(music,65000);
        Lift(music,60,66000);
        Tick(music,66000);
        Tick(music,68999);
        Require(!music.Sections.Running,"Restart cut short the three-second release break");
        Tick(music,69000);
        Require(music.Sections.Running,"Next wave should start its lead-in after the break");
    }

    static void CheckFastRetry(int piece)
    {
        var course=new PianoSectionPractice(piece);
        foreach(float bps in new[]{.30f,.60f,.90f,1.20f})
            Require(Math.Abs(PianoFallingNotes.ProjectedLeadBeats(bps)/bps-2)<.0001,"Projected travel must take two seconds at every practice tempo");
        const float speed=.3f;
        course.Begin(Epoch,speed,25);
        var level=course.Current;
        Require(course.Beat==level.Start-course.CountIn,"Fresh Prelude should give the full count-in");
        var last=Epoch.AddSeconds((level.LastAttack-course.Beat)/speed);
        Require(!course.FinishAttempt(last.AddSeconds(.21)),"Retry cut off the late grading window");
        Require(course.FinishAttempt(last.AddSeconds(.53)) && course.QuickRetry && course.Index==0,
            "Slow Prelude should loop promptly after the last attack");
        Require(!course.LastPassed && course.LastScore==0 && course.NotesHit==0 && course.NotesExpected>0,"Missed attempt must show a zero-score retry");
        var audio=course.MakeGuide(speed).Samples;
        course.Begin(last.AddSeconds(.53),speed,25);
        Require(Math.Abs((level.FirstAttack-course.Beat)/speed-2)<.001 && course.PreparingRetry,
            "Slow retry should allow a full two-second descent");
        var first=level.Events.First(e=>e.At==level.FirstAttack);
        var offset=course.Press(first.Notes[0],last.AddSeconds(2.53));
        Require(offset.HasValue && Math.Abs(offset.Value)<.001 && audio[48000+20]!=0 && audio[47900]==0,
            "Retry audio and grading must agree on the first attack");
    }

    static void CheckOptionalBlind(int piece)
    {
        var music=new PianoPractice();
        music.SetBlindTests(false);
        music.StartExercise(piece,PianoSectionPractice.MenuChoice);
        var course=music.Sections;
        Require(!course.BlindTests,"Piece must inherit blind-test preference");
        void Complete(int tempo)
        {
            course.Begin(Epoch,1,tempo);
            var level=course.Current;
            float start=course.Beat;
            foreach(var e in level.Events)
                foreach(int pitch in e.Notes) course.Press(pitch,Epoch.AddSeconds(e.At-start));
            Require(course.FinishAttempt(Epoch.AddSeconds(level.End-start+1)),"Round did not finish");
            Require(course.LastPassed && course.LastScore==100 && course.NotesHit==course.NotesExpected,"Perfect take must display a full rail and a pass");
        }
        Complete(100);Complete(100);
        Complete(50);Complete(50);
        Require(course.Index==2 && course.NextTempo==60 && !course.FinalTest,"Optional test bypassed tempo gate");
        Complete(100);Complete(100);
        Require(course.Index==3 && !course.FinalTest,"Recall must unlock chunk with blind tests off");
        music.SetBlindTests(true);
        Complete(100);Complete(100);
        Require(course.Index==3 && course.FinalTest,"Re-enabled blind round missing");
    }

    static void CheckGuidedTempo()
    {
        var practice=new PianoPractice();
        practice.StartExercise(PianoPractice.AMajorScale);
        for(int i=0;i<3;i++){Press(practice,48,i*100);Lift(practice,48,i*100+10);}
        Require(practice.TempoPercent==90,"Repeated wrong notes should slow guided practice");
        for(int i=0;i<5;i++)
        {
            int note=practice.TargetNote;
            practice.TrackLanding(0,Epoch.AddSeconds(i+1));
            Press(practice,note,(i+1)*1000);Lift(practice,note,(i+1)*1000+20);
        }
        Require(practice.TempoPercent==95,"Four clean steps should restore five tempo points");
    }
    static void CheckContinuousDrill()
    {
        var music=new PianoPractice();
        foreach (int piece in new[]{PianoPractice.TwoHandOde,PianoPractice.DvorakLargo,PianoPractice.PetzoldMinuet,
            PianoPractice.ChopinAPrelude,PianoPractice.ChopinWaltzB150,PianoPractice.BachCPrelude,PianoPractice.SatieGnossienne,
            PianoPractice.BachInvention,PianoPractice.RachmaninoffPrelude,PianoPractice.ChopinWaltz})
        {
            music.StartExercise(piece,PianoSectionPractice.DrillChoice);
            var drill=music.Sections;
            Require(music.TempoPercent==25 && drill.Continuous,"Start each piece at quarter speed");
            Require(drill.Levels.Where(l=>!l.Review).Sum(l=>l.Events.Sum(e=>e.Notes.Length))==
                PianoPractice.PieceNoteCount(piece),"Pair coverage for "+piece);
            var pairs=drill.Levels.Where(l=>!l.Review).ToArray();
            var cumulativeEnds=new List<float>();
            for(int pairCount=4;pairCount<pairs.Length;pairCount*=2)
                cumulativeEnds.Add(pairs[pairCount-1].End);
            cumulativeEnds.Add(pairs.Last().End);
            Require(drill.Levels.Where(l=>l.Review && l.Start==0 && l.End>pairs[1].End)
                .Select(l=>l.End).SequenceEqual(cumulativeEnds),"Missing or duplicate cumulative review for "+piece);
            drill.Begin(Epoch,1,25);
            DateTime start=Epoch.AddSeconds(-drill.Beat);
            void Take(int count,bool extra=false)
            {
                var level=drill.Current;
                double secondsPerBeat=25.0/drill.AttemptTempo;
                var strikes=level.Events.SelectMany(e=>e.Notes.Select(n=>(e.At,n))).Distinct().Take(count);
                if(extra)drill.Press(0,start);
                foreach(var strike in strikes)
                    drill.Press(strike.n,start.AddSeconds((strike.At-level.Start)*secondsPerBeat));
                start=start.AddTicks((long)Math.Round((level.End-level.Start)*secondsPerBeat*TimeSpan.TicksPerSecond));
                Call(music,"TickTutorial",new[]{typeof(DateTime)},start.AddMilliseconds(2));
                if(drill.Running)Require(Math.Abs(drill.Beat-drill.Current.Start)<.01f,"Unexpected lead-in");
            }
            float blockStart=0,covered=0;
            for(int i=0;i<drill.Levels.Length;i++)
            {
                var level=drill.Current;
                int notes=drill.NotesExpected;
                Require(drill.Index==i,"Skipped drill stage");
                int needed=(notes*7+9)/10;
                if(level.Review)
                {
                    Require((level.Start==blockStart || level.Start==0) && level.End==covered && music.TempoPercent==50,
                        "Review must cover the current block or the whole learned passage at half speed");
                    Take(needed-1);
                    Require(drill.Running && drill.Index==i && !drill.LastPassed,"Below 70% unlocked the block");
                    if(piece==PianoPractice.TwoHandOde && level.Name=="Bars 1–8 · review")
                    {
                        for(int miss=2;miss<=10;miss++) Take(needed-1);
                        Require(drill.Index==i && music.TempoPercent==40,"Slow a difficult cumulative review");
                        Take(needed);
                        Require(drill.Index==i && music.TempoPercent==50,"Pass at 40% must retry the review at 50%");
                        Take(needed-1);
                        Require(music.TempoPercent==50,"Passing resets the failure streak");
                    }
                    Take(needed);
                    blockStart=covered;
                }
                else
                {
                    Require(level.Start==covered && music.TempoPercent==25,"Every pair starts at quarter speed");
                    covered=level.End;
                    Take(needed-1);
                    Require(drill.Index==i && music.TempoPercent==25,"Weak pair should loop at quarter speed");
                    Take(needed);
                    Require(drill.Index==i && drill.LastScore==100*needed/notes && music.TempoPercent==50,
                        "A passing 70% score should unlock a half-speed take of the same pair");
                    if (piece==PianoPractice.TwoHandOde && i==0)
                    {
                        foreach(int speed in new[]{50,40,30})
                        {
                            for(int miss=1;miss<=10;miss++)
                            {
                                Take(needed-1);
                                int next=miss<10 ? speed : Math.Max(25,speed-10);
                                Require(drill.Index==i && music.TempoPercent==next,"Ten misses per tempo before slowing");
                            }
                        }
                        for(int miss=0;miss<11;miss++) Take(0);
                        Require(music.TempoPercent==25,"Quarter-speed floor");
                        foreach(int speed in new[]{30,40,50})
                        {
                            Take(needed);
                            Require(drill.Index==i && music.TempoPercent==speed,"Recover one speed on the same pair");
                        }
                    }
                    Take(needed-1);
                    Require(drill.Index==i && music.TempoPercent==50,"Weak half-speed pair must repeat");
                    Take(needed);
                }
            }
            Require(music.TutorialCompleted && drill.PassCount==drill.Levels.Length,"Final block completion");
            music.RepeatExercise();
            Require(music.Sections.Index==0 && music.TempoPercent==25,"Replay should start at the first pair");
        }
        music.StartExercise(PianoPractice.TwoHandOde,PianoSectionPractice.DrillChoice);
        var ode=music.Sections;
        ode.Begin(Epoch,1,25);
        var downbeat=Epoch.AddSeconds(-ode.Beat);
        Require(ode.PositionLabel.StartsWith("Count in"),"Show lead-in before the pair");
        ode.FinishAttempt(downbeat.AddSeconds(7));
        Require(ode.PositionLabel=="Bar 2  ·  2 of 2  ·  Beat 4/4","Show last beat of the second bar");
        ode.FinishAttempt(downbeat);
        Require(ode.DrillAction(48,false)==PianoPractice.KeyAction.Press &&
            ode.DrillAction(80,true)==PianoPractice.KeyAction.Lift,"Drill press and lift labels");
        foreach(var e in ode.Current.Events)
            foreach(int n in e.Notes)ode.Press(n,downbeat.AddSeconds(e.At));
        Require(ode.DrillAction(48,true)==PianoPractice.KeyAction.Hold,"Drill hold label");
        var repeat=downbeat.AddSeconds(ode.Current.End);
        ode.Press(64,repeat.AddMilliseconds(-50));
        ode.FinishAttempt(repeat.AddMilliseconds(5));
        Require(ode.PositionLabel=="Bar 1  ·  1 of 2  ·  Beat 1/4","Reset bar display on repeat");
        Require(ode.Index==0 && ode.AttemptTempo==50 && ode.NotesHit==1,
            "Early downbeat must carry into the half-speed repeat");
        // Exercise the MIDI handler and real practice tempo across the review
        // boundary, including the note that lands as the next pair starts.
        music.RepeatExercise();
        Tick(music,0);
        ode=music.Sections;
        double firstBeatMs=-1000.0*ode.Beat/music.BeatsPerSecond;
        for(int take=0;take<6;take++)
        {
            var level=ode.Current;
            double beatMs=1000.0/music.BeatsPerSecond;
            foreach(var attack in level.Events.GroupBy(e=>e.At))
            {
                int at=(int)Math.Round(firstBeatMs+(attack.Key-level.Start)*beatMs);
                var pitches=attack.SelectMany(e=>e.Notes).Distinct().ToArray();
                foreach(int pitch in pitches)Press(music,pitch,at);
                foreach(int pitch in pitches)Lift(music,pitch,at+20);
            }
            if(take==4)
            {
                int at=(int)Math.Round(firstBeatMs+(level.End-level.Start)*beatMs)-300;
                for(int extra=0;extra<ode.NotesExpected;extra++){Press(music,0,at);Lift(music,0,at);}
                Require(ode.NotesHit==ode.NotesExpected && ode.HitFraction<1 &&
                    ode.DrillScoreLabel.Contains("goal 70%"),"Display must include review penalties");
            }
            firstBeatMs+=(level.End-level.Start)*beatMs;
            Tick(music,(int)Math.Ceiling(firstBeatMs));
            if(take==4)Require(ode.Current.Review && !ode.LastPassed,"Sub-70% score must retry the review");
        }
        Require(ode.Current.Name=="Bars 5–6" && ode.LastScore==100 && music.TempoPercent==25 &&
            ode.Feedback.Contains("Bars 5–6"),"Passing review via MIDI must open and identify the next pair");
        Press(music,ode.Current.Pitches[0][0],(int)Math.Ceiling(firstBeatMs));
        Require(ode.NotesHit==1,"First strike of bars 5–6 was not graded");
        Call(music,"Awake",Type.EmptyTypes);
        var output=AudioSource.All[AudioSource.All.Count-2];
        void Mark(int note,double offset)=>Call(music,"MarkStrike",new[]{typeof(int),typeof(double?)},note,(double?)offset);
        void Hear(){Time.unscaledTime+=.05f;Call(music,"LateUpdate",Type.EmptyTypes);}
        Mark(60,-.1);Mark(64,.01);Hear();
        Mark(60,0);Hear();
        Mark(60,.1);Hear();
        Require(output.Notes.SequenceEqual(new[]{"Timing Early","Timing OnBeat","Timing Late"}),
            "One directional timing sound per chord");
        Time.unscaledTime=0;
        Console.WriteLine("Continuous two-bar drill: all ten pieces passed quarter/half-speed pair gates, 70% block and cumulative reviews, retries, completion and replay.");
    }

    static void CheckChopinSections()
    {
        var trial=new PianoSectionPractice();
        for(int attempt=0;attempt<3;attempt++)
        {
            trial.Begin(Epoch,1);
            foreach(var e in trial.Current.Events)
                foreach(int note in e.Notes)
                    trial.Press(note,Epoch.AddSeconds(e.At-trial.Beat+(attempt==0?.10:0)));
            for(int i=0;i<(attempt==1?1:0);i++) trial.Press(85,Epoch.AddSeconds(trial.Current.FirstAttack-trial.Beat+.10));
            trial.FinishAttempt(Epoch.AddSeconds(10));
            Require(trial.Index==(attempt<2?0:1),"Late attacks or an extra note must prevent a pass");
        }
        var p=new PianoPractice();
        p.StartExercise(PianoPractice.ChopinWaltz,PianoSectionPractice.MenuChoice);
        var course=p.Sections;
        Require(course.Levels.Length==179 && course.Current.Events.All(e=>e.Left) &&
            course.Levels[1].Events.All(e=>!e.Left),"Missing hand warm-ups or levels");
        Require(course.Levels.Skip(2).Where((l,i)=>i%4==3).SelectMany(l=>l.Events).SequenceEqual(TwoHandScores.Waltz.Passages[0].Events),
            "Chopin sections lost or duplicated events");
        Require(course.Levels[2].Start==course.Levels[4].Start && course.Levels[3].End<course.Levels[4].End,"Cumulative bar unlocks");
        trial.Begin(Epoch,1);
        int first=trial.Current.Events[0].Notes[0];
        trial.Press(first,Epoch.AddSeconds(2));
        Require(trial.Early(first),"Premature attack should flash");
        trial.FinishAttempt(Epoch.AddSeconds(15));
        Require(trial.Feedback.Contains("1 early"),"Early penalty missing");
        Require(trial.LastResult.Contains("work on bar") && trial.LevelLabel.Contains("Right hand"),
            "Retry should identify the bar while preserving warm-up progress");
        trial.Begin(Epoch,.3f,30);
        Require(trial.HitFraction==0 && trial.PreparingRetry,"Fresh attempt should reset the visual progress");
        var target=trial.Current.Events[0];
        var at=Epoch.AddSeconds((target.At-trial.Beat)/.3);
        trial.FinishAttempt(at);
        trial.Press(target.Notes[0],at);
        Require(trial.HitFraction>0 && trial.ProgressLine.StartsWith("1/"),"Live hit count should advance");
        trial.FinishAttempt(Epoch.AddSeconds(60));
        Require(trial.NextTempo==25 && trial.Index==1,"Section slowdown must stop at quarter tempo");
        trial.Begin(Epoch,.25f,25);
        trial.FinishAttempt(Epoch.AddSeconds(60));
        Require(trial.NextTempo==25,"Repeated misses must respect quarter tempo");
        p.SetTempo(50);
        int ms=0;
        Tick(p,ms);
        var cues=new PianoFallingNotes();
        cues.Update(p,0);
        Require(cues.Visible.Count>0 && cues.Visible.All(c=>c.Bass),"Left warm-up preview");
        Tick(p,20000);
        Require(course.Index==0 && course.Feedback.Contains("Try again"),"Empty attempt passed");
        ms=23000;
        foreach(var level in course.Levels)
        {
            if(course.Index==5)
            {
                Tick(p,ms);
                // Deliberately miss an entire earlier bar of the combined phrase.
                foreach(var e in level.Events.Where(e=>e.At>=4 || e.At<1))
                {
                    int strike=ms+(int)Math.Round(1000*(3+e.At-level.Start)/p.BeatsPerSecond);
                    foreach(int note in e.Notes){Press(p,note,strike);Lift(p,note,strike+1);}
                }
                ms+=(int)Math.Ceiling(1000*(4+level.End-level.Start)/p.BeatsPerSecond);
                Tick(p,ms);
                Require(course.Index==5 && p.TempoPercent==85 && course.Feedback.Contains("Try again"),"Missing earlier bar should block section two");
                ms+=3000;
            }
            int initialIndex=course.Index;
            do
            {
            Tick(p,ms);
            int attemptTempo=p.TempoPercent;
            bool blind=course.FinalTest;
            float origin=course.Beat;
            if(blind)
            {
                cues.Update(p,0);
                Require(course.BlindCount==3 && cues.Visible.Count==0 && !cues.TryNextAttack(level.Events[0].Notes[0],out _),
                    "Blind replay must count in with a clear keyboard");
            }
            foreach(var e in level.Events)
            {
                int strike=ms+(int)Math.Round(1000*(e.At-origin)/p.BeatsPerSecond);
                foreach(int note in e.Notes){Press(p,note,strike);Lift(p,note,strike+1);}
            }
            ms+=(int)Math.Ceiling(1000*(level.End-origin+1)/p.BeatsPerSecond);
            Tick(p,ms);
            Require(course.Feedback.Contains("100%"),"Perfect section failed: "+level.Name);
            if(attemptTempo<100 && (blind || initialIndex<2))Require(course.Index==initialIndex && p.TempoPercent==Math.Min(100,attemptTempo+10),"Slow pass must repeat at a higher tempo");
            ms+=3000;
            }while(course.Index==initialIndex);
        }
        Require(p.TutorialCompleted,"Last section did not finish the waltz");
        p.RepeatExercise();
        Require(p.Sections.Index==0,"Replay lost section mode");
        var guide=p.Sections.MakeGuide(p.BeatsPerSecond);
        Require(guide.Samples.Length==240000 && guide.Samples.Take(1500).Any(v=>v!=0) &&
            Amplitude(guide.Samples,122400,47)>.02,"Guide missing count-in or opening bass at half tempo");
        Console.WriteLine("Chopin levels: warm-ups, audible count-in and guide, missed-section retry, every score event and all 44 levels passed.");
    }
    static void CheckDigitalPiano()
    {
        var p=new PianoPractice();
        Call(p,"Awake",Type.EmptyTypes);
        int first=AudioSource.All.Count;
        p.NoteOn(60,38);p.NoteOn(64,100);
        var soft=AudioSource.All[first];
        var loud=AudioSource.All[first+1];
        Require(soft.isPlaying && loud.isPlaying && soft.volume<loud.volume && soft.pitch<loud.pitch,
            "USB MIDI piano must render a velocity-sensitive chord");
        Require(soft.clip.Samples.Any(x=>Math.Abs(x)>.1f),"Piano sample must be audible");
        p.NoteOff(60);
        Call(p,"Update",Type.EmptyTypes);
        for(int i=0;i<48;i++)Call(p,"Update",Type.EmptyTypes);
        Require(!soft.isPlaying && loud.isPlaying,"Releasing a key must damp only its voice");
        p.SetMidiSound(false);p.NoteOn(65,100);
        Require(!AudioSource.All.Skip(first).Any(x=>x.isPlaying),"Mute MIDI piano");
        p.SetMidiSound(true);p.SetMenuOpen(true);
        Require(p.IsHeld(64) && !p.KeyDownForDisplay(64) && !p.KeyDownForDisplay(60),
            "Opening the menu returns previously played keys to rest without losing held MIDI state");
        p.NoteOff(64);p.NoteOn(64,100);
        Require(p.KeyDownForDisplay(64),"A new menu press on the same key must animate");
        p.NoteOn(67,100);
        Require(!AudioSource.All.Skip(first).Any(x=>x.isPlaying),"Menu commands should be silent");
        Require(p.KeyDownForDisplay(67),"Held menu key should depress the overlay");
        p.NoteOff(67);
        Require(!p.IsHeld(67) && p.KeyDownForDisplay(67),"A quick menu tap should remain visible for a frame");
        Call(p,"ResetMidiKeys",Type.EmptyTypes);
        Require(!p.KeyDownForDisplay(67),"Reset should release the displayed menu key");
        var remote = new PianoMacAudio();
        var both = new[] { .5f, -.25f };
        var filter = new[]{typeof(float[]), typeof(int)};
        Call(remote, "OnAudioFilterRead", filter, both, 2);
        Require(both[0] == .5f && both[1] == -.25f, "Direct USB mode muted headset audio");
        remote.MacOnly = true;
        Call(remote, "OnAudioFilterRead", filter, both, 2);
        Require(both.All(x => x == 0), "Disconnected Mac mode leaked audio to headset");
        var blocks = new PianoMacAudio.Blocks();
        var stereo = Enumerable.Range(0,1024).Select(i => i%2==0 ? .5f : -.25f).ToArray();
        blocks.Capture(stereo,2);
        var pcm=blocks.Next;
        Require(pcm.Length==2048 && BitConverter.ToInt16(pcm,0)==16383 && BitConverter.ToInt16(pcm,2)==-8191,
            "Mac lesson mix lost stereo order or sample level");
        blocks.Sent();
        Require(blocks.Next==null,"Mac playback duplicated a block");
        blocks.Ready.Dispose();
        Console.WriteLine("Digital piano audio: dynamics, release, mute, menu, USB playback and stereo Mac routing passed.");
    }
    static void CheckStrikeFeedback()
    {
        var practice=new PianoPractice();
        Call(practice,"Awake",Type.EmptyTypes);
        foreach (var example in new[] { (-150,PianoPractice.StrikeTiming.Early), (0,PianoPractice.StrikeTiming.OnBeat), (150,PianoPractice.StrikeTiming.Late) })
        {
            practice.StartExercise(PianoPractice.GuideTones);
            practice.TrackLanding(1,Epoch);
            int note=practice.TargetNote;
            Press(practice,note,1000+example.Item1);
            Require(practice.StrikeAt(note,out _)==example.Item2,"Incorrect timing effect");
            Lift(practice,note,1300);
        }
        var speaker=(AudioSource)typeof(PianoPractice).GetField("speaker",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(practice);
        practice.Pulse(1);practice.Pulse(2);
        Require(speaker.Notes.Count==0,"Metronome should default off");
        practice.SetMetronome(true);
        practice.Pulse(1);practice.Pulse(2);practice.Pulse(2);practice.Pulse(2,1/practice.BeatsPerSecond);
        Require(speaker.Notes.Count==2,"Missing or doubled moving or waiting pulse");
        practice.SetMenuOpen(true);practice.Pulse(4);
        Require(speaker.Notes.Count==2,"Menu click");
        practice.ExploreScale(PianoScale.AMajor,-1);
        void ScaleTick(double now) => Call(practice,"TickScaleMetronome",new[]{typeof(double)},now);
        ScaleTick(0); ScaleTick(.749);
        Require(speaker.Notes.Count==3,"Scale click should wait a full beat");
        ScaleTick(.75); ScaleTick(1.5);
        Require(speaker.Notes.Count==5,"Scale click should run at 80 BPM");
        practice.SetMetronome(false);
        ScaleTick(2.25);
        Require(speaker.Notes.Count==5,"Disabled scale click sounded");
        var sections=new PianoSectionPractice();
        var quiet=sections.MakeGuide(1).Samples;
        var clicked=sections.MakeGuide(1,true).Samples;
        int first=sections.CountIn*24000;
        Require(quiet.Take(first).SequenceEqual(clicked.Take(first)) && quiet[first+20]!=clicked[first+20]
            && quiet[first+1000]==clicked[first+1000],"Metronome changed count-in or missed downbeat");
        Console.WriteLine("Timed MIDI strikes, metronome toggle, waiting pulse and sample-aligned section click passed.");
    }
    static void CheckLevels(int piece,LessonTwoScore.Passage score,int bars,bool leftFirst,string lastStep)
    {
        var p=new PianoPractice();
        p.StartExercise(piece,PianoSectionPractice.MenuChoice);
        var course=p.Sections;
        Require(course.CountIn==4 && course.Levels.Length==bars+3 && course.Levels[0].Events.All(e=>e.Left==leftFirst)
            && course.Levels[1].Events.All(e=>e.Left!=leftFirst),"Warm-ups or meter");
        var complete=course.Levels.Skip(2).Where((l,i)=>i%4==3 || i==bars-1).SelectMany(l=>l.Events);
        Require(complete.SequenceEqual(score.Events),"Full sections must cover both hands through the final chord");
        foreach(var level in course.Levels)
        {
            Require(level.Events.Length>0,"Unplayable empty level");
            if(course.WholePiece)Require(level.Events.SequenceEqual(score.Events),"Finale must include both hands across the whole piece");
            else if(course.Index==bars+1)Require(course.LevelLabel.Contains(lastStep),"Final bar progress");
            int index=course.Index;
            void PlayRound(int tempo=100)
            {
                course.Begin(Epoch,1,tempo);
                var start=course.Beat;
                if (course.FinalTest)
                {
                    double lead=level.FirstAttack-start;
                    for(int i=0;i<=3;i++)
                    {
                        course.FinishAttempt(Epoch.AddSeconds(i*lead/3+.001));
                        Require(course.BlindCount==3-i,"Blind countdown must end at the first scored attack");
                    }
                }
                for(int i=0;i<level.Attacks.Length;i++)
                    foreach(int n in level.Pitches[i])course.Press(n,Epoch.AddSeconds(level.Attacks[i]-start));
                Require(course.FinishAttempt(Epoch.AddSeconds(1+level.End-start)),"Attempt did not finish");
            }
            if(course.WholePiece)
            {
                course.Begin(Epoch,1);
                float origin=course.Beat;
                for(int i=0;i<level.Attacks.Length;i++)
                    foreach(int n in level.Pitches[i])course.Press(n,Epoch.AddSeconds(level.Attacks[i]-origin+(i==level.Attacks.Length-1?.12:0)));
                Require(course.FinishAttempt(Epoch.AddSeconds(level.End-origin+1)) && course.Index==index && !course.LastPassed &&
                    course.LastScore<100,"The whole-piece finale must repeat even for one late attack");
            }
            PlayRound();
            if(index>=2 && index<course.Levels.Length-1)
            {
                Require(course.Index==index && course.Recall && course.HideKeyCues,"Expected note-name rehearsal at "+level.Name+" · "+course.Feedback);
                course.Begin(Epoch,1);
                course.Press(0,Epoch);
                foreach(var notes in level.Pitches) foreach(int pitch in notes) course.Press(pitch,Epoch);
                Require(course.FinishAttempt(Epoch) && course.Recall && !course.LastPassed && course.LastScore<100,"Incorrect reading must repeat");
                PlayRound();
                Require(course.FinalTest,"Recall must lead to blind replay");
                if(index==2)
                {
                    course.Begin(Epoch,1);
                    course.FinishAttempt(Epoch.AddSeconds(20));
                    Require(course.Index==index && !course.FinalTest && course.NextTempo==85,"Failed test unlocked a chunk");
                    PlayRound(85);
                    Require(course.Index==index && course.Recall && course.NextTempo==85,"Slow guided pass skipped recall round");
                    PlayRound(85);
                    Require(course.FinalTest && course.NextTempo==85,"Slow recall pass skipped blind round");
                    PlayRound(85);
                    Require(course.Index==index && !course.FinalTest && course.NextTempo==95,"Blind pass must earn next tempo");
                    PlayRound();
                    Require(course.Recall,"Expected recall on recovery");
                    PlayRound();
                    Require(course.FinalTest,"Guided recovery must lead back to the test");
                }
                PlayRound();
            }
            Require(course.Index==index+1 && !course.FinalTest,"Unlock must restore guided practice");
        }
        Require(course.Index==bars+3,"Full-tempo performances should unlock every level");
        p.RepeatExercise();
        Require(p.Sections.CountIn==4 && p.Sections.Index==0,"Replay must preserve mode");
        Console.WriteLine($"{p.ExerciseName}: both warm-ups, all {bars} bars, every unlock, final chord and replay passed.");
    }
    static void CheckConcertPiece(int exercise,int steps,string firstStage="Pickup",int choice=-1)
    {
        var p=new PianoPractice();
        p.StartExercise(exercise,choice);
        Require(p.StepCount==steps && p.TutorialStage==firstStage,p.ExerciseName+" score or starting bar");
        var held=new HashSet<int>();
        int time=0;
        if(exercise==PianoPractice.DvorakLargo || exercise==PianoPractice.PetzoldMinuet)
        {
            bool largo=exercise==PianoPractice.DvorakLargo;
            int beats=largo?4:3, bars=largo?8:16;
            var score=p.ChordPassage;
            Require(p.Sections==null && p.Phrase==null && p.DisplayScale.Name==(largo?"C major":"G major") &&
                score.Length==beats*bars && score.Steps.All(s=>s.Left.Length==1 && s.Right.Length==1),
                "Guided arrangement, key or hand assignment");
            var bass=score.Events.Where(e=>e.Left).ToArray();
            Require(bass.Length==bars && bass.Select((e,i)=>e.At==beats*i && e.End==beats*(i+1)).All(ok=>ok),
                "Bass should sustain for one bar");
            Require(p.ChordStep.Strike.SequenceEqual(largo?new[]{48,64}:new[]{55,74}),"Incorrect opening notes");
            Press(p,61,0);Tick(p,900);Lift(p,61,950);
            Press(p,p.ChordStep.Right[0],1000);Tick(p,2000);Lift(p,p.ChordStep.Right[0],2100);
            Require(p.StepIndex==0,"Guided piece advanced after a wrong or missing note");
            time=2200;
        }
        if(exercise is PianoPractice.ChopinAPrelude or PianoPractice.BachCPrelude or PianoPractice.ChopinWaltzB150)
        {
            var score=p.ChordPassage;
            bool opening=choice==TwoHandScores.OpeningChoice;
            float end=exercise==PianoPractice.ChopinAPrelude ? 48 : exercise==PianoPractice.BachCPrelude ?
                (opening?16:140) : (opening?49:240);
            Require(p.BeatAt(steps)==end && p.Sections==null && p.Phrase==null,"Guided length or mode");
            int first=exercise==PianoPractice.BachCPrelude?60:64;
            Require(score.Steps[0].Strike.SequenceEqual(new[]{first}),"Incorrect pickup or downbeat");
            Press(p,first+1,0);Tick(p,800);Lift(p,first+1,900);
            Require(p.StepIndex==0,"Wrong opening note advanced the guide");
            if(exercise==PianoPractice.ChopinAPrelude)
            {
                var chord=score.Steps.Single(s=>s.Beat==34);
                Require(chord.Left.SequenceEqual(new[]{54,61,64}) && chord.Right.SequenceEqual(new[]{76,82,85}),
                    "The adapted bar 12 chord lost a voice or octave");
            }
            if(exercise==PianoPractice.BachCPrelude)
                Require(score.Steps[1].Left.SequenceEqual(new[]{60,64}) && score.Steps[2].Right.SequenceEqual(new[]{67}),
                    "Bach's second bass voice or first upper note missing");
            if(exercise==PianoPractice.ChopinWaltzB150 && !opening)
                Require(score.Steps.Count(s=>s.Beat>=62 && s.Beat<63)==5,"Quintuplet lost its subdivision");
            time=1000;
        }
        p.RepeatExercise();
        int finished=0;
        p.TutorialFinished+=()=>finished++;
        var falling = new PianoFallingNotes();
        int takes=exercise==PianoPractice.ChopinAPrelude ? 4 : 2;
        for(int take=1;take<=takes;take++)
        {
            Tick(p,time);
            Require(Math.Abs(p.OpeningLead/p.BeatsPerSecond-(take==1 ? 5 : 2))<.001,
                "Distant entrance changed the opening or retry count-in");
            int firstTime=time+(take==1 ? 5000 : 2000);
            float firstBeat=p.BeatAt(0);
            for(int i=0;i<steps;i++)
            {
                time=firstTime+(int)Math.Round((p.BeatAt(i)-firstBeat)*1000.0/p.BeatsPerSecond);
                if (i==steps-1)
                {
                    if(take==1) time+=175;
                    else if(take==2 && take<takes) time-=175;
                    else if(take==3 && take<takes){Press(p,1,time-3);Lift(p,1,time-2);}
                }
                var step=p.ChordStep;
                if (take==takes)
                {
                    // Sample two frames before each correct attack, including repeats and rolled chords.
                    var due = Epoch.AddMilliseconds(time);
                    falling.Update(p,.016f,due.AddMilliseconds(-32));
                    var before = falling.Visible.Where(c => c.StartBeat==p.BeatAt(i)).ToArray();
                    falling.Update(p,.016f,due.AddMilliseconds(-16));
                    foreach (int pitch in step.Strike)
                    {
                        var a = before.First(c => c.Midi==pitch);
                        var b = falling.Visible.First(c => c.StartBeat==a.StartBeat && c.Midi==pitch);
                        Require(b.Height>0 && b.Height<a.Height, p.ExerciseName+" falling note stalled at step "+i);
                    }
                }
                bool waltzE6 = exercise==PianoPractice.ChopinWaltzB150 && step.Beat==24038/384f;
                if (waltzE6)
                {
                    Require(p.ActionForKey(83)==PianoPractice.KeyAction.Lift &&
                        new[]{52,59,62}.All(n=>p.ActionForKey(n)==PianoPractice.KeyAction.Hold) &&
                        p.ActionForKey(88)==PianoPractice.KeyAction.Press,
                        "Bar 21 actions: "+string.Join(", ",new[]{52,59,62,83,88}.Select(n=>$"{n}={p.ActionForKey(n)} (held={p.IsHeld(n)}, hand={step.Hand(n)})")));
                }
                foreach(int n in held.Where(n=>step.Hand(n)==0 || step.Strike.Contains(n) || (exercise==PianoPractice.SatieGnossienne && n<=48)).ToArray())
                { Lift(p,n,time); held.Remove(n); }
                foreach(int n in step.Strike)
                {
                    Press(p,n,time); held.Add(n);
                    if (exercise==PianoPractice.RachmaninoffPrelude)
                    {
                        Lift(p,n,time+1); held.Remove(n); time+=2;
                        int played=Array.IndexOf(step.Strike,n)+1;
                        Require(step.Strike.Take(played).All(p.ShowPlayed) && !step.Strike.Skip(played).Any(p.ShowPlayed),
                            "Rolled chord feedback disagrees with the remaining notes");
                    }
                }
                if (waltzE6)
                    Require(p.ActionForKey(83)==PianoPractice.KeyAction.None &&
                        p.ActionForKey(88)==PianoPractice.KeyAction.Hold,"Bar 21 labels did not follow the keys");
                if(i==p.StepCount-1 && exercise is (PianoPractice.ChopinAPrelude or PianoPractice.BachCPrelude or PianoPractice.ChopinWaltzB150))
                {
                    int bars=exercise==PianoPractice.ChopinAPrelude?16:choice==TwoHandScores.OpeningChoice?
                        TwoHandScores.OpeningBars(exercise):exercise==PianoPractice.BachCPrelude?35:80;
                    Require(p.TutorialStage==$"Bar {bars} / {bars}","Incorrect final bar");
                }
                int hold=(int)Math.Ceiling(1000*Math.Min(.15,(p.BeatAt(i+1)-p.BeatAt(i))*.5/p.BeatsPerSecond))+1;
                time+=hold;
                Tick(p,time);
                if(take<takes && i==steps-1)
                    Require(!p.TutorialCompleted && finished==0 && p.StepIndex==0 && p.TakeNumber==take+1 &&
                            p.LastTakeScore==100*(steps-1)/steps,p.ExerciseName+" accepted an imperfect take or lost its score: "+p.LastTakeScore);
                else Require(p.StepIndex==i+1,p.ExerciseName+" stalled at step "+i);
            }
            foreach(int n in held.ToArray()){Lift(p,n,time);held.Remove(n);}
        }
        Require(p.TutorialCompleted && finished==1 && p.LastTakeScore==100,p.ExerciseName+" perfect take failed: "+p.LastTakeScore);
        p.RepeatExercise();
        Require(p.IsPracticing && p.StepIndex==0 && p.StepCount==steps && p.TutorialStage==firstStage,p.ExerciseName+" replay failed");
    }
    static void CheckEnergy()
    {
        foreach(int exercise in new[]{PianoPractice.AMajorScale,PianoPractice.GuideTones,PianoPractice.TwoHandOde,PianoPractice.LessonTwo,PianoPractice.ChopinWaltz,PianoPractice.RachmaninoffPrelude,PianoPractice.SatieGnossienne,PianoPractice.BachInvention})
        {
            float Play(int delay)
            {
                var p=new PianoPractice();
                p.StartExercise(exercise);
                p.TrackLanding(5,Epoch);
                int[] notes=p.IsChordLesson ? p.ChordStep.Strike : p.IsTwoHandLesson ? new[]{p.BassTarget,p.TargetNote} : new[]{p.TargetNote};
                foreach(int n in notes) Press(p,n,5000+delay);
                Tick(p,5500+delay);
                foreach(int n in notes) Lift(p,n,5600+delay);
                float gain=p.Energy;
                float harmony=p.PerformanceHarmony;
                Require(delay>=320 ? harmony<.5f : harmony>.5f,"Timing should shape the aurora for exercise "+exercise);
                Press(p,1,5700+delay);
                Require(p.PerformanceHarmony<harmony,"Wrong note should disrupt the aurora");
                Require(p.Energy<=gain && (gain==0 || p.Energy<gain),"Wrong note failed to lower energy");
                return gain;
            }
            var sample=new PianoPractice();
            sample.StartExercise(exercise);
            var animation=new PianoFallingNotes();
            animation.Update(sample,0,Epoch);
            Require(animation.Visible.Any(c=>Math.Abs(c.Bottom-PianoFallingNotes.Window)<.001),"Missing opening cue");
            animation.Update(sample,4.95f,Epoch.AddSeconds(4.95));
            Require(animation.Visible.Any(c=>c.Bottom>0 && c.Bottom<.1f),"First cue landed early");
            animation.Update(sample,.05f,Epoch.AddSeconds(5));
            Require(animation.Visible.Any(c=>c.Bottom==0),"First cue missed five second landing");
            Require(Play(0)>Play(130) && Play(130)>Play(400),"Timing grades for exercise "+exercise);
        }
    }
    static void CheckRhythmStreak()
    {
        var p=new PianoPractice(); p.StartExercise(PianoPractice.AMajorScale);
        float previous=0;
        for (int i=0;i<5;i++)
        {
            p.TrackLanding(0,Epoch.AddSeconds(i));
            int note=p.TargetNote;
            Press(p,note,i*1000); Lift(p,note,i*1000+100);
            Require(p.Energy>previous,"On-time streak did not build");
            previous=p.Energy;
        }
        Press(p,1,5500); Require(p.Energy<previous,"Streak did not cool on wrong note");
        p.RepeatExercise(); Require(p.Energy==0,"Replay carried an old streak");
    }
    static void CheckFunkJam()
    {
        var p=new PianoPractice();
        p.ExploreScale(PianoScale.FunkJam,0);
        foreach(int note in new[]{52,57,60,67,69})Press(p,note,0);
        Require(p.PlayedJamChord()=="Am7/E","Inverted chord with doubled root");
        Lift(p,67,10); Require(p.PlayedJamChord()=="Am/E","Released seventh");
        Press(p,61,20);Require(p.PlayedJamChord()==null,"Foreign note falsely labelled");
        foreach(int note in new[]{52,57,60,61,69})Lift(p,note,30);
        Require(p.PlayedJamChord()==null,"Stale chord label");
        foreach(int bass in new[]{45,50,45})
        {
            Press(p,bass,0);
            Lift(p,bass,10);
            Press(p,74,20); // Right-hand D is a solo note, not a chord change.
            Lift(p,74,30);
            int[] chord=bass==50 ? new[]{2,6,9,0} : new[]{9,0,4,7};
            int[] scale={9,11,0,2,4,6,7};
            for(int note=21;note<=108;note++)
            {
                var expected=chord.Contains(note%12) ? PianoScale.Light.Root :
                    scale.Contains(note%12) ? PianoScale.Light.Member : PianoScale.Light.None;
                Require(p.ExploredScale.KeyLight(note,p.ExploredChord)==expected,"Jam highlight on "+note);
            }
        }
        p.ExploreScale(PianoScale.NeoSoulJam,0);
        foreach(var pair in new[]{(51,"Ebmaj7"),(50,"D7#9"),(43,"Gm9"),(54,"F#dim7"),(46,"Bb13")})
        {
            Press(p,pair.Item1,0); Lift(p,pair.Item1,10);
            Require(p.ExploredScale.JamChord(p.ExploredChord)==pair.Item2 &&
                p.ExploredScale.KeyLight(pair.Item1,p.ExploredChord)==PianoScale.Light.Root,"Neo-soul bass cue");
        }
        p.ExploreScale(PianoScale.G7Jam,0);
        Press(p,48,0); Lift(p,48,10); // A bass C must leave the one-chord vamp on G7.
        Require(p.ExploredChord==0 && p.ExploredScale.JamChord(0).StartsWith("G7"),"Lost G7 vamp");
        for(int n=21;n<=108;n++)
        {
            var light=new[]{7,11,2,5}.Contains(n%12)?PianoScale.Light.Root:
                new[]{9,0,4}.Contains(n%12)?PianoScale.Light.Member:PianoScale.Light.None;
            Require(p.ExploredScale.KeyLight(n,0)==light,"G Mixolydian highlight");
        }
        p.CycleJam(true);p.CycleJam(false);
        Require(p.ExploredScale.IsOneChordJam,"Gesture lost one-chord behavior");
        p.ExploreScale(PianoScale.PedalJam,0);
        foreach(int bass in new[]{50,43,50})
        {
            Press(p,bass,0); Lift(p,bass,10);
            int[] gold=bass==43 ? new[]{7,10,2,5,9} : new[]{2,5,9,0};
            int[] members={2,4,5,7,9,10,0};
            for(int midi=21;midi<=108;midi++)
                Require(p.ExploredScale.KeyLight(midi,p.ExploredChord)==(gold.Contains(midi%12)?PianoScale.Light.Root:
                    members.Contains(midi%12)?PianoScale.Light.Member:PianoScale.Light.None),"Pedal groove highlight");
        }
        p.ExploreScale(PianoScale.FunkJam,0);
        var modes=new[]{"Ionian","Dorian","Phrygian","Lydian","Mixolydian","Aeolian","Locrian","harmonic minor","melodic minor","Phrygian dominant","Lydian dominant","major pentatonic","minor pentatonic","major blues","minor blues"};
        int[][] patterns={new[]{0,2,4,5,7,9,11},new[]{0,2,3,5,7,9,10},new[]{0,1,3,5,7,8,10},
            new[]{0,2,4,6,7,9,11},new[]{0,2,4,5,7,9,10},new[]{0,2,3,5,7,8,10},new[]{0,1,3,5,6,8,10},new[]{0,2,3,5,7,8,11},new[]{0,2,3,5,7,9,11},new[]{0,1,4,5,7,8,10},new[]{0,2,4,6,7,9,10},
            new[]{0,2,4,7,9},new[]{0,3,5,7,10},new[]{0,2,3,4,7,9},new[]{0,3,5,6,7,10}};
        foreach(var root in new[]{9,2,7,0,5,10,3,8,1,6,11,4})
        {
            int[] order={0,1,2,3,4,5,6,11,12,13,14,8,10,7,9};
            for(int i=1;i<=modes.Length;i++)
            {
                var scale=p.ExploredScale;
                int mode=order[i%modes.Length];
                var pattern=patterns[mode];
                Require(scale.Character==(pattern.Length<7 ? (modes[mode].StartsWith("major")?"Major":"Minor") : pattern[4]==6?"Diminished":pattern[2]==4?"Major":"Minor"),"Wrong jam scale character");
                Require(scale.JamCaption.StartsWith(scale.Name),"Jam caption lost mode name");
                Require(scale.Name.EndsWith(modes[mode]),"Wrong jam mode");
                for(int n=21;n<=108;n++)
                    Require((scale.KeyLight(n,0)!=PianoScale.Light.None)==pattern.Contains((n-root+12)%12),"Wrong jam pitch");
                p.CycleJam(false);
            }
            p.CycleJam(true);
        }
        Require(p.ExploredScale.Name=="A Dorian" && p.ExploredScale.JamChord(3).StartsWith("D7"),"Backing track mismatch");
    }
    static void CheckJamBrowser()
    {
        var flick=new PianoJamFlick();
        Require(flick.Sample(true,0,0)==0 && flick.Sample(true,.03f,.25f)==0 &&
            flick.Sample(true,.10f,.30f)==1 && flick.Sample(true,.12f,.45f)==0 &&
            flick.Sample(true,.02f,.52f)==0 && flick.Sample(true,-.10f,.64f)==-1,"Raised-hand flick and rearm");
        flick.Sample(false,0,.75f);
        Require(flick.Sample(true,.27f,.80f)==0 && flick.Sample(true,.27f,1)==0,"Tracking reacquisition jumped modes");
        var p=new PianoPractice();
        Call(p,"Awake",Type.EmptyTypes);
        p.ExploreScale(PianoScale.FunkJam,0);
        for(int family=0;family<PianoScale.FamilyNames.Length;family++)
        for(int mode=0;mode<PianoScale.FamilySize(family);mode++)
        for(int pitch=0;pitch<12;pitch++)
        {
            var scale=p.ExploredScale.WithMode(family,mode).WithTonic(48+pitch);
            p.ChangeJam(scale);p.CycleJam(false,-1);p.CycleJam(false,1);
            Require(p.ExploredScale.Name==scale.Name && scale.RootNote(0)%12==pitch &&
                scale.Name.EndsWith(PianoScale.ModeName(family,mode)),"Picker or previous/next wrap mismatch");
        }
        var dorian=PianoScale.FunkJam;
        p.ChangeJam(dorian.WithMode(0,5));p.ChangeJam(dorian);
        Require(p.JamPulse(65,.05f)==-1 && p.JamPulse(66,.05f)==1 && p.JamPulse(69,.05f)==0 &&
            p.JamPulse(66,.30f)==0 && p.JamPulse(66,.5f)==1 && p.JamPulse(66,.71f)==0,"Changed-note pulses");
        var raise=new PianoJamRaise();
        Require(!raise.Sample(true,true,true,.1f) && !raise.Sample(true,true,true,.1f) &&
            raise.Sample(true,true,true,.1f),"A deliberate open-hand raise must open the picker once");
        raise.Sample(false,false,false,.1f);
        for(int i=0;i<5;i++)Require(!raise.Sample(true,true,true,.1f),"Holding the hand up reopened the picker");
        raise.Sample(true,false,false,.1f);
        for(int i=0;i<5;i++)Require(!raise.Sample(true,true,false,.1f),"A menu-open raise triggered");
        raise.Sample(true,true,true,.1f);raise.Sample(true,true,true,.1f);
        Require(raise.Sample(true,true,true,.1f),"Lowering the hand should rearm the picker");
        for(int root=0;root<12;root++)
        {
            var pending=dorian.WithTonic(60+root);
            var masks=new HashSet<int>();
            for(int i=0;i<PianoScale.PickerCount;i++)
            {
                var choice=pending.WithPickerMode(i);
                Require(choice.RootNote(0)%12==root && masks.Add(choice.PitchMask),"Duplicate choice or lost home note");
            }
            Require(masks.Count==15 && pending.WithPickerMode(0).Name.EndsWith("Ionian") &&
                pending.WithPickerMode(1).Name.EndsWith("Aeolian"),"Missing major, natural minor or other modes");
        }
        p.SetMenuOpen(true);p.CycleJam(true);p.CycleJam(false);
        Require(p.ExploredScale.Name=="A Dorian","An open menu must suppress jam changes");
        Console.WriteLine("Grooving passed 15 modes in all 12 keys, home-note gesture, numbered modes, right-hand swipes and menu suppression.");
    }

    static void CheckTonnetz(PianoPractice p)
    {
        p.StartTonnetz();
        var chart=p.Tonnetz;
        Require(chart.CurrentStep==PianoTonnetz.Step.Major && chart.PlayMask==145,"Opening should cue C, E and G");
        chart.ChooseChord(7,false);
        Require(chart.ChordRoot==-1,"An unrelated triangle advanced the introduction");
        Press(p,60,0);Press(p,64,1);Press(p,67,2);
        Require(chart.CurrentStep==PianoTonnetz.Step.Minor && chart.KeepMask==129 &&
            chart.LiftMask==16 && chart.PlayMask==8,"The change should hold C/G, lift E and press Eb");
        Press(p,63,3);Lift(p,64,4);
        Require(!chart.Guided && chart.MinorChord && chart.ChordMask==137,"Legato E to Eb did not complete the introduction");
        Lift(p,63,5);Lift(p,60,6);Lift(p,67,7);
        Require(chart.MinorChord && chart.KeepMask==129,"Releasing the keys lost the comparison");
        p.StartTonnetz();chart=p.Tonnetz;
        chart.ChooseChord(0,false);chart.ChooseChord(0,true);
        Require(!chart.Guided && chart.MinorChord && !chart.Minor,"Choosing both triangles should finish without changing home scale");
        for(int pitch=0;pitch<12;pitch++)
        foreach(bool minor in new[]{false,true})
        {
            chart.ChooseTonic(60+pitch); chart.ChooseMode(minor);
            var steps=minor?new[]{0,2,3,5,7,8,10}:new[]{0,2,4,5,7,9,11};
            Require(chart.Scale==p.DisplayScale && chart.Scale.RootNote(0)%12==pitch &&
                Enumerable.Range(0,7).All(i=>chart.Scale.DegreeOf((pitch+steps[i])%12)==i),"Wrong Tonnetz scale");
        }
        chart.ChooseTonic(60);chart.ChooseMode(false);
        Press(p,64,10);Press(p,67,11);Press(p,72,15);
        Require(chart.ChordRoot==0 && !chart.MinorChord && chart.ChordMask==145,"Inverted MIDI C major missing");
        Lift(p,64,20);Lift(p,67,21);Lift(p,72,22);
        chart.ChooseChord(0,true);
        Require(chart.Hint.Contains("E to Eb") && chart.Scale==p.DisplayScale,"Parallel triad lost its common tones");
        p.SetMenuOpen(true);Press(p,62,30);Press(p,65,31);Press(p,69,33);
        Require(chart.ChordRoot==0,"Menu notes changed Tonnetz harmony");
        Lift(p,62,41);Lift(p,65,42);Lift(p,69,43);p.SetMenuOpen(false);
        p.StartExercise(PianoPractice.TwoHandOde);
        Require(p.Tonnetz==null && p.IsTutorial,"Tonnetz survived a new tutorial");
        p.StartTonnetz();p.StopExercise();
        Require(p.Tonnetz==null && p.DisplayScale==null,"Tonnetz survived free play");
        Console.WriteLine("Tonnetz passed all 24 scales, MIDI inversion, neighboring chords, menu and exit.");
    }

    static void CheckScaleExplorer(PianoPractice p)
    {
        var scale=PianoScale.AMajor;
        int[] degrees={9,11,1,2,4,6,8};
        string[] triads={"A  C#  E","B  D  F#","C#  E  G#","D  F#  A","E  G#  B","F#  A  C#","G#  B  D"};
        var falling=new PianoFallingNotes();
        p.StartExercise(PianoPractice.TwoHandOde);
        p.ExploreScale(scale,-1);
        falling.Update(p,.1f);
        Require(!p.IsPracticing && !p.TutorialCompleted && falling.Visible.Count==0,"Exploration retained grading or falling notes");
        for(int chord=-1;chord<7;chord++)
        {
            p.ExploreScale(scale,chord);
            if(chord>=0)Require(scale.ChordNotes(chord)==triads[chord],"Incorrect triad spelling");
            for(int note=0;note<128;note++)
            {
                int pc=note%12;
                bool root=pc==degrees[Math.Max(0,chord)];
                bool other=chord<0 ? Array.IndexOf(degrees,pc)>=0 :
                    pc==degrees[(chord+2)%7] || pc==degrees[(chord+4)%7];
                var expected=root?PianoScale.Light.Root:other?PianoScale.Light.Member:PianoScale.Light.None;
                Require(p.ExploredScale.KeyLight(note,p.ExploredChord)==expected,"Wrong key light at "+note+" for "+chord);
            }
        }
        p.SelectChordRoot(40);Require(p.ExploredChord==4,"Chord root in a lower octave was ignored");
        p.SelectChordRoot(60);Require(p.ExploredChord==4,"Non-scale note changed chord");
        p.StartExercise(PianoPractice.AMajorScale);
        Require(p.ExploredScale==null && p.ExploredChord==-1 && p.TargetNote==57,"Practice retained the explorer");
        p.ExploreScale(scale,2);p.StopExercise();
        Require(p.ExploredScale==null && p.ExploredChord==-1,"Free play retained scale highlights");
        Console.WriteLine("Scale exploration: seven scale tones, every triad in all MIDI octaves, change of root, guided practice and free play passed.");
    }

    static void CheckRefinementGesture()
    {
        var input = new PianoMenuInput();
        var selected = new List<int>();
        void Key(int note, bool down, int ms, bool free = true) =>
            input.Key(note, down, Epoch.AddMilliseconds(ms), false, _ => {}, free ? selected.Add : null);
        Key(66,true,0); Key(66,false,200);
        Key(66,true,300); Key(66,true,450);
        Require(input.HeldSelection(Epoch.AddMilliseconds(1300)) == 66 && selected.Count == 0,
            "A held note must wait for release");
        Key(66,false,1350); Key(66,false,1450);
        Key(64,true,1500); Key(64,false,2501);
        Key(60,true,3000); Key(61,true,3010); Key(62,true,3020);
        Require(input.WantsMenu(Epoch.AddMilliseconds(4000)),"Opening chord lost");
        input.ScreenChanged();
        Key(60,false,4010); Key(61,false,4020); Key(62,false,4030);
        Key(67,true,5000,false); Key(67,false,6100,false);
        Key(68,true,6200); input.Reset(); Key(68,false,7400);
        Require(selected.SequenceEqual(new[]{66,64}),"A short, duplicated, chord, tutorial or disconnected note became a request");
        Console.WriteLine("Two deliberate MIDI releases selected exactly two keys. Quick taps, menu chord, tutorial note and disconnect passed.");
    }

    static void CheckFlight()
    {
        var p=new PianoPractice();
        Call(p,"Awake",Type.EmptyTypes);
        Call(p,"SetTempo",new[]{typeof(int)},100);
        p.StartExercise(PianoPractice.PaperFlight);
        int endings=0;
        p.TutorialFinished+=()=>endings++;
        int At(double beat)=>(int)Math.Round((beat+4)*1000/p.BeatsPerSecond);
        void Frame(double beat)=>Tick(p,At(beat));
        void Tap(int pitch,double beat){Press(p,pitch,At(beat));Lift(p,pitch,At(beat)+28);}
        var flight=p.Flight;
        int Overtones()=>AudioSource.All.Sum(source=>source.Notes.Count(note=>note.StartsWith("Foil ")));
        int initialOvertones=Overtones();
        Require(flight.CountingIn && flight.MetronomeCount==0,"A light fired before the flight clock started");
        for(int beat=-4;beat<0;beat++)
        {
            Frame(beat==-4?-4:beat+.01);
            Require(flight.CountingIn && flight.MetronomeCount==beat+5,"Count-in did not follow the clock");
        }
        Require(flight.PulseGrades.All(h=>h==PianoFlight.Timing.Empty) && flight.Beat<0,"Count-in graded as bass");
        Call(p,"UpdateFlightSound",Type.EmptyTypes);
        var drone=AudioSource.All.Last();
        Require(drone.isPlaying && drone.loop && drone.clip.Name=="FlightDrone","Background loop missing");
        p.SetFlightSound(false);
        Require(!drone.isPlaying,"Background sound failed to mute");
        p.SetFlightSound(true);
        Frame(7.25);
        Require(!flight.CountingIn && flight.MetronomeCount==8 && Math.Abs(flight.BeatPhase-.25)<.005,
            "A silent eighth beat lost its light or phase");
        Frame(8.01);
        Require(flight.MetronomeCount==1,"A repeated phrase missed the first light");
        Require(flight.Round==0 && flight.Beat>=0 && flight.Beat<.02 && flight.Transition.Contains("Again") &&
            Math.Abs(flight.CourseBeat-8.01)<.003,"Silent phrase stopped the flight");
        Tap(48,8.05);Tap(48,8.76);Tap(48,10.22);
        for(int i=3;i<8;i++)Tap(48,8+i);
        Require(flight.PulseGrades.Count(h=>h==PianoFlight.Timing.Center)==6 &&
            flight.PulseGrades[1]==PianoFlight.Timing.Early && flight.PulseGrades[2]==PianoFlight.Timing.Late,"Bass timing bins");
        Require(flight.StarAt(8).Grade==PianoFlight.Timing.Center && flight.StarAt(9).Grade==PianoFlight.Timing.Early &&
            flight.StarAt(10).Grade==PianoFlight.Timing.Late,"Pulse did not write signed timing stars");
        Tap(48,15.95);Frame(16.01);
        Require(flight.StarAt(15).Grade==PianoFlight.Timing.Center && flight.StarAt(16).Grade==PianoFlight.Timing.Center,
            "Phrase transition broke the constellation");
        Require(flight.Round==1 && flight.PulseGrades[0]==PianoFlight.Timing.Center && Math.Abs(flight.CourseBeat-16.01)<.003,
            "Advance or early downbeat across the round boundary failed");

        void Echo(int start,int[] notes,double[] offsets,bool extra=false)
        {
            var events=new List<(double at,int pitch)>();
            for(int i=0;i<8;i++)events.Add((i,48));
            for(int i=0;i<notes.Length;i++)events.Add((offsets[i],notes[i]));
            if(extra)events.Add((5.35,65));
            foreach(var e in events.OrderBy(e=>e.at))Tap(e.pitch,start+e.at);
            Frame(start+8.01);
            Require(Math.Abs(flight.CourseBeat-(start+8.01))<.003 && flight.Beat>=0,"Lost continuous course phase");
        }
        // The teacher's audible call doesn't clear a target. An anticipated note held
        // into the gate must be struck again to count.
        Frame(16.1);Press(p,60,At(19.68));Frame(20);Lift(p,60,At(20.07));
        Require(flight.InGate(0) && float.IsNegativeInfinity(flight.ClearedAt[0]),"Held or demonstration note cleared a target");
        Frame(20.3);Tap(60,20.3);
        Require(!flight.InGate(0) && float.IsNegativeInfinity(flight.ClearedAt[0]),"A late key hit a target outside the guide star window");
        Frame(24.01);
        Require(Overtones()==initialOvertones,"Held, late or guide note played the match overtone");
        Echo(24,new[]{72,64},new[]{4.05,6.05});
        Require(Overtones()==initialOvertones+1 && AudioSource.All.Any(source=>source.Notes.Contains("Foil E4")),
            "Only the matched E4 should ring");
        Require(flight.Round==1 && flight.Transition.Contains("C4"),"Wrong octave advanced");
        p.SetFlightSound(false);
        Echo(32,new[]{60,64},new[]{4.04,5.30});
        Require(Overtones()==initialOvertones+1,"Background mute left the overtone playing");
        p.SetFlightSound(true);
        Require(flight.Round==1 && flight.Transition.Contains("E4"),"Wrong rhythm advanced");
        p.SetMidiSound(false);
        Echo(40,new[]{60,64},new[]{4.04,6.05},true);
        Require(Overtones()==initialOvertones+1,"Digital piano mute left the MIDI overtone playing");
        p.SetMidiSound(true);
        Require(flight.Round==1 && flight.Transition.Contains("gaps"),"Required rest ignored");
        Echo(48,new[]{60,64},new[]{4.04,6.05});
        Require(flight.Round==2 && flight.TargetCount==3 && !flight.Cruise,"Two-note pass did not immediately start three-note echo");
        Echo(56,new[]{60,64,65},new[]{4.04,5.07,7.05});
        Require(flight.Round==PianoFlight.FirstScaleRound && !flight.Cruise && !flight.Pulse,"Scale course did not follow the warm-ups");
        int[] low={48,50,52,53,55,57,59,60},high=low.Select(n=>n+12).ToArray();
        int now=64;
        void ScalePhrase(int[] left,int[] right,int omitHand=0,bool rolled=false,bool split=false)
        {
            int count=Math.Max(left.Length,right.Length);
            Require(flight.CallLength==count && flight.TargetCount==count,"Unexpected scale length");
            for(int i=0;i<count;i++)
            {
                int lo=left.Length==0?0:left[i],hi=right.Length==0?0:right[i];
                Require(flight.Left(i)==lo && flight.Right(i)==hi,"Wrong hand or octave in scale");
                Frame(now+i+.03);
                Require((lo==0 || flight.Light(lo)) && (hi==0 || flight.Light(hi)) && !flight.Light(61),"Guide lit a wrong key");
            }
            for(int i=0;i<count;i++)
            {
                double due=now+count+i+.015;
                int lo=left.Length==0?0:left[i],hi=right.Length==0?0:right[i];
                // Alternate the order of two real MIDI note-on messages.
                bool rightFirst=i%2==1;
                int first=rightFirst?hi:lo,second=rightFirst?lo:hi;
                bool Allowed(int n)=>n>0 && !(i==1 && ((omitHand==1 && n==lo)||(omitHand==2 && n==hi)));
                if(Allowed(first))Press(p,first,At(due));
                if(first>0 && second>0 && Allowed(first))
                    Require(float.IsNegativeInfinity(flight.ClearedAt[i]) && !flight.Light(first) && flight.Light(second),"First hand completed the pair or hid the missing key");
                if(split && i==2)Lift(p,first,At(due+.020));
                double delay=rolled && i==2?.197:.035;
                if(Allowed(second))Press(p,second,At(due+delay));
                if(Allowed(first))Lift(p,first,At(due+delay+.025));
                if(Allowed(second))Lift(p,second,At(due+delay+.03));
            }
            now+=2*count;Frame(now+.01);
            Require(Math.Abs(flight.CourseBeat-(now+.01))<.003,"Changed phrase length broke the course clock");
        }
        var rest=Array.Empty<int>();
        var loDown=low.Reverse().ToArray();var hiDown=high.Reverse().ToArray();
        for(int i=0;i<4;i++)Tap(i==1?51:high[i],now+4+i+.03);
        now+=8;Frame(now+.01);
        Require(flight.Round==PianoFlight.FirstScaleRound,"Wrong octave or black keys passed the left-hand scale");
        ScalePhrase(low.Take(4).ToArray(),rest);ScalePhrase(low.Skip(4).ToArray(),rest);
        ScalePhrase(low,rest);ScalePhrase(loDown,rest);
        ScalePhrase(rest,high.Take(4).ToArray());ScalePhrase(rest,high.Skip(4).ToArray());
        ScalePhrase(rest,high);ScalePhrase(rest,hiDown);
        int together=flight.Round;
        ScalePhrase(low,high,1);Require(flight.Round==together && flight.Transition.Contains("D3"),"Omitted left hand passed");
        ScalePhrase(low,high,2);Require(flight.Round==together && flight.Transition.Contains("D4"),"Omitted right hand passed");
        ScalePhrase(low,high,0,true);Require(flight.Round==together && flight.Transition.Contains("together"),"Rolled notes passed as a simultaneous octave");
        ScalePhrase(low,high,0,false,true);Require(flight.Round==together && flight.Transition.Contains("together"),"Two detached taps passed as an octave");
        ScalePhrase(low,high);ScalePhrase(loDown,hiDown);
        Require(p.IsPracticing && !p.TutorialCompleted && endings==0 && flight.Cruise,"Guided scale finish interrupted flight");
        ScalePhrase(low,high);
        Require(flight.Stage.Contains("thirds"),"Cruise failed to vary the scale pattern");
        p.RepeatExercise();Frame(-4);
        Require(!p.Flight.Cruise && p.Flight.Round==0,"Explicit replay lost the selected guided entry");
        p.SetMenuOpen(true);p.NoteOn(48,80);p.NoteOff(48);p.SetMenuOpen(false);Frame(0);
        Require(p.Flight.Beat==-4 && p.Flight.PulseGrades.All(h=>h==PianoFlight.Timing.Empty),"Menu notes leaked across count-in");
        p.StopExercise();Require(p.Flight==null,"Flight did not exit");

        p.StartExercise(PianoPractice.PaperFlight,PianoFlight.ScaleChoice);p.RepeatExercise();
        Require(p.Flight.Round==PianoFlight.FirstScaleRound && p.Flight.Label(0)=="C3 · 5","Scale shortcut or left fingering failed");
        foreach(float tempo in new[]{.3f,.6f,.9f,1.2f})
        {
            var cruise=new PianoFlight(PianoFlight.CruiseChoice);
            var calls=new List<int>();int clicks=0;
            void Fly(double beat)=>cruise.Tick(Epoch.AddTicks((long)Math.Round((beat+4)*TimeSpan.TicksPerSecond/tempo)),tempo,()=>clicks++,calls.Add);
            for(int beat=-4;beat<8;beat++)Fly(beat);
            for(int i=0;i<8;i++)
            {
                int due=8+i;
                Fly(due-.32);Require(!cruise.InGate(i),"Outside pass scored");
                Fly(due+(i==1?.18:.001));
                Require(cruise.InGate(i) && cruise.Press(low[i],tempo)<0 && cruise.Label(i)==PianoPractice.NoteName(high[i]),"Partial octave incorrectly rewarded");
                Require(cruise.StarAt(due).Grade==PianoFlight.Timing.Empty,"Partial pair produced a star");
                float strength=cruise.Press(high[i],tempo);
                var mark=cruise.StarAt(due);
                Require(mark.Melody && mark.Grade==(i==1?PianoFlight.Timing.Late:PianoFlight.Timing.Center),"Paired timing star disagreed with note timing");
                Require(i==1?strength>0 && strength<.5f:strength>.98f,"Feedback did not reflect timing precision");
                Fly(due+.32);Require(!cruise.InGate(i),"Target remained eligible after crossing");
            }
            Fly(15.999996);Fly(16.001);
            var expected=low.Zip(high,(l,h)=>new[]{l,h}).SelectMany(pair=>pair).Concat(new[]{48,60});
            Require(clicks==21 && calls.SequenceEqual(expected) && cruise.Stage.Contains("thirds"),"Scale demo or downbeat drifted");
        }
        // An unplayed beat cannot silently bridge two separate constellations.
        var pulse=new PianoFlight();
        void Step(double beat)=>pulse.Tick(Epoch.AddSeconds(4+beat),1,()=>{},_=>{});
        Step(-4);Step(0);pulse.Press(48,1);Step(2);pulse.Press(48,1);
        Require(pulse.StarAt(0).Grade==PianoFlight.Timing.Center && pulse.StarAt(1).Grade==PianoFlight.Timing.Empty &&
            pulse.StarAt(2).Grade==PianoFlight.Timing.Center,"A missed pulse drew a timing star");
        pulse.RestartRound();
        Require(pulse.StarAt(0).Grade==PianoFlight.Timing.Empty,"Old constellation survived an explicit restart");
        Console.WriteLine("Paper Flight passed both full C major octaves up and down, separate and paired hands, missing or rolled pairs, four tempos, warm-ups, pitch feedback and continuous retries.");
    }

    static void CheckScaleAndMenu(PianoPractice p)
    {
        int[] notes={57,59,61,62,64,66,68,69,68,66,64,62,61,59,57};
        int[] fingers={1,2,3,1,2,3,4,5,4,3,2,1,3,2,1};
        var fall=new PianoFallingNotes();
        var input=new PianoMenuInput();
        int ms=100, strokes=0;
        void Down(int n)=>Press(p,n,ms+=10);
        void Up(int n)=>Lift(p,n,ms+=10);
        void Stroke(ISet<int> keys)
        {
            strokes++;
            if(keys.SetEquals(new[]{69,73,76}))p.StartExercise(PianoPractice.AMajorScale);
            else if(keys.SetEquals(new[]{71}))p.SetMenuOpen(false);
            input.ScreenChanged();
        }
        void Midi(int n,DateTime t,bool down)=>input.Key(n,down,t,p.MenuOpen,Stroke);
        p.MidiKeyChanged+=Midi;
        p.MidiInputReset+=input.Reset;
        Down(60);Down(61);Down(62);
        Require(!input.WantsMenu(Epoch.AddMilliseconds(ms+650)) && input.WantsMenu(Epoch.AddMilliseconds(ms+710)),"Menu chord hold threshold");
        input.ScreenChanged();p.SetMenuOpen(true);Up(62);Up(61);Up(60);
        Require(strokes==0,"Opening chord selected a menu row");
        Down(73);Down(76);Down(69);Up(73);Up(69);
        Require(strokes==0,"Rolled chord selected before release");
        Up(76);
        Require(strokes==1 && p.IsScale && !p.MenuOpen && p.StepIndex==0,"Selecting by chord graded a lesson note");
        Down(58);Up(58);Require(p.StepIndex==0,"Wrong note advanced scale");
        for(int i=0;i<notes.Length;i++)
        {
            Require(p.TargetNote==notes[i] && p.Status.Contains("finger "+fingers[i]) && p.StepCount==15,"Wrong scale pitch or fingering at "+i);
            Require(p.TutorialStage.Contains(i<8?"Ascending":"Descending"),"Wrong direction at "+i);
            for(int f=0;f<70;f++)fall.Update(p,.1f);
            Require(fall.Visible.Any(c=>c.ShowLanding && c.Bottom==0 && !c.Bass && c.Midi==notes[i]),"Scale target has no rear cue");
            if(i==3)
            {
                p.SetMenuOpen(true);input.ScreenChanged();
                Down(62);Up(62);Tick(p,ms+=450);Require(p.StepIndex==3,"Menu input advanced the paused scale");
                Down(71);Up(71);Require(!p.MenuOpen && p.StepIndex==3,"Returning lost progress");
            }
            Down(notes[i]);Down(notes[i]);Require(p.StepIndex==i,"Duplicate note-on credited");
            Up(notes[i]);Require(p.StepIndex==i+1,"Scale release lost");
        }
        Require(p.TutorialCompleted && p.CompletionSummary.Contains("A major"),"Missing scale completion");
        p.RepeatExercise();Down(57);Down(59);Up(57);Up(59);
        Require(p.StepIndex==2,"Overlapping scale attacks were lost");
        p.SetMenuOpen(true);input.ScreenChanged();Down(61);p.SetMenuOpen(false);input.ScreenChanged();Up(61);
        Require(p.StepIndex==2,"Controller resume graded a held selection");
        for(int i=2;i<notes.Length;i++)p.Audition(notes[i]);
        Require(p.TutorialCompleted,"Controller scale did not complete");
        p.StopExercise();
        p.SetMenuOpen(true);input.ScreenChanged();Down(65);Call(p,"ResetMidiKeys",Type.EmptyTypes);Up(65);
        Require(strokes==3,"Disconnect submitted an unfinished gesture");
        p.SetMenuOpen(false);
        p.MidiKeyChanged-=Midi;p.MidiInputReset-=input.Reset;
        Console.WriteLine("A major: all 15 pitches, fingerings and rear cues; wrong notes, legato, replay, controller, menu hold/selection, resume and disconnect passed.");
    }

    static void CheckLessonTwo(PianoPractice p, string reference)
    {
        var rows=System.IO.File.ReadAllLines(reference);
        int ms=7000;
        void Down(int n)=>Press(p,n,ms+=2);
        void Up(int n)=>Lift(p,n,ms+=2);
        void Hold()=>Tick(p,ms+=360);
        var fall=new PianoFallingNotes();
        p.StartExercise(PianoPractice.LessonTwo);
        Require(p.StepCount==103 && rows.Length==p.StepCount,"Incomplete Lesson 2");
        var held=new HashSet<int>();
        int[] Notes(string csv) => csv.Length==0 ? Array.Empty<int>() : csv.Split(',').Select(int.Parse).ToArray();
        for(int i=0;i<rows.Length;i++)
        {
            var row=rows[i].Split('\t');
            var left=Notes(row[3]);var right=Notes(row[4]);var attacks=Notes(row[5]);
            var required=left.Concat(right).Distinct().ToArray();
            var current=p.ChordStep;
            Require(p.IsChordLesson && p.StepIndex==i && p.TutorialStage==row[0] && current.Chord==row[2] &&
                Math.Abs(current.Beat-float.Parse(row[1],System.Globalization.CultureInfo.InvariantCulture))<.0001f &&
                current.Strike.SequenceEqual(attacks) && current.Left.SequenceEqual(left) && current.Right.SequenceEqual(right),
                "Practice diverged from Jam at checkpoint "+i);
            for(int f=0;f<70;f++)fall.Update(p,.1f);
            foreach(int n in required) Require(fall.Visible.Any(c=>c.Midi==n && c.ShowLanding && c.Bottom==0 &&
                c.Bass==left.Contains(n)),"Missing rear landing for sustained or attacked note "+n+" at "+i);
            foreach(int n in held.Where(n=>!required.Contains(n)||attacks.Contains(n)).ToArray()){Up(n);held.Remove(n);}
            foreach(int n in required.Where(n=>!held.Contains(n))){Down(n);held.Add(n);}
            if(i==3){Down(70);Hold();Require(p.StepIndex==3,"Extra key accepted");Up(70);}
            Hold();Require(p.StepIndex==i+1,"Could not complete checkpoint "+i);
        }
        Require(p.TutorialCompleted && p.CompletionSummary.Contains("16"),"Full lesson completion missing");
        foreach(int n in held)Up(n);
        for(int i=0;i<LessonTwoScore.Passages.Length;i++)
        {
            p.StartExercise(PianoPractice.LessonTwo,i);
            var passage=LessonTwoScore.Passages[i];fall.Update(p,0);
            Require(p.StepCount==passage.Steps.Length && p.TutorialStage==passage.Name &&
                Math.Abs(p.BeatAt(p.StepCount)-passage.StartBeat-passage.Length)<.001f,"Individual passage boundaries");
            foreach(var n in p.ChordStep.Strike)p.Audition(n);
            Call(p,"TickTutorial",new[]{typeof(DateTime)},DateTime.UtcNow.AddSeconds(.5));
            Require(p.StepIndex==1,"Controller could not assemble the chord");
            p.RepeatExercise();Require(p.StepIndex==0 && p.TutorialStage==passage.Name,"Replay lost passage");
        }
        p.StartExercise(PianoPractice.LessonTwo,0);
        Down(60);Hold();Up(60);Down(64);Hold();Up(64);Down(67);Hold();
        Down(60);Down(64);Down(67);Hold();Require(p.StepIndex==3 && !p.TutorialCompleted,"Held G counted as a fresh strike");
        Up(67);Down(67);Hold();Require(p.TutorialCompleted && p.StepCount==4,"Single passage did not finish");
        p.RepeatExercise();Hold();Require(p.StepIndex==0 && p.Status.Contains("Release"),"Held keys credited on restart");
        Up(60);Up(64);Up(67);
        p.StopExercise();
        Console.WriteLine("Lesson 2: all 103 checkpoints matched Jam pitch, beat, chord, hand, attack and sustain data. Full MIDI run, all 16 selectable passages, chord entry, repeated strikes, rear landing cues and replay passed.");
    }
    static void CheckTwoHands(PianoPractice p, AudioSource backing)
    {
        // Independent transcription. Repeated phrases and the lower G are intentional.
        string[] bars={"EEFG","GFED","CCDE","EDD","EEFG","GFED","CCDE","DCC",
            "DDEC","DEFEC","DEFED","CDg","EEFG","GFED","CCDE","DCC"};
        int[] bass={48,55,48,55,48,55,53,48,55,48,55,50,48,55,53,48};
        int Pitch(char letter) => new[]{60,62,64,65,67,55}["CDEFGg".IndexOf(letter)];
        int ms=8500, index=0;
        void Down(int note)=>Press(p,note,ms+=8);
        void Up(int note)=>Lift(p,note,ms+=8);
        p.StartExercise(PianoPractice.TwoHandOde);
        Require(p.BassTarget==48 && p.TargetNote==64 && p.StepCount==62,"Two-hand starting targets");
        Down(64);Up(64);Down(47);Down(64);Up(64);Up(47);
        Require(p.StepIndex==0,"Right hand alone or wrong bass advanced");
        p.RepeatExercise();
        int downbeat=ms+5000; Tick(p,ms);
        for(int b=0;b<bars.Length;b++)
        {
            Require(p.BassTarget==bass[b] && p.TutorialStage.Contains("Bar "+(b+1)+"/16"),"Wrong bar or bass note");
            Call(p,"PreviewBar",new[]{typeof(DateTime)},Epoch.AddMilliseconds(ms));
            var clip=backing.LastClip;
            Require(clip.Samples.Length==80000 && clip.Name=="Ode to Joy bar "+(b+1) && p.StepIndex==index,"Preview changed progress or metre");
            backing.Stop(); Tick(p,ms);
            int start=0;
            for(int n=0;n<bars[b].Length;n++)
            {
                int target=Pitch(bars[b][n]);
                Require(p.TargetNote==target,"Wrong tune in bar "+(b+1));
                double right=Amplitude(clip.Samples,start+190,target);
                double left=Amplitude(clip.Samples,start+190,bass[b]);
                Require(right>.17 && left>.012,"Missing concert pitch in bar "+(b+1)+" note "+(n+1));
                int length=20000;
                if(b==3||b==7||b==15) length=new[]{30000,10000,40000}[n];
                if(b==9||b==10) length=new[]{20000,10000,10000,20000,20000}[n];
                if(b==11 && n==2) length=40000;
                start+=length;
                ms=downbeat+(int)Math.Round(p.BeatAt(index)*1000.0/p.BeatsPerSecond);
                if(n==0 && b%2==0){Down(target);Down(bass[b]);}
                else {if(n==0)Down(bass[b]);Down(target);}
                Down(target);
                Require(p.StepIndex==index,"Note was counted twice without a release");
                Up(target);
                Require(p.StepIndex==++index,"A held bass prevented advancing the melody at "+index+" · "+p.Status);
            }
            Require(start==80000,"Incomplete rhythmic bar "+(b+1));
            Up(bass[b]);
        }
        Require(p.TutorialCompleted && !p.IsPracticing && p.BassTarget==-1 && p.CompletionSummary.Contains("16"),"No full-lesson completion");
        p.RepeatExercise();
        p.Audition(64);
        Require(p.StepIndex==0,"Controller melody alone advanced");
        p.Audition(48);
        foreach(char c in bars[0]) p.Audition(Pitch(c));
        Require(p.StepIndex==4 && !p.IsHeld(48) && p.BassTarget==55,"Controller bass leaked across bars");
        p.Audition(67);Require(p.StepIndex==4,"Forgotten controller bass accepted");
        p.Audition(55);p.Audition(67);Require(p.StepIndex==5,"Next controller bass did not work");
        p.RepeatExercise();Down(48);Down(64);
        Call(p,"ResetMidiKeys",Type.EmptyTypes);Tick(p,ms+=400);
        Require(p.StepIndex==0 && !p.HasHeldNotes,"Disconnect credited a pending note");
        Down(48);Down(64);Up(64);Up(48);Down(64);Up(64);
        Require(p.StepIndex==1,"Released bass stayed latched in MIDI mode");
        p.StopExercise();
        Console.WriteLine("Complete two-hand theme: all 62 melody attacks, 16 bass parts and timed audio bars, either hand first, held bass, wrong keys, replay, disconnect and controller input passed.");
    }

    static void CheckOdeRetry()
    {
        var p=new PianoPractice();
        p.StartExercise(PianoPractice.TwoHandOde);
        int start=0;
        for(int take=1;take<=2;take++)
        {
            Tick(p,start);
            int downbeat=start+(take==1 ? 5000 : 2000);
            for(int i=0;i<p.StepCount;i++)
            {
                int time=downbeat+(int)Math.Round(p.BeatAt(i)*1000.0/p.BeatsPerSecond);
                int bass=p.BassTarget, melody=p.TargetNote;
                var bar=OdeToJoyScore.Bars[p.CurrentBar];
                if(i==bar.Start)Press(p,bass,time);
                if(i==10 && take==1){Press(p,63,time-35);Lift(p,63,time-20);}
                Press(p,melody,time); Lift(p,melody,time+60);
                if(i+1==bar.Start+bar.Notes.Length)Lift(p,bass,time+60);
                start=time+60;
            }
            Require(take==1 ? p.IsPracticing && p.TakeNumber==2 && p.LastTakeScore==98 : p.TutorialCompleted && p.LastTakeScore==100,
                "Ode must remember an extra pitch after correction and replay all sixteen bars");
        }
    }

    static void CheckEarlyLargoChord()
    {
        var p = new PianoPractice();
        p.StartExercise(PianoPractice.DvorakLargo);
        var fall = new PianoFallingNotes();
        const int fps = 72;
        float stride = p.BeatsPerSecond / fps;
        float[] previous = null;
        for (int frame = 0; frame <= 405; frame++)
        {
            var now = Epoch.AddSeconds(frame / (double)fps);
            if (frame == 324) // Half a second before the opening chord is due.
            {
                Press(p,48,4500);
                Press(p,64,4500);
            }
            Tick(p,(int)Math.Round(frame * 1000.0 / fps));
            fall.Update(p,1f/fps,now);
            if (frame==0)
                Require(fall.Visible.Count(c=>c.StartBeat==0 && c.EntranceWindow==PianoFallingNotes.Window)==2,
                    "Both opening notes should enter at the distant end of the count-in");
            if (frame==323)
                Require(fall.Visible.Any(c=>c.StartBeat>=4 && c.EntranceWindow==0),
                    "Later bars should use their usual lanes");
            if (frame < 323) continue;
            var bottoms = new[] {48,64,67}.Select(pitch => fall.Visible.First(c => c.Midi==pitch).Bottom).ToArray();
            if (previous!=null)
                for (int i=0; i<bottoms.Length; i++)
                    Require(bottoms[i]<=previous[i]+.001f && previous[i]-bottoms[i]<=2*stride+.002f,
                        "Early Largo chord jumped on screen at frame "+frame);
            previous = bottoms;
        }
        Require(p.StepIndex==1 && Math.Abs(previous[2]-(1.5f-(405f/fps-4.5f)*p.BeatsPerSecond))<.005f,
            "Following Largo note did not catch up to its graded beat");
    }

    static void CheckProjectedSlowdown()
    {
        var music = new PianoPractice();
        music.SetTempo(50);
        music.StartExercise(PianoPractice.RachmaninoffPrelude);
        var fall = new PianoFallingNotes();
        float previousHeight = -1f;
        bool sawSlowdown = false;
        int[] held = Array.Empty<int>();
        // The first two octave chords arrive half a second before their beats.
        for (int frame=0; frame<=960; frame++)
        {
            int ms = (int)Math.Round(1000.0*frame/72);
            if (frame==684 || frame==768)
            {
                held = music.ChordStep.Strike;
                foreach (int pitch in held) Press(music,pitch,ms);
            }
            if (frame==702 || frame==786)
                foreach (int pitch in held) Lift(music,pitch,ms);
            Tick(music,ms);
            fall.Update(music,1f/72,Epoch.AddMilliseconds(ms));
            var ahead = fall.Visible.Find(c => c.Midi==49 && c.StartBeat==2);
            if (ahead.Top==0 || ahead.Bottom>fall.ProjectedWindow)
            {
                Require(previousHeight<0,"Rachmaninoff's third chord left the projection during slowdown");
                continue;
            }
            float height = .52f*ahead.Bottom/fall.ProjectedWindow;
            if (previousHeight>=0)
                Require(height<=previousHeight+.00001f && previousHeight-height<.008f,
                    "Projected chord jumped when the practice tempo changed");
            previousHeight=height;
            sawSlowdown |= music.TempoPercent==40;
        }
        Require(sawSlowdown && previousHeight==0 && Math.Abs(fall.ProjectedWindow-.96f)<.0001f,
            "The third chord must land and the lane must settle at the slower tempo");
    }

    static void CheckFallingNotes(PianoPractice p, AudioSource audio)
    {
        var fall=new PianoFallingNotes();
        double frameSeconds=0;
        void Frame(float dt=0){frameSeconds+=dt;fall.Update(p,dt,Epoch.AddMilliseconds(Math.Round(frameSeconds*1000)));}
        void Wait(){for(int i=0;i<90;i++)Frame(.05f);}
        var close=new[] { 10.25f,9f,10f,10.5f,10f,10.75f,12f }
            .Select((at,i)=>new PianoFallingNotes.Cue { StartBeat=at, Midi=i<2?60:72, Bass=i==4 }).ToList();
        PianoFallingNotes.MarkOrder(close,10);
        Require(close.Select(c=>c.Order).SequenceEqual(new[]{2,0,1,3,1,0,0}),
            "Attack order must group simultaneous hands, distinguish repeats and skip sustains");
        PianoFallingNotes.Cue Cue(int midi,bool bass) => fall.Visible.First(n=>n.Midi==midi && n.Bass==bass);
        PianoFallingNotes.Cue Landing(int midi)
        {
            Require(fall.TryLanding(midi,out var cue),"Missing key highlight for "+midi+" at "+frameSeconds+" step "+p.StepIndex);
            return cue;
        }
        foreach (int speed in new[]{75,50,25})
        {
            p.SetTempo(speed);
            p.StartExercise(PianoPractice.TwoHandOde); Frame();
            Frame(250f/speed);
            Require(Math.Abs(Cue(64,false).Height-PianoFallingNotes.DropHeight/2)<.001f,"Halfway at selected tempo");
            Require(!Cue(64,false).StrikeCue && !Cue(48,true).StrikeCue,"A falling chord flashed before its attack");
            Frame(250f/speed);
            Require(Cue(64,false).StrikeCue && Cue(48,true).StrikeCue,"Both pitch labels must flash on the chord attack");
            Require(Cue(64,false).Bottom==0 && Cue(64,false).Order==1 && Cue(48,true).Order==1,"Hands share first attack at selected tempo");
            Require(fall.TryNextAttack(64,out _) && fall.TryNextAttack(48,out _) && !fall.TryNextAttack(65,out _),
                "Spotlight must include both hands at the same onset and exclude the following F");
            var pitches=fall.Visible.Where(n=>n.Midi==64 && !n.Bass).Take(2).ToArray();
            Require(pitches.Length==2 && Math.Abs(pitches[1].Height-pitches[0].Height-1.7f/6)<.001f,
                "Tempo changed the distance between repeated attacks");
            Call(p,"PreviewBar",new[]{typeof(DateTime)},Epoch.AddMilliseconds(Math.Round(frameSeconds*1000)));
            audio.timeSamples=(int)Math.Round(audio.clip.frequency/p.BeatsPerSecond);
            Require(Math.Abs(p.PreviewBeat-1)<.001f,"Preview clock at selected tempo");
            audio.Stop();
        }
        frameSeconds=0; p.SetTempo(100);
        p.StartExercise(PianoPractice.TwoHandOde);Frame();
        var opening=Cue(64,false);var left=Cue(48,true);
        Require(opening.Height>1.65f && left.Height==opening.Height && opening.TailHeight<=PianoFallingNotes.DropHeight,
            "Both hands must enter together at overhead height");
        Require(Landing(64).Approach==0 && !Landing(64).Bass && Landing(48).Bass && !fall.TryLanding(67,out _),
            "Distant notes must leave the keyboard clear");
        float previousHeight=opening.Height, previousLight=opening.Approach;
        for(int i=0;i<49;i++)
        {
            Frame(.1f);
            var cue=Landing(64);
            Require(cue.Height<previousHeight && (cue.Bottom>=3 ? cue.Approach==0 : cue.Approach>previousLight) &&
                Landing(48).Approach==cue.Approach,"Landing lights failed to track the descending notes");
            previousHeight=cue.Height;previousLight=cue.Approach;
        }
        Require(Math.Abs((opening.Height-previousHeight)/4.9f-.34f)<.001f && previousHeight>0,
            "Opening note must descend at 34 cm per second and still be airborne after 4.9 s");
        Frame(.1f);
        var repeated=fall.Visible.Where(n=>n.Midi==64 && !n.Bass).ToArray();
        Require(fall.Visible.Count(n=>!n.Bass)>=6 && repeated.Length>=2 && repeated[0].Bottom==0 && repeated[0].Top<repeated[1].Bottom &&
            Cue(48,true).Top>repeated[0].Top,"Repeated E or held C rendered incorrectly");
        Require(Math.Abs(repeated[1].Height-repeated[0].Height-1.7f/6)<.001f &&
            Math.Abs(repeated[0].TailHeight-.0414f)<.001f && repeated[0].TailHeight<repeated[1].Height,
            "Quarter notes must be about 4 cm long and 28 cm apart");
        Require(Landing(64).Approach==1 && Landing(48).Approach==1 && Landing(65).Approach<1,
            "Upcoming repeated E dimmed a landed E, or a later F lit fully before arrival");
        Frame(0);Require(Landing(64).Approach==1,"Pause dimmed the waiting key");
        Press(p,65,19000);Lift(p,65,19200);Wait();
        Require(p.StepIndex==0 && Cue(64,false).Bottom==0 && fall.Visible.Count(n=>n.Bass && n.Bottom==0)==1,"Missed note passed the keys");
        Press(p,48,19400);Press(p,64,19430);frameSeconds=19.43;Frame(.1f);
        Require(Cue(64,false).Top<repeated[0].Top && Cue(48,true).Bottom==0,"Correct attack did not consume the note");
        Lift(p,64,19600);frameSeconds=19.60;Frame(.1f);
        Require(!Cue(48,true).StrikeCue && !Cue(64,false).StrikeCue,"Held bass or approaching repeat gave a false play signal");
        Require(p.StepIndex==1 && Cue(64,false).Bottom>0 && Cue(64,false).Bottom<1 && Cue(48,true).Bottom==0,"Next note jumped or bass retriggered");
        Require(fall.TryNextAttack(64,out var nextE) && nextE.Bottom>0 && !fall.TryNextAttack(48,out _),
            "Repeated E must take focus while sustained bass drops out");
        Lift(p,48,19680);
        Call(p,"PreviewBar",new[]{typeof(DateTime)},Epoch.AddMilliseconds(Math.Round(frameSeconds*1000)));audio.timeSamples=50000;Frame();
        Require(Landing(65).Approach==1 && Landing(48).Approach==1 && !fall.TryLanding(64,out _) && p.StepIndex==1,"Animation disagreed with the audio sample at 2.5 beats");
        Call(p,"PreviewBar",new[]{typeof(DateTime)},Epoch.AddMilliseconds(Math.Round(frameSeconds*1000)));Frame();Require(Landing(64).Approach==1,"Replaying a demo failed to rewind");
        audio.Stop();Frame();Require(p.StepIndex==1 && Landing(64).Approach<1 && Cue(64,false).Bottom>0,"Preview changed the practice clock");
        p.RepeatExercise();Frame();Require(Cue(64,false).Bottom==opening.Bottom,"Replay lost count-in");
        p.StartExercise(PianoPractice.GuideTones);Frame();Require(!fall.Visible.Any(n=>n.Bass),"Guide tone drew bass");
        p.StartExercise(PianoPractice.LessonTwo,3);Frame();
        Require(Cue(52,true).Bottom>0 && Cue(60,false).Bottom==Cue(52,true).Bottom,"Open C landing cues missing");
        p.StopExercise();Frame();Require(fall.Visible.Count==0 && !fall.TryLanding(60,out _) && !fall.TryLanding(52,out _),"Free play left falling notes or highlights");
        Console.WriteLine("Overhead entry, progressively brighter two-hand landings, nearest repeated attack, waiting, sustain, audio-clock preview, replay and free-play cleanup passed.");
    }

    // Spectral amplitude at a known piano frequency over 100 ms of the mixed preview.
    static double Amplitude(float[] samples,int from,int note)
    {
        double w=2*Math.PI*440*Math.Pow(2,(note-69)/12.0)/24000, real=0, imag=0;
        const int n=2400;
        for(int i=0;i<n;i++)
        {
            real+=samples[from+i]*Math.Cos(w*i);
            imag+=samples[from+i]*Math.Sin(w*i);
        }
        return 2*Math.Sqrt(real*real+imag*imag)/n;
    }

}

namespace UnityEngine
{
    public class TextAsset { public string text; }
    public static class Resources
    {
        public static T Load<T>(string name) where T : class,new() =>
            typeof(T)==typeof(AudioClip) ? new AudioClip {Name=name} as T :
            new TextAsset {text=System.IO.File.ReadAllText("Assets/Resources/"+name+".txt")} as T;
    }
    [AttributeUsage(AttributeTargets.Class)] class DefaultExecutionOrder:Attribute{public DefaultExecutionOrder(int n){}}
    [AttributeUsage(AttributeTargets.Class)] class RequireComponent : Attribute { public RequireComponent(Type component) {} }
    public class AudioListener : MonoBehaviour { public T GetComponent<T>() where T:class => null; }
    public static class AudioSettings { public static int outputSampleRate => 48000; public static event Action<bool> OnAudioConfigurationChanged { add {} remove {} } }
    public static class PlayerPrefs { public static int GetInt(string key,int fallback)=>fallback; public static void SetInt(string key,int value) {} public static void Save() {} }
    public static class Debug { public static void LogWarning(string message) {} }
    [AttributeUsage(AttributeTargets.Field)] class SerializeField:Attribute{}
    public class Object { public static void Destroy(object o){} }
    public class MonoBehaviour { protected static T FindFirstObjectByType<T>() where T:new() => new T(); public GameObject gameObject=new GameObject(); public bool isActiveAndEnabled=true;protected void Destroy(object o){} }
    public class GameObject { public T AddComponent<T>() where T:new()=>new T(); }
    public class AudioSource
    {
        public static readonly List<AudioSource> All=new List<AudioSource>();public AudioSource(){All.Add(this);}
        public bool playOnAwake,loop;public float spatialBlend;public AudioClip LastClip;
        public readonly List<string> Notes=new List<string>();public readonly List<float> Levels=new List<float>();
        public float volume=1f,pitch=1f;
        public AudioClip clip;
        public int timeSamples;
        public bool isPlaying;
        public void Pause(){isPlaying=false;}
        public void UnPause(){isPlaying=clip!=null;}
        public void Stop(){isPlaying=false;timeSamples=0;}
        public void Play(){timeSamples=0;isPlaying=true;PlayOneShot(clip,volume);}
        public void PlayOneShot(AudioClip clip,float level){LastClip=clip;Notes.Add(clip.Name.Replace("Practice ",""));Levels.Add(level);}
    }
    public class AudioClip
    {
        public string Name;public int frequency=>SampleRate;public int SampleRate;public float[] Samples;
        public int channels,samples;
        public static implicit operator bool(AudioClip clip) => clip != null;
        public static AudioClip Create(string n,int count,int channels,int rate,bool stream)=>new AudioClip{Name=n,SampleRate=rate,samples=count,channels=channels};
        public void SetData(float[] samples,int offset){ Samples=samples; }
        public bool GetData(float[] target,int offset)
        {
            for (int i=0; i<target.Length; i++) target[i]=Samples[(offset*channels+i)%Samples.Length];
            return true;
        }
    }
    public static class Time{public static float unscaledTime;public static float unscaledDeltaTime=>.01f; public static float realtimeSinceStartup=>unscaledTime;}
    public static class Mathf
    {
        public const float PI=(float)Math.PI;
        public static float Pow(float x,float y)=>(float)Math.Pow(x,y);
        public static float Sin(float x)=>(float)Math.Sin(x);
        public static float Exp(float x)=>(float)Math.Exp(x);
        public static float Min(float x,float y)=>Math.Min(x,y);
    }
}
#endif
