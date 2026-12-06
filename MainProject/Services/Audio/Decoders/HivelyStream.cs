using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>P/Invoke bindings for the native HivelyTracker / AHX live synthesis bridge (libhively.dll).</summary>
internal static class HivelyNative
{
    const string Dll = "libhively";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    public struct McpHvlInfo
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)]
        public byte[] Title;
        public byte IsHvl;
        public byte FormatVersion;
        public byte TrackLength;
        public byte TrackCount;
        public byte InstrumentCount;
        public byte SubsongCount;
        public byte SpeedMultiplier;
        public byte DefaultStereo;
        public byte NaturallyLoops;
        public byte Pad0;
        public byte Pad1;
        public byte Pad2;
        public ushort Channels;
        public ushort Positions;
        public ushort RestartPos;
        public ushort Pad3;
        public uint DurationMs;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct McpHvlCell
    {
        public byte Note;
        public byte Instrument;
        public byte Fx1;
        public byte Fx1Param;
        public byte Fx2;
        public byte Fx2Param;
        public byte TrackId;
        public sbyte Transpose;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct McpHvlPlsEntry
    {
        public byte Note;
        public byte Waveform;
        public short Fixed;
        public sbyte Fx0;
        public sbyte Fx1;
        public sbyte FxParam0;
        public sbyte FxParam1;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct McpHvlVoiceState
    {
        public float FreqHz;
        public float VuPeak;
        public ushort AdsrVolume;
        public ushort Period;
        public ushort RingPeriod;
        public ushort Pad0;
        public short PListPos;
        public short PListLen;
        public byte Waveform;
        public byte WaveLength;
        public byte InstrumentIdx;
        public byte Volume;
        public byte Pan;
        public byte FilterPos;
        public byte FilterOn;
        public byte SquarePos;
        public byte SquareOn;
        public byte RingActive;
        public byte RingWaveform;
        public byte PListSpeed;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)]
        public sbyte[] WaveSamples;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct McpHvlState
    {
        public uint PlayingTicks;
        public uint PositionMs;
        public uint LoopCount;
        public short Pos;
        public short Row;
        public short Tempo;
        public ushort Channels;
        public byte SongEnded;
        public byte Pad0;
        public byte Pad1;
        public byte Pad2;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public McpHvlVoiceState[] Voices;
    }

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mcp_hvl_open_mem(byte[] data, uint size, uint sampleRate, uint defStereo, int autoGain);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_hvl_close(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_hvl_select_subsong(IntPtr ctx, uint subsongIndex);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_hvl_get_info(IntPtr ctx, out McpHvlInfo outInfo);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_hvl_get_instrument_name(IntPtr ctx, uint ins1Based, byte[] buf, uint bufLen);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_hvl_get_instrument_plist(IntPtr ctx, uint ins1Based, [Out] McpHvlPlsEntry[] outEntries, uint maxEntries);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint mcp_hvl_render_f32(IntPtr ctx, [Out] float[] stereoOut, uint frameCount);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint mcp_hvl_read_channel_scope(IntPtr ctx, uint ch, [Out] float[] monoOut, uint maxSamples);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_hvl_set_loop_mode(IntPtr ctx, int loopMode);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_hvl_set_mute_mask(IntPtr ctx, ushort muteMask);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_hvl_set_stereo_separation(IntPtr ctx, uint level0To4);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_hvl_seek_order(IntPtr ctx, uint pos);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_hvl_seek_ms(IntPtr ctx, uint targetMs);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_hvl_get_order_timestamp_ms(IntPtr ctx, uint pos);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_hvl_get_state(IntPtr ctx, out McpHvlState outState);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_hvl_get_pattern_row(IntPtr ctx, uint pos, uint row, [Out] McpHvlCell[] outCells, uint maxCh);

    /// <summary>Decodes a null-terminated ANSI/Latin-1 byte buffer into a trimmed C# string.</summary>
    /// <param name="bytes">Null-terminated native byte buffer.</param>
    /// <returns>Decoded string without trailing null characters.</returns>
    public static string DecodeNullTerminated(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return string.Empty;
        int len = Array.IndexOf(bytes, (byte)0);
        if (len < 0) len = bytes.Length;
        return len == 0 ? string.Empty : Encoding.Latin1.GetString(bytes, 0, len).TrimEnd();
    }
}

/// <summary>
/// Real-time native HivelyTracker / AHX (.ahx, .hvl) pure algorithmic synthesis decoder
/// exposing 4–16 channel tracker matrices, live per-channel Corrscope PCM, dynamic 4–128 byte
/// wavetable and PList VM telemetry, live AHX stereo separation, loop policies, and demoscene instrument notes.
/// </summary>
public sealed class HivelyStream :
    IAudioTrackStream,
    ITrackerStream,
    IChipChannelStream,
    IChipHardwareOptions,
    ILoopPolicyStream,
    IRichCultureMetadata,
    IMathWaveTelemetry
{
    const bool IsLogEnabled = true;
    const int MaxChannels = 16;
    const int MaxPListRows = 64;
    const uint DefaultStereoLevel = 2;

    static readonly string[] NoteNames = ["C-", "C#", "D-", "D#", "E-", "F-", "F#", "G-", "G#", "A-", "A#", "B-"];

    readonly object _sync = new();
    readonly ChipChannelScopeMixer _channelMixer;
    readonly LoopPolicyController _loopController = new(AppConstants.MasterSampleRate);
    readonly long _originalFileBytes;
    readonly string _filePath;
    readonly string _formatKey;

    IntPtr _ctx;
    bool _disposed;
    volatile bool _ended;
    HivelyNative.McpHvlInfo _info;
    int _currentSubsong;
    int _stereoLevel = (int)DefaultStereoLevel;
    uint _lastNativeLoopCount;
    string _songTitle = string.Empty;
    string[] _instrumentNames = [];
    string[] _demosceneNotes = [];
    string[][] _instrumentPLists = [];
    TimeSpan[] _orderTimestamps = [];
    SubsongInfo[] _subsongs = [];
    float[] _renderScratch = new float[4096 * 2];
    float[] _scopeScratch = new float[4096];

    /// <summary>Output IEEE float stereo 48 kHz wave format.</summary>
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

    /// <summary>Display name of the HivelyTracker / AHX decoder backend.</summary>
    public string DecoderName => _info.IsHvl != 0
        ? $"libhively (HVL v{_info.FormatVersion}, {_info.Channels}ch)"
        : $"libhively (AHX v{_info.FormatVersion}, {_info.Channels}ch)";

    /// <summary>Exact dry-run single-pass duration of the active subsong.</summary>
    public TimeSpan Duration => TimeSpan.FromMilliseconds(_info.DurationMs);

    /// <summary>Indicates random-access seeking via IRQ fast-forward is supported.</summary>
    public bool CanSeek => true;

    /// <summary>True once playback has finished under the active loop policy.</summary>
    public bool IsEnded => _ended;

    /// <summary>Stitched instrument names acting as the AHX/HVL demoscene notepad.</summary>
    public string? EmbeddedComment => _demosceneNotes.Length > 0 ? string.Join(Environment.NewLine, _demosceneNotes) : null;

    /// <summary>Total number of selectable subsongs inside the module.</summary>
    public int SubsongCount => Math.Max(1, (int)_info.SubsongCount);

    /// <summary>Zero-based index of the currently active subsong.</summary>
    public int CurrentSubsong => _currentSubsong;

    /// <summary>Current playback position within the active subsong.</summary>
    public TimeSpan Position
    {
        get
        {
            lock (_sync)
            {
                if (_disposed || _ctx == IntPtr.Zero) return TimeSpan.Zero;
                return HivelyNative.mcp_hvl_get_state(_ctx, out HivelyNative.McpHvlState state) != 0
                    ? TimeSpan.FromMilliseconds(state.PositionMs)
                    : TimeSpan.Zero;
            }
        }
    }

    #region ILoopPolicyStream Properties

    /// <summary>True when the module wraps or loops via Bxx rather than ending with an F00 hard stop.</summary>
    public bool NaturallyLoops => _loopController.NaturallyLoops;

    /// <summary>Intro duration preceding the restart order if known.</summary>
    public TimeSpan? IntroDuration => _info.RestartPos > 0 && _info.RestartPos < _orderTimestamps.Length
        ? _orderTimestamps[_info.RestartPos]
        : null;

    /// <summary>Duration of one repeating loop cycle when known.</summary>
    public TimeSpan? LoopDuration
    {
        get
        {
            if (!_loopController.NaturallyLoops || _info.DurationMs == 0) return null;
            TimeSpan? intro = IntroDuration;
            TimeSpan total = TimeSpan.FromMilliseconds(_info.DurationMs);
            return intro is { } i && total > i ? total - i : total;
        }
    }

    /// <summary>Format-embedded fade-out duration (not present in AHX/HVL).</summary>
    public TimeSpan? EmbeddedFadeDuration => null;

    /// <summary>Number of complete loop cycles elapsed since playback started.</summary>
    public int CompletedLoops => _loopController.CompletedLoops;

    /// <summary>True while executing the smart fade-out tail.</summary>
    public bool IsFadingOut => _loopController.IsFadingOut;

    /// <summary>Active loop termination policy mode.</summary>
    public LoopPolicyMode ActiveLoopPolicy => _loopController.ActiveLoopPolicy;

    /// <summary>True once the configured loop policy has finished playback.</summary>
    public bool HasReachedPolicyEnd => _ended;

    /// <summary>Localized human-readable loop status badge.</summary>
    public string LoopStatusBadge => _loopController.LoopStatusBadge;

    #endregion

    #region IChipChannelStream & ITrackerStream Properties

    /// <summary>Count of currently audible synthesis voices.</summary>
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

    /// <summary>True because libhively captures isolated 48 kHz per-voice Corrscope ring buffers.</summary>
    public bool SupportsPerChannelScope => true;

    /// <summary>Sample rate in hertz of per-channel Corrscope PCM buffers.</summary>
    public int ScopeSampleRate => AppConstants.MasterSampleRate;

    /// <summary>Individual instrument muting is not exposed by the AHX/HVL replayer core.</summary>
    public bool SupportsInstrumentMute => false;

    /// <summary>Direct live note audition is not exposed by the AHX/HVL replayer core.</summary>
    public bool SupportsAudition => false;

    /// <summary>Stable hardware option persistence scope key for HivelyTracker / AHX.</summary>
    public string HardwareScopeKey => "hively";

    #endregion

    /// <summary>Opens an AHX or HVL track from disk into RAM and initializes the native live synthesizer.</summary>
    /// <param name="filePath">Path to the .ahx or .hvl file.</param>
    public HivelyStream(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            throw new FileNotFoundException("HivelyTracker / AHX file not found.", filePath);

        _filePath = filePath;
        byte[] data = AudioDecoderFactory.ReadTrackBytesResilient(filePath);
        _originalFileBytes = data.Length;

        _ctx = HivelyNative.mcp_hvl_open_mem(data, (uint)data.Length, (uint)AppConstants.MasterSampleRate, DefaultStereoLevel, autoGain: 1);
        if (_ctx == IntPtr.Zero)
            throw new InvalidDataException($"libhively failed to load '{Path.GetFileName(filePath)}'.");

        try
        {
            if (HivelyNative.mcp_hvl_get_info(_ctx, out _info) == 0)
                throw new InvalidDataException($"libhively failed to query metadata for '{Path.GetFileName(filePath)}'.");

            _formatKey = _info.IsHvl != 0 ? "hvl" : "ahx";
            _stereoLevel = _info.DefaultStereo;
            _channelMixer = new ChipChannelScopeMixer(Math.Clamp((int)_info.Channels, 1, MaxChannels), AppConstants.MasterSampleRate, enableScope: false);

            LoadStaticMetadataLocked();
            ConfigureSubsongStateLocked();

            // Default opened stream to finite PlayOnce mode
            HivelyNative.mcp_hvl_set_loop_mode(_ctx, 0);
            _loopController.ApplyPolicy(new LoopPolicyConfig(LoopPolicyMode.PlayOnce));

            Log($"Opened {DecoderName}: '{_songTitle}', duration={_info.DurationMs}ms, subsongs={SubsongCount}, loops={NaturallyLoops}", isRun: IsLogEnabled);
        }
        catch (Exception ex)
        {
            Log($"HivelyStream initialization failed for '{filePath}': {ex.Message}", isRun: IsLogEnabled);
            ReleaseNativeHandle();
            throw;
        }
    }

    /// <summary>Finalizer ensuring native HivelyTracker context release if Dispose was not called.</summary>
    ~HivelyStream() => ReleaseNativeHandle();

    /// <summary>Renders 48 kHz interleaved stereo IEEE float PCM samples and applies active loop policy fade-out.</summary>
    /// <param name="buffer">Destination float buffer.</param>
    /// <param name="offset">Starting index in <paramref name="buffer"/>.</param>
    /// <param name="count">Number of interleaved float samples requested.</param>
    /// <returns>Number of float samples written, or 0 at end-of-stream.</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || _ended) return 0;
            int framesRequested = count / 2;
            if (framesRequested <= 0) return 0;

            if (_renderScratch.Length < framesRequested * 2)
                _renderScratch = new float[framesRequested * 2];

            uint framesRendered = HivelyNative.mcp_hvl_render_f32(_ctx, _renderScratch, (uint)framesRequested);
            if (framesRendered == 0)
            {
                _ended = true;
                _loopController.MarkEnded();
                return 0;
            }

            if (HivelyNative.mcp_hvl_get_state(_ctx, out HivelyNative.McpHvlState state) != 0)
            {
                while (_lastNativeLoopCount < state.LoopCount)
                {
                    _lastNativeLoopCount++;
                    _loopController.NotifyLoopCompleted();
                }

                int chans = Math.Min((int)_info.Channels, _channelMixer.ChannelCount);
                for (int c = 0; c < chans; c++)
                {
                    float vu = state.Voices[c].VuPeak;
                    _channelMixer.UpdateChannelVu(c, vu, vu);
                }
            }

            int samplesWritten = (int)framesRendered * 2;
            Span<float> span = _renderScratch.AsSpan(0, samplesWritten);

            _loopController.AdvanceFrames((int)framesRendered);
            if (_loopController.ApplyFade(span, (int)framesRendered))
            {
                _ended = true;
            }

            span.CopyTo(buffer.AsSpan(offset, samplesWritten));
            return samplesWritten;
        }
    }

    /// <summary>Seeks playback to the requested timeline timestamp using fast IRQ advance.</summary>
    /// <param name="position">Target playback timestamp.</param>
    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return;
            uint targetMs = (uint)Math.Clamp(position.TotalMilliseconds, 0.0, uint.MaxValue);
            HivelyNative.mcp_hvl_seek_ms(_ctx, targetMs);
            _ended = false;
            _lastNativeLoopCount = 0;
            _loopController.ResetOnSeek(TimeSpan.FromMilliseconds(targetMs));
            _channelMixer.ClearScopes();
        }
    }

    /// <summary>Seeks directly to the specified tracker sequence order index.</summary>
    /// <param name="order">Zero-based order position index.</param>
    /// <returns>True when the order seek succeeded.</returns>
    public bool SeekOrder(int order)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || order < 0 || order >= _info.Positions) return false;
            if (HivelyNative.mcp_hvl_seek_order(_ctx, (uint)order) == 0) return false;
            _ended = false;
            _lastNativeLoopCount = 0;
            TimeSpan ts = order < _orderTimestamps.Length ? _orderTimestamps[order] : TimeSpan.Zero;
            _loopController.ResetOnSeek(ts);
            _channelMixer.ClearScopes();
            return true;
        }
    }

    /// <summary>Switches playback to another subsong inside the AHX/HVL module.</summary>
    /// <param name="index">Zero-based subsong index.</param>
    /// <returns>True if the subsong switch succeeded.</returns>
    public bool SelectSubsong(int index)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || index < 0 || index >= SubsongCount) return false;
            if (HivelyNative.mcp_hvl_select_subsong(_ctx, (uint)index) == 0) return false;
            if (HivelyNative.mcp_hvl_get_info(_ctx, out _info) == 0) return false;

            _currentSubsong = index;
            _ended = false;
            _lastNativeLoopCount = 0;
            ConfigureSubsongStateLocked();
            ApplyLoopPolicyLocked(_loopController.Config);
            return true;
        }
    }

    #region ILoopPolicyStream Methods

    /// <summary>Applies a loop policy configuration to the live HivelyTracker replayer.</summary>
    /// <param name="config">Loop policy configuration to activate.</param>
    public void ApplyLoopPolicy(LoopPolicyConfig config)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return;
            ApplyLoopPolicyLocked(config);
        }
    }

    void ApplyLoopPolicyLocked(LoopPolicyConfig config)
    {
        _loopController.ApplyPolicy(config);
        _ended = false;
        HivelyNative.mcp_hvl_set_loop_mode(_ctx, _loopController.ShouldLoop ? 1 : 0);
    }

    #endregion

    #region IChipChannelStream & IAudioTrackStream Mute Controls

    /// <summary>Returns live snapshots for all active AHX/HVL synthesis channels.</summary>
    /// <returns>Ordered list of channel descriptors and live activity.</returns>
    public IReadOnlyList<ChipChannelInfo> GetChipChannels()
    {
        lock (_sync)
        {
            int count = _channelMixer.ChannelCount;
            if (_disposed || _ctx == IntPtr.Zero || count <= 0) return [];

            bool hasState = HivelyNative.mcp_hvl_get_state(_ctx, out HivelyNative.McpHvlState state) != 0;
            string prefix = _info.IsHvl != 0 ? "HVL Voice" : "AHX Voice";
            ChipChannelInfo[] result = new ChipChannelInfo[count];

            for (int i = 0; i < count; i++)
            {
                _channelMixer.GetChannelVu(i, out float vuL, out float vuR);
                float freq = hasState ? state.Voices[i].FreqHz : 0f;
                string badge = hasState ? FormatWaveformBadge(state.Voices[i].Waveform, state.Voices[i].RingActive != 0) : "Synth";
                string noteText = freq > 15f ? FrequencyToNoteLabel(freq) : string.Empty;

                result[i] = new ChipChannelInfo(
                    Index: i,
                    Name: $"{prefix} {i + 1}",
                    Group: _info.IsHvl != 0 ? "HivelyTracker" : "Amiga AHX",
                    HardwareBadge: badge,
                    Muted: _channelMixer.IsMuted(i),
                    Soloed: _channelMixer.IsSoloed(i),
                    VuLeft: vuL,
                    VuRight: vuR,
                    ActiveNoteText: noteText,
                    FrequencyHz: freq);
            }
            return result;
        }
    }

    /// <summary>Sets the mute state of a single AHX/HVL voice without disabling global tracker commands.</summary>
    /// <param name="channelIndex">Zero-based voice index.</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public void SetChipChannelMute(int channelIndex, bool muted)
    {
        lock (_sync)
        {
            if (_channelMixer.SetMute(channelIndex, muted))
                SyncNativeMuteMaskLocked();
        }
    }

    /// <summary>Toggles solo isolation on a single AHX/HVL voice.</summary>
    /// <param name="channelIndex">Zero-based voice index.</param>
    public void ToggleChipChannelSolo(int channelIndex)
    {
        lock (_sync)
        {
            if (_channelMixer.ToggleSolo(channelIndex))
                SyncNativeMuteMaskLocked();
        }
    }

    /// <summary>Inverts mute states across all AHX/HVL voices.</summary>
    public void InvertChipChannelMute()
    {
        lock (_sync)
        {
            if (_channelMixer.InvertMutes())
                SyncNativeMuteMaskLocked();
        }
    }

    /// <summary>Unmutes all AHX/HVL voices and clears solo isolation.</summary>
    public void ResetChipChannelMutes()
    {
        lock (_sync)
        {
            _channelMixer.ResetMutes();
            SyncNativeMuteMaskLocked();
        }
    }

    /// <summary>Toggles mute state on a voice through <see cref="IAudioTrackStream"/>.</summary>
    /// <param name="channel">Zero-based voice index.</param>
    /// <returns>True when the mute state changed.</returns>
    public bool ToggleChannelMute(int channel)
    {
        lock (_sync)
        {
            if (!_channelMixer.ToggleMute(channel)) return false;
            SyncNativeMuteMaskLocked();
            return true;
        }
    }

    /// <summary>Toggles solo isolation on a voice through <see cref="IAudioTrackStream"/>.</summary>
    /// <param name="channel">Zero-based voice index.</param>
    /// <returns>True when solo state changed.</returns>
    public bool SoloChannel(int channel)
    {
        lock (_sync)
        {
            if (!_channelMixer.ToggleSolo(channel)) return false;
            SyncNativeMuteMaskLocked();
            return true;
        }
    }

    /// <summary>Inverts channel mute states through <see cref="IAudioTrackStream"/>.</summary>
    /// <returns>True when mutes were inverted.</returns>
    public bool InvertChannelMutes()
    {
        lock (_sync)
        {
            if (!_channelMixer.InvertMutes()) return false;
            SyncNativeMuteMaskLocked();
            return true;
        }
    }

    /// <summary>Applies a mute predicate across all AHX/HVL voices.</summary>
    /// <param name="shouldMute">Predicate receiving voice index and total voice count.</param>
    /// <returns>True when applied.</returns>
    public bool SetChannelMuteMask(Func<int, int, bool> shouldMute)
    {
        lock (_sync)
        {
            if (!_channelMixer.SetMuteMask(shouldMute)) return false;
            SyncNativeMuteMaskLocked();
            return true;
        }
    }

    /// <summary>Unmutes all AHX/HVL voices through <see cref="IAudioTrackStream"/>.</summary>
    public void UnmuteAllChannels() => ResetChipChannelMutes();

    /// <summary>Copies recent isolated 48 kHz mono samples for a single AHX/HVL voice without consuming the ring buffer.</summary>
    /// <param name="channelIndex">Zero-based voice index.</param>
    /// <param name="destination">Target span receiving mono PCM samples in range -1..+1.</param>
    /// <returns>Number of samples copied.</returns>
    public int CopyChannelScope(int channelIndex, Span<float> destination)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || destination.IsEmpty || channelIndex < 0 || channelIndex >= _channelMixer.ChannelCount)
                return 0;

            int count = Math.Min(destination.Length, _scopeScratch.Length);
            uint copied = HivelyNative.mcp_hvl_read_channel_scope(_ctx, (uint)channelIndex, _scopeScratch, (uint)count);
            if (copied == 0) return 0;

            _scopeScratch.AsSpan(0, (int)copied).CopyTo(destination);
            return (int)copied;
        }
    }

    void SyncNativeMuteMaskLocked()
    {
        if (_disposed || _ctx == IntPtr.Zero) return;
        ushort mask = (ushort)_channelMixer.GetHardwareMuteMask();
        HivelyNative.mcp_hvl_set_mute_mask(_ctx, mask);
    }

    #endregion

    #region IChipHardwareOptions Implementation

    /// <summary>Returns live hardware stereo separation controls for AHX/HVL playback.</summary>
    /// <returns>Ordered list of hardware options.</returns>
    public IReadOnlyList<HardwareOptionSpec> GetHardwareOptions()
    {
        lock (_sync)
        {
            return
            [
                new HardwareOptionSpec(
                    Id: "stereo_separation",
                    Label: "Amiga Paula Stereo Separation",
                    Description: "Controls AHX/HVL L-R-R-L panning separation from pure mono (0%) to authentic Amiga Paula hard separation (100%).",
                    Group: "Stereo",
                    Unit: "%",
                    Kind: HardwareOptionKind.Choice,
                    Choices:
                    [
                        new("0", "0% (Mono)"),
                        new("1", "25% (Subtle)"),
                        new("2", "50% (Amiga Crossfeed)"),
                        new("3", "75% (Wide)"),
                        new("4", "100% (Amiga Paula Hard L-R-R-L)")
                    ],
                    CurrentValue: _stereoLevel.ToString(CultureInfo.InvariantCulture))
            ];
        }
    }

    /// <summary>Applies a hardware option update directly to the live HivelyTracker replayer.</summary>
    /// <param name="optionId">Hardware option identifier.</param>
    /// <param name="value">Invariant string value.</param>
    /// <returns>True if applied successfully.</returns>
    public bool ApplyHardwareOption(string optionId, string value)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return false;
            if (optionId != "stereo_separation") return false;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int level))
                return false;

            level = Math.Clamp(level, 0, 4);
            HivelyNative.mcp_hvl_set_stereo_separation(_ctx, (uint)level);
            _stereoLevel = level;
            return true;
        }
    }

    /// <summary>Returns one-click Amiga Paula stereo presets for instant acoustic A/B comparisons.</summary>
    /// <returns>Ordered list of hardware presets.</returns>
    public IReadOnlyList<HardwarePresetSpec> GetHardwarePresets() =>
    [
        new(
            Id: "amiga_paula_100",
            Label: "Amiga Paula 100%",
            Description: "Authentic Amiga 500/1200 hard L-R-R-L stereo panning across channels 1–4.",
            Values: new Dictionary<string, string> { ["stereo_separation"] = "4" }),
        new(
            Id: "amiga_crossfeed_50",
            Label: "Amiga Crossfeed 50%",
            Description: "Headphone-friendly 50% crossfeed preserving Amiga stereo positioning without fatigue.",
            Values: new Dictionary<string, string> { ["stereo_separation"] = "2" }),
        new(
            Id: "mono",
            Label: "Mono",
            Description: "Collapses all voices to centered mono matching single-speaker CRT monitors.",
            Values: new Dictionary<string, string> { ["stereo_separation"] = "0" })
    ];

    #endregion

    #region ITrackerStream & Legacy TrackerSnapshot

    /// <summary>No-op because AHX/HVL does not support per-instrument mute.</summary>
    /// <param name="instrumentIndex">Zero-based instrument index.</param>
    /// <param name="muted">Requested mute state.</param>
    public void SetInstrumentMute(int instrumentIndex, bool muted) { }

    /// <summary>No-op because AHX/HVL does not expose live audition notes.</summary>
    /// <param name="instrumentIndex">Zero-based instrument index.</param>
    /// <param name="midiNote">MIDI note number.</param>
    public void PlayAuditionNote(int instrumentIndex, int midiNote = 60) { }

    /// <summary>Captures an uncapped rich 4–16 channel tracker snapshot with dual-FX columns, track IDs, and transpose metadata.</summary>
    /// <returns>Rich tracker snapshot or null if disposed.</returns>
    public TrackerRichSnapshot? GetRichTrackerSnapshot()
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return null;
            if (HivelyNative.mcp_hvl_get_state(_ctx, out HivelyNative.McpHvlState state) == 0) return null;

            int chans = Math.Clamp((int)_info.Channels, 1, MaxChannels);
            int curPos = Math.Clamp((int)state.Pos, 0, Math.Max(0, _info.Positions - 1));
            int curRow = Math.Clamp((int)state.Row, 0, Math.Max(0, _info.TrackLength - 1));
            int totalRows = Math.Max(1, (int)_info.TrackLength);
            double bpm = 125.0 * Math.Max(1, (int)_info.SpeedMultiplier);

            float[] levels = new float[chans];
            bool[] muted = new bool[chans];
            int activeVoices = 0;
            for (int c = 0; c < chans; c++)
            {
                levels[c] = state.Voices[c].VuPeak;
                muted[c] = !_channelMixer.IsAudible(c);
                if (state.Voices[c].Volume > 0 && !muted[c]) activeVoices++;
            }

            List<TrackerRichRow> visibleRows = new(9);
            HivelyNative.McpHvlCell[] rowCells = new HivelyNative.McpHvlCell[chans];
            for (int dr = -4; dr <= 4; dr++)
            {
                int r = curRow + dr;
                if (r < 0 || r >= totalRows) continue;
                int got = HivelyNative.mcp_hvl_get_pattern_row(_ctx, (uint)curPos, (uint)r, rowCells, (uint)chans);
                TrackerRichCell[] richCells = new TrackerRichCell[chans];
                for (int c = 0; c < chans; c++)
                {
                    richCells[c] = c < got
                        ? FormatRichCell(rowCells[c], _info.IsHvl != 0)
                        : new TrackerRichCell("...", "..", "..", "...");
                }
                visibleRows.Add(new TrackerRichRow(r, r == curRow, richCells));
            }

            string hint = _info.IsHvl != 0 ? "HVL Synth" : "AHX Synth";
            List<TrackerInstrumentInfo> instruments = new(_instrumentNames.Length);
            for (int i = 0; i < _instrumentNames.Length; i++)
                instruments.Add(new TrackerInstrumentInfo(i, _instrumentNames[i], false, 0, hint));

            string trackerType = _info.IsHvl != 0 ? $"HivelyTracker v{_info.FormatVersion}" : $"AHX (Abyss' Highest eXperience) v{_info.FormatVersion}";
            return new TrackerRichSnapshot(
                TrackerType: trackerType,
                OriginalType: "Pure Algorithmic Synth (0B PCM)",
                SongTitle: _songTitle,
                EmbeddedComments: EmbeddedComment ?? string.Empty,
                CurrentOrder: curPos,
                TotalOrders: _info.Positions,
                CurrentPattern: curPos,
                CurrentRow: curRow,
                PatternRows: totalRows,
                ChannelCount: chans,
                Bpm: bpm,
                Speed: Math.Max(1, (int)state.Tempo),
                RowsPerBeat: 4,
                RowsPerMeasure: 16,
                ActivePlayingVoices: activeVoices,
                VisibleRows: visibleRows,
                ChannelLevels: levels,
                ChannelMuted: muted,
                OrderTimestamps: _orderTimestamps,
                Instruments: instruments);
        }
    }

    /// <summary>Captures a backward-compatible legacy tracker snapshot for existing tracker views.</summary>
    /// <returns>Legacy tracker snapshot or null if disposed.</returns>
    public TrackerSnapshot? GetTrackerSnapshot()
    {
        TrackerRichSnapshot? rich = GetRichTrackerSnapshot();
        if (rich is null) return null;

        int visCh = Math.Min(rich.ChannelCount, 12);
        string[] currentCells = new string[visCh];
        float[] levels = new float[visCh];
        bool[] muted = new bool[visCh];
        for (int c = 0; c < visCh; c++)
        {
            levels[c] = c < rich.ChannelLevels.Count ? rich.ChannelLevels[c] : 0f;
            muted[c] = c < rich.ChannelMuted.Count && rich.ChannelMuted[c];
            currentCells[c] = "... .. ...";
        }

        List<TrackerRowView> rowViews = new(rich.VisibleRows.Count);
        foreach (TrackerRichRow rr in rich.VisibleRows)
        {
            string[] formatted = new string[visCh];
            for (int c = 0; c < visCh; c++)
            {
                TrackerRichCell cell = c < rr.Cells.Count ? rr.Cells[c] : new TrackerRichCell("...", "..", "..", "...");
                formatted[c] = string.IsNullOrEmpty(cell.Fx2)
                    ? $"{cell.Note} {cell.Instrument} {cell.Effect}"
                    : $"{cell.Note} {cell.Instrument} {cell.Effect} {cell.Fx2}";
            }
            if (rr.IsCurrent) currentCells = formatted;
            rowViews.Add(new TrackerRowView(rr.RowNumber, rr.IsCurrent, formatted));
        }

        return new TrackerSnapshot(
            rich.TrackerType,
            rich.SongTitle,
            rich.EmbeddedComments,
            rich.CurrentOrder,
            rich.TotalOrders,
            rich.CurrentPattern,
            rich.CurrentRow,
            rich.PatternRows,
            rich.ChannelCount,
            rich.Bpm,
            rich.Speed,
            currentCells,
            levels,
            [.. rowViews],
            muted,
            _instrumentNames);
    }

    #endregion

    #region IRichCultureMetadata Implementation

    /// <summary>Returns rich AHX/HVL cultural and synthesis metadata including all 1..64 instrument notes.</summary>
    /// <returns>Immutable rich culture snapshot.</returns>
    public RichCultureSnapshot GetCultureMetadata()
    {
        lock (_sync)
        {
            int ciaHz = 50 * Math.Max(1, (int)_info.SpeedMultiplier);
            string formatLabel = _info.IsHvl != 0
                ? $"HivelyTracker v{_info.FormatVersion} (HVL)"
                : $"Abyss' Highest eXperience v{_info.FormatVersion} (AHX)";

            List<CultureField> fields =
            [
                new("Decoder Engine", "libhively (Live Synth)", "Engine"),
                new("Format", formatLabel, "Format"),
                new("Synthesis Architecture", "Pure Algorithmic Wavetable + PList VM", "Hardware"),
                new("Embedded PCM Samples", "0 bytes (100% Real-Time Synthesized)", "Hardware"),
                new("Channels", _info.Channels.ToString(CultureInfo.InvariantCulture), "Structure"),
                new("CIA Replay Rate", $"{ciaHz} Hz ({_info.SpeedMultiplier}×)", "Hardware"),
                new("Song Positions", _info.Positions.ToString(CultureInfo.InvariantCulture), "Structure"),
                new("Restart Position", _info.RestartPos.ToString(CultureInfo.InvariantCulture), "Structure"),
                new("Track Pool", $"{_info.TrackCount} reusable tracks × {_info.TrackLength} rows", "Structure"),
                new("Synth Instruments", _info.InstrumentCount.ToString(CultureInfo.InvariantCulture), "Structure"),
                new("Subsongs", SubsongCount.ToString(CultureInfo.InvariantCulture), "Structure")
            ];

            List<CultureSection> sections = [];
            if (_demosceneNotes.Length > 0)
            {
                sections.Add(new CultureSection(
                    Title: $"Synth Instruments & Demoscene Notes ({_demosceneNotes.Length})",
                    Kind: CultureSectionKind.Preformatted,
                    Content: string.Join(Environment.NewLine, _demosceneNotes),
                    Lines: _demosceneNotes));
            }

            List<TrackSectionMarker> markers = [];
            if (IntroDuration is { TotalMilliseconds: > 0 } intro)
                markers.Add(new TrackSectionMarker(intro, $"Loop Restart (Pos {_info.RestartPos:D2})"));

            const int pcmBytesPerSec = AppConstants.MasterSampleRate * AppConstants.MasterChannels * 2;
            var compression = new CompressionStats(_originalFileBytes, _originalFileBytes, Duration, pcmBytesPerSec);

            return new RichCultureSnapshot(
                FormatKey: _formatKey,
                Title: string.IsNullOrWhiteSpace(_songTitle) ? Path.GetFileNameWithoutExtension(_filePath) : _songTitle,
                Artist: string.Empty,
                OriginalFileBytes: _originalFileBytes,
                DecodedPcmBytesPerSecond: pcmBytesPerSec,
                Compression: compression,
                Subsongs: _subsongs,
                SectionMarkers: markers,
                DemosceneNotes: _demosceneNotes,
                Fields: fields,
                Sections: sections);
        }
    }

    #endregion

    #region IMathWaveTelemetry Implementation

    /// <summary>Captures live dynamic 4–128 byte wavetable buffers, PWM duty, LP/HP filter positions, ring modulation, and PList VM cursors.</summary>
    /// <returns>Live telemetry snapshot or null if disposed.</returns>
    public MathWaveTelemetrySnapshot? GetMathWaveTelemetry()
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return null;
            if (HivelyNative.mcp_hvl_get_state(_ctx, out HivelyNative.McpHvlState state) == 0) return null;

            int chans = Math.Clamp((int)_info.Channels, 1, MaxChannels);
            List<IReadOnlyList<string>> rows = new(chans);
            List<TelemetryVisualBlock> activeBlocks = new(chans);
            TelemetryVisualBlock? fallbackIdleBlock = null;

            for (int c = 0; c < chans; c++)
            {
                HivelyNative.McpHvlVoiceState v = state.Voices[c];
                int wlClamped = Math.Clamp((int)v.WaveLength, 0, 5);
                int dynamicWaveLen = v.Waveform == 3 ? 128 : (4 << wlClamped);

                sbyte[] waveCopy = new sbyte[dynamicWaveLen];
                if (v.WaveSamples is not null)
                    Array.Copy(v.WaveSamples, 0, waveCopy, 0, Math.Min(dynamicWaveLen, v.WaveSamples.Length));

                bool hasWaveSignal = HasNonZeroSamples(waveCopy);
                bool isIdle = !hasWaveSignal && v.Volume == 0 && v.FreqHz <= 15f;
                bool isSquare = !isIdle && v.Waveform == 2;
                float pwmDuty = isSquare ? ComputeSquareDuty(v.SquarePos, wlClamped) : -1f;

                string waveLabel = isIdle ? "Idle" : FormatWaveformLabel(v.Waveform);
                string filterText = FormatFilterLabel(v.FilterPos, v.FilterOn != 0);
                string ringText = v.RingActive != 0
                    ? $"{(v.RingWaveform == 0 ? "Tri" : "Saw")} P:{v.RingPeriod:X3}"
                    : "--";
                string plistText = v.PListLen > 0
                    ? $"{Math.Max(0, (int)v.PListPos):D2}/{v.PListLen:D2} (spd {v.PListSpeed})"
                    : "--";
                string insLabel = v.InstrumentIdx > 0 && v.InstrumentIdx <= _instrumentNames.Length
                    ? $"#{v.InstrumentIdx:D2} {_instrumentNames[v.InstrumentIdx - 1]}"
                    : "--";

                rows.Add(
                [
                    $"V{c + 1:D2}",
                    v.FreqHz > 15f ? $"{FrequencyToNoteLabel(v.FreqHz)} ({v.FreqHz.ToString("F1", CultureInfo.InvariantCulture)} Hz)" : "--",
                    isIdle ? "Idle" : $"{waveLabel} ({dynamicWaveLen}B)",
                    $"{v.Volume:D2}/64",
                    isSquare ? $"{(int)Math.Round(pwmDuty * 100f)}%" : "--",
                    filterText,
                    ringText,
                    plistText,
                    _channelMixer.IsAudible(c) ? $"{(int)(v.VuPeak * 100f):D2}%" : "MUTE"
                ]);

                string[] plistRows = v.InstrumentIdx > 0 && v.InstrumentIdx <= _instrumentPLists.Length
                    ? _instrumentPLists[v.InstrumentIdx - 1]
                    : [];

                string blockTitle = isIdle
                    ? $"Voice {c + 1} · Idle"
                    : $"Voice {c + 1} · {dynamicWaveLen}B · {filterText}" +
                      (insLabel != "--" ? $" · {insLabel}" : string.Empty);

                var block = new WavetableVisualBlock(
                    Title: blockTitle,
                    Group: _info.IsHvl != 0 ? "HVL Wavetable Synth" : "AHX Wavetable Synth",
                    Samples: waveCopy,
                    WaveformLabel: waveLabel,
                    PwmDuty: pwmDuty,
                    FilterPos: v.FilterPos,
                    RingModActive: v.RingActive != 0,
                    PListRows: plistRows,
                    PListCursor: v.PListLen > 0 ? Math.Clamp((int)v.PListPos, 0, Math.Max(0, plistRows.Length - 1)) : -1,
                    Caption: Strings.ChipLabCaptionWavetable);

                if (hasWaveSignal)
                    activeBlocks.Add(block);
                else
                    fallbackIdleBlock ??= block;
            }

            List<TelemetryVisualBlock> blocks = activeBlocks.Count > 0
                ? activeBlocks
                : (fallbackIdleBlock is not null ? [fallbackIdleBlock] : []);

            int ciaHz = 50 * Math.Max(1, (int)_info.SpeedMultiplier);
            string subtitle = $"Pos {state.Pos:D2}/{_info.Positions:D2} Row {state.Row:D2} | Spd {state.Tempo} | CIA {ciaHz} Hz | Sep {_stereoLevel * 25}%";
            var table = new LiveTelemetryTable(
                Subtitle: subtitle,
                Columns: ["Voice", "Pitch / Hz", "Wave (Len)", "Vol", "PWM", "Filter", "RingMod", "PList VM", "VU"],
                Rows: rows);

            string engineLabel = _info.IsHvl != 0
                ? $"Amiga Paula · HVL {_info.Channels}CH ({ciaHz} Hz)"
                : $"Amiga Paula · AHX {_info.Channels}CH ({ciaHz} Hz)";

            return new MathWaveTelemetrySnapshot(engineLabel, table, blocks);
        }
    }

    #endregion

    #region Private Helpers & Disposal

    void LoadStaticMetadataLocked()
    {
        _songTitle = HivelyNative.DecodeNullTerminated(_info.Title);

        int insCount = _info.InstrumentCount;
        _instrumentNames = new string[insCount];
        _instrumentPLists = new string[insCount][];
        List<string> notes = [];
        byte[] nameBuf = new byte[128];
        HivelyNative.McpHvlPlsEntry[] plistBuf = new HivelyNative.McpHvlPlsEntry[MaxPListRows];

        for (int i = 1; i <= insCount; i++)
        {
            Array.Clear(nameBuf);
            string name = HivelyNative.mcp_hvl_get_instrument_name(_ctx, (uint)i, nameBuf, (uint)nameBuf.Length) != 0
                ? HivelyNative.DecodeNullTerminated(nameBuf)
                : string.Empty;
            _instrumentNames[i - 1] = name;
            if (!string.IsNullOrWhiteSpace(name))
                notes.Add($"{i:D2}: {name}");

            int got = HivelyNative.mcp_hvl_get_instrument_plist(_ctx, (uint)i, plistBuf, (uint)plistBuf.Length);
            if (got > 0)
            {
                string[] rows = new string[got];
                for (int r = 0; r < got; r++)
                    rows[r] = FormatPListRow(r, plistBuf[r]);
                _instrumentPLists[i - 1] = rows;
            }
            else
            {
                _instrumentPLists[i - 1] = [];
            }
        }
        _demosceneNotes = [.. notes];

        int subCount = SubsongCount;
        _subsongs = new SubsongInfo[subCount];
        for (int s = 0; s < subCount; s++)
        {
            string label = s == 0 && !string.IsNullOrWhiteSpace(_songTitle)
                ? _songTitle
                : $"Subsong {s + 1}";
            _subsongs[s] = new SubsongInfo(s, label, s == 0 ? TimeSpan.FromMilliseconds(_info.DurationMs) : TimeSpan.Zero);
        }
    }

    void ConfigureSubsongStateLocked()
    {
        _loopController.ConfigureTrack(_info.NaturallyLoops != 0);

        int posCount = _info.Positions;
        _orderTimestamps = new TimeSpan[posCount];
        TimeSpan lastValid = TimeSpan.Zero;
        for (int p = 0; p < posCount; p++)
        {
            int ms = HivelyNative.mcp_hvl_get_order_timestamp_ms(_ctx, (uint)p);
            if (ms >= 0) lastValid = TimeSpan.FromMilliseconds(ms);
            _orderTimestamps[p] = lastValid;
        }
    }

    static TrackerRichCell FormatRichCell(HivelyNative.McpHvlCell cell, bool isHvl)
    {
        string note = cell.Note is >= 1 and <= 60 ? FormatNoteNumber(cell.Note) : "...";
        string inst = cell.Instrument > 0 ? $"{cell.Instrument:D2}" : "..";
        string fx1 = cell.Fx1 != 0 || cell.Fx1Param != 0 ? $"{cell.Fx1:X1}{cell.Fx1Param:X2}" : "...";
        string? fx2 = isHvl && (cell.Fx2 != 0 || cell.Fx2Param != 0) ? $"{cell.Fx2:X1}{cell.Fx2Param:X2}" : null;

        TrackerCellHighlight hl = TrackerCellHighlight.None;
        if (cell.Note is >= 1 and <= 60) hl |= TrackerCellHighlight.Note;
        if (cell.Instrument > 0) hl |= TrackerCellHighlight.Instrument;
        if (cell.Fx1 != 0 || cell.Fx1Param != 0) hl |= TrackerCellHighlight.Effect | TrackerCellHighlight.Parameter;
        if (!string.IsNullOrEmpty(fx2)) hl |= TrackerCellHighlight.SecondaryEffect;

        return new TrackerRichCell(
            Note: note,
            Instrument: inst,
            Volume: "..",
            Effect: fx1,
            Highlight: hl,
            Fx2: fx2,
            TrackId: cell.TrackId,
            Transpose: cell.Transpose != 0 ? cell.Transpose : null);
    }

    static string FormatPListRow(int rowIndex, HivelyNative.McpHvlPlsEntry e)
    {
        string note = e.Note is >= 1 and <= 60 ? FormatNoteNumber(e.Note) : "---";
        string fix = e.Fixed != 0 ? "*" : " ";
        string wave = e.Waveform switch
        {
            1 => "TRI",
            2 => "SAW",
            3 => "PWM",
            4 => "NOI",
            _ => "..."
        };
        string fx1 = $"{(byte)e.Fx0:X1}{(byte)e.FxParam0:X2}";
        string fx2 = $"{(byte)e.Fx1:X1}{(byte)e.FxParam1:X2}";
        return $"{rowIndex:D2}: {note}{fix} {wave} {fx1} {fx2}";
    }

    static string FormatNoteNumber(int note1To60)
    {
        int zeroBased = note1To60 - 1;
        int semi = zeroBased % 12;
        int octave = (zeroBased / 12) + 1;
        return $"{NoteNames[semi]}{octave}";
    }

    static float ComputeSquareDuty(byte squarePos, int waveLength)
    {
        int x = squarePos << (5 - Math.Clamp(waveLength, 0, 5));
        if (x > 32) x = 64 - x;
        int effective = Math.Clamp(x, 1, 32);
        return effective / 64f;
    }

    static bool HasNonZeroSamples(sbyte[] samples)
    {
        for (int i = 0; i < samples.Length; i++)
        {
            if (samples[i] != 0) return true;
        }
        return false;
    }

    static string FormatWaveformLabel(byte waveform) => waveform switch
    {
        0 => "Triangle",
        1 => "Sawtooth",
        2 => "Square (PWM)",
        3 => "White Noise",
        _ => "Synth"
    };

    static string FormatWaveformBadge(byte waveform, bool ringActive)
    {
        string core = waveform switch
        {
            0 => "TRI",
            1 => "SAW",
            2 => "PWM",
            3 => "NOISE",
            _ => "SYNTH"
        };
        return ringActive ? $"{core}+RM" : core;
    }

    static string FormatFilterLabel(byte filterPos, bool filterOn)
    {
        if (filterPos == 32 || filterPos == 0) return filterOn ? "BYPASS (LFO)" : "BYPASS";
        if (filterPos < 32) return $"LP {filterPos:D2}{(filterOn ? " LFO" : string.Empty)}";
        return $"HP {filterPos - 32:D2}{(filterOn ? " LFO" : string.Empty)}";
    }

    static string FrequencyToNoteLabel(float freqHz)
    {
        if (!float.IsFinite(freqHz) || freqHz <= 15f) return string.Empty;
        double midi = 69.0 + (12.0 * Math.Log2(freqHz / 440.0));
        int rounded = (int)Math.Round(midi);
        if (rounded is < 0 or > 127) return string.Empty;
        int semi = ((rounded % 12) + 12) % 12;
        int octave = (rounded / 12) - 1;
        return $"{NoteNames[semi]}{octave}";
    }

    void ReleaseNativeHandle()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_ctx != IntPtr.Zero)
            {
                HivelyNative.mcp_hvl_close(_ctx);
                _ctx = IntPtr.Zero;
            }
        }
    }

    /// <summary>Releases the native HivelyTracker context.</summary>
    public void Dispose()
    {
        ReleaseNativeHandle();
        GC.SuppressFinalize(this);
    }

    #endregion
}
