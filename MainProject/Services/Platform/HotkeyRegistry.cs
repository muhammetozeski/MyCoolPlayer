using System.Text.Json;
using MyCoolPlayer.MainProject.Infrastructure;
using AppSettings = MyCoolPlayer.MainProject.Infrastructure.Settings;

namespace MyCoolPlayer.MainProject.Services.Platform;

/// <summary>Single source of truth for application keyboard shortcuts, Turkish-Q friendly defaults, and user-customizable bindings.</summary>
public static class HotkeyRegistry
{
    const bool IsLogEnabled = true;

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

    static readonly Lock Sync = new();
    static Dictionary<string, string>? _customBindings;

    /// <summary>Raised whenever user custom hotkey bindings are updated or reset.</summary>
    public static event Action? BindingsChanged;

    /// <summary>Returns all registered shortcut definitions in display order.</summary>
    /// <returns>Ordered catalog of hotkey definitions.</returns>
    public static IReadOnlyList<HotkeyDefinition> GetAll() => Catalog;

    /// <summary>Returns the currently active key chord for <paramref name="actionId"/> (custom override if set, otherwise default).</summary>
    /// <param name="actionId">Stable action identifier.</param>
    /// <returns>Human-readable normalized key chord.</returns>
    public static string GetActiveChord(string actionId)
    {
        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            if (bindings.TryGetValue(actionId, out string? customChord) && !string.IsNullOrWhiteSpace(customChord))
                return customChord;
        }
        foreach (var definition in Catalog)
        {
            if (string.Equals(definition.ActionId, actionId, StringComparison.OrdinalIgnoreCase))
                return definition.DefaultChord;
        }
        return string.Empty;
    }

    /// <summary>Returns whether <paramref name="actionId"/> currently has a user-defined binding different from its default.</summary>
    /// <param name="actionId">Stable action identifier.</param>
    /// <returns><see langword="true"/> when customized.</returns>
    public static bool IsCustomized(string actionId)
    {
        lock (Sync)
        {
            return EnsureLoadedLocked().ContainsKey(actionId);
        }
    }

    /// <summary>Returns whether any shortcut currently has a user override.</summary>
    /// <returns><see langword="true"/> if at least one custom binding exists.</returns>
    public static bool HasAnyCustomization()
    {
        lock (Sync)
            return EnsureLoadedLocked().Count > 0;
    }

    /// <summary>Assigns a custom key chord to <paramref name="actionId"/>, clearing conflicting custom assignments on the same chord.</summary>
    /// <param name="actionId">Target action identifier.</param>
    /// <param name="chord">Normalized key chord such as <c>Ctrl+Shift+R</c> or <c>F9</c>.</param>
    public static void SetCustomChord(string actionId, string chord)
    {
        string normalized = NormalizeChord(chord);
        if (string.IsNullOrWhiteSpace(actionId) || string.IsNullOrWhiteSpace(normalized))
            return;

        HotkeyDefinition? definition = null;
        foreach (var candidate in Catalog)
        {
            if (string.Equals(candidate.ActionId, actionId, StringComparison.OrdinalIgnoreCase))
            {
                definition = candidate;
                break;
            }
        }
        if (definition is null || !definition.Customizable)
            return;

        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            foreach (string conflictingAction in bindings.Where(entry => string.Equals(entry.Value, normalized, StringComparison.OrdinalIgnoreCase)).Select(static entry => entry.Key).ToList())
                bindings.Remove(conflictingAction);

            if (string.Equals(normalized, definition.DefaultChord, StringComparison.OrdinalIgnoreCase))
                bindings.Remove(definition.ActionId);
            else
                bindings[definition.ActionId] = normalized;

            PersistLocked(bindings);
        }

        Log($"Hotkey binding updated; actionId={definition.ActionId}; chord='{normalized}'", isRun: IsLogEnabled);
        BindingsChanged?.Invoke();
    }

    /// <summary>Restores a single shortcut action to its default key chord.</summary>
    /// <param name="actionId">Action identifier to reset.</param>
    public static void ResetAction(string actionId)
    {
        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            if (!bindings.Remove(actionId))
                return;
            PersistLocked(bindings);
        }

        Log($"Hotkey binding reset to default; actionId={actionId}", isRun: IsLogEnabled);
        BindingsChanged?.Invoke();
    }

    /// <summary>Clears all custom key bindings and restores every shortcut to its default chord.</summary>
    public static void ResetAll()
    {
        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            if (bindings.Count == 0)
                return;
            bindings.Clear();
            PersistLocked(bindings);
        }

        Log("All custom hotkey bindings reset to defaults", isRun: IsLogEnabled);
        BindingsChanged?.Invoke();
    }

    /// <summary>
    /// Resolves a keyboard event to a registered customizable action identifier: checks user overrides first,
    /// and matches default chords only for actions that have not been rebound to another chord.
    /// Also reports whether the pressed chord's default action was reassigned away so legacy fallbacks do not fire it.
    /// </summary>
    /// <param name="code">Browser/DOM key code (may include <c>Alt</c> prefix from <c>Visualizer.js</c>).</param>
    /// <param name="key">DOM key value.</param>
    /// <param name="ctrl">Whether Control is held.</param>
    /// <param name="shift">Whether Shift is held.</param>
    /// <param name="matchedActionId">Resolved action identifier when matched.</param>
    /// <param name="defaultWasReassigned">True when this chord belonged to a default action that the user rebound elsewhere.</param>
    /// <returns><see langword="true"/> when an active shortcut action matched.</returns>
    public static bool TryResolveAction(
        string code,
        string key,
        bool ctrl,
        bool shift,
        out string matchedActionId,
        out bool defaultWasReassigned)
    {
        matchedActionId = string.Empty;
        defaultWasReassigned = false;
        string chord = BuildChordFromEvent(code, key, ctrl, shift);
        if (string.IsNullOrEmpty(chord))
            return false;

        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            foreach (var entry in bindings)
            {
                if (string.Equals(entry.Value, chord, StringComparison.OrdinalIgnoreCase))
                {
                    matchedActionId = entry.Key;
                    return true;
                }
            }

            // Support Shift+V / Shift+Alt+X reverse-direction variants when base chord is not overridden
            string chordWithoutShift = shift && chord.Contains("Shift+", StringComparison.Ordinal)
                ? chord.Replace("Shift+", string.Empty, StringComparison.Ordinal)
                : string.Empty;

            foreach (var definition in Catalog)
            {
                if (!definition.Customizable)
                    continue;

                if (string.Equals(definition.DefaultChord, chord, StringComparison.OrdinalIgnoreCase))
                {
                    if (bindings.ContainsKey(definition.ActionId))
                    {
                        defaultWasReassigned = true;
                        continue;
                    }
                    matchedActionId = definition.ActionId;
                    return true;
                }

                if (!string.IsNullOrEmpty(chordWithoutShift) &&
                    definition.ActionId is "cycle-vis" or "eq-cycle" &&
                    string.Equals(definition.DefaultChord, chordWithoutShift, StringComparison.OrdinalIgnoreCase) &&
                    !bindings.ContainsKey(definition.ActionId))
                {
                    matchedActionId = definition.ActionId;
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
    /// <returns>Normalized chord string, or empty string for pure modifier keys.</returns>
    public static string BuildChordFromEvent(string code, string key, bool ctrl, bool shift, bool alt = false)
    {
        string rawCode = code ?? string.Empty;
        if (!alt && rawCode.StartsWith("Alt", StringComparison.Ordinal) && rawCode.Length > 3)
        {
            alt = true;
            rawCode = rawCode[3..];
        }

        string baseKey = NormalizeKeyToken(rawCode, key ?? string.Empty);
        if (string.IsNullOrEmpty(baseKey))
            return string.Empty;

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

        if (code.Length is 2 or 3 && code[0] == 'F' && int.TryParse(code[1..], out int functionNumber) && functionNumber is >= 1 and <= 12)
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
        string rawJson = AppSettings.CustomHotkeysJson.Value;
        if (!string.IsNullOrWhiteSpace(rawJson) && rawJson.Trim() != "{}")
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(rawJson);
                if (parsed is not null)
                {
                    foreach (var entry in parsed)
                    {
                        if (!string.IsNullOrWhiteSpace(entry.Key) && !string.IsNullOrWhiteSpace(entry.Value))
                            _customBindings[entry.Key] = entry.Value.Trim();
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"Failed parsing CustomHotkeysJson; reverting to default hotkeys; error={ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
                _customBindings.Clear();
            }
        }
        return _customBindings;
    }

    static void PersistLocked(Dictionary<string, string> bindings)
    {
        AppSettings.CustomHotkeysJson.Value = bindings.Count == 0
            ? "{}"
            : JsonSerializer.Serialize(bindings);
        ApplicationServices.ScheduleSaveSettings();
    }
}
