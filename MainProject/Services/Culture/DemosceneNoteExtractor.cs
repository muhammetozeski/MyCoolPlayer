using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace MyCoolPlayer.MainProject.Services.Culture;

/// <summary>
/// Deterministically extracts embedded composer greetings, release notes, and ASCII art banners
/// from tracker/synth song messages, instrument names, and sample names.
/// </summary>
public static partial class DemosceneNoteExtractor
{
    const bool IsLogEnabled = true;
    const int MaxConsecutiveBlankLines = 1;
    const int TabSpaces = 4;

    static readonly string[] GenericSingleWordLabels =
    [
        "untitled",
        "empty",
        "none",
        "unused",
        "blank",
        "noname",
        "no name",
        "default",
        "sample",
        "instrument"
    ];

    static readonly string[] TechnicalSampleExtensions =
    [
        ".wav",
        ".smp",
        ".iff",
        ".xi",
        ".pat",
        ".its",
        ".s3i",
        ".raw",
        ".8svx",
        ".aif",
        ".aiff",
        ".flac",
        ".ogg",
        ".mp3"
    ];

    static readonly string[] AsciiBannerMotifs =
    [
        "####",
        "////",
        "\\\\\\\\",
        "====",
        "----",
        "____",
        "****",
        "::::",
        "++++",
        "~~~~",
        "||||",
        "+--",
        "--+",
        "|__|",
        "/\\",
        "\\/"
    ];

    [GeneratedRegex(@"^(?:(?:sample|smp|instrument|inst|ins|track|trk|channel|ch|voice|patch|prg|preset)\s*#?\s*\d+\s*[:\.\-_]*|#?\d{1,3}\s*[:\.\-_]*)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex GenericSlotLabelRegex();

    [GeneratedRegex(@"^st-\d{2}\s*:", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SoundtrackerDiskPrefixRegex();

    [GeneratedRegex(@"(?:greet|greets|greetz|grtz|thanks|thx|respect|contact|email|e-mail|http|www\.|irc\.|@|198\d|199\d|200\d|201\d|202\d|composed|written|music\s+by|released|keygen|cracktro|demoscene)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex AuthenticMessageCueRegex();

    #region Public Extraction API

    /// <summary>
    /// Combines embedded module messages, instrument names, and sample names into a clean <see cref="DemosceneNotepadData"/> block
    /// while preserving intentional vertical spacing and ASCII/CP437 banners.
    /// </summary>
    /// <param name="songMessage">Optional embedded song message or header comment text.</param>
    /// <param name="instrumentNames">Optional ordered tracker/synth instrument names.</param>
    /// <param name="sampleNames">Optional ordered tracker/synth sample names.</param>
    /// <param name="preferredSourceLabel">Optional explicit source label override.</param>
    /// <returns>Populated <see cref="DemosceneNotepadData"/>, or null when no meaningful demoscene notes were found.</returns>
    public static DemosceneNotepadData? Extract(
        string? songMessage = null,
        IEnumerable<string>? instrumentNames = null,
        IEnumerable<string>? sampleNames = null,
        string? preferredSourceLabel = null)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        bool hasSongMessageInput = !string.IsNullOrWhiteSpace(songMessage);
        int messageLineCount = 0;
        int rawInstrumentCount = 0;
        int instrumentLineCount = 0;
        int rawSampleCount = 0;
        int sampleLineCount = 0;
        bool deduplicatedSamples = false;
        string resolvedSourceLabel = "none";
        int extractedLineCount = 0;
        bool hasAsciiArt = false;

        try
        {
            Log($"DemosceneNoteExtractor.Extract starting; hasSongMessage={hasSongMessageInput}; preferredSourceLabel='{preferredSourceLabel}'", isRun: IsLogEnabled);

            List<string> messageLines = NormalizeFreeTextBlock(songMessage);
            List<string> rawInstruments = NormalizeSlotList(instrumentNames);
            List<string> rawSamples = NormalizeSlotList(sampleNames);

            List<string> instrumentLines = ExtractMeaningfulSlotLines(rawInstruments);
            List<string> sampleLines = ExtractMeaningfulSlotLines(rawSamples);

            messageLineCount = messageLines.Count;
            rawInstrumentCount = rawInstruments.Count;
            rawSampleCount = rawSamples.Count;
            instrumentLineCount = instrumentLines.Count;

            // Avoid duplicating identical lists when a format exposes the same names as both instruments and samples
            if (instrumentLines.Count > 0 && sampleLines.Count > 0 && AreEquivalentLineLists(instrumentLines, sampleLines))
            {
                sampleLines = [];
                deduplicatedSamples = true;
            }

            sampleLineCount = sampleLines.Count;

            List<string> combined = [];
            List<string> sources = [];

            AppendSection(combined, sources, messageLines, "Song Message");
            AppendSection(combined, sources, instrumentLines, "Instrument Names");
            AppendSection(combined, sources, sampleLines, "Sample Names");

            if (combined.Count == 0)
                return null;

            hasAsciiArt = ContainsAsciiArt(combined);
            resolvedSourceLabel = !string.IsNullOrWhiteSpace(preferredSourceLabel)
                ? preferredSourceLabel.Trim()
                : string.Join(" + ", sources);
            extractedLineCount = combined.Count;

            string[] extractedSources = sources.Select(static src => $"demosceneSource={src}\n").ToArray();
            Log(extractedSources, isRun: IsLogEnabled);

            return new DemosceneNotepadData(resolvedSourceLabel, combined, hasAsciiArt);
        }
        finally
        {
            stopwatch.Stop();
            Log($"DemosceneNoteExtractor.Extract finished; source='{resolvedSourceLabel}'; lineCount={extractedLineCount}; msgLines={messageLineCount}; rawInst={rawInstrumentCount}; instLines={instrumentLineCount}; rawSmp={rawSampleCount}; smpLines={sampleLineCount}; deduplicatedSamples={deduplicatedSamples}; hasAsciiArt={hasAsciiArt}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Determines whether a sequence of lines contains CP437/Unicode box-drawing or multi-line ASCII art banners.</summary>
    /// <param name="lines">Ordered text lines to inspect.</param>
    /// <returns>True when strict monospace art layout should be preserved; otherwise false.</returns>
    public static bool ContainsAsciiArt(IReadOnlyList<string> lines)
    {
        if (lines is null || lines.Count == 0)
            return false;

        int motifLineCount = 0;
        int highSymbolDensityLines = 0;

        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
                continue;

            int nonSpace = 0;
            int artSymbolCount = 0;

            for (int c = 0; c < line.Length; c++)
            {
                char ch = line[c];
                if (IsBoxOrBlockDrawingChar(ch))
                    return true;

                if (!char.IsWhiteSpace(ch))
                {
                    nonSpace++;
                    if (IsAsciiArtGlyph(ch))
                        artSymbolCount++;
                }
            }

            if (HasBannerMotif(line))
                motifLineCount++;

            if (nonSpace >= 6 && (double)artSymbolCount / nonSpace >= 0.40)
                highSymbolDensityLines++;
        }

        return motifLineCount >= 2 || highSymbolDensityLines >= 2;
    }

    #endregion

    #region Normalization & Filler Filtering

    static List<string> NormalizeFreeTextBlock(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string[] rawLines = normalized.Split('\n');
        List<string> cleaned = new(rawLines.Length);

        for (int i = 0; i < rawLines.Length; i++)
            cleaned.Add(SanitizeLine(rawLines[i]));

        return TrimAndCompactLines(cleaned, preserveFullVerticalSpacing: ContainsAsciiArt(cleaned));
    }

    static List<string> NormalizeSlotList(IEnumerable<string>? rawNames)
    {
        if (rawNames is null)
            return [];

        List<string> normalized = [];
        foreach (string? raw in rawNames)
        {
            if (raw is null)
            {
                normalized.Add(string.Empty);
                continue;
            }

            // Occasionally a single slot contains embedded line breaks
            string unified = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            if (unified.Contains('\n'))
            {
                foreach (string part in unified.Split('\n'))
                    normalized.Add(SanitizeLine(part));
            }
            else
            {
                normalized.Add(SanitizeLine(unified));
            }
        }

        return normalized;
    }

    static List<string> ExtractMeaningfulSlotLines(List<string> rawLines)
    {
        if (rawLines.Count == 0)
            return [];

        bool hasArt = ContainsAsciiArt(rawLines);
        if (hasArt)
        {
            List<string> preserved = [];
            for (int i = 0; i < rawLines.Count; i++)
            {
                string line = rawLines[i];
                string trimmed = line.Trim();
                if (trimmed.Length == 0 || !IsPureAutoGeneratedSlot(trimmed))
                    preserved.Add(line);
            }

            return TrimAndCompactLines(preserved, preserveFullVerticalSpacing: true);
        }

        int meaningfulCount = 0;
        int authenticCueCount = 0;
        List<string> filtered = new(rawLines.Count);

        for (int i = 0; i < rawLines.Count; i++)
        {
            string line = rawLines[i];
            string trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                filtered.Add(string.Empty);
                continue;
            }

            bool hasCue = AuthenticMessageCueRegex().IsMatch(trimmed);
            if (hasCue)
                authenticCueCount++;

            if (!hasCue && IsGenericFillerLine(trimmed))
                continue;

            meaningfulCount++;
            filtered.Add(line);
        }

        if (meaningfulCount == 0)
            return [];

        // Keep lines if there is at least one authentic cue, multi-word prose, or non-filler composer text
        if (authenticCueCount == 0 && meaningfulCount == 1)
        {
            string onlyLine = filtered.FirstOrDefault(static l => !string.IsNullOrWhiteSpace(l))?.Trim() ?? string.Empty;
            if (onlyLine.Length <= 2)
                return [];
        }

        return TrimAndCompactLines(filtered, preserveFullVerticalSpacing: false);
    }

    static bool IsGenericFillerLine(string trimmed)
    {
        if (IsPureAutoGeneratedSlot(trimmed))
            return true;

        // Classic ProTracker sample disk labels such as "ST-01:bassdrum"
        if (SoundtrackerDiskPrefixRegex().IsMatch(trimmed))
            return true;

        // Bare single-token sample filenames such as "kick01.wav" or "snare.xi"
        if (!trimmed.Contains(' ') && EndsWithTechnicalSampleExtension(trimmed))
            return true;

        return false;
    }

    static bool IsPureAutoGeneratedSlot(string trimmed)
    {
        if (trimmed.Length == 0)
            return true;

        for (int i = 0; i < GenericSingleWordLabels.Length; i++)
        {
            if (trimmed.Equals(GenericSingleWordLabels[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return GenericSlotLabelRegex().IsMatch(trimmed);
    }

    static bool EndsWithTechnicalSampleExtension(string token)
    {
        for (int i = 0; i < TechnicalSampleExtensions.Length; i++)
        {
            if (token.EndsWith(TechnicalSampleExtensions[i], StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    static string SanitizeLine(string raw)
    {
        if (string.IsNullOrEmpty(raw))
            return string.Empty;

        StringBuilder sb = new(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            char ch = raw[i];
            if (ch == '\0')
                continue;

            if (ch == '\t')
            {
                sb.Append(' ', TabSpaces);
                continue;
            }

            if (char.IsControl(ch))
                continue;

            sb.Append(ch);
        }

        // Preserve leading indentation for ASCII art; strip only trailing whitespace
        return sb.ToString().TrimEnd();
    }

    static List<string> TrimAndCompactLines(List<string> lines, bool preserveFullVerticalSpacing)
    {
        int start = 0;
        while (start < lines.Count && string.IsNullOrWhiteSpace(lines[start]))
            start++;

        int end = lines.Count - 1;
        while (end >= start && string.IsNullOrWhiteSpace(lines[end]))
            end--;

        if (start > end)
            return [];

        List<string> result = new(end - start + 1);
        int consecutiveBlanks = 0;

        for (int i = start; i <= end; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                consecutiveBlanks++;
                if (preserveFullVerticalSpacing || consecutiveBlanks <= MaxConsecutiveBlankLines)
                    result.Add(string.Empty);
            }
            else
            {
                consecutiveBlanks = 0;
                result.Add(line);
            }
        }

        return result;
    }

    static void AppendSection(List<string> target, List<string> sources, List<string> sectionLines, string label)
    {
        if (sectionLines.Count == 0)
            return;

        if (target.Count > 0)
            target.Add(string.Empty);

        target.AddRange(sectionLines);
        sources.Add(label);
    }

    static bool AreEquivalentLineLists(List<string> first, List<string> second)
    {
        if (first.Count != second.Count)
            return false;

        for (int i = 0; i < first.Count; i++)
        {
            if (!string.Equals(first[i].Trim(), second[i].Trim(), StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    static bool IsBoxOrBlockDrawingChar(char ch) =>
        (ch >= '\u2500' && ch <= '\u259F') || ch is '■' or '▪' or '▫';

    static bool IsAsciiArtGlyph(char ch) => ch is
        '/' or '\\' or '|' or '_' or '-' or '=' or '+' or '*' or '#' or '@' or ':' or '~' or '^' or '<' or '>' or '[' or ']' or '(' or ')' or '{' or '}';

    static bool HasBannerMotif(string line)
    {
        for (int i = 0; i < AsciiBannerMotifs.Length; i++)
        {
            if (line.Contains(AsciiBannerMotifs[i], StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    #endregion
}
