using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

// The worker owns registration history. Each camera exposure and its pose are
// frozen together on the main thread before the worker sees them.
public sealed class PianoMarkerlessScan : IDisposable
{
    private readonly PianoKeyboardAnchor keyboard;
    internal PianoCenterCalibration CenterCalibration;
    private PianoGeometricRegistration registration;
    private PianoLiveBlackTips blackTips;
    private readonly PianoTeedSampler teedSampler;
    private readonly PianoKeyMasks keyMasks,rawMasks;
    private readonly PianoSegmenter.Result displayedMap;
    private readonly int whiteCount;
    private Task<Observation> pending;
    private PianoGeometricRegistration tutorialPose;
    private int pendingRun;
    private Color32[] cameraBuffer;
    private byte[] previewIds;
    private bool requestMaskImage;
    internal Action<PianoCameraView,byte[],int,double> MaskImageReady { get; set; }
    private bool streaming, disabled, verified;
    private double nextFrame, pendingFrameTime;
    private double showAdjustmentUntil, showBlackAdjustmentUntil;
    private DateTime pendingExposure;
    // Only the main thread manages requests. The worker receives one immutable target per exposure.
    internal sealed class Target
    {
        internal readonly int Note, Key, WhiteSlot;
        internal readonly bool Black;
        internal Target(int note, int key, int whiteSlot, bool black)
        { Note = note; Key = key; WhiteSlot = whiteSlot; Black = black; }
    }
    private readonly Queue<int> selections = new Queue<int>();
    internal Target Selected { get; private set; }
    private Target pendingTarget;
    private bool targetEdited;
    private double focusEnds, focusStarted, selectionMessageUntil;
    private string selectionMessage;
    internal string TeedStatus {get;private set;}="";
    public string Status { get; private set; } = "Watching the white-key gaps and front edge";

    internal string PlayerPrompt { get; private set; }

    internal string SelectionStatus(double now) =>
        !disabled && (Selected != null || now < selectionMessageUntil) ? selectionMessage : null;

    internal void RequestRefinement(int note, double now)
    {
        if (disabled || Selected?.Note == note || selections.Contains(note)) return;
        selections.Enqueue(note);
        if (Selected == null) StartNextSelection(now);
        else selectionMessage = $"Queued {PianoPractice.NoteName(note)} · checking {PianoPractice.NoteName(Selected.Note)}";
    }

    private void StartNextSelection(double now)
    {
        Selected = null;
        while (selections.Count > 0)
        {
            int note = selections.Dequeue();
            int slot = 0;
            for (int i = 0; i < displayedMap.Keys.Length; i++)
            {
                var key = displayedMap.Keys[i];
                if (key.Midi == note)
                {
                    Selected = new Target(note, i, slot, key.IsBlack);
                    targetEdited = false;
                    focusStarted = now;
                    focusEnds = now + 12;
                    nextFrame = now;
                    selectionMessage = $"Look at {PianoPractice.NoteName(note)} · lift your hand clear";
                    return;
                }
                if (!key.IsBlack) slot++;
            }
            selectionMessage = $"{PianoPractice.NoteName(note)} is outside the fitted keyboard";
            selectionMessageUntil = now + 4;
        }
    }

    internal void ClearSelections()
    {
        selections.Clear();
        Selected = null;
        selectionMessage = null;
        selectionMessageUntil = 0;
    }

    internal void AdvanceSelection(double now)
    {
        if (Selected == null) return;
        if (displayedMap.Keys[Selected.Key].Midi != Selected.Note)
        {
            // A confirmed octave change invalidates the index resolved at selection time.
            selections.Enqueue(Selected.Note);
            StartNextSelection(now);
        }
        else if (now >= focusEnds)
        {
            string name = PianoPractice.NoteName(Selected.Note);
            selectionMessage = targetEdited ? $"Refined {name}" : $"{name} · no correction confirmed";
            selectionMessageUntil = now + 4;
            StartNextSelection(now);
        }
    }

    internal struct Observation
    {
        public Vector3[] Corners;
        public PianoSegmenter.Result Map;
        public string Status;
        public float GapError, LipError, HeightChange;
        public int GapCount, LipCount, PairedSeams, TeedSeen, TeedConfirmed, Verifications, VisibleTips;
        public PianoCameraView Exposure;
        public bool HasMaskImage;
        public int MaskCount, BlackTipEdits, BlackSideEdits;
        public int[] EditedNotes;
        public string SpanGuidance;
        public bool SpanChanged, EndsChecked, BlackSurfaceChanged, HasTeed, Verified, InViewOnly, WhiteChanged, RearChanged, RearNeedsView;
    }

    public PianoMarkerlessScan(PianoKeyboardAnchor keyboard, PianoSegmenter.Result map)
        : this(keyboard,map,null) {}

    internal PianoMarkerlessScan(PianoKeyboardAnchor keyboard,PianoSegmenter.Result map,PianoTeedModel teed,byte[] maskWeights=null,byte[] rawWeights=null)
    {
        if(teed!=null)teedSampler=new PianoTeedSampler(teed);
        if(maskWeights!=null)keyMasks=new PianoKeyMasks(maskWeights,map);
        if(rawWeights!=null)rawMasks=new PianoKeyMasks(rawWeights,map);
        this.keyboard = keyboard;
        displayedMap = map;
        whiteCount = keyboard.Whites;
        ResetEvidence();
    }

    private void ResetEvidence()
    {
        var previous = registration;
        registration = new PianoGeometricRegistration(keyboard.Seed, displayedMap, keyboard.Display);
        if (previous != null) registration.CopyProtectionFrom(previous);
        blackTips = new PianoLiveBlackTips(displayedMap);
        registration.ProtectsEnds=blackTips.ProtectsEnds;
        keyMasks?.UseSpan(displayedMap);
        verified = false;
        showAdjustmentUntil = showBlackAdjustmentUntil = 0;
        Status = "Watching the white-key gaps and front edge";
    }

    // White slot i identifies its front edge and the seam to its lower neighbour.
    private bool[] Exclusions(PianoPractice music, double[] lastMidiChange, double now)
    {
        bool[] excluded = null;
        int white = 0;
        foreach (var key in displayedMap.Keys)
        {
            if (music.IsHeld(key.Midi) || now - lastMidiChange[key.Midi] < .60)
            {
                if (excluded == null) excluded = new bool[whiteCount + 1];
                for (int slot = Math.Max(0, white - 1); slot <= Math.Min(whiteCount, white + 1); slot++)
                    excluded[slot] = true;
            }
            if (!key.IsBlack) white++;
        }
        return excluded;
    }

    private Observation Measure(PianoCameraFrame frame, Vector3[] board, bool[] excluded)
        => MeasureTarget(frame,board,excluded,null);

    internal Observation MeasureTarget(PianoCameraFrame frame, Vector3[] board, bool[] excluded, Target target)
    {
        if(requestMaskImage)
        {
            previewIds??=new byte[PianoKeyMasks.PreviewWidth*PianoKeyMasks.PreviewHeight];
            rawMasks?.Measure(frame,board,previewIds,true);
            return new Observation {Exposure=frame.View,HasMaskImage=true,MaskCount=rawMasks?.Seen??0};
        }
        if(CenterCalibration!=null)
        {
            var placed=CenterCalibration.Refine(frame,board,whiteCount,out string status,out string prompt);
            return new Observation{Corners=placed,SpanGuidance=prompt,Status=status,Exposure=frame.View};
        }
        var heat=teedSampler?.Measure(frame,target != null || blackTips.NeedsSideCheck);
        bool masksReady=heat!=null && keyMasks!=null &&
            keyMasks.Measure(frame,board);
        registration.ExposureMasks=masksReady?keyMasks:null;
        bool accepted = registration.Observe(frame, out var corners, excluded, heat, target != null);
        var result = new Observation {
            Corners = accepted ? corners : null, Status = registration.Status, HeightChange=registration.HeightChange,
            Verified = registration.Verified, InViewOnly = registration.InViewOnly,
            Verifications = registration.VerificationCount,
            Exposure=frame.View, HasMaskImage=requestMaskImage,
            MaskCount=masksReady?keyMasks.Seen:0, HasTeed=heat!=null, TeedSeen=registration.TeedSeen, TeedConfirmed=registration.TeedConfirmed,
            PairedSeams = registration.PairedSeamCount, GapCount = registration.WhiteGapCount, LipCount = registration.WhiteLipCount,
            GapError = registration.WhiteGapResidualPixels, LipError = registration.WhiteLipResidualPixels
        };
        bool moved = false;
        if (result.Corners != null)
            for (int i = 0; i < 4; i++)
                moved |= (result.Corners[i] - board[i]).sqrMagnitude > .00025f * .00025f;
        var measuredBoard = result.Corners ?? board;
        if (!moved && target?.Black != true && registration.LocalWhiteEdges.Length > 0)
            result.WhiteChanged = blackTips.ApplyWhiteEdges(measuredBoard, registration.LocalWhiteEdges, out result.Map,
                target?.WhiteSlot ?? -1);
        bool stableFront = !moved && result.GapCount >= 5 && result.LipCount >= 5 &&
            result.GapError <= 3f && result.LipError <= 3f;
        if (moved)
        {
            blackTips.ResetRegistration();
            blackTips.ResetRearViews();
        }
        else if (target?.Black != false)
        {
            // White-only edits preserve black geometry. Merge all accepted changes on the same map.
            var support=registration.BlackSlotSupported;
            if (blackTips.Observe(frame,measuredBoard,out var tips,excluded,heat,
                    masksReady?keyMasks:null,support,target?.Key ?? -1))
                result.Map=tips;
            result.VisibleTips=blackTips.LastVisibleTips;
            if (heat!=null && masksReady &&
                blackTips.ObserveSides(frame,measuredBoard,excluded,heat,keyMasks,out var sides,support,target?.Key ?? -1))
            {
                result.Map=sides;
                result.BlackSurfaceChanged=true;
            }
            result.BlackTipEdits=blackTips.LastTipNotes.Count;
            result.BlackSideEdits=result.BlackSurfaceChanged?blackTips.LastSideNotes.Count:0;
            if(result.BlackTipEdits+result.BlackSideEdits>0)
            {
                var notes=new System.Collections.Generic.SortedSet<int>(blackTips.LastTipNotes);
                if(result.BlackSurfaceChanged)notes.UnionWith(blackTips.LastSideNotes);
                result.EditedNotes=new int[notes.Count];notes.CopyTo(result.EditedNotes);
            }
        }
        if (!moved && target == null && result.GapCount >= 3 && result.LipCount >= 3 &&
            blackTips.ObserveSpan(frame,measuredBoard,excluded,out var spanMap))
        {
            result.Map=spanMap;
            result.SpanChanged=true;
            keyMasks?.UseSpan(spanMap);
        }
        result.EndsChecked=blackTips.EndsChecked;
        result.SpanGuidance=blackTips.SpanGuidance;
        if (stableFront && target == null)
        {
            // The rear stage edits the same current map, including any accepted front/black repairs.
            result.RearChanged = blackTips.ObserveRear(frame, measuredBoard, excluded, out var rearMap);
            if (result.RearChanged) result.Map = rearMap;
            result.RearNeedsView = blackTips.RearNeedsOtherView;
        }
        if (result.Map != null)
        {
            registration.UpdateModel(result.Map);
            result.Verified = registration.Verified;
            result.InViewOnly = registration.InViewOnly;
        }
        if (result.RearNeedsView || !result.EndsChecked) result.Verified = false;
        return result;
    }

    private PianoSegmenter.Result Publish(Observation result, double now)
    {
        PlayerPrompt = result.SpanGuidance;
        if(CenterCalibration!=null)
        {
            if(result.Corners!=null)keyboard.SetDisplay(result.Corners);
            Status=result.Status;
            return null;
        }
        if(result.HasMaskImage) MaskImageReady?.Invoke(result.Exposure,previewIds,result.MaskCount,now);
        float shiftMm = 0;
        if (result.Corners != null)
        {
            for (int i = 0; i < 4; i++)
                shiftMm = Mathf.Max(shiftMm, 1000f * Vector3.Distance(result.Corners[i], keyboard.Display[i]));
            if (shiftMm > .01f) keyboard.SetDisplay(result.Corners);
        }
        if(result.HasTeed)TeedStatus=result.MaskCount>0 ? $"{result.MaskCount} note masks" : "Reading key edges";
        verified = result.Verified;
        if (result.HeightChange!=0)
        {
            Status=$"{(result.HeightChange<0?"Lowered":"Raised")} keyboard by {Mathf.Abs(result.HeightChange)*1000:F0} mm";
            showAdjustmentUntil=now+3;
        }
        else if(result.EditedNotes?.Length>0)
        {
            int shown=Math.Min(3,result.EditedNotes.Length);
            var labels=new string[shown];
            for(int i=0;i<shown;i++)labels[i]=PianoPractice.NoteName(result.EditedNotes[i]);
            Status="Refined "+string.Join(", ",labels);
            if(result.EditedNotes.Length>shown)Status+=$" + {result.EditedNotes.Length-shown} more";
            showBlackAdjustmentUntil=showAdjustmentUntil=now+4;
        }
        else if (result.Map!=null && now>=showBlackAdjustmentUntil)
        {
            Status=result.SpanChanged ? "Adjusted key spacing from multiple views" : result.RearChanged ? "Adjusted the white-key backs · checked from another angle" :
                "Adjusted the visible white-key edges";
            showAdjustmentUntil=now+1.5;
        }
        else if (now >= showAdjustmentUntil)
            Status = verified ? "Watching the aligned key fronts" : result.SpanGuidance ?? "Refining visible keys as you play";
        return result.Map;
    }

    public PianoSegmenter.Result Step(QuestPianoRig rig, bool suspended, PianoPractice music, double[] lastMidiChange,bool showMasks=false, PianoSegmenter.Result tutorialMap=null)
    {
        double now = Time.realtimeSinceStartupAsDouble;
        if (suspended) { Suspend(rig); return null; }
        if (disabled) return null;
        int run = tutorialMap == null ? -1 : music.RunId;
        PianoSegmenter.Result map = null;
        // Resolve register changes before considering any in-flight work on the old index.
        if (Selected != null && displayedMap.Keys[Selected.Key].Midi != Selected.Note) AdvanceSelection(now);
        if (pending != null && pending.IsCompleted)
        {
            try
            {
                var result = pending.GetAwaiter().GetResult();
                bool superseded = pendingTarget != Selected;
                bool touchedAgain = pendingTarget != null && lastMidiChange[pendingTarget.Note] >= pendingFrameTime;
                bool stale=(DateTime.UtcNow - pendingExposure).TotalSeconds > 1.5;
                if (run != pendingRun || (run >= 0 && (DateTime.UtcNow - pendingExposure).TotalSeconds > 1.5))
                    tutorialPose = null;
                else if (run >= 0)
                {
                    if (result.Corners != null) keyboard.SetDisplay(result.Corners);
                    Status = result.Status;
                }
                else if(result.HasMaskImage)
                {
                    if(showMasks)MaskImageReady?.Invoke(result.Exposure,previewIds,result.MaskCount,now);
                }
                else if (stale || superseded || touchedAgain) ResetEvidence();
                else
                {
                    map = Publish(result, now);
                    if (Selected != null && map != null)
                    {
                        targetEdited = true;
                        selectionMessage = $"Refined {PianoPractice.NoteName(Selected.Note)} · rechecking";
                        focusEnds = Math.Min(focusStarted + 12, now + 3);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError("Jam Piano geometry camera: " + e);
                Status = "Camera refinement unavailable";
                PlayerPrompt = null;
                disabled = true;
                Suspend(rig);
            }
            pending = null;
            if (disabled) return null;
        }
        if (pending == null) AdvanceSelection(now);

        Transform reference = keyboard.Frame;
        Vector3 position = reference.InverseTransformPoint(rig.Head.position);
        Vector3 forward = reference.InverseTransformDirection(rig.Head.forward);
        var board = keyboard.Display;
        bool facing = false;
        for (int i = 0; i <= 4; i++)
        {
            Vector3 point = Vector3.Lerp(board[0], board[1], .25f * i) + (board[3] - board[0]) * .5f;
            if (Vector3.Dot(forward, (point - position).normalized) > .80f) { facing = true; break; }
        }
        if (!facing)
        {
            Suspend(rig);
            Status = "Keyboard out of view";
            PlayerPrompt = null;
            showAdjustmentUntil = showBlackAdjustmentUntil = 0;
            return map;
        }
        if (!streaming)
        {
            streaming = true;
            rig.SetScanning(true, false);
        }
        if (pending != null || now < nextFrame) return map;
        if (!rig.TryReadFrame(false, out var frame, out string reason, reference, cameraBuffer))
        {
            if (reason != null && reason.StartsWith("Allow", StringComparison.Ordinal)) PlayerPrompt = Status = "Allow headset camera access to refine the keys.";
            return map;
        }
        cameraBuffer = frame.Pixels;
        double age = (DateTime.UtcNow - frame.Timestamp).TotalSeconds;
        if (age > .45 || age < -.10) return map;
        nextFrame = now + (showMasks ? .10 : .30);
        pendingExposure = frame.Timestamp;
        requestMaskImage=showMasks;
        pendingFrameTime = now - Math.Max(0,age);
        var excluded = Exclusions(music, lastMidiChange, pendingFrameTime);
        var target = showMasks ? null : Selected;
        if (target != null)
        {
            int slot = target.WhiteSlot;
            // Allow the key and both shared boundaries to return to rest before learning their shape.
            if (excluded != null && (excluded[slot] || excluded[target.Black ? slot-1 : slot+1])) return map;
        }
        pendingTarget = target;
        if (pendingRun != run) tutorialPose = null;
        pendingRun = run;
        if (tutorialMap != null)
        {
            tutorialPose ??= new PianoGeometricRegistration(keyboard.Display, tutorialMap);
            var tracker = tutorialPose;
            pending = Task.Run(() =>
            {
                bool accepted = tracker.Observe(frame, out var pose, excluded);
                return new Observation { Corners = accepted ? pose : null, Status = tracker.Status };
            });
        }
        else
        {
            pending=Task.Run(()=>MeasureTarget(frame,board,excluded,target));
        }
        return map;
    }

    public void Suspend(QuestPianoRig rig)
    {
        if (!streaming) return;
        streaming = false;
        rig.SetScanning(false);
    }

    public void Dispose()
    {
        // A superseded worker stays isolated from the next scanner and its image buffer.
        if (pending != null) _ = pending.ContinueWith(t => { _ = t.Exception; keyMasks?.Dispose(); rawMasks?.Dispose(); }, TaskScheduler.Default);
        else {keyMasks?.Dispose();rawMasks?.Dispose();}
    }
}
