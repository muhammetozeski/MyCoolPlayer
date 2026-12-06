using System.Globalization;
using System.Runtime.InteropServices;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>P/Invoke bindings for libcodec2.dll including vocoder energy, post-filter, BER, LSP, and NewAmp Mel helpers.</summary>
internal static partial class Codec2Native
{
    const string Dll = "libcodec2";

    [StructLayout(LayoutKind.Sequential)]
    public struct C2Const
    {
        public int Fs;
        public int n_samp;
        public int max_amp;
        public int m_pitch;
        public int p_min;
        public int p_max;
        public float Wo_min;
        public float Wo_max;
        public int nw;
        public int tw;
    }

    [LibraryImport(Dll)]
    public static partial IntPtr codec2_create(int mode);

    [LibraryImport(Dll)]
    public static partial void codec2_destroy(IntPtr codec2State);

    [LibraryImport(Dll)]
    public static partial void codec2_decode(IntPtr codec2State, short[] speechOut, byte[] bits);

    [LibraryImport(Dll)]
    public static partial void codec2_decode_ber(IntPtr codec2State, short[] speechOut, byte[] bits, float berEst);

    [LibraryImport(Dll)]
    public static partial int codec2_samples_per_frame(IntPtr codec2State);

    [LibraryImport(Dll)]
    public static partial int codec2_bits_per_frame(IntPtr codec2State);

    [LibraryImport(Dll)]
    public static partial int codec2_bytes_per_frame(IntPtr codec2State);

    [LibraryImport(Dll)]
    public static partial float codec2_get_energy(IntPtr codec2State, byte[] bits);

    [LibraryImport(Dll)]
    public static partial void codec2_set_lpc_post_filter(IntPtr codec2State, int enable, int bassBoost, float beta, float gamma);

    [LibraryImport(Dll)]
    public static partial void codec2_set_natural_or_gray(IntPtr codec2State, int gray);

    [LibraryImport(Dll)]
    public static partial void codec2_700c_post_filter(IntPtr codec2State, [MarshalAs(UnmanagedType.I1)] bool en);

    [LibraryImport(Dll)]
    public static partial void codec2_700c_eq(IntPtr codec2State, [MarshalAs(UnmanagedType.I1)] bool en);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern C2Const c2const_create(int fs, float framelengthSeconds);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern float decode_Wo(ref C2Const c2const, int index, int bits);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void decode_WoE(ref C2Const c2const, byte[] modelBuffer, out float e, float[] xq, int n1);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void decode_lsps_scalar(float[] lsp, int[] indexes, int order);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void decode_lspds_scalar(float[] lsp, int[] indexes, int order);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void decode_lsps_vq(int[] indexes, float[] xq, int order, int stages);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mel_sample_freqs_kHz(float[] rateKSampleFreqsKhz, int k, float melStart, float melEnd);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void n2_mel_sample_freqs_kHz(float[] rateKSampleFreqsKhz, int k);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void newamp1_indexes_to_rate_K_vec(
        float[] rateKVec,
        float[] rateKVecNoMean,
        float[] rateKSampleFreqsKhz,
        int k,
        out float mean,
        int[] indexes,
        IntPtr userRateKVecNoMean,
        int postFilterEn);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void newamp2_indexes_to_rate_K_vec(
        float[] rateKVec,
        float[] rateKVecNoMean,
        float[] rateKSampleFreqsKhz,
        int k,
        out float mean,
        int[] indexes,
        float pfGain);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void newamp2_16k_indexes_to_rate_K_vec(
        float[] rateKVec,
        float[] rateKVecNoMean,
        float[] rateKSampleFreqsKhz,
        int k,
        out float mean,
        int[] indexes,
        float pfGain);

    /// <summary>Returns the canonical display label for a Codec 2 mode identifier.</summary>
    /// <param name="mode">Numeric Codec 2 mode byte from the .c2 header.</param>
    /// <returns>Mode name string.</returns>
    public static string ModeName(int mode) => mode switch
    {
        0 => "3200",
        1 => "2400",
        2 => "1600",
        3 => "1400",
        4 => "1300",
        5 => "1200",
        8 => "700C",
        10 => "450",
        11 => "450PWB",
        _ => $"mode {mode}"
    };

    /// <summary>Returns the nominal speech bitrate in bits per second for a Codec 2 mode.</summary>
    /// <param name="mode">Numeric Codec 2 mode byte.</param>
    /// <returns>Nominal bitrate in bps.</returns>
    public static int ModeBitrateBps(int mode) => mode switch
    {
        0 => 3200,
        1 => 2400,
        2 => 1600,
        3 => 1400,
        4 => 1300,
        5 => 1200,
        8 => 700,
        10 => 450,
        11 => 450,
        _ => 1200
    };

    /// <summary>Returns the exact compression ratio relative to 44.1 kHz 16-bit stereo CD WAV.</summary>
    /// <param name="mode">Numeric Codec 2 mode byte.</param>
    /// <returns>Compression factor against uncompressed CD stereo audio.</returns>
    public static double CompressionRatioVsCdWav(int mode) => mode switch
    {
        0 => 441.0,
        1 => 588.0,
        2 => 882.0,
        3 => 1008.0,
        4 => 1085.0,
        5 => 1176.0,
        8 => 2016.0,
        10 => 3136.0,
        11 => 3136.0,
        _ => 441.0
    };

    /// <summary>Returns the exact compression ratio relative to 16-bit mono source PCM at the mode's native rate.</summary>
    /// <param name="mode">Numeric Codec 2 mode byte.</param>
    /// <returns>Compression factor against native mono PCM.</returns>
    public static double CompressionRatioVsSourcePcm(int mode) => mode switch
    {
        0 => 40.0,
        1 => 53.0,
        2 => 80.0,
        3 => 91.0,
        4 => 98.0,
        5 => 107.0,
        8 => 183.0,
        10 => 284.0,
        11 => 569.0,
        _ => 40.0
    };
}

/// <summary>
/// True on-demand streaming native Codec 2 (.c2) vocoder decoder upsampled to 48 kHz stereo float with O(1) open,
/// O(1) frame-index seeking with 2-frame LPC/700C warmup, live vocoder DSP controls, and lazy single-frame
/// bitstream, pitch, voicing/plosive, LSP formant, and Mel spectral envelope telemetry.
/// </summary>
public sealed class Codec2Stream :
    IAudioTrackStream,
    IRichCultureMetadata,
    IChipHardwareOptions,
    IMathWaveTelemetry,
    ILoopPolicyStream
{
    const bool IsLogEnabled = true;
    const int HeaderSize = 7;
    const int VersionMajorOffset = 3;
    const int VersionMinorOffset = 4;
    const int ModeOffset = 5;
    const int FlagsOffset = 6;
    const int LpcOrder = 10;
    const int SeekWarmupFrames = 2;
    static readonly byte[] Magic = [0xC0, 0xDE, 0xC2];

    readonly record struct Codec2FrameTelemetry(
        float FundamentalHz,
        string VoicingState,
        float EnergyDb,
        float[] FormantHz,
        float[] MelEnvelopeDb);

    readonly object _sync = new();
    readonly long _originalFileBytes;
    readonly byte _versionMajor;
    readonly byte _versionMinor;
    readonly int _mode;
    readonly byte _flags;
    readonly string _modeLabel;
    readonly int _bitrateBps;
    readonly int _sourceSampleRate;
    readonly double _stepRatio;
    readonly int _samplesPerFrame;
    readonly int _bitsPerFrame;
    readonly int _bytesPerFrame;
    readonly int _frameCount;
    readonly long _totalSourceSamples;
    readonly byte[] _frameBytes;
    readonly BitSegment[] _bitSegments;
    readonly LoopPolicyController _loopController = new(AppConstants.MasterSampleRate, naturallyLoops: false);

    // Zero-alloc streaming decode scratch buffers
    readonly byte[] _decodeBitsScratch;
    readonly short[] _decodeSpeechScratch;
    float[] _currFramePcm;
    float[] _nextFramePcm;

    // Reusable single-frame telemetry scratch buffers
    readonly float[] _lspBuf = new float[LpcOrder];
    readonly float[] _xqBuf = new float[2];
    readonly byte[] _modelBuf = new byte[2048];
    readonly float[] _melFreqs;
    readonly float[] _rateKNoMeanBuf;

    IntPtr _codec;
    bool _disposed;
    Codec2Native.C2Const _c2Const;
    bool _helperSymbolsAvailable = true;

    int _currFrameIdx = -1;
    int _nextFrameIdx = -1;
    bool _pendingWarmup;
    bool _hasDecodedAnyFrame;
    double _sourcePosition;
    volatile bool _ended;

    // Cached lazy telemetry for the most recently queried frame
    int _cachedTelemetryFrameIdx = -1;
    double _cachedTelemetryBer = -1.0;
    bool _cachedTelemetryGray;
    bool _cachedTelemetryPf700c;
    Codec2FrameTelemetry _cachedTelemetry;
    byte[] _cachedTelemetryRawFrame = [];

    // Hardware / vocoder DSP options
    bool _lpcPostFilter = true;
    bool _lpcBassBoost = true;
    bool _postFilter700c = true;
    bool _eq700c;
    bool _grayCoding = true;
    double _hfRadioBerPercent;

    /// <summary>Output IEEE float stereo 48 kHz wave format.</summary>
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

    /// <summary>Display name of the libcodec2 decoder and active bitrate mode.</summary>
    public string DecoderName => $"libcodec2 ({_modeLabel} bps)";

    /// <summary>Total speech stream duration computed in O(1) from frame geometry.</summary>
    public TimeSpan Duration { get; }

    /// <summary>Indicates random-access seeking is supported.</summary>
    public bool CanSeek => true;

    /// <summary>True once the stream has reached its end.</summary>
    public bool IsEnded => _ended;

    /// <summary>Summary metadata comment for the Codec 2 header.</summary>
    public string? EmbeddedComment => $"Codec 2 v{_versionMajor}.{_versionMinor} \u2022 Mode {_modeLabel} ({_bitrateBps} bps) \u2022 {_sourceSampleRate} Hz \u2022 Flags 0x{_flags:X2}";

    /// <summary>Current playback timestamp.</summary>
    public TimeSpan Position
    {
        get
        {
            lock (_sync)
            {
                double clamped = Math.Clamp(_sourcePosition, 0.0, _totalSourceSamples);
                return TimeSpan.FromSeconds(clamped / _sourceSampleRate);
            }
        }
    }

    #region ILoopPolicyStream Properties

    /// <summary>Codec 2 speech recordings do not naturally loop.</summary>
    public bool NaturallyLoops => _loopController.NaturallyLoops;

    /// <summary>Not applicable for finite speech recordings.</summary>
    public TimeSpan? IntroDuration => null;

    /// <summary>Not applicable for finite speech recordings.</summary>
    public TimeSpan? LoopDuration => null;

    /// <summary>Not applicable for finite speech recordings.</summary>
    public TimeSpan? EmbeddedFadeDuration => null;

    /// <summary>Always 0 for non-looping speech streams.</summary>
    public int CompletedLoops => _loopController.CompletedLoops;

    /// <summary>Always false for non-looping speech streams.</summary>
    public bool IsFadingOut => _loopController.IsFadingOut;

    /// <summary>Speech recordings always play once to completion.</summary>
    public LoopPolicyMode ActiveLoopPolicy => _loopController.ActiveLoopPolicy;

    /// <summary>True once playback reaches end-of-stream.</summary>
    public bool HasReachedPolicyEnd => _ended || _loopController.HasReachedPolicyEnd;

    /// <summary>Localized loop status badge (<see cref="Strings.LoopNaturalEndBadge"/>).</summary>
    public string LoopStatusBadge => _loopController.LoopStatusBadge;

    /// <summary>Applies the loop policy configuration (non-looping speech streams always terminate naturally).</summary>
    /// <param name="config">Requested loop configuration.</param>
    public void ApplyLoopPolicy(LoopPolicyConfig config)
    {
        lock (_sync)
        {
            _loopController.ApplyPolicy(config);
        }
    }

    #endregion

    /// <summary>Opens a Codec 2 (.c2) file in O(1) without eager decoding, retaining compressed frames and one native vocoder handle.</summary>
    /// <param name="filePath">Absolute path to the .c2 file.</param>
    public Codec2Stream(string filePath)
    {
        byte[] data = AudioDecoderFactory.ReadTrackBytesResilient(filePath);
        _originalFileBytes = data.Length;
        if (data.Length < HeaderSize || data[0] != Magic[0] || data[1] != Magic[1] || data[2] != Magic[2])
            throw new InvalidDataException("Not a valid Codec 2 (.c2) file (missing C0 DE C2 header).");

        _versionMajor = data[VersionMajorOffset];
        _versionMinor = data[VersionMinorOffset];
        _mode = data[ModeOffset];
        _flags = data[FlagsOffset];
        _modeLabel = Codec2Native.ModeName(_mode);
        _bitrateBps = Codec2Native.ModeBitrateBps(_mode);
        _sourceSampleRate = _mode == 11 ? 16000 : 8000;
        _stepRatio = (double)_sourceSampleRate / AppConstants.MasterSampleRate;
        _bitSegments = BuildBitSegments(_mode);

        _codec = Codec2Native.codec2_create(_mode);
        if (_codec == IntPtr.Zero)
            throw new InvalidOperationException($"libcodec2 could not initialize mode {_modeLabel}.");

        try
        {
            _samplesPerFrame = Codec2Native.codec2_samples_per_frame(_codec);
            _bitsPerFrame = Codec2Native.codec2_bits_per_frame(_codec);
            _bytesPerFrame = Codec2Native.codec2_bytes_per_frame(_codec);
            if (_bytesPerFrame <= 0)
                _bytesPerFrame = (_bitsPerFrame + 7) / 8;
            if (_samplesPerFrame <= 0 || _bytesPerFrame <= 0)
                throw new InvalidOperationException("libcodec2 reported invalid frame dimensions.");

            ApplyNativeDspSettings(_codec);

            _frameCount = (data.Length - HeaderSize) / _bytesPerFrame;
            _totalSourceSamples = (long)_frameCount * _samplesPerFrame;
            Duration = TimeSpan.FromSeconds((double)_totalSourceSamples / _sourceSampleRate);

            int payloadLen = checked(_frameCount * _bytesPerFrame);
            _frameBytes = new byte[payloadLen];
            if (payloadLen > 0)
                Array.Copy(data, HeaderSize, _frameBytes, 0, payloadLen);

            _decodeBitsScratch = new byte[_bytesPerFrame];
            _decodeSpeechScratch = new short[_samplesPerFrame];
            _currFramePcm = new float[_samplesPerFrame];
            _nextFramePcm = new float[_samplesPerFrame];

            _melFreqs = InitializeHelperTables();
            _rateKNoMeanBuf = _melFreqs.Length > 0 ? new float[_melFreqs.Length] : [];
        }
        catch
        {
            ReleaseNativeHandle();
            throw;
        }
    }

    /// <summary>Finalizer ensuring native libcodec2 handle release if Dispose was not called.</summary>
    ~Codec2Stream() => ReleaseNativeHandle();

    float[] InitializeHelperTables()
    {
        float[] melFreqs = [];
        try
        {
            _c2Const = Codec2Native.c2const_create(_sourceSampleRate, 0.01f);
            if (_mode == 8)
            {
                melFreqs = new float[20];
                Codec2Native.mel_sample_freqs_kHz(melFreqs, 20, FtoMel(200f), FtoMel(3700f));
            }
            else if (_mode == 10)
            {
                melFreqs = new float[29];
                Codec2Native.n2_mel_sample_freqs_kHz(melFreqs, 29);
            }
            else if (_mode == 11)
            {
                melFreqs = new float[40];
                Codec2Native.n2_mel_sample_freqs_kHz(melFreqs, 40);
            }
        }
        catch (EntryPointNotFoundException ex)
        {
            _helperSymbolsAvailable = false;
            Log($"libcodec2 optional helper symbol unavailable; using fallback math: {ex.Message}", isRun: IsLogEnabled);
        }
        return melFreqs;
    }

    void ApplyNativeDspSettings(IntPtr codec)
    {
        if (_mode is >= 0 and <= 5)
            Codec2Native.codec2_set_lpc_post_filter(codec, _lpcPostFilter ? 1 : 0, _lpcBassBoost ? 1 : 0, 0.2f, 0.5f);
        if (_mode == 4)
            Codec2Native.codec2_set_natural_or_gray(codec, _grayCoding ? 1 : 0);
        if (_mode == 8)
        {
            Codec2Native.codec2_700c_post_filter(codec, _postFilter700c);
            Codec2Native.codec2_700c_eq(codec, _eq700c);
        }
    }

    void DecodeFrameRawLocked(int frameIndex)
    {
        Array.Copy(_frameBytes, frameIndex * _bytesPerFrame, _decodeBitsScratch, 0, _bytesPerFrame);
        float berFraction = (float)(_hfRadioBerPercent / 100.0);
        if (berFraction > 0.0001f)
        {
            InjectDeterministicBitErrors(_decodeBitsScratch, _bitsPerFrame, berFraction, frameIndex);
            Codec2Native.codec2_decode_ber(_codec, _decodeSpeechScratch, _decodeBitsScratch, berFraction);
        }
        else
        {
            Codec2Native.codec2_decode(_codec, _decodeSpeechScratch, _decodeBitsScratch);
        }
        _hasDecodedAnyFrame = true;
    }

    void DecodeFrameToFloatLocked(int frameIndex, float[] destination)
    {
        DecodeFrameRawLocked(frameIndex);
        for (int s = 0; s < _samplesPerFrame; s++)
            destination[s] = _decodeSpeechScratch[s] / 32768f;
    }

    void EnsureCurrentFrameLocked(int targetFrameIdx)
    {
        if (!_pendingWarmup && _currFrameIdx == targetFrameIdx)
            return;

        if (!_pendingWarmup && _nextFrameIdx == targetFrameIdx)
        {
            (_currFramePcm, _nextFramePcm) = (_nextFramePcm, _currFramePcm);
            _currFrameIdx = targetFrameIdx;
            _nextFrameIdx = -1;
            return;
        }

        if (_pendingWarmup)
        {
            _pendingWarmup = false;
            if (targetFrameIdx == 0 && _hasDecodedAnyFrame)
            {
                IntPtr fresh = Codec2Native.codec2_create(_mode);
                if (fresh != IntPtr.Zero)
                {
                    Codec2Native.codec2_destroy(_codec);
                    _codec = fresh;
                    ApplyNativeDspSettings(_codec);
                }
            }
            else
            {
                int warmupStart = Math.Max(0, targetFrameIdx - SeekWarmupFrames);
                for (int f = warmupStart; f < targetFrameIdx; f++)
                    DecodeFrameRawLocked(f);
            }
        }

        DecodeFrameToFloatLocked(targetFrameIdx, _currFramePcm);
        _currFrameIdx = targetFrameIdx;
        _nextFrameIdx = -1;
    }

    void EnsureNextFrameLocked(int nextFrameIdx)
    {
        if (_nextFrameIdx == nextFrameIdx)
            return;
        DecodeFrameToFloatLocked(nextFrameIdx, _nextFramePcm);
        _nextFrameIdx = nextFrameIdx;
    }

    static void InjectDeterministicBitErrors(byte[] bits, int totalBits, float berFraction, int frameIndex)
    {
        var rng = new Random(unchecked(frameIndex * 73856093 ^ 19349663));
        for (int b = 0; b < totalBits; b++)
        {
            if (rng.NextDouble() < berFraction)
            {
                int byteIdx = b >> 3;
                int bitMask = 1 << (7 - (b & 7));
                if (byteIdx < bits.Length)
                    bits[byteIdx] ^= (byte)bitMask;
            }
        }
    }

    Codec2FrameTelemetry ExtractFrameTelemetryLocked(byte[] bits)
    {
        float rawEnergy = Codec2Native.codec2_get_energy(_codec, bits);
        float energyDb = float.IsFinite(rawEnergy) && rawEnergy > 1e-7f
            ? (_mode is 8 or 10 or 11 ? rawEnergy : 10f * MathF.Log10(rawEnergy))
            : -60f;

        float f0Hz = 0f;
        string voicingState = "Unvoiced";
        float[] formants = [];
        float[] melEnv = [];
        int bitPos = 0;

        float woMin = _c2Const.Wo_min > 0f ? _c2Const.Wo_min : (2f * MathF.PI / (_sourceSampleRate * 0.02f));
        float woMax = _c2Const.Wo_max > 0f ? _c2Const.Wo_max : (2f * MathF.PI / (_sourceSampleRate * 0.0025f));

        switch (_mode)
        {
            case 0: // 3200 bps
            {
                int v0 = UnpackBits(bits, ref bitPos, 1);
                int v1 = UnpackBits(bits, ref bitPos, 1);
                int woIdx = UnpackBits(bits, ref bitPos, 7);
                _ = UnpackBits(bits, ref bitPos, 5); // energy
                int[] lspIdx = new int[LpcOrder];
                for (int i = 0; i < LpcOrder; i++) lspIdx[i] = UnpackBits(bits, ref bitPos, 5);
                bool voiced = (v0 | v1) != 0;
                voicingState = voiced ? "Voiced" : "Unvoiced";
                if (voiced) f0Hz = DecodeWoHzLocked(woIdx, 7, woMin, woMax);
                formants = DecodeLspHzLocked(lspIdx, isDiff: true, isVq: false);
                break;
            }
            case 1: // 2400 bps
            {
                int v0 = UnpackBits(bits, ref bitPos, 1);
                int v1 = UnpackBits(bits, ref bitPos, 1);
                int woEIdx = UnpackBits(bits, ref bitPos, 8);
                int[] lspIdx = UnpackScalarLspIndexes(bits, ref bitPos, gray: false);
                bool voiced = (v0 | v1) != 0;
                voicingState = voiced ? "Voiced" : "Unvoiced";
                if (voiced) f0Hz = DecodeWoEHzLocked(woEIdx, woMin, woMax);
                formants = DecodeLspHzLocked(lspIdx, isDiff: false, isVq: false);
                break;
            }
            case 2: // 1600 bps
            {
                int v0 = UnpackBits(bits, ref bitPos, 1);
                int v1 = UnpackBits(bits, ref bitPos, 1);
                int wo1 = UnpackBits(bits, ref bitPos, 7);
                _ = UnpackBits(bits, ref bitPos, 5);
                int v2 = UnpackBits(bits, ref bitPos, 1);
                int v3 = UnpackBits(bits, ref bitPos, 1);
                int wo3 = UnpackBits(bits, ref bitPos, 7);
                _ = UnpackBits(bits, ref bitPos, 5);
                int[] lspIdx = UnpackScalarLspIndexes(bits, ref bitPos, gray: false);
                bool voiced = (v0 | v1 | v2 | v3) != 0;
                voicingState = voiced ? "Voiced" : "Unvoiced";
                if (voiced) f0Hz = DecodeWoHzLocked((v2 | v3) != 0 ? wo3 : wo1, 7, woMin, woMax);
                formants = DecodeLspHzLocked(lspIdx, isDiff: false, isVq: false);
                break;
            }
            case 3: // 1400 bps
            {
                int v0 = UnpackBits(bits, ref bitPos, 1);
                int v1 = UnpackBits(bits, ref bitPos, 1);
                int woE1 = UnpackBits(bits, ref bitPos, 8);
                int v2 = UnpackBits(bits, ref bitPos, 1);
                int v3 = UnpackBits(bits, ref bitPos, 1);
                int woE3 = UnpackBits(bits, ref bitPos, 8);
                int[] lspIdx = UnpackScalarLspIndexes(bits, ref bitPos, gray: false);
                bool voiced = (v0 | v1 | v2 | v3) != 0;
                voicingState = voiced ? "Voiced" : "Unvoiced";
                if (voiced) f0Hz = DecodeWoEHzLocked((v2 | v3) != 0 ? woE3 : woE1, woMin, woMax);
                formants = DecodeLspHzLocked(lspIdx, isDiff: false, isVq: false);
                break;
            }
            case 4: // 1300 bps
            {
                int v0 = UnpackBits(bits, ref bitPos, 1);
                int v1 = UnpackBits(bits, ref bitPos, 1);
                int v2 = UnpackBits(bits, ref bitPos, 1);
                int v3 = UnpackBits(bits, ref bitPos, 1);
                int woIdx = UnpackBits(bits, ref bitPos, 7, _grayCoding);
                _ = UnpackBits(bits, ref bitPos, 5, _grayCoding);
                int[] lspIdx = UnpackScalarLspIndexes(bits, ref bitPos, _grayCoding);
                bool voiced = (v0 | v1 | v2 | v3) != 0;
                voicingState = voiced ? "Voiced" : "Unvoiced";
                if (voiced) f0Hz = DecodeWoHzLocked(woIdx, 7, woMin, woMax);
                formants = DecodeLspHzLocked(lspIdx, isDiff: false, isVq: false);
                break;
            }
            case 5: // 1200 bps
            {
                int v0 = UnpackBits(bits, ref bitPos, 1);
                int v1 = UnpackBits(bits, ref bitPos, 1);
                int woE1 = UnpackBits(bits, ref bitPos, 8);
                int v2 = UnpackBits(bits, ref bitPos, 1);
                int v3 = UnpackBits(bits, ref bitPos, 1);
                int woE3 = UnpackBits(bits, ref bitPos, 8);
                int[] vqIdx = [UnpackBits(bits, ref bitPos, 9), UnpackBits(bits, ref bitPos, 9), UnpackBits(bits, ref bitPos, 9)];
                bool voiced = (v0 | v1 | v2 | v3) != 0;
                voicingState = voiced ? "Voiced" : "Unvoiced";
                if (voiced) f0Hz = DecodeWoEHzLocked((v2 | v3) != 0 ? woE3 : woE1, woMin, woMax);
                formants = DecodeLspHzLocked(vqIdx, isDiff: false, isVq: true);
                break;
            }
            case 8: // 700C
            {
                int[] idx =
                [
                    UnpackBits(bits, ref bitPos, 9),
                    UnpackBits(bits, ref bitPos, 9),
                    UnpackBits(bits, ref bitPos, 4),
                    UnpackBits(bits, ref bitPos, 6)
                ];
                int woIdx = idx[3];
                if (woIdx == 0)
                {
                    voicingState = "Unvoiced";
                }
                else
                {
                    voicingState = "Voiced";
                    f0Hz = DecodeNewAmpLogWoHz(woIdx, 63, woMin, woMax, _sourceSampleRate);
                }
                melEnv = DecodeMelEnvelopeLocked(8, idx, out float meanDb);
                if (float.IsFinite(meanDb)) energyDb = meanDb;
                break;
            }
            case 10: // 450
            case 11: // 450PWB
            {
                int vq0 = UnpackBits(bits, ref bitPos, 9);
                int eIdx = UnpackBits(bits, ref bitPos, 3);
                int woIdx = UnpackBits(bits, ref bitPos, 6);
                int[] idx = [vq0, 0, eIdx, woIdx];

                if (woIdx == 0)
                {
                    voicingState = "Unvoiced";
                }
                else if (woIdx == 63) // 111111 = Plosive burst
                {
                    voicingState = "Plosive";
                }
                else
                {
                    voicingState = "Voiced";
                    f0Hz = DecodeNewAmpLogWoHz(woIdx, 62, woMin, woMax, _sourceSampleRate);
                }
                melEnv = DecodeMelEnvelopeLocked(_mode, idx, out float meanDb);
                if (float.IsFinite(meanDb)) energyDb = meanDb;
                break;
            }
        }

        return new Codec2FrameTelemetry(f0Hz, voicingState, energyDb, formants, melEnv);
    }

    float DecodeWoHzLocked(int index, int bits, float woMin, float woMax)
    {
        float wo;
        if (_helperSymbolsAvailable)
        {
            try
            {
                wo = Codec2Native.decode_Wo(ref _c2Const, index, bits);
                if (float.IsFinite(wo) && wo > 0f)
                    return wo * _sourceSampleRate / (2f * MathF.PI);
            }
            catch (EntryPointNotFoundException)
            {
                _helperSymbolsAvailable = false;
            }
        }
        float step = (woMax - woMin) / (1 << bits);
        wo = woMin + step * index;
        return wo * _sourceSampleRate / (2f * MathF.PI);
    }

    float DecodeWoEHzLocked(int n1, float woMin, float woMax)
    {
        if (_helperSymbolsAvailable)
        {
            try
            {
                Array.Clear(_modelBuf, 0, 16);
                Codec2Native.decode_WoE(ref _c2Const, _modelBuf, out _, _xqBuf, n1);
                float wo = BitConverter.ToSingle(_modelBuf, 0);
                if (float.IsFinite(wo) && wo > 0.001f && wo < MathF.PI)
                    return wo * _sourceSampleRate / (2f * MathF.PI);
            }
            catch (EntryPointNotFoundException)
            {
                _helperSymbolsAvailable = false;
            }
        }
        float fallbackWo = woMin + ((n1 & 0x7F) / 128f) * (woMax - woMin);
        return fallbackWo * _sourceSampleRate / (2f * MathF.PI);
    }

    static float FtoMel(float fHz) => MathF.Floor(2595f * MathF.Log10(1f + fHz / 700f) + 0.5f);

    static float DecodeNewAmpLogWoHz(int woIndex, int maxIndex, float woMin, float woMax, int sampleRate)
    {
        float logMin = MathF.Log10(MathF.Max(0.01f, woMin));
        float logMax = MathF.Log10(MathF.Max(woMin + 0.01f, woMax));
        float norm = Math.Clamp((woIndex - 1f) / Math.Max(1, maxIndex - 1), 0f, 1f);
        float wo = MathF.Pow(10f, logMin + norm * (logMax - logMin));
        return wo * sampleRate / (2f * MathF.PI);
    }

    float[] DecodeLspHzLocked(int[] indexes, bool isDiff, bool isVq)
    {
        if (!_helperSymbolsAvailable) return [];
        try
        {
            Array.Clear(_lspBuf);
            if (isVq)
                Codec2Native.decode_lsps_vq(indexes, _lspBuf, LpcOrder, 3);
            else if (isDiff)
                Codec2Native.decode_lspds_scalar(_lspBuf, indexes, LpcOrder);
            else
                Codec2Native.decode_lsps_scalar(_lspBuf, indexes, LpcOrder);

            float[] hz = new float[LpcOrder];
            float scale = _sourceSampleRate / (2f * MathF.PI);
            for (int i = 0; i < LpcOrder; i++)
                hz[i] = float.IsFinite(_lspBuf[i]) ? Math.Clamp(_lspBuf[i] * scale, 0f, _sourceSampleRate * 0.5f) : 0f;
            return hz;
        }
        catch (EntryPointNotFoundException)
        {
            _helperSymbolsAvailable = false;
            return [];
        }
    }

    float[] DecodeMelEnvelopeLocked(int mode, int[] indexes, out float meanDb)
    {
        meanDb = float.NaN;
        if (!_helperSymbolsAvailable || _melFreqs.Length == 0) return [];
        try
        {
            int k = _melFreqs.Length;
            float[] rateK = new float[k];
            Array.Clear(_rateKNoMeanBuf);
            if (mode == 8)
                Codec2Native.newamp1_indexes_to_rate_K_vec(rateK, _rateKNoMeanBuf, _melFreqs, k, out meanDb, indexes, IntPtr.Zero, _postFilter700c ? 1 : 0);
            else if (mode == 10)
                Codec2Native.newamp2_indexes_to_rate_K_vec(rateK, _rateKNoMeanBuf, _melFreqs, k, out meanDb, indexes, 1.0f);
            else
                Codec2Native.newamp2_16k_indexes_to_rate_K_vec(rateK, _rateKNoMeanBuf, _melFreqs, k, out meanDb, indexes, 1.0f);
            return rateK;
        }
        catch (EntryPointNotFoundException)
        {
            _helperSymbolsAvailable = false;
            return [];
        }
    }

    static int[] UnpackScalarLspIndexes(byte[] bits, ref int bitPos, bool gray)
    {
        int[] widths = [4, 4, 4, 4, 4, 4, 4, 3, 3, 2];
        int[] idx = new int[LpcOrder];
        for (int i = 0; i < LpcOrder; i++)
            idx[i] = UnpackBits(bits, ref bitPos, widths[i], gray);
        return idx;
    }

    static int UnpackBits(byte[] buf, ref int bitPos, int count, bool gray = false)
    {
        int value = 0;
        for (int i = 0; i < count; i++)
        {
            int byteIdx = bitPos >> 3;
            int shift = 7 - (bitPos & 7);
            int bit = byteIdx < buf.Length ? ((buf[byteIdx] >> shift) & 1) : 0;
            value = (value << 1) | bit;
            bitPos++;
        }

        if (gray)
        {
            value ^= value >> 16;
            value ^= value >> 8;
            value ^= value >> 4;
            value ^= value >> 2;
            value ^= value >> 1;
        }
        return value;
    }

    static BitSegment[] BuildBitSegments(int mode) => mode switch
    {
        0 =>
        [
            new(0, 1, BitSegmentRole.Voicing, "V0"),
            new(1, 1, BitSegmentRole.Voicing, "V1"),
            new(2, 7, BitSegmentRole.Pitch, "W0"),
            new(9, 5, BitSegmentRole.Energy, "E"),
            new(14, 50, BitSegmentRole.Formant, "10x LSP-Diff")
        ],
        1 =>
        [
            new(0, 1, BitSegmentRole.Voicing, "V0"),
            new(1, 1, BitSegmentRole.Voicing, "V1"),
            new(2, 8, BitSegmentRole.Pitch, "W0+E VQ"),
            new(10, 36, BitSegmentRole.Formant, "10x LSP"),
            new(46, 2, BitSegmentRole.Spare, "Spare")
        ],
        2 =>
        [
            new(0, 2, BitSegmentRole.Voicing, "V0..1"),
            new(2, 7, BitSegmentRole.Pitch, "W0_1"),
            new(9, 5, BitSegmentRole.Energy, "E1"),
            new(14, 2, BitSegmentRole.Voicing, "V2..3"),
            new(16, 7, BitSegmentRole.Pitch, "W0_3"),
            new(23, 5, BitSegmentRole.Energy, "E3"),
            new(28, 36, BitSegmentRole.Formant, "10x LSP")
        ],
        3 =>
        [
            new(0, 2, BitSegmentRole.Voicing, "V0..1"),
            new(2, 8, BitSegmentRole.Pitch, "W0+E1"),
            new(10, 2, BitSegmentRole.Voicing, "V2..3"),
            new(12, 8, BitSegmentRole.Pitch, "W0+E3"),
            new(20, 36, BitSegmentRole.Formant, "10x LSP")
        ],
        4 =>
        [
            new(0, 4, BitSegmentRole.Voicing, "V0..3"),
            new(4, 7, BitSegmentRole.Pitch, "W0"),
            new(11, 5, BitSegmentRole.Energy, "E"),
            new(16, 36, BitSegmentRole.Formant, "10x LSP")
        ],
        5 =>
        [
            new(0, 2, BitSegmentRole.Voicing, "V0..1"),
            new(2, 8, BitSegmentRole.Pitch, "W0+E1"),
            new(10, 2, BitSegmentRole.Voicing, "V2..3"),
            new(12, 8, BitSegmentRole.Pitch, "W0+E3"),
            new(20, 27, BitSegmentRole.Formant, "LSP 3-VQ"),
            new(47, 1, BitSegmentRole.Spare, "Spare")
        ],
        8 =>
        [
            new(0, 9, BitSegmentRole.Formant, "Mel VQ1"),
            new(9, 9, BitSegmentRole.Formant, "Mel VQ2"),
            new(18, 4, BitSegmentRole.Energy, "E"),
            new(22, 6, BitSegmentRole.Pitch, "Log-W0/V")
        ],
        10 or 11 =>
        [
            new(0, 9, BitSegmentRole.Formant, "Mel VQ1"),
            new(9, 3, BitSegmentRole.Energy, "E"),
            new(12, 6, BitSegmentRole.Pitch, "Log-W0/V/P")
        ],
        _ => []
    };

    #region Audio Streaming & Seek

    /// <summary>Decodes frames on demand and writes linearly upsampled 48 kHz stereo float audio.</summary>
    /// <param name="buffer">Destination stereo float buffer.</param>
    /// <param name="offset">Start offset in <paramref name="buffer"/>.</param>
    /// <param name="count">Number of float samples requested.</param>
    /// <returns>Number of float samples written.</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_disposed || _codec == IntPtr.Zero || _ended)
                return 0;
            if (_totalSourceSamples <= 0)
            {
                _ended = true;
                _loopController.MarkEnded();
                return 0;
            }

            int framesRequested = count / 2;
            int framesWritten = 0;

            for (int i = 0; i < framesRequested; i++)
            {
                long idx = (long)_sourcePosition;
                if (idx >= _totalSourceSamples)
                {
                    _ended = true;
                    _loopController.MarkEnded();
                    break;
                }

                int frameIdx = (int)(idx / _samplesPerFrame);
                int sampleInFrame = (int)(idx - ((long)frameIdx * _samplesPerFrame));
                EnsureCurrentFrameLocked(frameIdx);

                float s0 = _currFramePcm[sampleInFrame];
                float s1;
                if (sampleInFrame + 1 < _samplesPerFrame)
                {
                    s1 = _currFramePcm[sampleInFrame + 1];
                }
                else if (frameIdx + 1 < _frameCount)
                {
                    EnsureNextFrameLocked(frameIdx + 1);
                    s1 = _nextFramePcm[0];
                }
                else
                {
                    s1 = s0;
                }

                float frac = (float)(_sourcePosition - idx);
                float sample = s0 + ((s1 - s0) * frac);

                buffer[offset + (i * 2)] = sample;
                buffer[offset + (i * 2) + 1] = sample;
                _sourcePosition += _stepRatio;
                framesWritten++;
            }

            return framesWritten * 2;
        }
    }

    /// <summary>Seeks directly to the specified playback timestamp in O(1) with 2-frame LPC/700C warmup on next decode.</summary>
    /// <param name="position">Target playback timestamp.</param>
    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            if (_disposed || _codec == IntPtr.Zero) return;
            double clamped = Math.Clamp(position.TotalSeconds, 0.0, Duration.TotalSeconds);
            _sourcePosition = clamped * _sourceSampleRate;
            _currFrameIdx = -1;
            _nextFrameIdx = -1;
            _pendingWarmup = true;
            _ended = false;
            _loopController.ResetOnSeek(TimeSpan.FromSeconds(clamped));
        }
    }

    #endregion

    #region IChipHardwareOptions Implementation

    /// <summary>Stable hardware persistence scope key for Codec 2 vocoder preferences.</summary>
    public string HardwareScopeKey => "codec2";

    /// <summary>Returns one-click vocoder acoustic presets (Clean Vocoder, Raw Sinusoidal, HF Radio Static).</summary>
    /// <returns>Ordered list of Codec 2 presets.</returns>
    public IReadOnlyList<HardwarePresetSpec> GetHardwarePresets()
    {
        Dictionary<string, string> clean = new() { ["hf_radio_ber"] = "0.0" };
        Dictionary<string, string> raw = new() { ["hf_radio_ber"] = "0.0" };
        if (_mode is >= 0 and <= 5)
        {
            clean["lpc_post_filter"] = "true";
            clean["lpc_bass_boost"] = "true";
            raw["lpc_post_filter"] = "false";
            raw["lpc_bass_boost"] = "false";
        }
        else if (_mode == 8)
        {
            clean["post_filter_700c"] = "true";
            clean["eq_700c"] = "true";
            raw["post_filter_700c"] = "false";
            raw["eq_700c"] = "false";
        }

        return
        [
            new HardwarePresetSpec(
                Id: "clean_vocoder",
                Label: "Clean Vocoder",
                Description: "Formant post-filtering enabled with 0% simulated shortwave radio bit errors.",
                Values: clean),
            new HardwarePresetSpec(
                Id: "raw_sinusoidal",
                Label: "Raw Sinusoidal (No Filter)",
                Description: "Bypasses post-filters to expose the raw harmonic sinusoidal speech synthesis model.",
                Values: raw),
            new HardwarePresetSpec(
                Id: "hf_shortwave",
                Label: "HF Radio Static (BER 3%)",
                Description: "Simulates noisy HF shortwave propagation with 3.0% live bit error injection.",
                Values: new Dictionary<string, string> { ["hf_radio_ber"] = "3.0" })
        ];
    }

    /// <summary>Returns live Codec 2 vocoder post-filter, EQ, Gray coding, and HF radio BER simulator controls.</summary>
    /// <returns>Ordered hardware option specifications.</returns>
    public IReadOnlyList<HardwareOptionSpec> GetHardwareOptions()
    {
        lock (_sync)
        {
            List<HardwareOptionSpec> opts = [];

            if (_mode is >= 0 and <= 5)
            {
                opts.Add(new HardwareOptionSpec(
                    Id: "lpc_post_filter",
                    Label: "LPC Formant Post-Filter",
                    Description: "Enhances vocal tract formant peaks over background noise; disable to hear raw sinusoidal synthesis.",
                    Group: "Filter",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _lpcPostFilter ? "true" : "false"));

                opts.Add(new HardwareOptionSpec(
                    Id: "lpc_bass_boost",
                    Label: "LPC Bass Boost",
                    Description: "Applies low-frequency formant warmth inside the LPC post-filter.",
                    Group: "Filter",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _lpcBassBoost ? "true" : "false"));
            }

            if (_mode == 4)
            {
                opts.Add(new HardwareOptionSpec(
                    Id: "gray_coding",
                    Label: "Gray Bit Coding (Mode 1300)",
                    Description: "Uses Gray code bit mapping for HF radio resilience; disable for natural-binary captures.",
                    Group: "Radio",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _grayCoding ? "true" : "false"));
            }

            if (_mode == 8)
            {
                opts.Add(new HardwareOptionSpec(
                    Id: "post_filter_700c",
                    Label: "700C Spectral Post-Filter",
                    Description: "Toggles the NewAmp1 formant enhancement filter for 700C vocoder speech.",
                    Group: "Filter",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _postFilter700c ? "true" : "false"));

                opts.Add(new HardwareOptionSpec(
                    Id: "eq_700c",
                    Label: "700C Adaptive Equalizer",
                    Description: "Enables NewAmp1 adaptive spectral equalization across the 20 Mel bands.",
                    Group: "Filter",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _eq700c ? "true" : "false"));
            }

            opts.Add(new HardwareOptionSpec(
                Id: "hf_radio_ber",
                Label: "HF Shortwave BER Simulator",
                Description: "Injects simulated shortwave radio bit errors (0..15%) into the raw bitstream via codec2_decode_ber.",
                Group: "Radio",
                Unit: "%",
                Kind: HardwareOptionKind.Range,
                Min: 0.0,
                Max: 15.0,
                Step: 0.5,
                CurrentValue: _hfRadioBerPercent.ToString("0.0", CultureInfo.InvariantCulture),
                PersistPreference: false));

            return opts;
        }
    }

    /// <summary>Applies a vocoder DSP or HF BER option live to the active native handle without re-decoding the file.</summary>
    /// <param name="optionId">Option identifier.</param>
    /// <param name="value">Invariant string value.</param>
    /// <returns>True when recognized and applied.</returns>
    public bool ApplyHardwareOption(string optionId, string value)
    {
        lock (_sync)
        {
            if (_disposed || _codec == IntPtr.Zero) return false;
            switch (optionId)
            {
                case "lpc_post_filter":
                    if (!bool.TryParse(value, out bool lpcPf)) return false;
                    _lpcPostFilter = lpcPf;
                    break;
                case "lpc_bass_boost":
                    if (!bool.TryParse(value, out bool bass)) return false;
                    _lpcBassBoost = bass;
                    break;
                case "gray_coding":
                    if (!bool.TryParse(value, out bool gray)) return false;
                    _grayCoding = gray;
                    break;
                case "post_filter_700c":
                    if (!bool.TryParse(value, out bool pf700)) return false;
                    _postFilter700c = pf700;
                    break;
                case "eq_700c":
                    if (!bool.TryParse(value, out bool eq700)) return false;
                    _eq700c = eq700;
                    break;
                case "hf_radio_ber":
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double ber)) return false;
                    _hfRadioBerPercent = Math.Clamp(ber, 0.0, 15.0);
                    break;
                default:
                    return false;
            }

            ApplyNativeDspSettings(_codec);
            _nextFrameIdx = -1;
            _cachedTelemetryFrameIdx = -1;
            return true;
        }
    }

    #endregion

    #region IRichCultureMetadata & IMathWaveTelemetry Implementations

    /// <summary>Returns Codec 2 header metadata, frame dimensions, and exact compression ratios (40x..3136x).</summary>
    /// <returns>Immutable rich culture snapshot.</returns>
    public RichCultureSnapshot GetCultureMetadata()
    {
        lock (_sync)
        {
            int frameMs = _samplesPerFrame * 1000 / Math.Max(1, _sourceSampleRate);
            double cdRatio = Codec2Native.CompressionRatioVsCdWav(_mode);
            double pcmRatio = Codec2Native.CompressionRatioVsSourcePcm(_mode);

            List<CultureField> fields =
            [
                new("Decoder Engine", "libcodec2", "Engine"),
                new("Header Version", $"v{_versionMajor}.{_versionMinor}", "Container", Monospace: true),
                new("Header Flags", $"0x{_flags:X2}", "Container", Monospace: true),
                new("Vocoder Mode", $"{_modeLabel} ({_bitrateBps} bps)", "Vocoder"),
                new("Native Sample Rate", $"{_sourceSampleRate} Hz Mono", "Vocoder"),
                new("Frame Geometry", $"{_bitsPerFrame} bits ({_bytesPerFrame} B) / {frameMs} ms", "Vocoder", Monospace: true),
                new("Total Speech Frames", _frameCount.ToString(CultureInfo.InvariantCulture), "Vocoder"),
                new("Compression vs Source PCM", $"{pcmRatio:0}x", "Compression"),
                new("Compression vs CD Stereo WAV", $"{cdRatio:0}x", "Compression")
            ];

            const int cdPcmBytesPerSec = 44100 * 2 * 2;
            var compression = new CompressionStats(
                OriginalBytes: _originalFileBytes,
                UnpackedBytes: _originalFileBytes,
                ReferenceDuration: Duration,
                PcmBytesPerSec: cdPcmBytesPerSec,
                ExactRatioOverride: cdRatio);

            return new RichCultureSnapshot(
                FormatKey: "c2",
                Title: $"Codec 2 ({_modeLabel} bps)",
                Artist: "David Rowe (VK5DGR) Open-Source Vocoder",
                OriginalFileBytes: _originalFileBytes,
                DecodedPcmBytesPerSecond: cdPcmBytesPerSec,
                Compression: compression,
                Fields: fields);
        }
    }

    /// <summary>Lazily extracts and returns O(1) current-frame bitstream, pitch, voicing/plosive state, LSP formants, and Mel envelope.</summary>
    /// <returns>Telemetry snapshot containing a <see cref="BitstreamVisualBlock"/> and live vocoder register table.</returns>
    public MathWaveTelemetrySnapshot? GetMathWaveTelemetry()
    {
        lock (_sync)
        {
            if (_disposed || _codec == IntPtr.Zero || _frameCount <= 0)
                return null;

            int frameIdx = Math.Clamp((int)(_sourcePosition / Math.Max(1, _samplesPerFrame)), 0, _frameCount - 1);

            if (_cachedTelemetryFrameIdx != frameIdx
                || Math.Abs(_cachedTelemetryBer - _hfRadioBerPercent) > 0.0001
                || _cachedTelemetryGray != _grayCoding
                || _cachedTelemetryPf700c != _postFilter700c)
            {
                byte[] frameBuf = new byte[_bytesPerFrame];
                Array.Copy(_frameBytes, frameIdx * _bytesPerFrame, frameBuf, 0, _bytesPerFrame);

                float berFraction = (float)(_hfRadioBerPercent / 100.0);
                if (berFraction > 0.0001f)
                    InjectDeterministicBitErrors(frameBuf, _bitsPerFrame, berFraction, frameIdx);

                _cachedTelemetry = ExtractFrameTelemetryLocked(frameBuf);
                _cachedTelemetryRawFrame = frameBuf;
                _cachedTelemetryFrameIdx = frameIdx;
                _cachedTelemetryBer = _hfRadioBerPercent;
                _cachedTelemetryGray = _grayCoding;
                _cachedTelemetryPf700c = _postFilter700c;
            }

            Codec2FrameTelemetry ft = _cachedTelemetry;
            byte[] rawFrame = _cachedTelemetryRawFrame;

            string hexBits = Convert.ToHexString(rawFrame);
            string pitchText = ft.FundamentalHz > 1f
                ? $"{ft.FundamentalHz.ToString("F1", CultureInfo.InvariantCulture)} Hz"
                : "--";
            string formantSummary = ft.FormantHz.Length >= 5
                ? $"F1~{ft.FormantHz[0].ToString("F0", CultureInfo.InvariantCulture)} / F2~{ft.FormantHz[2].ToString("F0", CultureInfo.InvariantCulture)} / F3~{ft.FormantHz[4].ToString("F0", CultureInfo.InvariantCulture)} Hz"
                : (ft.MelEnvelopeDb.Length > 0 ? $"{ft.MelEnvelopeDb.Length}-band Mel Envelope" : "--");

            List<IReadOnlyList<string>> rows =
            [
                ["Frame Index", $"{frameIdx + 1} / {_frameCount}"],
                ["Raw Hex Bytes", hexBits],
                ["Excitation State", ft.VoicingState],
                ["Fundamental Pitch (F0)", pitchText],
                ["Frame Energy", $"{ft.EnergyDb.ToString("F1", CultureInfo.InvariantCulture)} dB"],
                ["Vocal Tract Spectrum", formantSummary],
                ["HF Radio BER Sim", $"{_hfRadioBerPercent.ToString("0.0", CultureInfo.InvariantCulture)}%"]
            ];

            string subtitle = $"Codec 2 Mode {_modeLabel} ({_bitrateBps} bps) | {_bitsPerFrame} bits/frame | {ft.VoicingState} | F0 {pitchText}";
            var table = new LiveTelemetryTable(
                Subtitle: subtitle,
                Columns: ["Vocoder Parameter", "Live Value"],
                Rows: rows);

            var bitBlock = new BitstreamVisualBlock(
                Title: $"Live {_bitsPerFrame}-Bit Vocoder Frame",
                Group: "Telecom",
                ModeName: _modeLabel,
                BitrateBps: _bitrateBps,
                FrameBits: _bitsPerFrame,
                Segments: _bitSegments,
                RawFrameBytes: rawFrame,
                FundamentalHz: ft.FundamentalHz,
                VoicingState: ft.VoicingState,
                EnergyDb: ft.EnergyDb,
                FormantHz: ft.FormantHz,
                MelEnvelopeDb: ft.MelEnvelopeDb,
                Caption: Strings.ChipLabCaptionBitstream);

            return new MathWaveTelemetrySnapshot($"Codec 2 · {_modeLabel} bps", table, [bitBlock]);
        }
    }

    #endregion

    void ReleaseNativeHandle()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_codec != IntPtr.Zero)
            {
                Codec2Native.codec2_destroy(_codec);
                _codec = IntPtr.Zero;
            }
        }
    }

    /// <summary>Releases the native libcodec2 vocoder handle.</summary>
    public void Dispose()
    {
        ReleaseNativeHandle();
        GC.SuppressFinalize(this);
    }
}
