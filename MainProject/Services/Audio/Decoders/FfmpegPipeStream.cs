using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using NAudio.Wave;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>
/// Jet-speed piped FFmpeg streaming decoder.
/// Starts streaming 48kHz stereo 32-bit float PCM immediately (~35ms) and resolves exact duration and rich metadata asynchronously
/// so audio startup is never blocked by ffprobe.
/// </summary>
public sealed class FfmpegPipeStream : IAudioTrackStream, IRichCultureMetadata
{
    const bool IsLogEnabled = true;
    const int RingFloatCapacity = AppConstants.MasterSampleRate * AppConstants.MasterChannels * 4;
    const int PrimaryStartupTimeoutMs = 2400;
    const int TolerantStartupTimeoutMs = 3600;

    readonly string _filePath;
    readonly string _ffmpegPath;
    readonly object _ringLock = new();
    readonly object _pipeLock = new();
    readonly ManualResetEventSlim _startupSignal = new(false);
    readonly float[] _ring = new float[RingFloatCapacity];
    int _readPos;
    int _writePos;
    int _available;

    Process? _process;
    CancellationTokenSource? _pumpCts;
    int _pipeGeneration;
    volatile bool _eof;
    volatile bool _ended;
    volatile bool _disposed;
    volatile bool _receivedAnySample;
    volatile bool _useTolerantDemux;
    string _lastStderr = string.Empty;
    long _samplesPlayed;
    double _seekOffsetSeconds;
    long _durationTicks;
    ModernTrackMetadata? _probedMetadata;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);
    public string DecoderName { get; private set; }
    public TimeSpan Duration => TimeSpan.FromTicks(Interlocked.Read(ref _durationTicks));
    public bool CanSeek => true;
    public bool IsEnded => _ended;
    public string? EmbeddedComment { get; private set; }

    public TimeSpan Position => TimeSpan.FromSeconds(_seekOffsetSeconds + (double)Interlocked.Read(ref _samplesPlayed) / (AppConstants.MasterSampleRate * AppConstants.MasterChannels));

    public FfmpegPipeStream(string filePath)
    {
        _filePath = filePath;
        _ffmpegPath = NativeLibraryLoader.ResolveToolExecutable("ffmpeg.exe")
            ?? throw new FileNotFoundException("ffmpeg.exe was not found in Decoders or PATH.");

        string ext = Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant();
        DecoderName = $"FFmpeg Stream ({ext})";

        if (ModernTrackMetadataProbe.TryGetCached(filePath) is { } cached)
        {
            _probedMetadata = cached;
            if (cached.Duration > TimeSpan.Zero)
                Interlocked.Exchange(ref _durationTicks, cached.Duration.Ticks);
            if (!string.IsNullOrWhiteSpace(cached.CleanComment))
                EmbeddedComment = cached.CleanComment;
        }
        else if (ModernTrackMetadataProbe.TryPeekFastHeaderDuration(filePath, out TimeSpan fastDuration, out string? fastComment))
        {
            Interlocked.Exchange(ref _durationTicks, fastDuration.Ticks);
            if (!string.IsNullOrWhiteSpace(fastComment))
                EmbeddedComment = fastComment;
        }

        // Start audio pipe with nested hung-process & tolerant-demux recovery
        InitializeVerifiedPipe(ext);

        // Probe exact duration + full tags asynchronously without delaying the first audio frame
        if (_probedMetadata is null)
            _ = ProbeMetadataAsync(filePath);
    }

    void InitializeVerifiedPipe(string extLabel)
    {
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            StartPipe(seekSeconds: 0, tolerantDemux: false);
            WaitForFirstSamplesOrFault(PrimaryStartupTimeoutMs, "standard");
        }
        catch (Exception primaryEx)
        {
            sw.Stop();
            LogSafely(
                $"FFmpeg primary pipe failed for '{Path.GetFileName(_filePath)}' after {sw.Elapsed.TotalMilliseconds:F1}ms; killing hung process tree and retrying with tolerant demux flags: {primaryEx.Message}",
                isRun: IsLogEnabled);

            Stopwatch fallbackSw = Stopwatch.StartNew();
            try
            {
                lock (_pipeLock) StopPipeLocked();
                _useTolerantDemux = true;
                DecoderName = $"FFmpeg Tolerant ({extLabel})";
                StartPipe(seekSeconds: 0, tolerantDemux: true);
                WaitForFirstSamplesOrFault(TolerantStartupTimeoutMs, "tolerant");
                fallbackSw.Stop();
                LogSafely(
                    $"FFmpeg tolerant demux recovery succeeded for '{Path.GetFileName(_filePath)}' in {fallbackSw.Elapsed.TotalMilliseconds:F1}ms.",
                    isRun: IsLogEnabled);
            }
            catch (Exception fallbackEx)
            {
                fallbackSw.Stop();
                Dispose();
                throw new AggregateException(
                    $"FFmpeg failed to decode '{Path.GetFileName(_filePath)}' in both standard and tolerant demux modes.",
                    primaryEx,
                    fallbackEx);
            }
        }
    }

    void WaitForFirstSamplesOrFault(int timeoutMs, string modeLabel)
    {
        bool signaled = _startupSignal.Wait(timeoutMs);
        if (_receivedAnySample)
            return;

        Process? proc;
        lock (_pipeLock) proc = _process;

        if (!signaled)
        {
            lock (_pipeLock) StopPipeLocked();
            throw new TimeoutException($"FFmpeg ({modeLabel}) timed out after {timeoutMs}ms without producing audio samples.");
        }

        int exitCode = -1;
        try
        {
            if (proc is { HasExited: true })
                exitCode = proc.ExitCode;
            else if (proc is not null && proc.WaitForExit(120))
                exitCode = proc.ExitCode;
        }
        catch { }

        string errDetail = string.IsNullOrWhiteSpace(_lastStderr) ? $"exitCode={exitCode}" : _lastStderr;
        throw new InvalidDataException($"FFmpeg ({modeLabel}) produced 0 audio samples ({errDetail}).");
    }

    async Task ProbeMetadataAsync(string filePath)
    {
        if (_disposed) return;
        try
        {
            var meta = await ModernTrackMetadataProbe.ProbeAsync(filePath).ConfigureAwait(false);
            if (_disposed) return;
            _probedMetadata = meta;
            if (!string.IsNullOrWhiteSpace(meta.CleanComment))
                EmbeddedComment = meta.CleanComment;
            if (meta.Duration > TimeSpan.Zero)
                Interlocked.Exchange(ref _durationTicks, meta.Duration.Ticks);

            AudioEngine.RefreshActiveStreamMetadata(this, meta);
            Events.MainEvents.NotifyTrackMetadataUpdated(filePath);
        }
        catch (Exception ex)
        {
            Log($"FFmpeg metadata probe failed for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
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
            DecodedPcmBytesPerSecond: AppConstants.MasterSampleRate * AppConstants.MasterChannels * 2);
    }

    void StartPipe(double seekSeconds, bool tolerantDemux)
    {
        lock (_pipeLock)
        {
            if (_disposed) return;
            int generation = Interlocked.Increment(ref _pipeGeneration);
            StopPipeLocked();
            _startupSignal.Reset();
            _lastStderr = string.Empty;
            lock (_ringLock)
            {
                _readPos = 0;
                _writePos = 0;
                _available = 0;
                _eof = false;
                _ended = false;
                _receivedAnySample = false;
                _seekOffsetSeconds = Math.Max(0, seekSeconds);
                Interlocked.Exchange(ref _samplesPlayed, 0);
            }

            var psi = new ProcessStartInfo
            {
                FileName = _ffmpegPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-hide_banner");
            psi.ArgumentList.Add("-loglevel");
            psi.ArgumentList.Add("error");
            psi.ArgumentList.Add("-nostdin");
            if (tolerantDemux)
            {
                psi.ArgumentList.Add("-fflags");
                psi.ArgumentList.Add("+genpts+igndts+discardcorrupt");
                psi.ArgumentList.Add("-err_detect");
                psi.ArgumentList.Add("ignore_err");
                psi.ArgumentList.Add("-probesize");
                psi.ArgumentList.Add("8000000");
                psi.ArgumentList.Add("-analyzeduration");
                psi.ArgumentList.Add("8000000");
            }
            if (seekSeconds > 0.01)
            {
                psi.ArgumentList.Add("-ss");
                psi.ArgumentList.Add(seekSeconds.ToString("0.###", CultureInfo.InvariantCulture));
            }
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(_filePath);
            psi.ArgumentList.Add("-vn");
            psi.ArgumentList.Add("-sn");
            psi.ArgumentList.Add("-dn");
            psi.ArgumentList.Add("-f");
            psi.ArgumentList.Add("f32le");
            psi.ArgumentList.Add("-acodec");
            psi.ArgumentList.Add("pcm_f32le");
            psi.ArgumentList.Add("-ac");
            psi.ArgumentList.Add("2");
            psi.ArgumentList.Add("-ar");
            psi.ArgumentList.Add(AppConstants.MasterSampleRate.ToString(CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("pipe:1");

            var proc = new Process { StartInfo = psi };
            proc.Start();
            _process = proc;

            _ = Task.Run(() =>
            {
                try
                {
                    string err = proc.StandardError.ReadToEnd();
                    if (!string.IsNullOrWhiteSpace(err))
                    {
                        string trimmed = err.Trim();
                        if (generation == Volatile.Read(ref _pipeGeneration))
                            _lastStderr = trimmed;
                        if (!_disposed)
                            Log($"FFmpeg stderr for '{Path.GetFileName(_filePath)}': {trimmed}", isRun: IsLogEnabled);
                    }
                }
                catch (Exception ex)
                {
                    if (!_disposed && generation == Volatile.Read(ref _pipeGeneration))
                        LogSafely($"FFmpeg stderr reader stopped for '{Path.GetFileName(_filePath)}': {ex.Message}", isRun: IsLogEnabled);
                }
            });

            var cts = new CancellationTokenSource();
            _pumpCts = cts;
            _ = Task.Factory.StartNew(() => PumpLoop(proc, generation, cts.Token), cts.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
    }

    void PumpLoop(Process proc, int generation, CancellationToken ct)
    {
        byte[] byteBuf = new byte[16384];
        int carry = 0;

        try
        {
            Stream stdout = proc.StandardOutput.BaseStream;
            while (!ct.IsCancellationRequested && generation == Volatile.Read(ref _pipeGeneration))
            {
                int bytesRead = stdout.Read(byteBuf, carry, byteBuf.Length - carry);
                if (bytesRead <= 0) break;

                int totalBytes = carry + bytesRead;
                // Keep stereo frame alignment (2 floats = 8 bytes per frame) so L/R channels can never swap
                int floatCount = (totalBytes / 8) * 2;
                int consumedBytes = floatCount * 4;
                carry = totalBytes - consumedBytes;

                ReadOnlySpan<float> floats = MemoryMarshal.Cast<byte, float>(byteBuf.AsSpan(0, consumedBytes));
                int srcOffset = 0;

                while (srcOffset < floatCount && !ct.IsCancellationRequested && generation == Volatile.Read(ref _pipeGeneration))
                {
                    int written = 0;
                    lock (_ringLock)
                    {
                        if (generation != Volatile.Read(ref _pipeGeneration)) break;
                        int free = (RingFloatCapacity - _available) & ~1;
                        if (free > 0)
                        {
                            int toWrite = Math.Min(free, floatCount - srcOffset) & ~1;
                            if (toWrite > 0)
                            {
                                int firstPart = Math.Min(toWrite, RingFloatCapacity - _writePos);
                                floats.Slice(srcOffset, firstPart).CopyTo(_ring.AsSpan(_writePos, firstPart));
                                int secondPart = toWrite - firstPart;
                                if (secondPart > 0)
                                    floats.Slice(srcOffset + firstPart, secondPart).CopyTo(_ring.AsSpan(0, secondPart));
                                _writePos = (_writePos + toWrite) % RingFloatCapacity;
                                _available += toWrite;
                                bool firstArrival = !_receivedAnySample;
                                _receivedAnySample = true;
                                written = toWrite;
                                if (firstArrival)
                                {
                                    try { _startupSignal.Set(); } catch (ObjectDisposedException) { }
                                }
                            }
                        }
                    }

                    if (written > 0)
                        srcOffset += written;
                    else
                        Thread.Sleep(4);
                }

                if (carry > 0)
                    Buffer.BlockCopy(byteBuf, consumedBytes, byteBuf, 0, carry);
            }
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested && !_disposed && generation == Volatile.Read(ref _pipeGeneration))
                Log($"FfmpegPipeStream pump error for '{Path.GetFileName(_filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }
        finally
        {
            if (generation == Volatile.Read(ref _pipeGeneration))
            {
                _eof = true;
                try { _startupSignal.Set(); } catch (ObjectDisposedException) { }
            }
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        if (_disposed || _ended) return 0;
        count &= ~1;
        if (count <= 0) return 0;

        int filled = 0;
        int waitSpins = 0;
        int maxSpins = _receivedAnySample ? 10 : 40; // Brief initial warmup on first read only

        while (filled < count)
        {
            int chunk = 0;
            lock (_ringLock)
            {
                int availEven = _available & ~1;
                if (availEven > 0)
                {
                    chunk = Math.Min(availEven, count - filled) & ~1;
                    int firstPart = Math.Min(chunk, RingFloatCapacity - _readPos);
                    Array.Copy(_ring, _readPos, buffer, offset + filled, firstPart);
                    int secondPart = chunk - firstPart;
                    if (secondPart > 0)
                        Array.Copy(_ring, 0, buffer, offset + filled + firstPart, secondPart);
                    _readPos = (_readPos + chunk) % RingFloatCapacity;
                    _available -= chunk;
                }
            }

            if (chunk > 0)
            {
                filled += chunk;
                Interlocked.Add(ref _samplesPlayed, chunk);
                continue;
            }

            if (_eof)
            {
                if (filled == 0) _ended = true;
                break;
            }

            if (++waitSpins > maxSpins)
            {
                Array.Clear(buffer, offset + filled, count - filled);
                return count;
            }
            Thread.Sleep(2);
        }

        if (Interlocked.Read(ref _durationTicks) == 0 && _ended)
            Interlocked.Exchange(ref _durationTicks, Position.Ticks);

        return filled;
    }

    public void Seek(TimeSpan position)
    {
        if (_disposed) return;
        double target = Math.Max(0, position.TotalSeconds);
        TimeSpan dur = Duration;
        if (dur > TimeSpan.Zero)
            target = Math.Min(target, dur.TotalSeconds);

        try
        {
            StartPipe(target, _useTolerantDemux);
        }
        catch (Exception seekEx) when (!_useTolerantDemux && !_disposed)
        {
            LogSafely($"FFmpeg seek pipe restart failed in standard mode at {target:F2}s; retrying in tolerant mode: {seekEx.Message}", isRun: IsLogEnabled);
            _useTolerantDemux = true;
            StartPipe(target, tolerantDemux: true);
        }
    }

    void StopPipeLocked()
    {
        try { _pumpCts?.Cancel(); }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { LogSafely($"FFmpeg pump cancel failed: {ex.Message}", isRun: IsLogEnabled); }
        try
        {
            if (_process is { HasExited: false })
                _process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) { LogSafely($"FFmpeg process kill failed: {ex.Message}", isRun: IsLogEnabled); }
        try { _process?.Dispose(); }
        catch (Exception ex) { LogSafely($"FFmpeg process dispose failed: {ex.Message}", isRun: IsLogEnabled); }
        _process = null;
        try { _pumpCts?.Dispose(); }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { LogSafely($"FFmpeg pump CTS dispose failed: {ex.Message}", isRun: IsLogEnabled); }
        _pumpCts = null;
    }

    public void Dispose()
    {
        lock (_pipeLock)
        {
            if (_disposed) return;
            _disposed = true;
            Interlocked.Increment(ref _pipeGeneration);
            StopPipeLocked();
            try { _startupSignal.Set(); } catch (ObjectDisposedException) { }
            try { _startupSignal.Dispose(); } catch (ObjectDisposedException) { }
        }
    }
}
