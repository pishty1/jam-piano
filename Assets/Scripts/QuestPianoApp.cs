using System;
using System.IO;
using UnityEngine;

public sealed class QuestPianoApp : MonoBehaviour
{
    private enum Mode { PinCorners, Play }
    private float showControlHelpUntil;
    private readonly Vector3[] corners = new Vector3[4];
    private int exercise = -1;
    private Mode mode;
    private readonly PianoCornerPins pins = new PianoCornerPins();
    private PianoPinMarkers pinMarkers;
    private bool formatStickReady;
    private static readonly string[] PinTitles = {
        "1/4 · Front left · lowest key", "2/4 · Front right · highest key",
        "3/4 · Back right · highest key", "4/4 · Back left · lowest key"
    };
    private PianoKeyboardAnchor keyboard;
    private PianoMarkerlessScan geometric;
    private bool awaitingAnchor, hadAnchorTracking;
    private double resumeCameraAt;
    private readonly double[] lastMidiChange = new double[128];
    private PianoMidiRegister register;
    private bool isPaused;
    private PianoSegmenter.Result activeMap;
    private QuestPianoRig rig;
    private OVRDisplay display;
    private PianoPractice music;
    private Material ink;
    private PianoOverlay overlay;
    private PianoFitGuide fitGuide;
    private PianoMiddleCorners middle;
    private bool inspectingRaisedFit, superimposed;
    private PianoMarkerlessScan CreateScanner()
    {
        var scan=new PianoMarkerlessScan(keyboard,activeMap,teed,maskModel,rawModel) {MaskImageReady=edgePreview.ReceiveMasks};
        return scan;
    }
    private PianoTutorialMenu menu;
    private bool chartPinchReady, calibrationPinchReady;
    private readonly PianoMenuInput menuInput = new PianoMenuInput();
    private PianoTeedModel teed;
    private byte[] maskModel,rawModel;
    private PianoEdgePreview edgePreview;
    private string message = "";
    private float messageUntil;
    private static Font font;
    private void Start()
    {
        for (int i = 0; i < lastMidiChange.Length; i++) lastMidiChange[i] = double.NegativeInfinity;
        rig = GetComponent<QuestPianoRig>();
        music = GetComponent<PianoPractice>() ?? gameObject.AddComponent<PianoPractice>();
        music.SetFlightSound(PlayerPrefs.GetInt("Jam.FlightSound",1)!=0);
        music.SetMidiSound(PlayerPrefs.GetInt("Jam.MidiSound",1)!=0);
        music.SetBlindTests(PlayerPrefs.GetInt("Jam.BlindTests",1)!=0);
        music.SetMetronome(PlayerPrefs.GetInt("Jam.Metronome",0)!=0);
        music.SetTempo(PlayerPrefs.GetInt("Jam.TutorialTempo",100));
        ink = new Material(Resources.Load<Shader>("PianoInk"));
        overlay = new PianoOverlay(transform, ink);
        fitGuide=new PianoFitGuide(transform,ink);
        middle=new PianoMiddleCorners(transform,ink);
        pinMarkers=new PianoPinMarkers(transform,ink);
        MakeConductorMenu();
        music.MidiNotePressed += OnMidiNote;
        music.MidiKeyChanged += OnMidiChanged;
        music.MidiInputReset += ResetPianoInput;
        music.ReadFingerHints = ReadAcousticFingerHints;
        music.TutorialFinished += OnTutorialFinished;
        offerSavedPlacement=File.Exists(SavedFitPath) || File.Exists(RecoveredPath);
        restorePending=true;
        RefreshText();
        Debug.Log("Jam Piano ready for keyboard placement.");
    }

    private void ReadAcousticFingerHints(bool[] hints)
    {
        if (mode == Mode.Play && !isPaused && !restoring && !awaitingAnchor && !adjustingSavedPose &&
            !confirmRecovered && (!inspectingRaisedFit || superimposed))
            PianoAcousticHands.Fill(rig, overlay, hints);
    }

    private void OnMidiNote(int note)
    {
        // Only independent keyboard packets can verify the hand-to-key registration.
        if (!music.AcousticMode) register?.NoteOn(note);
        overlay?.ProjectPress(note);
    }

    private void ResetPianoInput()
    {
        menuInput.Reset();
        geometric?.ClearSelections();
    }

    private void SelectKeyForRefinement(int note) =>
        geometric?.RequestRefinement(note, Time.realtimeSinceStartupAsDouble);

    private static FitAction FeedbackAction(int note) => note==60 ? FitAction.Worse :
        note==62 ? FitAction.Next : note==64 ? FitAction.Finish : FitAction.Better;


    private void OnMidiChanged(int note, DateTime time, bool down)
    {
        if (down && stageActive && !music.MenuOpen && !music.AcousticMode)
        {
            float latency=(float)(DateTime.UtcNow-time).TotalSeconds;
            if (latency>=-.01f && latency<.10f)
                overlay?.ShadowAttack(note,Time.unscaledTime-Mathf.Max(0,latency));
        }
        if (note >= 0 && note < lastMidiChange.Length) lastMidiChange[note] = Time.realtimeSinceStartupAsDouble;
        if (mode == Mode.Play && !isPaused)
        {
            if(confirmRecovered || adjustingSavedPose)return;
            if(middle.Active)
            {
                if(down && CanAdjustFit) CornerInput(note);
                return;
            }
            if(comparisonBase!=null)
            {
                if(CanAdjustFit && Array.IndexOf(PianoFitGuide.FeedbackNotes,note)>=0)
                {
                    if(down)choiceNote=note;
                    else if(choiceNote==note)
                    {
                        choiceNote=-1;
                        ChooseFit(FeedbackAction(note));
                    }
                }
                return;
            }
            if (!menu.Open && menuInput.WantsMenu(time)) OpenTutorialMenu();
            Action<int> selectOnHold = null;
            if (!menu.Open && !music.IsPracticing && !music.TutorialCompleted && !awaitingAnchor)
            {
                if (music.Tonnetz!=null) { if (!music.Tonnetz.Guided) selectOnHold=music.Tonnetz.ChooseTonic; }
                else if (music.ExploredChord >= 0 && !music.ExploredScale.IsJam) selectOnHold = music.SelectChordRoot;
                else if (music.ExploredScale == null && geometric != null) selectOnHold = SelectKeyForRefinement;
            }
            menuInput.Key(note,down,time,menu.Open,menu.SelectNotes,selectOnHold);
        }
    }

    private void CloseGeometry()
    {
        geometric?.Suspend(rig);
        geometric?.Dispose();
        geometric = null;
        middle?.ResetHistory();
        middle?.Hide();
        fitGuide?.Hide();
        adjustingSavedPose=reviewingNewPlacement=false;
        chosenFit=comparisonBase=previewFit=null;
        choiceNote=-1;
        inspectingRaisedFit=false;
        overlay.SetSolidPreview(false);
        keyboard?.Dispose();
        keyboard = null;
        awaitingAnchor = hadAnchorTracking = false;
    }

    private Vector3[] chosenFit, comparisonBase, previewFit;
    private int option, choiceNote = -1;
    private readonly float[] fitSteps = new float[3];
    private int nextGuess=1, rejected;
    private string fitResponse;
    private static readonly string[] FitNames = {
        "Automatic fit", "Back edge lower", "Back edge higher",
        "Farther from you", "Closer to you", "Turned left", "Turned right"
    };

    private bool CanAdjustFit => mode == Mode.Play && !awaitingAnchor && !menu.Open &&
        !music.IsPracticing && !music.TutorialCompleted && music.ExploredScale == null;

    private static Vector3[] FitOption(Vector3[] basis,int index,float step)
    {
        var right=(basis[1]-basis[0]).normalized;
        var normal=Vector3.Cross(basis[3]-basis[0],right).normalized;
        var back=Vector3.Cross(right,normal);
        var pivot=(basis[0]+basis[1])*.5f;
        var rotation=Quaternion.identity;
        var shift=Vector3.zero;
        if(index==1 || index==2)rotation=Quaternion.AngleAxis((index==1 ? 1.5f : -1.5f)*step,right);
        if(index==3 || index==4)shift=back*(index==3 ? .004f : -.004f)*step;
        if(index==5 || index==6)
        {
            pivot=(basis[0]+basis[2])*.5f;
            rotation=Quaternion.AngleAxis((index==5 ? -.5f : .5f)*step,normal);
        }
        var result=(Vector3[])basis.Clone();
        if(index!=0)
            for(int i=0;i<4;i++)result[i]=pivot+rotation*(basis[i]-pivot)+shift;
        return result;
    }

    private void StartLandmark()
    {
        middle.StartAtRendered(keyboard.Frame.InverseTransformPoint(middle.RenderedCorner(overlay)));
    }

    private void StartManualCalibration()
    {
        if(music.ExploredScale!=null) EndTutorial();
        confirmRecovered=false;
        if(OVRInput.Get(OVRInput.RawButton.LHandTrigger,OVRInput.Controller.LTouch)) BeginComparison();
        else BeginMiddleCorners();
    }

    private void BeginMiddleCorners()
    {
        var basis=chosenFit??keyboard.Display;
        if(!middle.Begin(basis,activeMap)){BeginComparison();return;}
        previewFit=(Vector3[])basis.Clone();
        menuInput.Reset();
        geometric.Suspend(rig);
        inspectingRaisedFit=false;
        overlay.SetSolidPreview(false);
        ApplyReviewPose(previewFit);
        StartLandmark();
    }

    private int CornerRotation()
    {
        // Direction-down fires once per stick deflection and requires no key mapping.
        if(OVRInput.GetDown(OVRInput.RawButton.RThumbstickLeft))
            return OVRInput.Get(OVRInput.RawButton.RHandTrigger)?132:128;
        if(OVRInput.GetDown(OVRInput.RawButton.RThumbstickRight))
            return OVRInput.Get(OVRInput.RawButton.RHandTrigger)?133:129;
        if(OVRInput.GetDown(OVRInput.RawButton.RThumbstickUp))return 130;
        if(OVRInput.GetDown(OVRInput.RawButton.RThumbstickDown))return 131;
        return -1;
    }

    private void CornerInput(int note)
    {
        if(note!=62)
        {
            if(note>=128)
            {
                if(middle.Rotate(note-128,ApplyReviewPose))previewFit=middle.Fit();
                return;
            }
            if(middle.AtTip || middle.AtWidth)
            {
                if(middle.AtWidth ? note!=50 && note!=52 : note!=57 && note!=59)return;
                var next=PianoKeyFusion.CopyMap(activeMap);
                float depth=Vector3.Distance(corners[3],corners[0]);
                bool changed=middle.AtWidth
                    ? PianoSegmenter.AdjustBlackWidth(next,(note==52?1:-1)*.0005f/Vector3.Distance(corners[1],corners[0]))
                    : PianoSegmenter.ShiftBlackTips(next,(note==59?1:-1)*PianoMiddleCorners.Step/depth);
                if(!changed ||
                    !PianoKeySurface.CheckMap(next,corners) || !overlay.TryUpdateGeometry(next,corners))return;
                activeMap=next;
                middle.TipMoved(keyboard.Frame.InverseTransformPoint(middle.RenderedCorner(overlay)));
                return;
            }
            var previousTarget=middle.Target;
            if(middle.Move(note))
            {
                var live=middle.Fit();
                if(ApplyReviewPose(live))
                {
                    previewFit=live;
                }
                else
                {
                    middle.RejectMove(previewFit,previousTarget);
                    ApplyReviewPose(previewFit);
                }
            }
            return;
        }
        var previous=middle.LastAccepted;
        bool finished=middle.Accept(true);
        var sample=middle.LastAccepted;
        var fit=middle.Fit();
        if(!ApplyReviewPose(fit)){if(finished)middle.RetryLast();return;}
        if(!finished)
        {
            previewFit=fit;
            if(sample!=previous)StartLandmark();
            return;
        }
        middle.Remember();
        chosenFit=fit;
        previewFit=null;
        middle.Hide();
        menuInput.Reset();
        Notify(middle.Score+" · Y to refine");
        SaveKeyboardFit();
    }

    private bool adjustingSavedPose, reviewingNewPlacement, offerSavedPlacement;

    private readonly PianoAlignment alignment = new PianoAlignment();
    private readonly Vector3[] alignmentDisplay = new Vector3[4];
    private static readonly string[] AlignmentControls = {
        "Press an index trigger or side grip to preview",
        "Left index · Slide · stick left/right or forward/back",
        "Left grip · Height · stick up/down",
        "Right index · Turn · stick left/right",
        "Right grip · Tilt · stick up/down or left/right"
    };

    private void BeginPoseTouchUp()
    {
        if(savingFit || keyboard==null)return;
        adjustingSavedPose=true;
        alignment.Select(PianoAlignment.Tool.None, Time.unscaledTime);
        previewFit=(Vector3[])(chosenFit ?? keyboard.Display).Clone();
        overlay.SetFitterVisible(true);
    }

    private void UpdatePoseTouchUp()
    {
        if(!CanAdjustFit || !keyboard.Tracked)return;
        if(rig.PrimaryDown || rig.SecondaryDown)
        {
            bool keep=rig.PrimaryDown;
            if(keep)
            {
                chosenFit=previewFit;
                ApplyReviewPose(chosenFit);
                keyboard.SetDisplay(chosenFit);
                SaveKeyboardFit();
            }
            else if (reviewingNewPlacement) { BeginPinning(); return; }
            else ApplyReviewPose(chosenFit ?? keyboard.Display);
            adjustingSavedPose=reviewingNewPlacement=false;previewFit=null;
            overlay.SetFitterVisible(edgePreview.Mode==PianoEdgePreview.Detector.Fitter);
            return;
        }
        float now = Time.unscaledTime;
        if (OVRInput.GetDown(OVRInput.RawButton.LIndexTrigger)) alignment.Select(PianoAlignment.Tool.Slide, now);
        else if (OVRInput.GetDown(OVRInput.RawButton.LHandTrigger)) alignment.Select(PianoAlignment.Tool.Height, now);
        else if (OVRInput.GetDown(OVRInput.RawButton.RIndexTrigger)) alignment.Select(PianoAlignment.Tool.Turn, now);
        else if (OVRInput.GetDown(OVRInput.RawButton.RHandTrigger)) alignment.Select(PianoAlignment.Tool.Tilt, now);

        var left = OVRInput.Get(OVRInput.RawAxis2D.LThumbstick);
        var right = rig.Thumbstick;
        var stick = left.sqrMagnitude > right.sqrMagnitude ? left : right;
        bool edit = alignment.Sample(previewFit, stick, now, Time.unscaledDeltaTime, alignmentDisplay);
        if (ApplyReviewPose(alignmentDisplay) && edit) Array.Copy(alignmentDisplay, previewFit, 4);
    }

    private void BeginComparison()
    {
        comparisonBase=(Vector3[])(chosenFit??keyboard.Display).Clone();
        previewFit=comparisonBase;
        fitGuide.Begin(activeMap);
        option=0;
        nextGuess=1; rejected=0; fitResponse="Starting fit";
        for(int i=0;i<fitSteps.Length;i++)fitSteps[i]=1;
        choiceNote=-1;
        menuInput.Reset();
        geometric.Suspend(rig);
        inspectingRaisedFit=false;
        superimposed=true;
        overlay.SetSolidPreview(false);
        ApplyReviewPose(previewFit);
    }

    private enum FitAction { Finish, Next, Better, Worse }

    private void ChooseFit(FitAction action)
    {
        fitGuide?.KeepComparisonSpot();
        if(action==FitAction.Finish)
        {
            chosenFit=previewFit;
            comparisonBase=previewFit=null;
            choiceNote=-1;
            overlay.SetFitterVisible(edgePreview.Mode==PianoEdgePreview.Detector.Fitter);
            Notify("Fit selected");
            SaveKeyboardFit();
            return;
        }
        if(action==FitAction.Worse && option!=0)
        {
            rejected|=1<<option;
            int opposite=(option%2==1)?option+1:option-1;
            if((rejected & (1<<opposite))==0)nextGuess=opposite;
            else
            {
                fitSteps[(option-1)/2]=Mathf.Max(.125f,fitSteps[(option-1)/2]*.5f);
                nextGuess=2*(((option-1)/2+1)%3)+1;
            }
            option=0;
            previewFit=comparisonBase;
            fitResponse="Previous fit restored";
        }
        else if(action==FitAction.Better && option!=0)
        {
            nextGuess=option;
            fitSteps[(option-1)/2]=Mathf.Max(.125f,fitSteps[(option-1)/2]*.5f);
            comparisonBase=previewFit;
            option=0; rejected=0;
            fitResponse="Better fit kept";
        }
        else
        {
            if(action==FitAction.Better)return;
            if(rejected==126)rejected=0;
            while((rejected & (1<<nextGuess))!=0)nextGuess=nextGuess%6+1;
            option=nextGuess;
            nextGuess=nextGuess%6+1;
            previewFit=FitOption(comparisonBase,option,fitSteps[(option-1)/2]);
            fitResponse="Try this: "+FitNames[option]+".";
        }
        ApplyReviewPose(previewFit);
    }

    private bool ApplyReviewPose(Vector3[] local)
    {
        for(int i=0;i<4;i++)corners[i]=keyboard.Frame.TransformPoint(local[i]);
        return overlay.TrySetTrackedPose(corners);
    }

    private void CopyAnchoredCorners()
    {
        var local = keyboard.Display;
        for (int i = 0; i < 4; i++) corners[i] = keyboard.Frame.TransformPoint(local[i]);
    }

    private void RelocateKeyboard()
    {
        if (awaitingAnchor) return;
        inspectingRaisedFit=false;
        overlay.SetSolidPreview(false);
        menuInput.ScreenChanged();
        geometric.Suspend(rig);
        geometric.Dispose();
        // Observations from the prior tracking epoch cannot publish after relocalization.
        geometric = CreateScanner();
        awaitingAnchor = true;
        overlay.SetVisible(false);
        resumeCameraAt = Time.realtimeSinceStartupAsDouble + .75;
    }

    private void UpdateGeometry()
    {
        bool tracked = keyboard.Tracked;
        if (!awaitingAnchor && hadAnchorTracking && !tracked) RelocateKeyboard();
        hadAnchorTracking = tracked;
        if (awaitingAnchor)
        {
            // Headset sleep can suspend room tracking for an arbitrary duration.
            // Preserve the active fit until its original anchor is tracked again.
            if (!tracked) return;
            if (Time.realtimeSinceStartupAsDouble < resumeCameraAt) return;
            overlay.SetVisible(true);
            awaitingAnchor = false;
        }
        double now = Time.realtimeSinceStartupAsDouble;
        if (previewFit!=null || chosenFit!=null) { ApplyReviewPose(previewFit??chosenFit); return; }
        bool inspect=edgePreview.Mode==PianoEdgePreview.Detector.RaisedFit && music.ExploredScale==null && !music.IsTutorial && !music.TutorialCompleted;
        if(inspect && !inspectingRaisedFit)superimposed=true;
        inspectingRaisedFit=inspect;
        if(inspect && !menu.Open && OVRInput.GetDown(OVRInput.RawButton.LHandTrigger))superimposed=!superimposed;
        bool lifted=inspect && !superimposed;
        overlay.SetSolidPreview(lifted);
        var correctedMap = geometric.Step(rig, now < resumeCameraAt, music, lastMidiChange,
            !music.IsTutorial && music.ExploredScale==null && edgePreview.Mode==PianoEdgePreview.Detector.KeyMasks, music.IsTutorial ? activeMap : null);
        CopyAnchoredCorners();
        if (correctedMap != null && !overlay.TryUpdateGeometry(correctedMap, corners))
        {
            // Rebase subsequent observations on the geometry that actually rendered.
            geometric.Suspend(rig);
            geometric.Dispose();
            geometric = CreateScanner();
            Debug.LogWarning("Jam Piano kept the previous key shapes after a mesh check.");
        }
        else if(correctedMap!=null)activeMap=correctedMap;
        if(lifted){
            var lift=.16f*Vector3.Cross(corners[3]-corners[0],corners[1]-corners[0]).normalized;
            for(int i=0;i<corners.Length;i++)corners[i]+=lift;
        }
        overlay.SetTrackedPose(corners);
    }

    [Serializable] private sealed class SavedFit
    {
        public string uuid;
        public bool controllerPinned;
        public Vector3[] local;
        public int whites;
        public PianoSegmenter.Result map;
    }
    [Serializable] private sealed class RecoveredFit
    {
        public Vector3[] world;
        public int whites,lowest;
        public float width,tip,height;
    }
    private bool restorePending,restoring,confirmRecovered,savingFit;
    private int restoreEpoch,saveEpoch;
    private string SavedFitPath=>Path.Combine(Application.persistentDataPath,"saved-keyboard.json");
    private string RecoveredPath=>Path.Combine(Application.persistentDataPath,"recovered-keyboard.json");

    private async void OpenLastFit()
    {
        restorePending=false;restoring=true;
        int epoch=++restoreEpoch;
        PianoKeyboardAnchor candidate=null;
        try
        {
            if(File.Exists(SavedFitPath))
            {
                var fit=JsonUtility.FromJson<SavedFit>(File.ReadAllText(SavedFitPath));
                if(fit.local?.Length!=4 || fit.map?.Keys==null || fit.map.Keys.Length==0 ||
                    !PianoKeySurface.CheckMap(fit.map,fit.local))throw new IOException("Invalid saved key geometry");
                candidate=new PianoKeyboardAnchor();
                if(await candidate.Restore(Guid.Parse(fit.uuid),fit.local,fit.whites) && this && epoch==restoreEpoch)
                {
                    keyboard=candidate;candidate=null;
                    ShowSavedFit(fit.map, fit.controllerPinned);
                    Notify("Saved keyboard");
                    return;
                }
                if(!this || epoch!=restoreEpoch)return;
                // A lost room anchor still leaves the measured instrument intact.
                // Stage those dimensions in front of the player for repositioning.
                var forward=Vector3.ProjectOnPlane(rig.Head.forward,Vector3.up);
                if(forward.sqrMagnitude<.001f)forward=Vector3.Cross(rig.Head.right,Vector3.up);
                forward.Normalize();
                var span=fit.local[1]-fit.local[0];
                var normal=Vector3.Cross(fit.local[3]-fit.local[0],span).normalized;
                var basis=Quaternion.LookRotation(Vector3.Cross(span,normal),normal);
                var rotation=Quaternion.LookRotation(forward,Vector3.up)*Quaternion.Inverse(basis);
                var centre=(fit.local[0]+fit.local[2])*.5f;
                var guess=rig.Head.position+forward*.55f-Vector3.up*.42f;
                var staged=new Vector3[4];
                for(int i=0;i<4;i++)staged[i]=guess+rotation*(fit.local[i]-centre);
                keyboard=new PianoKeyboardAnchor();
                keyboard.Create(staged,fit.whites);
                confirmRecovered=true;
                ShowSavedFit(fit.map);
                overlay.SetFitterVisible(true);
                Debug.LogWarning("Saved keyboard dimensions staged for placement after room localization failed.");
                return;
            }
            else if(File.Exists(RecoveredPath))
            {
                var old=JsonUtility.FromJson<RecoveredFit>(File.ReadAllText(RecoveredPath));
                var map=PianoSegmenter.Layout(old.whites,old.lowest);
                PianoSegmenter.SetBlackDimensions(map,old.width,old.tip);
                foreach(var key in map.Keys)if(key.IsBlack)key.MeasuredHeight=old.height;
                if(!PianoKeySurface.CheckMap(map,old.world))throw new IOException("Invalid recovered geometry");
                keyboard=new PianoKeyboardAnchor();
                keyboard.Create(old.world,old.whites);
                confirmRecovered=true;
                ShowSavedFit(map);
                overlay.SetFitterVisible(true);
                return;
            }
        }
        catch(Exception e){Debug.LogWarning("Keyboard restore: "+e.Message);}
        finally{candidate?.Dispose();if(this && epoch==restoreEpoch)restoring=false;}
        if(this && epoch==restoreEpoch)BeginPinning();
    }
    private void ShowSavedFit(PianoSegmenter.Result map, bool refineFromPins = false)
    {
        chosenFit=refineFromPins ? null : (Vector3[])keyboard.Display.Clone();
        CopyAnchoredCorners();
        StartPlaying(map);
        geometric=CreateScanner();
        register=new PianoMidiRegister();
        rig.SetScanning(false);
    }

    private async void SaveKeyboardFit()
    {
        if(keyboard==null || activeMap==null)return;
        var owner=keyboard;
        int epoch=++saveEpoch;
        savingFit=true;
        var fit=new SavedFit {
            local=(Vector3[])(chosenFit ?? owner.Display).Clone(), whites=owner.Whites,
            map=PianoKeyFusion.CopyMap(activeMap), controllerPinned=chosenFit==null
        };
        try
        {
            var geometryIssue=PianoSegmenter.GeometryIssue(fit.map.Keys);
            if(geometryIssue!=null)throw new IOException(geometryIssue);
            var id=await owner.Persist();
            if(!this || owner!=keyboard || epoch!=saveEpoch)return;
            if(id==Guid.Empty)throw new IOException("Room anchor unavailable");
            fit.uuid=id.ToString();
            string path=SavedFitPath;
            File.WriteAllText(path+".tmp",JsonUtility.ToJson(fit));
            if(File.Exists(path))File.Replace(path+".tmp",path,null);
            else File.Move(path+".tmp",path);
            confirmRecovered=false;
            Notify("Keyboard saved in this room");
        }
        catch(Exception e)
        {
            if(this && owner==keyboard && epoch==saveEpoch){confirmRecovered=true;Notify("Save failed · A to retry");}
            Debug.LogWarning("Keyboard save: "+e.Message);
        }
        finally{if(this && epoch==saveEpoch)savingFit=false;}
    }

    private void BeginPinning()
    {
        menuInput.Reset();
        offerSavedPlacement=false;
        restoreEpoch++;
        saveEpoch++;
        restorePending=restoring=confirmRecovered=savingFit=false;
        menu?.Close();
        CloseGeometry();
        pins.Reset();
        formatStickReady=false;
        overlay.Clear();
        edgePreview.Tick(Time.realtimeSinceStartupAsDouble, null, false);
        SetPanelMode(Mode.PinCorners);
        register=null;
        activeMap=null;
        message="";
        music.StopExercise();
        resumeCameraAt=0;
        rig.SetScanning(false);
    }

    private void UpdatePinning()
    {
        if (rig.PrimaryDown)
        {
            pinMarkers.Hide();
            menu.ShowConnection();
            RefreshText();
            return;
        }

        if (OVRManager.tracker == null || !OVRManager.tracker.isPositionTracked)
        {
            pins.Reset();
            pinMarkers.Hide();
            fitGuide.Present(rig.Head, rig.Head.TransformPoint(new Vector3(0,.12f,.70f)));
            fitGuide.Say("Keyboard placement", "Look around to restore headset tracking");
            return;
        }

        bool tracked = rig.TryGetTip(out var tip);
        if (rig.SecondaryDown) pins.Undo();
        else if (pins.Rectangle != null)
        {
            float stick = rig.Thumbstick.x;
            if (Mathf.Abs(stick) < .3f) formatStickReady = true;
            else if (formatStickReady && Mathf.Abs(stick) > .7f)
            {
                pins.ChangeFormat(stick > 0 ? 1 : -1);
                formatStickReady = false;
            }
            if (rig.TriggerDown && tracked)
            {
                var map = PianoSegmenter.Layout(pins.WhiteCount, pins.LowestMidi);
                if (PianoKeySurface.CheckMap(map, pins.Rectangle))
                {
                    keyboard = new PianoKeyboardAnchor();
                    keyboard.Create(pins.Rectangle, pins.WhiteCount);
                    pinMarkers.Hide();
                    ShowSavedFit(map);
                    reviewingNewPlacement=true;
                    BeginPoseTouchUp();
                    RefreshText();
                    return;
                }
                pins.Undo();
                Notify("Check the last corner and keyboard size.");
            }
        }
        else if (rig.TriggerDown && tracked)
        {
            pins.Pin(tip);
            formatStickReady = false;
        }
        pinMarkers.Draw(pins, rig.Head, tracked, tip);
        RefreshText();
    }

    private void MakeConductorMenu()
    {
        rawModel = Resources.Load<TextAsset>("RawPianoMasks")?.bytes;
        maskModel = Resources.Load<TextAsset>("PianoKeyMasks")?.bytes;
        teed=new PianoTeedModel(Resources.Load<TextAsset>("TeedPreview")?.bytes);
        edgePreview=new PianoEdgePreview(rig,overlay,teed);
        menu = new PianoTutorialMenu(fitGuide.MenuMount,overlay,music,Tint,StartTutorial,ExploreScale,MenuChanged,music.RepeatExercise,EndTutorial);
        menu.PinKeyboardRequested += BeginPinning;
    }

    private void SetPanelMode(Mode next)
    {
        mode=next;
        overlay.SetCalibrated(next==Mode.Play);
        if(next!=Mode.Play)fitGuide.Seat(null);
    }

    public static TextMesh Label(Transform parent, string text, float height, Color color,
        TextAnchor anchor = TextAnchor.MiddleLeft)
    {
        if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var go = new GameObject("Label");
        go.transform.SetParent(parent, false);
        var tm = go.AddComponent<TextMesh>();
        tm.font = font;
        tm.fontSize = 72;
        tm.characterSize = 1f;
        tm.anchor = anchor;
        tm.color = color;
        var renderer = tm.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = font.material;
        // Off-centre labels must draw after their transparent button faces in both eyes.
        renderer.sortingOrder = 2;
        // Measure real font metrics once so all requested sizes are in metres.
        tm.text = "Hg";
        float glyphHeight = renderer.localBounds.size.y;
        go.transform.localScale = Vector3.one * (height / Mathf.Max(glyphHeight, .01f));
        tm.text = text;
        return tm;
    }

    public static LineRenderer Line(Transform parent, Material material, float width, Color color, bool loop)
    {
        var line = new GameObject("Outline").AddComponent<LineRenderer>();
        line.transform.SetParent(parent, false);
        line.useWorldSpace = true;
        line.sharedMaterial = material;
        line.startWidth = line.endWidth = width;
        line.startColor = line.endColor = color;
        line.loop = loop;
        line.positionCount = 0;
        return line;
    }

    private void Tint(Renderer renderer, Color color)
    {
        renderer.sharedMaterial = ink;
        var properties = new MaterialPropertyBlock();
        properties.SetColor("_Color", color);
        renderer.SetPropertyBlock(properties);
    }

    private float rescanHold;
    private bool rescanConsumed;
    private bool TryRestartPlacement()
    {
        if(!OVRInput.Get(OVRInput.RawButton.RThumbstick))
        {
            rescanHold=0;
            rescanConsumed=false;
            return false;
        }
        if(rescanConsumed || !(mode==Mode.PinCorners || restoring || restorePending || confirmRecovered || awaitingAnchor || CanAdjustFit))
        {
            rescanHold=0;
            return false;
        }
        rescanHold+=Time.unscaledDeltaTime;
        if(rescanHold<1)return false;
        rescanConsumed=true;
        BeginPinning();
        return true;
    }

    private float pauseHold, releaseHold;
    private bool pauseLatched;
    private readonly PianoJamRaise homeRaise=new();
    private readonly PianoJamFlick modeFlick=new();
    private float worldPinchHold, worldPinchRelease;
    private bool worldPinchLatched;
    private void UpdateWorldGesture()
    {
        if(!stageActive || mode!=Mode.Play || menu.Open || awaitingAnchor || middle.Active)
        {
            worldPinchHold=worldPinchRelease=0;
            return;
        }
        var up=Vector3.Cross(corners[3]-corners[0],corners[1]-corners[0]).normalized;
        if(!rig.TryWorldPinch(corners[0],up,out bool pinched,out bool raised))
        {
            worldPinchHold=worldPinchRelease=0;
            return;
        }
        float dt=Mathf.Min(.1f,Time.unscaledDeltaTime);
        if(!pinched)
        {
            worldPinchHold=0;
            worldPinchRelease+=dt;
            if(worldPinchRelease>=.15f) worldPinchLatched=false;
            return;
        }
        worldPinchRelease=0;
        if(!raised) { worldPinchHold=0; return; }
        worldPinchHold+=dt;
        if(!worldPinchLatched && worldPinchHold>=1f)
        {
            worldPinchLatched=true;
            overlay.ToggleWorld();
        }
    }

    private void UpdateJamGesture()
    {
        bool active=music.ExploredScale?.IsJam==true && mode==Mode.Play && !awaitingAnchor &&
            !isPaused && !middle.Active && !confirmRecovered;
        if(!active)
        {
            homeRaise.Sample(false,false,false,0);
            modeFlick.Sample(false,0,0);
            return;
        }
        var right=(corners[1]-corners[0]).normalized;
        var up=Vector3.Cross(corners[3]-corners[0],right).normalized;
        bool trackedLeft=rig.TryRaisedHand(corners[0],up,0,out bool raisedLeft,out _);
        bool pickHome=homeRaise.Sample(trackedLeft,raisedLeft,!menu.Open,Time.unscaledDeltaTime);
        if(menu.Open){ modeFlick.Sample(false,0,0); return; }
        if(pickHome || OVRInput.GetDown(OVRInput.RawButton.RThumbstickDown)){ menu.PickJamTonic(); return; }

        bool trackedRight=rig.TryRaisedHand(corners[0],up,1,out bool raisedRight,out var wrist);
        int modeDirection=modeFlick.Sample(trackedRight && raisedRight && worldPinchHold==0 && !worldPinchLatched,
            Vector3.Dot(wrist-corners[0],right),Time.unscaledTime);
        if(OVRInput.GetDown(OVRInput.RawButton.RThumbstickUp))music.CycleJam(true,1);
        if(OVRInput.GetDown(OVRInput.RawButton.RThumbstickLeft))modeDirection=-1;
        else if(OVRInput.GetDown(OVRInput.RawButton.RThumbstickRight))modeDirection=1;
        if(modeDirection!=0)music.CycleJam(false,modeDirection);
    }

    private void UpdatePauseGesture()
    {
        if(mode!=Mode.Play || !music.IsTutorial || menu.Open || awaitingAnchor || confirmRecovered ||
            middle.Active || comparisonBase!=null)
        {pauseHold=releaseHold=0;return;}
        var up=Vector3.Cross(corners[3]-corners[0],corners[1]-corners[0]).normalized;
        if(!rig.TryPausePose(corners[0],up,out bool raised))
        {pauseHold=releaseHold=0;return;}
        float dt=Mathf.Min(.1f,Time.unscaledDeltaTime);
        if(!raised)
        {
            pauseHold=0;
            releaseHold+=dt;
            if(releaseHold>=.20f)pauseLatched=false;
            return;
        }
        releaseHold=0;
        if(pauseLatched || music.HasHeldNotes){pauseHold=0;return;}
        pauseHold+=dt;
        if(pauseHold<.8f)return;
        pauseLatched=true;
        pauseHold=0;
        ResetPianoInput();
        music.SetGesturePause(!music.GesturePaused,DateTime.UtcNow);
    }

    private bool ChartActive => music?.Tonnetz!=null && mode==Mode.Play && !isPaused && !menu.Open &&
        !restoring && !awaitingAnchor && !confirmRecovered && overlay.HasTrackedSurface;

    private bool UpdateTonnetz(Ray controllerRay,bool controllerTracked,bool trigger)
    {
        var chart=overlay?.TonnetzChart;
        if(!ChartActive || chart==null){ chartPinchReady=false; return false; }
        Ray pointer=controllerRay;
        bool select=trigger;
        if(controllerTracked)chartPinchReady=false;
        else if(rig.TryHandPointer(out pointer,out bool pinched)){
            select=pinched && chartPinchReady;
            chartPinchReady=!pinched;
        }else{chartPinchReady=false;chart.ClearPointer();return false;}
        if(overlay.Hit(pointer,out _)>=0){chart.ClearPointer();return false;}
        if(!chart.Point(pointer) || !select)return false;
        chart.Select(music);
        return true;
    }

    private void Update()
    {
        if (isPaused || rig == null || rig.Head == null) return;
        if(TryRestartPlacement())return;
        if(restorePending)
        {
            if(offerSavedPlacement)
            {
                if(rig.SecondaryDown) { BeginPinning(); return; }
                if(!rig.PrimaryDown) { ShowStartupChoice(); return; }
                offerSavedPlacement=false;
            }
            if(OVRManager.tracker==null || !OVRManager.tracker.isPositionTracked)return;
            OpenLastFit();
            return;
        }
        if(restoring){fitGuide.Present(rig.Head,rig.Head.TransformPoint(new Vector3(0,.035f,.73f)));fitGuide.Say("Finding saved keyboard","Look around your piano");return;}
        if (display == null && OVRManager.display != null)
        {
            display = OVRManager.display;
            display.RecenteredPose += Recentered;
        }
        if (mode == Mode.PinCorners && !menu.Open) { UpdatePinning(); return; }
        if (mode == Mode.Play && geometric != null) UpdateGeometry();
        if (!adjustingSavedPose && !confirmRecovered && mode == Mode.Play && !menu.Open && !middle.Active && menuInput.WantsMenu(DateTime.UtcNow))
            OpenTutorialMenu();
        if(mode==Mode.Play && !awaitingAnchor)
        {
            var depth=(corners[3]-corners[0]).normalized;
            var up=Vector3.Cross(depth,corners[1]-corners[0]).normalized;
            fitGuide.Seat((corners[2]+corners[3])*.5f+depth*.085f+up*.055f);
        }
        else fitGuide.Seat(null);
        UpdateWorldGesture();
        UpdateJamGesture();
        UpdatePauseGesture();
        bool rayValid = rig.TryGetRightRay(out Ray ray);
        bool triggerDown = rig.TriggerDown;
        bool yDown=OVRInput.GetDown(OVRInput.RawButton.Y,OVRInput.Controller.LTouch);
        bool chartSelected=UpdateTonnetz(ray,rayValid,triggerDown);
        bool aiming = triggerDown || rig.AimingAtPanel;
        bool tappedConductor=!chartSelected && rayValid && triggerDown && fitGuide.Hit(ray);
        if(OVRInput.GetDown(OVRInput.RawButton.RThumbstick))showControlHelpUntil=Time.unscaledTime+5;
        int pressedKey = -1, menuRow = -1;
        if(rayValid && menu.Open && aiming)
        {
            var mount=fitGuide.MenuMount;
            var plane=new Plane(mount.forward,mount.position);
            if(plane.Raycast(ray,out float distance) && distance<4)
                menuRow=menu.Hit(mount.InverseTransformPoint(ray.GetPoint(distance)));
        }
        if(menu.Open)menu.Hover(menuRow);
        else if(!chartSelected && rayValid && triggerDown && mode==Mode.Play && !awaitingAnchor)
            pressedKey=overlay.Hit(ray,out _);
        int calibrationNote=-1;
        bool calibrationClick=false;
        if(CanAdjustFit && (middle.Active || comparisonBase!=null))
        {
            Ray pointer=ray;
            if(rayValid) { calibrationClick=triggerDown; calibrationPinchReady=false; }
            else if(rig.TryHandPointer(out pointer,out bool pinched))
            {
                calibrationClick=calibrationPinchReady && pinched;
                calibrationPinchReady=!pinched;
            }
            else calibrationPinchReady=false;
            if(calibrationClick)
            {
                calibrationNote=middle.Active ? middle.Hit(pointer) : fitGuide.FeedbackHit(pointer);
                if(calibrationNote<0 && rayValid) calibrationNote=pressedKey;
            }
        }
        else calibrationPinchReady=false;
        double now = Time.realtimeSinceStartupAsDouble;
        {
            if(adjustingSavedPose)UpdatePoseTouchUp();
            else if(confirmRecovered && !menu.Open)
            {
                if(yDown && !savingFit) BeginPinning();
                else if(rig.PrimaryDown && !savingFit)SaveKeyboardFit();
                else if(rig.SecondaryDown && !savingFit)
                {
                    if (chosenFit==null) BeginPinning();
                    else { confirmRecovered=false; BeginPoseTouchUp(); }
                }
            }
            else if (middle.Active && CanAdjustFit)
            {
                if(rig.SecondaryDown){if(middle.Previous())StartLandmark();}
                else if(CornerRotation() is int rotationCommand && rotationCommand>=0)CornerInput(rotationCommand);
                else if(rig.PrimaryDown)CornerInput(62);
                else if(calibrationClick && calibrationNote>=0)CornerInput(calibrationNote);
            }
            else if (comparisonBase!=null && CanAdjustFit)
            {
                if(rig.PrimaryDown)ChooseFit(FitAction.Finish);
                else if(calibrationClick && Array.IndexOf(PianoFitGuide.FeedbackNotes,calibrationNote)>=0 &&
                    (option!=0 || calibrationNote!=65))ChooseFit(FeedbackAction(calibrationNote));
                else if(rig.SecondaryDown)ChooseFit(FitAction.Next);
                else if(yDown)ChooseFit(FitAction.Worse);
            }
            else if (yDown && mode==Mode.Play && !awaitingAnchor && !menu.Open && !savingFit &&
                music.ExploredScale?.IsJam!=true && !music.IsPracticing && !music.TutorialCompleted)
                StartManualCalibration();
            else if (mode == Mode.Play && !menu.Open && comparisonBase==null && !awaitingAnchor &&
                (OVRInput.GetDown(OVRInput.RawButton.LThumbstick)))
            {
                edgePreview.Cycle(chosenFit!=null || music.ExploredScale!=null || music.IsTutorial);
                Notify(edgePreview.Caption);
            }
            else if (!menu.Open && mode == Mode.Play && music.IsOdeLesson && yDown)
                music.HearCurrentBar();
            else if ((!menu.Open || menu.AtCompletion) && mode == Mode.Play && music.TutorialCompleted && yDown)
            {
                if(menu.AtCompletion)menu.Select(0);
                else music.RepeatExercise();
            }
            else if (rig.SecondaryDown)
                Back();
            else if ((rig.PrimaryDown || (tappedConductor && !menu.Open))) Primary();
            else if (triggerDown)
            {
                if(menu.PickingTonic && menuRow<0 && rayValid)menu.SelectTonic(overlay.Hit(ray,out _));
                else if (menu.Open) menu.Select(menuRow);
                else if (pressedKey >= 0) music.Audition(pressedKey);
            }
        }
        if (mode == Mode.Play)
        {
            if(!inspectingRaisedFit || superimposed)register?.Update(rig, overlay);
            overlay.Highlight(music, geometric?.Selected?.Note ?? -1);
        }
        bool showDetector=mode==Mode.Play && !menu.Open && !middle.Active && chosenFit==null && comparisonBase==null && music.ExploredScale==null && !music.IsTutorial;
        edgePreview.Tick(now,keyboard?.Frame,showDetector);
        if (adjustingSavedPose || ((middle.Active || comparisonBase!=null) && CanAdjustFit)) overlay.SetFitterVisible(true);
        if(middle.Active && CanAdjustFit)middle.Draw(keyboard.Frame,overlay);
        if(comparisonBase!=null && CanAdjustFit)fitGuide.Show(corners,rig.Head,option!=0);

        RefreshText();
    }

    internal static void PlaceBesideKeyboard(Transform panel, Vector3[] corners)
    {
        var across = (corners[1] - corners[0]).normalized;
        var depth = corners[2] - corners[1];
        var up = Vector3.Cross(depth,across).normalized;
        var back = Vector3.Cross(across,up);
        var rotation = Quaternion.AngleAxis(43f,up) * Quaternion.LookRotation(back,up);
        // Dock the near edge just beyond the treble end. The rest of the panel
        // extends outwards and angles towards the bench on every keyboard width.
        float skew = Mathf.Max(0,Vector3.Dot(depth,across));
        var nearEdge = corners[1] + across*(.05f+skew) + back*(Vector3.Dot(depth,back)*.55f) + up*.19f;
        const float scale = .84f;
        panel.localScale = Vector3.one * scale;
        panel.SetPositionAndRotation(nearEdge + rotation*Vector3.right*(.265f*scale),rotation);
    }

    private void StartPlaying(PianoSegmenter.Result result)
    {
        activeMap = result;
        music.AcousticLow = result.Keys[0].Midi;
        music.AcousticHigh = result.Keys[result.Keys.Length - 1].Midi;
        overlay.SetMap(result, corners);
        SetPanelMode(Mode.Play);
        menuInput.Reset();
        exercise = -1;
        message = "";
    }

    private void Primary()
    {
        if (mode == Mode.PinCorners) { if (menu.Open) menu.Close(); else menu.ShowConnection(); }
        else if (mode == Mode.Play)
        {
            if (menu.AtCompletion) menu.Show();
            else if (menu.Open && music.TutorialCompleted) OnTutorialFinished();
            else if (menu.Open) menu.Close();
            else OpenTutorialMenu();
        }
    }

    private void OnTutorialFinished() => menu.ShowCompletion(music.ExerciseName);
    private void EndTutorial() { music.StopExercise(); exercise=-1; }

    private void OpenTutorialMenu()
    {
        menu.Show(music.IsPracticing || music.TutorialCompleted || music.ExploredScale != null);
    }

    private void MenuChanged()
    {
        menuInput.ScreenChanged();
        geometric?.ClearSelections();
        music.SetMenuOpen(menu.Open);
    }

    private void StartTutorial(int index, int passage)
    {
        exercise = index;
        music.StartExercise(index,passage);
        menu.Close();
        if(index!=PianoPractice.PaperFlight) Notify("Pause: raise your open left hand for a moment");
        if (index == PianoPractice.TwoHandOde && (activeMap.Keys[0].Midi > 48 || activeMap.Keys[activeMap.Keys.Length-1].Midi < 67))
            Notify("This arrangement uses C3–G4. Map that range to see every cue.");
        if (index == PianoPractice.AMajorScale && (activeMap.Keys[0].Midi > 57 || activeMap.Keys[activeMap.Keys.Length-1].Midi < 69))
            Notify("A major uses A3–A4. Map that range to see every cue.");
    }

    private void ExploreScale(PianoScale scale, int chord)
    {
        exercise = -1;
        music.ExploreScale(scale,chord);
        menu.Close();
        message = "";
    }

    private void Back()
    {
        message = "";
        if (menu.Open) { if (mode == Mode.PinCorners) menu.Close(); else menu.Back(); return; }
        if (mode == Mode.Play && (music.IsTutorial || music.TutorialCompleted || music.ExploredScale != null))
        {
            music.StopExercise();
            exercise = -1;
            return;
        }
        if(CanAdjustFit && keyboard!=null && !middle.Active && comparisonBase==null){BeginPoseTouchUp();return;}
        if (mode == Mode.Play) BeginPinning();
    }

    private void Notify(string text) { message = text; messageUntil = Time.unscaledTime + 5.5f; }

    private void Recentered()
    {
        if(restorePending || restoring)return;
        // The locked map refers to the previous tracking origin.
        if (geometric != null && keyboard != null) RelocateKeyboard();
        else BeginPinning();
    }

    private void ShowStartupChoice()
    {
        fitGuide.Present(rig.Head,rig.Head.TransformPoint(new Vector3(0,.09f,.70f)));
        fitGuide.Say("Set up your keyboard","A   Load saved measurement\nB   Re-pin the four corners");
    }

    private void RefreshText()
    {
        if(offerSavedPlacement) { ShowStartupChoice(); return; }
        if(awaitingAnchor && rig.Head!=null)
        {
            fitGuide.Seat(null);
            fitGuide.Present(rig.Head,rig.Head.TransformPoint(new Vector3(0,.035f,.73f)));
            fitGuide.Say("Finding your keyboard",Time.realtimeSinceStartupAsDouble < resumeCameraAt+8 ?
                "Look around the piano so Quest can recognize the room" : "Still looking · hold right stick to pin corners");
            return;
        }
        if(adjustingSavedPose && rig.Head!=null)
        {
            fitGuide.Present(rig.Head,(corners[2]+corners[3])*.5f);
            fitGuide.Say(reviewingNewPlacement ? "Align the keys · A save · B re-pin" : "Align the keys · A save · B cancel",
                AlignmentControls[(int)alignment.Selected] + (alignment.Demonstrating ? "\nPreview · move either stick to adjust" : alignment.Selected == PianoAlignment.Tool.None ? "\nThen move either stick to adjust" : "\nEither stick adjusts · press the trigger to replay"));
            return;
        }
        if(confirmRecovered && rig.Head!=null)
        {
            fitGuide.Seat(null);
            fitGuide.Present(rig.Head,rig.Head.TransformPoint(new Vector3(0,.035f,.73f)));
            if (chosenFit==null) { fitGuide.Say("Keyboard placement",savingFit ? "Saving room anchor…" : "A retry save · B pin again"); return; }
            fitGuide.Say("Recovered keyboard",savingFit?"Saving room anchor…":"A fits · B move fit · Y pin corners");
            return;
        }
        if (menu.Open)
        {
            menu.UpdateJamHelp(rig.ControllerTracked);
            string back = menu.AtCompletion ? "Free play" : !menu.AtLibrary ? menu.BackDestination :
                music.TutorialCompleted ? "Completion" : music.IsPracticing || music.ExploredScale != null ? "Resume" : "Back";
            string menuHelp=menu.PickingTonic ? "Play any key or point and trigger · B back" : "Tap a number   ·   B  "+back;

            if(rig.Head!=null)
            {
                fitGuide.Present(rig.Head,mode == Mode.PinCorners ? rig.Head.TransformPoint(new Vector3(0,.035f,.73f)) : (corners[2]+corners[3])*.5f);
                fitGuide.Say(menu.Heading,menu.Connecting ? music.ConnectionHelp : menuHelp);
            }
            return;
        }
        if (mode == Mode.PinCorners)
        {
            fitGuide.Seat(null);
            fitGuide.Present(rig.Head, rig.Head.TransformPoint(new Vector3(0,.12f,.70f)));
            if (pins.Rectangle != null)
                fitGuide.Say($"{pins.Width*100:F1} × {pins.Depth*100:F1} cm · {pins.KeyCount} keys",
                    rig.ControllerTracked ? "Right stick ← → key count · B undo\nTrigger to preview the overlay" : "Bring the right controller into view");
            else
                fitGuide.Say(PinTitles[pins.Count], !rig.ControllerTracked ? "Bring the right controller into view" :
                    pins.Error ?? (Time.unscaledTime < messageUntil && message.Length > 0 ? message :
                    "Place the gold tip on the white-key corner\nTrigger to pin · B undo · A connection"));
            return;
        }

        string a, b, c, d;
        a = music.IsPracticing ? music.ExerciseName :
            music.LastPlayedNote >= 0 ? PianoPractice.NoteName(music.LastPlayedNote) : "Free play";
        int heldForRefinement = menuInput.HeldSelection(DateTime.UtcNow);
        b = awaitingAnchor ? "Locating your keyboard" : heldForRefinement >= 0
            ? $"Release {PianoPractice.NoteName(heldForRefinement)} to refine it"
            : geometric?.SelectionStatus(Time.realtimeSinceStartupAsDouble) ?? geometric?.PlayerPrompt ?? "";
        c = exercise >= 0 ? music.Status : music.HasMidiInput ? "" : music.MidiStatus;
        d = "A Menu · B Move fit";
        if (mode == Mode.Play && music.ExploredScale != null)
        {
            var scale = music.ExploredScale;
            int chord = music.ExploredChord;
            a = scale.IsJam ? scale.JamCaption : scale.Name;
            b = chord >= 0 ? scale.ChordName(chord) : "All scale keys";
            c = chord >= 0 ? scale.ChordNotes(chord) : scale.Notes;
            d = chord >= 0 ? "Gold root · Hold another scale note 1s and lift to change chord" :
                "Gold tonic · Blue scale notes · Play in any octave";
            int next = scale.DegreeOf(menuInput.HeldSelection(DateTime.UtcNow));
            if (scale.IsJam)
            {
                b = stageActive ? "Yellow tonic · blue scale · plum outside" : scale.JamChord(chord);
                c = PianoTutorialMenu.ModeShortcut(rig.ControllerTracked);
                d = PianoTutorialMenu.ScaleShortcut(rig.ControllerTracked);
            }
            if (scale.IsNeoSoulTrack)
            {
                b = scale.JamChord(chord) + " · select with low bass note";
                c = "Ebmaj7   D7#9   Gm9   Gm9";
            }
            else if (!scale.IsJam && chord >= 0 && next >= 0) d = "Release to show " + scale.ChordName(next);
        }
        else if (mode == Mode.Play && music.IsTutorial)
        {
            a = music.ExerciseName + "  ·  " + music.TutorialStage;
            b = music.Sections==null && music.TempoPercent!=music.StartingTempo ? $"{music.TempoPercent}% · {music.Status}" : music.Status;
            c = music.IsOdeLesson && music.StepIndex == 0
                ? "Play when the bar lands and its key is brightest. " + music.TutorialHint
                : music.TutorialHint;
            d = music.Sections!=null ? "1 first · Same number together · A Menu · B Free play" : music.IsTwoHandLesson ? "Violet  Left     Blue  Right     Y  Hear bar     A  Menu     B  Free play"
                : music.IsChordLesson ? "Violet  Left     Blue  Right     Trigger  Toggle key     A  Menu     B  Free play"
                                 : "Trigger  Play pointed key       A  Menu       B  Free play";
        }
        else if (mode == Mode.Play && music.TutorialCompleted)
        {
            a = music.ExerciseName + " complete";
            b = music.CompletionSummary;
            c = music.CompletionHint;
            d = "1  Replay   ·   2  Menu";
        }
        if(inspectingRaisedFit && !menu.Open && geometric!=null)
        {
            a=superimposed ? "Keyboard fit on piano" : "Raised keyboard fit";
            b=geometric.PlayerPrompt ?? "";
            c="";
            d=superimposed ? "Left grip   Lift fit above piano" : "Left grip   Superimpose on piano";
        }
        if (message.Length > 0 && Time.unscaledTime < messageUntil) c = message;
        if (CanAdjustFit && comparisonBase!=null)
        {
            a=fitResponse;
            b=fitGuide.Direction;
            c=option==0 ? "The ring marks the edge to compare." : "Point and select a tile, or play its piano key.";
            d="A or E4  Finish     B or D4  Try another";
        }
        if(middle.Active && CanAdjustFit)
        { a=middle.Title; b=middle.Cue; c="Tap an arrow to move the cross"; d="Next or A   Confirm corner"; }
        if(rig.Head!=null)
        {
            if(middle.Active && CanAdjustFit)
            {
                fitGuide.PointAt(rig.Head,middle.RenderedCorner(overlay),middle.Title,middle.Cue+"\nB: Back   ·   Right stick: Rotate");
                return;
            }
            if(comparisonBase==null || !CanAdjustFit)
                fitGuide.Present(rig.Head,mode==Mode.Play && !awaitingAnchor ? (corners[2]+corners[3])*.5f : rig.Head.TransformPoint(new Vector3(0,.035f,.73f)));
            if(music.AcousticMode && !music.HasMidiInput)
                fitGuide.Say("Acoustic piano",music.MidiStatus);
            else if(music.GesturePaused)
                fitGuide.Say("Paused · play freely","Lower, then raise your open left hand to resume");
            else if(pauseHold>.15f && music.IsTutorial)
                fitGuide.Say("Hold your left hand up","Pausing…");
            else if(Time.unscaledTime<showControlHelpUntil)
                fitGuide.Say("Controls",CanAdjustFit ? "Hold right stick · pin corners" : d);
            else if(comparisonBase!=null && CanAdjustFit)
                fitGuide.Say(option!=0 ? FitNames[option] : fitResponse,fitGuide.Direction);
            else if(Time.unscaledTime<messageUntil && message.Length>0)fitGuide.Say(a,message);
            else if(music.IsAuroraLesson)
                fitGuide.Say(music.TutorialStage,music.Status);
            else if(music.IsPracticing && music.Phrase!=null)
                fitGuide.ShowPhrase(music.Phrase,music.Status);
            else if(music.IsOdeLesson || (music.IsPracticing && music.Sections!=null))
                fitGuide.ShowPlayAlong(music);
            else if(music.ExploredScale?.IsJam==true && music.PlayedJamChord() is string chordName)
                fitGuide.Say(a,chordName);
            else if(music.IsPracticing || music.ExploredScale!=null)
                fitGuide.Say(a,Time.unscaledTime%10<5 || string.IsNullOrEmpty(c)?b:c);
            else fitGuide.Say(a,chosenFit!=null && CanAdjustFit ? "A Menu · B Move fit · Y Corners" : !string.IsNullOrEmpty(b)?b:middle.Pass>1?"A Menu · Y Refine":"A Menu · B Move fit");
        }
    }

    internal static void Put(TextMesh label, string value, float availableWidth = .485f)
    {
        if (label.text == value) return;
        label.text = value ?? "";
        // Preserve the line height and fit long device or camera messages to the card.
        var t = label.transform;
        var scale = t.localScale;
        float width = label.GetComponent<Renderer>().localBounds.size.x;
        scale.x = width > 0 ? Mathf.Min(scale.y, availableWidth / width) : scale.y;
        t.localScale = scale;
    }

    private void OnApplicationPause(bool paused)
    {
        isPaused = paused;
        if (rig == null) return;
        edgePreview?.Suspend(paused);
        if(restorePending || restoring)return;
        if (paused) ResetPianoInput();
        if (mode == Mode.PinCorners)
        {
            if (paused) { pins.Reset(); pinMarkers.Hide(); }
        }
        else if (paused && mode == Mode.Play)
        {
            geometric?.Suspend(rig);
        }
        else if (mode == Mode.Play && geometric != null)
        {
            RelocateKeyboard();
        }
    }

    private void OnEnable() { if (!isPaused) edgePreview?.Suspend(false); }

    private OVRPassthroughLayer stagePassthrough;
    private bool stageActive, previousHidden;

    private void LateUpdate()
    {
        bool active=overlay!=null && (overlay.ImmersiveRequested || music.Tonnetz!=null || music.Flight!=null) && mode==Mode.Play && !isPaused &&
            (music.IsTutorial || music.ExploredScale!=null) && !music.MenuOpen && !awaitingAnchor && !confirmRecovered &&
            !restoring && overlay.HasTrackedSurface && (!inspectingRaisedFit || superimposed);
        if(active && !stageActive) overlay.UseShadowAnchor(keyboard?.RoomId);
        overlay?.SampleFingerHover(active || (mode==Mode.Play && !isPaused && !music.MenuOpen && !restoring && !awaitingAnchor && !middle.Active),rig);
        overlay?.SetImmersion(active,music);
        bool flightVisible=active && music.IsTutorial && music.Flight!=null;
        bool hideOriginal=active && !flightVisible && !overlay.MainKeysVisible;
        fitGuide?.SetStageHidden(hideOriginal || ChartActive || flightVisible);
        if(rig)rig.DrawStageHands(active,ink,overlay?.DrawForwardKeyboard(active && !flightVisible,rig.Head,rig,music),!hideOriginal);
        overlay?.DrawFlight(music,flightVisible,rig ? rig.Head : null);
        SetStagePassthrough(active);
    }

    private void SetStagePassthrough(bool active)
    {
        if(stageActive==active)return;
        stageActive=active;
        if(!stagePassthrough)stagePassthrough=FindFirstObjectByType<OVRPassthroughLayer>();
        if(!stagePassthrough)return;
        if(active)previousHidden=stagePassthrough.hidden;
        stagePassthrough.hidden=active || previousHidden;
    }

    private void OnDisable()
    {
        pinMarkers?.Hide();
        chartPinchReady=false;
        fitGuide?.SetStageHidden(false);
        if(rig)rig.DrawStageHands(false,ink);
        SetStagePassthrough(false);
        overlay?.DrawFlight(music,false,null);
        overlay?.DrawForwardKeyboard(false,null);
        overlay?.SetImmersion(false,music);
        edgePreview?.Suspend(true);
    }

    private void OnDestroy()
    {
        edgePreview?.Dispose();
        teed?.Dispose();
        CloseGeometry();
        fitGuide?.Dispose();
        if (display != null) display.RecenteredPose -= Recentered;
        if (rig != null) rig.SetPlayedKeyCapture(false);
        if (music != null)
        {
            music.MidiNotePressed -= OnMidiNote;
            music.MidiKeyChanged -= OnMidiChanged;
            music.MidiInputReset -= ResetPianoInput;
            music.ReadFingerHints = null;
            music.TutorialFinished -= OnTutorialFinished;
        }
        overlay?.Clear();
        if (ink != null) Destroy(ink);
    }
}
