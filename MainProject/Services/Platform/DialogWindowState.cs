using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Playlists;

namespace MyCoolPlayer.MainProject.Services.Platform;

/// <summary>Identifies which compact input, confirmation, or error recovery form is displayed inside the shared dialog window.</summary>
public enum CompactDialogKind
{
    None,
    MissingTrackRepair,
    RenamePlaylist,
    TrackNote,
    TrackMetadata,
    NamedBookmark,
    OperationError,
    ConfirmDestructive,
    SaveEphemeralPlaylist,
    HotkeyCapture
}

/// <summary>
/// Structured payload describing a recoverable or user-visible failure surfaced in <see cref="LayoutService.PanelDialog"/>.
/// </summary>
/// <param name="ErrorKey">Logical key used to coalesce burst failures from batch operations.</param>
/// <param name="Title">Localized error heading shown in the dialog body.</param>
/// <param name="UserMessage">Localized explanation of what failed and what state was preserved or rolled back.</param>
/// <param name="TargetPath">Optional affected file or directory path for Reveal in Explorer.</param>
/// <param name="TechnicalDetail">Optional exception summary and diagnostic context for copy/inspection.</param>
/// <param name="RetryAction">Optional asynchronous retry callback.</param>
/// <param name="RollbackAction">Optional synchronous rollback callback to revert in-memory state.</param>
public sealed record OperationErrorReport(
    string ErrorKey,
    string Title,
    string UserMessage,
    string? TargetPath = null,
    string? TechnicalDetail = null,
    Func<Task>? RetryAction = null,
    Action? RollbackAction = null);

/// <summary>
/// Process-wide state shared across independent desktop tool and dialog windows so any panel or background service can open,
/// retarget, or refresh Inspector, Stats, History, Queue, Palette, Shortcuts, Sidecar, compact forms, and error popups.
/// </summary>
public static class DialogWindowState
{
    const bool IsLogEnabled = true;
    static readonly Lock ErrorSync = new();
    static readonly Queue<OperationErrorReport> DeferredErrors = new();

    /// <summary>Playlist targeted by the Playlist Stats window.</summary>
    public static PlaylistDocument? StatsPlaylist { get; private set; }

    /// <summary>Track targeted by the Track Inspector window.</summary>
    public static TrackItem? InspectedTrack { get; private set; }

    /// <summary>Active form kind shown inside <see cref="LayoutService.PanelDialog"/>.</summary>
    public static CompactDialogKind ActiveDialog { get; private set; }

    /// <summary>Track targeted by the missing-file GUID repair dialog.</summary>
    public static TrackItem? MissingTrack { get; private set; }

    /// <summary>Playlist targeted by the rename dialog.</summary>
    public static PlaylistDocument? RenamingPlaylist { get; private set; }

    /// <summary>Active recoverable error report displayed when <see cref="ActiveDialog"/> is <see cref="CompactDialogKind.OperationError"/>.</summary>
    public static OperationErrorReport? ActiveError { get; private set; }

    /// <summary>Number of additional burst errors coalesced while the current error dialog is open.</summary>
    public static int AdditionalErrorCount { get; private set; }

    /// <summary>Initial text populated when opening rename, note, or bookmark forms.</summary>
    public static string PrimaryInputText { get; private set; } = string.Empty;

    /// <summary>Secondary initial text populated when opening track title/artist edit forms.</summary>
    public static string SecondaryInputText { get; private set; } = string.Empty;

    /// <summary>Single track targeted by note, metadata, or bookmark dialogs.</summary>
    public static TrackItem? TargetTrack { get; private set; }

    /// <summary>Batch of tracks targeted when adding a shared note or hashtag.</summary>
    public static List<TrackItem>? TargetTracks { get; private set; }

    /// <summary>Timestamp in seconds targeted by the named bookmark dialog.</summary>
    public static double BookmarkSeconds { get; private set; }

    /// <summary>Monotonic revision incremented whenever a dialog payload is replaced so open windows refresh local input fields.</summary>
    public static int Revision { get; private set; }

    /// <summary>Gets the localized title shown by <see cref="CompactDialogKind.ConfirmDestructive"/>.</summary>
    public static string ConfirmTitle { get; private set; } = string.Empty;

    /// <summary>Gets the localized explanation shown by <see cref="CompactDialogKind.ConfirmDestructive"/>.</summary>
    public static string ConfirmMessage { get; private set; } = string.Empty;

    /// <summary>Gets the localized confirm button caption shown by <see cref="CompactDialogKind.ConfirmDestructive"/>.</summary>
    public static string ConfirmButtonLabel { get; private set; } = string.Empty;

    /// <summary>Gets the target action identifier edited by <see cref="CompactDialogKind.HotkeyCapture"/>.</summary>
    public static string HotkeyTargetActionId { get; private set; } = string.Empty;

    /// <summary>Gets the human-readable action label edited by <see cref="CompactDialogKind.HotkeyCapture"/>.</summary>
    public static string HotkeyTargetLabel { get; private set; } = string.Empty;

    /// <summary>Gets the pending captured key chord inside <see cref="CompactDialogKind.HotkeyCapture"/>.</summary>
    public static string HotkeyDraftChord { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether the pending captured hotkey is configured as a global system chord.</summary>
    public static bool HotkeyDraftIsGlobal { get; private set; }

    static TaskCompletionSource<bool>? _pendingConfirmTcs;

    /// <summary>Raised when any shared dialog/tool window payload changes.</summary>
    public static event Action? StateChanged;

    /// <summary>Raised when a closing or auxiliary window wants the main Player deck to show a status toast.</summary>
    public static event Action<string>? ToastRequested;

    /// <summary>Opens or retargets the Playlist Stats window for <paramref name="playlist"/>.</summary>
    /// <param name="playlist">Playlist to inspect.</param>
    public static void OpenPlaylistStats(PlaylistDocument playlist)
    {
        StatsPlaylist = playlist;
        BumpAndOpen(LayoutService.PanelPlaylistStats);
    }

    /// <summary>Opens or brings forward the global Library &amp; Listening Overview window.</summary>
    public static void OpenLibraryStats() => BumpAndOpen(LayoutService.PanelLibraryStats);

    /// <summary>Opens or retargets the unified Track Info &amp; Culture panel on the Inspector tab for <paramref name="track"/>.</summary>
    /// <param name="track">Track to inspect.</param>
    public static void OpenTrackInspector(TrackItem track)
    {
        InspectedTrack = track;
        MainEvents.RequestCultureTab("inspector");
        BumpAndOpen(LayoutService.PanelCulture);
    }

    /// <summary>Updates the inspected track without forcing window re-activation when stepping with wheel or arrow keys.</summary>
    /// <param name="track">Next track to display in the unified Track Info &amp; Culture panel.</param>
    public static void SetInspectedTrack(TrackItem track)
    {
        InspectedTrack = track;
        Revision++;
        NotifyChanged();
    }

    /// <summary>Opens the Command &amp; Track Palette window and resets its query revision.</summary>
    public static void OpenCommandPalette() => BumpAndOpen(LayoutService.PanelPalette);

    /// <summary>Opens the Playback History window.</summary>
    public static void OpenHistory() => BumpAndOpen(LayoutService.PanelHistory);

    /// <summary>Opens the Up Next Queue Manager window.</summary>
    public static void OpenQueue() => BumpAndOpen(LayoutService.PanelQueue);

    /// <summary>Opens the Keyboard Shortcuts window.</summary>
    public static void OpenShortcuts() => BumpAndOpen(LayoutService.PanelShortcuts);

    /// <summary>Opens the unified Track Info &amp; Culture panel directly on the requested NFO or Lyrics tab.</summary>
    /// <param name="preferredTab">Target tab identifier (<c>nfo</c> or <c>lyrics</c>).</param>
    public static void OpenSidecar(string preferredTab = "nfo")
    {
        MainEvents.RequestCultureTab(preferredTab);
        BumpAndOpen(LayoutService.PanelCulture);
    }

    /// <summary>Opens or brings forward the persistent Format &amp; Culture panel window.</summary>
    public static void OpenCulture() => BumpAndOpen(LayoutService.PanelCulture);

    /// <summary>Opens or brings forward the persistent Chip &amp; Math Lab panel window.</summary>
    public static void OpenChipLab() => BumpAndOpen(LayoutService.PanelChipLab);

    /// <summary>Opens the compact dialog window for missing-track GUID repair.</summary>
    /// <param name="missing">Missing track requiring location or repair.</param>
    public static void OpenMissingTrackDialog(TrackItem missing)
    {
        ClearCompactTargets();
        ActiveDialog = CompactDialogKind.MissingTrackRepair;
        MissingTrack = missing;
        BumpAndOpen(LayoutService.PanelDialog);
    }

    /// <summary>Opens the compact dialog window to rename <paramref name="playlist"/>.</summary>
    /// <param name="playlist">Playlist to rename.</param>
    public static void OpenRenamePlaylistDialog(PlaylistDocument playlist)
    {
        ClearCompactTargets();
        ActiveDialog = CompactDialogKind.RenamePlaylist;
        RenamingPlaylist = playlist;
        PrimaryInputText = playlist.Name;
        BumpAndOpen(LayoutService.PanelDialog);
    }

    /// <summary>Opens the compact dialog window to edit a single track's note or hashtags.</summary>
    /// <param name="track">Track whose note will be edited.</param>
    public static void OpenTrackNoteDialog(TrackItem track)
    {
        ClearCompactTargets();
        ActiveDialog = CompactDialogKind.TrackNote;
        TargetTrack = track;
        PrimaryInputText = track.Note ?? string.Empty;
        BumpAndOpen(LayoutService.PanelDialog);
    }

    /// <summary>Opens the compact dialog window to append a note or hashtag to multiple tracks.</summary>
    /// <param name="tracks">Selected tracks to receive the appended note or hashtag.</param>
    public static void OpenBatchTrackNoteDialog(List<TrackItem> tracks)
    {
        ClearCompactTargets();
        ActiveDialog = CompactDialogKind.TrackNote;
        TargetTracks = tracks;
        PrimaryInputText = string.Empty;
        BumpAndOpen(LayoutService.PanelDialog);
    }

    /// <summary>Opens the compact dialog window to edit a track's title and artist.</summary>
    /// <param name="track">Track whose title and artist will be edited.</param>
    public static void OpenTrackMetadataDialog(TrackItem track)
    {
        ClearCompactTargets();
        ActiveDialog = CompactDialogKind.TrackMetadata;
        TargetTrack = track;
        PrimaryInputText = track.DisplayTitle;
        SecondaryInputText = track.Artist ?? string.Empty;
        BumpAndOpen(LayoutService.PanelDialog);
    }

    /// <summary>Opens the compact dialog window to create or rename a cue bookmark at <paramref name="seconds"/>.</summary>
    /// <param name="track">Track owning the bookmark.</param>
    /// <param name="seconds">Bookmark timestamp in seconds.</param>
    /// <param name="initialLabel">Existing or suggested label text.</param>
    public static void OpenNamedBookmarkDialog(TrackItem track, double seconds, string initialLabel = "")
    {
        ClearCompactTargets();
        ActiveDialog = CompactDialogKind.NamedBookmark;
        TargetTrack = track;
        BookmarkSeconds = seconds;
        PrimaryInputText = initialLabel;
        BumpAndOpen(LayoutService.PanelDialog);
    }

    /// <summary>
    /// Surfaces an operation or background I/O failure in <see cref="LayoutService.PanelDialog"/>,
    /// coalescing burst errors and deferring presentation if the user is actively typing in another modal form.
    /// </summary>
    /// <param name="report">Structured error report with optional Retry and Rollback actions.</param>
    public static void ReportOperationError(OperationErrorReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        Log($"Operation error reported to UI; key={report.ErrorKey}; title='{report.Title}'; target='{report.TargetPath}'; message='{report.UserMessage}'", LogLevel.Warning, isRun: IsLogEnabled);

        bool openNow = false;
        lock (ErrorSync)
        {
            if (ActiveDialog == CompactDialogKind.OperationError && ActiveError is not null)
            {
                AdditionalErrorCount++;
                if (string.Equals(ActiveError.ErrorKey, report.ErrorKey, StringComparison.OrdinalIgnoreCase))
                {
                    // Update retry/rollback to latest failure in same group while keeping dialog stable
                    ActiveError = report;
                }
                else if (DeferredErrors.Count < 16)
                {
                    DeferredErrors.Enqueue(report);
                }
                Revision++;
            }
            else if (ActiveDialog != CompactDialogKind.None)
            {
                if (DeferredErrors.Count < 16)
                    DeferredErrors.Enqueue(report);
                return;
            }
            else
            {
                ClearCompactTargets();
                ActiveDialog = CompactDialogKind.OperationError;
                ActiveError = report;
                AdditionalErrorCount = 0;
                openNow = true;
            }
        }

        if (openNow)
        {
            EnsureErrorDialogBounds();
            BumpAndOpen(LayoutService.PanelDialog);
        }
        else
        {
            NotifyChanged();
        }
    }

    /// <summary>Opens the unified destructive action confirmation dialog and awaits the user's explicit decision.</summary>
    /// <param name="title">Localized confirmation heading.</param>
    /// <param name="message">Localized body describing what will be removed, cleared, or reset.</param>
    /// <param name="confirmLabel">Optional custom caption for the confirm button.</param>
    /// <returns><see langword="true"/> when confirmed; <see langword="false"/> when canceled, closed, or superseded.</returns>
    public static Task<bool> ConfirmDestructiveAsync(string title, string message, string? confirmLabel = null)
    {
        TaskCompletionSource<bool>? previousTcs;
        TaskCompletionSource<bool> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (ErrorSync)
        {
            previousTcs = _pendingConfirmTcs;
            _pendingConfirmTcs = tcs;
            ClearCompactTargets();
            ActiveDialog = CompactDialogKind.ConfirmDestructive;
            ConfirmTitle = title ?? string.Empty;
            ConfirmMessage = message ?? string.Empty;
            ConfirmButtonLabel = confirmLabel ?? string.Empty;
        }

        previousTcs?.TrySetResult(false);
        BumpAndOpen(LayoutService.PanelDialog);
        return tcs.Task;
    }

    /// <summary>Resolves the active destructive confirmation dialog and closes <see cref="LayoutService.PanelDialog"/>.</summary>
    /// <param name="confirmed"><see langword="true"/> to authorize the destructive action; otherwise <see langword="false"/>.</param>
    public static void ResolveDestructiveConfirmation(bool confirmed)
    {
        TaskCompletionSource<bool>? tcs;
        lock (ErrorSync)
        {
            tcs = _pendingConfirmTcs;
            _pendingConfirmTcs = null;
        }

        CloseCompactDialog();
        tcs?.TrySetResult(confirmed);
    }

    /// <summary>Opens the compact dialog to save the in-RAM Up Next playlist as a persistent <c>.mcppl</c> file.</summary>
    /// <param name="suggestedName">Default playlist name populated in the input box.</param>
    public static void OpenSaveEphemeralPlaylistDialog(string suggestedName)
    {
        CancelPendingConfirmationLocked();
        ClearCompactTargets();
        ActiveDialog = CompactDialogKind.SaveEphemeralPlaylist;
        PrimaryInputText = suggestedName ?? string.Empty;
        BumpAndOpen(LayoutService.PanelDialog);
    }

    /// <summary>Opens the compact hotkey capture dialog for assigning a local or global multi-key chord to any action.</summary>
    /// <param name="actionId">Target shortcut or button action identifier.</param>
    /// <param name="actionLabel">Localized human-readable action label.</param>
    /// <param name="currentChord">Current chord text prefilled as the initial draft.</param>
    /// <param name="isGlobal">Whether the shortcut starts flagged as a global OS chord.</param>
    public static void OpenHotkeyCaptureDialog(string actionId, string actionLabel, string currentChord, bool isGlobal)
    {
        CancelPendingConfirmationLocked();
        ClearCompactTargets();
        ActiveDialog = CompactDialogKind.HotkeyCapture;
        HotkeyTargetActionId = actionId ?? string.Empty;
        HotkeyTargetLabel = actionLabel ?? string.Empty;
        HotkeyDraftChord = currentChord ?? string.Empty;
        HotkeyDraftIsGlobal = isGlobal;
        BumpAndOpen(LayoutService.PanelDialog);
    }

    /// <summary>Updates the draft chord and optional global scope inside <see cref="CompactDialogKind.HotkeyCapture"/>.</summary>
    /// <param name="chord">Updated normalized multi-key chord.</param>
    /// <param name="isGlobal">Optional override for the global scope flag.</param>
    public static void UpdateHotkeyDraft(string chord, bool? isGlobal = null)
    {
        HotkeyDraftChord = chord ?? string.Empty;
        if (isGlobal.HasValue)
            HotkeyDraftIsGlobal = isGlobal.Value;
        Revision++;
        NotifyChanged();
    }

    /// <summary>Clears compact dialog state and closes <see cref="LayoutService.PanelDialog"/>, or advances to the next queued error report.</summary>
    public static void CloseCompactDialog()
    {
        OperationErrorReport? nextQueuedError = null;
        int remainingQueued = 0;
        TaskCompletionSource<bool>? canceledConfirm = null;
        lock (ErrorSync)
        {
            canceledConfirm = _pendingConfirmTcs;
            _pendingConfirmTcs = null;

            if (DeferredErrors.Count > 0)
            {
                nextQueuedError = DeferredErrors.Dequeue();
                remainingQueued = DeferredErrors.Count;
            }
            ClearCompactTargets();
            if (nextQueuedError is not null)
            {
                ActiveDialog = CompactDialogKind.OperationError;
                ActiveError = nextQueuedError;
                AdditionalErrorCount = remainingQueued;
            }
            else
            {
                ActiveDialog = CompactDialogKind.None;
                AdditionalErrorCount = 0;
            }
        }

        canceledConfirm?.TrySetResult(false);
        Revision++;
        NotifyChanged();
        if (nextQueuedError is not null)
        {
            EnsureErrorDialogBounds();
            WindowHostBridge.OpenPanelWindow?.Invoke(LayoutService.PanelDialog);
        }
        else
        {
            WindowHostBridge.ClosePanelWindow?.Invoke(LayoutService.PanelDialog);
        }
    }

    /// <summary>Broadcasts a status toast message so feedback survives when an auxiliary window closes immediately.</summary>
    /// <param name="message">Localized toast message to display.</param>
    public static void RequestToast(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        try { ToastRequested?.Invoke(message); }
        catch (Exception ex) { Log($"ToastRequested handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    static void EnsureErrorDialogBounds()
    {
        var panel = LayoutService.GetPanel(LayoutService.PanelDialog);
        double targetW = Math.Max(panel.Width, 500);
        double targetH = Math.Max(panel.Height, 285);
        if (targetW > panel.Width || targetH > panel.Height)
            LayoutService.UpdatePanelBounds(LayoutService.PanelDialog, panel.X, panel.Y, targetW, targetH, save: false);
    }

    static void BumpAndOpen(string panelId)
    {
        WindowHostBridge.OpenPanelWindow?.Invoke(panelId);
        Revision++;
        NotifyChanged();
    }

    static void CancelPendingConfirmationLocked()
    {
        TaskCompletionSource<bool>? pending;
        lock (ErrorSync)
        {
            pending = _pendingConfirmTcs;
            _pendingConfirmTcs = null;
        }
        pending?.TrySetResult(false);
    }

    static void ClearCompactTargets()
    {
        MissingTrack = null;
        RenamingPlaylist = null;
        ActiveError = null;
        TargetTrack = null;
        TargetTracks = null;
        BookmarkSeconds = 0;
        PrimaryInputText = string.Empty;
        SecondaryInputText = string.Empty;
        ConfirmTitle = string.Empty;
        ConfirmMessage = string.Empty;
        ConfirmButtonLabel = string.Empty;
        HotkeyTargetActionId = string.Empty;
        HotkeyTargetLabel = string.Empty;
        HotkeyDraftChord = string.Empty;
        HotkeyDraftIsGlobal = false;
    }

    static void NotifyChanged()
    {
        try { StateChanged?.Invoke(); }
        catch (Exception ex) { Log($"DialogWindowState.StateChanged handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }
}
