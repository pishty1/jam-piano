using System;

class PlayedNotePromptCheck
{
    const int E5=76;
    static readonly DateTime Start=new DateTime(2026,11,25,18,13,34,DateTimeKind.Utc);

    static DateTime At(int ms) => Start.AddMilliseconds(ms);
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static PianoPlayedNotePrompt Prompt()
    {
        var p=new PianoPlayedNotePrompt();p.Reset(E5);return p;
    }
    static void Pair(PianoPlayedNotePrompt p,int on,int off,int note=E5)
    {
        p.Receive(note,note,At(on),true);
        p.Receive(note,note,At(off),false);
    }

    static void RealE5(PianoPlayedNotePrompt p)
    {
        // Three note pairs independently observed from the physical Digital Piano, channel 1.
        Pair(p,0,432);
        Pair(p,1053,1947);
        p.Receive(E5,E5,At(2507),true);
        Check(p.Held && !p.Released && p.LastHeard==E5,"Third E5 onset did not reach visible MIDI feedback");
        p.Receive(E5,E5,At(2929),false);
        Check(!p.Held && p.Released && p.Completed==3,"432/894/422 ms E5 strikes were not counted exactly once");
    }

    public static void Main()
    {
        var noImages=Prompt();RealE5(noImages);
        Check(!noImages.ShouldDefer(At(4178),false),"Third E5 release needs the whole 1.25-second camera grace period");
        Check(noImages.ShouldDefer(At(4180),false),"Missing optical frames left three genuine E5 pairs prompting forever");

        var noise=Prompt();
        noise.Receive(E5,E5,At(0),false);
        Pair(noise,100,532,E5-1);Pair(noise,900,1400,E5+1);Pair(noise,1900,2300,E5-12);
        Check(noise.Completed==0 && !noise.Held && !noise.ShouldDefer(At(12000),false),
            "Wrong notes or an unpaired release spent a target attempt");
        noise.Receive(E5,88,At(13000),true);
        noise.Receive(E5,88,At(13003),true);
        Check(noise.Held && noise.LastHeard==88 && !noise.Released,"Display must report the physical pitch after register calibration");
        noise.Receive(E5,88,At(13501),false);
        noise.Receive(E5,88,At(13505),false);
        Check(noise.Completed==1 && !noise.Held && noise.Released,"Duplicate onset/mirrored release counted twice");

        var ongoing=Prompt();RealE5(ongoing);
        Pair(ongoing,3030,3280,E5+1);
        Pair(ongoing,3400,3800);
        Pair(ongoing,3860,4050,E5-1);
        Check(ongoing.ShouldDefer(At(4180),false),"Later notes moved the deadline fixed by the third target release");

        var stuckKey=Prompt();RealE5(stuckKey);
        stuckKey.Receive(E5,E5,At(3890),true);
        Check(stuckKey.ShouldDefer(At(15000),false),"A fourth held onset cannot keep an expired E5 prompt alive forever");

        var partial=Prompt();RealE5(partial);
        Check(!partial.ShouldDefer(At(7000),true),"One accepted optical strike must allow a fourth attempt");
        Pair(partial,8000,8425);
        Check(partial.Completed==4 && !partial.ShouldDefer(At(9674),true),"Fourth release needs its own optical grace period");
        Pair(partial,9700,10000,E5-1);
        Check(partial.ShouldDefer(At(10001),true),"An unrelated note delayed the fourth-release deadline");
        partial.Reset(77);
        Check(partial.Completed==0 && !partial.Held && partial.LastHeard<0 && !partial.Released &&
            !partial.ShouldDefer(At(18000),false),"New target restarted with stale E5 input or deadline");
        Pair(partial,18100,18432);
        Check(partial.Completed==0,"Old target remained active after reset");
        Pair(partial,19000,19432,77);
        Check(partial.Completed==1,"New target did not count its own release");
        Console.WriteLine("E5 press/release feedback, 3/4-attempt limits, grace deadlines, reset and duplicate/wrong-note cases passed.");
    }
}
