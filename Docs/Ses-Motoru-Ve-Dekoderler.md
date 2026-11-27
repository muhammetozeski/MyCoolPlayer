# Ses Motoru ve Çoklu Dekoder Mimarisi

`MyCoolPlayer`, `MainProject/Services/Audio` altında kalıcı tek bir 48 kHz stereo 32-bit IEEE Float çıkış hattı (`AudioEngine`) ve format başına çoklu yedekli dekoder zinciri (`AudioDecoderFactory`) çalıştırır.

## Kalıcı Çıkış Hattı ve `IWaveProvider` Tasarımı

- `AudioEngine.MasterMixerPipe`, doğrudan `IWaveProvider` uygular ve dekoderlere her zaman gerçek bir yönetilen `float[]` tamponu verir.
- NAudio'nun `ISampleProvider → SampleToWaveProvider` katmanı `WaveBuffer` birleşim hilesiyle `byte[]` dizisini `float[]` gibi aktardığı için `Array.Copy` çağrılarında `ArrayTypeMismatchException` ve P/Invoke ses bozulması üretir; doğrudan `IWaveProvider` + `Buffer.BlockCopy` bunu kesin olarak önler.
- Çıkış katmanı WASAPI paylaşım modunda (`useEventSync: false, latency: 65`) çalışır; Ayarlar → `Ses, MIDI & GUID` sekmesinden sistemdeki aktif herhangi bir WASAPI çıkış cihazı (`Settings.AudioOutputDeviceId`) seçilebilir ve cihaz başlatılamazsa `WaveOutEvent` yedeğine düşer.
- Her okuma döngüsünde `NaN`/`Infinity` örnekleri sıfırlanır; 10-band biquad EQ (canlı SVG frekans tepki eğrisi — tek tık `A/B` bypass, çift-tık `Flat`, her bant/Preamp/Denge değeri tek tıkla sıfırlanabilir, Preamp değerine veya EQ yüzeyine sağ-tık ile dijital clipping önleyen **`EqualizerDsp.ApplyAutoHeadroom()`**, özel ön ayarlar `UserData\EqPresets.json`) + Preamp (`-6..+6 dB`) + Stereo Denge (`L↔R`) + Mid/Side Stereo Genişlik (`0% Mono` / `50% Amiga Crossfeed` / `100%` / `140% Geniş`, `EqualizerDsp`) ve FFT görselleştirici (`SpectrumAnalyzer`) ses kısma (`IsMuted`) adımından önce beslenir.
- `MasterMixerPipe`, opsiyonel `0–3 sn` çift akışlı **Crossfade**, opsiyonel yumuşak **Otomatik RMS Ses Dengeleme** (`Settings.AutoNormalizeLoudness`), parça başına kalıcı ses telafisi (`TrackItem.GainDb`, `-12..+12 dB`), uyku zamanlayıcısı son 15 sn kuadratik fade-out, opsiyonel parça sonu **Sessizlik Atlama** (`Settings.SkipSilenceEnabled`), `> 0.88f` için `tanh` **Soft Limiter** ve play/seek tıklamasını önleyen `12 ms` anti-pop mikro fade uygular.
- `TrackLoudnessService`, 42+ formatlı dekoder zinciri üzerinden gerçek PCM gated-RMS ve tepe (peak) ölçümü yaparak `-14 dBFS` hedefi ve `-0.5 dBFS` tavanı için ideal `GainDb` önerisi hesaplar; hem Track Inspector (`Ölç`) hem de aktif playlist toplu analizi (`AnalyzePlaylistLoudnessAsync`) ile tek tıkla uygulanır.
- `TrackArtService`, desteklenen ses dosyalarının gömülü `TagLib` kapak görsellerini ve aynı klasördeki yan kapak dosyalarını (`cover`/`folder`/`front`/`album` veya parça adı `.jpg`/`.png`/`.webp`) okuyup Track Inspector ve Windows 10/11 SMTC medya kartına iletir.
- `WaveformPeakService`, çalan parçanın 120 dilimli ses zarfını arka planda hesaplayıp `AppCache\Waveforms\` altında önbellekler; seek bar arkasında çizilir (Görselleştirici sağ-tık menüsünden kapatılabilir; hassasiyet fare tekerleği ile ayarlanıp tek tıkla `1.65x` varsayılana sıfırlanabilir).
- `Visualizer.js` (WebView2 önbellek çakışmasını önlemek için `index.html`'de `?v=` sürüm parametresiyle yüklenir), 30/60 FPS **10 mod** sunar: Spektrum, Ayna, Osiloskop, Dairesel, Keygen LED, Stereo VU, Stüdyo, gerçek zamanlı kayan ısı haritalı **Spektrogram (Waterfall)**, stereo Lissajous + faz korelasyon ölçerli **Faz Skobu (Goniometer)** ve ayrı sol/sağ kanallı **L/R Çift Stereo Osiloskop**.
- `AudioEngine`, `[` / `]` / `\` ile manuel A–B döngüsüne ek olarak tek tık **Hızlı 5/10 sn A–B Döngüsü** (`SetQuickAbLoop`), tıklanabilir `A → B` rozeti (sol tık A'ya sar, `Shift+Tık` `.wav` klip kaydet, sağ tık temizle), `±0.5 sn` A/B sınır ince ayarı (`NudgeLoopA` / `NudgeLoopB`), `×2`/`÷2` stüdyo döngü ölçekleme (`ScaleAbLoop`), `±2 sn` A–B pencere kaydırma (`ShiftAbLoop`, klavyede `Shift+[` / `Shift+]`), `0`/`Home` başa sarma, `Shift+Tekerlek` `%1` ses & `±1 sn` ince sarma, ses kutusunda sağ-tık hızlı seviyeler (`%25..%150`), hız rozetinde fare tekerleği ile adımlama & sağ-tık hazır hız menüsü, uyku zamanlayıcısında sağ-tık `+10 dk` uzatma, sol zaman göstergesinde tek-tık zaman damgası kopyalama (`Shift+Tık`: yer imi), Shade Modunda tıklanabilir kalan süre geçişi, `,`/`.` önceki/sonraki yer imine atlama, `Shift+↑/↓` canlı hız adımlama, çoklu alt-parçalı (`.sid`/`.nsf`/`.gbs`/`.sc68`/`.ay`) dosyalar için doğrudan Subsong açılır seçicisi, boşta iken tek-tık *"▶ Kaldığın Yerden Devam Et"* rozeti, tıklanabilir dekoder rozeti (Keygen → Tracker, diğerleri → EQ) ve `Durdur`/`A–B`/`Oynat`/EQ/Tracker bağlamsal sağ-tık menüleri sunar.
- `AudioExporterService`, 42+ formatlı dekoder zincirinden herhangi bir parçayı veya seçili A–B aralığını 48 kHz 16-bit stereo PCM `.wav` olarak dışa aktarır.
- `PlaybackSpeed` (`0.5x–2.0x`), `1.0x` değerinde doğrudan kopyasız geçiş yapar; diğer hızlarda doğrusal örnekleme uygular.
- `OpenMptStream`, `openmpt_module_ext` `"interactive"` arayüzü üzerinden gerçek kanal **Mute/Solo** (kanal VU çift-tık dahil), **Pattern Atlama (`ORD` ileri/geri ve doğrudan açılır liste `JumpTrackerOrder`)**, bağımsız **Tempo/Pitch (`0.75x–1.5x`)**, canlı **RAW (Amiga/DOS) / LIN / SINC** örnekleme filtresi (`openmpt_module_set_render_param`), renkli FT2/IT pattern hücreleri ve gizli demoscene enstrüman/sample mesajlarını sunar.
- `TrackSidecarService`, çalan parçayla aynı klasördeki eşleşen `.lrc` (senkronize zaman damgalı sözler), `.nfo` (CP437/UTF-8 ASCII sanat) ve `.txt` yan dosyalarını otomatik okur; yan dosya penceresi canlı satır içi arama süzgeci (`SidecarSearchQuery`) destekler.

## Dekoder Zinciri ve Yerel İkililer (`AppData\Decoders`)

| Format Grubu | Birincil Dekoder | Yedek (Fallback) | Not |
| --- | --- | --- | --- |
| `.c2` (Codec2) | `Codec2Stream` (`libcodec2.dll`) | `FfmpegPipeStream` | Yerel Codec2 kütüphanesi |
| `.xm`, `.it`, `.s3m`, `.mod`, `.mo3`, `.mtm` vb. | `OpenMptStream` (`libopenmpt.dll` + 4 yan DLL) | `FfmpegPipeStream` | Canlı 9 satırlık pattern matrisi, kanal VU ve gömülü yorumlar |
| `.spc`, `.nsf`, `.gbs`, `.vgm`, `.ay`, `.sap` vb. | `GmeStream` (`libgme.dll`) | `FfmpegPipeStream` | Konsol çip emülasyonu |
| `.mid`, `.midi`, `.kar`, `.rmi` | `MidiSynthStream` (`MeltySynth` + `TimGM6mb.sf2`) | `FfmpegPipeStream` | Yedek `.sf2` dosyaları `Decoders\SoundFonts` altında |
| `.v2m`, `.ym`, `.sc68`, `.d00`, `.rad`, `.hsc`, `.amd`, `.ahx`, `.hvl`, `.fc13`, `.fc14`, `.bp`, `.sid` | `RetroExternalStream` (`v2dump`, `RenderYm`, `RenderSc68`, `RenderAdPlug`, `hvl2wav`, `NostalgicRenderer`) | `FfmpegPipeStream` | İlk render `AppCache\RetroRenderCache` içinde WAV önbelleklenir; stdout/stderr eşzamanlı okunur |
| `.ogg`, `.oga` | `VorbisStream` (`NVorbis`) | `FfmpegPipeStream` | Süreç başlatmadan doğrudan okuma |
| `.wav`, `.mp3`, `.aiff`, `.m4a`, `.aac`, `.wma`, `.mp4` | `NAudioDirectStream` (`AudioFileReader` / `MediaFoundationReader`) | `FfmpegPipeStream` | Windows Media Foundation dahil |
| `.opus`, `.flac`, `.amr`, `.awb`, `.3gp`, `.weba`, `.webm`, `.mkv`, `.flv`, `.ts`, `.avi`, `.wmv`, `.mp2` | `FfmpegPipeStream` | `NAudioDirectStream` | Ses akışı anında başlar, süre/etiket arka planda okunur |

## Yerel DLL Yükleme Kuralı

- `NativeLibraryLoader` modül başlangıcında `SetDllDirectoryW(AppPaths.DecodersDirectory)` ve `NativeLibrary.SetDllImportResolver` kurar; `libopenmpt.dll` gibi yan DLL bağımlılığı olan kitaplıklar `LoadLibraryExW(..., LOAD_WITH_ALTERED_SEARCH_PATH)` ile yüklenir.
- Scoop shim'leri (`.shim`) `ResolveToolExecutable` ile doğrudan gerçek `.exe` yoluna çözümlenir.
