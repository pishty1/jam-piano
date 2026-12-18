using System;
using System.Collections.Generic;
using UnityEngine;

// A real groove has one lateral coordinate at the white-key surface. Back-project
// it onto a floating plane and its apparent coordinate changes with camera position.
// Intersect those sightlines, then test the inferred height on a third exposure.
internal sealed class PianoSurfaceHeight
{
    sealed class View
    {
        public Vector3 Eye;
        public DateTime Time;
        public float EyeAcross, EyeHeight, LipHeight;
        public float[] Groove, PixelsPerMetre, Lip, Ratio;
        public float Slope(int slot) => (EyeAcross-Groove[slot])/EyeHeight;
    }

    readonly List<View> views=new List<View>(10);
    readonly float[] scratch;
    readonly int count;
    readonly float pitch;
    readonly Func<float,float,Vector3> chart;
    Vector3 origin,step,depth;
    internal PianoSurfaceHeight(int whites,float pitch)
    {
        count=whites;
        this.pitch=pitch;
        scratch=new float[count];
        chart=(x,z)=>origin+x*step+z*depth;
    }
    internal void Reset() => views.Clear();

    internal bool NeedsView(PianoCameraFrame frame)
    {
        views.RemoveAll(v=>(frame.Timestamp-v.Time).TotalSeconds>60 || frame.Timestamp<v.Time);
        // Repeated exposures while stationary add no depth evidence.
        foreach(var v in views)if((frame.Origin-v.Eye).sqrMagnitude<.045f*.045f)return false;
        return true;
    }

    internal bool Observe(PianoCameraFrame frame, Vector3[] board,float[] seeds,bool[] excluded,out float height, float lipHeight=float.NaN,float[] lip=null,float[] ratio=null)
    {
        height=0;
        origin=board[0];step=(board[1]-origin)/count;depth=board[3]-origin;
        var across=step.normalized;
        var up=Vector3.Cross(depth,across).normalized;
        var back=Vector3.Cross(across,up);
        var eye=frame.Origin-origin;
        var elevation=Vector3.Dot(eye,up);
        if(elevation<.08f || elevation>1.8f)return false;
        var fresh=new View {Eye=frame.Origin,Time=frame.Timestamp,EyeHeight=elevation,LipHeight=lipHeight,
            EyeAcross=Vector3.Dot(eye,across)-Vector3.Dot(eye,back)*Vector3.Dot(depth,across)/Vector3.Dot(depth,back),
            Lip=(float[])lip?.Clone(),Ratio=(float[])ratio?.Clone(),
            Groove=new float[count],PixelsPerMetre=new float[count]};
        int visible=0;
        for(int slot=1;slot<count;slot++)
        {
            if(excluded!=null && excluded[slot])continue;
            // Work only on exposed white tops. A dark groove must have bright
            // material on both sides and persist along the front part of the key.
            var mid=frame.Project(chart(seeds[slot],.16f));
            if(!frame.View.Contains(mid))continue;
            if(!PianoKeyboardSpanFit.ReadGroove(frame,chart,seeds[slot],.46f,out float x,out float scale))continue;
            fresh.Groove[slot]=x*pitch;
            fresh.PixelsPerMetre[slot]=scale/pitch;
            visible++;
        }
        if(visible<4)return false;
        // The fresh view can veto a training proposal. It never contributes to its value.
        var votes=new List<float>();
        for(int a=0;a<views.Count;a++)for(int b=a+1;b<views.Count;b++)
        {
            View left=views[a],right=views[b];
            if(RailHeight(left,right,fresh,out var intersection))votes.Add(intersection);
            // Front lips give a precise candidate when their signed offsets repeat.
            // The same groove must also triangulate at this height on a translated
            // camera pair, so a front/back error alone cannot lift the keyboard.
            float rail=(left.LipHeight+right.LipHeight)*.5f;
            if(Mathf.Abs(rail)>=.004f && Mathf.Abs(rail)<=.035f &&
                Mathf.Abs(left.LipHeight-right.LipHeight)<=.004f && LipSupports(fresh,rail) &&
                (GroovesSupport(left,right,rail) || GroovesSupport(left,fresh,rail) || GroovesSupport(right,fresh,rail)))
                votes.Add(rail);
            if(!Estimate(left,right,out var candidate))continue;
            bool confirmed=Confirms(left,fresh,candidate) && Confirms(right,fresh,candidate);
            // With a short camera baseline, the held-out seams can lack enough
            // parallax to measure height. The independent front lip is then an
            // additional witness on all three exposures.
            if(!confirmed && !(LipSupports(left,candidate) && LipSupports(right,candidate) &&
                LipSupports(fresh,candidate) && (Confirms(left,fresh,candidate) || Confirms(right,fresh,candidate))))continue;
            if(!float.IsNaN(lipHeight) && !LipSupports(fresh,candidate))continue;
            votes.Add(candidate);
        }
        if(views.Count==10)views.RemoveAt(0);
        views.Add(fresh);
        if(votes.Count==0)return false;
        votes.Sort();
        height=votes[votes.Count/2];
        if(votes[votes.Count-1]-votes[0]>.005f)return false;
        return true;
    }

    // At each lip, the measured displacement along the plane normal is
    // h + ratio * frontDepthError. Different elevations separate these terms.
    bool RailHeight(View a,View b,View fresh,out float h)
    {
        h=0;
        if(fresh.Ratio==null || a.Ratio==null || b.Ratio==null)return false;
        int n=0,first=-1,last=-1;
        for(int s=0;s<count;s+=2)
        {
            float ka=a.Ratio[s],kb=b.Ratio[s],kc=fresh.Ratio[s];
            if(ka==0 || kb==0 || kc==0 || Mathf.Abs(ka-kb)<.32f)continue;
            float depthOffset=(a.Lip[s]-b.Lip[s])/(ka-kb);
            float height=a.Lip[s]-ka*depthOffset;
            // Hold the front fixed. Defer substantial fore/aft shifts to the full pose solver.
            if(Mathf.Abs(depthOffset)>.003f || Mathf.Abs(fresh.Lip[s]-height-kc*depthOffset)>.0035f)continue;
            if(first<0)first=s;
            last=s;scratch[n++]=height;
        }
        if(n<4 || last-first<6)return false;
        Array.Sort(scratch,0,n);h=(scratch[n/2]+scratch[(n-1)/2])*.5f;
        if(Mathf.Abs(h)<.003f || Mathf.Abs(h)>.035f || !LipSupports(fresh,h) ||
            !LipSupports(a,h) || !LipSupports(b,h)) return false;
        int agree=0;
        for(int i=0;i<n;i++)if(Mathf.Abs(scratch[i]-h)<.0025f)agree++;
        return agree>=4 && agree*4>=3*n;
    }

    static bool LipSupports(View view,float height)
    {
        float error=Mathf.Abs(view.LipHeight-height);
        return error<=.004f && error+.0015f<Mathf.Abs(view.LipHeight);
    }

    bool Estimate(View a,View b,out float h)
    {
        h=0;int n=0,first=-1,last=-1;
        for(int s=1;s<count;s++)
        {
            if(a.PixelsPerMetre[s]==0 || b.PixelsPerMetre[s]==0)continue;
            float separation=a.Slope(s)-b.Slope(s);
            if(Mathf.Abs(separation)<.22f)continue;
            if(first<0)first=s;
            last=s;
            scratch[n++]=(b.Groove[s]-a.Groove[s])/separation;
        }
        if(n<4 || last-first<6)return false;
        Array.Sort(scratch,0,n);h=(scratch[(n-1)/2]+scratch[n/2])*.5f;
        if(Mathf.Abs(h)<.002f || Mathf.Abs(h)>.035f)return false;
        // Reject incompatible heights, including a markedly tilted plane.
        int agree=0;
        for(int i=0;i<n;i++)if(Mathf.Abs(scratch[i]-h)<.0025f)agree++;
        return agree>=4 && agree*3>=n*2;
    }

    // Test a height already measured at the front. A seed can select the adjacent
    // groove across a wide lean. Distance to the periodic seam lattice avoids
    // turning that one-key ambiguity into a false depth estimate.
    bool GroovesSupport(View a,View b,float height)
    {
        int seen=0,good=0,first=-1,last=-1;
        for(int s=1;s<count;s++)
        {
            if(a.PixelsPerMetre[s]==0 || b.PixelsPerMetre[s]==0)continue;
            float motion=height*(a.Slope(s)-b.Slope(s));
            float scale=b.PixelsPerMetre[s];
            if(Mathf.Abs(motion)*scale<1.6f)continue;
            float drift=b.Groove[s]-a.Groove[s];
            float before=Mathf.Abs(drift-pitch*Mathf.Round(drift/pitch))*scale;
            float residual=drift-motion;
            float after=Mathf.Abs(residual-pitch*Mathf.Round(residual/pitch))*scale;
            seen++;
            if(after>4f || after>before*.58f || after+1f>=before)continue;
            if(first<0)first=s;
            last=s;good++;
        }
        return good>=5 && last-first>=6 && good*5>=seen*3;
    }

    bool Confirms(View train,View fresh,float h)
    {
        int seen=0,good=0,first=-1,last=-1;
        for(int s=1;s<count;s++)
        {
            if(train.PixelsPerMetre[s]==0 || fresh.PixelsPerMetre[s]==0)continue;
            float separation=train.Slope(s)-fresh.Slope(s);
            if(Mathf.Abs(separation)<.09f)continue;
            float drift=fresh.Groove[s]-train.Groove[s];
            float scale=fresh.PixelsPerMetre[s];
            float error=Mathf.Abs(drift-h*separation)*scale;
            seen++;
            if(error>2.5f || error+.5f>=Mathf.Abs(drift)*scale)continue;
            if(first<0)first=s;
            last=s;good++;
        }
        return good>=4 && last-first>=6 && good*3>=seen*2;
    }
}
