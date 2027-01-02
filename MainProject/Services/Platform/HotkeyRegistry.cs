using System.Text.Json;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Layout;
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
        new("toggle-preserve-pitch", "Oynatma", "Playback", "Hız Değişince Tonu Koru Aç / Kapat", "Toggle Preserve Pitch on Speed", ""),
        new("pitch-reset", "Oynatma", "Playback", "Ses Tonunu Sıfırla (0 st)", "Reset Pitch (0 st)", ""),
        new("seek-nav", "Oynatma", "Playback", "5sn Sar (+Shift: 30sn · +Ctrl: Parça Değiştir)", "Seek ±5s (+Shift: ±30s · +Ctrl: Prev/Next)", "← / →"),
        new("vol-speed", "Oynatma", "Playback", "Ses ±%5 (+Ctrl: ±%1 · +Shift: Hız ±Δ)", "Volume ±5% (+Ctrl: ±1% · +Shift: Speed ±Δ)", "↑ / ↓"),

        // A-B Loop & Bookmarks
        new("ab-set-a", "A-B Döngü & Yer İmleri", "A-B Loop & Bookmarks", "A-B Başlangıç Noktası Koy (A)", "Set A-B Loop Start (A)", "F6"),
        new("ab-set-b", "A-B Döngü & Yer İmleri", "A-B Loop & Bookmarks", "A-B Bitiş Noktası Koy (B)", "Set A-B Loop End (B)", "F7"),
        new("ab-clear", "A-B Döngü & Yer İmleri", "A-B Loop & Bookmarks", "A-B Döngüsünü Temizle", "Clear A-B Loop", "F8"),
        new("bookmark-add", "A-B Döngü & Yer İmleri", "A-B Loop & Bookmarks", "Hızlı Yer İmi Ekle", "Add Quick Bookmark", "B"),
        new("bookmark-named", "A-B Döngü & Yer İmleri", "A-B Loop & Bookmarks", "İsimli Yer İmi Ekle", "Add Named Bookmark", "Shift+B"),
        new("bookmark-step", "A-B Döngü & Yer İmleri", "A-B Loop & Bookmarks", "Önceki / Sonraki Yer İmine Atla", "Jump to Previous / Next Bookmark", ", / ."),

        // Windows & Panels
        new("palette", "Pencereler & Görünüm", "Windows & Views", "Komut Paletini Aç / Kapat", "Toggle Command Palette", "Ctrl+K"),
        new("history", "Pencereler & Görünüm", "Windows & Views", "Son Çalınanlar Geçmişi", "Playback History", "Ctrl+H"),
        new("switch-upnext", "Pencereler & Görünüm", "Windows & Views", "Sıradakiler Geçici Listesine Geç", "Switch to Ephemeral Up Next List", "Shift+Q"),
        new("toggle-visualizer-overlay", "Pencereler & Görünüm", "Windows & Views", "Dalga Formlarını Göster / Gizle", "Show / Hide Visualizer Overlay", "Alt+W"),
        new("add-visualizer-slot", "Pencereler & Görünüm", "Windows & Views", "Yeni Dalga Formu Ekle", "Add Visualizer Slot", ""),
        new("video-fullscreen", "Pencereler & Görünüm", "Windows & Views", "Ana Sahne / Video Tam Ekran", "Toggle Stage / Video Fullscreen", "F11"),
        new("hide-to-tray", "Pencereler & Görünüm", "Windows & Views", "Sistem Tepsisine (Tray) Gizle", "Hide to System Tray", ""),
        new("toggle-button-factory", "Pencereler & Görünüm", "Windows & Views", "Özel Buton Üretici Penceresi", "Toggle Custom Button Factory", "Alt+B"),
        new("audio-dsp-cycle", "Oynatma", "Playback", "Ses Kalite Modülü Değiştir", "Cycle Sound Enhancer Profile", "Alt+E"),
        new("shade-mode", "Pencereler & Görünüm", "Windows & Views", "Kompakt Şerit Modu (Shade)", "Toggle Shade Mode", "Shift+S"),
        new("toggle-eq", "Pencereler & Görünüm", "Windows & Views", "10-Bant Ekolayzır Penceresi", "Toggle 10-Band Equalizer", "X"),
        new("toggle-tracker", "Pencereler & Görünüm", "Windows & Views", "Keygen Tracker Penceresi", "Toggle Keygen Tracker", "T"),
        new("toggle-culture", "Pencereler & Görünüm", "Windows & Views", "Parça Bilgisi & Kültür Penceresi", "Track Info & Culture Window", "I"),
        new("toggle-sidecar", "Pencereler & Görünüm", "Windows & Views", "NFO / Sözler / Kültür Aç", "Open NFO / Lyrics / Culture", "C"),
        new("cycle-vis", "Pencereler & Görünüm", "Windows & Views", "Sonraki Görselleştirici Modu (+Shift: Önceki)", "Next Visualizer Mode (+Shift: Prev)", "V"),
        new("arrange-windows", "Pencereler & Görünüm", "Windows & Views", "Tüm Açık Pencereleri Hizala", "Arrange All Open Windows", ""),
        new("eq-cycle", "Pencereler & Görünüm", "Windows & Views", "Sonraki EQ Ön Ayarı (+Shift: Önceki)", "Cycle EQ Preset (+Shift: Prev)", "Alt+X"),
        new("shortcuts-help", "Pencereler & Görünüm", "Windows & Views", "Klavye Kısayolları Penceresi", "Keyboard Shortcuts Window", "F1"),

        // Library & Editing
        new("search-tracks", "Liste & Düzenleme", "Library & Editing", "Parça Listesinde Ara", "Search in Track List", "Ctrl+F"),
        new("add-folder", "Liste & Düzenleme", "Library & Editing", "Klasör Aç / Listeye Ekle", "Open / Add Folder", ""),
        new("reveal-track", "Liste & Düzenleme", "Library & Editing", "Çalan / Seçili Parçayı Klasörde Göster", "Reveal Track in Explorer", ""),
        new("save-upnext", "Liste & Düzenleme", "Library & Editing", "Sıradakiler Listesini Kalıcı Kaydet", "Save Up Next as Playlist", ""),
        new("focus-playing", "Liste & Düzenleme", "Library & Editing", "Çalan Parçaya Odaklan", "Scroll to Playing Track", "G"),
        new("enqueue-selected", "Liste & Düzenleme", "Library & Editing", "Seçili Parçayı Kuyruğa Ekle", "Enqueue Selected Track", "Q"),
        new("edit-note", "Liste & Düzenleme", "Library & Editing", "Parça Notu / #Etiket Düzenle", "Edit Track Note / #Tags", "E"),
        new("rename-playlist", "Liste & Düzenleme", "Library & Editing", "Aktif Listeyi Yeniden Adlandır", "Rename Active Playlist", "F2"),
        new("undo", "Liste & Düzenleme", "Library & Editing", "Son İşlemi Geri Al (Undo)", "Undo Last Action", "Ctrl+Z"),
        new("redo", "Liste & Düzenleme", "Library & Editing", "Geri Alınanı İleri Al (Redo)", "Redo Action", "Ctrl+Y"),
        new("select-all", "Liste & Düzenleme", "Library & Editing", "Listedeki Tüm Parçaları Seç", "Select All Visible Tracks", "Ctrl+A"),
        new("rate-stars", "Liste & Düzenleme", "Library & Editing", "Parçaya ★0–★5 Puan Ver", "Rate Track ★0–★5", "Ctrl+0..5"),
        new("slot-add", "Liste & Düzenleme", "Library & Editing", "Çalan/Seçili Parçayı 1–9 Slot Listesine Ekle", "Add Track to Quick Slot 1–9", "1 – 9"),
        new("copy-paste", "Liste & Düzenleme", "Library & Editing", "Adı Kopyala (+Shift: Dosya Yolu) · Yapıştır", "Copy Name (+Shift: Path) · Paste Paths", "Ctrl+C / Ctrl+V")
    ];

    static readonly Lock Sync = new();
    static readonly List<HotkeyDefinition> DynamicDefinitions = [];
    static Dictionary<string, string>? _customBindings;
    static Dictionary<string, string>? _globalBindings;

    /// <summary>Raised whenever user custom or global hotkey bindings are updated or reset.</summary>
    public static event Action? BindingsChanged;

    /// <summary>Returns all built-in and dynamically registered shortcut definitions in display order.</summary>
    /// <returns>Ordered catalog of hotkey definitions.</returns>
    public static IReadOnlyList<HotkeyDefinition> GetAll()
    {
        lock (Sync)
        {
            EnsureLoadedLocked();
            return [.. Catalog, .. DynamicDefinitions];
        }
    }

    /// <summary>Ensures an arbitrary built-in, custom, or dynamic action ID is registered as a bindable shortcut entry.</summary>
    /// <param name="actionId">Stable action identifier.</param>
    /// <param name="labelTr">Optional Turkish label override.</param>
    /// <param name="labelEn">Optional English label override.</param>
    /// <returns>Existing or newly registered <see cref="HotkeyDefinition"/>.</returns>
    public static HotkeyDefinition EnsureDynamicActionRegistered(string actionId, string? labelTr = null, string? labelEn = null)
    {
        lock (Sync)
            return EnsureDynamicActionRegisteredLocked(actionId, labelTr, labelEn);
    }

    static HotkeyDefinition EnsureDynamicActionRegisteredLocked(string actionId, string? labelTr = null, string? labelEn = null)
    {
        foreach (var def in Catalog)
        {
            if (string.Equals(def.ActionId, actionId, StringComparison.OrdinalIgnoreCase))
                return def;
        }
        foreach (var def in DynamicDefinitions)
        {
            if (string.Equals(def.ActionId, actionId, StringComparison.OrdinalIgnoreCase))
                return def;
        }

        string resolvedTr = labelTr ?? actionId;
        string resolvedEn = labelEn ?? actionId;
        if ((string.IsNullOrWhiteSpace(labelTr) || string.IsNullOrWhiteSpace(labelEn)) &&
            LayoutService.TryGetActionSpec(actionId, out var spec))
        {
            if (string.IsNullOrWhiteSpace(labelTr)) resolvedTr = spec.LabelTr;
            if (string.IsNullOrWhiteSpace(labelEn)) resolvedEn = spec.LabelEn;
        }

        var created = new HotkeyDefinition(actionId, "Özel & Dinamik Eylemler", "Custom & Dynamic Actions", resolvedTr, resolvedEn, "", Customizable: true);
        DynamicDefinitions.Add(created);
        return created;
    }

    /// <summary>Returns the currently active key chord for <paramref name="actionId"/> (custom override including explicit unbind, or default).</summary>
    /// <param name="actionId">Stable action identifier.</param>
    /// <returns>Human-readable normalized key chord, or empty string when unbound.</returns>
    public static string GetActiveChord(string actionId)
    {
        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            if (bindings.TryGetValue(actionId, out string? customChord))
                return customChord ?? string.Empty;

            foreach (var definition in Catalog)
            {
                if (string.Equals(definition.ActionId, actionId, StringComparison.OrdinalIgnoreCase))
                    return definition.DefaultChord;
            }
            foreach (var definition in DynamicDefinitions)
            {
                if (string.Equals(definition.ActionId, actionId, StringComparison.OrdinalIgnoreCase))
                    return definition.DefaultChord;
            }
        }
        return string.Empty;
    }

    /// <summary>Returns whether <paramref name="actionId"/> is configured as a background global OS hotkey.</summary>
    /// <param name="actionId">Stable action identifier.</param>
    /// <returns><see langword="true"/> when bound globally.</returns>
    public static bool IsGlobal(string actionId)
    {
        lock (Sync)
        {
            EnsureLoadedLocked();
            return _globalBindings is not null &&
                   _globalBindings.TryGetValue(actionId, out string? chord) &&
                   !string.IsNullOrWhiteSpace(chord);
        }
    }

    /// <summary>Returns the active global OS chord assigned to <paramref name="actionId"/>, or empty string if local-only.</summary>
    /// <param name="actionId">Stable action identifier.</param>
    /// <returns>Global chord text, or empty string.</returns>
    public static string GetGlobalChord(string actionId)
    {
        lock (Sync)
        {
            EnsureLoadedLocked();
            return _globalBindings is not null && _globalBindings.TryGetValue(actionId, out string? chord)
                ? chord
                : string.Empty;
        }
    }

    /// <summary>Returns an immutable snapshot of all active background global hotkey bindings.</summary>
    /// <returns>Dictionary mapping action IDs to normalized global chord strings.</returns>
    public static IReadOnlyDictionary<string, string> GetAllGlobalBindings()
    {
        lock (Sync)
        {
            EnsureLoadedLocked();
            return new Dictionary<string, string>(_globalBindings!, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Returns whether <paramref name="actionId"/> currently has a user-defined binding different from its default.</summary>
    /// <param name="actionId">Stable action identifier.</param>
    /// <returns><see langword="true"/> when customized.</returns>
    public static bool IsCustomized(string actionId)
    {
        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            return bindings.ContainsKey(actionId) || (_globalBindings?.ContainsKey(actionId) == true);
        }
    }

    /// <summary>Returns whether any shortcut currently has a user override or global assignment.</summary>
    /// <returns><see langword="true"/> if at least one custom binding exists.</returns>
    public static bool HasAnyCustomization()
    {
        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            return bindings.Count > 0 || (_globalBindings?.Count > 0);
        }
    }

    /// <summary>Assigns a custom key chord and global/local scope to any built-in or dynamic action without key-count restrictions.</summary>
    /// <param name="actionId">Target action identifier.</param>
    /// <param name="chord">Arbitrary chord string such as <c>Ctrl+F</c>, <c>A+B+C</c>, or <c>Shift+AltGr+Ç</c>.</param>
    /// <param name="isGlobal"><see langword="true"/> to register as a background global OS chord.</param>
    public static void SetCustomBinding(string actionId, string chord, bool isGlobal)
    {
        if (string.IsNullOrWhiteSpace(actionId))
            return;

        string normalized = NormalizeChord(chord);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            ClearActionBinding(actionId);
            return;
        }

        string matchKey = BuildMatchKey(normalized);
        string resolvedActionId;
        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            var globals = _globalBindings!;
            var definition = EnsureDynamicActionRegisteredLocked(actionId);
            if (!definition.Customizable)
                return;
            resolvedActionId = definition.ActionId;

            if (isGlobal)
            {
                foreach (string conflicting in globals
                    .Where(e => !string.Equals(e.Key, resolvedActionId, StringComparison.OrdinalIgnoreCase) &&
                                string.Equals(BuildMatchKey(e.Value), matchKey, StringComparison.Ordinal))
                    .Select(static e => e.Key)
                    .ToList())
                {
                    globals.Remove(conflicting);
                }
                globals[resolvedActionId] = normalized;
            }
            else
            {
                globals.Remove(resolvedActionId);
            }

            foreach (string conflicting in bindings
                .Where(e => !string.Equals(e.Key, resolvedActionId, StringComparison.OrdinalIgnoreCase) &&
                            !string.IsNullOrWhiteSpace(e.Value) &&
                            string.Equals(BuildMatchKey(e.Value), matchKey, StringComparison.Ordinal))
                .Select(static e => e.Key)
                .ToList())
            {
                bindings.Remove(conflicting);
            }

            if (!string.IsNullOrEmpty(definition.DefaultChord) &&
                string.Equals(matchKey, BuildMatchKey(definition.DefaultChord), StringComparison.Ordinal))
            {
                bindings.Remove(resolvedActionId);
            }
            else
            {
                bindings[resolvedActionId] = normalized;
            }

            PersistLocked(bindings, globals);
        }

        Log($"Hotkey binding updated; actionId={resolvedActionId}; chord='{normalized}'; global={isGlobal}", isRun: IsLogEnabled);
        BindingsChanged?.Invoke();
    }

    /// <summary>Assigns a custom key chord to <paramref name="actionId"/>, preserving its existing global/local flag.</summary>
    /// <param name="actionId">Target action identifier.</param>
    /// <param name="chord">Normalized key chord such as <c>Ctrl+Shift+R</c>, <c>A+B+C</c>, or <c>F9</c>.</param>
    public static void SetCustomChord(string actionId, string chord) =>
        SetCustomBinding(actionId, chord, IsGlobal(actionId));

    /// <summary>Explicitly unbinds <paramref name="actionId"/> from both local and global chords (persisting an empty override).</summary>
    /// <param name="actionId">Action identifier to unbind.</param>
    public static void ClearActionBinding(string actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId))
            return;

        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            var globals = _globalBindings!;
            var definition = EnsureDynamicActionRegisteredLocked(actionId);
            globals.Remove(definition.ActionId);
            bindings[definition.ActionId] = string.Empty;
            PersistLocked(bindings, globals);
        }

        Log($"Hotkey binding cleared; actionId={actionId}", isRun: IsLogEnabled);
        BindingsChanged?.Invoke();
    }

    /// <summary>Restores a single shortcut action to its default key chord and removes any global override.</summary>
    /// <param name="actionId">Action identifier to reset.</param>
    public static void ResetAction(string actionId)
    {
        bool changed;
        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            var globals = _globalBindings!;
            changed = bindings.Remove(actionId) | globals.Remove(actionId);
            if (!changed)
                return;
            PersistLocked(bindings, globals);
        }

        Log($"Hotkey binding reset to default; actionId={actionId}", isRun: IsLogEnabled);
        BindingsChanged?.Invoke();
    }

    /// <summary>Clears all custom key bindings and global overrides and restores defaults.</summary>
    public static void ResetAll()
    {
        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            var globals = _globalBindings!;
            if (bindings.Count == 0 && globals.Count == 0)
                return;
            bindings.Clear();
            globals.Clear();
            PersistLocked(bindings, globals);
        }

        Log("All custom and global hotkey bindings reset to defaults", isRun: IsLogEnabled);
        BindingsChanged?.Invoke();
    }

    /// <summary>Resolves a DOM keyboard event (without explicit Alt flag) to a registered action identifier.</summary>
    public static bool TryResolveAction(
        string code,
        string key,
        bool ctrl,
        bool shift,
        out string matchedActionId,
        out bool defaultWasReassigned) =>
        TryResolveAction(code, key, ctrl, shift, alt: false, out matchedActionId, out defaultWasReassigned);

    /// <summary>Resolves a DOM keyboard event to a registered customizable action identifier.</summary>
    public static bool TryResolveAction(
        string code,
        string key,
        bool ctrl,
        bool shift,
        bool alt,
        out string matchedActionId,
        out bool defaultWasReassigned)
    {
        string chord = BuildChordFromEvent(code, key, ctrl, shift, alt);
        return TryResolveChord(chord, out matchedActionId, out defaultWasReassigned);
    }

    /// <summary>Resolves an arbitrary normalized chord string against custom, global, and default bindings using order-insensitive Turkish-aware matching.</summary>
    /// <param name="chord">Arbitrary key chord such as <c>Shift+AltGr+Ç</c>, <c>Ctrl+Alt+Shift+Ç</c>, or <c>B+A+C</c>.</param>
    /// <param name="matchedActionId">Resolved action identifier when matched.</param>
    /// <param name="defaultWasReassigned">True when this chord belonged to a default action that was rebound or cleared.</param>
    /// <returns><see langword="true"/> when an active shortcut action matched.</returns>
    public static bool TryResolveChord(
        string chord,
        out string matchedActionId,
        out bool defaultWasReassigned)
    {
        matchedActionId = string.Empty;
        defaultWasReassigned = false;
        string matchKey = BuildMatchKey(chord);
        if (string.IsNullOrEmpty(matchKey))
            return false;

        lock (Sync)
        {
            var bindings = EnsureLoadedLocked();
            foreach (var entry in bindings)
            {
                if (string.IsNullOrWhiteSpace(entry.Value))
                    continue;
                if (string.Equals(BuildMatchKey(entry.Value), matchKey, StringComparison.Ordinal))
                {
                    matchedActionId = entry.Key;
                    return true;
                }
            }

            if (_globalBindings is not null)
            {
                foreach (var entry in _globalBindings)
                {
                    if (string.IsNullOrWhiteSpace(entry.Value))
                        continue;
                    if (string.Equals(BuildMatchKey(entry.Value), matchKey, StringComparison.Ordinal))
                    {
                        matchedActionId = entry.Key;
                        return true;
                    }
                }
            }

            // Support Shift+V / Shift+Alt+X reverse-direction variants when base chord is not overridden
            string matchKeyWithoutShift = RemoveShiftFromMatchKey(matchKey);

            foreach (var definition in Catalog)
            {
                if (!definition.Customizable || string.IsNullOrWhiteSpace(definition.DefaultChord))
                    continue;

                string defKey = BuildMatchKey(definition.DefaultChord);
                if (string.Equals(defKey, matchKey, StringComparison.Ordinal))
                {
                    if (bindings.ContainsKey(definition.ActionId))
                    {
                        defaultWasReassigned = true;
                        continue;
                    }
                    matchedActionId = definition.ActionId;
                    return true;
                }

                if (!string.IsNullOrEmpty(matchKeyWithoutShift) &&
                    definition.ActionId is "cycle-vis" or "eq-cycle" &&
                    string.Equals(defKey, matchKeyWithoutShift, StringComparison.Ordinal) &&
                    !bindings.ContainsKey(definition.ActionId))
                {
                    matchedActionId = definition.ActionId;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Splits a chord string into individual canonical key tokens, safely preserving literal <c>+</c> keys as <c>Plus</c>.</summary>
    /// <param name="rawChord">Raw chord expression.</param>
    /// <returns>Ordered list of parsed key tokens.</returns>
    public static IReadOnlyList<string> ParseChordTokens(string? rawChord)
    {
        if (string.IsNullOrWhiteSpace(rawChord))
            return [];

        string s = rawChord.Trim();
        List<string> tokens = [];
        int start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] != '+')
                continue;

            if (i == start)
            {
                // Standalone "+" key or trailing "++" after a separator
                tokens.Add("Plus");
                start = i + 1;
                if (start < s.Length && s[start] == '+')
                    start++;
                i = start - 1;
                continue;
            }

            string part = s[start..i].Trim();
            if (!string.IsNullOrEmpty(part))
                tokens.Add(CanonicalizeToken(part));
            start = i + 1;
        }

        if (start < s.Length)
        {
            string tail = s[start..].Trim();
            if (!string.IsNullOrEmpty(tail))
                tokens.Add(CanonicalizeToken(tail));
        }

        return tokens;
    }

    /// <summary>Normalizes any multi-key chord into canonical modifier ordering (<c>Ctrl</c>, <c>Alt</c>, <c>AltGr</c>, <c>Shift</c>).</summary>
    /// <param name="rawChord">Raw chord text.</param>
    /// <returns>Canonical human-readable chord string.</returns>
    public static string NormalizeChord(string? rawChord)
    {
        IReadOnlyList<string> tokens = ParseChordTokens(rawChord);
        if (tokens.Count == 0)
            return string.Empty;

        bool hasCtrl = false;
        bool hasAlt = false;
        bool hasAltGr = false;
        bool hasShift = false;
        List<string> nonMods = [];
        HashSet<string> seenNonMods = new(StringComparer.Ordinal);

        foreach (string token in tokens)
        {
            switch (token)
            {
                case "Ctrl": hasCtrl = true; break;
                case "Alt": hasAlt = true; break;
                case "AltGr": hasAltGr = true; break;
                case "Shift": hasShift = true; break;
                default:
                    string keyUpper = BuildTokenMatchKey(token);
                    if (seenNonMods.Add(keyUpper))
                        nonMods.Add(token);
                    break;
            }
        }

        List<string> result = [];
        if (hasAltGr)
        {
            result.Add("AltGr");
        }
        else
        {
            if (hasCtrl) result.Add("Ctrl");
            if (hasAlt) result.Add("Alt");
        }
        if (hasShift) result.Add("Shift");
        result.AddRange(nonMods);
        return string.Join("+", result);
    }

    /// <summary>Computes an order-insensitive, Turkish-aware comparison key where <c>AltGr</c> equals <c>Ctrl+Alt</c>.</summary>
    /// <param name="chord">Raw or normalized chord string.</param>
    /// <returns>Canonical uppercase match key.</returns>
    public static string BuildMatchKey(string? chord)
    {
        IReadOnlyList<string> tokens = ParseChordTokens(chord);
        if (tokens.Count == 0)
            return string.Empty;

        bool hasCtrl = false;
        bool hasAlt = false;
        bool hasShift = false;
        HashSet<string> keys = new(StringComparer.Ordinal);

        foreach (string token in tokens)
        {
            switch (token)
            {
                case "Ctrl": hasCtrl = true; break;
                case "Alt": hasAlt = true; break;
                case "AltGr": hasCtrl = true; hasAlt = true; break;
                case "Shift": hasShift = true; break;
                default: keys.Add(BuildTokenMatchKey(token)); break;
            }
        }

        List<string> parts = [];
        if (hasAlt) parts.Add("ALT");
        if (hasCtrl) parts.Add("CTRL");
        if (hasShift) parts.Add("SHIFT");
        if (keys.Count > 0)
        {
            string[] sorted = [.. keys];
            Array.Sort(sorted, StringComparer.Ordinal);
            parts.AddRange(sorted);
        }
        return string.Join("+", parts);
    }

    static string RemoveShiftFromMatchKey(string matchKey)
    {
        if (!matchKey.Contains("SHIFT+", StringComparison.Ordinal))
            return string.Empty;
        return matchKey.Replace("SHIFT+", string.Empty, StringComparison.Ordinal);
    }

    static string CanonicalizeToken(string raw) => raw.Trim().ToLowerInvariant() switch
    {
        "ctrl" or "control" => "Ctrl",
        "alt" or "option" => "Alt",
        "altgr" or "altgraph" => "AltGr",
        "shift" => "Shift",
        "space" or "spacebar" => "Space",
        "esc" or "escape" => "Escape",
        "enter" or "return" => "Enter",
        "backspace" or "bksp" => "Backspace",
        "del" or "delete" => "Delete",
        "tab" => "Tab",
        "plus" or "+" => "Plus",
        "minus" => "Minus",
        "left" or "arrowleft" => "ArrowLeft",
        "right" or "arrowright" => "ArrowRight",
        "up" or "arrowup" => "ArrowUp",
        "down" or "arrowdown" => "ArrowDown",
        _ => raw.Length == 1 ? ToTurkishUpperChar(raw[0]) : raw.Trim()
    };

    static string BuildTokenMatchKey(string token) =>
        token.Length == 1 ? ToTurkishUpperChar(token[0]) : token.ToUpperInvariant();

    static string ToTurkishUpperChar(char ch) => ch switch
    {
        'ç' or 'Ç' => "Ç",
        'ğ' or 'Ğ' => "Ğ",
        'ı' or 'I' => "I",
        'i' or 'İ' => "İ",
        'ö' or 'Ö' => "Ö",
        'ş' or 'Ş' => "Ş",
        'ü' or 'Ü' => "Ü",
        _ => char.ToUpperInvariant(ch).ToString()
    };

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
        return NormalizeChord(string.Join("+", parts));
    }

    static string NormalizeKeyToken(string code, string key)
    {
        if (key is "Control" or "Shift" or "Alt" or "AltGraph" or "Meta" or "Dead" or "Unidentified")
            return string.Empty;

        if (code is "Space" || key == " ") return "Space";
        if (key == "+") return "Plus";
        if (code is "Backspace" or "Escape" or "Enter" or "Delete" or "Tab" or "Home" or "End" or "PageUp" or "PageDown"
            or "ArrowUp" or "ArrowDown" or "ArrowLeft" or "ArrowRight")
            return code;

        if (code.Length is 2 or 3 && code[0] == 'F' && int.TryParse(code[1..], out int functionNumber) && functionNumber is >= 1 and <= 24)
            return code;

        if (code.StartsWith("Key", StringComparison.Ordinal) && code.Length == 4)
            return code[3..].ToUpperInvariant();

        if (code.StartsWith("Digit", StringComparison.Ordinal) && code.Length == 6)
            return code[5..];

        if (key.Length == 1 && !char.IsControl(key[0]))
            return ToTurkishUpperChar(key[0]);

        return code;
    }

    static Dictionary<string, string> EnsureLoadedLocked()
    {
        if (_customBindings is not null && _globalBindings is not null)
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
                        if (string.IsNullOrWhiteSpace(entry.Key))
                            continue;
                        string norm = string.IsNullOrWhiteSpace(entry.Value) ? string.Empty : NormalizeChord(entry.Value);
                        _customBindings[entry.Key] = norm;
                        EnsureDynamicActionRegisteredLocked(entry.Key);
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"Failed parsing CustomHotkeysJson; reverting to default hotkeys; error={ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
                _customBindings.Clear();
            }
        }

        _globalBindings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string rawGlobalJson = AppSettings.GlobalHotkeysJson.Value;
        if (!string.IsNullOrWhiteSpace(rawGlobalJson) && rawGlobalJson.Trim() != "{}")
        {
            try
            {
                var parsedGlobal = JsonSerializer.Deserialize<Dictionary<string, string>>(rawGlobalJson);
                if (parsedGlobal is not null)
                {
                    foreach (var entry in parsedGlobal)
                    {
                        if (string.IsNullOrWhiteSpace(entry.Key) || string.IsNullOrWhiteSpace(entry.Value))
                            continue;
                        string norm = NormalizeChord(entry.Value);
                        if (!string.IsNullOrEmpty(norm))
                        {
                            _globalBindings[entry.Key] = norm;
                            EnsureDynamicActionRegisteredLocked(entry.Key);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"Failed parsing GlobalHotkeysJson; reverting to empty global hotkeys; error={ex.Message}", LogLevel.Warning, isRun: IsLogEnabled);
                _globalBindings.Clear();
            }
        }

        return _customBindings;
    }

    static void PersistLocked(Dictionary<string, string> bindings, Dictionary<string, string> globals)
    {
        AppSettings.CustomHotkeysJson.Value = bindings.Count == 0
            ? "{}"
            : JsonSerializer.Serialize(bindings);
        AppSettings.GlobalHotkeysJson.Value = globals.Count == 0
            ? "{}"
            : JsonSerializer.Serialize(globals);
        ApplicationServices.ScheduleSaveSettings();
    }
}
