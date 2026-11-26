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
    public string? TrackGuid { get; set; }
    public bool IsMissing { get; set; }
    public int PlayCount { get; set; }
    public int Rating { get; set; } // 0..5 stars
    public float GainDb { get; set; } // -12..+12 dB per-track loudness trim
    public string? Note { get; set; } // User note or #tags
    public List<TrackCueBookmark> Bookmarks { get; set; } = [];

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

        return new TrackItem
        {
            FilePath = fullPath,
            FileName = fileName,
            Title = title,
            Artist = artist,
            FolderName = parent,
            Extension = ext,
            Category = desc.Category,
            FormatBadge = desc.ShortTag,
            FileSizeBytes = fileSize,
            SearchKey = $"{baseName} {parent} {ext} {desc.ShortTag}".ToLowerInvariant()
        };
    }
}
