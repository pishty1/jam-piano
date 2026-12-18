using System;
using System.Collections.Generic;

// The call, beat lights, target crossings and MIDI scoring share the same beat clock.
internal sealed class PianoFlight
{
    internal const int Bass=48, CruiseChoice=-4, ScaleChoice=-5, FirstScaleRound=3;
    internal struct TimingStar
    {
        internal Timing Grade;
        internal int Beat;
        internal float Attack,ErrorSeconds;
        internal bool Melody;
    }
    // Absolute beat numbers keep the last few strikes visible across phrase changes.
    private readonly TimingStar[] stars=new TimingStar[8];
    internal TimingStar StarAt(int absoluteBeat)
    {
        var star=stars[absoluteBeat&7];
        return star.Beat==absoluteBeat?star:default;
    }
    private static Timing Grade(float seconds)=>seconds<-.10f?Timing.Early:seconds>.10f?Timing.Late:Timing.Center;
    private void Trace(int due,float seconds,bool melody)
    {
        int absolute=(int)courseStart+due;
        if(!melody && StarAt(absolute).Melody)return;
        stars[absolute&7]=new TimingStar{Beat=absolute,Attack=CourseBeat,ErrorSeconds=seconds,Grade=Grade(seconds),Melody=melody};
    }
    internal enum Timing { Empty, Early, Center, Late }
    private enum Hands { Pulse, Left, Right, Both }
    internal struct Stroke { internal int Pitch; internal float Start, End, Resonance; }
    internal readonly List<Stroke> Ribbon=new(64);
    internal readonly Timing[] PulseGrades=new Timing[16];
    internal readonly float[] ClearedAt=new float[8];
    private readonly int[] played=new int[8];
    private readonly float[] firstAt=new float[8];
    private readonly int[] melodyNearBeat=new int[16];
    private static readonly int[] leftFingers={5,4,3,2,1,3,2,1},rightFingers={1,2,3,1,2,3,4,5};

    internal static int ScalePitch(int key)=>Bass+12*(key/7)+PianoScale.CMajor.RootNote(key%7)-60;
    internal static int ScaleIndex(int pitch)
    {
        if(pitch<Bass || pitch>72)return -1;
        int degree=PianoScale.CMajor.DegreeOf(pitch);
        return degree<0?-1:7*((pitch-Bass)/12)+degree;
    }
    private sealed class Pattern
    {
        internal readonly Hands Hand;
        internal readonly string Title,HandCue,ListenCue,EchoCue;
        internal readonly int Length,KeyMask;
        internal readonly int[] Slots,Left,Right;
        internal readonly string[] Labels,LeftNames,RightNames;
        internal Pattern(string title,Hands hand,params int[] degrees)
        {
            Title=title;Hand=hand;Length=degrees.Length;
            HandCue=hand==Hands.Left?"Left hand":hand==Hands.Right?"Right hand":"Both hands";
            ListenCue=HandCue+" · listen";EchoCue=hand==Hands.Both?"Play both together":HandCue+" · echo";
            int count=Array.FindAll(degrees,d=>d>=0).Length;
            Slots=new int[count];Left=new int[count];Right=new int[count];
            Labels=new string[count];LeftNames=new string[count];RightNames=new string[count];
            KeyMask=hand==Hands.Pulse?1:0;
            for(int beat=0,i=0;beat<Length;beat++)
            {
                int degree=degrees[beat];if(degree<0)continue;
                Slots[i]=beat;
                if(hand==Hands.Left || hand==Hands.Both)Left[i]=ScalePitch(degree);
                if(hand!=Hands.Left)Right[i]=ScalePitch(degree+7);
                if(Left[i]>0){KeyMask|=1<<(Left[i]-Bass);LeftNames[i]=PianoPractice.NoteName(Left[i]);}
                if(Right[i]>0){KeyMask|=1<<(Right[i]-Bass);RightNames[i]=PianoPractice.NoteName(Right[i]);}
                Labels[i]=hand switch {
                    Hands.Left=>LeftNames[i]+" · "+leftFingers[degree],
                    Hands.Right=>RightNames[i]+" · "+rightFingers[degree],
                    Hands.Both=>LeftNames[i]+" + "+RightNames[i],
                    _=>RightNames[i]
                };
                i++;
            }
        }
    }
    private static readonly int[] up={0,1,2,3,4,5,6,7},down={7,6,5,4,3,2,1,0};
    private static readonly Pattern[] guided={
        new("Find the pulse",Hands.Pulse,-1,-1,-1,-1),
        new("Two-note echo",Hands.Pulse,0,-1,2,-1),new("Three-note echo",Hands.Pulse,0,2,-1,3),
        new("Left · C3 to F3",Hands.Left,0,1,2,3),new("Left · G3 to C4",Hands.Left,4,5,6,7),
        new("Left · scale up",Hands.Left,up),new("Left · scale down",Hands.Left,down),
        new("Right · C4 to F4",Hands.Right,0,1,2,3),new("Right · G4 to C5",Hands.Right,4,5,6,7),
        new("Right · scale up",Hands.Right,up),new("Right · scale down",Hands.Right,down),
        new("Both · scale up",Hands.Both,up),new("Both · scale down",Hands.Both,down)
    };
    private static readonly Pattern[] cruise={
        guided[guided.Length-2],new("Both · thirds",Hands.Both,0,2,4,6,7,5,3,1),
        guided[guided.Length-1],new("Both · leave the gaps",Hands.Both,7,-1,5,6,4,-1,2,0)
    };
    internal static int GuidedCount=>guided.Length;
    private Pattern phrase;
    private DateTime downbeat;
    private int cruiseIndex,lastClick,blocked,releasedFirst;
    private bool extraAttack;
    private float courseStart;
    private Timing nextPulse;
    internal int Round {get;private set;}
    internal bool Cruise {get;private set;}
    internal float Beat {get;private set;}
    internal float CourseBeat=>courseStart+Beat;
    // Use the beat delivered to the metronome, including its boundary tolerance.
    internal bool CountingIn=>lastClick<0;
    internal int MetronomeCount=>lastClick<0?Math.Max(0,lastClick+5):1+lastClick%8;
    internal float BeatPhase=>Math.Clamp(Beat-lastClick,0f,1f);
    internal int CallLength=>phrase.Length;
    internal int Beats=>2*CallLength;
    internal int KeyMask=>phrase.KeyMask;
    internal bool Pulse=>phrase.Hand==Hands.Pulse;
    internal bool Paired=>phrase.Hand==Hands.Both;
    internal int TargetCount=>phrase.Slots.Length;
    internal int Left(int i)=>phrase.Left[i];
    internal int Right(int i)=>phrase.Right[i];
    internal int Pitch(int i)=>Right(i)>0?Right(i):Left(i);
    internal int CallBeat(int i)=>phrase.Slots[i];
    internal float PassAge(int i)=>Beat-(CallLength+CallBeat(i));
    internal string Label(int i)=>Paired && played[i]==1?phrase.RightNames[i]:
        Paired && played[i]==2?phrase.LeftNames[i]:phrase.Labels[i];
    internal string Stage=>phrase.Title;
    internal string HandCue=>Pulse?"Left hand · C3":phrase.HandCue;
    internal string Instruction=>Pulse?(TargetCount==0?"Tap C3 with the light":Beat<CallLength?"Listen · keep C3 going":"Play at the guide star"):
        Beat<CallLength?(Round==FirstScaleRound && Beat>=1.5f && Beat<3?"Finger 1 = thumb":phrase.ListenCue):phrase.EchoCue;
    internal string Transition {get;private set;}
    internal string Feedback {get;private set;}
    internal float FeedbackBeat {get;private set;}

    // Distances are metres in the guide star's local frame. At age zero every route
    // crosses its centre. X is monotone, so a target can enter the gate only once.
    internal const float GateRadius=.57f,GateDepth=.46f,ApproachBeats=1.85f,ExitBeats=.98f;
    internal static (float x,float y,float z) TargetOffset(int pitch,float age)
    {
        int degree=PianoScale.CMajor.DegreeOf(pitch);
        float side=degree==3 || degree==1 || degree==5?-1f:1f;
        float bend=degree==2?.52f:degree==3?.32f:.16f;
        float exit=Math.Max(0,age);
        float x=side*(age*(2.12f+.32f*age*age)+4.4f*exit*exit*exit);
        float y=bend*age*age+(degree==2?-.65f:.38f)*age;
        float z=age*(-1.48f+.46f*age)-1.55f*exit*exit;
        return (x,y,z);
    }
    internal float Centering(int i)
    {
        float due=CallLength+CallBeat(i);
        float error=Math.Max(Math.Abs(ClearedAt[i]-due),Math.Abs(firstAt[i]-due));
        return 1f-Math.Clamp(error/.265f,0f,1f);
    }
    internal bool InGate(int i)
    {
        var p=TargetOffset(Pitch(i),PassAge(i));
        return p.x*p.x+p.y*p.y<=GateRadius*GateRadius && Math.Abs(p.z)<=GateDepth;
    }
    internal PianoFlight(int entry=-1)
    {
        Cruise=entry==CruiseChoice;Round=Cruise?GuidedCount-1:entry==ScaleChoice?FirstScaleRound:0;
        phrase=Cruise?cruise[0]:guided[Round];
        RestartRound();
    }
    private void ClearPhrase()
    {
        extraAttack=false;blocked=0;releasedFirst=0;Feedback="";
        Array.Clear(played,0,played.Length);
        Array.Clear(PulseGrades,0,PulseGrades.Length);
        Array.Clear(melodyNearBeat,0,melodyNearBeat.Length);
        Array.Fill(ClearedAt,float.NegativeInfinity);
    }
    internal void RestartRound()
    {
        downbeat=default;Beat=-4;lastClick=-5;
        Ribbon.Clear();Array.Clear(stars,0,stars.Length);nextPulse=Timing.Empty;
        Transition="";ClearPhrase();
    }
    internal void Delay(TimeSpan duration) { if(downbeat!=default)downbeat+=duration; }

    internal void Tick(DateTime now,float bps,Action click,Action<int> demonstrate)
    {
        if(downbeat==default)downbeat=now.AddTicks((long)Math.Round(4.0*TimeSpan.TicksPerSecond/bps));
        Beat=(float)((now-downbeat).TotalSeconds*bps);
        if(Beat>=Beats)
        {
            int elapsed=Beats;
            AdvanceIfPassed();
            elapsed+=(int)Math.Floor((Beat-elapsed)/Beats)*Beats;
            courseStart+=elapsed;
            downbeat=downbeat.AddTicks((long)Math.Round(elapsed*(double)TimeSpan.TicksPerSecond/bps));
            Beat-=elapsed;lastClick=-1;
            // A held melody note can ring across the bar line.
            for(int i=Ribbon.Count-1;i>=0;i--)
            {
                var stroke=Ribbon[i];stroke.Start-=elapsed;stroke.End-=elapsed;
                if(stroke.End < -1.15f)Ribbon.RemoveAt(i);else Ribbon[i]=stroke;
            }
            ClearPhrase();
            if(Pulse && elapsed==Beats)PulseGrades[0]=nextPulse;
            nextPulse=Timing.Empty;
        }
        int whole=Math.Clamp((int)Math.Floor(Beat+.00001f),-4,Beats-1);
        if(whole<=lastClick)return;
        lastClick=whole;click();
        for(int i=0;i<TargetCount;i++)if(CallBeat(i)==whole)
        {
            if(Left(i)>0)demonstrate(Left(i));
            if(Right(i)>0)demonstrate(Right(i));
        }
    }

    internal bool Light(int pitch)
    {
        if(Pulse && pitch==Bass)return true;
        for(int i=0;i<TargetCount;i++)
        {
            int hand=pitch==Left(i)?1:pitch==Right(i)?2:0;
            if(hand==0)continue;
            if(Beat<CallLength-.35f){if(Math.Abs(Beat-CallBeat(i))<.36f)return true;}
            else if((played[i]&hand)==0 && InGate(i) && (blocked&(1<<i))==0)return true;
        }
        return false;
    }
    private void Hint(string text){Feedback=text;FeedbackBeat=Beat;}
    // Return the centering of a matched note, or -1 for an unscored attack.
    internal float Press(int pitch,float bps,bool tap=false)
    {
        int nearest=(int)Math.Floor(Beat+.5f);
        if(Pulse && pitch==Bass)
        {
            if(nearest<0 || nearest>Beats || (nearest==Beats?nextPulse:PulseGrades[nearest])!=Timing.Empty || Math.Abs(Beat-nearest)>.45f)return -1;
            float seconds=(Beat-nearest)/bps;
            var timing=Grade(seconds);
            Trace(nearest,seconds,false);
            if(nearest==Beats)nextPulse=timing;
            else PulseGrades[nearest]=timing;
            if(timing!=Timing.Center)Hint(timing==Timing.Early?"A little early":"A little late");
            return -1;
        }
        if(Beat<0 || Beat>=Beats)return -1;
        if(Pulse && pitch<60){Hint("Left hand · C3");return -1;}
        if(!Pulse && Beat<CallLength-.30f)return -1;
        if(Round==0)return -1;
        melodyNearBeat[Math.Min(nearest,Beats-1)]=pitch;
        if(Ribbon.Count==64)Ribbon.RemoveAt(0);
        Ribbon.Add(new Stroke{Pitch=pitch,Start=Beat,End=tap?Beat+.22f*bps:float.PositiveInfinity});
        for(int i=0;i<TargetCount;i++)
        {
            if(!InGate(i))continue;
            int flag=1<<i;
            if((blocked&flag)!=0)return -1;
            int hand=pitch==Left(i)?1:pitch==Right(i)?2:0;
            if(hand==0 || (played[i]&hand)!=0)
            {
                blocked|=flag;extraAttack=true;
                Hint(hand==0?"Find "+Label(i): "One tap per note");return -1;
            }
            if(played[i]==0)firstAt[i]=Beat;
            played[i]|=hand;
            if(Paired && played[i]!=3)return -1;
            if(Paired && ((releasedFirst&flag)!=0 || Math.Abs(Beat-firstAt[i])>.15f*bps))
            {
                blocked|=flag;Hint("Hands together");return -1;
            }
            ClearedAt[i]=Beat;
            int due=CallLength+CallBeat(i);
            float firstError=firstAt[i]-due,lastError=Beat-due;
            float seconds=(Math.Abs(firstError)>Math.Abs(lastError)?firstError:lastError)/bps;
            Trace(due,seconds,true);
            Feedback="";
            if(Grade(seconds)!=Timing.Center)Hint(seconds<0?"A little early":"A little late");
            float precision=Centering(i);
            var stroke=Ribbon[Ribbon.Count-1];stroke.Resonance=.45f+.55f*precision;Ribbon[Ribbon.Count-1]=stroke;
            return precision;
        }
        if(Beat>=CallLength){extraAttack=true;Hint("Wait for the star");}
        return -1;
    }
    internal void Release(int pitch)
    {
        if(Paired)
        {
            for(int i=0;i<TargetCount;i++)
                if((played[i]==1 && pitch==Left(i)) || (played[i]==2 && pitch==Right(i)))releasedFirst|=1<<i;
        }
        for(int i=Ribbon.Count-1;i>=0;i--)
        {
            var s=Ribbon[i];
            if(s.Pitch!=pitch || !float.IsPositiveInfinity(s.End))continue;
            s.End=Math.Max(s.Start,Beat);Ribbon[i]=s;break;
        }
    }
    private void AdvanceIfPassed()
    {
        int centered=0,early=0,late=0,missingBassPitch=0;
        for(int i=0;i<Beats;i++)
        {
            switch(PulseGrades[i])
            {
                case Timing.Center:centered++;break;
                case Timing.Early:early++;break;
                case Timing.Late:late++;break;
                case Timing.Empty:if(missingBassPitch==0)missingBassPitch=melodyNearBeat[i];break;
            }
        }
        for(int i=0;i<TargetCount;i++)
        {
            if(!float.IsNegativeInfinity(ClearedAt[i]))continue;
            Transition=Paired && played[i]==3?"Again · hands together":$"Again · {Label(i)} on beat {CallBeat(i)+1}";
            return;
        }
        if(extraAttack){Transition="Again · leave the gaps";return;}
        if(Pulse && centered<4)
        {
            Transition=missingBassPitch!=0 ? "Again · pair C3 with "+PianoPractice.NoteName(missingBassPitch) :
                early>late && early>=2?"Again · wait for the light":late>early && late>=2?"Again · play as it lights":"Again · four steady C3 taps";
            return;
        }
        if(!Cruise && Round<GuidedCount-1)phrase=guided[++Round];
        else
        {
            if(Cruise)cruiseIndex=(cruiseIndex+1)%cruise.Length;
            Cruise=true;phrase=cruise[cruiseIndex];
        }
        Transition=Stage+" · listen";
    }
}
