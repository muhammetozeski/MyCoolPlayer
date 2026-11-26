using System.Text;
using System.Text.Json;
using MyCoolPlayer.MainProject.DataModels;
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
    static bool _initialized;

    public static IReadOnlyList<PlaylistDocument> Playlists => _playlists;
    public static PlaylistDocument? ActivePlaylist { get; private set; }
    public static TrackItem? SelectedTrack { get; private set; }
    public static event Action? PlaylistsChanged;
    public static event Action? ActiveSelectionChanged;

    public static void SetActivePlaylist(PlaylistDocument? playlist)
    {
        if (ReferenceEquals(ActivePlaylist, playlist)) return;
        ActivePlaylist = playlist;
        try { ActiveSelectionChanged?.Invoke(); } catch { }
    }

    public static void SetSelectedTrack(TrackItem? track)
    {
        if (ReferenceEquals(SelectedTrack, track)) return;
        SelectedTrack = track;
        try { ActiveSelectionChanged?.Invoke(); } catch { }
    }

    public static void MovePlaylist(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= _playlists.Count) return;
        toIndex = Math.Clamp(toIndex, 0, _playlists.Count - 1);
        if (fromIndex == toIndex) return;
        var item = _playlists[fromIndex];
        _playlists.RemoveAt(fromIndex);
        _playlists.Insert(toIndex, item);
        if (ActivePlaylist is null || !_playlists.Contains(ActivePlaylist))
            ActivePlaylist = _playlists.FirstOrDefault();

        NotifyChanged();
        try { ActiveSelectionChanged?.Invoke(); } catch { }
    }

    public static bool DeletePlaylist(PlaylistDocument playlist)
    {
        if (_playlists.Count <= 1) return false;
        if (!_playlists.Remove(playlist)) return false;
        if (!string.IsNullOrWhiteSpace(playlist.FilePath) && File.Exists(playlist.FilePath))
        {
            try { File.Delete(playlist.FilePath); } catch { }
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

        if (ActivePlaylist is null || !_playlists.Contains(ActivePlaylist))
            ActivePlaylist = _playlists.FirstOrDefault();

        NotifyChanged();
        try { ActiveSelectionChanged?.Invoke(); } catch { }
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
                if (p.HotkeySlot == hotkeySlot) p.HotkeySlot = null;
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
        if (ActivePlaylist is null || !_playlists.Contains(ActivePlaylist))
            ActivePlaylist = _playlists.FirstOrDefault();

        NotifyChanged();
        try { ActiveSelectionChanged?.Invoke(); } catch { }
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
        if (ActivePlaylist is null || !_playlists.Contains(ActivePlaylist))
            ActivePlaylist = _playlists.FirstOrDefault();

        NotifyChanged();
        try { ActiveSelectionChanged?.Invoke(); } catch { }
    }

    public static PlaylistDocument? GetByHotkeySlot(int slot) =>
        _playlists.FirstOrDefault(p => p.HotkeySlot == slot);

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
        playlist.Tracks.RemoveAt(index);
        SavePlaylist(playlist);
        if (ActivePlaylist is null || !_playlists.Contains(ActivePlaylist))
            ActivePlaylist = _playlists.FirstOrDefault();

        NotifyChanged();
        try { ActiveSelectionChanged?.Invoke(); } catch { }
    }

    public static void MoveTrack(PlaylistDocument playlist, int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= playlist.Tracks.Count) return;
        toIndex = Math.Clamp(toIndex, 0, playlist.Tracks.Count - 1);
        if (fromIndex == toIndex) return;

        var item = playlist.Tracks[fromIndex];
        playlist.Tracks.RemoveAt(fromIndex);
        playlist.Tracks.Insert(toIndex, item);
        SavePlaylist(playlist);
        if (ActivePlaylist is null || !_playlists.Contains(ActivePlaylist))
            ActivePlaylist = _playlists.FirstOrDefault();

        NotifyChanged();
        try { ActiveSelectionChanged?.Invoke(); } catch { }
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
            playlist.Tracks = unique;
            SavePlaylist(playlist);
            NotifyChanged();
        }
        return removed;
    }

    public static void SortTracks(PlaylistDocument playlist, string sortKey)
    {
        if (playlist.Tracks.Count <= 1) return;
        playlist.Tracks = sortKey switch
        {
            "title-asc" => [.. playlist.Tracks.OrderBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "title-desc" => [.. playlist.Tracks.OrderByDescending(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "artist" => [.. playlist.Tracks.OrderBy(t => t.Artist ?? string.Empty, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "format" => [.. playlist.Tracks.OrderBy(t => t.FormatBadge, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "folder" => [.. playlist.Tracks.OrderBy(t => t.FolderName, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "shuffle" => ShuffleList(playlist.Tracks),
            _ => playlist.Tracks
        };
        SavePlaylist(playlist);
        NotifyChanged();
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
        int removed = playlist.Tracks.RemoveAll(t => t.IsMissing || !File.Exists(t.FilePath));
        if (removed > 0)
        {
            SavePlaylist(playlist);
            NotifyChanged();
        }
        return removed;
    }

    public static int CopyAllTracks(PlaylistDocument source, PlaylistDocument target)
    {
        if (ReferenceEquals(source, target)) return 0;
        return AddTracks(target, source.Tracks, preventDuplicates: true);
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

    /// <summary>Saves a playlist using our parse-proof JSONL .mcppl format (1 JSON object per line, portable relative + absolute paths + GUID).</summary>
    public static void SavePlaylist(PlaylistDocument playlist)
    {
        if (string.IsNullOrWhiteSpace(playlist.FilePath)) return;
        string? dir = Path.GetDirectoryName(playlist.FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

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
            catch { }

            var entry = new PlaylistEntry
            {
                TrackGuid = t.TrackGuid,
                Path = t.FilePath,
                RelativePath = rel,
                Title = t.Title,
                Artist = t.Artist,
                DurationSeconds = t.DurationSeconds
            };
            sb.AppendLine(JsonSerializer.Serialize(entry, CompactJson));
        }

        string temp = playlist.FilePath + ".tmp";
        File.WriteAllText(temp, sb.ToString(), new UTF8Encoding(false));
        File.Move(temp, playlist.FilePath, overwrite: true);
    }

    /// <summary>Exports any playlist to UTF-8 M3U8 with portable relative paths when possible.</summary>
    public static void ExportM3u8(PlaylistDocument playlist, string targetPath)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(targetPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder();
        sb.AppendLine("#EXTM3U");
        foreach (var t in playlist.Tracks)
        {
            int secs = (int)Math.Round(t.DurationSeconds);
            string label = string.IsNullOrWhiteSpace(t.Artist) ? t.DisplayTitle : $"{t.Artist} - {t.DisplayTitle}";
            sb.AppendLine($"#EXTINF:{secs},{label}");
            sb.AppendLine(t.FilePath);
        }
        File.WriteAllText(targetPath, sb.ToString(), new UTF8Encoding(false));
    }

    /// <summary>Repairs missing tracks inside a single playlist using GUID lookup across known search folders.</summary>
    public static async Task<PlaylistRepairReport> RepairPlaylistAsync(
        PlaylistDocument playlist,
        IEnumerable<string> searchRoots,
        CancellationToken ct = default)
    {
        int missingBefore = 0;
        int repaired = 0;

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

            string? located = await TrackIdentityService.LocateMovedTrackAsync(track.TrackGuid, track.FilePath, searchRoots, ct).ConfigureAwait(false);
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
                catch { }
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
            if (!int.TryParse(line[..s1], out int idx)) continue;

            string field = line[(s1 + 1)..s2].ToLowerInvariant();
            string value = line[(s2 + 1)..];
            entries.TryGetValue(idx, out var cur);

            if (field == "file") cur.Path = value;
            else if (field == "title") cur.Title = value;
            else if (field == "duration2" && double.TryParse(value, out double ms)) cur.DurSec = ms / 1000.0;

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
                    double.TryParse(line[8..comma], out pendingDur);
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
        foreach (string raw in File.ReadLines(filePath, Encoding.UTF8))
        {
            string line = raw.Trim();
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string key = line[..eq].Trim();
            string val = line[(eq + 1)..].Trim();
            if (key.StartsWith("File", StringComparison.OrdinalIgnoreCase) && int.TryParse(key[4..], out int fi))
                files[fi] = val;
            else if (key.StartsWith("Title", StringComparison.OrdinalIgnoreCase) && int.TryParse(key[5..], out int ti))
                titles[ti] = val;
        }

        List<TrackItem> list = [];
        foreach (var (idx, path) in files)
        {
            string resolved = ResolvePortablePath(path, path, baseDir);
            var item = TrackItem.FromFilePath(resolved);
            if (titles.TryGetValue(idx, out string? t) && !string.IsNullOrWhiteSpace(t)) item.Title = t;
            item.IsMissing = !File.Exists(resolved);
            if (!item.IsMissing) item.TrackGuid = TrackIdentityService.ReadGuid(resolved);
            list.Add(item);
        }
        return list;
    }

    static string ResolvePortablePath(string primaryPath, string? relativePath, string baseDir)
    {
        if (File.Exists(primaryPath)) return primaryPath;

        if (!string.IsNullOrWhiteSpace(relativePath) && !string.IsNullOrEmpty(baseDir))
        {
            try
            {
                string combined = Path.GetFullPath(Path.Combine(baseDir, relativePath));
                if (File.Exists(combined)) return combined;
            }
            catch { }
        }

        if (!Path.IsPathRooted(primaryPath) && !string.IsNullOrEmpty(baseDir))
        {
            try
            {
                return Path.GetFullPath(Path.Combine(baseDir, primaryPath));
            }
            catch { }
        }

        return primaryPath;
    }
    #endregion

    static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        return sb.ToString().Trim();
    }

    static void NotifyChanged()
    {
        try { PlaylistsChanged?.Invoke(); } catch { }
    }
}
