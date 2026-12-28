using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;
using MyCoolPlayer.MainProject.Services.Platform;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>
/// Persists track metadata edits (star rating, user comment/note, title, artist, track number) into
/// supported audio container tags (ID3v2, Vorbis/Opus/FLAC XiphComment, MP4/M4A, WMA/ASF) off the UI thread
/// with Polly transient-lock retries, active-playback deferral, and UI error popup + rollback support.
/// </summary>
public static partial class TrackMetadataWriterService
{
    const bool IsLogEnabled = true;

    static readonly HashSet<string> TagWritableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".ogg", ".oga", ".opus", ".m4a", ".mp4", ".aac", ".wma", ".asf", ".wv", ".ape", ".aif", ".aiff"
    };

    /// <summary>Captures prior in-memory playlist metadata so the user can revert an edit if writing to the audio file fails.</summary>
    /// <param name="PreviousTitle">Track title before the edit.</param>
    /// <param name="PreviousArtist">Track artist before the edit.</param>
    /// <param name="PreviousNote">Track note before the edit.</param>
    /// <param name="PreviousRating">Track star rating before the edit.</param>
    /// <param name="PreviousTrackNumber">Track number before the edit.</param>
    public readonly record struct TrackMetadataRollbackSnapshot(
        string PreviousTitle,
        string PreviousArtist,
        string? PreviousNote,
        int PreviousRating,
        int PreviousTrackNumber);

    sealed record PendingTagWrite(
        string FilePath,
        int? Rating,
        string? Note,
        bool UpdateNote,
        string? Title,
        string? Artist,
        bool UpdateTitleArtist,
        int? TrackNumber,
        Action? RollbackInPlaylists);

    static readonly ConcurrentDictionary<string, PendingTagWrite> DeferredWrites = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"⧇([0-9a-fA-F]{32}|[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})⧇", RegexOptions.Compiled)]
    internal static partial Regex GuidStampRegex();

    /// <summary>Returns whether <paramref name="filePath"/> has an audio container extension supported by TagLibSharp writing.</summary>
    /// <param name="filePath">Full audio file path.</param>
    /// <returns><see langword="true"/> when tag writing is supported for the file extension.</returns>
    public static bool SupportsTagWriting(string? filePath) =>
        !string.IsNullOrWhiteSpace(filePath) && TagWritableExtensions.Contains(Path.GetExtension(filePath));

    /// <summary>Queues a resilient background tag write for <paramref name="track"/> off the UI thread.</summary>
    /// <param name="track">Target track whose file tags will be updated.</param>
    /// <param name="rating">Optional 0..5 star rating to persist.</param>
    /// <param name="note">Optional user comment/hashtag text (existing GUID stamp is preserved).</param>
    /// <param name="updateNote">Whether <paramref name="note"/> should be written to the Comment tag.</param>
    /// <param name="title">Optional updated track title.</param>
    /// <param name="artist">Optional updated artist/performer.</param>
    /// <param name="updateTitleArtist">Whether <paramref name="title"/> and <paramref name="artist"/> should be written.</param>
    /// <param name="trackNumber">Optional updated track number.</param>
    /// <param name="rollbackInPlaylists">Optional callback that reverts the in-memory/playlist mutation if requested by the user upon failure.</param>
    public static void QueueWrite(
        TrackItem track,
        int? rating = null,
        string? note = null,
        bool updateNote = false,
        string? title = null,
        string? artist = null,
        bool updateTitleArtist = false,
        int? trackNumber = null,
        Action? rollbackInPlaylists = null)
    {
        if (!Settings.WriteMetadataToAudioFiles.Value)
            return;
        if (track is null || string.IsNullOrWhiteSpace(track.FilePath) || !SupportsTagWriting(track.FilePath))
            return;

        string filePath = track.FilePath;
        var writeRequest = new PendingTagWrite(
            filePath,
            rating,
            note,
            updateNote,
            title,
            artist,
            updateTitleArtist,
            trackNumber,
            rollbackInPlaylists);

        if (IsActivelyOpenInAudioEngine(filePath))
        {
            MergeDeferredWrite(writeRequest);
            Log($"Tag write deferred while track is actively open in AudioEngine; file='{Path.GetFileName(filePath)}'", isRun: IsLogEnabled);
            return;
        }

        _ = ExecuteWriteBoundaryAsync(writeRequest);
    }

    /// <summary>Flushes any deferred tag writes whose audio handles have been released by <see cref="AudioEngine"/>.</summary>
    /// <param name="releasedFilePath">Optional specific file path whose playback stream was just closed.</param>
    public static void FlushDeferredWrites(string? releasedFilePath = null)
    {
        if (DeferredWrites.IsEmpty)
            return;

        foreach (var entry in DeferredWrites)
        {
            if (!string.IsNullOrWhiteSpace(releasedFilePath) &&
                !string.Equals(entry.Key, releasedFilePath, StringComparison.OrdinalIgnoreCase))
                continue;
            if (IsActivelyOpenInAudioEngine(entry.Key))
                continue;
            if (DeferredWrites.TryRemove(entry.Key, out var writeRequest))
                _ = ExecuteWriteBoundaryAsync(writeRequest);
        }
    }

    static bool IsActivelyOpenInAudioEngine(string filePath) =>
        AudioEngine.CurrentTrack is { } currentTrack &&
        AudioEngine.IsPlaying &&
        string.Equals(currentTrack.FilePath, filePath, StringComparison.OrdinalIgnoreCase);

    static void MergeDeferredWrite(PendingTagWrite incoming)
    {
        DeferredWrites.AddOrUpdate(
            incoming.FilePath,
            incoming,
            (_, previous) => new PendingTagWrite(
                incoming.FilePath,
                incoming.Rating ?? previous.Rating,
                incoming.UpdateNote ? incoming.Note : previous.Note,
                incoming.UpdateNote || previous.UpdateNote,
                incoming.UpdateTitleArtist ? incoming.Title : previous.Title,
                incoming.UpdateTitleArtist ? incoming.Artist : previous.Artist,
                incoming.UpdateTitleArtist || previous.UpdateTitleArtist,
                incoming.TrackNumber ?? previous.TrackNumber,
                previous.RollbackInPlaylists ?? incoming.RollbackInPlaylists));
    }

    static async Task ExecuteWriteBoundaryAsync(PendingTagWrite writeRequest)
    {
        string fileName = Path.GetFileName(writeRequest.FilePath);
        Stopwatch stopwatch = Stopwatch.StartNew();
        Log($"Tag write starting; file='{fileName}'; rating={writeRequest.Rating}; updateNote={writeRequest.UpdateNote}; updateTitleArtist={writeRequest.UpdateTitleArtist}; trackNumber={writeRequest.TrackNumber}", isRun: IsLogEnabled);

        var result = await RunSafelyAsync(async cancellationToken =>
        {
            if (!File.Exists(writeRequest.FilePath))
            {
                Log($"Tag write skipped because file does not exist on disk; file='{fileName}'", LogLevel.Warning, isRun: IsLogEnabled);
                return;
            }

            if (IsActivelyOpenInAudioEngine(writeRequest.FilePath))
            {
                MergeDeferredWrite(writeRequest);
                Log($"Tag write re-deferred because playback opened file; file='{fileName}'", isRun: IsLogEnabled);
                return;
            }

            // Check explicit ReadOnly file attribute up front so we don't waste retries on a non-transient attribute block
            FileAttributes attributes = File.GetAttributes(writeRequest.FilePath);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                throw new UnauthorizedAccessException($"File '{writeRequest.FilePath}' has the ReadOnly attribute set.");

            await Resilience.ExecuteResilientlyAsync(
                token => Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    if (IsActivelyOpenInAudioEngine(writeRequest.FilePath))
                    {
                        MergeDeferredWrite(writeRequest);
                        return;
                    }
                    WriteTagsToDiskCore(writeRequest);
                }, token),
                shouldRetry: static exception => exception is IOException,
                cancellationToken: cancellationToken,
                retryCount: 3,
                attemptTimeout: TimeSpan.FromSeconds(5),
                totalTimeout: TimeSpan.FromSeconds(15),
                retryDelay: TimeSpan.FromMilliseconds(180),
                operationName: "WriteAudioTagsToFile").ConfigureAwait(false);
        }, operationName: "TrackMetadataWrite").ConfigureAwait(false);

        stopwatch.Stop();
        Log($"Tag write finished; file='{fileName}'; outcome={result.Status}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);

        if (!result.Succeeded)
        {
            bool isAccessOrReadOnly = result.Error is UnauthorizedAccessException;
            string userMessage = isAccessOrReadOnly
                ? string.Format(Strings.ErrorTagWriteReadOnlyFormat, fileName)
                : string.Format(Strings.ErrorTagWriteGeneralFormat, fileName);

            DialogWindowState.ReportOperationError(new OperationErrorReport(
                ErrorKey: "tag-write",
                Title: Strings.ErrorTagWriteFailedTitle,
                UserMessage: userMessage,
                TargetPath: writeRequest.FilePath,
                TechnicalDetail: result.Error?.ToString(),
                RetryAction: () => ExecuteWriteBoundaryAsync(writeRequest),
                RollbackAction: writeRequest.RollbackInPlaylists));
        }
    }

    static void WriteTagsToDiskCore(PendingTagWrite writeRequest)
    {
        using var tagFile = TagLib.File.Create(writeRequest.FilePath);
        var tag = tagFile.Tag;
        bool modified = false;

        if (writeRequest.UpdateTitleArtist)
        {
            string cleanTitle = (writeRequest.Title ?? string.Empty).Trim();
            tag.Title = cleanTitle.Length > 0 ? cleanTitle : null;
            string cleanArtist = (writeRequest.Artist ?? string.Empty).Trim();
            tag.Performers = cleanArtist.Length > 0 ? [cleanArtist] : [];
            modified = true;
        }

        if (writeRequest.TrackNumber is >= 0 and <= 99999)
        {
            tag.Track = (uint)writeRequest.TrackNumber.Value;
            modified = true;
        }

        if (writeRequest.UpdateNote)
        {
            string existingComment = tag.Comment ?? string.Empty;
            var guidMatch = GuidStampRegex().Match(existingComment);
            string preservedGuid = guidMatch.Success ? guidMatch.Value : string.Empty;
            string userNote = (writeRequest.Note ?? string.Empty).Trim();
            tag.Comment = string.IsNullOrEmpty(preservedGuid)
                ? userNote
                : (string.IsNullOrEmpty(userNote) ? preservedGuid : $"{userNote} {preservedGuid}");
            modified = true;
        }

        if (writeRequest.Rating is int starCount)
        {
            WriteRatingTag(tagFile, Math.Clamp(starCount, 0, 5));
            modified = true;
        }

        if (!modified)
            return;

        tagFile.Save();
        ModernTrackMetadataProbe.InvalidateCache(writeRequest.FilePath);
        MainEvents.NotifyTrackIdentityUpdated(writeRequest.FilePath);
        Log($"Wrote audio tags to disk; file='{Path.GetFileName(writeRequest.FilePath)}'; rating={writeRequest.Rating}; updateNote={writeRequest.UpdateNote}; updateTitleArtist={writeRequest.UpdateTitleArtist}", isRun: IsLogEnabled);
    }

    static void WriteRatingTag(TagLib.File tagFile, int starCount)
    {
        if (tagFile.GetTag(TagLib.TagTypes.Id3v2, create: false) is TagLib.Id3v2.Tag id3v2Tag)
        {
            var popmFrame = TagLib.Id3v2.PopularimeterFrame.Get(id3v2Tag, "Windows Media Player 9 Series", create: true);
            popmFrame.Rating = starCount switch
            {
                1 => 1,
                2 => 64,
                3 => 128,
                4 => 196,
                5 => 255,
                _ => 0
            };
        }

        if (tagFile.GetTag(TagLib.TagTypes.Xiph, create: false) is TagLib.Ogg.XiphComment xiphComment)
        {
            if (starCount > 0)
            {
                xiphComment.SetField("RATING", (starCount * 20).ToString(CultureInfo.InvariantCulture));
                xiphComment.SetField("FMPS_Rating", (starCount * 0.2).ToString("0.0", CultureInfo.InvariantCulture));
            }
            else
            {
                xiphComment.RemoveField("RATING");
                xiphComment.RemoveField("FMPS_Rating");
            }
        }

        if (tagFile.GetTag(TagLib.TagTypes.Apple, create: false) is TagLib.Mpeg4.AppleTag appleTag)
        {
            if (starCount > 0)
                appleTag.SetDashBox("com.apple.iTunes", "RATING", (starCount * 20).ToString(CultureInfo.InvariantCulture));
            else
                appleTag.SetDashBox("com.apple.iTunes", "RATING", (string?)null);
        }

        if (tagFile.GetTag(TagLib.TagTypes.Asf, create: false) is TagLib.Asf.Tag asfTag)
        {
            uint wmaRating = starCount switch { 1 => 1, 2 => 25, 3 => 50, 4 => 75, 5 => 99, _ => 0 };
            asfTag.SetDescriptors("WM/SharedUserRating", new TagLib.Asf.ContentDescriptor("WM/SharedUserRating", wmaRating));
        }
    }
}
