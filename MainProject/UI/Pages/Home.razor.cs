using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using MyCoolPlayer.MainProject.UI.Components;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using MyCoolPlayer.MainProject.UI.Studio;

namespace MyCoolPlayer.MainProject.UI.Pages;

/// <summary>
/// 0-Hz single-stage frameless desktop host coordinating panel lifecycles, startup arguments,
/// discrete event subscriptions, input focus forwarding, and cross-window pointer drag-and-drop.
/// All realtime visualizers, clocks, tracker matrices, and lyric ticks run inside their owning panels.
/// </summary>
public partial class Home
{
    const bool IsLogEnabled = true;

    static bool _startupArgsProcessed;
    static string StageSurfaceClass => WindowHostBridge.IsFramelessTransparentStage
        ? "StudioDesktopStage"
        : "StudioDesktopStage StudioDesktopStageSolid";

    CoreSurfaceHost? _surfaceHost;
    TracksPanel? _tracksPanel;
    CommandPalettePanel? _palettePanel;
    CompactDialogPanel? _dialogPanel;
    bool _pendingInputFocus;
    bool _disposed;
    string? _lastSyncedAudioTrackPath;

    protected override void OnInitialized()
    {
        base.OnInitialized();
        LayoutService.Initialize();
        StudioStageController.RegisterUiDispatcher(InvokeAsync);

        AudioEngine.StateChanged += HandleAudioStateChanged;
        AudioEngine.MissingTrackEncountered += HandleMissingTrackEncountered;
        AudioEngine.TrackStarted += HandleTrackStartedRecord;
        PlaylistService.PlaylistsChanged += HandlePlaylistsChanged;
        PlaylistService.ActiveSelectionChanged += HandleActiveSelectionChanged;
        PlaylistService.IngestProgressChanged += HandleIngestProgressChanged;
        PlaylistService.BulkProgressChanged += HandleBulkProgressChanged;
        LayoutService.LayoutChanged += HandleDiscreteRefresh;
        WindowHostBridge.OpenWindowsChanged += HandleOpenWindowsChanged;
        WindowHostBridge.NativeFilesDropped += HandleNativeFilesDropped;
        WindowHostBridge.ExternalOpenRequestReceived += HandleExternalOpenRequest;
        WindowHostBridge.DebugKeyDispatched += StudioHotkeyController.HandleDebugKeyDispatched;
        WindowHostBridge.StageDeactivated += HandleStageDeactivated;
        WindowHostBridge.GlobalHotkeyTriggered += HandleWin32GlobalHotkey;
        DialogWindowState.StateChanged += HandleDialogStateChanged;
        DialogWindowState.ToastRequested += HandleToastRequested;
        LocManager.LanguageChanged += HandleDiscreteRefresh;
        MainEvents.OnDataChanged += HandleAppEvent;
        MainEvents.TrackMetadataUpdated += HandleTrackMetadataUpdated;
        MainEvents.TrackMediaEnriched += HandleTrackMediaEnriched;
        MainEvents.TrackIdentityUpdated += HandleTrackIdentityUpdated;
        SystemFontService.FontsLoaded += HandleFontsLoaded;
        StudioStageController.StageStateChanged += HandleDiscreteRefresh;
        StudioStageController.ToastStateChanged += HandleDiscreteRefresh;
        StudioStageController.FocusTracksSearchRequested += HandleFocusTracksSearchRequested;
        StudioStageController.ScrollTracksToIndexRequested += HandleScrollTracksToIndexRequested;
        StudioStageController.PendingInputFocusRequested += HandlePendingInputFocusRequested;

        StudioStageController.RefreshFilteredTracks();
        StudioAudioController.RefreshPlayerPassportState(forceRebuild: true);
        StudioStageController.SyncDialogState();

        _ = InitializeStageAsync();
    }

    Task InitializeStageAsync() =>
        RunSafelyAsync(async _ =>
        {
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                Task playlistsTask = PlaylistService.EnsureInitializedAsync();
                Task diagnosticsTask = StudioStageController.RefreshSettingsDiagnosticsAsync();
                Task fontsTask = SystemFontService.EnsureLoadedAsync();

                await playlistsTask.ConfigureAwait(false);
                await ProcessStartupCommandLineArgsAsync().ConfigureAwait(false);
                await StudioStageController.ProbeResumableLastTrackAsync().ConfigureAwait(false);
                await diagnosticsTask.ConfigureAwait(false);
                await fontsTask.ConfigureAwait(false);

                StudioStageController.SafeUiInvoke(() =>
                {
                    StudioStageController.RefreshFilteredTracks();
                    StateHasChanged();
                });
            }
            finally
            {
                sw.Stop();
                Log($"Home.InitializeStageAsync finished; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
            }
        }, operationName: "HomeInitializeStageAsync");

    async Task ProcessStartupCommandLineArgsAsync()
    {
        if (_startupArgsProcessed)
            return;
        _startupArgsProcessed = true;

        WindowHostBridge.ExternalOpenRequest[] bufferedRequests = WindowHostBridge.DrainPendingExternalOpenRequests();
        if (bufferedRequests.Length > 0)
        {
            for (int i = 0; i < bufferedRequests.Length; i++)
                await PlaylistService.HandleExternalOpenRequestAsync(bufferedRequests[i]).ConfigureAwait(false);
            StudioStageController.SafeUiInvoke(() =>
            {
                LayoutService.SetPanelOpen(LayoutService.PanelTracks, true);
                WindowHostBridge.OpenPanelWindow?.Invoke(LayoutService.PanelTracks);
                StudioStageController.RefreshFilteredTracks();
                StateHasChanged();
            });
            return;
        }

        string[] paths = await Task.Run(static () =>
            Environment.GetCommandLineArgs()
                .Skip(1)
                .Select(static a => a.Trim().Trim('"'))
                .Where(static a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith("--", StringComparison.Ordinal) && (File.Exists(a) || Directory.Exists(a)))
                .ToArray()).ConfigureAwait(false);

        if (paths.Length == 0)
        {
            StudioStageController.SafeUiInvoke(() =>
            {
                if (AudioEngine.CurrentTrack is null && !AudioEngine.IsPlaying && !AudioEngine.IsLoading)
                    AudioEngine.RestoreLastSessionIfAvailable(StudioStageController.ActivePlaylist);
                StudioAudioController.RefreshPlayerPassportState(forceRebuild: true);
                StudioStageController.NotifyInspectedTrackChanged();
                StateHasChanged();
            });
            return;
        }

        await PlaylistService.OpenExternalPathsInEphemeralUpNextAsync(paths).ConfigureAwait(false);
        StudioStageController.SafeUiInvoke(() =>
        {
            LayoutService.SetPanelOpen(LayoutService.PanelTracks, true);
            WindowHostBridge.OpenPanelWindow?.Invoke(LayoutService.PanelTracks);
            StudioStageController.RefreshFilteredTracks();
            StateHasChanged();
        });
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_pendingInputFocus)
            return;

        _pendingInputFocus = false;
        try
        {
            if (StudioStageController.IsWindowOpen(LayoutService.PanelPalette) && _palettePanel?.SearchInput is { } palInput)
                await palInput.FocusAsync();
            else if (StudioStageController.IsWindowOpen(LayoutService.PanelDialog) && _dialogPanel?.PrimaryInput is { } dlgInput)
                await dlgInput.FocusAsync();
        }
        catch (Exception ex)
        {
            Log($"Dialog input focus skipped: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    #region Cross-Window Drag & Header Aux Click
    static void OnHeaderDragAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1)
            StudioStageController.ToggleAlwaysOnTop();
    }

    void StartPointerDrag(string payloadJson)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(payloadJson);
            JsonElement r = doc.RootElement;
            CrossWindowDragPayload payload = new(
                Kind: r.TryGetProperty("kind", out JsonElement k) ? k.GetString() ?? "" : "",
                SourcePanel: r.TryGetProperty("sourcePanel", out JsonElement sp) ? sp.GetString() ?? LayoutService.PanelPlayer : LayoutService.PanelPlayer,
                Zone: r.TryGetProperty("zone", out JsonElement z) ? z.GetString() ?? "" : "",
                InstanceId: r.TryGetProperty("instanceId", out JsonElement i) ? i.GetString() ?? "" : "",
                ActionId: r.TryGetProperty("actionId", out JsonElement a) ? a.GetString() ?? "" : "",
                Index: r.TryGetProperty("index", out JsonElement ix) ? ix.GetInt32() : -1,
                ItemId: r.TryGetProperty("itemId", out JsonElement id) ? id.GetString() ?? "" : "",
                FilePath: r.TryGetProperty("filePath", out JsonElement fp) ? fp.GetString() ?? "" : "",
                DisplayLabel: r.TryGetProperty("label", out JsonElement lb) ? lb.GetString() ?? "" : "");

            WindowHostBridge.BeginCrossWindowDrag?.Invoke(payload);
        }
        catch (Exception ex)
        {
            Log($"StartPointerDrag error: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    static void HandlePointerDropOutcome(string outcome)
    {
        if (!string.IsNullOrWhiteSpace(outcome))
            StudioStageController.ShowToast(outcome);
    }
    #endregion

    #region Discrete Event Routing (0 Hz)
    void HandleAudioStateChanged() => StudioStageController.SafeUiInvoke(() =>
    {
        string? curPath = AudioEngine.CurrentTrack?.FilePath;
        if (!string.Equals(_lastSyncedAudioTrackPath, curPath, StringComparison.OrdinalIgnoreCase))
        {
            _lastSyncedAudioTrackPath = curPath;
            if (AudioEngine.CurrentTrack is { } activeTr)
            {
                StudioStageController.InspectedTrack = activeTr;
                DialogWindowState.SetInspectedTrack(activeTr);
                StudioStageController.LoadInspectedTrackDetails(activeTr);
            }
            StudioAudioController.RefreshPlayerPassportState(forceRebuild: false);
            StateHasChanged();
        }
    });

    void HandleTrackStartedRecord(TrackItem track)
    {
        PlaylistService.RecordTrackPlayed(track);
        StudioStageController.SafeUiInvoke(() =>
        {
            DialogWindowState.SetInspectedTrack(track);
            StudioStageController.LoadInspectedTrackDetails(track);
            StudioAudioController.RefreshPlayerPassportState(forceRebuild: true);
            StateHasChanged();
        });
    }

    void HandleMissingTrackEncountered(TrackItem missing) => StudioStageController.SafeUiInvoke(() =>
    {
        StudioStageController.InspectedTrack = missing;
        DialogWindowState.SetInspectedTrack(missing);
        StudioAudioController.RefreshPlayerPassportState(forceRebuild: true);
        DialogWindowState.OpenMissingTrackDialog(missing);
        StateHasChanged();
    });

    void HandlePlaylistsChanged() => StudioStageController.SafeUiInvoke(() =>
    {
        StudioStageController.RefreshFilteredTracks();
        if (StudioStageController.ActivePlaylist is { } ap)
        {
            IReadOnlyList<TrackItem> syncedQueue = !string.IsNullOrEmpty(StudioStageController.ActiveTrackSortKey) && StudioStageController.FilteredTracks.Count > 0
                ? StudioStageController.FilteredTracks
                : ap.GetTracksSnapshot();
            AudioEngine.SyncQueueWithActivePlaylist(syncedQueue, ap.Id);
        }
        StateHasChanged();
    });

    void HandleActiveSelectionChanged() => StudioStageController.SafeUiInvoke(() =>
    {
        StudioStageController.ActiveTrackSortKey = string.Empty;
        StudioStageController.RefreshFilteredTracks();
        if (StudioStageController.InspectedTrack is null && StudioStageController.SelectedTrack is { } sel)
            StudioStageController.LoadInspectedTrackDetails(sel);
        StateHasChanged();
    });

    void HandleIngestProgressChanged(StreamingIngestProgress _) => StudioStageController.SafeUiInvoke(() =>
    {
        StudioStageController.RefreshFilteredTracks();
        StateHasChanged();
    });

    void HandleBulkProgressChanged(BulkOperationProgress _) => StudioStageController.SafeUiInvoke(() =>
    {
        StudioStageController.RefreshFilteredTracks();
        StateHasChanged();
    });

    void HandleOpenWindowsChanged() => StudioStageController.SafeUiInvoke(() =>
    {
        if (StudioStageController.IsWindowOpen(LayoutService.PanelSettings))
            _ = StudioStageController.RefreshSettingsDiagnosticsAsync();
        StateHasChanged();
    });

    void HandleDialogStateChanged() => StudioStageController.SafeUiInvoke(() =>
    {
        StudioStageController.SyncDialogState();
        StateHasChanged();
    });

    static void HandleToastRequested(string message) => StudioStageController.ShowToast(message);

    static void HandleStageDeactivated() => StudioStageController.SafeUiInvoke(StudioContextMenuService.DismissIfOpen);

    static void HandleNativeFilesDropped(string[] paths) =>
        _ = StudioPlaylistController.IngestDroppedOrPickedPathsAsync(paths);

    static void HandleExternalOpenRequest(WindowHostBridge.ExternalOpenRequest request)
    {
        if (request is null || request.Paths.Length == 0)
            return;

        _ = StudioStageController.RunUiBoundaryAsync("ExternalOpenRequest", async () =>
        {
            await PlaylistService.HandleExternalOpenRequestAsync(request).ConfigureAwait(false);
            StudioStageController.SafeUiInvoke(() =>
            {
                LayoutService.SetPanelOpen(LayoutService.PanelTracks, true);
                WindowHostBridge.OpenPanelWindow?.Invoke(LayoutService.PanelTracks);
                StudioStageController.RefreshFilteredTracks();
                StudioStageController.NotifyStageStateChanged();
            });
        });
    }

    void HandleWin32GlobalHotkey(string actionId) => StudioStageController.SafeUiInvoke(() =>
    {
        _ = RunWin32GlobalHotkeyAsync(actionId);
    });

    static async Task RunWin32GlobalHotkeyAsync(string actionId)
    {
        await StudioHotkeyController.ExecuteHotkeyActionAsync(actionId, shift: false).ConfigureAwait(false);
        StudioStageController.NotifyStageStateChanged();
    }

    static void OpenCtrlClickHotkeyCapture(string actionId, string label)
    {
        if (string.IsNullOrWhiteSpace(actionId))
            return;

        string cleanLabel = string.IsNullOrWhiteSpace(label) ? actionId : label.Trim();
        HotkeyRegistry.EnsureDynamicActionRegistered(actionId, cleanLabel, cleanLabel);
        DialogWindowState.OpenHotkeyCaptureDialog(
            actionId,
            cleanLabel,
            HotkeyRegistry.GetActiveChord(actionId),
            HotkeyRegistry.IsGlobal(actionId));
    }

    void HandleTrackMetadataUpdated(string _) => StudioStageController.SafeUiInvoke(() =>
    {
        StudioAudioController.RefreshPlayerPassportState(forceRebuild: true);
        StateHasChanged();
    });

    void HandleTrackMediaEnriched(string filePath) => StudioStageController.SafeUiInvoke(() =>
    {
        if (StudioStageController.InspectedTrack is not null && string.Equals(StudioStageController.InspectedTrack.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
        {
            StudioStageController.InspectedCoverArt = AudioEngine.ActiveArt ?? TrackArtService.LoadArt(filePath);
            StudioStageController.InspectedCoverDataUri = StudioStageController.InspectedCoverArt?.DataUri;
            StudioStageController.NotifyInspectedTrackChanged();
            StateHasChanged();
        }
    });

    void HandleTrackIdentityUpdated(string filePath) => StudioStageController.SafeUiInvoke(() =>
    {
        StudioStageController.RefreshInspectedGuidAsync(filePath);
        StudioStageController.RefreshFilteredTracks();
        StateHasChanged();
    });

    void HandleFontsLoaded() => StudioStageController.SafeUiInvoke(() =>
    {
        if (StudioStageController.IsWindowOpen(LayoutService.PanelSettings))
            StateHasChanged();
    });

    void HandleAppEvent(string name, object? _)
    {
        if (name is "OnThemeChanged" or "OnAppStateSynced")
            HandleDiscreteRefresh();
    }

    void HandleFocusTracksSearchRequested() => StudioStageController.SafeUiInvoke(() =>
    {
        if (_tracksPanel?.SearchBox is { } box)
            _ = box.FocusAndSelectAsync();
    });

    void HandleScrollTracksToIndexRequested(int rowIndex) => StudioStageController.SafeUiInvoke(() =>
    {
        if (_tracksPanel?.ScrollContainer is { } scroll)
            _ = scroll.ScrollToCenterAsync(rowIndex * AppStyles.TrackRowHeightPx);
    });

    void HandlePendingInputFocusRequested() => _pendingInputFocus = true;

    void HandleDiscreteRefresh()
    {
        if (_disposed) return;
        StudioStageController.SafeUiInvoke(StateHasChanged);
    }

    /// <summary>Releases all stage subscriptions and flushes deferred persistence queues on shutdown.</summary>
    public ValueTask DisposeAsync()
    {
        _disposed = true;
        AudioEngine.StateChanged -= HandleAudioStateChanged;
        AudioEngine.MissingTrackEncountered -= HandleMissingTrackEncountered;
        AudioEngine.TrackStarted -= HandleTrackStartedRecord;
        PlaylistService.PlaylistsChanged -= HandlePlaylistsChanged;
        PlaylistService.ActiveSelectionChanged -= HandleActiveSelectionChanged;
        PlaylistService.IngestProgressChanged -= HandleIngestProgressChanged;
        PlaylistService.BulkProgressChanged -= HandleBulkProgressChanged;
        LayoutService.LayoutChanged -= HandleDiscreteRefresh;
        WindowHostBridge.OpenWindowsChanged -= HandleOpenWindowsChanged;
        WindowHostBridge.NativeFilesDropped -= HandleNativeFilesDropped;
        WindowHostBridge.ExternalOpenRequestReceived -= HandleExternalOpenRequest;
        WindowHostBridge.DebugKeyDispatched -= StudioHotkeyController.HandleDebugKeyDispatched;
        WindowHostBridge.StageDeactivated -= HandleStageDeactivated;
        WindowHostBridge.GlobalHotkeyTriggered -= HandleWin32GlobalHotkey;
        DialogWindowState.StateChanged -= HandleDialogStateChanged;
        DialogWindowState.ToastRequested -= HandleToastRequested;
        LocManager.LanguageChanged -= HandleDiscreteRefresh;
        MainEvents.OnDataChanged -= HandleAppEvent;
        MainEvents.TrackMetadataUpdated -= HandleTrackMetadataUpdated;
        MainEvents.TrackMediaEnriched -= HandleTrackMediaEnriched;
        MainEvents.TrackIdentityUpdated -= HandleTrackIdentityUpdated;
        SystemFontService.FontsLoaded -= HandleFontsLoaded;
        StudioStageController.StageStateChanged -= HandleDiscreteRefresh;
        StudioStageController.ToastStateChanged -= HandleDiscreteRefresh;
        StudioStageController.FocusTracksSearchRequested -= HandleFocusTracksSearchRequested;
        StudioStageController.ScrollTracksToIndexRequested -= HandleScrollTracksToIndexRequested;
        StudioStageController.PendingInputFocusRequested -= HandlePendingInputFocusRequested;
        StudioStageController.UnregisterUiDispatcher(InvokeAsync);

        NotesPanel.FlushPendingSaves();
        ApplicationServices.FlushPendingSettings();
        LayoutService.FlushPendingSaves();
        PlaylistService.FlushPendingSaves();
        TrackIdentityService.FlushPendingSaves();
        return ValueTask.CompletedTask;
    }
    #endregion
}
