using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>One timestamped line parsed from a synchronized .lrc lyrics file.</summary>
/// <param name="Seconds">Timestamp in seconds from the start of the track.</param>
/// <param name="Text">Lyric line text active at <paramref name="Seconds"/>.</param>
public sealed record LrcLine(double Seconds, string Text);

/// <summary>Loaded sidecar companion document (.lrc synced lyrics, .nfo/.diz demoscene art, or .txt notes) for an audio track.</summary>
/// <param name="FilePath">Absolute path to the loaded sidecar file.</param>
/// <param name="Kind">Document kind identifier (<c>LRC</c>, <c>NFO</c>, <c>DIZ</c>, or <c>TXT</c>).</param>
/// <param name="RawText">Decoded plain or CP437-mapped text content.</param>
/// <param name="SyncedLines">Parsed timestamped lyric lines when <paramref name="Kind"/> is <c>LRC</c>.</param>
public sealed record TrackSidecarDocument(
    string FilePath,
    string Kind,
    string RawText,
    List<LrcLine> SyncedLines)
{
    /// <summary>True when this sidecar contains timestamped lyric entries.</summary>
    public bool IsSynced => SyncedLines.Count > 0;

    /// <summary>Returns the lyric line active at the specified playback position.</summary>
    /// <param name="position">Current playback timestamp.</param>
    /// <returns>Active lyric line text, or null when no synced line is active yet.</returns>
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
/// Discovers and reads sibling .lrc (synced lyrics), .nfo/.diz (CP437 demoscene/keygen art), and .txt sidecar files
/// sitting alongside an audio track without scanning unrelated directories.
/// </summary>
public static partial class TrackSidecarService
{
    const bool IsLogEnabled = true;
    const long MaxSidecarFileBytes = 512L * 1024L;
    const byte DosEndOfFileByte = 0x1A;

    // Authentic IBM/DOS CP437 display glyphs for 0x01..0x1F (preserving \t, \n, \r)
    static readonly char[] Cp437LowGlyphs =
    [
        '\0', '☺', '☻', '♥', '♦', '♣', '♠', '•',
        '◘',  '\t', '\n', '♂', '♀', '\r', '♫', '☼',
        '►',  '◄', '↕', '‼', '¶', '§', '▬', '↨',
        '↑',  '↓', '→', '←', '∟', '↔', '▲', '▼'
    ];

    static readonly (string Extension, string Kind)[] ExactStemSidecars =
    [
        (".lrc", "LRC"),
        (".nfo", "NFO"),
        (".txt", "TXT")
    ];

    static readonly Lock CodePageLock = new();
    static bool _codePagesRegistered;

    [GeneratedRegex(@"\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]", RegexOptions.Compiled)]
    private static partial Regex LrcTimestampRegex();

    /// <summary>
    /// Attempts to load the highest-priority sidecar document (<c>.lrc</c>, <c>.nfo</c>, <c>.txt</c>, or release <c>.nfo</c>/<c>file_id.diz</c>)
    /// located alongside <paramref name="audioFilePath"/>.
    /// </summary>
    /// <param name="audioFilePath">Path to the audio file.</param>
    /// <returns>Loaded <see cref="TrackSidecarDocument"/>, or null if no sibling sidecar exists.</returns>
    public static TrackSidecarDocument? TryLoadForTrack(string? audioFilePath)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath) || !File.Exists(audioFilePath))
            return null;

        string? dir = Path.GetDirectoryName(audioFilePath);
        string stem = Path.GetFileNameWithoutExtension(audioFilePath);
        if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(stem))
            return null;

        // Priority 1: exact matching stem (.lrc -> .nfo -> .txt)
        foreach (var (ext, kind) in ExactStemSidecars)
        {
            string candidate = Path.Combine(dir, stem + ext);
            if (File.Exists(candidate))
                return LoadFile(candidate, kind);
        }

        // Priority 2: single release .nfo or file_id.diz in the same folder
        string? releaseNfoPath = FindSiblingNfoPath(dir, stem, out string releaseKind);
        return releaseNfoPath is not null ? LoadFile(releaseNfoPath, releaseKind) : null;
    }

    /// <summary>
    /// Searches the track's directory for a matching <c>.nfo</c> or <c>file_id.diz</c> release info file
    /// and decodes it using strict UTF-8 with authentic IBM/DOS CP437 box-drawing fallback.
    /// </summary>
    /// <param name="trackPath">Path to the audio track file.</param>
    /// <param name="nfoName">Receives the discovered filename (for example <c>release.nfo</c> or <c>file_id.diz</c>) when found.</param>
    /// <param name="nfoText">Receives the decoded Unicode text preserving CP437 box-drawing glyphs when found.</param>
    /// <returns>True when a sibling <c>.nfo</c>/<c>.diz</c> file was found and decoded; otherwise false.</returns>
    public static bool TryLoadSiblingNfo(string trackPath, out string? nfoName, out string? nfoText)
    {
        nfoName = null;
        nfoText = null;

        if (string.IsNullOrWhiteSpace(trackPath))
            return false;

        string? dir = Path.GetDirectoryName(trackPath);
        string stem = Path.GetFileNameWithoutExtension(trackPath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return false;

        string? candidatePath = FindSiblingNfoPath(dir, stem, out string kind);
        if (candidatePath is null)
            return false;

        TrackSidecarDocument? doc = LoadFile(candidatePath, kind);
        if (doc is null || string.IsNullOrWhiteSpace(doc.RawText))
            return false;

        nfoName = Path.GetFileName(candidatePath);
        nfoText = doc.RawText;
        return true;
    }

    static string? FindSiblingNfoPath(string dir, string stem, out string kind)
    {
        kind = "NFO";

        if (!string.IsNullOrWhiteSpace(stem))
        {
            string exactNfo = Path.Combine(dir, stem + ".nfo");
            if (File.Exists(exactNfo))
                return exactNfo;

            string exactDiz = Path.Combine(dir, stem + ".diz");
            if (File.Exists(exactDiz))
            {
                kind = "DIZ";
                return exactDiz;
            }
        }

        string? folderName = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!string.IsNullOrWhiteSpace(folderName))
        {
            string folderNfo = Path.Combine(dir, folderName + ".nfo");
            if (File.Exists(folderNfo))
                return folderNfo;
        }

        try
        {
            string[] nfos = Directory.GetFiles(dir, "*.nfo");
            if (nfos.Length == 1)
                return nfos[0];
        }
        catch (Exception ex)
        {
            Log($"Sidecar NFO scan failed in '{dir}': {ex.Message}", isRun: IsLogEnabled);
        }

        string fileIdDiz = Path.Combine(dir, "file_id.diz");
        if (File.Exists(fileIdDiz))
        {
            kind = "DIZ";
            return fileIdDiz;
        }

        try
        {
            string[] dizFiles = Directory.GetFiles(dir, "*.diz");
            if (dizFiles.Length == 1)
            {
                kind = "DIZ";
                return dizFiles[0];
            }
        }
        catch (Exception ex)
        {
            Log($"Sidecar DIZ scan failed in '{dir}': {ex.Message}", isRun: IsLogEnabled);
        }

        return null;
    }

    static TrackSidecarDocument? LoadFile(string path, string kind)
    {
        try
        {
            FileInfo fi = new(path);
            if (!fi.Exists || fi.Length == 0 || fi.Length > MaxSidecarFileBytes)
                return null;

            byte[] bytes = File.ReadAllBytes(path);
            string text = DecodeText(bytes, kind);
            List<LrcLine> synced = kind == "LRC" ? ParseLrc(text) : [];
            return new TrackSidecarDocument(path, kind, text, synced);
        }
        catch (Exception ex)
        {
            Log($"Failed to load sidecar file '{path}': {ex.Message}", isRun: IsLogEnabled);
            return null;
        }
    }

    static string DecodeText(byte[] bytes, string kind)
    {
        int length = TrimTrailingDosEof(bytes, kind);
        if (length == 0)
            return string.Empty;

        // UTF-8 BOM
        if (length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return NormalizeLineEndings(Encoding.UTF8.GetString(bytes, 3, length - 3));

        bool isDosArtKind = kind is "NFO" or "DIZ";
        if (isDosArtKind)
        {
            bool hasHighOrDosBytes = HasHighOrCp437ControlBytes(bytes, length);
            if (hasHighOrDosBytes)
            {
                try
                {
                    EnsureCodePagesRegistered();

                    // Try strict UTF-8 first when no CP437 control-range art bytes are present
                    if (!HasCp437ControlGlyphBytes(bytes, length))
                    {
                        try
                        {
                            string strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                                .GetString(bytes, 0, length);
                            return NormalizeLineEndings(strictUtf8);
                        }
                        catch (DecoderFallbackException)
                        {
                            // Fall through to authentic IBM/DOS CP437 decoding
                        }
                    }

                    string cp437Decoded = Encoding.GetEncoding(437).GetString(bytes, 0, length);
                    return NormalizeLineEndings(MapCp437ControlGlyphs(cp437Decoded));
                }
                catch (Exception ex)
                {
                    Log($"CP437 sidecar decode fallback failed: {ex.Message}", isRun: IsLogEnabled);
                }
            }
        }

        return NormalizeLineEndings(Encoding.UTF8.GetString(bytes, 0, length));
    }

    static void EnsureCodePagesRegistered()
    {
        if (_codePagesRegistered)
            return;

        lock (CodePageLock)
        {
            if (_codePagesRegistered)
                return;

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _codePagesRegistered = true;
        }
    }

    static int TrimTrailingDosEof(byte[] bytes, string kind)
    {
        int length = bytes.Length;
        if (kind is not ("NFO" or "DIZ"))
            return length;

        while (length > 0 && (bytes[length - 1] == 0x00 || bytes[length - 1] == DosEndOfFileByte))
            length--;

        return length;
    }

    static bool HasHighOrCp437ControlBytes(byte[] bytes, int length)
    {
        for (int i = 0; i < length; i++)
        {
            byte b = bytes[i];
            if (b >= 0x80 || IsCp437ControlGlyphByte(b))
                return true;
        }

        return false;
    }

    static bool HasCp437ControlGlyphBytes(byte[] bytes, int length)
    {
        for (int i = 0; i < length; i++)
        {
            if (IsCp437ControlGlyphByte(bytes[i]))
                return true;
        }

        return false;
    }

    static bool IsCp437ControlGlyphByte(byte b) =>
        (b >= 0x01 && b <= 0x1F && b is not (0x09 or 0x0A or 0x0D)) || b == 0x7F;

    static string MapCp437ControlGlyphs(string text)
    {
        bool needsMapping = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if ((ch >= '\u0001' && ch <= '\u001F' && ch is not ('\t' or '\n' or '\r')) || ch == '\u007F')
            {
                needsMapping = true;
                break;
            }
        }

        if (!needsMapping)
            return text;

        StringBuilder sb = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\u007F')
                sb.Append('⌂');
            else if (ch >= '\u0001' && ch <= '\u001F' && ch is not ('\t' or '\n' or '\r'))
                sb.Append(Cp437LowGlyphs[ch]);
            else
                sb.Append(ch);
        }

        return sb.ToString();
    }

    static string NormalizeLineEndings(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    static List<LrcLine> ParseLrc(string text)
    {
        List<LrcLine> lines = [];
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            MatchCollection matches = LrcTimestampRegex().Matches(line);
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
        lines.Sort(static (a, b) => a.Seconds.CompareTo(b.Seconds));
        return lines;
    }
}
