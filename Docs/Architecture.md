# Shared application architecture

This template creates a .NET 10 MAUI Blazor host, Web host, WebAssembly client, shared Razor library and navigation source generator. It provides an architecture and reusable controls. It does not implement a finished account backend or a finished application's settings.

## Runtime path

MAUI App creates MainPage and its BlazorWebView. The browser mounts MainProject.UI.Routes. Web hosts use that same router. Routes selects MainLayout. MainLayout renders MainLayoutCss, the page body and optional AppBottomNav. It listens for navigation and OnThemeChanged through MainEvents, and releases subscriptions on disposal.

MainLayout cascades ThemeManager.Current. UI/_Imports makes ThemeComponent the default base of ordinary components and style companions. PageBase separately receives the same cascading palette because it derives from LayoutComponentBase. This makes palette changes reach existing child instances. Do not force a theme refresh by replacing the whole subtree with a changing key: that would discard page/input state. Theme-dependent control defaults are resolved while rendering rather than captured once during construction.

PageBase supplies shared page navigation/recovery behavior. Its RequireAuth and RequireOnboarding parameters are scaffolding, not server authorization. C# inheritance does not render the base Razor markup automatically. MainLayout renders PageBaseCss once for shared page styles; each page explicitly renders its own Css.razor companion.

Home demonstrates actual CoreCard, Stack, PrimaryButton, SecondaryButton and CoreModal composition. Its dialog opens and closes, including backdrop dismissal. The Settings example route displays the current palette; product preferences and persistence must be supplied for the actual application. The two routes match NavigationData and the generated constants. The root URL is an explicit Home alias.

## Design values

The architecture centralizes design decisions; it does not require the sample palette or acrylic appearance. Choose each new product's colors and density for its purpose. When connecting an existing approved UI to these centers, preserve its end-user appearance and behavior unless the user requests a visual change.

The physical UI/ThemeConstants folder uses the Constants.ThemeConstants namespace.

- AppTheme describes a palette: semantic foreground/background colors, surfaces, borders, status colors and optional general surface gradients.
- AppThemes supplies concrete palettes. Change these values for a new product instead of creating a separate palette in its stylesheet.
- ThemeManager.Current selects a palette. Apply emits OnThemeChanged through MainEvents.
- AppColors forwards semantic color access to the current palette.
- AppMeasures defines spacing, dimensions, typography, corner radii, borders, opacity, durations, layer order and spinner measurements.
- AppStyles builds common shadows, glows, acrylic surfaces, bar surfaces and the background from those C# values.

Css.razor components consume C# values directly. A separate CSS variable palette is not needed. Dynamic geometry is a different concern and may use calculated CSS properties without duplicating semantic theme values. Preserve explicit RGBA/ARGB conversion and source Rule comments.

MainLayoutCss owns root styles and the shared background. It is explicitly rendered by MainLayout. Component selectors are scoped by class naming, while their style components are rendered by their owners. A Name.razor.css file is not this template's style architecture.

## UI library

CoreButton owns general button behavior and style parameters. PrimaryButton, SecondaryButton, DangerButton, IconButton and BackButton specialize it. CoreInput owns Value/ValueChanged input binding. Extend the appropriate core control for missing attributes, events or input variants instead of introducing a second general-purpose control.

CoreCard owns content surfaces, click behavior, colors, gradients and optional acrylic. GlassCard and GradientCard specialize it. CoreModal owns dialog visibility, content and backdrop interaction. CoreChip, CoreSpinner and InfoPopover provide small status, loading and explanatory UI.

Stack centralizes flex direction, gap, alignment, wrapping and child padding. AcrylicBar centralizes bar surfaces. AppBottomNav consumes generated route constants; UiConstants.Navigation.ShowBottomNavigation defaults to false for the initial single-purpose shell. Enable it deliberately for actual multi-page navigation.

HeroFeedPanel is an optional Hero/Intro/Feed slot container. A page is not required to use that visual shape. Library controls may remain available without every page rendering every control.

## Navigation and events

NavigationData.Pages is the source generator's single input. NavigationGenerator creates NavigationConstants, including a route derived from each named tuple item and the optional bottom-navigation entries. Keep page Route attributes consistent with the generated routes. Do not create an independent navigation table.

MainEvents is the existing general event path. Feature-local state may have local events, but a new screen does not justify a second general event manager. Dispose subscriptions when their component/page lifetime ends. Empty platform bridge files do not provide implemented lifecycle integration.

## Optional modules and implementation status

AuthService, UserProfileService, UserProfileData, AuthGatePromptHost, Firebase package/configuration locations and user-related constants are optional. They preserve places and contracts for account applications. Current service scaffolds are not a working Firebase sign-in or database transport.

If the product has no users/accounts, remove account-specific services, models and UI at the start. If Firebase adds no value, remove its package and unused platform configuration files at the start. Clean references too. If those capabilities are later needed, recover the relevant source from the original template and implement the real provider inside the existing responsibilities.

Do not remove general layout, theme or control infrastructure simply because optional account functionality is absent. Conversely, retaining unused account code is not evidence that the architecture is being used.

## Hosts, resources and platform boundaries

MainProject contains shared rendering and application logic. MAUI, Web and Web.Client are adapters. Native APIs belong in the corresponding host/Platforms folder. Implement only the platform the user requested.

MAUI host Resources supply native icons, splash and fonts. MainProject/wwwroot supplies shared browser assets through the Razor class library path. The emoji font is linked from _content/MainProject/fonts and is restricted to emoji ranges; ordinary text retains its normal font fallback.

Lumina Theme Studio.html is a standalone palette tool, not a runtime component. It imports/exports colors, optional SurfaceGradients and AuroraStops. Its lack of an application reference is expected.

Constants/AppConstants is the existing identity and application-constant center. Reuse it when adding portable paths, settings or delivery helpers. Do not introduce another AppConstants in another namespace. zTests/Logger.cs is the existing global Logger; complete its required logging behavior instead of adding another logger.

## Verification

Inspect-Architecture.ps1 checks selected source connections: root style inclusion, page style companions, parallel scoped styles and duplicate identity classes. Passing it does not prove all UI behavior or all dependency reuse. Trace the affected rendered tree, style-value path, event lifetime and selected host. Test tools consume production contracts; they do not change lower layers to make a check pass.

The template was generated under a different project name and its shared Razor project compiled. Programmatic rendering verified real shared controls, root styles, palette propagation into child controls, preserved component state and the modal backdrop callback. Controlled disconnected-style and duplicate-identity fixtures were rejected by the inspection helper. These checks do not claim a native platform launch.

Shared controls also support native attribute forwarding, FocusAsync, multiline/standalone input, input/change callbacks and Standard/Compact/Bare presentations. These capabilities avoid replacing the shared controls for a product-specific flat interface. Compact colors default to existing semantic surfaces and may be supplied by a product palette.

CoreTooltip owns hover/focus timing in C# and uses CorePopup for anchored rendering. CoreModal and InfoPopover use this same surface with their own modal and click policies. MainLayout provides a per-layout PopupScope and PopupViewport; ordinary control tooltips share this scope. CoreButton, CoreInput and CoreSelect derive from CoreElement, exposing GetBoundsAsync, SetPositionAsync and FocusAsync for their designated native element. Components with several elements can compose ElementHandle instances. The small wwwroot/ui/element.js module only binds native references, reads geometry, projects positions and forwards viewport events. It does not own tooltip state. After binding, calls reuse an object reference rather than searching the page. Styles remain in explicit Css.razor companions and shared AppColors/AppMeasures/AppStyles.

CorePopup also accepts a typed PopupPoint for cursor/context-menu placement. Tooltip wait and fade defaults are1second and0.6seconds; PopupScope.ConfigureTooltips provides per-layout enablement and timing overrides. Tooltip pointer events update C# state without scheduling a render on every mouse move. CoreButtonClasses shares actual selector names between markup and Css.razor; Bare buttons reset native browser chrome with zero-specificity rules, preserving caller styles.

CoreHelp passes a ControlDescription through a C# cascading value so field controls share their explanation. Explicit data-tooltip content takes precedence over the field description; accessible labels remain available as fallback. Tooltip clicks prevent native label activation, allowing explanations inside form labels to be read without toggling the field.

## MyCoolPlayer Product Architecture Extensions

MyCoolPlayer builds on the template contracts without breaking or bloating the core primitives:

- **Theme and Color Center (`AppTheme`, `AppThemes`, `AppColors`, `AppStyles`):**
  - Four curated desktop studio palettes (`Compact Graphite`, `Keygen Terminal`, `Winamp Slate`, `Deep Charcoal`) live in `AppThemes.cs`.
  - Audio-culture semantic color roles (`CategoryKeygen`, `CategoryConsole`, `CategoryExotic`, `CategoryMidi`, `CategoryTelecom`, `CategoryLossless`, `ErrorSoft`, `ErrorLabel`, `SuccessSoft`, `TextOnBrightAccent`, plus 5 `Telemetry*` tokens for phase phosphor, teleport dots, wavetable/filter traces, and bitfield segments) are defined directly on `AppTheme` and forwarded through `AppColors` (all theme entries in `AppThemes.cs` use `Color.FromRgba`).
  - `HomeCss.razor` and all panel `Css.razor` companions contain zero hardcoded `#hex` or `rgba(...)` literals; translucent tokens use built-in `Microsoft.Maui.Graphics.Color.WithAlpha(...).ToRgbaHex(true)` plus `AppStyles.GetShadow`/`Scrim`.
- **Core Primitives vs Upper-Layer Controls & Strict JS Boundary:**
  - `UI/Elements/Core/` owns all general-purpose primitives and is the **only** UI layer allowed to import `Microsoft.JSInterop` or invoke JS (compiler-enforced by removing `@using Microsoft.JSInterop` from `UI/_Imports.razor` and scoping it solely to `UI/Elements/Core/_Imports.razor`): `CoreElement` / `ElementHandle`, `CoreButton`, `CoreInput`, `CoreSelect`, `CoreSlider` (+ `CoreSliderCss`, `CoreSliderClasses`), `CoreCheckBox` (+ `CoreCheckBoxCss`, `CoreCheckBoxClasses`), `CoreScrollContainer`, `CoreSurfaceHost` (window-root DnD & global keyboard shortcut bridge), `CoreCanvas` (multi-instance visualizer canvas lifecycle & 60 FPS rendering via `Map<canvasId, instance>`), `CoreModal`, `CorePopup` (`FastTrack` pointer mode + `AppMeasures.ZLayer.Tooltip = 2200`), `PopupViewport`, and `CoreTooltip`.
  - `CoreTooltip` cascades `ParentTooltip` so nested tooltips (e.g. a `StudioButton` inside a `.mcp-hdr-drag` header tooltip) suppress the ancestor tooltip and display only the innermost hovered target, close on pointer-down and any nested `capture: true` scroll, support `DelayMs`, `TrackPointer`, `PreferAbove`, and `Interactive`, and open immediately when dynamic text becomes ready while the pointer is inside.
  - Upper-layer reusable studio components (`UI/Elements/Buttons/StudioButton.razor`, `UI/Elements/Studio/StudioWindow.razor`, `StudioCoverArt.razor`, `StudioSeekBar.razor`, `StudioSearchBox.razor`, `StudioRemovableChip.razor`, `StudioMathCanvas.razor`), self-describing studio panels (`UI/Components/StudioWindowHeader.*`, `StudioToolbarZone.*`, `StudioContextMenuHost.razor`, `PlayerPanel.*`, `PlaylistsPanel.*`, `TracksPanel.*`, `EqualizerPanel.*`, `SettingsPanel.*`, `CulturePanel.*`, `InspectorTabView.*`, `ChipLabPanel.*`, `ChipTelemetryVisuals.razor`, `TrackerPanel.*`, plus modular tool/dialog panels `LibraryStatsPanel`, `PlaylistStatsPanel`, `HistoryPanel`, `QueuePanel`, `CommandPalettePanel`, `ShortcutsPanel`, `CompactDialogPanel`), `UI/Studio/*` controllers, and `UI/Pages/*` contain **zero** `IJSRuntime`/`Microsoft.JSInterop`/`[JSInvokable]` references, zero `eval(...)` calls, zero raw HTML `<button>`/`<input>`/`<select>` tags, and zero native HTML `title="..."` attributes; they communicate strictly through `CoreElement` C# methods and events, and pair explicit `NameCss.razor` companions with `PascalCase` `NameClasses.cs` constants.
- **Modular Stage, Studio Controllers & Service Boundaries:**
  - `Home` (`Home.razor` 569 lines + `Home.razor.cs` 388 lines, 957 lines total) operates as a **`0-Hz` stage coordinator**: it runs no periodic telemetry timer and renders only open `<StudioWindow>` panels plus `<StudioContextMenuHost />` in one Blazor circuit.
  - Panel-owned realtime telemetry loops are isolated to the panels that actually display them: `PlayerPanel` (`PlayerPanel.razor.cs`, isolated `22 ms` visualizer loop + ~5.5 Hz clock/seek/taskbar/SMTC tick via `StudioVisualizerDriver`), `TrackerPanel`, `ChipLabPanel` (`ChipLabPanel.razor.cs`), and `CulturePanel` (`CulturePanel.razor.cs`). All loops go dormant when silent or hidden.
  - Studio workflow orchestration lives in `UI/Studio/`: `StudioStageController` (window/layout/dock/panel actions), `StudioAudioController` (playback/EQ/visualizer/culture state), `StudioPlaylistController` (playlist/track UI operations & optimistic error rollback), `StudioContextMenus` + `StudioContextMenuService` (decoupled menu builder & popup state consumed by `StudioContextMenuHost`), `StudioHotkeyController` (keyboard shortcuts & palette), `StudioVisualizerDriver` (per-panel canvas payload helper), and `TrackTableColumns` (column catalog, visibility toggles, ordering, and persisted layout state).
  - Audio mixing is isolated inside `Services/Audio/MasterMixerPipe.cs` (48 kHz IEEE-float `IWaveProvider` using managed `float[]` buffers, crossfading, linear speed resampling, anti-pop micro-fades, NaN/Infinity sanitization, auto-RMS normalization, and soft limiting).
  - Playlist responsibilities are split across `PlaylistService` (state, locks, persistence), `PlaylistCurationService` (smart playlists, set operations, folder scanners, batch GUID audit/repair), `PlaylistExportService` (`.mcppl`, `.m3u8`, `.pls`, `.dpl`, HTML, JSON, CSV, Markdown, portable bundles, backup ZIPs), and `TrackSearchService` (stateless query operator evaluation); file sizes are cached on `TrackItem` (`EnsureFileSizeCached`) rather than hitting `FileInfo` during UI renders.
  - Native desktop stage wiring uses the compile-time `IPlatformStageHost` contract on `WindowHostBridge.Host` implemented by `WindowsHostService`, replacing untyped loose delegate coupling while retaining bridge forwarders for existing call sites.
  - Format culture dossier data lives as embedded JSON (`MainProject/Localization/CultureData/culture.{tr,en}.json`, 53 format entries / 134 extensions, 100% TR/EN parity, zero personal paths) served by `FormatCultureCatalog.cs` alongside `DemosceneNoteExtractor.cs`, `ModernTrackMetadataProbe.cs`, `TrackArtService.cs`, and `TrackSidecarService.cs`.
  - Track inspection, audio tags, GUID diagnostics, cultural encyclopedia, multi-file `.nfo`/`.diz` viewer (`CP437`/`UTF-8`), and synchronized lyrics are unified inside `CulturePanel` (`PanelCulture` / `"culture"` + `MainEvents.CultureTabRequested`); no separate `PanelInspector` or `PanelSidecar` window exists.
  - `MainEvents` acts as the typed event hub (`TrackStarted`, `AudioStateChanged`, `EqualizerChanged`, `TrackerChannelsChanged`, `TrackMetadataUpdated`, `TrackMediaEnriched`, `TrackIdentityUpdated`, `PlaylistsChanged`, `LayoutChanged`, `SettingsChanged`, `CultureTabRequested`) so each modular panel subscribes only to its own domain state.
  - Legacy `LibraryService.cs` and unused optional account/Firebase scaffold files have been removed; MyCoolPlayer is strictly playlist-centric with zero background library scanners.
- **CSharpProgram Infrastructure Standards:**
  - `MauiProgram.cs` verifies `ApplicationServices.Initialize().Succeeded` before continuing startup.
  - Both `MainProject/GlobalUsings.cs` and `MyCoolPlayer/GlobalUsings.cs` import `global using static Logger;` so every logging class uses local `const bool IsLogEnabled = true;` with direct `Log(..., isRun: IsLogEnabled)`.
  - Zero empty `catch {}` blocks remain across `MainProject` and `MyCoolPlayer/Platforms/Windows`.
  - Top-level UI file/export/import actions and background persistence workers (`ApplicationServices`, `LayoutService`, `PlaylistService`, `TrackIdentityService`, `TrackMetadataWriterService`, `NotesPanel`) coalesce rapid mutations through bounded single-reader `System.Threading.Channels.Channel<T>` queues (zero `System.Threading.Timer` disk writers), execute transient I/O retries through `Resilience.ExecuteResilientlyAsync` (`Polly` + `WaitAsync`), and surface recoverable failures with Retry, Rollback, Reveal in Folder, and Copy Diagnostics actions through `DialogWindowState.ReportOperationError` (`CompactDialogKind.OperationError` inside `CompactDialogPanel`).
  - `Strings.cs` (Turkish default) and `lang.en.xml` (English) maintain 100% key and placeholder parity (1,539 keys), covering all panels, context menus, command palette entries, modals, error recovery dialogs, settings, live bulk progress badges, error toasts, and native Windows tray menus.
  - `SystemFontService` loads asynchronously off the startup path (`EnsureLoadedAsync` + `FontsLoaded`) and caches parsed SFNT metadata in `AppCache\SystemFontsCache.json` keyed by system/user font directory timestamps with 3-tier recovery.
  - `SpectrumAnalyzer` and `Corrscope` operate with zero per-frame heap allocations and enter idle dormancy (`IsSilentRest` / `!WindowHostBridge.IsStageVisible`) alongside `PixelHitTestEngine` when playback is silent or the stage is minimized/hidden to tray.
- **Windows Per-Pixel Transparent Stage Host (`Platforms/Windows/WindowsHostService.cs` & `PixelHitTestEngine.cs`):**
  - A single `WorkArea`-sized WinUI 3 window (`TransparentSystemBackdrop` `Clear(0,0,0,0)` + `CoreWebView2Controller2.DefaultBackgroundColor = (0,0,0,0)` + `WS_POPUP | WS_MINIMIZEBOX | WS_SYSMENU` + offscreen 1x1 `DwmEnableBlurBehindWindow` alpha region) hosts all `<StudioWindow>` panels in one Blazor WebView circuit with `0 ms` open/close latency and zero `PanelPopOutPage` multi-WebView overhead.
  - `PixelHitTestEngine` captures the window via `Windows.Graphics.Capture` and maps only the 4-byte cursor pixel via ping-pong D3D11 staging textures at 100 Hz (`MinimumClickableAlpha = 255`): opaque panel pixels (`Alpha == 255`) receive clicks normally while empty stage and drop-shadow pixels (`Alpha < 255`) toggle `WS_EX_LAYERED | WS_EX_TRANSPARENT` for native click-through.
  - Keep `ExtendsContentIntoTitleBar = false` on both `Microsoft.UI.Xaml.Window` and `AppWindow.TitleBar`, collapse MAUI's `AppTitleBarContainer`/`AppTitleBar` visuals, suppress `WM_NCCALCSIZE`/`WM_NCPAINT`/`WM_NCUAHDRAW*`, guard `WM_SETTEXT`/`WM_SETICON` against classic `#BFCDDB` borders, and paint `BLACKNESS` `(0,0,0,0)` in `WM_ERASEBKGND`.
