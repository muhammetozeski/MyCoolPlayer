using System.Globalization;
using System.Text.Json;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Infrastructure;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>
/// Real-time zero-allocation 48 kHz stereo psychoacoustic and spatial audio enhancer chain.
/// Implements 7 independent studio-grade processing stages:
/// 1) Psychoacoustic Sub-Bass harmonic synthesis (missing-fundamental 2nd/3rd harmonics),
/// 2) Dynamic High-Frequency Clarity exciter + air shelf,
/// 3) Phase-safe 3D Stage (>180 Hz Side widening + asymmetric early reflections + BS2B 700 Hz crossfeed),
/// 4) Mid-channel Vocal &amp; Dialogue Presence Focus,
/// 5) K-weighted Dynamic Leveler (Night mode AGC) + ISO 226 low-volume loudness contour,
/// 6) Asymmetric even-harmonic Warmth saturation + 8 Hz DC blocker,
/// 7) 4-line Householder FDN Acoustic Ambience.
/// </summary>
public sealed class StudioAudioEnhancerDsp
{
    const bool IsLogEnabled = true;

    public const string PresetOff = "Off";
    public const string PresetCinema = "Cinema";
    public const string PresetMusicStage = "MusicStage";
    public const string PresetHeadphone3D = "Headphone3D";
    public const string PresetNight = "Night";
    public const string PresetClearVocal = "ClearVocal";
    public const string PresetDeepBass = "DeepBass";
    public const string PresetWarmAnalog = "WarmAnalog";

    /// <summary>Ordered built-in sound enhancement profile identifiers.</summary>
    public static readonly IReadOnlyList<string> BuiltInPresets =
    [
        PresetOff,
        PresetCinema,
        PresetMusicStage,
        PresetHeadphone3D,
        PresetNight,
        PresetClearVocal,
        PresetDeepBass,
        PresetWarmAnalog
    ];

    readonly int _sampleRate;
    readonly Lock _stateLock = new();

    // Smooth parameter targets and current values (30 ms one-pole smoothing for click-free adjustments)
    readonly float _paramSmoothCoeff;
    volatile bool _enabled;
    string _activePreset = PresetOff;

    float _targetSubBass;
    float _targetClarity;
    float _targetSpatial;
    float _targetVocalFocus;
    float _targetDynamicLeveler;
    float _targetWarmth;
    float _targetAmbience;

    float _curSubBass;
    float _curClarity;
    float _curSpatial;
    float _curVocalFocus;
    float _curDynamicLeveler;
    float _curWarmth;
    float _curAmbience;

    // 1) Sub-Bass LR4 (two cascaded Butterworth 2nd-order LP @ 78 Hz) + band-pass @ 145 Hz + envelope follower
    SimpleBiquad _subLp1;
    SimpleBiquad _subLp2;
    SimpleBiquad _subHarmBp;
    float _subEnv;
    readonly float _subAtkCoeff;
    readonly float _subRelCoeff;

    // 2) Clarity 3 kHz HP + 4.5 kHz harmonic HP + 9.5 kHz air shelf (L/R)
    SimpleBiquad _clarHpL;
    SimpleBiquad _clarHpR;
    SimpleBiquad _clarOutHpL;
    SimpleBiquad _clarOutHpR;
    SimpleBiquad _airShelfL;
    SimpleBiquad _airShelfR;
    float _clarEnvL;
    float _clarEnvR;

    // 3) 3D Stage (>180 Hz Side split + asymmetric early reflection delay ring + BS2B 700 Hz 0.28 ms crossfeed)
    float _sideLpL;
    float _sideLpR;
    readonly float _sideSplitCoeff;
    readonly float[] _earlyDelayL;
    readonly float[] _earlyDelayR;
    int _earlyWritePos;
    readonly int[] _tapSamplesL;
    readonly int[] _tapSamplesR;
    float _earlyLpStateL;
    float _earlyLpStateR;
    readonly float _earlyLpCoeff;
    float _bs2bLpL;
    float _bs2bLpR;
    readonly float _bs2bLpCoeff;
    readonly float[] _bs2bDelayL;
    readonly float[] _bs2bDelayR;
    int _bs2bWritePos;
    readonly int _bs2bDelaySamples;

    // 4) Vocal Focus Mid 2.4 kHz peaking filter
    SimpleBiquad _vocalMidPeak;
    float _lastVocalPeakDb;

    // 5) Dynamic Leveler (120 Hz HP mean-square detector + AGC gain + 90 Hz / 9 kHz loudness shelves)
    float _lvlHpPrevIn;
    float _lvlHpPrevOut;
    readonly float _lvlHpAlpha;
    float _lvlRmsSq;
    readonly float _lvlRmsCoeff;
    float _lvlGainLinear = 1f;
    readonly float _lvlFastAtkCoeff;
    readonly float _lvlNormalAtkCoeff;
    readonly float _lvlRelCoeff;
    SimpleBiquad _loudLowShelfL;
    SimpleBiquad _loudLowShelfR;
    SimpleBiquad _loudHighShelfL;
    SimpleBiquad _loudHighShelfR;
    float _lastLoudnessBoostDb;

    // 6) Warmth asymmetric saturation + 8 Hz DC blocker
    float _dcPrevInL;
    float _dcPrevOutL;
    float _dcPrevInR;
    float _dcPrevOutR;
    readonly float _dcPole;

    // 7) 4-Line Householder FDN Ambience
    readonly float[] _fdn0;
    readonly float[] _fdn1;
    readonly float[] _fdn2;
    readonly float[] _fdn3;
    int _fdnIdx0;
    int _fdnIdx1;
    int _fdnIdx2;
    int _fdnIdx3;
    float _fdnDamp0;
    float _fdnDamp1;
    float _fdnDamp2;
    float _fdnDamp3;
    float _ambInHpPrevIn;
    float _ambInHpPrevOut;
    readonly float _ambInHpAlpha;
    readonly float _fdnDampCoeff;

    /// <summary>Raised whenever enhancer state, profile, or module sliders change.</summary>
    public event Action? Changed;

    /// <summary>Initializes the zero-allocation audio enhancer DSP engine at <paramref name="sampleRate"/> Hz.</summary>
    /// <param name="sampleRate">Audio pipeline sample rate in Hz (default 48000).</param>
    public StudioAudioEnhancerDsp(int sampleRate = AppConstants.MasterSampleRate)
    {
        _sampleRate = Math.Max(8000, sampleRate);
        _paramSmoothCoeff = OnePoleCoeff(_sampleRate, 0.030f);

        // Sub-bass coefficients
        _subLp1 = SimpleBiquad.CreateLowPass(_sampleRate, 78f, 0.7071f);
        _subLp2 = SimpleBiquad.CreateLowPass(_sampleRate, 78f, 0.7071f);
        _subHarmBp = SimpleBiquad.CreateBandPass(_sampleRate, 155f, 0.85f);
        _subAtkCoeff = OnePoleCoeff(_sampleRate, 0.0025f);
        _subRelCoeff = OnePoleCoeff(_sampleRate, 0.065f);

        // Clarity coefficients
        _clarHpL = SimpleBiquad.CreateHighPass(_sampleRate, 3100f, 0.7071f);
        _clarHpR = SimpleBiquad.CreateHighPass(_sampleRate, 3100f, 0.7071f);
        _clarOutHpL = SimpleBiquad.CreateHighPass(_sampleRate, 4600f, 0.7071f);
        _clarOutHpR = SimpleBiquad.CreateHighPass(_sampleRate, 4600f, 0.7071f);
        _airShelfL = SimpleBiquad.CreateHighShelf(_sampleRate, 9500f, 4.5f);
        _airShelfR = SimpleBiquad.CreateHighShelf(_sampleRate, 9500f, 4.5f);

        // 3D Stage & BS2B buffers
        _sideSplitCoeff = OnePoleLpAlpha(_sampleRate, 180f);
        int maxEarlySamples = (int)(_sampleRate * 0.035f) + 16;
        _earlyDelayL = new float[maxEarlySamples];
        _earlyDelayR = new float[maxEarlySamples];
        _tapSamplesL =
        [
            MsToSamples(5.3f),
            MsToSamples(11.7f),
            MsToSamples(17.9f),
            MsToSamples(24.1f)
        ];
        _tapSamplesR =
        [
            MsToSamples(6.7f),
            MsToSamples(13.1f),
            MsToSamples(19.7f),
            MsToSamples(26.3f)
        ];
        _earlyLpCoeff = OnePoleLpAlpha(_sampleRate, 5400f);
        _bs2bLpCoeff = OnePoleLpAlpha(_sampleRate, 700f);
        _bs2bDelaySamples = Math.Max(1, (int)MathF.Round(_sampleRate * 0.00028f));
        _bs2bDelayL = new float[_bs2bDelaySamples + 4];
        _bs2bDelayR = new float[_bs2bDelaySamples + 4];

        // Vocal Focus initial filter
        _vocalMidPeak = SimpleBiquad.CreatePeaking(_sampleRate, 2400f, 1.15f, 0f);

        // Dynamic Leveler & Loudness Contour
        _lvlHpAlpha = OnePoleHpAlpha(_sampleRate, 120f);
        _lvlRmsCoeff = OnePoleCoeff(_sampleRate, 0.350f);
        _lvlFastAtkCoeff = OnePoleCoeff(_sampleRate, 0.045f);
        _lvlNormalAtkCoeff = OnePoleCoeff(_sampleRate, 0.260f);
        _lvlRelCoeff = OnePoleCoeff(_sampleRate, 1.800f);
        _loudLowShelfL = SimpleBiquad.CreateLowShelf(_sampleRate, 90f, 0f);
        _loudLowShelfR = SimpleBiquad.CreateLowShelf(_sampleRate, 90f, 0f);
        _loudHighShelfL = SimpleBiquad.CreateHighShelf(_sampleRate, 9000f, 0f);
        _loudHighShelfR = SimpleBiquad.CreateHighShelf(_sampleRate, 9000f, 0f);

        // Warmth DC blocker @ 8 Hz
        _dcPole = MathF.Exp(-2f * MathF.PI * 8f / _sampleRate);

        // 4-Line Householder FDN prime delay lengths (31.7, 37.3, 43.1, 49.1 ms)
        _fdn0 = new float[Math.Max(64, MsToSamples(31.7f))];
        _fdn1 = new float[Math.Max(64, MsToSamples(37.3f))];
        _fdn2 = new float[Math.Max(64, MsToSamples(43.1f))];
        _fdn3 = new float[Math.Max(64, MsToSamples(49.1f))];
        _ambInHpAlpha = OnePoleHpAlpha(_sampleRate, 220f);
        _fdnDampCoeff = OnePoleLpAlpha(_sampleRate, 4400f);
    }

    /// <summary>Gets or sets whether the audio enhancer chain is active.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            PersistAndNotify();
        }
    }

    /// <summary>Gets the active preset identifier (<c>Off</c>, <c>Cinema</c>, <c>Night</c>, etc., or <c>Custom</c>).</summary>
    public string ActivePreset => _activePreset;

    /// <summary>Gets or sets psychoacoustic sub-bass synthesis intensity (0..1).</summary>
    public float SubBassAmount
    {
        get => _targetSubBass;
        set => SetModuleValue(ref _targetSubBass, value);
    }

    /// <summary>Gets or sets high-frequency harmonic clarity &amp; air intensity (0..1).</summary>
    public float ClarityAmount
    {
        get => _targetClarity;
        set => SetModuleValue(ref _targetClarity, value);
    }

    /// <summary>Gets or sets 3D spatial widening &amp; binaural crossfeed intensity (0..1).</summary>
    public float SpatialAmount
    {
        get => _targetSpatial;
        set => SetModuleValue(ref _targetSpatial, value);
    }

    /// <summary>Gets or sets mid-channel vocal &amp; dialogue presence intensity (0..1).</summary>
    public float VocalFocusAmount
    {
        get => _targetVocalFocus;
        set => SetModuleValue(ref _targetVocalFocus, value);
    }

    /// <summary>Gets or sets night dynamic loudness leveler intensity (0..1).</summary>
    public float DynamicLevelerAmount
    {
        get => _targetDynamicLeveler;
        set => SetModuleValue(ref _targetDynamicLeveler, value);
    }

    /// <summary>Gets or sets analog even-harmonic warmth intensity (0..1).</summary>
    public float WarmthAmount
    {
        get => _targetWarmth;
        set => SetModuleValue(ref _targetWarmth, value);
    }

    /// <summary>Gets or sets 4-line Householder FDN acoustic ambience intensity (0..1).</summary>
    public float AmbienceAmount
    {
        get => _targetAmbience;
        set => SetModuleValue(ref _targetAmbience, value);
    }

    /// <summary>Loads persisted audio enhancer parameters from <see cref="AppSettings"/> during startup.</summary>
    public void LoadFromSettings()
    {
        lock (_stateLock)
        {
            _enabled = AppSettings.AudioEnhancerEnabled.Value;
            _activePreset = string.IsNullOrWhiteSpace(AppSettings.AudioEnhancerPreset.Value) ? PresetOff : AppSettings.AudioEnhancerPreset.Value;
            _curSubBass = _targetSubBass = Math.Clamp(AppSettings.AudioSubBassAmount.Value, 0f, 1f);
            _curClarity = _targetClarity = Math.Clamp(AppSettings.AudioClarityAmount.Value, 0f, 1f);
            _curSpatial = _targetSpatial = Math.Clamp(AppSettings.AudioSpatialAmount.Value, 0f, 1f);
            _curVocalFocus = _targetVocalFocus = Math.Clamp(AppSettings.AudioVocalFocusAmount.Value, 0f, 1f);
            _curDynamicLeveler = _targetDynamicLeveler = Math.Clamp(AppSettings.AudioDynamicLevelerAmount.Value, 0f, 1f);
            _curWarmth = _targetWarmth = Math.Clamp(AppSettings.AudioWarmthAmount.Value, 0f, 1f);
            _curAmbience = _targetAmbience = Math.Clamp(AppSettings.AudioAmbienceAmount.Value, 0f, 1f);
            UpdateVocalFilterLocked(_curVocalFocus);
            UpdateLoudnessShelvesLocked(_curDynamicLeveler * 3.5f);
        }
    }

    /// <summary>Applies a curated enhancer profile in a single atomic update.</summary>
    /// <param name="presetId">Built-in profile identifier.</param>
    public void ApplyPreset(string presetId)
    {
        string normalized = string.IsNullOrWhiteSpace(presetId) ? PresetOff : presetId.Trim();
        lock (_stateLock)
        {
            switch (normalized)
            {
                case PresetOff:
                    _enabled = false;
                    _activePreset = PresetOff;
                    _targetSubBass = _targetClarity = _targetSpatial = _targetVocalFocus = _targetDynamicLeveler = _targetWarmth = _targetAmbience = 0f;
                    break;
                case PresetCinema:
                    _enabled = true;
                    _activePreset = PresetCinema;
                    _targetSubBass = 0.58f;
                    _targetClarity = 0.42f;
                    _targetSpatial = 0.62f;
                    _targetVocalFocus = 0.45f;
                    _targetDynamicLeveler = 0.35f;
                    _targetWarmth = 0.20f;
                    _targetAmbience = 0.26f;
                    break;
                case PresetMusicStage:
                    _enabled = true;
                    _activePreset = PresetMusicStage;
                    _targetSubBass = 0.44f;
                    _targetClarity = 0.48f;
                    _targetSpatial = 0.52f;
                    _targetVocalFocus = 0.15f;
                    _targetDynamicLeveler = 0f;
                    _targetWarmth = 0.28f;
                    _targetAmbience = 0.22f;
                    break;
                case PresetHeadphone3D:
                    _enabled = true;
                    _activePreset = PresetHeadphone3D;
                    _targetSubBass = 0.36f;
                    _targetClarity = 0.35f;
                    _targetSpatial = 0.80f;
                    _targetVocalFocus = 0.18f;
                    _targetDynamicLeveler = 0f;
                    _targetWarmth = 0.22f;
                    _targetAmbience = 0.18f;
                    break;
                case PresetNight:
                    _enabled = true;
                    _activePreset = PresetNight;
                    _targetSubBass = 0.22f;
                    _targetClarity = 0.30f;
                    _targetSpatial = 0.20f;
                    _targetVocalFocus = 0.55f;
                    _targetDynamicLeveler = 0.85f;
                    _targetWarmth = 0.18f;
                    _targetAmbience = 0f;
                    break;
                case PresetClearVocal:
                    _enabled = true;
                    _activePreset = PresetClearVocal;
                    _targetSubBass = 0.12f;
                    _targetClarity = 0.46f;
                    _targetSpatial = 0.18f;
                    _targetVocalFocus = 0.82f;
                    _targetDynamicLeveler = 0.32f;
                    _targetWarmth = 0.15f;
                    _targetAmbience = 0.08f;
                    break;
                case PresetDeepBass:
                    _enabled = true;
                    _activePreset = PresetDeepBass;
                    _targetSubBass = 0.82f;
                    _targetClarity = 0.32f;
                    _targetSpatial = 0.30f;
                    _targetVocalFocus = 0f;
                    _targetDynamicLeveler = 0f;
                    _targetWarmth = 0.34f;
                    _targetAmbience = 0.10f;
                    break;
                case PresetWarmAnalog:
                    _enabled = true;
                    _activePreset = PresetWarmAnalog;
                    _targetSubBass = 0.34f;
                    _targetClarity = 0.18f;
                    _targetSpatial = 0.26f;
                    _targetVocalFocus = 0.14f;
                    _targetDynamicLeveler = 0f;
                    _targetWarmth = 0.76f;
                    _targetAmbience = 0.16f;
                    break;
                default:
                    return;
            }
        }

        Log($"Audio enhancer preset applied: '{_activePreset}' (enabled={_enabled})", isRun: IsLogEnabled);
        PersistAndNotify();
    }

    /// <summary>Cycles forward or backward through all built-in enhancer profiles.</summary>
    /// <param name="step">Direction step (+1 or -1).</param>
    public void CyclePreset(int step = 1)
    {
        int currentIndex = 0;
        for (int i = 0; i < BuiltInPresets.Count; i++)
        {
            if (string.Equals(BuiltInPresets[i], _activePreset, StringComparison.OrdinalIgnoreCase))
            {
                currentIndex = i;
                break;
            }
        }
        int nextIndex = (currentIndex + step % BuiltInPresets.Count + BuiltInPresets.Count) % BuiltInPresets.Count;
        ApplyPreset(BuiltInPresets[nextIndex]);
    }

    /// <summary>Resets all enhancer modules back to neutral off state.</summary>
    public void ResetAll() => ApplyPreset(PresetOff);

    /// <summary>Processes an interleaved stereo 32-bit float PCM buffer in-place with zero heap allocations.</summary>
    /// <param name="buffer">Interleaved stereo buffer (<c>[L0, R0, L1, R1, ...]</c>).</param>
    /// <param name="offset">Start index in <paramref name="buffer"/>.</param>
    /// <param name="count">Number of float samples to process.</param>
    public void ProcessInterleaved(float[] buffer, int offset, int count)
    {
        if (!_enabled &&
            _curSubBass < 0.001f && _curClarity < 0.001f && _curSpatial < 0.001f &&
            _curVocalFocus < 0.001f && _curDynamicLeveler < 0.001f && _curWarmth < 0.001f && _curAmbience < 0.001f)
        {
            return;
        }

        lock (_stateLock)
        {
            float activeGate = _enabled ? 1f : 0f;
            float tgtBass = _targetSubBass * activeGate;
            float tgtClar = _targetClarity * activeGate;
            float tgtSpat = _targetSpatial * activeGate;
            float tgtVocal = _targetVocalFocus * activeGate;
            float tgtLvl = _targetDynamicLeveler * activeGate;
            float tgtWarm = _targetWarmth * activeGate;
            float tgtAmb = _targetAmbience * activeGate;

            int end = offset + count - 1;
            int earlyLen = _earlyDelayL.Length;
            int bs2bLen = _bs2bDelayL.Length;

            for (int i = offset; i < end; i += 2)
            {
                // One-pole smooth parameters so slider dragging never clicks
                _curSubBass += (tgtBass - _curSubBass) * _paramSmoothCoeff;
                _curClarity += (tgtClar - _curClarity) * _paramSmoothCoeff;
                _curSpatial += (tgtSpat - _curSpatial) * _paramSmoothCoeff;
                _curVocalFocus += (tgtVocal - _curVocalFocus) * _paramSmoothCoeff;
                _curDynamicLeveler += (tgtLvl - _curDynamicLeveler) * _paramSmoothCoeff;
                _curWarmth += (tgtWarm - _curWarmth) * _paramSmoothCoeff;
                _curAmbience += (tgtAmb - _curAmbience) * _paramSmoothCoeff;

                float l = buffer[i];
                float r = buffer[i + 1];
                if (!float.IsFinite(l)) l = 0f;
                if (!float.IsFinite(r)) r = 0f;

                // 1) Dynamic Leveler & Equal-Loudness Contour (Night / Smart AGC)
                if (_curDynamicLeveler > 0.002f)
                {
                    float monoIn = 0.5f * (l + r);
                    float hp = _lvlHpAlpha * (_lvlHpPrevOut + monoIn - _lvlHpPrevIn);
                    _lvlHpPrevIn = monoIn;
                    _lvlHpPrevOut = hp;

                    _lvlRmsSq += (hp * hp - _lvlRmsSq) * _lvlRmsCoeff;
                    float rms = MathF.Sqrt(MathF.Max(_lvlRmsSq, 1e-12f));

                    // Gate below -52 dBFS (~0.0025f) so background hiss is never pumped up during silence
                    float desiredGain = 1f;
                    if (rms > 0.0025f)
                    {
                        const float targetRms = 0.16f;
                        float rawRatio = Math.Clamp(targetRms / rms, 0.38f, 2.65f);
                        desiredGain = 1f + (rawRatio - 1f) * _curDynamicLeveler;
                    }

                    float coeff = desiredGain < _lvlGainLinear
                        ? (desiredGain < _lvlGainLinear * 0.65f ? _lvlFastAtkCoeff : _lvlNormalAtkCoeff)
                        : _lvlRelCoeff;
                    _lvlGainLinear += (desiredGain - _lvlGainLinear) * coeff;

                    l *= _lvlGainLinear;
                    r *= _lvlGainLinear;

                    float targetBoostDb = _curDynamicLeveler * 3.6f;
                    if (MathF.Abs(targetBoostDb - _lastLoudnessBoostDb) > 0.12f)
                        UpdateLoudnessShelvesLocked(targetBoostDb);

                    l = _loudHighShelfL.Process(_loudLowShelfL.Process(l));
                    r = _loudHighShelfR.Process(_loudLowShelfR.Process(r));
                }

                // 2) Vocal & Dialogue Focus (Mid 2.4 kHz presence + gentle Side attenuation)
                if (_curVocalFocus > 0.002f)
                {
                    float targetPeakDb = _curVocalFocus * 7.2f;
                    if (MathF.Abs(targetPeakDb - _lastVocalPeakDb) > 0.12f)
                        UpdateVocalFilterLocked(targetPeakDb);

                    float mid = 0.5f * (l + r);
                    float side = 0.5f * (l - r);
                    mid = _vocalMidPeak.Process(mid);
                    side *= 1f - 0.32f * _curVocalFocus;
                    l = mid + side;
                    r = mid - side;
                }

                // 3) Psychoacoustic Sub-Bass (LR4 78 Hz -> envelope-normalized 2nd/3rd harmonics -> 155 Hz BP)
                if (_curSubBass > 0.002f)
                {
                    float lowMono = _subLp2.Process(_subLp1.Process(0.5f * (l + r)));
                    float absLow = MathF.Abs(lowMono);
                    float envCoeff = absLow > _subEnv ? _subAtkCoeff : _subRelCoeff;
                    _subEnv += (absLow - _subEnv) * envCoeff;

                    if (_subEnv > 0.0004f)
                    {
                        float norm = Math.Clamp(lowMono / (_subEnv + 1e-5f), -1.5f, 1.5f);
                        float shaped = (0.62f * MathF.Abs(norm) + 0.44f * norm * norm * norm) * _subEnv;
                        float harmonicBass = _subHarmBp.Process(shaped);
                        float subMix = (lowMono * 0.45f + harmonicBass * 0.95f) * _curSubBass * 0.85f;
                        l += subMix;
                        r += subMix;
                    }
                }

                // 4) Analog Warmth (asymmetric even-harmonic tanh saturation + 8 Hz DC blocker)
                if (_curWarmth > 0.002f)
                {
                    float drive = 0.4f + _curWarmth * 1.65f;
                    const float bias = 0.18f;
                    float biasTanh = MathF.Tanh(drive * bias);
                    float normFactor = 1f / MathF.Max(0.2f, drive * (1f - biasTanh * biasTanh));

                    float wl = (MathF.Tanh(drive * (l + bias)) - biasTanh) * normFactor;
                    float wr = (MathF.Tanh(drive * (r + bias)) - biasTanh) * normFactor;

                    // 8 Hz DC blocker
                    float dcOutL = wl - _dcPrevInL + _dcPole * _dcPrevOutL;
                    _dcPrevInL = wl;
                    _dcPrevOutL = dcOutL;

                    float dcOutR = wr - _dcPrevInR + _dcPole * _dcPrevOutR;
                    _dcPrevInR = wr;
                    _dcPrevOutR = dcOutR;

                    l += (dcOutL - l) * _curWarmth;
                    r += (dcOutR - r) * _curWarmth;
                }

                // 5) High-Frequency Clarity Exciter + Air Shelf
                if (_curClarity > 0.002f)
                {
                    float hiL = _clarHpL.Process(l);
                    float hiR = _clarHpR.Process(r);
                    _clarEnvL += (MathF.Abs(hiL) - _clarEnvL) * 0.015f;
                    _clarEnvR += (MathF.Abs(hiR) - _clarEnvR) * 0.015f;

                    float nl = _clarEnvL > 0.0003f ? Math.Clamp(hiL / (_clarEnvL + 1e-5f), -1.5f, 1.5f) : 0f;
                    float nr = _clarEnvR > 0.0003f ? Math.Clamp(hiR / (_clarEnvR + 1e-5f), -1.5f, 1.5f) : 0f;

                    float excL = _clarOutHpL.Process(nl * MathF.Abs(nl) * _clarEnvL);
                    float excR = _clarOutHpR.Process(nr * MathF.Abs(nr) * _clarEnvR);

                    float airL = _airShelfL.Process(l) - l;
                    float airR = _airShelfR.Process(r) - r;

                    l += (excL * 0.55f + airL * 0.50f) * _curClarity;
                    r += (excR * 0.55f + airR * 0.50f) * _curClarity;
                }

                // 6) Phase-Safe 3D Stage (>180 Hz Side widening + early reflections + BS2B 700 Hz crossfeed)
                if (_curSpatial > 0.002f)
                {
                    _sideLpL += (l - _sideLpL) * _sideSplitCoeff;
                    _sideLpR += (r - _sideLpR) * _sideSplitCoeff;
                    float hiOnlyL = l - _sideLpL;
                    float hiOnlyR = r - _sideLpR;

                    float lowMid = 0.5f * (_sideLpL + _sideLpR);
                    float hiMid = 0.5f * (hiOnlyL + hiOnlyR);
                    float hiSide = 0.5f * (hiOnlyL - hiOnlyR) * (1f + 0.52f * _curSpatial);

                    float stageL = lowMid + hiMid + hiSide;
                    float stageR = lowMid + hiMid - hiSide;

                    // Early asymmetric externalization reflections
                    _earlyDelayL[_earlyWritePos] = hiOnlyL;
                    _earlyDelayR[_earlyWritePos] = hiOnlyR;

                    float reflL =
                        0.32f * _earlyDelayL[WrapIndex(_earlyWritePos - _tapSamplesL[0], earlyLen)]
                        - 0.24f * _earlyDelayR[WrapIndex(_earlyWritePos - _tapSamplesL[1], earlyLen)]
                        + 0.18f * _earlyDelayL[WrapIndex(_earlyWritePos - _tapSamplesL[2], earlyLen)]
                        - 0.12f * _earlyDelayR[WrapIndex(_earlyWritePos - _tapSamplesL[3], earlyLen)];

                    float reflR =
                        0.32f * _earlyDelayR[WrapIndex(_earlyWritePos - _tapSamplesR[0], earlyLen)]
                        - 0.24f * _earlyDelayL[WrapIndex(_earlyWritePos - _tapSamplesR[1], earlyLen)]
                        + 0.18f * _earlyDelayR[WrapIndex(_earlyWritePos - _tapSamplesR[2], earlyLen)]
                        - 0.12f * _earlyDelayL[WrapIndex(_earlyWritePos - _tapSamplesR[3], earlyLen)];

                    _earlyWritePos = (_earlyWritePos + 1) % earlyLen;

                    _earlyLpStateL += (reflL - _earlyLpStateL) * _earlyLpCoeff;
                    _earlyLpStateR += (reflR - _earlyLpStateR) * _earlyLpCoeff;

                    // BS2B 700 Hz 0.28 ms crossfeed for natural out-of-head localization
                    _bs2bLpL += (l - _bs2bLpL) * _bs2bLpCoeff;
                    _bs2bLpR += (r - _bs2bLpR) * _bs2bLpCoeff;
                    _bs2bDelayL[_bs2bWritePos] = _bs2bLpL;
                    _bs2bDelayR[_bs2bWritePos] = _bs2bLpR;
                    int delayedIdx = WrapIndex(_bs2bWritePos - _bs2bDelaySamples, bs2bLen);
                    float xfeedFromR = _bs2bDelayR[delayedIdx];
                    float xfeedFromL = _bs2bDelayL[delayedIdx];
                    _bs2bWritePos = (_bs2bWritePos + 1) % bs2bLen;

                    l = stageL + (_earlyLpStateL * 0.22f + (xfeedFromR - _bs2bLpL) * 0.16f) * _curSpatial;
                    r = stageR + (_earlyLpStateR * 0.22f + (xfeedFromL - _bs2bLpR) * 0.16f) * _curSpatial;
                }

                // 7) 4-Line Householder FDN Room Ambience
                if (_curAmbience > 0.002f)
                {
                    float ambMono = 0.5f * (l + r);
                    float ambHp = _ambInHpAlpha * (_ambInHpPrevOut + ambMono - _ambInHpPrevIn);
                    _ambInHpPrevIn = ambMono;
                    _ambInHpPrevOut = ambHp;

                    float d0 = _fdn0[_fdnIdx0];
                    float d1 = _fdn1[_fdnIdx1];
                    float d2 = _fdn2[_fdnIdx2];
                    float d3 = _fdn3[_fdnIdx3];

                    _fdnDamp0 += (d0 - _fdnDamp0) * _fdnDampCoeff;
                    _fdnDamp1 += (d1 - _fdnDamp1) * _fdnDampCoeff;
                    _fdnDamp2 += (d2 - _fdnDamp2) * _fdnDampCoeff;
                    _fdnDamp3 += (d3 - _fdnDamp3) * _fdnDampCoeff;

                    // Householder reflection matrix: H = I - (2/4) * 1*1^T => y_i = x_i - 0.5*(x0+x1+x2+x3)
                    float halfSum = 0.5f * (_fdnDamp0 + _fdnDamp1 + _fdnDamp2 + _fdnDamp3);
                    float fb = 0.58f + 0.22f * _curAmbience;

                    _fdn0[_fdnIdx0] = FlushDenormal(ambHp + l * 0.20f + (_fdnDamp0 - halfSum) * fb);
                    _fdn1[_fdnIdx1] = FlushDenormal(ambHp + r * 0.20f + (_fdnDamp1 - halfSum) * fb);
                    _fdn2[_fdnIdx2] = FlushDenormal(ambHp - l * 0.15f + (_fdnDamp2 - halfSum) * fb);
                    _fdn3[_fdnIdx3] = FlushDenormal(ambHp - r * 0.15f + (_fdnDamp3 - halfSum) * fb);

                    _fdnIdx0 = (_fdnIdx0 + 1) % _fdn0.Length;
                    _fdnIdx1 = (_fdnIdx1 + 1) % _fdn1.Length;
                    _fdnIdx2 = (_fdnIdx2 + 1) % _fdn2.Length;
                    _fdnIdx3 = (_fdnIdx3 + 1) % _fdn3.Length;

                    float wetL = (d0 - d2) * 0.26f * _curAmbience;
                    float wetR = (d1 - d3) * 0.26f * _curAmbience;
                    l += wetL;
                    r += wetR;
                }

                buffer[i] = float.IsFinite(l) ? Math.Clamp(l, -1.45f, 1.45f) : 0f;
                buffer[i + 1] = float.IsFinite(r) ? Math.Clamp(r, -1.45f, 1.45f) : 0f;
            }
        }
    }

    void SetModuleValue(ref float field, float rawValue)
    {
        float clamped = Math.Clamp(rawValue, 0f, 1f);
        lock (_stateLock)
        {
            if (MathF.Abs(field - clamped) < 0.001f)
                return;
            field = clamped;
            _activePreset = "Custom";
            if (clamped > 0.005f)
                _enabled = true;
        }
        PersistAndNotify();
    }

    void UpdateVocalFilterLocked(float peakDb)
    {
        _lastVocalPeakDb = peakDb;
        _vocalMidPeak = SimpleBiquad.CreatePeaking(_sampleRate, 2400f, 1.15f, peakDb);
    }

    void UpdateLoudnessShelvesLocked(float boostDb)
    {
        _lastLoudnessBoostDb = boostDb;
        _loudLowShelfL.UpdateCoefficientsFrom(SimpleBiquad.CreateLowShelf(_sampleRate, 90f, boostDb));
        _loudLowShelfR.UpdateCoefficientsFrom(SimpleBiquad.CreateLowShelf(_sampleRate, 90f, boostDb));
        _loudHighShelfL.UpdateCoefficientsFrom(SimpleBiquad.CreateHighShelf(_sampleRate, 9000f, boostDb * 0.42f));
        _loudHighShelfR.UpdateCoefficientsFrom(SimpleBiquad.CreateHighShelf(_sampleRate, 9000f, boostDb * 0.42f));
    }

    void PersistAndNotify()
    {
        AppSettings.AudioEnhancerEnabled.Value = _enabled;
        AppSettings.AudioEnhancerPreset.Value = _activePreset;
        AppSettings.AudioSubBassAmount.Value = _targetSubBass;
        AppSettings.AudioClarityAmount.Value = _targetClarity;
        AppSettings.AudioSpatialAmount.Value = _targetSpatial;
        AppSettings.AudioVocalFocusAmount.Value = _targetVocalFocus;
        AppSettings.AudioDynamicLevelerAmount.Value = _targetDynamicLeveler;
        AppSettings.AudioWarmthAmount.Value = _targetWarmth;
        AppSettings.AudioAmbienceAmount.Value = _targetAmbience;
        ApplicationServices.ScheduleSaveSettings(350);

        try { Changed?.Invoke(); }
        catch (Exception ex) { Log($"StudioAudioEnhancerDsp.Changed subscriber failed: {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled); }
        MainEvents.NotifyEqualizerChanged();
    }

    int MsToSamples(float milliseconds) => Math.Max(1, (int)MathF.Round(_sampleRate * (milliseconds * 0.001f)));

    static int WrapIndex(int index, int length) => index < 0 ? index + length : index;

    static float FlushDenormal(float sample) => MathF.Abs(sample) < 1e-20f ? 0f : sample;

    static float OnePoleCoeff(int sampleRate, float timeConstantSeconds) =>
        1f - MathF.Exp(-1f / MathF.Max(1f, sampleRate * timeConstantSeconds));

    static float OnePoleLpAlpha(int sampleRate, float cutoffHz) =>
        1f - MathF.Exp(-2f * MathF.PI * cutoffHz / sampleRate);

    static float OnePoleHpAlpha(int sampleRate, float cutoffHz)
    {
        float rc = 1f / (2f * MathF.PI * cutoffHz);
        float dt = 1f / sampleRate;
        return rc / (rc + dt);
    }

    struct SimpleBiquad
    {
        float _b0;
        float _b1;
        float _b2;
        float _a1;
        float _a2;
        float _z1;
        float _z2;

        public float Process(float x)
        {
            float y = _b0 * x + _z1;
            _z1 = _b1 * x - _a1 * y + _z2;
            _z2 = _b2 * x - _a2 * y;
            if (!float.IsFinite(y) || MathF.Abs(y) < 1e-20f)
            {
                if (!float.IsFinite(y)) { _z1 = 0f; _z2 = 0f; }
                return 0f;
            }
            return y;
        }

        public void UpdateCoefficientsFrom(SimpleBiquad source)
        {
            _b0 = source._b0;
            _b1 = source._b1;
            _b2 = source._b2;
            _a1 = source._a1;
            _a2 = source._a2;
        }

        public static SimpleBiquad CreateLowPass(int fs, float f0, float q)
        {
            float w0 = 2f * MathF.PI * f0 / fs;
            float cos = MathF.Cos(w0);
            float alpha = MathF.Sin(w0) / (2f * q);
            float a0 = 1f + alpha;
            return new SimpleBiquad
            {
                _b0 = (1f - cos) * 0.5f / a0,
                _b1 = (1f - cos) / a0,
                _b2 = (1f - cos) * 0.5f / a0,
                _a1 = -2f * cos / a0,
                _a2 = (1f - alpha) / a0
            };
        }

        public static SimpleBiquad CreateHighPass(int fs, float f0, float q)
        {
            float w0 = 2f * MathF.PI * f0 / fs;
            float cos = MathF.Cos(w0);
            float alpha = MathF.Sin(w0) / (2f * q);
            float a0 = 1f + alpha;
            return new SimpleBiquad
            {
                _b0 = (1f + cos) * 0.5f / a0,
                _b1 = -(1f + cos) / a0,
                _b2 = (1f + cos) * 0.5f / a0,
                _a1 = -2f * cos / a0,
                _a2 = (1f - alpha) / a0
            };
        }

        public static SimpleBiquad CreateBandPass(int fs, float f0, float q)
        {
            float w0 = 2f * MathF.PI * f0 / fs;
            float cos = MathF.Cos(w0);
            float alpha = MathF.Sin(w0) / (2f * q);
            float a0 = 1f + alpha;
            return new SimpleBiquad
            {
                _b0 = alpha / a0,
                _b1 = 0f,
                _b2 = -alpha / a0,
                _a1 = -2f * cos / a0,
                _a2 = (1f - alpha) / a0
            };
        }

        public static SimpleBiquad CreatePeaking(int fs, float f0, float q, float gainDb)
        {
            float a = MathF.Pow(10f, gainDb / 40f);
            float w0 = 2f * MathF.PI * f0 / fs;
            float cos = MathF.Cos(w0);
            float alpha = MathF.Sin(w0) / (2f * q);
            float a0 = 1f + alpha / a;
            return new SimpleBiquad
            {
                _b0 = (1f + alpha * a) / a0,
                _b1 = -2f * cos / a0,
                _b2 = (1f - alpha * a) / a0,
                _a1 = -2f * cos / a0,
                _a2 = (1f - alpha / a) / a0
            };
        }

        public static SimpleBiquad CreateLowShelf(int fs, float f0, float gainDb)
        {
            float a = MathF.Pow(10f, gainDb / 40f);
            float w0 = 2f * MathF.PI * f0 / fs;
            float cos = MathF.Cos(w0);
            float sqrtA2Alpha = 2f * MathF.Sqrt(a) * (MathF.Sin(w0) * 0.5f * MathF.Sqrt(2f));
            float a0 = a + 1f + (a - 1f) * cos + sqrtA2Alpha;
            return new SimpleBiquad
            {
                _b0 = a * (a + 1f - (a - 1f) * cos + sqrtA2Alpha) / a0,
                _b1 = 2f * a * (a - 1f - (a + 1f) * cos) / a0,
                _b2 = a * (a + 1f - (a - 1f) * cos - sqrtA2Alpha) / a0,
                _a1 = -2f * (a - 1f + (a + 1f) * cos) / a0,
                _a2 = (a + 1f + (a - 1f) * cos - sqrtA2Alpha) / a0
            };
        }

        public static SimpleBiquad CreateHighShelf(int fs, float f0, float gainDb)
        {
            float a = MathF.Pow(10f, gainDb / 40f);
            float w0 = 2f * MathF.PI * f0 / fs;
            float cos = MathF.Cos(w0);
            float sqrtA2Alpha = 2f * MathF.Sqrt(a) * (MathF.Sin(w0) * 0.5f * MathF.Sqrt(2f));
            float a0 = a + 1f - (a - 1f) * cos + sqrtA2Alpha;
            return new SimpleBiquad
            {
                _b0 = a * (a + 1f + (a - 1f) * cos + sqrtA2Alpha) / a0,
                _b1 = -2f * a * (a - 1f + (a + 1f) * cos) / a0,
                _b2 = a * (a + 1f + (a - 1f) * cos - sqrtA2Alpha) / a0,
                _a1 = 2f * (a - 1f - (a + 1f) * cos) / a0,
                _a2 = (a + 1f - (a - 1f) * cos - sqrtA2Alpha) / a0
            };
        }
    }
}
