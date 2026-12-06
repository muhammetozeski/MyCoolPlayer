using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>
/// Background 120-bin audio waveform peak generator with tiny 120-byte disk cache under AppCache\Waveforms.
/// Lets the studio seek bar display a crisp real-time loudness silhouette (drops, quiet intros, breaks)
/// without blocking live playback across both standard and in-process retro synthesis streams.
/// </summary>
public static class WaveformPeakService
{
    const bool IsLogEnabled = true;
    public const int BinCount = 120;
    static readonly int[] SaveRetryDelaysMs = [30, 80];
    static readonly ConcurrentDictionary<string, byte[]> MemoryCache = new(StringComparer.OrdinalIgnoreCase);

    static string CacheDir => Path.Combine(AppPaths.AppCache, "Waveforms");

    /// <summary>Returns cached 120-bin waveform amplitudes from memory or disk (with <c>.bak</c> recovery when primary cache is locked or corrupt).</summary>
    /// <param name="filePath">Absolute path to the audio track.</param>
    /// <returns>120-byte amplitude array or null on cache miss.</returns>
    public static byte[]? TryGetCached(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;
        if (MemoryCache.TryGetValue(filePath, out var mem)) return mem;
        if (!File.Exists(filePath)) return null;

        string disk = GetCacheFilePath(filePath);
        string bak = disk + ".bak";
        if (!File.Exists(disk) && !File.Exists(bak)) return null;

        try
        {
            if (!File.Exists(disk))
                throw new FileNotFoundException("Primary waveform cache file missing while backup exists.", disk);

            byte[] bytes = ReadExactWaveformBytes(disk);
            CacheInMemory(filePath, bytes);
            return bytes;
        }
        catch (Exception primaryEx)
        {
            LogSafely($"Waveform cache primary read failed for '{Path.GetFileName(filePath)}'; attempting .bak recovery: {primaryEx.Message}", isRun: IsLogEnabled);
            if (File.Exists(bak))
            {
                try
                {
                    byte[] recovered = ReadExactWaveformBytes(bak);
                    CacheInMemory(filePath, recovered);
                    try
                    {
                        Directory.CreateDirectory(CacheDir);
                        File.Copy(bak, disk, overwrite: true);
                    }
                    catch (Exception restoreEx)
                    {
                        LogSafely($"Waveform cache restored in memory from '{bak}', primary copy skipped: {restoreEx.Message}", isRun: IsLogEnabled);
                    }
                    return recovered;
                }
                catch (Exception bakEx)
                {
                    LogSafely($"Waveform cache .bak read also failed for '{Path.GetFileName(filePath)}': {bakEx.Message}", isRun: IsLogEnabled);
                }
            }
        }
        return null;
    }

    static byte[] ReadExactWaveformBytes(string path)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (IOException)
        {
            Thread.Sleep(20);
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            bytes = new byte[fs.Length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int r = fs.Read(bytes, offset, bytes.Length - offset);
                if (r <= 0) break;
                offset += r;
            }
            if (offset != bytes.Length)
                Array.Resize(ref bytes, offset);
        }

        if (bytes.Length != BinCount)
            throw new InvalidDataException($"Expected {BinCount} waveform bytes in '{path}', found {bytes.Length}.");
        return bytes;
    }

    static void CacheInMemory(string filePath, byte[] bytes)
    {
        if (MemoryCache.Count >= 512) MemoryCache.Clear();
        MemoryCache[filePath] = bytes;
    }

    /// <summary>Computes or loads cached 120-bin waveform peak amplitudes for <paramref name="filePath"/>.</summary>
    /// <param name="filePath">Absolute path to the audio file.</param>
    /// <param name="ct">Cancellation token to abort background scanning.</param>
    /// <returns>120-byte normalized peak array, or null when unavailable or canceled.</returns>
    public static Task<byte[]?> ComputeAsync(string filePath, CancellationToken ct = default)
    {
        var cached = TryGetCached(filePath);
        if (cached is not null) return Task.FromResult<byte[]?>(cached);

        // Skip single-instance 68000 emulation (.sc68/.sndh) to prevent native contention during live playback,
        // and non-seekable heavy 6502 SID emulation (.sid/.psid/.rsid) which cannot seek and burns CPU for 180s scans
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is ".sc68" or ".sndh" or ".sid" or ".psid" or ".rsid")
            return Task.FromResult<byte[]?>(null);

        return Task.Run(() => ComputeCore(filePath, ct), ct);
    }

    static byte[]? ComputeCore(string filePath, CancellationToken ct)
    {
        try
        {
            if (!File.Exists(filePath)) return null;
            using var stream = AudioDecoderFactory.Open(filePath);
            double durSec = stream.Duration.TotalSeconds;
            if (durSec <= 0.3 || durSec > 1800) return null;

            long totalFrames = (long)(durSec * AppConstants.MasterSampleRate);
            if (totalFrames < BinCount) return null;

            float[] peaks = new float[BinCount];
            float[] buf = new float[8192];

            // Synth/68k/OPL/snapshot streams scan sequentially in one O(N) pass instead of 120 seek probes
            bool canFastSeek = stream.CanSeek
                && durSec > 12.0
                && stream is not FfmpegPipeStream
                    and not MidiSynthStream
                    and not HivelyStream
                    and not Sc68Stream
                    and not AdPlugStream
                    and not V2ReduxStream
                    and not NostalgicModuleStream;
            if (canFastSeek)
            {
                // Fast strided seek-sampling for longer random-access tracks (~120 quick probes)
                int probeFloats = 1024;
                for (int b = 0; b < BinCount; b++)
                {
                    if (ct.IsCancellationRequested) return null;
                    double tSec = (b + 0.5) / BinCount * durSec;
                    stream.Seek(TimeSpan.FromSeconds(tSec));
                    int read = stream.Read(buf, 0, probeFloats);
                    float max = 0f;
                    for (int i = 0; i < read; i++)
                    {
                        float a = MathF.Abs(buf[i]);
                        if (float.IsFinite(a) && a > max) max = a;
                    }
                    peaks[b] = max;
                }
            }
            else
            {
                // Sequential full scan for short tracks/chiptunes/piped streams
                long framesPerBin = Math.Max(1, totalFrames / BinCount);
                long framePos = 0;
                while (framePos < totalFrames && !ct.IsCancellationRequested)
                {
                    int read = stream.Read(buf, 0, buf.Length);
                    if (read <= 0) break;
                    int frames = read / 2;
                    for (int f = 0; f < frames; f++)
                    {
                        int bin = (int)Math.Min(BinCount - 1, (framePos + f) / framesPerBin);
                        float l = MathF.Abs(buf[f * 2]);
                        float r = MathF.Abs(buf[f * 2 + 1]);
                        float m = l > r ? l : r;
                        if (float.IsFinite(m) && m > peaks[bin]) peaks[bin] = m;
                    }
                    framePos += frames;
                }
                if (ct.IsCancellationRequested) return null;
            }

            float globalMax = 0.05f;
            for (int i = 0; i < BinCount; i++)
                if (peaks[i] > globalMax) globalMax = peaks[i];

            byte[] result = new byte[BinCount];
            for (int i = 0; i < BinCount; i++)
            {
                float norm = Math.Clamp(peaks[i] / globalMax, 0.06f, 1f);
                result[i] = (byte)Math.Clamp((int)MathF.Round(norm * 255f), 12, 255);
            }

            CacheInMemory(filePath, result);
            PersistWaveformAtomic(filePath, result);

            return result;
        }
        catch (Exception ex)
        {
            Log($"Waveform peak compute failed for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            return null;
        }
    }

    static void PersistWaveformAtomic(string sourceTrackPath, byte[] bins)
    {
        string dst = GetCacheFilePath(sourceTrackPath);
        string tmp = $"{dst}.{Environment.CurrentManagedThreadId:X}.tmp";
        string bak = dst + ".bak";

        try
        {
            Directory.CreateDirectory(CacheDir);
            using (var tmpFs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                tmpFs.Write(bins, 0, bins.Length);
                tmpFs.Flush(flushToDisk: true);
            }
            TryBackupWaveform(dst, bak);
            File.Move(tmp, dst, overwrite: true);
        }
        catch (Exception primaryEx)
        {
            LogSafely($"Waveform cache atomic save attempt 1 failed for '{Path.GetFileName(sourceTrackPath)}'; retrying after backoff: {primaryEx.Message}", isRun: IsLogEnabled);
            try
            {
                Directory.CreateDirectory(CacheDir);
                Exception? lastMoveEx = null;
                bool moved = false;
                for (int i = 0; i < SaveRetryDelaysMs.Length; i++)
                {
                    Thread.Sleep(SaveRetryDelaysMs[i]);
                    try
                    {
                        if (!File.Exists(tmp) || new FileInfo(tmp).Length != bins.Length)
                            File.WriteAllBytes(tmp, bins);

                        TryBackupWaveform(dst, bak);
                        File.Move(tmp, dst, overwrite: true);
                        moved = true;
                        break;
                    }
                    catch (Exception stepEx)
                    {
                        lastMoveEx = stepEx;
                    }
                }

                if (!moved)
                    throw lastMoveEx ?? primaryEx;
            }
            catch (Exception retryEx)
            {
                LogSafely($"Waveform cache backoff move failed for '{Path.GetFileName(sourceTrackPath)}'; attempting direct FileStream write: {retryEx.Message}", isRun: IsLogEnabled);
                try
                {
                    Directory.CreateDirectory(CacheDir);
                    TryBackupWaveform(dst, bak);
                    using var directFs = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.Read);
                    directFs.Write(bins, 0, bins.Length);
                    directFs.Flush(flushToDisk: true);
                }
                catch (Exception directEx)
                {
                    LogSafely($"All waveform cache write recovery paths failed for '{Path.GetFileName(sourceTrackPath)}': {new AggregateException(primaryEx, retryEx, directEx)}", isRun: IsLogEnabled);
                }
            }
        }
    }

    static void TryBackupWaveform(string dst, string bak)
    {
        if (!File.Exists(dst)) return;
        try
        {
            if (new FileInfo(dst).Length == BinCount)
                File.Copy(dst, bak, overwrite: true);
        }
        catch
        {
            // Non-fatal if another reader holds the previous .wf cache entry
        }
    }

    static string GetCacheFilePath(string filePath)
    {
        var fi = new FileInfo(filePath);
        string sig = $"{Path.GetFullPath(filePath).ToLowerInvariant()}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sig)))[..16];
        return Path.Combine(CacheDir, hash + ".wf");
    }
}
