using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MyCoolPlayer.MainProject.Services.Platform;

/// <summary>
/// Discovers installed system font families on Windows directly from the Font registry (zero GDI+/System.Drawing bloat)
/// and separates curated popular fonts from the full installed family list.
/// </summary>
public static partial class SystemFontService
{
    const bool IsLogEnabled = true;

    /// <summary>Popular fonts shown in a dedicated pinned section at the top of the font picker.</summary>
    public static readonly string[] FeaturedFonts =
    [
        "Comic Sans MS",
        "Comic Sans",
        "Calibri",
        "Segoe UI",
        "Segoe UI Variable",
        "Arial",
        "Verdana",
        "Tahoma",
        "Trebuchet MS",
        "Consolas",
        "Georgia",
        "Cambria"
    ];

    static readonly object Sync = new();
    static IReadOnlyList<string>? _cachedOtherSystemFonts;

    [GeneratedRegex(@"\s*\([^)]*\)\s*$", RegexOptions.Compiled)]
    private static partial Regex TrailingFormatTagRegex();

    [GeneratedRegex(@"\s+(Bold|Italic|Oblique|Light|Semilight|Semibold|SemiBold|DemiBold|ExtraLight|ExtraBold|UltraLight|UltraBold|Medium|Regular|Normal|Black|Heavy|Thin|Book|Roman|Narrow|Condensed|Extended|Display|Text|Small|Subhead)(\s+(Bold|Italic|Oblique|Light|Semilight|Semibold|SemiBold|Medium|Regular|Black|Thin|Narrow|Condensed))*$", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex TrailingStyleSuffixRegex();

    /// <summary>Returns all installed system font families excluding those already listed in <see cref="FeaturedFonts"/>.</summary>
    public static IReadOnlyList<string> GetOtherSystemFonts()
    {
        if (_cachedOtherSystemFonts is not null) return _cachedOtherSystemFonts;
        lock (Sync)
        {
            if (_cachedOtherSystemFonts is not null) return _cachedOtherSystemFonts;
            _cachedOtherSystemFonts = LoadOtherSystemFonts();
            return _cachedOtherSystemFonts;
        }
    }

    static IReadOnlyList<string> LoadOtherSystemFonts()
    {
        HashSet<string> featuredSet = new(FeaturedFonts, StringComparer.OrdinalIgnoreCase);
        HashSet<string> discovered = new(StringComparer.OrdinalIgnoreCase);

        if (OperatingSystem.IsWindows())
        {
            ReadRegistryFonts(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", discovered);
            ReadRegistryFonts(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", discovered);
        }

        List<string> others = discovered
            .Where(name => !featuredSet.Contains(name))
            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        Log($"Discovered {others.Count} additional system font families (+ {FeaturedFonts.Length} featured).", isRun: IsLogEnabled);
        return others;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void ReadRegistryFonts(RegistryKey hive, string subKeyPath, HashSet<string> target)
    {
        try
        {
            using var key = hive.OpenSubKey(subKeyPath);
            if (key is null) return;

            foreach (string rawName in key.GetValueNames())
            {
                string family = NormalizeFamilyName(rawName);
                if (family.Length < 2) continue;
                if (family.StartsWith('@')) continue;
                target.Add(family);
            }
        }
        catch (Exception ex)
        {
            Log($"Font registry read skipped ({subKeyPath}): {ex.Message}", isRun: IsLogEnabled);
        }
    }

    static string NormalizeFamilyName(string rawRegistryName)
    {
        if (string.IsNullOrWhiteSpace(rawRegistryName)) return string.Empty;
        string clean = TrailingFormatTagRegex().Replace(rawRegistryName.Trim(), string.Empty).Trim();

        // Handle TTC multi-face entries like "Segoe UI & Segoe UI Semibold" by taking the primary family
        int amp = clean.IndexOf('&');
        if (amp > 0) clean = clean[..amp].Trim();

        // Strip trailing style suffixes iteratively ("Calibri Bold Italic" -> "Calibri")
        for (int i = 0; i < 3; i++)
        {
            string next = TrailingStyleSuffixRegex().Replace(clean, string.Empty).Trim();
            if (next.Length < 2 || next == clean) break;
            clean = next;
        }

        return clean;
    }
}
