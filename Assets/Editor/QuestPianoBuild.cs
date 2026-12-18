using System.IO;
using Meta.XR;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class QuestPianoBuild
{
    private const string ScenePath = "Assets/Scenes/JamPiano.unity";
    private const string RigPrefab = "Packages/com.meta.xr.sdk.core/Prefabs/OVRCameraRig.prefab";

    [MenuItem("Jam/Build Quest APK")]
    public static void Build()
    {
        BuildApk("Build/JamPiano.apk");
    }

    // Called by Tools/build-quest-release.sh. Signing happens after Unity exits.
    public static void BuildReleaseCandidate()
    {
        var target = NamedBuildTarget.Android;
        string previousId = PlayerSettings.GetApplicationIdentifier(target);
        string path = System.Environment.GetEnvironmentVariable("JAM_QUEST_STAGING_APK");
        if (string.IsNullOrEmpty(path))
            throw new BuildFailedException("Run Tools/build-quest-release.sh to build the release APK.");
        try
        {
            PlayerSettings.SetApplicationIdentifier(target, "uk.pishty.jampiano");
            BuildApk(path);
        }
        finally
        {
            PlayerSettings.SetApplicationIdentifier(target, previousId);
            AssetDatabase.SaveAssets();
        }
    }

    private static void BuildApk(string path)
    {
        PrepareScene();
        Directory.CreateDirectory("Build");
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = new[] { ScenePath },
            locationPathName = path,
            target = BuildTarget.Android,
            options = BuildOptions.None
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new BuildFailedException($"Quest APK build failed with {report.summary.totalErrors} errors.");
    }

    private static void PrepareScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RigPrefab);
        var rigRoot = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        PrefabUtility.UnpackPrefabInstance(rigRoot, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        var manager = rigRoot.GetComponent<OVRManager>();
        manager.isInsightPassthroughEnabled = true;
        var managerSettings = new SerializedObject(manager);
        managerSettings.FindProperty("requestPassthroughCameraAccessPermissionOnStartup").boolValue = true;
        managerSettings.ApplyModifiedPropertiesWithoutUndo();
        foreach (var camera in rigRoot.GetComponentsInChildren<Camera>(true))
        {
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.nearClipPlane = 0.015f;
            camera.allowHDR = false;
        }
        rigRoot.AddComponent<OVRPassthroughLayer>();
        var left = rigRoot.AddComponent<PassthroughCameraAccess>();
        var rightCamera = new GameObject("Right passthrough camera");
        rightCamera.transform.SetParent(rigRoot.transform, false);
        var right = rightCamera.AddComponent<PassthroughCameraAccess>();
        right.CameraPosition = PassthroughCameraAccess.CameraPositionType.Right;
        left.enabled = right.enabled = false; // QuestPianoRig manages sensor lifetime.
        left.MaxFramerate = right.MaxFramerate = 30;
        var hands = new OVRHand[2];
        var skeletons = new OVRSkeleton[2];
        for (int side = 0; side < 2; side++)
        {
            bool isLeft = side == 0;
            var handName = isLeft ? "LeftHandAnchor" : "RightHandAnchor";
            var handRoot = new GameObject(isLeft ? "Tracked left fingers" : "Tracked right fingers");
            handRoot.transform.SetParent(rigRoot.transform.Find("TrackingSpace/" + handName), false);
            hands[side] = handRoot.AddComponent<OVRHand>();
            var hand = new SerializedObject(hands[side]);
            hand.FindProperty("HandType").intValue = (int)(isLeft ? OVRHand.Hand.HandLeft : OVRHand.Hand.HandRight);
            hand.ApplyModifiedPropertiesWithoutUndo();
            skeletons[side] = handRoot.AddComponent<OVRSkeleton>();
            var skeleton = new SerializedObject(skeletons[side]);
            skeleton.FindProperty("_skeletonType").intValue = (int)(isLeft ?
                OVRSkeleton.SkeletonType.XRHandLeft : OVRSkeleton.SkeletonType.XRHandRight);
            skeleton.FindProperty("_updateRootPose").boolValue = false; // The rig's hand anchor supplies the wrist pose.
            skeleton.FindProperty("_updateRootScale").boolValue = true;
            skeleton.ApplyModifiedPropertiesWithoutUndo();
        }
        var app = new GameObject("Jam Piano");
        app.AddComponent<QuestPianoRig>().SetReferences(rigRoot.GetComponent<OVRCameraRig>(), left, right, hands, skeletons);
        var appType = typeof(QuestPianoRig).Assembly.GetType("QuestPianoApp", true);
        app.AddComponent(appType);
        Directory.CreateDirectory("Assets/Scenes");
        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        AssetDatabase.SaveAssets();
    }

}
