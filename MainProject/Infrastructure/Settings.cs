using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MyCoolPlayer.MainProject.Infrastructure;

internal static class SettingsManagerSettings
{
    public const string ConfigFileName = "config.txt";
    public const string CommentPrefix = "#";
    public const string KeyValueSeparator = "=";
    public static readonly string AppTitle = Assembly.GetEntryAssembly()?.GetName().Name ?? Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "MyCoolPlayer";
    public static readonly string ThisExeFolder = AppContext.BaseDirectory;
    public static bool IsTurkish;
    public const string DescriptionFormatEnglish = "{0} expects {1}. Default: {2}.";
    public const string DescriptionFormatTurkish = "{0} için {1} girin. Varsayılan değer: {2}.";
    public const string ExampleFormatEnglish = " Example: {0}.";
    public const string ExampleFormatTurkish = " Örnek: {0}.";
    public const string OptionalDescriptionEnglish = " You may leave it blank.";
    public const string OptionalDescriptionTurkish = " Boş bırakabilirsiniz.";
}

/// <summary>Persistent application preferences. Field names map directly to config keys.</summary>
public static class Settings
{
    public static readonly Setting<string> Language = new("system");
    public static readonly Setting<bool> EnableLogging = new(true);
    public static readonly Setting<string> ThemeName = new("Compact Graphite");
    public static readonly Setting<float> Volume = new(0.85f);
    /// <summary>Custom mouse-wheel master volume step in normalized gain units (for example 0.05 = 5%, or ultra-fine float steps set via middle-click).</summary>
    public static readonly Setting<float> VolumeWheelStep = new(0.05f);
    public static readonly Setting<bool> IsMuted = new(false);
    public static readonly Setting<bool> Shuffle = new(false);
    public static readonly Setting<int> RepeatMode = new(0); // 0=Off, 1=All, 2=One
    public static readonly Setting<float> PlaybackSpeed = new(1.0f);
    /// <summary>Increment/decrement step for playback speed adjustments, controllable via Mouse 5 (+) and Mouse 4 (-).</summary>
    public static readonly Setting<float> PlaybackSpeedStep = new(0.01f);
    /// <summary>When true, phase-locked WSOLA time-stretching preserves original musical pitch across playback speed changes.</summary>
    public static readonly Setting<bool> PreservePitchOnSpeed = new(true);
    /// <summary>Independent pitch transposition in semitones (-12.0 to +12.0).</summary>
    public static readonly Setting<float> PitchSemitones = new(0f);
    public static readonly Setting<string> VisualizerMode = new("PrecisionBars");
    public static readonly Setting<float> VisualizerSensitivity = new(1.65f);
    public static readonly Setting<bool> VisualizerPeakHold = new(true);
    public static readonly Setting<bool> ShowSeekWaveform = new(true);
    public static readonly Setting<int> VisualizerFps = new(60);
    public static readonly Setting<bool> AutoStampGuid = new(true);
    public static readonly Setting<bool> WriteGuidToComment = new(true);
    public static readonly Setting<bool> WriteGuidToNtfsAds = new(true);
    public static readonly Setting<string> SelectedSoundFont = new("TimGM6mb.sf2");
    public static readonly Setting<string> LastOpenedFolder = new("");
    public static readonly Setting<bool> AlwaysOnTop = new(false);
    /// <summary>Minimum pixel alpha (0..255) that captures mouse clicks on the transparent desktop stage; 255 captures only opaque surfaces.</summary>
    public static readonly Setting<byte> MinimumClickableAlpha = new(AppConstants.DefaultMinimumClickableAlpha);
    public static readonly Setting<bool> ShowRemainingTime = new(false);
    public static readonly Setting<bool> EnableGlobalMediaKeys = new(true);
    public static readonly Setting<bool> SoftLimiterEnabled = new(true);
    public static readonly Setting<bool> AutoNormalizeLoudness = new(false);
    public static readonly Setting<bool> SkipSilenceEnabled = new(false);
    public static readonly Setting<bool> ResumeLastSession = new(true);
    public static readonly Setting<string> LastTrackPath = new("");
    public static readonly Setting<double> LastTrackPositionSec = new(0.0);
    public static readonly Setting<string> LastActivePlaylistId = new("");
    public static readonly Setting<bool> EqEnabled = new(false);
    public static readonly Setting<string> EqPresetName = new("Flat");
    public static readonly Setting<string> EqBandGains = new("0,0,0,0,0,0,0,0,0,0");
    public static readonly Setting<float> EqPreampDb = new(0f);
    public static readonly Setting<float> StereoBalance = new(0f);
    public static readonly Setting<float> StereoWidth = new(1.0f);
    public static readonly Setting<int> TrackerInterpolation = new(8); // 1=RAW Amiga/DOS, 2=Linear, 8=Sinc
    public static readonly Setting<string> AudioOutputDeviceId = new("");
    public static readonly Setting<float> CrossfadeSeconds = new(0f);
    public static readonly Setting<string> UiFontFamily = new("Segoe UI");
    public static readonly Setting<float> UiFontSizePx = new(12f);
    public static readonly Setting<int> UiFontWeightOffset = new(0);

    /// <summary>Smart loop termination mode for naturally looping tracks: 0=PlayOnce, 1=SmartFadeOut, 2=Infinite.</summary>
    public static readonly Setting<int> LoopPolicyMode = new(1);

    /// <summary>Target number of full loops before smart fade-out (valid range: 1..16).</summary>
    public static readonly Setting<int> LoopTargetCount = new(2);

    /// <summary>Maximum playback duration ceiling in minutes before smart fade-out (valid range: 1..30).</summary>
    public static readonly Setting<int> LoopMaxMinutes = new(3);

    /// <summary>Smart fade-out tail duration in seconds (valid range: 1..15).</summary>
    public static readonly Setting<int> LoopFadeSeconds = new(4);

    /// <summary>When true, format-embedded fade durations (such as SPC or NSFE) take precedence over <see cref="LoopFadeSeconds"/>.</summary>
    public static readonly Setting<bool> LoopPreferEmbeddedFade = new(true);

    /// <summary>Persisted per-decoder hardware emulation options serialized as a JSON dictionary keyed by <c>scopeKey.optionId</c>.</summary>
    public static readonly Setting<string> DecoderHardwareOptionsJson = new("{}", isOptional: true);

    /// <summary>Enables advanced diagnostic and debug settings in the Settings UI (disabled by default).</summary>
    public static readonly Setting<bool> ShowDebugSettings = new(false);

    /// <summary>When <see cref="ShowDebugSettings"/> is also enabled, displays disabled action buttons that are normally hidden.</summary>
    public static readonly Setting<bool> ShowDisabledHiddenButtons = new(false);

    /// <summary>Number of most-frequently used playlists shown directly for one-click membership and context-menu actions.</summary>
    public static readonly Setting<int> QuickPlaylistChipCount = new(5);

    /// <summary>Context menu presentation mode: Grouped, Collapsible, or Flat.</summary>
    public static readonly Setting<string> ContextMenuStyle = new("Grouped");

    /// <summary>Renders the playing track's album cover behind the visualizer on the main stage.</summary>
    public static readonly Setting<bool> ShowCoverArtBackdrop = new(true);

    /// <summary>Opacity (0.05..1.0) of the main stage album cover backdrop.</summary>
    public static readonly Setting<float> CoverArtBackdropOpacity = new(0.28f);

    /// <summary>Gaussian blur radius in pixels (0..32) for the main stage album cover backdrop.</summary>
    public static readonly Setting<float> CoverArtBackdropBlurPx = new(6f);

    /// <summary>Scale multiplier (0.5..2.0) of the main stage album cover backdrop.</summary>
    public static readonly Setting<float> CoverArtBackdropScale = new(1.04f);

    /// <summary>Anchor/fit preset for the main stage album cover backdrop: center, left, right, top, bottom, contain.</summary>
    public static readonly Setting<string> CoverArtBackdropPosition = new("center");

    /// <summary>Horizontal offset percentage (-50..50) of the main stage album cover backdrop.</summary>
    public static readonly Setting<float> CoverArtBackdropOffsetX = new(0f);

    /// <summary>Vertical offset percentage (-50..50) of the main stage album cover backdrop.</summary>
    public static readonly Setting<float> CoverArtBackdropOffsetY = new(0f);

    /// <summary>Layer ordering relative to the ambient glow: BehindAmbient or AboveAmbient (always behind visualizer lines).</summary>
    public static readonly Setting<string> CoverArtBackdropLayer = new("AboveAmbient");

    /// <summary>Writes rating, comment, title, artist, and track number edits back to supported audio file tags.</summary>
    public static readonly Setting<bool> WriteMetadataToAudioFiles = new(true);

    /// <summary>Serialized ordered list of visible Tracks table columns.</summary>
    public static readonly Setting<string> TracksVisibleColumnsJson = new("", isOptional: true);

    /// <summary>Shows optional inline up/down reorder buttons on each track row in addition to drag-and-drop.</summary>
    public static readonly Setting<bool> ShowTrackRowReorderButtons = new(false);

    /// <summary>Serialized user hotkey overrides mapping action id to key chord string.</summary>
    public static readonly Setting<string> CustomHotkeysJson = new("{}", isOptional: true);

    /// <summary>Serialized cross-panel widget docking layout for Customize Mode.</summary>
    public static readonly Setting<string> UiDockLayoutJson = new("{}", isOptional: true);

    /// <summary>When true, displays the full horizontal visualizer mode bar instead of the compact dropdown menu.</summary>
    public static readonly Setting<bool> ShowVisualizerModeBar = new(false);

    /// <summary>Serialized playlist usage frequency map used to rank quick-access playlists.</summary>
    public static readonly Setting<string> PlaylistUsageCountsJson = new("{}", isOptional: true);

    /// <summary>Persisted text content of the built-in quick scratchpad / notes panel.</summary>
    public static readonly Setting<string> QuickNotesText = new("", isOptional: true);

    /// <summary>Serialized list of user-created parameterized custom toolbar buttons.</summary>
    public static readonly Setting<string> CustomUserButtonsJson = new("[]", isOptional: true);

    /// <summary>Serialized map of system-wide global hotkey chords keyed by action identifier.</summary>
    public static readonly Setting<string> GlobalHotkeysJson = new("{\"play-pause\":\"Shift+AltGr+Ç\"}", isOptional: true);

    /// <summary>Master power toggle for the real-time psychoacoustic and spatial audio enhancer DSP chain.</summary>
    public static readonly Setting<bool> AudioEnhancerEnabled = new(false);

    /// <summary>Active named profile for the real-time audio enhancer DSP chain.</summary>
    public static readonly Setting<string> AudioEnhancerPreset = new("Off");

    /// <summary>Psychoacoustic sub-bass harmonic synthesis intensity (0.0..1.0).</summary>
    public static readonly Setting<float> AudioSubBassAmount = new(0f);

    /// <summary>High-frequency harmonic exciter and air shelf intensity (0.0..1.0).</summary>
    public static readonly Setting<float> AudioClarityAmount = new(0f);

    /// <summary>Phase-safe 3D stage widening, early reflection externalization, and binaural crossfeed intensity (0.0..1.0).</summary>
    public static readonly Setting<float> AudioSpatialAmount = new(0f);

    /// <summary>Mid-channel speech/vocal presence focus intensity (0.0..1.0).</summary>
    public static readonly Setting<float> AudioVocalFocusAmount = new(0f);

    /// <summary>K-weighted dynamic loudness leveler and low-volume equal-loudness compensation intensity (0.0..1.0).</summary>
    public static readonly Setting<float> AudioDynamicLevelerAmount = new(0f);

    /// <summary>Asymmetric even-harmonic analog warmth saturation intensity (0.0..1.0).</summary>
    public static readonly Setting<float> AudioWarmthAmount = new(0f);

    /// <summary>4-line Householder FDN room acoustic ambience intensity (0.0..1.0).</summary>
    public static readonly Setting<float> AudioAmbienceAmount = new(0f);

    /// <summary>When true, renders the visualizer canvas layer(s) on the main Player stage (can be toggled off over video or cover art).</summary>
    public static readonly Setting<bool> VisualizerOverlayVisible = new(true);

    /// <summary>Serialized list of multi-instance, freely positionable visualizer canvas slots on the main Player stage.</summary>
    public static readonly Setting<string> VisualizerSlotsJson = new("", isOptional: true);

    /// <summary>Serialized set of built-in UI element slot identifiers moved/hidden out of their default positions.</summary>
    public static readonly Setting<string> HiddenBuiltInSlotsJson = new("[]", isOptional: true);

    /// <summary>Configurable single-click action on the main Player video/visualizer stage: PlayPause, ToggleVisualizer, CycleVisualizer, or None.</summary>
    public static readonly Setting<string> StageSingleClickAction = new("PlayPause");

    /// <summary>Configurable double-click action on the main Player video/visualizer stage: Fullscreen, MaximizeStage, CycleVisualizer, ToggleVisualizer, or None.</summary>
    public static readonly Setting<string> StageDoubleClickAction = new("Fullscreen");

    /// <summary>Active WebGL2 GPU video enhancement preset identifier.</summary>
    public static readonly Setting<string> VideoPreset = new("CinemaHdr");

    /// <summary>Contrast Adaptive Sharpening (CAS) intensity for video playback (0.0..1.0).</summary>
    public static readonly Setting<float> VideoSharpness = new(0.35f);

    /// <summary>Gradient debanding filter intensity for video playback (0.0..1.0).</summary>
    public static readonly Setting<float> VideoDeband = new(0.30f);

    /// <summary>Dynamic tone contrast and HDR highlight/shadow recovery intensity for video playback (0.0..1.0).</summary>
    public static readonly Setting<float> VideoHdrToneBoost = new(0.35f);

    /// <summary>Edge-preserving luma denoise intensity for low-bitrate video playback (0.0..1.0).</summary>
    public static readonly Setting<float> VideoDenoise = new(0f);

    /// <summary>Video viewport aspect fitting mode: Fit, Fill, 16:9, 4:3, or Original.</summary>
    public static readonly Setting<string> VideoAspectMode = new("Fit");
}

public interface ISetting
{
    string Key { get; }
    string KeyHumanReadable { get; }
    string DisplayName { get; }
    string Description { get; }
    string? ValueExample { get; }
    bool IsOptional { get; }
    Type ValueType { get; }
    object? Value { get; set; }
    object? DefaultValue { get; }
    bool IsDefault { get; }
    bool TrySetFromText(string text);
    void LoadFromStr(string value);
    void ResetToDefault();
}

internal interface ISettingSetup
{
    string Key { get; }
    void InitializeKey(string key);
    void LoadFromStr(string value);
    bool TryLoadSerialized(string value);
    string Serialize();
}

public class Setting<T> : ISetting, ISettingSetup
{
    const bool IsLogEnabled = true;
    private static readonly Type ParsedType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
    private static readonly TypeConverter Converter = TypeDescriptor.GetConverter(ParsedType);
    private static readonly bool CanReadText = Converter.CanConvertFrom(typeof(string));
    private static readonly bool CanWriteText = Converter.CanConvertTo(typeof(string));
    private static readonly bool AllowsNull = !typeof(T).IsValueType || Nullable.GetUnderlyingType(typeof(T)) != null;
    private static readonly string TypeName = SettingsManager.SplitPascalCase(ParsedType.Name);
    private static readonly InterfaceMapping? ParsableMap = ParsedType.GetInterfaces().FirstOrDefault(contract =>
        contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IParsable<>)
        && contract.GetGenericArguments()[0] == ParsedType) is { } contract ? ParsedType.GetInterfaceMap(contract) : null;
    private static readonly MethodInfo? ParseMethod = ParsableMap is { } map
        ? map.TargetMethods[Array.FindIndex(map.InterfaceMethods, method => method.Name == "Parse")] : null;
    private readonly string? _displayName;
    private readonly string? _valueExample;
    private readonly string? _description;

    public Setting(T defaultValue, string? description = null, string? displayName = null, string? valueExample = null, bool isOptional = true)
    {
        Value = defaultValue;
        DefaultValue = defaultValue;
        _description = description;
        _displayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName;
        _valueExample = valueExample;
        IsOptional = isOptional;
    }

    public string Key { get; private set; } = string.Empty;
    public string KeyHumanReadable { get; private set; } = string.Empty;
    public string DisplayName => _displayName ?? KeyHumanReadable;
    public string Description
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_description)) return _description;
            bool turkish = SettingsManagerSettings.IsTurkish;
            string? defaultText = DefaultValue?.ToString();
            string defaultDescription = defaultText == null ? (turkish ? "belirtilmemiş" : "not set")
                : defaultText.Length == 0 ? (turkish ? "boş metin" : "empty text")
                : DefaultValue is string ? $"\"{defaultText}\"" : defaultText;
            string description = string.Format(CultureInfo.CurrentCulture, turkish ? SettingsManagerSettings.DescriptionFormatTurkish : SettingsManagerSettings.DescriptionFormatEnglish, DisplayName, TypeName, defaultDescription);
            if (!string.IsNullOrWhiteSpace(ValueExample) && ValueExample != defaultText) description += string.Format(CultureInfo.CurrentCulture, turkish ? SettingsManagerSettings.ExampleFormatTurkish : SettingsManagerSettings.ExampleFormatEnglish, ValueExample);
            if (IsOptional && AllowsNull) description += turkish ? SettingsManagerSettings.OptionalDescriptionTurkish : SettingsManagerSettings.OptionalDescriptionEnglish;
            return description;
        }
    }
    public string? ValueExample => !string.IsNullOrWhiteSpace(_valueExample) ? _valueExample : DefaultValue?.ToString();
    public bool IsOptional { get; }
    public Type ValueType => typeof(T);
    public T Value;
    public readonly T DefaultValue;
    public bool IsDefault => EqualityComparer<T>.Default.Equals(Value, DefaultValue);

    object? ISetting.Value { get => Value; set => Value = (T)value!; }
    object? ISetting.DefaultValue => DefaultValue;

    void ISettingSetup.InitializeKey(string key)
    {
        if (!string.IsNullOrEmpty(Key))
            throw new InvalidOperationException($"Key is already initialized to '{Key}'.");
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        Key = key;
        KeyHumanReadable = SettingsManager.SplitPascalCase(key);
    }

    public bool TrySetFromText(string text)
    {
        if (!TryParse(text, encoded: false, out T parsed)) return false;
        Value = parsed;
        return true;
    }

    public void LoadFromStr(string value)
    {
        if (TrySetFromText(value)) return;
        ResetToDefault();
        Log($"Setting '{Key}' failed to parse value '{value}' as {typeof(T).Name}; reset to default '{DefaultValue}'.", LogLevel.Warning, isRun: IsLogEnabled);
        throw new FormatException($"Invalid {typeof(T).Name} for '{Key}': '{value}'. Using the default.");
    }

    public void ResetToDefault() => Value = DefaultValue;

    bool ISettingSetup.TryLoadSerialized(string text)
    {
        if (!TryParse(text, encoded: true, out T parsed)) return false;
        Value = parsed;
        return true;
    }

    private bool TryParse(string text, bool encoded, out T parsed)
    {
        parsed = default!;
        Type type = ParsedType;
        if (!IsOptional && string.IsNullOrWhiteSpace(text)) return false;

        try
        {
            object? value;
            if (type == typeof(string))
            {
                value = encoded && text == "null" ? null
                    : encoded && text.StartsWith('"') ? JsonSerializer.Deserialize<string>(text) : text;
                if (!IsOptional && string.IsNullOrWhiteSpace((string?)value)) return false;
            }
            else if (text == "null" || string.IsNullOrWhiteSpace(text))
            {
                if (!IsOptional || !AllowsNull) return false;
                value = null;
            }
            else
            {
                if (type == typeof(bool) && Int128.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out Int128 number)) text = (number != 0).ToString();
                if (type == typeof(int) && !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double dVal)) text = ((int)Math.Round(dVal)).ToString(CultureInfo.InvariantCulture);
                if (type.IsEnum) text = Regex.Replace(text, @"\s+", string.Empty);
                value = type == typeof(DateTime) ? DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                    : CanReadText ? Converter.ConvertFromInvariantString(text)
                    : ParseMethod != null ? ParseMethod.Invoke(null, [text, CultureInfo.InvariantCulture])
                    : throw new NotSupportedException($"Type {type.Name} needs a TypeConverter or IParsable implementation.");
            }

            parsed = (T)value!;
            return true;
        }
        catch
        {
            return false;
        }
    }

    string ISettingSetup.Serialize()
    {
        if (Value is null) return "null";
        if (Value is string text)
        {
            return text == "null" || text.StartsWith('"') || text != text.Trim()
                || text.Contains('\r') || text.Contains('\n')
                ? JsonSerializer.Serialize(text) : text;
        }
        if (Value is DateTime dateTime) return dateTime.ToString("O", CultureInfo.InvariantCulture);
        if (Value is DateTimeOffset offset) return offset.ToString("O", CultureInfo.InvariantCulture);
        return CanWriteText ? Converter.ConvertToInvariantString(Value) ?? string.Empty
            : Value is IFormattable formatted ? formatted.ToString(null, CultureInfo.InvariantCulture) : Value.ToString() ?? string.Empty;
    }

    public static implicit operator T(Setting<T> setting) => setting.Value;
}

public static class SettingsManager
{
    const bool IsLogEnabled = true;

    public static string ConfigPath => Path.Combine(SettingsManagerSettings.ThisExeFolder, SettingsManagerSettings.ConfigFileName);
    public static event Action? SettingsSaved;

    private static readonly object FileLock = new();
    private static readonly Dictionary<string, ISettingSetup> iSettingSetups = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, ISetting> iSettings = new(StringComparer.Ordinal);

    static SettingsManager()
    {
        foreach (FieldInfo field in typeof(Settings).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is not ISettingSetup setup) continue;
            setup.InitializeKey(field.Name);
            iSettingSetups.Add(field.Name, setup);
            if (setup is ISetting setting) iSettings.Add(field.Name, setting);
        }
    }

    public static ISetting[] GetAllSettings() => [.. iSettings.Values];

    public static void LoadSettings(string? filePath = null, bool isTurkish = false)
    {
        lock (FileLock)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            SettingsManagerSettings.IsTurkish = isTurkish;
            string path = Path.GetFullPath(filePath ?? ConfigPath);
            bool fileExisted = false;
            int loadedCount = 0;
            int unknownKeyCount = 0;
            List<string> errors = [];

            try
            {
                Log($"SettingsManager.LoadSettings starting; path={path}; isTurkish={isTurkish}", isRun: IsLogEnabled);
                fileExisted = File.Exists(path);
                if (!fileExisted)
                {
                    Log($"Settings file not found; writing baseline defaults; path={path}", isRun: IsLogEnabled);
                    SaveSettings(path);
                    return;
                }

                string[] lines = File.ReadAllLines(path);
                foreach (ISetting setting in iSettings.Values) setting.ResetToDefault();

                foreach (string line in lines)
                {
                    if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith(SettingsManagerSettings.CommentPrefix, StringComparison.Ordinal)) continue;
                    int separator = line.IndexOf(SettingsManagerSettings.KeyValueSeparator, StringComparison.Ordinal);
                    if (separator < 0)
                    {
                        errors.Add($"Invalid settings line: '{line}'.");
                        continue;
                    }
                    string key = line[..separator].Trim();
                    if (!iSettings.TryGetValue(key, out ISetting? setting))
                    {
                        unknownKeyCount++;
                        continue;
                    }
                    string text = line[(separator + SettingsManagerSettings.KeyValueSeparator.Length)..].Trim();
                    if (iSettingSetups[key].TryLoadSerialized(text))
                    {
                        loadedCount++;
                        continue;
                    }
                    setting.ResetToDefault();
                    errors.Add($"Invalid {setting.ValueType.Name} for '{key}': '{text}'. Using the default.");
                }

                if (errors.Count > 0)
                {
                    string[] formattedErrors = errors.Select(static err => $"settingsLoadError={err}\n").ToArray();
                    Log(formattedErrors, LogLevel.Warning, isRun: IsLogEnabled);
                    throw new FormatException(string.Join(Environment.NewLine, errors));
                }
            }
            finally
            {
                stopwatch.Stop();
                Log($"SettingsManager.LoadSettings finished; path={path}; fileExisted={fileExisted}; loadedCount={loadedCount}; unknownKeyCount={unknownKeyCount}; errorCount={errors.Count}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
            }
        }
    }

    public static void SaveSettings(string? filePath = null)
    {
        string path = Path.GetFullPath(filePath ?? ConfigPath);
        bool written = false;
        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            lock (FileLock)
            {
                Log($"SettingsManager.SaveSettings starting; path={path}; settingCount={iSettingSetups.Count}", isRun: IsLogEnabled);
                var content = new StringBuilder($"{SettingsManagerSettings.CommentPrefix} {SettingsManagerSettings.AppTitle} Configuration{Environment.NewLine}");
                foreach (ISettingSetup setting in iSettingSetups.Values) content.AppendLine($"{setting.Key} {SettingsManagerSettings.KeyValueSeparator} {setting.Serialize()}");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(tempPath, content.ToString(), new UTF8Encoding(false));
                    File.Move(tempPath, path, overwrite: true);
                    written = true;
                }
                finally
                {
                    try
                    {
                        if (File.Exists(tempPath)) File.Delete(tempPath);
                    }
                    catch (Exception cleanupEx)
                    {
                        Log($"Temporary settings file cleanup failed; tempPath={tempPath}; error={cleanupEx}", LogLevel.Warning, isRun: IsLogEnabled);
                    }
                }
            }
        }
        finally
        {
            stopwatch.Stop();
            Log($"SettingsManager.SaveSettings finished; path={path}; written={written}; settingCount={iSettingSetups.Count}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }

        SettingsSaved?.Invoke();
        Events.MainEvents.NotifySettingsChanged();
    }

    public static bool Apply(ISetting setting, string value)
    {
        bool applied = setting.TrySetFromText(value);
        Log($"SettingsManager.Apply {(applied ? "succeeded" : "rejected invalid input")}; key={setting.Key}; type={setting.ValueType.Name}", isRun: IsLogEnabled);
        return applied;
    }

    public static void ResetAllToDefaults()
    {
        Log($"SettingsManager.ResetAllToDefaults resetting {iSettings.Count} settings to default values.", isRun: IsLogEnabled);
        foreach (ISetting setting in iSettings.Values) setting.ResetToDefault();
    }

    internal static string SplitPascalCase(string text) => Regex.Replace(text, "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ");
}
