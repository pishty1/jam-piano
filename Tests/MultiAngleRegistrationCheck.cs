// Deliberately plant width, depth, tilt, yaw and translation errors in a locked
// keyboard. Use raw image coordinates from partial, overlapping camera views.
using System;
using System.Collections.Generic;
using UnityEngine;

static class MultiAngleRegistrationCheck
{
    const int Count=36;
    static readonly Vector3 Center=new Vector3(.10f,.76f,.34f);
    static readonly Vector3 Across=new Vector3(1,.014f,.012f).normalized*.828f;
    static readonly Vector3 Depth=Vector3.ProjectOnPlane(new Vector3(0,.018f,1),Across.normalized).normalized*.158f;
    static Vector3 At(float u,float v)=>Center+Across*(u-.5f)+Depth*(v-.5f);
    static readonly Vector3[] Actual={At(0,0),At(1,0),At(1,1),At(0,1)};
    static PianoSweep.Placement Seed()
    {
        Vector3 c=Center+new Vector3(.0014f,.0045f,.003f),a=Vector3.right*.420f,d=Vector3.forward*.075f;
        return new PianoSweep.Placement{Lowest=36,WhiteCount=Count,Corners=new[]{c-a-d,c+a-d,c+a+d,c-a+d}};
    }
    static PianoCameraView Eye(float x,int n,bool validation=false)
    {
        Vector3 p=Center+new Vector3(x,validation?.87f:.62f,validation?-.22f:-.46f);
        Vector3 f=(Center-p).normalized,r=Vector3.Cross(Vector3.up,f).normalized;
        return new PianoCameraView(1280,960,new DateTime(2026,3,1).AddSeconds(n),p,r,Vector3.Cross(f,r),f,
            new Vector2(-1.08f,-.78f),new Vector2(1.08f,.78f));
    }
    static KeyNetLayout.Result Detect(PianoCameraView view,int first,int last,bool shiftedEnds=false)
    {
        var f=new List<Vector2>();var b=new List<Vector2>();var low=new List<Vector2>();var high=new List<Vector2>();
        for(int s=first;s<=last;s++)
        {
            float u=s/(float)Count;
            var noise=new Vector2(.11f*Mathf.Sin(1.73f*s+view.Origin.x*13),.13f*Mathf.Cos(2.19f*s+view.Origin.x*17));
            f.Add(view.Project(At(u,0))+noise);
            if(s%7==0||s%7==3)b.Add(view.Project(At(u,1))-noise);
            else{low.Add(view.Project(At(u-.28f/Count,.40f)));high.Add(view.Project(At(u+.28f/Count,.40f)));}
        }
        var corners=new Vector3[4];
        for(int i=0;i<4;i++)
        {
            if((i==0||i==3)?first>1:last<Count-1)continue;
            Vector2 p=view.Project(Actual[i]+(shiftedEnds?Across/Count:Vector3.zero));
            corners[i]=new Vector3(p.x,p.y,.97f);
        }
        return new KeyNetLayout.Result{Presence=.99f,FrontGaps=f.ToArray(),BackGaps=b.ToArray(),
            PeakCorners=corners,BlackLow=low.ToArray(),BlackHigh=high.ToArray()};
    }
    static float Rms(PianoSweep.Placement p)
    {
        float sum=0;
        for(int i=0;i<4;i++)sum+=(p.Corners[i]-Actual[i]).sqrMagnitude;
        return Mathf.Sqrt(sum/4);
    }
    static float Pixels(PianoSweep.Placement p,PianoCameraView camera)
    {
        float sum=0;int n=0;
        for(int s=1;s<Count;s+=2)for(int row=0;row<2;row++)
        {
            Vector3 a=p.Corners[0]+(p.Corners[1]-p.Corners[0])*s/Count+(p.Corners[3]-p.Corners[0])*row;
            sum+=Vector2.Distance(camera.Project(a),camera.Project(At(s/(float)Count,row)));n++;
        }
        return sum/n;
    }
    static void Check(bool b,string msg){if(!b)throw new Exception(msg);}
    static void Main()
    {
        var seed=Seed();var fit=new PianoSurfaceRegistration(seed);
        var stationary=new PianoSurfaceRegistration(seed);var wrongEnd=new PianoSurfaceRegistration(seed);
        var narrow=new PianoSurfaceRegistration(seed);int moves=0;
        for(int i=0;i<24;i++)
        {
            var eye=Eye(-.58f+i*.052f,i);
            int first=i%3==0?1:i%3==1?12:4;
            int last=i%3==0?24:i%3==1?Count-1:32;
            var before=fit.Placement;var frame=Detect(eye,first,last);
            if(fit.Observe(eye,frame,out var moved))
            {
                moves++;
                for(int j=0;j<4;j++)Check((moved.Corners[j]-before.Corners[j]).magnitude<=.00251f,"jumped a corner");
            }
            var close=Eye(i%2==0?-.032f:.032f,i);
            Check(!stationary.Observe(close,Detect(close,1,Count-1),out _),"stationary stereo changed the board");
            Check(!narrow.Observe(eye,Detect(eye,13,18),out _),"narrow repeated crop changed scale or tilt");
            Check(!wrongEnd.Observe(eye,Detect(eye,1,Count-1,true),out _),"both physical ends shifted a key");
        }
        var p=fit.Placement;var heldout=Eye(.02f,99,true);
        float beforeRms=Rms(seed),afterRms=Rms(p),beforePixels=Pixels(seed,heldout),afterPixels=Pixels(p,heldout);
        Console.WriteLine($"Planted tilted/scale board: {1000*beforeRms:F2} -> {1000*afterRms:F2} mm corner RMS, held-out {beforePixels:F2} -> {afterPixels:F2} px, {moves} bounded changes from {fit.TrainingViews} camera positions.");
        Check(moves>1&&fit.FitReady&&fit.TrainingViews>=3&&fit.FitVersion==moves,"multi-view evidence did not converge");
        Check(afterRms<.0028f && afterRms<.45f*beforeRms && afterPixels<.55f*beforePixels,"whole-board pose did not recover");
        Check(Mathf.Abs((p.Corners[1]-p.Corners[0]).magnitude-Across.magnitude)<.003f,"pitch scale remained wrong");
        Check(Mathf.Abs((p.Corners[3]-p.Corners[0]).magnitude-Depth.magnitude)<.003f,"key depth remained wrong");
        Check((p.Corners[1].y-p.Corners[0].y)>.006f,"lateral tilt remained wrong");
        Check(fit.IsFreshAngle(heldout)&&!fit.IsFreshAngle(Eye(-.06f,34)),"training/held-out support mixed");
        Check(!stationary.FitReady&&!wrongEnd.FitReady&&!narrow.FitReady,"unverified data declared calibrated");

        var continued=new PianoSurfaceRegistration(seed);
        PianoCameraView heldPose=default;KeyNetLayout.Result repeat=null;
        for(int i=0;i<8&&continued.FitVersion==0;i++)
        {
            heldPose=Eye(-.32f+.12f*i,50+i);repeat=Detect(heldPose,1,Count-1);
            continued.Observe(heldPose,repeat,out _);
        }
        Check(continued.FitVersion>0&&!continued.FitReady,"no bounded independently established target");
        int contributing=continued.TrainingViews;
        for(int i=0;i<12;i++)continued.Observe(heldPose,repeat,out _);
        Check(continued.FitReady && continued.TrainingViews==contributing && Rms(continued.Placement)<.0028f,
            "an established fit waited indefinitely for another training angle");

        var partial=new PianoSurfaceRegistration(seed);
        var frontOnly=new PianoSurfaceRegistration(seed);
        var unknown=new PianoSurfaceRegistration(seed);
        for(int i=0;i<18;i++)
        {
            var eye=Eye(-.38f+(i%5)*.18f,80+i);
            var single=Detect(eye,1,Count-1);
            if(i<5)
            {
                single.BackGaps=null;
                single.PeakCorners=Array.Empty<Vector3>();
            }
            else
            {
                single.FrontGaps=null;
                single.PeakCorners=Array.Empty<Vector3>();
            }
            partial.Observe(eye,single,out _);
            var lip=Detect(eye,1,Count-1);
            lip.BackGaps=null;lip.PeakCorners=Array.Empty<Vector3>();
            Check(!frontOnly.Observe(eye,lip,out _),"one observed rail established a whole-board fit");
            if(i<5){single.BlackLow=null;single.BlackHigh=null;}
            Check(!unknown.Observe(eye,single,out _),"unnumbered fronts were combined with genuine rear marks");
        }
        Check(partial.FitReady&&partial.TrainingViews>=3&&Rms(partial.Placement)<.0028f,
            "separate numbered observations of both rails did not combine into a fit");
        Check(!frontOnly.FitReady&&!unknown.FitReady,"missing scale/numbering support declared calibrated");
        Console.WriteLine($"Complementary single-rail exposures reached {Rms(partial.Placement)*1000:F2} mm corner RMS.");

        var retained=new PianoSurfaceRegistration(seed);
        for(int i=0;i<3;i++)
        {
            var eye=Eye(-.45f+i*.35f,i);
            var front=Detect(eye,1,Count-1);
            front.BackGaps=null;front.PeakCorners=null;
            retained.Observe(eye,front,out _);
        }
        for(int i=0;i<22;i++)
        {
            var eye=Eye(-.53f+i*.05f,4+i);
            var small=Detect(eye,1,9);
            small.FrontGaps=null;
            small.PeakCorners[0]=Vector3.zero; // Only the physical rear-left end is visible.
            Check(!retained.Observe(eye,small,out _),"only one corner of the rear rail constrained scale");
        }
        for(int i=0;i<16;i++)
        {
            var eye=Eye(-.33f+(i%4)*.2f,29+i);
            var rear=Detect(eye,1,Count-1);
            rear.FrontGaps=null;rear.PeakCorners=null;
            retained.Observe(eye,rear,out _);
        }
        Check(retained.FitReady&&Rms(retained.Placement)<.0028f,
            "redundant partial views evicted the only other-rail baselines");
    }
}
