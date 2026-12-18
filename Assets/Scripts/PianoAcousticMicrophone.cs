using System;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

// Polled on the main thread. The clip is only a recording buffer, never an AudioSource.
internal sealed class PianoAcousticMicrophone : IDisposable
{
    private const int PreferredRate = 48000;
    private AudioClip clip;
    private float[] interleaved;
    private bool enabled, paused;
    private int previousPosition, recordedFrames, freshFrames;
    private float lastAdvance, nextOpen;
#if UNITY_ANDROID && !UNITY_EDITOR
    private bool askPermission, permissionPending;
#endif

    internal int SampleRate => clip ? clip.frequency : PreferredRate;
    internal bool Capturing { get; private set; }
    internal string Status { get; private set; } = "Microphone off";

    internal void SetEnabled(bool value)
    {
        if (enabled == value) return;
        enabled = value;
        if (enabled) Retry();
        else
        {
            StopCapture();
            Status = "Microphone off";
        }
    }

    internal void SetPaused(bool value)
    {
        if (paused == value) return;
        paused = value;
        if (paused)
        {
            StopCapture();
            if (enabled) Status = "Microphone paused";
        }
        else nextOpen = 0;
    }

    internal void Retry()
    {
        if (!enabled || clip) return;
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!permissionPending) askPermission = true;
#endif
        nextOpen = 0;
        Status = "Starting microphone";
    }

    // A complete window ending at the newest written frame, with roughly a 20 ms hop.
    // Reading the newest data avoids playing delayed strikes after a slow rendering frame.
    internal bool TryRead(float[] monoWindow)
    {
        if (!enabled || paused || monoWindow == null || monoWindow.Length == 0) return false;
        float now = Time.realtimeSinceStartup;
        if (!clip)
        {
            if (now < nextOpen) return false;
            nextOpen = now + 1f;
            if (!OpenCapture(now)) return false;
        }

        int position = Microphone.GetPosition(null);
        if (position < 0 || (position == previousPosition && now - lastAdvance > 1.5f))
        {
            StopCapture();
            Status = "Microphone interrupted · reconnecting";
            nextOpen = now + .5f;
            return false;
        }
        if (position == previousPosition) return false;
        lastAdvance = now;
        int capacity = clip.samples;
        int advanced = (position - previousPosition + capacity) % capacity;
        previousPosition = position;
        recordedFrames = Math.Min(capacity, recordedFrames + advanced);
        freshFrames = Math.Min(capacity, freshFrames + advanced);
        if (recordedFrames < monoWindow.Length || freshFrames < SampleRate / 50) return false;
        int start = (position - monoWindow.Length + capacity) % capacity;
        int channels = clip.channels;
        float[] target = monoWindow;
        if (channels > 1)
        {
            int length = monoWindow.Length * channels;
            if (interleaved == null || interleaved.Length != length) interleaved = new float[length];
            target = interleaved;
        }
        // GetData wraps at the end of a looping clip. The offset counts frames, even for stereo.
        if (!clip.GetData(target, start))
        {
            StopCapture();
            Status = "Microphone unreadable · reconnecting";
            nextOpen = now + 1f;
            return false;
        }
        if (channels > 1)
        {
            for (int frame = 0, index = 0; frame < monoWindow.Length; frame++)
            {
                float sum = 0;
                for (int channel = 0; channel < channels; channel++) sum += target[index++];
                monoWindow[frame] = sum / channels;
            }
        }
        freshFrames = 0;
        Capturing = true;
        Status = "Listening to the piano";
        return true;
    }

    private bool OpenCapture(float now)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!Permission.HasUserAuthorizedPermission(Permission.Microphone))
        {
            if (permissionPending) return false;
            if (!askPermission)
            {
                Status = "Allow microphone access in Quest app permissions";
                return false;
            }
            askPermission = false;
            permissionPending = true;
            Status = "Allow microphone access to hear the piano";
            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += PermissionResult;
            callbacks.PermissionDenied += PermissionResult;
            callbacks.PermissionRequestDismissed += PermissionResult;
            Permission.RequestUserPermission(Permission.Microphone, callbacks);
            return false;
        }
#endif
        if (Microphone.devices.Length == 0)
        {
            Status = "Microphone unavailable · reconnecting";
            return false;
        }
        Microphone.GetDeviceCaps(null, out int min, out int max);
        int rate = Math.Max(min, PreferredRate);
        if (max > 0) rate = Math.Min(rate, max);
        clip = Microphone.Start(null, true, 2, rate);
        if (!clip)
        {
            Status = "Microphone unavailable · reconnecting";
            return false;
        }
        previousPosition = recordedFrames = freshFrames = 0;
        lastAdvance = now;
        Status = "Starting microphone";
        return true;
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private void PermissionResult(string permission)
    {
        permissionPending = false;
        nextOpen = 0;
    }
#endif

    private void StopCapture()
    {
        Capturing = false;
        if (!clip) return;
        Microphone.End(null);
        UnityEngine.Object.Destroy(clip);
        clip = null;
        interleaved = null;
    }

    public void Dispose() => SetEnabled(false);
}
