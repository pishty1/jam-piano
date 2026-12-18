using System;
using UnityEngine;

class CheckEffortCheck
{
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
    static PianoCheckEffort.Stage Look(PianoCheckEffort e, ref double time, int first, double seconds,
        int edges = 19, bool noAngle = false, bool looking = true)
    {
        var stage = e.Tick(first, edges, time, looking, noAngle, first + 5);
        for (int i = 0; i < Math.Round(seconds * 4); i++)
            stage = e.Tick(first, edges, time += .25, looking, noAngle, first + 5);
        return stage;
    }

    public static void Main()
    {
        const PianoCheckEffort.Stage keep = PianoCheckEffort.Stage.Continue;
        const PianoCheckEffort.Stage warning = PianoCheckEffort.Stage.LastLook;
        const PianoCheckEffort.Stage defer = PianoCheckEffort.Stage.Defer;
        var e = new PianoCheckEffort();
        double now = 0;
        Check(Look(e, ref now, 12, 4) == keep, "Opening a check should allow a stable look");
        Check(Look(e, ref now, 12, 90, looking:false) == keep, "Exercise or offscreen time spent the budget");
        now += 1800; // scene ticks can stop completely while the Quest sleeps
        Check(Look(e, ref now, 12, 1) == keep, "Resuming a headset turned elapsed wall time into attempts");
        e.Suspend();
        now += 240;
        Check(Look(e, ref now, 12, 2) == warning, "Continuous active-looking time should prompt one last look");
        Check(Look(e, ref now, 12, 2) == warning, "A final look disappeared without progress");
        Check(Look(e, ref now, 12, 0, edges:20) == keep, "A genuinely resolved edge did not restart the local window");
        Check(Look(e, ref now, 12, 7, edges:20) == warning, "A renewed section did not reach the final stage");
        Check(Look(e, ref now, 12, 1, edges:18) == warning, "Lost verdicts were counted as forward progress");
        Check(Look(e, ref now, 12, 5, edges:20) == defer, "A stationary centered range never retired");
        Check(Look(e, ref now, 30, 5) == keep, "One saturated range exhausted a different range");
        Check(Look(e, ref now, 12, 0, edges:22) == defer, "An already deferred range silently reopened");
        e.Reopen(16, 18);
        Check(Look(e, ref now, 12, 0) == keep, "A repair in the interior of the range did not reopen it");
        Check(Look(e, ref now, 30, 2) == warning, "A local correction reset unrelated effort");

        e.Reset(); now = 0;
        var center = Vector3.zero;
        var origin = new Vector3(0,.5f,-.5f);
        for (int i=0; i<20; i++)
        {
            e.RecordView(0,origin,center);
            e.RecordView(0,origin + Vector3.right*.064f,center); // second Quest eye
            e.RecordView(0,origin*1.4f,center); // substantial translation along the same ray
        }
        Check(Look(e, ref now, 0, 4) == keep, "Stereo, a repeated pose, or radial motion spent attempts");
        e.RecordView(0,origin+Vector3.left*.19f,center);
        e.RecordView(0,origin+Vector3.right*.19f,center);
        Check(Look(e, ref now, 0, 0) == warning, "Three independent acquired angles did not trigger a final look");
        e.RecordView(0,origin+Vector3.left*.38f,center);
        Check(Look(e, ref now, 0, 1) == warning, "Did not allow time to respond to the last-look prompt");
        Check(Look(e, ref now, 0, 1) == defer, "Distinct failed looks still requested alternating leans");

        e.Reset(); now=0;
        Check(Look(e, ref now, 24, 2, noAngle:true) == warning, "No reachable direction had no explicit final look");
        Check(Look(e, ref now, 24, 2, noAngle:true) == defer, "No reachable direction remained open indefinitely");
        e.Reset(); now=0;
        Look(e, ref now, 24, 3, noAngle:true);
        Check(Look(e, ref now, 24, 2) != defer, "An obsolete no-angle condition overrode a newly reachable viewpoint");
        now+=120;
        Check(Look(e, ref now, 24, 0) != defer, "Unannounced sleep was billed as active viewing");
        Check(Look(e, ref now, -1, 180) == keep, "An idle scan spent a section budget");

        // A wide systematic discrepancy requires image/board fitting; 68 MIDI prompts would not locate it.
        int[] broad = new int[68]; for(int i=0; i<broad.Length; i++) broad[i]=21+i;
        Check(!e.TryChooseNote(broad, 40, 41, 88, out _), "68 flagged notes started an individual MIDI study");
        Check(!e.TryChooseNote(new[]{40,60,80}, 60, 60, 88, out _), "Widely distributed errors were treated as local");
        Check(!e.TryChooseNote(new[]{60,62,64,66}, 60, 62, 88, out _), "A long continuous region started domino corrections");
        int[] sparse = {62,60,88,88,90};
        Check(e.TryChooseNote(sparse, 88, 90, 88, out int first) && first == 88, "Strongest isolated edge was not tried first");
        e.Reopen(0, 51); // accepting a repair must not reset the per-pass MIDI allowance
        Check(!e.TryChooseNote(new[]{89,91}, 89, 91, 88, out _), "An adjacent note was requested for the same defect");
        Check(e.TryChooseNote(sparse, 88, 90, 88, out int second) && (second == 60 || second == 62),
            "A different corroborated local defect could not request its own study");
        Check(!e.TryChooseNote(new[]{45}, 45, 45, 88, out _), "A pass requested more than two notes");
        e.Reset();
        Check(e.TryChooseNote(new[]{45}, 45, 45, 88, out int fresh) && fresh==45, "A new scan inherited old MIDI limits");
        Console.WriteLine("Bounded section time and independent pose checks, pauses, progress, repair reopening, dense mismatch suppression and two isolated MIDI prompts passed.");
    }
}
