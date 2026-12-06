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
        SelectPlaylist(pl);
        if (e.AltKey)
            OpenPlaylistStatsModal(pl);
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
        ShowToast($"'{created.Name}' oluşturuldu");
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
            ShowToast("Playlist adı güncellendi");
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
            ShowToast(addedCount > 0 ? $"{addedCount} seçili parça → {target.Name}" : $"Seçili parçalar zaten '{target.Name}' içinde");
            return;
        }
        TrackItem? candidate = AudioEngine.CurrentTrack ?? SelectedTrack;
        if (candidate is null) { ShowToast("Önce bir parça seç veya çal"); return; }
        bool added = PlaylistService.ToggleTrackInPlaylist(target, candidate);
        ShowToast(added ? $"'{candidate.DisplayTitle}' → {target.Name}" : $"'{candidate.DisplayTitle}' ← {target.Name} çıkarıldı");
    }

    void OpenSelectionSummaryContextMenu(MouseEventArgs e)
    {
        var selected = PlaylistService.SelectedTracks.ToList();
        if (selected.Count < 2) return;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçayı Çal", () => PlaySelectedTracksNowAsync(selected), "Enter"),
            ContextMenuItem.Cmd($"Seçili {selected.Count} Parçayı Hemen Sonraki Çal", () => { AudioEngine.PlayNextRangeInQueue(selected); ShowToast($"{selected.Count} parça sıranın başına eklendi"); }),
            ContextMenuItem.Cmd($"Seçili {selected.Count} Parçayı Kuyruğa Ekle", () => { AudioEngine.EnqueueUpNextRange(selected); ShowToast($"{selected.Count} parça kuyruğa eklendi"); }),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd($"Seçili {selected.Count} Parçadan Yeni Playlist", CreatePlaylistFromSelectedTracks),
            ContextMenuItem.Cmd($"Seçili {selected.Count} Parçayı Yeni Listeye Taşı", () => MoveSelectedTracksToNewPlaylist(selected)),
            ContextMenuItem.Cmd($"Seçili {selected.Count} Parçaya Not / #Etiket Ekle...", () => StartBatchEditTrackNotes(selected), "E"),
            ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçanın Sesini Ölç (-14 dBFS)", () => AnalyzeTracksLoudnessAsync(selected), disabled: IsAnalyzingLoudness),
            ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçayı .wav Klasörüne Dönüştür...", () => ExportTracksToWavFolderAsync(selected)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Seçimi Tersine Çevir", () => { int n = PlaylistService.InvertTrackSelection(FilteredTracks); ShowToast($"{n} parça seçildi"); }),
            ContextMenuItem.Cmd("Seçimi Temizle", () => PlaylistService.ClearTrackSelection(), "Esc"),
            ContextMenuItem.Cmd($"Seçili {selected.Count} Parçayı Kaldır", () => RemoveSelectedOrSingleTracks(-1), "Del", danger: true)
        ];
        OpenContextMenu(e, FormatSelectionSummary(), items);
    }

    void RateTrackOrSelection(TrackItem fallback, int stars)
    {
        if (PlaylistService.SelectedTracks.Count > 1 && PlaylistService.IsTrackSelected(fallback))
        {
            foreach (var t in PlaylistService.SelectedTracks.ToList())
                PlaylistService.SetTrackRating(t, stars);
            ShowToast(stars > 0 ? $"{PlaylistService.SelectedTracks.Count} parçaya ★{stars} verildi" : "Puanlar temizlendi");
        }
        else
        {
            PlaylistService.SetTrackRating(fallback, stars);
            ShowToast(stars > 0 ? $"★{stars}: {fallback.DisplayTitle}" : "Puan temizlendi");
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
        if (ActivePlaylist is not { } pl || IsRepairing) return;
        IsRepairing = true;
        ShowToast($"'{pl.Name}' GUID ile onarılıyor...");
        try
        {
            var rep = await PlaylistService.RepairPlaylistAsync(pl, BuildRepairSearchRoots());
            ShowToast(rep.RepairedCount > 0 ? $"{rep.RepairedCount} parça onarıldı" : "Eşleşen taşınmış parça bulunamadı");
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
            ShowToast($"Kanal C{ch + 1} Solo");
            StateHasChanged();
        }
    }

    void InvertTrackerChannelMutes()
    {
        if (AudioEngine.InvertTrackerChannelMutes())
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            ShowToast("Tracker kanal susturmaları tersine çevrildi");
            StateHasChanged();
        }
    }

    void ApplyTrackerChannelMask(string label, Func<int, int, bool> shouldMute)
    {
        if (AudioEngine.SetTrackerChannelMuteMask(shouldMute))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            ShowToast($"Tracker kanalları: {label}");
            StateHasChanged();
        }
    }

    void UnmuteAllTrackerChannels()
    {
        AudioEngine.UnmuteAllTrackerChannels();
        LiveTracker = AudioEngine.GetTrackerSnapshot();
        ShowToast("Tüm Tracker kanalları açıldı");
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
        List<ContextMenuItem> items = [ContextMenuItem.Section($"Order Bölümüne Atla (00–{trk.TotalOrders - 1:D2})")];
        int step = trk.TotalOrders > 24 ? (int)Math.Ceiling(trk.TotalOrders / 24.0) : 1;
        for (int ord = 0; ord < trk.TotalOrders; ord += step)
        {
            int target = ord;
            items.Add(ContextMenuItem.Cmd($"ORD {target:D2}", () =>
            {
                if (AudioEngine.JumpTrackerOrder(target))
                {
                    LiveTracker = AudioEngine.GetTrackerSnapshot();
                    ShowToast($"Pattern atlandı: ORD {target:D2}");
                }
            }, isChecked: trk.CurrentOrder == target));
        }
        OpenContextMenu(e, "Pattern Order Atlama", items);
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
        ShowToast($"Tracker Filtre: {FormatTrackerInterp(taps)}");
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
        ShowToast(AppSettings.VisualizerPeakHold.Value ? "Peak-Hold: Açık" : "Peak-Hold: Kapalı");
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
        ShowToast($"Görselleştirici: {AppSettings.VisualizerFps.Value} FPS");
    }

    void OnSidecarLyricClick(MouseEventArgs e, double seconds, string lineText)
    {
        if (e.ShiftKey && AudioEngine.CurrentTrack is { } cur)
        {
            string label = lineText.Trim();
            if (label.Length > 36) label = label[..36].TrimEnd() + "…";
            var bm = PlaylistService.AddTrackBookmark(cur, seconds, string.IsNullOrWhiteSpace(label) ? null : label);
            ShowToast($"Yer imi eklendi: ⚑ {bm.Label} ({TrackItem.FormatTime(TimeSpan.FromSeconds(seconds))})");
            return;
        }
        AudioEngine.Seek(TimeSpan.FromSeconds(seconds));
    }

    void ToggleMinimizeToTray(bool enabled)
    {
        AppSettings.MinimizeToTray.Value = enabled;
        ApplicationServices.SaveSettings();
        ShowToast(enabled ? "Küçültme: Sistem tepsisine gizle" : "Küçültme: Görev çubuğu");
    }

    void SetTrackGainDb(TrackItem track, float db)
    {
        PlaylistService.SetTrackGain(track, db);
        ShowToast(MathF.Abs(db) < 0.05f ? "Parça ses telafisi: 0 dB" : $"Parça ses telafisi: {db:+0.#;-0.#;0} dB");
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
        ShowToast(next > 0 ? $"Puan: {new string('★', next)}" : "Puan temizlendi");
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
        ShowToast(!string.IsNullOrEmpty(g) ? $"GUID doğrulandı: ⧇{g[..8]}…" : "GUID damgalanamadı");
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
            ShowToast("A-B döngüsü temizlendi");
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
        if (track is null || ActivePlaylist is not { } pl) { ShowToast("Aktif playlist veya parça yok"); return; }
        string? dir = Path.GetDirectoryName(track.FilePath);
        if (string.IsNullOrWhiteSpace(dir)) { ShowToast("Parça klasörü bulunamadı"); return; }
        _ = IngestDroppedOrPickedPathsAsync([dir], playFirstAudio: false, explicitTarget: pl);
    }

    void AddUpNextToActivePlaylist()
    {
        if (ActivePlaylist is not { } pl || AudioEngine.UpNextQueue.Count == 0) return;
        int added = PlaylistService.AddTracks(pl, AudioEngine.UpNextQueue, preventDuplicates: true);
        ShowToast(added > 0 ? $"{added} kuyruk parçası '{pl.Name}' içine eklendi" : $"Kuyruktaki tüm parçalar zaten '{pl.Name}' içinde");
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
                ShowToast("Ses seviyesi ölçülemedi");
                return;
            }
            PlaylistService.SetTrackGain(track, res.RecommendedGainDb);
            ShowToast($"RMS {res.RmsDbfs:0.#} · Tepe {res.PeakDbfs:0.#} dBFS → {res.RecommendedGainDb:+0.#;-0.#;0} dB");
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
        ShowToast($"{targets.Count} seçili parça ölçülüyor (-14 dBFS)...");
        StateHasChanged();
        int updated = 0;
        try
        {
            foreach (var t in targets)
            {
                if (!File.Exists(t.FilePath)) continue;
                var res = await TrackLoudnessService.AnalyzeAsync(t.FilePath);
                if (res is null) continue;
                PlaylistService.SetTrackGain(t, res.RecommendedGainDb);
                updated++;
            }
            ShowToast($"Ses analizi: {updated}/{targets.Count} seçili parça dengelendi");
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
        string baseName = ActivePlaylist is { } ap ? $"{ap.Name} Seçki" : "Seçili Parçalar";
        var created = PlaylistService.CreatePlaylistFromTracks(baseName, tracks);
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' oluşturuldu ({created.TrackCount} parça)");
    }

    void ToggleSkipSilence()
    {
        AppSettings.SkipSilenceEnabled.Value = !AppSettings.SkipSilenceEnabled.Value;
        ApplicationServices.SaveSettings();
        ShowToast(AppSettings.SkipSilenceEnabled.Value ? "Sessizlik atlama: Açık" : "Sessizlik atlama: Kapalı");
    }

    void ToggleSeekWaveform()
    {
        AppSettings.ShowSeekWaveform.Value = !AppSettings.ShowSeekWaveform.Value;
        ApplicationServices.SaveSettings();
        ShowToast(AppSettings.ShowSeekWaveform.Value ? "Dalga formu seek bar: Açık" : "Dalga formu seek bar: Kapalı");
    }

    void ToggleAutoNormalizeLoudness()
    {
        AppSettings.AutoNormalizeLoudness.Value = !AppSettings.AutoNormalizeLoudness.Value;
        ApplicationServices.SaveSettings();
        ShowToast(AppSettings.AutoNormalizeLoudness.Value ? "Otomatik RMS ses dengeleme: Açık" : "Otomatik RMS ses dengeleme: Kapalı");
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
        if (candidate is null) { ShowToast("Önce bir parça seç veya çal"); return; }
        AddSpecificTrackToPlaylist(candidate, target);
    }

    void AddSpecificTrackToPlaylist(TrackItem track, PlaylistDocument target)
    {
        bool added = PlaylistService.AddTrack(target, track);
        ShowToast(added ? $"'{track.DisplayTitle}' → {target.Name}" : $"Zaten '{target.Name}' içinde");
    }

    void MoveTracksToAnotherPlaylist(List<TrackItem> tracks, int fallbackIndex, PlaylistDocument target)
    {
        if (ActivePlaylist is null || ReferenceEquals(ActivePlaylist, target) || tracks.Count == 0) return;
        PlaylistService.AddTracks(target, tracks, preventDuplicates: true);
        if (tracks.Count > 1)
            PlaylistService.RemoveTracks(ActivePlaylist, tracks);
        else if (fallbackIndex >= 0 && fallbackIndex < ActivePlaylist.TrackCount)
            PlaylistService.RemoveTrackAt(ActivePlaylist, fallbackIndex);
        ShowToast(tracks.Count > 1 ? $"{tracks.Count} parça → {target.Name} taşındı" : $"'{tracks[0].DisplayTitle}' → {target.Name} taşındı");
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
                ShowToast($"Arama sonucundaki {FilteredTracks.Count} parça kuyruğa eklendi");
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
            ShowToast($"Kuyruğun sonuna eklendi: {track.DisplayTitle}");
            return;
        }
        AudioEngine.PlayNextInQueue(track);
        ShowToast($"Hemen sonraki: {track.DisplayTitle}");
    }

    void OnPlaylistSlotWheel(WheelEventArgs e, PlaylistDocument pl)
    {
        int cur = pl.HotkeySlot ?? 0; // 0 = unset, 1..9 = slot
        int next = (cur + (e.DeltaY < 0 ? 1 : -1) + 10) % 10;
        PlaylistService.SetHotkeySlot(pl, next == 0 ? null : next);
        ShowToast(next == 0 ? $"'{pl.Name}' kısayolu kaldırıldı" : $"'{pl.Name}' → [{next}] tuşuna atandı");
    }

    void OnPlaylistRowAuxClick(MouseEventArgs e, PlaylistDocument pl)
    {
        if (e.Button != 1) return;
        var snap = pl.GetTracksSnapshot();
        if (e.ShiftKey)
        {
            if (snap.Length == 0) { ShowToast($"'{pl.Name}' boş"); return; }
            AudioEngine.EnqueueUpNextRange(snap);
            ShowToast($"'{pl.Name}' ({snap.Length} parça) kuyruğa eklendi");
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
        return sec >= 1.0 ? $"{cnt} seçili · {TrackItem.FormatTime(TimeSpan.FromSeconds(sec))}" : $"{cnt} seçili";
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
        ShowToast(string.IsNullOrEmpty(SearchQuery) ? "Puan süzgeci temizlendi" : $"Süzgeç: ★{rating}+");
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
                if (created is null) { ShowToast($"'{clean}' için parça bulunamadı"); return; }
                PlaylistService.SetActivePlaylist(created);
                ShowToast($"'{created.Name}' oluşturuldu ({created.TrackCount} parça)");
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
        ShowToast(string.IsNullOrEmpty(SearchQuery) ? "Sanatçı süzgeci temizlendi" : $"Sanatçı süzgeci: {a}");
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
        ShowToast(string.IsNullOrEmpty(SearchQuery) ? "Klasör süzgeci temizlendi" : $"Klasör süzgeci: {fld}");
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
        ShowToast($"Geçmişten {tracks.Count} parça kuyruğa eklendi");
    }

    void AddFilteredHistoryToActivePlaylist()
    {
        if (ActivePlaylist is not { } pl) return;
        var tracks = GetFilteredHistoryEntries().Select(e => e.Track).ToList();
        if (tracks.Count == 0) return;
        int added = PlaylistService.AddTracks(pl, tracks, preventDuplicates: true);
        ShowToast(added > 0 ? $"Geçmişten {added} yeni parça '{pl.Name}' içine eklendi" : $"Geçmişteki tüm parçalar zaten '{pl.Name}' içinde");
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
        ShowToast("Baştan başlatıldı (00:00)");
    }

    void SeekRandomPosition()
    {
        if (!AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(4)) return;
        double ratio = 0.10 + Random.Shared.NextDouble() * 0.75;
        AudioEngine.SeekNormalized(ratio);
        ShowToast($"Rastgele konum: {TrackItem.FormatTime(AudioEngine.Position)} (%{(int)Math.Round(ratio * 100)})");
    }

    void CreatePlaylistFromHistory()
    {
        if (AudioEngine.HistoryEntries.Count == 0) return;
        var tracks = GetFilteredHistoryEntries().Select(e => e.Track).ToList();
        if (tracks.Count == 0) return;
        var created = PlaylistService.CreatePlaylistFromTracks($"Oturum Geçmişi ({DateTime.Now:HH:mm})", tracks);
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' oluşturuldu ({created.TrackCount} parça)");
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
            ContextMenuItem.Section("Akıllı Arama Operatörü Ekle"),
            ContextMenuItem.Cmd("Uzantı filtresi (fmt:xm)", () => AppendSearchOperator("fmt:xm"), "fmt:"),
            ContextMenuItem.Cmd("Kategori filtresi (cat:keygen)", () => AppendSearchOperator("cat:keygen"), "cat:"),
            ContextMenuItem.Cmd("Yüksek puanlılar (r>=4)", () => AppendSearchOperator("r>=4"), "r>="),
            ContextMenuItem.Cmd("Uzun parçalar (dur>3m)", () => AppendSearchOperator("dur>3m"), "dur>"),
            ContextMenuItem.Cmd("Kısa parçalar (dur<2m)", () => AppendSearchOperator("dur<2m"), "dur<"),
            ContextMenuItem.Cmd("Süresi taranmamışlar (dur:0)", () => AppendSearchOperator("dur:0"), "dur:0"),
            ContextMenuItem.Cmd("Küçük dosyalar (size<200kb)", () => AppendSearchOperator("size<200kb"), "size<"),
            ContextMenuItem.Cmd("Büyük dosyalar (size>5mb)", () => AppendSearchOperator("size>5mb"), "size>"),
            ContextMenuItem.Cmd("Son 7 günün dosyaları (age<7d)", () => AppendSearchOperator("age<7d"), "age<"),
            ContextMenuItem.Cmd("Sık dinlenenler (pc>=3)", () => AppendSearchOperator("pc>=3"), "pc>="),
            ContextMenuItem.Cmd("Hiç dinlenmemişler (unplayed)", () => AppendSearchOperator("unplayed"), "pc:0"),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Yer imi olanlar (has:bm)", () => AppendSearchOperator("has:bm")),
            ContextMenuItem.Cmd("Not/etiketli parçalar (has:note)", () => AppendSearchOperator("has:note")),
            ContextMenuItem.Cmd("Puanlanmış parçalar (has:rating)", () => AppendSearchOperator("has:rating")),
            ContextMenuItem.Cmd("En az 1 kez dinlenenler (has:plays)", () => AppendSearchOperator("has:plays")),
            ContextMenuItem.Cmd("Ses telafili parçalar (has:gain)", () => AppendSearchOperator("has:gain")),
            ContextMenuItem.Cmd("Yükseltilmiş ses (gain>0)", () => AppendSearchOperator("gain>0"), "gain>"),
            ContextMenuItem.Cmd("GUID damgalılar (has:guid)", () => AppendSearchOperator("has:guid")),
            ContextMenuItem.Cmd("Sanatçısız parçalar (-has:artist)", () => AppendSearchOperator("-has:artist")),
            ContextMenuItem.Cmd("Yalnızca bu listedekiler (pl:1)", () => AppendSearchOperator("pl:1"), "pl:1"),
            ContextMenuItem.Cmd("Birden fazla listedekiler (pl>=2)", () => AppendSearchOperator("pl>=2"), "pl>=2"),
            ContextMenuItem.Cmd("Yan dosyası olanlar (.lrc/.nfo/.txt)", () => AppendSearchOperator("has:sidecar"), "sidecar"),
            ContextMenuItem.Cmd("Eksik dosyalar (missing)", () => AppendSearchOperator("missing")),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd($"Arama Sonucundan Yeni Playlist ({FilteredTracks.Count})", CreatePlaylistFromFilteredTracks, disabled: string.IsNullOrWhiteSpace(SearchQuery) || FilteredTracks.Count == 0),
            ContextMenuItem.Cmd("Aramayı Temizle", () => { PlaylistService.RecordRecentSearch(SearchQuery); SearchQuery = string.Empty; ShowToast("Arama temizlendi"); }, disabled: string.IsNullOrWhiteSpace(SearchQuery))
        ];
        if (PlaylistService.RecentSearches.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("Son Aramalar"));
            foreach (string prev in PlaylistService.RecentSearches)
            {
                string capQ = prev;
                items.Add(ContextMenuItem.Cmd($"↺ {capQ}", () => { SearchQuery = capQ; ShowToast($"Arama: {capQ}"); }));
            }
        }
        OpenContextMenu(e, "Akıllı Arama Operatörleri", items);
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
        ShowToast(string.IsNullOrEmpty(SearchQuery) ? "Arama temizlendi" : $"Süzgeç: {SearchQuery}");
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
        ShowToast(delta < 0 ? $"Yukarı taşındı (#{target + 1})" : $"Aşağı taşındı (#{target + 1})");
    }

    void MoveSelectedTracksToEdge(bool toTop)
    {
        if (ActivePlaylist is null || ActivePlaylist.TrackCount < 2) return;
        var targets = PlaylistService.SelectedTracks.Count > 0
            ? PlaylistService.SelectedTracks.ToList()
            : (SelectedTrack is { } sel ? [sel] : []);
        if (targets.Count == 0) return;
        if (PlaylistService.MoveTracksToEdge(ActivePlaylist, targets, toTop))
            ShowToast(toTop ? "En üste taşındı (Ctrl+Z)" : "En alta taşındı (Ctrl+Z)");
    }

    Task OnTrackRowDblClickAsync(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            AudioEngine.PlayNextInQueue(track);
            ShowToast($"Hemen sonraki: {track.DisplayTitle}");
            return Task.CompletedTask;
        }
        return PlayTrackFromActivePlaylistAsync(track);
    }

    async Task PlayRandomInActivePlaylistAsync()
    {
        var pool = FilteredTracks.Where(t => !t.IsMissing).ToList();
        if (pool.Count == 0 && ActivePlaylist is not null)
            pool = ActivePlaylist.GetTracksSnapshot().Where(static t => !t.IsMissing).ToList();
        if (pool.Count == 0) { ShowToast("Aktif listede çalınabilir parça yok"); return; }
        if (pool.Count > 1 && AudioEngine.CurrentTrack is { } cur)
            pool.RemoveAll(t => string.Equals(t.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase));
        var pick = pool[Random.Shared.Next(pool.Count)];
        await PlayTrackFromActivePlaylistAsync(pick);
        ShowToast($"Listeden rastgele: {pick.DisplayTitle}");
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
            ShowToast($"Playlist açıldı: {match.Name}");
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
            ShowToast("Filtreler temizlendi");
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
            ShowToast(string.IsNullOrEmpty(SearchQuery) ? "Uzantı filtresi temizlendi" : $"Uzantı filtresi: {track.FormatBadge}");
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
                return matches.Count > 0 ? PlaylistService.CreatePlaylistFromTracks($".{clean.ToUpperInvariant()} Koleksiyonu", matches) : null;
            });

            SafeUiInvoke(() =>
            {
                if (created is null) { ShowToast($".{clean.ToUpperInvariant()} uzantılı parça bulunamadı"); return; }
                PlaylistService.SetActivePlaylist(created);
                ShowToast($"'{created.Name}' ({created.TrackCount} parça) oluşturuldu");
                StateHasChanged();
            });
        });
    }

    static string BuildButtonTooltip(string actionId, string label)
    {
        string extra = actionId switch
        {
            "next" when AudioEngine.PeekNextTrack() is { } nxt => $" ({nxt.DisplayTitle})",
            "prev" when AudioEngine.PeekPreviousTrack() is { } prv => $" ({prv.DisplayTitle})",
            "ab-loop" when AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b => $" ({TrackItem.FormatTime(a)}–{TrackItem.FormatTime(b)})",
            "ab-loop" when AudioEngine.LoopA is { } a => $" (A: {TrackItem.FormatTime(a)})",
            _ => string.Empty
        };
        return label + extra + " · Sürükle: Taşı · Alt+Sürükle: Kopyala · Sağ Tık: Menü";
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
                if (created is null) { ShowToast($"'{token}' etiketli parça bulunamadı"); return; }
                PlaylistService.SetActivePlaylist(created);
                ShowToast($"'{created.Name}' ({created.TrackCount} parça) oluşturuldu");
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
            ContextMenuItem.Cmd("Keygen Tracker Penceresi", () => ToggleWindow(LayoutService.PanelTracker), "T", isChecked: IsWindowOpen(LayoutService.PanelTracker)),
            ContextMenuItem.Cmd("10-Band EQ Penceresi", () => ToggleWindow(LayoutService.PanelEq), "X", isChecked: IsWindowOpen(LayoutService.PanelEq)),
            ContextMenuItem.Sep(),
            ContextMenuItem.CmdAsync("Parça Sesini Ölç (-14 dBFS)", () => AnalyzeInspectedTrackLoudnessAsync(cur), disabled: IsAnalyzingLoudness || !File.Exists(cur.FilePath)),
            ContextMenuItem.CmdAsync("Parçayı .wav Olarak Dönüştür...", () => ExportTrackToWavAsync(cur, null, null), disabled: !File.Exists(cur.FilePath)),
            ContextMenuItem.Cmd("Parça Bilgisi & GUID...", () => OpenTrackInspector(cur), "I"),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Dekoder Bilgisini Panoya Kopyala", () =>
            {
                WindowHostBridge.CopyTextToClipboard?.Invoke(techLine);
                ShowToast("Dekoder bilgisi panoya kopyalandı");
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
        ShowToast("Süre & sanatçı etiketleri taranıyor...");
        await PlaylistService.EnrichPlaylistMetadataAsync(ActivePlaylist);
        int afterKnown = ActivePlaylist.GetTracksSnapshot().Count(static t => t.DurationSeconds > 0);
        int updated = Math.Max(0, afterKnown - beforeKnown);
        ShowToast(updated > 0 ? $"{updated} parçanın süre/etiket bilgisi güncellendi" : "Tüm desteklenen parçaların süresi güncel");
        StateHasChanged();
    }

    async Task AnalyzePlaylistLoudnessFromMenuAsync(PlaylistDocument? pl)
    {
        if (pl is null || IsAnalyzingLoudness) return;
        IsAnalyzingLoudness = true;
        ShowToast($"'{pl.Name}' ses seviyeleri ölçülüyor (-14 dBFS)...");
        StateHasChanged();
        try
        {
            var (analyzed, updated) = await PlaylistService.AnalyzePlaylistLoudnessAsync(pl);
            ShowToast($"Ses analizi: {analyzed} tarandı, {updated} parça dengelendi");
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
        if (ActivePlaylist is not { } pl) return;
        string key = col switch
        {
            "title" => ActiveTrackSortKey == "title-asc" ? "title-desc" : "title-asc",
            "artist" => ActiveTrackSortKey == "artist" ? "artist-desc" : "artist",
            "folder" => ActiveTrackSortKey == "folder" ? "folder-desc" : "folder",
            "format" => ActiveTrackSortKey == "format" ? "format-desc" : "format",
            "category" => ActiveTrackSortKey == "category" ? "category-desc" : "category",
            "duration" => ActiveTrackSortKey == "duration" ? "duration-asc" : "duration",
            "size" => ActiveTrackSortKey == "size-desc" ? "size-asc" : "size-desc",
            "date" => ActiveTrackSortKey == "date-desc" ? "date-asc" : "date-desc",
            "rating" => ActiveTrackSortKey == "rating" ? "rating-asc" : "rating",
            "plays" => ActiveTrackSortKey == "plays" ? "plays-asc" : "plays",
            _ => col
        };
        ActiveTrackSortKey = key;
        if (key is "size-desc" or "size-asc" or "date-desc" or "date-asc" || pl.TrackCount >= 500)
        {
            _ = RunUiBoundaryAsync("SortTracks", async () =>
            {
                await PlaylistService.SortTracksAsync(pl, key);
                SafeUiInvoke(() =>
                {
                    RefreshFilteredTracks();
                    StateHasChanged();
                });
            });
            return;
        }
        PlaylistService.SortTracks(pl, key);
    }

    Task ReverseActivePlaylistAsync() =>
        ActivePlaylist is { } ap
            ? RunUiBoundaryAsync("ReversePlaylist", async () =>
            {
                await PlaylistService.SortTracksAsync(ap, "reverse");
                SafeUiInvoke(() => ShowToast($"'{ap.Name}' sırası tersine çevrildi (Ctrl+Z)"));
            })
            : Task.CompletedTask;

    void OpenColumnsContextMenu(MouseEventArgs e)
    {
        if (ActivePlaylist is not { } pl) return;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Section("Sütuna Göre Sırala"),
            ContextMenuItem.Cmd("Parça Adı (A–Z / Z–A)", () => SortActiveByColumn("title"), isChecked: ActiveTrackSortKey is "title-asc" or "title-desc"),
            ContextMenuItem.Cmd("Sanatçı Adı (A–Z / Z–A)", () => SortActiveByColumn("artist"), isChecked: ActiveTrackSortKey is "artist" or "artist-desc"),
            ContextMenuItem.Cmd("Klasör Adı", () => SortActiveByColumn("folder"), isChecked: ActiveTrackSortKey is "folder" or "folder-desc"),
            ContextMenuItem.Cmd("Süre (Uzun / Kısa)", () => SortActiveByColumn("duration"), isChecked: ActiveTrackSortKey is "duration" or "duration-asc"),
            ContextMenuItem.Cmd("Dosya Boyutu (Büyük / Küçük)", () => SortActiveByColumn("size"), isChecked: ActiveTrackSortKey is "size-desc" or "size-asc"),
            ContextMenuItem.Cmd("Dosya Tarihi (En Yeni / En Eski)", () => SortActiveByColumn("date"), isChecked: ActiveTrackSortKey is "date-desc" or "date-asc"),
            ContextMenuItem.Cmd("Format / Tür", () => SortActiveByColumn("format"), isChecked: ActiveTrackSortKey is "format" or "format-desc"),
            ContextMenuItem.Cmd("Kategoriye Göre Grupla", () => SortActiveByColumn("category"), isChecked: ActiveTrackSortKey is "category" or "category-desc"),
            ContextMenuItem.Cmd("★ Puan", () => SortActiveByColumn("rating"), isChecked: ActiveTrackSortKey is "rating" or "rating-asc"),
            ContextMenuItem.Cmd("▶ Çalma Sayısı", () => SortActiveByColumn("plays"), isChecked: ActiveTrackSortKey is "plays" or "plays-asc"),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Sırayı Tersine Çevir", () => { PlaylistService.SortTracks(pl, "reverse"); ShowToast("Liste sırası tersine çevrildi (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("Listeyi Kalıcı Karıştır", () => { PlaylistService.SortTracks(pl, "shuffle"); ShowToast("Liste karıştırıldı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd(PlaylistService.CanUndo ? $"Geri Al ({PlaylistService.LastUndoLabel})" : "Geri Al", UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo)
        ];
        if (!string.IsNullOrWhiteSpace(SearchQuery) || ActiveCategoryFilter is not null || OnlyMissingFilter || OnlyHighRatedFilter)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Cmd($"Süzülen {FilteredTracks.Count} Parçadan Yeni Playlist", CreatePlaylistFromFilteredTracks, disabled: FilteredTracks.Count == 0));
            items.Add(ContextMenuItem.Cmd("Aktif Filtreleri Temizle", ClearTrackFilters));
        }
        OpenContextMenu(e, "Sıralama Seçenekleri", items);
    }

    async Task ScrollToPlayingTrackAsync()
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null) { ShowToast("Şu an çalan parça yok"); return; }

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
            ShowToast($"Odaklanıldı: {cur.DisplayTitle}");
        }
        else
        {
            ShowToast("Çalan parça mevcut playlistlerde değil");
        }
    }

    static string GetCategoryShortName(AudioFormatCategory cat) => cat switch
    {
        AudioFormatCategory.Keygen => "Keygen",
        AudioFormatCategory.Console => "Konsol",
        AudioFormatCategory.Exotic => "Egzotik",
        AudioFormatCategory.Telecom => "Codec2",
        AudioFormatCategory.Midi => "MIDI",
        AudioFormatCategory.Lossless => "Kayıpsız",
        _ => "Dijital"
    };

    void UndoLastPlaylistAction()
    {
        string? undone = PlaylistService.UndoLastAction();
        ShowToast(undone is not null ? $"Geri alındı: {undone}" : "Geri alınacak işlem yok");
    }

    void CreatePlaylistFromSelectedTracks()
    {
        var list = PlaylistService.SelectedTracks.ToList();
        if (list.Count == 0) return;
        string baseName = ActivePlaylist is not null ? $"{ActivePlaylist.Name} Seçki" : "Yeni Seçki";
        var created = PlaylistService.CreatePlaylistFromTracks(baseName, list);
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' ({list.Count} parça) oluşturuldu");
    }

    void MoveSelectedTracksToNewPlaylist(List<TrackItem>? explicitTracks = null)
    {
        var source = ActivePlaylist;
        if (source is null) return;
        var list = explicitTracks ?? PlaylistService.SelectedTracks.ToList();
        if (list.Count == 0) return;
        string baseName = $"{source.Name} Taşınan";
        var created = PlaylistService.CreatePlaylistFromTracks(baseName, list);
        int removed = PlaylistService.RemoveTracks(source, list);
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' oluşturuldu, {removed} parça '{source.Name}' listesinden taşındı (Ctrl+Z)");
    }

    void RemoveSelectedOrSingleTracks(int fallbackIndex)
    {
        if (ActivePlaylist is null) return;
        if (PlaylistService.SelectedTracks.Count > 1)
        {
            int n = PlaylistService.RemoveTracks(ActivePlaylist, PlaylistService.SelectedTracks.ToList());
            ShowToast($"{n} parça kaldırıldı (Ctrl+Z ile geri al)");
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
            SafeUiInvoke(() => ShowToast(removed > 0 ? $"{removed} yinelenen kaldırıldı" : "Yinelenen parça yok"));
        });
    }

    void DeduplicateAllPlaylists() => _ = DeduplicateAllPlaylistsAsync();

    Task DeduplicateAllPlaylistsAsync() => RunUiBoundaryAsync("DeduplicateAllPlaylists", async () =>
    {
        var (lists, total) = await PlaylistService.RemoveDuplicatesAllPlaylistsAsync();
        SafeUiInvoke(() => ShowToast(total > 0 ? $"{lists} listeden {total} yinelenen kaldırıldı (Ctrl+Z)" : "Hiçbir playlistte yinelenen yok"));
    });

    void RemoveMissingAllPlaylists() => _ = RemoveMissingAllPlaylistsAsync();

    Task RemoveMissingAllPlaylistsAsync() => RunUiBoundaryAsync("RemoveMissingAllPlaylists", async () =>
    {
        var (lists, total) = await PlaylistService.RemoveMissingAllPlaylistsAsync();
        SafeUiInvoke(() => ShowToast(total > 0 ? $"{lists} listeden {total} eksik parça temizlendi (Ctrl+Z)" : "Hiçbir playlistte eksik parça yok"));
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
            ShowToast($"'{imported.Name}' açıldı ({imported.TrackCount} parça)");
            StateHasChanged();
        });
    });

    Task ExportPlaylistM3u8Async(PlaylistDocument? pl) => RunUiBoundaryAsync("ExportM3u8", async () =>
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".m3u8");
        if (string.IsNullOrWhiteSpace(target)) return;
        await Task.Run(() => PlaylistService.ExportM3u8(pl, target));
        SafeUiInvoke(() => ShowToast($"Dışa aktarıldı: {Path.GetFileName(target)}"));
    });

    Task ExportPlaylistMcpplAsync(PlaylistDocument? pl) => RunUiBoundaryAsync("ExportMcppl", async () =>
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, AppConstants.CustomPlaylistExtension);
        if (string.IsNullOrWhiteSpace(target)) return;
        await Task.Run(() => PlaylistService.ExportMcppl(pl, target));
        SafeUiInvoke(() => ShowToast($"Dışa aktarıldı: {Path.GetFileName(target)}"));
    });

    Task ExportPlaylistPlsAsync(PlaylistDocument? pl) => RunUiBoundaryAsync("ExportPls", async () =>
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".pls");
        if (string.IsNullOrWhiteSpace(target)) return;
        await Task.Run(() => PlaylistService.ExportPls(pl, target));
        SafeUiInvoke(() => ShowToast($"Dışa aktarıldı: {Path.GetFileName(target)}"));
    });

    Task ImportPlaylistsFromFolderAsync() => RunUiBoundaryAsync("ImportPlaylistsFolder", async () =>
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        var (imported, tracks) = await PlaylistService.ImportPlaylistsFromFolderAsync(folder);
        SafeUiInvoke(() => ShowToast(imported > 0 ? $"{imported} playlist ({tracks} parça) içe aktarıldı" : "Klasörde desteklenen playlist dosyası bulunamadı"));
    });

    Task ExportAllPlaylistsM3u8Async() => RunUiBoundaryAsync("ExportAllM3u8", async () =>
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        var (exported, tracks) = await Task.Run(() => PlaylistService.ExportAllPlaylistsAsM3u8(folder));
        SafeUiInvoke(() => ShowToast($"{exported} playlist ({tracks} parça) .m3u8 olarak aktarıldı"));
        WindowHostBridge.OpenInExplorer?.Invoke(folder);
    });

    Task ExportAllPlaylistsMcpplAsync() => RunUiBoundaryAsync("ExportAllMcppl", async () =>
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        var (exported, tracks) = await Task.Run(() => PlaylistService.ExportAllPlaylistsAsMcppl(folder));
        SafeUiInvoke(() => ShowToast($"{exported} playlist ({tracks} parça) .mcppl olarak yedeklendi"));
        WindowHostBridge.OpenInExplorer?.Invoke(folder);
    });

    Task ExportPlaylistHtmlAsync(PlaylistDocument pl) => RunUiBoundaryAsync("ExportHtml", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".html");
        if (string.IsNullOrWhiteSpace(target)) return;
        int n = await Task.Run(() => PlaylistService.ExportAsHtml(pl, target));
        SafeUiInvoke(() => ShowToast($"'{pl.Name}' ({n} parça) HTML raporu olarak aktarıldı"));
        WindowHostBridge.OpenInExplorer?.Invoke(target);
    });

    Task ExportPlaylistJsonAsync(PlaylistDocument pl) => RunUiBoundaryAsync("ExportJson", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".json");
        if (string.IsNullOrWhiteSpace(target)) return;
        int n = await Task.Run(() => PlaylistService.ExportAsJson(pl, target));
        SafeUiInvoke(() => ShowToast($"'{pl.Name}' ({n} parça) JSON olarak aktarıldı"));
        WindowHostBridge.OpenInExplorer?.Invoke(target);
    });

    void CopyTrackNamesToClipboard(List<TrackItem> tracks)
    {
        if (tracks.Count == 0) return;
        string text = string.Join(Environment.NewLine, tracks.Select(t =>
            string.IsNullOrWhiteSpace(t.Artist) ? t.DisplayTitle : $"{t.Artist} - {t.DisplayTitle}"));
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast(tracks.Count == 1 ? $"Kopyalandı: {tracks[0].DisplayTitle}" : $"{tracks.Count} parça adı panoya kopyalandı");
    }

    void CopyTrackPathsToClipboard(List<TrackItem> tracks)
    {
        if (tracks.Count == 0) return;
        string text = string.Join(Environment.NewLine, tracks.Select(t => t.FilePath));
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast(tracks.Count == 1 ? "Dosya yolu panoya kopyalandı" : $"{tracks.Count} dosya yolu panoya kopyalandı");
    }

    Task ExportPlaylistCsvAsync(PlaylistDocument pl) => RunUiBoundaryAsync("ExportCsv", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".csv");
        if (string.IsNullOrWhiteSpace(target)) return;
        int count = await Task.Run(() => PlaylistService.ExportAsCsv(pl, target));
        SafeUiInvoke(() => ShowToast($"{count} parça CSV olarak dışa aktarıldı: {Path.GetFileName(target)}"));
        WindowHostBridge.OpenInExplorer?.Invoke(target);
    });

    void OnSubsongWheel(WheelEventArgs e)
    {
        if (AudioEngine.SubsongCount <= 1) return;
        int delta = e.DeltaY < 0 ? -1 : 1;
        AudioEngine.StepSubsong(delta);
        ShowToast($"Alt-parça: {AudioEngine.CurrentSubsong + 1}/{AudioEngine.SubsongCount}");
    }

    void OpenSubsongPickerMenu(MouseEventArgs e)
    {
        int total = AudioEngine.SubsongCount;
        if (total <= 1) return;
        List<ContextMenuItem> items = [ContextMenuItem.Section($"Alt-Parça Seç (1–{total})")];
        int step = total > 32 ? (int)Math.Ceiling(total / 32.0) : 1;
        for (int i = 0; i < total; i += step)
        {
            int idx = i;
            items.Add(ContextMenuItem.Cmd($"Alt-Parça #{idx + 1:D2}", () =>
            {
                if (AudioEngine.SelectSubsong(idx))
                    ShowToast($"Alt-parça: {idx + 1}/{total}");
            }, isChecked: AudioEngine.CurrentSubsong == idx));
        }
        OpenContextMenu(e, "Alt-Parça (Subsong)", items);
    }

    Task ExportPlaylistDplAsync(PlaylistDocument? pl) => RunUiBoundaryAsync("ExportDpl", async () =>
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".dpl");
        if (string.IsNullOrWhiteSpace(target)) return;
        await Task.Run(() => PlaylistService.ExportDpl(pl, target));
        SafeUiInvoke(() => ShowToast($"PotPlayer .dpl aktarıldı: {Path.GetFileName(target)}"));
    });

    Task ExportMissingReportAsync(PlaylistDocument pl) => RunUiBoundaryAsync("ExportMissingReport", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync($"{pl.Name}_eksikler", ".txt");
        if (string.IsNullOrWhiteSpace(target)) return;
        int count = await Task.Run(() => PlaylistService.ExportMissingReport(pl, target));
        SafeUiInvoke(() => ShowToast(count > 0 ? $"{count} eksik parça raporlandı: {Path.GetFileName(target)}" : "Eksik parça yok"));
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
        if (pool.Count == 0) { ShowToast("Keşfedilecek parça yok"); return; }

        var recent = AudioEngine.History.Take(5).Select(static t => t.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = pool.Where(t => !recent.Contains(t.FilePath)).ToList();
        var pickFrom = fresh.Count > 0 ? fresh : pool;
        var chosen = pickFrom[Random.Shared.Next(pickFrom.Count)];
        await AudioEngine.PlayFromListAsync(pool, chosen);
        ShowToast($"Keşif: {chosen.DisplayTitle}");
    }

    void HandleNativeFilesDropped(string[] paths) =>
        _ = IngestDroppedOrPickedPathsAsync(paths);

    async Task PastePathsFromClipboardAsync()
    {
        if (WindowHostBridge.ReadClipboardPathsAsync is null) return;
        string[] paths = await WindowHostBridge.ReadClipboardPathsAsync();
        if (paths.Length == 0)
        {
            ShowToast("Panoda geçerli müzik dosyası veya klasör yolu yok");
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
        ShowToast($"Seçili {playable.Count} parça oynatılıyor");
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
            if (merged is null) { ShowToast("Birleştirilecek parça bulunamadı"); return; }
            PlaylistService.SetActivePlaylist(merged);
            ShowToast($"'{merged.Name}' oluşturuldu ({merged.TrackCount} tekil parça)");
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
        ShowToast($"{track.Bookmarks.Count} yer imi panoya kopyalandı");
    }

    void StepContextualChapter(int delta)
    {
        if (AudioEngine.SubsongCount > 1 && AudioEngine.StepSubsong(delta))
        {
            ShowToast($"Alt-Parça: {AudioEngine.CurrentSubsong + 1}/{AudioEngine.SubsongCount}");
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
            if (created is null) { ShowToast("Bu ölçüte uyan parça bulunamadı"); return; }
            PlaylistService.SetActivePlaylist(created);
            ShowToast($"'{created.Name}' ({created.TrackCount} parça) oluşturuldu");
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
            if (created is null) { ShowToast("Birden fazla playlistte tekrarlayan parça yok"); return; }
            PlaylistService.SetActivePlaylist(created);
            ShowToast($"'{created.Name}' ({created.TrackCount} ortak parça) oluşturuldu");
            StateHasChanged();
        });
    });

    Task CopyTracksToFolderAsync(List<TrackItem> tracks) => RunUiBoundaryAsync("CopyTracksToFolder", async () =>
    {
        if (tracks.Count == 0 || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;

        var (copied, lastDst) = await Task.Run(() =>
        {
            int count = 0;
            string? last = null;
            foreach (var track in tracks)
            {
                if (!File.Exists(track.FilePath)) continue;
                string fileName = Path.GetFileName(track.FilePath);
                string dst = Path.Combine(folder, fileName);
                int n = 2;
                while (File.Exists(dst))
                    dst = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(fileName)} ({n++}){Path.GetExtension(fileName)}");
                File.Copy(track.FilePath, dst, overwrite: false);
                last = dst;
                count++;
            }
            return (count, last);
        });

        SafeUiInvoke(() => ShowToast(copied == 1 ? $"Kopyalandı: {Path.GetFileName(lastDst)}" : $"{copied} dosya kopyalandı"));
        if (lastDst is not null) WindowHostBridge.OpenInExplorer?.Invoke(lastDst);
    });

    async Task FindUncategorizedInFolderAsync()
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        ShowToast("Listelenmemiş müzikler taranıyor...");
        var res = await PlaylistService.FindUncategorizedTracksInFolderAsync(folder);
        if (res.CreatedPlaylist is not null)
        {
            PlaylistService.SetActivePlaylist(res.CreatedPlaylist);
            _ = PlaylistService.EnrichPlaylistMetadataAsync(res.CreatedPlaylist);
            ShowToast($"{res.UncategorizedCount} listelenmemiş parça → '{res.CreatedPlaylist.Name}'");
        }
        else
        {
            ShowToast($"Taranan {res.ScannedFiles} parçanın tamamı zaten playlistlerde");
        }
    }

    async Task BatchStampAllPlaylistsAsync()
    {
        if (IsRepairing) return;
        IsRepairing = true;
        ShowToast("Tüm playlistler GUID damgalanıyor...");
        try
        {
            var res = await PlaylistService.BatchStampAllPlaylistsAsync();
            ShowToast($"GUID: {res.NewlyStamped} yeni, {res.AlreadyStamped} mevcut, {res.Missing} eksik");
        }
        finally { IsRepairing = false; }
    }

    void CreateWorkspaceBackupZip() => _ = CreateWorkspaceBackupZipAsync();

    Task CreateWorkspaceBackupZipAsync() => RunUiBoundaryAsync("CreateWorkspaceBackup", async () =>
    {
        var (zipPath, count) = await Task.Run(PlaylistService.CreateWorkspaceBackupZip);
        SafeUiInvoke(() => ShowToast($"Yedek alındı ({count} dosya): {Path.GetFileName(zipPath)}"));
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
                    ? (IsShellIntegrated ? "Explorer sağ-tık ve .mcppl kaydedildi" : "Explorer entegrasyonu kaldırıldı")
                    : "Explorer entegrasyonu güncellenemedi");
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
                    ShowToast($"{summary.AddedCount} parça '{summary.TargetPlaylistName}' listesine eklendi");
                else if (summary.ImportedPlaylistCount > 0)
                    ShowToast($"{summary.ImportedPlaylistCount} playlist açıldı");
                else if (summary.SkippedDuplicateCount > 0)
                    ShowToast($"Tüm parçalar zaten '{summary.TargetPlaylistName}' içinde ({summary.SkippedDuplicateCount} yinelenen atlandı)");
                StateHasChanged();
            });
        });
    #endregion

    #region GUID Missing Track Repair
    void HandleMissingTrackEncountered(TrackItem missing) =>
        _ = InvokeAsync(() => DialogWindowState.OpenMissingTrackDialog(missing));

    static void PromptRepairTrack(TrackItem track) => DialogWindowState.OpenMissingTrackDialog(track);
    static void CloseMissingModal() => DialogWindowState.CloseCompactDialog();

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
        ShowToast("GUID ile parça aranıyor...");
        try
        {
            string? found = await TrackIdentityService.LocateMovedTrackAsync(track.TrackGuid, track.FilePath, BuildRepairSearchRoots());
            if (found is not null)
            {
                activePl.NotifyTrackRelocated(track, found);
                Events.MainEvents.NotifyTrackIdentityUpdated(found);
                PlaylistService.SavePlaylist(activePl);
                ShowToast($"Onarıldı: {Path.GetFileName(found)}");
                await PlayTrackFromActivePlaylistAsync(track);
            }
            else
            {
                ShowToast("Parça bilinen konumlarda bulunamadı");
            }
        }
        finally { IsRepairing = false; }
    }

    async Task RepairAllPlaylistsAsync()
    {
        if (IsRepairing) return;
        IsRepairing = true;
        ShowToast("Tüm playlistler GUID ile onarılıyor...");
        try
        {
            var report = await PlaylistService.RepairAllPlaylistsAsync(BuildRepairSearchRoots());
            ShowToast(report.RepairedCount > 0 ? $"{report.RepairedCount} parça onarıldı" : "Onarılacak eksik parça yok");
        }
        finally { IsRepairing = false; }
    }

    async Task RepairPlaylistInCustomFolderAsync(PlaylistDocument pl)
    {
        if (IsRepairing || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        IsRepairing = true;
        ShowToast($"'{Path.GetFileName(folder)}' içinde GUID aranıyor...");
        try
        {
            var rep = await PlaylistService.RepairPlaylistAsync(pl, [folder]);
            ShowToast(rep.RepairedCount > 0 ? $"{rep.RepairedCount} parça yeni klasörde onarıldı" : "Bu klasörde eşleşen parça bulunamadı");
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
        ShowToast("Seçilen klasörde GUID aranıyor...");
        try
        {
            string? found = await TrackIdentityService.LocateMovedTrackAsync(track.TrackGuid, track.FilePath, [folder]);
            if (found is not null)
            {
                activePl.NotifyTrackRelocated(track, found);
                Events.MainEvents.NotifyTrackIdentityUpdated(found);
                PlaylistService.SavePlaylist(activePl);
                ShowToast($"Onarıldı: {Path.GetFileName(found)}");
                await PlayTrackFromActivePlaylistAsync(track);
            }
            else
            {
                ShowToast("Seçilen klasörde eşleşme bulunamadı");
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
        ShowToast($"Zaman damgası kopyalandı: {ts}");
    }

    async Task OnAbChipClickAsync(MouseEventArgs e, TimeSpan loopA)
    {
        if (e.ShiftKey && AudioEngine.CurrentTrack is { } cur && AudioEngine.LoopB is not null)
        {
            await ExportTrackToWavAsync(cur, AudioEngine.LoopA, AudioEngine.LoopB);
            return;
        }
        AudioEngine.Seek(loopA);
        ShowToast($"A noktası: {TrackItem.FormatTime(loopA)}");
    }

    void CopyTrackerNotes(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast("Tracker notları panoya kopyalandı");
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
