using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;
using MyCoolPlayer.MainProject.DataModels;

namespace MyCoolPlayer.MainProject.Services.Identity;

/// <summary>Persistent record mapping a unique track GUID to its last verified location and metadata.</summary>
public sealed class TrackIdentityRecord
{
    public string Guid { get; set; } = string.Empty;
    public string LastKnownPath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Move-proof track identity engine.
/// Stamps a unique GUID wrapped in a single rare BMP Unicode delimiter ('⧇', U+29C7) into BOTH:
/// 1) NTFS Alternate Data Streams (:MyCoolPlayerGuid) when on NTFS, and
/// 2) Embedded Comment tags via TagLibSharp on supported formats (preserving any surrounding comment text).
/// All GUID records are retained permanently in UserData\IdentityData\TrackIdentityIndex.json and never deleted during scans.
/// </summary>
public static partial class TrackIdentityService
{
    const bool IsLogEnabled = true;

    static readonly object SaveLock = new();
    static readonly ConcurrentDictionary<string, TrackIdentityRecord> ByGuid = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, string> PathToGuid = new(StringComparer.OrdinalIgnoreCase);
    static bool _loaded;
    static bool _loadFailed;

    // Matches ⧇<32-hex-guid>⧇ or ⧇<36-char-dashed-guid>⧇ regardless of prefix/suffix text
    [GeneratedRegex(@"⧇([0-9a-fA-F]{32}|[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})⧇", RegexOptions.Compiled)]
    private static partial Regex DelimitedGuidRegex();

    // Formats where TagLibSharp reliably reads and writes Comment metadata without risk of structural corruption
    static readonly HashSet<string> CommentTagExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".ogg", ".oga", ".opus", ".flac", ".m4a", ".mp4", ".wma", ".wav", ".aiff", ".aif", ".wv", ".ape", ".mka", ".mkv"
    };

    public static int IndexedCount => ByGuid.Count;

    /// <summary>Loads the persistent GUID index from UserData once per process.</summary>
    public static void EnsureLoaded()
    {
        if (_loaded) return;
        lock (SaveLock)
        {
            if (_loaded) return;
            try
            {
                if (File.Exists(FilePaths.TrackIdentityIndex))
                {
                    string json = File.ReadAllText(FilePaths.TrackIdentityIndex, Encoding.UTF8);
                    var records = JsonSerializer.Deserialize<List<TrackIdentityRecord>>(json);
                    if (records is not null)
                    {
                        foreach (var rec in records)
                        {
                            if (string.IsNullOrWhiteSpace(rec.Guid)) continue;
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
                Log($"Failed to load TrackIdentityIndex: {ex.Message}", isRun: IsLogEnabled);
            }
            _loaded = true;
        }
    }

    static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static string FormatDelimitedGuid(string guid) =>
        $"{AppConstants.TrackGuidDelimiter}{guid}{AppConstants.TrackGuidDelimiter}";

    public static string? ExtractDelimitedGuid(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var match = DelimitedGuidRegex().Match(text);
        return match.Success ? NormalizeGuid(match.Groups[1].Value) : null;
    }

    static string NormalizeGuid(string raw) => raw.Replace("-", string.Empty).ToLowerInvariant();

    public sealed record TrackGuidDiagnostics(string? AdsGuid, string? CommentGuid, string? IndexedGuid);

    /// <summary>Inspects live NTFS ADS, TagLib Comment, and persistent UserData index GUID state for a file.</summary>
    public static TrackGuidDiagnostics InspectFileGuidStatus(string filePath)
    {
        EnsureLoaded();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new TrackGuidDiagnostics(null, null, PathToGuid.TryGetValue(filePath ?? string.Empty, out string? idx0) ? idx0 : null);

        string? ads = ReadNtfsAdsGuid(filePath);
        string? comment = ReadCommentTagGuid(filePath);
        PathToGuid.TryGetValue(filePath, out string? indexed);
        return new TrackGuidDiagnostics(ads, comment, indexed);
    }

    /// <summary>Reads an existing GUID from NTFS ADS, TagLib comment, or the persistent index without modifying the file.</summary>
    public static string? ReadGuid(string filePath)
    {
        EnsureLoaded();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;

        string? guid = ReadNtfsAdsGuid(filePath);
        if (guid is not null) return guid;

        guid = ReadCommentTagGuid(filePath);
        if (guid is not null) return guid;

        return PathToGuid.TryGetValue(filePath, out string? indexed) ? indexed : null;
    }

    /// <summary>
    /// Ensures a track has a unique GUID, stamps it into NTFS ADS and supported Comment tags (respecting Settings),
    /// and updates the persistent UserData index without deleting any existing entries.
    /// </summary>
    public static Task<string?> EnsureTrackGuidAsync(TrackItem track, bool writeCommentTag = true) =>
        Task.Run(() => EnsureTrackGuid(track, writeCommentTag));

    public static string? EnsureTrackGuid(TrackItem track, bool writeCommentTag = true)
    {
        EnsureLoaded();
        if (string.IsNullOrWhiteSpace(track.FilePath) || !File.Exists(track.FilePath))
            return track.TrackGuid;

        string? adsGuid = ReadNtfsAdsGuid(track.FilePath);
        string? tagGuid = CommentTagExtensions.Contains(Path.GetExtension(track.FilePath))
            ? ReadCommentTagGuid(track.FilePath)
            : null;
        PathToGuid.TryGetValue(track.FilePath, out string? indexGuid);

        string guid = NonEmpty(adsGuid) ?? NonEmpty(tagGuid) ?? NonEmpty(track.TrackGuid) ?? NonEmpty(indexGuid) ?? Guid.NewGuid().ToString("N");
        guid = NormalizeGuid(guid);
        track.TrackGuid = guid;

        if (Settings.AutoStampGuid.Value)
        {
            if (Settings.WriteGuidToNtfsAds.Value && adsGuid != guid)
                TryWriteNtfsAdsGuid(track.FilePath, guid);

            if (writeCommentTag &&
                Settings.WriteGuidToComment.Value &&
                CommentTagExtensions.Contains(Path.GetExtension(track.FilePath)) &&
                tagGuid != guid)
            {
                TryWriteCommentTagGuid(track.FilePath, guid);
            }
        }

        long size = track.FileSizeBytes;
        if (size <= 0)
        {
            try { size = new FileInfo(track.FilePath).Length; }
            catch (Exception ex) { Log($"Track file size probe failed for '{Path.GetFileName(track.FilePath)}': {ex.Message}", isRun: IsLogEnabled); }
        }

        RegisterIdentity(guid, track.FilePath, size);
        Events.MainEvents.NotifyTrackIdentityUpdated(track.FilePath);
        return guid;
    }

    public static void RegisterIdentity(string guid, string filePath, long fileSizeBytes = 0)
    {
        EnsureLoaded();
        guid = NormalizeGuid(guid);
        if (ByGuid.TryGetValue(guid, out var prev) &&
            !string.IsNullOrWhiteSpace(prev.LastKnownPath) &&
            !string.Equals(prev.LastKnownPath, filePath, StringComparison.OrdinalIgnoreCase))
        {
            PathToGuid.TryRemove(prev.LastKnownPath, out _);
        }
        ByGuid[guid] = new TrackIdentityRecord
        {
            Guid = guid,
            LastKnownPath = filePath,
            FileName = Path.GetFileName(filePath),
            FileSizeBytes = fileSizeBytes,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        PathToGuid[filePath] = guid;
        PersistIndex();
    }

    /// <summary>
    /// Attempts to locate a moved track by its GUID (first in UserData index, then by scanning search folders
    /// checking NTFS ADS and Comment tags, with filename+size fallback).
    /// </summary>
    public static async Task<string?> LocateMovedTrackAsync(
        string? trackGuid,
        string? oldPath,
        IEnumerable<string> searchRoots,
        CancellationToken ct = default)
    {
        EnsureLoaded();
        string? normalizedGuid = string.IsNullOrWhiteSpace(trackGuid) ? null : NormalizeGuid(trackGuid);

        // 1. Instant hit from UserData index
        if (normalizedGuid is not null &&
            ByGuid.TryGetValue(normalizedGuid, out var rec) &&
            File.Exists(rec.LastKnownPath))
        {
            return rec.LastKnownPath;
        }

        string? expectedName = string.IsNullOrWhiteSpace(oldPath) ? null : Path.GetFileName(oldPath);
        string? nameFallbackMatch = null;

        List<string> roots = searchRoots
            .Where(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (roots.Count == 0 && !string.IsNullOrWhiteSpace(oldPath))
        {
            string? driveRoot = Path.GetPathRoot(oldPath);
            if (!string.IsNullOrWhiteSpace(driveRoot) && Directory.Exists(driveRoot))
                roots.Add(driveRoot);
        }

        return await Task.Run(() =>
        {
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
                    if (ct.IsCancellationRequested) return null;
                    if (!Audio.FormatCatalog.IsSupportedAudioFile(file)) continue;

                    // Fast NTFS ADS check (~0.1ms)
                    string? foundGuid = ReadNtfsAdsGuid(file);
                    if (foundGuid is not null)
                    {
                        RegisterIdentityNoSave(foundGuid, file);
                        if (normalizedGuid is not null && string.Equals(foundGuid, normalizedGuid, StringComparison.OrdinalIgnoreCase))
                        {
                            PersistIndex();
                            return file;
                        }
                    }

                    // Filename match candidate (also verify TagLib comment on matching filename first!)
                    if (expectedName is not null &&
                        string.Equals(Path.GetFileName(file), expectedName, StringComparison.OrdinalIgnoreCase))
                    {
                        if (normalizedGuid is not null && CommentTagExtensions.Contains(Path.GetExtension(file)))
                        {
                            string? tagG = ReadCommentTagGuid(file);
                            if (tagG is not null && string.Equals(tagG, normalizedGuid, StringComparison.OrdinalIgnoreCase))
                            {
                                RegisterIdentity(tagG, file);
                                return file;
                            }
                        }
                        nameFallbackMatch ??= file;
                    }
                }
            }

            // Deep pass: check TagLib comments if file was both moved AND renamed on non-NTFS volume
            if (normalizedGuid is not null)
            {
                foreach (string root in roots)
                {
                    foreach (string file in Directory.EnumerateFiles(root, "*", opts))
                    {
                        if (ct.IsCancellationRequested) return null;
                        if (!CommentTagExtensions.Contains(Path.GetExtension(file))) continue;
                        string? tagG = ReadCommentTagGuid(file);
                        if (tagG is null) continue;
                        RegisterIdentityNoSave(tagG, file);
                        if (string.Equals(tagG, normalizedGuid, StringComparison.OrdinalIgnoreCase))
                        {
                            PersistIndex();
                            return file;
                        }
                    }
                }
            }

            PersistIndex();
            return nameFallbackMatch;
        }, ct).ConfigureAwait(false);
    }

    static void RegisterIdentityNoSave(string guid, string filePath)
    {
        guid = NormalizeGuid(guid);
        if (ByGuid.TryGetValue(guid, out var prev) &&
            !string.IsNullOrWhiteSpace(prev.LastKnownPath) &&
            !string.Equals(prev.LastKnownPath, filePath, StringComparison.OrdinalIgnoreCase))
        {
            PathToGuid.TryRemove(prev.LastKnownPath, out _);
        }
        ByGuid[guid] = new TrackIdentityRecord
        {
            Guid = guid,
            LastKnownPath = filePath,
            FileName = Path.GetFileName(filePath),
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        PathToGuid[filePath] = guid;
    }

    static void PersistIndex()
    {
        if (_loadFailed) return;
        lock (SaveLock)
        {
            if (_loadFailed) return;
            string temp = $"{FilePaths.TrackIdentityIndex}.{Guid.NewGuid():N}.tmp";
            try
            {
                string? dir = Path.GetDirectoryName(FilePaths.TrackIdentityIndex);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var list = ByGuid.Values.ToList();
                File.WriteAllText(temp, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = false }), Encoding.UTF8);
                File.Move(temp, FilePaths.TrackIdentityIndex, overwrite: true);
            }
            catch (Exception ex)
            {
                Log($"Failed to persist TrackIdentityIndex: {ex.Message}", isRun: IsLogEnabled);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch { }
            }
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
            if (tf.Tag is null) return;

            string existing = tf.Tag.Comment ?? string.Empty;
            string token = FormatDelimitedGuid(guid);
            if (existing.Contains(token, StringComparison.OrdinalIgnoreCase)) return;

            string updated = DelimitedGuidRegex().IsMatch(existing)
                ? DelimitedGuidRegex().Replace(existing, token, 1)
                : string.IsNullOrWhiteSpace(existing) ? token : $"{existing.TrimEnd()} {token}";

            tf.Tag.Comment = updated;
            tf.Save();
            Log($"Stamped Comment GUID into '{Path.GetFileName(filePath)}'", isRun: IsLogEnabled);
        }
        catch (Exception ex)
        {
            Log($"Comment GUID write skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }
    }
    #endregion

    #region NTFS Alternate Data Stream (Win32 CreateFileW)
    const uint GENERIC_READ = 0x80000000;
    const uint GENERIC_WRITE = 0x40000000;
    const uint FILE_SHARE_READ_WRITE = 0x00000001 | 0x00000002 | 0x00000004;
    const uint OPEN_EXISTING = 3;
    const uint CREATE_ALWAYS = 2;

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
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using SafeFileHandle handle = CreateFileW(BuildAdsPath(filePath), GENERIC_READ, FILE_SHARE_READ_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (handle.IsInvalid) return null;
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
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using SafeFileHandle handle = CreateFileW(BuildAdsPath(filePath), GENERIC_WRITE, FILE_SHARE_READ_WRITE, IntPtr.Zero, CREATE_ALWAYS, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                Log($"NTFS ADS CreateFileW failed for '{Path.GetFileName(filePath)}' (Win32={err})", isRun: IsLogEnabled);
                return;
            }
            using var fs = new FileStream(handle, FileAccess.Write);
            byte[] bytes = Encoding.UTF8.GetBytes(FormatDelimitedGuid(guid));
            fs.Write(bytes, 0, bytes.Length);
        }
        catch (Exception ex)
        {
            Log($"NTFS ADS write skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }
    }
    #endregion
}
