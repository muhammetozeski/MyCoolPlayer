# Çerçevesiz Çoklu Yüzey ve Pointer Sürükleme Mimarisi

`MyCoolPlayer`, tek bir dış Windows kapsayıcı penceresi yerine her modülü (`player`, `playlists`, `tracks`, `tracker`, `eq`, `settings`) sıfır çerçeveli kendi `WS_POPUP` yüzeyinde çalıştırır. Tüm yüzeyler tek süreç ve tek MAUI UI iş parçacığında ortak C# durumunu paylaşır.

## Sıfır Windows Çerçevesi (`WindowsHostService`)

- Her yüzeyde `SetBorderAndTitleBar(false, false)`, `WS_POPUP`, `WM_NCCALCSIZE = 0`, `WM_STYLECHANGING` çerçeve koruması, `DWMWA_NCRENDERING_POLICY = DWMNCRP_DISABLED` ve `DWMWCP_DONOTROUND` uygulanır.
- Sonuç olarak `WindowRect == ClientRect` (`0 px` çerçeve payı) sağlanır; HTML yüzeyi tüm pencere piksellerine sahiptir.
- İkincil yüzeyler `GWLP_HWNDPARENT` ile ana Oynatıcı penceresine bağlanır ve `IsShownInSwitchers = false` ayarlanır; görev çubuğunda tek uygulama görünür ve pencereler birlikte öne gelir.
- WebView2 önbelleği `WEBVIEW2_USER_DATA_FOLDER = AppCache\WebView2` altında tutulur ve varsayılan tarayıcı sağ tuş menüsü kapatılır (`AreDefaultContextMenusEnabled = false`).

## Manyetik Grup Sürükleme ve 8-Yönlü Boyutlandırma

- Taşıma ve 8-yönlü kenar/köşe boyutlandırma, Windows'un modal taşıma döngüsüne girmeden `GetCursorPos` + `DispatcherQueueTimer` (8 ms) fark hesabıyla çalışır.
- Ana Oynatıcı başlığından (`Alt` basılı değilken) sürüklendiğinde kenar mesafesi `<= 16 px` olan tüm kenetli yüzeyler BFS ile toplanır ve `BeginDeferWindowPos` / `DeferWindowPos` / `EndDeferWindowPos` ile tek karede birlikte hareket eder.
- `Alt + Sürükle` ile Oynatıcı tek başına ayrılır; ikincil yüzeyler kendi başlıklarından çekilerek mıknatıstan koparılıp başka kenarlara `14 px` eşikle (`6 px` boşlukla) kenetlenebilir.
- Oynatıcı başlığına çift tıklandığında 44 px tek satırlık **Kompakt Şerit Modu (Shade Mode)** açılıp kapatılır; `LayoutService.SaveLayoutPreset` ile pencere + araç çubuğu profilleri kaydedilip yüklenebilir.
- `SingleInstanceService`, taşınabilir kurulum kökü başına Named Pipe IPC (`MyCoolPlayer_IPC_<hash>`) ile ikinci örneğin komut satırı dosyalarını çalışan örneğe aktarır.
- `WindowsShellIntegrationService`, kullanıcının açık isteğiyle `HKCU\Software\Classes` altında yönetici yetkisi gerektirmeden `.mcppl` dosya ilişkilendirmesi ve Explorer sağ-tık *"MyCoolPlayer ile Çal"* girdilerini kaydeder/kaldırır.
- `WindowsHostService`, yerel Windows entegrasyonu olarak `ITaskbarList3` görev çubuğu ilerleme çubuğu (yeşil çalıyor / kehribar duraklatıldı), `SetWindowTextW` dinamik pencere başlığı ve `WS_EX_LAYERED` (`SetLayeredWindowAttributes`, %70–%100) pencere opaklığı sunar.
- `WindowsTrayService`, `Shell_NotifyIconW` ile harici paket olmadan sistem tepsisi (Tray) ikonu, canlı çalan parça ipucu, opsiyonel `MinimizeToTray` gizleme/geri getirme ve yerel Win32 sağ-tık mini menüsü (Oynat/Duraklat, Sonraki, Önceki, Durdur, Göster/Gizle, Çıkış) sağlar; kapanışta `NIM_DELETE` ve `DestroyIcon` çağrılır.
- `WindowsSmtcService`, paketlenmemiş WinUI 3 masaüstü uygulaması için sessiz ve kaynaksız `MediaPlayer.SystemMediaTransportControls` üzerinden Windows 10/11 Hızlı Ayarlar / Ses OSD / Kilit Ekranı medya kartını (albüm kapağı küçük resmi dahil) ve donanım medya komutlarını sağlar.

## Pencereler Arası Pointer Sürükle-Bırak ve Şablon Birleştirme

- WebView2'de `<button>` elemanları ve WinUI `AllowDrop` ile HTML5 native drag çakıştığı için buton/parça/playlist sürükleme `Visualizer.js` (`6 px` eşikli `pointerdown/pointermove`) + `WindowsHostService` (`GetCursorPos` + `GetDpiForWindow` + hedef yüzeyde `elementFromPoint`) üzerinden yürütülür.
- `Alt + Sürükle` (veya Özelleştir → Kopyala kipi) herhangi bir butonu aynı veya başka bir pencerenin araç çubuğuna kopyalar; düzen `UserData\LayoutData\LayoutConfig.json` içine kaydedilir.
- Tüm düğmeler, metin alanları, diyaloglar ve sağ tuş menüleri şablonun `CoreButton`, `CoreInput`, `CoreModal` ve `CorePopup` (`PopupPoint`) bileşenlerini kullanır.

## Uygulama İçi Debug API (`DebugApiServer`)

- Yalnız `--debug-api` argümanı veya `MCP_DEBUG_API=1` ile `http://127.0.0.1:47821/` üzerinde açılır.
- Kullanıcının klavye/fare/hoparlörüne dokunmadan `/health`, `/windows`, `/load-paths`, `/play`, `/stop`, `/mute`, `/key`, `/click`, `/eval`, `/panel/toggle`, `/panel/move-delta`, `/panel/arrange`, `/drag/simulate` ve WebView2 içi `/screenshot` uç noktalarını sunar.
