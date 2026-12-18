using System;

// Estimates sounding notes from one chronological mono microphone window. A peak
// can belong to several strings: select a whole harmonic series before looking
// for the next note, so an overtone alone does not normally become another key.
internal sealed class PianoAcousticDetector
{
    private const int Partials = 16;
    private const int MaxNotes = 10;
    private static readonly float[] Weights =
        { 1f, .94f, .88f, .79f, .70f, .61f, .53f, .46f, .40f, .35f, .30f, .26f, .22f, .19f, .16f, .14f };
    private readonly int rate, fftSize;
    private readonly float[] window, real, imaginary, cosine, sine, magnitude;
    private readonly int[] reverse;
    private readonly float[] peakHz, peakAmplitude, remaining;
    private readonly float[] frequencies = new float[128];
    private readonly int[] matches = new int[128 * Partials];
    private readonly float[] quality = new float[128 * Partials];
    private readonly float[] sharedRemainder = new float[Partials];

    internal int WindowSize { get; }
    internal bool StrikeOnset { get; private set; }

    internal PianoAcousticDetector(int sampleRate)
    {
        if (sampleRate < 8000 || sampleRate > 192000)
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        rate = sampleRate;
        // About 90 ms of sound. Zero padding gives smoother peak interpolation
        // without making the microphone wait for another window of real data.
        WindowSize = 1 << (int)Math.Round(Math.Log(sampleRate * .09, 2));
        fftSize = 2 * WindowSize;
        window = new float[WindowSize];
        real = new float[fftSize];
        imaginary = new float[fftSize];
        reverse = new int[fftSize];
        sine = new float[WindowSize];
        cosine = new float[WindowSize];
        magnitude = new float[WindowSize];
        peakHz = new float[WindowSize];
        peakAmplitude = new float[WindowSize];
        remaining = new float[WindowSize];
        for (int i = 0; i < WindowSize; i++)
        {
            double angle = Math.PI * i / WindowSize;
            window[i] = .5f - .5f * (float)Math.Cos(2 * angle);
            cosine[i] = (float)Math.Cos(angle);
            sine[i] = -(float)Math.Sin(angle);
        }
        for (int i = 1; i < fftSize; i++)
            reverse[i] = reverse[i >> 1] >> 1 | (i & 1) * WindowSize;
        for (int note = 0; note < frequencies.Length; note++)
            frequencies[note] = (float)(440 * Math.Pow(2, (note - 69) / 12.0));
    }

    // strengths uses MIDI note indices. Nonzero values are proportional to
    // acoustic amplitude, allowing the caller to follow reattacks on a ringing
    // note. Fingertip proximity is optional and never creates a note on its own.
    internal void Analyze(float[] monoSamples, int firstNote, int lastNote, bool[] fingerHints, float[] strengths)
    {
        Array.Clear(strengths, 0, strengths.Length);
        StrikeOnset = false;
        firstNote = Math.Max(firstNote, 0);
        lastNote = Math.Min(lastNote, 127);
        if (firstNote > lastNote) return;
        double sum = 0;
        for (int i = 0; i < WindowSize; i++) sum += monoSamples[i];
        float mean = (float)(sum / WindowSize);
        double firstPower = 0, firstBright = 0, secondPower = 0, secondBright = 0;
        Array.Clear(real, 0, fftSize);
        Array.Clear(imaginary, 0, fftSize);
        for (int i = 0; i < WindowSize; i++)
        {
            float sample = monoSamples[i] - mean;
            float difference = i == 0 ? 0 : monoSamples[i] - monoSamples[i - 1];
            if (i < WindowSize / 2)
            {
                firstPower += sample * sample;
                firstBright += difference * difference;
            }
            else
            {
                secondPower += sample * sample;
                secondBright += difference * difference;
            }
            real[reverse[i]] = sample * window[i];
        }
        float rms = (float)Math.Sqrt((firstPower + secondPower) / WindowSize);
        if (rms < .0005f) return;
        // A hammer strike usually raises both level and upper-frequency energy.
        // The event tracker uses this evidence to avoid reattacking a key just
        // because its partials beat against one another as the strings decay.
        StrikeOnset = secondPower > 1.75 * firstPower && secondBright > 1.75 * firstBright;
        Transform();
        float threshold = Math.Max(.00065f, .09f * rms);
        int peaks = FindPeaks(threshold);
        float strongest = 0;
        for (int i = 0; i < peaks; i++) strongest = Math.Max(strongest, peakAmplitude[i]);
        if (strongest < .22f * rms) return;
        for (int note = firstNote; note <= lastNote; note++)
            MatchPartials(note, peaks);
        for (int voice = 0; voice < MaxNotes; voice++)
        {
            float best = 0, bestAmplitude = 0;
            int selected = -1;
            for (int note = firstNote; note <= lastNote; note++)
            {
                if (strengths[note] > 0) continue;
                bool hinted = fingerHints != null && fingerHints[note];
                float score = Score(note, threshold, hinted, out float amplitude);
                if (score <= best) continue;
                selected = note;
                best = score;
                bestAmplitude = amplitude;
            }
            if (selected < 0) break;
            strengths[selected] = Math.Min(1f, bestAmplitude);
            SubtractNote(selected, lastNote, fingerHints);
        }
    }

    private void Transform()
    {
        for (int span = 2; span <= fftSize; span <<= 1)
        {
            int half = span >> 1, stride = fftSize / span;
            for (int block = 0; block < fftSize; block += span)
            {
                for (int j = 0; j < half; j++)
                {
                    int a = block + j, b = a + half, angle = j * stride;
                    float re = real[b] * cosine[angle] - imaginary[b] * sine[angle];
                    float im = real[b] * sine[angle] + imaginary[b] * cosine[angle];
                    real[b] = real[a] - re;
                    imaginary[b] = imaginary[a] - im;
                    real[a] += re;
                    imaginary[a] += im;
                }
            }
        }
    }

    private int FindPeaks(float threshold)
    {
        float scale = 4f / WindowSize;
        for (int i = 0; i < magnitude.Length; i++)
            magnitude[i] = scale * (float)Math.Sqrt(real[i] * real[i] + imaginary[i] * imaginary[i]);
        int count = 0;
        for (int i = 1; i + 1 < magnitude.Length; i++)
        {
            float value = magnitude[i];
            if (value < threshold || value <= magnitude[i - 1] || value < magnitude[i + 1]) continue;
            float left = magnitude[i - 1], right = magnitude[i + 1];
            float offset = .5f * (right - left) / (2 * value - left - right);
            peakHz[count] = (i + offset) * rate / fftSize;
            peakAmplitude[count] = remaining[count] = value + .25f * offset * (right - left);
            count++;
        }
        return count;
    }

    private void MatchPartials(int note, int peaks)
    {
        int p = 0;
        for (int i = 0; i < Partials; i++)
        {
            int slot = note * Partials + i;
            float target = frequencies[note] * (i + 1);
            while (p + 1 < peaks && Math.Abs(peakHz[p + 1] - target) < Math.Abs(peakHz[p] - target)) p++;
            // Upper partials of real strings are slightly sharp. A wide tolerance
            // in the bass would assign a single peak to two adjacent piano keys.
            float relative = (peakHz[p] - target) / target;
            float tolerance = relative > 0 ? .021f + i * .0009f : .021f;
            float error = Math.Abs(relative) / tolerance;
            matches[slot] = error < 1 ? p : -1;
            quality[slot] = 1 - .35f * error * error;
        }
    }

    private float Partial(int slot)
    {
        int p = matches[slot];
        return p < 0 ? 0 : remaining[p] * quality[slot];
    }

    private float Score(int note, float threshold, bool hinted, out float amplitude)
    {
        int slot = note * Partials;
        float fundamental = Partial(slot), second = Partial(slot + 1), third = Partial(slot + 2);
        amplitude = Math.Max(fundamental, Math.Max(second * .8f, third * .65f));
        bool missingFundamental = fundamental < threshold;
        float score = 0;
        int count = 0;
        bool consecutive = false, previous = false;
        int lowPartials = 0;
        for (int i = 0; i < Partials; i++)
        {
            float value = Partial(slot + i);
            if (value < threshold) { previous = false; continue; }
            score += value * Weights[i];
            if (i < 6)
            {
                lowPartials++;
                consecutive |= previous;
                amplitude = Math.Max(amplitude, value * Weights[i]);
            }
            previous = true;
            count++;
        }
        // Very low piano strings can have an inaudible fundamental and second
        // partial. A run of upper partials, including a fifth or seventh,
        // distinguishes those strings from an octave/fifth played as a chord.
        bool bassSeries = note < 42 && third >= threshold && lowPartials >= 3 && consecutive &&
            (Partial(slot + 4) > threshold || Partial(slot + 6) > threshold);
        if (amplitude < threshold || missingFundamental && !bassSeries &&
            (second < threshold || third < threshold)) return 0;
        if (count == 1 && amplitude < threshold * (hinted ? 1.6f : 2.6f)) return 0;
        if (missingFundamental) score *= bassSeries ? 1f : hinted ? 1.12f : .62f;
        return hinted ? score * 1.18f : score;
    }

    private void SubtractNote(int note, int lastNote, bool[] hints)
    {
        int start = note * Partials;
        float root = Partial(start);
        float body = Math.Max(root, Math.Max(Partial(start + 1), Partial(start + 2)));
        // Check the whole spectrum before removing anything. Strong upper
        // partials of an octave or a twelfth can corroborate the second key,
        // even if its own fundamental partially cancels against the low string.
        for (int i = 0; i < Partials; i++)
        {
            int p = matches[start + i];
            if (p < 0) continue;
            float residual = 0;
            if (i > 0)
            {
                int higher = note + (int)Math.Round(12 * Math.Log(i + 1, 2));
                if (higher <= lastNote && matches[higher * Partials] == p)
                {
                    bool hinted = hints != null && hints[higher];
                    float estimate = Math.Max(root / (i + 1), Partial(start + i - 1) * .65f);
                    // A strong second partial on a bass string can exceed its
                    // fundamental. Demand more evidence before splitting it.
                    float second = Partial(higher * Partials + 1), third = Partial(higher * Partials + 2);
                    bool split = hinted ? remaining[p] > estimate * 1.35f || second > body * .38f || third > body * .24f
                        : root > .55f * body && remaining[p] > estimate * 2.6f && third > body * .20f;
                    if (split) residual = Math.Max(remaining[p] * .44f, remaining[p] - estimate);
                }
            }
            sharedRemainder[i] = residual;
        }
        for (int i = 0; i < Partials; i++)
        {
            int p = matches[start + i];
            if (p >= 0) remaining[p] = sharedRemainder[i];
        }
    }
}
