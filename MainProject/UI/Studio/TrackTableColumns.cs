using System.Text.Json;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Localization;
using MyCoolPlayer.MainProject.Services.Playlists;

namespace MyCoolPlayer.MainProject.UI.Studio;

/// <summary>Metadata descriptor for a configurable column in <see cref="Components.TracksPanel"/>.</summary>
/// <param name="Id">Stable column key persisted in <see cref="Settings.TracksVisibleColumnsJson"/>.</param>
/// <param name="Label">Delegate resolving the localized column header text from <see cref="Strings"/>.</param>
/// <param name="GridWidth">CSS Grid track template expression for this column.</param>
/// <param name="DefaultVisible">Whether the column is shown before user customization.</param>
/// <param name="Align">Horizontal text alignment (<c>left</c>, <c>center</c>, or <c>right</c>).</param>
/// <param name="Sortable">Whether clicking the column header triggers non-destructive view sorting.</param>
public sealed record TrackColumnSpec(
    string Id,
    Func<string> Label,
    string GridWidth,
    bool DefaultVisible,
    string Align = "left",
    bool Sortable = true);

/// <summary>Owns UI column catalog, visibility toggles, drag reordering, and persisted layout state for the Tracks table.</summary>
public static class TrackTableColumns
{
    const bool IsLogEnabled = true;

    static readonly Lock ColumnLock = new();
    static List<string>? _visibleTrackColumns;
    static long _columnRevision = 1;

    /// <summary>Ordered catalog of all available Tracks table columns.</summary>
    public static readonly IReadOnlyList<TrackColumnSpec> AllColumns =
    [
        new("index", static () => "#", "26px", DefaultVisible: true, Align: "center", Sortable: true),
        new("trackNo", static () => Strings.TrackColTrackNo, "36px", DefaultVisible: true, Align: "center", Sortable: true),
        new("title", static () => Strings.TrackColTitle, "minmax(105px, 1.55fr)", DefaultVisible: true, Align: "left", Sortable: true),
        new("artist", static () => Strings.TrackColArtist, "minmax(66px, 0.85fr)", DefaultVisible: true, Align: "left", Sortable: true),
        new("album", static () => Strings.TrackColAlbum, "minmax(72px, 0.75fr)", DefaultVisible: false, Align: "left", Sortable: true),
        new("folder", static () => Strings.TrackColFolder, "minmax(58px, 0.62fr)", DefaultVisible: true, Align: "left", Sortable: true),
        new("year", static () => Strings.TrackColYear, "44px", DefaultVisible: false, Align: "center", Sortable: true),
        new("added", static () => Strings.TrackColAdded, "74px", DefaultVisible: false, Align: "center", Sortable: true),
        new("duration", static () => Strings.TrackColDuration, "46px", DefaultVisible: true, Align: "right", Sortable: true),
        new("format", static () => Strings.TrackColFormat, "48px", DefaultVisible: true, Align: "center", Sortable: true),
        new("bitrate", static () => Strings.TrackColBitrate, "56px", DefaultVisible: false, Align: "right", Sortable: true),
        new("size", static () => Strings.TrackColSize, "60px", DefaultVisible: false, Align: "right", Sortable: true),
        new("plays", static () => Strings.TrackColPlays, "44px", DefaultVisible: false, Align: "right", Sortable: true),
        new("rating", static () => Strings.TrackColRating, "92px", DefaultVisible: true, Align: "center", Sortable: true),
        new("actions", static () => string.Empty, "28px", DefaultVisible: true, Align: "right", Sortable: false)
    ];

    static readonly Dictionary<string, TrackColumnSpec> ColumnById =
        AllColumns.ToDictionary(static column => column.Id, StringComparer.OrdinalIgnoreCase);

    /// <summary>Monotonic revision counter incremented whenever column visibility or order changes.</summary>
    public static long Revision => Interlocked.Read(ref _columnRevision);

    /// <summary>Returns the ordered list of currently visible Tracks table columns.</summary>
    /// <returns>Ordered visible column descriptors.</returns>
    public static IReadOnlyList<TrackColumnSpec> GetVisibleColumns()
    {
        lock (ColumnLock)
        {
            var columnIds = EnsureVisibleColumnsLoadedLocked();
            var visibleSpecs = new List<TrackColumnSpec>(columnIds.Count);
            for (int i = 0; i < columnIds.Count; i++)
            {
                if (ColumnById.TryGetValue(columnIds[i], out var spec))
                    visibleSpecs.Add(spec);
            }
            return visibleSpecs;
        }
    }

    /// <summary>Returns whether <paramref name="columnId"/> is currently visible in the Tracks table.</summary>
    /// <param name="columnId">Column identifier.</param>
    /// <returns><see langword="true"/> when visible.</returns>
    public static bool IsColumnVisible(string columnId)
    {
        lock (ColumnLock)
        {
            var columnIds = EnsureVisibleColumnsLoadedLocked();
            return columnIds.Contains(columnId, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Toggles visibility of <paramref name="columnId"/> in the Tracks table while keeping Title always visible.</summary>
    /// <param name="columnId">Column identifier to show or hide.</param>
    public static void ToggleColumn(string columnId)
    {
        if (string.Equals(columnId, "title", StringComparison.OrdinalIgnoreCase))
            return;
        if (!ColumnById.ContainsKey(columnId))
            return;

        lock (ColumnLock)
        {
            var columnIds = EnsureVisibleColumnsLoadedLocked();
            int existingIndex = columnIds.FindIndex(id => string.Equals(id, columnId, StringComparison.OrdinalIgnoreCase));
            if (existingIndex >= 0)
            {
                columnIds.RemoveAt(existingIndex);
            }
            else
            {
                int actionsIndex = columnIds.FindIndex(static id => string.Equals(id, "actions", StringComparison.OrdinalIgnoreCase));
                if (actionsIndex >= 0 && !string.Equals(columnId, "actions", StringComparison.OrdinalIgnoreCase))
                    columnIds.Insert(actionsIndex, columnId);
                else
                    columnIds.Add(columnId);
            }
            PersistVisibleColumnsLocked(columnIds);
        }
        NotifyColumnsChanged();
    }

    /// <summary>Moves <paramref name="draggedColumnId"/> before <paramref name="targetColumnId"/> in the Tracks table header order.</summary>
    /// <param name="draggedColumnId">Dragged column identifier.</param>
    /// <param name="targetColumnId">Drop target column identifier.</param>
    public static void ReorderColumn(string draggedColumnId, string targetColumnId)
    {
        if (string.IsNullOrWhiteSpace(draggedColumnId) || string.IsNullOrWhiteSpace(targetColumnId))
            return;
        if (string.Equals(draggedColumnId, targetColumnId, StringComparison.OrdinalIgnoreCase))
            return;

        lock (ColumnLock)
        {
            var columnIds = EnsureVisibleColumnsLoadedLocked();
            int fromIndex = columnIds.FindIndex(id => string.Equals(id, draggedColumnId, StringComparison.OrdinalIgnoreCase));
            int toIndex = columnIds.FindIndex(id => string.Equals(id, targetColumnId, StringComparison.OrdinalIgnoreCase));
            if (fromIndex < 0 || toIndex < 0) return;

            string movedColumn = columnIds[fromIndex];
            columnIds.RemoveAt(fromIndex);
            if (toIndex > fromIndex) toIndex--;
            columnIds.Insert(toIndex, movedColumn);
            PersistVisibleColumnsLocked(columnIds);
        }
        NotifyColumnsChanged();
    }

    /// <summary>Restores the default Tracks table column set and order.</summary>
    public static void ResetColumns()
    {
        lock (ColumnLock)
        {
            _visibleTrackColumns = AllColumns.Where(static column => column.DefaultVisible).Select(static column => column.Id).ToList();
            Settings.TracksVisibleColumnsJson.Value = string.Empty;
        }
        ApplicationServices.ScheduleSaveSettings();
        NotifyColumnsChanged();
    }

    static List<string> EnsureVisibleColumnsLoadedLocked()
    {
        if (_visibleTrackColumns is not null)
            return _visibleTrackColumns;

        try
        {
            string rawJson = Settings.TracksVisibleColumnsJson.Value;
            if (!string.IsNullOrWhiteSpace(rawJson))
            {
                var parsed = JsonSerializer.Deserialize<List<string>>(rawJson);
                if (parsed is { Count: > 0 })
                {
                    var validColumns = parsed.Where(columnId => ColumnById.ContainsKey(columnId)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (!validColumns.Contains("title", StringComparer.OrdinalIgnoreCase))
                        validColumns.Insert(0, "title");
                    _visibleTrackColumns = validColumns;
                    return _visibleTrackColumns;
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to parse TracksVisibleColumnsJson; falling back to default columns; error={ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
        }

        _visibleTrackColumns = AllColumns.Where(static column => column.DefaultVisible).Select(static column => column.Id).ToList();
        return _visibleTrackColumns;
    }

    static void PersistVisibleColumnsLocked(List<string> columnIds)
    {
        Settings.TracksVisibleColumnsJson.Value = JsonSerializer.Serialize(columnIds);
        ApplicationServices.ScheduleSaveSettings();
    }

    static void NotifyColumnsChanged()
    {
        Interlocked.Increment(ref _columnRevision);
        PlaylistService.NotifySelectionChanged();
    }
}
