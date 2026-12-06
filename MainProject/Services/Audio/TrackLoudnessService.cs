using System.Diagnostics;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;

namespace MyCoolPlayer.MainProject.Services.Audio;

public sealed record TrackLoudnessAnalysis(float RmsDbfs, float PeakDbfs, float RecommendedGainDb, double AnalyzedSeconds);

/// <summary>
/// Universal gated-RMS &amp; true-peak loudness analyzer running directly on MyCoolPlayer's 42+ format decoder chain
/// (including .xm, .it, .spc, .c2, .v2m, .mid, .flac, .mp3) to compute per-track GainDb targeting -14 dBFS without clipping.
/// </summary>
public static class TrackLoudnessService
{
    const bool IsLogEnabled = true;
    const float TargetRmsDbfs = -14.0f;
    const float MaxPeakDbfs = -0.5f;
    const int MaxAnalyzeSeconds = 180;

    public static Task<TrackLoudnessAnalysis?> AnalyzeAsync(string filePath, CancellationToken ct = default) =>
        Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;
            Stopwatch sw = Stopwatch.StartNew();
            IAudioTrackStream? stream = null;
            try
            {
                stream = AudioDecoderFactory.Open(filePath);
                float[] buf = new float[8192];
                long maxFloats = (long)AppConstants.MasterSampleRate * AppConstants.MasterChannels * MaxAnalyzeSeconds;
                long totalFloats = 0;
                double gatedSumSq = 0;
                long gatedSamples = 0;
                double allSumSq = 0;
                float peak = 0f;

                while (totalFloats < maxFloats && !ct.IsCancellationRequested)
                {
                    int read;
                    try
                    {
                        read = stream.Read(buf, 0, buf.Length);
                    }
                    catch (Exception readEx)
                    {
                        long minSalvageFloats = (long)AppConstants.MasterSampleRate * AppConstants.MasterChannels * 3;
                        if (totalFloats >= minSalvageFloats)
                        {
                            LogSafely($"Loudness scan salvaged partial decode ({totalFloats} floats) after mid-stream error on '{Path.GetFileName(filePath)}': {readEx.Message}", isRun: IsLogEnabled);
                            break;
                        }
                        throw;
                    }
                    if (read <= 0) break;

                    double blockSq = 0;
                    int validInBlock = 0;
                    for (int i = 0; i < read; i++)
                    {
                        float s = buf[i];
                        if (!float.IsFinite(s)) continue;
                        float abs = MathF.Abs(s);
                        if (abs > peak) peak = abs;
                        blockSq += s * s;
                        validInBlock++;
                    }
                    if (validInBlock == 0) continue;

                    allSumSq += blockSq;
                    double blockRms = Math.Sqrt(blockSq / validInBlock);
                    // Gate out silence below ~ -48 dBFS (0.004) so quiet intros/outros don't skew loudness
                    if (blockRms >= 0.004)
                    {
                        gatedSumSq += blockSq;
                        gatedSamples += validInBlock;
                    }
                    totalFloats += validInBlock;
                }

                if (ct.IsCancellationRequested || totalFloats == 0) return null;
                double rms = gatedSamples > 0
                    ? Math.Sqrt(gatedSumSq / gatedSamples)
                    : Math.Sqrt(allSumSq / totalFloats);

                float rmsDbfs = rms > 1e-6 ? 20f * MathF.Log10((float)rms) : -90f;
                float peakDbfs = peak > 1e-6 ? 20f * MathF.Log10(peak) : -90f;

                float desiredGain = TargetRmsDbfs - rmsDbfs;
                float maxSafeGain = MaxPeakDbfs - peakDbfs;
                float finalGain = Math.Clamp(MathF.Min(desiredGain, maxSafeGain), -12f, 12f);
                // Snap to clean 0.5 dB steps
                finalGain = MathF.Round(finalGain * 2f) / 2f;

                double sec = (double)totalFloats / (AppConstants.MasterSampleRate * AppConstants.MasterChannels);
                sw.Stop();
                Log($"Loudness analyzed '{Path.GetFileName(filePath)}' via {stream.DecoderName}: rms={rmsDbfs:F1}dBFS, peak={peakDbfs:F1}dBFS, gain={finalGain:+0.0;-0.0;0.0}dB, elapsedMs={sw.Elapsed.TotalMilliseconds:F1}", isRun: IsLogEnabled);
                return new TrackLoudnessAnalysis(
                    MathF.Round(rmsDbfs, 1),
                    MathF.Round(peakDbfs, 1),
                    finalGain,
                    Math.Round(sec, 1));
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                LogSafely($"Loudness analysis failed for '{Path.GetFileName(filePath)}': {ex}", isRun: IsLogEnabled);
                return null;
            }
            finally
            {
                sw.Stop();
                try { stream?.Dispose(); }
                catch (Exception ex) { LogSafely($"Loudness stream dispose failed: {ex.Message}", isRun: IsLogEnabled); }
            }
        }, ct);
}
