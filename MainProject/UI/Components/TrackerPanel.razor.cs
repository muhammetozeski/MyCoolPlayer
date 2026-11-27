using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.UI.Layout.Architecture;

namespace MyCoolPlayer.MainProject.UI.Components;

/// <summary>
/// Pure parameter-driven tracker studio panel rendering uncapped channels, FT2/IT/HVL syntax-highlighted pattern rows,
/// live NNA voice counts, order/tempo/pitch/interpolation controls, and an interactive instrument audition/mute strip,
/// with graceful fallback to legacy <see cref="TrackerSnapshot"/> decoders.
/// </summary>
public partial class TrackerPanel : ThemeComponent
{
    const int DefaultAuditionMidiNote = 60;
    const int DefaultInterpolationTaps = 8;
    const double TempoWheelStep = 0.05;
    const double PitchWheelStep = 0.05;
    const double FactorHighlightThreshold = 0.02;
    const float ActiveChannelVuThreshold = 0.06f;

    DrawerTab activeDrawer = DrawerTab.Instruments;
    bool drawerCollapsed;
    bool _lastSyncedShowSamples;
    string _lastModuleSignature = string.Empty;

    #region Parameters

    /// <summary>Rich uncapped tracker snapshot from <see cref="ITrackerStream"/>, when supported by the active decoder.</summary>
    [Parameter] public TrackerRichSnapshot? RichSnapshot { get; set; }

    /// <summary>Legacy fallback tracker snapshot used when <see cref="RichSnapshot"/> is unavailable (for example AdPlug OPL trackers).</summary>
    [Parameter] public TrackerSnapshot? Snapshot { get; set; }

    /// <summary>Active OpenMPT interpolation tap count (1=RAW, 2=LIN, 8=SINC).</summary>
    [Parameter] public int InterpolationTaps { get; set; } = DefaultInterpolationTaps;

    /// <summary>External sample-view toggle synchronized with the tracker context menu.</summary>
    [Parameter] public bool ShowSamples { get; set; }

    /// <summary>Invoked when the user switches between instruments/samples and embedded message views.</summary>
    [Parameter] public EventCallback<bool> ShowSamplesChanged { get; set; }

    /// <summary>True when the active decoder supports muting individual instruments or samples.</summary>
    [Parameter] public bool SupportsInstrumentMute { get; set; }

    /// <summary>True when the active decoder supports triggering live audition notes on instruments.</summary>
    [Parameter] public bool SupportsAudition { get; set; }

    /// <summary>Invoked when the user opens the tracker context menu.</summary>
    [Parameter] public EventCallback<MouseEventArgs> OnContextMenu { get; set; }

    /// <summary>Invoked when the user clicks the tracker format title to copy its technical summary.</summary>
    [Parameter] public EventCallback OnCopyTechSummary { get; set; }

    /// <summary>Invoked when the user double-clicks the pattern matrix to copy visible rows as ASCII.</summary>
    [Parameter] public EventCallback OnCopyPattern { get; set; }

    /// <summary>Invoked when the user copies embedded comments or instrument/sample names.</summary>
    [Parameter] public EventCallback<string> OnCopyNotes { get; set; }

    /// <summary>Invoked to step the current sequence order by a signed delta (-1 or +1).</summary>
    [Parameter] public EventCallback<int> OnStepOrder { get; set; }

    /// <summary>Invoked when the user clicks the order indicator to open the order jump menu.</summary>
    [Parameter] public EventCallback<MouseEventArgs> OnOpenOrderPicker { get; set; }

    /// <summary>Invoked to jump directly to a zero-based sequence order (for example right-click reset to ORD 00).</summary>
    [Parameter] public EventCallback<int> OnJumpOrder { get; set; }

    /// <summary>Invoked when the user toggles mute on a zero-based tracker channel.</summary>
    [Parameter] public EventCallback<int> OnToggleMute { get; set; }

    /// <summary>Invoked when the user toggles solo isolation on a zero-based tracker channel.</summary>
    [Parameter] public EventCallback<int> OnToggleSolo { get; set; }

    /// <summary>Invoked when the user inverts mute states across all channels.</summary>
    [Parameter] public EventCallback OnInvertMutes { get; set; }

    /// <summary>Invoked when the user unmutes all channels.</summary>
    [Parameter] public EventCallback OnResetMutes { get; set; }

    /// <summary>Invoked when the user clicks the tempo pill to cycle presets.</summary>
    [Parameter] public EventCallback OnCycleTempo { get; set; }

    /// <summary>Invoked when the user scrolls the tempo pill by a signed multiplier delta.</summary>
    [Parameter] public EventCallback<double> OnStepTempo { get; set; }

    /// <summary>Invoked when the user right-clicks the tempo pill to reset to 1.0x.</summary>
    [Parameter] public EventCallback OnResetTempo { get; set; }

    /// <summary>Invoked when the user clicks the pitch pill to cycle presets.</summary>
    [Parameter] public EventCallback OnCyclePitch { get; set; }

    /// <summary>Invoked when the user scrolls the pitch pill by a signed multiplier delta.</summary>
    [Parameter] public EventCallback<double> OnStepPitch { get; set; }

    /// <summary>Invoked when the user right-clicks the pitch pill to reset to 1.0x.</summary>
    [Parameter] public EventCallback OnResetPitch { get; set; }

    /// <summary>Invoked when the user clicks or scrolls the interpolation filter pill (+1 or -1).</summary>
    [Parameter] public EventCallback<int> OnCycleInterp { get; set; }

    /// <summary>Invoked when the user right-clicks the interpolation pill to reset to SINC.</summary>
    [Parameter] public EventCallback OnResetInterp { get; set; }

    /// <summary>Invoked when the user toggles mute on a tracker instrument or sample.</summary>
    [Parameter] public EventCallback<(int InstrumentIndex, bool Muted)> OnToggleInstrumentMute { get; set; }

    /// <summary>Invoked when the user clicks the live audition trigger on a tracker instrument or sample.</summary>
    [Parameter] public EventCallback<(int InstrumentIndex, int MidiNote)> OnAuditionInstrument { get; set; }

    #endregion

    #region State & Lifecycle

    /// <summary>Bottom collapsible drawer content selection inside <see cref="TrackerPanel"/>.</summary>
    enum DrawerTab
    {
        Instruments = 0,
        Notes = 1
    }

    /// <summary>Computed count of active New Note Action (NNA) overflow voices beyond the module's pattern channel count.</summary>
    int ActiveNnaVoices => RichSnapshot is { } rich ? Math.Max(0, rich.ActivePlayingVoices - rich.ChannelCount) : 0;

    /// <summary>Synchronizes the bottom drawer tab when the active module changes or the context menu toggles sample view.</summary>
    protected override void OnParametersSet()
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

    /// <summary>Activates a bottom drawer tab or toggles collapse when clicking the already active tab.</summary>
    /// <param name="tab">Target drawer tab.</param>
    /// <returns>A task representing the asynchronous state notification.</returns>
    async Task SelectDrawerTabAsync(DrawerTab tab)
    {
        if (activeDrawer == tab && !drawerCollapsed)
        {
            drawerCollapsed = true;
            return;
        }

        activeDrawer = tab;
        drawerCollapsed = false;
        bool nextShowSamples = tab == DrawerTab.Instruments;
        _lastSyncedShowSamples = nextShowSamples;
        if (ShowSamples != nextShowSamples && ShowSamplesChanged.HasDelegate)
            await ShowSamplesChanged.InvokeAsync(nextShowSamples);
    }

    /// <summary>Toggles collapse state of the bottom instrument/message drawer.</summary>
    void ToggleDrawerCollapsed() => drawerCollapsed = !drawerCollapsed;

    #endregion

    #region Event Handlers

    /// <summary>Forwards wheel scrolling over the order indicator as an order step delta.</summary>
    /// <param name="e">Mouse wheel event arguments.</param>
    /// <returns>A task representing the callback invocation.</returns>
    Task HandleOrderWheelAsync(WheelEventArgs e)
        => OnStepOrder.InvokeAsync(e.DeltaY < 0 ? -1 : 1);

    /// <summary>Forwards wheel scrolling over the tempo pill as a +/-0.05x delta.</summary>
    /// <param name="e">Mouse wheel event arguments.</param>
    /// <returns>A task representing the callback invocation.</returns>
    Task HandleTempoWheelAsync(WheelEventArgs e)
        => OnStepTempo.InvokeAsync(e.DeltaY < 0 ? TempoWheelStep : -TempoWheelStep);

    /// <summary>Forwards wheel scrolling over the pitch pill as a +/-0.05x delta.</summary>
    /// <param name="e">Mouse wheel event arguments.</param>
    /// <returns>A task representing the callback invocation.</returns>
    Task HandlePitchWheelAsync(WheelEventArgs e)
        => OnStepPitch.InvokeAsync(e.DeltaY < 0 ? PitchWheelStep : -PitchWheelStep);

    /// <summary>Forwards wheel scrolling over the interpolation pill as a signed cycle direction.</summary>
    /// <param name="e">Mouse wheel event arguments.</param>
    /// <returns>A task representing the callback invocation.</returns>
    Task HandleInterpWheelAsync(WheelEventArgs e)
        => OnCycleInterp.InvokeAsync(e.DeltaY < 0 ? 1 : -1);

    /// <summary>Dispatches left-click, Shift+click (unmute all), and Ctrl+click (invert mutes) on a channel VU or header cell.</summary>
    /// <param name="e">Pointer click arguments.</param>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <returns>A task representing the callback invocation.</returns>
    Task HandleChannelClickAsync(MouseEventArgs e, int channelIndex)
    {
        if (e.ShiftKey)
            return OnResetMutes.InvokeAsync();
        if (e.CtrlKey)
            return OnInvertMutes.InvokeAsync();
        return OnToggleMute.InvokeAsync(channelIndex);
    }

    /// <summary>Toggles solo isolation when the user middle-clicks a channel VU or header cell.</summary>
    /// <param name="e">Mouse button arguments.</param>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <returns>A task representing the callback invocation.</returns>
    Task HandleChannelAuxClickAsync(MouseEventArgs e, int channelIndex)
        => e.Button == 1 ? OnToggleSolo.InvokeAsync(channelIndex) : Task.CompletedTask;

    /// <summary>Copies the currently visible bottom drawer content (instrument list or embedded comments).</summary>
    /// <returns>A task representing the callback invocation.</returns>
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

    #endregion

    #region Formatting & Snapshot Helpers

    /// <summary>Builds a stable key identifying the loaded tracker module without changing per row.</summary>
    /// <returns>Composite signature string for change detection.</returns>
    string BuildModuleSignature()
    {
        if (RichSnapshot is { } rich)
            return $"R|{rich.TrackerType}|{rich.SongTitle}|{rich.ChannelCount}|{rich.Instruments.Count}";
        if (Snapshot is { } snap)
            return $"L|{snap.TrackerType}|{snap.SongTitle}|{snap.ChannelCount}|{snap.SampleNames?.Length ?? 0}";
        return string.Empty;
    }

    /// <summary>Returns true when either the rich snapshot or legacy snapshot exposes instruments or sample names.</summary>
    /// <returns>True when at least one instrument or sample entry exists.</returns>
    bool HasInstrumentEntries()
        => RichSnapshot is { Instruments.Count: > 0 } || Snapshot is { SampleNames.Length: > 0 };

    /// <summary>Resolves embedded module comments from the active rich or legacy snapshot.</summary>
    /// <returns>Embedded comments text or empty string.</returns>
    string ResolveEmbeddedComments()
    {
        if (RichSnapshot is { } rich && !string.IsNullOrWhiteSpace(rich.EmbeddedComments))
            return rich.EmbeddedComments;
        if (Snapshot is { } snap && !string.IsNullOrWhiteSpace(snap.EmbeddedComments))
            return snap.EmbeddedComments;
        return string.Empty;
    }

    /// <summary>Resolves the unified instrument/sample directory from either the rich or legacy snapshot.</summary>
    /// <returns>Ordered list of instrument descriptors.</returns>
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

    /// <summary>Builds a newline-delimited instrument/sample list suitable for clipboard copy.</summary>
    /// <returns>Formatted multiline instrument list.</returns>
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

    /// <summary>Formats the OpenMPT interpolation tap count into a concise badge label.</summary>
    /// <param name="taps">Configured interpolation tap count.</param>
    /// <returns><c>RAW</c>, <c>LIN</c>, or <c>SINC</c>.</returns>
    static string FormatInterpolation(int taps) => taps switch
    {
        1 => "RAW",
        2 => "LIN",
        _ => "SINC"
    };

    /// <summary>Formats a normalized VU level as an integer CSS percentage width.</summary>
    /// <param name="level">Normalized channel level in <c>0..1</c>.</param>
    /// <param name="muted">True when the channel is muted.</param>
    /// <returns>Clamped percentage in <c>0..100</c>.</returns>
    static int FormatVuPercent(float level, bool muted)
        => muted || !float.IsFinite(level) ? 0 : (int)Math.Clamp(level * 100f, 0f, 100f);

    /// <summary>Determines whether the rich tracker matrix should display the secondary FX2 column.</summary>
    /// <param name="rich">Active rich tracker snapshot.</param>
    /// <returns>True when any visible cell carries <c>Fx2</c> or the format is HivelyTracker.</returns>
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

    /// <summary>Determines whether the rich tracker matrix should display the volume sub-column.</summary>
    /// <param name="rich">Active rich tracker snapshot.</param>
    /// <returns>True for modules that use a volume column; false for AHX/HVL modules whose volume slot is always empty.</returns>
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

    /// <summary>Resolves row CSS classes incorporating current-row, measure-boundary, and beat-boundary cadence.</summary>
    /// <param name="rowNumber">Zero-based row index inside the pattern.</param>
    /// <param name="isCurrent">True when this row is currently playing.</param>
    /// <param name="rowsPerBeat">Configured rows per beat.</param>
    /// <param name="rowsPerMeasure">Configured rows per measure.</param>
    /// <returns>Space-separated CSS class string.</returns>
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

    /// <summary>Resolves the cell container CSS class matching column width mode and channel mute state.</summary>
    /// <param name="showDualFx">True when HVL dual-FX columns are active.</param>
    /// <param name="showVolume">True when the volume column is active.</param>
    /// <param name="muted">True when the channel is muted.</param>
    /// <returns>Space-separated CSS class string.</returns>
    static string ResolveCellWidthClass(bool showDualFx, bool showVolume, bool muted)
    {
        string widthClass = showDualFx
            ? TrackerPanelClasses.CellDualFx
            : (showVolume ? string.Empty : TrackerPanelClasses.CellCompact);
        string mutedClass = muted ? TrackerPanelClasses.CellMuted : string.Empty;
        return $"{TrackerPanelClasses.Cell} {widthClass} {mutedClass}".Trim();
    }

    /// <summary>Resolves the header channel cell CSS class aligned with matrix cells below it.</summary>
    /// <param name="showDualFx">True when HVL dual-FX columns are active.</param>
    /// <param name="showVolume">True when the volume column is active.</param>
    /// <param name="muted">True when the channel is muted.</param>
    /// <param name="level">Current normalized channel VU level.</param>
    /// <returns>Space-separated CSS class string.</returns>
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

    /// <summary>Returns true when a formatted cell token consists only of dots, dashes, or whitespace.</summary>
    /// <param name="token">Cell sub-column text.</param>
    /// <returns>True when the token carries no active command or value.</returns>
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

    /// <summary>Returns true when a formatted tracker note represents key-off, note-cut, or note-fade.</summary>
    /// <param name="note">Formatted note string.</param>
    /// <returns>True for note-off/cut/fade markers; otherwise false.</returns>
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

    /// <summary>Resolves the syntax color class for a structured rich note token.</summary>
    /// <param name="cell">Structured rich tracker cell.</param>
    /// <returns>CSS class name from <see cref="TrackerPanelClasses"/>.</returns>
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

    /// <summary>Resolves the syntax color class for a structured rich instrument token.</summary>
    /// <param name="cell">Structured rich tracker cell.</param>
    /// <returns>CSS class name from <see cref="TrackerPanelClasses"/>.</returns>
    static string ResolveInstClass(TrackerRichCell cell)
        => !IsDotToken(cell.Instrument) && (cell.Highlight.HasFlag(TrackerCellHighlight.Instrument) || cell.Highlight == TrackerCellHighlight.None)
            ? TrackerPanelClasses.CellInst
            : TrackerPanelClasses.CellDim;

    /// <summary>Resolves the syntax color class for a structured rich volume token.</summary>
    /// <param name="cell">Structured rich tracker cell.</param>
    /// <returns>CSS class name from <see cref="TrackerPanelClasses"/>.</returns>
    static string ResolveVolClass(TrackerRichCell cell)
        => !IsDotToken(cell.Volume) && (cell.Highlight.HasFlag(TrackerCellHighlight.Volume) || cell.Highlight == TrackerCellHighlight.None)
            ? TrackerPanelClasses.CellVol
            : TrackerPanelClasses.CellDim;

    /// <summary>Resolves the syntax color class for the primary effect command sub-token.</summary>
    /// <param name="cell">Structured rich tracker cell.</param>
    /// <param name="fxCmd">Primary effect command substring.</param>
    /// <returns>CSS class name from <see cref="TrackerPanelClasses"/>.</returns>
    static string ResolveFxCommandClass(TrackerRichCell cell, string fxCmd)
        => !IsDotToken(fxCmd) && (cell.Highlight.HasFlag(TrackerCellHighlight.Effect) || cell.Highlight == TrackerCellHighlight.None)
            ? TrackerPanelClasses.CellFx
            : TrackerPanelClasses.CellDim;

    /// <summary>Resolves the syntax color class for the primary effect parameter sub-token.</summary>
    /// <param name="cell">Structured rich tracker cell.</param>
    /// <param name="fxParam">Primary effect parameter substring.</param>
    /// <returns>CSS class name from <see cref="TrackerPanelClasses"/>.</returns>
    static string ResolveFxParamClass(TrackerRichCell cell, string fxParam)
        => !IsDotToken(fxParam) && (cell.Highlight.HasFlag(TrackerCellHighlight.Parameter) || cell.Highlight.HasFlag(TrackerCellHighlight.Effect) || cell.Highlight == TrackerCellHighlight.None)
            ? TrackerPanelClasses.CellFxParam
            : TrackerPanelClasses.CellDim;

    /// <summary>Resolves the syntax color class for an optional HVL secondary effect token.</summary>
    /// <param name="cell">Structured rich tracker cell.</param>
    /// <returns>CSS class name from <see cref="TrackerPanelClasses"/>.</returns>
    static string ResolveFx2Class(TrackerRichCell cell)
        => !string.IsNullOrEmpty(cell.Fx2) && !IsDotToken(cell.Fx2) && (cell.Highlight.HasFlag(TrackerCellHighlight.SecondaryEffect) || cell.Highlight == TrackerCellHighlight.None)
            ? TrackerPanelClasses.CellFx2
            : TrackerPanelClasses.CellDim;

    /// <summary>Splits a 3-character tracker effect token into command and 2-character parameter parts for dual-tone FT2/IT coloring.</summary>
    /// <param name="effect">Formatted primary effect text (for example <c>A04</c> or <c>...</c>).</param>
    /// <returns>Tuple of effect command character(s) and parameter text.</returns>
    static (string Command, string Param) SplitEffectParts(string? effect)
    {
        if (string.IsNullOrEmpty(effect))
            return ("...", string.Empty);
        if (effect.Length == 3 && !IsDotToken(effect))
            return (effect[..1], effect[1..]);
        return (effect, string.Empty);
    }

    /// <summary>Splits a legacy space-delimited tracker cell string into Note, Instrument, and Effect tokens.</summary>
    /// <param name="cell">Legacy formatted cell string.</param>
    /// <returns>Tuple of Note, Instrument, and Effect substrings.</returns>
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

    /// <summary>Resolves visible rows from a legacy <see cref="TrackerSnapshot"/>, synthesizing a live current row when only <see cref="TrackerSnapshot.ChannelCells"/> is supplied.</summary>
    /// <param name="snap">Legacy tracker snapshot.</param>
    /// <returns>Ordered list of legacy row views.</returns>
    static IReadOnlyList<TrackerRowView> ResolveLegacyRows(TrackerSnapshot snap)
    {
        if (snap.VisibleRows is { Length: > 0 } rows)
            return rows;
        if (snap.ChannelCells is { Length: > 0 } cells)
            return [new TrackerRowView(snap.CurrentRow, IsCurrent: true, cells)];
        return [];
    }

    /// <summary>Counts how many instruments in <paramref name="instruments"/> are currently muted.</summary>
    /// <param name="instruments">Instrument descriptor list.</param>
    /// <returns>Number of muted instruments.</returns>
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

    /// <summary>Resolves the first non-empty hardware hint badge shared across the instrument list.</summary>
    /// <param name="instruments">Instrument descriptor list.</param>
    /// <returns>Hardware hint text or empty string.</returns>
    static string ResolveCommonHardwareHint(IReadOnlyList<TrackerInstrumentInfo> instruments)
    {
        for (int i = 0; i < instruments.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(instruments[i].HardwareHint))
                return instruments[i].HardwareHint;
        }
        return string.Empty;
    }

    #endregion
}
