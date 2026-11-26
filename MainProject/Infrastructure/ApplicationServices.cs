using System.Reflection;
using System.Xml.Linq;

namespace MyCoolPlayer.MainProject.Infrastructure;

/// <summary>Connects portable settings, themes, and localization at application startup.</summary>
public static class ApplicationServices
{
    const bool IsLogEnabled = true;
    static readonly object InitializationLock = new();
    static bool Initialized;

    /// <summary>Loads portable settings, theme, and shipped languages once per process.</summary>
    public static OperationResult<bool> Initialize() => RunSafely(() =>
    {
        lock (InitializationLock)
        {
            if (Initialized)
                return;

            Directory.CreateDirectory(AppPaths.UserData);
            try
            {
                SettingsManager.LoadSettings(ConfigFileName);
            }
            catch (FormatException ex)
            {
                Log($"Some settings fell back to defaults: {ex.Message}", isRun: IsLogEnabled);
            }

            Logger.ActivateLogging = Settings.EnableLogging.Value;
            LocManager.Init(Settings.Language.Value);
            SettingsManagerSettings.IsTurkish = LocManager.Current == "tr";
            ThemeManager.ApplyByName(Settings.ThemeName.Value);

            ValidateLanguageFile("tr");
            ValidateLanguageFile("en");
            ValidateAppliedLanguage(LocManager.Resolve(Settings.Language.Value));

            Initialized = true;
            Log($"Application initialized; root={AppPaths.Root}; language={LocManager.Current}; theme={ThemeManager.Current.Name}; settings={SettingsManager.GetAllSettings().Length}", isRun: IsLogEnabled);
        }
    });

    /// <summary>Saves registered settings under UserData through the shared failure boundary.</summary>
    public static OperationResult<bool> SaveSettings() => RunSafely(() =>
    {
        Directory.CreateDirectory(AppPaths.UserData);
        SettingsManager.SaveSettings(ConfigFileName);
        Logger.ActivateLogging = Settings.EnableLogging.Value;
        Log($"Settings saved; path={ConfigFileName}; count={SettingsManager.GetAllSettings().Length}", isRun: IsLogEnabled);
    });

    /// <summary>Applies a complete language file and optionally persists the selection.</summary>
    public static OperationResult<string> ChangeLanguage(string language, bool persist = true) => RunSafely(() =>
    {
        string resolvedLanguage = LocManager.Resolve(language);
        ValidateLanguageFile(resolvedLanguage);
        LocManager.Apply(language);
        SettingsManagerSettings.IsTurkish = LocManager.Current == "tr";
        ValidateAppliedLanguage(resolvedLanguage);
        if (persist)
        {
            Settings.Language.Value = language;
            SettingsManager.SaveSettings(ConfigFileName);
        }
        Log($"Language changed; selection={language}; active={LocManager.Current}; persisted={persist}", isRun: IsLogEnabled);
        return LocManager.Current;
    });

    /// <summary>Applies a theme by name and persists it in settings.</summary>
    public static OperationResult<string> ChangeTheme(string themeName, bool persist = true) => RunSafely(() =>
    {
        ThemeManager.ApplyByName(themeName);
        if (persist)
        {
            Settings.ThemeName.Value = ThemeManager.Current.Name;
            SettingsManager.SaveSettings(ConfigFileName);
        }
        Log($"Theme changed; active={ThemeManager.Current.Name}; persisted={persist}", isRun: IsLogEnabled);
        return ThemeManager.Current.Name;
    });

    static Dictionary<string, string> ValidateLanguageFile(string language)
    {
        _ = System.Globalization.CultureInfo.GetCultureInfo(language);
        string path = Path.Combine(AppPaths.UserData, $"lang.{language}.xml");
        var document = XDocument.Load(path);
        if (document.Root?.Name != "strings")
            throw new InvalidDataException($"Invalid language document: {path}");
        var values = document.Root.Elements("s").ToDictionary(
            element => element.Attribute("name")?.Value ?? throw new InvalidDataException($"A language entry has no name: {path}"),
            element => element.Value.Replace("\\n", "\n"), StringComparer.Ordinal);
        foreach (var field in typeof(Strings).GetFields(BindingFlags.Public | BindingFlags.Static))
            if (field.FieldType == typeof(string) && !values.ContainsKey(field.Name))
                throw new InvalidDataException($"Language {language} is missing {field.Name}.");
        return values;
    }

    static void ValidateAppliedLanguage(string language)
    {
        var values = ValidateLanguageFile(language);
        if (LocManager.Current != language)
            throw new InvalidDataException($"Expected language {language}, received {LocManager.Current}.");
        foreach (var field in typeof(Strings).GetFields(BindingFlags.Public | BindingFlags.Static))
            if (field.FieldType == typeof(string) && !Equals(field.GetValue(null), values[field.Name]))
                throw new InvalidDataException($"Language {language} was not applied to {field.Name}.");
    }
}
