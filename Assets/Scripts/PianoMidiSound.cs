using System;
using UnityEngine;

// A shared struck-string sample per octave, transposed by each active voice.
internal sealed class PianoMidiSound
{
    private sealed class Voice
    {
        internal AudioSource Source;
        internal int Note;
        internal bool Releasing, KeyUp;
        internal int Order;
    }

    private readonly GameObject host;
    private readonly Voice[] voices=new Voice[24];
    private readonly AudioClip[] octaves=new AudioClip[11];
    private int serial;
    private bool pedalDown;
    internal PianoMidiSound(GameObject host) { this.host=host; }

    internal void Press(int note,int velocity)
    {
        Voice voice=null;
        foreach (var v in voices)
        {
            if (v!=null && v.Note==note && v.Source.isPlaying) { voice=v; break; }
        }
        if (voice==null)
        {
            for (int i=0;i<voices.Length;i++)
            {
                if (voices[i]==null)
                {
                    var source=host.AddComponent<AudioSource>();
                    source.playOnAwake=false;
                    voices[i]=new Voice { Source=source };
                }
                var candidate=voices[i];
                if (!candidate.Source.isPlaying) { voice=candidate; break; }
                if (voice==null || candidate.Order<voice.Order) voice=candidate;
            }
        }
        int octave=note/12;
        int root=octave*12+5;
        if (octaves[octave]==null) octaves[octave]=Sample(root);
        var output=voice.Source;
        output.Stop();
        output.clip=octaves[octave];
        output.pitch=(float)Math.Pow(2,(note-root)/12.0);
        output.volume=.46f*(float)Math.Pow(Math.Min(127,velocity)/127.0,.8);
        voice.Note=note;
        voice.Releasing=false;
        voice.KeyUp=false;
        voice.Order=++serial;
        output.Play();
    }

    internal void Lift(int note)
    {
        foreach (var v in voices)
            if (v!=null && v.Note==note) { v.KeyUp=true; v.Releasing=!pedalDown; }
    }

    internal void Sustain(bool down)
    {
        pedalDown=down;
        if (!down) foreach (var v in voices) if (v!=null && v.KeyUp) v.Releasing=true;
    }

    internal void Tick(float elapsed)
    {
        float decay=(float)Math.Exp(-elapsed/.042);
        foreach (var v in voices)
        {
            if (v==null || !v.Releasing || !v.Source.isPlaying) continue;
            v.Source.volume*=decay;
            if (v.Source.volume<.003f) v.Source.Stop();
        }
    }

    internal void Silence()
    {
        pedalDown=false;
        foreach (var v in voices) if (v!=null) v.Source.Stop();
    }

    internal void Dispose()
    {
        Silence();
        foreach (var clip in octaves) if (clip!=null) UnityEngine.Object.Destroy(clip);
    }

    private static AudioClip Sample(int root)
    {
        var data=PianoStringSample.Create(root);
        var clip=AudioClip.Create("MIDI piano "+root,data.Length,1,PianoStringSample.Rate,false);
        clip.SetData(data,0);
        return clip;
    }
}
