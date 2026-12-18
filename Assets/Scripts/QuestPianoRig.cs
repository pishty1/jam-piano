using System;
using Meta.XR;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
public sealed class QuestPianoRig : MonoBehaviour
{
    [SerializeField] private OVRCameraRig cameraRig;
    [SerializeField] private PassthroughCameraAccess cameraAccess;

    [SerializeField] private PassthroughCameraAccess rightCameraAccess;
    [SerializeField] private OVRHand[] hands;
    [SerializeField] private OVRSkeleton[] skeletons;
    private static readonly OVRSkeleton.BoneId[] Fingertips = {
        OVRSkeleton.BoneId.XRHand_ThumbTip, OVRSkeleton.BoneId.XRHand_IndexTip,
        OVRSkeleton.BoneId.XRHand_MiddleTip, OVRSkeleton.BoneId.XRHand_RingTip,
        OVRSkeleton.BoneId.XRHand_LittleTip
    };
    private bool scanning, stereoScan = true, initialized, paused;

    private sealed class EyeReadback
    {
        public bool Pending, NeedsSync;
        public DateTime Timestamp;
        public PianoCameraFrame Ready;
        public int Generation;

        public void Discard()
        {
            Generation++;
            Pending = false;
            Timestamp = default;
            Ready = null;
        }
    }
    private readonly EyeReadback leftReadback = new EyeReadback();
    private readonly EyeReadback rightReadback = new EyeReadback();
    private readonly EyeReadback playedReadback = new EyeReadback();
    private bool playedRequested;
    private PianoPlayedKeyCalibration playedTarget;
    private float nextPlayedFrame;
    private readonly EyeReadback edgeReadback = new EyeReadback();
    private bool edgeRequested;
    private float nextPairTime;

    public bool HasRightCamera => rightCameraAccess != null && rightCameraAccess.IsPlaying;
    public Vector3 CaptureOrigin { get; private set; }
    public Transform Head => cameraRig.centerEyeAnchor;
    public Transform RightController => cameraRig.rightHandAnchor;
    public bool ControllerTracked => RightController != null &&
        OVRInput.GetControllerPositionTracked(OVRInput.Controller.RTouch);
    public bool TriggerDown => OVRInput.GetDown(OVRInput.RawButton.RIndexTrigger, OVRInput.Controller.RTouch);
    public bool AimingAtPanel => OVRInput.Get(OVRInput.RawAxis1D.RIndexTrigger, OVRInput.Controller.RTouch) >= .25f;
    public bool PrimaryDown => OVRInput.GetDown(OVRInput.RawButton.A);
    public bool SecondaryDown => OVRInput.GetDown(OVRInput.RawButton.B);
    public Vector2 Thumbstick => OVRInput.Get(OVRInput.RawAxis2D.RThumbstick);
    public Ray PointerRay => RightController == null ? default :
        new Ray(RightController.position, RightController.forward);

    public bool TryGetRightRay(out Ray ray)
    {
        ray = PointerRay;
        return ControllerTracked;
    }

    internal bool TryHandPointer(out Ray ray,out bool pinched)
    {
        ray=default; pinched=false;
        var hand=hands!=null && hands.Length>1 ? hands[1] : null;
        if(!hand || !hand.IsTracked || !hand.IsPointerPoseValid || hand.IsSystemGestureInProgress) return false;
        Transform pointer=hand.PointerPose;
        ray=new Ray(cameraRig.trackingSpace.TransformPoint(pointer.localPosition),
            cameraRig.trackingSpace.TransformDirection(pointer.localRotation*Vector3.forward));
        pinched=hand.GetFingerIsPinching(OVRHand.HandFinger.Index);
        return true;
    }

    public bool TryGetTip(out Vector3 tip)
    {
        tip = RightController == null ? default : PointerRay.GetPoint(0.045f);
        return ControllerTracked;
    }

    public bool TryGetFingertip(int index, out Vector3 world)
    {
        world = default;
        if ((uint)index >= 10 || hands == null || hands.Length < 2 || skeletons == null || skeletons.Length < 2)
            return false;
        int side = index / 5, finger = index % 5;
        var hand = hands[side];
        var skeleton = skeletons[side];
        if (!hand || !hand.IsTracked || !hand.IsDataHighConfidence ||
            hand.GetFingerConfidence((OVRHand.HandFinger)finger) != OVRHand.TrackingConfidence.High ||
            !skeleton || !skeleton.IsInitialized || !skeleton.IsDataValid || !skeleton.IsDataHighConfidence)
            return false;
        var bones = skeleton.Bones;
        var id = Fingertips[finger];
        var bone = (int)id < bones.Count ? bones[(int)id] : null;
        if (bone == null || bone.Id != id || !bone.Transform)
            return false;
        world = bone.Transform.position;
        return true;
    }

    // Called after TryGetFingertip has validated this hand and skeleton.
    internal Vector3 EstimateFingerPad(int index, Vector3 tip)
    {
        var bones = skeletons[index / 5].Bones;
        int distal = (int)Fingertips[index % 5] - 1;
        var bone = bones[distal];
        if (bone == null || (int)bone.Id != distal || !bone.Transform) return tip;
        // Estimate the centre of the distal pad along the last finger segment.
        return tip + Vector3.ClampMagnitude((bone.Transform.position - tip) * .45f, .009f);
    }

    internal bool TryWorldPinch(Vector3 board,Vector3 up,out bool pinched,out bool raised)
    {
        pinched=raised=false;
        if(!TryGetFingertip(5,out var thumb) || !TryGetFingertip(6,out var index)) return false;
        pinched=hands[1].GetFingerIsPinching(OVRHand.HandFinger.Index);
        raised=Vector3.Dot((thumb+index)*.5f-board,up)>.20f;
        return true;
    }

    // An upright, spread left hand above the keybed. Tracking loss is distinct
    // from lowering the hand so it cannot re-arm a gesture still being held.
    internal bool TryPausePose(Vector3 board,Vector3 up,out bool raised,int side=0)
        => TryRaisedHand(board,up,side,out raised,out _);

    internal bool TryRaisedHand(Vector3 board,Vector3 up,int side,out bool raised,out Vector3 wrist)
    {
        int offset=5*side;
        raised=false; wrist=default;
        if(!TryGetFingertip(offset+1,out var index) || !TryGetFingertip(offset+2,out var middle) ||
           !TryGetFingertip(offset+3,out var ring) || !TryGetFingertip(offset+4,out var little)) return false;
        var bones=skeletons[side].Bones;
        int id=(int)OVRSkeleton.BoneId.XRHand_Wrist;
        if(id>=bones.Count || bones[id]==null || (int)bones[id].Id!=id || !bones[id].Transform)return false;
        wrist=bones[id].Transform.position;
        raised=Vector3.Dot(wrist-board,up)>.18f && Vector3.Distance(index,little)>.055f &&
            Vector3.Dot(index-wrist,up)>.085f && Vector3.Dot(middle-wrist,up)>.085f &&
            Vector3.Dot(ring-wrist,up)>.075f && Vector3.Dot(little-wrist,up)>.06f;
        return true;
    }

    private readonly LineRenderer[] stageFingers=new LineRenderer[10];
    private readonly LineRenderer[] projectedFingers=new LineRenderer[10];
    internal void DrawStageHands(bool active,Material material,Matrix4x4? projection=null,bool showOriginal=true)
    {
        for(int index=0;index<stageFingers.Length;index++)
        {
            var line=stageFingers[index];
            var projected=projectedFingers[index];
            if(projected) projected.enabled=false;
            if(!active || !TryGetFingertip(index,out _))
            {
                if(line && line.enabled)line.enabled=false;
                continue;
            }
            int side=index/5, finger=index%5;
            int tip=(int)Fingertips[finger], joints=finger==0?4:5;
            var bones=skeletons[side].Bones;
            if(!line)
            {
                var tint=side==0?new Color(.77f,.69f,.58f):new Color(.86f,.80f,.72f);
                line=stageFingers[index]=QuestPianoApp.Line(transform,material,.009f,tint,false);
                line.endWidth=.006f;
                line.numCapVertices=4;
                line.numCornerVertices=3;
                line.positionCount=joints+1;
            }
            if(projection.HasValue)
            {
                if(!projected)
                    projected=projectedFingers[index]=UnityEngine.Object.Instantiate(line,transform);
                float scale=projection.Value.MultiplyVector(Vector3.right).magnitude;
                projected.widthMultiplier=line.widthMultiplier*scale;
                projected.enabled=true;
            }
            line.enabled=showOriginal;
            for(int j=0;j<=joints;j++)
            {
                int id=j==0?(int)OVRSkeleton.BoneId.XRHand_Wrist:tip-joints+j;
                var bone=bones[id];
                if(bone==null || (int)bone.Id!=id || !bone.Transform){line.enabled=false;if(projected)projected.enabled=false;break;}
                Vector3 point=bone.Transform.position;
                line.SetPosition(j,point);
                if(projection.HasValue) projected.SetPosition(j,projection.Value.MultiplyPoint3x4(point));
            }
        }
    }

    public void SetScanning(bool enabled, bool stereo = true)
    {
        if (scanning == enabled && (!enabled || stereo == stereoScan)) return;
        scanning = enabled;
        stereoScan = stereo;
        DiscardScanFrames();
        if (initialized && isActiveAndEnabled) ApplyStreamOwnership();
    }

    private void Start()
    {
        initialized = true;
        ApplyStreamOwnership();
    }

    private void OnEnable()
    {
        if (initialized) ApplyStreamOwnership();
    }

    private void ApplyStreamOwnership()
    {
        ApplyLeftOwnership();
        if (rightCameraAccess) rightCameraAccess.enabled = initialized && isActiveAndEnabled && scanning && stereoScan;
    }

    private void ApplyLeftOwnership()
    {
        if (cameraAccess) cameraAccess.enabled = initialized && isActiveAndEnabled && (scanning || playedRequested || edgeRequested);
    }

    public void SetPlayedKeyCapture(bool enabled, PianoPlayedKeyCalibration target = null)
    {
        if (playedRequested == enabled && playedTarget == target) return;
        playedRequested = enabled;
        playedTarget = enabled ? target : null;
        playedReadback.Discard();
        nextPlayedFrame = 0;
        ApplyLeftOwnership();
    }

    public bool TryReadPlayedKeyFrame(out PianoCameraFrame frame)
    {
        frame = playedReadback.Ready;
        playedReadback.Ready = null;
        if (!playedRequested || paused || !isActiveAndEnabled) { frame = null; return false; }
        if (!playedReadback.Pending && Time.unscaledTime >= nextPlayedFrame)
        {
            nextPlayedFrame = Time.unscaledTime + .06f;
            QueueSnapshot(cameraAccess, playedReadback, playedTarget);
        }
        return frame != null;
    }

    public void SetEdgeCapture(bool enabled)
    {
        if (edgeRequested == enabled) return;
        edgeRequested = enabled;
        edgeReadback.Discard();
        ApplyLeftOwnership();
    }

    public bool TryReadEdgeFrame(Color32[] reusablePixels, out PianoCameraFrame frame, out string status)
    {
        frame = null;
        status = "Waiting for camera";
        if (!edgeRequested || paused || !isActiveAndEnabled) return false;
        if (!OVRPermissionsRequester.IsPermissionGranted(OVRPermissionsRequester.Permission.PassthroughCameraAccess))
        {
            status = "Allow headset camera access";
            return false;
        }
        if (edgeReadback.Ready == null && !edgeReadback.Pending)
            QueueSnapshot(cameraAccess, edgeReadback, reusablePixels: reusablePixels);
        frame = edgeReadback.Ready;
        edgeReadback.Ready = null;
        return frame != null;
    }

    // Snapshot and read back both eyes together so the detector can work on the CPU after
    // the head has moved. Each returned frame is delivered at most once for that eye.
    public bool TryReadFrame(bool rightEye, out PianoCameraFrame frame, out string reason, Transform reference = null,
        Color32[] reusablePixels = null)
    {
        frame = null;
        var access = rightEye ? rightCameraAccess : cameraAccess;
        var slot = rightEye ? rightReadback : leftReadback;
        if (!scanning || paused || access == null || !access.IsPlaying)
        {
            reason = !OVRPermissionsRequester.IsPermissionGranted(OVRPermissionsRequester.Permission.PassthroughCameraAccess)
                ? "Allow headset camera access in app permissions."
                : "Waiting for a headset camera frame.";
            return false;
        }
        // The anchored scanner lends one buffer only after its last worker finishes.
        // Deliver a completed exposure before starting another write to that buffer.
        if (Time.unscaledTime >= nextPairTime && !leftReadback.Pending && !rightReadback.Pending &&
            (!reference || slot.Ready == null))
        {
            nextPairTime = Time.unscaledTime + .25f;
            QueueSnapshot(cameraAccess, leftReadback, reference: reference, reusablePixels: reusablePixels);
            if (stereoScan) QueueSnapshot(rightCameraAccess, rightReadback);
        }
        frame = slot.Ready;
        slot.Ready = null;
        reason = frame == null ? "Waiting for a new keyboard image." : null;
        return frame != null;
    }

    private void QueueSnapshot(PassthroughCameraAccess access, EyeReadback slot, PianoPlayedKeyCalibration target = null,
        Transform reference = null, Color32[] reusablePixels = null)
    {
        if (access == null || !access.IsPlaying || access.Timestamp == slot.Timestamp)
            return;
        var texture = access.GetTexture();
        if (texture == null) return;
        slot.Timestamp = access.Timestamp;
        var view = SnapshotProjection(access);
        if (reference) view = view.RelativeTo(new Pose(reference.position, reference.rotation));
        int sensorWidth = view.Width;
        var region = new RectInt(0, 0, view.Width, view.Height);
        if (target != null)
        {
            if (!target.TryGetCaptureRegion(view, out region)) return;
            view = view.Cropped(region);
        }
        if (slot.NeedsSync || !SystemInfo.supportsAsyncGPUReadback)
        {
            if (target == null) slot.Ready = ReadImmediate(access, view, reusablePixels);
            else
            {
                var source = access.GetColors();
                if (!source.IsCreated || source.Length < sensorWidth * region.yMax) return;
                var cropped = new Color32[region.width * region.height];
                for (int y = 0; y < region.height; y++)
                    Unity.Collections.NativeArray<Color32>.Copy(source, (region.y + y) * sensorWidth + region.x,
                        cropped, y * region.width, region.width);
                slot.Ready = new PianoCameraFrame(cropped, view);
            }
            return;
        }

        slot.Pending = true;
        int generation = slot.Generation;
        void Completed(AsyncGPUReadbackRequest readback)
        {
            if (generation != slot.Generation) return;
            slot.Pending = false;
            if (readback.hasError)
            {
                // Some graphics drivers support the native camera texture only via the SDK's readback.
                slot.NeedsSync = true;
                return;
            }
            var pixels = readback.GetData<Color32>();
            if (pixels.Length != view.Width * view.Height) return;
            var buffer = reusablePixels != null && reusablePixels.Length == pixels.Length ? reusablePixels : new Color32[pixels.Length];
            pixels.CopyTo(buffer);
            slot.Ready = new PianoCameraFrame(buffer, view);
        }
        if (target == null) AsyncGPUReadback.Request(texture, 0, TextureFormat.RGBA32, Completed);
        else AsyncGPUReadback.Request(texture, 0, region.x, region.width, region.y, region.height, 0, 1,
                                     TextureFormat.RGBA32, Completed);
    }

    private PianoCameraView SnapshotProjection(PassthroughCameraAccess access)
    {
        var resolution = access.CurrentResolution;
        var localPose = access.GetCameraPose(); // Meta's pose is in tracking space at exposure time.
        var tracking = cameraRig.trackingSpace;
        var rotation = tracking.rotation * localPose.rotation;
        var lo = access.ViewportPointToRay(Vector2.zero, Pose.identity).direction;
        var hi = access.ViewportPointToRay(Vector2.one, Pose.identity).direction;
        return new PianoCameraView(resolution.x, resolution.y, access.Timestamp,
            tracking.TransformPoint(localPose.position),
            rotation * Vector3.right, rotation * Vector3.up, rotation * Vector3.forward,
            new Vector2(lo.x / lo.z, lo.y / lo.z), new Vector2(hi.x / hi.z, hi.y / hi.z));
    }

    private static PianoCameraFrame ReadImmediate(PassthroughCameraAccess access, PianoCameraView view, Color32[] reusablePixels = null)
    {
        // Some MRUK versions allocate a larger readback buffer than the actual image.
        var source = access.GetColors();
        int count = view.Width * view.Height;
        if (!source.IsCreated || count <= 0 || source.Length < count) return null;
        var pixels = reusablePixels != null && reusablePixels.Length == count ? reusablePixels : new Color32[count];
        NativeArray<Color32>.Copy(source, pixels, count);
        return new PianoCameraFrame(pixels, view);
    }

    private void OnDisable()
    {
        edgeRequested = false;
        edgeReadback.Discard();
        playedRequested = false;
        playedTarget = null;
        playedReadback.Discard();
        DiscardScanFrames();
        if (cameraAccess) cameraAccess.enabled = false;
        if (rightCameraAccess) rightCameraAccess.enabled = false;
    }
    private void OnApplicationPause(bool paused)
    {
        this.paused = paused;
        // Active MRUK camera components stop and restart their own physical streams on OS pause.
        if (paused)
        {
            SetEdgeCapture(false);
            SetPlayedKeyCapture(false);
            DiscardScanFrames();
        }
    }

    private void DiscardScanFrames()
    {
        nextPairTime = 0;
        leftReadback.Discard();
        rightReadback.Discard();
    }

    public bool TryCapture(Vector3[] worldCorners, out Color32[] pixels, out int width,
        out int height, out Vector2[] pixelCorners, out string reason)
    {
        pixels = null;
        pixelCorners = null;
        width = height = 0;
        if (!OVRPermissionsRequester.IsPermissionGranted(OVRPermissionsRequester.Permission.PassthroughCameraAccess))
        {
            reason = "Allow headset camera access in app permissions, then scan again.";
            return false;
        }
        if (!cameraAccess.IsPlaying || worldCorners == null || worldCorners.Length != 4)
        {
            reason = "Camera is warming up. Look at all four corners and scan again.";
            return false;
        }
        var view = SnapshotProjection(cameraAccess);
        var corners = new Vector2[4];
        for (int i = 0; i < 4; i++)
        {
            corners[i] = view.Project(worldCorners[i]);
            if (!view.Contains(corners[i]))
            {
                reason = "Look at the whole marked keyboard. Move back until all four corners fit.";
                return false;
            }
        }
        var frame = ReadImmediate(cameraAccess, view);
        if (frame == null)
        {
            reason = "Camera frame unavailable. Hold still and scan again.";
            return false;
        }
        pixels = frame.Pixels;
        CaptureOrigin = view.Origin;
        pixelCorners = corners;
        width = view.Width;
        height = view.Height;
        reason = null;
        return true;
    }

#if UNITY_EDITOR
    public void SetReferences(OVRCameraRig rig, PassthroughCameraAccess left, PassthroughCameraAccess right, OVRHand[] trackedHands, OVRSkeleton[] trackedSkeletons)
    {
        cameraRig = rig;
        cameraAccess = left;
        rightCameraAccess = right;
        hands = trackedHands;
        skeletons = trackedSkeletons;
    }
#endif
}
