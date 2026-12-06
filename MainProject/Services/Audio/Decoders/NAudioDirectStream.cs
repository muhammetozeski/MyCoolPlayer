using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>Instant direct NAudio / Windows Media Foundation streaming decoder for WAV, MP3, AIFF, M4A, AAC, WMA, MP4.</summary>
public sealed class NAudioDirectStream : IAudioTrackStream, IRichCultureMetadata
{
    readonly string _filePath;
    readonly object _sync = new();
    readonly WaveStream _waveStream;
    readonly ISampleProvider _outputProvider;
    readonly int _sourceSampleRate;
    readonly int _sourceChannels;
    readonly int _sourceBitsPerSample;
    ModernTrackMetadata? _probedMetadata;
    bool _disposed;
    volatile bool _ended;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);
    public string DecoderName { get; }
    public TimeSpan Duration { get; }
    public bool CanSeek => true;
    public bool IsEnded => _ended;
    public string? EmbeddedComment => _probedMetadata is { CleanComment.Length: > 0 } m ? m.CleanComment : null;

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
        _filePath = filePath;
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

        try
        {
            Duration = _waveStream.TotalTime;
            _sourceSampleRate = _waveStream.WaveFormat.SampleRate;
            _sourceChannels = _waveStream.WaveFormat.Channels;
            _sourceBitsPerSample = _waveStream.WaveFormat.BitsPerSample;
            ISampleProvider src = _waveStream.ToSampleProvider();

            if (src.WaveFormat.Channels == 1)
                src = new MonoToStereoSampleProvider(src);
            else if (src.WaveFormat.Channels > 2)
                src = new SurroundDownmixProvider(src);

            if (src.WaveFormat.SampleRate != AppConstants.MasterSampleRate)
                src = new WdlResamplingSampleProvider(src, AppConstants.MasterSampleRate);

            _outputProvider = src;
        }
        catch
        {
            _waveStream.Dispose();
            throw;
        }

        _probedMetadata = ModernTrackMetadataProbe.TryGetCached(filePath);
        if (_probedMetadata is null)
            _ = BeginBackgroundProbeAsync();
    }

    async Task BeginBackgroundProbeAsync()
    {
        var meta = await ModernTrackMetadataProbe.ProbeAsync(
            _filePath,
            _sourceSampleRate,
            _sourceChannels,
            _sourceBitsPerSample,
            Duration).ConfigureAwait(false);
        if (_disposed) return;
        _probedMetadata = meta;
        AudioEngine.RefreshActiveStreamMetadata(this, meta);
        Events.MainEvents.NotifyTrackMetadataUpdated(_filePath);
    }

    /// <inheritdoc />
    public RichCultureSnapshot GetCultureMetadata()
    {
        var meta = _probedMetadata ?? ModernTrackMetadataProbe.TryGetCached(_filePath);
        if (meta is not null)
            return ModernTrackMetadataProbe.ToCultureSnapshot(meta, Duration);

        string ext = Path.GetExtension(_filePath).TrimStart('.').ToLowerInvariant();
        return new RichCultureSnapshot(
            FormatKey: ext,
            Title: Path.GetFileNameWithoutExtension(_filePath),
            Artist: string.Empty,
            OriginalFileBytes: 0,
            DecodedPcmBytesPerSecond: Math.Max(32000, _sourceSampleRate * Math.Max(1, _sourceChannels) * 2));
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
}

/// <summary>Shared multi-channel (>2ch) to stereo ITU-R BS.775 downmixer preserving center/LFE/surround energy.</summary>
internal sealed class SurroundDownmixProvider(ISampleProvider source) : ISampleProvider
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
            int baseIdx = f * _ch;
            float l = _temp[baseIdx];
            float r = _temp[baseIdx + 1];
            if (_ch >= 3)
            {
                float c = _temp[baseIdx + 2] * 0.7071f;
                l += c;
                r += c;
            }
            if (_ch >= 6)
            {
                // 5.1+: ch3=LFE, ch4=SL, ch5=SR (plus optional ch6/ch7 back surround)
                float lfe = _temp[baseIdx + 3] * 0.35f;
                l += lfe + _temp[baseIdx + 4] * 0.7071f;
                r += lfe + _temp[baseIdx + 5] * 0.7071f;
                if (_ch >= 8)
                {
                    l += _temp[baseIdx + 6] * 0.5f;
                    r += _temp[baseIdx + 7] * 0.5f;
                }
            }
            else if (_ch >= 4)
            {
                l += _temp[baseIdx + 3] * 0.5f;
                r += _temp[baseIdx + 3] * 0.5f;
            }
            const float norm = 0.75f;
            buffer[offset + f * 2] = l * norm;
            buffer[offset + f * 2 + 1] = r * norm;
        }
        return readFrames * 2;
    }
}
