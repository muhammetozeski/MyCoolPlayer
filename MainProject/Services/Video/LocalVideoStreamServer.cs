using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;

namespace MyCoolPlayer.MainProject.Services.Video;

/// <summary>Describes a detected subtitle track (embedded stream or external sidecar file).</summary>
/// <param name="Id">Stable track identifier (<c>ext:0</c> or <c>emb:2</c>).</param>
/// <param name="Label">Human-readable language/title label.</param>
/// <param name="IsExternal">True when loaded from a sibling <c>.srt</c>, <c>.vtt</c>, or <c>.ass</c> file.</param>
/// <param name="ExternalPath">Path to sibling subtitle file when <paramref name="IsExternal"/> is true.</param>
/// <param name="StreamIndex">FFmpeg subtitle stream index when embedded.</param>
public sealed record VideoSubtitleTrackInfo(
    string Id,
    string Label,
    bool IsExternal,
    string? ExternalPath = null,
    int StreamIndex = -1);

/// <summary>Probe metadata for an active video file streamed to <c>VideoPanel</c>.</summary>
/// <param name="FilePath">Source media file path.</param>
/// <param name="HasRealVideoStream">True when the file contains a non-cover-art moving video stream.</param>
/// <param name="VideoCodec">Normalized FFmpeg video codec name (for example <c>h264</c>, <c>hevc</c>, <c>h263</c>).</param>
/// <param name="Width">Frame width in pixels.</param>
/// <param name="Height">Frame height in pixels.</param>
/// <param name="FrameRate">Approximate frames per second.</param>
/// <param name="DurationSeconds">Container duration in seconds.</param>
/// <param name="IsHdr">True when HDR color transfer (PQ / HLG / BT.2020 10-bit) is detected.</param>
/// <param name="ColorSpaceSummary">Compact technical badge text (for example <c>HEVC 10-bit HDR</c> or <c>H.264 1080p60</c>).</param>
/// <param name="UsesDirectRangeStream">True when served via zero-CPU HTTP 206 Byte-Range; false when served via live FFmpeg fMP4 remux/transcode.</param>
/// <param name="Subtitles">Available external and embedded subtitle tracks.</param>
public sealed record VideoStreamProbeInfo(
    string FilePath,
    bool HasRealVideoStream,
    string VideoCodec,
    int Width,
    int Height,
    double FrameRate,
    double DurationSeconds,
    bool IsHdr,
    string ColorSpaceSummary,
    bool UsesDirectRangeStream,
    IReadOnlyList<VideoSubtitleTrackInfo> Subtitles);

/// <summary>
/// Loopback-only (<c>127.0.0.1</c>) media streaming server powering <c>VideoPanel</c>.
/// Serves browser-native MP4/WebM containers via zero-copy HTTP 206 Partial Content Byte-Range streaming,
/// and seamlessly remuxes or hardware-transcodes MKV, 3GP, AVI, FLV, TS, M2TS, WMV, MOV, and 10-bit HDR Blu-ray rips
/// into fragmented fMP4 streams synchronized to <see cref="AudioEngine.Position"/>, plus live WebVTT subtitle extraction.
/// </summary>
public static class LocalVideoStreamServer
{
    const bool IsLogEnabled = true;

    static readonly Lock LifecycleLock = new();
    static readonly string SessionToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(12));
    static readonly Dictionary<string, VideoStreamProbeInfo> ProbeCache = new(StringComparer.OrdinalIgnoreCase);

    static HttpListener? _listener;
    static CancellationTokenSource? _cts;
    static int _port;
    static string? _activeFilePath;
    static VideoStreamProbeInfo? _activeProbe;

    /// <summary>Gets the latest probed video stream information for the currently loaded media file.</summary>
    public static VideoStreamProbeInfo? ActiveProbe => _activeProbe;

    /// <summary>Raised whenever the active video probe state changes.</summary>
    public static event Action? ActiveVideoChanged;

    /// <summary>Ensures the loopback HTTP video server is listening and returns its port.</summary>
    public static int EnsureStarted()
    {
        lock (LifecycleLock)
        {
            if (_listener is { IsListening: true } && _port > 0)
                return _port;

            int port = AllocateLoopbackPort();
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            _listener = listener;
            _port = port;
            _cts = new CancellationTokenSource();
            CancellationToken ct = _cts.Token;
            _ = Task.Run(() => AcceptLoopAsync(listener, ct), CancellationToken.None);
            Log($"LocalVideoStreamServer listening on http://127.0.0.1:{port}/", isRun: IsLogEnabled);
            return _port;
        }
    }

    /// <summary>Stops the loopback video server and cleans up resources on shutdown.</summary>
    public static void Stop()
    {
        HttpListener? listener;
        CancellationTokenSource? cts;
        lock (LifecycleLock)
        {
            listener = _listener;
            cts = _cts;
            _listener = null;
            _cts = null;
            _port = 0;
        }

        try { cts?.Cancel(); }
        catch (Exception ex) { Log($"VideoServer CTS cancel warning: {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled); }
        try { listener?.Stop(); }
        catch (Exception ex) { Log($"VideoServer stop warning: {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled); }
        try { listener?.Close(); }
        catch (Exception ex) { Log($"VideoServer close warning: {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled); }
        try { cts?.Dispose(); }
        catch (Exception ex) { Log($"VideoServer CTS dispose warning: {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled); }
    }

    /// <summary>Probes <paramref name="filePath"/> for a real moving video stream and prepares loopback playback URLs.</summary>
    /// <param name="filePath">Path to the track being loaded.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Probed video stream details, or <see langword="null"/> for pure audio files.</returns>
    public static async Task<VideoStreamProbeInfo?> PrepareForTrackAsync(string? filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !FormatCatalog.IsVideoContainerFile(filePath) || !File.Exists(filePath))
        {
            SetActive(null, null);
            return null;
        }

        VideoStreamProbeInfo probe = await ProbeVideoFileAsync(filePath, cancellationToken).ConfigureAwait(false);
        if (!probe.HasRealVideoStream)
        {
            SetActive(null, null);
            return null;
        }

        EnsureStarted();
        SetActive(filePath, probe);
        return probe;
    }

    /// <summary>Builds the loopback video stream URL for the active file starting at <paramref name="startSeconds"/>.</summary>
    /// <param name="startSeconds">Start timestamp in seconds (used when live-remuxing/transcoding via FFmpeg).</param>
    /// <returns>Authenticated loopback video URL, or empty string when no video is active.</returns>
    public static string BuildVideoUrl(double startSeconds = 0)
    {
        VideoStreamProbeInfo? probe = _activeProbe;
        if (probe is null || !probe.HasRealVideoStream)
            return string.Empty;

        int port = EnsureStarted();
        string encodedPath = Uri.EscapeDataString(probe.FilePath);
        if (probe.UsesDirectRangeStream)
            return $"http://127.0.0.1:{port}/video/range?t={SessionToken}&p={encodedPath}";

        string startArg = Math.Max(0, startSeconds).ToString("0.###", CultureInfo.InvariantCulture);
        return $"http://127.0.0.1:{port}/video/live?t={SessionToken}&p={encodedPath}&ss={startArg}";
    }

    /// <summary>Builds the loopback WebVTT subtitle URL for a selected subtitle track on the active video.</summary>
    /// <param name="subtitleId">Subtitle track identifier from <see cref="VideoStreamProbeInfo.Subtitles"/>.</param>
    /// <returns>Loopback WebVTT URL, or empty string if invalid.</returns>
    public static string BuildSubtitleVttUrl(string? subtitleId)
    {
        VideoStreamProbeInfo? probe = _activeProbe;
        if (probe is null || string.IsNullOrWhiteSpace(subtitleId))
            return string.Empty;

        int port = EnsureStarted();
        return $"http://127.0.0.1:{port}/video/subtitles.vtt?t={SessionToken}&p={Uri.EscapeDataString(probe.FilePath)}&sub={Uri.EscapeDataString(subtitleId)}";
    }

    static void SetActive(string? path, VideoStreamProbeInfo? probe)
    {
        bool changed = !string.Equals(_activeFilePath, path, StringComparison.OrdinalIgnoreCase) || _activeProbe != probe;
        _activeFilePath = path;
        _activeProbe = probe;
        if (changed)
        {
            try { ActiveVideoChanged?.Invoke(); }
            catch (Exception ex) { Log($"ActiveVideoChanged subscriber failed: {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled); }
        }
    }

    static async Task<VideoStreamProbeInfo> ProbeVideoFileAsync(string filePath, CancellationToken cancellationToken)
    {
        lock (LifecycleLock)
        {
            if (ProbeCache.TryGetValue(filePath, out var cached))
                return cached;
        }

        Stopwatch stopwatch = Stopwatch.StartNew();
        string ffprobeExe = NativeLibraryLoader.ResolveToolExecutable("ffprobe.exe") ?? "ffprobe.exe";
        List<VideoSubtitleTrackInfo> subtitles = DiscoverExternalSubtitles(filePath);
        bool hasVideo = false;
        string codec = string.Empty;
        int width = 0;
        int height = 0;
        double fps = 0;
        double duration = 0;
        bool isHdr = false;
        string pixFmt = string.Empty;

        try
        {
            string json = await Resilience.ExecuteResilientlyAsync(
                async token =>
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = ffprobeExe,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        StandardOutputEncoding = Encoding.UTF8
                    };
                    psi.ArgumentList.Add("-v");
                    psi.ArgumentList.Add("quiet");
                    psi.ArgumentList.Add("-print_format");
                    psi.ArgumentList.Add("json");
                    psi.ArgumentList.Add("-show_format");
                    psi.ArgumentList.Add("-show_streams");
                    psi.ArgumentList.Add(filePath);

                    using var proc = Process.Start(psi);
                    if (proc is null)
                        return string.Empty;

                    try
                    {
                        string output = await proc.StandardOutput.ReadToEndAsync(token).WaitAsync(token).ConfigureAwait(false);
                        await proc.WaitForExitAsync(token).WaitAsync(token).ConfigureAwait(false);
                        return output;
                    }
                    catch
                    {
                        try
                        {
                            if (!proc.HasExited)
                                proc.Kill(entireProcessTree: true);
                        }
                        catch (Exception killEx) when (killEx is ObjectDisposedException or Win32Exception or InvalidOperationException) { }
                        throw;
                    }
                },
                static ex => ex is IOException or Win32Exception,
                cancellationToken,
                retryCount: 1,
                attemptTimeout: TimeSpan.FromSeconds(3),
                totalTimeout: TimeSpan.FromSeconds(8)).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(json))
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.TryGetProperty("format", out var fmtEl) &&
                    fmtEl.TryGetProperty("duration", out var durEl) &&
                    double.TryParse(durEl.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedDur))
                {
                    duration = parsedDur;
                }

                if (root.TryGetProperty("streams", out var streamsEl) && streamsEl.ValueKind == JsonValueKind.Array)
                {
                    int subOrdinal = 0;
                    foreach (var st in streamsEl.EnumerateArray())
                    {
                        string codecType = st.TryGetProperty("codec_type", out var ctEl) ? ctEl.GetString() ?? string.Empty : string.Empty;
                        if (codecType == "video" && !hasVideo)
                        {
                            bool attachedPic = st.TryGetProperty("disposition", out var dispEl) &&
                                dispEl.TryGetProperty("attached_pic", out var apEl) &&
                                apEl.ValueKind == JsonValueKind.Number && apEl.GetInt32() == 1;
                            if (attachedPic)
                                continue;

                            codec = (st.TryGetProperty("codec_name", out var cnEl) ? cnEl.GetString() ?? string.Empty : string.Empty).ToLowerInvariant();
                            if (codec is "mjpeg" or "png" or "bmp" or "webp")
                                continue;

                            hasVideo = true;
                            width = st.TryGetProperty("width", out var wEl) ? wEl.GetInt32() : 0;
                            height = st.TryGetProperty("height", out var hEl) ? hEl.GetInt32() : 0;
                            pixFmt = st.TryGetProperty("pix_fmt", out var pfEl) ? pfEl.GetString() ?? string.Empty : string.Empty;
                            string transfer = st.TryGetProperty("color_transfer", out var trEl) ? trEl.GetString() ?? string.Empty : string.Empty;
                            string primaries = st.TryGetProperty("color_primaries", out var prEl) ? prEl.GetString() ?? string.Empty : string.Empty;
                            isHdr = transfer is "smpte2084" or "arib-std-b67" ||
                                primaries == "bt2020" ||
                                pixFmt.Contains("10le", StringComparison.OrdinalIgnoreCase) ||
                                pixFmt.Contains("p010", StringComparison.OrdinalIgnoreCase);

                            if (st.TryGetProperty("avg_frame_rate", out var frEl))
                                fps = ParseFraction(frEl.GetString());
                        }
                        else if (codecType == "subtitle")
                        {
                            string subCodec = (st.TryGetProperty("codec_name", out var scEl) ? scEl.GetString() ?? string.Empty : string.Empty).ToLowerInvariant();
                            // Text-based subtitle codecs convertible to WebVTT via FFmpeg
                            if (subCodec is "subrip" or "srt" or "ass" or "ssa" or "webvtt" or "mov_text" or "text")
                            {
                                int streamIdx = st.TryGetProperty("index", out var idxEl) ? idxEl.GetInt32() : subOrdinal;
                                string lang = string.Empty;
                                string title = string.Empty;
                                if (st.TryGetProperty("tags", out var tagsEl))
                                {
                                    if (tagsEl.TryGetProperty("language", out var lEl)) lang = lEl.GetString() ?? string.Empty;
                                    if (tagsEl.TryGetProperty("title", out var tEl)) title = tEl.GetString() ?? string.Empty;
                                }
                                string label = !string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(lang)
                                    ? $"{title} ({lang.ToUpperInvariant()})"
                                    : !string.IsNullOrWhiteSpace(title) ? title
                                    : !string.IsNullOrWhiteSpace(lang) ? lang.ToUpperInvariant()
                                    : $"Track #{subOrdinal + 1} ({subCodec.ToUpperInvariant()})";
                                subtitles.Add(new VideoSubtitleTrackInfo($"emb:{subOrdinal}", label, IsExternal: false, StreamIndex: subOrdinal));
                            }
                            subOrdinal++;
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Video ffprobe failed for '{filePath}': {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
        }

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        bool usesDirectRange = hasVideo && !isHdr &&
            ((ext is ".mp4" or ".m4v" && codec is "h264" or "av1" or "vp9") ||
             (ext == ".webm" && codec is "vp8" or "vp9" or "av1"));

        string resTag = height >= 2100 ? "4K" : height >= 1400 ? "1440p" : height >= 1000 ? "1080p" : height >= 700 ? "720p" : height > 0 ? $"{height}p" : string.Empty;
        string fpsTag = fps >= 50 ? $"{Math.Round(fps)}fps" : string.Empty;
        string hdrTag = isHdr ? "HDR" : string.Empty;
        string summary = string.Join(" · ", new[] { codec.ToUpperInvariant(), resTag, fpsTag, hdrTag }.Where(static s => !string.IsNullOrWhiteSpace(s)));

        var info = new VideoStreamProbeInfo(
            filePath,
            hasVideo,
            codec,
            width,
            height,
            fps,
            duration,
            isHdr,
            summary,
            usesDirectRange,
            subtitles);

        lock (LifecycleLock)
        {
            if (ProbeCache.Count >= 64)
                ProbeCache.Clear();
            ProbeCache[filePath] = info;
        }

        stopwatch.Stop();
        Log($"Video probe completed; file='{Path.GetFileName(filePath)}'; hasVideo={hasVideo}; codec='{codec}'; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        return info;
    }

    static List<VideoSubtitleTrackInfo> DiscoverExternalSubtitles(string videoFilePath)
    {
        List<VideoSubtitleTrackInfo> list = [];
        try
        {
            string? dir = Path.GetDirectoryName(videoFilePath);
            string stem = Path.GetFileNameWithoutExtension(videoFilePath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return list;

            int index = 0;
            foreach (string file in Directory.EnumerateFiles(dir))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is not (".srt" or ".vtt" or ".ass" or ".ssa"))
                    continue;
                string candidateName = Path.GetFileNameWithoutExtension(file);
                if (!candidateName.StartsWith(stem, StringComparison.OrdinalIgnoreCase))
                    continue;

                string suffix = candidateName[stem.Length..].Trim('.', '-', '_', ' ');
                string label = string.IsNullOrWhiteSpace(suffix)
                    ? $"{Path.GetFileName(file)}"
                    : $"{suffix.ToUpperInvariant()} ({ext.TrimStart('.').ToUpperInvariant()})";
                list.Add(new VideoSubtitleTrackInfo($"ext:{index++}", label, IsExternal: true, ExternalPath: file));
            }
        }
        catch (Exception ex)
        {
            Log($"External subtitle discovery skipped for '{videoFilePath}': {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
        }
        return list;
    }

    static async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) when (ct.IsCancellationRequested || !listener.IsListening)
            {
                break;
            }
            catch (Exception ex)
            {
                Log($"LocalVideoStreamServer accept warning: {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
                break;
            }

            _ = Task.Run(() => HandleHttpRequestAsync(ctx, ct), CancellationToken.None);
        }
    }

    static async Task HandleHttpRequestAsync(HttpListenerContext ctx, CancellationToken serverCt)
    {
        try
        {
            ctx.Response.Headers["Access-Control-Allow-Origin"] = "*";
            string token = ctx.Request.QueryString["t"] ?? string.Empty;
            if (!string.Equals(token, SessionToken, StringComparison.Ordinal))
            {
                ctx.Response.StatusCode = 403;
                ctx.Response.Close();
                return;
            }

            string filePath = ctx.Request.QueryString["p"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                ctx.Response.StatusCode = 404;
                ctx.Response.Close();
                return;
            }

            string route = (ctx.Request.Url?.AbsolutePath ?? string.Empty).ToLowerInvariant();
            switch (route)
            {
                case "/video/range":
                    await ServeByteRangeFileAsync(ctx, filePath, serverCt).ConfigureAwait(false);
                    break;
                case "/video/live":
                    await ServeLiveFfmpegStreamAsync(ctx, filePath, serverCt).ConfigureAwait(false);
                    break;
                case "/video/subtitles.vtt":
                    await ServeSubtitlesVttAsync(ctx, filePath, serverCt).ConfigureAwait(false);
                    break;
                default:
                    ctx.Response.StatusCode = 404;
                    break;
            }
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or OperationCanceledException)
        {
            // Expected when client video element seeks or closes connection
        }
        catch (Exception ex)
        {
            Log($"LocalVideoStreamServer request error: {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
        }
        finally
        {
            try { ctx.Response.OutputStream.Close(); }
            catch (Exception ex) when (ex is ObjectDisposedException or HttpListenerException or IOException or InvalidOperationException) { }
        }
    }

    static async Task ServeByteRangeFileAsync(HttpListenerContext ctx, string filePath, CancellationToken ct)
    {
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 65536, useAsync: true);
        long totalLen = fs.Length;
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        ctx.Response.ContentType = ext == ".webm" ? "video/webm" : "video/mp4";
        ctx.Response.Headers["Accept-Ranges"] = "bytes";

        long start = 0;
        long end = totalLen - 1;
        string? rangeHeader = ctx.Request.Headers["Range"];
        bool isPartial = false;

        if (!string.IsNullOrWhiteSpace(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            string[] parts = rangeHeader[6..].Split('-', 2);
            if (long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsedStart))
                start = Math.Clamp(parsedStart, 0, Math.Max(0, totalLen - 1));
            if (parts.Length > 1 && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsedEnd))
                end = Math.Clamp(parsedEnd, start, totalLen - 1);
            isPartial = true;
        }

        long contentLength = Math.Max(0, end - start + 1);
        ctx.Response.StatusCode = isPartial ? 206 : 200;
        if (isPartial)
            ctx.Response.Headers["Content-Range"] = $"bytes {start}-{end}/{totalLen}";
        ctx.Response.ContentLength64 = contentLength;

        fs.Seek(start, SeekOrigin.Begin);
        byte[] buffer = new byte[65536];
        long remaining = contentLength;
        while (remaining > 0 && !ct.IsCancellationRequested)
        {
            int toRead = (int)Math.Min(buffer.Length, remaining);
            int read = await fs.ReadAsync(buffer.AsMemory(0, toRead), ct).ConfigureAwait(false);
            if (read <= 0) break;
            await ctx.Response.OutputStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            remaining -= read;
        }
    }

    static async Task ServeLiveFfmpegStreamAsync(HttpListenerContext ctx, string filePath, CancellationToken ct)
    {
        double startSec = 0;
        if (double.TryParse(ctx.Request.QueryString["ss"], NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedSs))
            startSec = Math.Max(0, parsedSs);

        VideoStreamProbeInfo probe = await ProbeVideoFileAsync(filePath, ct).ConfigureAwait(false);
        string ffmpegExe = NativeLibraryLoader.ResolveToolExecutable("ffmpeg.exe") ?? "ffmpeg.exe";

        // Zero-loss video copy when codec is already 8-bit H.264; fast low-CRF H.264 transcode otherwise (including 3GP, AVI, WMV, HDR HEVC)
        bool canCopyH264 = probe.VideoCodec == "h264" && !probe.IsHdr;

        var psi = new ProcessStartInfo
        {
            FileName = ffmpegExe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        if (!canCopyH264)
        {
            psi.ArgumentList.Add("-hwaccel");
            psi.ArgumentList.Add("auto");
        }
        if (startSec > 0.05)
        {
            psi.ArgumentList.Add("-ss");
            psi.ArgumentList.Add(startSec.ToString("0.###", CultureInfo.InvariantCulture));
        }
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(filePath);
        psi.ArgumentList.Add("-map");
        psi.ArgumentList.Add("0:v:0");
        psi.ArgumentList.Add("-an");
        psi.ArgumentList.Add("-sn");
        psi.ArgumentList.Add("-dn");

        if (canCopyH264)
        {
            psi.ArgumentList.Add("-c:v");
            psi.ArgumentList.Add("copy");
        }
        else
        {
            // Ensure even dimensions for YUV420p and preserve clean dynamic range for WebGL2 GPU shader post-processing
            psi.ArgumentList.Add("-vf");
            psi.ArgumentList.Add("scale=trunc(iw/2)*2:trunc(ih/2)*2,format=yuv420p");
            psi.ArgumentList.Add("-c:v");
            psi.ArgumentList.Add("libx264");
            psi.ArgumentList.Add("-preset");
            psi.ArgumentList.Add("ultrafast");
            psi.ArgumentList.Add("-crf");
            psi.ArgumentList.Add("17");
            psi.ArgumentList.Add("-g");
            psi.ArgumentList.Add("30");
        }

        psi.ArgumentList.Add("-movflags");
        psi.ArgumentList.Add("frag_keyframe+empty_moov+default_base_moof");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("mp4");
        psi.ArgumentList.Add("pipe:1");

        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "video/mp4";
        ctx.Response.SendChunked = true;

        using var proc = Process.Start(psi);
        if (proc is null)
            return;

        _ = proc.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            byte[] buffer = new byte[65536];
            var stdout = proc.StandardOutput.BaseStream;
            while (!ct.IsCancellationRequested)
            {
                int read = await stdout.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read <= 0) break;
                await ctx.Response.OutputStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            }
        }
        finally
        {
            try
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is ObjectDisposedException or HttpListenerException or IOException or InvalidOperationException or Win32Exception) { }
        }
    }

    static async Task ServeSubtitlesVttAsync(HttpListenerContext ctx, string filePath, CancellationToken ct)
    {
        string subId = ctx.Request.QueryString["sub"] ?? string.Empty;
        VideoStreamProbeInfo probe = await ProbeVideoFileAsync(filePath, ct).ConfigureAwait(false);
        VideoSubtitleTrackInfo? sub = probe.Subtitles.FirstOrDefault(s => string.Equals(s.Id, subId, StringComparison.OrdinalIgnoreCase));
        if (sub is null)
        {
            ctx.Response.StatusCode = 404;
            return;
        }

        ctx.Response.ContentType = "text/vtt; charset=utf-8";
        string vttContent;
        if (sub.IsExternal && !string.IsNullOrWhiteSpace(sub.ExternalPath) && File.Exists(sub.ExternalPath))
        {
            string ext = Path.GetExtension(sub.ExternalPath).ToLowerInvariant();
            if (ext == ".vtt")
            {
                vttContent = await File.ReadAllTextAsync(sub.ExternalPath, Encoding.UTF8, ct).ConfigureAwait(false);
            }
            else if (ext == ".srt")
            {
                string srt = await File.ReadAllTextAsync(sub.ExternalPath, Encoding.UTF8, ct).ConfigureAwait(false);
                vttContent = ConvertSrtToWebVtt(srt);
            }
            else
            {
                vttContent = await ExtractWebVttViaFfmpegAsync(sub.ExternalPath, 0, ct).ConfigureAwait(false);
            }
        }
        else
        {
            vttContent = await ExtractWebVttViaFfmpegAsync(filePath, Math.Max(0, sub.StreamIndex), ct).ConfigureAwait(false);
        }

        byte[] bytes = Encoding.UTF8.GetBytes(vttContent);
        ctx.Response.StatusCode = 200;
        ctx.Response.ContentLength64 = bytes.Length;
        await ctx.Response.OutputStream.WriteAsync(bytes, ct).ConfigureAwait(false);
    }

    static string ConvertSrtToWebVtt(string srt)
    {
        var sb = new StringBuilder(srt.Length + 32);
        sb.AppendLine("WEBVTT");
        sb.AppendLine();
        foreach (string rawLine in srt.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (rawLine.Contains("-->", StringComparison.Ordinal))
                sb.AppendLine(rawLine.Replace(',', '.'));
            else
                sb.AppendLine(rawLine);
        }
        return sb.ToString();
    }

    static async Task<string> ExtractWebVttViaFfmpegAsync(string inputPath, int subOrdinal, CancellationToken ct)
    {
        string ffmpegExe = NativeLibraryLoader.ResolveToolExecutable("ffmpeg.exe") ?? "ffmpeg.exe";
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegExe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(inputPath);
        psi.ArgumentList.Add("-map");
        psi.ArgumentList.Add($"0:s:{subOrdinal}");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("webvtt");
        psi.ArgumentList.Add("pipe:1");

        using var proc = Process.Start(psi);
        if (proc is null)
            return "WEBVTT\n\n";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(5000);
        string vtt = await proc.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
        await proc.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(vtt) ? "WEBVTT\n\n" : vtt;
    }

    static double ParseFraction(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        string[] parts = raw.Split('/');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double num) &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double den) &&
            den > 0)
        {
            return num / den;
        }
        return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double val) ? val : 0;
    }

    static int AllocateLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
