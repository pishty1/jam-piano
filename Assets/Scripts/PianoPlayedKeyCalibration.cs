using System;
using System.Collections.Generic;
using UnityEngine;

// A played note identifies a key only when the camera sees its front edge descend and
// return, with its neighbors at rest. All temporal comparisons stay within one eye.
public sealed class PianoPlayedKeyCalibration
{
    public readonly struct Evidence
    {
        public readonly int TargetMidi, PressCount;
        public readonly float LowOffsetPitch, HighOffsetPitch, TravelMetres, Confidence;
        public float OffsetPitch => (LowOffsetPitch + HighOffsetPitch) * .5f;

        internal Evidence(int note, float low, float high, float travel, int presses, float confidence)
        {
            TargetMidi = note; LowOffsetPitch = low; HighOffsetPitch = high;
            TravelMetres = travel; PressCount = presses; Confidence = confidence;
        }
    }

    private const int Columns = 41, Levels = 5, Samples = 15;
    private const float ColumnStep = .05f, TravelStep = .003f, DepthStep = .0024f;
    private struct Sample { public byte Y, RedMinusBlue; }
    private sealed class Snapshot
    {
        public PianoCameraView View;
        public Sample[] Samples;
        public bool[] Visible;
    }

    private readonly List<Snapshot>[] history = { new List<Snapshot>(), new List<Snapshot>() };
    private readonly bool[] held = new bool[128];
    private readonly Vector3[] positions;
    private readonly Vector3 normal, along, depth;
    private readonly float pitch, width;
    private readonly int guardStart, rightGuardStart;
    private readonly bool raised;
    private DateTime onset, release, lastOther;
    private bool pending, released, haveFirst;
    private Evidence first, evidence;

    public int TargetMidi { get; }
    public bool Confirmed { get; private set; }
    public int FailedAttempts { get; private set; }
    public bool HasVerifiedPress => haveFirst || Confirmed;
    public bool Exhausted => !Confirmed && FailedAttempts >= 3;
    public string LastFailure { get; private set; }
    public float OffsetPitch => evidence.OffsetPitch;
    public string Status { get; private set; }

    // Only immutable geometry below is shared with the render thread's readback cropping.
    public PianoPlayedKeyCalibration(PianoSegmenter.Result map, Vector3[] corners, int targetMidi)
    {
        TargetMidi = targetMidi;
        Status = "Look at the front edge of the requested key";
        if (map?.Keys == null || corners == null || corners.Length != 4 || (uint)targetMidi > 127) return;
        int whites = 0, index = -1;
        for (int i = 0; i < map.Keys.Length; i++)
        {
            var k = map.Keys[i]; if (k == null || k.Polygon == null || k.Polygon.Length < 4) return;
            if (!k.IsBlack) whites++;
            if (k.Midi == targetMidi) index = i;
        }
        if (whites < 2 || index < 0) return;
        var across = corners[1] - corners[0];
        var back = corners[3] - corners[0];
        pitch = across.magnitude / whites;
        if (!(pitch > .011f && pitch < .035f && back.magnitude > .065f)) return;
        along = across.normalized; depth = back.normalized;
        normal = Vector3.Cross(back, across).normalized;
        var key = map.Keys[index];
        raised = key.IsBlack;
        float Height(PianoSegmenter.Key k) => k.IsBlack ? (k.MeasuredHeight > 0 ? k.MeasuredHeight : .013f) : 0;
        Vector3 World(Vector2 uv, float h) => corners[0] + across * uv.x + back * uv.y + normal * h;
        Vector2 low = key.Polygon[0], high = key.Polygon[1], mid = (low + high) * .5f;
        width = (high.x - low.x) * whites;
        if (width < .29f || width > 1.4f) return;
        var anchors = new List<Vector3>(Columns + 8);
        for (int i = 0; i < Columns; i++)
        {
            float u = (i - Columns / 2) * ColumnStep;
            // Extend the modeled line through the two side boundaries at the same lip/nose depth.
            anchors.Add(World(new Vector2(mid.x + u / whites, mid.y + u * (high.y - low.y) / width), Height(key)));
        }
        guardStart = anchors.Count;
        // Independent neighboring white fronts give actual stationary edges even beside a raised black nose.
        for (int side = -1; side <= 1; side += 2)
        {
            if (side > 0) rightGuardStart = anchors.Count;
            int taken = 0;
            for (int j = index + side; j >= 0 && j < map.Keys.Length && taken < 2; j += side)
            {
                var neighbour = map.Keys[j];
                if (neighbour.IsBlack) continue;
                var a = neighbour.Polygon[0]; var b = neighbour.Polygon[1];
                anchors.Add(World(Vector2.Lerp(a,b,.35f),0));
                anchors.Add(World(Vector2.Lerp(a,b,.65f),0));
                taken++;
            }
        }
        if (anchors.Count >= Columns + 4) positions = anchors.ToArray();
    }

    public bool TryGetEvidence(out Evidence value) { value = evidence; return Confirmed; }

    public bool TryGetCaptureRegion(PianoCameraView view, out RectInt region)
    {
        region = default;
        if (positions == null || view.Width < 8 || view.Height < 8) return false;
        var low = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var high = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        int visibleGuards = 0;
        for (int i=0; i<positions.Length; i++)
        {
            Vector2 min = low, max = high;
            bool visible = true;
            for (int d = -1; d <= 1; d += 2)
                for (int h = 0; h <= 1; h++)
                {
                    var p = view.Project(positions[i] + depth * (d * DepthStep * (Samples/2)) - normal * (h * TravelStep * 4));
                    if (!view.Contains(p)) visible = false;
                    min = Vector2.Min(min,p); max = Vector2.Max(max,p);
                }
            if (!visible)
            {
                if (i < guardStart) return false;
                continue;
            }
            low=min; high=max;
            if (i >= guardStart) visibleGuards++;
        }
        if (visibleGuards < 3) return false;
        int x = Mathf.Max(0,Mathf.FloorToInt(low.x)-3), y = Mathf.Max(0,Mathf.FloorToInt(low.y)-3);
        int r = Mathf.Min(view.Width,Mathf.CeilToInt(high.x)+4), t = Mathf.Min(view.Height,Mathf.CeilToInt(high.y)+4);
        region = new RectInt(x,y,r-x,t-y); return region.width > 5 && region.height > 5;
    }

    public void NoteOn(int midi, DateTime utc)
    {
        if (Confirmed || Exhausted || (uint)midi >= 128) return;
        bool repeated = held[midi];
        held[midi] = true;
        if (midi != TargetMidi)
        {
            lastOther = utc;
            if (pending) Retry("Two MIDI notes overlapped. Release both, then play the highlighted key.");
            else Status = "A different MIDI note arrived. Play the highlighted key.";
            return;
        }
        if (repeated || pending || (utc-lastOther).TotalMilliseconds < 170)
        { Retry("Release all keys and leave a short pause before repeating.", true); return; }
        for (int i=0; i<held.Length; i++)
            if (i!=midi && held[i]) { Retry("Release the other keys before playing the highlighted key.", true); return; }
        onset = utc; pending = true; released = false; Status = "Hold briefly, then release";
    }

    public void NoteOff(int midi, DateTime utc)
    {
        if ((uint)midi >= 128 || Confirmed || Exhausted) return;
        held[midi] = false;
        if (midi != TargetMidi || !pending || released) return;
        double ms = (utc-onset).TotalMilliseconds;
        if (ms < 145 || ms > 2800) { Retry("Hold the requested key for about half a second"); return; }
        release = utc; released = true;
        Status = "Keep the front of the released key visible";
    }

    public void Observe(PianoCameraFrame frame, bool rightEye)
    {
        if (Confirmed || Exhausted || positions == null || frame == null || frame.Pixels == null ||
            frame.Pixels.Length != frame.Width * frame.Height) return;
        var stream = history[rightEye ? 1 : 0]; var now = frame.Timestamp;
        if (stream.Count > 0 && now <= stream[stream.Count-1].View.Timestamp) return;
        if (pending && (now-onset).TotalSeconds > 3.7) Retry("Release and play the requested key again");
        while (stream.Count > 0 && ((now-stream[0].View.Timestamp).TotalSeconds > 4.2 || stream.Count >= 75))
            stream.RemoveAt(0);
        var observation = Extract(frame);
        if (observation != null) stream.Add(observation);
        if (!pending)
        {
            if (!haveFirst && FailedAttempts==0 && stream.Count>=3 && observation!=null)
                Status = "Ready. Hold the highlighted key for half a second, then release.";
            return;
        }
        if (!released) return;
        double after = (now-release).TotalMilliseconds;
        if (after < 115) return;
        string reason = "Face the front of the key from a lower, closer angle.";
        if (observation != null && TryStrike(stream, out var strike, out reason))
        {
            pending = false;
            if (!haveFirst || Mathf.Abs(strike.LowOffsetPitch-first.LowOffsetPitch) > .105f ||
                Mathf.Abs(strike.HighOffsetPitch-first.HighOffsetPitch) > .105f)
            {
                if (haveFirst)
                {
                    first = strike;
                    Retry("The two presses showed different edges. Keep the front lip clear.", true);
                }
                else
                {
                    first = strike; haveFirst = true;
                    Status = "Key movement seen. Play and release the same key once more.";
                }
                return;
            }
            evidence = new Evidence(TargetMidi,(first.LowOffsetPitch+strike.LowOffsetPitch)*.5f,
                (first.HighOffsetPitch+strike.HighOffsetPitch)*.5f,(first.TravelMetres+strike.TravelMetres)*.5f,
                2,Mathf.Min(first.Confidence,strike.Confidence));
            Confirmed = true; Status = "Played key verified";
        }
        else if (after > 540) Retry(reason);
    }

    private void Retry(string message, bool targetAttempt = false)
    {
        if (pending || targetAttempt) FailedAttempts++;
        pending = false; released = false;
        LastFailure = Status = message;
    }

    private Snapshot Extract(PianoCameraFrame frame)
    {
        var view = frame.View; var center = positions[Columns/2];
        Vector2 origin = view.Project(center);
        if (!view.Contains(origin) || (view.Project(center+along*pitch)-origin).magnitude < 12 ||
            (view.Project(center-normal*.009f)-origin).magnitude < 1.8f) return null;
        var samples = new Sample[positions.Length*Levels*Samples];
        var visible = new bool[positions.Length];
        for (int col=0;col<positions.Length;col++)
        {
            bool complete = true;
            for (int level=0; level<Levels && complete; level++)
            {
                Vector3 line = positions[col]-normal*(level*TravelStep);
                for (int j=0; j<Samples; j++)
                {
                    Vector2 p=view.Project(line+depth*((j-Samples/2)*DepthStep));
                    if (p.x<0 || p.y<0 || !(p.x<frame.Width-1 && p.y<frame.Height-1)) { complete=false; break; }
                    samples[(col*Levels+level)*Samples+j]=Read(frame,p);
                }
            }
            if (!complete && col<guardStart) return null;
            visible[col]=complete;
        }
        return new Snapshot { View=view, Samples=samples, Visible=visible };
    }

    private static Sample Read(PianoCameraFrame f,Vector2 p)
    {
        int x=(int)p.x,y=(int)p.y,i=y*f.Width+x;
        Color32 a=f.Pixels[i], b=f.Pixels[i+1], c=f.Pixels[i+f.Width], d=f.Pixels[i+f.Width+1];
        float sx=p.x-x,sy=p.y-y;
        float Blend(float aa,float bb,float cc,float dd) => Mathf.Lerp(Mathf.Lerp(aa,bb,sx),Mathf.Lerp(cc,dd,sx),sy);
        float r=Blend(a.r,b.r,c.r,d.r), g=Blend(a.g,b.g,c.g,d.g), bl=Blend(a.b,b.b,c.b,d.b);
        return new Sample { Y=(byte)Mathf.Clamp(Mathf.RoundToInt((54*r+183*g+19*bl)/256),0,255),
            RedMinusBlue=(byte)Mathf.Clamp(Mathf.RoundToInt((r-bl)*.5f+128),0,255) };
    }

    // Each sample is already reprojected from the exposure-specific pose into
    // keyboard coordinates. Reject gross viewpoint changes; verify smaller moves on real stationary keys.
    private static bool Nearby(Snapshot a,Snapshot b) =>
        (a.View.Origin-b.View.Origin).sqrMagnitude < .055f*.055f &&
        Vector3.Dot(a.View.Forward,b.View.Forward) > .991f;

    private struct Lighting
    {
        public float Gain, Bias, ColorBias;
    }

    private Lighting ReferenceLighting(Snapshot rest,Snapshot frame)
    {
        int n=0; float[] gains=new float[positions.Length-guardStart];
        float[] offsets=new float[gains.Length], colors=new float[gains.Length];
        for(int col=guardStart;col<positions.Length;col++)
        {
            if(!rest.Visible[col]||!frame.Visible[col]||Contrast(rest,col)<14) continue;
            int a=col*Levels*Samples;float sx=0,sy=0,sxx=0,sxy=0,color=0;
            for(int j=0;j<Samples;j++)
            {
                var x=rest.Samples[a+j];var y=frame.Samples[a+j];
                sx+=x.Y;sy+=y.Y;sxx+=x.Y*x.Y;sxy+=x.Y*y.Y;
                color+=y.RedMinusBlue-x.RedMinusBlue;
            }
            float denom=sxx-sx*sx/Samples;
            if(denom<35)continue;
            float gain=Mathf.Clamp((sxy-sx*sy/Samples)/denom,.72f,1.38f);
            gains[n]=gain;offsets[n]=Mathf.Clamp((sy-gain*sx)/Samples,-23,23);
            colors[n]=Mathf.Clamp(color/Samples,-12,12);n++;
        }
        if(n<3)return new Lighting{Gain=1};
        Array.Sort(gains,0,n);Array.Sort(offsets,0,n);Array.Sort(colors,0,n);
        int lo=(n-1)/2,hi=n/2;
        return new Lighting{Gain=(gains[lo]+gains[hi])*.5f,Bias=(offsets[lo]+offsets[hi])*.5f,
            ColorBias=(colors[lo]+colors[hi])*.5f};
    }

    private static Snapshot ClosestTime(List<Snapshot> stream, DateTime relative, double from, double to, double ideal)
    {
        Snapshot best=null;double distance=double.PositiveInfinity;
        foreach(var sample in stream)
        {
            double t=(sample.View.Timestamp-relative).TotalMilliseconds;
            if(t<from||t>to||Math.Abs(t-ideal)>=distance)continue;
            distance=Math.Abs(t-ideal);best=sample;
        }
        return best;
    }

    private bool TryStrike(List<Snapshot> stream,out Evidence strike,out string reason)
    {
        strike=default;
        double duration=(release-onset).TotalMilliseconds;
        // Select nearby quiet rest frames and two separated mid-hold frames.
        // The beginning and end of a MIDI event can show the key still travelling.
        var rest=ClosestTime(stream,onset,-500,-58,-95);
        var prior=rest==null?null:ClosestTime(stream,rest.View.Timestamp,-340,-35,-75);
        var recovered=ClosestTime(stream,release,75,540,145);
        reason="Leave a short pause before the press and after releasing.";
        if(prior==null||rest==null||recovered==null)return false;
        double mid=Math.Min(duration-38,Math.Max(60,duration*.32));
        var down1=ClosestTime(stream,onset,15,duration-55,mid);
        var down2=down1==null?null:ClosestTime(stream,onset,
            (down1.View.Timestamp-onset).TotalMilliseconds+38,duration-15,Math.Min(duration-30,mid+100));
        reason="The held note was too brief on camera. Hold for half a second.";
        if(down1==null||down2==null)return false;
        reason="Head movement changed the view. Keep the key front in view as you play.";
        if(!Nearby(rest,prior)||!Nearby(rest,down1)||!Nearby(rest,down2)||!Nearby(rest,recovered))return false;

        var beforeLight=ReferenceLighting(rest,prior); var afterLight=ReferenceLighting(rest,recovered);
        var light1=ReferenceLighting(rest,down1);var light2=ReferenceLighting(rest,down2);
        int stationary=0,visible=0,left=0,right=0,contrasted=0;
        for(int i=guardStart;i<positions.Length;i++)
        {
            if(!rest.Visible[i]||!prior.Visible[i]||!recovered.Visible[i]||!down1.Visible[i]||!down2.Visible[i])continue;
            visible++;
            if(Contrast(rest,i)<14)continue;
            contrasted++;
            if(Error(rest,prior,i,0,beforeLight)>9 || Error(rest,recovered,i,0,afterLight)>9 ||
               Error(rest,down1,i,0,light1)>9 || Error(rest,down2,i,0,light2)>9)continue;
            stationary++;
            if(i<rightGuardStart)left++;else right++;
        }
        reason="Aim the camera lower so the neighboring key fronts are visible.";
        if(contrasted<3)return false;
        reason="Neighboring fronts moved or were covered. Play one key with one finger.";
        if(stationary<Math.Max(3,(visible+1)/2) ||
           (rightGuardStart>guardStart && left==0) || (rightGuardStart<positions.Length && right==0))return false;

        int[] states=new int[Columns]; float totalTravel=0; int moving=0,firstMoving=-1,lastMoving=-1,restVisible=0,changed=0,clear=0;
        for(int c=0;c<Columns;c++)
        {
            states[c]=-1;
            float restNoise=Error(rest,prior,c,0,beforeLight);
            if(restNoise>9 || Error(rest,recovered,c,0,afterLight)>9) continue;
            restVisible++;
            // When a black nose descends, the stationary white surface occludes
            // its lower face. Match the bevel and cap, above that occlusion.
            int start=raised?Samples/2-2:0;
            int contrast=Contrast(rest,c);
            if(contrast>=15)clear++;
            float zero1=Error(rest,down1,c,0,light1,start), zero2=Error(rest,down2,c,0,light2,start);
            float threshold=Mathf.Max(Mathf.Clamp(contrast*.08f,2.6f,6f),restNoise*1.45f+1f);
            if(Mathf.Max(zero1,zero2)<threshold) { states[c]=0; continue; }
            changed++;
            if(contrast<15)continue;
            int l1=Match(rest,down1,c,zero1,light1,start,threshold), l2=Match(rest,down2,c,zero2,light2,start,threshold);
            if(l1<1 || l2<1 || Math.Abs(l1-l2)>1) continue;
            states[c]=1;
            if(firstMoving<0) firstMoving=c;
            lastMoving=c; moving++; totalTravel+=(l1+l2)*.5f*TravelStep;
        }
        reason="The key front was covered on release. Play farther back and lift your finger.";
        if(restVisible<Columns*.65f)return false;
        reason="The key front has too little contrast. Look at its front lip from a lower angle.";
        if(clear<6)return false;
        reason=changed<5 ? "MIDI arrived but the camera saw no key travel. Show the front lip from a lower angle."
            : "The motion did not match a dropping key. Leave the front lip clear as you play.";
        if(moving<6)return false;
        reason="The movement reached a neighboring key. Play only the highlighted key.";
        if(firstMoving<2||lastMoving>Columns-3)return false;
        reason="Both side edges must be visible. Play just behind the front lip.";
        // A bilinear sample straddling a boundary may match neither state. At
        // most one such column per side may sit between moving and stationary pixels.
        int leftStill=firstMoving-1, rightStill=lastMoving+1;
        if(states[leftStill]<0) leftStill--;
        if(states[rightStill]<0) rightStill++;
        if(states[leftStill]!=0 || states[rightStill]!=0) return false;
        int span=lastMoving-firstMoving+1;
        bool centerMoved=states[Columns/2]==1 || states[Columns/2-1]==1 || states[Columns/2+1]==1;
        if(!centerMoved)
        {
            // A finger may hide a short strip in the middle. The outer flanks must
            // independently descend, bracket the predicted key, and recover on release.
            // A genuinely stationary center is evidence of two separate moving keys.
            if(states[Columns/2]==0 || firstMoving>=Columns/2-2 || lastMoving<=Columns/2+2 ||
               states[firstMoving+1]!=1 || states[firstMoving+2]!=1 ||
               states[lastMoving-1]!=1 || states[lastMoving-2]!=1) return false;
        }
        int maxGap=0,gap=0;
        for(int i=firstMoving;i<=lastMoving;i++)
        {
            gap=states[i]==1?0:gap+1;maxGap=Math.Max(maxGap,gap);
        }
        if(moving<span*.71f || maxGap>Math.Max(2,span*.29f) ||
           span*ColumnStep<width*.74f || span*ColumnStep>width*1.26f) return false;
        float lo=((firstMoving+leftStill)*.5f-Columns/2)*ColumnStep+width*.5f;
        float hi=((lastMoving+rightStill)*.5f-Columns/2)*ColumnStep-width*.5f;
        if(Mathf.Max(Mathf.Abs(lo),Mathf.Abs(hi))>.32f)
        { reason="The moving key is outside the highlighted outline. Leave this note for the visual check.";return false; }
        strike=new Evidence(TargetMidi,lo,hi,totalTravel/moving,1,(float)moving/span);
        return true;
    }

    private static int Match(Snapshot rest,Snapshot down,int col,float zero,Lighting lighting,int start,float threshold)
    {
        int best=0; float cost=zero;
        for(int l=1;l<Levels;l++)
        {
            float v=Error(rest,down,col,l,lighting,start); if(v<cost){best=l;cost=v;}
        }
        return cost<=9f && zero-cost>=Mathf.Max(2.5f,threshold*.75f) && cost<=zero*.68f ? best : 0;
    }

    private static int Contrast(Snapshot baseline,int col)
    {
        int offset=col*Levels*Samples,min=255,max=0;
        for(int j=0;j<Samples;j++)
        { int v=baseline.Samples[offset+j].Y; if(v<min)min=v; if(v>max)max=v; }
        return max-min;
    }

    private static float Error(Snapshot before,Snapshot after,int col,int level,Lighting lighting,int start=0)
    {
        int a=col*Levels*Samples,b=a+level*Samples;
        float local=0,scale=1f/lighting.Gain;
        for(int i=start;i<Samples;i++)
            local+=(after.Samples[b+i].Y-lighting.Bias)*scale-before.Samples[a+i].Y;
        local=Mathf.Clamp(local/(Samples-start),-4,4);
        float error=0;
        for(int i=start;i<Samples;i++)
        {
            var x=before.Samples[a+i];var y=after.Samples[b+i];
            error+=Mathf.Abs((y.Y-lighting.Bias)*scale-x.Y-local)+
                .8f*Mathf.Abs(y.RedMinusBlue-x.RedMinusBlue-lighting.ColorBias);
        }
        return error/(Samples-start);
    }
}
