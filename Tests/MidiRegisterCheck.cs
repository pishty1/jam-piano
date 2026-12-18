// The same clock drives optical frames (72 Hz) and asynchronously delivered MIDI.
// A standalone Unity Mono build can define JAM_REGISTER_TEST and compile this file
// alongside PianoMidiRegister.cs with UnityEngine.CoreModule and netstandard references.
using System;

class MidiRegisterCheck
{
    const float Frame = 1f/72f;
    static void Check(bool pass,string message) { if (!pass) throw new Exception(message); }

    static void Strike(PianoMidiRegister reg, int finger, int key, float opticalTime, bool loseTracking)
    {
        reg.Sample(finger,key,.027f,opticalTime-2*Frame);
        reg.Sample(finger,key,.019f,opticalTime-Frame);
        reg.Sample(finger,key,.009f,opticalTime);
        if (loseTracking) reg.Sample(finger,-1,0,opticalTime+Frame);
    }

    static void Play(PianoMidiRegister reg,int touched,int note,float t,float lag,Func<int,bool> apply)
    {
        float strike=t+lag;
        bool sent=false;
        float[] heights={.027f,.019f,.009f,0};
        for(int i=0;i<heights.Length;i++)
        {
            float sampleTime=strike+(i-2)*Frame;
            if(!sent && t<=sampleTime) { reg.NoteOn(note,t); sent=true; }
            reg.Sample(0,i==3?-1:touched,heights[i],sampleTime);
        }
        if(!sent) reg.NoteOn(note,t);
        reg.Resolve(t+.06f,apply);
        reg.Resolve(t+.10f,apply);
    }

    static void Main()
    {
        int calls=0,shift=99;
        Func<int,bool> Apply=value=>{calls++; shift=value; return true;};
        var reg=new PianoMidiRegister();
        Play(reg,60,72,1.0f,-.035f,Apply);
        Check(calls==0,"First strike cannot lock the octave");
        Play(reg,64,76,1.42f,.046f,Apply);
        Check(reg.Confirmed && shift==12 && calls==1,"Two distinct pitches, positive octave, lost tracking after strike");

        calls=0; reg=new PianoMidiRegister();
        Play(reg,62,62,2.0f,-.086f,Apply);
        Play(reg,62,62,2.31f,.04f,Apply);
        Check(!reg.Confirmed && calls==0,"Repeated key has only one pitch identity");
        Play(reg,67,67,2.72f,-.024f,Apply);
        Check(reg.Confirmed && calls==1 && shift==0,"Confirm standard octave");

        calls=0; reg=new PianoMidiRegister();
        reg.NoteOn(72,3f); reg.Resolve(3.103f,Apply);
        reg.NoteOn(76,3.4f); reg.Resolve(3.503f,Apply);
        Check(calls==0 && !reg.Confirmed,"No visible downstrokes");
        Strike(reg,0,60,3.6f,true);
        reg.NoteOn(72,3.82f); reg.Resolve(3.92f,Apply);
        Play(reg,64,76,4.1f,.02f,Apply);
        Check(calls==0,"Old touchdown cannot supply the missing first vote");

        calls=0; reg=new PianoMidiRegister();
        Strike(reg,0,60,5f,true); Strike(reg,1,64,5.012f,true);
        reg.NoteOn(72,5.02f); reg.NoteOn(76,5.038f); reg.Resolve(5.13f,Apply);
        reg.NoteOn(72,5.14f); reg.Resolve(5.24f,Apply);
        Play(reg,67,79,5.5f,.02f,Apply);
        Check(calls==0 && !reg.Confirmed,"Chord and its old touches cast no votes");
        Play(reg,65,77,5.9f,-.023f,Apply);
        Check(reg.Confirmed && shift==12,"Later isolated notes recover");

        calls=0; reg=new PianoMidiRegister();
        Strike(reg,0,48,6f,true); Strike(reg,1,60,6.018f,true);
        reg.NoteOn(72,6.025f); reg.Resolve(6.13f,Apply);
        Play(reg,64,76,6.4f,-.02f,Apply);
        Check(calls==0,"Two simultaneous candidate octaves are ambiguous");
        Play(reg,65,77,6.82f,.041f,Apply);
        Check(calls==1 && reg.Confirmed,"Independent notes after ambiguity");
        Console.WriteLine("MIDI register timing checks passed.");
    }
}

#if JAM_REGISTER_TEST
// Only the public frame adapter needs these two Unity scene types. Timed note
// events and fingertip samples go through the production resolver in this test.
public class QuestPianoRig
{
    public bool TryGetFingertip(int i,out UnityEngine.Vector3 point) => throw new NotSupportedException();
}
public class PianoOverlay
{
    public bool FingerKey(UnityEngine.Vector3 p,out int key,out float height) => throw new NotSupportedException();
    public bool TryShiftRegister(int shift) => throw new NotSupportedException();
}
#endif
