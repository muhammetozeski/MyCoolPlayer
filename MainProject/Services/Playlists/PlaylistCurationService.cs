using System.Diagnostics;
using System.Text;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Localization;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Identity;

namespace MyCoolPlayer.MainProject.Services.Playlists;

/// <summary>
/// Provides smart playlist generation, cross-playlist set/curation operations, folder discovery scanners,
/// batch GUID auditing, and move-proof GUID repair workflows backed by <see cref="PlaylistService"/> state and locks.
/// </summary>
public static class PlaylistCurationService
{
    const bool IsLogEnabled = true;

    /// <summary>Creates a smart curation playlist matching <paramref name="kind"/> across the entire collection.</summary>
    /// <param name="kind">Smart rule identifier (for example <c>top-rated</c>, <c>keygen</c>, <c>all-missing</c>).</param>
    /// <returns>The created playlist, or <see langword="null"/> when no tracks match.</returns>
    public static PlaylistDocument? CreateSmartPlaylist(string kind)
    {
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> plCount = new(StringComparer.OrdinalIgnoreCase);
            List<TrackItem> allUnique = [];

            foreach (var pl in PlaylistService.Playlists)
            {
                HashSet<string> seenInThisPl = new(StringComparer.OrdinalIgnoreCase);
                var tracks = pl.GetTracksSnapshot();
                for (int i = 0; i < tracks.Length; i++)
                {
                    var t = tracks[i];
                    string key = !string.IsNullOrWhiteSpace(t.TrackGuid) ? t.TrackGuid : t.FilePath;
                    if (seenInThisPl.Add(key))
                        plCount[key] = plCount.TryGetValue(key, out int c) ? c + 1 : 1;
                    if (seen.Add(key))
                        allUnique.Add(t);
                }
            }

            (string Name, List<TrackItem> Tracks) picked = kind switch
            {
                "top-rated" => (Strings.SmartTopRatedName, allUnique.Where(static t => t.Rating >= 4).OrderByDescending(static t => t.Rating).ThenBy(static t => t.DisplayTitle).ToList()),
                "keygen" => (Strings.SmartKeygenName, allUnique.Where(static t => t.Category == AudioFormatCategory.Keygen).OrderBy(static t => t.DisplayTitle).ToList()),
                "retro" => (Strings.SmartRetroName, allUnique.Where(static t => t.Category is AudioFormatCategory.Keygen or AudioFormatCategory.Console or AudioFormatCategory.Exotic or AudioFormatCategory.Telecom).OrderBy(static t => t.Category).ThenBy(static t => t.DisplayTitle).ToList()),
                "most-played" => (Strings.SmartMostPlayedName, allUnique.Where(static t => t.PlayCount > 0).OrderByDescending(static t => t.PlayCount).Take(50).ToList()),
                "unplayed" => (Strings.SmartUnplayedName, allUnique.Where(static t => t.PlayCount == 0 && !t.IsMissing).OrderBy(static t => t.DisplayTitle).ToList()),
                "unrated" => (Strings.SmartUnratedName, allUnique.Where(static t => t.Rating == 0 && !t.IsMissing).OrderBy(static t => t.DisplayTitle).ToList()),
                "bookmarked" => (Strings.SmartBookmarkedName, allUnique.Where(static t => t.Bookmarks.Count > 0 && !t.IsMissing).OrderByDescending(static t => t.Bookmarks.Count).ThenBy(static t => t.DisplayTitle).ToList()),
                "noted" => (Strings.SmartNotedName, allUnique.Where(static t => !string.IsNullOrWhiteSpace(t.Note) && !t.IsMissing).OrderBy(static t => t.DisplayTitle).ToList()),
                "gained" => (Strings.SmartGainedName, allUnique.Where(static t => MathF.Abs(t.GainDb) >= 0.1f && !t.IsMissing).OrderByDescending(static t => MathF.Abs(t.GainDb)).ToList()),
                "long" => (Strings.SmartLongName, allUnique.Where(static t => t.DurationSeconds >= 240 && !t.IsMissing).OrderByDescending(static t => t.DurationSeconds).ToList()),
                "short" => (Strings.SmartShortName, allUnique.Where(static t => t.DurationSeconds > 0 && t.DurationSeconds < 120 && !t.IsMissing).OrderBy(static t => t.DurationSeconds).ToList()),
                "lossless" => (Strings.SmartLosslessName, allUnique.Where(static t => t.Category == AudioFormatCategory.Lossless && !t.IsMissing).OrderBy(static t => t.DisplayTitle).ToList()),
                "recent-files" => (Strings.SmartRecentFilesName, allUnique.Where(static t => !t.IsMissing && PlaylistService.GetTrackLastWriteTicks(t) > 0).OrderByDescending(PlaylistService.GetTrackLastWriteTicks).Take(30).ToList()),
                "no-artist" => (Strings.SmartNoArtistName, allUnique.Where(static t => string.IsNullOrWhiteSpace(t.Artist) && !t.IsMissing).OrderBy(static t => t.DisplayTitle).ToList()),
                "all-missing" => (Strings.SmartAllMissingName, allUnique.Where(static t => t.IsMissing).OrderBy(static t => t.DisplayTitle).ToList()),
                "unique-only" => (Strings.SmartUniqueOnlyName, allUnique.Where(t => !t.IsMissing && plCount.GetValueOrDefault(!string.IsNullOrWhiteSpace(t.TrackGuid) ? t.TrackGuid : t.FilePath) == 1).OrderBy(static t => t.DisplayTitle).ToList()),
                "high-gain" => (Strings.SmartHighGainName, allUnique.Where(static t => MathF.Abs(t.GainDb) >= 3.0f && !t.IsMissing).OrderByDescending(static t => MathF.Abs(t.GainDb)).ToList()),
                "console-chip" => (Strings.SmartConsoleChipName, allUnique.Where(static t => t.Category == AudioFormatCategory.Console && !t.IsMissing).OrderBy(static t => t.DisplayTitle).ToList()),
                _ => (Strings.SmartDefaultName, [])
            };

            if (picked.Tracks.Count == 0)
                return null;
            return PlaylistService.CreatePlaylistFromTracks(picked.Name, picked.Tracks);
        }
        finally
        {
            sw.Stop();
            Log($"CreateSmartPlaylist finished; kind={kind}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Asynchronously builds a smart curation playlist off the UI thread.</summary>
    /// <param name="kind">Smart rule identifier.</param>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>The created playlist, or <see langword="null"/> when empty.</returns>
    public static Task<PlaylistDocument?> CreateSmartPlaylistAsync(string kind, CancellationToken ct = default) =>
        Task.Run(() => CreateSmartPlaylist(kind), ct);

    /// <summary>Creates a new non-destructive playlist containing up to <paramref name="maxCount"/> cryptographically shuffled tracks from <paramref name="source"/>.</summary>
    /// <param name="source">Source playlist.</param>
    /// <param name="maxCount">Maximum number of sampled tracks.</param>
    /// <returns>Created playlist, or <see langword="null"/> if <paramref name="source"/> is empty.</returns>
    public static PlaylistDocument? CreateRandomSamplePlaylist(PlaylistDocument source, int maxCount = 15)
    {
        var snap = source.GetTracksSnapshot();
        var pool = snap.Where(static t => !t.IsMissing).ToList();
        if (pool.Count == 0)
            pool = [.. snap];
        if (pool.Count == 0)
            return null;
        var shuffled = PlaylistService.ShuffleArray(pool);
        int take = Math.Min(Math.Max(1, maxCount), shuffled.Count);
        return PlaylistService.CreatePlaylistFromTracks(string.Format(Strings.RandomSampleNameFormat, source.Name, take), shuffled.Take(take));
    }

    /// <summary>Splits <paramref name="source"/> non-destructively into per-category playlists.</summary>
    /// <param name="source">Source playlist.</param>
    /// <returns>List of created category playlists, or empty when fewer than two categories exist.</returns>
    public static List<PlaylistDocument> SplitPlaylistByCategory(PlaylistDocument source)
    {
        var groups = source.GetTracksSnapshot().GroupBy(static t => t.Category).Where(static g => g.Any()).ToList();
        if (groups.Count < 2)
            return [];
        List<PlaylistDocument> created = [];
        foreach (var grp in groups.OrderByDescending(static g => g.Count()))
        {
            string catName = FormatCatalog.GetCategoryDisplayName(grp.Key);
            created.Add(PlaylistService.CreatePlaylistFromTracks($"{source.Name} · {catName}", grp.ToList()));
        }
        return created;
    }

    /// <summary>Splits <paramref name="source"/> non-destructively into up to 12 per-folder playlists.</summary>
    /// <param name="source">Source playlist.</param>
    /// <returns>List of created folder playlists, or empty when fewer than two folders exist.</returns>
    public static List<PlaylistDocument> SplitPlaylistByFolder(PlaylistDocument source)
    {
        var groups = source.GetTracksSnapshot()
            .Where(static t => !string.IsNullOrWhiteSpace(t.FolderName))
            .GroupBy(static t => t.FolderName, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(static g => g.Count())
            .Take(12)
            .ToList();
        if (groups.Count < 2)
            return [];
        List<PlaylistDocument> created = [];
        foreach (var grp in groups)
            created.Add(PlaylistService.CreatePlaylistFromTracks($"{source.Name} · {grp.Key}", grp.ToList()));
        return created;
    }

    /// <summary>Splits a large playlist into sequential non-destructive chunks of <paramref name="chunkSize"/> tracks.</summary>
    /// <param name="source">Source playlist.</param>
    /// <param name="chunkSize">Maximum tracks per chunk (minimum 2).</param>
    /// <returns>List of created chunk playlists, or empty when splitting is unnecessary.</returns>
    public static List<PlaylistDocument> SplitPlaylistIntoChunks(PlaylistDocument source, int chunkSize = 50)
    {
        var snap = source.GetTracksSnapshot();
        if (chunkSize < 2 || snap.Length <= chunkSize)
            return [];
        List<PlaylistDocument> created = [];
        int partNo = 1;
        for (int i = 0; i < snap.Length; i += chunkSize)
        {
            var slice = snap.Skip(i).Take(chunkSize).ToList();
            created.Add(PlaylistService.CreatePlaylistFromTracks(string.Format(Strings.ChunkPartNameFormat, source.Name, partNo++), slice));
        }
        return created;
    }

    /// <summary>
    /// Scans all unique folders represented in <paramref name="playlist"/> on a background thread and streams any newly discovered
    /// supported audio files into that playlist at ~35 FPS.
    /// </summary>
    /// <param name="playlist">Target playlist to refresh.</param>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>Counts of scanned folders and newly added tracks.</returns>
    public static async Task<(int FoldersScanned, int AddedCount)> ScanNewFilesInPlaylistFoldersAsync(
        PlaylistDocument playlist,
        CancellationToken ct = default)
    {
        Stopwatch sw = Stopwatch.StartNew();
        int foldersScanned = 0;
        int addedCount = 0;
        string opLabel = Strings.BulkOpFolderScan;
        var scope = PlaylistService.BeginBulkOperationScope("folder-scan", opLabel, 0, ct);
        CancellationToken linkedCt = scope.Token;

        try
        {
            return await Task.Run(() =>
            {
                var snap = playlist.GetTracksSnapshot();
                HashSet<string> candidateDirs = new(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < snap.Length; i++)
                {
                    string? d = Path.GetDirectoryName(snap[i].FilePath);
                    if (!string.IsNullOrWhiteSpace(d))
                        candidateDirs.Add(d);
                }

                List<string> existingDirs = candidateDirs.Where(Directory.Exists).ToList();
                foldersScanned = existingDirs.Count;
                if (foldersScanned == 0)
                    return (0, 0);

                PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "folder-scan", opLabel, 0, foldersScanned, 0));

                List<TrackItem> batch = new(PlaylistService.StreamingMaxBatchSize);
                List<TrackItem> addedOut = new(PlaylistService.StreamingMaxBatchSize);
                Stopwatch flushSw = Stopwatch.StartNew();
                bool undoPushed = false;
                int dirIndex = 0;

                void FlushDiscovered()
                {
                    if (batch.Count == 0)
                        return;
                    if (!undoPushed)
                    {
                        PlaylistService.PushUndo(playlist, string.Format(Strings.UndoScanFoldersFormat, playlist.Name));
                        undoPushed = true;
                    }
                    addedOut.Clear();
                    int n = playlist.AddTrackRange(batch, preventDuplicates: true, addedOut);
                    batch.Clear();
                    if (n > 0)
                    {
                        addedCount += n;
                        PlaylistService.SchedulePlaylistSave(playlist);
                        PlaylistService.EnqueueGuidStampRange(playlist, addedOut);
                        PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "folder-scan", opLabel, dirIndex, foldersScanned, addedCount));
                        PlaylistService.NotifyChanged();
                    }
                    flushSw.Restart();
                }

                foreach (string dir in existingDirs)
                {
                    if (linkedCt.IsCancellationRequested)
                        break;
                    dirIndex++;
                    PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "folder-scan", opLabel, dirIndex, foldersScanned, addedCount));
                    try
                    {
                        foreach (FileInfo fi in new DirectoryInfo(dir).EnumerateFiles())
                        {
                            if (linkedCt.IsCancellationRequested)
                                break;
                            if (!FormatCatalog.IsSupportedAudioFile(fi.Name))
                                continue;

                            string fullPath = fi.FullName;
                            string? g = TrackIdentityService.TryGetIndexedGuid(fullPath) ?? TrackIdentityService.ReadGuid(fullPath);
                            if (playlist.ContainsPathOrGuid(fullPath, g))
                                continue;

                            var item = TrackItem.FromFilePath(fullPath, Math.Max(0L, fi.Length));
                            item.TrackGuid = g;
                            item.IsMissing = false;
                            batch.Add(item);

                            if (addedCount == 0 || flushSw.ElapsedMilliseconds >= PlaylistService.StreamingFlushIntervalMs || batch.Count >= PlaylistService.StreamingMaxBatchSize)
                                FlushDiscovered();
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"Folder scan skipped; dir={dir}; error={ex.Message}", isRun: IsLogEnabled);
                    }
                }

                FlushDiscovered();
                return (foldersScanned, addedCount);
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            PlaylistService.EndBulkOperationScope(scope, "folder-scan", opLabel, foldersScanned, foldersScanned, addedCount);
            sw.Stop();
            Log($"ScanNewFilesInPlaylistFolders finished; playlist={playlist.Name}; folders={foldersScanned}; added={addedCount}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>
    /// Scans a user-chosen folder off the UI thread and collects audio files absent from every playlist
    /// (checked by full path and move-proof GUID), creating a new curation playlist for them.
    /// </summary>
    /// <param name="folderPath">Root directory to scan recursively.</param>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>Scan summary including any newly created playlist.</returns>
    public static async Task<PlaylistService.UncategorizedScanResult> FindUncategorizedTracksInFolderAsync(string folderPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return new PlaylistService.UncategorizedScanResult(0, 0, null);

        Stopwatch sw = Stopwatch.StartNew();
        int scanned = 0;
        int foundCount = 0;
        PlaylistDocument? created = null;
        string opLabel = Strings.BulkOpUncategorizedScan;
        var scope = PlaylistService.BeginBulkOperationScope("uncategorized-scan", opLabel, 0, ct);
        CancellationToken linkedCt = scope.Token;

        try
        {
            await Task.Run(() =>
            {
                if (!Directory.Exists(folderPath))
                    return;

                var playlists = PlaylistService.Playlists;
                List<TrackItem> pending = new(PlaylistService.StreamingMaxBatchSize);
                List<TrackItem> addedOut = new(PlaylistService.StreamingMaxBatchSize);
                HashSet<string> batchPaths = new(StringComparer.OrdinalIgnoreCase);
                HashSet<string> batchGuids = new(StringComparer.OrdinalIgnoreCase);
                Stopwatch flushSw = Stopwatch.StartNew();
                string folderTitle = Path.GetFileName(folderPath.TrimEnd('\\', '/'));
                string plName = string.IsNullOrWhiteSpace(folderTitle)
                    ? Strings.UncategorizedPlaylistName
                    : string.Format(Strings.UncategorizedFolderPlaylistFormat, folderTitle);

                void FlushUncategorized()
                {
                    if (pending.Count == 0)
                        return;
                    if (created is null)
                    {
                        created = PlaylistService.CreatePlaylist(plName);
                        PlaylistService.SetActivePlaylist(created);
                    }
                    addedOut.Clear();
                    int added = created.AddTrackRange(pending, preventDuplicates: true, addedOut);
                    pending.Clear();
                    if (added > 0)
                    {
                        foundCount += added;
                        PlaylistService.SchedulePlaylistSave(created);
                        PlaylistService.EnqueueGuidStampRange(created, addedOut);
                        PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "uncategorized-scan", opLabel, scanned, 0, foundCount));
                        PlaylistService.NotifyChanged();
                    }
                    flushSw.Restart();
                }

                var opts = new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.System
                };

                foreach (FileInfo fi in new DirectoryInfo(folderPath).EnumerateFiles("*", opts))
                {
                    if (linkedCt.IsCancellationRequested)
                        break;
                    if (!FormatCatalog.IsSupportedAudioFile(fi.Name))
                        continue;

                    scanned++;
                    string fullPath = fi.FullName;
                    if (!batchPaths.Add(fullPath))
                        continue;

                    string? existingGuid = TrackIdentityService.TryGetIndexedGuid(fullPath) ?? TrackIdentityService.ReadGuid(fullPath);
                    bool knownInAny = false;
                    for (int pi = 0; pi < playlists.Count; pi++)
                    {
                        if (playlists[pi].ContainsPathOrGuid(fullPath, existingGuid))
                        {
                            knownInAny = true;
                            break;
                        }
                    }
                    if (knownInAny)
                    {
                        if (flushSw.ElapsedMilliseconds >= PlaylistService.StreamingFlushIntervalMs)
                        {
                            PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "uncategorized-scan", opLabel, scanned, 0, foundCount));
                            flushSw.Restart();
                        }
                        continue;
                    }
                    if (!string.IsNullOrWhiteSpace(existingGuid) && !batchGuids.Add(existingGuid))
                        continue;

                    var item = TrackItem.FromFilePath(fullPath, Math.Max(0L, fi.Length));
                    item.TrackGuid = existingGuid;
                    item.IsMissing = false;
                    pending.Add(item);

                    if (created is null || flushSw.ElapsedMilliseconds >= PlaylistService.StreamingFlushIntervalMs || pending.Count >= PlaylistService.StreamingMaxBatchSize)
                        FlushUncategorized();
                }

                FlushUncategorized();
            }, CancellationToken.None).ConfigureAwait(false);

            return new PlaylistService.UncategorizedScanResult(scanned, foundCount, created);
        }
        finally
        {
            PlaylistService.EndBulkOperationScope(scope, "uncategorized-scan", opLabel, scanned, scanned, foundCount);
            sw.Stop();
            Log($"FindUncategorizedTracksInFolder finished; folder={folderPath}; scanned={scanned}; uncategorized={foundCount}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Stamps and verifies move-proof GUIDs across every track in every playlist off the UI thread.</summary>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>Audit counts for checked, newly stamped, existing, and missing tracks.</returns>
    public static async Task<PlaylistService.BatchGuidAuditResult> BatchStampAllPlaylistsAsync(CancellationToken ct = default)
    {
        Stopwatch sw = Stopwatch.StartNew();
        var playlists = PlaylistService.Playlists;
        int expectedTotal = playlists.Sum(static p => p.TrackCount);
        string opLabel = "GUID";
        var scope = PlaylistService.BeginBulkOperationScope("guid-stamp", opLabel, expectedTotal, ct);
        CancellationToken linkedCt = scope.Token;
        int total = 0, newly = 0, already = 0, missing = 0;

        try
        {
            return await Task.Run(() =>
            {
                Stopwatch flushSw = Stopwatch.StartNew();
                HashSet<string> processedPaths = new(StringComparer.OrdinalIgnoreCase);
                for (int pi = 0; pi < playlists.Count; pi++)
                {
                    if (linkedCt.IsCancellationRequested)
                        break;

                    var pl = playlists[pi];
                    var tracks = pl.GetTracksSnapshot();
                    bool dirty = false;

                    for (int ti = 0; ti < tracks.Length; ti++)
                    {
                        if (linkedCt.IsCancellationRequested)
                            break;

                        var t = tracks[ti];
                        total++;
                        bool itemDirty = false;
                        if (!File.Exists(t.FilePath))
                        {
                            if (pl.UpdateTrackMissingState(t, isMissing: true))
                            {
                                dirty = true;
                                itemDirty = true;
                            }
                            missing++;
                        }
                        else
                        {
                            if (t.IsMissing)
                            {
                                pl.UpdateTrackMissingState(t, isMissing: false);
                                dirty = true;
                                itemDirty = true;
                            }

                            bool hadGuid = !string.IsNullOrWhiteSpace(t.TrackGuid);
                            bool isPlayingNow = string.Equals(AudioEngine.CurrentTrack?.FilePath, t.FilePath, StringComparison.OrdinalIgnoreCase);
                            if (processedPaths.Add(t.FilePath))
                            {
                                string? g = TrackIdentityService.EnsureTrackGuid(t, writeCommentTag: !isPlayingNow, notifyUi: false);
                                if (!string.IsNullOrWhiteSpace(g))
                                {
                                    pl.RegisterStampedGuid(t, g);
                                    if (!hadGuid) { newly++; dirty = true; itemDirty = true; }
                                    else already++;
                                }
                            }
                            else
                            {
                                string? g = TrackIdentityService.TryGetIndexedGuid(t.FilePath) ?? TrackIdentityService.ReadGuid(t.FilePath);
                                if (!string.IsNullOrWhiteSpace(g) && string.IsNullOrWhiteSpace(t.TrackGuid))
                                {
                                    pl.RegisterStampedGuid(t, g);
                                    newly++;
                                    dirty = true;
                                    itemDirty = true;
                                }
                                else if (hadGuid)
                                {
                                    already++;
                                }
                            }
                        }

                        if ((itemDirty && newly == 1) || flushSw.ElapsedMilliseconds >= PlaylistService.StreamingFlushIntervalMs)
                        {
                            if (dirty)
                                pl.TouchRevision();
                            PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "guid-stamp", opLabel, total, expectedTotal, newly));
                            if (dirty)
                                PlaylistService.NotifyChanged();
                            flushSw.Restart();
                        }
                    }

                    if (dirty)
                    {
                        pl.TouchRevision();
                        PlaylistService.SchedulePlaylistSave(pl);
                    }
                }

                if (newly > 0 || missing > 0)
                    PlaylistService.NotifyChanged();
                return new PlaylistService.BatchGuidAuditResult(total, newly, already, missing);
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            PlaylistService.EndBulkOperationScope(scope, "guid-stamp", opLabel, total, expectedTotal, newly);
            sw.Stop();
            Log($"BatchStampAllPlaylists finished; total={total}; newly={newly}; already={already}; missing={missing}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Creates a new playlist containing only existing (non-missing) tracks without altering the original.</summary>
    /// <param name="source">Source playlist.</param>
    /// <returns>Created playlist, or <see langword="null"/> when no files exist.</returns>
    public static PlaylistDocument? CloneExistingTracksOnly(PlaylistDocument source)
    {
        var existing = source.GetTracksSnapshot()
            .Where(static t => !t.IsMissing && File.Exists(t.FilePath))
            .ToList();
        if (existing.Count == 0)
            return null;
        var copy = PlaylistService.CreatePlaylist(PlaylistService.EnsureUniquePlaylistName(string.Format(Strings.CloneExistingPlaylistFormat, source.Name)));
        copy.ReplaceTracks([.. existing.Select(static t => PlaylistService.CloneTrackItem(t, forceMissing: false))]);
        PlaylistService.SchedulePlaylistSave(copy);
        PlaylistService.NotifyChanged();
        return copy;
    }

    /// <summary>Merges all playlists into a single deduplicated master playlist without altering existing lists.</summary>
    /// <returns>Created master playlist, or <see langword="null"/> when empty.</returns>
    public static PlaylistDocument? MergeAllPlaylistsIntoMaster()
    {
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            List<TrackItem> all = [];
            foreach (var pl in PlaylistService.Playlists)
            {
                var snap = pl.GetTracksSnapshot();
                for (int i = 0; i < snap.Length; i++)
                {
                    var t = snap[i];
                    string key = !string.IsNullOrWhiteSpace(t.TrackGuid) ? t.TrackGuid : t.FilePath;
                    if (seen.Add(key))
                        all.Add(t);
                }
            }
            if (all.Count == 0)
                return null;
            return PlaylistService.CreatePlaylistFromTracks(Strings.MasterCollectionPlaylistName, all);
        }
        finally
        {
            sw.Stop();
            Log($"MergeAllPlaylistsIntoMaster finished; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Asynchronously merges all playlists into a deduplicated master playlist off the UI thread.</summary>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>Created master playlist, or <see langword="null"/> when empty.</returns>
    public static Task<PlaylistDocument?> MergeAllPlaylistsIntoMasterAsync(CancellationToken ct = default) =>
        Task.Run(MergeAllPlaylistsIntoMaster, ct);

    /// <summary>Creates a new playlist containing tracks that exist ONLY in <paramref name="source"/> and in no other playlist.</summary>
    /// <param name="source">Source playlist.</param>
    /// <returns>Created playlist, or <see langword="null"/> when no exclusive tracks exist.</returns>
    public static PlaylistDocument? CreateExclusiveTracksPlaylist(PlaylistDocument source)
    {
        var playlists = PlaylistService.Playlists;
        var sourceTracks = source.GetTracksSnapshot();
        if (sourceTracks.Length == 0 || playlists.Count < 2)
            return null;

        List<TrackItem> exclusive = [];
        for (int i = 0; i < sourceTracks.Length; i++)
        {
            var t = sourceTracks[i];
            bool existsElsewhere = false;
            for (int pi = 0; pi < playlists.Count; pi++)
            {
                var other = playlists[pi];
                if (ReferenceEquals(other, source))
                    continue;
                if (other.ContainsTrack(t))
                {
                    existsElsewhere = true;
                    break;
                }
            }
            if (!existsElsewhere)
                exclusive.Add(t);
        }

        if (exclusive.Count == 0)
            return null;
        return PlaylistService.CreatePlaylistFromTracks(string.Format(Strings.ExclusivePlaylistFormat, source.Name), exclusive);
    }

    /// <summary>Creates a new non-destructive playlist containing tracks in <paramref name="source"/> that are NOT in <paramref name="exclude"/>.</summary>
    /// <param name="source">Source playlist.</param>
    /// <param name="exclude">Playlist whose tracks are excluded.</param>
    /// <returns>Created difference playlist, or <see langword="null"/> when empty.</returns>
    public static PlaylistDocument? DifferencePlaylists(PlaylistDocument source, PlaylistDocument exclude)
    {
        if (ReferenceEquals(source, exclude) || source.TrackCount == 0)
            return null;

        var diff = source.GetTracksSnapshot().Where(t => !exclude.ContainsTrack(t)).ToList();
        if (diff.Count == 0)
            return null;
        return PlaylistService.CreatePlaylistFromTracks(string.Format(Strings.DifferencePlaylistFormat, source.Name, exclude.Name), diff);
    }

    /// <summary>Finds tracks inside <paramref name="source"/> that likely represent the same song across different folders or formats.</summary>
    /// <param name="source">Source playlist.</param>
    /// <returns>Created review playlist, or <see langword="null"/> when no probable duplicates exist.</returns>
    public static PlaylistDocument? CreateProbableDuplicatesPlaylist(PlaylistDocument source)
    {
        static string NormalizeKey(TrackItem t)
        {
            string raw = t.DisplayTitle.ToLowerInvariant();
            var sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                if (char.IsLetterOrDigit(c))
                    sb.Append(c);
            }
            return sb.ToString();
        }

        var groups = source.GetTracksSnapshot()
            .GroupBy(NormalizeKey, StringComparer.Ordinal)
            .Where(static g => g.Key.Length >= 3 && g.Count() > 1)
            .SelectMany(static g => g)
            .ToList();

        if (groups.Count == 0)
            return null;
        return PlaylistService.CreatePlaylistFromTracks(string.Format(Strings.ProbableDuplicatesPlaylistFormat, source.Name), groups);
    }

    /// <summary>Finds tracks appearing in 2 or more playlists (by path or GUID) and gathers them into a non-destructive review list.</summary>
    /// <returns>Created review playlist, or <see langword="null"/> when no shared tracks exist.</returns>
    public static PlaylistDocument? CreateCrossPlaylistDuplicatesPlaylist()
    {
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            Dictionary<string, (TrackItem Sample, HashSet<string> PlaylistIds)> map = new(StringComparer.OrdinalIgnoreCase);
            foreach (var pl in PlaylistService.Playlists)
            {
                var snap = pl.GetTracksSnapshot();
                for (int i = 0; i < snap.Length; i++)
                {
                    var t = snap[i];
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
                .Where(static v => v.PlaylistIds.Count >= 2)
                .OrderByDescending(static v => v.PlaylistIds.Count)
                .Select(static v => v.Sample)
                .ToList();

            if (shared.Count == 0)
                return null;
            return PlaylistService.CreatePlaylistFromTracks(Strings.CrossPlaylistDuplicatesName, shared);
        }
        finally
        {
            sw.Stop();
            Log($"CreateCrossPlaylistDuplicatesPlaylist finished; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Asynchronously gathers cross-playlist duplicates off the UI thread.</summary>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>Created review playlist, or <see langword="null"/> when none exist.</returns>
    public static Task<PlaylistDocument?> CreateCrossPlaylistDuplicatesPlaylistAsync(CancellationToken ct = default) =>
        Task.Run(CreateCrossPlaylistDuplicatesPlaylist, ct);

    /// <summary>Repairs missing tracks inside <paramref name="playlist"/> off the UI thread using GUID lookup across known search folders.</summary>
    /// <param name="playlist">Playlist to repair.</param>
    /// <param name="searchRoots">Candidate directories searched for relocated files.</param>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>Repair summary report.</returns>
    public static Task<PlaylistRepairReport> RepairPlaylistAsync(
        PlaylistDocument playlist,
        IEnumerable<string> searchRoots,
        CancellationToken ct = default) =>
        RepairPlaylistCoreAsync(playlist, searchRoots, manageBulkScope: true, sharedProcessed: null, sharedTotal: 0, sharedRepaired: null, ct);

    static async Task<PlaylistRepairReport> RepairPlaylistCoreAsync(
        PlaylistDocument playlist,
        IEnumerable<string> searchRoots,
        bool manageBulkScope,
        int[]? sharedProcessed,
        int sharedTotal,
        int[]? sharedRepaired,
        CancellationToken ct)
    {
        Stopwatch sw = Stopwatch.StartNew();
        string[] rawRoots = searchRoots is null ? [] : [.. searchRoots];
        var tracks = playlist.GetTracksSnapshot();
        string opLabel = Strings.BulkOpGuidRepair;
        string opKind = manageBulkScope ? "guid-repair" : "guid-repair-all";
        CancellationTokenSource? ownedScope = manageBulkScope ? PlaylistService.BeginBulkOperationScope(opKind, opLabel, tracks.Length, ct) : null;
        CancellationToken linkedCt = ownedScope?.Token ?? ct;
        int processed = 0;
        int missingBefore = 0;
        int repaired = 0;

        try
        {
            return await Task.Run(async () =>
            {
                Stopwatch flushSw = Stopwatch.StartNew();
                Dictionary<string, string> siblingByGuid = new(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, string> siblingByName = new(StringComparer.OrdinalIgnoreCase);
                foreach (var otherPl in PlaylistService.Playlists)
                {
                    if (ReferenceEquals(otherPl, playlist))
                        continue;
                    var otherTracks = otherPl.GetTracksSnapshot();
                    for (int oi = 0; oi < otherTracks.Length; oi++)
                    {
                        var ot = otherTracks[oi];
                        if (ot.IsMissing || !File.Exists(ot.FilePath))
                            continue;
                        if (!string.IsNullOrWhiteSpace(ot.TrackGuid))
                            siblingByGuid.TryAdd(ot.TrackGuid, ot.FilePath);
                        if (!string.IsNullOrWhiteSpace(ot.FileName))
                            siblingByName.TryAdd(ot.FileName, ot.FilePath);
                    }
                }

                for (int i = 0; i < tracks.Length; i++)
                {
                    if (linkedCt.IsCancellationRequested)
                        break;
                    processed = i + 1;
                    int reportProcessed = sharedProcessed is not null ? Interlocked.Increment(ref sharedProcessed[0]) : processed;
                    int reportTotal = sharedTotal > 0 ? sharedTotal : tracks.Length;
                    int reportRepaired = sharedRepaired is not null ? Volatile.Read(ref sharedRepaired[0]) : repaired;

                    var track = tracks[i];
                    if (File.Exists(track.FilePath))
                    {
                        bool cleared = playlist.UpdateTrackMissingState(track, isMissing: false);
                        if (cleared || flushSw.ElapsedMilliseconds >= PlaylistService.StreamingFlushIntervalMs)
                        {
                            PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, opKind, opLabel, reportProcessed, reportTotal, reportRepaired));
                            if (cleared) PlaylistService.NotifyChanged();
                            flushSw.Restart();
                        }
                        continue;
                    }

                    playlist.UpdateTrackMissingState(track, isMissing: true);
                    missingBefore++;

                    string? located = null;
                    if (!string.IsNullOrWhiteSpace(track.TrackGuid) && siblingByGuid.TryGetValue(track.TrackGuid, out string? byG) && File.Exists(byG))
                        located = byG;
                    else if (!string.IsNullOrWhiteSpace(track.FileName) && siblingByName.TryGetValue(track.FileName, out string? byN) && File.Exists(byN))
                        located = byN;

                    located ??= await TrackIdentityService.LocateMovedTrackAsync(track.TrackGuid, track.FilePath, rawRoots, linkedCt).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(located) && File.Exists(located))
                    {
                        playlist.NotifyTrackRelocated(track, located);
                        Events.MainEvents.NotifyTrackIdentityUpdated(located);
                        repaired++;
                        int totalRepairedNow = sharedRepaired is not null ? Interlocked.Increment(ref sharedRepaired[0]) : repaired;
                        PlaylistService.SchedulePlaylistSave(playlist);
                        PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, opKind, opLabel, reportProcessed, reportTotal, totalRepairedNow));
                        PlaylistService.NotifyChanged();
                        flushSw.Restart();
                    }
                    else if (flushSw.ElapsedMilliseconds >= PlaylistService.StreamingFlushIntervalMs)
                    {
                        PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, opKind, opLabel, reportProcessed, reportTotal, reportRepaired));
                        flushSw.Restart();
                    }
                }

                if (repaired > 0)
                    PlaylistService.SchedulePlaylistSave(playlist);

                PlaylistService.NotifyChanged();
                return new PlaylistRepairReport(tracks.Length, missingBefore, repaired, Math.Max(0, missingBefore - repaired));
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            if (ownedScope is not null)
                PlaylistService.EndBulkOperationScope(ownedScope, opKind, opLabel, processed, tracks.Length, repaired);
            sw.Stop();
            Log($"RepairPlaylist finished; playlist={playlist.Name}; checked={tracks.Length}; missingBefore={missingBefore}; repaired={repaired}; canceled={linkedCt.IsCancellationRequested}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Repairs missing tracks across all playlists off the UI thread under a single cancellable bulk scope.</summary>
    /// <param name="searchRoots">Candidate directories searched for relocated files.</param>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>Aggregate repair summary report.</returns>
    public static async Task<PlaylistRepairReport> RepairAllPlaylistsAsync(
        IEnumerable<string> searchRoots,
        CancellationToken ct = default)
    {
        Stopwatch sw = Stopwatch.StartNew();
        string[] rawRoots = searchRoots is null ? [] : [.. searchRoots];
        var playlists = PlaylistService.Playlists;
        int grandTotalTracks = 0;
        for (int i = 0; i < playlists.Count; i++)
            grandTotalTracks += playlists[i].TrackCount;

        string opLabel = Strings.BulkOpGuidRepair;
        var scope = PlaylistService.BeginBulkOperationScope("guid-repair-all", opLabel, grandTotalTracks, ct);
        CancellationToken linkedCt = scope.Token;
        int[] sharedProcessed = [0];
        int[] sharedRepaired = [0];
        int checkedTotal = 0, missingBefore = 0, repaired = 0, stillMissing = 0;

        try
        {
            for (int i = 0; i < playlists.Count; i++)
            {
                if (linkedCt.IsCancellationRequested)
                    break;
                var pl = playlists[i];
                var r = await RepairPlaylistCoreAsync(pl, rawRoots, manageBulkScope: false, sharedProcessed, grandTotalTracks, sharedRepaired, linkedCt).ConfigureAwait(false);
                checkedTotal += r.CheckedCount;
                missingBefore += r.MissingBefore;
                repaired += r.RepairedCount;
                stillMissing += r.StillMissingCount;
            }
            return new PlaylistRepairReport(checkedTotal, missingBefore, repaired, stillMissing);
        }
        finally
        {
            PlaylistService.EndBulkOperationScope(scope, "guid-repair-all", opLabel, sharedProcessed[0], grandTotalTracks, sharedRepaired[0]);
            sw.Stop();
            Log($"RepairAllPlaylists finished; checked={checkedTotal}; missingBefore={missingBefore}; repaired={repaired}; stillMissing={stillMissing}; canceled={linkedCt.IsCancellationRequested}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }
}
