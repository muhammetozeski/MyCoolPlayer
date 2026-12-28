using System.Text.Json;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Audio;

namespace MyCoolPlayer.MainProject.Services.Playlists;

/// <summary>Metadata descriptor for a configurable column in <see cref="UI.Components.TracksPanel"/>.</summary>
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
        new("index", "#", "#", "34px", DefaultVisible: true, Align: "center", Sortable: true),
        new("trackNo", "Parça No", "Track #", "52px", DefaultVisible: true, Align: "center", Sortable: true),
        new("title", "Başlık", "Title", "minmax(150px, 1.5fr)", DefaultVisible: true, Align: "left", Sortable: true),
        new("artist", "Sanatçı", "Artist", "minmax(90px, 0.85fr)", DefaultVisible: true, Align: "left", Sortable: true),
        new("album", "Albüm", "Album", "minmax(90px, 0.8fr)", DefaultVisible: false, Align: "left", Sortable: true),
        new("folder", "Klasör", "Folder", "105px", DefaultVisible: true, Align: "left", Sortable: true),
        new("year", "Yıl", "Year", "48px", DefaultVisible: false, Align: "center", Sortable: true),
        new("added", "Eklenme", "Added", "78px", DefaultVisible: false, Align: "center", Sortable: true),
        new("duration", "Süre", "Time", "52px", DefaultVisible: true, Align: "right", Sortable: true),
        new("format", "Tür", "Type", "52px", DefaultVisible: true, Align: "center", Sortable: true),
        new("bitrate", "Bitrate", "Bitrate", "62px", DefaultVisible: false, Align: "right", Sortable: true),
        new("size", "Boyut", "Size", "66px", DefaultVisible: false, Align: "right", Sortable: true),
        new("plays", "Çalma", "Plays", "48px", DefaultVisible: false, Align: "right", Sortable: true),
        new("rating", "★ Puan", "★ Rating", "106px", DefaultVisible: true, Align: "center", Sortable: true),
        new("actions", "", "", "44px", DefaultVisible: true, Align: "right", Sortable: false)
    ];

    static readonly Dictionary<string, TrackColumnSpec> ColumnById = AllTrackColumns.ToDictionary(static c => c.Id, StringComparer.OrdinalIgnoreCase);

    /// <summary>Monotonic revision incremented whenever playlist multi-selection changes.</summary>
    public static long PlaylistSelectionRevision => Interlocked.Read(ref _playlistSelectionRevision);

    /// <summary>Gets the count of currently multi-selected playlists.</summary>
    public static int SelectedPlaylistCount
    {
        get { lock (PlaylistSelectionLock) return _selectedPlaylistIds.Count; }
    }

    /// <summary>Returns whether <paramref name="playlist"/> is included in the current playlist multi-selection.</summary>
    public static bool IsPlaylistSelected(PlaylistDocument? playlist)
    {
        if (playlist is null) return false;
        lock (PlaylistSelectionLock) return _selectedPlaylistIds.Contains(playlist.Id);
    }

    /// <summary>Returns the currently selected playlists in library order.</summary>
    public static List<PlaylistDocument> GetSelectedPlaylists()
    {
        HashSet<string> ids;
        lock (PlaylistSelectionLock)
        {
            if (_selectedPlaylistIds.Count == 0) return [];
            ids = new HashSet<string>(_selectedPlaylistIds, StringComparer.Ordinal);
        }
        return Playlists.Where(p => ids.Contains(p.Id)).ToList();
    }

    /// <summary>Toggles multi-selection of <paramref name="playlist"/> (Ctrl+Click).</summary>
    public static void TogglePlaylistSelection(PlaylistDocument playlist)
    {
        if (playlist is null) return;
        lock (PlaylistSelectionLock)
        {
            if (_selectedPlaylistIds.Count == 0 && ActivePlaylist is { } ap && !ReferenceEquals(ap, playlist))
                _selectedPlaylistIds.Add(ap.Id);
            if (!_selectedPlaylistIds.Add(playlist.Id))
                _selectedPlaylistIds.Remove(playlist.Id);
            _playlistSelectionAnchorId = playlist.Id;
        }
        Interlocked.Increment(ref _playlistSelectionRevision);
        NotifySelectionChanged();
    }

    /// <summary>Selects a contiguous range of playlists between the anchor and <paramref name="target"/> (Shift+Click).</summary>
    public static void SelectPlaylistRange(IReadOnlyList<PlaylistDocument> visibleOrder, PlaylistDocument target)
    {
        if (target is null || visibleOrder.Count == 0) return;
        lock (PlaylistSelectionLock)
        {
            string? anchorId = _playlistSelectionAnchorId ?? ActivePlaylist?.Id;
            int targetIdx = -1, anchorIdx = -1;
            for (int i = 0; i < visibleOrder.Count; i++)
            {
                if (visibleOrder[i].Id == target.Id) targetIdx = i;
                if (anchorId is not null && visibleOrder[i].Id == anchorId) anchorIdx = i;
            }
            if (targetIdx < 0) return;
            if (anchorIdx < 0) anchorIdx = targetIdx;
            int from = Math.Min(anchorIdx, targetIdx);
            int to = Math.Max(anchorIdx, targetIdx);
            _selectedPlaylistIds.Clear();
            for (int i = from; i <= to; i++)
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

    /// <summary>Returns the ordered list of currently visible track table columns.</summary>
    public static IReadOnlyList<TrackColumnSpec> GetVisibleTrackColumns()
    {
        lock (ColumnLock)
        {
            var ids = EnsureVisibleColumnsLoadedLocked();
            var result = new List<TrackColumnSpec>(ids.Count);
            for (int i = 0; i < ids.Count; i++)
            {
                if (ColumnById.TryGetValue(ids[i], out var spec))
                    result.Add(spec);
            }
            return result;
        }
    }

    /// <summary>Returns whether a column ID is currently visible in the Tracks table.</summary>
    public static bool IsTrackColumnVisible(string colId)
    {
        lock (ColumnLock)
        {
            var ids = EnsureVisibleColumnsLoadedLocked();
            return ids.Contains(colId, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Toggles visibility of a column in the Tracks table (keeps Title always visible).</summary>
    public static void ToggleTrackColumn(string colId)
    {
        if (string.Equals(colId, "title", StringComparison.OrdinalIgnoreCase))
            return;
        if (!ColumnById.ContainsKey(colId))
            return;

        lock (ColumnLock)
        {
            var ids = EnsureVisibleColumnsLoadedLocked();
            int existing = ids.FindIndex(c => string.Equals(c, colId, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0)
            {
                ids.RemoveAt(existing);
            }
            else
            {
                int actionsIdx = ids.FindIndex(c => string.Equals(c, "actions", StringComparison.OrdinalIgnoreCase));
                if (actionsIdx >= 0 && !string.Equals(colId, "actions", StringComparison.OrdinalIgnoreCase))
                    ids.Insert(actionsIdx, colId);
                else
                    ids.Add(colId);
            }
            PersistVisibleColumnsLocked(ids);
        }
        NotifySelectionChanged();
    }

    /// <summary>Moves <paramref name="draggedColId"/> before <paramref name="targetColId"/> in the Tracks table header order.</summary>
    public static void ReorderTrackColumn(string draggedColId, string targetColId)
    {
        if (string.IsNullOrWhiteSpace(draggedColId) || string.IsNullOrWhiteSpace(targetColId))
            return;
        if (string.Equals(draggedColId, targetColId, StringComparison.OrdinalIgnoreCase))
            return;

        lock (ColumnLock)
        {
            var ids = EnsureVisibleColumnsLoadedLocked();
            int from = ids.FindIndex(c => string.Equals(c, draggedColId, StringComparison.OrdinalIgnoreCase));
            int to = ids.FindIndex(c => string.Equals(c, targetColId, StringComparison.OrdinalIgnoreCase));
            if (from < 0 || to < 0) return;

            string moved = ids[from];
            ids.RemoveAt(from);
            if (to > from) to--;
            ids.Insert(to, moved);
            PersistVisibleColumnsLocked(ids);
        }
        NotifySelectionChanged();
    }

    /// <summary>Restores the default Tracks table column set and order.</summary>
    public static void ResetTrackColumns()
    {
        lock (ColumnLock)
        {
            _visibleTrackColumns = AllTrackColumns.Where(static c => c.DefaultVisible).Select(static c => c.Id).ToList();
            Settings.TracksVisibleColumnsJson.Value = string.Empty;
        }
        ApplicationServices.SaveSettings();
        NotifySelectionChanged();
    }

    /// <summary>Sets the active track category filter and notifies listeners.</summary>
    public static void SetCategoryFilter(AudioFormatCategory? category) => SetTrackCategoryFilter(category);

    /// <summary>Sets whether only 4+ star rated tracks are shown.</summary>
    public static void SetOnlyHighRatedFilter(bool enabled)
    {
        if (OnlyHighRatedFilter == enabled) return;
        OnlyHighRatedFilter = enabled;
        NotifySelectionChanged();
    }

    /// <summary>Sets whether only missing tracks are shown.</summary>
    public static void SetOnlyMissingFilter(bool enabled)
    {
        if (OnlyMissingFilter == enabled) return;
        OnlyMissingFilter = enabled;
        NotifySelectionChanged();
    }

    /// <summary>Merges all unique tracks from <paramref name="source"/> into <paramref name="target"/>.</summary>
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
            string raw = Settings.TracksVisibleColumnsJson.Value;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var parsed = JsonSerializer.Deserialize<List<string>>(raw);
                if (parsed is { Count: > 0 })
                {
                    var valid = parsed.Where(c => ColumnById.ContainsKey(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (!valid.Contains("title", StringComparer.OrdinalIgnoreCase))
                        valid.Insert(0, "title");
                    _visibleTrackColumns = valid;
                    return _visibleTrackColumns;
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to parse TracksVisibleColumnsJson; error={ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
        }

        _visibleTrackColumns = AllTrackColumns.Where(static c => c.DefaultVisible).Select(static c => c.Id).ToList();
        return _visibleTrackColumns;
    }

    static void PersistVisibleColumnsLocked(List<string> ids)
    {
        Settings.TracksVisibleColumnsJson.Value = JsonSerializer.Serialize(ids);
        _ = Task.Run(() =>
        {
            try { SettingsManager.SaveSettings(); }
            catch (Exception ex) { Log($"Failed saving column preferences; error={ex.Message}", LogLevel.Warning, isRun: IsLogEnabled); }
        });
    }
}
