using System.Diagnostics;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>
/// Universal format-to-WAV exporter &amp; A-B clip slicer powered by MyCoolPlayer's full 42+ format decoder chain
/// (.xm, .it, .mod, .spc, .sid, .v2m, .c2, .mid, .flac, .mp3, etc.).
/// Writes crisp 48 kHz 16-bit stereo PCM WAV with 10ms click-free fade-in/out on clip boundaries.
/// </summary>
public static class AudioExporterService
{
    const bool IsLogEnabled = true;
    const int FadeFrames = 480; // 10ms anti-click edge ramp
    static readonly int[] MoveRetryDelaysMs = [40, 100];

    public sealed record WavExportResult(string OutputPath, long BytesWritten, double DurationSeconds, string DecoderUsed);

    public static Task<WavExportResult> ExportToWavAsync(
        string sourcePath,
        string outputWavPath,
        TimeSpan? start = null,
        TimeSpan? end = null,
        CancellationToken ct = default) =>
        Task.Run(() => ExportToWavCore(sourcePath, outputWavPath, start, end, ct), ct);

    static WavExportResult ExportToWavCore(
        string sourcePath,
        string outputWavPath,
        TimeSpan? start,
        TimeSpan? end,
        CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        ct.ThrowIfCancellationRequested();

        using var stream = AudioDecoderFactory.Open(sourcePath);
        string decoder = stream.DecoderName;

        const int sampleRate = AppConstants.MasterSampleRate;
        const int channels = AppConstants.MasterChannels;

        double startSec = Math.Max(0, start?.TotalSeconds ?? 0);
        double maxSec = end is { } e && e > TimeSpan.FromSeconds(startSec + 0.1)
            ? e.TotalSeconds - startSec
            : Math.Clamp(stream.Duration.TotalSeconds > 0.2 ? stream.Duration.TotalSeconds - startSec : 180.0, 1.0, 600.0);

        if (startSec > 0.01)
        {
            if (stream.CanSeek)
            {
                try
                {
                    stream.Seek(TimeSpan.FromSeconds(startSec));
                }
                catch (Exception seekEx)
                {
                    LogSafely($"WAV export seek failed on '{decoder}'; falling back to linear sample discard: {seekEx.Message}", isRun: IsLogEnabled);
                    DiscardLeadingSamples(stream, startSec, sampleRate, channels, ct);
                }
            }
            else
            {
                DiscardLeadingSamples(stream, startSec, sampleRate, channels, ct);
            }
        }

        long targetFrames = (long)(maxSec * sampleRate);
        string? dir = Path.GetDirectoryName(outputWavPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string tmpWavPath = $"{outputWavPath}.{Environment.CurrentManagedThreadId:X}.tmp";
        var outFormat = new WaveFormat(sampleRate, 16, channels);
        long writtenFrames;

        try
        {
            writtenFrames = RenderPcm16WavToStream(stream, tmpWavPath, outFormat, targetFrames, channels, ct);
            ct.ThrowIfCancellationRequested();

            try
            {
                File.Move(tmpWavPath, outputWavPath, overwrite: true);
            }
            catch (Exception moveEx)
            {
                LogSafely($"WAV export atomic move attempt 1 failed ('{outputWavPath}'); retrying after backoff: {moveEx.Message}", isRun: IsLogEnabled);
                try
                {
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    Exception? lastEx = null;
                    bool moved = false;
                    for (int i = 0; i < MoveRetryDelaysMs.Length; i++)
                    {
                        Thread.Sleep(MoveRetryDelaysMs[i]);
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            File.Move(tmpWavPath, outputWavPath, overwrite: true);
                            moved = true;
                            break;
                        }
                        catch (Exception stepEx)
                        {
                            lastEx = stepEx;
                        }
                    }
                    if (!moved) throw lastEx ?? moveEx;
                }
                catch (Exception retryEx) when (retryEx is not OperationCanceledException)
                {
                    LogSafely($"WAV export move retry failed ('{outputWavPath}'); copying via shared FileStream fallback: {retryEx.Message}", isRun: IsLogEnabled);
                    using var srcFs = new FileStream(tmpWavPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var dstFs = new FileStream(outputWavPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                    srcFs.CopyTo(dstFs);
                    dstFs.Flush(flushToDisk: true);
                }
            }
        }
        catch (Exception stageEx) when (stageEx is not OperationCanceledException && !File.Exists(tmpWavPath))
        {
            LogSafely($"WAV export staging write failed ('{tmpWavPath}'); attempting direct FileStream WAV export to '{outputWavPath}': {stageEx.Message}", isRun: IsLogEnabled);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (stream.CanSeek)
                stream.Seek(TimeSpan.FromSeconds(startSec));
            writtenFrames = RenderPcm16WavDirect(stream, outputWavPath, outFormat, targetFrames, channels, ct);
            ct.ThrowIfCancellationRequested();
        }

        long size = File.Exists(outputWavPath) ? new FileInfo(outputWavPath).Length : 0;
        double durationSec = (double)writtenFrames / sampleRate;
        sw.Stop();
        Log($"Exported WAV '{Path.GetFileName(outputWavPath)}' ({size} B, {durationSec:0.0}s) via {decoder} in {sw.Elapsed.TotalMilliseconds:F1}ms", isRun: IsLogEnabled);
        return new WavExportResult(outputWavPath, size, durationSec, decoder);
    }

    static void DiscardLeadingSamples(IAudioTrackStream stream, double startSec, int sampleRate, int channels, CancellationToken ct)
    {
        long skipFloats = (long)(startSec * sampleRate) * channels;
        float[] discard = new float[8192];
        while (skipFloats > 0 && !ct.IsCancellationRequested)
        {
            int want = (int)Math.Min(discard.Length, skipFloats);
            int got = stream.Read(discard, 0, want);
            if (got <= 0) break;
            skipFloats -= got;
        }
    }

    static long RenderPcm16WavToStream(IAudioTrackStream stream, string targetPath, WaveFormat outFormat, long targetFrames, int channels, CancellationToken ct)
    {
        using var fs = new FileStream(targetPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        return WriteWavSamples(stream, fs, outFormat, targetFrames, channels, ct);
    }

    static long RenderPcm16WavDirect(IAudioTrackStream stream, string targetPath, WaveFormat outFormat, long targetFrames, int channels, CancellationToken ct)
    {
        using var fs = new FileStream(targetPath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
        return WriteWavSamples(stream, fs, outFormat, targetFrames, channels, ct);
    }

    static long WriteWavSamples(IAudioTrackStream stream, Stream destination, WaveFormat outFormat, long targetFrames, int channels, CancellationToken ct)
    {
        long writtenFrames = 0;
        using var writer = new WaveFileWriter(destination, outFormat);
        float[] fbuf = new float[8192];
        byte[] bbuf = new byte[fbuf.Length * 2];

        while (writtenFrames < targetFrames && !ct.IsCancellationRequested)
        {
            int framesToRead = (int)Math.Min(fbuf.Length / channels, targetFrames - writtenFrames);
            int read = stream.Read(fbuf, 0, framesToRead * channels);
            if (read <= 0) break;

            int framesRead = read / channels;
            for (int f = 0; f < framesRead; f++)
            {
                long absFrame = writtenFrames + f;
                float env = 1f;
                if (absFrame < FadeFrames)
                    env = (float)absFrame / FadeFrames;
                else if (targetFrames - absFrame < FadeFrames)
                    env = Math.Max(0f, (float)(targetFrames - absFrame) / FadeFrames);

                for (int ch = 0; ch < channels; ch++)
                {
                    int idx = f * channels + ch;
                    float s = fbuf[idx];
                    if (!float.IsFinite(s)) s = 0f;
                    s = Math.Clamp(s * env, -1f, 1f);
                    short pcm16 = (short)Math.Clamp((int)MathF.Round(s * 32767f), short.MinValue, short.MaxValue);
                    bbuf[idx * 2] = (byte)(pcm16 & 0xFF);
                    bbuf[idx * 2 + 1] = (byte)((pcm16 >> 8) & 0xFF);
                }
            }

            writer.Write(bbuf, 0, framesRead * channels * 2);
            writtenFrames += framesRead;
        }

        writer.Flush();
        return writtenFrames;
    }
}
