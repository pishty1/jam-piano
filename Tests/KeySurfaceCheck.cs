using System;
using UnityEngine;

class KeySurfaceCheck
{
    static void Check(bool ok,string message) { if (!ok) throw new Exception(message); }

    static float TopAt(PianoKeySurface surface, Vector3 from)
    {
        float closest = 2;
        return surface.TryHit(new Ray(from, Vector3.down), ref closest) ? from.y-closest : float.NaN;
    }

    static void CheckRear(PianoKeySurface surface, float rear, float height)
    {
        var center = surface.RearLanding;
        float w = surface.RearLandingHalfWidth, d = Mathf.Min(.0055f,w*.70f);
        Check(w>.001f && center.z<rear && rear-center.z<=.0091f,"Landing too narrow or far from casing");
        for (int i=-1;i<=1;i++)
        for (int j=-1;j<=1;j++)
        {
            var probe = center + new Vector3(i*w,.05f,j*d);
            Check(probe.z<rear+.00001f && Mathf.Abs(TopAt(surface,probe)-height)<.00005f,"Bar footprint missed its exposed keytop");
        }
    }

    static void Main()
    {
        var map = PianoSegmenter.Layout(52,21);
        var surfaces = new PianoKeySurface[map.Keys.Length];
        const float width=1.222f, depth=.146f;
        for (int i=0; i<surfaces.Length; i++)
        {
            surfaces[i]=PianoKeySurface.Build(map.Keys[i],width,depth,0);
            Check(surfaces[i]!=null,"missing geometry for MIDI "+map.Keys[i].Midi);
            CheckRear(surfaces[i],map.Keys[i].IsBlack ? depth-.00055f : depth,
                map.Keys[i].IsBlack ? PianoKeySurface.NominalBlackHeight : 0);
            Check(surfaces[i].RearLanding.z>surfaces[i].LabelPosition.z,"Bar landed on front label");
            Check(surfaces[i].SolidIndices < surfaces[i].Indices.Count,"contour missing");
        }
        int black = Array.FindIndex(map.Keys,k => k.IsBlack);
        var key = map.Keys[black];
        var cap = surfaces[black].Vertices;
        float fullWidth=(key.Polygon[1].x-key.Polygon[0].x)*width;
        Check(Mathf.Abs(cap[2].x-cap[3].x-(fullWidth-.0011f))<.00002f,"rear cap width");
        Check(Mathf.Abs(cap[1].x-cap[0].x-(fullWidth-.0023f))<.00002f,"tapered front width");
        float gapX=key.Polygon[0].x*width-.0003f;
        Check(float.IsNaN(TopAt(surfaces[black-1],new Vector3(gapX,.06f,.13f))) &&
              float.IsNaN(TopAt(surfaces[black],new Vector3(gapX,.06f,.13f))),"clearance picked as a key");
        float x=key.Center.x*width, nose=key.Polygon[0].y*depth;
        Check(Math.Abs(TopAt(surfaces[black],new Vector3(x,.06f,.13f))-.013f)<.00001f,"nominal raised top");
        Check(float.IsNaN(TopAt(surfaces[black-1],new Vector3(x-.001f,.06f,.13f))),"notch covered by a white top");
        Check(float.IsNaN(TopAt(surfaces[black+1],new Vector3(x+.001f,.06f,.13f))),"adjacent white fills black");
        key.MeasuredHeight=.017f;
        key.FrontBase=new[]{key.Polygon[0]-Vector2.up*(.009f/depth),key.Polygon[1]-Vector2.up*(.009f/depth)};
        var measured=PianoKeySurface.Build(key,width,depth,0);
        Check(Math.Abs(TopAt(measured,new Vector3(x,.06f,.13f))-.017f)<.00001f,"measured black height");
        float slope=TopAt(measured,new Vector3(x,.06f,nose-.0045f));
        Check(slope>.007f && slope<.010f,"measured nose ramp");
        float closest=2;
        Check(measured.TryHit(new Ray(new Vector3(x,.006f,-.01f),Vector3.forward),ref closest),"nose hit");
        Check(closest>.005f && closest < nose+.015f,"nose distance");
        // An observed white front edge can slope in depth by more than half a key width.
        var skewed = new PianoSegmenter.Key { Polygon = new[] {new Vector2(.1135f,.0876f),
            new Vector2(.1286f,0),new Vector2(.1286f,.38f),new Vector2(.1241f,.38f),
            new Vector2(.1241f,1),new Vector2(.1138f,1),new Vector2(.1138f,.38f),new Vector2(.1134f,.38f)} };
        var sketched = PianoKeySurface.Build(skewed,width,depth,0);
        for (int i=-1; i<=1; i++)
        for (int j=-1; j<=1; j++)
        {
            Vector3 from = sketched.LabelPosition + new Vector3(i*sketched.LabelWidth*.5f,.08f,j*.0035f);
            Check(!float.IsNaN(TopAt(sketched,from)),"whole note label lies within observed white top");
        }
        // The rear fit cuts only the exposed stem. Its slope and board skew
        // move the landing laterally as well as in depth.
        var oldLabel = sketched.LabelPosition;
        skewed.Polygon[4].y=.89f;
        skewed.Polygon[5].y=.91f;
        const float boardSkew=.017f;
        var trimmed = PianoKeySurface.Build(skewed,width,depth,boardSkew);
        CheckRear(trimmed,.89f*depth,0);
        float left=skewed.Polygon[5].x*width+trimmed.RearLanding.z/depth*boardSkew;
        float right=skewed.Polygon[4].x*width+trimmed.RearLanding.z/depth*boardSkew;
        Check(Mathf.Abs(trimmed.RearLanding.x-(left+right)*.5f)<.00005f,"Landing missed skewed rear stem");
        Check(trimmed.RearLanding.z<sketched.RearLanding.z-.014f && trimmed.LabelPosition.z<oldLabel.z+.003f,"Rear correction missed the landing or moved the label to the back");
        CheckRear(measured,depth-.00055f,.017f);
        key.Polygon=new[]{Vector2.zero,Vector2.zero,Vector2.zero,Vector2.zero};
        Check(PianoKeySurface.Build(key,width,depth,0)==null,"invalid shape accepted");
        Console.WriteLine("All 88 rear landing footprints, trimmed and skewed stems, measured black-key height, label positions and mesh-hit regressions passed.");
    }
}
