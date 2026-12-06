using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>P/Invoke bindings for the bundled Farbrausch V2Redux + Ronan Speech native bridge (<c>mcp_v2redux.dll</c>).</summary>
internal static class V2ReduxNative
{
    const string Dll = "mcp_v2redux";

    public const int EraAuto = -1;
    public const int EraV0Fr08 = 0;
    public const int EraV1Flybye = 1;
    public const int EraV2 = 2;
    public const int EraV3Fr014 = 3;
    public const int EraV4Fr019 = 4;
    public const int EraV5Candytron = 5;
    public const int EraV6Release = 6;
    public const int EraKkrieger2004 = 100;

    public const int NumChannels = 16;
    public const int NativeSampleRate = 44100;

    [StructLayout(LayoutKind.Sequential)]
    public struct V2SongInfo
    {
        public int FileVersion;
        public int ActiveEraPreset;
        public uint LengthMs;
        public uint VoicePoolSize;
        public ushort UsedChannelMask;
        public byte HasRonanSpeech;
        public byte RonanTextCount;
        public uint TimeDiv;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct V2ChannelTelemetry
    {
        public byte ActiveVoices;
        public byte Program;
        public byte LastNote;
        public byte LastVel;
        public uint NoteOnCount;
        public float PeakLevel;
        public byte OscMode0;
        public byte OscMode1;
        public byte OscMode2;
        public byte FltMode0;
        public byte FltMode1;
        public byte FltRouting;
        public float FltCutoff0;
        public float FltCutoff1;
        public float FltReso0;
        public float FltReso1;
        public float EnvOut0;
        public float EnvOut1;
        public byte DistMode;
        public byte ModCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct V2RonanTelemetry
    {
        public byte Active;
        public sbyte TextSlot;
        public int TextCursor;
        public byte Syl0;
        public byte Syl1;
        public byte Syl2;
        public byte Syl3;
        public sbyte PhonemeFrom;
        public sbyte PhonemeTo;
        public byte Wait4On;
        public byte Wait4Off;
        public float Pitch;
        public int FrameRate;
        public float FormantHz0, FormantHz1, FormantHz2, FormantHz3, FormantHz4, FormantHz5, FormantHz6;
        public float FormantBw0, FormantBw1, FormantBw2, FormantBw3, FormantBw4, FormantBw5, FormantBw6;
        public float FormantGain0, FormantGain1, FormantGain2, FormantGain3, FormantGain4, FormantGain5, FormantGain6;
        public float Voicing;
        public float Aspiration;
        public float Frication;
        public float Bypass;

        /// <summary>Decodes the current active syllable token (up to 3 ASCII characters).</summary>
        /// <returns>Current syllable string.</returns>
        public readonly string GetSyllableText()
        {
            Span<byte> bytes = [Syl0, Syl1, Syl2, Syl3];
            int len = bytes.IndexOf((byte)0);
            if (len < 0) len = bytes.Length;
            return len == 0 ? string.Empty : Encoding.ASCII.GetString(bytes[..len]).Trim();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct V2Telemetry
    {
        public uint Bar;
        public uint Beat;
        public uint Tick;
        public byte TimeSigNum;
        public byte TimeSigDen;
        public float Bpm;
        public int TotalVoices;

        [MarshalAs(UnmanagedType.ByValArray, SizeConst = NumChannels)]
        public V2ChannelTelemetry[] Ch;

        public V2RonanTelemetry Ronan;
    }

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_v2_open_memory(
        byte[] data,
        UIntPtr size,
        int eraPreset,
        out IntPtr outCtx,
        out int outDetectedVersion);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_v2_close(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_v2_set_era(IntPtr ctx, int eraPreset);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_v2_set_seed(IntPtr ctx, ulong seed);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_v2_play(IntPtr ctx, uint fromMs);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_v2_is_playing(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_v2_render_f32(IntPtr ctx, float[] stereoInterleaved44100, uint frames);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint mcp_v2_get_length_ms(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_v2_set_channel_mask(IntPtr ctx, uint audibleMask16);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint mcp_v2_get_channel_mask(IntPtr ctx);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_v2_get_info(IntPtr ctx, out V2SongInfo outInfo);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_v2_get_ronan_text(IntPtr ctx, int slot, byte[] buf, int bufLen);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mcp_v2_get_telemetry(IntPtr ctx, out V2Telemetry outTel);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mcp_v2_read_channel_scope(IntPtr ctx, int ch, float[] outMono, int maxSamples);
}

/// <summary>
/// Live in-process Farbrausch V2 Synthesizer (<c>.v2m</c>) decoder backed by bit-exact V2Redux (<c>mcp_v2redux.dll</c>).
/// Renders natively at 44,100 Hz float32 and resamples to 48,000 Hz via NAudio <see cref="WdlResamplingSampleProvider"/>,
/// exposing live 16-channel mute/solo, polyphony, post-FX peaks, isolated Corrscope PCM, Historical Era A/B switching
/// (including <c>fr-08</c>, <c>.kkrieger 2004</c>, and <c>V2 Release 2004</c>), dual-filter telemetry, and strictly gated
/// Ronan vocal-tract formant + karaoke phoneme telemetry.
/// </summary>
public sealed class V2ReduxStream :
    IAudioTrackStream,
    IRichCultureMetadata,
    IChipHardwareOptions,
    IChipChannelStream,
    ILoopPolicyStream,
    IMathWaveTelemetry
{
    const bool IsLogEnabled = true;
    const int MaxTailFrames44100 = V2ReduxNative.NativeSampleRate * 5; // Up to 5s reverb/delay ring-out
    const int SilenceTailHoldFrames = 2048;
    const float SilenceTailThreshold = 0.0000316f; // -90 dBFS
    const int PcmBytesPerSecond = AppConstants.MasterSampleRate * AppConstants.MasterChannels * 2;

    static readonly string[] OscModeNames = ["Off", "Saw/Tri", "Pulse", "Sin", "Noise", "FM", "AuxA", "AuxB"];
    static readonly string[] FltModeNames = ["Off", "LP", "BP", "HP", "Notch", "All", "MoogLP", "MoogHP"];
    static readonly string[] FltRoutingNames = ["Single", "Serial", "Parallel"];
    static readonly string[] DistModeNames = ["Off", "Overdrive", "Clip", "Bitcrush", "Decimate", "Filter"];
    static readonly string[] NoteNames = ["C-", "C#", "D-", "D#", "E-", "F-", "F#", "G-", "G#", "A-", "A#", "B-"];
    static readonly string[] FormantBandNames = ["Nasal", "F1", "F2", "F3", "F4", "F5", "F6"];

    readonly object _sync = new();
    readonly ChipChannelScopeMixer _channelMixer;
    readonly LoopPolicyController _loopController = new(AppConstants.MasterSampleRate, naturallyLoops: true);
    readonly long _originalFileBytes;
    readonly NativeSourceProvider _sourceProvider;

    WdlResamplingSampleProvider _resampler;
    IntPtr _ctx;
    bool _disposed;
    volatile bool _ended;
    long _renderedFrames48k;
    int _tailFrames44100;
    int _silentTailFrames44100;
    bool _inTail;

    float[] _nativeScratch = [];
    float[] _scopeScratch = new float[2048];
    float[] _resampleScratch = [];

    // Cached static song & Ronan metadata
    int _fileVersion;
    int _activeEraPreset = V2ReduxNative.EraAuto;
    string _activeEraId = "auto";
    uint _voicePoolSize = 64;
    ushort _usedChannelMask;
    int[] _usedMidiChannels = [];
    uint _timeDiv = 128;
    bool _hasRonanSpeech;
    string[] _ronanTexts = [];
    TimeSpan _duration;
    string? _comment;

    V2ReduxNative.V2Telemetry _lastTelemetry;
    bool _hasTelemetry;

    /// <summary>Output IEEE float stereo 48 kHz wave format.</summary>
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

    /// <summary>Display name of the Farbrausch V2Redux decoder and detected format version.</summary>
    public string DecoderName => _hasRonanSpeech
        ? $"Farbrausch V2Redux (v{_fileVersion} + Ronan)"
        : $"Farbrausch V2Redux (v{_fileVersion})";

    /// <summary>Exact song duration scanned by V2Redux prior to playback.</summary>
    public TimeSpan Duration => _duration;

    /// <summary>Indicates instant millisecond seeking is supported.</summary>
    public bool CanSeek => true;

    /// <summary>True once playback (and any PlayOnce release tail) has finished.</summary>
    public bool IsEnded => _ended;

    /// <summary>Summary metadata comment for this V2M module.</summary>
    public string? EmbeddedComment => _comment;

    /// <summary>Current playback timestamp tracked in 48 kHz output frames.</summary>
    public TimeSpan Position
    {
        get
        {
            lock (_sync)
            {
                return TimeSpan.FromSeconds((double)_renderedFrames48k / AppConstants.MasterSampleRate);
            }
        }
    }

    #region ILoopPolicyStream Properties

    /// <summary>V2M modules support finite PlayOnce (with release tail), SmartFadeOut, and Infinite looping.</summary>
    public bool NaturallyLoops => _loopController.NaturallyLoops;

    /// <summary>Not separately declared in V2M headers.</summary>
    public TimeSpan? IntroDuration => null;

    /// <summary>Full sequence cycle duration reported by V2Redux.</summary>
    public TimeSpan? LoopDuration => _duration > TimeSpan.Zero ? _duration : null;

    /// <summary>V2M files do not embed explicit fade lengths.</summary>
    public TimeSpan? EmbeddedFadeDuration => null;

    /// <summary>Number of complete loop iterations elapsed.</summary>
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

    /// <summary>True while executing the smart fade-out tail.</summary>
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

    /// <summary>Active loop termination policy (defaults to <see cref="LoopPolicyMode.PlayOnce"/>).</summary>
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

    /// <summary>True once playback has terminated under the active loop policy.</summary>
    public bool HasReachedPolicyEnd => _ended || _loopController.HasReachedPolicyEnd;

    /// <summary>Localized human-readable loop status badge.</summary>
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

    /// <summary>Applies a new loop policy configuration to the running V2M stream.</summary>
    /// <param name="config">Loop policy parameters to activate.</param>
    public void ApplyLoopPolicy(LoopPolicyConfig config)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return;
            _loopController.ApplyPolicy(config);
            if (_loopController.ShouldLoop && _inTail && !_ended)
            {
                _inTail = false;
                _tailFrames44100 = 0;
                _silentTailFrames44100 = 0;
                V2ReduxNative.mcp_v2_play(_ctx, 0);
                ResetResamplerLocked();
            }
        }
    }

    #endregion

    #region IChipChannelStream Properties

    /// <summary>Live count of simultaneously sounding V2 synthesizer voices across all channels.</summary>
    public int ActiveVoiceCount
    {
        get
        {
            lock (_sync)
            {
                if (_disposed || _ctx == IntPtr.Zero) return 0;
                return _hasTelemetry ? _lastTelemetry.TotalVoices : _channelMixer.AudibleChannelCount;
            }
        }
    }

    /// <summary>True because V2Chan captures isolated per-channel post-FX mono waveforms for Corrscope.</summary>
    public bool SupportsPerChannelScope => _channelMixer.SupportsPerChannelScope;

    /// <summary>Native sample rate of the captured V2M per-channel Corrscope buffers (44,100 Hz).</summary>
    public int ScopeSampleRate => _channelMixer.ScopeSampleRate;

    #endregion

    /// <summary>Loads a Farbrausch <c>.v2m</c> file into RAM and initializes bit-exact V2Redux synthesis.</summary>
    /// <param name="filePath">Absolute path to the <c>.v2m</c> file.</param>
    public V2ReduxStream(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        byte[] data = AudioDecoderFactory.ReadTrackBytesResilient(filePath);
        _originalFileBytes = data.Length;

        int rc = V2ReduxNative.mcp_v2_open_memory(
            data,
            (UIntPtr)data.Length,
            V2ReduxNative.EraAuto,
            out _ctx,
            out int detectedVersion);

        if (rc != 0 || _ctx == IntPtr.Zero)
        {
            string reason = rc switch
            {
                2 => $"unsupported V2M version {detectedVersion}",
                3 => "floating-point environment flushes subnormals (FTZ/DAZ)",
                _ => "invalid or corrupt V2M header"
            };
            throw new InvalidDataException($"mcp_v2redux failed to open '{Path.GetFileName(filePath)}': {reason}.");
        }

        try
        {
            RefreshSongInfoLocked();
            _channelMixer = new ChipChannelScopeMixer(
                _usedMidiChannels.Length,
                V2ReduxNative.NativeSampleRate,
                enableScope: true);
            _sourceProvider = new NativeSourceProvider(this);
            _resampler = new WdlResamplingSampleProvider(_sourceProvider, AppConstants.MasterSampleRate);
            Log($"Opened V2Redux '{Path.GetFileName(filePath)}' (v{_fileVersion}, {_voicePoolSize} voices, {_usedMidiChannels.Length} MIDI ch, {_duration.TotalSeconds:F1}s, Ronan={_hasRonanSpeech})", isRun: IsLogEnabled);
        }
        catch (Exception ex)
        {
            Log($"V2ReduxStream initialization failed for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            Dispose();
            throw;
        }
    }

    /// <summary>Finalizer ensuring native <c>mcp_v2redux</c> resources are released if <see cref="Dispose"/> was not called.</summary>
    ~V2ReduxStream() => DisposeNative();

    #region Audio Rendering & Seeking

    /// <summary>Reads 48 kHz resampled stereo float32 PCM from the 44,100 Hz bit-exact V2Redux synthesizer.</summary>
    /// <param name="buffer">Destination float buffer.</param>
    /// <param name="offset">Start offset inside <paramref name="buffer"/>.</param>
    /// <param name="count">Requested sample count (frames * 2).</param>
    /// <returns>Number of float samples written, or <c>0</c> once playback ends.</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || _ended || count <= 0)
                return 0;

            int samplesToRead = count - (count % AppConstants.MasterChannels);
            if (samplesToRead <= 0) return 0;

            if (_resampleScratch.Length < samplesToRead)
                _resampleScratch = new float[samplesToRead];

            int readSamples = _resampler.Read(_resampleScratch, 0, samplesToRead);
            if (readSamples <= 0)
            {
                _ended = true;
                _loopController.MarkEnded();
                return 0;
            }

            int frames48k = readSamples / AppConstants.MasterChannels;
            _renderedFrames48k += frames48k;
            _loopController.AdvanceFrames(frames48k);

            Span<float> stereoSpan = _resampleScratch.AsSpan(0, readSamples);
            bool fadeEnded = _loopController.ApplyFade(stereoSpan, frames48k);
            stereoSpan.CopyTo(buffer.AsSpan(offset));

            if (fadeEnded)
            {
                _ended = true;
                _loopController.MarkEnded();
            }

            return readSamples;
        }
    }

    /// <summary>Performs instant millisecond seeking via <c>V2MPlayer::Play(fromMs)</c> and resets resampler state.</summary>
    /// <param name="position">Target playback timestamp.</param>
    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return;
            double maxMs = _duration > TimeSpan.Zero ? _duration.TotalMilliseconds : 600_000.0;
            uint targetMs = (uint)Math.Clamp(position.TotalMilliseconds, 0.0, maxMs);
            V2ReduxNative.mcp_v2_play(_ctx, targetMs);
            _renderedFrames48k = (long)Math.Round(targetMs * AppConstants.MasterSampleRate / 1000.0);
            _inTail = false;
            _tailFrames44100 = 0;
            _silentTailFrames44100 = 0;
            _ended = false;
            _channelMixer.ClearScopes();
            _loopController.ResetOnSeek(TimeSpan.FromMilliseconds(targetMs));
            ResetResamplerLocked();
        }
    }

    int ReadNative44100Locked(float[] buffer, int offset, int count)
    {
        if (_disposed || _ctx == IntPtr.Zero || _ended || count <= 0)
            return 0;

        int frames = count / AppConstants.MasterChannels;
        if (frames <= 0) return 0;

        int floatCount = frames * AppConstants.MasterChannels;
        if (_nativeScratch.Length < floatCount)
            _nativeScratch = new float[floatCount];

        int isPlayingBefore = V2ReduxNative.mcp_v2_is_playing(_ctx);
        if (isPlayingBefore == 0)
        {
            if (_loopController.ShouldLoop)
            {
                _loopController.NotifyLoopCompleted();
                V2ReduxNative.mcp_v2_play(_ctx, 0);
                _inTail = false;
                _tailFrames44100 = 0;
                _silentTailFrames44100 = 0;
            }
            else
            {
                _inTail = true;
            }
        }

        V2ReduxNative.mcp_v2_render_f32(_ctx, _nativeScratch, (uint)frames);
        PullPerChannelScopesLocked(frames);

        if (_inTail)
        {
            for (int f = 0; f < frames; f++)
            {
                float pk = MathF.Max(MathF.Abs(_nativeScratch[f * 2]), MathF.Abs(_nativeScratch[f * 2 + 1]));
                _tailFrames44100++;
                if (pk < SilenceTailThreshold) _silentTailFrames44100++;
                else _silentTailFrames44100 = 0;

                if (_tailFrames44100 >= MaxTailFrames44100 || _silentTailFrames44100 >= SilenceTailHoldFrames)
                {
                    int outFrames = f + 1;
                    _nativeScratch.AsSpan(0, outFrames * 2).CopyTo(buffer.AsSpan(offset));
                    _ended = true;
                    _loopController.MarkEnded();
                    return outFrames * 2;
                }
            }
        }

        _nativeScratch.AsSpan(0, floatCount).CopyTo(buffer.AsSpan(offset));
        return floatCount;
    }

    sealed class NativeSourceProvider(V2ReduxStream owner) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(V2ReduxNative.NativeSampleRate, AppConstants.MasterChannels);

        public int Read(float[] buffer, int offset, int count) => owner.ReadNative44100Locked(buffer, offset, count);
    }

    #endregion

    #region IChipChannelStream & Legacy Channel Controls

    /// <summary>Returns live status, polyphony, post-FX peaks, and active notes for every used MIDI channel in this V2M track.</summary>
    /// <returns>Ordered list of active MIDI channel descriptors.</returns>
    public IReadOnlyList<ChipChannelInfo> GetChipChannels()
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || _usedMidiChannels.Length == 0) return [];
            RefreshTelemetryLocked();

            ChipChannelInfo[] result = new ChipChannelInfo[_usedMidiChannels.Length];
            for (int i = 0; i < _usedMidiChannels.Length; i++)
            {
                int midiCh = _usedMidiChannels[i];
                V2ReduxNative.V2ChannelTelemetry ct = _lastTelemetry.Ch[midiCh];
                bool audible = _channelMixer.IsAudible(i);
                bool isRonanCh = _hasRonanSpeech && midiCh == 15;

                _channelMixer.GetChannelVu(i, out float scopeVuL, out float scopeVuR);
                float peak = Math.Clamp(ct.PeakLevel, 0f, 1f);
                float vuL = audible ? MathF.Max(scopeVuL, peak) : 0f;
                float vuR = audible ? MathF.Max(scopeVuR, peak) : 0f;

                string name = isRonanCh ? "Ch 16 · Ronan Speech" : $"MIDI Ch {midiCh + 1}";
                string group = isRonanCh ? "Ronan Vocal Tract" : "V2 Synth";
                string badge = isRonanCh
                    ? "V2 Ronan"
                    : (ct.ActiveVoices > 0 ? $"P{ct.Program:D2} · {ct.ActiveVoices}v" : $"Pgm {ct.Program:D2}");

                bool hasNote = ct.ActiveVoices > 0 && ct.LastNote > 0;
                string noteText = hasNote ? MidiNoteToName(ct.LastNote) : string.Empty;
                float freqHz = hasNote ? MidiNoteToHz(ct.LastNote) : 0f;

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

    /// <summary>Mutes or unmutes a used MIDI channel click-free at the V2Chan bus-send stage.</summary>
    /// <param name="channelIndex">Zero-based index into <see cref="GetChipChannels"/>.</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public void SetChipChannelMute(int channelIndex, bool muted)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || !_channelMixer.SetMute(channelIndex, muted)) return;
            SyncNativeChannelMaskLocked();
        }
    }

    /// <summary>Toggles solo isolation on one V2M channel.</summary>
    /// <param name="channelIndex">Zero-based logical channel index.</param>
    public void ToggleChipChannelSolo(int channelIndex) => SoloChannel(channelIndex);

    /// <summary>Inverts mute state across all active V2M channels.</summary>
    public void InvertChipChannelMute() => InvertChannelMutes();

    /// <summary>Unmutes every V2M channel and clears solo state.</summary>
    public void ResetChipChannelMutes() => UnmuteAllChannels();

    /// <summary>Copies the most recent mono post-FX waveform samples for a used MIDI channel without advancing the ring buffer.</summary>
    /// <param name="channelIndex">Zero-based logical channel index.</param>
    /// <param name="destination">Destination span receiving mono float samples.</param>
    /// <returns>Number of samples copied.</returns>
    public int CopyChannelScope(int channelIndex, Span<float> destination) =>
        _channelMixer.CopyChannelScope(channelIndex, destination);

    /// <summary>Toggles mute state on one V2M channel.</summary>
    /// <param name="channel">Zero-based logical channel index.</param>
    /// <returns>True when updated.</returns>
    public bool ToggleChannelMute(int channel)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || !_channelMixer.ToggleMute(channel)) return false;
            SyncNativeChannelMaskLocked();
            return true;
        }
    }

    /// <summary>Toggles solo isolation on one V2M channel.</summary>
    /// <param name="channel">Zero-based logical channel index.</param>
    /// <returns>True when updated.</returns>
    public bool SoloChannel(int channel)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || !_channelMixer.ToggleSolo(channel)) return false;
            SyncNativeChannelMaskLocked();
            return true;
        }
    }

    /// <summary>Inverts mute state across all V2M channels.</summary>
    /// <returns>True when updated.</returns>
    public bool InvertChannelMutes()
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || !_channelMixer.InvertMutes()) return false;
            SyncNativeChannelMaskLocked();
            return true;
        }
    }

    /// <summary>Applies a mute predicate across all V2M channels.</summary>
    /// <param name="shouldMute">Predicate receiving logical channel index and channel count.</param>
    /// <returns>True when updated.</returns>
    public bool SetChannelMuteMask(Func<int, int, bool> shouldMute)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || !_channelMixer.SetMuteMask(shouldMute)) return false;
            SyncNativeChannelMaskLocked();
            return true;
        }
    }

    /// <summary>Unmutes all V2M channels.</summary>
    public void UnmuteAllChannels()
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return;
            _channelMixer.ResetMutes();
            SyncNativeChannelMaskLocked();
        }
    }

    #endregion

    #region IChipHardwareOptions Implementation

    /// <summary>Stable hardware persistence scope key for Farbrausch V2Redux era preferences.</summary>
    public string HardwareScopeKey => "v2redux";

    /// <summary>Returns one-click Farbrausch historical era presets for instant acoustic A/B comparisons.</summary>
    /// <returns>Ordered list of V2M era presets.</returns>
    public IReadOnlyList<HardwarePresetSpec> GetHardwarePresets() =>
    [
        new HardwarePresetSpec(
            Id: "auto",
            Label: "Auto (Detected)",
            Description: "Automatically matches the detected V2M format version (v0–v6) and voice pool.",
            Values: new Dictionary<string, string> { ["era"] = "auto" }),
        new HardwarePresetSpec(
            Id: "fr08",
            Label: "fr-08 .the .product (2000)",
            Description: "Year-2000 v0 engine: 16 voices, 256-sample control frame, 4x box oscillators, no Ronan routing.",
            Values: new Dictionary<string, string> { ["era"] = "fr08" }),
        new HardwarePresetSpec(
            Id: "kkrieger2004",
            Label: ".kkrieger (2004)",
            Description: "2004 .kkrieger beta hybrid build: v5 32-voice pool with float-phase FM and fastatan overdrive.",
            Values: new Dictionary<string, string> { ["era"] = "kkrieger2004" }),
        new HardwarePresetSpec(
            Id: "release2004",
            Label: "V2 Release (2004)",
            Description: "Open 2004 synth.asm v6 engine: 64-voice pool, Moog filters, AuxA/B busses, DC filters, and Ronan.",
            Values: new Dictionary<string, string> { ["era"] = "release2004" })
    ];

    /// <summary>Returns historical V2 synthesizer engine build selector options.</summary>
    /// <returns>Ordered list of hardware option specifications.</returns>
    public IReadOnlyList<HardwareOptionSpec> GetHardwareOptions()
    {
        lock (_sync)
        {
            return
            [
                new HardwareOptionSpec(
                    Id: "era",
                    Label: "V2 Engine Historical Era",
                    Description: "Selects the exact Farbrausch V2 binary behavior profile (v0 fr-08 through .kkrieger 2004 and v6 release).",
                    Group: "Chip",
                    Unit: "",
                    Kind: HardwareOptionKind.Choice,
                    Choices:
                    [
                        new("auto", $"Auto (Detected v{_fileVersion})"),
                        new("fr08", "fr-08 .the .product (2000 · v0 · 16v)"),
                        new("flybye", "fr-013 flybye (2001 · v1 · 16v)"),
                        new("fr014", "fr-014 mark & sweep (2001 · v3 · 32v)"),
                        new("fr019", "fr-019 poem to a horse (2002 · v4 · 32v)"),
                        new("candytron", "fr-030 candytron (2003 · v5 · 32v)"),
                        new("kkrieger2004", ".kkrieger beta (2004 · v5+ · 32v)"),
                        new("release2004", "V2 Release synth.asm (2004 · v6 · 64v)")
                    ],
                    CurrentValue: _activeEraId,
                    RequiresRestart: false)
            ];
        }
    }

    /// <summary>Switches the active V2Redux historical era live at the current playhead.</summary>
    /// <param name="optionId">Hardware option identifier.</param>
    /// <param name="value">Era preset string value.</param>
    /// <returns>True when the era was switched successfully.</returns>
    public bool ApplyHardwareOption(string optionId, string value)
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero || optionId != "era")
                return false;

            int preset = EraIdToNativePreset(value);
            if (preset == int.MinValue) return false;

            if (V2ReduxNative.mcp_v2_set_era(_ctx, preset) != 0)
                return false;

            _activeEraPreset = preset;
            _activeEraId = value;
            RefreshSongInfoLocked();
            SyncNativeChannelMaskLocked();
            _channelMixer.ClearScopes();
            ResetResamplerLocked();
            return true;
        }
    }

    #endregion

    #region IRichCultureMetadata & IMathWaveTelemetry Implementations

    /// <summary>Returns rich Farbrausch V2M metadata including detected format version, voice pool size, compression stats, and embedded Ronan scripts when present.</summary>
    /// <returns>Immutable culture metadata snapshot.</returns>
    public RichCultureSnapshot GetCultureMetadata()
    {
        lock (_sync)
        {
            List<CultureField> fields =
            [
                new("Decoder Engine", "V2Redux (Bit-Exact IEEE-754)", "Engine"),
                new("Detected Format", $"V2M Format v{_fileVersion}", "Format", Monospace: true),
                new("Active Engine Era", FormatEraDisplay(_activeEraId, _fileVersion), "Hardware"),
                new("Voice Pool", $"{_voicePoolSize} Polyphonic Voices", "Hardware"),
                new("Active MIDI Channels", $"{_usedMidiChannels.Length} / 16", "Structure"),
                new("Sequencer Resolution", $"{_timeDiv} ticks/beat", "Structure", Monospace: true),
                new("Ronan Speech Synth", _hasRonanSpeech ? $"Active ({_ronanTexts.Length} scripts on Ch 16)" : "Not Used", "Synthesis")
            ];

            List<string> notes = [];
            List<CultureSection> sections = [];
            if (_hasRonanSpeech && _ronanTexts.Length > 0)
            {
                for (int i = 0; i < _ronanTexts.Length; i++)
                {
                    if (!string.IsNullOrWhiteSpace(_ronanTexts[i]))
                        notes.Add($"[Slot {i:D2}] {_ronanTexts[i]}");
                }
                sections.Add(new CultureSection(
                    Title: $"Ronan Phoneme Script ({_ronanTexts.Length} slots)",
                    Kind: CultureSectionKind.Lyrics,
                    Content: string.Join("\n", notes),
                    Lines: notes));
            }

            TimeSpan refDuration = _duration > TimeSpan.Zero ? _duration : TimeSpan.FromSeconds(120);
            var compression = new CompressionStats(_originalFileBytes, _originalFileBytes, refDuration, PcmBytesPerSecond);

            return new RichCultureSnapshot(
                FormatKey: "v2m",
                Title: string.Empty,
                Artist: string.Empty,
                OriginalFileBytes: _originalFileBytes,
                DecodedPcmBytesPerSecond: PcmBytesPerSecond,
                Compression: compression,
                DemosceneNotes: notes,
                Fields: fields,
                Sections: sections);
        }
    }

    /// <summary>
    /// Captures live 16-channel V2 synthesizer telemetry including dual multimode filter response blocks and,
    /// strictly when <c>has_ronan_speech == 1</c>, a live <see cref="FormantResonatorVisualBlock"/> with karaoke cursor and Nasal/F1–F6 bands.
    /// </summary>
    /// <returns>Current telemetry snapshot, or null when disposed.</returns>
    public MathWaveTelemetrySnapshot? GetMathWaveTelemetry()
    {
        lock (_sync)
        {
            if (_disposed || _ctx == IntPtr.Zero) return null;
            RefreshTelemetryLocked();

            List<IReadOnlyList<string>> rows = new(_usedMidiChannels.Length);
            List<string> filterRoutedLabels = [];
            int bestFilterChannel = -1;
            float bestFilterScore = -1f;

            for (int i = 0; i < _usedMidiChannels.Length; i++)
            {
                int ch = _usedMidiChannels[i];
                V2ReduxNative.V2ChannelTelemetry ct = _lastTelemetry.Ch[ch];
                bool isRonanCh = _hasRonanSpeech && ch == 15;
                string chLabel = isRonanCh ? "Ch 16 (Ronan)" : $"Ch {ch + 1:D2}";
                string note = ct.ActiveVoices > 0 && ct.LastNote > 0 ? MidiNoteToName(ct.LastNote) : "--";
                string oscStr = FormatOscSummary(ct);
                string fltStr = FormatFilterSummary(ct);
                string cutResStr = ct.FltMode0 != 0 || ct.FltMode1 != 0
                    ? $"C:{ct.FltCutoff0:F0}/{ct.FltCutoff1:F0} Q:{ct.FltReso0:F0}/{ct.FltReso1:F0}"
                    : "--";
                string envStr = $"{(int)Math.Clamp(ct.EnvOut0, 0f, 128f):D3}/{(int)Math.Clamp(ct.EnvOut1, 0f, 128f):D3}";
                string peakStr = $"{(int)(Math.Clamp(ct.PeakLevel, 0f, 1f) * 100):D2}%";

                rows.Add(
                [
                    chLabel,
                    $"P{ct.Program:D2}",
                    $"{ct.ActiveVoices}",
                    note,
                    oscStr,
                    fltStr,
                    cutResStr,
                    envStr,
                    peakStr
                ]);

                if (ct.FltMode0 != 0 || ct.FltMode1 != 0)
                {
                    if (ct.ActiveVoices > 0)
                        filterRoutedLabels.Add($"Ch{ch + 1}");

                    float score = (ct.ActiveVoices > 0 ? 2f : 0f) + ct.PeakLevel + (ct.EnvOut0 / 128f);
                    if (score > bestFilterScore)
                    {
                        bestFilterScore = score;
                        bestFilterChannel = ch;
                    }
                }
            }

            List<TelemetryVisualBlock> blocks = [];

            // 1. Live Dual Filter Response Block (always shown when at least one channel uses a filter)
            if (bestFilterChannel >= 0)
            {
                V2ReduxNative.V2ChannelTelemetry fct = _lastTelemetry.Ch[bestFilterChannel];
                blocks.Add(BuildFilterVisualBlock(bestFilterChannel, fct, filterRoutedLabels));
            }

            // 2. Ronan Speech Formant Resonator Block — STRICT presence gate: ZERO fake Ronan UI on non-vocal .v2m!
            if (_hasRonanSpeech && _lastTelemetry.Ronan.Active != 0)
            {
                blocks.Add(BuildRonanVisualBlock(_lastTelemetry.Ronan));
            }

            string subtitle =
                $"Bar {_lastTelemetry.Bar + 1}.{_lastTelemetry.Beat + 1} | {_lastTelemetry.TimeSigNum}/{_lastTelemetry.TimeSigDen} | " +
                $"{_lastTelemetry.Bpm:F1} BPM | Voices {_lastTelemetry.TotalVoices}/{_voicePoolSize} | {FormatEraDisplay(_activeEraId, _fileVersion)}";

            var table = new LiveTelemetryTable(
                Subtitle: subtitle,
                Columns: ["Ch", "Pgm", "Poly", "Note", "Osc 1-3", "Filters", "Cut / Res", "EG1/2", "Peak"],
                Rows: rows);

            string engineLabel = _hasRonanSpeech
                ? $"Farbrausch V2 · v{_fileVersion} ({_voicePoolSize} Voices + Ronan)"
                : $"Farbrausch V2 · v{_fileVersion} ({_voicePoolSize} Voices)";

            return new MathWaveTelemetrySnapshot(engineLabel, table, blocks);
        }
    }

    #endregion

    #region Private Helpers

    void RefreshSongInfoLocked()
    {
        V2ReduxNative.mcp_v2_get_info(_ctx, out V2ReduxNative.V2SongInfo info);
        _fileVersion = info.FileVersion;
        _activeEraPreset = info.ActiveEraPreset;
        _duration = info.LengthMs > 0 ? TimeSpan.FromMilliseconds(info.LengthMs) : TimeSpan.Zero;
        _voicePoolSize = info.VoicePoolSize > 0 ? info.VoicePoolSize : 64;
        _usedChannelMask = info.UsedChannelMask;
        _timeDiv = info.TimeDiv > 0 ? info.TimeDiv : 128;
        _hasRonanSpeech = info.HasRonanSpeech != 0;

        List<int> used = [];
        for (int ch = 0; ch < V2ReduxNative.NumChannels; ch++)
        {
            if ((_usedChannelMask & (1 << ch)) != 0)
                used.Add(ch);
        }
        if (used.Count == 0)
        {
            for (int ch = 0; ch < V2ReduxNative.NumChannels; ch++) used.Add(ch);
        }
        _usedMidiChannels = [.. used];

        if (_hasRonanSpeech && info.RonanTextCount > 0)
        {
            byte[] textBuf = new byte[4096];
            string[] scripts = new string[info.RonanTextCount];
            for (int i = 0; i < info.RonanTextCount; i++)
            {
                int len = V2ReduxNative.mcp_v2_get_ronan_text(_ctx, i, textBuf, textBuf.Length);
                scripts[i] = len > 0 ? Encoding.ASCII.GetString(textBuf, 0, len) : string.Empty;
            }
            _ronanTexts = scripts;
        }
        else
        {
            _ronanTexts = [];
            _hasRonanSpeech = false;
        }

        _comment = _hasRonanSpeech
            ? $"Farbrausch V2M v{_fileVersion} \u2022 {_voicePoolSize}-Voice Pool \u2022 {_usedMidiChannels.Length} MIDI Ch \u2022 Ronan Speech ({_ronanTexts.Length} scripts)"
            : $"Farbrausch V2M v{_fileVersion} \u2022 {_voicePoolSize}-Voice Pool \u2022 {_usedMidiChannels.Length} MIDI Ch";
    }

    void RefreshTelemetryLocked()
    {
        V2ReduxNative.mcp_v2_get_telemetry(_ctx, out _lastTelemetry);
        _hasTelemetry = true;
    }

    void SyncNativeChannelMaskLocked()
    {
        uint audibleMask = 0;
        for (int i = 0; i < _usedMidiChannels.Length; i++)
        {
            if (_channelMixer.IsAudible(i))
                audibleMask |= 1u << _usedMidiChannels[i];
        }
        V2ReduxNative.mcp_v2_set_channel_mask(_ctx, audibleMask);
    }

    void PullPerChannelScopesLocked(int renderedFrames44100)
    {
        int toPull = Math.Min(renderedFrames44100, 4096);
        if (toPull <= 0) return;
        if (_scopeScratch.Length < toPull)
            _scopeScratch = new float[toPull];

        for (int i = 0; i < _usedMidiChannels.Length; i++)
        {
            int midiCh = _usedMidiChannels[i];
            int got = V2ReduxNative.mcp_v2_read_channel_scope(_ctx, midiCh, _scopeScratch, toPull);
            if (got > 0)
                _channelMixer.WriteChannelBlock(i, _scopeScratch.AsSpan(0, got), vuScale: 2.0f);
        }
    }

    void ResetResamplerLocked()
    {
        _resampler = new WdlResamplingSampleProvider(_sourceProvider, AppConstants.MasterSampleRate);
    }

    FilterResponseVisualBlock BuildFilterVisualBlock(
        int ch,
        in V2ReduxNative.V2ChannelTelemetry ct,
        List<string> routedLabels)
    {
        bool useF1 = ct.FltMode0 != 0;
        bool useF2 = ct.FltMode1 != 0 && ct.FltRouting != 0;
        float activeCut = useF1 ? ct.FltCutoff0 : ct.FltCutoff1;
        float activeReso = useF1 ? ct.FltReso0 : ct.FltReso1;

        string f1Name = FltModeNames[ct.FltMode0 & 7];
        string f2Name = FltModeNames[ct.FltMode1 & 7];
        string routing = FltRoutingNames[Math.Clamp(ct.FltRouting, (byte)0, (byte)2)];
        string modeLabel = useF1 && useF2
            ? $"{f1Name} + {f2Name} ({routing})"
            : (useF1 ? f1Name : f2Name);

        List<string> details =
        [
            $"Focus: MIDI Ch {ch + 1} (Pgm {ct.Program:D2}, {ct.ActiveVoices} voices)",
            $"VCF1: {f1Name} · Cut {ct.FltCutoff0:F1}/127 · Res {ct.FltReso0:F1}/127",
            $"VCF2: {f2Name} · Cut {ct.FltCutoff1:F1}/127 · Res {ct.FltReso1:F1}/127 ({routing})",
            $"Distortion: {DistModeNames[Math.Clamp(ct.DistMode, (byte)0, (byte)5)]} · Mod Matrix: {ct.ModCount} routes"
        ];

        string routedSummary = routedLabels.Count > 0 ? string.Join(", ", routedLabels) : $"Ch{ch + 1}";

        return new FilterResponseVisualBlock(
            Title: $"V2 Dual Multimode Filter · Ch {ch + 1}",
            Group: "V2 Synth",
            ChipLabel: $"Farbrausch V2 ({FormatEraDisplay(_activeEraId, _fileVersion)})",
            FilterModeLabel: modeLabel,
            CutoffNormalized: Math.Clamp(activeCut / 127f, 0f, 1f),
            ResonanceNormalized: Math.Clamp(activeReso / 127f, 0f, 1f),
            RoutedVoicesLabel: routedSummary,
            Details: details,
            Caption: Strings.ChipLabCaptionFilter);
    }

    FormantResonatorVisualBlock BuildRonanVisualBlock(in V2ReduxNative.V2RonanTelemetry rt)
    {
        string fullText = rt.TextSlot >= 0 && rt.TextSlot < _ronanTexts.Length
            ? _ronanTexts[rt.TextSlot]
            : (_ronanTexts.Length > 0 ? _ronanTexts[0] : string.Empty);

        int cursor = rt.TextCursor < 0
            ? -1
            : Math.Clamp(rt.TextCursor, 0, fullText.Length);
        string syl = rt.GetSyllableText();
        if (string.IsNullOrEmpty(syl))
            syl = rt.Wait4On != 0 ? "WAIT!" : (rt.Wait4Off != 0 ? "HOLD_" : "sil");

        FormantBand[] bands =
        [
            new(FormantBandNames[0], rt.FormantHz0, rt.FormantBw0, rt.FormantGain0),
            new(FormantBandNames[1], rt.FormantHz1, rt.FormantBw1, rt.FormantGain1),
            new(FormantBandNames[2], rt.FormantHz2, rt.FormantBw2, rt.FormantGain2),
            new(FormantBandNames[3], rt.FormantHz3, rt.FormantBw3, rt.FormantGain3),
            new(FormantBandNames[4], rt.FormantHz4, rt.FormantBw4, rt.FormantGain4),
            new(FormantBandNames[5], rt.FormantHz5, rt.FormantBw5, rt.FormantGain5),
            new(FormantBandNames[6], rt.FormantHz6, rt.FormantBw6, rt.FormantGain6)
        ];

        return new FormantResonatorVisualBlock(
            Title: $"Ronan Vocal Tract (Ch 16 · Slot {(rt.TextSlot >= 0 ? rt.TextSlot : 0)})",
            Group: "Ronan Speech",
            Active: rt.Voicing > 0.001f || rt.Frication > 0.001f || rt.Aspiration > 0.001f,
            CurrentSyllable: syl,
            FullText: fullText,
            TextCursor: cursor,
            Pitch: rt.Pitch,
            Voicing: Math.Clamp(rt.Voicing, 0f, 1f),
            Aspiration: Math.Clamp(rt.Aspiration, 0f, 1f),
            Frication: Math.Clamp(rt.Frication, 0f, 1f),
            Bands: bands,
            Caption: Strings.ChipLabCaptionFormant);
    }

    static string FormatOscSummary(in V2ReduxNative.V2ChannelTelemetry ct)
    {
        List<string> active = [];
        if (ct.OscMode0 != 0) active.Add(OscModeNames[ct.OscMode0 & 7]);
        if (ct.OscMode1 != 0) active.Add(OscModeNames[ct.OscMode1 & 7]);
        if (ct.OscMode2 != 0) active.Add(OscModeNames[ct.OscMode2 & 7]);
        return active.Count > 0 ? string.Join("+", active) : "Off";
    }

    static string FormatFilterSummary(in V2ReduxNative.V2ChannelTelemetry ct)
    {
        string f1 = FltModeNames[ct.FltMode0 & 7];
        string f2 = FltModeNames[ct.FltMode1 & 7];
        if (ct.FltMode0 == 0 && ct.FltMode1 == 0) return "Bypass";
        if (ct.FltRouting == 0 || ct.FltMode1 == 0) return f1;
        string sep = ct.FltRouting == 1 ? "\u2192" : "||";
        return $"{f1}{sep}{f2}";
    }

    static int EraIdToNativePreset(string eraId) => eraId switch
    {
        "auto" => V2ReduxNative.EraAuto,
        "fr08" => V2ReduxNative.EraV0Fr08,
        "flybye" => V2ReduxNative.EraV1Flybye,
        "v2" => V2ReduxNative.EraV2,
        "fr014" => V2ReduxNative.EraV3Fr014,
        "fr019" => V2ReduxNative.EraV4Fr019,
        "candytron" => V2ReduxNative.EraV5Candytron,
        "kkrieger2004" => V2ReduxNative.EraKkrieger2004,
        "release2004" => V2ReduxNative.EraV6Release,
        _ => int.MinValue
    };

    static string FormatEraDisplay(string eraId, int detectedVersion) => eraId switch
    {
        "fr08" => "fr-08 (2000 · v0)",
        "flybye" => "flybye (2001 · v1)",
        "fr014" => "fr-014 (2001 · v3)",
        "fr019" => "fr-019 (2002 · v4)",
        "candytron" => "candytron (2003 · v5)",
        "kkrieger2004" => ".kkrieger (2004 · v5+)",
        "release2004" => "V2 Release (2004 · v6)",
        _ => $"Auto (v{detectedVersion})"
    };

    static string MidiNoteToName(byte note) => $"{NoteNames[note % 12]}{(note / 12) - 1}";

    static float MidiNoteToHz(byte note) => 440f * MathF.Pow(2f, (note - 69) / 12f);

    void DisposeNative()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_ctx != IntPtr.Zero)
            {
                V2ReduxNative.mcp_v2_close(_ctx);
                _ctx = IntPtr.Zero;
            }
        }
    }

    #endregion

    /// <summary>Releases native V2Redux synthesizer memory (~3 MB) idempotently.</summary>
    public void Dispose()
    {
        DisposeNative();
        GC.SuppressFinalize(this);
    }
}
