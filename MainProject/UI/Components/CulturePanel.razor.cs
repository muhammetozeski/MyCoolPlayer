using System.Globalization;
using Microsoft.AspNetCore.Components;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.Services.Culture;
using MyCoolPlayer.MainProject.UI.Layout.Architecture;

namespace MyCoolPlayer.MainProject.UI.Components;

/// <summary>
/// Format &amp; Culture window component displaying a compact passport header, capability-gated tabs,
/// compression scale analysis, live demoscene/NFO spotlight, smart loop controls, and synchronized lyrics.
/// </summary>
public partial class CulturePanel : ThemeComponent
{
    const int MinTargetLoops = 1;
    const int MaxTargetLoops = 16;
    const int MinMaxMinutes = 1;
    const int MaxMaxMinutes = 30;
    const int MinFadeSeconds = 1;
    const int MaxFadeSeconds = 15;
    const int SecondsPerMinute = 60;
    const double SignificantCompressionRatio = 1.05;
    const int MaxSpotlightLines = 4;

    CultureTab activeTab = CultureTab.Overview;
    bool wrapNotepadText;
    bool wrapNfoText;

    #region Parameters

    /// <summary>Aggregated cultural encyclopedia, live metadata, compression, notepad, and sidecar NFO model.</summary>
    [Parameter] public CulturePanelViewModel? Model { get; set; }

    /// <summary>Current loop termination policy configuration for naturally looping formats.</summary>
    [Parameter] public LoopPolicyConfig? LoopPolicy { get; set; }

    /// <summary>Live human-readable status badge reported by the active <see cref="ILoopPolicyStream"/>.</summary>
    [Parameter] public string? LoopStatusBadge { get; set; }

    /// <summary>True when the current track loops structurally rather than ending naturally.</summary>
    [Parameter] public bool NaturallyLoops { get; set; }

    /// <summary>True while the active stream is currently fading out at the end of its loop policy.</summary>
    [Parameter] public bool IsFadingOut { get; set; }

    /// <summary>Current playback position used to highlight synchronized lyrics and active section markers.</summary>
    [Parameter] public TimeSpan CurrentPosition { get; set; }

    /// <summary>Zero-based index of the currently playing subsong inside a multi-tune container.</summary>
    [Parameter] public int ActiveSubsongIndex { get; set; }

    /// <summary>Invoked when the user updates any loop policy mode or numeric threshold.</summary>
    [Parameter] public EventCallback<LoopPolicyConfig> OnLoopPolicyChanged { get; set; }

    /// <summary>Invoked when the user selects a subsong chip.</summary>
    [Parameter] public EventCallback<int> OnSubsongSelected { get; set; }

    /// <summary>Invoked when the user clicks a section marker or synchronized lyric timestamp to seek.</summary>
    [Parameter] public EventCallback<TimeSpan> OnMarkerSeek { get; set; }

    /// <summary>Invoked when the user requests opening the companion Chip &amp; Math Wave Lab panel.</summary>
    [Parameter] public EventCallback OnOpenChipLab { get; set; }

    #endregion

    #region State & Lifecycle

    /// <summary>Selectable top-level tabs inside <see cref="CulturePanel"/>.</summary>
    enum CultureTab
    {
        Overview = 0,
        History = 1,
        LiveData = 2,
        Notepad = 3,
        Nfo = 4,
        Lyrics = 5
    }

    /// <summary>Descriptor for a capability-gated tab button rendered in the single-row tab bar.</summary>
    /// <param name="Tab">Target tab identifier.</param>
    /// <param name="Label">Localized display label.</param>
    /// <param name="BadgeCount">Optional numeric count badge; values less than or equal to zero are omitted.</param>
    sealed record CultureTabDescriptor(CultureTab Tab, string Label, int BadgeCount);

    /// <summary>Grouped visual line composed of one or more timestamped lyric syllables.</summary>
    /// <param name="StartTime">Timestamp of the first fragment in the visual line.</param>
    /// <param name="IsParagraph">True when a visual paragraph break precedes this line.</param>
    /// <param name="Fragments">Ordered lyric fragments with their global index in the track lyric stream.</param>
    sealed record LyricVisualLine(TimeSpan StartTime, bool IsParagraph, List<(int GlobalIndex, SyncedLyricLine Entry)> Fragments);

    /// <summary>Live preview snippet of embedded demoscene notes or sibling NFO art surfaced on the Overview tab.</summary>
    /// <param name="SourceLabel">Short source identifier such as sample names or the NFO filename.</param>
    /// <param name="TargetTab">Destination tab opened when the user clicks the read-all button.</param>
    /// <param name="PreviewLines">First few non-empty lines displayed inline.</param>
    /// <param name="TotalNonEmptyLines">Total count of non-empty lines in the full source.</param>
    /// <param name="IsMonospaceArt">True when strict non-wrapping monospace framing should be preserved.</param>
    sealed record SpotlightPreview(
        string SourceLabel,
        CultureTab TargetTab,
        IReadOnlyList<string> PreviewLines,
        int TotalNonEmptyLines,
        bool IsMonospaceArt);

    /// <summary>Resets <see cref="activeTab"/> to <see cref="CultureTab.Overview"/> if the current track no longer supports the selected tab.</summary>
    protected override void OnParametersSet()
    {
        if (!IsTabAvailable(activeTab, Model))
            activeTab = CultureTab.Overview;
    }

    /// <summary>Switches the currently displayed tab inside <see cref="CulturePanel"/>.</summary>
    /// <param name="tab">Tab to activate.</param>
    void SelectTab(CultureTab tab) => activeTab = tab;

    /// <summary>Toggles word wrapping on the embedded demoscene notepad view.</summary>
    void ToggleNotepadWrap() => wrapNotepadText = !wrapNotepadText;

    /// <summary>Toggles word wrapping on the sidecar NFO / ASCII art view.</summary>
    void ToggleNfoWrap() => wrapNfoText = !wrapNfoText;

    #endregion

    #region Event Handlers

    /// <summary>Invokes the companion Chip &amp; Math Wave Lab panel callback.</summary>
    /// <returns>A task representing the asynchronous callback invocation.</returns>
    Task HandleOpenChipLabAsync() => OnOpenChipLab.InvokeAsync();

    /// <summary>Publishes an updated loop policy with the selected <see cref="LoopPolicyMode"/>.</summary>
    /// <param name="policy">Current loop policy configuration.</param>
    /// <param name="mode">Newly selected loop termination mode.</param>
    /// <returns>A task representing the asynchronous callback invocation.</returns>
    Task HandleLoopModeAsync(LoopPolicyConfig policy, LoopPolicyMode mode) =>
        OnLoopPolicyChanged.InvokeAsync(policy with { Mode = mode });

    /// <summary>Publishes an updated loop policy toggling embedded format fade preference.</summary>
    /// <param name="policy">Current loop policy configuration.</param>
    /// <param name="preferEmbeddedFade">Whether embedded format fade durations should be preferred.</param>
    /// <returns>A task representing the asynchronous callback invocation.</returns>
    Task HandlePreferEmbeddedFadeChangedAsync(LoopPolicyConfig policy, bool preferEmbeddedFade) =>
        OnLoopPolicyChanged.InvokeAsync(policy with { PreferEmbeddedFade = preferEmbeddedFade });

    /// <summary>Parses and clamps the target loop count slider input and notifies the parent page.</summary>
    /// <param name="policy">Current loop policy configuration.</param>
    /// <param name="args">Slider change event arguments.</param>
    /// <returns>A task representing the asynchronous callback invocation.</returns>
    Task HandleTargetLoopsInputAsync(LoopPolicyConfig policy, ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int loops))
            return Task.CompletedTask;
        return OnLoopPolicyChanged.InvokeAsync(policy with { TargetLoops = Math.Clamp(loops, MinTargetLoops, MaxTargetLoops) });
    }

    /// <summary>Parses and clamps the maximum playback duration slider input in minutes and notifies the parent page.</summary>
    /// <param name="policy">Current loop policy configuration.</param>
    /// <param name="args">Slider change event arguments.</param>
    /// <returns>A task representing the asynchronous callback invocation.</returns>
    Task HandleMaxMinutesInputAsync(LoopPolicyConfig policy, ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes))
            return Task.CompletedTask;
        int clampedSeconds = Math.Clamp(minutes, MinMaxMinutes, MaxMaxMinutes) * SecondsPerMinute;
        return OnLoopPolicyChanged.InvokeAsync(policy with { MaxDurationSeconds = clampedSeconds });
    }

    /// <summary>Parses and clamps the fade-out duration slider input in seconds and notifies the parent page.</summary>
    /// <param name="policy">Current loop policy configuration.</param>
    /// <param name="args">Slider change event arguments.</param>
    /// <returns>A task representing the asynchronous callback invocation.</returns>
    Task HandleFadeSecondsInputAsync(LoopPolicyConfig policy, ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds))
            return Task.CompletedTask;
        return OnLoopPolicyChanged.InvokeAsync(policy with { FadeOutSeconds = Math.Clamp(seconds, MinFadeSeconds, MaxFadeSeconds) });
    }

    /// <summary>Invokes the subsong selection callback for the chosen subsong index.</summary>
    /// <param name="subsongIndex">Zero-based subsong index.</param>
    /// <returns>A task representing the asynchronous callback invocation.</returns>
    Task HandleSubsongSelectedAsync(int subsongIndex) => OnSubsongSelected.InvokeAsync(subsongIndex);

    /// <summary>Invokes the timeline seek callback for a clicked section marker or lyric timestamp.</summary>
    /// <param name="targetTime">Target playback timestamp.</param>
    /// <returns>A task representing the asynchronous callback invocation.</returns>
    Task HandleMarkerSeekAsync(TimeSpan targetTime) => OnMarkerSeek.InvokeAsync(targetTime);

    #endregion

    #region Capability & View Helpers

    /// <summary>Determines whether a given tab has meaningful content for the active <see cref="CulturePanelViewModel"/>.</summary>
    /// <param name="tab">Tab to check.</param>
    /// <param name="vm">Current culture view model.</param>
    /// <returns>True when the tab should be visible and selectable; otherwise false.</returns>
    static bool IsTabAvailable(CultureTab tab, CulturePanelViewModel? vm)
    {
        if (vm is null)
            return tab == CultureTab.Overview;

        return tab switch
        {
            CultureTab.Overview => true,
            CultureTab.History => vm.Encyclopedia is not null,
            CultureTab.LiveData => HasLiveData(vm),
            CultureTab.Notepad => ResolveNotepad(vm) is { Lines.Count: > 0 },
            CultureTab.Nfo => !string.IsNullOrWhiteSpace(vm.SidecarNfoText),
            CultureTab.Lyrics => vm.LiveMetadata is { SyncedLyrics.Count: > 0 },
            _ => false
        };
    }

    /// <summary>Builds the ordered list of capability-gated tabs available for the current track.</summary>
    /// <param name="vm">Active culture view model.</param>
    /// <param name="notepad">Resolved demoscene notepad data, if any.</param>
    /// <returns>Ordered list of visible tab descriptors.</returns>
    static List<CultureTabDescriptor> BuildVisibleTabs(CulturePanelViewModel vm, DemosceneNotepadData? notepad)
    {
        List<CultureTabDescriptor> tabs =
        [
            new(CultureTab.Overview, Strings.CultureTabOverview, 0)
        ];

        if (vm.Encyclopedia is not null)
            tabs.Add(new(CultureTab.History, Strings.CultureTabHistory, 0));

        if (HasLiveData(vm))
        {
            RichCultureSnapshot live = vm.LiveMetadata!;
            tabs.Add(new(CultureTab.LiveData, Strings.CultureTabLiveData, live.Fields.Count + live.Sections.Count));
        }

        if (notepad is { Lines.Count: > 0 })
            tabs.Add(new(CultureTab.Notepad, Strings.CultureTabNotepad, notepad.Lines.Count));

        if (!string.IsNullOrWhiteSpace(vm.SidecarNfoText))
            tabs.Add(new(CultureTab.Nfo, Strings.CultureTabNfo, 0));

        if (vm.LiveMetadata is { SyncedLyrics.Count: > 0 } synced)
            tabs.Add(new(CultureTab.Lyrics, Strings.CultureTabLyrics, synced.SyncedLyrics.Count));

        return tabs;
    }

    /// <summary>Returns true when the view model exposes live metadata fields, sections, or warnings.</summary>
    /// <param name="vm">Active culture view model.</param>
    /// <returns>True if the Live Data tab has content to render.</returns>
    static bool HasLiveData(CulturePanelViewModel? vm) =>
        vm?.LiveMetadata is { } live && (live.Fields.Count > 0 || live.Sections.Count > 0 || live.Warnings.Count > 0);

    /// <summary>Returns true when the encyclopedia entry includes detailed museum lore for the History tab.</summary>
    /// <param name="enc">Optional format encyclopedia entry.</param>
    /// <returns>True when any detailed history, festival, quirk, or listening cue section is populated.</returns>
    static bool HasHistoryLore(FormatCultureEntry? enc) =>
        enc is not null
        && (!string.IsNullOrWhiteSpace(enc.HistoryStory)
            || enc.FestivalStories.Count > 0
            || enc.TechnicalQuirks.Count > 0
            || enc.WhatToListenFor.Count > 0);

    /// <summary>Returns true when the compression ratio is meaningful enough to display the Compression Miracle card.</summary>
    /// <param name="compression">Computed compression summary for the active track.</param>
    /// <returns>True when <see cref="CompressionMiracleSummary.Ratio"/> is finite and at least <see cref="SignificantCompressionRatio"/>.</returns>
    static bool ShouldShowCompressionMiracle(CompressionMiracleSummary? compression) =>
        compression is not null
        && double.IsFinite(compression.Ratio)
        && compression.Ratio >= SignificantCompressionRatio;

    /// <summary>Formats the tight single-line passport subtitle combining creator and target hardware.</summary>
    /// <param name="enc">Optional format encyclopedia entry.</param>
    /// <returns>Combined <c>Creator · TargetHardware</c> subtitle, or empty when neither field is present.</returns>
    static string FormatPassportSubtitle(FormatCultureEntry? enc)
    {
        if (enc is null)
            return string.Empty;

        string creator = enc.Creator.Trim();
        string hardware = enc.TargetHardware.Trim();

        if (creator.Length > 0 && hardware.Length > 0)
            return $"{creator} · {hardware}";

        return creator.Length > 0 ? creator : hardware;
    }

    /// <summary>Resolves the demoscene notepad from the view model, falling back to raw decoder notes when needed.</summary>
    /// <param name="vm">Current culture view model.</param>
    /// <returns>Resolved <see cref="DemosceneNotepadData"/>, or null when no embedded notes exist.</returns>
    static DemosceneNotepadData? ResolveNotepad(CulturePanelViewModel? vm)
    {
        if (vm is null)
            return null;
        if (vm.Notepad is { Lines.Count: > 0 })
            return vm.Notepad;
        if (vm.LiveMetadata is { DemosceneNotes.Count: > 0 } live)
            return new DemosceneNotepadData(Strings.CultureDemosceneNotepadTitle, live.DemosceneNotes, HasAsciiArt: false);
        return null;
    }

    /// <summary>Builds a 3–4 line live spotlight preview from embedded demoscene notes or sibling NFO art for the Overview tab.</summary>
    /// <param name="notepad">Resolved demoscene notepad data.</param>
    /// <param name="sidecarNfoText">Optional decoded text of a sibling release NFO file.</param>
    /// <param name="sidecarNfoName">Optional filename of the sibling NFO file.</param>
    /// <returns>A populated <see cref="SpotlightPreview"/>, or null when neither source contains visible lines.</returns>
    static SpotlightPreview? BuildSpotlightPreview(DemosceneNotepadData? notepad, string? sidecarNfoText, string? sidecarNfoName)
    {
        if (notepad is { Lines.Count: > 0 })
        {
            (List<string> preview, int totalNonEmpty) = TakeFirstNonEmptyLines(notepad.Lines, MaxSpotlightLines);
            if (preview.Count > 0)
            {
                string source = !string.IsNullOrWhiteSpace(notepad.SourceLabel)
                    ? notepad.SourceLabel
                    : Strings.CultureTabNotepad;
                return new SpotlightPreview(source, CultureTab.Notepad, preview, totalNonEmpty, notepad.HasAsciiArt);
            }
        }

        if (!string.IsNullOrWhiteSpace(sidecarNfoText))
        {
            string normalized = sidecarNfoText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            string[] nfoLines = normalized.Split('\n');
            (List<string> preview, int totalNonEmpty) = TakeFirstNonEmptyLines(nfoLines, MaxSpotlightLines);
            if (preview.Count > 0)
            {
                string source = !string.IsNullOrWhiteSpace(sidecarNfoName)
                    ? sidecarNfoName
                    : Strings.CultureTabNfo;
                return new SpotlightPreview(source, CultureTab.Nfo, preview, totalNonEmpty, IsMonospaceArt: true);
            }
        }

        return null;
    }

    /// <summary>Extracts up to <paramref name="maxLines"/> non-empty lines while counting all non-empty lines in the source.</summary>
    /// <param name="sourceLines">Ordered source lines.</param>
    /// <param name="maxLines">Maximum number of preview lines to capture.</param>
    /// <returns>A tuple containing the captured preview lines and the total non-empty line count.</returns>
    static (List<string> Preview, int TotalNonEmpty) TakeFirstNonEmptyLines(IReadOnlyList<string> sourceLines, int maxLines)
    {
        List<string> preview = new(maxLines);
        int totalNonEmpty = 0;

        for (int i = 0; i < sourceLines.Count; i++)
        {
            string line = sourceLines[i];
            if (string.IsNullOrWhiteSpace(line))
                continue;

            totalNonEmpty++;
            if (preview.Count < maxLines)
                preview.Add(line.TrimEnd());
        }

        return (preview, totalNonEmpty);
    }

    /// <summary>Clamps loop maximum duration seconds into whole minutes within the slider bounds.</summary>
    /// <param name="maxDurationSeconds">Configured maximum loop playback duration in seconds.</param>
    /// <returns>Clamped duration in minutes.</returns>
    static int ClampMaxMinutes(int maxDurationSeconds) =>
        Math.Clamp((int)Math.Round(maxDurationSeconds / (double)SecondsPerMinute), MinMaxMinutes, MaxMaxMinutes);

    /// <summary>Resolves the CSS class list for the live loop status badge.</summary>
    /// <param name="naturallyLoops">True when the active track loops structurally.</param>
    /// <param name="isFadingOut">True when the stream is actively fading out.</param>
    /// <returns>Space-separated CSS class string.</returns>
    static string ResolveLoopBadgeClass(bool naturallyLoops, bool isFadingOut)
    {
        if (isFadingOut)
            return $"{CulturePanelClasses.StatusBadge} {CulturePanelClasses.StatusBadgeFading}";
        if (!naturallyLoops)
            return $"{CulturePanelClasses.StatusBadge} {CulturePanelClasses.StatusBadgeNatural}";
        return CulturePanelClasses.StatusBadge;
    }

    /// <summary>Computes a readable visual bar percentage comparing encoded file size against decoded PCM volume.</summary>
    /// <param name="originalBytes">Encoded file size in bytes.</param>
    /// <param name="estimatedPcmBytes">Estimated uncompressed PCM size in bytes.</param>
    /// <param name="ratio">Computed compression multiplier.</param>
    /// <returns>Clamped percentage in the range [2, 100].</returns>
    static double ComputeEncodedBarPercent(long originalBytes, long estimatedPcmBytes, double ratio)
    {
        if (ratio >= 1.0 && double.IsFinite(ratio))
            return Math.Clamp(100.0 / ratio, 2.0, 100.0);
        if (originalBytes > 0 && estimatedPcmBytes > 0)
            return Math.Clamp((originalBytes * 100.0) / estimatedPcmBytes, 2.0, 100.0);
        return 10.0;
    }

    /// <summary>Formats a compression ratio into a compact human-readable multiplier label.</summary>
    /// <param name="ratio">Compression multiplier.</param>
    /// <returns>Formatted ratio string ending with <c>×</c>.</returns>
    static string FormatRatio(double ratio)
    {
        if (!double.IsFinite(ratio) || ratio <= 0.0)
            return "1×";
        return ratio >= 100.0
            ? $"{Math.Round(ratio).ToString("0", CultureInfo.InvariantCulture)}×"
            : $"{ratio.ToString("0.#", CultureInfo.InvariantCulture)}×";
    }

    /// <summary>Resolves the active loop status badge text from live playback state.</summary>
    /// <param name="loopStatusBadge">Optional live badge text supplied by the stream.</param>
    /// <param name="naturallyLoops">True when the current track loops structurally.</param>
    /// <param name="isFadingOut">True while fading out.</param>
    /// <returns>Localized badge text.</returns>
    static string ResolveLoopBadgeText(string? loopStatusBadge, bool naturallyLoops, bool isFadingOut)
    {
        if (isFadingOut)
            return Strings.LoopFadingBadge;
        if (!string.IsNullOrWhiteSpace(loopStatusBadge))
            return loopStatusBadge;
        return naturallyLoops ? Strings.LoopModeInfinite : Strings.LoopNaturalEndBadge;
    }

    /// <summary>Groups flat culture fields by their declared <see cref="CultureField.Group"/> while preserving encounter order.</summary>
    /// <param name="fields">Flat list of live metadata fields.</param>
    /// <param name="defaultGroup">Fallback group heading for ungrouped fields.</param>
    /// <returns>Ordered list of grouped field buckets.</returns>
    static List<(string GroupName, List<CultureField> Fields)> GroupFields(IReadOnlyList<CultureField> fields, string defaultGroup)
    {
        List<(string GroupName, List<CultureField> Fields)> ordered = [];
        Dictionary<string, List<CultureField>> lookup = new(StringComparer.OrdinalIgnoreCase);

        foreach (CultureField field in fields)
        {
            string key = string.IsNullOrWhiteSpace(field.Group) ? defaultGroup : field.Group.Trim();
            if (!lookup.TryGetValue(key, out List<CultureField>? bucket))
            {
                bucket = [];
                lookup[key] = bucket;
                ordered.Add((key, bucket));
            }
            bucket.Add(field);
        }

        return ordered;
    }

    /// <summary>Returns unified preformatted text for a <see cref="CultureSection"/>.</summary>
    /// <param name="section">Live metadata section.</param>
    /// <returns>Joined text block.</returns>
    static string ResolveSectionText(CultureSection section)
        => !string.IsNullOrEmpty(section.Content) ? section.Content : string.Join('\n', section.Lines);

    /// <summary>Returns ordered lines for a list or lyrics <see cref="CultureSection"/>.</summary>
    /// <param name="section">Live metadata section.</param>
    /// <returns>Ordered list of text lines.</returns>
    static IReadOnlyList<string> ResolveSectionLines(CultureSection section)
    {
        if (section.Lines.Count > 0)
            return section.Lines;
        if (string.IsNullOrWhiteSpace(section.Content))
            return [];
        return section.Content.Split('\n');
    }

    /// <summary>Finds the latest timeline marker whose timestamp is at or before <paramref name="position"/>.</summary>
    /// <param name="markers">Ordered timeline section markers.</param>
    /// <param name="position">Current playback position.</param>
    /// <returns>Zero-based index of the active marker, or -1 if none has started yet.</returns>
    static int FindActiveMarkerIndex(IReadOnlyList<TrackSectionMarker> markers, TimeSpan position)
    {
        int active = -1;
        for (int i = 0; i < markers.Count; i++)
        {
            if (markers[i].Time <= position)
                active = i;
        }
        return active;
    }

    /// <summary>Finds the currently active synchronized lyric fragment index for <paramref name="position"/>.</summary>
    /// <param name="lyrics">Ordered synchronized lyric entries.</param>
    /// <param name="position">Current playback position.</param>
    /// <returns>Zero-based index of the active lyric fragment, or -1 if none has started yet.</returns>
    static int FindActiveLyricFragmentIndex(IReadOnlyList<SyncedLyricLine> lyrics, TimeSpan position)
    {
        int active = -1;
        for (int i = 0; i < lyrics.Count; i++)
        {
            if (lyrics[i].Time <= position)
                active = i;
            else
                break;
        }
        return active;
    }

    /// <summary>Groups syllable or line-level synchronized lyric entries into display lines and paragraphs.</summary>
    /// <param name="lyrics">Ordered synchronized lyric entries.</param>
    /// <returns>Grouped visual lyric lines.</returns>
    static List<LyricVisualLine> BuildLyricVisualLines(IReadOnlyList<SyncedLyricLine> lyrics)
    {
        List<LyricVisualLine> lines = [];
        LyricVisualLine? current = null;

        for (int i = 0; i < lyrics.Count; i++)
        {
            SyncedLyricLine entry = lyrics[i];
            bool startNew = current is null || entry.IsNewLine || entry.IsParagraph;
            if (startNew)
            {
                current = new LyricVisualLine(entry.Time, entry.IsParagraph && lines.Count > 0, []);
                lines.Add(current);
            }
            current!.Fragments.Add((i, entry));
        }

        return lines;
    }

    /// <summary>Builds a concise single-line preview of the currently active synchronized lyric line.</summary>
    /// <param name="lyrics">Ordered synchronized lyric entries.</param>
    /// <param name="position">Current playback position.</param>
    /// <returns>Concatenated text of the currently active visual lyric line, or empty when inactive.</returns>
    static string GetActiveLyricPreview(IReadOnlyList<SyncedLyricLine> lyrics, TimeSpan position)
    {
        int activeIdx = FindActiveLyricFragmentIndex(lyrics, position);
        if (activeIdx < 0)
            return string.Empty;

        List<LyricVisualLine> lines = BuildLyricVisualLines(lyrics);
        foreach (LyricVisualLine line in lines)
        {
            if (activeIdx >= line.Fragments[0].GlobalIndex && activeIdx <= line.Fragments[^1].GlobalIndex)
                return string.Concat(line.Fragments.Select(static item => item.Entry.Text)).Trim();
        }
        return string.Empty;
    }

    /// <summary>Formats a timeline timestamp in invariant <c>mm:ss</c> or <c>h:mm:ss</c> notation.</summary>
    /// <param name="time">Timestamp to format.</param>
    /// <returns>Formatted timestamp string.</returns>
    static string FormatTimestamp(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
            time = TimeSpan.Zero;
        return time.TotalHours >= 1.0
            ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : time.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }

    #endregion
}
