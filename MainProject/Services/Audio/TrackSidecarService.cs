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
/// <param name="RawText">Default decoded text content (auto-detecting UTF-8 vs IBM CP437).</param>
/// <param name="SyncedLines">Parsed timestamped lyric lines when <paramref name="Kind"/> is <c>LRC</c>.</param>
/// <param name="Cp437Text">Explicit IBM/DOS CP437 box-drawing decoded text for ANSI/ASCII toggle.</param>
/// <param name="Utf8Text">Explicit UTF-8 decoded text for modern release notes toggle.</param>
public sealed record TrackSidecarDocument(
    string FilePath,
    string Kind,
    string RawText,
    List<LrcLine> SyncedLines,
    string Cp437Text = "",
    string Utf8Text = "")
{
    /// <summary>File name without directory path.</summary>
    public string FileName => Path.GetFileName(FilePath);

    /// <summary>True when this sidecar contains timestamped lyric entries.</summary>
    public bool IsSynced => SyncedLines.Count > 0;

    /// <summary>True when automatic encoding analysis determined IBM/DOS CP437 glyphs rather than UTF-8.</summary>
    public bool IsDefaultCp437 =>
        !string.IsNullOrEmpty(Cp437Text) &&
        string.Equals(RawText, Cp437Text, StringComparison.Ordinal) &&
        !string.Equals(Cp437Text, Utf8Text, StringComparison.Ordinal);

    /// <summary>Returns the text decoded using the requested encoding mode.</summary>
    /// <param name="preferCp437">True for authentic DOS CP437 glyphs; false for UTF-8.</param>
    /// <returns>Non-null decoded text.</returns>
    public string GetText(bool preferCp437) =>
        preferCp437
            ? (!string.IsNullOrEmpty(Cp437Text) ? Cp437Text : RawText)
            : (!string.IsNullOrEmpty(Utf8Text) ? Utf8Text : RawText);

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

/// <summary>Complete collection of all sibling <c>.nfo</c>, <c>.diz</c>, <c>.txt</c>, and <c>.lrc</c> files discovered next to an audio track.</summary>
/// <param name="AllDocuments">All discovered sidecar documents in priority order.</param>
/// <param name="NfoAndTextDocuments">All <c>.nfo</c>, <c>.diz</c>, and <c>.txt</c> documents available for switching in the NFO viewer.</param>
/// <param name="LyricsDocument">Matching <c>.lrc</c> synchronized lyrics document if present.</param>
public sealed record TrackSidecarBundle(
    IReadOnlyList<TrackSidecarDocument> AllDocuments,
    IReadOnlyList<TrackSidecarDocument> NfoAndTextDocuments,
    TrackSidecarDocument? LyricsDocument)
{
    /// <summary>Shared empty bundle instance.</summary>
    public static readonly TrackSidecarBundle Empty = new([], [], null);

    /// <summary>True when at least one sidecar file exists.</summary>
    public bool HasAny => AllDocuments.Count > 0;

    /// <summary>True when at least one <c>.nfo</c>, <c>.diz</c>, or <c>.txt</c> document exists.</summary>
    public bool HasNfo => NfoAndTextDocuments.Count > 0;

    /// <summary>True when a <c>.lrc</c> synchronized lyrics file exists.</summary>
    public bool HasLyrics => LyricsDocument is { IsSynced: true };

    /// <summary>Compact badge text summarizing discovered sidecar files (for example <c>NFO</c>, <c>3 NFO</c>, <c>DIZ</c>, <c>LRC</c>, or <c>NFO+LRC</c>).</summary>
    public string BadgeText
    {
        get
        {
            if (HasNfo && HasLyrics)
                return NfoAndTextDocuments.Count > 1 ? $"{NfoAndTextDocuments.Count} NFO+LRC" : $"{NfoAndTextDocuments[0].Kind}+LRC";
            if (HasNfo)
                return NfoAndTextDocuments.Count > 1 ? $"{NfoAndTextDocuments.Count} {NfoAndTextDocuments[0].Kind}" : NfoAndTextDocuments[0].Kind;
            if (HasLyrics)
                return "LRC";
            return string.Empty;
        }
    }
}

/// <summary>
/// Discovers and reads ALL sibling <c>.lrc</c> (synced lyrics), <c>.nfo</c>/<c>.diz</c> (CP437 demoscene/keygen art),
/// and <c>.txt</c> sidecar files sitting alongside an audio track without dropping <c>.nfo</c> when <c>.lrc</c> or multiple <c>.nfo</c> files exist.
/// </summary>
public static partial class TrackSidecarService
{
    const bool IsLogEnabled = true;
    const long MaxSidecarFileBytes = 512L * 1024L;
    const int MaxSiblingFilesPerFolder = 16;
    const int MaxBundleCacheEntries = 48;
    const byte DosEndOfFileByte = 0x1A;

    // Authentic IBM/DOS CP437 display glyphs for 0x01..0x1F (preserving \t, \n, \r)
    static readonly char[] Cp437LowGlyphs =
    [
        '\0', '☺', '☻', '♥', '♦', '♣', '♠', '•',
        '◘',  '\t', '\n', '♂', '♀', '\r', '♫', '☼',
        '►',  '◄', '↕', '‼', '¶', '§', '▬', '↨',
        '↑',  '↓', '→', '←', '∟', '↔', '▲', '▼'
    ];

    static readonly Lock CodePageLock = new();
    static readonly Lock CacheLock = new();
    static readonly Dictionary<string, (long DirWriteTicks, TrackSidecarBundle Bundle)> BundleCache = new(StringComparer.OrdinalIgnoreCase);
    static readonly LinkedList<string> BundleLru = new();
    static bool _codePagesRegistered;

    [GeneratedRegex(@"\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]", RegexOptions.Compiled)]
    private static partial Regex LrcTimestampRegex();

    /// <summary>Loads (or retrieves from cache) all matching <c>.nfo</c>, <c>.diz</c>, <c>.txt</c>, and <c>.lrc</c> sidecar documents next to <paramref name="audioFilePath"/>.</summary>
    /// <param name="audioFilePath">Path to the audio file.</param>
    /// <returns>Populated <see cref="TrackSidecarBundle"/>, or <see cref="TrackSidecarBundle.Empty"/> when none exist.</returns>
    public static TrackSidecarBundle LoadBundleForTrack(string? audioFilePath)
    {
        if (string.IsNullOrWhiteSpace(audioFilePath) || !File.Exists(audioFilePath))
            return TrackSidecarBundle.Empty;

        string? dir = Path.GetDirectoryName(audioFilePath);
        string stem = Path.GetFileNameWithoutExtension(audioFilePath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            return TrackSidecarBundle.Empty;

        long dirTicks = SafeGetDirWriteTicks(dir);
        lock (CacheLock)
        {
            if (BundleCache.TryGetValue(audioFilePath, out var hit) && hit.DirWriteTicks == dirTicks)
                return hit.Bundle;
        }

        List<TrackSidecarDocument> all = [];
        List<TrackSidecarDocument> nfoAndTxt = [];
        TrackSidecarDocument? lrcDoc = null;
        HashSet<string> seenPaths = new(StringComparer.OrdinalIgnoreCase);

        void TryAddCandidate(string candidatePath, string kind)
        {
            if (all.Count >= MaxSiblingFilesPerFolder) return;
            if (!File.Exists(candidatePath)) return;
            string full = Path.GetFullPath(candidatePath);
            if (!seenPaths.Add(full)) return;
            if (LoadFile(full, kind) is not { } loaded) return;

            all.Add(loaded);
            if (kind == "LRC")
                lrcDoc ??= loaded;
            else
                nfoAndTxt.Add(loaded);
        }

        // 1. Exact track-stem matches first (.lrc, .nfo, .diz, .txt)
        if (!string.IsNullOrWhiteSpace(stem))
        {
            TryAddCandidate(Path.Combine(dir, stem + ".lrc"), "LRC");
            TryAddCandidate(Path.Combine(dir, stem + ".nfo"), "NFO");
            TryAddCandidate(Path.Combine(dir, stem + ".diz"), "DIZ");
            TryAddCandidate(Path.Combine(dir, stem + ".txt"), "TXT");
        }

        // 2. Folder-named .nfo and classic file_id.diz
        string? folderName = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!string.IsNullOrWhiteSpace(folderName))
            TryAddCandidate(Path.Combine(dir, folderName + ".nfo"), "NFO");

        TryAddCandidate(Path.Combine(dir, "file_id.diz"), "DIZ");

        // 3. ALL remaining .nfo and .diz files in the same release folder (sorted deterministically by filename)
        try
        {
            foreach (string nfoFile in Directory.GetFiles(dir, "*.nfo").OrderBy(static p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase))
                TryAddCandidate(nfoFile, "NFO");

            foreach (string dizFile in Directory.GetFiles(dir, "*.diz").OrderBy(static p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase))
                TryAddCandidate(dizFile, "DIZ");
        }
        catch (Exception ex)
        {
            Log($"Sidecar directory scan skipped in '{dir}': {ex.Message}", isRun: IsLogEnabled);
        }

        // 4. Common scene info text companions (readme.txt / info.txt / release.txt)
        foreach (string commonTxt in new[] { "info.txt", "release.txt", "readme.txt", "greets.txt" })
            TryAddCandidate(Path.Combine(dir, commonTxt), "TXT");

        var bundle = all.Count == 0
            ? TrackSidecarBundle.Empty
            : new TrackSidecarBundle(all, nfoAndTxt, lrcDoc);

        lock (CacheLock)
        {
            if (BundleCache.ContainsKey(audioFilePath))
                BundleLru.Remove(audioFilePath);
            else if (BundleCache.Count >= MaxBundleCacheEntries && BundleLru.First is { } oldest)
            {
                BundleCache.Remove(oldest.Value);
                BundleLru.RemoveFirst();
            }
            BundleCache[audioFilePath] = (dirTicks, bundle);
            BundleLru.AddLast(audioFilePath);
        }

        return bundle;
    }

    /// <summary>Returns the primary sidecar document (synced <c>.lrc</c> if present, otherwise first <c>.nfo</c>/<c>.diz</c>/<c>.txt</c>) for single-document callers.</summary>
    /// <param name="audioFilePath">Path to the audio file.</param>
    /// <returns>Primary <see cref="TrackSidecarDocument"/>, or null if none exist.</returns>
    public static TrackSidecarDocument? TryLoadForTrack(string? audioFilePath)
    {
        var bundle = LoadBundleForTrack(audioFilePath);
        return bundle.LyricsDocument ?? (bundle.AllDocuments.Count > 0 ? bundle.AllDocuments[0] : null);
    }

    /// <summary>Loads the highest-priority <c>.nfo</c>/<c>.diz</c> document from the track's sidecar bundle.</summary>
    /// <param name="trackPath">Path to the audio track file.</param>
    /// <param name="nfoName">Receives the discovered filename when found.</param>
    /// <param name="nfoText">Receives the decoded text when found.</param>
    /// <returns>True when at least one sibling <c>.nfo</c>/<c>.diz</c>/<c>.txt</c> file exists.</returns>
    public static bool TryLoadSiblingNfo(string trackPath, out string? nfoName, out string? nfoText)
    {
        nfoName = null;
        nfoText = null;
        var bundle = LoadBundleForTrack(trackPath);
        if (!bundle.HasNfo) return false;
        var primary = bundle.NfoAndTextDocuments[0];
        nfoName = primary.FileName;
        nfoText = primary.RawText;
        return !string.IsNullOrWhiteSpace(nfoText);
    }

    static TrackSidecarDocument? LoadFile(string path, string kind)
    {
        try
        {
            FileInfo fi = new(path);
            if (!fi.Exists || fi.Length == 0 || fi.Length > MaxSidecarFileBytes)
                return null;

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (IOException ioEx)
            {
                LogSafely($"Sidecar read hit sharing lock on '{Path.GetFileName(path)}'; retrying with shared FileStream: {ioEx.Message}", isRun: IsLogEnabled);
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                int maxLen = (int)Math.Min(fs.Length, MaxSidecarFileBytes);
                bytes = new byte[maxLen];
                int totalRead = 0;
                while (totalRead < maxLen)
                {
                    int r = fs.Read(bytes, totalRead, maxLen - totalRead);
                    if (r <= 0) break;
                    totalRead += r;
                }
                if (totalRead != bytes.Length)
                    Array.Resize(ref bytes, totalRead);
            }
            int length = TrimTrailingDosEof(bytes, kind);
            if (length == 0) return null;

            string utf8 = DecodeUtf8(bytes, length);
            string cp437 = DecodeCp437(bytes, length);
            string autoText = ChooseBestAutoText(bytes, length, kind, utf8, cp437);
            List<LrcLine> synced = kind == "LRC" ? ParseLrc(utf8) : [];
            return new TrackSidecarDocument(path, kind, autoText, synced, cp437, utf8);
        }
        catch (Exception ex)
        {
            Log($"Failed to load sidecar file '{path}': {ex.Message}", isRun: IsLogEnabled);
            return null;
        }
    }

    static string DecodeUtf8(byte[] bytes, int length)
    {
        if (length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return NormalizeLineEndings(Encoding.UTF8.GetString(bytes, 3, length - 3));
        return NormalizeLineEndings(Encoding.UTF8.GetString(bytes, 0, length));
    }

    static string DecodeCp437(byte[] bytes, int length)
    {
        try
        {
            EnsureCodePagesRegistered();
            int start = (length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) ? 3 : 0;
            string raw = Encoding.GetEncoding(437).GetString(bytes, start, length - start);
            return NormalizeLineEndings(MapCp437ControlGlyphs(raw));
        }
        catch
        {
            return DecodeUtf8(bytes, length);
        }
    }

    static string ChooseBestAutoText(byte[] bytes, int length, string kind, string utf8, string cp437)
    {
        if (length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return utf8;

        if (kind is "NFO" or "DIZ" && HasHighOrCp437ControlBytes(bytes, length))
        {
            if (!HasCp437ControlGlyphBytes(bytes, length))
            {
                try
                {
                    _ = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes, 0, length);
                    return utf8;
                }
                catch (DecoderFallbackException)
                {
                    return cp437;
                }
            }
            return cp437;
        }
        return utf8;
    }

    static void EnsureCodePagesRegistered()
    {
        if (_codePagesRegistered) return;
        lock (CodePageLock)
        {
            if (_codePagesRegistered) return;
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _codePagesRegistered = true;
        }
    }

    static int TrimTrailingDosEof(byte[] bytes, string kind)
    {
        int length = bytes.Length;
        if (kind is not ("NFO" or "DIZ")) return length;
        while (length > 0 && (bytes[length - 1] == 0x00 || bytes[length - 1] == DosEndOfFileByte))
            length--;
        return length;
    }

    static bool HasHighOrCp437ControlBytes(byte[] bytes, int length)
    {
        for (int i = 0; i < length; i++)
            if (bytes[i] >= 0x80 || IsCp437ControlGlyphByte(bytes[i]))
                return true;
        return false;
    }

    static bool HasCp437ControlGlyphBytes(byte[] bytes, int length)
    {
        for (int i = 0; i < length; i++)
            if (IsCp437ControlGlyphByte(bytes[i]))
                return true;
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
        if (!needsMapping) return text;

        StringBuilder sb = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\u007F') sb.Append('⌂');
            else if (ch >= '\u0001' && ch <= '\u001F' && ch is not ('\t' or '\n' or '\r')) sb.Append(Cp437LowGlyphs[ch]);
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    static string NormalizeLineEndings(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    static long SafeGetDirWriteTicks(string dir)
    {
        try { return Directory.GetLastWriteTimeUtc(dir).Ticks; }
        catch { return 0L; }
    }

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
