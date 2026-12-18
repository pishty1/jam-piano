using System;

// Estimate a tonal centre from recent attacks. Modes sharing the same pitch
// collection need tonic evidence before they can be distinguished.
internal sealed class PianoScaleListener
{
    private static readonly int[][] Degrees={
        new[]{0,2,4,5,7,9,11}, new[]{0,2,3,5,7,8,10}, new[]{0,2,3,5,7,8,11},
        new[]{0,2,3,5,7,9,10}, new[]{0,2,4,5,7,9,10}
    };
    private readonly float[] counts=new float[12];
    private int first=-1;
    private float last;
    internal int Mode {get;private set;}=-1;
    internal int Root {get;private set;}=-1;

    internal void Reset()
    {
        Array.Clear(counts,0,12);
        first=Mode=Root=-1;
    }

    internal void Press(int midi,float now)
    {
        if(first<0 || now-last>12){Reset();first=midi%12;}
        float decay=.94f*(float)Math.Exp(-Math.Max(0,now-last)/12);
        last=now;
        int pitch=midi%12;
        for(int i=0;i<12;i++)counts[i]*=decay;
        counts[pitch]+=1;
        float total=0;
        int distinct=0;
        foreach(float weight in counts){total+=weight;if(weight>.20f)distinct++;}
        if(distinct<5){Mode=Root=-1;return;}
        float best=float.MinValue,second=float.MinValue,coverage=0;
        int mode=-1,root=-1;
        for(int m=0;m<Degrees.Length;m++)
            for(int r=0;r<12;r++)
            {
                float inside=0;
                foreach(int interval in Degrees[m])inside+=counts[(r+interval)%12];
                float tonic=counts[r]/total;
                float score=inside/total+.17f*tonic+.025f*counts[(r+7)%12]/total+
                    (r==first?.022f:0)+(r==pitch?.009f:0)+(Mode==m && Root==r?.008f:0);
                if(score>best){second=best;best=score;coverage=inside/total;mode=m;root=r;}
                else second=Math.Max(second,score);
            }
        if(coverage>.91f && best-second>.005f){Mode=mode;Root=root;}
        else if(coverage<.86f || mode!=Mode || root!=Root){Mode=Root=-1;}
    }
}
