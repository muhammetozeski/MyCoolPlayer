using System.Globalization;
using System.Text.Json;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Playlists;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.Services.Layout;

/// <summary>Supported parameterized button archetypes that users can mint inside <c>ButtonFactoryPanel</c>.</summary>
public enum CustomButtonKind
{
    /// <summary>Seeks forward (<c>&gt; 0</c>) or backward (<c>&lt; 0</c>) by an exact user-chosen number of seconds.</summary>
    SeekSeconds = 0,

    /// <summary>Jumps playback speed directly to a user-chosen multiplier (for example <c>0.85x</c> or <c>1.25x</c>).</summary>
    SetSpeed = 1,

    /// <summary>Adjusts playback speed relatively by a user-chosen delta (for example <c>+0.05x</c> or <c>-0.10x</c>).</summary>
    StepSpeed = 2,

    /// <summary>Sets master volume directly to a user-chosen percentage (for example <c>25%</c> or <c>100%</c>).</summary>
    SetVolume = 3,

    /// <summary>Adjusts master volume relatively by a user-chosen percentage delta (for example <c>+3%</c> or <c>-5%</c>).</summary>
    StepVolume = 4,

    /// <summary>Sets an instant A-B loop starting at the current position spanning a user-chosen number of seconds.</summary>
    QuickAbLoop = 5,

    /// <summary>Toggles or stamps a user-chosen <c>#hashtag</c> onto the active/playing track.</summary>
    StampHashtag = 6,

    /// <summary>Adds the active/playing track directly into a specific user-chosen persistent playlist.</summary>
    AddToTargetPlaylist = 7,

    /// <summary>Activates a specific audio enhancer profile or custom/built-in EQ preset in one click.</summary>
    ApplyAudioProfile = 8
}

/// <summary>Persisted definition of a user-minted parameterized button.</summary>
public sealed class CustomUserButtonDefinition
{
    /// <summary>Unique 8-character identifier (forming action ID <c>custom:&lt;Id&gt;</c>).</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    /// <summary>Parameterized behavior archetype.</summary>
    public CustomButtonKind Kind { get; set; } = CustomButtonKind.SeekSeconds;

    /// <summary>Numeric parameter (seconds, speed multiplier/delta, or volume percent/delta).</summary>
    public double NumericValue { get; set; } = 5.0;

    /// <summary>Text parameter (hashtag, target playlist ID/name, or audio profile name).</summary>
    public string TextValue { get; set; } = string.Empty;

    /// <summary>Optional custom display label entered by the user; when blank, an automatic concise badge is generated.</summary>
    public string CustomLabel { get; set; } = string.Empty;

    /// <summary>Canonical action ID used across toolbars, drag-and-drop, and hotkeys.</summary>
    public string ActionId => CustomButtonCatalog.CustomPrefix + Id;
}

/// <summary>
/// Manages user-minted parameterized buttons (<c>custom:*</c>) and live reactive track/telemetry badges (<c>live:*</c>)
/// so any UI element or context-menu command can be dragged, cloned, hotkey-bound, and updated live when tracks change.
/// </summary>
public static class CustomButtonCatalog
{
    const bool IsLogEnabled = true;

    public const string CustomPrefix = "custom:";
    public const string LivePrefix = "live:";

    public const string LiveGuid = "live:guid";
    public const string LiveTitle = "live:title";
    public const string LiveArtist = "live:artist";
    public const string LiveAlbum = "live:album";
    public const string LiveFolder = "live:folder";
    public const string LiveFormat = "live:format";
    public const string LiveBitrate = "live:bitrate";
    public const string LiveDuration = "live:duration";
    public const string LiveFileSize = "live:filesize";
    public const string LiveRating = "live:rating";
    public const string LiveGain = "live:gain";
    public const string LivePlayCount = "live:playcount";
    public const string LiveSpeed = "live:speed";
    public const string LiveSpeedStep = "live:speed-step";
    public const string LivePitch = "live:pitch";
    public const string LiveVolume = "live:volume";
    public const string LiveDspMode = "live:dsp-mode";
    public const string LivePosition = "live:position";
    public const string LiveRemaining = "live:remaining";
    public const string LiveAbLoop = "live:ab-loop";
    public const string LiveSubsong = "live:subsong";
    public const string LiveSidecar = "live:sidecar";
    public const string LiveSleep = "live:sleep";
    public const string LiveQueue = "live:queue";
    public const string LiveDecoder = "live:decoder";
    public const string LiveVizMode = "live:viz-mode";

    static readonly Lock Sync = new();
    static List<CustomUserButtonDefinition>? _customButtons;

    static readonly Dictionary<string, ButtonActionSpec> LiveBadgeSpecs = new(StringComparer.OrdinalIgnoreCase)
    {
        [LiveGuid] = new(LiveGuid, "Canlı GUID", "Live GUID", ShowText: true),
        [LiveTitle] = new(LiveTitle, "Canlı Parça Adı", "Live Track Title", ShowText: true),
        [LiveArtist] = new(LiveArtist, "Canlı Sanatçı", "Live Artist", ShowText: true),
        [LiveAlbum] = new(LiveAlbum, "Canlı Albüm", "Live Album", ShowText: true),
        [LiveFolder] = new(LiveFolder, "Canlı Klasör", "Live Folder", ShowText: true),
        [LiveFormat] = new(LiveFormat, "Canlı Format", "Live Format", ShowText: true),
        [LiveBitrate] = new(LiveBitrate, "Canlı Bit Hızı", "Live Bitrate", ShowText: true),
        [LiveDuration] = new(LiveDuration, "Canlı Süre", "Live Duration", ShowText: true),
        [LivePosition] = new(LivePosition, "Canlı Geçen Süre", "Live Elapsed Time", ShowText: true),
        [LiveRemaining] = new(LiveRemaining, "Canlı Kalan Süre", "Live Remaining Time", ShowText: true),
        [LiveFileSize] = new(LiveFileSize, "Canlı Boyut", "Live File Size", ShowText: true),
        [LiveRating] = new(LiveRating, "Canlı Puan", "Live Rating", ShowText: true),
        [LiveGain] = new(LiveGain, "Canlı Kazanç dB", "Live Gain dB", ShowText: true),
        [LivePlayCount] = new(LivePlayCount, "Canlı Çalma Sayısı", "Live Play Count", ShowText: true),
        [LiveSpeed] = new(LiveSpeed, "Canlı Hız", "Live Speed", ShowText: true),
        [LiveSpeedStep] = new(LiveSpeedStep, "Canlı Hız Hassasiyeti", "Live Speed Step", ShowText: true),
        [LivePitch] = new(LivePitch, "Canlı Ton (Pitch)", "Live Pitch", ShowText: true),
        [LiveVolume] = new(LiveVolume, "Canlı Ses %", "Live Volume %", ShowText: true),
        [LiveDspMode] = new(LiveDspMode, "Canlı Ses Modu", "Live Sound Mode", ShowText: true),
        [LiveAbLoop] = new(LiveAbLoop, "Canlı A-B Döngü", "Live A-B Loop", ShowText: true),
        [LiveSubsong] = new(LiveSubsong, "Canlı Alt-Parça", "Live Subsong", ShowText: true),
        [LiveSidecar] = new(LiveSidecar, "Canlı NFO / Sözler", "Live Sidecar Badge", ShowText: true),
        [LiveSleep] = new(LiveSleep, "Canlı Uyku Sayacı", "Live Sleep Timer", ShowText: true),
        [LiveQueue] = new(LiveQueue, "Canlı Sıradakiler", "Live Up Next Count", ShowText: true),
        [LiveDecoder] = new(LiveDecoder, "Canlı Dekoder", "Live Decoder", ShowText: true),
        [LiveVizMode] = new(LiveVizMode, "Canlı Dalga Modu", "Live Visualizer Mode", ShowText: true)
    };

    /// <summary>Raised whenever user-created custom buttons are added, edited, or deleted.</summary>
    public static event Action? Changed;

    /// <summary>Gets all registered live reactive badge specifications.</summary>
    public static IReadOnlyDictionary<string, ButtonActionSpec> LiveBadges => LiveBadgeSpecs;

    /// <summary>Returns a snapshot of all user-created parameterized custom buttons.</summary>
    public static IReadOnlyList<CustomUserButtonDefinition> GetCustomButtons()
    {
        lock (Sync)
        {
            return [.. EnsureLoadedLocked()];
        }
    }

    /// <summary>Finds a user-created custom button by its <c>custom:&lt;id&gt;</c> action identifier.</summary>
    /// <param name="actionId">Full action identifier or short ID.</param>
    /// <returns>Matching definition, or <see langword="null"/>.</returns>
    public static CustomUserButtonDefinition? FindCustomButton(string? actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId))
            return null;
        string rawId = actionId.StartsWith(CustomPrefix, StringComparison.OrdinalIgnoreCase)
            ? actionId[CustomPrefix.Length..]
            : actionId;

        lock (Sync)
        {
            return EnsureLoadedLocked().FirstOrDefault(b => string.Equals(b.Id, rawId, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>Creates and persists a new user-parameterized custom button.</summary>
    /// <param name="definition">Configured button definition.</param>
    /// <returns>Created button definition.</returns>
    public static CustomUserButtonDefinition CreateCustomButton(CustomUserButtonDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (string.IsNullOrWhiteSpace(definition.Id))
            definition.Id = Guid.NewGuid().ToString("N")[..8];

        lock (Sync)
        {
            var list = EnsureLoadedLocked();
            list.RemoveAll(b => string.Equals(b.Id, definition.Id, StringComparison.OrdinalIgnoreCase));
            list.Add(definition);
            PersistLocked(list);
        }

        Platform.HotkeyRegistry.EnsureDynamicActionRegistered(
            definition.ActionId,
            BuildButtonLabel(definition, "tr"),
            BuildButtonLabel(definition, "en"));

        Log($"Created custom user button; id={definition.ActionId}; kind={definition.Kind}; num={definition.NumericValue}; text='{definition.TextValue}'", isRun: IsLogEnabled);
        NotifyChanged();
        return definition;
    }

    /// <summary>Deletes a user-created custom button and removes placed instances across all toolbar zones.</summary>
    /// <param name="idOrActionId">Custom button ID or full <c>custom:&lt;id&gt;</c> action ID.</param>
    /// <returns><see langword="true"/> when removed.</returns>
    public static bool DeleteCustomButton(string idOrActionId)
    {
        if (string.IsNullOrWhiteSpace(idOrActionId))
            return false;

        string rawId = idOrActionId.StartsWith(CustomPrefix, StringComparison.OrdinalIgnoreCase)
            ? idOrActionId[CustomPrefix.Length..]
            : idOrActionId;
        string fullActionId = CustomPrefix + rawId;

        bool removed;
        lock (Sync)
        {
            var list = EnsureLoadedLocked();
            removed = list.RemoveAll(b => string.Equals(b.Id, rawId, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
                PersistLocked(list);
        }

        if (removed)
        {
            LayoutService.PurgeActionFromAllZones(fullActionId);
            Log($"Deleted custom user button; actionId={fullActionId}", isRun: IsLogEnabled);
            NotifyChanged();
        }
        return removed;
    }

    /// <summary>Resolves a <see cref="ButtonActionSpec"/> for custom user buttons (<c>custom:*</c>) or live reactive badges (<c>live:*</c>).</summary>
    /// <param name="actionId">Candidate action identifier.</param>
    /// <param name="spec">Resolved specification when found.</param>
    /// <returns><see langword="true"/> when resolved.</returns>
    public static bool TryResolveDynamicSpec(string? actionId, out ButtonActionSpec spec)
    {
        spec = default!;
        if (string.IsNullOrWhiteSpace(actionId))
            return false;

        if (LiveBadgeSpecs.TryGetValue(actionId, out var liveSpec))
        {
            spec = liveSpec;
            return true;
        }

        if (actionId.StartsWith(CustomPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var def = FindCustomButton(actionId);
            if (def is not null)
            {
                string tr = BuildButtonLabel(def, "tr");
                string en = BuildButtonLabel(def, "en");
                spec = new ButtonActionSpec(def.ActionId, tr, en, IsAccent: false, ShowText: true);
                return true;
            }
        }

        return false;
    }

    /// <summary>Builds the concise display badge label for a custom user button.</summary>
    /// <param name="def">Custom button definition.</param>
    /// <param name="lang">Language code (<c>tr</c> or <c>en</c>).</param>
    /// <returns>Human-readable button badge text.</returns>
    public static string BuildButtonLabel(CustomUserButtonDefinition def, string lang = "tr")
    {
        if (!string.IsNullOrWhiteSpace(def.CustomLabel))
            return def.CustomLabel.Trim();

        bool tr = string.Equals(lang, "tr", StringComparison.OrdinalIgnoreCase);
        string numFmt = Math.Abs(def.NumericValue - Math.Round(def.NumericValue)) < 0.005
            ? Math.Round(def.NumericValue).ToString("0", CultureInfo.InvariantCulture)
            : def.NumericValue.ToString("0.##", CultureInfo.InvariantCulture);

        return def.Kind switch
        {
            CustomButtonKind.SeekSeconds => def.NumericValue >= 0
                ? (tr ? $"+{numFmt} sn" : $"+{numFmt}s")
                : (tr ? $"{numFmt} sn" : $"{numFmt}s"),
            CustomButtonKind.SetSpeed => $"{def.NumericValue.ToString("0.##", CultureInfo.InvariantCulture)}x",
            CustomButtonKind.StepSpeed => def.NumericValue >= 0
                ? $"+{def.NumericValue.ToString("0.##", CultureInfo.InvariantCulture)}x"
                : $"{def.NumericValue.ToString("0.##", CultureInfo.InvariantCulture)}x",
            CustomButtonKind.SetVolume => $"{Math.Round(def.NumericValue)}%",
            CustomButtonKind.StepVolume => def.NumericValue >= 0
                ? $"+{Math.Round(def.NumericValue)}%"
                : $"{Math.Round(def.NumericValue)}%",
            CustomButtonKind.QuickAbLoop => tr ? $"A-B {numFmt}sn" : $"A-B {numFmt}s",
            CustomButtonKind.StampHashtag => NormalizeHashtag(def.TextValue),
            CustomButtonKind.AddToTargetPlaylist => $"+ {ResolvePlaylistDisplayName(def.TextValue)}",
            CustomButtonKind.ApplyAudioProfile => string.IsNullOrWhiteSpace(def.TextValue) ? "DSP" : def.TextValue,
            _ => tr ? "Özel" : "Custom"
        };
    }

    /// <summary>Builds a descriptive tooltip explaining what a custom button does.</summary>
    /// <param name="def">Custom button definition.</param>
    /// <param name="lang">Language code (<c>tr</c> or <c>en</c>).</param>
    /// <returns>Localized tooltip text.</returns>
    public static string BuildButtonTooltip(CustomUserButtonDefinition def, string lang = "tr")
    {
        bool tr = string.Equals(lang, "tr", StringComparison.OrdinalIgnoreCase);
        string num = def.NumericValue.ToString("0.##", CultureInfo.InvariantCulture);
        return def.Kind switch
        {
            CustomButtonKind.SeekSeconds => def.NumericValue >= 0
                ? (tr ? $"{num} saniye ileri sar" : $"Seek forward {num} seconds")
                : (tr ? $"{Math.Abs(def.NumericValue):0.##} saniye geri sar" : $"Seek backward {Math.Abs(def.NumericValue):0.##} seconds"),
            CustomButtonKind.SetSpeed => tr ? $"Oynatma hızını {num}x yap" : $"Set playback speed to {num}x",
            CustomButtonKind.StepSpeed => tr ? $"Oynatma hızını {(def.NumericValue >= 0 ? "+" : "")}{num}x değiştir" : $"Step playback speed by {(def.NumericValue >= 0 ? "+" : "")}{num}x",
            CustomButtonKind.SetVolume => tr ? $"Sesi %{Math.Round(def.NumericValue)} yap" : $"Set volume to {Math.Round(def.NumericValue)}%",
            CustomButtonKind.StepVolume => tr ? $"Sesi {(def.NumericValue >= 0 ? "+" : "")}%{Math.Round(def.NumericValue)} değiştir" : $"Step volume by {(def.NumericValue >= 0 ? "+" : "")}{Math.Round(def.NumericValue)}%",
            CustomButtonKind.QuickAbLoop => tr ? $"Anlık konumdan {num} saniyelik A-B döngüsü kur" : $"Set {num}-second A-B loop from current position",
            CustomButtonKind.StampHashtag => tr ? $"Çalan parçaya {NormalizeHashtag(def.TextValue)} etiketini ekle/çıkar" : $"Toggle {NormalizeHashtag(def.TextValue)} on current track",
            CustomButtonKind.AddToTargetPlaylist => tr ? $"Çalan parçayı '{ResolvePlaylistDisplayName(def.TextValue)}' listesine ekle" : $"Add current track to '{ResolvePlaylistDisplayName(def.TextValue)}'",
            CustomButtonKind.ApplyAudioProfile => tr ? $"Ses profilini uygula: {def.TextValue}" : $"Apply sound profile: {def.TextValue}",
            _ => BuildButtonLabel(def, lang)
        };
    }

    /// <summary>
    /// Evaluates the live reactive text of a <c>live:*</c> badge against the currently playing (or active/selected) track
    /// so cloned badges anywhere on the stage automatically update whenever tracks or audio telemetry change.
    /// </summary>
    /// <param name="actionId">Live badge action identifier (<c>live:guid</c>, <c>live:bitrate</c>, etc.).</param>
    /// <param name="activeTrackOverride">Optional fallback track when playback is stopped.</param>
    /// <returns>Live display text and tooltip tuple.</returns>
    public static (string Text, string Tooltip) EvaluateLiveBadge(string actionId, TrackItem? activeTrackOverride = null)
    {
        TrackItem? tr = AudioEngine.CurrentTrack ?? activeTrackOverride ?? PlaylistService.SelectedTrack;
        bool isTr = LocManager.Current == "tr";

        switch (actionId.ToLowerInvariant())
        {
            case LiveGuid:
            {
                string guid = tr?.TrackGuid ?? string.Empty;
                if (string.IsNullOrWhiteSpace(guid))
                    return ("⧇ —", isTr ? "GUID henüz atanmadı (tıkla: damgala/kopyala)" : "No GUID stamped yet (click to stamp/copy)");
                string shortGuid = guid.Length > 8 ? guid[..8] : guid;
                return ($"⧇{shortGuid}", $"⧇{guid}⧇");
            }
            case LiveTitle:
                return (tr?.DisplayTitle ?? "—", tr?.FilePath ?? (isTr ? "Parça Adı" : "Track Title"));
            case LiveArtist:
                return (!string.IsNullOrWhiteSpace(tr?.Artist) ? tr.Artist! : "—", isTr ? "Sanatçı" : "Artist");
            case LiveAlbum:
                return (!string.IsNullOrWhiteSpace(tr?.Album) ? tr.Album! : "—", isTr ? "Albüm" : "Album");
            case LiveFolder:
                return (!string.IsNullOrWhiteSpace(tr?.FolderName) ? $"📁 {tr.FolderName}" : "📁 —", tr?.FilePath ?? (isTr ? "Klasörde Göster" : "Reveal in Folder"));
            case LiveFormat:
                return (tr is not null ? tr.FormatBadge : "FMT", AudioEngine.ActiveDecoderName ?? "Decoder");
            case LiveBitrate:
            {
                int kbps = tr?.BitrateKbps ?? 0;
                return (kbps > 0 ? $"{kbps} kbps" : (tr?.FormatBadge ?? "—"), isTr ? "Bit Hızı" : "Bitrate");
            }
            case LiveDuration:
            {
                double sec = AudioEngine.CurrentTrack == tr && AudioEngine.Duration.TotalSeconds > 0
                    ? AudioEngine.Duration.TotalSeconds
                    : (tr?.DurationSeconds ?? 0);
                return (sec > 0 ? TrackItem.FormatTime(TimeSpan.FromSeconds(sec)) : "00:00", isTr ? "Parça Süresi" : "Track Duration");
            }
            case LiveFileSize:
            {
                long bytes = tr?.EnsureFileSizeCached() ?? 0;
                string human = bytes >= 1048576 ? $"{bytes / 1048576.0:0.1} MB" : bytes > 0 ? $"{Math.Max(1, bytes / 1024)} KB" : "—";
                return (human, isTr ? "Dosya Boyutu" : "File Size");
            }
            case LiveRating:
            {
                int r = Math.Clamp(tr?.Rating ?? 0, 0, 5);
                string stars = r > 0 ? $"★{r}" : "☆0";
                return (stars, isTr ? "Parça Puanı (Tıkla: +1 ★)" : "Track Rating (Click: +1 ★)");
            }
            case LiveGain:
            {
                float g = tr?.GainDb ?? 0f;
                string txt = Math.Abs(g) < 0.05f ? "0 dB" : $"{(g > 0 ? "+" : "")}{g:0.0} dB";
                return (txt, isTr ? "Parça Ses Telafisi" : "Track Gain Offset");
            }
            case LivePlayCount:
                return ($"▶ {tr?.PlayCount ?? 0}", isTr ? "Çalma Sayısı" : "Play Count");
            case LiveSpeed:
                return ($"{AudioEngine.PlaybackSpeed:0.00}x", isTr ? $"Oynatma Hızı · Δ{AudioEngine.PlaybackSpeedStep:0.00}x (Tıkla: 1.00x)" : $"Playback Speed · Δ{AudioEngine.PlaybackSpeedStep:0.00}x (Click: 1.00x)");
            case LiveSpeedStep:
                return ($"Δ{AudioEngine.PlaybackSpeedStep:0.00}x", isTr ? "Hız Hassasiyeti (Mouse 5: +0.01 · Mouse 4: -0.01)" : "Speed Step (Mouse 5: +0.01 · Mouse 4: -0.01)");
            case LivePitch:
            {
                float st = AudioEngine.PitchSemitones;
                string pTxt = MathF.Abs(st) < 0.01f
                    ? (AudioEngine.PreservePitchOnSpeed ? (isTr ? "Ton Kilitli" : "Pitch Lock") : (isTr ? "Teyp Tonu" : "Tape Pitch"))
                    : $"{(st > 0 ? "+" : "")}{st:0.#} st";
                return (pTxt, isTr ? "Ses Tonu / Ton Koruma (Tıkla: Aç/Kapat veya Sıfırla)" : "Musical Pitch / Preserve Pitch");
            }
            case LiveVolume:
            {
                float volPct = AudioEngine.Volume * 100f;
                string badge = AudioEngine.IsMuted
                    ? "MUTE"
                    : (MathF.Abs(volPct - MathF.Round(volPct)) < 0.001f ? $"{MathF.Round(volPct):0}%" : $"{volPct:0.##}%");
                string exactTip = isTr
                    ? $"Ses: {AudioEngine.Volume.ToString("G9", CultureInfo.InvariantCulture)} (Δ={AudioEngine.VolumeWheelStep.ToString("G9", CultureInfo.InvariantCulture)})"
                    : $"Volume: {AudioEngine.Volume.ToString("G9", CultureInfo.InvariantCulture)} (Δ={AudioEngine.VolumeWheelStep.ToString("G9", CultureInfo.InvariantCulture)})";
                return (badge, exactTip);
            }
            case LiveDspMode:
            {
                string mode = AudioEngine.Enhancer.Enabled ? AudioEngine.Enhancer.ActivePreset : (isTr ? "DSP Kapalı" : "DSP Off");
                return (mode, isTr ? "Ses Kalite Modülü (Tıkla: Sonraki Mod)" : "Audio Enhancer Profile (Click: Cycle)");
            }
            case LivePosition:
                return (TrackItem.FormatTime(AudioEngine.Position), isTr ? "Geçen Süre (Tıkla: Zaman Damgası Kopyala)" : "Elapsed Time (Click: Copy Timestamp)");
            case LiveRemaining:
            {
                TimeSpan rem = AudioEngine.Duration > AudioEngine.Position ? AudioEngine.Duration - AudioEngine.Position : TimeSpan.Zero;
                return ("-" + TrackItem.FormatTime(rem), isTr ? "Kalan Süre" : "Remaining Time");
            }
            case LiveAbLoop:
                return (AudioEngine.LoopA is { } a
                    ? (AudioEngine.LoopB is { } b ? $"A {TrackItem.FormatTime(a)}→{TrackItem.FormatTime(b)}" : $"A {TrackItem.FormatTime(a)}…")
                    : "A-B", isTr ? "A-B Döngü" : "A-B Loop");
            case LiveSubsong:
                return ($"{AudioEngine.CurrentSubsong + 1}/{Math.Max(1, AudioEngine.SubsongCount)}", isTr ? "Alt-Parça" : "Subsong");
            case LiveSidecar:
                return (AudioEngine.ActiveSidecarBundle is { HasAny: true } sc ? sc.BadgeText : "NFO/LYR", isTr ? "Yan Dosya / Sözler" : "Sidecar NFO / Lyrics");
            case LiveSleep:
                return (AudioEngine.SleepTimerRemaining is { } sr ? $"⏱ {(int)sr.TotalMinutes:D2}:{sr.Seconds:D2}" : "⏱", isTr ? "Uyku Zamanlayıcı" : "Sleep Timer");
            case LiveQueue:
                return (AudioEngine.UpNextQueue.Count > 0 ? $"Q:{AudioEngine.UpNextQueue.Count}" : "Q", isTr ? "Sıradakiler" : "Up Next");
            case LiveDecoder:
                return (!string.IsNullOrWhiteSpace(AudioEngine.ActiveDecoderName) ? AudioEngine.ActiveDecoderName : "DSP", isTr ? "Aktif Dekoder" : "Active Decoder");
            case LiveVizMode:
                return (AppSettings.VisualizerOverlayVisible.Value ? (AppSettings.VisualizerMode.Value ?? "Viz") : (isTr ? "Dalga Kapalı" : "Viz Off"), isTr ? "Dalga Görselleştirici" : "Visualizer");
            default:
                return (actionId, actionId);
        }
    }

    public static string NormalizeHashtag(string? raw)
    {
        string clean = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(clean))
            return "#tag";
        return clean.StartsWith('#') ? clean : "#" + clean;
    }

    static string ResolvePlaylistDisplayName(string? idOrName)
    {
        if (string.IsNullOrWhiteSpace(idOrName))
            return "Playlist";
        var pl = PlaylistService.Playlists.FirstOrDefault(p =>
            string.Equals(p.Id, idOrName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Name, idOrName, StringComparison.OrdinalIgnoreCase));
        return pl?.Name ?? idOrName;
    }

    static List<CustomUserButtonDefinition> EnsureLoadedLocked()
    {
        if (_customButtons is not null)
            return _customButtons;

        _customButtons = [];
        string raw = AppSettings.CustomUserButtonsJson.Value;
        if (!string.IsNullOrWhiteSpace(raw) && raw.Trim() != "[]" && raw.Trim() != "{}")
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<CustomUserButtonDefinition>>(raw);
                if (parsed is not null)
                {
                    foreach (var item in parsed)
                    {
                        if (!string.IsNullOrWhiteSpace(item.Id))
                            _customButtons.Add(item);
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"Failed parsing CustomUserButtonsJson; starting with empty custom button list: {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
                _customButtons.Clear();
            }
        }
        return _customButtons;
    }

    static void PersistLocked(List<CustomUserButtonDefinition> list)
    {
        AppSettings.CustomUserButtonsJson.Value = list.Count == 0
            ? "[]"
            : JsonSerializer.Serialize(list);
        ApplicationServices.ScheduleSaveSettings();
    }

    static void NotifyChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) { Log($"CustomButtonCatalog.Changed subscriber failed: {ex.Message}", LogLevel.Warning, isRun: IsLogEnabled); }
    }
}
