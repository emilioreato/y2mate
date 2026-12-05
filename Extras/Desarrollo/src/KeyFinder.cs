using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace DescargaLocal
{
    sealed class KeyFinder
    {
        const int SampleRate = 11025, Frame = 4096, Hop = 102; // 9.25 ms for rhythm analysis.
        static readonly string[] Notes = { "C", "Db", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B" };
        static readonly double[][] Profiles = {
            new[] { 6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88 },
            new[] { 6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17 },
            new[] { .748, .060, .488, .082, .670, .460, .096, .715, .104, .366, .057, .400 },
            new[] { .712, .084, .474, .618, .049, .460, .105, .747, .404, .067, .133, .330 }
        };
        readonly double[] real = new double[Frame], imag = new double[Frame], spectrum = new double[Frame / 2];
        readonly double[] wave = new double[Frame], taper = new double[Frame];
        readonly double[] cos = new double[Frame / 2], sin = new double[Frame / 2];
        readonly double[] chroma = new double[12], section = new double[12];
        readonly double[] midChroma = new double[12], highChroma = new double[12];
        readonly double[] midSection = new double[12];
        readonly List<double[]> sections = new List<double[]>();
        readonly List<double[]> midSections = new List<double[]>();
        readonly List<double> onsets = new List<double>();
        int samples, segmentFrames, tonalFrames;
        double low, bassEnergy, highEnergy, previousBass, previousHigh;
        long count;

        KeyFinder()
        {
            for (int i = 0; i < Frame; i++) taper[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Frame - 1));
            for (int i = 0; i < Frame / 2; i++)
            {
                var angle = -2 * Math.PI * i / Frame;
                cos[i] = Math.Cos(angle);
                sin[i] = Math.Sin(angle);
            }
        }

        public sealed class Result
        {
            public string Key;
            public int? Bpm;
            public string Prefix
            {
                get
                {
                    if (Key == null && !Bpm.HasValue) return null;
                    return "[" + (Key ?? "") + (Key != null && Bpm.HasValue ? " - " : "") +
                        (Bpm.HasValue ? Bpm.Value.ToString(CultureInfo.InvariantCulture) + " BPM" : "") + "] ";
                }
            }
        }

        public static Result Analyze(string ffmpeg, string file, CancellationToken token)
        {
            var start = new ProcessStartInfo(ffmpeg, string.Join(" ", new[]
            {
                "-nostdin", "-v", "error", "-i", Runner.Quote(file), "-map", "0:a:0", "-vn",
                "-ac", "1", "-ar", SampleRate.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "pipe:1"
            })) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var job = new ProcessJob())
            using (var process = new Process { StartInfo = start })
            {
                token.ThrowIfCancellationRequested();
                process.Start();
                try { job.Add(process); }
                catch { if (!process.HasExited) process.Kill(); throw; }
                process.BeginErrorReadLine();
                using (token.Register(job.Dispose))
                using (var pcm = new BinaryReader(process.StandardOutput.BaseStream))
                {
                    var analysis = new KeyFinder();
                    var buffer = new byte[16384];
                    int carried = 0, read;
                    while ((read = pcm.Read(buffer, carried, buffer.Length - carried)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        int size = carried + read;
                        for (int i = 0; i + 1 < size; i += 2)
                            analysis.Add(unchecked((short)(buffer[i] | buffer[i + 1] << 8)) / 32768.0);
                        carried = size % 2;
                        if (carried != 0) buffer[0] = buffer[size - 1];
                    }
                    process.WaitForExit();
                    token.ThrowIfCancellationRequested();
                    if (process.ExitCode != 0 || carried != 0) throw new IOException("FFmpeg no pudo leer todo el audio.");
                    return analysis.Finish(token);
                }
            }
        }

        void Add(double value)
        {
            count++;
            wave[samples++] = value;
            if (samples == Frame)
            {
                AddChroma();
                Array.Copy(wave, Frame / 2, wave, 0, Frame / 2);
                samples = Frame / 2;
            }

            low += .105 * (value - low);
            bassEnergy += low * low;
            var high = value - low;
            highEnergy += high * high;
            if (count % Hop != 0) return;
            var bass = Math.Log(1 + 1000 * bassEnergy / Hop);
            var treble = Math.Log(1 + 1000 * highEnergy / Hop);
            onsets.Add(Math.Max(0, bass - previousBass) + Math.Max(0, treble - previousHigh));
            previousBass = bass;
            previousHigh = treble;
            bassEnergy = highEnergy = 0;
        }

        void AddChroma()
        {
            Array.Clear(imag, 0, Frame);
            for (int i = 0, j = 0; i < Frame; i++)
            {
                real[j] = wave[i] * taper[i];
                for (int bit = Frame >> 1; bit != 0; bit >>= 1)
                {
                    j ^= bit;
                    if ((j & bit) != 0) break;
                }
            }
            for (int span = 2; span <= Frame; span *= 2)
            {
                int half = span / 2;
                for (int start = 0; start < Frame; start += span)
                for (int n = 0; n < half; n++)
                {
                    int a = start + n, b = a + half, angle = n * Frame / span;
                    double r = real[b] * cos[angle] - imag[b] * sin[angle];
                    double v = real[b] * sin[angle] + imag[b] * cos[angle];
                    real[b] = real[a] - r; imag[b] = imag[a] - v;
                    real[a] += r; imag[a] += v;
                }
            }
            int first = 17, last = 744; // Approximately 46 Hz to 2 kHz.
            double peak = 0;
            for (int i = first - 1; i <= last + 1; i++)
            {
                spectrum[i] = Math.Sqrt(real[i] * real[i] + imag[i] * imag[i]);
                peak = Math.Max(peak, spectrum[i]);
            }
            var weights = new double[12];
            var middleWeights = new double[12];
            var upperWeights = new double[12];
            double total = 0, middleTotal = 0, upperTotal = 0;
            if (peak > .08)
            for (int i = first; i <= last; i++)
            {
                double middle = spectrum[i], left = spectrum[i - 1], right = spectrum[i + 1];
                if (middle < peak * .07 || middle <= left || middle <= right) continue;
                var offset = .5 * (left - right) / (left - 2 * middle + right);
                var note = 69 + 12 * Math.Log((i + offset) * SampleRate / Frame / 440, 2);
                var nearest = (int)Math.Round(note);
                var weight = middle * (1 - 1.4 * Math.Abs(note - nearest)) / Math.Sqrt(i);
                var pitch = (nearest % 12 + 12) % 12;
                weights[pitch] += weight;
                total += weight;
                if (i >= 74 && i < 300)
                {
                    middleWeights[pitch] += weight;
                    middleTotal += weight;
                }
                else if (i >= 300)
                {
                    upperWeights[pitch] += weight;
                    upperTotal += weight;
                }
            }
            if (total > 0)
            {
                tonalFrames++;
                for (int i = 0; i < 12; i++)
                {
                    chroma[i] += weights[i] / total;
                    section[i] += weights[i] / total;
                    if (middleTotal > total * .02)
                    {
                        midChroma[i] += middleWeights[i] / middleTotal;
                        midSection[i] += middleWeights[i] / middleTotal;
                    }
                    if (upperTotal > total * .02) highChroma[i] += upperWeights[i] / upperTotal;
                }
            }
            if (++segmentFrames == 64)
            {
                sections.Add((double[])section.Clone());
                midSections.Add((double[])midSection.Clone());
                Array.Clear(section, 0, section.Length);
                Array.Clear(midSection, 0, midSection.Length);
                segmentFrames = 0;
            }
        }

        Result Finish(CancellationToken token)
        {
            var result = new Result();
            if (count < SampleRate * 8) return result;
            if (segmentFrames >= 16)
            {
                sections.Add(section);
                midSections.Add(midSection);
            }
            if (tonalFrames >= 24)
            {
                int first = MatchKey(chroma, 0, .045), second = MatchKey(chroma, 2, .035);
                if (first >= 0 && first == second && ConsistentKey(sections, first))
                    result.Key = Notes[first % 12] + (first < 12 ? " major" : " minor");
                else
                {
                    // A loud kick or sub-bass can dominate the full spectrum. Require
                    // agreement across profiles in the midrange and confirmation higher up.
                    var mid = MatchKey(midChroma, 0, .10);
                    if (mid >= 0 && mid == MatchKey(midChroma, 2, .035) &&
                        mid == MatchKey(highChroma, 0, .11) && ConsistentKey(midSections, mid))
                        result.Key = Notes[mid % 12] + (mid < 12 ? " major" : " minor");
                }
            }
            result.Bpm = FindTempo(token);
            return result;
        }

        static bool ConsistentKey(IEnumerable<double[]> parts, int key)
        {
            var votes = parts.Select(part => MatchKey(part, 0, .055)).Where(vote => vote >= 0).ToArray();
            return votes.Length == 0 || votes.Count(vote => vote == key) * 3 >= votes.Length * 2;
        }

        static int MatchKey(double[] values, int profile, double margin)
        {
            double mean = values.Average();
            double strength = values.Sum(value => (value - mean) * (value - mean));
            if (strength < .001) return -1;
            int bestKey = -1;
            double best = -2, next = -2;
            for (int key = 0; key < 24; key++)
            {
                var weights = Profiles[profile + key / 12];
                var average = weights.Average();
                var norm = weights.Sum(weight => (weight - average) * (weight - average));
                double dot = 0;
                for (int i = 0; i < 12; i++) dot += (values[(i + key % 12) % 12] - mean) * (weights[i] - average);
                var score = dot / Math.Sqrt(strength * norm);
                if (score > best) { next = best; best = score; bestKey = key; }
                else next = Math.Max(next, score);
            }
            return best >= .56 && best - next >= margin ? bestKey : -1;
        }

        int? FindTempo(CancellationToken token)
        {
            double mean = onsets.Average();
            if (mean < .004) return null;
            var signal = onsets.Select(value => Math.Min(value, mean * 8) - mean).ToArray();
            var squared = signal.Sum(value => value * value);
            var peaks = new List<int>();
            int previous = -16;
            for (int i = 1; i < onsets.Count - 1; i++)
            {
                if (onsets[i] < mean * 2.5 || onsets[i] < onsets[i - 1] || onsets[i] <= onsets[i + 1]) continue;
                if (i - previous >= 12) { peaks.Add(i); previous = i; }
                else if (onsets[i] > onsets[previous]) { peaks[peaks.Count - 1] = i; previous = i; }
            }
            if (peaks.Count < 8 || squared <= 0) return null;
            const int minLag = 29, maxLag = 119;
            var correlations = new double[maxLag + 2];
            for (int lag = minLag - 1; lag <= maxLag + 1; lag++)
            {
                token.ThrowIfCancellationRequested();
                double sum = 0;
                for (int i = lag; i < signal.Length; i++) sum += signal[i] * signal[i - lag];
                correlations[lag] = sum / squared;
            }
            var candidates = Enumerable.Range(minLag, maxLag - minLag + 1).Where(lag =>
                correlations[lag] > correlations[lag - 1] && correlations[lag] >= correlations[lag + 1]).ToArray();
            if (candidates.Length == 0) return null;
            double max = candidates.Max(lag => correlations[lag]);
            if (max < .18) return null;
            // Independently check for recurring onset times folded over a tempo grid.
            var pulseSpan = (peaks.Last() - peaks[0]) * Hop / (double)SampleRate;
            var weights = peaks.Select(peak => Math.Pow(Math.Min(onsets[peak] / mean, 15), 3)).ToArray();
            var weightTotal = weights.Sum();
            const int stepsPerBpm = 4;
            int minTempo = 55 * stepsPerBpm, maxTempo = 220 * stepsPerBpm;
            var phaseScores = new double[maxTempo + 1];
            int bestTempo = 0;
            double best = 0;
            for (int index = minTempo; index <= maxTempo; index++)
            {
                token.ThrowIfCancellationRequested();
                var tempo = index / (double)stepsPerBpm;
                double step = 2 * Math.PI * tempo * Hop / (60.0 * SampleRate), x = 0, y = 0;
                for (int i = 0; i < peaks.Count; i++)
                {
                    x += weights[i] * Math.Cos(peaks[i] * step);
                    y += weights[i] * Math.Sin(peaks[i] * step);
                }
                var occupancy = Math.Min(1, peaks.Count / (pulseSpan * tempo / 60));
                var score = Math.Sqrt(x * x + y * y) / weightTotal * Math.Sqrt(occupancy);
                phaseScores[index] = score;
                if (score > best) { best = score; bestTempo = index; }
            }
            if (best < .24 || Enumerable.Range(minTempo, maxTempo - minTempo + 1).Any(tempo =>
                phaseScores[tempo] > best * .88 &&
                (Math.Abs(tempo * 2 - bestTempo) <= 6 || Math.Abs(tempo - bestTempo * 2) <= 6))) return null;
            foreach (var lag in candidates)
            {
                var center = correlations[lag];
                if (center < Math.Max(.18, max * .65)) continue;
                var left = correlations[lag - 1];
                var right = correlations[lag + 1];
                var refined = lag + .5 * (left - right) / (left - 2 * center + right);
                var bpm = 60.0 * SampleRate / (Hop * refined);
                var phaseTempo = bestTempo / (double)stepsPerBpm;
                // Autocorrelation may select half or double time. The phase score
                // has already rejected a similarly strong octave alternative.
                if (Math.Abs(bpm - phaseTempo) <= 2 ||
                    Math.Abs(bpm * 2 - phaseTempo) <= 4 || Math.Abs(bpm - phaseTempo * 2) <= 4)
                    return (int)Math.Round(phaseTempo);
            }
            return null;
        }
    }
}
