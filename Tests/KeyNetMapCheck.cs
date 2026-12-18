// Verify that a fitted, elevated black top and its two white notches share the same footprint.
using System;
using System.Collections.Generic;
using UnityEngine;

class KeyNetMapCheck
{
    static void Check(bool test, string label) { if (!test) throw new Exception(label); }
    static void Near(Vector2 got, Vector2 expected, string label)
    { Check(Vector2.Distance(got,expected)<.0008f, label+" "+got.x+","+got.y); }

    static void Main()
    {
        Vector3 origin = new Vector3(-.14f,.7f,.12f), across = Vector3.right*.19f, back=Vector3.forward*.15f;
        var placement = new PianoSweep.Placement { Corners = new[]{origin,origin+across,origin+across+back,origin+back},
            Lowest=60, WhiteCount=8 };
        Vector3 lens = new Vector3(.02f,1.20f,-.24f);
        Vector3 forward = (origin+.55f*across+.45f*back-lens).normalized;
        Vector3 right = Vector3.Cross(Vector3.up,forward).normalized;
        Vector3 up = Vector3.Cross(forward,right);
        var view = new PianoCameraView(720,540,DateTime.UtcNow,lens,right,up,forward,new Vector2(-.8f,-.6f),new Vector2(.8f,.6f));
        var frame = new PianoCameraFrame(null,view);
        Vector2 Pixel(float x,float y,float h=0) => view.Project(origin+x*across+y*back+h*Vector3.up);
        var keys = PianoSegmenter.Layout(8,60).Keys;
        var detection = new KeyNetLayout.Result { Presence=1, Confidence=.83f, Fresh=true, WhiteKeys=8, LowestPitchClass=0,
            HasBlackLift=true, BlackDepth=.59f, Keys=new KeyNetLayout.Key[keys.Length] };
        var low=new Vector2(.091f,.409f); var high=new Vector2(.16f,.427f);
        const float backLo=.096f,backHi=.164f;
        float Seam(int i) => i==1?.132f:i/8f;
        int white=0;
        for(int i=0;i<keys.Length;i++) {
            var k=keys[i];
            var outline=new List<Vector2>();
            if(k.IsBlack) {
                if(i==1) outline.AddRange(new[]{Pixel(backLo,1,.013f),Pixel(backHi,1,.013f),
                    Pixel(high.x,high.y,.013f),Pixel(low.x,low.y,.013f)});
            } else {
                float l=Seam(white),r=Seam(white+1);
                bool left=i>0 && keys[i-1].IsBlack, rightBlack=i+1<keys.Length && keys[i+1].IsBlack;
                float lInset=left?.03f:0,rInset=rightBlack?.03f:0;
                outline.Add(Pixel(l+lInset,1)); outline.Add(Pixel(r-rInset,1));
                if(rightBlack) { outline.Add(Pixel(r-rInset,.41f)); outline.Add(Pixel(r,.41f)); }
                outline.Add(Pixel(r,0)); outline.Add(Pixel(l,0));
                if(left) { outline.Add(Pixel(l,.41f)); outline.Add(Pixel(l+lInset,.41f)); }
                white++;
            }
            detection.Keys[i]=new KeyNetLayout.Key { Semitone=k.Midi-60, Black=k.IsBlack, Outline=outline.ToArray() };
        }
        var map=KeyNetKeyMap.Build(placement,frame,detection);
        Near(map.Keys[1].Polygon[0],low,"Back-project low black tip");
        Near(map.Keys[1].Polygon[1],high,"Back-project high black tip");
        Near(map.Keys[1].Polygon[2],new Vector2(backHi,1),"Preserve tapered back");
        Near(map.Keys[0].Polygon[1],new Vector2(.132f,0),"Front seam from white outline");
        Near(map.Keys[0].Polygon[3],low,"Left notch matches black");
        var next=map.Keys[2].Polygon;
        Near(next[next.Length-2],high,"Right notch matches black");
        Near(map.Keys[0].Polygon[2],next[next.Length-1],"Neighbouring tips share front-edge cut");
        Check(!map.Keys[1].Observed,"Fitted key alone is not reported directly observed");
        detection.HasBlackLift=false;
        detection.Keys[1].Outline=new[]{Pixel(backLo,1),Pixel(backHi,1),Pixel(high.x,high.y),Pixel(low.x,low.y)};
        Near(KeyNetKeyMap.Build(placement,frame,detection).Keys[1].Polygon[0],low,"No model lift uses base plane");
        Array.Reverse(detection.Keys[1].Outline);
        var rejected = KeyNetKeyMap.Build(placement,frame,detection).Keys[1].Polygon;
        Check(rejected[0].x < .132f && rejected[1].x > .132f && rejected[0].y < .8f,
            "Inverted candidate keeps a plausible shape on its own seam");
        var sweep=new KeyNetLayout.Result { Presence=.96f,FrontGaps=new[]{Pixel(.134f,.01f)},
            BlackLow=new[]{Pixel(.09f,.40f)},BlackHigh=new[]{Pixel(.155f,.40f)} };
        map=KeyNetKeyMap.Build(placement,frame,sweep);
        Near(map.Keys[0].Polygon[1],new Vector2(.134f,0),"Sweep gap");
        Near(map.Keys[1].Polygon[0],new Vector2(.09f,.40f),"Sweep black side");
        Check(map.FoundWhiteSeams==1&&map.FoundBlackKeys==1&&map.Keys[1].Observed,"Partial direct evidence");
        Console.WriteLine("KeyNet world key map checks passed.");
    }
}
