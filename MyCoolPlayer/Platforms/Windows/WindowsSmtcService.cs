#if WINDOWS
using MyCoolPlayer.MainProject.Services.Audio;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace MyCoolPlayer.Platforms.Windows;

/// <summary>
/// Native Windows 10/11 System Media Transport Controls (SMTC) integration for unpackaged desktop apps.
/// Uses a silent, source-less MediaPlayer container with CommandManager disabled solely to host the official
/// SystemMediaTransportControls session for Windows 11 Quick Settings / Volume Flyout / Lock Screen media cards.
/// </summary>
internal static class WindowsSmtcService
{
    const bool IsLogEnabled = true;
    static MediaPlayer? _hostPlayer;
    static SystemMediaTransportControls? _smtc;
    static InMemoryRandomAccessStream? _thumbnailStream;
    static long _thumbnailVersion;
    static string _lastTitle = string.Empty;
    static string _lastArtist = string.Empty;
    static int _lastState = -1;

    public static bool IsActive => _smtc is not null;

    public static void Initialize(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || _smtc is not null) return;
        try
        {
            var player = new MediaPlayer
            {
                IsMuted = true,
                Volume = 0.0,
                AutoPlay = false
            };
            player.CommandManager.IsEnabled = false;

            var smtc = player.SystemMediaTransportControls;
            smtc.IsEnabled = true;
            smtc.IsPlayEnabled = true;
            smtc.IsPauseEnabled = true;
            smtc.IsNextEnabled = true;
            smtc.IsPreviousEnabled = true;
            smtc.IsStopEnabled = true;
            smtc.PlaybackStatus = MediaPlaybackStatus.Stopped;
            smtc.ButtonPressed += OnButtonPressed;

            _hostPlayer = player;
            _smtc = smtc;
        }
        catch (Exception ex)
        {
            Log($"WindowsSmtcService init skipped: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    public static void UpdateMetadata(string title, string artist, int state)
    {
        if (_smtc is null) return;
        string cleanTitle = title ?? string.Empty;
        string cleanArtist = artist ?? string.Empty;
        if (state == _lastState &&
            string.Equals(_lastTitle, cleanTitle, StringComparison.Ordinal) &&
            string.Equals(_lastArtist, cleanArtist, StringComparison.Ordinal))
        {
            return;
        }

        _lastState = state;
        _lastTitle = cleanTitle;
        _lastArtist = cleanArtist;

        try
        {
            _smtc.PlaybackStatus = state switch
            {
                1 => MediaPlaybackStatus.Playing,
                2 => MediaPlaybackStatus.Paused,
                _ => MediaPlaybackStatus.Stopped
            };

            var updater = _smtc.DisplayUpdater;
            updater.Type = MediaPlaybackType.Music;
            updater.MusicProperties.Title = string.IsNullOrWhiteSpace(cleanTitle) ? "MyCoolPlayer" : cleanTitle;
            updater.MusicProperties.Artist = cleanArtist;
            updater.Update();
        }
        catch (Exception ex)
        {
            Log($"SMTC metadata update failed: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    public static async Task UpdateThumbnailAsync(byte[]? imageBytes)
    {
        var smtc = _smtc;
        if (smtc is null) return;
        long version = Interlocked.Increment(ref _thumbnailVersion);
        InMemoryRandomAccessStream? ras = null;
        try
        {
            var updater = smtc.DisplayUpdater;
            if (imageBytes is null || imageBytes.Length < 64)
            {
                updater.Thumbnail = null;
                updater.Update();
                var prevClear = Interlocked.Exchange(ref _thumbnailStream, null);
                try { prevClear?.Dispose(); } catch { }
                return;
            }
            ras = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(imageBytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            if (Volatile.Read(ref _thumbnailVersion) != version || _smtc is null)
            {
                ras.Dispose();
                return;
            }
            ras.Seek(0);
            updater.Thumbnail = RandomAccessStreamReference.CreateFromStream(ras);
            updater.Update();
            var prev = Interlocked.Exchange(ref _thumbnailStream, ras);
            ras = null;
            try { prev?.Dispose(); } catch { }
        }
        catch (Exception ex)
        {
            try { ras?.Dispose(); } catch { }
            Log($"SMTC thumbnail update failed: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    static void OnButtonPressed(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        switch (args.Button)
        {
            case SystemMediaTransportControlsButton.Play:
                if (!AudioEngine.IsPlaying) AudioEngine.TogglePlayPause();
                break;
            case SystemMediaTransportControlsButton.Pause:
                if (AudioEngine.IsPlaying) AudioEngine.TogglePlayPause();
                break;
            case SystemMediaTransportControlsButton.Stop:
                AudioEngine.Stop();
                break;
            case SystemMediaTransportControlsButton.Next:
                _ = AudioEngine.NextAsync();
                break;
            case SystemMediaTransportControlsButton.Previous:
                _ = AudioEngine.PreviousAsync();
                break;
        }
    }

    public static void Dispose()
    {
        Interlocked.Increment(ref _thumbnailVersion);
        if (_smtc is not null)
        {
            try
            {
                _smtc.ButtonPressed -= OnButtonPressed;
                _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
                _smtc.IsEnabled = false;
            }
            catch (Exception ex)
            {
                Log($"SMTC dispose failed: {ex.Message}", isRun: IsLogEnabled);
            }
            _smtc = null;
        }
        var oldThumb = Interlocked.Exchange(ref _thumbnailStream, null);
        if (oldThumb is not null)
        {
            try { oldThumb.Dispose(); } catch { }
        }
        if (_hostPlayer is not null)
        {
            try { _hostPlayer.Dispose(); }
            catch (Exception ex) { Log($"SMTC host player dispose failed: {ex.Message}", isRun: IsLogEnabled); }
            _hostPlayer = null;
        }
        _lastState = -1;
        _lastTitle = string.Empty;
        _lastArtist = string.Empty;
    }
}
#endif
