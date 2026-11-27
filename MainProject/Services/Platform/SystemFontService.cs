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

    [GeneratedRegex(@"\s+(Bold|Italic|Oblique|Light|Semilight|Semibold|DemiBold|ExtraLight|ExtraBold|UltraLight|UltraBold|Medium|Regular|Normal|Heavy|Thin)(\s+(Bold|Italic|Oblique|Light|Semilight|Semibold|Medium|Regular|Thin))*$", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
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
        string clean = string.IsNullOrWhiteSpace(familyName) ? "Segoe UI" : familyName.Trim();
        if (Volatile.Read(ref _byName)!.TryGetValue(clean, out var info)) return info;
        return new FontFamilyInfo(clean, [400], false, 400, 400);
    }

    static void EnsureLoaded()
    {
        if (Volatile.Read(ref _byName) is not null) return;
        lock (Sync)
        {
            if (Volatile.Read(ref _byName) is not null) return;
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
            ReadRegistryFonts(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", sysFontsDir, sysFontsDir, map);
            ReadRegistryFonts(Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", userFontsDir, sysFontsDir, map);
        }

        Dictionary<string, FontFamilyInfo> byName = new(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, acc) in map)
        {
            int[] weights = acc.Weights.Where(w => w is >= 100 and <= 1000).OrderBy(w => w).ToArray();
            if (weights.Length == 0) weights = [400];
            int minW = acc.IsVariable ? Math.Clamp(acc.VarMin, 100, 900) : weights[0];
            int maxW = acc.IsVariable ? Math.Clamp(acc.VarMax, minW, 1000) : weights[^1];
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

        // Publish lists before the volatile _byName sentinel so concurrent readers never observe null lists
        _featuredInfos = featured;
        _otherInfos = others;
        Volatile.Write(ref _byName, byName);
        Log($"Parsed {byName.Count} installed font families ({featured.Count} featured, {others.Count} system).", isRun: IsLogEnabled);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void ReadRegistryFonts(RegistryKey hive, string subKeyPath, string primaryFontsDir, string fallbackFontsDir, Dictionary<string, FamilyAccumulator> target)
    {
        try
        {
            using var key = hive.OpenSubKey(subKeyPath);
            if (key is null) return;

            foreach (string rawName in key.GetValueNames())
            {
                string? fileVal = key.GetValue(rawName)?.ToString();
                string? fullPath = ResolveFontFilePath(fileVal, primaryFontsDir, fallbackFontsDir);
                if (fullPath is null) continue;

                string ext = Path.GetExtension(fullPath).ToLowerInvariant();
                if (ext is not (".ttf" or ".otf" or ".ttc" or ".otc")) continue;

                string[] families = ExtractNormalizedFamilies(rawName);
                if (families.Length == 0) continue;

                var fileAcc = new FamilyAccumulator();
                bool parsed = TryInspectFontFile(fullPath, fileAcc);
                int fallbackWeight = InferWeightFromRegistryName(rawName);

                foreach (string family in families)
                {
                    if (family.Length < 2 || family.StartsWith('@')) continue;
                    if (!target.TryGetValue(family, out var acc))
                    {
                        acc = new FamilyAccumulator();
                        target[family] = acc;
                    }

                    if (parsed)
                    {
                        foreach (int w in fileAcc.Weights) acc.Weights.Add(w);
                        if (fileAcc.IsVariable)
                        {
                            acc.IsVariable = true;
                            acc.VarMin = Math.Min(acc.VarMin, fileAcc.VarMin);
                            acc.VarMax = Math.Max(acc.VarMax, fileAcc.VarMax);
                        }
                    }
                    else
                    {
                        acc.Weights.Add(fallbackWeight);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Font registry read skipped ({subKeyPath}): {ex.Message}", isRun: IsLogEnabled);
        }
    }

    static string? ResolveFontFilePath(string? value, string primaryDir, string fallbackDir)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (Path.IsPathRooted(value)) return File.Exists(value) ? value : null;
        string primary = Path.Combine(primaryDir, value);
        if (File.Exists(primary)) return primary;
        string fallback = Path.Combine(fallbackDir, value);
        return File.Exists(fallback) ? fallback : null;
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
            fs.ReadExactly(head);

            List<uint> faceOffsets = [];
            if (head[0] == (byte)'t' && head[1] == (byte)'t' && head[2] == (byte)'c' && head[3] == (byte)'f')
            {
                uint numFonts = BinaryPrimitives.ReadUInt32BigEndian(head[8..12]);
                int cap = (int)Math.Min(numFonts, 24);
                byte[] offBytes = new byte[cap * 4];
                if (12L + offBytes.Length > fs.Length) return false;
                fs.ReadExactly(offBytes, 0, offBytes.Length);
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
                if ((long)faceOff + 12 > fs.Length) continue;
                fs.Position = faceOff;
                fs.ReadExactly(faceHead);

                ushort numTables = BinaryPrimitives.ReadUInt16BigEndian(faceHead[4..6]);
                if (numTables == 0 || numTables > 128) continue;

                int dirLen = numTables * 16;
                if (fs.Position + dirLen > fs.Length) continue;
                byte[] dirBuf = new byte[dirLen];
                fs.ReadExactly(dirBuf, 0, dirLen);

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

                if (os2Offset > 0 && os2Len >= 6 && (long)os2Offset + 6 <= fs.Length)
                {
                    fs.Position = os2Offset;
                    fs.ReadExactly(os2);
                    ushort weight = BinaryPrimitives.ReadUInt16BigEndian(os2[4..6]);
                    if (weight is >= 100 and <= 1000)
                    {
                        acc.Weights.Add(weight);
                        foundAny = true;
                    }
                }

                if (fvarOffset > 0 && fvarLen >= 16 && (long)fvarOffset + 16 <= fs.Length)
                {
                    fs.Position = fvarOffset;
                    fs.ReadExactly(fvarHead);
                    ushort axesOff = BinaryPrimitives.ReadUInt16BigEndian(fvarHead[4..6]);
                    ushort axisCount = BinaryPrimitives.ReadUInt16BigEndian(fvarHead[8..10]);
                    ushort axisSize = BinaryPrimitives.ReadUInt16BigEndian(fvarHead[10..12]);
                    if (axisSize >= 16 && axisCount > 0 && axisCount <= 16 && (long)axesOff + (long)axisCount * axisSize <= fvarLen)
                    {
                        long axisStart = (long)fvarOffset + axesOff;
                        byte[] axBuf = new byte[axisSize];
                        for (int a = 0; a < axisCount; a++)
                        {
                            long pos = axisStart + (long)a * axisSize;
                            if (pos + 16 > fs.Length) break;
                            fs.Position = pos;
                            fs.ReadExactly(axBuf, 0, 16);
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

    static string[] ExtractNormalizedFamilies(string rawRegistryName)
    {
        if (string.IsNullOrWhiteSpace(rawRegistryName)) return [];
        string clean = TrailingFormatTagRegex().Replace(rawRegistryName.Trim(), string.Empty).Trim();
        string[] parts = clean.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        List<string> results = [];
        foreach (string part in parts)
        {
            string normalized = NormalizeSingleFamily(part);
            if (normalized.Length >= 2) results.Add(normalized);
        }
        return [.. results];
    }

    static string NormalizeSingleFamily(string name)
    {
        string clean = name.Trim();
        for (int i = 0; i < 3; i++)
        {
            string next = TrailingStyleSuffixRegex().Replace(clean, string.Empty).Trim();
            if (next.Length < 2 || next == clean) break;
            clean = next;
        }
        return clean;
    }
}
