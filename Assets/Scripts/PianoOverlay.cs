using DateTime = System.DateTime;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using KeyAction = PianoPractice.KeyAction;

public sealed class PianoOverlay
{
    public const float BlackHeight = PianoKeySurface.NominalBlackHeight;
    private const int FontPixels = 64;
    private const string ScanCaption = "Scan here";
    private const string MoveLeft = "Move left", MoveRight = "Move right", MoveUp = "Move up", MoveBack = "Lean back";
    private const string NoteGlyphs = "bABCDEFGNP#-0123456789EARLYONTIM LIFTHOLDPRESS" + ScanCaption + MoveLeft + MoveRight + MoveUp + MoveBack;
    private static readonly Color Rest = new Color(.38f,.72f,.66f,.34f);
    private static readonly Color Target = new Color(1f,.71f,.21f,.57f);
    private static readonly Color Playing = new Color(.11f,.88f,.62f,.57f);
    private static readonly Color ScaleTone = new Color(.31f,.76f,1f,.39f);

    private const int JamTonic=6, JamMember=7, JamOutside=8, JamAdded=9, JamRemoved=10, FlightDegree=11;
    private static Color JamTint(int state) => state switch {
        >= FlightDegree => PianoFlightView.PitchColor(PianoFlight.ScalePitch(state-FlightDegree)),
        JamTonic => new Color(1f,.83f,.08f,.94f),
        JamMember => new Color(.12f,.48f,.99f,.87f),
        JamAdded => new Color(.28f,1f,.82f,.95f),
        JamRemoved => new Color(.98f,.47f,.20f,.82f),
        _ => new Color(.31f,.24f,.34f,.88f)
    };

    private sealed class VisualKey
    {
        public PianoSegmenter.Key Key;
        public PianoKeySurface Surface;
        public int VertexOffset, State, LabelStart, LabelEnd;
        public int BaseScaleState;
        public KeyAction Action;
        public float Travel, PressAngle;
        public Vector3 Hinge;
        public Matrix4x4 Pose=Matrix4x4.identity, UndoPose=Matrix4x4.identity;
        public void PoseKey()
        {
            var rotation=Quaternion.AngleAxis(PressAngle*Travel,Vector3.right);
            Pose=Matrix4x4.TRS(Hinge-rotation*Hinge,rotation,Vector3.one);
            UndoPose=Pose.inverse;
        }
        public int Approach = -1;
        public const float FlashDuration = .12f;
        public float FlashUntil;
        public bool Flash;
        public Color32 CueColor => Approach == 255 ? (Color32)Color.white : PianoNoteBars.HandColor(State==4);
        public float StripAlpha => Approach > 0 && Approach < 255 ? Mathf.Pow(Approach / 255f,1.5f) : 0;
        public float LandingFaceAlpha => Flash ? .85f : Approach == 255 ? 0 : .12f + .48f * StripAlpha;
        public float LandingRimAlpha(bool hideIdle) => Approach == 255 ? 1 : hideIdle ? 0 : Rest.a;

    }

    private struct Bed
    {
        public Vector3 Origin, Right, Normal, Back;
        public float Width, Depth, Skew;
        public Vector3 Local(Vector3 v) => new Vector3(Vector3.Dot(v,Right),Vector3.Dot(v,Normal),Vector3.Dot(v,Back));
        public static bool TryCreate(Vector3[] corners, out Bed bed)
        {
            bed = default;
            if (corners == null || corners.Length != 4) return false;
            Vector3 across = corners[1]-corners[0], away = corners[3]-corners[0];
            float width = across.magnitude;
            if (!(width > .02f && width < 3f)) return false;
            Vector3 right = across/width, normal = Vector3.Cross(away,right).normalized;
            Vector3 back = Vector3.Cross(right,normal);
            float depth = Vector3.Dot(away,back);
            if (!(depth > .035f && depth < .5f)) return false;
            bed = new Bed { Origin = corners[0], Right = right, Back = back, Normal = normal,
                Width = width, Depth = depth, Skew = Vector3.Dot(away,right) };
            return true;
        }
    }

    private readonly Transform parent;
    private readonly Material ink;
    private readonly bool inspection;
    private readonly List<VisualKey> keys = new List<VisualKey>();
    private Transform root;
    private readonly List<Vector3> posedKeys=new(), posedLabels=new();
    private Vector3[] restLabels;
    private Mesh surfaceMesh, textMesh, scanMesh, fallingMesh;
    private Material fallingMaterial;
    private PianoNoteBars noteBars, projectedBars;
    private Mesh projectedNotes, projectedNames;
    internal bool ImmersiveRequested { get; private set; } = PlayerPrefs.GetInt("Jam.ImmersiveStage",1)!=0;
    internal enum World { Aurora=0, GrandFlock=3 }
    internal World SelectedWorld { get; private set; } =
        PlayerPrefs.GetInt("Jam.World",0)==(int)World.GrandFlock ? World.GrandFlock : World.Aurora;
    internal void ToggleWorld()
    {
        SelectedWorld=SelectedWorld==World.Aurora ? World.GrandFlock : World.Aurora;
        PlayerPrefs.SetInt("Jam.World",(int)SelectedWorld);
        PlayerPrefs.Save();
    }
    internal void ToggleImmersion()
    {
        ImmersiveRequested=!ImmersiveRequested;
        PlayerPrefs.SetInt("Jam.ImmersiveStage",ImmersiveRequested?1:0);
        PlayerPrefs.Save();
    }
    private readonly List<MeshRenderer> mainKeyRenderers=new();
    internal bool MainKeysVisible { get; private set; } = PlayerPrefs.GetInt("Jam.MainKeysInVR",0)!=0;
    internal void ToggleMainKeys()
    {
        MainKeysVisible=!MainKeysVisible;
        PlayerPrefs.SetInt("Jam.MainKeysInVR",MainKeysVisible?1:0);
        PlayerPrefs.Save();
        UpdateMainKeys();
    }
    private void UpdateMainKeys()
    {
        foreach (var renderer in mainKeyRenderers) renderer.enabled=!immersive || inFlight || MainKeysVisible;
    }

    private PianoFlightView flightView;
    private bool inFlight;
    internal void DrawFlight(PianoPractice music,bool visible,Transform head)
    {
        if(!visible || !inFlight || !head || !HasTrackedSurface) { flightView?.Hide(); return; }
        var forward=Vector3.ProjectOnPlane(root.forward,Vector3.up).normalized;
        if(forward.sqrMagnitude<.5f){ flightView?.Hide(); return; }
        flightView??=new PianoFlightView(root);
        flightView.Draw(music.Flight,head.position,forward,music.GesturePaused,music.BeatsPerSecond);
    }

    private PianoImmersiveStage stage;
    internal PianoTonnetzChart TonnetzChart => immersive && !inFlight ? stage?.Chart : null;
    private bool immersive;
    internal void SetImmersion(bool active,PianoPractice music)
    {
        bool flight=active && music.IsTutorial && music.Flight!=null;
        bool changed=immersive!=active || inFlight!=flight;
        if(active && !flight)
        {
            stage??=new PianoImmersiveStage(root,findSurface);
            var world=music.Tonnetz!=null ? World.GrandFlock : SelectedWorld;
            if(world==World.Aurora || !SystemInfo.supportsComputeShaders)
            {
                aurora??=new PianoAurora(findSurface);
                aurora.Update(music,bed.Width);
            }
            stage.Draw(bed.Width,bed.Depth,music,aurora,world);
        }
        if(!changed)return;
        immersive=active; inFlight=flight;
        if(!flight)flightView?.Hide();
        UpdateMainKeys();
        stage?.SetVisible(active && !flight);
        RefreshSurfaceColors();
    }

    private Vector3? projectedCenter;

    private Material projectionInk, frameInk;
    private Mesh projectionFrame, octaveLabels;
    private readonly float[] projectedTravel=new float[128];
    // The matte sits below even fully depressed keys. It also fills visible gaps
    // so a bright patch of sky cannot look like a lit key.
    private void DrawProjectionFrame(Matrix4x4 display)
    {
        if(!projectionFrame)
        {
            projectionFrame=new Mesh { name="Projected keyboard matte" };
            projectionFrame.vertices=new[]{Vector3.zero,Vector3.right,Vector3.right+Vector3.forward,Vector3.forward};
            var graphite=new Color32(28,29,37,255);
            projectionFrame.colors32=new[]{graphite,graphite,graphite,graphite};
            projectionFrame.triangles=new[]{0,2,1,0,3,2};
            frameInk=new Material(ink){renderQueue=(int)RenderQueue.Geometry};
            frameInk.SetInt("_WriteDepth",1);
        }
        const float border=.009f;
        Matrix4x4 frame=Matrix4x4.TRS(new Vector3(-border,-.016f,-.026f),Quaternion.identity,
            new Vector3(bed.Width+2*border,1,bed.Depth+border+.026f));
        frame.m02=bed.Skew;
        DrawProjected(projectionFrame,display*frame,frameInk,0);
    }
    private readonly Vector4[] fingerSpots = new Vector4[10];
    private readonly float[] padSeen = new float[10];
    private void ResetPads()
    {
        for (int i=0; i<padSeen.Length; i++)
        {
            padSeen[i] = float.NegativeInfinity;
            fingerSpots[i].w = 0;
        }
    }
    private readonly float[] pulseEnds = new float[128];
    private readonly Vector2[] shadowOffsets = new Vector2[10];
    private string shadowAnchor;
    internal void UseShadowAnchor(string anchor)
    {
        if (anchor==shadowAnchor) return;
        ResetPads();
        shadowAnchor=anchor;
        for(int i=0;i<10;i++)
        {
            string key="Jam.Shadow."+anchor+"."+i;
            shadowOffsets[i]=string.IsNullOrEmpty(anchor)?Vector2.zero:
                Vector2.ClampMagnitude(new Vector2(PlayerPrefs.GetFloat(key+".x"),PlayerPrefs.GetFloat(key+".z")),.023f);
        }
    }
    private readonly Vector3?[,] tipHistory = new Vector3?[24,10];
    private readonly float[] tipTimes = new float[24];
    private int tipFrame, tipFrames;
    private float pendingTime, lastAttack = float.NegativeInfinity;
    private int pendingNote = -1;

    internal void ShadowAttack(int midi, float time)
    {
        if (!projectedCenter.HasValue) return;
        // Defer assignment long enough to see other attacks in the same chord.
        pendingNote = time-lastAttack > .075f ? midi : -1;
        lastAttack = pendingTime = time;
    }

    private void LearnShadow(float now)
    {
        if (pendingNote<0 || now-pendingTime<.075f) return;
        var surface=SurfaceForNote(pendingNote);
        pendingNote=-1;
        if (surface==null || now-pendingTime>.22f) return;
        int winner=-1;
        float best=float.PositiveInfinity, second=float.PositiveInfinity;
        Vector2 adjustment=Vector2.zero;
        // Tracking and MIDI arrive on different clocks. Compare a short stroke
        // around the attack instead of requiring two particular frames to exist.
        for (int i=0;i<10;i++)
        {
            float fingerBest=float.PositiveInfinity;
            Vector2 fingerAdjustment=Vector2.zero;
            for(int j=0;j<tipFrames;j++)
            {
                float dt=tipTimes[j]-pendingTime;
                if(dt<-.048f || dt>.055f || !(tipHistory[j,i] is Vector3 tip)) continue;
                float height=tip.y-surface.Vertices[0].y;
                if(height<-.022f || height>.035f) continue;
                tip.x+=shadowOffsets[i].x; tip.z+=shadowOffsets[i].y;
                Vector2 delta=surface.ShadowCorrection(tip);
                float miss=delta.magnitude;
                if(miss>.026f) continue;
                float descent=0;
                for(int k=0;k<tipFrames;k++)
                {
                    float age=tipTimes[j]-tipTimes[k];
                    if(age>=.025f && age<=.14f && tipHistory[k,i] is Vector3 prior)
                        descent=Mathf.Max(descent,prior.y-tip.y);
                }
                float score=miss+.45f*Mathf.Abs(height)+.06f*Mathf.Abs(dt)-Mathf.Min(.030f,descent);
                if(score>=fingerBest) continue;
                fingerBest=score;
                fingerAdjustment=descent<.0015f || miss<.0001f ? Vector2.zero : delta*(1+.0025f/miss);
            }
            if(fingerBest>=best) { second=Mathf.Min(second,fingerBest); continue; }
            second=best; best=fingerBest; winner=i; adjustment=fingerAdjustment;
        }
        if(winner<0 || second-best<.003f || adjustment==Vector2.zero) return;
        shadowOffsets[winner]=Vector2.ClampMagnitude(shadowOffsets[winner]+
            Vector2.ClampMagnitude(adjustment*.65f,.006f),.023f);
        if(!string.IsNullOrEmpty(shadowAnchor))
        {
            string key="Jam.Shadow."+shadowAnchor+"."+winner;
            PlayerPrefs.SetFloat(key+".x",shadowOffsets[winner].x);
            PlayerPrefs.SetFloat(key+".z",shadowOffsets[winner].y);
        }
    }

    private const float PressPulseSeconds = .34f;

    internal void ProjectPress(int midi)
    {
        if (projectedCenter.HasValue && (uint)midi < pulseEnds.Length)
            pulseEnds[midi] = Time.unscaledTime + PressPulseSeconds;
    }

    internal Matrix4x4? DrawForwardKeyboard(bool active, Transform head, QuestPianoRig rig = null, PianoPractice music = null)
    {
        if (!active || !head || !HasTrackedSurface)
        {
            DrawDrillPosition(music,head,root ? root.localToWorldMatrix : Matrix4x4.identity);
            HideJamCaption();
            if(progressPanel) progressPanel.gameObject.SetActive(false);
            projectedCenter = null;
            pendingNote=-1; lastAttack=float.NegativeInfinity;
            return null;
        }

        Vector3 forward = Vector3.ProjectOnPlane(root.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < .5f) return null;
        // Set the viewing position once on entry so the keyboard stays still as the player looks around.
        projectedCenter ??= head.position + forward * 1.00f - Vector3.up * .18f;
        Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(-62f, 0, 0);
        float scale = Mathf.Min(1f, 1.05f / bed.Width);
        Vector3 center = new Vector3((bed.Width + bed.Skew) * .5f, 0, bed.Depth * .5f);
        Matrix4x4 display = Matrix4x4.TRS(projectedCenter.Value - rotation * (center * scale),
            rotation, Vector3.one * scale);
        DrawDrillPosition(music,head,display);
        Vector3 keyboardFront=display.MultiplyPoint3x4(new Vector3(bed.Width*.5f,0,0));
        DrawJamCaption(music,keyboardFront-Vector3.up*.125f,forward,rig && rig.ControllerTracked);
        DrawPlayProgress(music,keyboardFront-Vector3.up*.15f,forward);
        DrawProjectionFrame(display);
        DrawProjected(surfaceMesh, display, depthMaterial, 0);
        if (!projectionInk) projectionInk = new Material(Resources.Load<Shader>("PianoProjection"));
        LearnShadow(Time.unscaledTime);
        projectionInk.SetVectorArray("_FingerSpots", fingerSpots);
        foreach(var key in keys) projectedTravel[key.Key.Midi]=key.Travel;
        projectionInk.SetFloatArray("_Travel",projectedTravel);
        projectionInk.SetFloatArray("_PulseEnds", pulseEnds);
        projectionInk.SetFloat("_Now", Time.unscaledTime);
        projectionInk.SetFloat("_PulseDuration", PressPulseSeconds);
        DrawProjected(surfaceMesh, display, projectionInk, 1);
        DrawProjected(textMesh, display, textMaterial, 0);
        DrawProjected(octaveLabels, display, textMaterial, 0);
        if (fallingMaterial && !readingTest && fallingNotes.Visible.Count>0)
        {
            if (!projectedNotes)
            {
                projectedNotes=new Mesh { name="Projected note ribbons" };
                projectedNames=new Mesh { name="Projected note labels" };
                projectedNotes.MarkDynamic(); projectedNames.MarkDynamic();
                projectedBars=new PianoNoteBars(projected:true);
            }
            // Start farther away in the room so each note approaches the player as it falls.
            Vector3 laneUp=Quaternion.Inverse(rotation)*Vector3.RotateTowards(Vector3.up,forward,15f*Mathf.Deg2Rad,0f);
            var flockWorld=root.TransformPoint(PianoGrandFlock.Center(bed.Width,bed.Depth));
            projectedBars.Draw(projectedNotes,fallingNotes.Visible,findSurface,laneUp,projectedNames,font,atlasChanged,fallingNotes.ProjectedWindow,display.inverse.MultiplyPoint3x4(flockWorld));
            DrawProjected(projectedNotes,display,fallingMaterial,0);
            DrawProjected(projectedNames,display,textMaterial,0);
        }
        if (music!=null)
        {
            DrawStrikes(music,true);
            DrawProjected(projectedStrikes,display,ink,0);
            DrawProjected(projectedJudgment,display,textMaterial,0);
        }
        return display * root.worldToLocalMatrix;
    }


    internal void SampleFingerHover(bool collect, QuestPianoRig rig)
    {
        if (!collect || !HasTrackedSurface) { ResetPads(); tipFrames=tipFrame=0; return; }
        float now=Time.unscaledTime;
        tipTimes[tipFrame]=now;
        for (int i = 0; i < fingerSpots.Length; i++)
        {
            // Keep a briefly occluded pad fixed, then fade it over the next 100 ms.
            fingerSpots[i].w = Mathf.Clamp01((.20f - (now-padSeen[i])) / .10f);
            tipHistory[tipFrame,i]=null;
            if (!rig || !rig.TryGetFingertip(i, out var tip)) continue;
            tipHistory[tipFrame,i]=root.InverseTransformPoint(tip);
            Vector3 pad = root.InverseTransformPoint(rig.EstimateFingerPad(i, tip));
            fingerSpots[i] = new Vector4(pad.x, pad.y, pad.z, 1);
            padSeen[i] = now;
        }
        tipFrame=(tipFrame+1)%tipTimes.Length;
        tipFrames=Mathf.Min(tipFrames+1,tipTimes.Length);

    }


    private Transform drillPosition;
    private TextMesh barPositionText;
    private readonly LineRenderer[] drillBeats=new LineRenderer[8];

    private void DrawDrillPosition(PianoPractice music,Transform head,Matrix4x4 keyboard)
    {
        var drill=music?.Sections;
        if (!head || !HasTrackedSurface || music==null || !music.IsPracticing || music.MenuOpen ||
            drill?.Continuous!=true || !drill.Running)
        {
            if(drillPosition) drillPosition.gameObject.SetActive(false);
            return;
        }
        if (!drillPosition)
        {
            drillPosition=new GameObject("Drill bar position").transform;
            drillPosition.SetParent(root,false);
            barPositionText=QuestPianoApp.Label(drillPosition,"",.020f,Color.white,TextAnchor.MiddleCenter);
            for(int i=0;i<drillBeats.Length;i++)
            {
                var pip=QuestPianoApp.Line(drillPosition,ink,.005f,Color.white,false);
                pip.useWorldSpace=false;
                pip.positionCount=2;
                pip.numCapVertices=4;
                drillBeats[i]=pip;
            }
        }
        drillPosition.gameObject.SetActive(true);
        var position=keyboard.MultiplyPoint3x4(new Vector3(bed.Width*.5f,0,bed.Depth))+Vector3.up*.15f;
        drillPosition.SetPositionAndRotation(position,Quaternion.LookRotation(position-head.position,Vector3.up));
        QuestPianoApp.Put(barPositionText,drill.PositionLabel,.40f);
        // Two separated groups show the full pair. Longer reviews show one
        // measure at a time with the current bar number overhead.
        int bars=drill.BarsInTake==2 ? 2 : 1;
        int count=bars*drill.CountIn;
        int current=drill.Beat<drill.Current.Start || drill.BeatInBar==0 ? -1 :
            (bars==2 ? drill.BarInTake-1 : 0)*drill.CountIn+drill.BeatInBar-1;
        for(int i=0;i<drillBeats.Length;i++)
        {
            var pip=drillBeats[i];
            pip.enabled=i<count;
            if(!pip.enabled) continue;
            float x=(i-(count-1)*.5f)*.027f;
            if(bars==2)x+=i<drill.CountIn ? -.009f : .009f;
            var mid=new Vector3(x,-.019f,0);
            pip.SetPosition(0,mid-Vector3.right*.009f);
            pip.SetPosition(1,mid+Vector3.right*.009f);
            pip.startWidth=pip.endWidth=i==current ? .010f : .005f;
            pip.startColor=pip.endColor=i==current ? Color.white : i<current ? ProgressMint : new Color(.36f,.39f,.46f);
        }
    }

    private Transform progressPanel;
    private TextMesh progressCaption, tempoCaption, actionCaption;
    private string actionSummary = "";
    private LineRenderer noteFill, beatLamp;
    private float captionRefresh;
    private static readonly Color ProgressMint=new Color(.52f,1,.83f);
    private static readonly Color RetryCoral=new Color(1,.61f,.48f);
    private const float RailHalfWidth=.32f;

    private LineRenderer ProgressLine(float width, Color color, Vector3 from, Vector3 to)
    {
        var line=QuestPianoApp.Line(progressPanel,ink,width,color,false);
        line.useWorldSpace=false;
        line.positionCount=2;
        line.SetPosition(0,from); line.SetPosition(1,to);
        line.numCapVertices=4;
        return line;
    }

    private void DrawPlayProgress(PianoPractice music,Vector3 origin,Vector3 forward)
    {
        if(music==null || !music.IsTutorial || music.Phrase!=null || music.IsAuroraLesson || music.Flight!=null)
        {
            if(progressPanel) progressPanel.gameObject.SetActive(false);
            return;
        }
        if(!progressPanel)
        {
            progressPanel=new GameObject("Projected play-along progress").transform;
            progressPanel.SetParent(root,false);
            progressCaption=QuestPianoApp.Label(progressPanel,"",.021f,Color.white,TextAnchor.MiddleLeft);
            tempoCaption=QuestPianoApp.Label(progressPanel,"",.021f,Color.white,TextAnchor.MiddleRight);
            actionCaption=QuestPianoApp.Label(progressPanel,"",.023f,Color.white,TextAnchor.MiddleCenter);
            actionCaption.transform.localPosition=Vector3.down*.023f;
            progressCaption.transform.localPosition=new Vector3(-RailHalfWidth,.015f,0);
            tempoCaption.transform.localPosition=new Vector3(RailHalfWidth,.015f,0);
            Vector3 left=Vector3.left*RailHalfWidth, right=-left;
            ProgressLine(.006f,new Color(.24f,.25f,.32f),left,right);
            noteFill=ProgressLine(.006f,ProgressMint,left+Vector3.back*.002f,right+Vector3.back*.002f);
            beatLamp=ProgressLine(.009f,Color.white,right+Vector3.right*.014f,right+Vector3.right*.015f);
        }
        progressPanel.gameObject.SetActive(true);
        progressPanel.SetPositionAndRotation(origin,Quaternion.LookRotation(forward,Vector3.up));
        if(actionCaption.text!=actionSummary) QuestPianoApp.Put(actionCaption,actionSummary,.68f);
        var section=music.Sections;
        bool result=section!=null && !section.Running && section.LastResult!=null;
        float fraction=section==null ? (float)music.StepIndex/Mathf.Max(1,music.StepCount) : section.HitFraction;
        var color=result && !section.LastPassed ? RetryCoral : ProgressMint;
        noteFill.enabled=fraction>0;
        noteFill.startColor=noteFill.endColor=color;
        noteFill.SetPosition(1,new Vector3(Mathf.Lerp(-RailHalfWidth,RailHalfWidth,fraction),0,-.002f));
        bool timed=!music.GesturePaused && !result && (section==null || section.Running && !section.Recall);
        beatLamp.enabled=timed;
        float beat=section==null?music.GuidedBeat:section.Beat;
        beatLamp.startWidth=beatLamp.endWidth=.007f+.008f*Mathf.Exp(-8*Mathf.Repeat(beat,1));
        if(Time.unscaledTime<captionRefresh) return;
        captionRefresh=Time.unscaledTime+.10f;
        string caption=result ? $"{(section.LastPassed?"Passed":"Retry")}  ·  {section.LastScore}%" :
            section?.Continuous==true ? $"{section.LevelLabel}   {section.DrillScoreLabel}" :
            section!=null ? $"{section.LevelLabel}   {section.NotesHit}/{section.NotesExpected}" :
            music.GuidedMastery ? $"{music.TutorialStage}   {music.TakeCaption}" : $"{music.TutorialStage}   {music.StepIndex+1}/{music.StepCount}";
        int bpm=Mathf.RoundToInt(60*music.BeatsPerSecond);
        string tempo=section!=null && section.Running && section.Recall ? "At your pace" :
            $"{(result?"Next  ":"")}{bpm} BPM  ·  {music.TempoPercent}%";
        progressCaption.color=color;
        if(progressCaption.text!=caption) QuestPianoApp.Put(progressCaption,caption,.43f);
        if(tempoCaption.text!=tempo) QuestPianoApp.Put(tempoCaption,tempo,.19f);
    }

    private Transform jamCaption;
    private TextMesh scaleLabel, chordLabel, modeShortcut, scaleShortcut;
    private string lastPlayedChord;
    private float chordChanged;

    private void HideJamCaption()
    {
        if (jamCaption && jamCaption.gameObject.activeSelf) jamCaption.gameObject.SetActive(false);
        lastPlayedChord=null;
    }

    private void DrawJamCaption(PianoPractice music, Vector3 captionOrigin, Vector3 forward,bool controller)
    {
        var scale=music?.DisplayScale;
        if (scale==null || readingTest) { HideJamCaption(); return; }
        if (!jamCaption)
        {
            jamCaption=new GameObject("Projected jam harmony").transform;
            jamCaption.SetParent(root,false);
            scaleLabel=QuestPianoApp.Label(jamCaption,"",.021f,new Color(.91f,.94f,1f),TextAnchor.MiddleCenter);
            chordLabel=QuestPianoApp.Label(jamCaption,"",.035f,new Color(.66f,1f,.88f),TextAnchor.MiddleCenter);
            scaleLabel.transform.localPosition=Vector3.up*.085f;
            modeShortcut=QuestPianoApp.Label(jamCaption,"",.016f,Color.white,TextAnchor.MiddleCenter);
            scaleShortcut=QuestPianoApp.Label(jamCaption,"",.016f,Color.white,TextAnchor.MiddleCenter);
            scaleShortcut.transform.localPosition=Vector3.down*.023f;
        }
        jamCaption.gameObject.SetActive(true);
        jamCaption.SetPositionAndRotation(captionOrigin,Quaternion.LookRotation(forward,Vector3.up));
        if (scaleLabel.text!=scale.JamCaption) scaleLabel.text=scale.JamCaption;
        bool showShortcuts=scale.IsJam && !music.MenuOpen;
        modeShortcut.gameObject.SetActive(showShortcuts);
        scaleShortcut.gameObject.SetActive(showShortcuts);
        if(showShortcuts)
        {
            QuestPianoApp.Put(modeShortcut,PianoTutorialMenu.ModeShortcut(controller),.74f);
            QuestPianoApp.Put(scaleShortcut,PianoTutorialMenu.ScaleShortcut(controller),.74f);
        }
        string chord=music.PlayedJamChord();
        if (lastPlayedChord!=chord)
        {
            lastPlayedChord=chord;
            chordLabel.text=chord ?? "";
            chordChanged=Time.unscaledTime;
        }
        if (chord!=null)
        {
            float progress=Mathf.Clamp01((Time.unscaledTime-chordChanged)/.16f);
            chordLabel.transform.localPosition=Vector3.up*Mathf.Lerp(.024f,.042f,1-(1-progress)*(1-progress));
        }
    }

    private void DrawProjected(Mesh mesh, Matrix4x4 display, Material material, int submesh)
    {
        if (mesh && mesh.vertexCount > 0)
            Graphics.DrawMesh(mesh, display, material, root.gameObject.layer, null, submesh, null,
                ShadowCastingMode.Off, false, null, LightProbeUsage.Off, null);
    }

    private PianoAurora aurora;
    private Mesh strikeMesh, projectedStrikes, judgmentMesh, projectedJudgment, fallingLabels;
    private readonly List<Vector3> judgmentVertices=new(32);
    private readonly List<Vector2> judgmentUV=new(32);
    private readonly List<Color32> judgmentColors=new(32);
    private readonly List<int> judgmentIndices=new(48);
    private bool readingTest;
    private readonly List<Vector3> strikeVertices = new(256);
    private readonly List<Color32> strikeColors = new(256);
    private readonly List<int> strikeIndices = new(384);
    private readonly PianoFallingNotes fallingNotes = new PianoFallingNotes();
    private readonly System.Func<int,PianoKeySurface> findSurface;
    private int scanFirst = -1, scanLast = -1;
    private bool scanVisible;
    private Vector3 scanLabel;
    private string scanInstruction = ScanCaption;
    private Material depthMaterial, textMaterial;
    private Font font;
    private Color32[] colors;
    private bool atlasChanged;
    private Bed bed;

    public PianoOverlay(Transform parent, Material ink, bool inspection=false)
    {
        ResetPads();
        findSurface = SurfaceForNote;
        this.parent = parent;
        this.ink = ink;
        this.inspection=inspection;
    }

    public void Clear()
    {
        flightView?.Dispose(); flightView=null;
        ResetPads();
        SetRawMaskView(false);
        SurfaceGeneration++;
        whiteCount=0; showingCameraInk=false;
        Font.textureRebuilt -= OnAtlasChanged;
        if (root) { root.gameObject.SetActive(false); Object.Destroy(root.gameObject); }
        if (surfaceMesh) Object.Destroy(surfaceMesh);
        if (textMesh) Object.Destroy(textMesh);
        if (scanMesh) Object.Destroy(scanMesh);
        scanMesh = null;
        projectedCenter=null;
        actionSummary="";
        tipFrame=tipFrames=0; pendingNote=-1; lastAttack=float.NegativeInfinity;
        if(string.IsNullOrEmpty(shadowAnchor)) System.Array.Clear(shadowOffsets,0,shadowOffsets.Length);
        immersive=false; inFlight=false; stage?.Dispose(); stage=null;
        aurora?.Dispose(); aurora=null;
        if (strikeMesh) Object.Destroy(strikeMesh);
        strikeMesh=null;
        if (projectedStrikes) Object.Destroy(projectedStrikes);
        if (projectedJudgment) Object.Destroy(projectedJudgment);
        if (judgmentMesh) Object.Destroy(judgmentMesh);
        projectedStrikes=projectedJudgment=judgmentMesh=null;
        if(projectedNotes) Object.Destroy(projectedNotes);
        if(projectedNames) Object.Destroy(projectedNames);
        projectedBars=null;
        if (fallingLabels) Object.Destroy(fallingLabels);
        if (fallingMesh) Object.Destroy(fallingMesh);
        if (fallingMaterial) Object.Destroy(fallingMaterial);
        fallingMesh = null;
        noteBars = null;
        scanFirst = scanLast = -1;
        scanInstruction = ScanCaption;
        scanVisible = false;
        if(projectionFrame) Object.Destroy(projectionFrame);
        if(octaveLabels) Object.Destroy(octaveLabels);
        if(frameInk) Object.Destroy(frameInk);
        if (projectionInk) Object.Destroy(projectionInk);
        if (depthMaterial) Object.Destroy(depthMaterial);
        if (textMaterial) Object.Destroy(textMaterial);
        mainKeyRenderers.Clear();
        keys.Clear();
        colors = null;
        root = null;
    }

    public void SetMap(PianoSegmenter.Result map, Vector3[] corners)
    {
        if (map == null || map.Keys == null || map.Keys.Length == 0 || !Bed.TryCreate(corners, out var frame)) return;
        PianoSegmenter.ConstrainTopC(map.Keys);
        if (PianoSegmenter.GeometryIssue(map.Keys)!=null) return;
        Clear();
        bed = frame;
        PianoSegmenter.Result fallback = null;
        foreach (var key in map.Keys)
        {
            var surfaceKey = key;
            var shape = PianoKeySurface.Build(key, bed.Width, bed.Depth, bed.Skew);
            if (shape == null)
            {
                // An invalid initial observation may affect one key. Keep the other measured surfaces.
                if (fallback == null)
                {
                    int whites = 0;
                    foreach (var k in map.Keys) if (!k.IsBlack) whites++;
                    fallback = PianoSegmenter.Layout(whites,map.Keys[0].Midi);
                }
                if (keys.Count < fallback.Keys.Length)
                {
                    surfaceKey = fallback.Keys[keys.Count];
                    surfaceKey.Midi = key.Midi;
                    shape = PianoKeySurface.Build(surfaceKey, bed.Width, bed.Depth, bed.Skew);
                }
            }
            if (shape == null) { Clear(); return; }
            if (!key.IsBlack) whiteCount++;
            keys.Add(new VisualKey { Key = surfaceKey, Surface = shape });
        }
        root = new GameObject("Fitted piano surfaces").transform;
        root.SetParent(parent,false);
        depthMaterial = new Material(Resources.Load<Shader>("PianoKeyDepth"));
        textMaterial = new Material(Resources.Load<Shader>("PianoKeyText"));
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        surfaceMesh = CreateMesh("Key faces and contours", new[] { depthMaterial, ink }, true);
        textMesh = CreateMesh("Keytop note names", new[] { textMaterial }, true);
        Font.textureRebuilt += OnAtlasChanged;
        MoveBed();
        RebuildMeshes();
    }

    public bool HasTrackedSurface => root && root.gameObject.activeInHierarchy && surfaceMesh;
    public int SurfaceGeneration { get; private set; }
    private int whiteCount;
    private bool showingCameraInk, solidPreview, calibrated;
    private bool showNames = PlayerPrefs.GetInt("Jam.KeyNames",0)!=0;
    public bool ShowFitter { get; private set; }
    private bool HideIdleRims => showingCameraInk || (calibrated && !ShowFitter);

    public void SetFitterVisible(bool visible)
    {
        if (ShowFitter == visible) return;
        ShowFitter = visible;
        RefreshSurfaceColors();
    }

    public bool ShowNames => showNames;
    public void ToggleNames()
    {
        showNames=!showNames;
        PlayerPrefs.SetInt("Jam.KeyNames",showNames?1:0);
        PlayerPrefs.Save();
        if (textMesh) RebuildText();
    }
    public void SetCalibrated(bool value)
    {
        calibrated=value;
        RefreshSurfaceColors();
    }

    private void RefreshSurfaceColors()
    {
        if (!surfaceMesh || colors==null) return;
        foreach(var key in keys) Paint(key);
        surfaceMesh.colors32=colors;
    }

    public void SetSolidPreview(bool solid)
    {
        if (solidPreview==solid) return;
        solidPreview=solid;
        if (!surfaceMesh || colors==null) return;
        foreach(var key in keys) Paint(key);
        surfaceMesh.colors32=colors;
    }

    public int PrepareCameraSeams(PianoCameraView view, float[] rows, int width, int height)
    {
        if (!HasTrackedSurface || whiteCount<2) return 0;
        int slot=0;
        var across=bed.Right*(bed.Width/whiteCount);
        foreach(var key in keys)
        {
            if(key.Key.IsBlack) continue;
            if(slot+1==whiteCount) break;
            key.Surface.WhiteSeam(bed.Depth,out var a,out var b);
            view.WriteFeature(rows,10*slot,root.TransformPoint(a),root.TransformPoint(b),across,
                Vector3.zero,0,slot+1,width,height);
            slot++;
        }
        return slot;
    }

    // Only idle guide outlines yield to the actual camera contours. Lesson and MIDI colors still draw.
    public void SetCameraInk(bool visible)
    {
        if (showingCameraInk==visible) return;
        showingCameraInk=visible;
        if (!surfaceMesh || colors==null) return;
        foreach(var key in keys) Paint(key);
        surfaceMesh.colors32=colors;
    }

    private Mesh rawPlane;
    private Renderer[] rawHidden;
    public void SetRawMaskView(bool active)
    {
        if(!active || !root)
        {
            if(rawHidden!=null)foreach(var renderer in rawHidden)if(renderer)renderer.forceRenderingOff=false;
            rawHidden=null;
            return;
        }
        if(rawHidden!=null)return;
        rawHidden=root.GetComponentsInChildren<Renderer>(true);
        foreach(var renderer in rawHidden)renderer.forceRenderingOff=true;
    }

    public void DrawRawMasks(Material material)
    {
        if(!root || !root.gameObject.activeInHierarchy)return;
        if(!rawPlane)rawPlane=Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        var centre=new Vector3((bed.Width+bed.Skew)*.5f,0,bed.Depth*.5f);
        var plane=Matrix4x4.TRS(centre,Quaternion.Euler(90,0,0),
            new Vector3(bed.Width+Mathf.Abs(bed.Skew)+.20f,bed.Depth+.20f,1));
        Graphics.DrawMesh(rawPlane,root.localToWorldMatrix*plane,material,root.gameObject.layer,
            null,0,null,ShadowCastingMode.Off,false,null,LightProbeUsage.Off,null);
    }

    public void DrawCameraEdges(Material projection)
    {
        if (root && root.gameObject.activeInHierarchy && surfaceMesh)
            Graphics.DrawMesh(surfaceMesh, root.localToWorldMatrix, projection, root.gameObject.layer,
                null, 0, null, ShadowCastingMode.Off, false, null, LightProbeUsage.Off, null);
    }

    public void SetVisible(bool visible)
    {
        if (root && root.gameObject.activeSelf!=visible) { SurfaceGeneration++; root.gameObject.SetActive(visible); }
    }

    // A rigid spatial-anchor update preserves all meshes, hit shapes and highlights.
    public void SetTrackedPose(Vector3[] corners)
    {
        TrySetTrackedPose(corners);
    }

    public bool TrySetTrackedPose(Vector3[] corners)
    {
        if (root && Bed.TryCreate(corners, out var updated))
        {
            if (DimensionsChanged(updated))
            {
                return UpdateSurfaces(null, updated, true);
            }
            updated.Width = bed.Width;
            updated.Depth = bed.Depth;
            updated.Skew = bed.Skew;
            bed = updated;
            MoveBed();
            return true;
        }
        return false;
    }

    public bool TryUpdateGeometry(PianoSegmenter.Result map, Vector3[] corners = null)
    {
        if (keys.Count == 0 || map == null || map.Keys == null || map.Keys.Length != keys.Count) return false;
        Bed next = bed;
        if (corners != null && !Bed.TryCreate(corners,out next)) return false;
        PianoSegmenter.ConstrainTopC(map.Keys);
        if (PianoSegmenter.GeometryIssue(map.Keys)!=null) return false;
        return UpdateSurfaces(map, next, DimensionsChanged(next));
    }

    private bool DimensionsChanged(Bed next) => Mathf.Abs(bed.Width-next.Width) > .000005f ||
        Mathf.Abs(bed.Depth-next.Depth) > .000005f || Mathf.Abs(bed.Skew-next.Skew) > .000005f;

    private bool UpdateSurfaces(PianoSegmenter.Result map, Bed next, bool dimensionsChanged)
    {
        var fresh = new PianoKeySurface[keys.Count];
        bool changed = false;
        // Complete validation before altering displayed geometry, pressed notes or the current register.
        for (int i = 0; i < keys.Count; ++i)
        {
            var old = keys[i].Key; var incoming = map == null ? old : map.Keys[i];
            if (incoming == null || old.IsBlack != incoming.IsBlack ||
                (map != null && old.Midi-keys[0].Key.Midi != incoming.Midi-map.Keys[0].Midi)) return false;
            if (!dimensionsChanged && old.MeasuredHeight == incoming.MeasuredHeight &&
                Same(old.Polygon,incoming.Polygon) && Same(old.FrontBase,incoming.FrontBase)) continue;
            fresh[i] = PianoKeySurface.Build(incoming,next.Width,next.Depth,next.Skew);
            if (fresh[i] == null) return false;
            changed = true;
        }
        for (int i = 0; i < keys.Count; i++)
        {
            if (fresh[i] != null) keys[i].Surface = fresh[i];
            if (map == null) continue;
            var current = keys[i].Key; var incoming = map.Keys[i];
            current.Polygon = incoming.Polygon;
            current.MeasuredHeight = incoming.MeasuredHeight;
            current.FrontBase = incoming.FrontBase;
            current.Center = incoming.Center;
            current.TipMeasured = incoming.TipMeasured;
            current.Observed = incoming.Observed;
        }
        bed = next;
        MoveBed();
        if (changed) RebuildMeshes();
        return true;
    }

    private static bool Same(Vector2[] a, Vector2[] b)
    {
        if (ReferenceEquals(a,b)) return true;
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    private void MoveBed() => root.SetPositionAndRotation(bed.Origin,Quaternion.LookRotation(bed.Back,bed.Normal));

    private Mesh CreateMesh(string name, Material[] materials, bool mainKeys=false)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root,false);
        var mesh = new Mesh { name = name };
        mesh.MarkDynamic();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = go.AddComponent<MeshRenderer>();
        if(mainKeys)
        {
            mainKeyRenderers.Add(renderer);
            renderer.enabled=!immersive || inFlight || MainKeysVisible;
        }
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return mesh;
    }

    private void RebuildMeshes()
    {
        var positions = posedKeys;
        positions.Clear();
        var projectionUV = new List<Vector2>();
        var dividerOffsets = new List<Vector3>();
        var occluders = new List<int>(); var facesAndRims = new List<int>();
        foreach (var key in keys)
        {
            var shape = key.Surface;
            key.VertexOffset = positions.Count;
            float rear=shape.Vertices[0].z;
            for(int i=1;i<shape.SolidVertices;i++) rear=Mathf.Max(rear,shape.Vertices[i].z);
            key.Hinge=new Vector3(0,shape.RearLanding.y,rear);
            float depth=Mathf.Max(.02f,rear-shape.Vertices[0].z);
            key.PressAngle=-Mathf.Asin(Mathf.Min(.25f,(key.Key.IsBlack?.008f:.010f)/depth))*Mathf.Rad2Deg;
            key.PoseKey();
            foreach(var v in shape.Vertices) positions.Add(key.Pose.MultiplyPoint3x4(v));
            int strip = positions.Count;
            for (int j=0;j<4;j++) positions.Add(key.Pose.MultiplyPoint3x4(shape.StripCorner(j)));
            // Each outline segment is a quad across the fitted perimeter. Widen it
            // only in the projected view, so pressing a key carries its divider.
            for (int i = 0; i < positions.Count - key.VertexOffset; i++)
            {
                Vector3 divider = Vector3.zero;
                if (!key.Key.IsBlack && i >= shape.SolidVertices && i < shape.Vertices.Count)
                {
                    int corner = (i - shape.SolidVertices) % 4;
                    int first = i - corner;
                    Vector3 across = (shape.Vertices[first + 1] - shape.Vertices[first]).normalized;
                    float outward = corner == 0 || corner == 3 ? -.00065f : .00065f;
                    divider = new Vector3(across.x * outward, across.z * outward, 1);
                }
                dividerOffsets.Add(divider);
            }
            for (int i = key.VertexOffset; i < positions.Count; i++)
                projectionUV.Add(new Vector2(key.Key.Midi, Mathf.Clamp01((rear - positions[i].z) / depth)));
            facesAndRims.AddRange(new[]{strip,strip+1,strip+2,strip,strip+2,strip+3});
            for (int i = 0; i < shape.Indices.Count; i++)
            {
                int index = key.VertexOffset + shape.Indices[i];
                if (i < shape.SolidIndices) occluders.Add(index);
                facesAndRims.Add(index);
            }
        }
        colors = new Color32[positions.Count];
        foreach (var key in keys) Paint(key);
        surfaceMesh.Clear();
        surfaceMesh.SetVertices(positions);
        surfaceMesh.SetUVs(1, projectionUV);
        surfaceMesh.SetUVs(2, dividerOffsets);
        surfaceMesh.colors32 = colors;
        surfaceMesh.subMeshCount = 2;
        surfaceMesh.SetTriangles(occluders,0);
        surfaceMesh.SetTriangles(facesAndRims,1);
        RebuildScanGuide();
        RebuildText();
    }

    // White-key indices run from bass to treble, inclusive. Either -1 hides the cue.
    public void SetScanRange(int firstWhite, int lastWhite, Vector3 moveDirection = default)
    {
        if (firstWhite < 0 || lastWhite < firstWhite) firstWhite = lastWhite = -1;
        string instruction = ScanCaption;
        if (firstWhite >= 0 && moveDirection.sqrMagnitude > .000001f)
        {
            float up = Vector3.Dot(moveDirection, bed.Normal);
            float sideways = Vector3.Dot(moveDirection, bed.Right);
            float towardPlayer = -Vector3.Dot(moveDirection, bed.Back);
            if (towardPlayer > Mathf.Max(Mathf.Abs(sideways), up)) instruction = MoveBack;
            else if (up > Mathf.Abs(sideways)) instruction = MoveUp;
            else if (sideways < 0) instruction = MoveLeft;
            else if (sideways > 0) instruction = MoveRight;
        }
        if (firstWhite == scanFirst && lastWhite == scanLast && scanInstruction == instruction) return;
        scanInstruction = instruction;
        scanFirst = firstWhite;
        scanLast = lastWhite;
        if (!root) return;
        RebuildScanGuide();
        RebuildText();
    }

    private void RebuildScanGuide()
    {
        scanVisible = false;
        if (scanMesh) scanMesh.Clear();
        if (scanFirst < 0) return;
        int white = -1;
        float left = 0, right = 0, lip = float.PositiveInfinity;
        foreach (var key in keys)
        {
            if (key.Key.IsBlack) continue;
            white++;
            if (white < scanFirst) continue;
            // White geometry starts at the measured front left and right keytop corners.
            var a = key.Surface.Vertices[0];
            var b = key.Surface.Vertices[1];
            if (white == scanFirst) left = a.x;
            lip = Mathf.Min(lip, Mathf.Min(a.z,b.z));
            if (white == scanLast) { right = b.x; break; }
        }
        if (white != scanLast || right <= left) return;
        scanVisible = true;
        if (!scanMesh) scanMesh = CreateMesh("Scan range bracket", new[] { ink });

        // The tips stop 7 mm in front of the closest lip. No guide vertices cover a keytop.
        float rail = lip-.018f, tip = lip-.007f, mid = (left+right)*.5f;
        scanLabel = new Vector3(mid, .0042f, rail-.012f);
        var vertices = new List<Vector3>(28);
        var indices = new List<int>(42);
        var colors = new List<Color32>(28);
        Color32 dark = new Color32(27,17,45,236), violet = new Color32(198,165,255,255);
        Bracket(.0025f, dark);
        Quad(mid-.034f, mid+.034f, rail-.022f, rail-.002f, dark);
        Bracket(.00125f, violet);
        scanMesh.SetVertices(vertices);
        scanMesh.SetColors(colors);
        scanMesh.SetTriangles(indices,0);

        void Bracket(float half, Color32 color)
        {
            Quad(left-half,right+half,rail-half,rail+half,color);
            Quad(left-half,left+half,rail+half,tip,color);
            Quad(right-half,right+half,rail+half,tip,color);
        }

        void Quad(float x0,float x1,float z0,float z1,Color32 color)
        {
            int j = vertices.Count;
            vertices.Add(new Vector3(x0,.004f,z0)); vertices.Add(new Vector3(x1,.004f,z0));
            vertices.Add(new Vector3(x1,.004f,z1)); vertices.Add(new Vector3(x0,.004f,z1));
            for (int k=0;k<4;k++) colors.Add(color);
            indices.Add(j); indices.Add(j+1); indices.Add(j+2);
            indices.Add(j); indices.Add(j+2); indices.Add(j+3);
        }
    }

    private void OnAtlasChanged(Font changed) { if (changed == font) atlasChanged = true; }

    private int menuNumbers, menuNumberOffset;
    private int flightLabels;
    internal void SetMenuNumbers(int mask,int numberOffset=0)
    {
        if(menuNumbers==mask && menuNumberOffset==numberOffset)return;
        menuNumberOffset=numberOffset;
        menuNumbers=mask;
        if(textMesh)RebuildText();
        RefreshSurfaceColors();
    }
    private int MenuNumber(int note)
    {
        int n=PianoTutorialMenu.NumberFor(note);
        return (menuNumbers & (1<<n))!=0 ? n : 0;
    }

    private void RebuildText()
    {
        font.RequestCharactersInTexture(NoteGlyphs,FontPixels);
        textMaterial.mainTexture = font.material.mainTexture;
        var vertices = new List<Vector3>(); var uv = new List<Vector2>();
        var tint = new List<Color32>(); var indices = new List<int>();
        foreach (var key in keys)
        {
            key.LabelStart=key.LabelEnd=vertices.Count;
            if(menuNumbers!=0)
            {
                int n=MenuNumber(key.Key.Midi);
                if(n!=0)
                {
                    var badgeCenter=key.Surface.LabelPosition+Vector3.up*.0005f;
                    float side=Mathf.Min(key.Surface.LabelWidth,.022f);
                    AddBadge(badgeCenter,side,side,new Color32(13,36,52,255));
                    string label=n==5 ? "P" : n==6 ? "N" : n==7 ? "B" : (menuNumberOffset+n).ToString();
                    AddText(label,badgeCenter+Vector3.up*.00015f,side*.95f,side*.72f,Color.white);
                }
                key.LabelEnd=vertices.Count;
                continue;
            }
            int pitch=key.Key.Midi;
            if (key.Action!=KeyAction.None)
            {
                var badge=key.Surface.LabelPosition+Vector3.up*.0007f;
                float width=key.Surface.LabelWidth*1.15f;
                Color32 fill=key.Action switch {
                    KeyAction.Lift => new Color32(153,52,38,255),
                    KeyAction.Hold => new Color32(22,105,84,255),
                    _ => new Color32(34,76,158,255)
                };
                AddBadge(badge,width,.025f,fill);
                badge+=Vector3.up*.0002f;
                AddText(ActionWord(key.Action),badge+Vector3.forward*.005f,.010f,width*.91f,Color.white);
                AddText(keyMap!=null ? keyMap.NoteLabel(pitch%12) : PianoPractice.NoteName(pitch),badge-Vector3.forward*.005f,.010f,width*.91f,Color.white);
                key.LabelEnd=vertices.Count;
                continue;
            }
            bool locationCue=pitch>=48 && pitch<=72 && (flightLabels&(1<<(pitch-48)))!=0;
            if ((!showNames && !locationCue) || readingTest) continue;
            float em = locationCue ? .013f : key.Key.IsBlack ? .0062f : .0082f;
            var center = key.Surface.LabelPosition + Vector3.up*.00022f;
            Color32 color = key.Key.IsBlack ? new Color(.96f,.99f,.98f,.90f) : new Color(.024f,.12f,.13f,.86f);
            AddText(PianoPractice.NoteName(key.Key.Midi), center, em, key.Surface.LabelWidth, color);
            key.LabelEnd=vertices.Count;
        }
        if (scanVisible) AddText(scanInstruction, scanLabel, .014f, .059f, new Color32(250,246,255,255));
        restLabels=vertices.ToArray();
        posedLabels.Clear(); posedLabels.AddRange(vertices);
        foreach(var key in keys) PoseLabel(key);
        textMesh.Clear(); textMesh.SetVertices(posedLabels); textMesh.SetUVs(0,uv);
        textMesh.SetColors(tint); textMesh.SetTriangles(indices,0);
        vertices.Clear(); uv.Clear(); tint.Clear(); indices.Clear();
        foreach (var key in keys)
        {
            if (key.Key.Midi % 12 != 0 && key != keys[0]) continue;
            var front = (key.Surface.Vertices[0] + key.Surface.Vertices[1]) * .5f;
            var position = new Vector3(front.x, -.015f, -.014f);
            bool middleC = key.Key.Midi == 60;
            AddText(PianoPractice.NoteName(key.Key.Midi), position, middleC ? .017f : .014f,
                .028f, middleC ? new Color32(255,255,255,255) : new Color32(190,202,215,255));
        }
        if (!octaveLabels) octaveLabels = new Mesh { name = "Projected octave landmarks" };
        octaveLabels.Clear(); octaveLabels.SetVertices(vertices); octaveLabels.SetUVs(0,uv);
        octaveLabels.SetColors(tint); octaveLabels.SetTriangles(indices,0);
        atlasChanged = false;

        void AddBadge(Vector3 center,float width,float depth,Color32 fill)
        {
            int start=vertices.Count;
            float half=width*.5f, z=depth*.5f;
            vertices.Add(center+new Vector3(-half,0,-z));
            vertices.Add(center+new Vector3( half,0,-z));
            vertices.Add(center+new Vector3( half,0, z));
            vertices.Add(center+new Vector3(-half,0, z));
            // Negative U selects a solid frame in the lettering shader.
            uv.Add(new Vector2(-2,0)); uv.Add(new Vector2(-1,0));
            uv.Add(new Vector2(-1,1)); uv.Add(new Vector2(-2,1));
            for(int i=0;i<4;i++) tint.Add(fill);
            indices.Add(start); indices.Add(start+1); indices.Add(start+2);
            indices.Add(start); indices.Add(start+2); indices.Add(start+3);
        }

        void AddText(string name, Vector3 center, float em, float maxWidth, Color32 color)
        {
            int advance = 0;
            foreach (char c in name) if (font.GetCharacterInfo(c,out var glyph,FontPixels)) advance += glyph.advance;
            if (advance == 0) return;
            float scale = Mathf.Min(em/FontPixels, maxWidth/advance);
            float left = -.5f*advance;
            foreach (char c in name)
            {
                if (!font.GetCharacterInfo(c,out var g,FontPixels)) continue;
                float x0=(left+g.minX)*scale, x1=(left+g.maxX)*scale;
                float y0=(g.minY-FontPixels*.34f)*scale, y1=(g.maxY-FontPixels*.34f)*scale;
                int n=vertices.Count;
                vertices.Add(center+new Vector3(x0,0,y0)); vertices.Add(center+new Vector3(x1,0,y0));
                vertices.Add(center+new Vector3(x1,0,y1)); vertices.Add(center+new Vector3(x0,0,y1));
                uv.Add(g.uvBottomLeft); uv.Add(g.uvBottomRight); uv.Add(g.uvTopRight); uv.Add(g.uvTopLeft);
                for (int j=0;j<4;j++) tint.Add(color);
                indices.Add(n); indices.Add(n+1); indices.Add(n+2); indices.Add(n); indices.Add(n+2); indices.Add(n+3);
                left+=g.advance;
            }
        }
    }

#if UNITY_EDITOR || !UNITY_5_3_OR_NEWER
    public PianoPhoto.Snapshot CapturePhotoGeometry()
    {
        if (keys.Count == 0 || !root || !root.gameObject.activeSelf) return null;
        var copy = new PianoPhoto.KeyMesh[keys.Count];
        var transform = root.localToWorldMatrix;
        for (int i = 0; i < keys.Count; i++)
        {
            var key = keys[i];
            copy[i] = new PianoPhoto.KeyMesh(key.Surface, transform*key.Pose, key.State,
                showNames && !readingTest ? PianoPractice.NoteName(key.Key.Midi) : "", key.Key.IsBlack,
                key.Approach >= 0 ? Mathf.RoundToInt(255 * key.LandingFaceAlpha) : 76,
                key.Approach >= 0 ? Mathf.RoundToInt(255 * key.LandingRimAlpha(HideIdleRims)) : (HideIdleRims && key.State==0 && !solidPreview ? 0 : 255),
                key.Approach >= 0 ? key.CueColor : key.State >= JamTonic ? (Color32)JamTint(key.State) : (Color32?)null, Mathf.RoundToInt(255*key.StripAlpha));
        }
        return new PianoPhoto.Snapshot(copy);
    }
#endif

    public int Hit(Ray ray, out Vector3 point)
    {
        point = default;
        if (keys.Count == 0) return -1;
        Ray localRay = new Ray(bed.Local(ray.origin-bed.Origin),bed.Local(ray.direction));
        int midi = -1; float closest = 4;
        foreach (var key in keys)
        {
            var rayAtRest=key.Travel==0 ? localRay : new Ray(key.UndoPose.MultiplyPoint3x4(localRay.origin),
                key.UndoPose.MultiplyVector(localRay.direction));
            if (key.Surface.TryHit(rayAtRest,ref closest)) midi=key.Key.Midi;
        }
        if (midi >= 0) point = ray.GetPoint(closest);
        return midi;
    }

    public bool FingerKey(Vector3 fingertip, out int midi, out float height)
    {
        midi = -1; height = 0;
        float above = Vector3.Dot(fingertip-bed.Origin,bed.Normal);
        if (above < -.024f || above > .085f) return false;
        midi = Hit(new Ray(fingertip + bed.Normal*.10f,-bed.Normal),out var hit);
        if (midi < 0) return false;
        height = Vector3.Dot(fingertip-hit,bed.Normal);
        return true;
    }

    public bool TryShiftRegister(int semitones)
    {
        if (keys.Count == 0 || keys[0].Key.Midi+semitones < 0 || keys[keys.Count-1].Key.Midi+semitones > 127) return false;
        if (semitones == 0) return true;
        foreach (var item in keys) item.Key.Midi += semitones;
        RebuildText();
        return true;
    }

    internal Vector3 BlackFrontRight(int note)=>root.TransformPoint(SurfaceForNote(note).Vertices[1]);

    internal Vector3 BlackTip(int note)
    {
        var v=SurfaceForNote(note).Vertices;
        return root.TransformPoint((v[0]+v[1])*.5f);
    }

    internal Vector3 KeybedNormal => root.up;
    internal Vector3 KeybedBack => root.forward;
    internal Vector3 WhiteCorner(int note,bool treble,bool rear) =>
        root.TransformPoint(SurfaceForNote(note).WhiteCorner(treble,rear));

    private PianoKeySurface SurfaceForNote(int midi)
    {
        int i = midi - keys[0].Key.Midi;
        if (i >= 0 && i < keys.Count && keys[i].Key.Midi == midi) return keys[i].Surface;
        foreach (var key in keys) if (key.Key.Midi == midi) return key.Surface;
        return null;
    }

    private void UpdateNoteBars(PianoPractice music, float elapsed) => DrawNoteBarsAt(music,elapsed,DateTime.UtcNow);

    private void DrawNoteBarsAt(PianoPractice music, float elapsed, DateTime frameTime)
    {
        if(music.GesturePaused)return;
        fallingNotes.Update(music, elapsed, frameTime);
        if (!fallingMesh)
        {
            if (fallingNotes.Visible.Count == 0) return;
            fallingMaterial = new Material(ink);
            fallingMaterial.SetInt("_Cull",(int)CullMode.Back);
            fallingMaterial.SetInt("_WriteDepth",1);
            fallingMaterial.renderQueue = (int)RenderQueue.Geometry+2;
            fallingMesh = CreateMesh("Falling lesson notes",new[] { fallingMaterial },true);
            fallingLabels = CreateMesh("Falling note names",new[] { textMaterial },true);
            noteBars = new PianoNoteBars();
        }
        var vertical=bed.Local(Vector3.up);
        noteBars.Draw(fallingMesh, fallingNotes.Visible, findSurface, vertical, fallingLabels, font, atlasChanged, fallingNotes.ProjectedWindow, PianoGrandFlock.Center(bed.Width,bed.Depth));
    }

    private static string ActionWord(KeyAction action) => action switch {
        KeyAction.Lift => "LIFT", KeyAction.Hold => "HOLD", KeyAction.Press => "PRESS", _ => ""
    };

    private PianoTonnetz keyMap;
    private bool UpdateKeyActions(PianoPractice music)
    {
        bool guide=(music.GuidedMastery || music.IsPracticing && music.Sections?.Continuous==true) && !music.MenuOpen && music.PreviewBeat<0 && menuNumbers==0;
        var map=music.MenuOpen ? null : music.Tonnetz;
        bool changed=map!=keyMap;
        keyMap=map;
        foreach(var key in keys)
        {
            var action=map!=null ? map.Cue(key.Key.Midi) : guide ? music.ActionForKey(key.Key.Midi) : KeyAction.None;
            if(key.Action==action) continue;
            key.Action=action;
            changed=true;
        }
        if(changed)
        {
            var summary=new System.Text.StringBuilder();
            for(var action=KeyAction.Lift; action<=KeyAction.Press; action++)
            {
                bool first=true;
                foreach(var key in keys)
                {
                    if(key.Action!=action) continue;
                    if(first)
                    {
                        if(summary.Length>0) summary.Append("    ");
                        summary.Append(ActionWord(action));
                        first=false;
                    }
                    summary.Append(' ').Append(PianoPractice.NoteName(key.Key.Midi));
                }
            }
            actionSummary=summary.ToString();
        }
        return changed;
    }

    public void Highlight(PianoPractice music, int calibrationNote = -1)
    {
        if (!root || !root.gameObject.activeInHierarchy) return;
        int locations=music.IsTutorial && !music.MenuOpen && music.Flight!=null ?
            music.Flight.KeyMask : 0;
        bool actionsChanged=UpdateKeyActions(music);
        bool test=music.IsPracticing && !music.MenuOpen && music.Sections?.HideKeyCues==true;
        if (actionsChanged || locations!=flightLabels || test!=readingTest)
        {
            flightLabels=locations; readingTest=test;
            RebuildText();
        }
        AnimateKeys(music,Time.unscaledDeltaTime);
        UpdateNoteBars(music,music.MenuOpen ? 0f : Time.unscaledDeltaTime);
        DrawStrikes(music,false);
        PaintFeedback(music,calibrationNote,Time.unscaledTime);
    }

    private void PoseLabel(VisualKey key)
    {
        for(int i=key.LabelStart;i<key.LabelEnd;i++)
            posedLabels[i]=key.Pose.MultiplyPoint3x4(restLabels[i]);
    }

    private void AnimateKeys(PianoPractice music,float elapsed)
    {
        bool dirty=false, labelsDirty=false;
        foreach (var key in keys)
        {
            bool down=music.KeyDownForDisplay(key.Key.Midi);
            if (down && key.Travel == 0) ProjectPress(key.Key.Midi);
            float travel=Mathf.MoveTowards(key.Travel,down?1:0,elapsed/(down?.035f:.065f));
            if (travel==key.Travel) continue;
            key.Travel=travel;
            key.PoseKey();
            int offset=key.VertexOffset;
            foreach (var vertex in key.Surface.Vertices)
                posedKeys[offset++]=key.Pose.MultiplyPoint3x4(vertex);
            for (int j=0;j<4;j++)
                posedKeys[offset++]=key.Pose.MultiplyPoint3x4(key.Surface.StripCorner(j));
            PoseLabel(key);
            labelsDirty|=key.LabelEnd>key.LabelStart;
            dirty=true;
        }
        if (dirty) surfaceMesh.SetVertices(posedKeys);
        if (labelsDirty) textMesh.SetVertices(posedLabels);
    }

    // The badge and its animated symbol share a mesh so they fade together.
    private void StrikeQuad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color32 color)
    {
        int n=strikeVertices.Count;
        strikeVertices.Add(a); strikeVertices.Add(b); strikeVertices.Add(c); strikeVertices.Add(d);
        for (int i=0;i<4;i++) strikeColors.Add(color);
        strikeIndices.Add(n); strikeIndices.Add(n+1); strikeIndices.Add(n+2);
        strikeIndices.Add(n); strikeIndices.Add(n+2); strikeIndices.Add(n+3);
    }

    private static readonly int[] timingSides={-1,1};
    private void DrawStrikes(PianoPractice music,bool projected)
    {
        strikeVertices.Clear(); strikeColors.Clear(); strikeIndices.Clear();
        judgmentVertices.Clear(); judgmentUV.Clear(); judgmentColors.Clear(); judgmentIndices.Clear();
        var kind=music.StrikeAt(music.LastStrikeNote,out float t);
        if (kind!=PianoPractice.StrikeTiming.None && !music.MenuOpen && !music.GesturePaused)
        {
            // Put the judgment beside the note landing, in the same sightline as the next attack.
            var lift=projected ? new Vector3(0,.4695f,.8829f) : new Vector3(0,.82f,.5724f);
            var side=Vector3.right;
            var front=Vector3.Cross(lift,side);
            var surface=keys.Count>0 ? SurfaceForNote(music.LastStrikeNote) : null;
            var landing=surface==null ? new Vector3(bed.Width*.5f,0,bed.Depth) :
                projected ? surface.ProjectedLanding : surface.RearLanding;
            var center=landing+lift*.055f+front*.006f;
            byte alpha=(byte)(255*Mathf.Clamp01((1-t)*3));
            bool early=kind==PianoPractice.StrikeTiming.Early;
            bool onTime=kind==PianoPractice.StrikeTiming.OnBeat;
            var accent=onTime ? new Color32(255,192,54,alpha) : early ? new Color32(255,65,155,alpha) : new Color32(72,240,235,alpha);
            // Two peripheral strokes sweep up, out or down, leaving the centre
            // of the incoming note lane open.
            float sweep=1-(1-t)*(1-t);
            float rise=onTime ? 0 : (early ? 1 : -1)*(.010f+.040f*sweep);
            foreach (int sign in timingSides)
            {
                var inner=center+side*(sign*.062f);
                var outer=inner+side*(sign*(.025f+.075f*sweep))+lift*rise;
                StrikeQuad(inner-lift*.003f,outer-lift*.002f,outer+lift*.002f,inner+lift*.003f,accent);
            }
            var across=side*.064f;
            var high=lift*.016f;
            StrikeQuad(center-across-high,center+across-high,center+across+high,center-across+high,new Color32(11,16,34,(byte)(alpha*.92f)));
            center+=front*.001f;
            var icon=center-side*.044f;
            if (onTime)
            {
                for(int i=0;i<8;i++)
                {
                    float a=i*Mathf.PI*.25f;
                    var ray=side*Mathf.Cos(a)+lift*Mathf.Sin(a);
                    var tangent=side*(-Mathf.Sin(a))+lift*Mathf.Cos(a);
                    var tip=icon+ray*(.006f+.007f*t*(2-t));
                    var mid=tip-ray*.003f;
                    StrikeQuad(tip,mid+tangent*.0016f,tip-ray*.006f,mid-tangent*.0016f,accent);
                }
            }
            else
            {
                var direction=early ? lift : -lift;
                for(int i=0;i<2;i++)
                {
                    var basePoint=icon+direction*(-.008f+.007f*i+.006f*t);
                    var peak=basePoint+direction*.005f;
                    var thickness=direction*.0025f;
                    StrikeQuad(basePoint-side*.008f,peak,peak+thickness,basePoint-side*.008f+thickness,accent);
                    StrikeQuad(peak,basePoint+side*.008f,basePoint+side*.008f+thickness,peak+thickness,accent);
                }
            }
            AddJudgment(onTime ? "ON TIME" : early ? "EARLY" : "LATE",center+side*.012f,lift,alpha);
        }
        ref Mesh marks=ref (projected ? ref projectedStrikes : ref strikeMesh);
        ref Mesh words=ref (projected ? ref projectedJudgment : ref judgmentMesh);
        if (marks && marks.vertexCount>0) marks.Clear();
        if (words && words.vertexCount>0) words.Clear();
        if (strikeVertices.Count==0) return;
        if (!marks) marks=projected ? new Mesh {name="Projected timing"} : CreateMesh("Played note timing",new[] { ink },true);
        marks.SetVertices(strikeVertices); marks.SetColors(strikeColors); marks.SetTriangles(strikeIndices,0);
        if (judgmentVertices.Count==0) return;
        if (!words) words=projected ? new Mesh {name="Projected timing words"} : CreateMesh("Timing words",new[] { textMaterial },true);
        words.SetVertices(judgmentVertices); words.SetUVs(0,judgmentUV); words.SetColors(judgmentColors); words.SetTriangles(judgmentIndices,0);
    }

    private void AddJudgment(string word,Vector3 center,Vector3 lift,byte alpha)
    {
        const float scale=.0225f/FontPixels;
        float width=0;
        foreach (char c in word)
            if (font.GetCharacterInfo(c,out var g,FontPixels)) width+=g.advance;
        float x=-width*.5f;
        foreach (char c in word)
        {
            if (!font.GetCharacterInfo(c,out var g,FontPixels)) continue;
            if (c!=' ')
            {
                var left=center+Vector3.right*((x+g.minX)*scale);
                var right=center+Vector3.right*((x+g.maxX)*scale);
                var low=lift*((g.minY-FontPixels*.35f)*scale);
                var high=lift*((g.maxY-FontPixels*.35f)*scale);
                int n=judgmentVertices.Count;
                judgmentVertices.Add(left+low); judgmentVertices.Add(right+low);
                judgmentVertices.Add(right+high); judgmentVertices.Add(left+high);
                judgmentUV.Add(g.uvBottomLeft); judgmentUV.Add(g.uvBottomRight);
                judgmentUV.Add(g.uvTopRight); judgmentUV.Add(g.uvTopLeft);
                for(int i=0;i<4;i++) judgmentColors.Add(new Color32(255,255,255,alpha));
                judgmentIndices.Add(n); judgmentIndices.Add(n+1); judgmentIndices.Add(n+2);
                judgmentIndices.Add(n); judgmentIndices.Add(n+2); judgmentIndices.Add(n+3);
            }
            x+=g.advance;
        }
    }

    private void PaintFeedback(PianoPractice music,int calibrationNote,float now)
    {
        bool changed = false;
        foreach (var key in keys)
        {
            int n = key.Key.Midi;
            bool incoming = fallingNotes.TryNextAttack(n, out var cue);
            // Keep the contact flash visible when the score advances past the attack.
            if (!incoming && key.Approach >= 0 && fallingNotes.TryLanding(n, out var contact) &&
                contact.Bottom == 0 && (key.Approach < 255 || now < key.FlashUntil))
            {
                cue = contact;
                incoming = true;
            }
            bool early=music.Sections?.Early(n)==true || (music.IsOdeLesson && music.StrikeAt(n,out _)==PianoPractice.StrikeTiming.Early);
            int state = early ? 5 : music.ShowPlayed(n) ? 3 : incoming ? (cue.Bass ? 4 : 2) :
                n == calibrationNote ? 2 : 0;
            int baseScaleState=0;
            if (immersive && !readingTest && !music.MenuOpen && music.DisplayScale!=null)
            {
                int degree=music.DisplayScale.DegreeOf(n);
                baseScaleState=degree==0 ? JamTonic : degree>0 ? JamMember : JamOutside;
            }
            if (immersive && !music.MenuOpen && music.ExploredScale?.IsJam==true)
            {
                int degree=music.ExploredScale.DegreeOf(n);
                bool chordTone=music.ExploredScale.IsNeoSoulTrack &&
                    music.ExploredScale.KeyLight(n,music.ExploredChord)==PianoScale.Light.Root;
                state=degree==0 ? JamTonic : degree>0 || chordTone ? JamMember : JamOutside;
            }
            else if(music.Tonnetz!=null && !music.MenuOpen && state!=3)
            {
                var chart=music.Tonnetz;
                state=n%12==chart.Tonic || (chart.ChordMask&(1<<(n%12)))!=0 ? 2 :
                    chart.Scale.DegreeOf(n)>=0 ? 1 : 0;
            }
            else if (music.ExploredScale != null && state != 3)
            {
                state = music.ExploredScale.KeyLight(n,music.ExploredChord) switch {
                    PianoScale.Light.Root => 2,    // Gold.
                    PianoScale.Light.Member => 1,  // Blue.
                    _ => 0
                };
            }
            if (music.IsAuroraLesson && !music.MenuOpen && state==0 && n==music.TargetNote) state=1;
            if (music.Flight!=null && music.IsTutorial && !music.MenuOpen && state==0 && music.Flight.Light(n))
                state=music.Flight.Pulse && n==PianoFlight.Bass ? 2 : FlightDegree+PianoScale.CMajor.DegreeOf(n);
            int jamPulse=music.JamPulse(n,now);
            if(jamPulse!=0 && !music.IsHeld(n))state=jamPulse>0 ? JamAdded : JamRemoved;
            if (music.IsPracticing && music.Phrase!=null && !music.MenuOpen && state==0 && music.Phrase.Lit(n)) state=1;
            if (readingTest) { state=0; incoming=false; }
            if (music.GesturePaused && music.KeyDownForDisplay(n)) state=3;
            if (menuNumbers!=0)
            {
                state=MenuNumber(n)!=0 && music.KeyDownForDisplay(n) ? 3 : 0;
                incoming=false;
            }
            // Reserve full proximity for contact. Rounding alone can change color while the bar is airborne.
            int approach = -1;
            if (incoming && state != 3 && state != 5)
                approach = cue.Bottom <= 0f ? 255 : Mathf.Min(254, Mathf.RoundToInt(255f * cue.Approach));
            if (approach == 255 && key.Approach != 255) key.FlashUntil = now + VisualKey.FlashDuration;
            bool flash = approach == 255 && now < key.FlashUntil;
            if (baseScaleState==key.BaseScaleState && state == key.State && approach == key.Approach && flash == key.Flash) continue;
            key.BaseScaleState=baseScaleState;
            key.Flash = flash;
            key.State = state;
            key.Approach = approach;
            Paint(key);
            changed = true;
        }
        if (changed) surfaceMesh.colors32 = colors;
        if (atlasChanged && textMesh) RebuildText();
    }

    private void Paint(VisualKey key)
    {
        Color tint = key.Approach >= 0 ? (Color)key.CueColor :
            key.State >= JamTonic ? JamTint(key.State) : key.State == 5 ? new Color(1f,.04f,.48f,.9f) : key.State == 3 ? Playing : key.State == 2 ? Target : key.State == 1 ? ScaleTone : Rest;
        float faceAlpha = key.State == 0 ? 0 : tint.a;
        float rimAlpha = key.State == 0 ? (HideIdleRims ? 0 : Rest.a) : .93f;
        if (key.Approach >= 0)
        {
            faceAlpha = key.LandingFaceAlpha;
            rimAlpha = key.LandingRimAlpha(HideIdleRims);
        }
        if (inspection && !solidPreview)
        {
            tint=new Color(1f,.78f,.14f);
            faceAlpha=0; rimAlpha=.95f;
        }
        if (solidPreview && key.State == 0 && key.Approach < 0)
        {
            tint=key.Key.IsBlack ? new Color(.12f,.14f,.16f) : new Color(.94f,.94f,.90f);
            faceAlpha=.96f; rimAlpha=1f;
        }
        bool menuChoice=menuNumbers!=0 && MenuNumber(key.Key.Midi)!=0;
        if(menuChoice)
        {
            tint=key.State==3 ? new Color(1f,.67f,.20f) : new Color(.69f,1f,.93f);
            faceAlpha=.94f; rimAlpha=1;
        }
        var shape = key.Surface;
        for (int i = 0; i < shape.Vertices.Count; i++)
        {
            bool rim = i >= shape.SolidVertices;
            float shade = shape.Shades[i];
            float alpha = rim ? rimAlpha : faceAlpha;
            Color pixel = new Color(tint.r*shade,tint.g*shade,tint.b*shade,alpha);
            if (menuChoice && rim) pixel=new Color(.04f,.13f,.17f,1f);
            if(immersive)
            {
                var baseTone=key.Key.IsBlack ? new Color(.09f,.11f,.16f) : new Color(.84f,.86f,.91f);
                if(key.BaseScaleState!=0 && key.State<JamTonic)
                {
                    Color palette=JamTint(key.BaseScaleState);
                    baseTone=Color.Lerp(baseTone,palette,palette.a);
                    if(key.Approach>=0) alpha=0; // Timing is drawn at the landing mark.
                }
                if(rim)baseTone*=.55f;
                pixel=Color.Lerp(baseTone*shade,pixel,alpha);
                pixel.a=1;
            }
            colors[key.VertexOffset+i] = pixel;
        }
        var strip = key.CueColor;
        strip.a = immersive && key.BaseScaleState!=0 ? (byte)0 : (byte)Mathf.RoundToInt(255 * key.StripAlpha);
        for (int j=0;j<4;j++) colors[key.VertexOffset+shape.Vertices.Count+j] = strip;
    }
}
