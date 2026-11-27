using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Identity;

namespace MyCoolPlayer.MainProject.Services.Playlists;

/// <summary>
/// Manages portable parse-proof .mcppl playlists plus .dpl, .m3u8, .m3u, .pls import/export,
/// single-click &amp; hotkey (1-9) track assignment, duplicate cleanup, and GUID-based repair.
/// </summary>
public static class PlaylistService
{
    const bool IsLogEnabled = true;
    const string HeaderPrefix = "#MCPPL/1 ";

    static readonly List<PlaylistDocument> _playlists = [];
    static readonly JsonSerializerOptions CompactJson = new() { WriteIndented = false };
    static readonly HashSet<TrackItem> _selectedTracks = [];
    static readonly Stack<PlaylistUndoEntry> _undoStack = new();
    const int MaxUndoEntries = 25;
    static TrackItem? _selectionAnchor;
    static bool _initialized;

    public sealed record PlaylistUndoEntry(string PlaylistId, string Label, List<TrackItem> TracksSnapshot);
    public sealed record PlaylistStats(
        int TotalTracks,
        int MissingTracks,
        int GuidStampedTracks,
        TimeSpan TotalDuration,
        long TotalBytes,
        Dictionary<AudioFormatCategory, int> CategoryCounts,
        Dictionary<string, int> ExtensionCounts,
        Dictionary<string, int> FolderCounts);

    public sealed record BatchGuidAuditResult(int TotalChecked, int NewlyStamped, int AlreadyStamped, int Missing);
    public sealed record UncategorizedScanResult(int ScannedFiles, int UncategorizedCount, PlaylistDocument? CreatedPlaylist);
    public sealed record LibraryOverviewStats(
        int PlaylistCount,
        int UniqueTrackCount,
        int GuidCoveredCount,
        int HighRatedCount,
        int TotalPlays,
        TimeSpan TotalDuration,
        long TotalBytes,
        Dictionary<AudioFormatCategory, int> CategoryCounts,
        Dictionary<string, int> ExtensionCounts,
        Dictionary<string, int> FolderCounts,
        List<TrackItem> TopPlayed);

    public static IReadOnlyList<PlaylistDocument> Playlists => _playlists;
    public static PlaylistDocument? ActivePlaylist { get; private set; }
    public static TrackItem? SelectedTrack { get; private set; }
    public static IReadOnlyCollection<TrackItem> SelectedTracks => _selectedTracks;
    public static AudioFormatCategory? ActiveCategoryFilter { get; private set; }
    public static bool OnlyMissingFilter { get; private set; }
    public static bool OnlyHighRatedFilter { get; private set; }
    public static string TrackSearchQuery { get; private set; } = string.Empty;
    static readonly List<string> _recentSearches = [];
    public static IReadOnlyList<string> RecentSearches => _recentSearches;

    public static void RecordRecentSearch(string? query)
    {
        string clean = (query ?? string.Empty).Trim();
        if (clean.Length < 2) return;
        _recentSearches.RemoveAll(s => string.Equals(s, clean, StringComparison.OrdinalIgnoreCase));
        _recentSearches.Insert(0, clean);
        if (_recentSearches.Count > 6) _recentSearches.RemoveAt(_recentSearches.Count - 1);
    }
    public static bool CanUndo => _undoStack.Count > 0;
    public static string? LastUndoLabel => _undoStack.Count > 0 ? _undoStack.Peek().Label : null;
    public static event Action? PlaylistsChanged;
    public static event Action? ActiveSelectionChanged;

    public static void SetTrackCategoryFilter(AudioFormatCategory? category)
    {
        ActiveCategoryFilter = category;
        OnlyMissingFilter = false;
        OnlyHighRatedFilter = false;
        NotifySelectionChanged();
    }

    public static void SetTrackMissingOnlyFilter(bool on)
    {
        OnlyMissingFilter = on;
        if (on) { ActiveCategoryFilter = null; OnlyHighRatedFilter = false; }
        NotifySelectionChanged();
    }

    public static void SetTrackHighRatedOnlyFilter(bool on)
    {
        OnlyHighRatedFilter = on;
        if (on) { ActiveCategoryFilter = null; OnlyMissingFilter = false; }
        NotifySelectionChanged();
    }

    public static void SetTrackSearchQuery(string? query)
    {
        string normalized = query ?? string.Empty;
        if (string.Equals(TrackSearchQuery, normalized, StringComparison.Ordinal)) return;
        TrackSearchQuery = normalized;
        NotifySelectionChanged();
    }

    public static void ClearTrackFilters()
    {
        ActiveCategoryFilter = null;
        OnlyMissingFilter = false;
        OnlyHighRatedFilter = false;
        NotifySelectionChanged();
    }

    public static void SetActivePlaylist(PlaylistDocument? playlist)
    {
        if (ReferenceEquals(ActivePlaylist, playlist)) return;
        ActivePlaylist = playlist;
        _selectedTracks.Clear();
        _selectionAnchor = null;
        SelectedTrack = null;
        string targetId = playlist?.Id ?? string.Empty;
        if (!string.Equals(Settings.LastActivePlaylistId.Value, targetId, StringComparison.Ordinal))
        {
            Settings.LastActivePlaylistId.Value = targetId;
            ApplicationServices.SaveSettings();
        }
        NotifySelectionChanged();
    }

    public static void SetSelectedTrack(TrackItem? track)
    {
        _selectedTracks.Clear();
        if (track is not null) _selectedTracks.Add(track);
        _selectionAnchor = track;
        SelectedTrack = track;
        NotifySelectionChanged();
    }

    public static void ToggleTrackSelection(TrackItem track)
    {
        if (!_selectedTracks.Remove(track))
        {
            _selectedTracks.Add(track);
            SelectedTrack = track;
            _selectionAnchor = track;
        }
        else if (ReferenceEquals(SelectedTrack, track))
        {
            SelectedTrack = _selectedTracks.FirstOrDefault();
        }
        NotifySelectionChanged();
    }

    public static void SelectTrackRange(IReadOnlyList<TrackItem> orderedVisible, TrackItem toTrack)
    {
        if (orderedVisible.Count == 0) return;
        int toIdx = -1;
        int fromIdx = -1;
        for (int i = 0; i < orderedVisible.Count; i++)
        {
            if (ReferenceEquals(orderedVisible[i], toTrack)) toIdx = i;
            if (_selectionAnchor is not null && ReferenceEquals(orderedVisible[i], _selectionAnchor)) fromIdx = i;
        }
        if (toIdx < 0) { SetSelectedTrack(toTrack); return; }
        if (fromIdx < 0) fromIdx = toIdx;

        _selectedTracks.Clear();
        int lo = Math.Min(fromIdx, toIdx);
        int hi = Math.Max(fromIdx, toIdx);
        for (int i = lo; i <= hi; i++) _selectedTracks.Add(orderedVisible[i]);
        SelectedTrack = toTrack;
        NotifySelectionChanged();
    }

    public static void SelectAllTracks(IEnumerable<TrackItem> visibleTracks)
    {
        _selectedTracks.Clear();
        foreach (var t in visibleTracks) _selectedTracks.Add(t);
        SelectedTrack = _selectedTracks.FirstOrDefault();
        _selectionAnchor = SelectedTrack;
        NotifySelectionChanged();
    }

    public static int InvertTrackSelection(IReadOnlyList<TrackItem> visibleTracks)
    {
        HashSet<TrackItem> next = [];
        foreach (var t in visibleTracks)
        {
            if (!_selectedTracks.Contains(t)) next.Add(t);
        }
        _selectedTracks.Clear();
        foreach (var t in next) _selectedTracks.Add(t);
        SelectedTrack = _selectedTracks.FirstOrDefault();
        _selectionAnchor = SelectedTrack;
        NotifySelectionChanged();
        return _selectedTracks.Count;
    }

    public static void ClearTrackSelection()
    {
        if (_selectedTracks.Count == 0 && SelectedTrack is null) return;
        _selectedTracks.Clear();
        SelectedTrack = null;
        _selectionAnchor = null;
        NotifySelectionChanged();
    }

    public static bool IsTrackSelected(TrackItem track) => _selectedTracks.Contains(track);

    static TrackItem CloneTrackItem(TrackItem t, bool? forceMissing = null)
    {
        var cloned = TrackItem.FromFilePath(t.FilePath);
        cloned.Title = t.Title;
        cloned.Artist = t.Artist;
        cloned.DurationSeconds = t.DurationSeconds;
        cloned.TrackGuid = t.TrackGuid;
        cloned.FileSizeBytes = t.FileSizeBytes;
        cloned.Rating = t.Rating;
        cloned.GainDb = t.GainDb;
        cloned.Note = t.Note;
        cloned.PlayCount = t.PlayCount;
        cloned.Bookmarks = [.. t.Bookmarks.Select(b => new TrackCueBookmark { Seconds = b.Seconds, Label = b.Label })];
        cloned.IsMissing = forceMissing ?? t.IsMissing;
        return cloned;
    }

    static void PushUndo(PlaylistDocument playlist, string label)
    {
        if (_undoStack.Count >= MaxUndoEntries)
        {
            var kept = _undoStack.Take(MaxUndoEntries - 1).Reverse().ToList();
            _undoStack.Clear();
            foreach (var k in kept) _undoStack.Push(k);
        }
        _undoStack.Push(new PlaylistUndoEntry(playlist.Id, label, [.. playlist.Tracks.Select(t => CloneTrackItem(t))]));
    }

    public static string? UndoLastAction()
    {
        if (_undoStack.Count == 0) return null;
        var entry = _undoStack.Pop();
        var pl = _playlists.FirstOrDefault(p => p.Id == entry.PlaylistId);
        if (pl is null) return null;

        pl.Tracks = [.. entry.TracksSnapshot];
        SavePlaylist(pl);
        NotifyChanged();
        NotifySelectionChanged();
        return entry.Label;
    }

    public static void MovePlaylist(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= _playlists.Count) return;
        toIndex = Math.Clamp(toIndex, 0, _playlists.Count - 1);
        if (fromIndex == toIndex) return;
        var item = _playlists[fromIndex];
        _playlists.RemoveAt(fromIndex);
        _playlists.Insert(toIndex, item);
        EnsureActivePlaylistValid();
        NotifyChanged();
        NotifySelectionChanged();
    }

    public static bool DeletePlaylist(PlaylistDocument playlist)
    {
        if (_playlists.Count <= 1) return false;
        if (!_playlists.Remove(playlist)) return false;
        if (!string.IsNullOrWhiteSpace(playlist.FilePath) && File.Exists(playlist.FilePath))
        {
            try { File.Delete(playlist.FilePath); }
            catch (Exception ex) { Log($"Playlist file delete failed for '{Path.GetFileName(playlist.FilePath)}': {ex.Message}", isRun: IsLogEnabled); }
        }
        if (ReferenceEquals(ActivePlaylist, playlist))
            SetActivePlaylist(_playlists.FirstOrDefault());
        NotifyChanged();
        return true;
    }

    /// <summary>Loads all saved .mcppl playlists from UserData\Playlists.</summary>
    public static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        TrackIdentityService.EnsureLoaded();
        ReloadFromUserData();
    }

    public static void ReloadFromUserData()
    {
        _playlists.Clear();
        Directory.CreateDirectory(FilePaths.PlaylistsDirectory);

        foreach (string file in Directory.GetFiles(FilePaths.PlaylistsDirectory, "*" + AppConstants.CustomPlaylistExtension)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var doc = LoadMcppl(file);
                _playlists.Add(doc);
            }
            catch (Exception ex)
            {
                Log($"Failed loading playlist '{Path.GetFileName(file)}': {ex.Message}", isRun: IsLogEnabled);
            }
        }

        if (_playlists.Count == 0)
        {
            // Start with one clean default playlist pinned to key [1] so 1-click/1-key workflow works immediately
            var fav = CreatePlaylist("Favoriler", hotkeySlot: 1);
            Log($"Created default playlist '{fav.Name}'", isRun: IsLogEnabled);
        }

        EnsureActivePlaylistValid();
        NotifyChanged();
        NotifySelectionChanged();
    }

    /// <summary>Creates a new portable .mcppl playlist in UserData\Playlists.</summary>
    public static PlaylistDocument CreatePlaylist(string name, int? hotkeySlot = null)
    {
        Directory.CreateDirectory(FilePaths.PlaylistsDirectory);
        string cleanName = string.IsNullOrWhiteSpace(name) ? "Yeni Playlist" : name.Trim();
        string safeFile = SanitizeFileName(cleanName);
        string path = Path.Combine(FilePaths.PlaylistsDirectory, safeFile + AppConstants.CustomPlaylistExtension);
        int suffix = 2;
        while (File.Exists(path))
            path = Path.Combine(FilePaths.PlaylistsDirectory, $"{safeFile}_{suffix++}{AppConstants.CustomPlaylistExtension}");

        if (hotkeySlot is >= 1 and <= 9)
        {
            foreach (var p in _playlists)
            {
                if (p.HotkeySlot == hotkeySlot)
                {
                    p.HotkeySlot = null;
                    SavePlaylist(p);
                }
            }
        }

        var doc = new PlaylistDocument
        {
            Name = cleanName,
            FilePath = path,
            HotkeySlot = hotkeySlot
        };
        _playlists.Add(doc);
        SavePlaylist(doc);
        NotifyChanged();
        return doc;
    }

    public static void RenamePlaylist(PlaylistDocument playlist, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return;
        playlist.Name = newName.Trim();
        SavePlaylist(playlist);
        EnsureActivePlaylistValid();
        NotifyChanged();
        NotifySelectionChanged();
    }

    public static void SetHotkeySlot(PlaylistDocument playlist, int? slot)
    {
        if (slot is < 1 or > 9) slot = null;
        if (slot.HasValue)
        {
            foreach (var p in _playlists)
            {
                if (p.HotkeySlot == slot && p != playlist)
                {
                    p.HotkeySlot = null;
                    SavePlaylist(p);
                }
            }
        }
        playlist.HotkeySlot = slot;
        SavePlaylist(playlist);
        EnsureActivePlaylistValid();
        NotifyChanged();
        NotifySelectionChanged();
    }

    public static PlaylistDocument? GetByHotkeySlot(int slot) =>
        _playlists.FirstOrDefault(p => p.HotkeySlot == slot);

    /// <summary>Assigns sequential hotkey slots [1..9] to the first 9 playlists in current order and clears the rest.</summary>
    public static int AutoAssignHotkeySlots()
    {
        int assigned = 0;
        for (int i = 0; i < _playlists.Count; i++)
        {
            int? target = i < 9 ? i + 1 : null;
            if (_playlists[i].HotkeySlot != target)
            {
                _playlists[i].HotkeySlot = target;
                SavePlaylist(_playlists[i]);
            }
            if (target.HasValue) assigned++;
        }
        NotifyChanged();
        NotifySelectionChanged();
        return assigned;
    }

    /// <summary>Sorts the playlist list itself by hotkey slot, alphabetical name, track count, total duration, or missing tracks.</summary>
    public static void SortPlaylists(string mode)
    {
        if (_playlists.Count <= 1) return;
        List<PlaylistDocument> sorted = mode switch
        {
            "name-asc" => [.. _playlists.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
            "count-desc" => [.. _playlists.OrderByDescending(p => p.Tracks.Count).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
            "duration-desc" => [.. _playlists.OrderByDescending(p => p.Tracks.Sum(t => t.DurationSeconds > 0 ? t.DurationSeconds : 0)).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
            "plays-desc" => [.. _playlists.OrderByDescending(p => p.Tracks.Sum(t => t.PlayCount)).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
            "rated-desc" => [.. _playlists.OrderByDescending(p => p.Tracks.Count(t => t.Rating > 0)).ThenByDescending(p => p.Tracks.Sum(t => t.Rating)).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
            "missing-desc" => [.. _playlists.OrderByDescending(p => p.MissingCount).ThenByDescending(p => p.Tracks.Count).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
            _ => [.. _playlists.OrderBy(p => p.HotkeySlot ?? 99).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)]
        };
        _playlists.Clear();
        _playlists.AddRange(sorted);
        NotifyChanged();
    }

    public static bool MovePlaylist(PlaylistDocument playlist, int delta)
    {
        int idx = _playlists.IndexOf(playlist);
        if (idx < 0) return false;
        int next = Math.Clamp(idx + delta, 0, _playlists.Count - 1);
        if (next == idx) return false;
        _playlists.RemoveAt(idx);
        _playlists.Insert(next, playlist);
        NotifyChanged();
        return true;
    }

    /// <summary>Adds a track to a playlist, stamps its GUID asynchronously (if enabled), and persists the playlist.</summary>
    public static bool AddTrack(PlaylistDocument playlist, TrackItem track, bool preventDuplicates = true)
    {
        if (preventDuplicates && playlist.Tracks.Any(t =>
            string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrEmpty(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }

        var clone = TrackItem.FromFilePath(track.FilePath, track.FileSizeBytes);
        clone.Title = track.Title;
        clone.Artist = track.Artist;
        clone.DurationSeconds = track.DurationSeconds;
        clone.TrackGuid = track.TrackGuid ?? TrackIdentityService.ReadGuid(track.FilePath);
        clone.Rating = track.Rating;
        clone.GainDb = track.GainDb;
        clone.Note = track.Note;
        clone.PlayCount = track.PlayCount;
        if (track.Bookmarks.Count > 0)
            clone.Bookmarks = [.. track.Bookmarks.Select(b => new TrackCueBookmark { Seconds = b.Seconds, Label = b.Label })];
        clone.IsMissing = !File.Exists(clone.FilePath);

        playlist.Tracks.Add(clone);
        SavePlaylist(playlist);
        NotifyChanged();

        // Background GUID stamping so 1-click/hotkey add returns instantaneously without clashing with active open audio handles
        if (Settings.AutoStampGuid.Value && File.Exists(clone.FilePath))
        {
            _ = Task.Run(() =>
            {
                bool isCurrentlyOpen = string.Equals(Audio.AudioEngine.CurrentTrack?.FilePath, clone.FilePath, StringComparison.OrdinalIgnoreCase);
                string? stamped = TrackIdentityService.EnsureTrackGuid(clone, writeCommentTag: !isCurrentlyOpen);
                if (!string.IsNullOrEmpty(stamped))
                {
                    clone.TrackGuid = stamped;
                    SavePlaylist(playlist);
                }
            });
        }

        return true;
    }

    public static int AddTracks(PlaylistDocument playlist, IEnumerable<TrackItem> tracks, bool preventDuplicates = true)
    {
        int added = 0;
        foreach (var t in tracks)
        {
            if (AddTrack(playlist, t, preventDuplicates)) added++;
        }
        return added;
    }

    public static void RemoveTrackAt(PlaylistDocument playlist, int index)
    {
        if (index < 0 || index >= playlist.Tracks.Count) return;
        PushUndo(playlist, "Parça kaldırma");
        var removed = playlist.Tracks[index];
        playlist.Tracks.RemoveAt(index);
        _selectedTracks.Remove(removed);
        SavePlaylist(playlist);
        EnsureActivePlaylistValid();
        NotifyChanged();
        NotifySelectionChanged();
    }

    public static int RemoveTracks(PlaylistDocument playlist, IEnumerable<TrackItem> targets)
    {
        HashSet<TrackItem> set = [.. targets];
        if (set.Count == 0) return 0;
        PushUndo(playlist, $"{set.Count} parça kaldırma");
        int removed = playlist.Tracks.RemoveAll(t => set.Contains(t));
        if (removed > 0)
        {
            foreach (var t in set) _selectedTracks.Remove(t);
            if (SelectedTrack is not null && set.Contains(SelectedTrack))
                SelectedTrack = _selectedTracks.FirstOrDefault();
            SavePlaylist(playlist);
            NotifyChanged();
            NotifySelectionChanged();
        }
        return removed;
    }

    public static void MoveTrack(PlaylistDocument playlist, int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= playlist.Tracks.Count) return;
        toIndex = Math.Clamp(toIndex, 0, playlist.Tracks.Count - 1);
        if (fromIndex == toIndex) return;

        PushUndo(playlist, "Sıra değiştirme");
        var item = playlist.Tracks[fromIndex];
        playlist.Tracks.RemoveAt(fromIndex);
        playlist.Tracks.Insert(toIndex, item);
        SavePlaylist(playlist);
        EnsureActivePlaylistValid();
        NotifyChanged();
        NotifySelectionChanged();
    }

    public static bool MoveTracksToEdge(PlaylistDocument playlist, IEnumerable<TrackItem> tracks, bool toTop)
    {
        HashSet<TrackItem> targetSet = [.. tracks];
        if (targetSet.Count == 0 || playlist.Tracks.Count < 2) return false;
        var moving = playlist.Tracks.Where(t => targetSet.Contains(t)).ToList();
        if (moving.Count == 0 || moving.Count == playlist.Tracks.Count) return false;
        var remaining = playlist.Tracks.Where(t => !targetSet.Contains(t)).ToList();
        List<TrackItem> nextOrder = toTop ? [.. moving, .. remaining] : [.. remaining, .. moving];
        if (nextOrder.SequenceEqual(playlist.Tracks)) return false;

        PushUndo(playlist, toTop ? "En üste taşıma" : "En alta taşıma");
        playlist.Tracks.Clear();
        playlist.Tracks.AddRange(nextOrder);
        SavePlaylist(playlist);
        NotifyChanged();
        return true;
    }

    public static int RemoveDuplicates(PlaylistDocument playlist)
    {
        HashSet<string> seenPaths = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> seenGuids = new(StringComparer.OrdinalIgnoreCase);
        List<TrackItem> unique = new(playlist.Tracks.Count);
        int removed = 0;

        foreach (var t in playlist.Tracks)
        {
            bool dupPath = !seenPaths.Add(t.FilePath);
            bool dupGuid = !string.IsNullOrWhiteSpace(t.TrackGuid) && !seenGuids.Add(t.TrackGuid);
            if (dupPath || dupGuid) { removed++; continue; }
            unique.Add(t);
        }

        if (removed > 0)
        {
            PushUndo(playlist, "Yinelenen temizleme");
            playlist.Tracks = unique;
            SavePlaylist(playlist);
            NotifyChanged();
        }
        return removed;
    }

    /// <summary>Removes duplicate tracks across ALL playlists (recording Undo snapshots for each modified list).</summary>
    public static (int PlaylistsCleaned, int TotalRemoved) RemoveDuplicatesAllPlaylists()
    {
        int lists = 0, total = 0;
        foreach (var pl in _playlists)
        {
            int n = RemoveDuplicates(pl);
            if (n > 0) { lists++; total += n; }
        }
        return (lists, total);
    }

    public static void SortTracks(PlaylistDocument playlist, string sortKey)
    {
        if (playlist.Tracks.Count <= 1) return;
        PushUndo(playlist, sortKey switch { "shuffle" => "Listeyi karıştırma", "reverse" => "Sırayı tersine çevirme", _ => "Sıralama" });
        playlist.Tracks = sortKey switch
        {
            "title-asc" => [.. playlist.Tracks.OrderBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "title-desc" => [.. playlist.Tracks.OrderByDescending(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "artist" => [.. playlist.Tracks.OrderBy(t => string.IsNullOrWhiteSpace(t.Artist) ? "\uFFFF" : t.Artist, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "artist-desc" => [.. playlist.Tracks.OrderByDescending(t => t.Artist ?? string.Empty, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "format" => [.. playlist.Tracks.OrderBy(t => t.FormatBadge, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "format-desc" => [.. playlist.Tracks.OrderByDescending(t => t.FormatBadge, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "category" => [.. playlist.Tracks.OrderBy(t => t.Category).ThenBy(t => t.FormatBadge, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "category-desc" => [.. playlist.Tracks.OrderByDescending(t => t.Category).ThenBy(t => t.FormatBadge, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "folder" => [.. playlist.Tracks.OrderBy(t => t.FolderName, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "folder-desc" => [.. playlist.Tracks.OrderByDescending(t => t.FolderName, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "plays" => [.. playlist.Tracks.OrderByDescending(t => t.PlayCount).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "plays-asc" => [.. playlist.Tracks.OrderBy(t => t.PlayCount).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "rating" => [.. playlist.Tracks.OrderByDescending(t => t.Rating).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "rating-asc" => [.. playlist.Tracks.OrderBy(t => t.Rating).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "duration" => [.. playlist.Tracks.OrderByDescending(t => t.DurationSeconds).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "duration-asc" => [.. playlist.Tracks.OrderBy(t => t.DurationSeconds <= 0 ? double.MaxValue : t.DurationSeconds).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "size-desc" => [.. playlist.Tracks.OrderByDescending(GetTrackFileLength).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "size-asc" => [.. playlist.Tracks.OrderBy(t => GetTrackFileLength(t) is var l && l < 0 ? long.MaxValue : l).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "date-desc" => [.. playlist.Tracks.OrderByDescending(GetTrackLastWriteTicks).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "date-asc" => [.. playlist.Tracks.OrderBy(t => GetTrackLastWriteTicks(t) is var d && d <= 0 ? long.MaxValue : d).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "shuffle" => ShuffleList(playlist.Tracks),
            "reverse" => [.. playlist.Tracks.AsEnumerable().Reverse()],
            _ => playlist.Tracks
        };
        SavePlaylist(playlist);
        NotifyChanged();
    }

    static long GetTrackFileLength(TrackItem t)
    {
        if (t.IsMissing || string.IsNullOrWhiteSpace(t.FilePath)) return -1;
        try { return File.Exists(t.FilePath) ? new FileInfo(t.FilePath).Length : -1; }
        catch { return -1; }
    }

    static long GetTrackLastWriteTicks(TrackItem t)
    {
        if (t.IsMissing || string.IsNullOrWhiteSpace(t.FilePath)) return 0;
        try { return File.Exists(t.FilePath) ? File.GetLastWriteTimeUtc(t.FilePath).Ticks : 0; }
        catch { return 0; }
    }

    static List<TrackItem> ShuffleList(List<TrackItem> src)
    {
        List<TrackItem> copy = [.. src];
        var rng = Random.Shared;
        for (int i = copy.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }
        return copy;
    }

    public static int RemoveMissingTracks(PlaylistDocument playlist)
    {
        if (!playlist.Tracks.Any(t => t.IsMissing || !File.Exists(t.FilePath))) return 0;
        PushUndo(playlist, "Eksik parça temizleme");
        int removed = playlist.Tracks.RemoveAll(t => t.IsMissing || !File.Exists(t.FilePath));
        if (removed > 0)
        {
            SavePlaylist(playlist);
            NotifyChanged();
        }
        return removed;
    }

    /// <summary>Removes missing tracks across ALL playlists (recording Undo snapshots for each modified list).</summary>
    public static (int PlaylistsCleaned, int TotalRemoved) RemoveMissingAllPlaylists()
    {
        int lists = 0, total = 0;
        foreach (var pl in _playlists)
        {
            int n = RemoveMissingTracks(pl);
            if (n > 0) { lists++; total += n; }
        }
        return (lists, total);
    }

    /// <summary>Parses "Artist - Title" from a single track's filename and syncs across all matching playlist entries.</summary>
    public static bool ParseSingleTrackArtistFromFilename(TrackItem track)
    {
        string raw = Path.GetFileNameWithoutExtension(track.FilePath);
        int sep = raw.IndexOf(" - ", StringComparison.Ordinal);
        if (sep <= 0 || sep + 3 >= raw.Length) return false;
        string art = raw[..sep].Trim();
        string ttl = raw[(sep + 3)..].Trim();
        if (art.Length == 0 || ttl.Length == 0) return false;

        track.Artist = art;
        track.Title = ttl;
        foreach (var pl in _playlists)
        {
            bool dirty = false;
            foreach (var t in pl.Tracks)
            {
                bool same = string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase));
                if (!same) continue;
                t.Artist = art;
                t.Title = ttl;
                dirty = true;
            }
            if (dirty) SavePlaylist(pl);
        }
        NotifyChanged();
        return true;
    }

    public static int ParseArtistsFromFilenames(PlaylistDocument playlist)
    {
        List<(TrackItem Track, string Artist, string Title)> updates = [];
        foreach (var t in playlist.Tracks)
        {
            if (!string.IsNullOrWhiteSpace(t.Artist)) continue;
            string raw = Path.GetFileNameWithoutExtension(t.FilePath).Trim();
            if (raw.Length < 5) continue;

            // Strip leading track numbers like "01. ", "02 - ", "03_ "
            string clean = System.Text.RegularExpressions.Regex.Replace(raw, @"^\d{1,3}\s*[\.\-_)]\s*", "").Trim();
            string[] seps = [" - ", " – ", " — "];
            int sepIdx = -1;
            string usedSep = " - ";
            foreach (string s in seps)
            {
                int idx = clean.IndexOf(s, StringComparison.Ordinal);
                if (idx > 0) { sepIdx = idx; usedSep = s; break; }
            }
            if (sepIdx <= 0) continue;

            string artist = clean[..sepIdx].Trim();
            string title = clean[(sepIdx + usedSep.Length)..].Trim();
            if (artist.Length >= 2 && title.Length >= 2 && !artist.All(char.IsDigit))
                updates.Add((t, artist, title));
        }

        if (updates.Count == 0) return 0;
        PushUndo(playlist, $"{updates.Count} parçada Sanatçı-Başlık ayrıştırma");
        foreach (var (tr, art, ttl) in updates)
        {
            tr.Artist = art;
            tr.Title = ttl;
        }
        SavePlaylist(playlist);
        NotifyChanged();
        return updates.Count;
    }

    public static int CopyAllTracks(PlaylistDocument source, PlaylistDocument target)
    {
        if (ReferenceEquals(source, target)) return 0;
        PushUndo(target, $"'{source.Name}' birleştirme");
        return AddTracks(target, source.Tracks, preventDuplicates: true);
    }

    public static PlaylistDocument? CreateSmartPlaylist(string kind)
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> plCount = new(StringComparer.OrdinalIgnoreCase);
        List<TrackItem> allUnique = [];
        foreach (var pl in _playlists)
        {
            HashSet<string> seenInThisPl = new(StringComparer.OrdinalIgnoreCase);
            foreach (var t in pl.Tracks)
            {
                string key = !string.IsNullOrWhiteSpace(t.TrackGuid) ? t.TrackGuid : t.FilePath;
                if (seenInThisPl.Add(key))
                    plCount[key] = plCount.TryGetValue(key, out int c) ? c + 1 : 1;
                if (seen.Add(key)) allUnique.Add(t);
            }
        }

        (string Name, List<TrackItem> Tracks) picked = kind switch
        {
            "top-rated" => ("★4+ Seçkim", allUnique.Where(t => t.Rating >= 4).OrderByDescending(t => t.Rating).ThenBy(t => t.DisplayTitle).ToList()),
            "keygen" => ("Keygen Koleksiyonu", allUnique.Where(t => t.Category == AudioFormatCategory.Keygen).OrderBy(t => t.DisplayTitle).ToList()),
            "retro" => ("Retro & Demoscene", allUnique.Where(t => t.Category is AudioFormatCategory.Keygen or AudioFormatCategory.Console or AudioFormatCategory.Exotic or AudioFormatCategory.Telecom).OrderBy(t => t.Category).ThenBy(t => t.DisplayTitle).ToList()),
            "most-played" => ("En Çok Dinlenenler", allUnique.Where(t => t.PlayCount > 0).OrderByDescending(t => t.PlayCount).Take(50).ToList()),
            "unplayed" => ("Hiç Dinlenmemişler", allUnique.Where(t => t.PlayCount == 0 && !t.IsMissing).OrderBy(t => t.DisplayTitle).ToList()),
            "unrated" => ("Puanlanmamışlar", allUnique.Where(t => t.Rating == 0 && !t.IsMissing).OrderBy(t => t.DisplayTitle).ToList()),
            "bookmarked" => ("Yer İmli Parçalar", allUnique.Where(t => t.Bookmarks.Count > 0 && !t.IsMissing).OrderByDescending(t => t.Bookmarks.Count).ThenBy(t => t.DisplayTitle).ToList()),
            "noted" => ("Not & Etiketli Parçalar", allUnique.Where(t => !string.IsNullOrWhiteSpace(t.Note) && !t.IsMissing).OrderBy(t => t.DisplayTitle).ToList()),
            "gained" => ("Ses Telafili Parçalar", allUnique.Where(t => MathF.Abs(t.GainDb) >= 0.1f && !t.IsMissing).OrderByDescending(t => MathF.Abs(t.GainDb)).ToList()),
            "long" => ("Uzun Parçalar (4+ dk)", allUnique.Where(t => t.DurationSeconds >= 240 && !t.IsMissing).OrderByDescending(t => t.DurationSeconds).ToList()),
            "short" => ("Kısa Parçalar (< 2 dk)", allUnique.Where(t => t.DurationSeconds > 0 && t.DurationSeconds < 120 && !t.IsMissing).OrderBy(t => t.DurationSeconds).ToList()),
            "lossless" => ("Kayıpsız Arşiv (FLAC/WAV)", allUnique.Where(t => t.Category == AudioFormatCategory.Lossless && !t.IsMissing).OrderBy(t => t.DisplayTitle).ToList()),
            "recent-files" => ("En Yeni Dosyalar (Son 30)", allUnique.Where(t => !t.IsMissing && GetTrackLastWriteTicks(t) > 0).OrderByDescending(GetTrackLastWriteTicks).Take(30).ToList()),
            "no-artist" => ("Sanatçısız Parçalar", allUnique.Where(t => string.IsNullOrWhiteSpace(t.Artist) && !t.IsMissing).OrderBy(t => t.DisplayTitle).ToList()),
            "all-missing" => ("Tüm Eksik Parçalar", allUnique.Where(t => t.IsMissing).OrderBy(t => t.DisplayTitle).ToList()),
            "unique-only" => ("Yalnızca Tek Listedekiler", allUnique.Where(t => !t.IsMissing && plCount.GetValueOrDefault(!string.IsNullOrWhiteSpace(t.TrackGuid) ? t.TrackGuid : t.FilePath) == 1).OrderBy(t => t.DisplayTitle).ToList()),
            "high-gain" => ("Yüksek Telafililer (≥3 dB)", allUnique.Where(t => MathF.Abs(t.GainDb) >= 3.0f && !t.IsMissing).OrderByDescending(t => MathF.Abs(t.GainDb)).ToList()),
            "console-chip" => ("Konsol & Chiptune Seçkisi", allUnique.Where(t => t.Category == AudioFormatCategory.Console && !t.IsMissing).OrderBy(t => t.DisplayTitle).ToList()),
            _ => ("Akıllı Seçki", [])
        };

        if (picked.Tracks.Count == 0) return null;
        return CreatePlaylistFromTracks(picked.Name, picked.Tracks);
    }

    /// <summary>Creates a new non-destructive playlist containing up to <paramref name="maxCount"/> random tracks from <paramref name="source"/>.</summary>
    public static PlaylistDocument? CreateRandomSamplePlaylist(PlaylistDocument source, int maxCount = 15)
    {
        var pool = source.Tracks.Where(t => !t.IsMissing).ToList();
        if (pool.Count == 0) pool = [.. source.Tracks];
        if (pool.Count == 0) return null;
        var shuffled = ShuffleList(pool);
        int take = Math.Min(Math.Max(1, maxCount), shuffled.Count);
        return CreatePlaylistFromTracks($"{source.Name} · Rastgele {take}", shuffled.Take(take));
    }

    public static List<PlaylistDocument> SplitPlaylistByCategory(PlaylistDocument source)
    {
        var groups = source.Tracks.GroupBy(t => t.Category).Where(g => g.Any()).ToList();
        if (groups.Count < 2) return [];
        List<PlaylistDocument> created = [];
        foreach (var grp in groups.OrderByDescending(g => g.Count()))
        {
            string catName = FormatCatalog.GetCategoryDisplayName(grp.Key);
            var pl = CreatePlaylistFromTracks($"{source.Name} · {catName}", grp.ToList());
            created.Add(pl);
        }
        return created;
    }

    public static List<PlaylistDocument> SplitPlaylistByFolder(PlaylistDocument source)
    {
        var groups = source.Tracks
            .Where(t => !string.IsNullOrWhiteSpace(t.FolderName))
            .GroupBy(t => t.FolderName, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Take(12)
            .ToList();
        if (groups.Count < 2) return [];
        List<PlaylistDocument> created = [];
        foreach (var grp in groups)
        {
            var pl = CreatePlaylistFromTracks($"{source.Name} · {grp.Key}", grp.ToList());
            created.Add(pl);
        }
        return created;
    }

    /// <summary>Splits a large playlist into sequential non-destructive chunks of <paramref name="chunkSize"/> tracks.</summary>
    public static List<PlaylistDocument> SplitPlaylistIntoChunks(PlaylistDocument source, int chunkSize = 50)
    {
        if (chunkSize < 2 || source.Tracks.Count <= chunkSize) return [];
        List<PlaylistDocument> created = [];
        int partNo = 1;
        for (int i = 0; i < source.Tracks.Count; i += chunkSize)
        {
            var slice = source.Tracks.Skip(i).Take(chunkSize).ToList();
            var pl = CreatePlaylistFromTracks($"{source.Name} · Bölüm {partNo++}", slice);
            created.Add(pl);
        }
        return created;
    }

    /// <summary>
    /// Scans all unique folders represented in <paramref name="playlist"/> and adds any newly discovered
    /// supported audio files not already present in that playlist (checked by full path and move-proof GUID).
    /// </summary>
    public static async Task<(int FoldersScanned, int AddedCount)> ScanNewFilesInPlaylistFoldersAsync(PlaylistDocument playlist, CancellationToken ct = default)
    {
        HashSet<string> dirs = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> knownPaths = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> knownGuids = new(StringComparer.OrdinalIgnoreCase);

        foreach (var t in playlist.Tracks)
        {
            if (!string.IsNullOrWhiteSpace(t.FilePath))
            {
                knownPaths.Add(t.FilePath);
                string? d = Path.GetDirectoryName(t.FilePath);
                if (!string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
                    dirs.Add(d);
            }
            if (!string.IsNullOrWhiteSpace(t.TrackGuid))
                knownGuids.Add(t.TrackGuid);
        }

        if (dirs.Count == 0) return (0, 0);

        List<TrackItem> discovered = await Task.Run(() =>
        {
            List<TrackItem> found = [];
            foreach (string dir in dirs)
            {
                if (ct.IsCancellationRequested) break;
                try
                {
                    foreach (string f in Directory.EnumerateFiles(dir))
                    {
                        if (ct.IsCancellationRequested) break;
                        if (!FormatCatalog.IsSupportedAudioFile(f)) continue;
                        if (knownPaths.Contains(f)) continue;
                        string? g = TrackIdentityService.ReadGuid(f);
                        if (!string.IsNullOrWhiteSpace(g) && knownGuids.Contains(g)) continue;

                        var item = TrackItem.FromFilePath(f);
                        if (!string.IsNullOrWhiteSpace(g)) item.TrackGuid = g;
                        found.Add(item);
                        knownPaths.Add(f);
                        if (!string.IsNullOrWhiteSpace(g)) knownGuids.Add(g);
                    }
                }
                catch (Exception ex)
                {
                    Log($"Folder scan skipped: {ex.Message}", isRun: IsLogEnabled);
                }
            }
            return found;
        }, ct).ConfigureAwait(false);

        if (discovered.Count == 0) return (dirs.Count, 0);

        PushUndo(playlist, $"Klasörlerden {discovered.Count} yeni parça");
        int added = AddTracks(playlist, discovered, preventDuplicates: true);
        return (dirs.Count, added);
    }

    /// <summary>
    /// Scans a user-chosen folder and collects ONLY audio files that do not yet exist in any playlist
    /// (checked by both full path and move-proof GUID), creating a new curation playlist for them.
    /// </summary>
    public static async Task<UncategorizedScanResult> FindUncategorizedTracksInFolderAsync(string folderPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return new UncategorizedScanResult(0, 0, null);

        HashSet<string> knownPaths = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> knownGuids = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in _playlists)
        {
            foreach (var t in pl.Tracks)
            {
                if (!string.IsNullOrWhiteSpace(t.FilePath)) knownPaths.Add(t.FilePath);
                if (!string.IsNullOrWhiteSpace(t.TrackGuid)) knownGuids.Add(t.TrackGuid);
            }
        }

        var (scanned, fresh) = await Task.Run(() =>
        {
            int count = 0;
            List<TrackItem> found = [];
            var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, AttributesToSkip = FileAttributes.System };
            foreach (string file in Directory.EnumerateFiles(folderPath, "*", opts))
            {
                if (ct.IsCancellationRequested) break;
                if (!FormatCatalog.IsSupportedAudioFile(file)) continue;
                count++;
                if (knownPaths.Contains(file)) continue;
                string? existingGuid = TrackIdentityService.ReadGuid(file);
                if (!string.IsNullOrWhiteSpace(existingGuid) && knownGuids.Contains(existingGuid)) continue;

                var item = TrackItem.FromFilePath(file);
                if (!string.IsNullOrWhiteSpace(existingGuid)) item.TrackGuid = existingGuid;
                found.Add(item);
            }
            return (count, found);
        }, ct).ConfigureAwait(false);

        if (fresh.Count == 0)
            return new UncategorizedScanResult(scanned, 0, null);

        string folderTitle = Path.GetFileName(folderPath.TrimEnd('\\', '/'));
        string plName = string.IsNullOrWhiteSpace(folderTitle) ? "Listelenmemiş" : $"Listelenmemiş ({folderTitle})";
        var created = CreatePlaylistFromTracks(plName, fresh);
        return new UncategorizedScanResult(scanned, fresh.Count, created);
    }

    /// <summary>Stamps and verifies move-proof GUIDs across every track in every playlist.</summary>
    public static async Task<BatchGuidAuditResult> BatchStampAllPlaylistsAsync(CancellationToken ct = default)
    {
        var snapshot = _playlists.ToList();
        return await Task.Run(() =>
        {
            int total = 0, newly = 0, already = 0, missing = 0;
            HashSet<string> processedPaths = new(StringComparer.OrdinalIgnoreCase);
            foreach (var pl in snapshot)
            {
                if (ct.IsCancellationRequested) break;
                bool dirty = false;
                foreach (var t in pl.Tracks)
                {
                    if (ct.IsCancellationRequested) break;
                    total++;
                    if (!File.Exists(t.FilePath))
                    {
                        t.IsMissing = true;
                        missing++;
                        continue;
                    }
                    t.IsMissing = false;
                    bool hadGuid = !string.IsNullOrWhiteSpace(t.TrackGuid);
                    bool isPlayingNow = string.Equals(AudioEngine.CurrentTrack?.FilePath, t.FilePath, StringComparison.OrdinalIgnoreCase);
                    if (processedPaths.Add(t.FilePath))
                    {
                        string? g = TrackIdentityService.EnsureTrackGuid(t, writeCommentTag: !isPlayingNow);
                        if (!string.IsNullOrWhiteSpace(g))
                        {
                            if (!hadGuid) { newly++; dirty = true; }
                            else already++;
                        }
                    }
                    else
                    {
                        string? g = TrackIdentityService.ReadGuid(t.FilePath);
                        if (!string.IsNullOrWhiteSpace(g) && string.IsNullOrWhiteSpace(t.TrackGuid))
                        {
                            t.TrackGuid = g;
                            newly++;
                            dirty = true;
                        }
                        else if (hadGuid) already++;
                    }
                }
                if (dirty) SavePlaylist(pl);
            }
            if (newly > 0) NotifyChanged();
            return new BatchGuidAuditResult(total, newly, already, missing);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Creates a timestamped ZIP snapshot of all .mcppl playlists, GUID index, layout config, and settings.</summary>
    public static (string ZipPath, int FileCount) CreateWorkspaceBackupZip()
    {
        string backupsDir = Path.Combine(AppPaths.UserData, "Backups");
        Directory.CreateDirectory(backupsDir);
        string zipPath = Path.Combine(backupsDir, $"MyCoolPlayer_Backup_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
        int count = 0;

        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            if (Directory.Exists(FilePaths.PlaylistsDirectory))
            {
                foreach (string file in Directory.EnumerateFiles(FilePaths.PlaylistsDirectory, "*" + AppConstants.CustomPlaylistExtension))
                {
                    archive.CreateEntryFromFile(file, $"Playlists/{Path.GetFileName(file)}", CompressionLevel.Optimal);
                    count++;
                }
            }
            if (File.Exists(FilePaths.TrackIdentityIndex))
            {
                archive.CreateEntryFromFile(FilePaths.TrackIdentityIndex, "IdentityData/TrackIdentityIndex.json", CompressionLevel.Optimal);
                count++;
            }
            if (File.Exists(FilePaths.LayoutConfigFile))
            {
                archive.CreateEntryFromFile(FilePaths.LayoutConfigFile, "LayoutData/LayoutConfig.json", CompressionLevel.Optimal);
                count++;
            }
            string cfgFile = Path.Combine(AppPaths.UserData, "config.txt");
            if (File.Exists(cfgFile))
            {
                archive.CreateEntryFromFile(cfgFile, "config.txt", CompressionLevel.Optimal);
                count++;
            }
            string eqFile = Path.Combine(AppPaths.UserData, "EqPresets.json");
            if (File.Exists(eqFile))
            {
                archive.CreateEntryFromFile(eqFile, "EqPresets.json", CompressionLevel.Optimal);
                count++;
            }
        }

        Log($"Created workspace backup '{Path.GetFileName(zipPath)}' ({count} file(s)).", isRun: IsLogEnabled);
        return (zipPath, count);
    }

    public static PlaylistDocument DuplicatePlaylist(PlaylistDocument source)
    {
        var copy = CreatePlaylist(EnsureUniquePlaylistName($"{source.Name} (Kopya)"));
        copy.Tracks = [.. source.Tracks.Select(t => CloneTrackItem(t))];
        SavePlaylist(copy);
        NotifyChanged();
        return copy;
    }

    /// <summary>Creates a new playlist containing only existing (non-missing) tracks without altering the original.</summary>
    public static PlaylistDocument? CloneExistingTracksOnly(PlaylistDocument source)
    {
        var existing = source.Tracks.Where(t => !t.IsMissing && File.Exists(t.FilePath)).ToList();
        if (existing.Count == 0) return null;
        var copy = CreatePlaylist(EnsureUniquePlaylistName($"{source.Name} (Mevcut)"));
        copy.Tracks = [.. existing.Select(t => CloneTrackItem(t, forceMissing: false))];
        SavePlaylist(copy);
        NotifyChanged();
        return copy;
    }

    public static PlaylistDocument CreatePlaylistFromTracks(string name, IEnumerable<TrackItem> tracks)
    {
        var created = CreatePlaylist(EnsureUniquePlaylistName(name));
        AddTracks(created, tracks, preventDuplicates: true);
        return created;
    }

    /// <summary>Merges all playlists into a single deduplicated master playlist without altering existing lists.</summary>
    public static PlaylistDocument? MergeAllPlaylistsIntoMaster()
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<TrackItem> all = [];
        foreach (var pl in _playlists)
        {
            foreach (var t in pl.Tracks)
            {
                string key = !string.IsNullOrWhiteSpace(t.TrackGuid) ? t.TrackGuid : t.FilePath;
                if (seen.Add(key)) all.Add(t);
            }
        }
        if (all.Count == 0) return null;
        return CreatePlaylistFromTracks("Tüm Koleksiyon (Birleşik)", all);
    }

    /// <summary>Creates a new playlist containing tracks that exist ONLY in <paramref name="source"/> and in no other playlist.</summary>
    public static PlaylistDocument? CreateExclusiveTracksPlaylist(PlaylistDocument source)
    {
        if (source.Tracks.Count == 0 || _playlists.Count < 2) return null;
        HashSet<string> otherPaths = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> otherGuids = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in _playlists)
        {
            if (ReferenceEquals(pl, source)) continue;
            foreach (var t in pl.Tracks)
            {
                otherPaths.Add(t.FilePath);
                if (!string.IsNullOrWhiteSpace(t.TrackGuid)) otherGuids.Add(t.TrackGuid);
            }
        }
        var exclusive = source.Tracks.Where(t =>
            !otherPaths.Contains(t.FilePath) &&
            (string.IsNullOrWhiteSpace(t.TrackGuid) || !otherGuids.Contains(t.TrackGuid))).ToList();
        if (exclusive.Count == 0) return null;
        return CreatePlaylistFromTracks($"{source.Name} (Yalnızca Burada)", exclusive);
    }

    /// <summary>Removes tracks from <paramref name="target"/> that already exist (by path or GUID) in <paramref name="toExclude"/>.</summary>
    public static int SubtractPlaylist(PlaylistDocument target, PlaylistDocument toExclude)
    {
        if (ReferenceEquals(target, toExclude) || target.Tracks.Count == 0 || toExclude.Tracks.Count == 0)
            return 0;

        HashSet<string> excludePaths = new(toExclude.Tracks.Select(t => t.FilePath), StringComparer.OrdinalIgnoreCase);
        HashSet<string> excludeGuids = new(toExclude.Tracks.Where(t => !string.IsNullOrWhiteSpace(t.TrackGuid)).Select(t => t.TrackGuid!), StringComparer.OrdinalIgnoreCase);

        bool ShouldDrop(TrackItem t) =>
            excludePaths.Contains(t.FilePath) ||
            (!string.IsNullOrWhiteSpace(t.TrackGuid) && excludeGuids.Contains(t.TrackGuid));

        if (!target.Tracks.Any(ShouldDrop)) return 0;

        PushUndo(target, $"'{toExclude.Name}' ayıklama");
        int removed = target.Tracks.RemoveAll(ShouldDrop);
        if (removed > 0)
        {
            SavePlaylist(target);
            NotifyChanged();
        }
        return removed;
    }

    /// <summary>Creates a new playlist containing only tracks present in BOTH playlists (by path or GUID).</summary>
    public static PlaylistDocument? IntersectPlaylists(PlaylistDocument first, PlaylistDocument second)
    {
        if (ReferenceEquals(first, second) || first.Tracks.Count == 0 || second.Tracks.Count == 0)
            return null;

        HashSet<string> secondPaths = new(second.Tracks.Select(t => t.FilePath), StringComparer.OrdinalIgnoreCase);
        HashSet<string> secondGuids = new(second.Tracks.Where(t => !string.IsNullOrWhiteSpace(t.TrackGuid)).Select(t => t.TrackGuid!), StringComparer.OrdinalIgnoreCase);

        var common = first.Tracks.Where(t =>
            secondPaths.Contains(t.FilePath) ||
            (!string.IsNullOrWhiteSpace(t.TrackGuid) && secondGuids.Contains(t.TrackGuid))).ToList();

        if (common.Count == 0) return null;
        return CreatePlaylistFromTracks($"Ortak ({first.Name} ∩ {second.Name})", common);
    }

    /// <summary>Creates a new non-destructive playlist containing tracks in <paramref name="source"/> that are NOT in <paramref name="exclude"/>.</summary>
    public static PlaylistDocument? DifferencePlaylists(PlaylistDocument source, PlaylistDocument exclude)
    {
        if (ReferenceEquals(source, exclude) || source.Tracks.Count == 0)
            return null;

        HashSet<string> exPaths = new(exclude.Tracks.Select(t => t.FilePath), StringComparer.OrdinalIgnoreCase);
        HashSet<string> exGuids = new(exclude.Tracks.Where(t => !string.IsNullOrWhiteSpace(t.TrackGuid)).Select(t => t.TrackGuid!), StringComparer.OrdinalIgnoreCase);

        var diff = source.Tracks.Where(t =>
            !exPaths.Contains(t.FilePath) &&
            (string.IsNullOrWhiteSpace(t.TrackGuid) || !exGuids.Contains(t.TrackGuid))).ToList();

        if (diff.Count == 0) return null;
        return CreatePlaylistFromTracks($"Fark ({source.Name} ∖ {exclude.Name})", diff);
    }

    /// <summary>
    /// Finds tracks inside a playlist that likely represent the same song across different folders or formats
    /// (normalized title match) and groups them into a non-destructive review playlist.
    /// </summary>
    public static PlaylistDocument? CreateProbableDuplicatesPlaylist(PlaylistDocument source)
    {
        static string NormalizeKey(TrackItem t)
        {
            string raw = t.DisplayTitle.ToLowerInvariant();
            var sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
                if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.ToString();
        }

        var groups = source.Tracks
            .GroupBy(NormalizeKey, StringComparer.Ordinal)
            .Where(g => g.Key.Length >= 3 && g.Count() > 1)
            .SelectMany(g => g)
            .ToList();

        if (groups.Count == 0) return null;
        return CreatePlaylistFromTracks($"Olası Kopyalar ({source.Name})", groups);
    }

    /// <summary>Finds tracks appearing in 2 or more playlists (by path or GUID) and gathers them into a non-destructive review list.</summary>
    public static PlaylistDocument? CreateCrossPlaylistDuplicatesPlaylist()
    {
        Dictionary<string, (TrackItem Sample, HashSet<string> PlaylistIds)> map = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in _playlists)
        {
            foreach (var t in pl.Tracks)
            {
                string key = !string.IsNullOrWhiteSpace(t.TrackGuid) ? $"guid:{t.TrackGuid}" : $"path:{t.FilePath}";
                if (!map.TryGetValue(key, out var entry))
                {
                    entry = (t, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                    map[key] = entry;
                }
                entry.PlaylistIds.Add(pl.Id);
            }
        }

        var shared = map.Values
            .Where(v => v.PlaylistIds.Count >= 2)
            .OrderByDescending(v => v.PlaylistIds.Count)
            .Select(v => v.Sample)
            .ToList();

        if (shared.Count == 0) return null;
        return CreatePlaylistFromTracks("Çoklu Listedeki Parçalar", shared);
    }

    /// <summary>Removes a track (matching by path or GUID) from every playlist it belongs to, recording Undo snapshots.</summary>
    public static int RemoveTrackFromAllPlaylists(TrackItem track)
    {
        int affectedLists = 0;
        foreach (var pl in _playlists)
        {
            var matches = pl.Tracks.Where(t =>
                string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase))).ToList();
            if (matches.Count == 0) continue;

            PushUndo(pl, $"Tüm listelerden kaldır: {track.DisplayTitle}");
            foreach (var m in matches) pl.Tracks.Remove(m);
            SavePlaylist(pl);
            affectedLists++;
        }
        if (affectedLists > 0) NotifyChanged();
        return affectedLists;
    }

    /// <summary>Computes aggregate listening &amp; collection metrics across all saved playlists.</summary>
    public static LibraryOverviewStats GetLibraryOverviewStats()
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<TrackItem> unique = [];
        int guidCovered = 0, highRated = 0, totalPlays = 0;
        double totalSec = 0;
        long totalBytes = 0;
        Dictionary<AudioFormatCategory, int> cats = [];
        Dictionary<string, int> exts = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> folders = new(StringComparer.OrdinalIgnoreCase);

        foreach (var pl in _playlists)
        {
            foreach (var t in pl.Tracks)
            {
                string key = !string.IsNullOrWhiteSpace(t.TrackGuid) ? t.TrackGuid : t.FilePath;
                if (!seen.Add(key)) continue;
                unique.Add(t);
                if (!string.IsNullOrWhiteSpace(t.TrackGuid)) guidCovered++;
                if (t.Rating >= 4) highRated++;
                totalPlays += Math.Max(0, t.PlayCount);
                if (t.DurationSeconds > 0) totalSec += t.DurationSeconds;
                if (!t.IsMissing)
                {
                    try { if (File.Exists(t.FilePath)) totalBytes += new FileInfo(t.FilePath).Length; }
                    catch (Exception ex) { Log($"Library stat size skipped for '{t.FileName}': {ex.Message}", isRun: IsLogEnabled); }
                }
                cats[t.Category] = cats.TryGetValue(t.Category, out int c) ? c + 1 : 1;
                string badge = t.FormatBadge;
                if (!string.IsNullOrWhiteSpace(badge))
                    exts[badge] = exts.TryGetValue(badge, out int ec) ? ec + 1 : 1;
                if (!string.IsNullOrWhiteSpace(t.FolderName))
                    folders[t.FolderName] = folders.TryGetValue(t.FolderName, out int fc) ? fc + 1 : 1;
            }
        }

        var top = unique.Where(t => t.PlayCount > 0)
            .OrderByDescending(t => t.PlayCount)
            .ThenByDescending(t => t.Rating)
            .Take(5)
            .ToList();

        return new LibraryOverviewStats(
            _playlists.Count, unique.Count, guidCovered, highRated, totalPlays,
            TimeSpan.FromSeconds(totalSec), totalBytes, cats, exts, folders, top);
    }

    public static TrackCueBookmark AddTrackBookmark(TrackItem track, double seconds, string? label = null)
    {
        double cleanSec = Math.Max(0, Math.Round(seconds, 2));
        string cleanLabel = string.IsNullOrWhiteSpace(label) ? TrackItem.FormatTime(TimeSpan.FromSeconds(cleanSec)) : label.Trim();
        var bm = new TrackCueBookmark { Seconds = cleanSec, Label = cleanLabel };

        void ApplyTo(TrackItem target)
        {
            var existing = target.Bookmarks.FirstOrDefault(b => Math.Abs(b.Seconds - cleanSec) < 0.75);
            if (existing is not null)
            {
                if (!string.IsNullOrWhiteSpace(label)) existing.Label = cleanLabel;
                return;
            }
            target.Bookmarks.Add(new TrackCueBookmark { Seconds = cleanSec, Label = cleanLabel });
            target.Bookmarks.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
        }

        ApplyTo(track);
        foreach (var pl in _playlists)
        {
            bool dirty = false;
            foreach (var t in pl.Tracks)
            {
                bool same = string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase));
                if (same)
                {
                    if (!ReferenceEquals(t, track)) ApplyTo(t);
                    dirty = true;
                }
            }
            if (dirty) SavePlaylist(pl);
        }

        NotifyChanged();
        return bm;
    }

    public static void RemoveTrackBookmark(TrackItem track, double seconds)
    {
        bool removedOnSelf = track.Bookmarks.RemoveAll(b => Math.Abs(b.Seconds - seconds) < 0.5) > 0;
        foreach (var pl in _playlists)
        {
            bool dirty = false;
            foreach (var t in pl.Tracks)
            {
                bool same = string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase));
                if (!same) continue;
                if (ReferenceEquals(t, track))
                {
                    if (removedOnSelf) dirty = true;
                }
                else if (t.Bookmarks.RemoveAll(b => Math.Abs(b.Seconds - seconds) < 0.5) > 0)
                {
                    dirty = true;
                }
            }
            if (dirty) SavePlaylist(pl);
        }
        if (removedOnSelf) NotifyChanged();
    }

    public static int ClearTrackBookmarks(TrackItem track)
    {
        int removed = track.Bookmarks.Count;
        bool clearedOnSelf = removed > 0;
        track.Bookmarks.Clear();
        foreach (var pl in _playlists)
        {
            bool dirty = false;
            foreach (var t in pl.Tracks)
            {
                bool same = string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase));
                if (!same) continue;
                if (ReferenceEquals(t, track))
                {
                    if (clearedOnSelf) dirty = true;
                }
                else if (t.Bookmarks.Count > 0)
                {
                    if (removed == 0) removed = t.Bookmarks.Count;
                    t.Bookmarks.Clear();
                    dirty = true;
                }
            }
            if (dirty) SavePlaylist(pl);
        }
        if (removed > 0) NotifyChanged();
        return removed;
    }

    public static void ResetTrackPlayCount(TrackItem track)
    {
        bool resetOnSelf = track.PlayCount != 0;
        track.PlayCount = 0;
        foreach (var pl in _playlists)
        {
            bool dirty = false;
            foreach (var t in pl.Tracks)
            {
                bool same = string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase));
                if (!same) continue;
                if (ReferenceEquals(t, track))
                {
                    if (resetOnSelf) dirty = true;
                }
                else if (t.PlayCount != 0)
                {
                    t.PlayCount = 0;
                    dirty = true;
                }
            }
            if (dirty) SavePlaylist(pl);
        }
        NotifyChanged();
    }

    /// <summary>Resets PlayCount to 0 for every track in the given playlist (undoable with Ctrl+Z).</summary>
    public static int ResetPlaylistPlayCounts(PlaylistDocument playlist)
    {
        int affected = playlist.Tracks.Count(t => t.PlayCount > 0);
        if (affected == 0) return 0;
        PushUndo(playlist, "Çalma sayaçlarını sıfırla");
        foreach (var t in playlist.Tracks)
            t.PlayCount = 0;
        SavePlaylist(playlist);
        NotifyChanged();
        return affected;
    }

    /// <summary>Resets Rating to 0 for every rated track in the given playlist (undoable with Ctrl+Z).</summary>
    public static int ResetPlaylistRatings(PlaylistDocument playlist)
    {
        int affected = playlist.Tracks.Count(t => t.Rating > 0);
        if (affected == 0) return 0;
        PushUndo(playlist, "Tüm puanları sıfırla");
        foreach (var t in playlist.Tracks)
            t.Rating = 0;
        SavePlaylist(playlist);
        NotifyChanged();
        return affected;
    }

    /// <summary>Clears Note/tags for every noted track in the given playlist (undoable with Ctrl+Z).</summary>
    public static int ClearPlaylistNotes(PlaylistDocument playlist)
    {
        int affected = playlist.Tracks.Count(t => !string.IsNullOrWhiteSpace(t.Note));
        if (affected == 0) return 0;
        PushUndo(playlist, "Tüm notları temizle");
        foreach (var t in playlist.Tracks)
            t.Note = string.Empty;
        SavePlaylist(playlist);
        NotifyChanged();
        return affected;
    }

    public static bool ContainsTrack(PlaylistDocument playlist, TrackItem? track)
    {
        if (track is null) return false;
        return playlist.Tracks.Any(t =>
            string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Toggles a track inside a playlist (returns true if added, false if removed).</summary>
    public static bool ToggleTrackInPlaylist(PlaylistDocument playlist, TrackItem track)
    {
        int existingIdx = playlist.Tracks.FindIndex(t =>
            string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase)));
        if (existingIdx >= 0)
        {
            RemoveTrackAt(playlist, existingIdx);
            return false;
        }
        AddTrack(playlist, track);
        return true;
    }

    public static void SetTrackRating(TrackItem track, int rating)
    {
        int clamped = Math.Clamp(rating, 0, 5);
        track.Rating = clamped;
        foreach (var pl in _playlists)
        {
            bool dirty = false;
            foreach (var t in pl.Tracks)
            {
                bool same = string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase));
                if (same)
                {
                    t.Rating = clamped;
                    dirty = true;
                }
            }
            if (dirty) SavePlaylist(pl);
        }
        NotifyChanged();
    }

    public static List<PlaylistDocument> GetPlaylistsContaining(TrackItem track) =>
        _playlists.Where(p => ContainsTrack(p, track)).ToList();

    public static void SetTrackNote(TrackItem track, string? note)
    {
        string? clean = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        track.Note = clean;
        foreach (var pl in _playlists)
        {
            bool dirty = false;
            foreach (var t in pl.Tracks)
            {
                bool same = string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase));
                if (same) { t.Note = clean; dirty = true; }
            }
            if (dirty) SavePlaylist(pl);
        }
        NotifyChanged();
    }

    /// <summary>Updates display Title and Artist across all playlists containing this track (stored losslessly in .mcppl without altering the audio file).</summary>
    public static void SetTrackTitleAndArtist(TrackItem track, string? title, string? artist)
    {
        string cleanTitle = string.IsNullOrWhiteSpace(title)
            ? Path.GetFileNameWithoutExtension(track.FilePath)
            : title.Trim();
        string cleanArtist = string.IsNullOrWhiteSpace(artist) ? string.Empty : artist.Trim();
        track.Title = cleanTitle;
        track.Artist = cleanArtist;
        foreach (var pl in _playlists)
        {
            bool dirty = false;
            foreach (var t in pl.Tracks)
            {
                bool same = string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase));
                if (same)
                {
                    t.Title = cleanTitle;
                    t.Artist = cleanArtist;
                    dirty = true;
                }
            }
            if (dirty) SavePlaylist(pl);
        }
        NotifyChanged();
    }

    /// <summary>Sets per-track loudness trim (-12..+12 dB) across all matching playlist entries and persists to .mcppl.</summary>
    public static void SetTrackGain(TrackItem track, float gainDb)
    {
        float clamped = MathF.Round(Math.Clamp(gainDb, -12f, 12f) * 2f) / 2f;
        track.GainDb = clamped;
        if (AudioEngine.CurrentTrack is { } cur &&
            (string.Equals(cur.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
             (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(cur.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase))))
        {
            cur.GainDb = clamped;
        }
        foreach (var pl in _playlists)
        {
            bool dirty = false;
            foreach (var t in pl.Tracks)
            {
                bool same = string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase));
                if (same) { t.GainDb = clamped; dirty = true; }
            }
            if (dirty) SavePlaylist(pl);
        }
        NotifyChanged();
    }

    /// <summary>Exports a portable folder bundle containing copies of all existing tracks + relative .mcppl and .m3u8 files.</summary>
    public static Task<(int Copied, string BundleFolder)> ExportPortableBundleAsync(PlaylistDocument playlist, string parentFolder) =>
        Task.Run(() =>
        {
            string safeName = SanitizeFileName(playlist.Name);
            string bundleDir = Path.Combine(parentFolder, safeName);
            string tracksDir = Path.Combine(bundleDir, "Tracks");
            Directory.CreateDirectory(tracksDir);

            List<TrackItem> bundledTracks = [];
            HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
            int copied = 0;

            foreach (var t in playlist.Tracks)
            {
                if (!File.Exists(t.FilePath)) continue;
                string fileName = Path.GetFileName(t.FilePath);
                string baseName = Path.GetFileNameWithoutExtension(fileName);
                string ext = Path.GetExtension(fileName);
                string candidate = fileName;
                int n = 2;
                while (!usedNames.Add(candidate))
                    candidate = $"{baseName}_{n++}{ext}";

                string dstPath = Path.Combine(tracksDir, candidate);
                File.Copy(t.FilePath, dstPath, overwrite: true);
                copied++;

                var copy = TrackItem.FromFilePath(dstPath);
                copy.Title = t.Title;
                copy.Artist = t.Artist;
                copy.DurationSeconds = t.DurationSeconds;
                copy.TrackGuid = t.TrackGuid;
                copy.Rating = t.Rating;
                copy.Note = t.Note;
                copy.Bookmarks = [.. t.Bookmarks];
                bundledTracks.Add(copy);
            }

            var bundleDoc = new PlaylistDocument
            {
                Id = playlist.Id,
                Name = playlist.Name,
                FilePath = Path.Combine(bundleDir, safeName + AppConstants.CustomPlaylistExtension),
                Tracks = bundledTracks
            };
            SavePlaylist(bundleDoc);

            // Also write portable relative M3U8
            var sb = new StringBuilder();
            sb.AppendLine("#EXTM3U");
            foreach (var bt in bundledTracks)
            {
                sb.AppendLine($"#EXTINF:{(int)Math.Round(bt.DurationSeconds)},{bt.DisplayTitle}");
                sb.AppendLine($"Tracks/{Path.GetFileName(bt.FilePath)}");
            }
            File.WriteAllText(Path.Combine(bundleDir, safeName + ".m3u8"), sb.ToString(), new UTF8Encoding(false));
            return (copied, bundleDir);
        });

    public static void RecordTrackPlayed(TrackItem track)
    {
        track.PlayCount++;
        bool anyChanged = false;
        foreach (var pl in _playlists)
        {
            bool dirty = false;
            foreach (var t in pl.Tracks)
            {
                bool same = string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase));
                if (same)
                {
                    if (!ReferenceEquals(t, track)) t.PlayCount++;
                    if (track.DurationSeconds > 0 && t.DurationSeconds <= 0)
                        t.DurationSeconds = track.DurationSeconds;
                    dirty = true;
                }
            }
            if (dirty) { SavePlaylist(pl); anyChanged = true; }
        }
        if (anyChanged) NotifyChanged();
    }

    /// <summary>Analyzes every existing track in a playlist using the universal 42+ format loudness engine and persists per-track GainDb.</summary>
    public static async Task<(int Analyzed, int Updated)> AnalyzePlaylistLoudnessAsync(PlaylistDocument playlist, CancellationToken ct = default)
    {
        int analyzed = 0, updated = 0;
        var targets = playlist.Tracks.Where(t => !t.IsMissing && File.Exists(t.FilePath)).ToList();
        foreach (var t in targets)
        {
            if (ct.IsCancellationRequested) break;
            var res = await TrackLoudnessService.AnalyzeAsync(t.FilePath, ct).ConfigureAwait(false);
            if (res is null) continue;
            analyzed++;
            if (MathF.Abs(t.GainDb - res.RecommendedGainDb) >= 0.25f)
            {
                t.GainDb = res.RecommendedGainDb;
                updated++;
            }
        }
        if (updated > 0)
        {
            SavePlaylist(playlist);
            NotifyChanged();
        }
        return (analyzed, updated);
    }

    /// <summary>Resets all per-track GainDb trims in a playlist back to 0 dB (with Undo snapshot).</summary>
    public static int ResetPlaylistTrackGains(PlaylistDocument playlist)
    {
        int changed = playlist.Tracks.Count(t => MathF.Abs(t.GainDb) >= 0.05f);
        if (changed == 0) return 0;
        PushUndo(playlist, "Ses telafilerini sıfırla");
        foreach (var t in playlist.Tracks) t.GainDb = 0f;
        SavePlaylist(playlist);
        NotifyChanged();
        return changed;
    }

    /// <summary>Re-reads duration, title, and artist tags from disk for a single track and syncs all matching playlist entries.</summary>
    public static bool RefreshSingleTrackMetadata(TrackItem track)
    {
        if (!File.Exists(track.FilePath)) return false;
        try
        {
            using var tf = TagLib.File.Create(track.FilePath);
            double dur = tf.Properties?.Duration.TotalSeconds ?? 0;
            string? artist = tf.Tag?.FirstPerformer?.Trim();
            string? title = tf.Tag?.Title?.Trim();
            bool any = false;
            if (dur > 0.1) { track.DurationSeconds = dur; any = true; }
            if (!string.IsNullOrWhiteSpace(artist)) { track.Artist = artist; any = true; }
            if (!string.IsNullOrWhiteSpace(title)) { track.Title = title; any = true; }
            if (string.IsNullOrWhiteSpace(track.Artist) && ParseSingleTrackArtistFromFilename(track))
                any = true;
            if (!any) return false;

            foreach (var pl in _playlists)
            {
                bool dirty = false;
                foreach (var t in pl.Tracks)
                {
                    bool same = string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase));
                    if (!same) continue;
                    if (dur > 0.1) t.DurationSeconds = dur;
                    if (!string.IsNullOrWhiteSpace(artist)) t.Artist = artist;
                    if (!string.IsNullOrWhiteSpace(title)) t.Title = title;
                    dirty = true;
                }
                if (dirty) SavePlaylist(pl);
            }
            NotifyChanged();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Quietly fills missing DurationSeconds and Artist/Title tags in background without blocking playback.</summary>
    public static Task EnrichPlaylistMetadataAsync(PlaylistDocument playlist, int maxItems = 40) =>
        Task.Run(() =>
        {
            var targets = playlist.Tracks.Where(t => t.DurationSeconds <= 0 && !t.IsMissing && File.Exists(t.FilePath)).Take(maxItems).ToList();
            if (targets.Count == 0) return;

            int updated = 0;
            foreach (var t in targets)
            {
                try
                {
                    using var tf = TagLib.File.Create(t.FilePath);
                    double dur = tf.Properties?.Duration.TotalSeconds ?? 0;
                    if (dur > 0.1)
                    {
                        t.DurationSeconds = dur;
                        if (string.IsNullOrWhiteSpace(t.Artist) && !string.IsNullOrWhiteSpace(tf.Tag?.FirstPerformer))
                            t.Artist = tf.Tag.FirstPerformer.Trim();
                        if (!string.IsNullOrWhiteSpace(tf.Tag?.Title))
                            t.Title = tf.Tag.Title.Trim();
                        updated++;
                    }
                }
                catch (Exception ex)
                {
                    Log($"Metadata enrichment skipped for track: {ex.Message}", isRun: IsLogEnabled);
                }
            }

            if (updated > 0)
            {
                SavePlaylist(playlist);
                NotifyChanged();
            }
        });

    public static PlaylistStats GetPlaylistStats(PlaylistDocument playlist)
    {
        Dictionary<AudioFormatCategory, int> cats = [];
        Dictionary<string, int> exts = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> folders = new(StringComparer.OrdinalIgnoreCase);
        int missing = 0;
        int guidCount = 0;
        double totalSec = 0;
        long totalBytes = 0;

        foreach (var t in playlist.Tracks)
        {
            if (t.IsMissing) missing++;
            if (!string.IsNullOrWhiteSpace(t.TrackGuid)) guidCount++;
            if (t.DurationSeconds > 0) totalSec += t.DurationSeconds;
            if (!t.IsMissing)
            {
                try { if (File.Exists(t.FilePath)) totalBytes += new FileInfo(t.FilePath).Length; }
                catch (Exception ex) { Log($"Track size stat skipped for '{t.FileName}': {ex.Message}", isRun: IsLogEnabled); }
            }
            cats[t.Category] = cats.TryGetValue(t.Category, out int c) ? c + 1 : 1;
            string badge = string.IsNullOrWhiteSpace(t.FormatBadge) ? "?" : t.FormatBadge;
            exts[badge] = exts.TryGetValue(badge, out int ec) ? ec + 1 : 1;
            if (!string.IsNullOrWhiteSpace(t.FolderName))
                folders[t.FolderName] = folders.TryGetValue(t.FolderName, out int fc) ? fc + 1 : 1;
        }

        return new PlaylistStats(playlist.Tracks.Count, missing, guidCount, TimeSpan.FromSeconds(totalSec), totalBytes, cats, exts, folders);
    }

    public static void ExportMcppl(PlaylistDocument playlist, string targetPath)
    {
        var clone = new PlaylistDocument
        {
            Id = playlist.Id,
            Name = playlist.Name,
            HotkeySlot = playlist.HotkeySlot,
            FilePath = targetPath,
            Tracks = playlist.Tracks
        };
        SavePlaylist(clone);
    }

    /// <summary>Exports a playlist in standard Winamp/Foobar2000 .pls format.</summary>
    public static void ExportPls(PlaylistDocument playlist, string targetPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[playlist]");
        for (int i = 0; i < playlist.Tracks.Count; i++)
        {
            var t = playlist.Tracks[i];
            int n = i + 1;
            sb.AppendLine($"File{n}={t.FilePath}");
            sb.AppendLine($"Title{n}={t.DisplayTitle}");
            sb.AppendLine($"Length{n}={(t.DurationSeconds > 0 ? (int)Math.Round(t.DurationSeconds) : -1)}");
        }
        sb.AppendLine($"NumberOfEntries={playlist.Tracks.Count}");
        sb.AppendLine("Version=2");
        File.WriteAllText(targetPath, sb.ToString(), new UTF8Encoding(false));
        Log($"Exported PLS '{targetPath}' ({playlist.Tracks.Count} tracks)", isRun: IsLogEnabled);
    }

    /// <summary>Exports a playlist in PotPlayer .dpl format for full round-trip compatibility.</summary>
    public static (int ExportedCount, int TotalTracks) ExportAllPlaylistsAsM3u8(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return (0, 0);
        Directory.CreateDirectory(folderPath);
        int count = 0, tracks = 0;
        HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in _playlists)
        {
            string safe = SanitizeFileName(pl.Name);
            string baseName = string.IsNullOrWhiteSpace(safe) ? "Playlist" : safe;
            string candidate = baseName;
            int n = 2;
            while (!usedNames.Add(candidate)) candidate = $"{baseName}_{n++}";
            string target = Path.Combine(folderPath, candidate + ".m3u8");
            ExportM3u8(pl, target);
            count++;
            tracks += pl.Tracks.Count;
        }
        return (count, tracks);
    }

    /// <summary>Exports every playlist into a target folder using lossless JSONL .mcppl format (GUID, ratings, gain, bookmarks, notes).</summary>
    public static (int ExportedCount, int TotalTracks) ExportAllPlaylistsAsMcppl(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath)) return (0, 0);
        Directory.CreateDirectory(folderPath);
        int count = 0, tracks = 0;
        HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
        foreach (var pl in _playlists)
        {
            string safe = SanitizeFileName(pl.Name);
            string baseName = string.IsNullOrWhiteSpace(safe) ? "Playlist" : safe;
            string candidate = baseName;
            int n = 2;
            while (!usedNames.Add(candidate)) candidate = $"{baseName}_{n++}";
            string target = Path.Combine(folderPath, candidate + ".mcppl");
            ExportMcppl(pl, target);
            count++;
            tracks += pl.Tracks.Count;
        }
        return (count, tracks);
    }

    public static void ExportDpl(PlaylistDocument playlist, string targetPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine("DAUMPLAYLIST");
        sb.AppendLine("playtime=0");
        sb.AppendLine("topindex=0");
        sb.AppendLine("saveplaypos=0");
        for (int i = 0; i < playlist.Tracks.Count; i++)
        {
            var t = playlist.Tracks[i];
            int n = i + 1;
            sb.AppendLine($"{n}*file*{t.FilePath}");
            sb.AppendLine($"{n}*title*{t.DisplayTitle}");
            if (t.DurationSeconds > 0)
                sb.AppendLine($"{n}*duration2*{(long)Math.Round(t.DurationSeconds * 1000.0)}");
            sb.AppendLine($"{n}*played*0");
        }
        File.WriteAllText(targetPath, sb.ToString(), new UTF8Encoding(true));
        Log($"Exported DPL '{targetPath}' ({playlist.Tracks.Count} tracks)", isRun: IsLogEnabled);
    }

    public static int ExportMissingReport(PlaylistDocument playlist, string targetPath)
    {
        var missing = playlist.Tracks.Where(t => t.IsMissing).ToList();
        if (missing.Count == 0) return 0;
        var sb = new StringBuilder();
        sb.AppendLine($"MyCoolPlayer Eksik Parça Raporu — {playlist.Name}");
        sb.AppendLine($"Tarih: {DateTime.Now:yyyy-MM-dd HH:mm:ss} | Eksik: {missing.Count} / {playlist.Tracks.Count}");
        sb.AppendLine(new string('-', 72));
        for (int i = 0; i < missing.Count; i++)
        {
            var t = missing[i];
            string guid = string.IsNullOrWhiteSpace(t.TrackGuid) ? "(GUID yok)" : TrackIdentityService.FormatDelimitedGuid(t.TrackGuid);
            sb.AppendLine($"{i + 1,3}. {t.DisplayTitle}");
            sb.AppendLine($"     Yol : {t.FilePath}");
            sb.AppendLine($"     GUID: {guid}");
        }
        File.WriteAllText(targetPath, sb.ToString(), new UTF8Encoding(false));
        return missing.Count;
    }

    /// <summary>Exports missing tracks across ALL playlists grouped by playlist name.</summary>
    public static (int PlaylistsWithMissing, int TotalMissing) ExportAllMissingReport(string targetPath)
    {
        var groups = _playlists
            .Select(p => (Playlist: p, Missing: p.Tracks.Where(t => t.IsMissing).ToList()))
            .Where(x => x.Missing.Count > 0)
            .ToList();
        if (groups.Count == 0) return (0, 0);

        int total = groups.Sum(g => g.Missing.Count);
        var sb = new StringBuilder();
        sb.AppendLine("MyCoolPlayer Toplu Eksik Parça Raporu (Tüm Playlistler)");
        sb.AppendLine($"Tarih: {DateTime.Now:yyyy-MM-dd HH:mm:ss} | Liste: {groups.Count} | Toplam Eksik: {total}");
        sb.AppendLine(new string('=', 72));
        foreach (var g in groups)
        {
            sb.AppendLine();
            sb.AppendLine($"[{g.Playlist.Name}] ({g.Missing.Count} / {g.Playlist.Tracks.Count} eksik)");
            sb.AppendLine(new string('-', 72));
            for (int i = 0; i < g.Missing.Count; i++)
            {
                var t = g.Missing[i];
                string guid = string.IsNullOrWhiteSpace(t.TrackGuid) ? "(GUID yok)" : TrackIdentityService.FormatDelimitedGuid(t.TrackGuid);
                sb.AppendLine($"{i + 1,3}. {t.DisplayTitle}");
                sb.AppendLine($"     Yol : {t.FilePath}");
                sb.AppendLine($"     GUID: {guid}");
            }
        }
        File.WriteAllText(targetPath, sb.ToString(), new UTF8Encoding(false));
        return (groups.Count, total);
    }

    public static string FormatPlaylistAsText(PlaylistDocument playlist)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{playlist.Name} ({playlist.Tracks.Count})");
        for (int i = 0; i < playlist.Tracks.Count; i++)
        {
            var t = playlist.Tracks[i];
            string artist = string.IsNullOrWhiteSpace(t.Artist) ? string.Empty : $"{t.Artist} - ";
            string dur = t.DurationSeconds > 0 ? $" [{t.FormattedDuration}]" : string.Empty;
            sb.AppendLine($"{i + 1:D2}. {artist}{t.DisplayTitle}{dur}");
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Exports a self-contained dark studio offline HTML report with instant live search filtering.</summary>
    public static int ExportAsHtml(PlaylistDocument playlist, string targetPath)
    {
        static string H(string? s) => System.Net.WebUtility.HtmlEncode(s ?? string.Empty);
        double totalSec = playlist.Tracks.Where(t => t.DurationSeconds > 0).Sum(t => t.DurationSeconds);
        string totalDur = TimeSpan.FromSeconds(totalSec).TotalHours >= 1
            ? TimeSpan.FromSeconds(totalSec).ToString(@"hh\:mm\:ss")
            : TimeSpan.FromSeconds(totalSec).ToString(@"mm\:ss");
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang=\"tr\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.AppendLine($"<title>{H(playlist.Name)} — MyCoolPlayer</title>");
        sb.AppendLine("<style>body{margin:0;padding:20px;background:#090b10;color:#e2e8f0;font:13px/1.45 'Segoe UI',system-ui,sans-serif}h1{margin:0 0 6px;font-size:18px;color:#f8fafc}.meta{color:#94a3b8;font-size:12px;margin-bottom:14px}input{width:100%;max-width:380px;padding:7px 10px;margin-bottom:12px;background:#111622;color:#f1f5f9;border:1px solid #263147;border-radius:6px;outline:none}table{width:100%;border-collapse:collapse;background:#0e131e;border:1px solid #1e293b;border-radius:8px;overflow:hidden}th,td{padding:7px 10px;border-bottom:1px solid #172033;text-align:left}th{background:#121929;color:#94a3b8;font-size:11px;text-transform:uppercase;letter-spacing:.4px}tr:hover{background:#151e30}.num,.dur,.pc{text-align:right;font-variant-numeric:tabular-nums;color:#94a3b8}.fmt{display:inline-block;padding:1px 6px;border-radius:4px;background:#1e293b;color:#7dd3fc;font:600 11px Consolas,monospace}.star{color:#fbbf24}.note{color:#a78bfa;font-size:12px}</style></head><body>");
        sb.AppendLine($"<h1>{H(playlist.Name)}</h1>");
        sb.AppendLine($"<div class=\"meta\">{playlist.Tracks.Count} parça · Toplam süre: {H(totalDur)} · MyCoolPlayer HTML Raporu</div>");
        sb.AppendLine("<input id=\"q\" type=\"search\" placeholder=\"Parça, sanatçı, format veya #etiket ara...\" oninput=\"const v=this.value.toLowerCase();for(const r of document.querySelectorAll('tbody tr'))r.style.display=r.textContent.toLowerCase().includes(v)?'':'none';\">");
        sb.AppendLine("<table><thead><tr><th class=\"num\">#</th><th>Parça</th><th>Sanatçı</th><th>Format</th><th class=\"dur\">Süre</th><th>Puan</th><th class=\"pc\">Çalma</th><th>Not / #Etiket</th></tr></thead><tbody>");
        for (int i = 0; i < playlist.Tracks.Count; i++)
        {
            var t = playlist.Tracks[i];
            string stars = t.Rating > 0 ? new string('★', Math.Clamp(t.Rating, 1, 5)) : "";
            sb.AppendLine($"<tr><td class=\"num\">{i + 1}</td><td>{H(t.DisplayTitle)}</td><td>{H(t.Artist)}</td><td><span class=\"fmt\">{H(t.FormatBadge)}</span></td><td class=\"dur\">{H(t.DurationSeconds > 0 ? t.FormattedDuration : "")}</td><td class=\"star\">{stars}</td><td class=\"pc\">{(t.PlayCount > 0 ? t.PlayCount.ToString() : "")}</td><td class=\"note\">{H(t.Note)}</td></tr>");
        }
        sb.AppendLine("</tbody></table></body></html>");
        File.WriteAllText(targetPath, sb.ToString(), new UTF8Encoding(false));
        return playlist.Tracks.Count;
    }

    /// <summary>Exports full playlist metadata and tracks as clean indented UTF-8 JSON for scripts and archival.</summary>
    public static int ExportAsJson(PlaylistDocument playlist, string targetPath)
    {
        var payload = new
        {
            name = playlist.Name,
            exportedAtUtc = DateTime.UtcNow.ToString("O"),
            trackCount = playlist.Tracks.Count,
            totalDurationSec = Math.Round(playlist.Tracks.Where(t => t.DurationSeconds > 0).Sum(t => t.DurationSeconds), 2),
            tracks = playlist.Tracks.Select((t, i) => new
            {
                index = i + 1,
                guid = t.TrackGuid,
                title = t.DisplayTitle,
                artist = t.Artist,
                filePath = t.FilePath,
                format = t.FormatBadge,
                durationSec = Math.Round(t.DurationSeconds, 2),
                rating = t.Rating,
                playCount = t.PlayCount,
                gainDb = MathF.Round(t.GainDb, 2),
                note = t.Note,
                bookmarks = t.Bookmarks.Select(b => new { seconds = Math.Round(b.Seconds, 2), label = b.Label }).ToArray()
            }).ToArray()
        };
        var opts = new System.Text.Json.JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
        File.WriteAllText(targetPath, System.Text.Json.JsonSerializer.Serialize(payload, opts), new UTF8Encoding(false));
        return playlist.Tracks.Count;
    }

    /// <summary>Formats a concise plain-text statistics report for clipboard sharing.</summary>
    public static string FormatPlaylistStatsSummary(PlaylistDocument playlist)
    {
        int total = playlist.Tracks.Count;
        int missing = playlist.MissingCount;
        int existing = Math.Max(0, total - missing);
        int guidCount = playlist.Tracks.Count(t => !string.IsNullOrWhiteSpace(t.TrackGuid));
        int rated = playlist.Tracks.Count(t => t.Rating > 0);
        int totalPlays = playlist.Tracks.Sum(t => t.PlayCount);
        double totalSec = playlist.Tracks.Where(t => t.DurationSeconds > 0).Sum(t => t.DurationSeconds);
        TimeSpan ts = TimeSpan.FromSeconds(totalSec);
        string dur = ts.TotalHours >= 1 ? ts.ToString(@"hh\:mm\:ss") : ts.ToString(@"mm\:ss");
        int guidPct = total > 0 ? (int)Math.Round(guidCount * 100.0 / total) : 0;

        var sb = new StringBuilder();
        sb.AppendLine($"Playlist: {playlist.Name}");
        sb.AppendLine($"Parça: {total} (Mevcut: {existing}, Eksik: {missing}) · Toplam Süre: {dur}");
        sb.AppendLine($"GUID Damgalı: {guidCount}/{total} (%{guidPct}) · Toplam Çalma: {totalPlays} · Puanlı: {rated}");
        var fmts = playlist.Tracks
            .GroupBy(t => t.FormatBadge, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Take(5)
            .Select(g => $"{g.Key} ({g.Count()})")
            .ToList();
        if (fmts.Count > 0)
            sb.AppendLine($"Formatlar: {string.Join(", ", fmts)}");
        var topPlayed = playlist.Tracks.Where(t => t.PlayCount > 0).OrderByDescending(t => t.PlayCount).Take(3).ToList();
        if (topPlayed.Count > 0)
            sb.AppendLine($"En Çok Dinlenenler: {string.Join(" | ", topPlayed.Select(t => $"{t.DisplayTitle} ({t.PlayCount}×)"))}");
        return sb.ToString().TrimEnd();
    }

    public static string FormatPlaylistAsMarkdown(PlaylistDocument playlist)
    {
        static string Esc(string? s) => (s ?? string.Empty).Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ").Trim();
        var sb = new StringBuilder();
        sb.AppendLine($"### {playlist.Name} ({playlist.Tracks.Count})");
        sb.AppendLine();
        sb.AppendLine("| # | Parça | Sanatçı | Format | Süre | Puan | Çalma | Telafi | Not |");
        sb.AppendLine("| ---: | :--- | :--- | :---: | :---: | :---: | ---: | :---: | :--- |");
        for (int i = 0; i < playlist.Tracks.Count; i++)
        {
            var t = playlist.Tracks[i];
            string dur = t.DurationSeconds > 0 ? t.FormattedDuration : "—";
            string rt = t.Rating > 0 ? new string('★', t.Rating) : "";
            string gn = MathF.Abs(t.GainDb) >= 0.1f ? $"{t.GainDb:+0.#;-0.#;0} dB" : "";
            sb.AppendLine($"| {i + 1} | {Esc(t.DisplayTitle)} | {Esc(t.Artist)} | {Esc(t.FormatBadge)} | {dur} | {rt} | {t.PlayCount} | {gn} | {Esc(t.Note)} |");
        }
        return sb.ToString().TrimEnd();
    }

    public static int ExportAsCsv(PlaylistDocument playlist, string targetPath)
    {
        static string Csv(string? s)
        {
            string val = s ?? string.Empty;
            if (val.Contains('"') || val.Contains(',') || val.Contains('\n') || val.Contains('\r'))
                return "\"" + val.Replace("\"", "\"\"") + "\"";
            return val;
        }
        var sb = new StringBuilder();
        sb.AppendLine("Index,Title,Artist,Format,Duration,Rating,PlayCount,GainDb,Note,Guid,FilePath");
        for (int i = 0; i < playlist.Tracks.Count; i++)
        {
            var t = playlist.Tracks[i];
            string dur = t.DurationSeconds > 0 ? t.FormattedDuration : string.Empty;
            string gain = MathF.Abs(t.GainDb) >= 0.1f ? t.GainDb.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) : "0";
            string guid = string.IsNullOrWhiteSpace(t.TrackGuid) ? string.Empty : TrackIdentityService.FormatDelimitedGuid(t.TrackGuid);
            sb.AppendLine(string.Join(",",
                (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                Csv(t.DisplayTitle),
                Csv(t.Artist),
                Csv(t.FormatBadge),
                Csv(dur),
                t.Rating.ToString(System.Globalization.CultureInfo.InvariantCulture),
                t.PlayCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                gain,
                Csv(t.Note),
                Csv(guid),
                Csv(t.FilePath)));
        }
        File.WriteAllText(targetPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return playlist.Tracks.Count;
    }

    static string EnsureUniquePlaylistName(string baseName)
    {
        string clean = string.IsNullOrWhiteSpace(baseName) ? "Playlist" : baseName.Trim();
        if (!_playlists.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase)))
            return clean;
        for (int n = 2; n < 1000; n++)
        {
            string candidate = $"{clean} ({n})";
            if (!_playlists.Any(p => string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
        return $"{clean} ({Guid.NewGuid().ToString("N")[..4]})";
    }

    /// <summary>Opens and imports ANY supported playlist (.mcppl, .dpl, .m3u8, .m3u, .pls) into MyCoolPlayer.</summary>
    public static (int ImportedCount, int TotalTracks) ImportPlaylistsFromFolder(string folderPath, int maxPlaylists = 100)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) return (0, 0);
        HashSet<string> allowed = new(StringComparer.OrdinalIgnoreCase) { ".dpl", ".m3u8", ".m3u", ".pls", ".mcppl" };
        int count = 0, tracks = 0;
        foreach (string file in Directory.EnumerateFiles(folderPath, "*", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase))
        {
            if (count >= maxPlaylists) break;
            if (!allowed.Contains(Path.GetExtension(file))) continue;
            try
            {
                var doc = ImportExternalPlaylist(file);
                count++;
                tracks += doc.Tracks.Count;
            }
            catch (Exception ex)
            {
                Log($"External playlist import skipped for '{Path.GetFileName(file)}': {ex.Message}", isRun: IsLogEnabled);
            }
        }
        return (count, tracks);
    }

    public static PlaylistDocument ImportExternalPlaylist(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Playlist file not found.", filePath);

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? string.Empty;
        string name = EnsureUniquePlaylistName(Path.GetFileNameWithoutExtension(filePath));

        List<TrackItem> imported = ext switch
        {
            ".mcppl" => LoadMcppl(filePath).Tracks,
            ".dpl" => ParseDpl(filePath, baseDir),
            ".m3u8" or ".m3u" => ParseM3u(filePath, baseDir),
            ".pls" => ParsePls(filePath, baseDir),
            _ => ParseM3u(filePath, baseDir)
        };

        var doc = CreatePlaylist(name);
        doc.Tracks = imported;
        SavePlaylist(doc);
        NotifyChanged();
        Log($"Imported playlist '{name}' ({ext}) with {imported.Count} tracks", isRun: IsLogEnabled);
        return doc;
    }

    static readonly object SaveLock = new();

    static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>Saves a playlist using our parse-proof JSONL .mcppl format (1 JSON object per line, portable relative + absolute paths + GUID).</summary>
    public static void SavePlaylist(PlaylistDocument playlist)
    {
        if (string.IsNullOrWhiteSpace(playlist.FilePath)) return;
        string? dir = Path.GetDirectoryName(playlist.FilePath);

        var sb = new StringBuilder();
        var meta = new { id = playlist.Id, name = playlist.Name, hotkey = playlist.HotkeySlot };
        sb.Append(HeaderPrefix).AppendLine(JsonSerializer.Serialize(meta, CompactJson));

        foreach (var t in playlist.Tracks)
        {
            string? rel = null;
            try
            {
                if (!string.IsNullOrEmpty(dir) && Path.IsPathRooted(t.FilePath))
                    rel = Path.GetRelativePath(dir, t.FilePath);
            }
            catch (Exception ex)
            {
                Log($"Relative path calculation skipped for '{t.FileName}': {ex.Message}", isRun: IsLogEnabled);
            }

            var entry = new PlaylistEntry
            {
                TrackGuid = t.TrackGuid,
                Path = t.FilePath,
                RelativePath = rel,
                Title = t.Title,
                Artist = t.Artist,
                DurationSeconds = t.DurationSeconds,
                PlayCount = t.PlayCount,
                Rating = t.Rating,
                GainDb = MathF.Abs(t.GainDb) >= 0.05f ? t.GainDb : 0f,
                Note = string.IsNullOrWhiteSpace(t.Note) ? null : t.Note.Trim(),
                Bookmarks = t.Bookmarks.Count > 0 ? t.Bookmarks : null
            };
            sb.AppendLine(JsonSerializer.Serialize(entry, CompactJson));
        }

        lock (SaveLock)
        {
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = $"{playlist.FilePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllText(temp, sb.ToString(), new UTF8Encoding(false));
                File.Move(temp, playlist.FilePath, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch { }
            }
        }
    }

    /// <summary>Formats a playlist as standard UTF-8 #EXTM3U text for file export or clipboard sharing.</summary>
    public static string FormatPlaylistAsM3u8(PlaylistDocument playlist)
    {
        var sb = new StringBuilder();
        sb.AppendLine("#EXTM3U");
        foreach (var t in playlist.Tracks)
        {
            int secs = (int)Math.Round(t.DurationSeconds);
            string label = string.IsNullOrWhiteSpace(t.Artist) ? t.DisplayTitle : $"{t.Artist} - {t.DisplayTitle}";
            sb.AppendLine($"#EXTINF:{secs},{label}");
            sb.AppendLine(t.FilePath);
        }
        return sb.ToString();
    }

    /// <summary>Exports any playlist to UTF-8 M3U8.</summary>
    public static void ExportM3u8(PlaylistDocument playlist, string targetPath)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(targetPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(targetPath, FormatPlaylistAsM3u8(playlist), new UTF8Encoding(false));
    }

    /// <summary>Repairs missing tracks inside a single playlist using GUID lookup across known search folders.</summary>
    public static async Task<PlaylistRepairReport> RepairPlaylistAsync(
        PlaylistDocument playlist,
        IEnumerable<string> searchRoots,
        CancellationToken ct = default)
    {
        int missingBefore = 0;
        int repaired = 0;

        // Build fast 0.1ms lookup of live tracks across all other playlists (GUID + filename)
        Dictionary<string, string> siblingByGuid = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> siblingByName = new(StringComparer.OrdinalIgnoreCase);
        foreach (var otherPl in _playlists)
        {
            if (ReferenceEquals(otherPl, playlist)) continue;
            foreach (var ot in otherPl.Tracks)
            {
                if (!File.Exists(ot.FilePath)) continue;
                if (!string.IsNullOrWhiteSpace(ot.TrackGuid)) siblingByGuid.TryAdd(ot.TrackGuid, ot.FilePath);
                if (!string.IsNullOrWhiteSpace(ot.FileName)) siblingByName.TryAdd(ot.FileName, ot.FilePath);
            }
        }

        foreach (var track in playlist.Tracks)
        {
            if (ct.IsCancellationRequested) break;
            if (File.Exists(track.FilePath))
            {
                track.IsMissing = false;
                continue;
            }

            track.IsMissing = true;
            missingBefore++;

            string? located = null;
            if (!string.IsNullOrWhiteSpace(track.TrackGuid) && siblingByGuid.TryGetValue(track.TrackGuid, out string? byG) && File.Exists(byG))
                located = byG;
            else if (!string.IsNullOrWhiteSpace(track.FileName) && siblingByName.TryGetValue(track.FileName, out string? byN) && File.Exists(byN))
                located = byN;

            located ??= await TrackIdentityService.LocateMovedTrackAsync(track.TrackGuid, track.FilePath, searchRoots, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(located) && File.Exists(located))
            {
                track.FilePath = located;
                track.FileName = Path.GetFileName(located);
                track.FolderName = Path.GetFileName(Path.GetDirectoryName(located) ?? string.Empty);
                track.IsMissing = false;
                repaired++;
            }
        }

        if (repaired > 0)
            SavePlaylist(playlist);

        NotifyChanged();
        return new PlaylistRepairReport(playlist.Tracks.Count, missingBefore, repaired, missingBefore - repaired);
    }

    /// <summary>Repairs missing tracks across ALL playlists in one batch.</summary>
    public static async Task<PlaylistRepairReport> RepairAllPlaylistsAsync(
        IEnumerable<string> searchRoots,
        CancellationToken ct = default)
    {
        int checkedTotal = 0, missingBefore = 0, repaired = 0, stillMissing = 0;
        foreach (var pl in _playlists.ToList())
        {
            var r = await RepairPlaylistAsync(pl, searchRoots, ct).ConfigureAwait(false);
            checkedTotal += r.CheckedCount;
            missingBefore += r.MissingBefore;
            repaired += r.RepairedCount;
            stillMissing += r.StillMissingCount;
        }
        return new PlaylistRepairReport(checkedTotal, missingBefore, repaired, stillMissing);
    }

    #region Parsers (.mcppl, .dpl, .m3u8/.m3u, .pls)
    static PlaylistDocument LoadMcppl(string filePath)
    {
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? string.Empty;
        var doc = new PlaylistDocument
        {
            Name = Path.GetFileNameWithoutExtension(filePath),
            FilePath = filePath
        };

        foreach (string rawLine in File.ReadLines(filePath, Encoding.UTF8))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line)) continue;

            if (line.StartsWith(HeaderPrefix, StringComparison.Ordinal))
            {
                try
                {
                    using var jdoc = JsonDocument.Parse(line[HeaderPrefix.Length..]);
                    var root = jdoc.RootElement;
                    if (root.TryGetProperty("id", out var idEl) && idEl.GetString() is { Length: > 0 } id) doc.Id = id;
                    if (root.TryGetProperty("name", out var nEl) && nEl.GetString() is { Length: > 0 } name) doc.Name = name;
                    if (root.TryGetProperty("hotkey", out var hEl) && hEl.ValueKind == JsonValueKind.Number) doc.HotkeySlot = hEl.GetInt32();
                }
                catch (Exception ex)
                {
                    Log($"Malformed .mcppl header in '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
                }
                continue;
            }

            if (line.StartsWith('#')) continue;

            // Resilient single-line JSON parse: never crashes even with extra fields or arbitrary characters
            try
            {
                var entry = JsonSerializer.Deserialize<PlaylistEntry>(line);
                if (entry is null || string.IsNullOrWhiteSpace(entry.Path)) continue;

                string resolved = ResolvePortablePath(entry.Path, entry.RelativePath, baseDir);
                var item = TrackItem.FromFilePath(resolved);
                if (!string.IsNullOrWhiteSpace(entry.Title)) item.Title = entry.Title;
                if (!string.IsNullOrWhiteSpace(entry.Artist)) item.Artist = entry.Artist;
                if (entry.DurationSeconds > 0) item.DurationSeconds = entry.DurationSeconds;
                if (entry.PlayCount > 0) item.PlayCount = entry.PlayCount;
                if (entry.Rating is >= 1 and <= 5) item.Rating = entry.Rating;
                if (MathF.Abs(entry.GainDb) >= 0.05f) item.GainDb = Math.Clamp(entry.GainDb, -12f, 12f);
                if (!string.IsNullOrWhiteSpace(entry.Note)) item.Note = entry.Note.Trim();
                if (entry.Bookmarks is { Count: > 0 })
                    item.Bookmarks = [.. entry.Bookmarks.OrderBy(b => b.Seconds)];
                item.TrackGuid = entry.TrackGuid;
                item.IsMissing = !File.Exists(resolved);
                doc.Tracks.Add(item);
            }
            catch (Exception ex)
            {
                Log($"Skipped malformed line in '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            }
        }

        return doc;
    }

    static List<TrackItem> ParseDpl(string filePath, string baseDir)
    {
        // PotPlayer .dpl format: N*file*<path>, N*title*<title>, N*duration2*<ms>
        var entries = new SortedDictionary<int, (string? Path, string? Title, double DurSec)>();
        foreach (string raw in File.ReadLines(filePath, Encoding.UTF8))
        {
            string line = raw.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("DAUMPLAYLIST", StringComparison.OrdinalIgnoreCase)) continue;
            int s1 = line.IndexOf('*');
            if (s1 <= 0) continue;
            int s2 = line.IndexOf('*', s1 + 1);
            if (s2 <= s1) continue;
            if (!int.TryParse(line[..s1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx)) continue;

            string field = line[(s1 + 1)..s2].ToLowerInvariant();
            string value = line[(s2 + 1)..];
            entries.TryGetValue(idx, out var cur);

            if (field == "file") cur.Path = value;
            else if (field == "title") cur.Title = value;
            else if (field == "duration2" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) && double.IsFinite(ms)) cur.DurSec = ms / 1000.0;

            entries[idx] = cur;
        }

        List<TrackItem> list = [];
        foreach (var (_, e) in entries)
        {
            if (string.IsNullOrWhiteSpace(e.Path)) continue;
            string resolved = ResolvePortablePath(e.Path, e.Path, baseDir);
            var item = TrackItem.FromFilePath(resolved);
            if (!string.IsNullOrWhiteSpace(e.Title)) item.Title = e.Title;
            if (e.DurSec > 0) item.DurationSeconds = e.DurSec;
            item.IsMissing = !File.Exists(resolved);
            if (!item.IsMissing) item.TrackGuid = TrackIdentityService.ReadGuid(resolved);
            list.Add(item);
        }
        return list;
    }

    static List<TrackItem> ParseM3u(string filePath, string baseDir)
    {
        List<TrackItem> list = [];
        string? pendingTitle = null;
        double pendingDur = 0;

        foreach (string raw in File.ReadLines(filePath, Encoding.UTF8))
        {
            string line = raw.Trim();
            if (string.IsNullOrEmpty(line)) continue;
            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = line.IndexOf(',');
                if (comma > 8)
                {
                    if (!double.TryParse(line[8..comma].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out pendingDur) || !double.IsFinite(pendingDur))
                        pendingDur = 0;
                    pendingTitle = line[(comma + 1)..].Trim();
                }
                continue;
            }
            if (line.StartsWith('#')) continue;

            string resolved = ResolvePortablePath(line, line, baseDir);
            var item = TrackItem.FromFilePath(resolved);
            if (!string.IsNullOrWhiteSpace(pendingTitle)) item.Title = pendingTitle;
            if (pendingDur > 0) item.DurationSeconds = pendingDur;
            item.IsMissing = !File.Exists(resolved);
            if (!item.IsMissing) item.TrackGuid = TrackIdentityService.ReadGuid(resolved);
            list.Add(item);
            pendingTitle = null;
            pendingDur = 0;
        }
        return list;
    }

    static List<TrackItem> ParsePls(string filePath, string baseDir)
    {
        var files = new SortedDictionary<int, string>();
        var titles = new Dictionary<int, string>();
        var lengths = new Dictionary<int, double>();
        foreach (string raw in File.ReadLines(filePath, Encoding.UTF8))
        {
            string line = raw.Trim();
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string val = line[(eq + 1)..].Trim();
            if (key.StartsWith("File", StringComparison.OrdinalIgnoreCase) && int.TryParse(key[4..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int fi))
                files[fi] = val;
            else if (key.StartsWith("Title", StringComparison.OrdinalIgnoreCase) && int.TryParse(key[5..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ti))
                titles[ti] = val;
            else if (key.StartsWith("Length", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(key[6..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int li)
                && double.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out double sec)
                && double.IsFinite(sec) && sec > 0)
                lengths[li] = sec;
        }

        List<TrackItem> list = [];
        foreach (var (idx, path) in files)
        {
            string resolved = ResolvePortablePath(path, path, baseDir);
            var item = TrackItem.FromFilePath(resolved);
            if (titles.TryGetValue(idx, out string? t) && !string.IsNullOrWhiteSpace(t)) item.Title = t;
            if (lengths.TryGetValue(idx, out double dur) && dur > 0) item.DurationSeconds = dur;
            item.IsMissing = !File.Exists(resolved);
            if (!item.IsMissing) item.TrackGuid = TrackIdentityService.ReadGuid(resolved);
            list.Add(item);
        }
        return list;
    }

    static string ResolvePortablePath(string primaryPath, string? relativePath, string baseDir)
    {
        if (Path.IsPathRooted(primaryPath) && File.Exists(primaryPath)) return primaryPath;

        if (!string.IsNullOrWhiteSpace(relativePath) && !string.IsNullOrEmpty(baseDir))
        {
            try
            {
                string combined = Path.GetFullPath(Path.Combine(baseDir, relativePath));
                if (File.Exists(combined)) return combined;
            }
            catch (Exception ex)
            {
                Log($"Relative path resolve skipped ('{relativePath}'): {ex.Message}", isRun: IsLogEnabled);
            }
        }

        if (!Path.IsPathRooted(primaryPath) && !string.IsNullOrEmpty(baseDir))
        {
            try
            {
                return Path.GetFullPath(Path.Combine(baseDir, primaryPath));
            }
            catch (Exception ex)
            {
                Log($"Primary relative path resolve skipped ('{primaryPath}'): {ex.Message}", isRun: IsLogEnabled);
            }
        }

        if (File.Exists(primaryPath)) return primaryPath;
        return primaryPath;
    }
    #endregion

    static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        string clean = sb.ToString().Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(clean)) return "Playlist";
        if (WindowsReservedNames.Contains(clean)) clean = "_" + clean;
        return clean;
    }

    static void EnsureActivePlaylistValid()
    {
        if (ActivePlaylist is not null && _playlists.Contains(ActivePlaylist)) return;
        string savedId = Settings.LastActivePlaylistId.Value;
        ActivePlaylist = (!string.IsNullOrWhiteSpace(savedId)
            ? _playlists.FirstOrDefault(p => string.Equals(p.Id, savedId, StringComparison.OrdinalIgnoreCase))
            : null) ?? _playlists.FirstOrDefault();
    }

    static void NotifySelectionChanged()
    {
        try { ActiveSelectionChanged?.Invoke(); }
        catch (Exception ex) { Log($"ActiveSelectionChanged handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    static void NotifyChanged()
    {
        try { PlaylistsChanged?.Invoke(); }
        catch (Exception ex) { Log($"PlaylistsChanged handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }
}
