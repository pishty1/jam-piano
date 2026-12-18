using UnityEngine;

// A small conductor and baton mark the exact point the player is comparing.
// Head direction advances the demonstration; only an explicit choice accepts a fit.
internal sealed class PianoFitGuide
{
    readonly Transform visibility;
    internal void SetStageHidden(bool hidden)
    {
        if(visibility.gameObject.activeSelf==hidden) visibility.gameObject.SetActive(!hidden);
    }
    readonly Transform root, figure, body, arm;
    readonly Transform[] shoes=new Transform[2];
    readonly Transform freeHand,batonHand;
    int animatedRun=-1;
    int lastPassCount;
    float celebrateUntil;
    readonly LineRenderer baton, ring;
    readonly Material coat, ivory, dark;
    readonly Transform progressTrack,progressFill;
    readonly TextMesh[] speech=new TextMesh[2];
    internal Transform MenuMount {get;}
    Vector3? seat;
    internal void Seat(Vector3? position){seat=position;}
    internal static readonly int[] FeedbackNotes={60,62,64,65};
    static readonly string[] Actions={"Bad","Next","Done","Good"};
    static readonly Color[] TileColors={new Color(.76f,.17f,.18f),new Color(.12f,.39f,.76f),
        new Color(.43f,.23f,.68f),new Color(.06f,.46f,.30f)};
    readonly Transform[] tiles=new Transform[4];
    readonly Material[] tileMaterials=new Material[4];
    readonly Vector2[] tileCenters=new Vector2[4];
    readonly float[] tileWidths=new float[4];
    Vector2 whiteFront, blackFront;
    float blackHeight, dwell, shownTime;
    bool anchorComparison;
    bool atBlack, hasBlack;
    internal string Direction { get; private set; }

    internal PianoFitGuide(Transform parent,Material ink)
    {
        root=new GameObject("Calibration conductor").transform;
        visibility=new GameObject("Conductor visibility").transform;
        visibility.SetParent(parent,false);
        root.SetParent(visibility,false);
        figure=new GameObject("Conductor").transform;
        figure.SetParent(root,false);
        body=new GameObject("Conductor body").transform;
        body.SetParent(figure,false);
        arm=new GameObject("Conducting arm").transform;
        arm.SetParent(body,false);
        arm.localPosition=new Vector3(.013f,.003f,0);
        MenuMount=new GameObject("Conductor choices").transform;
        MenuMount.SetParent(figure,false);
        MenuMount.localPosition=new Vector3(0,.216f,0);
        MenuMount.localScale=Vector3.one*.98f;
        coat=new Material(ink){color=new Color(.48f,.32f,.94f)};
        ivory=new Material(ink){color=new Color(1f,.85f,.57f)};
        dark=new Material(ink){color=new Color(.075f,.055f,.13f)};
        for(int i=0;i<2;i++)
        {
            float side=i==0?-1:1;
            var shoe=shoes[i]=Pivot("Shoe heel",body,new Vector3(side*.014f,-.021f,-.004f));
            shoe.localRotation=Quaternion.Euler(0,-side*10,0);
            Part("Sole",new Vector3(0,-.008f,-.008f),new Vector3(.019f,.005f,.032f),coat,shoe);
            Part("Toe",new Vector3(0,-.003f,-.011f),new Vector3(.020f,.013f,.027f),dark,shoe);
            Part("Heel",Vector3.zero,new Vector3(.015f,.018f,.016f),dark,shoe);
        }
        Part("Head",new Vector3(0,.039f,0),new Vector3(.041f,.04f,.037f),ivory);
        Part("Hat brim",new Vector3(0,.053f,0),new Vector3(.054f,.005f,.045f),dark);
        Part("Hat crown",new Vector3(0,.059f,.002f),new Vector3(.038f,.015f,.034f),coat);
        foreach(float side in new[]{-1f,1f})
            Part("Eye",new Vector3(side*.008f,.041f,-.016f),Vector3.one*.005f,dark);
        freeHand=Glove(body,new Vector3(-.034f,.005f,-.004f),-1);
        batonHand=Glove(arm,new Vector3(.021f,0,-.004f),1);
        baton=QuestPianoApp.Line(root,ink,.002f,Color.white,false);
        baton.positionCount=2;
        ring=QuestPianoApp.Line(root,ink,.0018f,new Color(1f,.78f,.25f),true);
        ring.positionCount=24;



        var bubble=GameObject.CreatePrimitive(PrimitiveType.Cube);
        bubble.name="Conductor speech";
        var hit=bubble.GetComponent<Collider>();
        hit.enabled=false;
        Object.Destroy(hit);
        bubble.transform.SetParent(figure,false);
        bubble.transform.localPosition=new Vector3(0,.089f,0);
        bubble.transform.localScale=new Vector3(.267f,.060f,.002f);
        bubble.GetComponent<Renderer>().sharedMaterial=dark;
        for(int i=0;i<speech.Length;i++)
        {
            speech[i]=QuestPianoApp.Label(figure,"",i==0?.017f:.014f,
                i==0?new Color(1f,.85f,.57f):Color.white,TextAnchor.MiddleCenter);
            speech[i].transform.localPosition=new Vector3(0,.102f-i*.025f,-.0025f);
        }
        progressTrack=ProgressStrip("Play-along note progress",figure,dark);
        progressTrack.localPosition=new Vector3(0,.057f,-.018f);
        progressTrack.localScale=new Vector3(.255f,.006f,.003f);
        progressFill=ProgressStrip("Notes played",progressTrack,ivory);
        progressTrack.gameObject.SetActive(false);
        for(int i=0;i<tiles.Length;i++) MakeTile(i,ink);
        Hide();
    }

    void MakeTile(int i,Material ink)
    {
        var tile=tiles[i]=new GameObject(Actions[i]+" key cue").transform;
        tile.SetParent(root,false);
        var face=GameObject.CreatePrimitive(PrimitiveType.Quad);
        face.transform.SetParent(tile,false);
        face.transform.localScale=new Vector3(1,1.6f,1);
        var collider=face.GetComponent<Collider>();collider.enabled=false;Object.Destroy(collider);
        tileMaterials[i]=new Material(ink){color=TileColors[i]};
        face.GetComponent<Renderer>().sharedMaterial=tileMaterials[i];
        face.GetComponent<Renderer>().sortingOrder=3;
        void Stroke(params Vector2[] pts)
        {
            for(int j=1;j<pts.Length;j++)
            {
                var segment=GameObject.CreatePrimitive(PrimitiveType.Quad);
                var hit=segment.GetComponent<Collider>();
                hit.enabled=false;Object.Destroy(hit);
                Vector2 delta=pts[j]-pts[j-1],mid=(pts[j]+pts[j-1])*.5f;
                segment.transform.SetParent(tile,false);
                segment.transform.localPosition=new Vector3(mid.x,mid.y+.27f,-.025f);
                segment.transform.localRotation=Quaternion.Euler(0,0,Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg);
                segment.transform.localScale=new Vector3(delta.magnitude+.035f,.08f,1);
                segment.GetComponent<Renderer>().sharedMaterial=ink;
                segment.GetComponent<Renderer>().sortingOrder=4;
            }
        }
        if(i==0)
        {
            Stroke(new Vector2(-.2f,-.2f),new Vector2(.2f,.2f));
            Stroke(new Vector2(-.2f,.2f),new Vector2(.2f,-.2f));
        }
        else if(i==1)Stroke(new Vector2(-.13f,.25f),new Vector2(.15f,0),new Vector2(-.13f,-.25f));
        else if(i==2)
        {
            Stroke(new Vector2(-.18f,-.25f),new Vector2(-.18f,.25f),new Vector2(.23f,.25f),
                new Vector2(.12f,.04f),new Vector2(-.18f,.04f));
        }
        else Stroke(new Vector2(-.25f,0),new Vector2(-.07f,-.19f),new Vector2(.26f,.22f));
        var label=QuestPianoApp.Label(tile,"",.25f,Color.white,TextAnchor.MiddleCenter);
        label.transform.localPosition=new Vector3(0,-.36f,-.025f);
        QuestPianoApp.Put(label,Actions[i],.89f);
        label.GetComponent<Renderer>().sortingOrder=5;
        tile.gameObject.SetActive(false);
    }

    static Transform Pivot(string name,Transform parent,Vector3 local)
    {
        var pivot=new GameObject(name).transform;
        pivot.SetParent(parent,false);pivot.localPosition=local;
        return pivot;
    }
    Transform Glove(Transform parent,Vector3 position,float side)
    {
        var hand=Pivot("Glove",parent,position);
        Part("Palm",Vector3.zero,new Vector3(.016f,.013f,.010f),ivory,hand);
        Part("Thumb",new Vector3(-side*.007f,.003f,-.003f),new Vector3(.007f,.009f,.007f),ivory,hand);
        for(int i=0;i<3;i++)
            Part("Fingertip",new Vector3(side*(i-1)*.005f,-.006f,-.001f),
                new Vector3(.006f,.010f-i*.001f,.007f),ivory,hand);
        return hand;
    }
    void MarkBeat(float beat)
    {
        freeHand.localRotation=Quaternion.Euler(-8*beat,0,-14*beat);
        for(int i=0;i<2;i++)
        {
            float side=i==0?-1:1;
            shoes[i].localRotation=Quaternion.Euler(-16*Mathf.Max(0,side*beat),-side*10,0);
        }
    }

    void Part(string name,Vector3 position,Vector3 scale,Material material,Transform pivot=null)
    {
        var obj=GameObject.CreatePrimitive(PrimitiveType.Sphere);
        obj.name=name;
        var collider=obj.GetComponent<Collider>();
        collider.enabled=false;
        Object.Destroy(collider);
        obj.transform.SetParent(pivot ? pivot : body,false);
        obj.transform.localPosition=position;
        obj.transform.localScale=scale;
        obj.GetComponent<Renderer>().sharedMaterial=material;
    }

    internal void Begin(PianoSegmenter.Result map)
    {
        float nearestWhite=float.MaxValue,nearestBlack=float.MaxValue;
        System.Array.Clear(tileWidths,0,tileWidths.Length);
        hasBlack=false; atBlack=false; dwell=0; shownTime=0; anchorComparison=false;
        foreach(var key in map.Keys)
        {
            var tip=(key.Polygon[0]+key.Polygon[1])*.5f;
            int slot=System.Array.IndexOf(FeedbackNotes,key.Midi);
            if(slot>=0 && !key.IsBlack)
            {
                tileCenters[slot]=new Vector2(tip.x,Mathf.Lerp(tip.y,1,.20f));
                tileWidths[slot]=Mathf.Abs(key.Polygon[1].x-key.Polygon[0].x);
            }
            float distance=Mathf.Abs(tip.x-(key.IsBlack?.64f:.5f));
            if(!key.IsBlack && distance<nearestWhite){nearestWhite=distance;whiteFront=tip;}
            if(key.IsBlack && distance<nearestBlack)
            {
                nearestBlack=distance;blackFront=tip;hasBlack=true;
                blackHeight=key.MeasuredHeight>0 ? key.MeasuredHeight : PianoKeySurface.NominalBlackHeight;
            }
        }
    }

    internal void Show(Vector3[] corners,Transform head,bool canRate)
    {
        RestPose();
        root.gameObject.SetActive(true);

        ring.enabled=baton.enabled=true;
        Vector3 across=corners[1]-corners[0],depth=corners[3]-corners[0];
        Vector3 up=Vector3.Cross(depth,across).normalized;
        Vector3 backAxis=Vector3.Cross(across.normalized,up);
        for(int i=0;i<tiles.Length;i++)
        {
            bool visible=tileWidths[i]>0 && (i!=3 || canRate);
            tiles[i].gameObject.SetActive(visible);
            if(!visible)continue;
            var center=tileCenters[i];
            tiles[i].SetPositionAndRotation(corners[0]+center.x*across+center.y*depth+up*.0018f,
                Quaternion.LookRotation(-up,backAxis));
            tiles[i].localScale=Vector3.one*Mathf.Min(tileWidths[i]*across.magnitude*.87f,.026f);
        }
        var uv=atBlack?blackFront:whiteFront;
        var target=corners[0]+uv.x*across+uv.y*depth+up*(.0015f+(atBlack?blackHeight:0));
        var toward=(target-head.position).normalized;
        bool looking=Vector3.Dot(toward,head.forward)>.966f;
        Direction=canRate ? "Compare here: Good or Bad" : "Fits? Done. Unsure? Next.";
        figure.position=seat??(target+up*.082f-across.normalized*.069f);
        figure.rotation=Quaternion.LookRotation((figure.position-head.position).normalized,up);
        PointShort(head,target,false);
        var back=Vector3.Cross(across.normalized,up);
        for(int i=0;i<ring.positionCount;i++)
        {
            float angle=2*Mathf.PI*i/ring.positionCount;
            ring.SetPosition(i,target+.009f*(Mathf.Cos(angle)*across.normalized+Mathf.Sin(angle)*back));
        }
        if(!atBlack && hasBlack && !anchorComparison)
        {
            dwell=looking?dwell+Time.unscaledDeltaTime:0;
            shownTime+=Time.unscaledDeltaTime;
            if(dwell>=3f || shownTime>=5f)atBlack=true;
        }
    }

    internal void KeepComparisonSpot(){anchorComparison=true;}

    internal void Present(Transform head,Vector3 anchor)
    {
        root.gameObject.SetActive(true);
        ring.enabled=baton.enabled=false;
        foreach(var tile in tiles)tile.gameObject.SetActive(false);
        figure.position=seat??anchor;
        var facing=figure.position-head.position;
        if(facing.sqrMagnitude>.0001f)figure.rotation=Quaternion.LookRotation(facing,Vector3.up);
    }

    internal void PointAt(Transform head,Vector3 target,string title,string cue)
    {

        Vector3 local=head.InverseTransformPoint(target);
        float yaw=Mathf.Atan2(local.x,local.z)*Mathf.Rad2Deg;
        float pitch=Mathf.Atan2(local.y,new Vector2(local.x,local.z).magnitude)*Mathf.Rad2Deg;
        bool sideways=Mathf.Abs(yaw)>32;
        bool offscreen=sideways || Mathf.Abs(pitch)>27;
        if(offscreen)
        {
            float x=Mathf.Clamp(yaw/90,-1,1)*.13f;
            figure.position=seat??head.TransformPoint(new Vector3(x,-.06f,.55f));
            root.gameObject.SetActive(true);
            ring.enabled=false;
            foreach(var tile in tiles)tile.gameObject.SetActive(false);
            figure.rotation=Quaternion.LookRotation(figure.position-head.position,head.up);
            cue=sideways?(yaw<0?"Turn left":"Turn right"):(pitch<0?"Look down":"Look up");
        }
        else Present(head,target);
        PointShort(head,target,offscreen);
        Say(title,cue);
    }


    void PointShort(Transform head,Vector3 target,bool offscreen)
    {
        var hand=batonHand.position;
        var toward=(target-head.position).normalized;
        float lateral=Vector3.ProjectOnPlane(hand-target,toward).magnitude;
        // Leave a clear sightline around the target even at an oblique angle.
        float length=Vector3.Distance(hand,target);
        float fraction=1-.035f/Mathf.Max(.001f,lateral);
        baton.enabled=fraction>0 && length>.035f;
        if(!baton.enabled)return;
        baton.SetPosition(0,hand);
        baton.SetPosition(1,Vector3.MoveTowards(hand,target,Mathf.Min(length*fraction,offscreen?.12f:length)));
    }

    internal int FeedbackHit(Ray ray)
    {
        for(int i=0;i<tiles.Length;i++)
        {
            var tile=tiles[i];
            if(!tile.gameObject.activeInHierarchy) continue;
            var plane=new Plane(tile.forward,tile.position);
            if(!plane.Raycast(ray,out float distance)) continue;
            var point=tile.InverseTransformPoint(ray.GetPoint(distance));
            if(Mathf.Abs(point.x)<=.5f && Mathf.Abs(point.y)<=.8f) return FeedbackNotes[i];
        }
        return -1;
    }

    internal bool Hit(Ray ray)
    {
        var point=ray.origin+ray.direction*Mathf.Max(0,Vector3.Dot(figure.position-ray.origin,ray.direction));
        return root.gameObject.activeInHierarchy && (figure.position-point).sqrMagnitude<.044f*.044f;
    }

    private static Transform ProgressStrip(string name,Transform parent,Material material)
    {
        var strip=GameObject.CreatePrimitive(PrimitiveType.Cube);
        strip.name=name;
        var collider=strip.GetComponent<Collider>();
        collider.enabled=false;
        Object.Destroy(collider);
        strip.transform.SetParent(parent,false);
        strip.GetComponent<Renderer>().sharedMaterial=material;
        return strip.transform;
    }

    internal void ShowPlayAlong(PianoPractice music)
    {
        var section=music.Sections;
        bool ode=music.IsOdeLesson && section==null;
        int completed=ode ? music.CurrentBar : section.PassCount;
        if(animatedRun!=music.RunId)
        {
            animatedRun=music.RunId;
            lastPassCount=completed;
            celebrateUntil=0;
        }
        if(lastPassCount!=completed)
        {
            lastPassCount=completed;
            celebrateUntil=Time.unscaledTime+.75f;
        }
        bool recall=!ode && section.Recall;
        float beat=ode ? Mathf.Cos(music.GuidedBeat*2*Mathf.PI) :
            section.Running && !recall ? Mathf.Cos(section.Beat*2*Mathf.PI) : 0;
        var timing=music.StrikeAt(music.LastStrikeNote,out float progress);
        float pulse=timing==PianoPractice.StrikeTiming.None || recall ? 0 : Mathf.Sin(progress*Mathf.PI);
        float cheer=Mathf.Clamp01((celebrateUntil-Time.unscaledTime)/.75f);
        float bounce=Mathf.Abs(Mathf.Sin(cheer*2*Mathf.PI))*cheer;
        float lean=timing==PianoPractice.StrikeTiming.Early ? -16*pulse :
            timing==PianoPractice.StrikeTiming.Late ? 16*pulse : 0;
        float nod=timing==PianoPractice.StrikeTiming.OnBeat ? 18*pulse : 0;
        MarkBeat(beat);
        body.localPosition=Vector3.up*(bounce*.012f);
        body.localRotation=Quaternion.Euler(nod,0,lean);
        arm.localRotation=Quaternion.Euler(0,0,10+18*beat+45*bounce+nod);

        QuestPianoApp.Put(speech[0],ode ? music.TutorialStage : section.FinalTest ? $"Blind test · {section.NextTempo}% · start on GO" : section.Recall ? "Play these notes at your pace" : section.LevelLabel,.252f);
        QuestPianoApp.Put(speech[1],ode ? (Time.unscaledTime%10<7 ? music.Status : music.TutorialHint) : section.Running ? section.ProgressLine : music.Status,.252f);
        progressTrack.gameObject.SetActive(ode || (section.Running && section.Beat>=section.Current.Start));
        float fraction=ode ? (music.StepIndex+(music.TargetAccepted?1:0))/(float)music.StepCount : section.HitFraction;
        progressFill.localScale=new Vector3(fraction,1,.5f);
        progressFill.localPosition=new Vector3((fraction-1)*.5f,0,-.65f);
    }

    private void RestPose()
    {
        MarkBeat(0);
        body.localPosition=Vector3.zero;
        body.localRotation=arm.localRotation=Quaternion.identity;
    }

    internal void ShowPhrase(PianoPhraseLab phrase,string status)
    {
        Say(phrase.Title,status);
        MarkBeat(phrase.Gesture);
        arm.localRotation=Quaternion.Euler(0,0,(phrase.Listening?35:10)+18*phrase.Gesture);
    }

    internal void Say(string title,string cue)
    {
        RestPose();
        progressTrack.gameObject.SetActive(false);
        QuestPianoApp.Put(speech[0],title,.252f);
        QuestPianoApp.Put(speech[1],cue,.252f);
    }

    internal void Hide(){root.gameObject.SetActive(false);}
    internal void Dispose(){foreach(var mat in tileMaterials)Object.Destroy(mat);Object.Destroy(root.gameObject);Object.Destroy(coat);Object.Destroy(ivory);Object.Destroy(dark);}
}
