using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Platform;

namespace MyCoolPlayer.MainProject.Services.Playlists;

/// <summary>
/// Manages portable parse-proof <c>.mcppl</c> playlists plus <c>.dpl</c>, <c>.m3u8</c>, <c>.m3u</c>, and <c>.pls</c> import/export,
/// live non-blocking streaming ingestion, bounded background GUID stamping, coalesced atomic persistence, and move-proof repair.
/// </summary>
public static partial class PlaylistService
{
    const bool IsLogEnabled = true;
    const string HeaderPrefix = "#MCPPL/1 ";
    const int MaxUndoEntries = 25;
    const int SaveDebounceMs = 350;
    const long MaxSaveCoalesceWindowMs = 3500;
    const int IdentityUiCoalesceMs = 120;
    const int GuidStampConcurrency = 2;
    const int GuidChannelCapacity = 65536;
    internal const int StreamingFlushIntervalMs = 28;
    internal const int StreamingMaxBatchSize = 256;
    const int MissingVerifyBatchSize = 300;

    internal static readonly int[] IoRetryDelaysMs = [40, 100, 220];
    static readonly JsonSerializerOptions CompactJson = new() { WriteIndented = false };
    internal static readonly JsonSerializerOptions IndentedExportJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    internal static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    internal static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);
    static readonly HashSet<string> SupportedPlaylistExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mcppl", ".dpl", ".m3u8", ".m3u", ".pls"
    };
    static readonly HashSet<string> ExcludedShellPlaylistExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".m3u", ".m3u8", ".pls", ".dpl", ".mcppl", ".cue",
        ".asx", ".wpl", ".xspf", ".mpcpl", ".fpl",
        ".aimppl", ".aimppl4", ".zpl", ".b4s"
    };
    static readonly HashSet<string> WindowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    static readonly Lock PlaylistsLock = new();
    static readonly Lock SelectionLock = new();
    static readonly Lock UndoLock = new();
    static readonly Lock SaveLock = new();
    static readonly Lock SaveTimerLock = new();
    static readonly Lock IdentityUiTimerLock = new();

    static readonly List<PlaylistDocument> _playlists = [];
    static PlaylistDocument[] _playlistsSnapshot = [];
    static readonly HashSet<TrackItem> _selectedTracks = [];
    static TrackItem[] _selectedTracksSnapshot = [];
    static readonly List<string> _recentSearches = [];
    static string[] _recentSearchesSnapshot = [];

    static readonly ConcurrentDictionary<string, PlaylistSaveTicket> PendingPlaylistSaves = new(StringComparer.OrdinalIgnoreCase);
    static readonly Channel<(PlaylistDocument Playlist, TrackItem Track)> GuidStampChannel =
        Channel.CreateBounded<(PlaylistDocument, TrackItem)>(new BoundedChannelOptions(GuidChannelCapacity)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = false,
            SingleWriter = false
        });

    static readonly Channel<bool> PlaylistSaveChannel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = false
    });
    static int _playlistSaveWorkerStarted;
    static Timer? _identityUiNotifyTimer;
    static string? _pendingIdentityUiPath;
    static long _firstDirtyPlaylistTickMs;
    static long _playlistsRevision = 1;
    static long _selectionRevision = 1;
    static int _guidWorkersStarted;
    static int _activeStreamingJobs;
    static TrackItem? _selectionAnchor;
    static Task? _initTask;
    static volatile bool _initialized;

    static PlaylistService()
    {
        AppDomain.CurrentDomain.ProcessExit += static (_, _) =>
        {
            FlushPendingSaves();
            TrackIdentityService.FlushPendingSaves();
        };
    }

    [GeneratedRegex(@"^\d{1,3}\s*[\.\-_)]\s*", RegexOptions.Compiled)]
    private static partial Regex LeadingTrackNumberRegex();

    sealed class PlaylistSaveTicket(PlaylistDocument playlist, long version)
    {
        public PlaylistDocument Playlist { get; } = playlist;
        public long Version { get; set; } = version;
    }

    /// <summary>Snapshot of playlist tracks stored on the bounded Undo stack.</summary>
    public sealed record PlaylistUndoEntry(string PlaylistId, string Label, List<TrackItem> TracksSnapshot);

    /// <summary>Aggregate statistics computed for a single playlist.</summary>
    public sealed record PlaylistStats(
        int TotalTracks,
        int MissingTracks,
        int GuidStampedTracks,
        TimeSpan TotalDuration,
        long TotalBytes,
        Dictionary<AudioFormatCategory, int> CategoryCounts,
        Dictionary<string, int> ExtensionCounts,
        Dictionary<string, int> FolderCounts);

    /// <summary>Summary returned after batch GUID stamping across all playlists.</summary>
    public sealed record BatchGuidAuditResult(int TotalChecked, int NewlyStamped, int AlreadyStamped, int Missing);

    /// <summary>Summary returned after scanning a folder for tracks absent from all playlists.</summary>
    public sealed record UncategorizedScanResult(int ScannedFiles, int UncategorizedCount, PlaylistDocument? CreatedPlaylist);

    /// <summary>Aggregate statistics computed across the entire playlist collection.</summary>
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

    /// <summary>Gets an immutable thread-safe snapshot of all loaded playlists.</summary>
    public static IReadOnlyList<PlaylistDocument> Playlists => Volatile.Read(ref _playlistsSnapshot);

    /// <summary>Gets the monotonic revision incremented whenever playlist membership, order, or track metadata changes.</summary>
    public static long PlaylistsRevision => Interlocked.Read(ref _playlistsRevision);

    /// <summary>Gets the monotonic revision incremented whenever active playlist, selected tracks, or filter state changes.</summary>
    public static long SelectionRevision => Interlocked.Read(ref _selectionRevision);

    /// <summary>Gets the fast sum of track counts across all loaded playlists.</summary>
    public static int TotalTrackCount
    {
        get
        {
            var snapshot = Volatile.Read(ref _playlistsSnapshot);
            int total = 0;
            for (int i = 0; i < snapshot.Length; i++)
                total += snapshot[i].TrackCount;
            return total;
        }
    }

    /// <summary>Gets whether initial startup playlist loading has finished.</summary>
    public static bool IsInitialized => _initialized;

    /// <summary>Stable identifier reserved for the in-RAM ephemeral Up Next playlist.</summary>
    public const string EphemeralUpNextId = "__ephemeral_upnext__";

    /// <summary>Gets the in-RAM-only ephemeral playlist backing the Up Next queue (never written to disk).</summary>
    public static PlaylistDocument UpNextPlaylist { get; } = new()
    {
        Id = EphemeralUpNextId,
        Name = "Sıradakiler",
        FilePath = string.Empty,
        IsEphemeral = true
    };

    /// <summary>Gets a value indicating whether the active playlist is the in-RAM ephemeral Up Next playlist.</summary>
    public static bool IsUpNextActive => ActivePlaylist?.IsEphemeral == true;

    /// <summary>Gets the currently active playlist.</summary>
    public static PlaylistDocument? ActivePlaylist { get; private set; }

    /// <summary>Returns the localized display title for a playlist, dynamically labeling the ephemeral Up Next list.</summary>
    /// <param name="playlist">Target playlist document.</param>
    /// <returns>Localized display name.</returns>
    public static string GetPlaylistDisplayName(PlaylistDocument playlist) =>
        playlist.IsEphemeral
            ? (string.Equals(Settings.Language.Value, "en", StringComparison.OrdinalIgnoreCase) ? "Up Next" : "Sıradakiler")
            : playlist.Name;

    /// <summary>Gets the primary selected track in the active playlist.</summary>
    public static TrackItem? SelectedTrack { get; private set; }

    /// <summary>Gets an immutable thread-safe snapshot of all currently selected tracks.</summary>
    public static IReadOnlyCollection<TrackItem> SelectedTracks => Volatile.Read(ref _selectedTracksSnapshot);

    /// <summary>Gets the active audio format category filter, if any.</summary>
    public static AudioFormatCategory? ActiveCategoryFilter { get; private set; }

    /// <summary>Gets whether only missing tracks are shown.</summary>
    public static bool OnlyMissingFilter { get; private set; }

    /// <summary>Gets whether only 4+ star tracks are shown.</summary>
    public static bool OnlyHighRatedFilter { get; private set; }

    /// <summary>Gets the current track search query text.</summary>
    public static string TrackSearchQuery { get; private set; } = string.Empty;

    /// <summary>Gets the recent search queries recorded during this session.</summary>
    public static IReadOnlyList<string> RecentSearches => Volatile.Read(ref _recentSearchesSnapshot);

    static readonly object BulkOperationLock = new();
    static CancellationTokenSource? _activeBulkCts;
    static CancellationTokenSource? _activeIngestCts;

    /// <summary>Gets the live progress state of any active streaming file/folder ingestion.</summary>
    public static StreamingIngestProgress CurrentIngestProgress { get; private set; }

    /// <summary>Gets the live progress and cancellation state of any active multi-track background task.</summary>
    public static BulkOperationProgress CurrentBulkProgress { get; private set; }

    /// <summary>Raised when playlists or their tracks change.</summary>
    public static event Action? PlaylistsChanged;

    /// <summary>Raised when active playlist, track selection, or filter state changes.</summary>
    public static event Action? ActiveSelectionChanged;

    /// <summary>Raised when live streaming ingestion starts, flushes a batch, or completes.</summary>
    public static event Action<StreamingIngestProgress>? IngestProgressChanged;

    /// <summary>Raised when a multi-track background operation starts, advances per item, cancels, or completes.</summary>
    public static event Action<BulkOperationProgress>? BulkProgressChanged;

    /// <summary>Starts a cancellable multi-track background operation scope and publishes its initial live status.</summary>
    public static CancellationTokenSource BeginBulkOperationScope(string kind, string label, int totalCount, CancellationToken externalCt = default)
    {
        var cts = externalCt.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(externalCt)
            : new CancellationTokenSource();

        CancellationTokenSource? superseded;
        lock (BulkOperationLock)
        {
            superseded = _activeBulkCts;
            _activeBulkCts = cts;
        }

        if (superseded is { IsCancellationRequested: false })
        {
            try { superseded.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        PublishBulkProgress(new BulkOperationProgress(true, kind, label, 0, Math.Max(0, totalCount), 0));
        return cts;
    }

    /// <summary>Releases a finished bulk operation scope and clears the live header pill unless superseded by a newer task.</summary>
    public static void EndBulkOperationScope(CancellationTokenSource scope, string kind, string label, int processed, int total, int updated)
    {
        bool wasCanceled = scope.IsCancellationRequested;
        bool isCurrent;
        lock (BulkOperationLock)
        {
            isCurrent = ReferenceEquals(_activeBulkCts, scope);
            if (isCurrent)
                _activeBulkCts = null;
        }

        if (isCurrent)
            PublishBulkProgressCore(new BulkOperationProgress(false, kind, label, processed, total, updated, wasCanceled));

        scope.Dispose();
    }

    /// <summary>Publishes an incremental live progress snapshot to UI subscribers while guarding against stale canceled scopes.</summary>
    public static void PublishBulkProgress(BulkOperationProgress progress)
    {
        if (progress.IsActive)
        {
            lock (BulkOperationLock)
            {
                if (_activeBulkCts is null || _activeBulkCts.IsCancellationRequested)
                    return;
            }
        }

        PublishBulkProgressCore(progress);
    }

    static void PublishBulkProgressCore(BulkOperationProgress progress)
    {
        CurrentBulkProgress = progress;
        Interlocked.Increment(ref _playlistsRevision);
        try
        {
            BulkProgressChanged?.Invoke(progress);
        }
        catch (Exception ex)
        {
            Log($"BulkProgressChanged handler failed; error={ex}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Cancels any currently running streaming ingestion or multi-track background operation immediately.</summary>
    /// <returns>True when an active background task was signaled to cancel.</returns>
    public static bool CancelActiveBulkOperation()
    {
        bool canceledAny = false;
        bool hadActiveBulk = false;
        lock (BulkOperationLock)
        {
            if (_activeIngestCts is { IsCancellationRequested: false } ingestCts)
            {
                try { ingestCts.Cancel(); canceledAny = true; }
                catch (ObjectDisposedException) { }
            }
            if (_activeBulkCts is { IsCancellationRequested: false } bulkCts)
            {
                try { bulkCts.Cancel(); canceledAny = true; hadActiveBulk = true; }
                catch (ObjectDisposedException) { }
            }
        }
        if (hadActiveBulk && CurrentBulkProgress.IsActive)
        {
            PublishBulkProgressCore(CurrentBulkProgress with { IsActive = false, WasCanceled = true });
        }
        if (canceledAny)
            Log("User requested immediate cancellation of active background bulk/ingest operation.", isRun: IsLogEnabled);
        return canceledAny;
    }

    #region Selection & Filter State
    /// <summary>Records a search query in the MRU session history list.</summary>
    /// <param name="query">Raw search text.</param>
    public static void RecordRecentSearch(string? query)
    {
        string clean = (query ?? string.Empty).Trim();
        if (clean.Length < 2)
            return;

        lock (SelectionLock)
        {
            _recentSearches.RemoveAll(s => string.Equals(s, clean, StringComparison.OrdinalIgnoreCase));
            _recentSearches.Insert(0, clean);
            if (_recentSearches.Count > 6)
                _recentSearches.RemoveAt(_recentSearches.Count - 1);
            Volatile.Write(ref _recentSearchesSnapshot, [.. _recentSearches]);
        }
    }

    /// <summary>Filters the track view by <paramref name="category"/> and clears mutually exclusive quick filters.</summary>
    /// <param name="category">Category to filter, or <see langword="null"/> to clear.</param>
    public static void SetTrackCategoryFilter(AudioFormatCategory? category)
    {
        ActiveCategoryFilter = category;
        OnlyMissingFilter = false;
        OnlyHighRatedFilter = false;
        NotifySelectionChanged();
    }

    /// <summary>Toggles the missing-tracks-only quick filter.</summary>
    /// <param name="on">Whether the filter is active.</param>
    public static void SetTrackMissingOnlyFilter(bool on)
    {
        OnlyMissingFilter = on;
        if (on)
        {
            ActiveCategoryFilter = null;
            OnlyHighRatedFilter = false;
        }
        NotifySelectionChanged();
    }

    /// <summary>Toggles the 4+ star favorites quick filter.</summary>
    /// <param name="on">Whether the filter is active.</param>
    public static void SetTrackHighRatedOnlyFilter(bool on)
    {
        OnlyHighRatedFilter = on;
        if (on)
        {
            ActiveCategoryFilter = null;
            OnlyMissingFilter = false;
        }
        NotifySelectionChanged();
    }

    /// <summary>Updates the global track search query and notifies subscribed views when changed.</summary>
    /// <param name="query">Updated search text.</param>
    public static void SetTrackSearchQuery(string? query)
    {
        string normalized = query ?? string.Empty;
        if (string.Equals(TrackSearchQuery, normalized, StringComparison.Ordinal))
            return;
        TrackSearchQuery = normalized;
        NotifySelectionChanged();
    }

    /// <summary>Clears category, missing-only, and high-rated quick filters.</summary>
    public static void ClearTrackFilters()
    {
        ActiveCategoryFilter = null;
        OnlyMissingFilter = false;
        OnlyHighRatedFilter = false;
        NotifySelectionChanged();
    }

    /// <summary>Switches the active playlist, resets multi-selection, and persists <c>LastActivePlaylistId</c>.</summary>
    /// <param name="playlist">Target playlist to activate.</param>
    public static void SetActivePlaylist(PlaylistDocument? playlist)
    {
        if (ReferenceEquals(ActivePlaylist, playlist))
            return;

        ActivePlaylist = playlist;
        lock (SelectionLock)
        {
            _selectedTracks.Clear();
            Volatile.Write(ref _selectedTracksSnapshot, []);
            _selectionAnchor = null;
            SelectedTrack = null;
        }

        if (playlist?.IsEphemeral != true)
        {
            string targetId = playlist?.Id ?? string.Empty;
            if (!string.Equals(Settings.LastActivePlaylistId.Value, targetId, StringComparison.Ordinal))
            {
                Settings.LastActivePlaylistId.Value = targetId;
                ApplicationServices.SaveSettings();
            }
        }
        NotifySelectionChanged();
    }

    /// <summary>Activates the in-RAM ephemeral Up Next playlist without modifying persistent <c>LastActivePlaylistId</c>.</summary>
    /// <param name="clearExisting">When <see langword="true"/>, clears existing tracks before activating.</param>
    public static void ActivateUpNextPlaylist(bool clearExisting = false)
    {
        if (clearExisting)
        {
            UpNextPlaylist.Tracks = [];
            Audio.AudioEngine.SyncUpNextFromEphemeralPlaylist([]);
        }
        SetActivePlaylist(UpNextPlaylist);
        NotifyChanged();
    }

    /// <summary>Clears all items from the in-RAM ephemeral Up Next playlist and synchronizes the audio queue.</summary>
    public static void ClearUpNextPlaylist()
    {
        UpNextPlaylist.Tracks = [];
        Audio.AudioEngine.SyncUpNextFromEphemeralPlaylist([]);
        NotifyChanged();
    }

    /// <summary>Updates the in-RAM ephemeral Up Next playlist from <see cref="Audio.AudioEngine"/> queue mutations without recursion.</summary>
    /// <param name="queueSnapshot">Latest ordered Up Next queue snapshot.</param>
    public static void SyncUpNextFromAudioQueue(IReadOnlyList<TrackItem> queueSnapshot)
    {
        UpNextPlaylist.Tracks = queueSnapshot is { Count: > 0 } ? [.. queueSnapshot] : [];
        NotifyChanged();
    }

    /// <summary>
    /// Dispatches an external open command from CLI startup or the native Windows Explorer shell extension.
    /// </summary>
    /// <param name="request">External command envelope specifying the action and selected paths.</param>
    /// <returns>Number of tracks added (or playlists imported for playlist-only default opens).</returns>
    public static Task<int> HandleExternalOpenRequestAsync(WindowHostBridge.ExternalOpenRequest request)
    {
        if (request is null || request.Paths is not { Length: > 0 })
            return Task.FromResult(0);

        return request.Action switch
        {
            WindowHostBridge.ExternalOpenAction.ShellPlay => PlayExternalPathsInUpNextAsync(request.Paths),
            WindowHostBridge.ExternalOpenAction.ShellEnqueue => EnqueueExternalPathsInUpNextAsync(request.Paths),
            _ => OpenExternalPathsInEphemeralUpNextAsync(request.Paths)
        };
    }

    /// <summary>
    /// Executes Windows Explorer "MyCoolPlayer ile oynat": stops current playback, resets the in-RAM Up Next list,
    /// ingests selected media files and folders while strictly skipping playlist files, and plays from the start.
    /// </summary>
    /// <param name="paths">Selected file and folder paths from Windows Explorer.</param>
    /// <returns>Number of media tracks added to Up Next.</returns>
    public static async Task<int> PlayExternalPathsInUpNextAsync(string[] paths)
    {
        if (paths is null || paths.Length == 0)
            return 0;

        await EnsureInitializedAsync().ConfigureAwait(false);

        Audio.AudioEngine.Stop();
        Audio.AudioEngine.SyncUpNextFromEphemeralPlaylist([]);
        UpNextPlaylist.Tracks = [];
        Audio.AudioEngine.SwitchQueueToPlaylistSeamlessly([], UpNextPlaylist.Id, anchorTrack: null);
        SetActivePlaylist(UpNextPlaylist);
        NotifyChanged();

        var progress = await IngestPathsStreamingAsync(
            paths,
            targetPlaylist: UpNextPlaylist,
            onFirstPlayableTrack: static tr => _ = Audio.AudioEngine.PlayFromListAsync(UpNextPlaylist.GetTracksSnapshot(), tr, UpNextPlaylist.Id),
            skipAllPlaylistFiles: true)
            .ConfigureAwait(false);

        Audio.AudioEngine.SyncActiveQueueFromPlaylist(UpNextPlaylist.Id, UpNextPlaylist.GetTracksSnapshot());
        NotifyChanged();
        Log($"ShellPlay completed; inputCount={paths.Length}; added={progress.AddedCount}; upNextTotal={UpNextPlaylist.TrackCount}", isRun: IsLogEnabled);
        return progress.AddedCount;
    }

    /// <summary>
    /// Executes Windows Explorer "MyCoolPlayer listesine ekle":
    /// copies the currently playing list into in-RAM Up Next instantaneously without disk re-probing (or opens a fresh Up Next list),
    /// appends newly selected media/folders while excluding playlist files, keeps playback seamless when the playing track belongs to the list,
    /// and starts Up Next playback when nothing is playing or an outside track was playing.
    /// </summary>
    /// <param name="paths">Selected file and folder paths from Windows Explorer.</param>
    /// <returns>Number of newly added media tracks.</returns>
    public static async Task<int> EnqueueExternalPathsInUpNextAsync(string[] paths)
    {
        if (paths is null || paths.Length == 0)
            return 0;

        await EnsureInitializedAsync().ConfigureAwait(false);

        bool wasPlaying = Audio.AudioEngine.IsPlaying;
        TrackItem? currentTrack = Audio.AudioEngine.CurrentTrack;
        string? playingPlaylistId = Audio.AudioEngine.ActiveQueuePlaylistId;

        bool sourceIsUpNext = string.Equals(playingPlaylistId, UpNextPlaylist.Id, StringComparison.Ordinal);
        TrackItem[] sourceTracks = [];
        bool currentTrackInSource = false;

        if (wasPlaying)
        {
            sourceTracks = ResolveCurrentlyPlayingListSnapshot(playingPlaylistId, sourceIsUpNext);
            currentTrackInSource = currentTrack is not null && ContainsTrackInSnapshot(sourceTracks, currentTrack);
        }

        Audio.AudioEngine.SyncUpNextFromEphemeralPlaylist([]);

        if (wasPlaying && currentTrackInSource)
        {
            // Instant O(1) in-memory snapshot copy from currently playing persistent list into UpNextPlaylist
            if (!sourceIsUpNext)
                UpNextPlaylist.Tracks = [.. sourceTracks];

            SetActivePlaylist(UpNextPlaylist);
            Audio.AudioEngine.SwitchQueueToPlaylistSeamlessly(UpNextPlaylist.GetTracksSnapshot(), UpNextPlaylist.Id, currentTrack);
        }
        else if (wasPlaying && !currentTrackInSource)
        {
            // Outside track is playing: stop it, prepare UpNextPlaylist, append new files, and start playing UpNextPlaylist
            Audio.AudioEngine.Stop();
            if (sourceTracks.Length > 0 && !sourceIsUpNext)
                UpNextPlaylist.Tracks = [.. sourceTracks];
            else if (sourceTracks.Length == 0)
                UpNextPlaylist.Tracks = [];

            Audio.AudioEngine.SwitchQueueToPlaylistSeamlessly(UpNextPlaylist.GetTracksSnapshot(), UpNextPlaylist.Id, anchorTrack: null);
            SetActivePlaylist(UpNextPlaylist);
        }
        else
        {
            // Nothing is currently playing: keep already-active non-empty UpNextPlaylist, otherwise start a fresh empty UpNextPlaylist
            bool keepActiveUpNext = ReferenceEquals(ActivePlaylist, UpNextPlaylist) && UpNextPlaylist.TrackCount > 0;
            if (!keepActiveUpNext)
                UpNextPlaylist.Tracks = [];

            Audio.AudioEngine.SwitchQueueToPlaylistSeamlessly(UpNextPlaylist.GetTracksSnapshot(), UpNextPlaylist.Id, anchorTrack: null);
            SetActivePlaylist(UpNextPlaylist);
        }

        NotifyChanged();

        bool shouldStartPlayback = !wasPlaying || !currentTrackInSource;
        bool startFromListHead = wasPlaying && !currentTrackInSource && UpNextPlaylist.TrackCount > 0;
        int startedPlaybackFlag = 0;

        var progress = await IngestPathsStreamingAsync(
            paths,
            targetPlaylist: UpNextPlaylist,
            onFirstPlayableTrack: shouldStartPlayback
                ? firstAdded =>
                {
                    if (Interlocked.Exchange(ref startedPlaybackFlag, 1) != 0)
                        return;
                    TrackItem[] snap = UpNextPlaylist.GetTracksSnapshot();
                    TrackItem targetTrack = startFromListHead && snap.Length > 0 ? snap[0] : firstAdded;
                    _ = Audio.AudioEngine.PlayFromListAsync(snap, targetTrack, UpNextPlaylist.Id);
                }
                : null,
            skipAllPlaylistFiles: true)
            .ConfigureAwait(false);

        TrackItem[] finalSnapshot = UpNextPlaylist.GetTracksSnapshot();
        if (shouldStartPlayback && Interlocked.Exchange(ref startedPlaybackFlag, 1) == 0 && finalSnapshot.Length > 0)
            await Audio.AudioEngine.PlayFromListAsync(finalSnapshot, finalSnapshot[0], UpNextPlaylist.Id).ConfigureAwait(false);
        else
            Audio.AudioEngine.SyncActiveQueueFromPlaylist(UpNextPlaylist.Id, finalSnapshot);

        NotifyChanged();
        Log($"ShellEnqueue completed; wasPlaying={wasPlaying}; currentInSource={currentTrackInSource}; inputCount={paths.Length}; added={progress.AddedCount}; upNextTotal={finalSnapshot.Length}", isRun: IsLogEnabled);
        return progress.AddedCount;
    }

    static TrackItem[] ResolveCurrentlyPlayingListSnapshot(string? playingPlaylistId, bool sourceIsUpNext)
    {
        if (sourceIsUpNext)
            return UpNextPlaylist.GetTracksSnapshot();

        if (!string.IsNullOrWhiteSpace(playingPlaylistId))
        {
            PlaylistDocument[] all = Volatile.Read(ref _playlistsSnapshot);
            for (int i = 0; i < all.Length; i++)
            {
                if (string.Equals(all[i].Id, playingPlaylistId, StringComparison.Ordinal))
                    return all[i].GetTracksSnapshot();
            }
        }

        return Audio.AudioEngine.GetQueueSnapshot();
    }

    static bool ContainsTrackInSnapshot(TrackItem[] snapshot, TrackItem target)
    {
        for (int i = 0; i < snapshot.Length; i++)
        {
            TrackItem item = snapshot[i];
            if (ReferenceEquals(item, target))
                return true;
            if (!string.IsNullOrWhiteSpace(target.TrackGuid) &&
                string.Equals(item.TrackGuid, target.TrackGuid, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrWhiteSpace(target.FilePath) &&
                string.Equals(item.FilePath, target.FilePath, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Handles external Windows shell "Open With" paths: playlist-only inputs open normally, while media files or folders
    /// populate and play inside the ephemeral Up Next playlist without touching any persistent playlist.
    /// </summary>
    /// <param name="paths">External file or folder paths received from Windows.</param>
    /// <returns>Number of added tracks (or imported playlists for playlist-only invocations).</returns>
    public static async Task<int> OpenExternalPathsInEphemeralUpNextAsync(string[] paths)
    {
        if (paths is null || paths.Length == 0)
            return 0;

        bool anyNonEmpty = false;
        bool onlyPlaylistFiles = true;
        foreach (string rawPath in paths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                continue;
            anyNonEmpty = true;
            if (Directory.Exists(rawPath) || !SupportedPlaylistExtensions.Contains(Path.GetExtension(rawPath)))
            {
                onlyPlaylistFiles = false;
                break;
            }
        }

        if (!anyNonEmpty)
            return 0;

        if (onlyPlaylistFiles)
        {
            var playlistProgress = await IngestPathsStreamingAsync(paths, targetPlaylist: null).ConfigureAwait(false);
            return playlistProgress.AddedCount + playlistProgress.ImportedPlaylistCount;
        }

        UpNextPlaylist.Tracks = [];
        Audio.AudioEngine.SyncUpNextFromEphemeralPlaylist([]);
        Audio.AudioEngine.SwitchQueueToPlaylistSeamlessly([], UpNextPlaylist.Id, anchorTrack: null);
        SetActivePlaylist(UpNextPlaylist);

        var progress = await IngestPathsStreamingAsync(
            paths,
            targetPlaylist: UpNextPlaylist,
            onFirstPlayableTrack: static tr => _ = Audio.AudioEngine.PlayFromListAsync(UpNextPlaylist.GetTracksSnapshot(), tr, UpNextPlaylist.Id),
            skipAllPlaylistFiles: true)
            .ConfigureAwait(false);

        Audio.AudioEngine.SyncActiveQueueFromPlaylist(UpNextPlaylist.Id, UpNextPlaylist.GetTracksSnapshot());
        NotifyChanged();
        return progress.AddedCount;
    }

    /// <summary>Materializes the current in-RAM Up Next playlist into a new persistent <c>.mcppl</c> playlist.</summary>
    /// <param name="name">Desired playlist name.</param>
    /// <returns>The created persistent playlist document.</returns>
    public static PlaylistDocument? SaveUpNextAsPersistentPlaylist(string name)
    {
        TrackItem[] snapshot = UpNextPlaylist.GetTracksSnapshot();
        string cleanName = string.IsNullOrWhiteSpace(name) ? "Sıradakiler" : name.Trim();
        PlaylistDocument created = CreatePlaylist(cleanName);
        if (snapshot.Length > 0)
            AddTracks(created, snapshot, preventDuplicates: false);
        SavePlaylist(created);
        SetActivePlaylist(created);
        NotifyChanged();
        return created;
    }

    static void SyncIfEphemeral(PlaylistDocument playlist)
    {
        if (!playlist.IsEphemeral)
            return;

        TrackItem[] snapshot = playlist.GetTracksSnapshot();
        if (string.Equals(Audio.AudioEngine.ActiveQueuePlaylistId, playlist.Id, StringComparison.Ordinal))
            Audio.AudioEngine.SyncActiveQueueFromPlaylist(playlist.Id, snapshot);
        else
            Audio.AudioEngine.SyncUpNextFromEphemeralPlaylist(snapshot);
    }

    /// <summary>Selects a single track and sets it as the range-selection anchor.</summary>
    /// <param name="track">Track to select, or <see langword="null"/> to clear.</param>
    public static void SetSelectedTrack(TrackItem? track)
    {
        lock (SelectionLock)
        {
            _selectedTracks.Clear();
            if (track is not null)
                _selectedTracks.Add(track);
            Volatile.Write(ref _selectedTracksSnapshot, track is not null ? [track] : []);
            _selectionAnchor = track;
            SelectedTrack = track;
        }
        NotifySelectionChanged();
    }

    /// <summary>Toggles membership of <paramref name="track"/> inside the active multi-selection set.</summary>
    /// <param name="track">Target track item.</param>
    public static void ToggleTrackSelection(TrackItem track)
    {
        lock (SelectionLock)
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
            Volatile.Write(ref _selectedTracksSnapshot, [.. _selectedTracks]);
        }
        NotifySelectionChanged();
    }

    /// <summary>Selects the contiguous visible range from the current anchor to <paramref name="toTrack"/>.</summary>
    /// <param name="orderedVisible">Ordered visible tracks in the current filtered list.</param>
    /// <param name="toTrack">Range endpoint track.</param>
    public static void SelectTrackRange(IReadOnlyList<TrackItem> orderedVisible, TrackItem toTrack)
    {
        if (orderedVisible.Count == 0)
            return;

        int toIdx = -1;
        int fromIdx = -1;
        var anchor = _selectionAnchor;
        for (int i = 0; i < orderedVisible.Count; i++)
        {
            if (ReferenceEquals(orderedVisible[i], toTrack))
                toIdx = i;
            if (anchor is not null && ReferenceEquals(orderedVisible[i], anchor))
                fromIdx = i;
        }
        if (toIdx < 0)
        {
            SetSelectedTrack(toTrack);
            return;
        }
        if (fromIdx < 0)
            fromIdx = toIdx;

        lock (SelectionLock)
        {
            _selectedTracks.Clear();
            int lo = Math.Min(fromIdx, toIdx);
            int hi = Math.Max(fromIdx, toIdx);
            for (int i = lo; i <= hi; i++)
                _selectedTracks.Add(orderedVisible[i]);
            Volatile.Write(ref _selectedTracksSnapshot, [.. _selectedTracks]);
            SelectedTrack = toTrack;
        }
        NotifySelectionChanged();
    }

    /// <summary>Selects all tracks in <paramref name="visibleTracks"/>.</summary>
    /// <param name="visibleTracks">Visible track sequence.</param>
    public static void SelectAllTracks(IEnumerable<TrackItem> visibleTracks)
    {
        lock (SelectionLock)
        {
            _selectedTracks.Clear();
            foreach (var t in visibleTracks)
                _selectedTracks.Add(t);
            Volatile.Write(ref _selectedTracksSnapshot, [.. _selectedTracks]);
            SelectedTrack = _selectedTracks.FirstOrDefault();
            _selectionAnchor = SelectedTrack;
        }
        NotifySelectionChanged();
    }

    /// <summary>Inverts the current selection across <paramref name="visibleTracks"/>.</summary>
    /// <param name="visibleTracks">Visible track list.</param>
    /// <returns>Count of tracks selected after inversion.</returns>
    public static int InvertTrackSelection(IReadOnlyList<TrackItem> visibleTracks)
    {
        int count;
        lock (SelectionLock)
        {
            HashSet<TrackItem> next = [];
            for (int i = 0; i < visibleTracks.Count; i++)
            {
                var t = visibleTracks[i];
                if (!_selectedTracks.Contains(t))
                    next.Add(t);
            }
            _selectedTracks.Clear();
            foreach (var t in next)
                _selectedTracks.Add(t);
            Volatile.Write(ref _selectedTracksSnapshot, [.. _selectedTracks]);
            SelectedTrack = _selectedTracks.FirstOrDefault();
            _selectionAnchor = SelectedTrack;
            count = _selectedTracks.Count;
        }
        NotifySelectionChanged();
        return count;
    }

    /// <summary>Clears all selected tracks when a selection exists.</summary>
    public static void ClearTrackSelection()
    {
        lock (SelectionLock)
        {
            if (_selectedTracks.Count == 0 && SelectedTrack is null)
                return;
            _selectedTracks.Clear();
            Volatile.Write(ref _selectedTracksSnapshot, []);
            SelectedTrack = null;
            _selectionAnchor = null;
        }
        NotifySelectionChanged();
    }

    /// <summary>Checks in <c>O(1)</c> time whether <paramref name="track"/> is selected.</summary>
    /// <param name="track">Candidate track item.</param>
    /// <returns><see langword="true"/> if selected; otherwise <see langword="false"/>.</returns>
    public static bool IsTrackSelected(TrackItem track)
    {
        lock (SelectionLock)
        {
            return _selectedTracks.Contains(track);
        }
    }
    #endregion

    #region Undo & Lifecycle Initialization
    internal static TrackItem CloneTrackItem(TrackItem t, bool? forceMissing = null)
    {
        var cloned = new TrackItem
        {
            FilePath = t.FilePath,
            FileName = t.FileName,
            Title = t.Title,
            Artist = t.Artist,
            FolderName = t.FolderName,
            Extension = t.Extension,
            Category = t.Category,
            FormatBadge = t.FormatBadge,
            FileSizeBytes = t.FileSizeBytes,
            DurationSeconds = t.DurationSeconds,
            TrackNumber = t.TrackNumber,
            Year = t.Year,
            Album = t.Album,
            BitrateKbps = t.BitrateKbps,
            AddedUtc = t.AddedUtc,
            TrackGuid = t.TrackGuid,
            PortableRelativePath = t.PortableRelativePath,
            IsMissing = forceMissing ?? t.IsMissing,
            PlayCount = t.PlayCount,
            Rating = t.Rating,
            GainDb = t.GainDb,
            Note = t.Note,
            SearchKey = t.SearchKey,
            Bookmarks = t.Bookmarks.Count > 0
                ? [.. t.Bookmarks.Select(static b => new TrackCueBookmark { Seconds = b.Seconds, Label = b.Label })]
                : []
        };
        if (string.IsNullOrEmpty(cloned.SearchKey))
            cloned.RebuildSearchKey();
        return cloned;
    }

    /// <summary>Starts non-blocking background initialization of playlists and the GUID index.</summary>
    public static void Initialize()
    {
        EnsureGuidStampWorkersStarted();
        _ = EnsureInitializedAsync();
    }

    /// <summary>
    /// Loads <c>UserData\Playlists\*.mcppl</c> asynchronously off the UI thread, streaming each playlist into the UI
    /// as soon as it parses without blocking first paint on <c>File.Exists</c> syscalls, then verifies missing files in background batches.
    /// </summary>
    /// <param name="ct">Optional cancellation token for the caller awaiting initialization.</param>
    /// <returns>Task completing once all saved playlists have been parsed into memory.</returns>
    public static Task EnsureInitializedAsync(CancellationToken ct = default)
    {
        EnsureGuidStampWorkersStarted();
        if (_initialized)
            return Task.CompletedTask;

        Task task;
        lock (PlaylistsLock)
        {
            if (_initialized)
                return Task.CompletedTask;
            _initTask ??= RunInitializeCoreAsync();
            task = _initTask;
        }

        return ct.CanBeCanceled ? task.WaitAsync(ct) : task;
    }

    static async Task RunInitializeCoreAsync()
    {
        var result = await RunSafelyAsync(async _token =>
        {
            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                Task identityLoadTask = TrackIdentityService.EnsureLoadedAsync();
                await StreamReloadFromUserDataAsync(verifyExistsNow: false).ConfigureAwait(false);
                await identityLoadTask.ConfigureAwait(false);
                _initialized = true;
                _ = VerifyLoadedPlaylistsMissingInBackgroundAsync();
            }
            finally
            {
                sw.Stop();
                Log($"PlaylistService async startup finished; playlists={Playlists.Count}; totalTracks={TotalTrackCount}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
            }
        }, operationName: "PlaylistServiceInitializeAsync").ConfigureAwait(false);

        if (!result.Succeeded)
            _initialized = true;
    }

    /// <summary>Synchronously reloads all <c>.mcppl</c> playlists from <c>UserData\Playlists</c>.</summary>
    public static void ReloadFromUserData()
    {
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            Directory.CreateDirectory(FilePaths.PlaylistsDirectory);
            string[] files = Directory.GetFiles(FilePaths.PlaylistsDirectory, "*" + AppConstants.CustomPlaylistExtension)
                .OrderBy(static f => f, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            List<PlaylistDocument> loaded = new(files.Length);
            foreach (string file in files)
            {
                try
                {
                    loaded.Add(LoadMcppl(file, verifyExistsNow: false));
                }
                catch (Exception ex)
                {
                    Log($"Failed loading playlist; file={Path.GetFileName(file)}; error={ex}", isRun: IsLogEnabled);
                }
            }

            lock (PlaylistsLock)
            {
                _playlists.Clear();
                _playlists.AddRange(loaded);
                UpdatePlaylistsSnapshotUnderLock();
            }

            if (Playlists.Count == 0)
            {
                var fav = CreatePlaylist("Favoriler", hotkeySlot: 1);
                Log($"Created default playlist '{fav.Name}'", isRun: IsLogEnabled);
            }

            EnsureActivePlaylistValid();
            NotifyChanged();
            NotifySelectionChanged();
            _ = VerifyLoadedPlaylistsMissingInBackgroundAsync();
        }
        finally
        {
            sw.Stop();
            Log($"ReloadFromUserData finished; playlists={Playlists.Count}; totalTracks={TotalTrackCount}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    static async Task StreamReloadFromUserDataAsync(bool verifyExistsNow)
    {
        await Task.Run(() =>
        {
            Directory.CreateDirectory(FilePaths.PlaylistsDirectory);
            string[] files = Directory.GetFiles(FilePaths.PlaylistsDirectory, "*" + AppConstants.CustomPlaylistExtension)
                .OrderBy(static f => f, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            lock (PlaylistsLock)
            {
                _playlists.Clear();
                UpdatePlaylistsSnapshotUnderLock();
            }

            string savedActiveId = Settings.LastActivePlaylistId.Value;

            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                try
                {
                    var doc = LoadMcppl(file, verifyExistsNow);
                    bool setAsActive = false;
                    lock (PlaylistsLock)
                    {
                        _playlists.Add(doc);
                        UpdatePlaylistsSnapshotUnderLock();
                        if (ActivePlaylist is null ||
                            (!string.IsNullOrWhiteSpace(savedActiveId) && string.Equals(doc.Id, savedActiveId, StringComparison.OrdinalIgnoreCase)))
                        {
                            ActivePlaylist = doc;
                            setAsActive = true;
                        }
                    }

                    NotifyChanged();
                    if (setAsActive)
                        NotifySelectionChanged();
                }
                catch (Exception ex)
                {
                    Log($"Failed streaming playlist load; file={Path.GetFileName(file)}; error={ex}", isRun: IsLogEnabled);
                }
            }

            if (Playlists.Count == 0)
            {
                var fav = CreatePlaylist("Favoriler", hotkeySlot: 1);
                Log($"Created default playlist '{fav.Name}'", isRun: IsLogEnabled);
            }

            EnsureActivePlaylistValid();
            NotifyChanged();
            NotifySelectionChanged();
        }).ConfigureAwait(false);
    }

    static Task VerifyLoadedPlaylistsMissingInBackgroundAsync() =>
        RunSafelyAsync(async _ =>
        {
            Stopwatch sw = Stopwatch.StartNew();
            int checkedTracks = 0;
            int missingDetected = 0;
            int relocatedPortable = 0;

            try
            {
                var playlists = Playlists;
                for (int pi = 0; pi < playlists.Count; pi++)
                {
                    var pl = playlists[pi];
                    string baseDir = string.IsNullOrWhiteSpace(pl.FilePath)
                        ? string.Empty
                        : (Path.GetDirectoryName(Path.GetFullPath(pl.FilePath)) ?? string.Empty);

                    var tracks = pl.GetTracksSnapshot();
                    bool changedInChunk = false;

                    for (int ti = 0; ti < tracks.Length; ti++)
                    {
                        var track = tracks[ti];
                        checkedTracks++;

                        bool exists = !string.IsNullOrWhiteSpace(track.FilePath) && File.Exists(track.FilePath);
                        if (!exists && !string.IsNullOrWhiteSpace(track.PortableRelativePath) && !string.IsNullOrEmpty(baseDir))
                        {
                            try
                            {
                                string candidate = Path.GetFullPath(Path.Combine(baseDir, track.PortableRelativePath));
                                if (File.Exists(candidate))
                                {
                                    pl.NotifyTrackRelocated(track, candidate);
                                    exists = true;
                                    relocatedPortable++;
                                    changedInChunk = true;
                                }
                            }
                            catch (Exception ex)
                            {
                                Log($"Deferred relative path probe skipped; rel={track.PortableRelativePath}; error={ex.Message}", isRun: IsLogEnabled);
                            }
                        }

                        if (!exists)
                            missingDetected++;

                        if (pl.UpdateTrackMissingState(track, isMissing: !exists))
                            changedInChunk = true;

                        if (ti > 0 && ti % MissingVerifyBatchSize == 0)
                        {
                            if (changedInChunk)
                            {
                                changedInChunk = false;
                                NotifyChanged();
                            }
                            await Task.Yield();
                        }
                    }

                    if (changedInChunk)
                        NotifyChanged();
                }
            }
            finally
            {
                sw.Stop();
                Log($"Background missing-file verification finished; checkedTracks={checkedTracks}; missingDetected={missingDetected}; portableRelocated={relocatedPortable}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
            }
        }, operationName: "VerifyPlaylistsMissingInBackground");
    #endregion

    #region Playlist Ordering, Creation & Hotkeys
    /// <summary>Moves a playlist from <paramref name="fromIndex"/> to <paramref name="toIndex"/>.</summary>
    public static void MovePlaylist(int fromIndex, int toIndex)
    {
        bool moved = false;
        lock (PlaylistsLock)
        {
            if (fromIndex < 0 || fromIndex >= _playlists.Count)
                return;
            toIndex = Math.Clamp(toIndex, 0, _playlists.Count - 1);
            if (fromIndex == toIndex)
                return;
            var item = _playlists[fromIndex];
            _playlists.RemoveAt(fromIndex);
            _playlists.Insert(toIndex, item);
            UpdatePlaylistsSnapshotUnderLock();
            moved = true;
        }

        if (moved)
        {
            EnsureActivePlaylistValid();
            NotifyChanged();
            NotifySelectionChanged();
        }
    }

    /// <summary>Moves <paramref name="playlist"/> up or down by <paramref name="delta"/> positions.</summary>
    public static bool MovePlaylist(PlaylistDocument playlist, int delta)
    {
        bool moved = false;
        lock (PlaylistsLock)
        {
            int idx = _playlists.IndexOf(playlist);
            if (idx < 0)
                return false;
            int next = Math.Clamp(idx + delta, 0, _playlists.Count - 1);
            if (next == idx)
                return false;
            _playlists.RemoveAt(idx);
            _playlists.Insert(next, playlist);
            UpdatePlaylistsSnapshotUnderLock();
            moved = true;
        }

        if (moved)
            NotifyChanged();
        return moved;
    }

    /// <summary>Removes <paramref name="playlist"/> from the collection and deletes its backing <c>.mcppl</c> file off the UI thread, rolling back if disk deletion fails.</summary>
    public static bool DeletePlaylist(PlaylistDocument playlist)
    {
        if (Playlists.Count <= 1 || !Playlists.Contains(playlist))
            return false;

        PushLibraryUndo(string.Format(Strings.UndoDeleteSinglePlaylistFormat, playlist.Name));

        int removedIndex;
        lock (PlaylistsLock)
        {
            if (_playlists.Count <= 1)
                return false;
            removedIndex = _playlists.IndexOf(playlist);
            if (removedIndex < 0)
                return false;
            _playlists.RemoveAt(removedIndex);
            UpdatePlaylistsSnapshotUnderLock();
        }

        if (!string.IsNullOrWhiteSpace(playlist.FilePath))
        {
            PendingPlaylistSaves.TryRemove(playlist.FilePath, out _);
            QueueResilientPlaylistFileDelete(playlist, removedIndex);
        }

        if (ReferenceEquals(ActivePlaylist, playlist))
            SetActivePlaylist(Playlists.FirstOrDefault());
        NotifyChanged();
        return true;
    }

    /// <summary>Creates a new portable <c>.mcppl</c> playlist inside <c>UserData\Playlists</c>.</summary>
    /// <param name="name">Requested playlist name.</param>
    /// <param name="hotkeySlot">Optional 1..9 quick-assignment key slot.</param>
    /// <returns>Newly created <see cref="PlaylistDocument"/>.</returns>
    public static PlaylistDocument CreatePlaylist(string name, int? hotkeySlot = null)
    {
        Directory.CreateDirectory(FilePaths.PlaylistsDirectory);
        string cleanName = string.IsNullOrWhiteSpace(name) ? "Yeni Playlist" : name.Trim();
        string safeFile = SanitizeFileName(cleanName);
        string path = Path.Combine(FilePaths.PlaylistsDirectory, safeFile + AppConstants.CustomPlaylistExtension);
        int suffix = 2;
        while (File.Exists(path))
            path = Path.Combine(FilePaths.PlaylistsDirectory, $"{safeFile}_{suffix++}{AppConstants.CustomPlaylistExtension}");

        var doc = new PlaylistDocument
        {
            Name = cleanName,
            FilePath = path,
            HotkeySlot = hotkeySlot
        };

        if (_initialized)
            PushLibraryUndo(string.Format(Strings.UndoCreatePlaylistFormat, cleanName));

        List<PlaylistDocument> demoted = [];
        lock (PlaylistsLock)
        {
            if (hotkeySlot is >= 1 and <= 9)
            {
                foreach (var p in _playlists)
                {
                    if (p.HotkeySlot == hotkeySlot)
                    {
                        p.HotkeySlot = null;
                        p.TouchRevision();
                        demoted.Add(p);
                    }
                }
            }
            _playlists.Add(doc);
            UpdatePlaylistsSnapshotUnderLock();
        }

        foreach (var p in demoted)
            SchedulePlaylistSave(p);
        SchedulePlaylistSave(doc);
        NotifyChanged();
        return doc;
    }

    /// <summary>Renames <paramref name="playlist"/> and schedules an atomic save.</summary>
    public static void RenamePlaylist(PlaylistDocument playlist, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
            return;
        PushLibraryUndo(string.Format(Strings.UndoRenamePlaylistFormat, playlist.Name));
        playlist.Name = newName.Trim();
        playlist.TouchRevision();
        SchedulePlaylistSave(playlist);
        EnsureActivePlaylistValid();
        NotifyChanged();
        NotifySelectionChanged();
    }

    /// <summary>Assigns or clears a 1..9 hotkey slot on <paramref name="playlist"/>.</summary>
    public static void SetHotkeySlot(PlaylistDocument playlist, int? slot)
    {
        PushLibraryUndo(string.Format(Strings.UndoSlotChangeFormat, playlist.Name));
        if (slot is < 1 or > 9)
            slot = null;

        if (slot.HasValue)
        {
            foreach (var p in Playlists)
            {
                if (p.HotkeySlot == slot && !ReferenceEquals(p, playlist))
                {
                    p.HotkeySlot = null;
                    p.TouchRevision();
                    SchedulePlaylistSave(p);
                }
            }
        }

        playlist.HotkeySlot = slot;
        playlist.TouchRevision();
        SchedulePlaylistSave(playlist);
        EnsureActivePlaylistValid();
        NotifyChanged();
        NotifySelectionChanged();
    }

    /// <summary>Finds the playlist assigned to <paramref name="slot"/> (1..9), if any.</summary>
    public static PlaylistDocument? GetByHotkeySlot(int slot) =>
        Playlists.FirstOrDefault(p => p.HotkeySlot == slot);

    /// <summary>Assigns sequential hotkey slots [1..9] to the first 9 playlists in current order and clears the rest.</summary>
    public static int AutoAssignHotkeySlots()
    {
        var snapshot = Playlists;
        int assigned = 0;
        for (int i = 0; i < snapshot.Count; i++)
        {
            int? target = i < 9 ? i + 1 : null;
            if (snapshot[i].HotkeySlot != target)
            {
                snapshot[i].HotkeySlot = target;
                snapshot[i].TouchRevision();
                SchedulePlaylistSave(snapshot[i]);
            }
            if (target.HasValue)
                assigned++;
        }
        NotifyChanged();
        NotifySelectionChanged();
        return assigned;
    }

    /// <summary>Sorts the playlist list by hotkey slot, alphabetical name, track count, total duration, play count, ratings, or missing tracks.</summary>
    public static void SortPlaylists(string mode)
    {
        PushLibraryUndo(Strings.UndoSortPlaylists);
        lock (PlaylistsLock)
        {
            if (_playlists.Count <= 1)
                return;

            List<PlaylistDocument> sorted = mode switch
            {
                "name-asc" => [.. _playlists.OrderBy(static p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
                "count-desc" => [.. _playlists.OrderByDescending(static p => p.TrackCount).ThenBy(static p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
                "duration-desc" => [.. _playlists.OrderByDescending(static p => p.GetTracksSnapshot().Sum(static t => t.DurationSeconds > 0 ? t.DurationSeconds : 0)).ThenBy(static p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
                "plays-desc" => [.. _playlists.OrderByDescending(static p => p.GetTracksSnapshot().Sum(static t => t.PlayCount)).ThenBy(static p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
                "rated-desc" => [.. _playlists.OrderByDescending(static p => p.GetTracksSnapshot().Count(static t => t.Rating > 0)).ThenByDescending(static p => p.GetTracksSnapshot().Sum(static t => t.Rating)).ThenBy(static p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
                "missing-desc" => [.. _playlists.OrderByDescending(static p => p.MissingCount).ThenByDescending(static p => p.TrackCount).ThenBy(static p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
                _ => [.. _playlists.OrderBy(static p => p.HotkeySlot ?? 99).ThenBy(static p => p.Name, StringComparer.CurrentCultureIgnoreCase)]
            };
            _playlists.Clear();
            _playlists.AddRange(sorted);
            UpdatePlaylistsSnapshotUnderLock();
        }
        NotifyChanged();
    }
    #endregion

    #region Bounded Background GUID Worker Channel
    static void EnsureGuidStampWorkersStarted()
    {
        if (Interlocked.Exchange(ref _guidWorkersStarted, 1) != 0)
            return;

        for (int workerId = 0; workerId < GuidStampConcurrency; workerId++)
        {
            int capturedId = workerId + 1;
            _ = Task.Run(() => RunGuidStampWorkerLoopAsync(capturedId));
        }
    }

    static Task RunGuidStampWorkerLoopAsync(int workerId) =>
        RunSafelyAsync(async _token =>
        {
            await foreach (var (playlist, track) in GuidStampChannel.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(track.FilePath))
                        continue;

                    if (!File.Exists(track.FilePath))
                    {
                        if (playlist.UpdateTrackMissingState(track, isMissing: true))
                            ScheduleCoalescedIdentityUiNotify(track.FilePath);
                        continue;
                    }

                    if (track.IsMissing)
                        playlist.UpdateTrackMissingState(track, isMissing: false);

                    _ = track.EnsureFileSizeCached();

                    if (!Settings.AutoStampGuid.Value)
                        continue;

                    bool isCurrentlyOpen = string.Equals(AudioEngine.CurrentTrack?.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase);
                    string? stamped = TrackIdentityService.EnsureTrackGuid(track, writeCommentTag: !isCurrentlyOpen, notifyUi: false);
                    if (!string.IsNullOrEmpty(stamped))
                    {
                        playlist.RegisterStampedGuid(track, stamped);
                        SchedulePlaylistSave(playlist);
                        ScheduleCoalescedIdentityUiNotify(track.FilePath);
                    }
                }
                catch (Exception ex)
                {
                    Log($"GUID stamp worker #{workerId} item failed; file={track.FileName}; error={ex}", isRun: IsLogEnabled);
                }
            }
        }, operationName: $"GuidStampWorker{workerId}");

    static void EnqueueGuidStamp(PlaylistDocument playlist, TrackItem track)
    {
        if (!Settings.AutoStampGuid.Value || string.IsNullOrWhiteSpace(track.FilePath))
            return;
        EnsureGuidStampWorkersStarted();
        GuidStampChannel.Writer.TryWrite((playlist, track));
    }

    internal static void EnqueueGuidStampRange(PlaylistDocument playlist, IReadOnlyList<TrackItem> tracks)
    {
        if (!Settings.AutoStampGuid.Value || tracks.Count == 0)
            return;
        EnsureGuidStampWorkersStarted();
        for (int i = 0; i < tracks.Count; i++)
        {
            var t = tracks[i];
            if (!string.IsNullOrWhiteSpace(t.FilePath))
                GuidStampChannel.Writer.TryWrite((playlist, t));
        }
    }

    static void ScheduleCoalescedIdentityUiNotify(string filePath)
    {
        lock (IdentityUiTimerLock)
        {
            _pendingIdentityUiPath = filePath;
            _identityUiNotifyTimer ??= new Timer(static _ => FlushIdentityUiNotify(), null, Timeout.Infinite, Timeout.Infinite);
            _identityUiNotifyTimer.Change(IdentityUiCoalesceMs, Timeout.Infinite);
        }
    }

    static void FlushIdentityUiNotify()
    {
        string? path;
        lock (IdentityUiTimerLock)
        {
            path = _pendingIdentityUiPath;
            _pendingIdentityUiPath = null;
        }

        Interlocked.Increment(ref _playlistsRevision);
        if (!string.IsNullOrEmpty(path))
            Events.MainEvents.NotifyTrackIdentityUpdated(path);
        NotifyChanged();
    }
    #endregion

    #region Fast Track Addition & Live 35 FPS Streaming Ingestion
    static TrackItem PrepareTrackForPlaylist(TrackItem source, bool? knownMissing = null)
    {
        var clone = CloneTrackItem(source, forceMissing: knownMissing);
        clone.TrackGuid ??= TrackIdentityService.TryGetIndexedGuid(clone.FilePath);
        return clone;
    }

    /// <summary>
    /// Adds a single track to <paramref name="playlist"/> in <c>O(1)</c> time, queues background GUID stamping on the bounded channel,
    /// and schedules a coalesced background <c>.mcppl</c> save with zero synchronous disk writes on the UI thread.
    /// </summary>
    public static bool AddTrack(PlaylistDocument playlist, TrackItem track, bool preventDuplicates = true)
    {
        string? candidateGuid = track.TrackGuid ?? TrackIdentityService.TryGetIndexedGuid(track.FilePath);
        if (preventDuplicates && playlist.ContainsPathOrGuid(track.FilePath, candidateGuid))
            return false;

        var clone = PrepareTrackForPlaylist(track);
        clone.TrackGuid = candidateGuid;
        PushUndo(playlist, string.Format(Strings.UndoAddTrackFormat, playlist.Name));
        if (!playlist.TryAddTrack(clone, preventDuplicates))
            return false;

        SchedulePlaylistSave(playlist);
        SyncIfEphemeral(playlist);
        NotifyChanged();
        EnqueueGuidStamp(playlist, clone);
        return true;
    }

    /// <summary>
    /// Adds a batch of tracks to <paramref name="playlist"/> under a single lock with <c>O(1)</c> duplicate checks,
    /// one coalesced save schedule, one UI notification, and bounded background GUID stamping.
    /// </summary>
    public static int AddTracks(PlaylistDocument playlist, IEnumerable<TrackItem> tracks, bool preventDuplicates = true)
    {
        List<TrackItem> prepared = [];
        foreach (var t in tracks)
        {
            if (t is null)
                continue;
            string? candidateGuid = t.TrackGuid ?? TrackIdentityService.TryGetIndexedGuid(t.FilePath);
            if (preventDuplicates && playlist.ContainsPathOrGuid(t.FilePath, candidateGuid))
                continue;

            var clone = PrepareTrackForPlaylist(t);
            clone.TrackGuid = candidateGuid;
            prepared.Add(clone);
        }

        if (prepared.Count == 0)
            return 0;

        PushUndo(playlist, string.Format(Strings.UndoAddTracksCountFormat, prepared.Count, playlist.Name));
        List<TrackItem> addedItems = new(prepared.Count);
        int added = playlist.AddTrackRange(prepared, preventDuplicates, addedItems);
        if (added > 0)
        {
            SchedulePlaylistSave(playlist);
            SyncIfEphemeral(playlist);
            NotifyChanged();
            EnqueueGuidStampRange(playlist, addedItems);
        }
        return added;
    }

    /// <summary>Streams all supported audio files from <paramref name="paths"/> into <paramref name="playlist"/> on a background thread.</summary>
    /// <param name="playlist">Target playlist receiving discovered tracks.</param>
    /// <param name="paths">Dropped or picked file and folder paths.</param>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>Final <see cref="StreamingIngestProgress"/> summary.</returns>
    public static Task<StreamingIngestProgress> AddPathsStreamingAsync(
        PlaylistDocument playlist,
        IEnumerable<string> paths,
        CancellationToken ct = default) =>
        IngestPathsStreamingAsync([.. paths], playlist, onFirstPlayableTrack: null, ct);

    /// <summary>
    /// Enumerates dropped or picked files, folders, and external playlists entirely off the UI thread while streaming
    /// discovered <see cref="TrackItem"/> batches into the UI every ~28ms (~35 FPS) with immediate first-item display.
    /// </summary>
    /// <param name="paths">Input file or folder paths.</param>
    /// <param name="targetPlaylist">Destination playlist (defaults to <see cref="ActivePlaylist"/> or <c>Favoriler</c>).</param>
    /// <param name="onFirstPlayableTrack">Optional callback invoked as soon as the first audio track is ready.</param>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>Completed <see cref="StreamingIngestProgress"/> metrics.</returns>
    public static async Task<StreamingIngestProgress> IngestPathsStreamingAsync(
        IReadOnlyList<string> paths,
        PlaylistDocument? targetPlaylist = null,
        Action<TrackItem>? onFirstPlayableTrack = null,
        CancellationToken ct = default,
        bool importNestedPlaylists = false,
        bool skipAllPlaylistFiles = false)
    {
        if (paths is null || paths.Count == 0)
            return default;

        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        PlaylistDocument target = targetPlaylist
            ?? ActivePlaylist
            ?? Playlists.FirstOrDefault()
            ?? CreatePlaylist("Favoriler", hotkeySlot: 1);

        Interlocked.Increment(ref _activeStreamingJobs);
        using var ingestCts = ct.CanBeCanceled
            ? CancellationTokenSource.CreateLinkedTokenSource(ct)
            : new CancellationTokenSource();
        lock (BulkOperationLock) { _activeIngestCts = ingestCts; }
        CancellationToken linkedCt = ingestCts.Token;

        Stopwatch totalSw = Stopwatch.StartNew();
        Log($"Streaming ingestion started; inputCount={paths.Count}; targetPlaylist={target.Name}", isRun: IsLogEnabled);

        int discovered = 0;
        int totalAdded = 0;
        int skippedDuplicates = 0;
        int importedPlaylists = 0;

        PublishIngestProgress(new StreamingIngestProgress(true, target.Name, 0, 0, 0, 0));

        try
        {
            await Task.Run(() =>
            {
                List<TrackItem> pendingBatch = new(StreamingMaxBatchSize);
                List<TrackItem> addedCollector = new(StreamingMaxBatchSize);
                Stopwatch flushSw = Stopwatch.StartNew();
                bool firstItemFlushed = false;
                bool firstPlayableInvoked = false;
                bool undoRecorded = false;

                var enumOpts = new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.System
                };

                void FlushPendingBatch()
                {
                    if (pendingBatch.Count == 0)
                        return;

                    if (!undoRecorded)
                    {
                        PushUndo(target, string.Format(Strings.UndoStreamAddFormat, target.Name));
                        undoRecorded = true;
                    }

                    addedCollector.Clear();
                    int batchInputCount = pendingBatch.Count;
                    int batchAdded = target.AddTrackRange(pendingBatch, preventDuplicates: true, addedCollector);
                    pendingBatch.Clear();

                    totalAdded += batchAdded;
                    skippedDuplicates += Math.Max(0, batchInputCount - batchAdded);

                    if (batchAdded > 0)
                    {
                        SchedulePlaylistSave(target);
                        SyncIfEphemeral(target);
                        EnqueueGuidStampRange(target, addedCollector);
                        if (!firstPlayableInvoked && onFirstPlayableTrack is not null && addedCollector.Count > 0)
                        {
                            firstPlayableInvoked = true;
                            TryInvokeFirstPlayable(onFirstPlayableTrack, addedCollector[0]);
                        }
                    }

                    PublishIngestProgress(new StreamingIngestProgress(
                        IsActive: true,
                        TargetPlaylistName: target.Name,
                        DiscoveredCount: discovered,
                        AddedCount: totalAdded,
                        SkippedDuplicateCount: skippedDuplicates,
                        ImportedPlaylistCount: importedPlaylists));
                    NotifyChanged();
                    flushSw.Restart();
                }

                void HandleCandidateAudioFile(string fullPath, long knownSizeBytes)
                {
                    discovered++;
                    string? indexedGuid = TrackIdentityService.TryGetIndexedGuid(fullPath);
                    if (target.ContainsPathOrGuid(fullPath, indexedGuid))
                    {
                        skippedDuplicates++;
                        if (!firstPlayableInvoked && onFirstPlayableTrack is not null)
                        {
                            int existingIdx = target.FindTrackIndex(fullPath, indexedGuid);
                            var existingTrack = existingIdx >= 0 && existingIdx < target.GetTracksSnapshot().Length
                                ? target.GetTracksSnapshot()[existingIdx]
                                : TrackItem.FromFilePath(fullPath, knownSizeBytes);
                            firstPlayableInvoked = true;
                            TryInvokeFirstPlayable(onFirstPlayableTrack, existingTrack);
                        }

                        if (flushSw.ElapsedMilliseconds >= StreamingFlushIntervalMs)
                        {
                            PublishIngestProgress(new StreamingIngestProgress(true, target.Name, discovered, totalAdded, skippedDuplicates, importedPlaylists));
                            flushSw.Restart();
                        }
                        return;
                    }

                    var item = TrackItem.FromFilePath(fullPath, knownSizeBytes);
                    item.TrackGuid = indexedGuid;
                    item.IsMissing = false;
                    pendingBatch.Add(item);

                    if (!firstItemFlushed)
                    {
                        firstItemFlushed = true;
                        FlushPendingBatch();
                        return;
                    }

                    if (flushSw.ElapsedMilliseconds >= StreamingFlushIntervalMs || pendingBatch.Count >= StreamingMaxBatchSize)
                        FlushPendingBatch();
                }

                for (int i = 0; i < paths.Count; i++)
                {
                    if (linkedCt.IsCancellationRequested)
                        break;

                    string rawPath = paths[i];
                    if (string.IsNullOrWhiteSpace(rawPath))
                        continue;

                    try
                    {
                        if (Directory.Exists(rawPath))
                        {
                            var dirInfo = new DirectoryInfo(rawPath);
                            foreach (FileInfo fi in dirInfo.EnumerateFiles("*", enumOpts))
                            {
                                if (linkedCt.IsCancellationRequested)
                                    break;

                                string ext = fi.Extension;
                                if (skipAllPlaylistFiles && ExcludedShellPlaylistExtensions.Contains(ext))
                                    continue;

                                if (SupportedPlaylistExtensions.Contains(ext))
                                {
                                    if (!importNestedPlaylists || skipAllPlaylistFiles)
                                    {
                                        // Dropping a folder into a playlist adds only audio files; never silently import nested .m3u8/.pls playlists.
                                        continue;
                                    }

                                    FlushPendingBatch();
                                    try
                                    {
                                        var imported = ImportExternalPlaylist(fi.FullName);
                                        SetActivePlaylist(imported);
                                        importedPlaylists++;
                                        PublishIngestProgress(new StreamingIngestProgress(true, target.Name, discovered, totalAdded, skippedDuplicates, importedPlaylists));
                                    }
                                    catch (Exception plEx)
                                    {
                                        Log($"Streaming playlist import skipped; file={fi.Name}; error={plEx.Message}", isRun: IsLogEnabled);
                                    }
                                    continue;
                                }

                                if (FormatCatalog.IsSupportedAudioFile(fi.Name))
                                    HandleCandidateAudioFile(fi.FullName, Math.Max(0L, fi.Length));
                            }
                        }
                        else if (File.Exists(rawPath))
                        {
                            string ext = Path.GetExtension(rawPath);
                            if (skipAllPlaylistFiles && (ExcludedShellPlaylistExtensions.Contains(ext) || SupportedPlaylistExtensions.Contains(ext)))
                                continue;

                            if (SupportedPlaylistExtensions.Contains(ext))
                            {
                                FlushPendingBatch();
                                try
                                {
                                    using var _plUndo = BeginUndoBatch(string.Format(Strings.UndoImportPlaylistFormat, Path.GetFileNameWithoutExtension(rawPath)));
                                    var imported = ImportExternalPlaylist(rawPath);
                                    SetActivePlaylist(imported);
                                    importedPlaylists++;
                                    PublishIngestProgress(new StreamingIngestProgress(true, target.Name, discovered, totalAdded, skippedDuplicates, importedPlaylists));
                                }
                                catch (Exception plEx)
                                {
                                    Log($"Dropped playlist import failed; file={Path.GetFileName(rawPath)}; error={plEx.Message}", isRun: IsLogEnabled);
                                }
                            }
                            else if (FormatCatalog.IsSupportedAudioFile(rawPath))
                            {
                                long len = 0;
                                try { len = Math.Max(0L, new FileInfo(rawPath).Length); }
                                catch (Exception sizeEx) { Log($"Audio file size probe skipped; file={Path.GetFileName(rawPath)}; error={sizeEx.Message}", isRun: IsLogEnabled); }
                                HandleCandidateAudioFile(rawPath, len);
                            }
                        }
                    }
                    catch (Exception pathEx)
                    {
                        Log($"Streaming path enumeration failed; path={rawPath}; error={pathEx}", isRun: IsLogEnabled);
                    }
                }

                FlushPendingBatch();
            }, CancellationToken.None).ConfigureAwait(false);

            if (totalAdded > 0 && !linkedCt.IsCancellationRequested)
                _ = EnrichPlaylistMetadataAsync(target);

            return new StreamingIngestProgress(false, target.Name, discovered, totalAdded, skippedDuplicates, importedPlaylists);
        }
        finally
        {
            lock (BulkOperationLock)
            {
                if (ReferenceEquals(_activeIngestCts, ingestCts))
                    _activeIngestCts = null;
            }
            totalSw.Stop();
            bool stillActive = Interlocked.Decrement(ref _activeStreamingJobs) > 0;
            var finalState = new StreamingIngestProgress(stillActive, target.Name, discovered, totalAdded, skippedDuplicates, importedPlaylists);
            PublishIngestProgress(finalState);
            NotifyChanged();
            Log($"Streaming ingestion finished; target={target.Name}; discovered={discovered}; added={totalAdded}; duplicates={skippedDuplicates}; importedPlaylists={importedPlaylists}; elapsedMs={totalSw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    static void TryInvokeFirstPlayable(Action<TrackItem> callback, TrackItem track)
    {
        try
        {
            callback(track);
        }
        catch (Exception ex)
        {
            Log($"onFirstPlayableTrack callback failed; file={track.FileName}; error={ex}", isRun: IsLogEnabled);
        }
    }

    static void PublishIngestProgress(StreamingIngestProgress progress)
    {
        CurrentIngestProgress = progress;
        Interlocked.Increment(ref _playlistsRevision);
        try
        {
            IngestProgressChanged?.Invoke(progress);
        }
        catch (Exception ex)
        {
            Log($"IngestProgressChanged handler failed; error={ex}", isRun: IsLogEnabled);
        }
    }
    #endregion

    #region Track Removal, Reordering, Deduplication & Sorting
    /// <summary>Removes the track at <paramref name="index"/> from <paramref name="playlist"/> (undoable via <c>Ctrl+Z</c>).</summary>
    public static void RemoveTrackAt(PlaylistDocument playlist, int index)
    {
        var snap = playlist.GetTracksSnapshot();
        if (index < 0 || index >= snap.Length)
            return;

        PushUndo(playlist, Strings.UndoRemoveTrack);
        var removed = playlist.RemoveTrackAtIndex(index);
        if (removed is null)
            return;

        lock (SelectionLock)
        {
            if (_selectedTracks.Remove(removed))
            {
                if (ReferenceEquals(SelectedTrack, removed))
                    SelectedTrack = _selectedTracks.FirstOrDefault();
                Volatile.Write(ref _selectedTracksSnapshot, [.. _selectedTracks]);
            }
        }

        SchedulePlaylistSave(playlist);
        SyncIfEphemeral(playlist);
        EnsureActivePlaylistValid();
        NotifyChanged();
        NotifySelectionChanged();
    }

    /// <summary>Removes all <paramref name="targets"/> from <paramref name="playlist"/> in one atomic batch.</summary>
    public static int RemoveTracks(PlaylistDocument playlist, IEnumerable<TrackItem> targets)
    {
        HashSet<TrackItem> set = [.. targets];
        if (set.Count == 0)
            return 0;

        PushUndo(playlist, string.Format(Strings.UndoRemoveTracksFormat, set.Count));
        int removed = playlist.RemoveWhere(set.Contains);
        if (removed > 0)
        {
            lock (SelectionLock)
            {
                foreach (var t in set)
                    _selectedTracks.Remove(t);
                if (SelectedTrack is not null && set.Contains(SelectedTrack))
                    SelectedTrack = _selectedTracks.FirstOrDefault();
                Volatile.Write(ref _selectedTracksSnapshot, [.. _selectedTracks]);
            }
            SchedulePlaylistSave(playlist);
            SyncIfEphemeral(playlist);
            NotifyChanged();
            NotifySelectionChanged();
        }
        return removed;
    }

    /// <summary>Moves a track within <paramref name="playlist"/> from <paramref name="fromIndex"/> to <paramref name="toIndex"/>.</summary>
    public static void MoveTrack(PlaylistDocument playlist, int fromIndex, int toIndex)
    {
        var snap = playlist.GetTracksSnapshot();
        if (fromIndex < 0 || fromIndex >= snap.Length)
            return;
        toIndex = Math.Clamp(toIndex, 0, snap.Length - 1);
        if (fromIndex == toIndex)
            return;

        PushUndo(playlist, Strings.UndoReorderTrack);
        if (!playlist.MoveTrackIndex(fromIndex, toIndex))
            return;

        SchedulePlaylistSave(playlist);
        SyncIfEphemeral(playlist);
        EnsureActivePlaylistValid();
        NotifyChanged();
        NotifySelectionChanged();
    }

    /// <summary>Moves <paramref name="tracks"/> to the top or bottom edge of <paramref name="playlist"/>.</summary>
    public static bool MoveTracksToEdge(PlaylistDocument playlist, IEnumerable<TrackItem> tracks, bool toTop)
    {
        HashSet<TrackItem> targetSet = [.. tracks];
        var current = playlist.GetTracksSnapshot();
        if (targetSet.Count == 0 || current.Length < 2)
            return false;

        var moving = current.Where(targetSet.Contains).ToList();
        if (moving.Count == 0 || moving.Count == current.Length)
            return false;
        var remaining = current.Where(t => !targetSet.Contains(t)).ToList();
        List<TrackItem> nextOrder = toTop ? [.. moving, .. remaining] : [.. remaining, .. moving];
        if (nextOrder.SequenceEqual(current))
            return false;

        PushUndo(playlist, toTop ? Strings.UndoMoveToTop : Strings.UndoMoveToBottom);
        playlist.ReplaceTracks(nextOrder);
        SchedulePlaylistSave(playlist);
        SyncIfEphemeral(playlist);
        NotifyChanged();
        return true;
    }

    /// <summary>Removes duplicate tracks (by path or GUID) from <paramref name="playlist"/>.</summary>
    public static int RemoveDuplicates(PlaylistDocument playlist)
    {
        Stopwatch sw = Stopwatch.StartNew();
        int removed = 0;
        try
        {
            var current = playlist.GetTracksSnapshot();
            HashSet<string> seenPaths = new(StringComparer.OrdinalIgnoreCase);
            HashSet<string> seenGuids = new(StringComparer.OrdinalIgnoreCase);
            List<TrackItem> unique = new(current.Length);

            for (int i = 0; i < current.Length; i++)
            {
                var t = current[i];
                bool dupPath = !seenPaths.Add(t.FilePath);
                bool dupGuid = !string.IsNullOrWhiteSpace(t.TrackGuid) && !seenGuids.Add(t.TrackGuid);
                if (dupPath || dupGuid)
                {
                    removed++;
                    continue;
                }
                unique.Add(t);
            }

            if (removed > 0)
            {
                PushUndo(playlist, Strings.UndoDeduplicate);
                playlist.ReplaceTracks(unique);
                SchedulePlaylistSave(playlist);
                NotifyChanged();
            }
            return removed;
        }
        finally
        {
            sw.Stop();
            Log($"RemoveDuplicates finished; playlist={playlist.Name}; removed={removed}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Asynchronously removes duplicate tracks from <paramref name="playlist"/> off the UI thread.</summary>
    public static Task<int> RemoveDuplicatesAsync(PlaylistDocument playlist, CancellationToken ct = default) =>
        Task.Run(() => RemoveDuplicates(playlist), ct);

    /// <summary>Removes duplicate tracks across all playlists, recording Undo snapshots for each modified list.</summary>
    public static (int PlaylistsCleaned, int TotalRemoved) RemoveDuplicatesAllPlaylists()
    {
        Stopwatch sw = Stopwatch.StartNew();
        int lists = 0;
        int total = 0;
        try
        {
            foreach (var pl in Playlists)
            {
                int n = RemoveDuplicates(pl);
                if (n > 0)
                {
                    lists++;
                    total += n;
                }
            }
            return (lists, total);
        }
        finally
        {
            sw.Stop();
            Log($"RemoveDuplicatesAllPlaylists finished; playlistsCleaned={lists}; totalRemoved={total}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Asynchronously removes duplicate tracks across all playlists off the UI thread.</summary>
    public static Task<(int PlaylistsCleaned, int TotalRemoved)> RemoveDuplicatesAllPlaylistsAsync(CancellationToken ct = default) =>
        Task.Run(RemoveDuplicatesAllPlaylists, ct);

    /// <summary>Sorts tracks inside <paramref name="playlist"/> according to <paramref name="sortKey"/>.</summary>
    public static void SortTracks(PlaylistDocument playlist, string sortKey)
    {
        var current = playlist.GetTracksSnapshot();
        if (current.Length <= 1)
            return;

        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            PushUndo(playlist, sortKey switch { "shuffle" => Strings.UndoShufflePlaylist, "reverse" => Strings.UndoReversePlaylist, _ => Strings.UndoSortPlaylist });
            List<TrackItem> sorted = sortKey switch
            {
                "title-asc" => [.. current.OrderBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "title-desc" => [.. current.OrderByDescending(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "artist" => [.. current.OrderBy(static t => string.IsNullOrWhiteSpace(t.Artist) ? "\uFFFF" : t.Artist, StringComparer.CurrentCultureIgnoreCase).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "artist-desc" => [.. current.OrderByDescending(static t => t.Artist ?? string.Empty, StringComparer.CurrentCultureIgnoreCase).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "format" => [.. current.OrderBy(static t => t.FormatBadge, StringComparer.OrdinalIgnoreCase).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "format-desc" => [.. current.OrderByDescending(static t => t.FormatBadge, StringComparer.OrdinalIgnoreCase).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "category" => [.. current.OrderBy(static t => t.Category).ThenBy(static t => t.FormatBadge, StringComparer.OrdinalIgnoreCase).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "category-desc" => [.. current.OrderByDescending(static t => t.Category).ThenBy(static t => t.FormatBadge, StringComparer.OrdinalIgnoreCase).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "folder" => [.. current.OrderBy(static t => t.FolderName, StringComparer.CurrentCultureIgnoreCase).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "folder-desc" => [.. current.OrderByDescending(static t => t.FolderName, StringComparer.CurrentCultureIgnoreCase).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "plays" => [.. current.OrderByDescending(static t => t.PlayCount).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "plays-asc" => [.. current.OrderBy(static t => t.PlayCount).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "rating" => [.. current.OrderByDescending(static t => t.Rating).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "rating-asc" => [.. current.OrderBy(static t => t.Rating).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "duration" => [.. current.OrderByDescending(static t => t.DurationSeconds).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "duration-asc" => [.. current.OrderBy(static t => t.DurationSeconds <= 0 ? double.MaxValue : t.DurationSeconds).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "size-desc" => [.. current.OrderByDescending(GetTrackFileLength).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "size-asc" => [.. current.OrderBy(static t => GetTrackFileLength(t) is var l && l < 0 ? long.MaxValue : l).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "date-desc" => [.. current.OrderByDescending(GetTrackLastWriteTicks).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "date-asc" => [.. current.OrderBy(static t => GetTrackLastWriteTicks(t) is var d && d <= 0 ? long.MaxValue : d).ThenBy(static t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
                "shuffle" => ShuffleArray(current),
                "reverse" => [.. current.AsEnumerable().Reverse()],
                _ => [.. current]
            };

            playlist.ReplaceTracks(sorted);
            SchedulePlaylistSave(playlist);
            SyncIfEphemeral(playlist);
            NotifyChanged();
        }
        finally
        {
            sw.Stop();
            Log($"SortTracks finished; playlist={playlist.Name}; sortKey={sortKey}; count={current.Length}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Asynchronously sorts tracks inside <paramref name="playlist"/> off the UI thread (ideal for size/date/6,000+ track sorts).</summary>
    public static Task SortTracksAsync(PlaylistDocument playlist, string sortKey, CancellationToken ct = default) =>
        Task.Run(() => SortTracks(playlist, sortKey), ct);

    static long GetTrackFileLength(TrackItem t)
    {
        if (t.IsMissing || string.IsNullOrWhiteSpace(t.FilePath))
            return -1;
        if (t.FileSizeBytes > 0)
            return t.FileSizeBytes;
        long cached = t.EnsureFileSizeCached();
        return cached > 0 ? cached : -1;
    }

    internal static long GetTrackLastWriteTicks(TrackItem t)
    {
        if (t.IsMissing || string.IsNullOrWhiteSpace(t.FilePath))
            return 0;
        try
        {
            return File.Exists(t.FilePath) ? File.GetLastWriteTimeUtc(t.FilePath).Ticks : 0;
        }
        catch
        {
            return 0;
        }
    }

    internal static List<TrackItem> ShuffleArray(IReadOnlyList<TrackItem> src)
    {
        List<TrackItem> copy = [.. src];
        RandomNumberGenerator.Shuffle(CollectionsMarshal.AsSpan(copy));
        return copy;
    }

    /// <summary>Removes tracks missing on disk from <paramref name="playlist"/> (undoable via <c>Ctrl+Z</c>).</summary>
    public static int RemoveMissingTracks(PlaylistDocument playlist)
    {
        var current = playlist.GetTracksSnapshot();
        HashSet<TrackItem> missingSet = [];
        for (int i = 0; i < current.Length; i++)
        {
            var t = current[i];
            if (t.IsMissing || string.IsNullOrWhiteSpace(t.FilePath) || !File.Exists(t.FilePath))
                missingSet.Add(t);
        }

        if (missingSet.Count == 0)
            return 0;

        PushUndo(playlist, Strings.UndoRemoveMissing);
        int removed = playlist.RemoveWhere(missingSet.Contains);
        if (removed > 0)
        {
            SchedulePlaylistSave(playlist);
            NotifyChanged();
        }
        return removed;
    }

    /// <summary>Asynchronously removes missing tracks from <paramref name="playlist"/> off the UI thread.</summary>
    public static Task<int> RemoveMissingTracksAsync(PlaylistDocument playlist, CancellationToken ct = default) =>
        Task.Run(() => RemoveMissingTracks(playlist), ct);

    /// <summary>Removes missing tracks across all playlists, recording Undo snapshots for each modified list.</summary>
    public static (int PlaylistsCleaned, int TotalRemoved) RemoveMissingAllPlaylists()
    {
        Stopwatch sw = Stopwatch.StartNew();
        int lists = 0;
        int total = 0;
        try
        {
            foreach (var pl in Playlists)
            {
                int n = RemoveMissingTracks(pl);
                if (n > 0)
                {
                    lists++;
                    total += n;
                }
            }
            return (lists, total);
        }
        finally
        {
            sw.Stop();
            Log($"RemoveMissingAllPlaylists finished; playlistsCleaned={lists}; totalRemoved={total}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Asynchronously removes missing tracks across all playlists off the UI thread.</summary>
    public static Task<(int PlaylistsCleaned, int TotalRemoved)> RemoveMissingAllPlaylistsAsync(CancellationToken ct = default) =>
        Task.Run(RemoveMissingAllPlaylists, ct);
    #endregion

    #region Curation, Smart Playlists & Folder Discovery
    /// <summary>Parses <c>Artist - Title</c> from a single track's filename and syncs across all matching playlist entries.</summary>
    public static bool ParseSingleTrackArtistFromFilename(TrackItem track)
    {
        string raw = Path.GetFileNameWithoutExtension(track.FilePath);
        int sep = raw.IndexOf(" - ", StringComparison.Ordinal);
        if (sep <= 0 || sep + 3 >= raw.Length)
            return false;
        string art = raw[..sep].Trim();
        string ttl = raw[(sep + 3)..].Trim();
        if (art.Length == 0 || ttl.Length == 0)
            return false;

        track.Artist = art;
        track.Title = ttl;
        track.RebuildSearchKey();

        foreach (var pl in Playlists)
        {
            if (!pl.ContainsTrack(track))
                continue;

            bool dirty = false;
            var tracks = pl.GetTracksSnapshot();
            for (int i = 0; i < tracks.Length; i++)
            {
                var t = tracks[i];
                if (!IsSameTrackIdentity(t, track))
                    continue;
                t.Artist = art;
                t.Title = ttl;
                t.RebuildSearchKey();
                dirty = true;
            }
            if (dirty)
            {
                pl.TouchRevision();
                SchedulePlaylistSave(pl);
            }
        }
        NotifyChanged();
        return true;
    }

    /// <summary>Parses <c>Artist - Title</c> filenames for tracks missing artist tags in <paramref name="playlist"/>.</summary>
    public static int ParseArtistsFromFilenames(PlaylistDocument playlist)
    {
        var tracks = playlist.GetTracksSnapshot();
        List<(TrackItem Track, string Artist, string Title)> updates = [];
        string[] seps = [" - ", " – ", " — "];

        for (int i = 0; i < tracks.Length; i++)
        {
            var t = tracks[i];
            if (!string.IsNullOrWhiteSpace(t.Artist))
                continue;
            string raw = Path.GetFileNameWithoutExtension(t.FilePath).Trim();
            if (raw.Length < 5)
                continue;

            string clean = LeadingTrackNumberRegex().Replace(raw, string.Empty).Trim();
            int sepIdx = -1;
            string usedSep = " - ";
            foreach (string s in seps)
            {
                int idx = clean.IndexOf(s, StringComparison.Ordinal);
                if (idx > 0)
                {
                    sepIdx = idx;
                    usedSep = s;
                    break;
                }
            }
            if (sepIdx <= 0)
                continue;

            string artist = clean[..sepIdx].Trim();
            string title = clean[(sepIdx + usedSep.Length)..].Trim();
            if (artist.Length >= 2 && title.Length >= 2 && !artist.All(char.IsDigit))
                updates.Add((t, artist, title));
        }

        if (updates.Count == 0)
            return 0;

        PushUndo(playlist, string.Format(Strings.UndoParseArtistTitleFormat, updates.Count));
        foreach (var (tr, art, ttl) in updates)
        {
            tr.Artist = art;
            tr.Title = ttl;
            tr.RebuildSearchKey();
        }
        playlist.TouchRevision();
        SchedulePlaylistSave(playlist);
        NotifyChanged();
        return updates.Count;
    }

    /// <summary>Copies all non-duplicate tracks from <paramref name="source"/> into <paramref name="target"/>.</summary>
    public static int CopyAllTracks(PlaylistDocument source, PlaylistDocument target)
    {
        if (ReferenceEquals(source, target))
            return 0;
        PushUndo(target, string.Format(Strings.UndoMergePlaylistFormat, source.Name));
        return AddTracks(target, source.GetTracksSnapshot(), preventDuplicates: true);
    }

    /// <summary>Duplicates <paramref name="source"/> into a new independent playlist.</summary>
    public static PlaylistDocument DuplicatePlaylist(PlaylistDocument source)
    {
        var copy = CreatePlaylist(EnsureUniquePlaylistName(string.Format(Strings.DuplicatePlaylistNameFormat, source.Name)));
        copy.ReplaceTracks([.. source.GetTracksSnapshot().Select(static t => CloneTrackItem(t))]);
        SchedulePlaylistSave(copy);
        NotifyChanged();
        return copy;
    }

    /// <summary>Creates a new uniquely named playlist populated with <paramref name="tracks"/>.</summary>
    public static PlaylistDocument CreatePlaylistFromTracks(string name, IEnumerable<TrackItem> tracks)
    {
        var created = CreatePlaylist(EnsureUniquePlaylistName(name));
        AddTracks(created, tracks, preventDuplicates: true);
        return created;
    }

    /// <summary>Removes tracks from <paramref name="target"/> that already exist (by path or GUID) in <paramref name="toExclude"/>.</summary>
    public static int SubtractPlaylist(PlaylistDocument target, PlaylistDocument toExclude)
    {
        if (ReferenceEquals(target, toExclude) || target.TrackCount == 0 || toExclude.TrackCount == 0)
            return 0;

        bool ShouldDrop(TrackItem t) => toExclude.ContainsTrack(t);
        if (!target.GetTracksSnapshot().Any(ShouldDrop))
            return 0;

        PushUndo(target, string.Format(Strings.UndoSubtractPlaylistFormat, toExclude.Name));
        int removed = target.RemoveWhere(ShouldDrop);
        if (removed > 0)
        {
            SchedulePlaylistSave(target);
            NotifyChanged();
        }
        return removed;
    }

    /// <summary>Creates a new playlist containing only tracks present in BOTH playlists (by path or GUID).</summary>
    public static PlaylistDocument? IntersectPlaylists(PlaylistDocument first, PlaylistDocument second)
    {
        if (ReferenceEquals(first, second) || first.TrackCount == 0 || second.TrackCount == 0)
            return null;

        var common = first.GetTracksSnapshot().Where(second.ContainsTrack).ToList();
        if (common.Count == 0)
            return null;
        return CreatePlaylistFromTracks(string.Format(Strings.IntersectionPlaylistFormat, first.Name, second.Name), common);
    }

    /// <summary>Removes a track (matching by path or GUID) from every playlist it belongs to, recording Undo snapshots.</summary>
    public static int RemoveTrackFromAllPlaylists(TrackItem track)
    {
        int affectedLists = 0;
        foreach (var pl in Playlists)
        {
            if (!pl.ContainsTrack(track))
                continue;

            PushUndo(pl, string.Format(Strings.UndoRemoveFromAllFormat, track.DisplayTitle));
            int removed = pl.RemoveWhere(t => IsSameTrackIdentity(t, track));
            if (removed > 0)
            {
                SchedulePlaylistSave(pl);
                affectedLists++;
            }
        }
        if (affectedLists > 0)
            NotifyChanged();
        return affectedLists;
    }
    #endregion

    #region Statistics, Bookmarks, Ratings, Notes & Gain
    /// <summary>Computes aggregate listening and collection metrics across all saved playlists.</summary>
    /// <param name="probeDiskForUncachedSizes">Whether to probe <see cref="FileInfo.Length"/> for tracks whose size is not yet cached.</param>
    public static LibraryOverviewStats GetLibraryOverviewStats(bool probeDiskForUncachedSizes = true)
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        List<TrackItem> unique = [];
        int guidCovered = 0, highRated = 0, totalPlays = 0;
        double totalSec = 0;
        long totalBytes = 0;
        Dictionary<AudioFormatCategory, int> cats = [];
        Dictionary<string, int> exts = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> folders = new(StringComparer.OrdinalIgnoreCase);

        var playlists = Playlists;
        for (int pi = 0; pi < playlists.Count; pi++)
        {
            var tracks = playlists[pi].GetTracksSnapshot();
            for (int ti = 0; ti < tracks.Length; ti++)
            {
                var t = tracks[ti];
                string key = !string.IsNullOrWhiteSpace(t.TrackGuid) ? t.TrackGuid : t.FilePath;
                if (!seen.Add(key))
                    continue;
                unique.Add(t);
                if (!string.IsNullOrWhiteSpace(t.TrackGuid))
                    guidCovered++;
                if (t.Rating >= 4)
                    highRated++;
                totalPlays += Math.Max(0, t.PlayCount);
                if (t.DurationSeconds > 0)
                    totalSec += t.DurationSeconds;
                if (!t.IsMissing)
                {
                    totalBytes += probeDiskForUncachedSizes
                        ? t.EnsureFileSizeCached()
                        : Math.Max(0L, t.FileSizeBytes);
                }
                cats[t.Category] = cats.TryGetValue(t.Category, out int c) ? c + 1 : 1;
                string badge = t.FormatBadge;
                if (!string.IsNullOrWhiteSpace(badge))
                    exts[badge] = exts.TryGetValue(badge, out int ec) ? ec + 1 : 1;
                if (!string.IsNullOrWhiteSpace(t.FolderName))
                    folders[t.FolderName] = folders.TryGetValue(t.FolderName, out int fc) ? fc + 1 : 1;
            }
        }

        var top = unique.Where(static t => t.PlayCount > 0)
            .OrderByDescending(static t => t.PlayCount)
            .ThenByDescending(static t => t.Rating)
            .Take(5)
            .ToList();

        return new LibraryOverviewStats(
            playlists.Count, unique.Count, guidCovered, highRated, totalPlays,
            TimeSpan.FromSeconds(totalSec), totalBytes, cats, exts, folders, top);
    }

    /// <summary>Asynchronously computes aggregate collection statistics off the UI thread.</summary>
    public static Task<LibraryOverviewStats> GetLibraryOverviewStatsAsync(CancellationToken ct = default) =>
        Task.Run(() => GetLibraryOverviewStats(probeDiskForUncachedSizes: true), ct);

    /// <summary>Computes detailed statistics for a single playlist.</summary>
    /// <param name="playlist">Target playlist.</param>
    /// <param name="probeDiskForUncachedSizes">Whether to probe <see cref="FileInfo.Length"/> for uncached file sizes.</param>
    public static PlaylistStats GetPlaylistStats(PlaylistDocument playlist, bool probeDiskForUncachedSizes = true)
    {
        Dictionary<AudioFormatCategory, int> cats = [];
        Dictionary<string, int> exts = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> folders = new(StringComparer.OrdinalIgnoreCase);
        int missing = 0;
        int guidCount = 0;
        double totalSec = 0;
        long totalBytes = 0;

        var tracks = playlist.GetTracksSnapshot();
        for (int i = 0; i < tracks.Length; i++)
        {
            var t = tracks[i];
            if (t.IsMissing)
                missing++;
            if (!string.IsNullOrWhiteSpace(t.TrackGuid))
                guidCount++;
            if (t.DurationSeconds > 0)
                totalSec += t.DurationSeconds;
            if (!t.IsMissing)
            {
                totalBytes += probeDiskForUncachedSizes
                    ? t.EnsureFileSizeCached()
                    : Math.Max(0L, t.FileSizeBytes);
            }
            cats[t.Category] = cats.TryGetValue(t.Category, out int c) ? c + 1 : 1;
            string badge = string.IsNullOrWhiteSpace(t.FormatBadge) ? "?" : t.FormatBadge;
            exts[badge] = exts.TryGetValue(badge, out int ec) ? ec + 1 : 1;
            if (!string.IsNullOrWhiteSpace(t.FolderName))
                folders[t.FolderName] = folders.TryGetValue(t.FolderName, out int fc) ? fc + 1 : 1;
        }

        return new PlaylistStats(tracks.Length, missing, guidCount, TimeSpan.FromSeconds(totalSec), totalBytes, cats, exts, folders);
    }

    /// <summary>Asynchronously computes playlist statistics off the UI thread.</summary>
    public static Task<PlaylistStats> GetPlaylistStatsAsync(PlaylistDocument playlist, CancellationToken ct = default) =>
        Task.Run(() =>
        {
            var tracks = playlist.GetTracksSnapshot();
            bool anyProbed = false;
            int probedCount = 0;
            for (int i = 0; i < tracks.Length && probedCount < 250; i++)
            {
                if (ct.IsCancellationRequested) break;
                var t = tracks[i];
                if (t.DurationSeconds > 0.1 || t.IsMissing || string.IsNullOrWhiteSpace(t.FilePath) || !File.Exists(t.FilePath))
                    continue;
                probedCount++;
                try
                {
                    if (AudioDecoderFactory.TryProbeTrackMetadataResilient(t.FilePath, out double dur, out string? title, out string? artist) && dur > 0.1)
                    {
                        t.DurationSeconds = dur;
                        if (string.IsNullOrWhiteSpace(t.Artist) && !string.IsNullOrWhiteSpace(artist)) t.Artist = artist;
                        if (!string.IsNullOrWhiteSpace(title) && (string.IsNullOrWhiteSpace(t.Title) || string.Equals(t.Title, Path.GetFileNameWithoutExtension(t.FilePath), StringComparison.OrdinalIgnoreCase)))
                            t.Title = title;
                        anyProbed = true;
                    }
                }
                catch (Exception probeEx)
                {
                    Log($"Playlist stats duration probe skipped; file='{t.FileName}'; error={probeEx.Message}", isRun: IsLogEnabled);
                }
            }
            if (anyProbed)
            {
                playlist.TouchRevision();
                SchedulePlaylistSave(playlist);
            }
            return GetPlaylistStats(playlist, probeDiskForUncachedSizes: true);
        }, ct);

    static bool IsSameTrackIdentity(TrackItem a, TrackItem b) =>
        string.Equals(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase) ||
        (!string.IsNullOrWhiteSpace(b.TrackGuid) && string.Equals(a.TrackGuid, b.TrackGuid, StringComparison.OrdinalIgnoreCase));

    /// <summary>Adds or updates a cue bookmark on <paramref name="track"/> across all matching playlists.</summary>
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
                if (!string.IsNullOrWhiteSpace(label))
                    existing.Label = cleanLabel;
                return;
            }
            target.Bookmarks.Add(new TrackCueBookmark { Seconds = cleanSec, Label = cleanLabel });
            target.Bookmarks.Sort(static (a, b) => a.Seconds.CompareTo(b.Seconds));
        }

        ApplyTo(track);
        foreach (var pl in Playlists)
        {
            if (!pl.ContainsTrack(track))
                continue;
            bool dirty = false;
            var tracks = pl.GetTracksSnapshot();
            for (int i = 0; i < tracks.Length; i++)
            {
                var t = tracks[i];
                if (!IsSameTrackIdentity(t, track))
                    continue;
                if (!ReferenceEquals(t, track))
                    ApplyTo(t);
                dirty = true;
            }
            if (dirty)
            {
                pl.TouchRevision();
                SchedulePlaylistSave(pl);
            }
        }

        NotifyChanged();
        return bm;
    }

    /// <summary>Removes a cue bookmark near <paramref name="seconds"/> across all matching playlist entries.</summary>
    public static void RemoveTrackBookmark(TrackItem track, double seconds)
    {
        bool removedOnSelf = track.Bookmarks.RemoveAll(b => Math.Abs(b.Seconds - seconds) < 0.5) > 0;
        foreach (var pl in Playlists)
        {
            if (!pl.ContainsTrack(track))
                continue;
            bool dirty = false;
            var tracks = pl.GetTracksSnapshot();
            for (int i = 0; i < tracks.Length; i++)
            {
                var t = tracks[i];
                if (!IsSameTrackIdentity(t, track))
                    continue;
                if (ReferenceEquals(t, track))
                {
                    if (removedOnSelf)
                        dirty = true;
                }
                else if (t.Bookmarks.RemoveAll(b => Math.Abs(b.Seconds - seconds) < 0.5) > 0)
                {
                    dirty = true;
                }
            }
            if (dirty)
            {
                pl.TouchRevision();
                SchedulePlaylistSave(pl);
            }
        }
        if (removedOnSelf)
            NotifyChanged();
    }

    /// <summary>Clears all cue bookmarks on <paramref name="track"/> across all playlists.</summary>
    public static int ClearTrackBookmarks(TrackItem track)
    {
        int removed = track.Bookmarks.Count;
        bool clearedOnSelf = removed > 0;
        track.Bookmarks.Clear();
        foreach (var pl in Playlists)
        {
            if (!pl.ContainsTrack(track))
                continue;
            bool dirty = false;
            var tracks = pl.GetTracksSnapshot();
            for (int i = 0; i < tracks.Length; i++)
            {
                var t = tracks[i];
                if (!IsSameTrackIdentity(t, track))
                    continue;
                if (ReferenceEquals(t, track))
                {
                    if (clearedOnSelf)
                        dirty = true;
                }
                else if (t.Bookmarks.Count > 0)
                {
                    if (removed == 0)
                        removed = t.Bookmarks.Count;
                    t.Bookmarks.Clear();
                    dirty = true;
                }
            }
            if (dirty)
            {
                pl.TouchRevision();
                SchedulePlaylistSave(pl);
            }
        }
        if (removed > 0)
            NotifyChanged();
        return removed;
    }

    /// <summary>Resets <see cref="TrackItem.PlayCount"/> to 0 on <paramref name="track"/> across all playlists.</summary>
    public static void ResetTrackPlayCount(TrackItem track)
    {
        bool resetOnSelf = track.PlayCount != 0;
        track.PlayCount = 0;
        foreach (var pl in Playlists)
        {
            if (!pl.ContainsTrack(track))
                continue;
            bool dirty = false;
            var tracks = pl.GetTracksSnapshot();
            for (int i = 0; i < tracks.Length; i++)
            {
                var t = tracks[i];
                if (!IsSameTrackIdentity(t, track))
                    continue;
                if (ReferenceEquals(t, track))
                {
                    if (resetOnSelf)
                        dirty = true;
                }
                else if (t.PlayCount != 0)
                {
                    t.PlayCount = 0;
                    dirty = true;
                }
            }
            if (dirty)
            {
                pl.TouchRevision();
                SchedulePlaylistSave(pl);
            }
        }
        NotifyChanged();
    }

    /// <summary>Resets <see cref="TrackItem.PlayCount"/> to 0 for every track in <paramref name="playlist"/> (undoable with <c>Ctrl+Z</c>).</summary>
    public static int ResetPlaylistPlayCounts(PlaylistDocument playlist)
    {
        var tracks = playlist.GetTracksSnapshot();
        int affected = tracks.Count(static t => t.PlayCount > 0);
        if (affected == 0)
            return 0;
        PushUndo(playlist, Strings.UndoResetPlayCounts);
        for (int i = 0; i < tracks.Length; i++)
            tracks[i].PlayCount = 0;
        playlist.TouchRevision();
        SchedulePlaylistSave(playlist);
        NotifyChanged();
        return affected;
    }

    /// <summary>Resets <see cref="TrackItem.Rating"/> to 0 for every rated track in <paramref name="playlist"/> (undoable with <c>Ctrl+Z</c>).</summary>
    public static int ResetPlaylistRatings(PlaylistDocument playlist)
    {
        var tracks = playlist.GetTracksSnapshot();
        int affected = tracks.Count(static t => t.Rating > 0);
        if (affected == 0)
            return 0;
        PushUndo(playlist, Strings.UndoResetRatings);
        for (int i = 0; i < tracks.Length; i++)
            tracks[i].Rating = 0;
        playlist.TouchRevision();
        SchedulePlaylistSave(playlist);
        NotifyChanged();
        return affected;
    }

    /// <summary>Clears notes and hashtags for every noted track in <paramref name="playlist"/> (undoable with <c>Ctrl+Z</c>).</summary>
    public static int ClearPlaylistNotes(PlaylistDocument playlist)
    {
        var tracks = playlist.GetTracksSnapshot();
        int affected = tracks.Count(static t => !string.IsNullOrWhiteSpace(t.Note));
        if (affected == 0)
            return 0;
        PushUndo(playlist, Strings.UndoClearNotes);
        for (int i = 0; i < tracks.Length; i++)
        {
            tracks[i].Note = string.Empty;
            tracks[i].RebuildSearchKey();
        }
        playlist.TouchRevision();
        SchedulePlaylistSave(playlist);
        NotifyChanged();
        return affected;
    }

    /// <summary>Checks in <c>O(1)</c> time whether <paramref name="playlist"/> contains <paramref name="track"/> by path or GUID.</summary>
    public static bool ContainsTrack(PlaylistDocument playlist, TrackItem? track) =>
        playlist is not null && playlist.ContainsTrack(track);

    /// <summary>Counts how many playlists contain <paramref name="track"/> without allocating an intermediate list.</summary>
    public static int CountPlaylistsContaining(TrackItem track)
    {
        if (track is null)
            return 0;
        var playlists = Playlists;
        int count = 0;
        for (int i = 0; i < playlists.Count; i++)
        {
            if (playlists[i].ContainsTrack(track))
                count++;
        }
        return count;
    }

    /// <summary>Returns all playlists containing <paramref name="track"/> using <c>O(1)</c> per-playlist set lookups.</summary>
    public static List<PlaylistDocument> GetPlaylistsContaining(TrackItem track)
    {
        if (track is null)
            return [];
        var playlists = Playlists;
        List<PlaylistDocument> matches = [];
        for (int i = 0; i < playlists.Count; i++)
        {
            if (playlists[i].ContainsTrack(track))
                matches.Add(playlists[i]);
        }
        return matches;
    }

    /// <summary>Toggles <paramref name="track"/> inside <paramref name="playlist"/> (returns <see langword="true"/> if added, <see langword="false"/> if removed).</summary>
    public static bool ToggleTrackInPlaylist(PlaylistDocument playlist, TrackItem track)
    {
        int existingIdx = playlist.FindTrackIndex(track.FilePath, track.TrackGuid);
        if (existingIdx >= 0)
        {
            RemoveTrackAt(playlist, existingIdx);
            return false;
        }
        AddTrack(playlist, track);
        return true;
    }

    /// <summary>Sets the 0..5 star rating on <paramref name="track"/> across all matching playlists and queues resilient tag persistence.</summary>
    public static void SetTrackRating(TrackItem track, int rating, bool writeFileTags = true)
    {
        int clamped = Math.Clamp(rating, 0, 5);
        int previousRating = track.Rating;
        PushLibraryUndo(string.Format(Strings.UndoRatingChangeFormat, track.DisplayTitle));
        ApplyTrackRatingInPlaylistsCore(track, clamped);
        if (writeFileTags)
        {
            TrackMetadataWriterService.QueueWrite(
                track,
                rating: clamped,
                rollbackInPlaylists: () =>
                {
                    ApplyTrackRatingInPlaylistsCore(track, previousRating);
                    NotifyChanged();
                });
        }
        NotifyChanged();
    }

    static void ApplyTrackRatingInPlaylistsCore(TrackItem track, int clampedRating)
    {
        track.Rating = clampedRating;
        foreach (var pl in Playlists)
        {
            if (!pl.ContainsTrack(track))
                continue;
            bool dirty = false;
            var tracks = pl.GetTracksSnapshot();
            for (int i = 0; i < tracks.Length; i++)
            {
                if (IsSameTrackIdentity(tracks[i], track))
                {
                    tracks[i].Rating = clampedRating;
                    dirty = true;
                }
            }
            if (dirty)
            {
                pl.TouchRevision();
                SchedulePlaylistSave(pl);
            }
        }
    }

    /// <summary>Sets user notes/hashtags on <paramref name="track"/> across all matching playlists and queues resilient tag persistence.</summary>
    public static void SetTrackNote(TrackItem track, string? note, bool writeFileTags = true)
    {
        string? clean = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        string? previousNote = track.Note;
        PushLibraryUndo(string.Format(Strings.UndoEditNoteFormat, track.DisplayTitle));
        ApplyTrackNoteInPlaylistsCore(track, clean);
        if (writeFileTags)
        {
            TrackMetadataWriterService.QueueWrite(
                track,
                note: clean,
                updateNote: true,
                rollbackInPlaylists: () =>
                {
                    ApplyTrackNoteInPlaylistsCore(track, previousNote);
                    NotifyChanged();
                });
        }
        NotifyChanged();
    }

    static void ApplyTrackNoteInPlaylistsCore(TrackItem track, string? cleanNote)
    {
        track.Note = cleanNote;
        track.RebuildSearchKey();
        foreach (var pl in Playlists)
        {
            if (!pl.ContainsTrack(track))
                continue;
            bool dirty = false;
            var tracks = pl.GetTracksSnapshot();
            for (int i = 0; i < tracks.Length; i++)
            {
                var t = tracks[i];
                if (IsSameTrackIdentity(t, track))
                {
                    t.Note = cleanNote;
                    t.RebuildSearchKey();
                    dirty = true;
                }
            }
            if (dirty)
            {
                pl.TouchRevision();
                SchedulePlaylistSave(pl);
            }
        }
    }

    /// <summary>Updates display Title and Artist across all playlists containing this track and writes tags back to supported audio files.</summary>
    public static void SetTrackTitleAndArtist(TrackItem track, string? title, string? artist, bool writeFileTags = true)
    {
        string previousTitle = track.Title;
        string previousArtist = track.Artist;
        PushLibraryUndo(string.Format(Strings.UndoEditTitleArtistFormat, track.DisplayTitle));
        string cleanTitle = string.IsNullOrWhiteSpace(title)
            ? Path.GetFileNameWithoutExtension(track.FilePath)
            : title.Trim();
        string cleanArtist = string.IsNullOrWhiteSpace(artist) ? string.Empty : artist.Trim();
        ApplyTrackTitleAndArtistInPlaylistsCore(track, cleanTitle, cleanArtist);
        if (writeFileTags)
        {
            TrackMetadataWriterService.QueueWrite(
                track,
                title: cleanTitle,
                artist: cleanArtist,
                updateTitleArtist: true,
                rollbackInPlaylists: () =>
                {
                    ApplyTrackTitleAndArtistInPlaylistsCore(track, previousTitle, previousArtist);
                    NotifyChanged();
                });
        }
        NotifyChanged();
    }

    static void ApplyTrackTitleAndArtistInPlaylistsCore(TrackItem track, string cleanTitle, string cleanArtist)
    {
        track.Title = cleanTitle;
        track.Artist = cleanArtist;
        track.RebuildSearchKey();

        foreach (var pl in Playlists)
        {
            if (!pl.ContainsTrack(track))
                continue;
            bool dirty = false;
            var tracks = pl.GetTracksSnapshot();
            for (int i = 0; i < tracks.Length; i++)
            {
                var t = tracks[i];
                if (IsSameTrackIdentity(t, track))
                {
                    t.Title = cleanTitle;
                    t.Artist = cleanArtist;
                    t.RebuildSearchKey();
                    dirty = true;
                }
            }
            if (dirty)
            {
                pl.TouchRevision();
                SchedulePlaylistSave(pl);
            }
        }
    }

    /// <summary>Sets per-track loudness trim (-12..+12 dB) across all matching playlist entries.</summary>
    public static void SetTrackGain(TrackItem track, float gainDb)
    {
        float clamped = MathF.Round(Math.Clamp(gainDb, -12f, 12f) * 2f) / 2f;
        track.GainDb = clamped;
        if (AudioEngine.CurrentTrack is { } cur && IsSameTrackIdentity(cur, track))
            cur.GainDb = clamped;

        foreach (var pl in Playlists)
        {
            if (!pl.ContainsTrack(track))
                continue;
            bool dirty = false;
            var tracks = pl.GetTracksSnapshot();
            for (int i = 0; i < tracks.Length; i++)
            {
                if (IsSameTrackIdentity(tracks[i], track))
                {
                    tracks[i].GainDb = clamped;
                    dirty = true;
                }
            }
            if (dirty)
            {
                pl.TouchRevision();
                SchedulePlaylistSave(pl);
            }
        }
        NotifyChanged();
    }

    /// <summary>Increments play count across matching playlists and schedules coalesced persistence without blocking playback.</summary>
    public static void RecordTrackPlayed(TrackItem track)
    {
        track.PlayCount++;
        bool anyChanged = false;
        foreach (var pl in Playlists)
        {
            if (!pl.ContainsTrack(track))
                continue;
            bool dirty = false;
            var tracks = pl.GetTracksSnapshot();
            for (int i = 0; i < tracks.Length; i++)
            {
                var t = tracks[i];
                if (IsSameTrackIdentity(t, track))
                {
                    if (!ReferenceEquals(t, track))
                        t.PlayCount++;
                    if (track.DurationSeconds > 0 && t.DurationSeconds <= 0)
                        t.DurationSeconds = track.DurationSeconds;
                    dirty = true;
                }
            }
            if (dirty)
            {
                pl.TouchRevision();
                SchedulePlaylistSave(pl);
                anyChanged = true;
            }
        }
        if (anyChanged)
            NotifyChanged();
    }

    /// <summary>Analyzes every existing track in <paramref name="playlist"/> off the UI thread, streaming each <c>GainDb</c> badge live to the UI as it finishes.</summary>
    public static async Task<(int Analyzed, int Updated)> AnalyzePlaylistLoudnessAsync(
        PlaylistDocument playlist,
        CancellationToken ct = default)
    {
        Stopwatch sw = Stopwatch.StartNew();
        var snapshot = playlist.GetTracksSnapshot();
        string opLabel = "-14 dBFS";
        var scope = BeginBulkOperationScope("loudness", opLabel, snapshot.Length, ct);
        CancellationToken linkedCt = scope.Token;
        int processed = 0;
        int analyzed = 0;
        int updated = 0;

        try
        {
            return await Task.Run(async () =>
            {
                Stopwatch flushSw = Stopwatch.StartNew();
                for (int i = 0; i < snapshot.Length; i++)
                {
                    if (linkedCt.IsCancellationRequested)
                        break;
                    processed = i + 1;
                    var t = snapshot[i];
                    if (t.IsMissing || !File.Exists(t.FilePath))
                    {
                        if (flushSw.ElapsedMilliseconds >= StreamingFlushIntervalMs)
                        {
                            PublishBulkProgress(new BulkOperationProgress(true, "loudness", opLabel, processed, snapshot.Length, updated));
                            flushSw.Restart();
                        }
                        continue;
                    }

                    var res = await TrackLoudnessService.AnalyzeAsync(t.FilePath, linkedCt).ConfigureAwait(false);
                    if (res is null)
                    {
                        PublishBulkProgress(new BulkOperationProgress(true, "loudness", opLabel, processed, snapshot.Length, updated));
                        continue;
                    }

                    analyzed++;
                    bool changed = false;
                    if (MathF.Abs(t.GainDb - res.RecommendedGainDb) >= 0.25f)
                    {
                        t.GainDb = res.RecommendedGainDb;
                        updated++;
                        changed = true;
                        playlist.TouchRevision();
                        SchedulePlaylistSave(playlist);
                    }

                    if (changed || flushSw.ElapsedMilliseconds >= StreamingFlushIntervalMs)
                    {
                        PublishBulkProgress(new BulkOperationProgress(true, "loudness", opLabel, processed, snapshot.Length, updated));
                        if (changed)
                            NotifyChanged();
                        flushSw.Restart();
                    }
                }

                if (updated > 0)
                {
                    playlist.TouchRevision();
                    SchedulePlaylistSave(playlist);
                    NotifyChanged();
                }
                return (analyzed, updated);
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            EndBulkOperationScope(scope, "loudness", opLabel, processed, snapshot.Length, updated);
            sw.Stop();
            Log($"AnalyzePlaylistLoudness finished; playlist={playlist.Name}; analyzed={analyzed}; updated={updated}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Analyzes an explicit selection of tracks off the UI thread, streaming each <c>GainDb</c> update live as it completes.</summary>
    public static async Task<(int Analyzed, int Updated)> AnalyzeSelectedTracksLoudnessAsync(
        IReadOnlyList<TrackItem> targets,
        CancellationToken ct = default)
    {
        if (targets is null || targets.Count == 0)
            return (0, 0);

        Stopwatch sw = Stopwatch.StartNew();
        string opLabel = "-14 dBFS";
        var scope = BeginBulkOperationScope("loudness-selection", opLabel, targets.Count, ct);
        CancellationToken linkedCt = scope.Token;
        int processed = 0;
        int analyzed = 0;
        int updated = 0;

        try
        {
            return await Task.Run(async () =>
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    if (linkedCt.IsCancellationRequested)
                        break;
                    processed = i + 1;
                    var t = targets[i];
                    if (t.IsMissing || !File.Exists(t.FilePath))
                    {
                        PublishBulkProgress(new BulkOperationProgress(true, "loudness-selection", opLabel, processed, targets.Count, updated));
                        continue;
                    }

                    var res = await TrackLoudnessService.AnalyzeAsync(t.FilePath, linkedCt).ConfigureAwait(false);
                    if (res is not null)
                    {
                        analyzed++;
                        SetTrackGain(t, res.RecommendedGainDb);
                        updated++;
                    }
                    PublishBulkProgress(new BulkOperationProgress(true, "loudness-selection", opLabel, processed, targets.Count, updated));
                }
                return (analyzed, updated);
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            EndBulkOperationScope(scope, "loudness-selection", opLabel, processed, targets.Count, updated);
            sw.Stop();
            Log($"AnalyzeSelectedTracksLoudness finished; total={targets.Count}; analyzed={analyzed}; updated={updated}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Resets all per-track <c>GainDb</c> trims in <paramref name="playlist"/> back to 0 dB (with Undo snapshot).</summary>
    public static int ResetPlaylistTrackGains(PlaylistDocument playlist)
    {
        var tracks = playlist.GetTracksSnapshot();
        int changed = tracks.Count(static t => MathF.Abs(t.GainDb) >= 0.05f);
        if (changed == 0)
            return 0;
        PushUndo(playlist, Strings.UndoResetGains);
        for (int i = 0; i < tracks.Length; i++)
            tracks[i].GainDb = 0f;
        playlist.TouchRevision();
        SchedulePlaylistSave(playlist);
        NotifyChanged();
        return changed;
    }

    /// <summary>Re-reads duration, title, and artist tags from disk across all 60+ formats using 3-tier recovery and syncs all matching playlist entries.</summary>
    public static bool RefreshSingleTrackMetadata(TrackItem track)
    {
        if (!File.Exists(track.FilePath))
            return false;
        try
        {
            bool probed = AudioDecoderFactory.TryProbeTrackMetadataResilient(track.FilePath, out double dur, out string? title, out string? artist);
            bool any = false;
            if (dur > 0.1) { track.DurationSeconds = dur; any = true; }
            if (!string.IsNullOrWhiteSpace(artist)) { track.Artist = artist; any = true; }
            if (!string.IsNullOrWhiteSpace(title)) { track.Title = title; any = true; }
            if (string.IsNullOrWhiteSpace(track.Artist) && ParseSingleTrackArtistFromFilename(track))
                any = true;
            if (!any && !probed)
                return false;

            track.RebuildSearchKey();
            foreach (var pl in Playlists)
            {
                if (!pl.ContainsTrack(track))
                    continue;
                bool dirty = false;
                var tracks = pl.GetTracksSnapshot();
                for (int i = 0; i < tracks.Length; i++)
                {
                    var t = tracks[i];
                    if (!IsSameTrackIdentity(t, track))
                        continue;
                    if (dur > 0.1)
                        t.DurationSeconds = dur;
                    if (!string.IsNullOrWhiteSpace(artist))
                        t.Artist = artist;
                    if (!string.IsNullOrWhiteSpace(title))
                        t.Title = title;
                    t.RebuildSearchKey();
                    dirty = true;
                }
                if (dirty)
                {
                    pl.TouchRevision();
                    SchedulePlaylistSave(pl);
                }
            }
            NotifyChanged();
            return true;
        }
        catch (Exception ex)
        {
            Log($"RefreshSingleTrackMetadata failed for '{track.FileName}': {ex.Message}", isRun: IsLogEnabled);
            return false;
        }
    }

    /// <summary>Streams missing <c>DurationSeconds</c> and <c>Artist</c>/<c>Title</c> metadata across all unprobed tracks in <paramref name="playlist"/> at ~30 FPS without artificial item caps.</summary>
    public static async Task EnrichPlaylistMetadataAsync(PlaylistDocument playlist, int maxItems = int.MaxValue, CancellationToken ct = default)
    {
        var initialTargets = playlist.GetTracksSnapshot()
            .Where(static t => t.DurationSeconds <= 0 && !t.IsMissing)
            .Take(Math.Max(1, maxItems))
            .ToArray();
        if (initialTargets.Length == 0)
            return;

        string opLabel = Strings.BulkOpMetadataEnrich;
        var scope = BeginBulkOperationScope("metadata-enrich", opLabel, initialTargets.Length, ct);
        CancellationToken linkedCt = scope.Token;
        Stopwatch sw = Stopwatch.StartNew();
        int processed = 0;
        int updated = 0;

        try
        {
            await Task.Run(() =>
            {
                Stopwatch flushSw = Stopwatch.StartNew();
                bool dirtySinceFlush = false;

                for (int i = 0; i < initialTargets.Length; i++)
                {
                    if (linkedCt.IsCancellationRequested)
                        break;

                    processed = i + 1;
                    var t = initialTargets[i];
                    if (t.DurationSeconds > 0 || t.IsMissing || !File.Exists(t.FilePath))
                    {
                        if (flushSw.ElapsedMilliseconds >= StreamingFlushIntervalMs)
                        {
                            PublishBulkProgress(new BulkOperationProgress(true, "metadata-enrich", opLabel, processed, initialTargets.Length, updated));
                            flushSw.Restart();
                        }
                        continue;
                    }

                    try
                    {
                        if (AudioDecoderFactory.TryProbeTrackMetadataResilient(t.FilePath, out double dur, out string? title, out string? artist))
                        {
                            bool itemChanged = false;
                            if (dur > 0.1)
                            {
                                t.DurationSeconds = dur;
                                itemChanged = true;
                            }
                            if (string.IsNullOrWhiteSpace(t.Artist) && !string.IsNullOrWhiteSpace(artist))
                            {
                                t.Artist = artist;
                                itemChanged = true;
                            }
                            if (!string.IsNullOrWhiteSpace(title) && (string.IsNullOrWhiteSpace(t.Title) || string.Equals(t.Title, Path.GetFileNameWithoutExtension(t.FilePath), StringComparison.OrdinalIgnoreCase)))
                            {
                                t.Title = title;
                                itemChanged = true;
                            }
                            if (string.IsNullOrWhiteSpace(t.Artist) && ParseSingleTrackArtistFromFilename(t))
                                itemChanged = true;

                            if (TrackMetadataWriterService.SupportsTagWriting(t.FilePath) && (t.TrackNumber == 0 || t.Year == 0 || t.BitrateKbps == 0))
                            {
                                try
                                {
                                    using var tf = TagLib.File.Create(t.FilePath);
                                    if (t.TrackNumber == 0 && tf.Tag.Track > 0) { t.TrackNumber = (int)tf.Tag.Track; itemChanged = true; }
                                    if (t.Year == 0 && tf.Tag.Year > 0) { t.Year = (int)tf.Tag.Year; itemChanged = true; }
                                    if (string.IsNullOrWhiteSpace(t.Album) && !string.IsNullOrWhiteSpace(tf.Tag.Album)) { t.Album = tf.Tag.Album.Trim(); itemChanged = true; }
                                    if (t.BitrateKbps == 0 && tf.Properties is { AudioBitrate: > 0 }) { t.BitrateKbps = tf.Properties.AudioBitrate; itemChanged = true; }
                                }
                                catch (Exception tagEx)
                                {
                                    Log($"Background TagLib enrichment skipped; file='{t.FileName}'; error={tagEx.Message}", isRun: IsLogEnabled);
                                }
                            }

                            if (itemChanged)
                            {
                                t.RebuildSearchKey();
                                updated++;
                                dirtySinceFlush = true;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"Metadata enrichment skipped; file={t.FileName}; error={ex.Message}", isRun: IsLogEnabled);
                    }

                    if ((dirtySinceFlush && updated == 1) || flushSw.ElapsedMilliseconds >= StreamingFlushIntervalMs)
                    {
                        if (dirtySinceFlush)
                        {
                            playlist.TouchRevision();
                            SchedulePlaylistSave(playlist);
                        }
                        PublishBulkProgress(new BulkOperationProgress(true, "metadata-enrich", opLabel, processed, initialTargets.Length, updated));
                        if (dirtySinceFlush)
                        {
                            NotifyChanged();
                            dirtySinceFlush = false;
                        }
                        flushSw.Restart();
                    }
                }

                if (dirtySinceFlush || updated > 0)
                {
                    playlist.TouchRevision();
                    SchedulePlaylistSave(playlist);
                    NotifyChanged();
                }
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            EndBulkOperationScope(scope, "metadata-enrich", opLabel, processed, initialTargets.Length, updated);
            sw.Stop();
            if (updated > 0)
                Log($"EnrichPlaylistMetadata finished; playlist={playlist.Name}; processed={processed}; updated={updated}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }
    #endregion

    #region Import Operations
    internal static string EnsureUniquePlaylistName(string baseName)
    {
        string clean = string.IsNullOrWhiteSpace(baseName) ? "Playlist" : baseName.Trim();
        var playlists = Playlists;
        if (!playlists.Any(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase)))
            return clean;
        for (int n = 2; n < 1000; n++)
        {
            string candidate = $"{clean} ({n})";
            if (!playlists.Any(p => string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
        return $"{clean} ({Guid.NewGuid().ToString("N")[..4]})";
    }

    /// <summary>Imports all supported playlist files (<c>.mcppl</c>, <c>.dpl</c>, <c>.m3u8</c>, <c>.m3u</c>, <c>.pls</c>) in <paramref name="folderPath"/>.</summary>
    public static (int ImportedCount, int TotalTracks) ImportPlaylistsFromFolder(string folderPath, int maxPlaylists = 100)
    {
        Stopwatch sw = Stopwatch.StartNew();
        int count = 0;
        int tracks = 0;
        try
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                return (0, 0);

            using var _batchUndo = BeginUndoBatch(Strings.UndoImportPlaylistsFolder);
            foreach (string file in Directory.EnumerateFiles(folderPath, "*", SearchOption.TopDirectoryOnly)
                .OrderBy(static f => f, StringComparer.CurrentCultureIgnoreCase))
            {
                if (count >= maxPlaylists)
                    break;
                if (!SupportedPlaylistExtensions.Contains(Path.GetExtension(file)))
                    continue;
                try
                {
                    var doc = ImportExternalPlaylist(file);
                    count++;
                    tracks += doc.TrackCount;
                }
                catch (Exception ex)
                {
                    Log($"External playlist import skipped; file={Path.GetFileName(file)}; error={ex.Message}", isRun: IsLogEnabled);
                }
            }
            return (count, tracks);
        }
        finally
        {
            sw.Stop();
            Log($"ImportPlaylistsFromFolder finished; folder={folderPath}; imported={count}; tracks={tracks}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Asynchronously imports all supported playlists in <paramref name="folderPath"/> off the UI thread.</summary>
    public static Task<(int ImportedCount, int TotalTracks)> ImportPlaylistsFromFolderAsync(
        string folderPath,
        int maxPlaylists = 100,
        CancellationToken ct = default) =>
        Task.Run(() => ImportPlaylistsFromFolder(folderPath, maxPlaylists), ct);

    /// <summary>Imports a single external playlist (<c>.mcppl</c>, <c>.dpl</c>, <c>.m3u8</c>, <c>.m3u</c>, <c>.pls</c>) into MyCoolPlayer.</summary>
    public static PlaylistDocument ImportExternalPlaylist(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Playlist file not found.", filePath);

        Stopwatch sw = Stopwatch.StartNew();
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? string.Empty;
        string name = EnsureUniquePlaylistName(Path.GetFileNameWithoutExtension(filePath));

        List<TrackItem> imported = ext switch
        {
            ".mcppl" => [.. LoadMcppl(filePath, verifyExistsNow: false).GetTracksSnapshot()],
            ".dpl" => ParseDpl(filePath, baseDir),
            ".m3u8" or ".m3u" => ParseM3u(filePath, baseDir),
            ".pls" => ParsePls(filePath, baseDir),
            _ => ParseM3u(filePath, baseDir)
        };

        using var _undoBatch = BeginUndoBatch(string.Format(Strings.UndoImportPlaylistFormat, name));
        var doc = CreatePlaylist(name);
        doc.ReplaceTracks(imported);
        SchedulePlaylistSave(doc);
        EnqueueGuidStampRange(doc, imported);
        NotifyChanged();
        _ = VerifySinglePlaylistMissingInBackgroundAsync(doc);

        sw.Stop();
        Log($"Imported playlist '{name}' ({ext}); trackCount={imported.Count}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        return doc;
    }

    /// <summary>Asynchronously imports a single external playlist off the UI thread.</summary>
    public static Task<PlaylistDocument> ImportExternalPlaylistAsync(string filePath, CancellationToken ct = default) =>
        Task.Run(() => ImportExternalPlaylist(filePath), ct);

    static Task VerifySinglePlaylistMissingInBackgroundAsync(PlaylistDocument playlist) =>
        RunSafelyAsync(async _ =>
        {
            var tracks = playlist.GetTracksSnapshot();
            bool changed = false;
            for (int i = 0; i < tracks.Length; i++)
            {
                var t = tracks[i];
                bool exists = !string.IsNullOrWhiteSpace(t.FilePath) && File.Exists(t.FilePath);
                if (playlist.UpdateTrackMissingState(t, isMissing: !exists))
                    changed = true;
                if (i > 0 && i % MissingVerifyBatchSize == 0)
                    await Task.Yield();
            }
            if (changed)
                NotifyChanged();
        }, operationName: "VerifyImportedPlaylistMissing");
    #endregion

    #region Coalesced Background Persistence & Atomic Resilient .mcppl Save
    /// <summary>
    /// Schedules a debounced (~350ms quiet window) atomic background save for <paramref name="playlist"/>,
    /// eliminating synchronous UI-thread disk storms while guaranteeing full persistence via <see cref="FlushPendingSaves"/>.
    /// </summary>
    public static void SavePlaylist(PlaylistDocument playlist)
    {
        if (playlist is null || playlist.IsEphemeral || string.IsNullOrWhiteSpace(playlist.FilePath))
            return;
        SchedulePlaylistSave(playlist);
    }

    internal static void SchedulePlaylistSave(PlaylistDocument playlist)
    {
        if (playlist is null || playlist.IsEphemeral || string.IsNullOrWhiteSpace(playlist.FilePath))
            return;

        long rev = playlist.Revision;
        PendingPlaylistSaves.AddOrUpdate(
            playlist.FilePath,
            _ => new PlaylistSaveTicket(playlist, rev),
            (_, existing) =>
            {
                existing.Version = rev;
                return existing;
            });

        Interlocked.CompareExchange(ref _firstDirtyPlaylistTickMs, Environment.TickCount64, 0);
        if (Interlocked.CompareExchange(ref _playlistSaveWorkerStarted, 1, 0) == 0)
            _ = Task.Run(RunPlaylistSaveChannelLoopAsync);
        PlaylistSaveChannel.Writer.TryWrite(true);
    }

    static async Task RunPlaylistSaveChannelLoopAsync()
    {
        var reader = PlaylistSaveChannel.Reader;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            while (reader.TryRead(out _)) { }
            long firstTick = Interlocked.Read(ref _firstDirtyPlaylistTickMs);
            long waitedMs = firstTick > 0 ? Environment.TickCount64 - firstTick : 0;
            int dueMs = waitedMs >= MaxSaveCoalesceWindowMs ? 15 : SaveDebounceMs;

            await Task.Delay(dueMs).ConfigureAwait(false);
            while (reader.TryRead(out _)) { }

            FlushPendingPlaylistsBackgroundCallback();
        }
    }

    static void FlushPendingPlaylistsBackgroundCallback()
    {
        _ = RunSafely(() => FlushPendingPlaylistsCore(reportUiError: true), operationName: "PersistCoalescedPlaylists");
    }

    /// <summary>Synchronously flushes all pending coalesced <c>.mcppl</c> playlist saves before shutdown or backup.</summary>
    public static void FlushPendingSaves()
    {
        while (PlaylistSaveChannel.Reader.TryRead(out _)) { }
        Interlocked.Exchange(ref _firstDirtyPlaylistTickMs, 0);

        if (PendingPlaylistSaves.IsEmpty)
            return;

        _ = RunSafely(() => FlushPendingPlaylistsCore(reportUiError: false), operationName: "FlushPendingPlaylistSaves");
    }

    static void FlushPendingPlaylistsCore(bool reportUiError)
    {
        Interlocked.Exchange(ref _firstDirtyPlaylistTickMs, 0);

        if (PendingPlaylistSaves.IsEmpty)
            return;

        var keys = PendingPlaylistSaves.Keys.ToArray();
        for (int i = 0; i < keys.Length; i++)
        {
            if (!PendingPlaylistSaves.TryRemove(keys[i], out var ticket))
                continue;

            try
            {
                SavePlaylistNow(ticket.Playlist);
            }
            catch (Exception saveEx)
            {
                PendingPlaylistSaves.TryAdd(keys[i], ticket);
                Log($"Failed saving playlist '{ticket.Playlist.Name}'; dirty ticket preserved; error={saveEx}", LogLevel.Warning, isRun: IsLogEnabled);
                if (reportUiError)
                {
                    var failedPl = ticket.Playlist;
                    Platform.DialogWindowState.ReportOperationError(new Platform.OperationErrorReport(
                        ErrorKey: "playlist-save",
                        Title: Strings.ErrorPlaylistSaveFailedTitle,
                        UserMessage: string.Format(Strings.ErrorPlaylistSaveFailedFormat, failedPl.Name),
                        TargetPath: failedPl.FilePath,
                        TechnicalDetail: saveEx.ToString(),
                        RetryAction: () =>
                        {
                            SchedulePlaylistSave(failedPl);
                            return Task.CompletedTask;
                        }));
                }
                throw;
            }
        }
    }

    /// <summary>
    /// Immediately serializes a thread-safe track snapshot of <paramref name="playlist"/> and commits it atomically
    /// (<c>.tmp</c> write → <see cref="File.Move(string,string,bool)"/> → transient <see cref="IOException"/> backoff retry → direct <see cref="FileStream"/> fallback).
    /// </summary>
    public static void SavePlaylistNow(PlaylistDocument playlist)
    {
        if (playlist is null || playlist.IsEphemeral || string.IsNullOrWhiteSpace(playlist.FilePath))
            return;

        string targetPath;
        string id;
        string name;
        int? hotkey;
        TrackItem[] tracks;

        lock (playlist.SyncRoot)
        {
            targetPath = playlist.FilePath;
            id = playlist.Id;
            name = playlist.Name;
            hotkey = playlist.HotkeySlot;
            tracks = playlist.GetTracksSnapshot();
        }

        string? dir = Path.GetDirectoryName(targetPath);
        Stopwatch sw = Stopwatch.StartNew();

        lock (SaveLock)
        {
            try
            {
                WriteMcpplAtomicallyWithFallback(targetPath, dir, id, name, hotkey, tracks);
            }
            finally
            {
                sw.Stop();
                Log($"Saved playlist '{name}'; tracks={tracks.Length}; path={Path.GetFileName(targetPath)}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
            }
        }
    }

    static void WriteMcpplStream(Stream destination, string? playlistDir, string id, string name, int? hotkey, TrackItem[] tracks)
    {
        using var writer = new StreamWriter(destination, Utf8NoBom, bufferSize: 65536, leaveOpen: true);
        var meta = new { id, name, hotkey };
        writer.Write(HeaderPrefix);
        writer.WriteLine(JsonSerializer.Serialize(meta, CompactJson));

        for (int i = 0; i < tracks.Length; i++)
        {
            var t = tracks[i];
            string? rel = null;
            try
            {
                if (!string.IsNullOrEmpty(playlistDir) && Path.IsPathRooted(t.FilePath))
                    rel = Path.GetRelativePath(playlistDir, t.FilePath);
            }
            catch (Exception ex)
            {
                Log($"Relative path calculation skipped; file={t.FileName}; error={ex.Message}", isRun: IsLogEnabled);
            }

            List<TrackCueBookmark>? bookmarksSnapshot = t.Bookmarks is { Count: > 0 } bmList ? [.. bmList] : null;
            var entry = new PlaylistEntry
            {
                TrackGuid = t.TrackGuid,
                Path = t.FilePath,
                RelativePath = rel,
                Title = t.Title,
                Artist = t.Artist,
                Album = string.IsNullOrWhiteSpace(t.Album) ? null : t.Album,
                TrackNumber = t.TrackNumber,
                Year = t.Year,
                BitrateKbps = t.BitrateKbps,
                FileSizeBytes = t.FileSizeBytes,
                DurationSeconds = t.DurationSeconds,
                PlayCount = t.PlayCount,
                Rating = t.Rating,
                GainDb = MathF.Abs(t.GainDb) >= 0.05f ? t.GainDb : 0f,
                Note = string.IsNullOrWhiteSpace(t.Note) ? null : t.Note.Trim(),
                Bookmarks = bookmarksSnapshot,
                AddedUnixUtc = t.AddedUtc.ToUnixTimeSeconds()
            };
            writer.WriteLine(JsonSerializer.Serialize(entry, CompactJson));
        }

        writer.Flush();
    }

    static void WriteMcpplAtomicallyWithFallback(
        string targetPath,
        string? dir,
        string id,
        string name,
        int? hotkey,
        TrackItem[] tracks)
    {
        string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        Exception? primaryFailure = null;

        try
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);

                    using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                    {
                        WriteMcpplStream(fs, dir, id, name, hotkey, tracks);
                        fs.Flush(flushToDisk: false);
                    }

                    File.Move(tempPath, targetPath, overwrite: true);
                    return;
                }
                catch (DirectoryNotFoundException dirEx) when (attempt == 0 && !string.IsNullOrEmpty(dir))
                {
                    Log($"Playlist directory missing; recreating '{dir}'; error={dirEx.Message}", isRun: IsLogEnabled);
                    Directory.CreateDirectory(dir);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < IoRetryDelaysMs.Length)
                {
                    int delayMs = IoRetryDelaysMs[attempt];
                    Log($"Playlist save atomic move retry {attempt + 1}/{IoRetryDelaysMs.Length} after {delayMs}ms; file={Path.GetFileName(targetPath)}; error={ex.Message}", isRun: IsLogEnabled);
                    Thread.Sleep(delayMs);
                }
                catch (Exception ex)
                {
                    primaryFailure = ex;
                    break;
                }
            }
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (Exception cleanupEx)
            {
                LogSafely($"Temp playlist file cleanup skipped; tempPath={tempPath}; error={cleanupEx.Message}", isRun: IsLogEnabled);
            }
        }

        if (primaryFailure is null)
            return;

        Log($"Playlist atomic .tmp move exhausted; attempting direct FileStream fallback; file={Path.GetFileName(targetPath)}; primaryError={primaryFailure.Message}", isRun: IsLogEnabled);
        try
        {
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            using var directStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read, 65536);
            WriteMcpplStream(directStream, dir, id, name, hotkey, tracks);
            directStream.Flush(flushToDisk: false);
            Log($"Playlist direct FileStream fallback succeeded; file={Path.GetFileName(targetPath)}", isRun: IsLogEnabled);
        }
        catch (Exception fallbackFailure)
        {
            throw new AggregateException($"Failed to save playlist '{name}' via atomic .tmp move and direct FileStream fallback.", primaryFailure, fallbackFailure);
        }
    }
    #endregion

    #region Parsers (.mcppl, .dpl, .m3u8/.m3u, .pls)
    static PlaylistDocument LoadMcppl(string filePath, bool verifyExistsNow)
    {
        string baseDir = Path.GetDirectoryName(Path.GetFullPath(filePath)) ?? string.Empty;
        var doc = new PlaylistDocument
        {
            Name = Path.GetFileNameWithoutExtension(filePath),
            FilePath = filePath
        };

        List<TrackItem> parsedTracks = [];
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line))
                continue;

            if (line.StartsWith(HeaderPrefix, StringComparison.Ordinal))
            {
                try
                {
                    using var jdoc = JsonDocument.Parse(line[HeaderPrefix.Length..]);
                    var root = jdoc.RootElement;
                    if (root.TryGetProperty("id", out var idEl) && idEl.GetString() is { Length: > 0 } id)
                        doc.Id = id;
                    if (root.TryGetProperty("name", out var nEl) && nEl.GetString() is { Length: > 0 } name)
                        doc.Name = name;
                    if (root.TryGetProperty("hotkey", out var hEl) && hEl.ValueKind == JsonValueKind.Number)
                        doc.HotkeySlot = hEl.GetInt32();
                }
                catch (Exception ex)
                {
                    Log($"Malformed .mcppl header in '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
                }
                continue;
            }

            if (line.StartsWith('#'))
                continue;

            try
            {
                var entry = JsonSerializer.Deserialize<PlaylistEntry>(line);
                if (entry is null || string.IsNullOrWhiteSpace(entry.Path))
                    continue;

                string resolved = verifyExistsNow
                    ? ResolvePortablePath(entry.Path, entry.RelativePath, baseDir)
                    : ResolvePortablePathFastNoIo(entry.Path, baseDir);

                var item = TrackItem.FromFilePath(resolved);
                item.PortableRelativePath = entry.RelativePath;
                if (!string.IsNullOrWhiteSpace(entry.Title))
                    item.Title = entry.Title;
                if (!string.IsNullOrWhiteSpace(entry.Artist))
                    item.Artist = entry.Artist;
                if (!string.IsNullOrWhiteSpace(entry.Album))
                    item.Album = entry.Album;
                if (entry.TrackNumber > 0)
                    item.TrackNumber = entry.TrackNumber;
                if (entry.Year > 0)
                    item.Year = entry.Year;
                if (entry.BitrateKbps > 0)
                    item.BitrateKbps = entry.BitrateKbps;
                if (entry.FileSizeBytes > 0)
                    item.FileSizeBytes = entry.FileSizeBytes;
                if (entry.AddedUnixUtc > 0)
                    item.AddedUtc = DateTimeOffset.FromUnixTimeSeconds(entry.AddedUnixUtc);
                if (entry.DurationSeconds > 0)
                    item.DurationSeconds = entry.DurationSeconds;
                if (entry.PlayCount > 0)
                    item.PlayCount = entry.PlayCount;
                if (entry.Rating is >= 1 and <= 5)
                    item.Rating = entry.Rating;
                if (MathF.Abs(entry.GainDb) >= 0.05f)
                    item.GainDb = Math.Clamp(entry.GainDb, -12f, 12f);
                if (!string.IsNullOrWhiteSpace(entry.Note))
                    item.Note = entry.Note.Trim();
                if (entry.Bookmarks is { Count: > 0 })
                    item.Bookmarks = [.. entry.Bookmarks.OrderBy(static b => b.Seconds)];
                item.TrackGuid = entry.TrackGuid;
                item.IsMissing = verifyExistsNow && !File.Exists(resolved);
                item.RebuildSearchKey();
                parsedTracks.Add(item);
            }
            catch (Exception ex)
            {
                Log($"Skipped malformed line in '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            }
        }

        doc.ReplaceTracks(parsedTracks);
        return doc;
    }

    static List<TrackItem> ParseDpl(string filePath, string baseDir)
    {
        var entries = new SortedDictionary<int, (string? Path, string? Title, double DurSec)>();
        foreach (string raw in File.ReadLines(filePath, Encoding.UTF8))
        {
            string line = raw.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("DAUMPLAYLIST", StringComparison.OrdinalIgnoreCase))
                continue;
            int s1 = line.IndexOf('*');
            if (s1 <= 0)
                continue;
            int s2 = line.IndexOf('*', s1 + 1);
            if (s2 <= s1)
                continue;
            if (!int.TryParse(line[..s1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx))
                continue;

            string field = line[(s1 + 1)..s2].ToLowerInvariant();
            string value = line[(s2 + 1)..];
            entries.TryGetValue(idx, out var cur);

            if (field == "file")
                cur.Path = value;
            else if (field == "title")
                cur.Title = value;
            else if (field == "duration2" && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) && double.IsFinite(ms))
                cur.DurSec = ms / 1000.0;

            entries[idx] = cur;
        }

        List<TrackItem> list = new(entries.Count);
        foreach (var (_, e) in entries)
        {
            if (string.IsNullOrWhiteSpace(e.Path))
                continue;
            string resolved = ResolvePortablePathFastNoIo(e.Path, baseDir);
            var item = TrackItem.FromFilePath(resolved);
            if (!string.IsNullOrWhiteSpace(e.Title))
                item.Title = e.Title;
            if (e.DurSec > 0)
                item.DurationSeconds = e.DurSec;
            item.TrackGuid = TrackIdentityService.TryGetIndexedGuid(resolved);
            item.RebuildSearchKey();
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
            if (string.IsNullOrEmpty(line))
                continue;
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
            if (line.StartsWith('#'))
                continue;

            string resolved = ResolvePortablePathFastNoIo(line, baseDir);
            var item = TrackItem.FromFilePath(resolved);
            if (!string.IsNullOrWhiteSpace(pendingTitle))
                item.Title = pendingTitle;
            if (pendingDur > 0)
                item.DurationSeconds = pendingDur;
            item.TrackGuid = TrackIdentityService.TryGetIndexedGuid(resolved);
            item.RebuildSearchKey();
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
            if (eq <= 0)
                continue;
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

        List<TrackItem> list = new(files.Count);
        foreach (var (idx, path) in files)
        {
            string resolved = ResolvePortablePathFastNoIo(path, baseDir);
            var item = TrackItem.FromFilePath(resolved);
            if (titles.TryGetValue(idx, out string? t) && !string.IsNullOrWhiteSpace(t))
                item.Title = t;
            if (lengths.TryGetValue(idx, out double dur) && dur > 0)
                item.DurationSeconds = dur;
            item.TrackGuid = TrackIdentityService.TryGetIndexedGuid(resolved);
            item.RebuildSearchKey();
            list.Add(item);
        }
        return list;
    }

    static string ResolvePortablePathFastNoIo(string primaryPath, string baseDir)
    {
        if (Path.IsPathRooted(primaryPath))
            return primaryPath;

        if (!string.IsNullOrEmpty(baseDir))
        {
            try
            {
                return Path.GetFullPath(Path.Combine(baseDir, primaryPath));
            }
            catch (Exception ex)
            {
                Log($"Relative path combine skipped; path={primaryPath}; error={ex.Message}", isRun: IsLogEnabled);
            }
        }

        return primaryPath;
    }

    static string ResolvePortablePath(string primaryPath, string? relativePath, string baseDir)
    {
        if (Path.IsPathRooted(primaryPath) && File.Exists(primaryPath))
            return primaryPath;

        if (!string.IsNullOrWhiteSpace(relativePath) && !string.IsNullOrEmpty(baseDir))
        {
            try
            {
                string combined = Path.GetFullPath(Path.Combine(baseDir, relativePath));
                if (File.Exists(combined))
                    return combined;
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

        return primaryPath;
    }
    #endregion

    #region Internal Helpers & Notifications
    static void UpdatePlaylistsSnapshotUnderLock()
    {
        Volatile.Write(ref _playlistsSnapshot, [.. _playlists]);
        Interlocked.Increment(ref _playlistsRevision);
    }

    internal static string SanitizeFileName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        string clean = sb.ToString().Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(clean))
            return "Playlist";
        if (WindowsReservedNames.Contains(clean))
            clean = "_" + clean;
        return clean;
    }

    static void EnsureActivePlaylistValid()
    {
        if (ActivePlaylist is { IsEphemeral: true })
            return;

        var snapshot = Playlists;
        if (ActivePlaylist is not null && snapshot.Contains(ActivePlaylist))
            return;

        string savedId = Settings.LastActivePlaylistId.Value;
        ActivePlaylist = (!string.IsNullOrWhiteSpace(savedId)
            ? snapshot.FirstOrDefault(p => string.Equals(p.Id, savedId, StringComparison.OrdinalIgnoreCase))
            : null) ?? snapshot.FirstOrDefault();
    }

    internal static void NotifySelectionChanged()
    {
        Interlocked.Increment(ref _selectionRevision);
        try
        {
            ActiveSelectionChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log($"ActiveSelectionChanged handler failed; error={ex}", isRun: IsLogEnabled);
        }
    }

    internal static void NotifyChanged()
    {
        Interlocked.Increment(ref _playlistsRevision);
        try
        {
            PlaylistsChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log($"PlaylistsChanged handler failed; error={ex}", isRun: IsLogEnabled);
        }
        Events.MainEvents.NotifyPlaylistsChanged();
    }
    #endregion
}
