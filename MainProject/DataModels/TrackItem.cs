using MyCoolPlayer.MainProject.Services.Audio;

namespace MyCoolPlayer.MainProject.DataModels;

/// <summary>Represents an audio track in the library or a playlist.</summary>
public sealed class TrackItem
{
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string FolderName { get; set; } = string.Empty;
    public string Extension { get; set; } = string.Empty;
    public AudioFormatCategory Category { get; set; } = AudioFormatCategory.Digital;
    public string FormatBadge { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public double DurationSeconds { get; set; }
    /// <summary>Embedded track number from audio tags (e.g. Vorbis TRACKNUMBER / ID3 TRCK / yt-dlp playlist index), independent of playlist order.</summary>
    public int TrackNumber { get; set; }
    /// <summary>Embedded release year from audio tags.</summary>
    public int Year { get; set; }
    /// <summary>Embedded album name from audio tags.</summary>
    public string Album { get; set; } = string.Empty;
    /// <summary>Cached audio bitrate in kbps when probed.</summary>
    public int BitrateKbps { get; set; }
    /// <summary>UTC timestamp when the track was added to the playlist.</summary>
    public DateTimeOffset AddedUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? TrackGuid { get; set; }
    public bool IsMissing { get; set; }
    public int PlayCount { get; set; }
    public int Rating { get; set; } // 0..5 stars
    public float GainDb { get; set; } // -12..+12 dB per-track loudness trim
    public string? Note { get; set; } // User note or #tags
    public List<TrackCueBookmark> Bookmarks { get; set; } = [];

    /// <summary>Optional relative path from the owning <c>.mcppl</c> directory for deferred portable path verification.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? PortableRelativePath { get; set; }

    /// <summary>Precomputed lowercase search blob for instant zero-allocation filtering across 20,000+ tracks.</summary>
    public string SearchKey { get; set; } = string.Empty;

    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? Path.GetFileNameWithoutExtension(FileName) : Title;

    public string FormattedDuration => DurationSeconds > 0
        ? FormatTime(TimeSpan.FromSeconds(DurationSeconds))
        : "--:--";

    public static string FormatTime(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    public static TrackItem FromFilePath(string fullPath, long fileSize = 0)
    {
        string fileName = Path.GetFileName(fullPath);
        string ext = Path.GetExtension(fullPath).ToLowerInvariant();
        string parent = Path.GetFileName(Path.GetDirectoryName(fullPath) ?? string.Empty);
        var desc = FormatCatalog.Describe(ext);
        string baseName = Path.GetFileNameWithoutExtension(fileName);

        // Quick smart split "Artist - Title" without touching disk tags during initial ultra-fast scan
        string artist = string.Empty;
        string title = baseName;
        int dashIdx = baseName.IndexOf(" - ", StringComparison.Ordinal);
        if (dashIdx > 0 && dashIdx < baseName.Length - 3)
        {
            artist = baseName[..dashIdx].Trim();
            title = baseName[(dashIdx + 3)..].Trim();
        }

        var item = new TrackItem
        {
            FilePath = fullPath,
            FileName = fileName,
            Title = title,
            Artist = artist,
            FolderName = parent,
            Extension = ext,
            Category = desc.Category,
            FormatBadge = desc.ShortTag,
            FileSizeBytes = fileSize
        };
        item.RebuildSearchKey();
        return item;
    }

    /// <summary>Updates all path-derived properties and rebuilds <see cref="SearchKey"/> after GUID relocation repair.</summary>
    /// <param name="newFullPath">Verified relocated full path on disk.</param>
    public void ApplyRelocatedPath(string newFullPath)
    {
        if (string.IsNullOrWhiteSpace(newFullPath)) return;
        string fileName = Path.GetFileName(newFullPath);
        string ext = Path.GetExtension(newFullPath).ToLowerInvariant();
        string parent = Path.GetFileName(Path.GetDirectoryName(newFullPath) ?? string.Empty);
        var desc = FormatCatalog.Describe(ext);

        FilePath = newFullPath;
        FileName = fileName;
        FolderName = parent;
        Extension = ext;
        Category = desc.Category;
        FormatBadge = desc.ShortTag;
        PortableRelativePath = null;
        IsMissing = false;
        FileSizeBytes = 0;
        _ = EnsureFileSizeCached();
        RebuildSearchKey();
    }

    /// <summary>Recomputes <see cref="SearchKey"/> from current title, artist, album, note, file name, folder, extension, and badge.</summary>
    public void RebuildSearchKey()
    {
        string baseName = Path.GetFileNameWithoutExtension(FileName);
        SearchKey = $"{Title} {Artist} {Album} {baseName} {FolderName} {Extension} {FormatBadge} {Note}".ToLowerInvariant();
    }

    /// <summary>Returns cached <see cref="FileSizeBytes"/> when already known, probing <see cref="FileInfo.Length"/> at most once per existing file.</summary>
    /// <returns>Non-negative file size in bytes.</returns>
    public long EnsureFileSizeCached()
    {
        if (FileSizeBytes > 0) return FileSizeBytes;
        if (IsMissing || string.IsNullOrWhiteSpace(FilePath)) return 0;
        try
        {
            var info = new FileInfo(FilePath);
            if (!info.Exists) return 0;
            FileSizeBytes = Math.Max(0L, info.Length);
            return FileSizeBytes;
        }
        catch (Exception ex)
        {
            Log($"File size probe skipped; file='{FileName}'; error={ex.Message}");
            return 0;
        }
    }
}
