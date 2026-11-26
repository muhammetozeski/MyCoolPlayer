# Playlist ve Taşınmaya Dayanıklı GUID Kimlik Sistemi

`MyCoolPlayer`, sabit bir müzik klasörüne bağlı kalmadan farklı klasörlerden seçilen veya sürüklenen parçalarla playlist oluşturma ve taşınan dosyaları otomatik onarma üzerine kuruludur.

## GUID Kimlik Sözleşmesi (`TrackIdentityService`)

- Her parça için 32 karakterlik küçük harfli hex GUID üretilir ve tek karakterli BMP Unicode ayırıcısı **`⧇` (`U+29C7`)** ile sarılır: `⧇<32-hex-guid>⧇`.
- Öncesinde veya sonrasında başka yorum metinleri bulunsa bile düzenli ifade yalnız iki `⧇` arasındaki GUID'i ayıklar.
- Varsayılan olarak her parça çalındığında veya playliste eklendiğinde damgalanır (Ayarlar penceresinden kapatılabilir):
  - **NTFS ADS (`:MyCoolPlayerGuid`):** Açık dosya koluyla çakışmadan ~0.2 ms içinde yazılır.
  - **Comment Etiketi (`TagLibSharp`):** `.mp3`, `.ogg`, `.opus`, `.flac`, `.m4a`, `.mp4`, `.wma`, `.wav`, `.aiff`, `.mkv` gibi desteklenen formatlarda yalnızca dosya ses akışı tarafından kilitli değilken (playlist eklemede veya parça değişiminde akış kapatıldıktan sonra) yazılır; böylece `0x80070020` paylaşım hatası oluşmaz.
  - Dosya değiştirilme tarihini geri yazmak için ekstra G/Ç maliyeti yapılmaz.
- Tüm GUID kayıtları kalıcı olarak `UserData\IdentityData\TrackIdentityIndex.json` içinde saklanır ve taramalarda silinmez.

## Eksik Parça Onarımı

- Konumda olmayan bir parça oynatıldığında kullanıcıya `CoreModal` ile onarım sorulur; onaylandığında önce diğer playlistlerdeki yaşayan aynı GUID/dosya kayıtlarıyla `~0.1 ms` çapraz-playlist ön-onarımı, ardından `TrackIdentityIndex.json` ve bilinen klasörlerde NTFS ADS + Comment GUID taraması (son çare dosya adı eşleşmesi) yapılır.
- Tek playlist veya tüm playlistler topluca onarılabilir (`PlaylistService.RepairPlaylistAsync` / `RepairAllPlaylistsAsync`), eksik parça özel seçilen başka bir klasörde GUID ile aranabilir (*"Başka Klasörde GUID ile Onar..."*) ve tek tıkla topluca GUID damgalanıp doğrulanabilir (`BatchStampAllPlaylistsAsync`).
- `FindUncategorizedTracksInFolderAsync`, seçilen bir klasördeki mevcut hiçbir playlistte (yol veya GUID ile) yer almayan parçaları ayıklayıp yeni bir kürasyon listesi oluşturur; `CreateProbableDuplicatesPlaylist` ve `CreateCrossPlaylistDuplicatesPlaylist` tahribatsız kopya/ortak inceleme listeleri üretir.
- `CreateWorkspaceBackupZip`, tüm `.mcppl` playlistleri, `TrackIdentityIndex.json`, `LayoutConfig.json`, `EqPresets.json` ve `config.txt` dosyalarını `UserData\Backups\` altında tarihli `.zip` arşivine paketler.

## Parse Hatası Almaz `.mcppl` Biçimi

- Özel playlist dosyaları `UserData\Playlists\*.mcppl` altında UTF-8 JSONL biçiminde saklanır:
  - İlk satır: `#MCPPL/1 {"id":"...","name":"...","hotkey":1}`
  - Sonraki her satır: tek başına geçerli bir JSON nesnesi (`TrackGuid`, `Path`, `RelativePath`, `Title`, `Artist`, `DurationSeconds`, `bm` yer imleri, `pc` çalma sayısı, `rt` ★1–5 puan, `gn` parça ses telafisi dB, `nt` not/etiketler).
- Her satır bağımsız JSON nesnesi olduğu için satıra istenen kadar yeni alan eklense veya parça adında özel karakterler bulunsa bile ayrıştırıcı bozulmaz; bozuk tek bir satır varsa yalnız o satır atlanır.
- Dışa/içe aktarım: `.mcppl`, `.dpl`, `.m3u8`, `.m3u` ve `.pls` tekil veya klasör bazında topluca içe aktarılabilir (`ImportPlaylistsFromFolder`); `.mcppl`, PotPlayer `.dpl`, `.m3u8` (tekil veya tüm listeleri bir klasöre `ExportAllPlaylistsAsM3u8`), `.pls`, biçimli metin listesi, eksik parça `.txt` raporu (`ExportMissingReport`), tekil/çoklu parça adı kopyalama, seçili parçaları toplu klasöre kopyalama ve dosyalarla taşınabilir klasör paketi (`ExportPortableBundleAsync`) olarak dışa aktarılabilir.
- Çoklu seçim (`Ctrl`/`Shift`/`Ctrl+A`, toplam süreli & tıklayınca temizlenen seçim rozeti, toplu `#etiket`/not ekleme, `↑ En Üste / ↓ En Alta Taşı` ve geri alınabilir `Sırayı Tersine Çevir`), güç kullanıcısı arama operatörleri (`fmt:`, `r>=`, `r:`, `★N`, `has:bm`, `has:note`, `has:guid`, `has:gain`, `unplayed`, `-hariç`, akıllı boş-filtre sıfırlama ve süzülen sonuçtan yeni playlist oluşturma), orta tık hızlı kuyruk/ekleme, klavye kürasyonu (`J`/`K`/`Enter`, `Q` / `Shift+Q` Sıradaki Çal Kuyruk Yöneticisi + `ShuffleUpNext` karıştırma, `B` / `Shift+B` İsimli Yer İmi, `,`/`.` yer imi atlama, `S`, `L`, `I`, `E`, `0`/`Home`, `Shift+Sol/Sağ`, `Shift+↑/↓`, kademeli `Escape`), 25 adımlı `Ctrl+Z` geri alma, başka playliste taşıma, tüm playlistlerden kaldırma (`RemoveTrackFromAllPlaylists`), playlist sıralama (`Kısayol 1–9`, `A–Z`, parça sayısı ve `↑`/`↓` manuel taşıma), slot sağ-tık doğrudan `1–9` seçici, klonlama, birleştirme, ayıklama, kesişim, bozmadan fark listesi (`DifferencePlaylists`), parçadan/Player'dan tıklanabilir format/uzantı/sanatçı/klasör hızlı süzme & klasör playlisti, pencereler arası senkronize kategori/`#etiket`/arama filtreleri (`PlaylistService.ActiveCategoryFilter` / `TrackSearchQuery`), sütun başlığından `★ Puan` / `▶ Çalma Sayısı` sıralaması, istatistik & kütüphane özetinden tıklanabilir kategori ve uzantı (`.XM`, `.SPC`, vb.) geçişi, tıklanabilir `★`/`±dB`/`⚑`/format (`Shift+Tık`: tam uzantı) rozetleri, Track Inspector içinde `‹`/`›`/`▶`/yıldız/not/çalma sayısı/kopyalama akışı, oturum geçmişinden (`Ctrl+H`) playlist üretme ve akıllı liste üreticileri (`★4+`, `Keygen`, `Retro & Demoscene`, `En Çok Dinlenenler`, `Hiç Dinlenmemişler`, `Puanlanmamışlar`) desteklenir.
