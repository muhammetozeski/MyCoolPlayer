using MyCoolPlayer.MainProject.DataModels;

namespace MyCoolPlayer.MainProject.Events;

/// <summary>
/// Central application event hub routing theme, playback, DSP, asynchronous metadata/art/sidecar enrichment,
/// GUID identity, playlist, layout, and settings notifications across all open UI surfaces.
/// </summary>
public static class MainEvents
{
    const bool IsLogEnabled = true;

    static string? _pendingCultureTab;

    /// <summary>General named event channel used by template shell listeners such as <c>OnThemeChanged</c>.</summary>
    public static event Action<string, object?>? OnDataChanged;

    /// <summary>Raised when a new track starts loading or playing in <c>AudioEngine</c>.</summary>
    public static event Action<TrackItem>? TrackStarted;

    /// <summary>Raised when playback state, loop policy, subsong, hardware options, queue, or history changes.</summary>
    public static event Action? AudioStateChanged;

    /// <summary>Raised when 10-band equalizer gains, presets, preamp, balance, stereo width, or bypass state changes.</summary>
    public static event Action? EqualizerChanged;

    /// <summary>Raised when tracker or chip channel mute/solo states change.</summary>
    public static event Action? TrackerChannelsChanged;

    /// <summary>Raised with the file path when asynchronous tag/ffprobe metadata resolution finishes for a track.</summary>
    public static event Action<string>? TrackMetadataUpdated;

    /// <summary>Raised with the file path when cover art or sidecar bundle (.nfo/.diz/.lrc) loading finishes for a track.</summary>
    public static event Action<string>? TrackMediaEnriched;

    /// <summary>Raised with the file path when a track's GUID stamp or relocated file path is updated.</summary>
    public static event Action<string>? TrackIdentityUpdated;

    /// <summary>Raised when playlists or track entries change.</summary>
    public static event Action? PlaylistsChanged;

    /// <summary>Raised when window visibility, bounds, presets, or customizable toolbar zones change.</summary>
    public static event Action? LayoutChanged;

    /// <summary>Raised when persistent settings are saved.</summary>
    public static event Action? SettingsChanged;

    /// <summary>Raised when a caller requests opening or switching <c>CulturePanel</c> to a specific tab identifier.</summary>
    public static event Action<string>? CultureTabRequested;

    /// <summary>Dispatches a named template event to <see cref="OnDataChanged"/> subscribers.</summary>
    /// <param name="eventName">Event identifier such as <c>OnThemeChanged</c>.</param>
    /// <param name="data">Optional event payload.</param>
    public static void Trigger(string eventName, object? data = null) =>
        InvokeSafely(() => OnDataChanged?.Invoke(eventName, data), nameof(OnDataChanged));

    /// <summary>Notifies all subscribers that <paramref name="track"/> started.</summary>
    /// <param name="track">Started track item.</param>
    public static void NotifyTrackStarted(TrackItem track) =>
        InvokeSafely(() => TrackStarted?.Invoke(track), nameof(TrackStarted));

    /// <summary>Notifies all subscribers that audio engine state changed.</summary>
    public static void NotifyAudioStateChanged() =>
        InvokeSafely(() => AudioStateChanged?.Invoke(), nameof(AudioStateChanged));

    /// <summary>Notifies all subscribers that equalizer DSP state or presets changed.</summary>
    public static void NotifyEqualizerChanged() =>
        InvokeSafely(() => EqualizerChanged?.Invoke(), nameof(EqualizerChanged));

    /// <summary>Notifies all subscribers that tracker or chip channel mute states changed.</summary>
    public static void NotifyTrackerChannelsChanged() =>
        InvokeSafely(() => TrackerChannelsChanged?.Invoke(), nameof(TrackerChannelsChanged));

    /// <summary>Notifies all subscribers that asynchronous metadata probing completed for <paramref name="filePath"/>.</summary>
    /// <param name="filePath">Full path of the updated audio file.</param>
    public static void NotifyTrackMetadataUpdated(string filePath) =>
        InvokeSafely(() => TrackMetadataUpdated?.Invoke(filePath), nameof(TrackMetadataUpdated));

    /// <summary>Notifies all subscribers that cover art or sidecar loading completed for <paramref name="filePath"/>.</summary>
    /// <param name="filePath">Full path of the enriched audio file.</param>
    public static void NotifyTrackMediaEnriched(string filePath) =>
        InvokeSafely(() => TrackMediaEnriched?.Invoke(filePath), nameof(TrackMediaEnriched));

    /// <summary>Notifies all subscribers that GUID identity or relocated path state changed for <paramref name="filePath"/>.</summary>
    /// <param name="filePath">Full path of the updated audio file.</param>
    public static void NotifyTrackIdentityUpdated(string filePath) =>
        InvokeSafely(() => TrackIdentityUpdated?.Invoke(filePath), nameof(TrackIdentityUpdated));

    /// <summary>Notifies all subscribers that playlist or track collections mutated.</summary>
    public static void NotifyPlaylistsChanged() =>
        InvokeSafely(() => PlaylistsChanged?.Invoke(), nameof(PlaylistsChanged));

    /// <summary>Notifies all subscribers that window layout or toolbar zones mutated.</summary>
    public static void NotifyLayoutChanged() =>
        InvokeSafely(() => LayoutChanged?.Invoke(), nameof(LayoutChanged));

    /// <summary>Notifies all subscribers that persistent application settings were saved.</summary>
    public static void NotifySettingsChanged() =>
        InvokeSafely(() => SettingsChanged?.Invoke(), nameof(SettingsChanged));

    /// <summary>Queues <paramref name="tabId"/> for initial mount and notifies live <c>CulturePanel</c> instances immediately.</summary>
    /// <param name="tabId">Target tab key (<c>inspector</c>, <c>overview</c>, <c>history</c>, <c>notepad</c>, <c>nfo</c>, or <c>lyrics</c>).</param>
    public static void RequestCultureTab(string tabId)
    {
        if (string.IsNullOrWhiteSpace(tabId)) return;
        _pendingCultureTab = tabId.Trim();
        InvokeSafely(() => CultureTabRequested?.Invoke(_pendingCultureTab), nameof(CultureTabRequested));
    }

    /// <summary>Reads and clears any pending tab request queued before <c>CulturePanel</c> mounted.</summary>
    /// <returns>Requested tab identifier, or <c>null</c> if none was queued.</returns>
    public static string? ConsumePendingCultureTab() =>
        Interlocked.Exchange(ref _pendingCultureTab, null);

    static void InvokeSafely(Action callback, string channelName)
    {
        try
        {
            callback();
        }
        catch (Exception ex)
        {
            Log($"MainEvents.{channelName} subscriber error: {ex.Message}", isRun: IsLogEnabled);
        }
    }
}
