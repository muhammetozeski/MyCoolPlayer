using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Localization;
using MyCoolPlayer.MainProject.Services.Identity;

namespace MyCoolPlayer.MainProject.Services.Playlists;

/// <summary>
/// Exports playlists and reports to portable bundles, <c>.mcppl</c>, <c>.m3u8</c>, <c>.pls</c>, <c>.dpl</c>,
/// HTML, JSON, CSV, Markdown, plain text, missing-track reports, and workspace backup ZIP archives using atomic writes and retry resilience.
/// </summary>
public static class PlaylistExportService
{
    const bool IsLogEnabled = true;

    /// <summary>
    /// Exports a portable folder bundle containing resilient copies of all existing tracks plus relative
    /// <c>.mcppl</c> and <c>.m3u8</c> playlists with live item progress and cancellation support.
    /// </summary>
    /// <param name="playlist">Source playlist to bundle.</param>
    /// <param name="parentFolder">Destination parent folder where the playlist subdirectory is created.</param>
    /// <param name="ct">Optional cancellation token.</param>
    /// <returns>Number of copied audio files and the resulting bundle folder path.</returns>
    public static async Task<(int Copied, string BundleFolder)> ExportPortableBundleAsync(
        PlaylistDocument playlist,
        string parentFolder,
        CancellationToken ct = default)
    {
        var snapshot = playlist.GetTracksSnapshot();
        string opLabel = Strings.BulkOpBundleExport;
        var scope = PlaylistService.BeginBulkOperationScope("bundle-export", opLabel, snapshot.Length, ct);
        CancellationToken linkedCt = scope.Token;
        Stopwatch sw = Stopwatch.StartNew();
        int processed = 0;
        int copied = 0;
        string safeName = PlaylistService.SanitizeFileName(playlist.Name);
        string bundleDir = Path.Combine(parentFolder, safeName);

        try
        {
            return await Task.Run(async () =>
            {
                string tracksDir = Path.Combine(bundleDir, "Tracks");
                Directory.CreateDirectory(tracksDir);

                List<TrackItem> bundledTracks = [];
                HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
                Stopwatch flushSw = Stopwatch.StartNew();

                for (int i = 0; i < snapshot.Length; i++)
                {
                    if (linkedCt.IsCancellationRequested)
                        break;
                    processed = i + 1;
                    var t = snapshot[i];
                    if (!File.Exists(t.FilePath))
                        continue;

                    string fileName = Path.GetFileName(t.FilePath);
                    string baseName = Path.GetFileNameWithoutExtension(fileName);
                    string ext = Path.GetExtension(fileName);
                    string candidate = fileName;
                    int n = 2;
                    while (!usedNames.Add(candidate))
                        candidate = $"{baseName}_{n++}{ext}";

                    string dstPath = Path.Combine(tracksDir, candidate);
                    string srcPath = t.FilePath;
                    await Resilience.ExecuteResilientlyAsync(
                        token =>
                        {
                            token.ThrowIfCancellationRequested();
                            File.Copy(srcPath, dstPath, overwrite: true);
                            return Task.CompletedTask;
                        },
                        static ex => ex is IOException or UnauthorizedAccessException,
                        linkedCt,
                        retryCount: 2,
                        attemptTimeout: TimeSpan.FromSeconds(30),
                        totalTimeout: TimeSpan.FromSeconds(90)).ConfigureAwait(false);
                    copied++;

                    var copy = TrackItem.FromFilePath(dstPath);
                    copy.Title = t.Title;
                    copy.Artist = t.Artist;
                    copy.DurationSeconds = t.DurationSeconds;
                    copy.TrackGuid = t.TrackGuid;
                    copy.Rating = t.Rating;
                    copy.GainDb = t.GainDb;
                    copy.Note = t.Note;
                    copy.Bookmarks = [.. t.Bookmarks];
                    copy.RebuildSearchKey();
                    bundledTracks.Add(copy);

                    if (copied == 1 || flushSw.ElapsedMilliseconds >= PlaylistService.StreamingFlushIntervalMs)
                    {
                        PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "bundle-export", opLabel, processed, snapshot.Length, copied));
                        flushSw.Restart();
                    }
                }

                var bundleDoc = new PlaylistDocument
                {
                    Id = playlist.Id,
                    Name = playlist.Name,
                    FilePath = Path.Combine(bundleDir, safeName + AppConstants.CustomPlaylistExtension),
                    Tracks = bundledTracks
                };
                PlaylistService.SavePlaylistNow(bundleDoc);

                var sb = new StringBuilder();
                sb.AppendLine("#EXTM3U");
                foreach (var bt in bundledTracks)
                {
                    sb.AppendLine($"#EXTINF:{(int)Math.Round(bt.DurationSeconds)},{bt.DisplayTitle}");
                    sb.AppendLine($"Tracks/{Path.GetFileName(bt.FilePath)}");
                }
                WriteTextAtomically(Path.Combine(bundleDir, safeName + ".m3u8"), sb.ToString(), PlaylistService.Utf8NoBom);
                return (copied, bundleDir);
            }, CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            PlaylistService.EndBulkOperationScope(scope, "bundle-export", opLabel, processed, snapshot.Length, copied);
            sw.Stop();
            Log($"ExportPortableBundle finished; playlist={playlist.Name}; copied={copied}; bundleDir={bundleDir}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Creates a timestamped atomic ZIP snapshot of all <c>.mcppl</c> playlists, GUID index, layout config, settings, and EQ presets.</summary>
    /// <returns>Final backup ZIP path and number of archived files.</returns>
    public static (string ZipPath, int FileCount) CreateWorkspaceBackupZip()
    {
        Stopwatch sw = Stopwatch.StartNew();
        PlaylistService.FlushPendingSaves();
        TrackIdentityService.FlushPendingSaves();

        string backupsDir = Path.Combine(AppPaths.UserData, "Backups");
        Directory.CreateDirectory(backupsDir);
        string zipPath = Path.Combine(backupsDir, $"MyCoolPlayer_Backup_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
        string tempZipPath = $"{zipPath}.{Guid.NewGuid():N}.tmp";
        int count = 0;

        try
        {
            using (var archive = ZipFile.Open(tempZipPath, ZipArchiveMode.Create))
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
                if (File.Exists(AppConstants.ConfigFileName))
                {
                    archive.CreateEntryFromFile(AppConstants.ConfigFileName, "SettingsData/config.txt", CompressionLevel.Optimal);
                    count++;
                }
                string eqFile = Path.Combine(AppPaths.UserData, "EqPresets.json");
                if (File.Exists(eqFile))
                {
                    archive.CreateEntryFromFile(eqFile, "EqPresets.json", CompressionLevel.Optimal);
                    count++;
                }
            }

            File.Move(tempZipPath, zipPath, overwrite: true);
            return (zipPath, count);
        }
        finally
        {
            try
            {
                if (File.Exists(tempZipPath))
                    File.Delete(tempZipPath);
            }
            catch (Exception cleanupEx)
            {
                LogSafely($"Temp backup ZIP cleanup skipped; tempPath={tempZipPath}; error={cleanupEx.Message}", isRun: IsLogEnabled);
            }
            sw.Stop();
            Log($"Created workspace backup '{Path.GetFileName(zipPath)}'; fileCount={count}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Exports <paramref name="playlist"/> immediately to <paramref name="targetPath"/> in lossless <c>.mcppl</c> JSONL format.</summary>
    /// <param name="playlist">Playlist to export.</param>
    /// <param name="targetPath">Destination file path.</param>
    public static void ExportMcppl(PlaylistDocument playlist, string targetPath)
    {
        var clone = new PlaylistDocument
        {
            Id = playlist.Id,
            Name = playlist.Name,
            HotkeySlot = playlist.HotkeySlot,
            FilePath = targetPath,
            Tracks = [.. playlist.GetTracksSnapshot()]
        };
        PlaylistService.SavePlaylistNow(clone);
    }

    /// <summary>Exports <paramref name="playlist"/> atomically in standard Winamp/Foobar2000 <c>.pls</c> format.</summary>
    /// <param name="playlist">Playlist to export.</param>
    /// <param name="targetPath">Destination file path.</param>
    public static void ExportPls(PlaylistDocument playlist, string targetPath)
    {
        Stopwatch sw = Stopwatch.StartNew();
        var tracks = playlist.GetTracksSnapshot();
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("[playlist]");
            for (int i = 0; i < tracks.Length; i++)
            {
                var t = tracks[i];
                int n = i + 1;
                sb.AppendLine($"File{n}={t.FilePath}");
                sb.AppendLine($"Title{n}={t.DisplayTitle}");
                sb.AppendLine($"Length{n}={(t.DurationSeconds > 0 ? (int)Math.Round(t.DurationSeconds) : -1)}");
            }
            sb.AppendLine($"NumberOfEntries={tracks.Length}");
            sb.AppendLine("Version=2");
            WriteTextAtomically(targetPath, sb.ToString(), PlaylistService.Utf8NoBom);
        }
        finally
        {
            sw.Stop();
            Log($"Exported PLS '{targetPath}' ({tracks.Length} tracks); elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Exports all playlists into <paramref name="folderPath"/> as standard UTF-8 <c>.m3u8</c> files.</summary>
    /// <param name="folderPath">Destination directory.</param>
    /// <returns>Count of exported playlists and total tracks written.</returns>
    public static (int ExportedCount, int TotalTracks) ExportAllPlaylistsAsM3u8(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return (0, 0);
        Stopwatch sw = Stopwatch.StartNew();
        int count = 0, tracks = 0;
        try
        {
            Directory.CreateDirectory(folderPath);
            HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
            foreach (var pl in PlaylistService.Playlists)
            {
                string safe = PlaylistService.SanitizeFileName(pl.Name);
                string baseName = string.IsNullOrWhiteSpace(safe) ? "Playlist" : safe;
                string candidate = baseName;
                int n = 2;
                while (!usedNames.Add(candidate))
                    candidate = $"{baseName}_{n++}";
                string target = Path.Combine(folderPath, candidate + ".m3u8");
                ExportM3u8(pl, target);
                count++;
                tracks += pl.TrackCount;
            }
            return (count, tracks);
        }
        finally
        {
            sw.Stop();
            Log($"ExportAllPlaylistsAsM3u8 finished; folder={folderPath}; count={count}; tracks={tracks}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Exports every playlist into <paramref name="folderPath"/> using lossless JSONL <c>.mcppl</c> format.</summary>
    /// <param name="folderPath">Destination directory.</param>
    /// <returns>Count of exported playlists and total tracks written.</returns>
    public static (int ExportedCount, int TotalTracks) ExportAllPlaylistsAsMcppl(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return (0, 0);
        Stopwatch sw = Stopwatch.StartNew();
        int count = 0, tracks = 0;
        try
        {
            Directory.CreateDirectory(folderPath);
            HashSet<string> usedNames = new(StringComparer.OrdinalIgnoreCase);
            foreach (var pl in PlaylistService.Playlists)
            {
                string safe = PlaylistService.SanitizeFileName(pl.Name);
                string baseName = string.IsNullOrWhiteSpace(safe) ? "Playlist" : safe;
                string candidate = baseName;
                int n = 2;
                while (!usedNames.Add(candidate))
                    candidate = $"{baseName}_{n++}";
                string target = Path.Combine(folderPath, candidate + ".mcppl");
                ExportMcppl(pl, target);
                count++;
                tracks += pl.TrackCount;
            }
            return (count, tracks);
        }
        finally
        {
            sw.Stop();
            Log($"ExportAllPlaylistsAsMcppl finished; folder={folderPath}; count={count}; tracks={tracks}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Exports <paramref name="playlist"/> atomically in PotPlayer <c>.dpl</c> format.</summary>
    /// <param name="playlist">Playlist to export.</param>
    /// <param name="targetPath">Destination file path.</param>
    public static void ExportDpl(PlaylistDocument playlist, string targetPath)
    {
        Stopwatch sw = Stopwatch.StartNew();
        var tracks = playlist.GetTracksSnapshot();
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("DAUMPLAYLIST");
            sb.AppendLine("playtime=0");
            sb.AppendLine("topindex=0");
            sb.AppendLine("saveplaypos=0");
            for (int i = 0; i < tracks.Length; i++)
            {
                var t = tracks[i];
                int n = i + 1;
                sb.AppendLine($"{n}*file*{t.FilePath}");
                sb.AppendLine($"{n}*title*{t.DisplayTitle}");
                if (t.DurationSeconds > 0)
                    sb.AppendLine($"{n}*duration2*{(long)Math.Round(t.DurationSeconds * 1000.0)}");
                sb.AppendLine($"{n}*played*0");
            }
            WriteTextAtomically(targetPath, sb.ToString(), PlaylistService.Utf8WithBom);
        }
        finally
        {
            sw.Stop();
            Log($"Exported DPL '{targetPath}' ({tracks.Length} tracks); elapsedMs={sw.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Exports missing tracks from <paramref name="playlist"/> atomically to a plain-text report.</summary>
    /// <param name="playlist">Playlist to inspect.</param>
    /// <param name="targetPath">Destination report path.</param>
    /// <returns>Number of missing tracks reported.</returns>
    public static int ExportMissingReport(PlaylistDocument playlist, string targetPath)
    {
        var tracks = playlist.GetTracksSnapshot();
        var missing = tracks.Where(static t => t.IsMissing).ToList();
        if (missing.Count == 0)
            return 0;
        var sb = new StringBuilder();
        sb.AppendLine(string.Format(Strings.MissingReportSingleHeaderFormat, playlist.Name));
        sb.AppendLine(string.Format(Strings.MissingReportSingleMetaFormat, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), missing.Count, tracks.Length));
        sb.AppendLine(new string('-', 72));
        for (int i = 0; i < missing.Count; i++)
        {
            var t = missing[i];
            string guid = string.IsNullOrWhiteSpace(t.TrackGuid) ? Strings.MissingReportNoGuid : TrackIdentityService.FormatDelimitedGuid(t.TrackGuid);
            sb.AppendLine($"{i + 1,3}. {t.DisplayTitle}");
            sb.AppendLine($"     {Strings.MissingReportPathLabel,-4}: {t.FilePath}");
            sb.AppendLine($"     GUID: {guid}");
        }
        WriteTextAtomically(targetPath, sb.ToString(), PlaylistService.Utf8NoBom);
        return missing.Count;
    }

    /// <summary>Exports missing tracks across all playlists grouped by playlist name atomically.</summary>
    /// <param name="targetPath">Destination report path.</param>
    /// <returns>Count of affected playlists and total missing tracks reported.</returns>
    public static (int PlaylistsWithMissing, int TotalMissing) ExportAllMissingReport(string targetPath)
    {
        var groups = PlaylistService.Playlists
            .Select(static p => (Playlist: p, AllCount: p.TrackCount, Missing: p.GetTracksSnapshot().Where(static t => t.IsMissing).ToList()))
            .Where(static x => x.Missing.Count > 0)
            .ToList();
        if (groups.Count == 0)
            return (0, 0);

        int total = groups.Sum(static g => g.Missing.Count);
        var sb = new StringBuilder();
        sb.AppendLine(Strings.MissingReportAllHeader);
        sb.AppendLine(string.Format(Strings.MissingReportAllMetaFormat, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), groups.Count, total));
        sb.AppendLine(new string('=', 72));
        foreach (var g in groups)
        {
            sb.AppendLine();
            sb.AppendLine(string.Format(Strings.MissingReportGroupHeaderFormat, g.Playlist.Name, g.Missing.Count, g.AllCount));
            sb.AppendLine(new string('-', 72));
            for (int i = 0; i < g.Missing.Count; i++)
            {
                var t = g.Missing[i];
                string guid = string.IsNullOrWhiteSpace(t.TrackGuid) ? Strings.MissingReportNoGuid : TrackIdentityService.FormatDelimitedGuid(t.TrackGuid);
                sb.AppendLine($"{i + 1,3}. {t.DisplayTitle}");
                sb.AppendLine($"     {Strings.MissingReportPathLabel,-4}: {t.FilePath}");
                sb.AppendLine($"     GUID: {guid}");
            }
        }
        WriteTextAtomically(targetPath, sb.ToString(), PlaylistService.Utf8NoBom);
        return (groups.Count, total);
    }

    /// <summary>Formats <paramref name="playlist"/> as numbered plain text for clipboard sharing.</summary>
    /// <param name="playlist">Playlist to format.</param>
    /// <returns>Formatted plain-text track listing.</returns>
    public static string FormatPlaylistAsText(PlaylistDocument playlist)
    {
        var tracks = playlist.GetTracksSnapshot();
        var sb = new StringBuilder();
        sb.AppendLine($"{playlist.Name} ({tracks.Length})");
        for (int i = 0; i < tracks.Length; i++)
        {
            var t = tracks[i];
            string artist = string.IsNullOrWhiteSpace(t.Artist) ? string.Empty : $"{t.Artist} - ";
            string dur = t.DurationSeconds > 0 ? $" [{t.FormattedDuration}]" : string.Empty;
            sb.AppendLine($"{i + 1:D2}. {artist}{t.DisplayTitle}{dur}");
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Exports a self-contained dark studio offline HTML report atomically with live search filtering.</summary>
    /// <param name="playlist">Playlist to export.</param>
    /// <param name="targetPath">Destination HTML file path.</param>
    /// <returns>Number of tracks included in the report.</returns>
    public static int ExportAsHtml(PlaylistDocument playlist, string targetPath)
    {
        static string H(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
        var tracks = playlist.GetTracksSnapshot();
        double totalSec = tracks.Where(static t => t.DurationSeconds > 0).Sum(static t => t.DurationSeconds);
        string totalDur = TimeSpan.FromSeconds(totalSec).TotalHours >= 1
            ? TimeSpan.FromSeconds(totalSec).ToString(@"hh\:mm\:ss")
            : TimeSpan.FromSeconds(totalSec).ToString(@"mm\:ss");
        var sb = new StringBuilder();
        sb.AppendLine($"<!DOCTYPE html><html lang=\"{H(Strings.HtmlReportLangCode)}\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
        sb.AppendLine($"<title>{H(playlist.Name)} — MyCoolPlayer</title>");
        sb.AppendLine("<style>body{margin:0;padding:20px;background:#090b10;color:#e2e8f0;font:13px/1.45 'Segoe UI',system-ui,sans-serif}h1{margin:0 0 6px;font-size:18px;color:#f8fafc}.meta{color:#94a3b8;font-size:12px;margin-bottom:14px}input{width:100%;max-width:380px;padding:7px 10px;margin-bottom:12px;background:#111622;color:#f1f5f9;border:1px solid #263147;border-radius:6px;outline:none}table{width:100%;border-collapse:collapse;background:#0e131e;border:1px solid #1e293b;border-radius:8px;overflow:hidden}th,td{padding:7px 10px;border-bottom:1px solid #172033;text-align:left}th{background:#121929;color:#94a3b8;font-size:11px;text-transform:uppercase;letter-spacing:.4px}tr:hover{background:#151e30}.num,.dur,.pc{text-align:right;font-variant-numeric:tabular-nums;color:#94a3b8}.fmt{display:inline-block;padding:1px 6px;border-radius:4px;background:#1e293b;color:#7dd3fc;font:600 11px Consolas,monospace}.star{color:#fbbf24}.note{color:#a78bfa;font-size:12px}</style></head><body>");
        sb.AppendLine($"<h1>{H(playlist.Name)}</h1>");
        sb.AppendLine($"<div class=\"meta\">{H(string.Format(Strings.HtmlReportMetaFormat, tracks.Length, totalDur))}</div>");
        sb.AppendLine($"<input id=\"q\" type=\"search\" placeholder=\"{H(Strings.HtmlReportSearchPlaceholder)}\" oninput=\"const v=this.value.toLowerCase();for(const r of document.querySelectorAll('tbody tr'))r.style.display=r.textContent.toLowerCase().includes(v)?'':'none';\">");
        sb.AppendLine($"<table><thead><tr><th class=\"num\">#</th><th>{H(Strings.HtmlReportColTrack)}</th><th>{H(Strings.HtmlReportColArtist)}</th><th>{H(Strings.HtmlReportColFormat)}</th><th class=\"dur\">{H(Strings.HtmlReportColDuration)}</th><th>{H(Strings.HtmlReportColRating)}</th><th class=\"pc\">{H(Strings.HtmlReportColPlays)}</th><th>{H(Strings.HtmlReportColNote)}</th></tr></thead><tbody>");
        for (int i = 0; i < tracks.Length; i++)
        {
            var t = tracks[i];
            string stars = t.Rating > 0 ? new string('★', Math.Clamp(t.Rating, 1, 5)) : string.Empty;
            sb.AppendLine($"<tr><td class=\"num\">{i + 1}</td><td>{H(t.DisplayTitle)}</td><td>{H(t.Artist)}</td><td><span class=\"fmt\">{H(t.FormatBadge)}</span></td><td class=\"dur\">{H(t.DurationSeconds > 0 ? t.FormattedDuration : string.Empty)}</td><td class=\"star\">{stars}</td><td class=\"pc\">{(t.PlayCount > 0 ? t.PlayCount.ToString() : string.Empty)}</td><td class=\"note\">{H(t.Note)}</td></tr>");
        }
        sb.AppendLine("</tbody></table></body></html>");
        WriteTextAtomically(targetPath, sb.ToString(), PlaylistService.Utf8NoBom);
        return tracks.Length;
    }

    /// <summary>Exports full playlist metadata and tracks atomically as indented UTF-8 JSON.</summary>
    /// <param name="playlist">Playlist to export.</param>
    /// <param name="targetPath">Destination JSON file path.</param>
    /// <returns>Number of tracks serialized.</returns>
    public static int ExportAsJson(PlaylistDocument playlist, string targetPath)
    {
        var tracks = playlist.GetTracksSnapshot();
        var payload = new
        {
            name = playlist.Name,
            exportedAtUtc = DateTime.UtcNow.ToString("O"),
            trackCount = tracks.Length,
            totalDurationSec = Math.Round(tracks.Where(static t => t.DurationSeconds > 0).Sum(static t => t.DurationSeconds), 2),
            tracks = tracks.Select(static (t, i) => new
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
                bookmarks = t.Bookmarks.Select(static b => new { seconds = Math.Round(b.Seconds, 2), label = b.Label }).ToArray()
            }).ToArray()
        };
        WriteTextAtomically(targetPath, JsonSerializer.Serialize(payload, PlaylistService.IndentedExportJson), PlaylistService.Utf8NoBom);
        return tracks.Length;
    }

    /// <summary>Formats a concise plain-text statistics report for clipboard sharing.</summary>
    /// <param name="playlist">Playlist to summarize.</param>
    /// <returns>Formatted summary text.</returns>
    public static string FormatPlaylistStatsSummary(PlaylistDocument playlist)
    {
        var tracks = playlist.GetTracksSnapshot();
        int total = tracks.Length;
        int missing = playlist.MissingCount;
        int existing = Math.Max(0, total - missing);
        int guidCount = tracks.Count(static t => !string.IsNullOrWhiteSpace(t.TrackGuid));
        int rated = tracks.Count(static t => t.Rating > 0);
        int totalPlays = tracks.Sum(static t => t.PlayCount);
        double totalSec = tracks.Where(static t => t.DurationSeconds > 0).Sum(static t => t.DurationSeconds);
        TimeSpan ts = TimeSpan.FromSeconds(totalSec);
        string dur = ts.TotalHours >= 1 ? ts.ToString(@"hh\:mm\:ss") : ts.ToString(@"mm\:ss");
        int guidPct = total > 0 ? (int)Math.Round(guidCount * 100.0 / total) : 0;

        var sb = new StringBuilder();
        sb.AppendLine($"Playlist: {playlist.Name}");
        sb.AppendLine(string.Format(Strings.StatsReportTracksLineFormat, total, existing, missing, dur));
        sb.AppendLine(string.Format(Strings.StatsReportGuidLineFormat, guidCount, total, guidPct, totalPlays, rated));
        var fmts = tracks
            .GroupBy(static t => t.FormatBadge, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(static g => g.Count())
            .Take(5)
            .Select(static g => $"{g.Key} ({g.Count()})")
            .ToList();
        if (fmts.Count > 0)
            sb.AppendLine(string.Format(Strings.StatsReportFormatsLineFormat, string.Join(", ", fmts)));
        var topPlayed = tracks.Where(static t => t.PlayCount > 0).OrderByDescending(static t => t.PlayCount).Take(3).ToList();
        if (topPlayed.Count > 0)
            sb.AppendLine(string.Format(Strings.StatsReportTopPlayedLineFormat, string.Join(" | ", topPlayed.Select(static t => $"{t.DisplayTitle} ({t.PlayCount}×)"))));
        return sb.ToString().TrimEnd();
    }

    /// <summary>Formats <paramref name="playlist"/> as a Markdown table.</summary>
    /// <param name="playlist">Playlist to format.</param>
    /// <returns>Markdown table string.</returns>
    public static string FormatPlaylistAsMarkdown(PlaylistDocument playlist)
    {
        static string Esc(string? s) => (s ?? string.Empty).Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ").Trim();
        var tracks = playlist.GetTracksSnapshot();
        var sb = new StringBuilder();
        sb.AppendLine($"### {playlist.Name} ({tracks.Length})");
        sb.AppendLine();
        sb.AppendLine(Strings.MarkdownTableHeader);
        sb.AppendLine("| ---: | :--- | :--- | :---: | :---: | :---: | ---: | :---: | :--- |");
        for (int i = 0; i < tracks.Length; i++)
        {
            var t = tracks[i];
            string dur = t.DurationSeconds > 0 ? t.FormattedDuration : "—";
            string rt = t.Rating > 0 ? new string('★', t.Rating) : string.Empty;
            string gn = MathF.Abs(t.GainDb) >= 0.1f ? $"{t.GainDb:+0.#;-0.#;0} dB" : string.Empty;
            sb.AppendLine($"| {i + 1} | {Esc(t.DisplayTitle)} | {Esc(t.Artist)} | {Esc(t.FormatBadge)} | {dur} | {rt} | {t.PlayCount} | {gn} | {Esc(t.Note)} |");
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Exports <paramref name="playlist"/> atomically as an Excel-compatible UTF-8 BOM CSV file.</summary>
    /// <param name="playlist">Playlist to export.</param>
    /// <param name="targetPath">Destination CSV file path.</param>
    /// <returns>Number of track rows written.</returns>
    public static int ExportAsCsv(PlaylistDocument playlist, string targetPath)
    {
        static string Csv(string? s)
        {
            string val = s ?? string.Empty;
            if (val.Contains('"') || val.Contains(',') || val.Contains('\n') || val.Contains('\r'))
                return "\"" + val.Replace("\"", "\"\"") + "\"";
            return val;
        }

        var tracks = playlist.GetTracksSnapshot();
        var sb = new StringBuilder();
        sb.AppendLine("Index,Title,Artist,Format,Duration,Rating,PlayCount,GainDb,Note,Guid,FilePath");
        for (int i = 0; i < tracks.Length; i++)
        {
            var t = tracks[i];
            string dur = t.DurationSeconds > 0 ? t.FormattedDuration : string.Empty;
            string gain = MathF.Abs(t.GainDb) >= 0.1f ? t.GainDb.ToString("0.#", CultureInfo.InvariantCulture) : "0";
            string guid = string.IsNullOrWhiteSpace(t.TrackGuid) ? string.Empty : TrackIdentityService.FormatDelimitedGuid(t.TrackGuid);
            sb.AppendLine(string.Join(",",
                (i + 1).ToString(CultureInfo.InvariantCulture),
                Csv(t.DisplayTitle),
                Csv(t.Artist),
                Csv(t.FormatBadge),
                Csv(dur),
                t.Rating.ToString(CultureInfo.InvariantCulture),
                t.PlayCount.ToString(CultureInfo.InvariantCulture),
                gain,
                Csv(t.Note),
                Csv(guid),
                Csv(t.FilePath)));
        }
        WriteTextAtomically(targetPath, sb.ToString(), PlaylistService.Utf8WithBom);
        return tracks.Length;
    }

    /// <summary>Formats <paramref name="playlist"/> as standard UTF-8 <c>#EXTM3U</c> text.</summary>
    /// <param name="playlist">Playlist to format.</param>
    /// <returns>M3U8 playlist text.</returns>
    public static string FormatPlaylistAsM3u8(PlaylistDocument playlist)
    {
        var tracks = playlist.GetTracksSnapshot();
        var sb = new StringBuilder();
        sb.AppendLine("#EXTM3U");
        for (int i = 0; i < tracks.Length; i++)
        {
            var t = tracks[i];
            int secs = (int)Math.Round(t.DurationSeconds);
            string label = string.IsNullOrWhiteSpace(t.Artist) ? t.DisplayTitle : $"{t.Artist} - {t.DisplayTitle}";
            sb.AppendLine($"#EXTINF:{secs},{label}");
            sb.AppendLine(t.FilePath);
        }
        return sb.ToString();
    }

    /// <summary>Exports <paramref name="playlist"/> atomically to UTF-8 <c>.m3u8</c>.</summary>
    /// <param name="playlist">Playlist to export.</param>
    /// <param name="targetPath">Destination file path.</param>
    public static void ExportM3u8(PlaylistDocument playlist, string targetPath) =>
        WriteTextAtomically(targetPath, FormatPlaylistAsM3u8(playlist), PlaylistService.Utf8NoBom);

    static void WriteTextAtomically(string targetPath, string content, Encoding encoding)
    {
        string fullPath = Path.GetFullPath(targetPath);
        string? dir = Path.GetDirectoryName(fullPath);
        string tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";

        try
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);
                    File.WriteAllText(tempPath, content, encoding);
                    File.Move(tempPath, fullPath, overwrite: true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < PlaylistService.IoRetryDelaysMs.Length)
                {
                    int delayMs = PlaylistService.IoRetryDelaysMs[attempt];
                    Log($"Export atomic write retry {attempt + 1}/{PlaylistService.IoRetryDelaysMs.Length} after {delayMs}ms; file={Path.GetFileName(fullPath)}; error={ex.Message}", isRun: IsLogEnabled);
                    Thread.Sleep(delayMs);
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
                LogSafely($"Temp export file cleanup skipped; tempPath={tempPath}; error={cleanupEx.Message}", isRun: IsLogEnabled);
            }
        }
    }
}
