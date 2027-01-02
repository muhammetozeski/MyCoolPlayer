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

        var defaultZones = BuildDefaultDockZones();
        try
        {
            string rawJson = Settings.UiDockLayoutJson.Value;
            if (!string.IsNullOrWhiteSpace(rawJson) && rawJson.Trim() != "{}")
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(rawJson);
                if (parsed is { Count: > 0 })
                {
                    var normalized = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                    var seenWidgets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    foreach (string zoneKey in new[] { DockPlayerStage, DockTransportLeft, DockInspectorMeta, DockTracksBar })
                        normalized[zoneKey] = [];

                    foreach (var entry in parsed)
                    {
                        if (!normalized.ContainsKey(entry.Key))
                            normalized[entry.Key] = [];
                        foreach (string widgetId in entry.Value ?? [])
                        {
                            if (DockWidgetCatalog.ContainsKey(widgetId) && seenWidgets.Add(widgetId))
                                normalized[entry.Key].Add(widgetId);
                        }
                    }

                    _dockZones = normalized;
                    return _dockZones;
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to load UiDockLayoutJson; falling back to defaults; error={ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
        }

        _dockZones = defaultZones;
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
    /// <returns>Ordered widget identifiers for the zone.</returns>
    public static IReadOnlyList<string> GetDockZoneWidgets(string zoneId)
    {
        lock (DockLock)
        {
            var zoneMap = EnsureDockZonesLoadedLocked();
            return zoneMap.TryGetValue(zoneId, out var widgetList) ? [.. widgetList] : [];
        }
    }

    /// <summary>Snaps <paramref name="widgetId"/> into <paramref name="targetZoneId"/> at an optional sibling position and schedules background persistence.</summary>
    /// <param name="widgetId">Widget identifier being dragged.</param>
    /// <param name="targetZoneId">Destination dock zone identifier.</param>
    /// <param name="insertBeforeWidgetId">Optional sibling widget to insert before; <see langword="null"/> appends at zone end.</param>
    /// <returns><see langword="true"/> when the widget moved cleanly.</returns>
    public static bool MoveDockWidget(string widgetId, string targetZoneId, string? insertBeforeWidgetId = null)
    {
        if (string.IsNullOrWhiteSpace(widgetId) || string.IsNullOrWhiteSpace(targetZoneId))
            return false;
        if (!DockWidgetCatalog.ContainsKey(widgetId))
            return false;

        lock (DockLock)
        {
            var zoneMap = EnsureDockZonesLoadedLocked();
            foreach (var list in zoneMap.Values)
                list.RemoveAll(existingId => string.Equals(existingId, widgetId, StringComparison.OrdinalIgnoreCase));

            if (!zoneMap.TryGetValue(targetZoneId, out var targetList))
            {
                targetList = [];
                zoneMap[targetZoneId] = targetList;
            }

            int insertIndex = -1;
            if (!string.IsNullOrWhiteSpace(insertBeforeWidgetId))
                insertIndex = targetList.FindIndex(existingId => string.Equals(existingId, insertBeforeWidgetId, StringComparison.OrdinalIgnoreCase));

            if (insertIndex >= 0)
                targetList.Insert(insertIndex, widgetId);
            else
                targetList.Add(widgetId);

            Settings.UiDockLayoutJson.Value = JsonSerializer.Serialize(zoneMap);
        }

        Log($"Moved dock widget; widgetId={widgetId}; targetZone={targetZoneId}; before={insertBeforeWidgetId}", isRun: IsLogEnabled);
        ApplicationServices.ScheduleSaveSettings();
        NotifyLayoutChanged();
        return true;
    }

    /// <summary>Removes a built-in dock widget from its current dock zone when the user moves it into a toolbar or header zone.</summary>
    /// <param name="widgetId">Dock widget identifier.</param>
    /// <returns><see langword="true"/> when removed.</returns>
    public static bool RemoveDockWidget(string widgetId)
    {
        if (string.IsNullOrWhiteSpace(widgetId))
            return false;

        bool removed = false;
        lock (DockLock)
        {
            var zoneMap = EnsureDockZonesLoadedLocked();
            foreach (var list in zoneMap.Values)
            {
                if (list.RemoveAll(existingId => string.Equals(existingId, widgetId, StringComparison.OrdinalIgnoreCase)) > 0)
                    removed = true;
            }
            if (removed)
                Settings.UiDockLayoutJson.Value = JsonSerializer.Serialize(zoneMap);
        }

        if (removed)
        {
            ApplicationServices.ScheduleSaveSettings();
            NotifyLayoutChanged();
        }
        return removed;
    }

    /// <summary>Resets all cross-panel docked widgets back to their default containers.</summary>
    public static void ResetDockLayout()
    {
        lock (DockLock)
        {
            _dockZones = BuildDefaultDockZones();
            Settings.UiDockLayoutJson.Value = "{}";
        }
        Log("Dock widget layout reset to defaults", isRun: IsLogEnabled);
        ApplicationServices.ScheduleSaveSettings();
        NotifyLayoutChanged();
    }

    static void NotifyLayoutChanged() => LayoutChanged?.Invoke();
}
