using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.UI.Elements.Studio;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Studio;

/// <summary>
/// Shared visualizer theme builder and per-surface Corrscope/spectrum frame dispatcher with reusable
/// sample buffer pools for zero steady-state heap allocations and strict CoreCanvas isolation.
/// </summary>
public sealed class StudioVisualizerDriver
{
    const bool IsLogEnabled = true;
    const int ScopeSampleWindow = 512;

    sealed class CorrscopeChannelPayload
    {
        public int index { get; set; }
        public string name { get; set; } = string.Empty;
        public string badge { get; set; } = string.Empty;
        public bool muted { get; set; }
        public bool soloed { get; set; }
        public float vu { get; set; }
        public float[] samples { get; set; } = [];
    }

    sealed class CorrscopeFramePayload
    {
        public string triggerMode { get; init; } = "rising-zero";
        public CorrscopeChannelPayload[] channels { get; set; } = [];
    }

    static readonly CorrscopeFramePayload EmptyCorrscopePayload = new() { channels = [] };

    readonly string _surfaceName;
    readonly List<float[]> _scopeChannelBuffers = [];
    readonly List<CorrscopeChannelPayload> _corrscopeDtoPool = [];
    readonly CorrscopeFramePayload _reusableCorrscopePayload = new();
    CorrscopeChannelPayload[] _corrscopeActiveArray = [];
    bool _hadPerChannelScope;

    /// <summary>Initializes a new driver instance dedicated to a single canvas surface.</summary>
    /// <param name="surfaceName">Diagnostic surface label such as <c>Player</c> or <c>ChipLab</c>.</param>
    public StudioVisualizerDriver(string surfaceName)
    {
        _surfaceName = surfaceName;
    }

    /// <summary>Builds the JS theme token payload consumed by <see cref="Elements.Core.CoreCanvas"/>.</summary>
    /// <returns>Anonymous theme object reflecting the active palette and peak-hold setting.</returns>
    public static object BuildJsTheme() => new
    {
        primary = AppColors.Primary.ToRgbaHex(false),
        secondary = AppColors.PrimaryLight.ToRgbaHex(false),
        accent = AppColors.Accent.ToRgbaHex(false),
        success = AppColors.Success.ToRgbaHex(false),
        error = AppColors.Error.ToRgbaHex(false),
        bg = AppColors.BackgroundDeep.ToRgbaHex(false),
        textPrimary = AppColors.TextPrimary.ToRgbaHex(false),
        textSecondary = AppColors.TextSecondary.ToRgbaHex(false),
        textMuted = AppColors.TextMuted.ToRgbaHex(false),
        border = AppColors.GlassBorderDefault.ToRgbaHex(false),
        telemetryCyan = AppColors.TelemetryCyan.ToRgbaHex(false),
        telemetryAmber = AppColors.TelemetryAmber.ToRgbaHex(false),
        telemetryEmerald = AppColors.TelemetryEmerald.ToRgbaHex(false),
        telemetryMagenta = AppColors.TelemetryMagenta.ToRgbaHex(false),
        telemetryDim = AppColors.TelemetryDim.ToRgbaHex(false),
        showPeaks = AppSettings.VisualizerPeakHold.Value
    };

    /// <summary>Returns whether <paramref name="mode"/> requires stereo left/right oscilloscope waveforms.</summary>
    /// <param name="mode">Visualizer mode identifier.</param>
    /// <returns><see langword="true"/> for stereo phase or L/R scope modes.</returns>
    public static bool ModeUsesStereoWave(string mode) =>
        string.Equals(mode, "PhaseScope", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, "StereoScope", StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns whether <paramref name="mode"/> requires raw mono phase-space samples.</summary>
    /// <param name="mode">Visualizer mode identifier.</param>
    /// <returns><see langword="true"/> for phase attractor or polar harmonic orbit modes.</returns>
    public static bool ModeUsesPhaseSamples(string mode) =>
        string.Equals(mode, StudioMathCanvas.ModePhaseAttractor, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, StudioMathCanvas.ModePolarWave, StringComparison.OrdinalIgnoreCase);

    /// <summary>Resets per-channel Corrscope transition tracking when switching modes or resetting the canvas.</summary>
    public void ResetChannelScopeState() => _hadPerChannelScope = false;

    /// <summary>Captures and submits a spectrum, phase, or polar frame for the requested mode and projection variant.</summary>
    /// <param name="renderFrameAsync">Canvas frame submission callback.</param>
    /// <param name="mode">Active visualizer mode identifier.</param>
    /// <param name="phaseVariant">Active phase projection variant.</param>
    /// <param name="sensitivity">Configured visualizer gain multiplier.</param>
    /// <param name="isPlaying">Whether audio playback is currently running.</param>
    /// <param name="ct">Cancellation token for the panel render loop.</param>
    /// <returns>Completed value task once the frame has been submitted.</returns>
    public ValueTask PushStandardFrameAsync(
        Func<VisualizerFrame, CancellationToken, ValueTask> renderFrameAsync,
        string mode,
        string phaseVariant,
        float sensitivity,
        bool isPlaying,
        CancellationToken ct)
    {
        _hadPerChannelScope = false;
        bool includePhase = ModeUsesPhaseSamples(mode);
        bool includeStereo = string.Equals(mode, StudioMathCanvas.ModePhaseAttractor, StringComparison.OrdinalIgnoreCase)
            && string.Equals(phaseVariant, StudioMathCanvas.VariantStereoXy, StringComparison.OrdinalIgnoreCase);
        bool includeStereoWave = ModeUsesStereoWave(mode);
        VisualizerFrame frame = AudioEngine.Spectrum.CaptureFrame(
            sensitivity,
            isPlaying,
            includeStereoPhase: includeStereo,
            includeStereoWave: includeStereoWave,
            includePhaseSamples: includePhase);
        return renderFrameAsync(frame, ct);
    }

    /// <summary>
    /// Pushes isolated per-channel Corrscope waveforms using pooled buffers with zero steady-state heap allocations,
    /// or clears prior lanes and falls back to the master spectrum frame when per-channel scopes are unavailable.
    /// </summary>
    /// <param name="renderChannelScopeAsync">Delegate submitting a multi-channel Corrscope payload.</param>
    /// <param name="renderFrameAsync">Delegate submitting a master spectrum/phase frame.</param>
    /// <param name="sensitivity">Configured visualizer gain multiplier.</param>
    /// <param name="ct">Cancellation token for the panel render loop.</param>
    /// <param name="cachedChannels">Optional already-polled channel snapshot to avoid redundant decoder queries.</param>
    /// <returns>Completed task once the frame or fallback frame is submitted.</returns>
    public async Task PushCorrscopeOrMasterFrameAsync(
        Func<object, CancellationToken, ValueTask> renderChannelScopeAsync,
        Func<VisualizerFrame, CancellationToken, ValueTask> renderFrameAsync,
        float sensitivity,
        CancellationToken ct,
        IReadOnlyList<ChipChannelInfo>? cachedChannels = null)
    {
        bool hadPerChannel = _hadPerChannelScope;
        if (AudioEngine.SupportsPerChannelScope)
        {
            IReadOnlyList<ChipChannelInfo> channels = cachedChannels is { Count: > 0 }
                ? cachedChannels
                : AudioEngine.GetChipChannels();
            if (channels.Count > 0)
            {
                while (_scopeChannelBuffers.Count < channels.Count)
                    _scopeChannelBuffers.Add(new float[ScopeSampleWindow]);
                while (_corrscopeDtoPool.Count < channels.Count)
                    _corrscopeDtoPool.Add(new CorrscopeChannelPayload());
                if (_corrscopeActiveArray.Length != channels.Count)
                    _corrscopeActiveArray = new CorrscopeChannelPayload[channels.Count];

                for (int i = 0; i < channels.Count; i++)
                {
                    ChipChannelInfo ch = channels[i];
                    float[] buf = _scopeChannelBuffers[i];
                    int copied = AudioEngine.CopyChannelScope(ch.Index, buf);
                    if (copied < buf.Length)
                        Array.Clear(buf, Math.Max(0, copied), buf.Length - Math.Max(0, copied));

                    CorrscopeChannelPayload dto = _corrscopeDtoPool[i];
                    dto.index = ch.Index;
                    dto.name = ch.Name;
                    dto.badge = ch.HardwareBadge;
                    dto.muted = ch.Muted;
                    dto.soloed = ch.Soloed;
                    dto.vu = MathF.Max(ch.VuLeft, ch.VuRight);
                    dto.samples = copied > 0 ? buf : [];
                    _corrscopeActiveArray[i] = dto;
                }

                _hadPerChannelScope = true;
                if (!hadPerChannel)
                    Log($"Corrscope per-channel scope engaged; surface={_surfaceName}; channelCount={channels.Count}; decoder={AudioEngine.ActiveDecoderName}", isRun: IsLogEnabled);

                _reusableCorrscopePayload.channels = _corrscopeActiveArray;
                await renderChannelScopeAsync(_reusableCorrscopePayload, ct);
                return;
            }
        }

        if (hadPerChannel)
        {
            _hadPerChannelScope = false;
            Log($"Corrscope per-channel scope disengaged; falling back to master spectrum; surface={_surfaceName}", isRun: IsLogEnabled);
            await renderChannelScopeAsync(EmptyCorrscopePayload, ct);
        }

        VisualizerFrame fallbackFrame = AudioEngine.Spectrum.CaptureFrame(
            sensitivity,
            AudioEngine.IsPlaying,
            includeStereoPhase: false,
            includeStereoWave: false,
            includePhaseSamples: true);
        await renderFrameAsync(fallbackFrame, ct);
    }
}
