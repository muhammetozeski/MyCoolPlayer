using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using MyCoolPlayer.MainProject.UI.Components;
using MyCoolPlayer.MainProject.UI.Elements.Core;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Pages;

/// <summary>
/// Modular zero-chrome WS_POPUP desktop surface host unified with template CoreButton/CoreInput/CoreModal/CorePopup controls,
/// pointer-driven cross-window drag &amp; Alt+Drag cloning, playback speed, sleep timer, history, smart sorting, and rich context menus.
/// </summary>
public partial class Home
{
    readonly record struct IndexedTrack(int Index, TrackItem Track);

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
        ("StereoScope", () => "L/R")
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
    bool IsRepairing { get; set; }
    bool IsAnalyzingLoudness { get; set; }
    bool IsAlwaysOnTop { get; set; } = AppSettings.AlwaysOnTop.Value;

    PlaylistDocument? RenamingPlaylist { get; set; }
    string RenamePlaylistValue { get; set; } = string.Empty;
    TrackItem? MissingTrackDialogItem { get; set; }
    PlaylistDocument? StatsModalPlaylist { get; set; }
    PlaylistService.PlaylistStats? StatsModalData { get; set; }
    PlaylistService.LibraryOverviewStats? LibraryStatsModalData { get; set; }
    string ActiveTrackSortKey { get; set; } = string.Empty;
    TrackItem? InspectedTrack { get; set; }
    TrackIdentityService.TrackGuidDiagnostics? InspectedGuidDiag { get; set; }
    string? InspectedCoverDataUri { get; set; }
    bool CommandPaletteOpen { get; set; }
    string CommandPaletteQuery { get; set; } = string.Empty;
    string NewPresetName { get; set; } = string.Empty;
    int ActiveSettingsTab { get; set; }
    TrackItem? NoteEditingTrack { get; set; }
    List<TrackItem>? NoteEditingTargets { get; set; }
    string NoteEditValue { get; set; } = string.Empty;
    TrackItem? NamedBookmarkTrack { get; set; }
    double NamedBookmarkSeconds { get; set; }
    string NamedBookmarkLabel { get; set; } = string.Empty;
    bool ShortcutsModalOpen { get; set; }
    bool SidecarModalOpen { get; set; }
    bool HistoryModalOpen { get; set; }
    bool UpNextModalOpen { get; set; }
    bool ShowTrackerSamples { get; set; }
    bool IsShellIntegrated { get; set; }
    string CacheSizeLabel { get; set; } = "0 KB";
    string[] AvailableSoundFonts => Services.Audio.Decoders.MidiSynthStream.GetAvailableSoundFonts();
    List<AudioEngine.AudioDeviceOption> AvailableOutputDevices { get; set; } = [];

    sealed record PaletteEntry(string Kind, string Title, string Subtitle, Func<Task> Run, TrackItem? Track = null);

    AudioFormatCategory? ActiveCategoryFilter => PlaylistService.ActiveCategoryFilter;
    bool OnlyMissingFilter => PlaylistService.OnlyMissingFilter;
    bool OnlyHighRatedFilter => PlaylistService.OnlyHighRatedFilter;
    bool HasActiveTrackFilter => ActiveCategoryFilter is not null || OnlyMissingFilter || OnlyHighRatedFilter;
    string ActiveTrackFilterLabel => OnlyMissingFilter ? "Eksik" : (OnlyHighRatedFilter ? "★4+" : (ActiveCategoryFilter is { } c ? GetCategoryShortName(c) : string.Empty));

    ContextMenuState? ActiveContextMenu { get; set; }

    string? ToastMessage { get; set; }
    CancellationTokenSource? _toastCts;

    string SelectedVisualizerMode { get; set; } = AppSettings.VisualizerMode.Value;
    float VisualizerSensitivity { get; set; } = AppSettings.VisualizerSensitivity.Value;

    List<TrackItem> FilteredTracks { get; set; } = [];
    List<IndexedTrack> IndexedTracks { get; set; } = [];
    TimeSpan DisplayPosition { get; set; }
    TrackerSnapshot? LiveTracker { get; set; }

    CancellationTokenSource? _loopCts;
    DotNetObjectReference<Home>? _dotNetRef;
    bool _visualizerReady;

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
        LocManager.LanguageChanged += HandleLanguageChanged;
        Events.MainEvents.OnDataChanged += HandleThemeChanged;

        if (ActivePanelId == LayoutService.PanelPlayer)
        {
            AudioEngine.MissingTrackEncountered += HandleMissingTrackEncountered;
            AudioEngine.TrackStarted += HandleTrackStartedRecord;
            WindowHostBridge.NativeFilesDropped += HandleNativeFilesDropped;
            WindowHostBridge.ExternalOpenPathsReceived += HandleExternalOpenPaths;
            WindowHostBridge.DebugKeyDispatched += HandleDebugKeyDispatched;
            ProcessStartupCommandLineArgs();
        }

        if (ActivePanelId == LayoutService.PanelSettings)
        {
            AvailableOutputDevices = AudioEngine.GetOutputDevices();
            IsShellIntegrated = WindowsShellIntegrationService.IsRegistered();
            CacheSizeLabel = FormatFileSize(ComputeAppCacheMediaBytes());
        }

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

    bool _lastRenderedShade;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender)
        {
            if (ActivePanelId == LayoutService.PanelPlayer && _lastRenderedShade && !WindowHostBridge.IsPlayerShadeMode)
            {
                _lastRenderedShade = false;
                try
                {
                    await JS.InvokeVoidAsync("mcpVisualizer.init", "mcp-visualizer", SelectedVisualizerMode, BuildJsTheme());
                    _visualizerReady = true;
                }
                catch { }
            }
            else if (ActivePanelId == LayoutService.PanelPlayer)
            {
                _lastRenderedShade = WindowHostBridge.IsPlayerShadeMode;
            }
            return;
        }

        try
        {
            _dotNetRef = DotNetObjectReference.Create(this);
            await JS.InvokeVoidAsync("mcpDnd.init", _dotNetRef);
            await JS.InvokeVoidAsync("mcpVisualizer.bindKeys", _dotNetRef);

            if (ActivePanelId == LayoutService.PanelPlayer)
            {
                await JS.InvokeVoidAsync("mcpVisualizer.init", "mcp-visualizer", SelectedVisualizerMode, BuildJsTheme());
                await JS.InvokeVoidAsync("mcpVisualizer.bindSeekHover");
                _visualizerReady = true;
            }

            if (ActivePanelId is LayoutService.PanelPlayer or LayoutService.PanelTracker)
            {
                _loopCts = new CancellationTokenSource();
                _ = RunRealtimeLoopAsync(_loopCts.Token);
            }
        }
        catch (Exception ex)
        {
            Log($"Home[{ActivePanelId}] OnAfterRenderAsync failed: {ex}", isRun: true);
        }
    }

    async Task RunRealtimeLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(ActivePanelId == LayoutService.PanelPlayer ? 22 : 65));
        int tick = 0;

        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                tick++;

                if (ActivePanelId == LayoutService.PanelPlayer)
                {
                    AudioEngine.CheckAbLoopTick();
                    bool shouldDraw = AppSettings.VisualizerFps.Value > 30 || (tick % 2 == 0);
                    if (_visualizerReady && shouldDraw)
                    {
                        var frame = AudioEngine.Spectrum.CaptureFrame(VisualizerSensitivity, AudioEngine.IsPlaying);
                        await JS.InvokeVoidAsync("mcpVisualizer.renderFrame", ct, frame);
                    }
                    if (tick % 8 == 0 && (AudioEngine.IsPlaying || AudioEngine.SleepTimerRemaining is not null))
                    {
                        DisplayPosition = AudioEngine.Position;
                        SyncTaskbarIndicator();
                        await InvokeAsync(StateHasChanged);
                    }
                }
                else if (ActivePanelId == LayoutService.PanelTracker)
                {
                    var snap = AudioEngine.GetTrackerSnapshot();
                    if (snap is not null || LiveTracker is not null)
                    {
                        LiveTracker = snap;
                        await InvokeAsync(StateHasChanged);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (JSDisconnectedException) { }
        catch { }
    }

    object BuildJsTheme() => new
    {
        primary = AppColors.Primary.ToRgbaHex(false),
        secondary = AppColors.PrimaryLight.ToRgbaHex(false),
        accent = AppColors.Accent.ToRgbaHex(false),
        success = AppColors.Success.ToRgbaHex(false),
        error = AppColors.Error.ToRgbaHex(false),
        bg = AppColors.BackgroundDeep.ToRgbaHex(false),
        showPeaks = AppSettings.VisualizerPeakHold.Value
    };

    static string GetPanelTitle(string id) => id switch
    {
        LayoutService.PanelPlayer => "MYCOOLPLAYER",
        LayoutService.PanelPlaylists => Strings.PanelPlaylistsTitle,
        LayoutService.PanelTracks => Strings.PanelTracksTitle,
        LayoutService.PanelTracker => Strings.PanelTrackerTitle,
        LayoutService.PanelEq => Strings.PanelEqTitle,
        LayoutService.PanelSettings => Strings.PanelSettingsTitle,
        _ => id.ToUpperInvariant()
    };

    static MarkupString GetPanelIcon(string id) => id switch
    {
        LayoutService.PanelPlayer => AppIcons.Bolt(13),
        LayoutService.PanelPlaylists => AppIcons.ListMusic(13),
        LayoutService.PanelTracks => AppIcons.Music(13),
        LayoutService.PanelTracker => AppIcons.Tracker(13),
        LayoutService.PanelEq => AppIcons.Equalizer(13),
        LayoutService.PanelSettings => AppIcons.Settings(13),
        _ => AppIcons.Bolt(13)
    };

    static bool IsWindowOpen(string panelId) => WindowHostBridge.IsPanelWindowOpen?.Invoke(panelId) ?? false;
    void ToggleWindow(string panelId) => WindowHostBridge.TogglePanelWindow?.Invoke(panelId);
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

    [JSInvokable]
    public void StartPointerDrag(string payloadJson)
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
            Log($"StartPointerDrag error: {ex.Message}", isRun: true);
        }
    }
    #endregion

    #region Context Menus (Powered by Template CorePopup + PopupPoint)
    void OpenContextMenu(MouseEventArgs e, string? header, List<ContextMenuItem> items)
    {
        ActiveContextMenu = new ContextMenuState
        {
            AnchorPoint = new PopupPoint(e.ClientX, e.ClientY),
            Header = header,
            Items = items
        };
        StateHasChanged();
    }

    void CloseContextMenu() => ActiveContextMenu = null;
    void DismissContextMenuIfOpen() { if (ActiveContextMenu is not null) ActiveContextMenu = null; }

    async Task InvokeContextMenuItemAsync(ContextMenuItem item)
    {
        ActiveContextMenu = null;
        if (item.Action is not null)
            await item.Action();
        StateHasChanged();
    }

    void OpenHeaderContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Section("Pencereler"),
            ContextMenuItem.Cmd("Playlistler", () => ToggleWindow(LayoutService.PanelPlaylists), isChecked: IsWindowOpen(LayoutService.PanelPlaylists)),
            ContextMenuItem.Cmd("Parçalar", () => ToggleWindow(LayoutService.PanelTracks), isChecked: IsWindowOpen(LayoutService.PanelTracks)),
            ContextMenuItem.Cmd("Keygen Tracker", () => ToggleWindow(LayoutService.PanelTracker), isChecked: IsWindowOpen(LayoutService.PanelTracker)),
            ContextMenuItem.Cmd("10-Band Equalizer", () => ToggleWindow(LayoutService.PanelEq), isChecked: IsWindowOpen(LayoutService.PanelEq)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Uyku Zamanlayıcı"),
            ContextMenuItem.Cmd("Bu Parça Bitince Dur", () => { AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack; ShowToast(AudioEngine.StopAfterCurrentTrack ? "Parça bitince duracak" : "İptal edildi"); }, isChecked: AudioEngine.StopAfterCurrentTrack),
            ContextMenuItem.Cmd("15 Dakika", () => SetSleepTimer(15)),
            ContextMenuItem.Cmd("30 Dakika", () => SetSleepTimer(30)),
            ContextMenuItem.Cmd("60 Dakika", () => SetSleepTimer(60)),
            ContextMenuItem.Cmd("Zamanlayıcıyı İptal Et", () => SetSleepTimer(null), disabled: AudioEngine.SleepTimerRemaining is null),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Her Zaman Üstte Tut", ToggleAlwaysOnTop, isChecked: IsAlwaysOnTop),
            ContextMenuItem.Cmd(Strings.HideToTrayLabel, () => WindowHostBridge.HideToTray?.Invoke()),
            ContextMenuItem.Cmd("Komut & Parça Paleti", OpenCommandPalette, "Ctrl+K"),
            ContextMenuItem.Cmd("Son Çalınanlar Geçmişi", () => HistoryModalOpen = true, "Ctrl+H"),
            ContextMenuItem.Cmd("Kütüphane & Dinleme Özeti", OpenLibraryOverviewModal),
            ContextMenuItem.Cmd("Klavye Kısayolları", () => ShortcutsModalOpen = true, "F1"),
            ContextMenuItem.Cmd("Kompakt Şerit Modu (Shade)", TogglePlayerShadeMode, "Çift Tık", isChecked: WindowHostBridge.IsPlayerShadeMode),
            ContextMenuItem.Cmd("Pencereleri Hizala", ArrangeWindows),
            ContextMenuItem.Cmd("Özelleştirme Modu", ToggleCustomizeMode, isChecked: LayoutService.CustomizeMode),
            ContextMenuItem.Cmd("Ayarlar", () => ToggleWindow(LayoutService.PanelSettings)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(ActivePanelId == LayoutService.PanelPlayer ? "Uygulamayı Kapat" : "Bu Pencereyi Gizle", CloseCurrentWindow, danger: ActivePanelId == LayoutService.PanelPlayer)
        ];
        OpenContextMenu(e, GetPanelTitle(ActivePanelId), items);
    }

    void OpenVisualizerContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section("Görselleştirici Modu")];
        foreach (var vm in VisualizerModes)
        {
            string id = vm.Id;
            items.Add(ContextMenuItem.CmdAsync(vm.Label(), () => SelectVisualizerModeAsync(id), isChecked: SelectedVisualizerMode == id));
        }

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Hassasiyeti Sıfırla (1.65x)", ResetVisualizerSensitivity, disabled: MathF.Abs(VisualizerSensitivity - 1.65f) < 0.02f));
        items.Add(ContextMenuItem.Section("Oynatma Hızı"));
        foreach (float sp in new[] { 0.75f, 1.0f, 1.25f, 1.5f, 2.0f })
        {
            float rate = sp;
            items.Add(ContextMenuItem.Cmd(rate == 1.0f ? "1.0x (Normal)" : $"{rate:0.##}x", () => SetPlaybackSpeed(rate), isChecked: MathF.Abs(AudioEngine.PlaybackSpeed - rate) < 0.02f));
        }

        if (AudioEngine.History.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("Son Çalınanlar"));
            foreach (var hist in AudioEngine.History.Take(6))
            {
                var t = hist;
                items.Add(ContextMenuItem.CmdAsync(t.DisplayTitle, () => AudioEngine.PlayTrackAsync(t), t.FormatBadge));
            }
        }

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section("Görselleştirici & Ses"));
        items.Add(ContextMenuItem.CmdAsync("Tepe Tutma (Peak-Hold)", ToggleVisualizerPeakHoldAsync, isChecked: AppSettings.VisualizerPeakHold.Value));
        items.Add(ContextMenuItem.Cmd("Dalga Formu Seek Bar", ToggleSeekWaveform, isChecked: AppSettings.ShowSeekWaveform.Value));
        items.Add(ContextMenuItem.Cmd("60 FPS (Akıcı)", () => SetVisualizerFps(60), isChecked: AppSettings.VisualizerFps.Value > 30));
        items.Add(ContextMenuItem.Cmd("30 FPS (Düşük CPU)", () => SetVisualizerFps(30), isChecked: AppSettings.VisualizerFps.Value <= 30));
        items.Add(ContextMenuItem.Cmd("Parça Sonu Sessizliği Atla", ToggleSkipSilence, isChecked: AppSettings.SkipSilenceEnabled.Value));

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Keygen Tracker Penceresi", () => ToggleWindow(LayoutService.PanelTracker), isChecked: IsWindowOpen(LayoutService.PanelTracker)));
        items.Add(ContextMenuItem.Cmd("10-Band EQ Penceresi", () => ToggleWindow(LayoutService.PanelEq), isChecked: IsWindowOpen(LayoutService.PanelEq)));
        OpenContextMenu(e, "Oynatıcı & Görselleştirici", items);
    }

    void OpenButtonContextMenu(MouseEventArgs e, string zoneId, ToolbarButtonItem btn, ButtonActionSpec spec)
    {
        string btnLabel = LocManager.Current == "tr" ? spec.LabelTr : spec.LabelEn;
        List<ContextMenuItem> items = [];

        if (btn.ActionId == "stop")
        {
            items.Add(ContextMenuItem.Cmd("Bu Parçadan Sonra Dur", () => { AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack; ShowToast(AudioEngine.StopAfterCurrentTrack ? "Parça bitince duracak" : "Parça sonu durdurma iptal"); }, isChecked: AudioEngine.StopAfterCurrentTrack));
            items.Add(ContextMenuItem.Cmd("Uyku Zamanlayıcısı: 15 dk", () => SetSleepTimer(15)));
            items.Add(ContextMenuItem.Cmd("Uyku Zamanlayıcısı: 30 dk", () => SetSleepTimer(30)));
            items.Add(ContextMenuItem.Cmd("Uyku Zamanlayıcısı: İptal", () => SetSleepTimer(null), disabled: AudioEngine.SleepTimerRemaining is null));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "ab-loop")
        {
            items.Add(ContextMenuItem.Cmd("Hızlı 5 sn A-B Döngüsü", () => { AudioEngine.SetQuickAbLoop(5); ShowToast("5 sn A-B döngüsü kuruldu"); }, disabled: !AudioEngine.CanSeek));
            items.Add(ContextMenuItem.Cmd("Hızlı 10 sn A-B Döngüsü", () => { AudioEngine.SetQuickAbLoop(10); ShowToast("10 sn A-B döngüsü kuruldu"); }, disabled: !AudioEngine.CanSeek));
            items.Add(ContextMenuItem.Cmd("A-B Döngüsünü Temizle", () => { AudioEngine.ClearAbLoop(); ShowToast("A-B döngüsü temizlendi"); }, "\\", danger: true, disabled: AudioEngine.LoopA is null && AudioEngine.LoopB is null));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "play")
        {
            items.Add(ContextMenuItem.Cmd("Başa Sar (00:00)", () => { AudioEngine.Seek(TimeSpan.Zero); ShowToast("Başa sarıldı"); }, "0", disabled: !AudioEngine.CanSeek));
            items.Add(ContextMenuItem.Cmd("Oynatma Hızını 1.0x Sıfırla", () => SetPlaybackSpeed(1.0f), disabled: MathF.Abs(AudioEngine.PlaybackSpeed - 1.0f) < 0.01f));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "repeat")
        {
            items.Add(ContextMenuItem.Cmd("Tekrarlama Kapalı", () => { AudioEngine.Repeat = RepeatMode.Off; ShowToast("Tekrarlama: Kapalı"); }, isChecked: AudioEngine.Repeat == RepeatMode.Off));
            items.Add(ContextMenuItem.Cmd("Tüm Listeyi Tekrarla", () => { AudioEngine.Repeat = RepeatMode.All; ShowToast("Tekrarlama: Tümü"); }, isChecked: AudioEngine.Repeat == RepeatMode.All));
            items.Add(ContextMenuItem.Cmd("Tek Parçayı Tekrarla", () => { AudioEngine.Repeat = RepeatMode.One; ShowToast("Tekrarlama: Tek Parça"); }, isChecked: AudioEngine.Repeat == RepeatMode.One));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "shuffle")
        {
            items.Add(ContextMenuItem.Cmd(AudioEngine.Shuffle ? "Karışık Çalmayı Kapat" : "Karışık Çalmayı Aç", () => { AudioEngine.ToggleShuffle(); ShowToast(AudioEngine.Shuffle ? "Karışık: Açık" : "Karışık: Kapalı"); }, isChecked: AudioEngine.Shuffle));
            items.Add(ContextMenuItem.CmdAsync("Aktif Listeden Rastgele Çal", PlayRandomInActivePlaylistAsync, "Shift+R"));
            items.Add(ContextMenuItem.CmdAsync("Koleksiyondan Rastgele Keşfet", PlayRandomDiscoveryAsync, "R"));
            items.Add(ContextMenuItem.Sep());
        }
        else if (btn.ActionId == "next")
        {
            var upcoming = AudioEngine.PeekUpcomingTracks(6);
            if (upcoming.Count > 0)
            {
                items.Add(ContextMenuItem.Section("Sıradaki Parçaya Atla"));
                for (int ui = 0; ui < upcoming.Count; ui++)
                {
                    var u = upcoming[ui];
                    string prefix = u.UpNextIndex >= 0 ? $"Q{u.UpNextIndex + 1}." : $"{ui + 1}.";
                    items.Add(ContextMenuItem.CmdAsync($"{prefix} {u.Track.DisplayTitle}", () =>
                        u.UpNextIndex >= 0 ? AudioEngine.PlayFromUpNextAtAsync(u.UpNextIndex) : AudioEngine.JumpToQueueIndexAsync(u.QueueIndex), u.Track.FormatBadge));
                }
                items.Add(ContextMenuItem.Sep());
            }
        }
        else if (btn.ActionId == "prev")
        {
            var hist = AudioEngine.HistoryEntries.Take(6).ToList();
            if (hist.Count > 0)
            {
                items.Add(ContextMenuItem.Section("Son Çalınanlara Dön"));
                foreach (var he in hist)
                {
                    var tr = he.Track;
                    items.Add(ContextMenuItem.CmdAsync($"{he.PlayedAt:HH:mm} · {tr.DisplayTitle}", () => AudioEngine.PlayTrackAsync(tr), tr.FormatBadge));
                }
                items.Add(ContextMenuItem.Sep());
            }
        }

        items.AddRange([
            ContextMenuItem.Cmd("Bu Butonu Kopyala", () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, zoneId, LayoutService.GetZoneButtons(zoneId).FindIndex(x => x.InstanceId == btn.InstanceId) + 1, copy: true); ShowToast("Buton kopyalandı"); }),
            ContextMenuItem.Cmd("Sola Taşı", () => LayoutService.StepButton(zoneId, btn.InstanceId, -1)),
            ContextMenuItem.Cmd("Sağa Taşı", () => LayoutService.StepButton(zoneId, btn.InstanceId, +1)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Başka Alana Kopyala"),
            ContextMenuItem.Cmd("→ Oynatıcı Transport", () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, LayoutService.ZoneTransport, 999, copy: true); ShowToast("Oynatıcı'ya kopyalandı"); }),
            ContextMenuItem.Cmd("→ Playlist Araç Çubuğu", () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, LayoutService.ZonePlaylistBar, 999, copy: true); ShowToast("Playlistler'e kopyalandı"); }),
            ContextMenuItem.Cmd("→ Parçalar Araç Çubuğu", () => { LayoutService.MoveOrCloneButton(zoneId, btn.InstanceId, LayoutService.ZoneTracksBar, 999, copy: true); ShowToast("Parçalar'a kopyalandı"); }),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Bu Alandan Kaldır", () => { LayoutService.RemoveButton(zoneId, btn.InstanceId); ShowToast("Buton kaldırıldı"); }, danger: true),
            ContextMenuItem.Cmd("Butonları Varsayılana Sıfırla", ResetToolbarZones)
        ]);
        OpenContextMenu(e, btnLabel, items);
    }

    void OpenShadeTransportMenu(MouseEventArgs e, string which)
    {
        List<ContextMenuItem> items = [];
        string hdr = which switch { "prev" => "Son Çalınanlar", "next" => "Sıradaki Parçalar", _ => "Oynatma & Uyku" };
        if (which == "prev")
        {
            var hist = AudioEngine.HistoryEntries.Take(6).ToList();
            if (hist.Count > 0)
            {
                items.Add(ContextMenuItem.Section("Son Çalınanlara Dön"));
                foreach (var he in hist)
                {
                    var tr = he.Track;
                    items.Add(ContextMenuItem.CmdAsync($"{he.PlayedAt:HH:mm} · {tr.DisplayTitle}", () => AudioEngine.PlayTrackAsync(tr), tr.FormatBadge));
                }
                items.Add(ContextMenuItem.Sep());
            }
            items.Add(ContextMenuItem.Cmd("Oturum Geçmişini Aç...", () => HistoryModalOpen = true, "Ctrl+H"));
        }
        else if (which == "next")
        {
            var upcoming = AudioEngine.PeekUpcomingTracks(6);
            if (upcoming.Count > 0)
            {
                items.Add(ContextMenuItem.Section("Sıradaki Parçaya Atla"));
                for (int ui = 0; ui < upcoming.Count; ui++)
                {
                    var u = upcoming[ui];
                    string prefix = u.UpNextIndex >= 0 ? $"Q{u.UpNextIndex + 1}." : $"{ui + 1}.";
                    items.Add(ContextMenuItem.CmdAsync($"{prefix} {u.Track.DisplayTitle}", () =>
                        u.UpNextIndex >= 0 ? AudioEngine.PlayFromUpNextAtAsync(u.UpNextIndex) : AudioEngine.JumpToQueueIndexAsync(u.QueueIndex), u.Track.FormatBadge));
                }
                items.Add(ContextMenuItem.Sep());
            }
            items.Add(ContextMenuItem.Cmd("Sıradaki Kuyruğu Yönet...", () => UpNextModalOpen = true, "Shift+Q"));
        }
        else
        {
            items.Add(ContextMenuItem.Cmd("Durdur", StopPlayback));
            items.Add(ContextMenuItem.Cmd("Bu Parçadan Sonra Dur", () => { AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack; ShowToast(AudioEngine.StopAfterCurrentTrack ? "Parça bitince duracak" : "Parça sonu durdurma iptal"); }, isChecked: AudioEngine.StopAfterCurrentTrack));
            items.Add(ContextMenuItem.Cmd("Başa Sar (00:00)", () => { AudioEngine.Seek(TimeSpan.Zero); ShowToast("Başa sarıldı"); }, "0", disabled: !AudioEngine.CanSeek));
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Cmd("Uyku Zamanlayıcısı: 15 dk", () => SetSleepTimer(15)));
            items.Add(ContextMenuItem.Cmd("Uyku Zamanlayıcısı: 30 dk", () => SetSleepTimer(30)));
            items.Add(ContextMenuItem.Cmd("Uyku Zamanlayıcısı: İptal", () => SetSleepTimer(null), disabled: AudioEngine.SleepTimerRemaining is null));
        }
        OpenContextMenu(e, hdr, items);
    }

    void OpenZoneContextMenu(MouseEventArgs e, string zoneId)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section("Buraya Buton Ekle")];
        foreach (var spec in LayoutService.Actions.Values)
        {
            string actId = spec.ActionId;
            string lbl = LocManager.Current == "tr" ? spec.LabelTr : spec.LabelEn;
            items.Add(ContextMenuItem.Cmd($"+ {lbl}", () => { LayoutService.AddButton(zoneId, actId); ShowToast($"'{lbl}' eklendi"); }));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Özelleştirme Modu", ToggleCustomizeMode, isChecked: LayoutService.CustomizeMode));
        items.Add(ContextMenuItem.Cmd("Butonları Varsayılana Sıfırla", ResetToolbarZones));
        OpenContextMenu(e, "Araç Çubuğu", items);
    }

    void OpenPlaylistsEmptyContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd("Yeni Playlist Oluştur", ToggleNewPlaylistBox),
            ContextMenuItem.CmdAsync("Playlist Aç / İçe Aktar...", ImportExternalPlaylistAsync),
            ContextMenuItem.CmdAsync("Klasördeki Playlistleri Toplu İçe Aktar...", ImportPlaylistsFromFolderAsync),
            ContextMenuItem.Cmd("Kütüphane & Dinleme Özeti...", OpenLibraryOverviewModal),
            ContextMenuItem.Cmd("Tüm Playlistleri Tek Listede Birleştir", MergeAllPlaylistsFromMenu, disabled: PlaylistService.Playlists.Count < 2),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Hızlı Akıllı Liste Oluştur"),
            ContextMenuItem.Cmd("★4+ Favori Seçkim", () => CreateSmartPlaylistFromMenu("top-rated")),
            ContextMenuItem.Cmd("Keygen Koleksiyonu", () => CreateSmartPlaylistFromMenu("keygen")),
            ContextMenuItem.Cmd("Retro & Demoscene Seçkisi", () => CreateSmartPlaylistFromMenu("retro")),
            ContextMenuItem.Cmd("Hiç Dinlenmemişler", () => CreateSmartPlaylistFromMenu("unplayed")),
            ContextMenuItem.Cmd("Kısa Parçalar (< 2 dk)", () => CreateSmartPlaylistFromMenu("short")),
            ContextMenuItem.Cmd("Kayıpsız Arşiv (FLAC/WAV)", () => CreateSmartPlaylistFromMenu("lossless")),
            ContextMenuItem.Cmd("En Yeni Dosyalar (Son 30)", () => CreateSmartPlaylistFromMenu("recent-files")),
            ContextMenuItem.Cmd("Sanatçısız Parçalar", () => CreateSmartPlaylistFromMenu("no-artist")),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Playlistleri Sırala"),
            ContextMenuItem.Cmd("Kısayol [1–9] Üstte", () => { PlaylistService.SortPlaylists("hotkey"); ShowToast("Playlistler kısayol sırasına dizildi"); }),
            ContextMenuItem.Cmd("Ada Göre (A–Z)", () => { PlaylistService.SortPlaylists("name-asc"); ShowToast("Playlistler A–Z sıralandı"); }),
            ContextMenuItem.Cmd("Parça Sayısına Göre", () => { PlaylistService.SortPlaylists("count-desc"); ShowToast("Playlistler parça sayısına göre sıralandı"); }),
            ContextMenuItem.Cmd("Toplam Süreye Göre", () => { PlaylistService.SortPlaylists("duration-desc"); ShowToast("Playlistler toplam süreye göre sıralandı"); }),
            ContextMenuItem.Cmd("En Çok Dinlenenler Üstte", () => { PlaylistService.SortPlaylists("plays-desc"); ShowToast("En çok dinlenen playlistler üste alındı"); }),
            ContextMenuItem.Cmd("En Çok Puanlılar Üstte", () => { PlaylistService.SortPlaylists("rated-desc"); ShowToast("En çok puanlı playlistler üste alındı"); }),
            ContextMenuItem.Cmd("Eksik Parçası Olanlar Üstte", () => { PlaylistService.SortPlaylists("missing-desc"); ShowToast("Eksik parçalı playlistler üste alındı"); }),
            ContextMenuItem.Sep(),
            ContextMenuItem.CmdAsync("Tüm Playlistleri GUID ile Onar", RepairAllPlaylistsAsync),
            ContextMenuItem.Cmd("Tüm Playlistlerde Yinelenenleri Temizle", DeduplicateAllPlaylists),
            ContextMenuItem.Cmd("Tüm Playlistlerde Eksikleri Temizle", RemoveMissingAllPlaylists),
            ContextMenuItem.CmdAsync("Tüm Playlistlerde Eksikleri Raporla (.txt)...", ExportAllMissingReportAsync),
            ContextMenuItem.Cmd("Tüm Playlist Özetini Kopyala (Markdown)", CopyAllPlaylistsOverviewMarkdown, disabled: PlaylistService.Playlists.Count == 0),
            ContextMenuItem.CmdAsync("Tüm Playlistleri .m3u8 Klasörüne Aktar...", ExportAllPlaylistsM3u8Async),
            ContextMenuItem.Cmd(Strings.BackupWorkspaceLabel, CreateWorkspaceBackupZip)
        ];
        OpenContextMenu(e, "Playlistler", items);
    }

    void JumpToAdjacentBookmark(int direction)
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is not { Bookmarks.Count: > 0 } || !AudioEngine.CanSeek)
        {
            ShowToast("Bu parçada yer imi yok (B ile ekle)");
            return;
        }
        double pos = AudioEngine.Position.TotalSeconds;
        var sorted = cur.Bookmarks.OrderBy(b => b.Seconds).ToList();
        TrackCueBookmark target;
        if (direction > 0)
            target = sorted.FirstOrDefault(b => b.Seconds > pos + 0.35) ?? sorted[0];
        else
            target = sorted.LastOrDefault(b => b.Seconds < pos - 1.25) ?? sorted[^1];
        AudioEngine.Seek(TimeSpan.FromSeconds(target.Seconds));
        ShowToast($"Yer imi: {target.Label}");
    }

    void OpenTracksEmptyContextMenu(MouseEventArgs e)
    {
        var pl = ActivePlaylist;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.CmdAsync("Dosya Ekle...", AddAudioFilesAsync),
            ContextMenuItem.CmdAsync("Klasör Ekle...", AddFolderFilesAsync),
            ContextMenuItem.CmdAsync("Panodan Dosya / Yol Yapıştır", PastePathsFromClipboardAsync, "Ctrl+V"),
            ContextMenuItem.CmdAsync("Playlist Aç...", ImportExternalPlaylistAsync),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Kategoriye Göre Süz"),
            ContextMenuItem.Cmd("Tümü", ClearTrackFilters, isChecked: !HasActiveTrackFilter),
            ContextMenuItem.Cmd("Keygen Müzikleri", () => SetCategoryFilter(AudioFormatCategory.Keygen), isChecked: ActiveCategoryFilter == AudioFormatCategory.Keygen),
            ContextMenuItem.Cmd("Konsol Chiptune", () => SetCategoryFilter(AudioFormatCategory.Console), isChecked: ActiveCategoryFilter == AudioFormatCategory.Console),
            ContextMenuItem.Cmd("Egzotik & Demoscene", () => SetCategoryFilter(AudioFormatCategory.Exotic), isChecked: ActiveCategoryFilter == AudioFormatCategory.Exotic),
            ContextMenuItem.Cmd("Codec2 / Telekom", () => SetCategoryFilter(AudioFormatCategory.Telecom), isChecked: ActiveCategoryFilter == AudioFormatCategory.Telecom),
            ContextMenuItem.Cmd("Kayıpsız (FLAC/WAV)", () => SetCategoryFilter(AudioFormatCategory.Lossless), isChecked: ActiveCategoryFilter == AudioFormatCategory.Lossless),
            ContextMenuItem.Cmd("Yalnızca Eksik Parçalar", () => SetMissingOnlyFilter(true), isChecked: OnlyMissingFilter),
            ContextMenuItem.Cmd("Yüksek Puanlılar (★4+)", () => SetHighRatedOnlyFilter(true), isChecked: OnlyHighRatedFilter),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Listeyi Sırala"),
            ContextMenuItem.Cmd("Ada Göre (A–Z)", () => { if (pl is not null) PlaylistService.SortTracks(pl, "title-asc"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Ada Göre (Z–A)", () => { if (pl is not null) PlaylistService.SortTracks(pl, "title-desc"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Sanatçıya Göre", () => { if (pl is not null) PlaylistService.SortTracks(pl, "artist"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Formata Göre", () => { if (pl is not null) PlaylistService.SortTracks(pl, "format"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Klasöre Göre", () => { if (pl is not null) PlaylistService.SortTracks(pl, "folder"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Puana Göre (★5→★1)", () => { if (pl is not null) PlaylistService.SortTracks(pl, "rating"); }, disabled: pl is null),
            ContextMenuItem.Cmd("En Çok Dinlenenler", () => { if (pl is not null) PlaylistService.SortTracks(pl, "plays"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Süreye Göre (Uzundan Kısaya)", () => { if (pl is not null) PlaylistService.SortTracks(pl, "duration"); }, disabled: pl is null),
            ContextMenuItem.Cmd("Kalıcı Karıştır", () => { if (pl is not null) { PlaylistService.SortTracks(pl, "shuffle"); ShowToast("Liste karıştırıldı"); } }, disabled: pl is null),
            ContextMenuItem.Cmd("Sırayı Tersine Çevir", () => { if (pl is not null) { PlaylistService.SortTracks(pl, "reverse"); ShowToast("Liste sırası tersine çevrildi (Ctrl+Z)"); } }, disabled: pl is null),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Tümünü Seç", () => { PlaylistService.SelectAllTracks(FilteredTracks); ShowToast($"{FilteredTracks.Count} parça seçildi"); }, "Ctrl+A", disabled: FilteredTracks.Count == 0),
            ContextMenuItem.Cmd("Seçimi Tersine Çevir", () => { int n = PlaylistService.InvertTrackSelection(FilteredTracks); ShowToast($"{n} parça seçildi"); }, disabled: FilteredTracks.Count == 0),
            ContextMenuItem.Cmd($"Görünen {FilteredTracks.Count} Parçayı Kuyruğa Ekle", () => { AudioEngine.EnqueueUpNextRange(FilteredTracks); ShowToast($"{FilteredTracks.Count} parça kuyruğa eklendi"); }, disabled: FilteredTracks.Count == 0),
            ContextMenuItem.Cmd($"Süzülen {FilteredTracks.Count} Parçadan Yeni Playlist", CreatePlaylistFromFilteredTracks, disabled: FilteredTracks.Count == 0 || (!HasActiveTrackFilter && string.IsNullOrWhiteSpace(SearchQuery))),
            ContextMenuItem.Cmd(PlaylistService.CanUndo ? $"Geri Al ({PlaylistService.LastUndoLabel})" : "Geri Al", UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo),
            ContextMenuItem.CmdAsync("Tüm Süre & Sanatçıları Tara", EnrichActivePlaylistMetadataAsync, disabled: pl is null),
            ContextMenuItem.Cmd("Dosya Adından Sanatçı - Başlık Ayrıştır", () => { if (pl is not null) { int c = PlaylistService.ParseArtistsFromFilenames(pl); ShowToast(c > 0 ? $"{c} parçada Sanatçı & Başlık ayrıştırıldı (Ctrl+Z)" : "Ayrıştırılacak 'Sanatçı - Başlık' bulunamadı"); } }, disabled: pl is null),
            ContextMenuItem.CmdAsync("Tüm Parçaların Sesini Ölç (-14 dBFS)", () => AnalyzePlaylistLoudnessFromMenuAsync(pl), disabled: pl is null || IsAnalyzingLoudness),
            ContextMenuItem.Cmd("Parça Ses Telafilerini Sıfırla (0 dB)", () => { if (pl is not null) { int c = PlaylistService.ResetPlaylistTrackGains(pl); ShowToast(c > 0 ? $"{c} parçanın ses telafisi sıfırlandı" : "Özel ses telafisi yok"); } }, disabled: pl is null),
            ContextMenuItem.Cmd("Yinelenenleri Temizle", DeduplicateActivePlaylist, disabled: pl is null),
            ContextMenuItem.Cmd("Eksik Parçaları Temizle", () => { if (pl is not null) { int r = PlaylistService.RemoveMissingTracks(pl); ShowToast(r > 0 ? $"{r} eksik kaldırıldı" : "Eksik parça yok"); } }, disabled: pl is null)
        ];
        var hashTags = ExtractTopHashTags(pl);
        if (hashTags.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("#Etiketlere Göre Süz"));
            foreach (var (tag, cnt) in hashTags)
            {
                string capturedTag = tag;
                items.Add(ContextMenuItem.Cmd($"{capturedTag} ({cnt})", () => ToggleNoteTagFilter(capturedTag), isChecked: string.Equals(SearchQuery.Trim(), capturedTag, StringComparison.OrdinalIgnoreCase)));
            }
        }
        OpenContextMenu(e, pl?.Name ?? "Parçalar", items);
    }

    void OpenTrackContextMenu(MouseEventArgs e, TrackItem track, int index)
    {
        if (!PlaylistService.IsTrackSelected(track))
            PlaylistService.SetSelectedTrack(track);

        var selected = PlaylistService.SelectedTracks.Count > 1 ? PlaylistService.SelectedTracks.ToList() : null;
        string header = selected is not null ? $"{selected.Count} parça seçili" : track.DisplayTitle;

        List<ContextMenuItem> items =
        [
            selected is not null
                ? ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçayı Çal", () => PlaySelectedTracksNowAsync(selected), "Enter")
                : ContextMenuItem.CmdAsync("Oynat", () => PlayTrackFromActivePlaylistAsync(track), "Enter"),
            selected is not null
                ? ContextMenuItem.Cmd($"Seçili {selected.Count} Parçayı Hemen Sonraki Çal", () => { AudioEngine.PlayNextRangeInQueue(selected); ShowToast($"{selected.Count} parça sıranın başına eklendi"); })
                : ContextMenuItem.Cmd("Hemen Sonraki Çal", () => { AudioEngine.PlayNextInQueue(track); ShowToast($"Sonraki: {track.DisplayTitle}"); }),
            selected is not null
                ? ContextMenuItem.Cmd($"Seçili {selected.Count} Parçayı Kuyruğa Ekle", () => { AudioEngine.EnqueueUpNextRange(selected); ShowToast($"{selected.Count} parça kuyruğa eklendi"); })
                : ContextMenuItem.Cmd("Kuyruğa Ekle (Sıranın Sonuna)", () => { AudioEngine.EnqueueUpNext(track); ShowToast($"Kuyruğa eklendi: {track.DisplayTitle}"); }),
            ContextMenuItem.Cmd("Parça Bilgisi & GUID...", () => OpenTrackInspector(track)),
            ContextMenuItem.Cmd("Başlık / Sanatçı Düzenle...", () => StartEditTrackMetadata(track), disabled: selected is not null),
            selected is not null
                ? ContextMenuItem.Cmd($"Seçili {selected.Count} Parçaya Not / #Etiket Ekle...", () => StartBatchEditTrackNotes(selected))
                : ContextMenuItem.Cmd("Not / Etiket Düzenle...", () => StartEditTrackNote(track)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section(selected is not null ? $"{selected.Count} Parçayı Playliste Ekle" : "Playlist Üyeliği (Tıkla: Ekle / Çıkar)")
        ];

        var memberLists = PlaylistService.GetPlaylistsContaining(track);
        HashSet<string> memberIds = memberLists.Select(p => p.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var pl in PlaylistService.Playlists)
        {
            var targetPl = pl;
            string? hk = pl.HotkeySlot.HasValue ? $"[{pl.HotkeySlot.Value}]" : null;
            if (selected is not null)
            {
                items.Add(ContextMenuItem.Cmd($"+ {pl.Name}", () =>
                {
                    int n = PlaylistService.AddTracks(targetPl, selected);
                    ShowToast(n > 0 ? $"{n} parça → {targetPl.Name}" : $"Seçili parçalar zaten '{targetPl.Name}' içinde");
                }, hk));
            }
            else
            {
                bool inPl = memberIds.Contains(pl.Id);
                items.Add(ContextMenuItem.Cmd(pl.Name, () => ToggleSpecificTrackInPlaylist(track, targetPl), hk, isChecked: inPl));
            }
        }

        if (selected is not null)
        {
            items.Add(ContextMenuItem.Cmd($"Seçili {selected.Count} Parçadan Yeni Playlist", CreatePlaylistFromSelectedTracks));
        }

        if (ActivePlaylist is not null && ActivePlaylist.Tracks.Count > 1)
        {
            var moveList = selected ?? [track];
            items.Add(ContextMenuItem.Cmd("↑ En Üste Taşı", () => { if (PlaylistService.MoveTracksToEdge(ActivePlaylist, moveList, toTop: true)) ShowToast("En üste taşındı (Ctrl+Z)"); }));
            items.Add(ContextMenuItem.Cmd("↓ En Alta Taşı", () => { if (PlaylistService.MoveTracksToEdge(ActivePlaylist, moveList, toTop: false)) ShowToast("En alta taşındı (Ctrl+Z)"); }));
        }

        var moveTargets = PlaylistService.Playlists.Where(p => !ReferenceEquals(p, ActivePlaylist)).Take(5).ToList();
        if (ActivePlaylist is not null && moveTargets.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section(selected is not null ? $"{selected.Count} Parçayı Taşı (Ekle & Çıkar)" : "Başka Playliste Taşı"));
            foreach (var dstPl in moveTargets)
            {
                var dst = dstPl;
                items.Add(ContextMenuItem.Cmd($"↦ {dst.Name}", () => MoveTracksToAnotherPlaylist(selected ?? [track], index, dst)));
            }
        }

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section(selected is not null ? $"Puan Ver ({selected.Count} Parça · Ctrl+1–5)" : "Puan Ver (Ctrl+1–5)"));
        for (int stars = 5; stars >= 1; stars--)
        {
            int s = stars;
            items.Add(ContextMenuItem.Cmd(new string('★', s) + new string('☆', 5 - s), () => RateTrackOrSelection(track, s), $"Ctrl+{s}", isChecked: selected is null && track.Rating == s));
        }
        items.Add(ContextMenuItem.Cmd("Puanı Temizle", () => RateTrackOrSelection(track, 0), "Ctrl+0", disabled: selected is null && track.Rating == 0));

        items.Add(ContextMenuItem.Sep());
        if (track.IsMissing)
            items.Add(ContextMenuItem.Cmd("GUID ile Onar...", () => PromptRepairTrack(track)));

        items.Add(selected is not null
            ? ContextMenuItem.Cmd($"Seçili {selected.Count} Parça Adını Kopyala", () => CopyTrackNamesToClipboard(selected))
            : ContextMenuItem.Cmd("Parça Adını Kopyala", () => CopyTrackNamesToClipboard([track])));
        items.Add(selected is not null
            ? ContextMenuItem.Cmd($"Seçili {selected.Count} Dosya Yolunu Kopyala", () => CopyTrackPathsToClipboard(selected))
            : ContextMenuItem.Cmd("Dosya Yolunu Kopyala", () => CopyTrackPathsToClipboard([track])));
        items.Add(ContextMenuItem.Cmd("GUID Damgala & Kopyala", () =>
        {
            string? g = TrackIdentityService.EnsureTrackGuid(track, writeCommentTag: !string.Equals(AudioEngine.CurrentTrack?.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(g))
            {
                string full = TrackIdentityService.FormatDelimitedGuid(g);
                WindowHostBridge.CopyTextToClipboard?.Invoke(full);
                ShowToast($"GUID kopyalandı: {full}");
            }
        }));
        items.Add(ContextMenuItem.Cmd("Aynı Klasördeki Tüm Müzikleri Ekle", () => AddSiblingTracksFromFolder(track)));
        if (!string.IsNullOrWhiteSpace(track.FolderName))
        {
            string fld = track.FolderName;
            items.Add(ContextMenuItem.Cmd($"Bu Klasöre Göre Süz ({fld})", () => { SearchQuery = fld; ShowToast($"Klasör süzgeci: {fld}"); }));
            items.Add(ContextMenuItem.Cmd("Yeni Playlist: Bu Klasördekiler", () => CreatePlaylistFromSameFolder(track)));
        }
        if (!string.IsNullOrWhiteSpace(track.Artist))
        {
            string art = track.Artist;
            items.Add(ContextMenuItem.Cmd($"Bu Sanatçıyı Süz ({art})", () => { SearchQuery = art; ShowToast($"Sanatçı süzgeci: {art}"); }));
            items.Add(ContextMenuItem.Cmd($"Yeni Playlist: {art}", () => CreatePlaylistFromSameArtist(art)));
        }
        else if (Path.GetFileNameWithoutExtension(track.FilePath).Contains(" - ", StringComparison.Ordinal))
        {
            items.Add(ContextMenuItem.Cmd("Dosya Adından Sanatçı Ayrıştır", () =>
            {
                if (PlaylistService.ParseSingleTrackArtistFromFilename(track))
                    ShowToast($"Ayrıştırıldı: {track.Artist} — {track.DisplayTitle}");
            }));
        }
        if (!string.IsNullOrWhiteSpace(track.Extension))
        {
            string ext = track.Extension;
            items.Add(ContextMenuItem.Cmd($"Yeni Playlist: Tüm .{track.FormatBadge} Parçaları", () => CreatePlaylistFromSameExtension(ext)));
        }
        items.Add(selected is not null
            ? ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçayı Klasöre Kopyala...", () => CopyTracksToFolderAsync(selected))
            : ContextMenuItem.CmdAsync("Dosyayı Klasöre Kopyala...", () => CopyTracksToFolderAsync([track]), disabled: !File.Exists(track.FilePath)));
        items.Add(selected is not null
            ? ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçanın Sesini Ölç (-14 dBFS)", () => AnalyzeTracksLoudnessAsync(selected), disabled: IsAnalyzingLoudness)
            : ContextMenuItem.CmdAsync("Parça Sesini Ölç (-14 dBFS)", () => AnalyzeInspectedTrackLoudnessAsync(track), disabled: IsAnalyzingLoudness || !File.Exists(track.FilePath)));
        if ((selected is not null && selected.Any(t => MathF.Abs(t.GainDb) >= 0.1f)) || MathF.Abs(track.GainDb) >= 0.1f)
        {
            var gainTargets = selected ?? [track];
            items.Add(ContextMenuItem.Cmd(selected is not null ? $"Seçili {selected.Count} Ses Telafisini Sıfırla (0 dB)" : "Ses Telafisini Sıfırla (0 dB)", () =>
            {
                foreach (var gt in gainTargets) PlaylistService.SetTrackGain(gt, 0f);
                ShowToast(gainTargets.Count == 1 ? "Ses telafisi: 0 dB" : $"{gainTargets.Count} parçanın ses telafisi sıfırlandı");
            }));
        }
        if ((selected is not null && selected.Any(t => t.PlayCount > 0)) || track.PlayCount > 0)
        {
            var pcTargets = selected ?? [track];
            items.Add(ContextMenuItem.Cmd(selected is not null ? $"Seçili {selected.Count} Çalma Sayacını Sıfırla" : $"Çalma Sayacını Sıfırla ({track.PlayCount}×)", () =>
            {
                foreach (var pt in pcTargets) PlaylistService.ResetTrackPlayCount(pt);
                ShowToast(pcTargets.Count == 1 ? "Çalma sayacı sıfırlandı" : $"{pcTargets.Count} parçanın çalma sayacı sıfırlandı");
            }));
        }
        items.Add(selected is not null
            ? ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçayı .wav Klasörüne Dönüştür...", () => ExportTracksToWavFolderAsync(selected))
            : ContextMenuItem.CmdAsync("Parçayı .wav Olarak Dönüştür...", () => ExportTrackToWavAsync(track, null, null)));
        if (memberLists.Count >= 2)
        {
            items.Add(ContextMenuItem.Cmd($"Tüm Playlistlerden Kaldır ({memberLists.Count} liste)", () =>
            {
                int n = PlaylistService.RemoveTrackFromAllPlaylists(track);
                ShowToast(n > 0 ? $"'{track.DisplayTitle}' {n} playlistten kaldırıldı (Ctrl+Z)" : "Kaldırılacak liste yok");
            }, danger: true));
        }
        items.Add(ContextMenuItem.Cmd("Klasörde Göster", () => WindowHostBridge.OpenInExplorer?.Invoke(track.FilePath)));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Tümünü Seç", () => { PlaylistService.SelectAllTracks(FilteredTracks); ShowToast($"{FilteredTracks.Count} parça seçildi"); }, "Ctrl+A"));
        items.Add(ContextMenuItem.Cmd("Seçimi Tersine Çevir", () => { int n = PlaylistService.InvertTrackSelection(FilteredTracks); ShowToast($"{n} parça seçildi"); }));
        if (PlaylistService.SelectedTracks.Count > 1)
            items.Add(ContextMenuItem.Cmd("Seçimi Temizle", () => PlaylistService.ClearTrackSelection(), "Esc"));
        items.Add(ContextMenuItem.Cmd(PlaylistService.CanUndo ? $"Geri Al ({PlaylistService.LastUndoLabel})" : "Geri Al", UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd(selected is not null ? $"Seçili {selected.Count} Parçayı Kaldır" : "Listeden Kaldır", () => RemoveSelectedOrSingleTracks(index), "Del", danger: true));

        OpenContextMenu(e, header, items);
    }

    void OpenHotkeySlotContextMenu(MouseEventArgs e, PlaylistDocument pl)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section("Doğrudan Kısayol Slotu Ata (1–9)")];
        for (int slot = 1; slot <= 9; slot++)
        {
            int s = slot;
            var owner = PlaylistService.GetByHotkeySlot(s);
            string suffix = owner is null ? "Boş" : (ReferenceEquals(owner, pl) ? "Mevcut" : owner.Name);
            items.Add(ContextMenuItem.Cmd(
                $"Slot [{s}] — {suffix}",
                () =>
                {
                    PlaylistService.SetHotkeySlot(pl, s);
                    ShowToast($"'{pl.Name}' → [{s}] tuşuna atandı");
                },
                $"[{s}]",
                isChecked: pl.HotkeySlot == s));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Kısayolu Kaldır", () => { PlaylistService.SetHotkeySlot(pl, null); ShowToast($"'{pl.Name}' kısayolu kaldırıldı"); }, disabled: !pl.HotkeySlot.HasValue));
        OpenContextMenu(e, $"{pl.Name} — Kısayol", items);
    }

    void OpenPlaylistContextMenu(MouseEventArgs e, PlaylistDocument pl)
    {
        var others = PlaylistService.Playlists.Where(p => !ReferenceEquals(p, pl)).ToList();
        List<ContextMenuItem> items =
        [
            ContextMenuItem.CmdAsync("Baştan Oynat", () => PlayPlaylistFromStartAsync(pl)),
            ContextMenuItem.CmdAsync("Rastgele Çal", () => ShuffleAndPlayPlaylistAsync(pl), disabled: pl.Tracks.Count == 0),
            ContextMenuItem.Cmd("İstatistikler...", () => OpenPlaylistStatsModal(pl)),
            ContextMenuItem.Cmd($"Tüm Parçaları Kuyruğa Ekle ({pl.Tracks.Count})", () => { AudioEngine.EnqueueUpNextRange(pl.Tracks); ShowToast($"'{pl.Name}' ({pl.Tracks.Count} parça) kuyruğa eklendi"); }, disabled: pl.Tracks.Count == 0),
            ContextMenuItem.Cmd("Rastgele 10 Parça Kuyruğa Ekle", () => EnqueueRandomFromPlaylist(pl, 10), disabled: pl.Tracks.Count == 0),
            ContextMenuItem.Cmd("Rastgele 15 Parçalık Mini Liste Oluştur", () =>
            {
                var sample = PlaylistService.CreateRandomSamplePlaylist(pl, 15);
                if (sample is not null) { PlaylistService.SetActivePlaylist(sample); ShowToast($"'{sample.Name}' oluşturuldu ({sample.Tracks.Count} parça)"); }
            }, disabled: pl.Tracks.Count < 2),
            ContextMenuItem.Cmd("Yeniden Adlandır...", () => StartRenamePlaylist(pl)),
            ContextMenuItem.Cmd("Playlisti Klonla", () => { var dup = PlaylistService.DuplicatePlaylist(pl); PlaylistService.SetActivePlaylist(dup); ShowToast($"'{dup.Name}' klonlandı"); }),
            ContextMenuItem.Cmd("Yalnızca Mevcut Parçaları Klonla", () => { var clean = PlaylistService.CloneExistingTracksOnly(pl); if (clean is not null) { PlaylistService.SetActivePlaylist(clean); ShowToast($"'{clean.Name}' oluşturuldu ({clean.Tracks.Count} parça)"); } else ShowToast("Mevcut parça bulunamadı"); }, disabled: pl.MissingCount == 0),
            ContextMenuItem.Cmd("Kısayol Tuşu Değiştir (1–9)", () => CycleHotkeySlot(pl), pl.HotkeySlot.HasValue ? $"[{pl.HotkeySlot}]" : "Yok"),
            ContextMenuItem.Cmd("Kısayol Tuşunu Kaldır", () => PlaylistService.SetHotkeySlot(pl, null), disabled: !pl.HotkeySlot.HasValue),
            ContextMenuItem.Cmd("Kısayolları [1–9] Sırayla Otomatik Ata", () => { int n = PlaylistService.AutoAssignHotkeySlots(); ShowToast($"İlk {n} playliste [1–{n}] kısayolları atandı"); }),
            ContextMenuItem.Cmd("↑ Playlisti Yukarı Taşı", () => PlaylistService.MovePlaylist(pl, -1), disabled: PlaylistService.Playlists.Count < 2),
            ContextMenuItem.Cmd("↓ Playlisti Aşağı Taşı", () => PlaylistService.MovePlaylist(pl, +1), disabled: PlaylistService.Playlists.Count < 2),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Sırala & Düzenle"),
            ContextMenuItem.Cmd("Ada Göre Sırala (A–Z)", () => PlaylistService.SortTracks(pl, "title-asc")),
            ContextMenuItem.Cmd("Formata Göre Sırala", () => PlaylistService.SortTracks(pl, "format")),
            ContextMenuItem.Cmd("Puana Göre Sırala (★5→★1)", () => { PlaylistService.SortTracks(pl, "rating"); ShowToast("Puana göre sıralandı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("En Çok Dinlenenler Üstte", () => { PlaylistService.SortTracks(pl, "plays"); ShowToast("Çalma sayısına göre sıralandı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("Süreye Göre (Kısa→Uzun)", () => { PlaylistService.SortTracks(pl, "duration-asc"); ShowToast("Kısadan uzuna sıralandı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("Süreye Göre (Uzun→Kısa)", () => { PlaylistService.SortTracks(pl, "duration"); ShowToast("Uzundan kısaya sıralandı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("En Yeni Dosyalar Üstte (Tarih)", () => { PlaylistService.SortTracks(pl, "date-desc"); ShowToast("Dosya tarihine göre sıralandı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("Dosya Boyutuna Göre (Büyük→Küçük)", () => { PlaylistService.SortTracks(pl, "size-desc"); ShowToast("Dosya boyutuna göre sıralandı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("Listeyi Kalıcı Karıştır", () => { PlaylistService.SortTracks(pl, "shuffle"); ShowToast("Liste karıştırıldı"); }),
            ContextMenuItem.Cmd("Sırayı Tersine Çevir", () => { PlaylistService.SortTracks(pl, "reverse"); ShowToast("Liste sırası tersine çevrildi (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("Yinelenenleri Temizle", () => { int n = PlaylistService.RemoveDuplicates(pl); ShowToast(n > 0 ? $"{n} yinelenen kaldırıldı" : "Yinelenen yok"); }),
            ContextMenuItem.Cmd("Dosya Adından Sanatçı - Başlık Ayrıştır", () => { int c = PlaylistService.ParseArtistsFromFilenames(pl); ShowToast(c > 0 ? $"{c} parçada Sanatçı & Başlık ayrıştırıldı (Ctrl+Z)" : "Ayrıştırılacak 'Sanatçı - Başlık' bulunamadı"); }),
            ContextMenuItem.Cmd("Tüm Parçalara #Etiket / Not Ekle...", () => StartBatchEditTrackNotes(pl.Tracks.ToList()), disabled: pl.Tracks.Count == 0),
            ContextMenuItem.CmdAsync("Etiketleri & Süreleri Yenile", () => RefreshPlaylistMetadataAsync(pl), disabled: pl.Tracks.Count == 0),
            ContextMenuItem.CmdAsync("Listedeki Klasörlerden Yeni Müzikleri Tara", () => ScanNewFilesInPlaylistFoldersAsync(pl), disabled: pl.Tracks.Count == 0),
            ContextMenuItem.Cmd("Olası Kopyaları Bul (Benzer Ad)", () => { var d = PlaylistService.CreateProbableDuplicatesPlaylist(pl); if (d is not null) { PlaylistService.SetActivePlaylist(d); ShowToast($"{d.Tracks.Count} olası kopya listelendi"); } else ShowToast("Olası benzer kopya bulunamadı"); }),
            ContextMenuItem.Cmd("Eksik Parçaları Temizle", () => { int r = PlaylistService.RemoveMissingTracks(pl); ShowToast(r > 0 ? $"{r} eksik kaldırıldı" : "Eksik yok"); }),
            ContextMenuItem.Cmd("Çalma Sayaçlarını Sıfırla", () => { int c = PlaylistService.ResetPlaylistPlayCounts(pl); ShowToast(c > 0 ? $"{c} parçanın çalma sayacı sıfırlandı (Ctrl+Z)" : "Sıfırlanacak çalma sayacı yok"); }, disabled: !pl.Tracks.Any(t => t.PlayCount > 0)),
            ..(pl.Tracks.Any(t => t.Rating > 0) ? [ContextMenuItem.Cmd("Tüm Puanları Sıfırla", () => { int c = PlaylistService.ResetPlaylistRatings(pl); ShowToast($"{c} parçanın puanı sıfırlandı (Ctrl+Z)"); })] : Array.Empty<ContextMenuItem>()),
            ..(pl.Tracks.Any(t => !string.IsNullOrWhiteSpace(t.Note)) ? [ContextMenuItem.Cmd("Tüm Notları Temizle", () => { int c = PlaylistService.ClearPlaylistNotes(pl); ShowToast($"{c} parçanın notu temizlendi (Ctrl+Z)"); })] : Array.Empty<ContextMenuItem>()),
            ContextMenuItem.CmdAsync("GUID ile Onar", async () => { var rep = await PlaylistService.RepairPlaylistAsync(pl, BuildRepairSearchRoots()); ShowToast(rep.RepairedCount > 0 ? $"{rep.RepairedCount} parça onarıldı" : "Eksik parça bulunamadı"); }),
            ContextMenuItem.CmdAsync("Başka Klasörde GUID ile Onar...", () => RepairPlaylistInCustomFolderAsync(pl)),
            ContextMenuItem.Cmd(PlaylistService.CanUndo ? $"Geri Al ({PlaylistService.LastUndoLabel})" : "Geri Al", UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo)
        ];

        if (others.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("Başka Playliste Birleştir"));
            foreach (var target in others.Take(5))
            {
                var dst = target;
                items.Add(ContextMenuItem.Cmd($"→ {dst.Name} içine aktar", () =>
                {
                    int added = PlaylistService.CopyAllTracks(pl, dst);
                    ShowToast(added > 0 ? $"{added} parça → {dst.Name}" : "Yeni parça yok");
                }));
            }
            items.Add(ContextMenuItem.Section("Diğer Playlisttekileri Ayıkla"));
            foreach (var exc in others.Take(5))
            {
                var other = exc;
                items.Add(ContextMenuItem.Cmd($"− '{other.Name}' içindekileri çıkar", () =>
                {
                    int removed = PlaylistService.SubtractPlaylist(pl, other);
                    ShowToast(removed > 0 ? $"{removed} ortak parça ayıklandı" : "Ortak parça bulunamadı");
                }));
            }
            items.Add(ContextMenuItem.Section("Ortak Parçalar (Kesişim)"));
            foreach (var cmp in others.Take(4))
            {
                var other = cmp;
                items.Add(ContextMenuItem.Cmd($"∩ '{other.Name}' ile ortaklar", () =>
                {
                    var inter = PlaylistService.IntersectPlaylists(pl, other);
                    if (inter is not null) { PlaylistService.SetActivePlaylist(inter); ShowToast($"'{inter.Name}' ({inter.Tracks.Count} ortak parça)"); }
                    else ShowToast("Ortak parça bulunamadı");
                }));
            }
            items.Add(ContextMenuItem.Section("Fark Listesi (Yeni Liste)"));
            foreach (var cmp in others.Take(4))
            {
                var other = cmp;
                items.Add(ContextMenuItem.Cmd($"∖ '{other.Name}' içinde olmayanlar", () =>
                {
                    var diff = PlaylistService.DifferencePlaylists(pl, other);
                    if (diff is not null) { PlaylistService.SetActivePlaylist(diff); ShowToast($"'{diff.Name}' ({diff.Tracks.Count} parça)"); }
                    else ShowToast("Farklı parça bulunamadı");
                }));
            }
        }

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section("Akıllı Liste & Arşiv"));
        items.Add(ContextMenuItem.Cmd("★4+ Favori Seçkim", () => CreateSmartPlaylistFromMenu("top-rated")));
        items.Add(ContextMenuItem.Cmd("Keygen Koleksiyonu", () => CreateSmartPlaylistFromMenu("keygen")));
        items.Add(ContextMenuItem.Cmd("Retro & Demoscene Seçkisi", () => CreateSmartPlaylistFromMenu("retro")));
        items.Add(ContextMenuItem.Cmd("En Çok Dinlenenler (Top 50)", () => CreateSmartPlaylistFromMenu("most-played")));
        items.Add(ContextMenuItem.Cmd("Hiç Dinlenmemişler", () => CreateSmartPlaylistFromMenu("unplayed")));
        items.Add(ContextMenuItem.Cmd("Puanlanmamışlar", () => CreateSmartPlaylistFromMenu("unrated")));
        items.Add(ContextMenuItem.Cmd("Yer İmli Parçalar (⚑)", () => CreateSmartPlaylistFromMenu("bookmarked")));
        items.Add(ContextMenuItem.Cmd("Not & Etiketli Parçalar (#)", () => CreateSmartPlaylistFromMenu("noted")));
        items.Add(ContextMenuItem.Cmd("Ses Telafili Parçalar (±dB)", () => CreateSmartPlaylistFromMenu("gained")));
        items.Add(ContextMenuItem.Cmd("Uzun Parçalar (4+ dk)", () => CreateSmartPlaylistFromMenu("long")));
        items.Add(ContextMenuItem.Cmd("Kısa Parçalar (< 2 dk)", () => CreateSmartPlaylistFromMenu("short")));
        items.Add(ContextMenuItem.Cmd("Kayıpsız Arşiv (FLAC/WAV)", () => CreateSmartPlaylistFromMenu("lossless")));
        items.Add(ContextMenuItem.Cmd("En Yeni Dosyalar (Son 30)", () => CreateSmartPlaylistFromMenu("recent-files")));
        items.Add(ContextMenuItem.Cmd("Sanatçısız Parçalar", () => CreateSmartPlaylistFromMenu("no-artist")));
        items.Add(ContextMenuItem.Cmd("Yalnızca Tek Listedekiler", () => CreateSmartPlaylistFromMenu("unique-only")));
        items.Add(ContextMenuItem.Cmd("Tüm Eksik Parçalar", () => CreateSmartPlaylistFromMenu("all-missing")));
        items.Add(ContextMenuItem.Cmd("Yüksek Telafililer (≥3 dB)", () => CreateSmartPlaylistFromMenu("high-gain")));
        items.Add(ContextMenuItem.Cmd("Konsol & Chiptune Seçkisi", () => CreateSmartPlaylistFromMenu("console-chip")));
        if (pl.Tracks.Select(t => t.Category).Distinct().Count() >= 2)
        {
            items.Add(ContextMenuItem.Cmd("Kategorilere Göre Alt-Listelere Böl", () =>
            {
                var parts = PlaylistService.SplitPlaylistByCategory(pl);
                if (parts.Count > 0)
                {
                    PlaylistService.SetActivePlaylist(parts[0]);
                    ShowToast($"{parts.Count} kategori alt-listesi oluşturuldu");
                }
            }));
        }
        if (pl.Tracks.Select(t => t.FolderName).Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= 2)
        {
            items.Add(ContextMenuItem.Cmd("Klasörlere Göre Alt-Listelere Böl", () =>
            {
                var parts = PlaylistService.SplitPlaylistByFolder(pl);
                if (parts.Count > 0)
                {
                    PlaylistService.SetActivePlaylist(parts[0]);
                    ShowToast($"{parts.Count} klasör alt-listesi oluşturuldu");
                }
            }));
        }
        if (pl.Tracks.Count > 50)
        {
            items.Add(ContextMenuItem.Cmd("50'şer Parçalık Bölümlere Ayır", () =>
            {
                var parts = PlaylistService.SplitPlaylistIntoChunks(pl, 50);
                if (parts.Count > 0)
                {
                    PlaylistService.SetActivePlaylist(parts[0]);
                    ShowToast($"{parts.Count} bölüm alt-listesi oluşturuldu");
                }
            }));
        }
        items.Add(ContextMenuItem.Cmd("Çoklu Listedeki Ortak Parçalar", CreateCrossPlaylistDuplicatesFromMenu));
        items.Add(ContextMenuItem.Cmd("Yalnızca Bu Listedeki Özel Parçalar", () =>
        {
            var ex = PlaylistService.CreateExclusiveTracksPlaylist(pl);
            if (ex is not null) { PlaylistService.SetActivePlaylist(ex); ShowToast($"'{ex.Name}' oluşturuldu ({ex.Tracks.Count} parça)"); }
            else ShowToast("Yalnızca bu listede olan parça bulunamadı");
        }, disabled: PlaylistService.Playlists.Count < 2 || pl.Tracks.Count == 0));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section("Playlistleri Sırala"));
        items.Add(ContextMenuItem.Cmd("Kısayol [1–9] Üstte", () => { PlaylistService.SortPlaylists("hotkey"); ShowToast("Playlistler kısayol sırasına dizildi"); }));
        items.Add(ContextMenuItem.Cmd("Playlist Adına Göre (A–Z)", () => { PlaylistService.SortPlaylists("name-asc"); ShowToast("Playlistler A–Z sıralandı"); }));
        items.Add(ContextMenuItem.Cmd("Parça Sayısına Göre", () => { PlaylistService.SortPlaylists("count-desc"); ShowToast("Playlistler parça sayısına göre sıralandı"); }));
        items.Add(ContextMenuItem.Cmd("Toplam Süreye Göre", () => { PlaylistService.SortPlaylists("duration-desc"); ShowToast("Playlistler toplam süreye göre sıralandı"); }));
        items.Add(ContextMenuItem.Cmd("En Çok Dinlenenler Üstte", () => { PlaylistService.SortPlaylists("plays-desc"); ShowToast("En çok dinlenen playlistler üste alındı"); }));
        items.Add(ContextMenuItem.Cmd("En Çok Puanlılar Üstte", () => { PlaylistService.SortPlaylists("rated-desc"); ShowToast("En çok puanlı playlistler üste alındı"); }));
        items.Add(ContextMenuItem.Cmd("Eksik Parçası Olanlar Üstte", () => { PlaylistService.SortPlaylists("missing-desc"); ShowToast("Eksik parçalı playlistler üste alındı"); }));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.CmdAsync(Strings.FindUncategorizedLabel, FindUncategorizedInFolderAsync));
        items.Add(ContextMenuItem.CmdAsync(Strings.BatchStampGuidLabel, BatchStampAllPlaylistsAsync));
        items.Add(ContextMenuItem.Cmd(Strings.BackupWorkspaceLabel, CreateWorkspaceBackupZip));

        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.CmdAsync(".mcppl Olarak Dışa Aktar", () => ExportPlaylistMcpplAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync(".m3u8 Olarak Dışa Aktar", () => ExportPlaylistM3u8Async(pl)));
        items.Add(ContextMenuItem.CmdAsync(".pls Olarak Dışa Aktar", () => ExportPlaylistPlsAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync(".dpl (PotPlayer) Olarak Dışa Aktar", () => ExportPlaylistDplAsync(pl)));
        items.Add(ContextMenuItem.Cmd("Metin Listesi Olarak Kopyala", () => { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistAsText(pl)); ShowToast($"'{pl.Name}' panoya kopyalandı"); }));
        items.Add(ContextMenuItem.Cmd("M3U8 Olarak Panoya Kopyala", () => { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistAsM3u8(pl)); ShowToast($"'{pl.Name}' M3U8 olarak panoya kopyalandı"); }));
        items.Add(ContextMenuItem.Cmd("Tüm Parça Yollarını Kopyala", () => CopyTrackPathsToClipboard(pl.Tracks), disabled: pl.Tracks.Count == 0));
        items.Add(ContextMenuItem.Cmd("Markdown Tablosu Olarak Kopyala", () => { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistAsMarkdown(pl)); ShowToast($"'{pl.Name}' Markdown olarak kopyalandı"); }));
        items.Add(ContextMenuItem.CmdAsync("CSV Tablosu Olarak Dışa Aktar (.csv)...", () => ExportPlaylistCsvAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync("HTML Raporu Olarak Dışa Aktar (.html)...", () => ExportPlaylistHtmlAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync("JSON Olarak Dışa Aktar (.json)...", () => ExportPlaylistJsonAsync(pl)));
        if (pl.MissingCount > 0)
            items.Add(ContextMenuItem.CmdAsync($"Eksik Parçaları .txt Raporla ({pl.MissingCount})...", () => ExportMissingReportAsync(pl)));
        items.Add(ContextMenuItem.CmdAsync("Dosyalarla Klasöre Paketle (USB)...", () => ExportPlaylistBundleAsync(pl)));
        items.Add(ContextMenuItem.Cmd("Dosyayı Klasörde Göster", () => WindowHostBridge.OpenInExplorer?.Invoke(pl.FilePath)));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Playlisti Sil", () =>
        {
            if (PlaylistService.DeletePlaylist(pl)) ShowToast($"'{pl.Name}' silindi");
            else ShowToast("En az bir playlist kalmalıdır");
        }, danger: true, disabled: PlaylistService.Playlists.Count <= 1));

        double totalSec = pl.Tracks.Where(t => t.DurationSeconds > 0).Sum(t => t.DurationSeconds);
        string plHdr = totalSec >= 1.0
            ? $"{pl.Name} ({pl.Tracks.Count} · {TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec))})"
            : $"{pl.Name} ({pl.Tracks.Count})";
        OpenContextMenu(e, plHdr, items);
    }

    void OpenCurrentTrackContextMenu(MouseEventArgs e)
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null) { OpenHeaderContextMenu(e); return; }

        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd("Parça Bilgisi & GUID...", () => OpenTrackInspector(cur), "I"),
            ContextMenuItem.Cmd("Başlık / Sanatçı Düzenle...", () => StartEditTrackMetadata(cur)),
            ContextMenuItem.Cmd("Not / #Etiket Düzenle...", () => StartEditTrackNote(cur), "E"),
            ContextMenuItem.Cmd("Bu Saniyeye Yer İmi Ekle", AddCurrentTrackBookmark, "B", disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd("İsimli Yer İmi Ekle...", OpenNamedBookmarkDialog, "Shift+B", disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Hemen Sonraki Çal", () => { AudioEngine.PlayNextInQueue(cur); ShowToast($"Hemen sonraki: {cur.DisplayTitle}"); }),
            ContextMenuItem.Cmd("Kuyruğa Ekle (Sıranın Sonuna)", () => { AudioEngine.EnqueueUpNext(cur); ShowToast($"Kuyruğa eklendi: {cur.DisplayTitle}"); }, "Q"),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Playlist Üyeliği (Tıkla: Ekle / Çıkar)")
        ];
        foreach (var pl in PlaylistService.Playlists)
        {
            var dst = pl;
            bool inPl = PlaylistService.ContainsTrack(dst, cur);
            string? hk = pl.HotkeySlot.HasValue ? $"[{pl.HotkeySlot.Value}]" : null;
            items.Add(ContextMenuItem.Cmd(pl.Name, () => ToggleCurrentTrackInPlaylist(dst), hk, isChecked: inPl));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Parça Adını Kopyala", CopyCurrentTrackTitle));
        items.Add(ContextMenuItem.Cmd("Klasörde Göster", () => WindowHostBridge.OpenInExplorer?.Invoke(cur.FilePath)));
        items.Add(ContextMenuItem.Cmd("Klasördeki Tüm Müzikleri Aktif Listeye Ekle", () => AddTrackFolderToActivePlaylist(cur), disabled: ActivePlaylist is null || string.IsNullOrWhiteSpace(Path.GetDirectoryName(cur.FilePath))));
        items.Add(ContextMenuItem.Cmd("Dosya Yolunu Kopyala", () => { WindowHostBridge.CopyTextToClipboard?.Invoke(cur.FilePath); ShowToast("Yol kopyalandı"); }));
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.CmdAsync("Aktif Listeden Kaldır & Sonrakine Geç", RemoveCurrentTrackAndPlayNextAsync, "Ctrl+Del", danger: true, disabled: ActivePlaylist is null));
        OpenContextMenu(e, cur.DisplayTitle, items);
    }

    void OpenSeekContextMenu(MouseEventArgs e)
    {
        var cur = AudioEngine.CurrentTrack;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd("Bu Saniyeye Yer İmi Ekle", AddCurrentTrackBookmark, "B", disabled: cur is null || !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd("İsimli Yer İmi Ekle...", OpenNamedBookmarkDialog, "Shift+B", disabled: cur is null || !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd("A-B Döngüsü (A → B → Temizle)", () => AudioEngine.CycleAbLoop(), disabled: !AudioEngine.CanSeek),
            ContextMenuItem.Cmd("Hızlı 5 sn A-B Döngüsü", () => { AudioEngine.SetQuickAbLoop(5); ShowToast(AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b ? $"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}" : "A-B kurulamadı"); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(1)),
            ContextMenuItem.Cmd("Hızlı 10 sn A-B Döngüsü", () => { AudioEngine.SetQuickAbLoop(10); ShowToast(AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b ? $"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}" : "A-B kurulamadı"); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(1)),
            ContextMenuItem.CmdAsync("A-B Aralığını .wav Klip Kaydet...", () => ExportTrackToWavAsync(cur, AudioEngine.LoopA, AudioEngine.LoopB), disabled: cur is null || AudioEngine.LoopA is null || AudioEngine.LoopB is null),
            ContextMenuItem.Cmd("Başa Sar (00:00)", () => AudioEngine.Seek(TimeSpan.Zero), "0", disabled: !AudioEngine.CanSeek),
            ContextMenuItem.Cmd("%25 Konuma Atla", () => { AudioEngine.SeekNormalized(0.25); ShowToast($"Konum: {TrackItem.FormatTime(AudioEngine.Position)} (%25)"); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd("%50 Ortaya Atla", () => { AudioEngine.SeekNormalized(0.50); ShowToast($"Konum: {TrackItem.FormatTime(AudioEngine.Position)} (%50)"); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd("%75 Konuma Atla", () => { AudioEngine.SeekNormalized(0.75); ShowToast($"Konum: {TrackItem.FormatTime(AudioEngine.Position)} (%75)"); }, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero),
            ContextMenuItem.Cmd("Rastgele Bir Konuma Zıpla (%10–%85)", SeekRandomPosition, disabled: !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(4))
        ];

        if (AudioEngine.LoopA is not null || AudioEngine.LoopB is not null)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("A-B İnce Ayar"));
            if (AudioEngine.LoopA is not null)
            {
                items.Add(ContextMenuItem.Cmd("A Sınırı -0.5 sn", () => { AudioEngine.NudgeLoopA(-0.5); ShowToast($"A: {TrackItem.FormatTime(AudioEngine.LoopA!.Value)}"); }));
                items.Add(ContextMenuItem.Cmd("A Sınırı +0.5 sn", () => { AudioEngine.NudgeLoopA(+0.5); ShowToast($"A: {TrackItem.FormatTime(AudioEngine.LoopA!.Value)}"); }));
            }
            if (AudioEngine.LoopB is not null)
            {
                items.Add(ContextMenuItem.Cmd("B Sınırı -0.5 sn", () => { AudioEngine.NudgeLoopB(-0.5); ShowToast($"B: {TrackItem.FormatTime(AudioEngine.LoopB!.Value)}"); }));
                items.Add(ContextMenuItem.Cmd("B Sınırı +0.5 sn", () => { AudioEngine.NudgeLoopB(+0.5); ShowToast($"B: {TrackItem.FormatTime(AudioEngine.LoopB!.Value)}"); }));
                if (AudioEngine.LoopA is not null)
                {
                    items.Add(ContextMenuItem.Cmd("A-B Aralığını Yarıya İndir (÷2)", () => { AudioEngine.ScaleAbLoop(0.5); ShowToast($"A-B: {TrackItem.FormatTime(AudioEngine.LoopA!.Value)} – {TrackItem.FormatTime(AudioEngine.LoopB!.Value)}"); }));
                    items.Add(ContextMenuItem.Cmd("A-B Aralığını İki Katına Çıkar (×2)", () => { AudioEngine.ScaleAbLoop(2.0); ShowToast($"A-B: {TrackItem.FormatTime(AudioEngine.LoopA!.Value)} – {TrackItem.FormatTime(AudioEngine.LoopB!.Value)}"); }));
                    items.Add(ContextMenuItem.Cmd("A-B Penceresini -2 sn Kaydır", () => { AudioEngine.ShiftAbLoop(-2.0); ShowToast($"A-B: {TrackItem.FormatTime(AudioEngine.LoopA!.Value)} – {TrackItem.FormatTime(AudioEngine.LoopB!.Value)}"); }));
                    items.Add(ContextMenuItem.Cmd("A-B Penceresini +2 sn Kaydır", () => { AudioEngine.ShiftAbLoop(+2.0); ShowToast($"A-B: {TrackItem.FormatTime(AudioEngine.LoopA!.Value)} – {TrackItem.FormatTime(AudioEngine.LoopB!.Value)}"); }));
                    if (cur is not null)
                        items.Add(ContextMenuItem.Cmd("A-B Aralığını Yer İmi Yap (A & B)", () => SaveAbLoopAsBookmarks(cur)));
                }
            }
            items.Add(ContextMenuItem.Cmd("A-B Döngüsünü Temizle", () => { AudioEngine.ClearAbLoop(); ShowToast("A-B döngüsü temizlendi"); }, "\\", danger: true));
        }

        if (cur is { Bookmarks.Count: > 0 })
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("Yer İmlerine Atla"));
            foreach (var bm in cur.Bookmarks.ToList())
            {
                double sec = bm.Seconds;
                string lbl = bm.Label;
                items.Add(ContextMenuItem.Cmd($"▸ {lbl}", () => AudioEngine.Seek(TimeSpan.FromSeconds(sec))));
            }
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("Yer İmi Sil"));
            foreach (var bm in cur.Bookmarks.ToList())
            {
                double sec = bm.Seconds;
                string lbl = bm.Label;
                items.Add(ContextMenuItem.Cmd($"× {lbl} sil", () => { PlaylistService.RemoveTrackBookmark(cur, sec); ShowToast($"Yer imi silindi: {lbl}"); }, danger: true));
            }
        }
        OpenContextMenu(e, "Zaman Çubuğu & Yer İmleri", items);
    }

    void OpenCueBookmarkContextMenu(MouseEventArgs e, TrackItem track, TrackCueBookmark bm)
    {
        double sec = bm.Seconds;
        string lbl = bm.Label;
        var ordered = track.Bookmarks.OrderBy(b => b.Seconds).ToList();
        var nextBm = ordered.FirstOrDefault(b => b.Seconds > sec + 0.3);
        string loopLabel = nextBm is not null
            ? $"Sonraki Yer İmine A–B Kur ({TrackItem.FormatTime(TimeSpan.FromSeconds(sec))} → {TrackItem.FormatTime(TimeSpan.FromSeconds(nextBm.Seconds))})"
            : $"Buradan Sona A–B Kur ({TrackItem.FormatTime(TimeSpan.FromSeconds(sec))} → Son)";

        List<ContextMenuItem> items =
        [
            ContextMenuItem.CmdAsync($"▸ Bu Yer İmine Atla ({TrackItem.FormatTime(TimeSpan.FromSeconds(sec))})", () => PlayTrackAtBookmarkAsync(track, sec, lbl)),
            ContextMenuItem.CmdAsync(loopLabel, () => LoopFromBookmarkToNextAsync(track, bm)),
            ContextMenuItem.Cmd("A Noktası Yap", () =>
            {
                AudioEngine.SetAbPointAt(TimeSpan.FromSeconds(sec));
                ShowToast($"A noktası: {TrackItem.FormatTime(TimeSpan.FromSeconds(sec))}");
            }, disabled: AudioEngine.CurrentTrack is null || !string.Equals(AudioEngine.CurrentTrack.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Adını Düzenle...", () =>
            {
                NamedBookmarkTrack = track;
                NamedBookmarkSeconds = sec;
                NamedBookmarkLabel = lbl;
            }),
            ContextMenuItem.Cmd("Zaman Damgasını Kopyala", () =>
            {
                string ts = TrackItem.FormatTime(TimeSpan.FromSeconds(sec));
                WindowHostBridge.CopyTextToClipboard?.Invoke($"{track.DisplayTitle} @ {ts} — {lbl}");
                ShowToast($"Kopyalandı: {ts}");
            }),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Bu Yer İmini Sil", () =>
            {
                PlaylistService.RemoveTrackBookmark(track, sec);
                ShowToast($"Yer imi silindi: {lbl}");
            }, danger: true)
        ];
        OpenContextMenu(e, $"⚑ {lbl}", items);
    }

    async Task LoopFromBookmarkToNextAsync(TrackItem track, TrackCueBookmark bm)
    {
        if (AudioEngine.CurrentTrack is null || !string.Equals(AudioEngine.CurrentTrack.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase))
            await PlayTrackFromActivePlaylistAsync(track);

        double endSec = track.Bookmarks.OrderBy(b => b.Seconds).FirstOrDefault(b => b.Seconds > bm.Seconds + 0.3)?.Seconds
            ?? AudioEngine.Duration.TotalSeconds;
        TimeSpan start = TimeSpan.FromSeconds(bm.Seconds);
        TimeSpan end = TimeSpan.FromSeconds(endSec);
        if (AudioEngine.SetAbLoopRange(start, end))
        {
            AudioEngine.Seek(start);
            ShowToast($"A–B döngüsü: {TrackItem.FormatTime(start)} → {TrackItem.FormatTime(end)}");
        }
        else
        {
            ShowToast("A–B aralığı kurulamadı");
        }
    }

    void SaveAbLoopAsBookmarks(TrackItem track)
    {
        if (AudioEngine.LoopA is not { } a || AudioEngine.LoopB is not { } b) return;
        PlaylistService.AddTrackBookmark(track, a.TotalSeconds, $"A-B Başlangıç ({TrackItem.FormatTime(a)})");
        PlaylistService.AddTrackBookmark(track, b.TotalSeconds, $"A-B Bitiş ({TrackItem.FormatTime(b)})");
        ShowToast($"A–B aralığı 2 yer imi olarak kaydedildi ({TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)})");
    }

    void OpenUpNextContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section($"Sıradaki Çal ({AudioEngine.UpNextQueue.Count})")];
        for (int i = 0; i < AudioEngine.UpNextQueue.Count && i < 12; i++)
        {
            int idx = i;
            var t = AudioEngine.UpNextQueue[idx];
            items.Add(ContextMenuItem.CmdAsync($"{idx + 1}. {t.DisplayTitle}", () => AudioEngine.PlayFromUpNextAtAsync(idx), t.FormatBadge));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Kuyruk Yöneticisini Aç...", () => UpNextModalOpen = true));
        items.Add(ContextMenuItem.Cmd("Kuyruğu Karıştır", () => { AudioEngine.ShuffleUpNext(); ShowToast("Sıradaki kuyruğu karıştırıldı"); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd("Kuyruğu Tersine Çevir", () => { AudioEngine.ReverseUpNext(); ShowToast("Sıradaki kuyruğu tersine çevrildi"); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd("Puana Göre Sırala (★5→★1)", () => { AudioEngine.SortUpNext("rating"); ShowToast("Kuyruk puana göre sıralandı"); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd("Kısadan Uzuna Sırala", () => { AudioEngine.SortUpNext("duration-asc"); ShowToast("Kuyruk süreye göre sıralandı"); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd("Yinelenenleri Temizle", () => { int rem = AudioEngine.DeduplicateUpNext(); ShowToast(rem > 0 ? $"{rem} yinelenen kuyruktan çıkarıldı" : "Kuyrukta yinelenen yok"); }, disabled: AudioEngine.UpNextQueue.Count < 2));
        items.Add(ContextMenuItem.Cmd("Kuyruktan Yeni Playlist Oluştur", CreatePlaylistFromUpNextQueue, disabled: AudioEngine.UpNextQueue.Count == 0));
        if (ActivePlaylist is { } activePl)
            items.Add(ContextMenuItem.Cmd($"Kuyruğu '{activePl.Name}' İçine Ekle", AddUpNextToActivePlaylist, disabled: AudioEngine.UpNextQueue.Count == 0));
        items.Add(ContextMenuItem.Cmd("Kuyruk Yollarını Kopyala", () => CopyTrackPathsToClipboard(AudioEngine.UpNextQueue.ToList()), disabled: AudioEngine.UpNextQueue.Count == 0));
        items.Add(ContextMenuItem.Cmd("Sıradakine Geç", () => _ = AudioEngine.NextAsync(), disabled: AudioEngine.UpNextQueue.Count == 0));
        items.Add(ContextMenuItem.Cmd("Kuyruğu Temizle", () => { AudioEngine.ClearUpNext(); ShowToast("Sıradaki kuyruğu temizlendi"); }, danger: true, disabled: AudioEngine.UpNextQueue.Count == 0));
        OpenContextMenu(e, "Sıradaki Çal Kuyruğu", items);
    }

    void OpenTrackInspector(TrackItem track)
    {
        InspectedTrack = track;
        InspectedGuidDiag = TrackIdentityService.InspectFileGuidStatus(track.FilePath);
        InspectedCoverDataUri = TrackArtService.ExtractArtDataUri(track.FilePath);
    }

    void CloseTrackInspector()
    {
        InspectedTrack = null;
        InspectedGuidDiag = null;
        InspectedCoverDataUri = null;
    }

    void StepInspectedTrack(int delta)
    {
        if (InspectedTrack is null || FilteredTracks.Count < 2) return;
        int curIdx = FilteredTracks.FindIndex(t => string.Equals(t.FilePath, InspectedTrack.FilePath, StringComparison.OrdinalIgnoreCase));
        int nextIdx = curIdx < 0 ? 0 : (curIdx + delta + FilteredTracks.Count) % FilteredTracks.Count;
        OpenTrackInspector(FilteredTracks[nextIdx]);
    }

    void OnGainBadgeClick(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            SearchQuery = string.Equals(SearchQuery.Trim(), "has:gain", StringComparison.OrdinalIgnoreCase) ? string.Empty : "has:gain";
            ShowToast(string.IsNullOrEmpty(SearchQuery) ? "Süzgeç temizlendi" : "Süzgeç: Ses telafili parçalar");
            return;
        }
        OpenTrackInspector(track);
    }

    void RestampInspectedTrack()
    {
        if (InspectedTrack is null) return;
        bool isPlayingNow = AudioEngine.CurrentTrack is not null &&
            string.Equals(AudioEngine.CurrentTrack.FilePath, InspectedTrack.FilePath, StringComparison.OrdinalIgnoreCase);
        string? g = TrackIdentityService.EnsureTrackGuid(InspectedTrack, writeCommentTag: !isPlayingNow);
        InspectedGuidDiag = TrackIdentityService.InspectFileGuidStatus(InspectedTrack.FilePath);
        ShowToast(!string.IsNullOrEmpty(g) ? $"GUID doğrulandı: ⧇{g[..8]}…" : "GUID damgalanamadı");
    }

    void RefreshInspectedTrackMetadata()
    {
        if (InspectedTrack is not { } tr || !File.Exists(tr.FilePath)) { ShowToast("Dosya diskte bulunamadı"); return; }
        bool updated = PlaylistService.RefreshSingleTrackMetadata(tr);
        InspectedGuidDiag = TrackIdentityService.InspectFileGuidStatus(tr.FilePath);
        ShowToast(updated ? "Dosya etiketleri ve süre yenilendi" : "Yeni etiket bilgisi bulunamadı");
        StateHasChanged();
    }

    static string FormatPlaylistTooltip(PlaylistDocument pl)
    {
        double totalSec = 0;
        int guidCnt = 0;
        foreach (var t in pl.Tracks)
        {
            if (t.DurationSeconds > 0) totalSec += t.DurationSeconds;
            if (!string.IsNullOrWhiteSpace(t.TrackGuid)) guidCnt++;
        }
        string dur = totalSec >= 1.0 ? $" · {TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec))}" : string.Empty;
        string miss = pl.MissingCount > 0 ? $" · {pl.MissingCount} kayıp" : string.Empty;
        return $"{pl.Name} · {pl.Tracks.Count} parça{dur} · {guidCnt} GUID{miss}";
    }

    void AddCurrentTrackBookmark()
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null || AudioEngine.Duration <= TimeSpan.Zero) return;
        var bm = PlaylistService.AddTrackBookmark(cur, AudioEngine.Position.TotalSeconds);
        ShowToast($"Yer imi eklendi: {bm.Label}");
    }

    void OpenNamedBookmarkDialog()
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null || AudioEngine.Duration <= TimeSpan.Zero) return;
        NamedBookmarkTrack = cur;
        NamedBookmarkSeconds = AudioEngine.Position.TotalSeconds;
        var existing = cur.Bookmarks.FirstOrDefault(b => Math.Abs(b.Seconds - NamedBookmarkSeconds) < 0.75);
        NamedBookmarkLabel = existing?.Label ?? string.Empty;
    }

    void CancelNamedBookmark() => NamedBookmarkTrack = null;

    void OnNamedBookmarkKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") ConfirmNamedBookmark();
        else if (e.Key == "Escape") CancelNamedBookmark();
    }

    void ConfirmNamedBookmark()
    {
        if (NamedBookmarkTrack is { } tr)
        {
            string timeTag = TrackItem.FormatTime(TimeSpan.FromSeconds(NamedBookmarkSeconds));
            string finalLabel = string.IsNullOrWhiteSpace(NamedBookmarkLabel)
                ? timeTag
                : $"{NamedBookmarkLabel.Trim()} ({timeTag})";
            var bm = PlaylistService.AddTrackBookmark(tr, NamedBookmarkSeconds, finalLabel);
            ShowToast($"Yer imi kaydedildi: {bm.Label}");
        }
        NamedBookmarkTrack = null;
    }

    async Task PlayTrackAtBookmarkAsync(TrackItem track, double seconds, string label)
    {
        CloseTrackInspector();
        await PlayTrackFromActivePlaylistAsync(track);
        AudioEngine.Seek(TimeSpan.FromSeconds(seconds));
        ShowToast($"Yer imi: {label}");
    }

    void JumpFromLibraryStatsCategory(AudioFormatCategory category)
    {
        LibraryStatsModalData = null;
        if (ActivePlaylist is null || !ActivePlaylist.Tracks.Any(t => t.Category == category))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.Tracks.Count(t => t.Category == category))
                .FirstOrDefault(p => p.Tracks.Any(t => t.Category == category));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        SetCategoryFilter(category);
    }

    void JumpFromLibraryStatsExtension(string extBadge)
    {
        LibraryStatsModalData = null;
        string clean = extBadge.Trim().TrimStart('.');
        if (clean.Length == 0) return;
        if (ActivePlaylist is null || !ActivePlaylist.Tracks.Any(t => string.Equals(t.FormatBadge, clean, StringComparison.OrdinalIgnoreCase)))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.Tracks.Count(t => string.Equals(t.FormatBadge, clean, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(p => p.Tracks.Any(t => string.Equals(t.FormatBadge, clean, StringComparison.OrdinalIgnoreCase)));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        ClearTrackFilters();
        SearchQuery = "fmt:" + clean.ToLowerInvariant();
        ShowToast($"Uzantı süzgeci: .{clean.ToUpperInvariant()}");
    }

    void JumpFromLibraryStatsFolder(string folderName)
    {
        LibraryStatsModalData = null;
        string clean = folderName.Trim();
        if (clean.Length == 0) return;
        if (ActivePlaylist is null || !ActivePlaylist.Tracks.Any(t => string.Equals(t.FolderName, clean, StringComparison.OrdinalIgnoreCase)))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.Tracks.Count(t => string.Equals(t.FolderName, clean, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(p => p.Tracks.Any(t => string.Equals(t.FolderName, clean, StringComparison.OrdinalIgnoreCase)));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        ClearTrackFilters();
        SearchQuery = "folder:" + clean;
        ShowToast($"Klasör süzgeci: {clean}");
    }

    void OnInspectorFolderClick(MouseEventArgs e, TrackItem track)
    {
        CloseTrackInspector();
        if (e.ShiftKey)
        {
            CreatePlaylistFromSameFolder(track);
            return;
        }
        string fld = track.FolderName.Trim();
        if (fld.Length == 0) return;
        ClearTrackFilters();
        SearchQuery = "folder:" + fld;
        ShowToast($"Klasör süzgeci: {fld}");
    }

    void OnInspectorQueueClick(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            AudioEngine.PlayNextInQueue(track);
            ShowToast($"Hemen sonraki: {track.DisplayTitle}");
            return;
        }
        AudioEngine.EnqueueUpNext(track);
        ShowToast($"Kuyruğa eklendi: {track.DisplayTitle}");
    }

    void OnInspectorPlaylistChipClick(MouseEventArgs e, PlaylistDocument pl, TrackItem track, bool isMember)
    {
        if (e.ShiftKey)
        {
            PlaylistService.SetActivePlaylist(pl);
            CloseTrackInspector();
            return;
        }
        if (isMember)
        {
            int idx = pl.Tracks.FindIndex(t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase)));
            if (idx >= 0)
            {
                PlaylistService.RemoveTrackAt(pl, idx);
                ShowToast($"'{pl.Name}' listesinden çıkarıldı");
            }
        }
        else
        {
            PlaylistService.AddTrack(pl, track);
            ShowToast($"'{pl.Name}' listesine eklendi");
        }
    }

    void CreatePlaylistFromSameFolder(TrackItem track)
    {
        string? dir = Path.GetDirectoryName(track.FilePath);
        if (string.IsNullOrWhiteSpace(dir)) return;
        var source = ActivePlaylist?.Tracks ?? [];
        var matches = source.Where(t => string.Equals(Path.GetDirectoryName(t.FilePath), dir, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) matches.Add(track);
        string plName = string.IsNullOrWhiteSpace(track.FolderName) ? "Klasör Seçkisi" : track.FolderName;
        var created = PlaylistService.CreatePlaylist(plName);
        int added = PlaylistService.AddTracks(created, matches);
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' oluşturuldu ({added} parça)");
    }

    sealed record EqCurveData(string LinePath, string AreaPath, (string X, string Y)[] Points);

    static EqCurveData BuildEqCurveSvg()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        float[] xs = new float[10];
        float[] ys = new float[10];
        var pts = new (string X, string Y)[10];
        for (int i = 0; i < 10; i++)
        {
            float g = Math.Clamp(AudioEngine.Equalizer.GetGain(i), -12f, 12f);
            xs[i] = 23f + i * 46f;
            ys[i] = 13f - (g / 12f) * 10.5f;
            pts[i] = (xs[i].ToString("F1", inv), ys[i].ToString("F1", inv));
        }
        var sb = new System.Text.StringBuilder();
        sb.Append($"M 0,{ys[0].ToString("F1", inv)} L {xs[0].ToString("F1", inv)},{ys[0].ToString("F1", inv)}");
        for (int i = 0; i < 9; i++)
        {
            float mx = (xs[i] + xs[i + 1]) * 0.5f;
            float my = (ys[i] + ys[i + 1]) * 0.5f;
            sb.Append($" Q {xs[i].ToString("F1", inv)},{ys[i].ToString("F1", inv)} {mx.ToString("F1", inv)},{my.ToString("F1", inv)}");
        }
        sb.Append($" T {xs[9].ToString("F1", inv)},{ys[9].ToString("F1", inv)} L 460,{ys[9].ToString("F1", inv)}");
        string line = sb.ToString();
        string area = line + " L 460,13 L 0,13 Z";
        return new EqCurveData(line, area, pts);
    }

    static string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }

    int PaletteSelectedIndex;

    void OpenCommandPalette()
    {
        CommandPaletteOpen = true;
        CommandPaletteQuery = string.Empty;
        PaletteSelectedIndex = 0;
        ActiveContextMenu = null;
    }

    void CloseCommandPalette() => CommandPaletteOpen = false;

    void OnPaletteQueryChanged(string? v)
    {
        CommandPaletteQuery = v ?? string.Empty;
        PaletteSelectedIndex = 0;
    }

    async Task OnPaletteKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") { CloseCommandPalette(); return; }
        var entries = GetFilteredPaletteEntries();
        if (entries.Count == 0) return;

        if (e.Key == "ArrowDown")
        {
            PaletteSelectedIndex = (PaletteSelectedIndex + 1) % entries.Count;
            return;
        }
        if (e.Key == "ArrowUp")
        {
            PaletteSelectedIndex = (PaletteSelectedIndex - 1 + entries.Count) % entries.Count;
            return;
        }
        if (e.Key == "Enter")
        {
            int idx = Math.Clamp(PaletteSelectedIndex, 0, entries.Count - 1);
            await ExecutePaletteEntryAsync(entries[idx]);
        }
    }

    async Task ExecutePaletteEntryAsync(PaletteEntry entry)
    {
        CommandPaletteOpen = false;
        await entry.Run();
        StateHasChanged();
    }

    List<PaletteEntry> GetFilteredPaletteEntries()
    {
        string q = CommandPaletteQuery.Trim();
        List<PaletteEntry> results = [];

        bool Matches(string a, string b = "") =>
            q.Length == 0 ||
            a.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            b.Contains(q, StringComparison.OrdinalIgnoreCase);

        // Quick commands
        List<PaletteEntry> commands =
        [
            new("KOMUT", "Kompakt Şerit Modu (Shade)", "Oynatıcıyı 44px şeride katla/aç", () => { TogglePlayerShadeMode(); return Task.CompletedTask; }),
            new("KOMUT", Strings.HideToTrayLabel, "Tüm pencereleri sistem tepsisine gizle", () => { WindowHostBridge.HideToTray?.Invoke(); return Task.CompletedTask; }),
            new("KOMUT", "Pencereleri Hizala", "Tüm modülleri düzenli yerleştir", () => { ArrangeWindows(); return Task.CompletedTask; }),
            new("KOMUT", "Tüm Playlistleri GUID ile Onar", "Taşınan dosyaları ⧇ kimliğiyle bul", RepairAllPlaylistsAsync),
            new("KOMUT", "Tüm Playlistlerde Yinelenenleri Temizle", "Her playlistteki yinelenen kayıtları Ctrl+Z güvenliğiyle temizle", () => { DeduplicateAllPlaylists(); return Task.CompletedTask; }),
            new("KOMUT", "Tüm Playlistlerde Eksikleri Temizle", "Diskte bulunamayan kırık kayıtları Ctrl+Z güvenliğiyle temizle", () => { RemoveMissingAllPlaylists(); return Task.CompletedTask; }),
            new("KOMUT", "Kütüphane & Dinleme Özeti", "Toplam parça, GUID kapsamı ve en çok dinlenenler", () => { OpenLibraryOverviewModal(); return Task.CompletedTask; }),
            new("KOMUT", "Tüm Playlistleri Tek Listede Birleştir", "Tüm listeleri bozmadan tekilleştirilmiş birleşik koleksiyon oluştur", () => { MergeAllPlaylistsFromMenu(); return Task.CompletedTask; }),
            new("KOMUT", "Son Çalınanlar Geçmişi (Ctrl+H)", "Oturumda dinlenen son 60 parça", () => { HistoryModalOpen = true; return Task.CompletedTask; }),
            new("KOMUT", "Sıradaki Çal Kuyruk Yöneticisi (Shift+Q)", $"Kuyruktaki {AudioEngine.UpNextQueue.Count} parçayı sırala veya listeye çevir", () => { UpNextModalOpen = true; return Task.CompletedTask; }),
            new("KOMUT", "Sıradaki Çal Kuyruğunu Karıştır", "Öncelikli kuyruk sırasını rastgele karıştır", () => { AudioEngine.ShuffleUpNext(); ShowToast(AudioEngine.UpNextQueue.Count >= 2 ? "Sıradaki kuyruğu karıştırıldı" : "Karıştırmak için en az 2 parça gerekli"); return Task.CompletedTask; }),
            new("KOMUT", "Sıradaki Çal Kuyruğunu Tersine Çevir", "Öncelikli kuyruktaki parça sırasını ters çevir", () => { AudioEngine.ReverseUpNext(); ShowToast(AudioEngine.UpNextQueue.Count >= 2 ? "Sıradaki kuyruğu tersine çevrildi" : "Tersine çevirmek için en az 2 parça gerekli"); return Task.CompletedTask; }),
            new("KOMUT", "UserData Klasörünü Aç", "Playlistler, ayarlar, yedekler ve GUID indeksi klasörünü Explorer'da aç", () => { OpenUserDataFolder(); return Task.CompletedTask; }),
            new("KOMUT", "Panodan Dosya / Klasör Yapıştır", "Explorer'dan kopyalanan müzikleri veya dosya yollarını aktif playliste ekle (Ctrl+V)", PastePathsFromClipboardAsync),
            new("KOMUT", "Aktif Playlisti Markdown Tablosu Olarak Kopyala", "Puan, süre ve notlarla Markdown tablosunu panoya al", () => { if (ActivePlaylist is { } ap) { WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistAsMarkdown(ap)); ShowToast($"'{ap.Name}' Markdown olarak kopyalandı"); } return Task.CompletedTask; }),
            new("KOMUT", "Aktif Playlisti CSV Olarak Dışa Aktar (.csv)...", "Excel uyumlu UTF-8 CSV dosyası oluştur", () => ActivePlaylist is { } ap ? ExportPlaylistCsvAsync(ap) : Task.CompletedTask),
            new("KOMUT", "Aktif Playlisti HTML Raporu Olarak Dışa Aktar (.html)...", "Aranabilir, tek-dosya koyu stüdyo HTML tablosu oluştur", () => ActivePlaylist is { } ap ? ExportPlaylistHtmlAsync(ap) : Task.CompletedTask),
            new("KOMUT", "Aktif Playlist Sırasını Tersine Çevir", "Parça sırasını ters çevir (Ctrl+Z ile geri alınabilir)", () => { if (ActivePlaylist is { } ap) { PlaylistService.SortTracks(ap, "reverse"); ShowToast($"'{ap.Name}' sırası tersine çevrildi (Ctrl+Z)"); } return Task.CompletedTask; }),
            new("KOMUT", "Aktif Playlisti Puana Göre Sırala (★5→★1)", "Yüksek puanlı parçaları en üste al (Ctrl+Z)", () => { if (ActivePlaylist is { } ap) { PlaylistService.SortTracks(ap, "rating"); ShowToast($"'{ap.Name}' puana göre sıralandı (Ctrl+Z)"); } return Task.CompletedTask; }),
            new("KOMUT", "Aktif Playlisti Süreye Göre Sırala (Kısa→Uzun)", "Kısa parçaları en üste al (Ctrl+Z)", () => { if (ActivePlaylist is { } ap) { PlaylistService.SortTracks(ap, "duration-asc"); ShowToast($"'{ap.Name}' kısadan uzuna sıralandı (Ctrl+Z)"); } return Task.CompletedTask; }),
            new("KOMUT", "Dosya Adından Sanatçı - Başlık Ayrıştır", "Aktif listede 'Sanatçı - Parça' dosya adlarını temizle (Ctrl+Z)", () => { if (ActivePlaylist is { } ap) { int c = PlaylistService.ParseArtistsFromFilenames(ap); ShowToast(c > 0 ? $"{c} parçada Sanatçı & Başlık ayrıştırıldı" : "Ayrıştırılacak parça bulunamadı"); } return Task.CompletedTask; }),
            new("KOMUT", "Aktif Listeyi Kategorilere Göre Böl", "Mevcut listeyi bozmadan kategori alt-listeleri oluştur", () => { if (ActivePlaylist is { } ap) { var p = PlaylistService.SplitPlaylistByCategory(ap); ShowToast(p.Count > 0 ? $"{p.Count} kategori alt-listesi oluşturuldu" : "Bölünecek 2+ kategori yok"); } return Task.CompletedTask; }),
            new("KOMUT", "Aktif Listeyi 50'şer Parçalık Bölümlere Ayır", "Büyük playlisti bozmadan 50'şer parçalık alt-listelere böl", () => { if (ActivePlaylist is { } ap) { var p = PlaylistService.SplitPlaylistIntoChunks(ap, 50); ShowToast(p.Count > 0 ? $"{p.Count} bölüm oluşturuldu" : "Bölmek için 51+ parça gerekli"); } return Task.CompletedTask; }),
            new("KOMUT", "İsimli Yer İmi Ekle (Shift+B)", "Aktif saniyeye özel etiketli yer imi koy", () => { OpenNamedBookmarkDialog(); return Task.CompletedTask; }),
            new("KOMUT", "Parça Bilgisi & GUID İncele (I)", "Kapak, puan, ses telafisi ve ⧇GUID durumu", () => { if ((SelectedTrack ?? AudioEngine.CurrentTrack) is { } ti) OpenTrackInspector(ti); return Task.CompletedTask; }),
            new("KOMUT", "Hızlı 5 sn A-B Döngüsü", "Mevcut saniyeden 5 saniyelik A-B döngüsü kur", () => { AudioEngine.SetQuickAbLoop(5); return Task.CompletedTask; }),
            new("KOMUT", "Hızlı 10 sn A-B Döngüsü", "Mevcut saniyeden 10 saniyelik A-B döngüsü kur", () => { AudioEngine.SetQuickAbLoop(10); return Task.CompletedTask; }),
            new("KOMUT", "Aktif Playlist Ses Seviyesini Dengele (-14 dBFS)", "Tüm parçaların RMS/Tepe sesini ölçüp GainDb uygula", () => AnalyzePlaylistLoudnessFromMenuAsync(ActivePlaylist)),
            new("KOMUT", "Klasördeki Playlistleri Toplu İçe Aktar...", "Klasördeki tüm .dpl / .m3u8 / .pls / .mcppl listelerini aktar", ImportPlaylistsFromFolderAsync),
            new("KOMUT", "Tüm Playlistleri .m3u8 Klasörüne Aktar...", "Tüm playlistleri standart .m3u8 olarak tek klasöre dışa aktar", ExportAllPlaylistsM3u8Async),
            new("KOMUT", "Tüm Playlistleri .mcppl Klasörüne Yedekle...", "Tüm playlistleri GUID, puan, yer imi ve notlarla kayıpsız .mcppl aktar", ExportAllPlaylistsMcpplAsync),
            new("KOMUT", "Stüdyo DIM %25 Aç / Kapat (Shift+M)", AudioEngine.IsDimmed ? "DIM aktif (eski sese dön)" : "Sesi geçici %25 kısık moda al", () => { ToggleDim(); return Task.CompletedTask; }),
            new("KOMUT", "Sonraki EQ Ön Ayarına Geç (Alt+X)", $"Aktif: {AudioEngine.Equalizer.ActivePreset}", () => { CycleEqPreset(1); return Task.CompletedTask; }),
            new("KOMUT", "Oynatma Hızını 1.00x Sıfırla (Backspace)", $"Aktif hız: {AudioEngine.PlaybackSpeed:0.##}x", () => { SetPlaybackSpeed(1.0f); return Task.CompletedTask; }),
            new("KOMUT", "Sonraki Temaya Geç (Alt+T)", $"Aktif tema: {ThemeManager.Current.Name}", () => CycleThemeAsync(1)),
            new("KOMUT", "Bu Parçadan Sonra Durdur (Alt+S)", AudioEngine.StopAfterCurrentTrack ? "Açık (iptal etmek için seç)" : "Parça bitince otomatik durdur", () => { ToggleStopAfterCurrentTrack(); return Task.CompletedTask; }),
            new("KOMUT", "Her Zaman Üstte Aç / Kapat (Alt+A)", IsAlwaysOnTop ? "Açık" : "Kapalı", () => { ToggleAlwaysOnTop(); return Task.CompletedTask; }),
            new("KOMUT", "Pencere Opaklığını Döngüle (Alt+O)", $"Aktif: %{AppSettings.WindowOpacity.Value} (%100 → %90 → %80)", () => { CycleWindowOpacity(); return Task.CompletedTask; }),
            new("KOMUT", "Odak Modu Aç / Kapat (Alt+F)", _focusHiddenPanels is { Count: > 0 } ? $"Aktif ({_focusHiddenPanels.Count} panel gizli)" : "Yalnızca ana çaları bırak, yan panelleri gizle", () => { ToggleFocusMode(); return Task.CompletedTask; }),
            new("KOMUT", "Uyku Zamanlayıcısı Döngüsü (Alt+Z)", AudioEngine.SleepTimerRemaining is { } srem ? $"Aktif: {Math.Ceiling(srem.TotalMinutes):0} dk" : "Kapalı → 15 dk → 30 dk → 60 dk", () => { CycleSleepTimer(); return Task.CompletedTask; }),
            new("KOMUT", "Dalga Formu Seek Bar Aç / Kapat (Alt+V)", AppSettings.ShowSeekWaveform.Value ? "Açık" : "Kapalı", () => { ToggleSeekWaveform(); return Task.CompletedTask; }),
            new("KOMUT", "Görselleştirici Peak-Hold Aç / Kapat (Alt+P)", AppSettings.VisualizerPeakHold.Value ? "Açık" : "Kapalı", ToggleVisualizerPeakHoldAsync),
            new("KOMUT", "Otomatik RMS Ses Dengeleme Aç / Kapat (Alt+N)", AppSettings.AutoNormalizeLoudness.Value ? "Açık (-14 dBFS)" : "Kapalı", () => { ToggleAutoNormalizeLoudness(); return Task.CompletedTask; }),
            new("KOMUT", "Aktif Playlisti JSON Olarak Dışa Aktar (.json)...", "Tüm parça alanlarını (GUID, puan, yer imi, not) JSON olarak kaydet", () => ActivePlaylist is { } ap ? ExportPlaylistJsonAsync(ap) : Task.CompletedTask),
            new("KOMUT", "Rastgele Keşif Çal (R)", "Koleksiyondan rastgele bir parçaya zıpla", PlayRandomDiscoveryAsync),
            new("KOMUT", "Parça İçinde Rastgele Bir Konuma Zıpla", "Çalan parçanın %10–%85 arasında rastgele bir saniyesine atla", () => { SeekRandomPosition(); return Task.CompletedTask; }),
            new("KOMUT", "Aktif Listeden Rastgele 15 Parçalık Mini Liste", "Aktif playlistten rastgele en fazla 15 parçalık yeni seçki oluştur", () => { if (ActivePlaylist is { } ap && PlaylistService.CreateRandomSamplePlaylist(ap, 15) is { } s) { PlaylistService.SetActivePlaylist(s); ShowToast($"'{s.Name}' oluşturuldu ({s.Tracks.Count} parça)"); } return Task.CompletedTask; }),
            new("KOMUT", "Parça Sonu Sessizliği Atla", AppSettings.SkipSilenceEnabled.Value ? "Açık (kapatmak için seç)" : "Kapalı (açmak için seç)", () => { ToggleSkipSilence(); return Task.CompletedTask; }),
            new("KOMUT", Strings.FindUncategorizedLabel, "Hiçbir playlistte olmayan parçaları topla", FindUncategorizedInFolderAsync),
            new("KOMUT", "Çoklu Listedeki Ortak Parçalar", "2+ playlistte birden bulunan parçaları inceleme listesinde topla", () => { CreateCrossPlaylistDuplicatesFromMenu(); return Task.CompletedTask; }),
            new("KOMUT", "Retro & Demoscene Seçkisi", "Tüm Keygen, Konsol, Egzotik ve Codec2 parçalarını topla", () => { CreateSmartPlaylistFromMenu("retro"); return Task.CompletedTask; }),
            new("KOMUT", "Hiç Dinlenmemişler", "Henüz 0 kez çalınan parçaları kürasyon listesinde topla", () => { CreateSmartPlaylistFromMenu("unplayed"); return Task.CompletedTask; }),
            new("KOMUT", "Yer İmli Parçalar (⚑)", "İçinde zaman damgalı yer imi bulunan tüm parçaları topla", () => { CreateSmartPlaylistFromMenu("bookmarked"); return Task.CompletedTask; }),
            new("KOMUT", "Not & Etiketli Parçalar (#)", "Not veya #etiket eklediğin tüm parçaları topla", () => { CreateSmartPlaylistFromMenu("noted"); return Task.CompletedTask; }),
            new("KOMUT", "Ses Telafili Parçalar (±dB)", "Özel veya -14 dBFS ses telafisi uygulanmış parçaları topla", () => { CreateSmartPlaylistFromMenu("gained"); return Task.CompletedTask; }),
            new("KOMUT", "Uzun Parçalar (4+ dk)", "4 dakika ve üzeri uzun parçaları topla", () => { CreateSmartPlaylistFromMenu("long"); return Task.CompletedTask; }),
            new("KOMUT", "Kısa Parçalar (< 2 dk)", "2 dakikadan kısa hızlı parçaları topla", () => { CreateSmartPlaylistFromMenu("short"); return Task.CompletedTask; }),
            new("KOMUT", "Kayıpsız Arşiv (FLAC/WAV)", "Tüm FLAC/WAV/WV/APE kayıpsız parçaları topla", () => { CreateSmartPlaylistFromMenu("lossless"); return Task.CompletedTask; }),
            new("KOMUT", "En Yeni Dosyalar (Son 30)", "Diskteki en yeni 30 müzik dosyasını topla", () => { CreateSmartPlaylistFromMenu("recent-files"); return Task.CompletedTask; }),
            new("KOMUT", "Sanatçısız Parçalar", "Sanatçı etiketi boş olan parçaları düzenleme listesinde topla", () => { CreateSmartPlaylistFromMenu("no-artist"); return Task.CompletedTask; }),
            new("KOMUT", "Yalnızca Tek Listedekiler", "Sadece tek bir playlistte bulunan benzersiz parçaları topla", () => { CreateSmartPlaylistFromMenu("unique-only"); return Task.CompletedTask; }),
            new("KOMUT", "Tüm Eksik Parçalar", "Tüm playlistlerdeki diskte bulunamayan parçaları onarım listesinde topla", () => { CreateSmartPlaylistFromMenu("all-missing"); return Task.CompletedTask; }),
            new("KOMUT", "Yüksek Telafililer (≥3 dB)", "Mutlak ses telafisi 3 dB ve üzeri olan parçaları topla", () => { CreateSmartPlaylistFromMenu("high-gain"); return Task.CompletedTask; }),
            new("KOMUT", "Konsol & Chiptune Seçkisi", "Tüm SPC/NSF/GBS/VGM/SID konsol müziklerini topla", () => { CreateSmartPlaylistFromMenu("console-chip"); return Task.CompletedTask; }),
            new("KOMUT", "Aktif Playlist İstatistik Özetini Kopyala", "Parça, süre, GUID kapsamı, format dağılımı ve top-3 özetini panoya al", () => { if (ActivePlaylist is { } ap) CopyPlaylistStatsSummary(ap); return Task.CompletedTask; }),
            new("KOMUT", "EQ Ayarını Panoya Kopyala", "10-band EQ, Preamp, Denge ve Genişliği MCP-EQ olarak kopyala", () => { CopyEqToClipboard(); return Task.CompletedTask; }),
            new("KOMUT", "Panodan EQ Yapıştır", "Panodaki MCP-EQ:... ayarını canlı uygula", PasteEqFromClipboardAsync),
            new("KOMUT", "EQ Otomatik Headroom (Clipping Önle)", "En yüksek EQ bandına göre Preamp'ı otomatik dengele", () => { ApplyEqAutoHeadroom(); return Task.CompletedTask; }),
            new("KOMUT", "MIDI SoundFont Klasörünü Aç (.sf2)", "Özel .sf2 SoundFont eklemek için klasörü Explorer'da aç", () => { OpenSoundFontsFolder(); return Task.CompletedTask; }),
            new("KOMUT", "Playlistleri Kısayol [1–9] Sırasına Diz", "1–9 kısayol atanmış listeleri en üste al", () => { PlaylistService.SortPlaylists("hotkey"); ShowToast("Playlistler kısayol sırasına dizildi"); return Task.CompletedTask; }),
            new("KOMUT", "Kısayolları [1–9] Sırayla Otomatik Ata", "İlk 9 playliste mevcut sırasıyla [1]–[9] kısayol tuşlarını ata", () => { int n = PlaylistService.AutoAssignHotkeySlots(); ShowToast($"İlk {n} playliste [1–{n}] kısayolları atandı"); return Task.CompletedTask; }),
            new("KOMUT", "Playlistleri A–Z Sırala", "Tüm playlistleri alfabetik sırala", () => { PlaylistService.SortPlaylists("name-asc"); ShowToast("Playlistler A–Z sıralandı"); return Task.CompletedTask; }),
            new("KOMUT", "Playlistleri En Çok Dinlenene Göre Sırala", "Toplam çalma sayısına göre en aktif listeleri üste al", () => { PlaylistService.SortPlaylists("plays-desc"); ShowToast("En çok dinlenen playlistler üste alındı"); return Task.CompletedTask; }),
            new("KOMUT", "Playlistleri Puan Sayısına Göre Sırala", "En çok yıldızlanmış playlistleri üste al", () => { PlaylistService.SortPlaylists("rated-desc"); ShowToast("En çok puanlı playlistler üste alındı"); return Task.CompletedTask; }),
            new("KOMUT", "Parça Sonuna 10 sn Kala Atla (Outro)", "Çalan parçanın bitimine 10 saniye kala zıpla", () => { SeekToOutro(10); return Task.CompletedTask; }),
            new("KOMUT", Strings.BatchStampGuidLabel, "Tüm playlistlerde ⧇ ADS + Comment damgala", BatchStampAllPlaylistsAsync),
            new("KOMUT", "Aktif Playlist Süre & Sanatçı Tara", "Eksik süre ve sanatçı etiketlerini doldur", EnrichActivePlaylistMetadataAsync),
            new("KOMUT", "Listedeki Klasörlerden Yeni Müzikleri Tara", "Aktif playlist klasörlerindeki yeni dosyaları listeye ekle", () => ActivePlaylist is { } ap ? ScanNewFilesInPlaylistFoldersAsync(ap) : Task.CompletedTask),
            new("KOMUT", "Çalan Parçanın Klasörünü Aktif Listeye Ekle", "Çalan veya seçili parçanın klasöründeki tüm müzikleri aktif playliste ekle", () => { AddTrackFolderToActivePlaylist(AudioEngine.CurrentTrack ?? SelectedTrack); return Task.CompletedTask; }),
            new("KOMUT", "Çalan Parçayı Listeden Kaldır & Sonrakine Geç", "Aktif playlistten çıkarıp hemen sonraki parçaya geç (Ctrl+Del / Ctrl+Z)", RemoveCurrentTrackAndPlayNextAsync),
            new("KOMUT", Strings.BackupWorkspaceLabel, "Playlist + GUID + Düzen .zip yedeği", () => { CreateWorkspaceBackupZip(); return Task.CompletedTask; }),
            new("KOMUT", "Keygen Tracker Penceresi", "Aç / Gizle", () => { ToggleWindow(LayoutService.PanelTracker); return Task.CompletedTask; }),
            new("KOMUT", "10-Band Equalizer Penceresi", "Aç / Gizle", () => { ToggleWindow(LayoutService.PanelEq); return Task.CompletedTask; }),
            new("KOMUT", "Ayarlar Penceresi", "Tema, Dil, GUID, Profiller", () => { ToggleWindow(LayoutService.PanelSettings); return Task.CompletedTask; }),
            new("KOMUT", "Özelleştirme Modu", "Butonları taşı / Alt+Sürükle kopyala", () => { ToggleCustomizeMode(); return Task.CompletedTask; })
        ];
        foreach (var th in AppThemes.All)
        {
            string tn = th.Name;
            commands.Add(new("TEMA", tn, "Tema uygula", () => SelectTheme(tn)));
        }
        foreach (var pr in LayoutService.Config.SavedPresets)
        {
            string pn = pr.Name;
            commands.Add(new("PROFİL", pn, "Düzen profilini yükle", () => { LoadLayoutPreset(pn); return Task.CompletedTask; }));
        }

        // Playlists
        foreach (var pl in PlaylistService.Playlists)
        {
            if (Matches(pl.Name, "playlist"))
            {
                var targetPl = pl;
                results.Add(new("LİSTE", pl.Name, $"{pl.Tracks.Count} parça", () => { PlaylistService.SetActivePlaylist(targetPl); return Task.CompletedTask; }));
            }
        }

        // Library #hashtags
        foreach (var (tag, cnt) in ExtractAllLibraryHashTags())
        {
            if (Matches(tag, "etiket tag #"))
            {
                string capTag = tag;
                results.Add(new("ETİKET", capTag, $"{cnt} parça · tıkla: süz", () => { ClearTrackFilters(); SearchQuery = capTag; ShowToast($"Etiket süzgeci: {capTag}"); return Task.CompletedTask; }));
            }
        }

        // Tracks across playlists (up to 14 matches; supports all smart operators like fmt:, cat:, r>=4, #tag)
        int trackHits = 0;
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in PlaylistService.Playlists)
        {
            foreach (var t in pl.Tracks)
            {
                if (trackHits >= 14) break;
                if (!seen.Add(t.FilePath)) continue;
                if (q.Length == 0 || MatchesTrackSearchQuery(t, q))
                {
                    var track = t;
                    var parentPl = pl;
                    string durPart = t.DurationSeconds > 0 ? $" · {t.FormattedDuration}" : string.Empty;
                    string ratePart = t.Rating > 0 ? $" · ★{t.Rating}" : string.Empty;
                    string folderPart = !string.IsNullOrWhiteSpace(t.FolderName) ? $" · {t.FolderName}" : string.Empty;
                    results.Add(new(t.FormatBadge, t.DisplayTitle, $"{pl.Name}{durPart}{ratePart}{folderPart}", () => AudioEngine.PlayFromListAsync(parentPl.Tracks, track), track));
                    trackHits++;
                }
            }
            if (trackHits >= 14) break;
        }

        foreach (var cmd in commands)
        {
            if (Matches(cmd.Title, cmd.Subtitle)) results.Add(cmd);
        }

        return results.Take(24).ToList();
    }

    void SelectSoundFont(string sfName)
    {
        AppSettings.SelectedSoundFont.Value = sfName;
        ApplicationServices.SaveSettings();
        ShowToast($"MIDI SoundFont: {Path.GetFileNameWithoutExtension(sfName)}");
    }

    void OpenSoundFontsFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.SoundFontsDirectory);
            WindowHostBridge.OpenInExplorer?.Invoke(AppPaths.SoundFontsDirectory);
            ShowToast("SoundFonts (.sf2) klasörü açıldı");
        }
        catch { }
    }

    void AddSiblingTracksFromFolder(TrackItem track)
    {
        string? dir = Path.GetDirectoryName(track.FilePath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir) || ActivePlaylist is null) return;
        List<TrackItem> siblings = [];
        foreach (string f in Directory.EnumerateFiles(dir))
        {
            if (FormatCatalog.IsSupportedAudioFile(f))
                siblings.Add(TrackItem.FromFilePath(f));
        }
        int added = PlaylistService.AddTracks(ActivePlaylist, siblings);
        if (added > 0) _ = PlaylistService.EnrichPlaylistMetadataAsync(ActivePlaylist);
        ShowToast(added > 0 ? $"Klasörden {added} yeni parça eklendi" : "Bu klasördeki tüm müzikler zaten listede");
    }

    void HandleTrackStartedRecord(TrackItem track)
    {
        PlaylistService.RecordTrackPlayed(track);
        _ = Task.Run(() =>
        {
            var art = TrackArtService.ExtractArt(track.FilePath);
            WindowHostBridge.UpdateMediaSessionThumbnail?.Invoke(art?.Bytes);
        });
    }

    void ToggleGlobalMediaKeys(bool enabled)
    {
        AppSettings.EnableGlobalMediaKeys.Value = enabled;
        ApplicationServices.SaveSettings();
        WindowHostBridge.SetGlobalMediaKeysEnabled?.Invoke(enabled);
        ShowToast(enabled ? "Global medya tuşları etkin" : "Global medya tuşları kapalı");
    }

    void SaveCurrentLayoutPreset()
    {
        string name = string.IsNullOrWhiteSpace(NewPresetName) ? $"Profil {LayoutService.Config.SavedPresets.Count + 1}" : NewPresetName.Trim();
        LayoutService.SaveLayoutPreset(name);
        NewPresetName = string.Empty;
        ShowToast($"Düzen profili kaydedildi: {name}");
    }

    void LoadLayoutPreset(string name)
    {
        if (LayoutService.ApplyLayoutPreset(name))
        {
            WindowHostBridge.ApplySavedLayoutToWindows?.Invoke();
            ShowToast($"Düzen profili yüklendi: {name}");
        }
    }

    void DeleteLayoutPreset(string name)
    {
        if (LayoutService.DeleteLayoutPreset(name))
            ShowToast($"Profil silindi: {name}");
    }

    void OpenTrackerContextMenu(MouseEventArgs e)
    {
        string? copyText = ShowTrackerSamples && LiveTracker?.SampleNames is { Length: > 0 }
            ? string.Join(Environment.NewLine, LiveTracker.SampleNames)
            : (!string.IsNullOrWhiteSpace(LiveTracker?.EmbeddedComments)
                ? LiveTracker.EmbeddedComments
                : (LiveTracker?.SampleNames is { Length: > 0 } ? string.Join(Environment.NewLine, LiveTracker.SampleNames) : null));

        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd("Yorum / Sample Mesajını Kopyala", () =>
            {
                if (!string.IsNullOrWhiteSpace(copyText))
                {
                    WindowHostBridge.CopyTextToClipboard?.Invoke(copyText);
                    ShowToast("Tracker mesajı kopyalandı");
                }
            }, disabled: string.IsNullOrWhiteSpace(copyText)),
            ContextMenuItem.Cmd("Pattern Matrisini ASCII Kopyala", () => CopyTrackerPatternAscii(LiveTracker), disabled: LiveTracker?.VisibleRows is not { Length: > 0 }),
            ContextMenuItem.Cmd("Teknik Özeti Kopyala", () => { if (LiveTracker is { } lt) CopyTrackerTechSummary(lt); }, disabled: LiveTracker is null),
            ContextMenuItem.Cmd("Pattern Başa Sar (ORD 00)", () => { if (AudioEngine.JumpTrackerOrder(0)) { LiveTracker = AudioEngine.GetTrackerSnapshot(); ShowToast("Pattern başa sarıldı: ORD 00"); } }, disabled: LiveTracker is null),
            ContextMenuItem.Cmd("Önceki Pattern (ORD −1)", () => StepTrackerOrder(-1), disabled: LiveTracker is null || LiveTracker.TotalOrders <= 1),
            ContextMenuItem.Cmd("Sonraki Pattern (ORD +1)", () => StepTrackerOrder(+1), disabled: LiveTracker is null || LiveTracker.TotalOrders <= 1),
            ContextMenuItem.Cmd("Örnek Adlarını (Samples) Göster", () => ShowTrackerSamples = !ShowTrackerSamples, isChecked: ShowTrackerSamples, disabled: LiveTracker?.SampleNames is not { Length: > 0 }),
            ContextMenuItem.Cmd("Susturmaları Tersine Çevir (Invert)", InvertTrackerChannelMutes, disabled: LiveTracker is null),
            ContextMenuItem.Cmd("Yalnızca Tek Kanallar (C1, C3…)", () => ApplyTrackerChannelMask("Tek Kanallar", (c, _) => c % 2 == 1), disabled: LiveTracker is null || LiveTracker.ChannelCount < 2),
            ContextMenuItem.Cmd("Yalnızca Çift Kanallar (C2, C4…)", () => ApplyTrackerChannelMask("Çift Kanallar", (c, _) => c % 2 == 0), disabled: LiveTracker is null || LiveTracker.ChannelCount < 2),
            ContextMenuItem.Cmd("Yalnızca İlk Yarı Kanallar", () => ApplyTrackerChannelMask("İlk Yarı Kanallar", (c, n) => c >= n / 2), disabled: LiveTracker is null || LiveTracker.ChannelCount < 2),
            ContextMenuItem.Cmd("Yalnızca İkinci Yarı Kanallar", () => ApplyTrackerChannelMask("İkinci Yarı Kanallar", (c, n) => c < n / 2), disabled: LiveTracker is null || LiveTracker.ChannelCount < 2),
            ContextMenuItem.Cmd("Tüm Kanalları Aç (Unmute)", UnmuteAllTrackerChannels, disabled: LiveTracker is null),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Tracker Tempo"),
            ContextMenuItem.Cmd("0.75x", () => SetTrackerTempo(0.75), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.TempoFactor - 0.75) < 0.05),
            ContextMenuItem.Cmd("1.0x (Normal)", () => SetTrackerTempo(1.0), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.TempoFactor - 1.0) < 0.05),
            ContextMenuItem.Cmd("1.25x", () => SetTrackerTempo(1.25), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.TempoFactor - 1.25) < 0.05),
            ContextMenuItem.Cmd("1.5x", () => SetTrackerTempo(1.5), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.TempoFactor - 1.5) < 0.05),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Tracker Pitch"),
            ContextMenuItem.Cmd("0.75x", () => SetTrackerPitch(0.75), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.PitchFactor - 0.75) < 0.05),
            ContextMenuItem.Cmd("1.0x (Normal)", () => SetTrackerPitch(1.0), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.PitchFactor - 1.0) < 0.05),
            ContextMenuItem.Cmd("1.25x", () => SetTrackerPitch(1.25), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.PitchFactor - 1.25) < 0.05),
            ContextMenuItem.Cmd("1.5x", () => SetTrackerPitch(1.5), isChecked: LiveTracker is not null && Math.Abs(LiveTracker.PitchFactor - 1.5) < 0.05),
            ContextMenuItem.Cmd("Tempo & Pitch Sıfırla (1.0x)", () => { SetTrackerTempo(1.0); SetTrackerPitch(1.0); ShowToast("Tracker Tempo & Pitch: 1.0x"); }),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Örnekleme Filtresi"),
            ContextMenuItem.Cmd("RAW (Amiga / DOS Sert)", () => SetTrackerInterpolation(1), isChecked: AppSettings.TrackerInterpolation.Value == 1),
            ContextMenuItem.Cmd("LIN (Doğrusal)", () => SetTrackerInterpolation(2), isChecked: AppSettings.TrackerInterpolation.Value == 2),
            ContextMenuItem.Cmd("SINC (8-Tap Yumuşak)", () => SetTrackerInterpolation(8), isChecked: AppSettings.TrackerInterpolation.Value == 8),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Her Zaman Üstte Tut", ToggleAlwaysOnTop, isChecked: IsAlwaysOnTop),
            ContextMenuItem.Cmd("Pencereyi Gizle", CloseCurrentWindow)
        ];
        OpenContextMenu(e, "Keygen Tracker", items);
    }

    void OpenEqContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd(AudioEngine.Equalizer.Enabled ? "EQ Devre Dışı Bırak" : "EQ Etkinleştir", () =>
            {
                AudioEngine.Equalizer.Bypassed = false;
                AudioEngine.Equalizer.Enabled = !AudioEngine.Equalizer.Enabled;
                AudioEngine.Equalizer.SaveToSettings();
            }, isChecked: AudioEngine.Equalizer.Enabled),
            ContextMenuItem.Cmd("A/B Bypass (Ham Sesle Karşılaştır)", ToggleEqBypass, isChecked: AudioEngine.Equalizer.Bypassed),
            ContextMenuItem.Cmd("Otomatik Headroom (Clipping Önle)", ApplyEqAutoHeadroom),
            ContextMenuItem.Cmd("Eğriyi Yumuşat (×0.5)", () => ScaleEqCurve(0.5f)),
            ContextMenuItem.Cmd("Eğriyi Güçlendir (×1.25)", () => ScaleEqCurve(1.25f)),
            ContextMenuItem.Cmd("Eğriyi Tersine Çevir (±)", InvertEqCurve),
            ContextMenuItem.Cmd("EQ Ayarını Panoya Kopyala", CopyEqToClipboard),
            ContextMenuItem.CmdAsync("Panodan EQ Yapıştır", PasteEqFromClipboardAsync),
            ContextMenuItem.Cmd("Tüm EQ Ayarlarını Sıfırla (Flat / 0 dB / C)", ResetAllEqSettings),
            ContextMenuItem.Sep(),
            ContextMenuItem.Section("Ön Ayarlar")
        ];
        foreach (string preset in EqualizerDsp.Presets.Keys)
        {
            string p = preset;
            items.Add(ContextMenuItem.Cmd(p, () => ApplyEqPreset(p), isChecked: AudioEngine.Equalizer.ActivePreset == p));
        }
        foreach (var cp in AudioEngine.Equalizer.CustomPresets)
        {
            string cpName = cp.Name;
            items.Add(ContextMenuItem.Cmd($"★ {cpName}", () => ApplyEqPreset(cpName), isChecked: string.Equals(AudioEngine.Equalizer.ActivePreset, cpName, StringComparison.OrdinalIgnoreCase)));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Section("Stereo Genişlik / Amiga Crossfeed"));
        foreach (var sw in StereoWidthPresets)
        {
            float wVal = sw.Width;
            string lbl = sw.Label;
            items.Add(ContextMenuItem.Cmd(lbl, () => SetStereoWidth(wVal), isChecked: MathF.Abs(AudioEngine.Equalizer.StereoWidth - wVal) < 0.05f));
        }
        items.Add(ContextMenuItem.Sep());
        items.Add(ContextMenuItem.Cmd("Pencereyi Gizle", CloseCurrentWindow));
        OpenContextMenu(e, "10-Band EQ", items);
    }

    void ApplyEqAutoHeadroom()
    {
        float p = AudioEngine.Equalizer.ApplyAutoHeadroom();
        ShowToast($"Otomatik Headroom: Preamp {p:+0.#;-0.#;0} dB");
    }

    void OnEqCurveClick(MouseEventArgs e)
    {
        if (e.ShiftKey)
        {
            ApplyEqAutoHeadroom();
            return;
        }
        ToggleEqBypass();
    }

    void ScaleEqCurve(float factor)
    {
        AudioEngine.Equalizer.ScaleAllGains(factor);
        ShowToast(factor < 1f ? $"EQ eğrisi yumuşatıldı (×{factor:0.##})" : $"EQ eğrisi güçlendirildi (×{factor:0.##})");
        StateHasChanged();
    }

    void InvertEqCurve()
    {
        AudioEngine.Equalizer.InvertCurve();
        ShowToast("EQ eğrisi tersine çevrildi (±)");
        StateHasChanged();
    }

    void OnTrackerInterpWheel(WheelEventArgs e)
    {
        int cur = AppSettings.TrackerInterpolation.Value;
        int idx = Array.IndexOf(TrackerInterpCycle, cur);
        if (idx < 0) idx = 0;
        int nextIdx = (idx + (e.DeltaY < 0 ? 1 : -1) + TrackerInterpCycle.Length) % TrackerInterpCycle.Length;
        SetTrackerInterpolation(TrackerInterpCycle[nextIdx]);
    }

    void CopyTrackerTechSummary(TrackerSnapshot trk)
    {
        string title = AudioEngine.CurrentTrack?.DisplayTitle ?? trk.SongTitle;
        string summary = $"{title} [{trk.TrackerType} · ORD {trk.CurrentOrder:D2}/{trk.TotalOrders:D2} · PAT {trk.CurrentPattern:D2} · {trk.Bpm:F0} BPM · SPD {trk.Speed} · {trk.ChannelCount} CH · {FormatTrackerInterp(AppSettings.TrackerInterpolation.Value)}]";
        WindowHostBridge.CopyTextToClipboard?.Invoke(summary);
        ShowToast("Tracker teknik özeti panoya kopyalandı");
    }

    void CopyTrackerPatternAscii(TrackerSnapshot? trk)
    {
        if (trk?.VisibleRows is not { Length: > 0 } rows) return;
        string title = AudioEngine.CurrentTrack?.DisplayTitle ?? trk.SongTitle;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{title} | {trk.TrackerType} | ORD {trk.CurrentOrder:D2}/{trk.TotalOrders:D2} PAT {trk.CurrentPattern:D2} | {trk.Bpm:F0} BPM SPD {trk.Speed}");
        foreach (var r in rows)
        {
            string mark = r.IsCurrent ? ">" : " ";
            sb.Append(mark).Append(r.RowNumber.ToString("X2")).Append(" | ").AppendLine(string.Join(" | ", r.Cells));
        }
        WindowHostBridge.CopyTextToClipboard?.Invoke(sb.ToString().TrimEnd());
        ShowToast($"Pattern matrisi kopyalandı ({rows.Length} satır)");
    }

    void CopyEqToClipboard()
    {
        string text = AudioEngine.Equalizer.ExportToString();
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast("EQ ayarı panoya kopyalandı");
    }

    async Task PasteEqFromClipboardAsync()
    {
        if (WindowHostBridge.ReadClipboardTextAsync is null) return;
        string raw = await WindowHostBridge.ReadClipboardTextAsync();
        if (AudioEngine.Equalizer.TryImportFromString(raw))
        {
            ShowToast("EQ ayarı panodan uygulandı");
            StateHasChanged();
        }
        else
        {
            ShowToast("Panoda geçerli MCP-EQ ayarı bulunamadı");
        }
    }

    void ResetAllEqSettings()
    {
        AudioEngine.Equalizer.Bypassed = false;
        AudioEngine.Equalizer.ApplyPreset("Flat");
        AudioEngine.Equalizer.PreampDb = 0f;
        AudioEngine.Equalizer.Balance = 0f;
        AudioEngine.Equalizer.StereoWidth = 1.0f;
        AudioEngine.Equalizer.SaveToSettings();
        ShowToast("Tüm EQ, Preamp, Denge ve Genişlik sıfırlandı");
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
        "always-top" => IsAlwaysOnTop,
        "settings" => IsWindowOpen(LayoutService.PanelSettings),
        "shade-mode" => WindowHostBridge.IsPlayerShadeMode,
        "command-palette" => CommandPaletteOpen,
        "shortcuts" => ShortcutsModalOpen,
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
        "always-top" => RunAction(ToggleAlwaysOnTop),
        "settings" => RunAction(() => ToggleWindow(LayoutService.PanelSettings)),
        "shade-mode" => RunAction(TogglePlayerShadeMode),
        "command-palette" => RunAction(OpenCommandPalette),
        "add-bookmark" => RunAction(AddCurrentTrackBookmark),
        "undo-playlist" => RunAction(UndoLastPlaylistAction),
        "shortcuts" => RunAction(() => ShortcutsModalOpen = !ShortcutsModalOpen),
        "track-inspector" => RunAction(() => { var t = AudioEngine.CurrentTrack ?? SelectedTrack; if (t is not null) OpenTrackInspector(t); else ShowToast("Önce bir parça seç veya çal"); }),
        "subsong-prev" => RunAction(() => AudioEngine.StepSubsong(-1)),
        "subsong-next" => RunAction(() => AudioEngine.StepSubsong(+1)),
        "arrange-windows" => RunAction(ArrangeWindows),
        "random-jump" => PlayRandomDiscoveryAsync(),
        "history" => RunAction(() => HistoryModalOpen = !HistoryModalOpen),
        "queue-mgr" => RunAction(() => UpNextModalOpen = !UpNextModalOpen),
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

    #region EQ, Speed, Sleep Timer, Playback & Transport
    void SetPlaybackSpeed(float rate)
    {
        AudioEngine.PlaybackSpeed = rate;
        ApplicationServices.SaveSettings();
        ShowToast($"Hız: {rate:0.##}x");
    }

    void OnSpeedWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.05f : -0.05f;
        float next = MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed + delta, 0.5f, 2.0f), 2);
        SetPlaybackSpeed(next);
    }

    void OpenSpeedContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items = [ContextMenuItem.Section("Oynatma Hızı")];
        foreach (float sp in new[] { 0.5f, 0.75f, 0.9f, 1.0f, 1.15f, 1.25f, 1.5f, 2.0f })
        {
            float rate = sp;
            items.Add(ContextMenuItem.Cmd(rate == 1.0f ? "1.0x (Normal)" : $"{rate:0.##}x", () => SetPlaybackSpeed(rate),
                isChecked: MathF.Abs(AudioEngine.PlaybackSpeed - rate) < 0.02f));
        }
        OpenContextMenu(e, "Oynatma Hızı", items);
    }

    void SetSleepTimer(int? minutes)
    {
        AudioEngine.SetSleepTimerMinutes(minutes);
        ShowToast(minutes is > 0 ? $"Uyku zamanlayıcısı: {minutes} dk (son 15 sn fade-out)" : "Uyku zamanlayıcısı iptal edildi");
    }

    void CycleSleepTimer(bool cancel = false)
    {
        if (cancel)
        {
            SetSleepTimer(null);
            return;
        }
        if (AudioEngine.SleepTimerRemaining is not { } rem) SetSleepTimer(15);
        else if (rem.TotalMinutes <= 16) SetSleepTimer(30);
        else if (rem.TotalMinutes <= 35) SetSleepTimer(60);
        else SetSleepTimer(null);
    }

    static List<string>? _focusHiddenPanels;

    void ToggleFocusMode()
    {
        if (_focusHiddenPanels is { Count: > 0 } saved)
        {
            _focusHiddenPanels = null;
            foreach (string pid in saved)
                WindowHostBridge.OpenPanelWindow?.Invoke(pid);
            ShowToast($"Odak modu kapandı ({saved.Count} panel geri yüklendi)");
            return;
        }

        var openSecondary = (WindowHostBridge.GetOpenWindowsInfo?.Invoke() ?? [])
            .Select(w => w.PanelId)
            .Where(id => !string.Equals(id, LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (openSecondary.Count == 0)
        {
            ShowToast("Gizlenecek yardımcı panel yok");
            return;
        }

        _focusHiddenPanels = openSecondary;
        foreach (string pid in openSecondary)
            WindowHostBridge.ClosePanelWindow?.Invoke(pid);
        ShowToast($"Odak modu açık ({openSecondary.Count} panel gizlendi — Alt+F ile geri yükle)");
    }

    void ExtendSleepTimer(int addMinutes)
    {
        if (AudioEngine.SleepTimerRemaining is not { } rem) return;
        int nextMin = Math.Clamp((int)Math.Ceiling(rem.TotalMinutes) + addMinutes, 1, 240);
        AudioEngine.SetSleepTimerMinutes(nextMin);
        ShowToast($"Uyku zamanlayıcısı +{addMinutes} dk uzatıldı ({nextMin} dk)");
    }

    void OnSleepTimerWheel(WheelEventArgs e)
    {
        if (AudioEngine.SleepTimerRemaining is not { } rem) return;
        int step = e.ShiftKey ? 1 : 5;
        int delta = e.DeltaY < 0 ? step : -step;
        int nextMin = Math.Clamp((int)Math.Ceiling(rem.TotalMinutes) + delta, 1, 240);
        AudioEngine.SetSleepTimerMinutes(nextMin);
        ShowToast($"Uyku zamanlayıcısı: {nextMin} dk");
    }

    void OnAbChipWheel(WheelEventArgs e)
    {
        if (AudioEngine.LoopA is null || AudioEngine.LoopB is null) return;
        if (e.ShiftKey)
        {
            double factor = e.DeltaY < 0 ? 2.0 : 0.5;
            AudioEngine.ScaleAbLoop(factor);
        }
        else
        {
            double delta = e.DeltaY < 0 ? 2.0 : -2.0;
            AudioEngine.ShiftAbLoop(delta);
        }
        if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b)
            ShowToast($"A-B: {TrackItem.FormatTime(a)} – {TrackItem.FormatTime(b)}");
    }

    void OnNowTitleClick(MouseEventArgs e)
    {
        if (AudioEngine.CurrentTrack is not { } cur) return;
        if (e.AltKey)
        {
            WindowHostBridge.OpenInExplorer?.Invoke(cur.FilePath);
            ShowToast($"Klasörde açıldı: {cur.FileName}");
            return;
        }
        if (e.ShiftKey)
        {
            CopyTrackPathsToClipboard([cur]);
            return;
        }
        CopyCurrentTrackTitle();
    }

    void CopyCurrentTrackTitle()
    {
        if (AudioEngine.CurrentTrack is not { } cur) return;
        string text = string.IsNullOrWhiteSpace(cur.Artist) ? cur.DisplayTitle : $"{cur.Artist} - {cur.DisplayTitle}";
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast($"Kopyalandı: {text}");
    }

    bool ShowSaveEqPresetInput;
    string NewEqPresetName = string.Empty;

    void ApplyEqPreset(string preset)
    {
        AudioEngine.Equalizer.Bypassed = false;
        AudioEngine.Equalizer.ApplyPreset(preset);
        AudioEngine.Equalizer.Enabled = preset != "Flat";
        AudioEngine.Equalizer.SaveToSettings();
        StateHasChanged();
    }

    void ToggleEqBypass()
    {
        AudioEngine.Equalizer.Bypassed = !AudioEngine.Equalizer.Bypassed;
        ShowToast(AudioEngine.Equalizer.Bypassed ? "EQ A/B: Ham Ses (Bypass)" : "EQ A/B: Aktif Eğri");
        StateHasChanged();
    }

    void ResetEqBand(int band)
    {
        AudioEngine.Equalizer.SetGain(band, 0f);
        AudioEngine.Equalizer.SaveToSettings();
        StateHasChanged();
    }

    void SaveCustomEqPreset()
    {
        string name = NewEqPresetName.Trim();
        if (name.Length == 0) return;
        if (AudioEngine.Equalizer.SaveCustomPreset(name))
        {
            ShowSaveEqPresetInput = false;
            NewEqPresetName = string.Empty;
            ShowToast($"EQ ön ayarı kaydedildi: {name}");
        }
        else
        {
            ShowToast("Geçersiz veya yerleşik ön ayar adı");
        }
    }

    void DeleteCustomEqPreset(string name)
    {
        if (AudioEngine.Equalizer.DeleteCustomPreset(name))
            ShowToast($"EQ ön ayarı silindi: {name}");
    }

    void OnNewEqPresetKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") SaveCustomEqPreset();
        else if (e.Key == "Escape") { ShowSaveEqPresetInput = false; NewEqPresetName = string.Empty; }
    }

    void OnEqBandInput(int band, ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float db))
        {
            AudioEngine.Equalizer.Enabled = true;
            AudioEngine.Equalizer.SetGain(band, db);
            AudioEngine.Equalizer.SaveToSettings();
        }
    }

    void OnEqBandWheel(int band, WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.5f : -0.5f;
        if (e.ShiftKey)
        {
            AudioEngine.Equalizer.Enabled = true;
            AudioEngine.Equalizer.ShiftAllGains(delta);
            ShowToast($"Tüm EQ bantları: {delta:+0.#;-0.#} dB");
            return;
        }
        float next = MathF.Round(Math.Clamp(AudioEngine.Equalizer.GetGain(band) + delta, -12f, 12f) * 2f) / 2f;
        AudioEngine.Equalizer.Enabled = true;
        AudioEngine.Equalizer.SetGain(band, next);
        AudioEngine.Equalizer.SaveToSettings();
    }

    void OnEqPreampInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float db))
        {
            AudioEngine.Equalizer.PreampDb = Math.Clamp(db, -6f, 6f);
            AudioEngine.Equalizer.SaveToSettings();
        }
    }

    void OnEqPreampWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.5f : -0.5f;
        float next = MathF.Round(Math.Clamp(AudioEngine.Equalizer.PreampDb + delta, -6f, 6f) * 2f) / 2f;
        AudioEngine.Equalizer.PreampDb = next;
        AudioEngine.Equalizer.SaveToSettings();
    }

    void ResetEqPreamp()
    {
        AudioEngine.Equalizer.PreampDb = 0f;
        AudioEngine.Equalizer.SaveToSettings();
    }

    void OnStereoBalanceInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
        {
            AudioEngine.Equalizer.Balance = Math.Clamp(val, -1f, 1f);
            AudioEngine.Equalizer.SaveToSettings();
        }
    }

    void OnStereoBalanceWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.05f : -0.05f;
        float next = MathF.Round(Math.Clamp(AudioEngine.Equalizer.Balance + delta, -1f, 1f) * 20f) / 20f;
        AudioEngine.Equalizer.Balance = next;
        AudioEngine.Equalizer.SaveToSettings();
    }

    async Task ExportAllMissingReportAsync()
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync($"MyCoolPlayer_tum_eksikler_{DateTime.Now:yyyyMMdd}", ".txt");
        if (string.IsNullOrWhiteSpace(target)) return;
        var (lists, total) = PlaylistService.ExportAllMissingReport(target);
        ShowToast(total > 0 ? $"{lists} listede {total} eksik raporlandı: {Path.GetFileName(target)}" : "Hiçbir playlistte eksik parça yok");
        if (total > 0) WindowHostBridge.OpenInExplorer?.Invoke(target);
    }

    void ResetStereoBalance()
    {
        AudioEngine.Equalizer.Balance = 0f;
        AudioEngine.Equalizer.SaveToSettings();
    }

    static string FormatStereoBalance(float bal)
    {
        if (MathF.Abs(bal) < 0.03f) return "C";
        int pct = (int)MathF.Round(MathF.Abs(bal) * 100f);
        return bal < 0f ? $"L{pct}" : $"R{pct}";
    }

    static readonly (float Width, string Label)[] StereoWidthPresets =
    [
        (0.0f, "Mono"),
        (0.5f, "Amiga"),
        (1.0f, "100%"),
        (1.4f, "Geniş")
    ];

    void SetStereoWidth(float width)
    {
        AudioEngine.Equalizer.StereoWidth = Math.Clamp(width, 0f, 1.5f);
        AudioEngine.Equalizer.SaveToSettings();
        string lbl = StereoWidthPresets.FirstOrDefault(p => MathF.Abs(p.Width - width) < 0.05f).Label ?? $"{(int)(width * 100)}%";
        ShowToast($"Stereo Genişlik: {lbl}");
    }

    void OnOutputDeviceChanged(ChangeEventArgs e)
    {
        string id = e.Value?.ToString() ?? string.Empty;
        AudioEngine.SetOutputDevice(id);
        string name = AvailableOutputDevices.FirstOrDefault(d => d.Id == id)?.Name ?? Strings.DefaultAudioDevice;
        ShowToast($"Çıkış: {name}");
    }

    void SetCrossfadeSeconds(float sec)
    {
        AudioEngine.CrossfadeSeconds = sec;
        ShowToast(sec > 0f ? $"Crossfade: {sec:0} sn" : "Crossfade: Kapalı");
    }

    void OnVolumeWheel(WheelEventArgs e)
    {
        float step = e.ShiftKey ? 0.01f : 0.05f;
        float delta = e.DeltaY < 0 ? step : -step;
        AudioEngine.Volume = MathF.Round(Math.Clamp(AudioEngine.Volume + delta, 0f, 1.5f), 2);
        ApplicationServices.SaveSettings();
    }

    void OnVolumePctClick(MouseEventArgs e)
    {
        if (e.AltKey)
        {
            ToggleDim();
            return;
        }
        if (e.ShiftKey)
        {
            AudioEngine.Volume = MathF.Abs(AudioEngine.Volume - 1.25f) < 0.02f ? 1.0f : 1.25f;
            ApplicationServices.SaveSettings();
            ShowToast(AudioEngine.Volume > 1.05f ? "Preamp Boost: %125" : "Ses: %100");
            return;
        }
        ResetVolumeQuick();
    }

    void ToggleDim()
    {
        bool dimmed = AudioEngine.ToggleDim();
        ApplicationServices.SaveSettings();
        int pct = (int)Math.Round(AudioEngine.Volume * 100);
        ShowToast(dimmed ? $"DIM Açık (Ses: %{pct})" : $"DIM Kapalı (Ses: %{pct})");
    }

    void CycleEqPreset(int step = 1)
    {
        string preset = AudioEngine.Equalizer.CyclePreset(step);
        ShowToast($"EQ Ön Ayarı: {preset}");
    }

    void ResetVolumeQuick()
    {
        AudioEngine.Volume = MathF.Abs(AudioEngine.Volume - 1.0f) < 0.02f ? 0.85f : 1.0f;
        ApplicationServices.SaveSettings();
        ShowToast($"Ses: {(int)Math.Round(AudioEngine.Volume * 100)}%");
    }

    void OpenVolumeContextMenu(MouseEventArgs e)
    {
        void SetVol(float v)
        {
            AudioEngine.IsMuted = false;
            AudioEngine.Volume = v;
            ApplicationServices.SaveSettings();
            ShowToast($"Ses: {(int)Math.Round(v * 100)}%");
        }
        int curPct = (int)Math.Round(AudioEngine.Volume * 100);
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Section("Hızlı Ses Seviyeleri"),
            ContextMenuItem.Cmd("%25", () => SetVol(0.25f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 25) <= 1),
            ContextMenuItem.Cmd("%50", () => SetVol(0.50f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 50) <= 1),
            ContextMenuItem.Cmd("%75", () => SetVol(0.75f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 75) <= 1),
            ContextMenuItem.Cmd("%85 (Varsayılan)", () => SetVol(0.85f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 85) <= 1),
            ContextMenuItem.Cmd("%100 (Doğal)", () => SetVol(1.00f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 100) <= 1),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("%125 (Preamp Boost)", () => SetVol(1.25f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 125) <= 1),
            ContextMenuItem.Cmd("%150 (Maks Boost)", () => SetVol(1.50f), isChecked: !AudioEngine.IsMuted && Math.Abs(curPct - 150) <= 1),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd(AudioEngine.IsDimmed ? "DIM Kapat (Eski Sese Dön)" : "DIM Aç (Stüdyo %25 Kıs)", ToggleDim, "Shift+M", isChecked: AudioEngine.IsDimmed),
            ContextMenuItem.Cmd(AudioEngine.IsMuted ? "Sesi Aç (Unmute)" : "Sesi Kapat (Mute)", ToggleMute, "M", isChecked: AudioEngine.IsMuted)
        ];
        OpenContextMenu(e, "Ses Seviyesi", items);
    }

    void OnSeekWheel(WheelEventArgs e)
    {
        if (!AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero) return;
        double step = e.ShiftKey ? 1.0 : 5.0;
        double deltaSec = e.DeltaY < 0 ? step : -step;
        AudioEngine.Seek(AudioEngine.Position + TimeSpan.FromSeconds(deltaSec));
    }

    void OnSeekAuxClick(MouseEventArgs e)
    {
        if (e.Button != 1 || !AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.Zero) return;
        if (e.ShiftKey)
        {
            AudioEngine.Seek(TimeSpan.FromSeconds(AudioEngine.Duration.TotalSeconds * 0.5));
            ShowToast("Parça ortasına (%50) atlandı");
        }
        else
        {
            AudioEngine.Seek(TimeSpan.Zero);
            ShowToast("Başa sarıldı (00:00)");
        }
    }

    void CopyPlaylistStatsSummary(PlaylistDocument? pl)
    {
        if (pl is null) return;
        WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistService.FormatPlaylistStatsSummary(pl));
        ShowToast($"'{pl.Name}' istatistik özeti panoya kopyalandı");
    }

    async Task CycleNextVisualizerModeAsync()
    {
        int curIdx = Array.FindIndex(VisualizerModes, m => string.Equals(m.Id, SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase));
        var next = VisualizerModes[(curIdx + 1) % VisualizerModes.Length];
        await SelectVisualizerModeAsync(next.Id);
        ShowToast($"Görselleştirici: {next.Label()}");
    }

    async Task OnVisualizerModesWheel(WheelEventArgs e)
    {
        int curIdx = Array.FindIndex(VisualizerModes, m => string.Equals(m.Id, SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase));
        if (curIdx < 0) curIdx = 0;
        int step = e.DeltaY < 0 ? -1 : 1;
        var next = VisualizerModes[(curIdx + step + VisualizerModes.Length) % VisualizerModes.Length];
        await SelectVisualizerModeAsync(next.Id);
        ShowToast($"Görselleştirici: {next.Label()}");
    }

    void CopyAllPlaylistsOverviewMarkdown()
    {
        if (PlaylistService.Playlists.Count == 0) return;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("| # | Playlist | Parça | Süre | Boyut | Baskın Tür |");
        sb.AppendLine("| --- | --- | ---: | ---: | ---: | --- |");
        int i = 1;
        foreach (var pl in PlaylistService.Playlists)
        {
            var st = PlaylistService.GetPlaylistStats(pl);
            string dur = st.TotalDuration.TotalHours >= 1 ? st.TotalDuration.ToString(@"hh\:mm\:ss") : st.TotalDuration.ToString(@"mm\:ss");
            string sz = st.TotalBytes > 0 ? FormatFileSize(st.TotalBytes) : "—";
            string topFmt = st.ExtensionCounts.OrderByDescending(kv => kv.Value).FirstOrDefault().Key is { Length: > 0 } ext ? $".{ext}" : "—";
            sb.AppendLine($"| {i++} | {pl.Name.Replace("|", "\\|")} | {st.TotalTracks} | {dur} | {sz} | {topFmt} |");
        }
        WindowHostBridge.CopyTextToClipboard?.Invoke(sb.ToString().TrimEnd());
        ShowToast($"{PlaylistService.Playlists.Count} playlist özeti Markdown olarak kopyalandı");
    }

    void OnVisualizerWheel(WheelEventArgs e)
    {
        float delta = e.DeltaY < 0 ? 0.15f : -0.15f;
        VisualizerSensitivity = MathF.Round(Math.Clamp(VisualizerSensitivity + delta, 0.60f, 3.00f), 2);
        AppSettings.VisualizerSensitivity.Value = VisualizerSensitivity;
        ApplicationServices.SaveSettings();
        ShowToast($"Hassasiyet: {VisualizerSensitivity:F2}x");
    }

    void CreatePlaylistFromFilteredTracks()
    {
        if (FilteredTracks.Count == 0) return;
        string suffix = !string.IsNullOrWhiteSpace(SearchQuery)
            ? SearchQuery.Trim()
            : (HasActiveTrackFilter ? ActiveTrackFilterLabel : "Süzülen");
        string name = $"{ActivePlaylist?.Name ?? "Liste"} ({suffix})";
        var created = PlaylistService.CreatePlaylistFromTracks(name, FilteredTracks.ToList());
        PlaylistService.SetActivePlaylist(created);
        ClearTrackFilters();
        SearchQuery = string.Empty;
        ShowToast($"'{created.Name}' oluşturuldu ({created.Tracks.Count} parça)");
    }

    TrackItem? MetaEditingTrack { get; set; }
    string MetaEditTitle { get; set; } = string.Empty;
    string MetaEditArtist { get; set; } = string.Empty;

    void StartEditTrackMetadata(TrackItem track)
    {
        MetaEditingTrack = track;
        MetaEditTitle = track.DisplayTitle;
        MetaEditArtist = track.Artist ?? string.Empty;
    }

    void CancelEditTrackMetadata() => MetaEditingTrack = null;

    void OnMetaEditKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") ConfirmEditTrackMetadata();
        else if (e.Key == "Escape") CancelEditTrackMetadata();
    }

    void ConfirmEditTrackMetadata()
    {
        if (MetaEditingTrack is not { } tr) return;
        PlaylistService.SetTrackTitleAndArtist(tr, MetaEditTitle, MetaEditArtist);
        MetaEditingTrack = null;
        ShowToast($"Güncellendi: {tr.DisplayTitle}{(string.IsNullOrWhiteSpace(tr.Artist) ? "" : $" · {tr.Artist}")}");
    }

    void OnSubsongAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.SubsongCount > 1 && AudioEngine.SelectSubsong(0))
            ShowToast("Alt-Parça: 1/" + AudioEngine.SubsongCount);
    }

    void StartEditTrackNote(TrackItem track) { NoteEditingTargets = null; NoteEditingTrack = track; NoteEditValue = track.Note ?? string.Empty; }
    void StartBatchEditTrackNotes(List<TrackItem> tracks) { NoteEditingTrack = null; NoteEditingTargets = tracks; NoteEditValue = string.Empty; }
    void CancelEditTrackNote() { NoteEditingTrack = null; NoteEditingTargets = null; }

    void OnNoteKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") ConfirmEditTrackNote();
        else if (e.Key == "Escape") CancelEditTrackNote();
    }

    void ConfirmEditTrackNote()
    {
        if (NoteEditingTargets is { Count: > 0 } batch)
        {
            string addition = NoteEditValue.Trim();
            if (addition.Length > 0)
            {
                int updated = 0;
                foreach (var t in batch)
                {
                    string cur = (t.Note ?? string.Empty).Trim();
                    if (cur.Contains(addition, StringComparison.OrdinalIgnoreCase)) continue;
                    string merged = cur.Length == 0 ? addition : $"{cur} {addition}";
                    PlaylistService.SetTrackNote(t, merged);
                    updated++;
                }
                ShowToast(updated > 0 ? $"{updated} parçaya eklendi: {addition}" : "Seçili parçalarda bu etiket zaten var");
            }
            NoteEditingTargets = null;
            return;
        }
        if (NoteEditingTrack is not null)
        {
            PlaylistService.SetTrackNote(NoteEditingTrack, NoteEditValue);
            ShowToast(string.IsNullOrWhiteSpace(NoteEditValue) ? "Not temizlendi" : "Not kaydedildi");
        }
        NoteEditingTrack = null;
    }

    async Task ExportPlaylistBundleAsync(PlaylistDocument pl)
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        ShowToast($"'{pl.Name}' paketleniyor...");
        var (copied, bundleDir) = await PlaylistService.ExportPortableBundleAsync(pl, folder);
        ShowToast($"{copied} dosya paketlendi → {Path.GetFileName(bundleDir)}");
        WindowHostBridge.OpenInExplorer?.Invoke(bundleDir);
    }

    async Task ExportTrackToWavAsync(TrackItem? track, TimeSpan? start, TimeSpan? end)
    {
        if (track is null || !File.Exists(track.FilePath) || WindowHostBridge.PickSaveFileAsync is null) return;
        string suffix = start is not null && end is not null ? "_clip" : string.Empty;
        string suggested = Path.GetFileNameWithoutExtension(track.FilePath) + suffix;
        string? target = await WindowHostBridge.PickSaveFileAsync(suggested, ".wav");
        if (string.IsNullOrWhiteSpace(target)) return;

        ShowToast("WAV dönüştürülüyor...");
        try
        {
            var res = await AudioExporterService.ExportToWavAsync(track.FilePath, target, start, end);
            ShowToast($"WAV kaydedildi ({res.DurationSeconds:F1}s · {FormatFileSize(res.BytesWritten)})");
            WindowHostBridge.OpenInExplorer?.Invoke(res.OutputPath);
        }
        catch (Exception ex)
        {
            ShowToast($"WAV hatası: {ex.Message}");
        }
    }

    async Task ExportTracksToWavFolderAsync(List<TrackItem> tracks)
    {
        var existing = tracks.Where(t => File.Exists(t.FilePath)).ToList();
        if (existing.Count == 0 || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;

        ShowToast($"{existing.Count} parça WAV'a dönüştürülüyor...");
        int ok = 0;
        long totalBytes = 0;
        string? lastOut = null;
        foreach (var tr in existing)
        {
            try
            {
                string baseName = Path.GetFileNameWithoutExtension(tr.FilePath);
                if (string.IsNullOrWhiteSpace(baseName)) baseName = "Track";
                string dst = Path.Combine(folder, baseName + ".wav");
                int n = 2;
                while (File.Exists(dst))
                    dst = Path.Combine(folder, $"{baseName} ({n++}).wav");

                var res = await AudioExporterService.ExportToWavAsync(tr.FilePath, dst, null, null);
                ok++;
                totalBytes += res.BytesWritten;
                lastOut = res.OutputPath;
            }
            catch { }
        }

        ShowToast(ok > 0
            ? $"{ok}/{existing.Count} parça WAV olarak aktarıldı ({FormatFileSize(totalBytes)})"
            : "Hiçbir parça WAV olarak aktarılamadı");
        if (lastOut is not null)
            WindowHostBridge.OpenInExplorer?.Invoke(lastOut);
    }

    void ToggleSpecificTrackInPlaylist(TrackItem track, PlaylistDocument target)
    {
        bool added = PlaylistService.ToggleTrackInPlaylist(target, track);
        ShowToast(added ? $"'{track.DisplayTitle}' → {target.Name}" : $"'{track.DisplayTitle}' ← {target.Name} çıkarıldı");
    }

    void OpenRightTimeContextMenu(MouseEventArgs e)
    {
        var cur = AudioEngine.CurrentTrack;
        var dur = AudioEngine.Duration;
        var rem = dur > DisplayPosition ? dur - DisplayPosition : TimeSpan.Zero;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd("Toplam Süreyi Göster (mm:ss)", () =>
            {
                if (AppSettings.ShowRemainingTime.Value) ToggleRemainingTimeDisplay();
            }, isChecked: !AppSettings.ShowRemainingTime.Value),
            ContextMenuItem.Cmd("Kalan Süreyi Göster (-mm:ss)", () =>
            {
                if (!AppSettings.ShowRemainingTime.Value) ToggleRemainingTimeDisplay();
            }, isChecked: AppSettings.ShowRemainingTime.Value),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Konum / Toplam Süreyi Kopyala", () =>
            {
                if (cur is null) return;
                string txt = $"{cur.DisplayTitle} · {TrackItem.FormatTime(DisplayPosition)} / {TrackItem.FormatTime(dur)}";
                WindowHostBridge.CopyTextToClipboard?.Invoke(txt);
                ShowToast("Konum / toplam süre panoya kopyalandı");
            }, disabled: cur is null),
            ContextMenuItem.Cmd("Kalan Süreyi Kopyala", () =>
            {
                if (cur is null) return;
                string txt = $"{cur.DisplayTitle} · -{TrackItem.FormatTime(rem)} kaldı";
                WindowHostBridge.CopyTextToClipboard?.Invoke(txt);
                ShowToast("Kalan süre panoya kopyalandı");
            }, disabled: cur is null || dur <= TimeSpan.Zero),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Son 10 Saniyeye Atla (Outro Kontrolü)", () => SeekToOutro(10), disabled: !AudioEngine.CanSeek || dur.TotalSeconds <= 11),
            ContextMenuItem.Cmd("Bu Parçadan Sonra Durdur", ToggleStopAfterCurrentTrack, "Alt+S", isChecked: AudioEngine.StopAfterCurrentTrack)
        ];
        OpenContextMenu(e, "Süre Göstergesi", items);
    }

    void SeekToOutro(double secondsFromEnd = 10)
    {
        if (!AudioEngine.CanSeek || AudioEngine.Duration.TotalSeconds <= 2) return;
        double target = Math.Max(0, AudioEngine.Duration.TotalSeconds - secondsFromEnd);
        AudioEngine.Seek(TimeSpan.FromSeconds(target));
        ShowToast($"Son {secondsFromEnd:0} saniyeye atlandı ({TrackItem.FormatTime(TimeSpan.FromSeconds(target))})");
    }

    void ToggleAlwaysOnTop()
    {
        IsAlwaysOnTop = !IsAlwaysOnTop;
        AppSettings.AlwaysOnTop.Value = IsAlwaysOnTop;
        ApplicationServices.SaveSettings();
        WindowHostBridge.SetAlwaysOnTopAll?.Invoke(IsAlwaysOnTop);
        ShowToast(IsAlwaysOnTop ? "Her zaman üstte: Açık" : "Her zaman üstte: Kapalı");
    }

    void SelectTrack(TrackItem track) => PlaylistService.SetSelectedTrack(track);

    Task PlayTrackFromActivePlaylistAsync(TrackItem track)
    {
        PlaylistService.SetSelectedTrack(track);
        var list = FilteredTracks.Count > 0 ? FilteredTracks : (ActivePlaylist?.Tracks ?? [track]);
        return AudioEngine.PlayFromListAsync(list, track);
    }

    async Task PlayTrackAtFirstBookmarkAsync(TrackItem track)
    {
        await PlayTrackFromActivePlaylistAsync(track);
        if (track.Bookmarks.Count > 0)
        {
            var sec = TimeSpan.FromSeconds(track.Bookmarks[0].Seconds);
            AudioEngine.Seek(sec);
            ShowToast($"Yer imi: {track.Bookmarks[0].Label}");
        }
    }

    Task PlayPlaylistFromStartAsync(PlaylistDocument pl)
    {
        PlaylistService.SetActivePlaylist(pl);
        if (pl.Tracks.Count == 0) return Task.CompletedTask;
        return AudioEngine.PlayFromListAsync(pl.Tracks, pl.Tracks[0]);
    }

    void TogglePlayPause()
    {
        if (AudioEngine.CurrentTrack is null)
        {
            if (SelectedTrack is not null) { _ = PlayTrackFromActivePlaylistAsync(SelectedTrack); return; }
            if (FilteredTracks.Count > 0) { _ = PlayTrackFromActivePlaylistAsync(FilteredTracks[0]); return; }
        }
        AudioEngine.TogglePlayPause();
    }

    void StopPlayback() { AudioEngine.Stop(); DisplayPosition = TimeSpan.Zero; }
    Task PreviousTrackAsync() => AudioEngine.PreviousAsync();
    Task NextTrackAsync() => AudioEngine.NextAsync();
    void ToggleShuffle() => AudioEngine.ToggleShuffle();
    void CycleRepeat() => AudioEngine.CycleRepeat();
    void ToggleMute() => AudioEngine.ToggleMute();

    async Task StepSelectedTrackAsync(int delta, bool extendSelection = false)
    {
        if (FilteredTracks.Count == 0) return;
        int curIdx = SelectedTrack is not null ? FilteredTracks.IndexOf(SelectedTrack) : -1;
        int nextIdx = curIdx < 0
            ? (delta > 0 ? 0 : FilteredTracks.Count - 1)
            : Math.Clamp(curIdx + delta, 0, FilteredTracks.Count - 1);
        if (extendSelection)
            PlaylistService.SelectTrackRange(FilteredTracks, FilteredTracks[nextIdx]);
        else
            PlaylistService.SetSelectedTrack(FilteredTracks[nextIdx]);
        try { await JS.InvokeVoidAsync("mcpVisualizer.scrollTracksToIndex", nextIdx); } catch { }
    }

    async Task ScanNewFilesInPlaylistFoldersAsync(PlaylistDocument pl)
    {
        ShowToast($"'{pl.Name}' klasörleri taranıyor...");
        var (folders, added) = await PlaylistService.ScanNewFilesInPlaylistFoldersAsync(pl);
        if (added > 0) _ = PlaylistService.EnrichPlaylistMetadataAsync(pl);
        ShowToast(added > 0
            ? $"{folders} klasörden {added} yeni parça eklendi (Ctrl+Z)"
            : $"{folders} klasörde yeni müzik bulunamadı");
        StateHasChanged();
    }

    async Task RemoveCurrentTrackAndPlayNextAsync()
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null || ActivePlaylist is null) return;
        int idx = ActivePlaylist.Tracks.FindIndex(t =>
            string.Equals(t.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(cur.TrackGuid) && string.Equals(t.TrackGuid, cur.TrackGuid, StringComparison.OrdinalIgnoreCase)));
        if (idx < 0)
        {
            ShowToast("Çalan parça aktif playlistte değil");
            return;
        }
        string title = cur.DisplayTitle;
        PlaylistService.RemoveTrackAt(ActivePlaylist, idx);
        ShowToast($"'{title}' listeden çıkarıldı (Ctrl+Z)");
        if (ActivePlaylist.Tracks.Count > 0)
        {
            int nextIdx = Math.Clamp(idx, 0, ActivePlaylist.Tracks.Count - 1);
            await AudioEngine.PlayFromListAsync(ActivePlaylist.Tracks, ActivePlaylist.Tracks[nextIdx]);
        }
        else
        {
            AudioEngine.Stop();
        }
    }

    void CreatePlaylistFromUpNextQueue()
    {
        if (AudioEngine.UpNextQueue.Count == 0) return;
        var created = PlaylistService.CreatePlaylistFromTracks("Sıradaki Seçki", AudioEngine.UpNextQueue.ToList());
        PlaylistService.SetActivePlaylist(created);
        UpNextModalOpen = false;
        ShowToast($"'{created.Name}' ({created.Tracks.Count} parça) oluşturuldu");
    }

    void EnqueueSelectedToUpNext()
    {
        if (PlaylistService.SelectedTracks.Count > 1)
        {
            var list = PlaylistService.SelectedTracks.ToList();
            AudioEngine.EnqueueUpNextRange(list);
            ShowToast($"{list.Count} parça Sıradaki kuyruğa eklendi");
            return;
        }
        var target = SelectedTrack ?? AudioEngine.CurrentTrack;
        if (target is null) { ShowToast("Önce bir parça seç"); return; }
        AudioEngine.EnqueueUpNext(target);
        ShowToast($"Kuyruğa eklendi: {target.DisplayTitle}");
    }

    bool _pendingSeekShift;
    bool _pendingSeekAlt;

    void OnSeekPointerDown(PointerEventArgs e)
    {
        _pendingSeekShift = e.ShiftKey;
        _pendingSeekAlt = e.AltKey;
    }

    void OnSeekInput(ChangeEventArgs e)
    {
        bool isShift = _pendingSeekShift;
        bool isAlt = _pendingSeekAlt;
        _pendingSeekShift = false;
        _pendingSeekAlt = false;

        if (!double.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double val))
            return;

        double ratio = Math.Clamp(val / 1000.0, 0, 1);
        if (AudioEngine.Duration > TimeSpan.Zero && (isShift || isAlt))
        {
            TimeSpan target = TimeSpan.FromSeconds(ratio * AudioEngine.Duration.TotalSeconds);
            if (isAlt && AudioEngine.CurrentTrack is { } cur)
            {
                var bm = PlaylistService.AddTrackBookmark(cur, target.TotalSeconds);
                ShowToast($"Yer imi eklendi: {bm.Label}");
                return;
            }
            if (isShift)
            {
                string st = AudioEngine.SetAbPointAt(target);
                if (st == "A" && AudioEngine.LoopA is { } la)
                    ShowToast($"A noktası: {TrackItem.FormatTime(la)}");
                else if (st == "AB" && AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b)
                    ShowToast($"A–B döngüsü: {TrackItem.FormatTime(a)} → {TrackItem.FormatTime(b)}");
                return;
            }
        }

        AudioEngine.SeekNormalized(ratio);
        DisplayPosition = AudioEngine.Position;
    }

    async Task ShuffleAndPlayPlaylistAsync(PlaylistDocument pl)
    {
        if (pl.Tracks.Count == 0) return;
        PlaylistService.SetActivePlaylist(pl);
        AudioEngine.Shuffle = true;
        var candidates = pl.Tracks.Where(t => !t.IsMissing).ToList();
        if (candidates.Count == 0) candidates = pl.Tracks;
        var pick = candidates[Random.Shared.Next(candidates.Count)];
        await AudioEngine.PlayFromListAsync(pl.Tracks, pick);
        ShowToast($"Rastgele çalınıyor: {pl.Name}");
    }

    void EnqueueRandomFromPlaylist(PlaylistDocument pl, int maxCount)
    {
        var pool = pl.Tracks.Where(t => !t.IsMissing).ToList();
        if (pool.Count == 0) pool = pl.Tracks.ToList();
        if (pool.Count == 0) return;
        for (int i = pool.Count - 1; i > 0; i--)
        {
            int j = Random.Shared.Next(i + 1);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }
        var chosen = pool.Take(Math.Min(maxCount, pool.Count)).ToList();
        AudioEngine.EnqueueUpNextRange(chosen);
        ShowToast($"'{pl.Name}' listesinden rastgele {chosen.Count} parça kuyruğa eklendi");
    }

    async Task RefreshPlaylistMetadataAsync(PlaylistDocument pl)
    {
        ShowToast($"'{pl.Name}' etiket & süre taraması başlatıldı...");
        await PlaylistService.EnrichPlaylistMetadataAsync(pl);
        ShowToast($"'{pl.Name}' etiket & süreleri yenilendi");
    }

    void OnVolumeInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float pct))
            AudioEngine.Volume = pct / 100f;
    }

    async Task SelectVisualizerModeAsync(string modeId)
    {
        SelectedVisualizerMode = modeId;
        AppSettings.VisualizerMode.Value = modeId;
        ApplicationServices.SaveSettings();
        if (_visualizerReady)
            await JS.InvokeVoidAsync("mcpVisualizer.setConfig", modeId, BuildJsTheme());
    }

    void OnSensitivityInput(ChangeEventArgs e)
    {
        if (float.TryParse(e.Value?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float val))
        {
            VisualizerSensitivity = Math.Clamp(val, 0.5f, 3.5f);
            AppSettings.VisualizerSensitivity.Value = VisualizerSensitivity;
            ApplicationServices.SaveSettings();
        }
    }

    void ResetVisualizerSensitivity()
    {
        VisualizerSensitivity = 1.65f;
        AppSettings.VisualizerSensitivity.Value = 1.65f;
        ApplicationServices.SaveSettings();
        ShowToast("Görselleştirici hassasiyeti: 1.65x");
    }

    void OnHeaderDragAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1)
            ToggleAlwaysOnTop();
    }
    #endregion

    #region Playlists, Search & Files
    void SelectPlaylist(PlaylistDocument pl) => PlaylistService.SetActivePlaylist(pl);

    void OnPlaylistRowClick(MouseEventArgs e, PlaylistDocument pl)
    {
        SelectPlaylist(pl);
        if (e.AltKey)
            OpenPlaylistStatsModal(pl);
    }

    Task OnPlaylistRowDblClickAsync(MouseEventArgs e, PlaylistDocument pl)
        => e.ShiftKey ? ShuffleAndPlayPlaylistAsync(pl) : PlayPlaylistFromStartAsync(pl);
    void ToggleNewPlaylistBox() { ShowNewPlaylistInput = !ShowNewPlaylistInput; NewPlaylistName = string.Empty; }

    void OnNewPlaylistKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") CreateNewPlaylist();
        else if (e.Key == "Escape") ShowNewPlaylistInput = false;
    }

    void CreateNewPlaylist()
    {
        if (string.IsNullOrWhiteSpace(NewPlaylistName)) return;
        var created = PlaylistService.CreatePlaylist(NewPlaylistName);
        PlaylistService.SetActivePlaylist(created);
        NewPlaylistName = string.Empty;
        ShowNewPlaylistInput = false;
        ShowToast($"'{created.Name}' oluşturuldu");
    }

    void StartRenamePlaylist(PlaylistDocument pl) { RenamingPlaylist = pl; RenamePlaylistValue = pl.Name; }
    void CancelRenamePlaylist() => RenamingPlaylist = null;

    void OnRenameKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") ConfirmRenamePlaylist();
        else if (e.Key == "Escape") CancelRenamePlaylist();
    }

    void ConfirmRenamePlaylist()
    {
        if (RenamingPlaylist is not null && !string.IsNullOrWhiteSpace(RenamePlaylistValue))
        {
            PlaylistService.RenamePlaylist(RenamingPlaylist, RenamePlaylistValue);
            ShowToast("Playlist adı güncellendi");
        }
        RenamingPlaylist = null;
    }

    void CycleHotkeySlot(PlaylistDocument pl)
    {
        int next = pl.HotkeySlot.HasValue ? (pl.HotkeySlot.Value % 9) + 1 : 1;
        if (pl.HotkeySlot == 9) PlaylistService.SetHotkeySlot(pl, null);
        else PlaylistService.SetHotkeySlot(pl, next);
    }

    void ToggleCurrentTrackInPlaylist(PlaylistDocument target)
    {
        if (PlaylistService.SelectedTracks.Count > 1)
        {
            var batch = PlaylistService.SelectedTracks.ToList();
            int addedCount = PlaylistService.AddTracks(target, batch);
            ShowToast(addedCount > 0 ? $"{addedCount} seçili parça → {target.Name}" : $"Seçili parçalar zaten '{target.Name}' içinde");
            return;
        }
        TrackItem? candidate = AudioEngine.CurrentTrack ?? SelectedTrack;
        if (candidate is null) { ShowToast("Önce bir parça seç veya çal"); return; }
        bool added = PlaylistService.ToggleTrackInPlaylist(target, candidate);
        ShowToast(added ? $"'{candidate.DisplayTitle}' → {target.Name}" : $"'{candidate.DisplayTitle}' ← {target.Name} çıkarıldı");
    }

    void OpenSelectionSummaryContextMenu(MouseEventArgs e)
    {
        var selected = PlaylistService.SelectedTracks.ToList();
        if (selected.Count < 2) return;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçayı Çal", () => PlaySelectedTracksNowAsync(selected), "Enter"),
            ContextMenuItem.Cmd($"Seçili {selected.Count} Parçayı Hemen Sonraki Çal", () => { AudioEngine.PlayNextRangeInQueue(selected); ShowToast($"{selected.Count} parça sıranın başına eklendi"); }),
            ContextMenuItem.Cmd($"Seçili {selected.Count} Parçayı Kuyruğa Ekle", () => { AudioEngine.EnqueueUpNextRange(selected); ShowToast($"{selected.Count} parça kuyruğa eklendi"); }),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd($"Seçili {selected.Count} Parçadan Yeni Playlist", CreatePlaylistFromSelectedTracks),
            ContextMenuItem.Cmd($"Seçili {selected.Count} Parçayı Yeni Listeye Taşı", () => MoveSelectedTracksToNewPlaylist(selected)),
            ContextMenuItem.Cmd($"Seçili {selected.Count} Parçaya Not / #Etiket Ekle...", () => StartBatchEditTrackNotes(selected), "E"),
            ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçanın Sesini Ölç (-14 dBFS)", () => AnalyzeTracksLoudnessAsync(selected), disabled: IsAnalyzingLoudness),
            ContextMenuItem.CmdAsync($"Seçili {selected.Count} Parçayı .wav Klasörüne Dönüştür...", () => ExportTracksToWavFolderAsync(selected)),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Seçimi Tersine Çevir", () => { int n = PlaylistService.InvertTrackSelection(FilteredTracks); ShowToast($"{n} parça seçildi"); }),
            ContextMenuItem.Cmd("Seçimi Temizle", () => PlaylistService.ClearTrackSelection(), "Esc"),
            ContextMenuItem.Cmd($"Seçili {selected.Count} Parçayı Kaldır", () => RemoveSelectedOrSingleTracks(-1), "Del", danger: true)
        ];
        OpenContextMenu(e, FormatSelectionSummary(), items);
    }

    void RateTrackOrSelection(TrackItem fallback, int stars)
    {
        if (PlaylistService.SelectedTracks.Count > 1 && PlaylistService.IsTrackSelected(fallback))
        {
            foreach (var t in PlaylistService.SelectedTracks.ToList())
                PlaylistService.SetTrackRating(t, stars);
            ShowToast(stars > 0 ? $"{PlaylistService.SelectedTracks.Count} parçaya ★{stars} verildi" : "Puanlar temizlendi");
        }
        else
        {
            PlaylistService.SetTrackRating(fallback, stars);
            ShowToast(stars > 0 ? $"★{stars}: {fallback.DisplayTitle}" : "Puan temizlendi");
        }
    }

    void OnTrackerChannelVuClick(MouseEventArgs e, int ch)
    {
        if (e.ShiftKey)
        {
            UnmuteAllTrackerChannels();
            return;
        }
        if (e.CtrlKey)
        {
            InvertTrackerChannelMutes();
            return;
        }
        ToggleTrackerChannelMute(ch);
    }

    async Task RepairActivePlaylistAsync()
    {
        if (ActivePlaylist is not { } pl || IsRepairing) return;
        IsRepairing = true;
        ShowToast($"'{pl.Name}' GUID ile onarılıyor...");
        try
        {
            var rep = await PlaylistService.RepairPlaylistAsync(pl, BuildRepairSearchRoots());
            ShowToast(rep.RepairedCount > 0 ? $"{rep.RepairedCount} parça onarıldı" : "Eşleşen taşınmış parça bulunamadı");
        }
        finally { IsRepairing = false; }
    }

    void ToggleTrackerChannelMute(int ch)
    {
        if (AudioEngine.ToggleTrackerChannelMute(ch))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            StateHasChanged();
        }
    }

    void SoloTrackerChannel(int ch)
    {
        if (AudioEngine.SoloTrackerChannel(ch))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            ShowToast($"Kanal C{ch + 1} Solo");
            StateHasChanged();
        }
    }

    void InvertTrackerChannelMutes()
    {
        if (AudioEngine.InvertTrackerChannelMutes())
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            ShowToast("Tracker kanal susturmaları tersine çevrildi");
            StateHasChanged();
        }
    }

    void ApplyTrackerChannelMask(string label, Func<int, int, bool> shouldMute)
    {
        if (AudioEngine.SetTrackerChannelMuteMask(shouldMute))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            ShowToast($"Tracker kanalları: {label}");
            StateHasChanged();
        }
    }

    void UnmuteAllTrackerChannels()
    {
        AudioEngine.UnmuteAllTrackerChannels();
        LiveTracker = AudioEngine.GetTrackerSnapshot();
        ShowToast("Tüm Tracker kanalları açıldı");
        StateHasChanged();
    }

    static readonly double[] TrackerFactorCycle = [1.0, 1.25, 1.5, 0.75];

    void StepTrackerOrder(int delta)
    {
        if (AudioEngine.StepTrackerOrder(delta))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            StateHasChanged();
        }
    }

    void OpenTrackerOrderPickerMenu(MouseEventArgs e)
    {
        if (LiveTracker is not { TotalOrders: > 1 } trk) return;
        List<ContextMenuItem> items = [ContextMenuItem.Section($"Order Bölümüne Atla (00–{trk.TotalOrders - 1:D2})")];
        int step = trk.TotalOrders > 24 ? (int)Math.Ceiling(trk.TotalOrders / 24.0) : 1;
        for (int ord = 0; ord < trk.TotalOrders; ord += step)
        {
            int target = ord;
            items.Add(ContextMenuItem.Cmd($"ORD {target:D2}", () =>
            {
                if (AudioEngine.JumpTrackerOrder(target))
                {
                    LiveTracker = AudioEngine.GetTrackerSnapshot();
                    ShowToast($"Pattern atlandı: ORD {target:D2}");
                }
            }, isChecked: trk.CurrentOrder == target));
        }
        OpenContextMenu(e, "Pattern Order Atlama", items);
    }

    void CycleTrackerTempo()
    {
        double cur = LiveTracker?.TempoFactor ?? 1.0;
        int idx = Array.FindIndex(TrackerFactorCycle, f => Math.Abs(f - cur) < 0.05);
        SetTrackerTempo(TrackerFactorCycle[(idx + 1) % TrackerFactorCycle.Length]);
    }

    void SetTrackerTempo(double factor)
    {
        if (AudioEngine.SetTrackerTempo(factor))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            ShowToast($"Tracker Tempo: {factor:0.##}x");
            StateHasChanged();
        }
    }

    void OnTrackerTempoWheel(WheelEventArgs e)
    {
        double cur = LiveTracker?.TempoFactor ?? 1.0;
        double next = Math.Round(Math.Clamp(cur + (e.DeltaY < 0 ? 0.05 : -0.05), 0.5, 2.0), 2);
        SetTrackerTempo(next);
    }

    void CycleTrackerPitch()
    {
        double cur = LiveTracker?.PitchFactor ?? 1.0;
        int idx = Array.FindIndex(TrackerFactorCycle, f => Math.Abs(f - cur) < 0.05);
        SetTrackerPitch(TrackerFactorCycle[(idx + 1) % TrackerFactorCycle.Length]);
    }

    void SetTrackerPitch(double factor)
    {
        if (AudioEngine.SetTrackerPitch(factor))
        {
            LiveTracker = AudioEngine.GetTrackerSnapshot();
            ShowToast($"Tracker Pitch: {factor:0.##}x");
            StateHasChanged();
        }
    }

    void OnTrackerPitchWheel(WheelEventArgs e)
    {
        double cur = LiveTracker?.PitchFactor ?? 1.0;
        double next = Math.Round(Math.Clamp(cur + (e.DeltaY < 0 ? 0.05 : -0.05), 0.5, 2.0), 2);
        SetTrackerPitch(next);
    }

    static readonly int[] TrackerInterpCycle = [8, 1, 2];

    void CycleTrackerInterpolation()
    {
        int cur = AppSettings.TrackerInterpolation.Value;
        int idx = Array.IndexOf(TrackerInterpCycle, cur);
        SetTrackerInterpolation(TrackerInterpCycle[(idx + 1) % TrackerInterpCycle.Length]);
    }

    void SetTrackerInterpolation(int taps)
    {
        AudioEngine.SetTrackerInterpolation(taps);
        ShowToast($"Tracker Filtre: {FormatTrackerInterp(taps)}");
        StateHasChanged();
    }

    static string FormatTrackerInterp(int taps) => taps switch
    {
        1 => "RAW",
        2 => "LIN",
        _ => "SINC"
    };

    static (string Note, string Inst, string Fx) SplitTrackerCell(string cell)
    {
        if (string.IsNullOrWhiteSpace(cell)) return ("...", "..", "...");
        string[] parts = cell.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string note = parts.Length > 0 ? parts[0] : "...";
        string inst = parts.Length > 1 ? parts[1] : "..";
        string fx = parts.Length > 2 ? string.Join(' ', parts.Skip(2)) : "...";
        return (note, inst, fx);
    }

    static bool IsDotToken(string s)
    {
        foreach (char c in s)
        {
            if (c != '.' && c != ' ') return false;
        }
        return true;
    }

    async Task ToggleVisualizerPeakHoldAsync()
    {
        AppSettings.VisualizerPeakHold.Value = !AppSettings.VisualizerPeakHold.Value;
        ApplicationServices.SaveSettings();
        if (_visualizerReady)
            await JS.InvokeVoidAsync("mcpVisualizer.setConfig", SelectedVisualizerMode, BuildJsTheme());
        ShowToast(AppSettings.VisualizerPeakHold.Value ? "Peak-Hold: Açık" : "Peak-Hold: Kapalı");
    }

    async Task OnVisualizerAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1)
            await ToggleVisualizerPeakHoldAsync();
    }

    void SetVisualizerFps(int fps)
    {
        AppSettings.VisualizerFps.Value = fps <= 30 ? 30 : 60;
        ApplicationServices.SaveSettings();
        ShowToast($"Görselleştirici: {AppSettings.VisualizerFps.Value} FPS");
    }

    void SetWindowOpacity(int percent)
    {
        int clamped = Math.Clamp(percent, 60, 100);
        AppSettings.WindowOpacity.Value = clamped;
        ApplicationServices.SaveSettings();
        WindowHostBridge.SetWindowOpacityAll?.Invoke(clamped);
        ShowToast($"Opaklık: {clamped}%");
    }

    void CycleWindowOpacity()
    {
        int cur = AppSettings.WindowOpacity.Value;
        int next = cur > 95 ? 90 : (cur > 85 ? 80 : 100);
        SetWindowOpacity(next);
    }

    void OnSidecarLyricClick(MouseEventArgs e, double seconds, string lineText)
    {
        if (e.ShiftKey && AudioEngine.CurrentTrack is { } cur)
        {
            string label = lineText.Trim();
            if (label.Length > 36) label = label[..36].TrimEnd() + "…";
            var bm = PlaylistService.AddTrackBookmark(cur, seconds, string.IsNullOrWhiteSpace(label) ? null : label);
            ShowToast($"Yer imi eklendi: ⚑ {bm.Label} ({TrackItem.FormatTime(TimeSpan.FromSeconds(seconds))})");
            return;
        }
        AudioEngine.Seek(TimeSpan.FromSeconds(seconds));
    }

    void ToggleMinimizeToTray(bool enabled)
    {
        AppSettings.MinimizeToTray.Value = enabled;
        ApplicationServices.SaveSettings();
        ShowToast(enabled ? "Küçültme: Sistem tepsisine gizle" : "Küçültme: Görev çubuğu");
    }

    void SetTrackGainDb(TrackItem track, float db)
    {
        PlaylistService.SetTrackGain(track, db);
        ShowToast(MathF.Abs(db) < 0.05f ? "Parça ses telafisi: 0 dB" : $"Parça ses telafisi: {db:+0.#;-0.#;0} dB");
    }

    void OnInspectorGainWheel(WheelEventArgs e, TrackItem track)
    {
        float step = e.DeltaY < 0 ? 0.5f : -0.5f;
        float next = MathF.Round(Math.Clamp(track.GainDb + step, -12f, 12f) * 2f) / 2f;
        SetTrackGainDb(track, next);
    }

    void OnTrackRatingWheel(WheelEventArgs e, TrackItem track)
    {
        int step = e.DeltaY < 0 ? 1 : -1;
        int next = Math.Clamp(track.Rating + step, 0, 5);
        if (next == track.Rating) return;
        PlaylistService.SetTrackRating(track, next);
        ShowToast(next > 0 ? $"Puan: {new string('★', next)}" : "Puan temizlendi");
    }

    void OnNowTitleAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.CurrentTrack is { } cur)
            OpenTrackInspector(cur);
    }

    void OnInspectorHeadWheel(WheelEventArgs e)
    {
        if (FilteredTracks.Count < 2) return;
        StepInspectedTrack(e.DeltaY < 0 ? -1 : +1);
    }

    void OnGuidChipAuxClick(MouseEventArgs e, TrackItem track)
    {
        if (e.Button != 1 || !File.Exists(track.FilePath)) return;
        string? g = TrackIdentityService.EnsureTrackGuid(track, writeCommentTag: false);
        ShowToast(!string.IsNullOrEmpty(g) ? $"GUID doğrulandı: ⧇{g[..8]}…" : "GUID damgalanamadı");
    }

    async Task OnUpNextPillAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.UpNextQueue.Count > 0)
            await AudioEngine.NextAsync();
    }

    void OnAbChipAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.LoopA is not null)
        {
            AudioEngine.ClearAbLoop();
            ShowToast("A-B döngüsü temizlendi");
        }
    }

    async Task OnInspectorBookmarkClickAsync(MouseEventArgs e, TrackItem tr, TrackCueBookmark bm)
    {
        if (e.ShiftKey)
        {
            bool isSame = AudioEngine.CurrentTrack is { } cur &&
                string.Equals(cur.FilePath, tr.FilePath, StringComparison.OrdinalIgnoreCase);
            if (!isSame)
                await PlayTrackFromActivePlaylistAsync(tr);
            var ordered = tr.Bookmarks.OrderBy(b => b.Seconds).ToList();
            var nextBm = ordered.FirstOrDefault(b => b.Seconds > bm.Seconds + 0.5);
            double endSec = nextBm?.Seconds ?? Math.Min(bm.Seconds + 10.0, AudioEngine.Duration.TotalSeconds > 1 ? AudioEngine.Duration.TotalSeconds : bm.Seconds + 10.0);
            if (endSec > bm.Seconds + 0.3)
            {
                AudioEngine.SetAbLoopRange(TimeSpan.FromSeconds(bm.Seconds), TimeSpan.FromSeconds(endSec));
                ShowToast($"A-B: {TrackItem.FormatTime(TimeSpan.FromSeconds(bm.Seconds))} – {TrackItem.FormatTime(TimeSpan.FromSeconds(endSec))}");
                return;
            }
        }
        await PlayTrackAtBookmarkAsync(tr, bm.Seconds, bm.Label);
    }

    void AddTrackFolderToActivePlaylist(TrackItem? track)
    {
        if (track is null || ActivePlaylist is not { } pl) { ShowToast("Aktif playlist veya parça yok"); return; }
        string? dir = Path.GetDirectoryName(track.FilePath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) { ShowToast("Parça klasörü bulunamadı"); return; }
        List<TrackItem> found = [];
        try
        {
            foreach (string f in Directory.EnumerateFiles(dir))
            {
                if (FormatCatalog.IsSupportedAudioFile(f))
                    found.Add(TrackItem.FromFilePath(f));
            }
        }
        catch { }
        int added = found.Count > 0 ? PlaylistService.AddTracks(pl, found, preventDuplicates: true) : 0;
        ShowToast(added > 0 ? $"'{Path.GetFileName(dir)}' klasöründen {added} yeni parça eklendi" : $"'{Path.GetFileName(dir)}' klasöründeki tüm parçalar zaten listede");
    }

    void AddUpNextToActivePlaylist()
    {
        if (ActivePlaylist is not { } pl || AudioEngine.UpNextQueue.Count == 0) return;
        int added = 0;
        foreach (var t in AudioEngine.UpNextQueue)
        {
            if (PlaylistService.AddTrack(pl, t)) added++;
        }
        ShowToast(added > 0 ? $"{added} kuyruk parçası '{pl.Name}' içine eklendi" : $"Kuyruktaki tüm parçalar zaten '{pl.Name}' içinde");
    }

    async Task AnalyzeInspectedTrackLoudnessAsync(TrackItem track)
    {
        if (IsAnalyzingLoudness || !File.Exists(track.FilePath)) return;
        IsAnalyzingLoudness = true;
        StateHasChanged();
        try
        {
            var res = await TrackLoudnessService.AnalyzeAsync(track.FilePath);
            if (res is null)
            {
                ShowToast("Ses seviyesi ölçülemedi");
                return;
            }
            PlaylistService.SetTrackGain(track, res.RecommendedGainDb);
            ShowToast($"RMS {res.RmsDbfs:0.#} · Tepe {res.PeakDbfs:0.#} dBFS → {res.RecommendedGainDb:+0.#;-0.#;0} dB");
        }
        finally
        {
            IsAnalyzingLoudness = false;
            StateHasChanged();
        }
    }

    async Task AnalyzeTracksLoudnessAsync(List<TrackItem> targets)
    {
        if (IsAnalyzingLoudness || targets.Count == 0) return;
        IsAnalyzingLoudness = true;
        ShowToast($"{targets.Count} seçili parça ölçülüyor (-14 dBFS)...");
        StateHasChanged();
        int updated = 0;
        try
        {
            foreach (var t in targets)
            {
                if (!File.Exists(t.FilePath)) continue;
                var res = await TrackLoudnessService.AnalyzeAsync(t.FilePath);
                if (res is null) continue;
                PlaylistService.SetTrackGain(t, res.RecommendedGainDb);
                updated++;
            }
            ShowToast($"Ses analizi: {updated}/{targets.Count} seçili parça dengelendi");
        }
        finally
        {
            IsAnalyzingLoudness = false;
            StateHasChanged();
        }
    }

    void CreatePlaylistFromSelectedTracks(List<TrackItem> tracks)
    {
        if (tracks.Count == 0) return;
        string baseName = ActivePlaylist is { } ap ? $"{ap.Name} Seçki" : "Seçili Parçalar";
        var created = PlaylistService.CreatePlaylistFromTracks(baseName, tracks);
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' oluşturuldu ({created.Tracks.Count} parça)");
    }

    void ToggleSkipSilence()
    {
        AppSettings.SkipSilenceEnabled.Value = !AppSettings.SkipSilenceEnabled.Value;
        ApplicationServices.SaveSettings();
        ShowToast(AppSettings.SkipSilenceEnabled.Value ? "Sessizlik atlama: Açık" : "Sessizlik atlama: Kapalı");
    }

    void ToggleSeekWaveform()
    {
        AppSettings.ShowSeekWaveform.Value = !AppSettings.ShowSeekWaveform.Value;
        ApplicationServices.SaveSettings();
        ShowToast(AppSettings.ShowSeekWaveform.Value ? "Dalga formu seek bar: Açık" : "Dalga formu seek bar: Kapalı");
    }

    void ToggleAutoNormalizeLoudness()
    {
        AppSettings.AutoNormalizeLoudness.Value = !AppSettings.AutoNormalizeLoudness.Value;
        ApplicationServices.SaveSettings();
        ShowToast(AppSettings.AutoNormalizeLoudness.Value ? "Otomatik RMS ses dengeleme: Açık" : "Otomatik RMS ses dengeleme: Kapalı");
    }

    void SyncTaskbarIndicator()
    {
        if (ActivePanelId != LayoutService.PanelPlayer) return;
        var cur = AudioEngine.CurrentTrack;
        string title = cur is not null ? $"MyCoolPlayer — {cur.DisplayTitle}" : "MyCoolPlayer";
        double ratio = AudioEngine.Duration.TotalSeconds > 0.1
            ? Math.Clamp(AudioEngine.Position.TotalSeconds / AudioEngine.Duration.TotalSeconds, 0.0, 1.0)
            : 0.0;
        int state = cur is null ? 0 : (AudioEngine.IsPlaying ? 1 : 2);
        WindowHostBridge.UpdateTaskbarStatus?.Invoke(title, ratio, state);
        string smtcArtist = cur is null
            ? string.Empty
            : (!string.IsNullOrWhiteSpace(cur.Artist) ? cur.Artist : $"{FormatCatalog.GetCategoryDisplayName(cur.Category)} · {cur.FormatBadge}");
        WindowHostBridge.UpdateMediaSessionMetadata?.Invoke(cur?.DisplayTitle ?? string.Empty, smtcArtist, state);
    }

    void QuickAddCurrentToPlaylist(PlaylistDocument target)
    {
        TrackItem? candidate = AudioEngine.CurrentTrack ?? SelectedTrack;
        if (candidate is null) { ShowToast("Önce bir parça seç veya çal"); return; }
        AddSpecificTrackToPlaylist(candidate, target);
    }

    void AddSpecificTrackToPlaylist(TrackItem track, PlaylistDocument target)
    {
        bool added = PlaylistService.AddTrack(target, track);
        ShowToast(added ? $"'{track.DisplayTitle}' → {target.Name}" : $"Zaten '{target.Name}' içinde");
    }

    void MoveTracksToAnotherPlaylist(List<TrackItem> tracks, int fallbackIndex, PlaylistDocument target)
    {
        if (ActivePlaylist is null || ReferenceEquals(ActivePlaylist, target) || tracks.Count == 0) return;
        PlaylistService.AddTracks(target, tracks, preventDuplicates: true);
        if (tracks.Count > 1)
            PlaylistService.RemoveTracks(ActivePlaylist, tracks);
        else if (fallbackIndex >= 0 && fallbackIndex < ActivePlaylist.Tracks.Count)
            PlaylistService.RemoveTrackAt(ActivePlaylist, fallbackIndex);
        ShowToast(tracks.Count > 1 ? $"{tracks.Count} parça → {target.Name} taşındı" : $"'{tracks[0].DisplayTitle}' → {target.Name} taşındı");
    }

    void OnSearchChanged(string value)
    {
        SearchQuery = value ?? string.Empty;
        RefreshFilteredTracks();
    }

    int _recentSearchCursor = -1;

    void OnTrackSearchDblClick()
    {
        if (!string.IsNullOrEmpty(SearchQuery)) return;
        var recent = PlaylistService.RecentSearches;
        if (recent.Count == 0) return;
        _recentSearchCursor = 0;
        SearchQuery = recent[0];
        PlaylistService.SetTrackSearchQuery(recent[0]);
        RefreshFilteredTracks();
    }

    async Task OnTrackSearchKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "ArrowUp" || e.Key == "ArrowDown")
        {
            var recent = PlaylistService.RecentSearches;
            if (recent.Count == 0) return;
            if (e.Key == "ArrowUp")
                _recentSearchCursor = Math.Min(_recentSearchCursor + 1, recent.Count - 1);
            else
                _recentSearchCursor = _recentSearchCursor <= 0 ? -1 : _recentSearchCursor - 1;
            string nextQuery = _recentSearchCursor >= 0 ? recent[_recentSearchCursor] : string.Empty;
            SearchQuery = nextQuery;
            PlaylistService.SetTrackSearchQuery(nextQuery);
            RefreshFilteredTracks();
            return;
        }
        if (e.Key == "Escape")
        {
            _recentSearchCursor = -1;
            if (!string.IsNullOrEmpty(SearchQuery))
            {
                PlaylistService.RecordRecentSearch(SearchQuery);
                OnSearchChanged(string.Empty);
            }
            return;
        }
        if (e.Key == "Enter")
        {
            _recentSearchCursor = -1;
            PlaylistService.RecordRecentSearch(SearchQuery);
            if (e.ShiftKey && FilteredTracks.Count > 0)
            {
                CreatePlaylistFromFilteredTracks();
                return;
            }
            if (e.CtrlKey && FilteredTracks.Count > 0)
            {
                AudioEngine.EnqueueUpNextRange(FilteredTracks);
                ShowToast($"Arama sonucundaki {FilteredTracks.Count} parça kuyruğa eklendi");
                return;
            }
            var first = FilteredTracks.FirstOrDefault(t => !t.IsMissing) ?? FilteredTracks.FirstOrDefault();
            if (first is not null)
                await PlayTrackFromActivePlaylistAsync(first);
        }
    }

    async Task OnHistorySearchKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") { HistoryModalOpen = false; return; }
        if (e.Key == "Enter")
        {
            var first = GetFilteredHistoryEntries().FirstOrDefault();
            if (first is not null)
            {
                HistoryModalOpen = false;
                await AudioEngine.PlayTrackAsync(first.Track);
            }
        }
    }

    void OnTrackerOrderWheel(WheelEventArgs e)
    {
        StepTrackerOrder(e.DeltaY < 0 ? -1 : +1);
    }

    void MoveTrackInActive(int fromIdx, int toIdx)
    {
        if (ActivePlaylist is null) return;
        PlaylistService.MoveTrack(ActivePlaylist, fromIdx, toIdx);
    }

    void OnTrackRowClick(MouseEventArgs e, TrackItem track)
    {
        if (e.AltKey)
        {
            OpenTrackInspector(track);
            return;
        }
        if (e.CtrlKey)
            PlaylistService.ToggleTrackSelection(track);
        else if (e.ShiftKey)
            PlaylistService.SelectTrackRange(FilteredTracks, track);
        else
            PlaylistService.SetSelectedTrack(track);
    }

    void OnTrackRowAuxClick(MouseEventArgs e, TrackItem track)
    {
        if (e.Button != 1) return;
        if (e.ShiftKey)
        {
            AudioEngine.EnqueueUpNext(track);
            ShowToast($"Kuyruğun sonuna eklendi: {track.DisplayTitle}");
            return;
        }
        AudioEngine.PlayNextInQueue(track);
        ShowToast($"Hemen sonraki: {track.DisplayTitle}");
    }

    void OnPlaylistSlotWheel(WheelEventArgs e, PlaylistDocument pl)
    {
        int cur = pl.HotkeySlot ?? 0; // 0 = unset, 1..9 = slot
        int next = (cur + (e.DeltaY < 0 ? 1 : -1) + 10) % 10;
        PlaylistService.SetHotkeySlot(pl, next == 0 ? null : next);
        ShowToast(next == 0 ? $"'{pl.Name}' kısayolu kaldırıldı" : $"'{pl.Name}' → [{next}] tuşuna atandı");
    }

    void OnPlaylistRowAuxClick(MouseEventArgs e, PlaylistDocument pl)
    {
        if (e.Button != 1) return;
        if (e.ShiftKey)
        {
            if (pl.Tracks.Count == 0) { ShowToast($"'{pl.Name}' boş"); return; }
            AudioEngine.EnqueueUpNextRange(pl.Tracks);
            ShowToast($"'{pl.Name}' ({pl.Tracks.Count} parça) kuyruğa eklendi");
            return;
        }
        if (AudioEngine.CurrentTrack is null && SelectedTrack is null && pl.Tracks.Count > 0)
        {
            _ = PlayPlaylistFromStartAsync(pl);
            return;
        }
        QuickAddCurrentToPlaylist(pl);
    }

    static string FormatSelectionSummary()
    {
        int cnt = PlaylistService.SelectedTracks.Count;
        double sec = 0;
        foreach (var t in PlaylistService.SelectedTracks)
            if (t.DurationSeconds > 0) sec += t.DurationSeconds;
        return sec >= 1.0 ? $"{cnt} seçili · {TrackItem.FormatTime(TimeSpan.FromSeconds(sec))}" : $"{cnt} seçili";
    }

    void SetCategoryFilter(AudioFormatCategory? category) => PlaylistService.SetTrackCategoryFilter(category);

    void ToggleCategoryFilter(AudioFormatCategory category)
    {
        if (ActiveCategoryFilter == category)
            ClearTrackFilters();
        else
            SetCategoryFilter(category);
    }

    void ToggleRatingFilter(int rating)
    {
        string tok = $"r>={rating}";
        if (string.Equals(SearchQuery.Trim(), tok, StringComparison.OrdinalIgnoreCase))
            SearchQuery = string.Empty;
        else
            SearchQuery = tok;
        ShowToast(string.IsNullOrEmpty(SearchQuery) ? "Puan süzgeci temizlendi" : $"Süzgeç: ★{rating}+");
    }

    void OnTrackArtistClick(MouseEventArgs e, string artist)
    {
        if (e.ShiftKey)
        {
            CreatePlaylistFromSameArtist(artist);
            return;
        }
        ToggleArtistFilter(artist);
    }

    void CreatePlaylistFromSameArtist(string artist)
    {
        string clean = artist.Trim();
        if (clean.Length == 0) return;
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<TrackItem> matches = [];
        foreach (var pl in PlaylistService.Playlists)
        {
            foreach (var t in pl.Tracks)
            {
                if (!string.IsNullOrWhiteSpace(t.Artist) &&
                    t.Artist.Equals(clean, StringComparison.OrdinalIgnoreCase) &&
                    seen.Add(t.FilePath))
                {
                    matches.Add(t);
                }
            }
        }
        if (matches.Count == 0) { ShowToast($"'{clean}' için parça bulunamadı"); return; }
        var created = PlaylistService.CreatePlaylistFromTracks(clean, matches);
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' oluşturuldu ({created.Tracks.Count} parça)");
    }

    void ToggleArtistFilter(string artist)
    {
        string a = artist.Trim();
        if (a.Length == 0) return;
        if (string.Equals(SearchQuery.Trim(), a, StringComparison.OrdinalIgnoreCase))
            SearchQuery = string.Empty;
        else
            SearchQuery = a;
        ShowToast(string.IsNullOrEmpty(SearchQuery) ? "Sanatçı süzgeci temizlendi" : $"Sanatçı süzgeci: {a}");
    }

    void OnTrackFolderClick(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            CreatePlaylistFromSameFolder(track);
            return;
        }
        string fld = track.FolderName.Trim();
        if (fld.Length == 0) return;
        if (string.Equals(SearchQuery.Trim(), fld, StringComparison.OrdinalIgnoreCase))
            SearchQuery = string.Empty;
        else
            SearchQuery = fld;
        ShowToast(string.IsNullOrEmpty(SearchQuery) ? "Klasör süzgeci temizlendi" : $"Klasör süzgeci: {fld}");
    }

    void JumpFromLibraryStatsHighRated()
    {
        LibraryStatsModalData = null;
        if (ActivePlaylist is null || !ActivePlaylist.Tracks.Any(t => t.Rating >= 4))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.Tracks.Count(t => t.Rating >= 4))
                .FirstOrDefault(p => p.Tracks.Any(t => t.Rating >= 4));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        SetHighRatedOnlyFilter(true);
    }

    void JumpFromLibraryStatsMostPlayed()
    {
        LibraryStatsModalData = null;
        if (ActivePlaylist is null || !ActivePlaylist.Tracks.Any(t => t.PlayCount > 0))
        {
            var bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.Tracks.Sum(t => t.PlayCount))
                .FirstOrDefault(p => p.Tracks.Any(t => t.PlayCount > 0));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        SortActiveByColumn("plays");
    }

    void EnqueueFilteredHistory()
    {
        var tracks = GetFilteredHistoryEntries().Select(e => e.Track).ToList();
        if (tracks.Count == 0) return;
        AudioEngine.EnqueueUpNextRange(tracks);
        HistoryModalOpen = false;
        ShowToast($"Geçmişten {tracks.Count} parça kuyruğa eklendi");
    }

    void AddFilteredHistoryToActivePlaylist()
    {
        if (ActivePlaylist is not { } pl) return;
        var tracks = GetFilteredHistoryEntries().Select(e => e.Track).ToList();
        if (tracks.Count == 0) return;
        int added = PlaylistService.AddTracks(pl, tracks, preventDuplicates: true);
        HistoryModalOpen = false;
        ShowToast(added > 0 ? $"Geçmişten {added} yeni parça '{pl.Name}' içine eklendi" : $"Geçmişteki tüm parçalar zaten '{pl.Name}' içinde");
    }

    void RestartCurrentTrack()
    {
        if (AudioEngine.CurrentTrack is null)
        {
            TogglePlayPause();
            return;
        }
        if (AudioEngine.CanSeek) AudioEngine.Seek(TimeSpan.Zero);
        if (!AudioEngine.IsPlaying) TogglePlayPause();
        ShowToast("Baştan başlatıldı (00:00)");
    }

    void SeekRandomPosition()
    {
        if (!AudioEngine.CanSeek || AudioEngine.Duration <= TimeSpan.FromSeconds(4)) return;
        double ratio = 0.10 + Random.Shared.NextDouble() * 0.75;
        AudioEngine.SeekNormalized(ratio);
        ShowToast($"Rastgele konum: {TrackItem.FormatTime(AudioEngine.Position)} (%{(int)Math.Round(ratio * 100)})");
    }

    void CreatePlaylistFromHistory()
    {
        if (AudioEngine.HistoryEntries.Count == 0) return;
        var tracks = GetFilteredHistoryEntries().Select(e => e.Track).ToList();
        if (tracks.Count == 0) return;
        var created = PlaylistService.CreatePlaylistFromTracks($"Oturum Geçmişi ({DateTime.Now:HH:mm})", tracks);
        PlaylistService.SetActivePlaylist(created);
        HistoryModalOpen = false;
        ShowToast($"'{created.Name}' oluşturuldu ({created.Tracks.Count} parça)");
    }

    IEnumerable<AudioEngine.PlaybackHistoryEntry> GetFilteredHistoryEntries()
    {
        string q = HistorySearchQuery.Trim();
        if (q.Length == 0) return AudioEngine.HistoryEntries;
        return AudioEngine.HistoryEntries.Where(e =>
            e.Track.DisplayTitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            (e.Track.Artist?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
            e.Track.FormatBadge.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    void OpenSearchOperatorsContextMenu(MouseEventArgs e)
    {
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Section("Akıllı Arama Operatörü Ekle"),
            ContextMenuItem.Cmd("Uzantı filtresi (fmt:xm)", () => AppendSearchOperator("fmt:xm"), "fmt:"),
            ContextMenuItem.Cmd("Kategori filtresi (cat:keygen)", () => AppendSearchOperator("cat:keygen"), "cat:"),
            ContextMenuItem.Cmd("Yüksek puanlılar (r>=4)", () => AppendSearchOperator("r>=4"), "r>="),
            ContextMenuItem.Cmd("Uzun parçalar (dur>3m)", () => AppendSearchOperator("dur>3m"), "dur>"),
            ContextMenuItem.Cmd("Kısa parçalar (dur<2m)", () => AppendSearchOperator("dur<2m"), "dur<"),
            ContextMenuItem.Cmd("Süresi taranmamışlar (dur:0)", () => AppendSearchOperator("dur:0"), "dur:0"),
            ContextMenuItem.Cmd("Küçük dosyalar (size<200kb)", () => AppendSearchOperator("size<200kb"), "size<"),
            ContextMenuItem.Cmd("Büyük dosyalar (size>5mb)", () => AppendSearchOperator("size>5mb"), "size>"),
            ContextMenuItem.Cmd("Son 7 günün dosyaları (age<7d)", () => AppendSearchOperator("age<7d"), "age<"),
            ContextMenuItem.Cmd("Sık dinlenenler (pc>=3)", () => AppendSearchOperator("pc>=3"), "pc>="),
            ContextMenuItem.Cmd("Hiç dinlenmemişler (unplayed)", () => AppendSearchOperator("unplayed"), "pc:0"),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Yer imi olanlar (has:bm)", () => AppendSearchOperator("has:bm")),
            ContextMenuItem.Cmd("Not/etiketli parçalar (has:note)", () => AppendSearchOperator("has:note")),
            ContextMenuItem.Cmd("Puanlanmış parçalar (has:rating)", () => AppendSearchOperator("has:rating")),
            ContextMenuItem.Cmd("En az 1 kez dinlenenler (has:plays)", () => AppendSearchOperator("has:plays")),
            ContextMenuItem.Cmd("Ses telafili parçalar (has:gain)", () => AppendSearchOperator("has:gain")),
            ContextMenuItem.Cmd("Yükseltilmiş ses (gain>0)", () => AppendSearchOperator("gain>0"), "gain>"),
            ContextMenuItem.Cmd("GUID damgalılar (has:guid)", () => AppendSearchOperator("has:guid")),
            ContextMenuItem.Cmd("Sanatçısız parçalar (-has:artist)", () => AppendSearchOperator("-has:artist")),
            ContextMenuItem.Cmd("Yalnızca bu listedekiler (pl:1)", () => AppendSearchOperator("pl:1"), "pl:1"),
            ContextMenuItem.Cmd("Birden fazla listedekiler (pl>=2)", () => AppendSearchOperator("pl>=2"), "pl>=2"),
            ContextMenuItem.Cmd("Yan dosyası olanlar (.lrc/.nfo/.txt)", () => AppendSearchOperator("has:sidecar"), "sidecar"),
            ContextMenuItem.Cmd("Eksik dosyalar (missing)", () => AppendSearchOperator("missing")),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd($"Arama Sonucundan Yeni Playlist ({FilteredTracks.Count})", CreatePlaylistFromFilteredTracks, disabled: string.IsNullOrWhiteSpace(SearchQuery) || FilteredTracks.Count == 0),
            ContextMenuItem.Cmd("Aramayı Temizle", () => { PlaylistService.RecordRecentSearch(SearchQuery); SearchQuery = string.Empty; ShowToast("Arama temizlendi"); }, disabled: string.IsNullOrWhiteSpace(SearchQuery))
        ];
        if (PlaylistService.RecentSearches.Count > 0)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Section("Son Aramalar"));
            foreach (string prev in PlaylistService.RecentSearches)
            {
                string capQ = prev;
                items.Add(ContextMenuItem.Cmd($"↺ {capQ}", () => { SearchQuery = capQ; ShowToast($"Arama: {capQ}"); }));
            }
        }
        OpenContextMenu(e, "Akıllı Arama Operatörleri", items);
    }

    void AppendSearchOperator(string op)
    {
        string cur = SearchQuery.Trim();
        var tokens = cur.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        int existingIdx = tokens.FindIndex(t => string.Equals(t, op, StringComparison.OrdinalIgnoreCase));
        if (existingIdx >= 0)
            tokens.RemoveAt(existingIdx);
        else
            tokens.Add(op);
        SearchQuery = string.Join(' ', tokens);
        PlaylistService.RecordRecentSearch(SearchQuery);
        ShowToast(string.IsNullOrEmpty(SearchQuery) ? "Arama temizlendi" : $"Süzgeç: {SearchQuery}");
    }

    void StepActivePlaylist(int delta)
    {
        var list = PlaylistService.Playlists;
        if (list.Count < 2) return;
        int curIdx = ActivePlaylist is null ? 0 : list.ToList().IndexOf(ActivePlaylist);
        if (curIdx < 0) curIdx = 0;
        int nextIdx = (curIdx + delta + list.Count) % list.Count;
        var next = list[nextIdx];
        PlaylistService.SetActivePlaylist(next);
        ShowToast($"Playlist: {next.Name} ({next.Tracks.Count})");
    }

    void MoveSelectedTrackBy(int delta)
    {
        if (ActivePlaylist is null || SelectedTrack is null || ActivePlaylist.Tracks.Count < 2) return;
        int idx = ActivePlaylist.Tracks.IndexOf(SelectedTrack);
        if (idx < 0) return;
        int target = Math.Clamp(idx + delta, 0, ActivePlaylist.Tracks.Count - 1);
        if (target == idx) return;
        PlaylistService.MoveTrack(ActivePlaylist, idx, target);
        ShowToast(delta < 0 ? $"Yukarı taşındı (#{target + 1})" : $"Aşağı taşındı (#{target + 1})");
    }

    void MoveSelectedTracksToEdge(bool toTop)
    {
        if (ActivePlaylist is null || ActivePlaylist.Tracks.Count < 2) return;
        var targets = PlaylistService.SelectedTracks.Count > 0
            ? PlaylistService.SelectedTracks.ToList()
            : (SelectedTrack is { } sel ? [sel] : []);
        if (targets.Count == 0) return;
        if (PlaylistService.MoveTracksToEdge(ActivePlaylist, targets, toTop))
            ShowToast(toTop ? "En üste taşındı (Ctrl+Z)" : "En alta taşındı (Ctrl+Z)");
    }

    Task OnTrackRowDblClickAsync(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            AudioEngine.PlayNextInQueue(track);
            ShowToast($"Hemen sonraki: {track.DisplayTitle}");
            return Task.CompletedTask;
        }
        return PlayTrackFromActivePlaylistAsync(track);
    }

    async Task PlayRandomInActivePlaylistAsync()
    {
        var pool = FilteredTracks.Where(t => !t.IsMissing).ToList();
        if (pool.Count == 0 && ActivePlaylist is not null)
            pool = ActivePlaylist.Tracks.Where(t => !t.IsMissing).ToList();
        if (pool.Count == 0) { ShowToast("Aktif listede çalınabilir parça yok"); return; }
        if (pool.Count > 1 && AudioEngine.CurrentTrack is { } cur)
            pool.RemoveAll(t => string.Equals(t.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase));
        var pick = pool[Random.Shared.Next(pool.Count)];
        await PlayTrackFromActivePlaylistAsync(pick);
        ShowToast($"Listeden rastgele: {pick.DisplayTitle}");
    }

    void OnPlaylistSearchKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") { PlaylistSearchQuery = string.Empty; return; }
        if (e.Key != "Enter" || string.IsNullOrWhiteSpace(PlaylistSearchQuery)) return;
        string q = PlaylistSearchQuery.Trim();
        var match = PlaylistService.Playlists.FirstOrDefault(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            PlaylistService.SetActivePlaylist(match);
            PlaylistSearchQuery = string.Empty;
            ShowToast($"Playlist açıldı: {match.Name}");
        }
    }

    void HandleEscapeKey()
    {
        if (ActiveContextMenu is not null) { ActiveContextMenu = null; return; }
        if (NamedBookmarkTrack is not null) { NamedBookmarkTrack = null; return; }
        if (MetaEditingTrack is not null) { CancelEditTrackMetadata(); return; }
        if (NoteEditingTrack is not null || NoteEditingTargets is not null) { CancelEditTrackNote(); return; }
        if (RenamingPlaylist is not null) { CancelRenamePlaylist(); return; }
        if (InspectedTrack is not null) { CloseTrackInspector(); return; }
        if (CommandPaletteOpen) { CommandPaletteOpen = false; return; }
        if (HistoryModalOpen) { HistoryModalOpen = false; return; }
        if (UpNextModalOpen) { UpNextModalOpen = false; return; }
        if (ShortcutsModalOpen) { ShortcutsModalOpen = false; return; }
        if (SidecarModalOpen) { SidecarModalOpen = false; return; }
        if (StatsModalPlaylist is not null) { ClosePlaylistStatsModal(); return; }
        if (LibraryStatsModalData is not null) { LibraryStatsModalData = null; return; }
        if (PlaylistService.SelectedTracks.Count > 1) { PlaylistService.ClearTrackSelection(); return; }
        if (HasActiveTrackFilter || !string.IsNullOrWhiteSpace(SearchQuery))
        {
            ClearTrackFilters();
            SearchQuery = string.Empty;
            ShowToast("Filtreler temizlendi");
            return;
        }
        PlaylistService.ClearTrackSelection();
    }

    void OnFormatBadgeClick(MouseEventArgs e, TrackItem track)
    {
        if (e.AltKey && !string.IsNullOrWhiteSpace(track.Extension))
        {
            CreatePlaylistFromSameExtension(track.Extension);
            return;
        }
        if (e.ShiftKey)
        {
            string tok = "fmt:" + track.Extension.TrimStart('.').ToLowerInvariant();
            if (string.Equals(SearchQuery.Trim(), tok, StringComparison.OrdinalIgnoreCase))
                SearchQuery = string.Empty;
            else
                SearchQuery = tok;
            ShowToast(string.IsNullOrEmpty(SearchQuery) ? "Uzantı filtresi temizlendi" : $"Uzantı filtresi: {track.FormatBadge}");
            return;
        }
        ToggleCategoryFilter(track.Category);
    }

    void CreatePlaylistFromSameExtension(string extension)
    {
        string clean = extension.Trim().TrimStart('.').ToLowerInvariant();
        if (clean.Length == 0) return;
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<TrackItem> matches = [];
        foreach (var pl in PlaylistService.Playlists)
        {
            foreach (var t in pl.Tracks)
            {
                if (t.Extension.TrimStart('.').Equals(clean, StringComparison.OrdinalIgnoreCase) && seen.Add(t.FilePath))
                    matches.Add(t);
            }
        }
        if (matches.Count == 0) { ShowToast($".{clean.ToUpperInvariant()} uzantılı parça bulunamadı"); return; }
        var created = PlaylistService.CreatePlaylistFromTracks($".{clean.ToUpperInvariant()} Koleksiyonu", matches);
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' ({created.Tracks.Count} parça) oluşturuldu");
    }

    static string BuildButtonTooltip(string actionId, string label)
    {
        string extra = actionId switch
        {
            "next" when AudioEngine.PeekNextTrack() is { } nxt => $" ({nxt.DisplayTitle})",
            "prev" when AudioEngine.PeekPreviousTrack() is { } prv => $" ({prv.DisplayTitle})",
            "ab-loop" when AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b => $" ({TrackItem.FormatTime(a)}–{TrackItem.FormatTime(b)})",
            "ab-loop" when AudioEngine.LoopA is { } a => $" (A: {TrackItem.FormatTime(a)})",
            _ => string.Empty
        };
        return label + extra + " · Sürükle: Taşı · Alt+Sürükle: Kopyala · Sağ Tık: Menü";
    }

    void OnNoteTagClick(MouseEventArgs e, string note)
    {
        if (e.ShiftKey)
        {
            CreatePlaylistFromHashTag(note);
            return;
        }
        ToggleNoteTagFilter(note);
    }

    void CreatePlaylistFromHashTag(string note)
    {
        string token = note.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(w => w.StartsWith('#') && w.Length > 1) ?? note.Trim();
        if (token.Length == 0) return;

        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<TrackItem> matches = [];
        foreach (var pl in PlaylistService.Playlists)
        {
            foreach (var t in pl.Tracks)
            {
                if (!string.IsNullOrWhiteSpace(t.Note) &&
                    t.Note.Contains(token, StringComparison.OrdinalIgnoreCase) &&
                    seen.Add(t.FilePath))
                {
                    matches.Add(t);
                }
            }
        }
        if (matches.Count == 0) { ShowToast($"'{token}' etiketli parça bulunamadı"); return; }
        var created = PlaylistService.CreatePlaylistFromTracks(token, matches);
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' ({created.Tracks.Count} parça) oluşturuldu");
    }

    static List<(string Tag, int Count)> ExtractAllLibraryHashTags()
    {
        Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> seenTracks = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in PlaylistService.Playlists)
        {
            foreach (var t in pl.Tracks)
            {
                if (!seenTracks.Add(t.FilePath)) continue;
                foreach (string word in ExtractHashTagsFromNote(t.Note))
                    counts[word] = counts.TryGetValue(word, out int c) ? c + 1 : 1;
            }
        }
        return counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(8).Select(kv => (kv.Key, kv.Value)).ToList();
    }

    void OpenDecoderMetaContextMenu(MouseEventArgs e, TrackItem cur)
    {
        string loadPart = AudioEngine.LastLoadElapsedMs > 0 ? $" · {AudioEngine.LastLoadElapsedMs:F0}ms" : string.Empty;
        string techLine = $"{cur.DisplayTitle} [{cur.FormatBadge} · {FormatCatalog.GetCategoryDisplayName(cur.Category)} · {AudioEngine.ActiveDecoderName}{loadPart}]";
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Cmd("Keygen Tracker Penceresi", () => ToggleWindow(LayoutService.PanelTracker), "T", isChecked: IsWindowOpen(LayoutService.PanelTracker)),
            ContextMenuItem.Cmd("10-Band EQ Penceresi", () => ToggleWindow(LayoutService.PanelEq), "X", isChecked: IsWindowOpen(LayoutService.PanelEq)),
            ContextMenuItem.Sep(),
            ContextMenuItem.CmdAsync("Parça Sesini Ölç (-14 dBFS)", () => AnalyzeInspectedTrackLoudnessAsync(cur), disabled: IsAnalyzingLoudness || !File.Exists(cur.FilePath)),
            ContextMenuItem.CmdAsync("Parçayı .wav Olarak Dönüştür...", () => ExportTrackToWavAsync(cur, null, null), disabled: !File.Exists(cur.FilePath)),
            ContextMenuItem.Cmd("Parça Bilgisi & GUID...", () => OpenTrackInspector(cur), "I"),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Dekoder Bilgisini Panoya Kopyala", () =>
            {
                WindowHostBridge.CopyTextToClipboard?.Invoke(techLine);
                ShowToast("Dekoder bilgisi panoya kopyalandı");
            })
        ];
        OpenContextMenu(e, AudioEngine.ActiveDecoderName, items);
    }

    void ToggleNoteTagFilter(string note)
    {
        string token = note.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(w => w.StartsWith('#') && w.Length > 1) ?? note.Trim();
        if (token.Length == 0) return;
        if (string.Equals(SearchQuery.Trim(), token, StringComparison.OrdinalIgnoreCase))
            SearchQuery = string.Empty;
        else
            SearchQuery = token;
        RefreshFilteredTracks();
    }

    static List<(string Tag, int Count)> ExtractTopHashTags(PlaylistDocument? pl)
    {
        if (pl is null || pl.Tracks.Count == 0) return [];
        Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
        foreach (var t in pl.Tracks)
        {
            foreach (string word in ExtractHashTagsFromNote(t.Note))
                counts[word] = counts.TryGetValue(word, out int c) ? c + 1 : 1;
        }
        return counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(8).Select(kv => (kv.Key, kv.Value)).ToList();
    }

    static List<string> ExtractHashTagsFromNote(string? note)
    {
        if (string.IsNullOrWhiteSpace(note)) return [];
        List<string> res = [];
        foreach (string word in note.Split([' ', ',', ';', '|'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Length > 1 && word[0] == '#' && !res.Contains(word, StringComparer.OrdinalIgnoreCase))
                res.Add(word);
        }
        return res;
    }

    async Task EnrichActivePlaylistMetadataAsync()
    {
        if (ActivePlaylist is null) return;
        int beforeKnown = ActivePlaylist.Tracks.Count(t => t.DurationSeconds > 0);
        ShowToast("Süre & sanatçı etiketleri taranıyor...");
        await PlaylistService.EnrichPlaylistMetadataAsync(ActivePlaylist);
        int afterKnown = ActivePlaylist.Tracks.Count(t => t.DurationSeconds > 0);
        int updated = Math.Max(0, afterKnown - beforeKnown);
        ShowToast(updated > 0 ? $"{updated} parçanın süre/etiket bilgisi güncellendi" : "Tüm desteklenen parçaların süresi güncel");
        StateHasChanged();
    }

    async Task AnalyzePlaylistLoudnessFromMenuAsync(PlaylistDocument? pl)
    {
        if (pl is null || IsAnalyzingLoudness) return;
        IsAnalyzingLoudness = true;
        ShowToast($"'{pl.Name}' ses seviyeleri ölçülüyor (-14 dBFS)...");
        StateHasChanged();
        try
        {
            var (analyzed, updated) = await PlaylistService.AnalyzePlaylistLoudnessAsync(pl);
            ShowToast($"Ses analizi: {analyzed} tarandı, {updated} parça dengelendi");
        }
        finally
        {
            IsAnalyzingLoudness = false;
            StateHasChanged();
        }
    }

    void SetMissingOnlyFilter(bool on) => PlaylistService.SetTrackMissingOnlyFilter(on);

    void SetHighRatedOnlyFilter(bool on) => PlaylistService.SetTrackHighRatedOnlyFilter(on);

    void ClearTrackFilters() => PlaylistService.ClearTrackFilters();

    void OpenPlaylistStatsModal(PlaylistDocument pl)
    {
        StatsModalPlaylist = pl;
        StatsModalData = PlaylistService.GetPlaylistStats(pl);
    }

    void ClosePlaylistStatsModal()
    {
        StatsModalPlaylist = null;
        StatsModalData = null;
    }

    void OpenLibraryOverviewModal()
    {
        LibraryStatsModalData = PlaylistService.GetLibraryOverviewStats();
    }

    void SortActiveByColumn(string col)
    {
        if (ActivePlaylist is null) return;
        string key = col switch
        {
            "title" => ActiveTrackSortKey == "title-asc" ? "title-desc" : "title-asc",
            "artist" => ActiveTrackSortKey == "artist" ? "artist-desc" : "artist",
            "folder" => ActiveTrackSortKey == "folder" ? "folder-desc" : "folder",
            "format" => ActiveTrackSortKey == "format" ? "format-desc" : "format",
            "category" => ActiveTrackSortKey == "category" ? "category-desc" : "category",
            "duration" => ActiveTrackSortKey == "duration" ? "duration-asc" : "duration",
            "size" => ActiveTrackSortKey == "size-desc" ? "size-asc" : "size-desc",
            "date" => ActiveTrackSortKey == "date-desc" ? "date-asc" : "date-desc",
            "rating" => ActiveTrackSortKey == "rating" ? "rating-asc" : "rating",
            "plays" => ActiveTrackSortKey == "plays" ? "plays-asc" : "plays",
            _ => col
        };
        ActiveTrackSortKey = key;
        PlaylistService.SortTracks(ActivePlaylist, key);
    }

    void OpenColumnsContextMenu(MouseEventArgs e)
    {
        if (ActivePlaylist is not { } pl) return;
        List<ContextMenuItem> items =
        [
            ContextMenuItem.Section("Sütuna Göre Sırala"),
            ContextMenuItem.Cmd("Parça Adı (A–Z / Z–A)", () => SortActiveByColumn("title"), isChecked: ActiveTrackSortKey is "title-asc" or "title-desc"),
            ContextMenuItem.Cmd("Sanatçı Adı (A–Z / Z–A)", () => SortActiveByColumn("artist"), isChecked: ActiveTrackSortKey is "artist" or "artist-desc"),
            ContextMenuItem.Cmd("Klasör Adı", () => SortActiveByColumn("folder"), isChecked: ActiveTrackSortKey is "folder" or "folder-desc"),
            ContextMenuItem.Cmd("Süre (Uzun / Kısa)", () => SortActiveByColumn("duration"), isChecked: ActiveTrackSortKey is "duration" or "duration-asc"),
            ContextMenuItem.Cmd("Dosya Boyutu (Büyük / Küçük)", () => SortActiveByColumn("size"), isChecked: ActiveTrackSortKey is "size-desc" or "size-asc"),
            ContextMenuItem.Cmd("Dosya Tarihi (En Yeni / En Eski)", () => SortActiveByColumn("date"), isChecked: ActiveTrackSortKey is "date-desc" or "date-asc"),
            ContextMenuItem.Cmd("Format / Tür", () => SortActiveByColumn("format"), isChecked: ActiveTrackSortKey is "format" or "format-desc"),
            ContextMenuItem.Cmd("Kategoriye Göre Grupla", () => SortActiveByColumn("category"), isChecked: ActiveTrackSortKey is "category" or "category-desc"),
            ContextMenuItem.Cmd("★ Puan", () => SortActiveByColumn("rating"), isChecked: ActiveTrackSortKey is "rating" or "rating-asc"),
            ContextMenuItem.Cmd("▶ Çalma Sayısı", () => SortActiveByColumn("plays"), isChecked: ActiveTrackSortKey is "plays" or "plays-asc"),
            ContextMenuItem.Sep(),
            ContextMenuItem.Cmd("Sırayı Tersine Çevir", () => { PlaylistService.SortTracks(pl, "reverse"); ShowToast("Liste sırası tersine çevrildi (Ctrl+Z)"); }),
            ContextMenuItem.Cmd("Listeyi Kalıcı Karıştır", () => { PlaylistService.SortTracks(pl, "shuffle"); ShowToast("Liste karıştırıldı (Ctrl+Z)"); }),
            ContextMenuItem.Cmd(PlaylistService.CanUndo ? $"Geri Al ({PlaylistService.LastUndoLabel})" : "Geri Al", UndoLastPlaylistAction, "Ctrl+Z", disabled: !PlaylistService.CanUndo)
        ];
        if (!string.IsNullOrWhiteSpace(SearchQuery) || ActiveCategoryFilter is not null || OnlyMissingFilter || OnlyHighRatedFilter)
        {
            items.Add(ContextMenuItem.Sep());
            items.Add(ContextMenuItem.Cmd($"Süzülen {FilteredTracks.Count} Parçadan Yeni Playlist", CreatePlaylistFromFilteredTracks, disabled: FilteredTracks.Count == 0));
            items.Add(ContextMenuItem.Cmd("Aktif Filtreleri Temizle", ClearTrackFilters));
        }
        OpenContextMenu(e, "Sıralama Seçenekleri", items);
    }

    async Task ScrollToPlayingTrackAsync()
    {
        var cur = AudioEngine.CurrentTrack;
        if (cur is null) { ShowToast("Şu an çalan parça yok"); return; }

        int idx = IndexedTracks.FindIndex(x => string.Equals(x.Track.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase));
        if (idx < 0)
        {
            var hostPl = PlaylistService.GetPlaylistsContaining(cur).FirstOrDefault();
            if (hostPl is not null)
            {
                PlaylistService.SetActivePlaylist(hostPl);
                ClearTrackFilters();
                SearchQuery = string.Empty;
                RefreshFilteredTracks();
                idx = IndexedTracks.FindIndex(x => string.Equals(x.Track.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase));
            }
        }
        if (idx >= 0)
        {
            PlaylistService.SetSelectedTrack(IndexedTracks[idx].Track);
            try { await JS.InvokeAsync<bool>("mcpVisualizer.scrollTracksToIndex", idx); } catch { }
            ShowToast($"Odaklanıldı: {cur.DisplayTitle}");
        }
        else
        {
            ShowToast("Çalan parça mevcut playlistlerde değil");
        }
    }

    static string GetCategoryShortName(AudioFormatCategory cat) => cat switch
    {
        AudioFormatCategory.Keygen => "Keygen",
        AudioFormatCategory.Console => "Konsol",
        AudioFormatCategory.Exotic => "Egzotik",
        AudioFormatCategory.Telecom => "Codec2",
        AudioFormatCategory.Midi => "MIDI",
        AudioFormatCategory.Lossless => "Kayıpsız",
        _ => "Dijital"
    };

    void UndoLastPlaylistAction()
    {
        string? undone = PlaylistService.UndoLastAction();
        ShowToast(undone is not null ? $"Geri alındı: {undone}" : "Geri alınacak işlem yok");
    }

    void CreatePlaylistFromSelectedTracks()
    {
        var list = PlaylistService.SelectedTracks.ToList();
        if (list.Count == 0) return;
        string baseName = ActivePlaylist is not null ? $"{ActivePlaylist.Name} Seçki" : "Yeni Seçki";
        var created = PlaylistService.CreatePlaylistFromTracks(baseName, list);
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' ({list.Count} parça) oluşturuldu");
    }

    void MoveSelectedTracksToNewPlaylist(List<TrackItem>? explicitTracks = null)
    {
        var source = ActivePlaylist;
        if (source is null) return;
        var list = explicitTracks ?? PlaylistService.SelectedTracks.ToList();
        if (list.Count == 0) return;
        string baseName = $"{source.Name} Taşınan";
        var created = PlaylistService.CreatePlaylistFromTracks(baseName, list);
        int removed = PlaylistService.RemoveTracks(source, list);
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' oluşturuldu, {removed} parça '{source.Name}' listesinden taşındı (Ctrl+Z)");
    }

    void RemoveSelectedOrSingleTracks(int fallbackIndex)
    {
        if (ActivePlaylist is null) return;
        if (PlaylistService.SelectedTracks.Count > 1)
        {
            int n = PlaylistService.RemoveTracks(ActivePlaylist, PlaylistService.SelectedTracks.ToList());
            ShowToast($"{n} parça kaldırıldı (Ctrl+Z ile geri al)");
        }
        else if (fallbackIndex >= 0 && fallbackIndex < ActivePlaylist.Tracks.Count)
        {
            PlaylistService.RemoveTrackAt(ActivePlaylist, fallbackIndex);
        }
    }

    void RemoveTrackFromActive(int index)
    {
        if (ActivePlaylist is null) return;
        PlaylistService.RemoveTrackAt(ActivePlaylist, index);
    }

    void DeduplicateActivePlaylist()
    {
        if (ActivePlaylist is null) return;
        int removed = PlaylistService.RemoveDuplicates(ActivePlaylist);
        ShowToast(removed > 0 ? $"{removed} yinelenen kaldırıldı" : "Yinelenen parça yok");
    }

    void DeduplicateAllPlaylists()
    {
        var (lists, total) = PlaylistService.RemoveDuplicatesAllPlaylists();
        ShowToast(total > 0 ? $"{lists} listeden {total} yinelenen kaldırıldı (Ctrl+Z)" : "Hiçbir playlistte yinelenen yok");
    }

    void RemoveMissingAllPlaylists()
    {
        var (lists, total) = PlaylistService.RemoveMissingAllPlaylists();
        ShowToast(total > 0 ? $"{lists} listeden {total} eksik parça temizlendi (Ctrl+Z)" : "Hiçbir playlistte eksik parça yok");
    }

    void OnStereoWidthWheel(WheelEventArgs e)
    {
        int curIdx = 2; // default 100%
        float bestDiff = float.MaxValue;
        for (int i = 0; i < StereoWidthPresets.Length; i++)
        {
            float d = MathF.Abs(AudioEngine.Equalizer.StereoWidth - StereoWidthPresets[i].Width);
            if (d < bestDiff) { bestDiff = d; curIdx = i; }
        }
        int nextIdx = Math.Clamp(curIdx + (e.DeltaY < 0 ? 1 : -1), 0, StereoWidthPresets.Length - 1);
        if (nextIdx != curIdx)
            SetStereoWidth(StereoWidthPresets[nextIdx].Width);
    }

    async Task AddAudioFilesAsync()
    {
        if (WindowHostBridge.PickAudioFilesAsync is null) return;
        string[] paths = await WindowHostBridge.PickAudioFilesAsync();
        if (paths.Length > 0) IngestDroppedOrPickedPaths(paths);
    }

    async Task AddFolderFilesAsync()
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(folder)) IngestDroppedOrPickedPaths([folder]);
    }

    async Task ImportExternalPlaylistAsync()
    {
        if (WindowHostBridge.PickPlaylistFileAsync is null) return;
        string? file = await WindowHostBridge.PickPlaylistFileAsync();
        if (string.IsNullOrWhiteSpace(file)) return;
        try
        {
            var imported = PlaylistService.ImportExternalPlaylist(file);
            PlaylistService.SetActivePlaylist(imported);
            ShowToast($"'{imported.Name}' açıldı ({imported.Tracks.Count} parça)");
        }
        catch (Exception ex) { ShowToast($"Açılamadı: {ex.Message}"); }
    }

    async Task ExportPlaylistM3u8Async(PlaylistDocument? pl)
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".m3u8");
        if (string.IsNullOrWhiteSpace(target)) return;
        PlaylistService.ExportM3u8(pl, target);
        ShowToast($"Dışa aktarıldı: {Path.GetFileName(target)}");
    }

    async Task ExportPlaylistMcpplAsync(PlaylistDocument? pl)
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, AppConstants.CustomPlaylistExtension);
        if (string.IsNullOrWhiteSpace(target)) return;
        PlaylistService.ExportMcppl(pl, target);
        ShowToast($"Dışa aktarıldı: {Path.GetFileName(target)}");
    }

    async Task ExportPlaylistPlsAsync(PlaylistDocument? pl)
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".pls");
        if (string.IsNullOrWhiteSpace(target)) return;
        PlaylistService.ExportPls(pl, target);
        ShowToast($"Dışa aktarıldı: {Path.GetFileName(target)}");
    }

    async Task ImportPlaylistsFromFolderAsync()
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        var (imported, tracks) = PlaylistService.ImportPlaylistsFromFolder(folder);
        ShowToast(imported > 0 ? $"{imported} playlist ({tracks} parça) içe aktarıldı" : "Klasörde desteklenen playlist dosyası bulunamadı");
    }

    async Task ExportAllPlaylistsM3u8Async()
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        var (exported, tracks) = PlaylistService.ExportAllPlaylistsAsM3u8(folder);
        ShowToast($"{exported} playlist ({tracks} parça) .m3u8 olarak aktarıldı");
        WindowHostBridge.OpenInExplorer?.Invoke(folder);
    }

    async Task ExportAllPlaylistsMcpplAsync()
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        var (exported, tracks) = PlaylistService.ExportAllPlaylistsAsMcppl(folder);
        ShowToast($"{exported} playlist ({tracks} parça) .mcppl olarak yedeklendi");
        WindowHostBridge.OpenInExplorer?.Invoke(folder);
    }

    async Task ExportPlaylistHtmlAsync(PlaylistDocument pl)
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".html");
        if (string.IsNullOrWhiteSpace(target)) return;
        int n = PlaylistService.ExportAsHtml(pl, target);
        ShowToast($"'{pl.Name}' ({n} parça) HTML raporu olarak aktarıldı");
        WindowHostBridge.OpenInExplorer?.Invoke(target);
    }

    async Task ExportPlaylistJsonAsync(PlaylistDocument pl)
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".json");
        if (string.IsNullOrWhiteSpace(target)) return;
        int n = PlaylistService.ExportAsJson(pl, target);
        ShowToast($"'{pl.Name}' ({n} parça) JSON olarak aktarıldı");
        WindowHostBridge.OpenInExplorer?.Invoke(target);
    }

    void CopyTrackNamesToClipboard(List<TrackItem> tracks)
    {
        if (tracks.Count == 0) return;
        string text = string.Join(Environment.NewLine, tracks.Select(t =>
            string.IsNullOrWhiteSpace(t.Artist) ? t.DisplayTitle : $"{t.Artist} - {t.DisplayTitle}"));
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast(tracks.Count == 1 ? $"Kopyalandı: {tracks[0].DisplayTitle}" : $"{tracks.Count} parça adı panoya kopyalandı");
    }

    void CopyTrackPathsToClipboard(List<TrackItem> tracks)
    {
        if (tracks.Count == 0) return;
        string text = string.Join(Environment.NewLine, tracks.Select(t => t.FilePath));
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast(tracks.Count == 1 ? "Dosya yolu panoya kopyalandı" : $"{tracks.Count} dosya yolu panoya kopyalandı");
    }

    async Task ExportPlaylistCsvAsync(PlaylistDocument pl)
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".csv");
        if (string.IsNullOrWhiteSpace(target)) return;
        int count = PlaylistService.ExportAsCsv(pl, target);
        ShowToast($"{count} parça CSV olarak dışa aktarıldı: {Path.GetFileName(target)}");
        WindowHostBridge.OpenInExplorer?.Invoke(target);
    }

    void OnSubsongWheel(WheelEventArgs e)
    {
        if (AudioEngine.SubsongCount <= 1) return;
        int delta = e.DeltaY < 0 ? -1 : 1;
        AudioEngine.StepSubsong(delta);
        ShowToast($"Alt-parça: {AudioEngine.CurrentSubsong + 1}/{AudioEngine.SubsongCount}");
    }

    void OpenSubsongPickerMenu(MouseEventArgs e)
    {
        int total = AudioEngine.SubsongCount;
        if (total <= 1) return;
        List<ContextMenuItem> items = [ContextMenuItem.Section($"Alt-Parça Seç (1–{total})")];
        int step = total > 32 ? (int)Math.Ceiling(total / 32.0) : 1;
        for (int i = 0; i < total; i += step)
        {
            int idx = i;
            items.Add(ContextMenuItem.Cmd($"Alt-Parça #{idx + 1:D2}", () =>
            {
                if (AudioEngine.SelectSubsong(idx))
                    ShowToast($"Alt-parça: {idx + 1}/{total}");
            }, isChecked: AudioEngine.CurrentSubsong == idx));
        }
        OpenContextMenu(e, "Alt-Parça (Subsong)", items);
    }

    async Task ExportPlaylistDplAsync(PlaylistDocument? pl)
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".dpl");
        if (string.IsNullOrWhiteSpace(target)) return;
        PlaylistService.ExportDpl(pl, target);
        ShowToast($"PotPlayer .dpl aktarıldı: {Path.GetFileName(target)}");
    }

    async Task ExportMissingReportAsync(PlaylistDocument pl)
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync($"{pl.Name}_eksikler", ".txt");
        if (string.IsNullOrWhiteSpace(target)) return;
        int count = PlaylistService.ExportMissingReport(pl, target);
        ShowToast(count > 0 ? $"{count} eksik parça raporlandı: {Path.GetFileName(target)}" : "Eksik parça yok");
        if (count > 0) WindowHostBridge.OpenInExplorer?.Invoke(target);
    }

    static string GetAbLoopButtonLabel()
    {
        if (AudioEngine.LoopA is { } a && AudioEngine.LoopB is { } b)
            return $"{TrackItem.FormatTime(a)}–{TrackItem.FormatTime(b)}";
        if (AudioEngine.LoopA is { } onlyA)
            return $"A {TrackItem.FormatTime(onlyA)}";
        return "A-B";
    }

    static void OpenCacheFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.AppCache);
            WindowHostBridge.OpenInExplorer?.Invoke(AppPaths.AppCache);
        }
        catch { }
    }

    static void OpenUserDataFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.UserData);
            WindowHostBridge.OpenInExplorer?.Invoke(AppPaths.UserData);
        }
        catch { }
    }

    async Task PlayRandomDiscoveryAsync()
    {
        var pool = FilteredTracks.Where(t => !t.IsMissing).ToList();
        if (pool.Count == 0)
            pool = PlaylistService.Playlists.SelectMany(p => p.Tracks).Where(t => !t.IsMissing).DistinctBy(t => t.FilePath, StringComparer.OrdinalIgnoreCase).ToList();
        if (pool.Count == 0) { ShowToast("Keşfedilecek parça yok"); return; }

        var recent = AudioEngine.History.Take(5).Select(t => t.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = pool.Where(t => !recent.Contains(t.FilePath)).ToList();
        var pickFrom = fresh.Count > 0 ? fresh : pool;
        var chosen = pickFrom[Random.Shared.Next(pickFrom.Count)];
        await AudioEngine.PlayFromListAsync(pool, chosen);
        ShowToast($"Keşif: {chosen.DisplayTitle}");
    }

    void HandleNativeFilesDropped(string[] paths) =>
        _ = InvokeAsync(() => { IngestDroppedOrPickedPaths(paths); StateHasChanged(); });

    async Task PastePathsFromClipboardAsync()
    {
        if (WindowHostBridge.ReadClipboardPathsAsync is null) return;
        string[] paths = await WindowHostBridge.ReadClipboardPathsAsync();
        if (paths.Length == 0)
        {
            ShowToast("Panoda geçerli müzik dosyası veya klasör yolu yok");
            return;
        }
        IngestDroppedOrPickedPaths(paths);
    }

    async Task PlaySelectedTracksNowAsync(List<TrackItem> selected)
    {
        var playable = selected.Where(t => !t.IsMissing).ToList();
        if (playable.Count == 0) playable = selected;
        if (playable.Count == 0) return;
        await AudioEngine.PlayFromListAsync(playable, playable[0]);
        ShowToast($"Seçili {playable.Count} parça oynatılıyor");
    }

    void HandleExternalOpenPaths(string[] paths) =>
        _ = InvokeAsync(() =>
        {
            if (paths.Length == 0) return;
            IngestDroppedOrPickedPaths(paths);
            string? firstAudio = paths.FirstOrDefault(p => File.Exists(p) && FormatCatalog.IsSupportedAudioFile(p));
            if (firstAudio is not null)
            {
                var item = ActivePlaylist?.Tracks.FirstOrDefault(t => string.Equals(t.FilePath, firstAudio, StringComparison.OrdinalIgnoreCase))
                    ?? TrackItem.FromFilePath(firstAudio);
                _ = AudioEngine.PlayTrackAsync(item);
            }
            StateHasChanged();
        });

    void MergeAllPlaylistsFromMenu()
    {
        var merged = PlaylistService.MergeAllPlaylistsIntoMaster();
        if (merged is null) { ShowToast("Birleştirilecek parça bulunamadı"); return; }
        PlaylistService.SetActivePlaylist(merged);
        ShowToast($"'{merged.Name}' oluşturuldu ({merged.Tracks.Count} tekil parça)");
    }

    void CopyTrackBookmarksToClipboard(TrackItem track)
    {
        if (track.Bookmarks.Count == 0) return;
        string text = string.Join(Environment.NewLine, track.Bookmarks
            .OrderBy(b => b.Seconds)
            .Select(b => $"{TrackItem.FormatTime(TimeSpan.FromSeconds(b.Seconds))} - {b.Label}"));
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast($"{track.Bookmarks.Count} yer imi panoya kopyalandı");
    }

    void StepContextualChapter(int delta)
    {
        if (AudioEngine.SubsongCount > 1 && AudioEngine.StepSubsong(delta))
        {
            ShowToast($"Alt-Parça: {AudioEngine.CurrentSubsong + 1}/{AudioEngine.SubsongCount}");
            return;
        }
        if (AudioEngine.GetTrackerSnapshot() is { TotalOrders: > 1 })
        {
            StepTrackerOrder(delta);
            return;
        }
        JumpToAdjacentBookmark(delta);
    }

    void CreateSmartPlaylistFromMenu(string kind)
    {
        var created = PlaylistService.CreateSmartPlaylist(kind);
        if (created is null) { ShowToast("Bu ölçüte uyan parça bulunamadı"); return; }
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' ({created.Tracks.Count} parça) oluşturuldu");
    }

    void OnNowMetaClick(TrackItem cur)
    {
        if (cur.Category == AudioFormatCategory.Keygen)
            ToggleWindow(LayoutService.PanelTracker);
        else
            ToggleWindow(LayoutService.PanelEq);
    }

    void CreateCrossPlaylistDuplicatesFromMenu()
    {
        var created = PlaylistService.CreateCrossPlaylistDuplicatesPlaylist();
        if (created is null) { ShowToast("Birden fazla playlistte tekrarlayan parça yok"); return; }
        PlaylistService.SetActivePlaylist(created);
        ShowToast($"'{created.Name}' ({created.Tracks.Count} ortak parça) oluşturuldu");
    }

    async Task CopyTracksToFolderAsync(List<TrackItem> tracks)
    {
        var existing = tracks.Where(t => File.Exists(t.FilePath)).ToList();
        if (existing.Count == 0 || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        try
        {
            int copied = 0;
            string? lastDst = null;
            foreach (var track in existing)
            {
                string fileName = Path.GetFileName(track.FilePath);
                string dst = Path.Combine(folder, fileName);
                int n = 2;
                while (File.Exists(dst))
                    dst = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(fileName)} ({n++}){Path.GetExtension(fileName)}");
                File.Copy(track.FilePath, dst, overwrite: false);
                lastDst = dst;
                copied++;
            }
            ShowToast(copied == 1 ? $"Kopyalandı: {Path.GetFileName(lastDst)}" : $"{copied} dosya kopyalandı");
            if (lastDst is not null) WindowHostBridge.OpenInExplorer?.Invoke(lastDst);
        }
        catch (Exception ex)
        {
            ShowToast($"Kopyalama hatası: {ex.Message}");
        }
    }

    async Task FindUncategorizedInFolderAsync()
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        ShowToast("Listelenmemiş müzikler taranıyor...");
        var res = await PlaylistService.FindUncategorizedTracksInFolderAsync(folder);
        if (res.CreatedPlaylist is not null)
        {
            PlaylistService.SetActivePlaylist(res.CreatedPlaylist);
            _ = PlaylistService.EnrichPlaylistMetadataAsync(res.CreatedPlaylist);
            ShowToast($"{res.UncategorizedCount} listelenmemiş parça → '{res.CreatedPlaylist.Name}'");
        }
        else
        {
            ShowToast($"Taranan {res.ScannedFiles} parçanın tamamı zaten playlistlerde");
        }
    }

    async Task BatchStampAllPlaylistsAsync()
    {
        if (IsRepairing) return;
        IsRepairing = true;
        ShowToast("Tüm playlistler GUID damgalanıyor...");
        try
        {
            var res = await PlaylistService.BatchStampAllPlaylistsAsync();
            ShowToast($"GUID: {res.NewlyStamped} yeni, {res.AlreadyStamped} mevcut, {res.Missing} eksik");
        }
        finally { IsRepairing = false; }
    }

    void CreateWorkspaceBackupZip()
    {
        try
        {
            var (zipPath, count) = PlaylistService.CreateWorkspaceBackupZip();
            ShowToast($"Yedek alındı ({count} dosya): {Path.GetFileName(zipPath)}");
            WindowHostBridge.OpenInExplorer?.Invoke(zipPath);
        }
        catch (Exception ex)
        {
            ShowToast($"Yedekleme hatası: {ex.Message}");
        }
    }

    void ToggleWindowsShellIntegration()
    {
        bool ok = IsShellIntegrated
            ? WindowsShellIntegrationService.Unregister()
            : WindowsShellIntegrationService.Register();
        IsShellIntegrated = WindowsShellIntegrationService.IsRegistered();
        if (ok)
            ShowToast(IsShellIntegrated ? "Explorer sağ-tık ve .mcppl kaydedildi" : "Explorer entegrasyonu kaldırıldı");
        else
            ShowToast("Explorer entegrasyonu güncellenemedi");
    }

    void IngestDroppedOrPickedPaths(string[] paths)
    {
        PlaylistDocument target = ActivePlaylist ?? PlaylistService.Playlists.FirstOrDefault() ?? PlaylistService.CreatePlaylist("Favoriler", 1);
        int addedTracks = 0;
        int importedLists = 0;
        List<TrackItem> batch = [];

        foreach (string p in paths)
        {
            if (Directory.Exists(p))
            {
                var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true };
                foreach (string f in Directory.EnumerateFiles(p, "*", opts))
                {
                    if (FormatCatalog.IsSupportedAudioFile(f)) batch.Add(TrackItem.FromFilePath(f));
                }
            }
            else if (File.Exists(p))
            {
                string ext = Path.GetExtension(p).ToLowerInvariant();
                if (ext is ".mcppl" or ".dpl" or ".m3u8" or ".m3u" or ".pls")
                {
                    try
                    {
                        var pl = PlaylistService.ImportExternalPlaylist(p);
                        PlaylistService.SetActivePlaylist(pl);
                        importedLists++;
                    }
                    catch { }
                }
                else if (FormatCatalog.IsSupportedAudioFile(p))
                {
                    batch.Add(TrackItem.FromFilePath(p));
                }
            }
        }

        if (batch.Count > 0)
        {
            addedTracks = PlaylistService.AddTracks(target, batch);
            _ = PlaylistService.EnrichPlaylistMetadataAsync(target);
        }
        if (addedTracks > 0) ShowToast($"{addedTracks} parça '{target.Name}' listesine eklendi");
        else if (importedLists > 0) ShowToast($"{importedLists} playlist açıldı");
    }
    #endregion

    #region GUID Missing Track Repair
    void HandleMissingTrackEncountered(TrackItem missing) =>
        _ = InvokeAsync(() => { MissingTrackDialogItem = missing; StateHasChanged(); });

    void PromptRepairTrack(TrackItem track) => MissingTrackDialogItem = track;
    void CloseMissingModal() => MissingTrackDialogItem = null;

    IEnumerable<string> BuildRepairSearchRoots()
    {
        HashSet<string> roots = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in PlaylistService.Playlists)
        {
            foreach (var t in pl.Tracks)
            {
                string? dir = Path.GetDirectoryName(t.FilePath);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    roots.Add(dir);
                    string? parent = Path.GetDirectoryName(dir);
                    if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent))
                        roots.Add(parent);
                }
            }
        }
        if (!string.IsNullOrWhiteSpace(AppSettings.LastOpenedFolder.Value) && Directory.Exists(AppSettings.LastOpenedFolder.Value))
            roots.Add(AppSettings.LastOpenedFolder.Value);
        return roots;
    }

    async Task ConfirmRepairMissingTrackAsync()
    {
        var track = MissingTrackDialogItem;
        MissingTrackDialogItem = null;
        if (track is null || ActivePlaylist is null) return;

        IsRepairing = true;
        ShowToast("GUID ile parça aranıyor...");
        try
        {
            string? found = await TrackIdentityService.LocateMovedTrackAsync(track.TrackGuid, track.FilePath, BuildRepairSearchRoots());
            if (found is not null)
            {
                track.FilePath = found;
                track.IsMissing = false;
                PlaylistService.SavePlaylist(ActivePlaylist);
                ShowToast($"Onarıldı: {Path.GetFileName(found)}");
                await PlayTrackFromActivePlaylistAsync(track);
            }
            else
            {
                ShowToast("Parça bilinen konumlarda bulunamadı");
            }
        }
        finally { IsRepairing = false; }
    }

    async Task RepairAllPlaylistsAsync()
    {
        if (IsRepairing) return;
        IsRepairing = true;
        ShowToast("Tüm playlistler GUID ile onarılıyor...");
        try
        {
            var report = await PlaylistService.RepairAllPlaylistsAsync(BuildRepairSearchRoots());
            ShowToast(report.RepairedCount > 0 ? $"{report.RepairedCount} parça onarıldı" : "Onarılacak eksik parça yok");
        }
        finally { IsRepairing = false; }
    }

    async Task RepairPlaylistInCustomFolderAsync(PlaylistDocument pl)
    {
        if (IsRepairing || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        IsRepairing = true;
        ShowToast($"'{Path.GetFileName(folder)}' içinde GUID aranıyor...");
        try
        {
            var rep = await PlaylistService.RepairPlaylistAsync(pl, [folder]);
            ShowToast(rep.RepairedCount > 0 ? $"{rep.RepairedCount} parça yeni klasörde onarıldı" : "Bu klasörde eşleşen parça bulunamadı");
        }
        finally { IsRepairing = false; }
    }

    async Task BrowseAndRepairMissingTrackAsync()
    {
        var track = MissingTrackDialogItem;
        if (track is null || ActivePlaylist is null || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        MissingTrackDialogItem = null;
        IsRepairing = true;
        ShowToast("Seçilen klasörde GUID aranıyor...");
        try
        {
            string? found = await TrackIdentityService.LocateMovedTrackAsync(track.TrackGuid, track.FilePath, [folder]);
            if (found is not null)
            {
                track.FilePath = found;
                track.IsMissing = false;
                PlaylistService.SavePlaylist(ActivePlaylist);
                ShowToast($"Onarıldı: {Path.GetFileName(found)}");
                await PlayTrackFromActivePlaylistAsync(track);
            }
            else
            {
                ShowToast("Seçilen klasörde eşleşme bulunamadı");
            }
        }
        finally { IsRepairing = false; }
    }

    void ToggleRemainingTimeDisplay()
    {
        AppSettings.ShowRemainingTime.Value = !AppSettings.ShowRemainingTime.Value;
        ApplicationServices.SaveSettings();
    }

    void OnLeftTimeClick(MouseEventArgs e)
    {
        if (AudioEngine.CurrentTrack is not { } cur) return;
        if (e.ShiftKey)
        {
            AddCurrentTrackBookmark();
            return;
        }
        string ts = TrackItem.FormatTime(DisplayPosition);
        string text = $"{cur.DisplayTitle} @ {ts}";
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast($"Zaman damgası kopyalandı: {ts}");
    }

    async Task OnAbChipClickAsync(MouseEventArgs e, TimeSpan loopA)
    {
        if (e.ShiftKey && AudioEngine.CurrentTrack is { } cur && AudioEngine.LoopB is not null)
        {
            await ExportTrackToWavAsync(cur, AudioEngine.LoopA, AudioEngine.LoopB);
            return;
        }
        AudioEngine.Seek(loopA);
        ShowToast($"A noktası: {TrackItem.FormatTime(loopA)}");
    }

    void CopyTrackerNotes(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        ShowToast("Tracker notları panoya kopyalandı");
    }

    string FormatRightDurationText()
    {
        var dur = AudioEngine.Duration;
        if (!AppSettings.ShowRemainingTime.Value || dur <= TimeSpan.Zero)
            return TrackItem.FormatTime(dur);
        var rem = dur - DisplayPosition;
        if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;
        return "-" + TrackItem.FormatTime(rem);
    }

    static long ComputeAppCacheMediaBytes()
    {
        long total = 0;
        foreach (string sub in new[] { "RetroRenderCache", "Waveforms" })
        {
            string dir = Path.Combine(AppPaths.AppCache, sub);
            if (!Directory.Exists(dir)) continue;
            try
            {
                foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(f).Length; } catch { }
                }
            }
            catch { }
        }
        return total;
    }
    #endregion

    #region Settings, Theme, Language & Global Hotkeys
    async Task SelectTheme(string name)
    {
        ThemeManager.ApplyByName(name);
        AppSettings.ThemeName.Value = ThemeManager.Current.Name;
        ApplicationServices.SaveSettings();
        if (_visualizerReady)
            await JS.InvokeVoidAsync("mcpVisualizer.setConfig", SelectedVisualizerMode, BuildJsTheme());
    }

    async Task CycleThemeAsync(int step = 1)
    {
        var all = AppThemes.All.ToList();
        if (all.Count == 0) return;
        int cur = -1;
        for (int i = 0; i < all.Count; i++)
        {
            if (string.Equals(all[i].Name, ThemeManager.Current.Name, StringComparison.OrdinalIgnoreCase))
            {
                cur = i;
                break;
            }
        }
        int next = cur < 0 ? 0 : (cur + step % all.Count + all.Count) % all.Count;
        await SelectTheme(all[next].Name);
        ShowToast($"Tema: {ThemeManager.Current.Name}");
    }

    void ToggleStopAfterCurrentTrack()
    {
        AudioEngine.StopAfterCurrentTrack = !AudioEngine.StopAfterCurrentTrack;
        ShowToast(AudioEngine.StopAfterCurrentTrack ? "Bu parçadan sonra durdurulacak" : "Parça sonu durdurma iptal edildi");
    }

    void SelectLanguage(string lang)
    {
        LocManager.Apply(lang);
        AppSettings.Language.Value = lang;
        ApplicationServices.SaveSettings();
    }

    void HandleDebugKeyDispatched(string code, string key) => _ = HandleGlobalKey(code, key, false, false);

    [JSInvokable]
    public async Task HandleGlobalKey(string code, string key, bool ctrl, bool shift)
    {
        if (ctrl && key is { Length: 1 } && key[0] is >= '0' and <= '5')
        {
            int stars = key[0] - '0';
            var target = AudioEngine.CurrentTrack ?? SelectedTrack;
            if (target is not null)
            {
                RateTrackOrSelection(target, stars);
                await InvokeAsync(StateHasChanged);
            }
            return;
        }

        if (ctrl && key is "k" or "K")
        {
            if (CommandPaletteOpen) CloseCommandPalette();
            else OpenCommandPalette();
            await InvokeAsync(StateHasChanged);
            return;
        }

        if (ctrl && key is "h" or "H")
        {
            HistoryModalOpen = !HistoryModalOpen;
            await InvokeAsync(StateHasChanged);
            return;
        }

        if (ctrl && key is "a" or "A")
        {
            if (FilteredTracks.Count > 0)
            {
                PlaylistService.SelectAllTracks(FilteredTracks);
                ShowToast($"{FilteredTracks.Count} parça seçildi");
                await InvokeAsync(StateHasChanged);
            }
            return;
        }

        if (ctrl && key is "z" or "Z")
        {
            UndoLastPlaylistAction();
            await InvokeAsync(StateHasChanged);
            return;
        }

        if (ctrl && key is "c" or "C")
        {
            List<TrackItem> targets = PlaylistService.SelectedTracks.Count > 0
                ? PlaylistService.SelectedTracks.ToList()
                : (AudioEngine.CurrentTrack is { } curToCopy ? [curToCopy] : []);
            if (targets.Count > 0)
            {
                if (shift) CopyTrackPathsToClipboard(targets);
                else CopyTrackNamesToClipboard(targets);
                await InvokeAsync(StateHasChanged);
            }
            return;
        }

        if (ctrl && key is "v" or "V")
        {
            await PastePathsFromClipboardAsync();
            await InvokeAsync(StateHasChanged);
            return;
        }

        if (key is { Length: 1 } && key[0] is >= '1' and <= '9' && !ctrl)
        {
            int slot = key[0] - '0';
            var pl = PlaylistService.GetByHotkeySlot(slot);
            if (pl is not null)
            {
                if (PlaylistService.SelectedTracks.Count > 1)
                {
                    int n = PlaylistService.AddTracks(pl, PlaylistService.SelectedTracks.ToList());
                    ShowToast(n > 0 ? $"{n} parça → {pl.Name}" : $"Seçili parçalar zaten '{pl.Name}' içinde");
                }
                else
                {
                    QuickAddCurrentToPlaylist(pl);
                }
                await InvokeAsync(StateHasChanged);
            }
            return;
        }

        switch (code)
        {
            case "F1": ShortcutsModalOpen = !ShortcutsModalOpen; break;
            case "F2":
                if (ActivePlaylist is { } plToRename && !CommandPaletteOpen && !ShortcutsModalOpen && !HistoryModalOpen && InspectedTrack is null)
                    StartRenamePlaylist(plToRename);
                break;
            case "Space":
                if (shift) RestartCurrentTrack();
                else TogglePlayPause();
                break;
            case "Enter":
                if (!CommandPaletteOpen && !ShortcutsModalOpen && !HistoryModalOpen && InspectedTrack is null && SelectedTrack is { } selToPlay)
                    await PlayTrackFromActivePlaylistAsync(selToPlay);
                break;
            case "Delete":
                if (ctrl)
                {
                    await RemoveCurrentTrackAndPlayNextAsync();
                }
                else if (ActivePlaylist is not null && PlaylistService.SelectedTracks.Count > 0)
                {
                    int n = PlaylistService.RemoveTracks(ActivePlaylist, PlaylistService.SelectedTracks.ToList());
                    if (n > 0) ShowToast($"{n} parça kaldırıldı (Ctrl+Z)");
                }
                break;
            case "ArrowRight":
                if (InspectedTrack is not null) StepInspectedTrack(+1);
                else if (ctrl) await NextTrackAsync();
                else AudioEngine.Seek(AudioEngine.Position + TimeSpan.FromSeconds(shift ? 30 : 5));
                break;
            case "ArrowLeft":
                if (InspectedTrack is not null) StepInspectedTrack(-1);
                else if (ctrl) await PreviousTrackAsync();
                else AudioEngine.Seek(AudioEngine.Position - TimeSpan.FromSeconds(shift ? 30 : 5));
                break;
            case "ArrowUp":
                if (shift)
                {
                    AudioEngine.PlaybackSpeed = MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed + 0.05f, 0.5f, 2.0f), 2);
                    AppSettings.PlaybackSpeed.Value = AudioEngine.PlaybackSpeed;
                    ApplicationServices.SaveSettings();
                    ShowToast($"Hız: {AudioEngine.PlaybackSpeed:0.##}x");
                }
                else if (ctrl)
                {
                    AudioEngine.Volume += 0.01f;
                    ShowToast($"Ses: {(int)Math.Round(AudioEngine.Volume * 100)}%");
                }
                else AudioEngine.Volume += 0.05f;
                break;
            case "ArrowDown":
                if (shift)
                {
                    AudioEngine.PlaybackSpeed = MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed - 0.05f, 0.5f, 2.0f), 2);
                    AppSettings.PlaybackSpeed.Value = AudioEngine.PlaybackSpeed;
                    ApplicationServices.SaveSettings();
                    ShowToast($"Hız: {AudioEngine.PlaybackSpeed:0.##}x");
                }
                else if (ctrl)
                {
                    AudioEngine.Volume -= 0.01f;
                    ShowToast($"Ses: {(int)Math.Round(AudioEngine.Volume * 100)}%");
                }
                else AudioEngine.Volume -= 0.05f;
                break;
            case "Home":
                if (shift) await SelectEdgeTrackAsync(top: true);
                else if (AudioEngine.CanSeek) { AudioEngine.Seek(TimeSpan.Zero); ShowToast("Başa sarıldı (00:00)"); }
                break;
            case "End":
                await SelectEdgeTrackAsync(top: false);
                break;
            case "PageUp":
                StepActivePlaylist(-1);
                break;
            case "PageDown":
                StepActivePlaylist(+1);
                break;
            case "AltArrowUp":
                if (shift) MoveSelectedTracksToEdge(toTop: true);
                else MoveSelectedTrackBy(-1);
                break;
            case "AltArrowDown":
                if (shift) MoveSelectedTracksToEdge(toTop: false);
                else MoveSelectedTrackBy(+1);
                break;
            case "AltArrowLeft":
                StepContextualChapter(-1);
                break;
            case "AltArrowRight":
                StepContextualChapter(+1);
                break;
            case "AltEnter":
                if ((SelectedTrack ?? AudioEngine.CurrentTrack) is { } altInsp)
                    OpenTrackInspector(altInsp);
                break;
            case "AltKeyX":
                CycleEqPreset(shift ? -1 : 1);
                break;
            case "AltKeyT":
                await CycleThemeAsync(shift ? -1 : 1);
                break;
            case "AltKeyS":
                ToggleStopAfterCurrentTrack();
                break;
            case "AltKeyA":
                ToggleAlwaysOnTop();
                break;
            case "AltKeyO":
                CycleWindowOpacity();
                break;
            case "AltKeyW":
                ArrangeWindows();
                ShowToast("Pencereler hizalandı");
                break;
            case "AltKeyL":
                if (LibraryStatsModalData is not null) LibraryStatsModalData = null;
                else OpenLibraryOverviewModal();
                break;
            case "AltKeyF":
                ToggleFocusMode();
                break;
            case "AltKeyZ":
                CycleSleepTimer(cancel: shift);
                break;
            case "AltKeyV":
                ToggleSeekWaveform();
                break;
            case "AltKeyP":
                await ToggleVisualizerPeakHoldAsync();
                break;
            case "AltKeyN":
                ToggleAutoNormalizeLoudness();
                break;
            case "Minus":
                SetPlaybackSpeed(MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed - (shift ? 0.10f : 0.05f), 0.5f, 2.0f), 2));
                break;
            case "Equal":
                SetPlaybackSpeed(MathF.Round(Math.Clamp(AudioEngine.PlaybackSpeed + (shift ? 0.10f : 0.05f), 0.5f, 2.0f), 2));
                break;
            case "Backspace":
                if (shift && LiveTracker is not null)
                {
                    SetTrackerTempo(1.0);
                    SetTrackerPitch(1.0);
                    ShowToast("Tracker Tempo & Pitch: 1.0x");
                }
                else
                {
                    AudioEngine.PlaybackSpeed = 1.0f;
                    ApplicationServices.SaveSettings();
                    ShowToast("Oynatma hızı: 1.00x");
                }
                break;
            case "Escape":
                HandleEscapeKey();
                break;
            default:
                if (key == "0" && !ctrl) { if (AudioEngine.CanSeek) { AudioEngine.Seek(TimeSpan.Zero); ShowToast("Başa sarıldı (00:00)"); } }
                else if (key is "c" or "C")
                {
                    if (SidecarModalOpen) SidecarModalOpen = false;
                    else if (AudioEngine.ActiveSidecar is not null) SidecarModalOpen = true;
                    else if (LiveTracker is not null || AudioEngine.GetTrackerSnapshot() is not null) ToggleWindow(LayoutService.PanelTracker);
                    else ShowToast("Bu parça için .lrc / .nfo / Tracker yorumu yok");
                }
                else if (key is "m" or "M")
                {
                    if (shift) ToggleDim();
                    else ToggleMute();
                }
                else if (key is "v" or "V")
                {
                    int curIdx = Array.FindIndex(VisualizerModes, m => string.Equals(m.Id, SelectedVisualizerMode, StringComparison.OrdinalIgnoreCase));
                    if (curIdx < 0) curIdx = 0;
                    int step = shift ? -1 : 1;
                    var next = VisualizerModes[(curIdx + step + VisualizerModes.Length) % VisualizerModes.Length];
                    await SelectVisualizerModeAsync(next.Id);
                    ShowToast($"Görselleştirici: {next.Label()}");
                }
                else if (key is "n" or "N") await NextTrackAsync();
                else if (key is "p" or "P") await PreviousTrackAsync();
                else if (key is "b" or "B")
                {
                    if (shift) OpenNamedBookmarkDialog();
                    else AddCurrentTrackBookmark();
                }
                else if (key is "g" or "G") await ScrollToPlayingTrackAsync();
                else if (key is "r" or "R")
                {
                    if (shift) await PlayRandomInActivePlaylistAsync();
                    else await PlayRandomDiscoveryAsync();
                }
                else if (key is "j" or "J") await StepSelectedTrackAsync(+1, extendSelection: shift);
                else if (key is "k" or "K") await StepSelectedTrackAsync(-1, extendSelection: shift);
                else if (key is "q" or "Q")
                {
                    if (shift) UpNextModalOpen = !UpNextModalOpen;
                    else EnqueueSelectedToUpNext();
                }
                else if (key is "s" or "S")
                {
                    if (shift) TogglePlayerShadeMode();
                    else { ToggleShuffle(); ShowToast(AudioEngine.Shuffle ? "Karıştır: Açık" : "Karıştır: Kapalı"); }
                }
                else if (key is "t" or "T") ToggleWindow(LayoutService.PanelTracker);
                else if (key is "x" or "X")
                {
                    if (shift) ToggleEqBypass();
                    else ToggleWindow(LayoutService.PanelEq);
                }
                else if (key is "l" or "L") { CycleRepeat(); ShowToast(AudioEngine.Repeat switch { RepeatMode.All => Strings.RepeatAll, RepeatMode.One => Strings.RepeatOne, _ => Strings.RepeatOff }); }
                else if (key is "i" or "I")
                {
                    if (InspectedTrack is not null) CloseTrackInspector();
                    else if ((SelectedTrack ?? AudioEngine.CurrentTrack) is { } tInsp) OpenTrackInspector(tInsp);
                }
                else if (key is "e" or "E")
                {
                    if (PlaylistService.SelectedTracks.Count > 1) StartBatchEditTrackNotes(PlaylistService.SelectedTracks.ToList());
                    else if ((SelectedTrack ?? AudioEngine.CurrentTrack) is { } tNote) StartEditTrackNote(tNote);
                }
                else if (ctrl && (code == "BracketLeft" || code == "BracketRight"))
                {
                    double delta = code == "BracketLeft" ? -0.5 : +0.5;
                    if (shift)
                    {
                        AudioEngine.NudgeLoopB(delta);
                        if (AudioEngine.LoopB is { } nb) ShowToast($"B Sınırı: {TrackItem.FormatTime(nb)}");
                    }
                    else
                    {
                        AudioEngine.NudgeLoopA(delta);
                        if (AudioEngine.LoopA is { } na) ShowToast($"A Sınırı: {TrackItem.FormatTime(na)}");
                    }
                }
                else if (key == "[") { AudioEngine.SetLoopAHere(); ShowToast($"Döngü A: {TrackItem.FormatTime(AudioEngine.Position)}"); }
                else if (key == "]") { AudioEngine.SetLoopBHere(); ShowToast($"Döngü B: {TrackItem.FormatTime(AudioEngine.Position)}"); }
                else if (key == "{" || (code == "BracketLeft" && shift))
                {
                    AudioEngine.ShiftAbLoop(-2.0);
                    if (AudioEngine.LoopA is { } sa && AudioEngine.LoopB is { } sb) ShowToast($"A-B: {TrackItem.FormatTime(sa)} – {TrackItem.FormatTime(sb)}");
                }
                else if (key == "}" || (code == "BracketRight" && shift))
                {
                    AudioEngine.ShiftAbLoop(+2.0);
                    if (AudioEngine.LoopA is { } sa && AudioEngine.LoopB is { } sb) ShowToast($"A-B: {TrackItem.FormatTime(sa)} – {TrackItem.FormatTime(sb)}");
                }
                else if (key == "\\") { AudioEngine.ClearAbLoop(); ShowToast("A-B döngüsü temizlendi"); }
                else if (key == "<")
                {
                    if (AudioEngine.LoopA is not null && AudioEngine.LoopB is not null)
                    {
                        AudioEngine.ScaleAbLoop(0.5);
                        ShowToast($"A-B (÷2): {TrackItem.FormatTime(AudioEngine.LoopA!.Value)} – {TrackItem.FormatTime(AudioEngine.LoopB!.Value)}");
                    }
                    else JumpToAdjacentBookmark(-1);
                }
                else if (key == ">")
                {
                    if (AudioEngine.LoopA is not null && AudioEngine.LoopB is not null)
                    {
                        AudioEngine.ScaleAbLoop(2.0);
                        ShowToast($"A-B (×2): {TrackItem.FormatTime(AudioEngine.LoopA!.Value)} – {TrackItem.FormatTime(AudioEngine.LoopB!.Value)}");
                    }
                    else JumpToAdjacentBookmark(+1);
                }
                else if (key == ",") JumpToAdjacentBookmark(-1);
                else if (key == ".") JumpToAdjacentBookmark(+1);
                break;
        }
        await InvokeAsync(StateHasChanged);
    }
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
        try { await JS.InvokeAsync<bool>("mcpVisualizer.scrollTracksToIndex", idx); } catch { }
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
            if (q.Length > 0 && !MatchesTrackSearchQuery(t, q))
                continue;
            filtered.Add(t);
            indexed.Add(new IndexedTrack(i, t));
        }

        FilteredTracks = filtered;
        IndexedTracks = indexed;
    }

    static bool MatchesTrackSearchQuery(TrackItem t, string query)
    {
        foreach (string rawTok in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            bool negate = rawTok.Length > 1 && rawTok[0] == '-';
            string tok = negate ? rawTok[1..] : rawTok;
            bool hit = MatchesSingleSearchToken(t, tok);
            if (negate ? hit : !hit) return false;
        }
        return true;
    }

    static bool MatchesSingleSearchToken(TrackItem t, string tok)
    {
        if (tok.StartsWith("fmt:", StringComparison.OrdinalIgnoreCase) || tok.StartsWith("ext:", StringComparison.OrdinalIgnoreCase))
        {
            string want = tok[4..].TrimStart('.');
            return want.Length == 0 || t.Extension.TrimStart('.').Equals(want, StringComparison.OrdinalIgnoreCase);
        }
        if (tok.StartsWith("cat:", StringComparison.OrdinalIgnoreCase))
        {
            string want = tok[4..].Trim();
            if (want.Length == 0) return true;
            return t.Category.ToString().Contains(want, StringComparison.OrdinalIgnoreCase) ||
                   FormatCatalog.GetCategoryDisplayName(t.Category).Contains(want, StringComparison.OrdinalIgnoreCase);
        }
        if (tok.StartsWith("artist:", StringComparison.OrdinalIgnoreCase))
        {
            string want = tok[7..].Trim();
            return want.Length == 0 || (t.Artist?.Contains(want, StringComparison.OrdinalIgnoreCase) ?? false);
        }
        if (tok.StartsWith("title:", StringComparison.OrdinalIgnoreCase))
        {
            string want = tok[6..].Trim();
            return want.Length == 0 || t.DisplayTitle.Contains(want, StringComparison.OrdinalIgnoreCase);
        }
        if (tok.StartsWith("note:", StringComparison.OrdinalIgnoreCase))
        {
            string want = tok[5..].Trim();
            return want.Length == 0 ? !string.IsNullOrWhiteSpace(t.Note) : (t.Note?.Contains(want, StringComparison.OrdinalIgnoreCase) ?? false);
        }
        if (tok.Equals("dur:0", StringComparison.OrdinalIgnoreCase))
            return t.DurationSeconds <= 0.1;
        if (tok.StartsWith("folder:", StringComparison.OrdinalIgnoreCase))
        {
            string want = tok[7..].Trim();
            return want.Length == 0 || t.FolderName.Contains(want, StringComparison.OrdinalIgnoreCase);
        }
        if (tok.StartsWith("bm>=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[4..], out int minBm))
            return t.Bookmarks.Count >= minBm;
        if (tok.StartsWith("bm>", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int gtBm))
            return t.Bookmarks.Count > gtBm;
        if (tok.StartsWith("gain>", StringComparison.OrdinalIgnoreCase) && float.TryParse(tok[5..], System.Globalization.CultureInfo.InvariantCulture, out float gtGain))
            return t.GainDb > gtGain;
        if (tok.StartsWith("gain<", StringComparison.OrdinalIgnoreCase) && float.TryParse(tok[5..], System.Globalization.CultureInfo.InvariantCulture, out float ltGain))
            return t.GainDb < ltGain;
        if (tok.StartsWith("r>=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int minR))
            return t.Rating >= minR;
        if (tok.StartsWith("r<=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int maxR))
            return t.Rating <= maxR;
        if (tok.StartsWith("r>", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[2..], out int gtR))
            return t.Rating > gtR;
        if (tok.StartsWith("r:", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[2..], out int eqR))
            return t.Rating == eqR;
        if (tok.StartsWith('★') && int.TryParse(tok[1..], out int starMin))
            return t.Rating >= starMin;
        if (tok.StartsWith("pc>=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[4..], out int minPc))
            return t.PlayCount >= minPc;
        if (tok.StartsWith("pc>", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int gtPc))
            return t.PlayCount > gtPc;
        if (tok.StartsWith("pc<=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[4..], out int maxPc))
            return t.PlayCount <= maxPc;
        if (tok.StartsWith("pc:", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int eqPc))
            return t.PlayCount == eqPc;
        if (tok.StartsWith("dur>=", StringComparison.OrdinalIgnoreCase) && TryParseDurationSeconds(tok[5..], out double minDur))
            return t.DurationSeconds > 0 && t.DurationSeconds >= minDur;
        if (tok.StartsWith("dur>", StringComparison.OrdinalIgnoreCase) && TryParseDurationSeconds(tok[4..], out double gtDur))
            return t.DurationSeconds > 0 && t.DurationSeconds > gtDur;
        if (tok.StartsWith("dur<=", StringComparison.OrdinalIgnoreCase) && TryParseDurationSeconds(tok[5..], out double maxDur))
            return t.DurationSeconds > 0 && t.DurationSeconds <= maxDur;
        if (tok.StartsWith("dur<", StringComparison.OrdinalIgnoreCase) && TryParseDurationSeconds(tok[4..], out double ltDur))
            return t.DurationSeconds > 0 && t.DurationSeconds < ltDur;
        if (tok.StartsWith("size>=", StringComparison.OrdinalIgnoreCase) && TryParseByteSize(tok[6..], out long minBytes))
            return TryGetTrackFileSize(t) >= minBytes;
        if (tok.StartsWith("size>", StringComparison.OrdinalIgnoreCase) && TryParseByteSize(tok[5..], out long gtBytes))
            return TryGetTrackFileSize(t) > gtBytes;
        if (tok.StartsWith("size<=", StringComparison.OrdinalIgnoreCase) && TryParseByteSize(tok[6..], out long maxBytes))
        {
            long sz = TryGetTrackFileSize(t);
            return sz >= 0 && sz <= maxBytes;
        }
        if (tok.StartsWith("size<", StringComparison.OrdinalIgnoreCase) && TryParseByteSize(tok[5..], out long ltBytes))
        {
            long sz = TryGetTrackFileSize(t);
            return sz >= 0 && sz < ltBytes;
        }
        if (tok.StartsWith("age<=", StringComparison.OrdinalIgnoreCase) && TryParseAgeDays(tok[5..], out double maxAgeD))
        {
            double age = TryGetTrackAgeDays(t);
            return age >= 0 && age <= maxAgeD;
        }
        if (tok.StartsWith("age<", StringComparison.OrdinalIgnoreCase) && TryParseAgeDays(tok[4..], out double ltAgeD))
        {
            double age = TryGetTrackAgeDays(t);
            return age >= 0 && age < ltAgeD;
        }
        if (tok.StartsWith("age>=", StringComparison.OrdinalIgnoreCase) && TryParseAgeDays(tok[5..], out double minAgeD))
            return TryGetTrackAgeDays(t) >= minAgeD;
        if (tok.StartsWith("age>", StringComparison.OrdinalIgnoreCase) && TryParseAgeDays(tok[4..], out double gtAgeD))
            return TryGetTrackAgeDays(t) > gtAgeD;
        if (tok.StartsWith("pl>=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[4..], out int minPl))
            return PlaylistService.GetPlaylistsContaining(t).Count >= minPl;
        if (tok.StartsWith("pl<=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[4..], out int maxPl))
            return PlaylistService.GetPlaylistsContaining(t).Count <= maxPl;
        if (tok.StartsWith("pl>", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int gtPl))
            return PlaylistService.GetPlaylistsContaining(t).Count > gtPl;
        if (tok.StartsWith("pl<", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int ltPl))
            return PlaylistService.GetPlaylistsContaining(t).Count < ltPl;
        if (tok.StartsWith("pl:", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int eqPl))
            return PlaylistService.GetPlaylistsContaining(t).Count == eqPl;
        if (tok.StartsWith("bm:", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int eqBm))
            return t.Bookmarks.Count == eqBm;
        if (tok.Equals("has:bm", StringComparison.OrdinalIgnoreCase))
            return t.Bookmarks.Count > 0;
        if (tok.Equals("has:note", StringComparison.OrdinalIgnoreCase))
            return !string.IsNullOrWhiteSpace(t.Note);
        if (tok.Equals("has:guid", StringComparison.OrdinalIgnoreCase))
            return !string.IsNullOrWhiteSpace(t.TrackGuid);
        if (tok.Equals("has:gain", StringComparison.OrdinalIgnoreCase))
            return MathF.Abs(t.GainDb) >= 0.1f;
        if (tok.Equals("has:artist", StringComparison.OrdinalIgnoreCase))
            return !string.IsNullOrWhiteSpace(t.Artist);
        if (tok.Equals("has:rating", StringComparison.OrdinalIgnoreCase) || tok.Equals("rated", StringComparison.OrdinalIgnoreCase))
            return t.Rating > 0;
        if (tok.Equals("has:plays", StringComparison.OrdinalIgnoreCase) || tok.Equals("played", StringComparison.OrdinalIgnoreCase))
            return t.PlayCount > 0;
        if (tok.Equals("has:sidecar", StringComparison.OrdinalIgnoreCase))
            return HasTrackSidecarFile(t);
        if (tok.Equals("missing", StringComparison.OrdinalIgnoreCase) || tok.Equals("is:missing", StringComparison.OrdinalIgnoreCase))
            return t.IsMissing;
        if (tok.Equals("unplayed", StringComparison.OrdinalIgnoreCase))
            return t.PlayCount <= 0;

        return t.DisplayTitle.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
               (t.Artist?.Contains(tok, StringComparison.OrdinalIgnoreCase) ?? false) ||
               (t.Note?.Contains(tok, StringComparison.OrdinalIgnoreCase) ?? false) ||
               t.FileName.Contains(tok, StringComparison.OrdinalIgnoreCase) ||
               t.FolderName.Contains(tok, StringComparison.OrdinalIgnoreCase);
    }

    static long TryGetTrackFileSize(TrackItem t)
    {
        if (t.IsMissing || string.IsNullOrWhiteSpace(t.FilePath)) return -1;
        try { return File.Exists(t.FilePath) ? new FileInfo(t.FilePath).Length : -1; }
        catch { return -1; }
    }

    static bool HasTrackSidecarFile(TrackItem t)
    {
        if (t.IsMissing || string.IsNullOrWhiteSpace(t.FilePath)) return false;
        try
        {
            return File.Exists(Path.ChangeExtension(t.FilePath, ".lrc"))
                || File.Exists(Path.ChangeExtension(t.FilePath, ".nfo"))
                || File.Exists(Path.ChangeExtension(t.FilePath, ".txt"));
        }
        catch { return false; }
    }

    static double TryGetTrackAgeDays(TrackItem t)
    {
        if (t.IsMissing || string.IsNullOrWhiteSpace(t.FilePath)) return -1;
        try { return File.Exists(t.FilePath) ? Math.Max(0, (DateTime.UtcNow - File.GetLastWriteTimeUtc(t.FilePath)).TotalDays) : -1; }
        catch { return -1; }
    }

    static bool TryParseAgeDays(string raw, out double days)
    {
        days = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim().ToLowerInvariant();
        double mult = 1.0;
        if (s.EndsWith('y')) { mult = 365.0; s = s[..^1]; }
        else if (s.EndsWith('m')) { mult = 30.0; s = s[..^1]; }
        else if (s.EndsWith('w')) { mult = 7.0; s = s[..^1]; }
        else if (s.EndsWith('h')) { mult = 1.0 / 24.0; s = s[..^1]; }
        else if (s.EndsWith('d') || s.EndsWith('g')) { s = s[..^1]; }
        if (double.TryParse(s, CultureInfo.InvariantCulture, out double val) && val >= 0)
        {
            days = val * mult;
            return true;
        }
        return false;
    }

    static bool TryParseByteSize(string raw, out long bytes)
    {
        bytes = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim().ToLowerInvariant();
        double mult = 1;
        if (s.EndsWith("gb")) { mult = 1024d * 1024 * 1024; s = s[..^2]; }
        else if (s.EndsWith("mb")) { mult = 1024d * 1024; s = s[..^2]; }
        else if (s.EndsWith("kb")) { mult = 1024d; s = s[..^2]; }
        else if (s.EndsWith('g')) { mult = 1024d * 1024 * 1024; s = s[..^1]; }
        else if (s.EndsWith('m')) { mult = 1024d * 1024; s = s[..^1]; }
        else if (s.EndsWith('k')) { mult = 1024d; s = s[..^1]; }
        else if (s.EndsWith('b')) { s = s[..^1]; }
        if (double.TryParse(s, CultureInfo.InvariantCulture, out double val) && val >= 0)
        {
            bytes = (long)Math.Round(val * mult);
            return true;
        }
        return false;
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
            long sz = TryGetTrackFileSize(tr);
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

    static bool TryParseDurationSeconds(string raw, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim();
        if (s.Contains(':'))
        {
            string[] parts = s.Split(':');
            if (parts.Length == 2 && double.TryParse(parts[0], System.Globalization.CultureInfo.InvariantCulture, out double mm) &&
                double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out double ss))
            {
                seconds = mm * 60 + ss;
                return seconds >= 0;
            }
            return false;
        }
        if (s.EndsWith('m') || s.EndsWith('M'))
        {
            if (double.TryParse(s[..^1], System.Globalization.CultureInfo.InvariantCulture, out double m))
            {
                seconds = m * 60;
                return seconds >= 0;
            }
            return false;
        }
        if (s.EndsWith('s') || s.EndsWith('S'))
            s = s[..^1];
        return double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out seconds) && seconds >= 0;
    }

    void ShowToast(string message)
    {
        ToastMessage = message;
        _toastCts?.Cancel();
        var cts = new CancellationTokenSource();
        _toastCts = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(2400, cts.Token);
                await InvokeAsync(() => { ToastMessage = null; StateHasChanged(); });
            }
            catch { }
        });
    }

    void HandleAudioStateChanged() => _ = InvokeAsync(() => { DisplayPosition = AudioEngine.Position; SyncTaskbarIndicator(); StateHasChanged(); });
    void HandlePlaylistsChanged() => _ = InvokeAsync(() => { RefreshFilteredTracks(); StateHasChanged(); });
    void HandleActiveSelectionChanged() => _ = InvokeAsync(() => { RefreshFilteredTracks(); StateHasChanged(); });
    void HandleLayoutChanged() => _ = InvokeAsync(StateHasChanged);
    void HandleOpenWindowsChanged() => _ = InvokeAsync(StateHasChanged);
    void HandleLanguageChanged() => _ = InvokeAsync(StateHasChanged);
    void HandleThemeChanged(string name, object? _)
    {
        if (name == "OnThemeChanged")
        {
            _ = InvokeAsync(async () =>
            {
                if (_visualizerReady)
                    await JS.InvokeVoidAsync("mcpVisualizer.setConfig", SelectedVisualizerMode, BuildJsTheme());
                StateHasChanged();
            });
        }
    }

    public async ValueTask DisposeAsync()
    {
        AudioEngine.StateChanged -= HandleAudioStateChanged;
        PlaylistService.PlaylistsChanged -= HandlePlaylistsChanged;
        PlaylistService.ActiveSelectionChanged -= HandleActiveSelectionChanged;
        LayoutService.LayoutChanged -= HandleLayoutChanged;
        WindowHostBridge.OpenWindowsChanged -= HandleOpenWindowsChanged;
        LocManager.LanguageChanged -= HandleLanguageChanged;
        Events.MainEvents.OnDataChanged -= HandleThemeChanged;

        if (ActivePanelId == LayoutService.PanelPlayer)
        {
            AudioEngine.MissingTrackEncountered -= HandleMissingTrackEncountered;
            AudioEngine.TrackStarted -= HandleTrackStartedRecord;
            WindowHostBridge.NativeFilesDropped -= HandleNativeFilesDropped;
            WindowHostBridge.ExternalOpenPathsReceived -= HandleExternalOpenPaths;
            WindowHostBridge.DebugKeyDispatched -= HandleDebugKeyDispatched;
        }

        _loopCts?.Cancel();
        _loopCts?.Dispose();
        _toastCts?.Cancel();
        _toastCts?.Dispose();

        try { await JS.InvokeVoidAsync("mcpVisualizer.dispose"); } catch { }
        try { await JS.InvokeVoidAsync("mcpDnd.dispose"); } catch { }
        _dotNetRef?.Dispose();
    }
    #endregion
}
