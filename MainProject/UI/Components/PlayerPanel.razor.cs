using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using MyCoolPlayer.MainProject.UI.Elements.Studio;
using MyCoolPlayer.MainProject.UI.Layout.Architecture;
using MyCoolPlayer.MainProject.UI.Studio;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Components;

/// <summary>
/// Self-contained Player deck owning its isolated 22 ms visualizer loop (~45/22 FPS, 0 FPS when silent at rest)
/// and ~5.5 Hz clock, seek bar, loop status, and Windows taskbar/SMTC ticks so the root <c>Home</c> stage runs at 0 Hz.
/// </summary>
public partial class PlayerPanel : ThemeComponent, IAsyncDisposable
{
    const bool IsLogEnabled = true;

    readonly StudioVisualizerDriver _visualizerDriver = new("Player");
    CancellationTokenSource? _loopCts;
    Task? _loopTask;
    CoreButton? _vizDropdownButton;
    bool _vizMenuOpen;
    bool _canvasAtRest;
    bool _disposed;

    TimeSpan DisplayPosition { get; set; }
    AudioEngine.LoopPolicyStateSnapshot? LoopState { get; set; }
    object VisualizerThemeConfig { get; set; } = new();

    /// <summary>Underlying 60 FPS visualizer canvas owned by the Player deck.</summary>
    public CoreCanvas? VisualizerCanvas { get; private set; }

    /// <summary>Dock widget renderer supplied by the stage host.</summary>
    [Parameter] public RenderFragment<string>? DockWidgetTemplate { get; set; }

    /// <summary>Whether the Player deck is currently rendered in compact single-bar Shade Mode.</summary>
    [Parameter] public bool IsShadeMode { get; set; }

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
    string PlayerPhaseVariant => StudioAudioController.PlayerPhaseVariant;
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
        StudioAudioController.RefreshPlayerPassportState(forceRebuild: false);

        AudioEngine.StateChanged += HandleDiscreteStateChanged;
        AudioEngine.TrackStarted += HandleTrackStarted;
        LayoutService.LayoutChanged += HandleDiscreteStateChanged;
        WindowHostBridge.OpenWindowsChanged += HandleDiscreteStateChanged;
        LocManager.LanguageChanged += HandleLanguageChanged;
        MainEvents.TrackMetadataUpdated += HandleTrackPathUpdated;
        MainEvents.TrackMediaEnriched += HandleTrackPathUpdated;
        MainEvents.OnDataChanged += HandleAppEvent;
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

                bool shouldDraw = AppSettings.VisualizerFps.Value > 30 || (tick % 2 == 0);
                if (shouldDraw && !_canvasAtRest && !IsShadeMode && VisualizerCanvas is { IsReady: true } canvas)
                {
                    if (string.Equals(SelectedVisualizerMode, StudioMathCanvas.ModeCorrscope, StringComparison.OrdinalIgnoreCase))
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
                            SelectedVisualizerMode,
                            PlayerPhaseVariant,
                            StudioAudioController.VisualizerSensitivity,
                            isPlaying,
                            ct);
                    }

                    if (!isPlaying && AudioEngine.Spectrum.IsSilentRest)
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
        catch (OperationCanceledException)
        {
            // Expected when PlayerPanel closes or stage shuts down.
        }
        catch (Exception ex)
        {
            Log($"PlayerPanel realtime loop stopped: {ex.Message}", isRun: IsLogEnabled);
        }
    }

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
        await StudioAudioController.SelectVisualizerModeAsync(id);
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
    static string VisualizerCanvasTooltip => Strings.PlayerVisualizerCanvasTooltip;
    static string LeftTimeTooltip => Strings.PlayerLeftTimeTooltip;
    static string RightTimeTooltip => Strings.PlayerRightTimeTooltip;
    static string AbChipTooltip => Strings.PlayerAbChipTooltip;
    static string CustomizeHintText => Strings.PlayerCustomizeHintText;
    static string InfoButtonTooltip => Strings.PlayerInfoButtonExtendedTooltip;
    static string SubsongTooltip => Strings.PlayerSubsongTooltip;
    static string StopAfterTooltip => Strings.PlayerStopAfterTooltip;
    static string VolumeTooltip => Strings.PlayerVolumeTooltip;
    static string VolumeResetTooltip => Strings.PlayerVolumeResetTooltip;
    static string VolumePctTooltip => AudioEngine.IsDimmed
        ? Strings.PlayerVolumePctDimTooltip
        : Strings.PlayerVolumePctNormalTooltip;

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
