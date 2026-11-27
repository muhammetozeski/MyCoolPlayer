using System.Runtime.InteropServices;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>P/Invoke bindings for libcodec2.dll integrated directly from Codec2Player.</summary>
internal static partial class Codec2Native
{
    const string Dll = "libcodec2";

    [LibraryImport(Dll)]
    public static partial IntPtr codec2_create(int mode);

    [LibraryImport(Dll)]
    public static partial void codec2_destroy(IntPtr codec2State);

    [LibraryImport(Dll)]
    public static partial void codec2_decode(IntPtr codec2State, short[] speechOut, byte[] bits);

    [LibraryImport(Dll)]
    public static partial int codec2_samples_per_frame(IntPtr codec2State);

    [LibraryImport(Dll)]
    public static partial int codec2_bits_per_frame(IntPtr codec2State);

    public static string ModeName(int mode) => mode switch
    {
        0 => "3200",
        1 => "2400",
        2 => "1600",
        3 => "1400",
        4 => "1300",
        5 => "1200",
        8 => "700C",
        10 => "450",
        11 => "450PWB",
        _ => $"mode {mode}",
    };
}

/// <summary>Direct native Codec 2 (.c2) decoder upsampled to 48kHz stereo float with instant seeking.</summary>
public sealed class Codec2Stream : IAudioTrackStream
{
    static readonly byte[] Magic = [0xC0, 0xDE, 0xC2];
    const int HeaderSize = 7;
    const int ModeOffset = 5;

    readonly float[] _monoSamples;
    readonly int _sourceSampleRate;
    readonly double _stepRatio;
    readonly string _modeLabel;
    readonly object _sync = new();
    double _sourcePosition;
    volatile bool _ended;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);
    public string DecoderName => $"libcodec2 ({_modeLabel} bps)";
    public TimeSpan Duration { get; }
    public bool CanSeek => true;
    public bool IsEnded => _ended;
    public string? EmbeddedComment => $"Codec 2 ultra-low-bitrate stream • Mode {_modeLabel} • {_sourceSampleRate} Hz";

    public TimeSpan Position
    {
        get
        {
            lock (_sync)
            {
                return TimeSpan.FromSeconds(_sourcePosition / _sourceSampleRate);
            }
        }
    }

    public Codec2Stream(string filePath)
    {
        byte[] data = File.ReadAllBytes(filePath);
        if (data.Length < HeaderSize || data[0] != Magic[0] || data[1] != Magic[1] || data[2] != Magic[2])
            throw new InvalidDataException("Not a valid Codec 2 (.c2) file (missing C0 DE C2 header).");

        int mode = data[ModeOffset];
        _modeLabel = Codec2Native.ModeName(mode);
        _sourceSampleRate = mode == 11 ? 16000 : 8000;
        _stepRatio = (double)_sourceSampleRate / AppConstants.MasterSampleRate;

        IntPtr codec = Codec2Native.codec2_create(mode);
        if (codec == IntPtr.Zero)
            throw new InvalidOperationException($"libcodec2 could not initialize mode {_modeLabel}.");

        try
        {
            int samplesPerFrame = Codec2Native.codec2_samples_per_frame(codec);
            int bytesPerFrame = (Codec2Native.codec2_bits_per_frame(codec) + 7) / 8;
            if (samplesPerFrame <= 0 || bytesPerFrame <= 0)
                throw new InvalidOperationException("libcodec2 reported invalid frame dimensions.");

            int frameCount = (data.Length - HeaderSize) / bytesPerFrame;
            _monoSamples = new float[checked(frameCount * samplesPerFrame)];
            byte[] bits = new byte[bytesPerFrame];
            short[] speech = new short[samplesPerFrame];

            for (int f = 0; f < frameCount; f++)
            {
                Array.Copy(data, HeaderSize + f * bytesPerFrame, bits, 0, bytesPerFrame);
                Codec2Native.codec2_decode(codec, speech, bits);
                int dstBase = f * samplesPerFrame;
                for (int s = 0; s < samplesPerFrame; s++)
                    _monoSamples[dstBase + s] = speech[s] / 32768f;
            }

            Duration = TimeSpan.FromSeconds((double)_monoSamples.Length / _sourceSampleRate);
        }
        finally
        {
            Codec2Native.codec2_destroy(codec);
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_ended) return 0;
            if (_monoSamples.Length == 0)
            {
                _ended = true;
                return 0;
            }
            int framesRequested = count / 2;
            int framesWritten = 0;

            for (int i = 0; i < framesRequested; i++)
            {
                int idx = (int)_sourcePosition;
                if (idx >= _monoSamples.Length)
                {
                    _ended = true;
                    break;
                }

                float s0 = _monoSamples[idx];
                float s1 = idx + 1 < _monoSamples.Length ? _monoSamples[idx + 1] : s0;
                float frac = (float)(_sourcePosition - idx);
                float sample = s0 + (s1 - s0) * frac;

                buffer[offset + i * 2] = sample;
                buffer[offset + i * 2 + 1] = sample;
                _sourcePosition += _stepRatio;
                framesWritten++;
            }

            return framesWritten * 2;
        }
    }

    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            double clamped = Math.Clamp(position.TotalSeconds, 0, Duration.TotalSeconds);
            _sourcePosition = clamped * _sourceSampleRate;
            _ended = false;
        }
    }

    public void Dispose() { }
}
