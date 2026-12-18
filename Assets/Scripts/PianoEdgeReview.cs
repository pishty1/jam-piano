#if UNITY_EDITOR || !UNITY_5_3_OR_NEWER
using System;
using System.IO;
using UnityEngine;

// Commands arrive over the already authorized USB debugging connection. Coordinates
// stay relative to the keyboard anchor as the player moves around the instrument.
internal sealed class PianoEdgeReview
{
    internal static readonly string[] Names = {"front","right","back","left"};
    internal Vector3[] Points { get; private set; }
    internal int Focus { get; private set; } = 1;
    internal int Locks { get; private set; }
    internal bool Complete => (Locks & 5)==5 || (Locks & 10)==10;
    internal bool Offer { get; private set; }
    internal bool Reviewing => Points!=null && !Complete;
    internal bool Locked(int edge) => (Locks & (1<<edge))!=0;

    [Serializable] internal class Command
    {
        public string id, session, op, edge;
        public int revision;
        public float x,y,z,degrees;
        public long expires;
    }
    [Serializable] internal class Reply
    {
        public string id, session, state, edge, error;
        public int revision, locks;
        public Vector3[] corners;
    }

    readonly string folder;
    string session;
    internal string Session=>session;
    internal string LastOperation {get;private set;}
    int revision;
    double nextPoll;

    internal PianoEdgeReview(string path)
    {
        folder=Path.Combine(path,"EdgeReview");
        Directory.CreateDirectory(folder);
        Reset();
    }
    internal void Reset()
    {
        Points=null; Locks=0; Focus=1; revision=0; Offer=true;
        session=Guid.NewGuid().ToString("N");
    }

    internal void Poll(Vector3[] live, Func<Vector3[],bool> place)
    {
        double now=Time.realtimeSinceStartupAsDouble;
        if(now<nextPoll)return;
        nextPoll=now+.2;
        foreach(var path in Directory.GetFiles(folder,"*.cmd"))
        {
            string id=Path.GetFileNameWithoutExtension(path);
            if(!Guid.TryParseExact(id,"N",out _))continue;
            string error=null;
            try {
                var cmd=JsonUtility.FromJson<Command>(File.ReadAllText(path));
                if(cmd==null || cmd.id!=id || DateTimeOffset.UtcNow.ToUnixTimeSeconds()>cmd.expires)
                    error="Request expired. Read status and retry.";
                else if(cmd.op!="status")
                {
                    if(live==null)error="Finish the automatic scan and return to free play.";
                    else if(cmd.session!=session || cmd.revision!=revision)error="Placement changed. Read status and retry.";
                    else {error=Apply(cmd,live,place); if(error==null){revision++;LastOperation=cmd.op;}}
                }
            } catch(Exception ex){error=ex.Message;}
            File.Delete(path);
            var reply=new Reply{id=id,session=session,revision=revision,locks=Locks,
                state=live==null?"waiting":Complete?"locked":Reviewing?"review":"automatic",
                edge=Names[Focus],error=error,corners=Points??live};
            var output=Path.Combine(folder,id+".reply");
            File.WriteAllText(output+".tmp",JsonUtility.ToJson(reply));
            File.Move(output+".tmp",output);
        }
    }

    internal string Apply(Command c,Vector3[] live,Func<Vector3[],bool> place)
    {
        if(c.op=="auto"){Offer=false;Points=null;Locks=0;Focus=1;return null;}
        int edge=Array.IndexOf(Names,c.edge);
        if(edge<0 && !(c.op=="move" && c.edge=="all"))return "Choose a keyboard edge.";
        var old=Points??live;
        var next=(Vector3[])old.Clone();
        if(c.op=="show" || c.op=="lock" || c.op=="unlock")
        {
            if(!place(next))return "This fit cannot be displayed.";
            Points=next;Focus=edge;
            if(c.op=="lock") {
                Locks|=1<<edge;
                if(!Complete && !Locked((edge+2)%4))Focus=(edge+2)%4;
            }
            if(c.op=="unlock")Locks&=~(1<<edge);
            return null;
        }

        Vector3 right=(old[1]-old[0]).normalized;
        Vector3 up=Vector3.Cross(old[3]-old[0],right).normalized;
        Vector3 back=Vector3.Cross(right,up);
        if(c.op=="move")
        {
            var shift=(right*c.x+up*c.y+back*c.z)*.001f;
            if(!(shift.magnitude<=.05f))return "Keep each adjustment within 50 mm.";
            if(edge>=0 && Mathf.Abs(Vector3.Dot(shift,(old[(edge+1)%4]-old[edge]).normalized))>.0002f)
                return "Move across this edge or tilt it. Use move all for a sideways shift.";
            for(int i=0;i<4;i++)if(edge<0 || i==edge || i==(edge+1)%4)next[i]+=shift;
        }
        else if(c.op=="tilt")
        {
            if(!(Mathf.Abs(c.degrees)<=10))return "Keep each tilt within 10 degrees.";
            var q=Quaternion.AngleAxis(c.degrees,old[(edge+1)%4]-old[edge]);
            for(int i=0;i<4;i++)if(i!=edge && i!=(edge+1)%4)next[i]=old[edge]+q*(old[i]-old[edge]);
        }
        else return "Unknown edge command.";
        for(int i=0;i<4;i++)
            if((Locked(i)||Locked((i+3)%4)) && Vector3.Distance(old[i],next[i])>.000001f)
                return "This would move a confirmed edge. Unlock it first.";
        if(Vector3.Dot(next[1]-next[0],right)<.05f || Vector3.Dot(next[3]-next[0],back)<.04f || !place(next))
            return "Adjustment exceeds the keyboard geometry.";
        Points=next;
        if(edge>=0)Focus=edge;
        return null;
    }
}
#endif
