using System.Globalization;
using Microsoft.AspNetCore.Components;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;
using MyCoolPlayer.MainProject.Services.Culture;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using MyCoolPlayer.MainProject.UI.Components;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Studio;

/// <summary>
/// Owns shared stage state, panel visibility and geometry helpers, filtered track indexing, toast notifications,
/// inspector track probing, dialog synchronization, and recoverable UI error boundaries across all studio panels.
/// </summary>
public static class StudioStageController
{
    const bool IsLogEnabled = true;

    static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    static Func<Action, Task>? _uiDispatcher;
    static CancellationTokenSource? _toastCts;
    static List<string>? _focusHiddenPanels;
    static int _syncedDialogRevision = -1;
    static volatile bool _isRepairing;
    static volatile bool _isAnalyzingLoudness;

    static (string? PlaylistId, long PlaylistRevision, string Query, AudioFormatCategory? Category, bool OnlyMissing, bool OnlyHighRated, string SortKey) _lastFilterCacheKey;
    static string _cachedFilteredDurationText = string.Empty;
    static string _cachedFilteredHeaderTooltip = string.Empty;
    static (string Path, string Name, double PosSec)? _cachedResumableLastTrack;
    static string _cachedResumableProbedPath = "\u0000";
    static string? _probingGuidDiagPath;

    /// <summary>Raised when shared stage or panel-bound state changes and <c>Home</c> or interested views should refresh.</summary>
    public static event Action? StageStateChanged;

    /// <summary>Raised when the transient toast banner message updates or clears.</summary>
    public static event Action? ToastStateChanged;

    /// <summary>Raised whenever the track inspected inside <c>CulturePanel</c> or its async cover/GUID/summary details change.</summary>
    public static event Action? InspectedTrackChanged;

    /// <summary>Raised when a shortcut requests focusing and selecting the Tracks panel search box.</summary>
    public static event Action? FocusTracksSearchRequested;

    /// <summary>Raised when a command requests scrolling the Tracks list to a zero-based row index.</summary>
    public static event Action<int>? ScrollTracksToIndexRequested;

    /// <summary>Raised when the Command Palette or compact dialog opens and requires focusing its primary input.</summary>
    public static event Action? PendingInputFocusRequested;

    /// <summary>Currently active playlist displayed in the Tracks panel.</summary>
    public static PlaylistDocument? ActivePlaylist => PlaylistService.ActivePlaylist ?? PlaylistService.Playlists.FirstOrDefault();

    /// <summary>Currently selected track row inside the active playlist.</summary>
    public static TrackItem? SelectedTrack => PlaylistService.SelectedTrack;

    /// <summary>Current search query forwarded to <see cref="PlaylistService"/>.</summary>
    public static string SearchQuery
    {
        get => PlaylistService.TrackSearchQuery;
        set => PlaylistService.SetTrackSearchQuery(value);
    }

    /// <summary>Current filter text in the Playlists panel search box.</summary>
    public static string PlaylistSearchQuery { get; set; } = string.Empty;

    /// <summary>Current filter text in the History panel search box.</summary>
    public static string HistorySearchQuery { get; set; } = string.Empty;

    /// <summary>Draft name for the inline new-playlist creation input.</summary>
    public static string NewPlaylistName { get; set; } = string.Empty;

    /// <summary>Whether the inline new-playlist creation input is currently visible.</summary>
    public static bool ShowNewPlaylistInput { get; set; }

    /// <summary>Whether a bulk GUID repair job initiated from UI is currently running.</summary>
    public static bool IsRepairing { get => _isRepairing; set => _isRepairing = value; }

    /// <summary>Whether a single or batch loudness measurement job is currently running.</summary>
    public static bool IsAnalyzingLoudness { get => _isAnalyzingLoudness; set => _isAnalyzingLoudness = value; }

    /// <summary>Whether desktop windows stay always-on-top.</summary>
    public static bool IsAlwaysOnTop
    {
        get => AppSettings.AlwaysOnTop.Value;
        set => AppSettings.AlwaysOnTop.Value = value;
    }

    /// <summary>Draft name inside the playlist rename dialog.</summary>
    public static string RenamePlaylistValue { get; set; } = string.Empty;

    /// <summary>Active non-destructive view sort key applied to <see cref="IndexedTracks"/>.</summary>
    public static string ActiveTrackSortKey { get; set; } = string.Empty;

    /// <summary>Track currently targeted by the Culture &amp; Inspector panel.</summary>
    public static TrackItem? InspectedTrack { get; set; }

    /// <summary>Cached GUID tag diagnostics for <see cref="InspectedTrack"/>.</summary>
    public static TrackIdentityService.TrackGuidDiagnostics? InspectedGuidDiag { get; set; }

    /// <summary>Cached cover art data URI for <see cref="InspectedTrack"/>.</summary>
    public static string? InspectedCoverDataUri { get; set; }

    /// <summary>Cached cover art object for <see cref="InspectedTrack"/>.</summary>
    public static TrackCoverArt? InspectedCoverArt { get; set; }

    /// <summary>Cached formatted file size, duration, and bitrate line for <see cref="InspectedTrack"/>.</summary>
    public static string InspectedFileSummary { get; set; } = string.Empty;

    /// <summary>Current query inside the Command Palette window.</summary>
    public static string CommandPaletteQuery { get; set; } = string.Empty;

    /// <summary>Selected row index inside the Command Palette window.</summary>
    public static int PaletteSelectedIndex { get; set; }

    /// <summary>Draft name for saving a custom layout preset.</summary>
    public static string NewPresetName { get; set; } = string.Empty;

    /// <summary>Draft note/tag text inside the track note dialog.</summary>
    public static string NoteEditValue { get; set; } = string.Empty;

    /// <summary>Draft title text inside the track metadata edit dialog.</summary>
    public static string MetaEditTitle { get; set; } = string.Empty;

    /// <summary>Draft artist text inside the track metadata edit dialog.</summary>
    public static string MetaEditArtist { get; set; } = string.Empty;

    /// <summary>Draft label inside the named bookmark dialog.</summary>
    public static string NamedBookmarkLabel { get; set; } = string.Empty;

    /// <summary>Synchronized sample-drawer toggle shared between <c>TrackerPanel</c> and its context menu.</summary>
    public static bool ShowTrackerSamples { get; set; }

    /// <summary>Whether Windows file-type shell integration is currently registered.</summary>
    public static bool IsShellIntegrated { get; set; }

    /// <summary>Formatted disk footprint label of cached media renders and waveforms.</summary>
    public static string CacheSizeLabel { get; set; } = "0 KB";

    /// <summary>Available MIDI SoundFont filenames found on disk.</summary>
    public static string[] AvailableSoundFonts => MidiSynthStream.GetAvailableSoundFonts();

    /// <summary>Enumerated audio output devices shown inside Settings.</summary>
    public static List<AudioEngine.AudioDeviceOption> AvailableOutputDevices { get; set; } = [];

    /// <summary>Current filtered track list reflecting query, category, rating, missing, and sort state.</summary>
    public static List<TrackItem> FilteredTracks { get; private set; } = [];

    /// <summary>Current filtered tracks paired with their original playlist indices.</summary>
    public static List<IndexedTrack> IndexedTracks { get; private set; } = [];

    /// <summary>Current active toast banner message, or <see langword="null"/> when hidden.</summary>
    public static string? ToastMessage { get; private set; }

    /// <summary>Count of panels currently hidden by Focus Mode, or 0 when inactive.</summary>
    public static int FocusHiddenPanelCount => _focusHiddenPanels?.Count ?? 0;

    /// <summary>Active category filter applied to the Tracks table.</summary>
    public static AudioFormatCategory? ActiveCategoryFilter => PlaylistService.ActiveCategoryFilter;

    /// <summary>Whether only missing tracks are displayed.</summary>
    public static bool OnlyMissingFilter => PlaylistService.OnlyMissingFilter;

    /// <summary>Whether only 4+ star tracks are displayed.</summary>
    public static bool OnlyHighRatedFilter => PlaylistService.OnlyHighRatedFilter;

    /// <summary>Whether any structured filter chip is currently active.</summary>
    public static bool HasActiveTrackFilter => ActiveCategoryFilter is not null || OnlyMissingFilter || OnlyHighRatedFilter;

    /// <summary>Short badge label describing the active structured track filter.</summary>
    public static string ActiveTrackFilterLabel =>
        OnlyMissingFilter ? "Eksik" : (OnlyHighRatedFilter ? "★4+" : (ActiveCategoryFilter is { } c ? GetCategoryShortName(c) : string.Empty));

    /// <summary>Cached formatted total duration for <see cref="FilteredTracks"/>.</summary>
    public static string FilteredDurationText => _cachedFilteredDurationText;

    /// <summary>Cached summary tooltip for the Tracks window header badge.</summary>
    public static string FilteredHeaderTooltip => _cachedFilteredHeaderTooltip;

    /// <summary>Registers the Blazor stage UI dispatcher used by background callbacks.</summary>
    /// <param name="dispatcher">Component <c>InvokeAsync</c> delegate.</param>
    public static void RegisterUiDispatcher(Func<Action, Task> dispatcher) => _uiDispatcher = dispatcher;

    /// <summary>Unregisters the active Blazor stage UI dispatcher and cancels any pending toast timer.</summary>
    /// <param name="dispatcher">Previously registered delegate to avoid clearing a newer mount.</param>
    public static void UnregisterUiDispatcher(Func<Action, Task> dispatcher)
    {
        if (ReferenceEquals(_uiDispatcher, dispatcher))
            _uiDispatcher = null;

        CancellationTokenSource? oldToast = Interlocked.Exchange(ref _toastCts, null);
        try { oldToast?.Cancel(); } catch (ObjectDisposedException) { }
        oldToast?.Dispose();
    }

    /// <summary>Marshals <paramref name="action"/> onto the Blazor UI thread when the stage is mounted.</summary>
    /// <param name="action">UI update delegate.</param>
    public static void SafeUiInvoke(Action action)
    {
        Func<Action, Task>? dispatcher = _uiDispatcher;
        if (dispatcher is null)
            return;

        _ = dispatcher(() =>
        {
            if (_uiDispatcher is null)
                return;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Log($"Studio stage UI update failed: {ex.Message}", isRun: IsLogEnabled);
            }
        });
    }

    /// <summary>Raises <see cref="StageStateChanged"/> to refresh the stage shell when structural state changes.</summary>
    public static void NotifyStageStateChanged()
    {
        try { StageStateChanged?.Invoke(); }
        catch (Exception ex) { Log($"StageStateChanged subscriber failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    /// <summary>Raises <see cref="InspectedTrackChanged"/> so <c>CulturePanel</c> refreshes without re-rendering <c>Home</c>.</summary>
    public static void NotifyInspectedTrackChanged()
    {
        try { InspectedTrackChanged?.Invoke(); }
        catch (Exception ex) { Log($"InspectedTrackChanged subscriber failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    /// <summary>Requests focusing and selecting the Tracks panel search box.</summary>
    public static void RequestFocusTracksSearch()
    {
        try { FocusTracksSearchRequested?.Invoke(); }
        catch (Exception ex) { Log($"FocusTracksSearchRequested failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    /// <summary>Requests scrolling the Tracks virtual list to center <paramref name="rowIndex"/>.</summary>
    /// <param name="rowIndex">Zero-based row index in <see cref="IndexedTracks"/>.</param>
    public static void RequestScrollTracksToIndex(int rowIndex)
    {
        try { ScrollTracksToIndexRequested?.Invoke(rowIndex); }
        catch (Exception ex) { Log($"ScrollTracksToIndexRequested failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    /// <summary>Displays a transient toast message for 2.4 seconds without re-rendering unrelated panels.</summary>
    /// <param name="message">Localized toast notification text.</param>
    public static void ShowToast(string message)
    {
        ToastMessage = message;
        ToastStateChanged?.Invoke();

        CancellationTokenSource nextCts = new();
        CancellationTokenSource? prev = Interlocked.Exchange(ref _toastCts, nextCts);
        try { prev?.Cancel(); } catch (ObjectDisposedException) { }
        prev?.Dispose();

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2400, nextCts.Token);
                SafeUiInvoke(() =>
                {
                    if (ReferenceEquals(_toastCts, nextCts))
                    {
                        ToastMessage = null;
                        ToastStateChanged?.Invoke();
                    }
                });
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Log($"Toast auto-hide failed: {ex.Message}", isRun: IsLogEnabled);
            }
        });
    }

    /// <summary>Runs a user-triggered asynchronous action inside <see cref="ExceptionBoundary"/> and reports recoverable errors through <see cref="DialogWindowState"/>.</summary>
    /// <param name="operationName">Stable operation identifier for logging and retry keys.</param>
    /// <param name="action">Asynchronous operation body.</param>
    /// <param name="targetPath">Optional affected file or directory path for Explorer reveal.</param>
    /// <returns>Completed task once the operation finishes or reports its error.</returns>
    public static async Task RunUiBoundaryAsync(string operationName, Func<Task> action, string? targetPath = null)
    {
        OperationResult<bool> result = await RunSafelyAsync(async _ =>
        {
            await action();
        }, operationName: operationName);

        if (!result.Succeeded && result.Status != OperationStatus.Canceled)
        {
            DialogWindowState.ReportOperationError(new OperationErrorReport(
                ErrorKey: $"ui-op:{operationName}",
                Title: Strings.ErrorDialogDefaultTitle,
                UserMessage: string.Format(Strings.ErrorUiOperationFailedFormat, operationName),
                TargetPath: targetPath,
                TechnicalDetail: result.Error?.ToString(),
                RetryAction: () => RunUiBoundaryAsync(operationName, action, targetPath)));
        }
    }

    /// <summary>Converts text to uppercase using Turkish casing when Turkish UI is active.</summary>
    /// <param name="text">Input caption.</param>
    /// <returns>Culture-appropriate uppercase string.</returns>
    public static string ToHeaderUpper(string text) =>
        text.ToUpper(LocManager.Current == "tr" ? TurkishCulture : CultureInfo.InvariantCulture);

    /// <summary>Returns minimum resizable dimensions for the given panel identifier.</summary>
    /// <param name="id">Panel identifier constant from <see cref="LayoutService"/>.</param>
    /// <returns>Minimum width and height tuple in pixels.</returns>
    public static (int MinWidth, int MinHeight) GetPanelMinSize(string id) => id switch
    {
        LayoutService.PanelPlayer => (460, 215),
        LayoutService.PanelPlaylists => (230, 180),
        LayoutService.PanelTracks => (420, 200),
        LayoutService.PanelTracker => (420, 200),
        LayoutService.PanelEq => (380, 195),
        LayoutService.PanelCulture => (460, 300),
        LayoutService.PanelChipLab => (440, 280),
        LayoutService.PanelSettings => (400, 280),
        LayoutService.PanelNotes => (340, 220),
        LayoutService.PanelDialog => (340, 175),
        _ => (380, 240)
    };

    /// <summary>Returns initial window stacking order for a panel identifier.</summary>
    /// <param name="id">Panel identifier.</param>
    /// <param name="orderIndex">Fallback index in the open panel list.</param>
    /// <returns>Initial CSS z-index value.</returns>
    public static int GetInitialWindowZ(string id, int orderIndex) => id switch
    {
        LayoutService.PanelDialog => 140,
        LayoutService.PanelPalette => 95,
        LayoutService.PanelPlayer => 50,
        _ => 35 + orderIndex
    };

    /// <summary>Returns the localized header title for a studio panel window.</summary>
    /// <param name="id">Panel identifier.</param>
    /// <returns>Localized panel title string.</returns>
    public static string GetPanelTitle(string id) => id switch
    {
        LayoutService.PanelPlayer => "MYCOOLPLAYER",
        LayoutService.PanelPlaylists => Strings.PanelPlaylistsTitle,
        LayoutService.PanelTracks => Strings.PanelTracksTitle,
        LayoutService.PanelTracker => Strings.PanelTrackerTitle,
        LayoutService.PanelEq => Strings.PanelEqTitle,
        LayoutService.PanelCulture => Strings.PanelCultureTitle,
        LayoutService.PanelChipLab => Strings.PanelChipLabTitle,
        LayoutService.PanelSettings => Strings.PanelSettingsTitle,
        LayoutService.PanelLibraryStats => ToHeaderUpper(Strings.LibraryOverviewTitle),
        LayoutService.PanelPlaylistStats => ToHeaderUpper(DialogWindowState.StatsPlaylist?.Name ?? Strings.PanelPlaylistsTitle),
        LayoutService.PanelHistory => Strings.PanelHistoryTitle,
        LayoutService.PanelQueue => Strings.EphemeralUpNextTab,
        LayoutService.PanelVideo => Strings.PanelVideoTitle,
        LayoutService.PanelButtonFactory => Strings.PanelButtonFactoryTitle,
        LayoutService.PanelPalette => Strings.PanelPaletteTitle,
        LayoutService.PanelShortcuts => ToHeaderUpper(Strings.ShortcutsTitle),
        LayoutService.PanelNotes => Strings.PanelNotesTitle,
        LayoutService.PanelDialog => DialogWindowState.ActiveDialog switch
        {
            CompactDialogKind.MissingTrackRepair => ToHeaderUpper(Strings.MissingTrackTitle),
            CompactDialogKind.OperationError => ToHeaderUpper(DialogWindowState.ActiveError?.Title ?? Strings.ErrorDialogDefaultTitle),
            CompactDialogKind.RenamePlaylist => ToHeaderUpper(Strings.RenamePlaylistTitle),
            CompactDialogKind.TrackNote => ToHeaderUpper(Strings.NotesTagsTitle),
            CompactDialogKind.TrackMetadata => ToHeaderUpper(Strings.EditTitleArtistTitle),
            CompactDialogKind.NamedBookmark => Strings.DialogNamedBookmarkHeader,
            CompactDialogKind.ConfirmDestructive => ToHeaderUpper(string.IsNullOrWhiteSpace(DialogWindowState.ConfirmTitle) ? Strings.ConfirmDestructiveDefaultTitle : DialogWindowState.ConfirmTitle),
            CompactDialogKind.SaveEphemeralPlaylist => ToHeaderUpper(Strings.SaveEphemeralDialogTitle),
            CompactDialogKind.HotkeyCapture => ToHeaderUpper(Strings.HotkeyCaptureDialogTitle),
            _ => "DIALOG"
        },
        _ => ToHeaderUpper(id)
    };

    /// <summary>Returns the SVG icon markup displayed inside a panel window header.</summary>
    /// <param name="id">Panel identifier.</param>
    /// <returns>SVG markup string.</returns>
    public static MarkupString GetPanelIcon(string id) => id switch
    {
        LayoutService.PanelPlayer => AppIcons.Bolt(13),
        LayoutService.PanelPlaylists => AppIcons.ListMusic(13),
        LayoutService.PanelTracks => AppIcons.Music(13),
        LayoutService.PanelTracker => AppIcons.Tracker(13),
        LayoutService.PanelEq => AppIcons.Equalizer(13),
        LayoutService.PanelCulture => AppIcons.Culture(13),
        LayoutService.PanelChipLab => AppIcons.ChipLab(13),
        LayoutService.PanelSettings => AppIcons.Settings(13),
        LayoutService.PanelLibraryStats => AppIcons.ListMusic(13),
        LayoutService.PanelPlaylistStats => AppIcons.ListMusic(13),
        LayoutService.PanelHistory => AppIcons.Music(13),
        LayoutService.PanelQueue => AppIcons.ListMusic(13),
        LayoutService.PanelVideo => new MarkupString(@"<svg width=""13"" height=""13"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""1.85"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true""><rect x=""2"" y=""4"" width=""20"" height=""16"" rx=""2""/><polygon points=""10,9 16,12 10,15""/></svg>"),
        LayoutService.PanelButtonFactory => new MarkupString(@"<svg width=""13"" height=""13"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""1.85"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true""><rect x=""3"" y=""3"" width=""18"" height=""18"" rx=""3""/><line x1=""12"" y1=""8"" x2=""12"" y2=""16""/><line x1=""8"" y1=""12"" x2=""16"" y2=""12""/></svg>"),
        LayoutService.PanelPalette => AppIcons.Bolt(13),
        LayoutService.PanelShortcuts => AppIcons.Bolt(13),
        LayoutService.PanelNotes => AppIcons.Notes(13),
        LayoutService.PanelDialog => AppIcons.Edit(13),
        _ => AppIcons.Bolt(13)
    };

    /// <summary>Returns whether the specified studio panel window is currently open.</summary>
    /// <param name="panelId">Panel identifier.</param>
    /// <returns><see langword="true"/> when open.</returns>
    public static bool IsWindowOpen(string panelId) =>
        WindowHostBridge.IsPanelWindowOpen?.Invoke(panelId) ?? LayoutService.IsPanelOpen(panelId);

    /// <summary>Dismisses any open context menu and opens <paramref name="panelId"/>.</summary>
    /// <param name="panelId">Panel identifier.</param>
    public static void OpenPanel(string panelId)
    {
        StudioContextMenuService.DismissIfOpen();
        WindowHostBridge.OpenPanelWindow?.Invoke(panelId);
    }

    /// <summary>Dismisses any open context menu and closes <paramref name="panelId"/>.</summary>
    /// <param name="panelId">Panel identifier.</param>
    public static void ClosePanelWindow(string panelId)
    {
        StudioContextMenuService.DismissIfOpen();
        WindowHostBridge.ClosePanelWindow?.Invoke(panelId);
    }

    /// <summary>Toggles visibility of <paramref name="panelId"/>.</summary>
    /// <param name="panelId">Panel identifier.</param>
    public static void ToggleWindow(string panelId) => WindowHostBridge.TogglePanelWindow?.Invoke(panelId);

    /// <summary>Closes an ephemeral window if open; otherwise invokes <paramref name="openAction"/>.</summary>
    /// <param name="panelId">Ephemeral panel identifier.</param>
    /// <param name="openAction">Delegate that configures and opens the panel.</param>
    public static void ToggleEphemeralWindow(string panelId, Action openAction)
    {
        if (IsWindowOpen(panelId))
            ClosePanelWindow(panelId);
        else
            openAction();
    }

    /// <summary>Opens the History window.</summary>
    public static void OpenHistoryWindow() => DialogWindowState.OpenHistory();

    /// <summary>Activates the in-RAM Up Next playlist inside the Tracks window.</summary>
    public static void OpenQueueWindow()
    {
        PlaylistService.ActivateUpNextPlaylist();
        LayoutService.SetPanelOpen(LayoutService.PanelTracks, true);
        WindowHostBridge.OpenPanelWindow?.Invoke(LayoutService.PanelTracks);
    }

    /// <summary>Opens the Keyboard Shortcuts window.</summary>
    public static void OpenShortcutsWindow() => DialogWindowState.OpenShortcuts();

    /// <summary>Opens the Playlist Statistics window for <paramref name="pl"/>.</summary>
    /// <param name="pl">Playlist to summarize.</param>
    public static void OpenPlaylistStatsModal(PlaylistDocument pl) => DialogWindowState.OpenPlaylistStats(pl);

    /// <summary>Opens the Library Overview window.</summary>
    public static void OpenLibraryOverviewModal() => DialogWindowState.OpenLibraryStats();

    /// <summary>Opens the unified Culture &amp; Inspector window focused on <paramref name="track"/>.</summary>
    /// <param name="track">Track to inspect.</param>
    public static void OpenTrackInspector(TrackItem track) => DialogWindowState.OpenTrackInspector(track);

    /// <summary>Closes the unified Culture &amp; Inspector window.</summary>
    public static void CloseTrackInspector() => WindowHostBridge.ClosePanelWindow?.Invoke(LayoutService.PanelCulture);

    /// <summary>Minimizes all studio windows.</summary>
    public static void MinimizeAllWindows() => WindowHostBridge.MinimizeAllWindows?.Invoke();

    /// <summary>Toggles compact single-bar Shade Mode on the Player deck.</summary>
    public static void TogglePlayerShadeMode() => WindowHostBridge.TogglePlayerShadeMode?.Invoke();

    /// <summary>Returns <see langword="true"/> when <paramref name="panelId"/> is maximized across the desktop work area.</summary>
    /// <param name="panelId">Target studio panel identifier.</param>
    public static bool IsPanelMaximized(string panelId) => WindowHostBridge.IsPanelMaximized(LayoutService.NormalizePanelId(panelId));

    /// <summary>Toggles work-area maximize/restore state on <paramref name="panelId"/> while preserving its saved floating bounds.</summary>
    /// <param name="panelId">Target studio panel identifier (such as <see cref="LayoutService.PanelVideo"/>).</param>
    public static void TogglePanelMaximize(string panelId)
    {
        string norm = LayoutService.NormalizePanelId(panelId);
        bool next = !WindowHostBridge.IsPanelMaximized(norm);
        WindowHostBridge.SetPanelMaximized(norm, next);
        WindowHostBridge.RequestSyncStageLayout(norm);
        WindowHostBridge.RequestBringPanelToFront(norm);
        NotifyStageStateChanged();
    }

    /// <summary>Restores the default studio window layout.</summary>
    public static void ArrangeWindows()
    {
        WindowHostBridge.ClearAllMaximizedPanels();
        WindowHostBridge.ArrangeDefaultWindows?.Invoke();
        ShowToast(Strings.ToastWindowsArranged);
    }

    /// <summary>Resets all customizable toolbar zones to their defaults after user confirmation.</summary>
    public static void ResetToolbarZones()
    {
        DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmResetLayoutTitle,
            Strings.ConfirmResetLayoutMessage,
            static () =>
            {
                LayoutService.ResetZonesToDefault();
                ShowToast(Strings.ToastButtonsReset);
            });
    }

    /// <summary>Toggles toolbar customization edit mode.</summary>
    public static void ToggleCustomizeMode()
    {
        LayoutService.SetCustomizeMode(!LayoutService.CustomizeMode);
        ShowToast(LayoutService.CustomizeMode ? Strings.ToastCustomizeModeOn : Strings.ToastCustomizeModeOff);
    }

    /// <summary>Toggles default drag mode between Move and Clone.</summary>
    public static void ToggleCloneDragMode()
    {
        LayoutService.SetCloneDragMode(!LayoutService.CloneDragMode);
        ShowToast(LayoutService.CloneDragMode ? Strings.ToastDragModeCopy : Strings.ToastDragModeMove);
    }

    /// <summary>Toggles always-on-top behavior across all desktop windows.</summary>
    public static void ToggleAlwaysOnTop()
    {
        bool next = !IsAlwaysOnTop;
        IsAlwaysOnTop = next;
        ApplicationServices.SaveSettings();
        WindowHostBridge.SetAlwaysOnTopAll?.Invoke(next);
        MainEvents.Trigger("OnAppStateSynced");
        Log($"AlwaysOnTop toggled; enabled={next}", isRun: IsLogEnabled);
        ShowToast(next ? Strings.ToastAlwaysOnTopOn : Strings.ToastAlwaysOnTopOff);
    }

    /// <summary>Hides or restores all non-Player secondary panels in Focus Mode.</summary>
    public static void ToggleFocusMode()
    {
        if (_focusHiddenPanels is { Count: > 0 } saved)
        {
            _focusHiddenPanels = null;
            foreach (string pid in saved)
                WindowHostBridge.OpenPanelWindow?.Invoke(pid);
            string[] restoredEntries = saved.Select(static id => $"focusRestoredPanel={id}\n").ToArray();
            Log(restoredEntries, isRun: IsLogEnabled);
            Log($"Focus mode disabled; restoredPanelCount={saved.Count}", isRun: IsLogEnabled);
            ShowToast(string.Format(Strings.ToastFocusModeOffFormat, saved.Count));
            return;
        }

        List<string> openSecondary = (WindowHostBridge.GetOpenWindowsInfo?.Invoke() ?? [])
            .Select(static w => w.PanelId)
            .Where(static id => !string.Equals(id, LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase) && !LayoutService.IsEphemeralPanel(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (openSecondary.Count == 0)
        {
            Log("Focus mode toggle skipped; no open secondary panels to hide.", isRun: IsLogEnabled);
            ShowToast(Strings.ToastNoSecondaryPanelsToHide);
            return;
        }

        _focusHiddenPanels = openSecondary;
        foreach (string pid in openSecondary)
            WindowHostBridge.ClosePanelWindow?.Invoke(pid);
        string[] hiddenEntries = openSecondary.Select(static id => $"focusHiddenPanel={id}\n").ToArray();
        Log(hiddenEntries, isRun: IsLogEnabled);
        Log($"Focus mode enabled; hiddenPanelCount={openSecondary.Count}", isRun: IsLogEnabled);
        ShowToast(string.Format(Strings.ToastFocusModeOnFormat, openSecondary.Count));
    }

    /// <summary>Returns the currently inspected track, falling back to the playing or selected track.</summary>
    /// <returns>Target track item, or <see langword="null"/> when empty.</returns>
    public static TrackItem? ResolveInspectedOrCurrentTrack() =>
        InspectedTrack ?? DialogWindowState.InspectedTrack ?? AudioEngine.CurrentTrack ?? SelectedTrack;

    /// <summary>Returns a short localized label for an audio format category.</summary>
    /// <param name="cat">Audio format category.</param>
    /// <returns>Short localized category label.</returns>
    public static string GetCategoryShortName(AudioFormatCategory cat) => cat switch
    {
        AudioFormatCategory.Keygen => "Keygen",
        AudioFormatCategory.Console => Strings.CatShortConsole,
        AudioFormatCategory.Exotic => Strings.CatShortExotic,
        AudioFormatCategory.Telecom => "Codec2",
        AudioFormatCategory.Midi => "MIDI",
        AudioFormatCategory.Lossless => Strings.CatShortLossless,
        _ => Strings.CatShortDigital
    };

    /// <summary>Formats a byte count into B, KB, or MB units.</summary>
    /// <param name="bytes">File or folder byte size.</param>
    /// <returns>Formatted size string.</returns>
    public static string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }

    /// <summary>Formats the live streaming-ingest header badge text.</summary>
    /// <param name="prog">Current streaming ingest progress snapshot.</param>
    /// <returns>Formatted badge string.</returns>
    public static string FormatStreamingBadgeText(StreamingIngestProgress prog) =>
        string.Format(Strings.StreamingBadgeAddedFormat, prog.AddedCount);

    /// <summary>Formats the live bulk operation progress badge text for the Tracks header.</summary>
    /// <param name="bulk">Current bulk operation snapshot.</param>
    /// <returns>Formatted progress badge string.</returns>
    public static string FormatBulkBadgeText(BulkOperationProgress bulk) =>
        bulk.TotalCount > 0
            ? $"⚡ {bulk.Label} {bulk.ProcessedCount}/{bulk.TotalCount}"
            : $"⚡ {bulk.Label} {bulk.ProcessedCount}";

    /// <summary>Formats the compact bulk operation badge text for the Playlists header.</summary>
    /// <param name="bulk">Current bulk operation snapshot.</summary>
    /// <returns>Compact progress badge string.</returns>
    public static string FormatBulkBadgeCompactText(BulkOperationProgress bulk) =>
        bulk.TotalCount > 0
            ? $"{bulk.ProcessedCount}/{bulk.TotalCount} ×"
            : $"{bulk.ProcessedCount} ×";

    /// <summary>Cancels the currently active bulk playlist or ingest operation from the UI header chip.</summary>
    public static void CancelActiveBulkOperationFromUi()
    {
        if (PlaylistService.CancelActiveBulkOperation())
            ShowToast(Strings.BulkOperationCanceledToast);
    }

    /// <summary>Recomputes filtered and non-destructively sorted track lists when cache keys change.</summary>
    /// <param name="force">True to bypass the cache key comparison.</param>
    public static void RefreshFilteredTracks(bool force = false)
    {
        PlaylistDocument? active = ActivePlaylist;
        if (active is null)
        {
            _lastFilterCacheKey = default;
            FilteredTracks = [];
            IndexedTracks = [];
            _cachedFilteredDurationText = string.Empty;
            _cachedFilteredHeaderTooltip = string.Empty;
            return;
        }

        string q = SearchQuery.Trim();
        var cacheKey = (active.Id, active.Revision, q, ActiveCategoryFilter, OnlyMissingFilter, OnlyHighRatedFilter, ActiveTrackSortKey);
        if (!force && _lastFilterCacheKey == cacheKey)
            return;
        _lastFilterCacheKey = cacheKey;

        TrackItem[] sourceSnapshot = active.GetTracksSnapshot();
        var compiled = TrackSearchService.CompileQuery(q);
        List<IndexedTrack> indexed = new(sourceSnapshot.Length);
        List<TrackItem> filtered = new(sourceSnapshot.Length);

        double totalSec = 0;
        int guidCnt = 0;
        int ratedCnt = 0;

        for (int i = 0; i < sourceSnapshot.Length; i++)
        {
            TrackItem t = sourceSnapshot[i];
            if (OnlyMissingFilter && !t.IsMissing) continue;
            if (OnlyHighRatedFilter && t.Rating < 4) continue;
            if (ActiveCategoryFilter is { } cat && t.Category != cat) continue;
            if (!compiled.IsEmpty && !compiled.Matches(t))
                continue;

            filtered.Add(t);
            indexed.Add(new IndexedTrack(i, t));
            if (t.DurationSeconds > 0) totalSec += t.DurationSeconds;
            if (!string.IsNullOrWhiteSpace(t.TrackGuid)) guidCnt++;
            if (t.Rating >= 4) ratedCnt++;
        }

        if (!string.IsNullOrEmpty(ActiveTrackSortKey) && indexed.Count > 1)
        {
            Comparison<IndexedTrack>? cmp = ActiveTrackSortKey switch
            {
                "trackNo-asc" => static (a, b) => CompareTrackNumber(a.Track.TrackNumber, b.Track.TrackNumber, asc: true),
                "trackNo-desc" => static (a, b) => CompareTrackNumber(a.Track.TrackNumber, b.Track.TrackNumber, asc: false),
                "title-asc" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Track.DisplayTitle, b.Track.DisplayTitle),
                "title-desc" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(b.Track.DisplayTitle, a.Track.DisplayTitle),
                "artist" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Track.Artist, b.Track.Artist),
                "artist-desc" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(b.Track.Artist, a.Track.Artist),
                "album-asc" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Track.Album, b.Track.Album),
                "album-desc" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(b.Track.Album, a.Track.Album),
                "folder" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Track.FolderName, b.Track.FolderName),
                "folder-desc" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(b.Track.FolderName, a.Track.FolderName),
                "year-desc" => static (a, b) => b.Track.Year.CompareTo(a.Track.Year),
                "year-asc" => static (a, b) => CompareTrackNumber(a.Track.Year, b.Track.Year, asc: true),
                "added-desc" or "date-desc" => static (a, b) => b.Track.AddedUtc.CompareTo(a.Track.AddedUtc),
                "added-asc" or "date-asc" => static (a, b) => a.Track.AddedUtc.CompareTo(b.Track.AddedUtc),
                "duration" => static (a, b) => b.Track.DurationSeconds.CompareTo(a.Track.DurationSeconds),
                "duration-asc" => static (a, b) => a.Track.DurationSeconds.CompareTo(b.Track.DurationSeconds),
                "format" => static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Track.FormatBadge, b.Track.FormatBadge),
                "format-desc" => static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(b.Track.FormatBadge, a.Track.FormatBadge),
                "category" => static (a, b) => a.Track.Category.CompareTo(b.Track.Category),
                "category-desc" => static (a, b) => b.Track.Category.CompareTo(a.Track.Category),
                "bitrate-desc" => static (a, b) => b.Track.BitrateKbps.CompareTo(a.Track.BitrateKbps),
                "bitrate-asc" => static (a, b) => a.Track.BitrateKbps.CompareTo(b.Track.BitrateKbps),
                "size-desc" => static (a, b) => b.Track.FileSizeBytes.CompareTo(a.Track.FileSizeBytes),
                "size-asc" => static (a, b) => a.Track.FileSizeBytes.CompareTo(b.Track.FileSizeBytes),
                "plays" => static (a, b) => b.Track.PlayCount.CompareTo(a.Track.PlayCount),
                "plays-asc" => static (a, b) => a.Track.PlayCount.CompareTo(b.Track.PlayCount),
                "rating" => static (a, b) => b.Track.Rating.CompareTo(a.Track.Rating),
                "rating-asc" => static (a, b) => a.Track.Rating.CompareTo(b.Track.Rating),
                _ => null
            };
            if (cmp is not null)
            {
                indexed.Sort(cmp);
                filtered = new List<TrackItem>(indexed.Count);
                for (int i = 0; i < indexed.Count; i++)
                    filtered.Add(indexed[i].Track);
            }
        }

        FilteredTracks = filtered;
        IndexedTracks = indexed;
        _cachedFilteredDurationText = totalSec >= 1.0 ? TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec)) : string.Empty;
        string durPart = string.IsNullOrEmpty(_cachedFilteredDurationText) ? string.Empty : $" · {_cachedFilteredDurationText}";
        string ratePart = ratedCnt > 0 ? $" · ★4+: {ratedCnt}" : string.Empty;
        _cachedFilteredHeaderTooltip = string.Format(Strings.FilteredHeaderStatsTooltipFormat, filtered.Count, durPart, guidCnt, ratePart);
    }

    static int CompareTrackNumber(int a, int b, bool asc)
    {
        if (a <= 0 && b <= 0) return 0;
        if (a <= 0) return 1;
        if (b <= 0) return -1;
        return asc ? a.CompareTo(b) : b.CompareTo(a);
    }

    /// <summary>Synchronizes dialog form drafts and inspected track details when <see cref="DialogWindowState.Revision"/> advances.</summary>
    public static void SyncDialogState()
    {
        if (_syncedDialogRevision == DialogWindowState.Revision)
            return;
        _syncedDialogRevision = DialogWindowState.Revision;

        TrackItem? target = DialogWindowState.InspectedTrack ?? AudioEngine.CurrentTrack ?? SelectedTrack;
        if (target is not null)
            LoadInspectedTrackDetails(target);
        else
            ClearInspectedTrackDetails();

        if (IsWindowOpen(LayoutService.PanelPalette))
        {
            CommandPaletteQuery = string.Empty;
            PaletteSelectedIndex = 0;
            PendingInputFocusRequested?.Invoke();
        }

        if (DialogWindowState.ActiveDialog != CompactDialogKind.None)
        {
            RenamePlaylistValue = string.Empty;
            NoteEditValue = string.Empty;
            MetaEditTitle = string.Empty;
            MetaEditArtist = string.Empty;
            NamedBookmarkLabel = string.Empty;
            switch (DialogWindowState.ActiveDialog)
            {
                case CompactDialogKind.RenamePlaylist:
                case CompactDialogKind.SaveEphemeralPlaylist:
                    RenamePlaylistValue = DialogWindowState.PrimaryInputText;
                    PendingInputFocusRequested?.Invoke();
                    break;
                case CompactDialogKind.TrackNote:
                    NoteEditValue = DialogWindowState.PrimaryInputText;
                    PendingInputFocusRequested?.Invoke();
                    break;
                case CompactDialogKind.TrackMetadata:
                    MetaEditTitle = DialogWindowState.PrimaryInputText;
                    MetaEditArtist = DialogWindowState.SecondaryInputText;
                    PendingInputFocusRequested?.Invoke();
                    break;
                case CompactDialogKind.NamedBookmark:
                    NamedBookmarkLabel = DialogWindowState.PrimaryInputText;
                    PendingInputFocusRequested?.Invoke();
                    break;
            }
        }
    }

    /// <summary>Returns cached file summary text for <paramref name="track"/> without performing synchronous disk I/O.</summary>
    /// <param name="track">Target track item.</param>
    /// <returns>Formatted size, duration, and bitrate text.</returns>
    public static string GetInspectedFileSummarySafe(TrackItem? track)
    {
        if (track is null) return string.Empty;
        if (InspectedTrack is not null && string.Equals(InspectedTrack.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(InspectedFileSummary))
            return InspectedFileSummary;
        return BuildFastCachedFileSummary(track);
    }

    /// <summary>Formats cached file summary metadata from <paramref name="track"/> properties.</summary>
    /// <param name="track">Target track item.</param>
    /// <returns>Summary text.</returns>
    public static string BuildFastCachedFileSummary(TrackItem track)
    {
        if (track.IsMissing)
            return $"{Strings.StatusMissingWord} · {track.FormattedDuration}";
        long len = track.FileSizeBytes;
        int kbps = track.BitrateKbps > 0
            ? track.BitrateKbps
            : (len > 0 && track.DurationSeconds > 1 ? (int)Math.Round(len * 8.0 / track.DurationSeconds / 1000.0) : 0);
        string sizePart = len > 0 ? $"{FormatFileSize(len)} · " : string.Empty;
        string br = kbps > 0 ? $" · {kbps} kbps" : string.Empty;
        return $"{sizePart}{track.FormattedDuration}{br}";
    }

    /// <summary>Inspects the file on disk and builds a formatted summary line including file size and bitrate.</summary>
    /// <param name="track">Target track item.</param>
    /// <returns>Disk-verified file summary text.</returns>
    public static string BuildInspectedFileSummary(TrackItem track)
    {
        try
        {
            if (File.Exists(track.FilePath))
            {
                FileInfo fi = new(track.FilePath);
                long len = fi.Length;
                if (len > 0 && track.FileSizeBytes <= 0)
                    track.FileSizeBytes = len;
                int kbps = track.BitrateKbps > 0
                    ? track.BitrateKbps
                    : (track.DurationSeconds > 1 ? (int)Math.Round(len * 8.0 / track.DurationSeconds / 1000.0) : 0);
                string br = kbps > 0 ? $" · {kbps} kbps" : string.Empty;
                return $"{FormatFileSize(len)} · {track.FormattedDuration}{br}";
            }
        }
        catch (Exception ex)
        {
            Log($"BuildInspectedFileSummary failed for '{track.FilePath}': {ex.Message}", isRun: IsLogEnabled);
        }
        return $"{Strings.StatusMissingWord} · {track.FormattedDuration}";
    }

    /// <summary>Returns cached GUID diagnostics for <paramref name="targetTrack"/> and queues background verification when needed.</summary>
    /// <param name="targetTrack">Inspected track item.</param>
    /// <returns>Cached or provisional GUID diagnostics snapshot.</returns>
    public static TrackIdentityService.TrackGuidDiagnostics? GetInspectedGuidDiagnostics(TrackItem? targetTrack)
    {
        if (targetTrack is null || string.IsNullOrWhiteSpace(targetTrack.FilePath))
            return null;
        if (InspectedGuidDiag is not null && InspectedTrack is not null &&
            string.Equals(InspectedTrack.FilePath, targetTrack.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            return InspectedGuidDiag;
        }

        string targetPath = targetTrack.FilePath;
        if (!string.Equals(_probingGuidDiagPath, targetPath, StringComparison.OrdinalIgnoreCase))
        {
            _probingGuidDiagPath = targetPath;
            _ = Task.Run(() =>
            {
                TrackIdentityService.TrackGuidDiagnostics diag = TrackIdentityService.InspectFileGuidStatus(targetPath);
                SafeUiInvoke(() =>
                {
                    TrackItem? curTarget = ResolveInspectedOrCurrentTrack();
                    if (curTarget is not null && string.Equals(curTarget.FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        InspectedGuidDiag = diag;
                        NotifyInspectedTrackChanged();
                        NotifyStageStateChanged();
                    }
                });
            });
        }

        return new TrackIdentityService.TrackGuidDiagnostics(null, null, TrackIdentityService.TryGetIndexedGuid(targetPath));
    }

    /// <summary>Sets <paramref name="track"/> as the active inspected track and loads disk summary, GUID diagnostics, cover art, and modern metadata asynchronously.</summary>
    /// <param name="track">Track to inspect.</param>
    public static void LoadInspectedTrackDetails(TrackItem track)
    {
        InspectedTrack = track;
        InspectedFileSummary = BuildFastCachedFileSummary(track);
        InspectedCoverArt = TrackArtService.TryGetCached(track.FilePath, out bool artWasCached);
        InspectedCoverDataUri = InspectedCoverArt?.DataUri;

        string targetPath = track.FilePath;
        _ = Task.Run(async () =>
        {
            string diskSummary = BuildInspectedFileSummary(track);
            TrackIdentityService.TrackGuidDiagnostics diag = TrackIdentityService.InspectFileGuidStatus(targetPath);
            TrackCoverArt? art = artWasCached ? InspectedCoverArt : await TrackArtService.LoadArtAsync(targetPath).ConfigureAwait(false);
            SafeUiInvoke(() =>
            {
                if (InspectedTrack is not null && string.Equals(InspectedTrack.FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
                {
                    InspectedFileSummary = diskSummary;
                    InspectedGuidDiag = diag;
                    InspectedCoverArt = art;
                    InspectedCoverDataUri = art?.DataUri;
                    NotifyInspectedTrackChanged();
                    NotifyStageStateChanged();
                }
            });
        });

        bool isPlayingTrack = AudioEngine.CurrentTrack is not null &&
            string.Equals(AudioEngine.CurrentTrack.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase);
        if (!isPlayingTrack && ModernTrackMetadataProbe.TryGetCached(track.FilePath) is null)
            _ = ProbeInspectedTrackAsync(track.FilePath);

        NotifyInspectedTrackChanged();
    }

    /// <summary>Resets cached GUID probe state so the next lookup refreshes from disk for <paramref name="filePath"/>.</summary>
    /// <param name="filePath">Updated file path.</param>
    public static void RefreshInspectedGuidAsync(string filePath)
    {
        TrackItem? target = ResolveInspectedOrCurrentTrack();
        if (target is null || !string.Equals(target.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
            return;

        _probingGuidDiagPath = null;
        _ = Task.Run(() =>
        {
            TrackIdentityService.TrackGuidDiagnostics diag = TrackIdentityService.InspectFileGuidStatus(filePath);
            SafeUiInvoke(() =>
            {
                TrackItem? cur = ResolveInspectedOrCurrentTrack();
                if (cur is not null && string.Equals(cur.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
                {
                    InspectedGuidDiag = diag;
                    NotifyInspectedTrackChanged();
                    NotifyStageStateChanged();
                }
            });
        });
    }

    static async Task ProbeInspectedTrackAsync(string filePath)
    {
        ModernTrackMetadata? snap = await ModernTrackMetadataProbe.ProbeAsync(filePath).ConfigureAwait(false);
        if (snap is null)
            return;
        SafeUiInvoke(() =>
        {
            if (InspectedTrack is not null && string.Equals(InspectedTrack.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
                NotifyInspectedTrackChanged();
        });
    }

    /// <summary>Clears inspected track details and cached cover art.</summary>
    public static void ClearInspectedTrackDetails()
    {
        InspectedTrack = null;
        InspectedFileSummary = string.Empty;
        InspectedGuidDiag = null;
        InspectedCoverDataUri = null;
        InspectedCoverArt = null;
        NotifyInspectedTrackChanged();
    }

    /// <summary>Steps the inspected track backward or forward within <see cref="FilteredTracks"/>.</summary>
    /// <param name="delta">Signed step offset.</param>
    public static void StepInspectedTrack(int delta)
    {
        TrackItem? current = InspectedTrack ?? DialogWindowState.InspectedTrack;
        if (current is null || FilteredTracks.Count < 2)
            return;
        int curIdx = FilteredTracks.FindIndex(t => string.Equals(t.FilePath, current.FilePath, StringComparison.OrdinalIgnoreCase));
        int nextIdx = curIdx < 0 ? 0 : (curIdx + delta + FilteredTracks.Count) % FilteredTracks.Count;
        TrackItem next = FilteredTracks[nextIdx];
        DialogWindowState.SetInspectedTrack(next);
        LoadInspectedTrackDetails(next);
        NotifyStageStateChanged();
    }

    /// <summary>Selects and scrolls to the first or last row in <see cref="IndexedTracks"/>.</summary>
    /// <param name="top">True for the first row; false for the last row.</param>
    public static void SelectEdgeTrack(bool top)
    {
        if (IndexedTracks.Count == 0)
            return;
        int idx = top ? 0 : IndexedTracks.Count - 1;
        TrackItem target = IndexedTracks[idx].Track;
        PlaylistService.SetSelectedTrack(target);
        RequestScrollTracksToIndex(idx);
        ShowToast(string.Format(top ? Strings.ToastListTopFormat : Strings.ToastListBottomFormat, target.DisplayTitle));
    }

    /// <summary>Focuses and scrolls to the currently playing track across playlists if necessary.</summary>
    public static void ScrollToPlayingTrack()
    {
        TrackItem? cur = AudioEngine.CurrentTrack;
        if (cur is null)
        {
            ShowToast(Strings.NoTrackPlaying);
            return;
        }

        int idx = IndexedTracks.FindIndex(x => string.Equals(x.Track.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
        {
            PlaylistDocument? hostPl = PlaylistService.GetPlaylistsContaining(cur).FirstOrDefault();
            if (hostPl is not null)
            {
                PlaylistService.SetActivePlaylist(hostPl);
                PlaylistService.ClearTrackFilters();
                SearchQuery = string.Empty;
                RefreshFilteredTracks();
                idx = IndexedTracks.FindIndex(x => string.Equals(x.Track.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase));
            }
        }
        if (idx >= 0)
        {
            PlaylistService.SetSelectedTrack(IndexedTracks[idx].Track);
            RequestScrollTracksToIndex(idx);
            ShowToast(string.Format(Strings.ToastFocusedTrackFormat, cur.DisplayTitle));
        }
        else
        {
            ShowToast(Strings.ToastPlayingTrackNotInAnyPlaylist);
        }
    }

    /// <summary>Refreshes output devices, shell integration state, and cache disk usage off the UI thread.</summary>
    /// <returns>Background task completing after UI state updates.</returns>
    public static Task RefreshSettingsDiagnosticsAsync() =>
        Task.Run(() =>
        {
            List<AudioEngine.AudioDeviceOption> devices = AudioEngine.GetOutputDevices();
            bool shell = WindowsShellIntegrationService.IsRegistered();
            string cacheLabel = FormatFileSize(ComputeAppCacheMediaBytes());
            SafeUiInvoke(() =>
            {
                AvailableOutputDevices = devices;
                IsShellIntegrated = shell;
                CacheSizeLabel = cacheLabel;
                if (IsWindowOpen(LayoutService.PanelSettings))
                    NotifyStageStateChanged();
            });
        });

    /// <summary>Returns cached metadata for the last played track when available on disk.</summary>
    /// <returns>Resumable track tuple or <see langword="null"/>.</returns>
    public static (string Path, string Name, double PosSec)? GetResumableLastTrackInfo()
    {
        string path = AppSettings.LastTrackPath.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(path))
            return null;
        if (!string.Equals(_cachedResumableProbedPath, path, StringComparison.OrdinalIgnoreCase))
            _ = ProbeResumableLastTrackAsync();
        return _cachedResumableLastTrack;
    }

    /// <summary>Checks on a background thread whether the persisted last-played track file still exists.</summary>
    /// <returns>Completed task once the probe finishes.</returns>
    public static Task ProbeResumableLastTrackAsync()
    {
        string rawPath = AppSettings.LastTrackPath.Value ?? string.Empty;
        if (string.Equals(_cachedResumableProbedPath, rawPath, StringComparison.OrdinalIgnoreCase))
            return Task.CompletedTask;

        return Task.Run(() =>
        {
            (string Path, string Name, double PosSec)? resolved = !string.IsNullOrWhiteSpace(rawPath) && File.Exists(rawPath)
                ? (rawPath, Path.GetFileNameWithoutExtension(rawPath), AppSettings.LastTrackPositionSec.Value)
                : null;
            SafeUiInvoke(() =>
            {
                _cachedResumableProbedPath = rawPath;
                _cachedResumableLastTrack = resolved;
                NotifyStageStateChanged();
            });
        });
    }

    /// <summary>Computes total byte size of cached retro renders and waveforms under <see cref="AppPaths.AppCache"/>.</summary>
    /// <returns>Total byte count.</returns>
    public static long ComputeAppCacheMediaBytes()
    {
        long total = 0;
        foreach (string sub in new[] { "RetroRenderCache", "Waveforms" })
        {
            string dir = Path.Combine(AppPaths.AppCache, sub);
            if (!Directory.Exists(dir)) continue;
            try
            {
                foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(f).Length; }
                    catch (Exception ex) { Log($"Cache file size read skipped for '{Path.GetFileName(f)}': {ex.Message}", isRun: IsLogEnabled); }
                }
            }
            catch (Exception ex)
            {
                Log($"Cache folder scan failed for '{dir}': {ex.Message}", isRun: IsLogEnabled);
            }
        }
        return total;
    }
}
