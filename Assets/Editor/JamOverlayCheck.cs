using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

public static class JamOverlayCheck
{
    public static void FlockSkyChart()
    {
        var host=new GameObject("Flock sky check");
        var ink=new Material(Resources.Load<Shader>("PianoInk"));
        var overlay=new PianoOverlay(host.transform,ink);
        var music=host.AddComponent<PianoPractice>();
        const BindingFlags hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        var setStage=typeof(PianoOverlay).GetMethod("SetImmersion",hidden);
        Vector4[] Draw()
        {
            setStage.Invoke(overlay,new object[]{true,music});
            var sky=host.GetComponentsInChildren<MeshRenderer>().Single(r=>r.name=="Aurora sky").sharedMaterial;
            if(!sky.IsKeywordEnabled("JAM_FLOCK") || UnityEditor.ShaderUtil.ShaderHasError(sky.shader))
                throw new Exception("Flock sky shader unavailable");
            return sky.GetVectorArray("_ChartPitches");
        }
        try
        {
            overlay.SetMap(PianoSegmenter.Layout(52,21),new[]{Vector3.zero,Vector3.right,Vector3.right+.15f*Vector3.forward,.15f*Vector3.forward});
            typeof(PianoPractice).GetMethod("StartTonnetz",hidden).Invoke(music,null);
            music.NoteOn(60,80); music.NoteOn(64,80); music.NoteOn(67,80);
            var chord=Draw();
            if(chord[0].x!=1 || chord[4].x!=1 || chord[7].x!=1 || chord.Sum(p=>p.x)!=3)
                throw new Exception("C major did not reach the flock chart");
            music.NoteOn(48,50);
            var doubled=Draw();
            if(doubled[0].w!=((1<<3)|(1<<4)) || doubled[4].w!=(1<<4) || doubled[0].x!=2 || doubled[0].y<=0 || doubled[0].z<=0 || doubled[4].x!=1 || doubled[7].x!=1)
                throw new Exception("Adding bass C should double only the C nodes");
            music.NoteOff(48);
            music.NoteOff(64); music.NoteOn(64,92);
            var restruck=Draw();
            if(restruck[0].w!=(1<<4) || restruck[0].x!=1 || restruck[4].x!=1 || restruck[4].z<=0 || restruck[7].z!=0)
                throw new Exception("Restriking E should add a second attack without doubling it");
            music.NoteOff(60); music.NoteOff(64); music.NoteOff(67);
            if(Draw().Any(p=>p.x!=0))throw new Exception("Released notes remained active");
            typeof(PianoPractice).GetMethod("StartTonnetz",hidden).Invoke(music,null);
            if(Draw().Any(p=>p!=Vector4.zero))throw new Exception("New session retained chart activity");
            var tutorial=typeof(PianoPractice).GetProperty("Tonnetz",hidden).GetValue(music);
            tutorial.GetType().GetMethod("ChooseTonic",hidden).Invoke(tutorial,new object[]{7});
            tutorial.GetType().GetMethod("ChooseMode",hidden).Invoke(tutorial,new object[]{true});
            Draw();
            var tutorialScale=host.GetComponentsInChildren<MeshRenderer>().Single(r=>r.name=="Aurora sky").sharedMaterial.GetVectorArray("_ScaleNotes");
            if(tutorialScale.Count(v=>v.z==1)!=1 || tutorialScale[7].z!=1 || tutorialScale[10].y!=1 || tutorialScale[11].y!=0)
                throw new Exception("Tonnetz tutorial should mark G and the notes of G minor");
            var world=typeof(PianoOverlay).GetProperty("SelectedWorld",hidden);
            world.SetValue(overlay,Enum.Parse(world.PropertyType,"GrandFlock"));
            var scaleType=typeof(PianoPractice).Assembly.GetType("PianoScale");
            var funk=scaleType.GetField("FunkJam",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
            typeof(PianoPractice).GetMethod("ExploreScale",hidden).Invoke(music,new[]{funk,(object)0});
            Vector4[] ScaleNotes(){
                Draw();
                return host.GetComponentsInChildren<MeshRenderer>().Single(r=>r.name=="Aurora sky").sharedMaterial.GetVectorArray("_ScaleNotes");
            }
            var dorian=ScaleNotes();
            if(dorian.Count(v=>v.y==1)!=7 || dorian[9].z!=1 || dorian[11].y!=1 || dorian[10].y!=0 ||
               Mathf.Abs(dorian[0].x-(2f/7-1))>.0001f || Mathf.Abs(dorian[11].x-1f/7)>.0001f)
                throw new Exception("A Dorian scale membership or register interpolation");
            music.NoteOn(60,80); music.NoteOn(64,80); music.NoteOn(67,80);
            if(!ScaleNotes().SequenceEqual(dorian) || dorian.Count(v=>v.z==1)!=1)
                throw new Exception("Playing C major in A Dorian should keep only A marked as tonic");
            music.NoteOff(60); music.NoteOff(64); music.NoteOff(67);
            var cycle=typeof(PianoPractice).GetMethod("CycleJam",hidden);
            cycle.Invoke(music,new object[]{false,1});
            var phrygian=ScaleNotes();
            if(phrygian[10].y!=1 || phrygian[11].y!=0 || phrygian[9].z!=1)
                throw new Exception("Changing mode did not update the grid");
            cycle.Invoke(music,new object[]{true,1});
            if(ScaleNotes()[2].z!=1)throw new Exception("Changing tonic did not move the root marker");
            music.StopExercise();
            if(ScaleNotes().Any(v=>v!=Vector4.zero))throw new Exception("Scale markers survived leaving jam");
            Debug.Log("Flock jam scale colors, member marks, mode switch, transposition and exit passed.");
            Debug.Log("Flock sky chord, octave doubling, retrigger, release and reset passed.");
        }
        finally {overlay.Clear();UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(ink);}
    }

    public static void TonnetzChart()
    {
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var host=new GameObject("Tonnetz check");
        var ink=new Material(Resources.Load<Shader>("PianoInk"));
        var music=host.AddComponent<PianoPractice>();
        var overlay=new PianoOverlay(host.transform,ink);
        var bed=new[]{Vector3.zero,Vector3.right,Vector3.right+Vector3.forward*.15f,Vector3.forward*.15f};
        object Call(object obj,string name,params object[] args)=>obj.GetType().GetMethod(name,flags).Invoke(obj,args);
        try
        {
            Call(music,"StartTonnetz");
            var lesson=music.GetType().GetProperty("Tonnetz",flags).GetValue(music);
            Call(lesson,"Explore");
            overlay.SetMap(PianoSegmenter.Layout(52,21),bed);
            Call(overlay,"SetImmersion",true,music);
            var chart=overlay.GetType().GetProperty("TonnetzChart",flags).GetValue(overlay);
            var sky=host.GetComponentsInChildren<MeshRenderer>().Single(r=>r.name=="Aurora sky").transform;
            void Aim(Vector3 origin,Vector3 destination){
                if(!(bool)Call(chart,"Point",new Ray(origin,(destination-origin).normalized)))throw new Exception("Sky target missed");
                Call(chart,"Select",music);
            }
            void Pick(float col,float row){
                float angle=(col+.5f*row)/8, elevation=.16f+.8660254f*row/8;
                Vector3 local=new Vector3(Mathf.Sin(angle)*Mathf.Cos(elevation),Mathf.Sin(elevation),Mathf.Cos(angle)*Mathf.Cos(elevation));
                Vector3 destination=sky.TransformPoint(.5f*local);
                // Start beyond the caption controls when testing the grid behind them.
                Aim(sky.TransformPoint(.30f*local+new Vector3(.01f,0,0)),destination);
            }
            for(int x=-6;x<6;x++){
                int pitch=((7*x)%12+12)%12;
                Pick(x,0);
                if((int)lesson.GetType().GetProperty("Tonic",flags).GetValue(lesson)!=pitch || !music.IsHeld(60+pitch))
                    throw new Exception("Sky node tonic or audition mismatch");
                for(int upper=0;upper<2;upper++){
                    float offset=(1+upper)/3f;
                    Pick(x+offset,offset);
                    int root=(pitch+4*upper)%12;
                    int mask=(1<<root)|(1<<((root+4-upper)%12))|(1<<((root+7)%12));
                    if((int)lesson.GetType().GetProperty("ChordMask",flags).GetValue(lesson)!=mask)
                        throw new Exception($"Sky face {x},{upper} differs from mask {mask}, hover {chart.GetType().GetField("hover",flags).GetValue(chart)}");
                }
            }
            var controls=(TextMesh[])chart.GetType().GetField("controls",flags).GetValue(chart);
            foreach(var control in controls){
                Aim(control.transform.position-control.transform.forward,control.transform.position);
                if(control.text=="Minor" && !(bool)lesson.GetType().GetProperty("Minor",flags).GetValue(lesson))
                    throw new Exception("Minor control missed");
            }
            if(music.GetType().GetProperty("Tonnetz",flags).GetValue(music)!=null)throw new Exception("Done did not exit");
            Debug.Log("Tonnetz ray selection, sounding triads, scale controls and exit passed.");
        }
        finally {UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(ink);}
    }

    public static void JamBrowser()
    {
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var host=new GameObject("Jam browser check");
        var ink=new Material(Resources.Load<Shader>("PianoInk"));
        try
        {
            var music=host.AddComponent<PianoPractice>();
            var overlay=new PianoOverlay(host.transform,ink);
            var assembly=typeof(PianoPractice).Assembly;
            object Call(object obj,string method,params object[] args) => obj.GetType().GetMethod(method,flags).Invoke(obj,args);
            object Value(object obj,string property) => obj.GetType().GetProperty(property,flags).GetValue(obj);
            var input=Activator.CreateInstance(assembly.GetType("PianoMenuInput"),true);
            object menu=null;
            menu=Activator.CreateInstance(assembly.GetType("PianoTutorialMenu"),flags,null,new object[]{
                host.transform,overlay,music,(Action<Renderer,Color>)((r,c)=>{}),null,null,
                (Action)(()=>{Call(input,"ScreenChanged");music.SetMenuOpen((bool)Value(menu,"Open"));}),null,null},null);
            var scale=assembly.GetType("PianoScale").GetField("FunkJam",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
            Call(music,"ExploreScale",scale,0);
            Call(menu,"Show",true);
            if((string)Value(menu,"Heading")!="Grooving · A Dorian")throw new Exception("Jam controls failed to open");
            Call(menu,"Select",0);
            if(!(bool)Value(menu,"PickingTonic"))throw new Exception("Family or mode selection missed");
            Action<System.Collections.Generic.ISet<int>> choose=keys=>Call(menu,"SelectNotes",keys);
            Call(input,"Key",63,true,DateTime.UtcNow,true,choose,null);
            Call(input,"Key",63,false,DateTime.UtcNow,true,choose,null);
            Call(menu,"Select",5); Call(menu,"Select",5); Call(menu,"Select",2); // 11: minor blues
            var chosen=Value(music,"ExploredScale");
            if((bool)Value(menu,"Open") || (string)chosen.GetType().GetField("Name",flags).GetValue(chosen)!="Eb minor blues")
                throw new Exception("MIDI tonic selection failed");
            overlay.SetMap(PianoSegmenter.Layout(52,21),new[]{Vector3.zero,Vector3.right,Vector3.right+Vector3.forward*.15f,Vector3.forward*.15f});
            var world=overlay.GetType().GetProperty("SelectedWorld",flags);
            world.SetValue(overlay,Enum.Parse(world.PropertyType,"GrandFlock"));
            Call(overlay,"SetImmersion",true,music);
            overlay.Highlight(music,-1);
            var sky=host.GetComponentsInChildren<MeshRenderer>().Single(r=>r.name=="Aurora sky").sharedMaterial;
            var notes=sky.GetVectorArray("_ScaleNotes");
            if(notes.Count(v=>v.y==1)!=6 || notes[3].z!=1)throw new Exception("Six-note immersive keyboard");
            Call(menu,"PickJamTonic"); Call(menu,"SelectTonic",60);
            Call(menu,"Select",5); Call(menu,"Select",3); // 8: major pentatonic
            Call(overlay,"SetImmersion",true,music);overlay.Highlight(music,-1);
            notes=sky.GetVectorArray("_ScaleNotes");
            if(notes.Count(v=>v.y==1)!=5 || notes[0].z!=1)throw new Exception("Five-note controller selection");
            Debug.Log("Jam browser passed menu actions, MIDI and controller tonic selection, five- and six-note immersive overlays.");
        }
        finally { UnityEngine.Object.DestroyImmediate(host); UnityEngine.Object.DestroyImmediate(ink); }
    }

    public static void OdeConductor()
    {
        var host=new GameObject("Ode conductor check");
        var ink=new Material(Resources.Load<Shader>("PianoInk"));
        try
        {
            var music=host.AddComponent<PianoPractice>();
            var type=typeof(PianoPractice).Assembly.GetType("PianoFitGuide",true);
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var guide=Activator.CreateInstance(type,flags,null,new object[]{host.transform,ink},null);
            void Show()=>type.GetMethod("ShowPlayAlong",flags).Invoke(guide,new object[]{music});
            var shoes=(Transform[])type.GetField("shoes",flags).GetValue(guide);
            var progress=(Transform)type.GetField("progressFill",flags).GetValue(guide);
            var pulse=typeof(PianoPractice).GetMethod("Pulse",flags);
            music.StartExercise(PianoPractice.TwoHandOde);
            pulse.Invoke(music,new object[]{0f,0f});Show();
            var down=shoes[0].localRotation;
            pulse.Invoke(music,new object[]{.5f,0f});Show();
            if(Quaternion.Angle(down,shoes[0].localRotation)<10)throw new Exception("Ode missed beat gesture");
            music.NoteOn(48,100);
            for(int i=0;i<4;i++){int n=music.TargetNote;music.NoteOn(n,100);music.NoteOff(n);}
            Show();
            if(music.StepIndex!=4 || !progress.parent.gameObject.activeSelf ||
                Mathf.Abs(progress.localScale.x-4f/music.StepCount)>.0001f ||
                (float)type.GetField("celebrateUntil",flags).GetValue(guide)<=Time.unscaledTime)
                throw new Exception("Ode bar celebration or song progress missing");
            Debug.Log("Ode conductor check passed");
        }
        finally{UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(ink);}
    }

    public static void VerifyScanPrior()
    {
        const BindingFlags methods=BindingFlags.Static|BindingFlags.Instance|BindingFlags.NonPublic;
        var type=typeof(PianoPractice).Assembly.GetType("PianoScanPrior",true);
        var load=type.GetMethod("Load",methods);
        string folder=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString());
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            var c=new[]{Vector3.zero,Vector3.right*1.22f,new Vector3(1.22f,0,.15f),Vector3.forward*.15f};
            var corrected=c.Select(v=>v+Vector3.forward*.006f).ToArray();
            string Corners(Vector3[] b)=>string.Join(",",b.Select(v=>JsonUtility.ToJson(v)));
            string keys=string.Join(",",Enumerable.Range(21,88).Select(n=>"{\"Midi\":"+n+"}"));
            void Record(int note,int side,int time)
            {
                string json="{\"scan\":\"test\",\"session\":\"pass\",\"phase\":\"confirmed\",\"rating\":\"accepted\",\"tracked\":true,"+
                    $"\"note\":{note},\"side\":{side},\"editUtc\":\"{time}\","+
                    "\"before\":{\"corners\":["+Corners(c)+"]},\"after\":{\"corners\":["+Corners(corrected)+"],\"map\":{\"Keys\":["+keys+"]}}}";
                System.IO.File.WriteAllText(System.IO.Path.Combine(folder,time+"-confirmed.json"),json);
            }
            Record(60,0,1);Record(61,3,2);
            var prior=load.Invoke(null,new object[]{folder});
            var board=new PianoSweep.Placement{Corners=c,WhiteCount=52,Lowest=21};
            var views=new System.Collections.Generic.List<(PianoCameraView,KeyNetLayout.Result,double)>();
            Vector3[] Select()=>(Vector3[])type.GetMethod("Select",methods).Invoke(prior,new object[]{board,views,null});
            foreach(float offset in new[]{-.06f,.06f})
            {
                var eye=new Vector3(.61f+offset,.60f,-.40f);
                var f=(new Vector3(.61f,0,.075f)-eye).normalized;
                var r=Vector3.Cross(Vector3.up,f).normalized;
                var camera=new PianoCameraView(1280,960,DateTime.UtcNow,eye,r,Vector3.Cross(f,r),f,
                    new Vector2(-1,-.7f),new Vector2(1,.7f));
                Vector2[] Rail(int row)=>Enumerable.Range(1,51).Select(i=>camera.Project(corrected[0]+
                    (corrected[1]-corrected[0])*(i/52f)+row*(corrected[3]-corrected[0]))).ToArray();
                views.Add((camera,new KeyNetLayout.Result{FrontGaps=Rail(0),BackGaps=Rail(1)},0));
                if(views.Count==1 && Select()!=c)throw new Exception("Single view selected historical shift");
            }
            if(Vector3.Distance(Select()[0],corrected[0])>.0001f)throw new Exception("Confirmed correction missed");
            board.Corners=corrected;
            if(Select()!=corrected)throw new Exception("Good seed moved");
            var archive=(System.IO.Directory.Exists("Captures/CalibrationArchive")?System.IO.Directory.GetDirectories("Captures/CalibrationArchive"):Array.Empty<string>()).Select(x=>System.IO.Path.Combine(x,"LandmarkTraining"))
                .FirstOrDefault(System.IO.Directory.Exists);
            if(archive!=null)Debug.Log("Archived confirmed passes loaded: "+type.GetProperty("Count",methods).GetValue(load.Invoke(null,new object[]{archive})));
            Debug.Log("Scan prior verification passed");
        }
        finally{System.IO.Directory.Delete(folder,true);}
    }

    public static void GuidedClassics()
    {
        const BindingFlags hidden=BindingFlags.NonPublic|BindingFlags.Instance;
        var host=new GameObject("Guided pieces check");
        var ink=new Material(Resources.Load<Shader>("PianoInk"));
        var overlay=new PianoOverlay(host.transform,ink);
        var music=host.AddComponent<PianoPractice>();
        var type=typeof(PianoPractice).Assembly.GetType("PianoTutorialMenu",true);
        try
        {
            overlay.SetMap(PianoSegmenter.Layout(52,21),new[]{Vector3.zero,Vector3.right,
                Vector3.right+.15f*Vector3.forward,.15f*Vector3.forward});
            var menu=Activator.CreateInstance(type,hidden,null,new object[]{host.transform,overlay,music,
                (Action<Renderer,Color>)((r,c)=>{}),(Action<int,int>)music.StartExercise,null,(Action)(()=>{}),null,null},null);
            void Call(string method,params object[] args)=>type.GetMethod(method,hidden).Invoke(menu,args);
            string Label(int row)=>(string)type.GetMethod("SpokenRow",hidden).Invoke(menu,new object[]{row});
            foreach(var (page,row,piece,mode,steps) in new[]{
                (1,0,PianoPractice.TwoHandOde,-1,62),(1,1,PianoPractice.DvorakLargo,-1,22),
                (1,2,PianoPractice.PetzoldMinuet,-1,64),(1,3,PianoPractice.ChopinAPrelude,-1,48),
                (2,0,PianoPractice.BachCPrelude,0,64),(2,0,PianoPractice.BachCPrelude,1,545),
                (2,1,PianoPractice.ChopinWaltzB150,0,70),(2,1,PianoPractice.ChopinWaltzB150,1,381),
                (2,2,PianoPractice.SatieGnossienne,-1,416),(2,3,PianoPractice.BachInvention,0,335),
                (3,0,PianoPractice.ChopinWaltz,0,836),(3,1,PianoPractice.RachmaninoffPrelude,0,544)})
            {
                Call("Show",false,-1);Call("Select",0);Call("Select",0);
                for(int next=1;next<page;next++)Call("Select",5);
                string label=Label(row);
                if(!label.Contains(music.ExerciseNames[piece]))throw new Exception("Piece menu entry missing");
                Call("Select",row);
                if(mode>=0)
                {
                    if((piece==PianoPractice.BachCPrelude || piece==PianoPractice.ChopinWaltzB150) &&
                       (!Label(0).Contains("Opening") || !Label(1).Contains("Complete") || Label(2)!=""))
                        throw new Exception("Opening and complete walkthroughs missing");
                    Call("Select",mode);
                }
                Call("Close");
                if(!music.IsPracticing || music.ExerciseIndex!=piece || music.StepIndex!=0 || music.StepCount!=steps)
                    throw new Exception("Menu did not start the requested guided score "+label);
                overlay.Highlight(music);
                Call("Show",true,-1);
                if(mode>=0)Call("Back");
                if(Label(row)!=label)throw new Exception("Menu lost the selected page");
                music.StopExercise();
            }
            Debug.Log("Guided classics opened from the piece menu, with correct excerpt lengths, keyboard cues and return pages.");
        }
        finally {overlay.Clear();UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(ink);}
    }

    public static void ClassicalTiming()
    {
        GuidedClassics();
        const BindingFlags hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        var host=new GameObject("Classical timing check");
        var ink=new Material(Resources.Load<Shader>("PianoInk"));
        var overlay=new PianoOverlay(host.transform,ink);
        var music=host.AddComponent<PianoPractice>();
        var camera=new GameObject("Timing preview camera").AddComponent<Camera>();
        var target=new RenderTexture(720,400,24);
        var image=new Texture2D(720,400,TextureFormat.RGB24,false);
        var previous=RenderTexture.active;
        var path=Environment.GetEnvironmentVariable("JAM_TIMING_PREVIEW");
        try
        {
            overlay.SetMap(PianoSegmenter.Layout(52,21),new[]{Vector3.zero,Vector3.right,Vector3.right+.15f*Vector3.forward,.15f*Vector3.forward});
            camera.transform.position=new Vector3(.45f,.40f,-.62f);
            camera.transform.LookAt(new Vector3(.45f,.074f,.13f));
            camera.fieldOfView=38;
            camera.backgroundColor=new Color(.025f,.036f,.067f);
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.targetTexture=target;
            camera.nearClipPlane=.02f;
            var down=typeof(PianoPractice).GetMethod("NoteOn",hidden);
            var tick=typeof(PianoPractice).GetMethod("TickTutorial",hidden);
            Mesh MeshOf(string field)=>(Mesh)typeof(PianoOverlay).GetField(field,hidden).GetValue(overlay);
            void CheckPlacement(bool projected)
            {
                var marks=MeshOf(projected ? "projectedStrikes" : "strikeMesh");
                var words=MeshOf(projected ? "projectedJudgment" : "judgmentMesh");
                if(marks.bounds.min.x<=.5f || marks.bounds.max.z>=-.026f || words.bounds.max.z>=-.026f)
                    throw new Exception("Timing feedback must stay beyond the front edge and clear of the centre captions");
                if(!projected)
                {
                    float keyFront=camera.WorldToViewportPoint(new Vector3(marks.bounds.center.x,0,0)).y;
                    foreach(var point in marks.vertices.Concat(words.vertices))
                    {
                        var screen=camera.WorldToViewportPoint(point);
                        if(screen.y>=keyFront || screen.y<=0 || screen.x<=0 || screen.x>=1)
                            throw new Exception("Timing feedback must be visible below the fitted keys");
                    }
                }
            }
            void Capture(string name)
            {
                if (string.IsNullOrEmpty(path)) return;
                System.IO.Directory.CreateDirectory(path);
                camera.Render(); RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,target.width,target.height),0,0); image.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(path,name+".png"),image.EncodeToPNG());
            }
            var timestamp=DateTime.UtcNow;
            foreach(var (word,offset,letters) in new[]{("early",-160,5),("on-time",0,6),("late",160,4)})
            {
                music.StartExercise(PianoPractice.BachCPrelude);
                tick.Invoke(music,new object[]{timestamp.AddMilliseconds(-5000-offset)});
                int pitch=music.TargetNote;
                down.Invoke(music,new object[]{pitch,96,timestamp});
                var times=(float[])typeof(PianoPractice).GetField("strikeTime",hidden).GetValue(music);
                Vector3[] first=null;
                for(int frame=0;frame<2;frame++)
                {
                    times[pitch]=Time.unscaledTime-(frame==0?.05f:.33f);
                    overlay.Highlight(music);
                    var marks=MeshOf("strikeMesh");
                    if(marks==null || MeshOf("judgmentMesh").vertexCount!=letters*4)
                        throw new Exception("Missing timing symbol or caption: "+word);
                    CheckPlacement(false);
                    if(first!=null && first.SequenceEqual(marks.vertices)) throw new Exception("Static timing effect: "+word);
                    first=marks.vertices;
                    if(frame==1) Capture(word);
                }
                typeof(PianoOverlay).GetMethod("DrawStrikes",hidden).Invoke(overlay,new object[]{music,true});
                if(MeshOf("projectedJudgment").vertexCount!=letters*4 || MeshOf("projectedStrikes").vertexCount!=MeshOf("strikeMesh").vertexCount)
                    throw new Exception("Projected timing missing: "+word);
                CheckPlacement(true);
                if(word=="late")
                {
                    // Isolate the forward projection, as in the immersive view with main keys hidden.
                    foreach(var renderer in host.GetComponentsInChildren<MeshRenderer>()) renderer.enabled=false;
                    camera.transform.rotation=Quaternion.Euler(8,0,0);
                    camera.nearClipPlane=.80f;
                    typeof(PianoOverlay).GetMethod("DrawForwardKeyboard",hidden).Invoke(overlay,new object[]{true,camera.transform,null,music});
                    Capture("projected-late");
                }
                var bounds=MeshOf("strikeMesh").bounds;
                var mark=typeof(PianoPractice).GetMethod("MarkStrike",hidden);
                mark.Invoke(music,new object[]{pitch-24,-.22});
                mark.Invoke(music,new object[]{pitch+12,.24});
                overlay.Highlight(music);
                if(MeshOf("strikeMesh").bounds.center!=bounds.center || MeshOf("judgmentMesh").vertexCount!=16 ||
                    MeshOf("strikeMesh").vertexCount!=20)
                    throw new Exception("A chord spanning registers must share one stationary timing badge");
                music.NoteOff(pitch);
                music.SetMenuOpen(true); overlay.Highlight(music);
                if(MeshOf("strikeMesh").vertexCount!=0 || MeshOf("judgmentMesh").vertexCount!=0)
                    throw new Exception("Menu kept timing feedback");
            }
            Debug.Log("Classical timing passed for all three animated judgments on both keyboards.");
        }
        finally
        {
            RenderTexture.active=previous; camera.targetTexture=null;
            UnityEngine.Object.DestroyImmediate(camera.gameObject);
            UnityEngine.Object.DestroyImmediate(image); UnityEngine.Object.DestroyImmediate(target);
            overlay.Clear(); UnityEngine.Object.DestroyImmediate(host); UnityEngine.Object.DestroyImmediate(ink);
        }
    }

    public static void FallingNoteShapes()
    {
        const BindingFlags hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        var host=new GameObject("Falling note readability");
        var ink=new Material(Resources.Load<Shader>("PianoInk"));
        var overlay=new PianoOverlay(host.transform,ink);
        var music=host.AddComponent<PianoPractice>();
        var camera=new GameObject("Keyboard view").AddComponent<Camera>();
        var target=new RenderTexture(1280,800,24);
        var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        var oldTarget=RenderTexture.active;
        try
        {
            overlay.SetMap(PianoSegmenter.Layout(52,21),new[]{Vector3.zero,Vector3.right,Vector3.right+.15f*Vector3.forward,.15f*Vector3.forward});
            music.StartExercise(PianoPractice.ChopinAPrelude);
            overlay.Highlight(music);
            object Field(string name)=>typeof(PianoOverlay).GetField(name,hidden).GetValue(overlay);
            var falling=Field("fallingNotes");
            var cues=(System.Collections.IList)falling.GetType().GetField("Visible",hidden).GetValue(falling);
            var cueType=cues.GetType().GetGenericArguments()[0];
            var find=(Delegate)Field("findSurface");
            var font=(Font)Field("font");
            const float bottom=.48f;
            void Cue(int pitch)
            {
                var cue=Activator.CreateInstance(cueType);
                cueType.GetField("Midi",hidden).SetValue(cue,pitch);
                cueType.GetField("Bottom",hidden).SetValue(cue,bottom);
                cueType.GetField("Top",hidden).SetValue(cue,bottom+1.3f);
                cueType.GetField("StartBeat",hidden).SetValue(cue,1f);
                cueType.GetField("Bass",hidden).SetValue(cue,pitch<60);
                cueType.GetField("Order",hidden).SetValue(cue,1);
                cues.Add(cue);
            }
            var body=(Mesh)Field("fallingMesh");
            var labels=(Mesh)Field("fallingLabels");
            void Draw(bool projected,Vector3 up)
            {
                var bars=Field(projected?"projectedBars":"noteBars");
                bars.GetType().GetMethod("Draw",hidden).Invoke(bars,new object[]{body,cues,find,up,labels,font,true,2.4f});
            }
            void Verify(bool projected,Vector3 up)
            {
                foreach(int pitch in new[]{60,61})
                {
                    cues.Clear(); Cue(pitch); Draw(projected,up);
                    var surface=find.DynamicInvoke(pitch);
                    var type=surface.GetType();
                    string landing=projected?"ProjectedLanding":"RearLanding";
                    var foot=(Vector3)type.GetField(landing,hidden).GetValue(surface);
                    float radius=(float)type.GetField(landing+"HalfWidth",hidden).GetValue(surface);
                    var origin=projected ? foot+Vector3.up*.002f : foot+Vector3.up*.0009f;
                    float head=projected ? .52f*bottom/2.4f : 1.7f*bottom/6f;
                    var edge=body.vertices.Where(v=>Mathf.Abs(Vector3.Dot(v-origin,up)-head)<.0001f).ToArray();
                    if(edge.Length==0) throw new Exception("Missing leading edge for "+pitch);
                    float width=edge.Max(v=>v.x)-edge.Min(v=>v.x);
                    if(pitch==60 ? width<2*radius*(projected?.86f:.78f)*1.2f : width>.0001f)
                        throw new Exception("Expected a wider flat white head and a pointed black head");
                    string name=PianoPractice.NoteName(pitch);
                    var glyphs=name.Select(c=>{font.GetCharacterInfo(c,out var g,64);return g;}).ToArray();
                    float oldScale=Mathf.Min(.014f/64,.018f/glyphs.Sum(g=>g.advance));
                    float oldWidth=(glyphs.Take(glyphs.Length-1).Sum(g=>g.advance)+glyphs.Last().maxX-glyphs[0].minX)*oldScale;
                    if(labels.vertexCount!=4*name.Length || labels.bounds.size.x<1.35f*oldWidth)
                        throw new Exception("The larger pitch name must include its accidental and octave");
                }
                cues.Clear();
                foreach(int n in new[]{54,57,60,61,62,67}) Cue(n);
                Draw(projected,up);
                // Measure the rendered letters, including the accidental, on each pitch plate.
                var screenUp=projected ? up : (up+Vector3.forward*.65f).normalized;
                int cursor=0;
                var bounds=new System.Collections.Generic.List<Rect>();
                foreach(int n in new[]{54,57,60,61,62,67})
                {
                    int count=PianoPractice.NoteName(n).Length*4;
                    var glyphs=labels.vertices.Skip(cursor).Take(count).ToArray();
                    var rect=Rect.MinMaxRect(glyphs.Min(v=>v.x),glyphs.Min(v=>Vector3.Dot(v,screenUp)),
                        glyphs.Max(v=>v.x),glyphs.Max(v=>Vector3.Dot(v,screenUp)));
                    if(bounds.Any(other=>rect.Overlaps(other)))throw new Exception("Overlapping names on adjacent chord notes");
                    bounds.Add(rect); cursor+=count;
                }
            }
            void Capture(string name)
            {
                var path=Environment.GetEnvironmentVariable("JAM_NOTE_PREVIEW");
                if(string.IsNullOrEmpty(path))return;
                System.IO.Directory.CreateDirectory(path);
                camera.Render(); RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,target.width,target.height),0,0); image.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(path,name+".png"),image.EncodeToPNG());
            }
            camera.backgroundColor=new Color(.025f,.036f,.067f); camera.clearFlags=CameraClearFlags.SolidColor;
            camera.nearClipPlane=.025f; camera.targetTexture=target;
            camera.transform.position=new Vector3(.45f,.40f,-.62f);
            camera.transform.LookAt(new Vector3(.45f,.10f,.13f)); camera.fieldOfView=29;
            Verify(false,Vector3.up); Capture("fitted-chord");
            foreach(var renderer in host.GetComponentsInChildren<MeshRenderer>())renderer.enabled=false;
            camera.transform.rotation=Quaternion.Euler(5,0,0);
            var forward=typeof(PianoOverlay).GetMethod("DrawForwardKeyboard",hidden);
            forward.Invoke(overlay,new object[]{true,camera.transform,null,music});
            body=(Mesh)Field("projectedNotes"); labels=(Mesh)Field("projectedNames");
            var lane=Quaternion.Euler(62,0,0)*Vector3.RotateTowards(Vector3.up,Vector3.forward,15*Mathf.Deg2Rad,0);
            Verify(true,lane); Capture("projected-chord");
            Debug.Log("Falling notes passed width, flat and pointed heads, pitch lettering and close chord spacing in both keyboard views.");
        }
        finally
        {
            RenderTexture.active=oldTarget; camera.targetTexture=null;
            UnityEngine.Object.DestroyImmediate(camera.gameObject); UnityEngine.Object.DestroyImmediate(image); UnityEngine.Object.DestroyImmediate(target);
            overlay.Clear(); UnityEngine.Object.DestroyImmediate(host); UnityEngine.Object.DestroyImmediate(ink);
        }
    }

    public static void NumberedMenu()
    {
        const string vrPref="Jam.ImmersiveStage";
        int prior=PlayerPrefs.GetInt(vrPref,-1);
        PlayerPrefs.DeleteKey(vrPref);
        var host=new GameObject("Numbered menu check");
        var ink=new Material(Resources.Load<Shader>("PianoInk"));
        var overlay=new PianoOverlay(host.transform,ink);
        var music=host.AddComponent<PianoPractice>();
        var map=PianoSegmenter.Layout(52,21);
        var bed=new[]{Vector3.zero,Vector3.right,Vector3.right+.15f*Vector3.forward,.15f*Vector3.forward};
        const BindingFlags methods=BindingFlags.Instance|BindingFlags.NonPublic;
        try
        {
            overlay.SetMap(map,bed);
            var type=typeof(PianoOverlay).Assembly.GetType("PianoTutorialMenu",true);
            var menu=Activator.CreateInstance(type,methods,null,new object[]{host.transform,overlay,music,
                (Action<Renderer,Color>)((r,c)=>{}),null,null,(Action)(()=>{}),null,null,(Action)(()=>{})},null);
            type.GetMethod("Show",methods).Invoke(menu,new object[]{false,-1});
            var labels=host.GetComponentsInChildren<MeshFilter>().Single(f=>f.name=="Keytop note names").sharedMesh;
            void Count(int n){if(labels.vertexCount!=4*n)throw new Exception("Expected "+n+" numbered keys");}
            void Tap(params int[] pitches)=>type.GetMethod("SelectNotes",methods).Invoke(menu,
                new object[]{new System.Collections.Generic.HashSet<int>(pitches)});
            Count(6); // Four choices, next page, back.
            Tap(60,64,67);Count(6);
            Tap(69);Count(6);Tap(72);Count(6);Tap(71);Count(7);Tap(67);Count(6);
            Tap(65);Count(3); // A major, Tonnetz and back.
            Tap(74);Count(6);
            Tap(71);Tap(71);Tap(71);
            string VrRow()=>(string)type.GetMethod("SpokenRow",methods).Invoke(menu,new object[]{2});
            if(!VrRow().Contains("Tutorial full VR · On"))throw new Exception("Expected VR by default");
            Tap(64);
            var saved=new PianoOverlay(host.transform,ink);
            if(!VrRow().Contains("Tutorial full VR · Off") ||
                (bool)typeof(PianoOverlay).GetProperty("ImmersiveRequested",methods).GetValue(saved))
                throw new Exception("VR opt-out did not persist");
            Tap(64);
            if(PlayerPrefs.GetInt(vrPref)!=1)throw new Exception("Menu failed to re-enable VR");
            type.GetMethod("Close",methods).Invoke(menu,null);
            var cornerType=typeof(PianoOverlay).Assembly.GetType("PianoMiddleCorners",true);
            var corners=Activator.CreateInstance(cornerType,methods,null,new object[]{host.transform,ink},null);
            cornerType.GetMethod("Begin",methods).Invoke(corners,new object[]{bed,map});
            cornerType.GetMethod("Draw",methods).Invoke(corners,new object[]{host.transform,overlay});
            var arrows=(LineRenderer[])cornerType.GetField("arrows",methods).GetValue(corners);
            var axes=new[]{Vector3.left,Vector3.right,Vector3.up,Vector3.down,Vector3.back,Vector3.forward};
            for(int i=0;i<axes.Length;i++)
                if(!arrows[i].enabled || Vector3.Dot(axes[i],(arrows[i].GetPosition(1)-arrows[i].GetPosition(0)).normalized)<.999f)
                    throw new Exception("Calibration arrow direction "+i);
            var approach=new Vector3(.40f,-.6f,.6f).normalized;
            int Pick(object owner,string method,Vector3 point) => (int)owner.GetType().GetMethod(method,methods)
                .Invoke(owner,new object[]{new Ray(point-approach,approach)});
            for(int i=0;i<arrows.Length;i++)
            {
                var center=(arrows[i].GetPosition(0)+arrows[i].GetPosition(1))*.5f;
                if(Pick(corners,"Hit",center)!=new[]{50,52,53,55,57,59}[i]) throw new Exception("Arrow picking "+i);
            }
            var next=(TextMesh)cornerType.GetField("next",methods).GetValue(corners);
            if(Pick(corners,"Hit",next.transform.position)!=62) throw new Exception("Next picking");
            var guideType=typeof(PianoOverlay).Assembly.GetType("PianoFitGuide");
            var guide=Activator.CreateInstance(guideType,methods,null,new object[]{host.transform,ink},null);
            guideType.GetMethod("Begin",methods).Invoke(guide,new object[]{map});
            var tiles=(Transform[])guideType.GetField("tiles",methods).GetValue(guide);
            foreach(bool canRate in new[]{false,true})
            {
                guideType.GetMethod("Show",methods).Invoke(guide,new object[]{bed,host.transform,canRate});
                for(int i=0;i<tiles.Length;i++)
                {
                    int expected=!canRate && i==3 ? -1 : new[]{60,62,64,65}[i];
                    if(Pick(guide,"FeedbackHit",tiles[i].position)!=expected) throw new Exception("Feedback tile picking "+i);
                }
            }
            // Nudging the first corner translates the rendered keybed. Every cue
            // must follow its key, including across the original arrow height.
            var before=arrows.Select(a=>a.GetPosition(0)).ToArray();
            var move=cornerType.GetMethod("Move",methods);
            void Nudge(int note)
            {
                if(!(bool)move.Invoke(corners,new object[]{note}))throw new Exception("Nudge rejected");
                overlay.SetTrackedPose((Vector3[])cornerType.GetMethod("Fit",methods).Invoke(corners,null));
                cornerType.GetMethod("Draw",methods).Invoke(corners,new object[]{host.transform,overlay});
            }
            for(int j=0;j<10;j++)Nudge(53);
            for(int i=0;i<arrows.Length;i++)
                if(Vector3.Distance(arrows[i].GetPosition(0),before[i]+Vector3.up*.010f)>.0001f)
                    throw new Exception("Calibration arrow detached from raised key surface: "+i);
            for(int j=0;j<10;j++)Nudge(55);
            bool Previous()=>(bool)cornerType.GetMethod("Previous",methods).Invoke(corners,null);
            if(Previous())throw new Exception("Back should stop at first landmark");
            var accept=cornerType.GetMethod("Accept",methods);
            accept.Invoke(corners,new object[]{true});
            accept.Invoke(corners,new object[]{true});
            if(!Previous() || !Previous() || Previous())throw new Exception("Previous landmark navigation");
            for(int axis=0;axis<3;axis++)
            {
                Vector3[] rotated=null;
                Func<Vector3[],bool> apply=pose=>{rotated=pose;return true;};
                var rotate=cornerType.GetMethod("Rotate",methods);
                rotate.Invoke(corners,new object[]{2*axis,apply});
                if(Vector3.Distance(rotated[2],bed[2])<.0001f ||
                    Mathf.Abs(Vector3.Distance(rotated[0],rotated[2])-Vector3.Distance(bed[0],bed[2]))>.00001f)
                    throw new Exception("Expected rigid rotation");
                rotate.Invoke(corners,new object[]{2*axis+1,apply});
                for(int j=0;j<4;j++)if(Vector3.Distance(rotated[j],bed[j])>.00001f)
                    throw new Exception("Reverse rotation failed");
            }
            Debug.Log("Numbered menu, previous landmark and rigid rotations passed");
        }
        finally
        {
            if(prior<0)PlayerPrefs.DeleteKey(vrPref);else PlayerPrefs.SetInt(vrPref,prior);
            PlayerPrefs.Save();
            overlay.Clear();UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(ink);
        }
    }

    public static void ImmersiveStage()
    {
        var host=new GameObject("Immersive stage check");
        var ink=new Material(Resources.Load<Shader>("PianoInk"));
        var overlay=new PianoOverlay(host.transform,ink);
        var music=host.AddComponent<PianoPractice>();
        var setStage=typeof(PianoOverlay).GetMethod("SetImmersion",BindingFlags.NonPublic|BindingFlags.Instance);
        try
        {
            overlay.SetMap(PianoSegmenter.Layout(52,21),new[]{Vector3.zero,Vector3.right,Vector3.right+.15f*Vector3.forward,.15f*Vector3.forward});
            music.StartExercise(PianoPractice.GuideTones);
            music.NoteOn(60,42); music.NoteOn(64,95); music.NoteOn(67,120);
            overlay.Highlight(music);
            setStage.Invoke(overlay,new object[]{true,music});
            var renderers=host.GetComponentsInChildren<MeshRenderer>();
            var sky=renderers.Single(r=>r.name=="Aurora sky");
            var spectrum=((Texture2D)sky.sharedMaterial.GetTexture("_Notes")).GetPixels(0,0,256,1);
            var c=spectrum.Max(v=>v.r>2*v.g && v.r>2*v.b?v.a:0);
            var e=spectrum.Max(v=>v.g>2*v.r && v.g>2*v.b?v.a:0);
            var g=spectrum.Max(v=>v.b>v.g && v.g>v.r*1.5f?v.a:0);
            if(c<=0 || e<=c || g<=e)throw new Exception($"Chord lost pitch or velocity: {c}, {e}, {g}");
            bool flames=renderers.Any(r=>r.name=="Rear rail flames");
            var surfaces=renderers.Single(r=>r.name=="Key faces and contours").GetComponent<MeshFilter>().sharedMesh;
            if(!surfaces.colors32.Any(c=>c.a==255 && c.r>170) ||
                !surfaces.colors32.Any(c=>c.a==255 && c.r<70) ||
                flames || sky.transform.localScale.x<10)
                throw new Exception("Immersive key faces or effect placement");
            foreach(var renderer in new[]{sky})
                if(UnityEditor.ShaderUtil.ShaderHasError(renderer.sharedMaterial.shader))
                    throw new Exception("Stage shader error: "+renderer.name);
            setStage.Invoke(overlay,new object[]{false,music});
            if(sky.gameObject.activeSelf)
                throw new Exception("Stage remained visible");
            setStage.Invoke(overlay,new object[]{true,music});
            if(host.GetComponentsInChildren<MeshRenderer>().Count(r=>r.name=="Aurora sky")!=1)
                throw new Exception("Repeated toggle duplicated sky");
            // Start a new run so the 30 Hz animation updates immediately in batch mode.
            music.StartExercise(PianoPractice.GuideTones);
            overlay.Highlight(music);
            if(host.GetComponentsInChildren<MeshFilter>().Any(f=>f.name=="Performance aurora"))
                throw new Exception("Unexpected foreground curtain");
            music.NoteOff(60);music.NoteOff(64);music.NoteOff(67);
            music.StartExercise(PianoPractice.GuideTones);
            music.NoteOn(72,110);
            const BindingFlags hidden=BindingFlags.NonPublic|BindingFlags.Instance;
            var rendererState=typeof(PianoOverlay).GetField("aurora",hidden).GetValue(overlay);
            var auroraType=rendererState.GetType();
            var sample=auroraType.GetMethod("SampleNotes",hidden);
            var crests=(Color[,])auroraType.GetField("ripples",hidden).GetValue(rendererState);
            var at=Time.unscaledTime;
            sample.Invoke(rendererState,new object[]{music,1f,at});
            int peak=Enumerable.Range(0,crests.GetLength(1)).OrderByDescending(i=>crests[0,i].a).First();
            if(crests[0,peak].a<=0 || crests[4,peak].a!=0)throw new Exception("Strike must begin on the nearest ribbon");
            sample.Invoke(rendererState,new object[]{music,1f,at+.24f});
            if(crests[4,peak].a<=crests[0,peak].a || crests[0,peak+12].a<=crests[0,peak].a)
                throw new Exception("Strike must travel outward and reach the rear ribbon");
            Debug.Log("Immersive stage check passed");
        }
        finally {overlay.Clear();UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(ink);}
    }


    public static void VerifyAlignmentTriggers()
    {
        var origin = new Vector3(.4f, .83f, -.2f);
        var facing = Quaternion.Euler(2, 35, -3);
        var across = facing * Vector3.right;
        var away = facing * Vector3.forward * .15f;
        var bed = new[] { origin, origin + across, origin + across + away, origin + away };
        var original = (Vector3[])bed.Clone();
        var display = new Vector3[4];
        var alignment = new PianoAlignment();
        void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
        foreach (var tool in new[] { PianoAlignment.Tool.Slide, PianoAlignment.Tool.Height,
                                      PianoAlignment.Tool.Turn, PianoAlignment.Tool.Tilt })
        {
            alignment.Select(tool, 0f);
            Check(!alignment.Sample(bed, Vector2.one, .4f, .016f, display), "A held stick edited on trigger selection");
            Check(Vector3.Distance(display[0], bed[0]) > .001f, "Missing keyboard movement for " + tool);
            for (int i=0;i<4;i++) Check(bed[i] == original[i], "Preview changed the working fit");
            Check(!alignment.Sample(bed, Vector2.zero, 2f, .016f, display) && !alignment.Demonstrating, "Preview did not end");
            for (int i=0;i<4;i++) Check(display[i] == bed[i], "Preview did not return to placement");
            alignment.Select(tool, 3f);
            alignment.Sample(bed, Vector2.zero, 3f, .016f, display);
            Check(alignment.Sample(bed, Vector2.one.normalized, 3.3f, .04f, display) && !alignment.Demonstrating,
                "Intentional movement did not take over from preview");
            var centreShift = (display[0]+display[2]-bed[0]-bed[2])*.5f;
            if (tool == PianoAlignment.Tool.Height)
                Check(Vector3.Dot(centreShift, facing*Vector3.up) > .001f, "Height axis");
            else if (tool == PianoAlignment.Tool.Slide)
                Check(Vector3.Dot(centreShift, across) > .001f && Vector3.Dot(centreShift, away.normalized) > .001f, "Slide axes");
            else
                Check(centreShift.magnitude < .00001f && Vector3.Distance(display[0], bed[0]) > .0001f, "Rotation pivot");
            Check(Mathf.Abs(Vector3.Distance(display[0],display[2])-Vector3.Distance(bed[0],bed[2])) < .00001f, "Keyboard dimensions changed");
        }
        Debug.Log("Four trigger previews, automatic return, stick takeover and placement geometry passed.");
    }

    public static void VerifyCornerPins()
    {
        void Check(bool value, string message)
        {
            if (!value) throw new Exception(message);
        }

        var pins = new PianoCornerPins();
        var rotation = Quaternion.Euler(4, 72, -3);
        var origin = new Vector3(-.45f, .83f, .35f);
        Vector3[] Bed(float width, float depth) => new[] {
            origin, origin + rotation * new Vector3(width, 0, 0),
            origin + rotation * new Vector3(width, 0, depth), origin + rotation * new Vector3(0, 0, depth)
        };
        foreach (var (keys, whites, lowest) in new[] { (88,52,21), (76,45,28), (61,36,36), (49,29,36), (37,22,48), (25,15,48) })
        {
            pins.Reset();
            var corners = Bed(whites * .0235f, .148f);
            foreach (var corner in corners) Check(pins.Pin(corner), pins.Error);
            Check(pins.KeyCount == keys && pins.LowestMidi == lowest && pins.WhiteCount == whites, "Estimated keyboard format");
            var map = PianoSegmenter.Layout(pins.WhiteCount, pins.LowestMidi);
            Check(map.Keys.Length == keys && map.Keys[0].Midi == lowest && map.Keys[keys-1].Midi == lowest+keys-1, "Playable MIDI range");
            for (int i=0; i<4; i++) Check(Vector3.Distance(pins.Rectangle[i], corners[i]) < .0001f, "Oriented corner coordinates");
            Check(!pins.Pin(origin) && pins.Count == 4, "Completed rectangle accepts no extra pins");
        }

        var mini = Bed(.58f, .10f);
        pins.Reset();
        pins.Undo();
        Check(!pins.Pin(new Vector3(float.NaN, 0, 0)) && pins.Count == 0, "Nonfinite pin");
        Check(pins.Pin(mini[0]) && !pins.Pin(mini[0]) && pins.Count == 1, "Duplicate front corner");
        Check(pins.Pin(mini[1]) && !pins.Pin(mini[1] - (mini[2]-mini[1])) && pins.Count == 2, "Back edge on the wrong side");
        Check(pins.Pin(mini[2]) && !pins.Pin(mini[2]) && pins.Count == 3, "Crossed or repeated last corner");
        Check(pins.Pin(mini[3]+Vector3.up*.004f), "Noisy fourth pin");
        Check(Mathf.Abs(pins.Width-.58f)<.004f && Mathf.Abs(pins.Depth-.10f)<.004f, "Dimensions with placement noise");
        Check(Mathf.Abs(Vector3.Dot((pins.Rectangle[1]-pins.Rectangle[0]).normalized,
            (pins.Rectangle[3]-pins.Rectangle[0]).normalized)) < .0001f, "Perpendicular fitted edges");
        int estimate = pins.KeyCount;
        for (int i=0; i<6; i++) pins.ChangeFormat(1);
        Check(pins.KeyCount == estimate, "Key count wraps through all supported layouts");
        pins.ChangeFormat(1);
        Check(pins.KeyCount != estimate, "Mini-key override");
        pins.ChangeFormat(-1);
        Check(pins.KeyCount == estimate, "Key count can be corrected in either direction");
        pins.Undo();
        Check(pins.Count == 3 && pins.Rectangle == null && pins.Pin(mini[3]), "Undo and replace last pin");
        pins.Reset();
        Check(pins.Count == 0 && pins.Rectangle == null && pins.Error == null, "A new placement clears all prior pins");
        // Exercise the same Settings row that a returning player uses to replace a saved placement.
        var host = new GameObject("Corner placement menu check");
        var ink = new Material(Resources.Load<Shader>("PianoInk"));
        var overlay = new PianoOverlay(host.transform, ink);
        try
        {
            var music = host.AddComponent<PianoPractice>();
            var type = typeof(PianoPractice).Assembly.GetType("PianoTutorialMenu", true);
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var menu = Activator.CreateInstance(type, flags, null, new object[] {
                host.transform, overlay, music, (Action<Renderer,Color>)((r,c)=>{}), null, null, (Action)(()=>{}), null, null
            }, null);
            bool requested = false;
            type.GetEvent("PinKeyboardRequested", flags).GetAddMethod(true).Invoke(menu,
                new object[] { (Action)(()=> requested = true) });
            type.GetMethod("Show", flags).Invoke(menu, new object[] { false });
            var select = type.GetMethod("Select", flags);
            select.Invoke(menu, new object[] { 3 });
            var label = (string)type.GetMethod("SpokenRow", flags).Invoke(menu, new object[] { 3 });
            Check(label.Contains("Pin keyboard corners"), "Placement action is visible in Settings");
            select.Invoke(menu, new object[] { 3 });
            Check(requested, "Selecting the Settings action requests a fresh placement");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(host);
            UnityEngine.Object.DestroyImmediate(ink);
        }
        Debug.Log("Four-corner keyboard placement passed for six sizes, noise, undo, format selection and the Settings action.");
    }

    public static void VerifyKeyboardGeometry()
    {
        // Use the same public renderer entry points as calibration and live refinements.
        var host=new GameObject("Geometry verification");
        var ink=new Material(Resources.Load<Shader>("PianoInk"));
        var overlay=new PianoOverlay(host.transform,ink);
        try
        {
            var board=new[]{Vector3.zero,Vector3.right,Vector3.right+.15f*Vector3.forward,.15f*Vector3.forward};
            var corner=typeof(PianoOverlay).GetMethod("WhiteCorner",BindingFlags.Instance|BindingFlags.NonPublic);
            Vector3 Corner(bool right,bool rear)=>(Vector3)corner.Invoke(overlay,new object[]{108,right,rear});
            var map=PianoSegmenter.Layout(52,21);
            var end=map.Keys.Last().Polygon;
            end[1].x+=.16f/52; end[2].y-=.05f;
            overlay.SetMap(map,board);
            if(Math.Abs(Corner(true,false).x-Corner(false,false).x-1f/52)>.00001f ||
                Vector3.Distance(Corner(true,true),board[2])>.00001f)throw new Exception("Initial C8 size");
            void Reject(Action<PianoSegmenter.Key[]> damage)
            {
                var bad=PianoSegmenter.Layout(52,21);
                damage(bad.Keys);
                if(overlay.TryUpdateGeometry(bad,board) || Vector3.Distance(Corner(true,true),board[2])>.00001f)
                    throw new Exception("Malformed refinement accepted or changed the rendered fit");
            }
            Reject(keys=>keys[39].Polygon[1].x+=.16f/52);
            Reject(keys=>{foreach(var k in keys.Where(k=>k.Midi==65))for(int i=0;i<k.Polygon.Length;i++)k.Polygon[i].y*=.8f;});
            Reject(keys=>keys[1].Midi++);
            Reject(keys=>{foreach(var k in keys.Where(k=>k.Midi==61))for(int i=0;i<4;i++)k.Polygon[i].x+=1f/52;});
            if(!overlay.TryUpdateGeometry(PianoSegmenter.Layout(52,21),board))throw new Exception("Valid fit rejected");
            Debug.Log("Keyboard geometry verifier passed");
        }
        finally{overlay.Clear();UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(ink);}
    }

    public static void VerifyMenuKeyRelease()
    {
        var host = new GameObject("Menu key release check");
        var ink = new Material(Resources.Load<Shader>("PianoInk"));
        var overlay = new PianoOverlay(host.transform, ink);
        try
        {
            overlay.SetMap(PianoSegmenter.Layout(52,21), new[] { Vector3.zero, Vector3.right,
                Vector3.right + .15f*Vector3.forward, .15f*Vector3.forward });
            Mesh Surface(string name) => (Mesh)typeof(PianoOverlay).GetField(name, BindingFlags.Instance|BindingFlags.NonPublic).GetValue(overlay);
            bool hadNames=overlay.ShowNames;
            if(hadNames) overlay.ToggleNames();
            try { CheckMenuKeyRelease(overlay,host.AddComponent<PianoPractice>(),Surface); }
            finally { if(overlay.ShowNames!=hadNames) overlay.ToggleNames(); }
            Debug.Log("Menu opening restores the calibrated chord geometry and note labels.");
        }
        finally { UnityEngine.Object.DestroyImmediate(host); UnityEngine.Object.DestroyImmediate(ink); }
    }

    private static void CheckMenuKeyRelease(PianoOverlay overlay, PianoPractice practice, Func<string,Mesh> Surface)
    {
        void Check(bool ok,string why) { if(!ok) throw new Exception(why); }
        overlay.ToggleNames();
        var restKeys=Surface("surfaceMesh").vertices;
        var restNames=Surface("textMesh").vertices;
        var animate=typeof(PianoOverlay).GetMethod("AnimateKeys",BindingFlags.Instance|BindingFlags.NonPublic);
        void Travel()=>animate.Invoke(overlay,new object[]{practice,.1f});
        practice.NoteOn(60,90);
        Travel();
        var whiteDown=Surface("surfaceMesh").vertices;
        float Dip(Vector3[] before,Vector3[] after)=>before.Zip(after,(a,b)=>a.y-b.y).Max();
        Check(Mathf.Abs(Dip(restKeys,whiteDown)-.010f)<.0005f,"White front travels 10 mm");
        Check(Dip(restNames,Surface("textMesh").vertices)>.005f,"Key name rides the pressed key");
        practice.NoteOn(61,90);
        Travel();
        Check(Mathf.Abs(Dip(whiteDown,Surface("surfaceMesh").vertices)-.008f)<.0005f,"Adjacent black key moves independently in a chord");
        practice.NoteOff(61);
        practice.SetMenuOpen(true);
        Travel();
        Check(restKeys.SequenceEqual(Surface("surfaceMesh").vertices),"Keybed returns to its calibrated rest geometry");
        Check(restNames.SequenceEqual(Surface("textMesh").vertices),"Note names return to rest with the keys");
        practice.SetMenuOpen(false);
        overlay.ToggleNames();
    }

    public static void Run()
    {
        const string pref="Jam.KeyNames";
        const string fitterPref="Jam.ShowFitter";
        bool hadFitter=PlayerPrefs.HasKey(fitterPref);
        int oldFitter=PlayerPrefs.GetInt(fitterPref);
        bool had=PlayerPrefs.HasKey(pref);
        int old=PlayerPrefs.GetInt(pref);
        try
        {
            PlayerPrefs.DeleteKey(pref);
            PlayerPrefs.DeleteKey(fitterPref);
            var host=new GameObject("Overlay check");
            var overlay=new PianoOverlay(host.transform,new Material(Resources.Load<Shader>("PianoInk")));
            overlay.SetMap(PianoSegmenter.Layout(52,21),new[]{Vector3.zero,Vector3.right,Vector3.right+.15f*Vector3.forward,.15f*Vector3.forward});
            Mesh Surface(string name)=>(Mesh)typeof(PianoOverlay).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(overlay);
            void Check(bool ok,string why){if(!ok)throw new Exception(why);}
            Vector3[] bed = {Vector3.zero,Vector3.right,Vector3.right+Vector3.forward*.15f,Vector3.forward*.15f};
            var guideType=typeof(QuestPianoApp).Assembly.GetType("PianoFitGuide",true);
            const BindingFlags guideFlags=BindingFlags.Instance|BindingFlags.NonPublic;
            var guide=Activator.CreateInstance(guideType,guideFlags,null,
                new object[]{host.transform,new Material(Resources.Load<Shader>("PianoInk"))},null);
            var seat=new Vector3(.5f,.055f,.235f);
            guideType.GetMethod("Seat",guideFlags).Invoke(guide,new object[]{seat});
            var figure=(Transform)guideType.GetField("figure",guideFlags).GetValue(guide);
            var mount=(Transform)guideType.GetProperty("MenuMount",guideFlags).GetValue(guide);
            foreach(var target in new[]{Vector3.right,new Vector3(0,0,1)})
            {
                guideType.GetMethod("PointAt",guideFlags).Invoke(guide,new object[]{host.transform,target,"Corner","Look here"});
                var laser=(LineRenderer)guideType.GetField("baton",guideFlags).GetValue(guide);
                Check(!laser.enabled || Vector3.ProjectOnPlane(laser.GetPosition(1)-target,(target-host.transform.position).normalized).magnitude>=.0349f,"Laser clears target sightline");
                Check(figure.position==seat && mount.parent==figure,"Guide and menu stay seated for both viewing directions");
            }
            var c8=PianoSegmenter.Layout(52,21).Keys.Last();
            Check(c8.Midi==108 && c8.Polygon.Length==4 && c8.Polygon[0].x==c8.Polygon[3].x &&
                c8.Polygon[1].x==c8.Polygon[2].x,"C8 has parallel sides and full rear width");
            var cornerGetter=typeof(PianoOverlay).GetMethod("WhiteCorner",BindingFlags.NonPublic|BindingFlags.Instance);
            var rearRight=(Vector3)cornerGetter.Invoke(overlay,new object[]{108,true,true});
            Check(Vector3.Distance(rearRight,bed[2])<.00001f,"C8 rear landmark matches rendered outside vertex");
            var refined=PianoSegmenter.Layout(52,21);
            var endKey=refined.Keys.Last();
            endKey.Polygon[1].x+=.16f/52;
            endKey.Polygon[2].y-=.05f;
            endKey.Polygon[2].x-=.003f;
            endKey.Polygon[3].x+=.002f;
            Check(overlay.TryUpdateGeometry(refined,bed),"Refined end-key map");
            var previous=refined.Keys[refined.Keys.Length-2].Polygon;
            Check(Mathf.Abs(endKey.Polygon[1].x-endKey.Polygon[0].x-(previous[1].x-previous[0].x))<.000001f &&
                endKey.Polygon[2].y==previous[2].y,"C8 matches B7 pitch and depth after a casing-edge error");
            foreach(bool high in new[]{false,true})
            {
                var rear=(Vector3)cornerGetter.Invoke(overlay,new object[]{108,high,true});
                var front=(Vector3)cornerGetter.Invoke(overlay,new object[]{108,high,false});
                Check(Mathf.Abs(rear.x-front.x)<.00001f,"Measured C8 preserves both parallel sides");
            }
            overlay.SetMap(PianoSegmenter.Layout(52,21),bed);
            var cornerType=typeof(QuestPianoApp).Assembly.GetType("PianoMiddleCorners",true);
            const BindingFlags cornerFlags=BindingFlags.Instance|BindingFlags.NonPublic;
            var controls=Activator.CreateInstance(cornerType,cornerFlags,null,
                new object[]{host.transform,new Material(Resources.Load<Shader>("PianoInk"))},null);
            var begin=cornerType.GetMethod("Begin",cornerFlags);
            var move=cornerType.GetMethod("Move",cornerFlags);
            var fitCorners=cornerType.GetMethod("Fit",cornerFlags);
            Check((bool)begin.Invoke(controls,new object[]{bed,PianoSegmenter.Layout(52,21)}),"Middle C controls available");
            var nudge=cornerType.GetField("nudge",cornerFlags);
            int[] controlNotes={50,52,53,55,57,59};
            Vector3[] directions={Vector3.left,Vector3.right,Vector3.up,Vector3.down,Vector3.back,Vector3.forward};
            for(int i=0;i<6;i++)
            {
                var before=(Vector3)nudge.GetValue(controls);
                move.Invoke(controls,new object[]{controlNotes[i]});
                Check(Vector3.Distance((Vector3)nudge.GetValue(controls)-before,.001f*directions[i])<1e-6f,"Edge direction");
            }
            move.Invoke(controls,new object[]{53});
            var live=(Vector3[])fitCorners.Invoke(controls,null);
            for(int i=0;i<4;i++)Check(Vector3.Distance(live[i],bed[i]+.001f*Vector3.up)<1e-6f,"Nudge moves mesh before confirmation");
            Check(cornerType.GetProperty("LastAccepted",cornerFlags).GetValue(controls)==null,"Preview does not label training data");
            var accept=cornerType.GetMethod("Accept",cornerFlags);
            Check(!(bool)accept.Invoke(controls,new object[]{false}),"Confirm advances to another edge");
            var raised=(Vector3[])fitCorners.Invoke(controls,null);
            for(int i=0;i<4;i++)Check(Vector3.Distance(raised[i],bed[i]+.001f*Vector3.up)<1e-6f,"Confirmed edge transfers to next prediction");
            for(int index=1;index<8;index++)
                Check((bool)accept.Invoke(controls,new object[]{false})==(index==7),"Six corners plus black length and width");
            raised=(Vector3[])fitCorners.Invoke(controls,null);
            for(int i=0;i<4;i++)Check(Vector3.Distance(raised[i],bed[i]+.001f*Vector3.up)<.00002f,"Six-point fit preserves a shared offset");
            var landmarkMap=PianoSegmenter.Layout(52,21);
            var savedType=typeof(QuestPianoApp).GetNestedType("SavedFit",BindingFlags.NonPublic);
            var snapshot=Activator.CreateInstance(savedType,true);
            string uuid=Guid.NewGuid().ToString();
            landmarkMap.Keys[1].MeasuredHeight=.0123f;
            savedType.GetField("uuid").SetValue(snapshot,uuid);
            savedType.GetField("local").SetValue(snapshot,bed);
            savedType.GetField("map").SetValue(snapshot,landmarkMap);
            var loaded=JsonUtility.FromJson(JsonUtility.ToJson(snapshot),savedType);
            var savedMap=(PianoSegmenter.Result)savedType.GetField("map").GetValue(loaded);
            Check((string)savedType.GetField("uuid").GetValue(loaded)==uuid &&
                ((Vector3[])savedType.GetField("local").GetValue(loaded)).SequenceEqual(bed) &&
                savedMap.Keys.Length==88 && savedMap.Keys[1].MeasuredHeight==.0123f &&
                savedMap.Keys.Zip(landmarkMap.Keys,(l,r)=>l.Midi==r.Midi && l.Polygon.SequenceEqual(r.Polygon)).All(v=>v),
                "Saved fit preserves anchor, corners and all key shapes");
            var shifted=PianoSegmenter.Layout(52,21);
            var shiftTips=typeof(PianoSegmenter).GetMethod("ShiftBlackTips",BindingFlags.Static|BindingFlags.NonPublic);
            Check((bool)shiftTips.Invoke(null,new object[]{shifted,.001f/.15f}) && overlay.TryUpdateGeometry(shifted,bed),"Shorter black profile validates across the keyboard");
            for(int i=0;i<shifted.Keys.Length;i++)
            {
                var key=shifted.Keys[i];var original=landmarkMap.Keys[i];
                if(!key.IsBlack)continue;
                Check(key.Polygon[2]==original.Polygon[2] && Mathf.Abs(key.Polygon[0].y-original.Polygon[0].y-.001f/.15f)<1e-6f &&
                    Mathf.Abs(shifted.Keys[i-1].Polygon[3].y-landmarkMap.Keys[i-1].Polygon[3].y-.001f/.15f)<1e-6f,"Shared tips and notches move together");
            }
            begin.Invoke(controls,new object[]{bed,landmarkMap});
            float middleX=Array.Find(landmarkMap.Keys,k=>k.Midi==60).Polygon[0].x;
            float[] landmarkX={middleX,middleX,1,1,0,0};
            var turn=Quaternion.Euler(3,2,-1);
            var translation=new Vector3(.012f,.003f,-.009f);
            Vector3 Physical(float x,float z)=>translation+turn*(1.02f*x*Vector3.right+.157f*z*Vector3.forward);
            for(int i=0;i<6;i++)
            {
                var prediction=(Vector3[])fitCorners.Invoke(controls,null);
                var predicted=prediction[0]+landmarkX[i]*(prediction[1]-prediction[0])+(i%2)*(prediction[3]-prediction[0]);
                nudge.SetValue(controls,Physical(landmarkX[i],i%2)-predicted);
                accept.Invoke(controls,new object[]{false});
            }
            var recovered=(Vector3[])fitCorners.Invoke(controls,null);
            for(int i=0;i<4;i++)
                Check(Vector3.Distance(recovered[i],Physical(i==1||i==2?1:0,i>=2?1:0))<.0001f,"Recover resized and tilted keyboard");
            var startRendered=cornerType.GetMethod("StartAtRendered",cornerFlags);
            var rendered=cornerType.GetMethod("RenderedCorner",cornerFlags);
            var movable=cornerType.GetMethod("Move",cornerFlags);
            var widthEdit=typeof(PianoSegmenter).GetMethod("AdjustBlackWidth",BindingFlags.Static|BindingFlags.NonPublic);
            var widened=PianoSegmenter.Layout(52,21);
            Check((bool)widthEdit.Invoke(null,new object[]{widened,.0005f}) && overlay.TryUpdateGeometry(widened,bed),"Valid width edit");
            for(int i=0;i<widened.Keys.Length;i++)
            {
                if(!widened.Keys[i].IsBlack)continue;
                var p=widened.Keys[i].Polygon;var priorShape=landmarkMap.Keys[i].Polygon;
                Check(Mathf.Abs(p[1].x-p[0].x-(priorShape[1].x-priorShape[0].x)-.0005f)<1e-6f &&
                    ((p[0]+p[1])-(priorShape[0]+priorShape[1])).magnitude<1e-6f,"Width preserves tip depth and centre");
                Check(Mathf.Abs(widened.Keys[i-1].Polygon[3].x-p[0].x-
                    (landmarkMap.Keys[i-1].Polygon[3].x-priorShape[0].x))<1e-6f,"Width preserves notch clearance");
            }
            begin.Invoke(controls,new object[]{bed,widened});
            Vector3 CurrentCorner()=>(Vector3)rendered.Invoke(controls,new object[]{overlay});
            void Adjust(int note)
            {
                Check((bool)movable.Invoke(controls,new object[]{note}),"Anchor permits movement");
                Check(overlay.TrySetTrackedPose((Vector3[])fitCorners.Invoke(controls,null)),"Render anchor adjustment");
            }
            startRendered.Invoke(controls,new object[]{CurrentCorner()});Adjust(53);
            var frontC=CurrentCorner();
            accept.Invoke(controls,new object[]{true});
            startRendered.Invoke(controls,new object[]{CurrentCorner()});Adjust(59);Adjust(53);
            var rearC=CurrentCorner();
            var cBed=(Vector3[])fitCorners.Invoke(controls,null);
            Check(Mathf.Abs(Vector3.Distance(frontC,rearC)+.00055f-Vector3.Distance(cBed[0],cBed[3]))<.00002f,
                "Confirmed C4 keytop sets white-key depth across the bed");
            accept.Invoke(controls,new object[]{true});
            startRendered.Invoke(controls,new object[]{CurrentCorner()});Adjust(52);Adjust(53);Adjust(59);
            var finalBed=(Vector3[])fitCorners.Invoke(controls,null);
            var depthDirection=(finalBed[3]-finalBed[0]).normalized;
            Check(Vector3.Distance(frontC,(Vector3)cornerGetter.Invoke(overlay,new object[]{60,false,false}))<.00002f &&
                  Vector3.Distance(rearC,(Vector3)cornerGetter.Invoke(overlay,new object[]{60,false,true}))<.00002f &&
                  Mathf.Abs(Vector3.Dot(depthDirection,(finalBed[1]-finalBed[0]).normalized))<1e-5f,"Third point preserves both rendered C4 anchors and square bed");
            accept.Invoke(controls,new object[]{true});
            Check(!(bool)movable.Invoke(controls,new object[]{53}),"Fourth corner cannot warp locked plane");
            overlay.SetTrackedPose(bed);
            var candidate=typeof(QuestPianoApp).GetMethod("FitOption",BindingFlags.Static|BindingFlags.NonPublic);
            for(int k=0;k<7;k++)
            {
                var fit=(Vector3[])candidate.Invoke(null,new object[]{bed,k,1f});
                Check(k!=0 || fit.SequenceEqual(bed),"Automatic fit must be the first choice");
                Check(k==0 || !fit.SequenceEqual(bed),"Alternative must move the fit");
                if(k==1 || k==2)Check(fit[0]==bed[0] && fit[1]==bed[1] &&
                    (k==1 ? fit[2].y<0 : fit[2].y>0),"Tilt follows the label and preserves the front");
                for(int i=0;i<4;i++) for(int j=i+1;j<4;j++)
                    Check(Mathf.Abs(Vector3.Distance(fit[i],fit[j])-Vector3.Distance(bed[i],bed[j]))<.00001f,"Rigid fit choice");
            }
            var feedbackHost=new GameObject("Fit feedback check");
            feedbackHost.SetActive(false);
            var app=feedbackHost.AddComponent<QuestPianoApp>();
            var anchor=new PianoKeyboardAnchor();
            const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
            typeof(PianoKeyboardAnchor).GetField("origin",fields).SetValue(anchor,feedbackHost);
            void Set(string field,object value)=>typeof(QuestPianoApp).GetField(field,fields).SetValue(app,value);
            Vector3[] Preview()=>(Vector3[])typeof(QuestPianoApp).GetField("previewFit",fields).GetValue(app);
            var rate=typeof(QuestPianoApp).GetMethod("ChooseFit",fields);
            void Rate(string action)=>rate.Invoke(app,new[]{Enum.Parse(rate.GetParameters()[0].ParameterType,action)});
            Set("keyboard",anchor);Set("overlay",overlay);Set("comparisonBase",bed);Set("previewFit",bed);
            var steps=(float[])typeof(QuestPianoApp).GetField("fitSteps",fields).GetValue(app);
            for(int i=0;i<steps.Length;i++)steps[i]=1;
            Rate("Next"); Check(Preview()[2].y<0,"First tilt");
            Rate("Worse"); Check(Preview().SequenceEqual(bed),"Worse restores reference");
            Rate("Next"); Check(Preview()[2].y>0,"Rejected tilt reverses direction");
            var good=Preview();
            Rate("Better"); Rate("Next");
            Check(Preview()[2].y>good[2].y && Preview()[2].y-good[2].y<.6f*good[2].y,
                "Better starts a smaller step from the endorsed fit");
            overlay.SetTrackedPose(bed);
            Check(Surface("surfaceMesh").colors32.Any(c=>c.a>0),"Calibration guides");
            overlay.SetCalibrated(true);
            Check(Surface("surfaceMesh").colors32.All(c=>c.a==0),"Idle contours");
            overlay.SetFitterVisible(true);
            Check(overlay.ShowFitter && Surface("surfaceMesh").colors32.Any(c=>c.a>0),"Fitter on");
            overlay.SetFitterVisible(false);
            Check(!overlay.ShowFitter && Surface("surfaceMesh").colors32.All(c=>c.a==0),"Fitter off");
            Check(!overlay.ShowNames && Surface("textMesh").vertexCount==0,"Default labels");
            overlay.ToggleNames();
            Check(overlay.ShowNames && Surface("textMesh").vertexCount>0 && PlayerPrefs.GetInt(pref)==1,"Show names");
            overlay.ToggleNames();
            Check(Surface("textMesh").vertexCount==0,"Hide names");
            var practice=host.AddComponent<PianoPractice>();
            CheckMenuKeyRelease(overlay,practice,Surface);
            overlay.Highlight(practice);
            var colors=Surface("surfaceMesh").colors32;
            Check(colors.Any(c=>c.a>0) && colors.Any(c=>c.a==0),"Played key");
            practice.NoteOff(60);
            practice.StartExercise(PianoPractice.GuideTones);
            var markStrike=typeof(PianoPractice).GetMethod("MarkStrike", BindingFlags.Instance|BindingFlags.NonPublic);
            markStrike.Invoke(practice,new object[]{60,-.18});
            markStrike.Invoke(practice,new object[]{64,0.0});
            markStrike.Invoke(practice,new object[]{67,.18});
            overlay.Highlight(practice);
            Check(!host.GetComponentsInChildren<MeshFilter>().Any(f=>f.name=="Performance aurora"),"Keyboard view stays clear");
            var strikes=Surface("strikeMesh");
            Check(strikes && strikes.vertexCount==20 && strikes.bounds.max.z<0,"A chord should render one timing badge at the near edge");
            var strikeColors=strikes.colors32;
            Check(Array.Exists(strikeColors,c=>c.r==72 && c.g==240),"The badge should show the selected late judgment");
            practice.SetMenuOpen(true);
            overlay.Highlight(practice);
            Check(strikes.vertexCount==0,"Timing effects must clear on opening the menu");
            practice.StartExercise(PianoPractice.TwoHandOde);
            var clock=DateTime.UtcNow;
            var advance=typeof(PianoOverlay).GetMethod("DrawNoteBarsAt",BindingFlags.Instance|BindingFlags.NonPublic);
            var feedback=typeof(PianoOverlay).GetMethod("PaintFeedback",BindingFlags.Instance|BindingFlags.NonPublic);
            void Frame(float seconds)
            {
                clock=clock.AddSeconds(seconds);
                advance.Invoke(overlay,new object[]{practice,seconds,clock});
                feedback.Invoke(overlay,new object[]{practice,-1,Time.unscaledTime});
            }
            Frame(0);
            bool HasTint(byte red, byte green) => Surface("surfaceMesh").colors32.Any(c=>c.a>0 && c.r==red && c.g==green);
            Frame(3f);
            var falling=Surface("fallingMesh");
            Check(falling && falling.vertexCount>0 && falling.bounds.size.y>.01f,"Approaching notes have airborne geometry");
            Check(falling.colors32.Any(c=>c.r==184 && c.g==127) && falling.colors32.Any(c=>c.r==48 && c.g==168),
                "Falling notes distinguish both hands");
            Frame(1.999f);
            // The final four vertices of each fitted key are its landing strip.
            var visualKeys=(System.Collections.IList)typeof(PianoOverlay).GetField("keys",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(overlay);
            var offset=visualKeys[0].GetType().GetField("VertexOffset");
            var pixels=Surface("surfaceMesh").colors32;
            bool LitStrip(int midi,byte red,byte green)
            {
                int end=(int)offset.GetValue(visualKeys[midi-21+1]);
                return pixels.Skip(end-4).Take(4).All(c=>c.a>0 && c.r==red && c.g==green);
            }
            Check(LitStrip(practice.BassTarget,184,127) && LitStrip(practice.TargetNote,48,168) && !HasTint(28,224),
                "Each hand's landing strip lights on its destination key before impact");
            Frame(.002f);
            var hit = (Color32)new Color(.11f,.88f,.62f);
            Check(HasTint(255,255) && !HasTint(hit.r,hit.g),"Contact flashes white without a press");
            int flashVertices = Surface("surfaceMesh").colors32.Count(c=>c.a>0);
            feedback.Invoke(overlay,new object[]{practice,-1,Time.unscaledTime+1f});
            int outlineVertices = Surface("surfaceMesh").colors32.Count(c=>c.a>0);
            Check(HasTint(255,255) && outlineVertices<flashVertices,"Contact settles to white outlines");
            feedback.Invoke(overlay,new object[]{practice,-1,Time.unscaledTime+2f});
            Check(Surface("surfaceMesh").colors32.Count(c=>c.a>0)==outlineVertices,"Waiting note flashed twice");
            var attack=typeof(PianoPractice).GetMethod("NoteOn",BindingFlags.Instance|BindingFlags.NonPublic);
            attack.Invoke(practice,new object[]{64,90,clock});
            Frame(0);
            Check(HasTint(hit.r,hit.g) && HasTint(255,255),"Played E turns green while the missing bass stays white");
            practice.NoteOff(64);
            practice.StartExercise(PianoPractice.RachmaninoffPrelude);
            var tick=typeof(PianoPractice).GetMethod("TickTutorial",BindingFlags.Instance|BindingFlags.NonPublic);
            void Roll(int[] notes)
            {
                foreach (int note in notes) { practice.NoteOn(note,90); practice.NoteOff(note); }
            }
            foreach (var octave in new[]{new[]{33,45,57}, new[]{32,44,56}, new[]{25,37,49}})
            {
                Roll(octave);
                tick.Invoke(practice,new object[]{DateTime.UtcNow.AddSeconds(1)});
            }
            Check(practice.StepIndex==3,"Rachmaninoff six-note checkpoint");
            Frame(12f);
            feedback.Invoke(overlay,new object[]{practice,-1,10f});
            int[] five={52,56,61,64,68};
            Roll(five);
            feedback.Invoke(overlay,new object[]{practice,-1,11f});
            var photo=overlay.CapturePhotoGeometry();
            var photoKeys=(Array)photo.GetType().GetField("Keys",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(photo);
            int Channel(int midi,string field)
            {
                var k=photoKeys.GetValue(midi-21);
                return (int)k.GetType().GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(k);
            }
            Check(five.All(n=>Channel(n,"State")==3 && Channel(n,"FaceAlpha")>0),"Five rolled notes retain green fills");
            Check(Channel(73,"FaceAlpha")==0 && Channel(73,"RimAlpha")==255 && Channel(73,"State")!=3,"Missing high C sharp keeps its outline");
            Roll(new[]{73});
            tick.Invoke(practice,new object[]{DateTime.UtcNow.AddSeconds(1)});
            Check(practice.StepIndex==4,"Final note advances the chord");

            // Middle-C refinement publishes corrected corners without a replacement map.
            var mesh = Surface("surfaceMesh");
            var corners = new[]{Vector3.zero,Vector3.right,Vector3.right+.15f*Vector3.forward,.15f*Vector3.forward};
            float originalRear = mesh.vertices.Max(v=>v.z);
            corners[2].z += .002f;
            corners[3].z += .002f;
            overlay.SetTrackedPose(corners);
            Check(Mathf.Abs(mesh.vertices.Max(v=>v.z)-originalRear-.002f)<.0001f,"Rear vertices missed depth correction");
            float originalRight = mesh.vertices.Max(v=>v.x);
            const float middleC = 23.5f/52;
            for (int i=0;i<4;i++) corners[i].x += (corners[i].x-middleC)*.004f;
            overlay.SetTrackedPose(corners);
            Check(Mathf.Abs(mesh.vertices.Max(v=>v.x)-originalRight-.004f)<.0001f,"Outer vertices missed width correction");
            var local = mesh.vertices;
            var rotation = Quaternion.Euler(9,18,4);
            var shift = new Vector3(.1f,.4f,.2f);
            overlay.SetTrackedPose(corners.Select(c=>rotation*c+shift).ToArray());
            Check(mesh.vertices.SequenceEqual(local),"Rigid movement resized mesh");
            foreach (var end in new[]{(0.001f,21), (1.003f,108)})
            {
                var point = shift + rotation*(corners[0]+new Vector3(end.Item1,0,.151f));
                var normal = rotation*Vector3.up;
                Check(overlay.Hit(new Ray(point+normal*.1f,-normal),out _) == end.Item2,"Corrected rear corner hit wrong key");
            }
            Debug.Log("Jam overlay check passed");
        }
        finally { if(hadFitter)PlayerPrefs.SetInt(fitterPref,oldFitter);else PlayerPrefs.DeleteKey(fitterPref); if(had)PlayerPrefs.SetInt(pref,old);else PlayerPrefs.DeleteKey(pref); PlayerPrefs.Save(); }
    }
}
