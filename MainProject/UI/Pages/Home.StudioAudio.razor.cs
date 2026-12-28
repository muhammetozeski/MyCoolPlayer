using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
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
        float previous = AudioEngine.PlaybackSpeed;
        AudioEngine.PlaybackSpeed = rate;
        ApplicationServices.SaveSettings();
        Log($"Playback speed changed; previous={previous:F2}; active={AudioEngine.PlaybackSpeed:F2}", isRun: IsLogEnabled);
        ShowToast(string.Format(Strings.ToastSpeedFormat, rate));
    }

    void OnSpeedWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.05f : -0.05f;
        float next = MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed + delta, 0.5f, 2.0f), 2);
        SetPlaybackSpeed(next);
    }

    void OpenSpeedContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section(Strings.PlaybackSpeedLabel)];
        foreach (float sp in new[] { 0.5f, 0.75f, 0.9f, 1.0f, 1.15f, 1.25f, 1.5f, 2.0f })
        {
            float rate = sp;
            items.Add(ContextMenuItem.Cmd(rate == 1.0f ? Strings.SpeedNormalLabel : $"{rate:0.##}x", () => SetPlaybackSpeed(rate),
                isChecked: MathF.Abs(AudioEngine.PlaybackSpeed - rate) < 0.02f));
        }
        OpenContextMenu(e, Strings.PlaybackSpeedLabel, items);
    }

    void SetSleepTimer(int? minutes)
    {
        AudioEngine.SetSleepTimerMinutes(minutes);
        Log($"Sleep timer configured; minutes={(minutes?.ToString(CultureInfo.InvariantCulture) ?? "canceled")}", isRun: IsLogEnabled);
        ShowToast(minutes is > 0 ? string.Format(Strings.ToastSleepTimerSetFormat, minutes) : Strings.ToastSleepTimerCanceled);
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
            string[] restoredEntries = saved.Select(static id => $"focusRestoredPanel={id}\n").ToArray();
            Log(restoredEntries, isRun: IsLogEnabled);
            Log($"Focus mode disabled; restoredPanelCount={saved.Count}", isRun: IsLogEnabled);
            ShowToast(string.Format(Strings.ToastFocusModeOffFormat, saved.Count));
            return;
        }

        var openSecondary = (WindowHostBridge.GetOpenWindowsInfo?.Invoke() ?? [])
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

    void ExtendSleepTimer(int addMinutes)
    {
        if (AudioEngine.SleepTimerRemaining is not { } rem) return;
        int nextMin = Math.Clamp((int)Math.Ceiling(rem.TotalMinutes) + addMinutes, 1, 240);
        AudioEngine.SetSleepTimerMinutes(nextMin);
        Log($"Sleep timer extended; addedMinutes={addMinutes}; totalMinutes={nextMin}", isRun: IsLogEnabled);
        ShowToast(string.Format(Strings.ToastSleepTimerExtendedFormat, addMinutes, nextMin));
    }

    void OnSleepTimerWheel(WheelEventArgs e)
    {
        if (AudioEngine.SleepTimerRemaining is not { } rem) return;
        int step = e.ShiftKey ? 1 : 5;
        int delta = e.DeltaY < 0 ? step : -step;
        int nextMin = Math.Clamp((int)Math.Ceiling(rem.TotalMinutes) + delta, 1, 240);
        AudioEngine.SetSleepTimerMinutes(nextMin);
        ShowToast(string.Format(Strings.ToastSleepTimerShortFormat, nextMin));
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
            ShowToast(string.Format(Strings.ToastRevealedInFolderFormat, cur.FileName));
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
        ShowToast(string.Format(Strings.ToastCopiedItemFormat, text));
    }

    string NewEqPresetName = string.Empty;

    void ApplyEqPreset(string preset)
    {
        AudioEngine.Equalizer.Bypassed = false;
        AudioEngine.Equalizer.ApplyPreset(preset);
        AudioEngine.Equalizer.Enabled = preset != "Flat";
        AudioEngine.Equalizer.SaveToSettings();
        Log($"EQ preset applied; preset='{preset}'; enabled={AudioEngine.Equalizer.Enabled}", isRun: IsLogEnabled);
        StateHasChanged();
    }

    void ToggleEqBypass()
    {
        AudioEngine.Equalizer.Bypassed = !AudioEngine.Equalizer.Bypassed;
        Log($"EQ A/B bypass toggled; bypassed={AudioEngine.Equalizer.Bypassed}; activePreset='{AudioEngine.Equalizer.ActivePreset}'", isRun: IsLogEnabled);
        ShowToast(AudioEngine.Equalizer.Bypassed ? Strings.ToastEqBypassRaw : Strings.ToastEqBypassActive);
        StateHasChanged();
    }

    void ResetEqBand(int band)
    {
        AudioEngine.Equalizer.SetGain(band, 0f);
        AudioEngine.Equalizer.SaveToSettings();
        Log($"EQ band reset to 0 dB; band={band}", isRun: IsLogEnabled);
        StateHasChanged();
    }

    void SaveCustomEqPreset()
    {
        string name = NewEqPresetName.Trim();
        if (name.Length == 0) return;
        bool saved = AudioEngine.Equalizer.SaveCustomPreset(name);
        Log($"SaveCustomEqPreset executed; name='{name}'; saved={saved}", isRun: IsLogEnabled);
        if (saved)
        {
            NewEqPresetName = string.Empty;
            ShowToast(string.Format(Strings.ToastEqPresetSavedFormat, name));
        }
        else
        {
            ShowToast(Strings.ToastEqInvalidPresetName);
        }
    }

    void DeleteCustomEqPreset(string name)
    {
        bool deleted = AudioEngine.Equalizer.DeleteCustomPreset(name);
        Log($"DeleteCustomEqPreset executed; name='{name}'; deleted={deleted}", isRun: IsLogEnabled);
        if (deleted)
            ShowToast(string.Format(Strings.ToastEqPresetDeletedFormat, name));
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
            ShowToast(string.Format(Strings.ToastAllEqBandsDeltaFormat, delta));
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

    Task ExportAllMissingReportAsync() => RunUiBoundaryAsync("ExportAllMissingReport", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync($"MyCoolPlayer_tum_eksikler_{DateTime.Now:yyyyMMdd}", ".txt");
        if (string.IsNullOrWhiteSpace(target)) return;

        Stopwatch stopwatch = Stopwatch.StartNew();
        int lists = 0;
        int total = 0;
        try
        {
            Log($"ExportAllMissingReport starting; target='{target}'; playlistCount={PlaylistService.Playlists.Count}", isRun: IsLogEnabled);
            (lists, total) = PlaylistService.ExportAllMissingReport(target);
            ShowToast(total > 0 ? string.Format(Strings.ToastAllMissingReportDoneFormat, lists, total, Path.GetFileName(target)) : Strings.ToastNoMissingInAnyPlaylist);
            if (total > 0) WindowHostBridge.OpenInExplorer?.Invoke(target);
        }
        finally
        {
            stopwatch.Stop();
            Log($"ExportAllMissingReport finished; target='{target}'; playlistsWithMissing={lists}; totalMissing={total}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    });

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

    static (float Width, string Label)[] StereoWidthPresets =>
    [
        (0.0f, "Mono"),
        (0.5f, "Amiga"),
        (1.0f, "100%"),
        (1.4f, Strings.StereoWidthWide)
    ];

    void SetStereoWidth(float width)
    {
        AudioEngine.Equalizer.StereoWidth = Math.Clamp(width, 0f, 1.5f);
        AudioEngine.Equalizer.SaveToSettings();
        string lbl = StereoWidthPresets.FirstOrDefault(p => MathF.Abs(p.Width - width) < 0.05f).Label ?? $"{(int)(width * 100)}%";
        Log($"Stereo width updated; activeWidth={AudioEngine.Equalizer.StereoWidth:F2}; label='{lbl}'", isRun: IsLogEnabled);
        ShowToast(string.Format(Strings.ToastStereoWidthFormat, lbl));
    }

    void OnOutputDeviceChanged(ChangeEventArgs e)
    {
        string id = e.Value?.ToString() ?? string.Empty;
        AudioEngine.SetOutputDevice(id);
        string name = AvailableOutputDevices.FirstOrDefault(d => d.Id == id)?.Name ?? Strings.DefaultAudioDevice;
        Log($"Audio output device selected; deviceId='{id}'; deviceName='{name}'", isRun: IsLogEnabled);
        ShowToast(string.Format(Strings.ToastOutputDeviceFormat, name));
    }

    void SetCrossfadeSeconds(float sec)
    {
        AudioEngine.CrossfadeSeconds = sec;
        Log($"Crossfade duration updated; seconds={sec:F1}", isRun: IsLogEnabled);
        ShowToast(sec > 0f ? string.Format(Strings.ToastCrossfadeSecFormat, sec) : Strings.ToastCrossfadeOff);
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
            ShowToast(AudioEngine.Volume > 1.05f ? Strings.ToastPreampBoost125 : string.Format(Strings.ToastVolumePctFormat, 100));
            return;
        }
        ResetVolumeQuick();
    }

    void ToggleDim()
    {
        bool dimmed = AudioEngine.ToggleDim();
        ApplicationServices.SaveSettings();
        int pct = (int)Math.Round(AudioEngine.Volume * 100);
        Log($"Studio DIM toggled; dimmed={dimmed}; effectiveVolumePct={pct}", isRun: IsLogEnabled);
        ShowToast(string.Format(dimmed ? Strings.ToastDimOnFormat : Strings.ToastDimOffFormat, pct));
    }

    void CycleEqPreset(int step = 1)
    {
        string preset = AudioEngine.Equalizer.CyclePreset(step);
        Log($"EQ preset cycled; step={step}; activePreset='{preset}'", isRun: IsLogEnabled);
        ShowToast(string.Format(Strings.ToastEqPresetActiveFormat, preset));
    }

    void ResetVolumeQuick()
    {
        AudioEngine.Volume = MathF.Abs(AudioEngine.Volume - 1.0f) < 0.02f ? 0.85f : 1.0f;
        ApplicationServices.SaveSettings();
        ShowToast(string.Format(Strings.ToastVolumePctFormat, (int)Math.Round(AudioEngine.Volume * 100)));
    }

    void OpenVolumeContextMenu(MouseEventArgs e)
    {
        void SetVol(float v)
        {
            AudioEngine.IsMuted = false;
            AudioEngine.Volume = v;
            ApplicationServices.SaveSettings();
            ShowToast(string.Format(Strings.ToastVolumePctFormat, (int)Math.Round(v * 100)));
        }
        int curPct = (int)Math.Round(AudioEngine.Volume * 100);
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Section(Strings.MenuQuickVolumeSection),
            ContextMenuItem.Cmd("25%", () => SetVol(0.25f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 25) <= 1),
            ContextMenuItem.Cmd("50%", () => SetVol(0.50f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 50) <= 1),
            ContextMenuItem.Cmd("75%", () => SetVol(0.75f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 75) <= 1),
            ContextMenuItem.Cmd(Strings.MenuVol85Default, () => SetVol(0.85f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 85) <= 1),
            ContextMenuItem.Cmd(Strings.MenuVol100Natural, () => SetVol(1.00f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 100) <= 1),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuVol125Boost, () => SetVol(1.25f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 125) <= 1),
            ContextMenuItem.Cmd(Strings.MenuVol150Max, () => SetVol(1.50f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 150) <= 1),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(AudioEngine.IsDimmed ? Strings.MenuDimOffRestore : Strings.MenuDimOnAttenuate, ToggleDim, "Shift+M", isChecked: AudioEngine.IsDimmed),
            ContextMenuItem.Cmd(AudioEngine.IsMuted ? Strings.MenuUnmuteAudio : Strings.MenuMuteAudio, ToggleMute, "M", isChecked: AudioEngine.IsMuted)
        ];
        OpenContextMenu(e, Strings.MenuVolumeHeader, items);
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
            ShowToast(Strings.ToastJumpedMidpoint);
        }
        else
        {
            AudioEngine.Seek(TimeSpan.Zero);
            ShowToast(Strings.ToastRewoundZero);
        }
    }

    void CopyPlaylistStatsSummary(PlaylistDocument? pl)
    {
        if (pl is null) return;
        WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistStatsSummary(pl));
        ShowToast(string.Format(Strings.ToastStatsSummaryCopiedFormat, pl.Name));
    }

    async Task CycleNextVisualizerModeAsync()
    {
        int curIdx = Array.FindIndex(VisualizerModes, m => string.Equals(m.Id, SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase));
        var next = VisualizerModes[(curIdx + 1) % VisualizerModes.Length];
        await SelectVisualizerModeAsync(next.Id);
        ShowToast(string.Format(Strings.ToastVisualizerModeFormat, next.Label()));
    }

    async Task OnVisualizerModesWheel(WheelEventArgs e)
    {
        int curIdx = Array.FindIndex(VisualizerModes, m => string.Equals(m.Id, SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase));
        if (curIdx < 0) curIdx = 0;
        int step = e.DeltaY < 0 ? -1 : 1;
        var next = VisualizerModes[(curIdx + step + VisualizerModes.Length) % VisualizerModes.Length];
        await SelectVisualizerModeAsync(next.Id);
        ShowToast(string.Format(Strings.ToastVisualizerModeFormat, next.Label()));
    }

    void CopyAllPlaylistsOverviewMarkdown()
    {
        if (PlaylistService.Playlists.Count == 0) return;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(Strings.OverviewMarkdownHeader);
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
        ShowToast(string.Format(Strings.ToastOverviewMarkdownCopiedFormat, PlaylistService.Playlists.Count));
    }

    void OnVisualizerWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.15f : -0.15f;
        VisualizerSensitivity = MathF.Round(Math.Clamp(VisualizerSensitivity + delta, 0.60f, 3.00f), 2);
        AppSettings.VisualizerSensitivity.Value = VisualizerSensitivity;
        ApplicationServices.SaveSettings();
        ShowToast(string.Format(Strings.ToastSensitivityFormat, VisualizerSensitivity));
    }

    void CreatePlaylistFromFilteredTracks()
    {
        if (FilteredTracks.Count == 0) return;
        string suffix = !string.IsNullOrWhiteSpace(SearchQuery)
            ? SearchQuery.Trim()
            : (HasActiveTrackFilter ? ActiveTrackFilterLabel : Strings.FilteredPlaylistDefaultSuffix);
        string name = $"{ActivePlaylist?.Name ?? Strings.FilteredPlaylistDefaultBase} ({suffix})";
        var created = PlaylistService.CreatePlaylistFromTracks(name, FilteredTracks.ToList());
        PlaylistService.SetActivePlaylist(created);
        Log($"Created playlist from filtered tracks; name='{created.Name}'; trackCount={created.TrackCount}; query='{SearchQuery}'", isRun: IsLogEnabled);
        ClearTrackFilters();
        SearchQuery = string.Empty;
        ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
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
        Log($"Track metadata updated; file='{tr.FileName}'; title='{tr.DisplayTitle}'; artist='{tr.Artist}'", isRun: IsLogEnabled);
        ShowToast(string.Format(Strings.ToastTrackMetadataUpdatedFormat, $"{tr.DisplayTitle}{(string.IsNullOrWhiteSpace(tr.Artist) ? "" : $" · {tr.Artist}")}"));
        DialogWindowState.CloseCompactDialog();
    }

    void OnSubsongAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.SubsongCount > 1 && AudioEngine.SelectSubsong(0))
            ShowToast(string.Format(Strings.ToastSubsongRatioFormat, 1, AudioEngine.SubsongCount));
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
                Log($"Batch track note update completed; selectedCount={batch.Count}; updatedCount={updated}; tag='{addition}'", isRun: IsLogEnabled);
                ShowToast(updated > 0 ? string.Format(Strings.ToastBatchNoteAddedFormat, updated, addition) : Strings.ToastBatchNoteAlreadyPresent);
            }
            DialogWindowState.CloseCompactDialog();
            return;
        }
        if (DialogWindowState.TargetTrack is { } tr)
        {
            PlaylistService.SetTrackNote(tr, NoteEditValue);
            Log($"Track note updated; file='{tr.FileName}'; cleared={string.IsNullOrWhiteSpace(NoteEditValue)}", isRun: IsLogEnabled);
            ShowToast(string.IsNullOrWhiteSpace(NoteEditValue) ? Strings.ToastNoteCleared : Strings.ToastNoteSaved);
        }
        DialogWindowState.CloseCompactDialog();
    }

    Task ExportPlaylistBundleAsync(PlaylistDocument pl) => RunUiBoundaryAsync("ExportPortableBundle", async () =>
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;

        Stopwatch stopwatch = Stopwatch.StartNew();
        int copied = 0;
        string bundleDir = string.Empty;
        try
        {
            Log($"ExportPortableBundle starting; playlist='{pl.Name}'; trackCount={pl.TrackCount}; targetFolder='{folder}'", isRun: IsLogEnabled);
            ShowToast(string.Format(Strings.ToastPackingBundleFormat, pl.Name));
            (copied, bundleDir) = await PlaylistService.ExportPortableBundleAsync(pl, folder);
            ShowToast(string.Format(Strings.ToastBundleExportedFormat, copied, Path.GetFileName(bundleDir)));
            WindowHostBridge.OpenInExplorer?.Invoke(bundleDir);
        }
        finally
        {
            stopwatch.Stop();
            Log($"ExportPortableBundle finished; playlist='{pl.Name}'; copiedFiles={copied}; bundleDir='{bundleDir}'; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    });

    Task ExportTrackToWavAsync(TrackItem? track, TimeSpan? start, TimeSpan? end) => RunUiBoundaryAsync("ExportTrackWav", async () =>
    {
        if (track is null || !File.Exists(track.FilePath) || WindowHostBridge.PickSaveFileAsync is null) return;
        string suffix = start is not null && end is not null ? "_clip" : string.Empty;
        string suggested = Path.GetFileNameWithoutExtension(track.FilePath) + suffix;
        string? target = await WindowHostBridge.PickSaveFileAsync(suggested, ".wav");
        if (string.IsNullOrWhiteSpace(target)) return;

        Stopwatch stopwatch = Stopwatch.StartNew();
        long bytesWritten = 0;
        string decoderUsed = string.Empty;
        try
        {
            Log($"ExportTrackWav starting; source='{track.FilePath}'; target='{target}'; clipStartSec={start?.TotalSeconds}; clipEndSec={end?.TotalSeconds}", isRun: IsLogEnabled);
            ShowToast(Strings.ToastConvertingWav);
            var res = await AudioExporterService.ExportToWavAsync(track.FilePath, target, start, end);
            bytesWritten = res.BytesWritten;
            decoderUsed = res.DecoderUsed;
            ShowToast(string.Format(Strings.ToastWavSavedFormat, res.DurationSeconds, FormatFileSize(res.BytesWritten)));
            WindowHostBridge.OpenInExplorer?.Invoke(res.OutputPath);
        }
        finally
        {
            stopwatch.Stop();
            Log($"ExportTrackWav finished; source='{track.FileName}'; target='{target}'; decoder='{decoderUsed}'; bytesWritten={bytesWritten}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    });

    Task ExportTracksToWavFolderAsync(List<TrackItem> tracks) => RunUiBoundaryAsync("ExportTracksBatchWav", async () =>
    {
        if (tracks.Count == 0 || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;

        var existing = await Task.Run(() => tracks.Where(static t => File.Exists(t.FilePath)).ToList());
        if (existing.Count == 0) return;

        var scope = PlaylistService.BeginBulkOperationScope("wav-export", "WAV", existing.Count);
        CancellationToken linkedCt = scope.Token;
        Stopwatch batchStopwatch = Stopwatch.StartNew();
        int processed = 0;
        int ok = 0;
        int failed = 0;
        long totalBytes = 0;
        string? lastOut = null;
        try
        {
            Log($"ExportTracksBatchWav starting; requestedCount={tracks.Count}; existingCount={existing.Count}; targetFolder='{folder}'", isRun: IsLogEnabled);
            ShowToast(string.Format(Strings.ToastBatchConvertingWavFormat, existing.Count));
            for (int i = 0; i < existing.Count; i++)
            {
                if (linkedCt.IsCancellationRequested)
                    break;
                processed = i + 1;
                var tr = existing[i];
                Stopwatch itemStopwatch = Stopwatch.StartNew();
                string dst = string.Empty;
                try
                {
                    string baseName = Path.GetFileNameWithoutExtension(tr.FilePath);
                    if (string.IsNullOrWhiteSpace(baseName)) baseName = "Track";
                    dst = Path.Combine(folder, baseName + ".wav");
                    int n = 2;
                    while (File.Exists(dst))
                        dst = Path.Combine(folder, $"{baseName} ({n++}).wav");

                    var res = await AudioExporterService.ExportToWavAsync(tr.FilePath, dst, null, null, linkedCt);
                    ok++;
                    totalBytes += res.BytesWritten;
                    lastOut = res.OutputPath;
                    PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "wav-export", "WAV", processed, existing.Count, ok));
                }
                catch (OperationCanceledException) when (linkedCt.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    failed++;
                    PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "wav-export", "WAV", processed, existing.Count, ok));
                    Log($"Batch WAV export failed for track; file='{tr.FileName}'; source='{tr.FilePath}'; target='{dst}'; error={ex}", LogLevel.Error, isRun: IsLogEnabled);
                }
                finally
                {
                    itemStopwatch.Stop();
                    Log($"Batch WAV item finished; file='{tr.FileName}'; target='{dst}'; elapsedMs={itemStopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
                }
            }

            ShowToast(ok > 0
                ? string.Format(Strings.ToastBatchWavDoneFormat, ok, existing.Count, FormatFileSize(totalBytes))
                : Strings.ToastBatchWavNone);
            if (lastOut is not null)
                WindowHostBridge.OpenInExplorer?.Invoke(lastOut);
        }
        finally
        {
            PlaylistService.EndBulkOperationScope(scope, "wav-export", "WAV", processed, existing.Count, ok);
            batchStopwatch.Stop();
            Log($"ExportTracksBatchWav finished; targetFolder='{folder}'; exported={ok}; failed={failed}; totalExisting={existing.Count}; totalBytes={totalBytes}; elapsedMs={batchStopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    });

    void ToggleSpecificTrackInPlaylist(TrackItem track, PlaylistDocument target)
    {
        bool added = PlaylistService.ToggleTrackInPlaylist(target, track);
        Log($"Track playlist membership toggled; file='{track.FileName}'; playlist='{target.Name}'; added={added}", isRun: IsLogEnabled);
        ShowToast(added ? $"'{track.DisplayTitle}' → {target.Name}" : string.Format(Strings.ToastTrackRemovedFromTargetFormat, track.DisplayTitle, target.Name));
    }

    void OpenRightTimeContextMenu(MouseEventArgs e)
    {
        var cur = AudioEngine.CurrentTrack;
        var dur = AudioEngine.Duration;
        var rem = dur > DisplayPosition ? dur - DisplayPosition : TimeSpan.Zero;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd(Strings.MenuShowTotalDuration, () =>
            {
                if (AppSettings.ShowRemainingTime.Value) ToggleRemainingTimeDisplay();
            }, isChecked: !AppSettings.ShowRemainingTime.Value),
            ContextMenuItem.Cmd(Strings.MenuShowRemainingDuration, () =>
            {
                if (!AppSettings.ShowRemainingTime.Value) ToggleRemainingTimeDisplay();
            }, isChecked: AppSettings.ShowRemainingTime.Value),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuCopyPositionDuration, () =>
            {
                if (cur is null) return;
                string txt = $"{cur.DisplayTitle} · {TrackItem.FormatTime(DisplayPosition)} / {TrackItem.FormatTime(dur)}";
                WindowHostBridge.CopyTextToClipboard?.Invoke(txt);
                ShowToast(Strings.ToastPositionDurationCopied);
            }, disabled: cur is null),
            ContextMenuItem.Cmd(Strings.MenuCopyRemainingTime, () =>
            {
                if (cur is null) return;
                string txt = string.Format(Strings.RemainingClipTextFormat, cur.DisplayTitle, TrackItem.FormatTime(rem));
                WindowHostBridge.CopyTextToClipboard?.Invoke(txt);
                ShowToast(Strings.ToastRemainingTimeCopied);
            }, disabled: cur is null || dur <= TimeSpan.Zero),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(Strings.MenuJumpOutro10, () => SeekToOutro(10), disabled: !AudioEngine.CanSeek || dur.TotalSeconds <= 11),
            ContextMenuItem.Cmd(Strings.MenuStopAfterCurrent, ToggleStopAfterCurrentTrack, "Alt+S", isChecked: AudioEngine.StopAfterCurrentTrack)
        ];
        OpenContextMenu(e, Strings.MenuTimeDisplayHeader, items);
    }

    void SeekToOutro(double secondsFromEnd = 10)
    {
        if (!AudioEngine.CanSeek || AudioEngine.Duration.TotalSeconds <= 2) return;
        double target = Math.Max(0, AudioEngine.Duration.TotalSeconds - secondsFromEnd);
        AudioEngine.Seek(TimeSpan.FromSeconds(target));
        Log($"SeekToOutro executed; secondsFromEnd={secondsFromEnd:F1}; targetSec={target:F2}", isRun: IsLogEnabled);
        ShowToast(string.Format(Strings.ToastJumpedOutroFormat, secondsFromEnd, TrackItem.FormatTime(TimeSpan.FromSeconds(target))));
    }

    void ToggleAlwaysOnTop()
    {
        bool next = !IsAlwaysOnTop;
        IsAlwaysOnTop = next;
        ApplicationServices.SaveSettings();
        WindowHostBridge.SetAlwaysOnTopAll?.Invoke(next);
        MainEvents.Trigger("OnAppStateSynced");
        Log($"AlwaysOnTop toggled; enabled={next}", isRun: IsLogEnabled);
        ShowToast(next ? Strings.ToastAlwaysOnTopOn : Strings.ToastAlwaysOnTopOff);
    }

    Task PlayTrackFromActivePlaylistAsync(TrackItem track)
    {
        PlaylistService.SetSelectedTrack(track);
        if (ActivePlaylist is { } ap)
            PlaylistService.RecordPlaylistUsage(ap.Id);
        IReadOnlyList<TrackItem> list = FilteredTracks.Count > 0 ? FilteredTracks : (ActivePlaylist?.GetTracksSnapshot() ?? [track]);
        Log($"PlayTrackFromActivePlaylist requested; file='{track.FileName}'; contextCount={list.Count}; playlist='{ActivePlaylist?.Name}'", isRun: IsLogEnabled);
        return AudioEngine.PlayFromListAsync(list, track, ActivePlaylist?.Id);
    }

    async Task PlayTrackAtFirstBookmarkAsync(TrackItem track)
    {
        await PlayTrackFromActivePlaylistAsync(track);
        if (track.Bookmarks.Count > 0)
        {
            var sec = TimeSpan.FromSeconds(track.Bookmarks[0].Seconds);
            AudioEngine.Seek(sec);
            Log($"Jumped to first bookmark after track start; file='{track.FileName}'; label='{track.Bookmarks[0].Label}'; seconds={sec.TotalSeconds:F2}", isRun: IsLogEnabled);
            ShowToast(string.Format(Strings.ToastBookmarkFormat, track.Bookmarks[0].Label));
        }
    }

    Task PlayPlaylistFromStartAsync(PlaylistDocument pl)
    {
        PlaylistService.SetActivePlaylist(pl);
        PlaylistService.RecordPlaylistUsage(pl.Id);
        var snapshot = pl.GetTracksSnapshot();
        if (snapshot.Length == 0) return Task.CompletedTask;
        TrackItem firstPick = snapshot[0];
        if (AudioEngine.Shuffle && snapshot.Length > 1)
        {
            var candidates = snapshot.Where(static t => !t.IsMissing).ToArray();
            if (candidates.Length == 0) candidates = snapshot;
            firstPick = candidates[RandomNumberGenerator.GetInt32(candidates.Length)];
        }
        Log($"PlayPlaylistFromStart requested; playlist='{pl.Name}'; shuffle={AudioEngine.Shuffle}; trackCount={snapshot.Length}; pick='{firstPick.FileName}'", isRun: IsLogEnabled);
        return AudioEngine.PlayFromListAsync(snapshot, firstPick, pl.Id);
    }

    void TogglePlayPause()
    {
        if (AudioEngine.CurrentTrack is null)
        {
            if (SelectedTrack is not null) { _ = PlayTrackFromActivePlaylistAsync(SelectedTrack); return; }
            if (FilteredTracks.Count > 0) { _ = PlayTrackFromActivePlaylistAsync(FilteredTracks[0]); return; }
        }
        AudioEngine.TogglePlayPause();
        Log($"TogglePlayPause executed; isPlaying={AudioEngine.IsPlaying}; track='{AudioEngine.CurrentTrack?.FileName}'", isRun: IsLogEnabled);
    }

    void StopPlayback()
    {
        string? stoppedFile = AudioEngine.CurrentTrack?.FileName;
        AudioEngine.Stop();
        DisplayPosition = TimeSpan.Zero;
        Log($"StopPlayback executed; previousTrack='{stoppedFile}'", isRun: IsLogEnabled);
    }

    Task PreviousTrackAsync() => AudioEngine.PreviousAsync();
    Task NextTrackAsync() => AudioEngine.NextAsync();

    void ToggleShuffle()
    {
        AudioEngine.ToggleShuffle();
        Log($"Shuffle toggled; shuffle={AudioEngine.Shuffle}", isRun: IsLogEnabled);
    }

    void CycleRepeat()
    {
        AudioEngine.CycleRepeat();
        Log($"Repeat mode cycled; repeatMode={AppSettings.RepeatMode.Value}", isRun: IsLogEnabled);
    }

    void ToggleMute()
    {
        AudioEngine.ToggleMute();
        Log($"Mute toggled; isMuted={AudioEngine.IsMuted}", isRun: IsLogEnabled);
    }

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
        catch (Exception ex)
        {
            Log($"StepSelectedTrackAsync scroll failed; targetIndex={nextIdx}; error={ex}", LogLevel.Warning, isRun: IsLogEnabled);
        }
    }

    async Task ScanNewFilesInPlaylistFoldersAsync(PlaylistDocument pl)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        int folders = 0;
        int added = 0;
        try
        {
            Log($"ScanNewFilesInPlaylistFolders starting; playlist='{pl.Name}'; existingCount={pl.TrackCount}", isRun: IsLogEnabled);
            ShowToast(string.Format(Strings.ToastScanningPlaylistFoldersFormat, pl.Name));
            (folders, added) = await PlaylistService.ScanNewFilesInPlaylistFoldersAsync(pl);
            if (added > 0) _ = PlaylistService.EnrichPlaylistMetadataAsync(pl);
            ShowToast(added > 0
                ? string.Format(Strings.ToastFoldersScannedAddedFormat, folders, added)
                : string.Format(Strings.ToastFoldersScannedNoneFormat, folders));
            StateHasChanged();
        }
        finally
        {
            stopwatch.Stop();
            Log($"ScanNewFilesInPlaylistFolders finished; playlist='{pl.Name}'; scannedFolders={folders}; addedTracks={added}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    async Task RemoveCurrentTrackAndPlayNextAsync()
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null || ActivePlaylist is null) return;
        var beforeSnap = ActivePlaylist.GetTracksSnapshot();
        int idx = Array.FindIndex(beforeSnap, t =>
            string.Equals(t.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(cur.TrackGuid) && string.Equals(t.TrackGuid, cur.TrackGuid, StringComparison.OrdinalIgnoreCase)));
        if (idx < 0)
        {
            Log($"RemoveCurrentTrackAndPlayNext skipped; track '{cur.FileName}' is not in active playlist '{ActivePlaylist.Name}'.", isRun: IsLogEnabled);
            ShowToast(Strings.ToastPlayingTrackNotInActive);
            return;
        }
        string title = cur.DisplayTitle;
        PlaylistService.RemoveTrackAt(ActivePlaylist, idx);
        var afterSnap = ActivePlaylist.GetTracksSnapshot();
        Log($"Removed playing track from active playlist; track='{title}'; playlist='{ActivePlaylist.Name}'; index={idx}; remainingCount={afterSnap.Length}", isRun: IsLogEnabled);
        ShowToast(string.Format(Strings.ToastTrackRemovedUndoFormat, title));
        if (afterSnap.Length > 0)
        {
            int nextIdx = Math.Clamp(idx, 0, afterSnap.Length - 1);
            await AudioEngine.PlayFromListAsync(afterSnap, afterSnap[nextIdx]);
        }
        else
        {
            AudioEngine.Stop();
        }
    }

    void CreatePlaylistFromUpNextQueue()
    {
        if (AudioEngine.UpNextQueue.Count == 0) return;
        var created = PlaylistService.CreatePlaylistFromTracks(Strings.UpNextPlaylistDefaultName, AudioEngine.UpNextQueue.ToList());
        PlaylistService.SetActivePlaylist(created);
        Log($"Created playlist from UpNext queue; name='{created.Name}'; trackCount={created.TrackCount}", isRun: IsLogEnabled);
        ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
    }

    void EnqueueSelectedToUpNext()
    {
        if (PlaylistService.SelectedTracks.Count > 1)
        {
            var list = PlaylistService.SelectedTracks.ToList();
            AudioEngine.EnqueueUpNextRange(list);
            Log($"Enqueued selected range to UpNext; count={list.Count}", isRun: IsLogEnabled);
            ShowToast(string.Format(Strings.ToastEnqueuedCountUpNextFormat, list.Count));
            return;
        }
        var target = SelectedTrack ?? AudioEngine.CurrentTrack;
        if (target is null) { ShowToast(Strings.ToastPickTrackFirst); return; }
        AudioEngine.EnqueueUpNext(target);
        Log($"Enqueued single track to UpNext; file='{target.FileName}'", isRun: IsLogEnabled);
        ShowToast(string.Format(Strings.ToastEnqueuedFormat, target.DisplayTitle));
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
                ShowToast(string.Format(Strings.ToastBookmarkAddedSimpleFormat, bm.Label));
                return;
            }
            if (isShift)
            {
                string st = AudioEngine.SetAbPointAt(target);
                if (st == "A" && AudioEngine.LoopA is { } la)
                    ShowToast(string.Format(Strings.ToastAbPointAFormat, TrackItem.FormatTime(la)));
                else if (st == "AB" && AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b)
                    ShowToast(string.Format(Strings.ToastAbLoopRangeFormat, TrackItem.FormatTime(a), TrackItem.FormatTime(b)));
                return;
            }
        }

        AudioEngine.SeekNormalized(ratio);
        DisplayPosition = AudioEngine.Position;
    }

    async Task ShuffleAndPlayPlaylistAsync(PlaylistDocument pl)
    {
        var snapshot = pl.GetTracksSnapshot();
        if (snapshot.Length == 0) return;
        Stopwatch stopwatch = Stopwatch.StartNew();
        TrackItem? pick = null;
        try
        {
            PlaylistService.SetActivePlaylist(pl);
            AudioEngine.Shuffle = true;
            var candidates = snapshot.Where(static t => !t.IsMissing).ToArray();
            if (candidates.Length == 0) candidates = snapshot;
            pick = candidates[RandomNumberGenerator.GetInt32(candidates.Length)];
            Log($"ShuffleAndPlayPlaylist starting; playlist='{pl.Name}'; candidateCount={candidates.Length}; picked='{pick.FileName}'", isRun: IsLogEnabled);
            await AudioEngine.PlayFromListAsync(snapshot, pick, pl.Id);
            ShowToast(string.Format(Strings.ToastShufflePlayingPlaylistFormat, pl.Name));
        }
        finally
        {
            stopwatch.Stop();
            Log($"ShuffleAndPlayPlaylist finished; playlist='{pl.Name}'; picked='{pick?.FileName}'; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    void EnqueueRandomFromPlaylist(PlaylistDocument pl, int maxCount)
    {
        var snapshot = pl.GetTracksSnapshot();
        var pool = snapshot.Where(static t => !t.IsMissing).ToList();
        if (pool.Count == 0) pool = snapshot.ToList();
        if (pool.Count == 0) return;
        RandomNumberGenerator.Shuffle(CollectionsMarshal.AsSpan(pool));
        var chosen = pool.Take(Math.Min(maxCount, pool.Count)).ToList();
        AudioEngine.EnqueueUpNextRange(chosen);
        Log($"Enqueued random tracks from playlist; playlist='{pl.Name}'; requestedMax={maxCount}; enqueuedCount={chosen.Count}", isRun: IsLogEnabled);
        ShowToast(string.Format(Strings.ToastEnqueuedRandomFromPlFormat, pl.Name, chosen.Count));
    }

    async Task RefreshPlaylistMetadataAsync(PlaylistDocument pl)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            Log($"RefreshPlaylistMetadata starting; playlist='{pl.Name}'; trackCount={pl.TrackCount}", isRun: IsLogEnabled);
            ShowToast(string.Format(Strings.ToastMetadataScanStartedFormat, pl.Name));
            await PlaylistService.EnrichPlaylistMetadataAsync(pl);
            ShowToast(string.Format(Strings.ToastMetadataRefreshedFormat, pl.Name));
        }
        finally
        {
            stopwatch.Stop();
            Log($"RefreshPlaylistMetadata finished; playlist='{pl.Name}'; trackCount={pl.TrackCount}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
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
        string previous = SelectedVisualizerMode;
        SelectedVisualizerMode = modeId;
        ApplicationServices.SaveSettings();
        MainEvents.Trigger("OnVisualizerConfigChanged");
        if (!string.Equals(previous, modeId, StringComparison.OrdinalIgnoreCase))
            Log($"Player visualizer mode changed; previous={previous}; active={modeId}", isRun: IsLogEnabled);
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
        Log("Visualizer sensitivity reset to 1.65x", isRun: IsLogEnabled);
        ShowToast(Strings.ToastVisualizerSensReset);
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
        Log($"UI font family selected; family='{AppSettings.UiFontFamily.Value}'; isVariable={info.IsVariable}; weightOffset={AppSettings.UiFontWeightOffset.Value}; weightBadge='{info.WeightBadge}'", isRun: IsLogEnabled);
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
        Log($"UI font size reset to default; sizePx={AppStyles.DefaultFontSizePx:F1}", isRun: IsLogEnabled);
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
        int clamped = Math.Clamp(offset, AppStyles.MinFontWeightOffset, AppStyles.MaxFontWeightOffset);
        if (AppSettings.UiFontWeightOffset.Value == clamped) return;
        AppSettings.UiFontWeightOffset.Value = clamped;
        ApplicationServices.SaveSettings();
        Events.MainEvents.Trigger("OnThemeChanged");
        Log($"UI font weight offset updated; offset={clamped}", isRun: IsLogEnabled);
    }

    void ResetUiFontWeight()
    {
        AppSettings.UiFontWeightOffset.Value = 0;
        ApplicationServices.SaveSettings();
        Events.MainEvents.Trigger("OnThemeChanged");
        Log("UI font weight offset reset to 0", isRun: IsLogEnabled);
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
        Log("All UI typography settings reset to defaults (Segoe UI, 12px, offset=0)", isRun: IsLogEnabled);
        ShowToast($"{Strings.FontFamilyLabel}: Segoe UI (12 px)");
    }
    #endregion

    #region Culture, Loop Policy & Chip/Math Wave Lab
    const double PassportCompressionRatioThreshold = 1.05;
    const double SlowCultureRefreshWarningMs = 40.0;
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
        Log($"Player passport refreshed; file='{cur.FileName}'; force={forceRebuild}; passport='{passportLabel}'; chipBadge='{chipBadgeLabel}'", isRun: IsLogEnabled);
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
        finally
        {
            stopwatch.Stop();
            double elapsedMs = stopwatch.Elapsed.TotalMilliseconds;
            if (elapsedMs >= SlowCultureRefreshWarningMs)
            {
                Log($"RefreshCultureState rebuild exceeded threshold; file='{target?.FileName}'; force={forceRebuild}; elapsedMs={elapsedMs:F3}; thresholdMs={SlowCultureRefreshWarningMs:F0}", LogLevel.Warning, isRun: IsLogEnabled);
            }

            Log($"RefreshCultureState rebuilt model; file='{target?.FileName}'; isPlayingTarget={isPlayingTarget}; force={forceRebuild}; sidecarDocs={sidecars.AllDocuments.Count}; hasArt={art is not null}; elapsedMs={elapsedMs:F3}", isRun: IsLogEnabled);
        }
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
            Log($"RefreshChipLabState hardware options refreshed; file='{cur?.FileName}'; decoder={AudioEngine.ActiveDecoderName}; force={forceOptions}; optionCount={LiveHardwareOptions.Count}; presetCount={_chipLabPresets.Count}", isRun: IsLogEnabled);
            if (LiveHardwareOptions.Count > 0)
            {
                string[] optionEntries = LiveHardwareOptions
                    .Select(static opt => $"hardwareOption={opt.Id}; currentValue={opt.CurrentValue}; group={opt.Group}\n")
                    .ToArray();
                Log(optionEntries, isRun: IsLogEnabled);
            }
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

    sealed class CorrscopeChannelPayload
    {
        public int index { get; set; }
        public string name { get; set; } = string.Empty;
        public string badge { get; set; } = string.Empty;
        public bool muted { get; set; }
        public bool soloed { get; set; }
        public float vu { get; set; }
        public float[] samples { get; set; } = [];
    }

    sealed class CorrscopeFramePayload
    {
        public string triggerMode { get; init; } = "rising-zero";
        public CorrscopeChannelPayload[] channels { get; set; } = [];
    }

    static readonly CorrscopeFramePayload EmptyCorrscopePayload = new() { channels = [] };
    readonly List<CorrscopeChannelPayload> _corrscopeDtoPool = [];
    CorrscopeChannelPayload[] _corrscopeActiveArray = [];
    readonly CorrscopeFramePayload _reusableCorrscopePayload = new();

    /// <summary>Pushes isolated per-channel Corrscope waveforms with zero steady-state heap allocations, or falls back to the master spectrum frame.</summary>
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
                while (_corrscopeDtoPool.Count < channels.Count)
                    _corrscopeDtoPool.Add(new CorrscopeChannelPayload());
                if (_corrscopeActiveArray.Length != channels.Count)
                    _corrscopeActiveArray = new CorrscopeChannelPayload[channels.Count];

                for (int i = 0; i < channels.Count; i++)
                {
                    ChipChannelInfo ch = channels[i];
                    float[] buf = _scopeChannelBuffers[i];
                    int copied = AudioEngine.CopyChannelScope(ch.Index, buf);
                    if (copied < buf.Length)
                        Array.Clear(buf, Math.Max(0, copied), buf.Length - Math.Max(0, copied));

                    var dto = _corrscopeDtoPool[i];
                    dto.index = ch.Index;
                    dto.name = ch.Name;
                    dto.badge = ch.HardwareBadge;
                    dto.muted = ch.Muted;
                    dto.soloed = ch.Soloed;
                    dto.vu = MathF.Max(ch.VuLeft, ch.VuRight);
                    dto.samples = copied > 0 ? buf : [];
                    _corrscopeActiveArray[i] = dto;
                }

                if (isChipLab) _chipLabHadPerChannelScope = true;
                else _playerHadPerChannelScope = true;

                if (!hadPerChannel)
                {
                    Log($"Corrscope per-channel scope engaged; surface={(isChipLab ? "ChipLab" : "Player")}; channelCount={channels.Count}; decoder={AudioEngine.ActiveDecoderName}", isRun: IsLogEnabled);
                }

                _reusableCorrscopePayload.channels = _corrscopeActiveArray;
                await renderChannelScopeAsync(_reusableCorrscopePayload, ct);
                return;
            }
        }

        if (hadPerChannel)
        {
            if (isChipLab) _chipLabHadPerChannelScope = false;
            else _playerHadPerChannelScope = false;

            Log($"Corrscope per-channel scope disengaged; falling back to master spectrum; surface={(isChipLab ? "ChipLab" : "Player")}", isRun: IsLogEnabled);

            await renderChannelScopeAsync(EmptyCorrscopePayload, ct);
        }

        var fallbackFrame = AudioEngine.Spectrum.CaptureFrame(
            VisualizerSensitivity,
            AudioEngine.IsPlaying,
            includeStereoPhase: false,
            includeStereoWave: false,
            includePhaseSamples: true);
        await renderFrameAsync(fallbackFrame, ct);
    }

    void HandleLoopPolicyChanged(LoopPolicyConfig next)
    {
        LoopPolicyMode? previousMode = CurrentLoopPolicy?.Mode;
        AppSettings.LoopPolicyMode.Value = (int)next.Mode;
        AppSettings.LoopTargetCount.Value = Math.Clamp(next.TargetLoops, 1, 16);
        AppSettings.LoopMaxMinutes.Value = Math.Clamp((int)Math.Round(next.MaxDurationSeconds / 60.0), 1, 30);
        AppSettings.LoopFadeSeconds.Value = Math.Clamp(next.FadeOutSeconds, 1, 15);
        AppSettings.LoopPreferEmbeddedFade.Value = next.PreferEmbeddedFade;
        ApplicationServices.SaveSettings();
        AudioEngine.UpdateLoopPolicyFromSettings();
        CurrentLoopPolicy = AudioEngine.BuildLoopPolicyFromSettings();
        CurrentLoopState = AudioEngine.GetLoopPolicyState();
        Log($"Loop policy updated; previousMode={previousMode}; activeMode={next.Mode}; targetLoops={AppSettings.LoopTargetCount.Value}; maxMinutes={AppSettings.LoopMaxMinutes.Value}; fadeSeconds={AppSettings.LoopFadeSeconds.Value}; preferEmbeddedFade={next.PreferEmbeddedFade}; badge='{CurrentLoopState?.LoopStatusBadge}'", isRun: IsLogEnabled);
        MainEvents.Trigger("OnAppStateSynced");
        StateHasChanged();
    }

    void HandleCultureSubsongSelected(int index)
    {
        bool applied = AudioEngine.SelectSubsong(index);
        Log($"Culture subsong selection requested; index={index}; totalSubsongs={AudioEngine.SubsongCount}; applied={applied}", isRun: IsLogEnabled);
        if (applied)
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
        Log($"Culture marker seek executed; targetSec={target.TotalSeconds:F2}", isRun: IsLogEnabled);
        StateHasChanged();
    }

    void HandleHardwareOptionChanged((string OptionId, string Value) change)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        bool applied = false;
        try
        {
            applied = AudioEngine.ApplyHardwareOption(change.OptionId, change.Value);
            if (applied)
            {
                RefreshChipLabState(forceOptions: true);
                StateHasChanged();
            }
        }
        finally
        {
            stopwatch.Stop();
            Log($"Hardware option change finished; optionId={change.OptionId}; value='{change.Value}'; decoder={AudioEngine.ActiveDecoderName}; applied={applied}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Applies a one-click era or acoustic hardware preset and refreshes options, presets, and telemetry.</summary>
    /// <param name="presetId">Stable preset identifier from <see cref="HardwarePresetSpec.Id"/>.</param>
    /// <returns>Completed task once Chip Lab state is synchronized.</returns>
    Task HandleHardwarePresetAppliedAsync(string presetId)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        bool applied = false;
        try
        {
            applied = AudioEngine.ApplyHardwarePreset(presetId);
            if (applied)
            {
                RefreshChipLabState(forceOptions: true);
                StateHasChanged();
            }
            return Task.CompletedTask;
        }
        finally
        {
            stopwatch.Stop();
            Log($"Hardware preset application finished; presetId={presetId}; decoder={AudioEngine.ActiveDecoderName}; applied={applied}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    void HandleChipChannelMuteChanged((int ChannelIndex, bool Muted) change)
    {
        AudioEngine.SetChipChannelMute(change.ChannelIndex, change.Muted);
        LiveChipChannels = AudioEngine.GetChipChannels();
        Log($"Chip channel mute changed; channelIndex={change.ChannelIndex}; muted={change.Muted}; decoder={AudioEngine.ActiveDecoderName}", isRun: IsLogEnabled);
        StateHasChanged();
    }

    void HandleChipChannelSoloToggled(int channelIndex)
    {
        AudioEngine.ToggleChipChannelSolo(channelIndex);
        LiveChipChannels = AudioEngine.GetChipChannels();
        Log($"Chip channel solo toggled; channelIndex={channelIndex}; decoder={AudioEngine.ActiveDecoderName}", isRun: IsLogEnabled);
        StateHasChanged();
    }

    void HandleChipInvertMutes()
    {
        AudioEngine.InvertChipChannelMute();
        LiveChipChannels = AudioEngine.GetChipChannels();
        Log($"Chip channel mutes inverted; channelCount={LiveChipChannels.Count}; decoder={AudioEngine.ActiveDecoderName}", isRun: IsLogEnabled);
        StateHasChanged();
    }

    void HandleChipResetMutes()
    {
        AudioEngine.ResetChipChannelMutes();
        LiveChipChannels = AudioEngine.GetChipChannels();
        Log($"Chip channel mutes reset; channelCount={LiveChipChannels.Count}; decoder={AudioEngine.ActiveDecoderName}", isRun: IsLogEnabled);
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

        if (IsWindowOpen(LayoutService.PanelChipLab))
            LiveChipChannels = AudioEngine.GetChipChannels();

        StateHasChanged();
        return Task.CompletedTask;
    }

    /// <summary>Updates the active Chip Lab mathematical visualizer mode and pushes the config to <see cref="ChipLabPanel.MathCanvas"/>.</summary>
    /// <param name="modeId">Selected visualizer mode identifier.</param>
    async Task HandleChipLabCanvasModeChangedAsync(string modeId)
    {
        string previous = SelectedChipLabCanvasMode;
        SelectedChipLabCanvasMode = modeId;
        bool canvasReady = _chipLabPanel?.MathCanvas is { IsReady: true };
        if (_chipLabPanel?.MathCanvas is { IsReady: true } labCanvas)
            await labCanvas.SetConfigAsync(SelectedChipLabCanvasMode, VisualizerThemeConfig, default, SelectedChipLabPhaseVariant);
        Log($"Chip Lab visualizer mode changed; previous={previous}; active={modeId}; phaseVariant={SelectedChipLabPhaseVariant}; canvasReady={canvasReady}", isRun: IsLogEnabled);
        StateHasChanged();
    }

    /// <summary>Updates the active Chip Lab phase projection variant and pushes the config to <see cref="ChipLabPanel.MathCanvas"/>.</summary>
    /// <param name="variantId">Selected phase-attractor projection variant identifier.</param>
    async Task HandleChipLabPhaseVariantChangedAsync(string variantId)
    {
        string previous = SelectedChipLabPhaseVariant;
        SelectedChipLabPhaseVariant = variantId;
        bool canvasReady = _chipLabPanel?.MathCanvas is { IsReady: true };
        if (_chipLabPanel?.MathCanvas is { IsReady: true } labCanvas)
            await labCanvas.SetConfigAsync(SelectedChipLabCanvasMode, VisualizerThemeConfig, default, SelectedChipLabPhaseVariant);
        Log($"Chip Lab phase projection variant changed; previous={previous}; active={variantId}; canvasMode={SelectedChipLabCanvasMode}; canvasReady={canvasReady}", isRun: IsLogEnabled);
        StateHasChanged();
    }

    void SelectPlayerPhaseVariant(string variantId)
    {
        string previous = PlayerPhaseVariant;
        PlayerPhaseVariant = variantId;
        Log($"Player phase projection variant changed; previous={previous}; active={variantId}; visualizerMode={SelectedVisualizerMode}", isRun: IsLogEnabled);
        StateHasChanged();
    }
    #endregion
}
