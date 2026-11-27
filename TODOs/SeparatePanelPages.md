# Panel Pencerelerini Ayrı Page Dosyalarına Ayırma

## Mevcut Durum
- Tüm 6 çerçevesiz masaüstü penceresi (`player`, `playlists`, `tracks`, `tracker`, `eq`, `settings`) şu an `PanelPopOutPage` üzerinden kendi bağımsız `BlazorWebView` ve `Routes` örneğiyle (`StartPath = "/panel/{panelId}"`) açılıyor, ancak hepsi tek bir [Home.razor](../MainProject/UI/Pages/Home.razor) (2.039 satır) dosyasına yönleniyor.
- C# kodu 5 `partial` dosyaya bölünmüş durumda; `.razor` şablonu ise hâlâ tek dosyada.

## Hedef Yapı
- Çerçevesiz pencere ortak kabuğunu (8 kenar boyutlandırma tutamaçları, sürükleme başlığı, sağ-tık `CorePopup` menüsü, toast bildirimi, global `mcpDnd` / klavye bağlayıcısı) tek bir ortak `WindowShell` bileşenine (veya `MainLayout` + `StudioPageBase` yapısına) taşı.
- Her pencereyi şablonun `Routes → MainLayout → PageBase → Elements` akışına uygun şekilde kendi `Page` ve `PageCss` eşlikçi dosyasına ayır:
  - `PlayerPage.razor` + `PlayerPageCss.razor` (`/` ve `/panel/player`)
  - `PlaylistsPage.razor` + `PlaylistsPageCss.razor` (`/panel/playlists`)
  - `TracksPage.razor` + `TracksPageCss.razor` (`/panel/tracks`)
  - `TrackerPage.razor` + `TrackerPageCss.razor` (`/panel/tracker`)
  - `EqualizerPage.razor` + `EqualizerPageCss.razor` (`/panel/eq`)
  - `SettingsPage.razor` + `SettingsPageCss.razor` (`/panel/settings`)
- Paylaşılan buton aksiyon dağıtıcısını (`ExecuteActionAsync`) ve ortak diyalog/modal akışlarını uygun bir ortak UI servisi veya bileşeni üzerinden bağla.
- `NavigationData.cs` ve `Inspect-Architecture.ps1` kontrollerini yeni sayfa yapısıyla doğrula.
