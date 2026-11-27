using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>One timestamped line parsed from a synchronized .lrc lyrics file.</summary>
public sealed record LrcLine(double Seconds, string Text);

/// <summary>Loaded sidecar companion document (.lrc synced lyrics, .nfo demoscene art, or .txt notes) for an audio track.</summary>
public sealed record TrackSidecarDocument(
    string FilePath,
    string Kind, // "LRC", "NFO", or "TXT"
    string RawText,
    List<LrcLine> SyncedLines)
{
    public bool IsSynced => SyncedLines.Count > 0;

    public string? GetActiveLine(TimeSpan position)
    {
        if (SyncedLines.Count == 0) return null;
        double sec = position.TotalSeconds;
        string? best = null;
        for (int i = 0; i < SyncedLines.Count; i++)
        {
            if (SyncedLines[i].Seconds <= sec + 0.12) best = SyncedLines[i].Text;
            else break;
        }
        return best;
    }
}

/// <summary>
/// Discovers and reads sibling .lrc (synced lyrics), .nfo (CP437 demoscene/keygen art), and .txt sidecar files
/// sitting alongside an audio track without scanning unrelated directories.
/// </summary>
public static partial class TrackSidecarService
{
    const bool IsLogEnabled = true;
    static bool _codePagesRegistered;

    [GeneratedRegex(@"\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]", RegexOptions.Compiled)]
    private static partial Regex LrcTimestampRegex();

    public static TrackSidecarDocument? TryLoadForTrack(string? audioFilePath)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath) || !File.Exists(audioFilePath))
            return null;

        string? dir = Path.GetDirectoryName(audioFilePath);
        string stem = Path.GetFileNameWithoutExtension(audioFilePath);
        if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(stem))
            return null;

        // Priority 1: exact matching stem (.lrc -> .nfo -> .txt)
        foreach (var (ext, kind) in new[] { (".lrc", "LRC"), (".nfo", "NFO"), (".txt", "TXT") })
        {
            string candidate = Path.Combine(dir, stem + ext);
            if (File.Exists(candidate))
                return LoadFile(candidate, kind);
        }

        // Priority 2: single release .nfo file in the same folder (classic demoscene / keygen release layout)
        try
        {
            string[] nfos = Directory.GetFiles(dir, "*.nfo");
            if (nfos.Length == 1)
                return LoadFile(nfos[0], "NFO");
        }
        catch (Exception ex)
        {
            Log($"Sidecar NFO scan failed in '{dir}': {ex.Message}", isRun: IsLogEnabled);
        }

        return null;
    }

    static TrackSidecarDocument? LoadFile(string path, string kind)
    {
        try
        {
            var fi = new FileInfo(path);
            if (fi.Length == 0 || fi.Length > 512 * 1024) return null;

            byte[] bytes = File.ReadAllBytes(path);
            string text = DecodeText(bytes, kind);
            List<LrcLine> synced = kind == "LRC" ? ParseLrc(text) : [];
            return new TrackSidecarDocument(path, kind, text, synced);
        }
        catch
        {
            return null;
        }
    }

    static string DecodeText(byte[] bytes, string kind)
    {
        // UTF-8 BOM or valid strict UTF-8
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        if (kind == "NFO")
        {
            // Classic scene .nfo files use IBM/DOS CP437 box-drawing characters (0xB0..0xDF)
            bool hasHighBytes = bytes.Any(b => b >= 0x80);
            if (hasHighBytes)
            {
                try
                {
                    if (!_codePagesRegistered)
                    {
                        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                        _codePagesRegistered = true;
                    }
                    // Try strict UTF-8 first; if invalid UTF-8 sequences exist, decode as authentic CP437
                    try
                    {
                        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
                    }
                    catch (DecoderFallbackException)
                    {
                        return Encoding.GetEncoding(437).GetString(bytes);
                    }
                }
                catch (Exception ex)
                {
                    Log($"CP437 sidecar decode fallback failed: {ex.Message}", isRun: IsLogEnabled);
                }
            }
        }

        return Encoding.UTF8.GetString(bytes);
    }

    static List<LrcLine> ParseLrc(string text)
    {
        List<LrcLine> lines = [];
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            var matches = LrcTimestampRegex().Matches(line);
            if (matches.Count == 0) continue;

            string lyric = LrcTimestampRegex().Replace(line, string.Empty).Trim();
            foreach (Match m in matches)
            {
                int min = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                int sec = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                double frac = 0;
                if (m.Groups[3].Success)
                {
                    string f = m.Groups[3].Value;
                    frac = int.Parse(f, CultureInfo.InvariantCulture) / Math.Pow(10, f.Length);
                }
                lines.Add(new LrcLine(min * 60.0 + sec + frac, lyric));
            }
        }
        lines.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
        return lines;
    }
}
