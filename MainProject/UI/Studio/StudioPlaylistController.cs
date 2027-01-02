using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Components.Web;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.UI.Studio;

/// <summary>
/// Owns playlist and track CRUD workflows, multi-selection actions, search operators, hashtag caching,
/// file/folder pickers, export/import triggers, loudness measurement, bookmarks, compact dialog form
/// submission/cancellation, and move-proof GUID missing-track repair.
/// </summary>
public static class StudioPlaylistController
{
    const bool IsLogEnabled = true;

    static int _recentSearchCursor = -1;
    static long _cachedLibraryHashTagsRevision = -1;
    static List<(string Tag, int Count)> _cachedLibraryHashTags = [];

    #region Playlist Row & Creation Actions
    /// <summary>Activates <paramref name="pl"/> in the Tracks panel.</summary>
    public static void SelectPlaylist(PlaylistDocument pl) => PlaylistService.SetActivePlaylist(pl);

    /// <summary>Handles click, Ctrl multi-select, Shift range-select, and Alt stats opening on a playlist row.</summary>
    public static void OnPlaylistRowClick(MouseEventArgs e, PlaylistDocument pl)
    {
        if (e.CtrlKey) { PlaylistService.TogglePlaylistSelection(pl); return; }
        if (e.ShiftKey) { PlaylistService.SelectPlaylistRange(PlaylistService.Playlists, pl); return; }

        PlaylistService.ClearPlaylistSelection();
        PlaylistService.RecordPlaylistUsage(pl.Id);
        SelectPlaylist(pl);
        if (e.AltKey)
            StudioStageController.OpenPlaylistStatsModal(pl);
    }

    /// <summary>Starts playing <paramref name="pl"/> sequentially or shuffled (Shift).</summary>
    public static Task OnPlaylistRowDblClickAsync(MouseEventArgs e, PlaylistDocument pl) =>
        e.ShiftKey ? ShuffleAndPlayPlaylistAsync(pl) : PlayPlaylistFromStartAsync(pl);

    /// <summary>Enqueues or quick-adds the active track when middle-clicking a playlist row.</summary>
    public static void OnPlaylistRowAuxClick(MouseEventArgs e, PlaylistDocument pl)
    {
        if (e.Button != 1) return;
        TrackItem[] snap = pl.GetTracksSnapshot();
        if (e.ShiftKey)
        {
            if (snap.Length == 0) { StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistIsEmptyFormat, pl.Name)); return; }
            AudioEngine.EnqueueUpNextRange(snap);
            StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistEnqueuedFormat, pl.Name, snap.Length));
            return;
        }
        if (AudioEngine.CurrentTrack is null && StudioStageController.SelectedTrack is null && snap.Length > 0)
        {
            _ = PlayPlaylistFromStartAsync(pl);
            return;
        }
        QuickAddCurrentToPlaylist(pl);
    }

    /// <summary>Plays <paramref name="pl"/> from its first track or a random track when shuffle is active.</summary>
    public static Task PlayPlaylistFromStartAsync(PlaylistDocument pl)
    {
        PlaylistService.SetActivePlaylist(pl);
        PlaylistService.RecordPlaylistUsage(pl.Id);
        TrackItem[] snapshot = pl.GetTracksSnapshot();
        if (snapshot.Length == 0) return Task.CompletedTask;
        TrackItem firstPick = snapshot[0];
        if (AudioEngine.Shuffle && snapshot.Length > 1)
        {
            TrackItem[] candidates = snapshot.Where(static t => !t.IsMissing).ToArray();
            if (candidates.Length == 0) candidates = snapshot;
            firstPick = candidates[RandomNumberGenerator.GetInt32(candidates.Length)];
        }
        Log($"PlayPlaylistFromStart requested; playlist='{pl.Name}'; shuffle={AudioEngine.Shuffle}; trackCount={snapshot.Length}; pick='{firstPick.FileName}'", isRun: IsLogEnabled);
        return AudioEngine.PlayFromListAsync(snapshot, firstPick, pl.Id);
    }

    /// <summary>Enables shuffle and starts playback from a random playable track inside <paramref name="pl"/>.</summary>
    public static async Task ShuffleAndPlayPlaylistAsync(PlaylistDocument pl)
    {
        TrackItem[] snapshot = pl.GetTracksSnapshot();
        if (snapshot.Length == 0) return;
        Stopwatch stopwatch = Stopwatch.StartNew();
        TrackItem? pick = null;
        try
        {
            PlaylistService.SetActivePlaylist(pl);
            AudioEngine.Shuffle = true;
            TrackItem[] candidates = snapshot.Where(static t => !t.IsMissing).ToArray();
            if (candidates.Length == 0) candidates = snapshot;
            pick = candidates[RandomNumberGenerator.GetInt32(candidates.Length)];
            Log($"ShuffleAndPlayPlaylist starting; playlist='{pl.Name}'; candidateCount={candidates.Length}; picked='{pick.FileName}'", isRun: IsLogEnabled);
            await AudioEngine.PlayFromListAsync(snapshot, pick, pl.Id);
            StudioStageController.ShowToast(string.Format(Strings.ToastShufflePlayingPlaylistFormat, pl.Name));
        }
        finally
        {
            stopwatch.Stop();
            Log($"ShuffleAndPlayPlaylist finished; playlist='{pl.Name}'; picked='{pick?.FileName}'; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Deletes all selected playlists while keeping at least one playlist after confirmation.</summary>
    public static void DeleteSelectedPlaylists()
    {
        IReadOnlyList<PlaylistDocument> selected = PlaylistService.GetSelectedPlaylists();
        if (selected.Count == 0) return;
        List<PlaylistDocument> snapshot = selected.ToList();
        string msg = snapshot.Count == 1
            ? string.Format(Strings.ConfirmDeletePlaylistMessageFormat, snapshot[0].Name)
            : string.Format(Strings.ConfirmDeletePlaylistsMessageFormat, snapshot.Count);
        DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmDeletePlaylistTitle,
            msg,
            () =>
            {
                int deleted = PlaylistService.DeletePlaylists(snapshot);
                PlaylistService.ClearPlaylistSelection();
                StudioStageController.ShowToast(deleted > 0
                    ? string.Format(Strings.ToastPlaylistsDeletedUndoFormat, deleted)
                    : Strings.ToastAtLeastOnePlaylistRequired);
            });
    }

    /// <summary>Merges all selected playlists into the first selected playlist as an undoable batch.</summary>
    public static void MergeSelectedPlaylists()
    {
        IReadOnlyList<PlaylistDocument> selected = PlaylistService.GetSelectedPlaylists();
        if (selected.Count < 2) return;
        PlaylistDocument target = selected[0];
        int totalAdded = 0;
        using (PlaylistService.BeginUndoBatch(string.Format(Strings.UndoMergePlaylistsFormat, selected.Count)))
        {
            for (int i = 1; i < selected.Count; i++)
                totalAdded += PlaylistService.MergePlaylists(target, selected[i]);
        }
        PlaylistService.ClearPlaylistSelection();
        SelectPlaylist(target);
        StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistsMergedFormat, selected.Count, target.Name, totalAdded));
    }

    /// <summary>Toggles the inline new-playlist input bar.</summary>
    public static void ToggleNewPlaylistBox()
    {
        StudioStageController.ShowNewPlaylistInput = !StudioStageController.ShowNewPlaylistInput;
        StudioStageController.NewPlaylistName = string.Empty;
    }

    /// <summary>Hides and clears the inline new-playlist input bar.</summary>
    public static void CancelNewPlaylistBox()
    {
        StudioStageController.ShowNewPlaylistInput = false;
        StudioStageController.NewPlaylistName = string.Empty;
    }

    /// <summary>Handles Enter/Escape inside the inline new-playlist input.</summary>
    public static void OnNewPlaylistKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") CreateNewPlaylist();
        else if (e.Key == "Escape") StudioStageController.ShowNewPlaylistInput = false;
    }

    /// <summary>Creates and activates a new playlist from <see cref="StudioStageController.NewPlaylistName"/>.</summary>
    public static void CreateNewPlaylist()
    {
        if (string.IsNullOrWhiteSpace(StudioStageController.NewPlaylistName)) return;
        PlaylistDocument created = PlaylistService.CreatePlaylist(StudioStageController.NewPlaylistName);
        PlaylistService.SetActivePlaylist(created);
        StudioStageController.NewPlaylistName = string.Empty;
        StudioStageController.ShowNewPlaylistInput = false;
        StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedSimpleFormat, created.Name));
    }

    /// <summary>Cycles a playlist hotkey slot through 1..9 and unassigned.</summary>
    public static void CycleHotkeySlot(PlaylistDocument pl)
    {
        int next = pl.HotkeySlot.HasValue ? (pl.HotkeySlot.Value % 9) + 1 : 1;
        PlaylistService.SetHotkeySlot(pl, pl.HotkeySlot == 9 ? null : next);
    }

    /// <summary>Steps a playlist hotkey slot from mouse wheel input.</summary>
    public static void OnPlaylistSlotWheel(WheelEventArgs e, PlaylistDocument pl)
    {
        int cur = pl.HotkeySlot ?? 0;
        int next = (cur + (e.DeltaY < 0 ? 1 : -1) + 10) % 10;
        PlaylistService.SetHotkeySlot(pl, next == 0 ? null : next);
        StudioStageController.ShowToast(next == 0
            ? string.Format(Strings.ToastHotkeyRemovedFormat, pl.Name)
            : string.Format(Strings.ToastHotkeyAssignedFormat, pl.Name, next));
    }

    /// <summary>Handles Enter/Escape inside the Playlists search input.</summary>
    public static void OnPlaylistSearchKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") { StudioStageController.PlaylistSearchQuery = string.Empty; return; }
        if (e.Key != "Enter" || string.IsNullOrWhiteSpace(StudioStageController.PlaylistSearchQuery)) return;
        string q = StudioStageController.PlaylistSearchQuery.Trim();
        PlaylistDocument? match = PlaylistService.Playlists.FirstOrDefault(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            PlaylistService.SetActivePlaylist(match);
            StudioStageController.PlaylistSearchQuery = string.Empty;
            StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistOpenedSimpleFormat, match.Name));
        }
    }

    /// <summary>Steps the active playlist selection backward or forward.</summary>
    public static void StepActivePlaylist(int delta)
    {
        IReadOnlyList<PlaylistDocument> list = PlaylistService.Playlists;
        if (list.Count < 2) return;
        int curIdx = StudioStageController.ActivePlaylist is null ? 0 : list.ToList().IndexOf(StudioStageController.ActivePlaylist);
        if (curIdx < 0) curIdx = 0;
        PlaylistDocument next = list[(curIdx + delta + list.Count) % list.Count];
        PlaylistService.SetActivePlaylist(next);
        StudioStageController.ShowToast($"Playlist: {next.Name} ({next.TrackCount})");
    }

    /// <summary>Builds a hover tooltip summarizing track count, duration, GUID count, and missing count for a playlist.</summary>
    public static string FormatPlaylistTooltip(PlaylistDocument pl)
    {
        TrackItem[] tracks = pl.GetTracksSnapshot();
        double totalSec = 0;
        int guidCnt = 0;
        for (int i = 0; i < tracks.Length; i++)
        {
            TrackItem t = tracks[i];
            if (t.DurationSeconds > 0) totalSec += t.DurationSeconds;
            if (!string.IsNullOrWhiteSpace(t.TrackGuid)) guidCnt++;
        }
        string dur = totalSec >= 1.0 ? $" · {TrackItem.FormatTime(TimeSpan.FromSeconds(totalSec))}" : string.Empty;
        string miss = pl.MissingCount > 0 ? $" · {string.Format(Strings.MissingBadge, pl.MissingCount)}" : string.Empty;
        return $"{pl.Name} · {string.Format(Strings.TracksCount, tracks.Length)}{dur} · {guidCnt} GUID{miss}";
    }

    /// <summary>Formats a summary label for the current multi-track selection.</summary>
    public static string FormatSelectionSummary()
    {
        int cnt = PlaylistService.SelectedTracks.Count;
        double sec = 0;
        foreach (TrackItem t in PlaylistService.SelectedTracks)
        {
            if (t.DurationSeconds > 0) sec += t.DurationSeconds;
        }
        return sec >= 1.0
            ? string.Format(Strings.SelectionSummaryDurFormat, cnt, TrackItem.FormatTime(TimeSpan.FromSeconds(sec)))
            : string.Format(Strings.SelectionSummaryCountFormat, cnt);
    }
    #endregion

    #region Compact Dialog Actions
    /// <summary>Opens the rename dialog for <paramref name="pl"/>.</summary>
    public static void StartRenamePlaylist(PlaylistDocument pl) => DialogWindowState.OpenRenamePlaylistDialog(pl);

    /// <summary>Cancels playlist renaming.</summary>
    public static void CancelRenamePlaylist() => DialogWindowState.CloseCompactDialog();

    /// <summary>Handles Enter/Escape inside the rename playlist dialog.</summary>
    public static void OnRenameKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") ConfirmRenamePlaylist();
        else if (e.Key == "Escape") CancelRenamePlaylist();
    }

    /// <summary>Persists the edited playlist name and closes the dialog.</summary>
    public static void ConfirmRenamePlaylist()
    {
        if (DialogWindowState.RenamingPlaylist is { } target && !string.IsNullOrWhiteSpace(StudioStageController.RenamePlaylistValue))
        {
            PlaylistService.RenamePlaylist(target, StudioStageController.RenamePlaylistValue);
            StudioStageController.ShowToast(Strings.ToastPlaylistRenamed);
        }
        DialogWindowState.CloseCompactDialog();
    }

    /// <summary>Opens the track note editor dialog.</summary>
    public static void StartEditTrackNote(TrackItem track) => DialogWindowState.OpenTrackNoteDialog(track);

    /// <summary>Opens the batch track note dialog.</summary>
    public static void StartBatchEditTrackNotes(List<TrackItem> tracks) => DialogWindowState.OpenBatchTrackNoteDialog(tracks);

    /// <summary>Cancels track note editing.</summary>
    public static void CancelEditTrackNote() => DialogWindowState.CloseCompactDialog();

    /// <summary>Handles Enter/Escape inside the track note dialog.</summary>
    public static void OnNoteKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") ConfirmEditTrackNote();
        else if (e.Key == "Escape") CancelEditTrackNote();
    }

    /// <summary>Saves single or batch track note edits and closes the dialog.</summary>
    public static void ConfirmEditTrackNote()
    {
        if (DialogWindowState.TargetTracks is { Count: > 0 } batch)
        {
            string addition = StudioStageController.NoteEditValue.Trim();
            if (addition.Length > 0)
            {
                int updated = 0;
                foreach (TrackItem t in batch)
                {
                    string cur = (t.Note ?? string.Empty).Trim();
                    if (cur.Contains(addition, StringComparison.OrdinalIgnoreCase)) continue;
                    string merged = cur.Length == 0 ? addition : $"{cur} {addition}";
                    PlaylistService.SetTrackNote(t, merged);
                    updated++;
                }
                Log($"Batch track note update completed; selectedCount={batch.Count}; updatedCount={updated}; tag='{addition}'", isRun: IsLogEnabled);
                StudioStageController.ShowToast(updated > 0 ? string.Format(Strings.ToastBatchNoteAddedFormat, updated, addition) : Strings.ToastBatchNoteAlreadyPresent);
            }
            DialogWindowState.CloseCompactDialog();
            return;
        }
        if (DialogWindowState.TargetTrack is { } tr)
        {
            PlaylistService.SetTrackNote(tr, StudioStageController.NoteEditValue);
            Log($"Track note updated; file='{tr.FileName}'; cleared={string.IsNullOrWhiteSpace(StudioStageController.NoteEditValue)}", isRun: IsLogEnabled);
            StudioStageController.ShowToast(string.IsNullOrWhiteSpace(StudioStageController.NoteEditValue) ? Strings.ToastNoteCleared : Strings.ToastNoteSaved);
        }
        DialogWindowState.CloseCompactDialog();
    }

    /// <summary>Opens the track title and artist edit dialog.</summary>
    public static void StartEditTrackMetadata(TrackItem track) => DialogWindowState.OpenTrackMetadataDialog(track);

    /// <summary>Cancels track metadata editing.</summary>
    public static void CancelEditTrackMetadata() => DialogWindowState.CloseCompactDialog();

    /// <summary>Handles Enter/Escape inside the metadata edit dialog.</summary>
    public static void OnMetaEditKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") ConfirmEditTrackMetadata();
        else if (e.Key == "Escape") CancelEditTrackMetadata();
    }

    /// <summary>Saves edited title and artist fields for the target track.</summary>
    public static void ConfirmEditTrackMetadata()
    {
        if (DialogWindowState.TargetTrack is not { } tr)
        {
            DialogWindowState.CloseCompactDialog();
            return;
        }
        PlaylistService.SetTrackTitleAndArtist(tr, StudioStageController.MetaEditTitle, StudioStageController.MetaEditArtist);
        Log($"Track metadata updated; file='{tr.FileName}'; title='{tr.DisplayTitle}'; artist='{tr.Artist}'", isRun: IsLogEnabled);
        StudioStageController.ShowToast(string.Format(Strings.ToastTrackMetadataUpdatedFormat, $"{tr.DisplayTitle}{(string.IsNullOrWhiteSpace(tr.Artist) ? "" : $" · {tr.Artist}")}"));
        DialogWindowState.CloseCompactDialog();
    }

    /// <summary>Opens the named bookmark dialog at the current playback position.</summary>
    public static void OpenNamedBookmarkDialog()
    {
        TrackItem? cur = AudioEngine.CurrentTrack;
        if (cur is null || AudioEngine.Duration <= TimeSpan.Zero) return;
        double sec = AudioEngine.Position.TotalSeconds;
        TrackCueBookmark? existing = cur.Bookmarks.FirstOrDefault(b => Math.Abs(b.Seconds - sec) < 0.75);
        DialogWindowState.OpenNamedBookmarkDialog(cur, sec, existing?.Label ?? string.Empty);
    }

    /// <summary>Cancels named bookmark editing.</summary>
    public static void CancelNamedBookmark() => DialogWindowState.CloseCompactDialog();

    /// <summary>Handles Enter/Escape inside the named bookmark dialog.</summary>
    public static void OnNamedBookmarkKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter") ConfirmNamedBookmark();
        else if (e.Key == "Escape") CancelNamedBookmark();
    }

    /// <summary>Persists a named bookmark and closes the dialog.</summary>
    public static void ConfirmNamedBookmark()
    {
        if (DialogWindowState.TargetTrack is { } tr)
        {
            double sec = DialogWindowState.BookmarkSeconds;
            string timeTag = TrackItem.FormatTime(TimeSpan.FromSeconds(sec));
            string finalLabel = string.IsNullOrWhiteSpace(StudioStageController.NamedBookmarkLabel)
                ? timeTag
                : $"{StudioStageController.NamedBookmarkLabel.Trim()} ({timeTag})";
            TrackCueBookmark bm = PlaylistService.AddTrackBookmark(tr, sec, finalLabel);
            StudioStageController.ShowToast(string.Format(Strings.ToastBookmarkSavedFormat, bm.Label));
        }
        DialogWindowState.CloseCompactDialog();
    }
    #endregion

    #region Track Row, Selection & Queue Actions
    /// <summary>Plays all currently selected tracks sequentially.</summary>
    public static async Task PlaySelectedTracksAsync()
    {
        List<TrackItem> sel = PlaylistService.SelectedTracks.ToList();
        if (sel.Count == 0) return;
        await AudioEngine.PlayFromListAsync(sel, sel[0], StudioStageController.ActivePlaylist?.Id);
    }

    /// <summary>Plays an explicit list of selected tracks, preferring non-missing items.</summary>
    public static async Task PlaySelectedTracksNowAsync(List<TrackItem> selected)
    {
        List<TrackItem> playable = selected.Where(static t => !t.IsMissing).ToList();
        if (playable.Count == 0) playable = selected;
        if (playable.Count == 0) return;
        await AudioEngine.PlayFromListAsync(playable, playable[0]);
        StudioStageController.ShowToast(string.Format(Strings.ToastPlayingSelectedCountFormat, playable.Count));
    }

    /// <summary>Appends currently selected tracks to the Up Next queue.</summary>
    public static void EnqueueSelectedTracks()
    {
        List<TrackItem> sel = PlaylistService.SelectedTracks.ToList();
        if (sel.Count == 0) return;
        AudioEngine.EnqueueUpNextRange(sel);
        StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedCountUpNextFormat, sel.Count));
    }

    /// <summary>Enqueues selected tracks or the focused/playing track into Up Next.</summary>
    public static void EnqueueSelectedToUpNext()
    {
        if (PlaylistService.SelectedTracks.Count > 1)
        {
            List<TrackItem> list = PlaylistService.SelectedTracks.ToList();
            AudioEngine.EnqueueUpNextRange(list);
            Log($"Enqueued selected range to UpNext; count={list.Count}", isRun: IsLogEnabled);
            StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedCountUpNextFormat, list.Count));
            return;
        }
        TrackItem? target = StudioStageController.SelectedTrack ?? AudioEngine.CurrentTrack;
        if (target is null) { StudioStageController.ShowToast(Strings.ToastPickTrackFirst); return; }
        AudioEngine.EnqueueUpNext(target);
        Log($"Enqueued single track to UpNext; file='{target.FileName}'", isRun: IsLogEnabled);
        StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedFormat, target.DisplayTitle));
    }

    /// <summary>Applies a star rating across all selected tracks as one undo batch.</summary>
    public static void RateSelectedTracks(int stars)
    {
        List<TrackItem> sel = PlaylistService.SelectedTracks.ToList();
        if (sel.Count == 0) return;
        using (PlaylistService.BeginUndoBatch(string.Format(Strings.UndoRateTracksBatchFormat, sel.Count, stars)))
        {
            foreach (TrackItem t in sel)
                PlaylistService.SetTrackRating(t, stars);
        }
        StudioStageController.ShowToast(string.Format(Strings.ToastTracksRatedBatchFormat, sel.Count, stars));
    }

    /// <summary>Rates <paramref name="fallback"/> or the entire multi-selection containing it.</summary>
    public static void RateTrackOrSelection(TrackItem fallback, int stars)
    {
        if (PlaylistService.SelectedTracks.Count > 1 && PlaylistService.IsTrackSelected(fallback))
        {
            foreach (TrackItem t in PlaylistService.SelectedTracks.ToList())
                PlaylistService.SetTrackRating(t, stars);
            StudioStageController.ShowToast(stars > 0 ? string.Format(Strings.ToastBatchRatedFormat, PlaylistService.SelectedTracks.Count, stars) : Strings.ToastRatingsCleared);
        }
        else
        {
            PlaylistService.SetTrackRating(fallback, stars);
            StudioStageController.ShowToast(stars > 0 ? $"★{stars}: {fallback.DisplayTitle}" : Strings.ToastRatingCleared);
        }
    }

    /// <summary>Removes all selected tracks from the active playlist after confirmation.</summary>
    public static void RemoveSelectedTracksFromActive()
    {
        if (StudioStageController.ActivePlaylist is not { } pl) return;
        List<TrackItem> sel = PlaylistService.SelectedTracks.ToList();
        if (sel.Count == 0) return;
        string msg = sel.Count == 1
            ? string.Format(Strings.ConfirmRemoveTrackMessageFormat, sel[0].DisplayTitle)
            : string.Format(Strings.ConfirmRemoveTracksMessageFormat, sel.Count);
        DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmRemoveTrackTitle,
            msg,
            () =>
            {
                int n = PlaylistService.RemoveTracks(pl, sel);
                PlaylistService.ClearTrackSelection();
                if (n > 0)
                    StudioStageController.ShowToast(string.Format(Strings.ToastTracksRemovedUndoFormat, n));
            });
    }

    /// <summary>Removes selected tracks or the single track at <paramref name="fallbackIndex"/> after confirmation.</summary>
    public static void RemoveSelectedOrSingleTracks(int fallbackIndex)
    {
        if (StudioStageController.ActivePlaylist is not { } pl) return;
        if (PlaylistService.SelectedTracks.Count > 1)
        {
            List<TrackItem> sel = PlaylistService.SelectedTracks.ToList();
            DestructiveActionGuard.RequestConfirmed(
                Strings.ConfirmRemoveTrackTitle,
                string.Format(Strings.ConfirmRemoveTracksMessageFormat, sel.Count),
                () =>
                {
                    int n = PlaylistService.RemoveTracks(pl, sel);
                    StudioStageController.ShowToast(string.Format(Strings.ToastTracksRemovedUndoFormat, n));
                });
        }
        else if (fallbackIndex >= 0 && fallbackIndex < pl.TrackCount)
        {
            TrackItem[] snap = pl.GetTracksSnapshot();
            string title = fallbackIndex < snap.Length ? snap[fallbackIndex].DisplayTitle : pl.Name;
            DestructiveActionGuard.RequestConfirmed(
                Strings.ConfirmRemoveTrackTitle,
                string.Format(Strings.ConfirmRemoveTrackMessageFormat, title),
                () => PlaylistService.RemoveTrackAt(pl, fallbackIndex));
        }
    }

    /// <summary>Removes one track by original index from the active playlist after confirmation.</summary>
    public static void RemoveTrackFromActive(int index)
    {
        if (StudioStageController.ActivePlaylist is not { } pl || index < 0 || index >= pl.TrackCount) return;
        TrackItem[] snap = pl.GetTracksSnapshot();
        string title = index < snap.Length ? snap[index].DisplayTitle : pl.Name;
        DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmRemoveTrackTitle,
            string.Format(Strings.ConfirmRemoveTrackMessageFormat, title),
            () => PlaylistService.RemoveTrackAt(pl, index));
    }

    /// <summary>Opens note editing for one or multiple selected tracks.</summary>
    public static void EditNoteForSelectedTracks()
    {
        List<TrackItem> sel = PlaylistService.SelectedTracks.ToList();
        if (sel.Count > 1)
            DialogWindowState.OpenBatchTrackNoteDialog(sel);
        else if (sel.Count == 1)
            StartEditTrackNote(sel[0]);
    }

    /// <summary>Toggles the playing/selected track or multi-selection in <paramref name="target"/>.</summary>
    public static void ToggleCurrentTrackInPlaylist(PlaylistDocument target)
    {
        if (PlaylistService.SelectedTracks.Count > 1)
        {
            List<TrackItem> batch = PlaylistService.SelectedTracks.ToList();
            int addedCount = PlaylistService.AddTracks(target, batch);
            StudioStageController.ShowToast(addedCount > 0
                ? string.Format(Strings.ToastSelectedAddedToTargetFormat, addedCount, target.Name)
                : string.Format(Strings.ToastSelectedAlreadyInPlFormat, target.Name));
            return;
        }
        TrackItem? candidate = AudioEngine.CurrentTrack ?? StudioStageController.SelectedTrack;
        if (candidate is null) { StudioStageController.ShowToast(Strings.ToastPickOrPlayTrackFirst); return; }
        bool added = PlaylistService.ToggleTrackInPlaylist(target, candidate);
        StudioStageController.ShowToast(added ? $"'{candidate.DisplayTitle}' → {target.Name}" : string.Format(Strings.ToastTrackRemovedFromTargetFormat, candidate.DisplayTitle, target.Name));
    }

    /// <summary>Toggles membership of a specific track inside <paramref name="target"/>.</summary>
    public static void ToggleSpecificTrackInPlaylist(TrackItem track, PlaylistDocument target)
    {
        bool added = PlaylistService.ToggleTrackInPlaylist(target, track);
        Log($"Track playlist membership toggled; file='{track.FileName}'; playlist='{target.Name}'; added={added}", isRun: IsLogEnabled);
        StudioStageController.ShowToast(added ? $"'{track.DisplayTitle}' → {target.Name}" : string.Format(Strings.ToastTrackRemovedFromTargetFormat, track.DisplayTitle, target.Name));
    }

    /// <summary>Adds the current or selected track to <paramref name="target"/>.</summary>
    public static void QuickAddCurrentToPlaylist(PlaylistDocument target)
    {
        TrackItem? candidate = AudioEngine.CurrentTrack ?? StudioStageController.SelectedTrack;
        if (candidate is null) { StudioStageController.ShowToast(Strings.ToastPickOrPlayTrackFirst); return; }
        AddSpecificTrackToPlaylist(candidate, target);
    }

    /// <summary>Adds <paramref name="track"/> to <paramref name="target"/> and shows feedback toast.</summary>
    public static void AddSpecificTrackToPlaylist(TrackItem track, PlaylistDocument target)
    {
        bool added = PlaylistService.AddTrack(target, track);
        StudioStageController.ShowToast(added ? $"'{track.DisplayTitle}' → {target.Name}" : string.Format(Strings.ToastAlreadyInPlaylist, target.Name));
    }

    /// <summary>Moves tracks from the active playlist to <paramref name="target"/> after confirmation.</summary>
    public static void MoveTracksToAnotherPlaylist(List<TrackItem> tracks, int fallbackIndex, PlaylistDocument target)
    {
        PlaylistDocument? active = StudioStageController.ActivePlaylist;
        if (active is null || ReferenceEquals(active, target) || tracks.Count == 0) return;
        List<TrackItem> snapshot = tracks.ToList();
        string msg = snapshot.Count > 1
            ? string.Format(Strings.ConfirmRemoveTracksMessageFormat, snapshot.Count)
            : string.Format(Strings.ConfirmRemoveTrackMessageFormat, snapshot[0].DisplayTitle);
        DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmRemoveTrackTitle,
            msg,
            () =>
            {
                PlaylistService.AddTracks(target, snapshot, preventDuplicates: true);
                if (snapshot.Count > 1)
                    PlaylistService.RemoveTracks(active, snapshot);
                else if (fallbackIndex >= 0 && fallbackIndex < active.TrackCount)
                    PlaylistService.RemoveTrackAt(active, fallbackIndex);
                StudioStageController.ShowToast(snapshot.Count > 1
                    ? string.Format(Strings.ToastTracksMovedCountFormat, snapshot.Count, target.Name)
                    : string.Format(Strings.ToastSingleTrackMovedFormat, snapshot[0].DisplayTitle, target.Name));
            });
    }

    /// <summary>Handles click, Ctrl toggle, Shift range, and Alt Inspector on a track row.</summary>
    public static void OnTrackRowClick(MouseEventArgs e, TrackItem track)
    {
        if (e.AltKey) { StudioStageController.OpenTrackInspector(track); return; }
        if (e.CtrlKey) PlaylistService.ToggleTrackSelection(track);
        else if (e.ShiftKey) PlaylistService.SelectTrackRange(StudioStageController.FilteredTracks, track);
        else PlaylistService.SetSelectedTrack(track);
    }

    /// <summary>Plays a track or queues it next (Shift) on double-click.</summary>
    public static Task OnTrackRowDblClickAsync(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            AudioEngine.PlayNextInQueue(track);
            StudioStageController.ShowToast(string.Format(Strings.ToastPlayNextFormat, track.DisplayTitle));
            return Task.CompletedTask;
        }
        return StudioAudioController.PlayTrackFromActivePlaylistAsync(track);
    }

    /// <summary>Queues a track next or at end (Shift) when middle-clicked.</summary>
    public static void OnTrackRowAuxClick(MouseEventArgs e, TrackItem track)
    {
        if (e.Button != 1) return;
        if (e.ShiftKey)
        {
            AudioEngine.EnqueueUpNext(track);
            StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedEndFormat, track.DisplayTitle));
            return;
        }
        AudioEngine.PlayNextInQueue(track);
        StudioStageController.ShowToast(string.Format(Strings.ToastPlayNextFormat, track.DisplayTitle));
    }

    /// <summary>Moves a track row within the active playlist.</summary>
    public static void MoveTrackInActive(int fromIdx, int toIdx)
    {
        if (StudioStageController.ActivePlaylist is { } pl)
            PlaylistService.MoveTrack(pl, fromIdx, toIdx);
    }

    /// <summary>Moves the selected track up or down by <paramref name="delta"/> positions.</summary>
    public static void MoveSelectedTrackBy(int delta)
    {
        PlaylistDocument? active = StudioStageController.ActivePlaylist;
        TrackItem? sel = StudioStageController.SelectedTrack;
        if (active is null || sel is null) return;
        TrackItem[] snap = active.GetTracksSnapshot();
        if (snap.Length < 2) return;
        int idx = Array.IndexOf(snap, sel);
        if (idx < 0) return;
        int target = Math.Clamp(idx + delta, 0, snap.Length - 1);
        if (target == idx) return;
        PlaylistService.MoveTrack(active, idx, target);
        StudioStageController.ShowToast(string.Format(delta < 0 ? Strings.ToastMovedUpFormat : Strings.ToastMovedDownFormat, target + 1));
    }

    /// <summary>Moves selected tracks to the top or bottom of the active playlist.</summary>
    public static void MoveSelectedTracksToEdge(bool toTop)
    {
        PlaylistDocument? active = StudioStageController.ActivePlaylist;
        if (active is null || active.TrackCount < 2) return;
        List<TrackItem> targets = PlaylistService.SelectedTracks.Count > 0
            ? PlaylistService.SelectedTracks.ToList()
            : (StudioStageController.SelectedTrack is { } sel ? [sel] : []);
        if (targets.Count == 0) return;
        if (PlaylistService.MoveTracksToEdge(active, targets, toTop))
            StudioStageController.ShowToast(toTop ? Strings.ToastMovedToTopUndo : Strings.ToastMovedToBottomUndo);
    }

    /// <summary>Steps selection up or down in the filtered list and requests scrolling into view.</summary>
    public static void StepSelectedTrack(int delta, bool extendSelection = false)
    {
        List<TrackItem> filtered = StudioStageController.FilteredTracks;
        if (filtered.Count == 0) return;
        int curIdx = StudioStageController.SelectedTrack is not null ? filtered.IndexOf(StudioStageController.SelectedTrack) : -1;
        int nextIdx = curIdx < 0
            ? (delta > 0 ? 0 : filtered.Count - 1)
            : Math.Clamp(curIdx + delta, 0, filtered.Count - 1);
        if (extendSelection)
            PlaylistService.SelectTrackRange(filtered, filtered[nextIdx]);
        else
            PlaylistService.SetSelectedTrack(filtered[nextIdx]);
        StudioStageController.RequestScrollTracksToIndex(nextIdx);
    }

    /// <summary>Removes the currently playing track from the active playlist and advances to the next track.</summary>
    public static async Task RemoveCurrentTrackAndPlayNextAsync()
    {
        TrackItem? cur = AudioEngine.CurrentTrack;
        PlaylistDocument? active = StudioStageController.ActivePlaylist;
        if (cur is null || active is null) return;
        TrackItem[] beforeSnap = active.GetTracksSnapshot();
        int idx = Array.FindIndex(beforeSnap, t =>
            string.Equals(t.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(cur.TrackGuid) && string.Equals(t.TrackGuid, cur.TrackGuid, StringComparison.OrdinalIgnoreCase)));
        if (idx < 0)
        {
            Log($"RemoveCurrentTrackAndPlayNext skipped; track '{cur.FileName}' is not in active playlist '{active.Name}'.", isRun: IsLogEnabled);
            StudioStageController.ShowToast(Strings.ToastPlayingTrackNotInActive);
            return;
        }
        string title = cur.DisplayTitle;
        await DestructiveActionGuard.RunConfirmedAsync(
            Strings.ConfirmRemoveTrackTitle,
            string.Format(Strings.ConfirmRemoveTrackMessageFormat, title),
            async () =>
            {
                PlaylistService.RemoveTrackAt(active, idx);
                TrackItem[] afterSnap = active.GetTracksSnapshot();
                Log($"Removed playing track from active playlist; track='{title}'; playlist='{active.Name}'; index={idx}; remainingCount={afterSnap.Length}", isRun: IsLogEnabled);
                StudioStageController.ShowToast(string.Format(Strings.ToastTrackRemovedUndoFormat, title));
                if (afterSnap.Length > 0)
                    await AudioEngine.PlayFromListAsync(afterSnap, afterSnap[Math.Clamp(idx, 0, afterSnap.Length - 1)]);
                else
                    AudioEngine.Stop();
            });
    }

    /// <summary>Plays a track and immediately jumps to its first bookmark.</summary>
    public static async Task PlayTrackAtFirstBookmarkAsync(TrackItem track)
    {
        await StudioAudioController.PlayTrackFromActivePlaylistAsync(track);
        if (track.Bookmarks.Count > 0)
        {
            TimeSpan sec = TimeSpan.FromSeconds(track.Bookmarks[0].Seconds);
            AudioEngine.Seek(sec);
            Log($"Jumped to first bookmark after track start; file='{track.FileName}'; label='{track.Bookmarks[0].Label}'; seconds={sec.TotalSeconds:F2}", isRun: IsLogEnabled);
            StudioStageController.ShowToast(string.Format(Strings.ToastBookmarkFormat, track.Bookmarks[0].Label));
        }
    }

    /// <summary>Plays a track and jumps to the specified bookmark position.</summary>
    public static async Task PlayTrackAtBookmarkAsync(TrackItem track, double seconds, string label)
    {
        await StudioAudioController.PlayTrackFromActivePlaylistAsync(track);
        AudioEngine.Seek(TimeSpan.FromSeconds(seconds));
        StudioStageController.ShowToast(string.Format(Strings.ToastBookmarkFormat, label));
    }

    /// <summary>Handles click or Shift+Click (A-B loop to next bookmark) on an Inspector bookmark chip.</summary>
    public static async Task OnInspectorBookmarkClickAsync(MouseEventArgs e, TrackItem tr, TrackCueBookmark bm)
    {
        if (e.ShiftKey)
        {
            bool isSame = AudioEngine.CurrentTrack is { } cur &&
                string.Equals(cur.FilePath, tr.FilePath, StringComparison.OrdinalIgnoreCase);
            if (!isSame)
                await StudioAudioController.PlayTrackFromActivePlaylistAsync(tr);
            List<TrackCueBookmark> ordered = tr.Bookmarks.OrderBy(b => b.Seconds).ToList();
            TrackCueBookmark? nextBm = ordered.FirstOrDefault(b => b.Seconds > bm.Seconds + 0.5);
            double endSec = nextBm?.Seconds ?? Math.Min(bm.Seconds + 10.0, AudioEngine.Duration.TotalSeconds > 1 ? AudioEngine.Duration.TotalSeconds : bm.Seconds + 10.0);
            if (endSec > bm.Seconds + 0.3)
            {
                AudioEngine.SetAbLoopRange(TimeSpan.FromSeconds(bm.Seconds), TimeSpan.FromSeconds(endSec));
                StudioStageController.ShowToast($"A-B: {TrackItem.FormatTime(TimeSpan.FromSeconds(bm.Seconds))} – {TrackItem.FormatTime(TimeSpan.FromSeconds(endSec))}");
                return;
            }
        }
        await PlayTrackAtBookmarkAsync(tr, bm.Seconds, bm.Label);
    }

    /// <summary>Creates a quick bookmark at the current playback position.</summary>
    public static void AddCurrentTrackBookmark()
    {
        TrackItem? cur = AudioEngine.CurrentTrack;
        if (cur is null || AudioEngine.Duration <= TimeSpan.Zero) return;
        TrackCueBookmark bm = PlaylistService.AddTrackBookmark(cur, AudioEngine.Position.TotalSeconds);
        StudioStageController.ShowToast(string.Format(Strings.ToastBookmarkAddedSimpleFormat, bm.Label));
    }

    /// <summary>Jumps to the previous or next cue bookmark on the playing track.</summary>
    public static void JumpToAdjacentBookmark(int direction)
    {
        TrackItem? cur = AudioEngine.CurrentTrack;
        if (cur is not { Bookmarks.Count: > 0 } || !AudioEngine.CanSeek)
        {
            StudioStageController.ShowToast(Strings.ToastNoBookmarksOnTrack);
            return;
        }
        double pos = AudioEngine.Position.TotalSeconds;
        List<TrackCueBookmark> sorted = cur.Bookmarks.OrderBy(b => b.Seconds).ToList();
        TrackCueBookmark target = direction > 0
            ? sorted.FirstOrDefault(b => b.Seconds > pos + 0.35) ?? sorted[0]
            : sorted.LastOrDefault(b => b.Seconds < pos - 1.25) ?? sorted[^1];
        AudioEngine.Seek(TimeSpan.FromSeconds(target.Seconds));
        StudioStageController.ShowToast(string.Format(Strings.ToastBookmarkFormat, target.Label));
    }

    /// <summary>Loops from <paramref name="bm"/> to the next bookmark or track end.</summary>
    public static async Task LoopFromBookmarkToNextAsync(TrackItem track, TrackCueBookmark bm)
    {
        if (AudioEngine.CurrentTrack is null || !string.Equals(AudioEngine.CurrentTrack.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase))
            await StudioAudioController.PlayTrackFromActivePlaylistAsync(track);

        double endSec = track.Bookmarks.OrderBy(b => b.Seconds).FirstOrDefault(b => b.Seconds > bm.Seconds + 0.3)?.Seconds
            ?? AudioEngine.Duration.TotalSeconds;
        TimeSpan start = TimeSpan.FromSeconds(bm.Seconds);
        TimeSpan end = TimeSpan.FromSeconds(endSec);
        if (AudioEngine.SetAbLoopRange(start, end))
        {
            AudioEngine.Seek(start);
            StudioStageController.ShowToast(string.Format(Strings.ToastAbLoopRangeFormat, TrackItem.FormatTime(start), TrackItem.FormatTime(end)));
        }
        else
        {
            StudioStageController.ShowToast(Strings.ToastAbLoopFailed);
        }
    }

    /// <summary>Saves the active A-B loop start and end as persistent bookmarks.</summary>
    public static void SaveAbLoopAsBookmarks(TrackItem track)
    {
        if (AudioEngine.LoopA is not { } a || AudioEngine.LoopB is not { } b) return;
        PlaylistService.AddTrackBookmark(track, a.TotalSeconds, string.Format(Strings.BookmarkAbStartFormat, TrackItem.FormatTime(a)));
        PlaylistService.AddTrackBookmark(track, b.TotalSeconds, string.Format(Strings.BookmarkAbEndFormat, TrackItem.FormatTime(b)));
        StudioStageController.ShowToast(string.Format(Strings.ToastAbSavedAs2BookmarksFormat, TrackItem.FormatTime(a), TrackItem.FormatTime(b)));
    }

    /// <summary>Steps subsong, tracker order, or cue bookmark depending on the active decoder.</summary>
    public static void StepContextualChapter(int delta)
    {
        if (AudioEngine.SubsongCount > 1 && AudioEngine.StepSubsong(delta))
        {
            StudioStageController.ShowToast(string.Format(Strings.ToastSubsongRatioFormat, AudioEngine.CurrentSubsong + 1, AudioEngine.SubsongCount));
            return;
        }
        if (AudioEngine.GetTrackerSnapshot() is { TotalOrders: > 1 })
        {
            StudioAudioController.StepTrackerOrder(delta);
            return;
        }
        JumpToAdjacentBookmark(delta);
    }

    /// <summary>Adjusts active subsong from mouse wheel input.</summary>
    public static void OnSubsongWheel(WheelEventArgs e)
    {
        if (AudioEngine.SubsongCount <= 1) return;
        AudioEngine.StepSubsong(e.DeltaY < 0 ? -1 : 1);
        StudioStageController.ShowToast(string.Format(Strings.ToastSubsongRatioFormat, AudioEngine.CurrentSubsong + 1, AudioEngine.SubsongCount));
    }

    /// <summary>Resets subsong to index 0 when middle-clicked.</summary>
    public static void OnSubsongAuxClick(MouseEventArgs e)
    {
        if (e.Button == 1 && AudioEngine.SubsongCount > 1 && AudioEngine.SelectSubsong(0))
            StudioStageController.ShowToast(string.Format(Strings.ToastSubsongRatioFormat, 1, AudioEngine.SubsongCount));
    }

    /// <summary>Sets per-track loudness trim in decibels.</summary>
    public static void SetTrackGainDb(TrackItem track, float db)
    {
        PlaylistService.SetTrackGain(track, db);
        StudioStageController.ShowToast(MathF.Abs(db) < 0.05f ? Strings.ToastTrackGainZero : string.Format(Strings.ToastTrackGainValueFormat, db));
    }

    /// <summary>Adjusts per-track loudness trim from mouse wheel input.</summary>
    public static void OnInspectorGainWheel(WheelEventArgs e, TrackItem track)
    {
        float step = e.DeltaY < 0 ? 0.5f : -0.5f;
        SetTrackGainDb(track, MathF.Round(Math.Clamp(track.GainDb + step, -12f, 12f) * 2f) / 2f);
    }

    /// <summary>Adjusts track star rating from mouse wheel input.</summary>
    public static void OnTrackRatingWheel(WheelEventArgs e, TrackItem track)
    {
        int next = Math.Clamp(track.Rating + (e.DeltaY < 0 ? 1 : -1), 0, 5);
        if (next == track.Rating) return;
        PlaylistService.SetTrackRating(track, next);
        StudioStageController.ShowToast(next > 0 ? string.Format(Strings.ToastRatingSetFormat, new string('★', next)) : Strings.ToastRatingCleared);
    }

    /// <summary>Steps inspected track from mouse wheel input over the Inspector header.</summary>
    public static void OnInspectorHeadWheel(WheelEventArgs e)
    {
        if (StudioStageController.FilteredTracks.Count < 2) return;
        StudioStageController.StepInspectedTrack(e.DeltaY < 0 ? -1 : +1);
    }

    /// <summary>Copies track name or technical summary (Shift) from the Inspector title.</summary>
    public static void OnInspectorTitleClick(MouseEventArgs e, TrackItem tr)
    {
        if (e.ShiftKey)
        {
            long sz = TrackSearchService.TryGetFileSize(tr);
            string szStr = sz >= 0 ? StudioStageController.FormatFileSize(sz) : Strings.StatusMissingWord;
            string brStr = sz >= 0 && tr.DurationSeconds > 1 ? $" · {(int)Math.Round(sz * 8.0 / tr.DurationSeconds / 1000.0)} kbps" : "";
            string guidStr = !string.IsNullOrEmpty(tr.TrackGuid) ? $" · {TrackIdentityService.FormatDelimitedGuid(tr.TrackGuid)}" : "";
            string artistStr = !string.IsNullOrWhiteSpace(tr.Artist) ? $" — {tr.Artist}" : "";
            WindowHostBridge.CopyTextToClipboard?.Invoke($"{tr.DisplayTitle}{artistStr} [{tr.FormatBadge} · {tr.FormattedDuration} · {szStr}{brStr}{guidStr}] — {tr.FilePath}");
            StudioStageController.ShowToast(Strings.ToastTechSummaryCopied);
            return;
        }
        CopyTrackNamesToClipboard([tr]);
    }

    /// <summary>Verifies or stamps a GUID on disk when middle-clicking a GUID chip.</summary>
    public static void OnGuidChipAuxClick(MouseEventArgs e, TrackItem track)
    {
        if (e.Button != 1 || !File.Exists(track.FilePath)) return;
        string? g = TrackIdentityService.EnsureTrackGuid(track, writeCommentTag: false);
        StudioStageController.ShowToast(!string.IsNullOrEmpty(g) ? string.Format(Strings.ToastGuidVerifiedShortFormat, g[..8]) : Strings.ToastGuidStampFailed);
    }

    /// <summary>Restamps the inspected track GUID and refreshes diagnostics.</summary>
    public static void RestampSpecificTrack(TrackItem track)
    {
        StudioStageController.InspectedTrack = track;
        bool isPlayingNow = AudioEngine.CurrentTrack is not null &&
            string.Equals(AudioEngine.CurrentTrack.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase);
        string? g = TrackIdentityService.EnsureTrackGuid(track, writeCommentTag: !isPlayingNow);
        StudioStageController.InspectedGuidDiag = TrackIdentityService.InspectFileGuidStatus(track.FilePath);
        string shortGuid = !string.IsNullOrEmpty(g) ? (g.Length > 8 ? g[..8] : g) : string.Empty;
        StudioStageController.ShowToast(shortGuid.Length > 0 ? string.Format(Strings.ToastGuidVerifiedShortFormat, shortGuid) : Strings.ToastGuidStampFailed);
        StudioStageController.NotifyInspectedTrackChanged();
    }

    /// <summary>Re-reads tags and disk summary for the inspected track.</summary>
    public static void RefreshSpecificTrackMetadata(TrackItem track)
    {
        StudioStageController.InspectedTrack = track;
        if (!File.Exists(track.FilePath)) { StudioStageController.ShowToast(Strings.ToastFileMissingOnDisk); return; }
        bool updated = PlaylistService.RefreshSingleTrackMetadata(track);
        StudioStageController.InspectedFileSummary = StudioStageController.BuildInspectedFileSummary(track);
        StudioStageController.InspectedGuidDiag = TrackIdentityService.InspectFileGuidStatus(track.FilePath);
        StudioStageController.ShowToast(updated ? Strings.ToastTrackTagsRefreshed : Strings.ToastNoNewTagInfo);
        StudioStageController.NotifyInspectedTrackChanged();
        StudioStageController.NotifyStageStateChanged();
    }

    /// <summary>Filters by gain or opens Inspector on gain badge click.</summary>
    public static void OnGainBadgeClick(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            StudioStageController.SearchQuery = string.Equals(StudioStageController.SearchQuery.Trim(), "has:gain", StringComparison.OrdinalIgnoreCase) ? string.Empty : "has:gain";
            StudioStageController.ShowToast(string.IsNullOrEmpty(StudioStageController.SearchQuery) ? Strings.ToastFiltersCleared : Strings.ToastFilterHasGain);
            return;
        }
        StudioStageController.OpenTrackInspector(track);
    }

    /// <summary>Enqueues or plays-next (Shift) from the Inspector queue button.</summary>
    public static void OnInspectorQueueClick(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey)
        {
            AudioEngine.PlayNextInQueue(track);
            StudioStageController.ShowToast(string.Format(Strings.ToastPlayNextFormat, track.DisplayTitle));
            return;
        }
        AudioEngine.EnqueueUpNext(track);
        StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedFormat, track.DisplayTitle));
    }

    /// <summary>Toggles membership or activates a playlist (Shift) from an Inspector playlist chip.</summary>
    public static void OnInspectorPlaylistChipClick(MouseEventArgs e, PlaylistDocument pl, TrackItem track, bool isMember)
    {
        if (e.ShiftKey) { PlaylistService.SetActivePlaylist(pl); return; }
        if (isMember)
        {
            TrackItem[] snap = pl.GetTracksSnapshot();
            int idx = Array.FindIndex(snap, t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(track.TrackGuid) && string.Equals(t.TrackGuid, track.TrackGuid, StringComparison.OrdinalIgnoreCase)));
            if (idx >= 0)
            {
                PlaylistService.RemoveTrackAt(pl, idx);
                StudioStageController.ShowToast(string.Format(Strings.ToastRemovedFromPlaylistNameFormat, pl.Name));
            }
        }
        else
        {
            PlaylistService.AddTrack(pl, track);
            StudioStageController.ShowToast(string.Format(Strings.ToastAddedToPlaylistNameFormat, pl.Name));
        }
    }

    /// <summary>Filters by folder or creates a playlist for that folder (Shift) from Inspector.</summary>
    public static void OnInspectorFolderClick(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey) { CreatePlaylistFromSameFolder(track); return; }
        string fld = track.FolderName.Trim();
        if (fld.Length == 0) return;
        ClearTrackFilters();
        StudioStageController.SearchQuery = "folder:" + fld;
        StudioStageController.ShowToast(string.Format(Strings.ToastFolderFilterFormat, fld));
    }
    #endregion

    #region Search, Filters, Tags & Sorting
    /// <summary>Updates the track search query and refreshes filtered rows.</summary>
    public static void OnSearchChanged(string value)
    {
        StudioStageController.SearchQuery = value ?? string.Empty;
        StudioStageController.RefreshFilteredTracks();
        StudioStageController.NotifyStageStateChanged();
    }

    /// <summary>Recalls the most recent search query on double-click of an empty search box.</summary>
    public static void OnTrackSearchDblClick()
    {
        if (!string.IsNullOrEmpty(StudioStageController.SearchQuery)) return;
        IReadOnlyList<string> recent = PlaylistService.RecentSearches;
        if (recent.Count == 0) return;
        _recentSearchCursor = 0;
        StudioStageController.SearchQuery = recent[0];
        PlaylistService.SetTrackSearchQuery(recent[0]);
        StudioStageController.RefreshFilteredTracks();
    }

    /// <summary>Handles history browsing, clearing, playing, enqueuing (Ctrl), or saving results (Shift) in the search box.</summary>
    public static async Task OnTrackSearchKeyDown(KeyboardEventArgs e)
    {
        if (e.Key is "ArrowUp" or "ArrowDown")
        {
            IReadOnlyList<string> recent = PlaylistService.RecentSearches;
            if (recent.Count == 0) return;
            _recentSearchCursor = e.Key == "ArrowUp"
                ? Math.Min(_recentSearchCursor + 1, recent.Count - 1)
                : (_recentSearchCursor <= 0 ? -1 : _recentSearchCursor - 1);
            string nextQuery = _recentSearchCursor >= 0 ? recent[_recentSearchCursor] : string.Empty;
            StudioStageController.SearchQuery = nextQuery;
            PlaylistService.SetTrackSearchQuery(nextQuery);
            StudioStageController.RefreshFilteredTracks();
            return;
        }
        if (e.Key == "Escape")
        {
            _recentSearchCursor = -1;
            if (!string.IsNullOrEmpty(StudioStageController.SearchQuery))
            {
                PlaylistService.RecordRecentSearch(StudioStageController.SearchQuery);
                OnSearchChanged(string.Empty);
            }
            return;
        }
        if (e.Key == "Enter")
        {
            _recentSearchCursor = -1;
            PlaylistService.RecordRecentSearch(StudioStageController.SearchQuery);
            if (e.ShiftKey && StudioStageController.FilteredTracks.Count > 0)
            {
                CreatePlaylistFromFilteredTracks();
                return;
            }
            if (e.CtrlKey && StudioStageController.FilteredTracks.Count > 0)
            {
                AudioEngine.EnqueueUpNextRange(StudioStageController.FilteredTracks);
                StudioStageController.ShowToast(string.Format(Strings.ToastSearchResultsEnqueuedFormat, StudioStageController.FilteredTracks.Count));
                return;
            }
            TrackItem? first = StudioStageController.FilteredTracks.FirstOrDefault(static t => !t.IsMissing)
                ?? StudioStageController.FilteredTracks.FirstOrDefault();
            if (first is not null)
                await StudioAudioController.PlayTrackFromActivePlaylistAsync(first);
        }
    }

    /// <summary>Toggles a smart search operator token inside the search query.</summary>
    public static void AppendSearchOperator(string op)
    {
        List<string> tokens = StudioStageController.SearchQuery.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        int existingIdx = tokens.FindIndex(t => string.Equals(t, op, StringComparison.OrdinalIgnoreCase));
        if (existingIdx >= 0) tokens.RemoveAt(existingIdx);
        else tokens.Add(op);
        StudioStageController.SearchQuery = string.Join(' ', tokens);
        PlaylistService.RecordRecentSearch(StudioStageController.SearchQuery);
        StudioStageController.ShowToast(string.IsNullOrEmpty(StudioStageController.SearchQuery)
            ? Strings.ToastSearchCleared
            : string.Format(Strings.ToastFilterQueryFormat, StudioStageController.SearchQuery));
    }

    /// <summary>Sets the active category filter.</summary>
    public static void SetCategoryFilter(AudioFormatCategory? category) => PlaylistService.SetTrackCategoryFilter(category);

    /// <summary>Toggles the specified format category filter.</summary>
    public static void ToggleCategoryFilter(AudioFormatCategory category)
    {
        if (StudioStageController.ActiveCategoryFilter == category) ClearTrackFilters();
        else SetCategoryFilter(category);
    }

    /// <summary>Toggles the minimum star rating filter token.</summary>
    public static void ToggleRatingFilter(int rating)
    {
        string tok = $"r>={rating}";
        StudioStageController.SearchQuery = string.Equals(StudioStageController.SearchQuery.Trim(), tok, StringComparison.OrdinalIgnoreCase) ? string.Empty : tok;
        StudioStageController.ShowToast(string.IsNullOrEmpty(StudioStageController.SearchQuery) ? Strings.ToastRatingFilterCleared : string.Format(Strings.ToastRatingFilterFormat, rating));
    }

    /// <summary>Sets the missing-tracks-only filter flag.</summary>
    public static void SetMissingOnlyFilter(bool on) => PlaylistService.SetTrackMissingOnlyFilter(on);

    /// <summary>Sets the 4+ star high-rated filter flag.</summary>
    public static void SetHighRatedOnlyFilter(bool on) => PlaylistService.SetTrackHighRatedOnlyFilter(on);

    /// <summary>Clears structured track filters.</summary>
    public static void ClearTrackFilters() => PlaylistService.ClearTrackFilters();

    /// <summary>Filters by artist or creates an artist playlist (Shift).</summary>
    public static void OnTrackArtistClick(MouseEventArgs e, string artist)
    {
        if (e.ShiftKey) { CreatePlaylistFromSameArtist(artist); return; }
        string a = artist.Trim();
        if (a.Length == 0) return;
        StudioStageController.SearchQuery = string.Equals(StudioStageController.SearchQuery.Trim(), a, StringComparison.OrdinalIgnoreCase) ? string.Empty : a;
        StudioStageController.ShowToast(string.IsNullOrEmpty(StudioStageController.SearchQuery) ? Strings.ToastArtistFilterCleared : string.Format(Strings.ToastArtistFilterFormat, a));
    }

    /// <summary>Filters by folder or creates a folder playlist (Shift).</summary>
    public static void OnTrackFolderClick(MouseEventArgs e, TrackItem track)
    {
        if (e.ShiftKey) { CreatePlaylistFromSameFolder(track); return; }
        string fld = track.FolderName.Trim();
        if (fld.Length == 0) return;
        StudioStageController.SearchQuery = string.Equals(StudioStageController.SearchQuery.Trim(), fld, StringComparison.OrdinalIgnoreCase) ? string.Empty : fld;
        StudioStageController.ShowToast(string.IsNullOrEmpty(StudioStageController.SearchQuery) ? Strings.ToastFolderFilterCleared : string.Format(Strings.ToastFolderFilterFormat, fld));
    }

    /// <summary>Filters by category, extension (Shift), or creates an extension playlist (Alt).</summary>
    public static void OnFormatBadgeClick(MouseEventArgs e, TrackItem track)
    {
        if (e.AltKey && !string.IsNullOrWhiteSpace(track.Extension)) { CreatePlaylistFromSameExtension(track.Extension); return; }
        if (e.ShiftKey)
        {
            string tok = "fmt:" + track.Extension.TrimStart('.').ToLowerInvariant();
            StudioStageController.SearchQuery = string.Equals(StudioStageController.SearchQuery.Trim(), tok, StringComparison.OrdinalIgnoreCase) ? string.Empty : tok;
            StudioStageController.ShowToast(string.IsNullOrEmpty(StudioStageController.SearchQuery) ? Strings.ToastExtFilterCleared : string.Format(Strings.ToastExtFilterFormat, track.FormatBadge));
            return;
        }
        ToggleCategoryFilter(track.Category);
    }

    /// <summary>Filters by hashtag or creates a hashtag playlist (Shift).</summary>
    public static void OnNoteTagClick(MouseEventArgs e, string note)
    {
        if (e.ShiftKey) { CreatePlaylistFromHashTag(note); return; }
        ToggleNoteTagFilter(note);
    }

    /// <summary>Toggles a hashtag search token derived from <paramref name="note"/>.</summary>
    public static void ToggleNoteTagFilter(string note)
    {
        string token = note.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(static w => w.StartsWith('#') && w.Length > 1) ?? note.Trim();
        if (token.Length == 0) return;
        StudioStageController.SearchQuery = string.Equals(StudioStageController.SearchQuery.Trim(), token, StringComparison.OrdinalIgnoreCase) ? string.Empty : token;
        StudioStageController.RefreshFilteredTracks();
    }

    /// <summary>Applies non-destructive view sorting for the clicked Tracks table column.</summary>
    public static void SortActiveByColumn(string col)
    {
        if (StudioStageController.ActivePlaylist is null) return;
        if (col == "index")
        {
            StudioStageController.ActiveTrackSortKey = string.Empty;
            StudioStageController.RefreshFilteredTracks(force: true);
            StudioStageController.NotifyStageStateChanged();
            return;
        }

        string cur = StudioStageController.ActiveTrackSortKey;
        string key = col switch
        {
            "trackNo" => cur == "trackNo-asc" ? "trackNo-desc" : "trackNo-asc",
            "title" => cur == "title-asc" ? "title-desc" : "title-asc",
            "artist" => cur == "artist" ? "artist-desc" : "artist",
            "album" => cur == "album-asc" ? "album-desc" : "album-asc",
            "folder" => cur == "folder" ? "folder-desc" : "folder",
            "year" => cur == "year-desc" ? "year-asc" : "year-desc",
            "added" or "date" => cur == "added-desc" ? "added-asc" : "added-desc",
            "format" => cur == "format" ? "format-desc" : "format",
            "category" => cur == "category" ? "category-desc" : "category",
            "duration" => cur == "duration" ? "duration-asc" : "duration",
            "bitrate" => cur == "bitrate-desc" ? "bitrate-asc" : "bitrate-desc",
            "size" => cur == "size-desc" ? "size-asc" : "size-desc",
            "rating" => cur == "rating" ? "rating-asc" : "rating",
            "plays" => cur == "plays" ? "plays-asc" : "plays",
            _ => string.Empty
        };

        StudioStageController.ActiveTrackSortKey = key;
        StudioStageController.RefreshFilteredTracks(force: true);
        StudioStageController.NotifyStageStateChanged();
    }

    /// <summary>Returns the top 8 hashtags found across all playlists (cached by playlist revision).</summary>
    public static List<(string Tag, int Count)> ExtractAllLibraryHashTags()
    {
        long rev = PlaylistService.PlaylistsRevision;
        if (_cachedLibraryHashTagsRevision == rev)
            return _cachedLibraryHashTags;

        Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> seenTracks = new(StringComparer.OrdinalIgnoreCase);
        foreach (PlaylistDocument pl in PlaylistService.Playlists)
        {
            foreach (TrackItem t in pl.GetTracksSnapshot())
            {
                if (!seenTracks.Add(t.FilePath)) continue;
                foreach (string word in TrackSearchService.ExtractHashTags(t.Note))
                    counts[word] = counts.TryGetValue(word, out int c) ? c + 1 : 1;
            }
        }
        List<(string Tag, int Count)> computed = counts.OrderByDescending(static kv => kv.Value).ThenBy(static kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(8).Select(static kv => (kv.Key, kv.Value)).ToList();
        _cachedLibraryHashTags = computed;
        _cachedLibraryHashTagsRevision = rev;
        return computed;
    }

    /// <summary>Returns the top 8 hashtags within a single playlist.</summary>
    public static List<(string Tag, int Count)> ExtractTopHashTags(PlaylistDocument? pl)
    {
        if (pl is null || pl.TrackCount == 0) return [];
        Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
        foreach (TrackItem t in pl.GetTracksSnapshot())
        {
            foreach (string word in TrackSearchService.ExtractHashTags(t.Note))
                counts[word] = counts.TryGetValue(word, out int c) ? c + 1 : 1;
        }
        return counts.OrderByDescending(static kv => kv.Value).ThenBy(static kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(8).Select(static kv => (kv.Key, kv.Value)).ToList();
    }

    /// <summary>Filters session playback history entries using <see cref="StudioStageController.HistorySearchQuery"/>.</summary>
    public static IEnumerable<AudioEngine.PlaybackHistoryEntry> GetFilteredHistoryEntries()
    {
        string q = StudioStageController.HistorySearchQuery.Trim();
        if (q.Length == 0) return AudioEngine.HistoryEntries;
        return AudioEngine.HistoryEntries.Where(e =>
            e.Track.DisplayTitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            (e.Track.Artist?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
            e.Track.FormatBadge.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Handles Escape or Enter inside the History search input.</summary>
    public static async Task OnHistorySearchKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") { StudioStageController.ClosePanelWindow(LayoutService.PanelHistory); return; }
        if (e.Key == "Enter")
        {
            AudioEngine.PlaybackHistoryEntry? first = GetFilteredHistoryEntries().FirstOrDefault();
            if (first is not null)
                await AudioEngine.PlayTrackAsync(first.Track);
        }
    }

    /// <summary>Handles Escape fallback precedence across menus, dialogs, ephemeral windows, selection, and filters.</summary>
    public static void HandleEscapeKey()
    {
        if (StudioContextMenuService.Active is not null) { StudioContextMenuService.Dismiss(); return; }
        if (StudioStageController.IsWindowOpen(LayoutService.PanelDialog)) { DialogWindowState.CloseCompactDialog(); return; }
        if (StudioStageController.IsWindowOpen(LayoutService.PanelPalette)) { StudioStageController.ClosePanelWindow(LayoutService.PanelPalette); return; }
        foreach (string eph in new[] { LayoutService.PanelNotes, LayoutService.PanelShortcuts, LayoutService.PanelPlaylistStats, LayoutService.PanelLibraryStats, LayoutService.PanelQueue, LayoutService.PanelHistory, LayoutService.PanelButtonFactory })
        {
            if (StudioStageController.IsWindowOpen(eph))
            {
                StudioStageController.ClosePanelWindow(eph);
                return;
            }
        }
        if (PlaylistService.SelectedTracks.Count > 1) { PlaylistService.ClearTrackSelection(); return; }
        if (StudioStageController.HasActiveTrackFilter || !string.IsNullOrWhiteSpace(StudioStageController.SearchQuery))
        {
            ClearTrackFilters();
            StudioStageController.SearchQuery = string.Empty;
            StudioStageController.ShowToast(Strings.ToastFiltersCleared);
            return;
        }
        PlaylistService.ClearTrackSelection();
    }
    #endregion

    #region Curation, Undo/Redo, Stats Jumps & Clipboard
    /// <summary>Undoes the last playlist mutation.</summary>
    public static void UndoLastPlaylistAction()
    {
        string? undone = PlaylistService.UndoLastAction();
        StudioStageController.ShowToast(undone is not null ? string.Format(Strings.ToastUndoneFormat, undone) : Strings.ToastNothingToUndo);
    }

    /// <summary>Redoes the last undone playlist mutation.</summary>
    public static void RedoLastPlaylistAction()
    {
        string? redone = PlaylistService.RedoLastAction();
        StudioStageController.ShowToast(redone is not null ? string.Format(Strings.ToastRedoneFormat, redone) : Strings.ToastNothingToRedo);
    }

    /// <summary>Permanently shuffles track order in the active playlist.</summary>
    public static async Task ShuffleActivePlaylistOrderAsync()
    {
        if (StudioStageController.ActivePlaylist is not { } pl || pl.TrackCount < 2)
            return;
        await PlaylistService.SortTracksAsync(pl, "shuffle");
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(Strings.ToastListShuffledUndo));
    }

    /// <summary>Permanently reverses track order in the active playlist.</summary>
    public static Task ReverseActivePlaylistAsync() =>
        StudioStageController.ActivePlaylist is { } ap
            ? StudioStageController.RunUiBoundaryAsync("ReversePlaylist", async () =>
            {
                await PlaylistService.SortTracksAsync(ap, "reverse");
                StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistReversedFormat, ap.Name)));
            })
            : Task.CompletedTask;

    /// <summary>Removes duplicate tracks in the active playlist.</summary>
    public static void DeduplicateActivePlaylist() => _ = DeduplicateActivePlaylistAsync();

    /// <summary>Asynchronously removes duplicate tracks in the active playlist after confirmation.</summary>
    public static Task DeduplicateActivePlaylistAsync()
    {
        if (StudioStageController.ActivePlaylist is not { } pl) return Task.CompletedTask;
        return DestructiveActionGuard.RunConfirmedAsync(
            Strings.ConfirmRemoveTrackTitle,
            Strings.ConfirmDeduplicateMessage,
            () => StudioStageController.RunUiBoundaryAsync("DeduplicateActivePlaylist", async () =>
            {
                int removed = await PlaylistService.RemoveDuplicatesAsync(pl);
                StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(removed > 0 ? string.Format(Strings.ToastDuplicatesRemovedCountFormat, removed) : Strings.ToastNoDuplicates));
            }));
    }

    /// <summary>Removes duplicate tracks across all playlists after confirmation.</summary>
    public static void DeduplicateAllPlaylists() => _ = DeduplicateAllPlaylistsAsync();

    /// <summary>Asynchronously removes duplicate tracks across all playlists after confirmation.</summary>
    public static Task DeduplicateAllPlaylistsAsync() => DestructiveActionGuard.RunConfirmedAsync(
        Strings.ConfirmRemoveTrackTitle,
        Strings.ConfirmDeduplicateMessage,
        () => StudioStageController.RunUiBoundaryAsync("DeduplicateAllPlaylists", async () =>
        {
            (int lists, int total) = await PlaylistService.RemoveDuplicatesAllPlaylistsAsync();
            StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(total > 0 ? string.Format(Strings.ToastDedupAllDoneFormat, lists, total) : Strings.ToastNoDuplicatesInAnyPlaylist));
        }));

    /// <summary>Removes missing tracks across all playlists after confirmation.</summary>
    public static void RemoveMissingAllPlaylists() => _ = RemoveMissingAllPlaylistsAsync();

    /// <summary>Asynchronously removes missing tracks across all playlists after confirmation.</summary>
    public static Task RemoveMissingAllPlaylistsAsync() => DestructiveActionGuard.RunConfirmedAsync(
        Strings.ConfirmRemoveTrackTitle,
        Strings.ConfirmRemoveMissingMessage,
        () => StudioStageController.RunUiBoundaryAsync("RemoveMissingAllPlaylists", async () =>
        {
            (int lists, int total) = await PlaylistService.RemoveMissingAllPlaylistsAsync();
            StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(total > 0 ? string.Format(Strings.ToastRemoveMissingAllDoneFormat, lists, total) : Strings.ToastNoMissingInAnyPlaylist));
        }));

    /// <summary>Creates a new playlist from the currently visible filtered tracks.</summary>
    public static void CreatePlaylistFromFilteredTracks()
    {
        List<TrackItem> filtered = StudioStageController.FilteredTracks;
        if (filtered.Count == 0) return;
        string suffix = !string.IsNullOrWhiteSpace(StudioStageController.SearchQuery)
            ? StudioStageController.SearchQuery.Trim()
            : (StudioStageController.HasActiveTrackFilter ? StudioStageController.ActiveTrackFilterLabel : Strings.FilteredPlaylistDefaultSuffix);
        string name = $"{StudioStageController.ActivePlaylist?.Name ?? Strings.FilteredPlaylistDefaultBase} ({suffix})";
        PlaylistDocument created = PlaylistService.CreatePlaylistFromTracks(name, filtered.ToList());
        PlaylistService.SetActivePlaylist(created);
        Log($"Created playlist from filtered tracks; name='{created.Name}'; trackCount={created.TrackCount}; query='{StudioStageController.SearchQuery}'", isRun: IsLogEnabled);
        ClearTrackFilters();
        StudioStageController.SearchQuery = string.Empty;
        StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
    }

    /// <summary>Creates a new playlist from currently selected tracks.</summary>
    public static void CreatePlaylistFromSelectedTracks()
    {
        List<TrackItem> list = PlaylistService.SelectedTracks.ToList();
        if (list.Count == 0) return;
        string baseName = StudioStageController.ActivePlaylist is not null
            ? string.Format(Strings.SelectionPlaylistSuffixFormat, StudioStageController.ActivePlaylist.Name)
            : Strings.NewSelectionDefaultName;
        PlaylistDocument created = PlaylistService.CreatePlaylistFromTracks(baseName, list);
        PlaylistService.SetActivePlaylist(created);
        StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, list.Count));
    }

    /// <summary>Creates a new playlist from selected tracks and removes them from the active playlist after confirmation.</summary>
    public static void MoveSelectedTracksToNewPlaylist(List<TrackItem>? explicitTracks = null)
    {
        PlaylistDocument? source = StudioStageController.ActivePlaylist;
        if (source is null) return;
        List<TrackItem> list = explicitTracks ?? PlaylistService.SelectedTracks.ToList();
        if (list.Count == 0) return;
        string msg = list.Count == 1
            ? string.Format(Strings.ConfirmRemoveTrackMessageFormat, list[0].DisplayTitle)
            : string.Format(Strings.ConfirmRemoveTracksMessageFormat, list.Count);
        DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmRemoveTrackTitle,
            msg,
            () =>
            {
                PlaylistDocument created = PlaylistService.CreatePlaylistFromTracks(string.Format(Strings.MovedPlaylistSuffixFormat, source.Name), list);
                int removed = PlaylistService.RemoveTracks(source, list);
                PlaylistService.SetActivePlaylist(created);
                StudioStageController.ShowToast(string.Format(Strings.ToastMovedToNewPlaylistFormat, created.Name, removed, source.Name));
            });
    }

    /// <summary>Creates a playlist containing all tracks from the same folder as <paramref name="track"/>.</summary>
    public static void CreatePlaylistFromSameFolder(TrackItem track)
    {
        string? dir = Path.GetDirectoryName(track.FilePath);
        if (string.IsNullOrWhiteSpace(dir)) return;
        TrackItem[] source = StudioStageController.ActivePlaylist?.GetTracksSnapshot() ?? [];
        List<TrackItem> matches = source.Where(t => string.Equals(Path.GetDirectoryName(t.FilePath), dir, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0) matches.Add(track);
        string plName = string.IsNullOrWhiteSpace(track.FolderName) ? Strings.FolderSelectionDefaultName : track.FolderName;
        PlaylistDocument created = PlaylistService.CreatePlaylist(plName);
        int added = PlaylistService.AddTracks(created, matches);
        PlaylistService.SetActivePlaylist(created);
        StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, added));
    }

    /// <summary>Creates a playlist collecting all tracks matching <paramref name="artist"/> across playlists.</summary>
    public static void CreatePlaylistFromSameArtist(string artist)
    {
        string clean = artist.Trim();
        if (clean.Length == 0) return;
        _ = StudioStageController.RunUiBoundaryAsync("CreateArtistPlaylist", async () =>
        {
            PlaylistDocument? created = await Task.Run(() =>
            {
                HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
                List<TrackItem> matches = [];
                foreach (PlaylistDocument pl in PlaylistService.Playlists)
                {
                    foreach (TrackItem t in pl.GetTracksSnapshot())
                    {
                        if (!string.IsNullOrWhiteSpace(t.Artist) &&
                            t.Artist.Equals(clean, StringComparison.OrdinalIgnoreCase) &&
                            seen.Add(t.FilePath))
                        {
                            matches.Add(t);
                        }
                    }
                }
                return matches.Count > 0 ? PlaylistService.CreatePlaylistFromTracks(clean, matches) : null;
            });

            StudioStageController.SafeUiInvoke(() =>
            {
                if (created is null) { StudioStageController.ShowToast(string.Format(Strings.ToastNoTracksForArtistFormat, clean)); return; }
                PlaylistService.SetActivePlaylist(created);
                StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
                StudioStageController.NotifyStageStateChanged();
            });
        });
    }

    /// <summary>Creates a playlist collecting all tracks matching <paramref name="extension"/> across playlists.</summary>
    public static void CreatePlaylistFromSameExtension(string extension)
    {
        string clean = extension.Trim().TrimStart('.').ToLowerInvariant();
        if (clean.Length == 0) return;
        _ = StudioStageController.RunUiBoundaryAsync("CreateExtensionPlaylist", async () =>
        {
            PlaylistDocument? created = await Task.Run(() =>
            {
                HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
                List<TrackItem> matches = [];
                foreach (PlaylistDocument pl in PlaylistService.Playlists)
                {
                    foreach (TrackItem t in pl.GetTracksSnapshot())
                    {
                        if (t.Extension.TrimStart('.').Equals(clean, StringComparison.OrdinalIgnoreCase) && seen.Add(t.FilePath))
                            matches.Add(t);
                    }
                }
                return matches.Count > 0 ? PlaylistService.CreatePlaylistFromTracks(string.Format(Strings.ExtCollectionPlaylistFormat, clean.ToUpperInvariant()), matches) : null;
            });

            StudioStageController.SafeUiInvoke(() =>
            {
                if (created is null) { StudioStageController.ShowToast(string.Format(Strings.ToastNoTracksWithExtFormat, clean.ToUpperInvariant())); return; }
                PlaylistService.SetActivePlaylist(created);
                StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
                StudioStageController.NotifyStageStateChanged();
            });
        });
    }

    /// <summary>Creates a playlist collecting all tracks carrying the hashtag extracted from <paramref name="note"/>.</summary>
    public static void CreatePlaylistFromHashTag(string note)
    {
        string token = note.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(static w => w.StartsWith('#') && w.Length > 1) ?? note.Trim();
        if (token.Length == 0) return;

        _ = StudioStageController.RunUiBoundaryAsync("CreateHashTagPlaylist", async () =>
        {
            PlaylistDocument? created = await Task.Run(() =>
            {
                HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
                List<TrackItem> matches = [];
                foreach (PlaylistDocument pl in PlaylistService.Playlists)
                {
                    foreach (TrackItem t in pl.GetTracksSnapshot())
                    {
                        if (!string.IsNullOrWhiteSpace(t.Note) &&
                            t.Note.Contains(token, StringComparison.OrdinalIgnoreCase) &&
                            seen.Add(t.FilePath))
                        {
                            matches.Add(t);
                        }
                    }
                }
                return matches.Count > 0 ? PlaylistService.CreatePlaylistFromTracks(token, matches) : null;
            });

            StudioStageController.SafeUiInvoke(() =>
            {
                if (created is null) { StudioStageController.ShowToast(string.Format(Strings.ToastNoTracksWithTagFormat, token)); return; }
                PlaylistService.SetActivePlaylist(created);
                StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
                StudioStageController.NotifyStageStateChanged();
            });
        });
    }

    /// <summary>Creates a playlist from the Up Next queue.</summary>
    public static void CreatePlaylistFromUpNextQueue()
    {
        if (AudioEngine.UpNextQueue.Count == 0) return;
        PlaylistDocument created = PlaylistService.CreatePlaylistFromTracks(Strings.UpNextPlaylistDefaultName, AudioEngine.UpNextQueue.ToList());
        PlaylistService.SetActivePlaylist(created);
        Log($"Created playlist from UpNext queue; name='{created.Name}'; trackCount={created.TrackCount}", isRun: IsLogEnabled);
        StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
    }

    /// <summary>Adds all tracks from the Up Next queue to the active playlist.</summary>
    public static void AddUpNextToActivePlaylist()
    {
        if (StudioStageController.ActivePlaylist is not { } pl || AudioEngine.UpNextQueue.Count == 0) return;
        int added = PlaylistService.AddTracks(pl, AudioEngine.UpNextQueue, preventDuplicates: true);
        StudioStageController.ShowToast(added > 0
            ? string.Format(Strings.ToastQueueAddedToPlaylistFormat, added, pl.Name)
            : string.Format(Strings.ToastQueueAlreadyInPlaylistFormat, pl.Name));
    }

    /// <summary>Enqueues random playable tracks from <paramref name="pl"/>.</summary>
    public static void EnqueueRandomFromPlaylist(PlaylistDocument pl, int maxCount)
    {
        TrackItem[] snapshot = pl.GetTracksSnapshot();
        List<TrackItem> pool = snapshot.Where(static t => !t.IsMissing).ToList();
        if (pool.Count == 0) pool = snapshot.ToList();
        if (pool.Count == 0) return;
        RandomNumberGenerator.Shuffle(CollectionsMarshal.AsSpan(pool));
        List<TrackItem> chosen = pool.Take(Math.Min(maxCount, pool.Count)).ToList();
        AudioEngine.EnqueueUpNextRange(chosen);
        Log($"Enqueued random tracks from playlist; playlist='{pl.Name}'; requestedMax={maxCount}; enqueuedCount={chosen.Count}", isRun: IsLogEnabled);
        StudioStageController.ShowToast(string.Format(Strings.ToastEnqueuedRandomFromPlFormat, pl.Name, chosen.Count));
    }

    /// <summary>Enqueues filtered history entries into Up Next.</summary>
    public static void EnqueueFilteredHistory()
    {
        List<TrackItem> tracks = GetFilteredHistoryEntries().Select(static e => e.Track).ToList();
        if (tracks.Count == 0) return;
        AudioEngine.EnqueueUpNextRange(tracks);
        StudioStageController.ShowToast(string.Format(Strings.ToastHistoryEnqueuedFormat, tracks.Count));
    }

    /// <summary>Adds filtered history entries to the active playlist.</summary>
    public static void AddFilteredHistoryToActivePlaylist()
    {
        if (StudioStageController.ActivePlaylist is not { } pl) return;
        List<TrackItem> tracks = GetFilteredHistoryEntries().Select(static e => e.Track).ToList();
        if (tracks.Count == 0) return;
        int added = PlaylistService.AddTracks(pl, tracks, preventDuplicates: true);
        StudioStageController.ShowToast(added > 0
            ? string.Format(Strings.ToastHistoryAddedToPlFormat, added, pl.Name)
            : string.Format(Strings.ToastHistoryAlreadyInPlFormat, pl.Name));
    }

    /// <summary>Creates a new playlist from the filtered session playback history.</summary>
    public static void CreatePlaylistFromHistory()
    {
        if (AudioEngine.HistoryEntries.Count == 0) return;
        List<TrackItem> tracks = GetFilteredHistoryEntries().Select(static e => e.Track).ToList();
        if (tracks.Count == 0) return;
        PlaylistDocument created = PlaylistService.CreatePlaylistFromTracks(
            string.Format(Strings.SessionHistoryPlaylistFormat, DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture)),
            tracks);
        PlaylistService.SetActivePlaylist(created);
        StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
    }

    /// <summary>Plays a random track inside the active or filtered playlist.</summary>
    public static async Task PlayRandomInActivePlaylistAsync()
    {
        List<TrackItem> pool = StudioStageController.FilteredTracks.Where(static t => !t.IsMissing).ToList();
        if (pool.Count == 0 && StudioStageController.ActivePlaylist is not null)
            pool = StudioStageController.ActivePlaylist.GetTracksSnapshot().Where(static t => !t.IsMissing).ToList();
        if (pool.Count == 0) { StudioStageController.ShowToast(Strings.ToastNoPlayableInActive); return; }
        if (pool.Count > 1 && AudioEngine.CurrentTrack is { } cur)
            pool.RemoveAll(t => string.Equals(t.FilePath, cur.FilePath, StringComparison.OrdinalIgnoreCase));
        TrackItem pick = pool[RandomNumberGenerator.GetInt32(pool.Count)];
        await StudioAudioController.PlayTrackFromActivePlaylistAsync(pick);
        StudioStageController.ShowToast(string.Format(Strings.ToastRandomFromListFormat, pick.DisplayTitle));
    }

    /// <summary>Plays a random unplayed-recently discovery track across playlists.</summary>
    public static async Task PlayRandomDiscoveryAsync()
    {
        List<TrackItem> pool = StudioStageController.FilteredTracks.Where(static t => !t.IsMissing).ToList();
        if (pool.Count == 0)
            pool = PlaylistService.Playlists.SelectMany(static p => p.GetTracksSnapshot()).Where(static t => !t.IsMissing).DistinctBy(static t => t.FilePath, StringComparer.OrdinalIgnoreCase).ToList();
        if (pool.Count == 0) { StudioStageController.ShowToast(Strings.ToastNoTracksToDiscover); return; }

        HashSet<string> recent = AudioEngine.History.Take(5).Select(static t => t.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<TrackItem> fresh = pool.Where(t => !recent.Contains(t.FilePath)).ToList();
        List<TrackItem> pickFrom = fresh.Count > 0 ? fresh : pool;
        TrackItem chosen = pickFrom[RandomNumberGenerator.GetInt32(pickFrom.Count)];
        await AudioEngine.PlayFromListAsync(pool, chosen);
        StudioStageController.ShowToast(string.Format(Strings.ToastDiscoveryFormat, chosen.DisplayTitle));
    }

    /// <summary>Jumps from Library Stats to the playlist with the most 4+ star tracks.</summary>
    public static void JumpFromLibraryStatsHighRated()
    {
        if (StudioStageController.ActivePlaylist is null || !StudioStageController.ActivePlaylist.GetTracksSnapshot().Any(static t => t.Rating >= 4))
        {
            PlaylistDocument? bestPl = PlaylistService.Playlists
                .OrderByDescending(static p => p.GetTracksSnapshot().Count(static t => t.Rating >= 4))
                .FirstOrDefault(static p => p.GetTracksSnapshot().Any(static t => t.Rating >= 4));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        SetHighRatedOnlyFilter(true);
    }

    /// <summary>Jumps from Library Stats to the playlist with the highest total play count.</summary>
    public static void JumpFromLibraryStatsMostPlayed()
    {
        if (StudioStageController.ActivePlaylist is null || !StudioStageController.ActivePlaylist.GetTracksSnapshot().Any(static t => t.PlayCount > 0))
        {
            PlaylistDocument? bestPl = PlaylistService.Playlists
                .OrderByDescending(static p => p.GetTracksSnapshot().Sum(static t => t.PlayCount))
                .FirstOrDefault(static p => p.GetTracksSnapshot().Any(static t => t.PlayCount > 0));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        SortActiveByColumn("plays");
    }

    /// <summary>Jumps from Library Stats to a playlist matching <paramref name="category"/>.</summary>
    public static void JumpFromLibraryStatsCategory(AudioFormatCategory category)
    {
        if (StudioStageController.ActivePlaylist is null || !StudioStageController.ActivePlaylist.GetTracksSnapshot().Any(t => t.Category == category))
        {
            PlaylistDocument? bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.GetTracksSnapshot().Count(t => t.Category == category))
                .FirstOrDefault(p => p.GetTracksSnapshot().Any(t => t.Category == category));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        SetCategoryFilter(category);
    }

    /// <summary>Jumps from Library Stats to a playlist matching <paramref name="extBadge"/>.</summary>
    public static void JumpFromLibraryStatsExtension(string extBadge)
    {
        string clean = extBadge.Trim().TrimStart('.');
        if (clean.Length == 0) return;
        if (StudioStageController.ActivePlaylist is null || !StudioStageController.ActivePlaylist.GetTracksSnapshot().Any(t => string.Equals(t.FormatBadge, clean, StringComparison.OrdinalIgnoreCase)))
        {
            PlaylistDocument? bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.GetTracksSnapshot().Count(t => string.Equals(t.FormatBadge, clean, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(p => p.GetTracksSnapshot().Any(t => string.Equals(t.FormatBadge, clean, StringComparison.OrdinalIgnoreCase)));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        ClearTrackFilters();
        StudioStageController.SearchQuery = "fmt:" + clean.ToLowerInvariant();
        StudioStageController.ShowToast(string.Format(Strings.ToastExtFilterFormat, "." + clean.ToUpperInvariant()));
    }

    /// <summary>Jumps from Library Stats to a playlist matching <paramref name="folderName"/>.</summary>
    public static void JumpFromLibraryStatsFolder(string folderName)
    {
        string clean = folderName.Trim();
        if (clean.Length == 0) return;
        if (StudioStageController.ActivePlaylist is null || !StudioStageController.ActivePlaylist.GetTracksSnapshot().Any(t => string.Equals(t.FolderName, clean, StringComparison.OrdinalIgnoreCase)))
        {
            PlaylistDocument? bestPl = PlaylistService.Playlists
                .OrderByDescending(p => p.GetTracksSnapshot().Count(t => string.Equals(t.FolderName, clean, StringComparison.OrdinalIgnoreCase)))
                .FirstOrDefault(p => p.GetTracksSnapshot().Any(t => string.Equals(t.FolderName, clean, StringComparison.OrdinalIgnoreCase)));
            if (bestPl is not null) PlaylistService.SetActivePlaylist(bestPl);
        }
        ClearTrackFilters();
        StudioStageController.SearchQuery = "folder:" + clean;
        StudioStageController.ShowToast(string.Format(Strings.ToastFolderFilterFormat, clean));
    }

    /// <summary>Copies artist/title names for the supplied tracks to the clipboard.</summary>
    public static void CopyTrackNamesToClipboard(List<TrackItem> tracks)
    {
        if (tracks.Count == 0) return;
        string text = string.Join(Environment.NewLine, tracks.Select(static t =>
            string.IsNullOrWhiteSpace(t.Artist) ? t.DisplayTitle : $"{t.Artist} - {t.DisplayTitle}"));
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        StudioStageController.ShowToast(tracks.Count == 1 ? string.Format(Strings.ToastCopiedItemFormat, tracks[0].DisplayTitle) : string.Format(Strings.ToastTrackNamesCopiedCountFormat, tracks.Count));
    }

    /// <summary>Copies full file paths for the supplied tracks to the clipboard.</summary>
    public static void CopyTrackPathsToClipboard(List<TrackItem> tracks)
    {
        if (tracks.Count == 0) return;
        WindowHostBridge.CopyTextToClipboard?.Invoke(string.Join(Environment.NewLine, tracks.Select(static t => t.FilePath)));
        StudioStageController.ShowToast(tracks.Count == 1 ? Strings.ToastFilePathCopied : string.Format(Strings.ToastFilePathsCopiedCountFormat, tracks.Count));
    }

    /// <summary>Copies formatted cue bookmarks for <paramref name="track"/> to the clipboard.</summary>
    public static void CopyTrackBookmarksToClipboard(TrackItem track)
    {
        if (track.Bookmarks.Count == 0) return;
        string text = string.Join(Environment.NewLine, track.Bookmarks
            .OrderBy(static b => b.Seconds)
            .Select(static b => $"{TrackItem.FormatTime(TimeSpan.FromSeconds(b.Seconds))} - {b.Label}"));
        WindowHostBridge.CopyTextToClipboard?.Invoke(text);
        StudioStageController.ShowToast(string.Format(Strings.ToastBookmarksCopiedCountFormat, track.Bookmarks.Count));
    }

    /// <summary>Copies a text statistics summary of <paramref name="pl"/> to the clipboard.</summary>
    public static void CopyPlaylistStatsSummary(PlaylistDocument? pl)
    {
        if (pl is null) return;
        WindowHostBridge.CopyTextToClipboard?.Invoke(PlaylistExportService.FormatPlaylistStatsSummary(pl));
        StudioStageController.ShowToast(string.Format(Strings.ToastStatsSummaryCopiedFormat, pl.Name));
    }

    /// <summary>Copies a Markdown overview table of all playlists to the clipboard.</summary>
    public static void CopyAllPlaylistsOverviewMarkdown()
    {
        if (PlaylistService.Playlists.Count == 0) return;
        StringBuilder sb = new();
        sb.AppendLine(Strings.OverviewMarkdownHeader);
        sb.AppendLine("| --- | --- | ---: | ---: | ---: | --- |");
        int i = 1;
        foreach (PlaylistDocument pl in PlaylistService.Playlists)
        {
            var st = PlaylistService.GetPlaylistStats(pl);
            string dur = st.TotalDuration.TotalHours >= 1 ? st.TotalDuration.ToString(@"hh\:mm\:ss") : st.TotalDuration.ToString(@"mm\:ss");
            string sz = st.TotalBytes > 0 ? StudioStageController.FormatFileSize(st.TotalBytes) : "—";
            string topFmt = st.ExtensionCounts.OrderByDescending(static kv => kv.Value).FirstOrDefault().Key is { Length: > 0 } ext ? $".{ext}" : "—";
            sb.AppendLine($"| {i++} | {pl.Name.Replace("|", "\\|")} | {st.TotalTracks} | {dur} | {sz} | {topFmt} |");
        }
        WindowHostBridge.CopyTextToClipboard?.Invoke(sb.ToString().TrimEnd());
        StudioStageController.ShowToast(string.Format(Strings.ToastOverviewMarkdownCopiedFormat, PlaylistService.Playlists.Count));
    }

    /// <summary>Merges all playlists into a single master playlist.</summary>
    public static void MergeAllPlaylistsFromMenu() => _ = StudioStageController.RunUiBoundaryAsync("MergeAllPlaylists", async () =>
    {
        PlaylistDocument? merged = await PlaylistCurationService.MergeAllPlaylistsIntoMasterAsync();
        StudioStageController.SafeUiInvoke(() =>
        {
            if (merged is null) { StudioStageController.ShowToast(Strings.ToastNoTracksToMerge); return; }
            PlaylistService.SetActivePlaylist(merged);
            StudioStageController.ShowToast(string.Format(Strings.ToastMergedCreatedFormat, merged.Name, merged.TrackCount));
            StudioStageController.NotifyStageStateChanged();
        });
    });

    /// <summary>Creates a smart playlist matching <paramref name="kind"/>.</summary>
    public static void CreateSmartPlaylistFromMenu(string kind) => _ = StudioStageController.RunUiBoundaryAsync("CreateSmartPlaylist", async () =>
    {
        PlaylistDocument? created = await PlaylistCurationService.CreateSmartPlaylistAsync(kind);
        StudioStageController.SafeUiInvoke(() =>
        {
            if (created is null) { StudioStageController.ShowToast(Strings.ToastNoMatchingSmartTracks); return; }
            PlaylistService.SetActivePlaylist(created);
            StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistCreatedCountFormat, created.Name, created.TrackCount));
            StudioStageController.NotifyStageStateChanged();
        });
    });

    /// <summary>Creates a playlist highlighting duplicates shared across multiple playlists.</summary>
    public static void CreateCrossPlaylistDuplicatesFromMenu() => _ = StudioStageController.RunUiBoundaryAsync("CreateCrossPlaylistDuplicates", async () =>
    {
        PlaylistDocument? created = await PlaylistCurationService.CreateCrossPlaylistDuplicatesPlaylistAsync();
        StudioStageController.SafeUiInvoke(() =>
        {
            if (created is null) { StudioStageController.ShowToast(Strings.ToastNoCrossPlaylistDups); return; }
            PlaylistService.SetActivePlaylist(created);
            StudioStageController.ShowToast(string.Format(Strings.ToastCrossDupCreatedFormat, created.Name, created.TrackCount));
            StudioStageController.NotifyStageStateChanged();
        });
    });
    #endregion

    #region File/Folder Pickers, Ingest, Export & Loudness
    /// <summary>Opens the native audio file picker and streams chosen files into the active playlist.</summary>
    public static async Task AddAudioFilesAsync()
    {
        if (WindowHostBridge.PickAudioFilesAsync is null) return;
        string[] paths = await WindowHostBridge.PickAudioFilesAsync();
        if (paths.Length > 0) await IngestDroppedOrPickedPathsAsync(paths);
    }

    /// <summary>Opens the native folder picker and streams audio files into the active playlist.</summary>
    public static async Task AddFolderFilesAsync()
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(folder)) await IngestDroppedOrPickedPathsAsync([folder]);
    }

    /// <summary>Imports sibling audio files from the folder containing <paramref name="track"/>.</summary>
    public static void AddSiblingTracksFromFolder(TrackItem track)
    {
        string? dir = Path.GetDirectoryName(track.FilePath);
        if (string.IsNullOrWhiteSpace(dir) || StudioStageController.ActivePlaylist is not { } pl) return;
        _ = IngestDroppedOrPickedPathsAsync([dir], playFirstAudio: false, explicitTarget: pl);
    }

    /// <summary>Adds all tracks from the folder containing <paramref name="track"/> to the active playlist.</summary>
    public static void AddTrackFolderToActivePlaylist(TrackItem? track)
    {
        if (track is null || StudioStageController.ActivePlaylist is not { } pl) { StudioStageController.ShowToast(Strings.ToastNoActivePlaylistOrTrack); return; }
        string? dir = Path.GetDirectoryName(track.FilePath);
        if (string.IsNullOrWhiteSpace(dir)) { StudioStageController.ShowToast(Strings.ToastTrackFolderNotFound); return; }
        _ = IngestDroppedOrPickedPathsAsync([dir], playFirstAudio: false, explicitTarget: pl);
    }

    /// <summary>Reads audio file or folder paths from the clipboard and ingests them.</summary>
    public static async Task PastePathsFromClipboardAsync()
    {
        if (WindowHostBridge.ReadClipboardPathsAsync is null) return;
        string[] paths = await WindowHostBridge.ReadClipboardPathsAsync();
        if (paths.Length == 0)
        {
            StudioStageController.ShowToast(Strings.ToastClipboardNoAudioPaths);
            return;
        }
        await IngestDroppedOrPickedPathsAsync(paths);
    }

    /// <summary>Streams dropped, pasted, or picked audio/playlist paths into playlists.</summary>
    public static Task IngestDroppedOrPickedPathsAsync(string[] paths, bool playFirstAudio = false, PlaylistDocument? explicitTarget = null) =>
        StudioStageController.RunUiBoundaryAsync("IngestPathsStreaming", async () =>
        {
            if (paths.Length == 0) return;
            Action<TrackItem>? firstHandler = playFirstAudio ? track => _ = AudioEngine.PlayTrackAsync(track) : null;
            var summary = await PlaylistService.IngestPathsStreamingAsync(paths, explicitTarget, firstHandler);
            StudioStageController.SafeUiInvoke(() =>
            {
                StudioStageController.RefreshFilteredTracks();
                if (summary.AddedCount > 0)
                    StudioStageController.ShowToast(string.Format(Strings.ToastIngestAddedFormat, summary.AddedCount, summary.TargetPlaylistName));
                else if (summary.ImportedPlaylistCount > 0)
                    StudioStageController.ShowToast(string.Format(Strings.ToastIngestImportedPlaylistsFormat, summary.ImportedPlaylistCount));
                else if (summary.SkippedDuplicateCount > 0)
                    StudioStageController.ShowToast(string.Format(Strings.ToastIngestAllDuplicatesFormat, summary.TargetPlaylistName, summary.SkippedDuplicateCount));
                StudioStageController.NotifyStageStateChanged();
            });
        });

    /// <summary>Imports an external playlist file (.m3u8, .pls, .dpl, .mcppl).</summary>
    public static Task ImportExternalPlaylistAsync() => StudioStageController.RunUiBoundaryAsync("ImportPlaylist", async () =>
    {
        if (WindowHostBridge.PickPlaylistFileAsync is null) return;
        string? file = await WindowHostBridge.PickPlaylistFileAsync();
        if (string.IsNullOrWhiteSpace(file)) return;
        PlaylistDocument imported = await PlaylistService.ImportExternalPlaylistAsync(file);
        StudioStageController.SafeUiInvoke(() =>
        {
            PlaylistService.SetActivePlaylist(imported);
            StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistImportedCountFormat, imported.Name, imported.TrackCount));
            StudioStageController.NotifyStageStateChanged();
        });
    });

    /// <summary>Imports all playlists found inside a picked folder.</summary>
    public static Task ImportPlaylistsFromFolderAsync() => StudioStageController.RunUiBoundaryAsync("ImportPlaylistsFolder", async () =>
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        (int imported, int tracks) = await PlaylistService.ImportPlaylistsFromFolderAsync(folder);
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(imported > 0 ? string.Format(Strings.ToastImportedFolderPlaylistsFormat, imported, tracks) : Strings.ToastNoPlaylistsFoundInFolder));
    });

    /// <summary>Exports a playlist as M3U8.</summary>
    public static Task ExportPlaylistM3u8Async(PlaylistDocument? pl) => StudioStageController.RunUiBoundaryAsync("ExportM3u8", async () =>
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".m3u8");
        if (string.IsNullOrWhiteSpace(target)) return;
        await Task.Run(() => PlaylistExportService.ExportM3u8(pl, target));
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastExported, Path.GetFileName(target))));
    });

    /// <summary>Exports a playlist in native MCPPL format.</summary>
    public static Task ExportPlaylistMcpplAsync(PlaylistDocument? pl) => StudioStageController.RunUiBoundaryAsync("ExportMcppl", async () =>
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, AppConstants.CustomPlaylistExtension);
        if (string.IsNullOrWhiteSpace(target)) return;
        await Task.Run(() => PlaylistExportService.ExportMcppl(pl, target));
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastExported, Path.GetFileName(target))));
    });

    /// <summary>Exports a playlist as PLS.</summary>
    public static Task ExportPlaylistPlsAsync(PlaylistDocument? pl) => StudioStageController.RunUiBoundaryAsync("ExportPls", async () =>
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".pls");
        if (string.IsNullOrWhiteSpace(target)) return;
        await Task.Run(() => PlaylistExportService.ExportPls(pl, target));
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastExported, Path.GetFileName(target))));
    });

    /// <summary>Exports a playlist as PotPlayer DPL.</summary>
    public static Task ExportPlaylistDplAsync(PlaylistDocument? pl) => StudioStageController.RunUiBoundaryAsync("ExportDpl", async () =>
    {
        if (pl is null || WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".dpl");
        if (string.IsNullOrWhiteSpace(target)) return;
        await Task.Run(() => PlaylistExportService.ExportDpl(pl, target));
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastExportedDplFormat, Path.GetFileName(target))));
    });

    /// <summary>Exports all playlists as M3U8 into a picked folder.</summary>
    public static Task ExportAllPlaylistsM3u8Async() => StudioStageController.RunUiBoundaryAsync("ExportAllM3u8", async () =>
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        (int exported, int tracks) = await Task.Run(() => PlaylistExportService.ExportAllPlaylistsAsM3u8(folder));
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastExportedAllM3u8Format, exported, tracks)));
        WindowHostBridge.OpenInExplorer?.Invoke(folder);
    });

    /// <summary>Exports all playlists as MCPPL into a picked folder.</summary>
    public static Task ExportAllPlaylistsMcpplAsync() => StudioStageController.RunUiBoundaryAsync("ExportAllMcppl", async () =>
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        (int exported, int tracks) = await Task.Run(() => PlaylistExportService.ExportAllPlaylistsAsMcppl(folder));
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastExportedAllMcpplFormat, exported, tracks)));
        WindowHostBridge.OpenInExplorer?.Invoke(folder);
    });

    /// <summary>Exports a playlist as CSV.</summary>
    public static Task ExportPlaylistCsvAsync(PlaylistDocument pl) => StudioStageController.RunUiBoundaryAsync("ExportCsv", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".csv");
        if (string.IsNullOrWhiteSpace(target)) return;
        int count = await Task.Run(() => PlaylistExportService.ExportAsCsv(pl, target));
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastExportedCsvFormat, count, Path.GetFileName(target))));
        WindowHostBridge.OpenInExplorer?.Invoke(target);
    });

    /// <summary>Exports a playlist as HTML report.</summary>
    public static Task ExportPlaylistHtmlAsync(PlaylistDocument pl) => StudioStageController.RunUiBoundaryAsync("ExportHtml", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".html");
        if (string.IsNullOrWhiteSpace(target)) return;
        int n = await Task.Run(() => PlaylistExportService.ExportAsHtml(pl, target));
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastExportedHtmlFormat, pl.Name, n)));
        WindowHostBridge.OpenInExplorer?.Invoke(target);
    });

    /// <summary>Exports a playlist as JSON.</summary>
    public static Task ExportPlaylistJsonAsync(PlaylistDocument pl) => StudioStageController.RunUiBoundaryAsync("ExportJson", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync(pl.Name, ".json");
        if (string.IsNullOrWhiteSpace(target)) return;
        int n = await Task.Run(() => PlaylistExportService.ExportAsJson(pl, target));
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(string.Format(Strings.ToastExportedJsonFormat, pl.Name, n)));
        WindowHostBridge.OpenInExplorer?.Invoke(target);
    });

    /// <summary>Exports a missing-tracks report for one playlist.</summary>
    public static Task ExportMissingReportAsync(PlaylistDocument pl) => StudioStageController.RunUiBoundaryAsync("ExportMissingReport", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync($"{pl.Name}_missing", ".txt");
        if (string.IsNullOrWhiteSpace(target)) return;
        int count = await Task.Run(() => PlaylistExportService.ExportMissingReport(pl, target));
        StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(count > 0 ? string.Format(Strings.ToastMissingReportSingleDoneFormat, count, Path.GetFileName(target)) : Strings.ToastNoMissingTracks));
        if (count > 0) WindowHostBridge.OpenInExplorer?.Invoke(target);
    });

    /// <summary>Exports a combined missing-tracks report across all playlists.</summary>
    public static Task ExportAllMissingReportAsync() => StudioStageController.RunUiBoundaryAsync("ExportAllMissingReport", async () =>
    {
        if (WindowHostBridge.PickSaveFileAsync is null) return;
        string? target = await WindowHostBridge.PickSaveFileAsync($"MyCoolPlayer_tum_eksikler_{DateTime.Now:yyyyMMdd}", ".txt");
        if (string.IsNullOrWhiteSpace(target)) return;

        Stopwatch stopwatch = Stopwatch.StartNew();
        int lists = 0;
        int total = 0;
        try
        {
            Log($"ExportAllMissingReport starting; target='{target}'; playlistCount={PlaylistService.Playlists.Count}", isRun: IsLogEnabled);
            (lists, total) = PlaylistExportService.ExportAllMissingReport(target);
            StudioStageController.ShowToast(total > 0 ? string.Format(Strings.ToastAllMissingReportDoneFormat, lists, total, Path.GetFileName(target)) : Strings.ToastNoMissingInAnyPlaylist);
            if (total > 0) WindowHostBridge.OpenInExplorer?.Invoke(target);
        }
        finally
        {
            stopwatch.Stop();
            Log($"ExportAllMissingReport finished; target='{target}'; playlistsWithMissing={lists}; totalMissing={total}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    });

    /// <summary>Exports a portable folder bundle containing playlist audio files and manifest.</summary>
    public static Task ExportPlaylistBundleAsync(PlaylistDocument pl) => StudioStageController.RunUiBoundaryAsync("ExportPortableBundle", async () =>
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;

        Stopwatch stopwatch = Stopwatch.StartNew();
        int copied = 0;
        string bundleDir = string.Empty;
        try
        {
            Log($"ExportPortableBundle starting; playlist='{pl.Name}'; trackCount={pl.TrackCount}; targetFolder='{folder}'", isRun: IsLogEnabled);
            StudioStageController.ShowToast(string.Format(Strings.ToastPackingBundleFormat, pl.Name));
            (copied, bundleDir) = await PlaylistExportService.ExportPortableBundleAsync(pl, folder);
            StudioStageController.ShowToast(string.Format(Strings.ToastBundleExportedFormat, copied, Path.GetFileName(bundleDir)));
            WindowHostBridge.OpenInExplorer?.Invoke(bundleDir);
        }
        finally
        {
            stopwatch.Stop();
            Log($"ExportPortableBundle finished; playlist='{pl.Name}'; copiedFiles={copied}; bundleDir='{bundleDir}'; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    });

    /// <summary>Renders a single track or A-B slice to a WAV file.</summary>
    public static Task ExportTrackToWavAsync(TrackItem? track, TimeSpan? start, TimeSpan? end) => StudioStageController.RunUiBoundaryAsync("ExportTrackWav", async () =>
    {
        if (track is null || !File.Exists(track.FilePath) || WindowHostBridge.PickSaveFileAsync is null) return;
        string suffix = start is not null && end is not null ? "_clip" : string.Empty;
        string? target = await WindowHostBridge.PickSaveFileAsync(Path.GetFileNameWithoutExtension(track.FilePath) + suffix, ".wav");
        if (string.IsNullOrWhiteSpace(target)) return;

        Stopwatch stopwatch = Stopwatch.StartNew();
        long bytesWritten = 0;
        string decoderUsed = string.Empty;
        try
        {
            Log($"ExportTrackWav starting; source='{track.FilePath}'; target='{target}'; clipStartSec={start?.TotalSeconds}; clipEndSec={end?.TotalSeconds}", isRun: IsLogEnabled);
            StudioStageController.ShowToast(Strings.ToastConvertingWav);
            var res = await AudioExporterService.ExportToWavAsync(track.FilePath, target, start, end);
            bytesWritten = res.BytesWritten;
            decoderUsed = res.DecoderUsed;
            StudioStageController.ShowToast(string.Format(Strings.ToastWavSavedFormat, res.DurationSeconds, StudioStageController.FormatFileSize(res.BytesWritten)));
            WindowHostBridge.OpenInExplorer?.Invoke(res.OutputPath);
        }
        finally
        {
            stopwatch.Stop();
            Log($"ExportTrackWav finished; source='{track.FileName}'; target='{target}'; decoder='{decoderUsed}'; bytesWritten={bytesWritten}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    });

    /// <summary>Renders multiple tracks as WAV files into a picked folder with live bulk progress and cancellation.</summary>
    public static Task ExportTracksToWavFolderAsync(List<TrackItem> tracks) => StudioStageController.RunUiBoundaryAsync("ExportTracksBatchWav", async () =>
    {
        if (tracks.Count == 0 || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;

        List<TrackItem> existing = await Task.Run(() => tracks.Where(static t => File.Exists(t.FilePath)).ToList());
        if (existing.Count == 0) return;

        var scope = PlaylistService.BeginBulkOperationScope("wav-export", "WAV", existing.Count);
        CancellationToken linkedCt = scope.Token;
        Stopwatch batchStopwatch = Stopwatch.StartNew();
        int processed = 0, ok = 0, failed = 0;
        long totalBytes = 0;
        string? lastOut = null;
        try
        {
            Log($"ExportTracksBatchWav starting; requestedCount={tracks.Count}; existingCount={existing.Count}; targetFolder='{folder}'", isRun: IsLogEnabled);
            StudioStageController.ShowToast(string.Format(Strings.ToastBatchConvertingWavFormat, existing.Count));
            for (int i = 0; i < existing.Count; i++)
            {
                if (linkedCt.IsCancellationRequested) break;
                processed = i + 1;
                TrackItem tr = existing[i];
                Stopwatch itemStopwatch = Stopwatch.StartNew();
                string dst = string.Empty;
                try
                {
                    string baseName = Path.GetFileNameWithoutExtension(tr.FilePath);
                    if (string.IsNullOrWhiteSpace(baseName)) baseName = "Track";
                    dst = Path.Combine(folder, baseName + ".wav");
                    int n = 2;
                    while (File.Exists(dst)) dst = Path.Combine(folder, $"{baseName} ({n++}).wav");

                    var res = await AudioExporterService.ExportToWavAsync(tr.FilePath, dst, null, null, linkedCt);
                    ok++;
                    totalBytes += res.BytesWritten;
                    lastOut = res.OutputPath;
                    PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "wav-export", "WAV", processed, existing.Count, ok));
                }
                catch (OperationCanceledException) when (linkedCt.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    failed++;
                    PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "wav-export", "WAV", processed, existing.Count, ok));
                    Log($"Batch WAV export failed for track; file='{tr.FileName}'; source='{tr.FilePath}'; target='{dst}'; error={ex}", LogLevel.Error, isRun: IsLogEnabled);
                }
                finally
                {
                    itemStopwatch.Stop();
                    Log($"Batch WAV item finished; file='{tr.FileName}'; target='{dst}'; elapsedMs={itemStopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
                }
            }

            StudioStageController.ShowToast(ok > 0
                ? string.Format(Strings.ToastBatchWavDoneFormat, ok, existing.Count, StudioStageController.FormatFileSize(totalBytes))
                : Strings.ToastBatchWavNone);
            if (lastOut is not null) WindowHostBridge.OpenInExplorer?.Invoke(lastOut);
        }
        finally
        {
            PlaylistService.EndBulkOperationScope(scope, "wav-export", "WAV", processed, existing.Count, ok);
            batchStopwatch.Stop();
            Log($"ExportTracksBatchWav finished; targetFolder='{folder}'; exported={ok}; failed={failed}; totalExisting={existing.Count}; totalBytes={totalBytes}; elapsedMs={batchStopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    });

    /// <summary>Copies audio files for the supplied tracks into a picked destination folder with cancellation support.</summary>
    public static Task CopyTracksToFolderAsync(List<TrackItem> tracks) => StudioStageController.RunUiBoundaryAsync("CopyTracksToFolder", async () =>
    {
        if (tracks.Count == 0 || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;

        string opLabel = Strings.BulkOpFileCopy;
        var scope = PlaylistService.BeginBulkOperationScope("file-copy", opLabel, tracks.Count);
        CancellationToken linkedCt = scope.Token;
        int processed = 0, copied = 0;
        string? lastDst = null;

        try
        {
            (copied, lastDst) = await Task.Run(() =>
            {
                int count = 0;
                string? last = null;
                Stopwatch flushSw = Stopwatch.StartNew();
                for (int i = 0; i < tracks.Count; i++)
                {
                    if (linkedCt.IsCancellationRequested) break;
                    processed = i + 1;
                    TrackItem track = tracks[i];
                    if (!File.Exists(track.FilePath)) continue;
                    string fileName = Path.GetFileName(track.FilePath);
                    string dst = Path.Combine(folder, fileName);
                    int n = 2;
                    while (File.Exists(dst)) dst = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(fileName)} ({n++}){Path.GetExtension(fileName)}");
                    File.Copy(track.FilePath, dst, overwrite: false);
                    last = dst;
                    count++;
                    if (count == 1 || flushSw.ElapsedMilliseconds >= 32)
                    {
                        PlaylistService.PublishBulkProgress(new BulkOperationProgress(true, "file-copy", opLabel, processed, tracks.Count, count));
                        flushSw.Restart();
                    }
                }
                return (count, last);
            });

            StudioStageController.SafeUiInvoke(() => StudioStageController.ShowToast(copied == 1
                ? string.Format(Strings.ToastCopiedItemFormat, Path.GetFileName(lastDst))
                : string.Format(Strings.ToastFilesCopiedCountFormat, copied)));
            if (lastDst is not null) WindowHostBridge.OpenInExplorer?.Invoke(lastDst);
        }
        finally
        {
            PlaylistService.EndBulkOperationScope(scope, "file-copy", opLabel, processed, tracks.Count, copied);
        }
    });

    /// <summary>Scans a picked folder for audio files not yet present in any playlist.</summary>
    public static async Task FindUncategorizedInFolderAsync()
    {
        if (WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        StudioStageController.ShowToast(Strings.ToastScanningUncategorized);
        var res = await PlaylistCurationService.FindUncategorizedTracksInFolderAsync(folder);
        if (res.CreatedPlaylist is not null)
        {
            PlaylistService.SetActivePlaylist(res.CreatedPlaylist);
            _ = PlaylistService.EnrichPlaylistMetadataAsync(res.CreatedPlaylist);
            StudioStageController.ShowToast(string.Format(Strings.ToastUncategorizedFoundFormat, res.UncategorizedCount, res.CreatedPlaylist.Name));
        }
        else
        {
            StudioStageController.ShowToast(string.Format(Strings.ToastAllScannedAlreadyListedFormat, res.ScannedFiles));
        }
    }

    /// <summary>Scans folders referenced by <paramref name="pl"/> for newly added audio files.</summary>
    public static async Task ScanNewFilesInPlaylistFoldersAsync(PlaylistDocument pl)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        int folders = 0, added = 0;
        try
        {
            Log($"ScanNewFilesInPlaylistFolders starting; playlist='{pl.Name}'; existingCount={pl.TrackCount}", isRun: IsLogEnabled);
            StudioStageController.ShowToast(string.Format(Strings.ToastScanningPlaylistFoldersFormat, pl.Name));
            (folders, added) = await PlaylistCurationService.ScanNewFilesInPlaylistFoldersAsync(pl);
            if (added > 0) _ = PlaylistService.EnrichPlaylistMetadataAsync(pl);
            StudioStageController.ShowToast(added > 0
                ? string.Format(Strings.ToastFoldersScannedAddedFormat, folders, added)
                : string.Format(Strings.ToastFoldersScannedNoneFormat, folders));
            StudioStageController.NotifyStageStateChanged();
        }
        finally
        {
            stopwatch.Stop();
            Log($"ScanNewFilesInPlaylistFolders finished; playlist='{pl.Name}'; scannedFolders={folders}; addedTracks={added}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Refreshes metadata tags and durations for <paramref name="pl"/>.</summary>
    public static async Task RefreshPlaylistMetadataAsync(PlaylistDocument pl)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            Log($"RefreshPlaylistMetadata starting; playlist='{pl.Name}'; trackCount={pl.TrackCount}", isRun: IsLogEnabled);
            StudioStageController.ShowToast(string.Format(Strings.ToastMetadataScanStartedFormat, pl.Name));
            await PlaylistService.EnrichPlaylistMetadataAsync(pl);
            StudioStageController.ShowToast(string.Format(Strings.ToastMetadataRefreshedFormat, pl.Name));
        }
        finally
        {
            stopwatch.Stop();
            Log($"RefreshPlaylistMetadata finished; playlist='{pl.Name}'; trackCount={pl.TrackCount}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Enriches durations and artist metadata for the active playlist.</summary>
    public static async Task EnrichActivePlaylistMetadataAsync()
    {
        PlaylistDocument? active = StudioStageController.ActivePlaylist;
        if (active is null) return;
        int beforeKnown = active.GetTracksSnapshot().Count(static t => t.DurationSeconds > 0);
        StudioStageController.ShowToast(Strings.ToastScanningDurationsArtists);
        await PlaylistService.EnrichPlaylistMetadataAsync(active);
        int afterKnown = active.GetTracksSnapshot().Count(static t => t.DurationSeconds > 0);
        int updated = Math.Max(0, afterKnown - beforeKnown);
        StudioStageController.ShowToast(updated > 0 ? string.Format(Strings.ToastDurationsUpdatedCountFormat, updated) : Strings.ToastAllDurationsUpToDate);
        StudioStageController.NotifyStageStateChanged();
    }

    /// <summary>Measures RMS/peak loudness and applies recommended gain for a single track.</summary>
    public static async Task AnalyzeInspectedTrackLoudnessAsync(TrackItem track)
    {
        if (StudioStageController.IsAnalyzingLoudness || !File.Exists(track.FilePath)) return;
        StudioStageController.IsAnalyzingLoudness = true;
        StudioStageController.NotifyStageStateChanged();
        try
        {
            var res = await TrackLoudnessService.AnalyzeAsync(track.FilePath);
            if (res is null) { StudioStageController.ShowToast(Strings.ToastLoudnessMeasureFailed); return; }
            PlaylistService.SetTrackGain(track, res.RecommendedGainDb);
            StudioStageController.ShowToast(string.Format(Strings.ToastLoudnessSingleResultFormat, res.RmsDbfs, res.PeakDbfs, res.RecommendedGainDb));
        }
        finally
        {
            StudioStageController.IsAnalyzingLoudness = false;
            StudioStageController.NotifyStageStateChanged();
        }
    }

    /// <summary>Measures loudness for a selected subset of tracks.</summary>
    public static async Task AnalyzeTracksLoudnessAsync(List<TrackItem> targets)
    {
        if (StudioStageController.IsAnalyzingLoudness || targets.Count == 0) return;
        StudioStageController.IsAnalyzingLoudness = true;
        StudioStageController.ShowToast(string.Format(Strings.LoudnessMeasuringSelectedToast, targets.Count));
        StudioStageController.NotifyStageStateChanged();
        try
        {
            (_, int updated) = await PlaylistService.AnalyzeSelectedTracksLoudnessAsync(targets);
            StudioStageController.ShowToast(string.Format(Strings.LoudnessSelectedDoneToast, updated, targets.Count));
        }
        finally
        {
            StudioStageController.IsAnalyzingLoudness = false;
            StudioStageController.NotifyStageStateChanged();
        }
    }

    /// <summary>Measures loudness across an entire playlist.</summary>
    public static async Task AnalyzePlaylistLoudnessFromMenuAsync(PlaylistDocument? pl)
    {
        if (pl is null || StudioStageController.IsAnalyzingLoudness) return;
        StudioStageController.IsAnalyzingLoudness = true;
        StudioStageController.ShowToast(string.Format(Strings.ToastMeasuringPlaylistLoudnessFormat, pl.Name));
        StudioStageController.NotifyStageStateChanged();
        try
        {
            (int analyzed, int updated) = await PlaylistService.AnalyzePlaylistLoudnessAsync(pl);
            StudioStageController.ShowToast(string.Format(Strings.ToastPlaylistLoudnessDoneFormat, analyzed, updated));
        }
        finally
        {
            StudioStageController.IsAnalyzingLoudness = false;
            StudioStageController.NotifyStageStateChanged();
        }
    }

    /// <summary>Stamps GUID identities across every track in every playlist.</summary>
    public static async Task BatchStampAllPlaylistsAsync()
    {
        if (StudioStageController.IsRepairing) return;
        StudioStageController.IsRepairing = true;
        StudioStageController.ShowToast(Strings.ToastBatchStampingAllGuids);
        try
        {
            var res = await PlaylistCurationService.BatchStampAllPlaylistsAsync();
            StudioStageController.ShowToast(string.Format(Strings.ToastBatchStampResultFormat, res.NewlyStamped, res.AlreadyStamped, res.Missing));
        }
        finally
        {
            StudioStageController.IsRepairing = false;
        }
    }
    #endregion

    #region GUID Missing Track Repair
    /// <summary>Opens the missing-track repair dialog for <paramref name="track"/>.</summary>
    public static void PromptRepairTrack(TrackItem track) => DialogWindowState.OpenMissingTrackDialog(track);

    /// <summary>Closes the missing-track repair dialog.</summary>
    public static void CloseMissingModal() => DialogWindowState.CloseCompactDialog();

    /// <summary>Skips a missing track and advances playback.</summary>
    public static async Task SkipMissingTrackAndPlayNextAsync()
    {
        CloseMissingModal();
        await AudioEngine.NextAsync();
    }

    /// <summary>Removes the missing track from the active playlist or all playlists after confirmation.</summary>
    public static void RemoveMissingTrackFromList()
    {
        TrackItem? missing = DialogWindowState.MissingTrack;
        if (missing is null)
        {
            CloseMissingModal();
            return;
        }
        bool inActive = StudioStageController.ActivePlaylist is { } apCheck && apCheck.ContainsTrack(missing);
        string msg = inActive
            ? string.Format(Strings.ConfirmRemoveTrackMessageFormat, missing.DisplayTitle)
            : string.Format(Strings.ConfirmRemoveTrackAllPlaylistsMessageFormat, missing.DisplayTitle);
        DestructiveActionGuard.RequestConfirmed(
            Strings.ConfirmRemoveTrackTitle,
            msg,
            () =>
            {
                if (StudioStageController.ActivePlaylist is { } ap && ap.ContainsTrack(missing))
                {
                    PlaylistService.RemoveTracks(ap, [missing]);
                    StudioStageController.ShowToast(string.Format(Strings.ToastTrackRemovedUndoFormat, missing.DisplayTitle));
                }
                else
                {
                    int removed = PlaylistService.RemoveTrackFromAllPlaylists(missing);
                    if (removed > 0)
                        StudioStageController.ShowToast(string.Format(Strings.ToastTrackRemovedUndoFormat, missing.DisplayTitle));
                }
            });
    }

    /// <summary>Collects known playlist and parent folders as candidate search roots for GUID relocation.</summary>
    public static IEnumerable<string> BuildRepairSearchRoots()
    {
        HashSet<string> roots = new(StringComparer.OrdinalIgnoreCase);
        foreach (PlaylistDocument pl in PlaylistService.Playlists)
        {
            TrackItem[] tracks = pl.GetTracksSnapshot();
            for (int i = 0; i < tracks.Length; i++)
            {
                string? dir = Path.GetDirectoryName(tracks[i].FilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                {
                    roots.Add(dir);
                    string? parent = Path.GetDirectoryName(dir);
                    if (!string.IsNullOrWhiteSpace(parent)) roots.Add(parent);
                }
            }
        }
        if (!string.IsNullOrWhiteSpace(AppSettings.LastOpenedFolder.Value))
            roots.Add(AppSettings.LastOpenedFolder.Value);
        return roots;
    }

    /// <summary>Searches known roots by GUID to relocate and replay the missing track.</summary>
    public static async Task ConfirmRepairMissingTrackAsync()
    {
        TrackItem? track = DialogWindowState.MissingTrack;
        DialogWindowState.CloseCompactDialog();
        if (track is null || StudioStageController.ActivePlaylist is not { } activePl) return;

        StudioStageController.IsRepairing = true;
        StudioStageController.ShowToast(Strings.ToastSearchingTrackByGuid);
        try
        {
            string? found = await TrackIdentityService.LocateMovedTrackAsync(track.TrackGuid, track.FilePath, BuildRepairSearchRoots());
            if (found is not null)
            {
                activePl.NotifyTrackRelocated(track, found);
                MainEvents.NotifyTrackIdentityUpdated(found);
                PlaylistService.SavePlaylist(activePl);
                StudioStageController.ShowToast(string.Format(Strings.ToastRepairedSingleFormat, Path.GetFileName(found)));
                await StudioAudioController.PlayTrackFromActivePlaylistAsync(track);
            }
            else
            {
                StudioStageController.ShowToast(Strings.ToastTrackNotFoundInKnownRoots);
            }
        }
        finally { StudioStageController.IsRepairing = false; }
    }

    /// <summary>Prompts for a folder and searches it to repair a single missing track by GUID.</summary>
    public static async Task BrowseAndRepairMissingTrackAsync()
    {
        TrackItem? track = DialogWindowState.MissingTrack;
        if (track is null || StudioStageController.ActivePlaylist is not { } activePl || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        DialogWindowState.CloseCompactDialog();
        StudioStageController.IsRepairing = true;
        StudioStageController.ShowToast(Strings.ToastSearchingGuidInPickedFolder);
        try
        {
            string? found = await TrackIdentityService.LocateMovedTrackAsync(track.TrackGuid, track.FilePath, [folder]);
            if (found is not null)
            {
                activePl.NotifyTrackRelocated(track, found);
                MainEvents.NotifyTrackIdentityUpdated(found);
                PlaylistService.SavePlaylist(activePl);
                StudioStageController.ShowToast(string.Format(Strings.ToastRepairedSingleFormat, Path.GetFileName(found)));
                await StudioAudioController.PlayTrackFromActivePlaylistAsync(track);
            }
            else
            {
                StudioStageController.ShowToast(Strings.ToastNoMatchFound);
            }
        }
        finally { StudioStageController.IsRepairing = false; }
    }

    /// <summary>Repairs missing tracks inside the active playlist or cancels if already repairing.</summary>
    public static async Task RepairActivePlaylistAsync()
    {
        if (StudioStageController.IsRepairing)
        {
            StudioStageController.CancelActiveBulkOperationFromUi();
            return;
        }
        if (StudioStageController.ActivePlaylist is not { } pl) return;
        StudioStageController.IsRepairing = true;
        StudioStageController.ShowToast(string.Format(Strings.ToastRepairingPlaylistFormat, pl.Name));
        try
        {
            var rep = await PlaylistCurationService.RepairPlaylistAsync(pl, BuildRepairSearchRoots());
            StudioStageController.ShowToast(rep.RepairedCount > 0 ? string.Format(Strings.ToastRepairedCountFormat, rep.RepairedCount) : Strings.ToastNoMovedMatchesFound);
        }
        finally { StudioStageController.IsRepairing = false; }
    }

    /// <summary>Repairs missing tracks across all playlists or cancels if already running.</summary>
    public static async Task RepairAllPlaylistsAsync()
    {
        if (StudioStageController.IsRepairing || PlaylistService.IsOperationKindRunning("guid-repair"))
        {
            StudioStageController.CancelActiveBulkOperationFromUi();
            return;
        }
        StudioStageController.IsRepairing = true;
        StudioStageController.ShowToast(Strings.ToastRepairingAllPlaylists);
        try
        {
            var report = await PlaylistCurationService.RepairAllPlaylistsAsync(BuildRepairSearchRoots());
            StudioStageController.ShowToast(report.RepairedCount > 0 ? string.Format(Strings.ToastRepairedCountFormat, report.RepairedCount) : Strings.ToastNoMissingToRepair);
        }
        finally { StudioStageController.IsRepairing = false; }
    }

    /// <summary>Prompts for a custom root folder and repairs missing tracks inside <paramref name="pl"/>.</summary>
    public static async Task RepairPlaylistInCustomFolderAsync(PlaylistDocument pl)
    {
        if (StudioStageController.IsRepairing || WindowHostBridge.PickFolderAsync is null) return;
        string? folder = await WindowHostBridge.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        StudioStageController.IsRepairing = true;
        StudioStageController.ShowToast(string.Format(Strings.ToastSearchingGuidInFolderFormat, Path.GetFileName(folder)));
        try
        {
            var rep = await PlaylistCurationService.RepairPlaylistAsync(pl, [folder]);
            StudioStageController.ShowToast(rep.RepairedCount > 0 ? string.Format(Strings.ToastRepairedInFolderCountFormat, rep.RepairedCount) : Strings.ToastNoMatchesInSelectedFolder);
        }
        finally { StudioStageController.IsRepairing = false; }
    }
    #endregion
}
