using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;
using MyCoolPlayer.MainProject.Services.Culture;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Pages;

/// <summary>Studio audio deck controls: 10-band EQ, speed, dim, sleep timer, A-B loop, visualizer, tracker, and transport.</summary>
public partial class Home
{
    #region EQ, Speed, Sleep Timer, Playback & Transport
    void SetPlaybackSpeed(float rate)
    {
        AudioEngine.PlaybackSpeed = rate;
        ApplicationServices.SaveSettings();
        ShowToast($"Hız: {rate:0.##}x");
    }

    void OnSpeedWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.05f : -0.05f;
        float next = MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed + delta, 0.5f, 2.0f), 2);
        SetPlaybackSpeed(next);
    }

    void OpenSpeedContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section("Oynatma Hızı")];
        foreach (float sp in new[] { 0.5f, 0.75f, 0.9f, 1.0f, 1.15f, 1.25f, 1.5f, 2.0f })
        {
            float rate = sp;
            items.Add(ContextMenuItem.Cmd(rate == 1.0f ? "1.0x (Normal)" : $"{rate:0.##}x", () => SetPlaybackSpeed(rate),
                isChecked: MathF.Abs(AudioEngine.PlaybackSpeed - rate) < 0.02f));
        }
        OpenContextMenu(e, "Oynatma Hızı", items);
    }

    void SetSleepTimer(int? minutes)
    {
        AudioEngine.SetSleepTimerMinutes(minutes);
        ShowToast(minutes is > 0 ? $"Uyku zamanlayıcısı: {minutes} dk (son 15 sn fade-out)" : "Uyku zamanlayıcısı iptal edildi");
    }

    void CycleSleepTimer(bool cancel = false)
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

    static List<string>? _focusHiddenPanels;

    void ToggleFocusMode()
    {
        if (_focusHiddenPanels is { Count: > 0 } saved)
        {
            _focusHiddenPanels = null;
            foreach (string pid in saved)
                WindowHostBridge.OpenPanelWindow?.Invoke(pid);
            ShowToast($"Odak modu kapandı ({saved.Count} panel geri yüklendi)");
            return;
        }

        var openSecondary = (WindowHostBridge.GetOpenWindowsInfo?.Invoke() ?? [])
            .Select(w => w.PanelId)
            .Where(id => !string.Equals(id, LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase) && !LayoutService.IsEphemeralPanel(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (openSecondary.Count == 0)
        {
            ShowToast("Gizlenecek yardımcı panel yok");
            return;
        }

        _focusHiddenPanels = openSecondary;
        foreach (string pid in openSecondary)
            WindowHostBridge.ClosePanelWindow?.Invoke(pid);
        ShowToast($"Odak modu açık ({openSecondary.Count} panel gizlendi — Alt+F ile geri yükle)");
    }

    void ExtendSleepTimer(int addMinutes)
    {
        if (AudioEngine.SleepTimerRemaining is not { } rem) return;
        int nextMin = Math.Clamp((int)Math.Ceiling(rem.TotalMinutes) + addMinutes, 1, 240);
        AudioEngine.SetSleepTimerMinutes(nextMin);
        ShowToast($"Uyku zamanlayıcısı +{addMinutes} dk uzatıldı ({nextMin} dk)");
    }

    void OnSleepTimerWheel(WheelEventArgs e)
    {
        if (AudioEngine.SleepTimerRemaining is not { } rem) return;
        int step = e.ShiftKey ? 1 : 5;
        int delta = e.DeltaY < 0 ? step : -step;
        int nextMin = Math.Clamp((int)Math.Ceiling(rem.TotalMinutes) + delta, 1, 240);
        AudioEngine.SetSleepTimerMinutes(nextMin);
        ShowToast($"Uyku zamanlayıcısı: {nextMin} dk");
    }

    void OnAbChipWheel(WheelEventArgs e)
    {
        if (AudioEngine.LoopA is null || AudioEngine.LoopB is null) return;
        if (e.ShiftKey)
        {
            double factor = e.DeltaY < 0 ? 2.0 : 0.5;
            AudioEngine.ScaleAbLoop(factor);
        }
        else
        {
            double delta = e.DeltaY < 0 ? 2.0 : -2.0;
            AudioEngine.ShiftAbLoop(delta);
        }
        if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b)
            ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}");
    }

    void OnNowTitleClick(MouseEventArgs e)
    {
        if (AudioEngine.CurrentTrack is not { } cur) return;
        if (e.AltKey)
        {
            WindowHostBridge.OpenInExplorer?.Invoke(cur.FilePath);
            ShowToast($"Klasörde açıldı: {cur.FileName}");
            return;
        }
        if (e.ShiftKey)
        {
            CopyTrackPathsToClipboard([cur]);
            return;
        }
        CopyCurrentTrackTitle();
    }

    void CopyCurrentTrackTitle()
    {
        if (AudioEngine.CurrentTrack is not { } cur) return;
        string text = string.IsNullOrWhiteSpace(cur.Artist) ? cur.DisplayTitle : $"{cur.Artist} - {cur.DisplayTitle}";
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast($"Kopyalandı: {text}");
    }

    string NewEqPresetName = string.Empty;

    void ApplyEqPreset(string preset)
    {
        AudioEngine.Equalizer.Bypassed = false;
        AudioEngine.Equalizer.ApplyPreset(preset);
        AudioEngine.Equalizer.Enabled = preset != "Flat";
        AudioEngine.Equalizer.SaveToSettings();
        StateHasChanged();
    }

    void ToggleEqBypass()
    {
        AudioEngine.Equalizer.Bypassed = !AudioEngine.Equalizer.Bypassed;
        ShowToast(AudioEngine.Equalizer.Bypassed ? "EQ A/B: Ham Ses (Bypass)" : "EQ A/B: Aktif Eğri");
        StateHasChanged();
    }

    void ResetEqBand(int band)
    {
        AudioEngine.Equalizer.SetGain(band, 0f);
        AudioEngine.Equalizer.SaveToSettings();
        StateHasChanged();
    }

    void SaveCustomEqPreset()
    {
        string name = NewEqPresetName.Trim();
        if (name.Length == 0) return;
        if (AudioEngine.Equalizer.SaveCustomPreset(name))
        {
            NewEqPresetName = string.Empty;
            ShowToast($"EQ ön ayarı kaydedildi: {name}");
        }
        else
        {
            ShowToast("Geçersiz veya yerleşik ön ayar adı");
        }
    }

    void DeleteCustomEqPreset(string name)
    {
        if (AudioEngine.Equalizer.DeleteCustomPreset(name))
            ShowToast($"EQ ön ayarı silindi: {name}");
    }

    void OnEqBandInput(int band, ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float db))
        {
            AudioEngine.Equalizer.Enabled = true;
            AudioEngine.Equalizer.SetGain(band, db);
            AudioEngine.Equalizer.SaveToSettings();
        }
    }

    void OnEqBandWheel(int band, WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.5f : -0.5f;
        if (e.ShiftKey)
        {
            AudioEngine.Equalizer.Enabled = true;
            AudioEngine.Equalizer.ShiftAllGains(delta);
            ShowToast($"Tüm EQ bantları: {delta:+0.#;-0.#} dB");
            return;
        }
        float next = MathF.Round(Math.Clamp(AudioEngine.Equalizer.GetGain(band) + delta, -12f, 12f) * 2f) / 2f;
        AudioEngine.Equalizer.Enabled = true;
        AudioEngine.Equalizer.SetGain(band, next);
        AudioEngine.Equalizer.SaveToSettings();
    }

    void OnEqPreampInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float db))
        {
            AudioEngine.Equalizer.PreampDb = Math.Clamp(db, -6f, 6f);
            AudioEngine.Equalizer.SaveToSettings();
        }
    }

    void OnEqPreampWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.5f : -0.5f;
        float next = MathF.Round(Math.Clamp(AudioEngine.Equalizer.PreampDb + delta, -6f, 6f) * 2f) / 2f;
        AudioEngine.Equalizer.PreampDb = next;
        AudioEngine.Equalizer.SaveToSettings();
    }

    void ResetEqPreamp()
    {
        AudioEngine.Equalizer.PreampDb = 0f;
        AudioEngine.Equalizer.SaveToSettings();
    }

    void OnStereoBalanceInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
        {
            AudioEngine.Equalizer.Balance = Math.Clamp(val, -1f, 1f);
            AudioEngine.Equalizer.SaveToSettings();
        }
    }

    void OnStereoBalanceWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.05f : -0.05f;
        float next = MathF.Round(Math.Clamp(AudioEngine.Equalizer.Balance + delta, -1f, 1f) * 20f) / 20f;
        AudioEngine.Equalizer.Balance = next;
        AudioEngine.Equalizer.SaveToSettings();
    }

    async Task ExportAllMissingReportAsync()
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync($"MyCoolPlayer_tum_eksikler_{DateTime.Now:yyyyMMdd}", ".txt");
        if (string.IsNullOrWhiteSpace(target)) return;
        var (lists, total) = PlaylistService.ExportAllMissingReport(target);
        ShowToast(total > 0 ? $"{lists} listede {total} eksik raporlandı: {Path.GetFileName(target)}" : "Hiçbir playlistte eksik parça yok");
        if (total > 0) WindowHostBridge.OpenInExplorer?.Invoke(target);
    }

    void ResetStereoBalance()
    {
        AudioEngine.Equalizer.Balance = 0f;
        AudioEngine.Equalizer.SaveToSettings();
    }

    static string FormatStereoBalance(float bal)
    {
        if (MathF.Abs(bal) < 0.03f) return "C";
        int pct = (int)MathF.Round(MathF.Abs(bal) * 100f);
        return bal < 0f ? $"L{pct}" : $"R{pct}";
    }

    static readonly (float Width, string Label)[] StereoWidthPresets =
    [
        (0.0f, "Mono"),
        (0.5f, "Amiga"),
        (1.0f, "100%"),
        (1.4f, "Geniş")
    ];

    void SetStereoWidth(float width)
    {
        AudioEngine.Equalizer.StereoWidth = Math.Clamp(width, 0f, 1.5f);
        AudioEngine.Equalizer.SaveToSettings();
        string lbl = StereoWidthPresets.FirstOrDefault(p => MathF.Abs(p.Width - width) < 0.05f).Label ?? $"{(int)(width * 100)}%";
        ShowToast($"Stereo Genişlik: {lbl}");
    }

    void OnOutputDeviceChanged(ChangeEventArgs e)
    {
        string id = e.Value?.ToString() ?? string.Empty;
        AudioEngine.SetOutputDevice(id);
        string name = AvailableOutputDevices.FirstOrDefault(d => d.Id == id)?.Name ?? Strings.DefaultAudioDevice;
        ShowToast($"Çıkış: {name}");
    }

    void SetCrossfadeSeconds(float sec)
    {
        AudioEngine.CrossfadeSeconds = sec;
        ShowToast(sec > 0f ? $"Crossfade: {sec:0} sn" : "Crossfade: Kapalı");
    }

    void OnVolumeWheel(WheelEventArgs e)
    {
        float step = e.ShiftKey ? 0.01f : 0.05f;
        float delta = e.DeltaY < 0 ? step : -step;
        AudioEngine.Volume = MathF.Round(Math.Clamp(AudioEngine.Volume + delta, 0f, 1.5f), 2);
        ApplicationServices.SaveSettings();
    }

    void OnVolumePctClick(MouseEventArgs e)
    {
        if (e.AltKey)
        {
            ToggleDim();
            return;
        }
        if (e.ShiftKey)
        {
            AudioEngine.Volume = MathF.Abs(AudioEngine.Volume - 1.25f) < 0.02f ? 1.0f : 1.25f;
            ApplicationServices.SaveSettings();
            ShowToast(AudioEngine.Volume > 1.05f ? "Preamp Boost: %125" : "Ses: %100");
            return;
        }
        ResetVolumeQuick();
    }

    void ToggleDim()
    {
        bool dimmed = AudioEngine.ToggleDim();
        ApplicationServices.SaveSettings();
        int pct = (int)Math.Round(AudioEngine.Volume * 100);
        ShowToast(dimmed ? $"DIM Açık (Ses: %{pct})" : $"DIM Kapalı (Ses: %{pct})");
    }

    void CycleEqPreset(int step = 1)
    {
        string preset = AudioEngine.Equalizer.CyclePreset(step);
        ShowToast($"EQ Ön Ayarı: {preset}");
    }

    void ResetVolumeQuick()
    {
        AudioEngine.Volume = MathF.Abs(AudioEngine.Volume - 1.0f) < 0.02f ? 0.85f : 1.0f;
        ApplicationServices.SaveSettings();
        ShowToast($"Ses: {(int)Math.Round(AudioEngine.Volume * 100)}%");
    }

    void OpenVolumeContextMenu(MouseEventArgs e)
    {
        void SetVol(float v)
        {
            AudioEngine.IsMuted = false;
            AudioEngine.Volume = v;
            ApplicationServices.SaveSettings();
            ShowToast($"Ses: {(int)Math.Round(v * 100)}%");
        }
        int curPct = (int)Math.Round(AudioEngine.Volume * 100);
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Section("Hızlı Ses Seviyeleri"),
            ContextMenuItem.Cmd("%25", () => SetVol(0.25f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 25) <= 1),
            ContextMenuItem.Cmd("%50", () => SetVol(0.50f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 50) <= 1),
            ContextMenuItem.Cmd("%75", () => SetVol(0.75f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 75) <= 1),
            ContextMenuItem.Cmd("%85 (Varsayılan)", () => SetVol(0.85f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 85) <= 1),
            ContextMenuItem.Cmd("%100 (Doğal)", () => SetVol(1.00f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 100) <= 1),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("%125 (Preamp Boost)", () => SetVol(1.25f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 125) <= 1),
            ContextMenuItem.Cmd("%150 (Maks Boost)", () => SetVol(1.50f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 150) <= 1),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(AudioEngine.IsDimmed ? "DIM Kapat (Eski Sese Dön)" : "DIM Aç (Stüdyo %25 Kıs)", ToggleDim, "Shift+M", isChecked: AudioEngine.IsDimmed),
            ContextMenuItem.Cmd(AudioEngine.IsMuted ? "Sesi Aç (Unmute)" : "Sesi Kapat (Mute)", ToggleMute, "M", isChecked: AudioEngine.IsMuted)
        ];
        OpenContextMenu(e, "Ses Seviyesi", items);
    }

    void OnSeekWheel(WheelEventArgs e)
    {
        if (!AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero) return;
        double step = e.ShiftKey ? 1.0 : 5.0;
        double deltaSec = e.DeltaY < 0 ? step : -step;
        AudioEngine.Seek(AudioEngine.Position + TimeSpan.FromSeconds(deltaSec));
    }

    void OnSeekAuxClick(MouseEventArgs e)
    {
        if (e.Button != 1 || !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero) return;
        if (e.ShiftKey)
        {
            AudioEngine.Seek(TimeSpan.FromSeconds(AudioEngine.Duration.TotalSeconds * 0.5));
            ShowToast("Parça ortasına (%50) atlandı");
        }
        else
        {
            AudioEngine.Seek(TimeSpan.Zero);
            ShowToast("Başa sarıldı (00:00)");
        }
    }

    void CopyPlaylistStatsSummary(PlaylistDocument? pl)
    {
        if (pl is null) return;
        WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistStatsSummary(pl));
        ShowToast($"'{pl.Name}' istatistik özeti panoya kopyalandı");
    }

    async Task CycleNextVisualizerModeAsync()
    {
        int curIdx = Array.FindIndex(VisualizerModes, m => string.Equals(m.Id, SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase));
        var next = VisualizerModes[(curIdx + 1) % VisualizerModes.Length];
        await SelectVisualizerModeAsync(next.Id);
        ShowToast($"Görselleştirici: {next.Label()}");
    }

    async Task OnVisualizerModesWheel(WheelEventArgs e)
    {
        int curIdx = Array.FindIndex(VisualizerModes, m => string.Equals(m.Id, SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase));
        if (curIdx < 0) curIdx = 0;
        int step = e.DeltaY < 0 ? -1 : 1;
        var next = VisualizerModes[(curIdx + step + VisualizerModes.Length) % VisualizerModes.Length];
        await SelectVisualizerModeAsync(next.Id);
        ShowToast($"Görselleştirici: {next.Label()}");
    }

    void CopyAllPlaylistsOverviewMarkdown()
    {
        if (PlaylistService.Playlists.Count == 0) return;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("| # | Playlist | Parça | Süre | Boyut | Baskın Tür |");
        sb.AppendLine("| --- | --- | ---: | ---: | ---: | --- |");
        int i = 1;
        foreach (var pl in PlaylistService.Playlists)
        {
            var st = PlaylistService.GetPlaylistStats(pl);
            string dur = st.TotalDuration.TotalHours >= 1 ? st.TotalDuration.ToString(@"hh\:mm\:ss") : st.TotalDuration.ToString(@"mm\:ss");
            string sz = st.TotalBytes > 0 ? FormatFileSize(st.TotalBytes) : "—";
            string topFmt = st.ExtensionCounts.OrderByDescending(kv => kv.Value).FirstOrDefault().Key is { Length: > 0 } ext ? $".{ext}" : "—";
            sb.AppendLine($"| {i++} | {pl.Name.Replace("|", "\\|")} | {st.TotalTracks} | {dur} | {sz} | {topFmt} |");
        }
        WindowHostBridge.CopyTextToClipboard?.Invoke(sb.ToString().TrimEnd());
        ShowToast($"{PlaylistService.Playlists.Count} playlist özeti Markdown olarak kopyalandı");
    }

    void OnVisualizerWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.15f : -0.15f;
        VisualizerSensitivity = MathF.Round(Math.Clamp(VisualizerSensitivity + delta, 0.60f, 3.00f), 2);
        AppSettings.VisualizerSensitivity.Value = VisualizerSensitivity;
        ApplicationServices.SaveSettings();
        ShowToast($"Hassasiyet: {VisualizerSensitivity:F2}x");
    }

    void CreatePlaylistFromFilteredTracks()
    {
        if (FilteredTracks.Count == 0) return;
        string suffix = !string.IsNullOrWhiteSpace(SearchQuery)
            ? SearchQuery.Trim()
            : (HasActiveTrackFilter ? ActiveTrackFilterLabel : "Süzülen");
        string name = $"{ActivePlaylist?.Name ?? "Liste"} ({suffix})";
        var created = PlaylistService.CreatePlaylistFromTracks(name, FilteredTracks.ToList());
        PlaylistService.SetActivePlaylist(created);
        ClearTrackFilters();
        SearchQuery = string.Empty;
        ShowToast($"'{created.Name}' oluşturuldu ({created.Tracks.Count} parça)");
    }

    string MetaEditTitle { get; set; } = string.Empty;
    string MetaEditArtist { get; set; } = string.Empty;

    static void StartEditTrackMetadata(TrackItem track) => DialogWindowState.OpenTrackMetadataDialog(track);

    static void CancelEditTrackMetadata() => DialogWindowState.CloseCompactDialog();

    void OnMetaEditKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") ConfirmEditTrackMetadata();
        else if (e.Key == "Escape") CancelEditTrackMetadata();
    }

    void ConfirmEditTrackMetadata()
    {
        if (DialogWindowState.TargetTrack is not { } tr)
        {
            DialogWindowState.CloseCompactDialog();
            return;
        }
        PlaylistService.SetTrackTitleAndArtist(tr, MetaEditTitle, MetaEditArtist);
        ShowToast($"Güncellendi: {tr.DisplayTitle}{(string.IsNullOrWhiteSpace(tr.Artist) ? "" : $" · {tr.Artist}")}");
        DialogWindowState.CloseCompactDialog();
    }

    void OnSubsongAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.SubsongCount > 1 && AudioEngine.SelectSubsong(0))
            ShowToast("Alt-Parça: 1/" + AudioEngine.SubsongCount);
    }

    static void StartEditTrackNote(TrackItem track) => DialogWindowState.OpenTrackNoteDialog(track);
    static void StartBatchEditTrackNotes(List<TrackItem> tracks) => DialogWindowState.OpenBatchTrackNoteDialog(tracks);
    static void CancelEditTrackNote() => DialogWindowState.CloseCompactDialog();

    void OnNoteKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") ConfirmEditTrackNote();
        else if (e.Key == "Escape") CancelEditTrackNote();
    }

    void ConfirmEditTrackNote()
    {
        if (DialogWindowState.TargetTracks is { Count: > 0 } batch)
        {
            string addition = NoteEditValue.Trim();
            if (addition.Length > 0)
            {
                int updated = 0;
                foreach (var t in batch)
                {
                    string cur = (t.Note ?? string.Empty).Trim();
                    if (cur.Contains(addition, StringComparison.OrdinalIgnoreCase)) continue;
                    string merged = cur.Length == 0 ? addition : $"{cur} {addition}";
                    PlaylistService.SetTrackNote(t, merged);
                    updated++;
                }
                ShowToast(updated > 0 ? $"{updated} parçaya eklendi: {addition}" : "Seçili parçalarda bu etiket zaten var");
            }
            DialogWindowState.CloseCompactDialog();
            return;
        }
        if (DialogWindowState.TargetTrack is { } tr)
        {
            PlaylistService.SetTrackNote(tr, NoteEditValue);
            ShowToast(string.IsNullOrWhiteSpace(NoteEditValue) ? "Not temizlendi" : "Not kaydedildi");
        }
        DialogWindowState.CloseCompactDialog();
    }

    Task ExportPlaylistBundleAsync(PlaylistDocument pl) => RunUiBoundaryAsync("ExportPortableBundle", async () =>
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        ShowToast($"'{pl.Name}' paketleniyor...");
        var (copied, bundleDir) = await PlaylistService.ExportPortableBundleAsync(pl, folder);
        ShowToast($"{copied} dosya paketlendi → {Path.GetFileName(bundleDir)}");
        WindowHostBridge.OpenInExplorer?.Invoke(bundleDir);
    });

    Task ExportTrackToWavAsync(TrackItem? track, TimeSpan? start, TimeSpan? end) => RunUiBoundaryAsync("ExportTrackWav", async () =>
    {
        if (track is null || !File.Exists(track.FilePath) || WindowHostBridge.PickSaveFileAsync is null) return;
        string suffix = start is not null && end is not null ? "_clip" : string.Empty;
        string suggested = Path.GetFileNameWithoutExtension(track.FilePath) + suffix;
        string? target = await WindowHostBridge.PickSaveFileAsync(suggested, ".wav");
        if (string.IsNullOrWhiteSpace(target)) return;

        ShowToast("WAV dönüştürülüyor...");
        var res = await AudioExporterService.ExportToWavAsync(track.FilePath, target, start, end);
        ShowToast($"WAV kaydedildi ({res.DurationSeconds:F1}s · {FormatFileSize(res.BytesWritten)})");
        WindowHostBridge.OpenInExplorer?.Invoke(res.OutputPath);
    });

    async Task ExportTracksToWavFolderAsync(List<TrackItem> tracks)
    {
        var existing = tracks.Where(t => File.Exists(t.FilePath)).ToList();
        if (existing.Count == 0 || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;

        ShowToast($"{existing.Count} parça WAV'a dönüştürülüyor...");
        int ok = 0;
        long totalBytes = 0;
        string? lastOut = null;
        foreach (var tr in existing)
        {
            try
            {
                string baseName = Path.GetFileNameWithoutExtension(tr.FilePath);
                if (string.IsNullOrWhiteSpace(baseName)) baseName = "Track";
                string dst = Path.Combine(folder, baseName + ".wav");
                int n = 2;
                while (File.Exists(dst))
                    dst = Path.Combine(folder, $"{baseName} ({n++}).wav");

                var res = await AudioExporterService.ExportToWavAsync(tr.FilePath, dst, null, null);
                ok++;
                totalBytes += res.BytesWritten;
                lastOut = res.OutputPath;
            }
            catch (Exception ex)
            {
                Log($"Toplu WAV dışa aktarım hatası ('{tr.FileName}'): {ex.Message}", isRun: IsLogEnabled);
            }
        }

        ShowToast(ok > 0
            ? $"{ok}/{existing.Count} parça WAV olarak aktarıldı ({FormatFileSize(totalBytes)})"
            : "Hiçbir parça WAV olarak aktarılamadı");
        if (lastOut is not null)
            WindowHostBridge.OpenInExplorer?.Invoke(lastOut);
    }

    void ToggleSpecificTrackInPlaylist(TrackItem track, PlaylistDocument target)
    {
        bool added = PlaylistService.ToggleTrackInPlaylist(target, track);
        ShowToast(added ? $"'{track.DisplayTitle}' → {target.Name}" : $"'{track.DisplayTitle}' ← {target.Name} çıkarıldı");
    }

    void OpenRightTimeContextMenu(MouseEventArgs e)
    {
        var cur = AudioEngine.CurrentTrack;
        var dur = AudioEngine.Duration;
        var rem = dur > DisplayPosition ? dur - DisplayPosition : TimeSpan.Zero;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd("Toplam Süreyi Göster (mm:ss)", () =>
            {
                if (AppSettings.ShowRemainingTime.Value) ToggleRemainingTimeDisplay();
            }, isChecked: !AppSettings.ShowRemainingTime.Value),
            ContextMenuItem.Cmd("Kalan Süreyi Göster (-mm:ss)", () =>
            {
                if (!AppSettings.ShowRemainingTime.Value) ToggleRemainingTimeDisplay();
            }, isChecked: AppSettings.ShowRemainingTime.Value),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Konum / Toplam Süreyi Kopyala", () =>
            {
                if (cur is null) return;
                string txt = $"{cur.DisplayTitle} · {TrackItem.FormatTime(DisplayPosition)} / {TrackItem.FormatTime(dur)}";
                WindowHostBridge.CopyTextToClipboard?.Invoke(txt);
                ShowToast("Konum / toplam süre panoya kopyalandı");
            }, disabled: cur is null),
            ContextMenuItem.Cmd("Kalan Süreyi Kopyala", () =>
            {
                if (cur is null) return;
                string txt = $"{cur.DisplayTitle} · -{TrackItem.FormatTime(rem)} kaldı";
                WindowHostBridge.CopyTextToClipboard?.Invoke(txt);
                ShowToast("Kalan süre panoya kopyalandı");
            }, disabled: cur is null || dur <= TimeSpan.Zero),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Son 10 Saniyeye Atla (Outro Kontrolü)", () => SeekToOutro(10), disabled: !AudioEngine.CanSeek || dur.TotalSeconds <= 11),
            ContextMenuItem.Cmd("Bu Parçadan Sonra Durdur", ToggleStopAfterCurrentTrack, "Alt+S", isChecked: AudioEngine.StopAfterCurrentTrack)
        ];
        OpenContextMenu(e, "Süre Göstergesi", items);
    }

    void SeekToOutro(double secondsFromEnd = 10)
    {
        if (!AudioEngine.CanSeek || AudioEngine.Duration.TotalSeconds <= 2) return;
        double target = Math.Max(0, AudioEngine.Duration.TotalSeconds - secondsFromEnd);
        AudioEngine.Seek(TimeSpan.FromSeconds(target));
        ShowToast($"Son {secondsFromEnd:0} saniyeye atlandı ({TrackItem.FormatTime(TimeSpan.FromSeconds(target))})");
    }

    void ToggleAlwaysOnTop()
    {
        bool next = !IsAlwaysOnTop;
        IsAlwaysOnTop = next;
        ApplicationServices.SaveSettings();
        WindowHostBridge.SetAlwaysOnTopAll?.Invoke(next);
        MainEvents.Trigger("OnAppStateSynced");
        ShowToast(next ? "Her zaman üstte: Açık" : "Her zaman üstte: Kapalı");
    }

    Task PlayTrackFromActivePlaylistAsync(TrackItem track)
    {
        PlaylistService.SetSelectedTrack(track);
        var list = FilteredTracks.Count > 0 ? FilteredTracks : (ActivePlaylist?.Tracks ?? [track]);
        return AudioEngine.PlayFromListAsync(list, track);
    }

    async Task PlayTrackAtFirstBookmarkAsync(TrackItem track)
    {
        await PlayTrackFromActivePlaylistAsync(track);
        if (track.Bookmarks.Count > 0)
        {
            var sec = TimeSpan.FromSeconds(track.Bookmarks[0].Seconds);
            AudioEngine.Seek(sec);
            ShowToast($"Yer imi: {track.Bookmarks[0].Label}");
        }
    }

    Task PlayPlaylistFromStartAsync(PlaylistDocument pl)
    {
        PlaylistService.SetActivePlaylist(pl);
        if (pl.Tracks.Count == 0) return Task.CompletedTask;
        return AudioEngine.PlayFromListAsync(pl.Tracks, pl.Tracks[0]);
    }

    void TogglePlayPause()
    {
        if (AudioEngine.CurrentTrack is null)
        {
            if (SelectedTrack is not null) { _ = PlayTrackFromActivePlaylistAsync(SelectedTrack); return; }
            if (FilteredTracks.Count > 0) { _ = PlayTrackFromActivePlaylistAsync(FilteredTracks[0]); return; }
        }
        AudioEngine.TogglePlayPause();
    }

    void StopPlayback() { AudioEngine.Stop(); DisplayPosition = TimeSpan.Zero; }
    Task PreviousTrackAsync() => AudioEngine.PreviousAsync();
    Task NextTrackAsync() => AudioEngine.NextAsync();
    void ToggleShuffle() => AudioEngine.ToggleShuffle();
    void CycleRepeat() => AudioEngine.CycleRepeat();
    void ToggleMute() => AudioEngine.ToggleMute();

    async Task StepSelectedTrackAsync(int delta, bool extendSelection = false)
    {
        if (FilteredTracks.Count == 0) return;
        int curIdx = SelectedTrack is not null ? FilteredTracks.IndexOf(SelectedTrack) : -1;
        int nextIdx = curIdx < 0
            ? (delta > 0 ? 0 : FilteredTracks.Count - 1)
            : Math.Clamp(curIdx + delta, 0, FilteredTracks.Count - 1);
        if (extendSelection)
            PlaylistService.SelectTrackRange(FilteredTracks, FilteredTracks[nextIdx]);
        else
            PlaylistService.SetSelectedTrack(FilteredTracks[nextIdx]);
        try
        {
            if (TracksScrollElement is not null)
                await TracksScrollElement.ScrollToCenterAsync(nextIdx * AppStyles.TrackRowHeightPx);
        }
        catch (Exception ex) { Log($"ScrollToCenterAsync failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    async Task ScanNewFilesInPlaylistFoldersAsync(PlaylistDocument pl)
    {
        ShowToast($"'{pl.Name}' klasörleri taranıyor...");
        var (folders, added) = await PlaylistService.ScanNewFilesInPlaylistFoldersAsync(pl);
        if (added > 0) _ = PlaylistService.EnrichPlaylistMetadataAsync(pl);
        ShowToast(added > 0
            ? $"{folders} klasörden {added} yeni parça eklendi (Ctrl+Z)"
            : $"{folders} klasörde yeni müzik bulunamadı");
        StateHasChanged();
    }

    async Task RemoveCurrentTrackAndPlayNextAsync()
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null || ActivePlaylist is null) return;
        int idx = ActivePlaylist.Tracks.FindIndex(t =>
            string.Equals(t.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(cur.TrackGuid) && string.Equals(t.TrackGuid, cur.TrackGuid, StringComparison.OrdinalIgnoreCase)));
        if (idx < 0)
        {
            ShowToast("Çalan parça aktif playlistte değil");
            return;
        }
        string title = cur.DisplayTitle;
        PlaylistService.RemoveTrackAt(ActivePlaylist, idx);
        ShowToast($"'{title}' listeden çıkarıldı (Ctrl+Z)");
        if (ActivePlaylist.Tracks.Count > 0)
        {
            int nextIdx = Math.Clamp(idx, 0, ActivePlaylist.Tracks.Count - 1);
            await AudioEngine.PlayFromListAsync(ActivePlaylist.Tracks, ActivePlaylist.Tracks[nextIdx]);
        }
        else
        {
            AudioEngine.Stop();
        }
    }

    void CreatePlaylistFromUpNextQueue()
    {
        if (AudioEngine.UpNextQueue.Count == 0) return;
        var created = PlaylistService.CreatePlaylistFromTracks("Sıradaki Seçki", AudioEngine.UpNextQueue.ToList());
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' ({created.Tracks.Count} parça) oluşturuldu");
    }

    void EnqueueSelectedToUpNext()
    {
        if (PlaylistService.SelectedTracks.Count > 1)
        {
            var list = PlaylistService.SelectedTracks.ToList();
            AudioEngine.EnqueueUpNextRange(list);
            ShowToast($"{list.Count} parça Sıradaki kuyruğa eklendi");
            return;
        }
        var target = SelectedTrack ?? AudioEngine.CurrentTrack;
        if (target is null) { ShowToast("Önce bir parça seç"); return; }
        AudioEngine.EnqueueUpNext(target);
        ShowToast($"Kuyruğa eklendi: {target.DisplayTitle}");
    }

    bool _pendingSeekShift;
    bool _pendingSeekAlt;

    void OnSeekPointerDown(PointerEventArgs e)
    {
        _pendingSeekShift = e.ShiftKey;
        _pendingSeekAlt = e.AltKey;
    }

    void OnSeekInput(ChangeEventArgs e)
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
                var bm = PlaylistService.AddTrackBookmark(cur, target.TotalSeconds);
                ShowToast($"Yer imi eklendi: {bm.Label}");
                return;
            }
            if (isShift)
            {
                string st = AudioEngine.SetAbPointAt(target);
                if (st == "A" && AudioEngine.LoopA is { } la)
                    ShowToast($"A noktası: {TrackItem.FormatTime(la)}");
                else if (st == "AB" && AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b)
                    ShowToast($"A–B döngüsü: {TrackItem.FormatTime(a)} → {TrackItem.FormatTime(b)}");
                return;
            }
        }

        AudioEngine.SeekNormalized(ratio);
        DisplayPosition = AudioEngine.Position;
    }

    async Task ShuffleAndPlayPlaylistAsync(PlaylistDocument pl)
    {
        if (pl.Tracks.Count == 0) return;
        PlaylistService.SetActivePlaylist(pl);
        AudioEngine.Shuffle = true;
        var candidates = pl.Tracks.Where(t => !t.IsMissing).ToList();
        if (candidates.Count == 0) candidates = pl.Tracks;
        var pick = candidates[Random.Shared.Next(candidates.Count)];
        await AudioEngine.PlayFromListAsync(pl.Tracks, pick);
        ShowToast($"Rastgele çalınıyor: {pl.Name}");
    }

    void EnqueueRandomFromPlaylist(PlaylistDocument pl, int maxCount)
    {
        var pool = pl.Tracks.Where(t => !t.IsMissing).ToList();
        if (pool.Count == 0) pool = pl.Tracks.ToList();
        if (pool.Count == 0) return;
        for (int i = pool.Count - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }
        var chosen = pool.Take(Math.Min(maxCount, pool.Count)).ToList();
        AudioEngine.EnqueueUpNextRange(chosen);
        ShowToast($"'{pl.Name}' listesinden rastgele {chosen.Count} parça kuyruğa eklendi");
    }

    async Task RefreshPlaylistMetadataAsync(PlaylistDocument pl)
    {
        ShowToast($"'{pl.Name}' etiket & süre taraması başlatıldı...");
        await PlaylistService.EnrichPlaylistMetadataAsync(pl);
        ShowToast($"'{pl.Name}' etiket & süreleri yenilendi");
    }

    void OnVolumeInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float pct))
        {
            AudioEngine.Volume = pct / 100f;
            ApplicationServices.SaveSettings();
        }
    }

    Task SelectVisualizerModeAsync(string modeId)
    {
        SelectedVisualizerMode = modeId;
        ApplicationServices.SaveSettings();
        MainEvents.Trigger("OnVisualizerConfigChanged");
        return Task.CompletedTask;
    }

    void OnSensitivityInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
        {
            VisualizerSensitivity = Math.Clamp(val, 0.5f, 3.5f);
            ApplicationServices.SaveSettings();
            MainEvents.Trigger("OnAppStateSynced");
        }
    }

    void ResetVisualizerSensitivity()
    {
        VisualizerSensitivity = 1.65f;
        ApplicationServices.SaveSettings();
        MainEvents.Trigger("OnAppStateSynced");
        ShowToast("Görselleştirici hassasiyeti: 1.65x");
    }

    void OnHeaderDragAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1)
            ToggleAlwaysOnTop();
    }

    string FontSearchQuery = string.Empty;

    List<FontFamilyInfo> GetFilteredFeaturedFonts()
    {
        string q = FontSearchQuery.Trim();
        var all = SystemFontService.GetFeaturedFonts();
        return string.IsNullOrEmpty(q)
            ? [.. all]
            : all.Where(f => f.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    List<FontFamilyInfo> GetFilteredSystemFonts()
    {
        string q = FontSearchQuery.Trim();
        var all = SystemFontService.GetOtherSystemFonts();
        return string.IsNullOrEmpty(q)
            ? [.. all]
            : all.Where(f => f.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    void SelectUiFontFamily(string family)
    {
        if (string.IsNullOrWhiteSpace(family)) return;
        string clean = family.Trim();
        AppSettings.UiFontFamily.Value = clean;

        var info = SystemFontService.GetFamilyInfo(clean);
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
                .Where(w => w is >= AppStyles.MinEffectiveFontWeight and <= AppStyles.MaxEffectiveFontWeight)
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
        Events.MainEvents.Trigger("OnThemeChanged");
        ShowToast($"{Strings.FontFamilyLabel}: {AppSettings.UiFontFamily.Value} ({info.WeightBadge})");
    }

    void OnUiFontSizeInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float sz))
        {
            AppSettings.UiFontSizePx.Value = MathF.Round(Math.Clamp(sz, AppStyles.MinFontSizePx, AppStyles.MaxFontSizePx) * 2f) / 2f;
            ApplicationServices.SaveSettings();
            Events.MainEvents.Trigger("OnThemeChanged");
        }
    }

    void ResetUiFontSize()
    {
        AppSettings.UiFontSizePx.Value = AppStyles.DefaultFontSizePx;
        ApplicationServices.SaveSettings();
        Events.MainEvents.Trigger("OnThemeChanged");
        ShowToast($"{Strings.FontSizeLabel}: {AppStyles.DefaultFontSizePx:0} px");
    }

    void OnUiFontWeightInput(ChangeEventArgs e)
    {
        if (int.TryParse(e.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int offset))
        {
            SetUiFontWeightOffset(offset);
        }
    }

    void SetUiFontWeightOffset(int offset)
    {
        AppSettings.UiFontWeightOffset.Value = Math.Clamp(offset, AppStyles.MinFontWeightOffset, AppStyles.MaxFontWeightOffset);
        ApplicationServices.SaveSettings();
        Events.MainEvents.Trigger("OnThemeChanged");
    }

    void ResetUiFontWeight()
    {
        AppSettings.UiFontWeightOffset.Value = 0;
        ApplicationServices.SaveSettings();
        Events.MainEvents.Trigger("OnThemeChanged");
        ShowToast($"{Strings.FontWeightOffsetLabel}: 0");
    }

    void ResetAllTypography()
    {
        AppSettings.UiFontFamily.Value = "Segoe UI";
        AppSettings.UiFontSizePx.Value = AppStyles.DefaultFontSizePx;
        AppSettings.UiFontWeightOffset.Value = 0;
        FontSearchQuery = string.Empty;
        ApplicationServices.SaveSettings();
        Events.MainEvents.Trigger("OnThemeChanged");
        ShowToast($"{Strings.FontFamilyLabel}: Segoe UI (12 px)");
    }
    #endregion

    #region Culture, Loop Policy & Chip/Math Wave Lab
    const double PassportCompressionRatioThreshold = 1.05;
    const int DefaultPcmBytesPerSecond = 48000 * 2 * 2;

    /// <summary>Refreshes the cached Player Format Passport pill and Chip Lab badge without redundant per-frame lookups.</summary>
    /// <param name="forceRebuild">True to bypass the track/decoder cache key and rebuild immediately.</param>
    void RefreshPlayerPassportState(bool forceRebuild = false)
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
            string eraYear = ExtractCompactEraYear(encyclopedia?.EraYear);
            CompressionMiracleSummary? compression = BuildQuickCompressionSummary(cur, live, AudioEngine.Duration);
            string ratioPart = compression is { Ratio: >= PassportCompressionRatioThreshold }
                ? FormatCompactCompressionRatio(compression.Ratio)
                : string.Empty;

            List<string> parts = [];
            if (!string.IsNullOrEmpty(formatLabel)) parts.Add(formatLabel);
            if (!string.IsNullOrEmpty(eraYear)) parts.Add(eraYear);
            if (!string.IsNullOrEmpty(ratioPart)) parts.Add(ratioPart);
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
    }

    /// <summary>Computes a compression ratio summary for the active track without reading sibling NFO files.</summary>
    /// <param name="track">Active track item.</param>
    /// <param name="liveMetadata">Optional live metadata snapshot from the active decoder.</param>
    /// <param name="duration">Reported track duration.</param>
    /// <returns>Computed compression summary, or null when file size cannot be determined.</returns>
    static CompressionMiracleSummary? BuildQuickCompressionSummary(TrackItem track, RichCultureSnapshot? liveMetadata, TimeSpan duration)
    {
        if (liveMetadata?.Compression is { } liveStats)
            return FormatCultureCatalog.BuildCompressionMiracle(liveStats);

        long fileBytes = liveMetadata is { OriginalFileBytes: > 0 }
            ? liveMetadata.OriginalFileBytes
            : TrackSearchService.TryGetFileSize(track);
        if (fileBytes <= 0)
            return null;

        int pcmRate = liveMetadata is { DecodedPcmBytesPerSecond: > 0 }
            ? liveMetadata.DecodedPcmBytesPerSecond
            : DefaultPcmBytesPerSecond;
        return FormatCultureCatalog.BuildCompressionMiracle(new CompressionStats(fileBytes, fileBytes, duration, pcmRate));
    }

    /// <summary>Trims parenthetical notes from a format era string so the compact Player passport pill stays crisp.</summary>
    /// <param name="eraYear">Raw encyclopedia era string (for example <c>1995 (Chip: 1985)</c>).</param>
    /// <returns>Compact era text or empty string.</returns>
    static string ExtractCompactEraYear(string? eraYear)
    {
        if (string.IsNullOrWhiteSpace(eraYear))
            return string.Empty;

        string trimmed = eraYear.Trim();
        int parenIndex = trimmed.IndexOf(" (", StringComparison.Ordinal);
        return parenIndex > 0 ? trimmed[..parenIndex].TrimEnd() : trimmed;
    }

    /// <summary>Formats a compression ratio into a compact badge string such as <c>613×</c> or <c>12.5×</c>.</summary>
    /// <param name="ratio">Compression ratio greater than or equal to 1.05.</param>
    /// <returns>Formatted ratio string with multiplication sign.</returns>
    static string FormatCompactCompressionRatio(double ratio)
        => ratio >= 100.0
            ? $"{Math.Round(ratio).ToString("0", CultureInfo.InvariantCulture)}×"
            : $"{ratio.ToString("0.#", CultureInfo.InvariantCulture)}×";

    /// <summary>Returns true when the active studio equalizer output is stereo rather than collapsed to mono.</summary>
    /// <returns>True for stereo output; false for mono.</returns>
    static bool IsCurrentAudioStereo() => AudioEngine.Equalizer.StereoWidth > 0.01f;

    void RefreshCultureState(bool forceRebuild)
    {
        TrackItem? target = InspectedTrack ?? DialogWindowState.InspectedTrack ?? AudioEngine.CurrentTrack ?? SelectedTrack;
        bool isPlayingTarget = target is not null && AudioEngine.CurrentTrack is not null &&
            string.Equals(target.FilePath, AudioEngine.CurrentTrack.FilePath, StringComparison.OrdinalIgnoreCase);

        TrackCoverArt? art = isPlayingTarget
            ? (AudioEngine.ActiveArt ?? _inspectedCoverArt)
            : _inspectedCoverArt;
        TrackSidecarBundle sidecars = isPlayingTarget
            ? AudioEngine.ActiveSidecarBundle
            : (target is not null ? TrackSidecarService.LoadBundleForTrack(target.FilePath) : TrackSidecarBundle.Empty);

        string cacheKey = $"{target?.FilePath ?? string.Empty}|{isPlayingTarget}|{AudioEngine.CurrentSubsong}|{AudioEngine.ActiveDecoderName}|{AudioEngine.IsLoading}|{LocManager.Current}|{(int)AudioEngine.Duration.TotalSeconds}|{sidecars.AllDocuments.Count}|{(art is not null ? 1 : 0)}";
        CurrentLoopPolicy = AudioEngine.BuildLoopPolicyFromSettings();
        CurrentLoopState = AudioEngine.GetLoopPolicyState();

        if (!forceRebuild && string.Equals(_cultureModelCacheKey, cacheKey, StringComparison.Ordinal))
            return;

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

        CurrentCultureModel = FormatCultureCatalog.BuildCultureViewModel(
            target,
            live,
            rawComment,
            dur,
            richTracker,
            languageCode: null,
            sidecarBundle: sidecars,
            coverArt: art);
    }

    void RefreshChipLabState(bool forceOptions = false)
    {
        TrackItem? cur = AudioEngine.CurrentTrack;
        string optionsKey = $"{cur?.FilePath ?? string.Empty}|{AudioEngine.CurrentSubsong}|{AudioEngine.ActiveDecoderName}|{AudioEngine.IsLoading}|{LocManager.Current}";
        if (forceOptions || !string.Equals(_chipLabOptionsCacheKey, optionsKey, StringComparison.Ordinal))
        {
            _chipLabOptionsCacheKey = optionsKey;
            LiveHardwareOptions = AudioEngine.GetHardwareOptions();
            _chipLabPresets = AudioEngine.GetHardwarePresets();
        }

        LiveChipChannels = AudioEngine.GetChipChannels();
        LiveActiveVoiceCount = AudioEngine.ActiveChipVoiceCount;
        LiveMathTelemetry = AudioEngine.GetMathWaveTelemetry();
    }

    static string ResolveCurrentFormatKey()
    {
        if (AudioEngine.CurrentTrack is { Extension.Length: > 0 } cur)
            return cur.Extension.TrimStart('.').ToLowerInvariant();
        return AudioEngine.GetRichCultureMetadata()?.FormatKey?.Trim().TrimStart('.').ToLowerInvariant() ?? string.Empty;
    }

    /// <summary>Pushes isolated per-channel Corrscope waveforms when supported, or falls back to the master spectrum frame.</summary>
    /// <param name="renderChannelScopeAsync">Delegate submitting a multi-channel Corrscope payload.</param>
    /// <param name="renderFrameAsync">Delegate submitting a master spectrum/phase frame.</param>
    /// <param name="isChipLab">True when rendering for the Chip Lab canvas; false for the Player deck.</param>
    /// <param name="ct">Cancellation token for the realtime loop.</param>
    async Task PushCorrscopeOrMasterFrameAsync(
        Func<object, CancellationToken, ValueTask> renderChannelScopeAsync,
        Func<VisualizerFrame, CancellationToken, ValueTask> renderFrameAsync,
        bool isChipLab,
        CancellationToken ct)
    {
        bool hadPerChannel = isChipLab ? _chipLabHadPerChannelScope : _playerHadPerChannelScope;
        if (AudioEngine.SupportsPerChannelScope)
        {
            IReadOnlyList<ChipChannelInfo> channels = isChipLab && LiveChipChannels.Count > 0
                ? LiveChipChannels
                : AudioEngine.GetChipChannels();
            if (channels.Count > 0)
            {
                while (_scopeChannelBuffers.Count < channels.Count)
                    _scopeChannelBuffers.Add(new float[ScopeSampleWindow]);

                object[] payloadChannels = new object[channels.Count];
                for (int i = 0; i < channels.Count; i++)
                {
                    ChipChannelInfo ch = channels[i];
                    float[] buf = _scopeChannelBuffers[i];
                    int copied = AudioEngine.CopyChannelScope(ch.Index, buf);
                    float[] samples = copied == buf.Length ? buf : (copied > 0 ? buf[..copied] : []);
                    payloadChannels[i] = new
                    {
                        index = ch.Index,
                        name = ch.Name,
                        badge = ch.HardwareBadge,
                        muted = ch.Muted,
                        soloed = ch.Soloed,
                        vu = MathF.Max(ch.VuLeft, ch.VuRight),
                        samples
                    };
                }

                if (isChipLab) _chipLabHadPerChannelScope = true;
                else _playerHadPerChannelScope = true;

                await renderChannelScopeAsync(new
                {
                    triggerMode = "rising-zero",
                    channels = payloadChannels
                }, ct);
                return;
            }
        }

        if (hadPerChannel)
        {
            if (isChipLab) _chipLabHadPerChannelScope = false;
            else _playerHadPerChannelScope = false;

            await renderChannelScopeAsync(new
            {
                triggerMode = "rising-zero",
                channels = Array.Empty<object>()
            }, ct);
        }

        var fallbackFrame = AudioEngine.Spectrum.CaptureFrame(VisualizerSensitivity, AudioEngine.IsPlaying);
        await renderFrameAsync(fallbackFrame, ct);
    }

    void HandleLoopPolicyChanged(LoopPolicyConfig next)
    {
        AppSettings.LoopPolicyMode.Value = (int)next.Mode;
        AppSettings.LoopTargetCount.Value = Math.Clamp(next.TargetLoops, 1, 16);
        AppSettings.LoopMaxMinutes.Value = Math.Clamp((int)Math.Round(next.MaxDurationSeconds / 60.0), 1, 30);
        AppSettings.LoopFadeSeconds.Value = Math.Clamp(next.FadeOutSeconds, 1, 15);
        AppSettings.LoopPreferEmbeddedFade.Value = next.PreferEmbeddedFade;
        ApplicationServices.SaveSettings();
        AudioEngine.UpdateLoopPolicyFromSettings();
        CurrentLoopPolicy = AudioEngine.BuildLoopPolicyFromSettings();
        CurrentLoopState = AudioEngine.GetLoopPolicyState();
        MainEvents.Trigger("OnAppStateSynced");
        StateHasChanged();
    }

    void HandleCultureSubsongSelected(int index)
    {
        if (AudioEngine.SelectSubsong(index))
        {
            RefreshCultureState(forceRebuild: true);
            StateHasChanged();
        }
    }

    void HandleCultureMarkerSeek(TimeSpan target)
    {
        if (!AudioEngine.CanSeek) return;
        AudioEngine.Seek(target);
        DisplayPosition = AudioEngine.Position;
        StateHasChanged();
    }

    void HandleHardwareOptionChanged((string OptionId, string Value) change)
    {
        if (AudioEngine.ApplyHardwareOption(change.OptionId, change.Value))
        {
            RefreshChipLabState(forceOptions: true);
            StateHasChanged();
        }
    }

    /// <summary>Applies a one-click era or acoustic hardware preset and refreshes options, presets, and telemetry.</summary>
    /// <param name="presetId">Stable preset identifier from <see cref="HardwarePresetSpec.Id"/>.</param>
    /// <returns>Completed task once Chip Lab state is synchronized.</returns>
    Task HandleHardwarePresetAppliedAsync(string presetId)
    {
        if (AudioEngine.ApplyHardwarePreset(presetId))
        {
            RefreshChipLabState(forceOptions: true);
            StateHasChanged();
        }
        return Task.CompletedTask;
    }

    void HandleChipChannelMuteChanged((int ChannelIndex, bool Muted) change)
    {
        AudioEngine.SetChipChannelMute(change.ChannelIndex, change.Muted);
        LiveChipChannels = AudioEngine.GetChipChannels();
        StateHasChanged();
    }

    void HandleChipChannelSoloToggled(int channelIndex)
    {
        AudioEngine.ToggleChipChannelSolo(channelIndex);
        LiveChipChannels = AudioEngine.GetChipChannels();
        StateHasChanged();
    }

    void HandleChipInvertMutes()
    {
        AudioEngine.InvertChipChannelMute();
        LiveChipChannels = AudioEngine.GetChipChannels();
        StateHasChanged();
    }

    void HandleChipResetMutes()
    {
        AudioEngine.ResetChipChannelMutes();
        LiveChipChannels = AudioEngine.GetChipChannels();
        StateHasChanged();
    }

    Task HandleCanvasChannelActionAsync(CoreCanvas.CanvasChannelAction action)
    {
        IReadOnlyList<ChipChannelInfo> channels = AudioEngine.GetChipChannels();
        if (channels.Count == 0)
            return Task.CompletedTask;

        if (action.Solo)
        {
            AudioEngine.ToggleChipChannelSolo(action.ChannelIndex);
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
            AudioEngine.SetChipChannelMute(action.ChannelIndex, !currentlyMuted);
        }

        if (IsWindowOpen(LayoutService.PanelChipLab))
            LiveChipChannels = AudioEngine.GetChipChannels();

        StateHasChanged();
        return Task.CompletedTask;
    }

    /// <summary>Updates the active Chip Lab mathematical visualizer mode and pushes the config to <see cref="ChipLabPanel.MathCanvas"/>.</summary>
    /// <param name="modeId">Selected visualizer mode identifier.</param>
    async Task HandleChipLabCanvasModeChangedAsync(string modeId)
    {
        SelectedChipLabCanvasMode = modeId;
        if (_chipLabPanel?.MathCanvas is { IsReady: true } labCanvas)
            await labCanvas.SetConfigAsync(SelectedChipLabCanvasMode, VisualizerThemeConfig, default, SelectedChipLabPhaseVariant);
        StateHasChanged();
    }

    /// <summary>Updates the active Chip Lab phase projection variant and pushes the config to <see cref="ChipLabPanel.MathCanvas"/>.</summary>
    /// <param name="variantId">Selected phase-attractor projection variant identifier.</param>
    async Task HandleChipLabPhaseVariantChangedAsync(string variantId)
    {
        SelectedChipLabPhaseVariant = variantId;
        if (_chipLabPanel?.MathCanvas is { IsReady: true } labCanvas)
            await labCanvas.SetConfigAsync(SelectedChipLabCanvasMode, VisualizerThemeConfig, default, SelectedChipLabPhaseVariant);
        StateHasChanged();
    }

    void SelectPlayerPhaseVariant(string variantId)
    {
        PlayerPhaseVariant = variantId;
        StateHasChanged();
    }
    #endregion
}
