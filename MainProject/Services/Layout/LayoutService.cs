using System.Text;
using System.Text.Json;

namespace MyCoolPlayer.MainProject.Services.Layout;

/// <summary>Screen position, size, and visibility of an independent frameless desktop panel window.</summary>
public sealed class PanelBoxLayout
{
    public string Id { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Visible { get; set; } = true;
}

/// <summary>A single customizable button instance placed inside any toolbar zone (supports drag-move &amp; Alt+Drag clone).</summary>
public sealed class ToolbarButtonItem
{
    public string InstanceId { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string ActionId { get; set; } = string.Empty;
}

/// <summary>Catalog definition for a customizable button action.</summary>
public sealed record ButtonActionSpec(string ActionId, string LabelTr, string LabelEn, bool IsAccent = false, bool ShowText = false, string? BulkOperationKind = null);

/// <summary>Named snapshot of window positions and toolbar zones saved inside LayoutConfig.json.</summary>
public sealed class LayoutPresetSnapshot
{
    public string Name { get; set; } = string.Empty;
    public List<PanelBoxLayout> Panels { get; set; } = [];
    public Dictionary<string, List<ToolbarButtonItem>> Zones { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Persistent desktop layout &amp; toolbar configuration saved in UserData\LayoutData\LayoutConfig.json.</summary>
public sealed class WorkspaceLayoutConfig
{
    public int SchemaVersion { get; set; } = 3;
    public List<PanelBoxLayout> Panels { get; set; } = [];
    public Dictionary<string, List<ToolbarButtonItem>> Zones { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<LayoutPresetSnapshot> SavedPresets { get; set; } = [];
}

/// <summary>
/// Manages independent desktop panel window geometry and customizable drag-and-drop / clone-by-drag toolbar zones.
/// </summary>
public static partial class LayoutService
{
    const bool IsLogEnabled = true;

    public const string PanelPlayer = "player";
    public const string PanelPlaylists = "playlists";
    public const string PanelTracks = "tracks";
    public const string PanelTracker = "tracker";
    public const string PanelEq = "eq";
    public const string PanelCulture = "culture";
    public const string PanelChipLab = "chiplab";
    public const string PanelSettings = "settings";
    public const string PanelLibraryStats = "library-stats";
    public const string PanelPlaylistStats = "playlist-stats";
    public const string PanelHistory = "history";
    public const string PanelQueue = "queue";
    public const string PanelVideo = "video";
    public const string PanelButtonFactory = "button-factory";
    public const string PanelInspector = "inspector";
    public const string PanelPalette = "palette";
    public const string PanelShortcuts = "shortcuts";
    public const string PanelSidecar = "sidecar";
    public const string PanelDialog = "dialog";

    /// <summary>Ordered list of persistent modular workspace panel identifiers restored across sessions.</summary>
    public static readonly IReadOnlyList<string> PersistentPanels =
    [
        PanelPlayer,
        PanelPlaylists,
        PanelTracks,
        PanelTracker,
        PanelEq,
        PanelCulture,
        PanelChipLab,
        PanelVideo
    ];

    /// <summary>Complete list of all registered persistent and ephemeral desktop panel identifiers (7th info window eliminated: Inspector and Sidecar live inside CulturePanel; legacy queue window redirects to ephemeral Up Next).</summary>
    public static readonly IReadOnlyList<string> AllPanels =
    [
        PanelPlayer,
        PanelPlaylists,
        PanelTracks,
        PanelTracker,
        PanelEq,
        PanelCulture,
        PanelChipLab,
        PanelVideo,
        PanelSettings,
        PanelLibraryStats,
        PanelPlaylistStats,
        PanelHistory,
        PanelPalette,
        PanelShortcuts,
        PanelButtonFactory,
        PanelNotes,
        PanelDialog
    ];

    /// <summary>Normalizes legacy <c>inspector</c>, <c>sidecar</c>, and <c>queue</c> panel IDs onto their unified targets.</summary>
    /// <param name="panelId">Requested panel identifier.</param>
    /// <returns>Canonical panel identifier.</returns>
    public static string NormalizePanelId(string panelId)
    {
        if (string.IsNullOrWhiteSpace(panelId)) return PanelPlayer;
        if (panelId.Equals(PanelQueue, StringComparison.OrdinalIgnoreCase))
        {
            Playlists.PlaylistService.ActivateUpNextPlaylist();
            return PanelTracks;
        }
        if (panelId.Equals(PanelInspector, StringComparison.OrdinalIgnoreCase))
        {
            Events.MainEvents.RequestCultureTab("inspector");
            return PanelCulture;
        }
        if (panelId.Equals(PanelSidecar, StringComparison.OrdinalIgnoreCase))
        {
            Events.MainEvents.RequestCultureTab("nfo");
            return PanelCulture;
        }
        return panelId;
    }

    /// <summary>Returns true for auxiliary tool and dialog windows whose open state is not auto-restored at startup.</summary>
    /// <param name="panelId">Panel window identifier.</param>
    public static bool IsEphemeralPanel(string panelId) =>
        panelId.Equals(PanelSettings, StringComparison.OrdinalIgnoreCase) ||
        panelId.Equals(PanelLibraryStats, StringComparison.OrdinalIgnoreCase) ||
        panelId.Equals(PanelPlaylistStats, StringComparison.OrdinalIgnoreCase) ||
        panelId.Equals(PanelHistory, StringComparison.OrdinalIgnoreCase) ||
        panelId.Equals(PanelQueue, StringComparison.OrdinalIgnoreCase) ||
        panelId.Equals(PanelInspector, StringComparison.OrdinalIgnoreCase) ||
        panelId.Equals(PanelPalette, StringComparison.OrdinalIgnoreCase) ||
        panelId.Equals(PanelShortcuts, StringComparison.OrdinalIgnoreCase) ||
        panelId.Equals(PanelButtonFactory, StringComparison.OrdinalIgnoreCase) ||
        panelId.Equals(PanelSidecar, StringComparison.OrdinalIgnoreCase) ||
        panelId.Equals(PanelDialog, StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns whether a saved layout entry already exists for <paramref name="id"/>.</summary>
    /// <param name="id">Panel window identifier.</param>
    public static bool HasSavedPanel(string id) =>
        _config.Panels.Any(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Returns the default width and height in physical pixels for a panel window.</summary>
    /// <param name="id">Panel window identifier.</param>
    public static (int Width, int Height) GetDefaultPanelSize(string id) => id.ToLowerInvariant() switch
    {
        PanelPlayer => (1000, 312),
        PanelPlaylists => (310, 440),
        PanelTracks => (664, 440),
        PanelTracker => (860, 400),
        PanelEq => (630, 300),
        PanelCulture => (560, 680),
        PanelChipLab => (640, 560),
        PanelVideo => (720, 460),
        PanelButtonFactory => (560, 520),
        PanelSettings => (500, 660),
        PanelLibraryStats => (580, 520),
        PanelPlaylistStats => (540, 450),
        PanelHistory => (540, 460),
        PanelQueue => (580, 460),
        PanelInspector => (660, 540),
        PanelPalette => (560, 450),
        PanelShortcuts => (660, 560),
        PanelNotes => (440, 420),
        PanelSidecar => (580, 500),
        PanelDialog => (460, 240),
        _ => (480, 340)
    };

    public const string ZoneTransport = "transport";
    public const string ZonePlaylistBar = "playlist-bar";
    public const string ZoneTracksBar = "tracks-bar";
    public const string ZoneVideoTransport = "video-transport";
    public const string ZonePlayerExtra = "player-extra";
    public const string ZoneCultureBar = "culture-bar";
    public const string ZoneEqBar = "eq-bar";

    static readonly Dictionary<string, ButtonActionSpec> ActionCatalog = new(StringComparer.OrdinalIgnoreCase)
    {
        ["shuffle"] = new("shuffle", "Karıştır", "Shuffle"),
        ["prev"] = new("prev", "Önceki", "Previous"),
        ["play"] = new("play", "Oynat / Duraklat", "Play / Pause", IsAccent: true),
        ["stop"] = new("stop", "Durdur", "Stop"),
        ["next"] = new("next", "Sonraki", "Next"),
        ["repeat"] = new("repeat", "Tekrar", "Repeat"),
        ["ab-loop"] = new("ab-loop", "A-B Döngü", "A-B Loop", ShowText: true),
        ["mute"] = new("mute", "Sessiz", "Mute"),
        ["add-files"] = new("add-files", "Dosya", "Files", ShowText: true, BulkOperationKind: "ingest"),
        ["add-folder"] = new("add-folder", "Klasör", "Folder", ShowText: true, BulkOperationKind: "ingest"),
        ["open-playlist"] = new("open-playlist", "Liste Aç", "Open List", ShowText: true),
        ["new-playlist"] = new("new-playlist", "Yeni Liste", "New List", ShowText: true),
        ["repair-all"] = new("repair-all", "Onar", "Repair", ShowText: true, BulkOperationKind: "guid-repair"),
        ["dedup"] = new("dedup", "Yinelenenleri Sil", "Deduplicate"),
        ["shuffle-playlist"] = new("shuffle-playlist", "Listeyi Karıştır", "Shuffle List", ShowText: true),
        ["redo-playlist"] = new("redo-playlist", "İleri Al", "Redo"),
        ["toggle-notes"] = new("toggle-notes", "Not Defteri", "Notes"),
        ["truncate-shuffle-future"] = new("truncate-shuffle-future", "Geleceği Kopar", "Clear Future"),
        ["export-m3u8"] = new("export-m3u8", "M3U8", "M3U8", ShowText: true),
        ["toggle-playlists"] = new("toggle-playlists", "Playlistler", "Playlists"),
        ["toggle-tracks"] = new("toggle-tracks", "Parçalar", "Tracks"),
        ["toggle-tracker"] = new("toggle-tracker", "Keygen Tracker", "Keygen Tracker"),
        ["toggle-eq"] = new("toggle-eq", "10-Band EQ", "10-Band EQ"),
        ["toggle-culture"] = new("toggle-culture", "Format & Kültür", "Format & Culture"),
        ["toggle-chiplab"] = new("toggle-chiplab", "Çip & Dalga Lab", "Chip & Math Lab"),
        ["always-top"] = new("always-top", "Üstte Tut", "Always on Top"),
        ["settings"] = new("settings", "Ayarlar", "Settings"),
        ["shade-mode"] = new("shade-mode", "Kompakt Şerit", "Shade Mode"),
        ["command-palette"] = new("command-palette", "Komut Paleti", "Command Palette"),
        ["add-bookmark"] = new("add-bookmark", "Yer İmi", "Bookmark"),
        ["undo-playlist"] = new("undo-playlist", "Geri Al", "Undo"),
        ["shortcuts"] = new("shortcuts", "Kısayollar", "Shortcuts"),
        ["track-inspector"] = new("track-inspector", "Parça Bilgisi", "Track Inspector"),
        ["subsong-prev"] = new("subsong-prev", "Önceki Alt-Parça", "Prev Subsong"),
        ["subsong-next"] = new("subsong-next", "Sonraki Alt-Parça", "Next Subsong"),
        ["arrange-windows"] = new("arrange-windows", "Hizala", "Arrange Windows"),
        ["random-jump"] = new("random-jump", "Rastgele Keşif", "Random Discovery"),
        ["history"] = new("history", "Geçmiş", "History"),
        ["queue-mgr"] = new("queue-mgr", "Kuyruk", "Up Next Queue", ShowText: true),
        ["named-bookmark"] = new("named-bookmark", "İsimli Yer İmi", "Named Bookmark"),
        ["analyze-loudness"] = new("analyze-loudness", "Ses Dengele", "Level Loudness", ShowText: true, BulkOperationKind: "loudness"),
        ["library-stats"] = new("library-stats", "Kütüphane Özeti", "Library Overview"),
        ["reverse-pl"] = new("reverse-pl", "Sırayı Ters Çevir", "Reverse Order"),
        ["ab-wav"] = new("ab-wav", "A-B .wav", "Export A-B .wav", ShowText: true, BulkOperationKind: "wav-export"),
        ["random-active"] = new("random-active", "Listeden Rastgele", "Random in List"),
        ["dim"] = new("dim", "DIM %25", "Studio DIM", ShowText: true),
        ["eq-cycle"] = new("eq-cycle", "EQ Ön Ayar", "Cycle EQ", ShowText: true),
        ["speed-reset"] = new("speed-reset", "Hız 1.0x", "Speed 1.0x", ShowText: true),
        ["skip-silence"] = new("skip-silence", "Sessiz Atla", "Skip Silence", ShowText: true),
        ["theme-cycle"] = new("theme-cycle", "Tema Değiştir", "Cycle Theme", ShowText: true),
        ["stop-after"] = new("stop-after", "Parça Sonu Dur", "Stop After Track", ShowText: true),
        ["focus-mode"] = new("focus-mode", "Odak Modu", "Focus Mode", ShowText: true),
        ["sleep-cycle"] = new("sleep-cycle", "Uyku Döngüsü", "Sleep Cycle", ShowText: true),
        ["waveform-toggle"] = new("waveform-toggle", "Dalga Formu", "Waveform Seek", ShowText: true),
        ["auto-rms"] = new("auto-rms", "Oto RMS", "Auto RMS", ShowText: true),
        ["toggle-video"] = new("toggle-video", "Video Oynatıcı", "Video Player"),
        ["toggle-video-maximize"] = new("toggle-video-maximize", "Video Ekranı Kapla", "Maximize Video Window"),
        ["toggle-button-factory"] = new("toggle-button-factory", "Buton Üretici", "Button Factory"),
        ["switch-upnext"] = new("switch-upnext", "Sıradakiler", "Up Next", ShowText: true),
        ["save-upnext"] = new("save-upnext", "Sıradakileri Kaydet", "Save Up Next", ShowText: true),
        ["clear-upnext"] = new("clear-upnext", "Sıradakileri Temizle", "Clear Up Next", ShowText: true),
        ["reveal-track"] = new("reveal-track", "Klasörde Göster", "Show in Explorer"),
        ["copy-track-title"] = new("copy-track-title", "Adı Kopyala", "Copy Title"),
        ["copy-track-path"] = new("copy-track-path", "Yolu Kopyala", "Copy Path"),
        ["copy-track-guid"] = new("copy-track-guid", "GUID Kopyala", "Copy GUID"),
        ["edit-track-meta"] = new("edit-track-meta", "Bilgi Düzenle", "Edit Metadata"),
        ["edit-track-note"] = new("edit-track-note", "Not / #Etiket", "Edit Note / #Tags"),
        ["export-track-wav"] = new("export-track-wav", "WAV Dışa Aktar", "Export WAV", BulkOperationKind: "wav-export"),
        ["measure-track-loudness"] = new("measure-track-loudness", "Ses Seviyesi Ölç", "Measure Loudness", BulkOperationKind: "loudness"),
        ["add-track-folder"] = new("add-track-folder", "Klasörünü Ekle", "Add Track Folder"),
        ["enqueue-track"] = new("enqueue-track", "Sıraya Ekle", "Enqueue Up Next"),
        ["play-next-track"] = new("play-next-track", "Sonraki Çal", "Play Next"),
        ["remove-track-active"] = new("remove-track-active", "Listeden Çıkar", "Remove from Playlist"),
        ["remove-track-all"] = new("remove-track-all", "Tüm Listelerden Çıkar", "Remove from All Playlists"),
        ["video-fullscreen"] = new("video-fullscreen", "Tam Ekran", "Fullscreen"),
        ["video-aspect-cycle"] = new("video-aspect-cycle", "En-Boy Oranı", "Cycle Aspect Ratio", ShowText: true),
        ["audio-dsp-cycle"] = new("audio-dsp-cycle", "Ses Profili", "Sound Enhancer Profile", ShowText: true)
    };

    static readonly object SaveLock = new();
    static readonly System.Threading.Channels.Channel<int> LayoutSaveChannel = System.Threading.Channels.Channel.CreateBounded<int>(new System.Threading.Channels.BoundedChannelOptions(1)
    {
        FullMode = System.Threading.Channels.BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = false
    });
    static readonly JsonSerializerOptions IndentedJsonOptions = new() { WriteIndented = true };
    static readonly int[] SaveRetryDelaysMs = [35, 90];
    static int _layoutSaveWorkerStarted;
    static readonly HashSet<string> OpenEphemeralPanels = new(StringComparer.OrdinalIgnoreCase);
    static WorkspaceLayoutConfig _config = BuildDefaultConfig(0, 0, 1600, 900);
    static bool _loaded;
    static bool _loadedFromDisk;
    static volatile bool _isDirty;

    public static bool CustomizeMode { get; set; }
    public static bool CloneDragMode { get; set; }
    public static WorkspaceLayoutConfig Config => _config;
    public static IReadOnlyDictionary<string, ButtonActionSpec> Actions => ActionCatalog;
    public static event Action? LayoutChanged;

    /// <summary>Loads <c>LayoutConfig.json</c> with automatic <c>.bak</c> recovery before falling back to workspace defaults.</summary>
    public static void Initialize()
    {
        if (_loaded) return;
        _loaded = true;

        string primaryPath = FilePaths.LayoutConfigFile;
        string backupPath = primaryPath + ".bak";

        if (File.Exists(primaryPath) || File.Exists(backupPath))
        {
            try
            {
                if (!File.Exists(primaryPath))
                    throw new FileNotFoundException("Primary LayoutConfig.json is missing while backup exists.", primaryPath);

                string json = ReadUtf8TextWithSharedRetry(primaryPath);
                WorkspaceLayoutConfig? loaded = JsonSerializer.Deserialize<WorkspaceLayoutConfig>(json);
                if (!TryApplyLoadedConfig(loaded, out bool fullSchema3, out bool sanitized))
                    throw new InvalidDataException("Primary LayoutConfig.json contained an empty or unrecognized layout schema.");

                _loadedFromDisk = fullSchema3;
                _isDirty = sanitized;
                if (sanitized)
                    Save();
                Log($"Loaded LayoutConfig from '{primaryPath}'; fullSchema3={fullSchema3}; sanitized={sanitized}; panels={_config.Panels.Count}", isRun: IsLogEnabled);
                return;
            }
            catch (Exception primaryEx)
            {
                LogSafely($"Primary LayoutConfig load failed ('{primaryPath}'); attempting .bak recovery: {primaryEx}", isRun: IsLogEnabled);
                if (File.Exists(backupPath))
                {
                    try
                    {
                        string backupJson = ReadUtf8TextWithSharedRetry(backupPath);
                        WorkspaceLayoutConfig? recovered = JsonSerializer.Deserialize<WorkspaceLayoutConfig>(backupJson);
                        if (!TryApplyLoadedConfig(recovered, out bool recoveredSchema3, out bool recoveredSanitized))
                            throw new InvalidDataException("Backup LayoutConfig.json.bak contained an empty or invalid schema.");

                        _loadedFromDisk = recoveredSchema3;
                        _isDirty = recoveredSanitized;
                        try
                        {
                            string? dir = Path.GetDirectoryName(primaryPath);
                            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                            File.Copy(backupPath, primaryPath, overwrite: true);
                        }
                        catch (Exception restoreEx)
                        {
                            _isDirty = true;
                            LogSafely($"Recovered LayoutConfig in memory from '{backupPath}', but restoring primary file failed: {restoreEx}", isRun: IsLogEnabled);
                        }
                        if (recoveredSanitized)
                            Save();

                        LogSafely($"Recovered LayoutConfig from backup '{backupPath}'; panels={_config.Panels.Count}; presets={_config.SavedPresets.Count}", isRun: IsLogEnabled);
                        return;
                    }
                    catch (Exception backupEx)
                    {
                        LogSafely($"Backup LayoutConfig recovery failed ('{backupPath}'); falling back to default layout: {new AggregateException(primaryEx, backupEx)}", isRun: IsLogEnabled);
                    }
                }
            }
        }

        _loadedFromDisk = false;
        _isDirty = false;
        _config = BuildDefaultConfig(0, 0, 1600, 900);
    }

    static readonly string[] LegacyDefaultVideoTransportActionIds =
        ["prev", "play", "stop", "next", "repeat", "mute", "video-fullscreen"];

    static bool TryApplyLoadedConfig(WorkspaceLayoutConfig? loaded, out bool isFullSchema3, out bool sanitized)
    {
        isFullSchema3 = false;
        sanitized = false;
        if (loaded is null) return false;

        if (loaded.SchemaVersion >= 3 && loaded.Panels is { Count: >= 3 } && loaded.Zones is { Count: >= 3 })
        {
            loaded.Panels.RemoveAll(static p =>
                p.Id.Equals(PanelInspector, StringComparison.OrdinalIgnoreCase) ||
                p.Id.Equals(PanelSidecar, StringComparison.OrdinalIgnoreCase));
            loaded.Zones = new Dictionary<string, List<ToolbarButtonItem>>(loaded.Zones, StringComparer.OrdinalIgnoreCase);
            if (SanitizeLegacyVideoTransportZone(loaded.Zones))
                sanitized = true;
            loaded.SavedPresets ??= [];
            foreach (var preset in loaded.SavedPresets)
            {
                preset.Panels ??= [];
                preset.Panels.RemoveAll(static p =>
                    p.Id.Equals(PanelInspector, StringComparison.OrdinalIgnoreCase) ||
                    p.Id.Equals(PanelSidecar, StringComparison.OrdinalIgnoreCase));
                preset.Zones = preset.Zones is null
                    ? new Dictionary<string, List<ToolbarButtonItem>>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, List<ToolbarButtonItem>>(preset.Zones, StringComparer.OrdinalIgnoreCase);
                if (SanitizeLegacyVideoTransportZone(preset.Zones))
                    sanitized = true;
            }
            _config = loaded;
            isFullSchema3 = true;
            return true;
        }

        if (loaded.Zones is { Count: >= 3 })
        {
            // Preserve customized toolbar zones and presets when upgrading SchemaVersion 2 -> 3 stage CSS coordinates
            var upgraded = BuildDefaultConfig(0, 0, 1600, 900);
            upgraded.Zones = new Dictionary<string, List<ToolbarButtonItem>>(loaded.Zones, StringComparer.OrdinalIgnoreCase);
            if (SanitizeLegacyVideoTransportZone(upgraded.Zones))
                sanitized = true;
            upgraded.SavedPresets = loaded.SavedPresets ?? [];
            foreach (var preset in upgraded.SavedPresets)
            {
                if (preset.Zones is not null && SanitizeLegacyVideoTransportZone(preset.Zones))
                    sanitized = true;
            }
            _config = upgraded;
            return true;
        }

        return false;
    }

    static bool SanitizeLegacyVideoTransportZone(Dictionary<string, List<ToolbarButtonItem>> zones)
    {
        if (!zones.TryGetValue(ZoneVideoTransport, out var items) || items is null || items.Count != LegacyDefaultVideoTransportActionIds.Length)
            return false;

        for (int i = 0; i < LegacyDefaultVideoTransportActionIds.Length; i++)
        {
            if (!string.Equals(items[i].ActionId, LegacyDefaultVideoTransportActionIds[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        zones[ZoneVideoTransport] = BuildDefaultVideoTransportButtons();
        return true;
    }

    static string ReadUtf8TextWithSharedRetry(string path)
    {
        try
        {
            return File.ReadAllText(path, Encoding.UTF8);
        }
        catch (IOException ioEx)
        {
            LogSafely($"Shared read fallback triggered for '{path}' after IOException: {ioEx.Message}", isRun: IsLogEnabled);
            Thread.Sleep(25);
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
    }

    public static bool HasSavedOsLayout() =>
        _loadedFromDisk && File.Exists(FilePaths.LayoutConfigFile) && _config.SchemaVersion >= 3;

    /// <summary>Returns whether a panel window is currently open on the desktop stage.</summary>
    /// <param name="panelId">Panel identifier.</param>
    public static bool IsPanelOpen(string panelId)
    {
        string norm = NormalizePanelIdRaw(panelId);
        if (norm.Equals(PanelPlayer, StringComparison.OrdinalIgnoreCase))
            return true;
        if (IsEphemeralPanel(norm))
            return OpenEphemeralPanels.Contains(norm);
        return GetPanel(norm).Visible;
    }

    /// <summary>Opens or closes a persistent or ephemeral panel on the single transparent stage and notifies listeners.</summary>
    /// <param name="panelId">Panel identifier.</param>
    /// <param name="open">True to open; false to close.</param>
    public static void SetPanelOpen(string panelId, bool open)
    {
        string norm = open ? NormalizePanelId(panelId) : NormalizePanelIdRaw(panelId);
        if (norm.Equals(PanelPlayer, StringComparison.OrdinalIgnoreCase))
            return;

        if (IsEphemeralPanel(norm))
        {
            bool hadSaved = HasSavedPanel(norm);
            bool changed = open ? OpenEphemeralPanels.Add(norm) : OpenEphemeralPanels.Remove(norm);
            if (open)
            {
                var p = GetPanel(norm);
                if (!hadSaved || OverlapsExistingOpenPanel(norm, p.X, p.Y))
                    PlacePanelWithoutOverlap(p, norm);
                Platform.WindowHostBridge.RequestBringPanelToFront(norm);
            }
            if (changed)
            {
                NotifyChanged();
                Platform.WindowHostBridge.RaiseOpenWindowsChanged();
            }
            return;
        }

        bool hadSavedPersistent = HasSavedPanel(norm);
        bool wasVisible = GetPanel(norm).Visible;
        if (open && !wasVisible && !IsCorePanel(norm))
        {
            var p = GetPanel(norm);
            if (!hadSavedPersistent || OverlapsExistingOpenPanel(norm, p.X, p.Y))
                PlacePanelWithoutOverlap(p, norm);
        }
        SetPanelVisible(norm, open);
        if (open)
            Platform.WindowHostBridge.RequestBringPanelToFront(norm);
        Platform.WindowHostBridge.RaiseOpenWindowsChanged();
    }

    /// <summary>Returns all currently open panel IDs in render order.</summary>
    public static IReadOnlyList<string> GetOpenPanelIds()
    {
        List<string> open = [];
        foreach (string id in AllPanels)
        {
            if (IsPanelOpen(id))
                open.Add(id);
        }
        return open;
    }

    static string NormalizePanelIdRaw(string panelId)
    {
        if (string.IsNullOrWhiteSpace(panelId)) return PanelPlayer;
        if (panelId.Equals(PanelQueue, StringComparison.OrdinalIgnoreCase))
            return PanelTracks;
        if (panelId.Equals(PanelInspector, StringComparison.OrdinalIgnoreCase) ||
            panelId.Equals(PanelSidecar, StringComparison.OrdinalIgnoreCase))
            return PanelCulture;
        return panelId;
    }

    public static PanelBoxLayout GetPanel(string id)
    {
        id = NormalizePanelId(id);
        var found = _config.Panels.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (found is not null) return found;
        var (w, h) = GetDefaultPanelSize(id);
        bool defaultVisible = id.Equals(PanelPlayer, StringComparison.OrdinalIgnoreCase)
            || id.Equals(PanelPlaylists, StringComparison.OrdinalIgnoreCase)
            || id.Equals(PanelTracks, StringComparison.OrdinalIgnoreCase);
        var created = new PanelBoxLayout { Id = id, X = 180, Y = 140, Width = w, Height = h, Visible = defaultVisible };
        _config.Panels.Add(created);
        return created;
    }

    public static List<ToolbarButtonItem> GetZoneButtons(string zoneId)
    {
        if (!_config.Zones.TryGetValue(zoneId, out var list))
        {
            list = zoneId.Equals(ZoneVideoTransport, StringComparison.OrdinalIgnoreCase)
                ? BuildDefaultVideoTransportButtons()
                : [];
            _config.Zones[zoneId] = list;
        }
        return list;
    }

    /// <summary>Resolves a built-in toolbar action spec or a dynamic custom button / live badge spec.</summary>
    /// <param name="actionId">Action identifier.</param>
    /// <param name="spec">Resolved action specification when found.</param>
    /// <returns><see langword="true"/> when <paramref name="actionId"/> exists in the built-in or dynamic catalog.</returns>
    public static bool TryGetActionSpec(string? actionId, out ButtonActionSpec spec)
    {
        if (!string.IsNullOrWhiteSpace(actionId) && ActionCatalog.TryGetValue(actionId, out var builtIn) && builtIn is not null)
        {
            spec = builtIn;
            return true;
        }
        return CustomButtonCatalog.TryResolveDynamicSpec(actionId, out spec);
    }

    /// <summary>Removes every toolbar instance matching <paramref name="actionId"/> across all configured zones.</summary>
    /// <param name="actionId">Action identifier to purge.</param>
    public static void PurgeActionFromAllZones(string actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId)) return;
        bool changed = false;
        foreach (var list in _config.Zones.Values)
        {
            if (list.RemoveAll(b => string.Equals(b.ActionId, actionId, StringComparison.OrdinalIgnoreCase)) > 0)
                changed = true;
        }
        if (changed)
        {
            ScheduleSave();
            NotifyChanged();
        }
    }

    public static void SetCustomizeMode(bool enabled)
    {
        CustomizeMode = enabled;
        if (!enabled) CloneDragMode = false;
        NotifyChanged();
    }

    public static void SetCloneDragMode(bool enabled)
    {
        CloneDragMode = enabled;
        NotifyChanged();
    }

    public static void SaveLayoutPreset(string name)
    {
        string clean = string.IsNullOrWhiteSpace(name) ? $"Profil {_config.SavedPresets.Count + 1}" : name.Trim();
        _config.SavedPresets.RemoveAll(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase));
        var snap = new LayoutPresetSnapshot
        {
            Name = clean,
            Panels = [.. _config.Panels.Select(p => new PanelBoxLayout { Id = p.Id, X = p.X, Y = p.Y, Width = p.Width, Height = p.Height, Visible = p.Visible })],
            Zones = _config.Zones.ToDictionary(
                kv => kv.Key,
                kv => kv.Value.Select(b => new ToolbarButtonItem { InstanceId = b.InstanceId, ActionId = b.ActionId }).ToList(),
                StringComparer.OrdinalIgnoreCase)
        };
        _config.SavedPresets.Add(snap);
        ScheduleSave();
        NotifyChanged();
    }

    public static bool ApplyLayoutPreset(string name)
    {
        var snap = _config.SavedPresets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (snap is null) return false;
        _config.Panels = [.. snap.Panels.Select(p => new PanelBoxLayout { Id = p.Id, X = p.X, Y = p.Y, Width = p.Width, Height = p.Height, Visible = p.Visible })];
        _config.Zones = snap.Zones.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.Select(b => new ToolbarButtonItem { InstanceId = b.InstanceId, ActionId = b.ActionId }).ToList(),
            StringComparer.OrdinalIgnoreCase);
        ScheduleSave();
        NotifyChanged();
        return true;
    }

    public static bool DeleteLayoutPreset(string name)
    {
        int removed = _config.SavedPresets.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (removed > 0) { ScheduleSave(); NotifyChanged(); }
        return removed > 0;
    }

    public static void UpdatePanelBounds(string panelId, double x, double y, double w, double h, bool save = true)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(w) || !double.IsFinite(h)) return;
        string norm = NormalizePanelIdRaw(panelId);
        var p = GetPanel(norm);
        p.X = Math.Round(x);
        p.Y = Math.Round(y);
        p.Width = Math.Round(Math.Max(240, w));
        p.Height = Math.Round(Math.Max(44, h));
        if (save) ScheduleSave();
        else _isDirty = true;
    }

    public static void SetPanelVisible(string panelId, bool visible)
    {
        var p = GetPanel(panelId);
        if (p.Visible == visible) return;
        p.Visible = visible;
        ScheduleSave();
        NotifyChanged();
    }

    /// <summary>Moves or clones (when copy == true) any button between any zones — including across separate OS windows.</summary>
    public static void MoveOrCloneButton(string sourceZone, string instanceId, string targetZone, int targetIndex, bool copy)
    {
        var srcList = GetZoneButtons(sourceZone);
        int srcIdx = srcList.FindIndex(b => b.InstanceId == instanceId);
        if (srcIdx < 0) return;

        var srcItem = srcList[srcIdx];
        var dstList = GetZoneButtons(targetZone);

        if (copy)
        {
            var clone = new ToolbarButtonItem { ActionId = srcItem.ActionId };
            int idx = Math.Clamp(targetIndex, 0, dstList.Count);
            dstList.Insert(idx, clone);
        }
        else
        {
            srcList.RemoveAt(srcIdx);
            if (string.Equals(sourceZone, targetZone, StringComparison.OrdinalIgnoreCase) && srcIdx < targetIndex)
                targetIndex--;
            int idx = Math.Clamp(targetIndex, 0, dstList.Count);
            dstList.Insert(idx, srcItem);
        }

        ScheduleSave();
        NotifyChanged();
    }

    /// <summary>Places a newly dragged action into <paramref name="targetZone"/> or moves/clones an existing zone instance.</summary>
    /// <param name="sourceZone">Origin toolbar zone ID, or empty when dragged from a menu, factory, or live badge.</param>
    /// <param name="instanceId">Existing button instance ID when moving or cloning from a toolbar zone.</param>
    /// <param name="actionId">Action identifier to insert when not dragging an existing toolbar instance.</param>
    /// <param name="targetZone">Destination toolbar zone ID.</param>
    /// <param name="targetIndex">Zero-based insertion index inside <paramref name="targetZone"/>.</param>
    /// <param name="copy"><see langword="true"/> to clone instead of moving an existing zone button.</param>
    public static void PlaceOrMoveButton(string sourceZone, string instanceId, string actionId, string targetZone, int targetIndex, bool copy)
    {
        if (!string.IsNullOrWhiteSpace(sourceZone) &&
            !string.IsNullOrWhiteSpace(instanceId) &&
            GetZoneButtons(sourceZone).Any(b => b.InstanceId == instanceId))
        {
            MoveOrCloneButton(sourceZone, instanceId, targetZone, targetIndex, copy);
            return;
        }

        if (!TryGetActionSpec(actionId, out _))
            return;

        var dstList = GetZoneButtons(targetZone);
        int idx = targetIndex < 0 ? dstList.Count : Math.Clamp(targetIndex, 0, dstList.Count);
        dstList.Insert(idx, new ToolbarButtonItem { ActionId = actionId });
        ScheduleSave();
        NotifyChanged();
    }

    public static void AddButton(string targetZone, string actionId, int targetIndex = -1)
    {
        if (!TryGetActionSpec(actionId, out _)) return;
        var list = GetZoneButtons(targetZone);
        int idx = targetIndex < 0 ? list.Count : Math.Clamp(targetIndex, 0, list.Count);
        list.Insert(idx, new ToolbarButtonItem { ActionId = actionId });
        ScheduleSave();
        NotifyChanged();
    }

    public static void StepButton(string zoneId, string instanceId, int delta)
    {
        var list = GetZoneButtons(zoneId);
        int idx = list.FindIndex(b => b.InstanceId == instanceId);
        if (idx < 0) return;
        int next = Math.Clamp(idx + delta, 0, list.Count - 1);
        if (next == idx) return;
        var item = list[idx];
        list.RemoveAt(idx);
        list.Insert(next, item);
        ScheduleSave();
        NotifyChanged();
    }

    public static void RemoveButton(string zoneId, string instanceId)
    {
        var list = GetZoneButtons(zoneId);
        if (list.RemoveAll(b => b.InstanceId == instanceId) > 0)
        {
            ScheduleSave();
            NotifyChanged();
        }
    }

    public static void ResetZonesToDefault()
    {
        _config.Zones = BuildDefaultZones();
        ScheduleSave();
        NotifyChanged();
    }

    static bool IsCorePanel(string id) =>
        id.Equals(PanelPlayer, StringComparison.OrdinalIgnoreCase) ||
        id.Equals(PanelPlaylists, StringComparison.OrdinalIgnoreCase) ||
        id.Equals(PanelTracks, StringComparison.OrdinalIgnoreCase);

    static bool OverlapsExistingOpenPanel(string targetId, double x, double y)
    {
        foreach (string otherId in GetOpenPanelIds())
        {
            if (otherId.Equals(targetId, StringComparison.OrdinalIgnoreCase)) continue;
            var o = GetPanel(otherId);
            if (Math.Abs(o.X - x) < 28 && Math.Abs(o.Y - y) < 28)
                return true;
        }
        return false;
    }

    static void PlacePanelWithoutOverlap(PanelBoxLayout panel, string panelId)
    {
        int stageW = Math.Max(800, Platform.WindowHostBridge.StageCssWidth);
        int stageH = Math.Max(600, Platform.WindowHostBridge.StageCssHeight);
        double maxX = Math.Max(16, stageW - panel.Width - 16);
        double maxY = Math.Max(16, stageH - panel.Height - 16);

        if (panelId.Equals(PanelDialog, StringComparison.OrdinalIgnoreCase) ||
            panelId.Equals(PanelPalette, StringComparison.OrdinalIgnoreCase))
        {
            panel.X = Math.Clamp(Math.Round((stageW - panel.Width) / 2.0), 16, maxX);
            panel.Y = Math.Clamp(Math.Round((stageH - panel.Height) / 2.6), 16, maxY);
            return;
        }

        var player = GetPanel(PanelPlayer);
        double rightSlotX = player.X + player.Width + 10;
        List<(double X, double Y)> candidates = [];
        if (rightSlotX + panel.Width <= stageW - 12)
        {
            candidates.Add((rightSlotX, Math.Clamp(player.Y, 16, maxY)));
            candidates.Add((rightSlotX, Math.Clamp(player.Y + 260, 16, maxY)));
        }
        double baseCx = Math.Clamp((stageW - panel.Width) / 2.0, 20, maxX);
        double baseCy = Math.Clamp((stageH - panel.Height) / 2.0, 20, maxY);
        for (int step = 0; step < 8; step++)
        {
            candidates.Add((Math.Clamp(baseCx + step * 34, 16, maxX), Math.Clamp(baseCy + step * 30, 16, maxY)));
            candidates.Add((Math.Clamp(baseCx - step * 34, 16, maxX), Math.Clamp(baseCy + step * 30, 16, maxY)));
        }

        foreach (var cand in candidates)
        {
            if (!OverlapsExistingOpenPanel(panelId, cand.X, cand.Y))
            {
                panel.X = Math.Round(cand.X);
                panel.Y = Math.Round(cand.Y);
                return;
            }
        }
        panel.X = Math.Round(baseCx);
        panel.Y = Math.Round(baseCy);
    }

    /// <summary>Computes crisp, aligned desktop coordinates for all modular OS windows inside the monitor work area.</summary>
    public static void ResetPanelsForWorkArea(int workX, int workY, int workW, int workH, bool resetZones = false)
    {
        var fresh = BuildDefaultConfig(workX, workY, workW, workH);
        _config.SchemaVersion = 3;
        _config.Panels = fresh.Panels;
        if (resetZones || _config.Zones.Count < 3)
            _config.Zones = fresh.Zones;
        Save();
        NotifyChanged();
    }

    /// <summary>Tiles and arranges every currently open panel inside the monitor work area without closing or overlapping auxiliary windows.</summary>
    public static void ArrangeOpenPanelsForWorkArea(int workX, int workY, int workW, int workH)
    {
        const int gap = 8;
        const int margin = 14;
        int usableW = Math.Max(640, workW - margin * 2);
        int usableH = Math.Max(480, workH - margin * 2);

        List<string> openAux = GetOpenPanelIds()
            .Where(id => !IsCorePanel(id)
                && !id.Equals(PanelDialog, StringComparison.OrdinalIgnoreCase)
                && !id.Equals(PanelPalette, StringComparison.OrdinalIgnoreCase))
            .ToList();

        bool playlistsOpen = IsPanelOpen(PanelPlaylists);
        bool tracksOpen = IsPanelOpen(PanelTracks);

        int mainW = openAux.Count == 0
            ? Math.Clamp((int)(usableW * 0.68), 860, Math.Min(1160, usableW))
            : Math.Clamp((int)(usableW * (openAux.Count >= 4 ? 0.50 : 0.56)), 640, Math.Max(640, usableW - 340));
        int playerH = Math.Clamp(312, 260, Math.Max(260, usableH / 2));
        int lowerH = Math.Clamp(usableH - playerH - gap, 260, Math.Max(320, usableH - playerH - gap));
        int totalMainH = (playlistsOpen || tracksOpen) ? (playerH + gap + lowerH) : playerH;
        int originX = openAux.Count == 0 ? workX + margin + Math.Max(0, (usableW - mainW) / 2) : workX + margin;
        int originY = workY + margin + Math.Max(0, (usableH - totalMainH) / 2);

        var player = GetPanel(PanelPlayer);
        player.X = originX;
        player.Y = originY;
        player.Width = mainW;
        player.Height = playerH;
        player.Visible = true;

        int lowerY = originY + playerH + gap;
        if (playlistsOpen && tracksOpen)
        {
            int plW = Math.Clamp((int)(mainW * 0.30), 250, 330);
            var pl = GetPanel(PanelPlaylists);
            pl.X = originX; pl.Y = lowerY; pl.Width = plW; pl.Height = lowerH; pl.Visible = true;
            var tr = GetPanel(PanelTracks);
            tr.X = originX + plW + gap; tr.Y = lowerY; tr.Width = Math.Max(320, mainW - plW - gap); tr.Height = lowerH; tr.Visible = true;
        }
        else if (playlistsOpen)
        {
            var pl = GetPanel(PanelPlaylists);
            pl.X = originX; pl.Y = lowerY; pl.Width = mainW; pl.Height = lowerH; pl.Visible = true;
        }
        else if (tracksOpen)
        {
            var tr = GetPanel(PanelTracks);
            tr.X = originX; tr.Y = lowerY; tr.Width = mainW; tr.Height = lowerH; tr.Visible = true;
        }

        if (openAux.Count > 0)
        {
            int auxX = originX + mainW + gap;
            int auxW = Math.Max(280, workX + workW - margin - auxX);
            int cols = openAux.Count >= 4 && auxW >= 620 ? 2 : 1;
            int rows = (int)Math.Ceiling(openAux.Count / (double)cols);
            int cellW = Math.Max(260, (auxW - gap * (cols - 1)) / cols);
            int cellH = Math.Max(200, (usableH - gap * (rows - 1)) / rows);

            for (int i = 0; i < openAux.Count; i++)
            {
                int col = i % cols;
                int row = i / cols;
                var aux = GetPanel(openAux[i]);
                aux.X = auxX + col * (cellW + gap);
                aux.Y = workY + margin + row * (cellH + gap);
                aux.Width = cellW;
                aux.Height = cellH;
            }
        }

        ScheduleSave();
        NotifyChanged();
    }

    /// <summary>Enqueues a coalesced background save of <c>LayoutConfig.json</c> off the UI thread via a bounded single-reader <see cref="System.Threading.Channels.Channel{T}"/>.</summary>
    /// <param name="coalesceMs">Quiet coalescing window in milliseconds before writing to disk.</param>
    public static void ScheduleSave(int coalesceMs = 200)
    {
        _isDirty = true;
        if (Interlocked.CompareExchange(ref _layoutSaveWorkerStarted, 1, 0) == 0)
            _ = Task.Run(RunLayoutSaveChannelLoopAsync);
        LayoutSaveChannel.Writer.TryWrite(Math.Clamp(coalesceMs, 20, 3000));
    }

    static async Task RunLayoutSaveChannelLoopAsync()
    {
        var reader = LayoutSaveChannel.Reader;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            int delayMs = 200;
            while (reader.TryRead(out int requestedDelay))
                delayMs = requestedDelay;

            await Task.Delay(delayMs).ConfigureAwait(false);
            while (reader.TryRead(out _)) { }

            if (_isDirty)
                await FlushScheduledLayoutSaveAsync().ConfigureAwait(false);
        }
    }

    static async Task FlushScheduledLayoutSaveAsync()
    {
        var result = await RunSafelyAsync(async cancellationToken =>
        {
            await Resilience.ExecuteResilientlyAsync(
                token => Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    SaveCore(throwOnFailure: true);
                }, token),
                shouldRetry: static exception => exception is IOException or UnauthorizedAccessException,
                cancellationToken: cancellationToken,
                retryCount: 2,
                attemptTimeout: TimeSpan.FromSeconds(4),
                totalTimeout: TimeSpan.FromSeconds(12),
                retryDelay: TimeSpan.FromMilliseconds(120),
                operationName: "PersistLayoutConfigBackground").ConfigureAwait(false);
        }, operationName: "FlushScheduledLayoutSaveAsync").ConfigureAwait(false);

        if (!result.Succeeded)
        {
            _isDirty = true;
            Platform.DialogWindowState.ReportOperationError(new Platform.OperationErrorReport(
                ErrorKey: "layout-save",
                Title: Strings.ErrorLayoutSaveFailedTitle,
                UserMessage: Strings.ErrorLayoutSaveFailedMessage,
                TargetPath: FilePaths.LayoutConfigFile,
                TechnicalDetail: result.Error?.ToString(),
                RetryAction: static () => FlushScheduledLayoutSaveAsync()));
        }
    }

    /// <summary>Flushes any unsaved in-memory panel bounds or layout changes to disk synchronously during shutdown.</summary>
    public static void FlushPendingSaves()
    {
        while (LayoutSaveChannel.Reader.TryRead(out _)) { }
        if (!_isDirty) return;
        Save();
    }

    /// <summary>Persists <c>LayoutConfig.json</c> atomically via <c>.tmp</c> -&gt; <c>.bak</c> -&gt; <c>File.Move</c> with nested sharing-violation backoff and direct <see cref="FileStream"/> recovery.</summary>
    public static void Save() => SaveCore(throwOnFailure: false);

    static void SaveCore(bool throwOnFailure)
    {
        lock (SaveLock)
        {
            _isDirty = true;
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            string targetPath = FilePaths.LayoutConfigFile;
            string tmpPath = targetPath + ".tmp";
            string bakPath = targetPath + ".bak";
            string? dir = Path.GetDirectoryName(targetPath);
            byte[] utf8Bytes = JsonSerializer.SerializeToUtf8Bytes(_config, IndentedJsonOptions);

            try
            {
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                WriteBytesFlushed(tmpPath, utf8Bytes);
                TryBackupExistingTarget(targetPath, bakPath);
                File.Move(tmpPath, targetPath, overwrite: true);
                _loadedFromDisk = true;
                _isDirty = false;
            }
            catch (Exception primarySaveEx)
            {
                LogSafely($"LayoutConfig atomic save attempt 1 failed ('{targetPath}'); retrying with directory verification and backoff: {primarySaveEx}", isRun: IsLogEnabled);
                try
                {
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);

                    Exception? lastMoveEx = null;
                    bool moved = false;
                    for (int i = 0; i < SaveRetryDelaysMs.Length; i++)
                    {
                        Thread.Sleep(SaveRetryDelaysMs[i]);
                        try
                        {
                            if (!File.Exists(tmpPath) || new FileInfo(tmpPath).Length != utf8Bytes.Length)
                                WriteBytesFlushed(tmpPath, utf8Bytes);

                            TryBackupExistingTarget(targetPath, bakPath);
                            File.Move(tmpPath, targetPath, overwrite: true);
                            moved = true;
                            break;
                        }
                        catch (Exception retryStepEx)
                        {
                            lastMoveEx = retryStepEx;
                        }
                    }

                    if (!moved)
                        throw lastMoveEx ?? primarySaveEx;

                    _loadedFromDisk = true;
                    _isDirty = false;
                    LogSafely($"LayoutConfig save recovered via backoff File.Move ('{targetPath}'); elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
                }
                catch (Exception retryEx)
                {
                    LogSafely($"LayoutConfig backoff File.Move failed ('{targetPath}'); attempting direct FileStream fallback: {retryEx}", isRun: IsLogEnabled);
                    try
                    {
                        if (!string.IsNullOrEmpty(dir))
                            Directory.CreateDirectory(dir);

                        TryBackupExistingTarget(targetPath, bakPath);
                        using var directFs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                        directFs.Write(utf8Bytes, 0, utf8Bytes.Length);
                        directFs.Flush(flushToDisk: true);
                        _loadedFromDisk = true;
                        _isDirty = false;
                        LogSafely($"LayoutConfig save recovered via direct FileStream write ('{targetPath}'); elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
                    }
                    catch (Exception directEx)
                    {
                        var aggregate = new AggregateException("All LayoutConfig save recovery paths failed.", primarySaveEx, retryEx, directEx);
                        LogSafely($"All LayoutConfig save recovery paths failed ('{targetPath}'): {aggregate}", isRun: IsLogEnabled);
                        if (throwOnFailure)
                            throw aggregate;
                    }
                }
            }
            finally
            {
                sw.Stop();
            }
        }
    }

    static void WriteBytesFlushed(string path, byte[] bytes)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        fs.Write(bytes, 0, bytes.Length);
        fs.Flush(flushToDisk: true);
    }

    static void TryBackupExistingTarget(string targetPath, string bakPath)
    {
        if (!File.Exists(targetPath)) return;
        try
        {
            if (new FileInfo(targetPath).Length > 2)
                File.Copy(targetPath, bakPath, overwrite: true);
        }
        catch (IOException)
        {
            try
            {
                Thread.Sleep(20);
                if (File.Exists(targetPath) && new FileInfo(targetPath).Length > 2)
                    File.Copy(targetPath, bakPath, overwrite: true);
            }
            catch (Exception retryBakEx)
            {
                LogSafely($"LayoutConfig .bak snapshot skipped due to lock ('{bakPath}'): {retryBakEx.Message}", isRun: IsLogEnabled);
            }
        }
        catch (Exception bakEx)
        {
            LogSafely($"LayoutConfig .bak snapshot skipped ('{bakPath}'): {bakEx.Message}", isRun: IsLogEnabled);
        }
    }

    static WorkspaceLayoutConfig BuildDefaultConfig(int workX, int workY, int workW, int workH)
    {
        const int gap = 6;
        int deckW = Math.Clamp((int)(workW * 0.64), 900, 1140);
        int playerH = 312;
        int lowerH = Math.Clamp((int)(workH * 0.50), 390, 480);
        int totalH = playerH + gap + lowerH;

        int originX = workX + Math.Max(20, (workW - deckW) / 2);
        int originY = workY + Math.Max(20, (workH - totalH) / 2);

        int plW = Math.Clamp((int)(deckW * 0.29), 286, 336);
        int tracksW = deckW - plW - gap;
        int lowerY = originY + playerH + gap;

        int trkW = Math.Min(860, workW - 60);
        int trkH = 400;
        int eqW = 630;
        int eqH = 300;
        int culW = Math.Clamp(workW - 60, 260, 560);
        int culH = Math.Clamp(workH - 60, 260, 680);
        int labW = Math.Clamp(workW - 60, 260, 640);
        int labH = Math.Clamp(workH - 60, 260, 560);
        int setW = 500;
        int setH = 660;

        return new WorkspaceLayoutConfig
        {
            SchemaVersion = 3,
            Panels =
            [
                new() { Id = PanelPlayer, X = originX, Y = originY, Width = deckW, Height = playerH, Visible = true },
                new() { Id = PanelPlaylists, X = originX, Y = lowerY, Width = plW, Height = lowerH, Visible = true },
                new() { Id = PanelTracks, X = originX + plW + gap, Y = lowerY, Width = tracksW, Height = lowerH, Visible = true },
                new() { Id = PanelTracker, X = originX + 36, Y = lowerY + 24, Width = trkW, Height = trkH, Visible = false },
                new() { Id = PanelEq, X = originX + deckW - eqW - 12, Y = originY + 34, Width = eqW, Height = eqH, Visible = false },
                new() { Id = PanelCulture, X = originX + Math.Max(0, deckW - culW), Y = originY + 28, Width = culW, Height = culH, Visible = false },
                new() { Id = PanelChipLab, X = originX + 24, Y = originY + 48, Width = labW, Height = labH, Visible = false },
                new() { Id = PanelVideo, X = workX + Math.Max(20, (workW - 720) / 2), Y = workY + Math.Max(20, (workH - 460) / 2), Width = 720, Height = 460, Visible = false },
                new() { Id = PanelSettings, X = workX + (workW - setW) / 2, Y = workY + (workH - setH) / 2, Width = setW, Height = setH, Visible = false }
            ],
            Zones = BuildDefaultZones()
        };
    }

    static Dictionary<string, List<ToolbarButtonItem>> BuildDefaultZones() => new(StringComparer.OrdinalIgnoreCase)
    {
        [ZoneTransport] =
        [
            new() { ActionId = "shuffle" },
            new() { ActionId = "prev" },
            new() { ActionId = "play" },
            new() { ActionId = "stop" },
            new() { ActionId = "next" },
            new() { ActionId = "repeat" },
            new() { ActionId = "ab-loop" }
        ],
        [ZonePlaylistBar] =
        [
            new() { ActionId = "new-playlist" },
            new() { ActionId = "open-playlist" },
            new() { ActionId = "repair-all" }
        ],
        [ZoneTracksBar] =
        [
            new() { ActionId = "add-files" },
            new() { ActionId = "add-folder" },
            new() { ActionId = "dedup" },
            new() { ActionId = "export-m3u8" }
        ],
        [ZoneVideoTransport] = BuildDefaultVideoTransportButtons()
    };

    static List<ToolbarButtonItem> BuildDefaultVideoTransportButtons() =>
    [
        new() { ActionId = "prev" },
        new() { ActionId = "play" },
        new() { ActionId = "stop" },
        new() { ActionId = "next" },
        new() { ActionId = "repeat" }
    ];

    static void NotifyChanged()
    {
        try { LayoutChanged?.Invoke(); }
        catch (Exception ex) { Log($"LayoutChanged handler failed: {ex.Message}", isRun: IsLogEnabled); }
        Events.MainEvents.NotifyLayoutChanged();
    }
}
