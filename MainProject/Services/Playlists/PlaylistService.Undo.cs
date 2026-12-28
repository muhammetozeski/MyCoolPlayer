using System.Diagnostics;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Localization;
using MyCoolPlayer.MainProject.Services.Platform;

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

    sealed class UndoBatchHandle : IDisposable
    {
        int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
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
    /// Opens a coalesced library-wide undo transaction so multi-step mutations (such as importing or deleting multiple playlists)
    /// collapse into a single <c>Ctrl+Z</c> undo step.
    /// </summary>
    /// <param name="label">Human-readable label describing the combined operation.</param>
    /// <returns>Disposable transaction scope handle.</returns>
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

        return new UndoBatchHandle();
    }

    internal static void PushUndo(PlaylistDocument playlist, string label)
    {
        lock (UndoLock)
        {
            if (_undoBatchDepth > 0)
                return;
        }

        var tracksSnapshot = playlist.GetTracksSnapshot();
        var clonedTracks = new List<TrackItem>(tracksSnapshot.Length);
        for (int i = 0; i < tracksSnapshot.Length; i++)
            clonedTracks.Add(CloneTrackItem(tracksSnapshot[i]));

        PushUndoEntry(new StudioUndoEntry
        {
            Label = label,
            IsFullLibrary = false,
            TargetPlaylistId = playlist.Id,
            ActivePlaylistId = ActivePlaylist?.Id,
            SinglePlaylistTracks = clonedTracks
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

        PushUndoEntry(CaptureFullLibrarySnapshot(label));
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
        var allPlaylists = Playlists;
        var snapshots = new List<PlaylistStateSnapshot>(allPlaylists.Count);
        for (int i = 0; i < allPlaylists.Count; i++)
        {
            var playlist = allPlaylists[i];
            var tracks = playlist.GetTracksSnapshot();
            var clonedTracks = new List<TrackItem>(tracks.Length);
            for (int trackIndex = 0; trackIndex < tracks.Length; trackIndex++)
                clonedTracks.Add(CloneTrackItem(tracks[trackIndex]));
            snapshots.Add(new PlaylistStateSnapshot(playlist.Id, playlist.Name, playlist.FilePath, playlist.HotkeySlot, clonedTracks));
        }

        return new StudioUndoEntry
        {
            Label = label,
            IsFullLibrary = true,
            ActivePlaylistId = ActivePlaylist?.Id,
            LibraryPlaylists = snapshots
        };
    }

    static StudioUndoEntry CaptureOppositeSnapshot(StudioUndoEntry restoring)
    {
        if (restoring.IsFullLibrary)
            return CaptureFullLibrarySnapshot(restoring.Label);

        var playlist = Playlists.FirstOrDefault(item => item.Id == restoring.TargetPlaylistId);
        if (playlist is null)
            return CaptureFullLibrarySnapshot(restoring.Label);

        var tracks = playlist.GetTracksSnapshot();
        var clonedTracks = new List<TrackItem>(tracks.Length);
        for (int i = 0; i < tracks.Length; i++)
            clonedTracks.Add(CloneTrackItem(tracks[i]));

        return new StudioUndoEntry
        {
            Label = restoring.Label,
            IsFullLibrary = false,
            TargetPlaylistId = playlist.Id,
            ActivePlaylistId = ActivePlaylist?.Id,
            SinglePlaylistTracks = clonedTracks
        };
    }

    /// <summary>Restores the most recent undo snapshot (single playlist or full library) and pushes prior state onto Redo.</summary>
    /// <returns>Restored action label, or <see langword="null"/> if the undo stack is empty.</returns>
    public static string? UndoLastAction()
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        StudioUndoEntry? entry;
        lock (UndoLock)
        {
            if (_undoHistory.Count == 0)
                return null;
            entry = _undoHistory[^1];
        }

        var redoSnapshot = CaptureOppositeSnapshot(entry);
        if (!ApplyUndoSnapshot(entry))
            return null;

        lock (UndoLock)
        {
            int idx = _undoHistory.LastIndexOf(entry);
            if (idx >= 0)
                _undoHistory.RemoveAt(idx);
            if (_redoHistory.Count >= MaxUndoEntries)
                _redoHistory.RemoveAt(0);
            _redoHistory.Add(redoSnapshot);
        }

        stopwatch.Stop();
        Log($"UndoLastAction applied; label='{entry.Label}'; fullLibrary={entry.IsFullLibrary}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        return entry.Label;
    }

    /// <summary>Re-applies the most recently undone snapshot and pushes current state back onto Undo.</summary>
    /// <returns>Redone action label, or <see langword="null"/> if the redo stack is empty.</returns>
    public static string? RedoLastAction()
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        StudioUndoEntry? entry;
        lock (UndoLock)
        {
            if (_redoHistory.Count == 0)
                return null;
            entry = _redoHistory[^1];
        }

        var undoSnapshot = CaptureOppositeSnapshot(entry);
        if (!ApplyUndoSnapshot(entry))
            return null;

        lock (UndoLock)
        {
            int idx = _redoHistory.LastIndexOf(entry);
            if (idx >= 0)
                _redoHistory.RemoveAt(idx);
            if (_undoHistory.Count >= MaxUndoEntries)
                _undoHistory.RemoveAt(0);
            _undoHistory.Add(undoSnapshot);
        }

        stopwatch.Stop();
        Log($"RedoLastAction applied; label='{entry.Label}'; fullLibrary={entry.IsFullLibrary}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        return entry.Label;
    }

    static bool ApplyUndoSnapshot(StudioUndoEntry entry)
    {
        if (!entry.IsFullLibrary && entry.SinglePlaylistTracks is not null)
        {
            var playlist = Playlists.FirstOrDefault(item => item.Id == entry.TargetPlaylistId);
            if (playlist is null)
                return false;

            playlist.ReplaceTracks([.. entry.SinglePlaylistTracks.Select(static track => CloneTrackItem(track))]);
            SchedulePlaylistSave(playlist);
            NotifyChanged();
            NotifySelectionChanged();
            return true;
        }

        if (entry.LibraryPlaylists is null || entry.LibraryPlaylists.Count == 0)
            return false;

        string playlistsRoot = Path.GetFullPath(Path.Combine(AppPaths.UserData, "Playlists"));
        List<PlaylistDocument> removedDocuments;
        var restoredDocuments = new List<PlaylistDocument>(entry.LibraryPlaylists.Count);

        lock (PlaylistsLock)
        {
            var existingById = _playlists.ToDictionary(static playlist => playlist.Id, StringComparer.Ordinal);
            var targetIds = new HashSet<string>(entry.LibraryPlaylists.Select(static snap => snap.Id), StringComparer.Ordinal);
            removedDocuments = _playlists.Where(playlist => !targetIds.Contains(playlist.Id)).ToList();

            _playlists.Clear();
            foreach (var snapshot in entry.LibraryPlaylists)
            {
                if (existingById.TryGetValue(snapshot.Id, out var existing))
                {
                    existing.Name = snapshot.Name;
                    existing.FilePath = snapshot.FilePath;
                    existing.HotkeySlot = snapshot.HotkeySlot;
                    existing.ReplaceTracks([.. snapshot.Tracks.Select(static track => CloneTrackItem(track))]);
                    existing.TouchRevision();
                    _playlists.Add(existing);
                    restoredDocuments.Add(existing);
                }
                else
                {
                    var recreated = new PlaylistDocument
                    {
                        Id = snapshot.Id,
                        Name = snapshot.Name,
                        FilePath = snapshot.FilePath,
                        HotkeySlot = snapshot.HotkeySlot
                    };
                    recreated.ReplaceTracks([.. snapshot.Tracks.Select(static track => CloneTrackItem(track))]);
                    _playlists.Add(recreated);
                    restoredDocuments.Add(recreated);
                }
            }
            UpdatePlaylistsSnapshotUnderLock();
        }

        foreach (var removed in removedDocuments)
        {
            if (string.IsNullOrWhiteSpace(removed.FilePath))
                continue;
            PendingPlaylistSaves.TryRemove(removed.FilePath, out _);
            string fullPath = Path.GetFullPath(removed.FilePath);
            if (fullPath.StartsWith(playlistsRoot, StringComparison.OrdinalIgnoreCase) &&
                fullPath.EndsWith(".mcppl", StringComparison.OrdinalIgnoreCase))
            {
                QueueResilientPlaylistFileDelete(removed, restoreIndexIfFailed: _playlists.Count);
            }
        }

        foreach (var document in restoredDocuments)
            SchedulePlaylistSave(document);

        var nextActive = (!string.IsNullOrWhiteSpace(entry.ActivePlaylistId)
                ? Playlists.FirstOrDefault(playlist => playlist.Id == entry.ActivePlaylistId)
                : null)
            ?? Playlists.FirstOrDefault();
        SetActivePlaylist(nextActive);
        NotifyChanged();
        NotifySelectionChanged();
        return true;
    }

    static void QueueResilientPlaylistFileDelete(PlaylistDocument removedPlaylist, int restoreIndexIfFailed)
    {
        string targetPath = removedPlaylist.FilePath;
        if (string.IsNullOrWhiteSpace(targetPath))
            return;

        _ = Task.Run(async () =>
        {
            var deleteResult = await RunSafelyAsync(async cancellationToken =>
            {
                await Resilience.ExecuteResilientlyAsync(
                    token => Task.Run(() =>
                    {
                        token.ThrowIfCancellationRequested();
                        if (!File.Exists(targetPath))
                            return;

                        try
                        {
                            File.Delete(targetPath);
                        }
                        catch (UnauthorizedAccessException)
                        {
                            string playlistsRoot = Path.GetFullPath(Path.Combine(AppPaths.UserData, "Playlists"));
                            string fullTarget = Path.GetFullPath(targetPath);
                            if (fullTarget.StartsWith(playlistsRoot, StringComparison.OrdinalIgnoreCase))
                            {
                                FileAttributes attrs = File.GetAttributes(fullTarget);
                                if ((attrs & FileAttributes.ReadOnly) != 0)
                                {
                                    Log($"Clearing ReadOnly attribute on portable .mcppl before deletion; file={Path.GetFileName(fullTarget)}", LogLevel.Warning, isRun: IsLogEnabled);
                                    File.SetAttributes(fullTarget, attrs & ~FileAttributes.ReadOnly);
                                    File.Delete(fullTarget);
                                    return;
                                }
                            }
                            throw;
                        }
                    }, token),
                    shouldRetry: static exception => exception is IOException,
                    cancellationToken: cancellationToken,
                    retryCount: 2,
                    attemptTimeout: TimeSpan.FromSeconds(4),
                    totalTimeout: TimeSpan.FromSeconds(10),
                    retryDelay: TimeSpan.FromMilliseconds(150),
                    operationName: "DeleteMcpplFile").ConfigureAwait(false);
            }, operationName: "DeletePlaylistFileResilient").ConfigureAwait(false);

            if (!deleteResult.Succeeded && File.Exists(targetPath))
            {
                RestoreFailedDeletedPlaylist(removedPlaylist, restoreIndexIfFailed);
                DialogWindowState.ReportOperationError(new OperationErrorReport(
                    ErrorKey: "playlist-delete",
                    Title: Strings.ErrorPlaylistDeleteFailedTitle,
                    UserMessage: string.Format(Strings.ErrorPlaylistDeleteFailedFormat, removedPlaylist.Name),
                    TargetPath: targetPath,
                    TechnicalDetail: deleteResult.Error?.ToString(),
                    RetryAction: () =>
                    {
                        DeletePlaylist(removedPlaylist);
                        return Task.CompletedTask;
                    }));
            }
        });
    }

    static void RestoreFailedDeletedPlaylist(PlaylistDocument playlist, int preferredIndex)
    {
        bool restored = false;
        lock (PlaylistsLock)
        {
            if (!_playlists.Any(existing => existing.Id == playlist.Id))
            {
                int insertAt = Math.Clamp(preferredIndex, 0, _playlists.Count);
                _playlists.Insert(insertAt, playlist);
                UpdatePlaylistsSnapshotUnderLock();
                restored = true;
            }
        }

        if (restored)
        {
            Log($"Restored playlist '{playlist.Name}' into memory because disk deletion failed; path={playlist.FilePath}", LogLevel.Warning, isRun: IsLogEnabled);
            NotifyChanged();
            NotifySelectionChanged();
        }
    }

    /// <summary>Deletes multiple playlists in a single undoable transaction, always preserving at least one playlist.</summary>
    /// <param name="targets">Playlists to remove.</param>
    /// <returns>Number of playlists removed from the active library collection.</returns>
    public static int DeletePlaylists(IEnumerable<PlaylistDocument> targets)
    {
        if (targets is null)
            return 0;

        var uniqueTargets = targets.Where(static playlist => playlist is not null).Distinct().ToList();
        if (uniqueTargets.Count == 0)
            return 0;

        var currentPlaylists = Playlists;
        if (currentPlaylists.Count <= 1)
            return 0;

        int maxDeletable = currentPlaylists.Count - 1;
        if (uniqueTargets.Count > maxDeletable)
            uniqueTargets = uniqueTargets.Take(maxDeletable).ToList();

        string batchLabel = string.Format(Strings.UndoDeletePlaylistsFormat, uniqueTargets.Count);
        int deletedCount = 0;
        using (BeginUndoBatch(batchLabel))
        {
            foreach (var playlist in uniqueTargets)
            {
                if (DeletePlaylist(playlist))
                    deletedCount++;
            }
        }
        return deletedCount;
    }

    /// <summary>Checks whether a bulk/streaming operation matching <paramref name="kind"/> is currently active.</summary>
    /// <param name="kind">Operation kind prefix (e.g. <c>guid-repair</c>, <c>loudness</c>, <c>ingest</c>, <c>wav-export</c>).</param>
    /// <returns><see langword="true"/> when a matching bulk or ingest scope is active.</returns>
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
