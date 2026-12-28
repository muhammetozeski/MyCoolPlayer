using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Pages;

/// <summary>Context menus for Player, Tracks, Playlists, EQ, Tracker, Seek, Volume, Columns, and Bookmarks.</summary>
public partial class Home
{
    #region Context Menus (Powered by Template CorePopup + PopupPoint)
    void OpenContextMenu(MouseEventArgs e, string? header, List<ContextMenuItem> items)
    {
        _contextSectionStates.Clear();
        ActiveContextMenu = new ContextMenuState
        {
            AnchorPoint = new PopupPoint(e.ClientX, e.ClientY),
            Header = header,
            Items = items
        };
        StateHasChanged();
    }

    void CloseContextMenu() => ActiveContextMenu = null;
    void DismissContextMenuIfOpen() { if (ActiveContextMenu is not null) ActiveContextMenu = null; }

    async Task InvokeContextMenuItemAsync(ContextMenuItem item)
    {
        ActiveContextMenu = null;
        if (item.Action is not null)
            await item.Action();
        StateHasChanged();
    }

    void OpenHeaderContextMenu(MouseEventArgs e, string? targetPanelId = null)
    {
        string panelId = targetPanelId ?? LayoutService.PanelPlayer;
        bool isMain = string.Equals(panelId, LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase);
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Section(Strings.TabWindowsProfiles),
            ContextMenuItem.Cmd(Strings.MenuPlaylistsItem, () => ToggleWindow(LayoutService.PanelPlaylists), isChecked: IsWindowOpen(LayoutService.PanelPlaylists)),
            ContextMenuItem.Cmd(Strings.MenuTracksItem, () => ToggleWindow(LayoutService.PanelTracks), isChecked: IsWindowOpen(LayoutService.PanelTracks)),
            ContextMenuItem.Cmd("Keygen Tracker", () => ToggleWindow(LayoutService.PanelTracker), isChecked: IsWindowOpen(LayoutService.PanelTracker)),
            ContextMenuItem.Cmd("10-Band Equalizer", () => ToggleWindow(LayoutService.PanelEq), isChecked: IsWindowOpen(LayoutService.PanelEq)),
            ContextMenuItem.Cmd(Strings.PanelCultureTitle, () => ToggleWindow(LayoutService.PanelCulture), isChecked: IsWindowOpen(LayoutService.PanelCulture)),
            ContextMenuItem.Cmd(Strings.PanelChipLabTitle, () => ToggleWindow(LayoutService.PanelChipLab), isChecked: IsWindowOpen(LayoutService.PanelChipLab)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(Strings.MenuSleepTimerSection),
            ContextMenuItem.Cmd(Strings.MenuStopWhenTrackEnds, () => { AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack; ShowToast(AudioEngine.StopAfterCurrentTrack ? Strings.ToastStopAfterEnabled : Strings.ToastCanceledShort); }, isChecked: AudioEngine.StopAfterCurrentTrack),
            ContextMenuItem.Cmd(Strings.MenuMinutes15, () => SetSleepTimer(15)),
            ContextMenuItem.Cmd(Strings.MenuMinutes30, () => SetSleepTimer(30)),
            ContextMenuItem.Cmd(Strings.MenuMinutes60, () => SetSleepTimer(60)),
            ContextMenuItem.Cmd(Strings.MenuCancelTimer, () => SetSleepTimer(null), disabled: AudioEngine.SleepTimerRemaining is null),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuKeepAlwaysOnTop, ToggleAlwaysOnTop, isChecked: IsAlwaysOnTop),
            ContextMenuItem.Cmd(Strings.HideToTrayLabel, () => WindowHostBridge.HideToTray?.Invoke()),
            ContextMenuItem.Cmd(Strings.MenuCommandPalette, OpenCommandPalette, "Ctrl+K"),
            ContextMenuItem.Cmd(Strings.MenuPlaybackHistory, OpenHistoryWindow, "Ctrl+H"),
            ContextMenuItem.Cmd(Strings.LibraryOverviewTitle, OpenLibraryOverviewModal),
            ContextMenuItem.Cmd(Strings.MenuKeyboardShortcuts, OpenShortcutsWindow, "F1"),
            ContextMenuItem.Cmd(Strings.PaletteShadeTitle, TogglePlayerShadeMode, Strings.ShortcutDoubleClick, isChecked: WindowHostBridge.IsPlayerShadeMode),
            ContextMenuItem.Cmd(Strings.ArrangeWindows, ArrangeWindows),
            ContextMenuItem.Cmd(Strings.PaletteCustomizeTitle, ToggleCustomizeMode, isChecked: LayoutService.CustomizeMode),
            ContextMenuItem.Cmd(Strings.OpenSettings, () => ToggleWindow(LayoutService.PanelSettings)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(isMain ? Strings.MenuQuitApplication : Strings.MenuHideThisWindow, () => ClosePanelWindow(panelId), danger: isMain)
        ];
        OpenContextMenu(e, GetPanelTitle(panelId), items);
    }

    void OpenVisualizerContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section(Strings.MenuVisualizerModeSection)];
        foreach (var vm in VisualizerModes)
        {
            string id = vm.Id;
            items.Add(ContextMenuItem.CmdAsync(vm.Label(), () => SelectVisualizerModeAsync(id), isChecked: SelectedVisualizerMode == id));
        }

        if (string.Equals(SelectedVisualizerMode, "phase-attractor", StringComparison.OrdinalIgnoreCase))
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section(Strings.VizPhaseAttractor));
            foreach (var variant in ChipLabPhaseVariants)
            {
                string variantId = variant.Id;
                items.Add(ContextMenuItem.Cmd(variant.Label(), () => SelectPlayerPhaseVariant(variantId), isChecked: PlayerPhaseVariant == variantId));
            }
        }

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd($"{Strings.Sensitivity}: {VisualizerSensitivity:F2}x → {Strings.MenuResetSensitivity165}", ResetVisualizerSensitivity, disabled: MathF.Abs(VisualizerSensitivity - 1.65f) < 0.02f));
        items.Add(ContextMenuItem.Section(Strings.PlaybackSpeedLabel));
        foreach (float sp in new[] { 0.75f, 1.0f, 1.25f, 1.5f, 2.0f })
        {
            float rate = sp;
            items.Add(ContextMenuItem.Cmd(rate == 1.0f ? Strings.SpeedNormalLabel : $"{rate:0.##}x", () => SetPlaybackSpeed(rate), isChecked: MathF.Abs(AudioEngine.PlaybackSpeed - rate) < 0.02f));
        }

        if (AudioEngine.History.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section(Strings.MenuRecentTracksSection));
            foreach (var hist in AudioEngine.History.Take(6))
            {
                var t = hist;
                items.Add(ContextMenuItem.CmdAsync(t.DisplayTitle, () => AudioEngine.PlayTrackAsync(t), t.FormatBadge));
            }
        }

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section(Strings.MenuVisualizerAudioSection));
        items.Add(ContextMenuItem.CmdAsync(Strings.MenuPeakHold, ToggleVisualizerPeakHoldAsync, isChecked: AppSettings.VisualizerPeakHold.Value));
        items.Add(ContextMenuItem.Cmd(Strings.MenuSeekWaveform, ToggleSeekWaveform, isChecked: AppSettings.ShowSeekWaveform.Value));
        items.Add(ContextMenuItem.Cmd(Strings.MenuFps60Smooth, () => SetVisualizerFps(60), isChecked: AppSettings.VisualizerFps.Value > 30));
        items.Add(ContextMenuItem.Cmd(Strings.MenuFps30LowCpu, () => SetVisualizerFps(30), isChecked: AppSettings.VisualizerFps.Value <= 30));
        items.Add(ContextMenuItem.Cmd(Strings.PaletteSkipSilenceTitle, ToggleSkipSilence, isChecked: AppSettings.SkipSilenceEnabled.Value));

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd(Strings.PaletteTrackerWinTitle, () => ToggleWindow(LayoutService.PanelTracker), isChecked: IsWindowOpen(LayoutService.PanelTracker)));
        items.Add(ContextMenuItem.Cmd(Strings.PaletteEqWinTitle, () => ToggleWindow(LayoutService.PanelEq), isChecked: IsWindowOpen(LayoutService.PanelEq)));
        items.Add(ContextMenuItem.Cmd(Strings.PanelCultureTitle, () => ToggleWindow(LayoutService.PanelCulture), isChecked: IsWindowOpen(LayoutService.PanelCulture)));
        items.Add(ContextMenuItem.Cmd(Strings.PanelChipLabTitle, () => ToggleWindow(LayoutService.PanelChipLab), isChecked: IsWindowOpen(LayoutService.PanelChipLab)));
        OpenContextMenu(e, Strings.MenuPlayerVisualizerHeader, items);
    }

    void OpenButtonContextMenu(MouseEventArgs e, string zoneId, ToolbarButtonItem btn, ButtonActionSpec spec)
    {
        string btnLabel = LocManager.Current == "tr" ? spec.LabelTr : spec.LabelEn;
        List<ContextMenuItem> items = [];

        if (btn.ActionId == "stop")
        {
            items.Add(ContextMenuItem.Cmd(Strings.MenuStopAfterCurrent, () => { AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack; ShowToast(AudioEngine.StopAfterCurrentTrack ? Strings.ToastStopAfterEnabled : Strings.ToastStopAfterCanceled); }, isChecked: AudioEngine.StopAfterCurrentTrack));
            items.Add(ContextMenuItem.Cmd(Strings.MenuSleepTimer15Min, () => SetSleepTimer(15)));
            items.Add(ContextMenuItem.Cmd(Strings.MenuSleepTimer30Min, () => SetSleepTimer(30)));
            items.Add(ContextMenuItem.Cmd(Strings.MenuSleepTimerCancel, () => SetSleepTimer(null), disabled: AudioEngine.SleepTimerRemaining is null));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "ab-loop")
        {
            items.Add(ContextMenuItem.Cmd(Strings.PaletteQuickAb5Title, () => { AudioEngine.SetQuickAbLoop(5); ShowToast(string.Format(Strings.ToastQuickAbSetFormat, 5)); }, disabled: !AudioEngine.CanSeek));
            items.Add(ContextMenuItem.Cmd(Strings.PaletteQuickAb10Title, () => { AudioEngine.SetQuickAbLoop(10); ShowToast(string.Format(Strings.ToastQuickAbSetFormat, 10)); }, disabled: !AudioEngine.CanSeek));
            items.Add(ContextMenuItem.Cmd(Strings.MenuClearAbLoop, () => { AudioEngine.ClearAbLoop(); ShowToast(Strings.ToastAbLoopCleared); }, "\\", danger: true, disabled: AudioEngine.LoopA is null && AudioEngine.LoopB is null));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "play")
        {
            items.Add(ContextMenuItem.Cmd(Strings.MenuRewindZero, () => { AudioEngine.Seek(TimeSpan.Zero); ShowToast(Strings.ToastRewoundZero); }, "0", disabled: !AudioEngine.CanSeek));
            items.Add(ContextMenuItem.Cmd(Strings.MenuResetSpeed10, () => SetPlaybackSpeed(1.0f), disabled: MathF.Abs(AudioEngine.PlaybackSpeed - 1.0f) < 0.01f));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "repeat")
        {
            items.Add(ContextMenuItem.Cmd(Strings.MenuRepeatOffItem, () => { AudioEngine.Repeat = RepeatMode.Off; ShowToast(Strings.RepeatOff); }, isChecked: AudioEngine.Repeat == RepeatMode.Off));
            items.Add(ContextMenuItem.Cmd(Strings.MenuRepeatAllItem, () => { AudioEngine.Repeat = RepeatMode.All; ShowToast(Strings.RepeatAll); }, isChecked: AudioEngine.Repeat == RepeatMode.All));
            items.Add(ContextMenuItem.Cmd(Strings.MenuRepeatOneItem, () => { AudioEngine.Repeat = RepeatMode.One; ShowToast(Strings.RepeatOne); }, isChecked: AudioEngine.Repeat == RepeatMode.One));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "shuffle")
        {
            items.Add(ContextMenuItem.Cmd(AudioEngine.Shuffle ? Strings.MenuDisableShuffle : Strings.MenuEnableShuffle, () => { AudioEngine.ToggleShuffle(); ShowToast(AudioEngine.Shuffle ? Strings.ToastShuffleOn : Strings.ToastShuffleOff); }, isChecked: AudioEngine.Shuffle));
            items.Add(ContextMenuItem.CmdAsync(Strings.MenuPlayRandomInActive, PlayRandomInActivePlaylistAsync, "Shift+R"));
            items.Add(ContextMenuItem.CmdAsync(Strings.MenuDiscoverRandom, PlayRandomDiscoveryAsync, "R"));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "next")
        {
            var upcoming = AudioEngine.PeekUpcomingTracks(6);
            if (upcoming.Count > 0)
            {
                items.Add(ContextMenuItem.Section(Strings.MenuJumpUpcomingSection));
                for (int ui = 0; ui < upcoming.Count; ui++)
                {
                    var u = upcoming[ui];
                    string prefix = u.UpNextIndex >= 0 ? $"Q{u.UpNextIndex + 1}." : $"{ui + 1}.";
                    items.Add(ContextMenuItem.CmdAsync($"{prefix} {u.Track.DisplayTitle}", () =>
                        u.UpNextIndex >= 0 ? AudioEngine.PlayFromUpNextAtAsync(u.UpNextIndex) : AudioEngine.JumpToQueueIndexAsync(u.QueueIndex), u.Track.FormatBadge));
                }
                items.Add(ContextMenuItem.Sep());
            }
        }
        else if (btn.ActionId == "prev")
        {
            var hist = AudioEngine.HistoryEntries.Take(6).ToList();
            if (hist.Count > 0)
            {
                items.Add(ContextMenuItem.Section(Strings.MenuReturnRecentSection));
                foreach (var he in hist)
                {
                    var tr = he.Track;
                    items.Add(ContextMenuItem.CmdAsync($"{he.PlayedAt:HH:mm} · {tr.DisplayTitle}", () => AudioEngine.PlayTrackAsync(tr), tr.FormatBadge));
                }
                items.Add(ContextMenuItem.Sep());
            }
        }

        items.AddRange([
            ContextMenuItem.Cmd(Strings.MenuCloneThisButton, () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, zoneId, LayoutService.GetZoneButtons(zoneId).FindIndex(x => x.InstanceId == btn.InstanceId) + 1, copy: true); ShowToast(Strings.ToastButtonCloned); }),
            ContextMenuItem.Cmd(Strings.MenuMoveLeft, () => LayoutService.StepButton(zoneId, btn.InstanceId, -1)),
            ContextMenuItem.Cmd(Strings.MenuMoveRight, () => LayoutService.StepButton(zoneId, btn.InstanceId, +1)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(Strings.MenuCloneToZoneSection),
            ContextMenuItem.Cmd(Strings.MenuZonePlayerTransport, () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, LayoutService.ZoneTransport, 999, copy: true); ShowToast(Strings.ToastClonedToPlayer); }),
            ContextMenuItem.Cmd(Strings.MenuZonePlaylistsBar, () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, LayoutService.ZonePlaylistBar, 999, copy: true); ShowToast(Strings.ToastClonedToPlaylists); }),
            ContextMenuItem.Cmd(Strings.MenuZoneTracksBar, () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, LayoutService.ZoneTracksBar, 999, copy: true); ShowToast(Strings.ToastClonedToTracks); }),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuRemoveFromZone, () => { LayoutService.RemoveButton(zoneId, btn.InstanceId); ShowToast(Strings.ToastButtonRemoved); }, danger: true),
            ContextMenuItem.Cmd(Strings.MenuResetToolbarDefault, ResetToolbarZones)
        ]);
        OpenContextMenu(e, btnLabel, items);
    }

    void OpenShadeTransportMenu(MouseEventArgs e, string which)
    {
        List<ContextMenuItem> items = [];
        string hdr = which switch { "prev" => Strings.MenuRecentTracksSection, "next" => Strings.MenuUpcomingHeader, _ => Strings.MenuPlaybackSleepHeader };
        if (which == "prev")
        {
            var hist = AudioEngine.HistoryEntries.Take(6).ToList();
            if (hist.Count > 0)
            {
                items.Add(ContextMenuItem.Section(Strings.MenuReturnRecentSection));
                foreach (var he in hist)
                {
                    var tr = he.Track;
                    items.Add(ContextMenuItem.CmdAsync($"{he.PlayedAt:HH:mm} · {tr.DisplayTitle}", () => AudioEngine.PlayTrackAsync(tr), tr.FormatBadge));
                }
                items.Add(ContextMenuItem.Sep());
            }
            items.Add(ContextMenuItem.Cmd(Strings.MenuOpenSessionHistory, OpenHistoryWindow, "Ctrl+H"));
        }
        else if (which == "next")
        {
            var upcoming = AudioEngine.PeekUpcomingTracks(6);
            if (upcoming.Count > 0)
            {
                items.Add(ContextMenuItem.Section(Strings.MenuJumpUpcomingSection));
                for (int ui = 0; ui < upcoming.Count; ui++)
                {
                    var u = upcoming[ui];
                    string prefix = u.UpNextIndex >= 0 ? $"Q{u.UpNextIndex + 1}." : $"{ui + 1}.";
                    items.Add(ContextMenuItem.CmdAsync($"{prefix} {u.Track.DisplayTitle}", () =>
                        u.UpNextIndex >= 0 ? AudioEngine.PlayFromUpNextAtAsync(u.UpNextIndex) : AudioEngine.JumpToQueueIndexAsync(u.QueueIndex), u.Track.FormatBadge));
                }
                items.Add(ContextMenuItem.Sep());
            }
            items.Add(ContextMenuItem.Cmd(Strings.MenuManageUpNextQueue, OpenQueueWindow, "Shift+Q"));
        }
        else
        {
            items.Add(ContextMenuItem.Cmd(Strings.Stop, StopPlayback));
            items.Add(ContextMenuItem.Cmd(Strings.MenuStopAfterCurrent, () => { AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack; ShowToast(AudioEngine.StopAfterCurrentTrack ? Strings.ToastStopAfterEnabled : Strings.ToastStopAfterCanceled); }, isChecked: AudioEngine.StopAfterCurrentTrack));
            items.Add(ContextMenuItem.Cmd(Strings.MenuRewindZero, () => { AudioEngine.Seek(TimeSpan.Zero); ShowToast(Strings.ToastRewoundZero); }, "0", disabled: !AudioEngine.CanSeek));
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Cmd(Strings.MenuSleepTimer15Min, () => SetSleepTimer(15)));
            items.Add(ContextMenuItem.Cmd(Strings.MenuSleepTimer30Min, () => SetSleepTimer(30)));
            items.Add(ContextMenuItem.Cmd(Strings.MenuSleepTimerCancel, () => SetSleepTimer(null), disabled: AudioEngine.SleepTimerRemaining is null));
        }
        OpenContextMenu(e, hdr, items);
    }

    void OpenZoneContextMenu(MouseEventArgs e, string zoneId)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section(Strings.MenuAddButtonHereSection)];
        foreach (var spec in LayoutService.Actions.Values)
        {
            string actId = spec.ActionId;
            string lbl = LocManager.Current == "tr" ? spec.LabelTr : spec.LabelEn;
            items.Add(ContextMenuItem.Cmd($"+ {lbl}", () => { LayoutService.AddButton(zoneId, actId); ShowToast(string.Format(Strings.ToastButtonAddedFormat, lbl)); }));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd(Strings.PaletteCustomizeTitle, ToggleCustomizeMode, isChecked: LayoutService.CustomizeMode));
        items.Add(ContextMenuItem.Cmd(Strings.MenuResetToolbarDefault, ResetToolbarZones));
        OpenContextMenu(e, Strings.MenuToolbarHeader, items);
    }

    void OpenPlaylistsEmptyContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd(Strings.MenuCreateNewPlaylist, ToggleNewPlaylistBox),
            ContextMenuItem.CmdAsync(Strings.MenuOpenImportPlaylist, ImportExternalPlaylistAsync),
            ContextMenuItem.CmdAsync(Strings.PaletteImportFolderTitle, ImportPlaylistsFromFolderAsync),
            ContextMenuItem.Cmd(Strings.LibraryOverviewTitle + "...", OpenLibraryOverviewModal),
            ContextMenuItem.Cmd(Strings.PaletteMergeAllTitle, MergeAllPlaylistsFromMenu, disabled: PlaylistService.Playlists.Count < 2),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(Strings.MenuQuickSmartPlaylistSection),
            ContextMenuItem.Cmd(Strings.MenuSmartTopRatedItem, () => CreateSmartPlaylistFromMenu("top-rated")),
            ContextMenuItem.Cmd(Strings.SmartKeygenName, () => CreateSmartPlaylistFromMenu("keygen")),
            ContextMenuItem.Cmd(Strings.PaletteRetroTitle, () => CreateSmartPlaylistFromMenu("retro")),
            ContextMenuItem.Cmd(Strings.SmartUnplayedName, () => CreateSmartPlaylistFromMenu("unplayed")),
            ContextMenuItem.Cmd(Strings.SmartShortName, () => CreateSmartPlaylistFromMenu("short")),
            ContextMenuItem.Cmd(Strings.SmartLosslessName, () => CreateSmartPlaylistFromMenu("lossless")),
            ContextMenuItem.Cmd(Strings.SmartRecentFilesName, () => CreateSmartPlaylistFromMenu("recent-files")),
            ContextMenuItem.Cmd(Strings.SmartNoArtistName, () => CreateSmartPlaylistFromMenu("no-artist")),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(Strings.MenuSortPlaylistsSection),
            ContextMenuItem.Cmd(Strings.MenuSortPlHotkeyTop, () => { PlaylistService.SortPlaylists("hotkey"); ShowToast(Strings.ToastPlaylistsSortedHotkey); }),
            ContextMenuItem.Cmd(Strings.MenuSortPlNameAz, () => { PlaylistService.SortPlaylists("name-asc"); ShowToast(Strings.ToastPlaylistsSortedAz); }),
            ContextMenuItem.Cmd(Strings.MenuSortPlTrackCount, () => { PlaylistService.SortPlaylists("count-desc"); ShowToast(Strings.ToastPlaylistsSortedCount); }),
            ContextMenuItem.Cmd(Strings.MenuSortPlDuration, () => { PlaylistService.SortPlaylists("duration-desc"); ShowToast(Strings.ToastPlaylistsSortedDuration); }),
            ContextMenuItem.Cmd(Strings.MenuSortPlPlaysTop, () => { PlaylistService.SortPlaylists("plays-desc"); ShowToast(Strings.ToastPlaylistsSortedPlays); }),
            ContextMenuItem.Cmd(Strings.MenuSortPlRatedTop, () => { PlaylistService.SortPlaylists("rated-desc"); ShowToast(Strings.ToastPlaylistsSortedRated); }),
            ContextMenuItem.Cmd(Strings.MenuSortPlMissingTop, () => { PlaylistService.SortPlaylists("missing-desc"); ShowToast(Strings.ToastPlaylistsSortedMissing); }),
            ContextMenuItem.Sep(),
            ContextMenuItem.CmdAsync(Strings.PaletteRepairAllTitle, RepairAllPlaylistsAsync),
            ContextMenuItem.Cmd(Strings.PaletteDedupAllTitle, DeduplicateAllPlaylists),
            ContextMenuItem.Cmd(Strings.PaletteRemoveMissingAllTitle, RemoveMissingAllPlaylists),
            ContextMenuItem.CmdAsync(Strings.MenuReportAllMissingTxt, ExportAllMissingReportAsync),
            ContextMenuItem.Cmd(Strings.MenuCopyAllOverviewMd, CopyAllPlaylistsOverviewMarkdown, disabled: PlaylistService.Playlists.Count == 0),
            ContextMenuItem.CmdAsync(Strings.PaletteExportAllM3u8Title, ExportAllPlaylistsM3u8Async),
            ContextMenuItem.Cmd(Strings.BackupWorkspaceLabel, CreateWorkspaceBackupZip)
        ];
        OpenContextMenu(e, Strings.MenuPlaylistsItem, items);
    }

    void JumpToAdjacentBookmark(int direction)
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is not { Bookmarks.Count: > 0 } || !AudioEngine.CanSeek)
        {
            ShowToast(Strings.ToastNoBookmarksOnTrack);
            return;
        }
        double pos = AudioEngine.Position.TotalSeconds;
        var sorted = cur.Bookmarks.OrderBy(b => b.Seconds).ToList();
        TrackCueBookmark target;
        if (direction > 0)
            target = sorted.FirstOrDefault(b => b.Seconds > pos + 0.35) ?? sorted[0];
        else
            target = sorted.LastOrDefault(b => b.Seconds < pos - 1.25) ?? sorted[^1];
        AudioEngine.Seek(TimeSpan.FromSeconds(target.Seconds));
        ShowToast(string.Format(Strings.ToastBookmarkFormat, target.Label));
    }

    void OpenTracksEmptyContextMenu(MouseEventArgs e)
    {
        var pl = ActivePlaylist;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.CmdAsync(Strings.MenuAddFilesEllipsis, AddAudioFilesAsync),
            ContextMenuItem.CmdAsync(Strings.MenuAddFolderEllipsis, AddFolderFilesAsync),
            ContextMenuItem.CmdAsync(Strings.MenuPasteFilesPaths, PastePathsFromClipboardAsync, "Ctrl+V"),
            ContextMenuItem.CmdAsync(Strings.MenuOpenPlaylistEllipsis, ImportExternalPlaylistAsync),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(Strings.MenuFilterByCategorySection),
            ContextMenuItem.Cmd(Strings.CategoryAll, ClearTrackFilters, isChecked: !HasActiveTrackFilter),
            ContextMenuItem.Cmd(Strings.CategoryKeygen, () => SetCategoryFilter(AudioFormatCategory.Keygen), isChecked: ActiveCategoryFilter == AudioFormatCategory.Keygen),
            ContextMenuItem.Cmd(Strings.MenuCatConsoleChip, () => SetCategoryFilter(AudioFormatCategory.Console), isChecked: ActiveCategoryFilter == AudioFormatCategory.Console),
            ContextMenuItem.Cmd(Strings.CategoryExotic, () => SetCategoryFilter(AudioFormatCategory.Exotic), isChecked: ActiveCategoryFilter == AudioFormatCategory.Exotic),
            ContextMenuItem.Cmd(Strings.MenuCatTelecom, () => SetCategoryFilter(AudioFormatCategory.Telecom), isChecked: ActiveCategoryFilter == AudioFormatCategory.Telecom),
            ContextMenuItem.Cmd(Strings.MenuCatLossless, () => SetCategoryFilter(AudioFormatCategory.Lossless), isChecked: ActiveCategoryFilter == AudioFormatCategory.Lossless),
            ContextMenuItem.Cmd(Strings.MenuOnlyMissingTracks, () => SetMissingOnlyFilter(true), isChecked: OnlyMissingFilter),
            ContextMenuItem.Cmd(Strings.MenuOnlyHighRated, () => SetHighRatedOnlyFilter(true), isChecked: OnlyHighRatedFilter),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(Strings.MenuSortListSection),
            ContextMenuItem.CmdAsync(Strings.MenuSortTitleAz, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "title-asc") : Task.CompletedTask, disabled: pl is null),
            ContextMenuItem.CmdAsync(Strings.MenuSortTitleZa, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "title-desc") : Task.CompletedTask, disabled: pl is null),
            ContextMenuItem.CmdAsync(Strings.MenuSortByArtist, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "artist") : Task.CompletedTask, disabled: pl is null),
            ContextMenuItem.CmdAsync(Strings.MenuSortByFormat, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "format") : Task.CompletedTask, disabled: pl is null),
            ContextMenuItem.CmdAsync(Strings.MenuSortByFolder, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "folder") : Task.CompletedTask, disabled: pl is null),
            ContextMenuItem.CmdAsync(Strings.MenuSortByRatingDesc, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "rating") : Task.CompletedTask, disabled: pl is null),
            ContextMenuItem.CmdAsync(Strings.SmartMostPlayedName, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "plays") : Task.CompletedTask, disabled: pl is null),
            ContextMenuItem.CmdAsync(Strings.MenuSortByDurationDesc, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "duration") : Task.CompletedTask, disabled: pl is null),
            ContextMenuItem.CmdAsync(Strings.MenuPermanentShuffle, async () => { if (pl is not null) { await PlaylistService.SortTracksAsync(pl, "shuffle"); SafeUiInvoke(() => ShowToast(Strings.ToastListShuffledUndo)); } }, disabled: pl is null),
            ContextMenuItem.CmdAsync(Strings.MenuReverseOrder, async () => { if (pl is not null) { await PlaylistService.SortTracksAsync(pl, "reverse"); SafeUiInvoke(() => ShowToast(Strings.ToastListOrderReversedUndo)); } }, disabled: pl is null),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuSelectAll, () => { PlaylistService.SelectAllTracks(FilteredTracks); ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, FilteredTracks.Count)); }, "Ctrl+A", disabled: FilteredTracks.Count == 0),
            ContextMenuItem.Cmd(Strings.MenuInvertSelection, () => { int n = PlaylistService.InvertTrackSelection(FilteredTracks); ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, n)); }, disabled: FilteredTracks.Count == 0),
            ContextMenuItem.Cmd(string.Format(Strings.MenuEnqueueVisibleFormat, FilteredTracks.Count), () => { AudioEngine.EnqueueUpNextRange(FilteredTracks); ShowToast(string.Format(Strings.ToastEnqueuedCountSimpleFormat, FilteredTracks.Count)); }, disabled: FilteredTracks.Count == 0),
            ContextMenuItem.Cmd(string.Format(Strings.MenuNewPlaylistFromFilteredFormat, FilteredTracks.Count), CreatePlaylistFromFilteredTracks, disabled: FilteredTracks.Count == 0 || (!HasActiveTrackFilter && string.IsNullOrWhiteSpace(SearchQuery))),
            ContextMenuItem.Cmd(PlaylistService.CanUndo ? string.Format(Strings.MenuUndoWithLabelFormat, PlaylistService.LastUndoLabel) : Strings.MenuUndoSimple, UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo),
            ContextMenuItem.CmdAsync(Strings.MenuScanAllDurationsArtists, EnrichActivePlaylistMetadataAsync, disabled: pl is null),
            ContextMenuItem.Cmd(Strings.PaletteParseArtistTitle, () => { if (pl is not null) { int c = PlaylistService.ParseArtistsFromFilenames(pl); ShowToast(c > 0 ? string.Format(Strings.ToastParsedArtistCountFormat, c) : Strings.ToastParsedArtistNone); } }, disabled: pl is null),
            ContextMenuItem.CmdAsync(Strings.MenuMeasureAllLoudness, () => AnalyzePlaylistLoudnessFromMenuAsync(pl), disabled: pl is null || IsAnalyzingLoudness),
            ContextMenuItem.Cmd(Strings.MenuResetTrackGains, () => { if (pl is not null) { int c = PlaylistService.ResetPlaylistTrackGains(pl); ShowToast(c > 0 ? string.Format(Strings.ToastTrackGainsResetCountFormat, c) : Strings.ToastNoCustomTrackGains); } }, disabled: pl is null),
            ContextMenuItem.Cmd(Strings.RemoveDuplicates, DeduplicateActivePlaylist, disabled: pl is null),
            ContextMenuItem.CmdAsync(Strings.MenuRemoveMissingTracks, async () => { if (pl is not null) { int r = await PlaylistService.RemoveMissingTracksAsync(pl); SafeUiInvoke(() => ShowToast(r > 0 ? string.Format(Strings.ToastMissingRemovedCountFormat, r) : Strings.ToastNoMissingTracks)); } }, disabled: pl is null)
        ];
        var hashTags = ExtractTopHashTags(pl);
        if (hashTags.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section(Strings.MenuFilterByHashtagsSection));
            foreach (var (tag, cnt) in hashTags)
            {
                string capturedTag = tag;
                items.Add(ContextMenuItem.Cmd($"{capturedTag} ({cnt})", () => ToggleNoteTagFilter(capturedTag), isChecked: string.Equals(SearchQuery.Trim(), capturedTag, StringComparison.OrdinalIgnoreCase)));
            }
        }
        OpenContextMenu(e, pl?.Name ?? Strings.MenuTracksItem, items);
    }

    void OpenTrackContextMenu(MouseEventArgs e, TrackItem track, int index)
    {
        if (!PlaylistService.IsTrackSelected(track))
            PlaylistService.SetSelectedTrack(track);

        var selected = PlaylistService.SelectedTracks.Count > 1 ? PlaylistService.SelectedTracks.ToList() : null;
        string header = selected is not null ? string.Format(Strings.HeaderSelectedTracksCountFormat, selected.Count) : track.DisplayTitle;

        List<ContextMenuItem> items =
        [
            selected is not null
                ? ContextMenuItem.CmdAsync(string.Format(Strings.MenuPlaySelectedCountFormat, selected.Count), () => PlaySelectedTracksNowAsync(selected), "Enter")
                : ContextMenuItem.CmdAsync(Strings.Play, () => PlayTrackFromActivePlaylistAsync(track), "Enter"),
            selected is not null
                ? ContextMenuItem.Cmd(string.Format(Strings.MenuPlayNextSelectedCountFormat, selected.Count), () => { AudioEngine.PlayNextRangeInQueue(selected); ShowToast(string.Format(Strings.ToastEnqueuedFrontCountFormat, selected.Count)); })
                : ContextMenuItem.Cmd(Strings.MenuPlayNextSingle, () => { AudioEngine.PlayNextInQueue(track); ShowToast(string.Format(Strings.ToastPlayNextFormat, track.DisplayTitle)); }),
            selected is not null
                ? ContextMenuItem.Cmd(string.Format(Strings.MenuEnqueueSelectedCountFormat, selected.Count), () => { AudioEngine.EnqueueUpNextRange(selected); ShowToast(string.Format(Strings.ToastEnqueuedCountSimpleFormat, selected.Count)); })
                : ContextMenuItem.Cmd(Strings.MenuEnqueueAtEnd, () => { AudioEngine.EnqueueUpNext(track); ShowToast(string.Format(Strings.ToastEnqueuedFormat, track.DisplayTitle)); }),
            ContextMenuItem.Cmd(Strings.MenuTrackInfoGuid, () => OpenTrackInspector(track)),
            ContextMenuItem.Cmd(Strings.MenuEditTitleArtistEllipsis, () => StartEditTrackMetadata(track), disabled: selected is not null),
            selected is not null
                ? ContextMenuItem.Cmd(string.Format(Strings.MenuBatchNoteSelectedFormat, selected.Count), () => StartBatchEditTrackNotes(selected))
                : ContextMenuItem.Cmd(Strings.MenuEditNoteTagEllipsis, () => StartEditTrackNote(track)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(selected is not null ? string.Format(Strings.MenuAddSelectedToPlaylistSectionFormat, selected.Count) : Strings.MenuPlaylistMembershipSection)
        ];

        var memberLists = PlaylistService.GetPlaylistsContaining(track);
        HashSet<string> memberIds = memberLists.Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        int quickLimit = Math.Clamp(AppSettings.QuickPlaylistChipCount.Value, 1, 30);
        var quickTargetLists = PlaylistService.GetQuickAccessPlaylists(selected is null ? track : null, quickLimit, out int hiddenPlCount);
        foreach (var pl in quickTargetLists)
        {
            var targetPl = pl;
            string? hk = pl.HotkeySlot.HasValue ? $"[{pl.HotkeySlot.Value}]" : null;
            if (selected is not null)
            {
                items.Add(ContextMenuItem.Cmd($"+ {pl.Name}", () =>
                {
                    PlaylistService.RecordPlaylistUsage(targetPl.Id);
                    int n = PlaylistService.AddTracks(targetPl, selected);
                    ShowToast(n > 0 ? string.Format(Strings.ToastTracksAddedToPlCountFormat, n, targetPl.Name) : string.Format(Strings.ToastSelectedAlreadyInPlFormat, targetPl.Name));
                }, hk));
            }
            else
            {
                bool inPl = memberIds.Contains(pl.Id);
                items.Add(ContextMenuItem.Cmd(pl.Name, () =>
                {
                    PlaylistService.RecordPlaylistUsage(targetPl.Id);
                    ToggleSpecificTrackInPlaylist(track, targetPl);
                }, hk, isChecked: inPl));
            }
        }
        if (hiddenPlCount > 0)
        {
            items.Add(ContextMenuItem.Section(string.Format(Strings.ContextOtherPlaylistsFormat, hiddenPlCount)));
            foreach (var pl in PlaylistService.GetRemainingPlaylists(quickTargetLists, null, 40, out _))
            {
                var targetPl = pl;
                if (selected is not null)
                {
                    items.Add(ContextMenuItem.Cmd($"+ {pl.Name}", () =>
                    {
                        PlaylistService.RecordPlaylistUsage(targetPl.Id);
                        int n = PlaylistService.AddTracks(targetPl, selected);
                        ShowToast(n > 0 ? string.Format(Strings.ToastTracksAddedToPlCountFormat, n, targetPl.Name) : string.Format(Strings.ToastSelectedAlreadyInPlFormat, targetPl.Name));
                    }));
                }
                else
                {
                    bool inPl = memberIds.Contains(pl.Id);
                    items.Add(ContextMenuItem.Cmd(pl.Name, () =>
                    {
                        PlaylistService.RecordPlaylistUsage(targetPl.Id);
                        ToggleSpecificTrackInPlaylist(track, targetPl);
                    }, isChecked: inPl));
                }
            }
        }

        if (selected is not null)
        {
            items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuNewPlaylistFromSelectedFormat, selected.Count), CreatePlaylistFromSelectedTracks));
        }

        if (ActivePlaylist is not null && ActivePlaylist.TrackCount > 1)
        {
            var moveList = selected ?? [track];
            items.Add(ContextMenuItem.Cmd(Strings.MenuMoveToTopArrow, () => { if (PlaylistService.MoveTracksToEdge(ActivePlaylist, moveList, toTop: true)) ShowToast(Strings.ToastMovedToTopUndo); }));
            items.Add(ContextMenuItem.Cmd(Strings.MenuMoveToBottomArrow, () => { if (PlaylistService.MoveTracksToEdge(ActivePlaylist, moveList, toTop: false)) ShowToast(Strings.ToastMovedToBottomUndo); }));
        }

        var moveTargets = PlaylistService.Playlists.Where(p => !ReferenceEquals(p, ActivePlaylist)).Take(5).ToList();
        if (ActivePlaylist is not null && moveTargets.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section(selected is not null ? string.Format(Strings.MenuMoveSelectedSectionFormat, selected.Count) : Strings.MenuMoveToAnotherPlaylistSection));
            foreach (var dstPl in moveTargets)
            {
                var dst = dstPl;
                items.Add(ContextMenuItem.Cmd($"↦ {dst.Name}", () => MoveTracksToAnotherPlaylist(selected ?? [track], index, dst)));
            }
        }

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section(selected is not null ? string.Format(Strings.MenuRateSelectedSectionFormat, selected.Count) : Strings.MenuRateSingleSection));
        for (int stars = 5; stars >= 1; stars--)
        {
            int s = stars;
            items.Add(ContextMenuItem.Cmd(new string('★', s) + new string('☆', 5 - s), () => RateTrackOrSelection(track, s), $"Ctrl+{s}", isChecked: selected is null && track.Rating == s));
        }
        items.Add(ContextMenuItem.Cmd(Strings.MenuClearRating, () => RateTrackOrSelection(track, 0), "Ctrl+0", disabled: selected is null && track.Rating == 0));

        items.Add(ContextMenuItem.Sep());
        if (track.IsMissing)
            items.Add(ContextMenuItem.Cmd(Strings.MenuRepairWithGuidEllipsis, () => PromptRepairTrack(track)));

        items.Add(selected is not null
            ? ContextMenuItem.Cmd(string.Format(Strings.MenuCopySelectedNamesFormat, selected.Count), () => CopyTrackNamesToClipboard(selected))
            : ContextMenuItem.Cmd(Strings.MenuCopyTrackName, () => CopyTrackNamesToClipboard([track])));
        items.Add(selected is not null
            ? ContextMenuItem.Cmd(string.Format(Strings.MenuCopySelectedPathsFormat, selected.Count), () => CopyTrackPathsToClipboard(selected))
            : ContextMenuItem.Cmd(Strings.MenuCopyFilePath, () => CopyTrackPathsToClipboard([track])));
        items.Add(ContextMenuItem.Cmd(Strings.MenuStampAndCopyGuid, () =>
        {
            string? g = TrackIdentityService.EnsureTrackGuid(track, writeCommentTag: !string.Equals(AudioEngine.CurrentTrack?.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(g))
            {
                string full = TrackIdentityService.FormatDelimitedGuid(g);
                WindowHostBridge.CopyTextToClipboard?.Invoke(full);
                ShowToast(string.Format(Strings.ToastGuidCopiedFormat, full));
            }
        }));
        items.Add(ContextMenuItem.Cmd(Strings.MenuAddSiblingFolderTracks, () => AddSiblingTracksFromFolder(track)));
        if (!string.IsNullOrWhiteSpace(track.FolderName))
        {
            string fld = track.FolderName;
            items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuFilterByThisFolderFormat, fld), () => { SearchQuery = fld; ShowToast(string.Format(Strings.ToastFolderFilterFormat, fld)); }));
            items.Add(ContextMenuItem.Cmd(Strings.MenuNewPlaylistSameFolder, () => CreatePlaylistFromSameFolder(track)));
        }
        if (!string.IsNullOrWhiteSpace(track.Artist))
        {
            string art = track.Artist;
            items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuFilterByThisArtistFormat, art), () => { SearchQuery = art; ShowToast(string.Format(Strings.ToastArtistFilterFormat, art)); }));
            items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuNewPlaylistArtistFormat, art), () => CreatePlaylistFromSameArtist(art)));
        }
        else if (Path.GetFileNameWithoutExtension(track.FilePath).Contains(" - ", StringComparison.Ordinal))
        {
            items.Add(ContextMenuItem.Cmd(Strings.MenuParseSingleArtist, () =>
            {
                if (PlaylistService.ParseSingleTrackArtistFromFilename(track))
                    ShowToast(string.Format(Strings.ToastParsedSingleArtistFormat, track.Artist, track.DisplayTitle));
            }));
        }
        if (!string.IsNullOrWhiteSpace(track.Extension))
        {
            string ext = track.Extension;
            items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuNewPlaylistExtensionFormat, track.FormatBadge), () => CreatePlaylistFromSameExtension(ext)));
        }
        items.Add(selected is not null
            ? ContextMenuItem.CmdAsync(string.Format(Strings.MenuCopySelectedFilesToFolderFormat, selected.Count), () => CopyTracksToFolderAsync(selected))
            : ContextMenuItem.CmdAsync(Strings.MenuCopyFileToFolderEllipsis, () => CopyTracksToFolderAsync([track]), disabled: track.IsMissing));
        items.Add(selected is not null
            ? ContextMenuItem.CmdAsync(string.Format(Strings.MenuMeasureLoudnessSelectedFormat, selected.Count), () => AnalyzeTracksLoudnessAsync(selected), disabled: IsAnalyzingLoudness)
            : ContextMenuItem.CmdAsync(Strings.MenuMeasureTrackLoudness, () => AnalyzeInspectedTrackLoudnessAsync(track), disabled: IsAnalyzingLoudness || track.IsMissing));
        if ((selected is not null && selected.Any(t => MathF.Abs(t.GainDb) >= 0.1f)) || MathF.Abs(track.GainDb) >= 0.1f)
        {
            var gainTargets = selected ?? [track];
            items.Add(ContextMenuItem.Cmd(selected is not null ? string.Format(Strings.MenuResetSelectedGainsFormat, selected.Count) : Strings.MenuResetSingleGain, () =>
            {
                foreach (var gt in gainTargets) PlaylistService.SetTrackGain(gt, 0f);
                ShowToast(gainTargets.Count == 1 ? Strings.ToastTrackGainZero : string.Format(Strings.ToastTrackGainsResetCountFormat, gainTargets.Count));
            }));
        }
        if ((selected is not null && selected.Any(t => t.PlayCount > 0)) || track.PlayCount > 0)
        {
            var pcTargets = selected ?? [track];
            items.Add(ContextMenuItem.Cmd(selected is not null ? string.Format(Strings.MenuResetSelectedPlayCountsFormat, selected.Count) : string.Format(Strings.MenuResetSinglePlayCountFormat, track.PlayCount), () =>
            {
                foreach (var pt in pcTargets) PlaylistService.ResetTrackPlayCount(pt);
                ShowToast(pcTargets.Count == 1 ? Strings.ToastPlayCountReset : string.Format(Strings.ToastPlayCountsResetCountFormat, pcTargets.Count));
            }));
        }
        items.Add(selected is not null
            ? ContextMenuItem.CmdAsync(string.Format(Strings.MenuExportWavSelectedFormat, selected.Count), () => ExportTracksToWavFolderAsync(selected))
            : ContextMenuItem.CmdAsync(Strings.MenuExportTrackWav, () => ExportTrackToWavAsync(track, null, null)));
        if (memberLists.Count >= 2)
        {
            items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuRemoveFromAllPlaylistsFormat, memberLists.Count), () =>
            {
                int n = PlaylistService.RemoveTrackFromAllPlaylists(track);
                ShowToast(n > 0 ? string.Format(Strings.ToastRemovedFromPlaylistsCountFormat, track.DisplayTitle, n) : Strings.ToastNoPlaylistsToRemoveFrom);
            }, danger: true));
        }
        items.Add(ContextMenuItem.Cmd(Strings.TrackInfoOpenFolder, () => WindowHostBridge.OpenInExplorer?.Invoke(track.FilePath)));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd(Strings.MenuSelectAll, () => { PlaylistService.SelectAllTracks(FilteredTracks); ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, FilteredTracks.Count)); }, "Ctrl+A"));
        items.Add(ContextMenuItem.Cmd(Strings.MenuInvertSelection, () => { int n = PlaylistService.InvertTrackSelection(FilteredTracks); ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, n)); }));
        if (PlaylistService.SelectedTracks.Count > 1)
            items.Add(ContextMenuItem.Cmd(Strings.MenuClearSelection, () => PlaylistService.ClearTrackSelection(), "Esc"));
        items.Add(ContextMenuItem.Cmd(PlaylistService.CanUndo ? string.Format(Strings.MenuUndoWithLabelFormat, PlaylistService.LastUndoLabel) : Strings.MenuUndoSimple, UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd(selected is not null ? string.Format(Strings.MenuRemoveSelectedCountFormat, selected.Count) : Strings.MenuRemoveFromList, () => RemoveSelectedOrSingleTracks(index), "Del", danger: true));

        OpenContextMenu(e, header, items);
    }

    void OpenHotkeySlotContextMenu(MouseEventArgs e, PlaylistDocument pl)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section(Strings.MenuAssignHotkeySection)];
        for (int slot = 1; slot <= 9; slot++)
        {
            int s = slot;
            var owner = PlaylistService.GetByHotkeySlot(s);
            string suffix = owner is null ? Strings.SlotEmptyWord : (ReferenceEquals(owner, pl) ? Strings.SlotCurrentWord : owner.Name);
            items.Add(ContextMenuItem.Cmd(
                $"Slot [{s}] — {suffix}",
                () =>
                {
                    PlaylistService.SetHotkeySlot(pl, s);
                    ShowToast(string.Format(Strings.ToastHotkeyAssignedFormat, pl.Name, s));
                },
                $"[{s}]",
                isChecked: pl.HotkeySlot == s));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd(Strings.MenuRemoveHotkey, () => { PlaylistService.SetHotkeySlot(pl, null); ShowToast(string.Format(Strings.ToastHotkeyRemovedFormat, pl.Name)); }, disabled: !pl.HotkeySlot.HasValue));
        OpenContextMenu(e, string.Format(Strings.MenuHotkeyHeaderFormat, pl.Name), items);
    }

    void OpenPlaylistContextMenu(MouseEventArgs e, PlaylistDocument pl)
    {
        var plTracks = pl.GetTracksSnapshot();
        var others = PlaylistService.Playlists.Where(p => !ReferenceEquals(p, pl)).ToList();
        List<ContextMenuItem> items =
        [
            ContextMenuItem.CmdAsync(Strings.MenuPlayFromStart, () => PlayPlaylistFromStartAsync(pl)),
            ContextMenuItem.CmdAsync(Strings.MenuShufflePlay, () => ShuffleAndPlayPlaylistAsync(pl), disabled: plTracks.Length == 0),
            ContextMenuItem.Cmd(Strings.MenuStatisticsEllipsis, () => OpenPlaylistStatsModal(pl)),
            ContextMenuItem.Cmd(string.Format(Strings.MenuEnqueueAllCountFormat, plTracks.Length), () => { var snap = pl.GetTracksSnapshot(); AudioEngine.EnqueueUpNextRange(snap); ShowToast(string.Format(Strings.ToastPlaylistEnqueuedFormat, pl.Name, snap.Length)); }, disabled: plTracks.Length == 0),
            ContextMenuItem.Cmd(Strings.MenuEnqueueRandom10, () => EnqueueRandomFromPlaylist(pl, 10), disabled: plTracks.Length == 0),
            ContextMenuItem.Cmd(Strings.MenuCreateRandom15Mini, () =>
            {
                var sample = PlaylistService.CreateRandomSamplePlaylist(pl, 15);
                if (sample is not null) { PlaylistService.SetActivePlaylist(sample); ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, sample.Name, sample.TrackCount)); }
            }, disabled: plTracks.Length < 2),
            ContextMenuItem.Cmd(Strings.MenuRenameEllipsis, () => StartRenamePlaylist(pl)),
            ContextMenuItem.Cmd(Strings.MenuClonePlaylist, () => { var dup = PlaylistService.DuplicatePlaylist(pl); PlaylistService.SetActivePlaylist(dup); ShowToast(string.Format(Strings.ToastPlaylistClonedFormat, dup.Name)); }),
            ContextMenuItem.Cmd(Strings.MenuCloneExistingOnly, () => { var clean = PlaylistService.CloneExistingTracksOnly(pl); if (clean is not null) { PlaylistService.SetActivePlaylist(clean); ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, clean.Name, clean.TrackCount)); } else ShowToast(Strings.ToastNoExistingTracksFound); }, disabled: pl.MissingCount == 0),
            ContextMenuItem.Cmd(Strings.MenuCycleHotkey19, () => CycleHotkeySlot(pl), pl.HotkeySlot.HasValue ? $"[{pl.HotkeySlot}]" : Strings.SlotNoneWord),
            ContextMenuItem.Cmd(Strings.MenuRemoveHotkey, () => PlaylistService.SetHotkeySlot(pl, null), disabled: !pl.HotkeySlot.HasValue),
            ContextMenuItem.Cmd(Strings.PaletteAutoAssignHotkeysTitle, () => { int n = PlaylistService.AutoAssignHotkeySlots(); ShowToast(string.Format(Strings.ToastHotkeysAutoAssignedFormat, n)); }),
            ContextMenuItem.Cmd(Strings.MenuMovePlaylistUp, () => PlaylistService.MovePlaylist(pl, -1), disabled: PlaylistService.Playlists.Count < 2),
            ContextMenuItem.Cmd(Strings.MenuMovePlaylistDown, () => PlaylistService.MovePlaylist(pl, +1), disabled: PlaylistService.Playlists.Count < 2),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(Strings.MenuSortAndCurateSection),
            ContextMenuItem.CmdAsync(Strings.MenuSortTitleAz, () => PlaylistService.SortTracksAsync(pl, "title-asc")),
            ContextMenuItem.CmdAsync(Strings.MenuSortByFormat, () => PlaylistService.SortTracksAsync(pl, "format")),
            ContextMenuItem.CmdAsync(Strings.MenuSortByRatingDesc, async () => { await PlaylistService.SortTracksAsync(pl, "rating"); SafeUiInvoke(() => ShowToast(Strings.ToastSortedByRatingUndo)); }),
            ContextMenuItem.CmdAsync(Strings.MenuSortPlPlaysTop, async () => { await PlaylistService.SortTracksAsync(pl, "plays"); SafeUiInvoke(() => ShowToast(Strings.ToastSortedByPlaysUndo)); }),
            ContextMenuItem.CmdAsync(Strings.MenuSortByDurationAsc, async () => { await PlaylistService.SortTracksAsync(pl, "duration-asc"); SafeUiInvoke(() => ShowToast(Strings.ToastSortedShortLongUndo)); }),
            ContextMenuItem.CmdAsync(Strings.MenuSortByDurationDesc, async () => { await PlaylistService.SortTracksAsync(pl, "duration"); SafeUiInvoke(() => ShowToast(Strings.ToastSortedLongShortUndo)); }),
            ContextMenuItem.CmdAsync(Strings.MenuSortByDateDesc, async () => { await PlaylistService.SortTracksAsync(pl, "date-desc"); SafeUiInvoke(() => ShowToast(Strings.ToastSortedByDateUndo)); }),
            ContextMenuItem.CmdAsync(Strings.MenuSortBySizeDesc, async () => { await PlaylistService.SortTracksAsync(pl, "size-desc"); SafeUiInvoke(() => ShowToast(Strings.ToastSortedBySizeUndo)); }),
            ContextMenuItem.CmdAsync(Strings.MenuPermanentShuffle, async () => { await PlaylistService.SortTracksAsync(pl, "shuffle"); SafeUiInvoke(() => ShowToast(Strings.ToastListShuffledUndo)); }),
            ContextMenuItem.CmdAsync(Strings.MenuReverseOrder, async () => { await PlaylistService.SortTracksAsync(pl, "reverse"); SafeUiInvoke(() => ShowToast(Strings.ToastListOrderReversedUndo)); }),
            ContextMenuItem.CmdAsync(Strings.RemoveDuplicates, async () => { int n = await PlaylistService.RemoveDuplicatesAsync(pl); SafeUiInvoke(() => ShowToast(n > 0 ? string.Format(Strings.ToastDuplicatesRemovedCountFormat, n) : Strings.ToastNoDuplicates)); }),
            ContextMenuItem.Cmd(Strings.PaletteParseArtistTitle, () => { int c = PlaylistService.ParseArtistsFromFilenames(pl); ShowToast(c > 0 ? string.Format(Strings.ToastParsedArtistCountFormat, c) : Strings.ToastParsedArtistNone); }),
            ContextMenuItem.Cmd(Strings.MenuBatchNoteAllTracks, () => StartBatchEditTrackNotes([.. pl.GetTracksSnapshot()]), disabled: plTracks.Length == 0),
            ContextMenuItem.CmdAsync(Strings.MenuRefreshTagsDurations, () => RefreshPlaylistMetadataAsync(pl), disabled: plTracks.Length == 0),
            ContextMenuItem.CmdAsync(Strings.PaletteScanFoldersTitle, () => ScanNewFilesInPlaylistFoldersAsync(pl), disabled: plTracks.Length == 0),
            ContextMenuItem.Cmd(Strings.MenuFindProbableDuplicates, () => { var d = PlaylistService.CreateProbableDuplicatesPlaylist(pl); if (d is not null) { PlaylistService.SetActivePlaylist(d); ShowToast(string.Format(Strings.ToastProbableDuplicatesListedFormat, d.TrackCount)); } else ShowToast(Strings.ToastNoProbableDuplicates); }),
            ContextMenuItem.CmdAsync(Strings.MenuRemoveMissingTracks, async () => { int r = await PlaylistService.RemoveMissingTracksAsync(pl); SafeUiInvoke(() => ShowToast(r > 0 ? string.Format(Strings.ToastMissingRemovedCountFormat, r) : Strings.ToastNoMissingTracks)); }),
            ContextMenuItem.Cmd(Strings.MenuResetPlayCountsAll, () => { int c = PlaylistService.ResetPlaylistPlayCounts(pl); ShowToast(c > 0 ? string.Format(Strings.ToastPlayCountsResetCountFormat, c) : Strings.ToastNoPlayCountsToReset); }, disabled: !plTracks.Any(static t => t.PlayCount > 0)),
            ..(plTracks.Any(static t => t.Rating > 0) ? [ContextMenuItem.Cmd(Strings.MenuResetAllRatings, () => { int c = PlaylistService.ResetPlaylistRatings(pl); ShowToast(string.Format(Strings.ToastRatingsResetCountFormat, c)); })] : Array.Empty<ContextMenuItem>()),
            ..(plTracks.Any(static t => !string.IsNullOrWhiteSpace(t.Note)) ? [ContextMenuItem.Cmd(Strings.MenuClearAllNotes, () => { int c = PlaylistService.ClearPlaylistNotes(pl); ShowToast(string.Format(Strings.ToastNotesClearedCountFormat, c)); })] : Array.Empty<ContextMenuItem>()),
            ContextMenuItem.CmdAsync(Strings.MenuRepairWithGuid, async () => { var rep = await PlaylistService.RepairPlaylistAsync(pl, BuildRepairSearchRoots()); ShowToast(rep.RepairedCount > 0 ? string.Format(Strings.ToastRepairedCountFormat, rep.RepairedCount) : Strings.ToastNoMissingTracks); }),
            ContextMenuItem.CmdAsync(Strings.MenuRepairInCustomFolder, () => RepairPlaylistInCustomFolderAsync(pl)),
            ContextMenuItem.Cmd(PlaylistService.CanUndo ? string.Format(Strings.MenuUndoWithLabelFormat, PlaylistService.LastUndoLabel) : Strings.MenuUndoSimple, UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo)
        ];

        if (others.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section(Strings.MenuMergeIntoPlaylistSection));
            foreach (var target in others.Take(5))
            {
                var dst = target;
                items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuCopyIntoTargetFormat, dst.Name), () =>
                {
                    int added = PlaylistService.CopyAllTracks(pl, dst);
                    ShowToast(added > 0 ? string.Format(Strings.ToastTracksAddedToPlCountFormat, added, dst.Name) : Strings.ToastNoNewTracksToAdd);
                }));
            }
            items.Add(ContextMenuItem.Section(Strings.MenuSubtractOtherSection));
            foreach (var exc in others.Take(5))
            {
                var other = exc;
                items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuSubtractFromOtherFormat, other.Name), () =>
                {
                    int removed = PlaylistService.SubtractPlaylist(pl, other);
                    ShowToast(removed > 0 ? string.Format(Strings.ToastSharedSubtractedFormat, removed) : Strings.ToastNoSharedTracksFound);
                }));
            }
            items.Add(ContextMenuItem.Section(Strings.MenuIntersectSection));
            foreach (var cmp in others.Take(4))
            {
                var other = cmp;
                items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuIntersectWithOtherFormat, other.Name), () =>
                {
                    var inter = PlaylistService.IntersectPlaylists(pl, other);
                    if (inter is not null) { PlaylistService.SetActivePlaylist(inter); ShowToast(string.Format(Strings.ToastSharedPlaylistCountFormat, inter.Name, inter.TrackCount)); }
                    else ShowToast(Strings.ToastNoSharedTracksFound);
                }));
            }
            items.Add(ContextMenuItem.Section(Strings.MenuDifferenceSection));
            foreach (var cmp in others.Take(4))
            {
                var other = cmp;
                items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuNotInOtherFormat, other.Name), () =>
                {
                    var diff = PlaylistService.DifferencePlaylists(pl, other);
                    if (diff is not null) { PlaylistService.SetActivePlaylist(diff); ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, diff.Name, diff.TrackCount)); }
                    else ShowToast(Strings.ToastNoDifferentTracksFound);
                }));
            }
        }

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section(Strings.MenuSmartArchiveSection));
        items.Add(ContextMenuItem.Cmd(Strings.MenuSmartTopRatedItem, () => CreateSmartPlaylistFromMenu("top-rated")));
        items.Add(ContextMenuItem.Cmd(Strings.SmartKeygenName, () => CreateSmartPlaylistFromMenu("keygen")));
        items.Add(ContextMenuItem.Cmd(Strings.PaletteRetroTitle, () => CreateSmartPlaylistFromMenu("retro")));
        items.Add(ContextMenuItem.Cmd(Strings.MenuSmartMostPlayedTop50, () => CreateSmartPlaylistFromMenu("most-played")));
        items.Add(ContextMenuItem.Cmd(Strings.SmartUnplayedName, () => CreateSmartPlaylistFromMenu("unplayed")));
        items.Add(ContextMenuItem.Cmd(Strings.SmartUnratedName, () => CreateSmartPlaylistFromMenu("unrated")));
        items.Add(ContextMenuItem.Cmd(Strings.PaletteBookmarkedTitle, () => CreateSmartPlaylistFromMenu("bookmarked")));
        items.Add(ContextMenuItem.Cmd(Strings.PaletteNotedTitle, () => CreateSmartPlaylistFromMenu("noted")));
        items.Add(ContextMenuItem.Cmd(Strings.PaletteGainedTitle, () => CreateSmartPlaylistFromMenu("gained")));
        items.Add(ContextMenuItem.Cmd(Strings.SmartLongName, () => CreateSmartPlaylistFromMenu("long")));
        items.Add(ContextMenuItem.Cmd(Strings.SmartShortName, () => CreateSmartPlaylistFromMenu("short")));
        items.Add(ContextMenuItem.Cmd(Strings.SmartLosslessName, () => CreateSmartPlaylistFromMenu("lossless")));
        items.Add(ContextMenuItem.Cmd(Strings.SmartRecentFilesName, () => CreateSmartPlaylistFromMenu("recent-files")));
        items.Add(ContextMenuItem.Cmd(Strings.SmartNoArtistName, () => CreateSmartPlaylistFromMenu("no-artist")));
        items.Add(ContextMenuItem.Cmd(Strings.SmartUniqueOnlyName, () => CreateSmartPlaylistFromMenu("unique-only")));
        items.Add(ContextMenuItem.Cmd(Strings.SmartAllMissingName, () => CreateSmartPlaylistFromMenu("all-missing")));
        items.Add(ContextMenuItem.Cmd(Strings.SmartHighGainName, () => CreateSmartPlaylistFromMenu("high-gain")));
        items.Add(ContextMenuItem.Cmd(Strings.SmartConsoleChipName, () => CreateSmartPlaylistFromMenu("console-chip")));
        if (plTracks.Select(static t => t.Category).Distinct().Count() >= 2)
        {
            items.Add(ContextMenuItem.Cmd(Strings.MenuSplitByCategory, () =>
            {
                var parts = PlaylistService.SplitPlaylistByCategory(pl);
                if (parts.Count > 0)
                {
                    PlaylistService.SetActivePlaylist(parts[0]);
                    ShowToast(string.Format(Strings.ToastCategorySublistsCreatedFormat, parts.Count));
                }
            }));
        }
        if (plTracks.Select(static t => t.FolderName).Where(static f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 2)
        {
            items.Add(ContextMenuItem.Cmd(Strings.MenuSplitByFolder, () =>
            {
                var parts = PlaylistService.SplitPlaylistByFolder(pl);
                if (parts.Count > 0)
                {
                    PlaylistService.SetActivePlaylist(parts[0]);
                    ShowToast(string.Format(Strings.ToastFolderSublistsCreatedFormat, parts.Count));
                }
            }));
        }
        if (plTracks.Length > 50)
        {
            items.Add(ContextMenuItem.Cmd(Strings.MenuSplitInto50Chunks, () =>
            {
                var parts = PlaylistService.SplitPlaylistIntoChunks(pl, 50);
                if (parts.Count > 0)
                {
                    PlaylistService.SetActivePlaylist(parts[0]);
                    ShowToast(string.Format(Strings.ToastChunksCreatedFormat, parts.Count));
                }
            }));
        }
        items.Add(ContextMenuItem.Cmd(Strings.PaletteCrossDupTitle, CreateCrossPlaylistDuplicatesFromMenu));
        items.Add(ContextMenuItem.Cmd(Strings.MenuExclusiveTracksInThisList, () =>
        {
            var ex = PlaylistService.CreateExclusiveTracksPlaylist(pl);
            if (ex is not null) { PlaylistService.SetActivePlaylist(ex); ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, ex.Name, ex.TrackCount)); }
            else ShowToast(Strings.ToastNoExclusiveTracksFound);
        }, disabled: PlaylistService.Playlists.Count < 2 || plTracks.Length == 0));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section(Strings.MenuSortPlaylistsSection));
        items.Add(ContextMenuItem.Cmd(Strings.MenuSortPlHotkeyTop, () => { PlaylistService.SortPlaylists("hotkey"); ShowToast(Strings.ToastPlaylistsSortedHotkey); }));
        items.Add(ContextMenuItem.Cmd(Strings.MenuSortPlNameAz, () => { PlaylistService.SortPlaylists("name-asc"); ShowToast(Strings.ToastPlaylistsSortedAz); }));
        items.Add(ContextMenuItem.Cmd(Strings.MenuSortPlTrackCount, () => { PlaylistService.SortPlaylists("count-desc"); ShowToast(Strings.ToastPlaylistsSortedCount); }));
        items.Add(ContextMenuItem.Cmd(Strings.MenuSortPlDuration, () => { PlaylistService.SortPlaylists("duration-desc"); ShowToast(Strings.ToastPlaylistsSortedDuration); }));
        items.Add(ContextMenuItem.Cmd(Strings.MenuSortPlPlaysTop, () => { PlaylistService.SortPlaylists("plays-desc"); ShowToast(Strings.ToastPlaylistsSortedPlays); }));
        items.Add(ContextMenuItem.Cmd(Strings.MenuSortPlRatedTop, () => { PlaylistService.SortPlaylists("rated-desc"); ShowToast(Strings.ToastPlaylistsSortedRated); }));
        items.Add(ContextMenuItem.Cmd(Strings.MenuSortPlMissingTop, () => { PlaylistService.SortPlaylists("missing-desc"); ShowToast(Strings.ToastPlaylistsSortedMissing); }));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.CmdAsync(Strings.FindUncategorizedLabel, FindUncategorizedInFolderAsync));
        items.Add(ContextMenuItem.CmdAsync(Strings.BatchStampGuidLabel, BatchStampAllPlaylistsAsync));
        items.Add(ContextMenuItem.Cmd(Strings.BackupWorkspaceLabel, CreateWorkspaceBackupZip));

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.CmdAsync(Strings.MenuExportMcppl, () => ExportPlaylistMcpplAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync(Strings.MenuExportM3u8Item, () => ExportPlaylistM3u8Async(pl)));
        items.Add(ContextMenuItem.CmdAsync(Strings.MenuExportPls, () => ExportPlaylistPlsAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync(Strings.MenuExportDpl, () => ExportPlaylistDplAsync(pl)));
        items.Add(ContextMenuItem.Cmd(Strings.MenuCopyAsTextList, () => { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistAsText(pl)); ShowToast(string.Format(Strings.ToastPlaylistCopiedTextFormat, pl.Name)); }));
        items.Add(ContextMenuItem.Cmd(Strings.MenuCopyAsM3u8Clipboard, () => { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistAsM3u8(pl)); ShowToast(string.Format(Strings.ToastPlaylistCopiedM3u8Format, pl.Name)); }));
        items.Add(ContextMenuItem.Cmd(Strings.MenuCopyAllTrackPaths, () => CopyTrackPathsToClipboard([.. pl.GetTracksSnapshot()]), disabled: plTracks.Length == 0));
        items.Add(ContextMenuItem.Cmd(Strings.MenuCopyAsMarkdownTable, () => { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistAsMarkdown(pl)); ShowToast(string.Format(Strings.ToastPlaylistCopiedMarkdownFormat, pl.Name)); }));
        items.Add(ContextMenuItem.CmdAsync(Strings.MenuExportCsvTable, () => ExportPlaylistCsvAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync(Strings.MenuExportHtmlReport, () => ExportPlaylistHtmlAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync(Strings.MenuExportJsonFile, () => ExportPlaylistJsonAsync(pl)));
        if (pl.MissingCount > 0)
            items.Add(ContextMenuItem.CmdAsync(string.Format(Strings.MenuExportMissingReportCountFormat, pl.MissingCount), () => ExportMissingReportAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync(Strings.MenuExportPortableUsbBundle, () => ExportPlaylistBundleAsync(pl)));
        items.Add(ContextMenuItem.Cmd(Strings.MenuShowPlaylistFileInFolder, () => WindowHostBridge.OpenInExplorer?.Invoke(pl.FilePath)));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd(Strings.MenuDeletePlaylist, () =>
        {
            if (PlaylistService.DeletePlaylist(pl)) ShowToast(string.Format(Strings.ToastPlaylistDeletedFormat, pl.Name));
            else ShowToast(Strings.ToastKeepAtLeastOnePlaylist);
        }, danger: true, disabled: PlaylistService.Playlists.Count <= 1));

        double totalSec = plTracks.Where(static t => t.DurationSeconds > 0).Sum(static t => t.DurationSeconds);
        string plHdr = totalSec >= 1.0
            ? $"{pl.Name} ({plTracks.Length} · {TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec))})"
            : $"{pl.Name} ({plTracks.Length})";
        OpenContextMenu(e, plHdr, items);
    }

    void OpenCurrentTrackContextMenu(MouseEventArgs e)
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null) { OpenHeaderContextMenu(e); return; }

        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd(Strings.MenuTrackInfoGuid, () => OpenTrackInspector(cur), "I"),
            ContextMenuItem.Cmd(Strings.MenuEditTitleArtistEllipsis, () => StartEditTrackMetadata(cur)),
            ContextMenuItem.Cmd(Strings.MenuEditNoteTagEllipsis, () => StartEditTrackNote(cur), "E"),
            ContextMenuItem.Cmd(Strings.MenuBookmarkHere, AddCurrentTrackBookmark, "B", disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd(Strings.MenuNamedBookmarkEllipsis, OpenNamedBookmarkDialog, "Shift+B", disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuPlayNextSingle, () => { AudioEngine.PlayNextInQueue(cur); ShowToast(string.Format(Strings.ToastPlayNextFormat, cur.DisplayTitle)); }),
            ContextMenuItem.Cmd(Strings.MenuEnqueueAtEnd, () => { AudioEngine.EnqueueUpNext(cur); ShowToast(string.Format(Strings.ToastEnqueuedFormat, cur.DisplayTitle)); }, "Q"),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(Strings.MenuPlaylistMembershipSection)
        ];
        int curQuickLimit = Math.Clamp(AppSettings.QuickPlaylistChipCount.Value, 1, 30);
        var curQuickLists = PlaylistService.GetQuickAccessPlaylists(cur, curQuickLimit, out int curHiddenPlCount);
        foreach (var pl in curQuickLists)
        {
            var dst = pl;
            bool inPl = PlaylistService.ContainsTrack(dst, cur);
            string? hk = pl.HotkeySlot.HasValue ? $"[{pl.HotkeySlot.Value}]" : null;
            items.Add(ContextMenuItem.Cmd(pl.Name, () => { PlaylistService.RecordPlaylistUsage(dst.Id); ToggleCurrentTrackInPlaylist(dst); }, hk, isChecked: inPl));
        }
        if (curHiddenPlCount > 0)
        {
            items.Add(ContextMenuItem.Section(string.Format(Strings.ContextOtherPlaylistsFormat, curHiddenPlCount)));
            foreach (var pl in PlaylistService.GetRemainingPlaylists(curQuickLists, null, 40, out _))
            {
                var dst = pl;
                bool inPl = PlaylistService.ContainsTrack(dst, cur);
                items.Add(ContextMenuItem.Cmd(pl.Name, () => { PlaylistService.RecordPlaylistUsage(dst.Id); ToggleCurrentTrackInPlaylist(dst); }, isChecked: inPl));
            }
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd(Strings.MenuCopyTrackName, CopyCurrentTrackTitle));
        items.Add(ContextMenuItem.Cmd(Strings.TrackInfoOpenFolder, () => WindowHostBridge.OpenInExplorer?.Invoke(cur.FilePath)));
        items.Add(ContextMenuItem.Cmd(Strings.MenuAddAllFolderToActive, () => AddTrackFolderToActivePlaylist(cur), disabled: ActivePlaylist is null || string.IsNullOrWhiteSpace(Path.GetDirectoryName(cur.FilePath))));
        items.Add(ContextMenuItem.Cmd(Strings.MenuCopyFilePath, () => { WindowHostBridge.CopyTextToClipboard?.Invoke(cur.FilePath); ShowToast(Strings.ToastFilePathCopied); }));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.CmdAsync(Strings.MenuRemoveFromActiveAndNext, RemoveCurrentTrackAndPlayNextAsync, "Ctrl+Del", danger: true, disabled: ActivePlaylist is null));
        OpenContextMenu(e, cur.DisplayTitle, items);
    }

    void OpenSeekContextMenu(MouseEventArgs e)
    {
        var cur = AudioEngine.CurrentTrack;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd(Strings.MenuBookmarkHere, AddCurrentTrackBookmark, "B", disabled: cur is null || !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd(Strings.MenuNamedBookmarkEllipsis, OpenNamedBookmarkDialog, "Shift+B", disabled: cur is null || !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd(Strings.MenuCycleAbLoop, () => AudioEngine.CycleAbLoop(), disabled: !AudioEngine.CanSeek),
            ContextMenuItem.Cmd(Strings.PaletteQuickAb5Title, () => { AudioEngine.SetQuickAbLoop(5); ShowToast(AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b ? $"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}" : Strings.ToastAbLoopFailed); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(1)),
            ContextMenuItem.Cmd(Strings.PaletteQuickAb10Title, () => { AudioEngine.SetQuickAbLoop(10); ShowToast(AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b ? $"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}" : Strings.ToastAbLoopFailed); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(1)),
            ContextMenuItem.CmdAsync(Strings.MenuExportAbWavClip, () => ExportTrackToWavAsync(cur, AudioEngine.LoopA, AudioEngine.LoopB), disabled: cur is null || AudioEngine.LoopA is null || AudioEngine.LoopB is null),
            ContextMenuItem.Cmd(Strings.MenuRewindZero, () => AudioEngine.Seek(TimeSpan.Zero), "0", disabled: !AudioEngine.CanSeek),
            ContextMenuItem.Cmd(Strings.MenuSeek25Pct, () => { AudioEngine.SeekNormalized(0.25); ShowToast(string.Format(Strings.ToastSeekPctFormat, TrackItem.FormatTime(AudioEngine.Position), 25)); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd(Strings.MenuSeek50Mid, () => { AudioEngine.SeekNormalized(0.50); ShowToast(string.Format(Strings.ToastSeekPctFormat, TrackItem.FormatTime(AudioEngine.Position), 50)); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd(Strings.MenuSeek75Pct, () => { AudioEngine.SeekNormalized(0.75); ShowToast(string.Format(Strings.ToastSeekPctFormat, TrackItem.FormatTime(AudioEngine.Position), 75)); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd(Strings.MenuSeekRandom10To85, SeekRandomPosition, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(4))
        ];

        if (AudioEngine.LoopA is not null || AudioEngine.LoopB is not null)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section(Strings.MenuAbFineTuneSection));
            if (AudioEngine.LoopA is not null)
            {
                items.Add(ContextMenuItem.Cmd(Strings.MenuNudgeAMinus, () => { AudioEngine.NudgeLoopA(-0.5); if (AudioEngine.LoopA is { } a) ShowToast($"A: {TrackItem.FormatTime(a)}"); }));
                items.Add(ContextMenuItem.Cmd(Strings.MenuNudgeAPlus, () => { AudioEngine.NudgeLoopA(+0.5); if (AudioEngine.LoopA is { } a) ShowToast($"A: {TrackItem.FormatTime(a)}"); }));
            }
            if (AudioEngine.LoopB is not null)
            {
                items.Add(ContextMenuItem.Cmd(Strings.MenuNudgeBMinus, () => { AudioEngine.NudgeLoopB(-0.5); if (AudioEngine.LoopB is { } b) ShowToast($"B: {TrackItem.FormatTime(b)}"); }));
                items.Add(ContextMenuItem.Cmd(Strings.MenuNudgeBPlus, () => { AudioEngine.NudgeLoopB(+0.5); if (AudioEngine.LoopB is { } b) ShowToast($"B: {TrackItem.FormatTime(b)}"); }));
                if (AudioEngine.LoopA is not null)
                {
                    items.Add(ContextMenuItem.Cmd(Strings.MenuScaleAbHalf, () => { AudioEngine.ScaleAbLoop(0.5); if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}"); }));
                    items.Add(ContextMenuItem.Cmd(Strings.MenuScaleAbDouble, () => { AudioEngine.ScaleAbLoop(2.0); if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}"); }));
                    items.Add(ContextMenuItem.Cmd(Strings.MenuShiftAbMinus2, () => { AudioEngine.ShiftAbLoop(-2.0); if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}"); }));
                    items.Add(ContextMenuItem.Cmd(Strings.MenuShiftAbPlus2, () => { AudioEngine.ShiftAbLoop(+2.0); if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}"); }));
                    if (cur is not null)
                        items.Add(ContextMenuItem.Cmd(Strings.MenuSaveAbAsBookmarks, () => SaveAbLoopAsBookmarks(cur)));
                }
            }
            items.Add(ContextMenuItem.Cmd(Strings.MenuClearAbLoop, () => { AudioEngine.ClearAbLoop(); ShowToast(Strings.ToastAbLoopCleared); }, "\\", danger: true));
        }

        if (cur is { Bookmarks.Count: > 0 })
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section(Strings.MenuJumpToBookmarksSection));
            foreach (var bm in cur.Bookmarks.ToList())
            {
                double sec = bm.Seconds;
                string lbl = bm.Label;
                items.Add(ContextMenuItem.Cmd($"▸ {lbl}", () => AudioEngine.Seek(TimeSpan.FromSeconds(sec))));
            }
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section(Strings.MenuDeleteBookmarkSection));
            foreach (var bm in cur.Bookmarks.ToList())
            {
                double sec = bm.Seconds;
                string lbl = bm.Label;
                items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuDeleteNamedBookmarkFormat, lbl), () => { PlaylistService.RemoveTrackBookmark(cur, sec); ShowToast(string.Format(Strings.ToastBookmarkRemovedFormat, lbl)); }, danger: true));
            }
        }
        OpenContextMenu(e, Strings.MenuSeekBookmarksHeader, items);
    }

    void OpenCueBookmarkContextMenu(MouseEventArgs e, TrackItem track, TrackCueBookmark bm)
    {
        double sec = bm.Seconds;
        string lbl = bm.Label;
        var ordered = track.Bookmarks.OrderBy(b => b.Seconds).ToList();
        var nextBm = ordered.FirstOrDefault(b => b.Seconds > sec + 0.3);
        string loopLabel = nextBm is not null
            ? string.Format(Strings.MenuLoopToNextBookmarkFormat, TrackItem.FormatTime(TimeSpan.FromSeconds(sec)), TrackItem.FormatTime(TimeSpan.FromSeconds(nextBm.Seconds)))
            : string.Format(Strings.MenuLoopToEndFormat, TrackItem.FormatTime(TimeSpan.FromSeconds(sec)));

        List<ContextMenuItem> items =
        [
            ContextMenuItem.CmdAsync(string.Format(Strings.MenuJumpToThisBookmarkFormat, TrackItem.FormatTime(TimeSpan.FromSeconds(sec))), () => PlayTrackAtBookmarkAsync(track, sec, lbl)),
            ContextMenuItem.CmdAsync(loopLabel, () => LoopFromBookmarkToNextAsync(track, bm)),
            ContextMenuItem.Cmd(Strings.MenuSetAsPointA, () =>
            {
                AudioEngine.SetAbPointAt(TimeSpan.FromSeconds(sec));
                ShowToast(string.Format(Strings.ToastAbPointAFormat, TrackItem.FormatTime(TimeSpan.FromSeconds(sec))));
            }, disabled: AudioEngine.CurrentTrack is null || !string.Equals(AudioEngine.CurrentTrack.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuEditLabelEllipsis, () => DialogWindowState.OpenNamedBookmarkDialog(track, sec, lbl)),
            ContextMenuItem.Cmd(Strings.MenuCopyTimestamp, () =>
            {
                string ts = TrackItem.FormatTime(TimeSpan.FromSeconds(sec));
                WindowHostBridge.CopyTextToClipboard?.Invoke($"{track.DisplayTitle} @ {ts} — {lbl}");
                ShowToast(string.Format(Strings.ToastCopiedItemFormat, ts));
            }),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuDeleteThisBookmark, () =>
            {
                PlaylistService.RemoveTrackBookmark(track, sec);
                ShowToast(string.Format(Strings.ToastBookmarkRemovedFormat, lbl));
            }, danger: true)
        ];
        OpenContextMenu(e, $"⚑ {lbl}", items);
    }

    async Task LoopFromBookmarkToNextAsync(TrackItem track, TrackCueBookmark bm)
    {
        if (AudioEngine.CurrentTrack is null || !string.Equals(AudioEngine.CurrentTrack.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase))
            await PlayTrackFromActivePlaylistAsync(track);

        double endSec = track.Bookmarks.OrderBy(b => b.Seconds).FirstOrDefault(b => b.Seconds > bm.Seconds + 0.3)?.Seconds
            ?? AudioEngine.Duration.TotalSeconds;
        TimeSpan start = TimeSpan.FromSeconds(bm.Seconds);
        TimeSpan end = TimeSpan.FromSeconds(endSec);
        if (AudioEngine.SetAbLoopRange(start, end))
        {
            AudioEngine.Seek(start);
            ShowToast(string.Format(Strings.ToastAbLoopRangeFormat, TrackItem.FormatTime(start), TrackItem.FormatTime(end)));
        }
        else
        {
            ShowToast(Strings.ToastAbLoopFailed);
        }
    }

    void SaveAbLoopAsBookmarks(TrackItem track)
    {
        if (AudioEngine.LoopA is not { } a || AudioEngine.LoopB is not { } b) return;
        PlaylistService.AddTrackBookmark(track, a.TotalSeconds, string.Format(Strings.BookmarkAbStartFormat, TrackItem.FormatTime(a)));
        PlaylistService.AddTrackBookmark(track, b.TotalSeconds, string.Format(Strings.BookmarkAbEndFormat, TrackItem.FormatTime(b)));
        ShowToast(string.Format(Strings.ToastAbSavedAs2BookmarksFormat, TrackItem.FormatTime(a), TrackItem.FormatTime(b)));
    }

    void OpenUpNextContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section(string.Format(Strings.MenuUpNextSectionFormat, AudioEngine.UpNextQueue.Count))];
        for (int i = 0; i < AudioEngine.UpNextQueue.Count && i < 12; i++)
        {
            int idx = i;
            var t = AudioEngine.UpNextQueue[idx];
            items.Add(ContextMenuItem.CmdAsync($"{idx + 1}. {t.DisplayTitle}", () => AudioEngine.PlayFromUpNextAtAsync(idx), t.FormatBadge));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd(Strings.MenuOpenQueueManager, OpenQueueWindow));
        items.Add(ContextMenuItem.Cmd(Strings.MenuShuffleQueue, () => { AudioEngine.ShuffleUpNext(); ShowToast(Strings.ToastQueueShuffled); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd(Strings.MenuReverseQueue, () => { AudioEngine.ReverseUpNext(); ShowToast(Strings.ToastQueueReversed); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd(Strings.MenuSortByRatingDesc, () => { AudioEngine.SortUpNext("rating"); ShowToast(Strings.ToastQueueSortedByRating); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd(Strings.MenuSortShortToLong, () => { AudioEngine.SortUpNext("duration-asc"); ShowToast(Strings.ToastQueueSortedByDuration); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd(Strings.RemoveDuplicates, () => { int rem = AudioEngine.DeduplicateUpNext(); ShowToast(rem > 0 ? string.Format(Strings.ToastQueueDeduplicatedFormat, rem) : Strings.ToastQueueNoDuplicates); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd(Strings.MenuCreatePlaylistFromQueue, CreatePlaylistFromUpNextQueue, disabled: AudioEngine.UpNextQueue.Count == 0));
        if (ActivePlaylist is { } activePl)
            items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuAddQueueToActiveFormat, activePl.Name), AddUpNextToActivePlaylist, disabled: AudioEngine.UpNextQueue.Count == 0));
        items.Add(ContextMenuItem.Cmd(Strings.MenuCopyQueuePaths, () => CopyTrackPathsToClipboard(AudioEngine.UpNextQueue.ToList()), disabled: AudioEngine.UpNextQueue.Count == 0));
        items.Add(ContextMenuItem.CmdAsync(Strings.MenuPlayNextUpNext, AudioEngine.NextAsync, disabled: AudioEngine.UpNextQueue.Count == 0));
        items.Add(ContextMenuItem.Cmd(Strings.MenuClearQueue, () => { AudioEngine.ClearUpNext(); ShowToast(Strings.ToastQueueCleared); }, danger: true, disabled: AudioEngine.UpNextQueue.Count == 0));
        OpenContextMenu(e, Strings.MenuUpNextHeader, items);
    }

    string GetInspectedFileSummarySafe(TrackItem? tr)
    {
        if (tr is null) return string.Empty;
        if (InspectedTrack is not null && string.Equals(InspectedTrack.FilePath, tr.FilePath, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(InspectedFileSummary))
            return InspectedFileSummary;
        return BuildFastCachedFileSummary(tr);
    }

    static string BuildFastCachedFileSummary(TrackItem tr)
    {
        if (tr.IsMissing)
            return $"{Strings.StatusMissingWord} · {tr.FormattedDuration}";
        long len = tr.FileSizeBytes;
        int kbps = tr.BitrateKbps > 0
            ? tr.BitrateKbps
            : (len > 0 && tr.DurationSeconds > 1 ? (int)Math.Round(len * 8.0 / tr.DurationSeconds / 1000.0) : 0);
        string sizePart = len > 0 ? $"{FormatFileSize(len)} · " : string.Empty;
        string br = kbps > 0 ? $" · {kbps} kbps" : string.Empty;
        return $"{sizePart}{tr.FormattedDuration}{br}";
    }

    static string BuildInspectedFileSummary(TrackItem tr)
    {
        try
        {
            if (File.Exists(tr.FilePath))
            {
                var fi = new FileInfo(tr.FilePath);
                long len = fi.Length;
                if (len > 0 && tr.FileSizeBytes <= 0)
                    tr.FileSizeBytes = len;
                int kbps = tr.BitrateKbps > 0
                    ? tr.BitrateKbps
                    : (tr.DurationSeconds > 1 ? (int)Math.Round(len * 8.0 / tr.DurationSeconds / 1000.0) : 0);
                string br = kbps > 0 ? $" · {kbps} kbps" : string.Empty;
                return $"{FormatFileSize(len)} · {tr.FormattedDuration}{br}";
            }
        }
        catch (Exception ex)
        {
            Log($"BuildInspectedFileSummary failed for '{tr.FilePath}': {ex.Message}", isRun: IsLogEnabled);
        }
        return $"{Strings.StatusMissingWord} · {tr.FormattedDuration}";
    }

    void LoadInspectedTrackDetails(TrackItem track)
    {
        InspectedTrack = track;
        InspectedFileSummary = BuildFastCachedFileSummary(track);
        _inspectedCoverArt = TrackArtService.TryGetCached(track.FilePath, out bool artWasCached);
        InspectedCoverDataUri = _inspectedCoverArt?.DataUri;

        string targetPath = track.FilePath;
        _ = Task.Run(async () =>
        {
            string diskSummary = BuildInspectedFileSummary(track);
            var diag = TrackIdentityService.InspectFileGuidStatus(targetPath);
            TrackCoverArt? art = artWasCached ? _inspectedCoverArt : await TrackArtService.LoadArtAsync(targetPath).ConfigureAwait(false);
            if (_disposed) return;
            SafeUiInvoke(() =>
            {
                if (InspectedTrack is not null && string.Equals(InspectedTrack.FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
                {
                    InspectedFileSummary = diskSummary;
                    InspectedGuidDiag = diag;
                    _inspectedCoverArt = art;
                    InspectedCoverDataUri = art?.DataUri;
                    RefreshCultureState(forceRebuild: true);
                    StateHasChanged();
                }
            });
        });

        bool isPlayingTrack = AudioEngine.CurrentTrack is not null &&
            string.Equals(AudioEngine.CurrentTrack.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase);
        if (!isPlayingTrack && ModernTrackMetadataProbe.TryGetCached(track.FilePath) is null)
            _ = ProbeInspectedTrackAsync(track.FilePath);

        RefreshCultureState(forceRebuild: true);
    }

    async Task ProbeInspectedTrackAsync(string filePath)
    {
        var snap = await ModernTrackMetadataProbe.ProbeAsync(filePath).ConfigureAwait(false);
        if (snap is null || _disposed) return;
        SafeUiInvoke(() =>
        {
            if (InspectedTrack is not null && string.Equals(InspectedTrack.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
            {
                RefreshCultureState(forceRebuild: true);
                StateHasChanged();
            }
        });
    }

    void ClearInspectedTrackDetails()
    {
        InspectedTrack = null;
        InspectedFileSummary = string.Empty;
        InspectedGuidDiag = null;
        InspectedCoverDataUri = null;
        _inspectedCoverArt = null;
    }

    static void OpenTrackInspector(TrackItem track) => DialogWindowState.OpenTrackInspector(track);

    static void CloseTrackInspector() => WindowHostBridge.ClosePanelWindow?.Invoke(LayoutService.PanelCulture);

    void StepInspectedTrack(int delta)
    {
        var current = InspectedTrack ?? DialogWindowState.InspectedTrack;
        if (current is null || FilteredTracks.Count < 2) return;
        int curIdx = FilteredTracks.FindIndex(t => string.Equals(t.FilePath, current.FilePath, StringComparison.OrdinalIgnoreCase));
        int nextIdx = curIdx < 0 ? 0 : (curIdx + delta + FilteredTracks.Count) % FilteredTracks.Count;
        var next = FilteredTracks[nextIdx];
        DialogWindowState.SetInspectedTrack(next);
        LoadInspectedTrackDetails(next);
    }

    void OnGainBadgeClick(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            SearchQuery = string.Equals(SearchQuery.Trim(), "has:gain", StringComparison.OrdinalIgnoreCase) ? string.Empty : "has:gain";
            ShowToast(string.IsNullOrEmpty(SearchQuery) ? Strings.ToastFiltersCleared : Strings.ToastFilterHasGain);
            return;
        }
        OpenTrackInspector(track);
    }

    void RestampInspectedTrack()
    {
        if (InspectedTrack is null) return;
        bool isPlayingNow = AudioEngine.CurrentTrack is not null &&
            string.Equals(AudioEngine.CurrentTrack.FilePath, InspectedTrack.FilePath, StringComparison.OrdinalIgnoreCase);
        string? g = TrackIdentityService.EnsureTrackGuid(InspectedTrack, writeCommentTag: !isPlayingNow);
        InspectedGuidDiag = TrackIdentityService.InspectFileGuidStatus(InspectedTrack.FilePath);
        string shortGuid = !string.IsNullOrEmpty(g) ? (g.Length > 8 ? g[..8] : g) : string.Empty;
        ShowToast(shortGuid.Length > 0 ? string.Format(Strings.ToastGuidVerifiedShortFormat, shortGuid) : Strings.ToastGuidStampFailed);
    }

    void RefreshInspectedTrackMetadata()
    {
        if (InspectedTrack is not { } tr || !File.Exists(tr.FilePath)) { ShowToast(Strings.ToastFileMissingOnDisk); return; }
        bool updated = PlaylistService.RefreshSingleTrackMetadata(tr);
        InspectedFileSummary = BuildInspectedFileSummary(tr);
        InspectedGuidDiag = TrackIdentityService.InspectFileGuidStatus(tr.FilePath);
        ShowToast(updated ? Strings.ToastTrackTagsRefreshed : Strings.ToastNoNewTagInfo);
        StateHasChanged();
    }

    static string FormatPlaylistTooltip(PlaylistDocument pl)
    {
        var tracks = pl.GetTracksSnapshot();
        double totalSec = 0;
        int guidCnt = 0;
        for (int i = 0; i < tracks.Length; i++)
        {
            var t = tracks[i];
            if (t.DurationSeconds > 0) totalSec += t.DurationSeconds;
            if (!string.IsNullOrWhiteSpace(t.TrackGuid)) guidCnt++;
        }
        string dur = totalSec >= 1.0 ? $" · {TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec))}" : string.Empty;
        string miss = pl.MissingCount > 0 ? $" · {string.Format(Strings.MissingBadge, pl.MissingCount)}" : string.Empty;
        return $"{pl.Name} · {string.Format(Strings.TracksCount, tracks.Length)}{dur} · {guidCnt} GUID{miss}";
    }

    void AddCurrentTrackBookmark()
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null || AudioEngine.Duration <= TimeSpan.Zero) return;
        var bm = PlaylistService.AddTrackBookmark(cur, AudioEngine.Position.TotalSeconds);
        ShowToast(string.Format(Strings.ToastBookmarkAddedSimpleFormat, bm.Label));
    }

    static void OpenNamedBookmarkDialog()
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null || AudioEngine.Duration <= TimeSpan.Zero) return;
        double sec = AudioEngine.Position.TotalSeconds;
        var existing = cur.Bookmarks.FirstOrDefault(b => Math.Abs(b.Seconds - sec) < 0.75);
        DialogWindowState.OpenNamedBookmarkDialog(cur, sec, existing?.Label ?? string.Empty);
    }

    static void CancelNamedBookmark() => DialogWindowState.CloseCompactDialog();

    void OnNamedBookmarkKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") ConfirmNamedBookmark();
        else if (e.Key == "Escape") CancelNamedBookmark();
    }

    void ConfirmNamedBookmark()
    {
        if (DialogWindowState.TargetTrack is { } tr)
        {
            double sec = DialogWindowState.BookmarkSeconds;
            string timeTag = TrackItem.FormatTime(TimeSpan.FromSeconds(sec));
            string finalLabel = string.IsNullOrWhiteSpace(NamedBookmarkLabel)
                ? timeTag
                : $"{NamedBookmarkLabel.Trim()} ({timeTag})";
            var bm = PlaylistService.AddTrackBookmark(tr, sec, finalLabel);
            ShowToast(string.Format(Strings.ToastBookmarkSavedFormat, bm.Label));
        }
        DialogWindowState.CloseCompactDialog();
    }

    async Task PlayTrackAtBookmarkAsync(TrackItem track, double seconds, string label)
    {
        await PlayTrackFromActivePlaylistAsync(track);
        AudioEngine.Seek(TimeSpan.FromSeconds(seconds));
        ShowToast(string.Format(Strings.ToastBookmarkFormat, label));
    }

    void JumpFromLibraryStatsCategory(AudioFormatCategory category)
    {
        if (ActivePlaylist is null || !ActivePlaylist.GetTracksSnapshot().Any(t => t.Category == category))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.GetTracksSnapshot().Count(t => t.Category == category))
                .FirstOrDefault(p => p.GetTracksSnapshot().Any(t => t.Category == category));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        SetCategoryFilter(category);
    }

    void JumpFromLibraryStatsExtension(string extBadge)
    {
        string clean = extBadge.Trim().TrimStart('.');
        if (clean.Length == 0) return;
        if (ActivePlaylist is null || !ActivePlaylist.GetTracksSnapshot().Any(t => string.Equals(t.FormatBadge, clean, StringComparison.OrdinalIgnoreCase)))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.GetTracksSnapshot().Count(t => string.Equals(t.FormatBadge, clean, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(p => p.GetTracksSnapshot().Any(t => string.Equals(t.FormatBadge, clean, StringComparison.OrdinalIgnoreCase)));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        ClearTrackFilters();
        SearchQuery = "fmt:" + clean.ToLowerInvariant();
        ShowToast(string.Format(Strings.ToastExtFilterFormat, "." + clean.ToUpperInvariant()));
    }

    void JumpFromLibraryStatsFolder(string folderName)
    {
        string clean = folderName.Trim();
        if (clean.Length == 0) return;
        if (ActivePlaylist is null || !ActivePlaylist.GetTracksSnapshot().Any(t => string.Equals(t.FolderName, clean, StringComparison.OrdinalIgnoreCase)))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.GetTracksSnapshot().Count(t => string.Equals(t.FolderName, clean, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(p => p.GetTracksSnapshot().Any(t => string.Equals(t.FolderName, clean, StringComparison.OrdinalIgnoreCase)));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        ClearTrackFilters();
        SearchQuery = "folder:" + clean;
        ShowToast(string.Format(Strings.ToastFolderFilterFormat, clean));
    }

    void OnInspectorFolderClick(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            CreatePlaylistFromSameFolder(track);
            return;
        }
        string fld = track.FolderName.Trim();
        if (fld.Length == 0) return;
        ClearTrackFilters();
        SearchQuery = "folder:" + fld;
        ShowToast(string.Format(Strings.ToastFolderFilterFormat, fld));
    }

    void OnInspectorQueueClick(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            AudioEngine.PlayNextInQueue(track);
            ShowToast(string.Format(Strings.ToastPlayNextFormat, track.DisplayTitle));
            return;
        }
        AudioEngine.EnqueueUpNext(track);
        ShowToast(string.Format(Strings.ToastEnqueuedFormat, track.DisplayTitle));
    }

    void OnInspectorPlaylistChipClick(MouseEventArgs e, PlaylistDocument pl, TrackItem track, bool isMember)
    {
        if (e.ShiftKey)
        {
            PlaylistService.SetActivePlaylist(pl);
            return;
        }
        if (isMember)
        {
            var snap = pl.GetTracksSnapshot();
            int idx = Array.FindIndex(snap, t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase)));
            if (idx >= 0)
            {
                PlaylistService.RemoveTrackAt(pl, idx);
                ShowToast(string.Format(Strings.ToastRemovedFromPlaylistNameFormat, pl.Name));
            }
        }
        else
        {
            PlaylistService.AddTrack(pl, track);
            ShowToast(string.Format(Strings.ToastAddedToPlaylistNameFormat, pl.Name));
        }
    }

    void CreatePlaylistFromSameFolder(TrackItem track)
    {
        string? dir = Path.GetDirectoryName(track.FilePath);
        if (string.IsNullOrWhiteSpace(dir)) return;
        var source = ActivePlaylist?.GetTracksSnapshot() ?? [];
        var matches = source.Where(t => string.Equals(Path.GetDirectoryName(t.FilePath), dir, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) matches.Add(track);
        string plName = string.IsNullOrWhiteSpace(track.FolderName) ? Strings.FolderSelectionDefaultName : track.FolderName;
        var created = PlaylistService.CreatePlaylist(plName);
        int added = PlaylistService.AddTracks(created, matches);
        PlaylistService.SetActivePlaylist(created);
        ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, added));
    }

    sealed record EqCurveData(string LinePath, string AreaPath, (string X, string Y)[] Points);

    static EqCurveData BuildEqCurveSvg()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        float[] xs = new float[10];
        float[] ys = new float[10];
        var pts = new (string X, string Y)[10];
        for (int i = 0; i < 10; i++)
        {
            float g = Math.Clamp(AudioEngine.Equalizer.GetGain(i), -12f, 12f);
            xs[i] = 23f + i * 46f;
            ys[i] = 13f - (g / 12f) * 10.5f;
            pts[i] = (xs[i].ToString("F1", inv), ys[i].ToString("F1", inv));
        }
        var sb = new System.Text.StringBuilder();
        sb.Append($"M 0,{ys[0].ToString("F1", inv)} L {xs[0].ToString("F1", inv)},{ys[0].ToString("F1", inv)}");
        for (int i = 0; i < 9; i++)
        {
            float mx = (xs[i] + xs[i + 1]) * 0.5f;
            float my = (ys[i] + ys[i + 1]) * 0.5f;
            sb.Append($" Q {xs[i].ToString("F1", inv)},{ys[i].ToString("F1", inv)} {mx.ToString("F1", inv)},{my.ToString("F1", inv)}");
        }
        sb.Append($" T {xs[9].ToString("F1", inv)},{ys[9].ToString("F1", inv)} L 460,{ys[9].ToString("F1", inv)}");
        string line = sb.ToString();
        string area = line + " L 460,13 L 0,13 Z";
        return new EqCurveData(line, area, pts);
    }

    static string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }

    int PaletteSelectedIndex;

    void OpenTrackerContextMenu(MouseEventArgs e)
    {
        string? copyText = ShowTrackerSamples && LiveTracker?.SampleNames is { Length: > 0 }
            ? string.Join(Environment.NewLine, LiveTracker.SampleNames)
            : (!string.IsNullOrWhiteSpace(LiveTracker?.EmbeddedComments)
                ? LiveTracker.EmbeddedComments
                : (LiveTracker?.SampleNames is { Length: > 0 } ? string.Join(Environment.NewLine, LiveTracker.SampleNames) : null));

        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd(Strings.MenuCopyTrackerComment, () =>
            {
                if (!string.IsNullOrWhiteSpace(copyText))
                {
                    WindowHostBridge.CopyTextToClipboard?.Invoke(copyText);
                    ShowToast(Strings.ToastTrackerMessageCopied);
                }
            }, disabled: string.IsNullOrWhiteSpace(copyText)),
            ContextMenuItem.Cmd(Strings.MenuCopyPatternAscii, () => CopyTrackerPatternAscii(LiveTracker), disabled: LiveTracker?.VisibleRows is not { Length: > 0 }),
            ContextMenuItem.Cmd(Strings.MenuCopyTechSummary, () => { if (LiveTracker is { } lt) CopyTrackerTechSummary(lt); }, disabled: LiveTracker is null),
            ContextMenuItem.Cmd(Strings.MenuRewindPatternOrd00, () => { if (AudioEngine.JumpTrackerOrder(0)) { LiveTracker = AudioEngine.GetTrackerSnapshot(); ShowToast(Strings.ToastPatternRewoundOrd00); } }, disabled: LiveTracker is null),
            ContextMenuItem.Cmd(Strings.MenuPrevPattern, () => StepTrackerOrder(-1), disabled: LiveTracker is null || LiveTracker.TotalOrders <= 1),
            ContextMenuItem.Cmd(Strings.MenuNextPattern, () => StepTrackerOrder(+1), disabled: LiveTracker is null || LiveTracker.TotalOrders <= 1),
            ContextMenuItem.Cmd(Strings.MenuShowSampleNames, () => ShowTrackerSamples = !ShowTrackerSamples, isChecked: ShowTrackerSamples, disabled: LiveTracker?.SampleNames is not { Length: > 0 }),
            ContextMenuItem.Cmd(Strings.MenuInvertChannelMutes, InvertTrackerChannelMutes, disabled: LiveTracker is null),
            ContextMenuItem.Cmd(Strings.MenuOddChannelsOnly, () => ApplyTrackerChannelMask(Strings.TrackerMaskOddLabel, (c, _) => c % 2 == 1), disabled: LiveTracker is null || LiveTracker.ChannelCount < 2),
            ContextMenuItem.Cmd(Strings.MenuEvenChannelsOnly, () => ApplyTrackerChannelMask(Strings.TrackerMaskEvenLabel, (c, _) => c % 2 == 0), disabled: LiveTracker is null || LiveTracker.ChannelCount < 2),
            ContextMenuItem.Cmd(Strings.MenuFirstHalfChannelsOnly, () => ApplyTrackerChannelMask(Strings.TrackerMaskFirstHalfLabel, (c, n) => c >= n / 2), disabled: LiveTracker is null || LiveTracker.ChannelCount < 2),
            ContextMenuItem.Cmd(Strings.MenuSecondHalfChannelsOnly, () => ApplyTrackerChannelMask(Strings.TrackerMaskSecondHalfLabel, (c, n) => c < n / 2), disabled: LiveTracker is null || LiveTracker.ChannelCount < 2),
            ContextMenuItem.Cmd(Strings.MenuUnmuteAllTracker, UnmuteAllTrackerChannels, disabled: LiveTracker is null),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Tracker Tempo"),
            ContextMenuItem.Cmd("0.75x", () => SetTrackerTempo(0.75), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.TempoFactor - 0.75) < 0.05),
            ContextMenuItem.Cmd(Strings.SpeedNormalLabel, () => SetTrackerTempo(1.0), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.TempoFactor - 1.0) < 0.05),
            ContextMenuItem.Cmd("1.25x", () => SetTrackerTempo(1.25), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.TempoFactor - 1.25) < 0.05),
            ContextMenuItem.Cmd("1.5x", () => SetTrackerTempo(1.5), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.TempoFactor - 1.5) < 0.05),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Tracker Pitch"),
            ContextMenuItem.Cmd("0.75x", () => SetTrackerPitch(0.75), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.PitchFactor - 0.75) < 0.05),
            ContextMenuItem.Cmd(Strings.SpeedNormalLabel, () => SetTrackerPitch(1.0), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.PitchFactor - 1.0) < 0.05),
            ContextMenuItem.Cmd("1.25x", () => SetTrackerPitch(1.25), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.PitchFactor - 1.25) < 0.05),
            ContextMenuItem.Cmd("1.5x", () => SetTrackerPitch(1.5), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.PitchFactor - 1.5) < 0.05),
            ContextMenuItem.Cmd(Strings.MenuResetTempoPitch, () => { SetTrackerTempo(1.0); SetTrackerPitch(1.0); ShowToast("Tracker Tempo & Pitch: 1.0x"); }),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(Strings.MenuInterpSection),
            ContextMenuItem.Cmd(Strings.MenuInterpRaw, () => SetTrackerInterpolation(1), isChecked: AppSettings.TrackerInterpolation.Value == 1),
            ContextMenuItem.Cmd(Strings.MenuInterpLin, () => SetTrackerInterpolation(2), isChecked: AppSettings.TrackerInterpolation.Value == 2),
            ContextMenuItem.Cmd(Strings.MenuInterpSinc, () => SetTrackerInterpolation(8), isChecked: AppSettings.TrackerInterpolation.Value == 8),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuKeepAlwaysOnTop, ToggleAlwaysOnTop, isChecked: IsAlwaysOnTop),
            ContextMenuItem.Cmd(Strings.MenuHideWindowShort, () => ClosePanelWindow(LayoutService.PanelTracker))
        ];
        OpenContextMenu(e, "Keygen Tracker", items);
    }

    void OpenEqContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd(AudioEngine.Equalizer.Enabled ? Strings.MenuDisableEq : Strings.MenuEnableEq, () =>
            {
                AudioEngine.Equalizer.Bypassed = false;
                AudioEngine.Equalizer.Enabled = !AudioEngine.Equalizer.Enabled;
                AudioEngine.Equalizer.SaveToSettings();
            }, isChecked: AudioEngine.Equalizer.Enabled),
            ContextMenuItem.Cmd(Strings.MenuEqAbBypass, ToggleEqBypass, isChecked: AudioEngine.Equalizer.Bypassed),
            ContextMenuItem.Cmd(Strings.MenuEqAutoHeadroom, ApplyEqAutoHeadroom),
            ContextMenuItem.Cmd(Strings.MenuEqSoften, () => ScaleEqCurve(0.5f)),
            ContextMenuItem.Cmd(Strings.MenuEqBoost, () => ScaleEqCurve(1.25f)),
            ContextMenuItem.Cmd(Strings.MenuEqInvert, InvertEqCurve),
            ContextMenuItem.Cmd(Strings.PaletteCopyEqTitle, CopyEqToClipboard),
            ContextMenuItem.CmdAsync(Strings.PalettePasteEqTitle, PasteEqFromClipboardAsync),
            ContextMenuItem.Cmd(Strings.MenuResetAllEq, ResetAllEqSettings),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(Strings.MenuEqPresetsSection)
        ];
        foreach (string preset in EqualizerDsp.Presets.Keys)
        {
            string p = preset;
            items.Add(ContextMenuItem.Cmd(p, () => ApplyEqPreset(p), isChecked: AudioEngine.Equalizer.ActivePreset == p));
        }
        foreach (var cp in AudioEngine.Equalizer.CustomPresets)
        {
            string cpName = cp.Name;
            items.Add(ContextMenuItem.Cmd($"★ {cpName}", () => ApplyEqPreset(cpName), isChecked: string.Equals(AudioEngine.Equalizer.ActivePreset, cpName, StringComparison.OrdinalIgnoreCase)));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section(Strings.MenuStereoWidthSection));
        foreach (var sw in StereoWidthPresets)
        {
            float wVal = sw.Width;
            string lbl = sw.Label;
            items.Add(ContextMenuItem.Cmd(lbl, () => SetStereoWidth(wVal), isChecked: MathF.Abs(AudioEngine.Equalizer.StereoWidth - wVal) < 0.05f));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd(Strings.MenuHideWindowShort, () => ClosePanelWindow(LayoutService.PanelEq)));
        OpenContextMenu(e, "10-Band EQ", items);
    }

    void ApplyEqAutoHeadroom()
    {
        float p = AudioEngine.Equalizer.ApplyAutoHeadroom();
        ShowToast(string.Format(Strings.ToastAutoHeadroomFormat, p));
    }

    void OnEqCurveClick(MouseEventArgs e)
    {
        if (e.ShiftKey)
        {
            ApplyEqAutoHeadroom();
            return;
        }
        ToggleEqBypass();
    }

    void ScaleEqCurve(float factor)
    {
        AudioEngine.Equalizer.ScaleAllGains(factor);
        ShowToast(string.Format(factor < 1f ? Strings.ToastEqCurveSoftenedFormat : Strings.ToastEqCurveBoostedFormat, factor));
        StateHasChanged();
    }

    void InvertEqCurve()
    {
        AudioEngine.Equalizer.InvertCurve();
        ShowToast(Strings.ToastEqCurveInverted);
        StateHasChanged();
    }

    void OnTrackerInterpWheel(WheelEventArgs e)
    {
        int cur = AppSettings.TrackerInterpolation.Value;
        int idx = Array.IndexOf(TrackerInterpCycle, cur);
        if (idx < 0) idx = 0;
        int nextIdx = (idx + (e.DeltaY < 0 ? 1 : -1) + TrackerInterpCycle.Length) % TrackerInterpCycle.Length;
        SetTrackerInterpolation(TrackerInterpCycle[nextIdx]);
    }

    void CopyTrackerTechSummary(TrackerSnapshot trk)
    {
        string title = AudioEngine.CurrentTrack?.DisplayTitle ?? trk.SongTitle;
        string summary = $"{title} [{trk.TrackerType} · ORD {trk.CurrentOrder:D2}/{trk.TotalOrders:D2} · PAT {trk.CurrentPattern:D2} · {trk.Bpm:F0} BPM · SPD {trk.Speed} · {trk.ChannelCount} CH · {FormatTrackerInterp(AppSettings.TrackerInterpolation.Value)}]";
        WindowHostBridge.CopyTextToClipboard?.Invoke(summary);
        ShowToast(Strings.ToastTrackerTechCopied);
    }

    void CopyTrackerPatternAscii(TrackerSnapshot? trk)
    {
        if (trk?.VisibleRows is not { Length: > 0 } rows) return;
        string title = AudioEngine.CurrentTrack?.DisplayTitle ?? trk.SongTitle;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{title} | {trk.TrackerType} | ORD {trk.CurrentOrder:D2}/{trk.TotalOrders:D2} PAT {trk.CurrentPattern:D2} | {trk.Bpm:F0} BPM SPD {trk.Speed}");
        foreach (var r in rows)
        {
            string mark = r.IsCurrent ? ">" : " ";
            sb.Append(mark).Append(r.RowNumber.ToString("X2")).Append(" | ").AppendLine(string.Join(" | ", r.Cells));
        }
        WindowHostBridge.CopyTextToClipboard?.Invoke(sb.ToString().TrimEnd());
        ShowToast(string.Format(Strings.ToastPatternCopiedFormat, rows.Length));
    }

    void CopyEqToClipboard()
    {
        string text = AudioEngine.Equalizer.ExportToString();
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast(Strings.ToastEqCopiedClipboard);
    }

    async Task PasteEqFromClipboardAsync()
    {
        if (WindowHostBridge.ReadClipboardTextAsync is null) return;
        string raw = await WindowHostBridge.ReadClipboardTextAsync();
        if (AudioEngine.Equalizer.TryImportFromString(raw))
        {
            ShowToast(Strings.ToastEqPastedClipboard);
            StateHasChanged();
        }
        else
        {
            ShowToast(Strings.ToastEqInvalidClipboard);
        }
    }

    void ResetAllEqSettings()
    {
        AudioEngine.Equalizer.Bypassed = false;
        AudioEngine.Equalizer.ApplyPreset("Flat");
        AudioEngine.Equalizer.PreampDb = 0f;
        AudioEngine.Equalizer.Balance = 0f;
        AudioEngine.Equalizer.StereoWidth = 1.0f;
        AudioEngine.Equalizer.SaveToSettings();
        ShowToast(Strings.ToastEqAllReset);
    }
    #endregion
}
