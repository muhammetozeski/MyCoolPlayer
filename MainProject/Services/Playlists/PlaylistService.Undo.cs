using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Localization;

namespace MyCoolPlayer.MainProject.Services.Playlists;

public static partial class PlaylistService
{
    sealed record PlaylistStateSnapshot(
        string Id,
        string Name,
        string FilePath,
        int? HotkeySlot,
        List<TrackItem> Tracks);

    sealed class StudioUndoEntry
    {
        public required string Label { get; init; }
        public bool IsFullLibrary { get; init; }
        public string? TargetPlaylistId { get; init; }
        public string? ActivePlaylistId { get; init; }
        public List<TrackItem>? SinglePlaylistTracks { get; init; }
        public List<PlaylistStateSnapshot>? LibraryPlaylists { get; init; }
    }

    sealed class UndoBatchHandle(bool openedRoot) : IDisposable
    {
        int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            if (!openedRoot)
                return;
            lock (UndoLock)
            {
                if (_undoBatchDepth > 0)
                    _undoBatchDepth--;
            }
        }
    }

    static readonly List<StudioUndoEntry> _undoHistory = [];
    static readonly List<StudioUndoEntry> _redoHistory = [];
    static int _undoBatchDepth;

    /// <summary>Gets whether at least one undo snapshot is available.</summary>
    public static bool CanUndo
    {
        get { lock (UndoLock) return _undoHistory.Count > 0; }
    }

    /// <summary>Gets the human-readable label of the most recent undoable action, if any.</summary>
    public static string? LastUndoLabel
    {
        get { lock (UndoLock) return _undoHistory.Count > 0 ? _undoHistory[^1].Label : null; }
    }

    /// <summary>Gets whether at least one redo snapshot is available.</summary>
    public static bool CanRedo
    {
        get { lock (UndoLock) return _redoHistory.Count > 0; }
    }

    /// <summary>Gets the human-readable label of the most recent redoable action, if any.</summary>
    public static string? LastRedoLabel
    {
        get { lock (UndoLock) return _redoHistory.Count > 0 ? _redoHistory[^1].Label : null; }
    }

    /// <summary>
    /// Opens a coalesced library-wide undo transaction so multi-step mutations (such as importing 50 playlists
    /// or deleting multiple playlists) collapse into a single <c>Ctrl+Z</c> undo step.
    /// </summary>
    /// <param name="label">Human-readable label describing the combined operation.</param>
    public static IDisposable BeginUndoBatch(string label)
    {
        bool shouldCapture;
        lock (UndoLock)
        {
            shouldCapture = _undoBatchDepth == 0;
            _undoBatchDepth++;
        }

        if (shouldCapture)
            PushLibraryUndoInternal(label, ignoreBatchGuard: true);

        return new UndoBatchHandle(openedRoot: true);
    }

    static void PushUndo(PlaylistDocument playlist, string label)
    {
        lock (UndoLock)
        {
            if (_undoBatchDepth > 0)
                return;
        }

        var tracksSnapshot = playlist.GetTracksSnapshot();
        List<TrackItem> clonedList = new(tracksSnapshot.Length);
        for (int i = 0; i < tracksSnapshot.Length; i++)
            clonedList.Add(CloneTrackItem(tracksSnapshot[i]));

        PushUndoEntry(new StudioUndoEntry
        {
            Label = label,
            IsFullLibrary = false,
            TargetPlaylistId = playlist.Id,
            ActivePlaylistId = ActivePlaylist?.Id,
            SinglePlaylistTracks = clonedList
        });
    }

    static void PushLibraryUndo(string label) => PushLibraryUndoInternal(label, ignoreBatchGuard: false);

    static void PushLibraryUndoInternal(string label, bool ignoreBatchGuard)
    {
        lock (UndoLock)
        {
            if (!ignoreBatchGuard && _undoBatchDepth > 0)
                return;
        }

        var entry = CaptureFullLibrarySnapshot(label);
        PushUndoEntry(entry);
    }

    static void PushUndoEntry(StudioUndoEntry entry)
    {
        lock (UndoLock)
        {
            if (_undoHistory.Count >= MaxUndoEntries)
                _undoHistory.RemoveAt(0);
            _undoHistory.Add(entry);
            _redoHistory.Clear();
        }
    }

    static StudioUndoEntry CaptureFullLibrarySnapshot(string label)
    {
        var all = Playlists;
        var snapshots = new List<PlaylistStateSnapshot>(all.Count);
        for (int i = 0; i < all.Count; i++)
        {
            var pl = all[i];
            var tracks = pl.GetTracksSnapshot();
            var cloned = new List<TrackItem>(tracks.Length);
            for (int ti = 0; ti < tracks.Length; ti++)
                cloned.Add(CloneTrackItem(tracks[ti]));
            snapshots.Add(new PlaylistStateSnapshot(pl.Id, pl.Name, pl.FilePath, pl.HotkeySlot, cloned));
        }

        return new StudioUndoEntry
        {
            Label = label,
            IsFullLibrary = true,
            ActivePlaylistId = ActivePlaylist?.Id,
            LibraryPlaylists = snapshots
        };
    }

    static StudioUndoEntry? CaptureOppositeSnapshot(StudioUndoEntry restoring)
    {
        if (restoring.IsFullLibrary)
            return CaptureFullLibrarySnapshot(restoring.Label);

        var pl = Playlists.FirstOrDefault(p => p.Id == restoring.TargetPlaylistId);
        if (pl is null)
            return CaptureFullLibrarySnapshot(restoring.Label);

        var tracks = pl.GetTracksSnapshot();
        var cloned = new List<TrackItem>(tracks.Length);
        for (int i = 0; i < tracks.Length; i++)
            cloned.Add(CloneTrackItem(tracks[i]));

        return new StudioUndoEntry
        {
            Label = restoring.Label,
            IsFullLibrary = false,
            TargetPlaylistId = pl.Id,
            ActivePlaylistId = ActivePlaylist?.Id,
            SinglePlaylistTracks = cloned
        };
    }

    /// <summary>Restores the most recent undo snapshot (single playlist or full library) and pushes current state to Redo.</summary>
    /// <returns>Restored action label, or <see langword="null"/> if the undo stack is empty.</returns>
    public static string? UndoLastAction()
    {
        StudioUndoEntry? entry;
        lock (UndoLock)
        {
            if (_undoHistory.Count == 0)
                return null;
            entry = _undoHistory[^1];
            _undoHistory.RemoveAt(_undoHistory.Count - 1);
        }

        var redoSnapshot = CaptureOppositeSnapshot(entry);
        if (!ApplyUndoSnapshot(entry))
            return null;

        if (redoSnapshot is not null)
        {
            lock (UndoLock)
            {
                if (_redoHistory.Count >= MaxUndoEntries)
                    _redoHistory.RemoveAt(0);
                _redoHistory.Add(redoSnapshot);
            }
        }

        return entry.Label;
    }

    /// <summary>Re-applies the most recently undone snapshot and pushes current state back onto Undo.</summary>
    /// <returns>Redone action label, or <see langword="null"/> if the redo stack is empty.</returns>
    public static string? RedoLastAction()
    {
        StudioUndoEntry? entry;
        lock (UndoLock)
        {
            if (_redoHistory.Count == 0)
                return null;
            entry = _redoHistory[^1];
            _redoHistory.RemoveAt(_redoHistory.Count - 1);
        }

        var undoSnapshot = CaptureOppositeSnapshot(entry);
        if (!ApplyUndoSnapshot(entry))
            return null;

        if (undoSnapshot is not null)
        {
            lock (UndoLock)
            {
                if (_undoHistory.Count >= MaxUndoEntries)
                    _undoHistory.RemoveAt(0);
                _undoHistory.Add(undoSnapshot);
            }
        }

        return entry.Label;
    }

    static bool ApplyUndoSnapshot(StudioUndoEntry entry)
    {
        if (!entry.IsFullLibrary && entry.SinglePlaylistTracks is not null)
        {
            var pl = Playlists.FirstOrDefault(p => p.Id == entry.TargetPlaylistId);
            if (pl is null)
                return false;

            pl.ReplaceTracks([.. entry.SinglePlaylistTracks.Select(static t => CloneTrackItem(t))]);
            SchedulePlaylistSave(pl);
            NotifyChanged();
            NotifySelectionChanged();
            return true;
        }

        if (entry.LibraryPlaylists is null || entry.LibraryPlaylists.Count == 0)
            return false;

        string playlistsRoot = Path.GetFullPath(Path.Combine(AppPaths.UserData, "Playlists"));
        List<PlaylistDocument> removedDocs;
        List<PlaylistDocument> restoredDocs = new(entry.LibraryPlaylists.Count);

        lock (PlaylistsLock)
        {
            var existingById = _playlists.ToDictionary(static p => p.Id, StringComparer.Ordinal);
            var targetIds = new HashSet<string>(entry.LibraryPlaylists.Select(static s => s.Id), StringComparer.Ordinal);
            removedDocs = _playlists.Where(p => !targetIds.Contains(p.Id)).ToList();

            _playlists.Clear();
            foreach (var snap in entry.LibraryPlaylists)
            {
                if (existingById.TryGetValue(snap.Id, out var existing))
                {
                    existing.Name = snap.Name;
                    existing.FilePath = snap.FilePath;
                    existing.HotkeySlot = snap.HotkeySlot;
                    existing.ReplaceTracks([.. snap.Tracks.Select(static t => CloneTrackItem(t))]);
                    existing.TouchRevision();
                    _playlists.Add(existing);
                    restoredDocs.Add(existing);
                }
                else
                {
                    var recreated = new PlaylistDocument
                    {
                        Id = snap.Id,
                        Name = snap.Name,
                        FilePath = snap.FilePath,
                        HotkeySlot = snap.HotkeySlot
                    };
                    recreated.ReplaceTracks([.. snap.Tracks.Select(static t => CloneTrackItem(t))]);
                    _playlists.Add(recreated);
                    restoredDocs.Add(recreated);
                }
            }
            UpdatePlaylistsSnapshotUnderLock();
        }

        // Remove .mcppl files belonging strictly to Path.Combine(AppPaths.UserData, "Playlists") for undone newly-created playlists
        foreach (var removed in removedDocs)
        {
            if (string.IsNullOrWhiteSpace(removed.FilePath))
                continue;
            PendingPlaylistSaves.TryRemove(removed.FilePath, out _);
            try
            {
                string full = Path.GetFullPath(removed.FilePath);
                if (full.StartsWith(playlistsRoot, StringComparison.OrdinalIgnoreCase) &&
                    full.EndsWith(".mcppl", StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(full))
                {
                    File.Delete(full);
                }
            }
            catch (Exception ex)
            {
                Log($"Undo playlist file cleanup failed; file={Path.GetFileName(removed.FilePath)}; error={ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
            }
        }

        foreach (var doc in restoredDocs)
            SchedulePlaylistSave(doc);

        var nextActive = (!string.IsNullOrWhiteSpace(entry.ActivePlaylistId)
                ? Playlists.FirstOrDefault(p => p.Id == entry.ActivePlaylistId)
                : null)
            ?? Playlists.FirstOrDefault();
        SetActivePlaylist(nextActive);
        NotifyChanged();
        NotifySelectionChanged();
        return true;
    }

    /// <summary>Deletes multiple playlists in a single undoable transaction, always preserving at least one playlist.</summary>
    /// <param name="targets">Playlists to remove.</param>
    /// <returns>Number of playlists actually deleted.</returns>
    public static int DeletePlaylists(IEnumerable<PlaylistDocument> targets)
    {
        if (targets is null)
            return 0;

        var unique = targets.Where(static p => p is not null).Distinct().ToList();
        if (unique.Count == 0)
            return 0;

        var current = Playlists;
        if (current.Count <= 1)
            return 0;

        int maxDeletable = current.Count - 1;
        if (unique.Count > maxDeletable)
            unique = unique.Take(maxDeletable).ToList();

        string label = LocManager.Current == "tr"
            ? $"{unique.Count} liste silme"
            : $"Delete {unique.Count} playlists";

        int deleted = 0;
        using (BeginUndoBatch(label))
        {
            foreach (var pl in unique)
            {
                if (DeletePlaylist(pl))
                    deleted++;
            }
        }
        return deleted;
    }

    /// <summary>Checks whether a bulk/streaming operation matching <paramref name="kind"/> is currently active.</summary>
    /// <param name="kind">Operation kind prefix (e.g. <c>guid-repair</c>, <c>loudness</c>, <c>ingest</c>, <c>wav-export</c>).</param>
    public static bool IsOperationKindRunning(string? kind)
    {
        if (string.IsNullOrWhiteSpace(kind))
            return false;
        if (string.Equals(kind, "ingest", StringComparison.OrdinalIgnoreCase))
            return CurrentIngestProgress.IsActive;
        var bulk = CurrentBulkProgress;
        return bulk.IsActive && bulk.OperationKind.StartsWith(kind, StringComparison.OrdinalIgnoreCase);
    }
}
