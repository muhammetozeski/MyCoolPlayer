using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading.Channels;
using System.Xml.Linq;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Platform;

namespace MyCoolPlayer.MainProject.Infrastructure;

/// <summary>Connects portable settings, themes, and localization at application startup and manages resilient Channel-backed background settings persistence.</summary>
public static class ApplicationServices
{
    const bool IsLogEnabled = true;
    const int DefaultSettingsSaveCoalesceMs = 200;

    static readonly object InitializationLock = new();
    static readonly Channel<int> SettingsSaveChannel = Channel.CreateBounded<int>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = false
    });
    static int _settingsWorkerStarted;
    static volatile bool _settingsDirty;
    static bool Initialized;

    /// <summary>Loads portable settings, theme, and shipped languages once per process.</summary>
    /// <returns>Operation result indicating whether startup initialization succeeded.</returns>
    public static OperationResult<bool> Initialize() => RunSafely(() =>
    {
        lock (InitializationLock)
        {
            if (Initialized)
            {
                Log("ApplicationServices.Initialize skipped; state=already-initialized", isRun: IsLogEnabled);
                return;
            }

            Stopwatch stageStopwatch = Stopwatch.StartNew();
            try
            {
                Log($"ApplicationServices.Initialize starting; root={AppPaths.Root}; userData={AppPaths.UserData}; appCache={AppPaths.AppCache}; configFile={ConfigFileName}; payloadVersion={AppPaths.PayloadVersion}", isRun: IsLogEnabled);
                Directory.CreateDirectory(AppPaths.UserData);

                Stopwatch settingsStopwatch = Stopwatch.StartNew();
                try
                {
                    SettingsManager.LoadSettings(ConfigFileName);
                }
                catch (FormatException ex)
                {
                    Log($"Settings load reported invalid entries that fell back to defaults; path={ConfigFileName}; error={ex}", LogLevel.Warning, isRun: IsLogEnabled);
                }
                finally
                {
                    settingsStopwatch.Stop();
                    Log($"Settings load stage finished; path={ConfigFileName}; settingCount={SettingsManager.GetAllSettings().Length}; elapsedMs={settingsStopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
                }

                Logger.ActivateLogging = Settings.EnableLogging.Value;
                LocManager.Init(Settings.Language.Value);

                string[] discoveredLanguages = LocManager.Available
                    .Select(static item => $"discoveredLanguage={item.Code}; displayName={item.Name}\n")
                    .ToArray();
                Log(discoveredLanguages, isRun: IsLogEnabled);

                SettingsManagerSettings.IsTurkish = LocManager.Current == "tr";
                ThemeManager.ApplyByName(Settings.ThemeName.Value);

                ValidateLanguageFile("tr");
                ValidateLanguageFile("en");
                string resolvedLanguage = LocManager.Resolve(Settings.Language.Value);
                ValidateAppliedLanguage(resolvedLanguage);

                Initialized = true;
                Log($"Application initialized; root={AppPaths.Root}; configuredLanguage={Settings.Language.Value}; resolvedLanguage={resolvedLanguage}; activeLanguage={LocManager.Current}; theme={ThemeManager.Current.Name}; settings={SettingsManager.GetAllSettings().Length}; loggingActive={Logger.ActivateLogging}", isRun: IsLogEnabled);
            }
            finally
            {
                stageStopwatch.Stop();
                Log($"ApplicationServices.Initialize core stage finished; initialized={Initialized}; elapsedMs={stageStopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
            }
        }
    });

    /// <summary>
    /// Enqueues a coalesced, non-blocking background save of portable settings to <c>UserData\config.txt</c> via a bounded <see cref="Channel{T}"/>,
    /// preventing overlapping writes and synchronous UI-thread disk I/O during rapid clicks or slider drags.
    /// </summary>
    /// <param name="coalesceMs">Quiet coalescing window in milliseconds before the single reader writes to disk.</param>
    public static void ScheduleSaveSettings(int coalesceMs = DefaultSettingsSaveCoalesceMs)
    {
        Logger.ActivateLogging = Settings.EnableLogging.Value;
        _settingsDirty = true;
        EnsureSettingsSaveWorkerStarted();
        SettingsSaveChannel.Writer.TryWrite(Math.Clamp(coalesceMs, 20, 3000));
    }

    static void EnsureSettingsSaveWorkerStarted()
    {
        if (Interlocked.CompareExchange(ref _settingsWorkerStarted, 1, 0) == 0)
            _ = Task.Run(RunSettingsSaveChannelLoopAsync);
    }

    static async Task RunSettingsSaveChannelLoopAsync()
    {
        var reader = SettingsSaveChannel.Reader;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            int delayMs = DefaultSettingsSaveCoalesceMs;
            while (reader.TryRead(out int requestedDelay))
                delayMs = requestedDelay;

            await Task.Delay(delayMs).ConfigureAwait(false);
            while (reader.TryRead(out _)) { }

            if (_settingsDirty)
                await FlushScheduledSettingsAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Synchronously flushes any pending coalesced settings changes during application shutdown.</summary>
    public static void FlushPendingSettings()
    {
        while (SettingsSaveChannel.Reader.TryRead(out _)) { }
        if (!_settingsDirty)
            return;

        _ = SaveSettings(reportUiError: false);
    }

    /// <summary>Saves registered settings under <c>UserData\config.txt</c> through the shared failure boundary.</summary>
    /// <param name="reportUiError">Whether to surface an error recovery dialog if disk writing fails.</param>
    /// <returns>Operation result indicating whether saving settings succeeded.</returns>
    public static OperationResult<bool> SaveSettings(bool reportUiError = true)
    {
        var result = RunSafely(() =>
        {
            SaveSettingsCoreWithRecovery();
            _settingsDirty = false;
            MainEvents.NotifySettingsChanged();
        });

        if (!result.Succeeded && reportUiError)
        {
            _settingsDirty = true;
            ReportSettingsSaveFailure(result.Error);
        }

        return result;
    }

    static async Task FlushScheduledSettingsAsync()
    {
        var result = await RunSafelyAsync(async cancellationToken =>
        {
            await Resilience.ExecuteResilientlyAsync(
                token => Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    SaveSettingsCoreWithRecovery();
                }, token),
                shouldRetry: static exception => exception is IOException or UnauthorizedAccessException,
                cancellationToken: cancellationToken,
                retryCount: 2,
                attemptTimeout: TimeSpan.FromSeconds(4),
                totalTimeout: TimeSpan.FromSeconds(12),
                retryDelay: TimeSpan.FromMilliseconds(120),
                operationName: "PersistSettingsBackground").ConfigureAwait(false);

            _settingsDirty = false;
            MainEvents.NotifySettingsChanged();
        }, operationName: "FlushScheduledSettingsAsync").ConfigureAwait(false);

        if (!result.Succeeded)
        {
            _settingsDirty = true;
            ReportSettingsSaveFailure(result.Error);
        }
    }

    static void SaveSettingsCoreWithRecovery()
    {
        bool nextLogging = Settings.EnableLogging.Value;
        if (nextLogging)
            Logger.ActivateLogging = true;

        Log($"ApplicationServices.SaveSettings starting; path={ConfigFileName}; enableLogging={nextLogging}", isRun: IsLogEnabled);
        try
        {
            Directory.CreateDirectory(AppPaths.UserData);
            SettingsManager.SaveSettings(ConfigFileName);
        }
        catch (Exception primaryException) when (primaryException is IOException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            Log($"Primary settings save failed; recreating UserData directory and clearing stale temp artifact; path={ConfigFileName}; error={primaryException.Message}", LogLevel.Warning, isRun: IsLogEnabled);
            Directory.CreateDirectory(AppPaths.UserData);
            string staleTempPath = ConfigFileName + ".tmp";
            if (File.Exists(staleTempPath))
            {
                try
                {
                    FileAttributes attrs = File.GetAttributes(staleTempPath);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(staleTempPath, attrs & ~FileAttributes.ReadOnly);
                    File.Delete(staleTempPath);
                }
                catch (Exception cleanupException)
                {
                    Log($"Stale settings temp cleanup failed; path={staleTempPath}; error={cleanupException.Message}", LogLevel.Warning, isRun: IsLogEnabled);
                }
                SettingsManager.SaveSettings(ConfigFileName);
            }
            else
            {
                throw;
            }
        }

        Log($"Settings saved; path={ConfigFileName}; count={SettingsManager.GetAllSettings().Length}; loggingActive={nextLogging}", isRun: IsLogEnabled);

        if (!nextLogging)
            Logger.ActivateLogging = false;
    }

    static void ReportSettingsSaveFailure(Exception? error)
    {
        DialogWindowState.ReportOperationError(new OperationErrorReport(
            ErrorKey: "settings-save",
            Title: Strings.ErrorSettingsSaveFailedTitle,
            UserMessage: Strings.ErrorSettingsSaveFailedMessage,
            TargetPath: ConfigFileName,
            TechnicalDetail: error?.ToString(),
            RetryAction: static () => FlushScheduledSettingsAsync()));
    }

    /// <summary>Applies a complete language file and optionally persists the selection.</summary>
    /// <param name="language">Requested language code (<c>tr</c>, <c>en</c>, or <c>system</c>).</param>
    /// <param name="persist">True to persist the selection in portable settings.</param>
    /// <returns>Operation result carrying the active resolved language code.</returns>
    public static OperationResult<string> ChangeLanguage(string language, bool persist = true) => RunSafely(() =>
    {
        string previousLanguage = LocManager.Current;
        string resolvedLanguage = LocManager.Resolve(language);
        Log($"ApplicationServices.ChangeLanguage starting; previous={previousLanguage}; requested={language}; resolved={resolvedLanguage}; persist={persist}", isRun: IsLogEnabled);

        ValidateLanguageFile(resolvedLanguage);
        LocManager.Apply(language);
        SettingsManagerSettings.IsTurkish = LocManager.Current == "tr";
        ValidateAppliedLanguage(resolvedLanguage);
        if (persist)
        {
            Settings.Language.Value = language;
            ScheduleSaveSettings(120);
        }

        Log($"Language changed; previous={previousLanguage}; selection={language}; resolved={resolvedLanguage}; active={LocManager.Current}; persisted={persist}", isRun: IsLogEnabled);
        return LocManager.Current;
    });

    /// <summary>Applies a theme by name and optionally persists it in settings.</summary>
    /// <param name="themeName">Target palette display name.</param>
    /// <param name="persist">True to persist the applied palette name in portable settings.</param>
    /// <returns>Operation result carrying the active palette name.</returns>
    public static OperationResult<string> ChangeTheme(string themeName, bool persist = true) => RunSafely(() =>
    {
        string previousTheme = ThemeManager.Current.Name;
        Log($"ApplicationServices.ChangeTheme starting; previous={previousTheme}; requested={themeName}; persist={persist}", isRun: IsLogEnabled);

        ThemeManager.ApplyByName(themeName);
        if (persist)
        {
            Settings.ThemeName.Value = ThemeManager.Current.Name;
            ScheduleSaveSettings(120);
        }

        Log($"Theme changed; previous={previousTheme}; requested={themeName}; active={ThemeManager.Current.Name}; persisted={persist}", isRun: IsLogEnabled);
        return ThemeManager.Current.Name;
    });

    static Dictionary<string, string> ValidateLanguageFile(string language)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        string path = Path.Combine(AppPaths.UserData, $"lang.{language}.xml");
        int entryCount = 0;
        int expectedFieldCount = 0;
        try
        {
            _ = CultureInfo.GetCultureInfo(language);
            var document = XDocument.Load(path);
            if (document.Root?.Name != "strings")
                throw new InvalidDataException($"Invalid language document: {path}");

            var values = document.Root.Elements("s").ToDictionary(
                element => element.Attribute("name")?.Value ?? throw new InvalidDataException($"A language entry has no name: {path}"),
                element => element.Value.Replace("\\n", "\n"),
                StringComparer.Ordinal);
            entryCount = values.Count;

            foreach (var field in typeof(Strings).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.FieldType != typeof(string))
                    continue;
                expectedFieldCount++;
                if (!values.ContainsKey(field.Name))
                    throw new InvalidDataException($"Language {language} is missing {field.Name}.");
            }

            return values;
        }
        finally
        {
            stopwatch.Stop();
            Log($"Validated language file; language={language}; path={path}; entryCount={entryCount}; expectedFieldCount={expectedFieldCount}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    static void ValidateAppliedLanguage(string language)
    {
        var values = ValidateLanguageFile(language);
        if (LocManager.Current != language)
            throw new InvalidDataException($"Expected language {language}, received {LocManager.Current}.");

        foreach (var field in typeof(Strings).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.FieldType == typeof(string) && !Equals(field.GetValue(null), values[field.Name]))
                throw new InvalidDataException($"Language {language} was not applied to {field.Name}.");
        }

        Log($"Verified active Strings fields match language '{language}'; fieldCount={values.Count}", isRun: IsLogEnabled);
    }
}
