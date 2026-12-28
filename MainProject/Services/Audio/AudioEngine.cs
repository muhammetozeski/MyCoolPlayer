using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.Services.Audio.Decoders;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Layout;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>Repeat modes for queue playback.</summary>
public enum RepeatMode
{
    Off = 0,
    All = 1,
    One = 2
}

/// <summary>
/// Persistent low-latency master audio engine.
/// Keeps one continuous WASAPI (or WaveOut fallback) device alive so switching tracks is instantaneous.
/// Guarantees at most one end-of-stream notification per active stream so skip storms cannot occur.
/// </summary>
public static partial class AudioEngine
{
    const bool IsLogEnabled = true;
    const int AudclntEDeviceInvalidated = unchecked((int)0x88890004);
    const int AudclntEDeviceInUse = unchecked((int)0x8889000A);
    const int AudclntECpuUsageExceeded = unchecked((int)0x88890017);
    const int AudclntEResourcesInvalidated = unchecked((int)0x88890026);

    static readonly object DeviceLock = new();
    static readonly SemaphoreSlim DeviceInitGate = new(1, 1);
    static readonly object HistoryLock = new();
    static readonly MasterMixerPipe MasterPipe = new();
    static IWavePlayer? _outputDevice;
    static IAudioTrackStream? _activeStream;
    static CancellationTokenSource? _loadCts;
    static CancellationTokenSource? _deviceRecoveryCts;
    static long _loadGeneration;
    static int _shuttingDown;
    static int _deviceRecoveryInFlight;

    public sealed record PlaybackHistoryEntry(TrackItem Track, DateTimeOffset PlayedAt);

    static List<TrackItem> _queue = [];
    static int _queueIndex = -1;
    static readonly List<TrackItem> _upNext = [];
    static readonly List<TrackItem> _history = [];
    static readonly List<PlaybackHistoryEntry> _historyEntries = [];
    static DateTimeOffset? _sleepDeadlineUtc;
    static bool _stopAfterCurrentTrack;
    static float? _preDimVolume;

    public static bool IsDimmed => _preDimVolume.HasValue;

    /// <summary>Studio monitor DIM toggle: drops output to ~25% without muting, then restores exact prior volume.</summary>
    public static bool ToggleDim()
    {
        if (_preDimVolume is { } saved)
        {
            _preDimVolume = null;
            float restored = Math.Clamp(saved, 0.05f, 1.5f);
            MasterPipe.Volume = restored;
            Settings.Volume.Value = restored;
            NotifyStateChanged();
            return false;
        }

        float current = MasterPipe.Volume;
        _preDimVolume = current > 0.01f ? current : 0.85f;
        float dimmed = Math.Clamp(current * 0.25f, 0.05f, 0.28f);
        MasterPipe.IsMuted = false;
        Settings.IsMuted.Value = false;
        MasterPipe.Volume = dimmed;
        Settings.Volume.Value = dimmed;
        NotifyStateChanged();
        return true;
    }

    public static SpectrumAnalyzer Spectrum { get; } = new();
    public static EqualizerDsp Equalizer { get; } = new();
    public static TimeSpan? LoopA { get; private set; }
    public static TimeSpan? LoopB { get; private set; }
    public static IReadOnlyList<TrackItem> History => _history;
    public static IReadOnlyList<PlaybackHistoryEntry> HistoryEntries => _historyEntries;
    public static IReadOnlyList<TrackItem> UpNextQueue => _upNext;
    public static bool StopAfterCurrentTrack
    {
        get => _stopAfterCurrentTrack;
        set { _stopAfterCurrentTrack = value; NotifyStateChanged(); }
    }
    public static TimeSpan? SleepTimerRemaining =>
        _sleepDeadlineUtc is { } d ? (d > DateTimeOffset.UtcNow ? d - DateTimeOffset.UtcNow : TimeSpan.Zero) : null;
    public static float PlaybackSpeed
    {
        get => MasterPipe.PlaybackSpeed;
        set
        {
            float clamped = Math.Clamp(value, 0.5f, 2.0f);
            MasterPipe.PlaybackSpeed = clamped;
            Settings.PlaybackSpeed.Value = clamped;
            NotifyStateChanged();
        }
    }
    public static TrackItem? CurrentTrack { get; private set; }
    public static bool IsPlaying { get; private set; }
    public static bool IsLoading { get; private set; }
    public static string ActiveDecoderName { get; private set; } = string.Empty;
    public static string? ActiveComment { get; private set; }
    public static string? LastError { get; private set; }
    public static double LastLoadElapsedMs { get; private set; }
    public static float LastPcmRms => MasterPipe.LastRms;
    public static float LastPcmPeak => MasterPipe.LastPeak;
    public static float ActiveNormalizeGain => MasterPipe.ActiveNormalizeGain;
    public static long BadSampleCount => MasterPipe.BadSampleCount;

    public static float Volume
    {
        get => MasterPipe.Volume;
        set
        {
            _preDimVolume = null;
            float clamped = Math.Clamp(value, 0f, 1.5f);
            MasterPipe.Volume = clamped;
            Settings.Volume.Value = clamped;
            NotifyStateChanged();
        }
    }

    public static bool IsMuted
    {
        get => MasterPipe.IsMuted;
        set
        {
            MasterPipe.IsMuted = value;
            Settings.IsMuted.Value = value;
            NotifyStateChanged();
        }
    }

    public static bool Shuffle
    {
        get => Settings.Shuffle.Value;
        set
        {
            bool changed = Settings.Shuffle.Value != value;
            Settings.Shuffle.Value = value;
            if (value && changed && CurrentTrack is { } cur)
            {
                lock (ShuffleHistoryLock)
                    ResetShuffleSessionLocked(_activeQueuePlaylistId, cur);
            }
            NotifyStateChanged();
        }
    }

    public static RepeatMode Repeat
    {
        get => (RepeatMode)Math.Clamp(Settings.RepeatMode.Value, 0, 2);
        set
        {
            Settings.RepeatMode.Value = (int)value;
            NotifyStateChanged();
        }
    }

    public static TimeSpan Duration => _activeStream is { Duration.Ticks: > 0 } s
        ? s.Duration
        : (CurrentTrack is { DurationSeconds: > 0.05 } tr ? TimeSpan.FromSeconds(tr.DurationSeconds) : TimeSpan.Zero);
    public static TimeSpan Position => _activeStream is not null
        ? _activeStream.Position
        : (CurrentTrack is not null && string.Equals(CurrentTrack.FilePath, _restoredPausedPath, StringComparison.OrdinalIgnoreCase)
            ? _restoredPausedPosition
            : TimeSpan.Zero);
    public static bool CanSeek => _activeStream?.CanSeek ?? false;
    public static int SubsongCount => _activeStream?.SubsongCount ?? 1;
    public static int CurrentSubsong => _activeStream?.CurrentSubsong ?? 0;

    public static bool SelectSubsong(int index)
    {
        if (_activeStream is null || _activeStream.SubsongCount <= 1) return false;
        if (!_activeStream.SelectSubsong(index)) return false;
        if (_activeStream is ILoopPolicyStream loopStream)
            loopStream.ApplyLoopPolicy(BuildLoopPolicyFromSettings());
        ActiveComment = _activeStream.EmbeddedComment;
        LoopA = null;
        LoopB = null;
        NotifyStateChanged();
        return true;
    }

    public static bool StepSubsong(int delta)
    {
        int count = SubsongCount;
        if (count <= 1) return false;
        int next = ((CurrentSubsong + delta) % count + count) % count;
        return SelectSubsong(next);
    }

    public static bool ToggleTrackerChannelMute(int ch)
    {
        bool ok = _activeStream?.ToggleChannelMute(ch) ?? false;
        if (ok) { NotifyStateChanged(); Events.MainEvents.NotifyTrackerChannelsChanged(); }
        return ok;
    }

    public static bool SoloTrackerChannel(int ch)
    {
        bool ok = _activeStream?.SoloChannel(ch) ?? false;
        if (ok) { NotifyStateChanged(); Events.MainEvents.NotifyTrackerChannelsChanged(); }
        return ok;
    }

    public static bool InvertTrackerChannelMutes()
    {
        bool ok = _activeStream?.InvertChannelMutes() ?? false;
        if (ok) { NotifyStateChanged(); Events.MainEvents.NotifyTrackerChannelsChanged(); }
        return ok;
    }

    public static bool SetTrackerChannelMuteMask(Func<int, int, bool> shouldMute)
    {
        bool ok = _activeStream?.SetChannelMuteMask(shouldMute) ?? false;
        if (ok) { NotifyStateChanged(); Events.MainEvents.NotifyTrackerChannelsChanged(); }
        return ok;
    }

    public static void UnmuteAllTrackerChannels()
    {
        if (_activeStream is null) return;
        _activeStream.UnmuteAllChannels();
        NotifyStateChanged();
        Events.MainEvents.NotifyTrackerChannelsChanged();
    }
    public static bool StepTrackerOrder(int delta)
    {
        var snap = _activeStream?.GetTrackerSnapshot();
        if (snap is null || snap.TotalOrders <= 1) return false;
        return JumpTrackerOrder(snap.CurrentOrder + delta);
    }

    public static bool JumpTrackerOrder(int order)
    {
        var snap = _activeStream?.GetTrackerSnapshot();
        if (snap is null || snap.TotalOrders <= 1) return false;
        int target = Math.Clamp(order, 0, snap.TotalOrders - 1);
        bool ok = _activeStream?.SeekOrder(target) ?? false;
        if (ok) { MasterPipe.TriggerAntiPopFade(); NotifyStateChanged(); }
        return ok;
    }
    public static bool SetTrackerTempo(double factor)
    {
        bool ok = _activeStream?.SetTrackerTempoFactor(factor) ?? false;
        if (ok) NotifyStateChanged();
        return ok;
    }
    public static bool SetTrackerPitch(double factor)
    {
        bool ok = _activeStream?.SetTrackerPitchFactor(factor) ?? false;
        if (ok) NotifyStateChanged();
        return ok;
    }
    public static TrackerSnapshot? GetTrackerSnapshot() => _activeStream?.GetTrackerSnapshot();

    #region Capability Facade (Culture, Hardware, Chip Mixer, Telemetry, Rich Tracker, Loop Policy)

    /// <summary>Immutable snapshot of the active stream's smart loop policy state for UI binding.</summary>
    /// <param name="NaturallyLoops">True when the active track naturally repeats.</param>
    /// <param name="IntroDuration">Non-repeating intro length if declared by the format.</param>
    /// <param name="LoopDuration">Repeating loop cycle length if declared by the format.</param>
    /// <param name="EmbeddedFadeDuration">Format-embedded fade-out length if present.</param>
    /// <param name="CompletedLoops">Number of completed loop iterations.</param>
    /// <param name="IsFadingOut">True while executing the smart fade-out tail.</param>
    /// <param name="ActiveLoopPolicy">Active loop termination policy mode.</param>
    /// <param name="HasReachedPolicyEnd">True once the active loop policy reached end-of-stream.</param>
    /// <param name="LoopStatusBadge">Concise human-readable status badge.</param>
    public sealed record LoopPolicyStateSnapshot(
        bool NaturallyLoops,
        TimeSpan? IntroDuration,
        TimeSpan? LoopDuration,
        TimeSpan? EmbeddedFadeDuration,
        int CompletedLoops,
        bool IsFadingOut,
        LoopPolicyMode ActiveLoopPolicy,
        bool HasReachedPolicyEnd,
        string LoopStatusBadge);

    /// <summary>Returns rich cultural and technical metadata from the active decoder when supported.</summary>
    /// <returns>Current <see cref="RichCultureSnapshot"/> or null.</returns>
    public static RichCultureSnapshot? GetRichCultureMetadata() =>
        _activeStream is IRichCultureMetadata meta ? meta.GetCultureMetadata() : null;

    static readonly object HardwareOptionsLock = new();
    static Dictionary<string, string>? _savedHardwareOptions;

    /// <summary>Returns live hardware emulation options exposed by the active decoder.</summary>
    /// <returns>Ordered hardware option specifications, or an empty list if unsupported.</returns>
    public static IReadOnlyList<HardwareOptionSpec> GetHardwareOptions() =>
        _activeStream is IChipHardwareOptions hw ? hw.GetHardwareOptions() : [];

    /// <summary>Returns optional one-click era or acoustic hardware presets exposed by the active decoder.</summary>
    /// <returns>Ordered hardware preset specifications, or an empty list if unsupported.</returns>
    public static IReadOnlyList<HardwarePresetSpec> GetHardwarePresets() =>
        _activeStream is IChipHardwareOptions hw ? hw.GetHardwarePresets() : [];

    /// <summary>Applies a hardware emulation option value to the active decoder, persists preference if enabled, and refreshes engine state.</summary>
    /// <param name="optionId">Stable option identifier.</param>
    /// <param name="value">Invariant string value.</param>
    /// <returns>True when the option was applied.</returns>
    public static bool ApplyHardwareOption(string optionId, string value)
    {
        if (_activeStream is not IChipHardwareOptions hw) return false;
        bool ok = hw.ApplyHardwareOption(optionId, value);
        if (!ok) return false;

        string scopeKey = hw.HardwareScopeKey;
        if (!string.IsNullOrWhiteSpace(scopeKey))
        {
            IReadOnlyList<HardwareOptionSpec> specs = hw.GetHardwareOptions();
            HardwareOptionSpec? matched = null;
            for (int i = 0; i < specs.Count; i++)
            {
                if (string.Equals(specs[i].Id, optionId, StringComparison.Ordinal))
                {
                    matched = specs[i];
                    break;
                }
            }

            if (matched is { PersistPreference: true })
            {
                string canonical = string.IsNullOrEmpty(matched.CurrentValue) ? value : matched.CurrentValue;
                lock (HardwareOptionsLock)
                {
                    Dictionary<string, string> cache = EnsureHardwareOptionsLoadedLocked();
                    cache[$"{scopeKey}.{matched.Id}"] = canonical;
                    Settings.DecoderHardwareOptionsJson.Value = JsonSerializer.Serialize(cache);
                }
                ApplicationServices.SaveSettings();
            }
        }

        ActiveDecoderName = _activeStream.DecoderName;
        ActiveComment = _activeStream.EmbeddedComment;
        NotifyStateChanged();
        return true;
    }

    /// <summary>Atomically applies a multi-option era or acoustic hardware preset, persisting all persistable options and notifying once.</summary>
    /// <param name="presetId">Stable preset identifier from <see cref="HardwarePresetSpec.Id"/>.</param>
    /// <returns>True when the preset matched and updated at least one option.</returns>
    public static bool ApplyHardwarePreset(string presetId)
    {
        if (_activeStream is not IChipHardwareOptions hw || string.IsNullOrWhiteSpace(presetId))
            return false;

        IReadOnlyList<HardwarePresetSpec> presets = hw.GetHardwarePresets();
        HardwarePresetSpec? target = null;
        for (int i = 0; i < presets.Count; i++)
        {
            if (string.Equals(presets[i].Id, presetId, StringComparison.OrdinalIgnoreCase))
            {
                target = presets[i];
                break;
            }
        }
        if (target is null || target.Values.Count == 0) return false;

        bool anyApplied = false;
        foreach (KeyValuePair<string, string> kv in target.Values)
        {
            if (hw.ApplyHardwareOption(kv.Key, kv.Value))
                anyApplied = true;
        }
        if (!anyApplied) return false;

        string scopeKey = hw.HardwareScopeKey;
        if (!string.IsNullOrWhiteSpace(scopeKey))
        {
            IReadOnlyList<HardwareOptionSpec> updatedSpecs = hw.GetHardwareOptions();
            bool persistedAny = false;
            lock (HardwareOptionsLock)
            {
                Dictionary<string, string> cache = EnsureHardwareOptionsLoadedLocked();
                for (int i = 0; i < updatedSpecs.Count; i++)
                {
                    HardwareOptionSpec spec = updatedSpecs[i];
                    if (!spec.PersistPreference || !target.Values.ContainsKey(spec.Id))
                        continue;
                    cache[$"{scopeKey}.{spec.Id}"] = spec.CurrentValue;
                    persistedAny = true;
                }
                if (persistedAny)
                    Settings.DecoderHardwareOptionsJson.Value = JsonSerializer.Serialize(cache);
            }
            if (persistedAny)
                ApplicationServices.SaveSettings();
        }

        ActiveDecoderName = _activeStream.DecoderName;
        ActiveComment = _activeStream.EmbeddedComment;
        NotifyStateChanged();
        return true;
    }

    static void ApplySavedHardwareOptions(IAudioTrackStream stream)
    {
        if (stream is not IChipHardwareOptions hw) return;
        string scopeKey = hw.HardwareScopeKey;
        if (string.IsNullOrWhiteSpace(scopeKey)) return;

        IReadOnlyList<HardwareOptionSpec> specs = hw.GetHardwareOptions();
        if (specs.Count == 0) return;

        List<(string Id, string Value)> toApply = [];
        lock (HardwareOptionsLock)
        {
            Dictionary<string, string> cache = EnsureHardwareOptionsLoadedLocked();
            if (cache.Count == 0) return;
            for (int i = 0; i < specs.Count; i++)
            {
                HardwareOptionSpec spec = specs[i];
                if (!spec.PersistPreference) continue;
                string fullKey = $"{scopeKey}.{spec.Id}";
                if (cache.TryGetValue(fullKey, out string? savedVal)
                    && !string.IsNullOrWhiteSpace(savedVal)
                    && !string.Equals(savedVal, spec.CurrentValue, StringComparison.Ordinal))
                {
                    toApply.Add((spec.Id, savedVal));
                }
            }
        }

        for (int i = 0; i < toApply.Count; i++)
            hw.ApplyHardwareOption(toApply[i].Id, toApply[i].Value);
    }

    static Dictionary<string, string> EnsureHardwareOptionsLoadedLocked()
    {
        if (_savedHardwareOptions is not null)
            return _savedHardwareOptions;

        _savedHardwareOptions = ParseHardwareOptionsJson(Settings.DecoderHardwareOptionsJson.Value);
        return _savedHardwareOptions;
    }

    static void ReloadHardwareOptionsCache()
    {
        lock (HardwareOptionsLock)
        {
            _savedHardwareOptions = ParseHardwareOptionsJson(Settings.DecoderHardwareOptionsJson.Value);
        }
    }

    static Dictionary<string, string> ParseHardwareOptionsJson(string? json)
    {
        Dictionary<string, string> result = new(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return result;
        try
        {
            Dictionary<string, string>? parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (parsed is null) return result;
            foreach (KeyValuePair<string, string> kv in parsed)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value is not null)
                    result[kv.Key] = kv.Value;
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to parse DecoderHardwareOptionsJson; using defaults: {ex.Message}", isRun: IsLogEnabled);
        }
        return result;
    }

    /// <summary>Returns live per-channel chip mixer entries from the active decoder.</summary>
    /// <returns>Ordered channel descriptors, or an empty list if unsupported.</returns>
    public static IReadOnlyList<ChipChannelInfo> GetChipChannels() =>
        _activeStream is IChipChannelStream chip ? chip.GetChipChannels() : [];

    /// <summary>Current count of active chip or synthesizer voices sounding simultaneously.</summary>
    public static int ActiveChipVoiceCount =>
        _activeStream is IChipChannelStream chip ? chip.ActiveVoiceCount : 0;

    /// <summary>True when the active decoder exposes isolated per-channel scope buffers for Corrscope.</summary>
    public static bool SupportsPerChannelScope =>
        _activeStream is IChipChannelStream { SupportsPerChannelScope: true };

    /// <summary>Sample rate in hertz of per-channel scope audio.</summary>
    public static int ScopeSampleRate =>
        _activeStream is IChipChannelStream chip ? chip.ScopeSampleRate : AppConstants.MasterSampleRate;

    /// <summary>Mutes or unmutes a single chip channel on the active decoder.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public static void SetChipChannelMute(int channelIndex, bool muted)
    {
        if (_activeStream is not IChipChannelStream chip) return;
        chip.SetChipChannelMute(channelIndex, muted);
        NotifyStateChanged();
    }

    /// <summary>Toggles solo isolation on a single chip channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    public static void ToggleChipChannelSolo(int channelIndex)
    {
        if (_activeStream is not IChipChannelStream chip) return;
        chip.ToggleChipChannelSolo(channelIndex);
        NotifyStateChanged();
    }

    /// <summary>Inverts mute state across all chip channels.</summary>
    public static void InvertChipChannelMute()
    {
        if (_activeStream is not IChipChannelStream chip) return;
        chip.InvertChipChannelMute();
        NotifyStateChanged();
    }

    /// <summary>Unmutes all chip channels and clears solo isolation.</summary>
    public static void ResetChipChannelMutes()
    {
        if (_activeStream is not IChipChannelStream chip) return;
        chip.ResetChipChannelMutes();
        NotifyStateChanged();
    }

    /// <summary>Copies recent non-destructive mono scope samples for a specific hardware channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="destination">Destination span for mono PCM samples.</param>
    /// <returns>Number of samples copied.</returns>
    public static int CopyChannelScope(int channelIndex, Span<float> destination) =>
        _activeStream is IChipChannelStream chip ? chip.CopyChannelScope(channelIndex, destination) : 0;

    /// <summary>Pulls a lazy live mathematical wave and register telemetry snapshot from the active decoder.</summary>
    /// <returns>Current telemetry snapshot or null when unsupported.</returns>
    public static MathWaveTelemetrySnapshot? GetMathWaveTelemetry() =>
        _activeStream is IMathWaveTelemetry telemetry ? telemetry.GetMathWaveTelemetry() : null;

    /// <summary>Captures an uncapped rich tracker pattern snapshot from the active decoder.</summary>
    /// <returns>Rich tracker snapshot or null when unsupported.</returns>
    public static TrackerRichSnapshot? GetRichTrackerSnapshot() =>
        _activeStream is ITrackerStream tracker ? tracker.GetRichTrackerSnapshot() : null;

    /// <summary>True when the active tracker stream supports muting individual instruments.</summary>
    public static bool SupportsInstrumentMute =>
        _activeStream is ITrackerStream { SupportsInstrumentMute: true };

    /// <summary>True when the active tracker stream supports live instrument audition notes.</summary>
    public static bool SupportsAudition =>
        _activeStream is ITrackerStream { SupportsAudition: true };

    /// <summary>Mutes or unmutes a single tracker instrument or sample.</summary>
    /// <param name="instrumentIndex">Zero-based instrument index.</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public static void SetInstrumentMute(int instrumentIndex, bool muted)
    {
        if (_activeStream is not ITrackerStream tracker) return;
        tracker.SetInstrumentMute(instrumentIndex, muted);
        NotifyStateChanged();
    }

    /// <summary>Triggers a brief live audition note on a tracker instrument or sample.</summary>
    /// <param name="instrumentIndex">Zero-based instrument index.</param>
    /// <param name="midiNote">MIDI note number (defaults to 60).</param>
    public static void PlayAuditionNote(int instrumentIndex, int midiNote = 60)
    {
        if (_activeStream is ITrackerStream tracker)
            tracker.PlayAuditionNote(instrumentIndex, midiNote);
    }

    /// <summary>Returns the current loop policy state of the active stream, if it supports loop policies.</summary>
    /// <returns>Immutable loop policy state snapshot or null.</returns>
    public static LoopPolicyStateSnapshot? GetLoopPolicyState()
    {
        if (_activeStream is not ILoopPolicyStream lp) return null;
        return new LoopPolicyStateSnapshot(
            lp.NaturallyLoops,
            lp.IntroDuration,
            lp.LoopDuration,
            lp.EmbeddedFadeDuration,
            lp.CompletedLoops,
            lp.IsFadingOut,
            lp.ActiveLoopPolicy,
            lp.HasReachedPolicyEnd,
            lp.LoopStatusBadge);
    }

    /// <summary>Builds a <see cref="LoopPolicyConfig"/> from the current persisted user settings.</summary>
    /// <returns>Validated loop policy configuration.</returns>
    public static LoopPolicyConfig BuildLoopPolicyFromSettings() => new(
        Mode: (LoopPolicyMode)Math.Clamp(Settings.LoopPolicyMode.Value, 0, 2),
        TargetLoops: Math.Clamp(Settings.LoopTargetCount.Value, 1, 16),
        MaxDurationSeconds: Math.Clamp(Settings.LoopMaxMinutes.Value, 1, 30) * 60,
        FadeOutSeconds: Math.Clamp(Settings.LoopFadeSeconds.Value, 1, 15),
        PreferEmbeddedFade: Settings.LoopPreferEmbeddedFade.Value);

    /// <summary>Applies the current persisted loop policy settings immediately to the active stream.</summary>
    public static void UpdateLoopPolicyFromSettings()
    {
        if (_activeStream is ILoopPolicyStream lp)
        {
            lp.ApplyLoopPolicy(BuildLoopPolicyFromSettings());
            NotifyStateChanged();
        }
    }

    #endregion

    public static TrackSidecarDocument? ActiveSidecar { get; private set; }
    public static TrackSidecarBundle ActiveSidecarBundle { get; private set; } = TrackSidecarBundle.Empty;
    public static TrackCoverArt? ActiveArt { get; private set; }
    public static byte[]? ActiveWaveformBins { get; private set; }
    static CancellationTokenSource? _waveCts;

    /// <summary>Updates <see cref="CurrentTrack"/> duration/comment and notifies UI listeners when a streaming decoder finishes background metadata probing.</summary>
    /// <param name="stream">Decoder instance that completed probing.</param>
    /// <param name="meta">Resolved modern metadata snapshot.</param>
    internal static void RefreshActiveStreamMetadata(IAudioTrackStream stream, Decoders.ModernTrackMetadata meta)
    {
        if (!string.IsNullOrWhiteSpace(meta.CleanComment) && ReferenceEquals(stream, _activeStream))
            ActiveComment = meta.CleanComment;

        if (CurrentTrack is { } track && string.Equals(track.FilePath, meta.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            ApplyProbedMetadataToTrack(track, meta);
            NotifyStateChanged();
            return;
        }

        if (ReferenceEquals(stream, _activeStream))
            NotifyStateChanged();
    }

    static void ApplyProbedMetadataToTrack(TrackItem track, Decoders.ModernTrackMetadata meta)
    {
        bool updated = false;
        if (meta.Duration > TimeSpan.Zero && Math.Abs(track.DurationSeconds - meta.Duration.TotalSeconds) > 0.05)
        {
            track.DurationSeconds = meta.Duration.TotalSeconds;
            updated = true;
        }
        if (meta.FileSizeBytes > 0 && track.FileSizeBytes <= 0)
        {
            track.FileSizeBytes = meta.FileSizeBytes;
            updated = true;
        }
        if (meta.BitrateKbps > 0 && track.BitrateKbps != meta.BitrateKbps)
        {
            track.BitrateKbps = meta.BitrateKbps;
            updated = true;
        }
        if (meta.Year > 0 && track.Year != (int)meta.Year)
        {
            track.Year = (int)meta.Year;
            updated = true;
        }
        if (!string.IsNullOrWhiteSpace(meta.Album) && string.IsNullOrWhiteSpace(track.Album))
        {
            track.Album = meta.Album;
            updated = true;
        }
        int parsedTrackNo = ParseTrackNumberFromTag(meta.TrackAndDisc);
        if (parsedTrackNo > 0 && track.TrackNumber != parsedTrackNo)
        {
            track.TrackNumber = parsedTrackNo;
            updated = true;
        }
        if (updated)
            track.RebuildSearchKey();
    }

    public static event Action? StateChanged;
    public static event Action<TrackItem>? TrackStarted;
    public static event Action<TrackItem>? MissingTrackEncountered;

    public sealed record AudioDeviceOption(string Id, string Name);

    public static float CrossfadeSeconds
    {
        get => Math.Clamp(Settings.CrossfadeSeconds.Value, 0f, 3f);
        set
        {
            Settings.CrossfadeSeconds.Value = Math.Clamp(value, 0f, 3f);
            ApplicationServices.SaveSettings();
            NotifyStateChanged();
        }
    }

    public static string SelectedOutputDeviceId => Settings.AudioOutputDeviceId.Value ?? string.Empty;

    public static List<AudioDeviceOption> GetOutputDevices()
    {
        List<AudioDeviceOption> list = [new("", Strings.DefaultAudioDevice)];
        if (!OperatingSystem.IsWindows()) return list;
        try
        {
            EnumerateEndpointsInto(list);
        }
        catch (COMException comEx)
        {
            LogSafely($"EnumerateAudioEndPoints hit transient COMException (0x{comEx.HResult:X8}); retrying once: {comEx.Message}", isRun: IsLogEnabled);
            try
            {
                Thread.Sleep(30);
                list.RemoveRange(1, list.Count - 1);
                EnumerateEndpointsInto(list);
            }
            catch (Exception retryEx)
            {
                LogSafely($"EnumerateAudioEndPoints retry failed: {retryEx}", isRun: IsLogEnabled);
            }
        }
        catch (Exception ex)
        {
            LogSafely($"EnumerateAudioEndPoints failed: {ex}", isRun: IsLogEnabled);
        }
        return list;
    }

    static void EnumerateEndpointsInto(List<AudioDeviceOption> list)
    {
        using var enumerator = new MMDeviceEnumerator();
        foreach (var dev in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (dev)
            {
                try
                {
                    list.Add(new(dev.ID, dev.FriendlyName));
                }
                catch (Exception devEx)
                {
                    LogSafely($"Skipped transiently unavailable audio endpoint during enumeration: {devEx.Message}", isRun: IsLogEnabled);
                }
            }
        }
    }

    public static bool SetOutputDevice(string? deviceId)
    {
        string normalized = deviceId?.Trim() ?? string.Empty;
        Settings.AudioOutputDeviceId.Value = normalized;
        ApplicationServices.SaveSettings();

        DetachAndDisposeCurrentOutputDevice();

        if (IsPlaying || _activeStream is not null)
            _ = EnsureOutputDeviceFromActionAsync();

        NotifyStateChanged();
        return true;
    }

    public static bool SetTrackerInterpolation(int taps)
    {
        int valid = taps is 1 or 2 or 4 or 8 ? taps : 8;
        Settings.TrackerInterpolation.Value = valid;
        lock (HardwareOptionsLock)
        {
            Dictionary<string, string> cache = EnsureHardwareOptionsLoadedLocked();
            cache["openmpt.interpolation"] = valid.ToString(CultureInfo.InvariantCulture);
            Settings.DecoderHardwareOptionsJson.Value = JsonSerializer.Serialize(cache);
        }
        ApplicationServices.SaveSettings();
        if (_activeStream is OpenMptStream ompt)
            return ompt.SetInterpolation(valid);
        return true;
    }

    static int _initialized;
    static CancellationTokenSource? _automationCts;
    static int _silenceSkipInFlight;

    public static void Initialize()
    {
        Interlocked.Exchange(ref _shuttingDown, 0);
        ReloadHardwareOptionsCache();
        MasterPipe.Volume = Math.Clamp(Settings.Volume.Value, 0f, 1.5f);
        MasterPipe.IsMuted = Settings.IsMuted.Value;
        MasterPipe.PlaybackSpeed = Math.Clamp(Settings.PlaybackSpeed.Value, 0.5f, 2.0f);
        Equalizer.LoadFromSettings(
            Settings.EqEnabled.Value,
            Settings.EqPresetName.Value,
            Settings.EqBandGains.Value,
            Settings.EqPreampDb.Value,
            Settings.StereoBalance.Value,
            Settings.StereoWidth.Value);
        if (Interlocked.Exchange(ref _initialized, 1) == 0)
        {
            MasterPipe.StreamEnded += OnActiveStreamEnded;
            MasterPipe.StreamFaulted += OnActiveStreamFaulted;
        }
        StartAutomationLoop();
    }

    static void StartAutomationLoop()
    {
        if (_automationCts is not null) return;
        var cts = new CancellationTokenSource();
        if (Interlocked.CompareExchange(ref _automationCts, cts, null) is not null)
        {
            SafeDisposeCts(cts, nameof(_automationCts));
            return;
        }
        CancellationToken token = cts.Token;
        _ = Task.Run(async () =>
        {
            PeriodicTimer? timer = null;
            try
            {
                timer = new PeriodicTimer(TimeSpan.FromMilliseconds(25));
                while (!token.IsCancellationRequested && await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                    CheckAbLoopTick();
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { LogSafely($"AudioEngine automation loop error: {ex}", isRun: IsLogEnabled); }
            finally
            {
                try { timer?.Dispose(); }
                catch (ObjectDisposedException) { }
                catch (Exception ex) { LogSafely($"AudioEngine PeriodicTimer dispose failed: {ex.Message}", isRun: IsLogEnabled); }
            }
        }, token);
    }

    public static void Shutdown()
    {
        Interlocked.Exchange(ref _shuttingDown, 1);

        try { Equalizer.FlushPendingPersistence(); }
        catch (Exception ex) { LogSafely($"AudioEngine.Shutdown Equalizer flush failed: {ex}", isRun: IsLogEnabled); }

        try { LayoutService.FlushPendingSaves(); }
        catch (Exception ex) { LogSafely($"AudioEngine.Shutdown LayoutService flush failed: {ex}", isRun: IsLogEnabled); }

        SafeCancelAndDispose(ref _automationCts, nameof(_automationCts));
        SafeCancelAndDispose(ref _deviceRecoveryCts, nameof(_deviceRecoveryCts));
        SafeCancelAndDispose(ref _loadCts, nameof(_loadCts));
        SafeCancelAndDispose(ref _waveCts, nameof(_waveCts));

        IsPlaying = false;
        IsLoading = false;
        MasterPipe.SetPlaying(false);
        MasterPipe.SwapStream(null, playing: false);

        var stream = Interlocked.Exchange(ref _activeStream, null);
        try { stream?.Dispose(); }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { LogSafely($"AudioEngine.Shutdown stream dispose failed: {ex.Message}", isRun: IsLogEnabled); }

        DetachAndDisposeCurrentOutputDevice();
    }

    static void SafeCancelAndDispose(ref CancellationTokenSource? ctsField, string name)
    {
        var cts = Interlocked.Exchange(ref ctsField, null);
        if (cts is null) return;
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { LogSafely($"AudioEngine {name} cancel failed: {ex.Message}", isRun: IsLogEnabled); }
        SafeDisposeCts(cts, name);
    }

    static void SafeDisposeCts(CancellationTokenSource? cts, string name)
    {
        if (cts is null) return;
        try { cts.Dispose(); }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { LogSafely($"AudioEngine {name} dispose failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    static async Task EnsureOutputDeviceFromActionAsync()
    {
        var res = await RunSafelyAsync(
            ct => EnsureOutputDeviceRunningAsync(ct),
            CancellationToken.None,
            operationName: nameof(EnsureOutputDeviceRunningAsync)).ConfigureAwait(false);

        if (!res.Succeeded && Volatile.Read(ref _shuttingDown) == 0)
        {
            IsPlaying = false;
            MasterPipe.SetPlaying(false);
            LastError = res.Error?.GetBaseException().Message ?? "Audio output initialization failed.";
            NotifyStateChanged();
        }
    }

    /// <summary>
    /// Ensures an active audio output player is running using a 3-tier nested recovery chain:
    /// Tier 1: Selected WASAPI endpoint with Polly transient device-busy retries.
    /// Tier 2: Default system shared <see cref="WasapiOut"/> (<c>Shared, false, 65ms</c>).
    /// Tier 3: <see cref="WaveOutEvent"/> (<c>DesiredLatency = 90ms</c>) fallback.
    /// </summary>
    static async Task EnsureOutputDeviceRunningAsync(CancellationToken ct = default)
    {
        if (Volatile.Read(ref _shuttingDown) != 0) return;

        // Fast lock check when device is already healthy and actively rendering
        lock (DeviceLock)
        {
            if (_outputDevice is { PlaybackState: PlaybackState.Playing })
                return;
        }

        await DeviceInitGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _shuttingDown) != 0) return;

            IWavePlayer? existing;
            lock (DeviceLock) existing = _outputDevice;
            if (existing is not null)
            {
                if (existing.PlaybackState == PlaybackState.Playing)
                    return;

                try
                {
                    existing.Play();
                    return;
                }
                catch (Exception resumeEx)
                {
                    LogSafely($"Existing audio output device failed to resume; tearing down for nested endpoint recovery: {resumeEx}", isRun: IsLogEnabled);
                    DetachAndDisposeSpecificOutputDevice(existing);
                }
            }

            string preferredId = Settings.AudioOutputDeviceId.Value?.Trim() ?? string.Empty;
            bool hasPreferred = !string.IsNullOrWhiteSpace(preferredId) && OperatingSystem.IsWindows();

            try
            {
                IWavePlayer attempt1Player = hasPreferred
                    ? await Resilience.ExecuteResilientlyAsync(
                        token =>
                        {
                            token.ThrowIfCancellationRequested();
                            return Task.FromResult<IWavePlayer>(CreateAndStartSelectedWasapi(preferredId));
                        },
                        IsTransientAudioDeviceException,
                        ct,
                        retryCount: 2,
                        attemptTimeout: TimeSpan.FromSeconds(3),
                        totalTimeout: TimeSpan.FromSeconds(8),
                        retryDelay: TimeSpan.FromMilliseconds(90),
                        operationName: "InitSelectedWasapiOutput").ConfigureAwait(false)
                    : await Resilience.ExecuteResilientlyAsync(
                        token =>
                        {
                            token.ThrowIfCancellationRequested();
                            return Task.FromResult<IWavePlayer>(CreateAndStartDefaultSharedWasapi());
                        },
                        IsTransientAudioDeviceException,
                        ct,
                        retryCount: 2,
                        attemptTimeout: TimeSpan.FromSeconds(3),
                        totalTimeout: TimeSpan.FromSeconds(8),
                        retryDelay: TimeSpan.FromMilliseconds(90),
                        operationName: "InitDefaultWasapiOutput").ConfigureAwait(false);

                AttachOutputDevice(attempt1Player);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception attempt1Ex)
            {
                LogSafely($"Audio output Tier 1 failed (preferredId='{preferredId}'); attempting Tier 2 default shared WasapiOut(Shared, false, 65): {attempt1Ex}", isRun: IsLogEnabled);
                try
                {
                    ct.ThrowIfCancellationRequested();
                    WasapiOut defaultSharedWasapi = CreateAndStartDefaultSharedWasapi();
                    AttachOutputDevice(defaultSharedWasapi);
                    LogSafely("Audio output Tier 2 recovery succeeded via default shared WasapiOut(Shared, false, 65).", isRun: IsLogEnabled);
                    return;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception attempt2Ex)
                {
                    LogSafely($"Audio output Tier 2 (default shared WasapiOut) failed; attempting Tier 3 WaveOutEvent {{ DesiredLatency = 90 }}: {attempt2Ex}", isRun: IsLogEnabled);
                    WaveOutEvent? waveOut = null;
                    try
                    {
                        ct.ThrowIfCancellationRequested();
                        waveOut = new WaveOutEvent { DesiredLatency = 90, NumberOfBuffers = 3 };
                        waveOut.Init(MasterPipe);
                        waveOut.Play();
                        AttachOutputDevice(waveOut);
                        waveOut = null;
                        LogSafely("Audio output Tier 3 recovery succeeded via WaveOutEvent (DesiredLatency=90ms).", isRun: IsLogEnabled);
                        return;
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        SafeDisposePlayer(waveOut);
                        throw;
                    }
                    catch (Exception attempt3Ex)
                    {
                        SafeDisposePlayer(waveOut);
                        var aggregate = new AggregateException(
                            "All 3 audio output initialization tiers failed (Selected WASAPI -> Default Shared WasapiOut -> WaveOutEvent).",
                            attempt1Ex,
                            attempt2Ex,
                            attempt3Ex);
                        LogSafely($"Audio output initialization exhausted all 3 recovery tiers: {aggregate}", isRun: IsLogEnabled);
                        throw aggregate;
                    }
                }
            }
        }
        finally
        {
            DeviceInitGate.Release();
        }
    }

    static WasapiOut CreateAndStartSelectedWasapi(string deviceId)
    {
        MMDevice? selected = null;
        WasapiOut? wasapi = null;
        bool committed = false;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            selected = enumerator.GetDevice(deviceId);
            if (selected is null || selected.State != DeviceState.Active)
                throw new InvalidOperationException($"Selected WASAPI audio endpoint '{deviceId}' is not currently active.");

            wasapi = new WasapiOut(selected, AudioClientShareMode.Shared, useEventSync: false, latency: 65);
            wasapi.Init(MasterPipe);
            wasapi.Play();
            Log($"Initialized selected WASAPI shared output: id={deviceId}; pipe={MasterPipe.WaveFormat}; device={wasapi.OutputWaveFormat}", isRun: IsLogEnabled);
            committed = true;
            return wasapi;
        }
        finally
        {
            if (!committed)
            {
                SafeDisposePlayer(wasapi);
                if (selected is not null)
                {
                    try { selected.Dispose(); } catch { }
                }
            }
        }
    }

    static WasapiOut CreateAndStartDefaultSharedWasapi()
    {
        WasapiOut? wasapi = null;
        try
        {
            wasapi = new WasapiOut(AudioClientShareMode.Shared, useEventSync: false, latency: 65);
            wasapi.Init(MasterPipe);
            wasapi.Play();
            Log($"Initialized default shared WASAPI output: pipe={MasterPipe.WaveFormat}; device={wasapi.OutputWaveFormat}", isRun: IsLogEnabled);
            WasapiOut ready = wasapi;
            wasapi = null;
            return ready;
        }
        finally
        {
            SafeDisposePlayer(wasapi);
        }
    }

    static bool IsTransientAudioDeviceException(Exception ex) =>
        ex is TimeoutException ||
        (ex is COMException comEx && comEx.HResult is
            AudclntEDeviceInUse or
            AudclntEDeviceInvalidated or
            AudclntECpuUsageExceeded or
            AudclntEResourcesInvalidated);

    static void AttachOutputDevice(IWavePlayer newDevice)
    {
        IWavePlayer? stale;
        lock (DeviceLock)
        {
            stale = _outputDevice;
            newDevice.PlaybackStopped += OnOutputDevicePlaybackStopped;
            _outputDevice = newDevice;
        }
        if (stale is not null && !ReferenceEquals(stale, newDevice))
        {
            stale.PlaybackStopped -= OnOutputDevicePlaybackStopped;
            SafeDisposePlayer(stale);
        }
    }

    static void DetachAndDisposeCurrentOutputDevice()
    {
        IWavePlayer? old;
        lock (DeviceLock)
        {
            old = _outputDevice;
            _outputDevice = null;
            if (old is not null)
                old.PlaybackStopped -= OnOutputDevicePlaybackStopped;
        }
        SafeDisposePlayer(old);
    }

    static void DetachAndDisposeSpecificOutputDevice(IWavePlayer target)
    {
        bool matched = false;
        lock (DeviceLock)
        {
            if (ReferenceEquals(_outputDevice, target))
            {
                _outputDevice = null;
                matched = true;
            }
            target.PlaybackStopped -= OnOutputDevicePlaybackStopped;
        }
        if (matched)
            SafeDisposePlayer(target);
    }

    static void SafeDisposePlayer(IWavePlayer? player)
    {
        if (player is null) return;
        try { player.PlaybackStopped -= OnOutputDevicePlaybackStopped; } catch { }
        try { player.Stop(); }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { LogSafely($"Audio player stop cleanup failed: {ex.Message}", isRun: IsLogEnabled); }
        try { player.Dispose(); }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { LogSafely($"Audio player dispose cleanup failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    static void OnOutputDevicePlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is null || Volatile.Read(ref _shuttingDown) != 0)
            return;

        if (sender is IWavePlayer faultedPlayer)
        {
            bool wasActive;
            lock (DeviceLock)
            {
                wasActive = ReferenceEquals(_outputDevice, faultedPlayer);
                if (wasActive)
                {
                    faultedPlayer.PlaybackStopped -= OnOutputDevicePlaybackStopped;
                    _outputDevice = null;
                }
            }
            if (!wasActive) return;
            _ = Task.Run(() => SafeDisposePlayer(faultedPlayer));
        }

        if (Interlocked.CompareExchange(ref _deviceRecoveryInFlight, 1, 0) != 0)
            return;

        var recoveryCts = new CancellationTokenSource();
        var prevRecoveryCts = Interlocked.Exchange(ref _deviceRecoveryCts, recoveryCts);
        SafeDisposeCts(prevRecoveryCts, nameof(_deviceRecoveryCts));

        _ = RecoverFaultedOutputDeviceAsync(e.Exception, recoveryCts.Token);
    }

    static async Task RecoverFaultedOutputDeviceAsync(Exception faultException, CancellationToken ct)
    {
        try
        {
            LogSafely($"Audio output device PlaybackStopped with hardware/driver fault; starting automatic endpoint recovery: {faultException}", isRun: IsLogEnabled);
            var recoveryResult = await RunSafelyAsync(async token =>
            {
                // Brief settle window so Windows Audio Endpoint Routing finishes switching default endpoint after unplug
                await Task.Delay(75, token).ConfigureAwait(false);
                if (Volatile.Read(ref _shuttingDown) != 0 || (!IsPlaying && _activeStream is null))
                    return;

                await EnsureOutputDeviceRunningAsync(token).ConfigureAwait(false);
                MasterPipe.TriggerAntiPopFade();
                LastError = null;
                NotifyStateChanged();
            }, ct, operationName: nameof(RecoverFaultedOutputDeviceAsync)).ConfigureAwait(false);

            if (!recoveryResult.Succeeded && recoveryResult.Status != OperationStatus.Canceled && Volatile.Read(ref _shuttingDown) == 0)
            {
                IsPlaying = false;
                MasterPipe.SetPlaying(false);
                Spectrum.Clear();
                LastError = recoveryResult.Error?.GetBaseException().Message ?? faultException.Message;
                NotifyStateChanged();
            }
        }
        finally
        {
            Interlocked.Exchange(ref _deviceRecoveryInFlight, 0);
        }
    }

    /// <summary>Sets the active playback queue and starts playing the selected track immediately.</summary>
    public static Task PlayFromListAsync(IReadOnlyList<TrackItem> list, TrackItem track, string? playlistId = null)
    {
        lock (ShuffleHistoryLock)
        {
            RecordManualTrackSelectionInShuffle(list, track, playlistId);
            _queue = [.. list];
            _queueIndex = _queue.FindIndex(t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
            if (_queueIndex < 0)
            {
                _queue.Insert(0, track);
                _queueIndex = 0;
            }
        }
        return PlayTrackAsync(track);
    }

    /// <summary>Opens and begins streaming a track completely off the UI thread with generation cancellation and leak-proof stream cleanup.</summary>
    public static async Task PlayTrackAsync(TrackItem track)
    {
        if (track is null || string.IsNullOrWhiteSpace(track.FilePath) || Volatile.Read(ref _shuttingDown) != 0)
            return;

        long gen = Interlocked.Increment(ref _loadGeneration);
        var cts = new CancellationTokenSource();
        var prevLoadCts = Interlocked.Exchange(ref _loadCts, cts);
        if (prevLoadCts is not null)
        {
            try { prevLoadCts.Cancel(); }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { LogSafely($"Previous load CTS cancel failed: {ex.Message}", isRun: IsLogEnabled); }
            SafeDisposeCts(prevLoadCts, nameof(_loadCts));
        }

        SafeCancelAndDispose(ref _waveCts, nameof(_waveCts));

        TrackItem? previousTrack = CurrentTrack;
        float crossfadeSec = CrossfadeSeconds;
        bool useCrossfade = crossfadeSec >= 0.25f && IsPlaying && _activeStream is not null;

        if (!useCrossfade)
        {
            // Immediately detach old stream so it can NEVER fire a late StreamEnded event during load
            IAudioTrackStream? detached = MasterPipe.SwapStream(null, playing: false);
            _activeStream = null;
            if (detached is not null)
            {
                _ = Task.Run(() =>
                {
                    try { detached.Dispose(); }
                    catch (Exception ex) { LogSafely($"Detached stream dispose failed: {ex.Message}", isRun: IsLogEnabled); }
                    // Now that the previous file handle is closed, safely stamp its Comment tag and flush deferred tag edits
                    if (previousTrack is not null)
                    {
                        if (Settings.AutoStampGuid.Value)
                            TrackIdentityService.EnsureTrackGuid(previousTrack, writeCommentTag: true);
                        TrackMetadataWriterService.FlushDeferredWrites(previousTrack.FilePath);
                    }
                });
            }
        }

        CurrentTrack = track;
        if (!string.Equals(_restoredPausedPath, track.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            _restoredPausedPosition = TimeSpan.Zero;
            _restoredPausedPath = null;
        }
        IsLoading = true;
        if (!useCrossfade) IsPlaying = false;
        LastError = null;
        NotifyStateChanged();

        Stopwatch sw = Stopwatch.StartNew();
        bool missingHandled = false;

        var result = await RunSafelyAsync(async ct =>
        {
            return await Task.Run(async () =>
            {
                ct.ThrowIfCancellationRequested();
                if (gen != Interlocked.Read(ref _loadGeneration) || Volatile.Read(ref _shuttingDown) != 0)
                    return false;

                string filePath = track.FilePath;
                bool exists = File.Exists(filePath);
                if (!exists)
                {
                    await Task.Delay(40, ct).ConfigureAwait(false);
                    exists = File.Exists(filePath);
                }

                if (!exists)
                {
                    if (gen == Interlocked.Read(ref _loadGeneration))
                    {
                        missingHandled = true;
                        track.IsMissing = true;
                        CurrentTrack = track;
                        IsPlaying = false;
                        IsLoading = false;
                        LastError = string.Format(Strings.FileNotFoundFormat, filePath);
                        MasterPipe.SetPlaying(false);
                        Spectrum.Clear();
                        NotifyStateChanged();
                        try { MissingTrackEncountered?.Invoke(track); }
                        catch (Exception missEx) { LogSafely($"MissingTrackEncountered handler failed: {missEx}", isRun: IsLogEnabled); }
                    }
                    return false;
                }

                track.IsMissing = false;
                IAudioTrackStream? candidateStream = null;
                try
                {
                    candidateStream = AudioDecoderFactory.Open(filePath);
                    if (ct.IsCancellationRequested || gen != Interlocked.Read(ref _loadGeneration) || Volatile.Read(ref _shuttingDown) != 0)
                        return false;

                    await EnsureOutputDeviceRunningAsync(ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested || gen != Interlocked.Read(ref _loadGeneration) || Volatile.Read(ref _shuttingDown) != 0)
                        return false;

                    try
                    {
                        ApplySavedHardwareOptions(candidateStream);
                    }
                    catch (Exception hwEx)
                    {
                        LogSafely($"Saved hardware options skipped on '{track.FileName}': {hwEx.Message}", isRun: IsLogEnabled);
                    }

                    if (candidateStream is ILoopPolicyStream loopStream)
                    {
                        try
                        {
                            loopStream.ApplyLoopPolicy(BuildLoopPolicyFromSettings());
                        }
                        catch (Exception lpEx)
                        {
                            LogSafely($"Loop policy init skipped on '{track.FileName}': {lpEx.Message}", isRun: IsLogEnabled);
                        }
                    }

                    TrackSidecarBundle sidecarBundle = TrackSidecarService.LoadBundleForTrack(filePath);
                    TrackSidecarDocument? primarySidecar = sidecarBundle.LyricsDocument
                        ?? (sidecarBundle.AllDocuments.Count > 0 ? sidecarBundle.AllDocuments[0] : null);
                    TrackCoverArt? cachedArt = TrackArtService.TryGetCached(filePath, out bool artWasCached);
                    byte[]? cachedWaveform = WaveformPeakService.TryGetCached(filePath);

                    if (ct.IsCancellationRequested || gen != Interlocked.Read(ref _loadGeneration) || Volatile.Read(ref _shuttingDown) != 0)
                        return false;

                    // Commit ownership of candidateStream to active engine
                    IAudioTrackStream committedStream = candidateStream;
                    candidateStream = null;

                    _activeStream = committedStream;
                    IAudioTrackStream? previous = MasterPipe.SwapStream(
                        committedStream,
                        playing: true,
                        crossfadeSeconds: useCrossfade ? crossfadeSec : 0f);

                    if (previous is not null)
                    {
                        _ = Task.Run(() =>
                        {
                            try { previous.Dispose(); }
                            catch (Exception ex) { LogSafely($"Previous stream dispose failed: {ex.Message}", isRun: IsLogEnabled); }
                            if (previousTrack is not null && Settings.AutoStampGuid.Value)
                                TrackIdentityService.EnsureTrackGuid(previousTrack, writeCommentTag: true);
                        });
                    }

                    if (committedStream.Duration > TimeSpan.Zero)
                        track.DurationSeconds = committedStream.Duration.TotalSeconds;
                    if (Decoders.ModernTrackMetadataProbe.TryGetCached(filePath) is { } cachedMeta)
                        ApplyProbedMetadataToTrack(track, cachedMeta);

                    ActiveDecoderName = committedStream.DecoderName;
                    ActiveComment = committedStream.EmbeddedComment;
                    ActiveSidecarBundle = sidecarBundle;
                    ActiveSidecar = primarySidecar;
                    ActiveArt = cachedArt;
                    ActiveWaveformBins = cachedWaveform;

                    if (cachedWaveform is null || !artWasCached)
                    {
                        var wCts = new CancellationTokenSource();
                        var displacedWaveCts = Interlocked.Exchange(ref _waveCts, wCts);
                        SafeDisposeCts(displacedWaveCts, nameof(_waveCts));
                        CancellationToken wToken = wCts.Token;

                        if (!artWasCached)
                        {
                            _ = Task.Run(async () =>
                            {
                                try
                                {
                                    var art = await TrackArtService.LoadArtAsync(filePath, wToken).ConfigureAwait(false);
                                    if (!wToken.IsCancellationRequested &&
                                        gen == Interlocked.Read(ref _loadGeneration) &&
                                        string.Equals(CurrentTrack?.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
                                    {
                                        ActiveArt = art;
                                        Platform.WindowHostBridge.UpdateMediaSessionThumbnail?.Invoke(art?.Bytes);
                                        Events.MainEvents.NotifyTrackMediaEnriched(filePath);
                                        NotifyStateChanged();
                                    }
                                }
                                catch (OperationCanceledException) { }
                                catch (ObjectDisposedException) { }
                                catch (Exception ex) { LogSafely($"Cover art background task failed: {ex.Message}", isRun: IsLogEnabled); }
                            }, wToken);
                        }
                        else
                        {
                            Platform.WindowHostBridge.UpdateMediaSessionThumbnail?.Invoke(ActiveArt?.Bytes);
                        }

                        if (cachedWaveform is null)
                        {
                            _ = Task.Run(async () =>
                            {
                                try
                                {
                                    var bins = await WaveformPeakService.ComputeAsync(filePath, wToken).ConfigureAwait(false);
                                    if (bins is not null && !wToken.IsCancellationRequested &&
                                        gen == Interlocked.Read(ref _loadGeneration) &&
                                        string.Equals(CurrentTrack?.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
                                    {
                                        ActiveWaveformBins = bins;
                                        NotifyStateChanged();
                                    }
                                }
                                catch (OperationCanceledException)
                                {
                                    Log($"Waveform background compute cancelled for '{Path.GetFileName(filePath)}'.", isRun: IsLogEnabled);
                                }
                                catch (ObjectDisposedException) { }
                                catch (Exception ex) { LogSafely($"Waveform background task failed: {ex.Message}", isRun: IsLogEnabled); }
                            }, wToken);
                        }
                    }
                    else
                    {
                        Platform.WindowHostBridge.UpdateMediaSessionThumbnail?.Invoke(ActiveArt?.Bytes);
                    }

                    LoopA = null;
                    LoopB = null;
                    IsPlaying = true;
                    IsLoading = false;
                    sw.Stop();
                    LastLoadElapsedMs = sw.Elapsed.TotalMilliseconds;

                    Log($"Playback started in {LastLoadElapsedMs:F1}ms: '{track.FileName}' via {ActiveDecoderName}", isRun: IsLogEnabled);
                    RecordHistory(track);
                    PersistLastTrack(filePath, 0);
                    try { TrackStarted?.Invoke(track); }
                    catch (Exception tsEx) { LogSafely($"TrackStarted listener failed: {tsEx}", isRun: IsLogEnabled); }
                    Events.MainEvents.NotifyTrackStarted(track);
                    NotifyStateChanged();

                    // Background NTFS ADS + index GUID stamping on play (never locks open file handle; Comment tag stamps safely on release/playlist-add)
                    if (Settings.AutoStampGuid.Value)
                        _ = Task.Run(() => TrackIdentityService.EnsureTrackGuidAsync(track, writeCommentTag: false));

                    return true;
                }
                finally
                {
                    if (candidateStream is not null)
                    {
                        try
                        {
                            candidateStream.Dispose();
                            Log($"Disposed abandoned candidate decoder stream for '{track.FileName}' (gen={gen}).", isRun: IsLogEnabled);
                        }
                        catch (Exception dispEx)
                        {
                            LogSafely($"Abandoned candidate decoder stream dispose failed for '{track.FileName}': {dispEx.Message}", isRun: IsLogEnabled);
                        }
                    }
                }
            }, ct).ConfigureAwait(false);
        }, cts.Token, operationName: nameof(PlayTrackAsync)).ConfigureAwait(false);

        if (!result.Succeeded && !missingHandled && gen == Interlocked.Read(ref _loadGeneration) && result.Status != OperationStatus.Canceled)
        {
            IsLoading = false;
            IsPlaying = false;
            MasterPipe.SetPlaying(false);
            LastError = result.Error?.GetBaseException().Message ?? "Unknown error";
            NotifyStateChanged();
            Platform.DialogWindowState.ReportOperationError(new Platform.OperationErrorReport(
                ErrorKey: "audio-playback",
                Title: Strings.ErrorAudioPlaybackFailedTitle,
                UserMessage: string.Format(Strings.ErrorAudioPlaybackFailedFormat, track.DisplayTitle),
                TargetPath: track.FilePath,
                TechnicalDetail: result.Error?.ToString(),
                RetryAction: () => PlayTrackAsync(track)));
        }
    }

    public static void TogglePlayPause()
    {
        if (_activeStream is null)
        {
            if (CurrentTrack is not null)
                _ = PlayTrackAsync(CurrentTrack);
            return;
        }

        bool nextPlaying = !IsPlaying;
        IsPlaying = nextPlaying;
        MasterPipe.SetPlaying(nextPlaying);
        if (nextPlaying)
        {
            bool deviceReady;
            lock (DeviceLock)
            {
                deviceReady = _outputDevice is { PlaybackState: PlaybackState.Playing };
            }
            if (!deviceReady)
                _ = EnsureOutputDeviceFromActionAsync();
        }
        else
        {
            Spectrum.Clear();
        }
        NotifyStateChanged();
    }

    public static void Stop()
    {
        IsPlaying = false;
        MasterPipe.SetPlaying(false);
        _activeStream?.Seek(TimeSpan.Zero);
        Spectrum.Clear();
        NotifyStateChanged();
    }

    public static void Seek(TimeSpan position)
    {
        if (_activeStream is null || !_activeStream.CanSeek) return;
        _activeStream.Seek(position);
        MasterPipe.TriggerAntiPopFade();
        NotifyStateChanged();
    }

    public static void PersistLastTrack(string? path = null, double? posSec = null)
    {
        if (!Settings.ResumeLastSession.Value) return;
        string? p = path ?? CurrentTrack?.FilePath;
        if (string.IsNullOrWhiteSpace(p)) return;
        Settings.LastTrackPath.Value = p;
        Settings.LastTrackPositionSec.Value = Math.Max(0, Math.Round(posSec ?? Position.TotalSeconds, 1));
        ApplicationServices.SaveSettings();
    }

    public static void SeekNormalized(double ratio)
    {
        if (Duration <= TimeSpan.Zero) return;
        Seek(TimeSpan.FromSeconds(Math.Clamp(ratio, 0, 1) * Duration.TotalSeconds));
    }

    public static Task NextAsync()
    {
        if (Repeat == RepeatMode.One && CurrentTrack is not null)
        {
            Seek(TimeSpan.Zero);
            IsPlaying = true;
            MasterPipe.SetPlaying(true);
            NotifyStateChanged();
            return Task.CompletedTask;
        }

        // Priority Up Next queue plays first without disturbing main playlist cursor
        if (_upNext.Count > 0)
        {
            var nextUp = _upNext[0];
            _upNext.RemoveAt(0);
            NotifyStateChanged();
            return PlayTrackAsync(nextUp);
        }

        if (_queue.Count == 0) return Task.CompletedTask;

        if (Shuffle)
        {
            TrackItem? nextShuffle;
            lock (ShuffleHistoryLock)
                nextShuffle = ResolveNextShuffleTrackLocked();
            if (nextShuffle is null)
            {
                Stop();
                return Task.CompletedTask;
            }
            return PlayTrackAsync(nextShuffle);
        }

        int nextIdx = _queueIndex + 1;
        if (nextIdx >= _queue.Count)
        {
            if (Repeat == RepeatMode.All) nextIdx = 0;
            else
            {
                Stop();
                return Task.CompletedTask;
            }
        }

        _queueIndex = nextIdx;
        return PlayTrackAsync(_queue[_queueIndex]);
    }

    public static Task PreviousAsync()
    {
        if (_queue.Count == 0) return Task.CompletedTask;
        if (Position.TotalSeconds > 3.5)
        {
            Seek(TimeSpan.Zero);
            return Task.CompletedTask;
        }

        if (Shuffle)
        {
            TrackItem? prevShuffle;
            lock (ShuffleHistoryLock)
                prevShuffle = ResolvePreviousShuffleTrackLocked();
            if (prevShuffle is not null)
                return PlayTrackAsync(prevShuffle);
            Seek(TimeSpan.Zero);
            return Task.CompletedTask;
        }

        _queueIndex = _queueIndex <= 0 ? _queue.Count - 1 : _queueIndex - 1;
        return PlayTrackAsync(_queue[_queueIndex]);
    }

    public static void CycleRepeat() => Repeat = (RepeatMode)(((int)Repeat + 1) % 3);
    public static void ToggleShuffle() => Shuffle = !Shuffle;
    public static void ToggleMute() => IsMuted = !IsMuted;

    public static TrackItem? PeekNextTrack()
    {
        if (_upNext.Count > 0) return _upNext[0];
        if (_queue.Count == 0) return null;
        if (Shuffle)
        {
            lock (ShuffleHistoryLock)
            {
                if (_shuffleCursor >= 0 && _shuffleCursor < _shuffleHistory.Count - 1)
                    return _shuffleHistory[_shuffleCursor + 1];
            }
            return null;
        }
        int nextIdx = _queueIndex + 1;
        if (nextIdx >= _queue.Count)
            return Repeat == RepeatMode.All ? _queue[0] : null;
        return _queue[nextIdx];
    }

    public static TrackItem? PeekPreviousTrack()
    {
        if (_queue.Count == 0) return null;
        if (Shuffle)
        {
            lock (ShuffleHistoryLock)
            {
                if (_shuffleCursor > 0 && _shuffleCursor < _shuffleHistory.Count)
                    return _shuffleHistory[_shuffleCursor - 1];
            }
            return null;
        }
        int prevIdx = _queueIndex <= 0 ? _queue.Count - 1 : _queueIndex - 1;
        return prevIdx >= 0 && prevIdx < _queue.Count ? _queue[prevIdx] : null;
    }

    /// <summary>Returns up to maxCount upcoming tracks (priority Up Next first, then sequential queue).</summary>
    public static List<(TrackItem Track, int UpNextIndex, int QueueIndex)> PeekUpcomingTracks(int maxCount = 6)
    {
        List<(TrackItem, int, int)> list = [];
        for (int i = 0; i < _upNext.Count && list.Count < maxCount; i++)
            list.Add((_upNext[i], i, -1));
        if (_queue.Count > 0)
        {
            for (int step = 1; step <= _queue.Count && list.Count < maxCount; step++)
            {
                int qIdx = _queueIndex + step;
                if (qIdx >= _queue.Count)
                {
                    if (Repeat == RepeatMode.All) qIdx %= _queue.Count;
                    else break;
                }
                if (qIdx == _queueIndex) break;
                list.Add((_queue[qIdx], -1, qIdx));
            }
        }
        return list;
    }

    public static Task JumpToQueueIndexAsync(int queueIndex)
    {
        if (queueIndex < 0 || queueIndex >= _queue.Count) return Task.CompletedTask;
        _queueIndex = queueIndex;
        return PlayTrackAsync(_queue[_queueIndex]);
    }

    /// <summary>Places a track at the very front of the priority Up Next queue.</summary>
    public static void PlayNextInQueue(TrackItem track)
    {
        _upNext.Insert(0, track);
        NotifyStateChanged();
    }

    /// <summary>Places a batch of tracks at the front of the priority Up Next queue, preserving their order.</summary>
    public static void PlayNextRangeInQueue(IEnumerable<TrackItem> tracks)
    {
        var list = tracks.ToList();
        if (list.Count == 0) return;
        _upNext.InsertRange(0, list);
        NotifyStateChanged();
    }

    /// <summary>Appends a track to the end of the priority Up Next queue.</summary>
    public static void EnqueueUpNext(TrackItem track)
    {
        _upNext.Add(track);
        NotifyStateChanged();
    }

    public static void EnqueueUpNextRange(IEnumerable<TrackItem> tracks)
    {
        int before = _upNext.Count;
        foreach (var t in tracks) _upNext.Add(t);
        if (_upNext.Count != before) NotifyStateChanged();
    }

    public static void RemoveFromUpNext(int index)
    {
        if (index < 0 || index >= _upNext.Count) return;
        _upNext.RemoveAt(index);
        NotifyStateChanged();
    }

    public static void MoveUpNext(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= _upNext.Count) return;
        toIndex = Math.Clamp(toIndex, 0, _upNext.Count - 1);
        if (fromIndex == toIndex) return;
        var item = _upNext[fromIndex];
        _upNext.RemoveAt(fromIndex);
        _upNext.Insert(toIndex, item);
        NotifyStateChanged();
    }

    public static void ClearUpNext()
    {
        if (_upNext.Count == 0) return;
        _upNext.Clear();
        NotifyStateChanged();
    }

    public static void ShuffleUpNext()
    {
        if (_upNext.Count < 2) return;
        if (_upNext.Count == 2)
        {
            (_upNext[0], _upNext[1]) = (_upNext[1], _upNext[0]);
            NotifyStateChanged();
            return;
        }
        RandomNumberGenerator.Shuffle(CollectionsMarshal.AsSpan(_upNext));
        NotifyStateChanged();
    }

    public static int DeduplicateUpNext()
    {
        if (_upNext.Count < 2) return 0;
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        int removed = 0;
        for (int i = 0; i < _upNext.Count;)
        {
            string key = !string.IsNullOrWhiteSpace(_upNext[i].TrackGuid) ? _upNext[i].TrackGuid! : _upNext[i].FilePath;
            if (!seen.Add(key))
            {
                _upNext.RemoveAt(i);
                removed++;
            }
            else i++;
        }
        if (removed > 0) NotifyStateChanged();
        return removed;
    }

    public static void ReverseUpNext()
    {
        if (_upNext.Count < 2) return;
        _upNext.Reverse();
        NotifyStateChanged();
    }

    public static void SortUpNext(string mode)
    {
        if (_upNext.Count < 2) return;
        List<TrackItem> sorted = mode switch
        {
            "rating" => [.. _upNext.OrderByDescending(t => t.Rating).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "duration-asc" => [.. _upNext.OrderBy(t => t.DurationSeconds <= 0 ? double.MaxValue : t.DurationSeconds).ThenBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            "title" => [.. _upNext.OrderBy(t => t.DisplayTitle, StringComparer.CurrentCultureIgnoreCase)],
            _ => _upNext
        };
        if (ReferenceEquals(sorted, _upNext)) return;
        _upNext.Clear();
        _upNext.AddRange(sorted);
        NotifyStateChanged();
    }

    public static void ClearHistory()
    {
        if (_history.Count == 0 && _historyEntries.Count == 0) return;
        _history.Clear();
        _historyEntries.Clear();
        NotifyStateChanged();
    }

    public static Task PlayFromUpNextAtAsync(int index)
    {
        if (index < 0 || index >= _upNext.Count) return Task.CompletedTask;
        var item = _upNext[index];
        _upNext.RemoveAt(index);
        NotifyStateChanged();
        return PlayTrackAsync(item);
    }

    /// <summary>3-step A-B Loop toggle: Set A -> Set B (loops A..B) -> Clear.</summary>
    public static void CycleAbLoop()
    {
        if (!CanSeek || Duration <= TimeSpan.Zero) return;
        if (LoopA is null)
            LoopA = Position;
        else if (LoopB is null)
        {
            TimeSpan pos = Position;
            if (pos > LoopA.Value + TimeSpan.FromMilliseconds(250))
                LoopB = pos;
            else
                LoopA = null;
        }
        else
        {
            LoopA = null;
            LoopB = null;
        }
        NotifyStateChanged();
    }

    public static void SetLoopAHere()
    {
        if (!CanSeek || Duration <= TimeSpan.Zero) return;
        LoopA = Position;
        if (LoopB is { } b && b <= LoopA.Value + TimeSpan.FromMilliseconds(250))
            LoopB = null;
        NotifyStateChanged();
    }

    public static void SetLoopBHere()
    {
        if (!CanSeek || Duration <= TimeSpan.Zero) return;
        TimeSpan pos = Position;
        LoopA ??= TimeSpan.Zero;
        if (pos > LoopA.Value + TimeSpan.FromMilliseconds(250))
            LoopB = pos;
        NotifyStateChanged();
    }

    public static void ClearAbLoop()
    {
        if (LoopA is null && LoopB is null) return;
        LoopA = null;
        LoopB = null;
        NotifyStateChanged();
    }

    /// <summary>Sets A or B loop boundary directly at a visual seek-bar timestamp (auto-orders A &lt; B).</summary>
    public static string SetAbPointAt(TimeSpan target)
    {
        if (!CanSeek || Duration <= TimeSpan.Zero) return string.Empty;
        TimeSpan clamped = target < TimeSpan.Zero ? TimeSpan.Zero : (target > Duration ? Duration : target);
        string state;
        if (LoopA is null || LoopB is not null)
        {
            LoopA = clamped;
            LoopB = null;
            state = "A";
        }
        else
        {
            TimeSpan a = LoopA.Value;
            TimeSpan start = clamped < a ? clamped : a;
            TimeSpan end = clamped < a ? a : clamped;
            if (end <= start + TimeSpan.FromMilliseconds(250))
            {
                LoopA = clamped;
                LoopB = null;
                state = "A";
            }
            else
            {
                LoopA = start;
                LoopB = end;
                state = "AB";
            }
        }
        NotifyStateChanged();
        return state;
    }

    /// <summary>Sets both A and B loop boundaries directly (e.g. from two cue bookmarks).</summary>
    public static bool SetAbLoopRange(TimeSpan start, TimeSpan end)
    {
        if (!CanSeek || Duration <= TimeSpan.Zero) return false;
        TimeSpan s = start < TimeSpan.Zero ? TimeSpan.Zero : (start > Duration ? Duration : start);
        TimeSpan e = end < TimeSpan.Zero ? TimeSpan.Zero : (end > Duration ? Duration : end);
        if (e < s) (s, e) = (e, s);
        if (e <= s + TimeSpan.FromMilliseconds(250)) return false;
        LoopA = s;
        LoopB = e;
        NotifyStateChanged();
        return true;
    }

    public static void SetQuickAbLoop(double durationSeconds)
    {
        if (!CanSeek || Duration <= TimeSpan.FromSeconds(1) || durationSeconds <= 0.25) return;
        TimeSpan span = TimeSpan.FromSeconds(durationSeconds);
        TimeSpan start = Position;
        TimeSpan end = start + span;
        if (end > Duration)
        {
            end = Duration;
            start = end > span ? end - span : TimeSpan.Zero;
        }
        if (end <= start + TimeSpan.FromMilliseconds(250)) return;
        LoopA = start;
        LoopB = end;
        NotifyStateChanged();
    }

    public static void NudgeLoopA(double deltaSeconds)
    {
        if (LoopA is not { } a || Duration <= TimeSpan.Zero) return;
        TimeSpan maxA = LoopB is { } b ? b - TimeSpan.FromMilliseconds(250) : Duration - TimeSpan.FromMilliseconds(250);
        TimeSpan next = a + TimeSpan.FromSeconds(deltaSeconds);
        if (next < TimeSpan.Zero) next = TimeSpan.Zero;
        if (next > maxA) next = maxA;
        LoopA = next;
        NotifyStateChanged();
    }

    public static void NudgeLoopB(double deltaSeconds)
    {
        if (LoopB is not { } b || Duration <= TimeSpan.Zero) return;
        TimeSpan minB = (LoopA ?? TimeSpan.Zero) + TimeSpan.FromMilliseconds(250);
        TimeSpan next = b + TimeSpan.FromSeconds(deltaSeconds);
        if (next < minB) next = minB;
        if (next > Duration) next = Duration;
        LoopB = next;
        NotifyStateChanged();
    }

    public static void ScaleAbLoop(double factor)
    {
        if (LoopA is not { } a || LoopB is not { } b || Duration <= TimeSpan.Zero || factor <= 0) return;
        double span = Math.Max(0.25, (b - a).TotalSeconds);
        double nextSpan = Math.Clamp(span * factor, 0.25, Duration.TotalSeconds);
        TimeSpan nextB = a + TimeSpan.FromSeconds(nextSpan);
        if (nextB > Duration) nextB = Duration;
        if (nextB <= a + TimeSpan.FromMilliseconds(250)) return;
        LoopB = nextB;
        NotifyStateChanged();
    }

    public static void ShiftAbLoop(double deltaSeconds)
    {
        if (LoopA is not { } a || LoopB is not { } b || Duration <= TimeSpan.Zero) return;
        TimeSpan span = b - a;
        if (span <= TimeSpan.FromMilliseconds(250)) return;
        TimeSpan nextA = a + TimeSpan.FromSeconds(deltaSeconds);
        if (nextA < TimeSpan.Zero) nextA = TimeSpan.Zero;
        if (nextA + span > Duration) nextA = Duration > span ? Duration - span : TimeSpan.Zero;
        LoopA = nextA;
        LoopB = nextA + span > Duration ? Duration : nextA + span;
        NotifyStateChanged();
    }

    public static void SetSleepTimerMinutes(int? minutes)
    {
        _sleepDeadlineUtc = minutes is > 0 ? DateTimeOffset.UtcNow.AddMinutes(minutes.Value) : null;
        NotifyStateChanged();
    }

    public static float ActiveSleepFadeGain
    {
        get
        {
            if (_sleepDeadlineUtc is not { } dl) return 1.0f;
            double rem = (dl - DateTimeOffset.UtcNow).TotalSeconds;
            if (rem >= 15.0) return 1.0f;
            if (rem <= 0.0) return 0.0f;
            float t = (float)(rem / 15.0);
            return t * t; // Smooth quadratic ear-friendly fade-out over the final 15 seconds
        }
    }

    static void RecordHistory(TrackItem track)
    {
        lock (HistoryLock)
        {
            _history.RemoveAll(t => string.Equals(t.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
            _history.Insert(0, track);
            if (_history.Count > 60) _history.RemoveRange(60, _history.Count - 60);

            _historyEntries.RemoveAll(e => string.Equals(e.Track.FilePath, track.FilePath, StringComparison.OrdinalIgnoreCase));
            _historyEntries.Insert(0, new PlaybackHistoryEntry(track, DateTimeOffset.Now));
            if (_historyEntries.Count > 60) _historyEntries.RemoveRange(60, _historyEntries.Count - 60);
        }
    }

    static int _consecutiveSilentTicks;
    public static int SilenceSkipsPerformed { get; private set; }

    public static void CheckAbLoopTick()
    {
        if (IsPlaying && LoopA is { } a && LoopB is { } b && Position >= b)
            Seek(a);

        // Optional smart dead-silence skipper (bypassed when active stream runs under Infinite loop policy)
        bool isInfiniteLoop = _activeStream is ILoopPolicyStream { ActiveLoopPolicy: LoopPolicyMode.Infinite };
        if (Settings.SkipSilenceEnabled.Value && !isInfiniteLoop && IsPlaying && !IsLoading && Duration.TotalSeconds > 12.0 && LoopA is null)
        {
            if (LastPcmRms < 0.002f)
            {
                _consecutiveSilentTicks++;
                double remaining = (Duration - Position).TotalSeconds;
                // ~25ms per engine tick -> 48 ticks ≈ 1.2s of dead silence near end (< 18s remaining)
                if (_consecutiveSilentTicks >= 48 && remaining is > 0.4 and < 18.0 && Interlocked.CompareExchange(ref _silenceSkipInFlight, 1, 0) == 0)
                {
                    _consecutiveSilentTicks = 0;
                    SilenceSkipsPerformed++;
                    _ = Task.Run(async () =>
                    {
                        try { await NextAsync().ConfigureAwait(false); }
                        finally { Interlocked.Exchange(ref _silenceSkipInFlight, 0); }
                    });
                }
            }
            else
            {
                _consecutiveSilentTicks = 0;
            }
        }
        else
        {
            _consecutiveSilentTicks = 0;
        }

        if (_sleepDeadlineUtc is { } deadline && DateTimeOffset.UtcNow >= deadline)
        {
            _sleepDeadlineUtc = null;
            Stop();
        }
    }

    static void OnActiveStreamEnded(IAudioTrackStream endedStream)
    {
        if (!ReferenceEquals(endedStream, _activeStream)) return;
        if (_stopAfterCurrentTrack)
        {
            _stopAfterCurrentTrack = false;
            Stop();
            return;
        }
        _ = NextAsync();
    }

    static void OnActiveStreamFaulted(IAudioTrackStream faultedStream, Exception ex)
    {
        if (!ReferenceEquals(faultedStream, _activeStream)) return;
        IsPlaying = false;
        LastError = ex.Message;
        Spectrum.Clear();
        Log($"Active stream faulted and paused cleanly: {ex}", isRun: IsLogEnabled);
        NotifyStateChanged();
    }

    static void NotifyStateChanged()
    {
        try { StateChanged?.Invoke(); }
        catch (Exception ex) { Log($"AudioEngine.StateChanged handler failed: {ex.Message}", isRun: IsLogEnabled); }
        Events.MainEvents.NotifyAudioStateChanged();
    }

    /// <summary>
    /// Clean IWaveProvider master mixer that always passes a REAL managed float[] buffer to decoders
    /// (avoiding NAudio WaveBuffer byte[]-as-float[] union casting that causes ArrayTypeMismatchException and P/Invoke corruption).
    /// </summary>
    sealed class MasterMixerPipe : IWaveProvider
    {
        readonly object _streamLock = new();
        IAudioTrackStream? _current;
        IAudioTrackStream? _fadingOut;
        int _crossfadeTotalFrames;
        int _crossfadeRemainingFrames;
        float[] _mixBuf = new float[8192];
        float[] _fadeBuf = new float[8192];
        float[] _speedSrcBuf = new float[16384];
        volatile bool _playing;
        bool _endNotified;
        int _fadeRemainingFrames;
        const int AntiPopFadeFrames = 576; // 12 ms at 48 kHz -> eliminates click/pop on play/seek

        public float Volume { get; set; } = 0.85f;
        public bool IsMuted { get; set; }
        public float PlaybackSpeed { get; set; } = 1.0f;
        public float LastRms { get; private set; }
        public float LastPeak { get; private set; }
        public float ActiveNormalizeGain { get; private set; } = 1.0f;
        public long BadSampleCount { get; private set; }
        public event Action<IAudioTrackStream>? StreamEnded;
        public event Action<IAudioTrackStream, Exception>? StreamFaulted;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

        public void TriggerAntiPopFade()
        {
            lock (_streamLock) _fadeRemainingFrames = AntiPopFadeFrames;
        }

        public IAudioTrackStream? SwapStream(IAudioTrackStream? next, bool playing, float crossfadeSeconds = 0f)
        {
            IAudioTrackStream? toDisposeImmediately = null;
            lock (_streamLock)
            {
                IAudioTrackStream? previous = _current;
                _current = next;
                _playing = playing;
                _endNotified = false;

                if (playing && next is not null && previous is not null && crossfadeSeconds >= 0.25f)
                {
                    // Finish any older fading-out stream before assigning the new outgoing stream
                    toDisposeImmediately = _fadingOut;
                    _fadingOut = previous;
                    _crossfadeTotalFrames = Math.Max(AntiPopFadeFrames, (int)(crossfadeSeconds * AppConstants.MasterSampleRate));
                    _crossfadeRemainingFrames = _crossfadeTotalFrames;
                    _fadeRemainingFrames = 0;
                    return toDisposeImmediately;
                }

                // No crossfade: dispose any active fade-out in background and return previous
                if (_fadingOut is not null)
                {
                    var oldFade = _fadingOut;
                    _fadingOut = null;
                    _crossfadeRemainingFrames = 0;
                    _ = Task.Run(() =>
                    {
                        try { oldFade.Dispose(); }
                        catch (Exception ex) { Log($"Crossfade stream dispose failed: {ex.Message}", isRun: IsLogEnabled); }
                    });
                }

                if (playing) _fadeRemainingFrames = AntiPopFadeFrames;
                ActiveNormalizeGain = 1.0f;
                LastRms = 0f;
                LastPeak = 0f;
                return previous;
            }
        }

        public void SetPlaying(bool playing)
        {
            lock (_streamLock)
            {
                _playing = playing;
                if (playing) { _endNotified = false; _fadeRemainingFrames = AntiPopFadeFrames; }
                else { LastRms = 0f; LastPeak = 0f; }
            }
        }

        public int Read(byte[] buffer, int offset, int count)
        {
            int floatCount = count / sizeof(float);
            int byteCount = floatCount * sizeof(float);

            if (!_playing || floatCount <= 0)
            {
                Array.Clear(buffer, offset, count);
                return count;
            }

            if (_mixBuf.Length < floatCount)
                _mixBuf = new float[floatCount];

            int read = 0;
            IAudioTrackStream? endedStream = null;
            IAudioTrackStream? faultedStream = null;
            IAudioTrackStream? completedFadeStream = null;
            Exception? faultEx = null;

            lock (_streamLock)
            {
                if (_current is not null && !_endNotified)
                {
                    try
                    {
                        float spd = PlaybackSpeed;
                        if (MathF.Abs(spd - 1.0f) < 0.005f)
                        {
                            read = _current.Read(_mixBuf, 0, floatCount);
                        }
                        else
                        {
                            int outFrames = floatCount / 2;
                            int srcFramesNeeded = Math.Max(2, (int)MathF.Ceiling(outFrames * spd) + 1);
                            int srcFloatsNeeded = srcFramesNeeded * 2;
                            if (_speedSrcBuf.Length < srcFloatsNeeded) _speedSrcBuf = new float[srcFloatsNeeded];
                            int srcReadFloats = _current.Read(_speedSrcBuf, 0, srcFloatsNeeded);
                            int srcFramesRead = srcReadFloats / 2;
                            if (srcFramesRead <= 1)
                            {
                                read = 0;
                            }
                            else
                            {
                                int producedFrames = 0;
                                for (int f = 0; f < outFrames; f++)
                                {
                                    float pos = f * spd;
                                    int i0 = (int)pos;
                                    if (i0 >= srcFramesRead - 1) break;
                                    float frac = pos - i0;
                                    int idx0 = i0 * 2;
                                    int idx1 = idx0 + 2;
                                    _mixBuf[f * 2] = _speedSrcBuf[idx0] + (_speedSrcBuf[idx1] - _speedSrcBuf[idx0]) * frac;
                                    _mixBuf[f * 2 + 1] = _speedSrcBuf[idx0 + 1] + (_speedSrcBuf[idx1 + 1] - _speedSrcBuf[idx0 + 1]) * frac;
                                    producedFrames++;
                                }
                                read = producedFrames * 2;
                            }
                        }

                        if ((_current is ILoopPolicyStream lp && lp.HasReachedPolicyEnd) || (read == 0 && _current.IsEnded))
                        {
                            _endNotified = true;
                            _playing = false;
                            endedStream = _current;
                        }
                    }
                    catch (Exception ex)
                    {
                        read = 0;
                        _endNotified = true;
                        _playing = false;
                        faultedStream = _current;
                        faultEx = ex;
                    }
                }

                // Dual-stream seamless crossfade mix (outgoing fades out while incoming fades in)
                if (_fadingOut is not null && _crossfadeRemainingFrames > 0)
                {
                    if (_fadeBuf.Length < floatCount) _fadeBuf = new float[floatCount];
                    int fadeRead = 0;
                    try { fadeRead = _fadingOut.Read(_fadeBuf, 0, floatCount); }
                    catch (Exception ex)
                    {
                        Log($"Crossfade outgoing read failed: {ex.Message}", isRun: IsLogEnabled);
                        fadeRead = 0;
                    }

                    if (fadeRead > 0)
                    {
                        if (fadeRead < floatCount) Array.Clear(_fadeBuf, fadeRead, floatCount - fadeRead);

                        int total = Math.Max(1, _crossfadeTotalFrames);
                        int frames = Math.Max(read, fadeRead) / 2;
                        for (int f = 0; f < frames; f++)
                        {
                            float outGain = _crossfadeRemainingFrames > 0 ? (float)_crossfadeRemainingFrames / total : 0f;
                            float inGain = 1f - outGain;
                            if (_crossfadeRemainingFrames > 0) _crossfadeRemainingFrames--;
                            int idx = f * 2;
                            float rawInL = idx < read ? _mixBuf[idx] : 0f;
                            float rawInR = idx + 1 < read ? _mixBuf[idx + 1] : 0f;
                            float inL = float.IsFinite(rawInL) ? rawInL : 0f;
                            float inR = float.IsFinite(rawInR) ? rawInR : 0f;
                            float outL = float.IsFinite(_fadeBuf[idx]) ? _fadeBuf[idx] : 0f;
                            float outR = float.IsFinite(_fadeBuf[idx + 1]) ? _fadeBuf[idx + 1] : 0f;
                            _mixBuf[idx] = inL * inGain + outL * outGain;
                            _mixBuf[idx + 1] = inR * inGain + outR * outGain;
                        }
                        read = Math.Max(read, fadeRead);
                    }

                    if (_crossfadeRemainingFrames <= 0 || fadeRead == 0)
                    {
                        completedFadeStream = _fadingOut;
                        _fadingOut = null;
                        _crossfadeRemainingFrames = 0;
                    }
                }
            }

            if (completedFadeStream is not null)
                _ = Task.Run(() =>
                {
                    try { completedFadeStream.Dispose(); }
                    catch (Exception ex) { Log($"Completed crossfade stream dispose failed: {ex.Message}", isRun: IsLogEnabled); }
                });

            if (read < floatCount)
                Array.Clear(_mixBuf, read, floatCount - read);

            if (read > 0)
            {
                // Sanitize any NaN/Infinity samples from exotic decoders before DSP/output
                double sumSq = 0;
                float peak = 0f;
                for (int i = 0; i < read; i++)
                {
                    float s = _mixBuf[i];
                    if (!float.IsFinite(s))
                    {
                        s = 0f;
                        _mixBuf[i] = 0f;
                        BadSampleCount++;
                    }
                    float abs = MathF.Abs(s);
                    if (abs > peak) peak = abs;
                    sumSq += s * s;
                }
                LastRms = (float)Math.Sqrt(sumSq / read);
                LastPeak = peak;

                Equalizer.ProcessInterleaved(_mixBuf, 0, read);
                Spectrum.PushInterleavedStereo(_mixBuf, 0, read);
            }

            float normGain = 1.0f;
            if (Settings.AutoNormalizeLoudness.Value && read > 0)
            {
                // Smooth RMS loudness normalizer (target ~ -13 dBFS = 0.22 RMS, gated above noise floor)
                if (LastRms > 0.008f)
                {
                    float desired = Math.Clamp(0.22f / LastRms, 0.35f, 2.8f);
                    float alpha = desired < ActiveNormalizeGain ? 0.09f : 0.022f;
                    ActiveNormalizeGain += (desired - ActiveNormalizeGain) * alpha;
                }
                normGain = ActiveNormalizeGain;
            }
            else
            {
                ActiveNormalizeGain = 1.0f;
            }

            float trackGainDb = CurrentTrack?.GainDb ?? 0f;
            float trackGain = MathF.Abs(trackGainDb) >= 0.05f ? MathF.Pow(10f, Math.Clamp(trackGainDb, -12f, 12f) / 20f) : 1.0f;
            float gain = IsMuted ? 0f : Volume * normGain * trackGain * ActiveSleepFadeGain;
            bool useLimiter = Settings.SoftLimiterEnabled.Value || Settings.AutoNormalizeLoudness.Value || trackGain > 1.02f;
            if (gain == 0f)
            {
                Array.Clear(_mixBuf, 0, floatCount);
            }
            else
            {
                int fadeRem = _fadeRemainingFrames;
                for (int i = 0; i < read; i += 2)
                {
                    float env = 1f;
                    if (fadeRem > 0)
                    {
                        env = 1f - (float)fadeRem / AntiPopFadeFrames;
                        fadeRem--;
                    }
                    float g = gain * env;
                    float l = _mixBuf[i] * g;
                    float r = (i + 1 < read ? _mixBuf[i + 1] : 0f) * g;
                    if (useLimiter)
                    {
                        const float threshold = 0.88f;
                        const float knee = 1f - threshold;
                        float absL = MathF.Abs(l);
                        if (absL > threshold)
                            l = MathF.Sign(l) * (threshold + knee * MathF.Tanh((absL - threshold) / knee));
                        float absR = MathF.Abs(r);
                        if (absR > threshold)
                            r = MathF.Sign(r) * (threshold + knee * MathF.Tanh((absR - threshold) / knee));
                    }
                    else
                    {
                        l = Math.Clamp(l, -1f, 1f);
                        r = Math.Clamp(r, -1f, 1f);
                    }
                    _mixBuf[i] = l;
                    if (i + 1 < read) _mixBuf[i + 1] = r;
                }
                _fadeRemainingFrames = fadeRem;
            }

            Buffer.BlockCopy(_mixBuf, 0, buffer, offset, byteCount);
            if (byteCount < count)
                Array.Clear(buffer, offset + byteCount, count - byteCount);

            if (faultedStream is not null && faultEx is not null)
                Task.Run(() => StreamFaulted?.Invoke(faultedStream, faultEx));
            else if (endedStream is not null)
                Task.Run(() => StreamEnded?.Invoke(endedStream));

            return count;
        }
    }
}
