using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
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
using MyCoolPlayer.MainProject.UI.Components;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using MyCoolPlayer.MainProject.UI.Elements.Studio;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Pages;

/// <summary>
/// Single-stage frameless desktop orchestrator hosting all modular studio panels inside a per-pixel transparent
/// WebView2 surface with magnetic docking, synchronous in-DOM drag-and-drop, and typed event reactivity.
/// </summary>
public partial class Home
{
    const bool IsLogEnabled = true;
    const int ScopeSampleWindow = 512;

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

    static string StageSurfaceClass => WindowHostBridge.IsFramelessTransparentStage
        ? "StudioDesktopStage"
        : "StudioDesktopStage StudioDesktopStageSolid";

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
        ("PhaseScope", static () => Strings.VizPhaseScope),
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
    TrackCoverArt? _inspectedCoverArt;
    string InspectedFileSummary { get; set; } = string.Empty;
    string CommandPaletteQuery { get; set; } = string.Empty;
    string NewPresetName { get; set; } = string.Empty;
    string NoteEditValue { get; set; } = string.Empty;
    string NamedBookmarkLabel { get; set; } = string.Empty;
    bool ShowTrackerSamples { get; set; }
    bool IsShellIntegrated { get; set; }
    string CacheSizeLabel { get; set; } = "0 KB";
    string[] AvailableSoundFonts => MidiSynthStream.GetAvailableSoundFonts();
    List<AudioEngine.AudioDeviceOption> AvailableOutputDevices { get; set; } = [];
    int _syncedDialogRevision = -1;
    bool _pendingInputFocus;

    CoreSurfaceHost? _surfaceHost;
    PlayerPanel? _playerPanel;
    TracksPanel? _tracksPanel;
    ChipLabPanel? _chipLabPanel;
    CommandPalettePanel? _palettePanel;
    CompactDialogPanel? _dialogPanel;

    CoreCanvas? VisualizerCanvas => _playerPanel?.VisualizerCanvas;
    StudioSearchBox? TracksSearchBox => _tracksPanel?.SearchBox;
    CoreScrollContainer? TracksScrollElement => _tracksPanel?.ScrollContainer;
    CoreInput? PaletteSearchInput => _palettePanel?.SearchInput;
    CoreInput? DialogPrimaryInput => _dialogPanel?.PrimaryInput;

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
    (string? PlaylistId, long PlaylistRevision, string Query, AudioFormatCategory? Category, bool OnlyMissing, bool OnlyHighRated, string SortKey) _lastFilterCacheKey;
    string _cachedFilteredDurationText = string.Empty;
    string _cachedFilteredHeaderTooltip = string.Empty;
    (string Path, string Name, double PosSec)? _cachedResumableLastTrack;
    string _cachedResumableProbedPath = "\u0000";
    string? _probingGuidDiagPath;
    TimeSpan DisplayPosition { get; set; }
    TrackerSnapshot? LiveTracker { get; set; }
    TrackerRichSnapshot? LiveRichTracker { get; set; }

    CancellationTokenSource? _loopCts;
    Task? _loopTask;
    object VisualizerThemeConfig = new();
    bool _disposed;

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
    bool _playerCanvasAtRest;
    bool _chipLabCanvasAtRest;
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
        LayoutService.Initialize();

        AudioEngine.StateChanged += HandleAudioStateChanged;
        AudioEngine.MissingTrackEncountered += HandleMissingTrackEncountered;
        AudioEngine.TrackStarted += HandleTrackStartedRecord;
        PlaylistService.PlaylistsChanged += HandlePlaylistsChanged;
        PlaylistService.ActiveSelectionChanged += HandleActiveSelectionChanged;
        PlaylistService.IngestProgressChanged += HandleIngestProgressChanged;
        PlaylistService.BulkProgressChanged += HandleBulkProgressChanged;
        LayoutService.LayoutChanged += HandleLayoutChanged;
        WindowHostBridge.OpenWindowsChanged += HandleOpenWindowsChanged;
        WindowHostBridge.NativeFilesDropped += HandleNativeFilesDropped;
        WindowHostBridge.ExternalOpenPathsReceived += HandleExternalOpenPaths;
        WindowHostBridge.DebugKeyDispatched += HandleDebugKeyDispatched;
        WindowHostBridge.StageDeactivated += HandleStageDeactivated;
        DialogWindowState.StateChanged += HandleDialogStateChanged;
        DialogWindowState.ToastRequested += HandleToastRequested;
        LocManager.LanguageChanged += HandleLanguageChanged;
        MainEvents.OnDataChanged += HandleAppEvent;
        MainEvents.TrackMetadataUpdated += HandleTrackMetadataUpdated;
        MainEvents.TrackMediaEnriched += HandleTrackMediaEnriched;
        MainEvents.TrackIdentityUpdated += HandleTrackIdentityUpdated;
        MainEvents.TrackerChannelsChanged += HandleTrackerChannelsChanged;
        SystemFontService.FontsLoaded += HandleFontsLoaded;

        VisualizerThemeConfig = BuildJsTheme();
        DisplayPosition = AudioEngine.Position;
        CurrentLoopState = AudioEngine.GetLoopPolicyState();

        RefreshFilteredTracks();
        RefreshPlayerPassportState(forceRebuild: true);
        if (IsWindowOpen(LayoutService.PanelCulture))
            RefreshCultureState(forceRebuild: true);
        if (IsWindowOpen(LayoutService.PanelChipLab))
            RefreshChipLabState(forceOptions: true);
        if (IsWindowOpen(LayoutService.PanelTracker))
            RefreshTrackerSnapshots();
        SyncDialogState();

        _ = InitializeStageAsync();
    }

    static bool _startupArgsProcessed;

    Task InitializeStageAsync() =>
        RunSafelyAsync(async _ =>
        {
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                Task playlistsTask = PlaylistService.EnsureInitializedAsync();
                Task diagnosticsTask = RefreshSettingsDiagnosticsAsync();
                Task fontsTask = SystemFontService.EnsureLoadedAsync();

                await playlistsTask.ConfigureAwait(false);
                await ProcessStartupCommandLineArgsAsync().ConfigureAwait(false);
                await ProbeResumableLastTrackAsync().ConfigureAwait(false);
                await diagnosticsTask.ConfigureAwait(false);
                await fontsTask.ConfigureAwait(false);

                SafeUiInvoke(() =>
                {
                    RefreshFilteredTracks();
                    StateHasChanged();
                });
            }
            finally
            {
                sw.Stop();
                Log($"Home.InitializeStageAsync finished; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
            }
        }, operationName: "HomeInitializeStageAsync");

    async Task ProcessStartupCommandLineArgsAsync()
    {
        if (_startupArgsProcessed)
            return;
        _startupArgsProcessed = true;

        string[] paths = await Task.Run(static () =>
            Environment.GetCommandLineArgs()
                .Skip(1)
                .Select(static a => a.Trim().Trim('"'))
                .Where(static a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith("--", StringComparison.Ordinal) && (File.Exists(a) || Directory.Exists(a)))
                .ToArray()).ConfigureAwait(false);

        if (paths.Length == 0)
        {
            SafeUiInvoke(() =>
            {
                AudioEngine.RestoreLastSessionIfAvailable(ActivePlaylist);
                RefreshPlayerPassportState(forceRebuild: true);
                if (IsWindowOpen(LayoutService.PanelCulture))
                    RefreshCultureState(forceRebuild: true);
                StateHasChanged();
            });
            return;
        }

        await IngestDroppedOrPickedPathsAsync(paths, playFirstAudio: true).ConfigureAwait(false);
    }

    Task RefreshSettingsDiagnosticsAsync() =>
        Task.Run(() =>
        {
            var devices = AudioEngine.GetOutputDevices();
            bool shell = WindowsShellIntegrationService.IsRegistered();
            string cacheLabel = FormatFileSize(ComputeAppCacheMediaBytes());
            SafeUiInvoke(() =>
            {
                AvailableOutputDevices = devices;
                IsShellIntegrated = shell;
                CacheSizeLabel = cacheLabel;
                if (IsWindowOpen(LayoutService.PanelSettings))
                    StateHasChanged();
            });
        });

    Task ProbeResumableLastTrackAsync()
    {
        string rawPath = AppSettings.LastTrackPath.Value ?? string.Empty;
        if (string.Equals(_cachedResumableProbedPath, rawPath, StringComparison.OrdinalIgnoreCase))
            return Task.CompletedTask;

        return Task.Run(() =>
        {
            (string Path, string Name, double PosSec)? resolved = !string.IsNullOrWhiteSpace(rawPath) && File.Exists(rawPath)
                ? (rawPath, Path.GetFileNameWithoutExtension(rawPath), AppSettings.LastTrackPositionSec.Value)
                : null;
            SafeUiInvoke(() =>
            {
                _cachedResumableProbedPath = rawPath;
                _cachedResumableLastTrack = resolved;
                StateHasChanged();
            });
        });
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _loopCts = new CancellationTokenSource();
            _loopTask = RunRealtimeLoopAsync(_loopCts.Token);
        }

        if (_pendingInputFocus)
        {
            _pendingInputFocus = false;
            try
            {
                if (IsWindowOpen(LayoutService.PanelPalette) && PaletteSearchInput is not null)
                    await PaletteSearchInput.FocusAsync();
                else if (IsWindowOpen(LayoutService.PanelDialog) && DialogPrimaryInput is not null)
                    await DialogPrimaryInput.FocusAsync();
            }
            catch (Exception ex)
            {
                Log($"Dialog input focus skipped: {ex.Message}", isRun: IsLogEnabled);
            }
        }
    }

    static bool ModeUsesStereoWave(string mode) =>
        string.Equals(mode, "PhaseScope", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, "StereoScope", StringComparison.OrdinalIgnoreCase);

    static bool ModeUsesPhaseSamples(string mode) =>
        string.Equals(mode, StudioMathCanvas.ModePhaseAttractor, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mode, StudioMathCanvas.ModePolarWave, StringComparison.OrdinalIgnoreCase);

    async Task RunRealtimeLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(22));
        int tick = 0;

        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (_disposed) break;
                if (!(WindowHostBridge.IsStageVisible?.Invoke() ?? true))
                    continue;

                tick++;
                bool isPlaying = AudioEngine.IsPlaying;
                if (isPlaying)
                {
                    _playerCanvasAtRest = false;
                    _chipLabCanvasAtRest = false;
                }

                bool needsUiRefresh = false;

                // 1) Main Player Deck Visualizer (~45 FPS at 60 mode, ~22 FPS at 30 mode; 0 FPS once silent at rest)
                bool shouldDrawPlayer = AppSettings.VisualizerFps.Value > 30 || (tick % 2 == 0);
                if (shouldDrawPlayer && !_playerCanvasAtRest && IsWindowOpen(LayoutService.PanelPlayer) && !WindowHostBridge.IsPlayerShadeMode && VisualizerCanvas is { IsReady: true } canvas)
                {
                    if (string.Equals(SelectedVisualizerMode, StudioMathCanvas.ModeCorrscope, StringComparison.OrdinalIgnoreCase))
                    {
                        await PushCorrscopeOrMasterFrameAsync(canvas.RenderChannelScopeAsync, canvas.RenderFrameAsync, isChipLab: false, ct);
                        if (!isPlaying && AudioEngine.Spectrum.IsSilentRest)
                            _playerCanvasAtRest = true;
                    }
                    else
                    {
                        _playerHadPerChannelScope = false;
                        bool includePhase = ModeUsesPhaseSamples(SelectedVisualizerMode);
                        bool includeStereo = string.Equals(SelectedVisualizerMode, StudioMathCanvas.ModePhaseAttractor, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(PlayerPhaseVariant, StudioMathCanvas.VariantStereoXy, StringComparison.OrdinalIgnoreCase);
                        bool includeStereoWave = ModeUsesStereoWave(SelectedVisualizerMode);
                        var frame = AudioEngine.Spectrum.CaptureFrame(
                            VisualizerSensitivity,
                            isPlaying,
                            includeStereoPhase: includeStereo,
                            includeStereoWave: includeStereoWave,
                            includePhaseSamples: includePhase);
                        await canvas.RenderFrameAsync(frame, ct);
                        if (!isPlaying && AudioEngine.Spectrum.IsSilentRest)
                            _playerCanvasAtRest = true;
                    }
                }

                // 2) Chip & Math Wave Lab (~22 FPS while playing; 0 FPS once silent at rest)
                if (tick % 2 == 0 && IsWindowOpen(LayoutService.PanelChipLab))
                {
                    if (isPlaying)
                    {
                        RefreshChipLabState();
                        needsUiRefresh = true;
                    }

                    if (!_chipLabCanvasAtRest && _chipLabPanel?.MathCanvas is { IsReady: true } labCanvas)
                    {
                        if (string.Equals(SelectedChipLabCanvasMode, StudioMathCanvas.ModeCorrscope, StringComparison.OrdinalIgnoreCase))
                        {
                            await PushCorrscopeOrMasterFrameAsync(labCanvas.RenderChannelScopeAsync, labCanvas.RenderFrameAsync, isChipLab: true, ct);
                            if (!isPlaying && AudioEngine.Spectrum.IsSilentRest)
                                _chipLabCanvasAtRest = true;
                        }
                        else
                        {
                            _chipLabHadPerChannelScope = false;
                            bool includePhase = ModeUsesPhaseSamples(SelectedChipLabCanvasMode);
                            bool includeStereo = string.Equals(SelectedChipLabCanvasMode, StudioMathCanvas.ModePhaseAttractor, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(SelectedChipLabPhaseVariant, StudioMathCanvas.VariantStereoXy, StringComparison.OrdinalIgnoreCase);
                            bool includeStereoWave = ModeUsesStereoWave(SelectedChipLabCanvasMode);
                            var frame = AudioEngine.Spectrum.CaptureFrame(
                                VisualizerSensitivity,
                                isPlaying,
                                includeStereoPhase: includeStereo,
                                includeStereoWave: includeStereoWave,
                                includePhaseSamples: includePhase);
                            await labCanvas.RenderFrameAsync(frame, ct);
                            if (!isPlaying && AudioEngine.Spectrum.IsSilentRest)
                                _chipLabCanvasAtRest = true;
                        }
                    }
                }

                // 3) Keygen Tracker Pattern Matrix (~15 FPS while playing)
                if (tick % 3 == 0 && isPlaying && IsWindowOpen(LayoutService.PanelTracker))
                {
                    TrackerSnapshot? snap = AudioEngine.GetTrackerSnapshot();
                    TrackerRichSnapshot? rich = AudioEngine.GetRichTrackerSnapshot();
                    if (snap is not null || rich is not null || LiveTracker is not null || LiveRichTracker is not null)
                    {
                        LiveTracker = snap;
                        LiveRichTracker = rich;
                        needsUiRefresh = true;
                    }
                }

                // 4) Position, Loop Policy, Culture Synced Lyrics, and Taskbar (~5.5 Hz)
                if (tick % 8 == 0 && (isPlaying || AudioEngine.SleepTimerRemaining is not null))
                {
                    DisplayPosition = AudioEngine.Position;
                    CurrentLoopState = AudioEngine.GetLoopPolicyState();
                    if (IsWindowOpen(LayoutService.PanelCulture))
                        RefreshCultureState(forceRebuild: false);
                    SyncTaskbarIndicator();
                    needsUiRefresh = true;
                }

                if (needsUiRefresh)
                    await InvokeAsync(StateHasChanged);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when stage shuts down
        }
        catch (Exception ex)
        {
            Log($"Home stage realtime loop stopped: {ex.Message}", isRun: IsLogEnabled);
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

    static (int MinWidth, int MinHeight) GetPanelMinSize(string id) => id switch
    {
        LayoutService.PanelPlayer => (460, 215),
        LayoutService.PanelPlaylists => (230, 180),
        LayoutService.PanelTracks => (420, 200),
        LayoutService.PanelTracker => (420, 200),
        LayoutService.PanelEq => (380, 195),
        LayoutService.PanelCulture => (460, 300),
        LayoutService.PanelChipLab => (440, 280),
        LayoutService.PanelSettings => (400, 280),
        LayoutService.PanelNotes => (340, 220),
        LayoutService.PanelDialog => (340, 175),
        _ => (380, 240)
    };

    static int GetInitialWindowZ(string id, int orderIndex) => id switch
    {
        LayoutService.PanelDialog => 140,
        LayoutService.PanelPalette => 95,
        LayoutService.PanelPlayer => 50,
        _ => 35 + orderIndex
    };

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
        LayoutService.PanelHistory => Strings.PanelHistoryTitle,
        LayoutService.PanelQueue => Strings.PanelQueueTitle,
        LayoutService.PanelPalette => Strings.PanelPaletteTitle,
        LayoutService.PanelShortcuts => ToHeaderUpper(Strings.ShortcutsTitle),
        LayoutService.PanelNotes => Strings.PanelNotesTitle,
        LayoutService.PanelDialog => DialogWindowState.ActiveDialog switch
        {
            CompactDialogKind.MissingTrackRepair => ToHeaderUpper(Strings.MissingTrackTitle),
            CompactDialogKind.OperationError => ToHeaderUpper(DialogWindowState.ActiveError?.Title ?? Strings.ErrorDialogDefaultTitle),
            CompactDialogKind.RenamePlaylist => ToHeaderUpper(Strings.RenamePlaylistTitle),
            CompactDialogKind.TrackNote => ToHeaderUpper(Strings.NotesTagsTitle),
            CompactDialogKind.TrackMetadata => ToHeaderUpper(Strings.EditTitleArtistTitle),
            CompactDialogKind.NamedBookmark => Strings.DialogNamedBookmarkHeader,
            _ => "DIALOG"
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
        LayoutService.PanelPalette => AppIcons.Bolt(13),
        LayoutService.PanelShortcuts => AppIcons.Bolt(13),
        LayoutService.PanelNotes => AppIcons.Notes(13),
        LayoutService.PanelDialog => AppIcons.Edit(13),
        _ => AppIcons.Bolt(13)
    };

    static bool IsWindowOpen(string panelId) => WindowHostBridge.IsPanelWindowOpen?.Invoke(panelId) ?? LayoutService.IsPanelOpen(panelId);
    readonly Dictionary<string, bool> _contextSectionStates = new(StringComparer.Ordinal);

    bool IsContextSectionExpanded(string key, bool defaultOpen) =>
        _contextSectionStates.TryGetValue(key, out bool open) ? open : defaultOpen;

    void ToggleContextSection(string key, bool defaultOpen)
    {
        bool cur = IsContextSectionExpanded(key, defaultOpen);
        _contextSectionStates[key] = !cur;
        StateHasChanged();
    }

    void OpenPanel(string panelId)
    {
        ActiveContextMenu = null;
        WindowHostBridge.OpenPanelWindow?.Invoke(panelId);
    }

    void ClosePanelWindow(string panelId)
    {
        ActiveContextMenu = null;
        WindowHostBridge.ClosePanelWindow?.Invoke(panelId);
    }
    void ToggleWindow(string panelId) => WindowHostBridge.TogglePanelWindow?.Invoke(panelId);
    void ToggleEphemeralWindow(string panelId, Action openAction)
    {
        if (IsWindowOpen(panelId))
            ClosePanelWindow(panelId);
        else
            openAction();
    }
    static void OpenHistoryWindow() => DialogWindowState.OpenHistory();
    static void OpenQueueWindow() => DialogWindowState.OpenQueue();
    static void OpenShortcutsWindow() => DialogWindowState.OpenShortcuts();
    void MinimizeAllWindows() => WindowHostBridge.MinimizeAllWindows?.Invoke();
    void TogglePlayerShadeMode() => WindowHostBridge.TogglePlayerShadeMode?.Invoke();
    void ArrangeWindows() { WindowHostBridge.ArrangeDefaultWindows?.Invoke(); ShowToast(Strings.ToastWindowsArranged); }
    void ResetToolbarZones() { LayoutService.ResetZonesToDefault(); ShowToast(Strings.ToastButtonsReset); }

    TrackItem? ResolveInspectedOrCurrentTrack()
        => InspectedTrack ?? DialogWindowState.InspectedTrack ?? AudioEngine.CurrentTrack ?? SelectedTrack;

    void HandlePlayerInfoBadgeClick(MouseEventArgs e)
    {
        var target = AudioEngine.CurrentTrack ?? SelectedTrack;
        if (e.ShiftKey && target is not null)
        {
            OpenTrackInspector(target);
            return;
        }
        if (target is not null && !IsWindowOpen(LayoutService.PanelCulture))
        {
            DialogWindowState.SetInspectedTrack(target);
            LoadInspectedTrackDetails(target);
        }
        ToggleWindow(LayoutService.PanelCulture);
    }

    void HandlePlayerInfoBadgeAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && (AudioEngine.CurrentTrack ?? SelectedTrack) is { } target)
            OpenTrackInspector(target);
    }

    void HandleCultureLyricBookmark((double Seconds, string Label) req)
    {
        if (AudioEngine.CurrentTrack is not { } cur) return;
        string trimmed = req.Label.Trim();
        if (trimmed.Length > 36) trimmed = trimmed[..36].TrimEnd() + "…";
        var bm = PlaylistService.AddTrackBookmark(cur, req.Seconds, string.IsNullOrWhiteSpace(trimmed) ? null : trimmed);
        ShowToast(string.Format(Strings.ToastBookmarkAddedFlagFormat, bm.Label));
    }

    void SaveCustomEqPresetByName(string name)
    {
        NewEqPresetName = name;
        SaveCustomEqPreset();
    }

    void RestampSpecificTrack(TrackItem track)
    {
        InspectedTrack = track;
        RestampInspectedTrack();
    }

    void RefreshSpecificTrackMetadata(TrackItem track)
    {
        InspectedTrack = track;
        RefreshInspectedTrackMetadata();
    }

    #region Pointer-Driven Cross-Window Drag & Alt+Drag Cloning
    void ToggleCustomizeMode()
    {
        LayoutService.SetCustomizeMode(!LayoutService.CustomizeMode);
        ShowToast(LayoutService.CustomizeMode ? Strings.ToastCustomizeModeOn : Strings.ToastCustomizeModeOff);
    }

    void ToggleCloneDragMode()
    {
        LayoutService.SetCloneDragMode(!LayoutService.CloneDragMode);
        ShowToast(LayoutService.CloneDragMode ? Strings.ToastDragModeCopy : Strings.ToastDragModeMove);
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
                SourcePanel: r.TryGetProperty("sourcePanel", out var sp) ? sp.GetString() ?? LayoutService.PanelPlayer : LayoutService.PanelPlayer,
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

    void HandlePointerDropOutcome(string outcome)
    {
        if (!string.IsNullOrWhiteSpace(outcome))
            ShowToast(outcome);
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
        "track-inspector" => IsWindowOpen(LayoutService.PanelCulture),
        "library-stats" => IsWindowOpen(LayoutService.PanelLibraryStats),
        _ => false
    };

    Task ExecuteActionAsync(string actionId)
    {
        // Unified operation-button cancel: clicking any currently running bulk operation button cancels the entire job.
        if (LayoutService.Actions.TryGetValue(actionId, out var opSpec) &&
            !string.IsNullOrEmpty(opSpec.BulkOperationKind) &&
            PlaylistService.IsOperationKindRunning(opSpec.BulkOperationKind))
        {
            CancelActiveBulkOperationFromUi();
            return Task.CompletedTask;
        }

        return ExecuteActionCoreAsync(actionId);
    }

    Task ExecuteActionCoreAsync(string actionId) => actionId switch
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
        "dedup" => DeduplicateActivePlaylistAsync(),
        "shuffle-playlist" => ShuffleActivePlaylistOrderAsync(),
        "redo-playlist" => RunAction(RedoLastPlaylistAction),
        "toggle-notes" => RunAction(() => ToggleWindow(LayoutService.PanelNotes)),
        "truncate-shuffle-future" => RunAction(TruncateShuffleFutureFromUi),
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
        "track-inspector" => RunAction(() => { var t = AudioEngine.CurrentTrack ?? SelectedTrack; if (t is not null) OpenTrackInspector(t); else ToggleWindow(LayoutService.PanelCulture); }),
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
        "reverse-pl" => ReverseActivePlaylistAsync(),
        _ => Task.CompletedTask
    };

    static Task RunAction(Action action) { action(); return Task.CompletedTask; }
    #endregion

    #region Reactive Subscriptions & Filtering
    string FormatFilteredTotalDuration() => _cachedFilteredDurationText;

    string BuildFilteredHeaderTooltip() => _cachedFilteredHeaderTooltip;

    static string FormatStreamingBadgeText(StreamingIngestProgress prog) =>
        string.Format(Strings.StreamingBadgeAddedFormat, prog.AddedCount);

    static string FormatBulkBadgeText(BulkOperationProgress bulk) =>
        bulk.TotalCount > 0
            ? $"⚡ {bulk.Label} {bulk.ProcessedCount}/{bulk.TotalCount}"
            : $"⚡ {bulk.Label} {bulk.ProcessedCount}";

    static string FormatBulkBadgeCompactText(BulkOperationProgress bulk) =>
        bulk.TotalCount > 0
            ? $"{bulk.ProcessedCount}/{bulk.TotalCount} ×"
            : $"{bulk.ProcessedCount} ×";

    void CancelActiveBulkOperationFromUi()
    {
        if (PlaylistService.CancelActiveBulkOperation())
            ShowToast(Strings.BulkOperationCanceledToast);
    }

    TrackIdentityService.TrackGuidDiagnostics? GetInspectedGuidDiagnostics(TrackItem? targetTrack)
    {
        if (targetTrack is null || string.IsNullOrWhiteSpace(targetTrack.FilePath))
            return null;
        if (InspectedGuidDiag is not null && InspectedTrack is not null &&
            string.Equals(InspectedTrack.FilePath, targetTrack.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            return InspectedGuidDiag;
        }

        string targetPath = targetTrack.FilePath;
        if (!string.Equals(_probingGuidDiagPath, targetPath, StringComparison.OrdinalIgnoreCase))
        {
            _probingGuidDiagPath = targetPath;
            _ = Task.Run(() =>
            {
                var diag = TrackIdentityService.InspectFileGuidStatus(targetPath);
                SafeUiInvoke(() =>
                {
                    var curTarget = ResolveInspectedOrCurrentTrack();
                    if (curTarget is not null && string.Equals(curTarget.FilePath, targetPath, StringComparison.OrdinalIgnoreCase))
                    {
                        InspectedGuidDiag = diag;
                        StateHasChanged();
                    }
                });
            });
        }

        return new TrackIdentityService.TrackGuidDiagnostics(null, null, TrackIdentityService.TryGetIndexedGuid(targetPath));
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
        if (q.Count == 0) return Strings.UpNextEmptyTooltip;
        string dur = FormatUpNextTotalDuration();
        string head = string.IsNullOrEmpty(dur)
            ? string.Format(Strings.UpNextHeadCountFormat, q.Count)
            : string.Format(Strings.UpNextHeadCountDurFormat, q.Count, dur);
        string preview = string.Join(" → ", q.Take(3).Select((t, i) => $"{i + 1}. {t.DisplayTitle}"));
        if (q.Count > 3) preview += $" (+{q.Count - 3})";
        return string.Format(Strings.UpNextTooltipFormat, head, preview);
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
        ShowToast(string.Format(top ? Strings.ToastListTopFormat : Strings.ToastListBottomFormat, target.DisplayTitle));
    }

    (string Path, string Name, double PosSec)? GetResumableLastTrackInfo()
    {
        string path = AppSettings.LastTrackPath.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(path))
            return null;
        if (!string.Equals(_cachedResumableProbedPath, path, StringComparison.OrdinalIgnoreCase))
            _ = ProbeResumableLastTrackAsync();
        return _cachedResumableLastTrack;
    }

    async Task ResumeLastTrackNowAsync()
    {
        var info = GetResumableLastTrackInfo();
        if (info is null) return;
        double targetSec = info.Value.PosSec;
        var existing = PlaylistService.Playlists
            .SelectMany(static p => p.GetTracksSnapshot())
            .FirstOrDefault(t => string.Equals(t.FilePath, info.Value.Path, StringComparison.OrdinalIgnoreCase));
        var track = existing ?? TrackItem.FromFilePath(info.Value.Path);
        await AudioEngine.PlayTrackAsync(track);
        if (targetSec >= 2.0 && AudioEngine.CanSeek && AudioEngine.Duration.TotalSeconds > targetSec + 1.0)
            AudioEngine.Seek(TimeSpan.FromSeconds(targetSec));
        ShowToast(string.Format(Strings.ToastResumingTrackFormat, track.DisplayTitle));
    }

    void RefreshFilteredTracks(bool force = false)
    {
        var active = ActivePlaylist;
        if (active is null)
        {
            _lastFilterCacheKey = default;
            FilteredTracks = [];
            IndexedTracks = [];
            _cachedFilteredDurationText = string.Empty;
            _cachedFilteredHeaderTooltip = string.Empty;
            return;
        }

        string q = SearchQuery.Trim();
        var cacheKey = (active.Id, active.Revision, q, ActiveCategoryFilter, OnlyMissingFilter, OnlyHighRatedFilter, ActiveTrackSortKey);
        if (!force && _lastFilterCacheKey == cacheKey)
            return;
        _lastFilterCacheKey = cacheKey;

        var sourceSnapshot = active.GetTracksSnapshot();
        var compiled = TrackSearchService.CompileQuery(q);
        List<IndexedTrack> indexed = new(sourceSnapshot.Length);
        List<TrackItem> filtered = new(sourceSnapshot.Length);

        double totalSec = 0;
        int guidCnt = 0;
        int ratedCnt = 0;

        for (int i = 0; i < sourceSnapshot.Length; i++)
        {
            var t = sourceSnapshot[i];
            if (OnlyMissingFilter && !t.IsMissing) continue;
            if (OnlyHighRatedFilter && t.Rating < 4) continue;
            if (ActiveCategoryFilter is { } cat && t.Category != cat) continue;
            if (!compiled.IsEmpty && !compiled.Matches(t))
                continue;

            filtered.Add(t);
            indexed.Add(new IndexedTrack(i, t));
            if (t.DurationSeconds > 0) totalSec += t.DurationSeconds;
            if (!string.IsNullOrWhiteSpace(t.TrackGuid)) guidCnt++;
            if (t.Rating >= 4) ratedCnt++;
        }

        // Non-destructive view sorting: clicking any table column sorts the displayed view without mutating the underlying playlist order!
        if (!string.IsNullOrEmpty(ActiveTrackSortKey) && indexed.Count > 1)
        {
            Comparison<IndexedTrack>? cmp = ActiveTrackSortKey switch
            {
                "trackNo-asc" => static (a, b) => CompareTrackNumber(a.Track.TrackNumber, b.Track.TrackNumber, asc: true),
                "trackNo-desc" => static (a, b) => CompareTrackNumber(a.Track.TrackNumber, b.Track.TrackNumber, asc: false),
                "title-asc" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Track.DisplayTitle, b.Track.DisplayTitle),
                "title-desc" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(b.Track.DisplayTitle, a.Track.DisplayTitle),
                "artist" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Track.Artist, b.Track.Artist),
                "artist-desc" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(b.Track.Artist, a.Track.Artist),
                "album-asc" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Track.Album, b.Track.Album),
                "album-desc" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(b.Track.Album, a.Track.Album),
                "folder" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Track.FolderName, b.Track.FolderName),
                "folder-desc" => static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(b.Track.FolderName, a.Track.FolderName),
                "year-desc" => static (a, b) => b.Track.Year.CompareTo(a.Track.Year),
                "year-asc" => static (a, b) => CompareTrackNumber(a.Track.Year, b.Track.Year, asc: true),
                "added-desc" or "date-desc" => static (a, b) => b.Track.AddedUtc.CompareTo(a.Track.AddedUtc),
                "added-asc" or "date-asc" => static (a, b) => a.Track.AddedUtc.CompareTo(b.Track.AddedUtc),
                "duration" => static (a, b) => b.Track.DurationSeconds.CompareTo(a.Track.DurationSeconds),
                "duration-asc" => static (a, b) => a.Track.DurationSeconds.CompareTo(b.Track.DurationSeconds),
                "format" => static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Track.FormatBadge, b.Track.FormatBadge),
                "format-desc" => static (a, b) => StringComparer.OrdinalIgnoreCase.Compare(b.Track.FormatBadge, a.Track.FormatBadge),
                "category" => static (a, b) => a.Track.Category.CompareTo(b.Track.Category),
                "category-desc" => static (a, b) => b.Track.Category.CompareTo(a.Track.Category),
                "bitrate-desc" => static (a, b) => b.Track.BitrateKbps.CompareTo(a.Track.BitrateKbps),
                "bitrate-asc" => static (a, b) => a.Track.BitrateKbps.CompareTo(b.Track.BitrateKbps),
                "size-desc" => static (a, b) => b.Track.FileSizeBytes.CompareTo(a.Track.FileSizeBytes),
                "size-asc" => static (a, b) => a.Track.FileSizeBytes.CompareTo(b.Track.FileSizeBytes),
                "plays" => static (a, b) => b.Track.PlayCount.CompareTo(a.Track.PlayCount),
                "plays-asc" => static (a, b) => a.Track.PlayCount.CompareTo(b.Track.PlayCount),
                "rating" => static (a, b) => b.Track.Rating.CompareTo(a.Track.Rating),
                "rating-asc" => static (a, b) => a.Track.Rating.CompareTo(b.Track.Rating),
                _ => null
            };
            if (cmp is not null)
            {
                indexed.Sort(cmp);
                filtered = new List<TrackItem>(indexed.Count);
                for (int i = 0; i < indexed.Count; i++)
                    filtered.Add(indexed[i].Track);
            }
        }

        FilteredTracks = filtered;
        IndexedTracks = indexed;
        _cachedFilteredDurationText = totalSec >= 1.0 ? TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec)) : string.Empty;
        string durPart = string.IsNullOrEmpty(_cachedFilteredDurationText) ? string.Empty : $" · {_cachedFilteredDurationText}";
        string ratePart = ratedCnt > 0 ? $" · ★4+: {ratedCnt}" : string.Empty;
        _cachedFilteredHeaderTooltip = string.Format(Strings.FilteredHeaderStatsTooltipFormat, filtered.Count, durPart, guidCnt, ratePart);
    }

    static int CompareTrackNumber(int a, int b, bool asc)
    {
        // Keep tracks with no embedded number (0) at the bottom in both directions
        if (a <= 0 && b <= 0) return 0;
        if (a <= 0) return 1;
        if (b <= 0) return -1;
        return asc ? a.CompareTo(b) : b.CompareTo(a);
    }

    void OnInspectorTitleClick(MouseEventArgs e, TrackItem tr)
    {
        if (e.ShiftKey)
        {
            long sz = TrackSearchService.TryGetFileSize(tr);
            string szStr = sz >= 0 ? FormatFileSize(sz) : Strings.StatusMissingWord;
            string brStr = sz >= 0 && tr.DurationSeconds > 1 ? $" · {(int)Math.Round(sz * 8.0 / tr.DurationSeconds / 1000.0)} kbps" : "";
            string guidStr = !string.IsNullOrEmpty(tr.TrackGuid) ? $" · {TrackIdentityService.FormatDelimitedGuid(tr.TrackGuid)}" : "";
            string artistStr = !string.IsNullOrWhiteSpace(tr.Artist) ? $" — {tr.Artist}" : "";
            string summary = $"{tr.DisplayTitle}{artistStr} [{tr.FormatBadge} · {tr.FormattedDuration} · {szStr}{brStr}{guidStr}] — {tr.FilePath}";
            WindowHostBridge.CopyTextToClipboard?.Invoke(summary);
            ShowToast(Strings.ToastTechSummaryCopied);
            return;
        }
        CopyTrackNamesToClipboard([tr]);
    }

    async Task RunUiBoundaryAsync(string operationName, Func<Task> action, string? targetPath = null)
    {
        var result = await RunSafelyAsync(async _ =>
        {
            await action();
        }, operationName: operationName);

        if (!result.Succeeded && result.Status != OperationStatus.Canceled)
        {
            DialogWindowState.ReportOperationError(new OperationErrorReport(
                ErrorKey: $"ui-op:{operationName}",
                Title: Strings.ErrorDialogDefaultTitle,
                UserMessage: string.Format(Strings.ErrorUiOperationFailedFormat, operationName),
                TargetPath: targetPath,
                TechnicalDetail: result.Error?.ToString(),
                RetryAction: () => RunUiBoundaryAsync(operationName, action, targetPath)));
        }
    }

    void ShowToast(string message) => ShowLocalToast(message);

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
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Log($"Toast auto-hide failed: {ex.Message}", isRun: IsLogEnabled);
            }
        });
    }

    void HandleToastRequested(string message) => SafeUiInvoke(() => { ShowLocalToast(message); StateHasChanged(); });

    void SyncDialogState()
    {
        if (_syncedDialogRevision == DialogWindowState.Revision) return;
        _syncedDialogRevision = DialogWindowState.Revision;

        var target = DialogWindowState.InspectedTrack ?? AudioEngine.CurrentTrack ?? SelectedTrack;
        if (target is not null)
            LoadInspectedTrackDetails(target);
        else
            ClearInspectedTrackDetails();

        if (IsWindowOpen(LayoutService.PanelPalette))
        {
            CommandPaletteQuery = string.Empty;
            PaletteSelectedIndex = 0;
            _pendingInputFocus = true;
        }

        if (DialogWindowState.ActiveDialog != CompactDialogKind.None)
        {
            RenamePlaylistValue = string.Empty;
            NoteEditValue = string.Empty;
            MetaEditTitle = string.Empty;
            MetaEditArtist = string.Empty;
            NamedBookmarkLabel = string.Empty;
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
        }
    }

    void HandleDialogStateChanged() => SafeUiInvoke(() => { SyncDialogState(); StateHasChanged(); });

    void HandleStageDeactivated() => SafeUiInvoke(() =>
    {
        if (ActiveContextMenu is not null)
        {
            ActiveContextMenu = null;
            StateHasChanged();
        }
    });

    void SafeUiInvoke(Action action)
    {
        if (_disposed) return;
        _ = InvokeAsync(() =>
        {
            if (_disposed) return;
            try { action(); }
            catch (Exception ex) { Log($"Home stage UI update failed: {ex.Message}", isRun: IsLogEnabled); }
        });
    }

    string? _lastSyncedAudioTrackPath;

    void HandleAudioStateChanged() => SafeUiInvoke(() =>
    {
        _playerCanvasAtRest = false;
        _chipLabCanvasAtRest = false;
        DisplayPosition = AudioEngine.Position;
        CurrentLoopState = AudioEngine.GetLoopPolicyState();

        string? curPath = AudioEngine.CurrentTrack?.FilePath;
        if (!string.Equals(_lastSyncedAudioTrackPath, curPath, StringComparison.OrdinalIgnoreCase))
        {
            _lastSyncedAudioTrackPath = curPath;
            if (AudioEngine.CurrentTrack is { } activeTr)
            {
                InspectedTrack = activeTr;
                DialogWindowState.SetInspectedTrack(activeTr);
                LoadInspectedTrackDetails(activeTr);
            }
        }

        RefreshPlayerPassportState(forceRebuild: false);
        if (IsWindowOpen(LayoutService.PanelCulture))
            RefreshCultureState(forceRebuild: false);
        if (IsWindowOpen(LayoutService.PanelChipLab))
            RefreshChipLabState(forceOptions: true);
        if (IsWindowOpen(LayoutService.PanelTracker))
            RefreshTrackerSnapshots();
        SyncTaskbarIndicator();
        StateHasChanged();
    });

    void TruncateShuffleFutureFromUi()
    {
        int removed = AudioEngine.TruncateShuffleFuture();
        if (removed > 0)
            ShowToast(string.Format(Strings.ToastShuffleFutureClearedFormat, removed));
    }

    void HandleTrackMetadataUpdated(string filePath) => SafeUiInvoke(() =>
    {
        RefreshPlayerPassportState(forceRebuild: true);
        RefreshCultureState(forceRebuild: true);
        StateHasChanged();
    });

    void HandleTrackMediaEnriched(string filePath) => SafeUiInvoke(() =>
    {
        if (InspectedTrack is not null && string.Equals(InspectedTrack.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
        {
            _inspectedCoverArt = AudioEngine.ActiveArt ?? TrackArtService.LoadArt(filePath);
            InspectedCoverDataUri = _inspectedCoverArt?.DataUri;
        }
        RefreshCultureState(forceRebuild: true);
        StateHasChanged();
    });

    void HandleTrackIdentityUpdated(string filePath) => SafeUiInvoke(() =>
    {
        var target = ResolveInspectedOrCurrentTrack();
        if (target is not null && string.Equals(target.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
        {
            _probingGuidDiagPath = null;
            _ = Task.Run(() =>
            {
                var diag = TrackIdentityService.InspectFileGuidStatus(filePath);
                SafeUiInvoke(() =>
                {
                    var cur = ResolveInspectedOrCurrentTrack();
                    if (cur is not null && string.Equals(cur.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
                    {
                        InspectedGuidDiag = diag;
                        StateHasChanged();
                    }
                });
            });
        }
        RefreshFilteredTracks();
        StateHasChanged();
    });

    void HandleIngestProgressChanged(StreamingIngestProgress _) => SafeUiInvoke(() =>
    {
        RefreshFilteredTracks();
        StateHasChanged();
    });

    void HandleBulkProgressChanged(BulkOperationProgress _) => SafeUiInvoke(() =>
    {
        RefreshFilteredTracks();
        StateHasChanged();
    });

    void HandleTrackerChannelsChanged() => SafeUiInvoke(() =>
    {
        if (IsWindowOpen(LayoutService.PanelTracker))
        {
            RefreshTrackerSnapshots();
            StateHasChanged();
        }
    });

    #region Tracker Panel Bridge
    void RefreshTrackerSnapshots()
    {
        LiveTracker = AudioEngine.GetTrackerSnapshot();
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    void HandleTrackerShowSamplesChanged(bool showSamples) => ShowTrackerSamples = showSamples;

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
            ShowToast(Strings.ToastTrackerTechCopied);
        }
    }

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
            ShowToast(string.Format(Strings.ToastPatternCopiedFormat, rich.VisibleRows.Count));
            return;
        }

        CopyTrackerPatternAscii(LiveTracker);
    }

    void HandleTrackerStepOrder(int delta)
    {
        StepTrackerOrder(delta);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    void HandleTrackerJumpOrder(int order)
    {
        if (AudioEngine.JumpTrackerOrder(order))
        {
            RefreshTrackerSnapshots();
            ShowToast(order == 0 ? Strings.ToastPatternRewoundOrd00 : string.Format(Strings.ToastPatternJumpedFormat, order));
            StateHasChanged();
        }
    }

    void HandleTrackerToggleMute(int channelIndex)
    {
        ToggleTrackerChannelMute(channelIndex);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    void HandleTrackerToggleSolo(int channelIndex)
    {
        SoloTrackerChannel(channelIndex);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    void HandleTrackerInvertMutes()
    {
        InvertTrackerChannelMutes();
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    void HandleTrackerResetMutes()
    {
        UnmuteAllTrackerChannels();
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    void HandleTrackerCycleTempo()
    {
        CycleTrackerTempo();
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    void HandleTrackerStepTempo(double delta)
    {
        double cur = LiveRichTracker?.TempoFactor ?? LiveTracker?.TempoFactor ?? 1.0;
        double next = Math.Round(Math.Clamp(cur + delta, 0.5, 2.0), 2);
        SetTrackerTempo(next);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    void HandleTrackerResetTempo()
    {
        SetTrackerTempo(1.0);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    void HandleTrackerCyclePitch()
    {
        CycleTrackerPitch();
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    void HandleTrackerStepPitch(double delta)
    {
        double cur = LiveRichTracker?.PitchFactor ?? LiveTracker?.PitchFactor ?? 1.0;
        double next = Math.Round(Math.Clamp(cur + delta, 0.5, 2.0), 2);
        SetTrackerPitch(next);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    void HandleTrackerResetPitch()
    {
        SetTrackerPitch(1.0);
        LiveRichTracker = AudioEngine.GetRichTrackerSnapshot();
    }

    void HandleTrackerCycleInterp(int delta)
    {
        int cur = AppSettings.TrackerInterpolation.Value;
        int idx = Array.IndexOf(TrackerInterpCycle, cur);
        if (idx < 0) idx = 0;
        int nextIdx = (idx + (delta >= 0 ? 1 : -1) + TrackerInterpCycle.Length) % TrackerInterpCycle.Length;
        SetTrackerInterpolation(TrackerInterpCycle[nextIdx]);
    }

    void HandleTrackerResetInterp() => SetTrackerInterpolation(8);

    void HandleTrackerToggleInstrumentMute((int InstrumentIndex, bool Muted) args)
    {
        AudioEngine.SetInstrumentMute(args.InstrumentIndex, args.Muted);
        RefreshTrackerSnapshots();
        StateHasChanged();
    }

    static void HandleTrackerAuditionInstrument((int InstrumentIndex, int MidiNote) args)
        => AudioEngine.PlayAuditionNote(args.InstrumentIndex, args.MidiNote);
    #endregion

    void HandlePlaylistsChanged() => SafeUiInvoke(() =>
    {
        RefreshFilteredTracks();
        if (ActivePlaylist is { } ap)
        {
            IReadOnlyList<TrackItem> syncedQueue = !string.IsNullOrEmpty(ActiveTrackSortKey) && FilteredTracks.Count > 0
                ? FilteredTracks
                : ap.GetTracksSnapshot();
            AudioEngine.SyncQueueWithActivePlaylist(syncedQueue, ap.Id);
        }
        StateHasChanged();
    });
    void HandleActiveSelectionChanged() => SafeUiInvoke(() =>
    {
        ActiveTrackSortKey = string.Empty;
        RefreshFilteredTracks();
        if (InspectedTrack is null && SelectedTrack is { } sel)
            LoadInspectedTrackDetails(sel);
        StateHasChanged();
    });
    void HandleLayoutChanged() => SafeUiInvoke(StateHasChanged);
    void HandleOpenWindowsChanged() => SafeUiInvoke(() =>
    {
        _playerCanvasAtRest = false;
        _chipLabCanvasAtRest = false;
        if (IsWindowOpen(LayoutService.PanelSettings))
            _ = RefreshSettingsDiagnosticsAsync();
        if (IsWindowOpen(LayoutService.PanelCulture))
            RefreshCultureState(forceRebuild: true);
        if (IsWindowOpen(LayoutService.PanelChipLab))
            RefreshChipLabState(forceOptions: true);
        if (IsWindowOpen(LayoutService.PanelTracker))
            RefreshTrackerSnapshots();
        StateHasChanged();
    });
    void HandleLanguageChanged() => SafeUiInvoke(() =>
    {
        RefreshPlayerPassportState(forceRebuild: true);
        RefreshCultureState(forceRebuild: true);
        RefreshChipLabState(forceOptions: true);
        StateHasChanged();
    });

    void HandleFontsLoaded() => SafeUiInvoke(() =>
    {
        if (IsWindowOpen(LayoutService.PanelSettings))
            StateHasChanged();
    });

    void HandleAppEvent(string name, object? _)
    {
        if (name is "OnThemeChanged" or "OnVisualizerConfigChanged")
        {
            SafeUiInvoke(() =>
            {
                _playerCanvasAtRest = false;
                _chipLabCanvasAtRest = false;
                VisualizerThemeConfig = BuildJsTheme();
                if (_chipLabPanel?.MathCanvas is { IsReady: true } labCanvas)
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
                RefreshPlayerPassportState(forceRebuild: false);
                RefreshCultureState(forceRebuild: false);
                StateHasChanged();
            });
        }
    }

    /// <summary>Releases subscriptions, realtime timers, and toast cancellation state when the stage disposes.</summary>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        AudioEngine.StateChanged -= HandleAudioStateChanged;
        AudioEngine.MissingTrackEncountered -= HandleMissingTrackEncountered;
        AudioEngine.TrackStarted -= HandleTrackStartedRecord;
        PlaylistService.PlaylistsChanged -= HandlePlaylistsChanged;
        PlaylistService.ActiveSelectionChanged -= HandleActiveSelectionChanged;
        PlaylistService.IngestProgressChanged -= HandleIngestProgressChanged;
        PlaylistService.BulkProgressChanged -= HandleBulkProgressChanged;
        LayoutService.LayoutChanged -= HandleLayoutChanged;
        WindowHostBridge.OpenWindowsChanged -= HandleOpenWindowsChanged;
        WindowHostBridge.NativeFilesDropped -= HandleNativeFilesDropped;
        WindowHostBridge.ExternalOpenPathsReceived -= HandleExternalOpenPaths;
        WindowHostBridge.DebugKeyDispatched -= HandleDebugKeyDispatched;
        WindowHostBridge.StageDeactivated -= HandleStageDeactivated;
        DialogWindowState.StateChanged -= HandleDialogStateChanged;
        DialogWindowState.ToastRequested -= HandleToastRequested;
        LocManager.LanguageChanged -= HandleLanguageChanged;
        MainEvents.OnDataChanged -= HandleAppEvent;
        MainEvents.TrackMetadataUpdated -= HandleTrackMetadataUpdated;
        MainEvents.TrackMediaEnriched -= HandleTrackMediaEnriched;
        MainEvents.TrackIdentityUpdated -= HandleTrackIdentityUpdated;
        MainEvents.TrackerChannelsChanged -= HandleTrackerChannelsChanged;
        SystemFontService.FontsLoaded -= HandleFontsLoaded;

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

        ApplicationServices.FlushPendingSettings();
        LayoutService.FlushPendingSaves();
        PlaylistService.FlushPendingSaves();
        TrackIdentityService.FlushPendingSaves();
    }
    #endregion
}
