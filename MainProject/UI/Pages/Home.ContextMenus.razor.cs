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
            ContextMenuItem.Section("Pencereler"),
            ContextMenuItem.Cmd("Playlistler", () => ToggleWindow(LayoutService.PanelPlaylists), isChecked: IsWindowOpen(LayoutService.PanelPlaylists)),
            ContextMenuItem.Cmd("Parçalar", () => ToggleWindow(LayoutService.PanelTracks), isChecked: IsWindowOpen(LayoutService.PanelTracks)),
            ContextMenuItem.Cmd("Keygen Tracker", () => ToggleWindow(LayoutService.PanelTracker), isChecked: IsWindowOpen(LayoutService.PanelTracker)),
            ContextMenuItem.Cmd("10-Band Equalizer", () => ToggleWindow(LayoutService.PanelEq), isChecked: IsWindowOpen(LayoutService.PanelEq)),
            ContextMenuItem.Cmd(Strings.PanelCultureTitle, () => ToggleWindow(LayoutService.PanelCulture), isChecked: IsWindowOpen(LayoutService.PanelCulture)),
            ContextMenuItem.Cmd(Strings.PanelChipLabTitle, () => ToggleWindow(LayoutService.PanelChipLab), isChecked: IsWindowOpen(LayoutService.PanelChipLab)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Uyku Zamanlayıcı"),
            ContextMenuItem.Cmd("Bu Parça Bitince Dur", () => { AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack; ShowToast(AudioEngine.StopAfterCurrentTrack ? "Parça bitince duracak" : "İptal edildi"); }, isChecked: AudioEngine.StopAfterCurrentTrack),
            ContextMenuItem.Cmd("15 Dakika", () => SetSleepTimer(15)),
            ContextMenuItem.Cmd("30 Dakika", () => SetSleepTimer(30)),
            ContextMenuItem.Cmd("60 Dakika", () => SetSleepTimer(60)),
            ContextMenuItem.Cmd("Zamanlayıcıyı İptal Et", () => SetSleepTimer(null), disabled: AudioEngine.SleepTimerRemaining is null),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Her Zaman Üstte Tut", ToggleAlwaysOnTop, isChecked: IsAlwaysOnTop),
            ContextMenuItem.Cmd(Strings.HideToTrayLabel, () => WindowHostBridge.HideToTray?.Invoke()),
            ContextMenuItem.Cmd("Komut & Parça Paleti", OpenCommandPalette, "Ctrl+K"),
            ContextMenuItem.Cmd("Son Çalınanlar Geçmişi", OpenHistoryWindow, "Ctrl+H"),
            ContextMenuItem.Cmd("Kütüphane & Dinleme Özeti", OpenLibraryOverviewModal),
            ContextMenuItem.Cmd("Klavye Kısayolları", OpenShortcutsWindow, "F1"),
            ContextMenuItem.Cmd("Kompakt Şerit Modu (Shade)", TogglePlayerShadeMode, "Çift Tık", isChecked: WindowHostBridge.IsPlayerShadeMode),
            ContextMenuItem.Cmd("Pencereleri Hizala", ArrangeWindows),
            ContextMenuItem.Cmd("Özelleştirme Modu", ToggleCustomizeMode, isChecked: LayoutService.CustomizeMode),
            ContextMenuItem.Cmd("Ayarlar", () => ToggleWindow(LayoutService.PanelSettings)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(isMain ? "Uygulamayı Kapat" : "Bu Pencereyi Gizle", () => ClosePanelWindow(panelId), danger: isMain)
        ];
        OpenContextMenu(e, GetPanelTitle(panelId), items);
    }

    void OpenVisualizerContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section("Görselleştirici Modu")];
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
        items.Add(ContextMenuItem.Cmd("Hassasiyeti Sıfırla (1.65x)", ResetVisualizerSensitivity, disabled: MathF.Abs(VisualizerSensitivity - 1.65f) < 0.02f));
        items.Add(ContextMenuItem.Section("Oynatma Hızı"));
        foreach (float sp in new[] { 0.75f, 1.0f, 1.25f, 1.5f, 2.0f })
        {
            float rate = sp;
            items.Add(ContextMenuItem.Cmd(rate == 1.0f ? "1.0x (Normal)" : $"{rate:0.##}x", () => SetPlaybackSpeed(rate), isChecked: MathF.Abs(AudioEngine.PlaybackSpeed - rate) < 0.02f));
        }

        if (AudioEngine.History.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("Son Çalınanlar"));
            foreach (var hist in AudioEngine.History.Take(6))
            {
                var t = hist;
                items.Add(ContextMenuItem.CmdAsync(t.DisplayTitle, () => AudioEngine.PlayTrackAsync(t), t.FormatBadge));
            }
        }

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section("Görselleştirici & Ses"));
        items.Add(ContextMenuItem.CmdAsync("Tepe Tutma (Peak-Hold)", ToggleVisualizerPeakHoldAsync, isChecked: AppSettings.VisualizerPeakHold.Value));
        items.Add(ContextMenuItem.Cmd("Dalga Formu Seek Bar", ToggleSeekWaveform, isChecked: AppSettings.ShowSeekWaveform.Value));
        items.Add(ContextMenuItem.Cmd("60 FPS (Akıcı)", () => SetVisualizerFps(60), isChecked: AppSettings.VisualizerFps.Value > 30));
        items.Add(ContextMenuItem.Cmd("30 FPS (Düşük CPU)", () => SetVisualizerFps(30), isChecked: AppSettings.VisualizerFps.Value <= 30));
        items.Add(ContextMenuItem.Cmd("Parça Sonu Sessizliği Atla", ToggleSkipSilence, isChecked: AppSettings.SkipSilenceEnabled.Value));

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Keygen Tracker Penceresi", () => ToggleWindow(LayoutService.PanelTracker), isChecked: IsWindowOpen(LayoutService.PanelTracker)));
        items.Add(ContextMenuItem.Cmd("10-Band EQ Penceresi", () => ToggleWindow(LayoutService.PanelEq), isChecked: IsWindowOpen(LayoutService.PanelEq)));
        items.Add(ContextMenuItem.Cmd(Strings.PanelCultureTitle, () => ToggleWindow(LayoutService.PanelCulture), isChecked: IsWindowOpen(LayoutService.PanelCulture)));
        items.Add(ContextMenuItem.Cmd(Strings.PanelChipLabTitle, () => ToggleWindow(LayoutService.PanelChipLab), isChecked: IsWindowOpen(LayoutService.PanelChipLab)));
        OpenContextMenu(e, "Oynatıcı & Görselleştirici", items);
    }

    void OpenButtonContextMenu(MouseEventArgs e, string zoneId, ToolbarButtonItem btn, ButtonActionSpec spec)
    {
        string btnLabel = LocManager.Current == "tr" ? spec.LabelTr : spec.LabelEn;
        List<ContextMenuItem> items = [];

        if (btn.ActionId == "stop")
        {
            items.Add(ContextMenuItem.Cmd("Bu Parçadan Sonra Dur", () => { AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack; ShowToast(AudioEngine.StopAfterCurrentTrack ? "Parça bitince duracak" : "Parça sonu durdurma iptal"); }, isChecked: AudioEngine.StopAfterCurrentTrack));
            items.Add(ContextMenuItem.Cmd("Uyku Zamanlayıcısı: 15 dk", () => SetSleepTimer(15)));
            items.Add(ContextMenuItem.Cmd("Uyku Zamanlayıcısı: 30 dk", () => SetSleepTimer(30)));
            items.Add(ContextMenuItem.Cmd("Uyku Zamanlayıcısı: İptal", () => SetSleepTimer(null), disabled: AudioEngine.SleepTimerRemaining is null));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "ab-loop")
        {
            items.Add(ContextMenuItem.Cmd("Hızlı 5 sn A-B Döngüsü", () => { AudioEngine.SetQuickAbLoop(5); ShowToast("5 sn A-B döngüsü kuruldu"); }, disabled: !AudioEngine.CanSeek));
            items.Add(ContextMenuItem.Cmd("Hızlı 10 sn A-B Döngüsü", () => { AudioEngine.SetQuickAbLoop(10); ShowToast("10 sn A-B döngüsü kuruldu"); }, disabled: !AudioEngine.CanSeek));
            items.Add(ContextMenuItem.Cmd("A-B Döngüsünü Temizle", () => { AudioEngine.ClearAbLoop(); ShowToast("A-B döngüsü temizlendi"); }, "\\", danger: true, disabled: AudioEngine.LoopA is null && AudioEngine.LoopB is null));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "play")
        {
            items.Add(ContextMenuItem.Cmd("Başa Sar (00:00)", () => { AudioEngine.Seek(TimeSpan.Zero); ShowToast("Başa sarıldı"); }, "0", disabled: !AudioEngine.CanSeek));
            items.Add(ContextMenuItem.Cmd("Oynatma Hızını 1.0x Sıfırla", () => SetPlaybackSpeed(1.0f), disabled: MathF.Abs(AudioEngine.PlaybackSpeed - 1.0f) < 0.01f));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "repeat")
        {
            items.Add(ContextMenuItem.Cmd("Tekrarlama Kapalı", () => { AudioEngine.Repeat = RepeatMode.Off; ShowToast("Tekrarlama: Kapalı"); }, isChecked: AudioEngine.Repeat == RepeatMode.Off));
            items.Add(ContextMenuItem.Cmd("Tüm Listeyi Tekrarla", () => { AudioEngine.Repeat = RepeatMode.All; ShowToast("Tekrarlama: Tümü"); }, isChecked: AudioEngine.Repeat == RepeatMode.All));
            items.Add(ContextMenuItem.Cmd("Tek Parçayı Tekrarla", () => { AudioEngine.Repeat = RepeatMode.One; ShowToast("Tekrarlama: Tek Parça"); }, isChecked: AudioEngine.Repeat == RepeatMode.One));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "shuffle")
        {
            items.Add(ContextMenuItem.Cmd(AudioEngine.Shuffle ? "Karışık Çalmayı Kapat" : "Karışık Çalmayı Aç", () => { AudioEngine.ToggleShuffle(); ShowToast(AudioEngine.Shuffle ? "Karışık: Açık" : "Karışık: Kapalı"); }, isChecked: AudioEngine.Shuffle));
            items.Add(ContextMenuItem.CmdAsync("Aktif Listeden Rastgele Çal", PlayRandomInActivePlaylistAsync, "Shift+R"));
            items.Add(ContextMenuItem.CmdAsync("Koleksiyondan Rastgele Keşfet", PlayRandomDiscoveryAsync, "R"));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "next")
        {
            var upcoming = AudioEngine.PeekUpcomingTracks(6);
            if (upcoming.Count > 0)
            {
                items.Add(ContextMenuItem.Section("Sıradaki Parçaya Atla"));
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
                items.Add(ContextMenuItem.Section("Son Çalınanlara Dön"));
                foreach (var he in hist)
                {
                    var tr = he.Track;
                    items.Add(ContextMenuItem.CmdAsync($"{he.PlayedAt:HH:mm} · {tr.DisplayTitle}", () => AudioEngine.PlayTrackAsync(tr), tr.FormatBadge));
                }
                items.Add(ContextMenuItem.Sep());
            }
        }

        items.AddRange([
            ContextMenuItem.Cmd("Bu Butonu Kopyala", () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, zoneId, LayoutService.GetZoneButtons(zoneId).FindIndex(x => x.InstanceId == btn.InstanceId) + 1, copy: true); ShowToast("Buton kopyalandı"); }),
            ContextMenuItem.Cmd("Sola Taşı", () => LayoutService.StepButton(zoneId, btn.InstanceId, -1)),
            ContextMenuItem.Cmd("Sağa Taşı", () => LayoutService.StepButton(zoneId, btn.InstanceId, +1)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Başka Alana Kopyala"),
            ContextMenuItem.Cmd("→ Oynatıcı Transport", () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, LayoutService.ZoneTransport, 999, copy: true); ShowToast("Oynatıcı'ya kopyalandı"); }),
            ContextMenuItem.Cmd("→ Playlist Araç Çubuğu", () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, LayoutService.ZonePlaylistBar, 999, copy: true); ShowToast("Playlistler'e kopyalandı"); }),
            ContextMenuItem.Cmd("→ Parçalar Araç Çubuğu", () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, LayoutService.ZoneTracksBar, 999, copy: true); ShowToast("Parçalar'a kopyalandı"); }),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Bu Alandan Kaldır", () => { LayoutService.RemoveButton(zoneId, btn.InstanceId); ShowToast("Buton kaldırıldı"); }, danger: true),
            ContextMenuItem.Cmd("Butonları Varsayılana Sıfırla", ResetToolbarZones)
        ]);
        OpenContextMenu(e, btnLabel, items);
    }

    void OpenShadeTransportMenu(MouseEventArgs e, string which)
    {
        List<ContextMenuItem> items = [];
        string hdr = which switch { "prev" => "Son Çalınanlar", "next" => "Sıradaki Parçalar", _ => "Oynatma & Uyku" };
        if (which == "prev")
        {
            var hist = AudioEngine.HistoryEntries.Take(6).ToList();
            if (hist.Count > 0)
            {
                items.Add(ContextMenuItem.Section("Son Çalınanlara Dön"));
                foreach (var he in hist)
                {
                    var tr = he.Track;
                    items.Add(ContextMenuItem.CmdAsync($"{he.PlayedAt:HH:mm} · {tr.DisplayTitle}", () => AudioEngine.PlayTrackAsync(tr), tr.FormatBadge));
                }
                items.Add(ContextMenuItem.Sep());
            }
            items.Add(ContextMenuItem.Cmd("Oturum Geçmişini Aç...", OpenHistoryWindow, "Ctrl+H"));
        }
        else if (which == "next")
        {
            var upcoming = AudioEngine.PeekUpcomingTracks(6);
            if (upcoming.Count > 0)
            {
                items.Add(ContextMenuItem.Section("Sıradaki Parçaya Atla"));
                for (int ui = 0; ui < upcoming.Count; ui++)
                {
                    var u = upcoming[ui];
                    string prefix = u.UpNextIndex >= 0 ? $"Q{u.UpNextIndex + 1}." : $"{ui + 1}.";
                    items.Add(ContextMenuItem.CmdAsync($"{prefix} {u.Track.DisplayTitle}", () =>
                        u.UpNextIndex >= 0 ? AudioEngine.PlayFromUpNextAtAsync(u.UpNextIndex) : AudioEngine.JumpToQueueIndexAsync(u.QueueIndex), u.Track.FormatBadge));
                }
                items.Add(ContextMenuItem.Sep());
            }
            items.Add(ContextMenuItem.Cmd("Sıradaki Kuyruğu Yönet...", OpenQueueWindow, "Shift+Q"));
        }
        else
        {
            items.Add(ContextMenuItem.Cmd("Durdur", StopPlayback));
            items.Add(ContextMenuItem.Cmd("Bu Parçadan Sonra Dur", () => { AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack; ShowToast(AudioEngine.StopAfterCurrentTrack ? "Parça bitince duracak" : "Parça sonu durdurma iptal"); }, isChecked: AudioEngine.StopAfterCurrentTrack));
            items.Add(ContextMenuItem.Cmd("Başa Sar (00:00)", () => { AudioEngine.Seek(TimeSpan.Zero); ShowToast("Başa sarıldı"); }, "0", disabled: !AudioEngine.CanSeek));
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Cmd("Uyku Zamanlayıcısı: 15 dk", () => SetSleepTimer(15)));
            items.Add(ContextMenuItem.Cmd("Uyku Zamanlayıcısı: 30 dk", () => SetSleepTimer(30)));
            items.Add(ContextMenuItem.Cmd("Uyku Zamanlayıcısı: İptal", () => SetSleepTimer(null), disabled: AudioEngine.SleepTimerRemaining is null));
        }
        OpenContextMenu(e, hdr, items);
    }

    void OpenZoneContextMenu(MouseEventArgs e, string zoneId)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section("Buraya Buton Ekle")];
        foreach (var spec in LayoutService.Actions.Values)
        {
            string actId = spec.ActionId;
            string lbl = LocManager.Current == "tr" ? spec.LabelTr : spec.LabelEn;
            items.Add(ContextMenuItem.Cmd($"+ {lbl}", () => { LayoutService.AddButton(zoneId, actId); ShowToast($"'{lbl}' eklendi"); }));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Özelleştirme Modu", ToggleCustomizeMode, isChecked: LayoutService.CustomizeMode));
        items.Add(ContextMenuItem.Cmd("Butonları Varsayılana Sıfırla", ResetToolbarZones));
        OpenContextMenu(e, "Araç Çubuğu", items);
    }

    void OpenPlaylistsEmptyContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd("Yeni Playlist Oluştur", ToggleNewPlaylistBox),
            ContextMenuItem.CmdAsync("Playlist Aç / İçe Aktar...", ImportExternalPlaylistAsync),
            ContextMenuItem.CmdAsync("Klasördeki Playlistleri Toplu İçe Aktar...", ImportPlaylistsFromFolderAsync),
            ContextMenuItem.Cmd("Kütüphane & Dinleme Özeti...", OpenLibraryOverviewModal),
            ContextMenuItem.Cmd("Tüm Playlistleri Tek Listede Birleştir", MergeAllPlaylistsFromMenu, disabled: PlaylistService.Playlists.Count < 2),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Hızlı Akıllı Liste Oluştur"),
            ContextMenuItem.Cmd("★4+ Favori Seçkim", () => CreateSmartPlaylistFromMenu("top-rated")),
            ContextMenuItem.Cmd("Keygen Koleksiyonu", () => CreateSmartPlaylistFromMenu("keygen")),
            ContextMenuItem.Cmd("Retro & Demoscene Seçkisi", () => CreateSmartPlaylistFromMenu("retro")),
            ContextMenuItem.Cmd("Hiç Dinlenmemişler", () => CreateSmartPlaylistFromMenu("unplayed")),
            ContextMenuItem.Cmd("Kısa Parçalar (< 2 dk)", () => CreateSmartPlaylistFromMenu("short")),
            ContextMenuItem.Cmd("Kayıpsız Arşiv (FLAC/WAV)", () => CreateSmartPlaylistFromMenu("lossless")),
            ContextMenuItem.Cmd("En Yeni Dosyalar (Son 30)", () => CreateSmartPlaylistFromMenu("recent-files")),
            ContextMenuItem.Cmd("Sanatçısız Parçalar", () => CreateSmartPlaylistFromMenu("no-artist")),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Playlistleri Sırala"),
            ContextMenuItem.Cmd("Kısayol [1–9] Üstte", () => { PlaylistService.SortPlaylists("hotkey"); ShowToast("Playlistler kısayol sırasına dizildi"); }),
            ContextMenuItem.Cmd("Ada Göre (A–Z)", () => { PlaylistService.SortPlaylists("name-asc"); ShowToast("Playlistler A–Z sıralandı"); }),
            ContextMenuItem.Cmd("Parça Sayısına Göre", () => { PlaylistService.SortPlaylists("count-desc"); ShowToast("Playlistler parça sayısına göre sıralandı"); }),
            ContextMenuItem.Cmd("Toplam Süreye Göre", () => { PlaylistService.SortPlaylists("duration-desc"); ShowToast("Playlistler toplam süreye göre sıralandı"); }),
            ContextMenuItem.Cmd("En Çok Dinlenenler Üstte", () => { PlaylistService.SortPlaylists("plays-desc"); ShowToast("En çok dinlenen playlistler üste alındı"); }),
            ContextMenuItem.Cmd("En Çok Puanlılar Üstte", () => { PlaylistService.SortPlaylists("rated-desc"); ShowToast("En çok puanlı playlistler üste alındı"); }),
            ContextMenuItem.Cmd("Eksik Parçası Olanlar Üstte", () => { PlaylistService.SortPlaylists("missing-desc"); ShowToast("Eksik parçalı playlistler üste alındı"); }),
            ContextMenuItem.Sep(),
            ContextMenuItem.CmdAsync("Tüm Playlistleri GUID ile Onar", RepairAllPlaylistsAsync),
            ContextMenuItem.Cmd("Tüm Playlistlerde Yinelenenleri Temizle", DeduplicateAllPlaylists),
            ContextMenuItem.Cmd("Tüm Playlistlerde Eksikleri Temizle", RemoveMissingAllPlaylists),
            ContextMenuItem.CmdAsync("Tüm Playlistlerde Eksikleri Raporla (.txt)...", ExportAllMissingReportAsync),
            ContextMenuItem.Cmd("Tüm Playlist Özetini Kopyala (Markdown)", CopyAllPlaylistsOverviewMarkdown, disabled: PlaylistService.Playlists.Count == 0),
            ContextMenuItem.CmdAsync("Tüm Playlistleri .m3u8 Klasörüne Aktar...", ExportAllPlaylistsM3u8Async),
            ContextMenuItem.Cmd(Strings.BackupWorkspaceLabel, CreateWorkspaceBackupZip)
        ];
        OpenContextMenu(e, "Playlistler", items);
    }

    void JumpToAdjacentBookmark(int direction)
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is not { Bookmarks.Count: > 0 } || !AudioEngine.CanSeek)
        {
            ShowToast("Bu parçada yer imi yok (B ile ekle)");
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
        ShowToast($"Yer imi: {target.Label}");
    }

    void OpenTracksEmptyContextMenu(MouseEventArgs e)
    {
        var pl = ActivePlaylist;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.CmdAsync("Dosya Ekle...", AddAudioFilesAsync),
            ContextMenuItem.CmdAsync("Klasör Ekle...", AddFolderFilesAsync),
            ContextMenuItem.CmdAsync("Panodan Dosya / Yol Yapıştır", PastePathsFromClipboardAsync, "Ctrl+V"),
            ContextMenuItem.CmdAsync("Playlist Aç...", ImportExternalPlaylistAsync),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Kategoriye Göre Süz"),
            ContextMenuItem.Cmd("Tümü", ClearTrackFilters, isChecked: !HasActiveTrackFilter),
            ContextMenuItem.Cmd("Keygen Müzikleri", () => SetCategoryFilter(AudioFormatCategory.Keygen), isChecked: ActiveCategoryFilter == AudioFormatCategory.Keygen),
            ContextMenuItem.Cmd("Konsol Chiptune", () => SetCategoryFilter(AudioFormatCategory.Console), isChecked: ActiveCategoryFilter == AudioFormatCategory.Console),
            ContextMenuItem.Cmd("Egzotik & Demoscene", () => SetCategoryFilter(AudioFormatCategory.Exotic), isChecked: ActiveCategoryFilter == AudioFormatCategory.Exotic),
            ContextMenuItem.Cmd("Codec2 / Telekom", () => SetCategoryFilter(AudioFormatCategory.Telecom), isChecked: ActiveCategoryFilter == AudioFormatCategory.Telecom),
            ContextMenuItem.Cmd("Kayıpsız (FLAC/WAV)", () => SetCategoryFilter(AudioFormatCategory.Lossless), isChecked: ActiveCategoryFilter == AudioFormatCategory.Lossless),
            ContextMenuItem.Cmd("Yalnızca Eksik Parçalar", () => SetMissingOnlyFilter(true), isChecked: OnlyMissingFilter),
            ContextMenuItem.Cmd("Yüksek Puanlılar (★4+)", () => SetHighRatedOnlyFilter(true), isChecked: OnlyHighRatedFilter),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Listeyi Sırala"),
            ContextMenuItem.Cmd("Ada Göre (A–Z)", () => { if (pl is not null) PlaylistService.SortTracks(pl, "title-asc"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Ada Göre (Z–A)", () => { if (pl is not null) PlaylistService.SortTracks(pl, "title-desc"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Sanatçıya Göre", () => { if (pl is not null) PlaylistService.SortTracks(pl, "artist"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Formata Göre", () => { if (pl is not null) PlaylistService.SortTracks(pl, "format"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Klasöre Göre", () => { if (pl is not null) PlaylistService.SortTracks(pl, "folder"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Puana Göre (★5→★1)", () => { if (pl is not null) PlaylistService.SortTracks(pl, "rating"); }, disabled: pl is null),
            ContextMenuItem.Cmd("En Çok Dinlenenler", () => { if (pl is not null) PlaylistService.SortTracks(pl, "plays"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Süreye Göre (Uzundan Kısaya)", () => { if (pl is not null) PlaylistService.SortTracks(pl, "duration"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Kalıcı Karıştır", () => { if (pl is not null) { PlaylistService.SortTracks(pl, "shuffle"); ShowToast("Liste karıştırıldı"); } }, disabled: pl is null),
            ContextMenuItem.Cmd("Sırayı Tersine Çevir", () => { if (pl is not null) { PlaylistService.SortTracks(pl, "reverse"); ShowToast("Liste sırası tersine çevrildi (Ctrl+Z)"); } }, disabled: pl is null),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Tümünü Seç", () => { PlaylistService.SelectAllTracks(FilteredTracks); ShowToast($"{FilteredTracks.Count} parça seçildi"); }, "Ctrl+A", disabled: FilteredTracks.Count == 0),
            ContextMenuItem.Cmd("Seçimi Tersine Çevir", () => { int n = PlaylistService.InvertTrackSelection(FilteredTracks); ShowToast($"{n} parça seçildi"); }, disabled: FilteredTracks.Count == 0),
            ContextMenuItem.Cmd($"Görünen {FilteredTracks.Count} Parçayı Kuyruğa Ekle", () => { AudioEngine.EnqueueUpNextRange(FilteredTracks); ShowToast($"{FilteredTracks.Count} parça kuyruğa eklendi"); }, disabled: FilteredTracks.Count == 0),
            ContextMenuItem.Cmd($"Süzülen {FilteredTracks.Count} Parçadan Yeni Playlist", CreatePlaylistFromFilteredTracks, disabled: FilteredTracks.Count == 0 || (!HasActiveTrackFilter && string.IsNullOrWhiteSpace(SearchQuery))),
            ContextMenuItem.Cmd(PlaylistService.CanUndo ? $"Geri Al ({PlaylistService.LastUndoLabel})" : "Geri Al", UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo),
            ContextMenuItem.CmdAsync("Tüm Süre & Sanatçıları Tara", EnrichActivePlaylistMetadataAsync, disabled: pl is null),
            ContextMenuItem.Cmd("Dosya Adından Sanatçı - Başlık Ayrıştır", () => { if (pl is not null) { int c = PlaylistService.ParseArtistsFromFilenames(pl); ShowToast(c > 0 ? $"{c} parçada Sanatçı & Başlık ayrıştırıldı (Ctrl+Z)" : "Ayrıştırılacak 'Sanatçı - Başlık' bulunamadı"); } }, disabled: pl is null),
            ContextMenuItem.CmdAsync("Tüm Parçaların Sesini Ölç (-14 dBFS)", () => AnalyzePlaylistLoudnessFromMenuAsync(pl), disabled: pl is null || IsAnalyzingLoudness),
            ContextMenuItem.Cmd("Parça Ses Telafilerini Sıfırla (0 dB)", () => { if (pl is not null) { int c = PlaylistService.ResetPlaylistTrackGains(pl); ShowToast(c > 0 ? $"{c} parçanın ses telafisi sıfırlandı" : "Özel ses telafisi yok"); } }, disabled: pl is null),
            ContextMenuItem.Cmd("Yinelenenleri Temizle", DeduplicateActivePlaylist, disabled: pl is null),
            ContextMenuItem.Cmd("Eksik Parçaları Temizle", () => { if (pl is not null) { int r = PlaylistService.RemoveMissingTracks(pl); ShowToast(r > 0 ? $"{r} eksik kaldırıldı" : "Eksik parça yok"); } }, disabled: pl is null)
        ];
        var hashTags = ExtractTopHashTags(pl);
        if (hashTags.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("#Etiketlere Göre Süz"));
            foreach (var (tag, cnt) in hashTags)
            {
                string capturedTag = tag;
                items.Add(ContextMenuItem.Cmd($"{capturedTag} ({cnt})", () => ToggleNoteTagFilter(capturedTag), isChecked: string.Equals(SearchQuery.Trim(), capturedTag, StringComparison.OrdinalIgnoreCase)));
            }
        }
        OpenContextMenu(e, pl?.Name ?? "Parçalar", items);
    }

    void OpenTrackContextMenu(MouseEventArgs e, TrackItem track, int index)
    {
        if (!PlaylistService.IsTrackSelected(track))
            PlaylistService.SetSelectedTrack(track);

        var selected = PlaylistService.SelectedTracks.Count > 1 ? PlaylistService.SelectedTracks.ToList() : null;
        string header = selected is not null ? $"{selected.Count} parça seçili" : track.DisplayTitle;

        List<ContextMenuItem> items =
        [
            selected is not null
                ? ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçayı Çal", () => PlaySelectedTracksNowAsync(selected), "Enter")
                : ContextMenuItem.CmdAsync("Oynat", () => PlayTrackFromActivePlaylistAsync(track), "Enter"),
            selected is not null
                ? ContextMenuItem.Cmd($"Seçili {selected.Count} Parçayı Hemen Sonraki Çal", () => { AudioEngine.PlayNextRangeInQueue(selected); ShowToast($"{selected.Count} parça sıranın başına eklendi"); })
                : ContextMenuItem.Cmd("Hemen Sonraki Çal", () => { AudioEngine.PlayNextInQueue(track); ShowToast($"Sonraki: {track.DisplayTitle}"); }),
            selected is not null
                ? ContextMenuItem.Cmd($"Seçili {selected.Count} Parçayı Kuyruğa Ekle", () => { AudioEngine.EnqueueUpNextRange(selected); ShowToast($"{selected.Count} parça kuyruğa eklendi"); })
                : ContextMenuItem.Cmd("Kuyruğa Ekle (Sıranın Sonuna)", () => { AudioEngine.EnqueueUpNext(track); ShowToast($"Kuyruğa eklendi: {track.DisplayTitle}"); }),
            ContextMenuItem.Cmd("Parça Bilgisi & GUID...", () => OpenTrackInspector(track)),
            ContextMenuItem.Cmd("Başlık / Sanatçı Düzenle...", () => StartEditTrackMetadata(track), disabled: selected is not null),
            selected is not null
                ? ContextMenuItem.Cmd($"Seçili {selected.Count} Parçaya Not / #Etiket Ekle...", () => StartBatchEditTrackNotes(selected))
                : ContextMenuItem.Cmd("Not / Etiket Düzenle...", () => StartEditTrackNote(track)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(selected is not null ? $"{selected.Count} Parçayı Playliste Ekle" : "Playlist Üyeliği (Tıkla: Ekle / Çıkar)")
        ];

        var memberLists = PlaylistService.GetPlaylistsContaining(track);
        HashSet<string> memberIds = memberLists.Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var pl in PlaylistService.Playlists)
        {
            var targetPl = pl;
            string? hk = pl.HotkeySlot.HasValue ? $"[{pl.HotkeySlot.Value}]" : null;
            if (selected is not null)
            {
                items.Add(ContextMenuItem.Cmd($"+ {pl.Name}", () =>
                {
                    int n = PlaylistService.AddTracks(targetPl, selected);
                    ShowToast(n > 0 ? $"{n} parça → {targetPl.Name}" : $"Seçili parçalar zaten '{targetPl.Name}' içinde");
                }, hk));
            }
            else
            {
                bool inPl = memberIds.Contains(pl.Id);
                items.Add(ContextMenuItem.Cmd(pl.Name, () => ToggleSpecificTrackInPlaylist(track, targetPl), hk, isChecked: inPl));
            }
        }

        if (selected is not null)
        {
            items.Add(ContextMenuItem.Cmd($"Seçili {selected.Count} Parçadan Yeni Playlist", CreatePlaylistFromSelectedTracks));
        }

        if (ActivePlaylist is not null && ActivePlaylist.Tracks.Count > 1)
        {
            var moveList = selected ?? [track];
            items.Add(ContextMenuItem.Cmd("↑ En Üste Taşı", () => { if (PlaylistService.MoveTracksToEdge(ActivePlaylist, moveList, toTop: true)) ShowToast("En üste taşındı (Ctrl+Z)"); }));
            items.Add(ContextMenuItem.Cmd("↓ En Alta Taşı", () => { if (PlaylistService.MoveTracksToEdge(ActivePlaylist, moveList, toTop: false)) ShowToast("En alta taşındı (Ctrl+Z)"); }));
        }

        var moveTargets = PlaylistService.Playlists.Where(p => !ReferenceEquals(p, ActivePlaylist)).Take(5).ToList();
        if (ActivePlaylist is not null && moveTargets.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section(selected is not null ? $"{selected.Count} Parçayı Taşı (Ekle & Çıkar)" : "Başka Playliste Taşı"));
            foreach (var dstPl in moveTargets)
            {
                var dst = dstPl;
                items.Add(ContextMenuItem.Cmd($"↦ {dst.Name}", () => MoveTracksToAnotherPlaylist(selected ?? [track], index, dst)));
            }
        }

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section(selected is not null ? $"Puan Ver ({selected.Count} Parça · Ctrl+1–5)" : "Puan Ver (Ctrl+1–5)"));
        for (int stars = 5; stars >= 1; stars--)
        {
            int s = stars;
            items.Add(ContextMenuItem.Cmd(new string('★', s) + new string('☆', 5 - s), () => RateTrackOrSelection(track, s), $"Ctrl+{s}", isChecked: selected is null && track.Rating == s));
        }
        items.Add(ContextMenuItem.Cmd("Puanı Temizle", () => RateTrackOrSelection(track, 0), "Ctrl+0", disabled: selected is null && track.Rating == 0));

        items.Add(ContextMenuItem.Sep());
        if (track.IsMissing)
            items.Add(ContextMenuItem.Cmd("GUID ile Onar...", () => PromptRepairTrack(track)));

        items.Add(selected is not null
            ? ContextMenuItem.Cmd($"Seçili {selected.Count} Parça Adını Kopyala", () => CopyTrackNamesToClipboard(selected))
            : ContextMenuItem.Cmd("Parça Adını Kopyala", () => CopyTrackNamesToClipboard([track])));
        items.Add(selected is not null
            ? ContextMenuItem.Cmd($"Seçili {selected.Count} Dosya Yolunu Kopyala", () => CopyTrackPathsToClipboard(selected))
            : ContextMenuItem.Cmd("Dosya Yolunu Kopyala", () => CopyTrackPathsToClipboard([track])));
        items.Add(ContextMenuItem.Cmd("GUID Damgala & Kopyala", () =>
        {
            string? g = TrackIdentityService.EnsureTrackGuid(track, writeCommentTag: !string.Equals(AudioEngine.CurrentTrack?.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(g))
            {
                string full = TrackIdentityService.FormatDelimitedGuid(g);
                WindowHostBridge.CopyTextToClipboard?.Invoke(full);
                ShowToast($"GUID kopyalandı: {full}");
            }
        }));
        items.Add(ContextMenuItem.Cmd("Aynı Klasördeki Tüm Müzikleri Ekle", () => AddSiblingTracksFromFolder(track)));
        if (!string.IsNullOrWhiteSpace(track.FolderName))
        {
            string fld = track.FolderName;
            items.Add(ContextMenuItem.Cmd($"Bu Klasöre Göre Süz ({fld})", () => { SearchQuery = fld; ShowToast($"Klasör süzgeci: {fld}"); }));
            items.Add(ContextMenuItem.Cmd("Yeni Playlist: Bu Klasördekiler", () => CreatePlaylistFromSameFolder(track)));
        }
        if (!string.IsNullOrWhiteSpace(track.Artist))
        {
            string art = track.Artist;
            items.Add(ContextMenuItem.Cmd($"Bu Sanatçıyı Süz ({art})", () => { SearchQuery = art; ShowToast($"Sanatçı süzgeci: {art}"); }));
            items.Add(ContextMenuItem.Cmd($"Yeni Playlist: {art}", () => CreatePlaylistFromSameArtist(art)));
        }
        else if (Path.GetFileNameWithoutExtension(track.FilePath).Contains(" - ", StringComparison.Ordinal))
        {
            items.Add(ContextMenuItem.Cmd("Dosya Adından Sanatçı Ayrıştır", () =>
            {
                if (PlaylistService.ParseSingleTrackArtistFromFilename(track))
                    ShowToast($"Ayrıştırıldı: {track.Artist} — {track.DisplayTitle}");
            }));
        }
        if (!string.IsNullOrWhiteSpace(track.Extension))
        {
            string ext = track.Extension;
            items.Add(ContextMenuItem.Cmd($"Yeni Playlist: Tüm .{track.FormatBadge} Parçaları", () => CreatePlaylistFromSameExtension(ext)));
        }
        items.Add(selected is not null
            ? ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçayı Klasöre Kopyala...", () => CopyTracksToFolderAsync(selected))
            : ContextMenuItem.CmdAsync("Dosyayı Klasöre Kopyala...", () => CopyTracksToFolderAsync([track]), disabled: !File.Exists(track.FilePath)));
        items.Add(selected is not null
            ? ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçanın Sesini Ölç (-14 dBFS)", () => AnalyzeTracksLoudnessAsync(selected), disabled: IsAnalyzingLoudness)
            : ContextMenuItem.CmdAsync("Parça Sesini Ölç (-14 dBFS)", () => AnalyzeInspectedTrackLoudnessAsync(track), disabled: IsAnalyzingLoudness || !File.Exists(track.FilePath)));
        if ((selected is not null && selected.Any(t => MathF.Abs(t.GainDb) >= 0.1f)) || MathF.Abs(track.GainDb) >= 0.1f)
        {
            var gainTargets = selected ?? [track];
            items.Add(ContextMenuItem.Cmd(selected is not null ? $"Seçili {selected.Count} Ses Telafisini Sıfırla (0 dB)" : "Ses Telafisini Sıfırla (0 dB)", () =>
            {
                foreach (var gt in gainTargets) PlaylistService.SetTrackGain(gt, 0f);
                ShowToast(gainTargets.Count == 1 ? "Ses telafisi: 0 dB" : $"{gainTargets.Count} parçanın ses telafisi sıfırlandı");
            }));
        }
        if ((selected is not null && selected.Any(t => t.PlayCount > 0)) || track.PlayCount > 0)
        {
            var pcTargets = selected ?? [track];
            items.Add(ContextMenuItem.Cmd(selected is not null ? $"Seçili {selected.Count} Çalma Sayacını Sıfırla" : $"Çalma Sayacını Sıfırla ({track.PlayCount}×)", () =>
            {
                foreach (var pt in pcTargets) PlaylistService.ResetTrackPlayCount(pt);
                ShowToast(pcTargets.Count == 1 ? "Çalma sayacı sıfırlandı" : $"{pcTargets.Count} parçanın çalma sayacı sıfırlandı");
            }));
        }
        items.Add(selected is not null
            ? ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçayı .wav Klasörüne Dönüştür...", () => ExportTracksToWavFolderAsync(selected))
            : ContextMenuItem.CmdAsync("Parçayı .wav Olarak Dönüştür...", () => ExportTrackToWavAsync(track, null, null)));
        if (memberLists.Count >= 2)
        {
            items.Add(ContextMenuItem.Cmd($"Tüm Playlistlerden Kaldır ({memberLists.Count} liste)", () =>
            {
                int n = PlaylistService.RemoveTrackFromAllPlaylists(track);
                ShowToast(n > 0 ? $"'{track.DisplayTitle}' {n} playlistten kaldırıldı (Ctrl+Z)" : "Kaldırılacak liste yok");
            }, danger: true));
        }
        items.Add(ContextMenuItem.Cmd("Klasörde Göster", () => WindowHostBridge.OpenInExplorer?.Invoke(track.FilePath)));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Tümünü Seç", () => { PlaylistService.SelectAllTracks(FilteredTracks); ShowToast($"{FilteredTracks.Count} parça seçildi"); }, "Ctrl+A"));
        items.Add(ContextMenuItem.Cmd("Seçimi Tersine Çevir", () => { int n = PlaylistService.InvertTrackSelection(FilteredTracks); ShowToast($"{n} parça seçildi"); }));
        if (PlaylistService.SelectedTracks.Count > 1)
            items.Add(ContextMenuItem.Cmd("Seçimi Temizle", () => PlaylistService.ClearTrackSelection(), "Esc"));
        items.Add(ContextMenuItem.Cmd(PlaylistService.CanUndo ? $"Geri Al ({PlaylistService.LastUndoLabel})" : "Geri Al", UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd(selected is not null ? $"Seçili {selected.Count} Parçayı Kaldır" : "Listeden Kaldır", () => RemoveSelectedOrSingleTracks(index), "Del", danger: true));

        OpenContextMenu(e, header, items);
    }

    void OpenHotkeySlotContextMenu(MouseEventArgs e, PlaylistDocument pl)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section("Doğrudan Kısayol Slotu Ata (1–9)")];
        for (int slot = 1; slot <= 9; slot++)
        {
            int s = slot;
            var owner = PlaylistService.GetByHotkeySlot(s);
            string suffix = owner is null ? "Boş" : (ReferenceEquals(owner, pl) ? "Mevcut" : owner.Name);
            items.Add(ContextMenuItem.Cmd(
                $"Slot [{s}] — {suffix}",
                () =>
                {
                    PlaylistService.SetHotkeySlot(pl, s);
                    ShowToast($"'{pl.Name}' → [{s}] tuşuna atandı");
                },
                $"[{s}]",
                isChecked: pl.HotkeySlot == s));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Kısayolu Kaldır", () => { PlaylistService.SetHotkeySlot(pl, null); ShowToast($"'{pl.Name}' kısayolu kaldırıldı"); }, disabled: !pl.HotkeySlot.HasValue));
        OpenContextMenu(e, $"{pl.Name} — Kısayol", items);
    }

    void OpenPlaylistContextMenu(MouseEventArgs e, PlaylistDocument pl)
    {
        var others = PlaylistService.Playlists.Where(p => !ReferenceEquals(p, pl)).ToList();
        List<ContextMenuItem> items =
        [
            ContextMenuItem.CmdAsync("Baştan Oynat", () => PlayPlaylistFromStartAsync(pl)),
            ContextMenuItem.CmdAsync("Rastgele Çal", () => ShuffleAndPlayPlaylistAsync(pl), disabled: pl.Tracks.Count == 0),
            ContextMenuItem.Cmd("İstatistikler...", () => OpenPlaylistStatsModal(pl)),
            ContextMenuItem.Cmd($"Tüm Parçaları Kuyruğa Ekle ({pl.Tracks.Count})", () => { AudioEngine.EnqueueUpNextRange(pl.Tracks); ShowToast($"'{pl.Name}' ({pl.Tracks.Count} parça) kuyruğa eklendi"); }, disabled: pl.Tracks.Count == 0),
            ContextMenuItem.Cmd("Rastgele 10 Parça Kuyruğa Ekle", () => EnqueueRandomFromPlaylist(pl, 10), disabled: pl.Tracks.Count == 0),
            ContextMenuItem.Cmd("Rastgele 15 Parçalık Mini Liste Oluştur", () =>
            {
                var sample = PlaylistService.CreateRandomSamplePlaylist(pl, 15);
                if (sample is not null) { PlaylistService.SetActivePlaylist(sample); ShowToast($"'{sample.Name}' oluşturuldu ({sample.Tracks.Count} parça)"); }
            }, disabled: pl.Tracks.Count < 2),
            ContextMenuItem.Cmd("Yeniden Adlandır...", () => StartRenamePlaylist(pl)),
            ContextMenuItem.Cmd("Playlisti Klonla", () => { var dup = PlaylistService.DuplicatePlaylist(pl); PlaylistService.SetActivePlaylist(dup); ShowToast($"'{dup.Name}' klonlandı"); }),
            ContextMenuItem.Cmd("Yalnızca Mevcut Parçaları Klonla", () => { var clean = PlaylistService.CloneExistingTracksOnly(pl); if (clean is not null) { PlaylistService.SetActivePlaylist(clean); ShowToast($"'{clean.Name}' oluşturuldu ({clean.Tracks.Count} parça)"); } else ShowToast("Mevcut parça bulunamadı"); }, disabled: pl.MissingCount == 0),
            ContextMenuItem.Cmd("Kısayol Tuşu Değiştir (1–9)", () => CycleHotkeySlot(pl), pl.HotkeySlot.HasValue ? $"[{pl.HotkeySlot}]" : "Yok"),
            ContextMenuItem.Cmd("Kısayol Tuşunu Kaldır", () => PlaylistService.SetHotkeySlot(pl, null), disabled: !pl.HotkeySlot.HasValue),
            ContextMenuItem.Cmd("Kısayolları [1–9] Sırayla Otomatik Ata", () => { int n = PlaylistService.AutoAssignHotkeySlots(); ShowToast($"İlk {n} playliste [1–{n}] kısayolları atandı"); }),
            ContextMenuItem.Cmd("↑ Playlisti Yukarı Taşı", () => PlaylistService.MovePlaylist(pl, -1), disabled: PlaylistService.Playlists.Count < 2),
            ContextMenuItem.Cmd("↓ Playlisti Aşağı Taşı", () => PlaylistService.MovePlaylist(pl, +1), disabled: PlaylistService.Playlists.Count < 2),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Sırala & Düzenle"),
            ContextMenuItem.Cmd("Ada Göre Sırala (A–Z)", () => PlaylistService.SortTracks(pl, "title-asc")),
            ContextMenuItem.Cmd("Formata Göre Sırala", () => PlaylistService.SortTracks(pl, "format")),
            ContextMenuItem.Cmd("Puana Göre Sırala (★5→★1)", () => { PlaylistService.SortTracks(pl, "rating"); ShowToast("Puana göre sıralandı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("En Çok Dinlenenler Üstte", () => { PlaylistService.SortTracks(pl, "plays"); ShowToast("Çalma sayısına göre sıralandı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("Süreye Göre (Kısa→Uzun)", () => { PlaylistService.SortTracks(pl, "duration-asc"); ShowToast("Kısadan uzuna sıralandı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("Süreye Göre (Uzun→Kısa)", () => { PlaylistService.SortTracks(pl, "duration"); ShowToast("Uzundan kısaya sıralandı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("En Yeni Dosyalar Üstte (Tarih)", () => { PlaylistService.SortTracks(pl, "date-desc"); ShowToast("Dosya tarihine göre sıralandı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("Dosya Boyutuna Göre (Büyük→Küçük)", () => { PlaylistService.SortTracks(pl, "size-desc"); ShowToast("Dosya boyutuna göre sıralandı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("Listeyi Kalıcı Karıştır", () => { PlaylistService.SortTracks(pl, "shuffle"); ShowToast("Liste karıştırıldı"); }),
            ContextMenuItem.Cmd("Sırayı Tersine Çevir", () => { PlaylistService.SortTracks(pl, "reverse"); ShowToast("Liste sırası tersine çevrildi (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("Yinelenenleri Temizle", () => { int n = PlaylistService.RemoveDuplicates(pl); ShowToast(n > 0 ? $"{n} yinelenen kaldırıldı" : "Yinelenen yok"); }),
            ContextMenuItem.Cmd("Dosya Adından Sanatçı - Başlık Ayrıştır", () => { int c = PlaylistService.ParseArtistsFromFilenames(pl); ShowToast(c > 0 ? $"{c} parçada Sanatçı & Başlık ayrıştırıldı (Ctrl+Z)" : "Ayrıştırılacak 'Sanatçı - Başlık' bulunamadı"); }),
            ContextMenuItem.Cmd("Tüm Parçalara #Etiket / Not Ekle...", () => StartBatchEditTrackNotes(pl.Tracks.ToList()), disabled: pl.Tracks.Count == 0),
            ContextMenuItem.CmdAsync("Etiketleri & Süreleri Yenile", () => RefreshPlaylistMetadataAsync(pl), disabled: pl.Tracks.Count == 0),
            ContextMenuItem.CmdAsync("Listedeki Klasörlerden Yeni Müzikleri Tara", () => ScanNewFilesInPlaylistFoldersAsync(pl), disabled: pl.Tracks.Count == 0),
            ContextMenuItem.Cmd("Olası Kopyaları Bul (Benzer Ad)", () => { var d = PlaylistService.CreateProbableDuplicatesPlaylist(pl); if (d is not null) { PlaylistService.SetActivePlaylist(d); ShowToast($"{d.Tracks.Count} olası kopya listelendi"); } else ShowToast("Olası benzer kopya bulunamadı"); }),
            ContextMenuItem.Cmd("Eksik Parçaları Temizle", () => { int r = PlaylistService.RemoveMissingTracks(pl); ShowToast(r > 0 ? $"{r} eksik kaldırıldı" : "Eksik yok"); }),
            ContextMenuItem.Cmd("Çalma Sayaçlarını Sıfırla", () => { int c = PlaylistService.ResetPlaylistPlayCounts(pl); ShowToast(c > 0 ? $"{c} parçanın çalma sayacı sıfırlandı (Ctrl+Z)" : "Sıfırlanacak çalma sayacı yok"); }, disabled: !pl.Tracks.Any(t => t.PlayCount > 0)),
            ..(pl.Tracks.Any(t => t.Rating > 0) ? [ContextMenuItem.Cmd("Tüm Puanları Sıfırla", () => { int c = PlaylistService.ResetPlaylistRatings(pl); ShowToast($"{c} parçanın puanı sıfırlandı (Ctrl+Z)"); })] : Array.Empty<ContextMenuItem>()),
            ..(pl.Tracks.Any(t => !string.IsNullOrWhiteSpace(t.Note)) ? [ContextMenuItem.Cmd("Tüm Notları Temizle", () => { int c = PlaylistService.ClearPlaylistNotes(pl); ShowToast($"{c} parçanın notu temizlendi (Ctrl+Z)"); })] : Array.Empty<ContextMenuItem>()),
            ContextMenuItem.CmdAsync("GUID ile Onar", async () => { var rep = await PlaylistService.RepairPlaylistAsync(pl, BuildRepairSearchRoots()); ShowToast(rep.RepairedCount > 0 ? $"{rep.RepairedCount} parça onarıldı" : "Eksik parça bulunamadı"); }),
            ContextMenuItem.CmdAsync("Başka Klasörde GUID ile Onar...", () => RepairPlaylistInCustomFolderAsync(pl)),
            ContextMenuItem.Cmd(PlaylistService.CanUndo ? $"Geri Al ({PlaylistService.LastUndoLabel})" : "Geri Al", UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo)
        ];

        if (others.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("Başka Playliste Birleştir"));
            foreach (var target in others.Take(5))
            {
                var dst = target;
                items.Add(ContextMenuItem.Cmd($"→ {dst.Name} içine aktar", () =>
                {
                    int added = PlaylistService.CopyAllTracks(pl, dst);
                    ShowToast(added > 0 ? $"{added} parça → {dst.Name}" : "Yeni parça yok");
                }));
            }
            items.Add(ContextMenuItem.Section("Diğer Playlisttekileri Ayıkla"));
            foreach (var exc in others.Take(5))
            {
                var other = exc;
                items.Add(ContextMenuItem.Cmd($"− '{other.Name}' içindekileri çıkar", () =>
                {
                    int removed = PlaylistService.SubtractPlaylist(pl, other);
                    ShowToast(removed > 0 ? $"{removed} ortak parça ayıklandı" : "Ortak parça bulunamadı");
                }));
            }
            items.Add(ContextMenuItem.Section("Ortak Parçalar (Kesişim)"));
            foreach (var cmp in others.Take(4))
            {
                var other = cmp;
                items.Add(ContextMenuItem.Cmd($"∩ '{other.Name}' ile ortaklar", () =>
                {
                    var inter = PlaylistService.IntersectPlaylists(pl, other);
                    if (inter is not null) { PlaylistService.SetActivePlaylist(inter); ShowToast($"'{inter.Name}' ({inter.Tracks.Count} ortak parça)"); }
                    else ShowToast("Ortak parça bulunamadı");
                }));
            }
            items.Add(ContextMenuItem.Section("Fark Listesi (Yeni Liste)"));
            foreach (var cmp in others.Take(4))
            {
                var other = cmp;
                items.Add(ContextMenuItem.Cmd($"∖ '{other.Name}' içinde olmayanlar", () =>
                {
                    var diff = PlaylistService.DifferencePlaylists(pl, other);
                    if (diff is not null) { PlaylistService.SetActivePlaylist(diff); ShowToast($"'{diff.Name}' ({diff.Tracks.Count} parça)"); }
                    else ShowToast("Farklı parça bulunamadı");
                }));
            }
        }

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section("Akıllı Liste & Arşiv"));
        items.Add(ContextMenuItem.Cmd("★4+ Favori Seçkim", () => CreateSmartPlaylistFromMenu("top-rated")));
        items.Add(ContextMenuItem.Cmd("Keygen Koleksiyonu", () => CreateSmartPlaylistFromMenu("keygen")));
        items.Add(ContextMenuItem.Cmd("Retro & Demoscene Seçkisi", () => CreateSmartPlaylistFromMenu("retro")));
        items.Add(ContextMenuItem.Cmd("En Çok Dinlenenler (Top 50)", () => CreateSmartPlaylistFromMenu("most-played")));
        items.Add(ContextMenuItem.Cmd("Hiç Dinlenmemişler", () => CreateSmartPlaylistFromMenu("unplayed")));
        items.Add(ContextMenuItem.Cmd("Puanlanmamışlar", () => CreateSmartPlaylistFromMenu("unrated")));
        items.Add(ContextMenuItem.Cmd("Yer İmli Parçalar (⚑)", () => CreateSmartPlaylistFromMenu("bookmarked")));
        items.Add(ContextMenuItem.Cmd("Not & Etiketli Parçalar (#)", () => CreateSmartPlaylistFromMenu("noted")));
        items.Add(ContextMenuItem.Cmd("Ses Telafili Parçalar (±dB)", () => CreateSmartPlaylistFromMenu("gained")));
        items.Add(ContextMenuItem.Cmd("Uzun Parçalar (4+ dk)", () => CreateSmartPlaylistFromMenu("long")));
        items.Add(ContextMenuItem.Cmd("Kısa Parçalar (< 2 dk)", () => CreateSmartPlaylistFromMenu("short")));
        items.Add(ContextMenuItem.Cmd("Kayıpsız Arşiv (FLAC/WAV)", () => CreateSmartPlaylistFromMenu("lossless")));
        items.Add(ContextMenuItem.Cmd("En Yeni Dosyalar (Son 30)", () => CreateSmartPlaylistFromMenu("recent-files")));
        items.Add(ContextMenuItem.Cmd("Sanatçısız Parçalar", () => CreateSmartPlaylistFromMenu("no-artist")));
        items.Add(ContextMenuItem.Cmd("Yalnızca Tek Listedekiler", () => CreateSmartPlaylistFromMenu("unique-only")));
        items.Add(ContextMenuItem.Cmd("Tüm Eksik Parçalar", () => CreateSmartPlaylistFromMenu("all-missing")));
        items.Add(ContextMenuItem.Cmd("Yüksek Telafililer (≥3 dB)", () => CreateSmartPlaylistFromMenu("high-gain")));
        items.Add(ContextMenuItem.Cmd("Konsol & Chiptune Seçkisi", () => CreateSmartPlaylistFromMenu("console-chip")));
        if (pl.Tracks.Select(t => t.Category).Distinct().Count() >= 2)
        {
            items.Add(ContextMenuItem.Cmd("Kategorilere Göre Alt-Listelere Böl", () =>
            {
                var parts = PlaylistService.SplitPlaylistByCategory(pl);
                if (parts.Count > 0)
                {
                    PlaylistService.SetActivePlaylist(parts[0]);
                    ShowToast($"{parts.Count} kategori alt-listesi oluşturuldu");
                }
            }));
        }
        if (pl.Tracks.Select(t => t.FolderName).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 2)
        {
            items.Add(ContextMenuItem.Cmd("Klasörlere Göre Alt-Listelere Böl", () =>
            {
                var parts = PlaylistService.SplitPlaylistByFolder(pl);
                if (parts.Count > 0)
                {
                    PlaylistService.SetActivePlaylist(parts[0]);
                    ShowToast($"{parts.Count} klasör alt-listesi oluşturuldu");
                }
            }));
        }
        if (pl.Tracks.Count > 50)
        {
            items.Add(ContextMenuItem.Cmd("50'şer Parçalık Bölümlere Ayır", () =>
            {
                var parts = PlaylistService.SplitPlaylistIntoChunks(pl, 50);
                if (parts.Count > 0)
                {
                    PlaylistService.SetActivePlaylist(parts[0]);
                    ShowToast($"{parts.Count} bölüm alt-listesi oluşturuldu");
                }
            }));
        }
        items.Add(ContextMenuItem.Cmd("Çoklu Listedeki Ortak Parçalar", CreateCrossPlaylistDuplicatesFromMenu));
        items.Add(ContextMenuItem.Cmd("Yalnızca Bu Listedeki Özel Parçalar", () =>
        {
            var ex = PlaylistService.CreateExclusiveTracksPlaylist(pl);
            if (ex is not null) { PlaylistService.SetActivePlaylist(ex); ShowToast($"'{ex.Name}' oluşturuldu ({ex.Tracks.Count} parça)"); }
            else ShowToast("Yalnızca bu listede olan parça bulunamadı");
        }, disabled: PlaylistService.Playlists.Count < 2 || pl.Tracks.Count == 0));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section("Playlistleri Sırala"));
        items.Add(ContextMenuItem.Cmd("Kısayol [1–9] Üstte", () => { PlaylistService.SortPlaylists("hotkey"); ShowToast("Playlistler kısayol sırasına dizildi"); }));
        items.Add(ContextMenuItem.Cmd("Playlist Adına Göre (A–Z)", () => { PlaylistService.SortPlaylists("name-asc"); ShowToast("Playlistler A–Z sıralandı"); }));
        items.Add(ContextMenuItem.Cmd("Parça Sayısına Göre", () => { PlaylistService.SortPlaylists("count-desc"); ShowToast("Playlistler parça sayısına göre sıralandı"); }));
        items.Add(ContextMenuItem.Cmd("Toplam Süreye Göre", () => { PlaylistService.SortPlaylists("duration-desc"); ShowToast("Playlistler toplam süreye göre sıralandı"); }));
        items.Add(ContextMenuItem.Cmd("En Çok Dinlenenler Üstte", () => { PlaylistService.SortPlaylists("plays-desc"); ShowToast("En çok dinlenen playlistler üste alındı"); }));
        items.Add(ContextMenuItem.Cmd("En Çok Puanlılar Üstte", () => { PlaylistService.SortPlaylists("rated-desc"); ShowToast("En çok puanlı playlistler üste alındı"); }));
        items.Add(ContextMenuItem.Cmd("Eksik Parçası Olanlar Üstte", () => { PlaylistService.SortPlaylists("missing-desc"); ShowToast("Eksik parçalı playlistler üste alındı"); }));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.CmdAsync(Strings.FindUncategorizedLabel, FindUncategorizedInFolderAsync));
        items.Add(ContextMenuItem.CmdAsync(Strings.BatchStampGuidLabel, BatchStampAllPlaylistsAsync));
        items.Add(ContextMenuItem.Cmd(Strings.BackupWorkspaceLabel, CreateWorkspaceBackupZip));

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.CmdAsync(".mcppl Olarak Dışa Aktar", () => ExportPlaylistMcpplAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync(".m3u8 Olarak Dışa Aktar", () => ExportPlaylistM3u8Async(pl)));
        items.Add(ContextMenuItem.CmdAsync(".pls Olarak Dışa Aktar", () => ExportPlaylistPlsAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync(".dpl (PotPlayer) Olarak Dışa Aktar", () => ExportPlaylistDplAsync(pl)));
        items.Add(ContextMenuItem.Cmd("Metin Listesi Olarak Kopyala", () => { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistAsText(pl)); ShowToast($"'{pl.Name}' panoya kopyalandı"); }));
        items.Add(ContextMenuItem.Cmd("M3U8 Olarak Panoya Kopyala", () => { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistAsM3u8(pl)); ShowToast($"'{pl.Name}' M3U8 olarak panoya kopyalandı"); }));
        items.Add(ContextMenuItem.Cmd("Tüm Parça Yollarını Kopyala", () => CopyTrackPathsToClipboard(pl.Tracks), disabled: pl.Tracks.Count == 0));
        items.Add(ContextMenuItem.Cmd("Markdown Tablosu Olarak Kopyala", () => { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistAsMarkdown(pl)); ShowToast($"'{pl.Name}' Markdown olarak kopyalandı"); }));
        items.Add(ContextMenuItem.CmdAsync("CSV Tablosu Olarak Dışa Aktar (.csv)...", () => ExportPlaylistCsvAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync("HTML Raporu Olarak Dışa Aktar (.html)...", () => ExportPlaylistHtmlAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync("JSON Olarak Dışa Aktar (.json)...", () => ExportPlaylistJsonAsync(pl)));
        if (pl.MissingCount > 0)
            items.Add(ContextMenuItem.CmdAsync($"Eksik Parçaları .txt Raporla ({pl.MissingCount})...", () => ExportMissingReportAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync("Dosyalarla Klasöre Paketle (USB)...", () => ExportPlaylistBundleAsync(pl)));
        items.Add(ContextMenuItem.Cmd("Dosyayı Klasörde Göster", () => WindowHostBridge.OpenInExplorer?.Invoke(pl.FilePath)));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Playlisti Sil", () =>
        {
            if (PlaylistService.DeletePlaylist(pl)) ShowToast($"'{pl.Name}' silindi");
            else ShowToast("En az bir playlist kalmalıdır");
        }, danger: true, disabled: PlaylistService.Playlists.Count <= 1));

        double totalSec = pl.Tracks.Where(t => t.DurationSeconds > 0).Sum(t => t.DurationSeconds);
        string plHdr = totalSec >= 1.0
            ? $"{pl.Name} ({pl.Tracks.Count} · {TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec))})"
            : $"{pl.Name} ({pl.Tracks.Count})";
        OpenContextMenu(e, plHdr, items);
    }

    void OpenCurrentTrackContextMenu(MouseEventArgs e)
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null) { OpenHeaderContextMenu(e); return; }

        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd("Parça Bilgisi & GUID...", () => OpenTrackInspector(cur), "I"),
            ContextMenuItem.Cmd("Başlık / Sanatçı Düzenle...", () => StartEditTrackMetadata(cur)),
            ContextMenuItem.Cmd("Not / #Etiket Düzenle...", () => StartEditTrackNote(cur), "E"),
            ContextMenuItem.Cmd("Bu Saniyeye Yer İmi Ekle", AddCurrentTrackBookmark, "B", disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd("İsimli Yer İmi Ekle...", OpenNamedBookmarkDialog, "Shift+B", disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Hemen Sonraki Çal", () => { AudioEngine.PlayNextInQueue(cur); ShowToast($"Hemen sonraki: {cur.DisplayTitle}"); }),
            ContextMenuItem.Cmd("Kuyruğa Ekle (Sıranın Sonuna)", () => { AudioEngine.EnqueueUpNext(cur); ShowToast($"Kuyruğa eklendi: {cur.DisplayTitle}"); }, "Q"),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Playlist Üyeliği (Tıkla: Ekle / Çıkar)")
        ];
        foreach (var pl in PlaylistService.Playlists)
        {
            var dst = pl;
            bool inPl = PlaylistService.ContainsTrack(dst, cur);
            string? hk = pl.HotkeySlot.HasValue ? $"[{pl.HotkeySlot.Value}]" : null;
            items.Add(ContextMenuItem.Cmd(pl.Name, () => ToggleCurrentTrackInPlaylist(dst), hk, isChecked: inPl));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Parça Adını Kopyala", CopyCurrentTrackTitle));
        items.Add(ContextMenuItem.Cmd("Klasörde Göster", () => WindowHostBridge.OpenInExplorer?.Invoke(cur.FilePath)));
        items.Add(ContextMenuItem.Cmd("Klasördeki Tüm Müzikleri Aktif Listeye Ekle", () => AddTrackFolderToActivePlaylist(cur), disabled: ActivePlaylist is null || string.IsNullOrWhiteSpace(Path.GetDirectoryName(cur.FilePath))));
        items.Add(ContextMenuItem.Cmd("Dosya Yolunu Kopyala", () => { WindowHostBridge.CopyTextToClipboard?.Invoke(cur.FilePath); ShowToast("Yol kopyalandı"); }));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.CmdAsync("Aktif Listeden Kaldır & Sonrakine Geç", RemoveCurrentTrackAndPlayNextAsync, "Ctrl+Del", danger: true, disabled: ActivePlaylist is null));
        OpenContextMenu(e, cur.DisplayTitle, items);
    }

    void OpenSeekContextMenu(MouseEventArgs e)
    {
        var cur = AudioEngine.CurrentTrack;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd("Bu Saniyeye Yer İmi Ekle", AddCurrentTrackBookmark, "B", disabled: cur is null || !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd("İsimli Yer İmi Ekle...", OpenNamedBookmarkDialog, "Shift+B", disabled: cur is null || !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd("A-B Döngüsü (A → B → Temizle)", () => AudioEngine.CycleAbLoop(), disabled: !AudioEngine.CanSeek),
            ContextMenuItem.Cmd("Hızlı 5 sn A-B Döngüsü", () => { AudioEngine.SetQuickAbLoop(5); ShowToast(AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b ? $"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}" : "A-B kurulamadı"); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(1)),
            ContextMenuItem.Cmd("Hızlı 10 sn A-B Döngüsü", () => { AudioEngine.SetQuickAbLoop(10); ShowToast(AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b ? $"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}" : "A-B kurulamadı"); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(1)),
            ContextMenuItem.CmdAsync("A-B Aralığını .wav Klip Kaydet...", () => ExportTrackToWavAsync(cur, AudioEngine.LoopA, AudioEngine.LoopB), disabled: cur is null || AudioEngine.LoopA is null || AudioEngine.LoopB is null),
            ContextMenuItem.Cmd("Başa Sar (00:00)", () => AudioEngine.Seek(TimeSpan.Zero), "0", disabled: !AudioEngine.CanSeek),
            ContextMenuItem.Cmd("%25 Konuma Atla", () => { AudioEngine.SeekNormalized(0.25); ShowToast($"Konum: {TrackItem.FormatTime(AudioEngine.Position)} (%25)"); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd("%50 Ortaya Atla", () => { AudioEngine.SeekNormalized(0.50); ShowToast($"Konum: {TrackItem.FormatTime(AudioEngine.Position)} (%50)"); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd("%75 Konuma Atla", () => { AudioEngine.SeekNormalized(0.75); ShowToast($"Konum: {TrackItem.FormatTime(AudioEngine.Position)} (%75)"); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd("Rastgele Bir Konuma Zıpla (%10–%85)", SeekRandomPosition, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(4))
        ];

        if (AudioEngine.LoopA is not null || AudioEngine.LoopB is not null)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("A-B İnce Ayar"));
            if (AudioEngine.LoopA is not null)
            {
                items.Add(ContextMenuItem.Cmd("A Sınırı -0.5 sn", () => { AudioEngine.NudgeLoopA(-0.5); if (AudioEngine.LoopA is { } a) ShowToast($"A: {TrackItem.FormatTime(a)}"); }));
                items.Add(ContextMenuItem.Cmd("A Sınırı +0.5 sn", () => { AudioEngine.NudgeLoopA(+0.5); if (AudioEngine.LoopA is { } a) ShowToast($"A: {TrackItem.FormatTime(a)}"); }));
            }
            if (AudioEngine.LoopB is not null)
            {
                items.Add(ContextMenuItem.Cmd("B Sınırı -0.5 sn", () => { AudioEngine.NudgeLoopB(-0.5); if (AudioEngine.LoopB is { } b) ShowToast($"B: {TrackItem.FormatTime(b)}"); }));
                items.Add(ContextMenuItem.Cmd("B Sınırı +0.5 sn", () => { AudioEngine.NudgeLoopB(+0.5); if (AudioEngine.LoopB is { } b) ShowToast($"B: {TrackItem.FormatTime(b)}"); }));
                if (AudioEngine.LoopA is not null)
                {
                    items.Add(ContextMenuItem.Cmd("A-B Aralığını Yarıya İndir (÷2)", () => { AudioEngine.ScaleAbLoop(0.5); if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}"); }));
                    items.Add(ContextMenuItem.Cmd("A-B Aralığını İki Katına Çıkar (×2)", () => { AudioEngine.ScaleAbLoop(2.0); if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}"); }));
                    items.Add(ContextMenuItem.Cmd("A-B Penceresini -2 sn Kaydır", () => { AudioEngine.ShiftAbLoop(-2.0); if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}"); }));
                    items.Add(ContextMenuItem.Cmd("A-B Penceresini +2 sn Kaydır", () => { AudioEngine.ShiftAbLoop(+2.0); if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b) ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}"); }));
                    if (cur is not null)
                        items.Add(ContextMenuItem.Cmd("A-B Aralığını Yer İmi Yap (A & B)", () => SaveAbLoopAsBookmarks(cur)));
                }
            }
            items.Add(ContextMenuItem.Cmd("A-B Döngüsünü Temizle", () => { AudioEngine.ClearAbLoop(); ShowToast("A-B döngüsü temizlendi"); }, "\\", danger: true));
        }

        if (cur is { Bookmarks.Count: > 0 })
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("Yer İmlerine Atla"));
            foreach (var bm in cur.Bookmarks.ToList())
            {
                double sec = bm.Seconds;
                string lbl = bm.Label;
                items.Add(ContextMenuItem.Cmd($"▸ {lbl}", () => AudioEngine.Seek(TimeSpan.FromSeconds(sec))));
            }
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("Yer İmi Sil"));
            foreach (var bm in cur.Bookmarks.ToList())
            {
                double sec = bm.Seconds;
                string lbl = bm.Label;
                items.Add(ContextMenuItem.Cmd($"× {lbl} sil", () => { PlaylistService.RemoveTrackBookmark(cur, sec); ShowToast($"Yer imi silindi: {lbl}"); }, danger: true));
            }
        }
        OpenContextMenu(e, "Zaman Çubuğu & Yer İmleri", items);
    }

    void OpenCueBookmarkContextMenu(MouseEventArgs e, TrackItem track, TrackCueBookmark bm)
    {
        double sec = bm.Seconds;
        string lbl = bm.Label;
        var ordered = track.Bookmarks.OrderBy(b => b.Seconds).ToList();
        var nextBm = ordered.FirstOrDefault(b => b.Seconds > sec + 0.3);
        string loopLabel = nextBm is not null
            ? $"Sonraki Yer İmine A–B Kur ({TrackItem.FormatTime(TimeSpan.FromSeconds(sec))} → {TrackItem.FormatTime(TimeSpan.FromSeconds(nextBm.Seconds))})"
            : $"Buradan Sona A–B Kur ({TrackItem.FormatTime(TimeSpan.FromSeconds(sec))} → Son)";

        List<ContextMenuItem> items =
        [
            ContextMenuItem.CmdAsync($"▸ Bu Yer İmine Atla ({TrackItem.FormatTime(TimeSpan.FromSeconds(sec))})", () => PlayTrackAtBookmarkAsync(track, sec, lbl)),
            ContextMenuItem.CmdAsync(loopLabel, () => LoopFromBookmarkToNextAsync(track, bm)),
            ContextMenuItem.Cmd("A Noktası Yap", () =>
            {
                AudioEngine.SetAbPointAt(TimeSpan.FromSeconds(sec));
                ShowToast($"A noktası: {TrackItem.FormatTime(TimeSpan.FromSeconds(sec))}");
            }, disabled: AudioEngine.CurrentTrack is null || !string.Equals(AudioEngine.CurrentTrack.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Adını Düzenle...", () => DialogWindowState.OpenNamedBookmarkDialog(track, sec, lbl)),
            ContextMenuItem.Cmd("Zaman Damgasını Kopyala", () =>
            {
                string ts = TrackItem.FormatTime(TimeSpan.FromSeconds(sec));
                WindowHostBridge.CopyTextToClipboard?.Invoke($"{track.DisplayTitle} @ {ts} — {lbl}");
                ShowToast($"Kopyalandı: {ts}");
            }),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Bu Yer İmini Sil", () =>
            {
                PlaylistService.RemoveTrackBookmark(track, sec);
                ShowToast($"Yer imi silindi: {lbl}");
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
            ShowToast($"A–B döngüsü: {TrackItem.FormatTime(start)} → {TrackItem.FormatTime(end)}");
        }
        else
        {
            ShowToast("A–B aralığı kurulamadı");
        }
    }

    void SaveAbLoopAsBookmarks(TrackItem track)
    {
        if (AudioEngine.LoopA is not { } a || AudioEngine.LoopB is not { } b) return;
        PlaylistService.AddTrackBookmark(track, a.TotalSeconds, $"A-B Başlangıç ({TrackItem.FormatTime(a)})");
        PlaylistService.AddTrackBookmark(track, b.TotalSeconds, $"A-B Bitiş ({TrackItem.FormatTime(b)})");
        ShowToast($"A–B aralığı 2 yer imi olarak kaydedildi ({TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)})");
    }

    void OpenUpNextContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section($"Sıradaki Çal ({AudioEngine.UpNextQueue.Count})")];
        for (int i = 0; i < AudioEngine.UpNextQueue.Count && i < 12; i++)
        {
            int idx = i;
            var t = AudioEngine.UpNextQueue[idx];
            items.Add(ContextMenuItem.CmdAsync($"{idx + 1}. {t.DisplayTitle}", () => AudioEngine.PlayFromUpNextAtAsync(idx), t.FormatBadge));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Kuyruk Yöneticisini Aç...", OpenQueueWindow));
        items.Add(ContextMenuItem.Cmd("Kuyruğu Karıştır", () => { AudioEngine.ShuffleUpNext(); ShowToast("Sıradaki kuyruğu karıştırıldı"); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd("Kuyruğu Tersine Çevir", () => { AudioEngine.ReverseUpNext(); ShowToast("Sıradaki kuyruğu tersine çevrildi"); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd("Puana Göre Sırala (★5→★1)", () => { AudioEngine.SortUpNext("rating"); ShowToast("Kuyruk puana göre sıralandı"); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd("Kısadan Uzuna Sırala", () => { AudioEngine.SortUpNext("duration-asc"); ShowToast("Kuyruk süreye göre sıralandı"); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd("Yinelenenleri Temizle", () => { int rem = AudioEngine.DeduplicateUpNext(); ShowToast(rem > 0 ? $"{rem} yinelenen kuyruktan çıkarıldı" : "Kuyrukta yinelenen yok"); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd("Kuyruktan Yeni Playlist Oluştur", CreatePlaylistFromUpNextQueue, disabled: AudioEngine.UpNextQueue.Count == 0));
        if (ActivePlaylist is { } activePl)
            items.Add(ContextMenuItem.Cmd($"Kuyruğu '{activePl.Name}' İçine Ekle", AddUpNextToActivePlaylist, disabled: AudioEngine.UpNextQueue.Count == 0));
        items.Add(ContextMenuItem.Cmd("Kuyruk Yollarını Kopyala", () => CopyTrackPathsToClipboard(AudioEngine.UpNextQueue.ToList()), disabled: AudioEngine.UpNextQueue.Count == 0));
        items.Add(ContextMenuItem.CmdAsync("Sıradakine Geç", AudioEngine.NextAsync, disabled: AudioEngine.UpNextQueue.Count == 0));
        items.Add(ContextMenuItem.Cmd("Kuyruğu Temizle", () => { AudioEngine.ClearUpNext(); ShowToast("Sıradaki kuyruğu temizlendi"); }, danger: true, disabled: AudioEngine.UpNextQueue.Count == 0));
        OpenContextMenu(e, "Sıradaki Çal Kuyruğu", items);
    }

    static string BuildInspectedFileSummary(TrackItem tr)
    {
        try
        {
            if (File.Exists(tr.FilePath))
            {
                var fi = new FileInfo(tr.FilePath);
                long len = fi.Length;
                string br = tr.DurationSeconds > 1 ? $" · {(int)Math.Round(len * 8.0 / tr.DurationSeconds / 1000.0)} kbps" : string.Empty;
                return $"{FormatFileSize(len)} · {tr.FormattedDuration}{br} · {fi.LastWriteTime:yyyy-MM-dd}";
            }
        }
        catch (Exception ex)
        {
            Log($"BuildInspectedFileSummary failed for '{tr.FilePath}': {ex.Message}", isRun: IsLogEnabled);
        }
        return $"Eksik · {tr.FormattedDuration}";
    }

    void LoadInspectedTrackDetails(TrackItem track)
    {
        InspectedTrack = track;
        InspectedFileSummary = BuildInspectedFileSummary(track);
        InspectedGuidDiag = TrackIdentityService.InspectFileGuidStatus(track.FilePath);
        _inspectedCoverArt = TrackArtService.LoadArt(track.FilePath);
        InspectedCoverDataUri = _inspectedCoverArt?.DataUri;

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
            ShowToast(string.IsNullOrEmpty(SearchQuery) ? "Süzgeç temizlendi" : "Süzgeç: Ses telafili parçalar");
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
        ShowToast(shortGuid.Length > 0 ? $"GUID doğrulandı: ⧇{shortGuid}…" : "GUID damgalanamadı");
    }

    void RefreshInspectedTrackMetadata()
    {
        if (InspectedTrack is not { } tr || !File.Exists(tr.FilePath)) { ShowToast("Dosya diskte bulunamadı"); return; }
        bool updated = PlaylistService.RefreshSingleTrackMetadata(tr);
        InspectedFileSummary = BuildInspectedFileSummary(tr);
        InspectedGuidDiag = TrackIdentityService.InspectFileGuidStatus(tr.FilePath);
        ShowToast(updated ? "Dosya etiketleri ve süre yenilendi" : "Yeni etiket bilgisi bulunamadı");
        StateHasChanged();
    }

    static string FormatPlaylistTooltip(PlaylistDocument pl)
    {
        double totalSec = 0;
        int guidCnt = 0;
        foreach (var t in pl.Tracks)
        {
            if (t.DurationSeconds > 0) totalSec += t.DurationSeconds;
            if (!string.IsNullOrWhiteSpace(t.TrackGuid)) guidCnt++;
        }
        string dur = totalSec >= 1.0 ? $" · {TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec))}" : string.Empty;
        string miss = pl.MissingCount > 0 ? $" · {pl.MissingCount} kayıp" : string.Empty;
        return $"{pl.Name} · {pl.Tracks.Count} parça{dur} · {guidCnt} GUID{miss}";
    }

    void AddCurrentTrackBookmark()
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null || AudioEngine.Duration <= TimeSpan.Zero) return;
        var bm = PlaylistService.AddTrackBookmark(cur, AudioEngine.Position.TotalSeconds);
        ShowToast($"Yer imi eklendi: {bm.Label}");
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
            ShowToast($"Yer imi kaydedildi: {bm.Label}");
        }
        DialogWindowState.CloseCompactDialog();
    }

    async Task PlayTrackAtBookmarkAsync(TrackItem track, double seconds, string label)
    {
        await PlayTrackFromActivePlaylistAsync(track);
        AudioEngine.Seek(TimeSpan.FromSeconds(seconds));
        ShowToast($"Yer imi: {label}");
    }

    void JumpFromLibraryStatsCategory(AudioFormatCategory category)
    {
        if (ActivePlaylist is null || !ActivePlaylist.Tracks.Any(t => t.Category == category))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.Tracks.Count(t => t.Category == category))
                .FirstOrDefault(p => p.Tracks.Any(t => t.Category == category));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        SetCategoryFilter(category);
    }

    void JumpFromLibraryStatsExtension(string extBadge)
    {
        string clean = extBadge.Trim().TrimStart('.');
        if (clean.Length == 0) return;
        if (ActivePlaylist is null || !ActivePlaylist.Tracks.Any(t => string.Equals(t.FormatBadge, clean, StringComparison.OrdinalIgnoreCase)))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.Tracks.Count(t => string.Equals(t.FormatBadge, clean, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(p => p.Tracks.Any(t => string.Equals(t.FormatBadge, clean, StringComparison.OrdinalIgnoreCase)));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        ClearTrackFilters();
        SearchQuery = "fmt:" + clean.ToLowerInvariant();
        ShowToast($"Uzantı süzgeci: .{clean.ToUpperInvariant()}");
    }

    void JumpFromLibraryStatsFolder(string folderName)
    {
        string clean = folderName.Trim();
        if (clean.Length == 0) return;
        if (ActivePlaylist is null || !ActivePlaylist.Tracks.Any(t => string.Equals(t.FolderName, clean, StringComparison.OrdinalIgnoreCase)))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.Tracks.Count(t => string.Equals(t.FolderName, clean, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(p => p.Tracks.Any(t => string.Equals(t.FolderName, clean, StringComparison.OrdinalIgnoreCase)));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        ClearTrackFilters();
        SearchQuery = "folder:" + clean;
        ShowToast($"Klasör süzgeci: {clean}");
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
        ShowToast($"Klasör süzgeci: {fld}");
    }

    void OnInspectorQueueClick(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            AudioEngine.PlayNextInQueue(track);
            ShowToast($"Hemen sonraki: {track.DisplayTitle}");
            return;
        }
        AudioEngine.EnqueueUpNext(track);
        ShowToast($"Kuyruğa eklendi: {track.DisplayTitle}");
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
            int idx = pl.Tracks.FindIndex(t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase)));
            if (idx >= 0)
            {
                PlaylistService.RemoveTrackAt(pl, idx);
                ShowToast($"'{pl.Name}' listesinden çıkarıldı");
            }
        }
        else
        {
            PlaylistService.AddTrack(pl, track);
            ShowToast($"'{pl.Name}' listesine eklendi");
        }
    }

    void CreatePlaylistFromSameFolder(TrackItem track)
    {
        string? dir = Path.GetDirectoryName(track.FilePath);
        if (string.IsNullOrWhiteSpace(dir)) return;
        var source = ActivePlaylist?.Tracks ?? [];
        var matches = source.Where(t => string.Equals(Path.GetDirectoryName(t.FilePath), dir, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) matches.Add(track);
        string plName = string.IsNullOrWhiteSpace(track.FolderName) ? "Klasör Seçkisi" : track.FolderName;
        var created = PlaylistService.CreatePlaylist(plName);
        int added = PlaylistService.AddTracks(created, matches);
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' oluşturuldu ({added} parça)");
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
            ContextMenuItem.Cmd("Yorum / Sample Mesajını Kopyala", () =>
            {
                if (!string.IsNullOrWhiteSpace(copyText))
                {
                    WindowHostBridge.CopyTextToClipboard?.Invoke(copyText);
                    ShowToast("Tracker mesajı kopyalandı");
                }
            }, disabled: string.IsNullOrWhiteSpace(copyText)),
            ContextMenuItem.Cmd("Pattern Matrisini ASCII Kopyala", () => CopyTrackerPatternAscii(LiveTracker), disabled: LiveTracker?.VisibleRows is not { Length: > 0 }),
            ContextMenuItem.Cmd("Teknik Özeti Kopyala", () => { if (LiveTracker is { } lt) CopyTrackerTechSummary(lt); }, disabled: LiveTracker is null),
            ContextMenuItem.Cmd("Pattern Başa Sar (ORD 00)", () => { if (AudioEngine.JumpTrackerOrder(0)) { LiveTracker = AudioEngine.GetTrackerSnapshot(); ShowToast("Pattern başa sarıldı: ORD 00"); } }, disabled: LiveTracker is null),
            ContextMenuItem.Cmd("Önceki Pattern (ORD −1)", () => StepTrackerOrder(-1), disabled: LiveTracker is null || LiveTracker.TotalOrders <= 1),
            ContextMenuItem.Cmd("Sonraki Pattern (ORD +1)", () => StepTrackerOrder(+1), disabled: LiveTracker is null || LiveTracker.TotalOrders <= 1),
            ContextMenuItem.Cmd("Örnek Adlarını (Samples) Göster", () => ShowTrackerSamples = !ShowTrackerSamples, isChecked: ShowTrackerSamples, disabled: LiveTracker?.SampleNames is not { Length: > 0 }),
            ContextMenuItem.Cmd("Susturmaları Tersine Çevir (Invert)", InvertTrackerChannelMutes, disabled: LiveTracker is null),
            ContextMenuItem.Cmd("Yalnızca Tek Kanallar (C1, C3…)", () => ApplyTrackerChannelMask("Tek Kanallar", (c, _) => c % 2 == 1), disabled: LiveTracker is null || LiveTracker.ChannelCount < 2),
            ContextMenuItem.Cmd("Yalnızca Çift Kanallar (C2, C4…)", () => ApplyTrackerChannelMask("Çift Kanallar", (c, _) => c % 2 == 0), disabled: LiveTracker is null || LiveTracker.ChannelCount < 2),
            ContextMenuItem.Cmd("Yalnızca İlk Yarı Kanallar", () => ApplyTrackerChannelMask("İlk Yarı Kanallar", (c, n) => c >= n / 2), disabled: LiveTracker is null || LiveTracker.ChannelCount < 2),
            ContextMenuItem.Cmd("Yalnızca İkinci Yarı Kanallar", () => ApplyTrackerChannelMask("İkinci Yarı Kanallar", (c, n) => c < n / 2), disabled: LiveTracker is null || LiveTracker.ChannelCount < 2),
            ContextMenuItem.Cmd("Tüm Kanalları Aç (Unmute)", UnmuteAllTrackerChannels, disabled: LiveTracker is null),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Tracker Tempo"),
            ContextMenuItem.Cmd("0.75x", () => SetTrackerTempo(0.75), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.TempoFactor - 0.75) < 0.05),
            ContextMenuItem.Cmd("1.0x (Normal)", () => SetTrackerTempo(1.0), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.TempoFactor - 1.0) < 0.05),
            ContextMenuItem.Cmd("1.25x", () => SetTrackerTempo(1.25), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.TempoFactor - 1.25) < 0.05),
            ContextMenuItem.Cmd("1.5x", () => SetTrackerTempo(1.5), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.TempoFactor - 1.5) < 0.05),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Tracker Pitch"),
            ContextMenuItem.Cmd("0.75x", () => SetTrackerPitch(0.75), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.PitchFactor - 0.75) < 0.05),
            ContextMenuItem.Cmd("1.0x (Normal)", () => SetTrackerPitch(1.0), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.PitchFactor - 1.0) < 0.05),
            ContextMenuItem.Cmd("1.25x", () => SetTrackerPitch(1.25), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.PitchFactor - 1.25) < 0.05),
            ContextMenuItem.Cmd("1.5x", () => SetTrackerPitch(1.5), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.PitchFactor - 1.5) < 0.05),
            ContextMenuItem.Cmd("Tempo & Pitch Sıfırla (1.0x)", () => { SetTrackerTempo(1.0); SetTrackerPitch(1.0); ShowToast("Tracker Tempo & Pitch: 1.0x"); }),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Örnekleme Filtresi"),
            ContextMenuItem.Cmd("RAW (Amiga / DOS Sert)", () => SetTrackerInterpolation(1), isChecked: AppSettings.TrackerInterpolation.Value == 1),
            ContextMenuItem.Cmd("LIN (Doğrusal)", () => SetTrackerInterpolation(2), isChecked: AppSettings.TrackerInterpolation.Value == 2),
            ContextMenuItem.Cmd("SINC (8-Tap Yumuşak)", () => SetTrackerInterpolation(8), isChecked: AppSettings.TrackerInterpolation.Value == 8),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Her Zaman Üstte Tut", ToggleAlwaysOnTop, isChecked: IsAlwaysOnTop),
            ContextMenuItem.Cmd("Pencereyi Gizle", () => ClosePanelWindow(LayoutService.PanelTracker))
        ];
        OpenContextMenu(e, "Keygen Tracker", items);
    }

    void OpenEqContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd(AudioEngine.Equalizer.Enabled ? "EQ Devre Dışı Bırak" : "EQ Etkinleştir", () =>
            {
                AudioEngine.Equalizer.Bypassed = false;
                AudioEngine.Equalizer.Enabled = !AudioEngine.Equalizer.Enabled;
                AudioEngine.Equalizer.SaveToSettings();
            }, isChecked: AudioEngine.Equalizer.Enabled),
            ContextMenuItem.Cmd("A/B Bypass (Ham Sesle Karşılaştır)", ToggleEqBypass, isChecked: AudioEngine.Equalizer.Bypassed),
            ContextMenuItem.Cmd("Otomatik Headroom (Clipping Önle)", ApplyEqAutoHeadroom),
            ContextMenuItem.Cmd("Eğriyi Yumuşat (×0.5)", () => ScaleEqCurve(0.5f)),
            ContextMenuItem.Cmd("Eğriyi Güçlendir (×1.25)", () => ScaleEqCurve(1.25f)),
            ContextMenuItem.Cmd("Eğriyi Tersine Çevir (±)", InvertEqCurve),
            ContextMenuItem.Cmd("EQ Ayarını Panoya Kopyala", CopyEqToClipboard),
            ContextMenuItem.CmdAsync("Panodan EQ Yapıştır", PasteEqFromClipboardAsync),
            ContextMenuItem.Cmd("Tüm EQ Ayarlarını Sıfırla (Flat / 0 dB / C)", ResetAllEqSettings),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Ön Ayarlar")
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
        items.Add(ContextMenuItem.Section("Stereo Genişlik / Amiga Crossfeed"));
        foreach (var sw in StereoWidthPresets)
        {
            float wVal = sw.Width;
            string lbl = sw.Label;
            items.Add(ContextMenuItem.Cmd(lbl, () => SetStereoWidth(wVal), isChecked: MathF.Abs(AudioEngine.Equalizer.StereoWidth - wVal) < 0.05f));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Pencereyi Gizle", () => ClosePanelWindow(LayoutService.PanelEq)));
        OpenContextMenu(e, "10-Band EQ", items);
    }

    void ApplyEqAutoHeadroom()
    {
        float p = AudioEngine.Equalizer.ApplyAutoHeadroom();
        ShowToast($"Otomatik Headroom: Preamp {p:+0.#;-0.#;0} dB");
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
        ShowToast(factor < 1f ? $"EQ eğrisi yumuşatıldı (×{factor:0.##})" : $"EQ eğrisi güçlendirildi (×{factor:0.##})");
        StateHasChanged();
    }

    void InvertEqCurve()
    {
        AudioEngine.Equalizer.InvertCurve();
        ShowToast("EQ eğrisi tersine çevrildi (±)");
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
        ShowToast("Tracker teknik özeti panoya kopyalandı");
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
        ShowToast($"Pattern matrisi kopyalandı ({rows.Length} satır)");
    }

    void CopyEqToClipboard()
    {
        string text = AudioEngine.Equalizer.ExportToString();
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast("EQ ayarı panoya kopyalandı");
    }

    async Task PasteEqFromClipboardAsync()
    {
        if (WindowHostBridge.ReadClipboardTextAsync is null) return;
        string raw = await WindowHostBridge.ReadClipboardTextAsync();
        if (AudioEngine.Equalizer.TryImportFromString(raw))
        {
            ShowToast("EQ ayarı panodan uygulandı");
            StateHasChanged();
        }
        else
        {
            ShowToast("Panoda geçerli MCP-EQ ayarı bulunamadı");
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
        ShowToast("Tüm EQ, Preamp, Denge ve Genişlik sıfırlandı");
    }
    #endregion
}
