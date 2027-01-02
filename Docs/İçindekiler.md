# MyCoolPlayer Dokümantasyon Fihristi

Bu fihrist, `MyCoolPlayer` projesinin kalıcı mimari ve teknik bilgi giriş noktasıdır. Yeni bir değişikliğe başlamadan önce ilgili konuyu buradan aç.

## Temel Rehberler

- [Dokümantasyon-Neden-Önemli.md](Dokümantasyon-Neden-Önemli.md): Bilginin neden kalıcı belgelere işlendiğini ve bakım ölçütlerini açıklar.
- [Dokümantasyon-Nasıl-Yapılır.md](Dokümantasyon-Nasıl-Yapılır.md): Belge ekleme, doğrulama, konu seçimi ve fihrist güncelleme kurallarını anlatır.

## Mimari ve Başlangıç

- [Vizyon.md](../Vizyon.md): MyCoolPlayer'ın internet müzik kültürü felsefesi, 10 format ailesinin (60+ uzantı) tarihçesi ve teknik incelikleri, matematiksel dalga görselleştirme laboratuvarı ve aşamalı yol haritası için okunur.
- [Architecture.md](Architecture.md): MAUI Blazor Hybrid şablon mimarisi, tema merkezleri (`AppTheme`/`AppThemes`/`AppColors`), `Css.razor` düzeni ve hazır kontrol sözleşmeleri için okunur.
- [Project-Start.md](Project-Start.md): Şablondan üretilen projede isteğe bağlı modül yönetimi ve hedef bazlı derleme kuralları için okunur.

## MyCoolPlayer Çekirdek Alt Sistemleri

- [Ses-Motoru-Ve-Dekoderler.md](Ses-Motoru-Ve-Dekoderler.md): Kalıcı 48 kHz IEEE Float `IWaveProvider` ses hattı, 48 kHz faz-kilitli WSOLA zaman uzatma ve kübik pitch kaydırma (`TimePitchDsp`), yuvarlamasız `float` ses motoru, 10-band EQ, birleşik ana sahne video oynatma + çoklu konumlandırılabilir 13 modlu matematiksel dalga görselleştirici, yetenek tabanlı dekoder sözleşmeleri (`ModernTrackMetadataProbe` dahil), önbellekli albüm kapağı (`StudioCoverArt`), çoklu yan dosya paketi (`TrackSidecarBundle`), sıfır WAV-dump canlı retro motor zinciri ve yerel/yönetilen ikili yükleme kuralları için okunur.
- [Playlist-Ve-Guid-Kimlik-Sistemi.md](Playlist-Ve-Guid-Kimlik-Sistemi.md): `⧇<guid>⧇` NTFS ADS + Comment damgalama politikası, eksik parça onarımı ve parse hatası almaz `.mcppl` biçimi için okunur.
- [Cercevesiz-Pencere-Ve-Surukleme-Mimarisi.md](Cercevesiz-Pencere-Ve-Surukleme-Mimarisi.md): Tek sahneli `(0,0,0,0)` şeffaf WinUI 3 + WebView2 yüzeyi, 100 Hz 4-bayt `PixelHitTestEngine` (`MinimumClickableAlpha = 255`), `StudioWindow` modüler pencereleri, temel element `ActionId`/`SlotId` sözleşmesi, tüm pencere başlıkları (`header:<panelId>`) ve şeritlerde evrensel kopyalama/taşıma + kısıtsız kord kısayolları, başlık `HideToTray` kontrolü ve Debug API için okunur.
