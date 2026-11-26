namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>Zero-allocation 10-band stereo biquad peaking equalizer DSP running inline in the master audio pipe.</summary>
public sealed class EqualizerDsp
{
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
    readonly int _sampleRate;

    public bool Enabled { get; set; }
    public string ActivePreset { get; private set; } = "Flat";
    public float PreampDb { get; set; }
    public float Balance { get; set; } // -1.0 (Full Left) .. 0.0 (Center) .. +1.0 (Full Right)
    public float StereoWidth { get; set; } = 1.0f; // 0.0=Mono, 0.5=Amiga Crossfeed, 1.0=Normal, 1.4=Wide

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
    }

    public void ApplyPreset(string presetName)
    {
        if (!Presets.TryGetValue(presetName, out float[]? vals)) return;
        ActivePreset = presetName;
        for (int i = 0; i < 10; i++)
        {
            _gainsDb[i] = vals[i];
            UpdateBand(i, vals[i]);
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
    }

    public void LoadFromSettings(bool enabled, string presetName, string csvGains, float preampDb = 0f, float balance = 0f, float stereoWidth = 1.0f)
    {
        Enabled = enabled;
        PreampDb = Math.Clamp(preampDb, -6f, 6f);
        Balance = Math.Clamp(balance, -1f, 1f);
        StereoWidth = Math.Clamp(stereoWidth, 0f, 1.5f);
        if (!string.IsNullOrWhiteSpace(presetName) && Presets.ContainsKey(presetName))
            ApplyPreset(presetName);

        if (!string.IsNullOrWhiteSpace(csvGains))
        {
            string[] parts = csvGains.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length == 10)
            {
                bool parsedAny = false;
                for (int i = 0; i < 10; i++)
                {
                    if (float.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float db))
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

    /// <summary>Processes interleaved stereo float samples in place with zero allocations.</summary>
    public void ProcessInterleaved(float[] buffer, int offset, int count)
    {
        bool hasPreamp = MathF.Abs(PreampDb) >= 0.05f;
        bool hasBalance = MathF.Abs(Balance) >= 0.01f;
        bool hasWidth = MathF.Abs(StereoWidth - 1.0f) >= 0.02f;
        if (!Enabled && !hasPreamp && !hasBalance && !hasWidth) return;

        float preampLinear = hasPreamp ? MathF.Pow(10f, Math.Clamp(PreampDb, -6f, 6f) / 20f) : 1f;
        float bal = Math.Clamp(Balance, -1f, 1f);
        float leftGain = preampLinear * (bal > 0f ? 1f - bal : 1f);
        float rightGain = preampLinear * (bal < 0f ? 1f + bal : 1f);
        float width = Math.Clamp(StereoWidth, 0f, 1.5f);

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
            buffer[offset + i] = Math.Clamp(l, -1.5f, 1.5f);
            buffer[offset + i + 1] = Math.Clamp(r, -1.5f, 1.5f);
        }
    }

    void UpdateBand(int band, float gainDb)
    {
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

        _left[band].SetCoeffs(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
        _right[band].SetCoeffs(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
    }

    sealed class Biquad
    {
        float _b0 = 1f, _b1, _b2, _a1, _a2;
        float _z1, _z2;

        public void SetCoeffs(float b0, float b1, float b2, float a1, float a2)
        {
            _b0 = b0; _b1 = b1; _b2 = b2; _a1 = a1; _a2 = a2;
        }

        public float Process(float x)
        {
            float y = _b0 * x + _z1;
            _z1 = _b1 * x - _a1 * y + _z2;
            _z2 = _b2 * x - _a2 * y;
            return y;
        }
    }
}
