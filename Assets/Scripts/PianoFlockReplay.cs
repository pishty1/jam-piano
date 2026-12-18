using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Opt-in device replay: adb shell touch .../files/flock-replay, then launch Jam.
// Bypass live MIDI so a repeatable test never grades a lesson or edits the fitted piano.
internal static class PianoFlockReplay
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Check()
    {
        string flag=Path.Combine(Application.persistentDataPath,"flock-replay");
        if(!File.Exists(flag))return;
        File.Delete(flag);
        new GameObject("Flock replay").AddComponent<Runner>().StartCoroutine(Compare());
    }

    private sealed class Runner : MonoBehaviour { }
    private static IEnumerator Compare()
    {
        yield return new WaitForSecondsRealtime(3);
        var camera=Camera.main??UnityEngine.Object.FindFirstObjectByType<Camera>();
        if(!camera){Debug.LogWarning("Flock replay: camera unavailable");yield break;}
        var origin=new GameObject("Replay stage");
        origin.transform.SetPositionAndRotation(camera.transform.position-Vector3.up*1.15f,
            Quaternion.Euler(0,camera.transform.eulerAngles.y,0));
        var input=new GameObject("Replay pitches");
        input.SetActive(false);
        var music=input.AddComponent<PianoPractice>();
        int[][] phrases={new[]{48,55,60,63,67},new[]{48,55,60,64,67},
            new[]{43,55,59,62,65,74},new[]{54,60,63,69}};
        if(SystemInfo.supportsComputeShaders){
            Array.Clear(music.AuroraVoices,0,128);
            var grand=new PianoGrandFlock(origin.transform);
            var times=new List<float>(1200);
            float start=Time.realtimeSinceStartup;
            int prior=-1;
            while(Time.realtimeSinceStartup-start<9){
                int step=(int)((Time.realtimeSinceStartup-start)*4);
                if(step!=prior){
                    prior=step;
                    foreach(int n in phrases[step%4])
                        music.AuroraVoices[n]=new PianoPractice.AuroraVoice{attack=Time.unscaledTime,release=Time.unscaledTime+.22f,strength=.84f};
                }
                grand.Draw(music,1,.15f);
                yield return null;
                if(Time.realtimeSinceStartup-start>2)times.Add(Time.unscaledDeltaTime*1000);
            }
            times.Sort();
            if(times.Count>0)Debug.Log($"Flock replay {PianoGrandFlock.Count} birds: {times.Count} frames, median {times[times.Count/2]:F2} ms, p95 {times[(int)((times.Count-1)*.95f)]:F2} ms");
            Debug.Log("Flock replay GPU output: "+grand.CheckSimulation());
            grand.Hide();
            Array.Clear(music.AuroraVoices,0,128);
            grand.Draw(music,1,.15f);
            yield return null;
            foreach(int n in new[]{60,64,67,72}){
                music.AuroraVoices[n]=new PianoPractice.AuroraVoice{attack=Time.unscaledTime,release=Time.unscaledTime+.045f,strength=.55f};
                grand.Draw(music,1,.15f);
                float played=grand.MeanSpeed(n%12),quiet=grand.MeanSpeed(1);
                Debug.Log($"Flock arpeggio MIDI {n}: struck school {played:F2} m/s, unplayed Db {quiet:F2} m/s");
                float until=Time.realtimeSinceStartup+.18f;
                do{yield return null;grand.Draw(music,1,.15f);}while(Time.realtimeSinceStartup<until);
            }
            // Start from rest so each measured impulse belongs to this attack.
            grand.Hide();
            Array.Clear(music.AuroraVoices,0,128);
            float now=Time.unscaledTime;
            foreach(int n in new[]{60,64,67,72})
                music.AuroraVoices[n]=new PianoPractice.AuroraVoice{attack=now,release=float.PositiveInfinity,
                    strength=n==60?.24f:n==72?1:.65f};
            grand.Draw(music,1,.15f);
            float soft=grand.MeanSpeed(60,true),loud=grand.MeanSpeed(72,true);
            if(loud<=soft+.5f)Debug.LogError($"Flock doubled octave lost velocity: C4 {soft:F2}, C5 {loud:F2} m/s");
            float settleUntil=Time.unscaledTime+.65f;
            do{yield return null;grand.Draw(music,1,.15f);}while(Time.unscaledTime<settleUntil);
            float canopy=grand.Sky.z;
            music.AuroraVoices[66]=new PianoPractice.AuroraVoice{attack=Time.unscaledTime,
                release=Time.unscaledTime+.08f,strength=.5f};
            grand.Draw(music,1,.15f);
            if(canopy<.7f || grand.Sky.z<canopy-.01f)Debug.LogError("Flock passing note interrupted the canopy");
            grand.Dispose();
            yield return null;
        }
        UnityEngine.Object.Destroy(origin);UnityEngine.Object.Destroy(input);
        Debug.Log("Flock replay complete");
    }
}
