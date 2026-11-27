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

    List<PaletteEntry> GetFilteredPaletteEntries()
    {
        string q = CommandPaletteQuery.Trim();
        List<PaletteEntry> results = [];

        bool Matches(string a, string b = "") =>
            q.Length == 0 ||
            a.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            b.Contains(q, StringComparison.OrdinalIgnoreCase);

        // Quick commands
        List<PaletteEntry> commands =
        [
            new("KOMUT", "Kompakt Şerit Modu (Shade)", "Oynatıcıyı 44px şeride katla/aç", () => { TogglePlayerShadeMode(); return Task.CompletedTask; }),
            new("KOMUT", Strings.HideToTrayLabel, "Tüm pencereleri sistem tepsisine gizle", () => { WindowHostBridge.HideToTray?.Invoke(); return Task.CompletedTask; }),
            new("KOMUT", "Pencereleri Hizala", "Tüm modülleri düzenli yerleştir", () => { ArrangeWindows(); return Task.CompletedTask; }),
            new("KOMUT", "Tüm Playlistleri GUID ile Onar", "Taşınan dosyaları ⧇ kimliğiyle bul", RepairAllPlaylistsAsync),
            new("KOMUT", "Tüm Playlistlerde Yinelenenleri Temizle", "Her playlistteki yinelenen kayıtları Ctrl+Z güvenliğiyle temizle", () => { DeduplicateAllPlaylists(); return Task.CompletedTask; }),
            new("KOMUT", "Tüm Playlistlerde Eksikleri Temizle", "Diskte bulunamayan kırık kayıtları Ctrl+Z güvenliğiyle temizle", () => { RemoveMissingAllPlaylists(); return Task.CompletedTask; }),
            new("KOMUT", "Kütüphane & Dinleme Özeti", "Toplam parça, GUID kapsamı ve en çok dinlenenler", () => { OpenLibraryOverviewModal(); return Task.CompletedTask; }),
            new("KOMUT", "Tüm Playlistleri Tek Listede Birleştir", "Tüm listeleri bozmadan tekilleştirilmiş birleşik koleksiyon oluştur", () => { MergeAllPlaylistsFromMenu(); return Task.CompletedTask; }),
            new("KOMUT", "Son Çalınanlar Geçmişi (Ctrl+H)", "Oturumda dinlenen son 60 parça", () => { OpenHistoryWindow(); return Task.CompletedTask; }),
            new("KOMUT", "Sıradaki Çal Kuyruk Yöneticisi (Shift+Q)", $"Kuyruktaki {AudioEngine.UpNextQueue.Count} parçayı sırala veya listeye çevir", () => { OpenQueueWindow(); return Task.CompletedTask; }),
            new("KOMUT", "Sıradaki Çal Kuyruğunu Karıştır", "Öncelikli kuyruk sırasını rastgele karıştır", () => { AudioEngine.ShuffleUpNext(); ShowToast(AudioEngine.UpNextQueue.Count >= 2 ? "Sıradaki kuyruğu karıştırıldı" : "Karıştırmak için en az 2 parça gerekli"); return Task.CompletedTask; }),
            new("KOMUT", "Sıradaki Çal Kuyruğunu Tersine Çevir", "Öncelikli kuyruktaki parça sırasını ters çevir", () => { AudioEngine.ReverseUpNext(); ShowToast(AudioEngine.UpNextQueue.Count >= 2 ? "Sıradaki kuyruğu tersine çevrildi" : "Tersine çevirmek için en az 2 parça gerekli"); return Task.CompletedTask; }),
            new("KOMUT", "UserData Klasörünü Aç", "Playlistler, ayarlar, yedekler ve GUID indeksi klasörünü Explorer'da aç", () => { OpenUserDataFolder(); return Task.CompletedTask; }),
            new("KOMUT", "Panodan Dosya / Klasör Yapıştır", "Explorer'dan kopyalanan müzikleri veya dosya yollarını aktif playliste ekle (Ctrl+V)", PastePathsFromClipboardAsync),
            new("KOMUT", "Aktif Playlisti Markdown Tablosu Olarak Kopyala", "Puan, süre ve notlarla Markdown tablosunu panoya al", () => { if (ActivePlaylist is { } ap) { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistAsMarkdown(ap)); ShowToast($"'{ap.Name}' Markdown olarak kopyalandı"); } return Task.CompletedTask; }),
            new("KOMUT", "Aktif Playlisti CSV Olarak Dışa Aktar (.csv)...", "Excel uyumlu UTF-8 CSV dosyası oluştur", () => ActivePlaylist is { } ap ? ExportPlaylistCsvAsync(ap) : Task.CompletedTask),
            new("KOMUT", "Aktif Playlisti HTML Raporu Olarak Dışa Aktar (.html)...", "Aranabilir, tek-dosya koyu stüdyo HTML tablosu oluştur", () => ActivePlaylist is { } ap ? ExportPlaylistHtmlAsync(ap) : Task.CompletedTask),
            new("KOMUT", "Aktif Playlist Sırasını Tersine Çevir", "Parça sırasını ters çevir (Ctrl+Z ile geri alınabilir)", () => { if (ActivePlaylist is { } ap) { PlaylistService.SortTracks(ap, "reverse"); ShowToast($"'{ap.Name}' sırası tersine çevrildi (Ctrl+Z)"); } return Task.CompletedTask; }),
            new("KOMUT", "Aktif Playlisti Puana Göre Sırala (★5→★1)", "Yüksek puanlı parçaları en üste al (Ctrl+Z)", () => { if (ActivePlaylist is { } ap) { PlaylistService.SortTracks(ap, "rating"); ShowToast($"'{ap.Name}' puana göre sıralandı (Ctrl+Z)"); } return Task.CompletedTask; }),
            new("KOMUT", "Aktif Playlisti Süreye Göre Sırala (Kısa→Uzun)", "Kısa parçaları en üste al (Ctrl+Z)", () => { if (ActivePlaylist is { } ap) { PlaylistService.SortTracks(ap, "duration-asc"); ShowToast($"'{ap.Name}' kısadan uzuna sıralandı (Ctrl+Z)"); } return Task.CompletedTask; }),
            new("KOMUT", "Dosya Adından Sanatçı - Başlık Ayrıştır", "Aktif listede 'Sanatçı - Parça' dosya adlarını temizle (Ctrl+Z)", () => { if (ActivePlaylist is { } ap) { int c = PlaylistService.ParseArtistsFromFilenames(ap); ShowToast(c > 0 ? $"{c} parçada Sanatçı & Başlık ayrıştırıldı" : "Ayrıştırılacak parça bulunamadı"); } return Task.CompletedTask; }),
            new("KOMUT", "Aktif Listeyi Kategorilere Göre Böl", "Mevcut listeyi bozmadan kategori alt-listeleri oluştur", () => { if (ActivePlaylist is { } ap) { var p = PlaylistService.SplitPlaylistByCategory(ap); ShowToast(p.Count > 0 ? $"{p.Count} kategori alt-listesi oluşturuldu" : "Bölünecek 2+ kategori yok"); } return Task.CompletedTask; }),
            new("KOMUT", "Aktif Listeyi 50'şer Parçalık Bölümlere Ayır", "Büyük playlisti bozmadan 50'şer parçalık alt-listelere böl", () => { if (ActivePlaylist is { } ap) { var p = PlaylistService.SplitPlaylistIntoChunks(ap, 50); ShowToast(p.Count > 0 ? $"{p.Count} bölüm oluşturuldu" : "Bölmek için 51+ parça gerekli"); } return Task.CompletedTask; }),
            new("KOMUT", "İsimli Yer İmi Ekle (Shift+B)", "Aktif saniyeye özel etiketli yer imi koy", () => { OpenNamedBookmarkDialog(); return Task.CompletedTask; }),
            new("KOMUT", "Parça Bilgisi & GUID İncele (I)", "Kapak, puan, ses telafisi ve ⧇GUID durumu", () => { if ((SelectedTrack ?? AudioEngine.CurrentTrack) is { } ti) OpenTrackInspector(ti); return Task.CompletedTask; }),
            new("KOMUT", "Hızlı 5 sn A-B Döngüsü", "Mevcut saniyeden 5 saniyelik A-B döngüsü kur", () => { AudioEngine.SetQuickAbLoop(5); return Task.CompletedTask; }),
            new("KOMUT", "Hızlı 10 sn A-B Döngüsü", "Mevcut saniyeden 10 saniyelik A-B döngüsü kur", () => { AudioEngine.SetQuickAbLoop(10); return Task.CompletedTask; }),
            new("KOMUT", "Aktif Playlist Ses Seviyesini Dengele (-14 dBFS)", "Tüm parçaların RMS/Tepe sesini ölçüp GainDb uygula", () => AnalyzePlaylistLoudnessFromMenuAsync(ActivePlaylist)),
            new("KOMUT", "Klasördeki Playlistleri Toplu İçe Aktar...", "Klasördeki tüm .dpl / .m3u8 / .pls / .mcppl listelerini aktar", ImportPlaylistsFromFolderAsync),
            new("KOMUT", "Tüm Playlistleri .m3u8 Klasörüne Aktar...", "Tüm playlistleri standart .m3u8 olarak tek klasöre dışa aktar", ExportAllPlaylistsM3u8Async),
            new("KOMUT", "Tüm Playlistleri .mcppl Klasörüne Yedekle...", "Tüm playlistleri GUID, puan, yer imi ve notlarla kayıpsız .mcppl aktar", ExportAllPlaylistsMcpplAsync),
            new("KOMUT", "Stüdyo DIM %25 Aç / Kapat (Shift+M)", AudioEngine.IsDimmed ? "DIM aktif (eski sese dön)" : "Sesi geçici %25 kısık moda al", () => { ToggleDim(); return Task.CompletedTask; }),
            new("KOMUT", "Sonraki EQ Ön Ayarına Geç (Alt+X)", $"Aktif: {AudioEngine.Equalizer.ActivePreset}", () => { CycleEqPreset(1); return Task.CompletedTask; }),
            new("KOMUT", "Oynatma Hızını 1.00x Sıfırla (Backspace)", $"Aktif hız: {AudioEngine.PlaybackSpeed:0.##}x", () => { SetPlaybackSpeed(1.0f); return Task.CompletedTask; }),
            new("KOMUT", "Sonraki Temaya Geç (Alt+T)", $"Aktif tema: {ThemeManager.Current.Name}", () => CycleThemeAsync(1)),
            new("KOMUT", "Bu Parçadan Sonra Durdur (Alt+S)", AudioEngine.StopAfterCurrentTrack ? "Açık (iptal etmek için seç)" : "Parça bitince otomatik durdur", () => { ToggleStopAfterCurrentTrack(); return Task.CompletedTask; }),
            new("KOMUT", "Her Zaman Üstte Aç / Kapat (Alt+A)", IsAlwaysOnTop ? "Açık" : "Kapalı", () => { ToggleAlwaysOnTop(); return Task.CompletedTask; }),
            new("KOMUT", "Pencere Opaklığını Döngüle (Alt+O)", $"Aktif: %{AppSettings.WindowOpacity.Value} (%100 → %90 → %80)", () => { CycleWindowOpacity(); return Task.CompletedTask; }),
            new("KOMUT", "Odak Modu Aç / Kapat (Alt+F)", _focusHiddenPanels is { Count: > 0 } ? $"Aktif ({_focusHiddenPanels.Count} panel gizli)" : "Yalnızca ana çaları bırak, yan panelleri gizle", () => { ToggleFocusMode(); return Task.CompletedTask; }),
            new("KOMUT", "Uyku Zamanlayıcısı Döngüsü (Alt+Z)", AudioEngine.SleepTimerRemaining is { } srem ? $"Aktif: {Math.Ceiling(srem.TotalMinutes):0} dk" : "Kapalı → 15 dk → 30 dk → 60 dk", () => { CycleSleepTimer(); return Task.CompletedTask; }),
            new("KOMUT", "Dalga Formu Seek Bar Aç / Kapat (Alt+V)", AppSettings.ShowSeekWaveform.Value ? "Açık" : "Kapalı", () => { ToggleSeekWaveform(); return Task.CompletedTask; }),
            new("KOMUT", "Görselleştirici Peak-Hold Aç / Kapat (Alt+P)", AppSettings.VisualizerPeakHold.Value ? "Açık" : "Kapalı", ToggleVisualizerPeakHoldAsync),
            new("KOMUT", "Otomatik RMS Ses Dengeleme Aç / Kapat (Alt+N)", AppSettings.AutoNormalizeLoudness.Value ? "Açık (-14 dBFS)" : "Kapalı", () => { ToggleAutoNormalizeLoudness(); return Task.CompletedTask; }),
            new("KOMUT", "Aktif Playlisti JSON Olarak Dışa Aktar (.json)...", "Tüm parça alanlarını (GUID, puan, yer imi, not) JSON olarak kaydet", () => ActivePlaylist is { } ap ? ExportPlaylistJsonAsync(ap) : Task.CompletedTask),
            new("KOMUT", "Rastgele Keşif Çal (R)", "Koleksiyondan rastgele bir parçaya zıpla", PlayRandomDiscoveryAsync),
            new("KOMUT", "Parça İçinde Rastgele Bir Konuma Zıpla", "Çalan parçanın %10–%85 arasında rastgele bir saniyesine atla", () => { SeekRandomPosition(); return Task.CompletedTask; }),
            new("KOMUT", "Aktif Listeden Rastgele 15 Parçalık Mini Liste", "Aktif playlistten rastgele en fazla 15 parçalık yeni seçki oluştur", () => { if (ActivePlaylist is { } ap && PlaylistService.CreateRandomSamplePlaylist(ap, 15) is { } s) { PlaylistService.SetActivePlaylist(s); ShowToast($"'{s.Name}' oluşturuldu ({s.Tracks.Count} parça)"); } return Task.CompletedTask; }),
            new("KOMUT", "Parça Sonu Sessizliği Atla", AppSettings.SkipSilenceEnabled.Value ? "Açık (kapatmak için seç)" : "Kapalı (açmak için seç)", () => { ToggleSkipSilence(); return Task.CompletedTask; }),
            new("KOMUT", Strings.FindUncategorizedLabel, "Hiçbir playlistte olmayan parçaları topla", FindUncategorizedInFolderAsync),
            new("KOMUT", "Çoklu Listedeki Ortak Parçalar", "2+ playlistte birden bulunan parçaları inceleme listesinde topla", () => { CreateCrossPlaylistDuplicatesFromMenu(); return Task.CompletedTask; }),
            new("KOMUT", "Retro & Demoscene Seçkisi", "Tüm Keygen, Konsol, Egzotik ve Codec2 parçalarını topla", () => { CreateSmartPlaylistFromMenu("retro"); return Task.CompletedTask; }),
            new("KOMUT", "Hiç Dinlenmemişler", "Henüz 0 kez çalınan parçaları kürasyon listesinde topla", () => { CreateSmartPlaylistFromMenu("unplayed"); return Task.CompletedTask; }),
            new("KOMUT", "Yer İmli Parçalar (⚑)", "İçinde zaman damgalı yer imi bulunan tüm parçaları topla", () => { CreateSmartPlaylistFromMenu("bookmarked"); return Task.CompletedTask; }),
            new("KOMUT", "Not & Etiketli Parçalar (#)", "Not veya #etiket eklediğin tüm parçaları topla", () => { CreateSmartPlaylistFromMenu("noted"); return Task.CompletedTask; }),
            new("KOMUT", "Ses Telafili Parçalar (±dB)", "Özel veya -14 dBFS ses telafisi uygulanmış parçaları topla", () => { CreateSmartPlaylistFromMenu("gained"); return Task.CompletedTask; }),
            new("KOMUT", "Uzun Parçalar (4+ dk)", "4 dakika ve üzeri uzun parçaları topla", () => { CreateSmartPlaylistFromMenu("long"); return Task.CompletedTask; }),
            new("KOMUT", "Kısa Parçalar (< 2 dk)", "2 dakikadan kısa hızlı parçaları topla", () => { CreateSmartPlaylistFromMenu("short"); return Task.CompletedTask; }),
            new("KOMUT", "Kayıpsız Arşiv (FLAC/WAV)", "Tüm FLAC/WAV/WV/APE kayıpsız parçaları topla", () => { CreateSmartPlaylistFromMenu("lossless"); return Task.CompletedTask; }),
            new("KOMUT", "En Yeni Dosyalar (Son 30)", "Diskteki en yeni 30 müzik dosyasını topla", () => { CreateSmartPlaylistFromMenu("recent-files"); return Task.CompletedTask; }),
            new("KOMUT", "Sanatçısız Parçalar", "Sanatçı etiketi boş olan parçaları düzenleme listesinde topla", () => { CreateSmartPlaylistFromMenu("no-artist"); return Task.CompletedTask; }),
            new("KOMUT", "Yalnızca Tek Listedekiler", "Sadece tek bir playlistte bulunan benzersiz parçaları topla", () => { CreateSmartPlaylistFromMenu("unique-only"); return Task.CompletedTask; }),
            new("KOMUT", "Tüm Eksik Parçalar", "Tüm playlistlerdeki diskte bulunamayan parçaları onarım listesinde topla", () => { CreateSmartPlaylistFromMenu("all-missing"); return Task.CompletedTask; }),
            new("KOMUT", "Yüksek Telafililer (≥3 dB)", "Mutlak ses telafisi 3 dB ve üzeri olan parçaları topla", () => { CreateSmartPlaylistFromMenu("high-gain"); return Task.CompletedTask; }),
            new("KOMUT", "Konsol & Chiptune Seçkisi", "Tüm SPC/NSF/GBS/VGM/SID konsol müziklerini topla", () => { CreateSmartPlaylistFromMenu("console-chip"); return Task.CompletedTask; }),
            new("KOMUT", "Aktif Playlist İstatistik Özetini Kopyala", "Parça, süre, GUID kapsamı, format dağılımı ve top-3 özetini panoya al", () => { if (ActivePlaylist is { } ap) CopyPlaylistStatsSummary(ap); return Task.CompletedTask; }),
            new("KOMUT", "EQ Ayarını Panoya Kopyala", "10-band EQ, Preamp, Denge ve Genişliği MCP-EQ olarak kopyala", () => { CopyEqToClipboard(); return Task.CompletedTask; }),
            new("KOMUT", "Panodan EQ Yapıştır", "Panodaki MCP-EQ:... ayarını canlı uygula", PasteEqFromClipboardAsync),
            new("KOMUT", "EQ Otomatik Headroom (Clipping Önle)", "En yüksek EQ bandına göre Preamp'ı otomatik dengele", () => { ApplyEqAutoHeadroom(); return Task.CompletedTask; }),
            new("KOMUT", "MIDI SoundFont Klasörünü Aç (.sf2)", "Özel .sf2 SoundFont eklemek için klasörü Explorer'da aç", () => { OpenSoundFontsFolder(); return Task.CompletedTask; }),
            new("KOMUT", "Playlistleri Kısayol [1–9] Sırasına Diz", "1–9 kısayol atanmış listeleri en üste al", () => { PlaylistService.SortPlaylists("hotkey"); ShowToast("Playlistler kısayol sırasına dizildi"); return Task.CompletedTask; }),
            new("KOMUT", "Kısayolları [1–9] Sırayla Otomatik Ata", "İlk 9 playliste mevcut sırasıyla [1]–[9] kısayol tuşlarını ata", () => { int n = PlaylistService.AutoAssignHotkeySlots(); ShowToast($"İlk {n} playliste [1–{n}] kısayolları atandı"); return Task.CompletedTask; }),
            new("KOMUT", "Playlistleri A–Z Sırala", "Tüm playlistleri alfabetik sırala", () => { PlaylistService.SortPlaylists("name-asc"); ShowToast("Playlistler A–Z sıralandı"); return Task.CompletedTask; }),
            new("KOMUT", "Playlistleri En Çok Dinlenene Göre Sırala", "Toplam çalma sayısına göre en aktif listeleri üste al", () => { PlaylistService.SortPlaylists("plays-desc"); ShowToast("En çok dinlenen playlistler üste alındı"); return Task.CompletedTask; }),
            new("KOMUT", "Playlistleri Puan Sayısına Göre Sırala", "En çok yıldızlanmış playlistleri üste al", () => { PlaylistService.SortPlaylists("rated-desc"); ShowToast("En çok puanlı playlistler üste alındı"); return Task.CompletedTask; }),
            new("KOMUT", "Parça Sonuna 10 sn Kala Atla (Outro)", "Çalan parçanın bitimine 10 saniye kala zıpla", () => { SeekToOutro(10); return Task.CompletedTask; }),
            new("KOMUT", Strings.BatchStampGuidLabel, "Tüm playlistlerde ⧇ ADS + Comment damgala", BatchStampAllPlaylistsAsync),
            new("KOMUT", "Aktif Playlist Süre & Sanatçı Tara", "Eksik süre ve sanatçı etiketlerini doldur", EnrichActivePlaylistMetadataAsync),
            new("KOMUT", "Listedeki Klasörlerden Yeni Müzikleri Tara", "Aktif playlist klasörlerindeki yeni dosyaları listeye ekle", () => ActivePlaylist is { } ap ? ScanNewFilesInPlaylistFoldersAsync(ap) : Task.CompletedTask),
            new("KOMUT", "Çalan Parçanın Klasörünü Aktif Listeye Ekle", "Çalan veya seçili parçanın klasöründeki tüm müzikleri aktif playliste ekle", () => { AddTrackFolderToActivePlaylist(AudioEngine.CurrentTrack ?? SelectedTrack); return Task.CompletedTask; }),
            new("KOMUT", "Çalan Parçayı Listeden Kaldır & Sonrakine Geç", "Aktif playlistten çıkarıp hemen sonraki parçaya geç (Ctrl+Del / Ctrl+Z)", RemoveCurrentTrackAndPlayNextAsync),
            new("KOMUT", Strings.BackupWorkspaceLabel, "Playlist + GUID + Düzen .zip yedeği", () => { CreateWorkspaceBackupZip(); return Task.CompletedTask; }),
            new("KOMUT", "Keygen Tracker Penceresi", "Aç / Gizle", () => { ToggleWindow(LayoutService.PanelTracker); return Task.CompletedTask; }),
            new("KOMUT", "10-Band Equalizer Penceresi", "Aç / Gizle", () => { ToggleWindow(LayoutService.PanelEq); return Task.CompletedTask; }),
            new("KOMUT", Strings.PanelCultureTitle, $"{Strings.CultureHistoryTitle} · {Strings.CultureCompressionMiracleTitle} · {Strings.LoopPolicyLabel}", () => { ToggleWindow(LayoutService.PanelCulture); return Task.CompletedTask; }),
            new("KOMUT", Strings.PanelChipLabTitle, $"{Strings.ChipLabHardwareTimeMachineTitle} · {Strings.ChipLabChannelMixerTitle} · {Strings.ChipLabTelemetryMatrixTitle}", () => { ToggleWindow(LayoutService.PanelChipLab); return Task.CompletedTask; }),
            new("KOMUT", "Ayarlar Penceresi", "Tema, Dil, GUID, Profiller", () => { ToggleWindow(LayoutService.PanelSettings); return Task.CompletedTask; }),
            new("KOMUT", "Özelleştirme Modu", "Butonları taşı / Alt+Sürükle kopyala", () => { ToggleCustomizeMode(); return Task.CompletedTask; })
        ];
        foreach (var th in AppThemes.All)
        {
            string tn = th.Name;
            commands.Add(new("TEMA", tn, "Tema uygula", () => SelectTheme(tn)));
        }
        foreach (var pr in LayoutService.Config.SavedPresets)
        {
            string pn = pr.Name;
            commands.Add(new("PROFİL", pn, "Düzen profilini yükle", () => { LoadLayoutPreset(pn); return Task.CompletedTask; }));
        }

        // Playlists
        foreach (var pl in PlaylistService.Playlists)
        {
            if (Matches(pl.Name, "playlist"))
            {
                var targetPl = pl;
                results.Add(new("LİSTE", pl.Name, $"{pl.Tracks.Count} parça", () => { PlaylistService.SetActivePlaylist(targetPl); return Task.CompletedTask; }));
            }
        }

        // Library #hashtags
        foreach (var (tag, cnt) in ExtractAllLibraryHashTags())
        {
            if (Matches(tag, "etiket tag #"))
            {
                string capTag = tag;
                results.Add(new("ETİKET", capTag, $"{cnt} parça · tıkla: süz", () => { ClearTrackFilters(); SearchQuery = capTag; ShowToast($"Etiket süzgeci: {capTag}"); return Task.CompletedTask; }));
            }
        }

        // Tracks across playlists (up to 14 matches; supports all smart operators like fmt:, cat:, r>=4, #tag)
        int trackHits = 0;
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in PlaylistService.Playlists)
        {
            foreach (var t in pl.Tracks)
            {
                if (trackHits >= 14) break;
                if (!seen.Add(t.FilePath)) continue;
                if (q.Length == 0 || TrackSearchService.MatchesQuery(t, q))
                {
                    var track = t;
                    var parentPl = pl;
                    string durPart = t.DurationSeconds > 0 ? $" · {t.FormattedDuration}" : string.Empty;
                    string ratePart = t.Rating > 0 ? $" · ★{t.Rating}" : string.Empty;
                    string folderPart = !string.IsNullOrWhiteSpace(t.FolderName) ? $" · {t.FolderName}" : string.Empty;
                    results.Add(new(t.FormatBadge, t.DisplayTitle, $"{pl.Name}{durPart}{ratePart}{folderPart}", () => AudioEngine.PlayFromListAsync(parentPl.Tracks, track), track));
                    trackHits++;
                }
            }
            if (trackHits >= 14) break;
        }

        foreach (var cmd in commands)
        {
            if (Matches(cmd.Title, cmd.Subtitle)) results.Add(cmd);
        }

        return results.Take(24).ToList();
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
            ShowToast("SoundFonts (.sf2) klasörü açıldı");
        }
        catch (Exception ex)
        {
            Log($"SoundFonts klasörü açılamadı: {ex.Message}", isRun: IsLogEnabled);
            ShowToast("SoundFonts klasörü açılamadı");
        }
    }

    void AddSiblingTracksFromFolder(TrackItem track)
    {
        string? dir = Path.GetDirectoryName(track.FilePath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir) || ActivePlaylist is null) return;
        List<TrackItem> siblings = [];
        try
        {
            foreach (string f in Directory.EnumerateFiles(dir))
            {
                if (FormatCatalog.IsSupportedAudioFile(f))
                    siblings.Add(TrackItem.FromFilePath(f));
            }
        }
        catch (Exception ex)
        {
            Log($"AddSiblingTracksFromFolder failed for '{dir}': {ex.Message}", isRun: IsLogEnabled);
            ShowToast($"Klasör okunamadı: {ex.Message}");
            return;
        }
        int added = PlaylistService.AddTracks(ActivePlaylist, siblings);
        if (added > 0) _ = PlaylistService.EnrichPlaylistMetadataAsync(ActivePlaylist);
        ShowToast(added > 0 ? $"Klasörden {added} yeni parça eklendi" : "Bu klasördeki tüm müzikler zaten listede");
    }

    void HandleTrackStartedRecord(TrackItem track)
    {
        PlaylistService.RecordTrackPlayed(track);
        int version = Interlocked.Increment(ref _artExtractVersion);
        string path = track.FilePath;
        _ = Task.Run(() =>
        {
            try
            {
                var art = TrackArtService.ExtractArt(path);
                if (version == Volatile.Read(ref _artExtractVersion))
                    WindowHostBridge.UpdateMediaSessionThumbnail?.Invoke(art?.Bytes);
            }
            catch (Exception ex)
            {
                Log($"Track art extraction failed for '{path}': {ex.Message}", isRun: IsLogEnabled);
            }
        });
    }

    void ToggleGlobalMediaKeys(bool enabled)
    {
        AppSettings.EnableGlobalMediaKeys.Value = enabled;
        ApplicationServices.SaveSettings();
        WindowHostBridge.SetGlobalMediaKeysEnabled?.Invoke(enabled);
        ShowToast(enabled ? "Global medya tuşları etkin" : "Global medya tuşları kapalı");
    }

    void SaveCurrentLayoutPreset()
    {
        string name = string.IsNullOrWhiteSpace(NewPresetName) ? $"Profil {LayoutService.Config.SavedPresets.Count + 1}" : NewPresetName.Trim();
        LayoutService.SaveLayoutPreset(name);
        NewPresetName = string.Empty;
        ShowToast($"Düzen profili kaydedildi: {name}");
    }

    void LoadLayoutPreset(string name)
    {
        if (LayoutService.ApplyLayoutPreset(name))
        {
            WindowHostBridge.ApplySavedLayoutToWindows?.Invoke();
            ShowToast($"Düzen profili yüklendi: {name}");
        }
    }

    void DeleteLayoutPreset(string name)
    {
        if (LayoutService.DeleteLayoutPreset(name))
            ShowToast($"Profil silindi: {name}");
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
        ShowToast($"Tema: {ThemeManager.Current.Name}");
    }

    void ToggleStopAfterCurrentTrack()
    {
        AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack;
        ShowToast(AudioEngine.StopAfterCurrentTrack ? "Bu parçadan sonra durdurulacak" : "Parça sonu durdurma iptal edildi");
    }

    void SelectLanguage(string lang)
    {
        ApplicationServices.ChangeLanguage(lang);
    }

    void HandleDebugKeyDispatched(string code, string key) => _ = HandleGlobalKey(code, key, false, false);

    Task HandleGlobalKeyEventAsync(CoreSurfaceHost.GlobalKeyEvent ev) => HandleGlobalKey(ev.Code, ev.Key, ev.Ctrl, ev.Shift);

    async Task HandleGlobalKey(string code, string key, bool ctrl, bool shift)
    {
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
                ShowToast($"{FilteredTracks.Count} parça seçildi");
                await InvokeAsync(StateHasChanged);
            }
            return;
        }

        if (ctrl && key is "z" or "Z")
        {
            UndoLastPlaylistAction();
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
                    ShowToast(n > 0 ? $"{n} parça → {pl.Name}" : $"Seçili parçalar zaten '{pl.Name}' içinde");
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
            case "F2":
                if (ActivePlaylist is { } plToRename && !LayoutService.IsEphemeralPanel(ActivePanelId))
                    StartRenamePlaylist(plToRename);
                break;
            case "Space":
                if (shift) RestartCurrentTrack();
                else TogglePlayPause();
                break;
            case "Enter":
                if (!LayoutService.IsEphemeralPanel(ActivePanelId) && SelectedTrack is { } selToPlay)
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
                    if (n > 0) ShowToast($"{n} parça kaldırıldı (Ctrl+Z)");
                }
                break;
            case "ArrowRight":
                if (ActivePanelId == LayoutService.PanelInspector) StepInspectedTrack(+1);
                else if (ctrl) await NextTrackAsync();
                else AudioEngine.Seek(AudioEngine.Position + TimeSpan.FromSeconds(shift ? 30 : 5));
                break;
            case "ArrowLeft":
                if (ActivePanelId == LayoutService.PanelInspector) StepInspectedTrack(-1);
                else if (ctrl) await PreviousTrackAsync();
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
                    ShowToast($"Ses: {(int)Math.Round(AudioEngine.Volume * 100)}%");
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
                    ShowToast($"Ses: {(int)Math.Round(AudioEngine.Volume * 100)}%");
                }
                else
                {
                    AudioEngine.Volume -= 0.05f;
                    ApplicationServices.SaveSettings();
                }
                break;
            case "Home":
                if (shift) await SelectEdgeTrackAsync(top: true);
                else if (AudioEngine.CanSeek) { AudioEngine.Seek(TimeSpan.Zero); ShowToast("Başa sarıldı (00:00)"); }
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
            case "AltKeyO":
                CycleWindowOpacity();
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
                    ShowToast("Oynatma hızı: 1.00x");
                }
                break;
            case "Escape":
                HandleEscapeKey();
                break;
            default:
                if (key == "0" && !ctrl) { if (AudioEngine.CanSeek) { AudioEngine.Seek(TimeSpan.Zero); ShowToast("Başa sarıldı (00:00)"); } }
                else if (key is "c" or "C")
                {
                    if (IsWindowOpen(LayoutService.PanelSidecar)) WindowHostBridge.ClosePanelWindow?.Invoke(LayoutService.PanelSidecar);
                    else if (AudioEngine.ActiveSidecar is not null) OpenSidecarWindow();
                    else if (LiveTracker is not null || AudioEngine.GetTrackerSnapshot() is not null) ToggleWindow(LayoutService.PanelTracker);
                    else ShowToast("Bu parça için .lrc / .nfo / Tracker yorumu yok");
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
                    ShowToast($"Görselleştirici: {next.Label()}");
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
                    else await PlayRandomDiscoveryAsync();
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
                    else { ToggleShuffle(); ShowToast(AudioEngine.Shuffle ? "Karıştır: Açık" : "Karıştır: Kapalı"); }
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
                    if (IsWindowOpen(LayoutService.PanelInspector)) CloseTrackInspector();
                    else if ((SelectedTrack ?? AudioEngine.CurrentTrack) is { } tInsp) OpenTrackInspector(tInsp);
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
                        if (AudioEngine.LoopB is { } nb) ShowToast($"B Sınırı: {TrackItem.FormatTime(nb)}");
                    }
                    else
                    {
                        AudioEngine.NudgeLoopA(delta);
                        if (AudioEngine.LoopA is { } na) ShowToast($"A Sınırı: {TrackItem.FormatTime(na)}");
                    }
                }
                else if (key == "[") { AudioEngine.SetLoopAHere(); ShowToast($"Döngü A: {TrackItem.FormatTime(AudioEngine.Position)}"); }
                else if (key == "]") { AudioEngine.SetLoopBHere(); ShowToast($"Döngü B: {TrackItem.FormatTime(AudioEngine.Position)}"); }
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
                else if (key == "\\") { AudioEngine.ClearAbLoop(); ShowToast("A-B döngüsü temizlendi"); }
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
    #endregion
}
