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
    readonly object _sync = new();
    IntPtr _module;
    bool _disposed;
    bool _ended;
    TimeSpan _duration;
    readonly string _trackerType;
    readonly string _songTitle;
    readonly string _comments;
    readonly int _channelCount;
    readonly int _totalOrders;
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

        // High-quality 8-tap sinc interpolation + crisp stereo separation
        OpenMptNative.openmpt_module_set_render_param(_module, 4, 8);   // INTERPOLATIONFILTER_LENGTH = 8
        OpenMptNative.openmpt_module_set_render_param(_module, 2, 100); // STEREOSEPARATION = 100%

        _duration = TimeSpan.FromSeconds(Math.Max(0.1, OpenMptNative.openmpt_module_get_duration_seconds(_module)));
        _trackerType = OpenMptNative.GetMetadataString(_module, "type_long");
        if (string.IsNullOrWhiteSpace(_trackerType))
            _trackerType = OpenMptNative.GetMetadataString(_module, "type").ToUpperInvariant();
        _songTitle = OpenMptNative.GetMetadataString(_module, "title");
        _comments = OpenMptNative.GetMetadataString(_module, "message_raw");
        if (string.IsNullOrWhiteSpace(_comments))
            _comments = OpenMptNative.GetMetadataString(_module, "message");
        _channelCount = Math.Max(1, OpenMptNative.openmpt_module_get_num_channels(_module));
        _totalOrders = Math.Max(1, OpenMptNative.openmpt_module_get_num_orders(_module));
        _subsongCount = Math.Max(1, OpenMptNative.openmpt_module_get_num_subsongs(_module));
        _currentSubsong = 0;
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
            _ended = false;
            return true;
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
            for (int ch = 0; ch < visibleChannels; ch++)
            {
                cells[ch] = OpenMptNative.FormatCell(_module, pattern, row, ch);
                levels[ch] = OpenMptNative.openmpt_module_get_current_channel_vu_mono(_module, ch);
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

            return new TrackerSnapshot(
                _trackerType, _songTitle, _comments,
                order, _totalOrders, pattern, row, rows,
                _channelCount, bpm, speed, cells, levels, [.. rowViews]);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            if (_module != IntPtr.Zero)
            {
                OpenMptNative.openmpt_module_destroy(_module);
                _module = IntPtr.Zero;
            }
        }
    }
}
