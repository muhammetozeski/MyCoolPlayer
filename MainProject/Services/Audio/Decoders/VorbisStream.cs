using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NVorbis;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>Ultra-fast zero-process OGG Vorbis streaming decoder using NVorbis.</summary>
public sealed class VorbisStream : IAudioTrackStream, IRichCultureMetadata
{
    const bool IsLogEnabled = true;

    readonly string _filePath;
    readonly object _sync = new();
    readonly VorbisReader _reader;
    readonly ISampleProvider _outputProvider;
    readonly int _sourceSampleRate;
    readonly int _sourceChannels;
    ModernTrackMetadata? _probedMetadata;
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
        _filePath = filePath;
        try
        {
            _reader = new VorbisReader(filePath);
        }
        catch (IOException ioEx)
        {
            LogSafely($"NVorbis direct open hit sharing lock on '{Path.GetFileName(filePath)}'; retrying via shared FileStream: {ioEx.Message}", isRun: IsLogEnabled);
            FileStream? sharedFs = null;
            try
            {
                sharedFs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                _reader = new VorbisReader(sharedFs, closeOnDispose: true);
                sharedFs = null;
            }
            finally
            {
                sharedFs?.Dispose();
            }
        }
        Dictionary<string, IReadOnlyList<string>>? tagSnapshot;
        try
        {
            Duration = _reader.TotalTime;
            _sourceSampleRate = _reader.SampleRate;
            _sourceChannels = _reader.Channels;
            tagSnapshot = _reader.Tags.All.ToDictionary(static kv => kv.Key, static kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            string rawComments = string.Join(" | ", _reader.Tags.All.Where(kv => kv.Key.Equals("COMMENT", StringComparison.OrdinalIgnoreCase)).SelectMany(kv => kv.Value));
            EmbeddedComment = ModernTrackMetadataProbe.StripInternalGuidStamp(rawComments);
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

        _probedMetadata = ModernTrackMetadataProbe.TryGetCached(filePath);
        if (_probedMetadata is null)
            _ = BeginBackgroundProbeAsync(tagSnapshot);
        Log($"Opened NVorbis stream for '{Path.GetFileName(filePath)}' ({_sourceSampleRate}Hz, {_sourceChannels}ch, {Duration.TotalSeconds:F1}s)", isRun: IsLogEnabled);
    }

    async Task BeginBackgroundProbeAsync(IReadOnlyDictionary<string, IReadOnlyList<string>>? vorbisTags)
    {
        try
        {
            var meta = await ModernTrackMetadataProbe.ProbeAsync(
                _filePath,
                _sourceSampleRate,
                _sourceChannels,
                fallbackBitsPerSample: 0,
                fallbackDuration: Duration,
                vorbisTags: vorbisTags).ConfigureAwait(false);
            if (_disposed) return;
            _probedMetadata = meta;
            AudioEngine.RefreshActiveStreamMetadata(this, meta);
            Events.MainEvents.NotifyTrackMetadataUpdated(_filePath);
        }
        catch (Exception ex)
        {
            LogSafely($"VorbisStream background metadata probe failed for '{Path.GetFileName(_filePath)}': {ex.Message}", isRun: IsLogEnabled);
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
