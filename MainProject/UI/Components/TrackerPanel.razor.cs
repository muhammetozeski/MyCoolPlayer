using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.UI.Layout.Architecture;
using MyCoolPlayer.MainProject.UI.Studio;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Components;

/// <summary>
/// Self-contained tracker studio panel owning its isolated 66 ms (~15 Hz) snapshot polling loop
/// while audio plays and the stage is visible, with immediate refresh on discrete channel and module events.
/// </summary>
public partial class TrackerPanel : ThemeComponent, IAsyncDisposable
{
    const bool IsLogEnabled = true;
    const int DefaultAuditionMidiNote = 60;
    const int DefaultInterpolationTaps = 8;
    const double TempoWheelStep = 0.05;
    const double PitchWheelStep = 0.05;
    const double FactorHighlightThreshold = 0.02;
    const float ActiveChannelVuThreshold = 0.06f;

    CancellationTokenSource? _loopCts;
    Task? _loopTask;
    bool _disposed;
    DrawerTab activeDrawer = DrawerTab.Instruments;
    bool drawerCollapsed;
    bool _lastSyncedShowSamples;
    string _lastModuleSignature = string.Empty;

    TrackerRichSnapshot? RichSnapshot { get; set; }
    TrackerSnapshot? Snapshot { get; set; }
    int InterpolationTaps => AppSettings.TrackerInterpolation.Value;
    bool ShowSamples
    {
        get => StudioStageController.ShowTrackerSamples;
        set => StudioStageController.ShowTrackerSamples = value;
    }
    bool SupportsInstrumentMute => AudioEngine.SupportsInstrumentMute;
    bool SupportsAudition => AudioEngine.SupportsAudition;

    EventCallback<MouseEventArgs> OnContextMenu;
    EventCallback OnCopyTechSummary;
    EventCallback OnCopyPattern;
    EventCallback<string> OnCopyNotes;
    EventCallback<int> OnStepOrder;
    EventCallback<MouseEventArgs> OnOpenOrderPicker;
    EventCallback<int> OnJumpOrder;
    EventCallback<int> OnToggleMute;
    EventCallback<int> OnToggleSolo;
    EventCallback OnInvertMutes;
    EventCallback OnResetMutes;
    EventCallback OnCycleTempo;
    EventCallback<double> OnStepTempo;
    EventCallback OnResetTempo;
    EventCallback OnCyclePitch;
    EventCallback<double> OnStepPitch;
    EventCallback OnResetPitch;
    EventCallback<int> OnCycleInterp;
    EventCallback OnResetInterp;
    EventCallback<(int InstrumentIndex, bool Muted)> OnToggleInstrumentMute;
    EventCallback<(int InstrumentIndex, int MidiNote)> OnAuditionInstrument;

    /// <summary>Bottom collapsible drawer content selection inside <see cref="TrackerPanel"/>.</summary>
    enum DrawerTab
    {
        Instruments = 0,
        Notes = 1
    }

    int ActiveNnaVoices => RichSnapshot is { } rich ? Math.Max(0, rich.ActivePlayingVoices - rich.ChannelCount) : 0;

    protected override void OnInitialized()
    {
        OnContextMenu = EventCallback.Factory.Create<MouseEventArgs>(this, StudioContextMenus.OpenTrackerContextMenu);
        OnCopyTechSummary = EventCallback.Factory.Create(this, StudioAudioController.HandleTrackerCopyTechSummary);
        OnCopyPattern = EventCallback.Factory.Create(this, StudioAudioController.HandleTrackerCopyPattern);
        OnCopyNotes = EventCallback.Factory.Create<string>(this, StudioAudioController.CopyTrackerNotes);
        OnStepOrder = EventCallback.Factory.Create<int>(this, StudioAudioController.StepTrackerOrder);
        OnOpenOrderPicker = EventCallback.Factory.Create<MouseEventArgs>(this, StudioContextMenus.OpenTrackerOrderPickerMenu);
        OnJumpOrder = EventCallback.Factory.Create<int>(this, StudioAudioController.HandleTrackerJumpOrder);
        OnToggleMute = EventCallback.Factory.Create<int>(this, StudioAudioController.ToggleTrackerChannelMute);
        OnToggleSolo = EventCallback.Factory.Create<int>(this, StudioAudioController.SoloTrackerChannel);
        OnInvertMutes = EventCallback.Factory.Create(this, StudioAudioController.InvertTrackerChannelMutes);
        OnResetMutes = EventCallback.Factory.Create(this, StudioAudioController.UnmuteAllTrackerChannels);
        OnCycleTempo = EventCallback.Factory.Create(this, StudioAudioController.CycleTrackerTempo);
        OnStepTempo = EventCallback.Factory.Create<double>(this, StudioAudioController.HandleTrackerStepTempo);
        OnResetTempo = EventCallback.Factory.Create(this, static () => StudioAudioController.SetTrackerTempo(1.0));
        OnCyclePitch = EventCallback.Factory.Create(this, StudioAudioController.CycleTrackerPitch);
        OnStepPitch = EventCallback.Factory.Create<double>(this, StudioAudioController.HandleTrackerStepPitch);
        OnResetPitch = EventCallback.Factory.Create(this, static () => StudioAudioController.SetTrackerPitch(1.0));
        OnCycleInterp = EventCallback.Factory.Create<int>(this, StudioAudioController.HandleTrackerCycleInterp);
        OnResetInterp = EventCallback.Factory.Create(this, static () => StudioAudioController.SetTrackerInterpolation(DefaultInterpolationTaps));
        OnToggleInstrumentMute = EventCallback.Factory.Create<(int, bool)>(this, StudioAudioController.HandleTrackerToggleInstrumentMute);
        OnAuditionInstrument = EventCallback.Factory.Create<(int, int)>(this, StudioAudioController.HandleTrackerAuditionInstrument);

        RefreshSnapshotsAndDrawer();

        AudioEngine.TrackStarted += HandleTrackStarted;
        AudioEngine.StateChanged += HandleDiscreteRefresh;
        MainEvents.TrackerChannelsChanged += HandleDiscreteRefresh;
        MainEvents.SettingsChanged += HandleDiscreteRefresh;
        StudioStageController.StageStateChanged += HandleDiscreteRefresh;
        LocManager.LanguageChanged += HandleDiscreteRefresh;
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
        using PeriodicTimer timer = new(TimeSpan.FromMilliseconds(66));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (_disposed) break;
                if (!AudioEngine.IsPlaying || !(WindowHostBridge.IsStageVisible?.Invoke() ?? true))
                    continue;

                TrackerSnapshot? snap = AudioEngine.GetTrackerSnapshot();
                TrackerRichSnapshot? rich = AudioEngine.GetRichTrackerSnapshot();
                if (snap is not null || rich is not null || Snapshot is not null || RichSnapshot is not null)
                {
                    Snapshot = snap;
                    RichSnapshot = rich;
                    SyncDrawerState();
                    await InvokeAsync(StateHasChanged);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when TrackerPanel closes or stage shuts down.
        }
        catch (Exception ex)
        {
            Log($"TrackerPanel realtime loop stopped: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    void HandleTrackStarted(DataModels.TrackItem _) => HandleDiscreteRefresh();

    void HandleDiscreteRefresh()
    {
        if (_disposed) return;
        _ = InvokeAsync(() =>
        {
            if (_disposed) return;
            try
            {
                RefreshSnapshotsAndDrawer();
                StateHasChanged();
            }
            catch (Exception ex)
            {
                Log($"TrackerPanel refresh failed: {ex.Message}", isRun: IsLogEnabled);
            }
        });
    }

    void RefreshSnapshotsAndDrawer()
    {
        Snapshot = AudioEngine.GetTrackerSnapshot();
        RichSnapshot = AudioEngine.GetRichTrackerSnapshot();
        SyncDrawerState();
    }

    void SyncDrawerState()
    {
        bool hasInstruments = HasInstrumentEntries();
        bool hasNotes = !string.IsNullOrWhiteSpace(ResolveEmbeddedComments());
        string signature = BuildModuleSignature();

        if (!string.Equals(_lastModuleSignature, signature, StringComparison.Ordinal))
        {
            _lastModuleSignature = signature;
            _lastSyncedShowSamples = ShowSamples;
            if (ShowSamples && hasInstruments)
                activeDrawer = DrawerTab.Instruments;
            else if (RichSnapshot is { Instruments.Count: > 0 })
                activeDrawer = DrawerTab.Instruments;
            else if (hasNotes)
                activeDrawer = DrawerTab.Notes;
            else if (hasInstruments)
                activeDrawer = DrawerTab.Instruments;
        }
        else if (_lastSyncedShowSamples != ShowSamples)
        {
            _lastSyncedShowSamples = ShowSamples;
            if (ShowSamples && hasInstruments)
            {
                activeDrawer = DrawerTab.Instruments;
                drawerCollapsed = false;
            }
            else if (!ShowSamples && hasNotes)
            {
                activeDrawer = DrawerTab.Notes;
                drawerCollapsed = false;
            }
        }

        if (activeDrawer == DrawerTab.Instruments && !hasInstruments && hasNotes)
            activeDrawer = DrawerTab.Notes;
        else if (activeDrawer == DrawerTab.Notes && !hasNotes && hasInstruments)
            activeDrawer = DrawerTab.Instruments;
    }

    /// <summary>Stops the 66 ms polling loop and unsubscribes from events on panel close.</summary>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        AudioEngine.TrackStarted -= HandleTrackStarted;
        AudioEngine.StateChanged -= HandleDiscreteRefresh;
        MainEvents.TrackerChannelsChanged -= HandleDiscreteRefresh;
        MainEvents.SettingsChanged -= HandleDiscreteRefresh;
        StudioStageController.StageStateChanged -= HandleDiscreteRefresh;
        LocManager.LanguageChanged -= HandleDiscreteRefresh;

        _loopCts?.Cancel();
        if (_loopTask is not null)
        {
            try { await _loopTask; }
            catch (Exception ex) { Log($"TrackerPanel loop join skipped: {ex.Message}", isRun: IsLogEnabled); }
        }
        _loopCts?.Dispose();
        _loopCts = null;
    }

    Task SelectDrawerTabAsync(DrawerTab tab)
    {
        if (activeDrawer == tab && !drawerCollapsed)
        {
            drawerCollapsed = true;
            return Task.CompletedTask;
        }

        activeDrawer = tab;
        drawerCollapsed = false;
        bool nextShowSamples = tab == DrawerTab.Instruments;
        _lastSyncedShowSamples = nextShowSamples;
        ShowSamples = nextShowSamples;
        return Task.CompletedTask;
    }

    void ToggleDrawerCollapsed() => drawerCollapsed = !drawerCollapsed;

    Task HandleOrderWheelAsync(WheelEventArgs e)
        => OnStepOrder.InvokeAsync(e.DeltaY < 0 ? -1 : 1);

    Task HandleTempoWheelAsync(WheelEventArgs e)
        => OnStepTempo.InvokeAsync(e.DeltaY < 0 ? TempoWheelStep : -TempoWheelStep);

    Task HandlePitchWheelAsync(WheelEventArgs e)
        => OnStepPitch.InvokeAsync(e.DeltaY < 0 ? PitchWheelStep : -PitchWheelStep);

    Task HandleInterpWheelAsync(WheelEventArgs e)
        => OnCycleInterp.InvokeAsync(e.DeltaY < 0 ? 1 : -1);

    Task HandleChannelClickAsync(MouseEventArgs e, int channelIndex)
    {
        if (e.ShiftKey)
            return OnResetMutes.InvokeAsync();
        if (e.CtrlKey)
            return OnInvertMutes.InvokeAsync();
        return OnToggleMute.InvokeAsync(channelIndex);
    }

    Task HandleChannelAuxClickAsync(MouseEventArgs e, int channelIndex)
        => e.Button == 1 ? OnToggleSolo.InvokeAsync(channelIndex) : Task.CompletedTask;

    Task HandleCopyActiveDrawerAsync()
    {
        if (activeDrawer == DrawerTab.Notes)
        {
            string notes = ResolveEmbeddedComments();
            return string.IsNullOrWhiteSpace(notes) ? Task.CompletedTask : OnCopyNotes.InvokeAsync(notes);
        }

        string instruments = BuildCopyableInstrumentText();
        return string.IsNullOrWhiteSpace(instruments) ? Task.CompletedTask : OnCopyNotes.InvokeAsync(instruments);
    }

    string BuildModuleSignature()
    {
        if (RichSnapshot is { } rich)
            return $"R|{rich.TrackerType}|{rich.SongTitle}|{rich.ChannelCount}|{rich.Instruments.Count}";
        if (Snapshot is { } snap)
            return $"L|{snap.TrackerType}|{snap.SongTitle}|{snap.ChannelCount}|{snap.SampleNames?.Length ?? 0}";
        return string.Empty;
    }

    bool HasInstrumentEntries()
        => RichSnapshot is { Instruments.Count: > 0 } || Snapshot is { SampleNames.Length: > 0 };

    string ResolveEmbeddedComments()
    {
        if (RichSnapshot is { } rich && !string.IsNullOrWhiteSpace(rich.EmbeddedComments))
            return rich.EmbeddedComments;
        if (Snapshot is { } snap && !string.IsNullOrWhiteSpace(snap.EmbeddedComments))
            return snap.EmbeddedComments;
        return string.Empty;
    }

    IReadOnlyList<TrackerInstrumentInfo> ResolveInstruments()
    {
        if (RichSnapshot is { Instruments.Count: > 0 } rich)
            return rich.Instruments;

        if (Snapshot is { SampleNames.Length: > 0 } snap)
        {
            TrackerInstrumentInfo[] legacy = new TrackerInstrumentInfo[snap.SampleNames.Length];
            for (int i = 0; i < snap.SampleNames.Length; i++)
                legacy[i] = new TrackerInstrumentInfo(i, snap.SampleNames[i], Muted: false, SampleCount: 1);
            return legacy;
        }

        return [];
    }

    string BuildCopyableInstrumentText()
    {
        IReadOnlyList<TrackerInstrumentInfo> items = ResolveInstruments();
        if (items.Count == 0)
            return string.Empty;

        StringBuilder sb = new(items.Count * 28);
        for (int i = 0; i < items.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append((items[i].Index + 1).ToString("D2", CultureInfo.InvariantCulture));
            sb.Append(' ');
            sb.Append(items[i].Name);
        }
        return sb.ToString();
    }

    static string FormatInterpolation(int taps) => taps switch
    {
        1 => "RAW",
        2 => "LIN",
        _ => "SINC"
    };

    static int FormatVuPercent(float level, bool muted)
        => muted || !float.IsFinite(level) ? 0 : (int)Math.Clamp(level * 100f, 0f, 100f);

    static bool ShouldShowDualFxColumn(TrackerRichSnapshot rich)
    {
        if (rich.TrackerType.Contains("Hively", StringComparison.OrdinalIgnoreCase))
            return true;

        for (int r = 0; r < rich.VisibleRows.Count; r++)
        {
            IReadOnlyList<TrackerRichCell> cells = rich.VisibleRows[r].Cells;
            for (int c = 0; c < cells.Count; c++)
            {
                if (!string.IsNullOrEmpty(cells[c].Fx2))
                    return true;
            }
        }
        return false;
    }

    static bool ShouldShowVolumeColumn(TrackerRichSnapshot rich)
    {
        bool isAhxOrHvl = rich.TrackerType.Contains("Hively", StringComparison.OrdinalIgnoreCase)
            || rich.TrackerType.Contains("AHX", StringComparison.OrdinalIgnoreCase);
        if (!isAhxOrHvl)
            return true;

        for (int r = 0; r < rich.VisibleRows.Count; r++)
        {
            IReadOnlyList<TrackerRichCell> cells = rich.VisibleRows[r].Cells;
            for (int c = 0; c < cells.Count; c++)
            {
                if (cells[c].Highlight.HasFlag(TrackerCellHighlight.Volume) || !IsDotToken(cells[c].Volume))
                    return true;
            }
        }
        return false;
    }

    static string ResolveRowClass(int rowNumber, bool isCurrent, int rowsPerBeat, int rowsPerMeasure)
    {
        if (isCurrent)
            return $"{TrackerPanelClasses.MatrixRow} {TrackerPanelClasses.MatrixRowCurrent}";
        if (rowsPerMeasure > 0 && rowNumber % rowsPerMeasure == 0)
            return $"{TrackerPanelClasses.MatrixRow} {TrackerPanelClasses.MatrixRowMeasure}";
        if (rowsPerBeat > 0 && rowNumber % rowsPerBeat == 0)
            return $"{TrackerPanelClasses.MatrixRow} {TrackerPanelClasses.MatrixRowBeat}";
        return TrackerPanelClasses.MatrixRow;
    }

    static string ResolveCellWidthClass(bool showDualFx, bool showVolume, bool muted)
    {
        string widthClass = showDualFx
            ? TrackerPanelClasses.CellDualFx
            : (showVolume ? string.Empty : TrackerPanelClasses.CellCompact);
        string mutedClass = muted ? TrackerPanelClasses.CellMuted : string.Empty;
        return $"{TrackerPanelClasses.Cell} {widthClass} {mutedClass}".Trim();
    }

    static string ResolveHeaderChannelClass(bool showDualFx, bool showVolume, bool muted, float level)
    {
        string widthClass = showDualFx
            ? TrackerPanelClasses.CellDualFx
            : (showVolume ? string.Empty : TrackerPanelClasses.CellCompact);
        string stateClass = muted
            ? TrackerPanelClasses.MatrixHeaderChannelMuted
            : (level >= ActiveChannelVuThreshold ? TrackerPanelClasses.MatrixHeaderChannelActive : string.Empty);
        return $"{TrackerPanelClasses.MatrixHeaderChannel} {widthClass} {stateClass}".Trim();
    }

    static bool IsDotToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            return true;

        for (int i = 0; i < token.Length; i++)
        {
            char c = token[i];
            if (c != '.' && c != ' ')
                return false;
        }
        return true;
    }

    static bool IsNoteOffToken(string? note)
    {
        if (string.IsNullOrWhiteSpace(note))
            return false;

        string trimmed = note.Trim();
        return trimmed.Equals("===", StringComparison.Ordinal)
            || trimmed.Equals("^^^", StringComparison.Ordinal)
            || trimmed.Equals("~~~", StringComparison.Ordinal)
            || trimmed.Equals("OFF", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("CUT", StringComparison.OrdinalIgnoreCase);
    }

    static string ResolveNoteClass(TrackerRichCell cell)
    {
        if (IsDotToken(cell.Note))
            return TrackerPanelClasses.CellDim;
        if (IsNoteOffToken(cell.Note))
            return TrackerPanelClasses.CellNoteOff;
        return cell.Highlight.HasFlag(TrackerCellHighlight.Note) || cell.Highlight == TrackerCellHighlight.None
            ? TrackerPanelClasses.CellNote
            : TrackerPanelClasses.CellDim;
    }

    static string ResolveInstClass(TrackerRichCell cell)
        => !IsDotToken(cell.Instrument) && (cell.Highlight.HasFlag(TrackerCellHighlight.Instrument) || cell.Highlight == TrackerCellHighlight.None)
            ? TrackerPanelClasses.CellInst
            : TrackerPanelClasses.CellDim;

    static string ResolveVolClass(TrackerRichCell cell)
        => !IsDotToken(cell.Volume) && (cell.Highlight.HasFlag(TrackerCellHighlight.Volume) || cell.Highlight == TrackerCellHighlight.None)
            ? TrackerPanelClasses.CellVol
            : TrackerPanelClasses.CellDim;

    static string ResolveFxCommandClass(TrackerRichCell cell, string fxCmd)
        => !IsDotToken(fxCmd) && (cell.Highlight.HasFlag(TrackerCellHighlight.Effect) || cell.Highlight == TrackerCellHighlight.None)
            ? TrackerPanelClasses.CellFx
            : TrackerPanelClasses.CellDim;

    static string ResolveFxParamClass(TrackerRichCell cell, string fxParam)
        => !IsDotToken(fxParam) && (cell.Highlight.HasFlag(TrackerCellHighlight.Parameter) || cell.Highlight.HasFlag(TrackerCellHighlight.Effect) || cell.Highlight == TrackerCellHighlight.None)
            ? TrackerPanelClasses.CellFxParam
            : TrackerPanelClasses.CellDim;

    static string ResolveFx2Class(TrackerRichCell cell)
        => !string.IsNullOrEmpty(cell.Fx2) && !IsDotToken(cell.Fx2) && (cell.Highlight.HasFlag(TrackerCellHighlight.SecondaryEffect) || cell.Highlight == TrackerCellHighlight.None)
            ? TrackerPanelClasses.CellFx2
            : TrackerPanelClasses.CellDim;

    static (string Command, string Param) SplitEffectParts(string? effect)
    {
        if (string.IsNullOrEmpty(effect))
            return ("...", string.Empty);
        if (effect.Length == 3 && !IsDotToken(effect))
            return (effect[..1], effect[1..]);
        return (effect, string.Empty);
    }

    static (string Note, string Inst, string Fx) SplitLegacyCell(string cell)
    {
        if (string.IsNullOrWhiteSpace(cell))
            return ("...", "..", "...");

        string[] parts = cell.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string note = parts.Length > 0 ? parts[0] : "...";
        string inst = parts.Length > 1 ? parts[1] : "..";
        string fx = parts.Length > 2 ? string.Join(' ', parts.Skip(2)) : "...";
        return (note, inst, fx);
    }

    static IReadOnlyList<TrackerRowView> ResolveLegacyRows(TrackerSnapshot snap)
    {
        if (snap.VisibleRows is { Length: > 0 } rows)
            return rows;
        if (snap.ChannelCells is { Length: > 0 } cells)
            return [new TrackerRowView(snap.CurrentRow, IsCurrent: true, cells)];
        return [];
    }

    static int CountMutedInstruments(IReadOnlyList<TrackerInstrumentInfo> instruments)
    {
        int count = 0;
        for (int i = 0; i < instruments.Count; i++)
        {
            if (instruments[i].Muted)
                count++;
        }
        return count;
    }

    static string ResolveCommonHardwareHint(IReadOnlyList<TrackerInstrumentInfo> instruments)
    {
        for (int i = 0; i < instruments.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(instruments[i].HardwareHint))
                return instruments[i].HardwareHint;
        }
        return string.Empty;
    }
}
