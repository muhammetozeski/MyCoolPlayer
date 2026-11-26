using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>Instant direct NAudio / Windows Media Foundation streaming decoder for WAV, MP3, AIFF, M4A, AAC, WMA, MP4.</summary>
public sealed class NAudioDirectStream : IAudioTrackStream
{
    readonly object _sync = new();
    readonly WaveStream _waveStream;
    readonly ISampleProvider _outputProvider;
    bool _disposed;
    bool _ended;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);
    public string DecoderName { get; }
    public TimeSpan Duration { get; }
    public bool CanSeek => true;
    public bool IsEnded => _ended;
    public string? EmbeddedComment => null;

    public TimeSpan Position
    {
        get
        {
            lock (_sync)
            {
                return _disposed ? TimeSpan.Zero : _waveStream.CurrentTime;
            }
        }
    }

    public NAudioDirectStream(string filePath)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is ".wav" or ".aiff" or ".aif" or ".mp3")
        {
            _waveStream = new AudioFileReader(filePath);
            DecoderName = $"NAudio ({ext.TrimStart('.').ToUpperInvariant()})";
        }
        else
        {
            _waveStream = new MediaFoundationReader(filePath);
            DecoderName = $"MediaFoundation ({ext.TrimStart('.').ToUpperInvariant()})";
        }

        Duration = _waveStream.TotalTime;
        ISampleProvider src = _waveStream.ToSampleProvider();

        if (src.WaveFormat.Channels == 1)
            src = new MonoToStereoSampleProvider(src);
        else if (src.WaveFormat.Channels > 2)
            src = new DownmixToStereoProvider(src);

        if (src.WaveFormat.SampleRate != AppConstants.MasterSampleRate)
            src = new WdlResamplingSampleProvider(src, AppConstants.MasterSampleRate);

        _outputProvider = src;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_disposed || _ended) return 0;
            int read = _outputProvider.Read(buffer, offset, count);
            if (read == 0) _ended = true;
            return read;
        }
    }

    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            if (_disposed) return;
            TimeSpan clamped = TimeSpan.FromSeconds(Math.Clamp(position.TotalSeconds, 0, Math.Max(0, Duration.TotalSeconds)));
            _waveStream.CurrentTime = clamped;
            _ended = false;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _waveStream.Dispose();
        }
    }

    sealed class DownmixToStereoProvider(ISampleProvider source) : ISampleProvider
    {
        readonly int _ch = source.WaveFormat.Channels;
        float[] _temp = [];
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 2);

        public int Read(float[] buffer, int offset, int count)
        {
            int frames = count / 2;
            int needed = frames * _ch;
            if (_temp.Length < needed) _temp = new float[needed];
            int read = source.Read(_temp, 0, needed);
            int readFrames = read / _ch;
            for (int f = 0; f < readFrames; f++)
            {
                buffer[offset + f * 2] = _temp[f * _ch];
                buffer[offset + f * 2 + 1] = _temp[f * _ch + 1];
            }
            return readFrames * 2;
        }
    }
}
