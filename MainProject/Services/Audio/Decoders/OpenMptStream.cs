using System.Globalization;
using System.Runtime.InteropServices;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>P/Invoke bindings for libopenmpt.dll (Keygen/Tracker formats: .xm, .it, .s3m, .mod, .mo3, .mtm, .fc13, .fc14, etc.).</summary>
internal static class OpenMptNative
{
    const string Dll = "libopenmpt";

    public const int RenderMasterGainMillibel = 1;
    public const int RenderStereoSeparationPercent = 2;
    public const int RenderInterpolationFilterLength = 3;
    public const int RenderVolumeRampingStrength = 4;

    public const int CommandNote = 0;
    public const int CommandInstrument = 1;
    public const int CommandVolumeEffect = 2;
    public const int CommandEffect = 3;
    public const int CommandVolume = 4;
    public const int CommandParameter = 5;

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_create_from_memory2(
        byte[] filedata, UIntPtr filesize,
        IntPtr logfunc, IntPtr loguser,
        IntPtr errfunc, IntPtr erruser,
        out int error, out IntPtr error_message,
        IntPtr ctls);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void openmpt_module_destroy(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern double openmpt_module_get_duration_seconds(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern double openmpt_module_get_position_seconds(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern double openmpt_module_set_position_seconds(IntPtr mod, double seconds);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern double openmpt_module_set_position_order_row(IntPtr mod, int order, int row);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern UIntPtr openmpt_module_read_interleaved_float_stereo(
        IntPtr mod, int samplerate, UIntPtr count, float[] interleaved_stereo);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_get_metadata(IntPtr mod, [MarshalAs(UnmanagedType.LPUTF8Str)] string key);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void openmpt_free_string(IntPtr str);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_num_channels(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_num_orders(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_num_patterns(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_order_pattern(IntPtr mod, int order);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_current_order(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_current_pattern(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_current_row(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_pattern_num_rows(IntPtr mod, int pattern);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_pattern_rows_per_beat(IntPtr mod, int pattern);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_pattern_rows_per_measure(IntPtr mod, int pattern);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_current_speed(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern double openmpt_module_get_current_tempo2(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern double openmpt_module_get_current_estimated_bpm(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_current_playing_channels(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern float openmpt_module_get_current_channel_vu_mono(IntPtr mod, int channel);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern float openmpt_module_get_current_channel_vu_left(IntPtr mod, int channel);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern float openmpt_module_get_current_channel_vu_right(IntPtr mod, int channel);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte openmpt_module_get_pattern_row_channel_command(
        IntPtr mod, int pattern, int row, int channel, int command);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_format_pattern_row_channel_command(
        IntPtr mod, int pattern, int row, int channel, int command);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_format_pattern_row_channel(
        IntPtr mod, int pattern, int row, int channel, UIntPtr width, int pad);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_highlight_pattern_row_channel(
        IntPtr mod, int pattern, int row, int channel, UIntPtr width, int pad);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_set_render_param(IntPtr mod, int param, int value);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_render_param(IntPtr mod, int param, out int value);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_set_repeat_count(IntPtr mod, int repeatCount);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_repeat_count(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_restart_order(IntPtr mod, int subsong);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_restart_row(IntPtr mod, int subsong);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern double openmpt_module_get_time_at_position(IntPtr mod, int order, int row);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_is_order_stop_entry(IntPtr mod, int order);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_is_order_skip_entry(IntPtr mod, int order);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_ctl_set_boolean(IntPtr mod, [MarshalAs(UnmanagedType.LPUTF8Str)] string ctl, int value);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_ctl_get_boolean(IntPtr mod, [MarshalAs(UnmanagedType.LPUTF8Str)] string ctl);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_ctl_set_floatingpoint(IntPtr mod, [MarshalAs(UnmanagedType.LPUTF8Str)] string ctl, double value);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern double openmpt_module_ctl_get_floatingpoint(IntPtr mod, [MarshalAs(UnmanagedType.LPUTF8Str)] string ctl);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_ctl_set_text(
        IntPtr mod,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string ctl,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_ctl_get_text(IntPtr mod, [MarshalAs(UnmanagedType.LPUTF8Str)] string ctl);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_num_subsongs(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_select_subsong(IntPtr mod, int subsong);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_get_subsong_name(IntPtr mod, int index);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_get_channel_name(IntPtr mod, int index);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_get_pattern_name(IntPtr mod, int index);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_get_order_name(IntPtr mod, int index);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_num_instruments(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_get_instrument_name(IntPtr mod, int index);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_num_samples(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_get_sample_name(IntPtr mod, int index);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_ext_create_from_memory(
        byte[] filedata, UIntPtr filesize,
        IntPtr logfunc, IntPtr loguser,
        IntPtr errfunc, IntPtr erruser,
        out int error, out IntPtr error_message,
        IntPtr ctls);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void openmpt_module_ext_destroy(IntPtr modExt);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_ext_get_module(IntPtr modExt);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_ext_get_interface(
        IntPtr modExt,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string interfaceId,
        ref OpenMptInteractiveInterface iface,
        UIntPtr interfaceSize);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, EntryPoint = "openmpt_module_ext_get_interface")]
    public static extern int openmpt_module_ext_get_interface2(
        IntPtr modExt,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string interfaceId,
        ref OpenMptInteractive2Interface iface,
        UIntPtr interfaceSize);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int SetChannelMuteDelegate(IntPtr modExt, int channel, int mute);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int GetChannelMuteDelegate(IntPtr modExt, int channel);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int SetInstrumentMuteDelegate(IntPtr modExt, int instrument, int mute);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int GetInstrumentMuteDelegate(IntPtr modExt, int instrument);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int PlayNoteDelegate(IntPtr modExt, int instrument, int note, double volume, double panning);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int StopNoteDelegate(IntPtr modExt, int channel);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int SetDoubleFactorDelegate(IntPtr modExt, double factor);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate double GetDoubleFactorDelegate(IntPtr modExt);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate double GetChannelPanningDelegate(IntPtr modExt, int channel);

    [StructLayout(LayoutKind.Sequential)]
    public struct OpenMptInteractiveInterface
    {
        public IntPtr set_current_speed;
        public IntPtr set_current_tempo;
        public IntPtr set_tempo_factor;
        public IntPtr get_tempo_factor;
        public IntPtr set_pitch_factor;
        public IntPtr get_pitch_factor;
        public IntPtr set_global_volume;
        public IntPtr get_global_volume;
        public IntPtr set_channel_volume;
        public IntPtr get_channel_volume;
        public IntPtr set_channel_mute_status;
        public IntPtr get_channel_mute_status;
        public IntPtr set_instrument_mute_status;
        public IntPtr get_instrument_mute_status;
        public IntPtr play_note;
        public IntPtr stop_note;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OpenMptInteractive2Interface
    {
        public IntPtr note_off;
        public IntPtr note_fade;
        public IntPtr set_channel_panning;
        public IntPtr get_channel_panning;
        public IntPtr set_note_finetune;
        public IntPtr get_note_finetune;
    }

    /// <summary>Reads and frees a UTF-8 string returned by libopenmpt.</summary>
    /// <param name="ptr">Unmanaged UTF-8 string pointer.</param>
    /// <returns>Managed string or empty when <paramref name="ptr"/> is zero.</returns>
    public static string ConsumeUtf8String(IntPtr ptr)
    {
        if (ptr == IntPtr.Zero) return string.Empty;
        try { return Marshal.PtrToStringUTF8(ptr) ?? string.Empty; }
        finally { openmpt_free_string(ptr); }
    }

    /// <summary>Reads a named metadata value from an OpenMPT module.</summary>
    /// <param name="mod">OpenMPT module pointer.</param>
    /// <param name="key">Metadata key name.</param>
    /// <returns>UTF-8 metadata value or empty string.</returns>
    public static string GetMetadataString(IntPtr mod, string key) =>
        ConsumeUtf8String(openmpt_module_get_metadata(mod, key));

    /// <summary>Formats a single tracker pattern cell into fixed 13-character notation.</summary>
    /// <param name="mod">OpenMPT module pointer.</param>
    /// <param name="pattern">Pattern index.</param>
    /// <param name="row">Row index.</param>
    /// <param name="channel">Channel index.</param>
    /// <returns>Formatted cell string.</returns>
    public static string FormatCell(IntPtr mod, int pattern, int row, int channel)
    {
        string text = ConsumeUtf8String(openmpt_module_format_pattern_row_channel(mod, pattern, row, channel, (UIntPtr)13, 1));
        return string.IsNullOrEmpty(text) ? "... .. .. ..." : text;
    }

    /// <summary>Returns the syntax-highlight mask matching <see cref="FormatCell"/>.</summary>
    /// <param name="mod">OpenMPT module pointer.</param>
    /// <param name="pattern">Pattern index.</param>
    /// <param name="row">Row index.</param>
    /// <param name="channel">Channel index.</param>
    /// <returns>Highlight character mask.</returns>
    public static string HighlightCell(IntPtr mod, int pattern, int row, int channel) =>
        ConsumeUtf8String(openmpt_module_highlight_pattern_row_channel(mod, pattern, row, channel, (UIntPtr)13, 1));
}

/// <summary>
/// Zero-latency native libopenmpt streaming decoder exposing rich culture metadata, hardware controls,
/// uncapped tracker inspection, channel/instrument mute and audition, loop policies, and live register telemetry.
/// </summary>
public sealed class OpenMptStream :
    IAudioTrackStream,
    IRichCultureMetadata,
    IChipHardwareOptions,
    IChipChannelStream,
    ILoopPolicyStream,
    IMathWaveTelemetry,
    ITrackerStream
{
    const bool IsLogEnabled = true;

    readonly object _sync = new();
    IntPtr _extModule;
    IntPtr _module;
    OpenMptNative.SetChannelMuteDelegate? _setChannelMute;
    OpenMptNative.GetChannelMuteDelegate? _getChannelMute;
    OpenMptNative.SetInstrumentMuteDelegate? _setInstrumentMute;
    OpenMptNative.GetInstrumentMuteDelegate? _getInstrumentMute;
    OpenMptNative.PlayNoteDelegate? _playNote;
    OpenMptNative.StopNoteDelegate? _stopNote;
    OpenMptNative.SetDoubleFactorDelegate? _setTempoFactor;
    OpenMptNative.GetDoubleFactorDelegate? _getTempoFactor;
    OpenMptNative.SetDoubleFactorDelegate? _setPitchFactor;
    OpenMptNative.GetDoubleFactorDelegate? _getPitchFactor;
    OpenMptNative.GetChannelPanningDelegate? _getChannelPanning;

    bool _disposed;
    bool _ended;
    int _lastAuditionChannel = -1;

    readonly string _formatKey;
    readonly long _originalFileBytes;
    readonly string _trackerType;
    readonly string _trackerShortType;
    readonly string _originalTypeLong;
    readonly string _containerLong;
    readonly string _authoringTracker;
    readonly string _artist;
    readonly string _songTitle;
    readonly string _date;
    readonly string _comments;
    readonly string[] _warnings;
    readonly string[] _channelNames;
    readonly string[] _instrumentNames;
    readonly string[] _sampleNamesOnly;
    readonly string[] _legacySampleNames;
    readonly int _channelCount;
    readonly int _patternCount;
    readonly int _subsongCount;

    TimeSpan _duration;
    int _totalOrders;
    int _currentSubsong;
    int _restartOrder;
    int _restartRow;
    bool _naturallyLoops;
    TimeSpan? _introDuration;
    TimeSpan? _loopDuration;
    TrackSectionMarker[] _sectionMarkers = [];
    TimeSpan[] _orderTimestamps = [];
    SubsongInfo[] _subsongs = [];

    // Hardware options state
    int _interpolationTaps = 8;
    bool _emulateAmiga;
    string _emulateAmigaType = "auto";
    int _stereoSeparation = 100;
    int _volumeRamping = -1;
    double _oplVolumeFactor = 1.0;

    // Loop policy controller (defaults to PlayOnce so offline scans never loop forever)
    readonly LoopPolicyController _loopController = new(AppConstants.MasterSampleRate);
    float[] _readScratch = [];

    /// <summary>Output IEEE float stereo 48 kHz wave format.</summary>
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

    /// <summary>Display name of the OpenMPT decoder and module format.</summary>
    public string DecoderName => $"libopenmpt ({_trackerType})";

    /// <summary>Reported duration of the active subsong.</summary>
    public TimeSpan Duration => _duration;

    /// <summary>Indicates random-access seeking is supported.</summary>
    public bool CanSeek => true;

    /// <summary>True once playback has reached end-of-stream or loop-policy termination.</summary>
    public bool IsEnded => _ended;

    /// <summary>Embedded song comment or message text when present.</summary>
    public string? EmbeddedComment => string.IsNullOrWhiteSpace(_comments) ? null : _comments;

    /// <summary>Number of selectable subsongs in this module.</summary>
    public int SubsongCount => _subsongCount;

    /// <summary>Zero-based index of the active subsong.</summary>
    public int CurrentSubsong => _currentSubsong;

    /// <summary>Current playback position inside the module.</summary>
    public TimeSpan Position
    {
        get
        {
            lock (_sync)
            {
                if (_disposed || _module == IntPtr.Zero) return TimeSpan.Zero;
                double sec = OpenMptNative.openmpt_module_get_position_seconds(_module);
                return TimeSpan.FromSeconds(Math.Max(0, sec));
            }
        }
    }

    #region Loop Policy Properties

    /// <summary>True when the module contains a loop restart point or backward order jump.</summary>
    public bool NaturallyLoops => _naturallyLoops;

    /// <summary>Non-repeating intro length preceding the loop section, if known.</summary>
    public TimeSpan? IntroDuration => _introDuration;

    /// <summary>Duration of one repeating loop body, if known.</summary>
    public TimeSpan? LoopDuration => _loopDuration;

    /// <summary>Embedded fade-out duration (not stored in tracker headers).</summary>
    public TimeSpan? EmbeddedFadeDuration => null;

    /// <summary>Number of complete loop cycles elapsed during playback.</summary>
    public int CompletedLoops => _loopController.CompletedLoops;

    /// <summary>True while executing the smart fade-out tail.</summary>
    public bool IsFadingOut => _loopController.IsFadingOut;

    /// <summary>Currently active loop policy mode.</summary>
    public LoopPolicyMode ActiveLoopPolicy => _loopController.ActiveLoopPolicy;

    /// <summary>True once the loop policy has finished and terminated playback.</summary>
    public bool HasReachedPolicyEnd => _loopController.HasReachedPolicyEnd;

    /// <summary>Localized human-readable loop status badge.</summary>
    public string LoopStatusBadge => _loopController.LoopStatusBadge;

    #endregion

    #region Chip Channel & Tracker Capability Properties

    /// <summary>Current number of active hardware or NNA playing channels.</summary>
    public int ActiveVoiceCount
    {
        get
        {
            lock (_sync)
            {
                if (_disposed || _module == IntPtr.Zero) return 0;
                return Math.Max(0, OpenMptNative.openmpt_module_get_current_playing_channels(_module));
            }
        }
    }

    /// <summary>libopenmpt does not render isolated per-channel PCM buffers.</summary>
    public bool SupportsPerChannelScope => false;

    /// <summary>Master sample rate reported for scope callers.</summary>
    public int ScopeSampleRate => AppConstants.MasterSampleRate;

    /// <summary>True when the interactive extension supports muting individual instruments.</summary>
    public bool SupportsInstrumentMute => _extModule != IntPtr.Zero && _setInstrumentMute is not null;

    /// <summary>True when the interactive extension supports triggering audition notes.</summary>
    public bool SupportsAudition => _extModule != IntPtr.Zero && _playNote is not null;

    #endregion

    /// <summary>Opens a tracker module from disk using libopenmpt and initializes all metadata and capability state.</summary>
    /// <param name="filePath">Absolute path to the tracker module file.</param>
    public OpenMptStream(string filePath)
    {
        byte[] data = AudioDecoderFactory.ReadTrackBytesResilient(filePath);
        _originalFileBytes = data.Length;
        string extKey = Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant();

        try
        {
            _extModule = OpenMptNative.openmpt_module_ext_create_from_memory(
                data, (UIntPtr)data.Length,
                IntPtr.Zero, IntPtr.Zero,
                IntPtr.Zero, IntPtr.Zero,
                out _, out IntPtr extErrMsg, IntPtr.Zero);
            if (extErrMsg != IntPtr.Zero) OpenMptNative.openmpt_free_string(extErrMsg);
            if (_extModule != IntPtr.Zero)
            {
                _module = OpenMptNative.openmpt_module_ext_get_module(_extModule);
                BindInteractiveInterfaces(_extModule);
            }
        }
        catch (Exception ex)
        {
            Log($"libopenmpt ext interface fallback for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            if (_extModule != IntPtr.Zero) OpenMptNative.openmpt_module_ext_destroy(_extModule);
            _extModule = IntPtr.Zero;
            _module = IntPtr.Zero;
        }

        if (_module == IntPtr.Zero)
        {
            _module = OpenMptNative.openmpt_module_create_from_memory2(
                data, (UIntPtr)data.Length,
                IntPtr.Zero, IntPtr.Zero,
                IntPtr.Zero, IntPtr.Zero,
                out int err, out IntPtr errMsg, IntPtr.Zero);

            if (_module == IntPtr.Zero)
            {
                string msg = errMsg != IntPtr.Zero ? Marshal.PtrToStringUTF8(errMsg) ?? $"error {err}" : $"error {err}";
                if (errMsg != IntPtr.Zero) OpenMptNative.openmpt_free_string(errMsg);
                throw new InvalidDataException($"libopenmpt failed to open '{Path.GetFileName(filePath)}': {msg}");
            }
            if (errMsg != IntPtr.Zero) OpenMptNative.openmpt_free_string(errMsg);
        }

        try
        {
            // Apply verified render parameters: param 3 = INTERPOLATIONFILTER_LENGTH, param 2 = STEREOSEPARATION_PERCENT, param 4 = VOLUMERAMPING_STRENGTH
            _interpolationTaps = Settings.TrackerInterpolation.Value is 1 or 2 or 4 or 8 ? Settings.TrackerInterpolation.Value : 8;
            OpenMptNative.openmpt_module_set_render_param(_module, OpenMptNative.RenderInterpolationFilterLength, _interpolationTaps);
            OpenMptNative.openmpt_module_set_render_param(_module, OpenMptNative.RenderStereoSeparationPercent, _stereoSeparation);
            OpenMptNative.openmpt_module_set_render_param(_module, OpenMptNative.RenderVolumeRampingStrength, _volumeRamping);
            _emulateAmiga = OpenMptNative.openmpt_module_ctl_get_boolean(_module, "render.resampler.emulate_amiga") != 0;
            string amigaType = OpenMptNative.ConsumeUtf8String(OpenMptNative.openmpt_module_ctl_get_text(_module, "render.resampler.emulate_amiga_type"));
            _emulateAmigaType = string.IsNullOrWhiteSpace(amigaType) ? "auto" : amigaType;
            double oplVol = OpenMptNative.openmpt_module_ctl_get_floatingpoint(_module, "render.opl.volume_factor");
            _oplVolumeFactor = double.IsFinite(oplVol) && oplVol >= 0 ? oplVol : 1.0;

            // Read all 13 verified metadata keys
            _trackerShortType = OpenMptNative.GetMetadataString(_module, "type");
            _trackerType = OpenMptNative.GetMetadataString(_module, "type_long");
            if (string.IsNullOrWhiteSpace(_trackerType))
                _trackerType = _trackerShortType.ToUpperInvariant();
            _formatKey = !string.IsNullOrWhiteSpace(extKey) ? extKey : _trackerShortType.ToLowerInvariant();
            _originalTypeLong = OpenMptNative.GetMetadataString(_module, "originaltype_long");
            if (string.IsNullOrWhiteSpace(_originalTypeLong))
                _originalTypeLong = OpenMptNative.GetMetadataString(_module, "originaltype");
            _containerLong = OpenMptNative.GetMetadataString(_module, "container_long");
            if (string.IsNullOrWhiteSpace(_containerLong))
                _containerLong = OpenMptNative.GetMetadataString(_module, "container");
            _authoringTracker = OpenMptNative.GetMetadataString(_module, "tracker");
            _artist = OpenMptNative.GetMetadataString(_module, "artist");
            _songTitle = OpenMptNative.GetMetadataString(_module, "title");
            _date = OpenMptNative.GetMetadataString(_module, "date");
            _comments = OpenMptNative.GetMetadataString(_module, "message_raw");
            if (string.IsNullOrWhiteSpace(_comments))
                _comments = OpenMptNative.GetMetadataString(_module, "message");
            string rawWarnings = OpenMptNative.GetMetadataString(_module, "warnings");
            _warnings = string.IsNullOrWhiteSpace(rawWarnings)
                ? []
                : rawWarnings.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            _channelCount = Math.Max(1, OpenMptNative.openmpt_module_get_num_channels(_module));
            _patternCount = Math.Max(0, OpenMptNative.openmpt_module_get_num_patterns(_module));
            _subsongCount = Math.Max(1, OpenMptNative.openmpt_module_get_num_subsongs(_module));
            _currentSubsong = 0;

            _channelNames = ReadChannelNames(_module, _channelCount);
            _instrumentNames = ReadIndexedNames(_module, OpenMptNative.openmpt_module_get_num_instruments(_module), isInstrument: true);
            _sampleNamesOnly = ReadIndexedNames(_module, OpenMptNative.openmpt_module_get_num_samples(_module), isInstrument: false);
            _legacySampleNames = BuildLegacySampleNameList(_instrumentNames, _sampleNamesOnly);

            RefreshSubsongMetadataLocked();

            // Default to PlayOnce so offline scans (waveform/loudness/export) always terminate cleanly
            ApplyLoopPolicyLocked(new LoopPolicyConfig(LoopPolicyMode.PlayOnce));
        }
        catch
        {
            ReleaseNativeHandles();
            throw;
        }
    }

    /// <summary>Finalizer ensuring unmanaged libopenmpt handles are freed if <see cref="Dispose"/> was not called.</summary>
    ~OpenMptStream() => ReleaseNativeHandles();

    void BindInteractiveInterfaces(IntPtr extMod)
    {
        var iface = new OpenMptNative.OpenMptInteractiveInterface();
        if (OpenMptNative.openmpt_module_ext_get_interface(extMod, "interactive", ref iface, (UIntPtr)Marshal.SizeOf<OpenMptNative.OpenMptInteractiveInterface>()) != 0)
        {
            if (iface.set_channel_mute_status != IntPtr.Zero)
                _setChannelMute = Marshal.GetDelegateForFunctionPointer<OpenMptNative.SetChannelMuteDelegate>(iface.set_channel_mute_status);
            if (iface.get_channel_mute_status != IntPtr.Zero)
                _getChannelMute = Marshal.GetDelegateForFunctionPointer<OpenMptNative.GetChannelMuteDelegate>(iface.get_channel_mute_status);
            if (iface.set_instrument_mute_status != IntPtr.Zero)
                _setInstrumentMute = Marshal.GetDelegateForFunctionPointer<OpenMptNative.SetInstrumentMuteDelegate>(iface.set_instrument_mute_status);
            if (iface.get_instrument_mute_status != IntPtr.Zero)
                _getInstrumentMute = Marshal.GetDelegateForFunctionPointer<OpenMptNative.GetInstrumentMuteDelegate>(iface.get_instrument_mute_status);
            if (iface.play_note != IntPtr.Zero)
                _playNote = Marshal.GetDelegateForFunctionPointer<OpenMptNative.PlayNoteDelegate>(iface.play_note);
            if (iface.stop_note != IntPtr.Zero)
                _stopNote = Marshal.GetDelegateForFunctionPointer<OpenMptNative.StopNoteDelegate>(iface.stop_note);
            if (iface.set_tempo_factor != IntPtr.Zero)
                _setTempoFactor = Marshal.GetDelegateForFunctionPointer<OpenMptNative.SetDoubleFactorDelegate>(iface.set_tempo_factor);
            if (iface.get_tempo_factor != IntPtr.Zero)
                _getTempoFactor = Marshal.GetDelegateForFunctionPointer<OpenMptNative.GetDoubleFactorDelegate>(iface.get_tempo_factor);
            if (iface.set_pitch_factor != IntPtr.Zero)
                _setPitchFactor = Marshal.GetDelegateForFunctionPointer<OpenMptNative.SetDoubleFactorDelegate>(iface.set_pitch_factor);
            if (iface.get_pitch_factor != IntPtr.Zero)
                _getPitchFactor = Marshal.GetDelegateForFunctionPointer<OpenMptNative.GetDoubleFactorDelegate>(iface.get_pitch_factor);
        }

        var iface2 = new OpenMptNative.OpenMptInteractive2Interface();
        if (OpenMptNative.openmpt_module_ext_get_interface2(extMod, "interactive2", ref iface2, (UIntPtr)Marshal.SizeOf<OpenMptNative.OpenMptInteractive2Interface>()) != 0)
        {
            if (iface2.get_channel_panning != IntPtr.Zero)
                _getChannelPanning = Marshal.GetDelegateForFunctionPointer<OpenMptNative.GetChannelPanningDelegate>(iface2.get_channel_panning);
        }
    }

    static string[] ReadChannelNames(IntPtr mod, int count)
    {
        string[] names = new string[count];
        for (int i = 0; i < count; i++)
        {
            string raw = OpenMptNative.ConsumeUtf8String(OpenMptNative.openmpt_module_get_channel_name(mod, i)).Trim();
            names[i] = string.IsNullOrWhiteSpace(raw) ? $"Ch {i + 1:D2}" : raw;
        }
        return names;
    }

    static string[] ReadIndexedNames(IntPtr mod, int count, bool isInstrument)
    {
        if (count <= 0) return [];
        string[] raw = new string[count];
        int firstNonEmpty = -1;
        int lastNonEmpty = -1;
        for (int i = 0; i < count; i++)
        {
            IntPtr ptr = isInstrument
                ? OpenMptNative.openmpt_module_get_instrument_name(mod, i)
                : OpenMptNative.openmpt_module_get_sample_name(mod, i);
            string s = OpenMptNative.ConsumeUtf8String(ptr).TrimEnd();
            raw[i] = s;
            if (!string.IsNullOrWhiteSpace(s))
            {
                if (firstNonEmpty < 0) firstNonEmpty = i;
                lastNonEmpty = i;
            }
        }

        if (firstNonEmpty < 0) return [];

        // Preserve empty spacer rows inside the populated range so vertical ASCII banners stay aligned
        List<string> lines = new(lastNonEmpty - firstNonEmpty + 1);
        for (int i = firstNonEmpty; i <= lastNonEmpty; i++)
            lines.Add($"{i + 1:D2}  {raw[i]}");
        return [.. lines];
    }

    static string[] BuildLegacySampleNameList(string[] instruments, string[] samples)
    {
        if (instruments.Length == 0) return samples;
        if (samples.Length == 0) return instruments;
        List<string> merged = new(instruments.Length + samples.Length + 1);
        merged.AddRange(instruments);
        merged.Add("--- Samples ---");
        merged.AddRange(samples);
        return [.. merged];
    }

    void RefreshSubsongMetadataLocked()
    {
        _duration = TimeSpan.FromSeconds(Math.Max(0.1, OpenMptNative.openmpt_module_get_duration_seconds(_module)));
        _totalOrders = Math.Max(1, OpenMptNative.openmpt_module_get_num_orders(_module));

        // Build subsong directory
        SubsongInfo[] subs = new SubsongInfo[_subsongCount];
        for (int i = 0; i < _subsongCount; i++)
        {
            string name = OpenMptNative.ConsumeUtf8String(OpenMptNative.openmpt_module_get_subsong_name(_module, i)).Trim();
            if (string.IsNullOrWhiteSpace(name))
                name = $"Subsong {i + 1}";
            subs[i] = new SubsongInfo(i, name, i == _currentSubsong ? _duration : TimeSpan.Zero);
        }
        _subsongs = subs;

        // Compute order timestamps, section markers, and stop/skip markers via 0.8.0 APIs
        TimeSpan[] timestamps = new TimeSpan[_totalOrders];
        List<TrackSectionMarker> markers = [];
        Dictionary<int, int> patternMinJumpTarget = [];
        bool hasBackwardJump = false;
        int backwardJumpTargetOrder = -1;

        for (int o = 0; o < _totalOrders; o++)
        {
            double sec = OpenMptNative.openmpt_module_get_time_at_position(_module, o, 0);
            TimeSpan ts = TimeSpan.FromSeconds(double.IsFinite(sec) && sec >= 0 ? sec : 0);
            timestamps[o] = ts;

            bool isStop = OpenMptNative.openmpt_module_is_order_stop_entry(_module, o) != 0;
            bool isSkip = OpenMptNative.openmpt_module_is_order_skip_entry(_module, o) != 0;
            if (isStop)
            {
                markers.Add(new TrackSectionMarker(ts, $"Stop (Ord {o:D2})"));
                continue;
            }
            if (isSkip) continue;

            string orderName = OpenMptNative.ConsumeUtf8String(OpenMptNative.openmpt_module_get_order_name(_module, o)).Trim();
            int pat = OpenMptNative.openmpt_module_get_order_pattern(_module, o);
            string patName = pat >= 0 ? OpenMptNative.ConsumeUtf8String(OpenMptNative.openmpt_module_get_pattern_name(_module, pat)).Trim() : string.Empty;
            string label = !string.IsNullOrWhiteSpace(orderName) ? orderName : patName;
            if (!string.IsNullOrWhiteSpace(label))
                markers.Add(new TrackSectionMarker(ts, label));

            // Deduplicated backward Bxx position-jump detection (each unique pattern scanned at most once)
            if (!hasBackwardJump && pat >= 0 && pat < _patternCount)
            {
                if (!patternMinJumpTarget.TryGetValue(pat, out int minJumpTarget))
                {
                    minJumpTarget = -1;
                    int rows = OpenMptNative.openmpt_module_get_pattern_num_rows(_module, pat);
                    for (int r = 0; r < rows; r++)
                    {
                        for (int c = 0; c < _channelCount; c++)
                        {
                            byte fx = OpenMptNative.openmpt_module_get_pattern_row_channel_command(_module, pat, r, c, OpenMptNative.CommandEffect);
                            if (fx == 0) continue;
                            string fxChar = OpenMptNative.ConsumeUtf8String(
                                OpenMptNative.openmpt_module_format_pattern_row_channel_command(_module, pat, r, c, OpenMptNative.CommandEffect));
                            if (fxChar.Length == 1 && (fxChar[0] == 'B' || fxChar[0] == 'b'))
                            {
                                byte param = OpenMptNative.openmpt_module_get_pattern_row_channel_command(_module, pat, r, c, OpenMptNative.CommandParameter);
                                if (minJumpTarget < 0 || param < minJumpTarget)
                                    minJumpTarget = param;
                            }
                        }
                    }
                    patternMinJumpTarget[pat] = minJumpTarget;
                }

                if (minJumpTarget >= 0 && minJumpTarget <= o)
                {
                    hasBackwardJump = true;
                    backwardJumpTargetOrder = minJumpTarget;
                }
            }
        }
        _orderTimestamps = timestamps;

        // Exact restart order & row via libopenmpt 0.8.0 APIs
        _restartOrder = OpenMptNative.openmpt_module_get_restart_order(_module, _currentSubsong);
        _restartRow = OpenMptNative.openmpt_module_get_restart_row(_module, _currentSubsong);

        bool explicitRestart = _restartOrder > 0 || _restartRow > 0;
        _naturallyLoops = explicitRestart || hasBackwardJump;

        if (explicitRestart)
        {
            double introSec = OpenMptNative.openmpt_module_get_time_at_position(_module, Math.Max(0, _restartOrder), Math.Max(0, _restartRow));
            TimeSpan intro = TimeSpan.FromSeconds(double.IsFinite(introSec) && introSec > 0 ? introSec : 0);
            _introDuration = intro;
            _loopDuration = _duration > intro ? _duration - intro : _duration;
            markers.Add(new TrackSectionMarker(intro, "Loop Start"));
        }
        else if (hasBackwardJump)
        {
            int targetOrd = Math.Clamp(backwardJumpTargetOrder, 0, _totalOrders - 1);
            TimeSpan intro = timestamps[targetOrd];
            _introDuration = intro;
            _loopDuration = _duration > intro ? _duration - intro : _duration;
            if (intro > TimeSpan.Zero)
                markers.Add(new TrackSectionMarker(intro, "Loop Start"));
        }
        else
        {
            _introDuration = null;
            _loopDuration = null;
        }

        _sectionMarkers = [.. markers.OrderBy(m => m.Time)];
        _loopController.ConfigureTrack(_naturallyLoops);
    }

    /// <summary>Selects a different subsong inside the module and refreshes its order/loop metadata.</summary>
    /// <param name="index">Zero-based subsong index.</param>
    /// <returns>True if the subsong was selected.</returns>
    public bool SelectSubsong(int index)
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero || _subsongCount <= 1) return false;
            int target = Math.Clamp(index, 0, _subsongCount - 1);
            if (OpenMptNative.openmpt_module_select_subsong(_module, target) == 0) return false;
            _currentSubsong = target;
            RefreshSubsongMetadataLocked();
            ApplyLoopPolicyLocked(_loopController.Config);
            _ended = false;
            return true;
        }
    }

    /// <summary>Updates the libopenmpt interpolation filter length using render param 3.</summary>
    /// <param name="taps">Filter tap count (1=RAW, 2=Linear, 4=Cubic, 8=Windowed Sinc).</param>
    /// <returns>True if the render parameter was updated.</returns>
    public bool SetInterpolation(int taps)
    {
        int valid = taps is 1 or 2 or 4 or 8 ? taps : 8;
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero) return false;
            bool ok = OpenMptNative.openmpt_module_set_render_param(_module, OpenMptNative.RenderInterpolationFilterLength, valid) != 0;
            if (ok) _interpolationTaps = valid;
            return ok;
        }
    }

    #region ILoopPolicyStream Implementation

    /// <summary>Applies a loop policy configuration to the live module stream.</summary>
    /// <param name="config">Loop termination policy configuration.</param>
    public void ApplyLoopPolicy(LoopPolicyConfig config)
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero) return;
            ApplyLoopPolicyLocked(config);
        }
    }

    void ApplyLoopPolicyLocked(LoopPolicyConfig config)
    {
        _loopController.ApplyPolicy(config);

        if (_loopController.ShouldLoop)
        {
            // Use repeat_count=0 + play.at_end="continue" so libopenmpt yields 0 frames at each loop boundary,
            // allowing exact live CompletedLoops counting and deterministic SmartFadeOut triggering.
            OpenMptNative.openmpt_module_set_repeat_count(_module, 0);
            OpenMptNative.openmpt_module_ctl_set_text(_module, "play.at_end", "continue");
        }
        else
        {
            OpenMptNative.openmpt_module_set_repeat_count(_module, 0);
            OpenMptNative.openmpt_module_ctl_set_text(_module, "play.at_end", "stop");
        }
    }

    #endregion

    #region Audio Streaming & Seek

    /// <summary>Reads interleaved 48 kHz stereo float PCM samples from the module.</summary>
    /// <param name="buffer">Destination sample buffer.</param>
    /// <param name="offset">Start index in <paramref name="buffer"/>.</param>
    /// <param name="count">Number of float samples requested.</param>
    /// <returns>Number of float samples written.</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero || _ended)
                return 0;

            int framesRequested = count / 2;
            if (framesRequested <= 0) return 0;

            float[] target;
            if (offset == 0)
            {
                target = buffer;
            }
            else
            {
                if (_readScratch.Length < framesRequested * 2)
                    _readScratch = new float[framesRequested * 2];
                target = _readScratch;
            }

            int framesRead = (int)OpenMptNative.openmpt_module_read_interleaved_float_stereo(
                _module, AppConstants.MasterSampleRate, (UIntPtr)framesRequested, target);

            if (framesRead <= 0)
            {
                if (_loopController.ShouldLoop && !_loopController.HasReachedPolicyEnd)
                {
                    _loopController.NotifyLoopCompleted();

                    // libopenmpt play.at_end="continue" resumes from loop start on the very next read
                    framesRead = (int)OpenMptNative.openmpt_module_read_interleaved_float_stereo(
                        _module, AppConstants.MasterSampleRate, (UIntPtr)framesRequested, target);
                }

                if (framesRead <= 0)
                {
                    _loopController.MarkEnded();
                    _ended = true;
                    return 0;
                }
            }

            _loopController.AdvanceFrames(framesRead);

            if (_loopController.ApplyFade(target.AsSpan(0, framesRead * 2), framesRead))
                _ended = true;

            if (offset != 0)
                Array.Copy(target, 0, buffer, offset, framesRead * 2);

            return framesRead * 2;
        }
    }

    /// <summary>Seeks playback to the specified timeline timestamp.</summary>
    /// <param name="position">Target playback timestamp.</param>
    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero) return;
            double target = Math.Clamp(position.TotalSeconds, 0, _duration.TotalSeconds);
            OpenMptNative.openmpt_module_set_position_seconds(_module, target);
            _ended = false;
            _loopController.ResetOnSeek(TimeSpan.FromSeconds(target));
        }
    }

    #endregion

    #region IRichCultureMetadata Implementation

    /// <summary>Returns full cultural, format, demosceene note, subsong, and compression metadata.</summary>
    /// <returns>Immutable rich culture snapshot.</returns>
    public RichCultureSnapshot GetCultureMetadata()
    {
        lock (_sync)
        {
            string formatDisplay = !string.IsNullOrWhiteSpace(_originalTypeLong)
                ? $"{_trackerType} <- {_originalTypeLong}"
                : _trackerType;

            List<CultureField> fields =
            [
                new("Decoder Engine", "libopenmpt", "Engine"),
                new("Format", formatDisplay, "Engine"),
                new("Channels", _channelCount.ToString(CultureInfo.InvariantCulture), "Structure"),
                new("Orders", _totalOrders.ToString(CultureInfo.InvariantCulture), "Structure"),
                new("Patterns", _patternCount.ToString(CultureInfo.InvariantCulture), "Structure"),
                new("Instruments", _instrumentNames.Length.ToString(CultureInfo.InvariantCulture), "Structure"),
                new("Samples", _sampleNamesOnly.Length.ToString(CultureInfo.InvariantCulture), "Structure"),
                new("Subsongs", _subsongCount.ToString(CultureInfo.InvariantCulture), "Structure")
            ];

            if (!string.IsNullOrWhiteSpace(_containerLong))
                fields.Add(new CultureField("Container", _containerLong, "Engine"));
            if (!string.IsNullOrWhiteSpace(_authoringTracker))
                fields.Add(new CultureField("Tracker", _authoringTracker, "Authoring"));
            if (!string.IsNullOrWhiteSpace(_date))
                fields.Add(new CultureField("Date", _date, "Authoring"));
            if (_naturallyLoops)
            {
                string loopSummary = _introDuration is { } intro && _loopDuration is { } loop
                    ? $"Intro {intro:m\\:ss} + Loop {loop:m\\:ss} (Ord {_restartOrder:D2}:Row {_restartRow:D2})"
                    : $"Loops (Ord {_restartOrder:D2}:Row {_restartRow:D2})";
                fields.Add(new CultureField("Loop Structure", loopSummary, "Loop"));
            }

            List<CultureSection> sections = [];
            if (!string.IsNullOrWhiteSpace(_comments))
                sections.Add(new CultureSection("Song Message", CultureSectionKind.Preformatted, _comments));
            if (_instrumentNames.Length > 0)
                sections.Add(new CultureSection($"Instruments ({_instrumentNames.Length})", CultureSectionKind.Preformatted, Lines: _instrumentNames));
            if (_sampleNamesOnly.Length > 0)
                sections.Add(new CultureSection($"Samples ({_sampleNamesOnly.Length})", CultureSectionKind.Preformatted, Lines: _sampleNamesOnly));

            List<string> demosceneNotes = [];
            if (!string.IsNullOrWhiteSpace(_comments))
                demosceneNotes.AddRange(_comments.Split(['\r', '\n']));
            if (_instrumentNames.Length > 0)
            {
                if (demosceneNotes.Count > 0) demosceneNotes.Add(string.Empty);
                demosceneNotes.AddRange(_instrumentNames);
            }
            if (_sampleNamesOnly.Length > 0)
            {
                if (demosceneNotes.Count > 0) demosceneNotes.Add(string.Empty);
                demosceneNotes.AddRange(_sampleNamesOnly);
            }

            const int pcmBytesPerSec = AppConstants.MasterSampleRate * AppConstants.MasterChannels * 2;
            var compression = new CompressionStats(_originalFileBytes, _originalFileBytes, _duration, pcmBytesPerSec);

            return new RichCultureSnapshot(
                FormatKey: _formatKey,
                Title: _songTitle,
                Artist: _artist,
                OriginalFileBytes: _originalFileBytes,
                DecodedPcmBytesPerSecond: pcmBytesPerSec,
                Compression: compression,
                Subsongs: _subsongs,
                SectionMarkers: _sectionMarkers,
                DemosceneNotes: demosceneNotes,
                Warnings: _warnings,
                Fields: fields,
                Sections: sections);
        }
    }

    #endregion

    #region IChipHardwareOptions Implementation

    /// <summary>Stable hardware persistence scope key for OpenMPT tracker preferences.</summary>
    public string HardwareScopeKey => "openmpt";

    /// <summary>Returns one-click tracker era presets (Amiga 500, Amiga 1200, DOS Raw, Studio Clean).</summary>
    /// <returns>Ordered list of OpenMPT hardware presets.</returns>
    public IReadOnlyList<HardwarePresetSpec> GetHardwarePresets() =>
    [
        new HardwarePresetSpec(
            Id: "amiga500",
            Label: "Amiga 500 (1987)",
            Description: "Paula BLEP + warm 4.4 kHz A500 LED filter, 50% Amiga crossfeed, 1-tap RAW.",
            Values: new Dictionary<string, string>
            {
                ["amiga_emulation"] = "true",
                ["amiga_type"] = "a500",
                ["stereo_separation"] = "50",
                ["interpolation"] = "1"
            }),
        new HardwarePresetSpec(
            Id: "amiga1200",
            Label: "Amiga 1200 (1992)",
            Description: "Paula BLEP + brighter A1200 filter, 75% stereo separation, 2-tap linear.",
            Values: new Dictionary<string, string>
            {
                ["amiga_emulation"] = "true",
                ["amiga_type"] = "a1200",
                ["stereo_separation"] = "75",
                ["interpolation"] = "2"
            }),
        new HardwarePresetSpec(
            Id: "dos_raw",
            Label: "DOS Raw (No Interp)",
            Description: "Crisp Sound Blaster / GUS crunch: Paula off, 1-tap RAW, 100% stereo.",
            Values: new Dictionary<string, string>
            {
                ["amiga_emulation"] = "false",
                ["interpolation"] = "1",
                ["stereo_separation"] = "100"
            }),
        new HardwarePresetSpec(
            Id: "studio_clean",
            Label: "Studio Clean (Sinc)",
            Description: "Modern anti-aliased playback: Paula off, 8-tap Windowed Sinc, 100% stereo.",
            Values: new Dictionary<string, string>
            {
                ["amiga_emulation"] = "false",
                ["interpolation"] = "8",
                ["stereo_separation"] = "100"
            })
    ];

    /// <summary>Returns all live OpenMPT hardware/resampling options and their current values.</summary>
    /// <returns>Ordered hardware option specifications.</returns>
    public IReadOnlyList<HardwareOptionSpec> GetHardwareOptions()
    {
        lock (_sync)
        {
            return
            [
                new HardwareOptionSpec(
                    Id: "interpolation",
                    Label: "Resampling Filter",
                    Description: "Sample interpolation kernel (1-tap RAW for authentic Amiga/DOS crunch up to 8-tap Windowed Sinc).",
                    Group: "Filter",
                    Unit: "taps",
                    Kind: HardwareOptionKind.Choice,
                    Choices:
                    [
                        new("1", "1-Tap RAW (No Interp)"),
                        new("2", "2-Tap Linear"),
                        new("4", "4-Tap Cubic"),
                        new("8", "8-Tap Windowed Sinc")
                    ],
                    CurrentValue: _interpolationTaps.ToString(CultureInfo.InvariantCulture)),

                new HardwareOptionSpec(
                    Id: "amiga_emulation",
                    Label: "Amiga Paula Emulation",
                    Description: "Enables authentic Amiga Paula BLEP resampler and live E00/E01 hardware LED low-pass filter.",
                    Group: "Chip",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _emulateAmiga ? "true" : "false"),

                new HardwareOptionSpec(
                    Id: "amiga_type",
                    Label: "Amiga Hardware Model",
                    Description: "Selects the Amiga analog filter curve when Paula emulation is active.",
                    Group: "Chip",
                    Unit: "",
                    Kind: HardwareOptionKind.Choice,
                    Choices:
                    [
                        new("auto", "Auto"),
                        new("a500", "Amiga 500 (Warm 4.4 kHz + LED)"),
                        new("a1200", "Amiga 1200 (Bright + LED)"),
                        new("unfiltered", "Unfiltered BLEP")
                    ],
                    CurrentValue: _emulateAmigaType),

                new HardwareOptionSpec(
                    Id: "stereo_separation",
                    Label: "Stereo Separation",
                    Description: "0% Mono, 50% Amiga Crossfeed, 100% Normal, 200% Hard Amiga L-R-R-L separation.",
                    Group: "Stereo",
                    Unit: "%",
                    Kind: HardwareOptionKind.Range,
                    Min: 0,
                    Max: 200,
                    Step: 10,
                    CurrentValue: _stereoSeparation.ToString(CultureInfo.InvariantCulture)),

                new HardwareOptionSpec(
                    Id: "volume_ramping",
                    Label: "Volume Ramping",
                    Description: "Micro-fade click suppression strength (-1 Auto, 0 Off for raw clicks, 1..10 Smooth).",
                    Group: "Filter",
                    Unit: "",
                    Kind: HardwareOptionKind.Range,
                    Min: -1,
                    Max: 10,
                    Step: 1,
                    CurrentValue: _volumeRamping.ToString(CultureInfo.InvariantCulture)),

                new HardwareOptionSpec(
                    Id: "opl_volume",
                    Label: "AdLib OPL2 FM Gain",
                    Description: "Volume balance multiplier for hybrid OPL2 FM channels in S3M/MPTM/C67 modules.",
                    Group: "Chip",
                    Unit: "x",
                    Kind: HardwareOptionKind.Range,
                    Min: 0.0,
                    Max: 2.0,
                    Step: 0.1,
                    CurrentValue: _oplVolumeFactor.ToString("0.0", CultureInfo.InvariantCulture))
            ];
        }
    }

    /// <summary>Applies a hardware option update directly to the running libopenmpt instance.</summary>
    /// <param name="optionId">Hardware option identifier.</param>
    /// <param name="value">Invariant string value.</param>
    /// <returns>True when the option was applied successfully.</returns>
    public bool ApplyHardwareOption(string optionId, string value)
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero) return false;
            switch (optionId)
            {
                case "interpolation":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int taps)) return false;
                    int validTaps = taps is 1 or 2 or 4 or 8 ? taps : 8;
                    if (OpenMptNative.openmpt_module_set_render_param(_module, OpenMptNative.RenderInterpolationFilterLength, validTaps) == 0) return false;
                    _interpolationTaps = validTaps;
                    return true;

                case "amiga_emulation":
                    if (!bool.TryParse(value, out bool emu)) return false;
                    if (OpenMptNative.openmpt_module_ctl_set_boolean(_module, "render.resampler.emulate_amiga", emu ? 1 : 0) == 0) return false;
                    _emulateAmiga = emu;
                    return true;

                case "amiga_type":
                    string norm = value is "auto" or "a500" or "a1200" or "unfiltered" ? value : "auto";
                    if (OpenMptNative.openmpt_module_ctl_set_text(_module, "render.resampler.emulate_amiga_type", norm) == 0) return false;
                    _emulateAmigaType = norm;
                    return true;

                case "stereo_separation":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sep)) return false;
                    sep = Math.Clamp(sep, 0, 200);
                    if (OpenMptNative.openmpt_module_set_render_param(_module, OpenMptNative.RenderStereoSeparationPercent, sep) == 0) return false;
                    _stereoSeparation = sep;
                    return true;

                case "volume_ramping":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ramp)) return false;
                    ramp = Math.Clamp(ramp, -1, 10);
                    if (OpenMptNative.openmpt_module_set_render_param(_module, OpenMptNative.RenderVolumeRampingStrength, ramp) == 0) return false;
                    _volumeRamping = ramp;
                    return true;

                case "opl_volume":
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double opl)) return false;
                    opl = Math.Clamp(opl, 0.0, 2.0);
                    if (OpenMptNative.openmpt_module_ctl_set_floatingpoint(_module, "render.opl.volume_factor", opl) == 0) return false;
                    _oplVolumeFactor = opl;
                    return true;

                default:
                    return false;
            }
        }
    }

    #endregion

    #region IChipChannelStream & Legacy Channel Controls

    /// <summary>Returns uncapped live snapshots for every channel in the tracker module.</summary>
    /// <returns>Ordered list of channel descriptors and live stereo VU levels.</returns>
    public IReadOnlyList<ChipChannelInfo> GetChipChannels()
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero) return [];
            int pattern = OpenMptNative.openmpt_module_get_current_pattern(_module);
            int row = OpenMptNative.openmpt_module_get_current_row(_module);
            bool[] mutes = ReadChannelMutesLocked();
            int unmutedCount = 0;
            int singleUnmuted = -1;
            for (int i = 0; i < mutes.Length; i++)
            {
                if (!mutes[i])
                {
                    unmutedCount++;
                    singleUnmuted = i;
                }
            }

            string badge = _emulateAmiga ? "Paula" : _trackerShortType.ToUpperInvariant();
            ChipChannelInfo[] result = new ChipChannelInfo[_channelCount];
            for (int c = 0; c < _channelCount; c++)
            {
                float vuL = Math.Clamp(OpenMptNative.openmpt_module_get_current_channel_vu_left(_module, c), 0f, 1f);
                float vuR = Math.Clamp(OpenMptNative.openmpt_module_get_current_channel_vu_right(_module, c), 0f, 1f);
                string noteText = OpenMptNative.ConsumeUtf8String(
                    OpenMptNative.openmpt_module_format_pattern_row_channel_command(_module, pattern, row, c, OpenMptNative.CommandNote));
                byte rawNote = OpenMptNative.openmpt_module_get_pattern_row_channel_command(_module, pattern, row, c, OpenMptNative.CommandNote);
                float freqHz = EstimateFrequencyFromOpenMptNote(rawNote);
                bool soloed = _channelCount > 1 && unmutedCount == 1 && singleUnmuted == c;

                result[c] = new ChipChannelInfo(
                    Index: c,
                    Name: _channelNames[c],
                    Group: _trackerShortType.ToUpperInvariant(),
                    HardwareBadge: badge,
                    Muted: mutes[c],
                    Soloed: soloed,
                    VuLeft: vuL,
                    VuRight: vuR,
                    ActiveNoteText: noteText is "..." ? string.Empty : noteText,
                    FrequencyHz: freqHz);
            }
            return result;
        }
    }

    /// <summary>Sets mute state on a single tracker channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public void SetChipChannelMute(int channelIndex, bool muted)
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _setChannelMute is null) return;
            if (channelIndex < 0 || channelIndex >= _channelCount) return;
            _setChannelMute(_extModule, channelIndex, muted ? 1 : 0);
        }
    }

    /// <summary>Toggles solo isolation on a single tracker channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    public void ToggleChipChannelSolo(int channelIndex) => SoloChannel(channelIndex);

    /// <summary>Inverts mute state across every tracker channel.</summary>
    public void InvertChipChannelMute() => InvertChannelMutes();

    /// <summary>Unmutes all tracker channels.</summary>
    public void ResetChipChannelMutes() => UnmuteAllChannels();

    /// <summary>Not supported by libopenmpt; always returns 0.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="destination">Target sample span.</param>
    /// <returns>Always 0.</returns>
    public int CopyChannelScope(int channelIndex, Span<float> destination) => 0;

    /// <summary>Toggles mute state on a single channel.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True if mute state changed.</returns>
    public bool ToggleChannelMute(int channel)
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _setChannelMute is null || _getChannelMute is null) return false;
            if (channel < 0 || channel >= _channelCount) return false;
            int cur = _getChannelMute(_extModule, channel);
            return _setChannelMute(_extModule, channel, cur == 0 ? 1 : 0) != 0;
        }
    }

    /// <summary>Solos or unsolos a single channel.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True if channel mutes were updated.</returns>
    public bool SoloChannel(int channel)
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _setChannelMute is null || _getChannelMute is null) return false;
            if (channel < 0 || channel >= _channelCount) return false;
            bool alreadySolo = true;
            for (int c = 0; c < _channelCount; c++)
            {
                bool muted = _getChannelMute(_extModule, c) != 0;
                if (c == channel && muted) { alreadySolo = false; break; }
                if (c != channel && !muted) { alreadySolo = false; break; }
            }
            for (int c = 0; c < _channelCount; c++)
                _setChannelMute(_extModule, c, alreadySolo ? 0 : (c == channel ? 0 : 1));
            return true;
        }
    }

    /// <summary>Inverts mute state across all channels.</summary>
    /// <returns>True if channel mutes were inverted.</returns>
    public bool InvertChannelMutes()
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _setChannelMute is null || _getChannelMute is null) return false;
            for (int c = 0; c < _channelCount; c++)
            {
                int cur = _getChannelMute(_extModule, c);
                _setChannelMute(_extModule, c, cur == 0 ? 1 : 0);
            }
            return true;
        }
    }

    /// <summary>Applies a mute predicate across all channels.</summary>
    /// <param name="shouldMute">Predicate receiving channel index and total channel count.</param>
    /// <returns>True if mask was applied.</returns>
    public bool SetChannelMuteMask(Func<int, int, bool> shouldMute)
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _setChannelMute is null || _channelCount <= 0) return false;
            for (int c = 0; c < _channelCount; c++)
                _setChannelMute(_extModule, c, shouldMute(c, _channelCount) ? 1 : 0);
            return true;
        }
    }

    /// <summary>Unmutes all channels.</summary>
    public void UnmuteAllChannels()
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _setChannelMute is null) return;
            for (int c = 0; c < _channelCount; c++)
                _setChannelMute(_extModule, c, 0);
        }
    }

    /// <summary>Seeks directly to the beginning of a sequence order.</summary>
    /// <param name="order">Zero-based order index.</param>
    /// <returns>True if seek succeeded.</returns>
    public bool SeekOrder(int order)
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero || _totalOrders <= 0) return false;
            int clamped = Math.Clamp(order, 0, _totalOrders - 1);
            double newPos = OpenMptNative.openmpt_module_set_position_order_row(_module, clamped, 0);
            _ended = false;
            _loopController.ResetOnSeek(TimeSpan.FromSeconds(Math.Max(0, newPos)));
            return true;
        }
    }

    /// <summary>Adjusts live tracker tempo multiplier.</summary>
    /// <param name="factor">Tempo factor in range 0.5..2.0.</param>
    /// <returns>True if applied.</returns>
    public bool SetTrackerTempoFactor(double factor)
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _setTempoFactor is null) return false;
            return _setTempoFactor(_extModule, Math.Clamp(factor, 0.5, 2.0)) != 0;
        }
    }

    /// <summary>Adjusts live tracker pitch multiplier.</summary>
    /// <param name="factor">Pitch factor in range 0.5..2.0.</param>
    /// <returns>True if applied.</returns>
    public bool SetTrackerPitchFactor(double factor)
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _setPitchFactor is null) return false;
            return _setPitchFactor(_extModule, Math.Clamp(factor, 0.5, 2.0)) != 0;
        }
    }

    #endregion

    #region ITrackerStream & Legacy TrackerSnapshot

    /// <summary>Mutes or unmutes a single tracker instrument or sample via interactive extensions.</summary>
    /// <param name="instrumentIndex">Zero-based instrument index.</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public void SetInstrumentMute(int instrumentIndex, bool muted)
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _setInstrumentMute is null || instrumentIndex < 0) return;
            _setInstrumentMute(_extModule, instrumentIndex, muted ? 1 : 0);
        }
    }

    /// <summary>Triggers a live audition note on the specified instrument or sample.</summary>
    /// <param name="instrumentIndex">Zero-based instrument or sample index.</param>
    /// <param name="midiNote">MIDI note number (defaults to 60).</param>
    public void PlayAuditionNote(int instrumentIndex, int midiNote = 60)
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _playNote is null || instrumentIndex < 0) return;
            if (_lastAuditionChannel >= 0 && _stopNote is not null)
            {
                _stopNote(_extModule, _lastAuditionChannel);
                _lastAuditionChannel = -1;
            }
            int note = Math.Clamp(midiNote, 12, 108);
            // libopenmpt interactive.play_note expects 1-based instrument/sample index
            _lastAuditionChannel = _playNote(_extModule, instrumentIndex + 1, note, 1.0, 0.0);
        }
    }

    /// <summary>Captures an uncapped rich tracker snapshot with syntax highlights, beat/measure cadence, and NNA voices.</summary>
    /// <returns>Rich tracker snapshot or null if disposed.</returns>
    public TrackerRichSnapshot? GetRichTrackerSnapshot()
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero) return null;
            int order = OpenMptNative.openmpt_module_get_current_order(_module);
            int pattern = OpenMptNative.openmpt_module_get_current_pattern(_module);
            int row = OpenMptNative.openmpt_module_get_current_row(_module);
            int rows = OpenMptNative.openmpt_module_get_pattern_num_rows(_module, pattern);
            int speed = OpenMptNative.openmpt_module_get_current_speed(_module);
            double bpm = OpenMptNative.openmpt_module_get_current_tempo2(_module);
            if (!double.IsFinite(bpm) || bpm <= 0)
                bpm = OpenMptNative.openmpt_module_get_current_estimated_bpm(_module);

            int rowsPerBeat = OpenMptNative.openmpt_module_get_pattern_rows_per_beat(_module, pattern);
            if (rowsPerBeat <= 0) rowsPerBeat = 4;
            int rowsPerMeasure = OpenMptNative.openmpt_module_get_pattern_rows_per_measure(_module, pattern);
            if (rowsPerMeasure <= 0) rowsPerMeasure = rowsPerBeat * 4;
            int playingVoices = Math.Max(0, OpenMptNative.openmpt_module_get_current_playing_channels(_module));

            float[] levels = new float[_channelCount];
            bool[] muted = ReadChannelMutesLocked();
            for (int ch = 0; ch < _channelCount; ch++)
                levels[ch] = Math.Clamp(OpenMptNative.openmpt_module_get_current_channel_vu_mono(_module, ch), 0f, 1f);

            List<TrackerRichRow> visibleRows = new(9);
            for (int dr = -4; dr <= 4; dr++)
            {
                int r = row + dr;
                if (r < 0 || r >= rows) continue;
                TrackerRichCell[] rCells = new TrackerRichCell[_channelCount];
                for (int ch = 0; ch < _channelCount; ch++)
                    rCells[ch] = BuildRichCellLocked(pattern, r, ch);
                visibleRows.Add(new TrackerRichRow(r, r == row, rCells));
            }

            List<TrackerInstrumentInfo> instruments = BuildInstrumentListLocked();
            double tempoFactor = _extModule != IntPtr.Zero && _getTempoFactor is not null ? _getTempoFactor(_extModule) : 1.0;
            double pitchFactor = _extModule != IntPtr.Zero && _getPitchFactor is not null ? _getPitchFactor(_extModule) : 1.0;
            string origLabel = !string.IsNullOrWhiteSpace(_originalTypeLong) ? $"{_trackerShortType.ToUpperInvariant()} <- {_originalTypeLong}" : string.Empty;

            return new TrackerRichSnapshot(
                TrackerType: _trackerType,
                OriginalType: origLabel,
                SongTitle: _songTitle,
                EmbeddedComments: _comments,
                CurrentOrder: order,
                TotalOrders: _totalOrders,
                CurrentPattern: pattern,
                CurrentRow: row,
                PatternRows: rows,
                ChannelCount: _channelCount,
                Bpm: bpm,
                Speed: speed,
                RowsPerBeat: rowsPerBeat,
                RowsPerMeasure: rowsPerMeasure,
                ActivePlayingVoices: playingVoices,
                TempoFactor: tempoFactor,
                PitchFactor: pitchFactor,
                VisibleRows: visibleRows,
                ChannelLevels: levels,
                ChannelMuted: muted,
                OrderTimestamps: _orderTimestamps,
                Instruments: instruments);
        }
    }

    /// <summary>Captures a backward-compatible legacy tracker snapshot for existing UI panels.</summary>
    /// <returns>Legacy tracker snapshot or null if disposed.</returns>
    public TrackerSnapshot? GetTrackerSnapshot()
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero) return null;
            int order = OpenMptNative.openmpt_module_get_current_order(_module);
            int pattern = OpenMptNative.openmpt_module_get_current_pattern(_module);
            int row = OpenMptNative.openmpt_module_get_current_row(_module);
            int rows = OpenMptNative.openmpt_module_get_pattern_num_rows(_module, pattern);
            int speed = OpenMptNative.openmpt_module_get_current_speed(_module);
            double bpm = OpenMptNative.openmpt_module_get_current_tempo2(_module);
            if (!double.IsFinite(bpm) || bpm <= 0)
                bpm = OpenMptNative.openmpt_module_get_current_estimated_bpm(_module);

            int visibleChannels = Math.Min(_channelCount, 12);
            string[] cells = new string[visibleChannels];
            float[] levels = new float[visibleChannels];
            bool[] muted = new bool[visibleChannels];
            for (int ch = 0; ch < visibleChannels; ch++)
            {
                cells[ch] = OpenMptNative.FormatCell(_module, pattern, row, ch);
                levels[ch] = OpenMptNative.openmpt_module_get_current_channel_vu_mono(_module, ch);
                muted[ch] = _extModule != IntPtr.Zero && _getChannelMute is not null && _getChannelMute(_extModule, ch) != 0;
            }

            List<TrackerRowView> rowViews = new(9);
            for (int dr = -4; dr <= 4; dr++)
            {
                int r = row + dr;
                if (r < 0 || r >= rows) continue;
                string[] rCells = new string[visibleChannels];
                for (int ch = 0; ch < visibleChannels; ch++)
                    rCells[ch] = r == row ? cells[ch] : OpenMptNative.FormatCell(_module, pattern, r, ch);
                rowViews.Add(new TrackerRowView(r, r == row, rCells));
            }

            double tempoFactor = _extModule != IntPtr.Zero && _getTempoFactor is not null ? _getTempoFactor(_extModule) : 1.0;
            double pitchFactor = _extModule != IntPtr.Zero && _getPitchFactor is not null ? _getPitchFactor(_extModule) : 1.0;

            return new TrackerSnapshot(
                _trackerType, _songTitle, _comments,
                order, _totalOrders, pattern, row, rows,
                _channelCount, bpm, speed, cells, levels, [.. rowViews], muted, _legacySampleNames, tempoFactor, pitchFactor);
        }
    }

    TrackerRichCell BuildRichCellLocked(int pattern, int row, int channel)
    {
        string formatted = OpenMptNative.FormatCell(_module, pattern, row, channel);
        string mask = OpenMptNative.HighlightCell(_module, pattern, row, channel);

        string note = formatted.Length >= 3 ? formatted[..3] : "...";
        string inst = formatted.Length >= 6 ? formatted.Substring(4, 2) : "..";
        string vol = formatted.Length >= 9 ? formatted.Substring(7, 2) : "..";
        string fx = formatted.Length >= 13 ? formatted.Substring(10, 3) : "...";

        TrackerCellHighlight hl = TrackerCellHighlight.None;
        for (int i = 0; i < mask.Length; i++)
        {
            switch (mask[i])
            {
                case 'n':
                case 'm':
                    hl |= TrackerCellHighlight.Note;
                    break;
                case 'i':
                    hl |= TrackerCellHighlight.Instrument;
                    break;
                case 'u':
                case 'v':
                    hl |= TrackerCellHighlight.Volume;
                    break;
                case 'e':
                    hl |= TrackerCellHighlight.Effect;
                    break;
                case 'f':
                    hl |= TrackerCellHighlight.Parameter;
                    break;
            }
        }

        return new TrackerRichCell(note, inst, vol, fx, hl);
    }

    List<TrackerInstrumentInfo> BuildInstrumentListLocked()
    {
        int insCount = OpenMptNative.openmpt_module_get_num_instruments(_module);
        bool useInstruments = insCount > 0;
        int total = useInstruments ? insCount : OpenMptNative.openmpt_module_get_num_samples(_module);
        if (total <= 0) return [];

        string hint = _emulateAmiga ? "Paula" : "PCM";
        List<TrackerInstrumentInfo> list = new(total);
        for (int i = 0; i < total; i++)
        {
            IntPtr ptr = useInstruments
                ? OpenMptNative.openmpt_module_get_instrument_name(_module, i)
                : OpenMptNative.openmpt_module_get_sample_name(_module, i);
            string name = OpenMptNative.ConsumeUtf8String(ptr).TrimEnd();
            bool muted = useInstruments && _extModule != IntPtr.Zero && _getInstrumentMute is not null
                && _getInstrumentMute(_extModule, i) != 0;
            list.Add(new TrackerInstrumentInfo(i, name, muted, useInstruments ? 0 : 1, hint));
        }
        return list;
    }

    #endregion

    #region IMathWaveTelemetry Implementation

    /// <summary>Captures live per-channel numeric command, panning, stereo VU, and NNA voice telemetry.</summary>
    /// <returns>Telemetry snapshot or null if disposed.</returns>
    public MathWaveTelemetrySnapshot? GetMathWaveTelemetry()
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero) return null;

            int order = OpenMptNative.openmpt_module_get_current_order(_module);
            int pattern = OpenMptNative.openmpt_module_get_current_pattern(_module);
            int row = OpenMptNative.openmpt_module_get_current_row(_module);
            int speed = OpenMptNative.openmpt_module_get_current_speed(_module);
            double bpm = OpenMptNative.openmpt_module_get_current_tempo2(_module);
            if (!double.IsFinite(bpm) || bpm <= 0)
                bpm = OpenMptNative.openmpt_module_get_current_estimated_bpm(_module);
            int activeVoices = Math.Max(0, OpenMptNative.openmpt_module_get_current_playing_channels(_module));
            bool[] mutes = ReadChannelMutesLocked();

            List<IReadOnlyList<string>> rows = new(_channelCount);
            for (int c = 0; c < _channelCount; c++)
            {
                byte cmdVolFx = OpenMptNative.openmpt_module_get_pattern_row_channel_command(_module, pattern, row, c, OpenMptNative.CommandVolumeEffect);
                byte cmdFx = OpenMptNative.openmpt_module_get_pattern_row_channel_command(_module, pattern, row, c, OpenMptNative.CommandEffect);
                byte cmdVol = OpenMptNative.openmpt_module_get_pattern_row_channel_command(_module, pattern, row, c, OpenMptNative.CommandVolume);
                byte cmdParam = OpenMptNative.openmpt_module_get_pattern_row_channel_command(_module, pattern, row, c, OpenMptNative.CommandParameter);

                string cell = OpenMptNative.FormatCell(_module, pattern, row, c);
                string effectBadge = DecodeMusicalEffectBadgeLocked(pattern, row, c, cmdVolFx, cmdVol, cmdFx, cmdParam);
                float vuL = Math.Clamp(OpenMptNative.openmpt_module_get_current_channel_vu_left(_module, c), 0f, 1f);
                float vuR = Math.Clamp(OpenMptNative.openmpt_module_get_current_channel_vu_right(_module, c), 0f, 1f);
                double pan = _extModule != IntPtr.Zero && _getChannelPanning is not null ? _getChannelPanning(_extModule, c) : 0.0;
                string panStr = FormatCompactPan(pan);
                string vuStr = mutes[c]
                    ? "MUTE"
                    : $"{(int)(vuL * 100):D2}/{(int)(vuR * 100):D2}%";

                rows.Add(
                [
                    _channelNames[c],
                    cell,
                    effectBadge,
                    panStr,
                    vuStr
                ]);
            }

            string filterDesc = _emulateAmiga ? $"Paula ({_emulateAmigaType})" : $"Interp {_interpolationTaps}-tap";
            string subtitle = $"Ord {order:D2}/{_totalOrders:D2} | Pat {pattern:D2} Row {row:D2} | {bpm.ToString("F1", CultureInfo.InvariantCulture)} BPM Spd {speed} | {activeVoices} NNA Voices | {filterDesc}";
            var table = new LiveTelemetryTable(
                Subtitle: subtitle,
                Columns: ["Ch", "Cell", "Effect", "Pan", "VU"],
                Rows: rows);

            string engineLabel = !string.IsNullOrWhiteSpace(_trackerType)
                ? $"{_trackerType} · {_channelCount} CH"
                : $"{_trackerShortType.ToUpperInvariant()} · {_channelCount} CH";

            return new MathWaveTelemetrySnapshot(engineLabel, table);
        }
    }

    string DecodeMusicalEffectBadgeLocked(int pattern, int row, int channel, byte cmdVolFx, byte cmdVol, byte cmdFx, byte cmdParam)
    {
        if (cmdFx != 0)
        {
            string fxChar = OpenMptNative.ConsumeUtf8String(
                OpenMptNative.openmpt_module_format_pattern_row_channel_command(_module, pattern, row, channel, OpenMptNative.CommandEffect));
            if (fxChar.Length > 0 && fxChar[0] != '.')
            {
                char sym = char.ToUpperInvariant(fxChar[0]);
                string? label = IsProTrackerStyleFormat(_trackerShortType)
                    ? DecodeProTrackerEffect(sym, cmdParam)
                    : DecodeImpulseTrackerEffect(sym, cmdParam);
                if (!string.IsNullOrEmpty(label))
                    return $"{label} ({sym}{cmdParam:X2})";
            }
        }

        if (cmdVolFx != 0)
        {
            string vfxChar = OpenMptNative.ConsumeUtf8String(
                OpenMptNative.openmpt_module_format_pattern_row_channel_command(_module, pattern, row, channel, OpenMptNative.CommandVolumeEffect));
            if (vfxChar.Length > 0 && vfxChar[0] != '.')
            {
                string? vLabel = char.ToLowerInvariant(vfxChar[0]) switch
                {
                    'v' => "SetVol",
                    'p' => "Pan",
                    'a' or 'b' or 'c' or 'd' => "VolSlide",
                    'e' => "Porta↓",
                    'f' => "Porta↑",
                    'g' => "TonePorta",
                    'h' => "Vib",
                    'l' or 'r' => "PanSlide",
                    _ => null
                };
                if (!string.IsNullOrEmpty(vLabel))
                    return $"{vLabel} ({vfxChar[0]}{cmdVol:X2})";
            }
        }

        return "--";
    }

    static bool IsProTrackerStyleFormat(string shortType) => shortType.ToLowerInvariant() is
        "mod" or "xm" or "mtm" or "med" or "okt" or "wow" or "nst" or "stk" or "m15" or "ice" or "st26" or "sfx" or "stp";

    static string? DecodeProTrackerEffect(char sym, byte param) => sym switch
    {
        '0' when param != 0 => "Arp",
        '1' => "Porta↑",
        '2' => "Porta↓",
        '3' => "TonePorta",
        '4' => "Vib",
        '5' => "Porta+Vol",
        '6' => "Vib+Vol",
        '7' => "Tremolo",
        '8' => "Pan",
        '9' => "Offset",
        'A' => "VolSlide",
        'B' => "Bxx Loop",
        'C' => "SetVol",
        'D' => "Break",
        'E' => (param >> 4) switch
        {
            0x0 => (param & 1) == 0 ? "Paula LED ON" : "Paula LED OFF",
            0x1 => "FinePorta↑",
            0x2 => "FinePorta↓",
            0x6 => "PatLoop",
            0x9 => "Retrig",
            0xA => "FineVol↑",
            0xB => "FineVol↓",
            0xC => "NoteCut",
            0xD => "NoteDelay",
            _ => "ExtFx"
        },
        'F' => param < 0x20 ? "Speed" : "Tempo",
        'G' => "GlobalVol",
        'H' => "GlobVolSlide",
        'P' => "PanSlide",
        'R' => "Retrig",
        'T' => "Tremor",
        _ => null
    };

    static string? DecodeImpulseTrackerEffect(char sym, byte param) => sym switch
    {
        'A' => "Speed",
        'B' => "Bxx Loop",
        'C' => "Break",
        'D' => "VolSlide",
        'E' => "Porta↓",
        'F' => "Porta↑",
        'G' => "TonePorta",
        'H' => "Vib",
        'I' => "Tremor",
        'J' => "Arp",
        'K' => "Vib+Vol",
        'L' => "Porta+Vol",
        'M' => "ChanVol",
        'N' => "ChanVolSlide",
        'O' => "Offset",
        'P' => "PanSlide",
        'Q' => "Retrig",
        'R' => "Tremolo",
        'S' => (param >> 4) switch
        {
            0x0 => (param & 1) == 0 ? "Paula LED ON" : "Paula LED OFF",
            0x8 => "Pan",
            0xB => "PatLoop",
            0xC => "NoteCut",
            0xD => "NoteDelay",
            _ => "ExtFx"
        },
        'T' => "Tempo",
        'U' => "FineVib",
        'V' => "GlobalVol",
        'W' => "GlobVolSlide",
        'X' => "Pan",
        'Y' => "Panbrello",
        'Z' => "Filter",
        _ => null
    };

    #endregion

    bool[] ReadChannelMutesLocked()
    {
        bool[] mutes = new bool[_channelCount];
        if (_extModule == IntPtr.Zero || _getChannelMute is null) return mutes;
        for (int c = 0; c < _channelCount; c++)
            mutes[c] = _getChannelMute(_extModule, c) != 0;
        return mutes;
    }

    static string FormatCompactPan(double pan)
    {
        if (!double.IsFinite(pan) || Math.Abs(pan) < 0.02) return "C";
        int pct = Math.Clamp((int)Math.Round(Math.Abs(pan) * 100.0), 1, 100);
        return pan < 0.0 ? $"L{pct}" : $"R{pct}";
    }

    static float EstimateFrequencyFromOpenMptNote(byte note)
    {
        // libopenmpt note values 1..120 map to C-0..B-9 (C-4 / A-4=69 in standard MIDI offset by +11)
        if (note is < 1 or > 120) return 0f;
        int midiNote = note + 11;
        return 440f * MathF.Pow(2f, (midiNote - 69) / 12f);
    }

    void ReleaseNativeHandles()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_extModule != IntPtr.Zero)
            {
                OpenMptNative.openmpt_module_ext_destroy(_extModule);
                _extModule = IntPtr.Zero;
                _module = IntPtr.Zero;
            }
            else if (_module != IntPtr.Zero)
            {
                OpenMptNative.openmpt_module_destroy(_module);
                _module = IntPtr.Zero;
            }
        }
    }

    /// <summary>Releases unmanaged libopenmpt module handles.</summary>
    public void Dispose()
    {
        ReleaseNativeHandles();
        GC.SuppressFinalize(this);
    }
}
