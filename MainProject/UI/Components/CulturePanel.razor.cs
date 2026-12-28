using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Localization;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.Services.Culture;
using MyCoolPlayer.MainProject.UI.Layout.Architecture;

namespace MyCoolPlayer.MainProject.UI.Components;

/// <summary>
/// Unified Track Info, Audio Tags, Format Culture, Multi-NFO (<c>CP437</c>/<c>UTF-8</c>), and Synchronized Lyrics window component.
/// Eliminates separate Inspector and Sidecar windows while allowing direct external tab targeting via <see cref="MainEvents.CultureTabRequested"/>.
/// </summary>
public partial class CulturePanel : ThemeComponent, IDisposable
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
    bool wrapNotepadText = true;
    bool wrapNfoText = true;
    bool preferNfoCp437;
    int selectedNfoIndex;
    string nfoSearchQuery = string.Empty;
    string lyricSearchQuery = string.Empty;
    string? lastTrackFilePath;
    string? lastActiveNfoPath;

    #region Parameters

    /// <summary>Aggregated cultural encyclopedia, live metadata, compression, notepad, cover art, and sidecar bundle model.</summary>
    [Parameter] public CulturePanelViewModel? Model { get; set; }

    /// <summary>Optional compact quick-action bar rendered in the header (previous/next track, play, queue, star rating).</summary>
    [Parameter] public RenderFragment? HeaderActions { get; set; }

    /// <summary>Optional interactive track inspector cards (file path, loudness trim, notes/tags, bookmarks, playlists, GUID status) rendered in the Track &amp; Tags tab.</summary>
    [Parameter] public RenderFragment? InspectorContent { get; set; }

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

    /// <summary>Invoked on Shift+Click of a synchronized lyric line to add a named bookmark at that timestamp.</summary>
    [Parameter] public EventCallback<(double Seconds, string Label)> OnLyricBookmarkRequested { get; set; }

    /// <summary>Invoked when the user copies NFO, notepad, or lyric text to the clipboard.</summary>
    [Parameter] public EventCallback<string> OnCopyText { get; set; }

    /// <summary>Invoked when the user clicks Show in Explorer on a sidecar file.</summary>
    [Parameter] public EventCallback<string> OnRevealPath { get; set; }

    /// <summary>Invoked when the user requests opening the companion Chip &amp; Math Wave Lab panel.</summary>
    [Parameter] public EventCallback OnOpenChipLab { get; set; }

    #endregion

    #region State & Lifecycle

    /// <summary>Selectable top-level tabs inside <see cref="CulturePanel"/>.</summary>
    enum CultureTab
    {
        Overview = 0,
        Inspector = 1,
        History = 2,
        Notepad = 3,
        Nfo = 4,
        Lyrics = 5
    }

    sealed record CultureTabDescriptor(CultureTab Tab, string Label, int BadgeCount);
    sealed record LyricVisualLine(TimeSpan StartTime, bool IsParagraph, List<(int GlobalIndex, SyncedLyricLine Entry)> Fragments);
    sealed record SpotlightPreview(
        string SourceLabel,
        CultureTab TargetTab,
        IReadOnlyList<string> PreviewLines,
        int TotalNonEmptyLines,
        bool IsMonospaceArt);

    protected override void OnInitialized()
    {
        MainEvents.CultureTabRequested += HandleExternalTabRequested;
        if (MainEvents.ConsumePendingCultureTab() is { } initialTab)
            ApplyRequestedTabKey(initialTab);
    }

    protected override void OnParametersSet()
    {
        string? curPath = Model?.Track?.FilePath ?? Model?.TrackTitle;
        if (!string.Equals(lastTrackFilePath, curPath, StringComparison.OrdinalIgnoreCase))
        {
            lastTrackFilePath = curPath;
            selectedNfoIndex = 0;
        }

        IReadOnlyList<TrackSidecarDocument> curNfoDocs = Model?.SidecarBundle?.NfoAndTextDocuments ?? [];
        TrackSidecarDocument? curActiveNfo = curNfoDocs.Count > 0
            ? curNfoDocs[Math.Clamp(selectedNfoIndex, 0, curNfoDocs.Count - 1)]
            : null;
        string? activeNfoPath = curActiveNfo?.FilePath;
        if (!string.Equals(lastActiveNfoPath, activeNfoPath, StringComparison.OrdinalIgnoreCase))
        {
            lastActiveNfoPath = activeNfoPath;
            preferNfoCp437 = curActiveNfo?.IsDefaultCp437 ?? false;
        }

        if (MainEvents.ConsumePendingCultureTab() is { } pending)
            ApplyRequestedTabKey(pending);

        if (!IsTabAvailable(activeTab, Model, InspectorContent is not null))
            activeTab = CultureTab.Overview;
    }

    /// <summary>Unsubscribes from <see cref="MainEvents.CultureTabRequested"/>.</summary>
    public void Dispose()
    {
        MainEvents.CultureTabRequested -= HandleExternalTabRequested;
    }

    void HandleExternalTabRequested(string tabKey)
    {
        _ = InvokeAsync(() =>
        {
            _ = MainEvents.ConsumePendingCultureTab();
            ApplyRequestedTabKey(tabKey);
            StateHasChanged();
        });
    }

    void ApplyRequestedTabKey(string? tabKey)
    {
        if (string.IsNullOrWhiteSpace(tabKey)) return;
        CultureTab target = tabKey.Trim().ToLowerInvariant() switch
        {
            "inspector" or "tags" or "livedata" or "info" => CultureTab.Inspector,
            "history" => CultureTab.History,
            "notepad" or "notes" => CultureTab.Notepad,
            "nfo" or "diz" or "sidecar" => ResolvePreferredSidecarTab(Model),
            "lyrics" or "lrc" => CultureTab.Lyrics,
            _ => CultureTab.Overview
        };

        if (IsTabAvailable(target, Model, true))
            activeTab = target;
    }

    static CultureTab ResolvePreferredSidecarTab(CulturePanelViewModel? vm)
    {
        if (vm?.SidecarBundle is { } bundle)
        {
            if (bundle.HasNfo) return CultureTab.Nfo;
            if (bundle.HasLyrics) return CultureTab.Lyrics;
        }
        return !string.IsNullOrWhiteSpace(vm?.SidecarNfoText) ? CultureTab.Nfo : CultureTab.Inspector;
    }

    void SelectTab(CultureTab tab) => activeTab = tab;
    void SelectNfoDocument(int index)
    {
        selectedNfoIndex = index;
        IReadOnlyList<TrackSidecarDocument> docs = Model?.SidecarBundle?.NfoAndTextDocuments ?? [];
        if (docs.Count > 0)
        {
            TrackSidecarDocument doc = docs[Math.Clamp(index, 0, docs.Count - 1)];
            lastActiveNfoPath = doc.FilePath;
            preferNfoCp437 = doc.IsDefaultCp437;
        }
    }
    static bool ShouldShowSpotlight(CulturePanelViewModel vm, SpotlightPreview spotlight)
    {
        string ext = (vm.Track?.Extension ?? string.Empty).ToLowerInvariant();
        if (ext is ".mid" or ".midi" or ".rmi" or ".kar" or ".spc" or ".rsn")
        {
            // Never display bare SoundFont filenames or single-word broken "Title" stubs as Demoscene/NFO spotlights
            if (spotlight.PreviewLines.Count <= 1)
            {
                string line = spotlight.PreviewLines.Count == 1 ? spotlight.PreviewLines[0].Trim() : string.Empty;
                if (line.Length < 12 || line.Equals("Title", StringComparison.OrdinalIgnoreCase) || line.EndsWith(".sf2", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
        }
        return true;
    }

    static string LocalizeNotepadSource(string source)
    {
        if (LocManager.Current != "tr") return source;
        return source switch
        {
            "Song Message" => "Parça Mesajı",
            "Comment" => "Yorum",
            "Instruments" => "Enstrümanlar",
            "Samples" => "Örnekler",
            _ => source
        };
    }

    void ToggleNotepadWrap() => wrapNotepadText = !wrapNotepadText;
    void ToggleNfoWrap() => wrapNfoText = !wrapNfoText;
    void ToggleNfoEncoding() => preferNfoCp437 = !preferNfoCp437;

    #endregion

    #region Event Handlers

    Task HandleOpenChipLabAsync() => OnOpenChipLab.InvokeAsync();

    Task HandleLoopModeAsync(LoopPolicyConfig policy, LoopPolicyMode mode) =>
        OnLoopPolicyChanged.InvokeAsync(policy with { Mode = mode });

    Task HandlePreferEmbeddedFadeChangedAsync(LoopPolicyConfig policy, bool preferEmbeddedFade) =>
        OnLoopPolicyChanged.InvokeAsync(policy with { PreferEmbeddedFade = preferEmbeddedFade });

    Task HandleTargetLoopsInputAsync(LoopPolicyConfig policy, ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int loops))
            return Task.CompletedTask;
        return OnLoopPolicyChanged.InvokeAsync(policy with { TargetLoops = Math.Clamp(loops, MinTargetLoops, MaxTargetLoops) });
    }

    Task HandleMaxMinutesInputAsync(LoopPolicyConfig policy, ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes))
            return Task.CompletedTask;
        int clampedSeconds = Math.Clamp(minutes, MinMaxMinutes, MaxMaxMinutes) * SecondsPerMinute;
        return OnLoopPolicyChanged.InvokeAsync(policy with { MaxDurationSeconds = clampedSeconds });
    }

    Task HandleFadeSecondsInputAsync(LoopPolicyConfig policy, ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds))
            return Task.CompletedTask;
        return OnLoopPolicyChanged.InvokeAsync(policy with { FadeOutSeconds = Math.Clamp(seconds, MinFadeSeconds, MaxFadeSeconds) });
    }

    Task HandleSubsongSelectedAsync(int subsongIndex) => OnSubsongSelected.InvokeAsync(subsongIndex);

    Task HandleMarkerSeekAsync(TimeSpan targetTime) => OnMarkerSeek.InvokeAsync(targetTime);

    Task HandleLyricLineClickAsync(MouseEventArgs e, TimeSpan targetTime, string lineText)
    {
        if (e.ShiftKey && OnLyricBookmarkRequested.HasDelegate)
            return OnLyricBookmarkRequested.InvokeAsync((targetTime.TotalSeconds, lineText));
        return OnMarkerSeek.HasDelegate ? OnMarkerSeek.InvokeAsync(targetTime) : Task.CompletedTask;
    }

    #endregion

    #region Capability & View Helpers

    static IReadOnlyList<TrackSidecarDocument> ResolveNfoDocuments(CulturePanelViewModel vm) =>
        vm.SidecarBundle?.NfoAndTextDocuments ?? [];

    static TrackSidecarDocument? ResolveActiveNfoDocument(IReadOnlyList<TrackSidecarDocument> docs, int index)
    {
        if (docs.Count == 0) return null;
        return docs[Math.Clamp(index, 0, docs.Count - 1)];
    }

    static string ResolveActiveNfoText(CulturePanelViewModel vm, TrackSidecarDocument? activeDoc, bool preferCp437, string query)
    {
        string raw = activeDoc is not null
            ? activeDoc.GetText(preferCp437)
            : (vm.SidecarNfoText ?? string.Empty);

        string trimmedQuery = query.Trim();
        if (trimmedQuery.Length == 0 || string.IsNullOrEmpty(raw))
            return raw;

        return string.Join('\n', raw.Split('\n').Where(l => l.Contains(trimmedQuery, StringComparison.OrdinalIgnoreCase)));
    }

    static IReadOnlyList<SyncedLyricLine> ResolveEffectiveSyncedLyrics(CulturePanelViewModel vm)
    {
        if (vm.SidecarBundle?.LyricsDocument is { SyncedLines.Count: > 0 } lrcDoc)
        {
            List<SyncedLyricLine> converted = new(lrcDoc.SyncedLines.Count);
            foreach (LrcLine ln in lrcDoc.SyncedLines)
                converted.Add(new SyncedLyricLine(TimeSpan.FromSeconds(ln.Seconds), ln.Text, IsNewLine: true));
            return converted;
        }
        return vm.LiveMetadata?.SyncedLyrics ?? [];
    }

    static string ResolvePlainLyrics(CulturePanelViewModel vm)
    {
        if (vm.LiveMetadata?.Sections is { Count: > 0 } secs)
        {
            foreach (CultureSection sec in secs)
            {
                if (sec.Kind == CultureSectionKind.Lyrics && !string.IsNullOrWhiteSpace(sec.Content))
                    return sec.Content;
            }
        }
        return string.Empty;
    }

    static bool IsTabAvailable(CultureTab tab, CulturePanelViewModel? vm, bool hasInspectorSlot)
    {
        if (vm is null)
            return tab == CultureTab.Overview;

        return tab switch
        {
            CultureTab.Overview => true,
            CultureTab.Inspector => hasInspectorSlot || vm.Track is not null || HasLiveData(vm),
            CultureTab.History => vm.Encyclopedia is not null,
            CultureTab.Notepad => ResolveNotepad(vm) is { Lines.Count: > 0 },
            CultureTab.Nfo => (vm.SidecarBundle?.HasNfo ?? false) || !string.IsNullOrWhiteSpace(vm.SidecarNfoText),
            CultureTab.Lyrics => ResolveEffectiveSyncedLyrics(vm).Count > 0 || !string.IsNullOrWhiteSpace(ResolvePlainLyrics(vm)),
            _ => false
        };
    }

    static List<CultureTabDescriptor> BuildVisibleTabs(
        CulturePanelViewModel vm,
        DemosceneNotepadData? notepad,
        IReadOnlyList<TrackSidecarDocument> nfoDocs,
        IReadOnlyList<SyncedLyricLine> syncedLyrics,
        string plainLyrics,
        bool hasInspectorSlot)
    {
        List<CultureTabDescriptor> tabs =
        [
            new(CultureTab.Overview, Strings.CultureTabOverview, 0)
        ];

        int liveCount = (vm.LiveMetadata?.Fields.Count ?? 0) + (vm.LiveMetadata?.Sections.Count ?? 0);
        if (hasInspectorSlot || vm.Track is not null || liveCount > 0)
            tabs.Add(new(CultureTab.Inspector, Strings.CultureTabInspector, liveCount));

        if (vm.Encyclopedia is not null)
            tabs.Add(new(CultureTab.History, Strings.CultureTabHistory, 0));

        if (notepad is { Lines.Count: > 0 })
            tabs.Add(new(CultureTab.Notepad, Strings.CultureTabNotepad, notepad.Lines.Count));

        if (nfoDocs.Count > 0 || !string.IsNullOrWhiteSpace(vm.SidecarNfoText))
            tabs.Add(new(CultureTab.Nfo, Strings.CultureTabNfo, nfoDocs.Count > 1 ? nfoDocs.Count : 0));

        if (syncedLyrics.Count > 0 || !string.IsNullOrWhiteSpace(plainLyrics))
            tabs.Add(new(CultureTab.Lyrics, Strings.CultureTabLyrics, syncedLyrics.Count));

        return tabs;
    }

    static string LocalizeGroupHeading(string groupKey) => groupKey.ToLowerInvariant() switch
    {
        "tags" => Strings.TrackInfoTagsSection,
        "stream" => Strings.TrackInfoFileSection,
        _ => groupKey
    };

    static bool HasLiveData(CulturePanelViewModel? vm) =>
        vm?.LiveMetadata is { } live && (live.Fields.Count > 0 || live.Sections.Count > 0 || live.Warnings.Count > 0);

    static bool HasHistoryLore(FormatCultureEntry? enc) =>
        enc is not null
        && (!string.IsNullOrWhiteSpace(enc.HistoryStory)
            || enc.FestivalStories.Count > 0
            || enc.TechnicalQuirks.Count > 0
            || enc.WhatToListenFor.Count > 0);

    static bool ShouldShowCompressionMiracle(CompressionMiracleSummary? compression) =>
        compression is not null
        && double.IsFinite(compression.Ratio)
        && compression.Ratio >= SignificantCompressionRatio;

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

    static int ClampMaxMinutes(int maxDurationSeconds) =>
        Math.Clamp((int)Math.Round(maxDurationSeconds / (double)SecondsPerMinute), MinMaxMinutes, MaxMaxMinutes);

    static string ResolveLoopBadgeClass(bool naturallyLoops, bool isFadingOut)
    {
        if (isFadingOut)
            return $"{CulturePanelClasses.StatusBadge} {CulturePanelClasses.StatusBadgeFading}";
        if (!naturallyLoops)
            return $"{CulturePanelClasses.StatusBadge} {CulturePanelClasses.StatusBadgeNatural}";
        return CulturePanelClasses.StatusBadge;
    }

    static double ComputeEncodedBarPercent(long originalBytes, long estimatedPcmBytes, double ratio)
    {
        if (ratio >= 1.0 && double.IsFinite(ratio))
            return Math.Clamp(100.0 / ratio, 2.0, 100.0);
        if (originalBytes > 0 && estimatedPcmBytes > 0)
            return Math.Clamp((originalBytes * 100.0) / estimatedPcmBytes, 2.0, 100.0);
        return 10.0;
    }

    static string ResolveLoopBadgeText(string? loopStatusBadge, bool naturallyLoops, bool isFadingOut)
    {
        if (isFadingOut)
            return Strings.LoopFadingBadge;
        if (!string.IsNullOrWhiteSpace(loopStatusBadge))
            return loopStatusBadge;
        return naturallyLoops ? Strings.LoopModeInfinite : Strings.LoopNaturalEndBadge;
    }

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

    static string ResolveSectionText(CultureSection section)
        => !string.IsNullOrEmpty(section.Content) ? section.Content : string.Join('\n', section.Lines);

    static IReadOnlyList<string> ResolveSectionLines(CultureSection section)
    {
        if (section.Lines.Count > 0)
            return section.Lines;
        if (string.IsNullOrWhiteSpace(section.Content))
            return [];
        return section.Content.Split('\n');
    }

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
