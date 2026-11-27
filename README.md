# MyCoolPlayer

![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square)
![Platform](https://img.shields.io/badge/Platform-Windows%20x64-0078D6?style=flat-square)
![UI](https://img.shields.io/badge/UI-MAUI%20Blazor%20Hybrid-3B82F6?style=flat-square)
![Portable](https://img.shields.io/badge/Distribution-Portable-10B981?style=flat-square)

**MyCoolPlayer**, playlist odaklı, sıfır çerçeveli modüler masaüstü yüzeylerine sahip, evrensel format destekli ve taşınmaya dayanıklı GUID kimlik sistemli Windows müzik oynatıcısıdır.

## Özellikler

- **Evrensel Ses & Retro Format Desteği (Çoklu Otomatik Fallback):**
  - **Keygen Müzikleri:** `.xm`, `.it`, `.s3m`, `.mod`, `.mo3`, `.mtm` (`libopenmpt` — canlı akan 9 satırlık pattern notaları, kanal VU barları ve gömülü ASCII yorumlar)
  - **Kaset & Konsol:** `.spc`, `.sid`, `.ym`, `.nsf`, `.gbs`, `.vgm`, `.ay`, `.sap` (`libgme`, `StSound`, `NostalgicRenderer`)
  - **Egzotik & Demoscene:** `.v2m`, `.fc13`, `.fc14`, `.ahx`, `.hvl`, `.bp`, `.sc68`, `.d00`, `.rad`, `.hsc`, `.amd` (`V2Redux`, `AdPlug`, `SC68`, `HivelyTracker`, `NostalgicRenderer`)
  - **Telsiz / Ultra-Düşük Bitrate:** `.c2` (yerel `libcodec2`), `.amr`, `.awb`, `.3gp`
  - **MIDI / Sentez:** `.mid`, `.midi`, `.kar`, `.rmi` (`MeltySynth` + gömülü `.sf2` SoundFont desteği)
  - **Kayıpsız & Dijital Medya:** `.flac`, `.wav`, `.ogg`, `.opus`, `.mp3`, `.m4a`, `.aac`, `.wma`, `.weba`, `.webm`, `.mp4`, `.mkv`, `.flv`, `.ts`, `.avi`, `.wmv`, `.mp2` (`NVorbis`, `NAudio/MediaFoundation`, anlık `FFmpeg` akışı)
- **Sıfır Çerçeveli Modüler Masaüstü Pencereleri:**
  - Oynatıcı, Playlistler, Parçalar, Keygen Tracker, 10-Band EQ ve Ayarlar kendi çerçevesiz `WS_POPUP` yüzeylerinde açılır; aralarında doğrudan masaüstü görünür.
  - Kenetli kutular Oynatıcı'dan sürüklendiğinde `DeferWindowPos` ile birlikte hareket eder; `Alt + Sürükle` veya alt kutuları çekerek ayırabilir, 8 yönden boyutlandırabilir ve kenarlara manyetik olarak kenetleyebilirsin.
- **Özelleştirilebilir Arayüz & Pencereler Arası Sürükle-Bırak:**
  - Araç çubuğu butonları sürüklenerek sıralanabilir veya başka pencerelere taşınabilir; **`Alt + Sürükle`** ile herhangi bir buton başka bir alana kopyalanabilir.
  - Parçalar listede sürüklenip sıralanabilir veya Parçalar penceresinden Playlistler penceresine sürüklenerek eklenebilir.
  - Parça, playlist, buton, araç çubuğu, görselleştirici, başlık çubuğu, Tracker ve EQ için bağlama özel sağ tuş menüleri.
- **Playlist-Odaklı Akış & Taşınmaya Dayanıklı GUID Kimliği:**
  - Tek tık (`+` / canlı yeşil `✓` üyelik göstergesi) veya `1`–`9` klavye tuşlarıyla anında playliste ekleme/çıkarma.
  - Çoklu parça seçimi (`Ctrl`/`Shift`/`Ctrl+A`, seçimi tersine çevirme, *Seçili N Parçayı Çal*, toplu *Hemen Sonraki Çal*, toplu `#etiket`/not ekleme — playlist geneline de tek tıkla, seçililerden yeni playlist, tekil/çoklu `-14 dBFS` ses ölçümü, `↑ En Üste / ↓ En Alta Taşı`, `Alt+↑`/`Alt+↓` klavye sıralama, `Sırayı Tersine Çevir`, toplam süreli seçim rozeti), `Ctrl+C`/`Ctrl+Shift+C` akıllı ad & yol kopyalama, **`Ctrl+V` Windows panosundan Explorer dosyası/klasörü/dosya yolu yapıştırma**, açılışta son aktif playlisti hatırlama, dosya adından geri alınabilir sanatçı ayrıştırma, kategoriye/klasöre/sanatçıya göre tahribatsız playlist üretme, playlist `Rastgele Çal` (`Shift+Çift Tık`), `Alt+Tık` İstatistikler, `F2` Yeniden Adlandır, `Rastgele 10 Parça Kuyruğa Ekle` & `Etiket/Süre Yenile`, tüm playlistlerde toplu eksik raporu ve Markdown özet tablosu, pencereler arası toplu sürükleme, başka playliste taşıma, 25 adımlı `Ctrl+Z` geri alma, güç kullanıcısı arama operatörleri (`fmt:xm`, `cat:keygen`, `artist:`, `folder:`, `r>=4`, `dur>3m`, `size<200kb`, `age<7d`, `pc>=3`, `bm>=2`, `gain>0`, `has:bm/note/guid/gain/artist`, `missing`, `unplayed`, `-hariç` + oturum içi `Son Aramalar` + arama kutusu `Enter=çal` / `Escape=temizle` + sağ-tık operatör & arama sonucundan yeni playlist menüsü), orta tık & `Shift+Çift Tık` hızlı kuyruk, `Alt+Tık` / `Alt+Enter` Track Inspector, `Shift+Home`/`End` liste uçları & `PageUp`/`PageDown` playlist geçişi, `Ctrl+K` `↑`/`↓`/`Enter` klavye gezintili komut/parça/`#etiket` paleti (satır içi `Q` kuyruk), aranabilir (`Enter=çal`) `Ctrl+H` oturum geçmişi (satır içi `Q` & playlist üretme), `R` / `Shift+R` rastgele keşif, `G` çalan parçaya odaklanma, toplam süreli interaktif **Sıradaki Çal Kuyruk Yöneticisi** (`Q` / `Shift+Q`, satır içi `+` aktif playliste ekleme, Player/Shade hover önizleme & sağ-tık + `⤒` başa al + karıştır + tersine çevir + tekilleştir + tüm listeyi kuyruğa ekle), ★1–5 puanlama (`Ctrl+1..5`, tüm sütunlarda çift yönlü sıralama — `Dosya Boyutu` & `Dosya Tarihi` dahil + sütun başlığı sağ-tık sıralama menüsü + Player/Shade/Tracks/Inspector tıklanabilir süzgeçler), toplam disk boyutlu interaktif Playlist & Kütüphane İstatistik kartları (kategori, uzantı ve en sık 4 klasör çipi), Track Inspector içinde dosya tarihi + başlık `Shift+Tık` teknik özet kopyalama + `‹`/`›`/`←`/`→`/`▶`/`+Q`/`.wav Aktar`/doğrudan `+ Not`/canlı playlist üyelik `+`/`✓` çipleri/klasör süzgeci/interaktif `#etiket`/yer imi & sayaç sıfırlama akışı, isimli zaman damgası yer imleri (`B` / `Shift+B`, `,`/`.` atlama, iğne sağ-tık `Sonraki Yer İmine A–B Kur` + `⚑` rozeti), `↑`/`↓` manuel playlist sıralama ve 10 akıllı/kesişim/fark/kopya inceleme listesi (`Yer İmli ⚑`, `Notlu #`, `Ses Telafili ±dB` ve `Uzun 4+ dk` dahil).
  - Tek karakter ayırıcılı `⧇<guid>⧇` kimliği hem **NTFS ADS** (`:MyCoolPlayerGuid`) hem desteklenen formatların **Comment** alanına yazılır ve `UserData` indeksinde kalıcı tutulur; `0.1 ms` çapraz-playlist ön-onarımı, sol alt `⧇GUID` rozetinden sağ-tıkla tam kopyalama, tekli/özel klasörde/toplu GUID onarımı, toplu GUID damgalama, klasörde listelenmemiş müzik tarama ve `.zip` çalışma alanı yedeği.
  - Parse hatası almaz satır-bazlı JSONL **`.mcppl`** playlist biçimi; `.dpl`, `.m3u8`, `.m3u` ve `.pls` tekil veya klasörden toplu içe aktarma; `.mcppl`, PotPlayer `.dpl`, `.m3u8` (tekil veya tüm listeleri klasöre toplu dışa aktarma), `.pls`, **`.csv`** & **Markdown** tablosu, metin listesi, tekil/çoklu ad & yol kopyalama, seçili parçaları toplu klasöre kopyalama ve dosyalarla USB klasör paketi dışa aktarma.
- **Yüksek Hassasiyetli Görselleştirici & Stüdyo Araçları:**
  - 30/60 FPS Canvas görselleştirici (**10 mod:** Spektrum, Ayna, Osiloskop, Dairesel, Keygen LED, Stereo VU, Stüdyo, gerçek zamanlı **Spektrogram / Waterfall**, stereo Lissajous + korelasyon ölçerli **Faz Skobu / Goniometer** ve ayrı **L/R Çift Stereo Osiloskop** + mod çubuğunda fare tekerleği geçişi + Peak-Hold + fare tekerleği hassasiyet & tek tık sıfırlama) ve 120 dilimli önbellekli **Dalga Formu Seek Bar** (`Shift+Tık` görsel A–B döngüsü & `Alt+Tık` anında `⚑` yer imi, yer imi iğnesi sağ-tık & `A–B ↔ Yer İmi` köprüsü, kalan süre `-mm:ss` geçişli, Shade Modunda da tıklanabilir kalan süre ve parça başlığı kopyalama, tek-tık zaman damgası kopyalama, hızlı 5/10 sn A–B döngüsü, `×2`/`÷2` döngü ölçekleme, `Shift+[`/`]` veya A–B rozetinde fare tekerleği ile `±2 sn` A–B pencere kaydırma, tıklanabilir `A → B` rozeti & `Shift+Tık` `.wav` klip, `±0.5 sn` ince ayar, `0`/`Home` başa sarma, `Shift+Tekerlek` `%1` ses & `±1 sn` ince sarma, ses yüzdesinde `Shift+Tık` `%125` Preamp Boost, `Ctrl+←/→` parça atlama & `Ctrl+↑/↓` `±1%` hassas ses, ses/hız/uyku rozetlerinde fare tekerleği & sağ-tık hazır seviyeler, tüm transport butonlarında bağlamsal sağ-tık menüleri (`next` sıradaki 6 / `prev` son 6 geçmiş / `repeat` / `shuffle`), `Shift+↑/↓` canlı hız, çoklu alt-parçalı dosyalarda doğrudan Subsong seçici & fare tekerleği geçişi ve boşta *"▶ Kaldığın Yerden Devam Et"* rozeti).
  - Kalıcı 10-Band EQ (canlı SVG frekans tepki eğrisi — tek tık `A/B` bypass, çift-tık `Flat`, her bant/Preamp/Denge için tek-tık sıfırlama ve fare tekerleği ince ayarı, sağ-tık dijital clipping önleyici **Otomatik Headroom**, 6 yerleşik + özel kullanıcı ön ayarları `EqPresets.json` + Stereo Denge + Mid/Side Stereo Genişlik / Amiga Crossfeed + tam sağ-tık menüsü), Keygen Tracker doğrudan `ORD` atlama menüsü & fare tekerleği, kanal çift-tık Solo, `TMP`/`PCH` fare tekerleği ince ayarı, not/sample tek-tık kopyalama & örnekleme filtresi menüsü, evrensel 42+ format `-14 dBFS` **Loudness Ölçer** (tekil, seçili & toplu playlist dengeleme → parça başına kalıcı `GainDb`), gömülü & klasör albüm kapağı (Track Inspector + Windows 10/11 **SMTC** medya kartı), WASAPI çıkış cihazı seçici, `0–3 sn` çift akışlı Crossfade, otomatik RMS ses dengeleme, parça sonu sessizlik atlama, `tanh` Soft Limiter, evrensel `.wav` / A–B klip dönüştürücü, canlı MIDI SoundFont (`.sf2`) seçici, 44 px Shade Modu (`Ctrl+K`, format rozeti, `Q:N` sağ-tık & `A-B` tekerlek dahil), yerel Windows sistem tepsisi (Tray + `MinimizeToTray`), görev çubuğu ilerleme çubuğu (`ITaskbarList3`), pencere opaklığı (`70–100%`, başlık çubuğunda `Alt+Tekerlek` canlı ayar), düzen profilleri, tek-tık `UserData` & `AppCache` klasör erişimi, global medya tuşları, tek-örnek IPC, canlı aramalı `.nfo`/`.lrc`/`.txt` yan dosya okuyucu ve 4 kompakt koyu tema (TR/EN).

## Kurulum ve Çalıştırma

Bu sürüm **framework-dependent** taşınabilir (portable) Windows x64 paketidir.

1. Bilgisayarında **[.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)** kurulu olmalıdır.
2. Release paketindeki `MyCoolPlayer-win-x64.zip` arşivini istediğin klasöre çıkar.
3. Kök klasördeki `MyCoolPlayer.exe` dosyasını çalıştır (tüm uygulama dosyaları `AppData\`, ayar ve playlistlerin `UserData\`, önbellek ve loglar `AppCache\` içinde kalır).
4. Müzik dosyalarını veya playlistleri doğrudan herhangi bir pencereye sürükleyip bırakabilir ya da komut satırından parametre olarak verebilirsin.

> The executables are digitally signed. To let Windows verify the signature, run `Install-Certificate.cmd` from `SignatureTrust.zip` once. The programs run without it; only the signature stays unverified.

## Kaynaktan Derleme

```powershell
pwsh -File scripts/Inspect-Architecture.ps1
dotnet build MyCoolPlayer/MyCoolPlayer.csproj -c Release -f net10.0-windows10.0.19041.0
```
