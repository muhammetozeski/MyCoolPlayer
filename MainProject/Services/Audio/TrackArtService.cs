namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>
/// Extracts embedded cover art (ID3/Vorbis/MP4/FLAC pictures via TagLib) or sibling cover images
/// (cover/folder/trackname .jpg/.png) on demand for Track Inspector and Windows 10/11 SMTC media cards.
/// </summary>
public static class TrackArtService
{
    const bool IsLogEnabled = true;
    const int MaxArtBytes = 4 * 1024 * 1024;
    static readonly string[] SidecarCoverNames = ["cover.jpg", "cover.png", "folder.jpg", "folder.png", "front.jpg", "front.png"];

    public static (byte[] Bytes, string MimeType)? ExtractArt(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return null;

        try
        {
            using var tf = TagLib.File.Create(filePath);
            var pics = tf.Tag?.Pictures;
            if (pics is { Length: > 0 })
            {
                var pic = pics.FirstOrDefault(p => p?.Data is { Count: > 64 and <= MaxArtBytes });
                if (pic is not null)
                {
                    string mime = string.IsNullOrWhiteSpace(pic.MimeType) ? "image/jpeg" : pic.MimeType;
                    return (pic.Data.Data, mime);
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Embedded art read skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }

        try
        {
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                string stem = Path.GetFileNameWithoutExtension(filePath);
                foreach (string ext in new[] { ".jpg", ".png" })
                {
                    string same = Path.Combine(dir, stem + ext);
                    if (TryReadSmallImage(same, out var res)) return res;
                }
                foreach (string name in SidecarCoverNames)
                {
                    string cand = Path.Combine(dir, name);
                    if (TryReadSmallImage(cand, out var res)) return res;
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Sidecar art scan skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
        }

        return null;
    }

    public static string? ExtractArtDataUri(string? filePath)
    {
        var art = ExtractArt(filePath);
        if (art is null) return null;
        return $"data:{art.Value.MimeType};base64,{Convert.ToBase64String(art.Value.Bytes)}";
    }

    static bool TryReadSmallImage(string path, out (byte[] Bytes, string MimeType) result)
    {
        result = default;
        if (!File.Exists(path)) return false;
        var fi = new FileInfo(path);
        if (fi.Length < 64 || fi.Length > MaxArtBytes) return false;
        string mime = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
        result = (File.ReadAllBytes(path), mime);
        return true;
    }
}
