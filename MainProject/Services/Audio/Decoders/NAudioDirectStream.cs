using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>Instant direct NAudio / Windows Media Foundation streaming decoder for WAV, MP3, AIFF, M4A, AAC, WMA, MP4.</summary>
public sealed class NAudioDirectStream : IAudioTrackStream, IRichCultureMetadata
{
    const bool IsLogEnabled = true;

    readonly string _filePath;
    readonly object _sync = new();
    readonly WaveStream _waveStream;
    readonly Stream? _ownedSharedFileStream;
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
        string extUpper = ext.TrimStart('.').ToUpperInvariant();
        if (string.IsNullOrEmpty(extUpper)) extUpper = "RAW";

        (_waveStream, DecoderName, _ownedSharedFileStream) = OpenWaveStreamWithNestedRecovery(filePath, ext, extUpper);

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
            try { _waveStream.Dispose(); } catch { }
            try { _ownedSharedFileStream?.Dispose(); } catch { }
            throw;
        }

        _probedMetadata = ModernTrackMetadataProbe.TryGetCached(filePath);
        if (_probedMetadata is null)
            _ = BeginBackgroundProbeAsync();
        Log($"Opened {DecoderName} for '{Path.GetFileName(filePath)}' ({_sourceSampleRate}Hz, {_sourceChannels}ch, {Duration.TotalSeconds:F1}s)", isRun: IsLogEnabled);
    }

    static (WaveStream Stream, string Label, Stream? OwnedFileStream) OpenWaveStreamWithNestedRecovery(string filePath, string ext, string extUpper)
    {
        bool preferDirectReader = ext is ".wav" or ".aiff" or ".aif" or ".mp3";
        try
        {
            if (preferDirectReader)
                return (new AudioFileReader(filePath), $"NAudio ({extUpper})", null);

            return (new MediaFoundationReader(filePath), $"MediaFoundation ({extUpper})", null);
        }
        catch (Exception primaryEx)
        {
            LogSafely(
                $"NAudioDirectStream Tier 1 ({(preferDirectReader ? "AudioFileReader" : "MediaFoundationReader")}) failed for '{Path.GetFileName(filePath)}'; attempting Tier 2 cross-reader fallback: {primaryEx.Message}",
                isRun: IsLogEnabled);
            try
            {
                if (preferDirectReader)
                    return (new MediaFoundationReader(filePath), $"MediaFoundation ({extUpper})", null);

                return (new AudioFileReader(filePath), $"NAudio ({extUpper})", null);
            }
            catch (Exception secondaryEx)
            {
                LogSafely(
                    $"NAudioDirectStream Tier 2 failed for '{Path.GetFileName(filePath)}'; attempting Tier 3 shared FileStream reader: {secondaryEx.Message}",
                    isRun: IsLogEnabled);
                FileStream? sharedFs = null;
                try
                {
                    sharedFs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    WaveStream sharedReader = ext switch
                    {
                        ".mp3" => new Mp3FileReader(sharedFs),
                        ".aiff" or ".aif" => new AiffFileReader(sharedFs),
                        _ => new WaveFileReader(sharedFs)
                    };
                    FileStream owned = sharedFs;
                    sharedFs = null;
                    return (sharedReader, $"NAudio Shared ({extUpper})", owned);
                }
                catch (Exception tertiaryEx)
                {
                    sharedFs?.Dispose();
                    throw new AggregateException(
                        $"All 3 NAudioDirectStream reader tiers failed for '{Path.GetFileName(filePath)}'.",
                        primaryEx,
                        secondaryEx,
                        tertiaryEx);
                }
            }
        }
    }

    async Task BeginBackgroundProbeAsync()
    {
        try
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
        catch (Exception ex)
        {
            LogSafely($"NAudioDirectStream background metadata probe failed for '{Path.GetFileName(_filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }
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
            try { _waveStream.Dispose(); }
            catch (Exception ex) { LogSafely($"NAudioDirectStream waveStream dispose failed: {ex.Message}", isRun: IsLogEnabled); }
            try { _ownedSharedFileStream?.Dispose(); }
            catch (Exception ex) { LogSafely($"NAudioDirectStream shared stream dispose failed: {ex.Message}", isRun: IsLogEnabled); }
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
