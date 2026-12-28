using System.Globalization;
using System.Runtime.InteropServices;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>P/Invoke bindings for Game_Music_Emu (libgme.dll): .spc, .nsf, .nsfe, .gbs, .vgm, .vgz, .gym, .ay, .sap, .hes, .kss.</summary>
internal static class GmeNative
{
    const string Dll = "libgme";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_identify_extension([MarshalAs(UnmanagedType.LPUTF8Str)] string pathOrExtension);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_identify_header(byte[] header);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_new_emu_multi_channel(IntPtr gmeType, int sampleRate);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_load_data(IntPtr emu, byte[] data, int size);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_open_data(byte[] data, int size, out IntPtr emuOut, int sampleRate);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_delete(IntPtr emu);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int gme_multi_channel(IntPtr emu);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_load_m3u(IntPtr emu, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_warning(IntPtr emu);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_start_track(IntPtr emu, int index);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int gme_track_count(IntPtr emu);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_play(IntPtr emu, int count, short[] outBuffer);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int gme_tell(IntPtr emu);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_seek(IntPtr emu, int msec);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int gme_track_ended(IntPtr emu);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_set_fade(IntPtr emu, int startMsec);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_set_fade_msecs(IntPtr emu, int startMsec, int lengthMsec);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_set_autoload_playback_limit(IntPtr emu, int doAutoloadLimit);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_ignore_silence(IntPtr emu, int ignore);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int gme_voice_count(IntPtr emu);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_voice_name(IntPtr emu, int index);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_mute_voice(IntPtr emu, int index, int mute);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_mute_voices(IntPtr emu, int mutingMask);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_disable_echo(IntPtr emu, int disable);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_enable_accuracy(IntPtr emu, int enabled);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_set_stereo_depth(IntPtr emu, double depth);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_set_tempo(IntPtr emu, double tempo);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_equalizer(IntPtr emu, out GmeEqualizer eqOut);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_set_equalizer(IntPtr emu, ref GmeEqualizer eq);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_track_info(IntPtr emu, out IntPtr infoOut, int track);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_free_info(IntPtr info);

    [StructLayout(LayoutKind.Sequential)]
    public struct GmeInfo
    {
        public int length;
        public int intro_length;
        public int loop_length;
        public int play_length;
        public int fade_length;
        public int i5, i6, i7, i8, i9, i10, i11, i12, i13, i14, i15;
        public IntPtr system;
        public IntPtr game;
        public IntPtr song;
        public IntPtr author;
        public IntPtr copyright;
        public IntPtr comment;
        public IntPtr dumper;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GmeEqualizer
    {
        public double Treble;
        public double Bass;
        public double D2, D3, D4, D5, D6, D7, D8, D9;
    }
}

/// <summary>
/// Zero-latency native Game_Music_Emu streaming decoder supporting isolated 8-voice Corrscope PCM buffers,
/// hardware voice mixing, sidecar M3U playlists, chip hardware toggles, loop policies, and rich console metadata.
/// </summary>
public sealed class GmeStream :
    IAudioTrackStream,
    IRichCultureMetadata,
    IChipHardwareOptions,
    IChipChannelStream,
    ILoopPolicyStream,
    IMathWaveTelemetry
{
    const bool IsLogEnabled = true;
    const int MaxMultiChannelVoices = 8;

    readonly object _sync = new();
    readonly ChipChannelScopeMixer _channelMixer = new(MaxMultiChannelVoices, AppConstants.MasterSampleRate, enableScope: true);
    readonly LoopPolicyController _loopController = new(AppConstants.MasterSampleRate);
    IntPtr _emu;
    bool _disposed;
    volatile bool _ended;
    short[] _scratch = new short[8192];
    float[] _voiceMonoScratch = [];

    readonly string _formatKey;
    readonly long _originalFileBytes;
    readonly bool _isMultiChannel;
    readonly bool _isSnes;
    readonly bool _hasSidecarM3u;
    readonly int _subsongCount;

    TimeSpan _duration;
    string _systemName = "Chiptune";
    string _gameTitle = string.Empty;
    string _songTitle = string.Empty;
    string _author = string.Empty;
    string _copyright = string.Empty;
    string _dumper = string.Empty;
    string _rawComment = string.Empty;
    string? _comment;
    string? _lastWarning;
    int _currentSubsong;
    SubsongInfo[] _subsongs = [];

    // Hardware voices
    int _voiceCount;
    string[] _voiceNames = [];

    // Timing & loop policy metadata
    int _lengthMs = -1;
    int _introLengthMs = -1;
    int _loopLengthMs = -1;
    int _playLengthMs = 180_000;
    int _fadeLengthMs = -1;
    int _fadeStartMs = -1;

    // Hardware options state
    bool _disableEcho;
    bool _highAccuracy;
    double _stereoDepth;
    double _tempo = 1.0;
    string _eqPreset = "default";
    GmeNative.GmeEqualizer _defaultEqualizer;

    /// <summary>Output IEEE float stereo 48 kHz wave format.</summary>
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

    /// <summary>Display name of the GME backend and emulated hardware system.</summary>
    public string DecoderName => $"libgme ({_systemName})";

    /// <summary>Reported playback duration for the active subsong.</summary>
    public TimeSpan Duration => _duration;

    /// <summary>Indicates random-access seeking is supported.</summary>
    public bool CanSeek => true;

    /// <summary>True once the emulator reports end-of-track.</summary>
    public bool IsEnded => _ended;

    /// <summary>Formatted summary comment from embedded header fields.</summary>
    public string? EmbeddedComment => _comment;

    /// <summary>Number of tracks/subsongs inside the console music file.</summary>
    public int SubsongCount => _subsongCount;

    /// <summary>Zero-based index of the currently playing subsong.</summary>
    public int CurrentSubsong => _currentSubsong;

    /// <summary>Current playback timestamp reported by GME.</summary>
    public TimeSpan Position
    {
        get
        {
            lock (_sync)
            {
                if (_disposed || _emu == IntPtr.Zero) return TimeSpan.Zero;
                return TimeSpan.FromMilliseconds(Math.Max(0, GmeNative.gme_tell(_emu)));
            }
        }
    }

    #region ILoopPolicyStream Properties

    /// <summary>True when the track defines a loop length or lacks a fixed non-looping end length.</summary>
    public bool NaturallyLoops => _loopLengthMs > 0 || _lengthMs <= 0;

    /// <summary>Intro duration preceding the repeating loop section, if declared.</summary>
    public TimeSpan? IntroDuration => _introLengthMs > 0 ? TimeSpan.FromMilliseconds(_introLengthMs) : null;

    /// <summary>Single loop cycle duration, if declared.</summary>
    public TimeSpan? LoopDuration => _loopLengthMs > 0 ? TimeSpan.FromMilliseconds(_loopLengthMs) : null;

    /// <summary>Format-embedded fade-out duration from SPC ID666/XID6 or NSFE metadata.</summary>
    public TimeSpan? EmbeddedFadeDuration => _fadeLengthMs > 0 ? TimeSpan.FromMilliseconds(_fadeLengthMs) : null;

    /// <summary>Number of completed loop iterations calculated from current playback time.</summary>
    public int CompletedLoops
    {
        get
        {
            lock (_sync)
            {
                if (_disposed || _emu == IntPtr.Zero || _loopLengthMs <= 0) return 0;
                int tell = GmeNative.gme_tell(_emu);
                int intro = Math.Max(0, _introLengthMs);
                return tell > intro ? (tell - intro) / _loopLengthMs : 0;
            }
        }
    }

    /// <summary>True once playback has entered the configured fade-out tail.</summary>
    public bool IsFadingOut
    {
        get
        {
            lock (_sync)
            {
                if (_disposed || _emu == IntPtr.Zero || _fadeStartMs < 0 || ActiveLoopPolicy == LoopPolicyMode.Infinite)
                    return false;
                return GmeNative.gme_tell(_emu) >= _fadeStartMs;
            }
        }
    }

    /// <summary>Active loop termination policy mode.</summary>
    public LoopPolicyMode ActiveLoopPolicy => _loopController.ActiveLoopPolicy;

    /// <summary>True once playback has ended under the active loop policy.</summary>
    public bool HasReachedPolicyEnd => _ended;

    /// <summary>Localized human-readable loop status badge.</summary>
    public string LoopStatusBadge => LoopPolicyController.FormatStatusBadge(
        NaturallyLoops,
        _loopController.Config,
        CompletedLoops,
        IsFadingOut,
        hasKnownLoopCount: _loopLengthMs > 0);

    #endregion

    #region IChipChannelStream Properties

    /// <summary>Count of currently unmuted hardware chip voices.</summary>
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

    /// <summary>True when GME multi-channel mode isolates individual chip voices into mono scope buffers.</summary>
    public bool SupportsPerChannelScope => _isMultiChannel && _channelMixer.SupportsPerChannelScope;

    /// <summary>Sample rate of the isolated per-channel scope buffers (48 kHz).</summary>
    public int ScopeSampleRate => _channelMixer.ScopeSampleRate;

    #endregion

    /// <summary>Opens a console hardware music dump via libgme in multi-channel mode when supported.</summary>
    /// <param name="filePath">Absolute path to the console music file.</param>
    public GmeStream(string filePath)
    {
        byte[] data = AudioDecoderFactory.ReadTrackBytesResilient(filePath);
        _originalFileBytes = data.Length;
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        _formatKey = ext.TrimStart('.');
        _isSnes = _formatKey == "spc";

        // Prefer gme_new_emu_multi_channel so NES/GB/AY/SAP/HES/KSS expose 8 isolated hardware voices
        IntPtr gmeType = GmeNative.gme_identify_extension(filePath);
        if (gmeType == IntPtr.Zero && data.Length >= 4)
        {
            IntPtr hdrExtPtr = GmeNative.gme_identify_header(data);
            string? hdrExt = hdrExtPtr != IntPtr.Zero ? Marshal.PtrToStringAnsi(hdrExtPtr) : null;
            if (!string.IsNullOrWhiteSpace(hdrExt))
                gmeType = GmeNative.gme_identify_extension(hdrExt);
        }

        if (gmeType != IntPtr.Zero)
        {
            try
            {
                _emu = GmeNative.gme_new_emu_multi_channel(gmeType, AppConstants.MasterSampleRate);
                if (_emu != IntPtr.Zero)
                {
                    IntPtr loadErr = GmeNative.gme_load_data(_emu, data, data.Length);
                    if (loadErr != IntPtr.Zero)
                    {
                        string msg = Marshal.PtrToStringAnsi(loadErr) ?? "GME multi-channel load failed";
                        GmeNative.gme_delete(_emu);
                        _emu = IntPtr.Zero;
                        LogSafely($"libgme multi-channel load declined '{Path.GetFileName(filePath)}' ({msg}); falling back to standard stereo emulator.", isRun: IsLogEnabled);
                    }
                }
            }
            catch (Exception mcEx)
            {
                if (_emu != IntPtr.Zero)
                {
                    GmeNative.gme_delete(_emu);
                    _emu = IntPtr.Zero;
                }
                LogSafely($"libgme multi-channel init failed for '{Path.GetFileName(filePath)}'; falling back to standard stereo emulator: {mcEx.Message}", isRun: IsLogEnabled);
            }
        }

        if (_emu == IntPtr.Zero)
        {
            IntPtr err = GmeNative.gme_open_data(data, data.Length, out _emu, AppConstants.MasterSampleRate);
            if (err != IntPtr.Zero || _emu == IntPtr.Zero)
            {
                if (_emu != IntPtr.Zero)
                {
                    GmeNative.gme_delete(_emu);
                    _emu = IntPtr.Zero;
                }
                string msg = err != IntPtr.Zero ? Marshal.PtrToStringAnsi(err) ?? "GME error" : "GME open failed";
                throw new InvalidDataException($"libgme failed to open '{Path.GetFileName(filePath)}': {msg}");
            }
        }

        try
        {
            // Load optional sidecar .m3u playlist for per-subsong titles and exact loop/fade times
            string sidecarM3u = Path.ChangeExtension(filePath, ".m3u");
            if (File.Exists(sidecarM3u))
            {
                IntPtr m3uErr = GmeNative.gme_load_m3u(_emu, sidecarM3u);
                if (m3uErr == IntPtr.Zero)
                {
                    _hasSidecarM3u = true;
                }
                else
                {
                    string warn = Marshal.PtrToStringAnsi(m3uErr) ?? "M3U parse error";
                    Log($"libgme sidecar M3U load failed for '{Path.GetFileName(filePath)}': {warn}", isRun: IsLogEnabled);
                }
            }

            _isMultiChannel = GmeNative.gme_multi_channel(_emu) != 0;
            GmeNative.gme_equalizer(_emu, out _defaultEqualizer);
            GmeNative.gme_set_autoload_playback_limit(_emu, 0);

            _subsongCount = Math.Max(1, GmeNative.gme_track_count(_emu));
            _subsongs = ReadAllSubsongsLocked();
            LoadSubsongLocked(0);
        }
        catch
        {
            ReleaseNativeHandle();
            throw;
        }
    }

    /// <summary>Finalizer ensuring native libgme emulator handle release if <see cref="Dispose"/> was not called.</summary>
    ~GmeStream() => ReleaseNativeHandle();

    SubsongInfo[] ReadAllSubsongsLocked()
    {
        SubsongInfo[] list = new SubsongInfo[_subsongCount];
        for (int i = 0; i < _subsongCount; i++)
        {
            string title = $"Track {i + 1}";
            TimeSpan dur = TimeSpan.Zero;
            if (GmeNative.gme_track_info(_emu, out IntPtr infoPtr, i) == IntPtr.Zero && infoPtr != IntPtr.Zero)
            {
                try
                {
                    var info = Marshal.PtrToStructure<GmeNative.GmeInfo>(infoPtr);
                    string? song = Marshal.PtrToStringUTF8(info.song);
                    if (!string.IsNullOrWhiteSpace(song)) title = song.Trim();
                    int ms = info.play_length > 0 ? info.play_length : (info.length > 0 ? info.length : 0);
                    if (ms > 0) dur = TimeSpan.FromMilliseconds(ms);
                }
                finally
                {
                    GmeNative.gme_free_info(infoPtr);
                }
            }
            list[i] = new SubsongInfo(i, title, dur);
        }
        return list;
    }

    void LoadSubsongLocked(int index)
    {
        _currentSubsong = Math.Clamp(index, 0, Math.Max(0, _subsongCount - 1));
        _lengthMs = -1;
        _introLengthMs = -1;
        _loopLengthMs = -1;
        _playLengthMs = 180_000;
        _fadeLengthMs = -1;
        _systemName = "Chiptune";
        _gameTitle = string.Empty;
        _songTitle = string.Empty;
        _author = string.Empty;
        _copyright = string.Empty;
        _dumper = string.Empty;
        _rawComment = string.Empty;
        _comment = null;

        if (GmeNative.gme_track_info(_emu, out IntPtr infoPtr, _currentSubsong) == IntPtr.Zero && infoPtr != IntPtr.Zero)
        {
            try
            {
                var info = Marshal.PtrToStructure<GmeNative.GmeInfo>(infoPtr);
                _lengthMs = info.length;
                _introLengthMs = info.intro_length;
                _loopLengthMs = info.loop_length;
                _fadeLengthMs = info.fade_length;

                if (info.play_length > 0) _playLengthMs = info.play_length;
                else if (info.length > 0) _playLengthMs = info.length;
                else if (info.intro_length + info.loop_length * 2 > 0)
                    _playLengthMs = info.intro_length + info.loop_length * 2;

                string? sys = Marshal.PtrToStringUTF8(info.system);
                if (!string.IsNullOrWhiteSpace(sys)) _systemName = sys.Trim();

                _gameTitle = (Marshal.PtrToStringUTF8(info.game) ?? string.Empty).Trim();
                _songTitle = (Marshal.PtrToStringUTF8(info.song) ?? string.Empty).Trim();
                _author = (Marshal.PtrToStringUTF8(info.author) ?? string.Empty).Trim();
                _copyright = (Marshal.PtrToStringUTF8(info.copyright) ?? string.Empty).Trim();
                _rawComment = (Marshal.PtrToStringUTF8(info.comment) ?? string.Empty).Trim();
                _dumper = (Marshal.PtrToStringUTF8(info.dumper) ?? string.Empty).Trim();

                List<string> notes = [];
                if (!string.IsNullOrWhiteSpace(_gameTitle)) notes.Add($"Game: {_gameTitle}");
                if (!string.IsNullOrWhiteSpace(_songTitle)) notes.Add($"Track: {_songTitle}");
                if (!string.IsNullOrWhiteSpace(_author)) notes.Add($"Composer: {_author}");
                if (!string.IsNullOrWhiteSpace(_copyright)) notes.Add($"Copyright: {_copyright}");
                if (!string.IsNullOrWhiteSpace(_dumper)) notes.Add($"Dumper: {_dumper}");
                if (!string.IsNullOrWhiteSpace(_rawComment)) notes.Add(_rawComment);
                if (notes.Count > 0) _comment = string.Join(" \u2022 ", notes);
            }
            finally
            {
                GmeNative.gme_free_info(infoPtr);
            }
        }

        _duration = TimeSpan.FromMilliseconds(Math.Max(5000, _playLengthMs));

        // Disable GME auto playback limit before starting track so our LoopPolicy owns fade/end behavior
        GmeNative.gme_set_autoload_playback_limit(_emu, 0);
        GmeNative.gme_start_track(_emu, _currentSubsong);

        RefreshVoicesLocked();
        _loopController.ConfigureTrack(NaturallyLoops, EmbeddedFadeDuration);
        ApplyLoopPolicyLocked(_loopController.Config);
        _channelMixer.ClearScopes();
        CaptureWarningLocked();
        _ended = false;
    }

    void RefreshVoicesLocked()
    {
        int count = Math.Max(0, GmeNative.gme_voice_count(_emu));
        _voiceCount = count;
        string[] names = new string[count];
        for (int i = 0; i < count; i++)
        {
            IntPtr ptr = GmeNative.gme_voice_name(_emu, i);
            string? raw = ptr != IntPtr.Zero ? Marshal.PtrToStringUTF8(ptr) : null;
            names[i] = string.IsNullOrWhiteSpace(raw) ? $"Voice {i + 1}" : raw.Trim();
        }
        _voiceNames = names;
        _channelMixer.Resize(count, _isMultiChannel ? Math.Min(count, MaxMultiChannelVoices) : 0, preserveMutes: true);
        int muteMask = _channelMixer.GetHardwareMuteMask();
        if (muteMask != 0)
            GmeNative.gme_mute_voices(_emu, muteMask);
    }

    void CaptureWarningLocked()
    {
        IntPtr warnPtr = GmeNative.gme_warning(_emu);
        string? warn = warnPtr != IntPtr.Zero ? Marshal.PtrToStringUTF8(warnPtr) : null;
        if (!string.IsNullOrWhiteSpace(warn))
            _lastWarning = warn.Trim();
    }

    /// <summary>Selects a different subsong inside the console archive.</summary>
    /// <param name="index">Zero-based subsong index.</param>
    /// <returns>True when the subsong switched.</returns>
    public bool SelectSubsong(int index)
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero || _subsongCount <= 1) return false;
            LoadSubsongLocked(index);
            return true;
        }
    }

    #region ILoopPolicyStream Implementation

    /// <summary>Applies the active loop policy to the running GME emulator.</summary>
    /// <param name="config">Loop policy configuration.</param>
    public void ApplyLoopPolicy(LoopPolicyConfig config)
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero) return;
            ApplyLoopPolicyLocked(config);
        }
    }

    void ApplyLoopPolicyLocked(LoopPolicyConfig config)
    {
        _loopController.ApplyPolicy(config);
        int defaultFadeMs = _fadeLengthMs > 0 ? _fadeLengthMs : 4000;

        switch (config.Mode)
        {
            case LoopPolicyMode.Infinite when NaturallyLoops:
                _fadeStartMs = -1;
                GmeNative.gme_ignore_silence(_emu, 1);
                GmeNative.gme_set_fade(_emu, -1);
                break;

            case LoopPolicyMode.SmartFadeOut when NaturallyLoops:
            {
                GmeNative.gme_ignore_silence(_emu, 0);
                int fadeMs = config.PreferEmbeddedFade && _fadeLengthMs > 0
                    ? _fadeLengthMs
                    : Math.Clamp(config.FadeOutSeconds, 1, 15) * 1000;
                int maxMs = Math.Clamp(config.MaxDurationSeconds, 10, 1800) * 1000;

                int targetMs;
                if (_loopLengthMs > 0)
                {
                    int intro = Math.Max(0, _introLengthMs);
                    long desired = intro + (long)_loopLengthMs * Math.Max(1, config.TargetLoops);
                    targetMs = (int)Math.Min(desired, maxMs);
                }
                else if (_lengthMs > 0)
                {
                    targetMs = Math.Max(1000, _lengthMs - fadeMs);
                }
                else
                {
                    targetMs = Math.Min(_playLengthMs, maxMs);
                }

                _fadeStartMs = Math.Max(1000, targetMs);
                GmeNative.gme_set_fade_msecs(_emu, _fadeStartMs, fadeMs);
                _duration = TimeSpan.FromMilliseconds(_fadeStartMs + fadeMs);
                break;
            }

            default: // PlayOnce (default for offline scans and single-pass playback)
            {
                GmeNative.gme_ignore_silence(_emu, 0);
                int onceMs = _lengthMs > 0
                    ? _lengthMs
                    : (_loopLengthMs > 0 ? Math.Max(0, _introLengthMs) + _loopLengthMs : _playLengthMs);
                int fadeMs = Math.Min(defaultFadeMs, Math.Max(1000, onceMs / 4));
                _fadeStartMs = Math.Max(1000, onceMs - fadeMs);
                GmeNative.gme_set_fade_msecs(_emu, _fadeStartMs, fadeMs);
                _duration = TimeSpan.FromMilliseconds(Math.Max(5000, onceMs));
                break;
            }
        }
    }

    #endregion

    #region Audio Streaming & Seek

    /// <summary>Renders 48 kHz stereo float PCM and populates isolated 8-voice Corrscope buffers when multi-channel is active.</summary>
    /// <param name="buffer">Destination interleaved stereo float buffer.</param>
    /// <param name="offset">Start index in <paramref name="buffer"/>.</param>
    /// <param name="count">Number of stereo float samples requested.</param>
    /// <returns>Number of stereo float samples written.</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero || _ended) return 0;
            if (GmeNative.gme_track_ended(_emu) != 0)
            {
                _ended = true;
                return 0;
            }

            count &= ~1;
            int frames = count / 2;
            if (frames <= 0) return 0;

            if (_isMultiChannel)
            {
                int multiCount = frames * (MaxMultiChannelVoices * 2);
                if (_scratch.Length < multiCount) _scratch = new short[multiCount];
                IntPtr err = GmeNative.gme_play(_emu, multiCount, _scratch);
                if (err != IntPtr.Zero)
                {
                    CaptureWarningLocked();
                    _ended = true;
                    return 0;
                }

                Span<double> sumSqL = stackalloc double[MaxMultiChannelVoices];
                Span<double> sumSqR = stackalloc double[MaxMultiChannelVoices];
                int trackedVoices = Math.Min(_voiceCount, MaxMultiChannelVoices);
                int requiredMonoScratch = trackedVoices * frames;
                if (_voiceMonoScratch.Length < requiredMonoScratch)
                    _voiceMonoScratch = new float[requiredMonoScratch];

                for (int f = 0; f < frames; f++)
                {
                    int frameBase = f * 16;
                    float mixL = 0f;
                    float mixR = 0f;

                    for (int v = 0; v < MaxMultiChannelVoices; v++)
                    {
                        float vL = _scratch[frameBase + v * 2] / 32768f;
                        float vR = _scratch[frameBase + v * 2 + 1] / 32768f;
                        mixL += vL;
                        mixR += vR;

                        if (v < trackedVoices)
                        {
                            _voiceMonoScratch[v * frames + f] = (vL + vR) * 0.5f;
                            sumSqL[v] += vL * vL;
                            sumSqR[v] += vR * vR;
                        }
                    }

                    buffer[offset + f * 2] = Math.Clamp(mixL, -1f, 1f);
                    buffer[offset + f * 2 + 1] = Math.Clamp(mixR, -1f, 1f);
                }

                for (int v = 0; v < trackedVoices; v++)
                {
                    _channelMixer.WriteChannelBlock(v, _voiceMonoScratch.AsSpan(v * frames, frames));
                    _channelMixer.UpdateChannelVu(
                        v,
                        Math.Clamp((float)Math.Sqrt(sumSqL[v] / frames) * 2.4f, 0f, 1f),
                        Math.Clamp((float)Math.Sqrt(sumSqR[v] / frames) * 2.4f, 0f, 1f));
                }
            }
            else
            {
                if (_scratch.Length < count) _scratch = new short[count];
                IntPtr err = GmeNative.gme_play(_emu, count, _scratch);
                if (err != IntPtr.Zero)
                {
                    CaptureWarningLocked();
                    _ended = true;
                    return 0;
                }

                for (int i = 0; i < count; i++)
                    buffer[offset + i] = _scratch[i] / 32768f;
            }

            return count;
        }
    }

    /// <summary>Seeks playback to the requested millisecond position.</summary>
    /// <param name="position">Target playback timestamp.</param>
    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero) return;
            int targetMs = (int)Math.Clamp(position.TotalMilliseconds, 0, _duration.TotalMilliseconds);
            GmeNative.gme_seek(_emu, targetMs);
            _channelMixer.ClearScopes();
            _loopController.ResetOnSeek(TimeSpan.FromMilliseconds(targetMs));
            _ended = false;
        }
    }

    #endregion

    #region IChipChannelStream & Legacy Channel Controls

    /// <summary>Returns live hardware voice states and stereo VU meters for every emulated chip voice.</summary>
    /// <returns>Ordered list of hardware voice descriptors.</returns>
    public IReadOnlyList<ChipChannelInfo> GetChipChannels()
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero || _voiceCount <= 0) return [];
            ChipChannelInfo[] result = new ChipChannelInfo[_voiceCount];
            for (int i = 0; i < _voiceCount; i++)
            {
                bool audible = _channelMixer.IsAudible(i);
                float vuL = 0f;
                float vuR = 0f;
                if (audible && _isMultiChannel && i < MaxMultiChannelVoices)
                    _channelMixer.GetChannelVu(i, out vuL, out vuR);

                result[i] = new ChipChannelInfo(
                    Index: i,
                    Name: _voiceNames[i],
                    Group: _systemName,
                    HardwareBadge: _isMultiChannel ? "Scope" : _formatKey.ToUpperInvariant(),
                    Muted: !audible,
                    Soloed: _channelMixer.IsSoloed(i),
                    VuLeft: vuL,
                    VuRight: vuR);
            }
            return result;
        }
    }

    /// <summary>Mutes or unmutes a single hardware chip voice.</summary>
    /// <param name="channelIndex">Zero-based hardware voice index.</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public void SetChipChannelMute(int channelIndex, bool muted)
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero || !_channelMixer.SetMute(channelIndex, muted)) return;
            GmeNative.gme_mute_voices(_emu, _channelMixer.GetHardwareMuteMask());
        }
    }

    /// <summary>Toggles solo isolation on a single hardware voice.</summary>
    /// <param name="channelIndex">Zero-based hardware voice index.</param>
    public void ToggleChipChannelSolo(int channelIndex) => SoloChannel(channelIndex);

    /// <summary>Inverts the mute state of all hardware voices.</summary>
    public void InvertChipChannelMute() => InvertChannelMutes();

    /// <summary>Unmutes every hardware voice.</summary>
    public void ResetChipChannelMutes() => UnmuteAllChannels();

    /// <summary>Copies the latest mono waveform samples for a specific isolated chip voice without consuming the ring buffer.</summary>
    /// <param name="channelIndex">Zero-based hardware voice index.</param>
    /// <param name="destination">Target span receiving recent mono PCM samples.</param>
    /// <returns>Number of samples copied.</returns>
    public int CopyChannelScope(int channelIndex, Span<float> destination) =>
        _isMultiChannel ? _channelMixer.CopyChannelScope(channelIndex, destination) : 0;

    /// <summary>Toggles mute state on one hardware voice.</summary>
    /// <param name="channel">Zero-based hardware voice index.</param>
    /// <returns>True when updated.</returns>
    public bool ToggleChannelMute(int channel)
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero || !_channelMixer.ToggleMute(channel)) return false;
            GmeNative.gme_mute_voices(_emu, _channelMixer.GetHardwareMuteMask());
            return true;
        }
    }

    /// <summary>Solos or unsolos one hardware voice.</summary>
    /// <param name="channel">Zero-based hardware voice index.</param>
    /// <returns>True when updated.</returns>
    public bool SoloChannel(int channel)
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero || !_channelMixer.ToggleSolo(channel)) return false;
            GmeNative.gme_mute_voices(_emu, _channelMixer.GetHardwareMuteMask());
            return true;
        }
    }

    /// <summary>Inverts the mute state across every hardware voice.</summary>
    /// <returns>True when updated.</returns>
    public bool InvertChannelMutes()
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero || !_channelMixer.InvertMutes()) return false;
            GmeNative.gme_mute_voices(_emu, _channelMixer.GetHardwareMuteMask());
            return true;
        }
    }

    /// <summary>Applies a mute predicate across all hardware voices.</summary>
    /// <param name="shouldMute">Predicate receiving voice index and total voice count.</param>
    /// <returns>True when updated.</returns>
    public bool SetChannelMuteMask(Func<int, int, bool> shouldMute)
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero || !_channelMixer.SetMuteMask(shouldMute)) return false;
            GmeNative.gme_mute_voices(_emu, _channelMixer.GetHardwareMuteMask());
            return true;
        }
    }

    /// <summary>Unmutes all hardware voices.</summary>
    public void UnmuteAllChannels()
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero) return;
            _channelMixer.ResetMutes();
            GmeNative.gme_mute_voices(_emu, 0);
        }
    }

    #endregion

    #region IChipHardwareOptions Implementation

    /// <summary>Stable hardware persistence scope key for Game_Music_Emu preferences.</summary>
    public string HardwareScopeKey => "gme";

    /// <summary>Returns one-click console acoustic presets (Console CRT TV, Game Boy Pocket, Dry Studio).</summary>
    /// <returns>Ordered list of GME hardware presets.</returns>
    public IReadOnlyList<HardwarePresetSpec> GetHardwarePresets()
    {
        Dictionary<string, string> crtTv = new()
        {
            ["equalizer_preset"] = "nes_tv",
            ["accuracy"] = "true"
        };
        Dictionary<string, string> gbPocket = new()
        {
            ["equalizer_preset"] = "gb_speaker",
            ["accuracy"] = "true"
        };
        Dictionary<string, string> dryStudio = new()
        {
            ["equalizer_preset"] = "studio",
            ["accuracy"] = "true"
        };

        if (_isSnes)
        {
            crtTv["disable_echo"] = "false";
            dryStudio["disable_echo"] = "true";
        }
        if (_isMultiChannel)
        {
            crtTv["stereo_depth"] = "0.25";
            gbPocket["stereo_depth"] = "0.00";
            dryStudio["stereo_depth"] = "0.50";
        }

        return
        [
            new HardwarePresetSpec(
                Id: "console_tv",
                Label: "Console CRT TV",
                Description: "Warm CRT television roll-off with high-accuracy filtering and authentic console echo.",
                Values: crtTv),
            new HardwarePresetSpec(
                Id: "gb_pocket",
                Label: "Game Boy Pocket",
                Description: "Compact handheld piezo speaker curve with tight mono-centered image.",
                Values: gbPocket),
            new HardwarePresetSpec(
                Id: "dry_studio",
                Label: "Dry Studio (No Echo/Flat)",
                Description: "Flat studio monitoring response with SNES FIR echo bypassed and open stereo depth.",
                Values: dryStudio)
        ];
    }

    /// <summary>Returns console hardware emulation controls supported by the active GME format.</summary>
    /// <returns>Ordered hardware option specifications.</returns>
    public IReadOnlyList<HardwareOptionSpec> GetHardwareOptions()
    {
        lock (_sync)
        {
            List<HardwareOptionSpec> options = [];

            if (_isSnes)
            {
                options.Add(new HardwareOptionSpec(
                    Id: "disable_echo",
                    Label: "Disable SNES FIR Echo",
                    Description: "Bypasses the Sony S-DSP 8-tap hardware FIR echo/reverb buffer so raw dry SNES samples can be auditioned.",
                    Group: "Chip",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _disableEcho ? "true" : "false"));
            }

            options.Add(new HardwareOptionSpec(
                Id: "accuracy",
                Label: "High-Accuracy Chip Emulation",
                Description: "Enables higher-accuracy hardware filtering and interpolation inside libgme.",
                Group: "Chip",
                Unit: "",
                Kind: HardwareOptionKind.Toggle,
                CurrentValue: _highAccuracy ? "true" : "false"));

            if (_isMultiChannel)
            {
                options.Add(new HardwareOptionSpec(
                    Id: "stereo_depth",
                    Label: "Chip Stereo Depth",
                    Description: "Spreads mono console voices across the stereo field (0.0 Mono to 1.0 Wide).",
                    Group: "Stereo",
                    Unit: "",
                    Kind: HardwareOptionKind.Range,
                    Min: 0.0,
                    Max: 1.0,
                    Step: 0.05,
                    CurrentValue: _stereoDepth.ToString("0.00", CultureInfo.InvariantCulture)));
            }

            options.Add(new HardwareOptionSpec(
                Id: "equalizer_preset",
                Label: "Console Speaker EQ",
                Description: "Shapes treble roll-off and bass cutoff to match original hardware speakers or studio flat response.",
                Group: "Filter",
                Unit: "",
                Kind: HardwareOptionKind.Choice,
                Choices:
                [
                    new("default", "Emulator Default"),
                    new("studio", "Raw Studio Flat"),
                    new("nes_tv", "NES / Famicom CRT TV"),
                    new("gb_speaker", "Game Boy Pocket Speaker"),
                    new("crisp", "Crisp Chiptune")
                ],
                CurrentValue: _eqPreset));

            options.Add(new HardwareOptionSpec(
                Id: "tempo",
                Label: "Hardware Clock Tempo",
                Description: "Scales the emulated chip playback rate from 0.5x to 2.0x.",
                Group: "Clock",
                Unit: "x",
                Kind: HardwareOptionKind.Range,
                Min: 0.5,
                Max: 2.0,
                Step: 0.05,
                CurrentValue: _tempo.ToString("0.00", CultureInfo.InvariantCulture),
                PersistPreference: false));

            return options;
        }
    }

    /// <summary>Applies a hardware option update directly to the running GME emulator.</summary>
    /// <param name="optionId">Hardware option identifier.</param>
    /// <param name="value">Invariant string value.</param>
    /// <returns>True if applied successfully.</returns>
    public bool ApplyHardwareOption(string optionId, string value)
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero) return false;
            switch (optionId)
            {
                case "disable_echo":
                    if (!bool.TryParse(value, out bool disEcho)) return false;
                    GmeNative.gme_disable_echo(_emu, disEcho ? 1 : 0);
                    _disableEcho = disEcho;
                    return true;

                case "accuracy":
                    if (!bool.TryParse(value, out bool acc)) return false;
                    GmeNative.gme_enable_accuracy(_emu, acc ? 1 : 0);
                    _highAccuracy = acc;
                    return true;

                case "stereo_depth":
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double depth)) return false;
                    depth = Math.Clamp(depth, 0.0, 1.0);
                    GmeNative.gme_set_stereo_depth(_emu, depth);
                    _stereoDepth = depth;
                    return true;

                case "equalizer_preset":
                {
                    GmeNative.GmeEqualizer eq = _defaultEqualizer;
                    switch (value)
                    {
                        case "default":
                            break;
                        case "studio":
                            eq.Treble = 0.0;
                            eq.Bass = 15.0;
                            break;
                        case "nes_tv":
                            eq.Treble = -8.0;
                            eq.Bass = 80.0;
                            break;
                        case "gb_speaker":
                            eq.Treble = -12.0;
                            eq.Bass = 400.0;
                            break;
                        case "crisp":
                            eq.Treble = 3.0;
                            eq.Bass = 40.0;
                            break;
                        default:
                            return false;
                    }
                    GmeNative.gme_set_equalizer(_emu, ref eq);
                    _eqPreset = value;
                    return true;
                }

                case "tempo":
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double tempo)) return false;
                    tempo = Math.Clamp(tempo, 0.5, 2.0);
                    GmeNative.gme_set_tempo(_emu, tempo);
                    _tempo = tempo;
                    return true;

                default:
                    return false;
            }
        }
    }

    #endregion

    #region IRichCultureMetadata & IMathWaveTelemetry Implementations

    /// <summary>Returns rich console metadata including copyright, dumper, M3U subsongs, loop structure, and warnings.</summary>
    /// <returns>Immutable rich culture snapshot.</returns>
    public RichCultureSnapshot GetCultureMetadata()
    {
        lock (_sync)
        {
            CaptureWarningLocked();

            List<CultureField> fields =
            [
                new("Decoder Engine", "libgme", "Engine"),
                new("System", _systemName, "Hardware"),
                new("Voices", _voiceCount.ToString(CultureInfo.InvariantCulture), "Hardware"),
                new("Isolated Scope", _isMultiChannel ? "8-Voice Multi-Channel PCM" : "Stereo Master Mix", "Hardware"),
                new("Subsongs", _subsongCount.ToString(CultureInfo.InvariantCulture), "Structure")
            ];

            if (!string.IsNullOrWhiteSpace(_gameTitle))
                fields.Add(new CultureField("Game", _gameTitle, "Release"));
            if (!string.IsNullOrWhiteSpace(_copyright))
                fields.Add(new CultureField("Copyright", _copyright, "Release"));
            if (!string.IsNullOrWhiteSpace(_dumper))
                fields.Add(new CultureField("Dumper", _dumper, "Preservation"));
            if (_hasSidecarM3u)
                fields.Add(new CultureField("Playlist", "Sidecar .m3u loaded", "Preservation"));
            if (_introLengthMs > 0)
                fields.Add(new CultureField("Intro Length", TimeSpan.FromMilliseconds(_introLengthMs).ToString(@"m\:ss\.fff", CultureInfo.InvariantCulture), "Loop"));
            if (_loopLengthMs > 0)
                fields.Add(new CultureField("Loop Length", TimeSpan.FromMilliseconds(_loopLengthMs).ToString(@"m\:ss\.fff", CultureInfo.InvariantCulture), "Loop"));
            if (_fadeLengthMs > 0)
                fields.Add(new CultureField("Embedded Fade", $"{_fadeLengthMs} ms", "Loop"));

            List<CultureSection> sections = [];
            if (!string.IsNullOrWhiteSpace(_rawComment))
                sections.Add(new CultureSection("Header Comment", CultureSectionKind.Preformatted, _rawComment));
            if (_voiceNames.Length > 0)
                sections.Add(new CultureSection($"Hardware Voices ({_voiceNames.Length})", CultureSectionKind.List, Lines: _voiceNames));

            List<TrackSectionMarker> markers = [];
            if (_introLengthMs > 0)
                markers.Add(new TrackSectionMarker(TimeSpan.FromMilliseconds(_introLengthMs), "Loop Start"));
            if (_fadeStartMs > 0)
                markers.Add(new TrackSectionMarker(TimeSpan.FromMilliseconds(_fadeStartMs), "Fade Start"));

            List<string> warnings = [];
            if (!string.IsNullOrWhiteSpace(_lastWarning))
                warnings.Add(_lastWarning);

            const int pcmBytesPerSec = AppConstants.MasterSampleRate * AppConstants.MasterChannels * 2;
            var compression = new CompressionStats(_originalFileBytes, _originalFileBytes, _duration, pcmBytesPerSec);
            string title = !string.IsNullOrWhiteSpace(_songTitle) ? _songTitle : _gameTitle;

            return new RichCultureSnapshot(
                FormatKey: _formatKey,
                Title: title,
                Artist: _author,
                OriginalFileBytes: _originalFileBytes,
                DecodedPcmBytesPerSecond: pcmBytesPerSec,
                Compression: compression,
                Subsongs: _subsongs,
                SectionMarkers: markers,
                DemosceneNotes: string.IsNullOrWhiteSpace(_rawComment) ? [] : _rawComment.Split(['\r', '\n']),
                Warnings: warnings,
                Fields: fields,
                Sections: sections);
        }
    }

    /// <summary>Captures live hardware voice state, mute status, isolated VU levels, and emulator settings.</summary>
    /// <returns>Telemetry snapshot or null if disposed.</returns>
    public MathWaveTelemetrySnapshot? GetMathWaveTelemetry()
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero) return null;

            List<IReadOnlyList<string>> rows = new(_voiceCount);
            for (int i = 0; i < _voiceCount; i++)
            {
                bool audible = _channelMixer.IsAudible(i);
                string vuText;
                bool isTrRow = Localization.LocManager.Current == "tr";
                if (_isMultiChannel && i < MaxMultiChannelVoices)
                {
                    _channelMixer.GetChannelVu(i, out float vuL, out float vuR);
                    vuText = audible ? $"{(int)(vuL * 100):D2}% / {(int)(vuR * 100):D2}%" : "00% / 00%";
                }
                else
                {
                    vuText = audible ? (isTrRow ? "Aktif" : "Active") : (isTrRow ? "Kapalı" : "Muted");
                }
                rows.Add(
                [
                    $"{i + 1:D2}",
                    _voiceNames[i],
                    audible ? (isTrRow ? "AÇIK" : "ON") : (isTrRow ? "SESSİZ" : "MUTE"),
                    vuText,
                    _isMultiChannel && i < MaxMultiChannelVoices
                        ? (isTrRow ? "İzole PCM" : "Isolated PCM")
                        : (isTrRow ? "Çip Miksi" : "Chip Mix")
                ]);
            }

            string echoText = _isSnes ? (_disableEcho ? " | Echo OFF" : " | Echo ON") : string.Empty;
            string subtitle = $"{_systemName} | Track {_currentSubsong + 1}/{_subsongCount} | Tempo {_tempo:0.00}x | EQ {_eqPreset}{echoText}";
            bool isTr = Localization.LocManager.Current == "tr";
            var table = new LiveTelemetryTable(
                Subtitle: subtitle,
                Columns: isTr ? ["#", "Donanım Kanalı", "Durum", "VU L/R", "Veri Yolu"] : ["#", "Hardware Voice", "State", "VU L/R", "Bus"],
                Rows: rows);

            return new MathWaveTelemetrySnapshot($"{_systemName} · {_voiceCount} CH", table);
        }
    }

    #endregion

    void ReleaseNativeHandle()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_emu != IntPtr.Zero)
            {
                GmeNative.gme_delete(_emu);
                _emu = IntPtr.Zero;
            }
        }
    }

    /// <summary>Releases the native libgme emulator handle.</summary>
    public void Dispose()
    {
        ReleaseNativeHandle();
        GC.SuppressFinalize(this);
    }
}
