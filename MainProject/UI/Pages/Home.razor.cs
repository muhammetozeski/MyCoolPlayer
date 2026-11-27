using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.UI.Components;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;
using MyCoolPlayer.MainProject.Services.Culture;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using MyCoolPlayer.MainProject.UI.Elements.Studio;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Pages;

/// <summary>
/// Modular zero-chrome WS_POPUP desktop surface host unified with template CoreButton/CoreInput/CoreModal/CorePopup controls,
/// pointer-driven cross-window drag &amp; Alt+Drag cloning, playback speed, sleep timer, history, smart sorting, and rich context menus.
/// </summary>
public partial class Home
{
    const bool IsLogEnabled = true;
    const string WindowDialogPanelClass = "WindowDialogPanel";
    const string WindowDialogScrollClass = "WindowDialogScroll";
    const string PlayerPassportGroupClass = "PlayerPassportGroup";
    const string PlayerPassportPillClass = "PlayerPassportPill";
    const string PlayerChipBadgeClass = "PlayerChipBadge";
    const int ScopeSampleWindow = 512;
    readonly record struct IndexedTrack(int Index, TrackItem Track);
    sealed record PlayerPassportState(string? PassportLabel, string? ChipBadgeLabel);

    sealed class ContextMenuState
    {
        public required PopupPoint AnchorPoint { get; init; }
        public string? Header { get; init; }
        public List<ContextMenuItem> Items { get; init; } = [];
    }

    sealed class ContextMenuItem
    {
        public string Label { get; init; } = string.Empty;
        public string? Shortcut { get; init; }
        public bool IsSeparator { get; init; }
        public bool IsSectionTitle { get; init; }
        public bool IsDanger { get; init; }
        public bool IsChecked { get; init; }
        public bool IsDisabled { get; init; }
        public Func<Task>? Action { get; init; }

        public static ContextMenuItem Sep() => new() { IsSeparator = true };
        public static ContextMenuItem Section(string title) => new() { IsSectionTitle = true, Label = title };
        public static ContextMenuItem Cmd(string label, Action action, string? shortcut = null, bool danger = false, bool isChecked = false, bool disabled = false) =>
            new() { Label = label, Shortcut = shortcut, IsDanger = danger, IsChecked = isChecked, IsDisabled = disabled, Action = () => { action(); return Task.CompletedTask; } };
        public static ContextMenuItem CmdAsync(string label, Func<Task> action, string? shortcut = null, bool danger = false, bool isChecked = false, bool disabled = false) =>
            new() { Label = label, Shortcut = shortcut, IsDanger = danger, IsChecked = isChecked, IsDisabled = disabled, Action = action };
    }

    /// <summary>Identifier of the modular panel hosted by this window (null defaults to the main Player deck).</summary>
    [Parameter] public string? SinglePanelId { get; set; }
    string ActivePanelId => string.IsNullOrWhiteSpace(SinglePanelId) ? LayoutService.PanelPlayer : SinglePanelId!;

    static readonly (string Id, Func<string> Label)[] VisualizerModes =
    [
        ("PrecisionBars", () => Strings.VizPrecisionBars),
        ("MirrorSpectrum", () => Strings.VizMirrorSpectrum),
        ("Oscilloscope", () => Strings.VizOscilloscope),
        ("RadialPulse", () => Strings.VizRadialPulse),
        ("KeygenPixels", () => "Keygen"),
        ("StereoMeters", () => "VU"),
        ("DualStudio", () => Strings.VizDualStudio),
        ("Spectrogram", () => Strings.VizSpectrogram),
        ("PhaseScope", () => "Faz"),
        ("StereoScope", () => "L/R"),
        ("phase-attractor", static () => Strings.VizPhaseAttractor),
        ("polar-wave", static () => Strings.VizPolarWave),
        ("corrscope", static () => Strings.VizCorrscope)
    ];

    static readonly (string Id, Func<string> Label)[] ChipLabPhaseVariants =
    [
        (StudioMathCanvas.VariantDelay, static () => Strings.VizPhaseModeDelay),
        (StudioMathCanvas.VariantDerivative, static () => Strings.VizPhaseModeDerivative),
        (StudioMathCanvas.VariantStereoXy, static () => Strings.VizPhaseModeStereoXy)
    ];

    PlaylistDocument? ActivePlaylist => PlaylistService.ActivePlaylist ?? PlaylistService.Playlists.FirstOrDefault();
    TrackItem? SelectedTrack => PlaylistService.SelectedTrack;

    string SearchQuery
    {
        get => PlaylistService.TrackSearchQuery;
        set => PlaylistService.SetTrackSearchQuery(value);
    }
    string PlaylistSearchQuery { get; set; } = string.Empty;
    string HistorySearchQuery { get; set; } = string.Empty;
    string SidecarSearchQuery { get; set; } = string.Empty;
    string NewPlaylistName { get; set; } = string.Empty;
    bool ShowNewPlaylistInput { get; set; }
    static volatile bool _isRepairing;
    static volatile bool _isAnalyzingLoudness;
    bool IsRepairing { get => _isRepairing; set => _isRepairing = value; }
    bool IsAnalyzingLoudness { get => _isAnalyzingLoudness; set => _isAnalyzingLoudness = value; }
    bool IsAlwaysOnTop
    {
        get => AppSettings.AlwaysOnTop.Value;
        set => AppSettings.AlwaysOnTop.Value = value;
    }

    string RenamePlaylistValue { get; set; } = string.Empty;
    string ActiveTrackSortKey { get; set; } = string.Empty;
    TrackItem? InspectedTrack { get; set; }
    TrackIdentityService.TrackGuidDiagnostics? InspectedGuidDiag { get; set; }
    string? InspectedCoverDataUri { get; set; }
    string InspectedFileSummary { get; set; } = string.Empty;
    string CommandPaletteQuery { get; set; } = string.Empty;
    string NewPresetName { get; set; } = string.Empty;
    int ActiveSettingsTab { get; set; }
    string NoteEditValue { get; set; } = string.Empty;
    string NamedBookmarkLabel { get; set; } = string.Empty;
    bool ShowTrackerSamples { get; set; }
    bool IsShellIntegrated { get; set; }
    string CacheSizeLabel { get; set; } = "0 KB";
    string[] AvailableSoundFonts => MidiSynthStream.GetAvailableSoundFonts();
    List<AudioEngine.AudioDeviceOption> AvailableOutputDevices { get; set; } = [];
    CoreInput? PaletteSearchInput;
    CoreInput? DialogPrimaryInput;
    int _syncedDialogRevision = -1;
    bool _pendingInputFocus;

    sealed record PaletteEntry(string Kind, string Title, string Subtitle, Func<Task> Run, TrackItem? Track = null);

    AudioFormatCategory? ActiveCategoryFilter => PlaylistService.ActiveCategoryFilter;
    bool OnlyMissingFilter => PlaylistService.OnlyMissingFilter;
    bool OnlyHighRatedFilter => PlaylistService.OnlyHighRatedFilter;
    bool HasActiveTrackFilter => ActiveCategoryFilter is not null || OnlyMissingFilter || OnlyHighRatedFilter;
    string ActiveTrackFilterLabel => OnlyMissingFilter ? "Eksik" : (OnlyHighRatedFilter ? "★4+" : (ActiveCategoryFilter is { } c ? GetCategoryShortName(c) : string.Empty));

    ContextMenuState? ActiveContextMenu { get; set; }

    string? ToastMessage { get; set; }
    CancellationTokenSource? _toastCts;

    string SelectedVisualizerMode
    {
        get => AppSettings.VisualizerMode.Value;
        set => AppSettings.VisualizerMode.Value = value;
    }
    float VisualizerSensitivity
    {
        get => AppSettings.VisualizerSensitivity.Value;
        set => AppSettings.VisualizerSensitivity.Value = value;
    }

    List<TrackItem> FilteredTracks { get; set; } = [];
    List<IndexedTrack> IndexedTracks { get; set; } = [];
    TimeSpan DisplayPosition { get; set; }
    TrackerSnapshot? LiveTracker { get; set; }
    TrackerRichSnapshot? LiveRichTracker { get; set; }

    CancellationTokenSource? _loopCts;
    Task? _loopTask;
    CoreCanvas? VisualizerCanvas;
    ChipLabPanel? _chipLabPanel;
    StudioSearchBox? TracksSearchBox;
    object VisualizerThemeConfig = new();
    bool _disposed;
    int _artExtractVersion;

    CulturePanelViewModel? CurrentCultureModel { get; set; }
    PlayerPassportState? CurrentPlayerPassport { get; set; }
    LoopPolicyConfig CurrentLoopPolicy { get; set; } = AudioEngine.BuildLoopPolicyFromSettings();
    AudioEngine.LoopPolicyStateSnapshot? CurrentLoopState { get; set; }
    string _cultureModelCacheKey = string.Empty;
    string _playerPassportCacheKey = string.Empty;

    IReadOnlyList<HardwareOptionSpec> LiveHardwareOptions { get; set; } = [];
    IReadOnlyList<HardwarePresetSpec> _chipLabPresets = [];
    IReadOnlyList<ChipChannelInfo> LiveChipChannels { get; set; } = [];
    int LiveActiveVoiceCount { get; set; }
    MathWaveTelemetrySnapshot? LiveMathTelemetry { get; set; }
    string SelectedChipLabCanvasMode { get; set; } = StudioMathCanvas.ModePhaseAttractor;
    string SelectedChipLabPhaseVariant { get; set; } = StudioMathCanvas.VariantDelay;
    string PlayerPhaseVariant { get; set; } = StudioMathCanvas.VariantDelay;
    string _chipLabOptionsCacheKey = string.Empty;
    bool _playerHadPerChannelScope;
    bool _chipLabHadPerChannelScope;
    readonly List<float[]> _scopeChannelBuffers = [];

    int SeekSliderValue
    {
        get
        {
            var dur = AudioEngine.Duration;
            if (dur <= TimeSpan.Zero) return 0;
            return (int)Math.Clamp(DisplayPosition.TotalSeconds / dur.TotalSeconds * 1000.0, 0, 1000);
        }
    }

    protected override void OnInitialized()
    {
        base.OnInitialized();
        PlaylistService.Initialize();
        LayoutService.Initialize();

        AudioEngine.StateChanged += HandleAudioStateChanged;
        PlaylistService.PlaylistsChanged += HandlePlaylistsChanged;
        PlaylistService.ActiveSelectionChanged += HandleActiveSelectionChanged;
        LayoutService.LayoutChanged += HandleLayoutChanged;
        WindowHostBridge.OpenWindowsChanged += HandleOpenWindowsChanged;
        DialogWindowState.StateChanged += HandleDialogStateChanged;
        LocManager.LanguageChanged += HandleLanguageChanged;
        MainEvents.OnDataChanged += HandleAppEvent;

        VisualizerThemeConfig = BuildJsTheme();

        if (ActivePanelId == LayoutService.PanelPlayer)
        {
            AudioEngine.MissingTrackEncountered += HandleMissingTrackEncountered;
            AudioEngine.TrackStarted += HandleTrackStartedRecord;
            WindowHostBridge.NativeFilesDropped += HandleNativeFilesDropped;
            WindowHostBridge.ExternalOpenPathsReceived += HandleExternalOpenPaths;
            WindowHostBridge.DebugKeyDispatched += HandleDebugKeyDispatched;
            DialogWindowState.ToastRequested += HandleToastRequested;
            ProcessStartupCommandLineArgs();
            CurrentLoopState = AudioEngine.GetLoopPolicyState();
            RefreshPlayerPassportState(forceRebuild: true);
        }

        if (ActivePanelId == LayoutService.PanelTracker)
        {
            RefreshTrackerSnapshots();
        }

        if (ActivePanelId == LayoutService.PanelCulture)
        {
            DisplayPosition = AudioEngine.Position;
            RefreshCultureState(forceRebuild: true);
        }

        if (ActivePanelId == LayoutService.PanelChipLab)
        {
            RefreshChipLabState(forceOptions: true);
        }

        if (ActivePanelId == LayoutService.PanelSettings)
        {
            AvailableOutputDevices = AudioEngine.GetOutputDevices();
            IsShellIntegrated = WindowsShellIntegrationService.IsRegistered();
            CacheSizeLabel = FormatFileSize(ComputeAppCacheMediaBytes());
        }

        SyncDialogStateForActivePanel();
        RefreshFilteredTracks();
    }

    static bool _startupArgsProcessed;
    void ProcessStartupCommandLineArgs()
    {
        if (_startupArgsProcessed) return;
        _startupArgsProcessed = true;
        string[] paths = Environment.GetCommandLineArgs()
            .Skip(1)
            .Select(a => a.Trim().Trim('"'))
            .Where(a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith("--", StringComparison.Ordinal) && (File.Exists(a) || Directory.Exists(a)))
            .ToArray();
        if (paths.Length == 0)
        {
            AudioEngine.RestoreLastSessionIfAvailable();
            return;
        }

        IngestDroppedOrPickedPaths(paths);
        string? firstAudio = paths.FirstOrDefault(p => File.Exists(p) && FormatCatalog.IsSupportedAudioFile(p));
        if (firstAudio is not null)
        {
            var item = ActivePlaylist?.Tracks.FirstOrDefault(t => string.Equals(t.FilePath, firstAudio, StringComparison.OrdinalIgnoreCase))
                ?? TrackItem.FromFilePath(firstAudio);
            _ = AudioEngine.PlayTrackAsync(item);
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && ActivePanelId is LayoutService.PanelPlayer or LayoutService.PanelTracker or LayoutService.PanelSidecar or LayoutService.PanelCulture or LayoutService.PanelChipLab)
        {
            _loopCts = new CancellationTokenSource();
            _loopTask = RunRealtimeLoopAsync(_loopCts.Token);
        }

        if (_pendingInputFocus)
        {
            _pendingInputFocus = false;
            try
            {
                if (ActivePanelId == LayoutService.PanelPalette && PaletteSearchInput is not null)
                    await PaletteSearchInput.FocusAsync();
                else if (ActivePanelId == LayoutService.PanelDialog && DialogPrimaryInput is not null)
                    await DialogPrimaryInput.FocusAsync();
            }
            catch (Exception ex)
            {
                Log($"Dialog input focus skipped: {ex.Message}", isRun: IsLogEnabled);
            }
        }
    }

    async Task RunRealtimeLoopAsync(CancellationToken ct)
    {
        int intervalMs = ActivePanelId switch
        {
            LayoutService.PanelPlayer => 22,
            LayoutService.PanelChipLab => 33,
            LayoutService.PanelTracker => 65,
            _ => 250
        };
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(intervalMs));
        int tick = 0;

        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (_disposed) break;
                tick++;

                if (ActivePanelId == LayoutService.PanelPlayer)
                {
                    AudioEngine.CheckAbLoopTick();
                    bool shouldDraw = AppSettings.VisualizerFps.Value > 30 || (tick % 2 == 0);
                    if (shouldDraw && !WindowHostBridge.IsPlayerShadeMode && VisualizerCanvas is { IsReady: true } canvas)
                    {
                        if (string.Equals(SelectedVisualizerMode, StudioMathCanvas.ModeCorrscope, StringComparison.OrdinalIgnoreCase))
                        {
                            await PushCorrscopeOrMasterFrameAsync(canvas.RenderChannelScopeAsync, canvas.RenderFrameAsync, isChipLab: false, ct);
                        }
                        else
                        {
                            _playerHadPerChannelScope = false;
                            bool includeStereo = string.Equals(SelectedVisualizerMode, StudioMathCanvas.ModePhaseAttractor, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(PlayerPhaseVariant, StudioMathCanvas.VariantStereoXy, StringComparison.OrdinalIgnoreCase);
                            var frame = AudioEngine.Spectrum.CaptureFrame(VisualizerSensitivity, AudioEngine.IsPlaying, includeStereoPhase: includeStereo);
                            await canvas.RenderFrameAsync(frame, ct);
                        }
                    }
                    if (tick % 8 == 0 && (AudioEngine.IsPlaying || AudioEngine.SleepTimerRemaining is not null))
                    {
                        DisplayPosition = AudioEngine.Position;
                        CurrentLoopState = AudioEngine.GetLoopPolicyState();
                        SyncTaskbarIndicator();
                        await InvokeAsync(StateHasChanged);
                    }
                }
                else if (ActivePanelId == LayoutService.PanelChipLab)
                {
                    if (tick % 2 == 0)
                        RefreshChipLabState();

                    if (_chipLabPanel?.MathCanvas is { IsReady: true } labCanvas)
                    {
                        if (string.Equals(SelectedChipLabCanvasMode, StudioMathCanvas.ModeCorrscope, StringComparison.OrdinalIgnoreCase))
                        {
                            await PushCorrscopeOrMasterFrameAsync(labCanvas.RenderChannelScopeAsync, labCanvas.RenderFrameAsync, isChipLab: true, ct);
                        }
                        else
                        {
                            _chipLabHadPerChannelScope = false;
                            bool includeStereo = string.Equals(SelectedChipLabCanvasMode, StudioMathCanvas.ModePhaseAttractor, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(SelectedChipLabPhaseVariant, StudioMathCanvas.VariantStereoXy, StringComparison.OrdinalIgnoreCase);
                            var frame = AudioEngine.Spectrum.CaptureFrame(VisualizerSensitivity, AudioEngine.IsPlaying, includeStereoPhase: includeStereo);
                            await labCanvas.RenderFrameAsync(frame, ct);
                        }
                    }
                    if (tick % 2 == 0)
                    {
                        await InvokeAsync(StateHasChanged);
                    }
                }
                else if (ActivePanelId == LayoutService.PanelCulture)
                {
                    var prevLoop = CurrentLoopState;
                    string prevCacheKey = _cultureModelCacheKey;
                    TimeSpan prevPos = DisplayPosition;

                    DisplayPosition = AudioEngine.Position;
                    RefreshCultureState(forceRebuild: false);

                    bool changed = AudioEngine.IsPlaying
                        || prevPos != DisplayPosition
                        || !string.Equals(prevCacheKey, _cultureModelCacheKey, StringComparison.Ordinal)
                        || !Equals(prevLoop, CurrentLoopState);
                    if (changed)
                    {
                        await InvokeAsync(StateHasChanged);
                    }
                }
                else if (ActivePanelId == LayoutService.PanelTracker)
                {
                    TrackerSnapshot? snap = AudioEngine.GetTrackerSnapshot();
                    TrackerRichSnapshot? rich = AudioEngine.GetRichTrackerSnapshot();
                    if (snap is not null || rich is not null || LiveTracker is not null || LiveRichTracker is not null)
                    {
                        LiveTracker = snap;
                        LiveRichTracker = rich;
                        await InvokeAsync(StateHasChanged);
                    }
                }
                else if (ActivePanelId == LayoutService.PanelSidecar && AudioEngine.IsPlaying && AudioEngine.ActiveSidecar is { IsSynced: true })
                {
                    DisplayPosition = AudioEngine.Position;
                    await InvokeAsync(StateHasChanged);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when panel closes or real-time loop is cancelled
        }
        catch (Exception ex)
        {
            Log($"Home[{ActivePanelId}] realtime loop stopped: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    static object BuildJsTheme() => new
    {
        primary = AppColors.Primary.ToRgbaHex(false),
        secondary = AppColors.PrimaryLight.ToRgbaHex(false),
        accent = AppColors.Accent.ToRgbaHex(false),
        success = AppColors.Success.ToRgbaHex(false),
        error = AppColors.Error.ToRgbaHex(false),
        bg = AppColors.BackgroundDeep.ToRgbaHex(false),
        textPrimary = AppColors.TextPrimary.ToRgbaHex(false),
        textSecondary = AppColors.TextSecondary.ToRgbaHex(false),
        textMuted = AppColors.TextMuted.ToRgbaHex(false),
        border = AppColors.GlassBorderDefault.ToRgbaHex(false),
        telemetryCyan = AppColors.TelemetryCyan.ToRgbaHex(false),
        telemetryAmber = AppColors.TelemetryAmber.ToRgbaHex(false),
        telemetryEmerald = AppColors.TelemetryEmerald.ToRgbaHex(false),
        telemetryMagenta = AppColors.TelemetryMagenta.ToRgbaHex(false),
        telemetryDim = AppColors.TelemetryDim.ToRgbaHex(false),
        showPeaks = AppSettings.VisualizerPeakHold.Value
    };

    static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    static string ToHeaderUpper(string text) =>
        text.ToUpper(LocManager.Current == "tr" ? TurkishCulture : CultureInfo.InvariantCulture);

    static string GetPanelTitle(string id) => id switch
    {
        LayoutService.PanelPlayer => "MYCOOLPLAYER",
        LayoutService.PanelPlaylists => Strings.PanelPlaylistsTitle,
        LayoutService.PanelTracks => Strings.PanelTracksTitle,
        LayoutService.PanelTracker => Strings.PanelTrackerTitle,
        LayoutService.PanelEq => Strings.PanelEqTitle,
        LayoutService.PanelCulture => Strings.PanelCultureTitle,
        LayoutService.PanelChipLab => Strings.PanelChipLabTitle,
        LayoutService.PanelSettings => Strings.PanelSettingsTitle,
        LayoutService.PanelLibraryStats => ToHeaderUpper(Strings.LibraryOverviewTitle),
        LayoutService.PanelPlaylistStats => ToHeaderUpper(DialogWindowState.StatsPlaylist?.Name ?? Strings.PanelPlaylistsTitle),
        LayoutService.PanelHistory => "SON ÇALINANLAR",
        LayoutService.PanelQueue => "SIRADAKİ ÇAL",
        LayoutService.PanelInspector => "PARÇA BİLGİSİ & GUID",
        LayoutService.PanelPalette => "KOMUT & PARÇA PALETİ",
        LayoutService.PanelShortcuts => ToHeaderUpper(Strings.ShortcutsTitle),
        LayoutService.PanelSidecar => AudioEngine.ActiveSidecar is { } sc ? Path.GetFileName(sc.FilePath) : "YAN DOSYA",
        LayoutService.PanelDialog => DialogWindowState.ActiveDialog switch
        {
            CompactDialogKind.MissingTrackRepair => ToHeaderUpper(Strings.MissingTrackTitle),
            CompactDialogKind.RenamePlaylist => ToHeaderUpper(Strings.RenamePlaylistTitle),
            CompactDialogKind.TrackNote => ToHeaderUpper(Strings.NotesTagsTitle),
            CompactDialogKind.TrackMetadata => ToHeaderUpper(Strings.EditTitleArtistTitle),
            CompactDialogKind.NamedBookmark => "İSİMLİ YER İMİ",
            _ => "DİYALOG"
        },
        _ => ToHeaderUpper(id)
    };

    static MarkupString GetPanelIcon(string id) => id switch
    {
        LayoutService.PanelPlayer => AppIcons.Bolt(13),
        LayoutService.PanelPlaylists => AppIcons.ListMusic(13),
        LayoutService.PanelTracks => AppIcons.Music(13),
        LayoutService.PanelTracker => AppIcons.Tracker(13),
        LayoutService.PanelEq => AppIcons.Equalizer(13),
        LayoutService.PanelCulture => AppIcons.Culture(13),
        LayoutService.PanelChipLab => AppIcons.ChipLab(13),
        LayoutService.PanelSettings => AppIcons.Settings(13),
        LayoutService.PanelLibraryStats => AppIcons.ListMusic(13),
        LayoutService.PanelPlaylistStats => AppIcons.ListMusic(13),
        LayoutService.PanelHistory => AppIcons.Music(13),
        LayoutService.PanelQueue => AppIcons.ListMusic(13),
        LayoutService.PanelInspector => AppIcons.Music(13),
        LayoutService.PanelPalette => AppIcons.Bolt(13),
        LayoutService.PanelShortcuts => AppIcons.Bolt(13),
        LayoutService.PanelSidecar => AppIcons.Music(13),
        LayoutService.PanelDialog => AppIcons.Edit(13),
        _ => AppIcons.Bolt(13)
    };

    static bool IsWindowOpen(string panelId) => WindowHostBridge.IsPanelWindowOpen?.Invoke(panelId) ?? false;
    static void OpenPanel(string panelId) => WindowHostBridge.OpenPanelWindow?.Invoke(panelId);
    void ToggleWindow(string panelId) => WindowHostBridge.TogglePanelWindow?.Invoke(panelId);
    static void ToggleEphemeralWindow(string panelId, Action openAction)
    {
        if (IsWindowOpen(panelId))
            WindowHostBridge.ClosePanelWindow?.Invoke(panelId);
        else
            openAction();
    }
    static void OpenHistoryWindow() => DialogWindowState.OpenHistory();
    static void OpenQueueWindow() => DialogWindowState.OpenQueue();
    static void OpenShortcutsWindow() => DialogWindowState.OpenShortcuts();
    static void OpenSidecarWindow() => DialogWindowState.OpenSidecar();
    void BeginDragCurrentWindow() => WindowHostBridge.BeginPanelInteraction?.Invoke(ActivePanelId, WindowHostBridge.HitCaption);
    void BeginResize(uint hit) => WindowHostBridge.BeginPanelInteraction?.Invoke(ActivePanelId, hit);
    void EndCurrentWindowInteraction() => WindowHostBridge.EndPanelInteraction?.Invoke();
    void CloseCurrentWindow() => WindowHostBridge.ClosePanelWindow?.Invoke(ActivePanelId);
    void MinimizeAllWindows() => WindowHostBridge.MinimizeAllWindows?.Invoke();
    void TogglePlayerShadeMode() => WindowHostBridge.TogglePlayerShadeMode?.Invoke();
    void ArrangeWindows() { WindowHostBridge.ArrangeDefaultWindows?.Invoke(); ShowToast("Pencereler hizalandı"); }
    void ResetToolbarZones() { LayoutService.ResetZonesToDefault(); ShowToast("Butonlar varsayılana sıfırlandı"); }

    #region Pointer-Driven Cross-Window Drag & Alt+Drag Cloning
    void ToggleCustomizeMode()
    {
        LayoutService.SetCustomizeMode(!LayoutService.CustomizeMode);
        ShowToast(LayoutService.CustomizeMode ? "Özelleştirme açık: Sürükle=Taşı · Alt+Sürükle=Kopyala" : "Özelleştirme kapatıldı");
    }

    void ToggleCloneDragMode()
    {
        LayoutService.SetCloneDragMode(!LayoutService.CloneDragMode);
        ShowToast(LayoutService.CloneDragMode ? "Sürükleme modu: Kopyala" : "Sürükleme modu: Taşı");
    }

    /// <summary>Starts a cross-window pointer drag initiated by <see cref="CoreSurfaceHost"/>.</summary>
    void StartPointerDrag(string payloadJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(payloadJson);
            var r = doc.RootElement;
            var payload = new CrossWindowDragPayload(
                Kind: r.TryGetProperty("kind", out var k) ? k.GetString() ?? "" : "",
                SourcePanel: ActivePanelId,
                Zone: r.TryGetProperty("zone", out var z) ? z.GetString() ?? "" : "",
                InstanceId: r.TryGetProperty("instanceId", out var i) ? i.GetString() ?? "" : "",
                ActionId: r.TryGetProperty("actionId", out var a) ? a.GetString() ?? "" : "",
                Index: r.TryGetProperty("index", out var ix) ? ix.GetInt32() : -1,
                ItemId: r.TryGetProperty("itemId", out var id) ? id.GetString() ?? "" : "",
                FilePath: r.TryGetProperty("filePath", out var fp) ? fp.GetString() ?? "" : "",
                DisplayLabel: r.TryGetProperty("label", out var lb) ? lb.GetString() ?? "" : "");

            WindowHostBridge.BeginCrossWindowDrag?.Invoke(payload);
        }
        catch (Exception ex)
        {
            Log($"StartPointerDrag error: {ex.Message}", isRun: IsLogEnabled);
        }
    }
    #endregion


    #region Action Execution
    bool IsActionActive(string actionId) => actionId switch
    {
        "shuffle" => AudioEngine.Shuffle,
        "repeat" => AudioEngine.Repeat != RepeatMode.Off,
        "ab-loop" => AudioEngine.LoopA is not null,
        "mute" => AudioEngine.IsMuted,
        "dim" => AudioEngine.IsDimmed,
        "eq-cycle" => AudioEngine.Equalizer.Enabled && !AudioEngine.Equalizer.Bypassed,
        "speed-reset" => MathF.Abs(AudioEngine.PlaybackSpeed - 1.0f) > 0.01f,
        "skip-silence" => AppSettings.SkipSilenceEnabled.Value,
        "stop-after" => AudioEngine.StopAfterCurrentTrack,
        "toggle-playlists" => IsWindowOpen(LayoutService.PanelPlaylists),
        "toggle-tracks" => IsWindowOpen(LayoutService.PanelTracks),
        "toggle-tracker" => IsWindowOpen(LayoutService.PanelTracker),
        "toggle-eq" => IsWindowOpen(LayoutService.PanelEq),
        "toggle-culture" => IsWindowOpen(LayoutService.PanelCulture),
        "toggle-chiplab" => IsWindowOpen(LayoutService.PanelChipLab),
        "always-top" => IsAlwaysOnTop,
        "settings" => IsWindowOpen(LayoutService.PanelSettings),
        "shade-mode" => WindowHostBridge.IsPlayerShadeMode,
        "command-palette" => IsWindowOpen(LayoutService.PanelPalette),
        "shortcuts" => IsWindowOpen(LayoutService.PanelShortcuts),
        "history" => IsWindowOpen(LayoutService.PanelHistory),
        "queue-mgr" => IsWindowOpen(LayoutService.PanelQueue),
        "track-inspector" => IsWindowOpen(LayoutService.PanelInspector),
        "library-stats" => IsWindowOpen(LayoutService.PanelLibraryStats),
        _ => false
    };

    Task ExecuteActionAsync(string actionId) => actionId switch
    {
        "play" => RunAction(TogglePlayPause),
        "stop" => RunAction(StopPlayback),
        "prev" => PreviousTrackAsync(),
        "next" => NextTrackAsync(),
        "shuffle" => RunAction(ToggleShuffle),
        "repeat" => RunAction(CycleRepeat),
        "ab-loop" => RunAction(() => AudioEngine.CycleAbLoop()),
        "mute" => RunAction(ToggleMute),
        "add-files" => AddAudioFilesAsync(),
        "add-folder" => AddFolderFilesAsync(),
        "open-playlist" => ImportExternalPlaylistAsync(),
        "new-playlist" => RunAction(ToggleNewPlaylistBox),
        "repair-all" => RepairAllPlaylistsAsync(),
        "dedup" => RunAction(DeduplicateActivePlaylist),
        "export-m3u8" => ExportPlaylistM3u8Async(ActivePlaylist),
        "toggle-playlists" => RunAction(() => ToggleWindow(LayoutService.PanelPlaylists)),
        "toggle-tracks" => RunAction(() => ToggleWindow(LayoutService.PanelTracks)),
        "toggle-tracker" => RunAction(() => ToggleWindow(LayoutService.PanelTracker)),
        "toggle-eq" => RunAction(() => ToggleWindow(LayoutService.PanelEq)),
        "toggle-culture" => RunAction(() => ToggleWindow(LayoutService.PanelCulture)),
        "toggle-chiplab" => RunAction(() => ToggleWindow(LayoutService.PanelChipLab)),
        "always-top" => RunAction(ToggleAlwaysOnTop),
        "settings" => RunAction(() => ToggleWindow(LayoutService.PanelSettings)),
        "shade-mode" => RunAction(TogglePlayerShadeMode),
        "command-palette" => RunAction(OpenCommandPalette),
        "add-bookmark" => RunAction(AddCurrentTrackBookmark),
        "undo-playlist" => RunAction(UndoLastPlaylistAction),
        "shortcuts" => RunAction(() => ToggleEphemeralWindow(LayoutService.PanelShortcuts, OpenShortcutsWindow)),
        "track-inspector" => RunAction(() => { var t = AudioEngine.CurrentTrack ?? SelectedTrack; if (t is not null) OpenTrackInspector(t); else ShowToast("Önce bir parça seç veya çal"); }),
        "subsong-prev" => RunAction(() => AudioEngine.StepSubsong(-1)),
        "subsong-next" => RunAction(() => AudioEngine.StepSubsong(+1)),
        "arrange-windows" => RunAction(ArrangeWindows),
        "random-jump" => PlayRandomDiscoveryAsync(),
        "history" => RunAction(() => ToggleEphemeralWindow(LayoutService.PanelHistory, OpenHistoryWindow)),
        "queue-mgr" => RunAction(() => ToggleEphemeralWindow(LayoutService.PanelQueue, OpenQueueWindow)),
        "named-bookmark" => RunAction(OpenNamedBookmarkDialog),
        "analyze-loudness" => AnalyzePlaylistLoudnessFromMenuAsync(ActivePlaylist),
        "library-stats" => RunAction(OpenLibraryOverviewModal),
        "ab-wav" => ExportTrackToWavAsync(AudioEngine.CurrentTrack, AudioEngine.LoopA, AudioEngine.LoopB),
        "random-active" => PlayRandomInActivePlaylistAsync(),
        "dim" => RunAction(ToggleDim),
        "eq-cycle" => RunAction(() => CycleEqPreset(1)),
        "speed-reset" => RunAction(() => SetPlaybackSpeed(1.0f)),
        "skip-silence" => RunAction(ToggleSkipSilence),
        "theme-cycle" => CycleThemeAsync(1),
        "stop-after" => RunAction(ToggleStopAfterCurrentTrack),
        "focus-mode" => RunAction(ToggleFocusMode),
        "sleep-cycle" => RunAction(() => CycleSleepTimer()),
        "waveform-toggle" => RunAction(ToggleSeekWaveform),
        "auto-rms" => RunAction(ToggleAutoNormalizeLoudness),
        "reverse-pl" => RunAction(() => { if (ActivePlaylist is { } ap) { PlaylistService.SortTracks(ap, "reverse"); ShowToast($"'{ap.Name}' sırası tersine çevrildi (Ctrl+Z)"); } }),
        _ => Task.CompletedTask
    };

    static Task RunAction(Action action) { action(); return Task.CompletedTask; }
    #endregion

    #region Reactive Subscriptions & Filtering
    string FormatFilteredTotalDuration()
    {
        double totalSec = 0;
        foreach (var t in FilteredTracks)
        {
            if (t.DurationSeconds > 0) totalSec += t.DurationSeconds;
        }
        return totalSec >= 1.0 ? TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec)) : string.Empty;
    }

    string BuildFilteredHeaderTooltip()
    {
        int cnt = FilteredTracks.Count;
        int guidCnt = 0, ratedCnt = 0;
        foreach (var t in FilteredTracks)
        {
            if (!string.IsNullOrWhiteSpace(t.TrackGuid)) guidCnt++;
            if (t.Rating >= 4) ratedCnt++;
        }
        string dur = FormatFilteredTotalDuration();
        string durPart = string.IsNullOrEmpty(dur) ? string.Empty : $" · {dur}";
        string ratePart = ratedCnt > 0 ? $" · ★4+: {ratedCnt}" : string.Empty;
        return $"Tıkla: Playlist İstatistikleri & Dağılım ({cnt} parça{durPart} · {guidCnt} GUID{ratePart})";
    }

    static string FormatUpNextTotalDuration()
    {
        double totalSec = 0;
        foreach (var t in AudioEngine.UpNextQueue)
        {
            if (t.DurationSeconds > 0) totalSec += t.DurationSeconds;
        }
        return totalSec >= 1.0 ? TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec)) : string.Empty;
    }

    static string BuildUpNextTooltip()
    {
        var q = AudioEngine.UpNextQueue;
        if (q.Count == 0) return "Sıradaki Çal Kuyruğu boş";
        string dur = FormatUpNextTotalDuration();
        string head = string.IsNullOrEmpty(dur) ? $"Sıradaki ({q.Count} parça)" : $"Sıradaki ({q.Count} parça · {dur})";
        string preview = string.Join(" → ", q.Take(3).Select((t, i) => $"{i + 1}. {t.DisplayTitle}"));
        if (q.Count > 3) preview += $" (+{q.Count - 3})";
        return $"{head}: {preview} · Sol Tık: Yönet · Sağ Tık: Menü";
    }

    async Task SelectEdgeTrackAsync(bool top)
    {
        if (IndexedTracks.Count == 0) return;
        int idx = top ? 0 : IndexedTracks.Count - 1;
        var target = IndexedTracks[idx].Track;
        PlaylistService.SetSelectedTrack(target);
        try
        {
            if (TracksScrollElement is not null)
                await TracksScrollElement.ScrollToCenterAsync(idx * AppStyles.TrackRowHeightPx);
        }
        catch (Exception ex) { Log($"ScrollToCenterAsync failed: {ex.Message}", isRun: IsLogEnabled); }
        ShowToast(top ? $"Liste başı: {target.DisplayTitle}" : $"Liste sonu: {target.DisplayTitle}");
    }

    static (string Path, string Name, double PosSec)? GetResumableLastTrackInfo()
    {
        string path = AppSettings.LastTrackPath.Value;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        return (path, Path.GetFileNameWithoutExtension(path), AppSettings.LastTrackPositionSec.Value);
    }

    async Task ResumeLastTrackNowAsync()
    {
        var info = GetResumableLastTrackInfo();
        if (info is null) return;
        double targetSec = info.Value.PosSec;
        var existing = PlaylistService.Playlists
            .SelectMany(p => p.Tracks)
            .FirstOrDefault(t => string.Equals(t.FilePath, info.Value.Path, StringComparison.OrdinalIgnoreCase));
        var track = existing ?? TrackItem.FromFilePath(info.Value.Path);
        await AudioEngine.PlayTrackAsync(track);
        if (targetSec >= 2.0 && AudioEngine.CanSeek && AudioEngine.Duration.TotalSeconds > targetSec + 1.0)
            AudioEngine.Seek(TimeSpan.FromSeconds(targetSec));
        ShowToast($"Devam ediliyor: {track.DisplayTitle}");
    }

    void RefreshFilteredTracks()
    {
        if (ActivePlaylist is null)
        {
            FilteredTracks = [];
            IndexedTracks = [];
            return;
        }

        string q = SearchQuery.Trim();
        List<IndexedTrack> indexed = [];
        List<TrackItem> filtered = [];

        for (int i = 0; i < ActivePlaylist.Tracks.Count; i++)
        {
            var t = ActivePlaylist.Tracks[i];
            if (OnlyMissingFilter && !t.IsMissing) continue;
            if (OnlyHighRatedFilter && t.Rating < 4) continue;
            if (ActiveCategoryFilter is { } cat && t.Category != cat) continue;
            if (q.Length > 0 && !TrackSearchService.MatchesQuery(t, q))
                continue;
            filtered.Add(t);
            indexed.Add(new IndexedTrack(i, t));
        }

        FilteredTracks = filtered;
        IndexedTracks = indexed;
    }

    void OnHeaderWheel(WheelEventArgs e)
    {
        if (!e.AltKey) return;
        int delta = e.DeltaY < 0 ? 5 : -5;
        int next = Math.Clamp(AppSettings.WindowOpacity.Value + delta, 70, 100);
        if (next != AppSettings.WindowOpacity.Value)
            SetWindowOpacity(next);
    }

    void OnInspectorTitleClick(MouseEventArgs e, TrackItem tr)
    {
        if (e.ShiftKey)
        {
            long sz = TrackSearchService.TryGetFileSize(tr);
            string szStr = sz >= 0 ? FormatFileSize(sz) : "Eksik";
            string brStr = sz >= 0 && tr.DurationSeconds > 1 ? $" · {(int)Math.Round(sz * 8.0 / tr.DurationSeconds / 1000.0)} kbps" : "";
            string guidStr = !string.IsNullOrEmpty(tr.TrackGuid) ? $" · {TrackIdentityService.FormatDelimitedGuid(tr.TrackGuid)}" : "";
            string artistStr = !string.IsNullOrWhiteSpace(tr.Artist) ? $" — {tr.Artist}" : "";
            string summary = $"{tr.DisplayTitle}{artistStr} [{tr.FormatBadge} · {tr.FormattedDuration} · {szStr}{brStr}{guidStr}] — {tr.FilePath}";
            WindowHostBridge.CopyTextToClipboard?.Invoke(summary);
            ShowToast("Teknik özet panoya kopyalandı");
            return;
        }
        CopyTrackNamesToClipboard([tr]);
    }

    async Task RunUiBoundaryAsync(string operationName, Func<Task> action)
    {
        var result = await RunSafelyAsync(async _ =>
        {
            await action();
        }, operationName: operationName);

        if (!result.Succeeded)
            ShowToast(string.Format(Strings.OperationFailedFormat, operationName, result.Error?.Message ?? "?"));
    }

    void ShowToast(string message)
    {
        if (LayoutService.IsEphemeralPanel(ActivePanelId))
            DialogWindowState.RequestToast(message);
        ShowLocalToast(message);
    }

    void ShowLocalToast(string message)
    {
        ToastMessage = message;
        var prev = Interlocked.Exchange(ref _toastCts, new CancellationTokenSource());
        try { prev?.Cancel(); } catch (ObjectDisposedException) { }
        prev?.Dispose();
        var cts = _toastCts;
        if (cts is null || _disposed) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2400, cts.Token);
                if (!_disposed)
                    await InvokeAsync(() => { if (!_disposed) { ToastMessage = null; StateHasChanged(); } });
            }
            catch (OperationCanceledException)
            {
                // Expected when a newer toast replaces the previous one
            }
            catch (Exception ex)
            {
                Log($"Toast auto-hide failed: {ex.Message}", isRun: IsLogEnabled);
            }
        });
    }

    void HandleToastRequested(string message) => SafeUiInvoke(() => { ShowLocalToast(message); StateHasChanged(); });

    void SyncDialogStateForActivePanel()
    {
        if (_syncedDialogRevision == DialogWindowState.Revision) return;
        _syncedDialogRevision = DialogWindowState.Revision;

        switch (ActivePanelId)
        {
            case LayoutService.PanelInspector:
                var target = DialogWindowState.InspectedTrack ?? AudioEngine.CurrentTrack ?? SelectedTrack;
                if (target is not null)
                    LoadInspectedTrackDetails(target);
                else
                    ClearInspectedTrackDetails();
                break;

            case LayoutService.PanelPalette:
                CommandPaletteQuery = string.Empty;
                PaletteSelectedIndex = 0;
                _pendingInputFocus = true;
                break;

            case LayoutService.PanelDialog:
                switch (DialogWindowState.ActiveDialog)
                {
                    case CompactDialogKind.RenamePlaylist:
                        RenamePlaylistValue = DialogWindowState.PrimaryInputText;
                        _pendingInputFocus = true;
                        break;
                    case CompactDialogKind.TrackNote:
                        NoteEditValue = DialogWindowState.PrimaryInputText;
                        _pendingInputFocus = true;
                        break;
                    case CompactDialogKind.TrackMetadata:
                        MetaEditTitle = DialogWindowState.PrimaryInputText;
                        MetaEditArtist = DialogWindowState.SecondaryInputText;
                        _pendingInputFocus = true;
                        break;
                    case CompactDialogKind.NamedBookmark:
                        NamedBookmarkLabel = DialogWindowState.PrimaryInputText;
                        _pendingInputFocus = true;
                        break;
                }
                break;
        }
    }

    void HandleDialogStateChanged() => SafeUiInvoke(() => { SyncDialogStateForActivePanel(); StateHasChanged(); });

    void SafeUiInvoke(Action action)
    {
        if (_disposed) return;
        _ = InvokeAsync(() =>
        {
            if (_disposed) return;
            try { action(); }
            catch (Exception ex) { Log($"Home[{ActivePanelId}] UI update failed: {ex.Message}", isRun: IsLogEnabled); }
        });
    }

    void HandleAudioStateChanged() => SafeUiInvoke(() =>
    {
        DisplayPosition = AudioEngine.Position;
        if (ActivePanelId == LayoutService.PanelPlayer)
        {
            CurrentLoopState = AudioEngine.GetLoopPolicyState();
            RefreshPlayerPassportState(forceRebuild: false);
        }
        else if (ActivePanelId == LayoutService.PanelCulture)
        {
            RefreshCultureState(forceRebuild: false);
        }
        else if (ActivePanelId == LayoutService.PanelChipLab)
        {
            RefreshChipLabState(forceOptions: true);
        }
        else if (ActivePanelId == LayoutService.PanelTracker)
        {
            RefreshTrackerSnapshots();
        }
        SyncTaskbarIndicator();
        StateHasChanged();
    });

    #region Tracker Panel Bridge

    /// <summary>Refreshes both the legacy <see cref="LiveTracker"/> and rich <see cref="LiveRichTracker"/> snapshots together.</summary>
    void RefreshTrackerSnapshots()
    {
        LiveTracker = AudioEngine.GetTrackerSnapshot();
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    /// <summary>Synchronizes the tracker sample/instrument drawer flag with the tracker context menu state.</summary>
    /// <param name="showSamples">True when the instrument/sample drawer is active.</param>
    void HandleTrackerShowSamplesChanged(bool showSamples) => ShowTrackerSamples = showSamples;

    /// <summary>Copies the active tracker's concise technical summary to the clipboard.</summary>
    void HandleTrackerCopyTechSummary()
    {
        if (LiveTracker is { } trk)
        {
            CopyTrackerTechSummary(trk);
            return;
        }

        if (LiveRichTracker is { } rich)
        {
            string title = AudioEngine.CurrentTrack?.DisplayTitle ?? rich.SongTitle;
            string summary = $"{title} [{rich.TrackerType} · ORD {rich.CurrentOrder:D2}/{rich.TotalOrders:D2} · PAT {rich.CurrentPattern:D2} · {rich.Bpm:F0} BPM · SPD {rich.Speed} · {rich.ChannelCount} CH · {FormatTrackerInterp(AppSettings.TrackerInterpolation.Value)}]";
            WindowHostBridge.CopyTextToClipboard?.Invoke(summary);
            ShowToast("Tracker teknik özeti panoya kopyalandı");
        }
    }

    /// <summary>Copies the visible pattern rows as ASCII, preserving all uncapped channels when <see cref="LiveRichTracker"/> is active.</summary>
    void HandleTrackerCopyPattern()
    {
        if (LiveRichTracker is { VisibleRows.Count: > 0 } rich)
        {
            string title = AudioEngine.CurrentTrack?.DisplayTitle ?? rich.SongTitle;
            StringBuilder sb = new();
            sb.AppendLine($"{title} | {rich.TrackerType} | ORD {rich.CurrentOrder:D2}/{rich.TotalOrders:D2} PAT {rich.CurrentPattern:D2} | {rich.Bpm:F0} BPM SPD {rich.Speed} | {rich.ChannelCount} CH");
            foreach (TrackerRichRow row in rich.VisibleRows)
            {
                sb.Append(row.IsCurrent ? '>' : ' ').Append(row.RowNumber.ToString("X2", CultureInfo.InvariantCulture));
                foreach (TrackerRichCell cell in row.Cells)
                {
                    sb.Append(" | ").Append(cell.Note).Append(' ').Append(cell.Instrument);
                    if (!string.IsNullOrEmpty(cell.Volume) && cell.Volume != "..")
                        sb.Append(' ').Append(cell.Volume);
                    sb.Append(' ').Append(cell.Effect);
                    if (!string.IsNullOrEmpty(cell.Fx2))
                        sb.Append(' ').Append(cell.Fx2);
                }
                sb.AppendLine();
            }
            WindowHostBridge.CopyTextToClipboard?.Invoke(sb.ToString().TrimEnd());
            ShowToast($"Pattern matrisi kopyalandı ({rich.VisibleRows.Count} satır)");
            return;
        }

        CopyTrackerPatternAscii(LiveTracker);
    }

    /// <summary>Steps the tracker sequence order and synchronizes both snapshots.</summary>
    /// <param name="delta">Signed order offset.</param>
    void HandleTrackerStepOrder(int delta)
    {
        StepTrackerOrder(delta);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    /// <summary>Jumps directly to a zero-based sequence order and refreshes both tracker snapshots.</summary>
    /// <param name="order">Zero-based target order index.</param>
    void HandleTrackerJumpOrder(int order)
    {
        if (AudioEngine.JumpTrackerOrder(order))
        {
            RefreshTrackerSnapshots();
            ShowToast(order == 0 ? "Pattern başa sarıldı: ORD 00" : $"Pattern atlandı: ORD {order:D2}");
            StateHasChanged();
        }
    }

    /// <summary>Toggles mute on a tracker channel and synchronizes both snapshots.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    void HandleTrackerToggleMute(int channelIndex)
    {
        ToggleTrackerChannelMute(channelIndex);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    /// <summary>Solos a tracker channel and synchronizes both snapshots.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    void HandleTrackerToggleSolo(int channelIndex)
    {
        SoloTrackerChannel(channelIndex);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    /// <summary>Inverts all tracker channel mutes and synchronizes both snapshots.</summary>
    void HandleTrackerInvertMutes()
    {
        InvertTrackerChannelMutes();
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    /// <summary>Unmutes all tracker channels and synchronizes both snapshots.</summary>
    void HandleTrackerResetMutes()
    {
        UnmuteAllTrackerChannels();
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    /// <summary>Cycles tracker tempo presets and synchronizes both snapshots.</summary>
    void HandleTrackerCycleTempo()
    {
        CycleTrackerTempo();
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    /// <summary>Steps the tracker tempo multiplier by a signed delta and refreshes snapshots.</summary>
    /// <param name="delta">Signed tempo multiplier delta.</param>
    void HandleTrackerStepTempo(double delta)
    {
        double cur = LiveRichTracker?.TempoFactor ?? LiveTracker?.TempoFactor ?? 1.0;
        double next = Math.Round(Math.Clamp(cur + delta, 0.5, 2.0), 2);
        SetTrackerTempo(next);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    /// <summary>Resets tracker tempo to 1.0x and synchronizes both snapshots.</summary>
    void HandleTrackerResetTempo()
    {
        SetTrackerTempo(1.0);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    /// <summary>Cycles tracker pitch presets and synchronizes both snapshots.</summary>
    void HandleTrackerCyclePitch()
    {
        CycleTrackerPitch();
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    /// <summary>Steps the tracker pitch multiplier by a signed delta and refreshes snapshots.</summary>
    /// <param name="delta">Signed pitch multiplier delta.</param>
    void HandleTrackerStepPitch(double delta)
    {
        double cur = LiveRichTracker?.PitchFactor ?? LiveTracker?.PitchFactor ?? 1.0;
        double next = Math.Round(Math.Clamp(cur + delta, 0.5, 2.0), 2);
        SetTrackerPitch(next);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    /// <summary>Resets tracker pitch to 1.0x and synchronizes both snapshots.</summary>
    void HandleTrackerResetPitch()
    {
        SetTrackerPitch(1.0);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    /// <summary>Cycles OpenMPT interpolation taps in the requested signed direction.</summary>
    /// <param name="delta">Signed cycle step (+1 or -1).</param>
    void HandleTrackerCycleInterp(int delta)
    {
        int cur = AppSettings.TrackerInterpolation.Value;
        int idx = Array.IndexOf(TrackerInterpCycle, cur);
        if (idx < 0) idx = 0;
        int nextIdx = (idx + (delta >= 0 ? 1 : -1) + TrackerInterpCycle.Length) % TrackerInterpCycle.Length;
        SetTrackerInterpolation(TrackerInterpCycle[nextIdx]);
    }

    /// <summary>Resets OpenMPT interpolation taps to the default 8-tap SINC filter.</summary>
    void HandleTrackerResetInterp() => SetTrackerInterpolation(8);

    /// <summary>Mutes or unmutes an individual tracker instrument via <see cref="AudioEngine.SetInstrumentMute"/>.</summary>
    /// <param name="args">Zero-based instrument index and requested mute state.</param>
    void HandleTrackerToggleInstrumentMute((int InstrumentIndex, bool Muted) args)
    {
        AudioEngine.SetInstrumentMute(args.InstrumentIndex, args.Muted);
        RefreshTrackerSnapshots();
        StateHasChanged();
    }

    /// <summary>Triggers a live audition note on a tracker instrument via <see cref="AudioEngine.PlayAuditionNote"/>.</summary>
    /// <param name="args">Zero-based instrument index and MIDI note number.</param>
    static void HandleTrackerAuditionInstrument((int InstrumentIndex, int MidiNote) args)
        => AudioEngine.PlayAuditionNote(args.InstrumentIndex, args.MidiNote);

    #endregion
    void HandlePlaylistsChanged() => SafeUiInvoke(() => { RefreshFilteredTracks(); StateHasChanged(); });
    void HandleActiveSelectionChanged() => SafeUiInvoke(() => { ActiveTrackSortKey = string.Empty; RefreshFilteredTracks(); StateHasChanged(); });
    void HandleLayoutChanged() => SafeUiInvoke(StateHasChanged);
    void HandleOpenWindowsChanged() => SafeUiInvoke(StateHasChanged);
    void HandleLanguageChanged() => SafeUiInvoke(() =>
    {
        if (ActivePanelId == LayoutService.PanelPlayer)
            RefreshPlayerPassportState(forceRebuild: true);
        else if (ActivePanelId == LayoutService.PanelCulture)
            RefreshCultureState(forceRebuild: true);
        else if (ActivePanelId == LayoutService.PanelChipLab)
            RefreshChipLabState(forceOptions: true);
        StateHasChanged();
    });
    void HandleAppEvent(string name, object? _)
    {
        if (name is "OnThemeChanged" or "OnVisualizerConfigChanged")
        {
            SafeUiInvoke(() =>
            {
                VisualizerThemeConfig = BuildJsTheme();
                if (ActivePanelId == LayoutService.PanelChipLab && _chipLabPanel?.MathCanvas is { IsReady: true } labCanvas)
                    _ = labCanvas.SetConfigAsync(SelectedChipLabCanvasMode, VisualizerThemeConfig, default, SelectedChipLabPhaseVariant);
                StateHasChanged();
            });
        }
        else if (name == "OnAppStateSynced")
        {
            SafeUiInvoke(() =>
            {
                CurrentLoopPolicy = AudioEngine.BuildLoopPolicyFromSettings();
                CurrentLoopState = AudioEngine.GetLoopPolicyState();
                if (ActivePanelId == LayoutService.PanelPlayer)
                    RefreshPlayerPassportState(forceRebuild: false);
                else if (ActivePanelId == LayoutService.PanelCulture)
                    RefreshCultureState(forceRebuild: false);
                StateHasChanged();
            });
        }
    }

    /// <summary>Releases subscriptions, realtime timers, and toast cancellation state when the panel closes.</summary>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        AudioEngine.StateChanged -= HandleAudioStateChanged;
        PlaylistService.PlaylistsChanged -= HandlePlaylistsChanged;
        PlaylistService.ActiveSelectionChanged -= HandleActiveSelectionChanged;
        LayoutService.LayoutChanged -= HandleLayoutChanged;
        WindowHostBridge.OpenWindowsChanged -= HandleOpenWindowsChanged;
        DialogWindowState.StateChanged -= HandleDialogStateChanged;
        LocManager.LanguageChanged -= HandleLanguageChanged;
        MainEvents.OnDataChanged -= HandleAppEvent;

        if (ActivePanelId == LayoutService.PanelPlayer)
        {
            AudioEngine.MissingTrackEncountered -= HandleMissingTrackEncountered;
            AudioEngine.TrackStarted -= HandleTrackStartedRecord;
            WindowHostBridge.NativeFilesDropped -= HandleNativeFilesDropped;
            WindowHostBridge.ExternalOpenPathsReceived -= HandleExternalOpenPaths;
            WindowHostBridge.DebugKeyDispatched -= HandleDebugKeyDispatched;
            DialogWindowState.ToastRequested -= HandleToastRequested;
        }

        _loopCts?.Cancel();
        if (_loopTask is not null)
        {
            try { await _loopTask; }
            catch (Exception ex) { Log($"Realtime loop join skipped: {ex.Message}", isRun: IsLogEnabled); }
        }
        _loopCts?.Dispose();
        _loopCts = null;

        var oldToast = Interlocked.Exchange(ref _toastCts, null);
        try { oldToast?.Cancel(); } catch (ObjectDisposedException) { }
        oldToast?.Dispose();
    }
    #endregion
}
