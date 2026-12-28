using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Microsoft.Win32.SafeHandles;
using MyCoolPlayer.MainProject.DataModels;

namespace MyCoolPlayer.MainProject.Services.Identity;

/// <summary>Persistent record mapping a unique track GUID to its last verified location and file size.</summary>
public sealed class TrackIdentityRecord
{
    /// <summary>Gets or sets the normalized 32-character hexadecimal GUID.</summary>
    public string Guid { get; set; } = string.Empty;

    /// <summary>Gets or sets the last verified absolute file path on disk.</summary>
    public string LastKnownPath { get; set; } = string.Empty;

    /// <summary>Gets or sets the file name with extension for relocation fallback matching.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Gets or sets the last observed file size in bytes.</summary>
    public long FileSizeBytes { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the record was last updated.</summary>
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Move-proof track identity engine.
/// Stamps a unique GUID wrapped in a single BMP Unicode delimiter (<c>⧇</c>, U+29C7) into NTFS Alternate Data Streams
/// (<c>:MyCoolPlayerGuid</c>) and supported TagLibSharp Comment tags, while persisting all records in
/// <c>UserData\IdentityData\TrackIdentityIndex.json</c> using coalesced atomic background writes.
/// </summary>
public static partial class TrackIdentityService
{
    const bool IsLogEnabled = true;
    const int SaveDebounceMs = 350;
    const long MaxCoalesceWindowMs = 3500;
    const uint GenericRead = 0x80000000;
    const uint GenericWrite = 0x40000000;
    const uint FileShareReadWriteDelete = 0x00000001 | 0x00000002 | 0x00000004;
    const uint OpenExisting = 3;
    const uint CreateAlways = 2;

    static readonly int[] IoRetryDelaysMs = [40, 100, 220];
    static readonly JsonSerializerOptions CompactJson = new() { WriteIndented = false };
    static readonly Lock LoadLock = new();
    static readonly Lock SaveLock = new();
    static readonly Lock TimerLock = new();
    static readonly ConcurrentDictionary<string, TrackIdentityRecord> ByGuid = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, string> PathToGuid = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> CommentTagExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".ogg", ".oga", ".opus", ".flac", ".m4a", ".mp4", ".wma", ".wav", ".aiff", ".aif", ".wv", ".ape", ".mka", ".mkv"
    };

    static readonly Channel<bool> IndexSaveChannel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = false
    });
    static int _indexSaveWorkerStarted;
    static Task? _loadTask;
    static long _dirtyVersion;
    static long _savedVersion;
    static long _firstDirtyTickMs;
    static volatile bool _loaded;
    static volatile bool _loadFailed;

    static TrackIdentityService()
    {
        AppDomain.CurrentDomain.ProcessExit += static (_, _) => FlushPendingSaves();
    }

    /// <summary>Gets the number of unique track GUID records currently loaded in memory.</summary>
    public static int IndexedCount => ByGuid.Count;

    /// <summary>Live diagnostic state of NTFS ADS, embedded Comment tag, and UserData index GUIDs for one file.</summary>
    /// <param name="AdsGuid">GUID extracted from NTFS ADS stream, if present.</param>
    /// <param name="CommentGuid">GUID extracted from TagLib Comment field, if present.</param>
    /// <param name="IndexedGuid">GUID stored in <c>TrackIdentityIndex.json</c> for this path, if present.</param>
    public sealed record TrackGuidDiagnostics(string? AdsGuid, string? CommentGuid, string? IndexedGuid);

    // Matches ⧇<32-hex-guid>⧇ or ⧇<36-char-dashed-guid>⧇ regardless of prefix/suffix text
    [GeneratedRegex(@"⧇([0-9a-fA-F]{32}|[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})⧇", RegexOptions.Compiled)]
    private static partial Regex DelimitedGuidRegex();

    /// <summary>Loads the persistent GUID index asynchronously on a background worker once per process.</summary>
    /// <param name="ct">Optional cancellation token for the caller awaiting completion.</param>
    /// <returns>Task completing when the in-memory GUID index is ready.</returns>
    public static Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        if (_loaded)
            return Task.CompletedTask;

        Task task;
        lock (LoadLock)
        {
            if (_loaded)
                return Task.CompletedTask;
            _loadTask ??= Task.Run(EnsureLoaded, CancellationToken.None);
            task = _loadTask;
        }

        return ct.CanBeCanceled ? task.WaitAsync(ct) : task;
    }

    /// <summary>Loads the persistent GUID index from <c>UserData\IdentityData\TrackIdentityIndex.json</c> once per process.</summary>
    public static void EnsureLoaded()
    {
        if (_loaded)
            return;

        lock (LoadLock)
        {
            if (_loaded)
                return;

            Stopwatch sw = Stopwatch.StartNew();
            try
            {
                if (File.Exists(FilePaths.TrackIdentityIndex))
                {
                    using var stream = new FileStream(FilePaths.TrackIdentityIndex, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536);
                    var records = JsonSerializer.Deserialize<List<TrackIdentityRecord>>(stream);
                    if (records is not null)
                    {
                        for (int i = 0; i < records.Count; i++)
                        {
                            var rec = records[i];
                            if (string.IsNullOrWhiteSpace(rec.Guid))
                                continue;
                            ByGuid[rec.Guid] = rec;
                            if (!string.IsNullOrWhiteSpace(rec.LastKnownPath))
                                PathToGuid[rec.LastKnownPath] = rec.Guid;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _loadFailed = true;
                Log($"TrackIdentityIndex load failed; path={FilePaths.TrackIdentityIndex}; error={ex}", isRun: IsLogEnabled);
            }
            finally
            {
                _loaded = true;
                sw.Stop();
                Log($"TrackIdentityIndex initialized; records={ByGuid.Count}; loadFailed={_loadFailed}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
            }
        }
    }

    /// <summary>Performs a zero-I/O in-memory lookup of a previously indexed GUID by <paramref name="filePath"/>.</summary>
    /// <param name="filePath">Candidate track file path.</param>
    /// <returns>Indexed normalized GUID when already in memory; otherwise <see langword="null"/>.</returns>
    public static string? TryGetIndexedGuid(string? filePath)
    {
        if (!_loaded || string.IsNullOrWhiteSpace(filePath))
            return null;
        return PathToGuid.TryGetValue(filePath, out string? guid) ? guid : null;
    }

    static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Wraps a normalized GUID string inside the <c>⧇</c> Unicode delimiters.</summary>
    /// <param name="guid">Normalized GUID string.</param>
    /// <returns>Delimited token ready for NTFS ADS or Comment tag storage.</returns>
    public static string FormatDelimitedGuid(string guid) =>
        $"{AppConstants.TrackGuidDelimiter}{guid}{AppConstants.TrackGuidDelimiter}";

    /// <summary>Extracts and normalizes a <c>⧇</c>-delimited GUID from arbitrary text.</summary>
    /// <param name="text">Raw comment or stream text.</param>
    /// <returns>Normalized 32-hex GUID if found; otherwise <see langword="null"/>.</returns>
    public static string? ExtractDelimitedGuid(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return null;
        var match = DelimitedGuidRegex().Match(text);
        return match.Success ? NormalizeGuid(match.Groups[1].Value) : null;
    }

    static string NormalizeGuid(string raw) => raw.Replace("-", string.Empty).ToLowerInvariant();

    /// <summary>Inspects live NTFS ADS, TagLib Comment, and persistent UserData index GUID state for a file.</summary>
    /// <param name="filePath">Target audio file path.</param>
    /// <returns>Diagnostic snapshot of all three GUID storage locations.</returns>
    public static TrackGuidDiagnostics InspectFileGuidStatus(string filePath)
    {
        EnsureLoaded();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new TrackGuidDiagnostics(null, null, PathToGuid.TryGetValue(filePath ?? string.Empty, out string? idx0) ? idx0 : null);

        string? ads = ReadNtfsAdsGuid(filePath);
        string? comment = CommentTagExtensions.Contains(Path.GetExtension(filePath))
            ? ReadCommentTagGuid(filePath)
            : null;
        PathToGuid.TryGetValue(filePath, out string? indexed);
        return new TrackGuidDiagnostics(ads, comment, indexed);
    }

    /// <summary>Reads an existing GUID from NTFS ADS, TagLib comment, or the persistent index without modifying the file.</summary>
    /// <param name="filePath">Target audio file path.</param>
    /// <returns>Existing normalized GUID if present; otherwise <see langword="null"/>.</returns>
    public static string? ReadGuid(string filePath)
    {
        EnsureLoaded();
        if (string.IsNullOrWhiteSpace(filePath))
            return null;

        if (PathToGuid.TryGetValue(filePath, out string? indexed) && !string.IsNullOrWhiteSpace(indexed))
        {
            string? quickAds = ReadNtfsAdsGuid(filePath);
            return quickAds ?? indexed;
        }

        if (!File.Exists(filePath))
            return null;

        string? guid = ReadNtfsAdsGuid(filePath);
        if (guid is not null)
            return guid;

        if (CommentTagExtensions.Contains(Path.GetExtension(filePath)))
        {
            guid = ReadCommentTagGuid(filePath);
            if (guid is not null)
                return guid;
        }

        return null;
    }

    /// <summary>Asynchronously ensures a track has a unique GUID stamped and registered in the persistent index.</summary>
    /// <param name="track">Target track item.</param>
    /// <param name="writeCommentTag">Whether TagLib Comment stamping is permitted on this file handle.</param>
    /// <returns>Stamped or existing normalized GUID.</returns>
    public static Task<string?> EnsureTrackGuidAsync(TrackItem track, bool writeCommentTag = true) =>
        Task.Run(() => EnsureTrackGuid(track, writeCommentTag));

    /// <summary>
    /// Ensures a track has a unique GUID, stamps it into NTFS ADS and supported Comment tags (respecting <see cref="Settings"/>),
    /// updates the in-memory UserData index, and schedules a coalesced background index save.
    /// </summary>
    /// <param name="track">Target track item.</param>
    /// <param name="writeCommentTag">Whether TagLib Comment writing is safe (false when file is open for playback).</param>
    /// <param name="notifyUi">Whether to emit an immediate <see cref="Events.MainEvents.NotifyTrackIdentityUpdated"/> event.</param>
    /// <returns>Resolved or newly generated 32-hex GUID.</returns>
    public static string? EnsureTrackGuid(TrackItem track, bool writeCommentTag = true, bool notifyUi = true)
    {
        EnsureLoaded();
        if (string.IsNullOrWhiteSpace(track.FilePath) || !File.Exists(track.FilePath))
            return track.TrackGuid;

        string ext = Path.GetExtension(track.FilePath);
        bool supportsComment = CommentTagExtensions.Contains(ext);
        string? adsGuid = ReadNtfsAdsGuid(track.FilePath);
        string? tagGuid = supportsComment ? ReadCommentTagGuid(track.FilePath) : null;
        PathToGuid.TryGetValue(track.FilePath, out string? indexGuid);

        string guid = NonEmpty(adsGuid) ?? NonEmpty(tagGuid) ?? NonEmpty(track.TrackGuid) ?? NonEmpty(indexGuid) ?? Guid.NewGuid().ToString("N");
        guid = NormalizeGuid(guid);
        track.TrackGuid = guid;

        if (Settings.AutoStampGuid.Value)
        {
            if (Settings.WriteGuidToNtfsAds.Value && !string.Equals(adsGuid, guid, StringComparison.OrdinalIgnoreCase))
                TryWriteNtfsAdsGuid(track.FilePath, guid);

            if (writeCommentTag &&
                Settings.WriteGuidToComment.Value &&
                supportsComment &&
                !string.Equals(tagGuid, guid, StringComparison.OrdinalIgnoreCase))
            {
                TryWriteCommentTagGuid(track.FilePath, guid);
            }
        }

        long size = track.FileSizeBytes > 0 ? track.FileSizeBytes : track.EnsureFileSizeCached();
        RegisterIdentity(guid, track.FilePath, size);
        if (notifyUi)
            Events.MainEvents.NotifyTrackIdentityUpdated(track.FilePath);
        return guid;
    }

    /// <summary>Updates the in-memory GUID-to-path and path-to-GUID maps and schedules a debounced atomic disk save.</summary>
    /// <param name="guid">Normalized track GUID.</param>
    /// <param name="filePath">Verified track file path.</param>
    /// <param name="fileSizeBytes">Optional cached file size in bytes.</param>
    public static void RegisterIdentity(string guid, string filePath, long fileSizeBytes = 0)
    {
        EnsureLoaded();
        RegisterIdentityNoSave(guid, filePath, fileSizeBytes);
        SchedulePersistIndex();
    }

    /// <summary>
    /// Attempts to locate a moved track by its GUID (first in UserData index, then by scanning search folders
    /// checking NTFS ADS and Comment tags, with filename fallback).
    /// </summary>
    /// <param name="trackGuid">Target track GUID to locate.</param>
    /// <param name="oldPath">Previous missing file path.</param>
    /// <param name="searchRoots">Candidate root folders to scan.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Relocated full file path when found; otherwise <see langword="null"/>.</returns>
    public static async Task<string?> LocateMovedTrackAsync(
        string? trackGuid,
        string? oldPath,
        IEnumerable<string> searchRoots,
        CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        string? normalizedGuid = string.IsNullOrWhiteSpace(trackGuid) ? null : NormalizeGuid(trackGuid);

        if (normalizedGuid is not null &&
            ByGuid.TryGetValue(normalizedGuid, out var rec) &&
            File.Exists(rec.LastKnownPath))
        {
            return rec.LastKnownPath;
        }

        string? expectedName = string.IsNullOrWhiteSpace(oldPath) ? null : Path.GetFileName(oldPath);
        string[] rawRoots = searchRoots is null ? [] : [.. searchRoots];

        return await Task.Run(() =>
        {
            Stopwatch sw = Stopwatch.StartNew();
            string? resolvedMatch = null;
            int scannedFiles = 0;

            try
            {
                List<string> roots = rawRoots
                    .Where(static r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (roots.Count == 0 && !string.IsNullOrWhiteSpace(oldPath))
                {
                    string? driveRoot = Path.GetPathRoot(oldPath);
                    if (!string.IsNullOrWhiteSpace(driveRoot) && Directory.Exists(driveRoot))
                        roots.Add(driveRoot);
                }

                string? nameFallbackMatch = null;
                bool dirtyIndex = false;
                var opts = new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.System
                };

                foreach (string root in roots)
                {
                    foreach (string file in Directory.EnumerateFiles(root, "*", opts))
                    {
                        if (ct.IsCancellationRequested)
                            return null;
                        if (!Audio.FormatCatalog.IsSupportedAudioFile(file))
                            continue;
                        scannedFiles++;

                        string? foundGuid = ReadNtfsAdsGuid(file);
                        if (foundGuid is not null)
                        {
                            RegisterIdentityNoSave(foundGuid, file);
                            dirtyIndex = true;
                            if (normalizedGuid is not null && string.Equals(foundGuid, normalizedGuid, StringComparison.OrdinalIgnoreCase))
                            {
                                SchedulePersistIndex();
                                resolvedMatch = file;
                                return file;
                            }
                        }

                        if (expectedName is not null &&
                            string.Equals(Path.GetFileName(file), expectedName, StringComparison.OrdinalIgnoreCase))
                        {
                            if (normalizedGuid is not null && CommentTagExtensions.Contains(Path.GetExtension(file)))
                            {
                                string? tagG = ReadCommentTagGuid(file);
                                if (tagG is not null && string.Equals(tagG, normalizedGuid, StringComparison.OrdinalIgnoreCase))
                                {
                                    RegisterIdentity(tagG, file);
                                    resolvedMatch = file;
                                    return file;
                                }
                            }
                            nameFallbackMatch ??= file;
                        }
                    }
                }

                if (normalizedGuid is not null)
                {
                    foreach (string root in roots)
                    {
                        foreach (string file in Directory.EnumerateFiles(root, "*", opts))
                        {
                            if (ct.IsCancellationRequested)
                                return null;
                            if (!CommentTagExtensions.Contains(Path.GetExtension(file)))
                                continue;
                            string? tagG = ReadCommentTagGuid(file);
                            if (tagG is null)
                                continue;
                            RegisterIdentityNoSave(tagG, file);
                            dirtyIndex = true;
                            if (string.Equals(tagG, normalizedGuid, StringComparison.OrdinalIgnoreCase))
                            {
                                SchedulePersistIndex();
                                resolvedMatch = file;
                                return file;
                            }
                        }
                    }
                }

                if (dirtyIndex)
                    SchedulePersistIndex();
                resolvedMatch = nameFallbackMatch;
                return nameFallbackMatch;
            }
            finally
            {
                sw.Stop();
                Log($"LocateMovedTrack finished; guid={normalizedGuid ?? "none"}; scannedFiles={scannedFiles}; matched={resolvedMatch is not null}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
            }
        }, ct).ConfigureAwait(false);
    }

    static void RegisterIdentityNoSave(string guid, string filePath, long fileSizeBytes = 0)
    {
        guid = NormalizeGuid(guid);
        if (ByGuid.TryGetValue(guid, out var prev) &&
            !string.IsNullOrWhiteSpace(prev.LastKnownPath) &&
            !string.Equals(prev.LastKnownPath, filePath, StringComparison.OrdinalIgnoreCase))
        {
            PathToGuid.TryRemove(prev.LastKnownPath, out _);
        }

        long resolvedSize = fileSizeBytes > 0 ? fileSizeBytes : (prev?.FileSizeBytes ?? 0);
        ByGuid[guid] = new TrackIdentityRecord
        {
            Guid = guid,
            LastKnownPath = filePath,
            FileName = Path.GetFileName(filePath),
            FileSizeBytes = resolvedSize,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        PathToGuid[filePath] = guid;
    }

    static void SchedulePersistIndex()
    {
        if (_loadFailed)
            return;

        Interlocked.Increment(ref _dirtyVersion);
        Interlocked.CompareExchange(ref _firstDirtyTickMs, Environment.TickCount64, 0);
        if (Interlocked.CompareExchange(ref _indexSaveWorkerStarted, 1, 0) == 0)
            _ = Task.Run(RunIndexSaveChannelLoopAsync);
        IndexSaveChannel.Writer.TryWrite(true);
    }

    static async Task RunIndexSaveChannelLoopAsync()
    {
        var reader = IndexSaveChannel.Reader;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            while (reader.TryRead(out _)) { }
            long firstTick = Interlocked.Read(ref _firstDirtyTickMs);
            long waitedMs = firstTick > 0 ? Environment.TickCount64 - firstTick : 0;
            int dueMs = waitedMs >= MaxCoalesceWindowMs ? 15 : SaveDebounceMs;

            await Task.Delay(dueMs).ConfigureAwait(false);
            while (reader.TryRead(out _)) { }

            FlushBackgroundCallback();
        }
    }

    static void FlushBackgroundCallback()
    {
        _ = RunSafely(PersistIndexIfDirtyCore, operationName: "PersistTrackIdentityIndex");
    }

    /// <summary>Synchronously flushes any pending coalesced <c>TrackIdentityIndex.json</c> updates before shutdown.</summary>
    public static void FlushPendingSaves()
    {
        while (IndexSaveChannel.Reader.TryRead(out _)) { }
        Interlocked.Exchange(ref _firstDirtyTickMs, 0);

        if (Interlocked.Read(ref _dirtyVersion) <= Volatile.Read(ref _savedVersion))
            return;

        _ = RunSafely(PersistIndexIfDirtyCore, operationName: "FlushTrackIdentityIndex");
    }

    static void PersistIndexIfDirtyCore()
    {
        if (_loadFailed)
            return;

        lock (SaveLock)
        {
            if (_loadFailed)
                return;

            long targetVersion = Interlocked.Read(ref _dirtyVersion);
            if (targetVersion <= _savedVersion)
                return;

            Interlocked.Exchange(ref _firstDirtyTickMs, 0);

            Stopwatch sw = Stopwatch.StartNew();
            TrackIdentityRecord[] snapshot = [.. ByGuid.Values];
            string targetPath = FilePaths.TrackIdentityIndex;
            string? dir = Path.GetDirectoryName(targetPath);

            try
            {
                WriteJsonAtomicallyWithFallback(targetPath, dir, snapshot);
                Volatile.Write(ref _savedVersion, targetVersion);
            }
            finally
            {
                sw.Stop();
                Log($"TrackIdentityIndex persisted; records={snapshot.Length}; version={targetVersion}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
            }
        }
    }

    static void WriteJsonAtomicallyWithFallback(string targetPath, string? dir, TrackIdentityRecord[] snapshot)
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
                        JsonSerializer.Serialize(fs, snapshot, CompactJson);
                        fs.Flush(flushToDisk: false);
                    }

                    File.Move(tempPath, targetPath, overwrite: true);
                    return;
                }
                catch (DirectoryNotFoundException dirEx) when (attempt == 0 && !string.IsNullOrEmpty(dir))
                {
                    Log($"TrackIdentityIndex directory missing; recreating '{dir}'; error={dirEx.Message}", isRun: IsLogEnabled);
                    Directory.CreateDirectory(dir);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < IoRetryDelaysMs.Length)
                {
                    int delayMs = IoRetryDelaysMs[attempt];
                    Log($"TrackIdentityIndex atomic move retry {attempt + 1}/{IoRetryDelaysMs.Length} after {delayMs}ms; error={ex.Message}", isRun: IsLogEnabled);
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
            TryDeleteTempFileQuietly(tempPath);
        }

        if (primaryFailure is null)
            return;

        Log($"TrackIdentityIndex atomic .tmp move exhausted; attempting direct FileStream fallback; primaryError={primaryFailure.Message}", isRun: IsLogEnabled);
        try
        {
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            using var directStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read, 65536);
            JsonSerializer.Serialize(directStream, snapshot, CompactJson);
            directStream.Flush(flushToDisk: false);
            Log($"TrackIdentityIndex direct FileStream fallback succeeded; path={targetPath}", isRun: IsLogEnabled);
        }
        catch (Exception fallbackFailure)
        {
            throw new AggregateException("Failed to persist TrackIdentityIndex via atomic .tmp move and direct FileStream fallback.", primaryFailure, fallbackFailure);
        }
    }

    static void TryDeleteTempFileQuietly(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
        catch (Exception cleanupEx)
        {
            LogSafely($"Temp identity file cleanup skipped; tempPath={tempPath}; error={cleanupEx.Message}", isRun: IsLogEnabled);
        }
    }

    #region Comment Tag (TagLibSharp)
    static string? ReadCommentTagGuid(string filePath)
    {
        try
        {
            using var tf = TagLib.File.Create(filePath);
            return ExtractDelimitedGuid(tf.Tag?.Comment);
        }
        catch
        {
            return null;
        }
    }

    static void TryWriteCommentTagGuid(string filePath, string guid)
    {
        try
        {
            using var tf = TagLib.File.Create(filePath);
            if (tf.Tag is null)
                return;

            string existing = tf.Tag.Comment ?? string.Empty;
            string token = FormatDelimitedGuid(guid);
            if (existing.Contains(token, StringComparison.OrdinalIgnoreCase))
                return;

            string updated = DelimitedGuidRegex().IsMatch(existing)
                ? DelimitedGuidRegex().Replace(existing, token, 1)
                : string.IsNullOrWhiteSpace(existing) ? token : $"{existing.TrimEnd()} {token}";

            tf.Tag.Comment = updated;
            tf.Save();
            Log($"Stamped Comment GUID; file={Path.GetFileName(filePath)}; guid={guid}", isRun: IsLogEnabled);
        }
        catch (Exception ex)
        {
            Log($"Comment GUID write skipped; file={Path.GetFileName(filePath)}; error={ex.Message}", isRun: IsLogEnabled);
        }
    }
    #endregion

    #region NTFS Alternate Data Stream (Win32 CreateFileW)
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    static string BuildAdsPath(string filePath)
    {
        string full = Path.GetFullPath(filePath);
        string prefix = full.StartsWith(@"\\?\", StringComparison.Ordinal)
            ? full
            : full.StartsWith(@"\\", StringComparison.Ordinal)
                ? @"\\?\UNC\" + full[2..]
                : @"\\?\" + full;
        return $"{prefix}:{AppConstants.NtfsGuidStreamName}";
    }

    static string? ReadNtfsAdsGuid(string filePath)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        try
        {
            using SafeFileHandle handle = CreateFileW(BuildAdsPath(filePath), GenericRead, FileShareReadWriteDelete, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (handle.IsInvalid)
                return null;
            using var fs = new FileStream(handle, FileAccess.Read);
            using var reader = new StreamReader(fs, Encoding.UTF8);
            return ExtractDelimitedGuid(reader.ReadToEnd());
        }
        catch
        {
            return null;
        }
    }

    static void TryWriteNtfsAdsGuid(string filePath, string guid)
    {
        if (!OperatingSystem.IsWindows())
            return;
        try
        {
            using SafeFileHandle handle = CreateFileW(BuildAdsPath(filePath), GenericWrite, FileShareReadWriteDelete, IntPtr.Zero, CreateAlways, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                Log($"NTFS ADS CreateFileW failed; file={Path.GetFileName(filePath)}; win32Error={err}", isRun: IsLogEnabled);
                return;
            }
            using var fs = new FileStream(handle, FileAccess.Write);
            byte[] bytes = Encoding.UTF8.GetBytes(FormatDelimitedGuid(guid));
            fs.Write(bytes, 0, bytes.Length);
        }
        catch (Exception ex)
        {
            Log($"NTFS ADS write skipped; file={Path.GetFileName(filePath)}; error={ex.Message}", isRun: IsLogEnabled);
        }
    }
    #endregion
}
