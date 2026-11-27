using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>
/// Jet-speed piped FFmpeg streaming decoder.
/// Starts streaming 48kHz stereo 32-bit float PCM immediately (~35ms) and resolves exact duration asynchronously
/// so audio startup is never blocked by ffprobe.
/// </summary>
public sealed class FfmpegPipeStream : IAudioTrackStream
{
    const bool IsLogEnabled = true;
    const int RingFloatCapacity = AppConstants.MasterSampleRate * AppConstants.MasterChannels * 4;

    readonly string _filePath;
    readonly string _ffmpegPath;
    readonly object _ringLock = new();
    readonly object _pipeLock = new();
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
    long _samplesPlayed;
    double _seekOffsetSeconds;
    long _durationTicks;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);
    public string DecoderName { get; }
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

        // Start audio pipe FIRST for instant jet-speed playback
        StartPipe(0);

        // Probe exact duration + comment asynchronously without delaying the first audio frame
        _ = Task.Run(() => ProbeMetadataAsync(filePath));
    }

    void ProbeMetadataAsync(string filePath)
    {
        if (_disposed) return;
        try
        {
            using var tf = TagLib.File.Create(filePath);
            if (!string.IsNullOrWhiteSpace(tf.Tag?.Comment))
                EmbeddedComment = tf.Tag.Comment;
            if (tf.Properties?.Duration > TimeSpan.Zero)
            {
                Interlocked.Exchange(ref _durationTicks, tf.Properties.Duration.Ticks);
                return;
            }
        }
        catch (Exception ex)
        {
            Log($"FFmpeg TagLib probe skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }

        if (_disposed) return;
        try
        {
            string? ffprobe = NativeLibraryLoader.ResolveToolExecutable("ffprobe.exe");
            if (ffprobe is null) return;

            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = ffprobe,
                    ArgumentList = { "-v", "error", "-show_entries", "format=duration", "-of", "default=noprint_wrappers=1:nokey=1", filePath },
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            p.Start();
            var errDrain = p.StandardError.ReadToEndAsync();
            string output = p.StandardOutput.ReadToEnd().Trim();
            if (!p.WaitForExit(2000))
            {
                try { p.Kill(entireProcessTree: true); } catch (Exception) { }
            }
            _ = errDrain;
            if (double.TryParse(output, NumberStyles.Float, CultureInfo.InvariantCulture, out double secs) && double.IsFinite(secs) && secs > 0)
                Interlocked.Exchange(ref _durationTicks, TimeSpan.FromSeconds(secs).Ticks);
        }
        catch (Exception ex)
        {
            Log($"ffprobe duration probe failed for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }
    }

    void StartPipe(double seekSeconds)
    {
        lock (_pipeLock)
        {
            if (_disposed) return;
            int generation = Interlocked.Increment(ref _pipeGeneration);
            StopPipeLocked();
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
            if (seekSeconds > 0.01)
            {
                psi.ArgumentList.Add("-ss");
                psi.ArgumentList.Add(seekSeconds.ToString("0.###", CultureInfo.InvariantCulture));
            }
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(_filePath);
            psi.ArgumentList.Add("-vn");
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
                    if (!string.IsNullOrWhiteSpace(err) && !_disposed)
                        Log($"FFmpeg stderr for '{Path.GetFileName(_filePath)}': {err.Trim()}", isRun: IsLogEnabled);
                }
                catch (Exception ex)
                {
                    if (!_disposed && generation == Volatile.Read(ref _pipeGeneration))
                        Log($"FFmpeg stderr reader stopped for '{Path.GetFileName(_filePath)}': {ex.Message}", isRun: IsLogEnabled);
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
                                _receivedAnySample = true;
                                written = toWrite;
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
                _eof = true;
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
        StartPipe(target);
    }

    void StopPipeLocked()
    {
        try { _pumpCts?.Cancel(); }
        catch (Exception ex) { Log($"FFmpeg pump cancel failed: {ex.Message}", isRun: IsLogEnabled); }
        try
        {
            if (_process is { HasExited: false })
                _process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) { Log($"FFmpeg process kill failed: {ex.Message}", isRun: IsLogEnabled); }
        try { _process?.Dispose(); }
        catch (Exception ex) { Log($"FFmpeg process dispose failed: {ex.Message}", isRun: IsLogEnabled); }
        _process = null;
        try { _pumpCts?.Dispose(); }
        catch (Exception ex) { Log($"FFmpeg pump CTS dispose failed: {ex.Message}", isRun: IsLogEnabled); }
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
        }
    }
}
