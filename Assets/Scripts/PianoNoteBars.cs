using System;
using System.Collections.Generic;
using UnityEngine;

// One dynamic mesh for both hands, in the same local space as the fitted keys.
internal sealed class PianoNoteBars
{
    internal static Color32 HandColor(bool bass) => bass
        ? new Color32(184,127,255,255) : new Color32(48,168,255,255);

    private readonly bool projected;
    internal PianoNoteBars(bool projected=false) { this.projected=projected; }

    private readonly int[] nearestProjected = new int[128];
    private float projectedWindow;
    private Vector3 lastVertical, flockCenter;

    // Keep the ribbon, pitch name and order badge together through the curved approach.
    private struct Entrance
    {
        internal Vector3 from, to;
        internal float size;
        internal bool active;

        internal void Move(List<Vector3> points,int first)
        {
            if (!active) return;
            for (int i=first;i<points.Count;i++) points[i]=to+(points[i]-from)*size;
        }
    }

    private Entrance OpeningPath(PianoFallingNotes.Cue cue,Vector3 landing,Vector3 up,float metresPerBeat)
    {
        float far=cue.EntranceWindow;
        float join=Mathf.Min(projectedWindow,far*.55f);
        if (far<=0 || cue.Bottom<=join) return default;
        float t=Mathf.InverseLerp(join,far,cue.Bottom);
        float blend=t*t*(3f-2f*t);
        float extra=(cue.Bottom-join)*metresPerBeat;
        // Match the straight lane's velocity at the join, then bend back into the flock.
        var lane=landing+up*(join*metresPerBeat+extra/(1f+extra/.30f));
        var source=flockCenter+Vector3.right*((landing.x-flockCenter.x)*.35f);
        return new Entrance {
            active=true, from=landing+up*(cue.Bottom*metresPerBeat),
            to=Vector3.Lerp(lane,source,blend), size=Mathf.SmoothStep(0f,1f,(1f-t)*6f)
        };
    }
    private Font labelFont;
    private readonly List<Vector3> letters=new();
    private readonly List<Vector2> uvs=new();
    private readonly List<Color32> letterColors=new();
    private readonly List<int> letterIndices=new();
    private readonly string[] names=new string[128];
    private const float PitchEm=.020f, PitchMaxWidth=.026f, PitchPlateHeight=.020f;
    private readonly List<(float beat,Rect bounds)> badgeBounds=new();
    private readonly List<(PianoFallingNotes.Cue cue,Vector3 origin,bool black,Entrance entrance)> pendingNames=new();

    private readonly List<Vector3> vertices = new List<Vector3>(512);
    private readonly List<Color32> colors = new List<Color32>(512);
    private readonly List<int> indices = new List<int>(768);
    private readonly List<(PianoKeySurface surface, PianoFallingNotes.Cue cue)> last =
        new List<(PianoKeySurface, PianoFallingNotes.Cue)>(12);

    internal void Draw(Mesh mesh, List<PianoFallingNotes.Cue> cues, Func<int,PianoKeySurface> find, Vector3 vertical, Mesh labels, Font font, bool atlasChanged,float window,Vector3 background)
    {
        int count = 0;
        bool dirty = font!=labelFont || (cues.Count>0 && (vertical!=lastVertical || (font && atlasChanged)));
        dirty|=projectedWindow!=window || flockCenter!=background;
        flockCenter=background;
        projectedWindow=window;
        labelFont=font;
        foreach (var cue in cues)
        {
            if(projected && cue.Bottom>Mathf.Max(projectedWindow,cue.EntranceWindow)) continue;
            var surface = find(cue.Midi);
            if (surface == null) continue;
            if (count == last.Count)
            {
                last.Add((surface,cue));
                dirty = true;
            }
            else
            {
                var prior = last[count];
                if (prior.surface != surface || prior.cue.StartBeat != cue.StartBeat || prior.cue.EntranceWindow != cue.EntranceWindow || prior.cue.Bottom != cue.Bottom ||
                    prior.cue.StrikeCue != cue.StrikeCue || prior.cue.Order != cue.Order || prior.cue.Top != cue.Top || prior.cue.Bass != cue.Bass || prior.cue.ShowLanding != cue.ShowLanding)
                {
                    last[count] = (surface,cue);
                    dirty = true;
                }
            }
            count++;
        }
        if (last.Count > count) { last.RemoveRange(count,last.Count-count); dirty = true; }
        if (!dirty) return;

        vertices.Clear(); colors.Clear(); indices.Clear();
        letters.Clear(); uvs.Clear(); letterColors.Clear(); letterIndices.Clear();
        badgeBounds.Clear(); pendingNames.Clear();
        lastVertical = vertical;
        if(projected)
        {
            Array.Fill(nearestProjected,-1);
            for(int i=0;i<last.Count;i++)
            {
                var cue=last[i].cue;
                if(cue.Bottom==0 && !cue.StrikeCue) continue;
                int prior=nearestProjected[cue.Midi];
                if(prior<0 || cue.Bottom<last[prior].cue.Bottom) nearestProjected[cue.Midi]=i;
            }
        }
        for(int i=0;i<last.Count;i++)
        {
            var bar=last[i];
            if(projected) AddProjected(bar.surface,bar.cue,vertical,nearestProjected[bar.cue.Midi]==i);
            else Add(bar.surface,bar.cue,vertical);
        }
        foreach(var name in pendingNames)
        {
            int plateStart=vertices.Count, glyphStart=letters.Count;
            AddPitch(name.cue,name.origin,vertical,name.black);
            name.entrance.Move(vertices,plateStart);
            name.entrance.Move(letters,glyphStart);
        }
        labels.Clear();
        if (letters.Count>0)
        {
            labels.SetVertices(letters); labels.SetUVs(0,uvs);
            labels.SetColors(letterColors); labels.SetTriangles(letterIndices,0);
        }
        mesh.Clear();
        if (vertices.Count == 0) return;
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetTriangles(indices,0);
    }

    private void Add(PianoKeySurface surface, PianoFallingNotes.Cue cue, Vector3 vertical)
    {
        int bodyStart=vertices.Count;
        Vector3 key = surface.RearLanding;
        var entrance=OpeningPath(cue,key,vertical,PianoFallingNotes.DropHeight/PianoFallingNotes.Window);
        float halfWidth = surface.RearLandingHalfWidth * .98f;
        float halfDepth = Mathf.Min(.0065f,halfWidth*.64f);
        float bottom=cue.Height;
        float length=Mathf.Min(PianoFallingNotes.DropHeight-bottom,Mathf.Max(.018f,(cue.TailHeight-bottom)*1.18f));
        float top=bottom+length;
        var color = HandColor(cue.Bass);
        var cap = cue.StrikeCue ? (Color32)Color.white : Color32.Lerp(color, new Color32(255,255,255,255), .62f);
        Color32 side = new Color32((byte)(color.r*.76f),(byte)(color.g*.76f),(byte)(color.b*.76f),255);
        Vector3 Corner(float x,float h,float z) => key + new Vector3(x,.0009f,z) + vertical*h;
        Vector3 A(float h,float w) => Corner(-w,h,-halfDepth);
        Vector3 B(float h,float w) => Corner(w,h,-halfDepth);
        Vector3 C(float h,float w) => Corner(w,h,halfDepth);
        Vector3 D(float h,float w) => Corner(-w,h,halfDepth);
        if (surface.IsBlack)
        {
            float head=Mathf.Min(.020f,length);
            float stem=halfWidth*.83f;
            if (length>head)
            {
                Ring(bottom+head*.78f,top,stem,color,side);
                Quad(D(top,stem),C(top,stem),B(top,stem),A(top,stem),cap);
            }
            DiamondHead(Corner(0,bottom,0),vertical,halfWidth,head,halfDepth,color,cap);
        }
        else
        {
            float shoulder=Mathf.Min(bottom+.0045f,(bottom+top)*.5f);
            Quad(A(bottom,halfWidth),B(bottom,halfWidth),C(bottom,halfWidth),D(bottom,halfWidth),cap);
            Ring(bottom,shoulder,halfWidth,cap,cap);
            Ring(shoulder,top,halfWidth,color,side);
            Quad(D(top,halfWidth),C(top,halfWidth),B(top,halfWidth),A(top,halfWidth),cap);
        }
        AddBadges(cue,Corner(0,bottom+.019f,-halfDepth-.014f),vertical,surface.IsBlack,entrance);
        entrance.Move(vertices,bodyStart);

        void Ring(float lo,float hi,float w,Color32 face,Color32 flank)
        {
            Quad(A(lo,w),A(hi,w),B(hi,w),B(lo,w),face);
            Quad(B(lo,w),B(hi,w),C(hi,w),C(lo,w),flank);
            Quad(C(lo,w),C(hi,w),D(hi,w),D(lo,w),face);
            Quad(D(lo,w),D(hi,w),A(hi,w),A(lo,w),flank);
        }
    }

    // Both leading edges meet the same fixed strike line in stereo.
    private void AddProjected(PianoKeySurface surface,PianoFallingNotes.Cue cue,Vector3 up,bool markKey)
    {
        var right=Vector3.right;
        var toward=Vector3.Cross(up,right).normalized;
        var origin=surface.ProjectedLanding+Vector3.up*.002f+toward*.0005f;
        float w=surface.ProjectedLandingHalfWidth*1.08f;
        float bottom=.52f*cue.Bottom/projectedWindow;
        float length=Mathf.Clamp((cue.TailHeight-cue.Height)*.72f,.023f,.114f);
        var ink=new Color32(20,20,32,255);
        var white=new Color32(255,253,247,255);
        void Rect(float x0,float x1,float y0,float y1,float layer,Color32 color)
        {
            var p=origin+toward*layer;
            Quad(p+right*x0+up*y0,p+right*x0+up*y1,p+right*x1+up*y1,p+right*x1+up*y0,color);
        }

        if(markKey && cue.Bottom<=projectedWindow)
        {
            // Distance sets the colour. Give the first chord extra size so even
            // closely spaced rows are distinguishable on neighbouring keys.
            float distance = Mathf.Clamp01(cue.Bottom / projectedWindow);
            float proximity = 1f - distance;
            bool next = cue.StrikeCue || cue.Order == 1;
            float size = Mathf.Lerp(.30f, next ? 1f : .62f, proximity * proximity);
            if (cue.EntranceWindow>0) size*=Mathf.Clamp01(proximity*8f);
            float arm = surface.ProjectedLandingHalfWidth * size;
            float depth = .012f * size;
            var far = new Color32(81,157,218,255);
            var middle = new Color32(89,222,192,255);
            var close = new Color32(255,191,63,255);
            var marker = distance > .30f
                ? Color32.Lerp(middle,far,Mathf.InverseLerp(.30f,1f,distance))
                : Color32.Lerp(close,middle,Mathf.InverseLerp(0f,.30f,distance));
            // Extend down the visible key face, keeping the strike edge on the note lane.
            var markOrigin = origin + Vector3.up * .0006f;
            void Mark(float halfWidth, float front, float rear, float lift, Color32 tint)
            {
                var basePoint = markOrigin + Vector3.up * lift;
                var a = basePoint - right * halfWidth;
                var b = basePoint + right * halfWidth;
                Quad(a + Vector3.forward * front,a + Vector3.forward * rear,
                    b + Vector3.forward * rear,b + Vector3.forward * front,tint);
            }
            Mark(arm,-depth,0,0,ink);
            Mark(arm*.85f,-depth*.89f,-depth*.11f,.00025f,marker);
        }
        int bodyStart=vertices.Count;
        var entrance=OpeningPath(cue,origin,up,.52f/projectedWindow);
        var color=HandColor(cue.Bass);
        if (surface.IsBlack)
        {
            float head=Mathf.Min(.022f,length);
            Rect(-w*.83f,w*.83f,bottom+head*.78f,bottom+length,.00045f,ink);
            Rect(-w*.65f,w*.65f,bottom+head*.78f,bottom+length-.0015f,.00065f,color);
            DiamondHead(origin+up*bottom+toward*.001f,up,w,head,.0015f,color,
                cue.StrikeCue ? white : Color32.Lerp(color,white,.62f));
        }
        else
        {
            Rect(-w,w,bottom,bottom+length,.00045f,ink);
            Rect(-w*.80f,w*.80f,bottom+.003f,bottom+length-.0015f,.00065f,color);
            Rect(-w,w,bottom,bottom+.003f,.00085f,white);
        }
        AddBadges(cue,origin+up*(bottom+.021f)+toward*.004f,up,surface.IsBlack,entrance);
        entrance.Move(vertices,bodyStart);
    }

    private void DiamondHead(Vector3 tip,Vector3 up,float width,float height,float depth,Color32 color,Color32 highlight)
    {
        var center=tip+up*(height*.5f);
        var top=tip+up*height;
        var side=Vector3.right*width;
        var face=Vector3.Cross(up,Vector3.right).normalized*depth;
        var left=center-side;
        var right=center+side;
        var near=center+face;
        var far=center-face;
        // Each quad spans two facets along the longest diagonal.
        Quad(near,tip,left,top,highlight);
        Quad(near,top,right,tip,color);
        Quad(far,top,left,tip,color);
        Quad(far,tip,right,top,highlight);
    }

    private void AddBadges(PianoFallingNotes.Cue cue,Vector3 origin,Vector3 up,bool black,Entrance entrance)
    {
        int rank=cue.StrikeCue ? 1 : cue.Order;
        if (rank!=0) OrderBadge(rank,origin,up,cue.StartBeat);
        if (labelFont && (rank!=0 || cue.Bottom>0))
            pendingNames.Add((cue,origin+up*(rank!=0?.023f:.002f),black,entrance));
    }

    private void AddPitch(PianoFallingNotes.Cue cue,Vector3 origin,Vector3 vertical,bool black)
    {
        var name=names[cue.Midi] ??= PianoPractice.NoteName(cue.Midi);
        const int pixels=64;
        int advance=0;
        foreach(char c in name)
            if(labelFont.GetCharacterInfo(c,out var glyph,pixels)) advance+=glyph.advance;
        if(advance==0) return;
        float scale=Mathf.Min(PitchEm/pixels,PitchMaxWidth/advance);
        var up=projected ? vertical : (vertical+Vector3.forward*.65f).normalized;
        var toward=Vector3.Cross(up,Vector3.right).normalized;
        origin+=toward*(projected?.014f:.006f);
        var half=Vector3.right*(advance*scale*.5f+.0015f);
        float bevel=black ? .003f : 0;
        float low=Vector3.Dot(origin,up);
        var bounds=new Rect(origin.x-half.x-bevel,low,2*(half.x+bevel),PitchPlateHeight+.0015f);
        // Keep simultaneous names in their own pitch lanes. Move only the name
        // above its neighbour when a close chord would superimpose the letters.
        for (int i=0;i<badgeBounds.Count;i++)
        {
            var prior=badgeBounds[i];
            if (Mathf.Abs(prior.beat-cue.StartBeat)>.0001f || !bounds.Overlaps(prior.bounds)) continue;
            bounds.y=prior.bounds.yMax;
            i=-1;
        }
        badgeBounds.Add((cue.StartBeat,bounds));
        // Rise along the lane so a raised label never sinks back into its note.
        origin+=vertical*((bounds.y-low)/Vector3.Dot(vertical,up));
        var plate=cue.StrikeCue ? (Color32)Color.white : new Color32(24,24,39,255);
        var leftEdge=origin-half;
        var rightEdge=origin+half;
        var high=up*PitchPlateHeight;
        if (black)
        {
            var middle=high*.5f;
            var end=Vector3.right*bevel;
            Quad(leftEdge,leftEdge+middle-end,rightEdge+middle+end,rightEdge,plate);
            Quad(leftEdge+middle-end,leftEdge+high,rightEdge+high,rightEdge+middle+end,plate);
        }
        else Quad(leftEdge,leftEdge+high,rightEdge+high,rightEdge,plate);
        // The underline fills over the last beat, on the same clock as the attack.
        if (cue.Order==1 && cue.Bottom>0 && cue.Bottom<1)
        {
            leftEdge+=toward*.0003f;
            rightEdge=leftEdge+half*(2*(1-cue.Bottom));
            Quad(leftEdge,leftEdge+up*.0016f,rightEdge+up*.0016f,rightEdge,HandColor(cue.Bass));
        }
        var pen=origin-Vector3.right*(advance*scale*.5f)+toward*.0005f+up*.003f;
        foreach(char c in name)
        {
            if(!labelFont.GetCharacterInfo(c,out var g,pixels)) continue;
            int i=letters.Count;
            var left=pen+Vector3.right*(g.minX*scale);
            var right=pen+Vector3.right*(g.maxX*scale);
            letters.Add(left+up*(g.minY*scale)); letters.Add(right+up*(g.minY*scale));
            letters.Add(right+up*(g.maxY*scale)); letters.Add(left+up*(g.maxY*scale));
            uvs.Add(g.uvBottomLeft); uvs.Add(g.uvBottomRight); uvs.Add(g.uvTopRight); uvs.Add(g.uvTopLeft);
            for(int j=0;j<4;j++) letterColors.Add(cue.StrikeCue ? Color.black : Color.white);
            letterIndices.Add(i); letterIndices.Add(i+1); letterIndices.Add(i+2);
            letterIndices.Add(i); letterIndices.Add(i+2); letterIndices.Add(i+3);
            pen+=Vector3.right*(g.advance*scale);
        }
    }

    // A front-facing, tilted tab is readable from above the keyboard too.
    private void OrderBadge(int rank,Vector3 bottom,Vector3 up,float beat)
    {
        var right=Vector3.right;
        var screenUp=projected ? up : (up+Vector3.forward*.65f).normalized;
        var toward=Vector3.Cross(screenUp,right).normalized;
        var origin=bottom+up*.002f+toward*.001f;
        badgeBounds.Add((beat,new Rect(origin.x-.0075f,Vector3.Dot(origin,screenUp),.015f,.022f)));
        void Rect(float left,float low,float width,float height,bool glyph,Color32 color)
        {
            var a=origin+right*left+screenUp*low+(glyph?toward*.0004f:Vector3.zero);
            var b=a+screenUp*height;
            Quad(a,b,b+right*width,a+right*width,color);
        }
        var white=new Color32(255,255,255,255);
        Rect(-.007f,0,.014f,.020f,false,rank==1?new Color32(255,250,222,255):new Color32(30,29,48,255));
        var ink=rank==1?new Color32(37,32,44,255):white;
        if(rank==1)
        {
            Rect(-.001f,.003f,.0026f,.014f,true,ink);
            Rect(-.0032f,.013f,.0025f,.0025f,true,ink);
            Rect(-.0033f,.0028f,.007f,.0024f,true,ink);
            return;
        }
        Rect(-.004f,.015f,.008f,.0023f,true,ink);
        Rect(.0018f,.009f,.0023f,.007f,true,ink);
        Rect(-.004f,.0086f,.008f,.0023f,true,ink);
        Rect(rank==2?-.004f:.0018f,.003f,.0023f,.007f,true,ink);
        Rect(-.004f,.0025f,.008f,.0023f,true,ink);
    }

    private void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color32 color)
    {
        int i = vertices.Count;
        vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
        for (int j=0; j<4; j++) colors.Add(color);
        indices.Add(i); indices.Add(i+1); indices.Add(i+2);
        indices.Add(i); indices.Add(i+2); indices.Add(i+3);
    }
}
