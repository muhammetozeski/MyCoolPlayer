# MyCoolPlayer — Vizyon, Felsefe ve İnternet Müzik Kültürü Ansiklopedisi

**Yazar Ajanı:** Gemini 4 Neon (Extra High)

> **"Sadece ses çalan bir oynatıcı değil; 1982'den bugüne bilgisayar, konsol, demoscene, keygen, saf matematiksel sentez ve telsiz ses kültürünü teknik hakikatine saygı duyarak yaşatan, öğreten ve görselleştiren canlı bir stüdyo ve dijital müze."**

---

## 1. Felsefe ve Temel İlkeler

1. **İnternet Kültürüne Saygı (Gerçek, Derin ve Özgün):**
   - Her retro müzik formatı, döneminin donanım sınırlarını zekâyla aşan insanların mühendislik eseridir. 3 KB'lık bir `.ahx` dosyasını veya 4 KB'lık bir `.sid` dosyasını sıradan bir `.mp3` gibi çalıp geçmek, o dosyanın arkasındaki tüm hikâyeyi ve teknolojiyi görünmez kılar.
   - Kültürün kendisi zaten başlı başına zengin olduğu için zorlama göndermelere veya sahte nostalji süslerine ihtiyaç duymaz; **gerçek teknik hakikati** bolca ve gururla görünür kılar: sahte nota çizmez, sahte çip verisi uydurmaz; ekranda ne hareket ediyorsa motorun içindeki gerçek nota, gerçek donanım kaydı (register) veya gerçek matematiksel dalga denklemidir.
2. **En Küçük Ortak Paydaya Ezmeme İlkesi:**
   - Tüm motorları körü körüne tek bir düz `read_pcm` veya düz `.wav` dökümüne indirgemek her formatın ruhunu yok eder.
   - Bunun yerine her motor ortak ses hattının üstünde **yetenek tabanlı arayüzler (Capability Interfaces)** sunar: bir format gerçek pattern notasına sahipse Tracker açılır, donanım çip kanallarına sahipse kanal karıştırıcısı açılır, çip seçimi varsa Donanım Zaman Makinesi açılır, gizli ASCII mektup taşıyorsa Demoscene Not Defteri parlar.
3. **Merak Uyandıran ve Öğreten Arayüz:**
   - Kullanıcı formatların teknik detayını önceden bilmek zorunda değildir. Parça çalarken tek tıkla "Bu dosya aslında ne çalıyor?", "Neden 5 KB?", "Hangi çipin hangi kanalı şu an bas vuruyor?", "Bu şekli hangi matematiksel dalga çiziyor?" sorularına canlı yanıt verir.
4. **Gerçek Koleksiyondan Evrensel Kültüre:**
   - Projenin format öncelikleri, yıllar içinde biriktirilmiş gerçek bir retro/demoscene referans arşivine dayanır; bunun üzerine dünya internet ve bilgisayar müzik tarihinin en ikonik niş formatları eklenir. *(MP3, OGG, FLAC, Opus gibi yaygın modern konteynerler zaten desteklenmektedir ve bu vizyon belgesinin odağı dışındadır.)*

---

## 2. Çekirdek Mimari Vizyon

En küçük ortak paydaya indirip hepsini düz bir `read_pcm` borusuna tıkmak bu kültürü öldürür. Mevcut WAV üreten dış EXE sarmalayıcıları da kütüphanelerin içindeki zenginliği gizler; çünkü 19–30 satırlık sarmalayıcılar motorun sunduğu gerçek verileri dışarı vermeden sadece düz `.wav` yazıp kapanır. Yani kültürü öldüren şey motorları birleştirmek değil, **kütüphanelerin sunduğu özel yetenekleri dışarı açmadan düz ses borusuna çevirmektir.**

Oynatıcıdan fazlası dedirten, teknik olarak ulaşabileceğimiz çekirdek kültür özellikleri:

- **Sonsuz döngü politikası:** Keygen/tracker (`.xm`, `.it`, `.mod`) ve oyun çipi (`.nsf`, `.spc`, `.sid`, `.ym`) parçalarının çoğu bilerek başa sarar ve sonsuza kadar çalar. `libopenmpt`, `libgme` ve diğer motorlarda "1 tur çal ve bitir" / "sonsuz çal" / "sonsuz olanlarda X dakika sonra yumuşak fade-out yapıp sıradaki parçaya geç" kuralını gerçekten uygulamak.
- **Demoscene gizli mesajları (`.xm`, `.it`, `.mod`, `.s3m`):** Besteciler notlarını normal yorum alanına değil, 40–50 adet sample/enstrüman adına satır satır yazar (`GREETZ`, grup adı, tarih, ASCII sanat). Bunları okunabilir bir "Demoscene Not Defteri" olarak öne çıkarmak.
- **Gerçek donanım çip kanalları ve Mute/Solo (`.nsf`, `.spc`, `.gbs`, `.vgm`, `.ay`, `.sap`):** NES'te `Square 1, Square 2, Triangle, Noise, DMC`, SNES'te 8 S-DSP kanalı, Game Boy'da `Square 1/2, Wave, Noise`, Sega Genesis'te `FM 1–6 + PSG`… Her çipin kendi gerçek kanallarını adını yazarak gösterip tek tıkla susturabilmek / solo yapabilmek.
- **Commodore 64 SID kültürü (`.sid`):** `6581` (eski, sıcak/kirli analog filtreli çip) ile `8580` (yeni, temiz filtreli çip) ve **PAL (50 Hz) vs NTSC (60 Hz)** canlı geçişi; PSID/RSID başlığından şarkı, besteci ve yıl/grup bilgisi.
- **Amiga saf sentez tracker'ları (`.ahx`, `.hvl` — HivelyTracker):** Hiç ses kaydı (sample) olmadan 3–5 KB içinde saf matematiksel dalga senteziyle müzik üretirler ve kendi gerçek **nota/pattern matrisleri** vardır.
- **Atari ST & Amiga 68000 (`.ym`, `.sc68`):** `.sc68` dosyasının içinde gerçek **Motorola 68000 makine kodu** (replay rutini) çalışır; hangi çipi (`YM2149`, `STE MicroWire`, `Amiga Paula`) ve hangi bestecinin replay motorunu kullandığını, gerçek şarkı/yazar/alt-parça bilgisini doğrudan gösterir.
- **DOS AdLib / OPL2 (`.d00`, `.rad`, `.hsc`, `.amd` — AdPlug):** 9 kanallı FM sentez çipinin gerçek enstrüman isimleri, yazar/açıklama metinleri ve OPL2 kayıt durumu.
- **SNES `.spc` ID666/XID6 kartı:** Oyun adı, parça adı, besteci, dump eden kişi, orijinal fade-out süresi.
- **MIDI & Karaoke (`.mid`, `.kar`):** 16 MIDI kanalında hangi enstrümanın çaldığı, canlı piyano rulosu/kanal aktivitesi ve `.kar` dosyalarındaki gömülü senkronize şarkı sözleri.
- **Canlı çip ve matematiksel dalga görselleştirmesi:** Motorların içindeki gerçek nota, kanal, dalga formülü ve frekans verisiyle her çipe özel canlı **Matematiksel Dalga / Faz Portresi / Piyano Rulosu / Donanım Kanal Ekranı**.

Mimari yol: her şeyi tek bir düz kaba sıkıştırmak yerine, ortak ses hattının üstünde **yetenek tabanlı katmanlar** (`ITrackerStream`, `IChipChannelsStream`, `IChipHardwareOptions`, `ILoopPolicy`, `IRichRetroMetadata`, `IMathWaveTelemetry`) kurmak.

---

## 3. Referans Koleksiyon Dağılımı

MyCoolPlayer'ın başlangıç format öncelikleri, yaklaşık **17.300 dosyadan** ve bunun içinde **3.960+ Keygen / Retro / Demoscene** parçasından oluşan bir referans arşiv esas alınarak belirlenmiştir. Niş/kültürel uzantı ağırlıkları (yaygın MP3/OGG/Opus/M4A/FLAC/WAV hariç):

| Uzantı | Adet | Format / Rol |
| --- | ---: | --- |
| `.xm` | 3.364 | Keygen arşivinin ana gövdesi (FastTracker II) |
| `.3gp` | 305 | Eski mobil / 3GPP kayıtları |
| `.it` | 160 | Impulse Tracker modülleri |
| `.v2m` | 149 | Farbrausch V2 64KB intro synth |
| `.spc` | 82 | Super Nintendo SPC700 çip dökümleri |
| `.s3m` | 61 | Scream Tracker 3 DOS modülleri |
| `.c2` | 53 | Codec2 ultra-düşük bitrate ses akışları |
| `.mid` | 41 | General MIDI dizileri |
| `.ym` | 25 | Atari ST YM2149 PSG kayıtları |
| `.fc14` / `.fc13` | 10 / 2 | Amiga Future Composer sentez modülleri |
| `.mod` | 10 | Klasik Amiga ProTracker modülleri |
| `.sc68` | 9 | Atari ST / Amiga 68000 makine kodu müzikleri |
| `.ahx` | 8 | Amiga saf sentez chiptune |
| `.bp` | 7 | Brian Postma SoundMon cracktro modülleri |
| `.d00` | 6 | EdLib OPL2 FM sentez |
| `.sid` | 4 | Commodore 64 SID 6581/8580 |
| `.mo3` | 4 | Sıkıştırılmış sample'lı tracker modülleri |
| `.rad` | 3 | Reality AdLib Tracker |
| `.sap` | 3 | Atari 8-bit POKEY |
| `.swf` | 3 | 2000'ler Flash kültür dosyaları |
| `.hsc` / `.amd` | 2 / 2 | Erken DOS AdLib FM tracker'ları |
| `.mtm` | 1 | MultiTracker DOS modülü |
| `.nfo` | 1 | DOS CP437 ASCII sanat bilgi belgesi |

---

## 4. Kısa Tarihçe: Çipten Demoscene'e, Keygen'den Bytebeat'e (1982–Günümüz)

1. **1982–1986 · Donanım Çipleri Çağı (Silikonun Sesi):**
   - RAM ve disket kapasitesi kilobaytlarla ölçülüyordu; ses kaydı (WAV/MP3) hayal bile edilemezdi. Müzik, doğrudan anakarttaki özel sentez çiplerine (`C64 SID`, `NES 2A03`, `Atari POKEY`, `Atari ST YM2149`, `ZX Spectrum AY-3-8910`) işlemcinin saniyede 50/60 kez yazdığı frekans ve dalga komutlarıyla üretiliyordu. Besteciler aynı zamanda Assembly programcılarıydı.
2. **1987–1992 · Amiga Paula ve "Tracker" Devrimi:**
   - Commodore Amiga, 4 kanallı donanım PCM ses çipi (`Paula`) ile devrim yaptı. Karsten Obarski 1987'de *Ultimate Soundtracker*'ı yazdı ve dikey akan nota/efekt tablosu (**Tracker**) doğdu. Kısa süre sonra `ProTracker (.mod)` bu kültürü tüm dünyaya yaydı. Aynı dönemde hafızadan daha da tasarruf etmek isteyen Amiga sahnesi `Future Composer (.fc13/.fc14)`, `SoundMon (.bp)` ve `TFMX` gibi saf sentez/makro motorları geliştirdi.
3. **1991–1997 · PC DOS Demoscene, FM Sentez ve Süper-Tracker'lar:**
   - PC tarafında önce AdLib / Sound Blaster'ın Yamaha `OPL2/OPL3` FM çipi (`HSC`, `D00`, `RAD`, `AMD`), ardından Gravis Ultrasound ve 16-bit ses kartları sahneye çıktı. *Future Crew* (`Scream Tracker 3 .s3m`), *Triton* (`FastTracker II .xm`) ve Jeffrey Lim (`Impulse Tracker .it`) tracker sanatını 32–64 kanallı, filtreli, zarflı bir stüdyoya taşıdı. Konsollarda ise SNES `SPC700` ve Mega Drive `YM2612` 16-bit müzik sanatının zirvesini yaşattı.
4. **1996–2008 · Keygen / Cracktro Altın Çağı ve 64 KB Mucizesi:**
   - Warez / Cracktro / Keygen grupları (`CORE`, `AiR`, `FFF`, `EDGE`, `SKiD ROW`, `AT4RE`, `RAiD`…) ufacık pencereciklerinin içine unutulmaz müzikler sığdırmak zorundaydı. Boyut sınırı yüzünden `.xm`, `.it`, `.mo3`, 3 KB'lık `.ahx` ve 2000'lerde *Farbrausch*'ın 64 KB'lık 3D demolara sığdırdığı tam teşekküllü sanal analog synth motoru **V2 (`.v2m`)** keygen kültürünün simgesi haline geldi. Aynı yıllarda `MIDI + SoundFont`, `PlayStation PSF`, `Nokia RTTTL` ve *Newgrounds* Flash döngüleri erken internetin ses haritasını çizdi.
5. **2004–Günümüz · Modern Chiptune Rönesansı, Saf Matematik ve Ultra-Düşük Bitrate:**
   - Eski kısıtlar artık bir zorunluluk değil, bilinçli bir sanat biçimine dönüştü: *Cave Story*'nin `Organya (.org)` ve `PXTone`'u, *FamiTracker*, gerçek Game Boy'da konser veren `LSDj`, 60+ retro çipi tek çatıda birleştiren `Furnace (.fur)`, 2011'de Ville-Matias "viznut" Heikkilä'nın tek satırlık C/bitwise formüllerinden müzik çıkaran **Bytebeat** keşfi ve amatör telsiz dünyasında insan sesini saniyede 450 bite sıkıştıran **Codec2 (`.c2`)**.

---

## 5. Derin Format Ansiklopedisi (10 Büyük Aile, 60+ Uzantı)

Durum etiketleri:
- `[Referans + Çalıyor]` — Referans koleksiyonda yer alıyor ve MyCoolPlayer şu an çalıyor.
- `[Çalıyor — Kültür Derinleşecek]` — Çalıyor ama formatın özel meta/kanal/donanım özellikleri henüz açılmadı.
- `[Vizyon Hedefi]` — İnternet müzik kültürünü tamamlamak için gelecek fazlarda eklenecek formatlar.

---

### AİLE I — Tracker, Keygen & Demoscene Modülleri (Sample + Pattern)

#### 1. `.mod` — ProTracker / NoiseTracker / Soundtracker `[Referans + Çalıyor]`
- **Köken:** 1987–1990 · Karsten Obarski / Amiga Demoscene · **Amiga Paula (4 kanal, 8-bit PCM)**.
- **Tarihçe:** Modern tracker müziğinin doğduğu format. Tüm sahne terimleri (`Pattern`, `Order`, `Sample`, `Arpeggio 0xy`, `Vibrato 4xy`, `Portamento`) buradan çıkar.
- **Teknik İncelikler & Tuhaflıklar:**
  - Sabit **4 kanal** ve donanımsal sert stereo dizilimi: **L – R – R – L** (kulaklıkta aşırı sert duyulur; bu yüzden Amiga Crossfeed çok önemlidir).
  - **Paula LED Donanım Filtresi (`E00` / `E01`):** Amiga 500'ün güç LED'i parlaklığıyla fiziksel olarak bağlı olan 3.3 kHz analog alçak geçiren filtre! Şarkının ortasında komutla açılıp kapanır ve sesi aniden "boğuk/sıcak" yapar.
  - Başlık alanı `M.K.`, `4CHN`, `8CHN`, `FLT4` sihirli baytlarını (1080. ofsette!) taşır. 31 sample adı genelde gizli ASCII mektup/selamlama (`GREETZ`) yazmak için kullanılır.
- **MyCoolPlayer'da Yapılacaklar:** Gerçek Amiga LED Filtre göstergesi & manuel anahtarı, Amiga sert stereo / crossfeed geçişi, 31 sample adından otomatik **Demoscene Not Defteri**, `RAW / Amiga500` örnekleme modu, sonsuz döngü kontrolü.

#### 2. `.s3m` — Scream Tracker 3 `[Referans + Çalıyor]`
- **Köken:** 1993 · Sami "PSI" Tammilehto (*Future Crew*, Finlandiya) · **PC DOS (Sound Blaster + Gravis Ultrasound)**.
- **Tarihçe:** Efsanevi *Second Reality* (1993) demosunun ve 90'lar DOS demoscene'inin bel kemiği.
- **Teknik İncelikler & Tuhaflıklar:**
  - Benzersiz **hibrit mimari:** Aynı dosya içinde hem 16+ dijital PCM sample kanalı **hem de 9 adet AdLib OPL2 FM sentez kanalı** birlikte çalabilir!
  - `SCRM` imzası, ayrı ses (volume) sütunu, `Axx` hız / `Txx` tempo ayrımı, `SBx` pattern içi döngü komutu.
- **MyCoolPlayer'da Yapılacaklar:** PCM ve OPL2 FM kanallarını görsel olarak ayırt eden kanal rozetleri, sample metinlerinden Demoscene Not Defteri, gerçek döngü algılama.

#### 3. `.xm` — FastTracker II (Extended Module) `[Referans + Çalıyor — 3.364 Dosya!]`
- **Köken:** 1994 · Fredrik "Mr.H" Huss & Magnus "Vogue" Högdahl (*Triton*, İsveç) · **PC DOS**.
- **Tarihçe:** 1998–2012 keygen sahnesinin mutlak kralı; referans keygen koleksiyonunun da yaklaşık %85'ini oluşturuyor.
- **Teknik İncelikler & Tuhaflıklar:**
  - **Enstrüman (Instrument) kavramı:** Tek bir enstrüman içinde klavye bölgesine göre farklı sample'lar (`Keymap`), noktalarla çizilmiş **Volume Envelope** ve **Panning Envelope** (kendi sustain/loop noktalarıyla!), Auto-Vibrato ve Fadeout eğrileri barındırır.
  - **Linear vs Amiga Frekans Tablosu** bayrağı — portamento davranışını tamamen değiştirir.
  - **`Bxx` Sonsuz Döngü Geleneği:** Keygen pencereleri sonsuza kadar açık kaldığı için besteciler son pattern'a bilerek `B00` veya `B02` (Position Jump) koyar; bu yüzden birçok `.xm` doğal olarak hiç bitmez.
  - Enstrüman ve sample adları (genellikle 22 karakterlik satırlar) üst üste okunduğunda bestecinin mektubu, e-posta adresi, warez grubu adı ve ASCII sanatı çıkar!
- **MyCoolPlayer'da Yapılacaklar:** Enstrüman zarfı (Volume/Panning envelope) önizleme grafiği, **Demoscene Not Defteri** (enstrüman+sample isimlerini akıllıca birleştirip temiz gösteren kart), **Akıllı Sonsuz Döngü Politikası** (yalnızca `Bxx` ile dönenlerde X tur / X dakika + fade-out), FT2 tarzı renkli pattern matrisi.

#### 4. `.it` — Impulse Tracker `[Referans + Çalıyor — 160 Dosya]`
- **Köken:** 1995 · Jeffrey Lim (Avustralya) · **PC DOS**.
- **Tarihçe:** Klasik DOS tracker'larının teknik zirvesi. *Unreal*, *Deus Ex* gibi kült oyun müzikleri ve en derin keygen/demoscene parçaları `.it` ile yazıldı.
- **Teknik İncelikler & Tuhaflıklar:**
  - **NNA (New Note Action):** Aynı kanalda yeni nota gelince eski nota kesilsin mi (`Cut`), arkada çalmaya devam mı etsin (`Continue`), release'e mi geçsin (`Note Off`) yoksa yumuşakça sönsün mü (`Note Fade`)? Bu sayede 64 gerçek kanal arka planda **256 sanal ses (virtual channel)** açabilir!
  - **Rezonanslı Alçak Geçiren Filtre + Pitch/Filter Zarfları:** Sample bazlı tracker'a analog synth sıcaklığı katar.
  - Özel sıkıştırılmış **IT214 / IT215** sample sıkıştırması ve yerleşik uzun **Song Message** alanı (`IMPM`).
- **MyCoolPlayer'da Yapılacaklar:** Song Message doğrudan Demoscene Not Defteri'nde, aktif sanal ses (NNA voice count) ve kanal filtre kesim/rezonans göstergesi, canlı tracker + döngü politikası.

#### 5. `.mo3` — MO3 (MP3/OGG-Compressed Module) `[Referans + Çalıyor]`
- **Köken:** 2000 · Ian Luck (*Un4seen Developments / BASS*).
- **Tarihçe:** Büyük sample'lı `.xm`/`.it` dosyaları keygen `.exe` boyutunu şişirince doğan dahi çözüm: nota ve pattern verisini %100 kayıpsız tutar, yalnız içindeki ağır PCM sample'ları MP3 veya Ogg Vorbis ile sıkıştırır (5 MB'lık `.xm` → 300 KB `.mo3`!).
- **Teknik İncelikler:** İçindeki gerçek kaynak format (`.xm` mi `.it` mi `.s3m` mi?) başlıkta saklıdır; açıldığında yine tam canlı tracker notalarını verir.
- **MyCoolPlayer'da Yapılacaklar:** Kaynak modül tipini (`MO3 ← XM/IT`) ve sıkıştırma oranını kültür kartında göstermek.

#### 6. `.mtm` — MultiTracker `[Referans + Çalıyor]`
- **Köken:** 1993 · Daniel "Renaissance" Mikkelsen · **PC DOS (Gravis Ultrasound)**.
- **Teknik İncelikler:** Pattern yerine yeniden kullanılabilir bağımsız **Track** havuzu kullanır (aynı melodi bloğu farklı kanallarda bellek harcamadan tekrar çağrılır); 32 kanal ve gömülü yorum alanı taşır.

#### 7. `.umx` — Unreal Engine 1 Müzik Paketi `[Çalıyor — Kültür Derinleşecek]`
- **Köken:** 1998 · Epic Games (*Unreal*, *Unreal Tournament*, *Deus Ex*).
- **Tarihçe:** 90'lar sonu PC oyun müziği efsanesi (Alexander Brandon, Michiel van den Bos).
- **Teknik İncelikler:** `.umx` aslında Unreal paket konteyneri içine gömülü gerçek `.it`/`.xm`/`.s3m`/`.mod` dosyasıdır. En çarpıcı özelliği **dinamik interaktif oyun bölümleri**: tek bir `.umx` dosyasında *Ambient*, *Action/Combat*, *Death*, *Conversation* bölümleri farklı `Order` aralıklarında yan yana durur ve oyun durumuna göre aralarında geçiş yapar!
- **MyCoolPlayer'da Yapılacaklar:** `Order` bölümlerini/alt-parçaları tespit edip ("Ambient / Combat / Bölüm 1–2–3") tek tıkla bölüm atlama desteği!

#### 8. `.mptm` & Tarihi Nadir Tracker'lar `[Çalıyor — Kültür Derinleşecek]`
- **`.mptm`** (OpenMPT): 127 kanal, mikrotonal özel akort tabloları (Türk müziği komaları dahil!), gömülü efekt/parametre zarfları.
- **`.med` / `.mmd0..3`** (OctaMED — Amiga'da 8 kanal + yerleşik sentetik dalga motoru!), **`.okt`** (Oktalyzer), **`.669`** (Composer 669 — 8 kanal DOS klasiği), **`.far`** (Farandole), **`.ult`** (UltraTracker — Gravis Ultrasound 16-bit), **`.j2b`** (*Jazz Jackrabbit 2* sıkıştırılmış tracker!), **`.dbm`** (DigiBooster Pro), **`.ptm`**, **`.stm`**, **`.psm`**, **`.amf`**, **`.mdl`**, **`.dmf`** (X-Tracker).

---

### AİLE II — Amiga & Atari ST Saf Sentez ve Makine Kodu Müziği

#### 9. `.ahx` / `.hvl` — Abyss' Highest eXperience (THX) & HivelyTracker `[Referans + Çalıyor — Kültür Derinleşecek]`
- **Köken:** 1995 (AHX — Dexter & Pink / *Abyss*) → 2006 (HivelyTracker — Xeron / *IRIS*) · **Amiga Paula**.
- **Tarihçe:** Amiga'da tek bir bayt bile ses kaydı (sample) kullanmadan Commodore 64 SID ruhunu yaşatmak için yazılan saf matematiksel sentez tracker'ı. Keygen sahnesinin 3–10 KB'lık cevherleri!
- **Teknik İncelikler & Tuhaflıklar:**
  - **Sıfır Sample, Saf Matematik:** 4 temel dalga formu (`Triangle`, `Sawtooth`, `Variable-Width Square [PWM]`, `White Noise`) ve 64 adımlı önceden filtrelenmiş **Wavefilter** tablosu.
  - **PList (Performance List):** Her enstrüman kendi içinde saniyede 50/100/200 kez (1×–4× Speed Multiplier) çalışan minik bir **makro programcığı** taşır: her tick'te dalga şeklini değiştirir, notayı arpejle zıplatır, PWM genişliğini ve rezonans filtresini kaydırır!
  - `.hvl` (HivelyTracker) bunu 4 kanaldan **16 kanala**, serbest stereo panning'e ve **Ring Modulation**'a çıkarır.
  - Kendi gerçek **Tracker Pattern Matrisi** ve şarkı/enstrüman isimleri vardır!
- **MyCoolPlayer'da Yapılacaklar:** WAV dump yerine canlı motor bağlayarak: (1) Gerçek **AHX/HVL Pattern Notası** görüntüleme, (2) Canlı **64-bayt Dalga Tablosu + PList adım imleci + PWM & Wavefilter kesim eğrisi** görselleştirmesi, (3) Kanal başına Mute/Solo, (4) Dosya boyutu / sıkıştırma mucizesi kartı!

#### 10. `.fc13` / `.fc14` — Future Composer 1.3 & 1.4 `[Referans + Çalıyor — Kültür Derinleşecek]`
- **Köken:** 1988–1989 · Jochen Hippel / *Superiors* (Almanya) · **Amiga**.
- **Tarihçe:** Amiga cracktro ve erken demoscene tarihinin en tanınan sentez tınısı.
- **Teknik İncelikler:** 47 sentetik dalga tablosu + bağımsız **Synth Sequence (dalga morflama)** ve **Frequency Sequence (arpej/vibrato)** tabloları; 4 Amiga kanalı.
- **MyCoolPlayer'da Yapılacaklar:** `NostalgicPlayer` C# motorunu doğrudan süreç içine alarak sıfır WAV canlı PCM akışı, aktif sentez dalga tablosu göstergesi ve 4 kanal Mute/Solo.

#### 11. `.bp` — Brian Postma SoundMon `[Referans + Çalıyor — Kültür Derinleşecek]`
- **Köken:** 1988–1990 · Brian Postma (Hollanda) · **Amiga**.
- **Tarihçe:** 1990'lar Amiga ve 2000'ler PC keygen cracktro'larının vazgeçilmez sentez motoru (`BPSM` / `V.2` / `V.3`).
- **Teknik İncelikler:** 16 adet 32-baytlık matematiksel dalga tablosu üzerinde gerçek zamanlı **ADSR**, **LFO**, **Envelope Generator**, dalga toplama/kaydırma ve arpej efektleri üretir.
- **MyCoolPlayer'da Yapılacaklar:** Canlı C# `NostalgicPlayer` akışı, 32-baytlık aktif sentez dalgası önizlemesi, gömülü başlık ve enstrüman listesi.

#### 12. `.ym` — Atari ST YM2149F PSG Kayıt Akışı `[Referans + Çalıyor — Kültür Derinleşecek]`
- **Köken:** 1995 · Arnaud Carré (*Leonard / Oxygene*) · **Atari ST (Yamaha YM2149F / AY-3-8910)**.
- **Tarihçe:** Atari ST'nin efsanevi çip müziklerini 68000 emülasyonu olmadan arşivlemek için oluşturulan çip-register kayıt biçimi (YM2, YM3, YM5, YM6 + LHA sıkıştırma).
- **Teknik İncelikler & Tuhaflıklar:**
  - Çipte yalnızca **3 kare dalga + 1 gürültü + 1 ortak donanım zarf üreteci (16 zarf şekli)** vardır.
  - Atari ST bestecileri donanım zarfını ses frekansına kadar hızlandırıp (**Buzzer / Sync-Buzzer**) testere dişi baslar üretti, zamanlayıcı kesmesiyle kanalı saniyede binlerce kez açıp kapatıp **SID-Voice** simüle etti ve **4-bit Digidrum** örneklenmiş davullar ekledi!
  - YM5/YM6 başlığı gömülü **Şarkı Adı, Yazar, Yorum**, çip saati (genellikle `2 MHz`), oynatma hızı (`50 Hz`) ve kesin **Loop Frame** içerir!
- **MyCoolPlayer'da Yapılacaklar:** Canlı StSound bağlantısı, gömülü Şarkı/Yazar/Yorum kartı, 3 kanal + Gürültü + **16 YM2149 Zarf Şekli** canlı göstergesi (`\___`, `/___`, `\/\/`, `/|/|`), Digidrum/SID-Voice/Sync-Buzzer aktif rozetleri, gerçek Loop Frame ile sonsuz döngü politikası!

#### 13. `.sc68` & `.sndh` — Atari ST & Amiga Motorola 68000 Makine Kodu `[Referans (.sc68) + Vizyon (.sndh)]`
- **Köken:** 1998 (`sc68` — Benjamin Gerard) / 1997 (`SNDH` — Atari ST arşivi) · **Atari ST / STE / Amiga (Motorola 68000 CPU)**.
- **Tarihçe:** Nota dosyası değil, **gerçek çalıştırılabilir 68000 makine kodu**! Jochen Hippel (*Mad Max*), Count Zero, Tao, Big Alec gibi efsanelerin orijinal Assembly çalıcı kodlarını birebir çalıştırır.
- **Teknik İncelikler & Tuhaflıklar:**
  - Tek dosyada birden fazla **Subsong (Track)** bulunur; her birinin kendi başlığı, yazarı, replay motor adı (`madmax`, `sidvoice`, `mon`, `sndh_ice`), donanım hedefi (`YM2149`, `STE MicroWire DMA 8-bit`, `Amiga Paula`) ve kesme hızı (`50 Hz` – `200 Hz` timer-trick!) vardır.
  - `.sndh` (Atari ST'nin güncel standart arşivi) `ICE!` sıkıştırması ve `TITL`, `COMM`, `RIPP`, `YEAR`, `TIME`, `#!` alt-parça etiketleri taşır.
- **MyCoolPlayer'da Yapılacaklar:** Canlı `sc68` bağlantısı + `.sndh` desteği, 68000 CPU kesme hızı (`50/100/200 Hz`), aktif donanım çipleri (`YM2149 / STE / Paula`), replay motor adı ve tüm alt-parça listesinin gerçek isimleriyle seçilmesi!

#### 14. `.tfx` / `mdat.*` — TFMX (The Final Musicsystem Extended) `[Vizyon Hedefi]`
- **Köken:** 1988 · Chris Hülsbeck (*Turrican*, *Apidya*, *R-Type*) · **Amiga**.
- **Tarihçe:** Amiga oyun müziğinin en ileri programlanabilir motoru; 4 donanım kanalına yazılım çoklayıcısıyla **7 sanal kanal** sığdırır.
- **Teknik İncelikler:** Çift dosya (`mdat.*` nota/makro + `smpl.*` sample) veya tek kapsayıcı; her ses kendi **Sound Macro** programcığını çalıştırır. *(NostalgicPlayer içinde motoru zaten hazır!)*

---

### AİLE III — 64 KB Intro & Modüler Softsynth Mühendisliği

#### 15. `.v2m` — Farbrausch V2 Synthesizer `[Referans + Çalıyor — 149 Dosya!]`
- **Köken:** 2000–2008 · Tammo "kb" Hinrichs (*Farbrausch*, Almanya) · **PC 64KB Demoscene**.
- **Tarihçe:** *fr-025 The Popular Demo*, *.kkrieger* (96 KB'lık tam 3D FPS oyunu!) ve yüzlerce keygen'in arkasındaki efsanevi yazılım sentezleyicisi. Yalnızca birkaç KB içinde modern profesyonel VST synth kalitesinde ses üretir!
- **Teknik İncelikler & Tuhaflıklar:**
  - **16 polifonik kanal**, ses başına **3 osilatör** (`Saw/Pulse`, `Sin`, `Noise`, `FM`, `Aux`), **2 multimode rezonanslı filtre** (seri/paralel `LP/BP/HP/Notch/Allpass`), 2 ADSR, 2 LFO, **Modülasyon Matrisi**, Distortion, Chorus/Flanger, Stereo Delay, Reverb ve Master Compressor!
  - **Ronan Konuşma Sentezleyicisi:** Motorun içinde gömülü formant konuşma sentezleyicisi vardır — şarkı içinde metinden robotik koro ve vokaller üretebilir!
- **MyCoolPlayer'da Yapılacaklar:** WAV dump yerine canlı `V2Redux` akışı, 16 sentez kanalının anlık ses aktivitesi + aktif ses sayısı (polyphony) + kanal susturma + Ronan konuşma sentezleyicisi aktif olduğunda canlı formant görselleştirmesi!

#### 16. `.sunvox` — SunVox Modüler Sentez Tracker'ı `[Vizyon Hedefi]`
- **Köken:** 2008 · Alexander Zolotov (*WarmPlace*).
- **Tarihçe:** Modern yeraltı elektronik ve tracker sahnesinin modüler şaheseri.
- **Teknik İncelikler:** Her `.sunvox` dosyası yalnızca pattern değil, içinde osilatör, filtre, FM, reverb ve efekt düğümlerinin kablolarla birbirine bağlandığı **canlı bir modüler sentez grafiği** barındırır!
- **MyCoolPlayer'da Yapılacaklar:** Resmi açık `lib_sunvox` DLL'i ile canlı PCM çalma + şarkının modüler düğüm grafiğini ve aktif modül seviyelerini gösterme.

---

### AİLE IV — PC DOS AdLib / Sound Blaster FM Sentezi (Yamaha OPL2 / OPL3)

> **Ortak Matematiksel Temel:** Yamaha `YM3812 (OPL2)` ve `YMF262 (OPL3)` çipleri ses kaydı çalmaz; iki sinüs osilatörünün birbirinin fazını modüle ettiği saf **FM Sentez** denklemini hesaplar:
> $$y(t) = A_c(t) \cdot \sin\big(\omega_c t + I(t) \cdot \sin(\omega_m t)\big)$$
> Burada 4 (OPL2) veya 8 (OPL3) yarım/kırpık sinüs dalga formu, taşıyıcı/modülatör oranı (`MULT`), geri besleme (`FEEDBACK`) ve ADSR zarflarıyla sonsuz metalik, çan, bas ve synth tınıları doğar!

#### 17. `.d00` (EdLib / JCH) · `.rad` (Reality AdLib Tracker) · `.hsc` (HSC Composer) · `.amd` (AMUSIC) `[Referans + Çalıyor — Kültür Derinleşecek]`
- **Köken:** 1991–1996 · PC DOS AdLib / Sound Blaster Demoscene & Cracktro.
- **Teknik İncelikler:**
  - `.d00` (Jens-Christian Huus / *Vibrants*): 9 OPL2 kanalı, 70–200+ Hz ultra hızlı efekt güncellemeleri, başlık/yazar/açıklama ve çoklu subsong.
  - `.rad`: Saf OPL2/OPL3 FM tracker, riff sistemi, ince detune ve pitch slide.
  - `.hsc`: Erken 90'lar DOS demoları ve cracktro'larının karakteristik 9 kanallı FM sesi.
  - `.amd`: Sıkıştırılmış/normal iki modlu sahne AdLib tracker'ı.
- **MyCoolPlayer'da Yapılacaklar:** Canlı `AdPlug` (veya `Nuked OPL3` çekirdekli) RAM akışı, gömülü `Title / Author / Desc / Instruments` okuma, **9 FM Kanalı Canlı Operatör & FM Denklem / Faz-Portresi Görselleştiricisi**, kanal Mute/Solo, OPL2 ↔ OPL3 stereo modu.

#### 18. `.dro` · `.imf` · `.cmf` · `.laa` · `.lds` · `.rol` · `.wlf` (Klasik DOS Oyun FM Mirası) `[Vizyon Hedefi]`
- **Köken:** 1990–1996 · *Wolfenstein 3D* (`.wlf`), *Commander Keen* / *Duke Nukem II* (`.imf`), *Tyrian* (`.lds` — Loudness Sound System!), *LucasArts* (`.laa`), DOSBox ham OPL kaydı (`.dro`), Creative Music Format (`.cmf`).
- **Not:** `AdPlug` motorunun kendisi bu formatların neredeyse **tamamını (50+ OPL formatı!)** tek motorla zaten destekliyor!

---

### AİLE V — Ev Bilgisayarları & 8/16-Bit Konsol Donanım Ses Çipleri

#### 19. `.sid` — Commodore 64 SID (MOS 6581 & 8580) `[Referans + Çalıyor — Kültür Derinleşecek]`
- **Köken:** 1982 · Çip tasarımcısı **Bob Yannes** (sonradan Ensoniq'i kurdu!) · **Commodore 64 (6502 CPU + SID)**.
- **Tarihçe:** Ev bilgisayarı müzik tarihinin Mona Lisa'sı. Rob Hubbard, Martin Galway, Jeroen Tel, Chris Hülsbeck… *HVSC (High Voltage SID Collection)* arşivinde 60.000'den fazla şarkı yaşar!
- **Teknik İncelikler & Tuhaflıklar:**
  - Dosya gerçek **6502 makine kodu** (`PSID` / `RSID`) içerir.
  - **3 gerçek sentez sesi:** Her seste 4 dalga (`Triangle`, `Sawtooth`, `Variable Pulse [12-bit PWM]`, `23-bit LFSR Noise`) — üstelik bu dalgalar **aynı anda birleştirilebilir** (non-lineer birleşik dalga tabloları!), **Ring Modulation** ve **Hard Sync** ile başka kanalın osilatörüne kilitlenebilir!
  - **Gerçek Analog Rezonanslı Filtre (`LP / BP / HP`):** **6581** çipinin analog devresi organik, kirli, sıcak bir distorsiyon ve 4-bit "digi" ses hilesi üretir; **8580** çipi ise çok daha temiz ve keskin filtreye sahiptir. Aynı şarkı iki çipte bambaşka tınlar!
  - **PAL (50 Hz — Avrupa) vs NTSC (60 Hz — ABD)** hız ve perde farkı.
  - **Çoklu Subsong** (oyun içi tüm melodiler + jingle'lar tek `.sid`'de).
- **MyCoolPlayer'da Yapılacaklar:**
  - Canlı `NostalgicPlayer / LibReSidFp` RAM akışı (sıfır WAV!),
  - **Donanım Zaman Makinesi Anahtarları:** Canlı **`6581` ↔ `8580`** ve **`PAL 50Hz` ↔ `NTSC 60Hz`** geçişi (dosya başlığındaki önerilen çipi otomatik seçip kullanıcıya anlık değiştirme hakkı!),
  - **3 Kanal Canlı SID Monitörü:** Her sesin dalga formu rozeti (`TRI/SAW/PUL/NOI`, `SYNC`, `RING`), `ADSR`, `PW` genişliği, canlı analog filtre frekans tepki eğrisi ve kanal Mute/Solo,
  - **PSID/RSID Meta Kartı:** Şarkı adı, besteci, yayın yılı/grup, önerilen çip/saat, subsong seçici!

#### 20. `.spc` — Super Nintendo (SNES Sony SPC700 + S-DSP) `[Referans + Çalıyor — 82 Dosya!]`
- **Köken:** 1990 · Çip tasarımcısı **Ken Kutaragi** (Sony — sonradan PlayStation'ın babası!) · **SNES**.
- **Tarihçe:** 16-bit çağında sample tabanlı orkestral/atmosferik oyun müziğinin efsanesi (*Chrono Trigger*, *Donkey Kong Country*, *Final Fantasy VI*, *Super Metroid*).
- **Teknik İncelikler & Tuhaflıklar:**
  - Bir `.spc` dosyası, SNES'in **64 KB ses RAM'inin ve SPC700 işlemci/S-DSP kayıtlarının tam anlık görüntüsüdür**.
  - **8 donanım kanalı**, sıkıştırılmış **BRR (Bit Rate Reduction ADPCM)** sample'ları, SNES'e o meşhur sıcak/rüya gibi tınısını veren **4-noktalı Gaussian interpolasyon**, donanımsal **8-tap FIR Echo/Reverb** ve kanal-arası **Pitch Modulation (FM-benzeri efekt!)**.
  - **ID666 & XID6 Gömülü Etiketler:** Oyun adı, parça adı, besteci, dump eden kişi, tarih ve şarkının **kesin loop + fade-out süresi** (saniye cinsinden gömülüdür!).
- **MyCoolPlayer'da Yapılacaklar:** `libgme` ile **8 S-DSP kanalının canlı Mute/Solo'su**, ID666/XID6 tam meta kartı, gömülü fade-out süresine saygı duyan döngü politikası, Echo/PitchMod göstergesi!

#### 21. `.nsf` / `.nsfe` — NES / Famicom (Ricoh 2A03 + Genişletme Çipleri) `[Çalıyor — Kültür Derinleşecek]`
- **Köken:** 1983 · Nintendo / Ricoh · **6502 CPU + 2A03 APU**.
- **Tarihçe:** "8-bit chiptune" deyince tüm dünyanın aklına gelen o ikonik ses!
- **Teknik İncelikler & Tuhaflıklar:**
  - **5 çekirdek kanal:** `Pulse 1` & `Pulse 2` (`%12.5 / %25 / %50 / %75` Duty Cycle + donanım Pitch Sweep), `Triangle` (ses ayarı olmayan 16-basamaklı 4-bit merdiven bas dalgası!), `Noise` (15-bit LFSR — uzun beyaz gürültü ve kısa metalik periyodik mod), `DPCM` (1-bit delta-modülasyon davul/bas sample'ları).
  - **Japon Famicom Genişletme Çipleri:** Kartuşun içine fazladan ses çipi lehimleniyordu! Konami **VRC6** (+2 Pulse + 1 Sawtooth — *Castlevania III*), **VRC7** (6-kanal OPLL FM), **FDS** (wavetable), **Namco 163** (8 programlanabilir dalga), **MMC5**, **Sunsoft 5B** (AY-3-8910 — *Gimmick!*).
  - `.nsfe` uzantısı ekstra olarak her alt-parçanın adını, süresini, fade süresini ve çalma sırasını taşır!
- **MyCoolPlayer'da Yapılacaklar:** `libgme` üzerinden gerçek kanal adları (`Square 1`, `Square 2`, `Triangle`, `Noise`, `DMC` + aktif genişletme çipi rozeti!) ile **canlı kanal Mute/Solo**, subsong seçici, per-channel Corrscope osiloskop!

#### 22. `.gbs` — Game Boy Sound System `[Çalıyor — Kültür Derinleşecek]`
- **Köken:** 1989 · Nintendo / Sharp LR35902 · **Game Boy / GBC**.
- **Teknik İncelikler:** 4 kanal (`Pulse 1`, `Pulse 2`, **32-örnekli 4-bit özel Wave RAM**, `Noise`) + sert L/R stereo yönlendirme; Game Boy'un kendine has çıtır, enerjik cep sesi.
- **MyCoolPlayer'da Yapılacaklar:** 4 gerçek Game Boy kanalının canlı Mute/Solo'su, subsong seçici, başlık/yazar/telif kartı.

#### 23. `.vgm` / `.vgz` — Video Game Music (Evrensel Donanım Çip Arşivi) `[Çalıyor — Kültür Derinleşecek]`
- **Köken:** 2001 · Dave / Valley Bell / VGMrips topluluğu.
- **Tarihçe:** 30'dan fazla efsanevi konsol ve arcade makinesinin gerçek çip register akışını (örnek bazlı kesin zamanlamayla, gzip sıkıştırmalı `.vgz` olarak) koruyan **dijital ses müzesi formatı**.
- **Desteklediği İkonik Çipler:** Sega Mega Drive/Genesis (`YM2612` 6-kanal FM + `SN76489` PSG), Neo Geo (`YM2610`), Arcade (`YM2151 OPM`, `QSound`, `SegaPCM`, `OKIM6295`), Japon PC-98 (`YM2608 OPNA`), MSX, GBA, NES, Game Boy, WonderSwan, Atari POKEY…
- **Teknik İncelikler:** **GD3 etiketi** aynı şarkı için hem **İngilizce hem orijinal Japonca** parça/oyun/besteci adını saklar; başlıkta hangi çiplerin kaç MHz'de çalıştığı ve kesin **Loop Offset** kayıtlıdır!
- **MyCoolPlayer'da Yapılacaklar:** GD3 çift dilli (JP + EN) kültür kartı, aktif çip rozetleri (ör. `YM2612 7.67 MHz + SN76489`), `libgme` kanal Mute/Solo, ileride tam `libvgm` desteğiyle 30+ çipin tamamı!

#### 24. `.sap` (Atari 8-bit POKEY) · `.ay` (ZX Spectrum / CPC) · `.hes` (PC Engine) · `.kss` (MSX) · `.gym` (Genesis) `[Referans (.sap) + Çalıyor]`
- **`.sap` (Atari XL/XE POKEY):** 4 kanal polinom sayaçlı ham sentez, 16-bit birleşik yüksek çözünürlüklü bas, karakteristik kirli POKEY distortion ve çift-POKEY stereo (`STEREO`, `FASTPLAY` 100/200 Hz, `AUTHOR`, `NAME`, `DATE` düz metin başlık!).
- **`.ay` (ZX Spectrum 128K / Amstrad CPC):** Z80 kodu + `AY-3-8910` 3 kare dalga + 1-bit Beeper hileleri.
- **`.hes` (PC Engine / TurboGrafx-16):** `HuC6280` 6 kanallı 5-bit 32-örnekli **Wavetable** sentezi (Japon konsol sesinin gizli cevheri!).
- **`.kss` (MSX / Master System):** `AY-3-8910` + Konami **SCC** (5-kanal wavetable!) + `YM2413 OPLL` (9-kanal FM!).
- **MyCoolPlayer'da Yapılacaklar:** Tümünde `libgme` gerçek donanım kanal adları + Mute/Solo + subsong + donanım rozeti.

---

### AİLE VI — 32/64-Bit Konsol Emülasyon Ses Formatları (PSF Ailesi) `[Vizyon Hedefi]`

#### 25. `.psf` / `.minipsf` (PS1) · `.psf2` (PS2) · `.usf` (N64) · `.gsf` (GBA) · `.2sf` (NDS) · `.ssf` / `.dsf` (Saturn / Dreamcast)
- **Köken:** 2003 · Neill Corlett (PSF1 standardı).
- **Tarihçe:** CD/ROM çağının gerçek zamanlı sıralayıcı (sequenced) oyun müziklerini WAV/MP3'e bozmadan, orijinal konsol ses işlemcisini emüle ederek saklar (*Final Fantasy VII*, *Castlevania: SotN*, *Golden Sun*, *Ocarina of Time*, *Pokémon DS*).
- **Teknik İncelikler:** Ortak ses bankasını `.psflib` / `.usflib` / `.2sflib` dosyasında tutar; her şarkı yalnızca birkaç KB'lık `.minipsf` dosyasıdır ve zengin etiketler (`title`, `artist`, `game`, `year`, `length`, `fade`, `psfby`) içerir.
- **MyCoolPlayer'da Yapılacaklar:** Uzun vadeli vizyonda `foobar2000` / açık kaynak `Highly Experimental` / `lazyusf2` / `viogsf` / `vio2sf` kütüphaneleriyle tüm 32/64-bit konsol arşivini çalabilmek.

---

### AİLE VII — Modern Chiptune & Indie Oyun Tracker Kültürü `[Vizyon Hedefi]`

#### 26. `.fur` — Furnace Tracker (Modern Chiptune'un Zirvesi)
- **Köken:** 2021–Günümüz · tildearrow ve küresel açık kaynak topluluğu.
- **Tarihçe:** Günümüz chiptune ve demoscene dünyasının açık ara en güçlü, yaşayan standardı.
- **Teknik İncelikler:** **60'tan fazla klasik ses çipini** destekler — üstelik tek bir şarkıda **birden fazla çipi aynı anda** çalıştırabilir (örneğin bir şarkıda NES + Sega Genesis FM + Commodore 64 SID bir arada!). Tam pattern notaları, enstrüman makroları, wavetable'lar, gömülü besteci notları ve gerçek çip register akışı içerir.
- **MyCoolPlayer'da Yapılacaklar:** Açık kaynaklı `Furnace` çekirdeğiyle doğrudan `.fur` çalma + canlı pattern + çoklu-çip kanal monitörü!

#### 27. `.ftm` / `.0cc` / `.dnm` (FamiTracker) · `.dmf` (DefleMask) · `.lsdsng` (LSDj) · `.kt` (Klystrack)
- Modern NES, Genesis, Game Boy ve hibrit chiptune sahnesinin asıl kaynak proje dosyaları. *(Furnace çekirdeği `.ftm` ve `.dmf` dosyalarının büyük kısmını da doğrudan okuyabilir!)*

#### 28. `.org` (Organya) & `.ptcop` / `.pttune` (PXTone Collage)
- **Köken:** 2004 (*Cave Story* — Daisuke "Pixel" Amaya, Japonya).
- **Tarihçe:** Bağımsız (indie) oyun müzik tarihinin en sevilen kült motorları.
- **Teknik İncelikler:** `Organya`, 8 melodi kanalı (100 adet önceden hesaplanmış 256-örnekli matematiksel dalga formu!) + 8 perküsyon kanalıyla 10–30 KB içinde unutulmaz melodiler üretir; `PXTone` bunu elle çizilebilir dalga formları ve harmonik sentezle büyütür.
- **MyCoolPlayer'da Yapılacaklar:** Küçük ve temiz açık kaynak C/C# oynatıcılarla gerçek 8+8 kanal görünümü ve aktif 256-örnekli Organya dalga tablosu görselleştirmesi.

#### 29. `.ceol` — Bosca Ceoil
- **Köken:** 2013 · Terry Cavanagh (*VVVVVV*, *Super Hexagon*).
- **Teknik İncelikler:** Düz metin tabanlı kompakt pattern + SiON FM/chiptune enstrüman dizisi; indie geliştiricilerin ilk göz ağrısı.

---

### AİLE VIII — MIDI, SoundFont, MML & Erken İnternet / Telefon Kültürü

#### 30. `.mid` / `.midi` / `.kar` / `.rmi` — General MIDI, SoundFont & Karaoke `[Referans + Çalıyor — Kültür Derinleşecek]`
- **Köken:** 1983 · Dave Smith & Ikutaro Kakehashi (Roland/Sequential Circuits).
- **Tarihçe:** 90'lar web sitelerinin, Windows 95/98 oyunlarının ve elektronik müzik tarihinin evrensel dili.
- **Teknik İncelikler & Tuhaflıklar:**
  - Ses kaydı değil, 16 kanallı zaman damgalı **nota/enstrüman/kontrol olayları** (Note On/Off, Velocity, Pitch Bend, Mod Wheel, Pan, Bank/Program Change).
  - Aynı `.mid` dosyası takılan `.sf2` / `.sf3` SoundFont'a göre bambaşka bir çağa ışınlanır (`Roland SC-55` → 1993 DOOM/PC, `TimGM6mb` → klasik GM, `Chiptune SF2` → 8-bit, `OPL3 FM` → Sound Blaster 16!).
  - **`.kar` (Karaoke MIDI):** MIDI meta-event'lerinin içinde hece hece zaman damgalı senkronize şarkı sözleri barındırır!
- **MyCoolPlayer'da Yapılacaklar:** 16 MIDI kanalının canlı enstrüman adları (`Acoustic Grand Piano`, `Synth Lead`, `Ch.10 Drums`) + canlı **Piyano Rulosu / Kanal Aktivitesi + Mute/Solo**, `.kar` senkronize söz penceresi, hızlı SoundFont değiştirici.

#### 31. `.mus` (DOOM) · `.xmi` (Miles Sound System) · `.hmi` / `.hmp` (DOS Oyun MIDI) `[Vizyon Hedefi]`
- 90'lar DOS oyunlarının (*DOOM*, *Heretic*, *System Shock*, *Daggerfall*) özel kompakt MIDI türevleri — doğrudan MIDI'ye çevrilip SoundFont veya OPL2 FM ile çalınabilir.

#### 32. `.mml` (Music Macro Language) & `.rtttl` / `.imy` / `.mmf` (Nokia / Polifonik Telefon Çağı) `[Vizyon Hedefi]`
- **`.mml`:** Japon PC-88/98, MSX ve erken internet topluluklarının düz metin kodla müzik yazdığı dil (`t140 o4 l8 cdefgab>c`) — kodun kendisi ekranda canlı vurgulanarak çalınabilir!
- **`.rtttl` (Ring Tone Text Transfer Language — Nokia 3310!):** 1999–2004 döneminin tek satırlık metin zil sesleri (`Nokia:d=4,o=5,b=125:8e6,8d6,f#,g#...`) — saf kare dalga/piezo hoparlör simülasyonu + ekranda kayan RTTTL metni!

#### 33. `.swf` (Flash İnternet Kültürü — *Newgrounds* Çağı) `[Kültür Notu]`
- 2000–2012 internetinin Flash animasyon ve ses döngüsü (loop) kültürü; gömülü MP3/ADPCM ses akışlarını doğrudan ayıklayıp oynatabilme olasılığı.

---

### AİLE IX — Saf Matematiksel Müzik (Bytebeat & Floatbeat) `[Vizyon Hedefi — Matematiksel Zirve!]`

#### 34. `.bb` / Bytebeat & Floatbeat Formülleri
- **Köken:** 2011 · Ville-Matias "viznut" Heikkilä (Finlandiya — demoscene).
- **Tarihçe:** Tek bir satırlık C / bitwise matematik ifadesinin 8000 Hz (veya 32/44.1 kHz) zaman sayacı `t = 0, 1, 2, 3...` ile doğrudan sese dönüştüğü büyüleyici keşif:
  ```c
  t * ((t >> 12 | t >> 8) & 63 & t >> 4)
  ```
- **Teknik İncelikler:**
  - Ne nota vardır, ne enstrüman, ne sample, ne de çip — **sadece saf tamsayı ve bit matematiği (`>>`, `&`, `|`, `^`, `%`, `*`)** kendi kendine Sierpinski fraktallarına benzer ritimler, armoniler ve melodiler doğurur!
- **MyCoolPlayer'da Yapılacaklar:**
  - Yerleşik **Bytebeat / Floatbeat oynatıcı ve canlı formül editörü** (formülü çalarken değiştir, anında ses ve geometri değişsin!),
  - Klasik demoscene Bytebeat formüllerinden oluşan küçük bir "Kültür Koleksiyonu",
  - **2B Bit-Düzlemi / Sierpinski Fraktal Görselleştiricisi** + Faz Portresi!

---

### AİLE X — Telsiz, Ultra-Düşük Bitrate & Telekomünikasyon Kültürü

#### 35. `.c2` — Codec2 (450 bps – 3200 bps) `[Referans + Çalıyor — Dünyada Ender!]`
- **Köken:** 2010 · David Rowe (`VK5DGR`, Avustralya) · Açık Kaynak Amatör Telsiz (`FreeDV`).
- **Tarihçe:** İnsan konuşmasını saniyede yalnızca **450 ile 3200 bit** (CD sesinin ~1/2000'i!) içine sığdıran açık kaynak sinyal işleme mucizesi. 1 saatlik konuşma sadece ~200 KB tutar!
- **Teknik İncelikler:** Dalga formunu kaydetmez; sesi **20–40 ms'lik çerçevelere** böler, her çerçevede konuşmacının temel ses teli frekansını ($F_0$), sesli/sessiz (Voiced/Unvoiced) durumunu ve ses yolunun **LSP (Line Spectral Pairs)** formant modelini birkaç on bit halinde saklar.
- **MyCoolPlayer'da Yapılacaklar:** Canlı **Ham Bit Akışı Matrisi** (akan `0`/`1` çerçeve bitleri), aktif mod (`450 / 700C / 1200 / 1600 / 3200 bps`), canlı **Sıkıştırma Oranı** (`WAV'a göre 2000× küçük`), temel frekans $F_0$ ve sesli/sessiz vokal trakt göstergesi!

#### 36. `.amr` / `.awb` / `.3gp` / `.gsm` / `.spx` — Mobil & Telsiz Konuşma Kodekleri `[Referans + Çalıyor]`
- 2G/3G cep telefonlarının (Nokia, Sony Ericsson dönemi), eski mobil video/ses notlarının ve erken VoIP çağının karakteristik CELP/ACELP/LPC konuşma dokusu.

---

## 6. Matematiksel Dalga, Işınlanan Nokta ve Donanım Görselleştirme Laboratuvarı

> **Tasarım Hedefi:** Yalnızca düz yatay çizgi veya bar grafiği değil; çalan müziğin **gerçek matematiğini ve donanım fiziğini** canlı geometriye ve okunabilir tablolara çeviren etkileşimli görsel laboratuvar.

### Mod 1 — Faz Portresi / Çekici Uzayı (`Phase-Space Attractor`)
- **Matematik:** Düz yatay zaman ekseni $t$ yerine, parçacığı 2B uzayda gecikmeli veya türevli koordinatlara yerleştirir:
  $$P(t) = \big(x(t),\; x(t - \tau)\big) \quad \text{veya} \quad P(t) = \big(x(t),\; x'(t)\big)$$
- **Ekranda Ne Görürsün?**
  - **Saf Sinüs:** Parlak bir nokta kusursuz bir çemberin/elipsin üzerinde süzülür.
  - **Kare / Pulse Dalga (NES, Atari YM, C64):** Genlik bir uçtan öbür uca tek örnekte zıpladığı için **nokta gerçekten bir köşeden öbür köşeye ışınlanır!** Duty cycle (`%12.5` → `%50`) değiştikçe dikdörtgenin köşelerindeki ışık yoğunluğu canlı değişir.
  - **Testere Dişi & SID Hard Sync:** Nokta eğimli bir rampada tırmanır, periyot sonunda veya Sync anında **anında başa ışınlanıp** keskin bıçak/kristal geometrileri çizer.
  - **OPL2 / YM2612 FM Sentez:** Modülasyon indeksi $I$ ve taşıyıcı/modülatör oranı değiştikçe **Lissajous düğümleri, yıldızlar, gül eğrileri ve döner halkalar** oluşur; her akorda şekil canlı olarak nefes alır.
  - **Fosfor İzi (CRT Persistence):** Noktanın geçtiği yollar eski yeşil/amber CRT osiloskop ekranı gibi yumuşak sönümlemeli (afterglow) iz bırakır; noktanın anlık konumu parlak bir baş (cursor) olarak parlar.

### Mod 2 — Polar & Harmonik Yörünge (`Polar Math Wave`)
- **Matematik:** Düz yatay çizgiyi bir çemberin veya spiralin etrafına sarar:
  $$r(\theta) = R_0 + A \cdot x(\theta), \qquad (X, Y) = \big(r(\theta)\cos\theta,\; r(\theta)\sin\theta\big)$$
- **Ekranda Ne Görürsün?** Temel frekansla hizalanmış canlı dalga, harmonik yapısına göre simetrik **çiçek, dişli, yıldız ve mandalalar** çizer; faz kaydıkça döner, ani dalga geçişlerinde sıçrar.

### Mod 3 — Sıfır-Geçiş Kilitli Per-Channel Osiloskop (`Corrscope` Kültürü)
- **Ne Yapar?** Chiptune/demoscene dünyasının en sevilen görünümü: şarkının tüm sesini tek çorbada karıştırmak yerine, **her donanım/tracker kanalını ayrı şeritte** kendi periyoduna kilitleyerek (`zero-crossing / autocorrelation trigger`) titremeden, cam gibi netlikte çizer.
- **Örnek:** Bir NES `.nsf` çalarken üstten alta 5 ayrı canlı dalga görürsün: `Pulse 1` (kare), `Pulse 2` (dar kare), `Triangle` (16 basamaklı pikselli üçgen!), `Noise` (karıncalı gürültü), `DMC` (bas vuruşları) — ve herhangi bir şeride tıklayıp o kanalı **Mute/Solo** yaparsın!

### Mod 4 — Canlı Matematiksel Dalga Tablosu & Çip Şeması (`Synth & Chip Lab`)
Çalan formatın türüne göre otomatik şekillenen özel laboratuvar ekranı:
- **AHX / HivelyTracker:** Aktif 64-baytlık sentetik dalga tablosu + her tick'te zıplayan **PList adım imleci** + canlı PWM genişliği + Wavefilter kesim eğrisi.
- **C64 SID:** 3 sesin dalga anahtarları (`TRI|SAW|PUL|NOI`, `SYNC`, `RING`), ADSR zarfları ve canlı **analog rezonans filtre tepki eğrisi (LP/BP/HP)**.
- **AdLib OPL2 / OPL3 FM:** Taşıyıcı ↔ Modülatör operatör diyagramı, canlı FM formülü, 9 kanalın ADSR ve frekans durumu.
- **Atari ST YM2149:** 3 kare dalga + Gürültü + aktif olan **16 donanım zarf şekli** grafiği (`\___`, `/___`, `\/\/`, `/|/|`) + Digidrum/Buzzer göstergesi.
- **Farbrausch V2M:** 16 sentez kanalı + Ronan formant haritası.
- **Codec2:** Akan `0/1` ham bit akışı matrisi + sesli/sessiz + $F_0$ + LSP formant eğrisi.
- **Bytebeat:** 2B XOR / Sierpinski bit-haritası + canlı formül.

### Mod 5 — Canlı Matematiksel & Donanım Kayıt Tablosu (`Live Telemetry Matrix`)
Meraklısı için her karede (30/60 FPS) güncellenen ham sayısal ve sembolik tablo görünümü:
```text
CH | DONANIM    | NOTA | FREKANS   | DALGA / FORMÜL        | DUTY / ALG | ADSR      | REG (HEX) | DURUM
01 | SID 6581   | C-4  | 261.63 Hz | PUL + SYNC (CH3)      | PW: 37.5%  | 0-9-A-4   | $D400:1125 | ACTIVE
02 | SID 6581   | G-3  | 196.00 Hz | SAW + FILT(LP)        | RES: 68%   | 0-6-8-2   | $D407:0CD8 | ACTIVE
03 | SID 6581   | C-2  |  65.41 Hz | TRI + RING (CH1)      | —          | 0-4-F-0   | $D40E:0449 | MUTE
```
Tek tıkla **Görsel Mod ↔ Matematiksel Tablo Modu ↔ Bölünmüş Mod** arasında geçilebilir!

---

## 7. Sistem Geneli Kültür ve İşlevsellik Özellikleri

1. **Akıllı Sonsuz Döngü Politikası (`Loop Policy`):**
   - **Mod A — Akıllı Bitiş (Playlist Varsayılanı):** Doğal olarak biten parçalar kendi sonunda biter; **yalnızca sonsuz döngüye giren** tracker/çip parçaları seçilen kurala göre (ör. `2 tur` veya `2:30 dk`) sonunda yumuşak `4 sn` fade-out ile sıradaki parçaya geçer.
   - **Mod B — Sonsuz Çal (Klasik Keygen/Konsol Modu):** Kullanıcı durdurana kadar gerçek loop noktasından kesintisiz döner.
   - **Mod C — Tek Tur (`1×`):** Her parça ilk döngü noktasında biter.
   - Araç çubuğunda veya başlıkta aktif parçanın döngü durumu görünür (`∞ Döngü · 2. Tur`).
2. **Demoscene Not Defteri & `.nfo` CP437 Sanat Okuyucu:**
   - `.xm`, `.it`, `.s3m`, `.mod` içindeki enstrüman ve sample adlarını akıllıca birleştirip bestecinin gizli mektubunu/selamlarını temiz bir metin bloğu olarak çıkarır.
   - `.nfo` dosyalarını gerçek **DOS CP437** karakter eşlemesi ve piksel/monospace yazı tipiyle (bozuk Türkçe/Unicode karakter olmadan!) orijinal ASCII sanat olarak gösterir.
   - `.spc` (ID666/XID6), `.sid` (PSID/RSID), `.vgm` (GD3 JP+EN), `.ym` ve `.sc68` meta kartlarını tek tutarlı kültür penceresinde sunar.
3. **Donanım Zaman Makinesi (`Hardware Authenticity Panel`):**
   - Çalan formata özgü donanım anahtarları yalnızca o format çalarken görünür:
     - `.sid`: `6581` ↔ `8580`, `PAL 50Hz` ↔ `NTSC 60Hz`
     - `.mod` / Amiga: `Amiga 500 LED Filter`, `Sert Stereo` ↔ `Crossfeed`, `RAW / LIN / SINC`
     - `.mid` / `.kar`: Canlı `SoundFont (.sf2)` seçici
     - AdLib/OPL: `OPL2` ↔ `OPL3 Stereo`
4. **Bağımsız Gömülü Kültür Penceresi & "Sıkıştırma Mucizesi" Göstergesi:**
   - Programın içine doğrudan gömülü, bağımsız hareket eden **Kültür Penceresi** (`Culture Window`): müzik çalarken isteyen kullanıcılar tek tıkla o an çalan uzantının çıkış yılını, mucidini, hedef donanımını, tarihçesini, teknik inceliklerini ve o formatla zamanında hangi **demoscene festivallerinde, oyunlarda veya sahne yapımlarında neler başarıldığını** (ör. *Assembly '93*'teki `.s3m` *Second Reality* efsanesi, *Breakpoint* 64K intro sahnesinde 96 KB'lık `.kkrieger`'ı çalan `.v2m`, Amiga 500 güç LED'ine bağlı `.mod` filtresi, C64 6581'in analog devresi) okuyabilir.
   - Aynı pencerede dosyanın canlı gömülü meta verileri, **Demoscene Not Defteri** ve **dosya boyutu mucizesi** (ör. *"4,8 KB `.ahx` — aynı ses WAV olsaydı `22,4 MB` tutardı: **4.660×** daha küçük!"*) birlikte sunulur; yanındaki canlı Matematiksel Dalga / Donanım Laboratuvarı ile birleştiğinde dinleyici hem sesin hikâyesini hem de içindeki canlı veriyi eşzamanlı keşfeder.

---

## 8. Mimari Tasarım ve Aşamalı Yol Haritası

> **Kapsam Notu:** Standart yaygın ses/medya formatları (`.mp3`, `.ogg`, `.flac`, `.opus` vb.) temel oynatıcı katmanında zaten desteklendiği için bu yol haritası bilinçli olarak bilgisayar, konsol, demoscene, saf matematiksel sentez ve ultra-düşük bitrate telsiz müzik kültürüne odaklanır; her format yalnızca dar bir oynatma borusuna sıkıştırılmadan motorlarının sunduğu tüm gerçek parça-içi yetenekleriyle ele alınır.

### Çekirdek Mimari: Yetenek Tabanlı Akış Arayüzleri (`Capability Interfaces`)
Mevcut `IAudioTrackStream` çekirdeği bozulmadan, üstüne opsiyonel yetenek sözleşmeleri eklenir:
- `ITrackerStream`: Canlı pattern satırları, order/row, kanal sayısı, kanal Mute/Solo/Invert (`OpenMptStream`, gelecekte `HivelyStream`, `FurnaceStream`).
- `IChipChannelStream`: Donanım çip kanal adları, canlı kanal seviyeleri, per-channel PCM tamponu (Corrscope için!) ve donanım Mute/Solo (`GmeStream`, `SidStream`, `YmStream`, `OplStream`, `MidiSynthStream`, `V2mStream`).
- `IRichCultureMetadata`: Besteci, oyun/grup, çıkış yılı, hedef donanım/çip, replay motoru, gömülü gizli mesajlar (`DemosceneNote`), orijinal boyut/sıkıştırma istatistiği.
- `ILoopPolicyStream`: Gerçek sonsuz döngü tespiti, tur sayacı, kullanıcı seçimine göre `Infinite / SmartFadeOut / PlayOnce` yönetimi.
- `IChipHardwareOptions`: Formata özgü canlı donanım seçenekleri (`6581/8580`, `PAL/NTSC`, `LED Filter`, `OPL2/OPL3`).
- `IMathWaveTelemetry`: Canlı çip register/tablo snapshot'ı (Faz Portresi, Dalga Tablosu, FM Operatörleri, PList imleci, Codec2 bit/LSP matrisi).

### Aşamalı Uygulama Yol Haritası

- **Faz 1 — Kültürün Temeli (Hızlı ve Yüksek Etki):**
  - `OpenMptStream` + `GmeStream` için **Akıllı Sonsuz Döngü Politikası** (`∞ / X dk fade / 1×`).
  - **Demoscene Not Defteri** (`.xm/.it/.s3m/.mod` sample/enstrüman gizli mesaj çıkarıcı + `.nfo` CP437 gerçek ASCII görünümü).
  - **Bağımsız Gömülü Kültür Penceresi** (40+ uzantının program içi tarihçesi, demoscene festival hikâyeleri, teknik pasaportu, canlı meta verileri ve **Sıkıştırma Mucizesi** kartı).
  - `GmeStream` (`.spc`, `.nsf`, `.gbs`, `.vgm`, `.ay`, `.sap`, `.hes`, `.kss`) için **Gerçek Donanım Kanal Mute/Solo** (`gme_voice_name` + `gme_mute_voice`) ve zengin `gme_track_info` meta kartı!
- **Faz 2 — Matematiksel Dalga & Geometri Görselleştirme Laboratuvarı:**
  - `Visualizer.js` + `CoreCanvas` içine **Faz Portresi / Çekici Uzayı (`Phase-Space Attractor` — ışınlanan nokta + CRT fosfor izi)**, **Polar Harmonik Yörünge** ve **Sıfır-Geçiş Kilitli Osiloskop (`Corrscope`)** modları.
  - Canlı **Matematiksel / Donanım Register Tablosu** görünümü.
- **Faz 3 — Canlı Retro Motorlar (WAV Dump'a Veda, Gerçek Kültüre Merhaba):**
  - `NostalgicPlayer` C# motorunun (`.sid`, `.fc13`, `.fc14`, `.bp`) süreç içi canlı akışa alınması → **C64 SID `6581/8580` + `PAL/NTSC`** canlı donanım anahtarları + PSID/RSID başlık okuma!
  - `HivelyTracker` (`.ahx`/`.hvl`) canlı DLL → gerçek **AHX/HVL Pattern Notası** + canlı **64-bayt Dalga Tablosu & PList** görselleştirmesi!
  - `StSound` (`.ym`), `Sc68` (`.sc68`/`.sndh`), `AdPlug` (`.d00/.rad/.hsc/.amd` + `.imf/.dro/.cmf/.lds`) ve `V2Redux` (`.v2m`) canlı akış + gerçek meta + donanım register/operatör telemetrisi.
  - `MidiSynthStream` için 16 kanal aktivitesi, Piyano Rulosu ve `.kar` senkronize söz desteği.
- **Faz 4 — Saf Matematik ve Yeni İnternet Müzik Aileleri:**
  - **Bytebeat / Floatbeat** canlı formül oynatıcı + 2B Sierpinski/XOR fraktal görselleştirici + kültür formül koleksiyonu.
  - **Codec2 (`.c2`)** canlı bit-akışı & LSP formant laboratuvarı.
  - **Modern Chiptune & Indie:** `Furnace (.fur)`, `Organya (.org)`, `PXTone`, `MML`, `Nokia RTTTL` ve uzun vadede `PSF` ailesi.

---

> *Bu belge yaşayan bir vizyon rehberidir. Yeni bir kültür detayı, nadir bir format veya deneysel bir görselleştirme fikri doğdukça buraya işlenir ve mimari kararların pusulası olarak kullanılır.*
