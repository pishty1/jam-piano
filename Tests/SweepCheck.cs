// Run with the Unity editor's Mono and UnityEngine.CoreModule.
using System;
using System.Collections.Generic;
using UnityEngine;

class SweepCheck
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    const float Pitch = .0235f, Depth = .146f;
    static readonly Vector3 Start = new Vector3(-.62f, .73f, .32f);
    // Front-seam location and lower corners of raised black keys on a measured-style keyboard.
    static readonly float[] Edges = { -.40f, -.25f, -.40f, -.37f, -.34f };
    static bool Black(int p) { int c = p % 12; return c == 1 || c == 3 || c == 6 || c == 8 || c == 10; }

    static Vector3 Point(float key, float depth) => Start + new Vector3(key*Pitch, 0, depth*Depth);

    static PianoCameraView Camera(float fraction, float eyeX, int whites)
    {
        var target = Point(whites*fraction,.49f);
        var origin = target + new Vector3(eyeX,.55f,-.40f);
        var forward = (target-origin).normalized;
        var right = Vector3.Cross(Vector3.up,forward).normalized;
        var up = Vector3.Cross(forward,right);
        float horizontal = whites*Pitch*.26f/Vector3.Distance(origin,target);
        return new PianoCameraView(960,720,new DateTime(1970,1,1),origin,right,up,forward,
            new Vector2(-horizontal,-.5f), new Vector2(horizontal,.5f));
    }

    static KeyNetLayout.Result Detect(PianoCameraView view, int whites, int startNote, int lowIndex, int endIndex,
        bool hideRight, bool empty, System.Random random)
    {
        var result = new KeyNetLayout.Result { Presence = .98f };
        var seams = new List<Vector2>(); var lows = new List<Vector2>(); var highs = new List<Vector2>();
        Vector2 Project(float x, float depth)
        {
            Vector2 p = view.Project(Point(x,depth));
            p.x += (float)(random.NextDouble()-.5)*.48f;
            p.y += (float)(random.NextDouble()-.5)*.48f;
            return p;
        }
        void Add(List<Vector2> dest, float x, float depth)
        {
            var p=Project(x,depth);
            if (!empty && view.Contains(p)) dest.Add(p);
        }
        var trueCorners = new[] { Project(lowIndex,0),Project(endIndex,0),Project(endIndex,1),Project(lowIndex,1) };
        bool sawLow = false, sawHigh = false;
        for(int i=0;i<4;i++)
        {
            bool high = i==1 || i==2;
            Vector2 p=trueCorners[i];
            if (empty || !view.Contains(p) || (hideRight && high)) continue;
            result.PeakCorners[i]=new Vector3(p.x,p.y,.93f);
            sawLow |= !high; sawHigh |= high;
        }
        Check(!sawLow || !sawHigh,"test must never show both physical ends in one exposure");
        int whiteIndex=0;
        for(int midi=startNote;whiteIndex<whites;midi++)
        {
            if (!Black(midi)) { if (whiteIndex>0) Add(seams,whiteIndex,0); whiteIndex++; continue; }
            int pc=midi%12;
            int shape=pc==1?0:pc==3?1:pc==6?2:pc==8?3:4;
            float left=whiteIndex+Edges[shape];
            Add(lows,left,.38f); Add(highs,left+.58f,.38f);
        }
        result.FrontGaps=seams.ToArray(); result.BlackLow=lows.ToArray(); result.BlackHigh=highs.ToArray();
        return result;
    }

    static PianoSweep.Placement Trial(int whites,int startNote,bool hideRight=false,int fakeLow=-1,int fakeHigh=-1)
    {
        var sweep=new PianoSweep(); var random=new System.Random(42);
        double t=0;
        PianoSweep.Placement fitted=null;
        int low=fakeLow<0?0:fakeLow, high=fakeHigh<0?whites:fakeHigh;
        foreach(float fraction in new[] { (low+.09f*whites)/whites,.51f,(high-.09f*whites)/whites })
            foreach(float eye in new[] { -.036f,.032f,-.032f,.036f })
            {
                var view=Camera(fraction,eye,whites);
                var fit=Detect(view,whites,startNote,low,high,hideRight,false,random);
                var current=sweep.Observe(view,fit,t+=.12);
                if (current!=null) fitted=current;
            }
        var lastView = Camera(.5f,-.03f,whites);
        var empty = Detect(lastView,whites,startNote,low,high,true,true,random);
        Check(sweep.Observe(lastView,empty,t+.15)==null,"an empty exposure reconfirmed cached geometry");
        if(fitted!=null)
        {
            Check(sweep.LookingAtMiddle(lastView,t+.15),"usable centred retry view was missed");
            Check(!sweep.LookingAtMiddle(lastView,t+21),"expired ends authorized a centre retry");
            sweep.Observe(lastView,empty,t+21);
            Check(sweep.Guidance==PianoSweep.LookLeft,"expired end votes kept the player at middle C");
        }
        return fitted;
    }

    static void Main()
    {
        int[,] boards={{15,48},{22,48},{29,36},{36,36},{45,28},{52,21}};
        for(int i=0;i<boards.GetLength(0);i++)
        {
            int whites=boards[i,0], midi=boards[i,1];
            var placement=Trial(whites,midi);
            Check(placement!=null && placement.FromSweep && placement.WhiteCount==whites &&
                placement.Lowest==midi,"failed split-view sweep for "+whites+" whites");
            var expected=new[]{Point(0,0),Point(whites,0),Point(whites,1),Point(0,1)};
            for(int j=0;j<4;j++)
                Check(Vector3.Distance(expected[j],placement.Corners[j])<.004f,"split-view reconstruction over 4 mm");
            Check(Trial(whites,midi,true)==null,"unobserved high end accepted");
        }
        Check(Trial(52,21,false,9,38)==null,"accepted a 49-key interior section of an 88-key board despite visible keys beyond the inferred ends");
        CheckWholeStereo();
        Console.WriteLine("Split-view triangulation, six independent layouts, partial-board and missing-end rejection passed.");
    }

    static void CheckWholeStereo()
    {
        var sweep = new PianoSweep();
        var physical = new[] {Point(0,0),Point(52,0),Point(52,1),Point(0,1)};
        bool validLocked = false;
        for (int i=0; i<12; i++)
        {
            bool right=(i & 1) != 0;
            var origin=Point(26,.5f)+new Vector3(right?.036f:-.036f,.65f,-.86f);
            var f=(Point(26,.5f)-origin).normalized;
            var r=Vector3.Cross(Vector3.up,f).normalized;
            var view=new PianoCameraView(1280,960,new DateTime(1970,1,1),origin,r,Vector3.Cross(f,r),f,
                new Vector2(-.84f,-.63f),new Vector2(.84f,.63f));
            bool whole = !right || i>=7;
            var corners=Array.ConvertAll(physical,view.Project);
            // A partial model can recover a plausible grid shifted by two white seams.
            // This consistent monocular error looks like a strong binocular disparity.
            if (!whole) for (int j=0; j<4; j++) corners[j].x+=33;
            var fit=new KeyNetLayout.Result { Fresh=true, Whole=whole, Presence=.98f, Confidence=.82f,
                WhiteKeys=52, LowestMidi=whole?21:-1, LowestPitchClass=9, Corners=corners };
            for (int j=0; j<4; j++)
            {
                Vector2 pixel=view.Project(physical[j]);
                fit.PeakCorners[j]=new Vector3(pixel.x,pixel.y,.72f);
            }
            var p=sweep.Observe(view,fit,.1*i);
            if (i<7) Check(p==null,"incomplete opposite-eye fit voted as a full-board observation");
            else if (p!=null) validLocked=true;
        }
        Check(validLocked,"two observed full-board views failed to register");
    }
}
