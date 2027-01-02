using Microsoft.AspNetCore.Components;

namespace MyCoolPlayer.MainProject.UI.Components;

/// <summary>
/// Crisp, uniform 14px single-stroke inline SVG icon set (zero OS emoji inconsistency).
/// Inherits currentColor seamlessly across every dark studio theme.
/// </summary>
public static class AppIcons
{
    static MarkupString Svg(string body, int size = 14) =>
        new($@"<svg width=""{size}"" height=""{size}"" viewBox=""0 0 24 24"" fill=""none"" stroke=""currentColor"" stroke-width=""1.85"" stroke-linecap=""round"" stroke-linejoin=""round"" aria-hidden=""true"">{body}</svg>");

    static MarkupString SvgFill(string body, int size = 14) =>
        new($@"<svg width=""{size}"" height=""{size}"" viewBox=""0 0 24 24"" fill=""currentColor"" aria-hidden=""true"">{body}</svg>");

    public static MarkupString Play(int s = 14) => SvgFill(@"<polygon points=""6,4 20,12 6,20""/>", s);
    public static MarkupString Pause(int s = 14) => SvgFill(@"<rect x=""5"" y=""4"" width=""5"" height=""16"" rx=""1""/><rect x=""14"" y=""4"" width=""5"" height=""16"" rx=""1""/>", s);
    public static MarkupString Stop(int s = 13) => SvgFill(@"<rect x=""5"" y=""5"" width=""14"" height=""14"" rx=""2""/>", s);
    public static MarkupString Prev(int s = 14) => SvgFill(@"<rect x=""4"" y=""5"" width=""2.6"" height=""14"" rx=""0.8""/><polygon points=""20,5 8.5,12 20,19""/>", s);
    public static MarkupString Next(int s = 14) => SvgFill(@"<polygon points=""4,5 15.5,12 4,19""/><rect x=""17.4"" y=""5"" width=""2.6"" height=""14"" rx=""0.8""/>", s);

    public static MarkupString Shuffle(int s = 14) => Svg(@"<polyline points=""16 3 21 3 21 8""/><line x1=""4"" y1=""20"" x2=""21"" y2=""3""/><polyline points=""21 16 21 21 16 21""/><line x1=""15"" y1=""15"" x2=""21"" y2=""21""/><line x1=""4"" y1=""4"" x2=""9"" y2=""9""/>", s);
    public static MarkupString Repeat(int s = 14) => Svg(@"<polyline points=""17 1 21 5 17 9""/><path d=""M3 11V9a4 4 0 0 1 4-4h14""/><polyline points=""7 23 3 19 7 15""/><path d=""M21 13v2a4 4 0 0 1-4 4H3""/>", s);
    public static MarkupString RepeatOne(int s = 14) => Svg(@"<polyline points=""17 1 21 5 17 9""/><path d=""M3 11V9a4 4 0 0 1 4-4h14""/><polyline points=""7 23 3 19 7 15""/><path d=""M21 13v2a4 4 0 0 1-4 4H3""/><path d=""M12 9v6""/><path d=""M10.5 10.5L12 9""/>", s);

    public static MarkupString VolumeHigh(int s = 14) => Svg(@"<polygon points=""11 5 6 9 2 9 2 15 6 15 11 19 11 5""/><path d=""M15.5 8.5a5 5 0 0 1 0 7""/><path d=""M19 5a10 10 0 0 1 0 14""/>", s);
    public static MarkupString VolumeLow(int s = 14) => Svg(@"<polygon points=""11 5 6 9 2 9 2 15 6 15 11 19 11 5""/><path d=""M15.5 8.5a5 5 0 0 1 0 7""/>", s);
    public static MarkupString VolumeMute(int s = 14) => Svg(@"<polygon points=""11 5 6 9 2 9 2 15 6 15 11 19 11 5""/><line x1=""22"" y1=""9"" x2=""16"" y2=""15""/><line x1=""16"" y1=""9"" x2=""22"" y2=""15""/>", s);

    public static MarkupString Plus(int s = 13) => Svg(@"<line x1=""12"" y1=""5"" x2=""12"" y2=""19""/><line x1=""5"" y1=""12"" x2=""19"" y2=""12""/>", s);
    public static MarkupString FilePlus(int s = 13) => Svg(@"<path d=""M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z""/><polyline points=""14 2 14 8 20 8""/><line x1=""12"" y1=""18"" x2=""12"" y2=""12""/><line x1=""9"" y1=""15"" x2=""15"" y2=""15""/>", s);
    public static MarkupString FolderPlus(int s = 13) => Svg(@"<path d=""M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5l2 3h9a2 2 0 0 1 2 2z""/><line x1=""12"" y1=""11"" x2=""12"" y2=""17""/><line x1=""9"" y1=""14"" x2=""15"" y2=""14""/>", s);
    public static MarkupString FolderOpen(int s = 13) => Svg(@"<path d=""M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5l2 3h9a2 2 0 0 1 2 2z""/>", s);
    public static MarkupString ListMusic(int s = 13) => Svg(@"<line x1=""4"" y1=""6"" x2=""14"" y2=""6""/><line x1=""4"" y1=""12"" x2=""14"" y2=""12""/><line x1=""4"" y1=""18"" x2=""10"" y2=""18""/><path d=""M18 18V9l4-1v9""/><circle cx=""16"" cy=""18"" r=""2""/>", s);
    public static MarkupString Music(int s = 13) => Svg(@"<path d=""M9 18V5l12-2v13""/><circle cx=""6"" cy=""18"" r=""3""/><circle cx=""18"" cy=""16"" r=""3""/>", s);
    public static MarkupString Tracker(int s = 13) => Svg(@"<rect x=""3"" y=""4"" width=""18"" height=""16"" rx=""2""/><line x1=""7"" y1=""9"" x2=""17"" y2=""9""/><line x1=""7"" y1=""13"" x2=""13"" y2=""13""/><line x1=""7"" y1=""17"" x2=""11"" y2=""17""/><circle cx=""16.5"" cy=""15.5"" r=""1.5""/>", s);
    public static MarkupString Equalizer(int s = 13) => Svg(@"<line x1=""5"" y1=""20"" x2=""5"" y2=""13""/><line x1=""5"" y1=""9"" x2=""5"" y2=""4""/><line x1=""12"" y1=""20"" x2=""12"" y2=""11""/><line x1=""12"" y1=""7"" x2=""12"" y2=""4""/><line x1=""19"" y1=""20"" x2=""19"" y2=""15""/><line x1=""19"" y1=""11"" x2=""19"" y2=""4""/><circle cx=""5"" cy=""11"" r=""2""/><circle cx=""12"" cy=""9"" r=""2""/><circle cx=""19"" cy=""13"" r=""2""/>", s);
    public static MarkupString Wrench(int s = 13) => Svg(@"<path d=""M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.77-3.77a6 6 0 0 1-7.94 7.94l-6.91 6.91a2.12 2.12 0 0 1-3-3l6.91-6.91a6 6 0 0 1 7.94-7.94l-3.76 3.76z""/>", s);
    public static MarkupString Filter(int s = 13) => Svg(@"<polygon points=""22 3 2 3 10 12.46 10 19 14 21 14 12.46 22 3""/>", s);
    public static MarkupString Dedup(int s = 13) => Svg(@"<rect x=""8"" y=""8"" width=""12"" height=""12"" rx=""2""/><path d=""M4 16H3a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1h11a1 1 0 0 1 1 1v1""/><line x1=""11"" y1=""11"" x2=""17"" y2=""17""/><line x1=""17"" y1=""11"" x2=""11"" y2=""17""/>", s);
    public static MarkupString Redo(int s = 13) => Svg(@"<polyline points=""21 7 21 13 15 13""/><path d=""M21 13a9 9 0 1 0-2.64 6.36""/>", s);
    public static MarkupString Notes(int s = 13) => Svg(@"<path d=""M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z""/><polyline points=""14 2 14 8 20 8""/><line x1=""8"" y1=""13"" x2=""16"" y2=""13""/><line x1=""8"" y1=""17"" x2=""14"" y2=""17""/>", s);
    public static MarkupString Scissors(int s = 13) => Svg(@"<circle cx=""6"" cy=""6"" r=""3""/><circle cx=""6"" cy=""18"" r=""3""/><line x1=""20"" y1=""4"" x2=""8.12"" y2=""15.88""/><line x1=""14.47"" y1=""14.48"" x2=""20"" y2=""20""/><line x1=""8.12"" y1=""8.12"" x2=""12"" y2=""12""/>", s);
    public static MarkupString Export(int s = 13) => Svg(@"<path d=""M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4""/><polyline points=""17 8 12 3 7 8""/><line x1=""12"" y1=""3"" x2=""12"" y2=""15""/>", s);
    public static MarkupString Pin(int s = 13) => Svg(@"<path d=""M12 17v5""/><path d=""M9 10.76a2 2 0 0 1-1.11 1.79l-1.78.9A2 2 0 0 0 5 15.24V16h14v-.76a2 2 0 0 0-1.11-1.79l-1.78-.9A2 2 0 0 1 15 10.76V7a1 1 0 0 1 1-1h1V4H7v2h1a1 1 0 0 1 1 1z""/>", s);
    public static MarkupString Settings(int s = 13) => Svg(@"<circle cx=""12"" cy=""12"" r=""3""/><path d=""M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 1 1-2.83 2.83l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 1 1-4 0v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 1 1-2.83-2.83l.06-.06a1.65 1.65 0 0 0 .33-1.82 1.65 1.65 0 0 0-1.51-1H3a2 2 0 1 1 0-4h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 1 1 2.83-2.83l.06.06a1.65 1.65 0 0 0 1.82.33H9a1.65 1.65 0 0 0 1-1.51V3a2 2 0 1 1 4 0v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 1 1 2.83 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9c.26.604.852.997 1.51 1H21a2 2 0 1 1 0 4h-.09a1.65 1.65 0 0 0-1.51 1z""/>", s);
    public static MarkupString Search(int s = 13) => Svg(@"<circle cx=""11"" cy=""11"" r=""7""/><line x1=""21"" y1=""21"" x2=""16.65"" y2=""16.65""/>", s);
    public static MarkupString Edit(int s = 13) => Svg(@"<path d=""M12 20h9""/><path d=""M16.5 3.5a2.121 2.121 0 0 1 3 3L7 19l-4 1 1-4L16.5 3.5z""/>", s);
    public static MarkupString Copy(int s = 13) => Svg(@"<rect x=""9"" y=""9"" width=""13"" height=""13"" rx=""2""/><path d=""M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1""/>", s);
    public static MarkupString Grid(int s = 13) => Svg(@"<rect x=""3"" y=""3"" width=""18"" height=""7"" rx=""1.5""/><rect x=""3"" y=""13"" width=""7"" height=""8"" rx=""1.5""/><rect x=""13"" y=""13"" width=""8"" height=""8"" rx=""1.5""/>", s);
    public static MarkupString Minimize(int s = 12) => Svg(@"<line x1=""5"" y1=""12"" x2=""19"" y2=""12""/>", s);
    /// <summary>Returns a crisp system-tray dock tray + downward chevron icon for the Hide to System Tray header button.</summary>
    /// <param name="s">Icon width and height in pixels.</param>
    public static MarkupString HideToTray(int s = 12) => Svg(@"<path d=""M4 15v3a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-3""/><line x1=""12"" y1=""4"" x2=""12"" y2=""14""/><polyline points=""8 10 12 14 16 10""/>", s);
    public static MarkupString Eye(int s = 12) => Svg(@"<path d=""M1 12s4-7 11-7 11 7 11 7-4 7-11 7-11-7-11-7z""/><circle cx=""12"" cy=""12"" r=""3""/>", s);
    public static MarkupString EyeOff(int s = 12) => Svg(@"<path d=""M17.94 17.94A10.07 10.07 0 0 1 12 19c-7 0-11-7-11-7a18.45 18.45 0 0 1 5.06-5.94""/><path d=""M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 7 11 7a18.5 18.5 0 0 1-2.16 3.19""/><line x1=""1"" y1=""1"" x2=""23"" y2=""23""/>", s);
    public static MarkupString MaximizeWindow(int s = 11) => Svg(@"<rect x=""4.5"" y=""4.5"" width=""15"" height=""15"" rx=""1.5""/>", s);
    public static MarkupString RestoreWindow(int s = 11) => Svg(@"<rect x=""4"" y=""7.5"" width=""12.5"" height=""12.5"" rx=""1.3""/><path d=""M7.5 7.5V5.3A1.3 1.3 0 0 1 8.8 4h9.9A1.3 1.3 0 0 1 20 5.3v9.9a1.3 1.3 0 0 1-1.3 1.3H16.5""/>", s);
    public static MarkupString Close(int s = 12) => Svg(@"<line x1=""6"" y1=""6"" x2=""18"" y2=""18""/><line x1=""18"" y1=""6"" x2=""6"" y2=""18""/>", s);
    public static MarkupString Trash(int s = 13) => Svg(@"<polyline points=""3 6 5 6 21 6""/><path d=""M19 6l-1 14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2L5 6""/><path d=""M10 11v6""/><path d=""M14 11v6""/>", s);
    public static MarkupString ArrowUp(int s = 12) => Svg(@"<line x1=""12"" y1=""19"" x2=""12"" y2=""5""/><polyline points=""6 11 12 5 18 11""/>", s);
    public static MarkupString ArrowDown(int s = 12) => Svg(@"<line x1=""12"" y1=""5"" x2=""12"" y2=""19""/><polyline points=""6 13 12 19 18 13""/>", s);
    public static MarkupString Bolt(int s = 13) => SvgFill(@"<polygon points=""13,2 4,14 11,14 10,22 20,10 13,10""/>", s);
    public static MarkupString Shade(int s = 13) => Svg(@"<rect x=""3"" y=""4"" width=""18"" height=""5"" rx=""1.5""/><line x1=""3"" y1=""14"" x2=""21"" y2=""14""/><line x1=""3"" y1=""19"" x2=""21"" y2=""19""/>", s);
    public static MarkupString Command(int s = 13) => Svg(@"<polyline points=""4 17 10 11 4 5""/><line x1=""12"" y1=""19"" x2=""20"" y2=""19""/>", s);
    public static MarkupString Bookmark(int s = 13) => Svg(@"<path d=""M19 21l-7-5-7 5V5a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2z""/>", s);
    public static MarkupString Undo(int s = 13) => Svg(@"<path d=""M3 7v6h6""/><path d=""M21 17a9 9 0 0 0-9-9 9 9 0 0 0-6 2.3L3 13""/>", s);
    public static MarkupString Keyboard(int s = 13) => Svg(@"<rect x=""2"" y=""5"" width=""20"" height=""14"" rx=""2""/><line x1=""6"" y1=""9"" x2=""6.01"" y2=""9""/><line x1=""10"" y1=""9"" x2=""10.01"" y2=""9""/><line x1=""14"" y1=""9"" x2=""14.01"" y2=""9""/><line x1=""18"" y1=""9"" x2=""18.01"" y2=""9""/><line x1=""7"" y1=""15"" x2=""17"" y2=""15""/>", s);
    public static MarkupString Info(int s = 13) => Svg(@"<circle cx=""12"" cy=""12"" r=""9""/><line x1=""12"" y1=""16"" x2=""12"" y2=""12""/><line x1=""12"" y1=""8"" x2=""12.01"" y2=""8""/>", s);
    public static MarkupString ChevronLeft(int s = 13) => Svg(@"<polyline points=""15 18 9 12 15 6""/>", s);
    public static MarkupString ChevronRight(int s = 13) => Svg(@"<polyline points=""9 18 15 12 9 6""/>", s);

    /// <summary>Returns an open-book encyclopedia icon for the Format &amp; Culture panel.</summary>
    /// <param name="s">Icon width and height in pixels.</param>
    public static MarkupString Culture(int s = 13) => Svg(@"<path d=""M2 4h7a3 3 0 0 1 3 3v13a2 2 0 0 0-2-2H2z""/><path d=""M22 4h-7a3 3 0 0 0-3 3v13a2 2 0 0 1 2-2h8z""/>", s);

    /// <summary>Returns a hardware microchip icon for the Chip &amp; Math Wave Lab panel.</summary>
    /// <param name="s">Icon width and height in pixels.</param>
    public static MarkupString ChipLab(int s = 13) => Svg(@"<rect x=""6"" y=""6"" width=""12"" height=""12"" rx=""2""/><rect x=""9.5"" y=""9.5"" width=""5"" height=""5""/><line x1=""9"" y1=""2"" x2=""9"" y2=""6""/><line x1=""15"" y1=""2"" x2=""15"" y2=""6""/><line x1=""9"" y1=""18"" x2=""9"" y2=""22""/><line x1=""15"" y1=""18"" x2=""15"" y2=""22""/><line x1=""2"" y1=""9"" x2=""6"" y2=""9""/><line x1=""2"" y1=""15"" x2=""6"" y2=""15""/><line x1=""18"" y1=""9"" x2=""22"" y2=""9""/><line x1=""18"" y1=""15"" x2=""22"" y2=""15""/>", s);

    /// <summary>Returns a video frame icon for the embedded Video Player panel.</summary>
    /// <param name="size">Icon width and height in pixels.</param>
    public static MarkupString Video(int size = 13) => Svg(@"<rect x=""2"" y=""5"" width=""15"" height=""14"" rx=""2""/><polygon points=""22 7 17 12 22 17 22 7""/>", size);

    /// <summary>Returns a custom-button factory icon for the Button Factory panel.</summary>
    /// <param name="size">Icon width and height in pixels.</param>
    public static MarkupString ButtonFactory(int size = 13) => Svg(@"<rect x=""3"" y=""5"" width=""18"" height=""14"" rx=""3""/><line x1=""12"" y1=""9"" x2=""12"" y2=""15""/><line x1=""9"" y1=""12"" x2=""15"" y2=""12""/>", size);

    public static MarkupString ForAction(string actionId, bool isPlaying = false, bool isMuted = false, float volume = 0.85f, int repeatMode = 0) => actionId switch
    {
        "play" => isPlaying ? Pause(14) : Play(14),
        "stop" => Stop(12),
        "prev" => Prev(13),
        "next" => Next(13),
        "shuffle" => Shuffle(13),
        "repeat" => repeatMode == 2 ? RepeatOne(13) : Repeat(13),
        "mute" => (isMuted || volume <= 0.001f) ? VolumeMute(14) : (volume < 0.5f ? VolumeLow(14) : VolumeHigh(14)),
        "add-files" => FilePlus(13),
        "add-folder" => FolderPlus(13),
        "open-playlist" => FolderOpen(13),
        "new-playlist" => Plus(13),
        "repair-all" => Wrench(13),
        "dedup" => Dedup(13),
        "shuffle-playlist" => Shuffle(13),
        "redo-playlist" => Redo(13),
        "toggle-notes" => Notes(13),
        "truncate-shuffle-future" => Scissors(13),
        "export-m3u8" => Export(13),
        "toggle-playlists" => ListMusic(13),
        "toggle-tracks" => Music(13),
        "toggle-tracker" => Tracker(13),
        "toggle-eq" => Equalizer(13),
        "toggle-culture" => Culture(13),
        "toggle-chiplab" => ChipLab(13),
        "toggle-player-maximize" => MaximizeWindow(12),
        "toggle-visualizer-overlay" => Eye(13),
        "add-visualizer-slot" => Plus(13),
        "hide-to-tray" => HideToTray(12),
        "minimize-all" => Minimize(12),
        "close-app" => Close(12),
        "toggle-customize" => Edit(13),
        "toggle-clone-mode" => Copy(12),
        "video-quality-drawer" => Video(13),
        "toggle-button-factory" => ButtonFactory(13),
        "switch-upnext" => ListMusic(13),
        "save-upnext" => Plus(13),
        "clear-upnext" => Close(13),
        "reveal-track" => FolderOpen(13),
        "edit-track-meta" => Edit(13),
        "edit-track-note" => Notes(13),
        "enqueue-track" => Plus(13),
        "video-fullscreen" => Grid(13),
        "audio-dsp-cycle" => Equalizer(13),
        "always-top" => Pin(13),
        "settings" => Settings(13),
        "shade-mode" => Shade(13),
        "command-palette" => Command(13),
        "add-bookmark" => Bookmark(13),
        "undo-playlist" => Undo(13),
        "shortcuts" => Keyboard(13),
        "track-inspector" => Info(13),
        "subsong-prev" => ChevronLeft(13),
        "subsong-next" => ChevronRight(13),
        "arrange-windows" => Grid(13),
        "random-jump" => Shuffle(13),
        "history" => Undo(13),
        "dim" => VolumeLow(13),
        "eq-cycle" => Equalizer(13),
        "speed-reset" => Bolt(13),
        "skip-silence" => Next(13),
        "theme-cycle" => Settings(13),
        "stop-after" => Stop(12),
        "focus-mode" => Shade(13),
        "sleep-cycle" => Bolt(13),
        "waveform-toggle" => Equalizer(13),
        "auto-rms" => VolumeHigh(13),
        "queue-mgr" => ListMusic(13),
        "named-bookmark" => Bookmark(13),
        "analyze-loudness" => Equalizer(13),
        "library-stats" => Info(13),
        "ab-wav" => Music(13),
        "random-active" => Shuffle(13),
        "reverse-pl" => Repeat(13),
        _ => Bolt(13)
    };
}
