namespace MyCoolPlayer.MainProject.Services.Audio.Capabilities;

/// <summary>
/// Lean, zero-allocation per-channel mute/solo state manager, optional 48 kHz mono Corrscope ring buffer,
/// and per-channel RMS/peak VU tracker composed by Wave 1 and Wave 2 <see cref="IChipChannelStream"/> decoders.
/// </summary>
public sealed class ChipChannelScopeMixer
{
    const int DefaultScopeRingSize = 4096;

    readonly object _scopeLock = new();
    readonly int _ringSize;
    readonly bool _enableScope;

    bool[] _muted;
    bool[] _soloed;
    bool _anySoloed;

    float[][]? _scopeRings;
    int[]? _writePos;
    int[]? _validSamples;
    float[] _vuLeft;
    float[] _vuRight;
    float[] _peak;

    /// <summary>Creates a per-channel chip mixer with optional mono scope ring buffers.</summary>
    /// <param name="channelCount">Initial number of logical hardware channels.</param>
    /// <param name="scopeSampleRate">Sample rate of scope ring buffers in hertz (defaults to 48000 Hz).</param>
    /// <param name="enableScope">True to allocate non-destructive mono scope ring buffers.</param>
    /// <param name="scopeChannelCount">Optional cap on channels with scope buffers; defaults to <paramref name="channelCount"/>.</param>
    /// <param name="ringSize">Ring buffer capacity in samples per channel (defaults to 4096).</param>
    public ChipChannelScopeMixer(
        int channelCount,
        int scopeSampleRate = AppConstants.MasterSampleRate,
        bool enableScope = false,
        int scopeChannelCount = -1,
        int ringSize = DefaultScopeRingSize)
    {
        int count = Math.Max(0, channelCount);
        ScopeSampleRate = scopeSampleRate > 0 ? scopeSampleRate : AppConstants.MasterSampleRate;
        _ringSize = Math.Max(256, ringSize);
        _enableScope = enableScope;

        _muted = new bool[count];
        _soloed = new bool[count];
        _vuLeft = new float[count];
        _vuRight = new float[count];
        _peak = new float[count];
        ChannelCount = count;

        int scopes = enableScope ? (scopeChannelCount >= 0 ? Math.Min(count, scopeChannelCount) : count) : 0;
        AllocateScopeRingsLocked(scopes);
    }

    /// <summary>Total number of managed chip channels.</summary>
    public int ChannelCount { get; private set; }

    /// <summary>Number of channels backed by mono scope ring buffers.</summary>
    public int ScopeChannelCount { get; private set; }

    /// <summary>Sample rate of stored scope audio in hertz.</summary>
    public int ScopeSampleRate { get; }

    /// <summary>True when non-destructive per-channel scope buffers are active.</summary>
    public bool SupportsPerChannelScope => _scopeRings is not null && ScopeChannelCount > 0;

    /// <summary>True when at least one channel is currently soloed.</summary>
    public bool AnySoloed => _anySoloed;

    /// <summary>Count of channels currently audible after applying mute and solo state.</summary>
    public int AudibleChannelCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < ChannelCount; i++)
                if (IsAudible(i)) count++;
            return count;
        }
    }

    /// <summary>Resizes channel arrays (for example on subsong switch) while optionally preserving prior mute/solo states.</summary>
    /// <param name="channelCount">New hardware channel count.</param>
    /// <param name="scopeChannelCount">New scope channel count, or negative to match <paramref name="channelCount"/> when scope is enabled.</param>
    /// <param name="preserveMutes">True to retain existing mute and solo flags across overlapping channel indices.</param>
    public void Resize(int channelCount, int scopeChannelCount = -1, bool preserveMutes = false)
    {
        int count = Math.Max(0, channelCount);
        bool[] nextMuted = new bool[count];
        bool[] nextSoloed = new bool[count];
        if (preserveMutes)
        {
            int copy = Math.Min(count, ChannelCount);
            Array.Copy(_muted, nextMuted, copy);
            Array.Copy(_soloed, nextSoloed, copy);
        }

        _muted = nextMuted;
        _soloed = nextSoloed;
        ChannelCount = count;
        RecalculateAnySoloed();

        lock (_scopeLock)
        {
            _vuLeft = new float[count];
            _vuRight = new float[count];
            _peak = new float[count];
            int scopes = _enableScope ? (scopeChannelCount >= 0 ? Math.Min(count, scopeChannelCount) : count) : 0;
            AllocateScopeRingsLocked(scopes);
        }
    }

    /// <summary>Returns true when channel <paramref name="channelIndex"/> is explicitly muted.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <returns>True if muted.</returns>
    public bool IsMuted(int channelIndex) => (uint)channelIndex < (uint)ChannelCount && _muted[channelIndex];

    /// <summary>Returns true when channel <paramref name="channelIndex"/> is currently soloed.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <returns>True if soloed.</returns>
    public bool IsSoloed(int channelIndex) => (uint)channelIndex < (uint)ChannelCount && _soloed[channelIndex];

    /// <summary>Returns true when channel <paramref name="channelIndex"/> should produce audio given current mute and solo flags.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <returns>True if audible.</returns>
    public bool IsAudible(int channelIndex)
    {
        if ((uint)channelIndex >= (uint)ChannelCount) return false;
        return _anySoloed ? _soloed[channelIndex] && !_muted[channelIndex] : !_muted[channelIndex];
    }

    /// <summary>Sets the mute state of a single channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    /// <returns>True when the index was valid.</returns>
    public bool SetMute(int channelIndex, bool muted)
    {
        if ((uint)channelIndex >= (uint)ChannelCount) return false;
        _muted[channelIndex] = muted;
        if (muted)
        {
            if (_soloed[channelIndex])
            {
                _soloed[channelIndex] = false;
                RecalculateAnySoloed();
            }
        }
        else if (_anySoloed)
        {
            _soloed[channelIndex] = true;
        }
        return true;
    }

    /// <summary>Toggles the mute state of a single channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <returns>True when the index was valid.</returns>
    public bool ToggleMute(int channelIndex)
    {
        if ((uint)channelIndex >= (uint)ChannelCount) return false;
        bool currentlyAudible = IsAudible(channelIndex);
        if (_anySoloed && !currentlyAudible)
        {
            _soloed[channelIndex] = true;
            _muted[channelIndex] = false;
            RecalculateAnySoloed();
            return true;
        }
        return SetMute(channelIndex, currentlyAudible);
    }

    /// <summary>Toggles exclusive solo isolation on a single channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <returns>True when the index was valid.</returns>
    public bool ToggleSolo(int channelIndex)
    {
        if ((uint)channelIndex >= (uint)ChannelCount) return false;
        bool alreadyExclusive = _soloed[channelIndex] && CountSoloed() == 1;
        Array.Clear(_soloed);
        if (!alreadyExclusive)
        {
            _soloed[channelIndex] = true;
            _muted[channelIndex] = false;
        }
        RecalculateAnySoloed();
        return true;
    }

    /// <summary>Inverts effective audibility across all channels and clears solo isolation.</summary>
    /// <returns>True when at least one channel exists.</returns>
    public bool InvertMutes()
    {
        if (ChannelCount <= 0) return false;
        for (int i = 0; i < ChannelCount; i++)
            _muted[i] = IsAudible(i);
        Array.Clear(_soloed);
        _anySoloed = false;
        return true;
    }

    /// <summary>Applies a mute predicate across all channels and clears solo isolation.</summary>
    /// <param name="shouldMute">Predicate receiving channel index and total channel count.</param>
    /// <returns>True when at least one channel exists.</returns>
    public bool SetMuteMask(Func<int, int, bool> shouldMute)
    {
        if (ChannelCount <= 0) return false;
        Array.Clear(_soloed);
        _anySoloed = false;
        for (int i = 0; i < ChannelCount; i++)
            _muted[i] = shouldMute(i, ChannelCount);
        return true;
    }

    /// <summary>Unmutes every channel and clears all solo flags.</summary>
    public void ResetMutes()
    {
        Array.Clear(_muted);
        Array.Clear(_soloed);
        _anySoloed = false;
    }

    /// <summary>Builds a hardware voice-mute bitmask (up to 31 channels) where bit <c>i</c> is set when channel <c>i</c> is inaudible.</summary>
    /// <returns>Bitmask compatible with native emulator mute APIs such as <c>gme_mute_voices</c>.</returns>
    public int GetHardwareMuteMask()
    {
        int mask = 0;
        int limit = Math.Min(ChannelCount, 31);
        for (int i = 0; i < limit; i++)
            if (!IsAudible(i)) mask |= 1 << i;
        return mask;
    }

    /// <summary>Appends a single mono sample into a channel's non-destructive scope ring buffer.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="sample">Mono PCM sample in the range <c>-1..+1</c>.</param>
    public void WriteChannelSample(int channelIndex, float sample)
    {
        if (channelIndex < 0) return;

        lock (_scopeLock)
        {
            float[][]? rings = _scopeRings;
            int[]? writePos = _writePos;
            int[]? valid = _validSamples;
            if (rings is null || writePos is null || valid is null || (uint)channelIndex >= (uint)rings.Length)
                return;

            int pos = writePos[channelIndex];
            rings[channelIndex][pos] = sample;
            pos++;
            if (pos >= _ringSize) pos = 0;
            writePos[channelIndex] = pos;
            if (valid[channelIndex] < _ringSize) valid[channelIndex]++;
        }
    }

    /// <summary>Appends a block of mono samples into a channel's scope ring buffer and updates its RMS and peak VU.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="samples">Contiguous mono PCM samples.</param>
    /// <param name="vuScale">Optional RMS-to-VU display scaling factor (defaults to 2.4).</param>
    public void WriteChannelBlock(int channelIndex, ReadOnlySpan<float> samples, float vuScale = 2.4f)
    {
        if (samples.IsEmpty || channelIndex < 0) return;

        double sumSq = 0.0;
        float peak = 0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float s = samples[i];
            float abs = MathF.Abs(s);
            if (abs > peak) peak = abs;
            sumSq += s * s;
        }
        float rmsVu = Math.Clamp((float)Math.Sqrt(sumSq / samples.Length) * vuScale, 0f, 1f);

        lock (_scopeLock)
        {
            if ((uint)channelIndex >= (uint)_vuLeft.Length) return;

            _vuLeft[channelIndex] = rmsVu;
            _vuRight[channelIndex] = rmsVu;
            _peak[channelIndex] = Math.Clamp(peak, 0f, 1f);

            float[][]? rings = _scopeRings;
            int[]? writePos = _writePos;
            int[]? valid = _validSamples;
            if (rings is null || writePos is null || valid is null || (uint)channelIndex >= (uint)rings.Length)
                return;

            float[] ring = rings[channelIndex];
            int pos = writePos[channelIndex];
            int count = samples.Length;
            if (count >= _ringSize)
            {
                samples.Slice(count - _ringSize, _ringSize).CopyTo(ring);
                writePos[channelIndex] = 0;
                valid[channelIndex] = _ringSize;
            }
            else
            {
                int first = Math.Min(count, _ringSize - pos);
                samples[..first].CopyTo(ring.AsSpan(pos, first));
                if (first < count)
                    samples[first..].CopyTo(ring.AsSpan(0, count - first));
                writePos[channelIndex] = (pos + count) % _ringSize;
                valid[channelIndex] = Math.Min(_ringSize, valid[channelIndex] + count);
            }
        }
    }

    /// <summary>Updates stereo VU and peak telemetry for a channel without modifying its scope ring buffer.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="vuLeft">Normalized left VU level (<c>0..1</c>).</param>
    /// <param name="vuRight">Normalized right VU level (<c>0..1</c>).</param>
    public void UpdateChannelVu(int channelIndex, float vuLeft, float vuRight)
    {
        if (channelIndex < 0) return;
        lock (_scopeLock)
        {
            if ((uint)channelIndex >= (uint)_vuLeft.Length) return;
            float l = Math.Clamp(vuLeft, 0f, 1f);
            float r = Math.Clamp(vuRight, 0f, 1f);
            _vuLeft[channelIndex] = l;
            _vuRight[channelIndex] = r;
            _peak[channelIndex] = MathF.Max(l, r);
        }
    }

    /// <summary>Reads the latest stereo VU meters for a channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="vuLeft">Normalized left VU level.</param>
    /// <param name="vuRight">Normalized right VU level.</param>
    public void GetChannelVu(int channelIndex, out float vuLeft, out float vuRight)
    {
        if (channelIndex < 0 || !IsAudible(channelIndex))
        {
            vuLeft = 0f;
            vuRight = 0f;
            return;
        }
        lock (_scopeLock)
        {
            if ((uint)channelIndex >= (uint)_vuLeft.Length)
            {
                vuLeft = 0f;
                vuRight = 0f;
                return;
            }
            vuLeft = _vuLeft[channelIndex];
            vuRight = _vuRight[channelIndex];
        }
    }

    /// <summary>Copies the most recent mono scope samples for a channel without consuming or advancing the ring buffer.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="destination">Destination span receiving recent mono PCM samples.</param>
    /// <returns>Number of samples copied.</returns>
    public int CopyChannelScope(int channelIndex, Span<float> destination)
    {
        if (channelIndex < 0 || destination.IsEmpty)
            return 0;

        lock (_scopeLock)
        {
            float[][]? rings = _scopeRings;
            int[]? writePos = _writePos;
            int[]? valid = _validSamples;
            if (rings is null || writePos is null || valid is null || (uint)channelIndex >= (uint)rings.Length)
                return 0;

            int available = valid[channelIndex];
            if (available <= 0) return 0;
            int toCopy = Math.Min(destination.Length, available);
            float[] ring = rings[channelIndex];
            int start = (writePos[channelIndex] - toCopy + _ringSize) % _ringSize;
            int first = Math.Min(toCopy, _ringSize - start);
            ring.AsSpan(start, first).CopyTo(destination);
            if (first < toCopy)
                ring.AsSpan(0, toCopy - first).CopyTo(destination[first..]);
            return toCopy;
        }
    }

    /// <summary>Clears all scope ring buffers and resets VU meters to silence (for example on seek).</summary>
    public void ClearScopes()
    {
        lock (_scopeLock)
        {
            Array.Clear(_vuLeft);
            Array.Clear(_vuRight);
            Array.Clear(_peak);
            if (_scopeRings is not null && _writePos is not null && _validSamples is not null)
            {
                for (int i = 0; i < ScopeChannelCount; i++)
                    Array.Clear(_scopeRings[i]);
                Array.Clear(_writePos);
                Array.Clear(_validSamples);
            }
        }
    }

    void AllocateScopeRingsLocked(int scopes)
    {
        ScopeChannelCount = scopes;
        if (scopes <= 0)
        {
            _scopeRings = null;
            _writePos = null;
            _validSamples = null;
            return;
        }

        _scopeRings = new float[scopes][];
        for (int i = 0; i < scopes; i++)
            _scopeRings[i] = new float[_ringSize];
        _writePos = new int[scopes];
        _validSamples = new int[scopes];
    }

    void RecalculateAnySoloed()
    {
        for (int i = 0; i < ChannelCount; i++)
        {
            if (_soloed[i])
            {
                _anySoloed = true;
                return;
            }
        }
        _anySoloed = false;
    }

    int CountSoloed()
    {
        int count = 0;
        for (int i = 0; i < ChannelCount; i++)
            if (_soloed[i]) count++;
        return count;
    }
}
