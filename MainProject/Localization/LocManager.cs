using System.Globalization;
using System.Reflection;
using System.Text;
using System.Xml.Linq;

namespace MyCoolPlayer.MainProject.Localization;

/// <summary>Drives Turkish/English localization for <see cref="Strings"/> under portable UserData.</summary>
public static class LocManager
{
    internal const bool IsLogEnabled = true;
    public const string SystemLanguage = "system";
    private const string EnglishResource = "MyCoolPlayer.MainProject.Localization.lang.en.xml";

    public static event Action? LanguageChanged;
    public static string Current { get; private set; } = "tr";

    static readonly Dictionary<string, string> DefaultTurkishValues = CaptureDefaultStrings();

    static Dictionary<string, string> CaptureDefaultStrings()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in StringFields())
            map[field.Name] = (string?)field.GetValue(null) ?? string.Empty;
        return map;
    }

    static void RestoreDefaultTurkishStrings()
    {
        foreach (var field in StringFields())
        {
            if (DefaultTurkishValues.TryGetValue(field.Name, out string? value))
                field.SetValue(null, value);
        }
    }

    private static string Folder => AppPaths.UserData;

    public static (string Code, string Name)[] Available
    {
        get
        {
            try
            {
                if (!Directory.Exists(Folder))
                    return [("tr", "Türkçe")];

                var found = Directory.GetFiles(Folder, "lang.*.xml")
                    .Select(file =>
                    {
                        var parts = Path.GetFileName(file).Split('.');
                        var code = parts.Length > 1 ? parts[1] : "??";
                        var name = code.ToUpperInvariant();
                        try
                        {
                            var doc = XDocument.Load(file);
                            var languageName = doc.Root?.Element("LanguageName")?.Value;
                            if (!string.IsNullOrWhiteSpace(languageName))
                                name = languageName;
                        }
                        catch (Exception ex)
                        {
                            LocalizationLog.App($"Could not read the language name from {Path.GetFileName(file)}: {ex.GetType().Name}");
                        }
                        return (Code: code, Name: name);
                    })
                    .OrderBy(item => item.Name, StringComparer.CurrentCulture)
                    .ToArray();

                return found.Length > 0 ? found : [("tr", "Türkçe")];
            }
            catch (Exception ex)
            {
                LocalizationLog.Error("Could not list the available languages", ex);
                return [("tr", "Türkçe")];
            }
        }
    }

    private static FieldInfo[] StringFields() => typeof(Strings)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(string))
        .ToArray();

    private static string PathFor(string language) => Path.Combine(Folder, $"lang.{language}.xml");

    public static void Init(string configuredLanguage)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var currentVersion = AppPaths.PayloadVersion;
            RefreshShippedFile(PathFor("tr"), currentVersion, () => WriteXml(PathFor("tr"), "Türkçe", currentVersion));
            RefreshShippedFile(PathFor("en"), currentVersion, () => ExtractEnglish(currentVersion));
        }
        catch (Exception ex)
        {
            LocalizationLog.Error("Preparing the language files failed", ex);
        }

        Apply(configuredLanguage);
    }

    private static void RefreshShippedFile(string path, string currentVersion, Action write)
    {
        try
        {
            if (!File.Exists(path))
            {
                write();
                return;
            }

            var stamped = ReadVersion(path);
            if (stamped == currentVersion && HasAllKeys(path))
                return;

            var backup = path + ".previous";
            File.Copy(path, backup, overwrite: true);
            write();
        }
        catch (Exception ex)
        {
            LocalizationLog.Error($"Could not refresh {Path.GetFileName(path)}", ex);
        }
    }

    private static bool HasAllKeys(string path)
    {
        try
        {
            var doc = XDocument.Load(path);
            var names = doc.Root?.Elements("s")
                .Select(e => e.Attribute("name")?.Value)
                .Where(n => n is not null)
                .ToHashSet(StringComparer.Ordinal) ?? [];
            return StringFields().All(f => names.Contains(f.Name));
        }
        catch
        {
            return false;
        }
    }

    private static string? ReadVersion(string path)
    {
        try
        {
            return XDocument.Load(path).Root?.Element("Version")?.Value;
        }
        catch
        {
            return null;
        }
    }

    public static void Apply(string configuredLanguage)
    {
        var language = Resolve(configuredLanguage);

        try
        {
            if (language == "tr")
            {
                RestoreDefaultTurkishStrings();
                var turkishPath = PathFor("tr");
                if (File.Exists(turkishPath))
                    ReadInto(turkishPath);
            }
            else
            {
                var path = PathFor(language);
                if (File.Exists(path))
                {
                    ReadInto(path);
                }
                else
                {
                    language = "tr";
                    RestoreDefaultTurkishStrings();
                }
            }

            Current = language;
            var culture = new CultureInfo(language);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = culture;
            CultureInfo.DefaultThreadCurrentUICulture = culture;
        }
        catch (Exception ex)
        {
            LocalizationLog.Error($"Applying the language '{language}' failed", ex);
        }

        try
        {
            LanguageChanged?.Invoke();
        }
        catch (Exception ex)
        {
            LocalizationLog.Error("A LanguageChanged handler threw", ex);
        }
    }

    public static string Resolve(string configuredLanguage)
    {
        var configured = (configuredLanguage ?? string.Empty).Trim().ToLowerInvariant();
        if (configured.Length > 0 && configured != SystemLanguage)
            return configured;

        try
        {
            var system = CultureInfo.InstalledUICulture.TwoLetterISOLanguageName.ToLowerInvariant();
            if (File.Exists(PathFor(system)) || system is "tr" or "en")
                return system;
        }
        catch (Exception ex)
        {
            LocalizationLog.Error("Could not read the Windows display language", ex);
        }

        return "en";
    }

    private static void WriteXml(string path, string languageName, string version)
    {
        try
        {
            var doc = new XDocument(new XElement("strings",
                new XElement("LanguageName", languageName),
                new XElement("Version", version),
                StringFields().Select(f => new XElement("s",
                    new XAttribute("name", f.Name),
                    Escape((string?)f.GetValue(null) ?? string.Empty)))));

            File.WriteAllText(path, doc.ToString(), new UTF8Encoding(false));
            LocalizationLog.App($"Wrote the language baseline {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            LocalizationLog.Error("Writing the language baseline failed", ex);
        }
    }

    private static void ReadInto(string path)
    {
        try
        {
            var doc = XDocument.Load(path);
            var map = StringFields().ToDictionary(f => f.Name, StringComparer.Ordinal);
            var count = 0;

            foreach (var element in doc.Root?.Elements("s") ?? [])
            {
                var name = element.Attribute("name")?.Value;
                if (name is not null && map.TryGetValue(name, out var field))
                {
                    field.SetValue(null, Unescape(element.Value));
                    count++;
                }
            }

            LocalizationLog.App($"Loaded {count} localized string(s) from {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            LocalizationLog.Error($"Reading {Path.GetFileName(path)} failed", ex);
        }
    }

    private static void ExtractEnglish(string version)
    {
        var path = PathFor("en");
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EnglishResource);
            if (stream is null)
            {
                LocalizationLog.App($"The embedded resource {EnglishResource} is missing; English is unavailable.");
                return;
            }

            var doc = XDocument.Load(stream);
            doc.Root?.Element("Version")?.Remove();
            doc.Root?.AddFirst(new XElement("Version", version));
            doc.Save(path);
            LocalizationLog.App("Wrote lang.en.xml");
        }
        catch (Exception ex)
        {
            LocalizationLog.Error("Extracting lang.en.xml failed", ex);
        }
    }

    private static string Escape(string s) => s.Replace("\r\n", "\n").Replace("\n", "\\n");
    private static string Unescape(string s) => s.Replace("\\n", "\n");
}
