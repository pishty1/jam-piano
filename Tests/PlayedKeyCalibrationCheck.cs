using System;
using UnityEngine;

// Physical key tops and front faces are raycast into a pinhole camera; the test
// supplies separate, timestamped camera frames and independent USB MIDI events.
public static class PlayedKeyCalibrationCheck
{
    const float Pitch=.0235f, Depth=.145f;
    const int W=450,H=320;
    static readonly DateTime Epoch=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc);
    static readonly Vector3[] Board={new Vector3(-3.5f*Pitch,0,0),new Vector3(3.5f*Pitch,0,0),
        new Vector3(3.5f*Pitch,0,Depth),new Vector3(-3.5f*Pitch,0,Depth)};
    static readonly int[] Notes={60,62,64,65,67,69,71};

    static PianoCameraView View(double time,float movement,float yaw=0)
    {
        Vector3 fw=new Vector3(yaw,-.61f,.79f).normalized, right=Vector3.Cross(Vector3.up,fw).normalized;
        return new PianoCameraView(W,H,Epoch.AddSeconds(time),new Vector3(movement,.25f,-.30f),
            right,Vector3.Cross(fw,right),fw,new Vector2(-.38f,-.27f),new Vector2(.38f,.27f));
    }

    static PianoSegmenter.Result Layout(bool black)
    {
        var map=new PianoSegmenter.Result();var keys=new System.Collections.Generic.List<PianoSegmenter.Key>();
        for(int i=0;i<7;i++)
        {
            float a=i/7f,b=(i+1)/7f;
            keys.Add(new PianoSegmenter.Key{Midi=Notes[i],Polygon=new[]{new Vector2(a,0),new Vector2(b,0),new Vector2(b,1),new Vector2(a,1)}});
            if(black&&i==3)
            {
                a=(3.7f)/7;b=4.3f/7;
                keys.Add(new PianoSegmenter.Key{Midi=66,IsBlack=true,MeasuredHeight=.013f,
                    Polygon=new[]{new Vector2(a,.39f),new Vector2(b,.39f),new Vector2(b,1),new Vector2(a,1)}});
            }
        }
        map.Keys=keys.ToArray();return map;
    }

    static Color32[] Render(PianoCameraView v,float offset,float depression,bool black,bool cover,bool partial=false)
    {
        float c=(black?.5f:0)*Pitch+offset*Pitch, half=(black?.3f:.5f)*Pitch;
        var image=new Color32[W*H];
        for(int y=0;y<H;y++)for(int x=0;x<W;x++)
        {
            var ray=v.RayAt(new Vector2(x,y));float nearest=float.PositiveInfinity;
            float tone=23;bool covered=false;
            void Slab(float low,float high,float front,float height,float topColor,float sideColor)
            {
                float t=(height-ray.origin.y)/ray.direction.y;var hit=ray.GetPoint(t);
                if(t>0&&t<nearest&&hit.x>=low&&hit.x<=high&&hit.z>=front&&hit.z<=Depth)
                {nearest=t;tone=topColor;covered=cover&&hit.x>=c-half&&hit.x<=c+half&&hit.z<front+.025f;}
                t=(front-ray.origin.z)/ray.direction.z;hit=ray.GetPoint(t);
                if(t>0&&t<nearest&&hit.x>=low&&hit.x<=high&&hit.y<=height&&hit.y>height-(black&&front>0?.013f:.022f))
                {nearest=t;tone=sideColor;covered=cover&&hit.x>=c-half&&hit.x<=c+half;}
            }
            if(black)
            {
                Slab(-.13f,.13f,0,0,177,72);
                Slab(c-half,c+half,Depth*.39f,.013f-depression,35,94);
            }
            else
            {
                Slab(-.13f,c-half,0,0,177,72);Slab(c+half,.13f,0,0,177,72);
                Slab(c-half,c+half,0,-depression,177,72);
            }
            if(partial && covered) covered=Math.Abs(ray.GetPoint(nearest).x-c)<Pitch*.082f;
            byte b=(byte)tone;image[y*W+x]=covered?new Color32(197,109,85,255):new Color32(b,b,b,255);
        }
        return image;
    }

    static void Require(bool condition,string message) {if(!condition)throw new Exception(message);}
    static void Case(bool black,float offset,bool moves,bool cover=false,float translation=0,bool chord=false,bool sendMidi=true,int noteDelta=0)
    {
        int note=black?66:65;
        var c=new PianoPlayedKeyCalibration(Layout(black),Board,note);
        var va=View(0,0);var vb=View(0,translation);
        var rest=Render(va,offset,0,black,false);var down=Render(vb,offset,moves?.009f:0,black,cover);
        void Frame(double t,bool depressed)
        {
            var v=View(t,depressed?translation:0);
            c.Observe(new PianoCameraFrame(depressed?down:rest,v),false);
        }
        for(int strike=0;strike<2;strike++)
        {
            double s=strike*1.25;
            foreach(double t in new[]{0,.07,.14,.21,.28})Frame(s+t,false);
            if(sendMidi)
            {
                c.NoteOn(note+noteDelta,Epoch.AddSeconds(s+.37));
                if(chord)c.NoteOn(note+2,Epoch.AddSeconds(s+.38));
            }
            foreach(double t in new[]{.39,.46,.53,.60})Frame(s+t,true);
            if(sendMidi){c.NoteOff(note+noteDelta,Epoch.AddSeconds(s+.64));if(chord)c.NoteOff(note+2,Epoch.AddSeconds(s+.65));}
            foreach(double t in new[]{.70,.77,.84,.91,1.01,1.17})Frame(s+t,false);
            if(strike==0) Require(!c.Confirmed,"Single event confirmed motion");
        }
        bool shouldPass=moves&&!cover&&translation<.055f&&!chord&&sendMidi&&noteDelta==0&&Math.Abs(offset)<.32f;
        Require(c.Confirmed==shouldPass,$"Expected {shouldPass} for black={black}, offset={offset}, moved={moves}, cover={cover}, head={translation}, status={c.Status}");
        if(shouldPass)
        {
            Require(c.TryGetEvidence(out var e)&&e.PressCount==2&&e.TargetMidi==note,"Invalid MIDI identity");
            Require(Math.Abs(e.OffsetPitch-offset)<.085f&&Math.Abs(e.TravelMetres-.009f)<.0031f,"Wrong front offset or key travel: "+e.OffsetPitch+" / "+e.TravelMetres);
        }
        Require(c.TryGetCaptureRegion(va,out var roi)&&roi.width<W&&roi.height<H,"Missing targeted camera region");
        var crop=va.Cropped(roi);
        Vector2 local=crop.Project(Board[0]);Vector2 full=va.Project(Board[0]);
        Require((local-new Vector2(full.x-roi.x,full.y-roi.y)).magnitude<.01f,"Crop changed camera projection");
    }
    static PianoCameraFrame MovingFrame(double t,double start,float offset,float travel,bool covered,bool partial)
    {
        // Actual pinhole images are rerendered at every tracked pose, including baseline
        // and release. The camera translates several centimetres and rotates while playing.
        float movement=.024f*(float)Math.Sin(t*3.35);
        var view=View(t,movement,movement*2.25f);
        var pixels=Render(view,offset,travel,false,covered,partial);
        float phase=(float)(t-start);
        float gain=1+.18f*(float)Math.Sin(phase*4);
        float offsetY=10*(float)Math.Sin(phase*6);
        for(int i=0;i<pixels.Length;i++)
        {
            var p=pixels[i];
            // Warm low-contrast room and independently varying exposure and sensor noise.
            byte Lit(float x,int chroma)
            {
                int noise=((i*17+(int)(t*100)*11)%3)-1;
                return (byte)Mathf.Clamp(Mathf.RoundToInt((29+.35f*x)*gain+offsetY+noise+chroma),0,255);
            }
            pixels[i]=new Color32(Lit(p.r,12),Lit(p.g,4),Lit(p.b,0),255);
        }
        return new PianoCameraFrame(pixels,view);
    }

    static void MovingE5(bool moves,bool cover,bool partial)
    {
        var map=Layout(false);
        int[] notes={71,72,74,76,77,79,81};
        for(int i=0;i<notes.Length;i++)map.Keys[i].Midi=notes[i];
        var calibration=new PianoPlayedKeyCalibration(map,Board,76);
        for(int press=0;press<3 && !calibration.Confirmed;press++)
        {
            double start=press*1.55, held=press==1?.89:.43;
            void Frame(double dt,float travel)
            {
                var frame=MovingFrame(start+dt,start,.12f,moves?travel:0,cover&&travel>0,partial);
                Require(calibration.TryGetCaptureRegion(frame.View,out var crop),"E5 ROI absent");
                var patch=new Color32[crop.width*crop.height];
                for(int i=0;i<crop.height;i++)
                    Array.Copy(frame.Pixels,frame.Width*(crop.y+i)+crop.x,patch,crop.width*i,crop.width);
                calibration.Observe(new PianoCameraFrame(patch,frame.View.Cropped(crop)),false);
            }
            foreach(double dt in new[]{0,.07,.14,.21,.28})Frame(dt,0);
            calibration.NoteOn(76,Epoch.AddSeconds(start+.36));
            // The first exposure only sees a partially depressed key.
            Frame(.375,.002f);
            for(double dt=.445;dt<.36+held-.025;dt+=.067)Frame(dt,.009f);
            calibration.NoteOff(76,Epoch.AddSeconds(start+.36+held));
            foreach(double dt in new[]{.06,.13,.23,.38,.57})Frame(.36+held+dt,0);
            if(press==0 && moves && (!cover||partial))Require(calibration.HasVerifiedPress,"First E5 press lost: "+calibration.Status);
        }
        bool expect=moves&&(!cover||partial);
        Require(calibration.Confirmed==expect,"Moving E5 expected "+expect+": "+calibration.Status);
        if(expect)
        {
            calibration.TryGetEvidence(out var evidence);
            Require(Math.Abs(evidence.OffsetPitch-.12f)<.09f,"Moving E5 lateral estimate: "+evidence.OffsetPitch);
        }
        else
        {
            Require(calibration.Exhausted&&calibration.FailedAttempts==3,"Unbounded E5 retry");
            Require(!string.IsNullOrEmpty(calibration.LastFailure),"Missing E5 reason");
        }
    }

    public static void Main()
    {
        Case(false,.12f,true);Case(false,0,true);Case(true,-.11f,true);
        Case(false,0,false);Case(false,.07f,true,true);Case(false,0,true,false,.035f);Case(false,0,true,false,.084f);
        Case(false,0,true,false,0,true);Case(false,0,true,false,0,false,false);
        Case(false,.9f,true);Case(true,0,true,false,0,false,true,12);
        MovingE5(true,false,false);MovingE5(true,true,true);
        MovingE5(false,false,false);MovingE5(false,true,true);MovingE5(true,true,false);
        Console.WriteLine("Passed white and black key motion, onset travel, moving-camera E5 with warm changing light, narrow fingertip occlusion, camera-only and hand-only negatives, bounded failures, MIDI identity, and calibrated crops.");
    }
}
