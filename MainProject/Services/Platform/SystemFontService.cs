using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MyCoolPlayer.MainProject.Services.Platform;

/// <summary>Real weight metadata parsed directly from installed TrueType/OpenType font files (OS/2 &amp; fvar tables).</summary>
public sealed record FontFamilyInfo(
    string Name,
    int[] AvailableWeights,
    bool IsVariable,
    int MinWeight,
    int MaxWeight)
{
    public string WeightBadge => IsVariable
        ? $"Var {MinWeight}–{MaxWeight}"
        : AvailableWeights.Length > 0
            ? string.Join(" · ", AvailableWeights)
            : "400";
}

/// <summary>
/// Discovers installed Windows font families and parses real weight capabilities directly from .ttf/.otf/.ttc files
/// (OS/2 usWeightClass + fvar wght axis), keeping curated popular fonts in a dedicated top group.
/// </summary>
public static partial class SystemFontService
{
    const bool IsLogEnabled = true;

    /// <summary>Popular fonts shown in a dedicated pinned section at the top of the font picker.</summary>
    public static readonly string[] FeaturedFontNames =
    [
        "Comic Sans MS",
        "Calibri",
        "Segoe UI",
        "Segoe UI Variable",
        "Bahnschrift",
        "Arial",
        "Verdana",
        "Tahoma",
        "Trebuchet MS",
        "Consolas",
        "Georgia",
        "Cambria"
    ];

    static readonly object Sync = new();
    static Dictionary<string, FontFamilyInfo>? _byName;
    static IReadOnlyList<FontFamilyInfo>? _featuredInfos;
    static IReadOnlyList<FontFamilyInfo>? _otherInfos;

    [GeneratedRegex(@"\s*\([^)]*\)\s*$", RegexOptions.Compiled)]
    private static partial Regex TrailingFormatTagRegex();

    [GeneratedRegex(@"\s+(Bold|Italic|Oblique|Light|Semilight|Semibold|SemiBold|DemiBold|ExtraLight|ExtraBold|UltraLight|UltraBold|Medium|Regular|Normal|Black|Heavy|Thin|Book|Roman|Narrow|Condensed|Extended|Display|Text|Small|Subhead)(\s+(Bold|Italic|Oblique|Light|Semilight|Semibold|SemiBold|Medium|Regular|Black|Thin|Narrow|Condensed))*$", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex TrailingStyleSuffixRegex();

    /// <summary>Returns installed popular font families in pinned order with their parsed OS/2 and fvar weight metadata.</summary>
    /// <returns>Read-only list of installed featured font family records.</returns>
    public static IReadOnlyList<FontFamilyInfo> GetFeaturedFonts()
    {
        EnsureLoaded();
        return _featuredInfos!;
    }

    /// <summary>Returns all installed system font families outside the featured list, sorted alphabetically.</summary>
    /// <returns>Read-only list of non-featured installed font family records.</returns>
    public static IReadOnlyList<FontFamilyInfo> GetOtherSystemFonts()
    {
        EnsureLoaded();
        return _otherInfos!;
    }

    /// <summary>Looks up parsed weight capabilities for a given font family name, falling back to single-weight 400 if uninstalled.</summary>
    /// <param name="familyName">CSS font family name; defaults to Segoe UI when null or blank.</param>
    /// <returns>Matching <see cref="FontFamilyInfo"/> from installed font files or a 400-only fallback record.</returns>
    public static FontFamilyInfo GetFamilyInfo(string? familyName)
    {
        EnsureLoaded();
        string clean = (familyName ?? "Segoe UI").Trim();
        if (_byName!.TryGetValue(clean, out var info)) return info;
        return new FontFamilyInfo(clean, [400], false, 400, 400);
    }

    static void EnsureLoaded()
    {
        if (_byName is not null) return;
        lock (Sync)
        {
            if (_byName is not null) return;
            LoadAllFonts();
        }
    }

    sealed class FamilyAccumulator
    {
        public HashSet<int> Weights { get; } = [];
        public bool IsVariable { get; set; }
        public int VarMin { get; set; } = 900;
        public int VarMax { get; set; } = 100;
    }

    static void LoadAllFonts()
    {
        Dictionary<string, FamilyAccumulator> map = new(StringComparer.OrdinalIgnoreCase);

        if (OperatingSystem.IsWindows())
        {
            string sysFontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            string userFontsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
            ReadRegistryFonts(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", sysFontsDir, map);
            ReadRegistryFonts(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", userFontsDir, map);
        }

        Dictionary<string, FontFamilyInfo> byName = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, acc) in map)
        {
            int[] weights = acc.Weights.Where(w => w is >= 100 and <= 950).OrderBy(w => w).ToArray();
            if (weights.Length == 0) weights = [400];
            int minW = acc.IsVariable ? Math.Clamp(acc.VarMin, 100, 900) : weights[0];
            int maxW = acc.IsVariable ? Math.Clamp(acc.VarMax, minW, 950) : weights[^1];
            byName[name] = new FontFamilyInfo(name, weights, acc.IsVariable, minW, maxW);
        }

        List<FontFamilyInfo> featured = [];
        HashSet<string> featuredSet = new(StringComparer.OrdinalIgnoreCase);
        foreach (string fname in FeaturedFontNames)
        {
            if (byName.TryGetValue(fname, out var info))
            {
                featuredSet.Add(fname);
                featured.Add(info);
            }
        }
        if (featured.Count == 0)
        {
            featured.Add(new FontFamilyInfo("Segoe UI", [400, 700], false, 400, 700));
            featuredSet.Add("Segoe UI");
        }

        List<FontFamilyInfo> others = byName.Values
            .Where(f => !featuredSet.Contains(f.Name))
            .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        _byName = byName;
        _featuredInfos = featured;
        _otherInfos = others;
        Log($"Parsed {byName.Count} installed font families ({featured.Count} featured, {others.Count} system).", isRun: IsLogEnabled);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void ReadRegistryFonts(RegistryKey hive, string subKeyPath, string defaultFontsDir, Dictionary<string, FamilyAccumulator> target)
    {
        try
        {
            using var key = hive.OpenSubKey(subKeyPath);
            if (key is null) return;

            foreach (string rawName in key.GetValueNames())
            {
                string family = NormalizeFamilyName(rawName);
                if (family.Length < 2 || family.StartsWith('@')) continue;

                if (!target.TryGetValue(family, out var acc))
                {
                    acc = new FamilyAccumulator();
                    target[family] = acc;
                }

                string? fileVal = key.GetValue(rawName)?.ToString();
                string? fullPath = ResolveFontFilePath(fileVal, defaultFontsDir);
                bool parsed = false;

                if (fullPath is not null)
                    parsed = TryInspectFontFile(fullPath, acc);

                if (!parsed)
                    acc.Weights.Add(InferWeightFromRegistryName(rawName));
            }
        }
        catch (Exception ex)
        {
            Log($"Font registry read skipped ({subKeyPath}): {ex.Message}", isRun: IsLogEnabled);
        }
    }

    static string? ResolveFontFilePath(string? value, string defaultDir)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string candidate = Path.IsPathRooted(value) ? value : Path.Combine(defaultDir, value);
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>Parses SFNT OS/2 (usWeightClass) and fvar (wght axis) tables directly from .ttf/.otf/.ttc files.</summary>
    static bool TryInspectFontFile(string filePath, FamilyAccumulator acc)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is not (".ttf" or ".otf" or ".ttc" or ".otc")) return false;

        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length < 16) return false;

            Span<byte> head = stackalloc byte[12];
            if (fs.Read(head) < 12) return false;

            List<uint> faceOffsets = [];
            if (head[0] == (byte)'t' && head[1] == (byte)'t' && head[2] == (byte)'c' && head[3] == (byte)'f')
            {
                uint numFonts = BinaryPrimitives.ReadUInt32BigEndian(head[8..12]);
                int cap = (int)Math.Min(numFonts, 24);
                byte[] offBytes = new byte[cap * 4];
                if (fs.Read(offBytes, 0, offBytes.Length) < offBytes.Length) return false;
                for (int i = 0; i < cap; i++)
                    faceOffsets.Add(BinaryPrimitives.ReadUInt32BigEndian(offBytes.AsSpan(i * 4, 4)));
            }
            else
            {
                faceOffsets.Add(0);
            }

            bool foundAny = false;
            Span<byte> faceHead = stackalloc byte[12];
            Span<byte> os2 = stackalloc byte[6];
            Span<byte> fvarHead = stackalloc byte[16];
            foreach (uint faceOff in faceOffsets)
            {
                if (faceOff + 12 > fs.Length) continue;
                fs.Position = faceOff;
                if (fs.Read(faceHead) < 12) continue;

                ushort numTables = BinaryPrimitives.ReadUInt16BigEndian(faceHead[4..6]);
                if (numTables == 0 || numTables > 128) continue;

                byte[] dirBuf = new byte[numTables * 16];
                if (fs.Read(dirBuf, 0, dirBuf.Length) < dirBuf.Length) continue;

                uint os2Offset = 0, os2Len = 0;
                uint fvarOffset = 0, fvarLen = 0;
                for (int t = 0; t < numTables; t++)
                {
                    int p = t * 16;
                    string tag = Encoding.ASCII.GetString(dirBuf, p, 4);
                    uint tblOff = BinaryPrimitives.ReadUInt32BigEndian(dirBuf.AsSpan(p + 8, 4));
                    uint tblLen = BinaryPrimitives.ReadUInt32BigEndian(dirBuf.AsSpan(p + 12, 4));
                    if (tag == "OS/2") { os2Offset = tblOff; os2Len = tblLen; }
                    else if (tag == "fvar") { fvarOffset = tblOff; fvarLen = tblLen; }
                }

                if (os2Offset > 0 && os2Len >= 6 && os2Offset + 6 <= fs.Length)
                {
                    fs.Position = os2Offset;
                    if (fs.Read(os2) == 6)
                    {
                        ushort weight = BinaryPrimitives.ReadUInt16BigEndian(os2[4..6]);
                        if (weight is >= 100 and <= 950)
                        {
                            acc.Weights.Add(weight);
                            foundAny = true;
                        }
                    }
                }

                if (fvarOffset > 0 && fvarLen >= 16 && fvarOffset + 16 <= fs.Length)
                {
                    fs.Position = fvarOffset;
                    if (fs.Read(fvarHead) == 16)
                    {
                        ushort axesOff = BinaryPrimitives.ReadUInt16BigEndian(fvarHead[4..6]);
                        ushort axisCount = BinaryPrimitives.ReadUInt16BigEndian(fvarHead[8..10]);
                        ushort axisSize = BinaryPrimitives.ReadUInt16BigEndian(fvarHead[10..12]);
                        if (axisSize >= 16 && axisCount > 0 && axisCount <= 16)
                        {
                            long axisStart = fvarOffset + axesOff;
                            byte[] axBuf = new byte[axisSize];
                            for (int a = 0; a < axisCount; a++)
                            {
                                long pos = axisStart + (long)a * axisSize;
                                if (pos + 16 > fs.Length) break;
                                fs.Position = pos;
                                if (fs.Read(axBuf, 0, 16) < 16) break;
                                if (axBuf[0] == (byte)'w' && axBuf[1] == (byte)'g' && axBuf[2] == (byte)'h' && axBuf[3] == (byte)'t')
                                {
                                    int minVal = (int)Math.Round(BinaryPrimitives.ReadInt32BigEndian(axBuf.AsSpan(4, 4)) / 65536.0);
                                    int maxVal = (int)Math.Round(BinaryPrimitives.ReadInt32BigEndian(axBuf.AsSpan(12, 4)) / 65536.0);
                                    if (maxVal > minVal && minVal >= 50 && maxVal <= 1000)
                                    {
                                        acc.IsVariable = true;
                                        acc.VarMin = Math.Min(acc.VarMin, minVal);
                                        acc.VarMax = Math.Max(acc.VarMax, maxVal);
                                        foundAny = true;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            return foundAny;
        }
        catch (Exception ex)
        {
            Log($"Font file weight inspect skipped for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            return false;
        }
    }

    static int InferWeightFromRegistryName(string rawName)
    {
        string lower = rawName.ToLowerInvariant();
        if (lower.Contains("thin") || lower.Contains("hairline")) return 100;
        if (lower.Contains("extralight") || lower.Contains("ultralight")) return 200;
        if (lower.Contains("semilight")) return 350;
        if (lower.Contains("light")) return 300;
        if (lower.Contains("medium")) return 500;
        if (lower.Contains("semibold") || lower.Contains("demibold")) return 600;
        if (lower.Contains("extrabold") || lower.Contains("ultrabold")) return 800;
        if (lower.Contains("black") || lower.Contains("heavy")) return 900;
        if (lower.Contains("bold")) return 700;
        return 400;
    }

    static string NormalizeFamilyName(string rawRegistryName)
    {
        if (string.IsNullOrWhiteSpace(rawRegistryName)) return string.Empty;
        string clean = TrailingFormatTagRegex().Replace(rawRegistryName.Trim(), string.Empty).Trim();

        int amp = clean.IndexOf('&');
        if (amp > 0) clean = clean[..amp].Trim();

        for (int i = 0; i < 3; i++)
        {
            string next = TrailingStyleSuffixRegex().Replace(clean, string.Empty).Trim();
            if (next.Length < 2 || next == clean) break;
            clean = next;
        }

        return clean;
    }
}
