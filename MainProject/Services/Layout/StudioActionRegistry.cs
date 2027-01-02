using System.Globalization;
using MyCoolPlayer.MainProject.Services.Playlists;

namespace MyCoolPlayer.MainProject.Services.Layout;

/// <summary>
/// Universal parametric action resolver enabling every menu command, panel control, preset chip,
/// live reactive telemetry badge, and user-minted button to carry a canonical <c>ActionId</c> so it can be
/// dragged/cloned onto any window header or toolbar zone and bound to any keyboard chord.
/// </summary>
public static class StudioActionRegistry
{
    /// <summary>Resolves a display specification for any parametric action identifier (such as <c>eq-preset:Rock</c> or <c>seek-pct:50</c>).</summary>
    /// <param name="actionId">Parametric action identifier.</param>
    /// <param name="spec">Resolved <see cref="ButtonActionSpec"/> when recognized.</param>
    /// <returns><see langword="true"/> when <paramref name="actionId"/> matches a known parametric prefix.</returns>
    public static bool TryResolveParametricSpec(string? actionId, out ButtonActionSpec spec)
    {
        spec = default!;
        if (string.IsNullOrWhiteSpace(actionId))
            return false;

        int colon = actionId.IndexOf(':');
        if (colon <= 0 || colon >= actionId.Length - 1)
            return false;

        string prefix = actionId[..colon].Trim().ToLowerInvariant();
        string arg = actionId[(colon + 1)..].Trim();
        if (arg.Length == 0)
            return false;

        switch (prefix)
        {
            case "eq-preset":
                spec = new(actionId, $"EQ: {arg}", $"EQ: {arg}", ShowText: true);
                return true;

            case "eq-scale":
                spec = new(actionId, $"EQ ×{arg}", $"EQ ×{arg}", ShowText: true);
                return true;

            case "dsp-preset":
                spec = new(actionId, $"DSP: {arg}", $"DSP: {arg}", ShowText: true);
                return true;

            case "theme":
                spec = new(actionId, $"Tema: {arg}", $"Theme: {arg}", ShowText: true);
                return true;

            case "lang":
                string langLbl = arg.Equals("tr", StringComparison.OrdinalIgnoreCase) ? "Türkçe" : "English";
                spec = new(actionId, langLbl, langLbl, ShowText: true);
                return true;

            case "viz-mode":
                spec = new(actionId, $"Görsel: {arg}", $"Viz: {arg}", ShowText: true);
                return true;

            case "viz-add":
                spec = new(actionId, $"+ Görsel: {arg}", $"+ Viz: {arg}", ShowText: true);
                return true;

            case "viz-layout":
                spec = new(actionId, $"Görsel Düzen: {arg}", $"Viz Layout: {arg}", ShowText: true);
                return true;

            case "phase-var":
                spec = new(actionId, $"Faz: {arg}", $"Phase: {arg}", ShowText: true);
                return true;

            case "viz-fps":
                spec = new(actionId, $"{arg} FPS", $"{arg} FPS", ShowText: true);
                return true;

            case "speed":
                spec = new(actionId, $"{arg}x", $"{arg}x", ShowText: true);
                return true;

            case "speed-step":
                spec = new(actionId, $"Hız Δ{arg}x", $"Speed Δ{arg}x", ShowText: true);
                return true;

            case "pitch":
                string sign = double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out double st) && st > 0 ? "+" : "";
                spec = new(actionId, $"Ton {sign}{arg}st", $"Pitch {sign}{arg}st", ShowText: true);
                return true;

            case "vol":
                spec = new(actionId, $"%{arg} Ses", $"{arg}% Vol", ShowText: true);
                return true;

            case "seek-pct":
                spec = new(actionId, $"%{arg} Konum", $"Seek {arg}%", ShowText: true);
                return true;

            case "seek-rel":
                string sSign = double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out double sec) && sec > 0 ? "+" : "";
                spec = new(actionId, $"{sSign}{arg} sn", $"{sSign}{arg}s", ShowText: true);
                return true;

            case "ab-quick":
                spec = new(actionId, $"A-B {arg}sn", $"A-B {arg}s", ShowText: true);
                return true;

            case "ab-scale":
                spec = new(actionId, $"A-B ×{arg}", $"A-B ×{arg}", ShowText: true);
                return true;

            case "ab-shift":
                string abSign = double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out double abSec) && abSec > 0 ? "+" : "";
                spec = new(actionId, $"A-B {abSign}{arg}sn", $"A-B {abSign}{arg}s", ShowText: true);
                return true;

            case "sleep":
                spec = arg.Equals("off", StringComparison.OrdinalIgnoreCase)
                    ? new(actionId, "Uyku İptal", "Cancel Sleep", ShowText: true)
                    : new(actionId, $"Uyku {arg}dk", $"Sleep {arg}m", ShowText: true);
                return true;

            case "sleep-ext":
                spec = new(actionId, $"Uyku +{arg}dk", $"Sleep +{arg}m", ShowText: true);
                return true;

            case "stereo-width":
                spec = new(actionId, $"Genişlik {arg}", $"Width {arg}", ShowText: true);
                return true;

            case "crossfade":
                spec = new(actionId, $"Crossfade {arg}s", $"Crossfade {arg}s", ShowText: true);
                return true;

            case "soundfont":
                string sfShort = Path.GetFileNameWithoutExtension(arg);
                spec = new(actionId, $"SF2: {sfShort}", $"SF2: {sfShort}", ShowText: true);
                return true;

            case "output-dev":
                spec = new(actionId, "Ses Çıkışı", "Audio Output", ShowText: true);
                return true;

            case "tracker-interp":
                string interpName = arg switch { "1" => "RAW", "2" => "LIN", _ => "SINC" };
                spec = new(actionId, $"Filtre: {interpName}", $"Interp: {interpName}", ShowText: true);
                return true;

            case "tracker-tempo":
                spec = new(actionId, $"Tempo {arg}x", $"Tempo {arg}x", ShowText: true);
                return true;

            case "tracker-pitch":
                spec = new(actionId, $"Mod Ton {arg}x", $"Mod Pitch {arg}x", ShowText: true);
                return true;

            case "tracker-order":
                spec = new(actionId, $"ORD {arg}", $"ORD {arg}", ShowText: true);
                return true;

            case "tracker-ch-mute":
                spec = new(actionId, $"Kanal {arg} Sustur", $"Mute Ch {arg}", ShowText: true);
                return true;

            case "tracker-ch-solo":
                spec = new(actionId, $"Kanal {arg} Solo", $"Solo Ch {arg}", ShowText: true);
                return true;

            case "chip-preset":
                spec = new(actionId, $"Çip: {arg}", $"Chip: {arg}", ShowText: true);
                return true;

            case "chip-ch-mute":
                spec = new(actionId, $"Çip Kanal {arg}", $"Chip Ch {arg}", ShowText: true);
                return true;

            case "chip-ch-solo":
                spec = new(actionId, $"Çip Solo {arg}", $"Chip Solo {arg}", ShowText: true);
                return true;

            case "subsong":
                int subDisp = int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int si) ? si + 1 : 1;
                spec = new(actionId, $"Alt-Parça #{subDisp}", $"Subsong #{subDisp}", ShowText: true);
                return true;

            case "loop-mode":
                string lmTr = arg switch { "0" => "1× Çal", "2" => "Sonsuz ∞", _ => "Akıllı Fade" };
                string lmEn = arg switch { "0" => "Play 1×", "2" => "Infinite ∞", _ => "Smart Fade" };
                spec = new(actionId, lmTr, lmEn, ShowText: true);
                return true;

            case "video-preset":
                spec = new(actionId, $"Video: {arg}", $"Video: {arg}", ShowText: true);
                return true;

            case "video-aspect":
                spec = new(actionId, $"Oran: {arg}", $"Aspect: {arg}", ShowText: true);
                return true;

            case "stage-click":
                spec = new(actionId, $"Tek Tık: {arg}", $"Click: {arg}", ShowText: true);
                return true;

            case "stage-dblclick":
                spec = new(actionId, $"Çift Tık: {arg}", $"Double-Click: {arg}", ShowText: true);
                return true;

            case "rate":
                spec = new(actionId, arg == "0" ? "Puan Sil" : $"★{arg}", arg == "0" ? "Clear Rating" : $"★{arg}", ShowText: true);
                return true;

            case "gain":
                spec = new(actionId, $"{arg} dB", $"{arg} dB", ShowText: true);
                return true;

            case "filter-cat":
                spec = new(actionId, $"Filtre: {arg}", $"Filter: {arg}", ShowText: true);
                return true;

            case "sort-tracks":
                spec = new(actionId, $"Sırala: {arg}", $"Sort: {arg}", ShowText: true);
                return true;

            case "sort-playlists":
                spec = new(actionId, $"Liste Sırala: {arg}", $"Sort Lists: {arg}", ShowText: true);
                return true;

            case "col-toggle":
                spec = new(actionId, $"Sütun: {arg}", $"Column: {arg}", ShowText: true);
                return true;

            case "search-op":
                spec = new(actionId, $"Ara: {arg}", $"Search: {arg}", ShowText: true);
                return true;

            case "pl-open":
            {
                string plName = ResolvePlaylistTitle(arg);
                spec = new(actionId, $"Aç: {plName}", $"Open: {plName}", ShowText: true);
                return true;
            }

            case "pl-play":
            {
                string plName = ResolvePlaylistTitle(arg);
                spec = new(actionId, $"▶ {plName}", $"▶ {plName}", ShowText: true);
                return true;
            }

            case "pl-add":
            {
                string plName = ResolvePlaylistTitle(arg);
                spec = new(actionId, $"+ {plName}", $"+ {plName}", ShowText: true);
                return true;
            }

            case "pl-slot":
                spec = new(actionId, arg == "0" ? "Slot Kaldır" : $"Slot {arg}", arg == "0" ? "Clear Slot" : $"Slot {arg}", ShowText: true);
                return true;

            case "smart-pl":
                spec = new(actionId, $"Akıllı: {arg}", $"Smart: {arg}", ShowText: true);
                return true;

            case "layout-preset":
                spec = new(actionId, $"Düzen: {arg}", $"Layout: {arg}", ShowText: true);
                return true;

            case "culture-tab":
                spec = new(actionId, $"Kültür: {arg}", $"Culture: {arg}", ShowText: true);
                return true;

            case "panel-toggle":
                spec = new(actionId, $"Panel: {arg}", $"Panel: {arg}", ShowText: true);
                return true;

            case "panel-close":
                spec = new(actionId, $"Kapat: {arg}", $"Close: {arg}", ShowText: true);
                return true;

            case "font":
                spec = new(actionId, $"Font: {arg}", $"Font: {arg}", ShowText: true);
                return true;

            default:
                return false;
        }
    }

    static string ResolvePlaylistTitle(string idOrName)
    {
        var pl = PlaylistService.Playlists.FirstOrDefault(p =>
            string.Equals(p.Id, idOrName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(p.Name, idOrName, StringComparison.OrdinalIgnoreCase));
        return pl?.Name ?? idOrName;
    }
}
