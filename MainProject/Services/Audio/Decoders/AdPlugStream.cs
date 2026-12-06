using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>P/Invoke bindings for the bundled AdPlug + Nuked OPL3 + CSurroundopl native bridge (<c>mcp_adplug.dll</c>).</summary>
internal static class AdPlugNative
{
    const string Dll = "mcp_adplug";

    public const int ModeOpl3Nuked = 0;
    public const int ModeOpl2Mono = 1;
    public const int ModeSurroundOpl3 = 2;

    public const int LoopPlayOnce = 0;
    public const int LoopInfinite = 1;
    public const int LoopSmartFade = 2;

    public const int MaxChannels = 18;

    [StructLayout(LayoutKind.Sequential)]
    public struct AdPlugInfo
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]
        public byte[] Filetype;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public byte[] Title;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public byte[] Author;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2048)]
        public byte[] Desc;

        public uint DurationMs;
        public uint SubsongCount;
        public uint CurrentSubsong;
        public uint PatternCount;
        public uint OrderCount;
        public uint InstrumentCount;
        public float RefreshHz;
        public byte IsOpl3;
        public byte UsesRhythmMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OplOpState
    {
        public byte Mult;
        public byte Tl;
        public byte Ar;
        public byte Dr;
        public byte Sl;
        public byte Rr;
        public byte Ws;
        public byte Ksl;
        public byte Am;
        public byte Vib;
        public byte Egt;
        public byte Ksr;
        public byte EgStage;
        public ushort EgOut;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OplChannelState
    {
        public ushort FNum;
        public byte Block;
        public byte KeyOn;
        public byte Fb;
        public byte Con;
        public byte Alg;
        public byte ChType;
        public byte PanBits;
        public float FreqHz;
        public float PeakLevel;
        public OplOpState OpMod;
        public OplOpState OpCar;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct AdPlugTelemetry
    {
        public uint Order;
        public uint Pattern;
        public uint Row;
        public uint Speed;
        public float RefreshHz;
        public byte Opl3Mode;
        public byte RhythmReg;
        public byte FourOpReg;
        public byte ActiveChannels;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = MaxChannels)]
        public OplChannelState[] Ch;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 512)]
        public byte[] RawRegs;
    }

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mcp_adplug_open_file(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string utf8Path,
        int sampleRate,
        int hwMode);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_adplug_close(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_adplug_render_f32(
        IntPtr ctx,
        float[] stereoOut,
        int frames,
        out int outEnded,
        out int outLoopCount);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_adplug_seek_ms(IntPtr ctx, uint ms);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_adplug_select_subsong(IntPtr ctx, int subsong);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint mcp_adplug_get_subsong_duration_ms(IntPtr ctx, int subsong);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_adplug_set_hw_mode(IntPtr ctx, int hwMode);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_adplug_set_loop_policy(
        IntPtr ctx,
        int loopMode,
        uint maxLoops,
        uint maxMs,
        uint fadeMs);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_adplug_set_mute_mask(IntPtr ctx, uint muteMask);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint mcp_adplug_get_mute_mask(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_adplug_get_info(IntPtr ctx, out AdPlugInfo outInfo);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_adplug_get_instrument_name(IntPtr ctx, uint idx, byte[] buf, int bufLen);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_adplug_get_telemetry(IntPtr ctx, out AdPlugTelemetry outTel);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_adplug_read_channel_scope(IntPtr ctx, int ch, float[] outMono, int maxSamples);

    /// <summary>Decodes a NUL-terminated UTF-8 byte buffer into a trimmed managed string.</summary>
    /// <param name="buffer">Fixed-size native UTF-8 byte buffer.</param>
    /// <returns>Decoded string without trailing NUL padding.</returns>
    public static string ReadUtf8(byte[]? buffer)
    {
        if (buffer is null || buffer.Length == 0) return string.Empty;
        int len = Array.IndexOf(buffer, (byte)0);
        if (len < 0) len = buffer.Length;
        return len == 0 ? string.Empty : Encoding.UTF8.GetString(buffer, 0, len).Trim();
    }
}

/// <summary>
/// Live in-process AdPlug OPL2/OPL3 FM synthesizer decoder backed by Nuked OPL3 (<c>mcp_adplug.dll</c>) at native 48 kHz.
/// Supports all 56 AdPlug replayers (61 extensions), UTF-8 Windows paths with companion bank loading, click-free 9/18-channel
/// mute/solo and per-channel Corrscope PCM, dynamic Rhythm Mode drum relabeling, OPL3/OPL2/Surround live switching,
/// and real-time FM operator topology and mathematical equation telemetry.
/// </summary>
public sealed class AdPlugStream :
    IAudioTrackStream,
    IRichCultureMetadata,
    IChipHardwareOptions,
    IChipChannelStream,
    ILoopPolicyStream,
    IMathWaveTelemetry
{
    const bool IsLogEnabled = true;
    const int Opl2ChannelCount = 9;
    const int Opl3ChannelCount = 18;
    const int MaxVisualFmBlocks = 4;
    const int PcmBytesPerSecond = AppConstants.MasterSampleRate * AppConstants.MasterChannels * 2;

    static readonly float[] MultTable = [0.5f, 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f, 10f, 10f, 12f, 12f, 15f, 15f];
    static readonly string[] WaveformNames =
    [
        "WS0 Sine",
        "WS1 Half-Sine",
        "WS2 Abs-Sine",
        "WS3 Pulse-Sine",
        "WS4 Double-Sine",
        "WS5 Abs-Double",
        "WS6 Square",
        "WS7 Derived Sq"
    ];
    static readonly string[] WaveformMathSymbols = ["sin", "hsin", "|sin|", "psin", "dsin", "|dsin|", "sq", "dsq"];
    static readonly string[] AdsrStages = ["Attack", "Decay", "Sustain", "Release"];
    static readonly string[] NoteNames = ["C-", "C#", "D-", "D#", "E-", "F-", "F#", "G-", "G#", "A-", "A#", "B-"];

    readonly object _sync = new();
    readonly ChipChannelScopeMixer _channelMixer;
    readonly LoopPolicyController _loopController = new(AppConstants.MasterSampleRate, naturallyLoops: true);
    readonly string _formatKey;
    readonly long _originalFileBytes;

    IntPtr _ctx;
    string? _stagedTempDir;
    bool _disposed;
    volatile bool _ended;
    long _renderedFrames;
    int _lastNativeLoopCount;

    float[] _renderScratch = [];
    float[] _scopeScratch = new float[2048];

    // Cached static & subsong metadata
    string _filetype = "AdPlug OPL";
    string _title = string.Empty;
    string _author = string.Empty;
    string _desc = string.Empty;
    string? _comment;
    TimeSpan _duration;
    int _subsongCount = 1;
    int _currentSubsong;
    SubsongInfo[] _subsongs = [];
    string[] _instrumentNames = [];
    uint _patternCount;
    uint _orderCount;
    float _refreshHz = 70f;
    bool _isOpl3;
    bool _usesRhythmMode;
    int _activeChannelCount = Opl2ChannelCount;
    int _hwMode = AdPlugNative.ModeOpl3Nuked;

    // Last telemetry snapshot cache for channel metadata
    AdPlugNative.AdPlugTelemetry _lastTelemetry;

    /// <summary>Output IEEE float stereo 48 kHz wave format.</summary>
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

    /// <summary>Display name of the AdPlug backend and detected OPL format.</summary>
    public string DecoderName => $"AdPlug ({_filetype})";

    /// <summary>Reported playback duration of the active subsong.</summary>
    public TimeSpan Duration => _duration;

    /// <summary>Indicates random-access seeking is supported.</summary>
    public bool CanSeek => true;

    /// <summary>True once playback has ended under the active loop policy.</summary>
    public bool IsEnded => _ended;

    /// <summary>Formatted embedded description and instrument summary.</summary>
    public string? EmbeddedComment => _comment;

    /// <summary>Total number of selectable subsongs in this OPL file.</summary>
    public int SubsongCount => _subsongCount;

    /// <summary>Zero-based index of the currently active subsong.</summary>
    public int CurrentSubsong => _currentSubsong;

    /// <summary>Current playback position calculated from rendered 48 kHz frames.</summary>
    public TimeSpan Position
    {
        get
        {
            lock (_sync)
            {
                return TimeSpan.FromSeconds((double)_renderedFrames / AppConstants.MasterSampleRate);
            }
        }
    }

    #region ILoopPolicyStream Properties

    /// <summary>OPL tracker and DOS game music naturally loops at song boundaries.</summary>
    public bool NaturallyLoops => _loopController.NaturallyLoops;

    /// <summary>Intro duration preceding the loop point (not separately exposed by AdPlug).</summary>
    public TimeSpan? IntroDuration => null;

    /// <summary>Single loop cycle duration when known from AdPlug's song length scan.</summary>
    public TimeSpan? LoopDuration => _duration > TimeSpan.Zero ? _duration : null;

    /// <summary>AdPlug formats do not embed explicit fade durations.</summary>
    public TimeSpan? EmbeddedFadeDuration => null;

    /// <summary>Number of complete loop cycles elapsed since playback started.</summary>
    public int CompletedLoops
    {
        get
        {
            lock (_sync)
            {
                return _loopController.CompletedLoops;
            }
        }
    }

    /// <summary>True while executing the smart fade-out ramp.</summary>
    public bool IsFadingOut
    {
        get
        {
            lock (_sync)
            {
                return _loopController.IsFadingOut;
            }
        }
    }

    /// <summary>Currently active loop termination policy (defaults to <see cref="LoopPolicyMode.PlayOnce"/>).</summary>
    public LoopPolicyMode ActiveLoopPolicy
    {
        get
        {
            lock (_sync)
            {
                return _loopController.ActiveLoopPolicy;
            }
        }
    }

    /// <summary>True once playback has finished under the active loop policy.</summary>
    public bool HasReachedPolicyEnd => _ended || _loopController.HasReachedPolicyEnd;

    /// <summary>Localized loop status badge.</summary>
    public string LoopStatusBadge
    {
        get
        {
            lock (_sync)
            {
                return _loopController.LoopStatusBadge;
            }
        }
    }

    /// <summary>Applies a new loop policy configuration to both the C# controller and native AdPlug loop state.</summary>
    /// <param name="config">Loop policy configuration to activate.</param>
    public void ApplyLoopPolicy(LoopPolicyConfig config)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return;
            _loopController.ApplyPolicy(config);
            _lastNativeLoopCount = 0;
            _ended = false;
            SyncNativeLoopPolicyLocked();
        }
    }

    #endregion

    #region IChipChannelStream Properties

    /// <summary>Number of currently audible OPL channels after mute/solo masking.</summary>
    public int ActiveVoiceCount
    {
        get
        {
            lock (_sync)
            {
                return _channelMixer.AudibleChannelCount;
            }
        }
    }

    /// <summary>True because Nuked OPL3 exposes isolated per-channel Corrscope PCM buffers.</summary>
    public bool SupportsPerChannelScope => _channelMixer.SupportsPerChannelScope;

    /// <summary>Sample rate of per-channel Corrscope audio (48,000 Hz).</summary>
    public int ScopeSampleRate => _channelMixer.ScopeSampleRate;

    #endregion

    /// <summary>Opens an OPL2/OPL3 music file via <c>mcp_adplug.dll</c> using UTF-8 Windows path handling.</summary>
    /// <param name="filePath">Absolute path to the OPL music file (supports companion <c>.bnk</c>/<c>.ins</c> files).</param>
    public AdPlugStream(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"OPL audio file not found: '{filePath}'.", filePath);

        _originalFileBytes = new FileInfo(filePath).Length;
        _formatKey = Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(_formatKey)) _formatKey = "opl";

        _ctx = AdPlugNative.mcp_adplug_open_file(filePath, AppConstants.MasterSampleRate, _hwMode);
        if (_ctx == IntPtr.Zero)
        {
            try
            {
                Log($"AdPlug direct open returned null for '{Path.GetFileName(filePath)}'; attempting Tier 2 staged companion copy.", isRun: IsLogEnabled);
                var (stagedPath, stageDir) = AudioDecoderFactory.StageFileWithCompanionsForNativeOpen(filePath);
                _stagedTempDir = stageDir;
                _ctx = AdPlugNative.mcp_adplug_open_file(stagedPath, AppConstants.MasterSampleRate, _hwMode);
                if (_ctx == IntPtr.Zero)
                {
                    AudioDecoderFactory.TryCleanStagePath(_stagedTempDir, isDirectory: true);
                    _stagedTempDir = null;
                }
            }
            catch (Exception stageEx)
            {
                Log($"AdPlug Tier 2 staging failed for '{Path.GetFileName(filePath)}': {stageEx.Message}", isRun: IsLogEnabled);
            }

            if (_ctx == IntPtr.Zero)
                throw new InvalidDataException($"mcp_adplug could not open '{Path.GetFileName(filePath)}'.");
        }

        try
        {
            RefreshMetadataLocked();
            _activeChannelCount = _isOpl3 ? Opl3ChannelCount : Opl2ChannelCount;
            _channelMixer = new ChipChannelScopeMixer(_activeChannelCount, AppConstants.MasterSampleRate, enableScope: true);
            SyncNativeLoopPolicyLocked();
            Log($"Opened AdPlug '{Path.GetFileName(filePath)}' ({_filetype}, {_activeChannelCount}ch, {_duration.TotalSeconds:F1}s, {_subsongCount} subsongs)", isRun: IsLogEnabled);
        }
        catch (Exception ex)
        {
            Log($"AdPlugStream initialization failed for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            Dispose();
            throw;
        }
    }

    /// <summary>Finalizer ensuring native <c>mcp_adplug</c> resources are released if <see cref="Dispose"/> was not called.</summary>
    ~AdPlugStream() => DisposeNative();

    #region Audio Rendering, Seeking & Subsongs

    /// <summary>Renders 48 kHz interleaved stereo float32 PCM and updates per-channel Corrscope ring buffers.</summary>
    /// <param name="buffer">Destination float buffer.</param>
    /// <param name="offset">Start index in <paramref name="buffer"/>.</param>
    /// <param name="count">Number of float samples (frames * 2) requested.</param>
    /// <returns>Number of float samples written, or <c>0</c> after stream termination.</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || _ended || count <= 0)
                return 0;

            int frames = count / AppConstants.MasterChannels;
            if (frames <= 0) return 0;

            int floatCount = frames * AppConstants.MasterChannels;
            if (_renderScratch.Length < floatCount)
                _renderScratch = new float[floatCount];

            int renderedFrames = AdPlugNative.mcp_adplug_render_f32(
                _ctx,
                _renderScratch,
                frames,
                out int nativeEnded,
                out int nativeLoopCount);

            if (renderedFrames <= 0)
            {
                _ended = true;
                _loopController.MarkEnded();
                return 0;
            }

            if (nativeLoopCount > _lastNativeLoopCount)
            {
                int delta = nativeLoopCount - _lastNativeLoopCount;
                _lastNativeLoopCount = nativeLoopCount;
                for (int i = 0; i < delta; i++)
                    _loopController.NotifyLoopCompleted();
            }

            _renderedFrames += renderedFrames;
            _loopController.AdvanceFrames(renderedFrames);

            Span<float> stereoSpan = _renderScratch.AsSpan(0, renderedFrames * AppConstants.MasterChannels);
            bool fadeEnded = _loopController.ApplyFade(stereoSpan, renderedFrames);

            stereoSpan.CopyTo(buffer.AsSpan(offset));
            PullPerChannelScopesLocked(renderedFrames);

            if (fadeEnded || (nativeEnded != 0 && !_loopController.ShouldLoop))
            {
                _ended = true;
                _loopController.MarkEnded();
            }

            return renderedFrames * AppConstants.MasterChannels;
        }
    }

    /// <summary>Seeks playback to the requested timeline position.</summary>
    /// <param name="position">Target playback timestamp.</param>
    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return;
            double maxMs = _duration > TimeSpan.Zero ? _duration.TotalMilliseconds : 600_000.0;
            uint targetMs = (uint)Math.Clamp(position.TotalMilliseconds, 0.0, maxMs);
            AdPlugNative.mcp_adplug_seek_ms(_ctx, targetMs);
            _renderedFrames = (long)Math.Round(targetMs * AppConstants.MasterSampleRate / 1000.0);
            _channelMixer.ClearScopes();
            _loopController.ResetOnSeek(TimeSpan.FromMilliseconds(targetMs));
            _ended = false;
        }
    }

    /// <summary>Switches playback to another subsong inside multi-tune OPL formats (such as <c>.d00</c>, <c>.adl</c>, <c>.rix</c>, <c>.laa</c>, <c>.xmi</c>).</summary>
    /// <param name="index">Zero-based subsong index.</param>
    /// <returns>True when the subsong switch succeeded; otherwise false.</returns>
    public bool SelectSubsong(int index)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || index < 0 || index >= _subsongCount)
                return false;

            if (AdPlugNative.mcp_adplug_select_subsong(_ctx, index) == 0)
                return false;

            _currentSubsong = index;
            _renderedFrames = 0;
            _lastNativeLoopCount = 0;
            _ended = false;
            _channelMixer.ClearScopes();
            _loopController.ResetOnSeek(TimeSpan.Zero);
            RefreshMetadataLocked();
            return true;
        }
    }

    #endregion

    #region IChipChannelStream & Legacy Channel Controls

    /// <summary>
    /// Returns live snapshots for all active OPL channels (9ch OPL2 or 18ch OPL3).
    /// Dynamically relabels channels 7–9 to <c>BD</c>, <c>SD/HH</c>, and <c>TOM/TC</c> whenever Rhythm Mode (<c>0xBD bit 5</c>) is active.
    /// </summary>
    /// <returns>Ordered list of OPL channel descriptors and live levels.</returns>
    public IReadOnlyList<ChipChannelInfo> GetChipChannels()
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return [];
            RefreshTelemetryLocked();

            int count = _activeChannelCount;
            bool rhythmActive = (_lastTelemetry.RhythmReg & 0x20) != 0;
            ChipChannelInfo[] result = new ChipChannelInfo[count];

            for (int i = 0; i < count; i++)
            {
                AdPlugNative.OplChannelState ch = _lastTelemetry.Ch[i];
                bool audible = _channelMixer.IsAudible(i);
                _channelMixer.GetChannelVu(i, out float vuL, out float vuR);
                if (!audible)
                {
                    vuL = 0f;
                    vuR = 0f;
                }

                string name = FormatChannelName(i, rhythmActive, _isOpl3);
                string group = i < Opl2ChannelCount
                    ? (rhythmActive && i >= 6 ? "OPL2 Rhythm" : "OPL Bank 0")
                    : "OPL3 Bank 1";
                string badge = FormatChannelBadge(i, ch, rhythmActive);
                bool activeTone = ch.KeyOn != 0 || ch.OpCar.EgOut < 440;
                float freqHz = activeTone && ch.FreqHz is > 15f and < 20000f ? ch.FreqHz : 0f;
                string noteText = FormatRhythmOrNote(i, ch, rhythmActive, _lastTelemetry.RhythmReg, freqHz);

                result[i] = new ChipChannelInfo(
                    Index: i,
                    Name: name,
                    Group: group,
                    HardwareBadge: badge,
                    Muted: !audible,
                    Soloed: _channelMixer.IsSoloed(i),
                    VuLeft: vuL,
                    VuRight: vuR,
                    ActiveNoteText: noteText,
                    FrequencyHz: freqHz);
            }

            return result;
        }
    }

    /// <summary>Mutes or unmutes a single OPL channel click-free at the Nuked OPL3 mix stage.</summary>
    /// <param name="channelIndex">Zero-based OPL channel index.</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public void SetChipChannelMute(int channelIndex, bool muted)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || !_channelMixer.SetMute(channelIndex, muted)) return;
            SyncNativeMuteMaskLocked();
        }
    }

    /// <summary>Toggles solo isolation on a single OPL channel.</summary>
    /// <param name="channelIndex">Zero-based OPL channel index.</param>
    public void ToggleChipChannelSolo(int channelIndex) => SoloChannel(channelIndex);

    /// <summary>Inverts mute state across all active OPL channels.</summary>
    public void InvertChipChannelMute() => InvertChannelMutes();

    /// <summary>Unmutes every OPL channel and clears solo state.</summary>
    public void ResetChipChannelMutes() => UnmuteAllChannels();

    /// <summary>Copies the most recent mono waveform samples for an OPL channel without advancing the ring buffer.</summary>
    /// <param name="channelIndex">Zero-based OPL channel index.</param>
    /// <param name="destination">Destination span receiving mono float samples.</param>
    /// <returns>Number of samples copied.</returns>
    public int CopyChannelScope(int channelIndex, Span<float> destination) =>
        _channelMixer.CopyChannelScope(channelIndex, destination);

    /// <summary>Toggles mute state on one OPL channel.</summary>
    /// <param name="channel">Zero-based OPL channel index.</param>
    /// <returns>True when updated.</returns>
    public bool ToggleChannelMute(int channel)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || !_channelMixer.ToggleMute(channel)) return false;
            SyncNativeMuteMaskLocked();
            return true;
        }
    }

    /// <summary>Toggles solo isolation on one OPL channel.</summary>
    /// <param name="channel">Zero-based OPL channel index.</param>
    /// <returns>True when updated.</returns>
    public bool SoloChannel(int channel)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || !_channelMixer.ToggleSolo(channel)) return false;
            SyncNativeMuteMaskLocked();
            return true;
        }
    }

    /// <summary>Inverts mute state across all OPL channels.</summary>
    /// <returns>True when updated.</returns>
    public bool InvertChannelMutes()
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || !_channelMixer.InvertMutes()) return false;
            SyncNativeMuteMaskLocked();
            return true;
        }
    }

    /// <summary>Applies a mute predicate across all OPL channels.</summary>
    /// <param name="shouldMute">Predicate receiving channel index and total channel count.</param>
    /// <returns>True when updated.</returns>
    public bool SetChannelMuteMask(Func<int, int, bool> shouldMute)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || !_channelMixer.SetMuteMask(shouldMute)) return false;
            SyncNativeMuteMaskLocked();
            return true;
        }
    }

    /// <summary>Unmutes all OPL channels.</summary>
    public void UnmuteAllChannels()
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return;
            _channelMixer.ResetMutes();
            SyncNativeMuteMaskLocked();
        }
    }

    #endregion

    #region IChipHardwareOptions Implementation

    /// <summary>Stable hardware persistence scope key for AdPlug OPL preferences.</summary>
    public string HardwareScopeKey => "adplug";

    /// <summary>Returns one-click OPL hardware era presets (OPL2 Mono 1987, OPL3 Stereo, AdLib Harmonic Surround).</summary>
    /// <returns>Ordered list of OPL hardware presets.</returns>
    public IReadOnlyList<HardwarePresetSpec> GetHardwarePresets() =>
    [
        new HardwarePresetSpec(
            Id: "opl2_mono",
            Label: "OPL2 Mono (AdLib 1987)",
            Description: "Authentic 1987 AdLib YM3812 9-channel mono FM synthesis with OPL3 extensions gated off.",
            Values: new Dictionary<string, string> { ["hw_mode"] = "opl2_mono" }),
        new HardwarePresetSpec(
            Id: "opl3_nuked",
            Label: "OPL3 Stereo (Nuked YMF262)",
            Description: "Cycle-accurate Nuked OPL3 (YMF262) supporting 18 channels, 4-operator FM, and native stereo panning.",
            Values: new Dictionary<string, string> { ["hw_mode"] = "opl3_nuked" }),
        new HardwarePresetSpec(
            Id: "surround_opl3",
            Label: "AdLib Harmonic Surround",
            Description: "Dual Nuked OPL chips in CSurroundopl harmonic detune (+freq/128) for lush stereo width on classic OPL2 tracks.",
            Values: new Dictionary<string, string> { ["hw_mode"] = "surround_opl3" })
    ];

    /// <summary>Returns live OPL hardware topology controls.</summary>
    /// <returns>Ordered list of hardware option specifications.</returns>
    public IReadOnlyList<HardwareOptionSpec> GetHardwareOptions()
    {
        lock (_sync)
        {
            string current = _hwMode switch
            {
                AdPlugNative.ModeOpl2Mono => "opl2_mono",
                AdPlugNative.ModeSurroundOpl3 => "surround_opl3",
                _ => "opl3_nuked"
            };

            return
            [
                new HardwareOptionSpec(
                    Id: "hw_mode",
                    Label: "OPL Chip & Stereo Mode",
                    Description: "Switches live between cycle-accurate Nuked OPL3 stereo, authentic 1987 YM3812 OPL2 mono, and dual-chip Harmonic Surround.",
                    Group: "Chip",
                    Unit: "",
                    Kind: HardwareOptionKind.Choice,
                    Choices:
                    [
                        new("opl3_nuked", "OPL3 Stereo (Nuked YMF262)"),
                        new("opl2_mono", "OPL2 Mono (AdLib 1987)"),
                        new("surround_opl3", "AdLib Harmonic Surround")
                    ],
                    CurrentValue: current)
            ];
        }
    }

    /// <summary>Applies a hardware option update directly to the running OPL chip without restarting playback.</summary>
    /// <param name="optionId">Hardware option identifier.</param>
    /// <param name="value">Invariant string value.</param>
    /// <returns>True if recognized and applied.</returns>
    public bool ApplyHardwareOption(string optionId, string value)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || optionId != "hw_mode")
                return false;

            int mode = value switch
            {
                "opl3_nuked" => AdPlugNative.ModeOpl3Nuked,
                "opl2_mono" => AdPlugNative.ModeOpl2Mono,
                "surround_opl3" => AdPlugNative.ModeSurroundOpl3,
                _ => -1
            };
            if (mode < 0) return false;

            if (AdPlugNative.mcp_adplug_set_hw_mode(_ctx, mode) == 0)
                return false;

            _hwMode = mode;
            int targetChannels = _hwMode == AdPlugNative.ModeOpl2Mono
                ? Opl2ChannelCount
                : (_isOpl3 ? Opl3ChannelCount : Opl2ChannelCount);
            ResizeChannelsIfNeededLocked(targetChannels);
            return true;
        }
    }

    #endregion

    #region IRichCultureMetadata, IMathWaveTelemetry & Tracker Snapshot

    /// <summary>Returns rich OPL cultural metadata including format type, subsongs, description, instrument greetings, and compression ratio.</summary>
    /// <returns>Immutable culture metadata snapshot.</returns>
    public RichCultureSnapshot GetCultureMetadata()
    {
        lock (_sync)
        {
            string chipModeText = _hwMode switch
            {
                AdPlugNative.ModeOpl2Mono => "YM3812 OPL2 Mono (9 CH)",
                AdPlugNative.ModeSurroundOpl3 => _isOpl3 ? "Dual Nuked OPL3 Harmonic Surround" : "Dual OPL2 Harmonic Surround",
                _ => _isOpl3 ? "YMF262 OPL3 Stereo (18 CH)" : "YMF262 OPL2-Compat (9 CH)"
            };

            List<CultureField> fields =
            [
                new("Decoder Engine", "AdPlug + Nuked OPL3 v1.8", "Engine"),
                new("Replayer Format", _filetype, "Format"),
                new("Chip Topology", chipModeText, "Hardware"),
                new("Timer Refresh", $"{_refreshHz:F1} Hz", "Hardware", Monospace: true),
                new("Rhythm Mode (0xBD)", _usesRhythmMode ? "Active (6 Melodic + 5 Drums)" : "9/18 Melodic", "Hardware")
            ];

            if (_subsongCount > 1)
                fields.Add(new CultureField("Subsongs", _subsongCount.ToString(CultureInfo.InvariantCulture), "Structure"));
            if (_orderCount > 0 || _patternCount > 0)
                fields.Add(new CultureField("Tracker Structure", $"{_orderCount} Orders / {_patternCount} Patterns", "Structure"));
            if (_instrumentNames.Length > 0)
                fields.Add(new CultureField("FM Instruments", _instrumentNames.Length.ToString(CultureInfo.InvariantCulture), "Synthesis"));

            List<string> notes = [];
            if (!string.IsNullOrWhiteSpace(_desc))
            {
                foreach (string line in _desc.Replace("\r\n", "\n").Split('\n'))
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        notes.Add(line.TrimEnd());
                }
            }
            for (int i = 0; i < _instrumentNames.Length; i++)
            {
                if (!string.IsNullOrWhiteSpace(_instrumentNames[i]))
                    notes.Add($"[{i + 1:D2}] {_instrumentNames[i]}");
            }

            List<CultureSection> sections = [];
            if (!string.IsNullOrWhiteSpace(_desc))
                sections.Add(new CultureSection("Embedded Description", CultureSectionKind.Preformatted, _desc));
            if (_instrumentNames.Length > 0)
                sections.Add(new CultureSection($"FM Instrument Bank ({_instrumentNames.Length})", CultureSectionKind.List, Lines: _instrumentNames));

            TimeSpan refDuration = _duration > TimeSpan.Zero ? _duration : TimeSpan.FromSeconds(180);
            var compression = new CompressionStats(_originalFileBytes, _originalFileBytes, refDuration, PcmBytesPerSecond);

            return new RichCultureSnapshot(
                FormatKey: _formatKey,
                Title: _title,
                Artist: _author,
                OriginalFileBytes: _originalFileBytes,
                DecodedPcmBytesPerSecond: PcmBytesPerSecond,
                Compression: compression,
                Subsongs: _subsongs,
                DemosceneNotes: notes,
                Fields: fields,
                Sections: sections);
        }
    }

    /// <summary>Captures live OPL2/OPL3 FM register matrix, tracker position, and <see cref="FmOperatorVisualBlock"/> topology cards with live FM equations.</summary>
    /// <returns>Current telemetry snapshot, or null when disposed.</returns>
    public MathWaveTelemetrySnapshot? GetMathWaveTelemetry()
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return null;
            RefreshTelemetryLocked();

            int count = _activeChannelCount;
            bool rhythmActive = (_lastTelemetry.RhythmReg & 0x20) != 0;
            List<IReadOnlyList<string>> rows = new(count);
            List<(int Index, float Score)> visualCandidates = new(count);

            for (int i = 0; i < count; i++)
            {
                AdPlugNative.OplChannelState ch = _lastTelemetry.Ch[i];
                bool audible = _channelMixer.IsAudible(i);
                _channelMixer.GetChannelVu(i, out float vuL, out float vuR);
                float vu = audible ? MathF.Max(vuL, vuR) : 0f;

                string name = FormatChannelName(i, rhythmActive, _isOpl3);
                bool activeTone = ch.KeyOn != 0 || ch.OpCar.EgOut < 440;
                string noteHz = activeTone && ch.FreqHz is > 15f and < 20000f
                    ? $"{FrequencyToNoteName(ch.FreqHz)} ({ch.FreqHz:F1} Hz)"
                    : (rhythmActive && i >= 6 ? FormatRhythmOrNote(i, ch, true, _lastTelemetry.RhythmReg, 0f) : "--");

                string topology = FormatTopologyShort(ch);
                string modStr = FormatOpCompact(ch.OpMod);
                string carStr = FormatOpCompact(ch.OpCar);

                rows.Add(
                [
                    name,
                    noteHz,
                    $"0x{ch.FNum:X3} / B{ch.Block}",
                    $"{topology} FB{ch.Fb}",
                    modStr,
                    carStr,
                    ch.KeyOn != 0 ? "ON" : "OFF",
                    $"{(int)(vu * 100):D2}%"
                ]);

                // Skip secondary pair channel of a 4-op voice (shown merged inside primary 4-op block)
                if (ch.ChType != 2)
                {
                    float envScore = EgOutToAmplitude(ch.OpCar.EgOut);
                    float score = (ch.KeyOn != 0 ? 2f : 0f) + envScore + vu;
                    visualCandidates.Add((i, score));
                }
            }

            visualCandidates.Sort(static (a, b) => b.Score.CompareTo(a.Score));
            int blockCount = Math.Min(MaxVisualFmBlocks, visualCandidates.Count);
            List<TelemetryVisualBlock> blocks = new(blockCount);

            for (int k = 0; k < blockCount; k++)
            {
                int chIdx = visualCandidates[k].Index;
                blocks.Add(BuildFmVisualBlock(chIdx, _lastTelemetry, rhythmActive));
            }

            string trackerPart = _orderCount > 0 || _patternCount > 0
                ? $" | Ord {_lastTelemetry.Order:D2}/{_orderCount:D2} Pat {_lastTelemetry.Pattern:D2} Row {_lastTelemetry.Row:D2} Spd {_lastTelemetry.Speed}"
                : string.Empty;
            string rhythmPart = rhythmActive ? " | Rhythm 0xBD ON" : string.Empty;
            string fourOpPart = _lastTelemetry.FourOpReg != 0 ? $" | 4-Op 0x{_lastTelemetry.FourOpReg:X2}" : string.Empty;
            string subtitle = $"{_filetype} | {_lastTelemetry.RefreshHz:F1} Hz{trackerPart}{rhythmPart}{fourOpPart}";

            var table = new LiveTelemetryTable(
                Subtitle: subtitle,
                Columns: ["Channel", "Note / Freq", "F-Num / Blk", "Routing / FB", "Modulator", "Carrier", "Key", "VU"],
                Rows: rows);

            string chipLabel = _hwMode switch
            {
                AdPlugNative.ModeOpl2Mono => "Yamaha YM3812 OPL2 · 9 CH Mono",
                AdPlugNative.ModeSurroundOpl3 => _isOpl3
                    ? "Yamaha YMF262 OPL3 · 18 CH Surround"
                    : "Yamaha YM3812 OPL2 · Dual Surround",
                _ => _isOpl3 ? "Yamaha YMF262 OPL3 · 18 CH" : "Yamaha YM3812 OPL2 · 9 CH"
            };

            return new MathWaveTelemetrySnapshot(chipLabel, table, blocks);
        }
    }

    /// <summary>Returns a tracker transport snapshot when the loaded AdPlug format exposes tracker orders, patterns, and rows.</summary>
    /// <returns>Current <see cref="TrackerSnapshot"/> for tracker-based OPL files, or null for raw register dumps.</returns>
    public TrackerSnapshot? GetTrackerSnapshot()
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || (_orderCount == 0 && _patternCount == 0))
                return null;

            RefreshTelemetryLocked();
            int count = _activeChannelCount;
            bool rhythmActive = (_lastTelemetry.RhythmReg & 0x20) != 0;
            string[] cells = new string[count];
            float[] levels = new float[count];
            bool[] muted = new bool[count];

            for (int i = 0; i < count; i++)
            {
                AdPlugNative.OplChannelState ch = _lastTelemetry.Ch[i];
                bool audible = _channelMixer.IsAudible(i);
                _channelMixer.GetChannelVu(i, out float vuL, out float vuR);
                muted[i] = !audible;
                levels[i] = audible ? MathF.Max(vuL, vuR) : 0f;
                string note = ch.KeyOn != 0 && ch.FreqHz > 15f
                    ? FrequencyToNoteName(ch.FreqHz)
                    : (rhythmActive && i >= 6 ? FormatRhythmOrNote(i, ch, true, _lastTelemetry.RhythmReg, 0f) : "...");
                cells[i] = $"{note} W{ch.OpCar.Ws}";
            }

            return new TrackerSnapshot(
                TrackerType: _filetype,
                SongTitle: _title,
                EmbeddedComments: _desc,
                CurrentOrder: (int)_lastTelemetry.Order,
                TotalOrders: (int)_orderCount,
                CurrentPattern: (int)_lastTelemetry.Pattern,
                CurrentRow: (int)_lastTelemetry.Row,
                PatternRows: 64,
                ChannelCount: count,
                Bpm: Math.Round(_lastTelemetry.RefreshHz * 2.5, 1),
                Speed: (int)_lastTelemetry.Speed,
                ChannelCells: cells,
                ChannelLevels: levels,
                ChannelMuted: muted,
                SampleNames: _instrumentNames);
        }
    }

    #endregion

    #region Private Helpers

    void RefreshMetadataLocked()
    {
        AdPlugNative.mcp_adplug_get_info(_ctx, out AdPlugNative.AdPlugInfo info);
        _filetype = AdPlugNative.ReadUtf8(info.Filetype);
        if (string.IsNullOrEmpty(_filetype)) _filetype = "AdPlug OPL";

        _title = AdPlugNative.ReadUtf8(info.Title);
        _author = AdPlugNative.ReadUtf8(info.Author);
        _desc = AdPlugNative.ReadUtf8(info.Desc);
        _duration = info.DurationMs > 0 ? TimeSpan.FromMilliseconds(info.DurationMs) : TimeSpan.Zero;
        _subsongCount = Math.Max(1, (int)info.SubsongCount);
        _currentSubsong = Math.Clamp((int)info.CurrentSubsong, 0, _subsongCount - 1);
        _patternCount = info.PatternCount;
        _orderCount = info.OrderCount;
        _refreshHz = info.RefreshHz > 0.5f ? info.RefreshHz : 70f;
        _isOpl3 = info.IsOpl3 != 0;
        _usesRhythmMode = info.UsesRhythmMode != 0;

        int instCount = (int)Math.Min(info.InstrumentCount, 256u);
        if (instCount > 0)
        {
            byte[] nameBuf = new byte[128];
            string[] names = new string[instCount];
            for (int i = 0; i < instCount; i++)
            {
                int len = AdPlugNative.mcp_adplug_get_instrument_name(_ctx, (uint)i, nameBuf, nameBuf.Length);
                names[i] = len > 0 ? Encoding.UTF8.GetString(nameBuf, 0, len).Trim() : string.Empty;
            }
            _instrumentNames = names;
        }
        else
        {
            _instrumentNames = [];
        }

        if (_subsongCount > 1)
        {
            SubsongInfo[] subs = new SubsongInfo[_subsongCount];
            for (int i = 0; i < _subsongCount; i++)
            {
                uint subMs = AdPlugNative.mcp_adplug_get_subsong_duration_ms(_ctx, i);
                TimeSpan subDur = subMs > 0 ? TimeSpan.FromMilliseconds(subMs) : TimeSpan.Zero;
                subs[i] = new SubsongInfo(i, $"Subsong {i + 1}", subDur);
            }
            _subsongs = subs;
        }
        else
        {
            _subsongs = [];
        }

        List<string> commentParts = [];
        if (!string.IsNullOrWhiteSpace(_desc)) commentParts.Add(_desc);
        if (!string.IsNullOrWhiteSpace(_author)) commentParts.Add($"Author: {_author}");
        _comment = commentParts.Count > 0 ? string.Join(" \u2022 ", commentParts) : null;
    }

    void RefreshTelemetryLocked()
    {
        AdPlugNative.mcp_adplug_get_telemetry(_ctx, out _lastTelemetry);
        if (_lastTelemetry.Opl3Mode != 0) _isOpl3 = true;
        if ((_lastTelemetry.RhythmReg & 0x20) != 0) _usesRhythmMode = true;

        int targetChannels = _hwMode == AdPlugNative.ModeOpl2Mono
            ? Opl2ChannelCount
            : (_isOpl3 || _lastTelemetry.ActiveChannels > Opl2ChannelCount ? Opl3ChannelCount : Opl2ChannelCount);
        ResizeChannelsIfNeededLocked(targetChannels);
    }

    void ResizeChannelsIfNeededLocked(int targetChannels)
    {
        if (targetChannels == _activeChannelCount) return;
        _activeChannelCount = targetChannels;
        _channelMixer.Resize(targetChannels, preserveMutes: true);
        SyncNativeMuteMaskLocked();
    }

    void SyncNativeMuteMaskLocked()
    {
        uint muteMask = (uint)_channelMixer.GetHardwareMuteMask();
        AdPlugNative.mcp_adplug_set_mute_mask(_ctx, muteMask);
    }

    void SyncNativeLoopPolicyLocked()
    {
        LoopPolicyConfig cfg = _loopController.Config;
        int nativeMode = cfg.Mode switch
        {
            LoopPolicyMode.Infinite => AdPlugNative.LoopInfinite,
            LoopPolicyMode.SmartFadeOut => AdPlugNative.LoopSmartFade,
            _ => AdPlugNative.LoopPlayOnce
        };
        AdPlugNative.mcp_adplug_set_loop_policy(
            _ctx,
            nativeMode,
            (uint)Math.Max(1, cfg.TargetLoops),
            (uint)Math.Max(10, cfg.MaxDurationSeconds) * 1000u,
            (uint)Math.Max(1, cfg.FadeOutSeconds) * 1000u);
    }

    void PullPerChannelScopesLocked(int renderedFrames)
    {
        int toPull = Math.Min(renderedFrames, 4096);
        if (toPull <= 0) return;
        if (_scopeScratch.Length < toPull)
            _scopeScratch = new float[toPull];

        int count = _activeChannelCount;
        for (int ch = 0; ch < count; ch++)
        {
            int got = AdPlugNative.mcp_adplug_read_channel_scope(_ctx, ch, _scopeScratch, toPull);
            if (got > 0)
                _channelMixer.WriteChannelBlock(ch, _scopeScratch.AsSpan(0, got), vuScale: 2.2f);
        }
    }

    static FmOperatorVisualBlock BuildFmVisualBlock(int chIdx, in AdPlugNative.AdPlugTelemetry tel, bool rhythmActive)
    {
        AdPlugNative.OplChannelState ch = tel.Ch[chIdx];
        bool isFourOp = ch.ChType == 1 && (chIdx + 3) < AdPlugNative.MaxChannels;
        string title = FormatChannelName(chIdx, rhythmActive, tel.Opl3Mode != 0);
        string group = chIdx < Opl2ChannelCount ? "OPL2 / Bank 0" : "OPL3 / Bank 1";

        List<FmOpSlotSnapshot> operators = new(isFourOp ? 4 : 2);
        string topologyLabel;
        string equationText;

        if (isFourOp)
        {
            AdPlugNative.OplChannelState ch2 = tel.Ch[chIdx + 3];
            int fourAlg = ch.Alg & 0x03;
            (topologyLabel, equationText) = FormatFourOpTopologyAndEquation(fourAlg, ch, ch2);
            operators.Add(ToOpSlot("Op1 Mod", ch.OpMod));
            operators.Add(ToOpSlot(fourAlg is 2 or 3 ? "Op2 Car" : "Op2 Mod", ch.OpCar));
            operators.Add(ToOpSlot(fourAlg == 3 ? "Op3 Car" : "Op3 Mod", ch2.OpMod));
            operators.Add(ToOpSlot("Op4 Car", ch2.OpCar));
        }
        else
        {
            bool additive = ch.Con != 0;
            topologyLabel = additive ? $"2-Op Additive (Mod + Car) · FB {ch.Fb}" : $"2-Op FM (Mod \u2192 Car) · FB {ch.Fb}";
            equationText = FormatTwoOpEquation(ch);
            operators.Add(ToOpSlot(additive ? "Op1 Car" : "Modulator", ch.OpMod));
            operators.Add(ToOpSlot("Carrier", ch.OpCar));
        }

        return new FmOperatorVisualBlock(
            Title: title,
            Group: group,
            ChannelIndex: chIdx,
            TopologyLabel: topologyLabel,
            EquationText: equationText,
            IsFourOp: isFourOp,
            Operators: operators,
            Caption: Strings.ChipLabCaptionFmOp);
    }

    static FmOpSlotSnapshot ToOpSlot(string role, in AdPlugNative.OplOpState op) => new(
        Role: role,
        WaveformName: WaveformNames[op.Ws & 0x07],
        Multiplier: MultTable[op.Mult & 0x0F],
        TotalLevel: op.Tl & 0x3F,
        AdsrStage: op.EgOut >= 508 ? "Off" : AdsrStages[op.EgStage & 0x03],
        EnvelopeAttenuation: EgOutToAmplitude(op.EgOut));

    static string FormatTwoOpEquation(in AdPlugNative.OplChannelState ch)
    {
        float ac = EgOutToAmplitude(ch.OpCar.EgOut);
        float am = EgOutToAmplitude(ch.OpMod.EgOut);
        float mc = MultTable[ch.OpCar.Mult & 0x0F];
        float mm = MultTable[ch.OpMod.Mult & 0x0F];
        string wc = WaveformMathSymbols[ch.OpCar.Ws & 0x07];
        string wm = WaveformMathSymbols[ch.OpMod.Ws & 0x07];
        string fbTerm = ch.Fb > 0 ? $" + \u03B2{ch.Fb}\u00B7y_m" : string.Empty;
        string freqText = ch.FreqHz > 15f ? FormattableString.Invariant($"{ch.FreqHz:F1}Hz") : "\u03C9";

        return ch.Con == 0
            ? FormattableString.Invariant($"y(t) = {ac:F2}\u00B7{wc}({mc:0.#}\u00B7{freqText} + {am:F2}\u00B7{wm}({mm:0.#}\u00B7{freqText}{fbTerm}))")
            : FormattableString.Invariant($"y(t) = {ac:F2}\u00B7{wc}({mc:0.#}\u00B7{freqText}) + {am:F2}\u00B7{wm}({mm:0.#}\u00B7{freqText}{fbTerm})");
    }

    static (string Topology, string Equation) FormatFourOpTopologyAndEquation(
        int alg,
        in AdPlugNative.OplChannelState ch1,
        in AdPlugNative.OplChannelState ch2)
    {
        float a4 = EgOutToAmplitude(ch2.OpCar.EgOut);
        string w1 = WaveformMathSymbols[ch1.OpMod.Ws & 0x07];
        string w2 = WaveformMathSymbols[ch1.OpCar.Ws & 0x07];
        string w3 = WaveformMathSymbols[ch2.OpMod.Ws & 0x07];
        string w4 = WaveformMathSymbols[ch2.OpCar.Ws & 0x07];

        return alg switch
        {
            0 => ($"4-Op FM-FM (1\u21922\u21923\u21924) · FB {ch1.Fb}",
                  FormattableString.Invariant($"y(t) = {a4:F2}\u00B7{w4}(\u03C94 + {w3}(\u03C93 + {w2}(\u03C92 + {w1}(\u03C91))))")),
            1 => ($"4-Op FM-AM (1\u21922 + 3\u21924) · FB {ch1.Fb}",
                  FormattableString.Invariant($"y(t) = {w2}(\u03C92 + {w1}(\u03C91)) + {a4:F2}\u00B7{w4}(\u03C94 + {w3}(\u03C93))")),
            2 => ($"4-Op AM-FM (1 + 2\u21923\u21924) · FB {ch1.Fb}",
                  FormattableString.Invariant($"y(t) = {w1}(\u03C91) + {a4:F2}\u00B7{w4}(\u03C94 + {w3}(\u03C93 + {w2}(\u03C92)))")),
            _ => ($"4-Op AM-AM (1 + 2\u21923 + 4) · FB {ch1.Fb}",
                  FormattableString.Invariant($"y(t) = {w1}(\u03C91) + {w3}(\u03C93 + {w2}(\u03C92)) + {a4:F2}\u00B7{w4}(\u03C94)"))
        };
    }

    static string FormatChannelName(int index, bool rhythmActive, bool isOpl3)
    {
        if (rhythmActive)
        {
            if (index == 6) return "BD (Ch 7)";
            if (index == 7) return "SD/HH (Ch 8)";
            if (index == 8) return "TOM/TC (Ch 9)";
        }
        return isOpl3 && index >= Opl2ChannelCount
            ? $"OPL3 Ch {index + 1}"
            : $"OPL Ch {index + 1}";
    }

    static string FormatChannelBadge(int index, in AdPlugNative.OplChannelState ch, bool rhythmActive)
    {
        if (rhythmActive && index is >= 6 and <= 8) return "OPL Drum";
        if (ch.ChType is 1 or 2) return "4-Op FM";
        return ch.Con != 0 ? "Additive" : "2-Op FM";
    }

    static string FormatRhythmOrNote(int index, in AdPlugNative.OplChannelState ch, bool rhythmActive, byte rhythmReg, float freqHz)
    {
        if (rhythmActive && index is >= 6 and <= 8)
        {
            return index switch
            {
                6 => (rhythmReg & 0x10) != 0 ? "BD" : string.Empty,
                7 => ((rhythmReg & 0x08) != 0, (rhythmReg & 0x01) != 0) switch
                {
                    (true, true) => "SD+HH",
                    (true, false) => "SD",
                    (false, true) => "HH",
                    _ => string.Empty
                },
                8 => ((rhythmReg & 0x04) != 0, (rhythmReg & 0x02) != 0) switch
                {
                    (true, true) => "TOM+TC",
                    (true, false) => "TOM",
                    (false, true) => "TC",
                    _ => string.Empty
                },
                _ => string.Empty
            };
        }

        return freqHz > 15f ? FrequencyToNoteName(freqHz) : string.Empty;
    }

    static string FormatTopologyShort(in AdPlugNative.OplChannelState ch) => ch.ChType switch
    {
        1 => $"4-Op A{ch.Alg & 3}",
        2 => "4-Op Pair",
        3 => "Rhythm",
        _ => ch.Con != 0 ? "ADD" : "FM"
    };

    static string FormatOpCompact(in AdPlugNative.OplOpState op) =>
        $"W{op.Ws & 7} x{MultTable[op.Mult & 0x0F]:0.#} TL{op.Tl & 0x3F:D2} {(op.EgOut >= 508 ? "-" : AdsrStages[op.EgStage & 3][0])}";

    static float EgOutToAmplitude(ushort egOut) =>
        egOut >= 511 ? 0f : Math.Clamp(MathF.Pow(2f, -(float)egOut / 64f), 0f, 1f);

    static string FrequencyToNoteName(float hz)
    {
        if (hz <= 15f || !float.IsFinite(hz)) return string.Empty;
        int midi = (int)Math.Round(69.0 + 12.0 * Math.Log2(hz / 440.0));
        midi = Math.Clamp(midi, 0, 127);
        return $"{NoteNames[midi % 12]}{(midi / 12) - 1}";
    }

    void DisposeNative()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_ctx != IntPtr.Zero)
            {
                AdPlugNative.mcp_adplug_close(_ctx);
                _ctx = IntPtr.Zero;
            }
            if (_stagedTempDir is not null)
            {
                AudioDecoderFactory.TryCleanStagePath(_stagedTempDir, isDirectory: true);
                _stagedTempDir = null;
            }
        }
    }

    #endregion

    /// <summary>Releases native AdPlug and Nuked OPL3 resources idempotently.</summary>
    public void Dispose()
    {
        DisposeNative();
        GC.SuppressFinalize(this);
    }
}
