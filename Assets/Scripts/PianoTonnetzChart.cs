using UnityEngine;

internal sealed class PianoTonnetzChart
{
    // A0 through C8, from bass to treble.
    internal static readonly Color32[] OctaveColors={
        new(158,61,255,255),new(66,99,255,255),new(12,199,255,255),
        new(22,244,155,255),new(255,190,28,255),new(255,111,23,255),
        new(255,55,53,255),new(255,44,124,255),new(255,47,211,255)
    };
    internal static int Octave(int midi)=>Mathf.Clamp(midi/12-1,0,8);
    readonly Transform sky, caption;
    readonly Material skyInk;
    readonly TextMesh title, hint, preview;
    readonly TextMesh[] controls=new TextMesh[5];
    readonly string[] commands={"Major scale","Minor scale","Hear scale","Hear change","Done"};
    enum Target { None, Node, MajorFace, MinorFace, Control }
    Target hover;
    int pitch, control, scaleStep=-1;
    float nextTone;
    bool comparisonPending;
    int faceX,faceY,selectedX,selectedY;
    int selectedRoot=-1;
    bool selectedMinor;
    PianoTonnetz displayed;
    int revision=-1, messagePitch=-1;
    Target messageTarget;

    internal PianoTonnetzChart(Transform sky,Material skyInk)
    {
        this.sky=sky; this.skyInk=skyInk;
        caption=new GameObject("Tonnetz guidance").transform;
        caption.SetParent(sky.parent,false);
        title=Label(.13f,.118f);
        hint=Label(.01f,.068f);
        preview=Label(-.085f,.054f);
        for(int i=0;i<controls.Length;i++){
            controls[i]=Label(-.21f,.065f);
            controls[i].text=commands[i];
            controls[i].transform.localPosition+=Vector3.right*((i-2)*.55f);
        }
        caption.gameObject.SetActive(false);
    }
    TextMesh Label(float y,float height)
    {
        var label=QuestPianoApp.Label(caption,"",height,Color.white,TextAnchor.MiddleCenter);
        label.transform.localPosition=new Vector3(0,y,0);
        return label;
    }
    internal void Hide()
    {
        if(!caption.gameObject.activeSelf)return;
        caption.gameObject.SetActive(false);
        displayed=null; scaleStep=-1; comparisonPending=false; ClearPointer();
        skyInk.SetVector("_ChartFaces",Vector4.zero);
    }
    internal void ClearPointer()
    {
        hover=Target.None;
        skyInk.SetVector("_ChartPointer",Vector4.zero);
    }
    internal bool Point(Ray ray)
    {
        ClearPointer();
        if(!caption.gameObject.activeSelf)return false;
        var plane=new Plane(caption.forward,caption.position);
        if(plane.Raycast(ray,out float distance)){
            Vector3 point=caption.InverseTransformPoint(ray.GetPoint(distance));
            for(int i=0;i<controls.Length;i++){
                if(!controls[i].gameObject.activeSelf)continue;
                Vector3 delta=point-controls[i].transform.localPosition;
                if(Mathf.Abs(delta.x)<.25f && Mathf.Abs(delta.y)<.065f){
                    hover=Target.Control; control=i; return true;
                }
            }
        }
        // The sky shader uses the unit direction on the local half-unit sphere.
        Vector3 origin=sky.InverseTransformPoint(ray.origin);
        Vector3 direction=sky.InverseTransformVector(ray.direction).normalized;
        float along=Vector3.Dot(origin,direction);
        float discriminant=along*along+.25f-origin.sqrMagnitude;
        if(discriminant<0)return false;
        float reach=-along+Mathf.Sqrt(discriminant);
        if(reach<=0)return false;
        Vector3 d=(origin+direction*reach).normalized;
        float angle=Mathf.Atan2(d.x,d.z), elevation=Mathf.Asin(d.y)-.16f;
        if(Mathf.Abs(angle)>1.55f || Mathf.Abs(elevation)>.84f)return false;
        float row=elevation*8/.8660254f, col=angle*8-.5f*row;
        int x=Mathf.RoundToInt(col), y=Mathf.RoundToInt(row);
        float dy=row-y, dx=col-x+.5f*dy;
        if(dx*dx+.75f*dy*dy<=.20f*.20f){
            hover=Target.Node;
            pitch=Pitch(x,y);
        }else{
            x=Mathf.FloorToInt(col); y=Mathf.FloorToInt(row);
            bool upper=col-x+row-y>=1;
            hover=upper?Target.MinorFace:Target.MajorFace;
            faceX=x; faceY=y;
            pitch=Pitch(x,y+(upper?1:0));
        }
        skyInk.SetVector("_ChartPointer",new Vector4(x,y,(int)hover,0));
        return true;
    }
    static int Pitch(int x,int y)=>((7*x+4*y)%12+12)%12;
    internal void Select(PianoPractice music)
    {
        var lesson=music.Tonnetz;
        if(hover==Target.None || lesson==null)return;
        scaleStep=-1;
        comparisonPending=false;
        if(hover==Target.Control){
            if(control==0 && lesson.Guided)lesson.Explore();
            else if(control<2)lesson.ChooseMode(control==1);
            else if(control==2){ scaleStep=0; nextTone=0; }
            else if(control==3){
                SoundChord(music,0,false);
                comparisonPending=true; nextTone=Time.unscaledTime+.8f;
            }else music.StopExercise();
        }else if(hover==Target.Node){
            if(!lesson.Guided)lesson.ChooseTonic(pitch);
            music.Audition(60+pitch);
        }else{
            bool minor=hover==Target.MinorFace;
            bool guided=lesson.Guided;
            lesson.ChooseChord(pitch,minor);
            if(!guided){
                selectedX=faceX; selectedY=faceY;
                selectedRoot=pitch; selectedMinor=minor;
            }
            SoundChord(music,pitch,minor);
        }
    }

    static void SoundChord(PianoPractice music,int root,bool minor)
    {
        music.Audition(60+root); music.Audition(60+root+(minor?3:4)); music.Audition(67+root);
    }

    // MIDI supplies pitches but no map position. Outline the nearest matching triangle.
    void LocateChord(PianoTonnetz lesson)
    {
        if(lesson.ChordRoot<0 || (selectedRoot==lesson.ChordRoot && selectedMinor==lesson.MinorChord)) return;
        float best=float.PositiveInfinity;
        int originX=selectedX,originY=selectedY;
        for(int y=-6;y<=6;y++)
        for(int x=-15;x<=15;x++){
            float offset=lesson.MinorChord ? 2f/3 : 1f/3;
            if(Mathf.Abs(x+.5f*y+1.5f*offset)>11 || Pitch(x,y+(lesson.MinorChord?1:0))!=lesson.ChordRoot)continue;
            float dx=x-originX,dy=y-originY;
            float distance=dx*dx+dx*dy+dy*dy;
            if(distance<best){best=distance; selectedX=x; selectedY=y;}
        }
        selectedRoot=lesson.ChordRoot; selectedMinor=lesson.MinorChord;
    }

    internal float Draw(PianoPractice music,Vector3 flockCenter)
    {
        var lesson=music.Tonnetz;
        if(lesson==null){ Hide(); return 0; }
        bool opening=displayed!=lesson;
        if(opening){
            displayed=lesson; scaleStep=-1; comparisonPending=false;
            selectedRoot=-1; selectedX=selectedY=0;
            caption.gameObject.SetActive(true);
        }
        if(comparisonPending && Time.unscaledTime>=nextTone){
            comparisonPending=false; SoundChord(music,0,true);
        }
        if(scaleStep>=0 && Time.unscaledTime>=nextTone){
            music.Audition(60+lesson.Tonic+lesson.Scale.ExerciseNote(scaleStep)-lesson.Scale.RootNote(0));
            if(++scaleStep==8)scaleStep=-1;
            nextTone=Time.unscaledTime+.24f;
        }
        if(opening || revision!=lesson.Revision || hover!=messageTarget || pitch!=messagePitch){
            string heading=lesson.Guided ? (lesson.CurrentStep==PianoTonnetz.Step.Major ? "1 of 2   ·   C major" : "2 of 2   ·   C minor") :
                "Home: "+lesson.Scale.Name+(lesson.ChordMask!=0 ? "     Chord: "+lesson.ChordCaption : "");
            QuestPianoApp.Put(title,heading,3.1f);
            QuestPianoApp.Put(hint,lesson.Hint,3.4f);
            string detail="";
            if(hover==Target.Node)detail=lesson.Guided ? "Hear "+lesson.NoteLabel(pitch) : lesson.DescribeNode(pitch);
            else if(hover==Target.MajorFace || hover==Target.MinorFace){
                bool minor=hover==Target.MinorFace;
                detail="Pointing at "+lesson.NoteLabel(pitch)+(minor?" minor":" major")+"   ·   "+
                    lesson.NoteLabel(pitch)+"  "+lesson.NoteLabel((pitch+(minor?3:4))%12)+"  "+lesson.NoteLabel((pitch+7)%12);
            }
            QuestPianoApp.Put(preview,detail,3f);
            revision=lesson.Revision; messageTarget=hover; messagePitch=pitch;
        }
        LocateChord(lesson);
        // The introductory triangles straddle the central C–G edge at (0,0) and (0,-1).
        skyInk.SetVector("_ChartFaces",new Vector4(selectedX,selectedY,lesson.ChordMask==0 ? 0 : lesson.MinorChord ? 2 : 1,
            lesson.Guided ? (lesson.CurrentStep==PianoTonnetz.Step.Major ? 1 : 2) : 0));
        skyInk.SetVector("_ChartRoles",new Vector4(lesson.KeepMask,lesson.LiftMask,lesson.PlayMask,0));
        caption.localPosition=flockCenter+new Vector3(0,0,-.8f);
        title.color=new Color(1,.87f,.65f);
        for(int i=0;i<controls.Length;i++){
            bool visible=!lesson.Guided || i==0 || i>=3;
            controls[i].gameObject.SetActive(visible);
            string command=i==0 && lesson.Guided ? "Explore freely" : commands[i];
            if(controls[i].text!=command)controls[i].text=command;
            float slot=lesson.Guided ? (i==0 ? -1 : i-3) : i-2;
            controls[i].transform.localPosition=new Vector3(slot*.55f,-.21f,0);
            bool active=hover==Target.Control && control==i || !lesson.Guided && i==(lesson.Minor?1:0);
            controls[i].color=active?new Color(1,.84f,.53f):Color.white;
        }
        return 1;
    }
}
