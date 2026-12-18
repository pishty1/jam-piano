using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

// Exercise the normal menu route and render the actual in-game view at a known beat.
public static class PianoFlightCheck
{
    public static void Run()
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        object Call(object obj,string method,params object[] args) =>
            obj.GetType().GetMethod(method,hidden).Invoke(obj,args);
        var host=new GameObject("Flight check");
        var ink=new Material(Resources.Load<Shader>("PianoInk"));
        var overlay=new PianoOverlay(host.transform,ink);
        var music=host.AddComponent<PianoPractice>();
        var menuType=typeof(PianoPractice).Assembly.GetType("PianoTutorialMenu");
        int oldSound=PlayerPrefs.GetInt("Jam.FlightSound",-1);
        try
        {
            overlay.SetMap(PianoSegmenter.Layout(52,21),new[]{Vector3.zero,Vector3.right,
                Vector3.right+Vector3.forward*.15f,Vector3.forward*.15f});
            var menu=Activator.CreateInstance(menuType,hidden,null,new object[]{host.transform,overlay,music,
                (Action<Renderer,Color>)((r,c)=>{}),(Action<int,int>)music.StartExercise,null,
                (Action)(()=>{}),null,null,null},null);
            Call(menu,"Show",false,-1);
            Call(menu,"Select",2);
            if(!((string)Call(menu,"SpokenRow",1)).Contains("Paper Flight"))throw new Exception("Library entry missing");
            Call(menu,"Select",1);
            Call(menu,"Select",1);
            if(!((string)Call(menu,"SpokenRow",1)).Contains("Off"))throw new Exception("Mute failed");
            Call(menu,"Select",1); Call(menu,"Select",0); Call(menu,"Close");
            var flight=typeof(PianoPractice).GetProperty("Flight",hidden).GetValue(music);
            if(flight==null)throw new Exception("Menu did not start the flight");
            var clip=Resources.Load<AudioClip>("FlightDrone");
            if(clip==null || clip.channels!=2 || clip.length<7.99f)throw new Exception("Missing stereo background audio");
            var origin=DateTime.UtcNow;
            int clicks=0;
            Action click=()=>clicks++;
            Action<int> demonstrate=_=>{};
            void Tick(float beat)=>Call(flight,"Tick",origin.AddSeconds(beat+4),1f,click,demonstrate);
            void Press(int note)=>Call(flight,"Press",note,1f,false);
            Tick(-4);
            var camRoot=new GameObject("Preview eye");
            camRoot.transform.SetParent(host.transform,false);
            camRoot.transform.localPosition=new Vector3(.5f,.52f,-.34f);
            var cam=camRoot.AddComponent<Camera>();cam.enabled=false;
            cam.fieldOfView=73;cam.nearClipPlane=.025f;cam.farClipPlane=240;
            cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=Color.magenta;
            Call(overlay,"SetImmersion",true,music);overlay.Highlight(music);
            Call(overlay,"DrawFlight",music,true,camRoot.transform);
            Transform Find(string name)=>host.GetComponentsInChildren<Transform>(true).Single(t=>t.name==name);
            var space=Find("Paper Flight space");
            var trail=Find("Timing constellation").GetComponent<MeshFilter>();
            var sky=Find("Celestial sky").GetComponent<Renderer>().sharedMaterial;
            if(sky.GetTexture("_SkyTex")==null || sky.GetTexture("_DustTex")==null || host.GetComponentsInChildren<Transform>().Count(t=>t.name=="Orbital debris")!=3)
                throw new Exception("Space panorama or moving debris missing");
            var keybed=Find("Key faces and contours").GetComponent<MeshRenderer>();
            if(!space.gameObject.activeInHierarchy || !keybed.enabled ||
                host.GetComponentsInChildren<Renderer>().Any(r=>r.name=="Aurora sky"))
                throw new Exception("Chase geometry, real keyboard or exclusive sky failed");
            void DrawAt(float beat)
            {
                Tick(beat);
                Call(overlay,"DrawFlight",music,true,camRoot.transform);
            }
            var lights=Find("Eight-beat lights");
            var lightMaterial=lights.GetComponent<Renderer>().sharedMaterial;
            if(!lightMaterial.shader.isSupported || UnityEditor.ShaderUtil.ShaderHasError(lightMaterial.shader))
                throw new Exception("Beat light shader failed to compile");
            Vector4 Lights()=>lightMaterial.GetVector("_BeatLights");
            void CheckClick(int index,bool countIn)
            {
                var state=Lights();
                if(state.x!=index || state.y<.999f || state.z>.001f || state.w!=(countIn?1:0))
                    throw new Exception("Unexpected beat light on click "+index+" at "+state);
            }
            CheckClick(0,true);
            Call(music,"SetGesturePause",true,origin);
            Call(overlay,"DrawFlight",music,true,camRoot.transform);
            if(Lights().x!=-1 || Lights().y!=0 || Lights().z!=0)throw new Exception("Light still pulsing while paused");
            Call(music,"SetGesturePause",false,origin);
            var right=Find("Right wing");
            var foldAngle=right.localRotation;
            cam.aspect=1280f/820;
            var eye=cam.transform.position;
            foreach(var offset in new[]{Vector3.zero,new Vector3(-.22f,.12f,.08f),new Vector3(.22f,-.12f,-.08f)})
            {
                cam.transform.position=eye+offset;
                foreach(float side in new[]{-1f,1f})
                {
                    var screen=cam.WorldToViewportPoint(lights.TransformPoint(new Vector3(side,0,0)));
                    if(screen.z<=0 || screen.x<.03f || screen.x>.97f || screen.y<.03f || screen.y>.97f)
                        throw new Exception("Beat lights outside the seated view");
                }
            }
            cam.transform.position=eye;
            for(int beat=-3;beat<=0;beat++)
            {
                int before=clicks;
                DrawAt(beat);CheckClick(beat<0?beat+4:0,beat<0);
                if(clicks!=before+1)throw new Exception("Count-in light and click diverged");
            }
            if(trail.sharedMesh.vertexCount!=0)throw new Exception("A silent beat created a timing star");
            Press(48);DrawAt(.5f);
            if(trail.sharedMesh.vertexCount==0 || Lights().y>.01f)throw new Exception("Bass star or pulse fade missing");
            DrawAt(.95f);
            var beforeInput=Lights();
            Press(64);DrawAt(.95f);
            if(beforeInput.z<=.1f || Lights()!=beforeInput || Quaternion.Angle(foldAngle,right.localRotation)>.01f)
                throw new Exception("The preparatory light or stable glide changed on input");
            for(int beat=1;beat<=3;beat++){DrawAt(beat);CheckClick(beat,false);Press(48);}
            Vector3 prior=Find("Chase path").localPosition;
            for(int beat=4;beat<16;beat++)
            {
                DrawAt(beat);CheckClick(beat%8,false);Press(48);
                if(beat==12)Press(60);
                if(beat==14)Press(64);
            }
            if(Vector3.Distance(prior,Find("Chase path").localPosition)<1)throw new Exception("Static chase camera");
            for(int beat=16;beat<=19;beat++){DrawAt(beat);Press(48);}
            Vector3 TargetScreen(string note)
            {
                var label=space.GetComponentsInChildren<TextMesh>().Single(t=>t.text==note);
                var foil=Find(note+" folded foil");
                if(!foil.GetComponent<MeshRenderer>().enabled || Vector3.Distance(label.transform.position,foil.position)>.55f)
                    throw new Exception("The note label did not track its fold");
                return cam.WorldToViewportPoint(foil.position);
            }
            bool GateOpen(int index)=>(bool)Call(flight,"InGate",index);
            DrawAt(19.45f);var approach=TargetScreen("C4");
            if(GateOpen(0))throw new Exception("A target could be hit before its crossing");
            Press(60);DrawAt(20);Press(48);var crossing=TargetScreen("C4");
            if(!GateOpen(0) || Mathf.Abs(crossing.x-.5f)>.02f || Mathf.Abs(crossing.y-.5f)>.04f ||
                Mathf.Abs(crossing.z-5.30f)>.1f || crossing.x-approach.x<.06f)
                throw new Exception("Target did not fly into the front gate on its note");
            DrawAt(20.45f);var exit=TargetScreen("C4");
            if(GateOpen(0) || exit.x-crossing.x<.06f)throw new Exception("Missed target did not fly through and leave the gate");
            DrawAt(21);Press(48);
            if(!GateOpen(1) || Vector3.Distance(crossing,TargetScreen("E4"))>.005f)
                throw new Exception("The second route missed the visible gate");
            string path=Environment.GetEnvironmentVariable("JAM_FLIGHT_PREVIEW");
            if(!string.IsNullOrEmpty(path))
            {
                var rt=new RenderTexture(1280,820,24){antiAliasing=4};
                cam.targetTexture=rt;cam.Render();
                var previous=RenderTexture.active;RenderTexture.active=rt;
                var pixels=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                pixels.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);pixels.Apply();
                System.IO.File.WriteAllBytes(path,pixels.EncodeToPNG());
                RenderTexture.active=previous;cam.targetTexture=null;
                UnityEngine.Object.DestroyImmediate(pixels);UnityEngine.Object.DestroyImmediate(rt);
            }
            var wave=Find("E4 resonance").GetComponent<MeshRenderer>();
            if(wave.enabled || Find("C4 resonance").GetComponent<MeshRenderer>().enabled)
                throw new Exception("A pass or missed note triggered a ripple");
            Press(64);DrawAt(21);
            if(!wave.enabled || Vector3.Distance(cam.WorldToViewportPoint(wave.transform.position),crossing)>.005f)
                throw new Exception("The ripple missed the contact position");
            var contact=wave.transform.localPosition;
            DrawAt(21.18f);
            if(!wave.enabled || Vector3.Distance(wave.transform.localPosition,contact)>.002f)
                throw new Exception("The resonance moved with the chase camera");
            DrawAt(21.70f);
            if(wave.enabled || Find("E4 folded foil").GetComponent<MeshRenderer>().enabled)
                throw new Exception("Resonance outlasted the next cue");
            if(space.GetComponentsInChildren<TextMesh>().Any(t=>t.text=="E4"))throw new Exception("Matched target remained in the gate");
            DrawAt(22);Press(48);DrawAt(22.5f);var otherSide=TargetScreen("F4");
            DrawAt(23);Press(48);
            if(!GateOpen(2) || otherSide.x-TargetScreen("F4").x<.06f)throw new Exception("F4 failed its opposing pass");
            Press(65);DrawAt(24);
            if((float)flight.GetType().GetProperty("Beat",hidden).GetValue(flight)!=0 ||
                (string)flight.GetType().GetProperty("Stage",hidden).GetValue(flight)!="Three-note echo" ||
                !space.gameObject.activeInHierarchy)throw new Exception("A miss interrupted the flying lesson");
            Debug.Log("All three folded notes crossed the forward gate. Only a matched key lit the fixed contact point, and the next phrase began in flight.");
            music.StartExercise(PianoPractice.AuroraScales);
            Call(overlay,"SetImmersion",true,music);
            if(space.gameObject.activeSelf || !Find("Aurora sky").gameObject.activeInHierarchy)
                throw new Exception("Switching back to a regular tutorial did not restore its sky");
            music.StartExercise(PianoPractice.PaperFlight);
            Call(overlay,"SetImmersion",true,music);Call(overlay,"DrawFlight",music,true,camRoot.transform);
            if(Find("Aurora sky").gameObject.activeInHierarchy)throw new Exception("Previous sky remained in flight");
            flight=typeof(PianoPractice).GetProperty("Flight",hidden).GetValue(music);
            Tick(-4);
            int cruiseChoice=(int)flight.GetType().GetField("CruiseChoice",BindingFlags.NonPublic|BindingFlags.Static).GetRawConstantValue();
            Call(menu,"Show",true,-1);
            if(!((string)Call(menu,"SpokenRow",3)).Contains("C major"))throw new Exception("Scale menu shortcut missing");
            Call(menu,"Select",3);Call(menu,"Close");
            flight=typeof(PianoPractice).GetProperty("Flight",hidden).GetValue(music);
            Tick(-4);DrawAt(4);overlay.Highlight(music);
            if(!space.GetComponentsInChildren<TextMesh>().Any(t=>t.text=="C3 · 5"))throw new Exception("Left hand fingering missing");
            music.StartExercise(PianoPractice.PaperFlight,cruiseChoice);
            flight=typeof(PianoPractice).GetProperty("Flight",hidden).GetValue(music);
            Tick(-4);
            int[] lower={48,50,52,53,55,57,59,60};
            for(int i=0;i<8;i++)
            {
                DrawAt(8+i);overlay.Highlight(music);
                string lo=PianoPractice.NoteName(lower[i]),hi=PianoPractice.NoteName(lower[i]+12);
                var foil=Find(hi+" folded foil").GetComponent<MeshRenderer>();
                var ripple=Find(hi+" resonance").GetComponent<MeshRenderer>();
                bool Labelled(string label)=>space.GetComponentsInChildren<TextMesh>().Any(t=>t.text==label);
                if(!foil.enabled || !Labelled(lo+" + "+hi))throw new Exception("Missing octave target "+hi);
                Press(lower[i]);DrawAt(8+i+.02f);
                if(ripple.enabled || !Labelled(hi))throw new Exception("Missing second-hand cue "+hi);
                Press(lower[i]+12);DrawAt(8+i+.04f);
                if(!ripple.enabled)throw new Exception("Paired note did not unfold "+hi);
            }
            Debug.Log("All eight seated octave targets displayed both notes and only unfolded after the second hand.");
            string foldFrames=Environment.GetEnvironmentVariable("JAM_FOLD_FRAMES");
            if(!string.IsNullOrEmpty(foldFrames))
            {
                music.StartExercise(PianoPractice.PaperFlight,cruiseChoice);
                flight=typeof(PianoPractice).GetProperty("Flight",hidden).GetValue(music);
                Tick(-4);
                System.IO.Directory.CreateDirectory(foldFrames);
                var rt=new RenderTexture(960,616,24){antiAliasing=2};
                var pixels=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                var previous=RenderTexture.active;
                cam.targetTexture=rt;
                for(int frame=0;frame<180;frame++)
                {
                    float beat=7+frame/20f;
                    DrawAt(beat);
                    for(int n=0;n<lower.Length;n++)
                    {
                        if(n==5)continue;
                        int onset=20*(n+1)+(n==1?-4:n==3?3:0);
                        if(frame==onset)Press(lower[n]);
                        if(frame==onset+1)Press(lower[n]+12);
                        if(frame==onset+5){Call(flight,"Release",lower[n]);Call(flight,"Release",lower[n]+12);}
                    }
                    Call(overlay,"DrawFlight",music,true,camRoot.transform);
                    cam.Render();RenderTexture.active=rt;
                    pixels.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(foldFrames,$"fold-{frame:D3}.png"),pixels.EncodeToPNG());
                }
                RenderTexture.active=previous;cam.targetTexture=null;
                UnityEngine.Object.DestroyImmediate(pixels);UnityEngine.Object.DestroyImmediate(rt);
            }
            foreach(int percent in new[]{25,50,75,100})
            {
                Call(music,"SetTempo",percent);
                music.StartExercise(PianoPractice.PaperFlight,cruiseChoice);
                flight=typeof(PianoPractice).GetProperty("Flight",hidden).GetValue(music);
                float bps=(float)typeof(PianoPractice).GetProperty("BeatsPerSecond",hidden).GetValue(music);
                void CruiseFrame(double beat)
                {
                    var now=origin.AddTicks((long)Math.Round((beat+4)*TimeSpan.TicksPerSecond/bps));
                    Call(flight,"Tick",now,bps,click,demonstrate);
                    Call(overlay,"DrawFlight",music,true,camRoot.transform);
                }
                CruiseFrame(-4);CheckClick(0,true);
                for(int beat=-3;beat<=16;beat++)
                {
                    int before=clicks;
                    CruiseFrame(beat+.0001);
                    CheckClick(beat<0?beat+4:beat%8,beat<0);
                    if(clicks!=before+1)throw new Exception("Light missed a click at "+percent+"% tempo");
                    CruiseFrame(beat+.70);
                    if(Lights().y!=0)throw new Exception("Pulse failed to fade at "+percent+"% tempo");
                }
            }
            Debug.Log("Four count-in pulses and two eight-beat cycles followed the clicks at every lesson tempo.");
            Vector3 TailStar(float error)
            {
                music.StartExercise(PianoPractice.PaperFlight);
                flight=typeof(PianoPractice).GetProperty("Flight",hidden).GetValue(music);
                Tick(-4);DrawAt(1+error);Press(48);DrawAt(1+error+.52f);
                var dust=sky.GetVector("_DustMotion");
                if(Mathf.Abs(dust.z-(error==0?.52f:2f))>.002f || dust.w!=2f)
                    throw new Exception("Dust response did not follow the centered strike");
                var p=cam.WorldToViewportPoint(trail.transform.TransformPoint(trail.sharedMesh.vertices[0]));
                if(p.z<=0 || p.y<.05f || p.y>.94f)throw new Exception("Timing star outside the seated view");
                return p;
            }
            var early=TailStar(-.21f);var steady=TailStar(0);var late=TailStar(.21f);
            if(steady.x-early.x<.025f || late.x-steady.x<.025f)
                throw new Exception("Early, centered and late stars do not separate in the seated view");
            Debug.Log("Seated space flight displayed three distinct timing positions in the glider wake.");
            music.StopExercise();Call(overlay,"SetImmersion",false,music);
            if(space.gameObject.activeSelf)throw new Exception("Flight view survived exit");
            Debug.Log("Paper Flight passed the menu, stereo sound, 3D chase movement, exclusive space scene, calibrated keys and scene restoration.");
        }
        finally
        {
            if(oldSound<0)PlayerPrefs.DeleteKey("Jam.FlightSound");else PlayerPrefs.SetInt("Jam.FlightSound",oldSound);
            PlayerPrefs.Save();
            overlay.Clear(); UnityEngine.Object.DestroyImmediate(host); UnityEngine.Object.DestroyImmediate(ink);
        }
    }
}
