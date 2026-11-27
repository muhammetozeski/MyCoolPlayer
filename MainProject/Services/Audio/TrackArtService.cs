namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>
/// Extracts embedded cover art (ID3/Vorbis/MP4/FLAC pictures via TagLib) or sibling cover images
/// (cover/folder/trackname .jpg/.png) on demand for Track Inspector and Windows 10/11 SMTC media cards.
/// </summary>
public static class TrackArtService
{
    const bool IsLogEnabled = true;
    const int MaxArtBytes = 4 * 1024 * 1024;
    static readonly string[] StemCoverExts = [".jpg", ".jpeg", ".png", ".webp"];
    static readonly string[] SidecarCoverNames = ["cover.jpg", "cover.jpeg", "cover.png", "cover.webp", "folder.jpg", "folder.png", "front.jpg", "front.png"];

    static string SanitizeImageMime(string? rawMime)
    {
        if (string.IsNullOrWhiteSpace(rawMime)) return "image/jpeg";
        string m = rawMime.Trim().ToLowerInvariant();
        return m is "image/jpeg" or "image/jpg" or "image/png" or "image/webp" or "image/gif" or "image/bmp"
            ? (m == "image/jpg" ? "image/jpeg" : m)
            : "image/jpeg";
    }

    public static (byte[] Bytes, string MimeType)? ExtractArt(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;

        try
        {
            using var tf = TagLib.File.Create(filePath);
            var pics = tf.Tag?.Pictures;
            if (pics is { Length: > 0 })
            {
                var pic = pics.FirstOrDefault(p => p?.Data is { Count: >= 64 and <= MaxArtBytes });
                if (pic is not null)
                    return (pic.Data.Data, SanitizeImageMime(pic.MimeType));
            }
        }
        catch (Exception ex)
        {
            Log($"Embedded art read skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }

        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            string stem = Path.GetFileNameWithoutExtension(filePath);
            foreach (string ext in StemCoverExts)
            {
                if (TryReadSmallImage(Path.Combine(dir, stem + ext), out var res)) return res;
            }
            foreach (string name in SidecarCoverNames)
            {
                if (TryReadSmallImage(Path.Combine(dir, name), out var res)) return res;
            }
        }

        return null;
    }

    public static string? ExtractArtDataUri(string? filePath)
    {
        var art = ExtractArt(filePath);
        if (art is null) return null;
        return $"data:{SanitizeImageMime(art.Value.MimeType)};base64,{Convert.ToBase64String(art.Value.Bytes)}";
    }

    static bool TryReadSmallImage(string path, out (byte[] Bytes, string MimeType) result)
    {
        result = default;
        try
        {
            if (!File.Exists(path)) return false;
            var fi = new FileInfo(path);
            if (fi.Length < 64 || fi.Length > MaxArtBytes) return false;
            string mime = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                ? "image/png"
                : path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
                    ? "image/webp"
                    : "image/jpeg";
            result = (File.ReadAllBytes(path), mime);
            return true;
        }
        catch (Exception ex)
        {
            Log($"Sidecar art read skipped for '{Path.GetFileName(path)}': {ex.Message}", isRun: IsLogEnabled);
            return false;
        }
    }
}
