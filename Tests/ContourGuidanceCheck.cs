using System;
using UnityEngine;

// Exercise the coverage state machine with independently confirmed current-map contour measurements.
class ContourGuidanceCheck
{
    const int Whites=24;
    static readonly Vector3 Origin=new Vector3(-.282f,.7f,.1f), Across=new Vector3(.564f,0,0), Depth=new Vector3(0,0,.15f);
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}

    static PianoScanCoverage MeasuredBoard(float shift=0,bool allMeasured=true)
    {
        var frame=new KeyNetKeyMap.Board{Origin=Origin+Vector3.forward*shift,Across=Across,Depth=Depth,Normal=Vector3.up};
        var black=new int[Whites+1];for(int s=0;s<=Whites;s++)black[s]=-1;
        var c=new PianoScanCoverage(frame,black,4);
        for(int s=1;allMeasured && s<Whites;s++)
        {
            c.Measured(PianoScanCoverage.Landmark.FrontGap,s,1,0);
            c.Measured(PianoScanCoverage.Landmark.RearGap,s,1,0);
        }
        return c;
    }

    static PianoCameraView View(int band,double seconds,float side=0)
    {
        var center=Origin+Across*((band+.5f)/4)+Depth*.5f;
        var at=center+new Vector3(side,.44f,-.37f);
        var forward=(center-at).normalized;var right=Vector3.Cross(Vector3.up,forward).normalized;
        return new PianoCameraView(1280,960,new DateTime(2026,1,1).AddSeconds(seconds),at,right,
            Vector3.Cross(forward,right),forward,new Vector2(-.42f,-.32f),new Vector2(.42f,.32f));
    }

    static void Report(PianoScanCoverage c,int band,float pitch,float px,int views=2,int edges=3)
    {
        c.GetContourBand(band,out int a,out int b);
        c.ReportContourResidual(a,b,pitch,px,views,edges);
    }

    static void Main()
    {
        var c=MeasuredBoard();
        double t=0;
        Check(c.ContourBandCount==4,"fixture has four physical bands");
        Report(c,2,.30f,12,1); Report(c,1,.21f,8,3,1);
        Report(c,0,.18f,1.8f); Report(c,3,.04f,7);
        var hint=c.Select(View(1,t),true);
        Check(hint.Advice==PianoScanCoverage.Action.Complete && hint.ResidualRegions==0,
            "One pose, one edge, image noise or a small local fraction cannot reopen guidance");
        Report(c,1,.16f,5);Report(c,2,.22f,9);
        hint=c.Select(View(2,t+=.1),true);
        Check(hint.HasTarget && hint.CheckingAlignment && hint.FirstWhite==12 && hint.LastWhite==17 &&
            hint.ResidualRegions==2 && hint.WorstFirstWhite==12 && hint.WorstLastWhite==17 && hint.WorstResidualPixels==9,
            "Worst confirmed region takes precedence even on a fully measured board");
        c.ReportContourResidual(12,14,.01f,.4f,3,3);
        Report(c,2,.02f,1,1);Report(c,2,.02f,1,3,1);
        Check(c.Select(View(2,t+=.1),true).ResidualRegions==2,"Unrelated partial ranges and single-view fixes cannot clear a mismatch");
        for(int i=0;i<30;i++)c.Select(View(2,t+=.25f),false);
        hint=c.Select(View(2,t+=.25f),true);
        Check(hint.CheckingAlignment && hint.FirstWhite==12,"Time practising spent an alignment revisit");
        for(int i=0;i<60;i++)
        {
            var off=View(2,t+=.3); var away=new PianoCameraView(off.Width,off.Height,off.Timestamp,off.Origin,
                Vector3.left,Vector3.up,-off.Forward,new Vector2(-.42f,-.32f),new Vector2(.42f,.32f));
            hint=c.Select(away,true);
            Check(hint.HasTarget && hint.CheckingAlignment && hint.FirstWhite==12,"Offscreen time spent a contour revisit");
        }
        var same=View(2,t+=18);
        for(int i=0;i<100;i++)hint=c.Select(same,true);
        Check(hint.HasTarget && hint.FirstWhite==12,"Camera sleep or polling the same exposure spent an attempt");
        int visits=0,previous=-1;
        for(int i=0;i<80 && hint.HasTarget;i++)
        {
            int band=hint.FirstWhite/6;if(band!=previous){visits++;previous=band;}
            hint=c.Select(View(band,t+=.30f, i%2==0?-.032f:.032f),true);
        }
        Check(visits==2 && !hint.HasTarget && hint.Advice==PianoScanCoverage.Action.UnresolvedAlignment && hint.ResidualRegions==2,
            "Stereo and unchanged errors should release each region after one short visit");
        var rebuilt=MeasuredBoard(.002f);rebuilt.ContinuePass(c);c=rebuilt;
        hint=c.Select(View(2,t+=.1),true);
        Check(!hint.HasTarget && hint.Advice==PianoScanCoverage.Action.UnresolvedAlignment && hint.WorstFirstWhite==12,
            "A tiny registration change cannot clear a confirmed mismatch or buy more attempts");
        for(int i=0;i<30;i++){Report(c,2,.34f,14);hint=c.Select(View(2,t+=.3f),true);}
        Check(!hint.HasTarget && hint.ResidualRegions==2,"Repeated fresh confirmations restarted the closed pass");
        Report(c,2,.054f,2.1f);Report(c,1,.08f,1.3f);
        hint=c.Select(View(2,t+=.1),true);
        Check(!hint.HasTarget && hint.ResidualRegions==0 && hint.Advice==PianoScanCoverage.Action.Complete,
            "Two-view corrected geometry should clear the terminal residual without re-prompting");
        var improving=MeasuredBoard();Report(improving,1,.26f,10);
        hint=improving.Select(View(1,0),true);
        for(int i=1;i<=8;i++)
        {
            if(i==5)Report(improving,1,.19f,7);
            hint=improving.Select(View(1,.30*i,i<4?0:.17f),true);
        }
        Check(hint.HasTarget && hint.CheckingAlignment,"A productive broad-baseline visit may warrant one follow-up");
        for(int i=9;i<38;i++)hint=improving.Select(View(1,.30*i,i%2==0?0:.17f),true);
        Check(!hint.HasTarget && hint.Advice==PianoScanCoverage.Action.UnresolvedAlignment,"Improvement cannot start an endless revisit");
        var many=MeasuredBoard();
        for(int b=0;b<4;b++)Report(many,b,.18f+b*.02f,6+b);
        hint=many.Select(View(3,0),true);var chosen=new bool[4];
        for(int i=1;i<100 && hint.HasTarget;i++){
            int b=hint.FirstWhite/6;chosen[b]=true;hint=many.Select(View(b,.35*i),true);
        }
        Check(Array.FindAll(chosen,v=>v).Length==3 && !hint.HasTarget && hint.ResidualRegions==4,"Three visits maximum over the calibration pass");
        var unseen=MeasuredBoard(0,false);
        Report(unseen,0,.22f,7);
        for(int i=0;i<28;i++)hint=unseen.Select(View(0,i*.3),true);
        Check(hint.Advice==PianoScanCoverage.Action.UnresolvedAlignment && !hint.HasTarget,"stationary review should stop");
        Report(unseen,0,.04f,1);
        hint=unseen.Select(View(2,10),true);
        Check(hint.HasTarget && !hint.CheckingAlignment && hint.ResidualRegions==0 && hint.CoveredWhites==0,
            "A cleared independent defect cannot end ordinary guidance for unvisited regions");
        Console.WriteLine("Contour review checks passed: two-pose/two-edge and dual-unit gates, resolution hysteresis, precise region, bounded productive visits, passive resolution and placement continuity.");
    }
}
