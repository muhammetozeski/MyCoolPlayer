using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;
using MyCoolPlayer.MainProject.Services.Culture;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using MyCoolPlayer.MainProject.UI.Elements.Studio;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Studio;

/// <summary>Cached player format passport pill and Chip Lab channel badge snapshot.</summary>
/// <param name="PassportLabel">Short format/bitrate/year pill text.</param>
/// <param name="ChipBadgeLabel">Short channel count or LAB badge text.</param>
public sealed record PlayerPassportState(string? PassportLabel, string? ChipBadgeLabel);

/// <summary>
/// Owns transport, seeking, A-B looping, volume/DIM, playback speed, sleep timer, 10-band EQ, visualizer
/// configuration, tracker/chip hardware actions, toolbar action dispatch, passport/culture model building,
/// settings/theme/font helpers, and Windows taskbar/SMTC synchronization.
/// </summary>
public static class StudioAudioController
{
    const bool IsLogEnabled = true;
    const double SlowCultureRefreshWarningMs = 40.0;
    const int DefaultPcmBytesPerSecond = 48000 * 2 * 2;

    static string _playerPassportCacheKey = string.Empty;
    static string _cultureModelCacheKey = string.Empty;
    static CulturePanelViewModel? _cachedCultureModel;
    static bool _pendingSeekShift;
    static bool _pendingSeekAlt;
    static string _newEqPresetName = string.Empty;
    static string _fontSearchQuery = string.Empty;

    /// <summary>Available Player deck visualizer mode identifiers and localized labels.</summary>
    public static readonly (string Id, Func<string> Label)[] VisualizerModes =
    [
        ("PrecisionBars", static () => Strings.VizPrecisionBars),
        ("MirrorSpectrum", static () => Strings.VizMirrorSpectrum),
        ("Oscilloscope", static () => Strings.VizOscilloscope),
        ("RadialPulse", static () => Strings.VizRadialPulse),
        ("KeygenPixels", static () => "Keygen"),
        ("StereoMeters", static () => "VU"),
        ("DualStudio", static () => Strings.VizDualStudio),
        ("Spectrogram", static () => Strings.VizSpectrogram),
        ("PhaseScope", static () => Strings.VizPhaseScope),
        ("StereoScope", static () => "L/R"),
        ("phase-attractor", static () => Strings.VizPhaseAttractor),
        ("polar-wave", static () => Strings.VizPolarWave),
        ("corrscope", static () => Strings.VizCorrscope)
    ];

    /// <summary>Available phase-attractor projection variants shared by Player and Chip Lab.</summary>
    public static readonly (string Id, Func<string> Label)[] ChipLabPhaseVariants =
    [
        (StudioMathCanvas.VariantDelay, static () => Strings.VizPhaseModeDelay),
        (StudioMathCanvas.VariantDerivative, static () => Strings.VizPhaseModeDerivative),
        (StudioMathCanvas.VariantStereoXy, static () => Strings.VizPhaseModeStereoXy)
    ];

    /// <summary>Cycle preset multipliers used by tracker tempo and pitch pills.</summary>
    public static readonly double[] TrackerFactorCycle = [1.0, 1.25, 1.5, 0.75];

    /// <summary>Cycle tap counts used by tracker interpolation pills.</summary>
    public static readonly int[] TrackerInterpCycle = [8, 1, 2];

    /// <summary>Preset stereo width labels for Equalizer controls and context menus.</summary>
    public static (float Width, string Label)[] StereoWidthPresets =>
    [
        (0.0f, "Mono"),
        (0.5f, "Amiga"),
        (1.0f, "100%"),
        (1.4f, Strings.StereoWidthWide)
    ];

    /// <summary>Active Player deck visualizer mode persisted in settings.</summary>
    public static string SelectedVisualizerMode
    {
        get => AppSettings.VisualizerMode.Value;
        set => AppSettings.VisualizerMode.Value = value;
    }

    /// <summary>Active visualizer sensitivity multiplier persisted in settings.</summary>
    public static float VisualizerSensitivity
    {
        get => AppSettings.VisualizerSensitivity.Value;
        set => AppSettings.VisualizerSensitivity.Value = value;
    }

    /// <summary>Active Chip Lab mathematical visualizer mode.</summary>
    public static string SelectedChipLabCanvasMode { get; set; } = StudioMathCanvas.ModePhaseAttractor;

    /// <summary>Active Chip Lab phase projection variant.</summary>
    public static string SelectedChipLabPhaseVariant { get; set; } = StudioMathCanvas.VariantDelay;

    /// <summary>Active Player deck phase projection variant.</summary>
    public static string PlayerPhaseVariant { get; set; } = StudioMathCanvas.VariantDelay;

    /// <summary>Cached Player format passport and Chip Lab badge state.</summary>
    public static PlayerPassportState? CurrentPlayerPassport { get; private set; }

    /// <summary>Active search text inside the Settings font picker.</summary>
    public static string FontSearchQuery
    {
        get => _fontSearchQuery;
        set => _fontSearchQuery = value ?? string.Empty;
    }

    #region Toolbar Action Dispatch
    /// <summary>Returns whether a customizable toolbar action button should render in its active toggled state.</summary>
    /// <param name="actionId">Toolbar action identifier.</param>
    /// <returns><see langword="true"/> when active.</returns>
    public static bool IsActionActive(string actionId) => actionId switch
    {
        "shuffle" => AudioEngine.Shuffle,
        "repeat" => AudioEngine.Repeat != RepeatMode.Off,
        "ab-loop" => AudioEngine.LoopA is not null,
        "mute" => AudioEngine.IsMuted,
        "dim" => AudioEngine.IsDimmed,
        "eq-cycle" => AudioEngine.Equalizer.Enabled && !AudioEngine.Equalizer.Bypassed,
        "speed-reset" => MathF.Abs(AudioEngine.PlaybackSpeed - 1.0f) > 0.01f,
        "skip-silence" => AppSettings.SkipSilenceEnabled.Value,
        "stop-after" => AudioEngine.StopAfterCurrentTrack,
        "toggle-playlists" => StudioStageController.IsWindowOpen(LayoutService.PanelPlaylists),
        "toggle-tracks" => StudioStageController.IsWindowOpen(LayoutService.PanelTracks),
        "toggle-tracker" => StudioStageController.IsWindowOpen(LayoutService.PanelTracker),
        "toggle-eq" => StudioStageController.IsWindowOpen(LayoutService.PanelEq),
        "toggle-culture" => StudioStageController.IsWindowOpen(LayoutService.PanelCulture),
        "toggle-chiplab" => StudioStageController.IsWindowOpen(LayoutService.PanelChipLab),
        "always-top" => StudioStageController.IsAlwaysOnTop,
        "settings" => StudioStageController.IsWindowOpen(LayoutService.PanelSettings),
        "shade-mode" => WindowHostBridge.IsPlayerShadeMode,
        "command-palette" => StudioStageController.IsWindowOpen(LayoutService.PanelPalette),
        "shortcuts" => StudioStageController.IsWindowOpen(LayoutService.PanelShortcuts),
        "history" => StudioStageController.IsWindowOpen(LayoutService.PanelHistory),
        "queue-mgr" => PlaylistService.IsUpNextActive,
        "switch-upnext" => PlaylistService.IsUpNextActive,
        "toggle-customize" => LayoutService.CustomizeMode,
        "toggle-clone-mode" => LayoutService.CloneDragMode,
        "toggle-player-maximize" => StudioStageController.IsPanelMaximized(LayoutService.PanelPlayer),
        "toggle-visualizer-overlay" => AppSettings.VisualizerOverlayVisible.Value,
        "toggle-peak-hold" => AppSettings.VisualizerPeakHold.Value,
        "waveform-toggle" => AppSettings.ShowSeekWaveform.Value,
        "toggle-viz-bar" => AppSettings.ShowVisualizerModeBar.Value,
        "toggle-cover-backdrop" => AppSettings.ShowCoverArtBackdrop.Value,
        "toggle-preserve-pitch" => AudioEngine.PreservePitchOnSpeed,
        "pitch-reset" => MathF.Abs(AudioEngine.PitchSemitones) > 0.01f,
        "toggle-remaining-time" => AppSettings.ShowRemainingTime.Value,
        "eq-bypass" => AudioEngine.Equalizer.Bypassed,
        "filter-rated" => PlaylistService.OnlyHighRatedFilter,
        "filter-missing" => PlaylistService.OnlyMissingFilter,
        "col-reorder-btns" => AppSettings.ShowTrackRowReorderButtons.Value,
        "toggle-shell-ext" => StudioStageController.IsShellIntegrated,
        "auto-rms" => AppSettings.AutoNormalizeLoudness.Value,
        "toggle-notes" => StudioStageController.IsWindowOpen(LayoutService.PanelNotes),
        "toggle-button-factory" => StudioStageController.IsWindowOpen(LayoutService.PanelButtonFactory),
        "audio-dsp-cycle" => AudioEngine.Enhancer.Enabled,
        "track-inspector" => StudioStageController.IsWindowOpen(LayoutService.PanelCulture),
        "library-stats" => StudioStageController.IsWindowOpen(LayoutService.PanelLibraryStats),
        _ => IsParametricActionActive(actionId)
    };

    /// <summary>Executes a customizable toolbar action button, cancelling it if its bulk operation is currently active.</summary>
    /// <param name="actionId">Toolbar action identifier.</param>
    /// <returns>Completed task once the action finishes.</returns>
    public static Task ExecuteActionAsync(string actionId)
    {
        if (LayoutService.Actions.TryGetValue(actionId, out ButtonActionSpec? opSpec) &&
            !string.IsNullOrEmpty(opSpec.BulkOperationKind) &&
            PlaylistService.IsOperationKindRunning(opSpec.BulkOperationKind))
        {
            StudioStageController.CancelActiveBulkOperationFromUi();
            return Task.CompletedTask;
        }

        return ExecuteActionCoreAsync(actionId);
    }

    static Task ExecuteActionCoreAsync(string actionId) => actionId switch
    {
        "play" => RunAction(TogglePlayPause),
        "stop" => RunAction(StopPlayback),
        "prev" => PreviousTrackAsync(),
        "next" => NextTrackAsync(),
        "shuffle" => RunAction(ToggleShuffle),
        "repeat" => RunAction(CycleRepeat),
        "ab-loop" => RunAction(() => AudioEngine.CycleAbLoop()),
        "mute" => RunAction(ToggleMute),
        "add-files" => StudioPlaylistController.AddAudioFilesAsync(),
        "add-folder" => StudioPlaylistController.AddFolderFilesAsync(),
        "open-playlist" => StudioPlaylistController.ImportExternalPlaylistAsync(),
        "new-playlist" => RunAction(StudioPlaylistController.ToggleNewPlaylistBox),
        "repair-all" => StudioPlaylistController.RepairAllPlaylistsAsync(),
        "dedup" => StudioPlaylistController.DeduplicateActivePlaylistAsync(),
        "shuffle-playlist" => StudioPlaylistController.ShuffleActivePlaylistOrderAsync(),
        "redo-playlist" => RunAction(StudioPlaylistController.RedoLastPlaylistAction),
        "toggle-notes" => RunAction(() => StudioStageController.ToggleWindow(LayoutService.PanelNotes)),
        "truncate-shuffle-future" => RunAction(TruncateShuffleFutureFromUi),
        "export-m3u8" => StudioPlaylistController.ExportPlaylistM3u8Async(StudioStageController.ActivePlaylist),
        "toggle-playlists" => RunAction(() => StudioStageController.ToggleWindow(LayoutService.PanelPlaylists)),
        "toggle-tracks" => RunAction(() => StudioStageController.ToggleWindow(LayoutService.PanelTracks)),
        "toggle-tracker" => RunAction(() => StudioStageController.ToggleWindow(LayoutService.PanelTracker)),
        "toggle-eq" => RunAction(() => StudioStageController.ToggleWindow(LayoutService.PanelEq)),
        "toggle-culture" => RunAction(() => StudioStageController.ToggleWindow(LayoutService.PanelCulture)),
        "toggle-chiplab" => RunAction(() => StudioStageController.ToggleWindow(LayoutService.PanelChipLab)),
        "always-top" => RunAction(StudioStageController.ToggleAlwaysOnTop),
        "settings" => RunAction(() => StudioStageController.ToggleWindow(LayoutService.PanelSettings)),
        "shade-mode" => RunAction(StudioStageController.TogglePlayerShadeMode),
        "command-palette" => RunAction(StudioHotkeyController.OpenCommandPalette),
        "add-bookmark" => RunAction(StudioPlaylistController.AddCurrentTrackBookmark),
        "undo-playlist" => RunAction(StudioPlaylistController.UndoLastPlaylistAction),
        "shortcuts" => RunAction(() => StudioStageController.ToggleEphemeralWindow(LayoutService.PanelShortcuts, StudioStageController.OpenShortcutsWindow)),
        "track-inspector" => RunAction(() =>
        {
            TrackItem? t = AudioEngine.CurrentTrack ?? StudioStageController.SelectedTrack;
            if (t is not null) StudioStageController.OpenTrackInspector(t);
            else StudioStageController.ToggleWindow(LayoutService.PanelCulture);
        }),
        "subsong-prev" => RunAction(() => AudioEngine.StepSubsong(-1)),
        "subsong-next" => RunAction(() => AudioEngine.StepSubsong(+1)),
        "arrange-windows" => RunAction(StudioStageController.ArrangeWindows),
        "random-jump" => StudioPlaylistController.PlayRandomDiscoveryAsync(),
        "history" => RunAction(() => StudioStageController.ToggleEphemeralWindow(LayoutService.PanelHistory, StudioStageController.OpenHistoryWindow)),
        "queue-mgr" or "switch-upnext" => RunAction(StudioStageController.OpenQueueWindow),
        "save-upnext" => RunAction(() =>
        {
            if (PlaylistService.UpNextPlaylist.TrackCount > 0)
                DialogWindowState.OpenSaveEphemeralPlaylistDialog($"Liste {DateTime.Now:HH:mm}");
        }),
        "clear-upnext" => PlaylistService.UpNextPlaylist.TrackCount > 0
            ? DestructiveActionGuard.RunConfirmedAsync(
                Strings.ConfirmClearUpNextTitle,
                string.Format(Strings.ConfirmClearUpNextMessageFormat, PlaylistService.UpNextPlaylist.TrackCount),
                static () =>
                {
                    PlaylistService.ClearUpNextPlaylist();
                    StudioStageController.ShowToast(Strings.ToastQueueCleared);
                })
            : Task.CompletedTask,
        "hide-to-tray" => RunAction(() => WindowHostBridge.HideToTray?.Invoke()),
        "minimize-all" => RunAction(StudioStageController.MinimizeAllWindows),
        "close-app" => RunAction(() => StudioStageController.ClosePanelWindow(LayoutService.PanelPlayer)),
        "toggle-customize" => RunAction(StudioStageController.ToggleCustomizeMode),
        "toggle-clone-mode" => RunAction(StudioStageController.ToggleCloneDragMode),
        "toggle-player-maximize" => RunAction(() => StudioStageController.TogglePanelMaximize(LayoutService.PanelPlayer)),
        "toggle-visualizer-overlay" => RunAction(ToggleVisualizerOverlay),
        "add-visualizer-slot" => RunAction(AddVisualizerSlotFromUi),
        "reset-visualizer-slots" => RunAction(LayoutService.ResetVisualizerSlots),
        "cycle-vis" => CycleNextVisualizerModeAsync(),
        "cycle-vis-prev" => CycleVisualizerModeStepAsync(-1),
        "toggle-peak-hold" => ToggleVisualizerPeakHoldAsync(),
        "reset-sensitivity" => RunAction(ResetVisualizerSensitivity),
        "toggle-viz-bar" => RunAction(() =>
        {
            AppSettings.ShowVisualizerModeBar.Value = !AppSettings.ShowVisualizerModeBar.Value;
            ApplicationServices.ScheduleSaveSettings();
            MainEvents.Trigger("OnAppStateSynced");
        }),
        "toggle-cover-backdrop" => RunAction(() =>
        {
            AppSettings.ShowCoverArtBackdrop.Value = !AppSettings.ShowCoverArtBackdrop.Value;
            ApplicationServices.ScheduleSaveSettings();
            MainEvents.Trigger("OnAppStateSynced");
        }),
        "toggle-preserve-pitch" => RunAction(TogglePreservePitch),
        "pitch-reset" => RunAction(() => SetPitchSemitones(0f)),
        "pitch-up" => RunAction(() => SetPitchSemitones(AudioEngine.PitchSemitones + 1f)),
        "pitch-down" => RunAction(() => SetPitchSemitones(AudioEngine.PitchSemitones - 1f)),
        "speed-up" => RunAction(() => StepPlaybackSpeed(+1)),
        "speed-down" => RunAction(() => StepPlaybackSpeed(-1)),
        "speed-step-up" => RunAction(() => HandleMouseSideButton(5)),
        "speed-step-down" => RunAction(() => HandleMouseSideButton(4)),
        "video-quality-drawer" => RunAction(() => MainEvents.Trigger("ToggleVideoQualityDrawer")),
        "toggle-button-factory" => RunAction(() => WindowHostBridge.TogglePanelWindow?.Invoke(LayoutService.PanelButtonFactory)),
        "video-fullscreen" => RunAction(() => MainEvents.Trigger("RequestVideoFullscreen")),
        "video-aspect-cycle" => RunAction(CycleVideoAspectMode),
        "audio-dsp-cycle" => RunAction(() =>
        {
            AudioEngine.Enhancer.CyclePreset(1);
            StudioStageController.ShowToast($"{Strings.EqTabEnhancer}: {AudioEngine.Enhancer.ActivePreset}");
        }),
        "reveal-track" => RunAction(() =>
        {
            if (ResolveTargetTrack() is { } rt)
                WindowHostBridge.OpenInExplorer?.Invoke(rt.FilePath);
        }),
        "copy-track-title" => RunAction(() =>
        {
            if (ResolveTargetTrack() is { } rt)
                StudioPlaylistController.CopyTrackNamesToClipboard([rt]);
        }),
        "copy-track-path" => RunAction(() =>
        {
            if (ResolveTargetTrack() is { } rt)
                StudioPlaylistController.CopyTrackPathsToClipboard([rt]);
        }),
        "copy-track-guid" => RunAction(() =>
        {
            if (ResolveTargetTrack() is { } rt)
                StampAndCopyTrackGuid(rt);
        }),
        "edit-track-meta" => RunAction(() =>
        {
            if (ResolveTargetTrack() is { } rt)
                StudioPlaylistController.StartEditTrackMetadata(rt);
        }),
        "edit-track-note" => RunAction(() =>
        {
            if (ResolveTargetTrack() is { } rt)
                StudioPlaylistController.StartEditTrackNote(rt);
        }),
        "export-track-wav" => ResolveTargetTrack() is { } expTr
            ? StudioPlaylistController.ExportTrackToWavAsync(expTr, null, null)
            : Task.CompletedTask,
        "measure-track-loudness" => ResolveTargetTrack() is { } measTr
            ? StudioPlaylistController.AnalyzeInspectedTrackLoudnessAsync(measTr)
            : Task.CompletedTask,
        "add-track-folder" => RunAction(() =>
        {
            if (ResolveTargetTrack() is { } fldTr)
                StudioPlaylistController.AddTrackFolderToActivePlaylist(fldTr);
        }),
        "enqueue-track" => RunAction(() =>
        {
            if (ResolveTargetTrack() is { } enqTr)
            {
                AudioEngine.EnqueueUpNext(enqTr);
                StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedFormat, enqTr.DisplayTitle));
            }
        }),
        "play-next-track" => RunAction(() =>
        {
            if (ResolveTargetTrack() is { } nxtTr)
            {
                AudioEngine.PlayNextInQueue(nxtTr);
                StudioStageController.ShowToast(string.Format(Strings.ToastPlayNextFormat, nxtTr.DisplayTitle));
            }
        }),
        "remove-track-active" => StudioPlaylistController.RemoveCurrentTrackAndPlayNextAsync(),
        "remove-track-all" => ResolveTargetTrack() is { } remAllTr
            ? DestructiveActionGuard.RunConfirmedAsync(
                Strings.ConfirmRemoveTrackTitle,
                string.Format(Strings.ConfirmRemoveTrackAllPlaylistsMessageFormat, remAllTr.DisplayTitle),
                () =>
                {
                    int n = PlaylistService.RemoveTrackFromAllPlaylists(remAllTr);
                    StudioStageController.ShowToast(n > 0 ? string.Format(Strings.ToastRemovedFromPlaylistsCountFormat, remAllTr.DisplayTitle, n) : Strings.ToastNoPlaylistsToRemoveFrom);
                })
            : Task.CompletedTask,
        "named-bookmark" => RunAction(StudioPlaylistController.OpenNamedBookmarkDialog),
        "analyze-loudness" => StudioPlaylistController.AnalyzePlaylistLoudnessFromMenuAsync(StudioStageController.ActivePlaylist),
        "library-stats" => RunAction(StudioStageController.OpenLibraryOverviewModal),
        "ab-wav" => StudioPlaylistController.ExportTrackToWavAsync(AudioEngine.CurrentTrack, AudioEngine.LoopA, AudioEngine.LoopB),
        "random-active" => StudioPlaylistController.PlayRandomInActivePlaylistAsync(),
        "dim" => RunAction(ToggleDim),
        "eq-cycle" => RunAction(() => CycleEqPreset(1)),
        "speed-reset" => RunAction(() => SetPlaybackSpeed(1.0f)),
        "skip-silence" => RunAction(ToggleSkipSilence),
        "theme-cycle" => CycleThemeAsync(1),
        "stop-after" => RunAction(ToggleStopAfterCurrentTrack),
        "focus-mode" => RunAction(StudioStageController.ToggleFocusMode),
        "sleep-cycle" => RunAction(() => CycleSleepTimer()),
        "waveform-toggle" => RunAction(ToggleSeekWaveform),
        "auto-rms" => RunAction(ToggleAutoNormalizeLoudness),
        "reverse-pl" => StudioPlaylistController.ReverseActivePlaylistAsync(),
        "restamp-track-guid" => RunAction(() => { if (ResolveTargetTrack() is { } rt) StudioPlaylistController.RestampSpecificTrack(rt); }),
        "refresh-track-tags" => RunAction(() => { if (ResolveTargetTrack() is { } rt) StudioPlaylistController.RefreshSpecificTrackMetadata(rt); }),
        "toggle-remaining-time" => RunAction(ToggleRemainingTimeDisplay),
        "copy-timestamp" => RunAction(() =>
        {
            if (AudioEngine.CurrentTrack is { } cur)
            {
                string ts = TrackItem.FormatTime(AudioEngine.Position);
                WindowHostBridge.CopyTextToClipboard?.Invoke($"{cur.DisplayTitle} @ {ts}");
                StudioStageController.ShowToast(string.Format(Strings.ToastTimestampCopiedFormat, ts));
            }
        }),
        "open-sidecar-nfo" => RunAction(() => DialogWindowState.OpenSidecar("nfo")),
        "open-sidecar-lyrics" => RunAction(() => DialogWindowState.OpenSidecar("lyrics")),
        "eq-bypass" => RunAction(ToggleEqBypass),
        "eq-auto-headroom" => RunAction(ApplyEqAutoHeadroom),
        "eq-invert" => RunAction(InvertEqCurve),
        "eq-copy" => RunAction(CopyEqToClipboard),
        "eq-paste" => PasteEqFromClipboardAsync(),
        "eq-reset-preamp" => RunAction(ResetEqPreamp),
        "eq-reset-balance" => RunAction(ResetStereoBalance),
        "tracker-unmute-all" => RunAction(UnmuteAllTrackerChannels),
        "tracker-invert-mute" => RunAction(InvertTrackerChannelMutes),
        "tracker-order-prev" => RunAction(() => StepTrackerOrder(-1)),
        "tracker-order-next" => RunAction(() => StepTrackerOrder(+1)),
        "tracker-samples-toggle" => RunAction(() => { StudioStageController.ShowTrackerSamples = !StudioStageController.ShowTrackerSamples; StudioStageController.NotifyStageStateChanged(); }),
        "tracker-copy-matrix" => RunAction(HandleTrackerCopyPattern),
        "chip-invert-mute" => RunAction(HandleChipInvertMutes),
        "chip-reset-mute" => RunAction(HandleChipResetMutes),
        "notes-insert-date" => RunAction(() =>
        {
            StudioStageController.OpenPanel(LayoutService.PanelNotes);
            string stamp = $"\n[{DateTime.Now:yyyy-MM-dd HH:mm}] ";
            WindowHostBridge.CopyTextToClipboard?.Invoke(stamp.Trim());
            StudioStageController.ShowToast(string.Format(Strings.ToastCopiedItemFormat, stamp.Trim()));
        }),
        "notes-copy-all" => RunAction(() =>
        {
            string notesPath = Path.Combine(AppPaths.UserData, "QuickNotes.md");
            string txt = File.Exists(notesPath) ? File.ReadAllText(notesPath) : AppSettings.QuickNotesText.Value;
            if (!string.IsNullOrEmpty(txt))
            {
                WindowHostBridge.CopyTextToClipboard?.Invoke(txt);
                StudioStageController.ShowToast(Strings.ToastCopiedToClipboard);
            }
        }),
        "reset-buttons" => RunAction(StudioStageController.ResetToolbarZones),
        "backup-workspace" => RunAction(CreateWorkspaceBackupZip),
        "batch-stamp-guid" => StudioPlaylistController.BatchStampAllPlaylistsAsync(),
        "open-userdata" => RunAction(OpenUserDataFolder),
        "open-cache" => RunAction(OpenCacheFolder),
        "toggle-shell-ext" => RunAction(ToggleWindowsShellIntegration),
        "reset-typography" => RunAction(ResetAllTypography),
        "clear-history" => RunAction(() => { AudioEngine.ClearHistory(); StudioStageController.ShowToast(Strings.ToastHistoryCleared); }),
        "filter-toggle-bar" => RunAction(() => StudioStageController.OpenPanel(LayoutService.PanelTracks)),
        "filter-clear" => RunAction(() => { StudioPlaylistController.ClearTrackFilters(); StudioStageController.SearchQuery = string.Empty; }),
        "filter-rated" => RunAction(() => PlaylistService.SetOnlyHighRatedFilter(!PlaylistService.OnlyHighRatedFilter)),
        "filter-missing" => RunAction(() => PlaylistService.SetOnlyMissingFilter(!PlaylistService.OnlyMissingFilter)),
        "col-reset" => RunAction(TrackTableColumns.ResetColumns),
        "col-reorder-btns" => RunAction(() => { AppSettings.ShowTrackRowReorderButtons.Value = !AppSettings.ShowTrackRowReorderButtons.Value; ApplicationServices.ScheduleSaveSettings(); }),
        "seek-random" => RunAction(SeekRandomPosition),
        "seek-outro" => RunAction(() => SeekToOutro(10)),
        "restart-track" => RunAction(RestartCurrentTrack),
        "resume-last" => ResumeLastTrackNowAsync(),
        "focus-playing" => RunAction(StudioStageController.ScrollToPlayingTrack),
        "paste-paths" => StudioPlaylistController.PastePathsFromClipboardAsync(),
        "rename-playlist" => RunAction(() => { if (StudioStageController.ActivePlaylist is { } ap) StudioPlaylistController.StartRenamePlaylist(ap); }),
        "playlist-stats" => RunAction(() => { if (StudioStageController.ActivePlaylist is { } ap) StudioStageController.OpenPlaylistStatsModal(ap); }),
        "copy-playlist-md" => RunAction(() =>
        {
            if (StudioStageController.ActivePlaylist is { } ap)
            {
                WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistExportService.FormatPlaylistAsMarkdown(ap));
                StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCopiedMarkdownFormat, ap.Name));
            }
        }),
        "export-csv" => StudioStageController.ActivePlaylist is { } csvPl ? StudioPlaylistController.ExportPlaylistCsvAsync(csvPl) : Task.CompletedTask,
        "export-html" => StudioStageController.ActivePlaylist is { } htmPl ? StudioPlaylistController.ExportPlaylistHtmlAsync(htmPl) : Task.CompletedTask,
        "export-json" => StudioStageController.ActivePlaylist is { } jsnPl ? StudioPlaylistController.ExportPlaylistJsonAsync(jsnPl) : Task.CompletedTask,
        "export-mcppl" => StudioStageController.ActivePlaylist is { } mcpPl ? StudioPlaylistController.ExportPlaylistMcpplAsync(mcpPl) : Task.CompletedTask,
        "scan-playlist-folders" => StudioStageController.ActivePlaylist is { } scnPl ? StudioPlaylistController.ScanNewFilesInPlaylistFoldersAsync(scnPl) : Task.CompletedTask,
        "enrich-playlist-meta" => StudioPlaylistController.EnrichActivePlaylistMetadataAsync(),
        "parse-artists" => RunAction(() =>
        {
            if (StudioStageController.ActivePlaylist is { } ap)
            {
                int c = PlaylistService.ParseArtistsFromFilenames(ap);
                StudioStageController.ShowToast(c > 0 ? string.Format(Strings.ToastParsedArtistCountFormat, c) : Strings.ToastParsedArtistNone);
            }
        }),
        "find-uncategorized" => StudioPlaylistController.FindUncategorizedInFolderAsync(),
        "dedup-all" => RunAction(StudioPlaylistController.DeduplicateAllPlaylists),
        "remove-missing-all" => RunAction(StudioPlaylistController.RemoveMissingAllPlaylists),
        "auto-assign-slots" => RunAction(() => { int n = PlaylistService.AutoAssignHotkeySlots(); StudioStageController.ShowToast(string.Format(Strings.ToastHotkeysAutoAssignedFormat, n)); }),
        "shuffle-upnext" => RunAction(() => { AudioEngine.ShuffleUpNext(); StudioStageController.ShowToast(AudioEngine.UpNextQueue.Count >= 2 ? Strings.ToastQueueShuffled : Strings.ToastQueueNeed2Shuffle); }),
        "reverse-upnext" => RunAction(() => { AudioEngine.ReverseUpNext(); StudioStageController.ShowToast(AudioEngine.UpNextQueue.Count >= 2 ? Strings.ToastQueueReversed : Strings.ToastQueueNeed2Reverse); }),
        "open-soundfonts-folder" => RunAction(OpenSoundFontsFolder),
        "ab-set-a" => RunAction(() => { AudioEngine.SetLoopAHere(); StudioStageController.ShowToast(string.Format(Strings.ToastLoopPointAFormat, TrackItem.FormatTime(AudioEngine.Position))); }),
        "ab-set-b" => RunAction(() => { AudioEngine.SetLoopBHere(); StudioStageController.ShowToast(string.Format(Strings.ToastLoopPointBFormat, TrackItem.FormatTime(AudioEngine.Position))); }),
        "ab-clear" => RunAction(() => { AudioEngine.ClearAbLoop(); StudioStageController.ShowToast(Strings.ToastAbLoopCleared); }),
        _ when actionId.StartsWith(CustomButtonCatalog.CustomPrefix, StringComparison.OrdinalIgnoreCase) => ExecuteCustomButtonAction(actionId),
        _ when actionId.StartsWith(CustomButtonCatalog.LivePrefix, StringComparison.OrdinalIgnoreCase) => RunAction(() => ExecuteLiveBadgeAction(actionId)),
        _ => ExecuteParametricActionAsync(actionId)
    };

    static TrackItem? ResolveTargetTrack() => AudioEngine.CurrentTrack ?? PlaylistService.SelectedTrack;

    /// <summary>Cycles embedded video aspect ratio across Fit, Fill, 16:9, and 4:3.</summary>
    public static void CycleVideoAspectMode()
    {
        string[] modes = ["Fit", "Fill", "16:9", "4:3"];
        string current = AppSettings.VideoAspectMode.Value;
        int idx = Array.FindIndex(modes, m => string.Equals(m, current, StringComparison.OrdinalIgnoreCase));
        string next = modes[(idx + 1) % modes.Length];
        AppSettings.VideoAspectMode.Value = next;
        ApplicationServices.ScheduleSaveSettings();
        StudioStageController.ShowToast($"{Strings.VideoAspectRatioTooltip}: {next}");
    }

    /// <summary>Shows or hides the visualizer canvas overlay layer in front of video or cover art.</summary>
    public static void ToggleVisualizerOverlay()
    {
        bool next = !AppSettings.VisualizerOverlayVisible.Value;
        AppSettings.VisualizerOverlayVisible.Value = next;
        ApplicationServices.ScheduleSaveSettings();
        MainEvents.Trigger("OnVisualizerConfigChanged");
        MainEvents.Trigger("OnAppStateSynced");
        StudioStageController.ShowToast(next ? Strings.VizOverlayShow : Strings.VizOverlayHide);
    }

    /// <summary>Adds a new independent visualizer canvas slot onto the main Player stage.</summary>
    public static void AddVisualizerSlotFromUi()
    {
        var slot = LayoutService.AddVisualizerSlot();
        StudioStageController.ShowToast($"{Strings.VizAddSlotButton}: {slot.Mode}");
    }

    /// <summary>Toggles WSOLA real-time musical pitch preservation across playback speed changes.</summary>
    public static void TogglePreservePitch()
    {
        AudioEngine.PreservePitchOnSpeed = !AudioEngine.PreservePitchOnSpeed;
        ApplicationServices.ScheduleSaveSettings();
        StudioStageController.ShowToast(AudioEngine.PreservePitchOnSpeed ? Strings.ToastPreservePitchOn : Strings.ToastPreservePitchOff);
    }

    /// <summary>Sets independent musical pitch transposition in semitones (-12 .. +12).</summary>
    public static void SetPitchSemitones(float semitones)
    {
        AudioEngine.PitchSemitones = Math.Clamp(semitones, -12f, 12f);
        ApplicationServices.ScheduleSaveSettings();
        StudioStageController.ShowToast(string.Format(Strings.ToastPitchSemitonesFormat, AudioEngine.PitchSemitones.ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture)));
    }

    /// <summary>Handles Mouse 5 (front thumb button = +0.01 speed step) and Mouse 4 (back thumb button = -0.01 speed step).</summary>
    public static void HandleMouseSideButton(int mouseButton)
    {
        if (mouseButton is not (4 or 5))
            return;

        float delta = mouseButton == 5 ? 0.01f : -0.01f;
        AudioEngine.PlaybackSpeedStep = MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeedStep + delta, 0.01f, 0.50f), 3);
        ApplicationServices.ScheduleSaveSettings();
        StudioStageController.ShowToast(string.Format(Strings.ToastSpeedStepSetFormat, AudioEngine.PlaybackSpeedStep.ToString("0.00", CultureInfo.InvariantCulture)));
    }

    /// <summary>Steps playback speed by one <see cref="AudioEngine.PlaybackSpeedStep"/> in <paramref name="direction"/> (+1 or -1).</summary>
    public static void StepPlaybackSpeed(int direction)
    {
        float step = AudioEngine.PlaybackSpeedStep;
        float delta = direction >= 0 ? step : -step;
        SetPlaybackSpeed(MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed + delta, 0.25f, 3.0f), 3));
    }

    /// <summary>Steps master volume by exact <see cref="float"/> <paramref name="delta"/> with zero artificial decimal rounding.</summary>
    public static void StepMasterVolume(float delta, bool showToast)
    {
        if (!float.IsFinite(delta))
            return;
        AudioEngine.Volume = Math.Clamp(AudioEngine.Volume + delta, 0f, 1.5f);
        ApplicationServices.ScheduleSaveSettings();
        if (showToast)
            StudioStageController.ShowToast(string.Format(Strings.ToastVolumePctFormat, (int)Math.Round(AudioEngine.Volume * 100f)));
    }

    static bool IsParametricActionActive(string? actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId)) return false;
        int colon = actionId.IndexOf(':');
        if (colon <= 0 || colon >= actionId.Length - 1) return false;
        string prefix = actionId[..colon].Trim().ToLowerInvariant();
        string arg = actionId[(colon + 1)..].Trim();

        return prefix switch
        {
            "eq-preset" => AudioEngine.Equalizer.Enabled && !AudioEngine.Equalizer.Bypassed && string.Equals(AudioEngine.Equalizer.ActivePreset, arg, StringComparison.OrdinalIgnoreCase),
            "dsp-preset" => AudioEngine.Enhancer.Enabled && string.Equals(AudioEngine.Enhancer.ActivePreset, arg, StringComparison.OrdinalIgnoreCase),
            "theme" => string.Equals(ThemeManager.Current.Name, arg, StringComparison.OrdinalIgnoreCase),
            "lang" => string.Equals(LocManager.Current, arg, StringComparison.OrdinalIgnoreCase),
            "viz-mode" => string.Equals(SelectedVisualizerMode, arg, StringComparison.OrdinalIgnoreCase),
            "phase-var" => string.Equals(PlayerPhaseVariant, arg, StringComparison.OrdinalIgnoreCase),
            "viz-fps" => int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fps) && (fps <= 30 ? AppSettings.VisualizerFps.Value <= 30 : AppSettings.VisualizerFps.Value > 30),
            "speed" => float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float sp) && MathF.Abs(AudioEngine.PlaybackSpeed - sp) < 0.005f,
            "pitch" => float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float st) && MathF.Abs(AudioEngine.PitchSemitones - st) < 0.05f,
            "stereo-width" => float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float sw) && MathF.Abs(AudioEngine.Equalizer.StereoWidth - sw) < 0.05f,
            "crossfade" => float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float cf) && MathF.Abs(AudioEngine.CrossfadeSeconds - cf) < 0.05f,
            "soundfont" => string.Equals(AppSettings.SelectedSoundFont.Value, arg, StringComparison.OrdinalIgnoreCase),
            "tracker-interp" => int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int taps) && AppSettings.TrackerInterpolation.Value == taps,
            "loop-mode" => int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int lm) && AppSettings.LoopPolicyMode.Value == lm,
            "video-preset" => string.Equals(AppSettings.VideoPreset.Value, arg, StringComparison.OrdinalIgnoreCase),
            "video-aspect" => string.Equals(AppSettings.VideoAspectMode.Value, arg, StringComparison.OrdinalIgnoreCase),
            "stage-click" => string.Equals(AppSettings.StageSingleClickAction.Value, arg, StringComparison.OrdinalIgnoreCase),
            "stage-dblclick" => string.Equals(AppSettings.StageDoubleClickAction.Value, arg, StringComparison.OrdinalIgnoreCase),
            "col-toggle" => TrackTableColumns.IsColumnVisible(arg),
            "filter-cat" => Enum.TryParse<AudioFormatCategory>(arg, ignoreCase: true, out var cat) && PlaylistService.ActiveCategoryFilter == cat,
            "pl-open" => StudioStageController.ActivePlaylist is { } ap && (string.Equals(ap.Id, arg, StringComparison.OrdinalIgnoreCase) || string.Equals(ap.Name, arg, StringComparison.OrdinalIgnoreCase)),
            "panel-toggle" => StudioStageController.IsWindowOpen(arg),
            "font" => string.Equals(AppSettings.UiFontFamily.Value, arg, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    static async Task ExecuteParametricActionAsync(string actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId)) return;
        int colon = actionId.IndexOf(':');
        if (colon <= 0 || colon >= actionId.Length - 1) return;

        string prefix = actionId[..colon].Trim().ToLowerInvariant();
        string arg = actionId[(colon + 1)..].Trim();
        if (arg.Length == 0) return;

        switch (prefix)
        {
            case "eq-preset":
                ApplyEqPreset(arg);
                break;
            case "eq-scale":
                if (float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float eqFactor))
                    ScaleEqCurve(eqFactor);
                break;
            case "dsp-preset":
                AudioEngine.Enhancer.ApplyPreset(arg);
                StudioStageController.ShowToast($"{Strings.EqTabEnhancer}: {AudioEngine.Enhancer.ActivePreset}");
                break;
            case "theme":
                await SelectTheme(arg);
                break;
            case "lang":
                SelectLanguage(arg);
                break;
            case "viz-mode":
                LayoutService.SetVisualizerSlotMode(null, arg);
                await SelectVisualizerModeAsync(arg);
                break;
            case "viz-add":
                LayoutService.AddVisualizerSlot(arg);
                break;
            case "viz-layout":
                LayoutService.ArrangeVisualizerSlots(arg);
                break;
            case "phase-var":
                SelectPlayerPhaseVariant(arg);
                break;
            case "viz-fps":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fps))
                    SetVisualizerFps(fps);
                break;
            case "speed":
                if (float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float spd))
                    SetPlaybackSpeed(spd);
                break;
            case "speed-step":
                if (float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float spStep))
                {
                    AudioEngine.PlaybackSpeedStep = spStep;
                    ApplicationServices.ScheduleSaveSettings();
                    StudioStageController.ShowToast(string.Format(Strings.ToastSpeedStepSetFormat, AudioEngine.PlaybackSpeedStep.ToString("0.00", CultureInfo.InvariantCulture)));
                }
                break;
            case "pitch":
                if (float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float st))
                    SetPitchSemitones(st);
                break;
            case "vol":
                if (float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float volPct))
                {
                    AudioEngine.Volume = Math.Clamp(volPct / 100f, 0f, 1.5f);
                    ApplicationServices.ScheduleSaveSettings();
                    StudioStageController.ShowToast(string.Format(Strings.ToastVolumePctFormat, (int)Math.Round(AudioEngine.Volume * 100f)));
                }
                break;
            case "seek-pct":
                if (AudioEngine.CanSeek && double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out double seekPct))
                {
                    AudioEngine.SeekNormalized(Math.Clamp(seekPct / 100.0, 0.0, 1.0));
                    StudioStageController.ShowToast(string.Format(Strings.ToastSeekPctFormat, TrackItem.FormatTime(AudioEngine.Position), (int)Math.Round(seekPct)));
                }
                break;
            case "seek-rel":
                if (AudioEngine.CanSeek && double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out double seekSec))
                    AudioEngine.Seek(AudioEngine.Position + TimeSpan.FromSeconds(seekSec));
                break;
            case "ab-quick":
                if (double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out double abSec))
                    AudioEngine.SetQuickAbLoop(Math.Max(0.5, abSec));
                break;
            case "ab-scale":
                if (double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out double abScale))
                    AudioEngine.ScaleAbLoop(abScale);
                break;
            case "ab-shift":
                if (double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out double abShift))
                    AudioEngine.ShiftAbLoop(abShift);
                break;
            case "sleep":
                if (arg.Equals("off", StringComparison.OrdinalIgnoreCase))
                    SetSleepTimer(null);
                else if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sleepMin))
                    SetSleepTimer(sleepMin);
                break;
            case "sleep-ext":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int extMin))
                    ExtendSleepTimer(extMin);
                break;
            case "stereo-width":
                if (float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float sw))
                    SetStereoWidth(sw);
                break;
            case "crossfade":
                if (float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float cf))
                    SetCrossfadeSeconds(cf);
                break;
            case "soundfont":
                SelectSoundFont(arg);
                break;
            case "output-dev":
                AudioEngine.SetOutputDevice(arg);
                break;
            case "tracker-interp":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int taps))
                    SetTrackerInterpolation(taps);
                break;
            case "tracker-tempo":
                if (double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out double tmp))
                    SetTrackerTempo(tmp);
                break;
            case "tracker-pitch":
                if (double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out double pch))
                    SetTrackerPitch(pch);
                break;
            case "tracker-order":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ord))
                    HandleTrackerJumpOrder(ord);
                break;
            case "tracker-ch-mute":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int tChM))
                    ToggleTrackerChannelMute(tChM);
                break;
            case "tracker-ch-solo":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int tChS))
                    SoloTrackerChannel(tChS);
                break;
            case "chip-preset":
                await HandleHardwarePresetAppliedAsync(arg);
                break;
            case "chip-ch-mute":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cChM))
                {
                    var chList = AudioEngine.GetChipChannels();
                    bool curMuted = chList.FirstOrDefault(c => c.Index == cChM)?.Muted ?? false;
                    HandleChipChannelMuteChanged((cChM, !curMuted));
                }
                break;
            case "chip-ch-solo":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int cChS))
                    HandleChipChannelSoloToggled(cChS);
                break;
            case "subsong":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int subIdx))
                    HandleCultureSubsongSelected(subIdx);
                break;
            case "loop-mode":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int lm))
                {
                    AppSettings.LoopPolicyMode.Value = Math.Clamp(lm, 0, 2);
                    ApplicationServices.ScheduleSaveSettings();
                    AudioEngine.UpdateLoopPolicyFromSettings();
                    MainEvents.Trigger("OnAppStateSynced");
                }
                break;
            case "video-preset":
                AppSettings.VideoPreset.Value = arg;
                ApplicationServices.ScheduleSaveSettings();
                MainEvents.Trigger("OnAppStateSynced");
                break;
            case "video-aspect":
                AppSettings.VideoAspectMode.Value = arg;
                ApplicationServices.ScheduleSaveSettings();
                MainEvents.Trigger("OnAppStateSynced");
                break;
            case "stage-click":
                AppSettings.StageSingleClickAction.Value = arg;
                ApplicationServices.ScheduleSaveSettings();
                MainEvents.Trigger("OnAppStateSynced");
                break;
            case "stage-dblclick":
                AppSettings.StageDoubleClickAction.Value = arg;
                ApplicationServices.ScheduleSaveSettings();
                MainEvents.Trigger("OnAppStateSynced");
                break;
            case "rate":
                if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int stars) && ResolveTargetTrack() is { } rateTr)
                    StudioPlaylistController.RateTrackOrSelection(rateTr, Math.Clamp(stars, 0, 5));
                break;
            case "gain":
                if (float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out float gainDb) && ResolveTargetTrack() is { } gainTr)
                    StudioPlaylistController.SetTrackGainDb(gainTr, gainDb);
                break;
            case "filter-cat":
                if (Enum.TryParse<AudioFormatCategory>(arg, ignoreCase: true, out var cat))
                    PlaylistService.SetCategoryFilter(PlaylistService.ActiveCategoryFilter == cat ? null : cat);
                break;
            case "sort-tracks":
                StudioPlaylistController.SortActiveByColumn(arg);
                break;
            case "sort-playlists":
                PlaylistService.SortPlaylists(arg);
                break;
            case "col-toggle":
                TrackTableColumns.ToggleColumn(arg);
                MainEvents.Trigger("OnAppStateSynced");
                break;
            case "search-op":
                StudioStageController.OpenPanel(LayoutService.PanelTracks);
                StudioPlaylistController.AppendSearchOperator(arg);
                break;
            case "pl-open":
                if (FindPlaylistByArg(arg) is { } openPl)
                {
                    PlaylistService.SetActivePlaylist(openPl);
                    StudioStageController.OpenPanel(LayoutService.PanelTracks);
                }
                break;
            case "pl-play":
                if (FindPlaylistByArg(arg) is { } playPl)
                    await StudioPlaylistController.PlayPlaylistFromStartAsync(playPl);
                break;
            case "pl-add":
                if (FindPlaylistByArg(arg) is { } dstPl)
                {
                    PlaylistService.RecordPlaylistUsage(dstPl.Id);
                    StudioPlaylistController.ToggleCurrentTrackInPlaylist(dstPl);
                }
                break;
            case "pl-slot":
                if (StudioStageController.ActivePlaylist is { } slotPl && int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int slotNum))
                    PlaylistService.SetHotkeySlot(slotPl, slotNum <= 0 ? null : Math.Clamp(slotNum, 1, 9));
                break;
            case "smart-pl":
                StudioPlaylistController.CreateSmartPlaylistFromMenu(arg);
                break;
            case "layout-preset":
                LoadLayoutPreset(arg);
                break;
            case "culture-tab":
                if (arg.Equals("nfo", StringComparison.OrdinalIgnoreCase) || arg.Equals("lyrics", StringComparison.OrdinalIgnoreCase))
                    DialogWindowState.OpenSidecar(arg);
                else
                    StudioStageController.OpenPanel(LayoutService.PanelCulture);
                break;
            case "panel-toggle":
                StudioStageController.ToggleWindow(arg);
                break;
            case "panel-close":
                StudioStageController.ClosePanelWindow(arg);
                break;
            case "font":
                SelectUiFontFamily(arg);
                break;
        }
    }

    static PlaylistDocument? FindPlaylistByArg(string idOrName) =>
        PlaylistService.Playlists.FirstOrDefault(p =>
            string.Equals(p.Id, idOrName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Name, idOrName, StringComparison.OrdinalIgnoreCase));

    static void StampAndCopyTrackGuid(TrackItem track)
    {
        string? guid = TrackIdentityService.EnsureTrackGuid(
            track,
            writeCommentTag: !string.Equals(AudioEngine.CurrentTrack?.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(guid))
        {
            string full = TrackIdentityService.FormatDelimitedGuid(guid);
            WindowHostBridge.CopyTextToClipboard?.Invoke(full);
            StudioStageController.ShowToast(string.Format(Strings.ToastGuidCopiedFormat, full));
        }
    }

    static Task ExecuteCustomButtonAction(string actionId)
    {
        CustomUserButtonDefinition? def = CustomButtonCatalog.FindCustomButton(actionId);
        if (def is null)
            return Task.CompletedTask;

        switch (def.Kind)
        {
            case CustomButtonKind.SeekSeconds:
                if (AudioEngine.CanSeek)
                {
                    TimeSpan target = AudioEngine.Position + TimeSpan.FromSeconds(def.NumericValue);
                    if (target < TimeSpan.Zero) target = TimeSpan.Zero;
                    if (AudioEngine.Duration > TimeSpan.Zero && target > AudioEngine.Duration) target = AudioEngine.Duration;
                    AudioEngine.Seek(target);
                }
                break;
            case CustomButtonKind.SetSpeed:
                SetPlaybackSpeed((float)Math.Clamp(def.NumericValue, 0.5, 2.0));
                break;
            case CustomButtonKind.StepSpeed:
                SetPlaybackSpeed(MathF.Round((float)Math.Clamp(AudioEngine.PlaybackSpeed + def.NumericValue, 0.5, 2.0), 2));
                break;
            case CustomButtonKind.SetVolume:
                AudioEngine.Volume = (float)Math.Clamp(def.NumericValue / 100.0, 0.0, 1.5);
                ApplicationServices.ScheduleSaveSettings();
                StudioStageController.ShowToast(string.Format(Strings.ToastVolumePctFormat, (int)Math.Round(AudioEngine.Volume * 100)));
                break;
            case CustomButtonKind.StepVolume:
                AudioEngine.Volume = (float)Math.Clamp(AudioEngine.Volume + def.NumericValue / 100.0, 0.0, 1.5);
                ApplicationServices.ScheduleSaveSettings();
                StudioStageController.ShowToast(string.Format(Strings.ToastVolumePctFormat, (int)Math.Round(AudioEngine.Volume * 100)));
                break;
            case CustomButtonKind.QuickAbLoop:
                AudioEngine.SetQuickAbLoop(Math.Max(0.5, def.NumericValue));
                if (AudioEngine.LoopA is { } qa && AudioEngine.LoopB is { } qb)
                    StudioStageController.ShowToast($"A-B: {TrackItem.FormatTime(qa)} – {TrackItem.FormatTime(qb)}");
                break;
            case CustomButtonKind.StampHashtag:
                if (ResolveTargetTrack() is { } tagTrack)
                {
                    string tag = CustomButtonCatalog.NormalizeHashtag(def.TextValue);
                    if (!string.IsNullOrEmpty(tag))
                    {
                        string nextNote = ToggleHashtagInNote(tagTrack.Note, tag);
                        PlaylistService.SetTrackNote(tagTrack, nextNote);
                        StudioStageController.ShowToast($"{tag} → {tagTrack.DisplayTitle}");
                    }
                }
                break;
            case CustomButtonKind.AddToTargetPlaylist:
                if (ResolveTargetTrack() is { } addTrack && !string.IsNullOrWhiteSpace(def.TextValue))
                {
                    PlaylistDocument? targetPl = PlaylistService.Playlists.FirstOrDefault(p =>
                        string.Equals(p.Id, def.TextValue, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(p.Name, def.TextValue, StringComparison.OrdinalIgnoreCase));
                    if (targetPl is not null)
                    {
                        bool added = PlaylistService.AddTrack(targetPl, addTrack);
                        StudioStageController.ShowToast(added
                            ? string.Format(Strings.ToastTracksAddedToPlCountFormat, 1, targetPl.Name)
                            : string.Format(Strings.ToastSelectedAlreadyInPlFormat, targetPl.Name));
                    }
                }
                break;
            case CustomButtonKind.ApplyAudioProfile:
                if (!string.IsNullOrWhiteSpace(def.TextValue))
                {
                    if (StudioAudioEnhancerDsp.BuiltInPresets.Any(p => string.Equals(p, def.TextValue, StringComparison.OrdinalIgnoreCase)))
                    {
                        AudioEngine.Enhancer.ApplyPreset(def.TextValue);
                        StudioStageController.ShowToast($"{Strings.EqTabEnhancer}: {AudioEngine.Enhancer.ActivePreset}");
                    }
                    else
                    {
                        ApplyEqPreset(def.TextValue);
                    }
                }
                break;
        }
        return Task.CompletedTask;
    }

    static string ToggleHashtagInNote(string? existing, string tag)
    {
        List<string> tokens = string.IsNullOrWhiteSpace(existing)
            ? []
            : existing.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        int existingIdx = tokens.FindIndex(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
        if (existingIdx >= 0)
            tokens.RemoveAt(existingIdx);
        else
            tokens.Add(tag);
        return string.Join(' ', tokens);
    }

    static void ExecuteLiveBadgeAction(string actionId)
    {
        TrackItem? cur = ResolveTargetTrack();
        switch (actionId)
        {
            case CustomButtonCatalog.LiveGuid:
                if (cur is not null) StampAndCopyTrackGuid(cur);
                break;
            case CustomButtonCatalog.LiveFolder:
                if (cur is not null) WindowHostBridge.OpenInExplorer?.Invoke(cur.FilePath);
                break;
            case CustomButtonCatalog.LiveTitle:
                if (cur is not null)
                {
                    WindowHostBridge.CopyTextToClipboard?.Invoke(cur.DisplayTitle);
                    StudioStageController.ShowToast(string.Format(Strings.ToastCopiedItemFormat, cur.DisplayTitle));
                }
                break;
            case CustomButtonCatalog.LiveArtist:
                if (cur is not null && !string.IsNullOrWhiteSpace(cur.Artist))
                {
                    WindowHostBridge.CopyTextToClipboard?.Invoke(cur.Artist);
                    StudioStageController.ShowToast(string.Format(Strings.ToastCopiedItemFormat, cur.Artist));
                }
                break;
            case CustomButtonCatalog.LiveAlbum:
                if (cur is not null && !string.IsNullOrWhiteSpace(cur.Album))
                {
                    WindowHostBridge.CopyTextToClipboard?.Invoke(cur.Album);
                    StudioStageController.ShowToast(string.Format(Strings.ToastCopiedItemFormat, cur.Album));
                }
                break;
            case CustomButtonCatalog.LiveRating:
                if (cur is not null)
                {
                    int nextRating = (cur.Rating + 1) % 6;
                    StudioPlaylistController.RateTrackOrSelection(cur, nextRating);
                }
                break;
            case CustomButtonCatalog.LiveSpeed:
                SetPlaybackSpeed(1.0f);
                break;
            case CustomButtonCatalog.LiveSpeedStep:
                AudioEngine.PlaybackSpeedStep = 0.01f;
                ApplicationServices.ScheduleSaveSettings();
                StudioStageController.ShowToast(string.Format(Strings.ToastSpeedStepSetFormat, "0.01"));
                break;
            case CustomButtonCatalog.LivePitch:
                if (MathF.Abs(AudioEngine.PitchSemitones) > 0.01f)
                    SetPitchSemitones(0f);
                else
                    TogglePreservePitch();
                break;
            case CustomButtonCatalog.LiveVolume:
                ToggleMute();
                break;
            case CustomButtonCatalog.LiveDspMode:
                AudioEngine.Enhancer.CyclePreset(1);
                StudioStageController.ShowToast($"{Strings.EqTabEnhancer}: {AudioEngine.Enhancer.ActivePreset}");
                break;
            case CustomButtonCatalog.LivePosition:
                if (cur is not null)
                {
                    string ts = TrackItem.FormatTime(AudioEngine.Position);
                    WindowHostBridge.CopyTextToClipboard?.Invoke($"{cur.DisplayTitle} @ {ts}");
                    StudioStageController.ShowToast(string.Format(Strings.ToastTimestampCopiedFormat, ts));
                }
                break;
            case CustomButtonCatalog.LiveRemaining:
            case CustomButtonCatalog.LiveDuration:
                ToggleRemainingTimeDisplay();
                break;
            case CustomButtonCatalog.LiveAbLoop:
                AudioEngine.CycleAbLoop();
                break;
            case CustomButtonCatalog.LiveSubsong:
                AudioEngine.StepSubsong(+1);
                break;
            case CustomButtonCatalog.LiveSidecar:
                if (AudioEngine.ActiveSidecarBundle is { HasAny: true } sc)
                    DialogWindowState.OpenSidecar(sc.HasNfo ? "nfo" : "lyrics");
                else
                    StudioStageController.OpenPanel(LayoutService.PanelCulture);
                break;
            case CustomButtonCatalog.LiveSleep:
                CycleSleepTimer();
                break;
            case CustomButtonCatalog.LiveQueue:
                StudioStageController.OpenQueueWindow();
                break;
            case CustomButtonCatalog.LiveDecoder:
                if (cur is not null) OnNowMetaClick(cur);
                else StudioStageController.ToggleWindow(LayoutService.PanelEq);
                break;
            case CustomButtonCatalog.LiveVizMode:
                _ = CycleNextVisualizerModeAsync();
                break;
            case CustomButtonCatalog.LiveFormat:
                if (cur is not null) StudioStageController.OpenTrackInspector(cur);
                else StudioStageController.ToggleWindow(LayoutService.PanelCulture);
                break;
            default:
                StudioStageController.OpenPanel(LayoutService.PanelCulture);
                break;
        }
    }

    static Task RunAction(Action action) { action(); return Task.CompletedTask; }

    /// <summary>Builds a dynamic tooltip including adjacent track titles or active A-B loop range for a toolbar button.</summary>
    /// <param name="actionId">Toolbar action identifier.</param>
    /// <param name="label">Localized base button label.</param>
    /// <returns>Complete tooltip string.</returns>
    public static string BuildButtonTooltip(string actionId, string label)
    {
        if (actionId.StartsWith(CustomButtonCatalog.CustomPrefix, StringComparison.OrdinalIgnoreCase) &&
            CustomButtonCatalog.FindCustomButton(actionId) is { } customDef)
        {
            return CustomButtonCatalog.BuildButtonTooltip(customDef, LocManager.Current) + Strings.ToolbarDragHintSuffix;
        }
        if (actionId.StartsWith(CustomButtonCatalog.LivePrefix, StringComparison.OrdinalIgnoreCase))
        {
            var (_, liveTip) = CustomButtonCatalog.EvaluateLiveBadge(actionId, ResolveTargetTrack());
            return (!string.IsNullOrWhiteSpace(liveTip) ? liveTip : label) + Strings.ToolbarDragHintSuffix;
        }

        string extra = actionId switch
        {
            "next" when AudioEngine.PeekNextTrack() is { } nxt && SanitizeTooltipTitle(nxt.DisplayTitle) is { Length: > 0 } nt => $" ({nt})",
            "prev" when AudioEngine.PeekPreviousTrack() is { } prv && SanitizeTooltipTitle(prv.DisplayTitle) is { Length: > 0 } pt => $" ({pt})",
            "ab-loop" when AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b => $" ({TrackItem.FormatTime(a)}–{TrackItem.FormatTime(b)})",
            "ab-loop" when AudioEngine.LoopA is { } a => $" (A: {TrackItem.FormatTime(a)})",
            _ => string.Empty
        };
        return label + extra + Strings.ToolbarDragHintSuffix;
    }

    static string SanitizeTooltipTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        Span<char> buf = raw.Length <= 256 ? stackalloc char[raw.Length] : new char[raw.Length];
        int len = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat is UnicodeCategory.Format or UnicodeCategory.Control)
                continue;
            buf[len++] = c;
        }
        return new string(buf[..len]).Trim();
    }
    #endregion

    #region Transport, Speed, Sleep Timer, Seek & Volume
    /// <summary>Plays a track within the context of the currently filtered or active playlist.</summary>
    /// <param name="track">Track to start.</param>
    /// <returns>Completed task once playback begins.</returns>
    public static Task PlayTrackFromActivePlaylistAsync(TrackItem track)
    {
        PlaylistService.SetSelectedTrack(track);
        if (StudioStageController.ActivePlaylist is { } ap)
            PlaylistService.RecordPlaylistUsage(ap.Id);
        IReadOnlyList<TrackItem> list = StudioStageController.FilteredTracks.Count > 0
            ? StudioStageController.FilteredTracks
            : (StudioStageController.ActivePlaylist?.GetTracksSnapshot() ?? [track]);
        Log($"PlayTrackFromActivePlaylist requested; file='{track.FileName}'; contextCount={list.Count}; playlist='{StudioStageController.ActivePlaylist?.Name}'", isRun: IsLogEnabled);
        return AudioEngine.PlayFromListAsync(list, track, StudioStageController.ActivePlaylist?.Id);
    }

    /// <summary>Toggles playback, starting the selected or first filtered track if nothing is loaded.</summary>
    public static void TogglePlayPause()
    {
        if (AudioEngine.CurrentTrack is null)
        {
            if (StudioStageController.SelectedTrack is not null) { _ = PlayTrackFromActivePlaylistAsync(StudioStageController.SelectedTrack); return; }
            if (StudioStageController.FilteredTracks.Count > 0) { _ = PlayTrackFromActivePlaylistAsync(StudioStageController.FilteredTracks[0]); return; }
        }
        AudioEngine.TogglePlayPause();
        Log($"TogglePlayPause executed; isPlaying={AudioEngine.IsPlaying}; track='{AudioEngine.CurrentTrack?.FileName}'", isRun: IsLogEnabled);
    }

    /// <summary>Stops audio playback cleanly.</summary>
    public static void StopPlayback()
    {
        string? stoppedFile = AudioEngine.CurrentTrack?.FileName;
        AudioEngine.Stop();
        Log($"StopPlayback executed; previousTrack='{stoppedFile}'", isRun: IsLogEnabled);
    }

    /// <summary>Navigates to the previous track in the playback queue or history.</summary>
    public static Task PreviousTrackAsync() => AudioEngine.PreviousAsync();

    /// <summary>Navigates to the next track in the Up Next queue or active list.</summary>
    public static Task NextTrackAsync() => AudioEngine.NextAsync();

    /// <summary>Toggles shuffle playback mode.</summary>
    public static void ToggleShuffle()
    {
        AudioEngine.ToggleShuffle();
        Log($"Shuffle toggled; shuffle={AudioEngine.Shuffle}", isRun: IsLogEnabled);
    }

    /// <summary>Cycles repeat mode across Off, All, and One.</summary>
    public static void CycleRepeat()
    {
        AudioEngine.CycleRepeat();
        Log($"Repeat mode cycled; repeatMode={AppSettings.RepeatMode.Value}", isRun: IsLogEnabled);
    }

    /// <summary>Toggles audio mute state.</summary>
    public static void ToggleMute()
    {
        AudioEngine.ToggleMute();
        Log($"Mute toggled; isMuted={AudioEngine.IsMuted}", isRun: IsLogEnabled);
    }

    /// <summary>Toggles studio DIM volume attenuation.</summary>
    public static void ToggleDim()
    {
        bool dimmed = AudioEngine.ToggleDim();
        ApplicationServices.SaveSettings();
        int pct = (int)Math.Round(AudioEngine.Volume * 100);
        Log($"Studio DIM toggled; dimmed={dimmed}; effectiveVolumePct={pct}", isRun: IsLogEnabled);
        StudioStageController.ShowToast(string.Format(dimmed ? Strings.ToastDimOnFormat : Strings.ToastDimOffFormat, pct));
    }

    /// <summary>Toggles stop-after-current-track behavior.</summary>
    public static void ToggleStopAfterCurrentTrack()
    {
        AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack;
        StudioStageController.ShowToast(AudioEngine.StopAfterCurrentTrack ? Strings.ToastStopAfterEnabled : Strings.ToastStopAfterCanceled);
    }

    /// <summary>Truncates upcoming shuffled tracks after the current position after confirmation.</summary>
    public static void TruncateShuffleFutureFromUi()
    {
        int count = AudioEngine.ShuffleFutureCount;
        if (count <= 0) return;
        DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmDestructiveDefaultTitle,
            string.Format(Strings.ConfirmRemoveTracksMessageFormat, count),
            static () =>
            {
                int removed = AudioEngine.TruncateShuffleFuture();
                if (removed > 0)
                    StudioStageController.ShowToast(string.Format(Strings.ToastShuffleFutureClearedFormat, removed));
            });
    }

    /// <summary>Restarts the current track from zero and resumes playback if paused.</summary>
    public static void RestartCurrentTrack()
    {
        if (AudioEngine.CurrentTrack is null)
        {
            TogglePlayPause();
            return;
        }
        if (AudioEngine.CanSeek) AudioEngine.Seek(TimeSpan.Zero);
        if (!AudioEngine.IsPlaying) TogglePlayPause();
        StudioStageController.ShowToast(Strings.ToastRestartedFromZero);
    }

    /// <summary>Seeks to a cryptographically random position between 10% and 85% of the active track.</summary>
    public static void SeekRandomPosition()
    {
        if (!AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(4)) return;
        double ratio = RandomNumberGenerator.GetInt32(10, 86) / 100.0;
        AudioEngine.SeekNormalized(ratio);
        StudioStageController.ShowToast(string.Format(Strings.ToastRandomSeekPosFormat, TrackItem.FormatTime(AudioEngine.Position), (int)Math.Round(ratio * 100)));
    }

    /// <summary>Seeks near the end of the active track by <paramref name="secondsFromEnd"/>.</summary>
    /// <param name="secondsFromEnd">Seconds before the track end.</param>
    public static void SeekToOutro(double secondsFromEnd = 10)
    {
        if (!AudioEngine.CanSeek || AudioEngine.Duration.TotalSeconds <= 2) return;
        double target = Math.Max(0, AudioEngine.Duration.TotalSeconds - secondsFromEnd);
        AudioEngine.Seek(TimeSpan.FromSeconds(target));
        Log($"SeekToOutro executed; secondsFromEnd={secondsFromEnd:F1}; targetSec={target:F2}", isRun: IsLogEnabled);
        StudioStageController.ShowToast(string.Format(Strings.ToastJumpedOutroFormat, secondsFromEnd, TrackItem.FormatTime(TimeSpan.FromSeconds(target))));
    }

    /// <summary>Resumes playback from the last persisted track and position when present on disk.</summary>
    public static async Task ResumeLastTrackNowAsync()
    {
        (string Path, string Name, double PosSec)? info = StudioStageController.GetResumableLastTrackInfo();
        if (info is null) return;
        double targetSec = info.Value.PosSec;
        TrackItem? existing = PlaylistService.Playlists
            .SelectMany(static p => p.GetTracksSnapshot())
            .FirstOrDefault(t => string.Equals(t.FilePath, info.Value.Path, StringComparison.OrdinalIgnoreCase));
        TrackItem track = existing ?? TrackItem.FromFilePath(info.Value.Path);
        await AudioEngine.PlayTrackAsync(track);
        if (targetSec >= 2.0 && AudioEngine.CanSeek && AudioEngine.Duration.TotalSeconds > targetSec + 1.0)
            AudioEngine.Seek(TimeSpan.FromSeconds(targetSec));
        StudioStageController.ShowToast(string.Format(Strings.ToastResumingTrackFormat, track.DisplayTitle));
    }

    /// <summary>Updates playback speed multiplier and persists it in settings.</summary>
    /// <param name="rate">Target playback speed factor.</param>
    public static void SetPlaybackSpeed(float rate)
    {
        float previous = AudioEngine.PlaybackSpeed;
        AudioEngine.PlaybackSpeed = rate;
        ApplicationServices.SaveSettings();
        Log($"Playback speed changed; previous={previous:F3}; active={AudioEngine.PlaybackSpeed:F3}; preservePitch={AudioEngine.PreservePitchOnSpeed}", isRun: IsLogEnabled);
        StudioStageController.ShowToast(string.Format(Strings.ToastSpeedFormat, AudioEngine.PlaybackSpeed));
    }

    /// <summary>Adjusts playback speed in <see cref="AudioEngine.PlaybackSpeedStep"/> increments (default 0.01x) from mouse wheel input.</summary>
    public static void OnSpeedWheel(WheelEventArgs e)
    {
        StepPlaybackSpeed(e.DeltaY < 0 ? +1 : -1);
    }

    /// <summary>Configures or cancels the sleep timer countdown.</summary>
    /// <param name="minutes">Minutes remaining, or <see langword="null"/> to cancel.</param>
    public static void SetSleepTimer(int? minutes)
    {
        AudioEngine.SetSleepTimerMinutes(minutes);
        Log($"Sleep timer configured; minutes={(minutes?.ToString(CultureInfo.InvariantCulture) ?? "canceled")}", isRun: IsLogEnabled);
        StudioStageController.ShowToast(minutes is > 0 ? string.Format(Strings.ToastSleepTimerSetFormat, minutes) : Strings.ToastSleepTimerCanceled);
    }

    /// <summary>Cycles the sleep timer across 15m, 30m, 60m, and Off.</summary>
    public static void CycleSleepTimer(bool cancel = false)
    {
        if (cancel)
        {
            SetSleepTimer(null);
            return;
        }
        if (AudioEngine.SleepTimerRemaining is not { } rem) SetSleepTimer(15);
        else if (rem.TotalMinutes <= 16) SetSleepTimer(30);
        else if (rem.TotalMinutes <= 35) SetSleepTimer(60);
        else SetSleepTimer(null);
    }

    /// <summary>Extends an active sleep timer by <paramref name="addMinutes"/>.</summary>
    public static void ExtendSleepTimer(int addMinutes)
    {
        if (AudioEngine.SleepTimerRemaining is not { } rem) return;
        int nextMin = Math.Clamp((int)Math.Ceiling(rem.TotalMinutes) + addMinutes, 1, 240);
        AudioEngine.SetSleepTimerMinutes(nextMin);
        Log($"Sleep timer extended; addedMinutes={addMinutes}; totalMinutes={nextMin}", isRun: IsLogEnabled);
        StudioStageController.ShowToast(string.Format(Strings.ToastSleepTimerExtendedFormat, addMinutes, nextMin));
    }

    /// <summary>Adjusts an active sleep timer from mouse wheel input.</summary>
    public static void OnSleepTimerWheel(WheelEventArgs e)
    {
        if (AudioEngine.SleepTimerRemaining is not { } rem) return;
        int step = e.ShiftKey ? 1 : 5;
        int delta = e.DeltaY < 0 ? step : -step;
        int nextMin = Math.Clamp((int)Math.Ceiling(rem.TotalMinutes) + delta, 1, 240);
        AudioEngine.SetSleepTimerMinutes(nextMin);
        StudioStageController.ShowToast(string.Format(Strings.ToastSleepTimerShortFormat, nextMin));
    }

    /// <summary>Shifts or scales the active A-B loop range from mouse wheel input.</summary>
    public static void OnAbChipWheel(WheelEventArgs e)
    {
        if (AudioEngine.LoopA is null || AudioEngine.LoopB is null) return;
        if (e.ShiftKey)
            AudioEngine.ScaleAbLoop(e.DeltaY < 0 ? 2.0 : 0.5);
        else
            AudioEngine.ShiftAbLoop(e.DeltaY < 0 ? 2.0 : -2.0);
        if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b)
            StudioStageController.ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}");
    }

    /// <summary>Clears the active A-B loop when middle-clicked.</summary>
    public static void OnAbChipAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.LoopA is not null)
        {
            AudioEngine.ClearAbLoop();
            StudioStageController.ShowToast(Strings.ToastAbLoopCleared);
        }
    }

    /// <summary>Seeks to loop point A, or exports the A-B segment as WAV on Shift+Click.</summary>
    public static async Task OnAbChipClickAsync(MouseEventArgs e, TimeSpan loopA)
    {
        if (e.ShiftKey && AudioEngine.CurrentTrack is { } cur && AudioEngine.LoopB is not null)
        {
            await StudioPlaylistController.ExportTrackToWavAsync(cur, AudioEngine.LoopA, AudioEngine.LoopB);
            return;
        }
        AudioEngine.Seek(loopA);
        StudioStageController.ShowToast(string.Format(Strings.ToastAbPointAFormat, TrackItem.FormatTime(loopA)));
    }

    /// <summary>Returns the concise label displayed on the A-B loop toolbar button.</summary>
    public static string GetAbLoopButtonLabel()
    {
        if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b)
            return $"{TrackItem.FormatTime(a)}–{TrackItem.FormatTime(b)}";
        if (AudioEngine.LoopA is { } onlyA)
            return $"A {TrackItem.FormatTime(onlyA)}";
        return "A-B";
    }

    /// <summary>Copies track title, path (Shift), or opens folder (Alt) when clicking the Player title.</summary>
    public static void OnNowTitleClick(MouseEventArgs e)
    {
        if (AudioEngine.CurrentTrack is not { } cur) return;
        if (e.AltKey)
        {
            WindowHostBridge.OpenInExplorer?.Invoke(cur.FilePath);
            StudioStageController.ShowToast(string.Format(Strings.ToastRevealedInFolderFormat, cur.FileName));
            return;
        }
        if (e.ShiftKey)
        {
            StudioPlaylistController.CopyTrackPathsToClipboard([cur]);
            return;
        }
        CopyCurrentTrackTitle();
    }

    /// <summary>Opens the Culture &amp; Inspector panel when middle-clicking the Player title.</summary>
    public static void OnNowTitleAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.CurrentTrack is { } cur)
            StudioStageController.OpenTrackInspector(cur);
    }

    /// <summary>Copies the active track artist and title to the clipboard.</summary>
    public static void CopyCurrentTrackTitle()
    {
        if (AudioEngine.CurrentTrack is not { } cur) return;
        string text = string.IsNullOrWhiteSpace(cur.Artist) ? cur.DisplayTitle : $"{cur.Artist} - {cur.DisplayTitle}";
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        StudioStageController.ShowToast(string.Format(Strings.ToastCopiedItemFormat, text));
    }

    /// <summary>Toggles Tracker or Equalizer when clicking the decoder metadata line.</summary>
    public static void OnNowMetaClick(TrackItem cur)
    {
        if (cur.Category == AudioFormatCategory.Keygen)
            StudioStageController.ToggleWindow(LayoutService.PanelTracker);
        else
            StudioStageController.ToggleWindow(LayoutService.PanelEq);
    }

    /// <summary>Adjusts master volume from mouse wheel input using exact <see cref="float"/> <see cref="AudioEngine.VolumeWheelStep"/> without artificial decimal truncation.</summary>
    public static void OnVolumeWheel(WheelEventArgs e)
    {
        float baseStep = AudioEngine.VolumeWheelStep;
        float step = e.ShiftKey ? baseStep * 0.2f : baseStep;
        float delta = e.DeltaY < 0 ? step : -step;
        StepMasterVolume(delta, showToast: false);
    }

    /// <summary>Applies master volume slider changes (0–150%).</summary>
    public static void OnVolumeInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float pct))
        {
            AudioEngine.Volume = pct / 100f;
            ApplicationServices.SaveSettings();
        }
    }

    /// <summary>Handles clicks on the volume percentage readout (normal reset, Shift boost, Alt DIM).</summary>
    public static void OnVolumePctClick(MouseEventArgs e)
    {
        if (e.AltKey) { ToggleDim(); return; }
        if (e.ShiftKey)
        {
            AudioEngine.Volume = MathF.Abs(AudioEngine.Volume - 1.25f) < 0.02f ? 1.0f : 1.25f;
            ApplicationServices.SaveSettings();
            StudioStageController.ShowToast(AudioEngine.Volume > 1.05f ? Strings.ToastPreampBoost125 : string.Format(Strings.ToastVolumePctFormat, 100));
            return;
        }
        ResetVolumeQuick();
    }

    /// <summary>Toggles volume between 100% and 85%.</summary>
    public static void ResetVolumeQuick()
    {
        AudioEngine.Volume = MathF.Abs(AudioEngine.Volume - 1.0f) < 0.02f ? 0.85f : 1.0f;
        ApplicationServices.SaveSettings();
        StudioStageController.ShowToast(string.Format(Strings.ToastVolumePctFormat, (int)Math.Round(AudioEngine.Volume * 100)));
    }

    /// <summary>Steps playback position from mouse wheel input over the seek bar.</summary>
    public static void OnSeekWheel(WheelEventArgs e)
    {
        if (!AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero) return;
        double step = e.ShiftKey ? 1.0 : 5.0;
        AudioEngine.Seek(AudioEngine.Position + TimeSpan.FromSeconds(e.DeltaY < 0 ? step : -step));
    }

    /// <summary>Jumps to start or midpoint (Shift) when middle-clicking the seek bar.</summary>
    public static void OnSeekAuxClick(MouseEventArgs e)
    {
        if (e.Button != 1 || !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero) return;
        if (e.ShiftKey)
        {
            AudioEngine.Seek(TimeSpan.FromSeconds(AudioEngine.Duration.TotalSeconds * 0.5));
            StudioStageController.ShowToast(Strings.ToastJumpedMidpoint);
        }
        else
        {
            AudioEngine.Seek(TimeSpan.Zero);
            StudioStageController.ShowToast(Strings.ToastRewoundZero);
        }
    }

    /// <summary>Captures Shift/Alt modifiers prior to a seek slider input change.</summary>
    public static void OnSeekPointerDown(PointerEventArgs e)
    {
        _pendingSeekShift = e.ShiftKey;
        _pendingSeekAlt = e.AltKey;
    }

    /// <summary>Seeks, places an A-B point (Shift), or drops a bookmark (Alt) from the seek slider.</summary>
    public static void OnSeekInput(ChangeEventArgs e)
    {
        bool isShift = _pendingSeekShift;
        bool isAlt = _pendingSeekAlt;
        _pendingSeekShift = false;
        _pendingSeekAlt = false;

        if (!double.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
            return;

        double ratio = Math.Clamp(val / 1000.0, 0, 1);
        if (AudioEngine.Duration > TimeSpan.Zero && (isShift || isAlt))
        {
            TimeSpan target = TimeSpan.FromSeconds(ratio * AudioEngine.Duration.TotalSeconds);
            if (isAlt && AudioEngine.CurrentTrack is { } cur)
            {
                TrackCueBookmark bm = PlaylistService.AddTrackBookmark(cur, target.TotalSeconds);
                StudioStageController.ShowToast(string.Format(Strings.ToastBookmarkAddedSimpleFormat, bm.Label));
                return;
            }
            if (isShift)
            {
                string st = AudioEngine.SetAbPointAt(target);
                if (st == "A" && AudioEngine.LoopA is { } la)
                    StudioStageController.ShowToast(string.Format(Strings.ToastAbPointAFormat, TrackItem.FormatTime(la)));
                else if (st == "AB" && AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b)
                    StudioStageController.ShowToast(string.Format(Strings.ToastAbLoopRangeFormat, TrackItem.FormatTime(a), TrackItem.FormatTime(b)));
                return;
            }
        }

        AudioEngine.SeekNormalized(ratio);
    }

    /// <summary>Toggles right-hand clock display between total duration and remaining time.</summary>
    public static void ToggleRemainingTimeDisplay()
    {
        AppSettings.ShowRemainingTime.Value = !AppSettings.ShowRemainingTime.Value;
        ApplicationServices.SaveSettings();
        MainEvents.Trigger("OnAppStateSynced");
    }

    /// <summary>Formats total or remaining track duration for the Player deck clock.</summary>
    /// <param name="displayPosition">Current displayed playback position.</param>
    /// <returns>Formatted duration or negative remaining time string.</returns>
    public static string FormatRightDurationText(TimeSpan displayPosition)
    {
        TimeSpan dur = AudioEngine.Duration;
        if (!AppSettings.ShowRemainingTime.Value || dur <= TimeSpan.Zero)
            return TrackItem.FormatTime(dur);
        TimeSpan rem = dur - displayPosition;
        if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;
        return "-" + TrackItem.FormatTime(rem);
    }

    /// <summary>Copies the active timestamp or adds a quick bookmark (Shift) when clicking the left clock.</summary>
    public static void OnLeftTimeClick(MouseEventArgs e)
    {
        if (AudioEngine.CurrentTrack is not { } cur) return;
        if (e.ShiftKey)
        {
            StudioPlaylistController.AddCurrentTrackBookmark();
            return;
        }
        string ts = TrackItem.FormatTime(AudioEngine.Position);
        WindowHostBridge.CopyTextToClipboard?.Invoke($"{cur.DisplayTitle} @ {ts}");
        StudioStageController.ShowToast(string.Format(Strings.ToastTimestampCopiedFormat, ts));
    }

    /// <summary>Formats total duration of tracks inside the Up Next queue.</summary>
    public static string FormatUpNextTotalDuration()
    {
        double totalSec = 0;
        foreach (TrackItem t in AudioEngine.UpNextQueue)
        {
            if (t.DurationSeconds > 0) totalSec += t.DurationSeconds;
        }
        return totalSec >= 1.0 ? TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec)) : string.Empty;
    }

    /// <summary>Builds the preview tooltip text for the Up Next queue badge.</summary>
    public static string BuildUpNextTooltip()
    {
        IReadOnlyList<TrackItem> q = AudioEngine.UpNextQueue;
        if (q.Count == 0) return Strings.UpNextEmptyTooltip;
        string dur = FormatUpNextTotalDuration();
        string head = string.IsNullOrEmpty(dur)
            ? string.Format(Strings.UpNextHeadCountFormat, q.Count)
            : string.Format(Strings.UpNextHeadCountDurFormat, q.Count, dur);
        string preview = string.Join(" → ", q.Take(3).Select(static (t, i) => $"{i + 1}. {t.DisplayTitle}"));
        if (q.Count > 3) preview += $" (+{q.Count - 3})";
        return string.Format(Strings.UpNextTooltipFormat, head, preview);
    }

    /// <summary>Advances to the next queued track when middle-clicking the Up Next badge.</summary>
    public static async Task OnUpNextPillAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.UpNextQueue.Count > 0)
            await AudioEngine.NextAsync();
    }

    /// <summary>Updates Windows taskbar progress indicator and SMTC metadata.</summary>
    public static void SyncTaskbarIndicator()
    {
        TrackItem? cur = AudioEngine.CurrentTrack;
        string title = cur is not null ? $"MyCoolPlayer — {cur.DisplayTitle}" : "MyCoolPlayer";
        double ratio = AudioEngine.Duration.TotalSeconds > 0.1
            ? Math.Clamp(AudioEngine.Position.TotalSeconds / AudioEngine.Duration.TotalSeconds, 0.0, 1.0)
            : 0.0;
        int state = cur is null ? 0 : (AudioEngine.IsPlaying ? 1 : 2);
        WindowHostBridge.UpdateTaskbarStatus?.Invoke(title, ratio, state);
        string smtcArtist = cur is null
            ? string.Empty
            : (!string.IsNullOrWhiteSpace(cur.Artist) ? cur.Artist : $"{FormatCatalog.GetCategoryDisplayName(cur.Category)} · {cur.FormatBadge}");
        WindowHostBridge.UpdateMediaSessionMetadata?.Invoke(cur?.DisplayTitle ?? string.Empty, smtcArtist, state);
    }
    #endregion

    #region Visualizer Modes & Player Controls
    /// <summary>Changes the active Player deck visualizer mode and emits config notification.</summary>
    public static Task SelectVisualizerModeAsync(string modeId)
    {
        string previous = SelectedVisualizerMode;
        SelectedVisualizerMode = modeId;
        LayoutService.SetVisualizerSlotMode(null, modeId);
        ApplicationServices.SaveSettings();
        MainEvents.Trigger("OnVisualizerConfigChanged");
        if (!string.Equals(previous, modeId, StringComparison.OrdinalIgnoreCase))
            Log($"Player visualizer mode changed; previous={previous}; active={modeId}", isRun: IsLogEnabled);
        return Task.CompletedTask;
    }

    /// <summary>Advances to the next Player visualizer mode.</summary>
    public static Task CycleNextVisualizerModeAsync() => CycleVisualizerModeStepAsync(1);

    static async Task CycleVisualizerModeStepAsync(int step)
    {
        int curIdx = Array.FindIndex(VisualizerModes, m => string.Equals(m.Id, SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase));
        if (curIdx < 0) curIdx = 0;
        var next = VisualizerModes[(curIdx + step + VisualizerModes.Length) % VisualizerModes.Length];
        await SelectVisualizerModeAsync(next.Id);
        StudioStageController.ShowToast(string.Format(Strings.ToastVisualizerModeFormat, next.Label()));
    }

    /// <summary>Cycles Player visualizer modes from mouse wheel input over the mode bar.</summary>
    public static async Task OnVisualizerModesWheel(WheelEventArgs e)
    {
        int curIdx = Array.FindIndex(VisualizerModes, m => string.Equals(m.Id, SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase));
        if (curIdx < 0) curIdx = 0;
        int step = e.DeltaY < 0 ? -1 : 1;
        var next = VisualizerModes[(curIdx + step + VisualizerModes.Length) % VisualizerModes.Length];
        await SelectVisualizerModeAsync(next.Id);
        StudioStageController.ShowToast(string.Format(Strings.ToastVisualizerModeFormat, next.Label()));
    }

    /// <summary>Adjusts visualizer sensitivity multiplier from mouse wheel input over the canvas.</summary>
    public static void OnVisualizerWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.15f : -0.15f;
        VisualizerSensitivity = MathF.Round(Math.Clamp(VisualizerSensitivity + delta, 0.60f, 3.00f), 2);
        AppSettings.VisualizerSensitivity.Value = VisualizerSensitivity;
        ApplicationServices.SaveSettings();
        StudioStageController.ShowToast(string.Format(Strings.ToastSensitivityFormat, VisualizerSensitivity));
    }

    /// <summary>Toggles peak-hold bars when middle-clicking the visualizer canvas.</summary>
    public static async Task OnVisualizerAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1)
            await ToggleVisualizerPeakHoldAsync();
    }

    /// <summary>Toggles peak-hold retention on spectrum bars and notifies canvases.</summary>
    public static Task ToggleVisualizerPeakHoldAsync()
    {
        AppSettings.VisualizerPeakHold.Value = !AppSettings.VisualizerPeakHold.Value;
        ApplicationServices.SaveSettings();
        MainEvents.Trigger("OnVisualizerConfigChanged");
        StudioStageController.ShowToast(AppSettings.VisualizerPeakHold.Value ? Strings.ToastPeakHoldOn : Strings.ToastPeakHoldOff);
        return Task.CompletedTask;
    }

    /// <summary>Updates visualizer target FPS (30 or 60).</summary>
    public static void SetVisualizerFps(int fps)
    {
        AppSettings.VisualizerFps.Value = fps <= 30 ? 30 : 60;
        ApplicationServices.SaveSettings();
        StudioStageController.ShowToast(string.Format(Strings.ToastVisualizerFpsFormat, AppSettings.VisualizerFps.Value));
    }

    /// <summary>Applies visualizer sensitivity slider changes.</summary>
    public static void OnSensitivityInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
        {
            VisualizerSensitivity = Math.Clamp(val, 0.5f, 3.5f);
            ApplicationServices.SaveSettings();
            MainEvents.Trigger("OnAppStateSynced");
        }
    }

    /// <summary>Resets visualizer sensitivity back to 1.65x.</summary>
    public static void ResetVisualizerSensitivity()
    {
        VisualizerSensitivity = 1.65f;
        ApplicationServices.SaveSettings();
        MainEvents.Trigger("OnAppStateSynced");
        Log("Visualizer sensitivity reset to 1.65x", isRun: IsLogEnabled);
        StudioStageController.ShowToast(Strings.ToastVisualizerSensReset);
    }

    /// <summary>Updates the Player deck phase projection variant and notifies listeners.</summary>
    public static void SelectPlayerPhaseVariant(string variantId)
    {
        string previous = PlayerPhaseVariant;
        PlayerPhaseVariant = variantId;
        Log($"Player phase projection variant changed; previous={previous}; active={variantId}; visualizerMode={SelectedVisualizerMode}", isRun: IsLogEnabled);
        MainEvents.Trigger("OnVisualizerConfigChanged");
    }

    /// <summary>Updates Chip Lab mathematical visualizer mode and notifies Chip Lab.</summary>
    public static Task HandleChipLabCanvasModeChangedAsync(string modeId)
    {
        string previous = SelectedChipLabCanvasMode;
        SelectedChipLabCanvasMode = modeId;
        Log($"Chip Lab visualizer mode changed; previous={previous}; active={modeId}; phaseVariant={SelectedChipLabPhaseVariant}", isRun: IsLogEnabled);
        MainEvents.Trigger("OnVisualizerConfigChanged");
        return Task.CompletedTask;
    }

    /// <summary>Updates Chip Lab phase projection variant and notifies Chip Lab.</summary>
    public static Task HandleChipLabPhaseVariantChangedAsync(string variantId)
    {
        string previous = SelectedChipLabPhaseVariant;
        SelectedChipLabPhaseVariant = variantId;
        Log($"Chip Lab phase projection variant changed; previous={previous}; active={variantId}; canvasMode={SelectedChipLabCanvasMode}", isRun: IsLogEnabled);
        MainEvents.Trigger("OnVisualizerConfigChanged");
        return Task.CompletedTask;
    }
    #endregion

    #region Equalizer & Output Controls
    /// <summary>Applies a built-in or custom equalizer preset.</summary>
    public static void ApplyEqPreset(string preset)
    {
        AudioEngine.Equalizer.Bypassed = false;
        AudioEngine.Equalizer.ApplyPreset(preset);
        AudioEngine.Equalizer.Enabled = preset != "Flat";
        AudioEngine.Equalizer.SaveToSettings();
        Log($"EQ preset applied; preset='{preset}'; enabled={AudioEngine.Equalizer.Enabled}", isRun: IsLogEnabled);
        StudioStageController.NotifyStageStateChanged();
    }

    /// <summary>Toggles equalizer A/B bypass without modifying band gains.</summary>
    public static void ToggleEqBypass()
    {
        AudioEngine.Equalizer.Bypassed = !AudioEngine.Equalizer.Bypassed;
        Log($"EQ A/B bypass toggled; bypassed={AudioEngine.Equalizer.Bypassed}; activePreset='{AudioEngine.Equalizer.ActivePreset}'", isRun: IsLogEnabled);
        StudioStageController.ShowToast(AudioEngine.Equalizer.Bypassed ? Strings.ToastEqBypassRaw : Strings.ToastEqBypassActive);
        StudioStageController.NotifyStageStateChanged();
    }

    /// <summary>Resets a single equalizer band to 0 dB.</summary>
    public static void ResetEqBand(int band)
    {
        AudioEngine.Equalizer.SetGain(band, 0f);
        AudioEngine.Equalizer.SaveToSettings();
        Log($"EQ band reset to 0 dB; band={band}", isRun: IsLogEnabled);
        StudioStageController.NotifyStageStateChanged();
    }

    /// <summary>Saves the current equalizer curve under <paramref name="name"/>.</summary>
    public static void SaveCustomEqPresetByName(string name)
    {
        _newEqPresetName = name;
        SaveCustomEqPreset();
    }

    /// <summary>Saves the pending custom equalizer preset name.</summary>
    public static void SaveCustomEqPreset()
    {
        string name = _newEqPresetName.Trim();
        if (name.Length == 0) return;
        bool saved = AudioEngine.Equalizer.SaveCustomPreset(name);
        Log($"SaveCustomEqPreset executed; name='{name}'; saved={saved}", isRun: IsLogEnabled);
        if (saved)
        {
            _newEqPresetName = string.Empty;
            StudioStageController.ShowToast(string.Format(Strings.ToastEqPresetSavedFormat, name));
        }
        else
        {
            StudioStageController.ShowToast(Strings.ToastEqInvalidPresetName);
        }
    }

    /// <summary>Deletes a saved custom equalizer preset after confirmation.</summary>
    public static void DeleteCustomEqPreset(string name)
    {
        DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmDeletePresetTitle,
            string.Format(Strings.ConfirmDeletePresetMessageFormat, name),
            () =>
            {
                bool deleted = AudioEngine.Equalizer.DeleteCustomPreset(name);
                Log($"DeleteCustomEqPreset executed; name='{name}'; deleted={deleted}", isRun: IsLogEnabled);
                if (deleted)
                    StudioStageController.ShowToast(string.Format(Strings.ToastEqPresetDeletedFormat, name));
            });
    }

    /// <summary>Updates a single equalizer band gain from slider input.</summary>
    public static void OnEqBandInput(int band, ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float db))
        {
            AudioEngine.Equalizer.Enabled = true;
            AudioEngine.Equalizer.SetGain(band, db);
            AudioEngine.Equalizer.SaveToSettings();
        }
    }

    /// <summary>Adjusts one or all (Shift) equalizer bands from mouse wheel input.</summary>
    public static void OnEqBandWheel(int band, WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.5f : -0.5f;
        if (e.ShiftKey)
        {
            AudioEngine.Equalizer.Enabled = true;
            AudioEngine.Equalizer.ShiftAllGains(delta);
            StudioStageController.ShowToast(string.Format(Strings.ToastAllEqBandsDeltaFormat, delta));
            return;
        }
        float next = MathF.Round(Math.Clamp(AudioEngine.Equalizer.GetGain(band) + delta, -12f, 12f) * 2f) / 2f;
        AudioEngine.Equalizer.Enabled = true;
        AudioEngine.Equalizer.SetGain(band, next);
        AudioEngine.Equalizer.SaveToSettings();
    }

    /// <summary>Updates equalizer preamp gain from slider input.</summary>
    public static void OnEqPreampInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float db))
        {
            AudioEngine.Equalizer.PreampDb = Math.Clamp(db, -6f, 6f);
            AudioEngine.Equalizer.SaveToSettings();
        }
    }

    /// <summary>Adjusts equalizer preamp gain from mouse wheel input.</summary>
    public static void OnEqPreampWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.5f : -0.5f;
        AudioEngine.Equalizer.PreampDb = MathF.Round(Math.Clamp(AudioEngine.Equalizer.PreampDb + delta, -6f, 6f) * 2f) / 2f;
        AudioEngine.Equalizer.SaveToSettings();
    }

    /// <summary>Resets equalizer preamp gain to 0 dB.</summary>
    public static void ResetEqPreamp()
    {
        AudioEngine.Equalizer.PreampDb = 0f;
        AudioEngine.Equalizer.SaveToSettings();
    }

    /// <summary>Updates stereo balance from slider input.</summary>
    public static void OnStereoBalanceInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
        {
            AudioEngine.Equalizer.Balance = Math.Clamp(val, -1f, 1f);
            AudioEngine.Equalizer.SaveToSettings();
        }
    }

    /// <summary>Adjusts stereo balance from mouse wheel input.</summary>
    public static void OnStereoBalanceWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.05f : -0.05f;
        AudioEngine.Equalizer.Balance = MathF.Round(Math.Clamp(AudioEngine.Equalizer.Balance + delta, -1f, 1f) * 20f) / 20f;
        AudioEngine.Equalizer.SaveToSettings();
    }

    /// <summary>Centers stereo balance.</summary>
    public static void ResetStereoBalance()
    {
        AudioEngine.Equalizer.Balance = 0f;
        AudioEngine.Equalizer.SaveToSettings();
    }

    /// <summary>Sets stereo width multiplier and persists it.</summary>
    public static void SetStereoWidth(float width)
    {
        AudioEngine.Equalizer.StereoWidth = Math.Clamp(width, 0f, 1.5f);
        AudioEngine.Equalizer.SaveToSettings();
        string lbl = StereoWidthPresets.FirstOrDefault(p => MathF.Abs(p.Width - width) < 0.05f).Label ?? $"{(int)(width * 100)}%";
        Log($"Stereo width updated; activeWidth={AudioEngine.Equalizer.StereoWidth:F2}; label='{lbl}'", isRun: IsLogEnabled);
        StudioStageController.ShowToast(string.Format(Strings.ToastStereoWidthFormat, lbl));
    }

    /// <summary>Steps stereo width across configured presets from mouse wheel input.</summary>
    public static void OnStereoWidthWheel(WheelEventArgs e)
    {
        int curIdx = 2;
        float bestDiff = float.MaxValue;
        var presets = StereoWidthPresets;
        for (int i = 0; i < presets.Length; i++)
        {
            float d = MathF.Abs(AudioEngine.Equalizer.StereoWidth - presets[i].Width);
            if (d < bestDiff) { bestDiff = d; curIdx = i; }
        }
        int nextIdx = Math.Clamp(curIdx + (e.DeltaY < 0 ? 1 : -1), 0, presets.Length - 1);
        if (nextIdx != curIdx)
            SetStereoWidth(presets[nextIdx].Width);
    }

    /// <summary>Cycles equalizer preset forward or backward.</summary>
    public static void CycleEqPreset(int step = 1)
    {
        string preset = AudioEngine.Equalizer.CyclePreset(step);
        Log($"EQ preset cycled; step={step}; activePreset='{preset}'", isRun: IsLogEnabled);
        StudioStageController.ShowToast(string.Format(Strings.ToastEqPresetActiveFormat, preset));
    }

    /// <summary>Applies automatic negative preamp headroom compensation.</summary>
    public static void ApplyEqAutoHeadroom()
    {
        float p = AudioEngine.Equalizer.ApplyAutoHeadroom();
        StudioStageController.ShowToast(string.Format(Strings.ToastAutoHeadroomFormat, p));
    }

    /// <summary>Toggles bypass on click or applies auto-headroom on Shift+Click over the EQ curve.</summary>
    public static void OnEqCurveClick(MouseEventArgs e)
    {
        if (e.ShiftKey) { ApplyEqAutoHeadroom(); return; }
        ToggleEqBypass();
    }

    /// <summary>Scales all equalizer band gains by <paramref name="factor"/>.</summary>
    public static void ScaleEqCurve(float factor)
    {
        AudioEngine.Equalizer.ScaleAllGains(factor);
        StudioStageController.ShowToast(string.Format(factor < 1f ? Strings.ToastEqCurveSoftenedFormat : Strings.ToastEqCurveBoostedFormat, factor));
        StudioStageController.NotifyStageStateChanged();
    }

    /// <summary>Inverts all equalizer band gains.</summary>
    public static void InvertEqCurve()
    {
        AudioEngine.Equalizer.InvertCurve();
        StudioStageController.ShowToast(Strings.ToastEqCurveInverted);
        StudioStageController.NotifyStageStateChanged();
    }

    /// <summary>Copies the current equalizer curve to the clipboard.</summary>
    public static void CopyEqToClipboard()
    {
        WindowHostBridge.CopyTextToClipboard?.Invoke(AudioEngine.Equalizer.ExportToString());
        StudioStageController.ShowToast(Strings.ToastEqCopiedClipboard);
    }

    /// <summary>Imports an equalizer curve from clipboard text.</summary>
    public static async Task PasteEqFromClipboardAsync()
    {
        if (WindowHostBridge.ReadClipboardTextAsync is null) return;
        string raw = await WindowHostBridge.ReadClipboardTextAsync();
        if (AudioEngine.Equalizer.TryImportFromString(raw))
        {
            StudioStageController.ShowToast(Strings.ToastEqPastedClipboard);
            StudioStageController.NotifyStageStateChanged();
        }
        else
        {
            StudioStageController.ShowToast(Strings.ToastEqInvalidClipboard);
        }
    }

    /// <summary>Resets equalizer gains, preamp, balance, stereo width, and bypass state after confirmation.</summary>
    public static void ResetAllEqSettings()
    {
        DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmResetValuesTitle,
            string.Format(Strings.ConfirmResetValuesMessageFormat, Strings.EqTabBands),
            static () =>
            {
                AudioEngine.Equalizer.Bypassed = false;
                AudioEngine.Equalizer.ApplyPreset("Flat");
                AudioEngine.Equalizer.PreampDb = 0f;
                AudioEngine.Equalizer.Balance = 0f;
                AudioEngine.Equalizer.StereoWidth = 1.0f;
                AudioEngine.Equalizer.SaveToSettings();
                StudioStageController.ShowToast(Strings.ToastEqAllReset);
            });
    }

    /// <summary>Switches the active audio output device.</summary>
    public static void OnOutputDeviceChanged(ChangeEventArgs e)
    {
        string id = e.Value?.ToString() ?? string.Empty;
        AudioEngine.SetOutputDevice(id);
        string name = StudioStageController.AvailableOutputDevices.FirstOrDefault(d => d.Id == id)?.Name ?? Strings.DefaultAudioDevice;
        Log($"Audio output device selected; deviceId='{id}'; deviceName='{name}'", isRun: IsLogEnabled);
        StudioStageController.ShowToast(string.Format(Strings.ToastOutputDeviceFormat, name));
    }

    /// <summary>Configures track-transition crossfade duration in seconds.</summary>
    public static void SetCrossfadeSeconds(float sec)
    {
        AudioEngine.CrossfadeSeconds = sec;
        Log($"Crossfade duration updated; seconds={sec:F1}", isRun: IsLogEnabled);
        StudioStageController.ShowToast(sec > 0f ? string.Format(Strings.ToastCrossfadeSecFormat, sec) : Strings.ToastCrossfadeOff);
    }

    /// <summary>Returns true when stereo width is non-mono.</summary>
    public static bool IsCurrentAudioStereo() => AudioEngine.Equalizer.StereoWidth > 0.01f;
    #endregion

    #region Passport, Culture & Chip Lab Actions
    /// <summary>Refreshes the cached Player Format Passport pill and Chip Lab badge.</summary>
    public static void RefreshPlayerPassportState(bool forceRebuild = false)
    {
        TrackItem? cur = AudioEngine.CurrentTrack;
        string cacheKey = $"{cur?.FilePath ?? string.Empty}|{AudioEngine.CurrentSubsong}|{AudioEngine.ActiveDecoderName}|{AudioEngine.IsLoading}|{LocManager.Current}|{(int)AudioEngine.Duration.TotalSeconds}";
        if (!forceRebuild && string.Equals(_playerPassportCacheKey, cacheKey, StringComparison.Ordinal))
            return;

        _playerPassportCacheKey = cacheKey;
        if (cur is null)
        {
            CurrentPlayerPassport = null;
            return;
        }

        RichCultureSnapshot? live = AudioEngine.GetRichCultureMetadata();
        string ext = cur.Extension ?? string.Empty;
        FormatCultureEntry? encyclopedia = !string.IsNullOrWhiteSpace(live?.FormatKey)
            ? FormatCultureCatalog.GetByFormatKey(live.FormatKey) ?? FormatCultureCatalog.GetByExtension(ext)
            : FormatCultureCatalog.GetByExtension(ext);

        string? passportLabel = null;
        if (encyclopedia is not null || live is not null)
        {
            string formatLabel = !string.IsNullOrWhiteSpace(cur.FormatBadge)
                ? cur.FormatBadge.Trim().ToUpperInvariant()
                : (!string.IsNullOrWhiteSpace(live?.FormatKey)
                    ? live.FormatKey.Trim().ToUpperInvariant()
                    : (encyclopedia?.FormatKey.ToUpperInvariant() ?? string.Empty));

            List<string> parts = [];
            if (!string.IsNullOrEmpty(formatLabel)) parts.Add(formatLabel);
            if (cur.BitrateKbps > 0)
                parts.Add($"{cur.BitrateKbps}k");
            else if (cur.Year is >= 1950 and <= 2100)
                parts.Add(cur.Year.ToString(CultureInfo.InvariantCulture));
            if (parts.Count > 0)
                passportLabel = string.Join(" · ", parts);
        }

        int chipChannelCount = AudioEngine.GetChipChannels().Count;
        int hardwareOptionCount = AudioEngine.GetHardwareOptions().Count;
        bool hasMathTelemetry = AudioEngine.GetMathWaveTelemetry() is not null;
        string? chipBadgeLabel = null;
        if (chipChannelCount > 0 || hardwareOptionCount > 0 || hasMathTelemetry)
        {
            int activeChannels = chipChannelCount > 0 ? chipChannelCount : AudioEngine.ActiveChipVoiceCount;
            chipBadgeLabel = activeChannels > 0 ? $"{activeChannels} CH" : "LAB";
        }

        CurrentPlayerPassport = passportLabel is not null || chipBadgeLabel is not null
            ? new PlayerPassportState(passportLabel, chipBadgeLabel)
            : null;
        Log($"Player passport refreshed; file='{cur.FileName}'; force={forceRebuild}; passport='{passportLabel}'; chipBadge='{chipBadgeLabel}'", isRun: IsLogEnabled);
    }

    /// <summary>Builds or returns the cached <see cref="CulturePanelViewModel"/> for the currently inspected or playing track.</summary>
    public static CulturePanelViewModel? GetOrBuildCultureModel(bool forceRebuild = false)
    {
        TrackItem? target = StudioStageController.ResolveInspectedOrCurrentTrack();
        bool isPlayingTarget = target is not null && AudioEngine.CurrentTrack is not null &&
            string.Equals(target.FilePath, AudioEngine.CurrentTrack.FilePath, StringComparison.OrdinalIgnoreCase);

        TrackCoverArt? art = isPlayingTarget
            ? (AudioEngine.ActiveArt ?? StudioStageController.InspectedCoverArt)
            : StudioStageController.InspectedCoverArt;
        TrackSidecarBundle sidecars = isPlayingTarget
            ? AudioEngine.ActiveSidecarBundle
            : (target is not null ? TrackSidecarService.LoadBundleForTrack(target.FilePath) : TrackSidecarBundle.Empty);

        string cacheKey = $"{target?.FilePath ?? string.Empty}|{isPlayingTarget}|{AudioEngine.CurrentSubsong}|{AudioEngine.ActiveDecoderName}|{AudioEngine.IsLoading}|{LocManager.Current}|{(int)AudioEngine.Duration.TotalSeconds}|{sidecars.AllDocuments.Count}|{(art is not null ? 1 : 0)}";
        if (!forceRebuild && string.Equals(_cultureModelCacheKey, cacheKey, StringComparison.Ordinal))
            return _cachedCultureModel;

        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            _cultureModelCacheKey = cacheKey;
            TimeSpan dur = isPlayingTarget && AudioEngine.Duration > TimeSpan.Zero
                ? AudioEngine.Duration
                : TimeSpan.FromSeconds(Math.Max(0, target?.DurationSeconds ?? 0));
            ModernTrackMetadata? cachedModern = !isPlayingTarget && target is not null
                ? ModernTrackMetadataProbe.TryGetCached(target.FilePath)
                : null;
            RichCultureSnapshot? live = isPlayingTarget
                ? AudioEngine.GetRichCultureMetadata()
                : (cachedModern is not null ? ModernTrackMetadataProbe.ToCultureSnapshot(cachedModern, dur) : null);
            TrackerRichSnapshot? richTracker = isPlayingTarget ? AudioEngine.GetRichTrackerSnapshot() : null;
            string? rawComment = isPlayingTarget ? AudioEngine.ActiveComment : cachedModern?.CleanComment;

            _cachedCultureModel = FormatCultureCatalog.BuildCultureViewModel(
                target,
                live,
                rawComment,
                dur,
                richTracker,
                languageCode: null,
                sidecarBundle: sidecars,
                coverArt: art);
            return _cachedCultureModel;
        }
        finally
        {
            stopwatch.Stop();
            double elapsedMs = stopwatch.Elapsed.TotalMilliseconds;
            if (elapsedMs >= SlowCultureRefreshWarningMs)
                Log($"GetOrBuildCultureModel exceeded threshold; file='{target?.FileName}'; force={forceRebuild}; elapsedMs={elapsedMs:F3}; thresholdMs={SlowCultureRefreshWarningMs:F0}", LogLevel.Warning, isRun: IsLogEnabled);
            Log($"Culture model rebuilt; file='{target?.FileName}'; isPlayingTarget={isPlayingTarget}; force={forceRebuild}; sidecarDocs={sidecars.AllDocuments.Count}; hasArt={art is not null}; elapsedMs={elapsedMs:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Opens Culture &amp; Inspector on click or jumps straight to Inspector on Shift+Click.</summary>
    public static void HandlePlayerInfoBadgeClick(MouseEventArgs e)
    {
        TrackItem? target = AudioEngine.CurrentTrack ?? StudioStageController.SelectedTrack;
        if (e.ShiftKey && target is not null)
        {
            StudioStageController.OpenTrackInspector(target);
            return;
        }
        if (target is not null && !StudioStageController.IsWindowOpen(LayoutService.PanelCulture))
        {
            DialogWindowState.SetInspectedTrack(target);
            StudioStageController.LoadInspectedTrackDetails(target);
        }
        StudioStageController.ToggleWindow(LayoutService.PanelCulture);
    }

    /// <summary>Opens Inspector directly when middle-clicking the Player info badge.</summary>
    public static void HandlePlayerInfoBadgeAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && (AudioEngine.CurrentTrack ?? StudioStageController.SelectedTrack) is { } target)
            StudioStageController.OpenTrackInspector(target);
    }

    /// <summary>Persists loop policy updates and refreshes the active audio stream policy.</summary>
    public static void HandleLoopPolicyChanged(LoopPolicyConfig next)
    {
        int previousMode = AppSettings.LoopPolicyMode.Value;
        AppSettings.LoopPolicyMode.Value = (int)next.Mode;
        AppSettings.LoopTargetCount.Value = Math.Clamp(next.TargetLoops, 1, 16);
        AppSettings.LoopMaxMinutes.Value = Math.Clamp((int)Math.Round(next.MaxDurationSeconds / 60.0), 1, 30);
        AppSettings.LoopFadeSeconds.Value = Math.Clamp(next.FadeOutSeconds, 1, 15);
        AppSettings.LoopPreferEmbeddedFade.Value = next.PreferEmbeddedFade;
        ApplicationServices.SaveSettings();
        AudioEngine.UpdateLoopPolicyFromSettings();
        AudioEngine.LoopPolicyStateSnapshot? state = AudioEngine.GetLoopPolicyState();
        Log($"Loop policy updated; previousMode={previousMode}; activeMode={next.Mode}; targetLoops={AppSettings.LoopTargetCount.Value}; maxMinutes={AppSettings.LoopMaxMinutes.Value}; fadeSeconds={AppSettings.LoopFadeSeconds.Value}; preferEmbeddedFade={next.PreferEmbeddedFade}; badge='{state?.LoopStatusBadge}'", isRun: IsLogEnabled);
        MainEvents.Trigger("OnAppStateSynced");
    }

    /// <summary>Switches subsong from Culture Panel chips.</summary>
    public static void HandleCultureSubsongSelected(int index)
    {
        bool applied = AudioEngine.SelectSubsong(index);
        Log($"Culture subsong selection requested; index={index}; totalSubsongs={AudioEngine.SubsongCount}; applied={applied}", isRun: IsLogEnabled);
        if (applied)
            StudioStageController.NotifyInspectedTrackChanged();
    }

    /// <summary>Seeks playback when clicking a marker or lyric line in Culture Panel.</summary>
    public static void HandleCultureMarkerSeek(TimeSpan target)
    {
        if (!AudioEngine.CanSeek) return;
        AudioEngine.Seek(target);
        Log($"Culture marker seek executed; targetSec={target.TotalSeconds:F2}", isRun: IsLogEnabled);
        MainEvents.Trigger("OnAppStateSynced");
    }

    /// <summary>Adds a named cue bookmark from a Shift+Click on a synchronized lyric line.</summary>
    public static void HandleCultureLyricBookmark((double Seconds, string Label) req)
    {
        if (AudioEngine.CurrentTrack is not { } cur) return;
        string trimmed = req.Label.Trim();
        if (trimmed.Length > 36) trimmed = trimmed[..36].TrimEnd() + "…";
        TrackCueBookmark bm = PlaylistService.AddTrackBookmark(cur, req.Seconds, string.IsNullOrWhiteSpace(trimmed) ? null : trimmed);
        StudioStageController.ShowToast(string.Format(Strings.ToastBookmarkAddedFlagFormat, bm.Label));
    }

    /// <summary>Returns the canonical lowercase format key for the active track or decoder.</summary>
    public static string ResolveCurrentFormatKey()
    {
        if (AudioEngine.CurrentTrack is { Extension.Length: > 0 } cur)
            return cur.Extension.TrimStart('.').ToLowerInvariant();
        return AudioEngine.GetRichCultureMetadata()?.FormatKey?.Trim().TrimStart('.').ToLowerInvariant() ?? string.Empty;
    }

    /// <summary>Applies a hardware emulation option change and emits channel/state notification.</summary>
    public static void HandleHardwareOptionChanged((string OptionId, string Value) change)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        bool applied = false;
        try
        {
            applied = AudioEngine.ApplyHardwareOption(change.OptionId, change.Value);
            if (applied)
                MainEvents.NotifyAudioStateChanged();
        }
        finally
        {
            stopwatch.Stop();
            Log($"Hardware option change finished; optionId={change.OptionId}; value='{change.Value}'; decoder={AudioEngine.ActiveDecoderName}; applied={applied}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Applies a one-click era or acoustic hardware preset.</summary>
    public static Task HandleHardwarePresetAppliedAsync(string presetId)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        bool applied = false;
        try
        {
            applied = AudioEngine.ApplyHardwarePreset(presetId);
            if (applied)
                MainEvents.NotifyAudioStateChanged();
            return Task.CompletedTask;
        }
        finally
        {
            stopwatch.Stop();
            Log($"Hardware preset application finished; presetId={presetId}; decoder={AudioEngine.ActiveDecoderName}; applied={applied}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Toggles mute on a single chip channel.</summary>
    public static void HandleChipChannelMuteChanged((int ChannelIndex, bool Muted) change)
    {
        AudioEngine.SetChipChannelMute(change.ChannelIndex, change.Muted);
        Log($"Chip channel mute changed; channelIndex={change.ChannelIndex}; muted={change.Muted}; decoder={AudioEngine.ActiveDecoderName}", isRun: IsLogEnabled);
        MainEvents.NotifyTrackerChannelsChanged();
    }

    /// <summary>Toggles solo isolation on a single chip channel.</summary>
    public static void HandleChipChannelSoloToggled(int channelIndex)
    {
        AudioEngine.ToggleChipChannelSolo(channelIndex);
        Log($"Chip channel solo toggled; channelIndex={channelIndex}; decoder={AudioEngine.ActiveDecoderName}", isRun: IsLogEnabled);
        MainEvents.NotifyTrackerChannelsChanged();
    }

    /// <summary>Inverts chip channel mute flags.</summary>
    public static void HandleChipInvertMutes()
    {
        AudioEngine.InvertChipChannelMute();
        Log($"Chip channel mutes inverted; decoder={AudioEngine.ActiveDecoderName}", isRun: IsLogEnabled);
        MainEvents.NotifyTrackerChannelsChanged();
    }

    /// <summary>Resets all chip channel mute flags.</summary>
    public static void HandleChipResetMutes()
    {
        AudioEngine.ResetChipChannelMutes();
        Log($"Chip channel mutes reset; decoder={AudioEngine.ActiveDecoderName}", isRun: IsLogEnabled);
        MainEvents.NotifyTrackerChannelsChanged();
    }

    /// <summary>Handles interactive mute/solo lane clicks emitted by a Corrscope canvas.</summary>
    public static Task HandleCanvasChannelActionAsync(CoreCanvas.CanvasChannelAction action)
    {
        IReadOnlyList<ChipChannelInfo> channels = AudioEngine.GetChipChannels();
        if (channels.Count == 0)
            return Task.CompletedTask;

        if (action.Solo)
        {
            AudioEngine.ToggleChipChannelSolo(action.ChannelIndex);
            Log($"Canvas Corrscope channel solo toggled; channelIndex={action.ChannelIndex}; decoder={AudioEngine.ActiveDecoderName}", isRun: IsLogEnabled);
        }
        else
        {
            bool currentlyMuted = false;
            for (int i = 0; i < channels.Count; i++)
            {
                if (channels[i].Index == action.ChannelIndex)
                {
                    currentlyMuted = channels[i].Muted;
                    break;
                }
            }
            bool nextMuted = !currentlyMuted;
            AudioEngine.SetChipChannelMute(action.ChannelIndex, nextMuted);
            Log($"Canvas Corrscope channel mute toggled; channelIndex={action.ChannelIndex}; muted={nextMuted}; decoder={AudioEngine.ActiveDecoderName}", isRun: IsLogEnabled);
        }

        MainEvents.NotifyTrackerChannelsChanged();
        return Task.CompletedTask;
    }
    #endregion

    #region Tracker Actions
    /// <summary>Formats interpolation tap counts into concise labels.</summary>
    public static string FormatTrackerInterp(int taps) => taps switch
    {
        1 => "RAW",
        2 => "LIN",
        _ => "SINC"
    };

    /// <summary>Copies a compact technical summary for the active tracker module.</summary>
    public static void HandleTrackerCopyTechSummary()
    {
        if (AudioEngine.GetTrackerSnapshot() is { } trk)
        {
            CopyTrackerTechSummary(trk);
            return;
        }
        if (AudioEngine.GetRichTrackerSnapshot() is { } rich)
        {
            string title = AudioEngine.CurrentTrack?.DisplayTitle ?? rich.SongTitle;
            string summary = $"{title} [{rich.TrackerType} · ORD {rich.CurrentOrder:D2}/{rich.TotalOrders:D2} · PAT {rich.CurrentPattern:D2} · {rich.Bpm:F0} BPM · SPD {rich.Speed} · {rich.ChannelCount} CH · {FormatTrackerInterp(AppSettings.TrackerInterpolation.Value)}]";
            WindowHostBridge.CopyTextToClipboard?.Invoke(summary);
            StudioStageController.ShowToast(Strings.ToastTrackerTechCopied);
        }
    }

    /// <summary>Copies the technical summary of a legacy <see cref="TrackerSnapshot"/>.</summary>
    public static void CopyTrackerTechSummary(TrackerSnapshot trk)
    {
        string title = AudioEngine.CurrentTrack?.DisplayTitle ?? trk.SongTitle;
        string summary = $"{title} [{trk.TrackerType} · ORD {trk.CurrentOrder:D2}/{trk.TotalOrders:D2} · PAT {trk.CurrentPattern:D2} · {trk.Bpm:F0} BPM · SPD {trk.Speed} · {trk.ChannelCount} CH · {FormatTrackerInterp(AppSettings.TrackerInterpolation.Value)}]";
        WindowHostBridge.CopyTextToClipboard?.Invoke(summary);
        StudioStageController.ShowToast(Strings.ToastTrackerTechCopied);
    }

    /// <summary>Copies the visible tracker pattern rows in ASCII notation.</summary>
    public static void HandleTrackerCopyPattern()
    {
        if (AudioEngine.GetRichTrackerSnapshot() is { VisibleRows.Count: > 0 } rich)
        {
            string title = AudioEngine.CurrentTrack?.DisplayTitle ?? rich.SongTitle;
            StringBuilder sb = new();
            sb.AppendLine($"{title} | {rich.TrackerType} | ORD {rich.CurrentOrder:D2}/{rich.TotalOrders:D2} PAT {rich.CurrentPattern:D2} | {rich.Bpm:F0} BPM SPD {rich.Speed} | {rich.ChannelCount} CH");
            foreach (TrackerRichRow row in rich.VisibleRows)
            {
                sb.Append(row.IsCurrent ? '>' : ' ').Append(row.RowNumber.ToString("X2", CultureInfo.InvariantCulture));
                foreach (TrackerRichCell cell in row.Cells)
                {
                    sb.Append(" | ").Append(cell.Note).Append(' ').Append(cell.Instrument);
                    if (!string.IsNullOrEmpty(cell.Volume) && cell.Volume != "..")
                        sb.Append(' ').Append(cell.Volume);
                    sb.Append(' ').Append(cell.Effect);
                    if (!string.IsNullOrEmpty(cell.Fx2))
                        sb.Append(' ').Append(cell.Fx2);
                }
                sb.AppendLine();
            }
            WindowHostBridge.CopyTextToClipboard?.Invoke(sb.ToString().TrimEnd());
            StudioStageController.ShowToast(string.Format(Strings.ToastPatternCopiedFormat, rich.VisibleRows.Count));
            return;
        }
        CopyTrackerPatternAscii(AudioEngine.GetTrackerSnapshot());
    }

    /// <summary>Copies visible rows of a legacy <see cref="TrackerSnapshot"/> as ASCII text.</summary>
    public static void CopyTrackerPatternAscii(TrackerSnapshot? trk)
    {
        if (trk?.VisibleRows is not { Length: > 0 } rows) return;
        string title = AudioEngine.CurrentTrack?.DisplayTitle ?? trk.SongTitle;
        StringBuilder sb = new();
        sb.AppendLine($"{title} | {trk.TrackerType} | ORD {trk.CurrentOrder:D2}/{trk.TotalOrders:D2} PAT {trk.CurrentPattern:D2} | {trk.Bpm:F0} BPM SPD {trk.Speed}");
        foreach (TrackerRowView r in rows)
        {
            string mark = r.IsCurrent ? ">" : " ";
            sb.Append(mark).Append(r.RowNumber.ToString("X2", CultureInfo.InvariantCulture)).Append(" | ").AppendLine(string.Join(" | ", r.Cells));
        }
        WindowHostBridge.CopyTextToClipboard?.Invoke(sb.ToString().TrimEnd());
        StudioStageController.ShowToast(string.Format(Strings.ToastPatternCopiedFormat, rows.Length));
    }

    /// <summary>Copies embedded tracker comments or sample listings to the clipboard.</summary>
    public static void CopyTrackerNotes(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        StudioStageController.ShowToast(Strings.ToastTrackerNotesCopied);
    }

    /// <summary>Steps the active tracker pattern order.</summary>
    public static void StepTrackerOrder(int delta)
    {
        if (AudioEngine.StepTrackerOrder(delta))
            MainEvents.NotifyTrackerChannelsChanged();
    }

    /// <summary>Jumps directly to a zero-based tracker order.</summary>
    public static void HandleTrackerJumpOrder(int order)
    {
        if (AudioEngine.JumpTrackerOrder(order))
        {
            MainEvents.NotifyTrackerChannelsChanged();
            StudioStageController.ShowToast(order == 0 ? Strings.ToastPatternRewoundOrd00 : string.Format(Strings.ToastPatternJumpedFormat, order));
        }
    }

    /// <summary>Toggles mute on a single tracker channel.</summary>
    public static void ToggleTrackerChannelMute(int ch)
    {
        if (AudioEngine.ToggleTrackerChannelMute(ch))
            MainEvents.NotifyTrackerChannelsChanged();
    }

    /// <summary>Soloes a single tracker channel.</summary>
    public static void SoloTrackerChannel(int ch)
    {
        if (AudioEngine.SoloTrackerChannel(ch))
        {
            StudioStageController.ShowToast(string.Format(Strings.ToastChannelSoloFormat, ch + 1));
            MainEvents.NotifyTrackerChannelsChanged();
        }
    }

    /// <summary>Inverts mute state across all tracker channels.</summary>
    public static void InvertTrackerChannelMutes()
    {
        if (AudioEngine.InvertTrackerChannelMutes())
        {
            StudioStageController.ShowToast(Strings.ToastTrackerMutesInverted);
            MainEvents.NotifyTrackerChannelsChanged();
        }
    }

    /// <summary>Applies a custom mute mask predicate across tracker channels.</summary>
    public static void ApplyTrackerChannelMask(string label, Func<int, int, bool> shouldMute)
    {
        if (AudioEngine.SetTrackerChannelMuteMask(shouldMute))
        {
            StudioStageController.ShowToast(string.Format(Strings.ToastTrackerChannelsMaskFormat, label));
            MainEvents.NotifyTrackerChannelsChanged();
        }
    }

    /// <summary>Unmutes all tracker channels.</summary>
    public static void UnmuteAllTrackerChannels()
    {
        AudioEngine.UnmuteAllTrackerChannels();
        StudioStageController.ShowToast(Strings.ToastAllTrackerChannelsUnmuted);
        MainEvents.NotifyTrackerChannelsChanged();
    }

    /// <summary>Cycles tracker tempo factor across preset values.</summary>
    public static void CycleTrackerTempo()
    {
        double cur = AudioEngine.GetRichTrackerSnapshot()?.TempoFactor ?? AudioEngine.GetTrackerSnapshot()?.TempoFactor ?? 1.0;
        int idx = Array.FindIndex(TrackerFactorCycle, f => Math.Abs(f - cur) < 0.05);
        SetTrackerTempo(TrackerFactorCycle[(idx + 1) % TrackerFactorCycle.Length]);
    }

    /// <summary>Steps tracker tempo by <paramref name="delta"/>.</summary>
    public static void HandleTrackerStepTempo(double delta)
    {
        double cur = AudioEngine.GetRichTrackerSnapshot()?.TempoFactor ?? AudioEngine.GetTrackerSnapshot()?.TempoFactor ?? 1.0;
        SetTrackerTempo(Math.Round(Math.Clamp(cur + delta, 0.5, 2.0), 2));
    }

    /// <summary>Sets tracker tempo multiplier.</summary>
    public static void SetTrackerTempo(double factor)
    {
        if (AudioEngine.SetTrackerTempo(factor))
        {
            StudioStageController.ShowToast($"Tracker Tempo: {factor:0.##}x");
            MainEvents.NotifyTrackerChannelsChanged();
        }
    }

    /// <summary>Cycles tracker pitch factor across preset values.</summary>
    public static void CycleTrackerPitch()
    {
        double cur = AudioEngine.GetRichTrackerSnapshot()?.PitchFactor ?? AudioEngine.GetTrackerSnapshot()?.PitchFactor ?? 1.0;
        int idx = Array.FindIndex(TrackerFactorCycle, f => Math.Abs(f - cur) < 0.05);
        SetTrackerPitch(TrackerFactorCycle[(idx + 1) % TrackerFactorCycle.Length]);
    }

    /// <summary>Steps tracker pitch by <paramref name="delta"/>.</summary>
    public static void HandleTrackerStepPitch(double delta)
    {
        double cur = AudioEngine.GetRichTrackerSnapshot()?.PitchFactor ?? AudioEngine.GetTrackerSnapshot()?.PitchFactor ?? 1.0;
        SetTrackerPitch(Math.Round(Math.Clamp(cur + delta, 0.5, 2.0), 2));
    }

    /// <summary>Sets tracker pitch multiplier.</summary>
    public static void SetTrackerPitch(double factor)
    {
        if (AudioEngine.SetTrackerPitch(factor))
        {
            StudioStageController.ShowToast($"Tracker Pitch: {factor:0.##}x");
            MainEvents.NotifyTrackerChannelsChanged();
        }
    }

    /// <summary>Cycles OpenMPT interpolation tap count by <paramref name="delta"/>.</summary>
    public static void HandleTrackerCycleInterp(int delta)
    {
        int cur = AppSettings.TrackerInterpolation.Value;
        int idx = Array.IndexOf(TrackerInterpCycle, cur);
        if (idx < 0) idx = 0;
        int nextIdx = (idx + (delta >= 0 ? 1 : -1) + TrackerInterpCycle.Length) % TrackerInterpCycle.Length;
        SetTrackerInterpolation(TrackerInterpCycle[nextIdx]);
    }

    /// <summary>Sets OpenMPT interpolation tap count and notifies listeners.</summary>
    public static void SetTrackerInterpolation(int taps)
    {
        AudioEngine.SetTrackerInterpolation(taps);
        StudioStageController.ShowToast(string.Format(Strings.ToastTrackerFilterFormat, FormatTrackerInterp(taps)));
        MainEvents.NotifySettingsChanged();
    }

    /// <summary>Toggles mute state of a tracker instrument or sample.</summary>
    public static void HandleTrackerToggleInstrumentMute((int InstrumentIndex, bool Muted) args)
    {
        AudioEngine.SetInstrumentMute(args.InstrumentIndex, args.Muted);
        MainEvents.NotifyTrackerChannelsChanged();
    }

    /// <summary>Triggers a live audition note on a tracker instrument or sample.</summary>
    public static void HandleTrackerAuditionInstrument((int InstrumentIndex, int MidiNote) args) =>
        AudioEngine.PlayAuditionNote(args.InstrumentIndex, args.MidiNote);
    #endregion

    #region Theme, Language, Typography & System Settings
    /// <summary>Applies the requested color palette by name.</summary>
    public static Task SelectTheme(string name)
    {
        ApplicationServices.ChangeTheme(name);
        return Task.CompletedTask;
    }

    /// <summary>Cycles through all registered color palettes.</summary>
    public static async Task CycleThemeAsync(int step = 1)
    {
        List<AppTheme> all = AppThemes.All.ToList();
        if (all.Count == 0) return;
        int cur = -1;
        for (int i = 0; i < all.Count; i++)
        {
            if (string.Equals(all[i].Name, ThemeManager.Current.Name, StringComparison.OrdinalIgnoreCase))
            {
                cur = i;
                break;
            }
        }
        int next = cur < 0 ? 0 : (cur + step % all.Count + all.Count) % all.Count;
        await SelectTheme(all[next].Name);
        StudioStageController.ShowToast(string.Format(Strings.ToastThemeChangedFormat, ThemeManager.Current.Name));
    }

    /// <summary>Switches UI language immediately.</summary>
    public static void SelectLanguage(string lang) => ApplicationServices.ChangeLanguage(lang);

    /// <summary>Selects the active MIDI SoundFont file.</summary>
    public static void SelectSoundFont(string sfName)
    {
        AppSettings.SelectedSoundFont.Value = sfName;
        ApplicationServices.SaveSettings();
        StudioStageController.ShowToast($"MIDI SoundFont: {Path.GetFileNameWithoutExtension(sfName)}");
    }

    /// <summary>Creates and reveals the MIDI SoundFonts folder in Explorer.</summary>
    public static void OpenSoundFontsFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.SoundFontsDirectory);
            WindowHostBridge.OpenInExplorer?.Invoke(AppPaths.SoundFontsDirectory);
            StudioStageController.ShowToast(Strings.ToastSoundFontsFolderOpened);
        }
        catch (Exception ex)
        {
            Log($"Failed to open SoundFonts folder: {ex.Message}", isRun: IsLogEnabled);
            StudioStageController.ShowToast(Strings.ToastSoundFontsFolderFailed);
        }
    }

    /// <summary>Creates and reveals the application cache directory in Explorer.</summary>
    public static void OpenCacheFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.AppCache);
            WindowHostBridge.OpenInExplorer?.Invoke(AppPaths.AppCache);
        }
        catch (Exception ex)
        {
            Log($"OpenCacheFolder failed: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Creates and reveals the user data directory in Explorer.</summary>
    public static void OpenUserDataFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.UserData);
            WindowHostBridge.OpenInExplorer?.Invoke(AppPaths.UserData);
        }
        catch (Exception ex)
        {
            Log($"OpenUserDataFolder failed: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Toggles global Windows media key hooks.</summary>
    public static void ToggleGlobalMediaKeys(bool enabled)
    {
        AppSettings.EnableGlobalMediaKeys.Value = enabled;
        ApplicationServices.SaveSettings();
        WindowHostBridge.SetGlobalMediaKeysEnabled?.Invoke(enabled);
        StudioStageController.ShowToast(enabled ? Strings.ToastGlobalMediaKeysOn : Strings.ToastGlobalMediaKeysOff);
    }

    /// <summary>Toggles automatic silence skipping.</summary>
    public static void ToggleSkipSilence()
    {
        AppSettings.SkipSilenceEnabled.Value = !AppSettings.SkipSilenceEnabled.Value;
        ApplicationServices.SaveSettings();
        StudioStageController.ShowToast(AppSettings.SkipSilenceEnabled.Value ? Strings.ToastSkipSilenceOn : Strings.ToastSkipSilenceOff);
    }

    /// <summary>Toggles seek bar waveform rendering.</summary>
    public static void ToggleSeekWaveform()
    {
        AppSettings.ShowSeekWaveform.Value = !AppSettings.ShowSeekWaveform.Value;
        ApplicationServices.SaveSettings();
        StudioStageController.ShowToast(AppSettings.ShowSeekWaveform.Value ? Strings.ToastSeekWaveformOn : Strings.ToastSeekWaveformOff);
    }

    /// <summary>Toggles automatic loudness normalization.</summary>
    public static void ToggleAutoNormalizeLoudness()
    {
        AppSettings.AutoNormalizeLoudness.Value = !AppSettings.AutoNormalizeLoudness.Value;
        ApplicationServices.SaveSettings();
        StudioStageController.ShowToast(AppSettings.AutoNormalizeLoudness.Value ? Strings.ToastAutoRmsOn : Strings.ToastAutoRmsOff);
    }

    /// <summary>Saves the current window layout under a named profile.</summary>
    public static void SaveCurrentLayoutPreset(string? explicitName = null)
    {
        string raw = !string.IsNullOrWhiteSpace(explicitName) ? explicitName : StudioStageController.NewPresetName;
        string name = string.IsNullOrWhiteSpace(raw) ? string.Format(Strings.DefaultProfileNameFormat, LayoutService.Config.SavedPresets.Count + 1) : raw.Trim();
        LayoutService.SaveLayoutPreset(name);
        StudioStageController.NewPresetName = string.Empty;
        StudioStageController.ShowToast(string.Format(Strings.ToastProfileSavedFormat, name));
    }

    /// <summary>Applies a saved window layout profile.</summary>
    public static void LoadLayoutPreset(string name)
    {
        if (LayoutService.ApplyLayoutPreset(name))
        {
            WindowHostBridge.ApplySavedLayoutToWindows?.Invoke();
            StudioStageController.ShowToast(string.Format(Strings.ToastProfileLoadedFormat, name));
        }
    }

    /// <summary>Deletes a saved window layout profile after confirmation.</summary>
    public static void DeleteLayoutPreset(string name)
    {
        DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmDeletePresetTitle,
            string.Format(Strings.ConfirmDeletePresetMessageFormat, name),
            () =>
            {
                if (LayoutService.DeleteLayoutPreset(name))
                    StudioStageController.ShowToast(string.Format(Strings.ToastProfileDeletedFormat, name));
            });
    }

    /// <summary>Creates a ZIP backup of the user workspace and reveals it in Explorer.</summary>
    public static void CreateWorkspaceBackupZip() => _ = CreateWorkspaceBackupZipAsync();

    /// <summary>Asynchronously creates a ZIP backup of the user workspace.</summary>
    public static Task CreateWorkspaceBackupZipAsync() => StudioStageController.RunUiBoundaryAsync("CreateWorkspaceBackup", async () =>
    {
        (string zipPath, int count) = await Task.Run(PlaylistExportService.CreateWorkspaceBackupZip);
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastWorkspaceBackupDoneFormat, count, Path.GetFileName(zipPath))));
        WindowHostBridge.OpenInExplorer?.Invoke(zipPath);
    });

    /// <summary>Registers or removes Windows Explorer shell file-type integration.</summary>
    public static void ToggleWindowsShellIntegration()
    {
        _ = StudioStageController.RunUiBoundaryAsync("ToggleShellIntegration", async () =>
        {
            (bool ok, bool reg) = await Task.Run(() =>
            {
                bool succeeded = StudioStageController.IsShellIntegrated
                    ? WindowsShellIntegrationService.Unregister()
                    : WindowsShellIntegrationService.Register();
                return (succeeded, WindowsShellIntegrationService.IsRegistered());
            });
            StudioStageController.SafeUiInvoke(() =>
            {
                StudioStageController.IsShellIntegrated = reg;
                StudioStageController.ShowToast(ok
                    ? (StudioStageController.IsShellIntegrated ? Strings.ToastShellRegistered : Strings.ToastShellRemoved)
                    : Strings.ToastShellUpdateFailed);
                StudioStageController.NotifyStageStateChanged();
            });
        });
    }

    /// <summary>Applies a UI font family and clamps the weight offset to supported font weights.</summary>
    public static void SelectUiFontFamily(string family)
    {
        if (string.IsNullOrWhiteSpace(family)) return;
        string clean = family.Trim();
        AppSettings.UiFontFamily.Value = clean;

        FontFamilyInfo info = SystemFontService.GetFamilyInfo(clean);
        if (info.IsVariable)
        {
            int minOff = Math.Max(AppStyles.MinEffectiveFontWeight, info.MinWeight) - 400;
            int maxOff = Math.Min(AppStyles.MaxEffectiveFontWeight, info.MaxWeight) - 400;
            if (maxOff < minOff) (minOff, maxOff) = (AppStyles.MinFontWeightOffset, AppStyles.MaxFontWeightOffset);
            AppSettings.UiFontWeightOffset.Value = Math.Clamp(AppSettings.UiFontWeightOffset.Value, minOff, maxOff);
        }
        else
        {
            int[] usable = info.AvailableWeights
                .Where(static w => w is >= AppStyles.MinEffectiveFontWeight and <= AppStyles.MaxEffectiveFontWeight)
                .ToArray();
            if (usable.Length <= 1)
            {
                AppSettings.UiFontWeightOffset.Value = 0;
            }
            else
            {
                int currentBase = AppStyles.ResolveFontWeight(400);
                int nearest = usable.OrderBy(w => Math.Abs(w - currentBase)).First();
                AppSettings.UiFontWeightOffset.Value = Math.Clamp(nearest - 400, AppStyles.MinFontWeightOffset, AppStyles.MaxFontWeightOffset);
            }
        }

        ApplicationServices.SaveSettings();
        MainEvents.Trigger("OnThemeChanged");
        Log($"UI font family selected; family='{AppSettings.UiFontFamily.Value}'; isVariable={info.IsVariable}; weightOffset={AppSettings.UiFontWeightOffset.Value}; weightBadge='{info.WeightBadge}'", isRun: IsLogEnabled);
        StudioStageController.ShowToast($"{Strings.FontFamilyLabel}: {AppSettings.UiFontFamily.Value} ({info.WeightBadge})");
    }

    /// <summary>Updates base UI font size in half-pixel increments.</summary>
    public static void OnUiFontSizeInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float sz))
        {
            AppSettings.UiFontSizePx.Value = MathF.Round(Math.Clamp(sz, AppStyles.MinFontSizePx, AppStyles.MaxFontSizePx) * 2f) / 2f;
            ApplicationServices.SaveSettings();
            MainEvents.Trigger("OnThemeChanged");
        }
    }

    /// <summary>Resets UI font size to default.</summary>
    public static void ResetUiFontSize()
    {
        AppSettings.UiFontSizePx.Value = AppStyles.DefaultFontSizePx;
        ApplicationServices.SaveSettings();
        MainEvents.Trigger("OnThemeChanged");
        Log($"UI font size reset to default; sizePx={AppStyles.DefaultFontSizePx:F1}", isRun: IsLogEnabled);
        StudioStageController.ShowToast($"{Strings.FontSizeLabel}: {AppStyles.DefaultFontSizePx:0} px");
    }

    /// <summary>Updates UI font weight offset from slider input.</summary>
    public static void OnUiFontWeightInput(ChangeEventArgs e)
    {
        if (int.TryParse(e.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int offset))
            SetUiFontWeightOffset(offset);
    }

    /// <summary>Sets UI font weight offset clamped to valid limits.</summary>
    public static void SetUiFontWeightOffset(int offset)
    {
        int clamped = Math.Clamp(offset, AppStyles.MinFontWeightOffset, AppStyles.MaxFontWeightOffset);
        if (AppSettings.UiFontWeightOffset.Value == clamped) return;
        AppSettings.UiFontWeightOffset.Value = clamped;
        ApplicationServices.SaveSettings();
        MainEvents.Trigger("OnThemeChanged");
        Log($"UI font weight offset updated; offset={clamped}", isRun: IsLogEnabled);
    }

    /// <summary>Resets UI font weight offset to 0.</summary>
    public static void ResetUiFontWeight()
    {
        AppSettings.UiFontWeightOffset.Value = 0;
        ApplicationServices.SaveSettings();
        MainEvents.Trigger("OnThemeChanged");
        Log("UI font weight offset reset to 0", isRun: IsLogEnabled);
        StudioStageController.ShowToast($"{Strings.FontWeightOffsetLabel}: 0");
    }

    /// <summary>Resets font family, size, weight offset, and search query to defaults after confirmation.</summary>
    public static void ResetAllTypography()
    {
        DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmResetValuesTitle,
            string.Format(Strings.ConfirmResetValuesMessageFormat, Strings.FontFamilyLabel),
            static () =>
            {
                AppSettings.UiFontFamily.Value = "Segoe UI";
                AppSettings.UiFontSizePx.Value = AppStyles.DefaultFontSizePx;
                AppSettings.UiFontWeightOffset.Value = 0;
                _fontSearchQuery = string.Empty;
                ApplicationServices.SaveSettings();
                MainEvents.Trigger("OnThemeChanged");
                Log("All UI typography settings reset to defaults (Segoe UI, 12px, offset=0)", isRun: IsLogEnabled);
                StudioStageController.ShowToast($"{Strings.FontFamilyLabel}: Segoe UI (12 px)");
            });
    }
    #endregion
}
