using System;
using System.Linq;
using System.Collections.Generic;

// One opening motif per piece. The score supplies the pitches and spacing.
internal sealed class PianoPhraseLab
{
    internal const int Choice=-3;
    private readonly int tonic, third;
    private readonly int[] scale, palette, melody;
    private readonly float[] offsets;
    private readonly bool prelude;
    private int round, index, demo, endings;
    private DateTime origin, replyStart, echoStart;
    private readonly List<(double at,int pitch,float gain)> reply=new();
    private int echoIndex;
    private bool echoing;
    internal Action<float> Performance;
    internal Action<int,double?> Strike;
    internal bool Listening => listening || echoing;
    internal float Gesture {get;private set;}
    private bool listening=true;
    private int octaveMask;
    private DateTime octaveStart;
    private static readonly string[] stages={"Find home","Invent an ending","Borrow the rhythm","Discover the phrase","Make it yours"};
    internal string Title => stages[Math.Min(round,4)];
    internal string Prompt { get; private set; }
    internal bool Complete => round==5 && !echoing;
    internal bool Written => round==3 && !listening;
    internal int Target => Written ? melody[index] : -1;
    internal bool Octaves {get;private set;}
    internal int Count => melody.Length;
    internal int Pitch(int i)=>melody[i];
    internal float Offset(int i)=>offsets[i];
    internal float Cursor(DateTime now,float bps)=>(float)(now-origin).TotalSeconds*bps;
    internal bool Lit(int n)=> Written ? n==Target || Octaves && n==Target-12 :
        !Listening && Array.IndexOf(round==0?palette:scale,n)>=0;

    internal PianoPhraseLab(int piece)
    {
        prelude=piece==PianoPractice.RachmaninoffPrelude;
        bool bach=piece==PianoPractice.BachInvention;
        tonic=bach?60:prelude?61:59;
        third=bach?4:3;
        scale=(bach?new[]{0,2,4,5,7,9,11,12}:new[]{0,2,3,5,7,8,10,12}).Select(x=>tonic+x).ToArray();
        palette=new[]{tonic,tonic+2,tonic+third,tonic+7};
        var score=bach?TwoHandScores.Bach.Passages:prelude?TwoHandScores.Prelude.Passages:TwoHandScores.Waltz.Passages;
        var events=score[0].Events.Where(e=>!e.Left).Take(bach?4:3).ToArray();
        melody=events.Select(e=>e.Notes[0]+(prelude?12:0)).ToArray();
        offsets=events.Select(e=>e.At-events[0].At).ToArray();
        Reset();
    }
    internal void Delay(TimeSpan duration)
    {
        if(origin!=default)origin+=duration;
        if(replyStart!=default)replyStart+=duration;
        if(echoStart!=default)echoStart+=duration;
        if(octaveStart!=default)octaveStart+=duration;
    }
    internal void Reset()
    {
        reply.Clear();echoing=false;
        index=demo=octaveMask=0; origin=default; listening=true;
        Prompt=round==0?"Listen to the home chord":"Listen to the call";
    }
    internal void Tick(DateTime now,float bps,Action<int,float> sound)
    {
        if(Complete)return;
        if(echoing)
        {
            double t=(now-echoStart).TotalSeconds;
            while(echoIndex<reply.Count && reply[echoIndex].at<=t)
            {
                var n=reply[echoIndex++];sound(n.pitch,n.gain);
                Prompt="Your reply · "+PianoPractice.NoteName(n.pitch);
            }
            if(t>=reply[reply.Count-1].at+.45){reply.Clear();echoing=false;origin=default;
                if(round==0)Prompt="Now end on "+PianoPractice.NoteName(tonic);}
            return;
        }
        if(origin==default)origin=now;
        float beat=Cursor(now,bps);
        Gesture=(float)Math.Cos(beat*2*Math.PI);
        if(listening)
        {
            if(round==0 && demo==0)
            {
                foreach(int interval in new[]{0,third,7})sound(tonic-12+interval,.16f);
                demo=Count;
            }
            while(demo<Count && beat>=offsets[demo])
            {
                sound(melody[demo],.36f);
                Prompt="Listen · "+PianoPractice.NoteName(melody[demo++]);
            }
            if(beat<(round==0?1:offsets[Count-1]+1))return;
            listening=false; origin=now.AddSeconds(round==3?PianoFallingNotes.ProjectedTravelSeconds:round==2?1/bps:0);
            Prompt=round==0?"Play a reply ending on "+PianoPractice.NoteName(endings==0?tonic+2:tonic):
                round==1?"Invent a reply ending on "+PianoPractice.NoteName(tonic):
                round==4?"Your variation · change pitch, rhythm or touch":"Ready";
        }
        if(round==2 || round==3)
        {
            float remaining=offsets[index]-Cursor(now,bps);
            string label=round==2?"Any scale note":PianoPractice.NoteName(Target)+(Octaves?" + "+PianoPractice.NoteName(Target-12):"");
            Prompt=(remaining>.12f?"Ready · ":"Play · ")+label;
            if(remaining<-.30f*bps){Performance?.Invoke(0);Reset();Prompt="Listen again";}
        }
    }
    internal void Press(int note,DateTime now,float bps,int velocity=90)
    {
        if(Listening || Complete)return;
        if(round==2 || round==3)
        {
            if (round==3)
            {
                int part=note==Target ? 1 : Octaves && note==Target-12 ? 2 : 0;
                var due=origin.AddTicks((long)Math.Round(offsets[index]*(double)TimeSpan.TicksPerSecond/bps));
                double offset=(now-due).TotalSeconds;
                if (part!=0) Strike?.Invoke(note,offset);
                if (part==0 || (octaveMask&part)!=0 || Math.Abs(offset)>PianoPractice.OnTimeSeconds)
                {
                    Performance?.Invoke(0);
                    Reset();
                    Prompt="Listen again";
                    return;
                }
            }
            else if(Math.Abs(Cursor(now,bps)-offsets[index])>.26f*bps){Performance?.Invoke(0);return;}
            if(round==2 && Array.IndexOf(scale,note)<0){Performance?.Invoke(0);return;}
            if(Octaves && round==3)
            {
                if(octaveMask==0 || (now-octaveStart).TotalSeconds>.18){octaveMask=0;octaveStart=now;}
                octaveMask|=note==Target?1:2;
                if(octaveMask!=3)return;
                octaveMask=0;
            }
        }
        else if(Array.IndexOf(round==0?palette:scale,note)<0)return;
        Performance?.Invoke(1);
        bool creative=round==0 || round==1 || round==4;
        if(creative)
        {
            if(reply.Count==0)replyStart=now;
            if(reply.Count==32)reply.RemoveAt(0);
            reply.Add(((now-replyStart).TotalSeconds,note,.36f*Math.Max(1,velocity)/127f));
        }
        index++;
        if(index<Count)return;
        if(round==0 || round==1)
        {
            int ending=round==0 && endings==0?tonic+2:tonic;
            if(note!=ending){Prompt="Finish on "+PianoPractice.NoteName(ending);return;}
            if(round==0 && endings++==0){index=0;Echo(now);return;}
        }
        if(round==3 && prelude && !Octaves)Octaves=true;
        else round++;
        if(creative){index=demo=octaveMask=0;listening=true;Echo(now);}
        else Reset();
    }

    private void Echo(DateTime now)
    {
        echoing=true;echoIndex=0;
        echoStart=now.AddSeconds(.35-reply[0].at);
        Prompt="Listen to your reply";
    }
}
