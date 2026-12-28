using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Pages;

/// <summary>Global keyboard shortcuts, Ctrl+K Command Palette, theme/language/settings actions.</summary>
public partial class Home
{
    #region Command Palette (Ctrl+K)
    void OpenCommandPalette()
    {
        ActiveContextMenu = null;
        DialogWindowState.OpenCommandPalette();
    }

    static void CloseCommandPalette() => WindowHostBridge.ClosePanelWindow?.Invoke(LayoutService.PanelPalette);

    void OnPaletteQueryChanged(string? v)
    {
        CommandPaletteQuery = v ?? string.Empty;
        PaletteSelectedIndex = 0;
    }

    async Task OnPaletteKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") { CloseCommandPalette(); return; }
        var entries = GetFilteredPaletteEntries();
        if (entries.Count == 0) return;

        if (e.Key == "ArrowDown")
        {
            PaletteSelectedIndex = (PaletteSelectedIndex + 1) % entries.Count;
            return;
        }
        if (e.Key == "ArrowUp")
        {
            PaletteSelectedIndex = (PaletteSelectedIndex - 1 + entries.Count) % entries.Count;
            return;
        }
        if (e.Key == "Enter")
        {
            int idx = Math.Clamp(PaletteSelectedIndex, 0, entries.Count - 1);
            await ExecutePaletteEntryAsync(entries[idx]);
        }
    }

    async Task ExecutePaletteEntryAsync(PaletteEntry entry)
    {
        CloseCommandPalette();
        await entry.Run();
        StateHasChanged();
    }

    (string Query, long PlaylistsRev, string? ActivePlId, string? CurrentTrackPath, bool Dimmed, bool StopAfter, float Speed, int QueueCount, string ThemeName, string Lang) _lastPaletteCacheKey;
    List<PaletteEntry> _cachedPaletteEntries = [];

    List<PaletteEntry> GetFilteredPaletteEntries()
    {
        string q = CommandPaletteQuery.Trim();
        var cacheKey = (
            q,
            PlaylistService.PlaylistsRevision,
            ActivePlaylist?.Id,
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

        // Quick commands
        string cmdBadge = Strings.PaletteBadgeCommand;
        List<PaletteEntry> commands =
        [
            new(cmdBadge, Strings.PaletteShadeTitle, Strings.PaletteShadeSub, () => { TogglePlayerShadeMode(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.HideToTrayLabel, Strings.PaletteHideTraySub, () => { WindowHostBridge.HideToTray?.Invoke(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.ArrangeWindows, Strings.PaletteArrangeSub, () => { ArrangeWindows(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteRepairAllTitle, Strings.PaletteRepairAllSub, RepairAllPlaylistsAsync),
            new(cmdBadge, Strings.PaletteDedupAllTitle, Strings.PaletteDedupAllSub, () => { DeduplicateAllPlaylists(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteRemoveMissingAllTitle, Strings.PaletteRemoveMissingAllSub, () => { RemoveMissingAllPlaylists(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.LibraryOverviewTitle, Strings.PaletteLibraryStatsSub, () => { OpenLibraryOverviewModal(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteMergeAllTitle, Strings.PaletteMergeAllSub, () => { MergeAllPlaylistsFromMenu(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteHistoryTitle, Strings.PaletteHistorySub, () => { OpenHistoryWindow(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteQueueTitle, string.Format(Strings.PaletteQueueSubFormat, AudioEngine.UpNextQueue.Count), () => { OpenQueueWindow(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteShuffleQueueTitle, Strings.PaletteShuffleQueueSub, () => { AudioEngine.ShuffleUpNext(); ShowToast(AudioEngine.UpNextQueue.Count >= 2 ? Strings.ToastQueueShuffled : Strings.ToastQueueNeed2Shuffle); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteReverseQueueTitle, Strings.PaletteReverseQueueSub, () => { AudioEngine.ReverseUpNext(); ShowToast(AudioEngine.UpNextQueue.Count >= 2 ? Strings.ToastQueueReversed : Strings.ToastQueueNeed2Reverse); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteOpenUserDataTitle, Strings.PaletteOpenUserDataSub, () => { OpenUserDataFolder(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PalettePasteClipboardTitle, Strings.PalettePasteClipboardSub, PastePathsFromClipboardAsync),
            new(cmdBadge, Strings.PaletteCopyMarkdownTitle, Strings.PaletteCopyMarkdownSub, () => { if (ActivePlaylist is { } ap) { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistAsMarkdown(ap)); ShowToast(string.Format(Strings.ToastPlaylistCopiedMarkdownFormat, ap.Name)); } return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteExportCsvTitle, Strings.PaletteExportCsvSub, () => ActivePlaylist is { } ap ? ExportPlaylistCsvAsync(ap) : Task.CompletedTask),
            new(cmdBadge, Strings.PaletteExportHtmlTitle, Strings.PaletteExportHtmlSub, () => ActivePlaylist is { } ap ? ExportPlaylistHtmlAsync(ap) : Task.CompletedTask),
            new(cmdBadge, Strings.PaletteReverseActiveTitle, Strings.PaletteReverseActiveSub, async () => { if (ActivePlaylist is { } ap) { await PlaylistService.SortTracksAsync(ap, "reverse"); SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastPlaylistReversedFormat, ap.Name))); } }),
            new(cmdBadge, Strings.PaletteSortRatingTitle, Strings.PaletteSortRatingSub, async () => { if (ActivePlaylist is { } ap) { await PlaylistService.SortTracksAsync(ap, "rating"); SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastPlaylistSortedByRatingFormat, ap.Name))); } }),
            new(cmdBadge, Strings.PaletteSortDurAscTitle, Strings.PaletteSortDurAscSub, async () => { if (ActivePlaylist is { } ap) { await PlaylistService.SortTracksAsync(ap, "duration-asc"); SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastPlaylistSortedShortLongFormat, ap.Name))); } }),
            new(cmdBadge, Strings.PaletteParseArtistTitle, Strings.PaletteParseArtistSub, () => { if (ActivePlaylist is { } ap) { int c = PlaylistService.ParseArtistsFromFilenames(ap); ShowToast(c > 0 ? string.Format(Strings.ToastParsedArtistCountFormat, c) : Strings.ToastParsedArtistNone); } return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSplitCategoryTitle, Strings.PaletteSplitCategorySub, () => { if (ActivePlaylist is { } ap) { var p = PlaylistService.SplitPlaylistByCategory(ap); ShowToast(p.Count > 0 ? string.Format(Strings.ToastCategorySublistsCreatedFormat, p.Count) : Strings.ToastNeed2CategoriesToSplit); } return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSplitChunksTitle, Strings.PaletteSplitChunksSub, () => { if (ActivePlaylist is { } ap) { var p = PlaylistService.SplitPlaylistIntoChunks(ap, 50); ShowToast(p.Count > 0 ? string.Format(Strings.ToastChunksCreatedFormat, p.Count) : Strings.ToastNeed51TracksToSplit); } return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteNamedBookmarkTitle, Strings.PaletteNamedBookmarkSub, () => { OpenNamedBookmarkDialog(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteTrackInspectorTitle, Strings.PaletteTrackInspectorSub, () => { if ((SelectedTrack ?? AudioEngine.CurrentTrack) is { } ti) OpenTrackInspector(ti); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteQuickAb5Title, Strings.PaletteQuickAb5Sub, () => { AudioEngine.SetQuickAbLoop(5); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteQuickAb10Title, Strings.PaletteQuickAb10Sub, () => { AudioEngine.SetQuickAbLoop(10); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteAnalyzeLoudnessTitle, Strings.PaletteAnalyzeLoudnessSub, () => AnalyzePlaylistLoudnessFromMenuAsync(ActivePlaylist)),
            new(cmdBadge, Strings.PaletteImportFolderTitle, Strings.PaletteImportFolderSub, ImportPlaylistsFromFolderAsync),
            new(cmdBadge, Strings.PaletteExportAllM3u8Title, Strings.PaletteExportAllM3u8Sub, ExportAllPlaylistsM3u8Async),
            new(cmdBadge, Strings.PaletteExportAllMcpplTitle, Strings.PaletteExportAllMcpplSub, ExportAllPlaylistsMcpplAsync),
            new(cmdBadge, Strings.PaletteDimTitle, AudioEngine.IsDimmed ? Strings.PaletteDimActiveSub : Strings.PaletteDimInactiveSub, () => { ToggleDim(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteNextEqTitle, string.Format(Strings.PaletteActiveValueSubFormat, AudioEngine.Equalizer.ActivePreset), () => { CycleEqPreset(1); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteResetSpeedTitle, string.Format(Strings.PaletteActiveSpeedSubFormat, AudioEngine.PlaybackSpeed), () => { SetPlaybackSpeed(1.0f); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteNextThemeTitle, string.Format(Strings.PaletteActiveThemeSubFormat, ThemeManager.Current.Name), () => CycleThemeAsync(1)),
            new(cmdBadge, Strings.PaletteStopAfterTitle, AudioEngine.StopAfterCurrentTrack ? Strings.PaletteOnSelectToCancelSub : Strings.PaletteStopAfterOffSub, () => { ToggleStopAfterCurrentTrack(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteAlwaysOnTopTitle, IsAlwaysOnTop ? Strings.StatusOnWord : Strings.StatusOffWord, () => { ToggleAlwaysOnTop(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteFocusModeTitle, _focusHiddenPanels is { Count: > 0 } ? string.Format(Strings.PaletteFocusActiveSubFormat, _focusHiddenPanels.Count) : Strings.PaletteFocusInactiveSub, () => { ToggleFocusMode(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSleepCycleTitle, AudioEngine.SleepTimerRemaining is { } srem ? string.Format(Strings.PaletteSleepActiveSubFormat, Math.Ceiling(srem.TotalMinutes)) : Strings.PaletteSleepInactiveSub, () => { CycleSleepTimer(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteWaveformToggleTitle, AppSettings.ShowSeekWaveform.Value ? Strings.StatusOnWord : Strings.StatusOffWord, () => { ToggleSeekWaveform(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PalettePeakHoldToggleTitle, AppSettings.VisualizerPeakHold.Value ? Strings.StatusOnWord : Strings.StatusOffWord, ToggleVisualizerPeakHoldAsync),
            new(cmdBadge, Strings.PaletteAutoRmsToggleTitle, AppSettings.AutoNormalizeLoudness.Value ? Strings.PaletteAutoRmsOnSub : Strings.StatusOffWord, () => { ToggleAutoNormalizeLoudness(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteExportJsonTitle, Strings.PaletteExportJsonSub, () => ActivePlaylist is { } ap ? ExportPlaylistJsonAsync(ap) : Task.CompletedTask),
            new(cmdBadge, Strings.PaletteRandomDiscoveryTitle, Strings.PaletteRandomDiscoverySub, PlayRandomDiscoveryAsync),
            new(cmdBadge, Strings.PaletteRandomSeekTitle, Strings.PaletteRandomSeekSub, () => { SeekRandomPosition(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteRandomMini15Title, Strings.PaletteRandomMini15Sub, () => { if (ActivePlaylist is { } ap && PlaylistService.CreateRandomSamplePlaylist(ap, 15) is { } s) { PlaylistService.SetActivePlaylist(s); ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, s.Name, s.TrackCount)); } return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSkipSilenceTitle, AppSettings.SkipSilenceEnabled.Value ? Strings.PaletteOnSelectToDisableSub : Strings.PaletteOffSelectToEnableSub, () => { ToggleSkipSilence(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.FindUncategorizedLabel, Strings.PaletteUncategorizedSub, FindUncategorizedInFolderAsync),
            new(cmdBadge, Strings.PaletteCrossDupTitle, Strings.PaletteCrossDupSub, () => { CreateCrossPlaylistDuplicatesFromMenu(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteRetroTitle, Strings.PaletteRetroSub, () => { CreateSmartPlaylistFromMenu("retro"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartUnplayedName, Strings.PaletteUnplayedSub, () => { CreateSmartPlaylistFromMenu("unplayed"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteBookmarkedTitle, Strings.PaletteBookmarkedSub, () => { CreateSmartPlaylistFromMenu("bookmarked"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteNotedTitle, Strings.PaletteNotedSub, () => { CreateSmartPlaylistFromMenu("noted"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteGainedTitle, Strings.PaletteGainedSub, () => { CreateSmartPlaylistFromMenu("gained"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartLongName, Strings.PaletteLongSub, () => { CreateSmartPlaylistFromMenu("long"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartShortName, Strings.PaletteShortSub, () => { CreateSmartPlaylistFromMenu("short"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartLosslessName, Strings.PaletteLosslessSub, () => { CreateSmartPlaylistFromMenu("lossless"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartRecentFilesName, Strings.PaletteRecentFilesSub, () => { CreateSmartPlaylistFromMenu("recent-files"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartNoArtistName, Strings.PaletteNoArtistSub, () => { CreateSmartPlaylistFromMenu("no-artist"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartUniqueOnlyName, Strings.PaletteUniqueOnlySub, () => { CreateSmartPlaylistFromMenu("unique-only"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartAllMissingName, Strings.PaletteAllMissingSub, () => { CreateSmartPlaylistFromMenu("all-missing"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartHighGainName, Strings.PaletteHighGainSub, () => { CreateSmartPlaylistFromMenu("high-gain"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.SmartConsoleChipName, Strings.PaletteConsoleChipSub, () => { CreateSmartPlaylistFromMenu("console-chip"); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteCopyStatsTitle, Strings.PaletteCopyStatsSub, () => { if (ActivePlaylist is { } ap) CopyPlaylistStatsSummary(ap); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteCopyEqTitle, Strings.PaletteCopyEqSub, () => { CopyEqToClipboard(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PalettePasteEqTitle, Strings.PalettePasteEqSub, PasteEqFromClipboardAsync),
            new(cmdBadge, Strings.PaletteAutoHeadroomTitle, Strings.PaletteAutoHeadroomSub, () => { ApplyEqAutoHeadroom(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteOpenSoundFontsTitle, Strings.PaletteOpenSoundFontsSub, () => { OpenSoundFontsFolder(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSortPlHotkeyTitle, Strings.PaletteSortPlHotkeySub, () => { PlaylistService.SortPlaylists("hotkey"); ShowToast(Strings.ToastPlaylistsSortedHotkey); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteAutoAssignHotkeysTitle, Strings.PaletteAutoAssignHotkeysSub, () => { int n = PlaylistService.AutoAssignHotkeySlots(); ShowToast(string.Format(Strings.ToastHotkeysAutoAssignedFormat, n)); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSortPlAzTitle, Strings.PaletteSortPlAzSub, () => { PlaylistService.SortPlaylists("name-asc"); ShowToast(Strings.ToastPlaylistsSortedAz); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSortPlPlaysTitle, Strings.PaletteSortPlPlaysSub, () => { PlaylistService.SortPlaylists("plays-desc"); ShowToast(Strings.ToastPlaylistsSortedPlays); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSortPlRatedTitle, Strings.PaletteSortPlRatedSub, () => { PlaylistService.SortPlaylists("rated-desc"); ShowToast(Strings.ToastPlaylistsSortedRated); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteJumpOutroTitle, Strings.PaletteJumpOutroSub, () => { SeekToOutro(10); return Task.CompletedTask; }),
            new(cmdBadge, Strings.BatchStampGuidLabel, Strings.PaletteBatchStampSub, BatchStampAllPlaylistsAsync),
            new(cmdBadge, Strings.PaletteEnrichActiveTitle, Strings.PaletteEnrichActiveSub, EnrichActivePlaylistMetadataAsync),
            new(cmdBadge, Strings.PaletteScanFoldersTitle, Strings.PaletteScanFoldersSub, () => ActivePlaylist is { } ap ? ScanNewFilesInPlaylistFoldersAsync(ap) : Task.CompletedTask),
            new(cmdBadge, Strings.PaletteAddCurrentFolderTitle, Strings.PaletteAddCurrentFolderSub, () => { AddTrackFolderToActivePlaylist(AudioEngine.CurrentTrack ?? SelectedTrack); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteRemoveAndNextTitle, Strings.PaletteRemoveAndNextSub, RemoveCurrentTrackAndPlayNextAsync),
            new(cmdBadge, Strings.BackupWorkspaceLabel, Strings.PaletteBackupSub, () => { CreateWorkspaceBackupZip(); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteTrackerWinTitle, Strings.PaletteToggleWinSub, () => { ToggleWindow(LayoutService.PanelTracker); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteEqWinTitle, Strings.PaletteToggleWinSub, () => { ToggleWindow(LayoutService.PanelEq); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PanelCultureTitle, $"{Strings.CultureHistoryTitle} · {Strings.CultureCompressionMiracleTitle} · {Strings.LoopPolicyLabel}", () => { ToggleWindow(LayoutService.PanelCulture); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PanelChipLabTitle, $"{Strings.ChipLabHardwareTimeMachineTitle} · {Strings.ChipLabChannelMixerTitle} · {Strings.ChipLabTelemetryMatrixTitle}", () => { ToggleWindow(LayoutService.PanelChipLab); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteSettingsWinTitle, Strings.PaletteSettingsWinSub, () => { ToggleWindow(LayoutService.PanelSettings); return Task.CompletedTask; }),
            new(cmdBadge, Strings.PaletteCustomizeTitle, Strings.PaletteCustomizeSub, () => { ToggleCustomizeMode(); return Task.CompletedTask; })
        ];
        foreach (var th in AppThemes.All)
        {
            string tn = th.Name;
            commands.Add(new(Strings.PaletteBadgeTheme, tn, Strings.PaletteApplyThemeSub, () => SelectTheme(tn)));
        }
        foreach (var pr in LayoutService.Config.SavedPresets)
        {
            string pn = pr.Name;
            commands.Add(new(Strings.PaletteBadgeProfile, pn, Strings.PaletteLoadProfileSub, () => { LoadLayoutPreset(pn); return Task.CompletedTask; }));
        }

        // Commands ALWAYS appear first so playlists/tracks never bury actions
        int cmdCap = q.Length == 0 ? 10 : 14;
        int cmdAdded = 0;
        foreach (var cmd in commands)
        {
            if (cmdAdded >= cmdCap) break;
            if (Matches(cmd.Title, cmd.Subtitle))
            {
                results.Add(cmd);
                cmdAdded++;
            }
        }

        // Playlists (capped so 400+ playlists never bury commands on initial open)
        int maxPlaylistsInPalette = q.Length == 0 ? 5 : 10;
        int plAdded = 0;
        IEnumerable<PlaylistDocument> plSource = q.Length == 0
            ? PlaylistService.GetQuickAccessPlaylists(AudioEngine.CurrentTrack, maxPlaylistsInPalette, out _)
            : PlaylistService.Playlists;
        foreach (var pl in plSource)
        {
            if (plAdded >= maxPlaylistsInPalette) break;
            if (Matches(pl.Name, "playlist"))
            {
                var targetPl = pl;
                results.Add(new(Strings.PaletteBadgePlaylist, pl.Name, string.Format(Strings.TracksCount, pl.TrackCount), () => { PlaylistService.SetActivePlaylist(targetPl); return Task.CompletedTask; }));
                plAdded++;
            }
        }

        // Library #hashtags
        foreach (var (tag, cnt) in ExtractAllLibraryHashTags())
        {
            if (Matches(tag, "etiket tag #"))
            {
                string capTag = tag;
                results.Add(new(Strings.PaletteBadgeTag, capTag, string.Format(Strings.PaletteTagSubFormat, cnt), () => { ClearTrackFilters(); SearchQuery = capTag; ShowToast(string.Format(Strings.ToastTagFilterFormat, capTag)); return Task.CompletedTask; }));
            }
        }

        // Tracks across playlists (up to 10 matches; supports all smart operators like fmt:, cat:, r>=4, #tag)
        var compiled = TrackSearchService.CompileQuery(q);
        int trackHits = 0;
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in PlaylistService.Playlists)
        {
            var tracks = pl.GetTracksSnapshot();
            for (int ti = 0; ti < tracks.Length; ti++)
            {
                if (trackHits >= 10) break;
                var t = tracks[ti];
                if (!seen.Add(t.FilePath)) continue;
                if (compiled.IsEmpty || compiled.Matches(t))
                {
                    var track = t;
                    var parentPl = pl;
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

    void SelectSoundFont(string sfName)
    {
        AppSettings.SelectedSoundFont.Value = sfName;
        ApplicationServices.SaveSettings();
        ShowToast($"MIDI SoundFont: {Path.GetFileNameWithoutExtension(sfName)}");
    }

    void OpenSoundFontsFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.SoundFontsDirectory);
            WindowHostBridge.OpenInExplorer?.Invoke(AppPaths.SoundFontsDirectory);
            ShowToast(Strings.ToastSoundFontsFolderOpened);
        }
        catch (Exception ex)
        {
            Log($"Failed to open SoundFonts folder: {ex.Message}", isRun: IsLogEnabled);
            ShowToast(Strings.ToastSoundFontsFolderFailed);
        }
    }

    void AddSiblingTracksFromFolder(TrackItem track)
    {
        string? dir = Path.GetDirectoryName(track.FilePath);
        if (string.IsNullOrWhiteSpace(dir) || ActivePlaylist is not { } pl) return;
        _ = IngestDroppedOrPickedPathsAsync([dir], playFirstAudio: false, explicitTarget: pl);
    }

    void HandleTrackStartedRecord(TrackItem track)
    {
        PlaylistService.RecordTrackPlayed(track);
        SafeUiInvoke(() =>
        {
            DialogWindowState.SetInspectedTrack(track);
            LoadInspectedTrackDetails(track);
            RefreshPlayerPassportState(forceRebuild: true);
            RefreshCultureState(forceRebuild: true);
            StateHasChanged();
        });
    }

    void ToggleGlobalMediaKeys(bool enabled)
    {
        AppSettings.EnableGlobalMediaKeys.Value = enabled;
        ApplicationServices.SaveSettings();
        WindowHostBridge.SetGlobalMediaKeysEnabled?.Invoke(enabled);
        ShowToast(enabled ? Strings.ToastGlobalMediaKeysOn : Strings.ToastGlobalMediaKeysOff);
    }

    void SaveCurrentLayoutPreset(string? explicitName = null)
    {
        string raw = !string.IsNullOrWhiteSpace(explicitName) ? explicitName : NewPresetName;
        string name = string.IsNullOrWhiteSpace(raw) ? string.Format(Strings.DefaultProfileNameFormat, LayoutService.Config.SavedPresets.Count + 1) : raw.Trim();
        LayoutService.SaveLayoutPreset(name);
        NewPresetName = string.Empty;
        ShowToast(string.Format(Strings.ToastProfileSavedFormat, name));
    }

    void LoadLayoutPreset(string name)
    {
        if (LayoutService.ApplyLayoutPreset(name))
        {
            WindowHostBridge.ApplySavedLayoutToWindows?.Invoke();
            ShowToast(string.Format(Strings.ToastProfileLoadedFormat, name));
        }
    }

    void DeleteLayoutPreset(string name)
    {
        if (LayoutService.DeleteLayoutPreset(name))
            ShowToast(string.Format(Strings.ToastProfileDeletedFormat, name));
    }

    #endregion

    #region Settings, Theme, Language & Global Hotkeys
    Task SelectTheme(string name)
    {
        ApplicationServices.ChangeTheme(name);
        return Task.CompletedTask;
    }

    async Task CycleThemeAsync(int step = 1)
    {
        var all = AppThemes.All.ToList();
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
        ShowToast(string.Format(Strings.ToastThemeChangedFormat, ThemeManager.Current.Name));
    }

    void ToggleStopAfterCurrentTrack()
    {
        AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack;
        ShowToast(AudioEngine.StopAfterCurrentTrack ? Strings.ToastStopAfterEnabled : Strings.ToastStopAfterCanceled);
    }

    void SelectLanguage(string lang)
    {
        ApplicationServices.ChangeLanguage(lang);
    }

    void HandleDebugKeyDispatched(string code, string key) => _ = HandleGlobalKey(code, key, false, false);

    Task HandleGlobalKeyEventAsync(CoreSurfaceHost.GlobalKeyEvent ev) => HandleGlobalKey(ev.Code, ev.Key, ev.Ctrl, ev.Shift);

    async Task HandleGlobalKey(string code, string key, bool ctrl, bool shift)
    {
        if (key == "Escape")
        {
            Events.MainEvents.Trigger("OnEscapeTransientPopups");
            if (ActiveContextMenu is not null)
            {
                ActiveContextMenu = null;
                await InvokeAsync(StateHasChanged);
                return;
            }
        }

        if ((IsWindowOpen(LayoutService.PanelDialog) || IsWindowOpen(LayoutService.PanelPalette)) && key != "Escape" && code != "Escape")
            return;

        if (HotkeyRegistry.TryResolveAction(code, key, ctrl, shift, out string resolvedActionId, out bool defaultWasReassigned))
        {
            await ExecuteHotkeyActionAsync(resolvedActionId, shift);
            await InvokeAsync(StateHasChanged);
            return;
        }
        if (defaultWasReassigned)
            return;

        if (ctrl && key is "f" or "F")
        {
            if (TracksSearchBox is not null)
                await TracksSearchBox.FocusAndSelectAsync();
            return;
        }
        if (ctrl && key is { Length: 1 } && key[0] is >= '0' and <= '5')
        {
            int stars = key[0] - '0';
            var target = AudioEngine.CurrentTrack ?? SelectedTrack;
            if (target is not null)
            {
                RateTrackOrSelection(target, stars);
                await InvokeAsync(StateHasChanged);
            }
            return;
        }

        if (ctrl && key is "k" or "K")
        {
            ToggleEphemeralWindow(LayoutService.PanelPalette, OpenCommandPalette);
            await InvokeAsync(StateHasChanged);
            return;
        }

        if (ctrl && key is "h" or "H")
        {
            ToggleEphemeralWindow(LayoutService.PanelHistory, OpenHistoryWindow);
            await InvokeAsync(StateHasChanged);
            return;
        }

        if (ctrl && key is "a" or "A")
        {
            if (FilteredTracks.Count > 0)
            {
                PlaylistService.SelectAllTracks(FilteredTracks);
                ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, FilteredTracks.Count));
                await InvokeAsync(StateHasChanged);
            }
            return;
        }

        if (ctrl && key is "z" or "Z")
        {
            if (shift) RedoLastPlaylistAction();
            else UndoLastPlaylistAction();
            await InvokeAsync(StateHasChanged);
            return;
        }

        if (ctrl && key is "y" or "Y")
        {
            RedoLastPlaylistAction();
            await InvokeAsync(StateHasChanged);
            return;
        }

        if (ctrl && key is "c" or "C")
        {
            List<TrackItem> targets = PlaylistService.SelectedTracks.Count > 0
                ? PlaylistService.SelectedTracks.ToList()
                : (AudioEngine.CurrentTrack is { } curToCopy ? [curToCopy] : []);
            if (targets.Count > 0)
            {
                if (shift) CopyTrackPathsToClipboard(targets);
                else CopyTrackNamesToClipboard(targets);
                await InvokeAsync(StateHasChanged);
            }
            return;
        }

        if (ctrl && key is "v" or "V")
        {
            await PastePathsFromClipboardAsync();
            await InvokeAsync(StateHasChanged);
            return;
        }

        if (key is { Length: 1 } && key[0] is >= '1' and <= '9' && !ctrl)
        {
            int slot = key[0] - '0';
            var pl = PlaylistService.GetByHotkeySlot(slot);
            if (pl is not null)
            {
                if (PlaylistService.SelectedTracks.Count > 1)
                {
                    int n = PlaylistService.AddTracks(pl, PlaylistService.SelectedTracks.ToList());
                    ShowToast(n > 0 ? string.Format(Strings.ToastTracksAddedToPlCountFormat, n, pl.Name) : string.Format(Strings.ToastSelectedAlreadyInPlFormat, pl.Name));
                }
                else
                {
                    QuickAddCurrentToPlaylist(pl);
                }
                await InvokeAsync(StateHasChanged);
            }
            return;
        }

        switch (code)
        {
            case "F1": ToggleEphemeralWindow(LayoutService.PanelShortcuts, OpenShortcutsWindow); break;
            case "F6": AudioEngine.SetLoopAHere(); ShowToast(string.Format(Strings.ToastLoopPointAFormat, TrackItem.FormatTime(AudioEngine.Position))); break;
            case "F7": AudioEngine.SetLoopBHere(); ShowToast(string.Format(Strings.ToastLoopPointBFormat, TrackItem.FormatTime(AudioEngine.Position))); break;
            case "F8": AudioEngine.ClearAbLoop(); ShowToast(Strings.ToastAbLoopCleared); break;
            case "F2":
                if (ActivePlaylist is { } plToRename && !IsWindowOpen(LayoutService.PanelDialog) && !IsWindowOpen(LayoutService.PanelPalette))
                    StartRenamePlaylist(plToRename);
                break;
            case "Space":
                if (shift) RestartCurrentTrack();
                else TogglePlayPause();
                break;
            case "Enter":
                if (!IsWindowOpen(LayoutService.PanelDialog) && !IsWindowOpen(LayoutService.PanelPalette) && SelectedTrack is { } selToPlay)
                    await PlayTrackFromActivePlaylistAsync(selToPlay);
                break;
            case "Delete":
                if (ctrl)
                {
                    await RemoveCurrentTrackAndPlayNextAsync();
                }
                else if (ActivePlaylist is not null && PlaylistService.SelectedTracks.Count > 0)
                {
                    int n = PlaylistService.RemoveTracks(ActivePlaylist, PlaylistService.SelectedTracks.ToList());
                    if (n > 0) ShowToast(string.Format(Strings.ToastTracksRemovedUndoFormat, n));
                }
                break;
            case "ArrowRight":
                if (ctrl) await NextTrackAsync();
                else AudioEngine.Seek(AudioEngine.Position + TimeSpan.FromSeconds(shift ? 30 : 5));
                break;
            case "ArrowLeft":
                if (ctrl) await PreviousTrackAsync();
                else AudioEngine.Seek(AudioEngine.Position - TimeSpan.FromSeconds(shift ? 30 : 5));
                break;
            case "ArrowUp":
                if (shift)
                {
                    SetPlaybackSpeed(MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed + 0.05f, 0.5f, 2.0f), 2));
                }
                else if (ctrl)
                {
                    AudioEngine.Volume += 0.01f;
                    ApplicationServices.SaveSettings();
                    ShowToast(string.Format(Strings.ToastVolumePctFormat, (int)Math.Round(AudioEngine.Volume * 100)));
                }
                else
                {
                    AudioEngine.Volume += 0.05f;
                    ApplicationServices.SaveSettings();
                }
                break;
            case "ArrowDown":
                if (shift)
                {
                    SetPlaybackSpeed(MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed - 0.05f, 0.5f, 2.0f), 2));
                }
                else if (ctrl)
                {
                    AudioEngine.Volume -= 0.01f;
                    ApplicationServices.SaveSettings();
                    ShowToast(string.Format(Strings.ToastVolumePctFormat, (int)Math.Round(AudioEngine.Volume * 100)));
                }
                else
                {
                    AudioEngine.Volume -= 0.05f;
                    ApplicationServices.SaveSettings();
                }
                break;
            case "Home":
                if (shift) await SelectEdgeTrackAsync(top: true);
                else if (AudioEngine.CanSeek) { AudioEngine.Seek(TimeSpan.Zero); ShowToast(Strings.ToastRewoundZero); }
                break;
            case "End":
                await SelectEdgeTrackAsync(top: false);
                break;
            case "PageUp":
                StepActivePlaylist(-1);
                break;
            case "PageDown":
                StepActivePlaylist(+1);
                break;
            case "AltArrowUp":
                if (shift) MoveSelectedTracksToEdge(toTop: true);
                else MoveSelectedTrackBy(-1);
                break;
            case "AltArrowDown":
                if (shift) MoveSelectedTracksToEdge(toTop: false);
                else MoveSelectedTrackBy(+1);
                break;
            case "AltArrowLeft":
                StepContextualChapter(-1);
                break;
            case "AltArrowRight":
                StepContextualChapter(+1);
                break;
            case "AltEnter":
                if ((SelectedTrack ?? AudioEngine.CurrentTrack) is { } altInsp)
                    OpenTrackInspector(altInsp);
                break;
            case "AltKeyX":
                CycleEqPreset(shift ? -1 : 1);
                break;
            case "AltKeyT":
                await CycleThemeAsync(shift ? -1 : 1);
                break;
            case "AltKeyS":
                ToggleStopAfterCurrentTrack();
                break;
            case "AltKeyA":
                ToggleAlwaysOnTop();
                break;
            case "AltKeyW":
                ArrangeWindows();
                break;
            case "AltKeyL":
                ToggleEphemeralWindow(LayoutService.PanelLibraryStats, OpenLibraryOverviewModal);
                break;
            case "AltKeyF":
                ToggleFocusMode();
                break;
            case "AltKeyZ":
                CycleSleepTimer(cancel: shift);
                break;
            case "AltKeyV":
                ToggleSeekWaveform();
                break;
            case "AltKeyP":
                await ToggleVisualizerPeakHoldAsync();
                break;
            case "AltKeyN":
                ToggleAutoNormalizeLoudness();
                break;
            case "AltKeyR":
                await PlayRandomInActivePlaylistAsync();
                break;
            case "Minus":
                SetPlaybackSpeed(MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed - (shift ? 0.10f : 0.05f), 0.5f, 2.0f), 2));
                break;
            case "Equal":
                SetPlaybackSpeed(MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed + (shift ? 0.10f : 0.05f), 0.5f, 2.0f), 2));
                break;
            case "Backspace":
                if (shift && LiveTracker is not null)
                {
                    SetTrackerTempo(1.0);
                    SetTrackerPitch(1.0);
                    ShowToast("Tracker Tempo & Pitch: 1.0x");
                }
                else
                {
                    AudioEngine.PlaybackSpeed = 1.0f;
                    ApplicationServices.SaveSettings();
                    ShowToast(Strings.ToastPlaybackSpeedReset100);
                }
                break;
            case "Escape":
                HandleEscapeKey();
                break;
            default:
                if (key == "0" && !ctrl) { if (AudioEngine.CanSeek) { AudioEngine.Seek(TimeSpan.Zero); ShowToast(Strings.ToastRewoundZero); } }
                else if (key is "c" or "C")
                {
                    if (AudioEngine.ActiveSidecarBundle is { HasAny: true } scb)
                        DialogWindowState.OpenSidecar(scb.HasNfo ? "nfo" : "lyrics");
                    else if (CurrentCultureModel is { HasLyrics: true })
                        DialogWindowState.OpenSidecar("lyrics");
                    else if (LiveTracker is not null || AudioEngine.GetTrackerSnapshot() is not null)
                        ToggleWindow(LayoutService.PanelTracker);
                    else
                        ToggleWindow(LayoutService.PanelCulture);
                }
                else if (key is "m" or "M")
                {
                    if (shift) ToggleDim();
                    else ToggleMute();
                }
                else if (key is "v" or "V")
                {
                    int curIdx = Array.FindIndex(VisualizerModes, m => string.Equals(m.Id, SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase));
                    if (curIdx < 0) curIdx = 0;
                    int step = shift ? -1 : 1;
                    var next = VisualizerModes[(curIdx + step + VisualizerModes.Length) % VisualizerModes.Length];
                    await SelectVisualizerModeAsync(next.Id);
                    ShowToast(string.Format(Strings.ToastVisualizerModeFormat, next.Label()));
                }
                else if (key is "n" or "N") await NextTrackAsync();
                else if (key is "p" or "P") await PreviousTrackAsync();
                else if (key is "b" or "B")
                {
                    if (shift) OpenNamedBookmarkDialog();
                    else AddCurrentTrackBookmark();
                }
                else if (key is "g" or "G") await ScrollToPlayingTrackAsync();
                else if (key is "r" or "R")
                {
                    if (shift) await PlayRandomInActivePlaylistAsync();
                    else { CycleRepeat(); ShowToast(AudioEngine.Repeat switch { RepeatMode.All => Strings.RepeatAll, RepeatMode.One => Strings.RepeatOne, _ => Strings.RepeatOff }); }
                }
                else if (key is "d" or "D" && shift)
                {
                    await PlayRandomDiscoveryAsync();
                }
                else if (key is "j" or "J") await StepSelectedTrackAsync(+1, extendSelection: shift);
                else if (key is "k" or "K") await StepSelectedTrackAsync(-1, extendSelection: shift);
                else if (key is "q" or "Q")
                {
                    if (shift) ToggleEphemeralWindow(LayoutService.PanelQueue, OpenQueueWindow);
                    else EnqueueSelectedToUpNext();
                }
                else if (key is "s" or "S")
                {
                    if (shift) TogglePlayerShadeMode();
                    else { ToggleShuffle(); ShowToast(AudioEngine.Shuffle ? Strings.ToastShuffleOn : Strings.ToastShuffleOff); }
                }
                else if (key is "t" or "T") ToggleWindow(LayoutService.PanelTracker);
                else if (key is "x" or "X")
                {
                    if (shift) ToggleEqBypass();
                    else ToggleWindow(LayoutService.PanelEq);
                }
                else if (key is "l" or "L") { CycleRepeat(); ShowToast(AudioEngine.Repeat switch { RepeatMode.All => Strings.RepeatAll, RepeatMode.One => Strings.RepeatOne, _ => Strings.RepeatOff }); }
                else if (key is "i" or "I")
                {
                    if (IsWindowOpen(LayoutService.PanelCulture))
                        CloseTrackInspector();
                    else if ((SelectedTrack ?? AudioEngine.CurrentTrack) is { } tInsp)
                        OpenTrackInspector(tInsp);
                    else
                        ToggleWindow(LayoutService.PanelCulture);
                }
                else if (key is "e" or "E")
                {
                    if (PlaylistService.SelectedTracks.Count > 1) StartBatchEditTrackNotes(PlaylistService.SelectedTracks.ToList());
                    else if ((SelectedTrack ?? AudioEngine.CurrentTrack) is { } tNote) StartEditTrackNote(tNote);
                }
                else if (ctrl && (code == "BracketLeft" || code == "BracketRight"))
                {
                    double delta = code == "BracketLeft" ? -0.5 : +0.5;
                    if (shift)
                    {
                        AudioEngine.NudgeLoopB(delta);
                        if (AudioEngine.LoopB is { } nb) ShowToast(string.Format(Strings.ToastLoopEdgeBFormat, TrackItem.FormatTime(nb)));
                    }
                    else
                    {
                        AudioEngine.NudgeLoopA(delta);
                        if (AudioEngine.LoopA is { } na) ShowToast(string.Format(Strings.ToastLoopEdgeAFormat, TrackItem.FormatTime(na)));
                    }
                }
                else if (key == "[") { AudioEngine.SetLoopAHere(); ShowToast(string.Format(Strings.ToastLoopPointAFormat, TrackItem.FormatTime(AudioEngine.Position))); }
                else if (key == "]") { AudioEngine.SetLoopBHere(); ShowToast(string.Format(Strings.ToastLoopPointBFormat, TrackItem.FormatTime(AudioEngine.Position))); }
                else if (key == "{" || (code == "BracketLeft" && shift))
                {
                    AudioEngine.ShiftAbLoop(-2.0);
                    if (AudioEngine.LoopA is { } sa && AudioEngine.LoopB is { } sb) ShowToast($"A-B: {TrackItem.FormatTime(sa)} – {TrackItem.FormatTime(sb)}");
                }
                else if (key == "}" || (code == "BracketRight" && shift))
                {
                    AudioEngine.ShiftAbLoop(+2.0);
                    if (AudioEngine.LoopA is { } sa && AudioEngine.LoopB is { } sb) ShowToast($"A-B: {TrackItem.FormatTime(sa)} – {TrackItem.FormatTime(sb)}");
                }
                else if (key == "\\") { AudioEngine.ClearAbLoop(); ShowToast(Strings.ToastAbLoopCleared); }
                else if (key == "<")
                {
                    if (AudioEngine.LoopA is not null && AudioEngine.LoopB is not null)
                    {
                        AudioEngine.ScaleAbLoop(0.5);
                        if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b)
                            ShowToast($"A-B (÷2): {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}");
                    }
                    else JumpToAdjacentBookmark(-1);
                }
                else if (key == ">")
                {
                    if (AudioEngine.LoopA is not null && AudioEngine.LoopB is not null)
                    {
                        AudioEngine.ScaleAbLoop(2.0);
                        if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b)
                            ShowToast($"A-B (×2): {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}");
                    }
                    else JumpToAdjacentBookmark(+1);
                }
                else if (key == ",") JumpToAdjacentBookmark(-1);
                else if (key == ".") JumpToAdjacentBookmark(+1);
                break;
        }
        await InvokeAsync(StateHasChanged);
    }

    async Task ExecuteHotkeyActionAsync(string actionId, bool shift)
    {
        switch (actionId)
        {
            case "play-pause": TogglePlayPause(); break;
            case "restart-track": RestartCurrentTrack(); break;
            case "next-track": await NextTrackAsync(); break;
            case "prev-track": await PreviousTrackAsync(); break;
            case "shuffle": ToggleShuffle(); ShowToast(AudioEngine.Shuffle ? Strings.ToastShuffleOn : Strings.ToastShuffleOff); break;
            case "repeat": CycleRepeat(); ShowToast(AudioEngine.Repeat switch { RepeatMode.All => Strings.RepeatAll, RepeatMode.One => Strings.RepeatOne, _ => Strings.RepeatOff }); break;
            case "mute": ToggleMute(); break;
            case "dim": ToggleDim(); break;
            case "speed-reset": AudioEngine.PlaybackSpeed = 1.0f; ApplicationServices.ScheduleSaveSettings(); ShowToast(Strings.ToastPlaybackSpeedReset100); break;
            case "random-discovery": await PlayRandomDiscoveryAsync(); break;
            case "random-active": await PlayRandomInActivePlaylistAsync(); break;
            case "ab-set-a": AudioEngine.SetLoopAHere(); ShowToast(string.Format(Strings.ToastLoopPointAFormat, TrackItem.FormatTime(AudioEngine.Position))); break;
            case "ab-set-b": AudioEngine.SetLoopBHere(); ShowToast(string.Format(Strings.ToastLoopPointBFormat, TrackItem.FormatTime(AudioEngine.Position))); break;
            case "ab-clear": AudioEngine.ClearAbLoop(); ShowToast(Strings.ToastAbLoopCleared); break;
            case "bookmark-add": AddCurrentTrackBookmark(); break;
            case "bookmark-named": OpenNamedBookmarkDialog(); break;
            case "palette": ToggleEphemeralWindow(LayoutService.PanelPalette, OpenCommandPalette); break;
            case "history": ToggleEphemeralWindow(LayoutService.PanelHistory, OpenHistoryWindow); break;
            case "queue-window": ToggleEphemeralWindow(LayoutService.PanelQueue, OpenQueueWindow); break;
            case "shade-mode": TogglePlayerShadeMode(); break;
            case "toggle-eq": ToggleWindow(LayoutService.PanelEq); break;
            case "toggle-tracker": ToggleWindow(LayoutService.PanelTracker); break;
            case "toggle-culture":
                if (IsWindowOpen(LayoutService.PanelCulture)) CloseTrackInspector();
                else if ((SelectedTrack ?? AudioEngine.CurrentTrack) is { } ti) OpenTrackInspector(ti);
                else ToggleWindow(LayoutService.PanelCulture);
                break;
            case "toggle-sidecar":
                if (AudioEngine.ActiveSidecarBundle is { HasAny: true } scb) DialogWindowState.OpenSidecar(scb.HasNfo ? "nfo" : "lyrics");
                else ToggleWindow(LayoutService.PanelCulture);
                break;
            case "cycle-vis":
                int cIdx = Array.FindIndex(VisualizerModes, m => string.Equals(m.Id, SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase));
                if (cIdx < 0) cIdx = 0;
                var nxt = VisualizerModes[(cIdx + (shift ? -1 : 1) + VisualizerModes.Length) % VisualizerModes.Length];
                await SelectVisualizerModeAsync(nxt.Id);
                ShowToast(string.Format(Strings.ToastVisualizerModeFormat, nxt.Label()));
                break;
            case "arrange-windows": ArrangeWindows(); break;
            case "eq-cycle": CycleEqPreset(shift ? -1 : 1); break;
            case "shortcuts-help": ToggleEphemeralWindow(LayoutService.PanelShortcuts, OpenShortcutsWindow); break;
            case "search-tracks": if (TracksSearchBox is not null) await TracksSearchBox.FocusAndSelectAsync(); break;
            case "focus-playing": await ScrollToPlayingTrackAsync(); break;
            case "enqueue-selected": EnqueueSelectedToUpNext(); break;
            case "edit-note":
                if (PlaylistService.SelectedTracks.Count > 1) StartBatchEditTrackNotes(PlaylistService.SelectedTracks.ToList());
                else if ((SelectedTrack ?? AudioEngine.CurrentTrack) is { } tn) StartEditTrackNote(tn);
                break;
            case "rename-playlist": if (ActivePlaylist is { } plR) StartRenamePlaylist(plR); break;
            case "undo": UndoLastPlaylistAction(); break;
            case "redo": RedoLastPlaylistAction(); break;
        }
    }
    #endregion
}
