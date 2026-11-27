using System.Runtime.InteropServices;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>P/Invoke bindings for libopenmpt.dll (Keygen/Tracker formats: .xm, .it, .s3m, .mod, .mo3, .mtm, etc.).</summary>
internal static class OpenMptNative
{
    const string Dll = "libopenmpt";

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
    public static extern int openmpt_module_get_current_order(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_current_pattern(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_current_row(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_pattern_num_rows(IntPtr mod, int pattern);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_current_speed(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern double openmpt_module_get_current_estimated_bpm(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern float openmpt_module_get_current_channel_vu_mono(IntPtr mod, int channel);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr openmpt_module_format_pattern_row_channel(
        IntPtr mod, int pattern, int row, int channel, UIntPtr width, int pad);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_set_render_param(IntPtr mod, int param, int value);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_get_num_subsongs(IntPtr mod);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int openmpt_module_select_subsong(IntPtr mod, int subsong);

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

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int SetChannelMuteDelegate(IntPtr modExt, int channel, int mute);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int GetChannelMuteDelegate(IntPtr modExt, int channel);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int SetDoubleFactorDelegate(IntPtr modExt, double factor);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate double GetDoubleFactorDelegate(IntPtr modExt);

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

    public static string GetMetadataString(IntPtr mod, string key)
    {
        IntPtr ptr = openmpt_module_get_metadata(mod, key);
        if (ptr == IntPtr.Zero) return string.Empty;
        try { return Marshal.PtrToStringUTF8(ptr) ?? string.Empty; }
        finally { openmpt_free_string(ptr); }
    }

    public static string FormatCell(IntPtr mod, int pattern, int row, int channel)
    {
        IntPtr ptr = openmpt_module_format_pattern_row_channel(mod, pattern, row, channel, (UIntPtr)13, 1);
        if (ptr == IntPtr.Zero) return "... .. .. ...";
        try { return Marshal.PtrToStringUTF8(ptr) ?? "... .. .. ..."; }
        finally { openmpt_free_string(ptr); }
    }
}

/// <summary>Zero-latency native libopenmpt streaming decoder with live tracker pattern/note/comment inspection.</summary>
public sealed class OpenMptStream : IAudioTrackStream
{
    const bool IsLogEnabled = true;
    readonly object _sync = new();
    IntPtr _extModule;
    IntPtr _module;
    OpenMptNative.SetChannelMuteDelegate? _setChannelMute;
    OpenMptNative.GetChannelMuteDelegate? _getChannelMute;
    OpenMptNative.SetDoubleFactorDelegate? _setTempoFactor;
    OpenMptNative.GetDoubleFactorDelegate? _getTempoFactor;
    OpenMptNative.SetDoubleFactorDelegate? _setPitchFactor;
    OpenMptNative.GetDoubleFactorDelegate? _getPitchFactor;
    bool _disposed;
    bool _ended;
    TimeSpan _duration;
    readonly string _trackerType;
    readonly string _songTitle;
    readonly string _comments;
    readonly string[] _sampleNames;
    readonly int _channelCount;
    int _totalOrders;
    readonly int _subsongCount;
    int _currentSubsong;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);
    public string DecoderName => $"libopenmpt ({_trackerType})";
    public TimeSpan Duration => _duration;
    public bool CanSeek => true;
    public bool IsEnded => _ended;
    public string? EmbeddedComment => string.IsNullOrWhiteSpace(_comments) ? null : _comments;
    public int SubsongCount => _subsongCount;
    public int CurrentSubsong => _currentSubsong;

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

    public OpenMptStream(string filePath)
    {
        byte[] data = File.ReadAllBytes(filePath);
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
                var iface = new OpenMptNative.OpenMptInteractiveInterface();
                if (OpenMptNative.openmpt_module_ext_get_interface(_extModule, "interactive", ref iface, (UIntPtr)Marshal.SizeOf<OpenMptNative.OpenMptInteractiveInterface>()) != 0)
                {
                    if (iface.set_channel_mute_status != IntPtr.Zero)
                        _setChannelMute = Marshal.GetDelegateForFunctionPointer<OpenMptNative.SetChannelMuteDelegate>(iface.set_channel_mute_status);
                    if (iface.get_channel_mute_status != IntPtr.Zero)
                        _getChannelMute = Marshal.GetDelegateForFunctionPointer<OpenMptNative.GetChannelMuteDelegate>(iface.get_channel_mute_status);
                    if (iface.set_tempo_factor != IntPtr.Zero)
                        _setTempoFactor = Marshal.GetDelegateForFunctionPointer<OpenMptNative.SetDoubleFactorDelegate>(iface.set_tempo_factor);
                    if (iface.get_tempo_factor != IntPtr.Zero)
                        _getTempoFactor = Marshal.GetDelegateForFunctionPointer<OpenMptNative.GetDoubleFactorDelegate>(iface.get_tempo_factor);
                    if (iface.set_pitch_factor != IntPtr.Zero)
                        _setPitchFactor = Marshal.GetDelegateForFunctionPointer<OpenMptNative.SetDoubleFactorDelegate>(iface.set_pitch_factor);
                    if (iface.get_pitch_factor != IntPtr.Zero)
                        _getPitchFactor = Marshal.GetDelegateForFunctionPointer<OpenMptNative.GetDoubleFactorDelegate>(iface.get_pitch_factor);
                }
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

        // Configurable interpolation filter (1=Raw Amiga/DOS, 2=Linear, 8=Sinc) + crisp stereo separation
        int interpTaps = Settings.TrackerInterpolation.Value is 1 or 2 or 8 ? Settings.TrackerInterpolation.Value : 8;
        OpenMptNative.openmpt_module_set_render_param(_module, 4, interpTaps); // INTERPOLATIONFILTER_LENGTH
        OpenMptNative.openmpt_module_set_render_param(_module, 2, 100);        // STEREOSEPARATION = 100%

        _duration = TimeSpan.FromSeconds(Math.Max(0.1, OpenMptNative.openmpt_module_get_duration_seconds(_module)));
        _trackerType = OpenMptNative.GetMetadataString(_module, "type_long");
        if (string.IsNullOrWhiteSpace(_trackerType))
            _trackerType = OpenMptNative.GetMetadataString(_module, "type").ToUpperInvariant();
        _songTitle = OpenMptNative.GetMetadataString(_module, "title");
        _comments = OpenMptNative.GetMetadataString(_module, "message_raw");
        if (string.IsNullOrWhiteSpace(_comments))
            _comments = OpenMptNative.GetMetadataString(_module, "message");
        _sampleNames = ReadModuleSampleOrInstrumentNames(_module);
        _channelCount = Math.Max(1, OpenMptNative.openmpt_module_get_num_channels(_module));
        _totalOrders = Math.Max(1, OpenMptNative.openmpt_module_get_num_orders(_module));
        _subsongCount = Math.Max(1, OpenMptNative.openmpt_module_get_num_subsongs(_module));
        _currentSubsong = 0;
    }

    static string[] ReadModuleSampleOrInstrumentNames(IntPtr mod)
    {
        List<string> list = [];
        int insCount = Math.Min(64, Math.Max(0, OpenMptNative.openmpt_module_get_num_instruments(mod)));
        for (int i = 0; i < insCount; i++)
        {
            IntPtr p = OpenMptNative.openmpt_module_get_instrument_name(mod, i);
            if (p == IntPtr.Zero) continue;
            try
            {
                string s = (Marshal.PtrToStringUTF8(p) ?? string.Empty).TrimEnd();
                if (!string.IsNullOrWhiteSpace(s)) list.Add($"{i + 1:D2}  {s}");
            }
            finally { OpenMptNative.openmpt_free_string(p); }
        }
        if (list.Count == 0)
        {
            int smpCount = Math.Min(64, Math.Max(0, OpenMptNative.openmpt_module_get_num_samples(mod)));
            for (int i = 0; i < smpCount; i++)
            {
                IntPtr p = OpenMptNative.openmpt_module_get_sample_name(mod, i);
                if (p == IntPtr.Zero) continue;
                try
                {
                    string s = (Marshal.PtrToStringUTF8(p) ?? string.Empty).TrimEnd();
                    if (!string.IsNullOrWhiteSpace(s)) list.Add($"{i + 1:D2}  {s}");
                }
                finally { OpenMptNative.openmpt_free_string(p); }
            }
        }
        return [.. list];
    }

    public bool SelectSubsong(int index)
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero || _subsongCount <= 1) return false;
            int target = Math.Clamp(index, 0, _subsongCount - 1);
            if (OpenMptNative.openmpt_module_select_subsong(_module, target) == 0) return false;
            _currentSubsong = target;
            _duration = TimeSpan.FromSeconds(Math.Max(0.1, OpenMptNative.openmpt_module_get_duration_seconds(_module)));
            _totalOrders = Math.Max(1, OpenMptNative.openmpt_module_get_num_orders(_module));
            _ended = false;
            return true;
        }
    }

    public bool SetInterpolation(int taps)
    {
        int valid = taps is 1 or 2 or 8 ? taps : 8;
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero) return false;
            return OpenMptNative.openmpt_module_set_render_param(_module, 4, valid) != 0;
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero || _ended)
                return 0;

            int framesRequested = count / 2;
            if (framesRequested <= 0) return 0;

            float[] target = offset == 0 ? buffer : new float[framesRequested * 2];
            int framesRead = (int)OpenMptNative.openmpt_module_read_interleaved_float_stereo(
                _module, AppConstants.MasterSampleRate, (UIntPtr)framesRequested, target);

            if (framesRead <= 0)
            {
                _ended = true;
                return 0;
            }

            if (offset != 0)
                Array.Copy(target, 0, buffer, offset, framesRead * 2);

            return framesRead * 2;
        }
    }

    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero) return;
            double target = Math.Clamp(position.TotalSeconds, 0, _duration.TotalSeconds);
            OpenMptNative.openmpt_module_set_position_seconds(_module, target);
            _ended = false;
        }
    }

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

    public void UnmuteAllChannels()
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _setChannelMute is null) return;
            for (int c = 0; c < _channelCount; c++)
                _setChannelMute(_extModule, c, 0);
        }
    }

    public bool SeekOrder(int order)
    {
        lock (_sync)
        {
            if (_disposed || _module == IntPtr.Zero || _totalOrders <= 0) return false;
            int clamped = Math.Clamp(order, 0, _totalOrders - 1);
            OpenMptNative.openmpt_module_set_position_order_row(_module, clamped, 0);
            _ended = false;
            return true;
        }
    }

    public bool SetTrackerTempoFactor(double factor)
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _setTempoFactor is null) return false;
            return _setTempoFactor(_extModule, Math.Clamp(factor, 0.5, 2.0)) != 0;
        }
    }

    public bool SetTrackerPitchFactor(double factor)
    {
        lock (_sync)
        {
            if (_disposed || _extModule == IntPtr.Zero || _setPitchFactor is null) return false;
            return _setPitchFactor(_extModule, Math.Clamp(factor, 0.5, 2.0)) != 0;
        }
    }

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
            double bpm = OpenMptNative.openmpt_module_get_current_estimated_bpm(_module);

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

            // Build 9-row scrolling pattern matrix (-4..+4 around current row)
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
                _channelCount, bpm, speed, cells, levels, [.. rowViews], muted, _sampleNames, tempoFactor, pitchFactor);
        }
    }

    public void Dispose()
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
}
