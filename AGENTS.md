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
- Keep all DOM/JS interop strictly inside the low-level `CoreElement` (`ElementHandle`) layer. Pages and higher-level components must not call `IJSRuntime` directly when a `CoreElement` capability can own the DOM interaction (such as scrolling, measuring, or focusing).
- Run `pwsh -File scripts/Inspect-Architecture.ps1` after changing root/style/identity wiring.
- Windows target is active; Android target framework stays commented out in `MyCoolPlayer/MyCoolPlayer.csproj` for later activation.

## Çalışma Bütünlüğü

- Bir sayfa, bileşen, font, paket veya özellik kaldırıldığında yalnızca tek bir dosyaya dokunup bırakma; `NavigationData.cs`, eşlikçi `Css.razor`, `MauiProgram.cs`, `.csproj`, yerelleştirme ve stil/düzen etkilerinin tamamını aynı iş içinde eksiksiz tamamla.
- Kullanıcı genel bir düzenleme/iyileştirme emri verdiğinde her küçük alt detay için tekrar onay bekleyip durma; gereken tüm proje içi düzenlemeleri bütüncül olarak tamamla ve doğrula. (Fiziksel silme onayı kuralı saklıdır; silme onayı alınmadan çıkarılacak dosyalar `NewTemp` ile taşınır.)
- Teknik olarak mantıksız, tekrarlı veya etkisiz bir gereksinim fark edildiğinde sessizce arka planda maskelemek yerine baştan açıkça belirt.
