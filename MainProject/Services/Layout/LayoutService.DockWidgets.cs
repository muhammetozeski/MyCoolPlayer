using System.Text.Json;
using MyCoolPlayer.MainProject.Infrastructure;

namespace MyCoolPlayer.MainProject.Services.Layout;

/// <summary>Catalog definition for a cross-panel draggable, snappable UI widget.</summary>
/// <param name="WidgetId">Unique widget identifier.</param>
/// <param name="LabelTr">Turkish label shown in Customize Mode and widget menus.</param>
/// <param name="LabelEn">English label shown in Customize Mode and widget menus.</param>
/// <param name="DefaultZoneId">Default container zone where this widget snaps.</param>
public sealed record UiDockWidgetSpec(string WidgetId, string LabelTr, string LabelEn, string DefaultZoneId);

public static partial class LayoutService
{
    public const string PanelNotes = "notes";

    public const string DockPlayerStage = "dock-player-stage";
    public const string DockTransportLeft = "dock-transport-left";
    public const string DockInspectorMeta = "dock-inspector-meta";
    public const string DockTracksBar = "dock-tracks-bar";

    public const string WidgetGuid = "widget-guid";
    public const string WidgetPassport = "widget-passport";
    public const string WidgetChipBadge = "widget-chip-badge";
    public const string WidgetSpeed = "widget-speed";
    public const string WidgetShuffleFuture = "widget-shuffle-future";
    public const string WidgetQueue = "widget-queue";
    public const string WidgetHistory = "widget-history";
    public const string WidgetNotes = "widget-notes";
    public const string WidgetSleep = "widget-sleep";
    public const string WidgetPalette = "widget-palette";
    public const string WidgetShortcuts = "widget-shortcuts";

    static readonly Dictionary<string, UiDockWidgetSpec> DockWidgetCatalog = new(StringComparer.OrdinalIgnoreCase)
    {
        [WidgetGuid] = new(WidgetGuid, "GUID Kutucuğu", "GUID Box", DockInspectorMeta),
        [WidgetPassport] = new(WidgetPassport, "Format Rozeti", "Format Badge", DockTransportLeft),
        [WidgetChipBadge] = new(WidgetChipBadge, "Çip Kanal Rozeti", "Chip Channel Badge", DockTransportLeft),
        [WidgetSpeed] = new(WidgetSpeed, "Oynatma Hızı", "Playback Speed", DockTransportLeft),
        [WidgetShuffleFuture] = new(WidgetShuffleFuture, "Geleceği Kopar", "Clear Future", DockTransportLeft),
        [WidgetQueue] = new(WidgetQueue, "Sıradaki Kuyruk", "Up Next Queue", DockTransportLeft),
        [WidgetHistory] = new(WidgetHistory, "Geçmiş", "History", DockTransportLeft),
        [WidgetNotes] = new(WidgetNotes, "Not Defteri", "Scratchpad Notes", DockTransportLeft),
        [WidgetSleep] = new(WidgetSleep, "Uyku Zamanlayıcı", "Sleep Timer", DockTransportLeft),
        [WidgetPalette] = new(WidgetPalette, "Komut Paleti", "Command Palette", DockTransportLeft),
        [WidgetShortcuts] = new(WidgetShortcuts, "Kısayollar", "Shortcuts", DockTransportLeft),
    };

    static readonly Lock DockLock = new();
    static Dictionary<string, List<string>>? _dockZones;
    static string? _draggingWidgetId;

    /// <summary>Gets all registered cross-panel snappable UI widgets.</summary>
    public static IReadOnlyDictionary<string, UiDockWidgetSpec> DockWidgets => DockWidgetCatalog;

    /// <summary>Gets or sets the currently dragged widget ID during a Customize Mode drag gesture.</summary>
    public static string? DraggingDockWidgetId
    {
        get { lock (DockLock) return _draggingWidgetId; }
        set { lock (DockLock) _draggingWidgetId = value; }
    }

    static Dictionary<string, List<string>> EnsureDockZonesLoadedLocked()
    {
        if (_dockZones is not null)
            return _dockZones;

        var defaults = BuildDefaultDockZones();
        try
        {
            string raw = Settings.UiDockLayoutJson.Value;
            if (!string.IsNullOrWhiteSpace(raw) && raw.Trim() != "{}")
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(raw);
                if (parsed is not null && parsed.Count > 0)
                {
                    var normalized = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    foreach (string zoneKey in new[] { DockPlayerStage, DockTransportLeft, DockInspectorMeta, DockTracksBar })
                        normalized[zoneKey] = [];

                    foreach (var kv in parsed)
                    {
                        if (!normalized.ContainsKey(kv.Key))
                            normalized[kv.Key] = [];
                        foreach (string wid in kv.Value ?? [])
                        {
                            if (DockWidgetCatalog.ContainsKey(wid) && seen.Add(wid))
                                normalized[kv.Key].Add(wid);
                        }
                    }

                    // Ensure any newly introduced widgets appear in their default zones
                    foreach (var spec in DockWidgetCatalog.Values)
                    {
                        if (seen.Add(spec.WidgetId))
                            normalized[spec.DefaultZoneId].Add(spec.WidgetId);
                    }

                    _dockZones = normalized;
                    return _dockZones;
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to load UiDockLayoutJson; falling back to defaults. error={ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
        }

        _dockZones = defaults;
        return _dockZones;
    }

    static Dictionary<string, List<string>> BuildDefaultDockZones() => new(StringComparer.OrdinalIgnoreCase)
    {
        [DockPlayerStage] = [],
        [DockTransportLeft] =
        [
            WidgetPassport,
            WidgetChipBadge,
            WidgetSpeed,
            WidgetShuffleFuture,
            WidgetQueue,
            WidgetHistory,
            WidgetNotes,
            WidgetSleep,
            WidgetPalette,
            WidgetShortcuts
        ],
        [DockInspectorMeta] = [WidgetGuid],
        [DockTracksBar] = []
    };

    /// <summary>Returns the ordered list of widget identifiers currently snapped inside <paramref name="zoneId"/>.</summary>
    /// <param name="zoneId">Dock zone identifier.</param>
    public static IReadOnlyList<string> GetDockZoneWidgets(string zoneId)
    {
        lock (DockLock)
        {
            var map = EnsureDockZonesLoadedLocked();
            return map.TryGetValue(zoneId, out var list) ? [.. list] : [];
        }
    }

    /// <summary>Snaps <paramref name="widgetId"/> into <paramref name="targetZoneId"/> at an optional insertion index and persists the layout.</summary>
    /// <param name="widgetId">Widget identifier being dragged.</param>
    /// <param name="targetZoneId">Destination dock zone identifier.</param>
    /// <param name="insertBeforeWidgetId">Optional sibling widget to insert before; null appends at zone end.</param>
    public static bool MoveDockWidget(string widgetId, string targetZoneId, string? insertBeforeWidgetId = null)
    {
        if (string.IsNullOrWhiteSpace(widgetId) || string.IsNullOrWhiteSpace(targetZoneId))
            return false;
        if (!DockWidgetCatalog.ContainsKey(widgetId))
            return false;

        lock (DockLock)
        {
            var map = EnsureDockZonesLoadedLocked();
            foreach (var list in map.Values)
                list.RemoveAll(w => string.Equals(w, widgetId, StringComparison.OrdinalIgnoreCase));

            if (!map.TryGetValue(targetZoneId, out var targetList))
            {
                targetList = [];
                map[targetZoneId] = targetList;
            }

            int insertIdx = -1;
            if (!string.IsNullOrWhiteSpace(insertBeforeWidgetId))
                insertIdx = targetList.FindIndex(w => string.Equals(w, insertBeforeWidgetId, StringComparison.OrdinalIgnoreCase));

            if (insertIdx >= 0)
                targetList.Insert(insertIdx, widgetId);
            else
                targetList.Add(widgetId);

            Settings.UiDockLayoutJson.Value = JsonSerializer.Serialize(map);
        }

        ApplicationServices.SaveSettings();
        NotifyLayoutChanged();
        return true;
    }

    /// <summary>Resets all cross-panel docked widgets back to their default containers.</summary>
    public static void ResetDockLayout()
    {
        lock (DockLock)
        {
            _dockZones = BuildDefaultDockZones();
            Settings.UiDockLayoutJson.Value = "{}";
        }
        ApplicationServices.SaveSettings();
        NotifyLayoutChanged();
    }

    static void NotifyLayoutChanged() => LayoutChanged?.Invoke();
}
