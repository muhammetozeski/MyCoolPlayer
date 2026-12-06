using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.Services.Playlists;

namespace MyCoolPlayer.MainProject.Services.Culture;

/// <summary>
/// Loads and queries the embedded Turkish and English format culture encyclopedia,
/// and computes safe file-size versus decoded-PCM compression summaries.
/// </summary>
public static class FormatCultureCatalog
{
    const bool IsLogEnabled = true;
    const double SlowViewModelBuildWarningMs = 30.0;
    const string TurkishLanguageCode = "tr";
    const string EnglishLanguageCode = "en";
    const string TurkishResourceName = "MyCoolPlayer.MainProject.Localization.CultureData.culture.tr.json";
    const string EnglishResourceName = "MyCoolPlayer.MainProject.Localization.CultureData.culture.en.json";
    const int DefaultPcmBytesPerSecond = 48000 * 2 * 2;
    const double DefaultReferenceDurationSeconds = 180.0;
    const double MaxReferenceDurationSeconds = 86400.0;
    const double SignificantCompressionRatioThreshold = 1.05;
    const double BytesPerKilobyte = 1024.0;
    const double BytesPerMegabyte = 1024.0 * 1024.0;
    const double BytesPerGigabyte = 1024.0 * 1024.0 * 1024.0;
    const long FloppyDiskBytes = 1_474_560L;

    static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    static readonly Lazy<CultureLanguageStore> TurkishStore = new(
        static () => LoadStore(TurkishResourceName),
        LazyThreadSafetyMode.ExecutionAndPublication);

    static readonly Lazy<CultureLanguageStore> EnglishStore = new(
        static () => LoadStore(EnglishResourceName),
        LazyThreadSafetyMode.ExecutionAndPublication);

    sealed class CultureLanguageStore
    {
        public static CultureLanguageStore Empty { get; } = new(
            [],
            new Dictionary<string, FormatCultureEntry>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, FormatCultureEntry>(StringComparer.OrdinalIgnoreCase));

        public IReadOnlyList<FormatCultureEntry> Entries { get; }
        public Dictionary<string, FormatCultureEntry> ByFormatKey { get; }
        public Dictionary<string, FormatCultureEntry> ByExtension { get; }

        public CultureLanguageStore(
            IReadOnlyList<FormatCultureEntry> entries,
            Dictionary<string, FormatCultureEntry> byFormatKey,
            Dictionary<string, FormatCultureEntry> byExtension)
        {
            Entries = entries;
            ByFormatKey = byFormatKey;
            ByExtension = byExtension;
        }
    }

    #region Public Lookup API

    /// <summary>Looks up a format encyclopedia entry by file extension or file path in the active or specified language.</summary>
    /// <param name="extension">File extension (with or without leading dot) or full file path.</param>
    /// <param name="languageCode">Optional language override (<c>tr</c> or <c>en</c>); defaults to <see cref="LocManager.Current"/>.</param>
    /// <returns>The matching <see cref="FormatCultureEntry"/>, or null if not found.</returns>
    public static FormatCultureEntry? GetByExtension(string extension, string? languageCode = null)
    {
        string normalized = NormalizeExtension(extension);
        if (normalized.Length == 0)
            return null;

        CultureLanguageStore store = GetStore(languageCode);
        return store.ByExtension.TryGetValue(normalized, out FormatCultureEntry? entry)
            ? entry
            : null;
    }

    /// <summary>Looks up a format encyclopedia entry by canonical <see cref="FormatCultureEntry.FormatKey"/>.</summary>
    /// <param name="formatKey">Canonical format key (for example <c>xm</c>, <c>sid</c>, <c>v2m</c>, or <c>c2</c>).</param>
    /// <param name="languageCode">Optional language override (<c>tr</c> or <c>en</c>); defaults to <see cref="LocManager.Current"/>.</param>
    /// <returns>The matching <see cref="FormatCultureEntry"/>, or null if not found.</returns>
    public static FormatCultureEntry? GetByFormatKey(string formatKey, string? languageCode = null)
    {
        if (string.IsNullOrWhiteSpace(formatKey))
            return null;

        string trimmed = formatKey.Trim().TrimStart('.');
        if (trimmed.Length == 0)
            return null;

        CultureLanguageStore store = GetStore(languageCode);
        if (store.ByFormatKey.TryGetValue(trimmed, out FormatCultureEntry? entry))
            return entry;

        string asExt = "." + trimmed;
        return store.ByExtension.TryGetValue(asExt, out FormatCultureEntry? byExt)
            ? byExt
            : null;
    }

    /// <summary>Returns all format encyclopedia entries in the active or specified language.</summary>
    /// <param name="languageCode">Optional language override (<c>tr</c> or <c>en</c>); defaults to <see cref="LocManager.Current"/>.</param>
    /// <returns>Read-only ordered list of all loaded format entries.</returns>
    public static IReadOnlyList<FormatCultureEntry> GetAllEntries(string? languageCode = null) =>
        GetStore(languageCode).Entries;

    /// <summary>Formats a compression ratio multiplier using locale-appropriate thousand and decimal separators.</summary>
    /// <param name="ratio">Compression multiplier.</param>
    /// <param name="languageCode">Optional language override (<c>tr</c> or <c>en</c>); defaults to <see cref="LocManager.Current"/>.</param>
    /// <returns>Formatted ratio badge ending with <c>×</c> (for example <c>6.590×</c> in Turkish or <c>6,590×</c> in English).</returns>
    public static string FormatRatioBadge(double ratio, string? languageCode = null)
    {
        if (!double.IsFinite(ratio) || ratio <= 0.0)
            return "1×";

        CultureInfo culture = CreateCulture(ResolveLanguageCode(languageCode));
        return $"{FormatRatio(ratio, culture)}×";
    }

    /// <summary>
    /// Computes a safe, human-readable comparison between an encoded file size and its estimated uncompressed PCM footprint,
    /// handling infinite-loop or unknown durations without dividing by zero.
    /// </summary>
    /// <param name="stats">Raw compression statistics provided by a decoder or track metadata probe.</param>
    /// <param name="languageCode">Optional language override (<c>tr</c> or <c>en</c>); defaults to <see cref="LocManager.Current"/>.</param>
    /// <returns>Computed <see cref="CompressionMiracleSummary"/> with formatted sizes, ratio, and localized headline.</returns>
    public static CompressionMiracleSummary BuildCompressionMiracle(CompressionStats stats, string? languageCode = null)
    {
        ArgumentNullException.ThrowIfNull(stats);

        string resolvedLang = ResolveLanguageCode(languageCode);
        CultureInfo culture = CreateCulture(resolvedLang);

        long originalBytes = Math.Max(0L, stats.OriginalBytes);
        int pcmBytesPerSec = stats.PcmBytesPerSec > 0 ? stats.PcmBytesPerSec : DefaultPcmBytesPerSecond;
        bool hasKnownDuration = stats.ReferenceDuration > TimeSpan.Zero && stats.ReferenceDuration < TimeSpan.MaxValue;
        double referenceSeconds = hasKnownDuration
            ? Math.Clamp(stats.ReferenceDuration.TotalSeconds, 0.001, MaxReferenceDurationSeconds)
            : DefaultReferenceDurationSeconds;

        long estimatedPcmBytes = (long)Math.Round(referenceSeconds * pcmBytesPerSec, MidpointRounding.AwayFromZero);
        double ratio;

        if (stats.ExactRatioOverride is double exactRatio && double.IsFinite(exactRatio) && exactRatio > 0.0)
        {
            ratio = exactRatio;
            if (!hasKnownDuration && originalBytes > 0)
                estimatedPcmBytes = (long)Math.Round(Math.Min(originalBytes * ratio, long.MaxValue / 2.0), MidpointRounding.AwayFromZero);
        }
        else if (originalBytes > 0 && estimatedPcmBytes > 0)
        {
            ratio = (double)estimatedPcmBytes / originalBytes;
        }
        else
        {
            ratio = 0.0;
        }

        if (!double.IsFinite(ratio) || ratio < 0.0)
            ratio = 0.0;

        string humanOriginal = FormatByteSize(originalBytes, culture);
        string humanPcm = FormatByteSize(estimatedPcmBytes, culture);
        string formattedRatio = FormatRatio(ratio, culture);
        string headline = FormatHeadline(resolvedLang, culture, humanOriginal, humanPcm, ratio, formattedRatio);
        string humanScaleNote = FormatHumanScaleNote(resolvedLang, culture, originalBytes, referenceSeconds, ratio, formattedRatio);

        return new CompressionMiracleSummary(
            originalBytes,
            estimatedPcmBytes,
            ratio,
            humanOriginal,
            humanPcm,
            headline,
            humanScaleNote);
    }

    /// <summary>
    /// Builds a complete <see cref="CulturePanelViewModel"/> by combining the embedded format encyclopedia,
    /// live decoder metadata, compression statistics, extracted demoscene notes, and sibling NFO release art.
    /// </summary>
    /// <param name="track">Currently loaded track item, or null when idle.</param>
    /// <param name="liveMetadata">Optional live metadata snapshot returned by the active decoder.</param>
    /// <param name="activeComment">Optional fallback embedded comment string.</param>
    /// <param name="duration">Reported track duration used for uncompressed PCM size comparison.</param>
    /// <param name="richTracker">Optional rich tracker snapshot providing uncapped instrument names.</param>
    /// <param name="languageCode">Optional language override (<c>tr</c> or <c>en</c>); defaults to <see cref="LocManager.Current"/>.</param>
    /// <param name="sidecarBundle">Optional preloaded sidecar document bundle for the track.</param>
    /// <param name="coverArt">Optional preloaded cover artwork for the track.</param>
    /// <returns>Aggregated presentation model for the Culture panel, or null when no track or metadata is active.</returns>
    public static CulturePanelViewModel? BuildCultureViewModel(
        TrackItem? track,
        RichCultureSnapshot? liveMetadata,
        string? activeComment,
        TimeSpan duration,
        TrackerRichSnapshot? richTracker = null,
        string? languageCode = null,
        TrackSidecarBundle? sidecarBundle = null,
        TrackCoverArt? coverArt = null)
    {
        if (track is null && liveMetadata is null)
            return null;

        Stopwatch stopwatch = Stopwatch.StartNew();
        string resolvedLang = ResolveLanguageCode(languageCode);
        bool catalogCacheHit = (resolvedLang == TurkishLanguageCode ? TurkishStore : EnglishStore).IsValueCreated;
        bool modernProbeCacheHit = false;
        string formatKey = string.Empty;
        FormatCultureEntry? encyclopedia = null;
        CompressionMiracleSummary? compression = null;
        DemosceneNotepadData? notepad = null;
        TrackSidecarBundle resolvedBundle = TrackSidecarBundle.Empty;
        TrackCoverArt? resolvedArt = null;

        try
        {
            Log($"FormatCultureCatalog.BuildCultureViewModel starting; file='{track?.FileName}'; liveFormatKey='{liveMetadata?.FormatKey}'; language={resolvedLang}; catalogCache={(catalogCacheHit ? "hit" : "miss")}", isRun: IsLogEnabled);

            // If inspecting a modern track whose stream metadata wasn't passed in, check ModernTrackMetadataProbe cache
            if (liveMetadata is null && track is not null && Audio.Decoders.ModernTrackMetadataProbe.TryGetCached(track.FilePath) is { } cachedModern)
            {
                modernProbeCacheHit = true;
                liveMetadata = Audio.Decoders.ModernTrackMetadataProbe.ToCultureSnapshot(cachedModern, duration);
            }

            string ext = track?.Extension ?? string.Empty;
            formatKey = !string.IsNullOrWhiteSpace(liveMetadata?.FormatKey)
                ? liveMetadata.FormatKey.Trim().ToLowerInvariant()
                : ext.Trim().TrimStart('.').ToLowerInvariant();

            encyclopedia = !string.IsNullOrWhiteSpace(liveMetadata?.FormatKey)
                ? GetByFormatKey(liveMetadata.FormatKey, languageCode) ?? GetByExtension(ext, languageCode)
                : GetByExtension(ext, languageCode);

            if (string.IsNullOrWhiteSpace(formatKey) && encyclopedia is not null)
                formatKey = encyclopedia.FormatKey;

            if (liveMetadata?.Compression is { } liveStats)
            {
                compression = BuildCompressionMiracle(liveStats, languageCode);
            }
            else
            {
                long fileBytes = liveMetadata is { OriginalFileBytes: > 0 }
                    ? liveMetadata.OriginalFileBytes
                    : (track is not null ? track.EnsureFileSizeCached() : 0L);
                if (fileBytes > 0)
                {
                    int pcmRate = liveMetadata is { DecodedPcmBytesPerSecond: > 0 }
                        ? liveMetadata.DecodedPcmBytesPerSecond
                        : DefaultPcmBytesPerSecond;
                    compression = BuildCompressionMiracle(
                        new CompressionStats(fileBytes, fileBytes, duration, pcmRate),
                        languageCode);
                }
            }

            notepad = ExtractDemosceneNotepad(liveMetadata, activeComment, richTracker);

            resolvedBundle = sidecarBundle
                ?? (track is not null && !string.IsNullOrWhiteSpace(track.FilePath)
                    ? TrackSidecarService.LoadBundleForTrack(track.FilePath)
                    : TrackSidecarBundle.Empty);

            string? nfoName = resolvedBundle.HasNfo ? resolvedBundle.NfoAndTextDocuments[0].FileName : null;
            string? nfoText = resolvedBundle.HasNfo ? resolvedBundle.NfoAndTextDocuments[0].RawText : null;

            resolvedArt = coverArt
                ?? (track is not null ? TrackArtService.TryGetCached(track.FilePath, out _) : null);

            string trackTitle = !string.IsNullOrWhiteSpace(liveMetadata?.Title)
                ? liveMetadata.Title
                : (track?.DisplayTitle ?? string.Empty);

            return new CulturePanelViewModel(
                TrackTitle: trackTitle,
                FormatKey: formatKey,
                Encyclopedia: encyclopedia,
                LiveMetadata: liveMetadata,
                Compression: compression,
                Notepad: notepad,
                SidecarNfoText: nfoText,
                SidecarNfoName: nfoName,
                SidecarBundle: resolvedBundle,
                CoverArt: resolvedArt,
                Track: track);
        }
        finally
        {
            stopwatch.Stop();
            double elapsedMs = stopwatch.Elapsed.TotalMilliseconds;
            if (elapsedMs >= SlowViewModelBuildWarningMs)
            {
                Log($"FormatCultureCatalog.BuildCultureViewModel exceeded threshold; file='{track?.FileName}'; formatKey={formatKey}; elapsedMs={elapsedMs:F3}; thresholdMs={SlowViewModelBuildWarningMs:F0}", LogLevel.Warning, isRun: IsLogEnabled);
            }

            Log($"FormatCultureCatalog.BuildCultureViewModel finished; file='{track?.FileName}'; formatKey={formatKey}; language={resolvedLang}; catalogCache={(catalogCacheHit ? "hit" : "miss")}; modernProbeCache={(modernProbeCacheHit ? "hit" : "miss")}; hasEncyclopedia={encyclopedia is not null}; ratio={(compression?.Ratio ?? 0.0):F2}; notepadLines={notepad?.Lines.Count ?? 0}; sidecarDocs={resolvedBundle.AllDocuments.Count}; hasArt={resolvedArt is not null}; elapsedMs={elapsedMs:F3}", isRun: IsLogEnabled);
        }
    }

    static DemosceneNotepadData? ExtractDemosceneNotepad(
        RichCultureSnapshot? liveMetadata,
        string? activeComment,
        TrackerRichSnapshot? richTracker)
    {
        string? songMessage = !string.IsNullOrWhiteSpace(richTracker?.EmbeddedComments)
            ? richTracker.EmbeddedComments
            : activeComment;

        IEnumerable<string>? instruments = null;
        IEnumerable<string>? samples = null;

        if (richTracker is { Instruments.Count: > 0 })
        {
            bool hasInstrumentSection = liveMetadata?.Sections.Any(
                static s => s.Title.StartsWith("Instruments", StringComparison.OrdinalIgnoreCase)) == true;
            bool isSampleOnlyFallback = !hasInstrumentSection
                && richTracker.Instruments.All(static inst => inst.SampleCount == 1);

            if (isSampleOnlyFallback)
            {
                samples = richTracker.Instruments.Select(static inst => inst.Name);
            }
            else
            {
                instruments = richTracker.Instruments.Select(static inst => inst.Name);
                samples = FindSectionLinesWithoutSlotPrefix(liveMetadata, "Samples");
            }

            Log($"ExtractDemosceneNotepad selected richTracker branch; instrumentCount={richTracker.Instruments.Count}; isSampleOnlyFallback={isSampleOnlyFallback}", isRun: IsLogEnabled);
            return DemosceneNoteExtractor.Extract(songMessage: songMessage, instrumentNames: instruments, sampleNames: samples);
        }

        if (liveMetadata is { DemosceneNotes.Count: > 0 })
        {
            List<string> cleanedNotes = new(liveMetadata.DemosceneNotes.Count);
            foreach (string raw in liveMetadata.DemosceneNotes)
                cleanedNotes.Add(StripSlotIndexPrefix(raw));

            string? msgForNonTracker = string.IsNullOrWhiteSpace(songMessage) ? null : songMessage;
            bool suppressedDuplicateSongMessage = false;
            if (msgForNonTracker is not null && cleanedNotes.Any(l => !string.IsNullOrWhiteSpace(l) && msgForNonTracker.Contains(l.Trim(), StringComparison.Ordinal)))
            {
                msgForNonTracker = null;
                suppressedDuplicateSongMessage = true;
            }

            Log($"ExtractDemosceneNotepad selected liveMetadata.DemosceneNotes branch; rawNoteCount={liveMetadata.DemosceneNotes.Count}; suppressedDuplicateSongMessage={suppressedDuplicateSongMessage}", isRun: IsLogEnabled);
            return DemosceneNoteExtractor.Extract(songMessage: msgForNonTracker, instrumentNames: cleanedNotes);
        }

        instruments = FindSectionLinesWithoutSlotPrefix(liveMetadata, "Instruments");
        samples = FindSectionLinesWithoutSlotPrefix(liveMetadata, "Samples");
        Log($"ExtractDemosceneNotepad selected section-fallback branch; hasSongMessage={!string.IsNullOrWhiteSpace(songMessage)}; hasInstruments={instruments is not null}; hasSamples={samples is not null}", isRun: IsLogEnabled);
        return DemosceneNoteExtractor.Extract(songMessage: songMessage, instrumentNames: instruments, sampleNames: samples);
    }

    static IEnumerable<string>? FindSectionLinesWithoutSlotPrefix(RichCultureSnapshot? liveMetadata, string titlePrefix)
    {
        if (liveMetadata is not { Sections.Count: > 0 })
            return null;

        foreach (CultureSection section in liveMetadata.Sections)
        {
            if (section.Lines.Count == 0) continue;
            if (section.Title.StartsWith(titlePrefix, StringComparison.OrdinalIgnoreCase))
                return section.Lines.Select(static line => StripSlotIndexPrefix(line));
        }

        return null;
    }

    static string StripSlotIndexPrefix(string? line)
    {
        if (string.IsNullOrEmpty(line))
            return string.Empty;

        int digits = 0;
        while (digits < line.Length && digits < 3 && char.IsAsciiDigit(line[digits]))
            digits++;

        if (digits > 0 && digits + 1 < line.Length && line[digits] == ' ' && line[digits + 1] == ' ')
            return line[(digits + 2)..];

        return line;
    }

    #endregion

    #region Resource Loading & Formatting Helpers

    static CultureLanguageStore GetStore(string? languageCode)
    {
        string resolved = ResolveLanguageCode(languageCode);
        CultureLanguageStore primary = resolved == TurkishLanguageCode
            ? TurkishStore.Value
            : EnglishStore.Value;

        if (primary.Entries.Count > 0)
            return primary;

        string fallbackLanguage = resolved == TurkishLanguageCode ? EnglishLanguageCode : TurkishLanguageCode;
        Log($"FormatCultureCatalog.GetStore primary store empty; falling back; requested={resolved}; fallback={fallbackLanguage}", LogLevel.Warning, isRun: IsLogEnabled);
        return resolved == TurkishLanguageCode
            ? EnglishStore.Value
            : TurkishStore.Value;
    }

    static CultureLanguageStore LoadStore(string resourceName)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        int validEntryCount = 0;
        int mappedExtensionCount = 0;
        try
        {
            Log($"FormatCultureCatalog.LoadStore starting; cache=miss; resource='{resourceName}'", isRun: IsLogEnabled);
            Assembly assembly = Assembly.GetExecutingAssembly();
            using Stream? stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                Log($"Embedded culture data resource '{resourceName}' was not found.", LogLevel.Warning, isRun: IsLogEnabled);
                return CultureLanguageStore.Empty;
            }

            List<FormatCultureEntry>? parsed = JsonSerializer.Deserialize<List<FormatCultureEntry>>(stream, SerializerOptions);
            if (parsed is null || parsed.Count == 0)
            {
                Log($"Embedded culture data resource '{resourceName}' parsed with zero entries.", LogLevel.Warning, isRun: IsLogEnabled);
                return CultureLanguageStore.Empty;
            }

            Dictionary<string, FormatCultureEntry> byKey = new(parsed.Count, StringComparer.OrdinalIgnoreCase);
            Dictionary<string, FormatCultureEntry> byExt = new(parsed.Count * 2, StringComparer.OrdinalIgnoreCase);
            List<FormatCultureEntry> validEntries = new(parsed.Count);

            foreach (FormatCultureEntry item in parsed)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.FormatKey))
                    continue;

                FormatCultureEntry normalizedEntry = NormalizeEntry(item);
                validEntries.Add(normalizedEntry);
                byKey[normalizedEntry.FormatKey] = normalizedEntry;

                foreach (string ext in normalizedEntry.Extensions)
                {
                    string normalizedExt = NormalizeExtension(ext);
                    if (normalizedExt.Length > 0)
                        byExt[normalizedExt] = normalizedEntry;
                }
            }

            validEntryCount = validEntries.Count;
            mappedExtensionCount = byExt.Count;
            string[] loadedCatalogKeys = validEntries
                .Select(static entry => $"catalogEntry={entry.FormatKey}; category={entry.CategoryKey}; extensionCount={entry.Extensions.Count}\n")
                .ToArray();
            Log(loadedCatalogKeys, isRun: IsLogEnabled);

            return new CultureLanguageStore(validEntries, byKey, byExt);
        }
        catch (Exception ex)
        {
            Log($"Failed to load embedded culture data resource '{resourceName}'; error={ex}", LogLevel.Error, isRun: IsLogEnabled);
            return CultureLanguageStore.Empty;
        }
        finally
        {
            stopwatch.Stop();
            Log($"FormatCultureCatalog.LoadStore finished; resource='{resourceName}'; validEntries={validEntryCount}; mappedExtensions={mappedExtensionCount}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    static FormatCultureEntry NormalizeEntry(FormatCultureEntry entry) => new(
        entry.FormatKey.Trim().ToLowerInvariant(),
        entry.Extensions ?? [],
        entry.DisplayName ?? string.Empty,
        entry.EraYear ?? string.Empty,
        entry.Creator ?? string.Empty,
        entry.TargetHardware ?? string.Empty,
        entry.CategoryKey ?? string.Empty,
        entry.Summary ?? string.Empty,
        entry.HistoryStory ?? string.Empty,
        entry.FestivalStories ?? [],
        entry.TechnicalQuirks ?? [],
        entry.WhatToListenFor ?? []);

    static string ResolveLanguageCode(string? languageCode)
    {
        string raw = string.IsNullOrWhiteSpace(languageCode)
            ? LocManager.Current
            : languageCode;

        string normalized = (raw ?? string.Empty).Trim().ToLowerInvariant();
        if (normalized == TurkishLanguageCode || normalized.StartsWith("tr-", StringComparison.Ordinal))
            return TurkishLanguageCode;

        return EnglishLanguageCode;
    }

    static CultureInfo CreateCulture(string resolvedLanguageCode) =>
        resolvedLanguageCode == TurkishLanguageCode
            ? CultureInfo.GetCultureInfo("tr-TR")
            : CultureInfo.InvariantCulture;

    static string NormalizeExtension(string? extension)
    {
        if (string.IsNullOrWhiteSpace(extension))
            return string.Empty;

        string trimmed = extension.Trim();
        if (trimmed.Contains(Path.DirectorySeparatorChar) || trimmed.Contains(Path.AltDirectorySeparatorChar))
        {
            string fromPath = Path.GetExtension(trimmed);
            return fromPath.Length > 1 ? fromPath.ToLowerInvariant() : string.Empty;
        }

        if (trimmed.StartsWith('.'))
            return trimmed.Length > 1 ? trimmed.ToLowerInvariant() : string.Empty;

        int dotIndex = trimmed.LastIndexOf('.');
        if (dotIndex >= 0 && dotIndex < trimmed.Length - 1)
            return trimmed[dotIndex..].ToLowerInvariant();

        return "." + trimmed.ToLowerInvariant();
    }

    static string FormatByteSize(long bytes, CultureInfo culture)
    {
        if (bytes < 1024L)
            return $"{bytes.ToString("N0", culture)} B";

        if (bytes < 1024L * 1024L)
            return $"{(bytes / BytesPerKilobyte).ToString("F1", culture)} KB";

        if (bytes < 1024L * 1024L * 1024L)
            return $"{(bytes / BytesPerMegabyte).ToString("F1", culture)} MB";

        return $"{(bytes / BytesPerGigabyte).ToString("F2", culture)} GB";
    }

    static string FormatRatio(double ratio, CultureInfo culture)
    {
        if (ratio >= 100.0)
            return ratio.ToString("N0", culture);

        if (ratio >= 10.0)
            return ratio.ToString("N1", culture);

        return ratio.ToString("N2", culture);
    }

    static string FormatHeadline(
        string resolvedLang,
        CultureInfo culture,
        string humanOriginal,
        string humanPcm,
        double ratio,
        string formattedRatio)
    {
        if (ratio <= 0.0)
            return $"{humanOriginal} → {humanPcm}";

        if (ratio < SignificantCompressionRatioThreshold)
            return $"{humanOriginal} → {humanPcm} ({formattedRatio}×)";

        string activeLoc = ResolveLanguageCode(LocManager.Current);
        if (resolvedLang == activeLoc && !string.IsNullOrWhiteSpace(Strings.CultureCompressionRatioFormat))
        {
            try
            {
                return string.Format(culture, Strings.CultureCompressionRatioFormat, humanOriginal, humanPcm, formattedRatio);
            }
            catch (FormatException ex)
            {
                Log($"Invalid CultureCompressionRatioFormat string; error={ex}", LogLevel.Warning, isRun: IsLogEnabled);
            }
        }

        return resolvedLang == EnglishLanguageCode
            ? string.Format(culture, "{0} → {1} ({2}× smaller)", humanOriginal, humanPcm, formattedRatio)
            : string.Format(culture, "{0} → {1} ({2}×)", humanOriginal, humanPcm, formattedRatio);
    }

    static string FormatHumanScaleNote(
        string resolvedLang,
        CultureInfo culture,
        long originalBytes,
        double referenceSeconds,
        double ratio,
        string formattedRatio)
    {
        if (originalBytes <= 0 || ratio < SignificantCompressionRatioThreshold)
            return string.Empty;

        string activeLoc = ResolveLanguageCode(LocManager.Current);

        if (originalBytes < FloppyDiskBytes)
        {
            long floppyCount = Math.Max(1L, FloppyDiskBytes / originalBytes);
            string formattedCount = floppyCount.ToString("N0", culture);
            if (resolvedLang == activeLoc && !string.IsNullOrWhiteSpace(Strings.CultureFloppyScaleFormat))
            {
                try
                {
                    return string.Format(culture, Strings.CultureFloppyScaleFormat, formattedCount, formattedRatio);
                }
                catch (FormatException ex)
                {
                    Log($"Invalid CultureFloppyScaleFormat string; error={ex}", LogLevel.Warning, isRun: IsLogEnabled);
                }
            }

            return resolvedLang == EnglishLanguageCode
                ? string.Format(culture, "~{0} files fit on a single 1.44 MB 1994 floppy — {1}× smaller than uncompressed PCM WAV.", formattedCount, formattedRatio)
                : string.Format(culture, "1,44 MB'lık 1994 disketine ~{0} adet sığar — sıkıştırılmamış PCM WAV'a kıyasla {1}× daha küçük.", formattedCount, formattedRatio);
        }

        if (referenceSeconds > 0.0)
        {
            double kbps = (originalBytes * 8.0) / (referenceSeconds * 1000.0);
            string formattedKbps = kbps >= 10.0 ? kbps.ToString("N0", culture) : kbps.ToString("F1", culture);
            if (resolvedLang == activeLoc && !string.IsNullOrWhiteSpace(Strings.CultureCompactScaleFormat))
            {
                try
                {
                    return string.Format(culture, Strings.CultureCompactScaleFormat, formattedKbps, formattedRatio);
                }
                catch (FormatException ex)
                {
                    Log($"Invalid CultureCompactScaleFormat string; error={ex}", LogLevel.Warning, isRun: IsLogEnabled);
                }
            }

            return resolvedLang == EnglishLanguageCode
                ? string.Format(culture, "~{0} kbps average stream — {1}× smaller than 1,411 kbps CD WAV.", formattedKbps, formattedRatio)
                : string.Format(culture, "~{0} kbps ortalama akış — 1.411 kbps CD WAV'a kıyasla {1}× tasarruf.", formattedKbps, formattedRatio);
        }

        return string.Empty;
    }

    #endregion
}
