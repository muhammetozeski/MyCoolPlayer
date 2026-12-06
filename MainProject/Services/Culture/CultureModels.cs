using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;

namespace MyCoolPlayer.MainProject.Services.Culture;

/// <summary>Encyclopedia dossier describing the history, hardware, and listening craft of an audio format.</summary>
/// <param name="FormatKey">Canonical format key matching <see cref="RichCultureSnapshot.FormatKey"/>.</param>
/// <param name="Extensions">File extensions covered by this format entry (including leading dots).</param>
/// <param name="DisplayName">Human-readable format title.</param>
/// <param name="EraYear">Origin year or era span (for example <c>1994</c> or <c>1987–1992</c>).</param>
/// <param name="Creator">Original author, tracker team, or hardware manufacturer.</param>
/// <param name="TargetHardware">Target sound chip, computer, or console platform.</param>
/// <param name="CategoryKey">Format category key aligning with the library filter categories.</param>
/// <param name="Summary">Concise one-paragraph introduction to what this format is.</param>
/// <param name="HistoryStory">Detailed historical context and technical evolution story.</param>
/// <param name="FestivalStories">Notable demoscene, keygen, or game soundtrack anecdotes.</param>
/// <param name="TechnicalQuirks">Distinctive synthesis limits, hardware tricks, or format quirks.</param>
/// <param name="WhatToListenFor">Concrete musical cues that help listeners recognize the format's signature sound.</param>
public sealed record FormatCultureEntry(
    string FormatKey,
    IReadOnlyList<string> Extensions,
    string DisplayName,
    string EraYear,
    string Creator,
    string TargetHardware,
    string CategoryKey,
    string Summary,
    string HistoryStory,
    IReadOnlyList<string> FestivalStories,
    IReadOnlyList<string> TechnicalQuirks,
    IReadOnlyList<string> WhatToListenFor);

/// <summary>Computed file-size versus decoded-PCM comparison summary rendered in the Culture panel.</summary>
/// <param name="OriginalBytes">Encoded file size in bytes.</param>
/// <param name="EstimatedPcmBytes">Estimated uncompressed PCM size in bytes for the reference duration.</param>
/// <param name="Ratio">Compression factor (<see cref="EstimatedPcmBytes"/> divided by <see cref="OriginalBytes"/>, or exact override).</param>
/// <param name="HumanOriginalSize">Formatted encoded size string (for example <c>4.8 KB</c>).</param>
/// <param name="HumanPcmSize">Formatted uncompressed PCM size string (for example <c>34.6 MB</c>).</param>
/// <param name="Headline">Concise comparison headline explaining the ratio.</param>
/// <param name="HumanScaleNote">Real arithmetic human-scale comparison note (for example 1.44 MB floppy capacity or bitrate savings).</param>
public sealed record CompressionMiracleSummary(
    long OriginalBytes,
    long EstimatedPcmBytes,
    double Ratio,
    string HumanOriginalSize,
    string HumanPcmSize,
    string Headline,
    string HumanScaleNote = "");

/// <summary>Extracted embedded greetings, sample-name messages, or tracker comment block.</summary>
/// <param name="SourceLabel">Origin description (for example <c>Sample Names</c>, <c>Song Message</c>, or <c>Header Comment</c>).</param>
/// <param name="Lines">Ordered message lines preserving original formatting.</param>
/// <param name="HasAsciiArt">True when the lines contain box-drawing or ASCII-art motifs requiring strict monospace layout.</param>
public sealed record DemosceneNotepadData(
    string SourceLabel,
    IReadOnlyList<string> Lines,
    bool HasAsciiArt);

/// <summary>Aggregated presentation model passed to the unified Track Info &amp; Culture panel component.</summary>
/// <param name="TrackTitle">Display title of the active or inspected track.</param>
/// <param name="FormatKey">Canonical format key for the track.</param>
/// <param name="Encyclopedia">Optional static format encyclopedia entry.</param>
/// <param name="LiveMetadata">Optional live or probed metadata snapshot from <see cref="IRichCultureMetadata"/> or <c>ModernTrackMetadataProbe</c>.</param>
/// <param name="Compression">Optional computed compression miracle summary.</param>
/// <param name="Notepad">Optional extracted demoscene notepad content.</param>
/// <param name="SidecarNfoText">Optional decoded text of the primary sibling release <c>.nfo</c>/<c>.diz</c>/<c>.txt</c> file.</param>
/// <param name="SidecarNfoName">Optional filename of the primary discovered sidecar text file.</param>
/// <param name="SidecarBundle">Optional complete bundle of all sibling <c>.nfo</c>, <c>.diz</c>, <c>.txt</c>, and <c>.lrc</c> files.</param>
/// <param name="CoverArt">Optional cached cover art for the track.</param>
/// <param name="Track">Optional underlying <see cref="TrackItem"/> for header emblems and inspector actions.</param>
public sealed record CulturePanelViewModel(
    string TrackTitle,
    string FormatKey,
    FormatCultureEntry? Encyclopedia,
    RichCultureSnapshot? LiveMetadata,
    CompressionMiracleSummary? Compression,
    DemosceneNotepadData? Notepad,
    string? SidecarNfoText,
    string? SidecarNfoName,
    TrackSidecarBundle? SidecarBundle = null,
    TrackCoverArt? CoverArt = null,
    TrackItem? Track = null)
{
    /// <summary>True when either an external <c>.lrc</c> file or embedded lyrics are available.</summary>
    public bool HasLyrics =>
        (SidecarBundle?.HasLyrics ?? false)
        || (LiveMetadata?.SyncedLyrics is { Count: > 0 })
        || (LiveMetadata?.Sections?.Any(static s => s.Kind == CultureSectionKind.Lyrics && !string.IsNullOrWhiteSpace(s.Content)) ?? false);
}
