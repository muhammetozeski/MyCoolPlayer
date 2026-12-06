using System.Numerics;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>Snapshot of high-sensitivity real-time spectrum, peak hold, waveform, phase samples, and stereo VU levels.</summary>
public sealed class VisualizerFrame
{
    /// <summary>Normalized logarithmic spectrum band magnitudes in <c>0..1</c>.</summary>
    public required float[] Bands { get; set; }

    /// <summary>Peak-hold spectrum values matching <see cref="Bands"/>.</summary>
    public required float[] Peaks { get; set; }

    /// <summary>Downsampled mono oscilloscope waveform points.</summary>
    public required float[] Waveform { get; set; }

    /// <summary>Downsampled left-channel waveform points.</summary>
    public float[]? LeftWave { get; set; }

    /// <summary>Downsampled right-channel waveform points.</summary>
    public float[]? RightWave { get; set; }

    /// <summary>Optional high-resolution zero-crossing-aligned mono PCM samples for Phase Attractor and Polar Wave views.</summary>
    public float[]? PhaseSamples { get; set; }

    /// <summary>Optional high-resolution left-channel PCM samples aligned for Stereo XY phase projection.</summary>
    public float[]? PhaseLeftSamples { get; set; }

    /// <summary>Optional high-resolution right-channel PCM samples aligned for Stereo XY phase projection.</summary>
    public float[]? PhaseRightSamples { get; set; }

    /// <summary>Normalized left-channel RMS level in <c>0..1</c>.</summary>
    public float LeftRms { get; set; }

    /// <summary>Normalized right-channel RMS level in <c>0..1</c>.</summary>
    public float RightRms { get; set; }

    /// <summary>Smoothed stereo phase correlation coefficient in <c>-1..+1</c>.</summary>
    public float PhaseCorrelation { get; set; }

    /// <summary>Smoothed sub-bass beat energy in <c>0..1</c>.</summary>
    public float BeatEnergy { get; set; }

    /// <summary>True when live audio samples are actively flowing through the analyzer.</summary>
    public bool IsActive { get; set; }
}

/// <summary>
/// High-sensitivity real-time FFT spectrum, oscilloscope, and mathematical phase-space analyzer.
/// Taps live 48kHz stereo float PCM with zero heap allocations on both the audio callback and frame capture threads.
/// </summary>
public sealed class SpectrumAnalyzer
{
    const bool IsLogEnabled = true;
    const float SilentRestEpsilon = 5e-4f;
    /// <summary>Number of logarithmic frequency bands computed per frame.</summary>
    public const int BandCount = 64;

    /// <summary>Number of downsampled waveform points exposed for standard oscilloscope views.</summary>
    public const int WaveformPoints = 128;

    /// <summary>Number of contiguous high-resolution PCM samples exposed per frame for phase attractors and polar orbits.</summary>
    public const int PhaseSamplePoints = 512;

    /// <summary>Minimum ring-buffer capacity retained for lock-free high-resolution phase-space reads.</summary>
    public const int MinPhaseRingCapacity = 2048;

    readonly int _fftSize;
    readonly int _fftBits;
    readonly int _ringSize;
    readonly int _ringMask;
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
    readonly float[] _outPhaseMono = new float[PhaseSamplePoints];
    readonly float[] _outPhaseLeft = new float[PhaseSamplePoints];
    readonly float[] _outPhaseRight = new float[PhaseSamplePoints];
    readonly float[] _scratchPhaseWindow = new float[PhaseSamplePoints * 2];
    float _phaseCorrSmooth;
    readonly int[] _bandBinStart = new int[BandCount];
    readonly int[] _bandBinEnd = new int[BandCount];
    readonly float[] _bandWeight = new float[BandCount];
    readonly VisualizerFrame _reusableFrame;

    int _writeIndex;
    int _samplesSinceRead;
    volatile bool _isSilentRest = true;
    float _rmsLeft;
    float _rmsRight;
    float _beatSmooth;

    /// <summary>True when playback is inactive and all smoothed bands, peaks, and waveforms have decayed to zero.</summary>
    public bool IsSilentRest => _isSilentRest && Volatile.Read(ref _samplesSinceRead) == 0;

    /// <summary>Initializes the FFT spectrum and phase-space ring analyzer.</summary>
    /// <param name="fftSize">Power-of-two FFT window size in samples.</param>
    /// <param name="sampleRate">Audio stream sample rate in hertz.</param>
    public SpectrumAnalyzer(int fftSize = AppConstants.VisualizerFftSize, int sampleRate = AppConstants.MasterSampleRate)
    {
        _fftSize = fftSize;
        _fftBits = (int)Math.Log2(fftSize);
        _ringSize = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(fftSize, MinPhaseRingCapacity));
        _ringMask = _ringSize - 1;
        _ringMono = new float[_ringSize];
        _ringLeft = new float[_ringSize];
        _ringRight = new float[_ringSize];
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

        _reusableFrame = new VisualizerFrame
        {
            Bands = _outBands,
            Peaks = _outPeaks,
            Waveform = _outWave
        };
        Log($"SpectrumAnalyzer initialized; fftSize={_fftSize}; ringSize={_ringSize}; sampleRate={sampleRate}", isRun: IsLogEnabled);
    }

    #region Audio Callback Ingestion & Lock-Free Phase Reads

    /// <summary>Ingests interleaved stereo PCM samples directly from the audio callback thread with zero allocations.</summary>
    /// <param name="buffer">Interleaved stereo sample buffer.</param>
    /// <param name="offset">Starting element index inside <paramref name="buffer"/>.</param>
    /// <param name="count">Number of interleaved float elements to read.</param>
    public void PushInterleavedStereo(float[] buffer, int offset, int count)
    {
        int mask = _ringMask;
        int wi = Volatile.Read(ref _writeIndex);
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

        Volatile.Write(ref _writeIndex, wi);
        if (frames > 0)
        {
            float instL = MathF.Sqrt(sumL / frames);
            float instR = MathF.Sqrt(sumR / frames);
            _rmsLeft = _rmsLeft * 0.55f + instL * 0.45f;
            _rmsRight = _rmsRight * 0.55f + instR * 0.45f;
            _isSilentRest = false;
        }
        Interlocked.Add(ref _samplesSinceRead, frames);
    }

    /// <summary>
    /// Copies the most recent chronological mono, left, and right PCM samples into caller-owned spans
    /// without mutating or allocating ring state. Empty destination spans are skipped cleanly.
    /// </summary>
    /// <param name="monoDst">Optional destination span for recent mono PCM samples.</param>
    /// <param name="leftDst">Optional destination span for recent left-channel PCM samples.</param>
    /// <param name="rightDst">Optional destination span for recent right-channel PCM samples.</param>
    /// <returns>Number of samples copied into the primary populated span.</returns>
    public int CopyPhaseAttractorSamples(Span<float> monoDst, Span<float> leftDst, Span<float> rightDst)
    {
        int snapshotIdx = Volatile.Read(ref _writeIndex);
        int mask = _ringMask;
        int copied = 0;

        if (!monoDst.IsEmpty)
        {
            int count = Math.Min(monoDst.Length, _ringSize);
            int start = (snapshotIdx - count) & mask;
            for (int i = 0; i < count; i++)
                monoDst[i] = _ringMono[(start + i) & mask];
            copied = count;
        }

        if (!leftDst.IsEmpty)
        {
            int count = Math.Min(leftDst.Length, _ringSize);
            int start = (snapshotIdx - count) & mask;
            for (int i = 0; i < count; i++)
                leftDst[i] = _ringLeft[(start + i) & mask];
            if (copied == 0) copied = count;
        }

        if (!rightDst.IsEmpty)
        {
            int count = Math.Min(rightDst.Length, _ringSize);
            int start = (snapshotIdx - count) & mask;
            for (int i = 0; i < count; i++)
                rightDst[i] = _ringRight[(start + i) & mask];
            if (copied == 0) copied = count;
        }

        return copied;
    }

    /// <summary>
    /// Locates the freshest hysteresis-armed rising-edge zero crossing inside <paramref name="samples"/>
    /// that leaves at least <paramref name="windowLength"/> samples for stable oscilloscope rendering.
    /// </summary>
    /// <param name="samples">Chronological mono PCM sample span.</param>
    /// <param name="windowLength">Required sample count starting at the returned trigger index.</param>
    /// <returns>Zero-based trigger offset in <c>0..(samples.Length - windowLength)</c>, or <c>0</c> if no edge is found.</returns>
    public static int FindRisingZeroCrossing(ReadOnlySpan<float> samples, int windowLength)
    {
        if (samples.IsEmpty || windowLength <= 0 || samples.Length <= windowLength)
            return 0;

        int maxStart = samples.Length - windowLength;
        float peak = 0f;
        double sum = 0.0;
        for (int i = 0; i <= maxStart; i++)
        {
            float sample = samples[i];
            float abs = MathF.Abs(sample);
            if (abs > peak) peak = abs;
            sum += sample;
        }

        if (peak < 1e-5f)
            return 0;

        float hysteresis = MathF.Max(0.004f, peak * 0.06f);
        bool armed = false;
        int bestIndex = -1;

        for (int i = 0; i <= maxStart; i++)
        {
            float current = samples[i];
            if (current <= -hysteresis)
            {
                armed = true;
            }
            else if (armed && i > 0 && samples[i - 1] <= 0f && current > 0f)
            {
                bestIndex = i;
                armed = false;
            }
        }

        if (bestIndex >= 0)
            return bestIndex;

        float mean = (float)(sum / (maxStart + 1));
        for (int i = maxStart; i >= 1; i--)
        {
            if (samples[i - 1] <= mean && samples[i] > mean)
                return i;
        }

        return 0;
    }

    /// <summary>Zeroes the live ring buffers cleanly on stop or track reset.</summary>
    public void Clear()
    {
        Array.Clear(_ringMono);
        Array.Clear(_ringLeft);
        Array.Clear(_ringRight);
        _rmsLeft = 0f;
        _rmsRight = 0f;
        Interlocked.Exchange(ref _samplesSinceRead, 0);
    }

    #endregion

    #region Frame Capture & FFT

    /// <summary>Computes the next ultra-sensitive visualizer frame with zero heap allocations.</summary>
    /// <param name="sensitivity">Perceptual gain multiplier applied to spectrum bands and VU meters.</param>
    /// <param name="isPlaying">True while audio playback is active; false triggers smooth visual falloff to idle rest.</param>
    /// <param name="includeStereoPhase">True to populate high-resolution 512-sample <see cref="VisualizerFrame.PhaseLeftSamples"/> and <see cref="VisualizerFrame.PhaseRightSamples"/>.</param>
    /// <param name="includeStereoWave">True to include 128-point <see cref="VisualizerFrame.LeftWave"/> and <see cref="VisualizerFrame.RightWave"/> arrays in the returned snapshot.</param>
    /// <param name="includePhaseSamples">True to compute zero-crossing-aligned 512-point <see cref="VisualizerFrame.PhaseSamples"/>.</param>
    /// <returns>Reusable zero-allocation snapshot carrying bands, peaks, waveforms, phase samples, and stereo energy.</returns>
    public VisualizerFrame CaptureFrame(
        float sensitivity = 1.65f,
        bool isPlaying = true,
        bool includeStereoPhase = false,
        bool includeStereoWave = true,
        bool includePhaseSamples = true)
    {
        int mask = _ringMask;
        int snapshotIdx = Volatile.Read(ref _writeIndex);
        int newSamples = Interlocked.Exchange(ref _samplesSinceRead, 0);

        if (!isPlaying && newSamples == 0)
        {
            float maxEnergy = 0f;
            for (int b = 0; b < BandCount; b++)
            {
                _smoothedBands[b] *= 0.80f;
                _peakHold[b] = MathF.Max(0f, _peakHold[b] - 0.025f);
                if (_smoothedBands[b] < SilentRestEpsilon) _smoothedBands[b] = 0f;
                if (_peakHold[b] < SilentRestEpsilon) _peakHold[b] = 0f;
                _outBands[b] = _smoothedBands[b];
                _outPeaks[b] = _peakHold[b];
                if (_smoothedBands[b] > maxEnergy) maxEnergy = _smoothedBands[b];
                if (_peakHold[b] > maxEnergy) maxEnergy = _peakHold[b];
            }
            for (int i = 0; i < WaveformPoints; i++)
            {
                _outWave[i] *= 0.72f;
                _outLeft[i] *= 0.72f;
                _outRight[i] *= 0.72f;
                if (MathF.Abs(_outWave[i]) < SilentRestEpsilon) _outWave[i] = 0f;
                if (MathF.Abs(_outLeft[i]) < SilentRestEpsilon) _outLeft[i] = 0f;
                if (MathF.Abs(_outRight[i]) < SilentRestEpsilon) _outRight[i] = 0f;
                float absW = MathF.Abs(_outWave[i]);
                if (absW > maxEnergy) maxEnergy = absW;
            }
            if (includePhaseSamples || includeStereoPhase)
            {
                for (int i = 0; i < PhaseSamplePoints; i++)
                {
                    _outPhaseMono[i] *= 0.72f;
                    if (MathF.Abs(_outPhaseMono[i]) < SilentRestEpsilon) _outPhaseMono[i] = 0f;
                    if (includeStereoPhase)
                    {
                        _outPhaseLeft[i] *= 0.72f;
                        _outPhaseRight[i] *= 0.72f;
                        if (MathF.Abs(_outPhaseLeft[i]) < SilentRestEpsilon) _outPhaseLeft[i] = 0f;
                        if (MathF.Abs(_outPhaseRight[i]) < SilentRestEpsilon) _outPhaseRight[i] = 0f;
                    }
                }
            }
            _rmsLeft *= 0.78f;
            _rmsRight *= 0.78f;
            _beatSmooth *= 0.80f;
            _phaseCorrSmooth *= 0.85f;
            if (_rmsLeft < SilentRestEpsilon) _rmsLeft = 0f;
            if (_rmsRight < SilentRestEpsilon) _rmsRight = 0f;
            if (_beatSmooth < SilentRestEpsilon) _beatSmooth = 0f;
            if (MathF.Abs(_phaseCorrSmooth) < SilentRestEpsilon) _phaseCorrSmooth = 0f;

            if (_rmsLeft > maxEnergy) maxEnergy = _rmsLeft;
            if (_rmsRight > maxEnergy) maxEnergy = _rmsRight;
            _isSilentRest = maxEnergy <= SilentRestEpsilon;

            _reusableFrame.LeftWave = includeStereoWave ? _outLeft : null;
            _reusableFrame.RightWave = includeStereoWave ? _outRight : null;
            _reusableFrame.PhaseSamples = includePhaseSamples ? _outPhaseMono : null;
            _reusableFrame.PhaseLeftSamples = includeStereoPhase ? _outPhaseLeft : null;
            _reusableFrame.PhaseRightSamples = includeStereoPhase ? _outPhaseRight : null;
            _reusableFrame.LeftRms = _rmsLeft;
            _reusableFrame.RightRms = _rmsRight;
            _reusableFrame.PhaseCorrelation = _phaseCorrSmooth;
            _reusableFrame.BeatEnergy = _beatSmooth;
            _reusableFrame.IsActive = false;
            return _reusableFrame;
        }

        _isSilentRest = false;

        // Copy circular buffer in chronological order with Hann window
        int fftStart = (snapshotIdx - _fftSize) & mask;
        for (int i = 0; i < _fftSize; i++)
        {
            float sample = _ringMono[(fftStart + i) & mask];
            _real[i] = sample * _window[i];
            _imag[i] = 0.0;
        }

        // Capture live mono + L/R waveform (last 512 samples downsampled to 128 crisp points) & stereo phase correlation
        int waveSpan = Math.Min(512, _ringSize);
        int waveStart = (snapshotIdx - waveSpan) & mask;
        float waveGain = MathF.Min(sensitivity, 2.5f);
        double dotLR = 0.0, energyL = 0.0, energyR = 0.0;
        for (int i = 0; i < WaveformPoints; i++)
        {
            int idx = (waveStart + (i * waveSpan / WaveformPoints)) & mask;
            float l = _ringLeft[idx];
            float r = _ringRight[idx];
            _outWave[i] = Math.Clamp(_ringMono[idx] * waveGain, -1f, 1f);
            if (includeStereoWave)
            {
                _outLeft[i] = Math.Clamp(l * waveGain, -1f, 1f);
                _outRight[i] = Math.Clamp(r * waveGain, -1f, 1f);
            }
            dotLR += l * r;
            energyL += l * l;
            energyR += r * r;
        }
        double denom = Math.Sqrt(energyL * energyR);
        float instCorr = denom > 1e-8 ? (float)Math.Clamp(dotLR / denom, -1.0, 1.0) : 0f;
        _phaseCorrSmooth = _phaseCorrSmooth * 0.75f + instCorr * 0.25f;

        if (includePhaseSamples || includeStereoPhase)
        {
            // Capture unclipped high-resolution zero-crossing-aligned 512-sample slice for mathematical phase/polar views
            int phaseSearchLen = Math.Min(_scratchPhaseWindow.Length, _ringSize);
            int phaseSearchStart = (snapshotIdx - phaseSearchLen) & mask;
            for (int i = 0; i < phaseSearchLen; i++)
                _scratchPhaseWindow[i] = _ringMono[(phaseSearchStart + i) & mask];

            int triggerOffset = FindRisingZeroCrossing(_scratchPhaseWindow.AsSpan(0, phaseSearchLen), PhaseSamplePoints);
            int phaseAlignedStart = (phaseSearchStart + triggerOffset) & mask;
            for (int i = 0; i < PhaseSamplePoints; i++)
            {
                int idx = (phaseAlignedStart + i) & mask;
                _outPhaseMono[i] = Math.Clamp(_ringMono[idx], -1f, 1f);
                if (includeStereoPhase)
                {
                    _outPhaseLeft[i] = Math.Clamp(_ringLeft[idx], -1f, 1f);
                    _outPhaseRight[i] = Math.Clamp(_ringRight[idx], -1f, 1f);
                }
            }
        }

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

        _reusableFrame.LeftWave = includeStereoWave ? _outLeft : null;
        _reusableFrame.RightWave = includeStereoWave ? _outRight : null;
        _reusableFrame.PhaseSamples = includePhaseSamples ? _outPhaseMono : null;
        _reusableFrame.PhaseLeftSamples = includeStereoPhase ? _outPhaseLeft : null;
        _reusableFrame.PhaseRightSamples = includeStereoPhase ? _outPhaseRight : null;
        _reusableFrame.LeftRms = Math.Clamp(_rmsLeft * 2.2f * sensitivity, 0f, 1f);
        _reusableFrame.RightRms = Math.Clamp(_rmsRight * 2.2f * sensitivity, 0f, 1f);
        _reusableFrame.PhaseCorrelation = _phaseCorrSmooth;
        _reusableFrame.BeatEnergy = _beatSmooth;
        _reusableFrame.IsActive = true;
        return _reusableFrame;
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

    #endregion
}
