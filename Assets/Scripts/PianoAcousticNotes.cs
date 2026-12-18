using System;

// A piano string can ring between strikes. Confirm attacks across spectra and
// allow a new attack after a clear decay and rise, even without total silence.
internal sealed class PianoAcousticNotes
{
    private struct Key
    {
        internal bool Down;
        internal int Present;
        internal DateTime FirstSeen, LastSeen, Attack;
        internal float Peak, Trough, Last, StartingPeak;
    }

    private readonly Key[] keys = new Key[128];
    private int generation;
    private DateTime lastOnset;

    internal void Reset()
    {
        Array.Clear(keys, 0, keys.Length);
        lastOnset = default;
        generation++;
    }

    internal void Update(float[] strengths, DateTime time, Action<int,int,DateTime> press, Action<int,DateTime> lift,
        bool strikeOnset = true, bool[] fingers = null)
    {
        int batch = generation;
        float strongest = 0;
        for (int note = 0; note < keys.Length; note++) strongest = Math.Max(strongest, strengths[note]);
        if (strikeOnset && strongest > 0) lastOnset = time;
        // Lift before pressing so moving to the next key doesn't fabricate a chord.
        for (int note = 0; note < keys.Length && batch == generation; note++)
        {
            ref Key key = ref keys[note];
            if (strengths[note] > 0) continue;
            key.Present = 0;
            if (!key.Down || (time - key.LastSeen).TotalSeconds < .075) continue;
            // Remember the previous strike through brief spectral dropouts.
            key.Down = false;
            lift(note, time);
        }
        for (int note = 0; note < keys.Length && batch == generation; note++)
        {
            float level = strengths[note];
            if (level <= 0) continue;
            ref Key key = ref keys[note];
            key.LastSeen = time;
            if (!key.Down)
            {
                if (key.Present++ == 0)
                {
                    key.FirstSeen = time;
                    key.StartingPeak = level;
                    continue;
                }
                bool hinted = fingers != null && fingers[note];
                key.StartingPeak = Math.Max(level, key.StartingPeak);
                // The very first spectra of a piano hammer often name a bright
                // overtone. A fingertip can shorten the confirmation interval.
                double confirm = hinted ? .018 : (level < strongest * .20f ? .070 : .050);
                if ((time - key.FirstSeen).TotalSeconds < confirm) continue;
                if (key.Peak > 0 && (time - key.Attack).TotalSeconds < 1.5 &&
                    key.StartingPeak < key.Peak * .27f && (time - lastOnset).TotalSeconds > .09) continue;
                key.Down = true;
                key.Attack = key.FirstSeen;
            }
            else
            {
                bool repeated = (time - key.Attack).TotalSeconds >= .115 && (time - lastOnset).TotalSeconds <= .065 &&
                    level > key.Peak * .35f && level > key.Trough * 1.55f && level > key.Last * 1.16f;
                key.Last = level;
                if (!repeated)
                {
                    if (level >= key.Peak) key.Peak = key.Trough = level;
                    else key.Trough = Math.Min(key.Trough, level);
                    continue;
                }
                key.Attack = time;
                key.StartingPeak = level;
                lift(note, time);
                if (batch != generation) return;
            }
            key.Peak = key.StartingPeak;
            key.Last = key.Trough = level;
            int velocity = Math.Clamp((int)Math.Round(127 * Math.Sqrt(level)), 1, 127);
            press(note, velocity, key.Attack);
        }
    }
}
