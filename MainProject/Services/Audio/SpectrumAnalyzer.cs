using System.Numerics;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>Snapshot of high-sensitivity real-time spectrum, peak hold, waveform, and stereo VU levels.</summary>
public sealed class VisualizerFrame
{
    public required float[] Bands { get; init; }
    public required float[] Peaks { get; init; }
    public required float[] Waveform { get; init; }
    public float[]? LeftWave { get; init; }
    public float[]? RightWave { get; init; }
    public float LeftRms { get; init; }
    public float RightRms { get; init; }
    public float PhaseCorrelation { get; init; }
    public float BeatEnergy { get; init; }
    public bool IsActive { get; init; }
}

/// <summary>
/// High-sensitivity real-time FFT spectrum &amp; oscilloscope analyzer.
/// Taps live 48kHz stereo float PCM with zero heap allocations on the audio callback thread.
/// </summary>
public sealed class SpectrumAnalyzer
{
    public const int BandCount = 64;
    public const int WaveformPoints = 128;

    readonly int _fftSize;
    readonly int _fftBits;
    readonly float[] _ringMono;
    readonly float[] _ringLeft;
    readonly float[] _ringRight;
    readonly float[] _window;
    readonly double[] _real;
    readonly double[] _imag;
    readonly float[] _smoothedBands = new float[BandCount];
    readonly float[] _peakHold = new float[BandCount];
    readonly float[] _peakVelocity = new float[BandCount];
    readonly float[] _outBands = new float[BandCount];
    readonly float[] _outPeaks = new float[BandCount];
    readonly float[] _outWave = new float[WaveformPoints];
    readonly float[] _outLeft = new float[WaveformPoints];
    readonly float[] _outRight = new float[WaveformPoints];
    float _phaseCorrSmooth;
    readonly int[] _bandBinStart = new int[BandCount];
    readonly int[] _bandBinEnd = new int[BandCount];
    readonly float[] _bandWeight = new float[BandCount];

    int _writeIndex;
    volatile int _samplesSinceRead;
    float _rmsLeft;
    float _rmsRight;
    float _beatSmooth;

    public SpectrumAnalyzer(int fftSize = AppConstants.VisualizerFftSize, int sampleRate = AppConstants.MasterSampleRate)
    {
        _fftSize = fftSize;
        _fftBits = (int)Math.Log2(fftSize);
        _ringMono = new float[fftSize];
        _ringLeft = new float[fftSize];
        _ringRight = new float[fftSize];
        _window = new float[fftSize];
        _real = new double[fftSize];
        _imag = new double[fftSize];

        // Hann window for crisp spectral leakage suppression
        for (int i = 0; i < fftSize; i++)
            _window[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (fftSize - 1)));

        // Logarithmic band mapping from 24 Hz to 19500 Hz with perceptual HF tilt boost
        double minFreq = 24.0;
        double maxFreq = Math.Min(19500.0, sampleRate * 0.48);
        double binHz = (double)sampleRate / fftSize;
        int halfBins = fftSize / 2;

        for (int b = 0; b < BandCount; b++)
        {
            double f0 = minFreq * Math.Pow(maxFreq / minFreq, (double)b / BandCount);
            double f1 = minFreq * Math.Pow(maxFreq / minFreq, (double)(b + 1) / BandCount);
            int s = Math.Clamp((int)Math.Floor(f0 / binHz), 1, halfBins - 1);
            int e = Math.Clamp((int)Math.Ceiling(f1 / binHz), s + 1, halfBins);
            _bandBinStart[b] = s;
            _bandBinEnd[b] = e;
            // Subtle pink-noise / treble compensation so highs are just as vivid as bass
            double t = (double)b / (BandCount - 1);
            _bandWeight[b] = (float)(0.85 + t * 2.15);
        }
    }

    /// <summary>Called directly from the audio callback thread. Strictly allocation-free.</summary>
    public void PushInterleavedStereo(float[] buffer, int offset, int count)
    {
        int mask = _fftSize - 1;
        int wi = _writeIndex;
        float sumL = 0f, sumR = 0f;
        int frames = count / 2;

        for (int i = 0; i < count - 1; i += 2)
        {
            float l = buffer[offset + i];
            float r = buffer[offset + i + 1];
            _ringLeft[wi] = l;
            _ringRight[wi] = r;
            _ringMono[wi] = (l + r) * 0.5f;
            wi = (wi + 1) & mask;
            sumL += l * l;
            sumR += r * r;
        }

        _writeIndex = wi;
        if (frames > 0)
        {
            float instL = MathF.Sqrt(sumL / frames);
            float instR = MathF.Sqrt(sumR / frames);
            _rmsLeft = _rmsLeft * 0.55f + instL * 0.45f;
            _rmsRight = _rmsRight * 0.55f + instR * 0.45f;
        }
        Interlocked.Add(ref _samplesSinceRead, frames);
    }

    /// <summary>Zeroes the live buffers cleanly on stop/pause decay.</summary>
    public void Clear()
    {
        Array.Clear(_ringMono);
        Array.Clear(_ringLeft);
        Array.Clear(_ringRight);
        _rmsLeft = 0f;
        _rmsRight = 0f;
        Interlocked.Exchange(ref _samplesSinceRead, 0);
    }

    /// <summary>Computes the next ultra-sensitive visualizer frame for the 60fps canvas renderer.</summary>
    public VisualizerFrame CaptureFrame(float sensitivity = 1.65f, bool isPlaying = true)
    {
        int mask = _fftSize - 1;
        int snapshotIdx = _writeIndex;
        int newSamples = Interlocked.Exchange(ref _samplesSinceRead, 0);

        if (!isPlaying && newSamples == 0)
        {
            // Smooth graceful falloff when paused/stopped
            for (int b = 0; b < BandCount; b++)
            {
                _smoothedBands[b] *= 0.80f;
                _peakHold[b] = MathF.Max(0f, _peakHold[b] - 0.025f);
                _outBands[b] = _smoothedBands[b];
                _outPeaks[b] = _peakHold[b];
            }
            for (int i = 0; i < WaveformPoints; i++)
            {
                _outWave[i] *= 0.72f;
                _outLeft[i] *= 0.72f;
                _outRight[i] *= 0.72f;
            }
            _rmsLeft *= 0.78f;
            _rmsRight *= 0.78f;
            _beatSmooth *= 0.80f;
            _phaseCorrSmooth *= 0.85f;

            return new VisualizerFrame
            {
                Bands = _outBands,
                Peaks = _outPeaks,
                Waveform = _outWave,
                LeftWave = _outLeft,
                RightWave = _outRight,
                LeftRms = _rmsLeft,
                RightRms = _rmsRight,
                PhaseCorrelation = _phaseCorrSmooth,
                BeatEnergy = _beatSmooth,
                IsActive = false
            };
        }

        // Copy circular buffer in chronological order with Hann window
        for (int i = 0; i < _fftSize; i++)
        {
            float sample = _ringMono[(snapshotIdx + i) & mask];
            _real[i] = sample * _window[i];
            _imag[i] = 0.0;
        }

        // Capture live mono + L/R waveform (last 512 samples downsampled to 128 crisp points) & stereo phase correlation
        int waveSpan = Math.Min(512, _fftSize);
        int waveStart = (snapshotIdx - waveSpan) & mask;
        float waveGain = MathF.Min(sensitivity, 2.5f);
        double dotLR = 0.0, energyL = 0.0, energyR = 0.0;
        for (int i = 0; i < WaveformPoints; i++)
        {
            int idx = (waveStart + (i * waveSpan / WaveformPoints)) & mask;
            float l = _ringLeft[idx];
            float r = _ringRight[idx];
            _outWave[i] = Math.Clamp(_ringMono[idx] * waveGain, -1f, 1f);
            _outLeft[i] = Math.Clamp(l * waveGain, -1f, 1f);
            _outRight[i] = Math.Clamp(r * waveGain, -1f, 1f);
            dotLR += l * r;
            energyL += l * l;
            energyR += r * r;
        }
        double denom = Math.Sqrt(energyL * energyR);
        float instCorr = denom > 1e-8 ? (float)Math.Clamp(dotLR / denom, -1.0, 1.0) : 0f;
        _phaseCorrSmooth = _phaseCorrSmooth * 0.75f + instCorr * 0.25f;

        ComputeFft(_real, _imag, _fftSize, _fftBits);

        float scale = 2.0f / _fftSize;
        float subBassSum = 0f;

        for (int b = 0; b < BandCount; b++)
        {
            int s = _bandBinStart[b];
            int e = _bandBinEnd[b];
            double peakMag = 0.0;
            double avgMag = 0.0;
            int count = e - s;
            for (int k = s; k < e; k++)
            {
                double mag = Math.Sqrt(_real[k] * _real[k] + _imag[k] * _imag[k]) * scale;
                if (mag > peakMag) peakMag = mag;
                avgMag += mag;
            }
            avgMag /= Math.Max(1, count);
            double combined = peakMag * 0.68 + avgMag * 0.32;

            // High-sensitivity dB curve: catches even quiet -68 dB nuances while staying crisp at 0 dB
            double db = 20.0 * Math.Log10(combined * _bandWeight[b] * sensitivity + 1e-7);
            float normalized = (float)Math.Clamp((db + 66.0) / 62.0, 0.0, 1.0);
            // Gentle power shaping for vivid transient snap
            normalized = MathF.Pow(normalized, 1.15f);

            // Fast attack (instant transient pop), crisp musical decay
            float prev = _smoothedBands[b];
            float next = normalized > prev
                ? prev + (normalized - prev) * 0.78f
                : prev * 0.74f + normalized * 0.26f;

            _smoothedBands[b] = next;
            _outBands[b] = next;

            // Peak hold with gravity acceleration
            if (next >= _peakHold[b])
            {
                _peakHold[b] = next;
                _peakVelocity[b] = 0.002f;
            }
            else
            {
                _peakHold[b] = MathF.Max(next, _peakHold[b] - _peakVelocity[b]);
                _peakVelocity[b] = MathF.Min(0.032f, _peakVelocity[b] * 1.14f);
            }
            _outPeaks[b] = _peakHold[b];

            if (b < 8) subBassSum += next;
        }

        float beatInstant = subBassSum / 8f;
        _beatSmooth = beatInstant > _beatSmooth
            ? _beatSmooth * 0.35f + beatInstant * 0.65f
            : _beatSmooth * 0.85f + beatInstant * 0.15f;

        return new VisualizerFrame
        {
            Bands = _outBands,
            Peaks = _outPeaks,
            Waveform = _outWave,
            LeftWave = _outLeft,
            RightWave = _outRight,
            LeftRms = Math.Clamp(_rmsLeft * 2.2f * sensitivity, 0f, 1f),
            RightRms = Math.Clamp(_rmsRight * 2.2f * sensitivity, 0f, 1f),
            PhaseCorrelation = _phaseCorrSmooth,
            BeatEnergy = _beatSmooth,
            IsActive = true
        };
    }

    static void ComputeFft(double[] real, double[] imag, int n, int bits)
    {
        // Bit-reversal permutation
        for (int i = 0; i < n; i++)
        {
            int j = ReverseBits(i, bits);
            if (j > i)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imag[i], imag[j]) = (imag[j], imag[i]);
            }
        }

        // Butterfly stages
        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2.0 * Math.PI / len;
            double wLenR = Math.Cos(angle);
            double wLenI = Math.Sin(angle);
            int half = len >> 1;

            for (int i = 0; i < n; i += len)
            {
                double wR = 1.0;
                double wI = 0.0;
                for (int j = 0; j < half; j++)
                {
                    int u = i + j;
                    int v = u + half;
                    double tR = real[v] * wR - imag[v] * wI;
                    double tI = real[v] * wI + imag[v] * wR;
                    real[v] = real[u] - tR;
                    imag[v] = imag[u] - tI;
                    real[u] += tR;
                    imag[u] += tI;

                    double nextWR = wR * wLenR - wI * wLenI;
                    wI = wR * wLenI + wI * wLenR;
                    wR = nextWR;
                }
            }
        }
    }

    static int ReverseBits(int value, int bitCount)
    {
        int reversed = 0;
        for (int i = 0; i < bitCount; i++)
        {
            reversed = (reversed << 1) | (value & 1);
            value >>= 1;
        }
        return reversed;
    }
}
