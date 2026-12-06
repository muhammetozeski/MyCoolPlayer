using System.Text.Json;

namespace MyCoolPlayer.MainProject.Services.Audio;

public sealed record CustomEqPreset(string Name, float[] Gains, float PreampDb, float StereoWidth);

/// <summary>Zero-allocation 10-band stereo biquad peaking equalizer DSP running inline in the master audio pipe.</summary>
public sealed class EqualizerDsp
{
    const bool IsLogEnabled = true;
    public static readonly float[] BandFrequencies = [32f, 64f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f];
    public static readonly string[] BandLabels = ["32", "64", "125", "250", "500", "1K", "2K", "4K", "8K", "16K"];

    public static readonly Dictionary<string, float[]> Presets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Flat"] = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
        ["Bass Boost"] = [6, 5, 3.5f, 1.5f, 0, 0, 0, 0.5f, 1, 1],
        ["Keygen Crisp"] = [2.5f, 2, 0, -1, 0, 1.5f, 3, 4, 4.5f, 3],
        ["Studio"] = [1.5f, 1, 0.5f, 0, -0.5f, 0, 1, 1.5f, 2, 1.5f],
        ["Vocal"] = [-2, -1.5f, 0, 2, 3.5f, 3.5f, 2, 0.5f, 0, -1],
        ["Electronic"] = [5, 4, 1.5f, -1, -1.5f, 0.5f, 2, 3.5f, 4, 3.5f]
    };

    readonly float[] _gainsDb = new float[10];
    readonly Biquad[] _left = new Biquad[10];
    readonly Biquad[] _right = new Biquad[10];
    readonly List<CustomEqPreset> _customPresets = [];
    readonly int _sampleRate;

    static string CustomPresetsFilePath => Path.Combine(AppPaths.UserData, "EqPresets.json");

    bool _enabled;
    bool _bypassed;
    float _preampDb;
    float _balance;
    float _stereoWidth = 1.0f;
    int _suppressNotifications;

    /// <summary>Raised whenever equalizer bands, preset, preamp, balance, stereo width, or bypass state mutates.</summary>
    public event Action? Changed;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            NotifyChanged();
        }
    }

    /// <summary>Instant A/B bypass without losing band gains, preamp, or stereo width.</summary>
    public bool Bypassed
    {
        get => _bypassed;
        set
        {
            if (_bypassed == value) return;
            _bypassed = value;
            NotifyChanged();
        }
    }

    public string ActivePreset { get; private set; } = "Flat";

    public float PreampDb
    {
        get => _preampDb;
        set
        {
            float clamped = float.IsFinite(value) ? Math.Clamp(value, -6f, 6f) : 0f;
            if (MathF.Abs(_preampDb - clamped) < 0.001f) return;
            _preampDb = clamped;
            NotifyChanged();
        }
    }

    public float Balance
    {
        get => _balance;
        set
        {
            float clamped = float.IsFinite(value) ? Math.Clamp(value, -1f, 1f) : 0f;
            if (MathF.Abs(_balance - clamped) < 0.001f) return;
            _balance = clamped;
            NotifyChanged();
        }
    }

    public float StereoWidth
    {
        get => _stereoWidth;
        set
        {
            float clamped = float.IsFinite(value) ? Math.Clamp(value, 0f, 1.5f) : 1.0f;
            if (MathF.Abs(_stereoWidth - clamped) < 0.001f) return;
            _stereoWidth = clamped;
            NotifyChanged();
        }
    }

    public IReadOnlyList<CustomEqPreset> CustomPresets => _customPresets;

    public EqualizerDsp(int sampleRate = AppConstants.MasterSampleRate)
    {
        _sampleRate = sampleRate;
        for (int i = 0; i < 10; i++)
        {
            _left[i] = new Biquad();
            _right[i] = new Biquad();
            UpdateBand(i, 0f);
        }
    }

    public float GetGain(int band) => band >= 0 && band < 10 ? _gainsDb[band] : 0f;

    public void SetGain(int band, float db)
    {
        if (band < 0 || band >= 10) return;
        db = Math.Clamp(db, -12f, 12f);
        _gainsDb[band] = db;
        ActivePreset = "Custom";
        UpdateBand(band, db);
        NotifyChanged();
    }

    public void ApplyPreset(string presetName)
    {
        if (Presets.TryGetValue(presetName, out float[]? vals))
        {
            ActivePreset = presetName;
            for (int i = 0; i < 10; i++)
            {
                _gainsDb[i] = vals[i];
                UpdateBand(i, vals[i]);
            }
            NotifyChanged();
            return;
        }
        var custom = _customPresets.FirstOrDefault(p => string.Equals(p.Name, presetName, StringComparison.OrdinalIgnoreCase));
        if (custom is not null && custom.Gains.Length == 10)
        {
            _suppressNotifications++;
            try
            {
                ActivePreset = custom.Name;
                for (int i = 0; i < 10; i++)
                {
                    _gainsDb[i] = Math.Clamp(custom.Gains[i], -12f, 12f);
                    UpdateBand(i, _gainsDb[i]);
                }
                PreampDb = Math.Clamp(custom.PreampDb, -6f, 6f);
                StereoWidth = Math.Clamp(custom.StereoWidth, 0f, 1.5f);
            }
            finally { _suppressNotifications--; }
            NotifyChanged();
        }
    }

    /// <summary>Cycles through built-in and saved custom EQ presets live, enabling EQ and clearing A/B bypass.</summary>
    public string CyclePreset(int step = 1)
    {
        List<string> names = [.. Presets.Keys];
        foreach (var custom in _customPresets)
        {
            if (!names.Contains(custom.Name, StringComparer.OrdinalIgnoreCase))
                names.Add(custom.Name);
        }
        if (names.Count == 0) return ActivePreset;
        int cur = names.FindIndex(n => string.Equals(n, ActivePreset, StringComparison.OrdinalIgnoreCase));
        int nextIdx = cur < 0
            ? (step >= 0 ? 0 : names.Count - 1)
            : (cur + step % names.Count + names.Count) % names.Count;
        string target = names[nextIdx];
        ApplyPreset(target);
        Enabled = true;
        Bypassed = false;
        SaveToSettings();
        return target;
    }

    public bool SaveCustomPreset(string name)
    {
        string clean = (name ?? string.Empty).Trim();
        if (clean.Length == 0 || Presets.ContainsKey(clean)) return false;
        if (clean.Length > 28) clean = clean[..28];
        var snap = new CustomEqPreset(clean, [.. _gainsDb], Math.Clamp(PreampDb, -6f, 6f), Math.Clamp(StereoWidth, 0f, 1.5f));
        int idx = _customPresets.FindIndex(p => string.Equals(p.Name, clean, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) _customPresets[idx] = snap;
        else _customPresets.Add(snap);
        ActivePreset = clean;
        PersistCustomPresets();
        SaveToSettings();
        return true;
    }

    /// <summary>Scales all 10 EQ band gains proportionally (e.g. 0.5x soften, 1.25x emphasize) in 0.5 dB steps.</summary>
    public void ScaleAllGains(float factor)
    {
        for (int i = 0; i < 10; i++)
        {
            float scaled = MathF.Round(Math.Clamp(_gainsDb[i] * factor, -12f, 12f) * 2f) / 2f;
            _gainsDb[i] = scaled;
            UpdateBand(i, scaled);
        }
        ActivePreset = "Custom";
        SaveToSettings();
    }

    /// <summary>Shifts all 10 EQ band gains together by <paramref name="deltaDb"/> while preserving curve shape.</summary>
    public void ShiftAllGains(float deltaDb)
    {
        for (int i = 0; i < 10; i++)
        {
            float shifted = MathF.Round(Math.Clamp(_gainsDb[i] + deltaDb, -12f, 12f) * 2f) / 2f;
            _gainsDb[i] = shifted;
            UpdateBand(i, shifted);
        }
        ActivePreset = "Custom";
        SaveToSettings();
    }

    /// <summary>Inverts all 10 EQ band gains (+dB ↔ -dB) for quick corrective/reference comparison.</summary>
    public void InvertCurve()
    {
        for (int i = 0; i < 10; i++)
        {
            float inv = Math.Clamp(-_gainsDb[i], -12f, 12f);
            _gainsDb[i] = inv;
            UpdateBand(i, inv);
        }
        ActivePreset = "Custom";
        SaveToSettings();
    }

    /// <summary>Sets PreampDb negatively to compensate the highest positive EQ band and prevent digital clipping.</summary>
    public float ApplyAutoHeadroom()
    {
        float maxPos = 0f;
        for (int i = 0; i < 10; i++)
            if (_gainsDb[i] > maxPos) maxPos = _gainsDb[i];
        float target = MathF.Round(-Math.Clamp(maxPos, 0f, 6f) * 2f) / 2f;
        PreampDb = target;
        SaveToSettings();
        return target;
    }

    /// <summary>Serializes all 10 bands, Preamp, Balance and StereoWidth into a shareable single-line string.</summary>
    public string ExportToString()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string bands = string.Join(',', _gainsDb.Select(g => g.ToString("0.#", inv)));
        return $"MCP-EQ:{bands}|P:{PreampDb.ToString("0.#", inv)}|B:{Balance.ToString("0.##", inv)}|W:{StereoWidth.ToString("0.##", inv)}";
    }

    /// <summary>Imports a shareable MCP-EQ:... string from clipboard and applies it live.</summary>
    public bool TryImportFromString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string s = raw.Trim();
        if (!s.StartsWith("MCP-EQ:", StringComparison.OrdinalIgnoreCase)) return false;
        string[] parts = s[7..].Split('|', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        string[] bandStrs = parts[0].Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (bandStrs.Length != 10) return false;

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        float[] parsed = new float[10];
        for (int i = 0; i < 10; i++)
        {
            if (!float.TryParse(bandStrs[i].Trim(), System.Globalization.NumberStyles.Float, inv, out float db))
                return false;
            parsed[i] = Math.Clamp(db, -12f, 12f);
        }

        for (int i = 0; i < 10; i++)
        {
            _gainsDb[i] = parsed[i];
            UpdateBand(i, parsed[i]);
        }

        for (int k = 1; k < parts.Length; k++)
        {
            string p = parts[k].Trim();
            if (p.StartsWith("P:", StringComparison.OrdinalIgnoreCase) && float.TryParse(p[2..], System.Globalization.NumberStyles.Float, inv, out float pre))
                PreampDb = Math.Clamp(pre, -6f, 6f);
            else if (p.StartsWith("B:", StringComparison.OrdinalIgnoreCase) && float.TryParse(p[2..], System.Globalization.NumberStyles.Float, inv, out float bal))
                Balance = Math.Clamp(bal, -1f, 1f);
            else if (p.StartsWith("W:", StringComparison.OrdinalIgnoreCase) && float.TryParse(p[2..], System.Globalization.NumberStyles.Float, inv, out float wid))
                StereoWidth = Math.Clamp(wid, 0f, 1.5f);
        }

        Enabled = true;
        Bypassed = false;
        ActivePreset = "Custom";
        SaveToSettings();
        return true;
    }

    public bool DeleteCustomPreset(string name)
    {
        int removed = _customPresets.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (removed == 0) return false;
        if (string.Equals(ActivePreset, name, StringComparison.OrdinalIgnoreCase))
            ActivePreset = "Custom";
        PersistCustomPresets();
        SaveToSettings();
        return true;
    }

    void LoadCustomPresets()
    {
        _customPresets.Clear();
        try
        {
            if (!File.Exists(CustomPresetsFilePath)) return;
            string json = File.ReadAllText(CustomPresetsFilePath);
            var list = JsonSerializer.Deserialize<List<CustomEqPreset>>(json);
            if (list is null) return;
            foreach (var p in list)
            {
                if (!string.IsNullOrWhiteSpace(p.Name) && p.Gains is { Length: 10 })
                    _customPresets.Add(p);
            }
        }
        catch (Exception ex)
        {
            Log($"EQ özel ön ayarları okunamadı: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    void PersistCustomPresets()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.UserData);
            string json = JsonSerializer.Serialize(_customPresets, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(CustomPresetsFilePath, json);
        }
        catch (Exception ex)
        {
            Log($"EQ özel ön ayarları kaydedilemedi: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    public string SerializeGains() =>
        string.Join(',', _gainsDb.Select(g => g.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));

    public void SaveToSettings()
    {
        Settings.EqEnabled.Value = Enabled;
        Settings.EqPresetName.Value = ActivePreset;
        Settings.EqBandGains.Value = SerializeGains();
        Settings.EqPreampDb.Value = Math.Clamp(PreampDb, -6f, 6f);
        Settings.StereoBalance.Value = Math.Clamp(Balance, -1f, 1f);
        Settings.StereoWidth.Value = Math.Clamp(StereoWidth, 0f, 1.5f);
        ApplicationServices.SaveSettings();
        NotifyChanged();
    }

    void NotifyChanged()
    {
        if (_suppressNotifications > 0) return;
        try { Changed?.Invoke(); }
        catch (Exception ex) { Log($"EqualizerDsp.Changed handler failed: {ex.Message}", isRun: IsLogEnabled); }
        Events.MainEvents.NotifyEqualizerChanged();
    }

    readonly object _dspLock = new();

    public void LoadFromSettings(bool enabled, string presetName, string csvGains, float preampDb = 0f, float balance = 0f, float stereoWidth = 1.0f)
    {
        _suppressNotifications++;
        try
        {
            LoadCustomPresets();
            Enabled = enabled;
            if (!string.IsNullOrWhiteSpace(presetName))
                ApplyPreset(presetName);

            PreampDb = float.IsFinite(preampDb) ? Math.Clamp(preampDb, -6f, 6f) : 0f;
            Balance = float.IsFinite(balance) ? Math.Clamp(balance, -1f, 1f) : 0f;
            StereoWidth = float.IsFinite(stereoWidth) ? Math.Clamp(stereoWidth, 0f, 1.5f) : 1.0f;

            if (!string.IsNullOrWhiteSpace(csvGains))
            {
                string[] parts = csvGains.Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length == 10)
                {
                    bool parsedAny = false;
                    for (int i = 0; i < 10; i++)
                    {
                        if (float.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float db) && float.IsFinite(db))
                        {
                            _gainsDb[i] = Math.Clamp(db, -12f, 12f);
                            UpdateBand(i, _gainsDb[i]);
                            parsedAny = true;
                        }
                    }
                    if (parsedAny && !string.IsNullOrWhiteSpace(presetName))
                        ActivePreset = presetName;
                }
            }
        }
        finally { _suppressNotifications--; }
        NotifyChanged();
    }

    /// <summary>Processes interleaved stereo float samples in place with zero allocations.</summary>
    public void ProcessInterleaved(float[] buffer, int offset, int count)
    {
        if (Bypassed) return;
        float preampDb = float.IsFinite(PreampDb) ? Math.Clamp(PreampDb, -6f, 6f) : 0f;
        float bal = float.IsFinite(Balance) ? Math.Clamp(Balance, -1f, 1f) : 0f;
        float width = float.IsFinite(StereoWidth) ? Math.Clamp(StereoWidth, 0f, 1.5f) : 1.0f;
        bool hasPreamp = MathF.Abs(preampDb) >= 0.05f;
        bool hasBalance = MathF.Abs(bal) >= 0.01f;
        bool hasWidth = MathF.Abs(width - 1.0f) >= 0.02f;
        if (!Enabled && !hasPreamp && !hasBalance && !hasWidth) return;

        float preampLinear = hasPreamp ? MathF.Pow(10f, preampDb / 20f) : 1f;
        float leftGain = preampLinear * (bal > 0f ? 1f - bal : 1f);
        float rightGain = preampLinear * (bal < 0f ? 1f + bal : 1f);

        lock (_dspLock)
        {
            for (int i = 0; i < count - 1; i += 2)
            {
                float l = buffer[offset + i];
                float r = buffer[offset + i + 1];
                if (Enabled)
                {
                    for (int b = 0; b < 10; b++)
                    {
                        if (MathF.Abs(_gainsDb[b]) < 0.05f) continue;
                        l = _left[b].Process(l);
                        r = _right[b].Process(r);
                    }
                }
                if (hasWidth)
                {
                    float mid = (l + r) * 0.5f;
                    float side = (l - r) * 0.5f * width;
                    l = mid + side;
                    r = mid - side;
                }
                l *= leftGain;
                r *= rightGain;
                buffer[offset + i] = float.IsFinite(l) ? Math.Clamp(l, -1.5f, 1.5f) : 0f;
                buffer[offset + i + 1] = float.IsFinite(r) ? Math.Clamp(r, -1.5f, 1.5f) : 0f;
            }
        }
    }

    void UpdateBand(int band, float gainDb)
    {
        if (!float.IsFinite(gainDb)) gainDb = 0f;
        float freq = BandFrequencies[band];
        float a = MathF.Pow(10f, gainDb / 40f);
        float w0 = 2f * MathF.PI * freq / _sampleRate;
        float cosW0 = MathF.Cos(w0);
        float sinW0 = MathF.Sin(w0);
        const float q = 1.41f;
        float alpha = sinW0 / (2f * q);

        float b0 = 1f + alpha * a;
        float b1 = -2f * cosW0;
        float b2 = 1f - alpha * a;
        float a0 = 1f + alpha / a;
        float a1 = -2f * cosW0;
        float a2 = 1f - alpha / a;

        lock (_dspLock)
        {
            _left[band].SetCoeffs(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
            _right[band].SetCoeffs(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
            if (MathF.Abs(gainDb) < 0.05f)
            {
                _left[band].Reset();
                _right[band].Reset();
            }
        }
    }

    sealed class Biquad
    {
        float _b0 = 1f, _b1, _b2, _a1, _a2;
        float _z1, _z2;

        public void SetCoeffs(float b0, float b1, float b2, float a1, float a2)
        {
            _b0 = b0; _b1 = b1; _b2 = b2; _a1 = a1; _a2 = a2;
        }

        public void Reset()
        {
            _z1 = 0f;
            _z2 = 0f;
        }

        public float Process(float x)
        {
            if (!float.IsFinite(x)) { Reset(); return 0f; }
            float y = _b0 * x + _z1;
            _z1 = _b1 * x - _a1 * y + _z2;
            _z2 = _b2 * x - _a2 * y;
            if (!float.IsFinite(y) || !float.IsFinite(_z1) || !float.IsFinite(_z2))
            {
                Reset();
                return 0f;
            }
            return y;
        }
    }
}
