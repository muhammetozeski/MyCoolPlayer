using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyCoolPlayer.MainProject.DataModels;

/// <summary>Represents a timestamped cue or bookmark stored inside a playlist track entry.</summary>
public sealed class TrackCueBookmark
{
    /// <summary>Gets or sets the cue offset in seconds from the start of the track.</summary>
    [JsonPropertyName("s")]
    public double Seconds { get; set; }

    /// <summary>Gets or sets the user-facing cue label.</summary>
    [JsonPropertyName("l")]
    public string Label { get; set; } = string.Empty;
}

/// <summary>Represents one portable, parse-safe JSONL track record inside a <c>.mcppl</c> playlist file.</summary>
public sealed class PlaylistEntry
{
    /// <summary>Gets or sets the normalized 32-hex move-proof track GUID.</summary>
    [JsonPropertyName("g")]
    public string? TrackGuid { get; set; }

    /// <summary>Gets or sets the primary file path recorded when saving the playlist.</summary>
    [JsonPropertyName("p")]
    public string Path { get; set; } = string.Empty;

    /// <summary>Gets or sets the portable path relative to the <c>.mcppl</c> file directory.</summary>
    [JsonPropertyName("r")]
    public string? RelativePath { get; set; }

    /// <summary>Gets or sets the track display title.</summary>
    [JsonPropertyName("t")]
    public string? Title { get; set; }

    /// <summary>Gets or sets the track artist or composer name.</summary>
    [JsonPropertyName("ar")]
    public string? Artist { get; set; }

    /// <summary>Gets or sets the embedded album title.</summary>
    [JsonPropertyName("al")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Album { get; set; }

    /// <summary>Gets or sets the embedded track number (e.g. album track or yt-dlp playlist index).</summary>
    [JsonPropertyName("tn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int TrackNumber { get; set; }

    /// <summary>Gets or sets the embedded release year.</summary>
    [JsonPropertyName("yr")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Year { get; set; }

    /// <summary>Gets or sets the probed audio bitrate in kbps.</summary>
    [JsonPropertyName("br")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int BitrateKbps { get; set; }

    /// <summary>Gets or sets the cached file size in bytes.</summary>
    [JsonPropertyName("sz")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long FileSizeBytes { get; set; }

    /// <summary>Gets or sets the cached duration in seconds.</summary>
    [JsonPropertyName("d")]
    public double DurationSeconds { get; set; }

    /// <summary>Gets or sets the cumulative playback count.</summary>
    [JsonPropertyName("pc")]
    public int PlayCount { get; set; }

    /// <summary>Gets or sets the 0..5 star rating.</summary>
    [JsonPropertyName("rt")]
    public int Rating { get; set; }

    /// <summary>Gets or sets the per-track loudness trim in decibels.</summary>
    [JsonPropertyName("gn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float GainDb { get; set; }

    /// <summary>Gets or sets optional user notes and <c>#tags</c>.</summary>
    [JsonPropertyName("nt")]
    public string? Note { get; set; }

    /// <summary>Gets or sets optional cue bookmarks saved for this track.</summary>
    [JsonPropertyName("bm")]
    public List<TrackCueBookmark>? Bookmarks { get; set; }

    /// <summary>Gets or sets the UTC Unix timestamp in seconds when the entry was serialized.</summary>
    [JsonPropertyName("added")]
    public long AddedUnixUtc { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>Gets or sets unknown JSON properties preserved for forward compatibility.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>
/// Represents an in-memory playlist backed by a portable <c>.mcppl</c> file with thread-safe <c>O(1)</c> path/GUID lookup sets,
/// cached immutable track snapshots, and monotonic revision tracking for zero-overhead UI memoization.
/// </summary>
public sealed class PlaylistDocument
{
    readonly HashSet<string> _pathSet = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _guidSet = new(StringComparer.OrdinalIgnoreCase);
    List<TrackItem> _tracks = [];
    TrackItem[]? _tracksSnapshot = [];
    int _missingCount;
    long _revision = 1;

    /// <summary>Gets the synchronization lock protecting <see cref="Tracks"/>, lookup sets, and snapshot generation.</summary>
    [JsonIgnore]
    public Lock SyncRoot { get; } = new();

    /// <summary>Gets or sets the stable unique identifier of the playlist.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>Gets or sets the user-visible playlist title.</summary>
    public string Name { get; set; } = "Yeni Playlist";

    /// <summary>Gets or sets the backing <c>.mcppl</c> file path on disk.</summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional 1..9 single-key assignment slot.</summary>
    public int? HotkeySlot { get; set; }

    /// <summary>Gets a value indicating whether this playlist exists strictly in memory and is never persisted to disk.</summary>
    [JsonIgnore]
    public bool IsEphemeral { get; init; }

    /// <summary>
    /// Gets or sets the backing track list. Replacing the list under <see cref="SyncRoot"/> automatically rebuilds
    /// the <c>O(1)</c> path/GUID sets, missing counter, immutable snapshot, and <see cref="Revision"/>.
    /// </summary>
    public List<TrackItem> Tracks
    {
        get => _tracks;
        set
        {
            lock (SyncRoot)
            {
                _tracks = value ?? [];
                RebuildLookupCore();
            }
        }
    }

    /// <summary>Gets the thread-safe track count from the current snapshot without enumerating <see cref="Tracks"/>.</summary>
    [JsonIgnore]
    public int TrackCount => GetTracksSnapshot().Length;

    /// <summary>Gets the cached count of tracks flagged as missing on disk in <c>O(1)</c> time.</summary>
    [JsonIgnore]
    public int MissingCount => Volatile.Read(ref _missingCount);

    /// <summary>Gets the monotonic revision incremented whenever playlist metadata, membership, order, or track fields change.</summary>
    [JsonIgnore]
    public long Revision => Interlocked.Read(ref _revision);

    /// <summary>Increments <see cref="Revision"/> after an in-place track property edit (rating, gain, note, bookmark, or play count).</summary>
    public void TouchRevision() => Interlocked.Increment(ref _revision);

    /// <summary>Returns a thread-safe immutable array snapshot of all tracks in the playlist.</summary>
    /// <returns>Cached or freshly materialized <see cref="TrackItem"/> array snapshot.</returns>
    public TrackItem[] GetTracksSnapshot()
    {
        if (Volatile.Read(ref _tracksSnapshot) is { } existing)
            return existing;

        lock (SyncRoot)
        {
            return _tracksSnapshot ??= [.. _tracks];
        }
    }

    /// <summary>Checks in <c>O(1)</c> time whether <paramref name="filePath"/> or <paramref name="trackGuid"/> exists in this playlist.</summary>
    /// <param name="filePath">Candidate track file path.</param>
    /// <param name="trackGuid">Candidate move-proof track GUID.</param>
    /// <returns><see langword="true"/> when a matching path or GUID is already registered; otherwise <see langword="false"/>.</returns>
    public bool ContainsPathOrGuid(string? filePath, string? trackGuid)
    {
        lock (SyncRoot)
        {
            if (!string.IsNullOrWhiteSpace(filePath) && _pathSet.Contains(filePath))
                return true;
            if (!string.IsNullOrWhiteSpace(trackGuid) && _guidSet.Contains(trackGuid))
                return true;
            return false;
        }
    }

    /// <summary>Checks in <c>O(1)</c> time whether <paramref name="track"/> belongs to this playlist by path or GUID.</summary>
    /// <param name="track">Candidate track item.</param>
    /// <returns><see langword="true"/> when present; otherwise <see langword="false"/>.</returns>
    public bool ContainsTrack(TrackItem? track) =>
        track is not null && ContainsPathOrGuid(track.FilePath, track.TrackGuid);

    /// <summary>Finds the zero-based index of the first track matching <paramref name="filePath"/> or <paramref name="trackGuid"/> under lock.</summary>
    /// <param name="filePath">Target file path.</param>
    /// <param name="trackGuid">Optional target GUID.</param>
    /// <returns>Zero-based index when found; otherwise <c>-1</c>.</returns>
    public int FindTrackIndex(string? filePath, string? trackGuid)
    {
        lock (SyncRoot)
        {
            if (!ContainsPathOrGuidCore(filePath, trackGuid))
                return -1;

            for (int i = 0; i < _tracks.Count; i++)
            {
                var current = _tracks[i];
                if ((!string.IsNullOrWhiteSpace(filePath) && string.Equals(current.FilePath, filePath, StringComparison.OrdinalIgnoreCase)) ||
                    (!string.IsNullOrWhiteSpace(trackGuid) && string.Equals(current.TrackGuid, trackGuid, StringComparison.OrdinalIgnoreCase)))
                {
                    return i;
                }
            }

            return -1;
        }
    }

    /// <summary>Adds a single track under lock while maintaining <c>O(1)</c> path and GUID lookup sets.</summary>
    /// <param name="track">Prepared track instance to append.</param>
    /// <param name="preventDuplicates">Whether to skip tracks whose path or GUID already exists in the playlist.</param>
    /// <returns><see langword="true"/> if added; <see langword="false"/> when skipped as duplicate.</returns>
    public bool TryAddTrack(TrackItem track, bool preventDuplicates = true)
    {
        ArgumentNullException.ThrowIfNull(track);
        lock (SyncRoot)
        {
            if (preventDuplicates && ContainsPathOrGuidCore(track.FilePath, track.TrackGuid))
                return false;

            _tracks.Add(track);
            if (!string.IsNullOrWhiteSpace(track.FilePath))
                _pathSet.Add(track.FilePath);
            if (!string.IsNullOrWhiteSpace(track.TrackGuid))
                _guidSet.Add(track.TrackGuid);
            if (track.IsMissing)
                _missingCount++;

            Volatile.Write(ref _tracksSnapshot, null);
            Interlocked.Increment(ref _revision);
            return true;
        }
    }

    /// <summary>Appends a batch of tracks under a single lock acquisition with <c>O(1)</c> duplicate filtering.</summary>
    /// <param name="candidates">Candidate tracks to add.</param>
    /// <param name="preventDuplicates">Whether to skip duplicates by path or GUID.</param>
    /// <param name="addedOut">Optional collector populated with the tracks actually added.</param>
    /// <returns>Number of tracks appended to the playlist.</returns>
    public int AddTrackRange(IEnumerable<TrackItem> candidates, bool preventDuplicates = true, List<TrackItem>? addedOut = null)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        int added = 0;
        lock (SyncRoot)
        {
            foreach (var track in candidates)
            {
                if (track is null) continue;
                if (preventDuplicates && ContainsPathOrGuidCore(track.FilePath, track.TrackGuid))
                    continue;

                _tracks.Add(track);
                if (!string.IsNullOrWhiteSpace(track.FilePath))
                    _pathSet.Add(track.FilePath);
                if (!string.IsNullOrWhiteSpace(track.TrackGuid))
                    _guidSet.Add(track.TrackGuid);
                if (track.IsMissing)
                    _missingCount++;

                addedOut?.Add(track);
                added++;
            }

            if (added > 0)
            {
                Volatile.Write(ref _tracksSnapshot, null);
                Interlocked.Increment(ref _revision);
            }
        }

        return added;
    }

    /// <summary>Removes the track at <paramref name="index"/> under lock and refreshes lookup sets.</summary>
    /// <param name="index">Zero-based index to remove.</param>
    /// <returns>Removed <see cref="TrackItem"/>, or <see langword="null"/> when out of range.</returns>
    public TrackItem? RemoveTrackAtIndex(int index)
    {
        lock (SyncRoot)
        {
            if (index < 0 || index >= _tracks.Count)
                return null;

            var removed = _tracks[index];
            _tracks.RemoveAt(index);
            RebuildLookupCore();
            return removed;
        }
    }

    /// <summary>Removes all tracks matching <paramref name="match"/> under lock and rebuilds lookup sets when modified.</summary>
    /// <param name="match">Removal predicate.</param>
    /// <returns>Number of removed tracks.</returns>
    public int RemoveWhere(Predicate<TrackItem> match)
    {
        ArgumentNullException.ThrowIfNull(match);
        lock (SyncRoot)
        {
            int removed = _tracks.RemoveAll(match);
            if (removed > 0)
                RebuildLookupCore();
            return removed;
        }
    }

    /// <summary>Reorders a single track from <paramref name="fromIndex"/> to <paramref name="toIndex"/> under lock.</summary>
    /// <param name="fromIndex">Current zero-based track index.</param>
    /// <param name="toIndex">Destination zero-based track index.</param>
    /// <returns><see langword="true"/> when the order changed; otherwise <see langword="false"/>.</returns>
    public bool MoveTrackIndex(int fromIndex, int toIndex)
    {
        lock (SyncRoot)
        {
            if (fromIndex < 0 || fromIndex >= _tracks.Count)
                return false;

            int clamped = Math.Clamp(toIndex, 0, _tracks.Count - 1);
            if (clamped == fromIndex)
                return false;

            var item = _tracks[fromIndex];
            _tracks.RemoveAt(fromIndex);
            _tracks.Insert(clamped, item);
            Volatile.Write(ref _tracksSnapshot, null);
            Interlocked.Increment(ref _revision);
            return true;
        }
    }

    /// <summary>Replaces the entire track collection under lock and rebuilds lookup sets and snapshot state.</summary>
    /// <param name="nextTracks">Replacement track list.</param>
    public void ReplaceTracks(List<TrackItem> nextTracks)
    {
        lock (SyncRoot)
        {
            _tracks = nextTracks ?? [];
            RebuildLookupCore();
        }
    }

    /// <summary>Registers a newly stamped or read GUID on <paramref name="track"/> and inserts it into the <c>O(1)</c> GUID lookup set.</summary>
    /// <param name="track">Target track in this playlist.</param>
    /// <param name="guid">Normalized GUID string.</param>
    public void RegisterStampedGuid(TrackItem track, string guid)
    {
        if (track is null || string.IsNullOrWhiteSpace(guid))
            return;

        lock (SyncRoot)
        {
            track.TrackGuid = guid;
            _guidSet.Add(guid);
            Interlocked.Increment(ref _revision);
        }
    }

    /// <summary>Updates <see cref="TrackItem.IsMissing"/> on <paramref name="track"/> and adjusts <see cref="MissingCount"/> atomically.</summary>
    /// <param name="track">Track whose disk availability was verified.</param>
    /// <param name="isMissing">Verified missing state.</param>
    /// <returns><see langword="true"/> if the missing state changed; otherwise <see langword="false"/>.</returns>
    public bool UpdateTrackMissingState(TrackItem track, bool isMissing)
    {
        if (track is null)
            return false;

        lock (SyncRoot)
        {
            if (track.IsMissing == isMissing)
                return false;

            track.IsMissing = isMissing;
            int nextMissing = _missingCount + (isMissing ? 1 : -1);
            Volatile.Write(ref _missingCount, Math.Max(0, nextMissing));
            Interlocked.Increment(ref _revision);
            return true;
        }
    }

    /// <summary>Applies a relocated path to <paramref name="track"/> and refreshes path/GUID/missing indexes under lock.</summary>
    /// <param name="track">Track being repaired.</param>
    /// <param name="newFullPath">Verified relocated full path on disk.</param>
    public void NotifyTrackRelocated(TrackItem track, string newFullPath)
    {
        if (track is null || string.IsNullOrWhiteSpace(newFullPath))
            return;

        lock (SyncRoot)
        {
            track.ApplyRelocatedPath(newFullPath);
            RebuildLookupCore();
        }
    }

    /// <summary>Rebuilds path/GUID lookup sets, missing count, and snapshot cache from current <see cref="Tracks"/> under lock.</summary>
    public void RebuildLookupIndex()
    {
        lock (SyncRoot)
        {
            RebuildLookupCore();
        }
    }

    bool ContainsPathOrGuidCore(string? filePath, string? trackGuid) =>
        (!string.IsNullOrWhiteSpace(filePath) && _pathSet.Contains(filePath)) ||
        (!string.IsNullOrWhiteSpace(trackGuid) && _guidSet.Contains(trackGuid));

    void RebuildLookupCore()
    {
        _pathSet.Clear();
        _guidSet.Clear();
        int missing = 0;

        for (int i = 0; i < _tracks.Count; i++)
        {
            var t = _tracks[i];
            if (!string.IsNullOrWhiteSpace(t.FilePath))
                _pathSet.Add(t.FilePath);
            if (!string.IsNullOrWhiteSpace(t.TrackGuid))
                _guidSet.Add(t.TrackGuid);
            if (t.IsMissing)
                missing++;
        }

        Volatile.Write(ref _missingCount, missing);
        Volatile.Write(ref _tracksSnapshot, null);
        Interlocked.Increment(ref _revision);
    }
}

/// <summary>Summary returned by single or bulk playlist repair operations.</summary>
/// <param name="CheckedCount">Total tracks inspected.</param>
/// <param name="MissingBefore">Tracks missing before repair.</param>
/// <param name="RepairedCount">Tracks successfully relocated.</param>
/// <param name="StillMissingCount">Tracks still unresolved after repair.</param>
public sealed record PlaylistRepairReport(int CheckedCount, int MissingBefore, int RepairedCount, int StillMissingCount);
