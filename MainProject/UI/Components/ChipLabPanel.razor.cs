using System.Globalization;
using Microsoft.AspNetCore.Components;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using MyCoolPlayer.MainProject.UI.Elements.Studio;
using MyCoolPlayer.MainProject.UI.Layout.Architecture;
using MyCoolPlayer.MainProject.UI.Studio;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Components;

/// <summary>
/// Self-contained Chip &amp; Math Wave Lab owning its isolated 44 ms (~22 Hz) visualizer and live telemetry
/// polling loop with silence dormancy and clean disposal when closed.
/// </summary>
public partial class ChipLabPanel : ThemeComponent, IAsyncDisposable
{
    const bool IsLogEnabled = true;
    const int MaxChoicePills = 5;

    readonly StudioVisualizerDriver _visualizerDriver = new("ChipLab");
    CancellationTokenSource? _loopCts;
    Task? _loopTask;
    LabViewMode viewMode = LabViewMode.Split;
    StudioMathCanvas? _fallbackCanvas;
    bool _canvasAtRest;
    bool _disposed;
    string _optionsCacheKey = string.Empty;

    IReadOnlyList<HardwareOptionSpec> _liveHardwareOptions = [];
    IReadOnlyList<HardwarePresetSpec> _liveHardwarePresets = [];
    IReadOnlyList<ChipChannelInfo> _liveChipChannels = [];
    int _liveActiveVoiceCount;
    MathWaveTelemetrySnapshot? _liveMathTelemetry;
    object _visualizerThemeConfig = new();

    /// <summary>Reference to the built-in <see cref="StudioMathCanvas"/>.</summary>
    public StudioMathCanvas? MathCanvas => _fallbackCanvas;

    string TrackTitle => AudioEngine.CurrentTrack?.DisplayTitle ?? string.Empty;
    string FormatKey => StudioAudioController.ResolveCurrentFormatKey();
    string CanvasMode => StudioAudioController.SelectedChipLabCanvasMode;
    string CanvasPhaseVariant => StudioAudioController.SelectedChipLabPhaseVariant;
    bool IsStereo => StudioAudioController.IsCurrentAudioStereo();

    /// <summary>Three-way workspace layout mode for the Chip &amp; Math Wave Lab.</summary>
    enum LabViewMode { Visual = 0, Table = 1, Split = 2 }

    protected override void OnInitialized()
    {
        _visualizerThemeConfig = StudioVisualizerDriver.BuildJsTheme();
        RefreshChipLabState(forceOptions: true);

        AudioEngine.StateChanged += HandleDiscreteStateChanged;
        AudioEngine.TrackStarted += HandleTrackStarted;
        MainEvents.TrackerChannelsChanged += HandleChannelsChanged;
        MainEvents.OnDataChanged += HandleAppEvent;
        LocManager.LanguageChanged += HandleLanguageChanged;
    }

    protected override Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && !_disposed)
        {
            _loopCts = new CancellationTokenSource();
            _loopTask = RunRealtimeLoopAsync(_loopCts.Token);
        }
        return Task.CompletedTask;
    }

    async Task RunRealtimeLoopAsync(CancellationToken ct)
    {
        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(44));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (_disposed) break;
                if (!(WindowHostBridge.IsStageVisible?.Invoke() ?? true))
                    continue;

                bool isPlaying = AudioEngine.IsPlaying;
                if (isPlaying)
                {
                    _canvasAtRest = false;
                    RefreshChipLabState();
                    await InvokeAsync(StateHasChanged);
                }

                if (!_canvasAtRest && _fallbackCanvas is { IsReady: true } labCanvas)
                {
                    if (string.Equals(CanvasMode, StudioMathCanvas.ModeCorrscope, StringComparison.OrdinalIgnoreCase))
                    {
                        await _visualizerDriver.PushCorrscopeOrMasterFrameAsync(
                            labCanvas.RenderChannelScopeAsync,
                            labCanvas.RenderFrameAsync,
                            StudioAudioController.VisualizerSensitivity,
                            ct,
                            _liveChipChannels);
                    }
                    else
                    {
                        await _visualizerDriver.PushStandardFrameAsync(
                            labCanvas.RenderFrameAsync,
                            CanvasMode,
                            CanvasPhaseVariant,
                            StudioAudioController.VisualizerSensitivity,
                            isPlaying,
                            ct);
                    }

                    if (!isPlaying && AudioEngine.Spectrum.IsSilentRest)
                        _canvasAtRest = true;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when ChipLabPanel closes or stage shuts down.
        }
        catch (Exception ex)
        {
            Log($"ChipLabPanel realtime loop stopped: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    void RefreshChipLabState(bool forceOptions = false)
    {
        DataModels.TrackItem? cur = AudioEngine.CurrentTrack;
        string optionsKey = $"{cur?.FilePath ?? string.Empty}|{AudioEngine.CurrentSubsong}|{AudioEngine.ActiveDecoderName}|{AudioEngine.IsLoading}|{LocManager.Current}";
        if (forceOptions || !string.Equals(_optionsCacheKey, optionsKey, StringComparison.Ordinal))
        {
            _optionsCacheKey = optionsKey;
            _liveHardwareOptions = AudioEngine.GetHardwareOptions();
            _liveHardwarePresets = AudioEngine.GetHardwarePresets();
            Log($"ChipLabPanel hardware options refreshed; file='{cur?.FileName}'; decoder={AudioEngine.ActiveDecoderName}; force={forceOptions}; optionCount={_liveHardwareOptions.Count}; presetCount={_liveHardwarePresets.Count}", isRun: IsLogEnabled);
            if (_liveHardwareOptions.Count > 0)
            {
                string[] optionEntries = _liveHardwareOptions
                    .Select(static opt => $"hardwareOption={opt.Id}; currentValue={opt.CurrentValue}; group={opt.Group}\n")
                    .ToArray();
                Log(optionEntries, isRun: IsLogEnabled);
            }
        }

        _liveChipChannels = AudioEngine.GetChipChannels();
        _liveActiveVoiceCount = AudioEngine.ActiveChipVoiceCount;
        _liveMathTelemetry = AudioEngine.GetMathWaveTelemetry();
    }

    void HandleDiscreteStateChanged() => SafeRefresh(() =>
    {
        _canvasAtRest = false;
        RefreshChipLabState(forceOptions: true);
    });

    void HandleTrackStarted(DataModels.TrackItem _) => SafeRefresh(() =>
    {
        _canvasAtRest = false;
        RefreshChipLabState(forceOptions: true);
    });

    void HandleChannelsChanged() => SafeRefresh(() =>
    {
        _liveChipChannels = AudioEngine.GetChipChannels();
    });

    void HandleLanguageChanged() => SafeRefresh(() =>
    {
        RefreshChipLabState(forceOptions: true);
    });

    void HandleAppEvent(string name, object? _)
    {
        if (name is not ("OnThemeChanged" or "OnVisualizerConfigChanged"))
            return;

        SafeRefresh(() =>
        {
            _canvasAtRest = false;
            _visualizerThemeConfig = StudioVisualizerDriver.BuildJsTheme();
            if (_fallbackCanvas is { IsReady: true } labCanvas)
                _ = labCanvas.SetConfigAsync(CanvasMode, _visualizerThemeConfig, default, CanvasPhaseVariant);
        });
    }

    void SafeRefresh(Action update)
    {
        if (_disposed) return;
        _ = InvokeAsync(() =>
        {
            if (_disposed) return;
            try
            {
                update();
                StateHasChanged();
            }
            catch (Exception ex)
            {
                Log($"ChipLabPanel UI refresh failed: {ex.Message}", isRun: IsLogEnabled);
            }
        });
    }

    Task HandleRangeOptionChangedAsync(string optionId, ChangeEventArgs args)
    {
        if (args.Value?.ToString() is { } value)
            StudioAudioController.HandleHardwareOptionChanged((optionId, value));
        return Task.CompletedTask;
    }

    /// <summary>Stops the 44 ms telemetry/canvas loop and unsubscribes from events on close or unmount.</summary>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        AudioEngine.StateChanged -= HandleDiscreteStateChanged;
        AudioEngine.TrackStarted -= HandleTrackStarted;
        MainEvents.TrackerChannelsChanged -= HandleChannelsChanged;
        MainEvents.OnDataChanged -= HandleAppEvent;
        LocManager.LanguageChanged -= HandleLanguageChanged;

        _loopCts?.Cancel();
        if (_loopTask is not null)
        {
            try { await _loopTask; }
            catch (Exception ex) { Log($"ChipLabPanel loop join skipped: {ex.Message}", isRun: IsLogEnabled); }
        }
        _loopCts?.Dispose();
        _loopCts = null;
    }

    static bool IsPresetActive(HardwarePresetSpec preset, IReadOnlyList<HardwareOptionSpec>? options)
    {
        if (options is null || options.Count == 0 || preset.Values is null || preset.Values.Count == 0)
            return false;

        foreach (KeyValuePair<string, string> pair in preset.Values)
        {
            bool matched = false;
            for (int i = 0; i < options.Count; i++)
            {
                if (!string.Equals(options[i].Id, pair.Key, StringComparison.OrdinalIgnoreCase))
                    continue;
                matched = string.Equals(options[i].CurrentValue, pair.Value, StringComparison.OrdinalIgnoreCase);
                break;
            }
            if (!matched)
                return false;
        }
        return true;
    }

    static List<(string GroupName, List<HardwareOptionSpec> Specs)> GroupHardwareOptions(IReadOnlyList<HardwareOptionSpec> options, string defaultGroup)
    {
        List<(string GroupName, List<HardwareOptionSpec> Specs)> ordered = [];
        Dictionary<string, List<HardwareOptionSpec>> lookup = new(StringComparer.OrdinalIgnoreCase);
        foreach (HardwareOptionSpec spec in options)
        {
            string key = string.IsNullOrWhiteSpace(spec.Group) ? defaultGroup : spec.Group.Trim();
            if (!lookup.TryGetValue(key, out List<HardwareOptionSpec>? bucket))
            {
                bucket = [];
                lookup[key] = bucket;
                ordered.Add((key, bucket));
            }
            bucket.Add(spec);
        }
        return ordered;
    }

    static string BuildOptionTooltip(HardwareOptionSpec spec)
    {
        string hint = spec.RequiresRestart ? Strings.ChipLabRestartHint : Strings.ChipLabApplyHint;
        return string.IsNullOrWhiteSpace(spec.Description) ? hint : $"{spec.Description} ({hint})";
    }

    static bool IsTruthy(string? value)
        => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
           || string.Equals(value, "1", StringComparison.Ordinal)
           || string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);

    static string FormatRangeReadout(string value, string unit)
        => string.IsNullOrWhiteSpace(unit) ? value : $"{value} {unit}";

    static string FormatPercent(float normalized)
    {
        float clamped = float.IsFinite(normalized) ? Math.Clamp(normalized, 0f, 1f) : 0f;
        return $"{(clamped * 100f).ToString("0.#", CultureInfo.InvariantCulture)}%";
    }
}
