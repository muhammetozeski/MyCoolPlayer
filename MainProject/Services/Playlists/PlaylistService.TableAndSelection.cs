using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Services.Audio;

namespace MyCoolPlayer.MainProject.Services.Playlists;

public static partial class PlaylistService
{
    static readonly Lock PlaylistSelectionLock = new();
    static readonly HashSet<string> _selectedPlaylistIds = new(StringComparer.Ordinal);
    static string? _playlistSelectionAnchorId;
    static long _playlistSelectionRevision = 1;

    /// <summary>Monotonic revision counter incremented whenever playlist multi-selection changes.</summary>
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
}
