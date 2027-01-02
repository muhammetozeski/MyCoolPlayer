namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>
/// Zero-allocation 48 kHz stereo phase-locked WSOLA (Waveform Similarity Overlap-Add) time-stretcher
/// paired with a 4-point Hermite cubic pitch resampler so playback speed changes can preserve original musical pitch
/// without metallic phase artifacts while also supporting independent semitone pitch shifting and classic tape vari-speed.
/// </summary>
internal sealed class TimePitchDsp
{
    const int Channels = 2;
    const int WindowFrames = 1440; // 30 ms @ 48 kHz
    const int HopFrames = WindowFrames / 2; // 15 ms (50% Constant-Overlap-Add)
    const int SeekRadiusFrames = 480; // +-10 ms phase alignment search window
    const int CorrelationStride = 4;
    const int InputCapacityFrames = 16384;
    const int StretchedCapacityFrames = 16384;

    static readonly float[] HannWindow = BuildHannWindow();

    readonly float[] _inBuf = new float[InputCapacityFrames * Channels];
    readonly float[] _overlapTail = new float[HopFrames * Channels];
    readonly float[] _stretchedBuf = new float[StretchedCapacityFrames * Channels];
    readonly float[] _pullScratch = new float[4096 * Channels];

    int _inFrames;
    double _analysisFramePos;
    int _prevChosenPos;
    bool _hasOverlapTail;

    int _stretchedStartFrame;
    int _stretchedAvailableFrames;
    double _pitchReadOffset;

    double _tapePhase;
    readonly float[] _tapeHist = new float[4 * Channels];
    int _tapeHistValid;

    static float[] BuildHannWindow()
    {
        float[] win = new float[WindowFrames];
        double scale = 2.0 * Math.PI / WindowFrames;
        for (int i = 0; i < WindowFrames; i++)
            win[i] = (float)(0.5 * (1.0 - Math.Cos(scale * i)));
        return win;
    }

    /// <summary>Clears buffered audio history on track change or seek so stale audio never bleeds across discontinuities.</summary>
    public void Reset()
    {
        _inFrames = 0;
        _analysisFramePos = 0.0;
        _prevChosenPos = 0;
        _hasOverlapTail = false;
        _stretchedStartFrame = 0;
        _stretchedAvailableFrames = 0;
        _pitchReadOffset = 0.0;
        _tapePhase = 0.0;
        _tapeHistValid = 0;
        Array.Clear(_overlapTail, 0, _overlapTail.Length);
    }

    /// <summary>
    /// Pulls and transforms stereo interleaved 48 kHz samples from <paramref name="source"/> according to
    /// <paramref name="speed"/>, <paramref name="preservePitch"/>, and <paramref name="pitchSemitones"/>.
    /// </summary>
    /// <param name="source">Active stereo float decoder stream.</param>
    /// <param name="destination">Interleaved stereo destination buffer.</param>
    /// <param name="floatCount">Requested float sample count (must be an even stereo multiple).</param>
    /// <param name="speed">Playback rate multiplier (for example 0.50 .. 2.50).</param>
    /// <param name="preservePitch">True to preserve musical pitch across speed changes; false for natural tape vari-speed.</param>
    /// <param name="pitchSemitones">Additional pitch transposition in semitones (-12 .. +12).</param>
    /// <returns>Number of stereo float samples written into <paramref name="destination"/>.</returns>
    public int Process(
        IAudioTrackStream source,
        float[] destination,
        int floatCount,
        float speed,
        bool preservePitch,
        float pitchSemitones)
    {
        int outFramesRequested = floatCount / Channels;
        if (outFramesRequested <= 0)
            return 0;

        float safeSpeed = Math.Clamp(speed, 0.25f, 3.0f);
        float clampedSemi = Math.Clamp(pitchSemitones, -12.0f, 12.0f);
        float semiRatio = MathF.Abs(clampedSemi) < 0.001f ? 1.0f : MathF.Pow(2.0f, clampedSemi / 12.0f);

        // Exact 1.0x speed and 0 semitones: bit-exact zero-overhead bypass.
        if (MathF.Abs(safeSpeed - 1.0f) < 0.0005f && MathF.Abs(semiRatio - 1.0f) < 0.0005f)
        {
            if (_inFrames > 0 || _stretchedAvailableFrames > 0 || _tapeHistValid > 0)
                Reset();
            return source.Read(destination, 0, outFramesRequested * Channels);
        }

        // Classic natural tape vari-speed (preservePitch == false and no independent semitone offset):
        // continuous fractional Hermite 4-point cubic resampling with zero block-boundary discontinuities.
        if (!preservePitch && MathF.Abs(semiRatio - 1.0f) < 0.0005f)
        {
            if (_inFrames > 0 || _stretchedAvailableFrames > 0)
            {
                _inFrames = 0;
                _stretchedStartFrame = 0;
                _stretchedAvailableFrames = 0;
                _hasOverlapTail = false;
            }
            return ProcessTapeVariSpeed(source, destination, outFramesRequested, safeSpeed);
        }

        float pitchFactor = preservePitch ? semiRatio : safeSpeed * semiRatio;
        float tempoFactor = safeSpeed / pitchFactor; // Input frames consumed per stretched frame

        // If tempoFactor is effectively 1.0 (e.g., speed == pitchFactor), pure cubic pitch resampling suffices.
        if (MathF.Abs(tempoFactor - 1.0f) < 0.0005f)
        {
            return ProcessTapeVariSpeed(source, destination, outFramesRequested, pitchFactor);
        }

        // Full WSOLA time-stretching (tempoFactor) followed by optional cubic pitch resampling (pitchFactor).
        bool needsPitchResample = MathF.Abs(pitchFactor - 1.0f) >= 0.0005f;
        if (!needsPitchResample)
        {
            return DrainWsolaDirect(source, destination, outFramesRequested, tempoFactor);
        }

        return DrainWsolaWithPitch(source, destination, outFramesRequested, tempoFactor, pitchFactor);
    }

    int ProcessTapeVariSpeed(IAudioTrackStream source, float[] destination, int outFramesRequested, float rate)
    {
        if (_tapeHistValid == 0)
        {
            int seedFloats = source.Read(_pullScratch, 0, 4 * Channels);
            int seedFrames = seedFloats / Channels;
            if (seedFrames <= 0)
                return 0;

            // Duplicate first sample for p[-1] continuity, then fill p[0..2]
            _tapeHist[0] = _pullScratch[0];
            _tapeHist[1] = _pullScratch[1];
            for (int i = 0; i < 3; i++)
            {
                int srcIdx = Math.Min(i, seedFrames - 1) * Channels;
                _tapeHist[(i + 1) * 2] = _pullScratch[srcIdx];
                _tapeHist[(i + 1) * 2 + 1] = _pullScratch[srcIdx + 1];
            }
            _tapeHistValid = seedFrames;
            _tapePhase = 0.0;
        }

        int produced = 0;
        bool sourceEof = false;

        while (produced < outFramesRequested)
        {
            while (_tapePhase >= 1.0)
            {
                // Advance sliding 4-frame window by 1 frame
                _tapeHist[0] = _tapeHist[2];
                _tapeHist[1] = _tapeHist[3];
                _tapeHist[2] = _tapeHist[4];
                _tapeHist[3] = _tapeHist[5];
                _tapeHist[4] = _tapeHist[6];
                _tapeHist[5] = _tapeHist[7];

                if (!sourceEof)
                {
                    int got = source.Read(_pullScratch, 0, Channels);
                    if (got >= Channels)
                    {
                        _tapeHist[6] = _pullScratch[0];
                        _tapeHist[7] = _pullScratch[1];
                    }
                    else
                    {
                        sourceEof = true;
                        _tapeHistValid--;
                    }
                }
                else
                {
                    _tapeHistValid--;
                }

                _tapePhase -= 1.0;
                if (_tapeHistValid <= 0)
                    return produced * Channels;
            }

            float t = (float)_tapePhase;
            int dstIdx = produced * Channels;
            destination[dstIdx] = EvalHermite(_tapeHist[0], _tapeHist[2], _tapeHist[4], _tapeHist[6], t);
            destination[dstIdx + 1] = EvalHermite(_tapeHist[1], _tapeHist[3], _tapeHist[5], _tapeHist[7], t);
            produced++;
            _tapePhase += rate;
        }

        return produced * Channels;
    }

    int DrainWsolaDirect(IAudioTrackStream source, float[] destination, int outFramesRequested, float tempoFactor)
    {
        int writtenFrames = 0;
        while (writtenFrames < outFramesRequested)
        {
            if (_stretchedAvailableFrames <= 0)
            {
                if (!ProduceOneWsolaHop(source, tempoFactor))
                    break;
            }

            int copyFrames = Math.Min(outFramesRequested - writtenFrames, _stretchedAvailableFrames);
            Array.Copy(
                _stretchedBuf,
                _stretchedStartFrame * Channels,
                destination,
                writtenFrames * Channels,
                copyFrames * Channels);

            _stretchedStartFrame += copyFrames;
            _stretchedAvailableFrames -= copyFrames;
            if (_stretchedAvailableFrames == 0)
                _stretchedStartFrame = 0;
            writtenFrames += copyFrames;
        }

        return writtenFrames * Channels;
    }

    int DrainWsolaWithPitch(IAudioTrackStream source, float[] destination, int outFramesRequested, float tempoFactor, float pitchFactor)
    {
        int produced = 0;
        while (produced < outFramesRequested)
        {
            int neededFrames = (int)_pitchReadOffset + 4;
            while (_stretchedAvailableFrames < neededFrames)
            {
                if (!ProduceOneWsolaHop(source, tempoFactor))
                    break;
            }

            if (_stretchedAvailableFrames < 2)
                break;

            int baseIdx = (int)_pitchReadOffset;
            if (baseIdx >= _stretchedAvailableFrames - 1)
                break;

            float frac = (float)(_pitchReadOffset - baseIdx);
            int f0 = _stretchedStartFrame + Math.Max(0, baseIdx - 1);
            int f1 = _stretchedStartFrame + baseIdx;
            int f2 = _stretchedStartFrame + Math.Min(_stretchedAvailableFrames - 1, baseIdx + 1);
            int f3 = _stretchedStartFrame + Math.Min(_stretchedAvailableFrames - 1, baseIdx + 2);

            int dstIdx = produced * Channels;
            destination[dstIdx] = EvalHermite(
                _stretchedBuf[f0 * 2], _stretchedBuf[f1 * 2], _stretchedBuf[f2 * 2], _stretchedBuf[f3 * 2], frac);
            destination[dstIdx + 1] = EvalHermite(
                _stretchedBuf[f0 * 2 + 1], _stretchedBuf[f1 * 2 + 1], _stretchedBuf[f2 * 2 + 1], _stretchedBuf[f3 * 2 + 1], frac);

            produced++;
            _pitchReadOffset += pitchFactor;

            int consume = (int)_pitchReadOffset - 1;
            if (consume > 0)
            {
                consume = Math.Min(consume, _stretchedAvailableFrames);
                _stretchedStartFrame += consume;
                _stretchedAvailableFrames -= consume;
                _pitchReadOffset -= consume;
                if (_stretchedAvailableFrames == 0)
                {
                    _stretchedStartFrame = 0;
                    _pitchReadOffset = 0.0;
                }
            }
        }

        return produced * Channels;
    }

    bool ProduceOneWsolaHop(IAudioTrackStream source, float tempoFactor)
    {
        // Compact stretched FIFO if near capacity
        if (_stretchedStartFrame > 0 && _stretchedStartFrame + _stretchedAvailableFrames + HopFrames > StretchedCapacityFrames)
        {
            if (_stretchedAvailableFrames > 0)
            {
                Array.Copy(_stretchedBuf, _stretchedStartFrame * Channels, _stretchedBuf, 0, _stretchedAvailableFrames * Channels);
            }
            _stretchedStartFrame = 0;
        }

        // Slide old input frames that are safely behind both _analysisFramePos and _prevChosenPos
        int safeDrop = Math.Min((int)_analysisFramePos - SeekRadiusFrames - 4, _prevChosenPos - 4);
        if (safeDrop > 1024 && safeDrop < _inFrames)
        {
            int remaining = _inFrames - safeDrop;
            Array.Copy(_inBuf, safeDrop * Channels, _inBuf, 0, remaining * Channels);
            _inFrames = remaining;
            _analysisFramePos -= safeDrop;
            _prevChosenPos -= safeDrop;
        }
        else if (safeDrop >= _inFrames && _inFrames > 0)
        {
            _analysisFramePos -= _inFrames;
            _prevChosenPos = Math.Max(0, _prevChosenPos - _inFrames);
            _inFrames = 0;
        }

        int minRequiredFrames = Math.Max(
            (int)Math.Ceiling(_analysisFramePos) + WindowFrames + SeekRadiusFrames + 4,
            _prevChosenPos + HopFrames + HopFrames + 4);

        if (minRequiredFrames > InputCapacityFrames)
            minRequiredFrames = InputCapacityFrames;

        while (_inFrames < minRequiredFrames)
        {
            int spaceFrames = Math.Min(2048, InputCapacityFrames - _inFrames);
            if (spaceFrames <= 0)
                break;

            int readFloats = source.Read(_pullScratch, 0, spaceFrames * Channels);
            int readFrames = readFloats / Channels;
            if (readFrames <= 0)
                break;

            Array.Copy(_pullScratch, 0, _inBuf, _inFrames * Channels, readFrames * Channels);
            _inFrames += readFrames;
        }

        int centerTarget = Math.Max(0, (int)Math.Round(_analysisFramePos));
        if (_inFrames <= WindowFrames)
        {
            if (_inFrames <= 0)
                return false;

            // End-of-stream tail drain
            int tailFrames = _inFrames;
            int writeOffset = (_stretchedStartFrame + _stretchedAvailableFrames) * Channels;
            int copyTail = Math.Min(tailFrames, Math.Min(HopFrames, StretchedCapacityFrames - (_stretchedStartFrame + _stretchedAvailableFrames)));
            if (copyTail <= 0)
                return false;

            for (int f = 0; f < copyTail; f++)
            {
                float tailL = _hasOverlapTail ? _overlapTail[f * 2] : 0f;
                float tailR = _hasOverlapTail ? _overlapTail[f * 2 + 1] : 0f;
                float wIn = HannWindow[f];
                _stretchedBuf[writeOffset + f * 2] = tailL + _inBuf[f * 2] * wIn;
                _stretchedBuf[writeOffset + f * 2 + 1] = tailR + _inBuf[f * 2 + 1] * wIn;
            }
            _stretchedAvailableFrames += copyTail;
            _inFrames = 0;
            _hasOverlapTail = false;
            return true;
        }

        int chosenPos;
        if (!_hasOverlapTail)
        {
            chosenPos = Math.Clamp(centerTarget, 0, Math.Max(0, _inFrames - WindowFrames));
        }
        else
        {
            int naturalContinuation = _prevChosenPos + HopFrames;
            chosenPos = FindBestWsolaOffset(centerTarget, naturalContinuation);
        }

        int outBase = (_stretchedStartFrame + _stretchedAvailableFrames) * Channels;
        if (_stretchedStartFrame + _stretchedAvailableFrames + HopFrames > StretchedCapacityFrames)
            return false;

        if (!_hasOverlapTail)
        {
            // First hop: output leading half directly (unattenuated start) and store trailing half weighted by second half of Hann window
            for (int f = 0; f < HopFrames; f++)
            {
                int srcIdx = (chosenPos + f) * Channels;
                _stretchedBuf[outBase + f * 2] = _inBuf[srcIdx];
                _stretchedBuf[outBase + f * 2 + 1] = _inBuf[srcIdx + 1];
            }
        }
        else
        {
            // Overlap-add first half of new window with second half of previous window (Hann[f] + Hann[f + Hop] == 1.0)
            for (int f = 0; f < HopFrames; f++)
            {
                float w = HannWindow[f];
                int srcIdx = (chosenPos + f) * Channels;
                _stretchedBuf[outBase + f * 2] = _overlapTail[f * 2] + _inBuf[srcIdx] * w;
                _stretchedBuf[outBase + f * 2 + 1] = _overlapTail[f * 2 + 1] + _inBuf[srcIdx + 1] * w;
            }
        }

        for (int f = 0; f < HopFrames; f++)
        {
            float wTail = HannWindow[HopFrames + f];
            int srcTailIdx = (chosenPos + HopFrames + f) * Channels;
            _overlapTail[f * 2] = _inBuf[srcTailIdx] * wTail;
            _overlapTail[f * 2 + 1] = _inBuf[srcTailIdx + 1] * wTail;
        }

        _hasOverlapTail = true;
        _prevChosenPos = chosenPos;
        _stretchedAvailableFrames += HopFrames;
        _analysisFramePos += tempoFactor * HopFrames;
        return true;
    }

    int FindBestWsolaOffset(int targetPos, int naturalPos)
    {
        int maxValidStart = _inFrames - WindowFrames;
        if (maxValidStart <= 0)
            return 0;

        int clampedTarget = Math.Clamp(targetPos, 0, maxValidStart);
        if (naturalPos < 0 || naturalPos + HopFrames > _inFrames)
            return clampedTarget;

        // If target is already at the exact natural continuation (1.0x local phase), zero phase jump occurs!
        if (Math.Abs(clampedTarget - naturalPos) <= 1)
            return Math.Clamp(naturalPos, 0, maxValidStart);

        int minCand = Math.Max(0, clampedTarget - SeekRadiusFrames);
        int maxCand = Math.Min(maxValidStart, clampedTarget + SeekRadiusFrames);
        if (minCand >= maxCand)
            return clampedTarget;

        // Coarse strided normalized cross-correlation search across [-SeekRadius, +SeekRadius]
        int bestCand = clampedTarget;
        double bestScore = double.NegativeInfinity;

        double refEnergy = 1e-9;
        for (int f = 0; f < HopFrames; f += CorrelationStride)
        {
            int rIdx = (naturalPos + f) * 2;
            float rl = _inBuf[rIdx];
            float rr = _inBuf[rIdx + 1];
            refEnergy += (double)rl * rl + (double)rr * rr;
        }

        if (refEnergy <= 1e-7)
            return clampedTarget;

        for (int cand = minCand; cand <= maxCand; cand += CorrelationStride)
        {
            double dot = 0.0;
            double candEnergy = 1e-9;
            for (int f = 0; f < HopFrames; f += CorrelationStride)
            {
                int rIdx = (naturalPos + f) * 2;
                int cIdx = (cand + f) * 2;
                float rl = _inBuf[rIdx];
                float rr = _inBuf[rIdx + 1];
                float cl = _inBuf[cIdx];
                float cr = _inBuf[cIdx + 1];
                dot += (double)rl * cl + (double)rr * cr;
                candEnergy += (double)cl * cl + (double)cr * cr;
            }

            double score = dot / Math.Sqrt(refEnergy * candEnergy);
            if (score > bestScore)
            {
                bestScore = score;
                bestCand = cand;
            }
        }

        // Fine 1-frame local refinement around best coarse match
        int fineMin = Math.Max(minCand, bestCand - (CorrelationStride - 1));
        int fineMax = Math.Min(maxCand, bestCand + (CorrelationStride - 1));
        for (int cand = fineMin; cand <= fineMax; cand++)
        {
            if (cand == bestCand) continue;
            double dot = 0.0;
            double candEnergy = 1e-9;
            for (int f = 0; f < HopFrames; f += 2)
            {
                int rIdx = (naturalPos + f) * 2;
                int cIdx = (cand + f) * 2;
                float rl = _inBuf[rIdx];
                float rr = _inBuf[rIdx + 1];
                float cl = _inBuf[cIdx];
                float cr = _inBuf[cIdx + 1];
                dot += (double)rl * cl + (double)rr * cr;
                candEnergy += (double)cl * cl + (double)cr * cr;
            }

            double score = dot / Math.Sqrt(refEnergy * 2.0 * candEnergy);
            // Comparable scale: recompute bestCand at stride 2 on first fine pass via direct comparison
            if (score > bestScore)
            {
                bestScore = score;
                bestCand = cand;
            }
        }

        return bestCand;
    }

    static float EvalHermite(float ym1, float y0, float y1, float y2, float t)
    {
        float c0 = y0;
        float c1 = 0.5f * (y1 - ym1);
        float c2 = ym1 - 2.5f * y0 + 2.0f * y1 - 0.5f * y2;
        float c3 = 0.5f * (y2 - ym1) + 1.5f * (y0 - y1);
        return ((c3 * t + c2) * t + c1) * t + c0;
    }
}
