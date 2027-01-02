using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Video;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using MyCoolPlayer.MainProject.UI.Elements.Studio;
using MyCoolPlayer.MainProject.UI.Layout.Architecture;
using MyCoolPlayer.MainProject.UI.Studio;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Components;

/// <summary>
/// Self-contained unified Player &amp; Video studio deck owning its isolated 22 ms visualizer/video-clock loop
/// (feeding multiple freely positioned <see cref="CoreCanvas"/> slots plus WebGL2 <see cref="CoreVideoSurface"/> when playing video),
/// customizable stage single/double-click actions, and the middle-click lossless <see cref="float"/> volume-step popup.
/// </summary>
public partial class PlayerPanel : ThemeComponent, IAsyncDisposable
{
    const bool IsLogEnabled = true;

    sealed record VideoQualityPresetSpec(
        string Id,
        Func<string> Label,
        float Sharpness,
        float Deband,
        float HdrTone,
        float Denoise);

    static readonly VideoQualityPresetSpec[] VideoPresets =
    [
        new("Natural", static () => Strings.VideoPresetNatural, 0f, 0f, 0f, 0f),
        new("CinemaHdr", static () => Strings.VideoPresetCinemaHdr, 0.35f, 0.30f, 0.35f, 0f),
        new("CrispSharp", static () => Strings.VideoPresetCrispSharp, 0.65f, 0.15f, 0.15f, 0.10f),
        new("RetroRestore", static () => Strings.VideoPresetRetroRestore, 0.45f, 0.55f, 0.25f, 0.45f),
        new("Vivid", static () => Strings.VideoPresetVivid, 0.40f, 0.20f, 0.65f, 0f)
    ];

    /// <summary>Indexer helper binding dynamic <c>@ref</c> instances across multiple <see cref="CoreCanvas"/> visualizer slots.</summary>
    sealed class CanvasRefDictionary(Dictionary<string, CoreCanvas> backing)
    {
        public CoreCanvas? this[string key]
        {
            get => backing.TryGetValue(key, out var c) ? c : null;
            set
            {
                if (string.IsNullOrEmpty(key)) return;
                if (value is null) backing.Remove(key);
                else backing[key] = value;
            }
        }
    }

    readonly StudioVisualizerDriver _visualizerDriver = new("Player");
    readonly Dictionary<string, CoreCanvas> _vizCanvases = new(StringComparer.OrdinalIgnoreCase);
    readonly CanvasRefDictionary _vizCanvasSetter;

    CancellationTokenSource? _loopCts;
    CancellationTokenSource? _stageClickCts;
    Task? _loopTask;
    CoreButton? _vizDropdownButton;
    CoreVideoSurface? _videoSurface;
    CoreInput? _volStepInputRef;

    VideoStreamProbeInfo? _activeVideoProbe;
    string _videoUrl = string.Empty;
    string _subtitleUrl = string.Empty;
    string _selectedSubtitleId = string.Empty;
    string? _lastLoadedVideoPath;
    double _streamBaseOffsetSec;
    bool _qualityDrawerOpen;

    bool _volStepPopupOpen;
    bool _pendingVolStepFocus;
    PopupPoint? _volStepPopupPoint;
    string _volStepDraft = string.Empty;

    bool _vizMenuOpen;
    bool _canvasAtRest;
    bool _disposed;

    public PlayerPanel()
    {
        _vizCanvasSetter = new CanvasRefDictionary(_vizCanvases);
    }

    TimeSpan DisplayPosition { get; set; }
    AudioEngine.LoopPolicyStateSnapshot? LoopState { get; set; }
    object VisualizerThemeConfig { get; set; } = new();

    /// <summary>Primary visualizer canvas on the Player deck.</summary>
    public CoreCanvas? VisualizerCanvas => _vizCanvases.Values.FirstOrDefault();

    /// <summary>Dock widget renderer supplied by the stage host.</summary>
    [Parameter] public RenderFragment<string>? DockWidgetTemplate { get; set; }

    /// <summary>Whether the Player deck is currently rendered in compact single-bar Shade Mode.</summary>
    [Parameter] public bool IsShadeMode { get; set; }

    static float VideoSharpness => Math.Clamp(AppSettings.VideoSharpness.Value, 0f, 1f);
    static float VideoDeband => Math.Clamp(AppSettings.VideoDeband.Value, 0f, 1f);
    static float VideoHdrToneBoost => Math.Clamp(AppSettings.VideoHdrToneBoost.Value, 0f, 1f);
    static float VideoDenoise => Math.Clamp(AppSettings.VideoDenoise.Value, 0f, 1f);
    static string ActiveVideoPresetId => AppSettings.VideoPreset.Value ?? "CinemaHdr";
    static string VideoAspectMode => string.IsNullOrWhiteSpace(AppSettings.VideoAspectMode.Value) ? "Fit" : AppSettings.VideoAspectMode.Value;

    int SeekSliderValue
    {
        get
        {
            TimeSpan dur = AudioEngine.Duration;
            if (dur <= TimeSpan.Zero) return 0;
            return (int)Math.Clamp(DisplayPosition.TotalSeconds / dur.TotalSeconds * 1000.0, 0, 1000);
        }
    }

    string RightDurationText => StudioAudioController.FormatRightDurationText(DisplayPosition);
    string SelectedVisualizerMode => StudioAudioController.SelectedVisualizerMode;
    string AbLoopLabel => StudioAudioController.GetAbLoopButtonLabel();
    string UpNextTooltip => StudioAudioController.BuildUpNextTooltip();
    bool IsCultureOpen => StudioStageController.IsWindowOpen(LayoutService.PanelCulture);
    bool HasEmbeddedLyrics => StudioAudioController.GetOrBuildCultureModel() is { HasLyrics: true };
    (string Path, string Name, double PosSec)? ResumableTrack => StudioStageController.GetResumableLastTrackInfo();
    string StageDockPlaceholder => Strings.StageDockPlaceholder;

    string ActiveVisualizerLabel
    {
        get
        {
            var modes = StudioAudioController.VisualizerModes;
            for (int i = 0; i < modes.Length; i++)
            {
                if (string.Equals(modes[i].Id, SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase))
                    return modes[i].Label();
            }
            return SelectedVisualizerMode;
        }
    }

    protected override void OnInitialized()
    {
        VisualizerThemeConfig = StudioVisualizerDriver.BuildJsTheme();
        DisplayPosition = AudioEngine.Position;
        LoopState = AudioEngine.GetLoopPolicyState();
        RefreshFromActiveVideoProbe(resetStreamOffset: true);
        StudioAudioController.RefreshPlayerPassportState(forceRebuild: false);

        LocalVideoStreamServer.ActiveVideoChanged += HandleActiveVideoChanged;
        AudioEngine.StateChanged += HandleDiscreteStateChanged;
        AudioEngine.TrackStarted += HandleTrackStarted;
        LayoutService.LayoutChanged += HandleDiscreteStateChanged;
        WindowHostBridge.OpenWindowsChanged += HandleDiscreteStateChanged;
        LocManager.LanguageChanged += HandleLanguageChanged;
        MainEvents.TrackMetadataUpdated += HandleTrackPathUpdated;
        MainEvents.TrackMediaEnriched += HandleTrackPathUpdated;
        MainEvents.OnDataChanged += HandleAppEvent;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && !_disposed)
        {
            _loopCts = new CancellationTokenSource();
            _loopTask = RunRealtimeLoopAsync(_loopCts.Token);
        }

        if (_pendingVolStepFocus && _volStepPopupOpen && _volStepInputRef is not null)
        {
            _pendingVolStepFocus = false;
            try { await _volStepInputRef.FocusAsync(); }
            catch (Exception ex) { Log($"Volume step input focus skipped: {ex.Message}", isRun: IsLogEnabled); }
        }
    }

    async Task RunRealtimeLoopAsync(CancellationToken ct)
    {
        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(22));
        int tick = 0;

        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (_disposed) break;
                if (!(WindowHostBridge.IsStageVisible?.Invoke() ?? true))
                    continue;

                tick++;
                bool isPlaying = AudioEngine.IsPlaying;
                if (isPlaying)
                    _canvasAtRest = false;

                // Synchronize embedded video surface clock every ~66 ms while playing
                if (isPlaying && tick % 3 == 0 && !IsShadeMode && _activeVideoProbe is { HasRealVideoStream: true } probe && _videoSurface is not null)
                {
                    await _videoSurface.SyncClockAsync(
                        AudioEngine.Position.TotalSeconds,
                        isPlaying: true,
                        AudioEngine.PlaybackSpeed,
                        !probe.UsesDirectRangeStream,
                        _streamBaseOffsetSec);
                }

                bool shouldDraw = AppSettings.VisualizerFps.Value > 30 || (tick % 2 == 0);
                if (shouldDraw && !_canvasAtRest && !IsShadeMode && AppSettings.VisualizerOverlayVisible.Value)
                {
                    var slots = LayoutService.GetVisualizerSlots();
                    bool drewAny = false;
                    for (int i = 0; i < slots.Count; i++)
                    {
                        var slot = slots[i];
                        if (!slot.Visible && !LayoutService.CustomizeMode)
                            continue;
                        if (!_vizCanvases.TryGetValue(slot.Id, out var canvas) || !canvas.IsReady)
                            continue;

                        drewAny = true;
                        if (string.Equals(slot.Mode, StudioMathCanvas.ModeCorrscope, StringComparison.OrdinalIgnoreCase))
                        {
                            await _visualizerDriver.PushCorrscopeOrMasterFrameAsync(
                                canvas.RenderChannelScopeAsync,
                                canvas.RenderFrameAsync,
                                StudioAudioController.VisualizerSensitivity,
                                ct);
                        }
                        else
                        {
                            await _visualizerDriver.PushStandardFrameAsync(
                                canvas.RenderFrameAsync,
                                slot.Mode,
                                slot.PhaseVariant,
                                StudioAudioController.VisualizerSensitivity,
                                isPlaying,
                                ct);
                        }
                    }

                    if ((!drewAny || !isPlaying) && AudioEngine.Spectrum.IsSilentRest)
                        _canvasAtRest = true;
                }

                if (tick % 8 == 0 && (isPlaying || AudioEngine.SleepTimerRemaining is not null))
                {
                    DisplayPosition = AudioEngine.Position;
                    LoopState = AudioEngine.GetLoopPolicyState();
                    StudioAudioController.SyncTaskbarIndicator();
                    await InvokeAsync(StateHasChanged);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log($"PlayerPanel realtime loop stopped: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    #region Embedded Video Stage & Quality Controls
    void HandleActiveVideoChanged() => SafeRefresh(() =>
    {
        RefreshFromActiveVideoProbe(resetStreamOffset: true);
        DisplayPosition = AudioEngine.Position;
    });

    void RefreshFromActiveVideoProbe(bool resetStreamOffset)
    {
        var nextProbe = LocalVideoStreamServer.ActiveProbe;
        string? nextPath = nextProbe?.HasRealVideoStream == true ? nextProbe.FilePath : null;
        bool fileChanged = !string.Equals(_lastLoadedVideoPath, nextPath, StringComparison.OrdinalIgnoreCase);

        _activeVideoProbe = nextProbe is { HasRealVideoStream: true } ? nextProbe : null;
        _lastLoadedVideoPath = nextPath;

        if (_activeVideoProbe is null)
        {
            _videoUrl = string.Empty;
            _subtitleUrl = string.Empty;
            _selectedSubtitleId = string.Empty;
            _streamBaseOffsetSec = 0;
            _qualityDrawerOpen = false;
            return;
        }

        if (fileChanged || resetStreamOffset)
        {
            _selectedSubtitleId = string.Empty;
            _subtitleUrl = string.Empty;
            _streamBaseOffsetSec = _activeVideoProbe.UsesDirectRangeStream ? 0 : Math.Max(0, AudioEngine.Position.TotalSeconds);
            _videoUrl = LocalVideoStreamServer.BuildVideoUrl(_streamBaseOffsetSec);
        }
        else if (string.IsNullOrEmpty(_videoUrl))
        {
            _videoUrl = LocalVideoStreamServer.BuildVideoUrl(_streamBaseOffsetSec);
        }
    }

    void HandleLiveReseekNeeded(double targetSeconds)
    {
        if (_disposed || _activeVideoProbe is null || _activeVideoProbe.UsesDirectRangeStream)
            return;
        double clamped = Math.Max(0, targetSeconds);
        _streamBaseOffsetSec = clamped;
        _videoUrl = LocalVideoStreamServer.BuildVideoUrl(clamped);
        DisplayPosition = TimeSpan.FromSeconds(clamped);
        StateHasChanged();
    }

    void HandleSubtitleChanged(string? subtitleId)
    {
        _selectedSubtitleId = subtitleId ?? string.Empty;
        _subtitleUrl = string.IsNullOrWhiteSpace(_selectedSubtitleId)
            ? string.Empty
            : LocalVideoStreamServer.BuildSubtitleVttUrl(_selectedSubtitleId);
    }

    void ApplyVideoPreset(VideoQualityPresetSpec preset)
    {
        AppSettings.VideoPreset.Value = preset.Id;
        AppSettings.VideoSharpness.Value = preset.Sharpness;
        AppSettings.VideoDeband.Value = preset.Deband;
        AppSettings.VideoHdrToneBoost.Value = preset.HdrTone;
        AppSettings.VideoDenoise.Value = preset.Denoise;
        ApplicationServices.ScheduleSaveSettings();
    }

    static void HandleVideoSliderInput(ChangeEventArgs args, Action<float> setter)
    {
        if (!double.TryParse(args.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
            return;
        setter((float)Math.Clamp(pct / 100.0, 0.0, 1.0));
        AppSettings.VideoPreset.Value = "Custom";
        ApplicationServices.ScheduleSaveSettings();
    }

    static int ToPercent(float value) => Math.Clamp((int)Math.Round(value * 100f), 0, 100);
    static string ToPercentString(float value) => ToPercent(value).ToString(CultureInfo.InvariantCulture);

    async Task HandleToggleStageFullscreenAsync()
    {
        if (_videoSurface is not null)
        {
            await _videoSurface.ToggleFullscreenAsync();
            return;
        }
        StudioStageController.TogglePanelMaximize(LayoutService.PanelPlayer);
    }
    #endregion

    #region Configurable Stage Single-Click / Double-Click & Multi-Visualizer Helpers
    async Task HandleStageSingleClickAsync()
    {
        if (_disposed || LayoutService.CustomizeMode)
            return;

        string dblMode = (AppSettings.StageDoubleClickAction.Value ?? "Fullscreen").Trim();
        if (string.Equals(dblMode, "None", StringComparison.OrdinalIgnoreCase))
        {
            await ExecuteConfiguredSingleClickAsync();
            return;
        }

        CancelPendingStageClick();
        var cts = new CancellationTokenSource();
        _stageClickCts = cts;
        try
        {
            await Task.Delay(185, cts.Token);
            if (!_disposed && !cts.IsCancellationRequested)
                await ExecuteConfiguredSingleClickAsync();
        }
        catch (TaskCanceledException) { }
        finally
        {
            if (ReferenceEquals(_stageClickCts, cts))
                _stageClickCts = null;
            cts.Dispose();
        }
    }

    async Task HandleStageDoubleClickAsync()
    {
        CancelPendingStageClick();
        if (_disposed || LayoutService.CustomizeMode)
            return;
        await ExecuteConfiguredDoubleClickAsync();
    }

    void CancelPendingStageClick()
    {
        try { _stageClickCts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    async Task ExecuteConfiguredSingleClickAsync()
    {
        string action = (AppSettings.StageSingleClickAction.Value ?? "PlayPause").Trim();
        switch (action.ToLowerInvariant())
        {
            case "none":
                break;
            case "togglevisualizer":
                StudioAudioController.ToggleVisualizerOverlay();
                break;
            case "cyclevisualizer":
                await StudioAudioController.CycleNextVisualizerModeAsync();
                break;
            default: // "playpause"
                StudioAudioController.TogglePlayPause();
                break;
        }
    }

    async Task ExecuteConfiguredDoubleClickAsync()
    {
        string action = (AppSettings.StageDoubleClickAction.Value ?? "Fullscreen").Trim();
        switch (action.ToLowerInvariant())
        {
            case "none":
                break;
            case "cyclevisualizer":
                await StudioAudioController.CycleNextVisualizerModeAsync();
                break;
            case "togglevisualizer":
                StudioAudioController.ToggleVisualizerOverlay();
                break;
            case "maximizestage":
                StudioStageController.TogglePanelMaximize(LayoutService.PanelPlayer);
                break;
            default: // "fullscreen"
                await HandleToggleStageFullscreenAsync();
                break;
        }
    }

    Task SelectPrimaryVisualizerModeAsync(string modeId)
    {
        LayoutService.SetVisualizerSlotMode(null, modeId);
        return StudioAudioController.SelectVisualizerModeAsync(modeId);
    }

    void RemoveVisualizerSlotUi(string slotId)
    {
        _vizCanvases.Remove(slotId);
        LayoutService.RemoveVisualizerSlot(slotId);
    }
    #endregion

    #region Middle-Click Lossless Float Volume-Step Popup
    void HandleVolumeAreaAuxClick(MouseEventArgs e)
    {
        if (e.Button != 1)
            return;

        _volStepDraft = AudioEngine.VolumeWheelStep.ToString("G9", CultureInfo.InvariantCulture);
        _volStepPopupPoint = new PopupPoint(e.ClientX, e.ClientY);
        _volStepPopupOpen = true;
        _pendingVolStepFocus = true;
    }

    void CloseVolumeStepPopup() => _volStepPopupOpen = false;

    void HandleVolumeStepKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape")
        {
            _volStepPopupOpen = false;
            return;
        }
        if (e.Key is "Enter" or "NumpadEnter")
        {
            string normalized = (_volStepDraft ?? string.Empty).Trim().Replace(',', '.');
            if (float.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedStep)
                && float.IsFinite(parsedStep)
                && parsedStep > 0f)
            {
                AudioEngine.VolumeWheelStep = parsedStep;
                ApplicationServices.ScheduleSaveSettings();
                string formatted = AudioEngine.VolumeWheelStep.ToString("G9", CultureInfo.InvariantCulture);
                StudioStageController.ShowToast(string.Format(Strings.ToastVolumeStepSetFormat, formatted));
                _volStepPopupOpen = false;
            }
        }
    }

    static string FormatVolumeReadout()
    {
        float pct = AudioEngine.Volume * 100f;
        if (MathF.Abs(pct - MathF.Round(pct)) < 0.005f)
            return $"{(int)MathF.Round(pct)}%";
        return $"{pct:0.##}%";
    }
    #endregion

    void HandleDiscreteStateChanged() => SafeRefresh(() =>
    {
        _canvasAtRest = false;
        DisplayPosition = AudioEngine.Position;
        LoopState = AudioEngine.GetLoopPolicyState();
        StudioAudioController.RefreshPlayerPassportState(forceRebuild: false);
        StudioAudioController.SyncTaskbarIndicator();
    });

    void HandleTrackStarted(DataModels.TrackItem _) => SafeRefresh(() =>
    {
        _canvasAtRest = false;
        RefreshFromActiveVideoProbe(resetStreamOffset: true);
        DisplayPosition = AudioEngine.Position;
        LoopState = AudioEngine.GetLoopPolicyState();
        StudioAudioController.RefreshPlayerPassportState(forceRebuild: true);
    });

    void HandleTrackPathUpdated(string _) => SafeRefresh(() =>
    {
        StudioAudioController.RefreshPlayerPassportState(forceRebuild: true);
    });

    void HandleLanguageChanged() => SafeRefresh(() =>
    {
        StudioAudioController.RefreshPlayerPassportState(forceRebuild: true);
    });

    void HandleAppEvent(string name, object? _)
    {
        if (name is "OnThemeChanged" or "OnVisualizerConfigChanged")
        {
            SafeRefresh(() =>
            {
                _canvasAtRest = false;
                VisualizerThemeConfig = StudioVisualizerDriver.BuildJsTheme();
            });
        }
        else if (name == "RequestVideoFullscreen")
        {
            _ = InvokeAsync(HandleToggleStageFullscreenAsync);
        }
        else if (name == "ToggleVideoQualityDrawer")
        {
            SafeRefresh(() => _qualityDrawerOpen = !_qualityDrawerOpen);
        }
        else if (name == "OnAppStateSynced")
        {
            SafeRefresh(() =>
            {
                DisplayPosition = AudioEngine.Position;
                LoopState = AudioEngine.GetLoopPolicyState();
                StudioAudioController.RefreshPlayerPassportState(forceRebuild: false);
            });
        }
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
                Log($"PlayerPanel UI refresh failed: {ex.Message}", isRun: IsLogEnabled);
            }
        });
    }

    void ToggleVisualizerDropdown() => _vizMenuOpen = !_vizMenuOpen;
    void CloseVisualizerDropdown() => _vizMenuOpen = false;

    async Task SelectVisualizerFromDropdownAsync(string id)
    {
        _vizMenuOpen = false;
        await SelectPrimaryVisualizerModeAsync(id);
    }

    void HandleSeekInput(ChangeEventArgs e)
    {
        StudioAudioController.OnSeekInput(e);
        DisplayPosition = AudioEngine.Position;
    }

    static string BuildCoverBackdropStyle(int zIndex)
    {
        float opacity = Math.Clamp(AppSettings.CoverArtBackdropOpacity.Value, 0.04f, 1.0f);
        float blur = Math.Clamp(AppSettings.CoverArtBackdropBlurPx.Value, 0f, 32f);
        float scale = Math.Clamp(AppSettings.CoverArtBackdropScale.Value, 0.4f, 2.5f);
        float offX = Math.Clamp(AppSettings.CoverArtBackdropOffsetX.Value, -50f, 50f);
        float offY = Math.Clamp(AppSettings.CoverArtBackdropOffsetY.Value, -50f, 50f);
        string posSetting = (AppSettings.CoverArtBackdropPosition.Value ?? "center").Trim().ToLowerInvariant();
        string fit = posSetting == "contain" ? "contain" : "cover";
        string objPos = posSetting switch
        {
            "left" => "left center",
            "right" => "right center",
            "top" => "center top",
            "bottom" => "center bottom",
            _ => "center center"
        };
        return FormattableString.Invariant(
            $"z-index:{zIndex};opacity:{opacity:0.###};object-fit:{fit};object-position:{objPos};filter:blur({blur:0.#}px);transform:translate({offX:0.#}%,{offY:0.#}%) scale({scale:0.###});");
    }

    /// <summary>Stops the realtime visualizer/clock loop and detaches event subscriptions on panel close or unmount.</summary>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        CancelPendingStageClick();
        LocalVideoStreamServer.ActiveVideoChanged -= HandleActiveVideoChanged;
        AudioEngine.StateChanged -= HandleDiscreteStateChanged;
        AudioEngine.TrackStarted -= HandleTrackStarted;
        LayoutService.LayoutChanged -= HandleDiscreteStateChanged;
        WindowHostBridge.OpenWindowsChanged -= HandleDiscreteStateChanged;
        LocManager.LanguageChanged -= HandleLanguageChanged;
        MainEvents.TrackMetadataUpdated -= HandleTrackPathUpdated;
        MainEvents.TrackMediaEnriched -= HandleTrackPathUpdated;
        MainEvents.OnDataChanged -= HandleAppEvent;

        _loopCts?.Cancel();
        if (_loopTask is not null)
        {
            try { await _loopTask; }
            catch (Exception ex) { Log($"PlayerPanel loop join skipped: {ex.Message}", isRun: IsLogEnabled); }
        }
        _loopCts?.Dispose();
        _loopCts = null;
    }

    static string ShadeDragTooltip => Strings.PlayerShadeDragTooltip;
    static string PaletteTooltip => Strings.PlayerPaletteTooltip;
    static string ExpandShadeTooltip => Strings.PlayerExpandShadeTooltip;
    static string NowTitleTooltip => Strings.PlayerNowTitleTooltip;
    static string ShadeTimeTooltip => Strings.PlayerShadeTimeTooltip;
    static string VisualizerModesTooltip => Strings.PlayerVisualizerModesTooltip;
    static string LeftTimeTooltip => Strings.PlayerLeftTimeTooltip;
    static string RightTimeTooltip => Strings.PlayerRightTimeTooltip;
    static string AbChipTooltip => Strings.PlayerAbChipTooltip;
    static string CustomizeHintText => Strings.PlayerCustomizeHintText;
    static string InfoButtonTooltip => Strings.PlayerInfoButtonExtendedTooltip;
    static string SubsongTooltip => Strings.PlayerSubsongTooltip;
    static string StopAfterTooltip => Strings.PlayerStopAfterTooltip;
    static string VolumeTooltip => $"{Strings.PlayerVolumeTooltip} · Δ={AudioEngine.VolumeWheelStep.ToString("G9", CultureInfo.InvariantCulture)}";
    static string VolumeResetTooltip => Strings.PlayerVolumeResetTooltip;
    static string VolumePctTooltip => AudioEngine.IsDimmed
        ? Strings.PlayerVolumePctDimTooltip
        : $"{Strings.PlayerVolumePctNormalTooltip} ({AudioEngine.Volume.ToString("G9", CultureInfo.InvariantCulture)})";

    static string FormatBadgeTooltip(DataModels.TrackItem tr) =>
        string.Format(Strings.PlayerFormatBadgeTooltipFormat, FormatCatalog.GetCategoryDisplayName(tr.Category), tr.FormatBadge);

    static string ArtistTooltip(string artist) =>
        string.Format(Strings.PlayerArtistTooltipFormat, artist);

    static string SidecarBadgeTooltip(TrackSidecarBundle bundle)
    {
        if (bundle.NfoAndTextDocuments is { Count: > 0 } nfos)
            return nfos.Count > 1
                ? $"{nfos.Count} NFO/DIZ ({nfos[0].FileName})"
                : nfos[0].FileName;
        if (bundle.LyricsDocument is { } lrc)
            return lrc.FileName;
        return bundle.BadgeText;
    }
}
