// Standalone check using the Unity editor's Mono compiler and UnityEngine.CoreModule.
using System;
using UnityEngine;

class SegmenterCheck
{
    const int Width = 860, Height = 245, Whites = 8;
    static readonly float[] Seams = { 0, .131f, .243f, .38f, .501f, .618f, .756f, .871f, 1 };
    static readonly int[] BlackSeams = { 1, 2, 4, 5, 6 };

    static Vector2 Pixel(float u, float v)
    {
        float w = 1 + .40f * v;
        return new Vector2((15 + 820*u + 60*v) / w, (12 + 35*u + 225*v) / w);
    }

    static readonly Vector2 CameraUV = new Vector2(.55f, -.78f);
    const float CameraHeight = .52f, BlackHeight = .013f;

    static Color32[] Draw(float blackHeight = 0)
    {
        var image = new Color32[Width * Height];
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            // Solve the inverse independently for each camera pixel.
            float b = 60 - .4f*x, d = 225 - .4f*y;
            float det = 820*d - 35*b;
            float u = ((x - 15)*d - b*(y - 12)) / det;
            float v = (820*(y - 12) - 35*(x - 15)) / det;
            int level = 110;
            if (u >= 0 && u <= 1 && v >= 0 && v <= 1)
            {
                level = 195 + (int)(38*u - 20*v);
                for (int i = 1; i < Whites; i++)
                    if (Math.Abs(u - Seams[i]) < .0035f) level = 58;
                // Points along the camera ray at the specified physical key height.
                float lift = blackHeight / CameraHeight;
                float bx = u + (CameraUV.x - u)*lift, by = v + (CameraUV.y - v)*lift;
                foreach (int i in BlackSeams)
                {
                    float center = Seams[i] + (i % 2 == 1 ? -.008f : .006f);
                    float tip = .37f + (i % 3) * .03f;
                    if (Math.Abs(bx - center) < .035f && by >= tip) level = 36;
                }
            }
            byte shade = (byte)(level + ((x*7 + y*11) % 9));
            image[y*Width + x] = new Color32(shade, shade, shade, 255);
        }
        return image;
    }

    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static void ParallaxCheck(Vector2[] q)
    {
        var map = PianoSegmenter.Detect(Draw(BlackHeight), Width, Height, q, Whites, 60);
        Check(map.FoundBlackKeys == 5, "Measured raised keys");
        var first = map.Keys[1];
        float beforeX = first.Center.x, beforeY = first.Polygon[0].y;
        float targetX = Seams[1] - .008f, targetY = .40f;
        PianoSegmenter.CorrectBlackParallax(map, CameraUV, 0, BlackHeight);
        PianoSegmenter.CorrectBlackParallax(map, new Vector2(1000, -1000), CameraHeight, BlackHeight);
        Check(first.Center.x == beforeX && first.Polygon[0].y == beforeY, "Reject invalid camera geometry");
        PianoSegmenter.CorrectBlackParallax(map, CameraUV, CameraHeight, BlackHeight);
        Check(Math.Abs(first.Center.x - targetX) < .005f && Math.Abs(beforeX - targetX) > .007f, "Correct widthwise parallax");
        Check(Math.Abs(first.Polygon[0].y - targetY) < .018f && Math.Abs(beforeY - targetY) > .022f, "Correct tip parallax");
        foreach (int i in new [] { 1, 3, 6, 8, 10 })
        {
            var p = map.Keys[i].Polygon;
            var left = map.Keys[i - 1].Polygon;
            var right = map.Keys[i + 1].Polygon;
            Check(left[3] == p[0] && right[right.Length - 2] == p[1], "Neighbouring notches share the measured key edges");
            Check(p[2].y == 1 && p[3].y == 1, "Back of key stays clipped to the calibration edge");
        }
        float corrected = first.Center.x;
        PianoSegmenter.CorrectBlackParallax(map, CameraUV, CameraHeight, BlackHeight);
        Check(corrected == first.Center.x, "Repeat correction");
        var manual = PianoSegmenter.Layout(Whites, 60);
        Vector2 initial = manual.Keys[1].Center;
        PianoSegmenter.CorrectBlackParallax(manual, CameraUV, CameraHeight, BlackHeight);
        Check(manual.Keys[1].Center == initial, "Keep inferred geometry");
    }

    static void Main()
    {
        FaintSharedGap();
        CroppedTrackedBoard();
        var q = new[] { Pixel(0,0), Pixel(1,0), Pixel(1,1), Pixel(0,1) };
        ParallaxCheck(q);
        var image = Draw();
        var r = PianoSegmenter.Detect(image, Width, Height, q, Whites, 60);
        Console.WriteLine(r.Status);
        Check(r.Keys.Length == 13 && r.Keys[0].Midi == 60 && r.Keys[12].Midi == 72, "Pitch range");
        Check(r.FoundWhiteSeams == 7 && r.FoundBlackKeys == 5 && r.Confidence == 1, "Expected complete evidence");
        int whiteIndex = 0;
        foreach (var k in r.Keys)
        {
            Check(k.Observed, "Observed key");
            if (!k.IsBlack)
            {
                Check(Math.Abs(k.Polygon[0].x - Seams[whiteIndex]) < .004f, "White seam position");
                whiteIndex++;
                continue;
            }
            int i = whiteIndex;
            float center = Seams[i] + (i % 2 == 1 ? -.008f : .006f);
            float tip = .37f + (i % 3)*.03f;
            Check(Math.Abs(k.Center.x - center) < .005f, "Measured black center");
            Check(Math.Abs(k.Polygon[0].y - tip) < .035f, "Measured black tip");
            Check(Math.Abs((k.Polygon[1].x - k.Polygon[0].x) - .07f) < .01f, "Measured black width");
        }

        // Hide the right half as a player might during calibration. The detector
        // must preserve correct pitches there and identify their fallback geometry.
        for (int y = 0; y < Height; y++)
        for (int x = Width / 2; x < Width; x++)
            image[y * Width + x] = new Color32(122, 122, 122, 255);
        var partial = PianoSegmenter.Detect(image, Width, Height, q, Whites, 60);
        Check(partial.Keys.Length == 13 && partial.HasImageEvidence && partial.Confidence < 1, "Partial view");
        Check(partial.Keys[1].Observed && !partial.Keys[11].Observed, "Distinguish measured and inferred keys");
        Array.Clear(image, 0, image.Length);
        var blank = PianoSegmenter.Detect(image, Width, Height, q, Whites, 60);
        Check(!blank.HasImageEvidence && blank.Keys.Length == 13, "No invented evidence on uniform image");
        var bowtie = new[] { q[0], q[2], q[1], q[3] };
        Check(!PianoSegmenter.Detect(image, Width, Height, bowtie, Whites, 60).HasImageEvidence, "Invalid corners");
        Check(PianoSegmenter.Layout(52, 21).Keys.Length == 88, "88-key piano layout");
        Check(PianoSegmenter.Layout(0, 60).Keys.Length == 0, "Empty range");
        Check(PianoSegmenter.Layout(2, 127).Keys.Length == 0, "MIDI maximum");
        Check(PianoSegmenter.Layout(4, 61).Keys.Length == 0, "Black starting pitch");
        Console.WriteLine("Segmenter checks passed.");
    }

    static void FaintSharedGap()
    {
        const int w=360, h=160, gap=104;
        var image=new Color32[w*h];
        for (int y=0; y<h; y++)
            for (int x=0; x<w; x++)
            {
                byte brightness=(byte)(Math.Abs(x-gap)<=1 ? 172 : 180);
                image[y*w+x]=new Color32(brightness,brightness,brightness,255);
            }
        var corners=new[]{new Vector2(20,12),new Vector2(340,12),new Vector2(340,145),new Vector2(20,145)};
        var map=PianoSegmenter.Detect(image,w,h,corners,8,60,out var paired);
        Check(paired!=null && paired[2] && map.FoundWhiteSeams==1, "Recover one faint gap from paired Canny evidence");
        var whites=Array.FindAll(map.Keys,k=>!k.IsBlack);
        var a=whites[1].Polygon[1];var b=whites[2].Polygon[0];
        Check(a==b && Math.Abs(20+320*a.x-gap)<1, "Adjacent masks share the measured physical gap");
        Check(whites[0].Polygon[0].x==0 && whites[5].Polygon[0].x==.625f, "Unobserved masks retain their positions");
    }

    static void CroppedTrackedBoard()
    {
        const int w=360, h=160;
        const float gap=.637f;
        Vector3 Corner(float u,float v)
        {
            float z=u-.18f;
            return new Vector3(400*z-110,75*z+40*v-17,z);
        }
        var q=new[]{Corner(0,0),Corner(1,0),Corner(1,1),Corner(0,1)};
        var image=new Color32[w*h];
        for(int y=0;y<h;y++) for(int x=0;x<w;x++)
        {
            float z=110f/(400-x), u=z+.18f, v=((y-75)*z+17)/40;
            byte shade=(byte)(v>=0 && v<=.34f && Math.Abs(u-gap)<.003f ? 80 : 185);
            image[y*w+x]=new Color32(shade,shade,shade,255);
        }
        var map=PianoSegmenter.DetectTracked(image,w,h,q,8,60,out var supported);
        var whites=Array.FindAll(map.Keys,k=>!k.IsBlack);
        Check(supported!=null && supported[5] && Math.Abs(whites[5].Polygon[0].x-gap)<.003f,
              "Visible keys retain their identities when the far end is behind the camera");
        Check(!map.MeasuredSeams[1] && map.FoundWhiteSeams==1, "No fabricated gaps behind the lens");
    }
}
