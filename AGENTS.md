# MyCoolPlayer Agent Guide

Read [Docs/Architecture.md](Docs/Architecture.md) and [Docs/Project-Start.md](Docs/Project-Start.md) before modifying shared UI or shell wiring.

## Dokümantasyon

İşe başlamadan önce [dokümantasyon rehberini](Docs/Dokümantasyon-Nasıl-Yapılır.md) ve [giriş fihristini](Docs/İçindekiler.md) oku; görevle ilgili belgelere fihristten ilerle. Projede emekle öğrenilen, tekrar kullanılabilir ve doğrulanmış bilgiyi işin parçası olarak belgele; eskiyen bilgiyi ve ilgili fihristleri kullanıcı ayrıca istemeden güncelle. Genel internet bilgisini, geçici durumları ve yapılan işlerin günlüğünü Docs'a taşıma.

## Walkthrough

Projeyi devralırken [Walkthrough rehberini](Walkthrough/Walkthrough-Rehberi.md) uygula; önce kayıt adlarından seçim yap, en yeni güncel çerçeveyi ve ilgili tecrübeleri oku. Sonraki çalışmayı etkileyen bir sonuç, öğrenilen ders veya durum değişikliği oluştuğunda ayrıca istenmesini beklemeden yeni tarihli kayıt ekle. En az tokenla okuma ve yazma hedefi yalnızca Walkthrough içindir.

## Template Architecture Rules

- Shared UI and services belong in `MainProject`. Hosts provide platform startup and native integration.
- Follow `Routes → MainLayout/MainLayoutCss → PageBase-backed pages → existing Elements/Components/Panels`.
- Keep colors in `AppTheme`/`AppThemes` via `AppColors`, measures in `AppMeasures`, and common effects in `AppStyles`.
- Render paired `NameCss.razor` components explicitly. Do not replace them with `.razor.css`.
- **Mimari eksiklikte bileşen kur / genişlet (paralel sistem yasağı):** Eksik bir UI yeteneğinde ham HTML (`<button>`, `<input>`, `<select>`, native `title="..."`), düz CSS yaması veya sayfa içi JS kodu yazma. Çekirdek sorumluluk eksikse `Core*` katmanına ekle; ürüne özel davranış gerekiyorsa üstüne `Studio*` bileşeni oluştur (ör. `CoreTooltip` / `CorePopup` hiyerarşisi, `CoreSlider`, `CoreCheckBox`, `CoreScrollContainer`, `CoreSurfaceHost`, `CoreCanvas`, `StudioButton`, `StudioSeekBar`, `StudioSearchBox`, `StudioRemovableChip`).
- **Kesin JS / DOM sınırı (`CoreElement`):** C# ile çözülebilecek hesaplar (yazı boyutu, satır yüksekliği, tema/ölçü) için JS yazma. DOM nedeniyle JS zorunluysa yalnızca `UI/Elements/Core` (`CoreElement` / `ElementHandle`) katmanı JS ile iletişim kurar; sayfalar (`Home`) ve üst bileşenler (`Studio*`) `IJSRuntime` çağırmaz, yalnızca taban elementlerin saf C# metot/olaylarını kullanır.
- **CSS disiplini ve tembel yama yasağı:** CSS sınıf adlarını merkezi `const string` sabitlerinde ve **PascalCase** olarak tut. `!important`, `z-index: 99999` / `9000+`, `999sn` bekleme gibi tembel yamalar yasaktır; sorun özgüllük, katman sırası (`AppMeasures.ZIndex`) ve kök neden üzerinden çözülür.
- Run `pwsh -File scripts/Inspect-Architecture.ps1` after changing root/style/identity wiring.
- Windows target is active; Android target framework stays commented out in `MyCoolPlayer/MyCoolPlayer.csproj` for later activation.

## Kodlama Prensipleri Özeti

Tam kaynak: `D:\!Muhammet\Yapay Zeka\prompt kodlama prensipleri.txt` (50 madde), global ajan kuralları `C:\Users\Portakal\.agents\AGENTS.md` ve `C:\Users\Portakal\.gemini\config\AGENTS.md`.

- **SOLID ve Yalınlık:** Boş sınıf, okunabilirliği bozan gereksiz ayırma ve tek satırlık sarmalayıcı fonksiyon yazma. Birleştirilebilenleri birleştir, kod tekrarı yapma (ortak işlemi 3. merkeze al). `const` yapılabilen her şeyi `const` yapıp bloğun en üstüne, ayar ve diğer değişkenleri blok başına koy. İçi boş `private set` property yerine `readonly` alan kullan; zincir `if` yerine uygun yerde `switch` kullan; statik olmayan alana erişmeyen metot ve lambdaları `static` yap.
- **Adlandırma, Dil ve Yorum:** Kod, yorum ve UI kaynakları İngilizce, kullanıcıyla sohbet Türkçe olur (yerelleştirme kaynakları hariç kodda Türkçe bırakma). Kullanıcının yazdığı Türkçe yorumlara, loglara ve dosya içi `[Rule]`/`[rule]` kurallarına dokunma (dosya içi `[rule]` o dosyada diğer tüm kurallardan üstündür). Kısaltmasız anlamlı adlar kullan: global `PascalCase`, yerel/parametre `camelCase`. Her fonksiyon, tür ve enum için süslü edebiyat yerine doğrudan ne yaptığını anlatan somut `<summary>` + param/return yaz (overload'larda XML ile birleştir, `[ModuleInitializer]` hariç). Uzun ayrık bölümleri `#region` ile ayır.
- **Modern C# 14 / .NET 10 ve Merkezilik:** `[]` koleksiyon ifadeleri, tam `null` kontrolü, tam namespace yolu yerine `using`, isteğe bağlı/varsayılan parametre, derleyici zorlamadıkça gereksiz `private` yazmama, MAUI'de DI singleton yerine `public static` tercih etme, tek satırda değişebilir merkezi yönetim. Tek fonksiyon istendiğinde ekstra fonksiyon/sınıf/`using` ekleme.
- **Dayanıklılık ve Deterministik Kök Neden:** Eksik özelliği sahte/pseudo kodla geçiştirmek yerine doğrudan ilgili sınıfa ekle. Resilience gereken async akışlarda Polly + her adımda `CancellationToken` ve `.WaitAsync(ct)` kullan. Bilmediğinde "bilmiyorum" de; "belki/bazen" veya `bin`/`obj` silme önerisi yerine deterministik inceleme ve log/doğrulama ile kök nedeni bul.

## Çalışma Bütünlüğü ve Doğrulama

- Bir sayfa, bileşen, font, paket veya özellik kaldırıldığında yalnızca tek bir dosyaya dokunup bırakma; `NavigationData.cs`, eşlikçi `Css.razor`, `MauiProgram.cs`, `.csproj`, yerelleştirme ve stil/düzen etkilerinin tamamını aynı iş içinde eksiksiz tamamla.
- Geniş denetim veya temizlik istendiğinde dar aramalarla geçiştirme; ilgili dosyaları satır satır eksiksiz oku ve tek seferde temizle.
- Kullanıcı genel bir düzenleme/iyileştirme emri verdiğinde her küçük alt detay için tekrar onay bekleyip durma; gereken tüm proje içi düzenlemeleri bütüncül olarak tamamla ve doğrula. (Fiziksel silme onayı kuralı saklıdır; silme onayı alınmadan çıkarılacak dosyalar `NewTemp` ile taşınır.)
- Teknik olarak mantıksız, tekrarlı veya etkisiz bir gereksinim fark edildiğinde sessizce arka planda maskelemek yerine baştan açıkça belirt (ör. `font-weight` için `float` yapıp içeride `int`'e yuvarlamak veya eşanlamlı font adlarını eklemek).
- Değişiklikten önce bu prensiplerle çelişmediğini kontrol et; derleme başarısını tek başına kullanım doğrulaması sayma, değişen akışı canlı olarak doğrula.
