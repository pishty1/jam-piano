using System;

// Keep exact octaves so an inversion has a visible path even if the chord name stays the same.
internal sealed class PianoVoiceLeading
{
    internal readonly bool[] Held=new bool[128];
    internal readonly int[] Destination=new int[128];
    internal readonly bool[] Arrival=new bool[128];
    readonly bool[] candidate=new bool[128], previous=new bool[128], used=new bool[128];
    float changedAt,lastHarmony,transition;
    bool hasPrevious;
    int previousRoot=-1,previousClasses;
    internal enum Release { None, Dominant, Suspension }
    internal Release Resolution { get; private set; }

    // Classify the change in local harmony without assuming a global key.
    private Release Resolve(int root,int classes)
    {
        if(root<0 || previousRoot<0)return Release.None;
        bool Has(int mask,int r,int step)=>(mask & (1<<((r+step)%12)))!=0;
        bool third=Has(classes,root,3)||Has(classes,root,4);
        if(!third || !Has(classes,root,7))return Release.None;
        if((root+12-previousRoot)%12==5 && Has(previousClasses,previousRoot,4) &&
            Has(previousClasses,previousRoot,10))return Release.Dominant;
        if(root==previousRoot && !Has(previousClasses,root,3) && !Has(previousClasses,root,4) &&
            Has(previousClasses,root,7) && (Has(previousClasses,root,2)||Has(previousClasses,root,5)))
            return Release.Suspension;
        return Release.None;
    }
    internal float Progress(float now)=>Math.Clamp((now-transition)/1.5f,0,1);

    internal void Reset()
    {
        hasPrevious=false;
        Resolution=Release.None;
        Array.Clear(candidate,0,128);
        Array.Fill(Destination,-1);
        Array.Clear(Arrival,0,128);
    }

    internal void Observe(float now,bool chord,int root=-1)
    {
        if(hasPrevious && now-lastHarmony>1.2f){hasPrevious=false;Resolution=Release.None;}
        if(chord)lastHarmony=now;
        bool changed=false;
        for(int n=0;n<128;n++)if(candidate[n]!=Held[n]){changed=true;break;}
        if(changed){Array.Copy(Held,candidate,128);changedAt=now;}
        if(!chord || now-changedAt<.10f)return;
        if(hasPrevious && !changed){
            bool same=true;
            for(int n=0;n<128;n++)if(previous[n]!=candidate[n]){same=false;break;}
            if(same)return;
        }
        Array.Fill(Destination,-1);
        Array.Clear(Arrival,0,128);
        Array.Clear(used,0,128);
        if(hasPrevious){
            for(int n=0;n<128;n++)
                if(previous[n] && candidate[n]){Destination[n]=n;used[n]=true;}
            // Prefer the smallest remaining motion. Each destination has at most one source.
            for(int distance=1;distance<128;distance++){
                bool pending=false;
                for(int n=0;n<128;n++){
                    if(!previous[n] || Destination[n]>=0)continue;
                    pending=true;
                    int dest=n-distance;
                    if(dest<0 || !candidate[dest] || used[dest])dest=n+distance;
                    if(dest>=128 || !candidate[dest] || used[dest])continue;
                    Destination[n]=dest;
                    used[dest]=true;
                }
                if(!pending)break;
            }
            for(int n=0;n<128;n++)Arrival[n]=candidate[n] && Destination[n]!=n;
            transition=now;
        }
        int classes=0;
        for(int n=0;n<128;n++)if(candidate[n])classes|=1<<(n%12);
        Resolution=hasPrevious?Resolve(root,classes):Release.None;
        previousRoot=root;
        previousClasses=classes;
        Array.Copy(candidate,previous,128);
        hasPrevious=true;
    }
}
