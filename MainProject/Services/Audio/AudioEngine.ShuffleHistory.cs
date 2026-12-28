using System.Security.Cryptography;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Playlists;

namespace MyCoolPlayer.MainProject.Services.Audio;

public static partial class AudioEngine
{
    static readonly Lock ShuffleHistoryLock = new();
    static readonly List<TrackItem> _shuffleHistory = [];
    static readonly HashSet<string> _shufflePlayedKeys = new(StringComparer.OrdinalIgnoreCase);
    static int _shuffleCursor = -1;
    static string? _activeQueuePlaylistId;
    static TimeSpan _restoredPausedPosition = TimeSpan.Zero;
    static string? _restoredPausedPath;

    /// <summary>Gets whether shuffle playback currently sits behind one or more previously visited forward tracks.</summary>
    public static bool HasShuffleFuture
    {
        get
        {
            lock (ShuffleHistoryLock)
                return Shuffle && _shuffleCursor >= 0 && _shuffleCursor < _shuffleHistory.Count - 1;
        }
    }

    /// <summary>Gets how many forward tracks exist in the current shuffle history ahead of the cursor.</summary>
    public static int ShuffleFutureCount
    {
        get
        {
            lock (ShuffleHistoryLock)
                return Shuffle && _shuffleCursor >= 0 && _shuffleCursor < _shuffleHistory.Count - 1
                    ? _shuffleHistory.Count - 1 - _shuffleCursor
                    : 0;
        }
    }

    /// <summary>Gets whether shuffle history can step back to a previously played track.</summary>
    public static bool CanShuffleStepBack
    {
        get
        {
            lock (ShuffleHistoryLock)
                return Shuffle && _shuffleCursor > 0;
        }
    }

    static string BuildTrackShuffleKey(TrackItem track) =>
        !string.IsNullOrWhiteSpace(track.TrackGuid) ? $"guid:{track.TrackGuid}" : $"path:{track.FilePath}";

    /// <summary>Truncates any forward branch in shuffle history beyond the current cursor so the next advance picks a fresh cryptographic random track.</summary>
    /// <returns>Number of future history entries discarded.</returns>
    public static int TruncateShuffleFuture()
    {
        int removed = 0;
        lock (ShuffleHistoryLock)
        {
            if (_shuffleCursor >= 0 && _shuffleCursor < _shuffleHistory.Count - 1)
            {
                removed = _shuffleHistory.Count - 1 - _shuffleCursor;
                _shuffleHistory.RemoveRange(_shuffleCursor + 1, removed);
            }
        }
        if (removed > 0)
        {
            Log($"Shuffle future branch truncated; discardedCount={removed}", isRun: IsLogEnabled);
            NotifyStateChanged();
        }
        return removed;
    }

    static void ResetShuffleSessionLocked(string? playlistId, TrackItem? initialTrack)
    {
        _activeQueuePlaylistId = playlistId;
        _shuffleHistory.Clear();
        _shufflePlayedKeys.Clear();
        _shuffleCursor = -1;

        if (initialTrack is not null)
        {
            _shuffleHistory.Add(initialTrack);
            _shuffleCursor = 0;
            _shufflePlayedKeys.Add(BuildTrackShuffleKey(initialTrack));
        }
    }

    static void RecordManualTrackSelectionInShuffle(IReadOnlyList<TrackItem> list, TrackItem track, string? playlistId)
    {
        lock (ShuffleHistoryLock)
        {
            bool sameSession = !string.IsNullOrWhiteSpace(playlistId)
                ? string.Equals(_activeQueuePlaylistId, playlistId, StringComparison.Ordinal)
                : (_activeQueuePlaylistId is null && _queue.Count > 0 && list.Count == _queue.Count &&
                   list.Count > 0 && string.Equals(list[0].FilePath, _queue[0].FilePath, StringComparison.OrdinalIgnoreCase));

            if (!sameSession || _shuffleHistory.Count == 0)
            {
                ResetShuffleSessionLocked(playlistId, track);
                return;
            }

            // If user navigated back in shuffle history and manually picked another track, discard the forward branch.
            if (_shuffleCursor >= 0 && _shuffleCursor < _shuffleHistory.Count - 1)
            {
                _shuffleHistory.RemoveRange(_shuffleCursor + 1, _shuffleHistory.Count - 1 - _shuffleCursor);
            }

            string key = BuildTrackShuffleKey(track);
            bool alreadyAtCursor = _shuffleCursor >= 0 && _shuffleCursor < _shuffleHistory.Count &&
                string.Equals(BuildTrackShuffleKey(_shuffleHistory[_shuffleCursor]), key, StringComparison.OrdinalIgnoreCase);

            if (!alreadyAtCursor)
            {
                _shuffleHistory.Add(track);
                _shuffleCursor = _shuffleHistory.Count - 1;
            }

            _shufflePlayedKeys.Add(key);
        }
    }

    /// <summary>
    /// Synchronizes the active playback queue and shuffle history when tracks are added to or removed from the owning playlist.
    /// Newly added tracks automatically join the unplayed cryptographic shuffle pool, while removed tracks are purged safely.
    /// </summary>
    /// <param name="updatedList">Updated playlist track snapshot.</param>
    /// <param name="playlistId">Identifier of the modified playlist.</param>
    public static void SyncQueueWithActivePlaylist(IReadOnlyList<TrackItem> updatedList, string? playlistId)
    {
        if (updatedList is null || string.IsNullOrWhiteSpace(playlistId))
            return;

        lock (ShuffleHistoryLock)
        {
            if (!string.Equals(_activeQueuePlaylistId, playlistId, StringComparison.Ordinal))
                return;

            _queue = [.. updatedList];

            var liveByKey = new Dictionary<string, TrackItem>(_queue.Count, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _queue.Count; i++)
                liveByKey.TryAdd(BuildTrackShuffleKey(_queue[i]), _queue[i]);

            // Keep _queueIndex aligned with CurrentTrack
            if (CurrentTrack is { } cur)
            {
                int idx = _queue.FindIndex(t => string.Equals(t.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase));
                _queueIndex = idx;
            }
            else
            {
                _queueIndex = -1;
            }

            // Prune deleted tracks from shuffle history while preserving the cursor position
            for (int i = _shuffleHistory.Count - 1; i >= 0; i--)
            {
                string key = BuildTrackShuffleKey(_shuffleHistory[i]);
                if (liveByKey.TryGetValue(key, out var updatedItem))
                {
                    _shuffleHistory[i] = updatedItem;
                }
                else
                {
                    _shuffleHistory.RemoveAt(i);
                    if (i < _shuffleCursor)
                        _shuffleCursor--;
                    else if (i == _shuffleCursor && _shuffleCursor >= _shuffleHistory.Count)
                        _shuffleCursor = _shuffleHistory.Count - 1;
                }
            }

            _shufflePlayedKeys.RemoveWhere(k => !liveByKey.ContainsKey(k));
        }
    }

    static TrackItem? ResolveNextShuffleTrackLocked()
    {
        if (_queue.Count == 0)
            return null;

        // 1. If we stepped back in shuffle history, advance along the recorded forward history first!
        if (_shuffleCursor >= 0 && _shuffleCursor < _shuffleHistory.Count - 1)
        {
            _shuffleCursor++;
            var nextFromHistory = _shuffleHistory[_shuffleCursor];
            int idx = _queue.FindIndex(t => string.Equals(t.FilePath, nextFromHistory.FilePath, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
                _queueIndex = idx;
            return nextFromHistory;
        }

        // Ensure current track is recorded in the played set and history
        if (CurrentTrack is { } cur)
        {
            string curKey = BuildTrackShuffleKey(cur);
            _shufflePlayedKeys.Add(curKey);
            if (_shuffleHistory.Count == 0)
            {
                _shuffleHistory.Add(cur);
                _shuffleCursor = 0;
            }
        }

        // 2. Build the unplayed pool of queue indices (prefer non-missing tracks)
        List<int> unplayed = new(_queue.Count);
        for (int i = 0; i < _queue.Count; i++)
        {
            var cand = _queue[i];
            if (cand.IsMissing)
                continue;
            if (!_shufflePlayedKeys.Contains(BuildTrackShuffleKey(cand)))
                unplayed.Add(i);
        }

        // Fallback to any non-played even if marked missing
        if (unplayed.Count == 0)
        {
            for (int i = 0; i < _queue.Count; i++)
            {
                if (!_shufflePlayedKeys.Contains(BuildTrackShuffleKey(_queue[i])))
                    unplayed.Add(i);
            }
        }

        // 3. All tracks have been played once: start a fresh cycle (excluding current track if queue has > 1)
        if (unplayed.Count == 0)
        {
            _shufflePlayedKeys.Clear();
            string? curKey = CurrentTrack is not null ? BuildTrackShuffleKey(CurrentTrack) : null;
            if (curKey is not null && _queue.Count > 1)
                _shufflePlayedKeys.Add(curKey);

            for (int i = 0; i < _queue.Count; i++)
            {
                if (_queue[i].IsMissing && _queue.Count > 1)
                    continue;
                if (curKey is not null && _queue.Count > 1 && string.Equals(BuildTrackShuffleKey(_queue[i]), curKey, StringComparison.OrdinalIgnoreCase))
                    continue;
                unplayed.Add(i);
            }

            if (unplayed.Count == 0)
            {
                for (int i = 0; i < _queue.Count; i++)
                    unplayed.Add(i);
            }
        }

        if (unplayed.Count == 0)
            return null;

        int chosenQueueIdx = unplayed[RandomNumberGenerator.GetInt32(unplayed.Count)];
        var chosen = _queue[chosenQueueIdx];
        _queueIndex = chosenQueueIdx;
        _shuffleHistory.Add(chosen);
        _shuffleCursor = _shuffleHistory.Count - 1;
        _shufflePlayedKeys.Add(BuildTrackShuffleKey(chosen));
        return chosen;
    }

    static TrackItem? ResolvePreviousShuffleTrackLocked()
    {
        if (_shuffleCursor <= 0 || _shuffleCursor >= _shuffleHistory.Count)
            return null;

        _shuffleCursor--;
        var prev = _shuffleHistory[_shuffleCursor];
        int idx = _queue.FindIndex(t => string.Equals(t.FilePath, prev.FilePath, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
            _queueIndex = idx;
        return prev;
    }

    /// <summary>
    /// Restores the last session's track (paused at its last timestamp), binds the owning playlist queue so Next/Previous work immediately,
    /// and asynchronously probes duration, tags, GUID, and cover art off the UI thread.
    /// </summary>
    /// <param name="preferredPlaylist">Optional active playlist to match the resumed track against.</param>
    public static void RestoreLastSessionIfAvailable(PlaylistDocument? preferredPlaylist = null)
    {
        if (!Settings.ResumeLastSession.Value)
            return;

        string last = Settings.LastTrackPath.Value;
        if (string.IsNullOrWhiteSpace(last) || !File.Exists(last))
            return;

        // Find matching playlist & real TrackItem so Next/Prev and metadata stay synchronized from frame 0
        PlaylistDocument? owningPlaylist = null;
        TrackItem? matchedTrack = null;

        if (preferredPlaylist is not null)
        {
            var snap = preferredPlaylist.GetTracksSnapshot();
            matchedTrack = Array.Find(snap, t => string.Equals(t.FilePath, last, StringComparison.OrdinalIgnoreCase));
            if (matchedTrack is not null)
                owningPlaylist = preferredPlaylist;
        }

        if (matchedTrack is null)
        {
            foreach (var pl in PlaylistService.Playlists)
            {
                var snap = pl.GetTracksSnapshot();
                var hit = Array.Find(snap, t => string.Equals(t.FilePath, last, StringComparison.OrdinalIgnoreCase));
                if (hit is not null)
                {
                    owningPlaylist = pl;
                    matchedTrack = hit;
                    break;
                }
            }
        }

        TrackItem resolved = matchedTrack ?? CurrentTrack ?? TrackItem.FromFilePath(last);
        resolved.EnsureFileSizeCached();

        if (owningPlaylist is not null)
        {
            var queueItems = owningPlaylist.GetTracksSnapshot();
            lock (ShuffleHistoryLock)
            {
                _queue = [.. queueItems];
                _queueIndex = _queue.FindIndex(t => string.Equals(t.FilePath, resolved.FilePath, StringComparison.OrdinalIgnoreCase));
                if (_queueIndex < 0)
                {
                    _queue.Insert(0, resolved);
                    _queueIndex = 0;
                }
                if (_shuffleHistory.Count == 0 || !string.Equals(_activeQueuePlaylistId, owningPlaylist.Id, StringComparison.Ordinal))
                    ResetShuffleSessionLocked(owningPlaylist.Id, resolved);
            }
        }
        else if (_queue.Count == 0 && preferredPlaylist is { TrackCount: > 0 })
        {
            var queueItems = preferredPlaylist.GetTracksSnapshot();
            lock (ShuffleHistoryLock)
            {
                _queue = [.. queueItems];
                _queueIndex = _queue.FindIndex(t => string.Equals(t.FilePath, resolved.FilePath, StringComparison.OrdinalIgnoreCase));
                _activeQueuePlaylistId = preferredPlaylist.Id;
            }
        }

        bool isFirstRestore = CurrentTrack is null || !string.Equals(CurrentTrack.FilePath, resolved.FilePath, StringComparison.OrdinalIgnoreCase);
        CurrentTrack = resolved;
        if (_activeStream is null)
        {
            double savedPos = Math.Max(0, Settings.LastTrackPositionSec.Value);
            _restoredPausedPosition = TimeSpan.FromSeconds(savedPos);
            _restoredPausedPath = resolved.FilePath;
        }

        NotifyStateChanged();

        if (isFirstRestore || resolved.DurationSeconds <= 0 || string.IsNullOrWhiteSpace(resolved.TrackGuid))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var probe = await ModernTrackMetadataProbe.ProbeAsync(resolved.FilePath).ConfigureAwait(false);
                    bool changed = false;
                    if (probe is not null)
                    {
                        if (probe.Duration.TotalSeconds > 0.1 && Math.Abs(resolved.DurationSeconds - probe.Duration.TotalSeconds) > 0.1)
                        {
                            resolved.DurationSeconds = probe.Duration.TotalSeconds;
                            changed = true;
                        }
                        if (!string.IsNullOrWhiteSpace(probe.Title) && string.IsNullOrWhiteSpace(resolved.Title))
                        {
                            resolved.Title = probe.Title;
                            changed = true;
                        }
                        if (!string.IsNullOrWhiteSpace(probe.Artist) && string.IsNullOrWhiteSpace(resolved.Artist))
                        {
                            resolved.Artist = probe.Artist;
                            changed = true;
                        }
                        if (!string.IsNullOrWhiteSpace(probe.Album) && string.IsNullOrWhiteSpace(resolved.Album))
                        {
                            resolved.Album = probe.Album;
                            changed = true;
                        }
                        int parsedTrackNum = ParseTrackNumberFromTag(probe.TrackAndDisc);
                        if (parsedTrackNum > 0 && resolved.TrackNumber != parsedTrackNum)
                        {
                            resolved.TrackNumber = parsedTrackNum;
                            changed = true;
                        }
                        if (probe.Year > 0 && resolved.Year != (int)probe.Year)
                        {
                            resolved.Year = (int)probe.Year;
                            changed = true;
                        }
                        if (probe.BitrateKbps > 0 && resolved.BitrateKbps != probe.BitrateKbps)
                        {
                            resolved.BitrateKbps = probe.BitrateKbps;
                            changed = true;
                        }
                    }

                    string? indexedGuid = TrackIdentityService.TryGetIndexedGuid(resolved.FilePath);
                    if (string.IsNullOrWhiteSpace(indexedGuid) && Settings.AutoStampGuid.Value)
                        indexedGuid = TrackIdentityService.EnsureTrackGuid(resolved, writeCommentTag: false);
                    if (!string.IsNullOrWhiteSpace(indexedGuid) && !string.Equals(resolved.TrackGuid, indexedGuid, StringComparison.OrdinalIgnoreCase))
                    {
                        resolved.TrackGuid = indexedGuid;
                        changed = true;
                    }

                    // Warm cover art cache off the UI thread so album backdrop & inspector show art immediately
                    var loadedArt = await TrackArtService.LoadArtAsync(resolved.FilePath).ConfigureAwait(false);
                    if (loadedArt is not null && string.Equals(CurrentTrack?.FilePath, resolved.FilePath, StringComparison.OrdinalIgnoreCase))
                    {
                        ActiveArt = loadedArt;
                        changed = true;
                    }

                    if (changed)
                    {
                        resolved.RebuildSearchKey();
                        Events.MainEvents.NotifyTrackIdentityUpdated(resolved.FilePath);
                    }
                    NotifyStateChanged();
                }
                catch (Exception ex)
                {
                    Log($"Background startup track probe failed; file='{resolved.FileName}'; error={ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
                }
            });
        }
    }

    /// <summary>Extracts the leading integer track number from tag formats like <c>03/12</c> or <c>7</c>.</summary>
    /// <param name="trackAndDisc">Raw tag string.</param>
    public static int ParseTrackNumberFromTag(string? trackAndDisc)
    {
        if (string.IsNullOrWhiteSpace(trackAndDisc))
            return 0;
        int i = 0;
        while (i < trackAndDisc.Length && !char.IsDigit(trackAndDisc[i]))
            i++;
        int start = i;
        while (i < trackAndDisc.Length && char.IsDigit(trackAndDisc[i]))
            i++;
        return i > start && int.TryParse(trackAndDisc[start..i], out int val) && val > 0 ? val : 0;
    }
}
