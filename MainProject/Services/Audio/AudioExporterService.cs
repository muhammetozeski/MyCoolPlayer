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
                stream.Seek(TimeSpan.FromSeconds(startSec));
            }
            else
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
        }

        long targetFrames = (long)(maxSec * sampleRate);
        long writtenFrames = 0;
        const int fadeFrames = 480; // 10ms anti-click edge ramp

        string? dir = Path.GetDirectoryName(outputWavPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var outFormat = new WaveFormat(sampleRate, 16, channels);
        using (var writer = new WaveFileWriter(outputWavPath, outFormat))
        {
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
                    if (absFrame < fadeFrames)
                        env = (float)absFrame / fadeFrames;
                    else if (targetFrames - absFrame < fadeFrames)
                        env = Math.Max(0f, (float)(targetFrames - absFrame) / fadeFrames);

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
        }

        if (ct.IsCancellationRequested)
        {
            try { if (File.Exists(outputWavPath)) File.Delete(outputWavPath); } catch (Exception) { }
            ct.ThrowIfCancellationRequested();
        }

        long size = File.Exists(outputWavPath) ? new FileInfo(outputWavPath).Length : 0;
        double durationSec = (double)writtenFrames / sampleRate;
        Log($"Exported WAV '{Path.GetFileName(outputWavPath)}' ({size} B, {durationSec:0.0}s) via {decoder}", isRun: IsLogEnabled);
        return new WavExportResult(outputWavPath, size, durationSec, decoder);
    }
}
