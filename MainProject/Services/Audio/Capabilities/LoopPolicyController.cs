using System.Globalization;

namespace MyCoolPlayer.MainProject.Services.Audio.Capabilities;

/// <summary>
/// Lean, zero-allocation loop termination, fade-out ramp, and localized status badge helper
/// composed by Wave 1 and Wave 2 <see cref="ILoopPolicyStream"/> decoders.
/// </summary>
public sealed class LoopPolicyController
{
    const int MinFadeSeconds = 1;
    const int MaxFadeSeconds = 15;
    const int MinMaxDurationSeconds = 10;

    readonly int _sampleRate;
    TimeSpan? _embeddedFadeDuration;
    long _totalFramesRendered;
    int _fadeTotalFrames;
    int _fadeRemainingFrames;

    /// <summary>Creates a loop policy controller bound to the given output sample rate.</summary>
    /// <param name="sampleRate">Output PCM sample rate in hertz (defaults to 48000 Hz).</param>
    /// <param name="naturallyLoops">Initial flag indicating whether the loaded track naturally loops.</param>
    public LoopPolicyController(int sampleRate = AppConstants.MasterSampleRate, bool naturallyLoops = false)
    {
        _sampleRate = sampleRate > 0 ? sampleRate : AppConstants.MasterSampleRate;
        NaturallyLoops = naturallyLoops;
    }

    /// <summary>True when the loaded track is structurally looping; false tracks always finish naturally.</summary>
    public bool NaturallyLoops { get; private set; }

    /// <summary>Active loop policy configuration applied to this controller.</summary>
    public LoopPolicyConfig Config { get; private set; } = new(LoopPolicyMode.PlayOnce);

    /// <summary>Number of complete loop cycles elapsed since playback started.</summary>
    public int CompletedLoops { get; private set; }

    /// <summary>True while executing the software fade-out tail.</summary>
    public bool IsFadingOut { get; private set; }

    /// <summary>True once the configured loop policy has finished playback.</summary>
    public bool HasReachedPolicyEnd { get; private set; }

    /// <summary>Effective loop policy mode, strictly clamped to <see cref="LoopPolicyMode.PlayOnce"/> for non-looping tracks.</summary>
    public LoopPolicyMode ActiveLoopPolicy => NaturallyLoops ? Config.Mode : LoopPolicyMode.PlayOnce;

    /// <summary>True when the decoder should wrap at loop boundaries instead of stopping after one pass.</summary>
    public bool ShouldLoop => NaturallyLoops && Config.Mode is LoopPolicyMode.Infinite or LoopPolicyMode.SmartFadeOut;

    /// <summary>Localized human-readable status badge reflecting the current loop state.</summary>
    public string LoopStatusBadge => FormatStatusBadge(NaturallyLoops, Config, CompletedLoops, IsFadingOut);

    /// <summary>Updates structural loop capabilities when opening a track or switching subsongs.</summary>
    /// <param name="naturallyLoops">True if the track repeats natively.</param>
    /// <param name="embeddedFadeDuration">Optional format-declared fade-out duration.</param>
    public void ConfigureTrack(bool naturallyLoops, TimeSpan? embeddedFadeDuration = null)
    {
        NaturallyLoops = naturallyLoops;
        _embeddedFadeDuration = embeddedFadeDuration;
        if (!naturallyLoops)
        {
            IsFadingOut = false;
            CompletedLoops = 0;
            _fadeTotalFrames = 0;
            _fadeRemainingFrames = 0;
        }
    }

    /// <summary>Applies a new loop policy configuration and resets live fade and loop counters.</summary>
    /// <param name="config">Loop policy parameters to activate.</param>
    public void ApplyPolicy(LoopPolicyConfig config)
    {
        Config = config ?? new LoopPolicyConfig(LoopPolicyMode.PlayOnce);
        CompletedLoops = 0;
        IsFadingOut = false;
        HasReachedPolicyEnd = false;
        _totalFramesRendered = 0;
        _fadeTotalFrames = 0;
        _fadeRemainingFrames = 0;
    }

    /// <summary>Resets active fade and end-of-policy flags after a seek operation.</summary>
    /// <param name="targetPosition">New timeline position after seeking.</param>
    public void ResetOnSeek(TimeSpan targetPosition)
    {
        HasReachedPolicyEnd = false;
        IsFadingOut = false;
        _fadeRemainingFrames = 0;
        _totalFramesRendered = (long)(Math.Max(0.0, targetPosition.TotalSeconds) * _sampleRate);
    }

    /// <summary>Records one completed loop cycle and begins smart fade-out when <see cref="LoopPolicyConfig.TargetLoops"/> is reached.</summary>
    public void NotifyLoopCompleted()
    {
        if (!ShouldLoop || HasReachedPolicyEnd) return;
        CompletedLoops++;
        if (Config.Mode == LoopPolicyMode.SmartFadeOut && !IsFadingOut
            && CompletedLoops >= Math.Max(1, Config.TargetLoops))
        {
            BeginFadeOut();
        }
    }

    /// <summary>Advances rendered frame time and triggers smart fade-out when <see cref="LoopPolicyConfig.MaxDurationSeconds"/> is reached.</summary>
    /// <param name="frames">Number of stereo PCM frames just rendered.</param>
    public void AdvanceFrames(int frames)
    {
        if (frames <= 0) return;
        _totalFramesRendered += frames;

        if (NaturallyLoops && Config.Mode == LoopPolicyMode.SmartFadeOut && !IsFadingOut)
        {
            double elapsedSec = (double)_totalFramesRendered / _sampleRate;
            if (elapsedSec >= Math.Max(MinMaxDurationSeconds, Config.MaxDurationSeconds))
                BeginFadeOut();
        }
    }

    /// <summary>Starts the linear fade-out ramp using embedded fade metadata when preferred, or configured fade seconds.</summary>
    public void BeginFadeOut()
    {
        if (!NaturallyLoops || IsFadingOut) return;
        IsFadingOut = true;
        double fadeSec = Config.PreferEmbeddedFade && _embeddedFadeDuration is { TotalSeconds: >= 0.5 } embedded
            ? Math.Clamp(embedded.TotalSeconds, 0.5, MaxFadeSeconds)
            : Math.Clamp(Config.FadeOutSeconds, MinFadeSeconds, MaxFadeSeconds);
        _fadeTotalFrames = Math.Max(1, (int)Math.Round(fadeSec * _sampleRate));
        _fadeRemainingFrames = _fadeTotalFrames;
    }

    /// <summary>Applies the in-progress linear fade-out ramp in place to interleaved stereo PCM samples.</summary>
    /// <param name="interleavedStereo">Interleaved stereo float span covering at least <paramref name="frames"/> * 2 samples.</param>
    /// <param name="frames">Number of stereo frames to process.</param>
    /// <returns>True when the fade-out ramp has finished and the stream should terminate.</returns>
    public bool ApplyFade(Span<float> interleavedStereo, int frames)
    {
        if (!IsFadingOut || frames <= 0) return false;
        int total = Math.Max(1, _fadeTotalFrames);
        int limit = Math.Min(frames, interleavedStereo.Length / 2);

        for (int f = 0; f < limit; f++)
        {
            float gain = _fadeRemainingFrames > 0 ? (float)_fadeRemainingFrames / total : 0f;
            interleavedStereo[f * 2] *= gain;
            interleavedStereo[f * 2 + 1] *= gain;
            if (_fadeRemainingFrames > 0) _fadeRemainingFrames--;
        }

        if (_fadeRemainingFrames <= 0)
        {
            HasReachedPolicyEnd = true;
            return true;
        }
        return false;
    }

    /// <summary>Marks the stream as having reached end-of-policy termination.</summary>
    public void MarkEnded() => HasReachedPolicyEnd = true;

    /// <summary>Formats a localized human-readable loop status badge using <see cref="Strings"/>.</summary>
    /// <param name="naturallyLoops">True when the track loops natively.</param>
    /// <param name="config">Active loop policy configuration.</param>
    /// <param name="completedLoops">Number of completed loop iterations.</param>
    /// <param name="isFadingOut">True when currently fading out.</param>
    /// <param name="hasKnownLoopCount">True when loop cycle count is measurable; false to display duration cap in minutes.</param>
    /// <returns>Localized status badge string.</returns>
    public static string FormatStatusBadge(
        bool naturallyLoops,
        LoopPolicyConfig config,
        int completedLoops,
        bool isFadingOut,
        bool hasKnownLoopCount = true)
    {
        if (!naturallyLoops)
            return Strings.LoopNaturalEndBadge;

        return config.Mode switch
        {
            LoopPolicyMode.Infinite => "\u221E",
            LoopPolicyMode.SmartFadeOut => isFadingOut
                ? Strings.LoopFadingBadge
                : FormatSmartFadeCountBadge(config, completedLoops, hasKnownLoopCount),
            _ => Strings.LoopModePlayOnce
        };
    }

    static string FormatSmartFadeCountBadge(LoopPolicyConfig config, int completedLoops, bool hasKnownLoopCount)
    {
        string value = hasKnownLoopCount
            ? $"{Math.Min(Math.Max(0, completedLoops) + 1, Math.Max(1, config.TargetLoops))}/{Math.Max(1, config.TargetLoops)}"
            : $"{Math.Max(1, config.MaxDurationSeconds / 60)}m";
        return string.Format(CultureInfo.CurrentCulture, Strings.LoopCountBadgeFormat, value);
    }
}
