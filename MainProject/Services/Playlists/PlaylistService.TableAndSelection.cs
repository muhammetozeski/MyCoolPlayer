using System.Text.Json;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Audio;

namespace MyCoolPlayer.MainProject.Services.Playlists;

/// <summary>Metadata descriptor for a configurable column in <see cref="UI.Components.TracksPanel"/>.</summary>
/// <param name="Id">Stable column key persisted in <see cref="Settings.TracksVisibleColumnsJson"/>.</param>
/// <param name="LabelTr">Turkish column header text.</param>
/// <param name="LabelEn">English column header text.</param>
/// <param name="GridWidth">CSS Grid track template expression for this column.</param>
/// <param name="DefaultVisible">Whether the column is shown before user customization.</param>
/// <param name="Align">Horizontal text alignment (<c>left</c>, <c>center</c>, or <c>right</c>).</param>
/// <param name="Sortable">Whether clicking the column header triggers non-destructive view sorting.</param>
public sealed record TrackColumnSpec(
    string Id,
    string LabelTr,
    string LabelEn,
    string GridWidth,
    bool DefaultVisible,
    string Align = "left",
    bool Sortable = true);

public static partial class PlaylistService
{
    static readonly Lock PlaylistSelectionLock = new();
    static readonly HashSet<string> _selectedPlaylistIds = new(StringComparer.Ordinal);
    static string? _playlistSelectionAnchorId;
    static long _playlistSelectionRevision = 1;

    static readonly Lock ColumnLock = new();
    static List<string>? _visibleTrackColumns;

    /// <summary>Ordered catalog of all available Tracks table columns.</summary>
    public static readonly IReadOnlyList<TrackColumnSpec> AllTrackColumns =
    [
        new("index", "#", "#", "26px", DefaultVisible: true, Align: "center", Sortable: true),
        new("trackNo", "No", "No", "36px", DefaultVisible: true, Align: "center", Sortable: true),
        new("title", "Başlık", "Title", "minmax(105px, 1.55fr)", DefaultVisible: true, Align: "left", Sortable: true),
        new("artist", "Sanatçı", "Artist", "minmax(66px, 0.85fr)", DefaultVisible: true, Align: "left", Sortable: true),
        new("album", "Albüm", "Album", "minmax(72px, 0.75fr)", DefaultVisible: false, Align: "left", Sortable: true),
        new("folder", "Klasör", "Folder", "minmax(58px, 0.62fr)", DefaultVisible: true, Align: "left", Sortable: true),
        new("year", "Yıl", "Year", "44px", DefaultVisible: false, Align: "center", Sortable: true),
        new("added", "Eklenme", "Added", "74px", DefaultVisible: false, Align: "center", Sortable: true),
        new("duration", "Süre", "Time", "46px", DefaultVisible: true, Align: "right", Sortable: true),
        new("format", "Tür", "Type", "48px", DefaultVisible: true, Align: "center", Sortable: true),
        new("bitrate", "Bitrate", "Bitrate", "56px", DefaultVisible: false, Align: "right", Sortable: true),
        new("size", "Boyut", "Size", "60px", DefaultVisible: false, Align: "right", Sortable: true),
        new("plays", "Çalma", "Plays", "44px", DefaultVisible: false, Align: "right", Sortable: true),
        new("rating", "★ Puan", "★ Rating", "92px", DefaultVisible: true, Align: "center", Sortable: true),
        new("actions", "", "", "28px", DefaultVisible: true, Align: "right", Sortable: false)
    ];

    static readonly Dictionary<string, TrackColumnSpec> ColumnById =
        AllTrackColumns.ToDictionary(static column => column.Id, StringComparer.OrdinalIgnoreCase);

    /// <summary>Monotonic revision counter incremented whenever playlist multi-selection or column visibility changes.</summary>
    public static long PlaylistSelectionRevision => Interlocked.Read(ref _playlistSelectionRevision);

    /// <summary>Gets the number of currently multi-selected playlists.</summary>
    public static int SelectedPlaylistCount
    {
        get { lock (PlaylistSelectionLock) return _selectedPlaylistIds.Count; }
    }

    /// <summary>Returns whether <paramref name="playlist"/> is included in the current multi-selection set.</summary>
    /// <param name="playlist">Playlist document to check.</param>
    /// <returns><see langword="true"/> if selected.</returns>
    public static bool IsPlaylistSelected(PlaylistDocument? playlist)
    {
        if (playlist is null) return false;
        lock (PlaylistSelectionLock)
            return _selectedPlaylistIds.Contains(playlist.Id);
    }

    /// <summary>Returns all currently multi-selected playlists in library display order.</summary>
    /// <returns>List of selected playlist documents.</returns>
    public static List<PlaylistDocument> GetSelectedPlaylists()
    {
        HashSet<string> selectedIds;
        lock (PlaylistSelectionLock)
        {
            if (_selectedPlaylistIds.Count == 0) return [];
            selectedIds = new HashSet<string>(_selectedPlaylistIds, StringComparer.Ordinal);
        }
        return Playlists.Where(playlist => selectedIds.Contains(playlist.Id)).ToList();
    }

    /// <summary>Toggles multi-selection of <paramref name="playlist"/> during Ctrl+Click.</summary>
    /// <param name="playlist">Clicked playlist document.</param>
    public static void TogglePlaylistSelection(PlaylistDocument playlist)
    {
        if (playlist is null) return;
        lock (PlaylistSelectionLock)
        {
            if (_selectedPlaylistIds.Count == 0 && ActivePlaylist is { } activePlaylist && !ReferenceEquals(activePlaylist, playlist))
                _selectedPlaylistIds.Add(activePlaylist.Id);
            if (!_selectedPlaylistIds.Add(playlist.Id))
                _selectedPlaylistIds.Remove(playlist.Id);
            _playlistSelectionAnchorId = playlist.Id;
        }
        Interlocked.Increment(ref _playlistSelectionRevision);
        NotifySelectionChanged();
    }

    /// <summary>Selects a contiguous range of playlists between the current anchor and <paramref name="target"/> during Shift+Click.</summary>
    /// <param name="visibleOrder">Currently visible ordered playlist list.</param>
    /// <param name="target">Shift-clicked endpoint playlist.</param>
    public static void SelectPlaylistRange(IReadOnlyList<PlaylistDocument> visibleOrder, PlaylistDocument target)
    {
        if (target is null || visibleOrder.Count == 0) return;
        lock (PlaylistSelectionLock)
        {
            string? anchorId = _playlistSelectionAnchorId ?? ActivePlaylist?.Id;
            int targetIndex = -1;
            int anchorIndex = -1;
            for (int i = 0; i < visibleOrder.Count; i++)
            {
                if (visibleOrder[i].Id == target.Id) targetIndex = i;
                if (anchorId is not null && visibleOrder[i].Id == anchorId) anchorIndex = i;
            }
            if (targetIndex < 0) return;
            if (anchorIndex < 0) anchorIndex = targetIndex;
            int startIndex = Math.Min(anchorIndex, targetIndex);
            int endIndex = Math.Max(anchorIndex, targetIndex);
            _selectedPlaylistIds.Clear();
            for (int i = startIndex; i <= endIndex; i++)
                _selectedPlaylistIds.Add(visibleOrder[i].Id);
        }
        Interlocked.Increment(ref _playlistSelectionRevision);
        NotifySelectionChanged();
    }

    /// <summary>Clears any active playlist multi-selection.</summary>
    public static void ClearPlaylistSelection()
    {
        bool hadAny;
        lock (PlaylistSelectionLock)
        {
            hadAny = _selectedPlaylistIds.Count > 0;
            _selectedPlaylistIds.Clear();
            _playlistSelectionAnchorId = ActivePlaylist?.Id;
        }
        if (hadAny)
        {
            Interlocked.Increment(ref _playlistSelectionRevision);
            NotifySelectionChanged();
        }
    }

    /// <summary>Returns the ordered list of currently visible Tracks table columns.</summary>
    /// <returns>Ordered visible column descriptors.</returns>
    public static IReadOnlyList<TrackColumnSpec> GetVisibleTrackColumns()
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
    public static bool IsTrackColumnVisible(string columnId)
    {
        lock (ColumnLock)
        {
            var columnIds = EnsureVisibleColumnsLoadedLocked();
            return columnIds.Contains(columnId, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Toggles visibility of <paramref name="columnId"/> in the Tracks table while keeping Title always visible.</summary>
    /// <param name="columnId">Column identifier to show or hide.</param>
    public static void ToggleTrackColumn(string columnId)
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
        Interlocked.Increment(ref _playlistSelectionRevision);
        NotifySelectionChanged();
    }

    /// <summary>Moves <paramref name="draggedColumnId"/> before <paramref name="targetColumnId"/> in the Tracks table header order.</summary>
    /// <param name="draggedColumnId">Dragged column identifier.</param>
    /// <param name="targetColumnId">Drop target column identifier.</param>
    public static void ReorderTrackColumn(string draggedColumnId, string targetColumnId)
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
        Interlocked.Increment(ref _playlistSelectionRevision);
        NotifySelectionChanged();
    }

    /// <summary>Restores the default Tracks table column set and order.</summary>
    public static void ResetTrackColumns()
    {
        lock (ColumnLock)
        {
            _visibleTrackColumns = AllTrackColumns.Where(static column => column.DefaultVisible).Select(static column => column.Id).ToList();
            Settings.TracksVisibleColumnsJson.Value = string.Empty;
        }
        ApplicationServices.ScheduleSaveSettings();
        Interlocked.Increment(ref _playlistSelectionRevision);
        NotifySelectionChanged();
    }

    /// <summary>Sets the active track category filter and notifies listeners.</summary>
    /// <param name="category">Target audio category filter, or <see langword="null"/> for all categories.</param>
    public static void SetCategoryFilter(AudioFormatCategory? category) => SetTrackCategoryFilter(category);

    /// <summary>Sets whether only 4+ star rated tracks are shown.</summary>
    /// <param name="enabled">True to show only 4+ star tracks.</param>
    public static void SetOnlyHighRatedFilter(bool enabled)
    {
        if (OnlyHighRatedFilter == enabled) return;
        OnlyHighRatedFilter = enabled;
        NotifySelectionChanged();
    }

    /// <summary>Sets whether only missing tracks are shown.</summary>
    /// <param name="enabled">True to show only missing tracks.</param>
    public static void SetOnlyMissingFilter(bool enabled)
    {
        if (OnlyMissingFilter == enabled) return;
        OnlyMissingFilter = enabled;
        NotifySelectionChanged();
    }

    /// <summary>Merges all unique tracks from <paramref name="source"/> into <paramref name="target"/>.</summary>
    /// <param name="target">Destination playlist receiving unique tracks.</param>
    /// <param name="source">Source playlist whose tracks are copied.</param>
    /// <returns>Number of newly added unique tracks.</returns>
    public static int MergePlaylists(PlaylistDocument target, PlaylistDocument source)
    {
        if (target is null || source is null || ReferenceEquals(target, source))
            return 0;
        return AddTracks(target, source.GetTracksSnapshot(), preventDuplicates: true);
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

        _visibleTrackColumns = AllTrackColumns.Where(static column => column.DefaultVisible).Select(static column => column.Id).ToList();
        return _visibleTrackColumns;
    }

    static void PersistVisibleColumnsLocked(List<string> columnIds)
    {
        Settings.TracksVisibleColumnsJson.Value = JsonSerializer.Serialize(columnIds);
        ApplicationServices.ScheduleSaveSettings();
    }
}
