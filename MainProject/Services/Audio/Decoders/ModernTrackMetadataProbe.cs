using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MyCoolPlayer.MainProject.Localization;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>
/// Resolved tag, stream, and lyric metadata for modern digital and lossless audio containers
/// (<c>.mp3</c>, <c>.opus</c>, <c>.flac</c>, <c>.ogg</c>, <c>.m4a</c>, <c>.aac</c>, <c>.wav</c>, <c>.wma</c>, <c>.ape</c>, <c>.wv</c>).
/// </summary>
public sealed record ModernTrackMetadata(
    string FilePath,
    string FormatKey,
    long FileSizeBytes,
    TimeSpan Duration,
    string Title,
    string Artist,
    string Album,
    string AlbumArtist,
    uint Year,
    string Genre,
    string TrackAndDisc,
    string Composer,
    string CleanComment,
    string RawComment,
    string CodecDescription,
    string Encoder,
    int BitrateKbps,
    int SampleRateHz,
    int BitsPerSample,
    int Channels,
    string ReplayGain,
    string PlainLyrics,
    IReadOnlyList<SyncedLyricLine> SyncedLyrics);

/// <summary>
/// Extracts and caches rich audio tags, technical stream properties, and embedded lyrics using
/// TagLibSharp, optional NVorbis VorbisComments, and a single-pass <c>ffprobe -of json</c> fallback.
/// </summary>
public static partial class ModernTrackMetadataProbe
{
    const bool IsLogEnabled = true;
    const int MaxCacheEntries = 64;
    const int FfprobeTimeoutMs = 2200;

    static readonly Lock CacheLock = new();
    static readonly Dictionary<string, (long LastWriteTicks, ModernTrackMetadata Data)> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly LinkedList<string> LruOrder = new();

    [GeneratedRegex(@"⧇([0-9a-fA-F]{32}|[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})⧇", RegexOptions.Compiled)]
    private static partial Regex InternalGuidStampRegex();

    [GeneratedRegex(@"\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]", RegexOptions.Compiled)]
    private static partial Regex EmbeddedLrcRegex();

    /// <summary>Returns cached metadata immediately when valid for the file's current write timestamp; otherwise null.</summary>
    /// <param name="filePath">Full path to the audio file.</param>
    /// <returns>Cached <see cref="ModernTrackMetadata"/> or null.</returns>
    public static ModernTrackMetadata? TryGetCached(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        long ticks = SafeGetLastWriteTicks(filePath);
        if (ticks <= 0) return null;

        lock (CacheLock)
        {
            if (Cache.TryGetValue(filePath, out var entry) && entry.LastWriteTicks == ticks)
                return entry.Data;
        }
        return null;
    }

    /// <summary>Evicts cached metadata for <paramref name="filePath"/> after tag edits so the next read reflects updated tags.</summary>
    /// <param name="filePath">Full path to the modified audio file.</param>
    public static void InvalidateCache(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return;
        lock (CacheLock)
            Cache.Remove(filePath);
    }

    /// <summary>
    /// Performs an ultra-fast (~1 ms) in-process TagLib header duration and comment peek without spawning external <c>ffprobe.exe</c>,
    /// ensuring streaming decoders such as <see cref="FfmpegPipeStream"/> expose valid seek-bar duration on frame 0.
    /// </summary>
    /// <param name="filePath">Full path to the audio file.</param>
    /// <param name="duration">Resolved container duration when available.</param>
    /// <param name="cleanComment">Resolved clean comment without internal GUID delimiters.</param>
    /// <returns><see langword="true"/> when a positive duration was read from container headers.</returns>
    public static bool TryPeekFastHeaderDuration(string filePath, out TimeSpan duration, out string? cleanComment)
    {
        duration = TimeSpan.Zero;
        cleanComment = null;
        if (string.IsNullOrWhiteSpace(filePath))
            return false;

        if (TryGetCached(filePath) is { } cached)
        {
            duration = cached.Duration;
            cleanComment = cached.CleanComment;
            return duration > TimeSpan.Zero;
        }

        try
        {
            using TagLib.File tagFile = OpenTagLibWithRecovery(filePath);
            if (tagFile.Properties is { Duration.Ticks: > 0 } properties)
                duration = properties.Duration;
            if (tagFile.Tag is { Comment: { Length: > 0 } rawComment })
                cleanComment = StripInternalGuidStamp(rawComment);
            return duration > TimeSpan.Zero;
        }
        catch (Exception ex)
        {
            LogSafely($"Fast header duration peek skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            return false;
        }
    }

    /// <summary>Probes or retrieves cached metadata synchronously on a worker thread.</summary>
    /// <param name="filePath">Full path to the audio file.</param>
    /// <param name="fallbackSampleRate">Known stream sample rate if already opened by a decoder.</param>
    /// <param name="fallbackChannels">Known stream channel count if already opened by a decoder.</param>
    /// <param name="fallbackBitsPerSample">Known stream bit depth if already opened by a decoder.</param>
    /// <param name="fallbackDuration">Known stream duration if already opened by a decoder.</param>
    /// <param name="vorbisTags">Optional raw Vorbis comment map from <c>NVorbis</c>.</param>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>Resolved <see cref="ModernTrackMetadata"/>.</returns>
    public static async Task<ModernTrackMetadata> ProbeAsync(
        string filePath,
        int fallbackSampleRate = 0,
        int fallbackChannels = 0,
        int fallbackBitsPerSample = 0,
        TimeSpan fallbackDuration = default,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? vorbisTags = null,
        CancellationToken ct = default)
    {
        if (TryGetCached(filePath) is { } cached)
            return cached;

        long writeTicks = SafeGetLastWriteTicks(filePath);
        FileInfo fi = new(filePath);
        long fileBytes = fi.Exists ? Math.Max(0L, fi.Length) : 0L;
        string ext = Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant();

        string title = string.Empty;
        string artist = string.Empty;
        string album = string.Empty;
        string albumArtist = string.Empty;
        uint year = 0;
        string genre = string.Empty;
        uint trackNum = 0, trackCount = 0, discNum = 0, discCount = 0;
        string composer = string.Empty;
        string rawComment = string.Empty;
        string lyrics = string.Empty;
        string encoder = string.Empty;
        string codecDesc = string.Empty;
        string replayGain = string.Empty;
        int bitrateKbps = 0;
        int sampleRate = fallbackSampleRate;
        int bitsPerSample = fallbackBitsPerSample;
        int channels = fallbackChannels;
        TimeSpan duration = fallbackDuration;

        // 1. TagLibSharp fast in-process tag & properties inspection (with nested shared-handle & corrupt-header recovery)
        try
        {
            using TagLib.File tf = OpenTagLibWithRecovery(filePath);
            if (tf.Tag is { } tag)
            {
                title = FirstNonEmpty(tag.Title);
                artist = JoinClean(tag.Performers);
                albumArtist = JoinClean(tag.AlbumArtists);
                album = FirstNonEmpty(tag.Album);
                year = tag.Year;
                genre = JoinClean(tag.Genres);
                trackNum = tag.Track;
                trackCount = tag.TrackCount;
                discNum = tag.Disc;
                discCount = tag.DiscCount;
                composer = JoinClean(tag.Composers);
                rawComment = FirstNonEmpty(tag.Comment);
                lyrics = FirstNonEmpty(tag.Lyrics);

                if (!double.IsNaN(tag.ReplayGainTrackGain))
                    replayGain = $"{tag.ReplayGainTrackGain:+0.00;-0.00;0.00} dB (Track)";
                else if (!double.IsNaN(tag.ReplayGainAlbumGain))
                    replayGain = $"{tag.ReplayGainAlbumGain:+0.00;-0.00;0.00} dB (Album)";

                encoder = ExtractEncoderFromTagLib(tf);
            }

            if (tf.Properties is { } props)
            {
                if (props.Duration > TimeSpan.Zero && duration <= TimeSpan.Zero)
                    duration = props.Duration;
                if (props.AudioBitrate > 0)
                    bitrateKbps = props.AudioBitrate;
                if (props.AudioSampleRate > 0)
                    sampleRate = props.AudioSampleRate;
                if (props.BitsPerSample > 0)
                    bitsPerSample = props.BitsPerSample;
                if (props.AudioChannels > 0)
                    channels = props.AudioChannels;

                string codecs = string.Join(", ", props.Codecs
                    .Where(static c => c is not null && (c.MediaTypes & TagLib.MediaTypes.Audio) != 0)
                    .Select(static c => c.Description?.Trim())
                    .Where(static d => !string.IsNullOrWhiteSpace(d))!);
                if (!string.IsNullOrWhiteSpace(codecs))
                    codecDesc = codecs;
            }
        }
        catch (Exception ex)
        {
            LogSafely($"TagLib metadata read skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }

        // 2. Merge optional NVorbis VorbisComment tags
        if (vorbisTags is not null)
        {
            if (string.IsNullOrWhiteSpace(title)) title = ReadTag(vorbisTags, "TITLE");
            if (string.IsNullOrWhiteSpace(artist)) artist = ReadTag(vorbisTags, "ARTIST");
            if (string.IsNullOrWhiteSpace(album)) album = ReadTag(vorbisTags, "ALBUM");
            if (string.IsNullOrWhiteSpace(albumArtist)) albumArtist = ReadTag(vorbisTags, "ALBUMARTIST", "ALBUM ARTIST");
            if (year == 0 && uint.TryParse(FirstFourDigits(ReadTag(vorbisTags, "DATE", "YEAR")), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint vy))
                year = vy;
            if (string.IsNullOrWhiteSpace(genre)) genre = ReadTag(vorbisTags, "GENRE");
            if (string.IsNullOrWhiteSpace(composer)) composer = ReadTag(vorbisTags, "COMPOSER");
            if (string.IsNullOrWhiteSpace(rawComment)) rawComment = ReadTag(vorbisTags, "COMMENT", "DESCRIPTION");
            if (string.IsNullOrWhiteSpace(lyrics)) lyrics = ReadTag(vorbisTags, "LYRICS", "UNSYNCEDLYRICS");
            if (string.IsNullOrWhiteSpace(encoder)) encoder = ReadTag(vorbisTags, "ENCODER", "VENDOR");
            if (string.IsNullOrWhiteSpace(replayGain)) replayGain = ReadTag(vorbisTags, "REPLAYGAIN_TRACK_GAIN", "R128_TRACK_GAIN");
        }

        // 3. Single-pass ffprobe JSON fallback/enrichment when duration, codec, or Opus/WebM/M4A tags are incomplete
        bool needsFfprobe = duration <= TimeSpan.Zero
            || sampleRate <= 0
            || channels <= 0
            || string.IsNullOrWhiteSpace(codecDesc)
            || ext is "opus" or "webm" or "mkv" or "mka" or "m4a" or "aac" or "ape" or "wv" or "mpc" or "tak" or "tta";

        if (needsFfprobe && !ct.IsCancellationRequested)
        {
            string? ffprobeJson = await FetchFfprobeJsonAsync(filePath, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(ffprobeJson))
            {
                ApplyFfprobeJson(
                    ffprobeJson,
                    ref duration,
                    ref bitrateKbps,
                    ref sampleRate,
                    ref bitsPerSample,
                    ref channels,
                    ref codecDesc,
                    ref encoder,
                    ref title,
                    ref artist,
                    ref album,
                    ref albumArtist,
                    ref year,
                    ref genre,
                    ref composer,
                    ref rawComment,
                    ref lyrics,
                    ref replayGain);
            }
        }

        if (bitrateKbps <= 0 && fileBytes > 0 && duration.TotalSeconds > 0.5)
            bitrateKbps = (int)Math.Round(fileBytes * 8.0 / duration.TotalSeconds / 1000.0);

        if (string.IsNullOrWhiteSpace(codecDesc))
            codecDesc = ext.ToUpperInvariant();

        // Opus RFC 7845 always decodes at 48 kHz internally even when header input rate differs
        if (ext == "opus" && sampleRate <= 0)
            sampleRate = 48000;

        string cleanComment = StripInternalGuidStamp(rawComment);
        string trackAndDisc = FormatTrackAndDisc(trackNum, trackCount, discNum, discCount);
        (string plainLyrics, IReadOnlyList<SyncedLyricLine> syncedLyrics) = ParseEmbeddedLyrics(lyrics);

        var metadata = new ModernTrackMetadata(
            FilePath: filePath,
            FormatKey: ext,
            FileSizeBytes: fileBytes,
            Duration: duration,
            Title: title,
            Artist: artist,
            Album: album,
            AlbumArtist: albumArtist,
            Year: year,
            Genre: genre,
            TrackAndDisc: trackAndDisc,
            Composer: composer,
            CleanComment: cleanComment,
            RawComment: rawComment,
            CodecDescription: codecDesc,
            Encoder: encoder,
            BitrateKbps: bitrateKbps,
            SampleRateHz: sampleRate,
            BitsPerSample: bitsPerSample,
            Channels: channels,
            ReplayGain: replayGain,
            PlainLyrics: plainLyrics,
            SyncedLyrics: syncedLyrics);

        if (writeTicks > 0)
            StoreInCache(filePath, writeTicks, metadata);

        return metadata;
    }

    /// <summary>Builds a localized <see cref="RichCultureSnapshot"/> from <paramref name="meta"/> using active <see cref="Strings"/> labels.</summary>
    /// <param name="meta">Resolved modern track metadata.</param>
    /// <param name="liveDuration">Current stream duration if more accurate than probed header duration.</param>
    /// <returns>Structured <see cref="RichCultureSnapshot"/> ready for <c>CulturePanel</c>.</returns>
    public static RichCultureSnapshot ToCultureSnapshot(ModernTrackMetadata meta, TimeSpan liveDuration = default)
    {
        TimeSpan effectiveDuration = liveDuration > TimeSpan.Zero ? liveDuration : meta.Duration;
        int sr = meta.SampleRateHz > 0 ? meta.SampleRateHz : AppConstants.MasterSampleRate;
        int ch = meta.Channels > 0 ? meta.Channels : AppConstants.MasterChannels;
        int bytesPerSample = meta.BitsPerSample >= 24 ? 3 : 2;
        int pcmBytesPerSec = Math.Max(32000, sr * ch * bytesPerSample);

        CompressionStats? compression = meta.FileSizeBytes > 0 && effectiveDuration.TotalSeconds > 0.5
            ? new CompressionStats(meta.FileSizeBytes, meta.FileSizeBytes, effectiveDuration, pcmBytesPerSec)
            : null;

        List<CultureField> fields = [];
        AddField(fields, Strings.MetaAlbum, meta.Album, "tags");
        AddField(fields, Strings.MetaArtist, meta.Artist, "tags");
        if (!string.IsNullOrWhiteSpace(meta.AlbumArtist) && !string.Equals(meta.AlbumArtist, meta.Artist, StringComparison.OrdinalIgnoreCase))
            AddField(fields, Strings.MetaAlbumArtist, meta.AlbumArtist, "tags");
        if (meta.Year > 0)
            AddField(fields, Strings.MetaYear, meta.Year.ToString(CultureInfo.InvariantCulture), "tags", monospace: true);
        AddField(fields, Strings.MetaGenre, meta.Genre, "tags");
        AddField(fields, Strings.MetaTrackDisc, meta.TrackAndDisc, "tags", monospace: true);
        AddField(fields, Strings.MetaComposer, meta.Composer, "tags");

        AddField(fields, Strings.MetaCodec, meta.CodecDescription, "stream");
        if (meta.BitrateKbps > 0)
            AddField(fields, Strings.MetaBitrate, $"{meta.BitrateKbps} kbps", "stream", monospace: true);
        if (meta.SampleRateHz > 0)
        {
            string depthSuffix = meta.BitsPerSample > 0 ? $" · {meta.BitsPerSample}-bit" : string.Empty;
            AddField(fields, Strings.MetaSampleRate, $"{meta.SampleRateHz:N0} Hz{depthSuffix}", "stream", monospace: true);
        }
        if (meta.Channels > 0)
        {
            string chText = meta.Channels switch
            {
                1 => "1 (Mono)",
                2 => "2 (Stereo)",
                6 => "6 (5.1 Surround)",
                8 => "8 (7.1 Surround)",
                _ => $"{meta.Channels} ch"
            };
            AddField(fields, Strings.MetaChannels, chText, "stream");
        }
        AddField(fields, Strings.MetaEncoder, meta.Encoder, "stream", monospace: true);
        AddField(fields, Strings.MetaReplayGain, meta.ReplayGain, "stream", monospace: true);

        List<CultureSection> sections = [];
        if (!string.IsNullOrWhiteSpace(meta.CleanComment))
            sections.Add(new CultureSection(Strings.MetaComment, CultureSectionKind.Text, meta.CleanComment));

        if (!string.IsNullOrWhiteSpace(meta.PlainLyrics) && meta.SyncedLyrics.Count == 0)
            sections.Add(new CultureSection(Strings.CultureTabLyrics, CultureSectionKind.Lyrics, meta.PlainLyrics));

        return new RichCultureSnapshot(
            FormatKey: meta.FormatKey,
            Title: meta.Title,
            Artist: meta.Artist,
            OriginalFileBytes: meta.FileSizeBytes,
            DecodedPcmBytesPerSecond: pcmBytesPerSec,
            Compression: compression,
            Fields: fields,
            Sections: sections,
            SyncedLyrics: meta.SyncedLyrics);
    }

    /// <summary>Removes internal <c>⧇&lt;guid&gt;⧇</c> identity stamps from user-facing tag comments.</summary>
    /// <param name="rawComment">Raw comment tag text.</param>
    /// <returns>Trimmed human-readable comment without internal GUID tokens.</returns>
    public static string StripInternalGuidStamp(string? rawComment)
    {
        if (string.IsNullOrWhiteSpace(rawComment)) return string.Empty;
        return InternalGuidStampRegex().Replace(rawComment, string.Empty).Trim();
    }

    static void AddField(List<CultureField> list, string label, string? value, string group, bool monospace = false)
    {
        if (!string.IsNullOrWhiteSpace(value))
            list.Add(new CultureField(label, value.Trim(), group, monospace));
    }

    static string ExtractEncoderFromTagLib(TagLib.File tf)
    {
        try
        {
            if (tf.GetTag(TagLib.TagTypes.Xiph, false) is TagLib.Ogg.XiphComment xiph)
            {
                string enc = FirstNonEmpty(xiph.GetFirstField("ENCODER"), xiph.VendorId);
                if (!string.IsNullOrWhiteSpace(enc)) return enc;
            }
            if (tf.GetTag(TagLib.TagTypes.Id3v2, false) is TagLib.Id3v2.Tag id3)
            {
                foreach (var frame in id3.GetFrames<TagLib.Id3v2.TextInformationFrame>())
                {
                    string fid = frame.FrameId.ToString();
                    if ((fid == "TSSE" || fid == "TENC") && frame.Text is { Length: > 0 })
                        return FirstNonEmpty(frame.Text[0]);
                }
            }
            if (tf.GetTag(TagLib.TagTypes.Apple, false) is TagLib.Mpeg4.AppleTag apple)
            {
                string tool = FirstNonEmpty(apple.GetDashBox("com.apple.iTunes", "tool"));
                if (!string.IsNullOrWhiteSpace(tool)) return tool;
            }
        }
        catch { }
        return string.Empty;
    }

    static TagLib.File OpenTagLibWithRecovery(string filePath)
    {
        try
        {
            return TagLib.File.Create(filePath);
        }
        catch (IOException ioEx)
        {
            LogSafely($"TagLib metadata open hit sharing lock on '{Path.GetFileName(filePath)}'; retrying via shared FileStream: {ioEx.Message}", isRun: IsLogEnabled);
            try
            {
                return TagLib.File.Create(new SharedReadOnlyTagAbstraction(filePath), TagLib.ReadStyle.Average);
            }
            catch (TagLib.CorruptFileException corruptEx)
            {
                LogSafely($"TagLib shared read hit corrupt audio header on '{Path.GetFileName(filePath)}'; salvaging tags with ReadStyle.None: {corruptEx.Message}", isRun: IsLogEnabled);
                return TagLib.File.Create(new SharedReadOnlyTagAbstraction(filePath), TagLib.ReadStyle.None);
            }
        }
        catch (TagLib.CorruptFileException corruptEx)
        {
            LogSafely($"TagLib open hit corrupt audio header on '{Path.GetFileName(filePath)}'; salvaging tags with ReadStyle.None: {corruptEx.Message}", isRun: IsLogEnabled);
            return TagLib.File.Create(new SharedReadOnlyTagAbstraction(filePath), TagLib.ReadStyle.None);
        }
    }

    sealed class SharedReadOnlyTagAbstraction(string filePath) : TagLib.File.IFileAbstraction
    {
        public string Name => filePath;
        public Stream ReadStream => new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        public Stream WriteStream => throw new NotSupportedException();
        public void CloseStream(Stream stream) => stream.Dispose();
    }

    static async Task<string?> FetchFfprobeJsonAsync(string filePath, CancellationToken ct)
    {
        string? ffprobe = NativeLibraryLoader.ResolveToolExecutable("ffprobe.exe");
        if (ffprobe is null || ct.IsCancellationRequested) return null;

        Stopwatch attempt1Sw = Stopwatch.StartNew();
        try
        {
            return await RunFfprobeOnceAsync(
                ffprobe,
                filePath,
                tolerantFlags: false,
                timeoutMs: FfprobeTimeoutMs,
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception primaryEx)
        {
            attempt1Sw.Stop();
            LogSafely(
                $"ffprobe primary JSON probe failed for '{Path.GetFileName(filePath)}' after {attempt1Sw.Elapsed.TotalMilliseconds:F1}ms; retrying with tolerant demux flags: {primaryEx.Message}",
                isRun: IsLogEnabled);

            Stopwatch attempt2Sw = Stopwatch.StartNew();
            try
            {
                string tolerantJson = await RunFfprobeOnceAsync(
                    ffprobe,
                    filePath,
                    tolerantFlags: true,
                    timeoutMs: FfprobeTimeoutMs + 800,
                    ct).ConfigureAwait(false);
                attempt2Sw.Stop();
                LogSafely(
                    $"ffprobe tolerant fallback succeeded for '{Path.GetFileName(filePath)}' in {attempt2Sw.Elapsed.TotalMilliseconds:F1}ms.",
                    isRun: IsLogEnabled);
                return tolerantJson;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception fallbackEx)
            {
                attempt2Sw.Stop();
                LogSafely(
                    $"ffprobe tolerant JSON fallback also failed for '{Path.GetFileName(filePath)}' after {attempt2Sw.Elapsed.TotalMilliseconds:F1}ms: {fallbackEx.Message}",
                    isRun: IsLogEnabled);
                return null;
            }
        }
    }

    static async Task<string> RunFfprobeOnceAsync(
        string ffprobePath,
        string filePath,
        bool tolerantFlags,
        int timeoutMs,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffprobePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("quiet");
        if (tolerantFlags)
        {
            psi.ArgumentList.Add("-fflags");
            psi.ArgumentList.Add("+genpts+igndts+discardcorrupt");
            psi.ArgumentList.Add("-err_detect");
            psi.ArgumentList.Add("ignore_err");
            psi.ArgumentList.Add("-analyzeduration");
            psi.ArgumentList.Add("6000000");
            psi.ArgumentList.Add("-probesize");
            psi.ArgumentList.Add("6000000");
        }
        else
        {
            psi.ArgumentList.Add("-analyzeduration");
            psi.ArgumentList.Add("2000000");
            psi.ArgumentList.Add("-probesize");
            psi.ArgumentList.Add("2000000");
        }
        psi.ArgumentList.Add("-print_format");
        psi.ArgumentList.Add("json");
        psi.ArgumentList.Add("-show_format");
        psi.ArgumentList.Add("-show_streams");
        psi.ArgumentList.Add(filePath);

        using var proc = new Process { StartInfo = psi };
        try
        {
            proc.Start();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeoutMs);
            Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            _ = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            string json = await stdoutTask.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(json) || !json.Contains('{', StringComparison.Ordinal))
                throw new InvalidDataException($"ffprobe exited with code {proc.ExitCode} and empty JSON output.");

            return json;
        }
        catch
        {
            KillProcessTreeSafe(proc);
            throw;
        }
    }

    static void KillProcessTreeSafe(Process proc)
    {
        try
        {
            if (!proc.HasExited)
                proc.Kill(entireProcessTree: true);
        }
        catch
        {
            // Process already exited or had not started
        }
    }

    static void ApplyFfprobeJson(
        string json,
        ref TimeSpan duration,
        ref int bitrateKbps,
        ref int sampleRate,
        ref int bitsPerSample,
        ref int channels,
        ref string codecDesc,
        ref string encoder,
        ref string title,
        ref string artist,
        ref string album,
        ref string albumArtist,
        ref uint year,
        ref string genre,
        ref string composer,
        ref string rawComment,
        ref string lyrics,
        ref string replayGain)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;

            if (root.TryGetProperty("streams", out JsonElement streams) && streams.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement s in streams.EnumerateArray())
                {
                    if (!s.TryGetProperty("codec_type", out JsonElement ctProp) ||
                        !string.Equals(ctProp.GetString(), "audio", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string cName = GetJsonString(s, "codec_name");
                    string cLong = GetJsonString(s, "codec_long_name");
                    string profile = GetJsonString(s, "profile");
                    if (!string.IsNullOrWhiteSpace(cLong) || !string.IsNullOrWhiteSpace(cName))
                    {
                        string baseCodec = !string.IsNullOrWhiteSpace(cLong) ? cLong : cName.ToUpperInvariant();
                        codecDesc = !string.IsNullOrWhiteSpace(profile) && !string.Equals(profile, "unknown", StringComparison.OrdinalIgnoreCase)
                            ? $"{baseCodec} ({profile})"
                            : baseCodec;
                    }

                    if (sampleRate <= 0 && int.TryParse(GetJsonString(s, "sample_rate"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int sr) && sr > 0)
                        sampleRate = sr;

                    if (channels <= 0 && s.TryGetProperty("channels", out JsonElement chEl) && chEl.TryGetInt32(out int ch) && ch > 0)
                        channels = ch;

                    if (bitsPerSample <= 0)
                    {
                        if (int.TryParse(GetJsonString(s, "bits_per_raw_sample"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int bprs) && bprs > 0)
                            bitsPerSample = bprs;
                        else if (s.TryGetProperty("bits_per_sample", out JsonElement bpsEl) && bpsEl.TryGetInt32(out int bps) && bps > 0)
                            bitsPerSample = bps;
                    }

                    if (bitrateKbps <= 0 && long.TryParse(GetJsonString(s, "bit_rate"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long sbr) && sbr > 0)
                        bitrateKbps = (int)Math.Round(sbr / 1000.0);

                    if (s.TryGetProperty("tags", out JsonElement sTags) && sTags.ValueKind == JsonValueKind.Object)
                    {
                        MergeJsonTags(
                            sTags,
                            ref encoder,
                            ref title,
                            ref artist,
                            ref album,
                            ref albumArtist,
                            ref year,
                            ref genre,
                            ref composer,
                            ref rawComment,
                            ref lyrics,
                            ref replayGain);
                    }
                    break;
                }
            }

            if (root.TryGetProperty("format", out JsonElement fmt) && fmt.ValueKind == JsonValueKind.Object)
            {
                if (duration <= TimeSpan.Zero &&
                    double.TryParse(GetJsonString(fmt, "duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out double secs) &&
                    double.IsFinite(secs) && secs > 0)
                {
                    duration = TimeSpan.FromSeconds(secs);
                }

                if (bitrateKbps <= 0 &&
                    long.TryParse(GetJsonString(fmt, "bit_rate"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long fbr) &&
                    fbr > 0)
                {
                    bitrateKbps = (int)Math.Round(fbr / 1000.0);
                }

                if (fmt.TryGetProperty("tags", out JsonElement fTags) && fTags.ValueKind == JsonValueKind.Object)
                {
                    MergeJsonTags(
                        fTags,
                        ref encoder,
                        ref title,
                        ref artist,
                        ref album,
                        ref albumArtist,
                        ref year,
                        ref genre,
                        ref composer,
                        ref rawComment,
                        ref lyrics,
                        ref replayGain);
                }
            }
        }
        catch (Exception ex)
        {
            Log($"ffprobe JSON parse skipped: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    static void MergeJsonTags(
        JsonElement tagsObj,
        ref string encoder,
        ref string title,
        ref string artist,
        ref string album,
        ref string albumArtist,
        ref uint year,
        ref string genre,
        ref string composer,
        ref string rawComment,
        ref string lyrics,
        ref string replayGain)
    {
        foreach (JsonProperty prop in tagsObj.EnumerateObject())
        {
            string key = prop.Name.Trim().ToUpperInvariant();
            string val = prop.Value.ValueKind == JsonValueKind.String ? (prop.Value.GetString()?.Trim() ?? string.Empty) : string.Empty;
            if (val.Length == 0) continue;

            if (string.IsNullOrWhiteSpace(title) && key == "TITLE") title = val;
            else if (string.IsNullOrWhiteSpace(artist) && key == "ARTIST") artist = val;
            else if (string.IsNullOrWhiteSpace(album) && key == "ALBUM") album = val;
            else if (string.IsNullOrWhiteSpace(albumArtist) && key is "ALBUM_ARTIST" or "ALBUMARTIST" or "ALBUM ARTIST") albumArtist = val;
            else if (year == 0 && key is "DATE" or "YEAR" && uint.TryParse(FirstFourDigits(val), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint y)) year = y;
            else if (string.IsNullOrWhiteSpace(genre) && key == "GENRE") genre = val;
            else if (string.IsNullOrWhiteSpace(composer) && key == "COMPOSER") composer = val;
            else if (string.IsNullOrWhiteSpace(rawComment) && key is "COMMENT" or "DESCRIPTION") rawComment = val;
            else if (string.IsNullOrWhiteSpace(lyrics) && (key == "LYRICS" || key.StartsWith("LYRICS-", StringComparison.Ordinal) || key == "UNSYNCEDLYRICS")) lyrics = val;
            else if (string.IsNullOrWhiteSpace(encoder) && key is "ENCODER" or "ENCODED_BY" or "TOOL") encoder = val;
            else if (string.IsNullOrWhiteSpace(replayGain) && key is "REPLAYGAIN_TRACK_GAIN" or "R128_TRACK_GAIN") replayGain = val;
        }
    }

    static (string PlainLyrics, IReadOnlyList<SyncedLyricLine> SyncedLyrics) ParseEmbeddedLyrics(string rawLyrics)
    {
        if (string.IsNullOrWhiteSpace(rawLyrics))
            return (string.Empty, []);

        string normalized = rawLyrics.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        List<SyncedLyricLine> synced = [];

        foreach (string line in normalized.Split('\n'))
        {
            MatchCollection matches = EmbeddedLrcRegex().Matches(line);
            if (matches.Count == 0) continue;
            string lyricText = EmbeddedLrcRegex().Replace(line, string.Empty).Trim();
            foreach (Match m in matches)
            {
                int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                double frac = 0;
                if (m.Groups[3].Success)
                {
                    string f = m.Groups[3].Value;
                    frac = int.Parse(f, CultureInfo.InvariantCulture) / Math.Pow(10, f.Length);
                }
                synced.Add(new SyncedLyricLine(TimeSpan.FromSeconds(min * 60.0 + sec + frac), lyricText, IsNewLine: true));
            }
        }

        if (synced.Count >= 2)
        {
            synced.Sort(static (a, b) => a.Time.CompareTo(b.Time));
            return (normalized, synced);
        }

        return (normalized, []);
    }

    static string FormatTrackAndDisc(uint track, uint trackCount, uint disc, uint discCount)
    {
        string tr = track > 0 ? (trackCount > 0 ? $"{track}/{trackCount}" : track.ToString(CultureInfo.InvariantCulture)) : string.Empty;
        string ds = disc > 0 ? (discCount > 0 ? $"D{disc}/{discCount}" : $"D{disc}") : string.Empty;
        if (tr.Length > 0 && ds.Length > 0) return $"{tr} · {ds}";
        return tr.Length > 0 ? tr : ds;
    }

    static string ReadTag(IReadOnlyDictionary<string, IReadOnlyList<string>> tags, params string[] keys)
    {
        foreach (string wanted in keys)
        {
            foreach (var kv in tags)
            {
                if (string.Equals(kv.Key, wanted, StringComparison.OrdinalIgnoreCase) && kv.Value is { Count: > 0 })
                {
                    string joined = string.Join(", ", kv.Value.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(static s => s.Trim()));
                    if (joined.Length > 0) return joined;
                }
            }
        }
        return string.Empty;
    }

    static string GetJsonString(JsonElement obj, string propName) =>
        obj.TryGetProperty(propName, out JsonElement el)
            ? el.ValueKind switch
            {
                JsonValueKind.String => el.GetString()?.Trim() ?? string.Empty,
                JsonValueKind.Number => el.GetRawText(),
                _ => string.Empty
            }
            : string.Empty;

    static string FirstFourDigits(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        for (int i = 0; i <= text.Length - 4; i++)
        {
            if (char.IsAsciiDigit(text[i]) && char.IsAsciiDigit(text[i + 1]) && char.IsAsciiDigit(text[i + 2]) && char.IsAsciiDigit(text[i + 3]))
                return text.Substring(i, 4);
        }
        return string.Empty;
    }

    static string FirstNonEmpty(params string?[] candidates)
    {
        foreach (string? c in candidates)
            if (!string.IsNullOrWhiteSpace(c)) return c.Trim();
        return string.Empty;
    }

    static string JoinClean(string[]? values) =>
        values is { Length: > 0 }
            ? string.Join(", ", values.Where(static v => !string.IsNullOrWhiteSpace(v)).Select(static v => v.Trim()))
            : string.Empty;

    static long SafeGetLastWriteTicks(string path)
    {
        try
        {
            return File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0L;
        }
        catch
        {
            return 0L;
        }
    }

    static void StoreInCache(string path, long writeTicks, ModernTrackMetadata data)
    {
        lock (CacheLock)
        {
            if (Cache.ContainsKey(path))
                LruOrder.Remove(path);
            else if (Cache.Count >= MaxCacheEntries && LruOrder.First is { } oldest)
            {
                Cache.Remove(oldest.Value);
                LruOrder.RemoveFirst();
            }
            Cache[path] = (writeTicks, data);
            LruOrder.AddLast(path);
        }
    }
}
