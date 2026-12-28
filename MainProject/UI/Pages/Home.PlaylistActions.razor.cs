using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Pages;

/// <summary>Playlist curation, multi-selection, sorting, import/export, clipboard paths, and move-proof GUID repair.</summary>
public partial class Home
{
    #region Playlists, Search & Files
    void SelectPlaylist(PlaylistDocument pl) => PlaylistService.SetActivePlaylist(pl);

    void OnPlaylistRowClick(MouseEventArgs e, PlaylistDocument pl)
    {
        if (e.CtrlKey)
        {
            PlaylistService.TogglePlaylistSelection(pl);
            return;
        }
        if (e.ShiftKey)
        {
            PlaylistService.SelectPlaylistRange(PlaylistService.Playlists, pl);
            return;
        }

        PlaylistService.ClearPlaylistSelection();
        PlaylistService.RecordPlaylistUsage(pl.Id);
        SelectPlaylist(pl);
        if (e.AltKey)
            OpenPlaylistStatsModal(pl);
    }

    void DeleteSelectedPlaylists()
    {
        var selected = PlaylistService.GetSelectedPlaylists();
        if (selected.Count == 0) return;
        int deleted = PlaylistService.DeletePlaylists(selected);
        PlaylistService.ClearPlaylistSelection();
        if (deleted > 0)
            ShowToast(LocManager.Current == "tr"
                ? $"{deleted} liste silindi (Ctrl+Z ile geri alınabilir)."
                : $"Deleted {deleted} playlists (Ctrl+Z to undo).");
        else
            ShowToast(LocManager.Current == "tr" ? "En az 1 liste kalmalıdır." : "At least one playlist must remain.");
    }

    void MergeSelectedPlaylists()
    {
        var selected = PlaylistService.GetSelectedPlaylists();
        if (selected.Count < 2) return;
        var target = selected[0];
        int totalAdded = 0;
        using (PlaylistService.BeginUndoBatch(LocManager.Current == "tr" ? $"{selected.Count} listeyi birleştirme" : $"Merge {selected.Count} playlists"))
        {
            for (int i = 1; i < selected.Count; i++)
                totalAdded += PlaylistService.MergePlaylists(target, selected[i]);
        }
        PlaylistService.ClearPlaylistSelection();
        SelectPlaylist(target);
        ShowToast(LocManager.Current == "tr"
            ? $"{selected.Count} liste '{target.Name}' içinde birleştirildi (+{totalAdded} parça)."
            : $"Merged {selected.Count} playlists into '{target.Name}' (+{totalAdded} tracks).");
    }

    void CancelNewPlaylistBox() { ShowNewPlaylistInput = false; NewPlaylistName = string.Empty; }

    async Task PlaySelectedTracksAsync()
    {
        var sel = PlaylistService.SelectedTracks.ToList();
        if (sel.Count == 0) return;
        await AudioEngine.PlayFromListAsync(sel, sel[0], ActivePlaylist?.Id);
    }

    void EnqueueSelectedTracks()
    {
        var sel = PlaylistService.SelectedTracks.ToList();
        if (sel.Count == 0) return;
        AudioEngine.EnqueueUpNextRange(sel);
        ShowToast(string.Format(Strings.ToastEnqueuedCountUpNextFormat, sel.Count));
    }

    void RateSelectedTracks(int stars)
    {
        var sel = PlaylistService.SelectedTracks.ToList();
        if (sel.Count == 0) return;
        using (PlaylistService.BeginUndoBatch(LocManager.Current == "tr" ? $"{sel.Count} parçaya ★{stars}" : $"Rate {sel.Count} tracks ★{stars}"))
        {
            foreach (var t in sel)
                PlaylistService.SetTrackRating(t, stars);
        }
        ShowToast(LocManager.Current == "tr" ? $"{sel.Count} parçaya ★{stars} verildi." : $"Rated {sel.Count} tracks ★{stars}.");
    }

    void RemoveSelectedTracksFromActive()
    {
        if (ActivePlaylist is not { } pl) return;
        var sel = PlaylistService.SelectedTracks.ToList();
        if (sel.Count == 0) return;
        int n = PlaylistService.RemoveTracks(pl, sel);
        PlaylistService.ClearTrackSelection();
        if (n > 0)
            ShowToast(string.Format(Strings.ToastTracksRemovedUndoFormat, n));
    }

    void EditNoteForSelectedTracks()
    {
        var sel = PlaylistService.SelectedTracks.ToList();
        if (sel.Count > 1)
            DialogWindowState.OpenBatchTrackNoteDialog(sel);
        else if (sel.Count == 1)
            StartEditTrackNote(sel[0]);
    }

    Task OnPlaylistRowDblClickAsync(MouseEventArgs e, PlaylistDocument pl)
        => e.ShiftKey ? ShuffleAndPlayPlaylistAsync(pl) : PlayPlaylistFromStartAsync(pl);
    void ToggleNewPlaylistBox() { ShowNewPlaylistInput = !ShowNewPlaylistInput; NewPlaylistName = string.Empty; }

    void OnNewPlaylistKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") CreateNewPlaylist();
        else if (e.Key == "Escape") ShowNewPlaylistInput = false;
    }

    void CreateNewPlaylist()
    {
        if (string.IsNullOrWhiteSpace(NewPlaylistName)) return;
        var created = PlaylistService.CreatePlaylist(NewPlaylistName);
        PlaylistService.SetActivePlaylist(created);
        NewPlaylistName = string.Empty;
        ShowNewPlaylistInput = false;
        ShowToast(string.Format(Strings.ToastPlaylistCreatedSimpleFormat, created.Name));
    }

    void StartRenamePlaylist(PlaylistDocument pl) => DialogWindowState.OpenRenamePlaylistDialog(pl);
    static void CancelRenamePlaylist() => DialogWindowState.CloseCompactDialog();

    void OnRenameKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") ConfirmRenamePlaylist();
        else if (e.Key == "Escape") CancelRenamePlaylist();
    }

    void ConfirmRenamePlaylist()
    {
        if (DialogWindowState.RenamingPlaylist is { } target && !string.IsNullOrWhiteSpace(RenamePlaylistValue))
        {
            PlaylistService.RenamePlaylist(target, RenamePlaylistValue);
            ShowToast(Strings.ToastPlaylistRenamed);
        }
        DialogWindowState.CloseCompactDialog();
    }

    void CycleHotkeySlot(PlaylistDocument pl)
    {
        int next = pl.HotkeySlot.HasValue ? (pl.HotkeySlot.Value % 9) + 1 : 1;
        if (pl.HotkeySlot == 9) PlaylistService.SetHotkeySlot(pl, null);
        else PlaylistService.SetHotkeySlot(pl, next);
    }

    void ToggleCurrentTrackInPlaylist(PlaylistDocument target)
    {
        if (PlaylistService.SelectedTracks.Count > 1)
        {
            var batch = PlaylistService.SelectedTracks.ToList();
            int addedCount = PlaylistService.AddTracks(target, batch);
            ShowToast(addedCount > 0
                ? string.Format(Strings.ToastSelectedAddedToTargetFormat, addedCount, target.Name)
                : string.Format(Strings.ToastSelectedAlreadyInPlFormat, target.Name));
            return;
        }
        TrackItem? candidate = AudioEngine.CurrentTrack ?? SelectedTrack;
        if (candidate is null) { ShowToast(Strings.ToastPickOrPlayTrackFirst); return; }
        bool added = PlaylistService.ToggleTrackInPlaylist(target, candidate);
        ShowToast(added ? $"'{candidate.DisplayTitle}' → {target.Name}" : string.Format(Strings.ToastTrackRemovedFromTargetFormat, candidate.DisplayTitle, target.Name));
    }

    void OpenSelectionSummaryContextMenu(MouseEventArgs e)
    {
        var selected = PlaylistService.SelectedTracks.ToList();
        if (selected.Count < 2) return;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.CmdAsync(string.Format(Strings.MenuPlaySelectedCountFormat, selected.Count), () => PlaySelectedTracksNowAsync(selected), "Enter"),
            ContextMenuItem.Cmd(string.Format(Strings.MenuPlayNextSelectedCountFormat, selected.Count), () => { AudioEngine.PlayNextRangeInQueue(selected); ShowToast(string.Format(Strings.ToastEnqueuedFrontCountFormat, selected.Count)); }),
            ContextMenuItem.Cmd(string.Format(Strings.MenuEnqueueSelectedCountFormat, selected.Count), () => { AudioEngine.EnqueueUpNextRange(selected); ShowToast(string.Format(Strings.ToastEnqueuedCountSimpleFormat, selected.Count)); }),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(string.Format(Strings.MenuNewPlaylistFromSelectedFormat, selected.Count), CreatePlaylistFromSelectedTracks),
            ContextMenuItem.Cmd(string.Format(Strings.MenuMoveSelectedToNewPlaylistFormat, selected.Count), () => MoveSelectedTracksToNewPlaylist(selected)),
            ContextMenuItem.Cmd(string.Format(Strings.MenuBatchNoteSelectedFormat, selected.Count), () => StartBatchEditTrackNotes(selected), "E"),
            ContextMenuItem.CmdAsync(string.Format(Strings.MenuMeasureLoudnessSelectedFormat, selected.Count), () => AnalyzeTracksLoudnessAsync(selected), disabled: IsAnalyzingLoudness),
            ContextMenuItem.CmdAsync(string.Format(Strings.MenuExportWavSelectedFormat, selected.Count), () => ExportTracksToWavFolderAsync(selected)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuInvertSelection, () => { int n = PlaylistService.InvertTrackSelection(FilteredTracks); ShowToast(string.Format(Strings.ToastTracksSelectedCountFormat, n)); }),
            ContextMenuItem.Cmd(Strings.MenuClearSelection, () => PlaylistService.ClearTrackSelection(), "Esc"),
            ContextMenuItem.Cmd(string.Format(Strings.MenuRemoveSelectedCountFormat, selected.Count), () => RemoveSelectedOrSingleTracks(-1), "Del", danger: true)
        ];
        OpenContextMenu(e, FormatSelectionSummary(), items);
    }

    void RateTrackOrSelection(TrackItem fallback, int stars)
    {
        if (PlaylistService.SelectedTracks.Count > 1 && PlaylistService.IsTrackSelected(fallback))
        {
            foreach (var t in PlaylistService.SelectedTracks.ToList())
                PlaylistService.SetTrackRating(t, stars);
            ShowToast(stars > 0 ? string.Format(Strings.ToastBatchRatedFormat, PlaylistService.SelectedTracks.Count, stars) : Strings.ToastRatingsCleared);
        }
        else
        {
            PlaylistService.SetTrackRating(fallback, stars);
            ShowToast(stars > 0 ? $"★{stars}: {fallback.DisplayTitle}" : Strings.ToastRatingCleared);
        }
    }

    void OnTrackerChannelVuClick(MouseEventArgs e, int ch)
    {
        if (e.ShiftKey)
        {
            UnmuteAllTrackerChannels();
            return;
        }
        if (e.CtrlKey)
        {
            InvertTrackerChannelMutes();
            return;
        }
        ToggleTrackerChannelMute(ch);
    }

    async Task RepairActivePlaylistAsync()
    {
        if (IsRepairing)
        {
            CancelActiveBulkOperationFromUi();
            return;
        }
        if (ActivePlaylist is not { } pl) return;
        IsRepairing = true;
        ShowToast(string.Format(Strings.ToastRepairingPlaylistFormat, pl.Name));
        try
        {
            var rep = await PlaylistService.RepairPlaylistAsync(pl, BuildRepairSearchRoots());
            ShowToast(rep.RepairedCount > 0 ? string.Format(Strings.ToastRepairedCountFormat, rep.RepairedCount) : Strings.ToastNoMovedMatchesFound);
        }
        finally { IsRepairing = false; }
    }

    void ToggleTrackerChannelMute(int ch)
    {
        if (AudioEngine.ToggleTrackerChannelMute(ch))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            StateHasChanged();
        }
    }

    void SoloTrackerChannel(int ch)
    {
        if (AudioEngine.SoloTrackerChannel(ch))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            ShowToast(string.Format(Strings.ToastChannelSoloFormat, ch + 1));
            StateHasChanged();
        }
    }

    void InvertTrackerChannelMutes()
    {
        if (AudioEngine.InvertTrackerChannelMutes())
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            ShowToast(Strings.ToastTrackerMutesInverted);
            StateHasChanged();
        }
    }

    void ApplyTrackerChannelMask(string label, Func<int, int, bool> shouldMute)
    {
        if (AudioEngine.SetTrackerChannelMuteMask(shouldMute))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            ShowToast(string.Format(Strings.ToastTrackerChannelsMaskFormat, label));
            StateHasChanged();
        }
    }

    void UnmuteAllTrackerChannels()
    {
        AudioEngine.UnmuteAllTrackerChannels();
        LiveTracker = AudioEngine.GetTrackerSnapshot();
        ShowToast(Strings.ToastAllTrackerChannelsUnmuted);
        StateHasChanged();
    }

    static readonly double[] TrackerFactorCycle = [1.0, 1.25, 1.5, 0.75];

    void StepTrackerOrder(int delta)
    {
        if (AudioEngine.StepTrackerOrder(delta))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            StateHasChanged();
        }
    }

    void OpenTrackerOrderPickerMenu(MouseEventArgs e)
    {
        if (LiveTracker is not { TotalOrders: > 1 } trk) return;
        List<ContextMenuItem> items = [ContextMenuItem.Section(string.Format(Strings.MenuJumpOrderSectionFormat, trk.TotalOrders - 1))];
        int step = trk.TotalOrders > 24 ? (int)Math.Ceiling(trk.TotalOrders / 24.0) : 1;
        for (int ord = 0; ord < trk.TotalOrders; ord += step)
        {
            int target = ord;
            items.Add(ContextMenuItem.Cmd($"ORD {target:D2}", () =>
            {
                if (AudioEngine.JumpTrackerOrder(target))
                {
                    LiveTracker = AudioEngine.GetTrackerSnapshot();
                    ShowToast(string.Format(Strings.ToastPatternJumpedFormat, target));
                }
            }, isChecked: trk.CurrentOrder == target));
        }
        OpenContextMenu(e, Strings.MenuPatternOrderHeader, items);
    }

    void CycleTrackerTempo()
    {
        double cur = LiveTracker?.TempoFactor ?? 1.0;
        int idx = Array.FindIndex(TrackerFactorCycle, f => Math.Abs(f - cur) < 0.05);
        SetTrackerTempo(TrackerFactorCycle[(idx + 1) % TrackerFactorCycle.Length]);
    }

    void SetTrackerTempo(double factor)
    {
        if (AudioEngine.SetTrackerTempo(factor))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            ShowToast($"Tracker Tempo: {factor:0.##}x");
            StateHasChanged();
        }
    }

    void OnTrackerTempoWheel(WheelEventArgs e)
    {
        double cur = LiveTracker?.TempoFactor ?? 1.0;
        double next = Math.Round(Math.Clamp(cur + (e.DeltaY < 0 ? 0.05 : -0.05), 0.5, 2.0), 2);
        SetTrackerTempo(next);
    }

    void CycleTrackerPitch()
    {
        double cur = LiveTracker?.PitchFactor ?? 1.0;
        int idx = Array.FindIndex(TrackerFactorCycle, f => Math.Abs(f - cur) < 0.05);
        SetTrackerPitch(TrackerFactorCycle[(idx + 1) % TrackerFactorCycle.Length]);
    }

    void SetTrackerPitch(double factor)
    {
        if (AudioEngine.SetTrackerPitch(factor))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            ShowToast($"Tracker Pitch: {factor:0.##}x");
            StateHasChanged();
        }
    }

    void OnTrackerPitchWheel(WheelEventArgs e)
    {
        double cur = LiveTracker?.PitchFactor ?? 1.0;
        double next = Math.Round(Math.Clamp(cur + (e.DeltaY < 0 ? 0.05 : -0.05), 0.5, 2.0), 2);
        SetTrackerPitch(next);
    }

    static readonly int[] TrackerInterpCycle = [8, 1, 2];

    void CycleTrackerInterpolation()
    {
        int cur = AppSettings.TrackerInterpolation.Value;
        int idx = Array.IndexOf(TrackerInterpCycle, cur);
        SetTrackerInterpolation(TrackerInterpCycle[(idx + 1) % TrackerInterpCycle.Length]);
    }

    void SetTrackerInterpolation(int taps)
    {
        AudioEngine.SetTrackerInterpolation(taps);
        ShowToast(string.Format(Strings.ToastTrackerFilterFormat, FormatTrackerInterp(taps)));
        StateHasChanged();
    }

    static string FormatTrackerInterp(int taps) => taps switch
    {
        1 => "RAW",
        2 => "LIN",
        _ => "SINC"
    };

    static (string Note, string Inst, string Fx) SplitTrackerCell(string cell)
    {
        if (string.IsNullOrWhiteSpace(cell)) return ("...", "..", "...");
        string[] parts = cell.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string note = parts.Length > 0 ? parts[0] : "...";
        string inst = parts.Length > 1 ? parts[1] : "..";
        string fx = parts.Length > 2 ? string.Join(' ', parts.Skip(2)) : "...";
        return (note, inst, fx);
    }

    static bool IsDotToken(string s)
    {
        foreach (char c in s)
        {
            if (c != '.' && c != ' ') return false;
        }
        return true;
    }

    Task ToggleVisualizerPeakHoldAsync()
    {
        AppSettings.VisualizerPeakHold.Value = !AppSettings.VisualizerPeakHold.Value;
        ApplicationServices.SaveSettings();
        MainEvents.Trigger("OnVisualizerConfigChanged");
        ShowToast(AppSettings.VisualizerPeakHold.Value ? Strings.ToastPeakHoldOn : Strings.ToastPeakHoldOff);
        return Task.CompletedTask;
    }

    async Task OnVisualizerAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1)
            await ToggleVisualizerPeakHoldAsync();
    }

    void SetVisualizerFps(int fps)
    {
        AppSettings.VisualizerFps.Value = fps <= 30 ? 30 : 60;
        ApplicationServices.SaveSettings();
        ShowToast(string.Format(Strings.ToastVisualizerFpsFormat, AppSettings.VisualizerFps.Value));
    }

    void OnSidecarLyricClick(MouseEventArgs e, double seconds, string lineText)
    {
        if (e.ShiftKey && AudioEngine.CurrentTrack is { } cur)
        {
            string label = lineText.Trim();
            if (label.Length > 36) label = label[..36].TrimEnd() + "…";
            var bm = PlaylistService.AddTrackBookmark(cur, seconds, string.IsNullOrWhiteSpace(label) ? null : label);
            ShowToast(string.Format(Strings.ToastBookmarkAddedTimeFormat, bm.Label, TrackItem.FormatTime(TimeSpan.FromSeconds(seconds))));
            return;
        }
        AudioEngine.Seek(TimeSpan.FromSeconds(seconds));
    }

    void ToggleMinimizeToTray(bool enabled)
    {
        AppSettings.MinimizeToTray.Value = enabled;
        ApplicationServices.SaveSettings();
        ShowToast(enabled ? Strings.ToastMinimizeToTrayOn : Strings.ToastMinimizeToTrayOff);
    }

    void SetTrackGainDb(TrackItem track, float db)
    {
        PlaylistService.SetTrackGain(track, db);
        ShowToast(MathF.Abs(db) < 0.05f ? Strings.ToastTrackGainZero : string.Format(Strings.ToastTrackGainValueFormat, db));
    }

    void OnInspectorGainWheel(WheelEventArgs e, TrackItem track)
    {
        float step = e.DeltaY < 0 ? 0.5f : -0.5f;
        float next = MathF.Round(Math.Clamp(track.GainDb + step, -12f, 12f) * 2f) / 2f;
        SetTrackGainDb(track, next);
    }

    void OnTrackRatingWheel(WheelEventArgs e, TrackItem track)
    {
        int step = e.DeltaY < 0 ? 1 : -1;
        int next = Math.Clamp(track.Rating + step, 0, 5);
        if (next == track.Rating) return;
        PlaylistService.SetTrackRating(track, next);
        ShowToast(next > 0 ? string.Format(Strings.ToastRatingSetFormat, new string('★', next)) : Strings.ToastRatingCleared);
    }

    void OnNowTitleAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.CurrentTrack is { } cur)
            OpenTrackInspector(cur);
    }

    void OnInspectorHeadWheel(WheelEventArgs e)
    {
        if (FilteredTracks.Count < 2) return;
        StepInspectedTrack(e.DeltaY < 0 ? -1 : +1);
    }

    void OnGuidChipAuxClick(MouseEventArgs e, TrackItem track)
    {
        if (e.Button != 1 || !File.Exists(track.FilePath)) return;
        string? g = TrackIdentityService.EnsureTrackGuid(track, writeCommentTag: false);
        ShowToast(!string.IsNullOrEmpty(g) ? string.Format(Strings.ToastGuidVerifiedShortFormat, g[..8]) : Strings.ToastGuidStampFailed);
    }

    async Task OnUpNextPillAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.UpNextQueue.Count > 0)
            await AudioEngine.NextAsync();
    }

    void OnAbChipAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.LoopA is not null)
        {
            AudioEngine.ClearAbLoop();
            ShowToast(Strings.ToastAbLoopCleared);
        }
    }

    async Task OnInspectorBookmarkClickAsync(MouseEventArgs e, TrackItem tr, TrackCueBookmark bm)
    {
        if (e.ShiftKey)
        {
            bool isSame = AudioEngine.CurrentTrack is { } cur &&
                string.Equals(cur.FilePath, tr.FilePath, StringComparison.OrdinalIgnoreCase);
            if (!isSame)
                await PlayTrackFromActivePlaylistAsync(tr);
            var ordered = tr.Bookmarks.OrderBy(b => b.Seconds).ToList();
            var nextBm = ordered.FirstOrDefault(b => b.Seconds > bm.Seconds + 0.5);
            double endSec = nextBm?.Seconds ?? Math.Min(bm.Seconds + 10.0, AudioEngine.Duration.TotalSeconds > 1 ? AudioEngine.Duration.TotalSeconds : bm.Seconds + 10.0);
            if (endSec > bm.Seconds + 0.3)
            {
                AudioEngine.SetAbLoopRange(TimeSpan.FromSeconds(bm.Seconds), TimeSpan.FromSeconds(endSec));
                ShowToast($"A-B: {TrackItem.FormatTime(TimeSpan.FromSeconds(bm.Seconds))} – {TrackItem.FormatTime(TimeSpan.FromSeconds(endSec))}");
                return;
            }
        }
        await PlayTrackAtBookmarkAsync(tr, bm.Seconds, bm.Label);
    }

    void AddTrackFolderToActivePlaylist(TrackItem? track)
    {
        if (track is null || ActivePlaylist is not { } pl) { ShowToast(Strings.ToastNoActivePlaylistOrTrack); return; }
        string? dir = Path.GetDirectoryName(track.FilePath);
        if (string.IsNullOrWhiteSpace(dir)) { ShowToast(Strings.ToastTrackFolderNotFound); return; }
        _ = IngestDroppedOrPickedPathsAsync([dir], playFirstAudio: false, explicitTarget: pl);
    }

    void AddUpNextToActivePlaylist()
    {
        if (ActivePlaylist is not { } pl || AudioEngine.UpNextQueue.Count == 0) return;
        int added = PlaylistService.AddTracks(pl, AudioEngine.UpNextQueue, preventDuplicates: true);
        ShowToast(added > 0
            ? string.Format(Strings.ToastQueueAddedToPlaylistFormat, added, pl.Name)
            : string.Format(Strings.ToastQueueAlreadyInPlaylistFormat, pl.Name));
    }

    async Task AnalyzeInspectedTrackLoudnessAsync(TrackItem track)
    {
        if (IsAnalyzingLoudness || !File.Exists(track.FilePath)) return;
        IsAnalyzingLoudness = true;
        StateHasChanged();
        try
        {
            var res = await TrackLoudnessService.AnalyzeAsync(track.FilePath);
            if (res is null)
            {
                ShowToast(Strings.ToastLoudnessMeasureFailed);
                return;
            }
            PlaylistService.SetTrackGain(track, res.RecommendedGainDb);
            ShowToast(string.Format(Strings.ToastLoudnessSingleResultFormat, res.RmsDbfs, res.PeakDbfs, res.RecommendedGainDb));
        }
        finally
        {
            IsAnalyzingLoudness = false;
            StateHasChanged();
        }
    }

    async Task AnalyzeTracksLoudnessAsync(List<TrackItem> targets)
    {
        if (IsAnalyzingLoudness || targets.Count == 0) return;
        IsAnalyzingLoudness = true;
        ShowToast(string.Format(Strings.LoudnessMeasuringSelectedToast, targets.Count));
        StateHasChanged();
        try
        {
            var (_, updated) = await PlaylistService.AnalyzeSelectedTracksLoudnessAsync(targets);
            ShowToast(string.Format(Strings.LoudnessSelectedDoneToast, updated, targets.Count));
        }
        finally
        {
            IsAnalyzingLoudness = false;
            StateHasChanged();
        }
    }

    void CreatePlaylistFromSelectedTracks(List<TrackItem> tracks)
    {
        if (tracks.Count == 0) return;
        string baseName = ActivePlaylist is { } ap ? string.Format(Strings.SelectionPlaylistSuffixFormat, ap.Name) : Strings.SelectedTracksDefaultName;
        var created = PlaylistService.CreatePlaylistFromTracks(baseName, tracks);
        PlaylistService.SetActivePlaylist(created);
        ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
    }

    void ToggleSkipSilence()
    {
        AppSettings.SkipSilenceEnabled.Value = !AppSettings.SkipSilenceEnabled.Value;
        ApplicationServices.SaveSettings();
        ShowToast(AppSettings.SkipSilenceEnabled.Value ? Strings.ToastSkipSilenceOn : Strings.ToastSkipSilenceOff);
    }

    void ToggleSeekWaveform()
    {
        AppSettings.ShowSeekWaveform.Value = !AppSettings.ShowSeekWaveform.Value;
        ApplicationServices.SaveSettings();
        ShowToast(AppSettings.ShowSeekWaveform.Value ? Strings.ToastSeekWaveformOn : Strings.ToastSeekWaveformOff);
    }

    void ToggleAutoNormalizeLoudness()
    {
        AppSettings.AutoNormalizeLoudness.Value = !AppSettings.AutoNormalizeLoudness.Value;
        ApplicationServices.SaveSettings();
        ShowToast(AppSettings.AutoNormalizeLoudness.Value ? Strings.ToastAutoRmsOn : Strings.ToastAutoRmsOff);
    }

    void SyncTaskbarIndicator()
    {
        var cur = AudioEngine.CurrentTrack;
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

    void QuickAddCurrentToPlaylist(PlaylistDocument target)
    {
        TrackItem? candidate = AudioEngine.CurrentTrack ?? SelectedTrack;
        if (candidate is null) { ShowToast(Strings.ToastPickOrPlayTrackFirst); return; }
        AddSpecificTrackToPlaylist(candidate, target);
    }

    void AddSpecificTrackToPlaylist(TrackItem track, PlaylistDocument target)
    {
        bool added = PlaylistService.AddTrack(target, track);
        ShowToast(added ? $"'{track.DisplayTitle}' → {target.Name}" : string.Format(Strings.ToastAlreadyInPlaylist, target.Name));
    }

    void MoveTracksToAnotherPlaylist(List<TrackItem> tracks, int fallbackIndex, PlaylistDocument target)
    {
        if (ActivePlaylist is null || ReferenceEquals(ActivePlaylist, target) || tracks.Count == 0) return;
        PlaylistService.AddTracks(target, tracks, preventDuplicates: true);
        if (tracks.Count > 1)
            PlaylistService.RemoveTracks(ActivePlaylist, tracks);
        else if (fallbackIndex >= 0 && fallbackIndex < ActivePlaylist.TrackCount)
            PlaylistService.RemoveTrackAt(ActivePlaylist, fallbackIndex);
        ShowToast(tracks.Count > 1
            ? string.Format(Strings.ToastTracksMovedCountFormat, tracks.Count, target.Name)
            : string.Format(Strings.ToastSingleTrackMovedFormat, tracks[0].DisplayTitle, target.Name));
    }

    void OnSearchChanged(string value)
    {
        SearchQuery = value ?? string.Empty;
        RefreshFilteredTracks();
    }

    int _recentSearchCursor = -1;

    void OnTrackSearchDblClick()
    {
        if (!string.IsNullOrEmpty(SearchQuery)) return;
        var recent = PlaylistService.RecentSearches;
        if (recent.Count == 0) return;
        _recentSearchCursor = 0;
        SearchQuery = recent[0];
        PlaylistService.SetTrackSearchQuery(recent[0]);
        RefreshFilteredTracks();
    }

    async Task OnTrackSearchKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "ArrowUp" || e.Key == "ArrowDown")
        {
            var recent = PlaylistService.RecentSearches;
            if (recent.Count == 0) return;
            if (e.Key == "ArrowUp")
                _recentSearchCursor = Math.Min(_recentSearchCursor + 1, recent.Count - 1);
            else
                _recentSearchCursor = _recentSearchCursor <= 0 ? -1 : _recentSearchCursor - 1;
            string nextQuery = _recentSearchCursor >= 0 ? recent[_recentSearchCursor] : string.Empty;
            SearchQuery = nextQuery;
            PlaylistService.SetTrackSearchQuery(nextQuery);
            RefreshFilteredTracks();
            return;
        }
        if (e.Key == "Escape")
        {
            _recentSearchCursor = -1;
            if (!string.IsNullOrEmpty(SearchQuery))
            {
                PlaylistService.RecordRecentSearch(SearchQuery);
                OnSearchChanged(string.Empty);
            }
            return;
        }
        if (e.Key == "Enter")
        {
            _recentSearchCursor = -1;
            PlaylistService.RecordRecentSearch(SearchQuery);
            if (e.ShiftKey && FilteredTracks.Count > 0)
            {
                CreatePlaylistFromFilteredTracks();
                return;
            }
            if (e.CtrlKey && FilteredTracks.Count > 0)
            {
                AudioEngine.EnqueueUpNextRange(FilteredTracks);
                ShowToast(string.Format(Strings.ToastSearchResultsEnqueuedFormat, FilteredTracks.Count));
                return;
            }
            var first = FilteredTracks.FirstOrDefault(t => !t.IsMissing) ?? FilteredTracks.FirstOrDefault();
            if (first is not null)
                await PlayTrackFromActivePlaylistAsync(first);
        }
    }

    async Task OnHistorySearchKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") { ClosePanelWindow(LayoutService.PanelHistory); return; }
        if (e.Key == "Enter")
        {
            var first = GetFilteredHistoryEntries().FirstOrDefault();
            if (first is not null)
                await AudioEngine.PlayTrackAsync(first.Track);
        }
    }

    void OnTrackerOrderWheel(WheelEventArgs e)
    {
        StepTrackerOrder(e.DeltaY < 0 ? -1 : +1);
    }

    void MoveTrackInActive(int fromIdx, int toIdx)
    {
        if (ActivePlaylist is null) return;
        PlaylistService.MoveTrack(ActivePlaylist, fromIdx, toIdx);
    }

    void OnTrackRowClick(MouseEventArgs e, TrackItem track)
    {
        if (e.AltKey)
        {
            OpenTrackInspector(track);
            return;
        }
        if (e.CtrlKey)
            PlaylistService.ToggleTrackSelection(track);
        else if (e.ShiftKey)
            PlaylistService.SelectTrackRange(FilteredTracks, track);
        else
            PlaylistService.SetSelectedTrack(track);
    }

    void OnTrackRowAuxClick(MouseEventArgs e, TrackItem track)
    {
        if (e.Button != 1) return;
        if (e.ShiftKey)
        {
            AudioEngine.EnqueueUpNext(track);
            ShowToast(string.Format(Strings.ToastEnqueuedEndFormat, track.DisplayTitle));
            return;
        }
        AudioEngine.PlayNextInQueue(track);
        ShowToast(string.Format(Strings.ToastPlayNextFormat, track.DisplayTitle));
    }

    void OnPlaylistSlotWheel(WheelEventArgs e, PlaylistDocument pl)
    {
        int cur = pl.HotkeySlot ?? 0; // 0 = unset, 1..9 = slot
        int next = (cur + (e.DeltaY < 0 ? 1 : -1) + 10) % 10;
        PlaylistService.SetHotkeySlot(pl, next == 0 ? null : next);
        ShowToast(next == 0 ? string.Format(Strings.ToastHotkeyRemovedFormat, pl.Name) : string.Format(Strings.ToastHotkeyAssignedFormat, pl.Name, next));
    }

    void OnPlaylistRowAuxClick(MouseEventArgs e, PlaylistDocument pl)
    {
        if (e.Button != 1) return;
        var snap = pl.GetTracksSnapshot();
        if (e.ShiftKey)
        {
            if (snap.Length == 0) { ShowToast(string.Format(Strings.ToastPlaylistIsEmptyFormat, pl.Name)); return; }
            AudioEngine.EnqueueUpNextRange(snap);
            ShowToast(string.Format(Strings.ToastPlaylistEnqueuedFormat, pl.Name, snap.Length));
            return;
        }
        if (AudioEngine.CurrentTrack is null && SelectedTrack is null && snap.Length > 0)
        {
            _ = PlayPlaylistFromStartAsync(pl);
            return;
        }
        QuickAddCurrentToPlaylist(pl);
    }

    static string FormatSelectionSummary()
    {
        int cnt = PlaylistService.SelectedTracks.Count;
        double sec = 0;
        foreach (var t in PlaylistService.SelectedTracks)
            if (t.DurationSeconds > 0) sec += t.DurationSeconds;
        return sec >= 1.0
            ? string.Format(Strings.SelectionSummaryDurFormat, cnt, TrackItem.FormatTime(TimeSpan.FromSeconds(sec)))
            : string.Format(Strings.SelectionSummaryCountFormat, cnt);
    }

    void SetCategoryFilter(AudioFormatCategory? category) => PlaylistService.SetTrackCategoryFilter(category);

    void ToggleCategoryFilter(AudioFormatCategory category)
    {
        if (ActiveCategoryFilter == category)
            ClearTrackFilters();
        else
            SetCategoryFilter(category);
    }

    void ToggleRatingFilter(int rating)
    {
        string tok = $"r>={rating}";
        if (string.Equals(SearchQuery.Trim(), tok, StringComparison.OrdinalIgnoreCase))
            SearchQuery = string.Empty;
        else
            SearchQuery = tok;
        ShowToast(string.IsNullOrEmpty(SearchQuery) ? Strings.ToastRatingFilterCleared : string.Format(Strings.ToastRatingFilterFormat, rating));
    }

    void OnTrackArtistClick(MouseEventArgs e, string artist)
    {
        if (e.ShiftKey)
        {
            CreatePlaylistFromSameArtist(artist);
            return;
        }
        ToggleArtistFilter(artist);
    }

    void CreatePlaylistFromSameArtist(string artist)
    {
        string clean = artist.Trim();
        if (clean.Length == 0) return;
        _ = RunUiBoundaryAsync("CreateArtistPlaylist", async () =>
        {
            var created = await Task.Run(() =>
            {
                HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
                List<TrackItem> matches = [];
                foreach (var pl in PlaylistService.Playlists)
                {
                    foreach (var t in pl.GetTracksSnapshot())
                    {
                        if (!string.IsNullOrWhiteSpace(t.Artist) &&
                            t.Artist.Equals(clean, StringComparison.OrdinalIgnoreCase) &&
                            seen.Add(t.FilePath))
                        {
                            matches.Add(t);
                        }
                    }
                }
                return matches.Count > 0 ? PlaylistService.CreatePlaylistFromTracks(clean, matches) : null;
            });

            SafeUiInvoke(() =>
            {
                if (created is null) { ShowToast(string.Format(Strings.ToastNoTracksForArtistFormat, clean)); return; }
                PlaylistService.SetActivePlaylist(created);
                ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
                StateHasChanged();
            });
        });
    }

    void ToggleArtistFilter(string artist)
    {
        string a = artist.Trim();
        if (a.Length == 0) return;
        if (string.Equals(SearchQuery.Trim(), a, StringComparison.OrdinalIgnoreCase))
            SearchQuery = string.Empty;
        else
            SearchQuery = a;
        ShowToast(string.IsNullOrEmpty(SearchQuery) ? Strings.ToastArtistFilterCleared : string.Format(Strings.ToastArtistFilterFormat, a));
    }

    void OnTrackFolderClick(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            CreatePlaylistFromSameFolder(track);
            return;
        }
        string fld = track.FolderName.Trim();
        if (fld.Length == 0) return;
        if (string.Equals(SearchQuery.Trim(), fld, StringComparison.OrdinalIgnoreCase))
            SearchQuery = string.Empty;
        else
            SearchQuery = fld;
        ShowToast(string.IsNullOrEmpty(SearchQuery) ? Strings.ToastFolderFilterCleared : string.Format(Strings.ToastFolderFilterFormat, fld));
    }

    void JumpFromLibraryStatsHighRated()
    {
        if (ActivePlaylist is null || !ActivePlaylist.GetTracksSnapshot().Any(static t => t.Rating >= 4))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(static p => p.GetTracksSnapshot().Count(static t => t.Rating >= 4))
                .FirstOrDefault(static p => p.GetTracksSnapshot().Any(static t => t.Rating >= 4));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        SetHighRatedOnlyFilter(true);
    }

    void JumpFromLibraryStatsMostPlayed()
    {
        if (ActivePlaylist is null || !ActivePlaylist.GetTracksSnapshot().Any(static t => t.PlayCount > 0))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(static p => p.GetTracksSnapshot().Sum(static t => t.PlayCount))
                .FirstOrDefault(static p => p.GetTracksSnapshot().Any(static t => t.PlayCount > 0));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        SortActiveByColumn("plays");
    }

    void EnqueueFilteredHistory()
    {
        var tracks = GetFilteredHistoryEntries().Select(e => e.Track).ToList();
        if (tracks.Count == 0) return;
        AudioEngine.EnqueueUpNextRange(tracks);
        ShowToast(string.Format(Strings.ToastHistoryEnqueuedFormat, tracks.Count));
    }

    void AddFilteredHistoryToActivePlaylist()
    {
        if (ActivePlaylist is not { } pl) return;
        var tracks = GetFilteredHistoryEntries().Select(e => e.Track).ToList();
        if (tracks.Count == 0) return;
        int added = PlaylistService.AddTracks(pl, tracks, preventDuplicates: true);
        ShowToast(added > 0
            ? string.Format(Strings.ToastHistoryAddedToPlFormat, added, pl.Name)
            : string.Format(Strings.ToastHistoryAlreadyInPlFormat, pl.Name));
    }

    void RestartCurrentTrack()
    {
        if (AudioEngine.CurrentTrack is null)
        {
            TogglePlayPause();
            return;
        }
        if (AudioEngine.CanSeek) AudioEngine.Seek(TimeSpan.Zero);
        if (!AudioEngine.IsPlaying) TogglePlayPause();
        ShowToast(Strings.ToastRestartedFromZero);
    }

    void SeekRandomPosition()
    {
        if (!AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(4)) return;
        double ratio = RandomNumberGenerator.GetInt32(10, 86) / 100.0;
        AudioEngine.SeekNormalized(ratio);
        ShowToast(string.Format(Strings.ToastRandomSeekPosFormat, TrackItem.FormatTime(AudioEngine.Position), (int)Math.Round(ratio * 100)));
    }

    void CreatePlaylistFromHistory()
    {
        if (AudioEngine.HistoryEntries.Count == 0) return;
        var tracks = GetFilteredHistoryEntries().Select(e => e.Track).ToList();
        if (tracks.Count == 0) return;
        var created = PlaylistService.CreatePlaylistFromTracks(string.Format(Strings.SessionHistoryPlaylistFormat, DateTime.Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)), tracks);
        PlaylistService.SetActivePlaylist(created);
        ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
    }

    IEnumerable<AudioEngine.PlaybackHistoryEntry> GetFilteredHistoryEntries()
    {
        string q = HistorySearchQuery.Trim();
        if (q.Length == 0) return AudioEngine.HistoryEntries;
        return AudioEngine.HistoryEntries.Where(e =>
            e.Track.DisplayTitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            (e.Track.Artist?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
            e.Track.FormatBadge.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    void OpenSearchOperatorsContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Section(Strings.MenuSearchOpsSection),
            ContextMenuItem.Cmd(Strings.MenuSearchOpExt, () => AppendSearchOperator("fmt:xm"), "fmt:"),
            ContextMenuItem.Cmd(Strings.MenuSearchOpCat, () => AppendSearchOperator("cat:keygen"), "cat:"),
            ContextMenuItem.Cmd(Strings.MenuSearchOpHighRated, () => AppendSearchOperator("r>=4"), "r>="),
            ContextMenuItem.Cmd(Strings.MenuSearchOpLong, () => AppendSearchOperator("dur>3m"), "dur>"),
            ContextMenuItem.Cmd(Strings.MenuSearchOpShort, () => AppendSearchOperator("dur<2m"), "dur<"),
            ContextMenuItem.Cmd(Strings.MenuSearchOpUnprobed, () => AppendSearchOperator("dur:0"), "dur:0"),
            ContextMenuItem.Cmd(Strings.MenuSearchOpSmall, () => AppendSearchOperator("size<200kb"), "size<"),
            ContextMenuItem.Cmd(Strings.MenuSearchOpLarge, () => AppendSearchOperator("size>5mb"), "size>"),
            ContextMenuItem.Cmd(Strings.MenuSearchOpRecent7d, () => AppendSearchOperator("age<7d"), "age<"),
            ContextMenuItem.Cmd(Strings.MenuSearchOpFrequent, () => AppendSearchOperator("pc>=3"), "pc>="),
            ContextMenuItem.Cmd(Strings.MenuSearchOpUnplayed, () => AppendSearchOperator("unplayed"), "pc:0"),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuSearchOpHasBm, () => AppendSearchOperator("has:bm")),
            ContextMenuItem.Cmd(Strings.MenuSearchOpHasNote, () => AppendSearchOperator("has:note")),
            ContextMenuItem.Cmd(Strings.MenuSearchOpHasRating, () => AppendSearchOperator("has:rating")),
            ContextMenuItem.Cmd(Strings.MenuSearchOpHasPlays, () => AppendSearchOperator("has:plays")),
            ContextMenuItem.Cmd(Strings.MenuSearchOpHasGain, () => AppendSearchOperator("has:gain")),
            ContextMenuItem.Cmd(Strings.MenuSearchOpBoostedGain, () => AppendSearchOperator("gain>0"), "gain>"),
            ContextMenuItem.Cmd(Strings.MenuSearchOpHasGuid, () => AppendSearchOperator("has:guid")),
            ContextMenuItem.Cmd(Strings.MenuSearchOpNoArtist, () => AppendSearchOperator("-has:artist")),
            ContextMenuItem.Cmd(Strings.MenuSearchOpSinglePl, () => AppendSearchOperator("pl:1"), "pl:1"),
            ContextMenuItem.Cmd(Strings.MenuSearchOpMultiPl, () => AppendSearchOperator("pl>=2"), "pl>=2"),
            ContextMenuItem.Cmd(Strings.MenuSearchOpSidecar, () => AppendSearchOperator("has:sidecar"), "sidecar"),
            ContextMenuItem.Cmd(Strings.MenuSearchOpMissing, () => AppendSearchOperator("missing")),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(string.Format(Strings.MenuPlaylistFromSearchFormat, FilteredTracks.Count), CreatePlaylistFromFilteredTracks, disabled: string.IsNullOrWhiteSpace(SearchQuery) || FilteredTracks.Count == 0),
            ContextMenuItem.Cmd(Strings.MenuClearSearch, () => { PlaylistService.RecordRecentSearch(SearchQuery); SearchQuery = string.Empty; ShowToast(Strings.ToastSearchCleared); }, disabled: string.IsNullOrWhiteSpace(SearchQuery))
        ];
        if (PlaylistService.RecentSearches.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section(Strings.MenuRecentSearchesSection));
            foreach (string prev in PlaylistService.RecentSearches)
            {
                string capQ = prev;
                items.Add(ContextMenuItem.Cmd($"↺ {capQ}", () => { SearchQuery = capQ; ShowToast(string.Format(Strings.ToastSearchAppliedFormat, capQ)); }));
            }
        }
        OpenContextMenu(e, Strings.MenuSearchOpsHeader, items);
    }

    void AppendSearchOperator(string op)
    {
        string cur = SearchQuery.Trim();
        var tokens = cur.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        int existingIdx = tokens.FindIndex(t => string.Equals(t, op, StringComparison.OrdinalIgnoreCase));
        if (existingIdx >= 0)
            tokens.RemoveAt(existingIdx);
        else
            tokens.Add(op);
        SearchQuery = string.Join(' ', tokens);
        PlaylistService.RecordRecentSearch(SearchQuery);
        ShowToast(string.IsNullOrEmpty(SearchQuery) ? Strings.ToastSearchCleared : string.Format(Strings.ToastFilterQueryFormat, SearchQuery));
    }

    void StepActivePlaylist(int delta)
    {
        var list = PlaylistService.Playlists;
        if (list.Count < 2) return;
        int curIdx = ActivePlaylist is null ? 0 : list.ToList().IndexOf(ActivePlaylist);
        if (curIdx < 0) curIdx = 0;
        int nextIdx = (curIdx + delta + list.Count) % list.Count;
        var next = list[nextIdx];
        PlaylistService.SetActivePlaylist(next);
        ShowToast($"Playlist: {next.Name} ({next.TrackCount})");
    }

    void MoveSelectedTrackBy(int delta)
    {
        if (ActivePlaylist is null || SelectedTrack is null) return;
        var snap = ActivePlaylist.GetTracksSnapshot();
        if (snap.Length < 2) return;
        int idx = Array.IndexOf(snap, SelectedTrack);
        if (idx < 0) return;
        int target = Math.Clamp(idx + delta, 0, snap.Length - 1);
        if (target == idx) return;
        PlaylistService.MoveTrack(ActivePlaylist, idx, target);
        ShowToast(string.Format(delta < 0 ? Strings.ToastMovedUpFormat : Strings.ToastMovedDownFormat, target + 1));
    }

    void MoveSelectedTracksToEdge(bool toTop)
    {
        if (ActivePlaylist is null || ActivePlaylist.TrackCount < 2) return;
        var targets = PlaylistService.SelectedTracks.Count > 0
            ? PlaylistService.SelectedTracks.ToList()
            : (SelectedTrack is { } sel ? [sel] : []);
        if (targets.Count == 0) return;
        if (PlaylistService.MoveTracksToEdge(ActivePlaylist, targets, toTop))
            ShowToast(toTop ? Strings.ToastMovedToTopUndo : Strings.ToastMovedToBottomUndo);
    }

    Task OnTrackRowDblClickAsync(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            AudioEngine.PlayNextInQueue(track);
            ShowToast(string.Format(Strings.ToastPlayNextFormat, track.DisplayTitle));
            return Task.CompletedTask;
        }
        return PlayTrackFromActivePlaylistAsync(track);
    }

    async Task PlayRandomInActivePlaylistAsync()
    {
        var pool = FilteredTracks.Where(t => !t.IsMissing).ToList();
        if (pool.Count == 0 && ActivePlaylist is not null)
            pool = ActivePlaylist.GetTracksSnapshot().Where(static t => !t.IsMissing).ToList();
        if (pool.Count == 0) { ShowToast(Strings.ToastNoPlayableInActive); return; }
        if (pool.Count > 1 && AudioEngine.CurrentTrack is { } cur)
            pool.RemoveAll(t => string.Equals(t.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase));
        var pick = pool[RandomNumberGenerator.GetInt32(pool.Count)];
        await PlayTrackFromActivePlaylistAsync(pick);
        ShowToast(string.Format(Strings.ToastRandomFromListFormat, pick.DisplayTitle));
    }

    void OnPlaylistSearchKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") { PlaylistSearchQuery = string.Empty; return; }
        if (e.Key != "Enter" || string.IsNullOrWhiteSpace(PlaylistSearchQuery)) return;
        string q = PlaylistSearchQuery.Trim();
        var match = PlaylistService.Playlists.FirstOrDefault(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            PlaylistService.SetActivePlaylist(match);
            PlaylistSearchQuery = string.Empty;
            ShowToast(string.Format(Strings.ToastPlaylistOpenedSimpleFormat, match.Name));
        }
    }

    void HandleEscapeKey()
    {
        if (ActiveContextMenu is not null) { ActiveContextMenu = null; return; }
        if (IsWindowOpen(LayoutService.PanelDialog)) { DialogWindowState.CloseCompactDialog(); return; }
        if (IsWindowOpen(LayoutService.PanelPalette)) { ClosePanelWindow(LayoutService.PanelPalette); return; }
        foreach (string eph in new[] { LayoutService.PanelShortcuts, LayoutService.PanelPlaylistStats, LayoutService.PanelLibraryStats, LayoutService.PanelQueue, LayoutService.PanelHistory })
        {
            if (IsWindowOpen(eph))
            {
                ClosePanelWindow(eph);
                return;
            }
        }
        if (PlaylistService.SelectedTracks.Count > 1) { PlaylistService.ClearTrackSelection(); return; }
        if (HasActiveTrackFilter || !string.IsNullOrWhiteSpace(SearchQuery))
        {
            ClearTrackFilters();
            SearchQuery = string.Empty;
            ShowToast(Strings.ToastFiltersCleared);
            return;
        }
        PlaylistService.ClearTrackSelection();
    }

    void OnFormatBadgeClick(MouseEventArgs e, TrackItem track)
    {
        if (e.AltKey && !string.IsNullOrWhiteSpace(track.Extension))
        {
            CreatePlaylistFromSameExtension(track.Extension);
            return;
        }
        if (e.ShiftKey)
        {
            string tok = "fmt:" + track.Extension.TrimStart('.').ToLowerInvariant();
            if (string.Equals(SearchQuery.Trim(), tok, StringComparison.OrdinalIgnoreCase))
                SearchQuery = string.Empty;
            else
                SearchQuery = tok;
            ShowToast(string.IsNullOrEmpty(SearchQuery) ? Strings.ToastExtFilterCleared : string.Format(Strings.ToastExtFilterFormat, track.FormatBadge));
            return;
        }
        ToggleCategoryFilter(track.Category);
    }

    void CreatePlaylistFromSameExtension(string extension)
    {
        string clean = extension.Trim().TrimStart('.').ToLowerInvariant();
        if (clean.Length == 0) return;
        _ = RunUiBoundaryAsync("CreateExtensionPlaylist", async () =>
        {
            var created = await Task.Run(() =>
            {
                HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
                List<TrackItem> matches = [];
                foreach (var pl in PlaylistService.Playlists)
                {
                    foreach (var t in pl.GetTracksSnapshot())
                    {
                        if (t.Extension.TrimStart('.').Equals(clean, StringComparison.OrdinalIgnoreCase) && seen.Add(t.FilePath))
                            matches.Add(t);
                    }
                }
                return matches.Count > 0 ? PlaylistService.CreatePlaylistFromTracks(string.Format(Strings.ExtCollectionPlaylistFormat, clean.ToUpperInvariant()), matches) : null;
            });

            SafeUiInvoke(() =>
            {
                if (created is null) { ShowToast(string.Format(Strings.ToastNoTracksWithExtFormat, clean.ToUpperInvariant())); return; }
                PlaylistService.SetActivePlaylist(created);
                ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
                StateHasChanged();
            });
        });
    }

    static string SanitizeTooltipTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        Span<char> buf = raw.Length <= 256 ? stackalloc char[raw.Length] : new char[raw.Length];
        int len = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];
            var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat is System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.Control)
                continue;
            buf[len++] = c;
        }
        return new string(buf[..len]).Trim();
    }

    static string BuildButtonTooltip(string actionId, string label)
    {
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

    void OnNoteTagClick(MouseEventArgs e, string note)
    {
        if (e.ShiftKey)
        {
            CreatePlaylistFromHashTag(note);
            return;
        }
        ToggleNoteTagFilter(note);
    }

    void CreatePlaylistFromHashTag(string note)
    {
        string token = note.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(static w => w.StartsWith('#') && w.Length > 1) ?? note.Trim();
        if (token.Length == 0) return;

        _ = RunUiBoundaryAsync("CreateHashTagPlaylist", async () =>
        {
            var created = await Task.Run(() =>
            {
                HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
                List<TrackItem> matches = [];
                foreach (var pl in PlaylistService.Playlists)
                {
                    foreach (var t in pl.GetTracksSnapshot())
                    {
                        if (!string.IsNullOrWhiteSpace(t.Note) &&
                            t.Note.Contains(token, StringComparison.OrdinalIgnoreCase) &&
                            seen.Add(t.FilePath))
                        {
                            matches.Add(t);
                        }
                    }
                }
                return matches.Count > 0 ? PlaylistService.CreatePlaylistFromTracks(token, matches) : null;
            });

            SafeUiInvoke(() =>
            {
                if (created is null) { ShowToast(string.Format(Strings.ToastNoTracksWithTagFormat, token)); return; }
                PlaylistService.SetActivePlaylist(created);
                ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
                StateHasChanged();
            });
        });
    }

    static long _cachedLibraryHashTagsRevision = -1;
    static List<(string Tag, int Count)> _cachedLibraryHashTags = [];

    static List<(string Tag, int Count)> ExtractAllLibraryHashTags()
    {
        long rev = PlaylistService.PlaylistsRevision;
        if (_cachedLibraryHashTagsRevision == rev)
            return _cachedLibraryHashTags;

        Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> seenTracks = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in PlaylistService.Playlists)
        {
            foreach (var t in pl.GetTracksSnapshot())
            {
                if (!seenTracks.Add(t.FilePath)) continue;
                foreach (string word in TrackSearchService.ExtractHashTags(t.Note))
                    counts[word] = counts.TryGetValue(word, out int c) ? c + 1 : 1;
            }
        }
        var computed = counts.OrderByDescending(static kv => kv.Value).ThenBy(static kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(8).Select(static kv => (kv.Key, kv.Value)).ToList();
        _cachedLibraryHashTags = computed;
        _cachedLibraryHashTagsRevision = rev;
        return computed;
    }

    void OpenDecoderMetaContextMenu(MouseEventArgs e, TrackItem cur)
    {
        string loadPart = AudioEngine.LastLoadElapsedMs > 0 ? $" · {AudioEngine.LastLoadElapsedMs:F0}ms" : string.Empty;
        string techLine = $"{cur.DisplayTitle} [{cur.FormatBadge} · {FormatCatalog.GetCategoryDisplayName(cur.Category)} · {AudioEngine.ActiveDecoderName}{loadPart}]";
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd(Strings.PaletteTrackerWinTitle, () => ToggleWindow(LayoutService.PanelTracker), "T", isChecked: IsWindowOpen(LayoutService.PanelTracker)),
            ContextMenuItem.Cmd(Strings.PaletteEqWinTitle, () => ToggleWindow(LayoutService.PanelEq), "X", isChecked: IsWindowOpen(LayoutService.PanelEq)),
            ContextMenuItem.Sep(),
            ContextMenuItem.CmdAsync(Strings.MenuMeasureTrackLoudness, () => AnalyzeInspectedTrackLoudnessAsync(cur), disabled: IsAnalyzingLoudness || cur.IsMissing),
            ContextMenuItem.CmdAsync(Strings.MenuExportTrackWav, () => ExportTrackToWavAsync(cur, null, null), disabled: cur.IsMissing),
            ContextMenuItem.Cmd(Strings.MenuTrackInfoGuid, () => OpenTrackInspector(cur), "I"),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuCopyDecoderInfo, () =>
            {
                WindowHostBridge.CopyTextToClipboard?.Invoke(techLine);
                ShowToast(Strings.ToastDecoderInfoCopied);
            })
        ];
        OpenContextMenu(e, AudioEngine.ActiveDecoderName, items);
    }

    void ToggleNoteTagFilter(string note)
    {
        string token = note.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(w => w.StartsWith('#') && w.Length > 1) ?? note.Trim();
        if (token.Length == 0) return;
        if (string.Equals(SearchQuery.Trim(), token, StringComparison.OrdinalIgnoreCase))
            SearchQuery = string.Empty;
        else
            SearchQuery = token;
        RefreshFilteredTracks();
    }

    static List<(string Tag, int Count)> ExtractTopHashTags(PlaylistDocument? pl)
    {
        if (pl is null || pl.TrackCount == 0) return [];
        Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
        foreach (var t in pl.GetTracksSnapshot())
        {
            foreach (string word in TrackSearchService.ExtractHashTags(t.Note))
                counts[word] = counts.TryGetValue(word, out int c) ? c + 1 : 1;
        }
        return counts.OrderByDescending(static kv => kv.Value).ThenBy(static kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(8).Select(static kv => (kv.Key, kv.Value)).ToList();
    }

    async Task EnrichActivePlaylistMetadataAsync()
    {
        if (ActivePlaylist is null) return;
        int beforeKnown = ActivePlaylist.GetTracksSnapshot().Count(static t => t.DurationSeconds > 0);
        ShowToast(Strings.ToastScanningDurationsArtists);
        await PlaylistService.EnrichPlaylistMetadataAsync(ActivePlaylist);
        int afterKnown = ActivePlaylist.GetTracksSnapshot().Count(static t => t.DurationSeconds > 0);
        int updated = Math.Max(0, afterKnown - beforeKnown);
        ShowToast(updated > 0 ? string.Format(Strings.ToastDurationsUpdatedCountFormat, updated) : Strings.ToastAllDurationsUpToDate);
        StateHasChanged();
    }

    async Task AnalyzePlaylistLoudnessFromMenuAsync(PlaylistDocument? pl)
    {
        if (pl is null || IsAnalyzingLoudness) return;
        IsAnalyzingLoudness = true;
        ShowToast(string.Format(Strings.ToastMeasuringPlaylistLoudnessFormat, pl.Name));
        StateHasChanged();
        try
        {
            var (analyzed, updated) = await PlaylistService.AnalyzePlaylistLoudnessAsync(pl);
            ShowToast(string.Format(Strings.ToastPlaylistLoudnessDoneFormat, analyzed, updated));
        }
        finally
        {
            IsAnalyzingLoudness = false;
            StateHasChanged();
        }
    }

    void SetMissingOnlyFilter(bool on) => PlaylistService.SetTrackMissingOnlyFilter(on);

    void SetHighRatedOnlyFilter(bool on) => PlaylistService.SetTrackHighRatedOnlyFilter(on);

    void ClearTrackFilters() => PlaylistService.ClearTrackFilters();

    static void OpenPlaylistStatsModal(PlaylistDocument pl) => DialogWindowState.OpenPlaylistStats(pl);

    static void OpenLibraryOverviewModal() => DialogWindowState.OpenLibraryStats();

    void SortActiveByColumn(string col)
    {
        if (ActivePlaylist is null) return;
        if (col == "index")
        {
            ActiveTrackSortKey = string.Empty;
            RefreshFilteredTracks(force: true);
            StateHasChanged();
            return;
        }

        string key = col switch
        {
            "trackNo" => ActiveTrackSortKey == "trackNo-asc" ? "trackNo-desc" : "trackNo-asc",
            "title" => ActiveTrackSortKey == "title-asc" ? "title-desc" : "title-asc",
            "artist" => ActiveTrackSortKey == "artist" ? "artist-desc" : "artist",
            "album" => ActiveTrackSortKey == "album-asc" ? "album-desc" : "album-asc",
            "folder" => ActiveTrackSortKey == "folder" ? "folder-desc" : "folder",
            "year" => ActiveTrackSortKey == "year-desc" ? "year-asc" : "year-desc",
            "added" or "date" => ActiveTrackSortKey == "added-desc" ? "added-asc" : "added-desc",
            "format" => ActiveTrackSortKey == "format" ? "format-desc" : "format",
            "category" => ActiveTrackSortKey == "category" ? "category-desc" : "category",
            "duration" => ActiveTrackSortKey == "duration" ? "duration-asc" : "duration",
            "bitrate" => ActiveTrackSortKey == "bitrate-desc" ? "bitrate-asc" : "bitrate-desc",
            "size" => ActiveTrackSortKey == "size-desc" ? "size-asc" : "size-desc",
            "rating" => ActiveTrackSortKey == "rating" ? "rating-asc" : "rating",
            "plays" => ActiveTrackSortKey == "plays" ? "plays-asc" : "plays",
            _ => string.Empty
        };

        // Non-destructive view sort: never alters the underlying playlist's saved track order!
        ActiveTrackSortKey = key;
        RefreshFilteredTracks(force: true);
        StateHasChanged();
    }

    Task ReverseActivePlaylistAsync() =>
        ActivePlaylist is { } ap
            ? RunUiBoundaryAsync("ReversePlaylist", async () =>
            {
                await PlaylistService.SortTracksAsync(ap, "reverse");
                SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastPlaylistReversedFormat, ap.Name)));
            })
            : Task.CompletedTask;

    void OpenColumnsContextMenu(MouseEventArgs e)
    {
        if (ActivePlaylist is not { } pl) return;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Section(Strings.MenuSortByColumnSection),
            ContextMenuItem.Cmd(Strings.MenuSortColTitle, () => SortActiveByColumn("title"), isChecked: ActiveTrackSortKey is "title-asc" or "title-desc"),
            ContextMenuItem.Cmd(Strings.MenuSortColArtist, () => SortActiveByColumn("artist"), isChecked: ActiveTrackSortKey is "artist" or "artist-desc"),
            ContextMenuItem.Cmd(Strings.MenuSortColFolder, () => SortActiveByColumn("folder"), isChecked: ActiveTrackSortKey is "folder" or "folder-desc"),
            ContextMenuItem.Cmd(Strings.MenuSortColDuration, () => SortActiveByColumn("duration"), isChecked: ActiveTrackSortKey is "duration" or "duration-asc"),
            ContextMenuItem.Cmd(Strings.MenuSortColSize, () => SortActiveByColumn("size"), isChecked: ActiveTrackSortKey is "size-desc" or "size-asc"),
            ContextMenuItem.Cmd(Strings.MenuSortColDate, () => SortActiveByColumn("date"), isChecked: ActiveTrackSortKey is "date-desc" or "date-asc"),
            ContextMenuItem.Cmd(Strings.MenuSortColFormat, () => SortActiveByColumn("format"), isChecked: ActiveTrackSortKey is "format" or "format-desc"),
            ContextMenuItem.Cmd(Strings.MenuSortColCategory, () => SortActiveByColumn("category"), isChecked: ActiveTrackSortKey is "category" or "category-desc"),
            ContextMenuItem.Cmd(Strings.MenuSortColRating, () => SortActiveByColumn("rating"), isChecked: ActiveTrackSortKey is "rating" or "rating-asc"),
            ContextMenuItem.Cmd(Strings.MenuSortColPlays, () => SortActiveByColumn("plays"), isChecked: ActiveTrackSortKey is "plays" or "plays-asc"),
            ContextMenuItem.Sep(),
            ContextMenuItem.CmdAsync(Strings.MenuReverseOrder, async () => { await PlaylistService.SortTracksAsync(pl, "reverse"); SafeUiInvoke(() => ShowToast(Strings.ToastListOrderReversedUndo)); }),
            ContextMenuItem.CmdAsync(Strings.MenuPermanentShuffle, async () => { await PlaylistService.SortTracksAsync(pl, "shuffle"); SafeUiInvoke(() => ShowToast(Strings.ToastListShuffledUndo)); }),
            ContextMenuItem.Cmd(PlaylistService.CanUndo ? string.Format(Strings.MenuUndoWithLabelFormat, PlaylistService.LastUndoLabel) : Strings.MenuUndoSimple, UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo)
        ];
        if (!string.IsNullOrWhiteSpace(SearchQuery) || ActiveCategoryFilter is not null || OnlyMissingFilter || OnlyHighRatedFilter)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuNewPlaylistFromFilteredFormat, FilteredTracks.Count), CreatePlaylistFromFilteredTracks, disabled: FilteredTracks.Count == 0));
            items.Add(ContextMenuItem.Cmd(Strings.MenuClearActiveFilters, ClearTrackFilters));
        }
        OpenContextMenu(e, Strings.MenuSortOptionsHeader, items);
    }

    async Task ScrollToPlayingTrackAsync()
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null) { ShowToast(Strings.NoTrackPlaying); return; }

        int idx = IndexedTracks.FindIndex(x => string.Equals(x.Track.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
        {
            var hostPl = PlaylistService.GetPlaylistsContaining(cur).FirstOrDefault();
            if (hostPl is not null)
            {
                PlaylistService.SetActivePlaylist(hostPl);
                ClearTrackFilters();
                SearchQuery = string.Empty;
                RefreshFilteredTracks();
                idx = IndexedTracks.FindIndex(x => string.Equals(x.Track.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase));
            }
        }
        if (idx >= 0)
        {
            PlaylistService.SetSelectedTrack(IndexedTracks[idx].Track);
            try
            {
                if (TracksScrollElement is not null)
                    await TracksScrollElement.ScrollToCenterAsync(idx * AppStyles.TrackRowHeightPx);
            }
            catch (Exception ex) { Log($"ScrollToPlayingTrack ScrollToCenterAsync failed: {ex.Message}", isRun: IsLogEnabled); }
            ShowToast(string.Format(Strings.ToastFocusedTrackFormat, cur.DisplayTitle));
        }
        else
        {
            ShowToast(Strings.ToastPlayingTrackNotInAnyPlaylist);
        }
    }

    static string GetCategoryShortName(AudioFormatCategory cat) => cat switch
    {
        AudioFormatCategory.Keygen => "Keygen",
        AudioFormatCategory.Console => Strings.CatShortConsole,
        AudioFormatCategory.Exotic => Strings.CatShortExotic,
        AudioFormatCategory.Telecom => "Codec2",
        AudioFormatCategory.Midi => "MIDI",
        AudioFormatCategory.Lossless => Strings.CatShortLossless,
        _ => Strings.CatShortDigital
    };

    void UndoLastPlaylistAction()
    {
        string? undone = PlaylistService.UndoLastAction();
        ShowToast(undone is not null ? string.Format(Strings.ToastUndoneFormat, undone) : Strings.ToastNothingToUndo);
    }

    void RedoLastPlaylistAction()
    {
        string? redone = PlaylistService.RedoLastAction();
        if (redone is not null)
            ShowToast(LocManager.Current == "tr" ? $"İleri alındı: {redone}" : $"Redone: {redone}");
        else
            ShowToast(LocManager.Current == "tr" ? "İleri alınacak işlem yok." : "Nothing to redo.");
    }

    async Task ShuffleActivePlaylistOrderAsync()
    {
        if (ActivePlaylist is not { } pl || pl.TrackCount < 2)
            return;
        await PlaylistService.SortTracksAsync(pl, "shuffle");
        SafeUiInvoke(() => ShowToast(Strings.ToastListShuffledUndo));
    }

    void CreatePlaylistFromSelectedTracks()
    {
        var list = PlaylistService.SelectedTracks.ToList();
        if (list.Count == 0) return;
        string baseName = ActivePlaylist is not null ? string.Format(Strings.SelectionPlaylistSuffixFormat, ActivePlaylist.Name) : Strings.NewSelectionDefaultName;
        var created = PlaylistService.CreatePlaylistFromTracks(baseName, list);
        PlaylistService.SetActivePlaylist(created);
        ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, list.Count));
    }

    void MoveSelectedTracksToNewPlaylist(List<TrackItem>? explicitTracks = null)
    {
        var source = ActivePlaylist;
        if (source is null) return;
        var list = explicitTracks ?? PlaylistService.SelectedTracks.ToList();
        if (list.Count == 0) return;
        string baseName = string.Format(Strings.MovedPlaylistSuffixFormat, source.Name);
        var created = PlaylistService.CreatePlaylistFromTracks(baseName, list);
        int removed = PlaylistService.RemoveTracks(source, list);
        PlaylistService.SetActivePlaylist(created);
        ShowToast(string.Format(Strings.ToastMovedToNewPlaylistFormat, created.Name, removed, source.Name));
    }

    void RemoveSelectedOrSingleTracks(int fallbackIndex)
    {
        if (ActivePlaylist is null) return;
        if (PlaylistService.SelectedTracks.Count > 1)
        {
            int n = PlaylistService.RemoveTracks(ActivePlaylist, PlaylistService.SelectedTracks.ToList());
            ShowToast(string.Format(Strings.ToastTracksRemovedUndoFormat, n));
        }
        else if (fallbackIndex >= 0 && fallbackIndex < ActivePlaylist.TrackCount)
        {
            PlaylistService.RemoveTrackAt(ActivePlaylist, fallbackIndex);
        }
    }

    void RemoveTrackFromActive(int index)
    {
        if (ActivePlaylist is null) return;
        PlaylistService.RemoveTrackAt(ActivePlaylist, index);
    }

    void DeduplicateActivePlaylist() => _ = DeduplicateActivePlaylistAsync();

    Task DeduplicateActivePlaylistAsync()
    {
        if (ActivePlaylist is not { } pl) return Task.CompletedTask;
        return RunUiBoundaryAsync("DeduplicateActivePlaylist", async () =>
        {
            int removed = await PlaylistService.RemoveDuplicatesAsync(pl);
            SafeUiInvoke(() => ShowToast(removed > 0 ? string.Format(Strings.ToastDuplicatesRemovedCountFormat, removed) : Strings.ToastNoDuplicates));
        });
    }

    void DeduplicateAllPlaylists() => _ = DeduplicateAllPlaylistsAsync();

    Task DeduplicateAllPlaylistsAsync() => RunUiBoundaryAsync("DeduplicateAllPlaylists", async () =>
    {
        var (lists, total) = await PlaylistService.RemoveDuplicatesAllPlaylistsAsync();
        SafeUiInvoke(() => ShowToast(total > 0 ? string.Format(Strings.ToastDedupAllDoneFormat, lists, total) : Strings.ToastNoDuplicatesInAnyPlaylist));
    });

    void RemoveMissingAllPlaylists() => _ = RemoveMissingAllPlaylistsAsync();

    Task RemoveMissingAllPlaylistsAsync() => RunUiBoundaryAsync("RemoveMissingAllPlaylists", async () =>
    {
        var (lists, total) = await PlaylistService.RemoveMissingAllPlaylistsAsync();
        SafeUiInvoke(() => ShowToast(total > 0 ? string.Format(Strings.ToastRemoveMissingAllDoneFormat, lists, total) : Strings.ToastNoMissingInAnyPlaylist));
    });

    void OnStereoWidthWheel(WheelEventArgs e)
    {
        int curIdx = 2; // default 100%
        float bestDiff = float.MaxValue;
        for (int i = 0; i < StereoWidthPresets.Length; i++)
        {
            float d = MathF.Abs(AudioEngine.Equalizer.StereoWidth - StereoWidthPresets[i].Width);
            if (d < bestDiff) { bestDiff = d; curIdx = i; }
        }
        int nextIdx = Math.Clamp(curIdx + (e.DeltaY < 0 ? 1 : -1), 0, StereoWidthPresets.Length - 1);
        if (nextIdx != curIdx)
            SetStereoWidth(StereoWidthPresets[nextIdx].Width);
    }

    async Task AddAudioFilesAsync()
    {
        if (WindowHostBridge.PickAudioFilesAsync is null) return;
        string[] paths = await WindowHostBridge.PickAudioFilesAsync();
        if (paths.Length > 0) await IngestDroppedOrPickedPathsAsync(paths);
    }

    async Task AddFolderFilesAsync()
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(folder)) await IngestDroppedOrPickedPathsAsync([folder]);
    }

    Task ImportExternalPlaylistAsync() => RunUiBoundaryAsync("ImportPlaylist", async () =>
    {
        if (WindowHostBridge.PickPlaylistFileAsync is null) return;
        string? file = await WindowHostBridge.PickPlaylistFileAsync();
        if (string.IsNullOrWhiteSpace(file)) return;
        var imported = await PlaylistService.ImportExternalPlaylistAsync(file);
        SafeUiInvoke(() =>
        {
            PlaylistService.SetActivePlaylist(imported);
            ShowToast(string.Format(Strings.ToastPlaylistImportedCountFormat, imported.Name, imported.TrackCount));
            StateHasChanged();
        });
    });

    Task ExportPlaylistM3u8Async(PlaylistDocument? pl) => RunUiBoundaryAsync("ExportM3u8", async () =>
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".m3u8");
        if (string.IsNullOrWhiteSpace(target)) return;
        await Task.Run(() => PlaylistService.ExportM3u8(pl, target));
        SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastExported, Path.GetFileName(target))));
    });

    Task ExportPlaylistMcpplAsync(PlaylistDocument? pl) => RunUiBoundaryAsync("ExportMcppl", async () =>
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, AppConstants.CustomPlaylistExtension);
        if (string.IsNullOrWhiteSpace(target)) return;
        await Task.Run(() => PlaylistService.ExportMcppl(pl, target));
        SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastExported, Path.GetFileName(target))));
    });

    Task ExportPlaylistPlsAsync(PlaylistDocument? pl) => RunUiBoundaryAsync("ExportPls", async () =>
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".pls");
        if (string.IsNullOrWhiteSpace(target)) return;
        await Task.Run(() => PlaylistService.ExportPls(pl, target));
        SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastExported, Path.GetFileName(target))));
    });

    Task ImportPlaylistsFromFolderAsync() => RunUiBoundaryAsync("ImportPlaylistsFolder", async () =>
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        var (imported, tracks) = await PlaylistService.ImportPlaylistsFromFolderAsync(folder);
        SafeUiInvoke(() => ShowToast(imported > 0 ? string.Format(Strings.ToastImportedFolderPlaylistsFormat, imported, tracks) : Strings.ToastNoPlaylistsFoundInFolder));
    });

    Task ExportAllPlaylistsM3u8Async() => RunUiBoundaryAsync("ExportAllM3u8", async () =>
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        var (exported, tracks) = await Task.Run(() => PlaylistService.ExportAllPlaylistsAsM3u8(folder));
        SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastExportedAllM3u8Format, exported, tracks)));
        WindowHostBridge.OpenInExplorer?.Invoke(folder);
    });

    Task ExportAllPlaylistsMcpplAsync() => RunUiBoundaryAsync("ExportAllMcppl", async () =>
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        var (exported, tracks) = await Task.Run(() => PlaylistService.ExportAllPlaylistsAsMcppl(folder));
        SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastExportedAllMcpplFormat, exported, tracks)));
        WindowHostBridge.OpenInExplorer?.Invoke(folder);
    });

    Task ExportPlaylistHtmlAsync(PlaylistDocument pl) => RunUiBoundaryAsync("ExportHtml", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".html");
        if (string.IsNullOrWhiteSpace(target)) return;
        int n = await Task.Run(() => PlaylistService.ExportAsHtml(pl, target));
        SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastExportedHtmlFormat, pl.Name, n)));
        WindowHostBridge.OpenInExplorer?.Invoke(target);
    });

    Task ExportPlaylistJsonAsync(PlaylistDocument pl) => RunUiBoundaryAsync("ExportJson", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".json");
        if (string.IsNullOrWhiteSpace(target)) return;
        int n = await Task.Run(() => PlaylistService.ExportAsJson(pl, target));
        SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastExportedJsonFormat, pl.Name, n)));
        WindowHostBridge.OpenInExplorer?.Invoke(target);
    });

    void CopyTrackNamesToClipboard(List<TrackItem> tracks)
    {
        if (tracks.Count == 0) return;
        string text = string.Join(Environment.NewLine, tracks.Select(t =>
            string.IsNullOrWhiteSpace(t.Artist) ? t.DisplayTitle : $"{t.Artist} - {t.DisplayTitle}"));
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast(tracks.Count == 1 ? string.Format(Strings.ToastCopiedItemFormat, tracks[0].DisplayTitle) : string.Format(Strings.ToastTrackNamesCopiedCountFormat, tracks.Count));
    }

    void CopyTrackPathsToClipboard(List<TrackItem> tracks)
    {
        if (tracks.Count == 0) return;
        string text = string.Join(Environment.NewLine, tracks.Select(t => t.FilePath));
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast(tracks.Count == 1 ? Strings.ToastFilePathCopied : string.Format(Strings.ToastFilePathsCopiedCountFormat, tracks.Count));
    }

    Task ExportPlaylistCsvAsync(PlaylistDocument pl) => RunUiBoundaryAsync("ExportCsv", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".csv");
        if (string.IsNullOrWhiteSpace(target)) return;
        int count = await Task.Run(() => PlaylistService.ExportAsCsv(pl, target));
        SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastExportedCsvFormat, count, Path.GetFileName(target))));
        WindowHostBridge.OpenInExplorer?.Invoke(target);
    });

    void OnSubsongWheel(WheelEventArgs e)
    {
        if (AudioEngine.SubsongCount <= 1) return;
        int delta = e.DeltaY < 0 ? -1 : 1;
        AudioEngine.StepSubsong(delta);
        ShowToast(string.Format(Strings.ToastSubsongRatioFormat, AudioEngine.CurrentSubsong + 1, AudioEngine.SubsongCount));
    }

    void OpenSubsongPickerMenu(MouseEventArgs e)
    {
        int total = AudioEngine.SubsongCount;
        if (total <= 1) return;
        List<ContextMenuItem> items = [ContextMenuItem.Section(string.Format(Strings.MenuSubsongSectionFormat, total))];
        int step = total > 32 ? (int)Math.Ceiling(total / 32.0) : 1;
        for (int i = 0; i < total; i += step)
        {
            int idx = i;
            items.Add(ContextMenuItem.Cmd(string.Format(Strings.MenuSubsongItemFormat, idx + 1), () =>
            {
                if (AudioEngine.SelectSubsong(idx))
                    ShowToast(string.Format(Strings.ToastSubsongRatioFormat, idx + 1, total));
            }, isChecked: AudioEngine.CurrentSubsong == idx));
        }
        OpenContextMenu(e, Strings.MenuSubsongHeader, items);
    }

    Task ExportPlaylistDplAsync(PlaylistDocument? pl) => RunUiBoundaryAsync("ExportDpl", async () =>
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".dpl");
        if (string.IsNullOrWhiteSpace(target)) return;
        await Task.Run(() => PlaylistService.ExportDpl(pl, target));
        SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastExportedDplFormat, Path.GetFileName(target))));
    });

    Task ExportMissingReportAsync(PlaylistDocument pl) => RunUiBoundaryAsync("ExportMissingReport", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync($"{pl.Name}_missing", ".txt");
        if (string.IsNullOrWhiteSpace(target)) return;
        int count = await Task.Run(() => PlaylistService.ExportMissingReport(pl, target));
        SafeUiInvoke(() => ShowToast(count > 0 ? string.Format(Strings.ToastMissingReportSingleDoneFormat, count, Path.GetFileName(target)) : Strings.ToastNoMissingTracks));
        if (count > 0) WindowHostBridge.OpenInExplorer?.Invoke(target);
    });

    static string GetAbLoopButtonLabel()
    {
        if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b)
            return $"{TrackItem.FormatTime(a)}–{TrackItem.FormatTime(b)}";
        if (AudioEngine.LoopA is { } onlyA)
            return $"A {TrackItem.FormatTime(onlyA)}";
        return "A-B";
    }

    static void OpenCacheFolder()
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

    static void OpenUserDataFolder()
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

    async Task PlayRandomDiscoveryAsync()
    {
        var pool = FilteredTracks.Where(static t => !t.IsMissing).ToList();
        if (pool.Count == 0)
            pool = PlaylistService.Playlists.SelectMany(static p => p.GetTracksSnapshot()).Where(static t => !t.IsMissing).DistinctBy(static t => t.FilePath, StringComparer.OrdinalIgnoreCase).ToList();
        if (pool.Count == 0) { ShowToast(Strings.ToastNoTracksToDiscover); return; }

        var recent = AudioEngine.History.Take(5).Select(static t => t.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = pool.Where(t => !recent.Contains(t.FilePath)).ToList();
        var pickFrom = fresh.Count > 0 ? fresh : pool;
        var chosen = pickFrom[RandomNumberGenerator.GetInt32(pickFrom.Count)];
        await AudioEngine.PlayFromListAsync(pool, chosen);
        ShowToast(string.Format(Strings.ToastDiscoveryFormat, chosen.DisplayTitle));
    }

    void HandleNativeFilesDropped(string[] paths) =>
        _ = IngestDroppedOrPickedPathsAsync(paths);

    async Task PastePathsFromClipboardAsync()
    {
        if (WindowHostBridge.ReadClipboardPathsAsync is null) return;
        string[] paths = await WindowHostBridge.ReadClipboardPathsAsync();
        if (paths.Length == 0)
        {
            ShowToast(Strings.ToastClipboardNoAudioPaths);
            return;
        }
        await IngestDroppedOrPickedPathsAsync(paths);
    }

    async Task PlaySelectedTracksNowAsync(List<TrackItem> selected)
    {
        var playable = selected.Where(static t => !t.IsMissing).ToList();
        if (playable.Count == 0) playable = selected;
        if (playable.Count == 0) return;
        await AudioEngine.PlayFromListAsync(playable, playable[0]);
        ShowToast(string.Format(Strings.ToastPlayingSelectedCountFormat, playable.Count));
    }

    void HandleExternalOpenPaths(string[] paths)
    {
        if (paths.Length == 0) return;
        _ = IngestDroppedOrPickedPathsAsync(paths, playFirstAudio: true);
    }

    void MergeAllPlaylistsFromMenu() => _ = MergeAllPlaylistsFromMenuAsync();

    Task MergeAllPlaylistsFromMenuAsync() => RunUiBoundaryAsync("MergeAllPlaylists", async () =>
    {
        var merged = await PlaylistService.MergeAllPlaylistsIntoMasterAsync();
        SafeUiInvoke(() =>
        {
            if (merged is null) { ShowToast(Strings.ToastNoTracksToMerge); return; }
            PlaylistService.SetActivePlaylist(merged);
            ShowToast(string.Format(Strings.ToastMergedCreatedFormat, merged.Name, merged.TrackCount));
            StateHasChanged();
        });
    });

    void CopyTrackBookmarksToClipboard(TrackItem track)
    {
        if (track.Bookmarks.Count == 0) return;
        string text = string.Join(Environment.NewLine, track.Bookmarks
            .OrderBy(b => b.Seconds)
            .Select(b => $"{TrackItem.FormatTime(TimeSpan.FromSeconds(b.Seconds))} - {b.Label}"));
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast(string.Format(Strings.ToastBookmarksCopiedCountFormat, track.Bookmarks.Count));
    }

    void StepContextualChapter(int delta)
    {
        if (AudioEngine.SubsongCount > 1 && AudioEngine.StepSubsong(delta))
        {
            ShowToast(string.Format(Strings.ToastSubsongRatioFormat, AudioEngine.CurrentSubsong + 1, AudioEngine.SubsongCount));
            return;
        }
        if (AudioEngine.GetTrackerSnapshot() is { TotalOrders: > 1 })
        {
            StepTrackerOrder(delta);
            return;
        }
        JumpToAdjacentBookmark(delta);
    }

    void CreateSmartPlaylistFromMenu(string kind) => _ = CreateSmartPlaylistFromMenuAsync(kind);

    Task CreateSmartPlaylistFromMenuAsync(string kind) => RunUiBoundaryAsync("CreateSmartPlaylist", async () =>
    {
        var created = await PlaylistService.CreateSmartPlaylistAsync(kind);
        SafeUiInvoke(() =>
        {
            if (created is null) { ShowToast(Strings.ToastNoMatchingSmartTracks); return; }
            PlaylistService.SetActivePlaylist(created);
            ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
            StateHasChanged();
        });
    });

    void OnNowMetaClick(TrackItem cur)
    {
        if (cur.Category == AudioFormatCategory.Keygen)
            ToggleWindow(LayoutService.PanelTracker);
        else
            ToggleWindow(LayoutService.PanelEq);
    }

    void CreateCrossPlaylistDuplicatesFromMenu() => _ = CreateCrossPlaylistDuplicatesFromMenuAsync();

    Task CreateCrossPlaylistDuplicatesFromMenuAsync() => RunUiBoundaryAsync("CreateCrossPlaylistDuplicates", async () =>
    {
        var created = await PlaylistService.CreateCrossPlaylistDuplicatesPlaylistAsync();
        SafeUiInvoke(() =>
        {
            if (created is null) { ShowToast(Strings.ToastNoCrossPlaylistDups); return; }
            PlaylistService.SetActivePlaylist(created);
            ShowToast(string.Format(Strings.ToastCrossDupCreatedFormat, created.Name, created.TrackCount));
            StateHasChanged();
        });
    });

    Task CopyTracksToFolderAsync(List<TrackItem> tracks) => RunUiBoundaryAsync("CopyTracksToFolder", async () =>
    {
        if (tracks.Count == 0 || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;

        string opLabel = Strings.BulkOpFileCopy;
        var scope = PlaylistService.BeginBulkOperationScope("file-copy", opLabel, tracks.Count);
        CancellationToken linkedCt = scope.Token;
        int processed = 0;
        int copied = 0;
        string? lastDst = null;

        try
        {
            (copied, lastDst) = await Task.Run(() =>
            {
                int count = 0;
                string? last = null;
                Stopwatch flushSw = Stopwatch.StartNew();
                for (int i = 0; i < tracks.Count; i++)
                {
                    if (linkedCt.IsCancellationRequested)
                        break;
                    processed = i + 1;
                    var track = tracks[i];
                    if (!File.Exists(track.FilePath)) continue;
                    string fileName = Path.GetFileName(track.FilePath);
                    string dst = Path.Combine(folder, fileName);
                    int n = 2;
                    while (File.Exists(dst))
                        dst = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(fileName)} ({n++}){Path.GetExtension(fileName)}");
                    File.Copy(track.FilePath, dst, overwrite: false);
                    last = dst;
                    count++;
                    if (count == 1 || flushSw.ElapsedMilliseconds >= 32)
                    {
                        PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "file-copy", opLabel, processed, tracks.Count, count));
                        flushSw.Restart();
                    }
                }
                return (count, last);
            });

            SafeUiInvoke(() => ShowToast(copied == 1 ? string.Format(Strings.ToastCopiedItemFormat, Path.GetFileName(lastDst)) : string.Format(Strings.ToastFilesCopiedCountFormat, copied)));
            if (lastDst is not null) WindowHostBridge.OpenInExplorer?.Invoke(lastDst);
        }
        finally
        {
            PlaylistService.EndBulkOperationScope(scope, "file-copy", opLabel, processed, tracks.Count, copied);
        }
    });

    async Task FindUncategorizedInFolderAsync()
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        ShowToast(Strings.ToastScanningUncategorized);
        var res = await PlaylistService.FindUncategorizedTracksInFolderAsync(folder);
        if (res.CreatedPlaylist is not null)
        {
            PlaylistService.SetActivePlaylist(res.CreatedPlaylist);
            _ = PlaylistService.EnrichPlaylistMetadataAsync(res.CreatedPlaylist);
            ShowToast(string.Format(Strings.ToastUncategorizedFoundFormat, res.UncategorizedCount, res.CreatedPlaylist.Name));
        }
        else
        {
            ShowToast(string.Format(Strings.ToastAllScannedAlreadyListedFormat, res.ScannedFiles));
        }
    }

    async Task BatchStampAllPlaylistsAsync()
    {
        if (IsRepairing) return;
        IsRepairing = true;
        ShowToast(Strings.ToastBatchStampingAllGuids);
        try
        {
            var res = await PlaylistService.BatchStampAllPlaylistsAsync();
            ShowToast(string.Format(Strings.ToastBatchStampResultFormat, res.NewlyStamped, res.AlreadyStamped, res.Missing));
        }
        finally { IsRepairing = false; }
    }

    void CreateWorkspaceBackupZip() => _ = CreateWorkspaceBackupZipAsync();

    Task CreateWorkspaceBackupZipAsync() => RunUiBoundaryAsync("CreateWorkspaceBackup", async () =>
    {
        var (zipPath, count) = await Task.Run(PlaylistService.CreateWorkspaceBackupZip);
        SafeUiInvoke(() => ShowToast(string.Format(Strings.ToastWorkspaceBackupDoneFormat, count, Path.GetFileName(zipPath))));
        WindowHostBridge.OpenInExplorer?.Invoke(zipPath);
    });

    void ToggleWindowsShellIntegration()
    {
        _ = RunUiBoundaryAsync("ToggleShellIntegration", async () =>
        {
            var (ok, reg) = await Task.Run(() =>
            {
                bool succeeded = IsShellIntegrated
                    ? WindowsShellIntegrationService.Unregister()
                    : WindowsShellIntegrationService.Register();
                return (succeeded, WindowsShellIntegrationService.IsRegistered());
            });
            SafeUiInvoke(() =>
            {
                IsShellIntegrated = reg;
                ShowToast(ok
                    ? (IsShellIntegrated ? Strings.ToastShellRegistered : Strings.ToastShellRemoved)
                    : Strings.ToastShellUpdateFailed);
                StateHasChanged();
            });
        });
    }

    void IngestDroppedOrPickedPaths(string[] paths) =>
        _ = IngestDroppedOrPickedPathsAsync(paths);

    Task IngestDroppedOrPickedPathsAsync(string[] paths, bool playFirstAudio = false, PlaylistDocument? explicitTarget = null) =>
        RunUiBoundaryAsync("IngestPathsStreaming", async () =>
        {
            if (paths.Length == 0)
                return;

            Action<TrackItem>? firstHandler = playFirstAudio
                ? track => _ = AudioEngine.PlayTrackAsync(track)
                : null;

            var summary = await PlaylistService.IngestPathsStreamingAsync(paths, explicitTarget, firstHandler);
            SafeUiInvoke(() =>
            {
                RefreshFilteredTracks();
                if (summary.AddedCount > 0)
                    ShowToast(string.Format(Strings.ToastIngestAddedFormat, summary.AddedCount, summary.TargetPlaylistName));
                else if (summary.ImportedPlaylistCount > 0)
                    ShowToast(string.Format(Strings.ToastIngestImportedPlaylistsFormat, summary.ImportedPlaylistCount));
                else if (summary.SkippedDuplicateCount > 0)
                    ShowToast(string.Format(Strings.ToastIngestAllDuplicatesFormat, summary.TargetPlaylistName, summary.SkippedDuplicateCount));
                StateHasChanged();
            });
        });
    #endregion

    #region GUID Missing Track Repair
    void HandleMissingTrackEncountered(TrackItem missing) =>
        _ = InvokeAsync(() =>
        {
            InspectedTrack = missing;
            DialogWindowState.SetInspectedTrack(missing);
            _playerCanvasAtRest = false;
            _chipLabCanvasAtRest = false;
            RefreshPlayerPassportState(forceRebuild: true);
            RefreshCultureState(forceRebuild: true);
            RefreshChipLabState(forceOptions: true);
            DialogWindowState.OpenMissingTrackDialog(missing);
            StateHasChanged();
        });

    static void PromptRepairTrack(TrackItem track) => DialogWindowState.OpenMissingTrackDialog(track);
    static void CloseMissingModal() => DialogWindowState.CloseCompactDialog();

    async Task SkipMissingTrackAndPlayNextAsync()
    {
        CloseMissingModal();
        await AudioEngine.NextAsync();
    }

    void RemoveMissingTrackFromList()
    {
        var missing = DialogWindowState.MissingTrack;
        CloseMissingModal();
        if (missing is null) return;
        if (ActivePlaylist is { } ap && ap.ContainsTrack(missing))
        {
            PlaylistService.RemoveTracks(ap, [missing]);
            ShowToast(string.Format(Strings.ToastTrackRemovedUndoFormat, missing.DisplayTitle));
        }
        else
        {
            int removed = PlaylistService.RemoveTrackFromAllPlaylists(missing);
            if (removed > 0)
                ShowToast(string.Format(Strings.ToastTrackRemovedUndoFormat, missing.DisplayTitle));
        }
    }

    IEnumerable<string> BuildRepairSearchRoots()
    {
        HashSet<string> roots = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in PlaylistService.Playlists)
        {
            var tracks = pl.GetTracksSnapshot();
            for (int i = 0; i < tracks.Length; i++)
            {
                string? dir = Path.GetDirectoryName(tracks[i].FilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    roots.Add(dir);
                    string? parent = Path.GetDirectoryName(dir);
                    if (!string.IsNullOrWhiteSpace(parent))
                        roots.Add(parent);
                }
            }
        }
        if (!string.IsNullOrWhiteSpace(AppSettings.LastOpenedFolder.Value))
            roots.Add(AppSettings.LastOpenedFolder.Value);
        return roots;
    }

    async Task ConfirmRepairMissingTrackAsync()
    {
        var track = DialogWindowState.MissingTrack;
        DialogWindowState.CloseCompactDialog();
        if (track is null || ActivePlaylist is not { } activePl) return;

        IsRepairing = true;
        ShowToast(Strings.ToastSearchingTrackByGuid);
        try
        {
            string? found = await TrackIdentityService.LocateMovedTrackAsync(track.TrackGuid, track.FilePath, BuildRepairSearchRoots());
            if (found is not null)
            {
                activePl.NotifyTrackRelocated(track, found);
                Events.MainEvents.NotifyTrackIdentityUpdated(found);
                PlaylistService.SavePlaylist(activePl);
                ShowToast(string.Format(Strings.ToastRepairedSingleFormat, Path.GetFileName(found)));
                await PlayTrackFromActivePlaylistAsync(track);
            }
            else
            {
                ShowToast(Strings.ToastTrackNotFoundInKnownRoots);
            }
        }
        finally { IsRepairing = false; }
    }

    async Task RepairAllPlaylistsAsync()
    {
        if (IsRepairing || PlaylistService.IsOperationKindRunning("guid-repair"))
        {
            CancelActiveBulkOperationFromUi();
            return;
        }
        IsRepairing = true;
        ShowToast(Strings.ToastRepairingAllPlaylists);
        try
        {
            var report = await PlaylistService.RepairAllPlaylistsAsync(BuildRepairSearchRoots());
            ShowToast(report.RepairedCount > 0 ? string.Format(Strings.ToastRepairedCountFormat, report.RepairedCount) : Strings.ToastNoMissingToRepair);
        }
        finally { IsRepairing = false; }
    }

    async Task RepairPlaylistInCustomFolderAsync(PlaylistDocument pl)
    {
        if (IsRepairing || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        IsRepairing = true;
        ShowToast(string.Format(Strings.ToastSearchingGuidInFolderFormat, Path.GetFileName(folder)));
        try
        {
            var rep = await PlaylistService.RepairPlaylistAsync(pl, [folder]);
            ShowToast(rep.RepairedCount > 0 ? string.Format(Strings.ToastRepairedInFolderCountFormat, rep.RepairedCount) : Strings.ToastNoMatchesInSelectedFolder);
        }
        finally { IsRepairing = false; }
    }

    async Task BrowseAndRepairMissingTrackAsync()
    {
        var track = DialogWindowState.MissingTrack;
        if (track is null || ActivePlaylist is not { } activePl || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        DialogWindowState.CloseCompactDialog();
        IsRepairing = true;
        ShowToast(Strings.ToastSearchingGuidInPickedFolder);
        try
        {
            string? found = await TrackIdentityService.LocateMovedTrackAsync(track.TrackGuid, track.FilePath, [folder]);
            if (found is not null)
            {
                activePl.NotifyTrackRelocated(track, found);
                Events.MainEvents.NotifyTrackIdentityUpdated(found);
                PlaylistService.SavePlaylist(activePl);
                ShowToast(string.Format(Strings.ToastRepairedSingleFormat, Path.GetFileName(found)));
                await PlayTrackFromActivePlaylistAsync(track);
            }
            else
            {
                ShowToast(Strings.ToastNoMatchFound);
            }
        }
        finally { IsRepairing = false; }
    }

    void ToggleRemainingTimeDisplay()
    {
        AppSettings.ShowRemainingTime.Value = !AppSettings.ShowRemainingTime.Value;
        ApplicationServices.SaveSettings();
    }

    void OnLeftTimeClick(MouseEventArgs e)
    {
        if (AudioEngine.CurrentTrack is not { } cur) return;
        if (e.ShiftKey)
        {
            AddCurrentTrackBookmark();
            return;
        }
        string ts = TrackItem.FormatTime(DisplayPosition);
        string text = $"{cur.DisplayTitle} @ {ts}";
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast(string.Format(Strings.ToastTimestampCopiedFormat, ts));
    }

    async Task OnAbChipClickAsync(MouseEventArgs e, TimeSpan loopA)
    {
        if (e.ShiftKey && AudioEngine.CurrentTrack is { } cur && AudioEngine.LoopB is not null)
        {
            await ExportTrackToWavAsync(cur, AudioEngine.LoopA, AudioEngine.LoopB);
            return;
        }
        AudioEngine.Seek(loopA);
        ShowToast(string.Format(Strings.ToastAbPointAFormat, TrackItem.FormatTime(loopA)));
    }

    void CopyTrackerNotes(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast(Strings.ToastTrackerNotesCopied);
    }

    string FormatRightDurationText()
    {
        var dur = AudioEngine.Duration;
        if (!AppSettings.ShowRemainingTime.Value || dur <= TimeSpan.Zero)
            return TrackItem.FormatTime(dur);
        var rem = dur - DisplayPosition;
        if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;
        return "-" + TrackItem.FormatTime(rem);
    }

    static long ComputeAppCacheMediaBytes()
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
    #endregion
}
