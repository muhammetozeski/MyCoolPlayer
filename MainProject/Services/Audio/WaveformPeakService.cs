using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>
/// Background 120-bin audio waveform peak generator with tiny 120-byte disk cache under AppCache\Waveforms.
/// Lets the studio seek bar display a crisp real-time loudness silhouette (drops, quiet intros, breaks)
/// without blocking playback or re-decoding external retro processes.
/// </summary>
public static class WaveformPeakService
{
    const bool IsLogEnabled = true;
    public const int BinCount = 120;
    static readonly ConcurrentDictionary<string, byte[]> MemoryCache = new(StringComparer.OrdinalIgnoreCase);

    static string CacheDir => Path.Combine(AppPaths.AppCache, "Waveforms");

    public static byte[]? TryGetCached(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;
        if (MemoryCache.TryGetValue(filePath, out var mem)) return mem;
        try
        {
            string disk = GetCacheFilePath(filePath);
            if (File.Exists(disk))
            {
                byte[] bytes = File.ReadAllBytes(disk);
                if (bytes.Length == BinCount)
                {
                    if (MemoryCache.Count >= 512) MemoryCache.Clear();
                    MemoryCache[filePath] = bytes;
                    return bytes;
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Waveform cache read failed for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }
        return null;
    }

    public static Task<byte[]?> ComputeAsync(string filePath, CancellationToken ct = default)
    {
        var cached = TryGetCached(filePath);
        if (cached is not null) return Task.FromResult<byte[]?>(cached);

        // Skip external-process retro renderers unless already cached so we never spawn double external renderers
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is ".sid" or ".v2m" or ".ym" or ".sc68" or ".d00" or ".rad" or ".hsc" or ".amd" or ".ahx" or ".hvl" or ".fc13" or ".fc14" or ".bp")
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

            bool canFastSeek = stream.CanSeek && durSec > 12.0 && stream is not FfmpegPipeStream and not MidiSynthStream;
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

            if (MemoryCache.Count >= 512) MemoryCache.Clear();
            MemoryCache[filePath] = result;
            try
            {
                Directory.CreateDirectory(CacheDir);
                string dst = GetCacheFilePath(filePath);
                string tmp = $"{dst}.{Guid.NewGuid():N}.tmp";
                File.WriteAllBytes(tmp, result);
                File.Move(tmp, dst, overwrite: true);
            }
            catch (Exception ex)
            {
                Log($"Waveform cache write failed for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            }

            return result;
        }
        catch (Exception ex)
        {
            Log($"Waveform peak compute failed for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            return null;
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
