using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>P/Invoke bindings for the native StSound Atari ST YM2149 bridge (libstsound.dll).</summary>
internal static class StSoundNative
{
    const string Dll = "libstsound";

    [StructLayout(LayoutKind.Sequential)]
    public struct McpYmInfo
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public byte[] Title;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public byte[] Author;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 512)]
        public byte[] Comment;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] SongType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]
        public byte[] SongPlayer;
        public uint DurationMs;
        public uint TotalFrames;
        public uint LoopFrame;
        public uint LoopStartMs;
        public uint MasterClockHz;
        public uint PlayerRateHz;
        public ushort DigidrumCount;
        public byte ChannelCount;
        public byte IsSeekable;
        public byte IsYmChip;
        public byte Pad0;
        public byte Pad1;
        public byte Pad2;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct McpYmState
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
        public float[] ToneFreqHz;
        public float EnvFreqHz;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
        public float[] VuPeak;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
        public uint[] SidFreqHz;
        public uint CurrentFrame;
        public uint PositionMs;
        public uint LoopCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
        public ushort[] TonePeriod;
        public ushort EnvPeriod;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 14)]
        public byte[] Regs;
        public byte NoisePeriod;
        public byte MixerReg;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
        public byte[] VolRaw;
        public byte EnvLevel;
        public byte EnvShape;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
        public byte[] DrumActive;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
        public byte[] SidActive;
        public byte SyncBuzzerOn;
        public byte SyncBuzzerShape;
        public byte IsOver;
        public byte Pad0;
        public byte Pad1;
    }

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mcp_ym_open_mem(byte[] data, uint size, uint sampleRate);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_ym_close(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_ym_get_info(IntPtr ctx, out McpYmInfo outInfo);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mcp_ym_get_last_error(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint mcp_ym_render_f32(IntPtr ctx, [Out] float[] stereoOut, uint frameCount);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint mcp_ym_read_channel_scope(IntPtr ctx, uint ch, [Out] float[] monoOut, uint maxSamples);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_ym_set_loop_mode(IntPtr ctx, int loopMode);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_ym_set_mute_mask(IntPtr ctx, byte muteMask);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_ym_set_lowpass(IntPtr ctx, int enabled);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_ym_set_stereo_mode(IntPtr ctx, int mode);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_ym_seek_ms(IntPtr ctx, uint timeMs);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_ym_get_state(IntPtr ctx, out McpYmState outState);

    /// <summary>Decodes a null-terminated native byte buffer into a trimmed string.</summary>
    /// <param name="bytes">Native byte buffer.</param>
    /// <returns>Decoded string.</returns>
    public static string DecodeNullTerminated(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return string.Empty;
        int len = Array.IndexOf(bytes, (byte)0);
        if (len < 0) len = bytes.Length;
        return len == 0 ? string.Empty : Encoding.Latin1.GetString(bytes, 0, len).TrimEnd();
    }
}

/// <summary>
/// Real-time native Atari ST YM2149 (.ym) chip stream decoder powered by StSound (libstsound.dll).
/// Exposes 3-channel YM Voice A/B/C mixing and Corrscope PCM, authentic Mono/ABC/ACB stereo and
/// Atari low-pass filtering, exact loopFrame seeking, 16-shape hardware envelope visualization,
/// Atari ST special FX badges (DigiDrum, SID-Voice, Sync-Buzzer), and a live 14-register matrix.
/// </summary>
public sealed class StSoundStream :
    IAudioTrackStream,
    IChipChannelStream,
    IChipHardwareOptions,
    ILoopPolicyStream,
    IRichCultureMetadata,
    IMathWaveTelemetry
{
    const bool IsLogEnabled = true;

    static readonly string[] NoteNames = ["C-", "C#", "D-", "D#", "E-", "F-", "F#", "G-", "G#", "A-", "A#", "B-"];

    readonly object _sync = new();
    readonly ChipChannelScopeMixer _channelMixer;
    readonly LoopPolicyController _loopController = new(AppConstants.MasterSampleRate);
    readonly long _originalFileBytes;
    readonly string _filePath;

    IntPtr _ctx;
    bool _disposed;
    volatile bool _ended;
    StSoundNative.McpYmInfo _info;
    string _title = string.Empty;
    string _author = string.Empty;
    string _comment = string.Empty;
    string _songType = string.Empty;
    string _songPlayer = string.Empty;
    bool _lowpassEnabled = true;
    int _stereoMode; // 0 = Mono, 1 = ABC, 2 = ACB
    uint _lastNativeLoopCount;
    float[] _renderScratch = new float[4096 * 2];
    float[] _scopeScratch = new float[4096];

    /// <summary>Output IEEE float stereo 48 kHz wave format.</summary>
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

    /// <summary>Display name of the StSound decoder backend.</summary>
    public string DecoderName => string.IsNullOrWhiteSpace(_songType)
        ? "libstsound (Atari YM2149)"
        : $"libstsound ({_songType})";

    /// <summary>Exact playback duration computed from YM frame count and player rate.</summary>
    public TimeSpan Duration => TimeSpan.FromMilliseconds(_info.DurationMs);

    /// <summary>True when the loaded YM sub-format supports O(1) timeline seeking.</summary>
    public bool CanSeek => _info.IsSeekable != 0;

    /// <summary>True once playback has finished under the active loop policy.</summary>
    public bool IsEnded => _ended;

    /// <summary>Embedded song comment from the YM file header.</summary>
    public string? EmbeddedComment => string.IsNullOrWhiteSpace(_comment) ? null : _comment;

    /// <summary>Current playback position within the YM register stream.</summary>
    public TimeSpan Position
    {
        get
        {
            lock (_sync)
            {
                if (_disposed || _ctx == IntPtr.Zero) return TimeSpan.Zero;
                return StSoundNative.mcp_ym_get_state(_ctx, out StSoundNative.McpYmState state) != 0
                    ? TimeSpan.FromMilliseconds(state.PositionMs)
                    : TimeSpan.Zero;
            }
        }
    }

    #region ILoopPolicyStream Properties

    /// <summary>True when the YM stream has repeating frame data.</summary>
    public bool NaturallyLoops => _loopController.NaturallyLoops;

    /// <summary>Intro duration preceding <c>loopFrame</c>, if non-zero.</summary>
    public TimeSpan? IntroDuration => _info.LoopStartMs > 0 ? TimeSpan.FromMilliseconds(_info.LoopStartMs) : null;

    /// <summary>Duration of one repeating loop cycle from <c>loopFrame</c> to the last frame.</summary>
    public TimeSpan? LoopDuration => _info.DurationMs > _info.LoopStartMs
        ? TimeSpan.FromMilliseconds(_info.DurationMs - _info.LoopStartMs)
        : (_info.DurationMs > 0 ? TimeSpan.FromMilliseconds(_info.DurationMs) : null);

    /// <summary>Format-embedded fade-out duration (not defined in YM files).</summary>
    public TimeSpan? EmbeddedFadeDuration => null;

    /// <summary>Number of complete loop wraps elapsed since playback started.</summary>
    public int CompletedLoops => _loopController.CompletedLoops;

    /// <summary>True while executing the smart fade-out ramp.</summary>
    public bool IsFadingOut => _loopController.IsFadingOut;

    /// <summary>Active loop termination policy mode.</summary>
    public LoopPolicyMode ActiveLoopPolicy => _loopController.ActiveLoopPolicy;

    /// <summary>True once playback has finished under the active loop policy.</summary>
    public bool HasReachedPolicyEnd => _ended;

    /// <summary>Localized human-readable loop status badge.</summary>
    public string LoopStatusBadge => _loopController.LoopStatusBadge;

    #endregion

    #region IChipChannelStream & IChipHardwareOptions Properties

    /// <summary>Count of currently audible hardware voices.</summary>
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

    /// <summary>True for YM2..YM6 chip tracks where isolated 3-channel Corrscope PCM is captured.</summary>
    public bool SupportsPerChannelScope => _info.IsYmChip != 0;

    /// <summary>Sample rate in hertz of per-channel Corrscope PCM buffers.</summary>
    public int ScopeSampleRate => AppConstants.MasterSampleRate;

    /// <summary>Stable hardware option persistence scope key for StSound.</summary>
    public string HardwareScopeKey => "stsound";

    #endregion

    /// <summary>Opens an Atari ST / Spectrum / Amstrad .ym music file into RAM and starts live YM2149 synthesis.</summary>
    /// <param name="filePath">Path to the .ym file.</param>
    public StSoundStream(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            throw new FileNotFoundException("YM file not found.", filePath);

        _filePath = filePath;
        byte[] data = AudioDecoderFactory.ReadTrackBytesResilient(filePath);
        _originalFileBytes = data.Length;

        _ctx = StSoundNative.mcp_ym_open_mem(data, (uint)data.Length, (uint)AppConstants.MasterSampleRate);
        if (_ctx == IntPtr.Zero)
            throw new InvalidDataException($"libstsound failed to load '{Path.GetFileName(filePath)}'.");

        try
        {
            if (StSoundNative.mcp_ym_get_info(_ctx, out _info) == 0)
                throw new InvalidDataException($"libstsound failed to query info for '{Path.GetFileName(filePath)}'.");

            _title = StSoundNative.DecodeNullTerminated(_info.Title);
            _author = StSoundNative.DecodeNullTerminated(_info.Author);
            _comment = StSoundNative.DecodeNullTerminated(_info.Comment);
            _songType = StSoundNative.DecodeNullTerminated(_info.SongType);
            _songPlayer = StSoundNative.DecodeNullTerminated(_info.SongPlayer);

            int chans = Math.Clamp((int)_info.ChannelCount, 1, 8);
            _channelMixer = new ChipChannelScopeMixer(chans, AppConstants.MasterSampleRate, enableScope: false);

            _loopController.ConfigureTrack(_info.TotalFrames > 0 || _info.DurationMs > 0);
            _loopController.ApplyPolicy(new LoopPolicyConfig(LoopPolicyMode.PlayOnce));
            StSoundNative.mcp_ym_set_loop_mode(_ctx, 0);
            StSoundNative.mcp_ym_set_lowpass(_ctx, 1);
            StSoundNative.mcp_ym_set_stereo_mode(_ctx, 0);

            Log($"Opened {DecoderName}: '{_title}' by '{_author}', duration={_info.DurationMs}ms, clock={_info.MasterClockHz}Hz, rate={_info.PlayerRateHz}Hz", isRun: IsLogEnabled);
        }
        catch (Exception ex)
        {
            Log($"StSoundStream initialization failed for '{filePath}': {ex.Message}", isRun: IsLogEnabled);
            ReleaseNativeHandle();
            throw;
        }
    }

    /// <summary>Finalizer ensuring native StSound resources are freed if Dispose was not called.</summary>
    ~StSoundStream() => ReleaseNativeHandle();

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

            uint framesRendered = StSoundNative.mcp_ym_render_f32(_ctx, _renderScratch, (uint)framesRequested);
            if (framesRendered == 0)
            {
                _ended = true;
                _loopController.MarkEnded();
                return 0;
            }

            if (StSoundNative.mcp_ym_get_state(_ctx, out StSoundNative.McpYmState state) != 0)
            {
                while (_lastNativeLoopCount < state.LoopCount)
                {
                    _lastNativeLoopCount++;
                    _loopController.NotifyLoopCompleted();
                }

                if (_info.IsYmChip != 0)
                {
                    for (int c = 0; c < 3 && c < _channelMixer.ChannelCount; c++)
                    {
                        float vu = state.VuPeak[c];
                        _channelMixer.UpdateChannelVu(c, vu, vu);
                    }
                }

                if (state.IsOver != 0 && !_loopController.ShouldLoop)
                {
                    _ended = true;
                    _loopController.MarkEnded();
                }
            }

            int samplesWritten = (int)framesRendered * 2;
            Span<float> span = _renderScratch.AsSpan(0, samplesWritten);
            _loopController.AdvanceFrames((int)framesRendered);
            if (_loopController.ApplyFade(span, (int)framesRendered))
                _ended = true;

            span.CopyTo(buffer.AsSpan(offset, samplesWritten));
            return samplesWritten;
        }
    }

    /// <summary>Performs O(1) timeline seek to the requested position.</summary>
    /// <param name="position">Target playback timestamp.</param>
    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || !CanSeek) return;
            uint targetMs = (uint)Math.Clamp(position.TotalMilliseconds, 0.0, Math.Max(0, (int)_info.DurationMs - 1));
            StSoundNative.mcp_ym_seek_ms(_ctx, targetMs);
            _ended = false;
            _lastNativeLoopCount = 0;
            _loopController.ResetOnSeek(TimeSpan.FromMilliseconds(targetMs));
            _channelMixer.ClearScopes();
        }
    }

    #region ILoopPolicyStream Methods

    /// <summary>Applies a loop policy configuration to the live YM2149 player.</summary>
    /// <param name="config">Loop policy configuration to activate.</param>
    public void ApplyLoopPolicy(LoopPolicyConfig config)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return;
            _loopController.ApplyPolicy(config);
            _ended = false;
            StSoundNative.mcp_ym_set_loop_mode(_ctx, _loopController.ShouldLoop ? 1 : 0);
        }
    }

    #endregion

    #region IChipChannelStream & IAudioTrackStream Mute Controls

    /// <summary>Returns live snapshots for YM2149 Voices A, B, and C (or tracker/mix channels).</summary>
    /// <returns>Ordered list of channel descriptors.</returns>
    public IReadOnlyList<ChipChannelInfo> GetChipChannels()
    {
        lock (_sync)
        {
            int count = _channelMixer.ChannelCount;
            if (_disposed || _ctx == IntPtr.Zero || count <= 0) return [];

            bool hasState = StSoundNative.mcp_ym_get_state(_ctx, out StSoundNative.McpYmState state) != 0;
            ChipChannelInfo[] result = new ChipChannelInfo[count];

            for (int i = 0; i < count; i++)
            {
                _channelMixer.GetChannelVu(i, out float vuL, out float vuR);
                if (_info.IsYmChip != 0 && i < 3)
                {
                    char voiceLetter = (char)('A' + i);
                    float freq = hasState ? state.ToneFreqHz[i] : 0f;
                    string badge = hasState ? BuildYmVoiceBadge(state, i) : "YM2149";
                    result[i] = new ChipChannelInfo(
                        Index: i,
                        Name: $"YM Voice {voiceLetter}",
                        Group: "Yamaha YM2149",
                        HardwareBadge: badge,
                        Muted: _channelMixer.IsMuted(i),
                        Soloed: _channelMixer.IsSoloed(i),
                        VuLeft: vuL,
                        VuRight: vuR,
                        ActiveNoteText: freq > 15f ? FrequencyToNoteLabel(freq) : string.Empty,
                        FrequencyHz: freq);
                }
                else
                {
                    result[i] = new ChipChannelInfo(
                        Index: i,
                        Name: count == 1 ? "Atari Digi-Mix" : $"YM-T Voice {i + 1}",
                        Group: _songType,
                        HardwareBadge: "PCM",
                        Muted: _channelMixer.IsMuted(i),
                        Soloed: _channelMixer.IsSoloed(i),
                        VuLeft: vuL,
                        VuRight: vuR);
                }
            }
            return result;
        }
    }

    /// <summary>Sets the mute state of a single YM2149 voice.</summary>
    /// <param name="channelIndex">Zero-based channel index (0=A, 1=B, 2=C).</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public void SetChipChannelMute(int channelIndex, bool muted)
    {
        lock (_sync)
        {
            if (_channelMixer.SetMute(channelIndex, muted))
                SyncNativeMuteMaskLocked();
        }
    }

    /// <summary>Toggles solo isolation on a single YM2149 voice.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    public void ToggleChipChannelSolo(int channelIndex)
    {
        lock (_sync)
        {
            if (_channelMixer.ToggleSolo(channelIndex))
                SyncNativeMuteMaskLocked();
        }
    }

    /// <summary>Inverts mute states across all YM2149 voices.</summary>
    public void InvertChipChannelMute()
    {
        lock (_sync)
        {
            if (_channelMixer.InvertMutes())
                SyncNativeMuteMaskLocked();
        }
    }

    /// <summary>Unmutes all YM2149 voices and clears solo isolation.</summary>
    public void ResetChipChannelMutes()
    {
        lock (_sync)
        {
            _channelMixer.ResetMutes();
            SyncNativeMuteMaskLocked();
        }
    }

    /// <summary>Toggles mute state on a voice through <see cref="IAudioTrackStream"/>.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True when changed.</returns>
    public bool ToggleChannelMute(int channel)
    {
        lock (_sync)
        {
            if (!_channelMixer.ToggleMute(channel)) return false;
            SyncNativeMuteMaskLocked();
            return true;
        }
    }

    /// <summary>Toggles solo isolation through <see cref="IAudioTrackStream"/>.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True when changed.</returns>
    public bool SoloChannel(int channel)
    {
        lock (_sync)
        {
            if (!_channelMixer.ToggleSolo(channel)) return false;
            SyncNativeMuteMaskLocked();
            return true;
        }
    }

    /// <summary>Inverts all channel mutes through <see cref="IAudioTrackStream"/>.</summary>
    /// <returns>True when inverted.</returns>
    public bool InvertChannelMutes()
    {
        lock (_sync)
        {
            if (!_channelMixer.InvertMutes()) return false;
            SyncNativeMuteMaskLocked();
            return true;
        }
    }

    /// <summary>Applies a mute predicate across all channels.</summary>
    /// <param name="shouldMute">Predicate receiving channel index and total count.</param>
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

    /// <summary>Unmutes all channels through <see cref="IAudioTrackStream"/>.</summary>
    public void UnmuteAllChannels() => ResetChipChannelMutes();

    /// <summary>Copies isolated 48 kHz mono Corrscope samples for YM Voice A, B, or C without consuming the ring buffer.</summary>
    /// <param name="channelIndex">Zero-based voice index (0=A, 1=B, 2=C).</param>
    /// <param name="destination">Destination span receiving recent mono PCM samples.</param>
    /// <returns>Number of samples copied.</returns>
    public int CopyChannelScope(int channelIndex, Span<float> destination)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || _info.IsYmChip == 0 || destination.IsEmpty || channelIndex is < 0 or >= 3)
                return 0;

            int count = Math.Min(destination.Length, _scopeScratch.Length);
            uint copied = StSoundNative.mcp_ym_read_channel_scope(_ctx, (uint)channelIndex, _scopeScratch, (uint)count);
            if (copied == 0) return 0;

            _scopeScratch.AsSpan(0, (int)copied).CopyTo(destination);
            return (int)copied;
        }
    }

    void SyncNativeMuteMaskLocked()
    {
        if (_disposed || _ctx == IntPtr.Zero || _info.IsYmChip == 0) return;
        byte mask = (byte)(_channelMixer.GetHardwareMuteMask() & 0x07);
        StSoundNative.mcp_ym_set_mute_mask(_ctx, mask);
    }

    #endregion

    #region IChipHardwareOptions Implementation

    /// <summary>Returns Atari ST low-pass filter and Mono/ABC/ACB stereo routing controls.</summary>
    /// <returns>Ordered list of hardware options.</returns>
    public IReadOnlyList<HardwareOptionSpec> GetHardwareOptions()
    {
        lock (_sync)
        {
            return
            [
                new HardwareOptionSpec(
                    Id: "lowpass_filter",
                    Label: "Atari ST Output Low-Pass Filter",
                    Description: "Applies the 3-tap smoothing filter matching original Atari ST analog output coloration.",
                    Group: "Filter",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _lowpassEnabled ? "true" : "false"),
                new HardwareOptionSpec(
                    Id: "stereo_mode",
                    Label: "YM2149 Stereo Routing",
                    Description: "Selects authentic Atari ST mono mixing or classic ABC / ACB 3-channel chiptune stereo spread.",
                    Group: "Stereo",
                    Unit: "",
                    Kind: HardwareOptionKind.Choice,
                    Choices:
                    [
                        new("mono", "Authentic Mono (Atari ST)"),
                        new("abc", "ABC Stereo (A-L, B-C, C-R)"),
                        new("acb", "ACB Stereo (A-L, C-C, B-R)")
                    ],
                    CurrentValue: _stereoMode switch { 1 => "abc", 2 => "acb", _ => "mono" })
            ];
        }
    }

    /// <summary>Applies a hardware option update directly to the live YM2149 emulator.</summary>
    /// <param name="optionId">Hardware option identifier.</param>
    /// <param name="value">Invariant string value.</param>
    /// <returns>True when recognized and applied.</returns>
    public bool ApplyHardwareOption(string optionId, string value)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return false;
            switch (optionId)
            {
                case "lowpass_filter":
                    if (!bool.TryParse(value, out bool enabled)) return false;
                    StSoundNative.mcp_ym_set_lowpass(_ctx, enabled ? 1 : 0);
                    _lowpassEnabled = enabled;
                    return true;

                case "stereo_mode":
                {
                    int mode = value switch
                    {
                        "mono" => 0,
                        "abc" => 1,
                        "acb" => 2,
                        _ => -1
                    };
                    if (mode < 0) return false;
                    StSoundNative.mcp_ym_set_stereo_mode(_ctx, mode);
                    _stereoMode = mode;
                    return true;
                }

                default:
                    return false;
            }
        }
    }

    /// <summary>Returns one-click Atari ST mono and ABC/ACB stereo hardware presets.</summary>
    /// <returns>Ordered list of hardware presets.</returns>
    public IReadOnlyList<HardwarePresetSpec> GetHardwarePresets() =>
    [
        new(
            Id: "atari_st_mono",
            Label: "Atari ST Authentic Mono",
            Description: "Original Atari ST single-bus mono YM2149 output with analog smoothing filter enabled.",
            Values: new Dictionary<string, string> { ["lowpass_filter"] = "true", ["stereo_mode"] = "mono" }),
        new(
            Id: "abc_stereo",
            Label: "ABC Stereo",
            Description: "Classic chiptune stereo placing Voice A left, Voice B center, and Voice C right.",
            Values: new Dictionary<string, string> { ["lowpass_filter"] = "true", ["stereo_mode"] = "abc" }),
        new(
            Id: "acb_stereo",
            Label: "ACB Stereo",
            Description: "Alternative chiptune stereo placing Voice A left, Voice C center, and Voice B right.",
            Values: new Dictionary<string, string> { ["lowpass_filter"] = "true", ["stereo_mode"] = "acb" })
    ];

    #endregion

    #region IRichCultureMetadata Implementation

    /// <summary>Returns rich Atari ST YM2149 metadata including clock, VBL rate, DigiDrum count, and header comments.</summary>
    /// <returns>Immutable rich culture snapshot.</returns>
    public RichCultureSnapshot GetCultureMetadata()
    {
        lock (_sync)
        {
            string clockLabel = FormatClockLabel(_info.MasterClockHz);
            List<CultureField> fields =
            [
                new("Decoder Engine", "libstsound (YM2149Ex)", "Engine"),
                new("YM Format", _songType, "Format"),
                new("Driver", _songPlayer, "Format"),
                new("Chip Clock", clockLabel, "Hardware"),
                new("VBL Replay Rate", $"{_info.PlayerRateHz} Hz", "Hardware"),
                new("Total VBL Frames", _info.TotalFrames.ToString(CultureInfo.InvariantCulture), "Structure"),
                new("Loop Frame", _info.LoopFrame.ToString(CultureInfo.InvariantCulture), "Structure"),
                new("DigiDrum Samples", _info.DigidrumCount.ToString(CultureInfo.InvariantCulture), "Hardware")
            ];

            List<CultureSection> sections = [];
            string[] commentLines = string.IsNullOrWhiteSpace(_comment)
                ? []
                : _comment.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            if (commentLines.Length > 0)
            {
                sections.Add(new CultureSection(
                    Title: "YM Header Comment",
                    Kind: CultureSectionKind.Preformatted,
                    Content: _comment,
                    Lines: commentLines));
            }

            List<TrackSectionMarker> markers = [];
            if (_info.LoopStartMs > 0)
                markers.Add(new TrackSectionMarker(TimeSpan.FromMilliseconds(_info.LoopStartMs), $"Loop Start (Frame {_info.LoopFrame})"));

            const int pcmBytesPerSec = AppConstants.MasterSampleRate * AppConstants.MasterChannels * 2;
            var compression = new CompressionStats(_originalFileBytes, _originalFileBytes, Duration, pcmBytesPerSec);

            return new RichCultureSnapshot(
                FormatKey: "ym",
                Title: string.IsNullOrWhiteSpace(_title) ? Path.GetFileNameWithoutExtension(_filePath) : _title,
                Artist: _author,
                OriginalFileBytes: _originalFileBytes,
                DecodedPcmBytesPerSecond: pcmBytesPerSec,
                Compression: compression,
                SectionMarkers: markers,
                DemosceneNotes: commentLines,
                Fields: fields,
                Sections: sections);
        }
    }

    #endregion

    #region IMathWaveTelemetry Implementation

    /// <summary>Captures live 14-register YM2149 matrix, 16-shape hardware envelope generator, and Atari ST Special FX badges.</summary>
    /// <returns>Live telemetry snapshot or null if disposed.</returns>
    public MathWaveTelemetrySnapshot? GetMathWaveTelemetry()
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return null;
            if (StSoundNative.mcp_ym_get_state(_ctx, out StSoundNative.McpYmState state) == 0) return null;

            List<string> fxBadges = [];
            for (int v = 0; v < 3; v++)
            {
                char ch = (char)('A' + v);
                if (state.DrumActive[v] != 0)
                    fxBadges.Add($"DIGIDRUM {ch}");
                if (state.SidActive[v] != 0)
                {
                    string hz = state.SidFreqHz[v] > 0 ? $" {state.SidFreqHz[v]} Hz" : string.Empty;
                    fxBadges.Add($"SID-VOICE {ch}{hz}");
                }
            }
            if (state.SyncBuzzerOn != 0)
                fxBadges.Add($"SYNC-BUZZER ({GetEnvelopeShapeGlyph(state.SyncBuzzerShape)})");

            string shapeGlyph = GetEnvelopeShapeGlyph(state.EnvShape);
            var envBlock = new EnvelopeShapeVisualBlock(
                Title: "YM2149 Hardware Envelope & Atari FX",
                Group: "Yamaha YM2149",
                ShapeIndex: state.EnvShape,
                ShapeGlyph: shapeGlyph,
                EnvLevel: state.EnvLevel,
                EnvFreqHz: state.EnvFreqHz,
                ActiveSpecialFxBadges: fxBadges,
                Caption: Strings.ChipLabCaptionEnvelope);

            List<IReadOnlyList<string>> rows = BuildYmRegisterTableRows(state, _info.MasterClockHz);
            string fxSummary = fxBadges.Count > 0 ? $" | FX: {string.Join(", ", fxBadges)}" : string.Empty;
            string subtitle = $"Frame {state.CurrentFrame}/{_info.TotalFrames} | {_info.PlayerRateHz} Hz VBL | {FormatClockLabel(_info.MasterClockHz)}{fxSummary}";

            var table = new LiveTelemetryTable(
                Subtitle: subtitle,
                Columns: ["Reg", "Hex", "Hardware Function", "Decoded Value"],
                Rows: rows);

            string clockShort = (_info.MasterClockHz / 1_000_000.0).ToString("F2", CultureInfo.InvariantCulture) + " MHz";
            return new MathWaveTelemetrySnapshot($"Yamaha YM2149 · {clockShort} ({_songType})", table, [envBlock]);
        }
    }

    #endregion

    #region Private Helpers & Disposal

    internal static string GetEnvelopeShapeGlyph(int shape) => (shape & 0x0F) switch
    {
        0 or 1 or 2 or 3 or 9 => "\\___",
        4 or 5 or 6 or 7 or 15 => "/___",
        8 => "\\\\\\\\",
        10 => "\\/\\/",
        11 => "\\¯¯¯",
        12 => "////",
        13 => "/¯¯¯",
        14 => "/\\/\\",
        _ => "\\___"
    };

    static List<IReadOnlyList<string>> BuildYmRegisterTableRows(StSoundNative.McpYmState state, uint clockHz)
    {
        byte[] r = state.Regs;
        List<IReadOnlyList<string>> rows = new(14);
        double clk = clockHz > 0 ? clockHz : 2_000_000.0;

        for (int v = 0; v < 3; v++)
        {
            char ch = (char)('A' + v);
            int per = state.TonePeriod[v];
            float hz = state.ToneFreqHz[v];
            string note = hz > 15f ? $" ({FrequencyToNoteLabel(hz)})" : string.Empty;
            rows.Add([$"$0{v * 2}", $"${r[v * 2]:X2}", $"Tone {ch} Fine", $"Period {per} (0x{per:X3})"]);
            rows.Add([$"$0{v * 2 + 1}", $"${r[v * 2 + 1]:X2}", $"Tone {ch} Coarse", hz > 0f ? $"{hz:F1} Hz{note}" : (per <= 5 ? "DC High (Digi)" : "Muted")]);
        }

        int nPer = state.NoisePeriod;
        double nHz = nPer >= 3 ? clk / (16.0 * nPer) : 0.0;
        rows.Add(["$06", $"${r[6]:X2}", "Noise Period", nPer > 0 ? $"P={nPer} ({nHz:F0} Hz LFSR)" : "Off"]);

        string mixText =
            $"T:[{((r[7] & 1) == 0 ? "A" : "-")}{((r[7] & 2) == 0 ? "B" : "-")}{((r[7] & 4) == 0 ? "C" : "-")}] " +
            $"N:[{((r[7] & 8) == 0 ? "A" : "-")}{((r[7] & 16) == 0 ? "B" : "-")}{((r[7] & 32) == 0 ? "C" : "-")}]";
        rows.Add(["$07", $"${r[7]:X2}", "Mixer Enable (Active-LOW)", mixText]);

        for (int v = 0; v < 3; v++)
        {
            char ch = (char)('A' + v);
            byte raw = state.VolRaw[v];
            string val = (raw & 0x10) != 0 ? $"ENV (Level {state.EnvLevel:D2}/15)" : $"Fixed {raw & 0x0F:D2}/15";
            if (state.DrumActive[v] != 0) val += " + DIGIDRUM";
            if (state.SidActive[v] != 0) val += " + SID";
            rows.Add([$"$0{8 + v:X}", $"${r[8 + v]:X2}", $"Volume {ch}", val]);
        }

        rows.Add(["$0B", $"${r[11]:X2}", "Envelope Period Low", $"Period {state.EnvPeriod}"]);
        rows.Add(["$0C", $"${r[12]:X2}", "Envelope Period High", state.EnvFreqHz > 0f ? $"{state.EnvFreqHz:F1} Hz" : "Hold"]);
        rows.Add(["$0D", $"${r[13]:X2}", "Envelope Shape", $"{GetEnvelopeShapeGlyph(state.EnvShape)} (Shape {state.EnvShape})"]);
        return rows;
    }

    static string BuildYmVoiceBadge(StSoundNative.McpYmState state, int voice)
    {
        if (state.DrumActive[voice] != 0) return "DIGIDRUM";
        if (state.SidActive[voice] != 0) return "SID-FX";
        bool tone = (state.MixerReg & (1 << voice)) == 0;
        bool noise = (state.MixerReg & (8 << voice)) == 0;
        bool env = (state.VolRaw[voice] & 0x10) != 0;
        if (env) return state.SyncBuzzerOn != 0 ? "SYNC-BUZ" : "ENV";
        if (tone && noise) return "TONE+NOI";
        if (noise) return "NOISE";
        return tone ? "SQUARE" : "OFF";
    }

    static string FormatClockLabel(uint clockHz) => clockHz switch
    {
        2_000_000 => "2.00 MHz (Atari ST)",
        1_773_400 => "1.77 MHz (ZX Spectrum)",
        1_000_000 => "1.00 MHz (Amstrad CPC)",
        _ => $"{clockHz / 1_000_000.0:F2} MHz"
    };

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
                StSoundNative.mcp_ym_close(_ctx);
                _ctx = IntPtr.Zero;
            }
        }
    }

    /// <summary>Releases the native StSound decoder context.</summary>
    public void Dispose()
    {
        ReleaseNativeHandle();
        GC.SuppressFinalize(this);
    }

    #endregion
}
