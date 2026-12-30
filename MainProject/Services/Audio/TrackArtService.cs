using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>Cached cover art payload containing raw image bytes (for Windows SMTC) and a prebuilt base64 data URI (for Blazor UI).</summary>
/// <param name="Bytes">Raw compressed image bytes (<c>JPEG</c>, <c>PNG</c>, <c>WebP</c>, or <c>GIF</c>).</param>
/// <param name="MimeType">Sanitized image MIME type.</param>
/// <param name="DataUri">Preformatted <c>data:image/...;base64,...</c> URI.</param>
/// <param name="SourceKind">Origin label (<c>Embedded</c>, <c>OpusBlock</c>, <c>Folder</c>, or <c>Stream</c>).</param>
public sealed record TrackCoverArt(byte[] Bytes, string MimeType, string DataUri, string SourceKind);

/// <summary>
/// Extracts and LRU-caches album cover art across ID3v2, MP4, FLAC, Ogg/Opus <c>METADATA_BLOCK_PICTURE</c>,
/// sibling folder artwork (<c>cover/folder/front/album</c>), and FFmpeg attached-picture streams.
/// </summary>
public static class TrackArtService
{
    const bool IsLogEnabled = true;
    const int MaxArtBytes = 8 * 1024 * 1024;
    const int MaxCacheEntries = 48;
    const int FfmpegArtTimeoutMs = 1800;

    static readonly string[] StemCoverExts = [".jpg", ".jpeg", ".png", ".webp"];
    static readonly string[] SidecarCoverNames =
    [
        "cover.jpg", "cover.jpeg", "cover.png", "cover.webp",
        "folder.jpg", "folder.jpeg", "folder.png", "folder.webp",
        "front.jpg", "front.png", "album.jpg", "album.png", "artwork.jpg", "artwork.png"
    ];

    static readonly Lock CacheLock = new();
    static readonly Dictionary<string, (long LastWriteTicks, TrackCoverArt? Art)> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly LinkedList<string> LruOrder = new();

    /// <summary>Returns cached cover art if already resolved for <paramref name="filePath"/>; sets <paramref name="wasCached"/> true even on a cached null miss.</summary>
    /// <param name="filePath">Full path to the audio file.</param>
    /// <param name="wasCached">True when the lookup hit the LRU cache.</param>
    /// <returns>Cached <see cref="TrackCoverArt"/> or null.</returns>
    public static TrackCoverArt? TryGetCached(string? filePath, out bool wasCached)
    {
        wasCached = false;
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        long ticks = SafeGetLastWriteTicks(filePath);
        if (ticks <= 0) return null;

        lock (CacheLock)
        {
            if (Cache.TryGetValue(filePath, out var entry) && entry.LastWriteTicks == ticks)
            {
                wasCached = true;
                return entry.Art;
            }
        }
        return null;
    }

    /// <summary>Resolves and caches cover art asynchronously without blocking the UI thread.</summary>
    /// <param name="filePath">Full path to the audio file.</param>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>Resolved <see cref="TrackCoverArt"/> or null when no artwork exists.</returns>
    public static Task<TrackCoverArt?> LoadArtAsync(string? filePath, CancellationToken ct = default)
    {
        TrackCoverArt? cached = TryGetCached(filePath, out bool hit);
        if (hit) return Task.FromResult(cached);
        return Task.Run(() => ResolveAndCacheArt(filePath, ct), ct);
    }

    /// <summary>Resolves and caches a full <see cref="TrackCoverArt"/> record synchronously (instant when cached).</summary>
    /// <param name="filePath">Full path to the audio file.</param>
    /// <returns>Cached or extracted <see cref="TrackCoverArt"/>, or null.</returns>
    public static TrackCoverArt? LoadArt(string? filePath) =>
        ResolveAndCacheArt(filePath, default);

    /// <summary>Extracts raw cover art bytes and MIME type synchronously (using the LRU cache when warm).</summary>
    /// <param name="filePath">Full path to the audio file.</param>
    /// <returns>Tuple of bytes and MIME type, or null.</returns>
    public static (byte[] Bytes, string MimeType)? ExtractArt(string? filePath)
    {
        var art = ResolveAndCacheArt(filePath, default);
        return art is null ? null : (art.Bytes, art.MimeType);
    }

    /// <summary>Extracts a <c>data:image/...;base64,...</c> URI synchronously (using the LRU cache when warm).</summary>
    /// <param name="filePath">Full path to the audio file.</param>
    /// <returns>Data URI string or null.</returns>
    public static string? ExtractArtDataUri(string? filePath) =>
        ResolveAndCacheArt(filePath, default)?.DataUri;

    static TrackCoverArt? ResolveAndCacheArt(string? filePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;

        TrackCoverArt? cached = TryGetCached(filePath, out bool hit);
        if (hit) return cached;

        long ticks = SafeGetLastWriteTicks(filePath);
        TrackCoverArt? resolved = ExtractArtUncached(filePath, ct);

        if (ticks > 0 && !ct.IsCancellationRequested)
            StoreInCache(filePath, ticks, resolved);

        return resolved;
    }

    static TrackCoverArt? ExtractArtUncached(string filePath, CancellationToken ct)
    {
        // 1. TagLibSharp Pictures (FrontCover prioritized) + explicit Xiph METADATA_BLOCK_PICTURE for .opus/.ogg
        try
        {
            using TagLib.File tf = OpenTagLibForArtWithRecovery(filePath);
            if (TryExtractFromTagLibInstance(tf, out TrackCoverArt? tagArt) && tagArt is not null)
                return tagArt;
        }
        catch (Exception ex)
        {
            LogSafely($"Embedded art read skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }

        if (ct.IsCancellationRequested) return null;

        // 2. Direct binary scan fallback for Ogg/Opus METADATA_BLOCK_PICTURE if TagLib failed to parse the container
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is ".opus" or ".ogg" or ".oga")
        {
            if (TryScanOggMetadataPictureBlock(filePath, ct, out byte[]? oggBytes, out string? oggMime) && oggBytes is not null)
                return BuildArt(oggBytes, oggMime, "OpusBlock");
        }

        // 3. Sibling folder artwork (<trackstem>.jpg/png/webp -> cover/folder/front/album)
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            string stem = Path.GetFileNameWithoutExtension(filePath);
            foreach (string cExt in StemCoverExts)
            {
                if (TryReadSmallImage(Path.Combine(dir, stem + cExt), out var res))
                    return BuildArt(res.Bytes, res.MimeType, "Folder");
            }
            foreach (string name in SidecarCoverNames)
            {
                if (TryReadSmallImage(Path.Combine(dir, name), out var res))
                    return BuildArt(res.Bytes, res.MimeType, "Folder");
            }
        }

        if (ct.IsCancellationRequested) return null;

        // 4. Video containers: try Windows Shell Thumbnail in RAM first, then FFmpeg midpoint frame in RAM (zero disk writes)
        if (FormatCatalog.IsVideoContainerFile(filePath))
        {
            if (OperatingSystem.IsWindows() &&
                TryExtractWindowsShellThumbnailInRam(filePath, out byte[]? winThumbBytes) &&
                winThumbBytes is not null)
                return BuildArt(winThumbBytes, "image/bmp", "WinThumb");

            if (ct.IsCancellationRequested) return null;

            double durationSec = TryProbeDurationSecondsFast(filePath, ct);
            if (TryExtractVideoMidpointFrameViaFfmpeg(filePath, durationSec, ct, out byte[]? videoFrameBytes) &&
                videoFrameBytes is not null)
                return BuildArt(videoFrameBytes, "image/jpeg", "VideoMid");

            return null;
        }

        // 5. FFmpeg attached-picture fallback for non-video containers (.opus, .m4a, .mka, .wma)
        if (ext is ".opus" or ".m4a" or ".mka" or ".wma")
        {
            if (TryExtractAttachedFrameViaFfmpeg(filePath, ct, out byte[]? frameBytes) && frameBytes is not null)
                return BuildArt(frameBytes, "image/jpeg", "Stream");
        }

        return null;
    }

    static TagLib.File OpenTagLibForArtWithRecovery(string filePath)
    {
        try
        {
            return TagLib.File.Create(filePath);
        }
        catch (IOException ioEx)
        {
            LogSafely($"TagLib art open hit sharing lock on '{Path.GetFileName(filePath)}'; retrying with shared FileStream: {ioEx.Message}", isRun: IsLogEnabled);
            return TagLib.File.Create(new ReadOnlySharedTagAbstraction(filePath), TagLib.ReadStyle.Average);
        }
        catch (TagLib.CorruptFileException corruptEx)
        {
            LogSafely($"TagLib art open hit corrupt audio header on '{Path.GetFileName(filePath)}'; retrying with ReadStyle.None: {corruptEx.Message}", isRun: IsLogEnabled);
            return TagLib.File.Create(new ReadOnlySharedTagAbstraction(filePath), TagLib.ReadStyle.None);
        }
    }

    static bool TryExtractFromTagLibInstance(TagLib.File tf, out TrackCoverArt? art)
    {
        art = null;
        var pics = tf.Tag?.Pictures;
        if (pics is { Length: > 0 })
        {
            TagLib.IPicture? front = pics.FirstOrDefault(static p =>
                p is not null &&
                p.Type == TagLib.PictureType.FrontCover &&
                p.Data is { Count: >= 64 and <= MaxArtBytes });

            TagLib.IPicture? chosen = front ?? pics.FirstOrDefault(static p =>
                p?.Data is { Count: >= 64 and <= MaxArtBytes });

            if (chosen is not null)
            {
                art = BuildArt(chosen.Data.Data, chosen.MimeType, "Embedded");
                return true;
            }
        }

        if (tf.GetTag(TagLib.TagTypes.Xiph, false) is TagLib.Ogg.XiphComment xiph)
        {
            string[] blocks = xiph.GetField("METADATA_BLOCK_PICTURE");
            if (TryExtractBestFlacPictureBlock(blocks, out byte[]? imgBytes, out string? mime) && imgBytes is not null)
            {
                art = BuildArt(imgBytes, mime, "OpusBlock");
                return true;
            }
        }

        return false;
    }

    sealed class ReadOnlySharedTagAbstraction(string filePath) : TagLib.File.IFileAbstraction
    {
        public string Name => filePath;
        public Stream ReadStream => new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        public Stream WriteStream => throw new NotSupportedException();
        public void CloseStream(Stream stream) => stream.Dispose();
    }

    /// <summary>Parses base64-encoded RFC 4648 FLAC picture blocks (<c>METADATA_BLOCK_PICTURE</c>), prioritizing <c>type == 3</c> (FrontCover).</summary>
    static bool TryExtractBestFlacPictureBlock(IEnumerable<string>? base64Blocks, out byte[]? bytes, out string? mime)
    {
        bytes = null;
        mime = null;
        if (base64Blocks is null) return false;

        byte[]? fallbackBytes = null;
        string? fallbackMime = null;

        foreach (string raw in base64Blocks)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            byte[] decoded;
            try { decoded = Convert.FromBase64String(raw.Trim()); }
            catch { continue; }

            if (!TryParseBinaryFlacPicture(decoded, out uint picType, out string parsedMime, out byte[] parsedBytes))
                continue;

            if (picType == 3) // FrontCover
            {
                bytes = parsedBytes;
                mime = parsedMime;
                return true;
            }

            if (fallbackBytes is null)
            {
                fallbackBytes = parsedBytes;
                fallbackMime = parsedMime;
            }
        }

        if (fallbackBytes is not null)
        {
            bytes = fallbackBytes;
            mime = fallbackMime;
            return true;
        }
        return false;
    }

    static bool TryParseBinaryFlacPicture(ReadOnlySpan<byte> data, out uint picType, out string mime, out byte[] imageBytes)
    {
        picType = 0;
        mime = "image/jpeg";
        imageBytes = [];

        if (data.Length < 32) return false;
        int offset = 0;
        picType = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
        offset += 4;

        uint mimeLen = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
        offset += 4;
        if (mimeLen > 128 || offset + (int)mimeLen + 4 > data.Length) return false;
        mime = Encoding.ASCII.GetString(data.Slice(offset, (int)mimeLen));
        offset += (int)mimeLen;

        uint descLen = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
        offset += 4;
        if (descLen > 65536 || offset + (int)descLen + 20 > data.Length) return false;
        offset += (int)descLen;

        // Skip width (4), height (4), color depth (4), indexed colors (4)
        offset += 16;

        uint imgLen = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
        offset += 4;
        if (imgLen < 64 || imgLen > MaxArtBytes || offset + (int)imgLen > data.Length) return false;

        imageBytes = data.Slice(offset, (int)imgLen).ToArray();
        return true;
    }

    static bool TryScanOggMetadataPictureBlock(string filePath, CancellationToken ct, out byte[]? bytes, out string? mime)
    {
        bytes = null;
        mime = null;
        string? ffprobe = NativeLibraryLoader.ResolveToolExecutable("ffprobe.exe");
        if (ffprobe is null || ct.IsCancellationRequested) return false;

        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = ffprobe,
                ArgumentList = { "-v", "quiet", "-fflags", "+genpts+igndts+discardcorrupt", "-err_detect", "ignore_err", "-show_entries", "stream_tags=METADATA_BLOCK_PICTURE:format_tags=METADATA_BLOCK_PICTURE", "-of", "default=noprint_wrappers=1:nokey=1", filePath },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        try
        {
            proc.Start();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(1500);
            _ = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            string output = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token)
                .WaitAsync(timeoutCts.Token).GetAwaiter().GetResult();
            proc.WaitForExitAsync(timeoutCts.Token).WaitAsync(timeoutCts.Token).GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(output)) return false;

            string[] lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return TryExtractBestFlacPictureBlock(lines, out bytes, out mime);
        }
        catch (Exception ex)
        {
            KillProcessTreeSafe(proc);
            if (ex is not OperationCanceledException)
                LogSafely($"Ogg picture block ffprobe scan skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            return false;
        }
    }

    static bool TryExtractVideoMidpointFrameViaFfmpeg(string filePath, double durationSeconds, CancellationToken ct, out byte[]? bytes)
    {
        bytes = null;
        string? ffmpeg = NativeLibraryLoader.ResolveToolExecutable("ffmpeg.exe");
        if (ffmpeg is null || ct.IsCancellationRequested) return false;

        double midSec = durationSeconds > 1.0 ? durationSeconds * 0.5 : 0.0;
        if (TryRunFfmpegSingleFrame(ffmpeg, filePath, midSec, ct, out bytes))
            return true;

        if (midSec > 0.0 && !ct.IsCancellationRequested)
            return TryRunFfmpegSingleFrame(ffmpeg, filePath, 0.0, ct, out bytes);

        return false;
    }

    static bool TryRunFfmpegSingleFrame(string ffmpeg, string filePath, double seekSeconds, CancellationToken ct, out byte[]? bytes)
    {
        bytes = null;
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = ffmpeg,
                ArgumentList =
                {
                    "-hide_banner", "-loglevel", "error",
                    "-fflags", "+genpts+igndts+discardcorrupt", "-err_detect", "ignore_err",
                    "-ss", seekSeconds.ToString("0.###", CultureInfo.InvariantCulture),
                    "-i", filePath,
                    "-an", "-sn", "-dn",
                    "-frames:v", "1",
                    "-vf", "scale='min(560,iw)':-2",
                    "-vcodec", "mjpeg", "-q:v", "3",
                    "-f", "image2pipe", "pipe:1"
                },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        try
        {
            proc.Start();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(FfmpegArtTimeoutMs);
            _ = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            using MemoryStream ms = new();
            proc.StandardOutput.BaseStream.CopyToAsync(ms, 16384, timeoutCts.Token)
                .WaitAsync(timeoutCts.Token).GetAwaiter().GetResult();
            proc.WaitForExitAsync(timeoutCts.Token).WaitAsync(timeoutCts.Token).GetAwaiter().GetResult();
            if (ms.Length is >= 128 and <= MaxArtBytes)
            {
                bytes = ms.ToArray();
                return true;
            }
        }
        catch (Exception ex)
        {
            KillProcessTreeSafe(proc);
            if (ex is not OperationCanceledException)
                LogSafely($"FFmpeg video frame extraction skipped for '{Path.GetFileName(filePath)}' at {seekSeconds:0.##}s: {ex.Message}", isRun: IsLogEnabled);
        }
        return false;
    }

    static double TryProbeDurationSecondsFast(string filePath, CancellationToken ct)
    {
        string? ffprobe = NativeLibraryLoader.ResolveToolExecutable("ffprobe.exe");
        if (ffprobe is null || ct.IsCancellationRequested) return 0.0;

        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = ffprobe,
                ArgumentList =
                {
                    "-v", "error",
                    "-show_entries", "format=duration",
                    "-of", "default=noprint_wrappers=1:nokey=1",
                    filePath
                },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        try
        {
            proc.Start();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(1200);
            _ = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            string output = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token)
                .WaitAsync(timeoutCts.Token).GetAwaiter().GetResult().Trim();
            proc.WaitForExitAsync(timeoutCts.Token).WaitAsync(timeoutCts.Token).GetAwaiter().GetResult();
            return double.TryParse(output, NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) &&
                   double.IsFinite(sec) && sec > 0.0
                ? sec
                : 0.0;
        }
        catch (Exception ex)
        {
            KillProcessTreeSafe(proc);
            if (ex is not OperationCanceledException)
                LogSafely($"ffprobe duration probe skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            return 0.0;
        }
    }

    static bool TryExtractWindowsShellThumbnailInRam(string filePath, out byte[]? bmpBytes)
    {
        bmpBytes = null;
        if (!OperatingSystem.IsWindows()) return false;

        IShellItemImageFactory? factory = null;
        IntPtr hBitmap = IntPtr.Zero;
        try
        {
            Guid iid = typeof(IShellItemImageFactory).GUID;
            int hr = SHCreateItemFromParsingName(filePath, IntPtr.Zero, ref iid, out object itemObj);
            if (hr < 0 || itemObj is not IShellItemImageFactory imgFactory)
                return false;

            factory = imgFactory;
            hr = factory.GetImage(new NativeSize(480, 480), SiigbfThumbnailOnly, out hBitmap);
            if (hr < 0 || hBitmap == IntPtr.Zero)
                return false;

            if (GetObjectBitmap(hBitmap, Marshal.SizeOf<NativeBitmap>(), out NativeBitmap bm) == 0 ||
                bm.bmWidth <= 0 || bm.bmHeight <= 0 || bm.bmWidth > 4096 || bm.bmHeight > 4096)
                return false;

            int width = bm.bmWidth;
            int height = bm.bmHeight;
            int srcStride = checked(width * 4);
            byte[] bgra = new byte[checked(srcStride * height)];

            NativeBitmapInfoHeader bi = new()
            {
                biSize = (uint)Marshal.SizeOf<NativeBitmapInfoHeader>(),
                biWidth = width,
                biHeight = -height, // top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0 // BI_RGB
            };

            IntPtr screenDc = GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero) return false;
            try
            {
                int rows = GetDIBits(screenDc, hBitmap, 0, (uint)height, bgra, ref bi, 0);
                if (rows <= 0) return false;
            }
            finally
            {
                _ = ReleaseDC(IntPtr.Zero, screenDc);
            }

            if (IsMostlyBlackOrEmptyBgra(bgra, width, height))
                return false;

            bmpBytes = EncodeBgraTo24BitBmp(bgra, width, height);
            return bmpBytes.Length is >= 128 and <= MaxArtBytes;
        }
        catch (Exception ex)
        {
            LogSafely($"Windows shell thumbnail extraction skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            return false;
        }
        finally
        {
            if (hBitmap != IntPtr.Zero)
                _ = DeleteObject(hBitmap);
            if (factory is not null)
                _ = Marshal.ReleaseComObject(factory);
        }
    }

    static bool IsMostlyBlackOrEmptyBgra(byte[] bgra, int width, int height)
    {
        int totalPixels = width * height;
        int step = Math.Max(1, totalPixels / 1024);
        int sampled = 0;
        int lit = 0;
        for (int p = 0; p < totalPixels; p += step)
        {
            int idx = p * 4;
            sampled++;
            if (bgra[idx] > 12 || bgra[idx + 1] > 12 || bgra[idx + 2] > 12)
                lit++;
        }
        return sampled == 0 || lit * 20 < sampled; // <5% non-black pixels treated as unusable
    }

    static byte[] EncodeBgraTo24BitBmp(byte[] bgra, int width, int height)
    {
        int rowBytes = width * 3;
        int paddedRowBytes = (rowBytes + 3) & ~3;
        int pixelDataSize = paddedRowBytes * height;
        const int headerSize = 14 + 40;
        byte[] bmp = new byte[headerSize + pixelDataSize];

        // BITMAPFILEHEADER (14 bytes)
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2, 4), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10, 4), headerSize);

        // BITMAPINFOHEADER (40 bytes, bottom-up for universal viewer compatibility)
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(14, 4), 40);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(18, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(22, 4), height);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(26, 2), 1);
        BinaryPrimitives.WriteInt16LittleEndian(bmp.AsSpan(28, 2), 24);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(34, 4), pixelDataSize);

        int srcStride = width * 4;
        for (int y = 0; y < height; y++)
        {
            int srcRow = (height - 1 - y) * srcStride;
            int dstRow = headerSize + (y * paddedRowBytes);
            for (int x = 0; x < width; x++)
            {
                int s = srcRow + (x * 4);
                int d = dstRow + (x * 3);
                bmp[d] = bgra[s];
                bmp[d + 1] = bgra[s + 1];
                bmp[d + 2] = bgra[s + 2];
            }
        }
        return bmp;
    }

    const int SiigbfThumbnailOnly = 0x00000008;

    [StructLayout(LayoutKind.Sequential)]
    readonly struct NativeSize(int cx, int cy)
    {
        public readonly int cx = cx;
        public readonly int cy = cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativeBitmap
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativeBitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, int flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")]
    static extern int GetObjectBitmap(IntPtr hObject, int cbBuffer, out NativeBitmap lpvObject);

    [DllImport("gdi32.dll")]
    static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, [Out] byte[] lpvBits, ref NativeBitmapInfoHeader lpbmi, uint uUsage);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

    static bool TryExtractAttachedFrameViaFfmpeg(string filePath, CancellationToken ct, out byte[]? bytes)
    {
        bytes = null;
        string? ffmpeg = NativeLibraryLoader.ResolveToolExecutable("ffmpeg.exe");
        if (ffmpeg is null || ct.IsCancellationRequested) return false;

        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = ffmpeg,
                ArgumentList = { "-hide_banner", "-loglevel", "error", "-fflags", "+genpts+igndts+discardcorrupt", "-err_detect", "ignore_err", "-i", filePath, "-an", "-sn", "-dn", "-vcodec", "mjpeg", "-frames:v", "1", "-f", "image2pipe", "pipe:1" },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        try
        {
            proc.Start();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(FfmpegArtTimeoutMs);
            _ = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            using MemoryStream ms = new();
            proc.StandardOutput.BaseStream.CopyToAsync(ms, 16384, timeoutCts.Token)
                .WaitAsync(timeoutCts.Token).GetAwaiter().GetResult();
            proc.WaitForExitAsync(timeoutCts.Token).WaitAsync(timeoutCts.Token).GetAwaiter().GetResult();
            if (ms.Length is >= 128 and <= MaxArtBytes)
            {
                bytes = ms.ToArray();
                return true;
            }
        }
        catch (Exception ex)
        {
            KillProcessTreeSafe(proc);
            if (ex is not OperationCanceledException)
                LogSafely($"FFmpeg attached cover frame skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }
        return false;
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

    static TrackCoverArt BuildArt(byte[] bytes, string? rawMime, string sourceKind)
    {
        string mime = DetectMimeFromMagicOrFallback(bytes, rawMime);
        string uri = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
        return new TrackCoverArt(bytes, mime, uri, sourceKind);
    }

    static string DetectMimeFromMagicOrFallback(ReadOnlySpan<byte> bytes, string? rawMime)
    {
        if (bytes.Length >= 8)
        {
            if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
                return "image/png";
            if (bytes[0] == 0xFF && bytes[1] == 0xD8)
                return "image/jpeg";
            if (bytes.Length >= 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
                bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
                return "image/webp";
            if (bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46)
                return "image/gif";
            if (bytes[0] == 0x42 && bytes[1] == 0x4D)
                return "image/bmp";
        }

        if (string.IsNullOrWhiteSpace(rawMime)) return "image/jpeg";
        string m = rawMime.Trim().ToLowerInvariant();
        return m is "image/jpeg" or "image/jpg" or "image/png" or "image/webp" or "image/gif" or "image/bmp"
            ? (m == "image/jpg" ? "image/jpeg" : m)
            : "image/jpeg";
    }

    static bool TryReadSmallImage(string path, out (byte[] Bytes, string MimeType) result)
    {
        result = default;
        try
        {
            if (!File.Exists(path)) return false;
            var fi = new FileInfo(path);
            if (fi.Length < 64 || fi.Length > MaxArtBytes) return false;
            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (IOException)
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                bytes = new byte[fs.Length];
                _ = fs.Read(bytes, 0, bytes.Length);
            }
            result = (bytes, DetectMimeFromMagicOrFallback(bytes, null));
            return true;
        }
        catch (Exception ex)
        {
            Log($"Sidecar art read skipped for '{Path.GetFileName(path)}': {ex.Message}", isRun: IsLogEnabled);
            return false;
        }
    }

    static long SafeGetLastWriteTicks(string path)
    {
        try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0L; }
        catch { return 0L; }
    }

    static void StoreInCache(string path, long writeTicks, TrackCoverArt? art)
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
            Cache[path] = (writeTicks, art);
            LruOrder.AddLast(path);
        }
    }
}
