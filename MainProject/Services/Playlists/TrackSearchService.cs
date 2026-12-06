using System.Globalization;
using System.Text;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Services.Audio;

namespace MyCoolPlayer.MainProject.Services.Playlists;

/// <summary>
/// Stateless track search query evaluator and metadata token helper shared across UI panels and playlist curation flows.
/// Supports operators such as <c>fmt:</c>, <c>ext:</c>, <c>cat:</c>, <c>artist:</c>, <c>title:</c>, <c>note:</c>,
/// <c>folder:</c>, <c>r&gt;=</c>, <c>pc&gt;=</c>, <c>dur&gt;</c>, <c>size&lt;</c>, <c>age&lt;</c>, <c>pl:</c>,
/// <c>has:bm/note/guid/gain/artist/rating/plays/sidecar</c>, <c>missing</c>, <c>unplayed</c>, and <c>-</c> negation.
/// </summary>
public static class TrackSearchService
{
    const bool IsLogEnabled = true;

    /// <summary>Pre-tokenized query representation that eliminates per-track string tokenization across 15,000+ track filters.</summary>
    public readonly struct CompiledTrackQuery
    {
        readonly QueryToken[]? _tokens;

        internal CompiledTrackQuery(QueryToken[]? tokens) => _tokens = tokens;

        /// <summary>Gets whether the query has no active search tokens.</summary>
        public bool IsEmpty => _tokens is not { Length: > 0 };

        /// <summary>Evaluates whether <paramref name="track"/> satisfies every token in this compiled query.</summary>
        /// <param name="track">Candidate track item.</param>
        /// <returns><see langword="true"/> when all tokens match; otherwise <see langword="false"/>.</returns>
        public bool Matches(TrackItem track)
        {
            if (_tokens is not { Length: > 0 } tokens)
                return true;

            for (int i = 0; i < tokens.Length; i++)
            {
                ref readonly var entry = ref tokens[i];
                bool hit = entry.IsPlainText
                    ? MatchesPlainText(track, entry.LowerText, entry.Token)
                    : MatchesSingleToken(track, entry.Token);
                if (entry.Negate ? hit : !hit)
                    return false;
            }

            return true;
        }
    }

    internal readonly record struct QueryToken(string Token, string LowerText, bool Negate, bool IsPlainText);

    /// <summary>Compiles <paramref name="query"/> once so thousands of tracks can be evaluated without repeated allocations.</summary>
    /// <param name="query">Raw user search query.</param>
    /// <returns>Compiled query value.</returns>
    public static CompiledTrackQuery CompileQuery(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return default;

        List<string> rawTokens = TokenizeQuery(query);
        if (rawTokens.Count == 0)
            return default;

        var compiled = new QueryToken[rawTokens.Count];
        for (int i = 0; i < rawTokens.Count; i++)
        {
            string rawTok = rawTokens[i];
            bool negate = rawTok.Length > 1 && rawTok[0] == '-';
            string tok = negate ? rawTok[1..] : rawTok;
            bool isPlain = IsPlainTextToken(tok);
            compiled[i] = new QueryToken(tok, isPlain ? tok.ToLowerInvariant() : string.Empty, negate, isPlain);
        }

        return new CompiledTrackQuery(compiled);
    }

    /// <summary>Evaluates whether <paramref name="track"/> matches all space-separated (or quoted) tokens in <paramref name="query"/>.</summary>
    /// <param name="track">Track item to evaluate.</param>
    /// <param name="query">Search query text.</param>
    /// <returns><see langword="true"/> when the track matches all tokens; otherwise <see langword="false"/>.</returns>
    public static bool MatchesQuery(TrackItem track, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;
        return CompileQuery(query).Matches(track);
    }

    static bool IsPlainTextToken(string tok)
    {
        if (tok.Length == 0)
            return true;
        if (tok[0] == '★')
            return false;
        if (tok.Contains(':') || tok.Contains('>') || tok.Contains('<'))
            return false;
        if (tok.Equals("rated", StringComparison.OrdinalIgnoreCase) ||
            tok.Equals("played", StringComparison.OrdinalIgnoreCase) ||
            tok.Equals("missing", StringComparison.OrdinalIgnoreCase) ||
            tok.Equals("unplayed", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    static bool MatchesPlainText(TrackItem t, string lowerTok, string rawTok)
    {
        if (!string.IsNullOrEmpty(t.SearchKey) && t.SearchKey.Contains(lowerTok, StringComparison.Ordinal))
            return true;

        return t.DisplayTitle.Contains(rawTok, StringComparison.OrdinalIgnoreCase) ||
               (t.Artist?.Contains(rawTok, StringComparison.OrdinalIgnoreCase) ?? false) ||
               (t.Note?.Contains(rawTok, StringComparison.OrdinalIgnoreCase) ?? false) ||
               t.FileName.Contains(rawTok, StringComparison.OrdinalIgnoreCase) ||
               t.FolderName.Contains(rawTok, StringComparison.OrdinalIgnoreCase);
    }

    static List<string> TokenizeQuery(string query)
    {
        List<string> tokens = [];
        var sb = new StringBuilder();
        bool inQuotes = false;
        foreach (char c in query)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                continue;
            }
            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (sb.Length > 0)
                {
                    tokens.Add(sb.ToString());
                    sb.Clear();
                }
                continue;
            }
            sb.Append(c);
        }
        if (sb.Length > 0)
            tokens.Add(sb.ToString());
        return tokens;
    }

    /// <summary>Extracts distinct <c>#tag</c> tokens from a track note.</summary>
    /// <param name="note">Optional track note text.</param>
    /// <returns>Distinct hashtags in appearance order.</returns>
    public static List<string> ExtractHashTags(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
            return [];
        List<string> tags = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (string w in note.Split([' ', '\t', '\r', '\n', ',', ';', '|'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (w.Length > 1 && w[0] == '#')
            {
                string clean = w.TrimEnd('.', '!', '?', ':', ')');
                if (clean.Length > 1 && seen.Add(clean))
                    tags.Add(clean);
            }
        }
        return tags;
    }

    /// <summary>Returns the file size in bytes if the track exists on disk, or <c>-1</c> if unavailable.</summary>
    /// <param name="track">Target track item.</param>
    /// <returns>File size in bytes, or <c>-1</c> when missing or inaccessible.</returns>
    public static long TryGetFileSize(TrackItem track)
    {
        if (track.IsMissing || string.IsNullOrWhiteSpace(track.FilePath))
            return -1;
        if (track.FileSizeBytes > 0)
            return track.FileSizeBytes;
        try
        {
            var info = new FileInfo(track.FilePath);
            if (!info.Exists)
                return -1;
            long len = info.Length;
            track.FileSizeBytes = len;
            return len;
        }
        catch (Exception ex)
        {
            Log($"TrackSearchService.TryGetFileSize failed; path={track.FilePath}; error={ex}", isRun: IsLogEnabled);
            return -1;
        }
    }

    /// <summary>Checks whether a sibling <c>.lrc</c>, <c>.nfo</c>, or <c>.txt</c> sidecar exists next to the audio file.</summary>
    /// <param name="track">Target track item.</param>
    /// <returns><see langword="true"/> when at least one sibling sidecar file exists; otherwise <see langword="false"/>.</returns>
    public static bool HasSidecarFile(TrackItem track)
    {
        if (track.IsMissing || string.IsNullOrWhiteSpace(track.FilePath))
            return false;
        try
        {
            return File.Exists(Path.ChangeExtension(track.FilePath, ".lrc"))
                || File.Exists(Path.ChangeExtension(track.FilePath, ".nfo"))
                || File.Exists(Path.ChangeExtension(track.FilePath, ".txt"));
        }
        catch (Exception ex)
        {
            Log($"TrackSearchService.HasSidecarFile failed; path={track.FilePath}; error={ex}", isRun: IsLogEnabled);
            return false;
        }
    }

    /// <summary>Returns the file age in days based on UTC last-write timestamp, or <c>-1</c> if unavailable.</summary>
    /// <param name="track">Target track item.</param>
    /// <returns>File age in days, or <c>-1</c> when missing.</returns>
    public static double TryGetAgeDays(TrackItem track)
    {
        if (track.IsMissing || string.IsNullOrWhiteSpace(track.FilePath))
            return -1;
        try
        {
            return File.Exists(track.FilePath)
                ? Math.Max(0, (DateTime.UtcNow - File.GetLastWriteTimeUtc(track.FilePath)).TotalDays)
                : -1;
        }
        catch (Exception ex)
        {
            Log($"TrackSearchService.TryGetAgeDays failed; path={track.FilePath}; error={ex}", isRun: IsLogEnabled);
            return -1;
        }
    }

    /// <summary>Parses a duration expression such as <c>3m</c>, <c>90s</c>, <c>2:30</c>, or <c>1:02:30</c> into seconds.</summary>
    /// <param name="raw">Raw duration token.</param>
    /// <param name="seconds">Parsed duration in seconds.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public static bool TryParseDurationSeconds(string raw, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(raw))
            return false;
        string s = raw.Trim();
        if (s.Contains(':'))
        {
            string[] parts = s.Split(':');
            if (parts.Length == 2
                && double.TryParse(parts[0], CultureInfo.InvariantCulture, out double mm)
                && double.TryParse(parts[1], CultureInfo.InvariantCulture, out double ss)
                && double.IsFinite(mm) && double.IsFinite(ss) && mm >= 0 && ss >= 0)
            {
                seconds = mm * 60 + ss;
                return double.IsFinite(seconds) && seconds >= 0;
            }
            if (parts.Length == 3
                && double.TryParse(parts[0], CultureInfo.InvariantCulture, out double hh)
                && double.TryParse(parts[1], CultureInfo.InvariantCulture, out double m3)
                && double.TryParse(parts[2], CultureInfo.InvariantCulture, out double s3)
                && double.IsFinite(hh) && double.IsFinite(m3) && double.IsFinite(s3) && hh >= 0 && m3 >= 0 && s3 >= 0)
            {
                seconds = hh * 3600 + m3 * 60 + s3;
                return double.IsFinite(seconds) && seconds >= 0;
            }
            return false;
        }
        if (s.EndsWith('m') || s.EndsWith('M'))
        {
            if (double.TryParse(s[..^1], CultureInfo.InvariantCulture, out double m) && double.IsFinite(m) && m >= 0)
            {
                seconds = m * 60;
                return double.IsFinite(seconds) && seconds >= 0;
            }
            return false;
        }
        if (s.EndsWith('s') || s.EndsWith('S'))
            s = s[..^1];
        return double.TryParse(s, CultureInfo.InvariantCulture, out seconds) && double.IsFinite(seconds) && seconds >= 0;
    }

    /// <summary>Parses a human-readable age token (<c>7d</c>, <c>2w</c>, <c>3m</c>, <c>1y</c>, <c>12h</c>) into days.</summary>
    /// <param name="raw">Raw age token.</param>
    /// <param name="days">Parsed age in days.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public static bool TryParseAgeDays(string raw, out double days)
    {
        days = 0;
        if (string.IsNullOrWhiteSpace(raw))
            return false;
        string s = raw.Trim().ToLowerInvariant();
        double mult = 1.0;
        if (s.EndsWith('y')) { mult = 365.0; s = s[..^1]; }
        else if (s.EndsWith('m')) { mult = 30.0; s = s[..^1]; }
        else if (s.EndsWith('w')) { mult = 7.0; s = s[..^1]; }
        else if (s.EndsWith('h')) { mult = 1.0 / 24.0; s = s[..^1]; }
        else if (s.EndsWith('d') || s.EndsWith('g')) { s = s[..^1]; }
        if (double.TryParse(s, CultureInfo.InvariantCulture, out double val) && double.IsFinite(val) && val >= 0)
        {
            double scaled = val * mult;
            if (!double.IsFinite(scaled))
                return false;
            days = scaled;
            return true;
        }
        return false;
    }

    /// <summary>Parses a size token (<c>200kb</c>, <c>5mb</c>, <c>1gb</c>) into bytes.</summary>
    /// <param name="raw">Raw byte size token.</param>
    /// <param name="bytes">Parsed byte count.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public static bool TryParseByteSize(string raw, out long bytes)
    {
        bytes = 0;
        if (string.IsNullOrWhiteSpace(raw))
            return false;
        string s = raw.Trim().ToLowerInvariant();
        double mult = 1;
        if (s.EndsWith("gb")) { mult = 1024d * 1024 * 1024; s = s[..^2]; }
        else if (s.EndsWith("mb")) { mult = 1024d * 1024; s = s[..^2]; }
        else if (s.EndsWith("kb")) { mult = 1024d; s = s[..^2]; }
        else if (s.EndsWith('g')) { mult = 1024d * 1024 * 1024; s = s[..^1]; }
        else if (s.EndsWith('m')) { mult = 1024d * 1024; s = s[..^1]; }
        else if (s.EndsWith('k')) { mult = 1024d; s = s[..^1]; }
        else if (s.EndsWith('b')) { s = s[..^1]; }
        if (double.TryParse(s, CultureInfo.InvariantCulture, out double val) && double.IsFinite(val) && val >= 0)
        {
            double scaled = val * mult;
            if (!double.IsFinite(scaled) || scaled > long.MaxValue)
                return false;
            bytes = (long)Math.Round(scaled);
            return true;
        }
        return false;
    }

    static bool MatchesSingleToken(TrackItem t, string tok)
    {
        if (tok.StartsWith("fmt:", StringComparison.OrdinalIgnoreCase) || tok.StartsWith("ext:", StringComparison.OrdinalIgnoreCase))
        {
            string want = tok[4..].TrimStart('.');
            return want.Length == 0 || t.Extension.TrimStart('.').Equals(want, StringComparison.OrdinalIgnoreCase);
        }
        if (tok.StartsWith("cat:", StringComparison.OrdinalIgnoreCase))
        {
            string want = tok[4..].Trim();
            if (want.Length == 0)
                return true;
            return t.Category.ToString().Contains(want, StringComparison.OrdinalIgnoreCase) ||
                   FormatCatalog.GetCategoryDisplayName(t.Category).Contains(want, StringComparison.OrdinalIgnoreCase);
        }
        if (tok.StartsWith("artist:", StringComparison.OrdinalIgnoreCase))
        {
            string want = tok[7..].Trim();
            return want.Length == 0 || (t.Artist?.Contains(want, StringComparison.OrdinalIgnoreCase) ?? false);
        }
        if (tok.StartsWith("title:", StringComparison.OrdinalIgnoreCase))
        {
            string want = tok[6..].Trim();
            return want.Length == 0 || t.DisplayTitle.Contains(want, StringComparison.OrdinalIgnoreCase);
        }
        if (tok.StartsWith("note:", StringComparison.OrdinalIgnoreCase))
        {
            string want = tok[5..].Trim();
            return want.Length == 0 ? !string.IsNullOrWhiteSpace(t.Note) : (t.Note?.Contains(want, StringComparison.OrdinalIgnoreCase) ?? false);
        }
        if (tok.Equals("dur:0", StringComparison.OrdinalIgnoreCase))
            return t.DurationSeconds <= 0.1;
        if (tok.StartsWith("folder:", StringComparison.OrdinalIgnoreCase))
        {
            string want = tok[7..].Trim();
            return want.Length == 0 || t.FolderName.Contains(want, StringComparison.OrdinalIgnoreCase);
        }
        if (tok.StartsWith("bm>=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[4..], out int minBm))
            return t.Bookmarks.Count >= minBm;
        if (tok.StartsWith("bm>", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int gtBm))
            return t.Bookmarks.Count > gtBm;
        if (tok.StartsWith("gain>", StringComparison.OrdinalIgnoreCase) && float.TryParse(tok[5..], CultureInfo.InvariantCulture, out float gtGain) && float.IsFinite(gtGain))
            return t.GainDb > gtGain;
        if (tok.StartsWith("gain<", StringComparison.OrdinalIgnoreCase) && float.TryParse(tok[5..], CultureInfo.InvariantCulture, out float ltGain) && float.IsFinite(ltGain))
            return t.GainDb < ltGain;
        if (tok.StartsWith("r>=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int minR))
            return t.Rating >= minR;
        if (tok.StartsWith("r<=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int maxR))
            return t.Rating <= maxR;
        if (tok.StartsWith("r>", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[2..], out int gtR))
            return t.Rating > gtR;
        if (tok.StartsWith("r:", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[2..], out int eqR))
            return t.Rating == eqR;
        if (tok.StartsWith('★') && int.TryParse(tok[1..], out int starMin))
            return t.Rating >= starMin;
        if (tok.StartsWith("pc>=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[4..], out int minPc))
            return t.PlayCount >= minPc;
        if (tok.StartsWith("pc>", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int gtPc))
            return t.PlayCount > gtPc;
        if (tok.StartsWith("pc<=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[4..], out int maxPc))
            return t.PlayCount <= maxPc;
        if (tok.StartsWith("pc:", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int eqPc))
            return t.PlayCount == eqPc;
        if (tok.StartsWith("dur>=", StringComparison.OrdinalIgnoreCase) && TryParseDurationSeconds(tok[5..], out double minDur))
            return minDur <= 0 ? t.DurationSeconds >= 0 : (t.DurationSeconds > 0 && t.DurationSeconds >= minDur);
        if (tok.StartsWith("dur>", StringComparison.OrdinalIgnoreCase) && TryParseDurationSeconds(tok[4..], out double gtDur))
            return t.DurationSeconds > gtDur;
        if (tok.StartsWith("dur<=", StringComparison.OrdinalIgnoreCase) && TryParseDurationSeconds(tok[5..], out double maxDur))
            return t.DurationSeconds > 0 && t.DurationSeconds <= maxDur;
        if (tok.StartsWith("dur<", StringComparison.OrdinalIgnoreCase) && TryParseDurationSeconds(tok[4..], out double ltDur))
            return t.DurationSeconds > 0 && t.DurationSeconds < ltDur;
        if (tok.StartsWith("size>=", StringComparison.OrdinalIgnoreCase) && TryParseByteSize(tok[6..], out long minBytes))
            return TryGetFileSize(t) >= minBytes;
        if (tok.StartsWith("size>", StringComparison.OrdinalIgnoreCase) && TryParseByteSize(tok[5..], out long gtBytes))
            return TryGetFileSize(t) > gtBytes;
        if (tok.StartsWith("size<=", StringComparison.OrdinalIgnoreCase) && TryParseByteSize(tok[6..], out long maxBytes))
        {
            long sz = TryGetFileSize(t);
            return sz >= 0 && sz <= maxBytes;
        }
        if (tok.StartsWith("size<", StringComparison.OrdinalIgnoreCase) && TryParseByteSize(tok[5..], out long ltBytes))
        {
            long sz = TryGetFileSize(t);
            return sz >= 0 && sz < ltBytes;
        }
        if (tok.StartsWith("age<=", StringComparison.OrdinalIgnoreCase) && TryParseAgeDays(tok[5..], out double maxAgeD))
        {
            double age = TryGetAgeDays(t);
            return age >= 0 && age <= maxAgeD;
        }
        if (tok.StartsWith("age<", StringComparison.OrdinalIgnoreCase) && TryParseAgeDays(tok[4..], out double ltAgeD))
        {
            double age = TryGetAgeDays(t);
            return age >= 0 && age < ltAgeD;
        }
        if (tok.StartsWith("age>=", StringComparison.OrdinalIgnoreCase) && TryParseAgeDays(tok[5..], out double minAgeD))
            return TryGetAgeDays(t) >= minAgeD;
        if (tok.StartsWith("age>", StringComparison.OrdinalIgnoreCase) && TryParseAgeDays(tok[4..], out double gtAgeD))
            return TryGetAgeDays(t) > gtAgeD;
        if (tok.StartsWith("pl>=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[4..], out int minPl))
            return PlaylistService.CountPlaylistsContaining(t) >= minPl;
        if (tok.StartsWith("pl<=", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[4..], out int maxPl))
            return PlaylistService.CountPlaylistsContaining(t) <= maxPl;
        if (tok.StartsWith("pl>", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int gtPl))
            return PlaylistService.CountPlaylistsContaining(t) > gtPl;
        if (tok.StartsWith("pl<", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int ltPl))
            return PlaylistService.CountPlaylistsContaining(t) < ltPl;
        if (tok.StartsWith("pl:", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int eqPl))
            return PlaylistService.CountPlaylistsContaining(t) == eqPl;
        if (tok.StartsWith("bm:", StringComparison.OrdinalIgnoreCase) && int.TryParse(tok[3..], out int eqBm))
            return t.Bookmarks.Count == eqBm;
        if (tok.Equals("has:bm", StringComparison.OrdinalIgnoreCase))
            return t.Bookmarks.Count > 0;
        if (tok.Equals("has:note", StringComparison.OrdinalIgnoreCase))
            return !string.IsNullOrWhiteSpace(t.Note);
        if (tok.Equals("has:guid", StringComparison.OrdinalIgnoreCase))
            return !string.IsNullOrWhiteSpace(t.TrackGuid);
        if (tok.Equals("has:gain", StringComparison.OrdinalIgnoreCase))
            return MathF.Abs(t.GainDb) >= 0.1f;
        if (tok.Equals("has:artist", StringComparison.OrdinalIgnoreCase))
            return !string.IsNullOrWhiteSpace(t.Artist);
        if (tok.Equals("has:rating", StringComparison.OrdinalIgnoreCase) || tok.Equals("rated", StringComparison.OrdinalIgnoreCase))
            return t.Rating > 0;
        if (tok.Equals("has:plays", StringComparison.OrdinalIgnoreCase) || tok.Equals("played", StringComparison.OrdinalIgnoreCase))
            return t.PlayCount > 0;
        if (tok.Equals("has:sidecar", StringComparison.OrdinalIgnoreCase))
            return HasSidecarFile(t);
        if (tok.Equals("missing", StringComparison.OrdinalIgnoreCase) || tok.Equals("is:missing", StringComparison.OrdinalIgnoreCase))
            return t.IsMissing;
        if (tok.Equals("unplayed", StringComparison.OrdinalIgnoreCase))
            return t.PlayCount <= 0;

        return MatchesPlainText(t, tok.ToLowerInvariant(), tok);
    }
}
