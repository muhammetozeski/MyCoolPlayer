using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;
using MyCoolPlayer.MainProject.Services.Identity;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>
/// Persists track edits (star rating, user comment/note, title, artist, track number) directly into
/// audio container tags (ID3v2 POPM/COMM/TIT2/TPE1, Vorbis/Opus/FLAC XiphComment, MP4/M4A, WMA/ASF)
/// while preserving any embedded <c>⧇GUID⧇</c> identity stamp and safely deferring locked playing files.
/// </summary>
public static partial class TrackMetadataWriterService
{
    const bool IsLogEnabled = true;

    static readonly HashSet<string> TagWritableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".flac", ".ogg", ".oga", ".opus", ".m4a", ".mp4", ".aac", ".wma", ".asf", ".wv", ".ape", ".aif", ".aiff"
    };

    sealed record PendingTagWrite(
        string FilePath,
        int? Rating,
        string? Note,
        bool UpdateNote,
        string? Title,
        string? Artist,
        bool UpdateTitleArtist,
        int? TrackNumber);

    static readonly ConcurrentDictionary<string, PendingTagWrite> DeferredWrites = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex(@"⧇([0-9a-fA-F]{32}|[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})⧇", RegexOptions.Compiled)]
    private static partial Regex GuidStampRegex();

    /// <summary>Returns whether <paramref name="filePath"/> has a container extension that supports tag writing via TagLibSharp.</summary>
    /// <param name="filePath">Full audio file path.</param>
    public static bool SupportsTagWriting(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        return TagWritableExtensions.Contains(Path.GetExtension(filePath));
    }

    /// <summary>Queues an asynchronous tag write for <paramref name="track"/> off the UI thread.</summary>
    public static void QueueWrite(
        TrackItem track,
        int? rating = null,
        string? note = null,
        bool updateNote = false,
        string? title = null,
        string? artist = null,
        bool updateTitleArtist = false,
        int? trackNumber = null)
    {
        if (!Settings.WriteMetadataToAudioFiles.Value) return;
        if (track is null || string.IsNullOrWhiteSpace(track.FilePath)) return;
        if (!SupportsTagWriting(track.FilePath)) return;

        string path = track.FilePath;
        var req = new PendingTagWrite(path, rating, note, updateNote, title, artist, updateTitleArtist, trackNumber);

        // If the file is currently open by the audio engine, defer until playback moves away so playback never glitches.
        if (AudioEngine.CurrentTrack is { } cur &&
            AudioEngine.IsPlaying &&
            string.Equals(cur.FilePath, path, StringComparison.OrdinalIgnoreCase))
        {
            MergeDeferredWrite(req);
            return;
        }

        _ = Task.Run(() => TryWriteNowOrDefer(req));
    }

    /// <summary>Flushes any deferred tag writes whose files are no longer actively playing.</summary>
    /// <param name="releasedFilePath">Optional specific file path whose handle was just closed.</param>
    public static void FlushDeferredWrites(string? releasedFilePath = null)
    {
        if (DeferredWrites.IsEmpty) return;

        string? playingPath = AudioEngine.IsPlaying ? AudioEngine.CurrentTrack?.FilePath : null;
        foreach (var kv in DeferredWrites)
        {
            if (!string.IsNullOrWhiteSpace(releasedFilePath) &&
                !string.Equals(kv.Key, releasedFilePath, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!string.IsNullOrWhiteSpace(playingPath) &&
                string.Equals(kv.Key, playingPath, StringComparison.OrdinalIgnoreCase))
                continue;
            if (DeferredWrites.TryRemove(kv.Key, out var req))
                _ = Task.Run(() => TryWriteNowOrDefer(req));
        }
    }

    static void MergeDeferredWrite(PendingTagWrite incoming)
    {
        DeferredWrites.AddOrUpdate(
            incoming.FilePath,
            incoming,
            (_, prev) => new PendingTagWrite(
                incoming.FilePath,
                incoming.Rating ?? prev.Rating,
                incoming.UpdateNote ? incoming.Note : prev.Note,
                incoming.UpdateNote || prev.UpdateNote,
                incoming.UpdateTitleArtist ? incoming.Title : prev.Title,
                incoming.UpdateTitleArtist ? incoming.Artist : prev.Artist,
                incoming.UpdateTitleArtist || prev.UpdateTitleArtist,
                incoming.TrackNumber ?? prev.TrackNumber));
    }

    static void TryWriteNowOrDefer(PendingTagWrite req)
    {
        if (!File.Exists(req.FilePath))
            return;

        try
        {
            using var tfile = TagLib.File.Create(req.FilePath);
            var tag = tfile.Tag;
            bool modified = false;

            if (req.UpdateTitleArtist)
            {
                if (!string.IsNullOrWhiteSpace(req.Title))
                {
                    tag.Title = req.Title.Trim();
                    modified = true;
                }
                if (req.Artist is not null)
                {
                    string cleanArtist = req.Artist.Trim();
                    tag.Performers = cleanArtist.Length > 0 ? [cleanArtist] : [];
                    modified = true;
                }
            }

            if (req.TrackNumber is >= 0 and <= 99999)
            {
                tag.Track = (uint)req.TrackNumber.Value;
                modified = true;
            }

            if (req.UpdateNote)
            {
                string existingComment = tag.Comment ?? string.Empty;
                var guidMatch = GuidStampRegex().Match(existingComment);
                string preservedGuid = guidMatch.Success ? guidMatch.Value : string.Empty;
                string userNote = (req.Note ?? string.Empty).Trim();
                string combined = string.IsNullOrEmpty(preservedGuid)
                    ? userNote
                    : (string.IsNullOrEmpty(userNote) ? preservedGuid : $"{userNote} {preservedGuid}");
                tag.Comment = combined;
                modified = true;
            }

            if (req.Rating is int stars)
            {
                int clamped = Math.Clamp(stars, 0, 5);
                WriteRatingTag(tfile, clamped);
                modified = true;
            }

            if (modified)
            {
                tfile.Save();
                ModernTrackMetadataProbe.InvalidateCache(req.FilePath);
                Events.MainEvents.NotifyTrackIdentityUpdated(req.FilePath);
                Log($"Wrote audio tags to file; file='{Path.GetFileName(req.FilePath)}'; rating={req.Rating}; note={req.UpdateNote}; titleArtist={req.UpdateTitleArtist}", isRun: IsLogEnabled);
            }
        }
        catch (IOException ioEx)
        {
            // File is temporarily locked (e.g. still being read); defer until unlocked.
            MergeDeferredWrite(req);
            Log($"Audio tag write deferred due to file lock; file='{Path.GetFileName(req.FilePath)}'; error={ioEx.Message}", LogLevel.Warning, isRun: IsLogEnabled);
        }
        catch (Exception ex)
        {
            Log($"Audio tag write failed; file='{Path.GetFileName(req.FilePath)}'; error={ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
        }
    }

    static void WriteRatingTag(TagLib.File tfile, int stars)
    {
        // 1) ID3v2 Popularimeter (POPM) for MP3 / AIFF
        if (tfile.GetTag(TagLib.TagTypes.Id3v2, create: false) is TagLib.Id3v2.Tag id3v2)
        {
            var popm = TagLib.Id3v2.PopularimeterFrame.Get(id3v2, "Windows Media Player 9 Series", create: true);
            popm.Rating = stars switch
            {
                1 => 1,
                2 => 64,
                3 => 128,
                4 => 196,
                5 => 255,
                _ => 0
            };
        }

        // 2) Vorbis / Opus / FLAC XiphComment (RATING=0..100 + FMPS_Rating=0.0..1.0)
        if (tfile.GetTag(TagLib.TagTypes.Xiph, create: false) is TagLib.Ogg.XiphComment xiph)
        {
            if (stars > 0)
            {
                xiph.SetField("RATING", (stars * 20).ToString(CultureInfo.InvariantCulture));
                xiph.SetField("FMPS_Rating", (stars * 0.2).ToString("0.0", CultureInfo.InvariantCulture));
            }
            else
            {
                xiph.RemoveField("RATING");
                xiph.RemoveField("FMPS_Rating");
            }
        }

        // 3) MP4 / M4A Apple freeform tag
        if (tfile.GetTag(TagLib.TagTypes.Apple, create: false) is TagLib.Mpeg4.AppleTag apple)
        {
            if (stars > 0)
                apple.SetDashBox("com.apple.iTunes", "RATING", (stars * 20).ToString(CultureInfo.InvariantCulture));
            else
                apple.SetDashBox("com.apple.iTunes", "RATING", (string?)null);
        }

        // 4) WMA / ASF SharedUserRating
        if (tfile.GetTag(TagLib.TagTypes.Asf, create: false) is TagLib.Asf.Tag asf)
        {
            uint wmaVal = stars switch { 1 => 1, 2 => 25, 3 => 50, 4 => 75, 5 => 99, _ => 0 };
            asf.SetDescriptors("WM/SharedUserRating", new TagLib.Asf.ContentDescriptor("WM/SharedUserRating", wmaVal));
        }
    }
}
