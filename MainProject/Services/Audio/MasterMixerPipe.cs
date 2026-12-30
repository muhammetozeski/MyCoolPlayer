using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>
/// Real-time 48 kHz IEEE-float <see cref="IWaveProvider"/> master mixer that always passes managed <see cref="float"/> buffers
/// to decoders (avoiding NAudio <c>WaveBuffer</c> byte/float union casts) while handling crossfading, linear speed resampling,
/// anti-pop micro-fades, NaN/Infinity sanitization, equalizer/spectrum taps, auto-RMS normalization, and soft limiting.
/// </summary>
internal sealed class MasterMixerPipe : IWaveProvider
{
    const bool IsLogEnabled = true;
    const int AntiPopFadeFrames = 576; // 12 ms at 48 kHz eliminates click/pop on play and seek

    readonly object _streamLock = new();
    IAudioTrackStream? _current;
    IAudioTrackStream? _fadingOut;
    int _crossfadeTotalFrames;
    int _crossfadeRemainingFrames;
    float[] _mixBuf = new float[8192];
    float[] _fadeBuf = new float[8192];
    float[] _speedSrcBuf = new float[16384];
    volatile bool _playing;
    bool _endNotified;
    int _fadeRemainingFrames;

    /// <summary>Gets or sets linear output volume gain.</summary>
    public float Volume { get; set; } = 0.85f;

    /// <summary>Gets or sets whether output samples are silenced.</summary>
    public bool IsMuted { get; set; }

    /// <summary>Gets or sets playback resampling speed multiplier.</summary>
    public float PlaybackSpeed { get; set; } = 1.0f;

    /// <summary>Gets the RMS level of the most recently mixed PCM buffer.</summary>
    public float LastRms { get; private set; }

    /// <summary>Gets the absolute peak sample level of the most recently mixed PCM buffer.</summary>
    public float LastPeak { get; private set; }

    /// <summary>Gets the current smoothed auto-normalization gain multiplier.</summary>
    public float ActiveNormalizeGain { get; private set; } = 1.0f;

    /// <summary>Gets the total count of non-finite samples replaced with zero.</summary>
    public long BadSampleCount { get; private set; }

    /// <summary>Raised asynchronously when the active stream finishes naturally or reaches its loop policy limit.</summary>
    public event Action<IAudioTrackStream>? StreamEnded;

    /// <summary>Raised asynchronously when reading from the active stream throws an exception.</summary>
    public event Action<IAudioTrackStream, Exception>? StreamFaulted;

    /// <summary>Gets the fixed 48 kHz stereo IEEE-float mixer output format.</summary>
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

    /// <summary>Schedules a 12 ms linear ramp-in fade on subsequent samples to prevent click/pop artifacts.</summary>
    public void TriggerAntiPopFade()
    {
        lock (_streamLock) _fadeRemainingFrames = AntiPopFadeFrames;
    }

    /// <summary>Swaps the active decoder stream, optionally crossfading out the previous stream.</summary>
    /// <param name="next">Replacement stream, or <see langword="null"/> to stop.</param>
    /// <param name="playing">Whether playback should be active after the swap.</param>
    /// <param name="crossfadeSeconds">Crossfade duration in seconds; values below 0.25 disable crossfade.</param>
    /// <returns>A displaced stream that the caller should dispose immediately outside the audio thread, if any.</returns>
    public IAudioTrackStream? SwapStream(IAudioTrackStream? next, bool playing, float crossfadeSeconds = 0f)
    {
        IAudioTrackStream? toDisposeImmediately = null;
        lock (_streamLock)
        {
            IAudioTrackStream? previous = _current;
            _current = next;
            _playing = playing;
            _endNotified = false;

            if (playing && next is not null && previous is not null && crossfadeSeconds >= 0.25f)
            {
                // Finish any older fading-out stream before assigning the new outgoing stream
                toDisposeImmediately = _fadingOut;
                _fadingOut = previous;
                _crossfadeTotalFrames = Math.Max(AntiPopFadeFrames, (int)(crossfadeSeconds * AppConstants.MasterSampleRate));
                _crossfadeRemainingFrames = _crossfadeTotalFrames;
                _fadeRemainingFrames = 0;
                return toDisposeImmediately;
            }

            // No crossfade: dispose any active fade-out in background and return previous
            if (_fadingOut is not null)
            {
                var oldFade = _fadingOut;
                _fadingOut = null;
                _crossfadeRemainingFrames = 0;
                _ = Task.Run(() =>
                {
                    try { oldFade.Dispose(); }
                    catch (Exception ex) { Log($"Crossfade stream dispose failed: {ex.Message}", isRun: IsLogEnabled); }
                });
            }

            if (playing) _fadeRemainingFrames = AntiPopFadeFrames;
            ActiveNormalizeGain = 1.0f;
            LastRms = 0f;
            LastPeak = 0f;
            return previous;
        }
    }

    /// <summary>Updates playback state, resetting meter levels on pause and triggering anti-pop fade on resume.</summary>
    /// <param name="playing">True to mix active stream audio; false to emit silence.</param>
    public void SetPlaying(bool playing)
    {
        lock (_streamLock)
        {
            _playing = playing;
            if (playing)
            {
                _endNotified = false;
                _fadeRemainingFrames = AntiPopFadeFrames;
            }
            else
            {
                LastRms = 0f;
                LastPeak = 0f;
            }
        }
    }

    /// <summary>Pulls, mixes, processes, and copies stereo IEEE-float samples into <paramref name="buffer"/>.</summary>
    /// <param name="buffer">Destination byte buffer supplied by the audio device.</param>
    /// <param name="offset">Start offset in <paramref name="buffer"/>.</param>
    /// <param name="count">Number of bytes requested.</param>
    /// <returns>Always returns <paramref name="count"/> bytes so the output stream stays continuous.</returns>
    public int Read(byte[] buffer, int offset, int count)
    {
        int floatCount = count / sizeof(float);
        int byteCount = floatCount * sizeof(float);

        if (!_playing || floatCount <= 0)
        {
            Array.Clear(buffer, offset, count);
            return count;
        }

        if (_mixBuf.Length < floatCount)
            _mixBuf = new float[floatCount];

        int read = 0;
        IAudioTrackStream? endedStream = null;
        IAudioTrackStream? faultedStream = null;
        IAudioTrackStream? completedFadeStream = null;
        Exception? faultEx = null;

        lock (_streamLock)
        {
            if (_current is not null && !_endNotified)
            {
                try
                {
                    float spd = PlaybackSpeed;
                    if (MathF.Abs(spd - 1.0f) < 0.005f)
                    {
                        read = _current.Read(_mixBuf, 0, floatCount);
                    }
                    else
                    {
                        int outFrames = floatCount / 2;
                        int srcFramesNeeded = Math.Max(2, (int)MathF.Ceiling(outFrames * spd) + 1);
                        int srcFloatsNeeded = srcFramesNeeded * 2;
                        if (_speedSrcBuf.Length < srcFloatsNeeded) _speedSrcBuf = new float[srcFloatsNeeded];
                        int srcReadFloats = _current.Read(_speedSrcBuf, 0, srcFloatsNeeded);
                        int srcFramesRead = srcReadFloats / 2;
                        if (srcFramesRead <= 1)
                        {
                            read = 0;
                        }
                        else
                        {
                            int producedFrames = 0;
                            for (int f = 0; f < outFrames; f++)
                            {
                                float pos = f * spd;
                                int i0 = (int)pos;
                                if (i0 >= srcFramesRead - 1) break;
                                float frac = pos - i0;
                                int idx0 = i0 * 2;
                                int idx1 = idx0 + 2;
                                _mixBuf[f * 2] = _speedSrcBuf[idx0] + (_speedSrcBuf[idx1] - _speedSrcBuf[idx0]) * frac;
                                _mixBuf[f * 2 + 1] = _speedSrcBuf[idx0 + 1] + (_speedSrcBuf[idx1 + 1] - _speedSrcBuf[idx0 + 1]) * frac;
                                producedFrames++;
                            }
                            read = producedFrames * 2;
                        }
                    }

                    if ((_current is ILoopPolicyStream lp && lp.HasReachedPolicyEnd) || (read == 0 && _current.IsEnded))
                    {
                        _endNotified = true;
                        _playing = false;
                        endedStream = _current;
                    }
                }
                catch (Exception ex)
                {
                    read = 0;
                    _endNotified = true;
                    _playing = false;
                    faultedStream = _current;
                    faultEx = ex;
                }
            }

            // Dual-stream seamless crossfade mix (outgoing fades out while incoming fades in)
            if (_fadingOut is not null && _crossfadeRemainingFrames > 0)
            {
                if (_fadeBuf.Length < floatCount) _fadeBuf = new float[floatCount];
                int fadeRead = 0;
                try { fadeRead = _fadingOut.Read(_fadeBuf, 0, floatCount); }
                catch (Exception ex)
                {
                    Log($"Crossfade outgoing read failed: {ex.Message}", isRun: IsLogEnabled);
                    fadeRead = 0;
                }

                if (fadeRead > 0)
                {
                    if (fadeRead < floatCount) Array.Clear(_fadeBuf, fadeRead, floatCount - fadeRead);

                    int total = Math.Max(1, _crossfadeTotalFrames);
                    int frames = Math.Max(read, fadeRead) / 2;
                    for (int f = 0; f < frames; f++)
                    {
                        float outGain = _crossfadeRemainingFrames > 0 ? (float)_crossfadeRemainingFrames / total : 0f;
                        float inGain = 1f - outGain;
                        if (_crossfadeRemainingFrames > 0) _crossfadeRemainingFrames--;
                        int idx = f * 2;
                        float rawInL = idx < read ? _mixBuf[idx] : 0f;
                        float rawInR = idx + 1 < read ? _mixBuf[idx + 1] : 0f;
                        float inL = float.IsFinite(rawInL) ? rawInL : 0f;
                        float inR = float.IsFinite(rawInR) ? rawInR : 0f;
                        float outL = float.IsFinite(_fadeBuf[idx]) ? _fadeBuf[idx] : 0f;
                        float outR = float.IsFinite(_fadeBuf[idx + 1]) ? _fadeBuf[idx + 1] : 0f;
                        _mixBuf[idx] = inL * inGain + outL * outGain;
                        _mixBuf[idx + 1] = inR * inGain + outR * outGain;
                    }
                    read = Math.Max(read, fadeRead);
                }

                if (_crossfadeRemainingFrames <= 0 || fadeRead == 0)
                {
                    completedFadeStream = _fadingOut;
                    _fadingOut = null;
                    _crossfadeRemainingFrames = 0;
                }
            }
        }

        if (completedFadeStream is not null)
            _ = Task.Run(() =>
            {
                try { completedFadeStream.Dispose(); }
                catch (Exception ex) { Log($"Completed crossfade stream dispose failed: {ex.Message}", isRun: IsLogEnabled); }
            });

        if (read < floatCount)
            Array.Clear(_mixBuf, read, floatCount - read);

        if (read > 0)
        {
            // Sanitize any NaN/Infinity samples from exotic decoders before DSP/output
            double sumSq = 0;
            float peak = 0f;
            for (int i = 0; i < read; i++)
            {
                float s = _mixBuf[i];
                if (!float.IsFinite(s))
                {
                    s = 0f;
                    _mixBuf[i] = 0f;
                    BadSampleCount++;
                }
                float abs = MathF.Abs(s);
                if (abs > peak) peak = abs;
                sumSq += s * s;
            }
            LastRms = (float)Math.Sqrt(sumSq / read);
            LastPeak = peak;

            AudioEngine.Equalizer.ProcessInterleaved(_mixBuf, 0, read);
            AudioEngine.Enhancer.ProcessInterleaved(_mixBuf, 0, read);
            AudioEngine.Spectrum.PushInterleavedStereo(_mixBuf, 0, read);
        }

        float normGain = 1.0f;
        if (Settings.AutoNormalizeLoudness.Value && read > 0)
        {
            // Smooth RMS loudness normalizer (target ~ -13 dBFS = 0.22 RMS, gated above noise floor)
            if (LastRms > 0.008f)
            {
                float desired = Math.Clamp(0.22f / LastRms, 0.35f, 2.8f);
                float alpha = desired < ActiveNormalizeGain ? 0.09f : 0.022f;
                ActiveNormalizeGain += (desired - ActiveNormalizeGain) * alpha;
            }
            normGain = ActiveNormalizeGain;
        }
        else
        {
            ActiveNormalizeGain = 1.0f;
        }

        float trackGainDb = AudioEngine.CurrentTrack?.GainDb ?? 0f;
        float trackGain = MathF.Abs(trackGainDb) >= 0.05f ? MathF.Pow(10f, Math.Clamp(trackGainDb, -12f, 12f) / 20f) : 1.0f;
        float gain = IsMuted ? 0f : Volume * normGain * trackGain * AudioEngine.ActiveSleepFadeGain;
        bool useLimiter = Settings.SoftLimiterEnabled.Value || Settings.AutoNormalizeLoudness.Value || trackGain > 1.02f;
        if (gain == 0f)
        {
            Array.Clear(_mixBuf, 0, floatCount);
        }
        else
        {
            int fadeRem = _fadeRemainingFrames;
            for (int i = 0; i < read; i += 2)
            {
                float env = 1f;
                if (fadeRem > 0)
                {
                    env = 1f - (float)fadeRem / AntiPopFadeFrames;
                    fadeRem--;
                }
                float g = gain * env;
                float l = _mixBuf[i] * g;
                float r = (i + 1 < read ? _mixBuf[i + 1] : 0f) * g;
                if (useLimiter)
                {
                    const float threshold = 0.88f;
                    const float knee = 1f - threshold;
                    float absL = MathF.Abs(l);
                    if (absL > threshold)
                        l = MathF.Sign(l) * (threshold + knee * MathF.Tanh((absL - threshold) / knee));
                    float absR = MathF.Abs(r);
                    if (absR > threshold)
                        r = MathF.Sign(r) * (threshold + knee * MathF.Tanh((absR - threshold) / knee));
                }
                else
                {
                    l = Math.Clamp(l, -1f, 1f);
                    r = Math.Clamp(r, -1f, 1f);
                }
                _mixBuf[i] = l;
                if (i + 1 < read) _mixBuf[i + 1] = r;
            }
            _fadeRemainingFrames = fadeRem;
        }

        Buffer.BlockCopy(_mixBuf, 0, buffer, offset, byteCount);
        if (byteCount < count)
            Array.Clear(buffer, offset + byteCount, count - byteCount);

        if (faultedStream is not null && faultEx is not null)
            Task.Run(() => StreamFaulted?.Invoke(faultedStream, faultEx));
        else if (endedStream is not null)
            Task.Run(() => StreamEnded?.Invoke(endedStream));

        return count;
    }
}
