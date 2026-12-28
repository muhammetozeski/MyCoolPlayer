using System.Text.Json;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.Services.Platform;

/// <summary>Single source of truth for application keyboard shortcuts, Turkish-Q friendly defaults, and user-customizable bindings.</summary>
public static class HotkeyRegistry
{
    /// <summary>Describes a single bindable application shortcut entry.</summary>
    /// <param name="ActionId">Stable action identifier matched by the global keyboard dispatcher.</param>
    /// <param name="CategoryTr">Turkish category heading.</param>
    /// <param name="CategoryEn">English category heading.</param>
    /// <param name="LabelTr">Clear Turkish description of the action.</param>
    /// <param name="LabelEn">Clear English description of the action.</param>
    /// <param name="DefaultChord">Default normalized key chord (for example <c>R</c>, <c>Ctrl+H</c>, <c>F6</c>).</param>
    /// <param name="Customizable">Whether the user can rebind this shortcut in the Shortcuts panel.</param>
    public sealed record HotkeyDefinition(
        string ActionId,
        string CategoryTr,
        string CategoryEn,
        string LabelTr,
        string LabelEn,
        string DefaultChord,
        bool Customizable = true);

    static readonly IReadOnlyList<HotkeyDefinition> Catalog =
    [
        // Playback
        new("play-pause", "Oynatma", "Playback", "Oynat / Duraklat", "Play / Pause", "Space"),
        new("restart-track", "Oynatma", "Playback", "Parçayı Başa Sar (00:00)", "Restart Track (00:00)", "0"),
        new("next-track", "Oynatma", "Playback", "Sonraki Parça", "Next Track", "N"),
        new("prev-track", "Oynatma", "Playback", "Önceki Parça", "Previous Track", "P"),
        new("shuffle", "Oynatma", "Playback", "Karışık Çalma Aç / Kapat", "Toggle Shuffle", "S"),
        new("repeat", "Oynatma", "Playback", "Tekrar Modu (Kapalı / Tümü / Tek)", "Cycle Repeat (Off / All / One)", "R"),
        new("mute", "Oynatma", "Playback", "Sesi Kapat / Aç (Mute)", "Toggle Mute", "M"),
        new("dim", "Oynatma", "Playback", "Stüdyo DIM (%25 Ses)", "Studio DIM (25% Volume)", "Shift+M"),
        new("speed-reset", "Oynatma", "Playback", "Oynatma Hızını 1.0x Yap", "Reset Playback Speed (1.0x)", "Backspace"),
        new("random-discovery", "Oynatma", "Playback", "Rastgele Keşif (Tüm Kütüphane)", "Random Discovery (Library)", "Shift+D"),
        new("random-active", "Oynatma", "Playback", "Aktif Listeden Rastgele Parça", "Random Track in Active Playlist", "Alt+R"),
        new("seek-nav", "Oynatma", "Playback", "5sn Sar (+Shift: 30sn · +Ctrl: Parça Değiştir)", "Seek ±5s (+Shift: ±30s · +Ctrl: Prev/Next)", "← / →", Customizable: false),
        new("vol-speed", "Oynatma", "Playback", "Ses ±%5 (+Ctrl: ±%1 · +Shift: Hız ±0.05x)", "Volume ±5% (+Ctrl: ±1% · +Shift: Speed ±0.05x)", "↑ / ↓", Customizable: false),

        // A-B Loop & Bookmarks
        new("ab-set-a", "A-B Döngü & Yer İmleri", "A-B Loop & Bookmarks", "A-B Başlangıç Noktası Koy (A)", "Set A-B Loop Start (A)", "F6"),
        new("ab-set-b", "A-B Döngü & Yer İmleri", "A-B Loop & Bookmarks", "A-B Bitiş Noktası Koy (B)", "Set A-B Loop End (B)", "F7"),
        new("ab-clear", "A-B Döngü & Yer İmleri", "A-B Loop & Bookmarks", "A-B Döngüsünü Temizle", "Clear A-B Loop", "F8"),
        new("bookmark-add", "A-B Döngü & Yer İmleri", "A-B Loop & Bookmarks", "Hızlı Yer İmi Ekle", "Add Quick Bookmark", "B"),
        new("bookmark-named", "A-B Döngü & Yer İmleri", "A-B Loop & Bookmarks", "İsimli Yer İmi Ekle", "Add Named Bookmark", "Shift+B"),
        new("bookmark-step", "A-B Döngü & Yer İmleri", "A-B Loop & Bookmarks", "Önceki / Sonraki Yer İmine Atla", "Jump to Previous / Next Bookmark", ", / .", Customizable: false),

        // Windows & Panels
        new("palette", "Pencereler & Görünüm", "Windows & Views", "Komut Paletini Aç / Kapat", "Toggle Command Palette", "Ctrl+K"),
        new("history", "Pencereler & Görünüm", "Windows & Views", "Son Çalınanlar Geçmişi", "Playback History", "Ctrl+H"),
        new("queue-window", "Pencereler & Görünüm", "Windows & Views", "Kuyruk Penceresi (Up Next)", "Up Next Queue Window", "Shift+Q"),
        new("shade-mode", "Pencereler & Görünüm", "Windows & Views", "Kompakt Şerit Modu (Shade)", "Toggle Shade Mode", "Shift+S"),
        new("toggle-eq", "Pencereler & Görünüm", "Windows & Views", "10-Bant Ekolayzır Penceresi", "Toggle 10-Band Equalizer", "X"),
        new("toggle-tracker", "Pencereler & Görünüm", "Windows & Views", "Keygen Tracker Penceresi", "Toggle Keygen Tracker", "T"),
        new("toggle-culture", "Pencereler & Görünüm", "Windows & Views", "Parça Bilgisi & Kültür Penceresi", "Track Info & Culture Window", "I"),
        new("toggle-sidecar", "Pencereler & Görünüm", "Windows & Views", "NFO / Sözler / Kültür Aç", "Open NFO / Lyrics / Culture", "C"),
        new("cycle-vis", "Pencereler & Görünüm", "Windows & Views", "Sonraki Görselleştirici Modu (+Shift: Önceki)", "Next Visualizer Mode (+Shift: Prev)", "V"),
        new("arrange-windows", "Pencereler & Görünüm", "Windows & Views", "Tüm Açık Pencereleri Hizala", "Arrange All Open Windows", "Alt+W"),
        new("eq-cycle", "Pencereler & Görünüm", "Windows & Views", "Sonraki EQ Ön Ayarı (+Shift: Önceki)", "Cycle EQ Preset (+Shift: Prev)", "Alt+X"),
        new("shortcuts-help", "Pencereler & Görünüm", "Windows & Views", "Klavye Kısayolları Penceresi", "Keyboard Shortcuts Window", "F1"),

        // Library & Editing
        new("search-tracks", "Liste & Düzenleme", "Library & Editing", "Parça Listesinde Ara", "Search in Track List", "Ctrl+F"),
        new("focus-playing", "Liste & Düzenleme", "Library & Editing", "Çalan Parçaya Odaklan", "Scroll to Playing Track", "G"),
        new("enqueue-selected", "Liste & Düzenleme", "Library & Editing", "Seçili Parçayı Kuyruğa Ekle", "Enqueue Selected Track", "Q"),
        new("edit-note", "Liste & Düzenleme", "Library & Editing", "Parça Notu / #Etiket Düzenle", "Edit Track Note / #Tags", "E"),
        new("rename-playlist", "Liste & Düzenleme", "Library & Editing", "Aktif Listeyi Yeniden Adlandır", "Rename Active Playlist", "F2"),
        new("undo", "Liste & Düzenleme", "Library & Editing", "Son İşlemi Geri Al (Undo)", "Undo Last Action", "Ctrl+Z"),
        new("redo", "Liste & Düzenleme", "Library & Editing", "Geri Alınanı İleri Al (Redo)", "Redo Action", "Ctrl+Y"),
        new("select-all", "Liste & Düzenleme", "Library & Editing", "Listedeki Tüm Parçaları Seç", "Select All Visible Tracks", "Ctrl+A", Customizable: false),
        new("rate-stars", "Liste & Düzenleme", "Library & Editing", "Parçaya ★0–★5 Puan Ver", "Rate Track ★0–★5", "Ctrl+0..5", Customizable: false),
        new("slot-add", "Liste & Düzenleme", "Library & Editing", "Çalan/Seçili Parçayı 1–9 Slot Listesine Ekle", "Add Track to Quick Slot 1–9", "1 – 9", Customizable: false),
        new("copy-paste", "Liste & Düzenleme", "Library & Editing", "Adı Kopyala (+Shift: Dosya Yolu) · Yapıştır", "Copy Name (+Shift: Path) · Paste Paths", "Ctrl+C / Ctrl+V", Customizable: false)
    ];

    static readonly object Sync = new();
    static Dictionary<string, string>? _customBindings;

    /// <summary>Raised whenever user custom hotkey bindings are updated or reset.</summary>
    public static event Action? BindingsChanged;

    /// <summary>Returns all registered shortcut definitions in display order.</summary>
    public static IReadOnlyList<HotkeyDefinition> GetAll() => Catalog;

    /// <summary>Returns the currently active key chord for <paramref name="actionId"/> (custom override if set, otherwise default).</summary>
    /// <param name="actionId">Stable action identifier.</param>
    public static string GetActiveChord(string actionId)
    {
        lock (Sync)
        {
            var map = EnsureLoadedLocked();
            if (map.TryGetValue(actionId, out string? custom) && !string.IsNullOrWhiteSpace(custom))
                return custom;
        }
        foreach (var def in Catalog)
        {
            if (string.Equals(def.ActionId, actionId, StringComparison.OrdinalIgnoreCase))
                return def.DefaultChord;
        }
        return string.Empty;
    }

    /// <summary>Returns whether <paramref name="actionId"/> currently has a user-defined binding different from its default.</summary>
    /// <param name="actionId">Stable action identifier.</param>
    public static bool IsCustomized(string actionId)
    {
        lock (Sync)
        {
            var map = EnsureLoadedLocked();
            return map.ContainsKey(actionId);
        }
    }

    /// <summary>Returns whether any shortcut currently has a user override.</summary>
    public static bool HasAnyCustomization()
    {
        lock (Sync)
            return EnsureLoadedLocked().Count > 0;
    }

    /// <summary>Assigns a custom key chord to <paramref name="actionId"/>, removing conflicting custom assignments on the same chord.</summary>
    /// <param name="actionId">Target action identifier.</param>
    /// <param name="chord">Normalized key chord such as <c>Ctrl+Shift+R</c> or <c>F9</c>.</param>
    public static void SetCustomChord(string actionId, string chord)
    {
        string normalized = NormalizeChord(chord);
        if (string.IsNullOrWhiteSpace(actionId) || string.IsNullOrWhiteSpace(normalized))
            return;

        HotkeyDefinition? def = null;
        foreach (var d in Catalog)
        {
            if (string.Equals(d.ActionId, actionId, StringComparison.OrdinalIgnoreCase))
            {
                def = d;
                break;
            }
        }
        if (def is null || !def.Customizable)
            return;

        lock (Sync)
        {
            var map = EnsureLoadedLocked();
            foreach (string existingKey in map.Where(kv => string.Equals(kv.Value, normalized, StringComparison.OrdinalIgnoreCase)).Select(kv => kv.Key).ToList())
                map.Remove(existingKey);

            if (string.Equals(normalized, def.DefaultChord, StringComparison.OrdinalIgnoreCase))
                map.Remove(def.ActionId);
            else
                map[def.ActionId] = normalized;

            PersistLocked(map);
        }
        BindingsChanged?.Invoke();
    }

    /// <summary>Restores a single shortcut action to its default key chord.</summary>
    /// <param name="actionId">Action identifier to reset.</param>
    public static void ResetAction(string actionId)
    {
        lock (Sync)
        {
            var map = EnsureLoadedLocked();
            if (!map.Remove(actionId)) return;
            PersistLocked(map);
        }
        BindingsChanged?.Invoke();
    }

    /// <summary>Clears all custom key bindings and restores every shortcut to its default chord.</summary>
    public static void ResetAll()
    {
        lock (Sync)
        {
            var map = EnsureLoadedLocked();
            if (map.Count == 0) return;
            map.Clear();
            PersistLocked(map);
        }
        BindingsChanged?.Invoke();
    }

    /// <summary>Attempts to match a keyboard event against custom user overrides first; also indicates whether the chord was reassigned away from its default action.</summary>
    /// <param name="code">Browser/DOM key code (may include <c>Alt</c> prefix from <c>Visualizer.js</c>).</param>
    /// <param name="key">DOM key value.</param>
    /// <param name="ctrl">Whether Control is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="matchedActionId">Matched custom action identifier if found.</param>
    /// <returns><c>true</c> if a custom binding matched the key chord.</returns>
    public static bool TryMatchCustomBinding(string code, string key, bool ctrl, bool shift, out string matchedActionId)
    {
        matchedActionId = string.Empty;
        string chord = BuildChordFromEvent(code, key, ctrl, shift);
        if (string.IsNullOrEmpty(chord)) return false;

        lock (Sync)
        {
            var map = EnsureLoadedLocked();
            foreach (var kv in map)
            {
                if (string.Equals(kv.Value, chord, StringComparison.OrdinalIgnoreCase))
                {
                    matchedActionId = kv.Key;
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>Builds a normalized human-readable chord string from a DOM keyboard event.</summary>
    /// <param name="code">DOM key code (supports <c>Alt</c>-prefixed codes emitted by the global key bridge).</param>
    /// <param name="key">DOM key text.</param>
    /// <param name="ctrl">Whether Ctrl modifier is held.</param>
    /// <param name="shift">Whether Shift modifier is held.</param>
    /// <param name="alt">Optional explicit Alt modifier flag.</param>
    public static string BuildChordFromEvent(string code, string key, bool ctrl, bool shift, bool alt = false)
    {
        string rawCode = code ?? string.Empty;
        if (!alt && rawCode.StartsWith("Alt", StringComparison.Ordinal) && rawCode.Length > 3)
        {
            alt = true;
            rawCode = rawCode[3..];
        }

        string baseKey = NormalizeKeyToken(rawCode, key ?? string.Empty);
        if (string.IsNullOrEmpty(baseKey)) return string.Empty;

        List<string> parts = [];
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift && baseKey.Length > 0 && baseKey != "Shift") parts.Add("Shift");
        parts.Add(baseKey);
        return string.Join("+", parts);
    }

    static string NormalizeKeyToken(string code, string key)
    {
        if (key is "Control" or "Shift" or "Alt" or "Meta" or "Dead" or "Unidentified")
            return string.Empty;

        if (code is "Space" || key == " ") return "Space";
        if (code is "Backspace" or "Escape" or "Enter" or "Delete" or "Tab" or "Home" or "End" or "PageUp" or "PageDown"
            or "ArrowUp" or "ArrowDown" or "ArrowLeft" or "ArrowRight")
            return code;

        if (code.Length is 2 or 3 && code[0] == 'F' && int.TryParse(code[1..], out int fn) && fn is >= 1 and <= 12)
            return code;

        if (code.StartsWith("Key", StringComparison.Ordinal) && code.Length == 4)
            return code[3..].ToUpperInvariant();

        if (code.StartsWith("Digit", StringComparison.Ordinal) && code.Length == 6)
            return code[5..];

        if (key.Length == 1 && !char.IsControl(key[0]))
            return key.ToUpperInvariant();

        return code;
    }

    static string NormalizeChord(string chord) => (chord ?? string.Empty).Trim();

    static Dictionary<string, string> EnsureLoadedLocked()
    {
        if (_customBindings is not null)
            return _customBindings;

        _customBindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string raw = AppSettings.CustomHotkeysJson.Value;
        if (!string.IsNullOrWhiteSpace(raw) && raw.Trim() != "{}")
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(raw);
                if (parsed is not null)
                {
                    foreach (var kv in parsed)
                    {
                        if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                            _customBindings[kv.Key] = kv.Value.Trim();
                    }
                }
            }
            catch
            {
                _customBindings.Clear();
            }
        }
        return _customBindings;
    }

    static void PersistLocked(Dictionary<string, string> map)
    {
        AppSettings.CustomHotkeysJson.Value = map.Count == 0
            ? "{}"
            : JsonSerializer.Serialize(map);
        Infrastructure.ApplicationServices.SaveSettings();
    }
}
