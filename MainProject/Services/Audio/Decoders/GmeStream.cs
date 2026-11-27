using System.Runtime.InteropServices;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>P/Invoke bindings for Game_Music_Emu (libgme.dll): .spc, .nsf, .gbs, .vgm, .vgz, .ay, .sap, .hes, .kss.</summary>
internal static class GmeNative
{
    const string Dll = "libgme";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr gme_open_data(byte[] data, int size, out IntPtr emuOut, int sampleRate);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern void gme_delete(IntPtr emu);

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
        public int i4, i5, i6, i7, i8, i9, i10, i11, i12, i13, i14, i15;
        public IntPtr system;
        public IntPtr game;
        public IntPtr song;
        public IntPtr author;
        public IntPtr copyright;
        public IntPtr comment;
        public IntPtr dumper;
    }
}

/// <summary>Zero-latency native Game_Music_Emu streaming decoder for SNES (.spc), NES (.nsf), Game Boy (.gbs), VGM, etc.</summary>
public sealed class GmeStream : IAudioTrackStream
{
    readonly object _sync = new();
    IntPtr _emu;
    bool _disposed;
    volatile bool _ended;
    short[] _scratch = new short[4096];
    TimeSpan _duration;
    string _systemName = "Chiptune";
    string? _comment;
    readonly int _subsongCount;
    int _currentSubsong;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);
    public string DecoderName => $"libgme ({_systemName})";
    public TimeSpan Duration => _duration;
    public bool CanSeek => true;
    public bool IsEnded => _ended;
    public string? EmbeddedComment => _comment;
    public int SubsongCount => _subsongCount;
    public int CurrentSubsong => _currentSubsong;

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

    public GmeStream(string filePath)
    {
        byte[] data = File.ReadAllBytes(filePath);
        IntPtr err = GmeNative.gme_open_data(data, data.Length, out _emu, AppConstants.MasterSampleRate);
        if (err != IntPtr.Zero || _emu == IntPtr.Zero)
        {
            string msg = err != IntPtr.Zero ? Marshal.PtrToStringAnsi(err) ?? "GME error" : "GME open failed";
            throw new InvalidDataException($"libgme failed to open '{Path.GetFileName(filePath)}': {msg}");
        }

        try
        {
            _subsongCount = Math.Max(1, GmeNative.gme_track_count(_emu));
            LoadSubsongLocked(0);
        }
        catch
        {
            GmeNative.gme_delete(_emu);
            _emu = IntPtr.Zero;
            throw;
        }
    }

    void LoadSubsongLocked(int index)
    {
        _currentSubsong = Math.Clamp(index, 0, Math.Max(0, _subsongCount - 1));
        int playLengthMs = 180_000;
        _systemName = "Chiptune";
        _comment = null;

        if (GmeNative.gme_track_info(_emu, out IntPtr infoPtr, _currentSubsong) == IntPtr.Zero && infoPtr != IntPtr.Zero)
        {
            try
            {
                var info = Marshal.PtrToStructure<GmeNative.GmeInfo>(infoPtr);
                if (info.play_length > 0) playLengthMs = info.play_length;
                else if (info.length > 0) playLengthMs = info.length;
                else if (info.intro_length + info.loop_length * 2 > 0)
                    playLengthMs = info.intro_length + info.loop_length * 2;

                string? sys = Marshal.PtrToStringUTF8(info.system);
                if (!string.IsNullOrWhiteSpace(sys)) _systemName = sys;

                List<string> notes = [];
                string? game = Marshal.PtrToStringUTF8(info.game);
                string? song = Marshal.PtrToStringUTF8(info.song);
                string? author = Marshal.PtrToStringUTF8(info.author);
                string? comment = Marshal.PtrToStringUTF8(info.comment);
                if (!string.IsNullOrWhiteSpace(game)) notes.Add($"Game: {game}");
                if (!string.IsNullOrWhiteSpace(song)) notes.Add($"Track: {song}");
                if (!string.IsNullOrWhiteSpace(author)) notes.Add($"Composer: {author}");
                if (!string.IsNullOrWhiteSpace(comment)) notes.Add(comment);
                if (notes.Count > 0) _comment = string.Join(" • ", notes);
            }
            finally
            {
                GmeNative.gme_free_info(infoPtr);
            }
        }

        _duration = TimeSpan.FromMilliseconds(Math.Max(5000, playLengthMs));
        GmeNative.gme_start_track(_emu, _currentSubsong);
        GmeNative.gme_set_fade(_emu, Math.Max(1000, playLengthMs - 4000));
        _ended = false;
    }

    public bool SelectSubsong(int index)
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero || _subsongCount <= 1) return false;
            LoadSubsongLocked(index);
            return true;
        }
    }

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
            if (count <= 0) return 0;
            if (_scratch.Length < count) _scratch = new short[count];
            IntPtr err = GmeNative.gme_play(_emu, count, _scratch);
            if (err != IntPtr.Zero)
            {
                _ended = true;
                return 0;
            }

            for (int i = 0; i < count; i++)
                buffer[offset + i] = _scratch[i] / 32768f;

            return count;
        }
    }

    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            if (_disposed || _emu == IntPtr.Zero) return;
            int targetMs = (int)Math.Clamp(position.TotalMilliseconds, 0, _duration.TotalMilliseconds);
            GmeNative.gme_seek(_emu, targetMs);
            _ended = false;
        }
    }

    public void Dispose()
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
}
