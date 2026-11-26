using System.Text.Json.Serialization;

namespace MyCoolPlayer.MainProject.DataModels;

/// <summary>A timestamp cue/bookmark saved inside a track entry in .mcppl.</summary>
public sealed class TrackCueBookmark
{
    [JsonPropertyName("s")]
    public double Seconds { get; set; }

    [JsonPropertyName("l")]
    public string Label { get; set; } = string.Empty;
}

/// <summary>A single portable, parse-safe playlist record serialized as one JSONL line in .mcppl files.</summary>
public sealed class PlaylistEntry
{
    [JsonPropertyName("g")]
    public string? TrackGuid { get; set; }

    [JsonPropertyName("p")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("r")]
    public string? RelativePath { get; set; }

    [JsonPropertyName("t")]
    public string? Title { get; set; }

    [JsonPropertyName("ar")]
    public string? Artist { get; set; }

    [JsonPropertyName("d")]
    public double DurationSeconds { get; set; }

    [JsonPropertyName("pc")]
    public int PlayCount { get; set; }

    [JsonPropertyName("rt")]
    public int Rating { get; set; }

    [JsonPropertyName("gn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public float GainDb { get; set; }

    [JsonPropertyName("nt")]
    public string? Note { get; set; }

    [JsonPropertyName("bm")]
    public List<TrackCueBookmark>? Bookmarks { get; set; }

    [JsonPropertyName("added")]
    public long AddedUnixUtc { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>Future-proof extensibility bucket so arbitrary extra fields never break parsing.</summary>
    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

/// <summary>A user playlist stored as a portable .mcppl file inside UserData\Playlists (or opened from disk).</summary>
public sealed class PlaylistDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Yeni Playlist";
    public string FilePath { get; set; } = string.Empty;
    public int? HotkeySlot { get; set; } // 1..9 for instant single-key adding
    public List<TrackItem> Tracks { get; set; } = [];
    public int MissingCount => Tracks.Count(t => t.IsMissing);
}

/// <summary>Summary returned by single or bulk playlist repair operations.</summary>
public sealed record PlaylistRepairReport(int CheckedCount, int MissingBefore, int RepairedCount, int StillMissingCount);
