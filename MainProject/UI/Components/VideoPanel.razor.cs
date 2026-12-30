using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Localization;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Video;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using MyCoolPlayer.MainProject.UI.Studio;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Components;

/// <summary>
/// Independent frameless video playback window synchronized to <see cref="AudioEngine.Position"/>
/// with WebGL2 GPU enhancement controls, subtitle selection, and a customizable transport deck.
/// </summary>
public partial class VideoPanel
{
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

    static readonly string[] AspectCycle = ["Fit", "Fill", "16:9", "4:3"];

    CoreVideoSurface? _videoSurface;
    VideoStreamProbeInfo? _activeProbe;
    CancellationTokenSource? _syncCts;
    Task? _syncTask;
    bool _disposed;
    bool _qualityDrawerOpen;
    string _videoUrl = string.Empty;
    string _subtitleUrl = string.Empty;
    string _selectedSubtitleId = string.Empty;
    double _streamBaseOffsetSec;
    string? _lastLoadedFilePath;
    TimeSpan DisplayPosition { get; set; }

    static float Sharpness => Math.Clamp(AppSettings.VideoSharpness.Value, 0f, 1f);
    static float Deband => Math.Clamp(AppSettings.VideoDeband.Value, 0f, 1f);
    static float HdrToneBoost => Math.Clamp(AppSettings.VideoHdrToneBoost.Value, 0f, 1f);
    static float Denoise => Math.Clamp(AppSettings.VideoDenoise.Value, 0f, 1f);
    static string ActivePresetId => AppSettings.VideoPreset.Value ?? "CinemaHdr";
    static string AspectMode => string.IsNullOrWhiteSpace(AppSettings.VideoAspectMode.Value) ? "Fit" : AppSettings.VideoAspectMode.Value;

    int SeekSliderValue
    {
        get
        {
            double dur = AudioEngine.Duration.TotalSeconds;
            if (dur <= 0.05) return 0;
            return Math.Clamp((int)Math.Round(DisplayPosition.TotalSeconds / dur * 1000.0), 0, 1000);
        }
    }

    string RightDurationText => StudioAudioController.FormatRightDurationText(DisplayPosition);
    static string AbLoopLabel => StudioAudioController.GetAbLoopButtonLabel();
    static string VolumePctTooltip => AudioEngine.IsDimmed
        ? Strings.PlayerVolumePctDimTooltip
        : Strings.PlayerVolumePctNormalTooltip;

    protected override void OnInitialized()
    {
        RefreshFromActiveProbe(resetStreamOffset: true);
        DisplayPosition = AudioEngine.Position;

        LocalVideoStreamServer.ActiveVideoChanged += HandleActiveVideoChanged;
        Events.MainEvents.OnDataChanged += HandleMainDataChanged;
        AudioEngine.StateChanged += HandleDiscreteStateChanged;
        AudioEngine.TrackStarted += HandleTrackStarted;
        LayoutService.LayoutChanged += HandleDiscreteStateChanged;
        LocManager.LanguageChanged += HandleDiscreteStateChanged;
    }

    protected override Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && !_disposed)
        {
            _syncCts = new CancellationTokenSource();
            _syncTask = RunClockSyncLoopAsync(_syncCts.Token);
        }
        return Task.CompletedTask;
    }

    async Task RunClockSyncLoopAsync(CancellationToken ct)
    {
        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(80));
        int tick = 0;

        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (_disposed) break;
                if (!(WindowHostBridge.IsStageVisible?.Invoke() ?? true))
                    continue;

                bool isPlaying = AudioEngine.IsPlaying;
                if (!isPlaying)
                    continue;

                tick++;
                double masterPos = AudioEngine.Position.TotalSeconds;
                if (_activeProbe is { HasRealVideoStream: true } probe && _videoSurface is not null)
                {
                    await _videoSurface.SyncClockAsync(
                        masterPos,
                        isPlaying: true,
                        AudioEngine.PlaybackSpeed,
                        !probe.UsesDirectRangeStream,
                        _streamBaseOffsetSec);
                }

                if (tick % 2 == 0)
                {
                    DisplayPosition = TimeSpan.FromSeconds(masterPos);
                    await InvokeAsync(StateHasChanged);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
    }

    void HandleMainDataChanged(string eventName, object? payload) { if (string.Equals(eventName, "RequestVideoFullscreen", StringComparison.Ordinal)) _ = InvokeAsync(HandleToggleFullscreenAsync); }

    void HandleActiveVideoChanged() => _ = InvokeAsync(() =>
    {
        if (_disposed) return;
        RefreshFromActiveProbe(resetStreamOffset: true);
        DisplayPosition = AudioEngine.Position;
        StateHasChanged();
    });

    void HandleTrackStarted(TrackItem track) => _ = InvokeAsync(() =>
    {
        if (_disposed) return;
        RefreshFromActiveProbe(resetStreamOffset: true);
        DisplayPosition = AudioEngine.Position;
        StateHasChanged();
    });

    void HandleDiscreteStateChanged() => _ = InvokeAsync(() =>
    {
        if (_disposed) return;
        DisplayPosition = AudioEngine.Position;
        StateHasChanged();
    });

    void RefreshFromActiveProbe(bool resetStreamOffset)
    {
        var nextProbe = LocalVideoStreamServer.ActiveProbe;
        string? nextPath = nextProbe?.HasRealVideoStream == true ? nextProbe.FilePath : null;
        bool fileChanged = !string.Equals(_lastLoadedFilePath, nextPath, StringComparison.OrdinalIgnoreCase);

        _activeProbe = nextProbe is { HasRealVideoStream: true } ? nextProbe : null;
        _lastLoadedFilePath = nextPath;

        if (_activeProbe is null)
        {
            _videoUrl = string.Empty;
            _subtitleUrl = string.Empty;
            _selectedSubtitleId = string.Empty;
            _streamBaseOffsetSec = 0;
            return;
        }

        if (fileChanged || resetStreamOffset)
        {
            _selectedSubtitleId = string.Empty;
            _subtitleUrl = string.Empty;
            _streamBaseOffsetSec = _activeProbe.UsesDirectRangeStream ? 0 : Math.Max(0, AudioEngine.Position.TotalSeconds);
            _videoUrl = LocalVideoStreamServer.BuildVideoUrl(_streamBaseOffsetSec);
        }
        else if (string.IsNullOrEmpty(_videoUrl))
        {
            _videoUrl = LocalVideoStreamServer.BuildVideoUrl(_streamBaseOffsetSec);
        }
    }

    void HandleLiveReseekNeeded(double targetSeconds)
    {
        if (_disposed || _activeProbe is null || _activeProbe.UsesDirectRangeStream)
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

    void HandleSliderInput(ChangeEventArgs args, Action<float> setter)
    {
        if (!double.TryParse(args.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double pct))
            return;
        float normalized = (float)Math.Clamp(pct / 100.0, 0.0, 1.0);
        setter(normalized);
        AppSettings.VideoPreset.Value = "Custom";
        ApplicationServices.ScheduleSaveSettings();
    }

    void CycleAspectMode()
    {
        int currentIdx = Array.FindIndex(AspectCycle, m => string.Equals(m, AspectMode, StringComparison.OrdinalIgnoreCase));
        int nextIdx = (currentIdx + 1) % AspectCycle.Length;
        AppSettings.VideoAspectMode.Value = AspectCycle[nextIdx];
        ApplicationServices.ScheduleSaveSettings();
    }

    static int ToPercent(float value) => Math.Clamp((int)Math.Round(value * 100f), 0, 100);
    static string ToPercentString(float value) => ToPercent(value).ToString(CultureInfo.InvariantCulture);

    void HandleTogglePlayPause() => StudioAudioController.TogglePlayPause();

    async Task HandleToggleFullscreenAsync()
    {
        if (_videoSurface is not null)
            await _videoSurface.ToggleFullscreenAsync();
    }

    static Task HandleOpenFilesAsync() => StudioPlaylistController.AddAudioFilesAsync();

    static void HandleSurfaceContextMenu(MouseEventArgs e)
    {
        StudioContextMenus.OpenHeaderContextMenu(e, LayoutService.PanelPlayer);
    }

    void HandleSeekInput(ChangeEventArgs e)
    {
        StudioAudioController.OnSeekInput(e);
        DisplayPosition = AudioEngine.Position;
    }

    /// <summary>Stops the 80 ms video clock sync timer and unsubscribes from playback events.</summary>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        LocalVideoStreamServer.ActiveVideoChanged -= HandleActiveVideoChanged;
        Events.MainEvents.OnDataChanged -= HandleMainDataChanged;
        AudioEngine.StateChanged -= HandleDiscreteStateChanged;
        AudioEngine.TrackStarted -= HandleTrackStarted;
        LayoutService.LayoutChanged -= HandleDiscreteStateChanged;
        LocManager.LanguageChanged -= HandleDiscreteStateChanged;

        _syncCts?.Cancel();
        if (_syncTask is not null)
        {
            try { await _syncTask; }
            catch (OperationCanceledException) { }
        }
        _syncCts?.Dispose();
        _syncCts = null;
    }
}
