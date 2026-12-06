using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>P/Invoke bindings for the native Sc68 / SNDH Motorola 68000 emulator bridge (libsc68.dll).</summary>
internal static class Sc68Native
{
    const string Dll = "libsc68";

    public const ushort HwFlagYm = 1 << 0;
    public const ushort HwFlagSte = 1 << 1;
    public const ushort HwFlagAmiga = 1 << 2;
    public const ushort HwFlagSteChoice = 1 << 3;
    public const ushort HwFlagTimers = 1 << 4;
    public const ushort HwFlagTimerA = 1 << 5;
    public const ushort HwFlagTimerB = 1 << 6;
    public const ushort HwFlagTimerC = 1 << 7;
    public const ushort HwFlagTimerD = 1 << 8;

    [StructLayout(LayoutKind.Sequential)]
    public struct McpSc68TrackInfo
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public byte[] DiskTitle;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public byte[] TrackTitle;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public byte[] Author;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public byte[] Composer;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)]
        public byte[] Replay;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)]
        public byte[] HwName;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] Year;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)]
        public byte[] Ripper;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)]
        public byte[] Converter;
        public int TrackNumber;
        public int TrackCount;
        public int DefaultTrack;
        public uint DurationMs;
        public uint Frames;
        public uint IrqRateHz;
        public uint LoadAddr;
        public uint InitD0;
        public ushort HwFlags;
        public byte IsSndh;
        public byte Pad0;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct McpSc68State
    {
        public uint SteDmaRateHz;
        public uint M68kPc;
        public uint CyclePerPass;
        public uint IrqRateHz;
        public uint PositionMs;
        public uint LoopCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public ushort[] PaulaPeriod;
        public ushort PaulaDmacon;
        public ushort PaulaAdkcon;
        public ushort M68kSr;
        public ushort HwFlags;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 14)]
        public byte[] YmRegs;
        public byte YmEnvLevel;
        public byte YmSqMask;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
        public byte[] PaulaVol;
        public byte SteActive;
        public byte SteMono;
        public sbyte SteLmcMixer;
        public byte IsEnded;
    }

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mcp_sc68_open_mem(byte[] data, uint size, uint sampleRate, uint defaultTimeMs);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_sc68_close(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_sc68_select_track(IntPtr ctx, int track1Based);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_sc68_get_track_count(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_sc68_get_track_info(IntPtr ctx, int track1Based, out McpSc68TrackInfo outInfo);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_sc68_probe_mem(byte[] data, uint size, int track1Based, out McpSc68TrackInfo outInfo);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint mcp_sc68_render_f32(IntPtr ctx, [Out] float[] stereoOut, uint frameCount);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_sc68_set_loop_mode(IntPtr ctx, int loopMode);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_sc68_set_ym_mute_mask(IntPtr ctx, byte muteMask);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_sc68_set_paula_mute_mask(IntPtr ctx, byte muteMask);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_sc68_set_ste_mute(IntPtr ctx, int muted);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_sc68_set_amiga_blend(IntPtr ctx, uint blend0To65536);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_sc68_seek_ms(IntPtr ctx, uint targetMs);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_sc68_get_state(IntPtr ctx, out McpSc68State outState);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr mcp_sc68_get_last_error();

    /// <summary>Decodes a null-terminated native byte array into a trimmed string.</summary>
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
/// Real-time native Atari ST/STE and Amiga Motorola 68000 machine-code audio decoder (.sc68, .sndh)
/// powered by libsc68.dll with all 84 embedded 68K replays, SNDH 3.x metadata, dynamic YM2149/Paula/STE
/// channel mixing, live Amiga stereo crossfeed, loop policies, and 68000 CPU + soundchip telemetry.
/// </summary>
public sealed class Sc68Stream :
    IAudioTrackStream,
    IChipChannelStream,
    IChipHardwareOptions,
    ILoopPolicyStream,
    IRichCultureMetadata,
    IMathWaveTelemetry
{
    const bool IsLogEnabled = true;
    const uint DefaultDurationMs = 180_000;

    enum ChannelKind
    {
        YmVoice = 0,
        SteDma = 1,
        PaulaVoice = 2
    }

    readonly record struct ChannelBinding(ChannelKind Kind, int SubIndex, string Name, string Group, string Badge);

    static readonly object GlobalSc68Lock = new();
    static Sc68Stream? _activeOwner;

    /// <summary>True while the single-instance native 68000 emulator holds an active playback context.</summary>
    internal static bool HasActiveNativeInstance
    {
        get
        {
            lock (GlobalSc68Lock)
            {
                return _activeOwner is { _disposed: false } owner && owner._ctx != IntPtr.Zero;
            }
        }
    }
    readonly ChipChannelScopeMixer _channelMixer = new(0, AppConstants.MasterSampleRate, enableScope: false);
    readonly LoopPolicyController _loopController = new(AppConstants.MasterSampleRate, naturallyLoops: true);
    readonly long _originalFileBytes;
    readonly string _filePath;

    IntPtr _ctx;
    bool _disposed;
    volatile bool _ended;
    Sc68Native.McpSc68TrackInfo _trackInfo;
    int _trackCount = 1;
    int _currentSubsong;
    int _amigaBlendPercent = 25; // 0 = Hard Paula, 25 = Soft Crossfeed (0x4000), 50 = Mono (0x8000)
    uint _lastNativeLoopCount;
    ChannelBinding[] _channels = [];
    SubsongInfo[] _subsongs = [];
    float[] _renderScratch = new float[4096 * 2];

    /// <summary>Output IEEE float stereo 48 kHz wave format.</summary>
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

    /// <summary>Display name of the Sc68 / SNDH Motorola 68000 decoder backend.</summary>
    public string DecoderName => _trackInfo.IsSndh != 0
        ? $"libsc68 (SNDH · {Sc68Native.DecodeNullTerminated(_trackInfo.HwName)})"
        : $"libsc68 (SC68 · {Sc68Native.DecodeNullTerminated(_trackInfo.HwName)})";

    /// <summary>Reported duration of the active subsong (or default duration if unbounded).</summary>
    public TimeSpan Duration => TimeSpan.FromMilliseconds(_trackInfo.DurationMs > 0 ? _trackInfo.DurationMs : DefaultDurationMs);

    /// <summary>True because intra-track 68000 fast-forward seeking is supported.</summary>
    public bool CanSeek => true;

    /// <summary>True once playback has finished under the active loop policy.</summary>
    public bool IsEnded => _ended;

    /// <summary>Summary metadata comment including replay engine and SNDH preservation tags.</summary>
    public string? EmbeddedComment
    {
        get
        {
            lock (GlobalSc68Lock)
            {
                string replay = Sc68Native.DecodeNullTerminated(_trackInfo.Replay);
                string hw = Sc68Native.DecodeNullTerminated(_trackInfo.HwName);
                string ripper = Sc68Native.DecodeNullTerminated(_trackInfo.Ripper);
                string summary = $"Replay: {replay} | Hardware: {hw}";
                return string.IsNullOrWhiteSpace(ripper) ? summary : $"{summary} | Ripper: {ripper}";
            }
        }
    }

    /// <summary>Total number of selectable subsongs inside the SC68/SNDH container.</summary>
    public int SubsongCount => Math.Max(1, _trackCount);

    /// <summary>Zero-based index of the currently active subsong.</summary>
    public int CurrentSubsong => _currentSubsong;

    /// <summary>Current playback timestamp within the active subsong.</summary>
    public TimeSpan Position
    {
        get
        {
            lock (GlobalSc68Lock)
            {
                if (_disposed || _ctx == IntPtr.Zero) return TimeSpan.Zero;
                return Sc68Native.mcp_sc68_get_state(_ctx, out Sc68Native.McpSc68State state) != 0
                    ? TimeSpan.FromMilliseconds(state.PositionMs)
                    : TimeSpan.Zero;
            }
        }
    }

    #region ILoopPolicyStream Properties

    /// <summary>True because 68000 Atari/Amiga replay routines loop natively across pass boundaries.</summary>
    public bool NaturallyLoops => _loopController.NaturallyLoops;

    /// <summary>Intro duration (not separately declared by SC68/SNDH).</summary>
    public TimeSpan? IntroDuration => null;

    /// <summary>Duration of one pass of the active subsong.</summary>
    public TimeSpan? LoopDuration => Duration;

    /// <summary>Format-embedded fade-out duration (not declared in SC68/SNDH).</summary>
    public TimeSpan? EmbeddedFadeDuration => null;

    /// <summary>Number of completed loop iterations elapsed.</summary>
    public int CompletedLoops => _loopController.CompletedLoops;

    /// <summary>True while executing the smart fade-out tail.</summary>
    public bool IsFadingOut => _loopController.IsFadingOut;

    /// <summary>Active loop termination policy mode.</summary>
    public LoopPolicyMode ActiveLoopPolicy => _loopController.ActiveLoopPolicy;

    /// <summary>True once playback has finished under the active loop policy.</summary>
    public bool HasReachedPolicyEnd => _ended;

    /// <summary>Localized human-readable loop status badge.</summary>
    public string LoopStatusBadge => _loopController.LoopStatusBadge;

    #endregion

    #region IChipChannelStream & IChipHardwareOptions Properties

    /// <summary>Count of currently audible hardware sound channels.</summary>
    public int ActiveVoiceCount
    {
        get
        {
            lock (GlobalSc68Lock)
            {
                return _channelMixer.AudibleChannelCount;
            }
        }
    }

    /// <summary>Sc68 uses global chip mix buffers without isolated per-channel PCM taps.</summary>
    public bool SupportsPerChannelScope => false;

    /// <summary>Nominal sample rate in hertz.</summary>
    public int ScopeSampleRate => AppConstants.MasterSampleRate;

    /// <summary>Stable hardware option persistence scope key for Sc68.</summary>
    public string HardwareScopeKey => "sc68";

    #endregion

    /// <summary>Opens an .sc68 or .sndh file into RAM and starts the Motorola 68000 hardware emulator.</summary>
    /// <param name="filePath">Path to the .sc68 or .sndh file.</param>
    public Sc68Stream(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            throw new FileNotFoundException("SC68 / SNDH file not found.", filePath);

        _filePath = filePath;
        byte[] data = AudioDecoderFactory.ReadTrackBytesResilient(filePath);
        _originalFileBytes = data.Length;

        lock (GlobalSc68Lock)
        {
            if (_activeOwner is { _disposed: false } previousOwner && !ReferenceEquals(previousOwner, this))
            {
                Log($"Evicting prior single-instance libsc68 stream '{Path.GetFileName(previousOwner._filePath)}' before opening '{Path.GetFileName(filePath)}'.", isRun: IsLogEnabled);
                previousOwner.EvictNativeHandleLocked();
            }

            _ctx = Sc68Native.mcp_sc68_open_mem(data, (uint)data.Length, (uint)AppConstants.MasterSampleRate, DefaultDurationMs);
            if (_ctx == IntPtr.Zero)
            {
                string err = Marshal.PtrToStringAnsi(Sc68Native.mcp_sc68_get_last_error()) ?? "unknown error";
                throw new InvalidDataException($"libsc68 failed to load '{Path.GetFileName(filePath)}': {err}");
            }

            _activeOwner = this;

            try
            {
                _trackCount = Math.Max(1, Sc68Native.mcp_sc68_get_track_count(_ctx));
                BuildSubsongDirectoryLocked();

                if (Sc68Native.mcp_sc68_get_track_info(_ctx, 0, out _trackInfo) == 0)
                    throw new InvalidDataException($"libsc68 failed to read default track info for '{Path.GetFileName(filePath)}'.");

                _currentSubsong = Math.Clamp(_trackInfo.TrackNumber - 1, 0, _trackCount - 1);
                RebuildChannelBindingsLocked();

                // Default opened stream to finite PlayOnce mode
                _loopController.ConfigureTrack(naturallyLoops: true);
                _loopController.ApplyPolicy(new LoopPolicyConfig(LoopPolicyMode.PlayOnce));
                Sc68Native.mcp_sc68_set_loop_mode(_ctx, 0);
                ApplyAmigaBlendLocked(_amigaBlendPercent);

                string title = ResolveTrackTitle(_trackInfo);
                Log($"Opened {DecoderName}: '{title}', subsongs={_trackCount}, replay={Sc68Native.DecodeNullTerminated(_trackInfo.Replay)}, irq={_trackInfo.IrqRateHz}Hz", isRun: IsLogEnabled);
            }
            catch (Exception ex)
            {
                Log($"Sc68Stream initialization failed for '{filePath}': {ex.Message}", isRun: IsLogEnabled);
                ReleaseNativeHandle();
                throw;
            }
        }
    }

    /// <summary>Finalizer ensuring the single-instance 68000 emulator is released if Dispose was not called.</summary>
    ~Sc68Stream() => ReleaseNativeHandle();

    /// <summary>Renders 48 kHz interleaved stereo IEEE float PCM samples from the 68000 emulator.</summary>
    /// <param name="buffer">Destination float buffer.</param>
    /// <param name="offset">Starting index in <paramref name="buffer"/>.</param>
    /// <param name="count">Number of interleaved float samples requested.</param>
    /// <returns>Number of float samples written, or 0 at end-of-stream.</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        lock (GlobalSc68Lock)
        {
            if (_disposed || _ctx == IntPtr.Zero || _ended) return 0;
            int framesRequested = count / 2;
            if (framesRequested <= 0) return 0;

            if (_renderScratch.Length < framesRequested * 2)
                _renderScratch = new float[framesRequested * 2];

            uint framesRendered = Sc68Native.mcp_sc68_render_f32(_ctx, _renderScratch, (uint)framesRequested);
            if (framesRendered == 0)
            {
                _ended = true;
                _loopController.MarkEnded();
                return 0;
            }

            if (Sc68Native.mcp_sc68_get_state(_ctx, out Sc68Native.McpSc68State state) != 0)
            {
                while (_lastNativeLoopCount < state.LoopCount)
                {
                    _lastNativeLoopCount++;
                    _loopController.NotifyLoopCompleted();
                }

                UpdateChannelVuFromStateLocked(state);

                if (state.IsEnded != 0 && !_loopController.ShouldLoop)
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

    /// <summary>Seeks within the active SC68/SNDH subsong by re-initializing and fast-forwarding the 68000 CPU.</summary>
    /// <param name="position">Target playback timestamp.</param>
    public void Seek(TimeSpan position)
    {
        lock (GlobalSc68Lock)
        {
            if (_disposed || _ctx == IntPtr.Zero) return;
            uint targetMs = (uint)Math.Clamp(position.TotalMilliseconds, 0.0, uint.MaxValue);
            if (Sc68Native.mcp_sc68_seek_ms(_ctx, targetMs) != 0)
            {
                _ended = false;
                _lastNativeLoopCount = 0;
                _loopController.ResetOnSeek(TimeSpan.FromMilliseconds(targetMs));
                _channelMixer.ClearScopes();
            }
        }
    }

    /// <summary>Switches playback to another subsong inside the SC68/SNDH disk.</summary>
    /// <param name="index">Zero-based subsong index.</param>
    /// <returns>True if the subsong switch succeeded.</returns>
    public bool SelectSubsong(int index)
    {
        lock (GlobalSc68Lock)
        {
            if (_disposed || _ctx == IntPtr.Zero || index < 0 || index >= _trackCount) return false;
            int track1Based = index + 1;
            if (Sc68Native.mcp_sc68_select_track(_ctx, track1Based) == 0) return false;
            if (Sc68Native.mcp_sc68_get_track_info(_ctx, track1Based, out _trackInfo) == 0) return false;

            _currentSubsong = index;
            _ended = false;
            _lastNativeLoopCount = 0;
            RebuildChannelBindingsLocked();
            _loopController.ResetOnSeek(TimeSpan.Zero);
            Sc68Native.mcp_sc68_set_loop_mode(_ctx, _loopController.ShouldLoop ? 1 : 0);
            ApplyAmigaBlendLocked(_amigaBlendPercent);
            return true;
        }
    }

    #region ILoopPolicyStream Methods

    /// <summary>Applies a loop policy configuration to the live 68000 replayer.</summary>
    /// <param name="config">Loop policy parameters.</param>
    public void ApplyLoopPolicy(LoopPolicyConfig config)
    {
        lock (GlobalSc68Lock)
        {
            if (_disposed || _ctx == IntPtr.Zero) return;
            _loopController.ApplyPolicy(config);
            _ended = false;
            Sc68Native.mcp_sc68_set_loop_mode(_ctx, _loopController.ShouldLoop ? 1 : 0);
        }
    }

    #endregion

    #region IChipChannelStream & IAudioTrackStream Mute Controls

    /// <summary>Returns live snapshots for the active YM2149, STE MicroWire, and/or Amiga Paula channels.</summary>
    /// <returns>Ordered list of channel descriptors.</returns>
    public IReadOnlyList<ChipChannelInfo> GetChipChannels()
    {
        lock (GlobalSc68Lock)
        {
            int count = _channels.Length;
            if (_disposed || _ctx == IntPtr.Zero || count == 0) return [];

            bool hasState = Sc68Native.mcp_sc68_get_state(_ctx, out Sc68Native.McpSc68State state) != 0;
            ChipChannelInfo[] result = new ChipChannelInfo[count];

            for (int i = 0; i < count; i++)
            {
                ChannelBinding b = _channels[i];
                _channelMixer.GetChannelVu(i, out float vuL, out float vuR);
                float freq = hasState ? ComputeBindingFrequencyHz(b, state) : 0f;

                result[i] = new ChipChannelInfo(
                    Index: i,
                    Name: b.Name,
                    Group: b.Group,
                    HardwareBadge: b.Badge,
                    Muted: _channelMixer.IsMuted(i),
                    Soloed: _channelMixer.IsSoloed(i),
                    VuLeft: vuL,
                    VuRight: vuR,
                    ActiveNoteText: freq > 15f ? FrequencyToNoteLabel(freq) : string.Empty,
                    FrequencyHz: freq);
            }
            return result;
        }
    }

    /// <summary>Sets the mute state of a single hardware channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public void SetChipChannelMute(int channelIndex, bool muted)
    {
        lock (GlobalSc68Lock)
        {
            if (_channelMixer.SetMute(channelIndex, muted))
                SyncNativeMutesLocked();
        }
    }

    /// <summary>Toggles solo isolation on a single hardware channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    public void ToggleChipChannelSolo(int channelIndex)
    {
        lock (GlobalSc68Lock)
        {
            if (_channelMixer.ToggleSolo(channelIndex))
                SyncNativeMutesLocked();
        }
    }

    /// <summary>Inverts mute states across all active hardware channels.</summary>
    public void InvertChipChannelMute()
    {
        lock (GlobalSc68Lock)
        {
            if (_channelMixer.InvertMutes())
                SyncNativeMutesLocked();
        }
    }

    /// <summary>Unmutes all active hardware channels and clears solo isolation.</summary>
    public void ResetChipChannelMutes()
    {
        lock (GlobalSc68Lock)
        {
            _channelMixer.ResetMutes();
            SyncNativeMutesLocked();
        }
    }

    /// <summary>Toggles channel mute through <see cref="IAudioTrackStream"/>.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True when changed.</returns>
    public bool ToggleChannelMute(int channel)
    {
        lock (GlobalSc68Lock)
        {
            if (!_channelMixer.ToggleMute(channel)) return false;
            SyncNativeMutesLocked();
            return true;
        }
    }

    /// <summary>Toggles channel solo through <see cref="IAudioTrackStream"/>.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True when changed.</returns>
    public bool SoloChannel(int channel)
    {
        lock (GlobalSc68Lock)
        {
            if (!_channelMixer.ToggleSolo(channel)) return false;
            SyncNativeMutesLocked();
            return true;
        }
    }

    /// <summary>Inverts all channel mutes through <see cref="IAudioTrackStream"/>.</summary>
    /// <returns>True when inverted.</returns>
    public bool InvertChannelMutes()
    {
        lock (GlobalSc68Lock)
        {
            if (!_channelMixer.InvertMutes()) return false;
            SyncNativeMutesLocked();
            return true;
        }
    }

    /// <summary>Applies a mute predicate across all active hardware channels.</summary>
    /// <param name="shouldMute">Predicate receiving channel index and total count.</param>
    /// <returns>True when applied.</returns>
    public bool SetChannelMuteMask(Func<int, int, bool> shouldMute)
    {
        lock (GlobalSc68Lock)
        {
            if (!_channelMixer.SetMuteMask(shouldMute)) return false;
            SyncNativeMutesLocked();
            return true;
        }
    }

    /// <summary>Unmutes all active hardware channels through <see cref="IAudioTrackStream"/>.</summary>
    public void UnmuteAllChannels() => ResetChipChannelMutes();

    /// <summary>Returns 0 because Sc68 does not expose isolated per-channel PCM taps.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="destination">Unused destination span.</param>
    /// <returns>Always 0.</returns>
    public int CopyChannelScope(int channelIndex, Span<float> destination) => 0;

    void SyncNativeMutesLocked()
    {
        if (_disposed || _ctx == IntPtr.Zero) return;
        byte ymMask = 0;
        byte paulaMask = 0;
        int steMuted = 0;

        for (int i = 0; i < _channels.Length; i++)
        {
            if (_channelMixer.IsAudible(i)) continue;
            ChannelBinding b = _channels[i];
            switch (b.Kind)
            {
                case ChannelKind.YmVoice:
                    ymMask |= (byte)(1 << b.SubIndex);
                    break;
                case ChannelKind.PaulaVoice:
                    paulaMask |= (byte)(1 << b.SubIndex);
                    break;
                case ChannelKind.SteDma:
                    steMuted = 1;
                    break;
            }
        }

        Sc68Native.mcp_sc68_set_ym_mute_mask(_ctx, ymMask);
        Sc68Native.mcp_sc68_set_paula_mute_mask(_ctx, paulaMask);
        Sc68Native.mcp_sc68_set_ste_mute(_ctx, steMuted);
    }

    #endregion

    #region IChipHardwareOptions Implementation

    /// <summary>Returns live Amiga Paula crossfeed controls when Paula hardware is active on the current track.</summary>
    /// <returns>Ordered list of hardware options.</returns>
    public IReadOnlyList<HardwareOptionSpec> GetHardwareOptions()
    {
        lock (GlobalSc68Lock)
        {
            if ((_trackInfo.HwFlags & Sc68Native.HwFlagAmiga) == 0)
                return [];

            return
            [
                new HardwareOptionSpec(
                    Id: "amiga_blend",
                    Label: "Amiga Paula Stereo Crossfeed",
                    Description: "Blends hard Amiga L-R-R-L Paula channels from 0% (authentic hard pan) through 25% (soft crossfeed) to 50% (mono).",
                    Group: "Stereo",
                    Unit: "%",
                    Kind: HardwareOptionKind.Range,
                    Min: 0.0,
                    Max: 50.0,
                    Step: 5.0,
                    CurrentValue: _amigaBlendPercent.ToString(CultureInfo.InvariantCulture))
            ];
        }
    }

    /// <summary>Applies a hardware option update directly to the live Sc68 emulator.</summary>
    /// <param name="optionId">Hardware option identifier.</param>
    /// <param name="value">Invariant string value.</param>
    /// <returns>True if applied successfully.</returns>
    public bool ApplyHardwareOption(string optionId, string value)
    {
        lock (GlobalSc68Lock)
        {
            if (_disposed || _ctx == IntPtr.Zero) return false;
            if (optionId != "amiga_blend") return false;
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
                return false;

            int clamped = Math.Clamp((int)Math.Round(pct), 0, 50);
            ApplyAmigaBlendLocked(clamped);
            _amigaBlendPercent = clamped;
            return true;
        }
    }

    /// <summary>Returns one-click Amiga Paula crossfeed presets when Amiga hardware is active.</summary>
    /// <returns>Ordered list of hardware presets.</returns>
    public IReadOnlyList<HardwarePresetSpec> GetHardwarePresets()
    {
        lock (GlobalSc68Lock)
        {
            if ((_trackInfo.HwFlags & Sc68Native.HwFlagAmiga) == 0)
                return [];

            return
            [
                new(
                    Id: "amiga_hard_paula",
                    Label: "Amiga Paula 100% Hard",
                    Description: "Authentic Amiga 500 hard L-R-R-L stereo panning (0% crossfeed).",
                    Values: new Dictionary<string, string> { ["amiga_blend"] = "0" }),
                new(
                    Id: "amiga_crossfeed",
                    Label: "Amiga Crossfeed 25%",
                    Description: "Gentle headphone crossfeed matching libsc68 0x4000 blend.",
                    Values: new Dictionary<string, string> { ["amiga_blend"] = "25" }),
                new(
                    Id: "amiga_mono",
                    Label: "Mono Blend",
                    Description: "Full 50% L/R merge (0x8000) producing centered mono output.",
                    Values: new Dictionary<string, string> { ["amiga_blend"] = "50" })
            ];
        }
    }

    void ApplyAmigaBlendLocked(int blendPercent)
    {
        if (_disposed || _ctx == IntPtr.Zero) return;
        // 0% -> 0x0000 (hard Paula), 25% -> 0x4000 (soft), 50% -> 0x8000 (mono)
        uint nativeBlend = (uint)Math.Clamp((int)Math.Round((blendPercent / 50.0) * 32768.0), 0, 65536);
        Sc68Native.mcp_sc68_set_amiga_blend(_ctx, nativeBlend);
    }

    #endregion

    #region IRichCultureMetadata Implementation

    /// <summary>Returns rich SC68 / SNDH cultural and 68000 hardware metadata including SNDH 3.x tags and subsong directory.</summary>
    /// <returns>Immutable rich culture snapshot.</returns>
    public RichCultureSnapshot GetCultureMetadata()
    {
        lock (GlobalSc68Lock)
        {
            string diskTitle = Sc68Native.DecodeNullTerminated(_trackInfo.DiskTitle);
            string trackTitle = ResolveTrackTitle(_trackInfo);
            string author = Sc68Native.DecodeNullTerminated(_trackInfo.Author);
            string composer = Sc68Native.DecodeNullTerminated(_trackInfo.Composer);
            string replay = Sc68Native.DecodeNullTerminated(_trackInfo.Replay);
            string hwName = Sc68Native.DecodeNullTerminated(_trackInfo.HwName);
            string year = Sc68Native.DecodeNullTerminated(_trackInfo.Year);
            string ripper = Sc68Native.DecodeNullTerminated(_trackInfo.Ripper);
            string converter = Sc68Native.DecodeNullTerminated(_trackInfo.Converter);

            string artist = !string.IsNullOrWhiteSpace(author) ? author : composer;
            string timerDesc = FormatMfpTimers(_trackInfo.HwFlags);

            List<CultureField> fields =
            [
                new("Decoder Engine", "libsc68 (68000 CPU + 84 Replays)", "Engine"),
                new("Container", _trackInfo.IsSndh != 0 ? "Atari ST SNDH (68000 Executable)" : "SC68 Disk Archive", "Format"),
                new("Replay Engine", replay, "Engine", Monospace: true),
                new("Target Chipset", hwName, "Hardware"),
                new("IRQ Replay Rate", $"{_trackInfo.IrqRateHz} Hz", "Hardware"),
                new("68000 Load Address", $"${_trackInfo.LoadAddr:X6}", "Hardware", Monospace: true),
                new("68000 Init D0", $"${_trackInfo.InitD0:X2}", "Hardware", Monospace: true),
                new("Subsongs", SubsongCount.ToString(CultureInfo.InvariantCulture), "Structure")
            ];

            if (!string.IsNullOrWhiteSpace(diskTitle) && !string.Equals(diskTitle, trackTitle, StringComparison.Ordinal))
                fields.Add(new CultureField("Album / Disk", diskTitle, "Release"));
            if (!string.IsNullOrWhiteSpace(composer) && !string.Equals(composer, author, StringComparison.Ordinal))
                fields.Add(new CultureField("Composer", composer, "Release"));
            if (!string.IsNullOrWhiteSpace(year))
                fields.Add(new CultureField("Year", year, "Release"));
            if (!string.IsNullOrWhiteSpace(ripper))
                fields.Add(new CultureField("SNDH Ripper", ripper, "Preservation"));
            if (!string.IsNullOrWhiteSpace(converter))
                fields.Add(new CultureField("SNDH Converter", converter, "Preservation"));
            if (!string.IsNullOrEmpty(timerDesc))
                fields.Add(new CultureField("MFP-68901 Timers", timerDesc, "Hardware", Monospace: true));

            const int pcmBytesPerSec = AppConstants.MasterSampleRate * AppConstants.MasterChannels * 2;
            var compression = new CompressionStats(_originalFileBytes, _originalFileBytes, Duration, pcmBytesPerSec);

            return new RichCultureSnapshot(
                FormatKey: _trackInfo.IsSndh != 0 ? "sndh" : "sc68",
                Title: string.IsNullOrWhiteSpace(trackTitle) ? Path.GetFileNameWithoutExtension(_filePath) : trackTitle,
                Artist: artist,
                OriginalFileBytes: _originalFileBytes,
                DecodedPcmBytesPerSecond: pcmBytesPerSec,
                Compression: compression,
                Subsongs: _subsongs,
                Fields: fields);
        }
    }

    #endregion

    #region IMathWaveTelemetry Implementation

    /// <summary>Captures live Motorola 68000 CPU PC/cycles and active YM2149, Amiga Paula, or Atari STE MicroWire registers.</summary>
    /// <returns>Live telemetry snapshot or null if disposed.</returns>
    public MathWaveTelemetrySnapshot? GetMathWaveTelemetry()
    {
        lock (GlobalSc68Lock)
        {
            if (_disposed || _ctx == IntPtr.Zero) return null;
            if (Sc68Native.mcp_sc68_get_state(_ctx, out Sc68Native.McpSc68State state) == 0) return null;

            bool hasYm = (state.HwFlags & Sc68Native.HwFlagYm) != 0;
            bool hasSte = (state.HwFlags & Sc68Native.HwFlagSte) != 0;
            bool hasAmiga = (state.HwFlags & Sc68Native.HwFlagAmiga) != 0;

            List<TelemetryVisualBlock> blocks = [];
            List<IReadOnlyList<string>> rows = [];

            // Always show live Motorola 68000 CPU execution context at top
            rows.Add(["68000 PC", $"${state.M68kPc:X6}", "Motorola 68000 Program Counter", $"SR=${state.M68kSr:X4} · {state.CyclePerPass} cyc/frame @ {state.IrqRateHz} Hz"]);

            if (hasYm)
            {
                int envShape = state.YmRegs[13] & 0x0F;
                int envPer = (state.YmRegs[12] << 8) | state.YmRegs[11];
                float envHz = envPer >= 3 ? (float)(2_000_000.0 / (256.0 * envPer)) : 0f;
                string glyph = StSoundStream.GetEnvelopeShapeGlyph(envShape);

                blocks.Add(new EnvelopeShapeVisualBlock(
                    Title: "YM2149 Hardware Envelope (68000 Driven)",
                    Group: "Yamaha YM2149",
                    ShapeIndex: envShape,
                    ShapeGlyph: glyph,
                    EnvLevel: state.YmEnvLevel,
                    EnvFreqHz: envHz,
                    Caption: Strings.ChipLabCaptionEnvelope));

                for (int v = 0; v < 3; v++)
                {
                    char ch = (char)('A' + v);
                    int per = ((state.YmRegs[v * 2 + 1] & 0x0F) << 8) | state.YmRegs[v * 2];
                    bool toneOn = (state.YmRegs[7] & (1 << v)) == 0;
                    bool noiseOn = (state.YmRegs[7] & (8 << v)) == 0;
                    float hz = toneOn && per > 5 ? (float)(2_000_000.0 / (16.0 * per)) : 0f;
                    byte vol = state.YmRegs[8 + v];
                    string volStr = (vol & 0x10) != 0 ? $"ENV ({state.YmEnvLevel:D2})" : $"{vol & 0x0F:D2}/15";
                    rows.Add([$"YM {ch}", $"${per:X3}/${vol:X2}", $"Tone/Vol {ch}", $"{(hz > 0f ? $"{hz:F1} Hz" : "Off")} | Vol {volStr} | {(toneOn ? "T" : "-")}{(noiseOn ? "N" : "-")}"]);
                }
                rows.Add(["YM $06/$07", $"${state.YmRegs[6]:X2}/${state.YmRegs[7]:X2}", "Noise / Mixer", $"Noise P={state.YmRegs[6] & 0x1F} | SQ=0x{state.YmSqMask:X1}"]);
                rows.Add(["YM $0B..$0D", $"${envPer:X4}/${envShape:X1}", "Hardware Envelope", $"{glyph} @ {envHz:F1} Hz (Lvl {state.YmEnvLevel:D2}/15)"]);
            }

            if (hasAmiga)
            {
                for (int i = 0; i < 4; i++)
                {
                    ushort per = state.PaulaPeriod[i];
                    bool dmaOn = ((state.PaulaDmacon >> 9) & (state.PaulaDmacon >> i) & 1) != 0;
                    float hz = per > 0 ? (float)(3_546_895.0 / per) : 0f;
                    string side = i is 0 or 3 ? "L" : "R";
                    rows.Add([$"Paula Ch{i + 1}", $"${per:X4}", $"Amiga DMA ({side})", $"{(dmaOn ? "DMA ON" : "IDLE")} | Vol {state.PaulaVol[i]:D2}/64 | {hz:F0} Hz"]);
                }
                rows.Add(["ADKCON", $"${state.PaulaAdkcon:X4}", "Paula AM/FM Modulation", $"DMACON=${state.PaulaDmacon:X4} | Blend {_amigaBlendPercent}%"]);
            }

            if (hasSte)
            {
                string steState = (state.SteActive & 1) != 0 ? ((state.SteActive & 2) != 0 ? "DMA LOOP" : "DMA ON") : "IDLE";
                string mixMode = state.SteLmcMixer switch
                {
                    0 => "-12 dB Mix",
                    1 => "YM2149 + STE",
                    2 => "STE Only",
                    _ => $"LMC {state.SteLmcMixer}"
                };
                rows.Add(["STE DMA", $"${state.SteActive:X2}", "Atari STE MicroWire", $"{steState} | {state.SteDmaRateHz} Hz {(state.SteMono != 0 ? "Mono" : "Stereo")} | {mixMode}"]);
            }

            string replay = Sc68Native.DecodeNullTerminated(_trackInfo.Replay);
            string subtitle = $"68000 PC=${state.M68kPc:X6} | {state.CyclePerPass} cyc/frame @ {state.IrqRateHz} Hz | Replay: {replay} | Track {_currentSubsong + 1}/{_trackCount}";
            var table = new LiveTelemetryTable(
                Subtitle: subtitle,
                Columns: ["Unit", "Hex", "Hardware Register", "Decoded Live State"],
                Rows: rows);

            string hwShort = Sc68Native.DecodeNullTerminated(_trackInfo.HwName);
            return new MathWaveTelemetrySnapshot($"Motorola 68000 · {hwShort}", table, blocks);
        }
    }

    #endregion

    #region Private Helpers & Disposal

    void BuildSubsongDirectoryLocked()
    {
        _subsongs = new SubsongInfo[_trackCount];
        for (int i = 0; i < _trackCount; i++)
        {
            if (Sc68Native.mcp_sc68_get_track_info(_ctx, i + 1, out Sc68Native.McpSc68TrackInfo info) != 0)
            {
                string title = ResolveTrackTitle(info);
                if (string.IsNullOrWhiteSpace(title)) title = $"Subsong {i + 1}";
                TimeSpan dur = info.DurationMs > 0 ? TimeSpan.FromMilliseconds(info.DurationMs) : TimeSpan.Zero;
                _subsongs[i] = new SubsongInfo(i, title, dur);
            }
            else
            {
                _subsongs[i] = new SubsongInfo(i, $"Subsong {i + 1}", TimeSpan.Zero);
            }
        }
    }

    void RebuildChannelBindingsLocked()
    {
        List<ChannelBinding> list = [];
        ushort hw = _trackInfo.HwFlags;

        if ((hw & Sc68Native.HwFlagYm) != 0)
        {
            list.Add(new(ChannelKind.YmVoice, 0, "YM-2149 Voice A", "Yamaha YM2149", "YM2149"));
            list.Add(new(ChannelKind.YmVoice, 1, "YM-2149 Voice B", "Yamaha YM2149", "YM2149"));
            list.Add(new(ChannelKind.YmVoice, 2, "YM-2149 Voice C", "Yamaha YM2149", "YM2149"));
        }
        if ((hw & Sc68Native.HwFlagSte) != 0)
        {
            list.Add(new(ChannelKind.SteDma, 0, "STE MicroWire DMA", "Atari STE", "STE DMA"));
        }
        if ((hw & Sc68Native.HwFlagAmiga) != 0)
        {
            list.Add(new(ChannelKind.PaulaVoice, 0, "Paula Ch 1 (L)", "Amiga Paula", "Paula"));
            list.Add(new(ChannelKind.PaulaVoice, 1, "Paula Ch 2 (R)", "Amiga Paula", "Paula"));
            list.Add(new(ChannelKind.PaulaVoice, 2, "Paula Ch 3 (R)", "Amiga Paula", "Paula"));
            list.Add(new(ChannelKind.PaulaVoice, 3, "Paula Ch 4 (L)", "Amiga Paula", "Paula"));
        }
        if (list.Count == 0)
        {
            list.Add(new(ChannelKind.YmVoice, 0, "YM-2149 Voice A", "Yamaha YM2149", "YM2149"));
            list.Add(new(ChannelKind.YmVoice, 1, "YM-2149 Voice B", "Yamaha YM2149", "YM2149"));
            list.Add(new(ChannelKind.YmVoice, 2, "YM-2149 Voice C", "Yamaha YM2149", "YM2149"));
        }

        _channels = [.. list];
        _channelMixer.Resize(_channels.Length, scopeChannelCount: 0, preserveMutes: false);
        SyncNativeMutesLocked();
    }

    void UpdateChannelVuFromStateLocked(Sc68Native.McpSc68State state)
    {
        for (int i = 0; i < _channels.Length; i++)
        {
            ChannelBinding b = _channels[i];
            float level = 0f;
            switch (b.Kind)
            {
                case ChannelKind.YmVoice:
                {
                    int v = b.SubIndex;
                    bool active = ((state.YmRegs[7] & (1 << v)) == 0) || ((state.YmRegs[7] & (8 << v)) == 0);
                    if (active)
                    {
                        byte vr = state.YmRegs[8 + v];
                        int lvl = (vr & 0x10) != 0 ? state.YmEnvLevel : (vr & 0x0F);
                        level = lvl / 15f;
                    }
                    break;
                }
                case ChannelKind.PaulaVoice:
                {
                    int v = b.SubIndex;
                    bool dmaOn = ((state.PaulaDmacon >> 9) & (state.PaulaDmacon >> v) & 1) != 0;
                    level = dmaOn ? Math.Clamp(state.PaulaVol[v] / 64f, 0f, 1f) : 0f;
                    break;
                }
                case ChannelKind.SteDma:
                    level = (state.SteActive & 1) != 0 ? 0.75f : 0f;
                    break;
            }
            _channelMixer.UpdateChannelVu(i, level, level);
        }
    }

    static float ComputeBindingFrequencyHz(ChannelBinding binding, Sc68Native.McpSc68State state)
    {
        switch (binding.Kind)
        {
            case ChannelKind.YmVoice:
            {
                int v = binding.SubIndex;
                bool toneOn = (state.YmRegs[7] & (1 << v)) == 0;
                int per = ((state.YmRegs[v * 2 + 1] & 0x0F) << 8) | state.YmRegs[v * 2];
                return toneOn && per > 5 ? (float)(2_000_000.0 / (16.0 * per)) : 0f;
            }
            case ChannelKind.PaulaVoice:
            {
                int v = binding.SubIndex;
                bool dmaOn = ((state.PaulaDmacon >> 9) & (state.PaulaDmacon >> v) & 1) != 0;
                ushort per = state.PaulaPeriod[v];
                return dmaOn && per > 0 ? (float)(3_546_895.0 / per) : 0f;
            }
            case ChannelKind.SteDma:
                return (state.SteActive & 1) != 0 ? state.SteDmaRateHz : 0f;
            default:
                return 0f;
        }
    }

    static string ResolveTrackTitle(Sc68Native.McpSc68TrackInfo info)
    {
        string track = Sc68Native.DecodeNullTerminated(info.TrackTitle);
        return !string.IsNullOrWhiteSpace(track) ? track : Sc68Native.DecodeNullTerminated(info.DiskTitle);
    }

    static string FormatMfpTimers(ushort hwFlags)
    {
        if ((hwFlags & Sc68Native.HwFlagTimers) == 0) return string.Empty;
        List<string> active = [];
        if ((hwFlags & Sc68Native.HwFlagTimerA) != 0) active.Add("Timer-A");
        if ((hwFlags & Sc68Native.HwFlagTimerB) != 0) active.Add("Timer-B");
        if ((hwFlags & Sc68Native.HwFlagTimerC) != 0) active.Add("Timer-C");
        if ((hwFlags & Sc68Native.HwFlagTimerD) != 0) active.Add("Timer-D");
        return active.Count > 0 ? string.Join(", ", active) : "None";
    }

    static readonly string[] NoteNames = ["C-", "C#", "D-", "D#", "E-", "F-", "F#", "G-", "G#", "A-", "A#", "B-"];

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

    void EvictNativeHandleLocked()
    {
        _ended = true;
        _disposed = true;
        if (_ctx != IntPtr.Zero)
        {
            Sc68Native.mcp_sc68_close(_ctx);
            _ctx = IntPtr.Zero;
        }
        if (ReferenceEquals(_activeOwner, this))
            _activeOwner = null;
    }

    void ReleaseNativeHandle()
    {
        lock (GlobalSc68Lock)
        {
            if (_disposed && _ctx == IntPtr.Zero) return;
            EvictNativeHandleLocked();
        }
    }

    /// <summary>Releases the native Sc68 emulator instance.</summary>
    public void Dispose()
    {
        ReleaseNativeHandle();
        GC.SuppressFinalize(this);
    }

    #endregion
}
