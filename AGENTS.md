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
- Run `pwsh -File scripts/Inspect-Architecture.ps1` after changing root/style/identity wiring.
- Windows target is active; Android target framework stays commented out in `MyCoolPlayer/MyCoolPlayer.csproj` for later activation.
