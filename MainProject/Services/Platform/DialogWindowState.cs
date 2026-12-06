using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Playlists;

namespace MyCoolPlayer.MainProject.Services.Platform;

/// <summary>Identifies which compact input or confirmation form is currently displayed inside the shared dialog window.</summary>
public enum CompactDialogKind
{
    None,
    MissingTrackRepair,
    RenamePlaylist,
    TrackNote,
    TrackMetadata,
    NamedBookmark
}

/// <summary>
/// Process-wide state shared across independent desktop tool and dialog windows so any panel can open,
/// retarget, or refresh Inspector, Stats, History, Queue, Palette, Shortcuts, Sidecar, and compact form windows.
/// </summary>
public static class DialogWindowState
{
    const bool IsLogEnabled = true;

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

    /// <summary>Clears compact dialog state and closes <see cref="LayoutService.PanelDialog"/>.</summary>
    public static void CloseCompactDialog()
    {
        ClearCompactTargets();
        ActiveDialog = CompactDialogKind.None;
        Revision++;
        NotifyChanged();
        WindowHostBridge.ClosePanelWindow?.Invoke(LayoutService.PanelDialog);
    }

    /// <summary>Broadcasts a status toast message so feedback survives when an auxiliary window closes immediately.</summary>
    /// <param name="message">Localized toast message to display.</param>
    public static void RequestToast(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        try { ToastRequested?.Invoke(message); }
        catch (Exception ex) { Log($"ToastRequested handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    static void BumpAndOpen(string panelId)
    {
        Revision++;
        NotifyChanged();
        WindowHostBridge.OpenPanelWindow?.Invoke(panelId);
    }

    static void ClearCompactTargets()
    {
        MissingTrack = null;
        RenamingPlaylist = null;
        TargetTrack = null;
        TargetTracks = null;
        BookmarkSeconds = 0;
        PrimaryInputText = string.Empty;
        SecondaryInputText = string.Empty;
    }

    static void NotifyChanged()
    {
        try { StateChanged?.Invoke(); }
        catch (Exception ex) { Log($"DialogWindowState.StateChanged handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }
}
