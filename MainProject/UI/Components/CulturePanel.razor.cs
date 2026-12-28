using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Localization;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.Services.Culture;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.UI.Layout.Architecture;
using MyCoolPlayer.MainProject.UI.Studio;

namespace MyCoolPlayer.MainProject.UI.Components;

/// <summary>
/// Unified Track Info, Audio Tags, Format Culture, Multi-NFO (<c>CP437</c>/<c>UTF-8</c>), and Synchronized Lyrics panel
/// owning its own model caching and a lightweight 180 ms tick active only while lyrics or looping formats are playing.
/// </summary>
public partial class CulturePanel : ThemeComponent, IAsyncDisposable
{
    const bool IsLogEnabled = true;
    const int MinTargetLoops = 1;
    const int MaxTargetLoops = 16;
    const int MinMaxMinutes = 1;
    const int MaxMaxMinutes = 30;
    const int MinFadeSeconds = 1;
    const int MaxFadeSeconds = 15;
    const int SecondsPerMinute = 60;
    const double SignificantCompressionRatio = 1.05;
    const int MaxSpotlightLines = 4;

    CancellationTokenSource? _loopCts;
    Task? _loopTask;
    bool _disposed;
    CultureTab activeTab = CultureTab.Overview;
    bool wrapNotepadText = true;
    bool wrapNfoText = true;
    bool preferNfoCp437;
    int selectedNfoIndex;
    string nfoSearchQuery = string.Empty;
    string lyricSearchQuery = string.Empty;
    string? lastTrackFilePath;
    string? lastActiveNfoPath;

    CulturePanelViewModel? Model { get; set; }
    LoopPolicyConfig? LoopPolicy { get; set; }
    AudioEngine.LoopPolicyStateSnapshot? _loopState;
    string? LoopStatusBadge => _loopState?.LoopStatusBadge;
    bool NaturallyLoops => _loopState?.NaturallyLoops ?? false;
    bool IsFadingOut => _loopState?.IsFadingOut ?? false;
    TimeSpan CurrentPosition { get; set; }
    int ActiveSubsongIndex => AudioEngine.CurrentSubsong;

    EventCallback OnOpenChipLab;
    EventCallback OnMarkerSeek;
    EventCallback OnLyricBookmarkRequested;
    EventCallback<string> OnCopyText;
    EventCallback<string> OnRevealPath;

    /// <summary>Optional compact quick-action bar rendered in the header.</summary>
    [Parameter] public RenderFragment? HeaderActions { get; set; }

    /// <summary>Optional interactive track inspector cards rendered inside the Track &amp; Tags tab.</summary>
    [Parameter] public RenderFragment? InspectorContent { get; set; }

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
        OnOpenChipLab = EventCallback.Factory.Create(this, static () => StudioStageController.OpenPanel(LayoutService.PanelChipLab));
        OnMarkerSeek = EventCallback.Factory.Create(this, static () => { });
        OnLyricBookmarkRequested = EventCallback.Factory.Create(this, static () => { });
        OnCopyText = EventCallback.Factory.Create<string>(this, static txt =>
        {
            WindowHostBridge.CopyTextToClipboard?.Invoke(txt);
            StudioStageController.ShowToast(Strings.ToastCopiedToClipboard);
        });
        OnRevealPath = EventCallback.Factory.Create<string>(this, static p => WindowHostBridge.OpenInExplorer?.Invoke(p));

        RefreshCultureModel(forceRebuild: true);

        MainEvents.CultureTabRequested += HandleExternalTabRequested;
        MainEvents.TrackMetadataUpdated += HandleTrackPathUpdated;
        MainEvents.TrackMediaEnriched += HandleTrackPathUpdated;
        MainEvents.OnDataChanged += HandleAppEvent;
        AudioEngine.TrackStarted += HandleTrackStarted;
        AudioEngine.StateChanged += HandleDiscreteStateChanged;
        StudioStageController.InspectedTrackChanged += HandleInspectedTrackChanged;
        DialogWindowState.StateChanged += HandleDiscreteStateChanged;
        LocManager.LanguageChanged += HandleLanguageChanged;

        if (MainEvents.ConsumePendingCultureTab() is { } initialTab)
            ApplyRequestedTabKey(initialTab);
    }

    protected override Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && !_disposed)
        {
            _loopCts = new CancellationTokenSource();
            _loopTask = RunRealtimeLoopAsync(_loopCts.Token);
        }
        return Task.CompletedTask;
    }

    async Task RunRealtimeLoopAsync(CancellationToken ct)
    {
        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(180));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (_disposed) break;
                if (!AudioEngine.IsPlaying || !(WindowHostBridge.IsStageVisible?.Invoke() ?? true))
                    continue;

                bool needsLyricsOrLoop = (Model?.HasLyrics == true) || NaturallyLoops;
                if (!needsLyricsOrLoop)
                    continue;

                CurrentPosition = AudioEngine.Position;
                _loopState = AudioEngine.GetLoopPolicyState();
                await InvokeAsync(StateHasChanged);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when CulturePanel closes or stage shuts down.
        }
        catch (Exception ex)
        {
            Log($"CulturePanel realtime loop stopped: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    void RefreshCultureModel(bool forceRebuild)
    {
        LoopPolicy = AudioEngine.BuildLoopPolicyFromSettings();
        _loopState = AudioEngine.GetLoopPolicyState();
        CurrentPosition = AudioEngine.Position;
        Model = StudioAudioController.GetOrBuildCultureModel(forceRebuild);
        SyncActiveDocumentAndTab();
    }

    void SyncActiveDocumentAndTab()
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

    protected override void OnParametersSet()
    {
        SyncActiveDocumentAndTab();
    }

    void HandleTrackStarted(DataModels.TrackItem _) => SafeRefresh(forceRebuild: true);
    void HandleTrackPathUpdated(string _) => SafeRefresh(forceRebuild: true);
    void HandleInspectedTrackChanged() => SafeRefresh(forceRebuild: true);
    void HandleLanguageChanged() => SafeRefresh(forceRebuild: true);
    void HandleDiscreteStateChanged() => SafeRefresh(forceRebuild: false);

    void HandleAppEvent(string name, object? _)
    {
        if (name == "OnAppStateSynced")
            SafeRefresh(forceRebuild: false);
    }

    void SafeRefresh(bool forceRebuild)
    {
        if (_disposed) return;
        _ = InvokeAsync(() =>
        {
            if (_disposed) return;
            try
            {
                RefreshCultureModel(forceRebuild);
                StateHasChanged();
            }
            catch (Exception ex)
            {
                Log($"CulturePanel refresh failed: {ex.Message}", isRun: IsLogEnabled);
            }
        });
    }

    /// <summary>Stops the 180 ms tick loop and detaches event subscriptions on unmount.</summary>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        MainEvents.CultureTabRequested -= HandleExternalTabRequested;
        MainEvents.TrackMetadataUpdated -= HandleTrackPathUpdated;
        MainEvents.TrackMediaEnriched -= HandleTrackPathUpdated;
        MainEvents.OnDataChanged -= HandleAppEvent;
        AudioEngine.TrackStarted -= HandleTrackStarted;
        AudioEngine.StateChanged -= HandleDiscreteStateChanged;
        StudioStageController.InspectedTrackChanged -= HandleInspectedTrackChanged;
        DialogWindowState.StateChanged -= HandleDiscreteStateChanged;
        LocManager.LanguageChanged -= HandleLanguageChanged;

        _loopCts?.Cancel();
        if (_loopTask is not null)
        {
            try { await _loopTask; }
            catch (Exception ex) { Log($"CulturePanel loop join skipped: {ex.Message}", isRun: IsLogEnabled); }
        }
        _loopCts?.Dispose();
        _loopCts = null;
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
            if (spotlight.PreviewLines.Count <= 1)
            {
                string line = spotlight.PreviewLines.Count == 1 ? spotlight.PreviewLines[0].Trim() : string.Empty;
                if (line.Length < 12 || line.Equals("Title", StringComparison.OrdinalIgnoreCase) || line.EndsWith(".sf2", StringComparison.OrdinalIgnoreCase))
                    return false;
            }
        }
        return true;
    }

    static string LocalizeNotepadSource(string source) => source switch
    {
        "Song Message" => Strings.NotepadSourceSongMessage,
        "Comment" => Strings.NotepadSourceComment,
        "Instruments" => Strings.NotepadSourceInstruments,
        "Samples" => Strings.NotepadSourceSamples,
        _ => source
    };

    void ToggleNotepadWrap() => wrapNotepadText = !wrapNotepadText;
    void ToggleNfoWrap() => wrapNfoText = !wrapNfoText;
    void ToggleNfoEncoding() => preferNfoCp437 = !preferNfoCp437;

    Task HandleOpenChipLabAsync() => OnOpenChipLab.InvokeAsync();

    Task HandleLoopModeAsync(LoopPolicyConfig policy, LoopPolicyMode mode)
    {
        StudioAudioController.HandleLoopPolicyChanged(policy with { Mode = mode });
        RefreshCultureModel(forceRebuild: false);
        return Task.CompletedTask;
    }

    Task HandlePreferEmbeddedFadeChangedAsync(LoopPolicyConfig policy, bool preferEmbeddedFade)
    {
        StudioAudioController.HandleLoopPolicyChanged(policy with { PreferEmbeddedFade = preferEmbeddedFade });
        RefreshCultureModel(forceRebuild: false);
        return Task.CompletedTask;
    }

    Task HandleTargetLoopsInputAsync(LoopPolicyConfig policy, ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int loops))
            return Task.CompletedTask;
        StudioAudioController.HandleLoopPolicyChanged(policy with { TargetLoops = Math.Clamp(loops, MinTargetLoops, MaxTargetLoops) });
        RefreshCultureModel(forceRebuild: false);
        return Task.CompletedTask;
    }

    Task HandleMaxMinutesInputAsync(LoopPolicyConfig policy, ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int minutes))
            return Task.CompletedTask;
        StudioAudioController.HandleLoopPolicyChanged(policy with { MaxDurationSeconds = Math.Clamp(minutes, MinMaxMinutes, MaxMaxMinutes) * SecondsPerMinute });
        RefreshCultureModel(forceRebuild: false);
        return Task.CompletedTask;
    }

    Task HandleFadeSecondsInputAsync(LoopPolicyConfig policy, ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int seconds))
            return Task.CompletedTask;
        StudioAudioController.HandleLoopPolicyChanged(policy with { FadeOutSeconds = Math.Clamp(seconds, MinFadeSeconds, MaxFadeSeconds) });
        RefreshCultureModel(forceRebuild: false);
        return Task.CompletedTask;
    }

    Task HandleSubsongSelectedAsync(int subsongIndex)
    {
        StudioAudioController.HandleCultureSubsongSelected(subsongIndex);
        RefreshCultureModel(forceRebuild: true);
        return Task.CompletedTask;
    }

    Task HandleMarkerSeekAsync(TimeSpan targetTime)
    {
        StudioAudioController.HandleCultureMarkerSeek(targetTime);
        CurrentPosition = AudioEngine.Position;
        return Task.CompletedTask;
    }

    Task HandleLyricLineClickAsync(MouseEventArgs e, TimeSpan targetTime, string lineText)
    {
        if (e.ShiftKey)
        {
            StudioAudioController.HandleCultureLyricBookmark((targetTime.TotalSeconds, lineText));
            return Task.CompletedTask;
        }
        return HandleMarkerSeekAsync(targetTime);
    }

    static IReadOnlyList<TrackSidecarDocument> ResolveNfoDocuments(CulturePanelViewModel vm) =>
        vm.SidecarBundle?.NfoAndTextDocuments ?? [];

    static TrackSidecarDocument? ResolveActiveNfoDocument(IReadOnlyList<TrackSidecarDocument> docs, int index) =>
        docs.Count == 0 ? null : docs[Math.Clamp(index, 0, docs.Count - 1)];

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
        List<CultureTabDescriptor> tabs = [new(CultureTab.Overview, Strings.CultureTabOverview, 0)];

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
        if (enc is null) return string.Empty;
        string creator = enc.Creator.Trim();
        string hardware = enc.TargetHardware.Trim();
        if (creator.Length > 0 && hardware.Length > 0) return $"{creator} · {hardware}";
        return creator.Length > 0 ? creator : hardware;
    }

    static DemosceneNotepadData? ResolveNotepad(CulturePanelViewModel? vm)
    {
        if (vm is null) return null;
        if (vm.Notepad is { Lines.Count: > 0 }) return vm.Notepad;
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
                string source = !string.IsNullOrWhiteSpace(notepad.SourceLabel) ? notepad.SourceLabel : Strings.CultureTabNotepad;
                return new SpotlightPreview(source, CultureTab.Notepad, preview, totalNonEmpty, notepad.HasAsciiArt);
            }
        }

        if (!string.IsNullOrWhiteSpace(sidecarNfoText))
        {
            string normalized = sidecarNfoText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            (List<string> preview, int totalNonEmpty) = TakeFirstNonEmptyLines(normalized.Split('\n'), MaxSpotlightLines);
            if (preview.Count > 0)
            {
                string source = !string.IsNullOrWhiteSpace(sidecarNfoName) ? sidecarNfoName : Strings.CultureTabNfo;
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
            if (string.IsNullOrWhiteSpace(line)) continue;
            totalNonEmpty++;
            if (preview.Count < maxLines) preview.Add(line.TrimEnd());
        }
        return (preview, totalNonEmpty);
    }

    static int ClampMaxMinutes(int maxDurationSeconds) =>
        Math.Clamp((int)Math.Round(maxDurationSeconds / (double)SecondsPerMinute), MinMaxMinutes, MaxMaxMinutes);

    static string ResolveLoopBadgeClass(bool naturallyLoops, bool isFadingOut)
    {
        if (isFadingOut) return $"{CulturePanelClasses.StatusBadge} {CulturePanelClasses.StatusBadgeFading}";
        if (!naturallyLoops) return $"{CulturePanelClasses.StatusBadge} {CulturePanelClasses.StatusBadgeNatural}";
        return CulturePanelClasses.StatusBadge;
    }

    static double ComputeEncodedBarPercent(long originalBytes, long estimatedPcmBytes, double ratio)
    {
        if (ratio >= 1.0 && double.IsFinite(ratio)) return Math.Clamp(100.0 / ratio, 2.0, 100.0);
        if (originalBytes > 0 && estimatedPcmBytes > 0) return Math.Clamp((originalBytes * 100.0) / estimatedPcmBytes, 2.0, 100.0);
        return 10.0;
    }

    static string ResolveLoopBadgeText(string? loopStatusBadge, bool naturallyLoops, bool isFadingOut)
    {
        if (isFadingOut) return Strings.LoopFadingBadge;
        if (!string.IsNullOrWhiteSpace(loopStatusBadge)) return loopStatusBadge;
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
        if (section.Lines.Count > 0) return section.Lines;
        return string.IsNullOrWhiteSpace(section.Content) ? [] : section.Content.Split('\n');
    }

    static int FindActiveMarkerIndex(IReadOnlyList<TrackSectionMarker> markers, TimeSpan position)
    {
        int active = -1;
        for (int i = 0; i < markers.Count; i++)
        {
            if (markers[i].Time <= position) active = i;
        }
        return active;
    }

    static int FindActiveLyricFragmentIndex(IReadOnlyList<SyncedLyricLine> lyrics, TimeSpan position)
    {
        int active = -1;
        for (int i = 0; i < lyrics.Count; i++)
        {
            if (lyrics[i].Time <= position) active = i;
            else break;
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
            if (current is null || entry.IsNewLine || entry.IsParagraph)
            {
                current = new LyricVisualLine(entry.Time, entry.IsParagraph && lines.Count > 0, []);
                lines.Add(current);
            }
            current.Fragments.Add((i, entry));
        }
        return lines;
    }

    static string GetActiveLyricPreview(IReadOnlyList<SyncedLyricLine> lyrics, TimeSpan position)
    {
        int activeIdx = FindActiveLyricFragmentIndex(lyrics, position);
        if (activeIdx < 0) return string.Empty;
        foreach (LyricVisualLine line in BuildLyricVisualLines(lyrics))
        {
            if (activeIdx >= line.Fragments[0].GlobalIndex && activeIdx <= line.Fragments[^1].GlobalIndex)
                return string.Concat(line.Fragments.Select(static item => item.Entry.Text)).Trim();
        }
        return string.Empty;
    }

    static string FormatTimestamp(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        return time.TotalHours >= 1.0
            ? time.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
            : time.ToString(@"mm\:ss", CultureInfo.InvariantCulture);
    }
}
