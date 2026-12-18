#if UNITY_EDITOR || !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

// Past edits propose board-relative corrections. Only current camera observations
// decide whether a proposal belongs on the piano in front of the player.
internal sealed class PianoScanPrior
{
    [Serializable] sealed class Note { public int Midi; }
    [Serializable] sealed class Map { public Note[] Keys; }
    [Serializable] sealed class State { public Vector3[] corners; public Map map; }
    [Serializable] sealed class Record
    {
        public string scan,session,editUtc,phase,rating;
        public bool tracked;
        public int note,side;
        public State before,after;
    }
    readonly List<(Vector3[] first,Vector3[] last,int low,int keys)> examples=new();

    internal static PianoScanPrior Load(string folder)
    {
        var prior=new PianoScanPrior();
        if(!Directory.Exists(folder))return prior;
        try
        {
            var records=new List<Record>();
            foreach(var file in Directory.EnumerateFiles(folder,"*-confirmed.json",SearchOption.AllDirectories))
            {
                try
                {
                    var r=JsonUtility.FromJson<Record>(File.ReadAllText(file));
                    if(r!=null && r.tracked && r.phase=="confirmed" && r.rating=="accepted" &&
                       ((r.note==60 && r.side==0) || (r.note==61 && r.side==3)))records.Add(r);
                }
                catch(ArgumentException){} catch(IOException){}
            }
            foreach(var pass in records.GroupBy(r=>(r.scan,r.session)))
            {
                var first=pass.Where(r=>r.note==60).OrderBy(r=>r.editUtc,StringComparer.Ordinal).FirstOrDefault();
                var last=pass.Where(r=>r.note==61).OrderByDescending(r=>r.editUtc,StringComparer.Ordinal).FirstOrDefault();
                var keys=last?.after?.map?.Keys;
                if(first?.before?.corners?.Length!=4 || last?.after?.corners?.Length!=4 || keys==null || keys.Length==0 ||
                    keys[0]==null || string.CompareOrdinal(first.editUtc,last.editUtc)>0)continue;
                prior.examples.Add((first.before.corners,last.after.corners,keys[0].Midi,keys.Length));
            }
        }
        catch(IOException){} catch(UnauthorizedAccessException){}
        return prior;
    }

    static Quaternion Axes(Vector3[] c)=>Quaternion.LookRotation(c[3]-c[0],Vector3.Cross(c[3]-c[0],c[1]-c[0]));
    internal int Count=>examples.Count;
    internal Vector3[] Select(PianoSweep.Placement board,
        List<(PianoCameraView view,KeyNetLayout.Result detection,double time)> history,
        Func<Vector3[],bool> centreAgrees=null)
    {
        var seed=board.Corners;
        if(examples.Count==0 || history.Count<2)return seed;
        var checks=new List<(PianoCameraView camera, List<(float u,int rail,Vector2 pixel)> marks)>();
        foreach(var sample in history)
        {
            var marks=new List<(float,int,Vector2)>();
            for(int rail=0;rail<=1;rail++)
            {
                var gaps=rail==0?sample.detection.FrontGaps:sample.detection.BackGaps;
                if(gaps==null || gaps.Length==0)continue;
                for(int slot=1;slot<board.WhiteCount;slot++)
                {
                    float u=(float)slot/board.WhiteCount;
                    var point=seed[0]+(seed[1]-seed[0])*u+(seed[3]-seed[0])*rail;
                    var p=sample.view.Project(point);
                    if(!sample.view.Contains(p))continue;
                    float radius=.42f*Vector2.Distance(p,sample.view.Project(point+(seed[1]-seed[0])/board.WhiteCount));
                    float nearest=Mathf.Min(14,radius); Vector2 match=default; bool found=false;
                    foreach(var gap in gaps){float d=Vector2.Distance(p,gap);if(d<nearest){nearest=d;match=gap;found=true;}}
                    if(found)marks.Add((u,rail,match));
                }
            }
            if(marks.Count>=5)checks.Add((sample.view,marks));
        }
        float Error(int i,Vector3[] c)
        {
            var check=checks[i];float sum=0;
            foreach(var m in check.marks)
                sum+=Mathf.Min(12,Vector2.Distance(m.pixel,check.camera.Project(c[0]+(c[1]-c[0])*m.u+(c[3]-c[0])*m.rail)));
            return sum/check.marks.Count;
        }
        if(checks.Count<2)return seed;
        float[] baseline=new float[checks.Count];
        for(int i=0;i<checks.Count;i++)baseline[i]=Error(i,seed);
        float best=.10f;
        Vector3[] chosen=seed;
        foreach(var example in examples)
        {
            var first=example.first;var last=example.last;
            int high=example.low+example.keys-1,whites=0;
            for(int n=example.low;n<=high;n++){int pc=n%12;if(pc!=1&&pc!=3&&pc!=6&&pc!=8&&pc!=10)whites++;}
            if(example.low!=board.Lowest || whites!=board.WhiteCount)continue;
            if(Mathf.Abs((last[1]-last[0]).magnitude/(seed[1]-seed[0]).magnitude-1)>.06f ||
               Mathf.Abs((last[3]-last[0]).magnitude/(seed[3]-seed[0]).magnitude-1)>.18f)continue;
            if(Vector3.Cross(first[1]-first[0],first[3]-first[0]).sqrMagnitude<.0001f)continue;
            var rotate=Axes(seed)*Quaternion.Inverse(Axes(first));
            // Transfer the rotation and size separately to preserve a rectangular bed.
            var turn=rotate*Axes(last)*Quaternion.Inverse(Axes(first))*Quaternion.Inverse(rotate);
            Vector3 pivot=(seed[0]+seed[2])*.5f;
            Vector3 shift=rotate*((last[0]+last[2]-first[0]-first[2])*.5f);
            var across=seed[1]-seed[0]; var back=seed[3]-seed[0];
            float widthRatio=(last[1]-last[0]).magnitude/(first[1]-first[0]).magnitude;
            float depthRatio=(last[3]-last[0]).magnitude/(first[3]-first[0]).magnitude;
            Vector3 Corner(int j,float t)=>pivot+t*shift+Quaternion.Slerp(Quaternion.identity,turn,t)*
                (across*((j==1 || j==2)?.5f:-.5f)*Mathf.Lerp(1,widthRatio,t)+
                 back*(j>=2?.5f:-.5f)*Mathf.Lerp(1,depthRatio,t));
            var target=new Vector3[4];
            for(int j=0;j<4;j++)target[j]=Corner(j,1);
            if(Enumerable.Range(0,4).Any(j=>Vector3.Distance(seed[j],target[j])>.045f))continue;
            foreach(float t in new[]{.25f,.5f,1f})
            {
                var c=new Vector3[4];
                for(int j=0;j<4;j++)c[j]=Corner(j,t);
                if(centreAgrees!=null && !centreAgrees(c))continue;
                float gain=0,worst=0;Vector3? good=null;bool separate=false;
                for(int i=0;i<checks.Count;i++)
                {
                    float improvement=baseline[i]-Error(i,c);
                    worst=Mathf.Min(worst,improvement);gain+=improvement;
                    if(improvement<.08f)continue;
                    var eye=checks[i].camera.Origin;
                    if(!good.HasValue)good=eye;
                    else if(Vector3.Distance(eye,good.Value)>.03f)separate=true;
                }
                gain/=checks.Count;
                if(separate && worst>=-.35f && gain>best){best=gain;chosen=c;}
            }
        }
        return chosen;
    }
}
#endif
