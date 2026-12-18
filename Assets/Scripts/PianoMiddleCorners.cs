using System;
using UnityEngine;

internal sealed class PianoMiddleCorners
{
    internal const float Step=.001f;
    static readonly int[] Notes={50,52,53,55,57,59,62};

    [Serializable] internal sealed class Edge
    {
        public int note,side;
        public float frontInset;
        public bool checkOnly;
        public Vector2 uv;
        public Vector3 a,b,predictedA,predictedB,acceptedA,acceptedB;
    }
    readonly System.Collections.Generic.List<Edge> edges=new();
    readonly Transform root;
    readonly LineRenderer border;
    readonly LineRenderer[] arrows=new LineRenderer[6];
    readonly LineRenderer[] heads=new LineRenderer[6];
    readonly TextMesh next;
    Vector3[] bed;
    Vector3 right,up,back,nudge,origin,span,depthAxis;
    int current;
    internal Edge CurrentEdge=>edges[current];
    internal Edge LastAccepted=>current>0?edges[current-1]:null;
    internal Vector3 RenderedCorner(PianoOverlay overlay)=>AtWidth?overlay.BlackFrontRight(61):AtTip?overlay.BlackTip(61):overlay.WhiteCorner(edges[current].note,current==2 || current==3,edges[current].side==1);
    internal void StartAtRendered(Vector3 local)
    {
        var edge=edges[current];
        if(current<6)
        {
            // Recover the map coordinates of the actual rendered vertex. Front
            // bevel inset is metric and must not scale when key depth changes.
            var longitudinal=Vector3.ProjectOnPlane(depthAxis,span.normalized);
            edge.frontInset=edge.side==0?PianoKeySurface.WhiteFrontInset:0;
            var relative=local-origin-longitudinal.normalized*edge.frontInset;
            float v=Vector3.Dot(relative,longitudinal)/longitudinal.sqrMagnitude;
            edge.uv=new Vector2(Vector3.Dot(relative-v*depthAxis,span)/span.sqrMagnitude,v);
        }
        edge.predictedA=edge.predictedB=local;
        nudge=Vector3.zero;
    }
    internal bool Checking=>current>=3 && current<=5;
    internal bool AtWidth=>current==7;
    internal Vector3 RightFront=>edges[2].acceptedA;

    internal int Pass {get;private set;}=1;
    internal bool AtTip=>current==6;
    internal string Score {get;private set;}
    float previousMean=-1;
    internal Vector3 Target=>edges[current].predictedA+nudge;
    internal void ResetHistory(){previousMean=-1;Pass=1;}
    internal void Remember()
    {
        float mean=0;
        int editedTargets=0;
        foreach(var e in edges)
        {
            if(e.checkOnly)continue;
            mean+=Vector3.Distance(e.acceptedA,e.predictedA)*1000;
            editedTargets++;
        }
        mean/=editedTargets;
        Score=$"Mean edit {mean:F1} mm"+(previousMean<0?"":$" · last {previousMean:F1}");
        previousMean=mean;
        Pass++;
    }
    internal bool Active=>root.gameObject.activeSelf;
    internal string Cue {get;private set;}
    static readonly string[] Prompts={"Middle C · front left","Middle C · back left","Highest white key · front right",
        "Right end · back corner","Left end · front corner","Left end · back corner"};
    internal string Title=>(AtWidth?"C♯4 · width":AtTip?"C♯4 · black key tip":Prompts[current])+"  "+(current+1)+"/8";
    internal PianoMiddleCorners(Transform parent, Material ink)
    {
        root = new GameObject("Middle C corner controls").transform;
        root.SetParent(parent,false);
        border=QuestPianoApp.Line(root,ink,.0025f,Color.cyan,false);
        border.positionCount=5;
        for(int i=0;i<arrows.Length;i++)
        {
            Color color=i<2 ? Color.cyan : i<4 ? new Color(1,.72f,.23f) : new Color(.68f,.49f,1);
            var shaft=arrows[i]=QuestPianoApp.Line(root,ink,.003f,color,false);
            shaft.positionCount=2;
            var head=heads[i]=QuestPianoApp.Line(root,ink,.003f,color,false);
            head.positionCount=3;
            head.numCornerVertices=3;
        }
        next=QuestPianoApp.Label(root,"Next",.008f,Color.white,TextAnchor.MiddleCenter);
        Hide();
    }

    internal void Hide() => root.gameObject.SetActive(false);

    internal bool Begin(Vector3[] basis,PianoSegmenter.Result map)
    {
        var c=Array.Find(map.Keys,k=>k.Midi==60);
        if(c==null)return false;
        bed=(Vector3[])basis.Clone();
        Vector3 across=bed[1]-bed[0], depth=bed[3]-bed[0];
        right=across.normalized;
        up=Vector3.Cross(depth,right).normalized;
        back=Vector3.Cross(right,up);
        edges.Clear();
        var bass=Array.Find(map.Keys,k=>!k.IsBlack);
        var treble=Array.FindLast(map.Keys,k=>!k.IsBlack);
        void Pair(int note,float x)
        {
            for(int end=0;end<2;end++)
            {
                var point=bed[0]+x*across+end*depth;
                edges.Add(new Edge{note=note,side=end,uv=new Vector2(x,end),a=point,b=point});
            }
        }
        Pair(60,c.Polygon[0].x);
        Pair(treble.Midi,1);
        Pair(bass.Midi,0);
        var sharp=Array.Find(map.Keys,k=>k.Midi==61 && k.IsBlack);
        if(sharp==null)return false;
        var uv=(sharp.Polygon[0]+sharp.Polygon[1])*.5f;
        var tipPoint=bed[0]+uv.x*across+uv.y*depth+up*(sharp.MeasuredHeight>0?sharp.MeasuredHeight:PianoKeySurface.NominalBlackHeight);
        edges.Add(new Edge{note=61,side=2,uv=uv,a=tipPoint,b=tipPoint});
        var sideUV=sharp.Polygon[1];
        var sidePoint=tipPoint+across*(sideUV.x-uv.x);
        edges.Add(new Edge{note=61,side=3,uv=sideUV,a=sidePoint,b=sidePoint});
        foreach(var note in Notes)
            if(!Array.Exists(map.Keys,key=>key.Midi==note))return false;
        current=0; origin=bed[0]; span=across; depthAxis=depth;
        Predict();
        root.gameObject.SetActive(true);
        return true;
    }

    void Predict()
    {
        var edge=edges[current];
        edge.predictedA=Position(edge);

        edge.predictedB=edge.predictedA;
        nudge=Vector3.zero;
        Cue=current==2?"Place cross on the corner nearest you · A confirms":Checking?"Next confirms · B goes back":AtWidth?"Set the width · tap Next":AtTip?"Place the tip · tap Next":"Tap arrows to place the cross · Next confirms";
    }

    internal void TipMoved(Vector3 point){nudge=point-edges[current].predictedA;}

    internal bool Previous()
    {
        if(current==0)return false;
        current--;
        Predict();
        return true;
    }

    // Rotate the entire fit and its confirmed constraints in anchor space.
    internal bool Rotate(int direction,Func<Vector3[],bool> apply)
    {
        var axis=direction<2 ? up : direction<4 ? right : back;
        var q=Quaternion.AngleAxis((direction%2==0?-.25f:.25f),axis);
        var pivot=origin+(span+depthAxis)*.5f;
        Vector3 Turn(Vector3 point)=>pivot+q*(point-pivot);
        var fit=Fit();
        for(int i=0;i<fit.Length;i++)fit[i]=Turn(fit[i]);
        if(!apply(fit)){apply(Fit());return false;}
        var target=Turn(Target);
        origin=fit[0];span=fit[1]-origin;depthAxis=fit[3]-origin;
        for(int i=0;i<current;i++)
        {
            edges[i].acceptedA=Turn(edges[i].acceptedA);
            edges[i].acceptedB=Turn(edges[i].acceptedB);
        }
        right=q*right;up=q*up;back=q*back;
        nudge=target-CurrentEdge.predictedA;
        Cue=direction<2?"Turned ¼°":direction<4?"Tilted ¼°":"Rolled ¼°";
        return true;
    }

    internal bool CanMove(int note)
    {
        if(AtTip)return note==57 || note==59;
        if(AtWidth)return note==50 || note==52;
        int command=Array.IndexOf(Notes,note);
        return current<3 && command>=0 && command<6;
    }

    internal bool Move(int note)
    {
        int command=Array.IndexOf(Notes,note);
        if(current>=3 || command<0 || command>=6)return false;
        Vector3 axis=command<2?right:command<4?up:back;
        nudge+=axis*((command==0 || command==3 || command==4)?-Step:Step);
        Cue=current==2?"Middle C locked · Next sets span":"Moved 1 mm · Next confirms";
        UpdatePrediction(current+1,true);
        nudge=Position(edges[current])-edges[current].predictedA;
        return true;
    }

    internal bool Accept(bool keepPreview=false)
    {
        var edge=edges[current];
        edge.checkOnly=Checking;
        edge.acceptedA=edge.predictedA+nudge;
        edge.acceptedB=edge.predictedB+nudge;
        current++;
        if(current<=3)UpdatePrediction(current,false);
        if(current==edges.Count)return true;
        Predict();
        return false;
    }

    Vector3 Position(Edge e)=>origin+span*e.uv.x+depthAxis*e.uv.y+
        Vector3.ProjectOnPlane(depthAxis,span.normalized).normalized*e.frontInset;

    void UpdatePrediction(int observed,bool preview)
    {
        Vector3 Point(int i)=>preview && i==current?Target:edges[i].acceptedA;
        var front=edges[0];
        if(observed==1){origin+=Point(0)-Position(front);return;}
        var rear=edges[1];
        var chord=Point(1)-Point(0);
        float length=chord.magnitude;
        if(length<.03f)return;
        var axis=chord/length;
        float du=rear.uv.x-front.uv.x, dv=rear.uv.y-front.uv.y;
        if(dv<.2f)return;
        var width=span.magnitude;
        var outward=Vector3.ProjectOnPlane(span,axis).normalized;
        if(observed==3)
        {
            // The third anchor can turn about the C4 chord and select the pitch.
            // Its displacement along the already measured depth is constrained.
            var end=edges[2];
            var fraction=(end.uv.y-front.uv.y)/dv;
            var along=end.uv.x-front.uv.x-fraction*du;
            var lateral=Vector3.ProjectOnPlane(Point(2)-Point(0),axis);
            if(along<=.05f || Vector3.Dot(lateral,outward)<=0)return;
            outward=lateral.normalized;
            // If the measured C4 side has a small lateral offset, the across
            // direction itself has a component along the front-to-back chord.
            for(int i=0;i<4;i++)
            {
                float cosine=du*width/length;
                if(Mathf.Abs(cosine)>=.9f)return;
                width=lateral.magnitude/(along*Mathf.Sqrt(1-cosine*cosine));
            }
        }
        float dot=du*width/length;
        if(Mathf.Abs(dot)>=.9f || width<.02f || width>3)return;
        var across=width*(axis*dot+outward*Mathf.Sqrt(1-dot*dot));
        var longitudinal=chord-du*across;
        float depth=(longitudinal.magnitude+front.frontInset-rear.frontInset)/dv;
        if(depth<=.035f || depth>=.5f)return;
        span=across;
        depthAxis=longitudinal.normalized*depth;
        origin+=Point(0)-Position(front);
    }

    internal void RejectMove(Vector3[] prior,Vector3 previousTarget)
    {
        origin=prior[0];span=prior[1]-origin;depthAxis=prior[3]-origin;
        nudge=previousTarget-edges[current].predictedA;
        Cue="Shape limit · try a smaller correction";
    }

    internal void RetryLast(){current=edges.Count-1;Cue="Check last corner · tap Next to retry";}

    internal void Draw(Transform anchor,PianoOverlay overlay)
    {
        var point=anchor.InverseTransformPoint(RenderedCorner(overlay));
        border.SetPosition(0,anchor.TransformPoint(point-right*.006f));
        border.SetPosition(1,anchor.TransformPoint(point+right*.006f));
        border.SetPosition(2,anchor.TransformPoint(point));
        border.SetPosition(3,anchor.TransformPoint(point-back*.006f));
        border.SetPosition(4,anchor.TransformPoint(point+back*.006f));
        var surfaceUp=overlay.KeybedNormal;
        var surfaceBack=overlay.KeybedBack;
        var surfaceRight=Vector3.Cross(surfaceUp,surfaceBack);
        Vector3 KeyCenter(int note)=>
            (overlay.WhiteCorner(note,false,false)+overlay.WhiteCorner(note,true,false))*.5f
            +surfaceBack*.015f;
        next.transform.SetPositionAndRotation(KeyCenter(Notes[6])+surfaceUp*.004f,
            Quaternion.LookRotation(-surfaceUp,surfaceBack));
        for(int i=0;i<arrows.Length;i++)
        {
            var shaft=arrows[i];
            var head=heads[i];
            shaft.enabled=head.enabled=CanMove(Notes[i]);
            if(!shaft.enabled)continue;
            var axis=i<2?surfaceRight:i<4?surfaceUp:surfaceBack;
            var direction=(i==0 || i==3 || i==4)?-axis:axis;
            var wing=i<2?surfaceBack:surfaceRight;
            var center=KeyCenter(Notes[i])+surfaceUp*(i==2 || i==3?.017f:.006f);
            var tip=center+direction*.010f;
            var shoulder=tip-direction*.006f;
            shaft.SetPosition(0,center-direction*.010f);
            shaft.SetPosition(1,tip);
            head.SetPosition(0,shoulder+wing*.005f);
            head.SetPosition(1,tip);
            head.SetPosition(2,shoulder-wing*.005f);
        }
    }

    internal int Hit(Ray ray)
    {
        if(!Active) return -1;
        int note=-1;
        float best=.012f*.012f;
        void Consider(Vector3 point,int command)
        {
            float distance=Vector3.Dot(point-ray.origin,ray.direction);
            if(distance<=0) return;
            float miss=(ray.GetPoint(distance)-point).sqrMagnitude;
            if(miss>=best) return;
            best=miss; note=command;
        }
        Consider(next.transform.position,Notes[6]);
        for(int i=0;i<arrows.Length;i++)
            if(arrows[i].enabled && CanMove(Notes[i]))
                Consider((arrows[i].GetPosition(0)+arrows[i].GetPosition(1))*.5f,Notes[i]);
        return note;
    }

    internal Vector3[] Fit()=>new[]{origin,origin+span,origin+span+depthAxis,origin+depthAxis};
}
