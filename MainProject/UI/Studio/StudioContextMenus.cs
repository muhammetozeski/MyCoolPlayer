using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Studio;

/// <summary>
/// Builds every studio context menu across window headers, toolbar zones, Player deck, visualizer,
/// seek bar, volume, tracks, playlists, columns, search operators, tracker, equalizer, and bookmarks,
/// dispatching through <see cref="StudioContextMenuService"/>.
/// </summary>
public static class StudioContextMenus
{
    const bool IsLogEnabled = true;

    #region Header, Visualizer & Toolbar Menus
    /// <summary>Opens the window header context menu for <paramref name="targetPanelId"/>.</summary>
    public static void OpenHeaderContextMenu(MouseEventArgs e, string? targetPanelId = null)
    {
        string panelId = targetPanelId ?? LayoutService.PanelPlayer;
        bool isMain = string.Equals(panelId, LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase);
        List<StudioMenuItem> items =
        [
            StudioMenuItem.Section(Strings.TabWindowsProfiles),
            StudioMenuItem.Cmd(Strings.MenuPlaylistsItem, static () => StudioStageController.ToggleWindow(LayoutService.PanelPlaylists), isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelPlaylists), actionId: "toggle-playlists"),
            StudioMenuItem.Cmd(Strings.MenuTracksItem, static () => StudioStageController.ToggleWindow(LayoutService.PanelTracks), isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelTracks), actionId: "toggle-tracks"),
            StudioMenuItem.Cmd("Keygen Tracker", static () => StudioStageController.ToggleWindow(LayoutService.PanelTracker), isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelTracker), actionId: "toggle-tracker"),
            StudioMenuItem.Cmd("10-Band Equalizer", static () => StudioStageController.ToggleWindow(LayoutService.PanelEq), isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelEq), actionId: "toggle-eq"),
            StudioMenuItem.Cmd(Strings.PanelCultureTitle, static () => StudioStageController.ToggleWindow(LayoutService.PanelCulture), isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelCulture), actionId: "toggle-culture"),
            StudioMenuItem.Cmd(Strings.PanelChipLabTitle, static () => StudioStageController.ToggleWindow(LayoutService.PanelChipLab), isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelChipLab), actionId: "toggle-chiplab"),
            StudioMenuItem.CmdAsync(AppSettings.VisualizerOverlayVisible.Value ? Strings.VizOverlayHide : Strings.VizOverlayShow, static () => StudioAudioController.ExecuteActionAsync("toggle-visualizer-overlay"), isChecked: AppSettings.VisualizerOverlayVisible.Value, actionId: "toggle-visualizer-overlay"),
            StudioMenuItem.CmdAsync(Strings.VizAddSlotButton, static () => StudioAudioController.ExecuteActionAsync("add-visualizer-slot"), actionId: "add-visualizer-slot"),
            StudioMenuItem.Cmd(Strings.PanelButtonFactoryTitle, static () => WindowHostBridge.TogglePanelWindow?.Invoke(LayoutService.PanelButtonFactory), isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelButtonFactory), actionId: "toggle-button-factory"),
            StudioMenuItem.Cmd(Strings.EphemeralUpNextTab, static () => { PlaylistService.ActivateUpNextPlaylist(); LayoutService.SetPanelOpen(LayoutService.PanelTracks, true); WindowHostBridge.OpenPanelWindow?.Invoke(LayoutService.PanelTracks); }, isChecked: PlaylistService.IsUpNextActive, actionId: "switch-upnext"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section(Strings.MenuSleepTimerSection),
            StudioMenuItem.Cmd(Strings.MenuStopWhenTrackEnds, static () => { AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack; StudioStageController.ShowToast(AudioEngine.StopAfterCurrentTrack ? Strings.ToastStopAfterEnabled : Strings.ToastCanceledShort); }, isChecked: AudioEngine.StopAfterCurrentTrack, actionId: "stop-after"),
            StudioMenuItem.Cmd(Strings.MenuMinutes15, static () => StudioAudioController.SetSleepTimer(15), actionId: "sleep:15"),
            StudioMenuItem.Cmd(Strings.MenuMinutes30, static () => StudioAudioController.SetSleepTimer(30), actionId: "sleep:30"),
            StudioMenuItem.Cmd(Strings.MenuMinutes60, static () => StudioAudioController.SetSleepTimer(60), actionId: "sleep:60"),
            StudioMenuItem.Cmd(Strings.MenuCancelTimer, static () => StudioAudioController.SetSleepTimer(null), disabled: AudioEngine.SleepTimerRemaining is null, actionId: "sleep:off"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuKeepAlwaysOnTop, StudioStageController.ToggleAlwaysOnTop, isChecked: StudioStageController.IsAlwaysOnTop, actionId: "always-top"),
            StudioMenuItem.Cmd(Strings.HideToTrayLabel, static () => WindowHostBridge.HideToTray?.Invoke(), actionId: "hide-to-tray"),
            StudioMenuItem.Cmd(Strings.MenuCommandPalette, StudioHotkeyController.OpenCommandPalette, "Ctrl+K", actionId: "command-palette"),
            StudioMenuItem.Cmd(Strings.MenuPlaybackHistory, StudioStageController.OpenHistoryWindow, "Ctrl+H", actionId: "history"),
            StudioMenuItem.Cmd(Strings.LibraryOverviewTitle, StudioStageController.OpenLibraryOverviewModal, actionId: "library-stats"),
            StudioMenuItem.Cmd(Strings.MenuKeyboardShortcuts, StudioStageController.OpenShortcutsWindow, "F1", actionId: "shortcuts"),
            StudioMenuItem.Cmd(Strings.PaletteShadeTitle, StudioStageController.TogglePlayerShadeMode, Strings.ShortcutDoubleClick, isChecked: WindowHostBridge.IsPlayerShadeMode, actionId: "shade-mode"),
            StudioMenuItem.Cmd(Strings.ArrangeWindows, StudioStageController.ArrangeWindows, actionId: "arrange-windows"),
            StudioMenuItem.Cmd(Strings.PaletteCustomizeTitle, StudioStageController.ToggleCustomizeMode, isChecked: LayoutService.CustomizeMode, actionId: "toggle-customize"),
            StudioMenuItem.Cmd(Strings.OpenSettings, static () => StudioStageController.ToggleWindow(LayoutService.PanelSettings), actionId: "settings"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(isMain ? Strings.MenuQuitApplication : Strings.MenuHideThisWindow, () => StudioStageController.ClosePanelWindow(panelId), danger: isMain, actionId: isMain ? "close-app" : $"panel-close:{panelId}")
        ];
        StudioContextMenuService.Open(e, StudioStageController.GetPanelTitle(panelId), items);
    }

    /// <summary>Opens the Player visualizer mode and display options context menu.</summary>
    public static void OpenVisualizerContextMenu(MouseEventArgs e)
    {
        List<StudioMenuItem> items =
        [
            StudioMenuItem.CmdAsync(AppSettings.VisualizerOverlayVisible.Value ? Strings.VizOverlayHide : Strings.VizOverlayShow, static () => StudioAudioController.ExecuteActionAsync("toggle-visualizer-overlay"), isChecked: AppSettings.VisualizerOverlayVisible.Value, actionId: "toggle-visualizer-overlay"),
            StudioMenuItem.CmdAsync(Strings.VizAddSlotButton, static () => StudioAudioController.ExecuteActionAsync("add-visualizer-slot"), actionId: "add-visualizer-slot")
        ];
        if (HasMultipleVisualizerSlots())
        {
            items.Add(StudioMenuItem.CmdAsync(Strings.VizLayoutColumns, static () => StudioAudioController.ExecuteActionAsync("viz-layout:columns"), actionId: "viz-layout:columns"));
            items.Add(StudioMenuItem.CmdAsync(Strings.VizLayoutRows, static () => StudioAudioController.ExecuteActionAsync("viz-layout:rows"), actionId: "viz-layout:rows"));
            items.Add(StudioMenuItem.CmdAsync(Strings.VizLayoutPip, static () => StudioAudioController.ExecuteActionAsync("viz-layout:pip"), actionId: "viz-layout:pip"));
            items.Add(StudioMenuItem.CmdAsync(Strings.VizResetSlotsButton, static () => StudioAudioController.ExecuteActionAsync("reset-visualizer-slots"), actionId: "reset-visualizer-slots"));
        }
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Section(Strings.MenuVisualizerModeSection));
        foreach (var vm in StudioAudioController.VisualizerModes)
        {
            string id = vm.Id;
            items.Add(StudioMenuItem.CmdAsync(vm.Label(), () => StudioAudioController.SelectVisualizerModeAsync(id), isChecked: StudioAudioController.SelectedVisualizerMode == id, actionId: $"viz-mode:{id}"));
        }

        if (string.Equals(StudioAudioController.SelectedVisualizerMode, "phase-attractor", StringComparison.OrdinalIgnoreCase))
        {
            items.Add(StudioMenuItem.Sep());
            items.Add(StudioMenuItem.Section(Strings.VizPhaseAttractor));
            foreach (var variant in StudioAudioController.ChipLabPhaseVariants)
            {
                string variantId = variant.Id;
                items.Add(StudioMenuItem.Cmd(variant.Label(), () => StudioAudioController.SelectPlayerPhaseVariant(variantId), isChecked: StudioAudioController.PlayerPhaseVariant == variantId, actionId: $"phase-var:{variantId}"));
            }
        }

        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Cmd($"{Strings.Sensitivity}: {StudioAudioController.VisualizerSensitivity:F2}x → {Strings.MenuResetSensitivity165}", StudioAudioController.ResetVisualizerSensitivity, disabled: MathF.Abs(StudioAudioController.VisualizerSensitivity - 1.65f) < 0.02f, actionId: "reset-sensitivity"));
        items.Add(StudioMenuItem.Section(Strings.PlaybackSpeedLabel));
        foreach (float sp in new[] { 0.75f, 1.0f, 1.25f, 1.5f, 2.0f })
        {
            float rate = sp;
            string actId = rate == 1.0f ? "speed-reset" : $"speed:{rate.ToString(CultureInfo.InvariantCulture)}";
            items.Add(StudioMenuItem.Cmd(rate == 1.0f ? Strings.SpeedNormalLabel : $"{rate:0.##}x", () => StudioAudioController.SetPlaybackSpeed(rate), isChecked: MathF.Abs(AudioEngine.PlaybackSpeed - rate) < 0.02f, actionId: actId));
        }

        if (AudioEngine.History.Count > 0)
        {
            items.Add(StudioMenuItem.Sep());
            items.Add(StudioMenuItem.Section(Strings.MenuRecentTracksSection));
            foreach (TrackItem hist in AudioEngine.History.Take(6))
            {
                TrackItem t = hist;
                items.Add(StudioMenuItem.CmdAsync(t.DisplayTitle, () => AudioEngine.PlayTrackAsync(t), t.FormatBadge));
            }
        }

        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Section(Strings.MenuVisualizerAudioSection));
        items.Add(StudioMenuItem.CmdAsync(Strings.MenuPeakHold, StudioAudioController.ToggleVisualizerPeakHoldAsync, isChecked: AppSettings.VisualizerPeakHold.Value, actionId: "toggle-peak-hold"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuSeekWaveform, StudioAudioController.ToggleSeekWaveform, isChecked: AppSettings.ShowSeekWaveform.Value, actionId: "waveform-toggle"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuFps60Smooth, static () => StudioAudioController.SetVisualizerFps(60), isChecked: AppSettings.VisualizerFps.Value > 30, actionId: "viz-fps:60"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuFps30LowCpu, static () => StudioAudioController.SetVisualizerFps(30), isChecked: AppSettings.VisualizerFps.Value <= 30, actionId: "viz-fps:30"));
        items.Add(StudioMenuItem.CmdAsync(Strings.SettingsShowVizBarLabel, static () => StudioAudioController.ExecuteActionAsync("toggle-viz-bar"), isChecked: AppSettings.ShowVisualizerModeBar.Value, actionId: "toggle-viz-bar"));
        items.Add(StudioMenuItem.CmdAsync(Strings.SettingsCoverBackdropEnable, static () => StudioAudioController.ExecuteActionAsync("toggle-cover-backdrop"), isChecked: AppSettings.ShowCoverArtBackdrop.Value, actionId: "toggle-cover-backdrop"));
        items.Add(StudioMenuItem.Cmd(Strings.PaletteSkipSilenceTitle, StudioAudioController.ToggleSkipSilence, isChecked: AppSettings.SkipSilenceEnabled.Value, actionId: "skip-silence"));

        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Section(Strings.StageDoubleClickLabel));
        items.Add(StudioMenuItem.CmdAsync($"{Strings.StageDoubleClickLabel}: {Strings.StageActionFullscreen}", static () => StudioAudioController.ExecuteActionAsync("stage-dblclick:Fullscreen"), isChecked: string.Equals(AppSettings.StageDoubleClickAction.Value, "Fullscreen", StringComparison.OrdinalIgnoreCase), actionId: "stage-dblclick:Fullscreen"));
        items.Add(StudioMenuItem.CmdAsync($"{Strings.StageDoubleClickLabel}: {Strings.StageActionCycleViz}", static () => StudioAudioController.ExecuteActionAsync("stage-dblclick:CycleVisualizer"), isChecked: string.Equals(AppSettings.StageDoubleClickAction.Value, "CycleVisualizer", StringComparison.OrdinalIgnoreCase), actionId: "stage-dblclick:CycleVisualizer"));
        items.Add(StudioMenuItem.CmdAsync($"{Strings.StageDoubleClickLabel}: {Strings.StageActionNone}", static () => StudioAudioController.ExecuteActionAsync("stage-dblclick:None"), isChecked: string.Equals(AppSettings.StageDoubleClickAction.Value, "None", StringComparison.OrdinalIgnoreCase), actionId: "stage-dblclick:None"));

        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Cmd(Strings.PaletteTrackerWinTitle, static () => StudioStageController.ToggleWindow(LayoutService.PanelTracker), isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelTracker), actionId: "toggle-tracker"));
        items.Add(StudioMenuItem.Cmd(Strings.PaletteEqWinTitle, static () => StudioStageController.ToggleWindow(LayoutService.PanelEq), isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelEq), actionId: "toggle-eq"));
        items.Add(StudioMenuItem.Cmd(Strings.PanelCultureTitle, static () => StudioStageController.ToggleWindow(LayoutService.PanelCulture), isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelCulture), actionId: "toggle-culture"));
        items.Add(StudioMenuItem.Cmd(Strings.PanelChipLabTitle, static () => StudioStageController.ToggleWindow(LayoutService.PanelChipLab), isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelChipLab), actionId: "toggle-chiplab"));
        StudioContextMenuService.Open(e, Strings.MenuPlayerVisualizerHeader, items);
    }

    /// <summary>Opens the context menu for a customizable toolbar button.</summary>
    public static void OpenButtonContextMenu(MouseEventArgs e, string zoneId, ToolbarButtonItem btn, ButtonActionSpec spec)
    {
        string btnLabel = LocManager.Current == "tr" ? spec.LabelTr : spec.LabelEn;
        List<StudioMenuItem> items = [];

        if (btn.ActionId == "stop")
        {
            items.Add(StudioMenuItem.Cmd(Strings.MenuStopAfterCurrent, static () => { AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack; StudioStageController.ShowToast(AudioEngine.StopAfterCurrentTrack ? Strings.ToastStopAfterEnabled : Strings.ToastStopAfterCanceled); }, isChecked: AudioEngine.StopAfterCurrentTrack, actionId: "stop-after"));
            items.Add(StudioMenuItem.Cmd(Strings.MenuSleepTimer15Min, static () => StudioAudioController.SetSleepTimer(15), actionId: "sleep:15"));
            items.Add(StudioMenuItem.Cmd(Strings.MenuSleepTimer30Min, static () => StudioAudioController.SetSleepTimer(30), actionId: "sleep:30"));
            items.Add(StudioMenuItem.Cmd(Strings.MenuSleepTimerCancel, static () => StudioAudioController.SetSleepTimer(null), disabled: AudioEngine.SleepTimerRemaining is null, actionId: "sleep:off"));
            items.Add(StudioMenuItem.Sep());
        }
        else if (btn.ActionId == "ab-loop")
        {
            items.Add(StudioMenuItem.Cmd(Strings.PaletteQuickAb5Title, static () => { AudioEngine.SetQuickAbLoop(5); StudioStageController.ShowToast(string.Format(Strings.ToastQuickAbSetFormat, 5)); }, disabled: !AudioEngine.CanSeek, actionId: "ab-quick:5"));
            items.Add(StudioMenuItem.Cmd(Strings.PaletteQuickAb10Title, static () => { AudioEngine.SetQuickAbLoop(10); StudioStageController.ShowToast(string.Format(Strings.ToastQuickAbSetFormat, 10)); }, disabled: !AudioEngine.CanSeek, actionId: "ab-quick:10"));
            items.Add(StudioMenuItem.Cmd(Strings.MenuClearAbLoop, static () => { AudioEngine.ClearAbLoop(); StudioStageController.ShowToast(Strings.ToastAbLoopCleared); }, "\\", danger: true, disabled: AudioEngine.LoopA is null && AudioEngine.LoopB is null, actionId: "ab-clear"));
            items.Add(StudioMenuItem.Sep());
        }
        else if (btn.ActionId == "play")
        {
            items.Add(StudioMenuItem.Cmd(Strings.MenuRewindZero, static () => { AudioEngine.Seek(TimeSpan.Zero); StudioStageController.ShowToast(Strings.ToastRewoundZero); }, "0", disabled: !AudioEngine.CanSeek, actionId: "restart-track"));
            items.Add(StudioMenuItem.Cmd(Strings.MenuResetSpeed10, static () => StudioAudioController.SetPlaybackSpeed(1.0f), disabled: MathF.Abs(AudioEngine.PlaybackSpeed - 1.0f) < 0.01f, actionId: "speed-reset"));
            items.Add(StudioMenuItem.Sep());
        }
        else if (btn.ActionId == "repeat")
        {
            items.Add(StudioMenuItem.Cmd(Strings.MenuRepeatOffItem, static () => { AudioEngine.Repeat = RepeatMode.Off; StudioStageController.ShowToast(Strings.RepeatOff); }, isChecked: AudioEngine.Repeat == RepeatMode.Off));
            items.Add(StudioMenuItem.Cmd(Strings.MenuRepeatAllItem, static () => { AudioEngine.Repeat = RepeatMode.All; StudioStageController.ShowToast(Strings.RepeatAll); }, isChecked: AudioEngine.Repeat == RepeatMode.All));
            items.Add(StudioMenuItem.Cmd(Strings.MenuRepeatOneItem, static () => { AudioEngine.Repeat = RepeatMode.One; StudioStageController.ShowToast(Strings.RepeatOne); }, isChecked: AudioEngine.Repeat == RepeatMode.One));
            items.Add(StudioMenuItem.Sep());
        }
        else if (btn.ActionId == "shuffle")
        {
            items.Add(StudioMenuItem.Cmd(AudioEngine.Shuffle ? Strings.MenuDisableShuffle : Strings.MenuEnableShuffle, static () => { AudioEngine.ToggleShuffle(); StudioStageController.ShowToast(AudioEngine.Shuffle ? Strings.ToastShuffleOn : Strings.ToastShuffleOff); }, isChecked: AudioEngine.Shuffle, actionId: "shuffle"));
            items.Add(StudioMenuItem.CmdAsync(Strings.MenuPlayRandomInActive, StudioPlaylistController.PlayRandomInActivePlaylistAsync, "Shift+R", actionId: "random-active"));
            items.Add(StudioMenuItem.CmdAsync(Strings.MenuDiscoverRandom, StudioPlaylistController.PlayRandomDiscoveryAsync, "R", actionId: "random-jump"));
            items.Add(StudioMenuItem.Sep());
        }
        else if (btn.ActionId == "next")
        {
            var upcoming = AudioEngine.PeekUpcomingTracks(6);
            if (upcoming.Count > 0)
            {
                items.Add(StudioMenuItem.Section(Strings.MenuJumpUpcomingSection));
                for (int ui = 0; ui < upcoming.Count; ui++)
                {
                    var u = upcoming[ui];
                    string prefix = u.UpNextIndex >= 0 ? $"Q{u.UpNextIndex + 1}." : $"{ui + 1}.";
                    items.Add(StudioMenuItem.CmdAsync($"{prefix} {u.Track.DisplayTitle}", () =>
                        u.UpNextIndex >= 0 ? AudioEngine.PlayFromUpNextAtAsync(u.UpNextIndex) : AudioEngine.JumpToQueueIndexAsync(u.QueueIndex), u.Track.FormatBadge));
                }
                items.Add(StudioMenuItem.Sep());
            }
        }
        else if (btn.ActionId == "prev")
        {
            List<AudioEngine.PlaybackHistoryEntry> hist = AudioEngine.HistoryEntries.Take(6).ToList();
            if (hist.Count > 0)
            {
                items.Add(StudioMenuItem.Section(Strings.MenuReturnRecentSection));
                foreach (var he in hist)
                {
                    TrackItem tr = he.Track;
                    items.Add(StudioMenuItem.CmdAsync($"{he.PlayedAt:HH:mm} · {tr.DisplayTitle}", () => AudioEngine.PlayTrackAsync(tr), tr.FormatBadge));
                }
                items.Add(StudioMenuItem.Sep());
            }
        }

        items.AddRange([
            StudioMenuItem.Cmd(Strings.MenuCloneThisButton, () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, zoneId, LayoutService.GetZoneButtons(zoneId).FindIndex(x => x.InstanceId == btn.InstanceId) + 1, copy: true); StudioStageController.ShowToast(Strings.ToastButtonCloned); }),
            StudioMenuItem.Cmd(Strings.MenuMoveLeft, () => LayoutService.StepButton(zoneId, btn.InstanceId, -1)),
            StudioMenuItem.Cmd(Strings.MenuMoveRight, () => LayoutService.StepButton(zoneId, btn.InstanceId, +1)),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section(Strings.MenuCloneToZoneSection),
            StudioMenuItem.Cmd(Strings.MenuZonePlayerTransport, () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, LayoutService.ZoneTransport, 999, copy: true); StudioStageController.ShowToast(Strings.ToastClonedToPlayer); }),
            StudioMenuItem.Cmd(Strings.MenuZonePlaylistsBar, () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, LayoutService.ZonePlaylistBar, 999, copy: true); StudioStageController.ShowToast(Strings.ToastClonedToPlaylists); }),
            StudioMenuItem.Cmd(Strings.MenuZoneTracksBar, () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, LayoutService.ZoneTracksBar, 999, copy: true); StudioStageController.ShowToast(Strings.ToastClonedToTracks); }),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuRemoveFromZone, () => DestructiveActionGuard.RequestConfirmed(
                Strings.ConfirmRemoveButtonTitle,
                string.Format(Strings.ConfirmRemoveButtonMessageFormat, btnLabel),
                () =>
                {
                    LayoutService.RemoveButton(zoneId, btn.InstanceId);
                    StudioStageController.ShowToast(Strings.ToastButtonRemoved);
                }), danger: true),
            StudioMenuItem.Cmd(Strings.MenuResetToolbarDefault, StudioStageController.ResetToolbarZones, actionId: "reset-buttons")
        ]);
        StudioContextMenuService.Open(e, btnLabel, items);
    }

    /// <summary>Opens quick history, upcoming queue, or sleep menu on Shade Mode transport buttons.</summary>
    public static void OpenShadeTransportMenu(MouseEventArgs e, string which)
    {
        List<StudioMenuItem> items = [];
        string hdr = which switch { "prev" => Strings.MenuRecentTracksSection, "next" => Strings.MenuUpcomingHeader, _ => Strings.MenuPlaybackSleepHeader };
        if (which == "prev")
        {
            List<AudioEngine.PlaybackHistoryEntry> hist = AudioEngine.HistoryEntries.Take(6).ToList();
            if (hist.Count > 0)
            {
                items.Add(StudioMenuItem.Section(Strings.MenuReturnRecentSection));
                foreach (var he in hist)
                {
                    TrackItem tr = he.Track;
                    items.Add(StudioMenuItem.CmdAsync($"{he.PlayedAt:HH:mm} · {tr.DisplayTitle}", () => AudioEngine.PlayTrackAsync(tr), tr.FormatBadge));
                }
                items.Add(StudioMenuItem.Sep());
            }
            items.Add(StudioMenuItem.Cmd(Strings.MenuOpenSessionHistory, StudioStageController.OpenHistoryWindow, "Ctrl+H", actionId: "history"));
        }
        else if (which == "next")
        {
            var upcoming = AudioEngine.PeekUpcomingTracks(6);
            if (upcoming.Count > 0)
            {
                items.Add(StudioMenuItem.Section(Strings.MenuJumpUpcomingSection));
                for (int ui = 0; ui < upcoming.Count; ui++)
                {
                    var u = upcoming[ui];
                    string prefix = u.UpNextIndex >= 0 ? $"Q{u.UpNextIndex + 1}." : $"{ui + 1}.";
                    items.Add(StudioMenuItem.CmdAsync($"{prefix} {u.Track.DisplayTitle}", () =>
                        u.UpNextIndex >= 0 ? AudioEngine.PlayFromUpNextAtAsync(u.UpNextIndex) : AudioEngine.JumpToQueueIndexAsync(u.QueueIndex), u.Track.FormatBadge));
                }
                items.Add(StudioMenuItem.Sep());
            }
            items.Add(StudioMenuItem.Cmd(Strings.MenuManageUpNextQueue, static () => { PlaylistService.ActivateUpNextPlaylist(); LayoutService.SetPanelOpen(LayoutService.PanelTracks, true); WindowHostBridge.OpenPanelWindow?.Invoke(LayoutService.PanelTracks); }, "Shift+Q", actionId: "switch-upnext"));
        }
        else
        {
            items.Add(StudioMenuItem.Cmd(Strings.Stop, StudioAudioController.StopPlayback, actionId: "stop"));
            items.Add(StudioMenuItem.Cmd(Strings.MenuStopAfterCurrent, static () => { AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack; StudioStageController.ShowToast(AudioEngine.StopAfterCurrentTrack ? Strings.ToastStopAfterEnabled : Strings.ToastStopAfterCanceled); }, isChecked: AudioEngine.StopAfterCurrentTrack, actionId: "stop-after"));
            items.Add(StudioMenuItem.Cmd(Strings.MenuRewindZero, static () => { AudioEngine.Seek(TimeSpan.Zero); StudioStageController.ShowToast(Strings.ToastRewoundZero); }, "0", disabled: !AudioEngine.CanSeek, actionId: "restart-track"));
            items.Add(StudioMenuItem.Sep());
            items.Add(StudioMenuItem.Cmd(Strings.MenuSleepTimer15Min, static () => StudioAudioController.SetSleepTimer(15), actionId: "sleep:15"));
            items.Add(StudioMenuItem.Cmd(Strings.MenuSleepTimer30Min, static () => StudioAudioController.SetSleepTimer(30), actionId: "sleep:30"));
            items.Add(StudioMenuItem.Cmd(Strings.MenuSleepTimerCancel, static () => StudioAudioController.SetSleepTimer(null), disabled: AudioEngine.SleepTimerRemaining is null, actionId: "sleep:off"));
        }
        StudioContextMenuService.Open(e, hdr, items);
    }

    /// <summary>Opens the toolbar zone context menu allowing users to add actions or reset zones.</summary>
    public static void OpenZoneContextMenu(MouseEventArgs e, string zoneId)
    {
        List<StudioMenuItem> items = [StudioMenuItem.Section(Strings.MenuAddButtonHereSection)];
        foreach (ButtonActionSpec spec in LayoutService.Actions.Values)
        {
            string actId = spec.ActionId;
            string lbl = LocManager.Current == "tr" ? spec.LabelTr : spec.LabelEn;
            items.Add(StudioMenuItem.Cmd($"+ {lbl}", () => { LayoutService.AddButton(zoneId, actId); StudioStageController.ShowToast(string.Format(Strings.ToastButtonAddedFormat, lbl)); }));
        }
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Section(Strings.TabWindowsProfiles));
        items.Add(StudioMenuItem.CmdAsync(AppSettings.VisualizerOverlayVisible.Value ? Strings.VizOverlayHide : Strings.VizOverlayShow, static () => StudioAudioController.ExecuteActionAsync("toggle-visualizer-overlay"), isChecked: AppSettings.VisualizerOverlayVisible.Value, actionId: "toggle-visualizer-overlay"));
        items.Add(StudioMenuItem.CmdAsync(Strings.VizAddSlotButton, static () => StudioAudioController.ExecuteActionAsync("add-visualizer-slot"), actionId: "add-visualizer-slot"));
        items.Add(StudioMenuItem.Cmd(Strings.PanelButtonFactoryTitle, static () => WindowHostBridge.TogglePanelWindow?.Invoke(LayoutService.PanelButtonFactory), isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelButtonFactory), actionId: "toggle-button-factory"));
        items.Add(StudioMenuItem.Cmd(Strings.EqTabEnhancer, static () => { AudioEngine.Enhancer.CyclePreset(1); StudioStageController.ShowToast($"{Strings.EqTabEnhancer}: {AudioEngine.Enhancer.ActivePreset}"); }, isChecked: AudioEngine.Enhancer.Enabled, actionId: "audio-dsp-cycle"));
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Cmd(Strings.PaletteCustomizeTitle, StudioStageController.ToggleCustomizeMode, isChecked: LayoutService.CustomizeMode, actionId: "toggle-customize"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuResetToolbarDefault, StudioStageController.ResetToolbarZones, actionId: "reset-buttons"));
        StudioContextMenuService.Open(e, Strings.MenuToolbarHeader, items);
    }
    #endregion

    #region Speed, Volume, Time, Seek, Subsong & Queue Menus
    /// <summary>Opens the playback speed preset, pitch preservation, and musical pitch context menu.</summary>
    public static void OpenSpeedContextMenu(MouseEventArgs e)
    {
        List<StudioMenuItem> items = [StudioMenuItem.Section(Strings.PlaybackSpeedLabel)];
        foreach (float sp in new[] { 0.5f, 0.75f, 0.9f, 1.0f, 1.15f, 1.25f, 1.5f, 2.0f })
        {
            float rate = sp;
            string actId = rate == 1.0f ? "speed-reset" : $"speed:{rate.ToString(CultureInfo.InvariantCulture)}";
            items.Add(StudioMenuItem.Cmd(rate == 1.0f ? Strings.SpeedNormalLabel : $"{rate:0.##}x", () => StudioAudioController.SetPlaybackSpeed(rate),
                isChecked: MathF.Abs(AudioEngine.PlaybackSpeed - rate) < 0.02f, actionId: actId));
        }

        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Cmd(
            Strings.PreservePitchLabel,
            static () =>
            {
                AudioEngine.PreservePitchOnSpeed = !AudioEngine.PreservePitchOnSpeed;
                ApplicationServices.ScheduleSaveSettings();
                StudioStageController.ShowToast(AudioEngine.PreservePitchOnSpeed ? Strings.ToastPreservePitchOn : Strings.ToastPreservePitchOff);
            },
            isChecked: AudioEngine.PreservePitchOnSpeed,
            actionId: "toggle-preserve-pitch"));

        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Section(Strings.PitchSemitonesLabel));
        foreach (float st in new[] { -2f, -1f, 0f, 1f, 2f })
        {
            float semitones = st;
            string lbl = semitones == 0f ? "0 st (Normal)" : $"{semitones:+0;-0;0} st";
            string actId = semitones == 0f ? "pitch-reset" : $"pitch:{semitones.ToString(CultureInfo.InvariantCulture)}";
            items.Add(StudioMenuItem.Cmd(
                lbl,
                () =>
                {
                    AudioEngine.PitchSemitones = semitones;
                    ApplicationServices.ScheduleSaveSettings();
                    StudioStageController.ShowToast(string.Format(Strings.ToastPitchSemitonesFormat, semitones.ToString("+0;-0;0", CultureInfo.InvariantCulture)));
                },
                isChecked: MathF.Abs(AudioEngine.PitchSemitones - semitones) < 0.05f,
                actionId: actId));
        }

        StudioContextMenuService.Open(e, Strings.PlaybackSpeedLabel, items);
    }

    static bool HasMultipleVisualizerSlots()
    {
        string raw = AppSettings.VisualizerSlotsJson.Value;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(raw);
            return doc.RootElement.ValueKind == JsonValueKind.Array && doc.RootElement.GetArrayLength() > 1;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Opens the master volume preset, DIM, and mute context menu.</summary>
    public static void OpenVolumeContextMenu(MouseEventArgs e)
    {
        static void SetVol(float v)
        {
            AudioEngine.IsMuted = false;
            AudioEngine.Volume = v;
            ApplicationServices.SaveSettings();
            StudioStageController.ShowToast(string.Format(Strings.ToastVolumePctFormat, (int)Math.Round(v * 100)));
        }
        int curPct = (int)Math.Round(AudioEngine.Volume * 100);
        List<StudioMenuItem> items =
        [
            StudioMenuItem.Section(Strings.MenuQuickVolumeSection),
            StudioMenuItem.Cmd("25%", static () => SetVol(0.25f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 25) <= 1, actionId: "vol:25"),
            StudioMenuItem.Cmd("50%", static () => SetVol(0.50f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 50) <= 1, actionId: "vol:50"),
            StudioMenuItem.Cmd("75%", static () => SetVol(0.75f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 75) <= 1, actionId: "vol:75"),
            StudioMenuItem.Cmd(Strings.MenuVol85Default, static () => SetVol(0.85f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 85) <= 1, actionId: "vol:85"),
            StudioMenuItem.Cmd(Strings.MenuVol100Natural, static () => SetVol(1.00f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 100) <= 1, actionId: "vol:100"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuVol125Boost, static () => SetVol(1.25f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 125) <= 1, actionId: "vol:125"),
            StudioMenuItem.Cmd(Strings.MenuVol150Max, static () => SetVol(1.50f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 150) <= 1, actionId: "vol:150"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(AudioEngine.IsDimmed ? Strings.MenuDimOffRestore : Strings.MenuDimOnAttenuate, StudioAudioController.ToggleDim, "Shift+M", isChecked: AudioEngine.IsDimmed, actionId: "dim"),
            StudioMenuItem.Cmd(AudioEngine.IsMuted ? Strings.MenuUnmuteAudio : Strings.MenuMuteAudio, StudioAudioController.ToggleMute, "M", isChecked: AudioEngine.IsMuted, actionId: "mute")
        ];
        StudioContextMenuService.Open(e, Strings.MenuVolumeHeader, items);
    }

    /// <summary>Opens the right-clock duration/remaining display context menu.</summary>
    public static void OpenRightTimeContextMenu(MouseEventArgs e)
    {
        TrackItem? cur = AudioEngine.CurrentTrack;
        TimeSpan pos = AudioEngine.Position;
        TimeSpan dur = AudioEngine.Duration;
        TimeSpan rem = dur > pos ? dur - pos : TimeSpan.Zero;
        List<StudioMenuItem> items =
        [
            StudioMenuItem.Cmd(Strings.MenuShowTotalDuration, static () => { if (AppSettings.ShowRemainingTime.Value) StudioAudioController.ToggleRemainingTimeDisplay(); }, isChecked: !AppSettings.ShowRemainingTime.Value, actionId: "toggle-remaining-time"),
            StudioMenuItem.Cmd(Strings.MenuShowRemainingDuration, static () => { if (!AppSettings.ShowRemainingTime.Value) StudioAudioController.ToggleRemainingTimeDisplay(); }, isChecked: AppSettings.ShowRemainingTime.Value, actionId: "toggle-remaining-time"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuCopyPositionDuration, () =>
            {
                if (cur is null) return;
                WindowHostBridge.CopyTextToClipboard?.Invoke($"{cur.DisplayTitle} · {TrackItem.FormatTime(pos)} / {TrackItem.FormatTime(dur)}");
                StudioStageController.ShowToast(Strings.ToastPositionDurationCopied);
            }, disabled: cur is null, actionId: "copy-timestamp"),
            StudioMenuItem.Cmd(Strings.MenuCopyRemainingTime, () =>
            {
                if (cur is null) return;
                WindowHostBridge.CopyTextToClipboard?.Invoke(string.Format(Strings.RemainingClipTextFormat, cur.DisplayTitle, TrackItem.FormatTime(rem)));
                StudioStageController.ShowToast(Strings.ToastRemainingTimeCopied);
            }, disabled: cur is null || dur <= TimeSpan.Zero),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuJumpOutro10, static () => StudioAudioController.SeekToOutro(10), disabled: !AudioEngine.CanSeek || dur.TotalSeconds <= 11, actionId: "seek-outro"),
            StudioMenuItem.Cmd(Strings.MenuStopAfterCurrent, StudioAudioController.ToggleStopAfterCurrentTrack, "Alt+S", isChecked: AudioEngine.StopAfterCurrentTrack, actionId: "stop-after")
        ];
        StudioContextMenuService.Open(e, Strings.MenuTimeDisplayHeader, items);
    }

    /// <summary>Opens the decoder metadata context menu.</summary>
    public static void OpenDecoderMetaContextMenu(MouseEventArgs e, TrackItem cur)
    {
        string loadPart = AudioEngine.LastLoadElapsedMs > 0 ? $" · {AudioEngine.LastLoadElapsedMs:F0}ms" : string.Empty;
        string techLine = $"{cur.DisplayTitle} [{cur.FormatBadge} · {FormatCatalog.GetCategoryDisplayName(cur.Category)} · {AudioEngine.ActiveDecoderName}{loadPart}]";
        List<StudioMenuItem> items =
        [
            StudioMenuItem.Cmd(Strings.PaletteTrackerWinTitle, static () => StudioStageController.ToggleWindow(LayoutService.PanelTracker), "T", isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelTracker), actionId: "toggle-tracker"),
            StudioMenuItem.Cmd(Strings.PaletteEqWinTitle, static () => StudioStageController.ToggleWindow(LayoutService.PanelEq), "X", isChecked: StudioStageController.IsWindowOpen(LayoutService.PanelEq), actionId: "toggle-eq"),
            StudioMenuItem.Sep(),
            StudioMenuItem.CmdAsync(Strings.MenuMeasureTrackLoudness, () => StudioPlaylistController.AnalyzeInspectedTrackLoudnessAsync(cur), disabled: StudioStageController.IsAnalyzingLoudness || cur.IsMissing, actionId: "measure-track-loudness"),
            StudioMenuItem.CmdAsync(Strings.MenuExportTrackWav, () => StudioPlaylistController.ExportTrackToWavAsync(cur, null, null), disabled: cur.IsMissing, actionId: "export-track-wav"),
            StudioMenuItem.Cmd(Strings.MenuTrackInfoGuid, () => StudioStageController.OpenTrackInspector(cur), "I", actionId: "track-inspector"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuCopyDecoderInfo, () =>
            {
                WindowHostBridge.CopyTextToClipboard?.Invoke(techLine);
                StudioStageController.ShowToast(Strings.ToastDecoderInfoCopied);
            })
        ];
        StudioContextMenuService.Open(e, AudioEngine.ActiveDecoderName, items);
    }

    /// <summary>Opens the active-track quick actions context menu.</summary>
    public static void OpenCurrentTrackContextMenu(MouseEventArgs e)
    {
        TrackItem? cur = AudioEngine.CurrentTrack;
        if (cur is null) { OpenHeaderContextMenu(e); return; }

        List<StudioMenuItem> items =
        [
            StudioMenuItem.Cmd(Strings.MenuTrackInfoGuid, () => StudioStageController.OpenTrackInspector(cur), "I", actionId: "track-inspector"),
            StudioMenuItem.Cmd(Strings.MenuEditTitleArtistEllipsis, () => StudioPlaylistController.StartEditTrackMetadata(cur), actionId: "edit-track-meta"),
            StudioMenuItem.Cmd(Strings.MenuEditNoteTagEllipsis, () => StudioPlaylistController.StartEditTrackNote(cur), "E", actionId: "edit-track-note"),
            StudioMenuItem.Cmd(Strings.MenuBookmarkHere, StudioPlaylistController.AddCurrentTrackBookmark, "B", disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero, actionId: "add-bookmark"),
            StudioMenuItem.Cmd(Strings.MenuNamedBookmarkEllipsis, StudioPlaylistController.OpenNamedBookmarkDialog, "Shift+B", disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero, actionId: "named-bookmark"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuPlayNextSingle, () => { AudioEngine.PlayNextInQueue(cur); StudioStageController.ShowToast(string.Format(Strings.ToastPlayNextFormat, cur.DisplayTitle)); }, actionId: "play-next-track"),
            StudioMenuItem.Cmd(Strings.MenuEnqueueAtEnd, () => { AudioEngine.EnqueueUpNext(cur); StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedFormat, cur.DisplayTitle)); }, "Q", actionId: "enqueue-track"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section(Strings.MenuPlaylistMembershipSection)
        ];
        int curQuickLimit = Math.Clamp(AppSettings.QuickPlaylistChipCount.Value, 1, 30);
        var curQuickLists = PlaylistService.GetQuickAccessPlaylists(cur, curQuickLimit, out int curHiddenPlCount);
        foreach (PlaylistDocument pl in curQuickLists)
        {
            PlaylistDocument dst = pl;
            bool inPl = PlaylistService.ContainsTrack(dst, cur);
            string? hk = pl.HotkeySlot.HasValue ? $"[{pl.HotkeySlot.Value}]" : null;
            items.Add(StudioMenuItem.Cmd(pl.Name, () => { PlaylistService.RecordPlaylistUsage(dst.Id); StudioPlaylistController.ToggleCurrentTrackInPlaylist(dst); }, hk, isChecked: inPl, actionId: $"pl-add:{dst.Id}"));
        }
        if (curHiddenPlCount > 0)
        {
            items.Add(StudioMenuItem.Section(string.Format(Strings.ContextOtherPlaylistsFormat, curHiddenPlCount)));
            foreach (PlaylistDocument pl in PlaylistService.GetRemainingPlaylists(curQuickLists, null, 40, out _))
            {
                PlaylistDocument dst = pl;
                bool inPl = PlaylistService.ContainsTrack(dst, cur);
                items.Add(StudioMenuItem.Cmd(pl.Name, () => { PlaylistService.RecordPlaylistUsage(dst.Id); StudioPlaylistController.ToggleCurrentTrackInPlaylist(dst); }, isChecked: inPl, actionId: $"pl-add:{dst.Id}"));
            }
        }
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Cmd(Strings.MenuCopyTrackName, StudioAudioController.CopyCurrentTrackTitle, actionId: "copy-track-title"));
        items.Add(StudioMenuItem.Cmd(Strings.TrackInfoOpenFolder, () => WindowHostBridge.OpenInExplorer?.Invoke(cur.FilePath), actionId: "reveal-track"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuAddAllFolderToActive, () => StudioPlaylistController.AddTrackFolderToActivePlaylist(cur), disabled: StudioStageController.ActivePlaylist is null || string.IsNullOrWhiteSpace(Path.GetDirectoryName(cur.FilePath)), actionId: "add-track-folder"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuCopyFilePath, () => { WindowHostBridge.CopyTextToClipboard?.Invoke(cur.FilePath); StudioStageController.ShowToast(Strings.ToastFilePathCopied); }, actionId: "copy-track-path"));
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.CmdAsync(Strings.MenuRemoveFromActiveAndNext, StudioPlaylistController.RemoveCurrentTrackAndPlayNextAsync, "Ctrl+Del", danger: true, disabled: StudioStageController.ActivePlaylist is null, actionId: "remove-track-active"));
        StudioContextMenuService.Open(e, cur.DisplayTitle, items);
    }

    /// <summary>Opens the seek bar, A-B loop fine-tuning, and bookmark jump menu.</summary>
    public static void OpenSeekContextMenu(MouseEventArgs e)
    {
        TrackItem? cur = AudioEngine.CurrentTrack;
        List<StudioMenuItem> items =
        [
            StudioMenuItem.Cmd(Strings.MenuBookmarkHere, StudioPlaylistController.AddCurrentTrackBookmark, "B", disabled: cur is null || !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero, actionId: "add-bookmark"),
            StudioMenuItem.Cmd(Strings.MenuNamedBookmarkEllipsis, StudioPlaylistController.OpenNamedBookmarkDialog, "Shift+B", disabled: cur is null || !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero, actionId: "named-bookmark"),
            StudioMenuItem.Cmd(Strings.MenuCycleAbLoop, static () => AudioEngine.CycleAbLoop(), disabled: !AudioEngine.CanSeek, actionId: "ab-loop"),
            StudioMenuItem.Cmd(Strings.PaletteQuickAb5Title, static () => { AudioEngine.SetQuickAbLoop(5); StudioStageController.ShowToast(AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b ? $"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}" : Strings.ToastAbLoopFailed); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(1), actionId: "ab-quick:5"),
            StudioMenuItem.Cmd(Strings.PaletteQuickAb10Title, static () => { AudioEngine.SetQuickAbLoop(10); StudioStageController.ShowToast(AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b ? $"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}" : Strings.ToastAbLoopFailed); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(1), actionId: "ab-quick:10"),
            StudioMenuItem.CmdAsync(Strings.MenuExportAbWavClip, () => StudioPlaylistController.ExportTrackToWavAsync(cur, AudioEngine.LoopA, AudioEngine.LoopB), disabled: cur is null || AudioEngine.LoopA is null || AudioEngine.LoopB is null, actionId: "ab-wav"),
            StudioMenuItem.Cmd(Strings.MenuRewindZero, static () => AudioEngine.Seek(TimeSpan.Zero), "0", disabled: !AudioEngine.CanSeek, actionId: "restart-track"),
            StudioMenuItem.Cmd(Strings.MenuSeek25Pct, static () => { AudioEngine.SeekNormalized(0.25); StudioStageController.ShowToast(string.Format(Strings.ToastSeekPctFormat, TrackItem.FormatTime(AudioEngine.Position), 25)); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero, actionId: "seek-pct:25"),
            StudioMenuItem.Cmd(Strings.MenuSeek50Mid, static () => { AudioEngine.SeekNormalized(0.50); StudioStageController.ShowToast(string.Format(Strings.ToastSeekPctFormat, TrackItem.FormatTime(AudioEngine.Position), 50)); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero, actionId: "seek-pct:50"),
            StudioMenuItem.Cmd(Strings.MenuSeek75Pct, static () => { AudioEngine.SeekNormalized(0.75); StudioStageController.ShowToast(string.Format(Strings.ToastSeekPctFormat, TrackItem.FormatTime(AudioEngine.Position), 75)); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero, actionId: "seek-pct:75"),
            StudioMenuItem.Cmd(Strings.MenuSeekRandom10To85, StudioAudioController.SeekRandomPosition, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(4), actionId: "seek-random")
        ];

        if (AudioEngine.LoopA is not null || AudioEngine.LoopB is not null)
        {
            items.Add(StudioMenuItem.Sep());
            items.Add(StudioMenuItem.Section(Strings.MenuAbFineTuneSection));
            if (AudioEngine.LoopA is not null)
            {
                items.Add(StudioMenuItem.Cmd(Strings.MenuNudgeAMinus, static () => { AudioEngine.NudgeLoopA(-0.5); if (AudioEngine.LoopA is { } a) StudioStageController.ShowToast($"A: {TrackItem.FormatTime(a)}"); }));
                items.Add(StudioMenuItem.Cmd(Strings.MenuNudgeAPlus, static () => { AudioEngine.NudgeLoopA(+0.5); if (AudioEngine.LoopA is { } a) StudioStageController.ShowToast($"A: {TrackItem.FormatTime(a)}"); }));
            }
            if (AudioEngine.LoopB is not null)
            {
                items.Add(StudioMenuItem.Cmd(Strings.MenuNudgeBMinus, static () => { AudioEngine.NudgeLoopB(-0.5); if (AudioEngine.LoopB is { } b) StudioStageController.ShowToast($"B: {TrackItem.FormatTime(b)}"); }));
                items.Add(StudioMenuItem.Cmd(Strings.MenuNudgeBPlus, static () => { AudioEngine.NudgeLoopB(+0.5); if (AudioEngine.LoopB is { } b) StudioStageController.ShowToast($"B: {TrackItem.FormatTime(b)}"); }));
                if (AudioEngine.LoopA is not null)
                {
                    items.Add(StudioMenuItem.Cmd(Strings.MenuScaleAbHalf, static () => { AudioEngine.ScaleAbLoop(0.5); if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) StudioStageController.ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}"); }, actionId: "ab-scale:0.5"));
                    items.Add(StudioMenuItem.Cmd(Strings.MenuScaleAbDouble, static () => { AudioEngine.ScaleAbLoop(2.0); if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) StudioStageController.ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}"); }, actionId: "ab-scale:2"));
                    items.Add(StudioMenuItem.Cmd(Strings.MenuShiftAbMinus2, static () => { AudioEngine.ShiftAbLoop(-2.0); if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) StudioStageController.ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}"); }, actionId: "ab-shift:-2"));
                    items.Add(StudioMenuItem.Cmd(Strings.MenuShiftAbPlus2, static () => { AudioEngine.ShiftAbLoop(+2.0); if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) StudioStageController.ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}"); }, actionId: "ab-shift:2"));
                    if (cur is not null)
                        items.Add(StudioMenuItem.Cmd(Strings.MenuSaveAbAsBookmarks, () => StudioPlaylistController.SaveAbLoopAsBookmarks(cur)));
                }
            }
            items.Add(StudioMenuItem.Cmd(Strings.MenuClearAbLoop, static () => { AudioEngine.ClearAbLoop(); StudioStageController.ShowToast(Strings.ToastAbLoopCleared); }, "\\", danger: true, actionId: "ab-clear"));
        }

        if (cur is { Bookmarks.Count: > 0 })
        {
            items.Add(StudioMenuItem.Sep());
            items.Add(StudioMenuItem.Section(Strings.MenuJumpToBookmarksSection));
            foreach (TrackCueBookmark bm in cur.Bookmarks.ToList())
            {
                double sec = bm.Seconds;
                items.Add(StudioMenuItem.Cmd($"▸ {bm.Label}", () => AudioEngine.Seek(TimeSpan.FromSeconds(sec))));
            }
            items.Add(StudioMenuItem.Sep());
            items.Add(StudioMenuItem.Section(Strings.MenuDeleteBookmarkSection));
            foreach (TrackCueBookmark bm in cur.Bookmarks.ToList())
            {
                double sec = bm.Seconds;
                string lbl = bm.Label;
                items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuDeleteNamedBookmarkFormat, lbl), () => DestructiveActionGuard.RequestConfirmed(
                    Strings.ConfirmRemoveBookmarkTitle,
                    lbl,
                    () =>
                    {
                        PlaylistService.RemoveTrackBookmark(cur, sec);
                        StudioStageController.ShowToast(string.Format(Strings.ToastBookmarkRemovedFormat, lbl));
                    }), danger: true));
            }
        }
        StudioContextMenuService.Open(e, Strings.MenuSeekBookmarksHeader, items);
    }

    /// <summary>Opens the context menu for a specific cue bookmark marker.</summary>
    public static void OpenCueBookmarkContextMenu(MouseEventArgs e, TrackItem track, TrackCueBookmark bm)
    {
        double sec = bm.Seconds;
        string lbl = bm.Label;
        TrackCueBookmark? nextBm = track.Bookmarks.OrderBy(static b => b.Seconds).FirstOrDefault(b => b.Seconds > sec + 0.3);
        string loopLabel = nextBm is not null
            ? string.Format(Strings.MenuLoopToNextBookmarkFormat, TrackItem.FormatTime(TimeSpan.FromSeconds(sec)), TrackItem.FormatTime(TimeSpan.FromSeconds(nextBm.Seconds)))
            : string.Format(Strings.MenuLoopToEndFormat, TrackItem.FormatTime(TimeSpan.FromSeconds(sec)));

        List<StudioMenuItem> items =
        [
            StudioMenuItem.CmdAsync(string.Format(Strings.MenuJumpToThisBookmarkFormat, TrackItem.FormatTime(TimeSpan.FromSeconds(sec))), () => StudioPlaylistController.PlayTrackAtBookmarkAsync(track, sec, lbl)),
            StudioMenuItem.CmdAsync(loopLabel, () => StudioPlaylistController.LoopFromBookmarkToNextAsync(track, bm)),
            StudioMenuItem.Cmd(Strings.MenuSetAsPointA, () =>
            {
                AudioEngine.SetAbPointAt(TimeSpan.FromSeconds(sec));
                StudioStageController.ShowToast(string.Format(Strings.ToastAbPointAFormat, TrackItem.FormatTime(TimeSpan.FromSeconds(sec))));
            }, disabled: AudioEngine.CurrentTrack is null || !string.Equals(AudioEngine.CurrentTrack.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase), actionId: "ab-set-a"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuEditLabelEllipsis, () => DialogWindowState.OpenNamedBookmarkDialog(track, sec, lbl)),
            StudioMenuItem.Cmd(Strings.MenuCopyTimestamp, () =>
            {
                string ts = TrackItem.FormatTime(TimeSpan.FromSeconds(sec));
                WindowHostBridge.CopyTextToClipboard?.Invoke($"{track.DisplayTitle} @ {ts} — {lbl}");
                StudioStageController.ShowToast(string.Format(Strings.ToastCopiedItemFormat, ts));
            }, actionId: "copy-timestamp"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuDeleteThisBookmark, () => DestructiveActionGuard.RequestConfirmed(
                Strings.ConfirmRemoveBookmarkTitle,
                lbl,
                () =>
                {
                    PlaylistService.RemoveTrackBookmark(track, sec);
                    StudioStageController.ShowToast(string.Format(Strings.ToastBookmarkRemovedFormat, lbl));
                }), danger: true)
        ];
        StudioContextMenuService.Open(e, $"⚑ {lbl}", items);
    }

    /// <summary>Opens the subsong jump picker menu for multi-tune formats.</summary>
    public static void OpenSubsongPickerMenu(MouseEventArgs e)
    {
        int total = AudioEngine.SubsongCount;
        if (total <= 1) return;
        List<StudioMenuItem> items = [StudioMenuItem.Section(string.Format(Strings.MenuSubsongSectionFormat, total))];
        int step = total > 32 ? (int)Math.Ceiling(total / 32.0) : 1;
        for (int i = 0; i < total; i += step)
        {
            int idx = i;
            items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuSubsongItemFormat, idx + 1), () =>
            {
                if (AudioEngine.SelectSubsong(idx))
                    StudioStageController.ShowToast(string.Format(Strings.ToastSubsongRatioFormat, idx + 1, total));
            }, isChecked: AudioEngine.CurrentSubsong == idx, actionId: $"subsong:{idx}"));
        }
        StudioContextMenuService.Open(e, Strings.MenuSubsongHeader, items);
    }

    /// <summary>Opens the Up Next queue preview and curation context menu.</summary>
    public static void OpenUpNextContextMenu(MouseEventArgs e)
    {
        List<StudioMenuItem> items = [StudioMenuItem.Section(string.Format(Strings.MenuUpNextSectionFormat, AudioEngine.UpNextQueue.Count))];
        for (int i = 0; i < AudioEngine.UpNextQueue.Count && i < 12; i++)
        {
            int idx = i;
            TrackItem t = AudioEngine.UpNextQueue[idx];
            items.Add(StudioMenuItem.CmdAsync($"{idx + 1}. {t.DisplayTitle}", () => AudioEngine.PlayFromUpNextAtAsync(idx), t.FormatBadge));
        }
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Cmd(Strings.MenuOpenQueueManager, static () => { PlaylistService.ActivateUpNextPlaylist(); LayoutService.SetPanelOpen(LayoutService.PanelTracks, true); WindowHostBridge.OpenPanelWindow?.Invoke(LayoutService.PanelTracks); }, actionId: "switch-upnext"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuShuffleQueue, static () => { AudioEngine.ShuffleUpNext(); StudioStageController.ShowToast(Strings.ToastQueueShuffled); }, disabled: AudioEngine.UpNextQueue.Count < 2, actionId: "shuffle-upnext"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuReverseQueue, static () => { AudioEngine.ReverseUpNext(); StudioStageController.ShowToast(Strings.ToastQueueReversed); }, disabled: AudioEngine.UpNextQueue.Count < 2, actionId: "reverse-upnext"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuSortByRatingDesc, static () => { AudioEngine.SortUpNext("rating"); StudioStageController.ShowToast(Strings.ToastQueueSortedByRating); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(StudioMenuItem.Cmd(Strings.MenuSortShortToLong, static () => { AudioEngine.SortUpNext("duration-asc"); StudioStageController.ShowToast(Strings.ToastQueueSortedByDuration); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(StudioMenuItem.Cmd(Strings.RemoveDuplicates, static () => { int rem = AudioEngine.DeduplicateUpNext(); StudioStageController.ShowToast(rem > 0 ? string.Format(Strings.ToastQueueDeduplicatedFormat, rem) : Strings.ToastQueueNoDuplicates); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(StudioMenuItem.Cmd(Strings.MenuCreatePlaylistFromQueue, StudioPlaylistController.CreatePlaylistFromUpNextQueue, disabled: AudioEngine.UpNextQueue.Count == 0, actionId: "save-upnext"));
        if (StudioStageController.ActivePlaylist is { } activePl)
            items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuAddQueueToActiveFormat, activePl.Name), StudioPlaylistController.AddUpNextToActivePlaylist, disabled: AudioEngine.UpNextQueue.Count == 0));
        items.Add(StudioMenuItem.Cmd(Strings.MenuCopyQueuePaths, static () => StudioPlaylistController.CopyTrackPathsToClipboard(AudioEngine.UpNextQueue.ToList()), disabled: AudioEngine.UpNextQueue.Count == 0));
        items.Add(StudioMenuItem.CmdAsync(Strings.MenuPlayNextUpNext, AudioEngine.NextAsync, disabled: AudioEngine.UpNextQueue.Count == 0, actionId: "next"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuClearQueue, static () => DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmClearUpNextTitle,
            string.Format(Strings.ConfirmClearUpNextMessageFormat, Math.Max(AudioEngine.UpNextQueue.Count, PlaylistService.UpNextPlaylist.TrackCount)),
            static () =>
            {
                PlaylistService.ClearUpNextPlaylist();
                StudioStageController.ShowToast(Strings.ToastQueueCleared);
            }), danger: true, disabled: AudioEngine.UpNextQueue.Count == 0, actionId: "clear-upnext"));
        StudioContextMenuService.Open(e, Strings.MenuUpNextHeader, items);
    }
    #endregion

    #region Playlists, Tracks, Columns, Selection & Search Menus
    /// <summary>Opens the empty-area context menu for the Playlists panel.</summary>
    public static void OpenPlaylistsEmptyContextMenu(MouseEventArgs e)
    {
        List<StudioMenuItem> items =
        [
            StudioMenuItem.Cmd(Strings.MenuCreateNewPlaylist, StudioPlaylistController.ToggleNewPlaylistBox, actionId: "new-playlist"),
            StudioMenuItem.CmdAsync(Strings.MenuOpenImportPlaylist, StudioPlaylistController.ImportExternalPlaylistAsync, actionId: "open-playlist"),
            StudioMenuItem.CmdAsync(Strings.PaletteImportFolderTitle, StudioPlaylistController.ImportPlaylistsFromFolderAsync),
            StudioMenuItem.Cmd(Strings.LibraryOverviewTitle + "...", StudioStageController.OpenLibraryOverviewModal, actionId: "library-stats"),
            StudioMenuItem.Cmd(Strings.PaletteMergeAllTitle, StudioPlaylistController.MergeAllPlaylistsFromMenu, disabled: PlaylistService.Playlists.Count < 2),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section(Strings.MenuQuickSmartPlaylistSection),
            StudioMenuItem.Cmd(Strings.MenuSmartTopRatedItem, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("top-rated"), actionId: "smart-pl:top-rated"),
            StudioMenuItem.Cmd(Strings.SmartKeygenName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("keygen"), actionId: "smart-pl:keygen"),
            StudioMenuItem.Cmd(Strings.PaletteRetroTitle, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("retro"), actionId: "smart-pl:retro"),
            StudioMenuItem.Cmd(Strings.SmartUnplayedName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("unplayed"), actionId: "smart-pl:unplayed"),
            StudioMenuItem.Cmd(Strings.SmartShortName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("short"), actionId: "smart-pl:short"),
            StudioMenuItem.Cmd(Strings.SmartLosslessName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("lossless"), actionId: "smart-pl:lossless"),
            StudioMenuItem.Cmd(Strings.SmartRecentFilesName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("recent-files"), actionId: "smart-pl:recent-files"),
            StudioMenuItem.Cmd(Strings.SmartNoArtistName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("no-artist"), actionId: "smart-pl:no-artist"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section(Strings.MenuSortPlaylistsSection),
            StudioMenuItem.Cmd(Strings.MenuSortPlHotkeyTop, static () => { PlaylistService.SortPlaylists("hotkey"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedHotkey); }, actionId: "sort-playlists:hotkey"),
            StudioMenuItem.Cmd(Strings.MenuSortPlNameAz, static () => { PlaylistService.SortPlaylists("name-asc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedAz); }, actionId: "sort-playlists:name-asc"),
            StudioMenuItem.Cmd(Strings.MenuSortPlTrackCount, static () => { PlaylistService.SortPlaylists("count-desc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedCount); }, actionId: "sort-playlists:count-desc"),
            StudioMenuItem.Cmd(Strings.MenuSortPlDuration, static () => { PlaylistService.SortPlaylists("duration-desc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedDuration); }, actionId: "sort-playlists:duration-desc"),
            StudioMenuItem.Cmd(Strings.MenuSortPlPlaysTop, static () => { PlaylistService.SortPlaylists("plays-desc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedPlays); }, actionId: "sort-playlists:plays-desc"),
            StudioMenuItem.Cmd(Strings.MenuSortPlRatedTop, static () => { PlaylistService.SortPlaylists("rated-desc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedRated); }, actionId: "sort-playlists:rated-desc"),
            StudioMenuItem.Cmd(Strings.MenuSortPlMissingTop, static () => { PlaylistService.SortPlaylists("missing-desc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedMissing); }, actionId: "sort-playlists:missing-desc"),
            StudioMenuItem.Sep(),
            StudioMenuItem.CmdAsync(Strings.PaletteRepairAllTitle, StudioPlaylistController.RepairAllPlaylistsAsync, actionId: "repair-all"),
            StudioMenuItem.Cmd(Strings.PaletteDedupAllTitle, StudioPlaylistController.DeduplicateAllPlaylists, actionId: "dedup-all"),
            StudioMenuItem.Cmd(Strings.PaletteRemoveMissingAllTitle, StudioPlaylistController.RemoveMissingAllPlaylists, actionId: "remove-missing-all"),
            StudioMenuItem.CmdAsync(Strings.MenuReportAllMissingTxt, StudioPlaylistController.ExportAllMissingReportAsync),
            StudioMenuItem.Cmd(Strings.MenuCopyAllOverviewMd, StudioPlaylistController.CopyAllPlaylistsOverviewMarkdown, disabled: PlaylistService.Playlists.Count == 0, actionId: "copy-playlist-md"),
            StudioMenuItem.CmdAsync(Strings.PaletteExportAllM3u8Title, StudioPlaylistController.ExportAllPlaylistsM3u8Async),
            StudioMenuItem.Cmd(Strings.BackupWorkspaceLabel, StudioAudioController.CreateWorkspaceBackupZip, actionId: "backup-workspace")
        ];
        StudioContextMenuService.Open(e, Strings.MenuPlaylistsItem, items);
    }

    /// <summary>Opens the empty-area context menu for the Tracks table.</summary>
    public static void OpenTracksEmptyContextMenu(MouseEventArgs e)
    {
        PlaylistDocument? pl = StudioStageController.ActivePlaylist;
        List<TrackItem> filtered = StudioStageController.FilteredTracks;
        List<StudioMenuItem> items =
        [
            StudioMenuItem.CmdAsync(Strings.MenuAddFilesEllipsis, StudioPlaylistController.AddAudioFilesAsync, actionId: "add-files"),
            StudioMenuItem.CmdAsync(Strings.MenuAddFolderEllipsis, StudioPlaylistController.AddFolderFilesAsync, actionId: "add-folder"),
            StudioMenuItem.CmdAsync(Strings.MenuPasteFilesPaths, StudioPlaylistController.PastePathsFromClipboardAsync, "Ctrl+V", actionId: "paste-paths"),
            StudioMenuItem.CmdAsync(Strings.MenuOpenPlaylistEllipsis, StudioPlaylistController.ImportExternalPlaylistAsync, actionId: "open-playlist"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section(Strings.MenuFilterByCategorySection),
            StudioMenuItem.Cmd(Strings.CategoryAll, StudioPlaylistController.ClearTrackFilters, isChecked: !StudioStageController.HasActiveTrackFilter, actionId: "filter-clear"),
            StudioMenuItem.Cmd(Strings.CategoryKeygen, static () => StudioPlaylistController.SetCategoryFilter(AudioFormatCategory.Keygen), isChecked: StudioStageController.ActiveCategoryFilter == AudioFormatCategory.Keygen, actionId: "filter-cat:Keygen"),
            StudioMenuItem.Cmd(Strings.MenuCatConsoleChip, static () => StudioPlaylistController.SetCategoryFilter(AudioFormatCategory.Console), isChecked: StudioStageController.ActiveCategoryFilter == AudioFormatCategory.Console, actionId: "filter-cat:Console"),
            StudioMenuItem.Cmd(Strings.CategoryExotic, static () => StudioPlaylistController.SetCategoryFilter(AudioFormatCategory.Exotic), isChecked: StudioStageController.ActiveCategoryFilter == AudioFormatCategory.Exotic, actionId: "filter-cat:Exotic"),
            StudioMenuItem.Cmd(Strings.MenuCatTelecom, static () => StudioPlaylistController.SetCategoryFilter(AudioFormatCategory.Telecom), isChecked: StudioStageController.ActiveCategoryFilter == AudioFormatCategory.Telecom, actionId: "filter-cat:Telecom"),
            StudioMenuItem.Cmd(Strings.MenuCatLossless, static () => StudioPlaylistController.SetCategoryFilter(AudioFormatCategory.Lossless), isChecked: StudioStageController.ActiveCategoryFilter == AudioFormatCategory.Lossless, actionId: "filter-cat:Lossless"),
            StudioMenuItem.Cmd(Strings.MenuOnlyMissingTracks, static () => StudioPlaylistController.SetMissingOnlyFilter(true), isChecked: StudioStageController.OnlyMissingFilter, actionId: "filter-missing"),
            StudioMenuItem.Cmd(Strings.MenuOnlyHighRated, static () => StudioPlaylistController.SetHighRatedOnlyFilter(true), isChecked: StudioStageController.OnlyHighRatedFilter, actionId: "filter-rated"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section(Strings.MenuSortListSection),
            StudioMenuItem.CmdAsync(Strings.MenuSortTitleAz, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "title-asc") : Task.CompletedTask, disabled: pl is null, actionId: "sort-tracks:title-asc"),
            StudioMenuItem.CmdAsync(Strings.MenuSortTitleZa, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "title-desc") : Task.CompletedTask, disabled: pl is null, actionId: "sort-tracks:title-desc"),
            StudioMenuItem.CmdAsync(Strings.MenuSortByArtist, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "artist") : Task.CompletedTask, disabled: pl is null, actionId: "sort-tracks:artist"),
            StudioMenuItem.CmdAsync(Strings.MenuSortByFormat, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "format") : Task.CompletedTask, disabled: pl is null, actionId: "sort-tracks:format"),
            StudioMenuItem.CmdAsync(Strings.MenuSortByFolder, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "folder") : Task.CompletedTask, disabled: pl is null, actionId: "sort-tracks:folder"),
            StudioMenuItem.CmdAsync(Strings.MenuSortByRatingDesc, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "rating") : Task.CompletedTask, disabled: pl is null, actionId: "sort-tracks:rating"),
            StudioMenuItem.CmdAsync(Strings.SmartMostPlayedName, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "plays") : Task.CompletedTask, disabled: pl is null, actionId: "sort-tracks:plays"),
            StudioMenuItem.CmdAsync(Strings.MenuSortByDurationDesc, () => pl is not null ? PlaylistService.SortTracksAsync(pl, "duration") : Task.CompletedTask, disabled: pl is null, actionId: "sort-tracks:duration"),
            StudioMenuItem.CmdAsync(Strings.MenuPermanentShuffle, async () => { if (pl is not null) { await PlaylistService.SortTracksAsync(pl, "shuffle"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastListShuffledUndo)); } }, disabled: pl is null, actionId: "shuffle-playlist"),
            StudioMenuItem.CmdAsync(Strings.MenuReverseOrder, async () => { if (pl is not null) { await PlaylistService.SortTracksAsync(pl, "reverse"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastListOrderReversedUndo)); } }, disabled: pl is null, actionId: "reverse-pl"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuSelectAll, () => { PlaylistService.SelectAllTracks(filtered); StudioStageController.ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, filtered.Count)); }, "Ctrl+A", disabled: filtered.Count == 0),
            StudioMenuItem.Cmd(Strings.MenuInvertSelection, () => { int n = PlaylistService.InvertTrackSelection(filtered); StudioStageController.ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, n)); }, disabled: filtered.Count == 0),
            StudioMenuItem.Cmd(string.Format(Strings.MenuEnqueueVisibleFormat, filtered.Count), () => { AudioEngine.EnqueueUpNextRange(filtered); StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedCountSimpleFormat, filtered.Count)); }, disabled: filtered.Count == 0),
            StudioMenuItem.Cmd(string.Format(Strings.MenuNewPlaylistFromFilteredFormat, filtered.Count), StudioPlaylistController.CreatePlaylistFromFilteredTracks, disabled: filtered.Count == 0 || (!StudioStageController.HasActiveTrackFilter && string.IsNullOrWhiteSpace(StudioStageController.SearchQuery))),
            StudioMenuItem.Cmd(PlaylistService.CanUndo ? string.Format(Strings.MenuUndoWithLabelFormat, PlaylistService.LastUndoLabel) : Strings.MenuUndoSimple, StudioPlaylistController.UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo, actionId: "undo-playlist"),
            StudioMenuItem.CmdAsync(Strings.MenuScanAllDurationsArtists, StudioPlaylistController.EnrichActivePlaylistMetadataAsync, disabled: pl is null, actionId: "enrich-playlist-meta"),
            StudioMenuItem.Cmd(Strings.PaletteParseArtistTitle, () => { if (pl is not null) { int c = PlaylistService.ParseArtistsFromFilenames(pl); StudioStageController.ShowToast(c > 0 ? string.Format(Strings.ToastParsedArtistCountFormat, c) : Strings.ToastParsedArtistNone); } }, disabled: pl is null, actionId: "parse-artists"),
            StudioMenuItem.CmdAsync(Strings.MenuMeasureAllLoudness, () => StudioPlaylistController.AnalyzePlaylistLoudnessFromMenuAsync(pl), disabled: pl is null || StudioStageController.IsAnalyzingLoudness, actionId: "analyze-loudness"),
            StudioMenuItem.Cmd(Strings.MenuResetTrackGains, () => { if (pl is not null) DestructiveActionGuard.RequestConfirmed(Strings.ConfirmResetValuesTitle, string.Format(Strings.ConfirmResetValuesMessageFormat, Strings.MenuResetTrackGains), () => { int c = PlaylistService.ResetPlaylistTrackGains(pl); StudioStageController.ShowToast(c > 0 ? string.Format(Strings.ToastTrackGainsResetCountFormat, c) : Strings.ToastNoCustomTrackGains); }); }, disabled: pl is null),
            StudioMenuItem.Cmd(Strings.RemoveDuplicates, StudioPlaylistController.DeduplicateActivePlaylist, disabled: pl is null, actionId: "dedup"),
            StudioMenuItem.CmdAsync(Strings.MenuRemoveMissingTracks, () => pl is not null ? DestructiveActionGuard.RunConfirmedAsync(Strings.ConfirmRemoveTrackTitle, Strings.ConfirmRemoveMissingMessage, async () => { int r = await PlaylistService.RemoveMissingTracksAsync(pl); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(r > 0 ? string.Format(Strings.ToastMissingRemovedCountFormat, r) : Strings.ToastNoMissingTracks)); }) : Task.CompletedTask, disabled: pl is null)
        ];
        List<(string Tag, int Count)> hashTags = StudioPlaylistController.ExtractTopHashTags(pl);
        if (hashTags.Count > 0)
        {
            items.Add(StudioMenuItem.Sep());
            items.Add(StudioMenuItem.Section(Strings.MenuFilterByHashtagsSection));
            foreach (var (tag, cnt) in hashTags)
            {
                string capturedTag = tag;
                items.Add(StudioMenuItem.Cmd($"{capturedTag} ({cnt})", () => StudioPlaylistController.ToggleNoteTagFilter(capturedTag), isChecked: string.Equals(StudioStageController.SearchQuery.Trim(), capturedTag, StringComparison.OrdinalIgnoreCase)));
            }
        }
        StudioContextMenuService.Open(e, pl?.Name ?? Strings.MenuTracksItem, items);
    }

    /// <summary>Opens the single- or multi-selection track context menu.</summary>
    public static void OpenTrackContextMenu(MouseEventArgs e, TrackItem track, int index)
    {
        if (!PlaylistService.IsTrackSelected(track))
            PlaylistService.SetSelectedTrack(track);

        List<TrackItem>? selected = PlaylistService.SelectedTracks.Count > 1 ? PlaylistService.SelectedTracks.ToList() : null;
        string header = selected is not null ? string.Format(Strings.HeaderSelectedTracksCountFormat, selected.Count) : track.DisplayTitle;
        PlaylistDocument? activePl = StudioStageController.ActivePlaylist;
        List<TrackItem> filtered = StudioStageController.FilteredTracks;

        List<StudioMenuItem> items =
        [
            selected is not null
                ? StudioMenuItem.CmdAsync(string.Format(Strings.MenuPlaySelectedCountFormat, selected.Count), () => StudioPlaylistController.PlaySelectedTracksNowAsync(selected), "Enter")
                : StudioMenuItem.CmdAsync(Strings.Play, () => StudioAudioController.PlayTrackFromActivePlaylistAsync(track), "Enter", actionId: "play"),
            selected is not null
                ? StudioMenuItem.Cmd(string.Format(Strings.MenuPlayNextSelectedCountFormat, selected.Count), () => { AudioEngine.PlayNextRangeInQueue(selected); StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedFrontCountFormat, selected.Count)); })
                : StudioMenuItem.Cmd(Strings.MenuPlayNextSingle, () => { AudioEngine.PlayNextInQueue(track); StudioStageController.ShowToast(string.Format(Strings.ToastPlayNextFormat, track.DisplayTitle)); }, actionId: "play-next-track"),
            selected is not null
                ? StudioMenuItem.Cmd(string.Format(Strings.MenuEnqueueSelectedCountFormat, selected.Count), () => { AudioEngine.EnqueueUpNextRange(selected); StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedCountSimpleFormat, selected.Count)); })
                : StudioMenuItem.Cmd(Strings.MenuEnqueueAtEnd, () => { AudioEngine.EnqueueUpNext(track); StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedFormat, track.DisplayTitle)); }, actionId: "enqueue-track"),
            StudioMenuItem.Cmd(Strings.MenuTrackInfoGuid, () => StudioStageController.OpenTrackInspector(track), actionId: "track-inspector"),
            StudioMenuItem.Cmd(Strings.MenuEditTitleArtistEllipsis, () => StudioPlaylistController.StartEditTrackMetadata(track), disabled: selected is not null, actionId: "edit-track-meta"),
            selected is not null
                ? StudioMenuItem.Cmd(string.Format(Strings.MenuBatchNoteSelectedFormat, selected.Count), () => StudioPlaylistController.StartBatchEditTrackNotes(selected))
                : StudioMenuItem.Cmd(Strings.MenuEditNoteTagEllipsis, () => StudioPlaylistController.StartEditTrackNote(track), actionId: "edit-track-note"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section(selected is not null ? string.Format(Strings.MenuAddSelectedToPlaylistSectionFormat, selected.Count) : Strings.MenuPlaylistMembershipSection)
        ];

        IReadOnlyList<PlaylistDocument> memberLists = PlaylistService.GetPlaylistsContaining(track);
        HashSet<string> memberIds = memberLists.Select(static p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        int quickLimit = Math.Clamp(AppSettings.QuickPlaylistChipCount.Value, 1, 30);
        var quickTargetLists = PlaylistService.GetQuickAccessPlaylists(selected is null ? track : null, quickLimit, out int hiddenPlCount);
        foreach (PlaylistDocument pl in quickTargetLists)
        {
            PlaylistDocument targetPl = pl;
            string? hk = pl.HotkeySlot.HasValue ? $"[{pl.HotkeySlot.Value}]" : null;
            if (selected is not null)
            {
                items.Add(StudioMenuItem.Cmd($"+ {pl.Name}", () =>
                {
                    PlaylistService.RecordPlaylistUsage(targetPl.Id);
                    int n = PlaylistService.AddTracks(targetPl, selected);
                    StudioStageController.ShowToast(n > 0 ? string.Format(Strings.ToastTracksAddedToPlCountFormat, n, targetPl.Name) : string.Format(Strings.ToastSelectedAlreadyInPlFormat, targetPl.Name));
                }, hk, actionId: $"pl-add:{targetPl.Id}"));
            }
            else
            {
                bool inPl = memberIds.Contains(pl.Id);
                items.Add(StudioMenuItem.Cmd(pl.Name, () =>
                {
                    PlaylistService.RecordPlaylistUsage(targetPl.Id);
                    StudioPlaylistController.ToggleSpecificTrackInPlaylist(track, targetPl);
                }, hk, isChecked: inPl, actionId: $"pl-add:{targetPl.Id}"));
            }
        }
        if (hiddenPlCount > 0)
        {
            items.Add(StudioMenuItem.Section(string.Format(Strings.ContextOtherPlaylistsFormat, hiddenPlCount)));
            foreach (PlaylistDocument pl in PlaylistService.GetRemainingPlaylists(quickTargetLists, null, 40, out _))
            {
                PlaylistDocument targetPl = pl;
                if (selected is not null)
                {
                    items.Add(StudioMenuItem.Cmd($"+ {pl.Name}", () =>
                    {
                        PlaylistService.RecordPlaylistUsage(targetPl.Id);
                        int n = PlaylistService.AddTracks(targetPl, selected);
                        StudioStageController.ShowToast(n > 0 ? string.Format(Strings.ToastTracksAddedToPlCountFormat, n, targetPl.Name) : string.Format(Strings.ToastSelectedAlreadyInPlFormat, targetPl.Name));
                    }, actionId: $"pl-add:{targetPl.Id}"));
                }
                else
                {
                    bool inPl = memberIds.Contains(pl.Id);
                    items.Add(StudioMenuItem.Cmd(pl.Name, () =>
                    {
                        PlaylistService.RecordPlaylistUsage(targetPl.Id);
                        StudioPlaylistController.ToggleSpecificTrackInPlaylist(track, targetPl);
                    }, isChecked: inPl, actionId: $"pl-add:{targetPl.Id}"));
                }
            }
        }

        if (selected is not null)
            items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuNewPlaylistFromSelectedFormat, selected.Count), StudioPlaylistController.CreatePlaylistFromSelectedTracks));

        if (activePl is not null && activePl.TrackCount > 1)
        {
            List<TrackItem> moveList = selected ?? [track];
            items.Add(StudioMenuItem.Cmd(Strings.MenuMoveToTopArrow, () => { if (PlaylistService.MoveTracksToEdge(activePl, moveList, toTop: true)) StudioStageController.ShowToast(Strings.ToastMovedToTopUndo); }));
            items.Add(StudioMenuItem.Cmd(Strings.MenuMoveToBottomArrow, () => { if (PlaylistService.MoveTracksToEdge(activePl, moveList, toTop: false)) StudioStageController.ShowToast(Strings.ToastMovedToBottomUndo); }));
        }

        List<PlaylistDocument> moveTargets = PlaylistService.Playlists.Where(p => !ReferenceEquals(p, activePl)).Take(5).ToList();
        if (activePl is not null && moveTargets.Count > 0)
        {
            items.Add(StudioMenuItem.Sep());
            items.Add(StudioMenuItem.Section(selected is not null ? string.Format(Strings.MenuMoveSelectedSectionFormat, selected.Count) : Strings.MenuMoveToAnotherPlaylistSection));
            foreach (PlaylistDocument dstPl in moveTargets)
            {
                PlaylistDocument dst = dstPl;
                items.Add(StudioMenuItem.Cmd($"↦ {dst.Name}", () => StudioPlaylistController.MoveTracksToAnotherPlaylist(selected ?? [track], index, dst)));
            }
        }

        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Section(selected is not null ? string.Format(Strings.MenuRateSelectedSectionFormat, selected.Count) : Strings.MenuRateSingleSection));
        for (int stars = 5; stars >= 1; stars--)
        {
            int s = stars;
            items.Add(StudioMenuItem.Cmd(new string('★', s) + new string('☆', 5 - s), () => StudioPlaylistController.RateTrackOrSelection(track, s), $"Ctrl+{s}", isChecked: selected is null && track.Rating == s, actionId: $"rate:{s}"));
        }
        items.Add(StudioMenuItem.Cmd(Strings.MenuClearRating, () => StudioPlaylistController.RateTrackOrSelection(track, 0), "Ctrl+0", disabled: selected is null && track.Rating == 0, actionId: "rate:0"));

        items.Add(StudioMenuItem.Sep());
        if (track.IsMissing)
            items.Add(StudioMenuItem.Cmd(Strings.MenuRepairWithGuidEllipsis, () => StudioPlaylistController.PromptRepairTrack(track)));

        items.Add(selected is not null
            ? StudioMenuItem.Cmd(string.Format(Strings.MenuCopySelectedNamesFormat, selected.Count), () => StudioPlaylistController.CopyTrackNamesToClipboard(selected))
            : StudioMenuItem.Cmd(Strings.MenuCopyTrackName, () => StudioPlaylistController.CopyTrackNamesToClipboard([track]), actionId: "copy-track-title"));
        items.Add(selected is not null
            ? StudioMenuItem.Cmd(string.Format(Strings.MenuCopySelectedPathsFormat, selected.Count), () => StudioPlaylistController.CopyTrackPathsToClipboard(selected))
            : StudioMenuItem.Cmd(Strings.MenuCopyFilePath, () => StudioPlaylistController.CopyTrackPathsToClipboard([track]), actionId: "copy-track-path"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuStampAndCopyGuid, () =>
        {
            string? g = TrackIdentityService.EnsureTrackGuid(track, writeCommentTag: !string.Equals(AudioEngine.CurrentTrack?.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(g))
            {
                string full = TrackIdentityService.FormatDelimitedGuid(g);
                WindowHostBridge.CopyTextToClipboard?.Invoke(full);
                StudioStageController.ShowToast(string.Format(Strings.ToastGuidCopiedFormat, full));
            }
        }, actionId: "copy-track-guid"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuAddSiblingFolderTracks, () => StudioPlaylistController.AddSiblingTracksFromFolder(track), actionId: "add-track-folder"));
        if (!string.IsNullOrWhiteSpace(track.FolderName))
        {
            string fld = track.FolderName;
            items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuFilterByThisFolderFormat, fld), () => { StudioStageController.SearchQuery = fld; StudioStageController.ShowToast(string.Format(Strings.ToastFolderFilterFormat, fld)); }));
            items.Add(StudioMenuItem.Cmd(Strings.MenuNewPlaylistSameFolder, () => StudioPlaylistController.CreatePlaylistFromSameFolder(track)));
        }
        if (!string.IsNullOrWhiteSpace(track.Artist))
        {
            string art = track.Artist;
            items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuFilterByThisArtistFormat, art), () => { StudioStageController.SearchQuery = art; StudioStageController.ShowToast(string.Format(Strings.ToastArtistFilterFormat, art)); }));
            items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuNewPlaylistArtistFormat, art), () => StudioPlaylistController.CreatePlaylistFromSameArtist(art)));
        }
        else if (Path.GetFileNameWithoutExtension(track.FilePath).Contains(" - ", StringComparison.Ordinal))
        {
            items.Add(StudioMenuItem.Cmd(Strings.MenuParseSingleArtist, () =>
            {
                if (PlaylistService.ParseSingleTrackArtistFromFilename(track))
                    StudioStageController.ShowToast(string.Format(Strings.ToastParsedSingleArtistFormat, track.Artist, track.DisplayTitle));
            }));
        }
        if (!string.IsNullOrWhiteSpace(track.Extension))
        {
            string ext = track.Extension;
            items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuNewPlaylistExtensionFormat, track.FormatBadge), () => StudioPlaylistController.CreatePlaylistFromSameExtension(ext)));
        }
        items.Add(selected is not null
            ? StudioMenuItem.CmdAsync(string.Format(Strings.MenuCopySelectedFilesToFolderFormat, selected.Count), () => StudioPlaylistController.CopyTracksToFolderAsync(selected))
            : StudioMenuItem.CmdAsync(Strings.MenuCopyFileToFolderEllipsis, () => StudioPlaylistController.CopyTracksToFolderAsync([track]), disabled: track.IsMissing));
        items.Add(selected is not null
            ? StudioMenuItem.CmdAsync(string.Format(Strings.MenuMeasureLoudnessSelectedFormat, selected.Count), () => StudioPlaylistController.AnalyzeTracksLoudnessAsync(selected), disabled: StudioStageController.IsAnalyzingLoudness)
            : StudioMenuItem.CmdAsync(Strings.MenuMeasureTrackLoudness, () => StudioPlaylistController.AnalyzeInspectedTrackLoudnessAsync(track), disabled: StudioStageController.IsAnalyzingLoudness || track.IsMissing, actionId: "measure-track-loudness"));
        if ((selected is not null && selected.Any(static t => MathF.Abs(t.GainDb) >= 0.1f)) || MathF.Abs(track.GainDb) >= 0.1f)
        {
            List<TrackItem> gainTargets = selected ?? [track];
            items.Add(StudioMenuItem.Cmd(selected is not null ? string.Format(Strings.MenuResetSelectedGainsFormat, selected.Count) : Strings.MenuResetSingleGain, () => DestructiveActionGuard.RequestConfirmed(
                Strings.ConfirmResetValuesTitle,
                string.Format(Strings.ConfirmResetValuesMessageFormat, selected is not null ? string.Format(Strings.MenuResetSelectedGainsFormat, selected.Count) : track.DisplayTitle),
                () =>
                {
                    foreach (TrackItem gt in gainTargets) PlaylistService.SetTrackGain(gt, 0f);
                    StudioStageController.ShowToast(gainTargets.Count == 1 ? Strings.ToastTrackGainZero : string.Format(Strings.ToastTrackGainsResetCountFormat, gainTargets.Count));
                }), danger: true));
        }
        if ((selected is not null && selected.Any(static t => t.PlayCount > 0)) || track.PlayCount > 0)
        {
            List<TrackItem> pcTargets = selected ?? [track];
            items.Add(StudioMenuItem.Cmd(selected is not null ? string.Format(Strings.MenuResetSelectedPlayCountsFormat, selected.Count) : string.Format(Strings.MenuResetSinglePlayCountFormat, track.PlayCount), () => DestructiveActionGuard.RequestConfirmed(
                Strings.ConfirmResetPlayCountTitle,
                string.Format(Strings.ConfirmResetValuesMessageFormat, selected is not null ? string.Format(Strings.MenuResetSelectedPlayCountsFormat, selected.Count) : track.DisplayTitle),
                () =>
                {
                    foreach (TrackItem pt in pcTargets) PlaylistService.ResetTrackPlayCount(pt);
                    StudioStageController.ShowToast(pcTargets.Count == 1 ? Strings.ToastPlayCountReset : string.Format(Strings.ToastPlayCountsResetCountFormat, pcTargets.Count));
                }), danger: true));
        }
        items.Add(selected is not null
            ? StudioMenuItem.CmdAsync(string.Format(Strings.MenuExportWavSelectedFormat, selected.Count), () => StudioPlaylistController.ExportTracksToWavFolderAsync(selected))
            : StudioMenuItem.CmdAsync(Strings.MenuExportTrackWav, () => StudioPlaylistController.ExportTrackToWavAsync(track, null, null), actionId: "export-track-wav"));
        if (memberLists.Count >= 2)
        {
            items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuRemoveFromAllPlaylistsFormat, memberLists.Count), () => DestructiveActionGuard.RequestConfirmed(
                Strings.ConfirmRemoveTrackTitle,
                string.Format(Strings.ConfirmRemoveTrackAllPlaylistsMessageFormat, track.DisplayTitle),
                () =>
                {
                    int n = PlaylistService.RemoveTrackFromAllPlaylists(track);
                    StudioStageController.ShowToast(n > 0 ? string.Format(Strings.ToastRemovedFromPlaylistsCountFormat, track.DisplayTitle, n) : Strings.ToastNoPlaylistsToRemoveFrom);
                }), danger: true, actionId: "remove-track-all"));
        }
        items.Add(StudioMenuItem.Cmd(Strings.TrackInfoOpenFolder, () => WindowHostBridge.OpenInExplorer?.Invoke(track.FilePath), actionId: "reveal-track"));
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Cmd(Strings.MenuSelectAll, () => { PlaylistService.SelectAllTracks(filtered); StudioStageController.ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, filtered.Count)); }, "Ctrl+A"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuInvertSelection, () => { int n = PlaylistService.InvertTrackSelection(filtered); StudioStageController.ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, n)); }));
        if (PlaylistService.SelectedTracks.Count > 1)
            items.Add(StudioMenuItem.Cmd(Strings.MenuClearSelection, static () => PlaylistService.ClearTrackSelection(), "Esc"));
        items.Add(StudioMenuItem.Cmd(PlaylistService.CanUndo ? string.Format(Strings.MenuUndoWithLabelFormat, PlaylistService.LastUndoLabel) : Strings.MenuUndoSimple, StudioPlaylistController.UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo, actionId: "undo-playlist"));
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Cmd(selected is not null ? string.Format(Strings.MenuRemoveSelectedCountFormat, selected.Count) : Strings.MenuRemoveFromList, () => StudioPlaylistController.RemoveSelectedOrSingleTracks(index), "Del", danger: true, actionId: selected is null ? "remove-track-active" : null));

        StudioContextMenuService.Open(e, header, items);
    }

    /// <summary>Opens the multi-track selection summary context menu.</summary>
    public static void OpenSelectionSummaryContextMenu(MouseEventArgs e)
    {
        List<TrackItem> selected = PlaylistService.SelectedTracks.ToList();
        if (selected.Count < 2) return;
        List<StudioMenuItem> items =
        [
            StudioMenuItem.CmdAsync(string.Format(Strings.MenuPlaySelectedCountFormat, selected.Count), () => StudioPlaylistController.PlaySelectedTracksNowAsync(selected), "Enter"),
            StudioMenuItem.Cmd(string.Format(Strings.MenuPlayNextSelectedCountFormat, selected.Count), () => { AudioEngine.PlayNextRangeInQueue(selected); StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedFrontCountFormat, selected.Count)); }),
            StudioMenuItem.Cmd(string.Format(Strings.MenuEnqueueSelectedCountFormat, selected.Count), () => { AudioEngine.EnqueueUpNextRange(selected); StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedCountSimpleFormat, selected.Count)); }),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(string.Format(Strings.MenuNewPlaylistFromSelectedFormat, selected.Count), StudioPlaylistController.CreatePlaylistFromSelectedTracks),
            StudioMenuItem.Cmd(string.Format(Strings.MenuMoveSelectedToNewPlaylistFormat, selected.Count), () => StudioPlaylistController.MoveSelectedTracksToNewPlaylist(selected)),
            StudioMenuItem.Cmd(string.Format(Strings.MenuBatchNoteSelectedFormat, selected.Count), () => StudioPlaylistController.StartBatchEditTrackNotes(selected), "E"),
            StudioMenuItem.CmdAsync(string.Format(Strings.MenuMeasureLoudnessSelectedFormat, selected.Count), () => StudioPlaylistController.AnalyzeTracksLoudnessAsync(selected), disabled: StudioStageController.IsAnalyzingLoudness),
            StudioMenuItem.CmdAsync(string.Format(Strings.MenuExportWavSelectedFormat, selected.Count), () => StudioPlaylistController.ExportTracksToWavFolderAsync(selected)),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuInvertSelection, static () => { int n = PlaylistService.InvertTrackSelection(StudioStageController.FilteredTracks); StudioStageController.ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, n)); }),
            StudioMenuItem.Cmd(Strings.MenuClearSelection, static () => PlaylistService.ClearTrackSelection(), "Esc"),
            StudioMenuItem.Cmd(string.Format(Strings.MenuRemoveSelectedCountFormat, selected.Count), static () => StudioPlaylistController.RemoveSelectedOrSingleTracks(-1), "Del", danger: true)
        ];
        StudioContextMenuService.Open(e, StudioPlaylistController.FormatSelectionSummary(), items);
    }

    /// <summary>Opens the hotkey slot 1..9 picker for a playlist row.</summary>
    public static void OpenHotkeySlotContextMenu(MouseEventArgs e, PlaylistDocument pl)
    {
        List<StudioMenuItem> items = [StudioMenuItem.Section(Strings.MenuAssignHotkeySection)];
        for (int slot = 1; slot <= 9; slot++)
        {
            int s = slot;
            PlaylistDocument? owner = PlaylistService.GetByHotkeySlot(s);
            string suffix = owner is null ? Strings.SlotEmptyWord : (ReferenceEquals(owner, pl) ? Strings.SlotCurrentWord : owner.Name);
            items.Add(StudioMenuItem.Cmd($"Slot [{s}] — {suffix}", () =>
            {
                PlaylistService.SetHotkeySlot(pl, s);
                StudioStageController.ShowToast(string.Format(Strings.ToastHotkeyAssignedFormat, pl.Name, s));
            }, $"[{s}]", isChecked: pl.HotkeySlot == s, actionId: $"pl-slot:{s}"));
        }
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Cmd(Strings.MenuRemoveHotkey, () => { PlaylistService.SetHotkeySlot(pl, null); StudioStageController.ShowToast(string.Format(Strings.ToastHotkeyRemovedFormat, pl.Name)); }, disabled: !pl.HotkeySlot.HasValue, actionId: "pl-slot:0"));
        StudioContextMenuService.Open(e, string.Format(Strings.MenuHotkeyHeaderFormat, pl.Name), items);
    }

    /// <summary>Opens the full playlist curation, set-ops, export, and repair context menu.</summary>
    public static void OpenPlaylistContextMenu(MouseEventArgs e, PlaylistDocument pl)
    {
        TrackItem[] plTracks = pl.GetTracksSnapshot();
        List<PlaylistDocument> others = PlaylistService.Playlists.Where(p => !ReferenceEquals(p, pl)).ToList();
        List<StudioMenuItem> items =
        [
            StudioMenuItem.CmdAsync(Strings.MenuPlayFromStart, () => StudioPlaylistController.PlayPlaylistFromStartAsync(pl), actionId: $"pl-play:{pl.Id}"),
            StudioMenuItem.CmdAsync(Strings.MenuShufflePlay, () => StudioPlaylistController.ShuffleAndPlayPlaylistAsync(pl), disabled: plTracks.Length == 0),
            StudioMenuItem.Cmd(Strings.MenuStatisticsEllipsis, () => StudioStageController.OpenPlaylistStatsModal(pl), actionId: "playlist-stats"),
            StudioMenuItem.Cmd(string.Format(Strings.MenuEnqueueAllCountFormat, plTracks.Length), () => { TrackItem[] snap = pl.GetTracksSnapshot(); AudioEngine.EnqueueUpNextRange(snap); StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistEnqueuedFormat, pl.Name, snap.Length)); }, disabled: plTracks.Length == 0),
            StudioMenuItem.Cmd(Strings.MenuEnqueueRandom10, () => StudioPlaylistController.EnqueueRandomFromPlaylist(pl, 10), disabled: plTracks.Length == 0),
            StudioMenuItem.Cmd(Strings.MenuCreateRandom15Mini, () =>
            {
                PlaylistDocument? sample = PlaylistCurationService.CreateRandomSamplePlaylist(pl, 15);
                if (sample is not null) { PlaylistService.SetActivePlaylist(sample); StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, sample.Name, sample.TrackCount)); }
            }, disabled: plTracks.Length < 2),
            StudioMenuItem.Cmd(Strings.MenuRenameEllipsis, () => StudioPlaylistController.StartRenamePlaylist(pl), actionId: "rename-playlist"),
            StudioMenuItem.Cmd(Strings.MenuClonePlaylist, () => { PlaylistDocument dup = PlaylistService.DuplicatePlaylist(pl); PlaylistService.SetActivePlaylist(dup); StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistClonedFormat, dup.Name)); }),
            StudioMenuItem.Cmd(Strings.MenuCloneExistingOnly, () => { PlaylistDocument? clean = PlaylistCurationService.CloneExistingTracksOnly(pl); if (clean is not null) { PlaylistService.SetActivePlaylist(clean); StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, clean.Name, clean.TrackCount)); } else StudioStageController.ShowToast(Strings.ToastNoExistingTracksFound); }, disabled: pl.MissingCount == 0),
            StudioMenuItem.Cmd(Strings.MenuCycleHotkey19, () => StudioPlaylistController.CycleHotkeySlot(pl), pl.HotkeySlot.HasValue ? $"[{pl.HotkeySlot}]" : Strings.SlotNoneWord),
            StudioMenuItem.Cmd(Strings.MenuRemoveHotkey, () => PlaylistService.SetHotkeySlot(pl, null), disabled: !pl.HotkeySlot.HasValue, actionId: "pl-slot:0"),
            StudioMenuItem.Cmd(Strings.PaletteAutoAssignHotkeysTitle, static () => { int n = PlaylistService.AutoAssignHotkeySlots(); StudioStageController.ShowToast(string.Format(Strings.ToastHotkeysAutoAssignedFormat, n)); }, actionId: "auto-assign-slots"),
            StudioMenuItem.Cmd(Strings.MenuMovePlaylistUp, () => PlaylistService.MovePlaylist(pl, -1), disabled: PlaylistService.Playlists.Count < 2),
            StudioMenuItem.Cmd(Strings.MenuMovePlaylistDown, () => PlaylistService.MovePlaylist(pl, +1), disabled: PlaylistService.Playlists.Count < 2),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section(Strings.MenuSortAndCurateSection),
            StudioMenuItem.CmdAsync(Strings.MenuSortTitleAz, () => PlaylistService.SortTracksAsync(pl, "title-asc"), actionId: "sort-tracks:title-asc"),
            StudioMenuItem.CmdAsync(Strings.MenuSortByFormat, () => PlaylistService.SortTracksAsync(pl, "format"), actionId: "sort-tracks:format"),
            StudioMenuItem.CmdAsync(Strings.MenuSortByRatingDesc, async () => { await PlaylistService.SortTracksAsync(pl, "rating"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastSortedByRatingUndo)); }, actionId: "sort-tracks:rating"),
            StudioMenuItem.CmdAsync(Strings.MenuSortPlPlaysTop, async () => { await PlaylistService.SortTracksAsync(pl, "plays"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastSortedByPlaysUndo)); }, actionId: "sort-tracks:plays"),
            StudioMenuItem.CmdAsync(Strings.MenuSortByDurationAsc, async () => { await PlaylistService.SortTracksAsync(pl, "duration-asc"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastSortedShortLongUndo)); }, actionId: "sort-tracks:duration-asc"),
            StudioMenuItem.CmdAsync(Strings.MenuSortByDurationDesc, async () => { await PlaylistService.SortTracksAsync(pl, "duration"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastSortedLongShortUndo)); }, actionId: "sort-tracks:duration"),
            StudioMenuItem.CmdAsync(Strings.MenuSortByDateDesc, async () => { await PlaylistService.SortTracksAsync(pl, "date-desc"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastSortedByDateUndo)); }, actionId: "sort-tracks:date-desc"),
            StudioMenuItem.CmdAsync(Strings.MenuSortBySizeDesc, async () => { await PlaylistService.SortTracksAsync(pl, "size-desc"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastSortedBySizeUndo)); }, actionId: "sort-tracks:size-desc"),
            StudioMenuItem.CmdAsync(Strings.MenuPermanentShuffle, async () => { await PlaylistService.SortTracksAsync(pl, "shuffle"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastListShuffledUndo)); }, actionId: "shuffle-playlist"),
            StudioMenuItem.CmdAsync(Strings.MenuReverseOrder, async () => { await PlaylistService.SortTracksAsync(pl, "reverse"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastListOrderReversedUndo)); }, actionId: "reverse-pl"),
            StudioMenuItem.CmdAsync(Strings.RemoveDuplicates, () => DestructiveActionGuard.RunConfirmedAsync(Strings.ConfirmRemoveTrackTitle, Strings.ConfirmDeduplicateMessage, async () => { int n = await PlaylistService.RemoveDuplicatesAsync(pl); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(n > 0 ? string.Format(Strings.ToastDuplicatesRemovedCountFormat, n) : Strings.ToastNoDuplicates)); }), danger: true, actionId: "dedup"),
            StudioMenuItem.Cmd(Strings.PaletteParseArtistTitle, () => { int c = PlaylistService.ParseArtistsFromFilenames(pl); StudioStageController.ShowToast(c > 0 ? string.Format(Strings.ToastParsedArtistCountFormat, c) : Strings.ToastParsedArtistNone); }, actionId: "parse-artists"),
            StudioMenuItem.Cmd(Strings.MenuBatchNoteAllTracks, () => StudioPlaylistController.StartBatchEditTrackNotes([.. pl.GetTracksSnapshot()]), disabled: plTracks.Length == 0),
            StudioMenuItem.CmdAsync(Strings.MenuRefreshTagsDurations, () => StudioPlaylistController.RefreshPlaylistMetadataAsync(pl), disabled: plTracks.Length == 0, actionId: "enrich-playlist-meta"),
            StudioMenuItem.CmdAsync(Strings.PaletteScanFoldersTitle, () => StudioPlaylistController.ScanNewFilesInPlaylistFoldersAsync(pl), disabled: plTracks.Length == 0, actionId: "scan-playlist-folders"),
            StudioMenuItem.Cmd(Strings.MenuFindProbableDuplicates, () => { PlaylistDocument? d = PlaylistCurationService.CreateProbableDuplicatesPlaylist(pl); if (d is not null) { PlaylistService.SetActivePlaylist(d); StudioStageController.ShowToast(string.Format(Strings.ToastProbableDuplicatesListedFormat, d.TrackCount)); } else StudioStageController.ShowToast(Strings.ToastNoProbableDuplicates); }),
            StudioMenuItem.CmdAsync(Strings.MenuRemoveMissingTracks, () => DestructiveActionGuard.RunConfirmedAsync(Strings.ConfirmRemoveTrackTitle, Strings.ConfirmRemoveMissingMessage, async () => { int r = await PlaylistService.RemoveMissingTracksAsync(pl); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(r > 0 ? string.Format(Strings.ToastMissingRemovedCountFormat, r) : Strings.ToastNoMissingTracks)); }), danger: true),
            StudioMenuItem.Cmd(Strings.MenuResetPlayCountsAll, () => DestructiveActionGuard.RequestConfirmed(Strings.ConfirmResetPlayCountTitle, string.Format(Strings.ConfirmResetValuesMessageFormat, pl.Name), () => { int c = PlaylistService.ResetPlaylistPlayCounts(pl); StudioStageController.ShowToast(c > 0 ? string.Format(Strings.ToastPlayCountsResetCountFormat, c) : Strings.ToastNoPlayCountsToReset); }), danger: true, disabled: !plTracks.Any(static t => t.PlayCount > 0)),
            ..(plTracks.Any(static t => t.Rating > 0) ? [StudioMenuItem.Cmd(Strings.MenuResetAllRatings, () => DestructiveActionGuard.RequestConfirmed(Strings.ConfirmResetValuesTitle, string.Format(Strings.ConfirmResetValuesMessageFormat, Strings.MenuResetAllRatings), () => { int c = PlaylistService.ResetPlaylistRatings(pl); StudioStageController.ShowToast(string.Format(Strings.ToastRatingsResetCountFormat, c)); }), danger: true)] : Array.Empty<StudioMenuItem>()),
            ..(plTracks.Any(static t => !string.IsNullOrWhiteSpace(t.Note)) ? [StudioMenuItem.Cmd(Strings.MenuClearAllNotes, () => DestructiveActionGuard.RequestConfirmed(Strings.ConfirmResetValuesTitle, string.Format(Strings.ConfirmResetValuesMessageFormat, Strings.MenuClearAllNotes), () => { int c = PlaylistService.ClearPlaylistNotes(pl); StudioStageController.ShowToast(string.Format(Strings.ToastNotesClearedCountFormat, c)); }), danger: true)] : Array.Empty<StudioMenuItem>()),
            StudioMenuItem.CmdAsync(Strings.MenuRepairWithGuid, async () => { var rep = await PlaylistCurationService.RepairPlaylistAsync(pl, StudioPlaylistController.BuildRepairSearchRoots()); StudioStageController.ShowToast(rep.RepairedCount > 0 ? string.Format(Strings.ToastRepairedCountFormat, rep.RepairedCount) : Strings.ToastNoMissingTracks); }),
            StudioMenuItem.CmdAsync(Strings.MenuRepairInCustomFolder, () => StudioPlaylistController.RepairPlaylistInCustomFolderAsync(pl)),
            StudioMenuItem.Cmd(PlaylistService.CanUndo ? string.Format(Strings.MenuUndoWithLabelFormat, PlaylistService.LastUndoLabel) : Strings.MenuUndoSimple, StudioPlaylistController.UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo, actionId: "undo-playlist")
        ];

        if (others.Count > 0)
        {
            items.Add(StudioMenuItem.Sep());
            items.Add(StudioMenuItem.Section(Strings.MenuMergeIntoPlaylistSection));
            foreach (PlaylistDocument target in others.Take(5))
            {
                PlaylistDocument dst = target;
                items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuCopyIntoTargetFormat, dst.Name), () =>
                {
                    int added = PlaylistService.CopyAllTracks(pl, dst);
                    StudioStageController.ShowToast(added > 0 ? string.Format(Strings.ToastTracksAddedToPlCountFormat, added, dst.Name) : Strings.ToastNoNewTracksToAdd);
                }));
            }
            items.Add(StudioMenuItem.Section(Strings.MenuSubtractOtherSection));
            foreach (PlaylistDocument exc in others.Take(5))
            {
                PlaylistDocument other = exc;
                items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuSubtractFromOtherFormat, other.Name), () => DestructiveActionGuard.RequestConfirmed(
                    Strings.ConfirmRemoveTrackTitle,
                    string.Format(Strings.ConfirmSubtractPlaylistMessageFormat, pl.Name, other.Name),
                    () =>
                    {
                        int removed = PlaylistService.SubtractPlaylist(pl, other);
                        StudioStageController.ShowToast(removed > 0 ? string.Format(Strings.ToastSharedSubtractedFormat, removed) : Strings.ToastNoSharedTracksFound);
                    }), danger: true));
            }
            items.Add(StudioMenuItem.Section(Strings.MenuIntersectSection));
            foreach (PlaylistDocument cmp in others.Take(4))
            {
                PlaylistDocument other = cmp;
                items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuIntersectWithOtherFormat, other.Name), () =>
                {
                    PlaylistDocument? inter = PlaylistService.IntersectPlaylists(pl, other);
                    if (inter is not null) { PlaylistService.SetActivePlaylist(inter); StudioStageController.ShowToast(string.Format(Strings.ToastSharedPlaylistCountFormat, inter.Name, inter.TrackCount)); }
                    else StudioStageController.ShowToast(Strings.ToastNoSharedTracksFound);
                }));
            }
            items.Add(StudioMenuItem.Section(Strings.MenuDifferenceSection));
            foreach (PlaylistDocument cmp in others.Take(4))
            {
                PlaylistDocument other = cmp;
                items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuNotInOtherFormat, other.Name), () =>
                {
                    PlaylistDocument? diff = PlaylistCurationService.DifferencePlaylists(pl, other);
                    if (diff is not null) { PlaylistService.SetActivePlaylist(diff); StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, diff.Name, diff.TrackCount)); }
                    else StudioStageController.ShowToast(Strings.ToastNoDifferentTracksFound);
                }));
            }
        }

        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Section(Strings.MenuSmartArchiveSection));
        items.Add(StudioMenuItem.Cmd(Strings.MenuSmartTopRatedItem, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("top-rated"), actionId: "smart-pl:top-rated"));
        items.Add(StudioMenuItem.Cmd(Strings.SmartKeygenName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("keygen"), actionId: "smart-pl:keygen"));
        items.Add(StudioMenuItem.Cmd(Strings.PaletteRetroTitle, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("retro"), actionId: "smart-pl:retro"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuSmartMostPlayedTop50, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("most-played"), actionId: "smart-pl:most-played"));
        items.Add(StudioMenuItem.Cmd(Strings.SmartUnplayedName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("unplayed"), actionId: "smart-pl:unplayed"));
        items.Add(StudioMenuItem.Cmd(Strings.SmartUnratedName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("unrated"), actionId: "smart-pl:unrated"));
        items.Add(StudioMenuItem.Cmd(Strings.PaletteBookmarkedTitle, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("bookmarked"), actionId: "smart-pl:bookmarked"));
        items.Add(StudioMenuItem.Cmd(Strings.PaletteNotedTitle, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("noted"), actionId: "smart-pl:noted"));
        items.Add(StudioMenuItem.Cmd(Strings.PaletteGainedTitle, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("gained"), actionId: "smart-pl:gained"));
        items.Add(StudioMenuItem.Cmd(Strings.SmartLongName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("long"), actionId: "smart-pl:long"));
        items.Add(StudioMenuItem.Cmd(Strings.SmartShortName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("short"), actionId: "smart-pl:short"));
        items.Add(StudioMenuItem.Cmd(Strings.SmartLosslessName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("lossless"), actionId: "smart-pl:lossless"));
        items.Add(StudioMenuItem.Cmd(Strings.SmartRecentFilesName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("recent-files"), actionId: "smart-pl:recent-files"));
        items.Add(StudioMenuItem.Cmd(Strings.SmartNoArtistName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("no-artist"), actionId: "smart-pl:no-artist"));
        items.Add(StudioMenuItem.Cmd(Strings.SmartUniqueOnlyName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("unique-only"), actionId: "smart-pl:unique-only"));
        items.Add(StudioMenuItem.Cmd(Strings.SmartAllMissingName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("all-missing"), actionId: "smart-pl:all-missing"));
        items.Add(StudioMenuItem.Cmd(Strings.SmartHighGainName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("high-gain"), actionId: "smart-pl:high-gain"));
        items.Add(StudioMenuItem.Cmd(Strings.SmartConsoleChipName, static () => StudioPlaylistController.CreateSmartPlaylistFromMenu("console-chip"), actionId: "smart-pl:console-chip"));
        if (plTracks.Select(static t => t.Category).Distinct().Count() >= 2)
        {
            items.Add(StudioMenuItem.Cmd(Strings.MenuSplitByCategory, () =>
            {
                var parts = PlaylistCurationService.SplitPlaylistByCategory(pl);
                if (parts.Count > 0) { PlaylistService.SetActivePlaylist(parts[0]); StudioStageController.ShowToast(string.Format(Strings.ToastCategorySublistsCreatedFormat, parts.Count)); }
            }));
        }
        if (plTracks.Select(static t => t.FolderName).Where(static f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 2)
        {
            items.Add(StudioMenuItem.Cmd(Strings.MenuSplitByFolder, () =>
            {
                var parts = PlaylistCurationService.SplitPlaylistByFolder(pl);
                if (parts.Count > 0) { PlaylistService.SetActivePlaylist(parts[0]); StudioStageController.ShowToast(string.Format(Strings.ToastFolderSublistsCreatedFormat, parts.Count)); }
            }));
        }
        if (plTracks.Length > 50)
        {
            items.Add(StudioMenuItem.Cmd(Strings.MenuSplitInto50Chunks, () =>
            {
                var parts = PlaylistCurationService.SplitPlaylistIntoChunks(pl, 50);
                if (parts.Count > 0) { PlaylistService.SetActivePlaylist(parts[0]); StudioStageController.ShowToast(string.Format(Strings.ToastChunksCreatedFormat, parts.Count)); }
            }));
        }
        items.Add(StudioMenuItem.Cmd(Strings.PaletteCrossDupTitle, StudioPlaylistController.CreateCrossPlaylistDuplicatesFromMenu));
        items.Add(StudioMenuItem.Cmd(Strings.MenuExclusiveTracksInThisList, () =>
        {
            PlaylistDocument? ex = PlaylistCurationService.CreateExclusiveTracksPlaylist(pl);
            if (ex is not null) { PlaylistService.SetActivePlaylist(ex); StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, ex.Name, ex.TrackCount)); }
            else StudioStageController.ShowToast(Strings.ToastNoExclusiveTracksFound);
        }, disabled: PlaylistService.Playlists.Count < 2 || plTracks.Length == 0));
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Section(Strings.MenuSortPlaylistsSection));
        items.Add(StudioMenuItem.Cmd(Strings.MenuSortPlHotkeyTop, static () => { PlaylistService.SortPlaylists("hotkey"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedHotkey); }, actionId: "sort-playlists:hotkey"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuSortPlNameAz, static () => { PlaylistService.SortPlaylists("name-asc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedAz); }, actionId: "sort-playlists:name-asc"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuSortPlTrackCount, static () => { PlaylistService.SortPlaylists("count-desc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedCount); }, actionId: "sort-playlists:count-desc"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuSortPlDuration, static () => { PlaylistService.SortPlaylists("duration-desc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedDuration); }, actionId: "sort-playlists:duration-desc"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuSortPlPlaysTop, static () => { PlaylistService.SortPlaylists("plays-desc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedPlays); }, actionId: "sort-playlists:plays-desc"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuSortPlRatedTop, static () => { PlaylistService.SortPlaylists("rated-desc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedRated); }, actionId: "sort-playlists:rated-desc"));
        items.Add(StudioMenuItem.Cmd(Strings.MenuSortPlMissingTop, static () => { PlaylistService.SortPlaylists("missing-desc"); StudioStageController.ShowToast(Strings.ToastPlaylistsSortedMissing); }, actionId: "sort-playlists:missing-desc"));
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.CmdAsync(Strings.FindUncategorizedLabel, StudioPlaylistController.FindUncategorizedInFolderAsync, actionId: "find-uncategorized"));
        items.Add(StudioMenuItem.CmdAsync(Strings.BatchStampGuidLabel, StudioPlaylistController.BatchStampAllPlaylistsAsync, actionId: "batch-stamp-guid"));
        items.Add(StudioMenuItem.Cmd(Strings.BackupWorkspaceLabel, StudioAudioController.CreateWorkspaceBackupZip, actionId: "backup-workspace"));

        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.CmdAsync(Strings.MenuExportMcppl, () => StudioPlaylistController.ExportPlaylistMcpplAsync(pl), actionId: "export-mcppl"));
        items.Add(StudioMenuItem.CmdAsync(Strings.MenuExportM3u8Item, () => StudioPlaylistController.ExportPlaylistM3u8Async(pl), actionId: "export-m3u8"));
        items.Add(StudioMenuItem.CmdAsync(Strings.MenuExportPls, () => StudioPlaylistController.ExportPlaylistPlsAsync(pl)));
        items.Add(StudioMenuItem.CmdAsync(Strings.MenuExportDpl, () => StudioPlaylistController.ExportPlaylistDplAsync(pl)));
        items.Add(StudioMenuItem.Cmd(Strings.MenuCopyAsTextList, () => { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistExportService.FormatPlaylistAsText(pl)); StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCopiedTextFormat, pl.Name)); }));
        items.Add(StudioMenuItem.Cmd(Strings.MenuCopyAsM3u8Clipboard, () => { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistExportService.FormatPlaylistAsM3u8(pl)); StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCopiedM3u8Format, pl.Name)); }));
        items.Add(StudioMenuItem.Cmd(Strings.MenuCopyAllTrackPaths, () => StudioPlaylistController.CopyTrackPathsToClipboard([.. pl.GetTracksSnapshot()]), disabled: plTracks.Length == 0));
        items.Add(StudioMenuItem.Cmd(Strings.MenuCopyAsMarkdownTable, () => { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistExportService.FormatPlaylistAsMarkdown(pl)); StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCopiedMarkdownFormat, pl.Name)); }, actionId: "copy-playlist-md"));
        items.Add(StudioMenuItem.CmdAsync(Strings.MenuExportCsvTable, () => StudioPlaylistController.ExportPlaylistCsvAsync(pl), actionId: "export-csv"));
        items.Add(StudioMenuItem.CmdAsync(Strings.MenuExportHtmlReport, () => StudioPlaylistController.ExportPlaylistHtmlAsync(pl), actionId: "export-html"));
        items.Add(StudioMenuItem.CmdAsync(Strings.MenuExportJsonFile, () => StudioPlaylistController.ExportPlaylistJsonAsync(pl), actionId: "export-json"));
        if (pl.MissingCount > 0)
            items.Add(StudioMenuItem.CmdAsync(string.Format(Strings.MenuExportMissingReportCountFormat, pl.MissingCount), () => StudioPlaylistController.ExportMissingReportAsync(pl)));
        items.Add(StudioMenuItem.CmdAsync(Strings.MenuExportPortableUsbBundle, () => StudioPlaylistController.ExportPlaylistBundleAsync(pl)));
        items.Add(StudioMenuItem.Cmd(Strings.MenuShowPlaylistFileInFolder, () => WindowHostBridge.OpenInExplorer?.Invoke(pl.FilePath)));
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Cmd(Strings.MenuDeletePlaylist, () => DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmDeletePlaylistTitle,
            string.Format(Strings.ConfirmDeletePlaylistMessageFormat, pl.Name),
            () =>
            {
                if (PlaylistService.DeletePlaylist(pl)) StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistDeletedFormat, pl.Name));
                else StudioStageController.ShowToast(Strings.ToastKeepAtLeastOnePlaylist);
            }), danger: true, disabled: PlaylistService.Playlists.Count <= 1));

        double totalSec = plTracks.Where(static t => t.DurationSeconds > 0).Sum(static t => t.DurationSeconds);
        string plHdr = totalSec >= 1.0
            ? $"{pl.Name} ({plTracks.Length} · {TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec))})"
            : $"{pl.Name} ({plTracks.Length})";
        StudioContextMenuService.Open(e, plHdr, items);
    }

    /// <summary>Opens the Tracks table column sort and action context menu.</summary>
    public static void OpenColumnsContextMenu(MouseEventArgs e)
    {
        if (StudioStageController.ActivePlaylist is not { } pl) return;
        string sortKey = StudioStageController.ActiveTrackSortKey;
        List<StudioMenuItem> items =
        [
            StudioMenuItem.Section(Strings.MenuSortByColumnSection),
            StudioMenuItem.Cmd(Strings.MenuSortColTitle, static () => StudioPlaylistController.SortActiveByColumn("title"), isChecked: sortKey is "title-asc" or "title-desc", actionId: "sort-tracks:title"),
            StudioMenuItem.Cmd(Strings.MenuSortColArtist, static () => StudioPlaylistController.SortActiveByColumn("artist"), isChecked: sortKey is "artist" or "artist-desc", actionId: "sort-tracks:artist"),
            StudioMenuItem.Cmd(Strings.MenuSortColFolder, static () => StudioPlaylistController.SortActiveByColumn("folder"), isChecked: sortKey is "folder" or "folder-desc", actionId: "sort-tracks:folder"),
            StudioMenuItem.Cmd(Strings.MenuSortColDuration, static () => StudioPlaylistController.SortActiveByColumn("duration"), isChecked: sortKey is "duration" or "duration-asc", actionId: "sort-tracks:duration"),
            StudioMenuItem.Cmd(Strings.MenuSortColSize, static () => StudioPlaylistController.SortActiveByColumn("size"), isChecked: sortKey is "size-desc" or "size-asc", actionId: "sort-tracks:size"),
            StudioMenuItem.Cmd(Strings.MenuSortColDate, static () => StudioPlaylistController.SortActiveByColumn("date"), isChecked: sortKey is "date-desc" or "date-asc", actionId: "sort-tracks:date"),
            StudioMenuItem.Cmd(Strings.MenuSortColFormat, static () => StudioPlaylistController.SortActiveByColumn("format"), isChecked: sortKey is "format" or "format-desc", actionId: "sort-tracks:format"),
            StudioMenuItem.Cmd(Strings.MenuSortColCategory, static () => StudioPlaylistController.SortActiveByColumn("category"), isChecked: sortKey is "category" or "category-desc", actionId: "sort-tracks:category"),
            StudioMenuItem.Cmd(Strings.MenuSortColRating, static () => StudioPlaylistController.SortActiveByColumn("rating"), isChecked: sortKey is "rating" or "rating-asc", actionId: "sort-tracks:rating"),
            StudioMenuItem.Cmd(Strings.MenuSortColPlays, static () => StudioPlaylistController.SortActiveByColumn("plays"), isChecked: sortKey is "plays" or "plays-asc", actionId: "sort-tracks:plays"),
            StudioMenuItem.Sep(),
            StudioMenuItem.CmdAsync(Strings.MenuReverseOrder, async () => { await PlaylistService.SortTracksAsync(pl, "reverse"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastListOrderReversedUndo)); }, actionId: "reverse-pl"),
            StudioMenuItem.CmdAsync(Strings.MenuPermanentShuffle, async () => { await PlaylistService.SortTracksAsync(pl, "shuffle"); StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastListShuffledUndo)); }, actionId: "shuffle-playlist"),
            StudioMenuItem.Cmd(PlaylistService.CanUndo ? string.Format(Strings.MenuUndoWithLabelFormat, PlaylistService.LastUndoLabel) : Strings.MenuUndoSimple, StudioPlaylistController.UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo, actionId: "undo-playlist")
        ];
        if (!string.IsNullOrWhiteSpace(StudioStageController.SearchQuery) || StudioStageController.HasActiveTrackFilter)
        {
            items.Add(StudioMenuItem.Sep());
            items.Add(StudioMenuItem.Cmd(string.Format(Strings.MenuNewPlaylistFromFilteredFormat, StudioStageController.FilteredTracks.Count), StudioPlaylistController.CreatePlaylistFromFilteredTracks, disabled: StudioStageController.FilteredTracks.Count == 0));
            items.Add(StudioMenuItem.Cmd(Strings.MenuClearActiveFilters, StudioPlaylistController.ClearTrackFilters, actionId: "filter-clear"));
        }
        StudioContextMenuService.Open(e, Strings.MenuSortOptionsHeader, items);
    }

    /// <summary>Opens the smart search operators and recent searches menu.</summary>
    public static void OpenSearchOperatorsContextMenu(MouseEventArgs e)
    {
        List<StudioMenuItem> items =
        [
            StudioMenuItem.Section(Strings.MenuSearchOpsSection),
            StudioMenuItem.Cmd(Strings.MenuSearchOpExt, static () => StudioPlaylistController.AppendSearchOperator("fmt:xm"), "fmt:", actionId: "search-op:fmt:xm"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpCat, static () => StudioPlaylistController.AppendSearchOperator("cat:keygen"), "cat:", actionId: "search-op:cat:keygen"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpHighRated, static () => StudioPlaylistController.AppendSearchOperator("r>=4"), "r>=", actionId: "search-op:r>=4"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpLong, static () => StudioPlaylistController.AppendSearchOperator("dur>3m"), "dur>", actionId: "search-op:dur>3m"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpShort, static () => StudioPlaylistController.AppendSearchOperator("dur<2m"), "dur<", actionId: "search-op:dur<2m"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpUnprobed, static () => StudioPlaylistController.AppendSearchOperator("dur:0"), "dur:0", actionId: "search-op:dur:0"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpSmall, static () => StudioPlaylistController.AppendSearchOperator("size<200kb"), "size<", actionId: "search-op:size<200kb"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpLarge, static () => StudioPlaylistController.AppendSearchOperator("size>5mb"), "size>", actionId: "search-op:size>5mb"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpRecent7d, static () => StudioPlaylistController.AppendSearchOperator("age<7d"), "age<", actionId: "search-op:age<7d"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpFrequent, static () => StudioPlaylistController.AppendSearchOperator("pc>=3"), "pc>=", actionId: "search-op:pc>=3"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpUnplayed, static () => StudioPlaylistController.AppendSearchOperator("unplayed"), "pc:0", actionId: "search-op:unplayed"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuSearchOpHasBm, static () => StudioPlaylistController.AppendSearchOperator("has:bm"), actionId: "search-op:has:bm"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpHasNote, static () => StudioPlaylistController.AppendSearchOperator("has:note"), actionId: "search-op:has:note"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpHasRating, static () => StudioPlaylistController.AppendSearchOperator("has:rating"), actionId: "search-op:has:rating"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpHasPlays, static () => StudioPlaylistController.AppendSearchOperator("has:plays"), actionId: "search-op:has:plays"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpHasGain, static () => StudioPlaylistController.AppendSearchOperator("has:gain"), actionId: "search-op:has:gain"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpBoostedGain, static () => StudioPlaylistController.AppendSearchOperator("gain>0"), "gain>", actionId: "search-op:gain>0"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpHasGuid, static () => StudioPlaylistController.AppendSearchOperator("has:guid"), actionId: "search-op:has:guid"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpNoArtist, static () => StudioPlaylistController.AppendSearchOperator("-has:artist"), actionId: "search-op:-has:artist"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpSinglePl, static () => StudioPlaylistController.AppendSearchOperator("pl:1"), "pl:1", actionId: "search-op:pl:1"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpMultiPl, static () => StudioPlaylistController.AppendSearchOperator("pl>=2"), "pl>=2", actionId: "search-op:pl>=2"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpSidecar, static () => StudioPlaylistController.AppendSearchOperator("has:sidecar"), "sidecar", actionId: "search-op:has:sidecar"),
            StudioMenuItem.Cmd(Strings.MenuSearchOpMissing, static () => StudioPlaylistController.AppendSearchOperator("missing"), actionId: "search-op:missing"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(string.Format(Strings.MenuPlaylistFromSearchFormat, StudioStageController.FilteredTracks.Count), StudioPlaylistController.CreatePlaylistFromFilteredTracks, disabled: string.IsNullOrWhiteSpace(StudioStageController.SearchQuery) || StudioStageController.FilteredTracks.Count == 0),
            StudioMenuItem.Cmd(Strings.MenuClearSearch, static () => { PlaylistService.RecordRecentSearch(StudioStageController.SearchQuery); StudioStageController.SearchQuery = string.Empty; StudioStageController.ShowToast(Strings.ToastSearchCleared); }, disabled: string.IsNullOrWhiteSpace(StudioStageController.SearchQuery))
        ];
        if (PlaylistService.RecentSearches.Count > 0)
        {
            items.Add(StudioMenuItem.Sep());
            items.Add(StudioMenuItem.Section(Strings.MenuRecentSearchesSection));
            foreach (string prev in PlaylistService.RecentSearches)
            {
                string capQ = prev;
                items.Add(StudioMenuItem.Cmd($"↺ {capQ}", () => { StudioStageController.SearchQuery = capQ; StudioStageController.ShowToast(string.Format(Strings.ToastSearchAppliedFormat, capQ)); }));
            }
        }
        StudioContextMenuService.Open(e, Strings.MenuSearchOpsHeader, items);
    }
    #endregion

    #region Tracker & Equalizer Menus
    /// <summary>Opens the tracker pattern order jump picker.</summary>
    public static void OpenTrackerOrderPickerMenu(MouseEventArgs e)
    {
        int totalOrders = AudioEngine.GetRichTrackerSnapshot()?.TotalOrders ?? AudioEngine.GetTrackerSnapshot()?.TotalOrders ?? 0;
        int curOrder = AudioEngine.GetRichTrackerSnapshot()?.CurrentOrder ?? AudioEngine.GetTrackerSnapshot()?.CurrentOrder ?? 0;
        if (totalOrders <= 1) return;

        List<StudioMenuItem> items = [StudioMenuItem.Section(string.Format(Strings.MenuJumpOrderSectionFormat, totalOrders - 1))];
        int step = totalOrders > 24 ? (int)Math.Ceiling(totalOrders / 24.0) : 1;
        for (int ord = 0; ord < totalOrders; ord += step)
        {
            int target = ord;
            items.Add(StudioMenuItem.Cmd($"ORD {target:D2}", () => StudioAudioController.HandleTrackerJumpOrder(target), isChecked: curOrder == target, actionId: $"tracker-order:{target}"));
        }
        StudioContextMenuService.Open(e, Strings.MenuPatternOrderHeader, items);
    }

    /// <summary>Opens the Keygen Tracker context menu covering copy, order jumps, channel masks, tempo, pitch, and interpolation.</summary>
    public static void OpenTrackerContextMenu(MouseEventArgs e)
    {
        TrackerSnapshot? liveTracker = AudioEngine.GetTrackerSnapshot();
        bool hasTracker = liveTracker is not null || AudioEngine.GetRichTrackerSnapshot() is not null;
        int totalOrders = AudioEngine.GetRichTrackerSnapshot()?.TotalOrders ?? liveTracker?.TotalOrders ?? 0;
        int channelCount = AudioEngine.GetRichTrackerSnapshot()?.ChannelCount ?? liveTracker?.ChannelCount ?? 0;
        double tempo = AudioEngine.GetRichTrackerSnapshot()?.TempoFactor ?? liveTracker?.TempoFactor ?? 1.0;
        double pitch = AudioEngine.GetRichTrackerSnapshot()?.PitchFactor ?? liveTracker?.PitchFactor ?? 1.0;

        string? copyText = StudioStageController.ShowTrackerSamples && liveTracker?.SampleNames is { Length: > 0 }
            ? string.Join(Environment.NewLine, liveTracker.SampleNames)
            : (!string.IsNullOrWhiteSpace(liveTracker?.EmbeddedComments)
                ? liveTracker.EmbeddedComments
                : (liveTracker?.SampleNames is { Length: > 0 } ? string.Join(Environment.NewLine, liveTracker.SampleNames) : null));

        List<StudioMenuItem> items =
        [
            StudioMenuItem.Cmd(Strings.MenuCopyTrackerComment, () =>
            {
                if (!string.IsNullOrWhiteSpace(copyText))
                {
                    WindowHostBridge.CopyTextToClipboard?.Invoke(copyText);
                    StudioStageController.ShowToast(Strings.ToastTrackerMessageCopied);
                }
            }, disabled: string.IsNullOrWhiteSpace(copyText)),
            StudioMenuItem.Cmd(Strings.MenuCopyPatternAscii, StudioAudioController.HandleTrackerCopyPattern, disabled: !hasTracker, actionId: "tracker-copy-matrix"),
            StudioMenuItem.Cmd(Strings.MenuCopyTechSummary, StudioAudioController.HandleTrackerCopyTechSummary, disabled: !hasTracker),
            StudioMenuItem.Cmd(Strings.MenuRewindPatternOrd00, static () => StudioAudioController.HandleTrackerJumpOrder(0), disabled: !hasTracker, actionId: "tracker-order:0"),
            StudioMenuItem.Cmd(Strings.MenuPrevPattern, static () => StudioAudioController.StepTrackerOrder(-1), disabled: !hasTracker || totalOrders <= 1, actionId: "tracker-order-prev"),
            StudioMenuItem.Cmd(Strings.MenuNextPattern, static () => StudioAudioController.StepTrackerOrder(+1), disabled: !hasTracker || totalOrders <= 1, actionId: "tracker-order-next"),
            StudioMenuItem.Cmd(Strings.MenuShowSampleNames, static () => { StudioStageController.ShowTrackerSamples = !StudioStageController.ShowTrackerSamples; StudioStageController.NotifyStageStateChanged(); }, isChecked: StudioStageController.ShowTrackerSamples, disabled: liveTracker?.SampleNames is not { Length: > 0 }, actionId: "tracker-samples-toggle"),
            StudioMenuItem.Cmd(Strings.MenuInvertChannelMutes, StudioAudioController.InvertTrackerChannelMutes, disabled: !hasTracker, actionId: "tracker-invert-mute"),
            StudioMenuItem.Cmd(Strings.MenuOddChannelsOnly, static () => StudioAudioController.ApplyTrackerChannelMask(Strings.TrackerMaskOddLabel, static (c, _) => c % 2 == 1), disabled: !hasTracker || channelCount < 2),
            StudioMenuItem.Cmd(Strings.MenuEvenChannelsOnly, static () => StudioAudioController.ApplyTrackerChannelMask(Strings.TrackerMaskEvenLabel, static (c, _) => c % 2 == 0), disabled: !hasTracker || channelCount < 2),
            StudioMenuItem.Cmd(Strings.MenuFirstHalfChannelsOnly, static () => StudioAudioController.ApplyTrackerChannelMask(Strings.TrackerMaskFirstHalfLabel, static (c, n) => c >= n / 2), disabled: !hasTracker || channelCount < 2),
            StudioMenuItem.Cmd(Strings.MenuSecondHalfChannelsOnly, static () => StudioAudioController.ApplyTrackerChannelMask(Strings.TrackerMaskSecondHalfLabel, static (c, n) => c < n / 2), disabled: !hasTracker || channelCount < 2),
            StudioMenuItem.Cmd(Strings.MenuUnmuteAllTracker, StudioAudioController.UnmuteAllTrackerChannels, disabled: !hasTracker, actionId: "tracker-unmute-all"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section("Tracker Tempo"),
            StudioMenuItem.Cmd("0.75x", static () => StudioAudioController.SetTrackerTempo(0.75), isChecked: hasTracker && Math.Abs(tempo - 0.75) < 0.05, actionId: "tracker-tempo:0.75"),
            StudioMenuItem.Cmd(Strings.SpeedNormalLabel, static () => StudioAudioController.SetTrackerTempo(1.0), isChecked: hasTracker && Math.Abs(tempo - 1.0) < 0.05, actionId: "tracker-tempo:1"),
            StudioMenuItem.Cmd("1.25x", static () => StudioAudioController.SetTrackerTempo(1.25), isChecked: hasTracker && Math.Abs(tempo - 1.25) < 0.05, actionId: "tracker-tempo:1.25"),
            StudioMenuItem.Cmd("1.5x", static () => StudioAudioController.SetTrackerTempo(1.5), isChecked: hasTracker && Math.Abs(tempo - 1.5) < 0.05, actionId: "tracker-tempo:1.5"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section("Tracker Pitch"),
            StudioMenuItem.Cmd("0.75x", static () => StudioAudioController.SetTrackerPitch(0.75), isChecked: hasTracker && Math.Abs(pitch - 0.75) < 0.05, actionId: "tracker-pitch:0.75"),
            StudioMenuItem.Cmd(Strings.SpeedNormalLabel, static () => StudioAudioController.SetTrackerPitch(1.0), isChecked: hasTracker && Math.Abs(pitch - 1.0) < 0.05, actionId: "tracker-pitch:1"),
            StudioMenuItem.Cmd("1.25x", static () => StudioAudioController.SetTrackerPitch(1.25), isChecked: hasTracker && Math.Abs(pitch - 1.25) < 0.05, actionId: "tracker-pitch:1.25"),
            StudioMenuItem.Cmd("1.5x", static () => StudioAudioController.SetTrackerPitch(1.5), isChecked: hasTracker && Math.Abs(pitch - 1.5) < 0.05, actionId: "tracker-pitch:1.5"),
            StudioMenuItem.Cmd(Strings.MenuResetTempoPitch, static () => { StudioAudioController.SetTrackerTempo(1.0); StudioAudioController.SetTrackerPitch(1.0); StudioStageController.ShowToast("Tracker Tempo & Pitch: 1.0x"); }),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section(Strings.MenuInterpSection),
            StudioMenuItem.Cmd(Strings.MenuInterpRaw, static () => StudioAudioController.SetTrackerInterpolation(1), isChecked: AppSettings.TrackerInterpolation.Value == 1, actionId: "tracker-interp:1"),
            StudioMenuItem.Cmd(Strings.MenuInterpLin, static () => StudioAudioController.SetTrackerInterpolation(2), isChecked: AppSettings.TrackerInterpolation.Value == 2, actionId: "tracker-interp:2"),
            StudioMenuItem.Cmd(Strings.MenuInterpSinc, static () => StudioAudioController.SetTrackerInterpolation(8), isChecked: AppSettings.TrackerInterpolation.Value == 8, actionId: "tracker-interp:8"),
            StudioMenuItem.Sep(),
            StudioMenuItem.Cmd(Strings.MenuKeepAlwaysOnTop, StudioStageController.ToggleAlwaysOnTop, isChecked: StudioStageController.IsAlwaysOnTop, actionId: "always-top"),
            StudioMenuItem.Cmd(Strings.MenuHideWindowShort, static () => StudioStageController.ClosePanelWindow(LayoutService.PanelTracker), actionId: "panel-close:tracker")
        ];
        StudioContextMenuService.Open(e, "Keygen Tracker", items);
    }

    /// <summary>Opens the 10-band Equalizer preset, curve transforms, and stereo width menu.</summary>
    public static void OpenEqContextMenu(MouseEventArgs e)
    {
        List<StudioMenuItem> items =
        [
            StudioMenuItem.Cmd(AudioEngine.Equalizer.Enabled ? Strings.MenuDisableEq : Strings.MenuEnableEq, static () =>
            {
                AudioEngine.Equalizer.Bypassed = false;
                AudioEngine.Equalizer.Enabled = !AudioEngine.Equalizer.Enabled;
                AudioEngine.Equalizer.SaveToSettings();
            }, isChecked: AudioEngine.Equalizer.Enabled),
            StudioMenuItem.Cmd(Strings.MenuEqAbBypass, StudioAudioController.ToggleEqBypass, isChecked: AudioEngine.Equalizer.Bypassed, actionId: "eq-bypass"),
            StudioMenuItem.Cmd(Strings.MenuEqAutoHeadroom, StudioAudioController.ApplyEqAutoHeadroom, actionId: "eq-auto-headroom"),
            StudioMenuItem.Cmd(Strings.MenuEqSoften, static () => StudioAudioController.ScaleEqCurve(0.5f), actionId: "eq-scale:0.5"),
            StudioMenuItem.Cmd(Strings.MenuEqBoost, static () => StudioAudioController.ScaleEqCurve(1.25f), actionId: "eq-scale:1.25"),
            StudioMenuItem.Cmd(Strings.MenuEqInvert, StudioAudioController.InvertEqCurve, actionId: "eq-invert"),
            StudioMenuItem.Cmd(Strings.PaletteCopyEqTitle, StudioAudioController.CopyEqToClipboard, actionId: "eq-copy"),
            StudioMenuItem.CmdAsync(Strings.PalettePasteEqTitle, StudioAudioController.PasteEqFromClipboardAsync, actionId: "eq-paste"),
            StudioMenuItem.Cmd(Strings.EqTabEnhancer, static () => { AudioEngine.Enhancer.CyclePreset(1); StudioStageController.ShowToast($"{Strings.EqTabEnhancer}: {AudioEngine.Enhancer.ActivePreset}"); }, isChecked: AudioEngine.Enhancer.Enabled, actionId: "audio-dsp-cycle"),
            StudioMenuItem.Cmd(Strings.MenuResetAllEq, StudioAudioController.ResetAllEqSettings, danger: true),
            StudioMenuItem.Sep(),
            StudioMenuItem.Section(Strings.MenuEqPresetsSection)
        ];
        foreach (string preset in EqualizerDsp.Presets.Keys)
        {
            string p = preset;
            items.Add(StudioMenuItem.Cmd(p, () => StudioAudioController.ApplyEqPreset(p), isChecked: AudioEngine.Equalizer.ActivePreset == p, actionId: $"eq-preset:{p}"));
        }
        foreach (var cp in AudioEngine.Equalizer.CustomPresets)
        {
            string cpName = cp.Name;
            items.Add(StudioMenuItem.Cmd($"★ {cpName}", () => StudioAudioController.ApplyEqPreset(cpName), isChecked: string.Equals(AudioEngine.Equalizer.ActivePreset, cpName, StringComparison.OrdinalIgnoreCase), actionId: $"eq-preset:{cpName}"));
        }
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Section(Strings.MenuStereoWidthSection));
        foreach (var sw in StudioAudioController.StereoWidthPresets)
        {
            float wVal = sw.Width;
            items.Add(StudioMenuItem.Cmd(sw.Label, () => StudioAudioController.SetStereoWidth(wVal), isChecked: MathF.Abs(AudioEngine.Equalizer.StereoWidth - wVal) < 0.05f, actionId: $"stereo-width:{wVal.ToString(CultureInfo.InvariantCulture)}"));
        }
        items.Add(StudioMenuItem.Sep());
        items.Add(StudioMenuItem.Cmd(Strings.MenuHideWindowShort, static () => StudioStageController.ClosePanelWindow(LayoutService.PanelEq), actionId: "panel-close:eq"));
        StudioContextMenuService.Open(e, "10-Band EQ", items);
    }
    #endregion
}
