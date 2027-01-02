using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Studio;

/// <summary>
/// Owns global keyboard shortcut dispatching, remappable <see cref="HotkeyRegistry"/> action execution,
/// and the cached Ctrl+K Command Palette query/builder.
/// </summary>
public static class StudioHotkeyController
{
    const bool IsLogEnabled = true;

    static (string Query, long PlaylistsRev, string? ActivePlId, string? CurrentTrackPath, bool Dimmed, bool StopAfter, float Speed, int QueueCount, string ThemeName, string Lang) _lastPaletteCacheKey;
    static List<PaletteEntry> _cachedPaletteEntries = [];

    #region Command Palette (Ctrl+K)
    /// <summary>Dismisses any context menu and opens the Command Palette window.</summary>
    public static void OpenCommandPalette()
    {
        StudioContextMenuService.DismissIfOpen();
        DialogWindowState.OpenCommandPalette();
    }

    /// <summary>Closes the Command Palette window.</summary>
    public static void CloseCommandPalette() => WindowHostBridge.ClosePanelWindow?.Invoke(LayoutService.PanelPalette);

    /// <summary>Updates the Command Palette search query and resets row selection.</summary>
    public static void OnPaletteQueryChanged(string? v)
    {
        StudioStageController.CommandPaletteQuery = v ?? string.Empty;
        StudioStageController.PaletteSelectedIndex = 0;
    }

    /// <summary>Handles Escape, ArrowUp/ArrowDown navigation, and Enter execution inside the Command Palette.</summary>
    public static async Task OnPaletteKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") { CloseCommandPalette(); return; }
        List<PaletteEntry> entries = GetFilteredPaletteEntries();
        if (entries.Count == 0) return;

        if (e.Key == "ArrowDown")
        {
            StudioStageController.PaletteSelectedIndex = (StudioStageController.PaletteSelectedIndex + 1) % entries.Count;
            return;
        }
        if (e.Key == "ArrowUp")
        {
            StudioStageController.PaletteSelectedIndex = (StudioStageController.PaletteSelectedIndex - 1 + entries.Count) % entries.Count;
            return;
        }
        if (e.Key == "Enter")
        {
            int idx = Math.Clamp(StudioStageController.PaletteSelectedIndex, 0, entries.Count - 1);
            await ExecutePaletteEntryAsync(entries[idx]);
        }
    }

    /// <summary>Closes the Command Palette and executes the selected entry.</summary>
    public static async Task ExecutePaletteEntryAsync(PaletteEntry entry)
    {
        CloseCommandPalette();
        await entry.Run();
        StudioStageController.NotifyStageStateChanged();
    }

    /// <summary>Returns cached filtered commands, themes, profiles, playlists, hashtags, and matching tracks for the Command Palette.</summary>
    public static List<PaletteEntry> GetFilteredPaletteEntries()
    {
        string q = StudioStageController.CommandPaletteQuery.Trim();
        var cacheKey = (
            q,
            PlaylistService.PlaylistsRevision,
            StudioStageController.ActivePlaylist?.Id,
            AudioEngine.CurrentTrack?.FilePath,
            AudioEngine.IsDimmed,
            AudioEngine.StopAfterCurrentTrack,
            MathF.Round(AudioEngine.PlaybackSpeed, 2),
            AudioEngine.UpNextQueue.Count,
            ThemeManager.Current.Name,
            LocManager.Current);

        if (_cachedPaletteEntries.Count > 0 && _lastPaletteCacheKey == cacheKey)
            return _cachedPaletteEntries;

        List<PaletteEntry> results = [];

        bool Matches(string a, string b = "") =>
            q.Length == 0 ||
            a.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            b.Contains(q, StringComparison.OrdinalIgnoreCase);

        string cmdBadge = Strings.PaletteBadgeCommand;
        List<PaletteEntry> commands =
        [
            new(cmdBadge, Strings.PaletteShadeTitle, Strings.PaletteShadeSub, static () => { StudioStageController.TogglePlayerShadeMode(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.HideToTrayLabel, Strings.PaletteHideTraySub, static () => { WindowHostBridge.HideToTray?.Invoke(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.ArrangeWindows, Strings.PaletteArrangeSub, static () => { StudioStageController.ArrangeWindows(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteRepairAllTitle, Strings.PaletteRepairAllSub, StudioPlaylistController.RepairAllPlaylistsAsync),
            new(cmdBadge, Strings.PaletteDedupAllTitle, Strings.PaletteDedupAllSub, static () => { StudioPlaylistController.DeduplicateAllPlaylists(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteRemoveMissingAllTitle, Strings.PaletteRemoveMissingAllSub, static () => { StudioPlaylistController.RemoveMissingAllPlaylists(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.LibraryOverviewTitle, Strings.PaletteLibraryStatsSub, static () => { StudioStageController.OpenLibraryOverviewModal(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteMergeAllTitle, Strings.PaletteMergeAllSub, static () => { StudioPlaylistController.MergeAllPlaylistsFromMenu(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteHistoryTitle, Strings.PaletteHistorySub, static () => { StudioStageController.OpenHistoryWindow(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteQueueTitle, string.Format(Strings.PaletteQueueSubFormat, AudioEngine.UpNextQueue.Count), static () => { StudioStageController.OpenQueueWindow(); return Task.CompletedTask; }),
            new(cmdBadge, AppSettings.VisualizerOverlayVisible.Value ? Strings.VizOverlayHide : Strings.VizOverlayShow, Strings.MenuPlayerVisualizerHeader, static () => { StudioAudioController.ToggleVisualizerOverlay(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.VizAddSlotButton, Strings.MenuPlayerVisualizerHeader, static () => { StudioAudioController.AddVisualizerSlotFromUi(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PreservePitchShort, AudioEngine.PreservePitchOnSpeed ? Strings.ToastPreservePitchOn : Strings.ToastPreservePitchOff, static () => { StudioAudioController.TogglePreservePitch(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PanelButtonFactoryTitle, Strings.PanelButtonFactoryTitle, static () => { WindowHostBridge.TogglePanelWindow?.Invoke(LayoutService.PanelButtonFactory); return Task.CompletedTask; }),
            new(cmdBadge, Strings.EphemeralSaveAsPlaylist, Strings.SaveEphemeralDialogTitle, static () => { if (PlaylistService.UpNextPlaylist.TrackCount > 0) DialogWindowState.OpenSaveEphemeralPlaylistDialog($"Liste {DateTime.Now:HH:mm}"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.MenuAddFolderEllipsis, Strings.MenuAddFolderEllipsis, StudioPlaylistController.AddFolderFilesAsync),
            new(cmdBadge, Strings.InspectorActionReveal, Strings.InspectorActionReveal, static () => { if ((AudioEngine.CurrentTrack ?? StudioStageController.SelectedTrack) is { } rt) WindowHostBridge.OpenInExplorer?.Invoke(rt.FilePath); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteShuffleQueueTitle, Strings.PaletteShuffleQueueSub, static () => { AudioEngine.ShuffleUpNext(); StudioStageController.ShowToast(AudioEngine.UpNextQueue.Count >= 2 ? Strings.ToastQueueShuffled : Strings.ToastQueueNeed2Shuffle); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteReverseQueueTitle, Strings.PaletteReverseQueueSub, static () => { AudioEngine.ReverseUpNext(); StudioStageController.ShowToast(AudioEngine.UpNextQueue.Count >= 2 ? Strings.ToastQueueReversed : Strings.ToastQueueNeed2Reverse); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteOpenUserDataTitle, Strings.PaletteOpenUserDataSub, static () => { StudioAudioController.OpenUserDataFolder(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PalettePasteClipboardTitle, Strings.PalettePasteClipboardSub, StudioPlaylistController.PastePathsFromClipboardAsync),
            new(cmdBadge, Strings.PaletteCopyMarkdownTitle, Strings.PaletteCopyMarkdownSub, static () => { if (StudioStageController.ActivePlaylist is { } ap) { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistExportService.FormatPlaylistAsMarkdown(ap)); StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCopiedMarkdownFormat, ap.Name)); } return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteExportCsvTitle, Strings.PaletteExportCsvSub, static () => StudioStageController.ActivePlaylist is { } ap ? StudioPlaylistController.ExportPlaylistCsvAsync(ap) : Task.CompletedTask),
            new(cmdBadge, Strings.PaletteExportHtmlTitle, Strings.PaletteExportHtmlSub, static () => StudioStageController.ActivePlaylist is { } ap ? StudioPlaylistController.ExportPlaylistHtmlAsync(ap) : Task.CompletedTask),
            new(cmdBadge, Strings.PaletteReverseActiveTitle, Strings.PaletteReverseActiveSub, static async () => { if (StudioStageController.ActivePlaylist is { } ap) { await PlaylistService.SortTracksAsync(ap, "reverse"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistReversedFormat, ap.Name))); } }),
            new(cmdBadge, Strings.PaletteSortRatingTitle, Strings.PaletteSortRatingSub, static async () => { if (StudioStageController.ActivePlaylist is { } ap) { await PlaylistService.SortTracksAsync(ap, "rating"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistSortedByRatingFormat, ap.Name))); } }),
            new(cmdBadge, Strings.PaletteSortDurAscTitle, Strings.PaletteSortDurAscSub, static async () => { if (StudioStageController.ActivePlaylist is { } ap) { await PlaylistService.SortTracksAsync(ap, "duration-asc"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistSortedShortLongFormat, ap.Name))); } }),
            new(cmdBadge, Strings.PaletteParseArtistTitle, Strings.PaletteParseArtistSub, static () => { if (StudioStageController.ActivePlaylist is { } ap) { int c = PlaylistService.ParseArtistsFromFilenames(ap); StudioStageController.ShowToast(c > 0 ? string.Format(Strings.ToastParsedArtistCountFormat, c) : Strings.ToastParsedArtistNone); } return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSplitCategoryTitle, Strings.PaletteSplitCategorySub, static () => { if (StudioStageController.ActivePlaylist is { } ap) { var p = PlaylistCurationService.SplitPlaylistByCategory(ap); StudioStageController.ShowToast(p.Count > 0 ? string.Format(Strings.ToastCategorySublistsCreatedFormat, p.Count) : Strings.ToastNeed2CategoriesToSplit); } return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSplitChunksTitle, Strings.PaletteSplitChunksSub, static () => { if (StudioStageController.ActivePlaylist is { } ap) { var p = PlaylistCurationService.SplitPlaylistIntoChunks(ap, 50); StudioStageController.ShowToast(p.Count > 0 ? string.Format(Strings.ToastChunksCreatedFormat, p.Count) : Strings.ToastNeed51TracksToSplit); } return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteNamedBookmarkTitle, Strings.PaletteNamedBookmarkSub, static () => { StudioPlaylistController.OpenNamedBookmarkDialog(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteTrackInspectorTitle, Strings.PaletteTrackInspectorSub, static () => { if ((StudioStageController.SelectedTrack ?? AudioEngine.CurrentTrack) is { } ti) StudioStageController.OpenTrackInspector(ti); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteQuickAb5Title, Strings.PaletteQuickAb5Sub, static () => { AudioEngine.SetQuickAbLoop(5); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteQuickAb10Title, Strings.PaletteQuickAb10Sub, static () => { AudioEngine.SetQuickAbLoop(10); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteAnalyzeLoudnessTitle, Strings.PaletteAnalyzeLoudnessSub, static () => StudioPlaylistController.AnalyzePlaylistLoudnessFromMenuAsync(StudioStageController.ActivePlaylist)),
            new(cmdBadge, Strings.PaletteImportFolderTitle, Strings.PaletteImportFolderSub, StudioPlaylistController.ImportPlaylistsFromFolderAsync),
            new(cmdBadge, Strings.PaletteExportAllM3u8Title, Strings.PaletteExportAllM3u8Sub, StudioPlaylistController.ExportAllPlaylistsM3u8Async),
            new(cmdBadge, Strings.PaletteExportAllMcpplTitle, Strings.PaletteExportAllMcpplSub, StudioPlaylistController.ExportAllPlaylistsMcpplAsync),
            new(cmdBadge, Strings.PaletteDimTitle, AudioEngine.IsDimmed ? Strings.PaletteDimActiveSub : Strings.PaletteDimInactiveSub, static () => { StudioAudioController.ToggleDim(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteNextEqTitle, string.Format(Strings.PaletteActiveValueSubFormat, AudioEngine.Equalizer.ActivePreset), static () => { StudioAudioController.CycleEqPreset(1); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteResetSpeedTitle, string.Format(Strings.PaletteActiveSpeedSubFormat, AudioEngine.PlaybackSpeed), static () => { StudioAudioController.SetPlaybackSpeed(1.0f); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteNextThemeTitle, string.Format(Strings.PaletteActiveThemeSubFormat, ThemeManager.Current.Name), static () => StudioAudioController.CycleThemeAsync(1)),
            new(cmdBadge, Strings.PaletteStopAfterTitle, AudioEngine.StopAfterCurrentTrack ? Strings.PaletteOnSelectToCancelSub : Strings.PaletteStopAfterOffSub, static () => { StudioAudioController.ToggleStopAfterCurrentTrack(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteAlwaysOnTopTitle, StudioStageController.IsAlwaysOnTop ? Strings.StatusOnWord : Strings.StatusOffWord, static () => { StudioStageController.ToggleAlwaysOnTop(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteFocusModeTitle, StudioStageController.FocusHiddenPanelCount > 0 ? string.Format(Strings.PaletteFocusActiveSubFormat, StudioStageController.FocusHiddenPanelCount) : Strings.PaletteFocusInactiveSub, static () => { StudioStageController.ToggleFocusMode(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSleepCycleTitle, AudioEngine.SleepTimerRemaining is { } srem ? string.Format(Strings.PaletteSleepActiveSubFormat, Math.Ceiling(srem.TotalMinutes)) : Strings.PaletteSleepInactiveSub, static () => { StudioAudioController.CycleSleepTimer(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteWaveformToggleTitle, AppSettings.ShowSeekWaveform.Value ? Strings.StatusOnWord : Strings.StatusOffWord, static () => { StudioAudioController.ToggleSeekWaveform(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PalettePeakHoldToggleTitle, AppSettings.VisualizerPeakHold.Value ? Strings.StatusOnWord : Strings.StatusOffWord, StudioAudioController.ToggleVisualizerPeakHoldAsync),
            new(cmdBadge, Strings.PaletteAutoRmsToggleTitle, AppSettings.AutoNormalizeLoudness.Value ? Strings.PaletteAutoRmsOnSub : Strings.StatusOffWord, static () => { StudioAudioController.ToggleAutoNormalizeLoudness(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteExportJsonTitle, Strings.PaletteExportJsonSub, static () => StudioStageController.ActivePlaylist is { } ap ? StudioPlaylistController.ExportPlaylistJsonAsync(ap) : Task.CompletedTask),
            new(cmdBadge, Strings.PaletteRandomDiscoveryTitle, Strings.PaletteRandomDiscoverySub, StudioPlaylistController.PlayRandomDiscoveryAsync),
            new(cmdBadge, Strings.PaletteRandomSeekTitle, Strings.PaletteRandomSeekSub, static () => { StudioAudioController.SeekRandomPosition(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteRandomMini15Title, Strings.PaletteRandomMini15Sub, static () => { if (StudioStageController.ActivePlaylist is { } ap && PlaylistCurationService.CreateRandomSamplePlaylist(ap, 15) is { } s) { PlaylistService.SetActivePlaylist(s); StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, s.Name, s.TrackCount)); } return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSkipSilenceTitle, AppSettings.SkipSilenceEnabled.Value ? Strings.PaletteOnSelectToDisableSub : Strings.PaletteOffSelectToEnableSub, static () => { StudioAudioController.ToggleSkipSilence(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.FindUncategorizedLabel, Strings.PaletteUncategorizedSub, StudioPlaylistController.FindUncategorizedInFolderAsync),
            new(cmdBadge, Strings.PaletteCrossDupTitle, Strings.PaletteCrossDupSub, static () => { StudioPlaylistController.CreateCrossPlaylistDuplicatesFromMenu(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteRetroTitle, Strings.PaletteRetroSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("retro"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartUnplayedName, Strings.PaletteUnplayedSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("unplayed"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteBookmarkedTitle, Strings.PaletteBookmarkedSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("bookmarked"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteNotedTitle, Strings.PaletteNotedSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("noted"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteGainedTitle, Strings.PaletteGainedSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("gained"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartLongName, Strings.PaletteLongSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("long"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartShortName, Strings.PaletteShortSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("short"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartLosslessName, Strings.PaletteLosslessSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("lossless"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartRecentFilesName, Strings.PaletteRecentFilesSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("recent-files"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartNoArtistName, Strings.PaletteNoArtistSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("no-artist"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartUniqueOnlyName, Strings.PaletteUniqueOnlySub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("unique-only"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartAllMissingName, Strings.PaletteAllMissingSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("all-missing"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartHighGainName, Strings.PaletteHighGainSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("high-gain"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartConsoleChipName, Strings.PaletteConsoleChipSub, static () => { StudioPlaylistController.CreateSmartPlaylistFromMenu("console-chip"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteCopyStatsTitle, Strings.PaletteCopyStatsSub, static () => { if (StudioStageController.ActivePlaylist is { } ap) StudioPlaylistController.CopyPlaylistStatsSummary(ap); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteCopyEqTitle, Strings.PaletteCopyEqSub, static () => { StudioAudioController.CopyEqToClipboard(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PalettePasteEqTitle, Strings.PalettePasteEqSub, StudioAudioController.PasteEqFromClipboardAsync),
            new(cmdBadge, Strings.PaletteAutoHeadroomTitle, Strings.PaletteAutoHeadroomSub, static () => { StudioAudioController.ApplyEqAutoHeadroom(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteOpenSoundFontsTitle, Strings.PaletteOpenSoundFontsSub, static () => { StudioAudioController.OpenSoundFontsFolder(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSortPlHotkeyTitle, Strings.PaletteSortPlHotkeySub, static () => { PlaylistService.SortPlaylists("hotkey"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedHotkey); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteAutoAssignHotkeysTitle, Strings.PaletteAutoAssignHotkeysSub, static () => { int n = PlaylistService.AutoAssignHotkeySlots(); StudioStageController.ShowToast(string.Format(Strings.ToastHotkeysAutoAssignedFormat, n)); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSortPlAzTitle, Strings.PaletteSortPlAzSub, static () => { PlaylistService.SortPlaylists("name-asc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedAz); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSortPlPlaysTitle, Strings.PaletteSortPlPlaysSub, static () => { PlaylistService.SortPlaylists("plays-desc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedPlays); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSortPlRatedTitle, Strings.PaletteSortPlRatedSub, static () => { PlaylistService.SortPlaylists("rated-desc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedRated); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteJumpOutroTitle, Strings.PaletteJumpOutroSub, static () => { StudioAudioController.SeekToOutro(10); return Task.CompletedTask; }),
            new(cmdBadge, Strings.BatchStampGuidLabel, Strings.PaletteBatchStampSub, StudioPlaylistController.BatchStampAllPlaylistsAsync),
            new(cmdBadge, Strings.PaletteEnrichActiveTitle, Strings.PaletteEnrichActiveSub, StudioPlaylistController.EnrichActivePlaylistMetadataAsync),
            new(cmdBadge, Strings.PaletteScanFoldersTitle, Strings.PaletteScanFoldersSub, static () => StudioStageController.ActivePlaylist is { } ap ? StudioPlaylistController.ScanNewFilesInPlaylistFoldersAsync(ap) : Task.CompletedTask),
            new(cmdBadge, Strings.PaletteAddCurrentFolderTitle, Strings.PaletteAddCurrentFolderSub, static () => { StudioPlaylistController.AddTrackFolderToActivePlaylist(AudioEngine.CurrentTrack ?? StudioStageController.SelectedTrack); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteRemoveAndNextTitle, Strings.PaletteRemoveAndNextSub, StudioPlaylistController.RemoveCurrentTrackAndPlayNextAsync),
            new(cmdBadge, Strings.BackupWorkspaceLabel, Strings.PaletteBackupSub, static () => { StudioAudioController.CreateWorkspaceBackupZip(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteTrackerWinTitle, Strings.PaletteToggleWinSub, static () => { StudioStageController.ToggleWindow(LayoutService.PanelTracker); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteEqWinTitle, Strings.PaletteToggleWinSub, static () => { StudioStageController.ToggleWindow(LayoutService.PanelEq); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PanelCultureTitle, $"{Strings.CultureHistoryTitle} · {Strings.CultureCompressionMiracleTitle} · {Strings.LoopPolicyLabel}", static () => { StudioStageController.ToggleWindow(LayoutService.PanelCulture); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PanelChipLabTitle, $"{Strings.ChipLabHardwareTimeMachineTitle} · {Strings.ChipLabChannelMixerTitle} · {Strings.ChipLabTelemetryMatrixTitle}", static () => { StudioStageController.ToggleWindow(LayoutService.PanelChipLab); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSettingsWinTitle, Strings.PaletteSettingsWinSub, static () => { StudioStageController.ToggleWindow(LayoutService.PanelSettings); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteCustomizeTitle, Strings.PaletteCustomizeSub, static () => { StudioStageController.ToggleCustomizeMode(); return Task.CompletedTask; })
        ];
        foreach (string enhancerPreset in StudioAudioEnhancerDsp.BuiltInPresets)
        {
            string ep = enhancerPreset;
            commands.Add(new(Strings.PaletteBadgeProfile, $"{Strings.EqTabEnhancer}: {ep}", Strings.EqTabEnhancer, () =>
            {
                AudioEngine.Enhancer.ApplyPreset(ep);
                StudioStageController.ShowToast($"{Strings.EqTabEnhancer}: {ep}");
                return Task.CompletedTask;
            }));
        }
        foreach (AppTheme th in AppThemes.All)
        {
            string tn = th.Name;
            commands.Add(new(Strings.PaletteBadgeTheme, tn, Strings.PaletteApplyThemeSub, () => StudioAudioController.SelectTheme(tn)));
        }
        foreach (var pr in LayoutService.Config.SavedPresets)
        {
            string pn = pr.Name;
            commands.Add(new(Strings.PaletteBadgeProfile, pn, Strings.PaletteLoadProfileSub, () => { StudioAudioController.LoadLayoutPreset(pn); return Task.CompletedTask; }));
        }

        int cmdCap = q.Length == 0 ? 10 : 14;
        int cmdAdded = 0;
        foreach (PaletteEntry cmd in commands)
        {
            if (cmdAdded >= cmdCap) break;
            if (Matches(cmd.Title, cmd.Subtitle))
            {
                results.Add(cmd);
                cmdAdded++;
            }
        }

        int maxPlaylistsInPalette = q.Length == 0 ? 5 : 10;
        int plAdded = 0;
        IEnumerable<PlaylistDocument> plSource = q.Length == 0
            ? PlaylistService.GetQuickAccessPlaylists(AudioEngine.CurrentTrack, maxPlaylistsInPalette, out _)
            : PlaylistService.Playlists;
        foreach (PlaylistDocument pl in plSource)
        {
            if (plAdded >= maxPlaylistsInPalette) break;
            if (Matches(pl.Name, "playlist"))
            {
                PlaylistDocument targetPl = pl;
                results.Add(new(Strings.PaletteBadgePlaylist, pl.Name, string.Format(Strings.TracksCount, pl.TrackCount), () => { PlaylistService.SetActivePlaylist(targetPl); return Task.CompletedTask; }));
                plAdded++;
            }
        }

        foreach (var (tag, cnt) in StudioPlaylistController.ExtractAllLibraryHashTags())
        {
            if (Matches(tag, "etiket tag #"))
            {
                string capTag = tag;
                results.Add(new(Strings.PaletteBadgeTag, capTag, string.Format(Strings.PaletteTagSubFormat, cnt), () => { StudioPlaylistController.ClearTrackFilters(); StudioStageController.SearchQuery = capTag; StudioStageController.ShowToast(string.Format(Strings.ToastTagFilterFormat, capTag)); return Task.CompletedTask; }));
            }
        }

        var compiled = TrackSearchService.CompileQuery(q);
        int trackHits = 0;
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (PlaylistDocument pl in PlaylistService.Playlists)
        {
            TrackItem[] tracks = pl.GetTracksSnapshot();
            for (int ti = 0; ti < tracks.Length; ti++)
            {
                if (trackHits >= 10) break;
                TrackItem t = tracks[ti];
                if (!seen.Add(t.FilePath)) continue;
                if (compiled.IsEmpty || compiled.Matches(t))
                {
                    TrackItem track = t;
                    PlaylistDocument parentPl = pl;
                    string durPart = t.DurationSeconds > 0 ? $" · {t.FormattedDuration}" : string.Empty;
                    string ratePart = t.Rating > 0 ? $" · ★{t.Rating}" : string.Empty;
                    string folderPart = !string.IsNullOrWhiteSpace(t.FolderName) ? $" · {t.FolderName}" : string.Empty;
                    results.Add(new(t.FormatBadge, t.DisplayTitle, $"{pl.Name}{durPart}{ratePart}{folderPart}", () => AudioEngine.PlayFromListAsync(parentPl.GetTracksSnapshot(), track), track));
                    trackHits++;
                }
            }
            if (trackHits >= 10) break;
        }

        _cachedPaletteEntries = results.Take(24).ToList();
        _lastPaletteCacheKey = cacheKey;
        return _cachedPaletteEntries;
    }
    #endregion

    #region Global Keyboard Shortcut Dispatcher
    /// <summary>Handles synthetic keyboard shortcuts sent from the debug window host bridge.</summary>
    public static void HandleDebugKeyDispatched(string code, string key) => _ = HandleGlobalKeyAsync(code, key, false, false);

    /// <summary>Handles keyboard events routed from <see cref="CoreSurfaceHost.OnGlobalKey"/>.</summary>
    public static Task HandleGlobalKeyEventAsync(CoreSurfaceHost.GlobalKeyEvent ev) =>
        HandleGlobalKeyAsync(ev.Code, ev.Key, ev.Ctrl, ev.Shift, ev.Alt, ev.Chord);

    /// <summary>Dispatches global hotkeys, remappable registry bindings, and fallback single-key controls.</summary>
    public static async Task HandleGlobalKeyAsync(string code, string key, bool ctrl, bool shift, bool alt = false, string? chord = null)
    {
        if (DialogWindowState.ActiveDialog == CompactDialogKind.ConfirmDestructive && (code == "Enter" || key == "Enter"))
        {
            DialogWindowState.ResolveDestructiveConfirmation(true);
            return;
        }

        if (key == "Escape")
        {
            MainEvents.Trigger("OnEscapeTransientPopups");
            if (StudioContextMenuService.Active is not null)
            {
                StudioContextMenuService.Dismiss();
                return;
            }
        }

        if ((StudioStageController.IsWindowOpen(LayoutService.PanelDialog) || StudioStageController.IsWindowOpen(LayoutService.PanelPalette)) && key != "Escape" && code != "Escape")
            return;

        string effectiveChord = !string.IsNullOrWhiteSpace(chord)
            ? chord
            : HotkeyRegistry.BuildChordFromEvent(code, key, ctrl, shift, alt);
        if (HotkeyRegistry.TryResolveChord(effectiveChord, out string resolvedActionId, out bool defaultWasReassigned))
        {
            await ExecuteHotkeyActionAsync(resolvedActionId, shift);
            StudioStageController.NotifyStageStateChanged();
            return;
        }
        if (defaultWasReassigned)
            return;

        if (ctrl && key is "f" or "F")
        {
            StudioStageController.RequestFocusTracksSearch();
            return;
        }
        if (ctrl && key is { Length: 1 } && key[0] is >= '0' and <= '5')
        {
            int stars = key[0] - '0';
            if ((AudioEngine.CurrentTrack ?? StudioStageController.SelectedTrack) is { } target)
            {
                StudioPlaylistController.RateTrackOrSelection(target, stars);
                StudioStageController.NotifyStageStateChanged();
            }
            return;
        }
        if (ctrl && key is "k" or "K")
        {
            StudioStageController.ToggleEphemeralWindow(LayoutService.PanelPalette, OpenCommandPalette);
            StudioStageController.NotifyStageStateChanged();
            return;
        }
        if (ctrl && key is "h" or "H")
        {
            StudioStageController.ToggleEphemeralWindow(LayoutService.PanelHistory, StudioStageController.OpenHistoryWindow);
            StudioStageController.NotifyStageStateChanged();
            return;
        }
        if (ctrl && key is "a" or "A")
        {
            if (StudioStageController.FilteredTracks.Count > 0)
            {
                PlaylistService.SelectAllTracks(StudioStageController.FilteredTracks);
                StudioStageController.ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, StudioStageController.FilteredTracks.Count));
                StudioStageController.NotifyStageStateChanged();
            }
            return;
        }
        if (ctrl && key is "z" or "Z")
        {
            if (shift) StudioPlaylistController.RedoLastPlaylistAction();
            else StudioPlaylistController.UndoLastPlaylistAction();
            StudioStageController.NotifyStageStateChanged();
            return;
        }
        if (ctrl && key is "y" or "Y")
        {
            StudioPlaylistController.RedoLastPlaylistAction();
            StudioStageController.NotifyStageStateChanged();
            return;
        }
        if (ctrl && key is "c" or "C")
        {
            List<TrackItem> targets = PlaylistService.SelectedTracks.Count > 0
                ? PlaylistService.SelectedTracks.ToList()
                : (AudioEngine.CurrentTrack is { } curToCopy ? [curToCopy] : []);
            if (targets.Count > 0)
            {
                if (shift) StudioPlaylistController.CopyTrackPathsToClipboard(targets);
                else StudioPlaylistController.CopyTrackNamesToClipboard(targets);
                StudioStageController.NotifyStageStateChanged();
            }
            return;
        }
        if (ctrl && key is "v" or "V")
        {
            await StudioPlaylistController.PastePathsFromClipboardAsync();
            StudioStageController.NotifyStageStateChanged();
            return;
        }
        if (key is { Length: 1 } && key[0] is >= '1' and <= '9' && !ctrl)
        {
            if (PlaylistService.GetByHotkeySlot(key[0] - '0') is { } pl)
            {
                if (PlaylistService.SelectedTracks.Count > 1)
                {
                    int n = PlaylistService.AddTracks(pl, PlaylistService.SelectedTracks.ToList());
                    StudioStageController.ShowToast(n > 0 ? string.Format(Strings.ToastTracksAddedToPlCountFormat, n, pl.Name) : string.Format(Strings.ToastSelectedAlreadyInPlFormat, pl.Name));
                }
                else
                {
                    StudioPlaylistController.QuickAddCurrentToPlaylist(pl);
                }
                StudioStageController.NotifyStageStateChanged();
            }
            return;
        }

        switch (code)
        {
            case "F1": StudioStageController.ToggleEphemeralWindow(LayoutService.PanelShortcuts, StudioStageController.OpenShortcutsWindow); break;
            case "F6": AudioEngine.SetLoopAHere(); StudioStageController.ShowToast(string.Format(Strings.ToastLoopPointAFormat, TrackItem.FormatTime(AudioEngine.Position))); break;
            case "F7": AudioEngine.SetLoopBHere(); StudioStageController.ShowToast(string.Format(Strings.ToastLoopPointBFormat, TrackItem.FormatTime(AudioEngine.Position))); break;
            case "F8": AudioEngine.ClearAbLoop(); StudioStageController.ShowToast(Strings.ToastAbLoopCleared); break;
            case "F2":
                if (StudioStageController.ActivePlaylist is { } plToRename && !StudioStageController.IsWindowOpen(LayoutService.PanelDialog) && !StudioStageController.IsWindowOpen(LayoutService.PanelPalette))
                    StudioPlaylistController.StartRenamePlaylist(plToRename);
                break;
            case "Space":
                if (shift) StudioAudioController.RestartCurrentTrack();
                else StudioAudioController.TogglePlayPause();
                break;
            case "Enter":
                if (!StudioStageController.IsWindowOpen(LayoutService.PanelDialog) && !StudioStageController.IsWindowOpen(LayoutService.PanelPalette) && StudioStageController.SelectedTrack is { } selToPlay)
                    await StudioAudioController.PlayTrackFromActivePlaylistAsync(selToPlay);
                break;
            case "Delete":
                if (ctrl)
                {
                    await StudioPlaylistController.RemoveCurrentTrackAndPlayNextAsync();
                }
                else if (StudioStageController.ActivePlaylist is { } delPl && PlaylistService.SelectedTracks.Count > 0)
                {
                    List<TrackItem> sel = PlaylistService.SelectedTracks.ToList();
                    string msg = sel.Count == 1
                        ? string.Format(Strings.ConfirmRemoveTrackMessageFormat, sel[0].DisplayTitle)
                        : string.Format(Strings.ConfirmRemoveTracksMessageFormat, sel.Count);
                    await DestructiveActionGuard.RunConfirmedAsync(
                        Strings.ConfirmRemoveTrackTitle,
                        msg,
                        () =>
                        {
                            int n = PlaylistService.RemoveTracks(delPl, sel);
                            if (n > 0) StudioStageController.ShowToast(string.Format(Strings.ToastTracksRemovedUndoFormat, n));
                        });
                }
                break;
            case "ArrowRight":
                if (ctrl) await StudioAudioController.NextTrackAsync();
                else AudioEngine.Seek(AudioEngine.Position + TimeSpan.FromSeconds(shift ? 30 : 5));
                break;
            case "ArrowLeft":
                if (ctrl) await StudioAudioController.PreviousTrackAsync();
                else AudioEngine.Seek(AudioEngine.Position - TimeSpan.FromSeconds(shift ? 30 : 5));
                break;
            case "ArrowUp":
                if (shift) StudioAudioController.StepPlaybackSpeed(+1);
                else if (ctrl) StudioAudioController.StepMasterVolume(+0.01f, showToast: true);
                else StudioAudioController.StepMasterVolume(+AudioEngine.VolumeWheelStep, showToast: false);
                break;
            case "ArrowDown":
                if (shift) StudioAudioController.StepPlaybackSpeed(-1);
                else if (ctrl) StudioAudioController.StepMasterVolume(-0.01f, showToast: true);
                else StudioAudioController.StepMasterVolume(-AudioEngine.VolumeWheelStep, showToast: false);
                break;
            case "Home":
                if (shift) StudioStageController.SelectEdgeTrack(top: true);
                else if (AudioEngine.CanSeek) { AudioEngine.Seek(TimeSpan.Zero); StudioStageController.ShowToast(Strings.ToastRewoundZero); }
                break;
            case "End": StudioStageController.SelectEdgeTrack(top: false); break;
            case "PageUp": StudioPlaylistController.StepActivePlaylist(-1); break;
            case "PageDown": StudioPlaylistController.StepActivePlaylist(+1); break;
            case "AltArrowUp":
                if (shift) StudioPlaylistController.MoveSelectedTracksToEdge(toTop: true);
                else StudioPlaylistController.MoveSelectedTrackBy(-1);
                break;
            case "AltArrowDown":
                if (shift) StudioPlaylistController.MoveSelectedTracksToEdge(toTop: false);
                else StudioPlaylistController.MoveSelectedTrackBy(+1);
                break;
            case "AltArrowLeft": StudioPlaylistController.StepContextualChapter(-1); break;
            case "AltArrowRight": StudioPlaylistController.StepContextualChapter(+1); break;
            case "AltEnter":
                if ((StudioStageController.SelectedTrack ?? AudioEngine.CurrentTrack) is { } altInsp)
                    StudioStageController.OpenTrackInspector(altInsp);
                break;
            case "AltKeyX": StudioAudioController.CycleEqPreset(shift ? -1 : 1); break;
            case "AltKeyT": await StudioAudioController.CycleThemeAsync(shift ? -1 : 1); break;
            case "AltKeyS": StudioAudioController.ToggleStopAfterCurrentTrack(); break;
            case "AltKeyA": StudioStageController.ToggleAlwaysOnTop(); break;
            case "AltKeyW": StudioStageController.ArrangeWindows(); break;
            case "AltKeyL": StudioStageController.ToggleEphemeralWindow(LayoutService.PanelLibraryStats, StudioStageController.OpenLibraryOverviewModal); break;
            case "AltKeyF": StudioStageController.ToggleFocusMode(); break;
            case "AltKeyZ": StudioAudioController.CycleSleepTimer(cancel: shift); break;
            case "AltKeyV": StudioAudioController.ToggleSeekWaveform(); break;
            case "AltKeyP": await StudioAudioController.ToggleVisualizerPeakHoldAsync(); break;
            case "AltKeyN": StudioAudioController.ToggleAutoNormalizeLoudness(); break;
            case "AltKeyR": await StudioPlaylistController.PlayRandomInActivePlaylistAsync(); break;
            case "Minus":
                if (shift) StudioAudioController.SetPlaybackSpeed(MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed - 0.10f, 0.25f, 3.0f), 3));
                else StudioAudioController.StepPlaybackSpeed(-1);
                break;
            case "Equal":
                if (shift) StudioAudioController.SetPlaybackSpeed(MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed + 0.10f, 0.25f, 3.0f), 3));
                else StudioAudioController.StepPlaybackSpeed(+1);
                break;
            case "Backspace":
                if (shift && (AudioEngine.GetTrackerSnapshot() is not null || AudioEngine.GetRichTrackerSnapshot() is not null))
                {
                    StudioAudioController.SetTrackerTempo(1.0);
                    StudioAudioController.SetTrackerPitch(1.0);
                    StudioStageController.ShowToast("Tracker Tempo & Pitch: 1.0x");
                }
                else
                {
                    AudioEngine.PlaybackSpeed = 1.0f;
                    ApplicationServices.SaveSettings();
                    StudioStageController.ShowToast(Strings.ToastPlaybackSpeedReset100);
                }
                break;
            case "Escape": StudioPlaylistController.HandleEscapeKey(); break;
            default:
                await HandleFallbackCharacterKeyAsync(code, key, ctrl, shift);
                break;
        }
        StudioStageController.NotifyStageStateChanged();
    }

    static async Task HandleFallbackCharacterKeyAsync(string code, string key, bool ctrl, bool shift)
    {
        if (key == "0" && !ctrl) { if (AudioEngine.CanSeek) { AudioEngine.Seek(TimeSpan.Zero); StudioStageController.ShowToast(Strings.ToastRewoundZero); } }
        else if (key is "c" or "C")
        {
            if (AudioEngine.ActiveSidecarBundle is { HasAny: true } scb)
                DialogWindowState.OpenSidecar(scb.HasNfo ? "nfo" : "lyrics");
            else if (StudioAudioController.GetOrBuildCultureModel() is { HasLyrics: true })
                DialogWindowState.OpenSidecar("lyrics");
            else if (AudioEngine.GetTrackerSnapshot() is not null || AudioEngine.GetRichTrackerSnapshot() is not null)
                StudioStageController.ToggleWindow(LayoutService.PanelTracker);
            else
                StudioStageController.ToggleWindow(LayoutService.PanelCulture);
        }
        else if (key is "m" or "M")
        {
            if (shift) StudioAudioController.ToggleDim();
            else StudioAudioController.ToggleMute();
        }
        else if (key is "v" or "V")
        {
            await CycleVisualizerModeWithToastAsync(shift ? -1 : 1);
        }
        else if (key is "n" or "N") await StudioAudioController.NextTrackAsync();
        else if (key is "p" or "P") await StudioAudioController.PreviousTrackAsync();
        else if (key is "b" or "B")
        {
            if (shift) StudioPlaylistController.OpenNamedBookmarkDialog();
            else StudioPlaylistController.AddCurrentTrackBookmark();
        }
        else if (key is "g" or "G") StudioStageController.ScrollToPlayingTrack();
        else if (key is "r" or "R")
        {
            if (shift) await StudioPlaylistController.PlayRandomInActivePlaylistAsync();
            else { StudioAudioController.CycleRepeat(); StudioStageController.ShowToast(AudioEngine.Repeat switch { RepeatMode.All => Strings.RepeatAll, RepeatMode.One => Strings.RepeatOne, _ => Strings.RepeatOff }); }
        }
        else if (key is "d" or "D" && shift) await StudioPlaylistController.PlayRandomDiscoveryAsync();
        else if (key is "j" or "J") StudioPlaylistController.StepSelectedTrack(+1, extendSelection: shift);
        else if (key is "k" or "K") StudioPlaylistController.StepSelectedTrack(-1, extendSelection: shift);
        else if (key is "q" or "Q")
        {
            if (shift) StudioStageController.OpenQueueWindow();
            else StudioPlaylistController.EnqueueSelectedToUpNext();
        }
        else if (key is "s" or "S")
        {
            if (shift) StudioStageController.TogglePlayerShadeMode();
            else { StudioAudioController.ToggleShuffle(); StudioStageController.ShowToast(AudioEngine.Shuffle ? Strings.ToastShuffleOn : Strings.ToastShuffleOff); }
        }
        else if (key is "t" or "T") StudioStageController.ToggleWindow(LayoutService.PanelTracker);
        else if (key is "x" or "X")
        {
            if (shift) StudioAudioController.ToggleEqBypass();
            else StudioStageController.ToggleWindow(LayoutService.PanelEq);
        }
        else if (key is "l" or "L") { StudioAudioController.CycleRepeat(); StudioStageController.ShowToast(AudioEngine.Repeat switch { RepeatMode.All => Strings.RepeatAll, RepeatMode.One => Strings.RepeatOne, _ => Strings.RepeatOff }); }
        else if (key is "i" or "I")
        {
            if (StudioStageController.IsWindowOpen(LayoutService.PanelCulture))
                StudioStageController.CloseTrackInspector();
            else if ((StudioStageController.SelectedTrack ?? AudioEngine.CurrentTrack) is { } tInsp)
                StudioStageController.OpenTrackInspector(tInsp);
            else
                StudioStageController.ToggleWindow(LayoutService.PanelCulture);
        }
        else if (key is "e" or "E")
        {
            if (PlaylistService.SelectedTracks.Count > 1) StudioPlaylistController.StartBatchEditTrackNotes(PlaylistService.SelectedTracks.ToList());
            else if ((StudioStageController.SelectedTrack ?? AudioEngine.CurrentTrack) is { } tNote) StudioPlaylistController.StartEditTrackNote(tNote);
        }
        else if (ctrl && (code == "BracketLeft" || code == "BracketRight"))
        {
            double delta = code == "BracketLeft" ? -0.5 : +0.5;
            if (shift)
            {
                AudioEngine.NudgeLoopB(delta);
                if (AudioEngine.LoopB is { } nb) StudioStageController.ShowToast(string.Format(Strings.ToastLoopEdgeBFormat, TrackItem.FormatTime(nb)));
            }
            else
            {
                AudioEngine.NudgeLoopA(delta);
                if (AudioEngine.LoopA is { } na) StudioStageController.ShowToast(string.Format(Strings.ToastLoopEdgeAFormat, TrackItem.FormatTime(na)));
            }
        }
        else if (key == "[") { AudioEngine.SetLoopAHere(); StudioStageController.ShowToast(string.Format(Strings.ToastLoopPointAFormat, TrackItem.FormatTime(AudioEngine.Position))); }
        else if (key == "]") { AudioEngine.SetLoopBHere(); StudioStageController.ShowToast(string.Format(Strings.ToastLoopPointBFormat, TrackItem.FormatTime(AudioEngine.Position))); }
        else if (key == "{" || (code == "BracketLeft" && shift))
        {
            AudioEngine.ShiftAbLoop(-2.0);
            if (AudioEngine.LoopA is { } sa && AudioEngine.LoopB is { } sb) StudioStageController.ShowToast($"A-B: {TrackItem.FormatTime(sa)} – {TrackItem.FormatTime(sb)}");
        }
        else if (key == "}" || (code == "BracketRight" && shift))
        {
            AudioEngine.ShiftAbLoop(+2.0);
            if (AudioEngine.LoopA is { } sa && AudioEngine.LoopB is { } sb) StudioStageController.ShowToast($"A-B: {TrackItem.FormatTime(sa)} – {TrackItem.FormatTime(sb)}");
        }
        else if (key == "\\") { AudioEngine.ClearAbLoop(); StudioStageController.ShowToast(Strings.ToastAbLoopCleared); }
        else if (key == "<")
        {
            if (AudioEngine.LoopA is not null && AudioEngine.LoopB is not null)
            {
                AudioEngine.ScaleAbLoop(0.5);
                if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) StudioStageController.ShowToast($"A-B (÷2): {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}");
            }
            else StudioPlaylistController.JumpToAdjacentBookmark(-1);
        }
        else if (key == ">")
        {
            if (AudioEngine.LoopA is not null && AudioEngine.LoopB is not null)
            {
                AudioEngine.ScaleAbLoop(2.0);
                if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) StudioStageController.ShowToast($"A-B (×2): {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}");
            }
            else StudioPlaylistController.JumpToAdjacentBookmark(+1);
        }
        else if (key == ",") StudioPlaylistController.JumpToAdjacentBookmark(-1);
        else if (key == ".") StudioPlaylistController.JumpToAdjacentBookmark(+1);
    }

    static async Task CycleVisualizerModeWithToastAsync(int step)
    {
        var modes = StudioAudioController.VisualizerModes;
        int curIdx = Array.FindIndex(modes, static m => string.Equals(m.Id, StudioAudioController.SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase));
        if (curIdx < 0) curIdx = 0;
        var next = modes[(curIdx + step + modes.Length) % modes.Length];
        await StudioAudioController.SelectVisualizerModeAsync(next.Id);
        StudioStageController.ShowToast(string.Format(Strings.ToastVisualizerModeFormat, next.Label()));
    }

    /// <summary>Executes a remappable hotkey action identifier resolved from <see cref="HotkeyRegistry"/>.</summary>
    public static async Task ExecuteHotkeyActionAsync(string actionId, bool shift)
    {
        switch (actionId)
        {
            case "play-pause": StudioAudioController.TogglePlayPause(); break;
            case "restart-track": StudioAudioController.RestartCurrentTrack(); break;
            case "next-track": await StudioAudioController.NextTrackAsync(); break;
            case "prev-track": await StudioAudioController.PreviousTrackAsync(); break;
            case "shuffle": StudioAudioController.ToggleShuffle(); StudioStageController.ShowToast(AudioEngine.Shuffle ? Strings.ToastShuffleOn : Strings.ToastShuffleOff); break;
            case "repeat": StudioAudioController.CycleRepeat(); StudioStageController.ShowToast(AudioEngine.Repeat switch { RepeatMode.All => Strings.RepeatAll, RepeatMode.One => Strings.RepeatOne, _ => Strings.RepeatOff }); break;
            case "mute": StudioAudioController.ToggleMute(); break;
            case "dim": StudioAudioController.ToggleDim(); break;
            case "speed-reset": AudioEngine.PlaybackSpeed = 1.0f; ApplicationServices.ScheduleSaveSettings(); StudioStageController.ShowToast(Strings.ToastPlaybackSpeedReset100); break;
            case "random-discovery": await StudioPlaylistController.PlayRandomDiscoveryAsync(); break;
            case "random-active": await StudioPlaylistController.PlayRandomInActivePlaylistAsync(); break;
            case "ab-set-a": AudioEngine.SetLoopAHere(); StudioStageController.ShowToast(string.Format(Strings.ToastLoopPointAFormat, TrackItem.FormatTime(AudioEngine.Position))); break;
            case "ab-set-b": AudioEngine.SetLoopBHere(); StudioStageController.ShowToast(string.Format(Strings.ToastLoopPointBFormat, TrackItem.FormatTime(AudioEngine.Position))); break;
            case "ab-clear": AudioEngine.ClearAbLoop(); StudioStageController.ShowToast(Strings.ToastAbLoopCleared); break;
            case "bookmark-add": StudioPlaylistController.AddCurrentTrackBookmark(); break;
            case "bookmark-named": StudioPlaylistController.OpenNamedBookmarkDialog(); break;
            case "palette": StudioStageController.ToggleEphemeralWindow(LayoutService.PanelPalette, OpenCommandPalette); break;
            case "history": StudioStageController.ToggleEphemeralWindow(LayoutService.PanelHistory, StudioStageController.OpenHistoryWindow); break;
            case "queue-window":
            case "switch-upnext":
                StudioStageController.OpenQueueWindow();
                break;
            case "add-folder":
                await StudioPlaylistController.AddFolderFilesAsync();
                break;
            case "reveal-track":
                if ((AudioEngine.CurrentTrack ?? StudioStageController.SelectedTrack) is { } rt)
                    WindowHostBridge.OpenInExplorer?.Invoke(rt.FilePath);
                break;
            case "save-upnext":
                if (PlaylistService.UpNextPlaylist.TrackCount > 0)
                    DialogWindowState.OpenSaveEphemeralPlaylistDialog($"Liste {DateTime.Now:HH:mm}");
                break;
            case "hide-to-tray":
                WindowHostBridge.HideToTray?.Invoke();
                break;
            case "toggle-player-maximize":
                StudioStageController.TogglePanelMaximize(LayoutService.PanelPlayer);
                break;
            case "toggle-visualizer-overlay":
                StudioAudioController.ToggleVisualizerOverlay();
                break;
            case "add-visualizer-slot":
                StudioAudioController.AddVisualizerSlotFromUi();
                break;
            case "toggle-preserve-pitch":
                StudioAudioController.TogglePreservePitch();
                break;
            case "pitch-reset":
                StudioAudioController.SetPitchSemitones(0f);
                break;
            case "video-fullscreen":
                MainEvents.Trigger("RequestVideoFullscreen");
                break;
            case "select-all":
                if (StudioStageController.FilteredTracks.Count > 0)
                {
                    PlaylistService.SelectAllTracks(StudioStageController.FilteredTracks);
                    StudioStageController.ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, StudioStageController.FilteredTracks.Count));
                }
                break;
            case "copy-paste":
                if (PlaylistService.SelectedTracks.Count > 0)
                    StudioPlaylistController.CopyTrackNamesToClipboard(PlaylistService.SelectedTracks.ToList());
                else if (AudioEngine.CurrentTrack is { } curToCopy)
                    StudioPlaylistController.CopyTrackNamesToClipboard([curToCopy]);
                break;
            case "bookmark-step":
                StudioPlaylistController.JumpToAdjacentBookmark(shift ? -1 : +1);
                break;
            case "seek-nav":
                if (AudioEngine.CanSeek)
                    AudioEngine.Seek(AudioEngine.Position + TimeSpan.FromSeconds(shift ? -5 : +5));
                break;
            case "vol-speed":
                StudioAudioController.StepMasterVolume(shift ? -AudioEngine.VolumeWheelStep : +AudioEngine.VolumeWheelStep, showToast: true);
                break;
            case "toggle-button-factory":
                WindowHostBridge.TogglePanelWindow?.Invoke(LayoutService.PanelButtonFactory);
                break;
            case "audio-dsp-cycle":
                AudioEngine.Enhancer.CyclePreset(shift ? -1 : 1);
                StudioStageController.ShowToast($"{Strings.EqTabEnhancer}: {AudioEngine.Enhancer.ActivePreset}");
                break;
            case "shade-mode": StudioStageController.TogglePlayerShadeMode(); break;
            case "toggle-eq": StudioStageController.ToggleWindow(LayoutService.PanelEq); break;
            case "toggle-tracker": StudioStageController.ToggleWindow(LayoutService.PanelTracker); break;
            case "toggle-culture":
                if (StudioStageController.IsWindowOpen(LayoutService.PanelCulture)) StudioStageController.CloseTrackInspector();
                else if ((StudioStageController.SelectedTrack ?? AudioEngine.CurrentTrack) is { } ti) StudioStageController.OpenTrackInspector(ti);
                else StudioStageController.ToggleWindow(LayoutService.PanelCulture);
                break;
            case "toggle-sidecar":
                if (AudioEngine.ActiveSidecarBundle is { HasAny: true } scb) DialogWindowState.OpenSidecar(scb.HasNfo ? "nfo" : "lyrics");
                else StudioStageController.ToggleWindow(LayoutService.PanelCulture);
                break;
            case "cycle-vis":
                await CycleVisualizerModeWithToastAsync(shift ? -1 : 1);
                break;
            case "arrange-windows": StudioStageController.ArrangeWindows(); break;
            case "eq-cycle": StudioAudioController.CycleEqPreset(shift ? -1 : 1); break;
            case "shortcuts-help": StudioStageController.ToggleEphemeralWindow(LayoutService.PanelShortcuts, StudioStageController.OpenShortcutsWindow); break;
            case "search-tracks": StudioStageController.RequestFocusTracksSearch(); break;
            case "focus-playing": StudioStageController.ScrollToPlayingTrack(); break;
            case "enqueue-selected": StudioPlaylistController.EnqueueSelectedToUpNext(); break;
            case "edit-note":
                if (PlaylistService.SelectedTracks.Count > 1) StudioPlaylistController.StartBatchEditTrackNotes(PlaylistService.SelectedTracks.ToList());
                else if ((StudioStageController.SelectedTrack ?? AudioEngine.CurrentTrack) is { } tn) StudioPlaylistController.StartEditTrackNote(tn);
                break;
            case "rename-playlist": if (StudioStageController.ActivePlaylist is { } plR) StudioPlaylistController.StartRenamePlaylist(plR); break;
            case "undo": StudioPlaylistController.UndoLastPlaylistAction(); break;
            case "redo": StudioPlaylistController.RedoLastPlaylistAction(); break;
            default:
                await StudioAudioController.ExecuteActionAsync(actionId);
                break;
        }
    }
    #endregion
}
