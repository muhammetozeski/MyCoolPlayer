# Tek Sahneli Şeffaf Yüzey, Piksel-Alfa Tıklama ve Sürükleme Mimarisi

`MyCoolPlayer`, çoklu işletim sistemi alt pencereleri (`PanelPopOutPage`) yerine çalışma alanını (`WorkArea`) kaplayan tek bir per-piksel şeffaf WinUI 3 + WebView2 SwapChain sahnesi üzerinde modüler HTML stüdyo pencereleri (`StudioWindow`: `player`, `playlists`, `tracks`, `tracker`, `eq`, `culture`, `chiplab`, `settings` ve geçici araç/diyalog yüzeyleri) çalıştırır.

## Sıfır Windows Çerçevesi ve `(0,0,0,0)` SwapChain Sahnesi (`WindowsHostService`)

- Ana sahne penceresinde `TransparentSystemBackdrop` (`ICompositionSupportsSystemBackdrop`, `Clear(0,0,0,0)`), `CoreWebView2Controller2.DefaultBackgroundColor = (0,0,0,0)`, `SetBorderAndTitleBar(false, false)`, `WS_POPUP | WS_MINIMIZEBOX | WS_SYSMENU`, ekran dışı 1×1 `DwmEnableBlurBehindWindow` alfa bölgesi, `DWMNCRP_DISABLED`, `DWMWCP_DONOTROUND` ve `DWMWA_BORDER_COLOR = DWMWA_COLOR_NONE` uygulanır.
- Win32 alt sınıflaması (`WndSubclassProc`), `WM_NCCALCSIZE`, `WM_NCPAINT`, `WM_NCUAHDRAWCAPTION` ve `WM_NCUAHDRAWFRAME` mesajlarını sıfırlar; `WM_SETTEXT` / `WM_SETICON` sırasında geçici `~WS_VISIBLE` koruması uygulayarak klasik `#BFCDDB` hayalet çerçevesini önler; `WM_ERASEBKGND` içinde `PatBlt(..., BLACKNESS)` ile yeniden boyutlandırma beyaz parlamasını keser.
- `ExtendsContentIntoTitleBar` hem `Microsoft.UI.Xaml.Window` hem `AppWindow.TitleBar` üzerinde `false` tutulur ve MAUI `AppTitleBarContainer` / `AppTitleBar` görselleri çökertilir; böylece içerik `(0, 0)` pikselinde tam hizalı başlar.
- WebView2 önbelleği `WEBVIEW2_USER_DATA_FOLDER = AppCache\WebView2` altında tutulur ve varsayılan tarayıcı sağ tuş menüsü kapatılır (`AreDefaultContextMenusEnabled = false`).

## 100 Hz 4-Bayt GPU Piksel-Alfa Tıklama Geçişi (`PixelHitTestEngine`)

- `PixelHitTestEngine`, `Windows.Graphics.Capture` (`Direct3D11CaptureFramePool.CreateFreeThreaded`) üzerinden pencere yüzeyini yakalar ve tam kareyi CPU'ya kopyalamak yerine imleç koordinatındaki **yalnız 1 pikseli (`4 bayt`)** çift tamponlu (`ping-pong`) staging dokusuyla okur (`D3D11_MAP_FLAG_DO_NOT_WAIT`).
- Tüm stüdyo pencereleri tam opaktır (`Alpha == 255`); pencere opaklığı (`LWA_ALPHA`) ayarı bulunmaz. `Settings.MinimumClickableAlpha` varsayılan olarak `255` değerindedir:
  - `Alpha >= MinimumClickableAlpha` (`255`, gerçek pencere yüzeyi) → `WS_EX_TRANSPARENT` kapalıdır; tıklama ve tekerlek olayları doğrudan ilgili HTML penceresine düşer.
  - `Alpha < MinimumClickableAlpha` (`0` boş sahne veya `1..254` yarı saydam dış gölge pikseli) → `WS_EX_LAYERED | WS_EX_TRANSPARENT` açılır; tıklama doğrudan arkadaki masaüstüne veya diğer uygulamalara geçer.
- Aktif pencere sürükleme, 8-kenar boyutlandırma veya buton/parça sürükleme sırasında `_interactionLocked` devreye girer (`GetAsyncKeyState(VK_LBUTTON)` emniyet kilidiyle birlikte); hızlı fare hareketlerinde pencere takibi kopmaz.
- Sahne penceresi görev çubuğuna küçültüldüğünde (`IsIconic`) veya sistem tepsisine gizlendiğinde (`WindowHostBridge.IsStageVisible == false`), `PixelHitTestEngine` `Direct3D11CaptureFramePool` / `GraphicsCaptureSession` kaynaklarını serbest bırakıp `120 ms` uyku döngüsüne geçer; sahne görünür olduğunda yakalama oturumunu otomatik yeniden kurar.

## Tek DOM Sahnesi, Manyetik Grup Sürükleme ve 8-Yönlü Boyutlandırma (`CoreSurfaceHost` & `StudioWindow`)

- Tüm pencereler aynı Blazor devresinde (`Home.razor` → `<StudioWindow>`) bulunduğundan pencere açma/kapatma `0 ms` DOM ekleme/çıkarma ile gerçekleşir; `Home` (`0 Hz`) hiçbir periyodik telemetri döngüsü çalıştırmaz, gerçek zamanlı döngüler ilgili panellerde (`PlayerPanel`, `TrackerPanel`, `ChipLabPanel`, `CulturePanel`) izole tutulur. Sağ-tık menüleri tekil `<StudioContextMenuHost />` + `StudioContextMenuService` üzerinden yayınlandığından menü açıp kapatmak ilgisiz panelleri yeniden çizmez.
- Yerel Windows sahne entegrasyonu `WindowHostBridge.Host` üzerindeki derleme zamanı `IPlatformStageHost` sözleşmesiyle `WindowsHostService` tarafından uygulanır.
- Her pencere açıldığında `mcpStage` otomatik olarak `z-index` değerini en üste taşır (`bumpWindowZ`).
- `StudioWindow`, başlık ve boyutlandırma tutamaçlarını sarmalar; konum ve boyut değerlerini Blazor `style` ezmesi yaşamadan `data-init-*` ve `data-min-*` öznitelikleriyle `mcpStage`'e devreder. Böylece Oynatıcı başlığına çift tıklandığında 44 px **Kompakt Şerit Modu (Shade Mode)** mevcut `(X, Y, Width)` konumunu sıfırlamadan açılıp kapanır.
- Sürükleme işleminde `setPointerCapture` yalnız `2 px` hareket eşiği aşıldıktan sonra alınır; başlık çift-tık (`ondblclick`) ve orta-tık (`AlwaysOnTop`) olayları kesintisiz çalışır.
- Ana Oynatıcı başlığından (`Alt` basılı değilken) sürüklendiğinde kenar mesafesi `<= 16 px` olan kenetli pencereler BFS ile toplanır ve aynı DOM karesinde birlikte hareket eder; `Alt + Sürükle` Oynatıcıyı gruptan ayırır; ikincil pencereler `14 px` eşik ve `6 px` boşlukla mıknatıslı kenetlenir. Düzen `SchemaVersion = 3` CSS sahne koordinatlarıyla `UserData\LayoutData\LayoutConfig.json` içine kaydedilir.
- Kütüphane İstatistikleri, Playlist İstatistikleri, Geçmiş, Sıradaki Kuyruk, Komut Paleti, Kısayollar ve Kompakt Diyalog yüzeyleri ayrı kendi modüler bileşenleriyle (`LibraryStatsPanel`, `PlaylistStatsPanel`, `HistoryPanel`, `QueuePanel`, `CommandPalettePanel`, `ShortcutsPanel`, `CompactDialogPanel`) aynı `StudioWindow` sahnesini kullanır. Parça denetçisi ve yan dosya görünümleri ayrı 7. pencere açmaz; doğrudan birleşik `CulturePanel` (`PARÇA BİLGİSİ & KÜLTÜR`) sekmelerinde açılır.

## Pencereler Arası Pointer Sürükle-Bırak ve Masaüstü Entegrasyonu

- Araç çubuğu butonu, parça ve playlist sürükleme `CoreSurfaceHost` (`mcpDnd`, `6 px` eşikli pointer takibi + `document.elementsFromPoint`) üzerinden tek sahne içinde senkron yürütülür; `Alt + Sürükle` (veya Özelleştir → Kopyala kipi) herhangi bir butonu başka bir pencerenin araç çubuğuna kopyalar.
- `SingleInstanceService`, kurulum kökü başına Named Pipe IPC (`MyCoolPlayer_IPC_<hash>`) ile ikinci örneğin komut satırı dosyalarını çalışan örneğe aktarır.
- `WindowsShellIntegrationService`, kullanıcının açık isteğiyle `HKCU\Software\Classes` altında yönetici yetkisi gerektirmeden `.mcppl` dosya ilişkilendirmesi ve Explorer sağ-tık *"MyCoolPlayer ile Çal"* girdilerini kaydeder/kaldırır.
- `WindowsHostService`, `ITaskbarList3` görev çubuğu ilerleme çubuğu ve `SetWindowTextW` dinamik pencere başlığı sunar.
- `WindowsTrayService`, `Shell_NotifyIconW` ile sistem tepsisi ikonu, canlı çalan parça ipucu, opsiyonel `MinimizeToTray` gizleme/geri getirme ve yerel Win32 sağ-tık menüsü sağlar.
- `WindowsSmtcService`, `MediaPlayer.SystemMediaTransportControls` üzerinden Windows 10/11 medya kartını (albüm kapağı küçük resmi dahil) ve donanım medya komutlarını sağlar.

## Uygulama İçi Debug API (`DebugApiServer`)

- Yalnız `--debug-api` argümanı veya `MCP_DEBUG_API=1` ile `http://127.0.0.1:47821/` üzerinde açılır.
- Kullanıcının klavye/fare/hoparlörüne dokunmadan `/health`, `/api/progress`, `/windows`, `/load-paths`, `/play`, `/stop`, `/mute`, `/language`, `/bulk/cancel`, `/key`, `/click`, `/eval`, `/panel/open`, `/panel/toggle`, `/panel/move-delta`, `/panel/arrange`, `/drag/simulate`, `/curation/stamp-all`, `/curation/enrich`, `/curation/backup-zip` ve WebView2 içi `/screenshot` uç noktalarını sunar.
