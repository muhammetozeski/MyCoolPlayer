using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NVorbis;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>Ultra-fast zero-process OGG Vorbis streaming decoder using NVorbis.</summary>
public sealed class VorbisStream : IAudioTrackStream
{
    readonly object _sync = new();
    readonly VorbisReader _reader;
    readonly ISampleProvider _outputProvider;
    bool _disposed;
    volatile bool _ended;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);
    public string DecoderName => "NVorbis (Direct)";
    public TimeSpan Duration { get; }
    public bool CanSeek => true;
    public bool IsEnded => _ended;
    public string? EmbeddedComment { get; }

    public TimeSpan Position
    {
        get
        {
            lock (_sync)
            {
                return _disposed ? TimeSpan.Zero : _reader.TimePosition;
            }
        }
    }

    public VorbisStream(string filePath)
    {
        _reader = new VorbisReader(filePath);
        try
        {
            Duration = _reader.TotalTime;
            EmbeddedComment = string.Join(" | ", _reader.Tags.All.Where(kv => kv.Key.Equals("COMMENT", StringComparison.OrdinalIgnoreCase)).SelectMany(kv => kv.Value));
            if (string.IsNullOrWhiteSpace(EmbeddedComment)) EmbeddedComment = null;

            ISampleProvider src = new VorbisSampleAdapter(_reader);
            if (_reader.Channels == 1)
                src = new MonoToStereoSampleProvider(src);
            else if (_reader.Channels > 2)
                src = new SurroundDownmixProvider(src);
            if (_reader.SampleRate != AppConstants.MasterSampleRate)
                src = new WdlResamplingSampleProvider(src, AppConstants.MasterSampleRate);

            _outputProvider = src;
        }
        catch
        {
            _reader.Dispose();
            throw;
        }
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
            TimeSpan clamped = TimeSpan.FromSeconds(Math.Clamp(position.TotalSeconds, 0, Math.Max(0, Duration.TotalSeconds - 0.01)));
            _reader.TimePosition = clamped;
            _ended = false;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _reader.Dispose();
        }
    }

    sealed class VorbisSampleAdapter(VorbisReader reader) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(reader.SampleRate, reader.Channels);
        public int Read(float[] buffer, int offset, int count) => reader.ReadSamples(buffer, offset, count);
    }
}
