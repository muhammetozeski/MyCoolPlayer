using System.Globalization;
using System.Runtime.InteropServices;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using NAudio.Wave;
using Polycode.NostalgicPlayer.Kit.Containers;
using Polycode.NostalgicPlayer.Kit.Containers.Flags;
using Polycode.NostalgicPlayer.Kit.Interfaces;
using Polycode.NostalgicPlayer.Kit.Streams;
using Polycode.NostalgicPlayer.Library.Containers;
using Polycode.NostalgicPlayer.Library.Loaders;
using Polycode.NostalgicPlayer.Library.Players;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>
/// Pure C# in-process Amiga synthesizer module decoder backed by NostalgicPlayer Release assemblies
/// (<c>.fc13</c>, <c>.fc14</c>, <c>.fc</c>, <c>.bp</c>, <c>.bp2</c>, <c>.bp3</c>, and extensible to future
/// Amiga agents). Streams native 48 kHz 32-bit integer PCM directly to float32 in RAM with instant 3-second
/// snapshot seeking, real-time channel mute/solo, Amiga 500 LED filter &amp; stereo crossfeed presets, live
/// <see cref="IChannelChangeVisualAgent"/> telemetry, and <see cref="WavetableVisualBlock"/> waveforms.
/// </summary>
public sealed class NostalgicModuleStream :
    IAudioTrackStream,
    IRichCultureMetadata,
    IChipHardwareOptions,
    IChipChannelStream,
    ILoopPolicyStream,
    IMathWaveTelemetry
{
    const bool IsLogEnabled = true;
    const int MaxReadFrames = 4096;
    const float InvInt32 = 1.0f / 2147483648.0f;

    static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    struct ChannelTelemetryState
    {
        public bool Enabled;
        public bool Muted;
        public short SampleNumber;
        public sbyte Octave;
        public sbyte Note;
        public ushort Volume;
        public uint Frequency;
        public long LastUpdateTicks;
    }

    sealed class ChannelTelemetryListener : IChannelChangeVisualAgent
    {
        readonly object _telemetryLock = new();
        ChannelTelemetryState[] _states = [];
        uint[][]? _noteFrequencies;

        public void InitVisual(int channels, int virtualChannels, SpeakerFlag speakersToShow)
        {
            lock (_telemetryLock)
            {
                int count = Math.Max(channels, virtualChannels);
                _states = new ChannelTelemetryState[Math.Max(1, count)];
                for (int i = 0; i < _states.Length; i++)
                {
                    _states[i].Enabled = true;
                    _states[i].SampleNumber = -1;
                    _states[i].Octave = -1;
                    _states[i].Note = -1;
                }
            }
        }

        public void SetNoteFrequencies(uint[][] noteFrequencies)
        {
            lock (_telemetryLock)
            {
                _noteFrequencies = noteFrequencies;
            }
        }

        public void ChannelsChanged(ChannelChanged[] channelChanged)
        {
            if (channelChanged is null || channelChanged.Length == 0) return;

            long nowTicks = Environment.TickCount64;
            lock (_telemetryLock)
            {
                if (_states.Length < channelChanged.Length)
                    Array.Resize(ref _states, channelChanged.Length);

                for (int i = 0; i < channelChanged.Length; i++)
                {
                    ChannelChanged ch = channelChanged[i];
                    if (ch is null) continue;

                    ref ChannelTelemetryState st = ref _states[i];
                    st.Enabled = ch.Enabled;
                    st.Muted = ch.Muted;
                    if (ch.SampleNumber >= 0) st.SampleNumber = ch.SampleNumber;
                    if (ch.Octave >= 0) st.Octave = ch.Octave;
                    if (ch.Note >= 0) st.Note = ch.Note;
                    if (ch.Volume.HasValue) st.Volume = ch.Volume.Value;
                    if (ch.Frequency.HasValue) st.Frequency = ch.Frequency.Value;
                    if (ch.NoteKicked || ch.Volume.HasValue || ch.Frequency.HasValue)
                        st.LastUpdateTicks = nowTicks;
                }
            }
        }

        public void CleanupVisual()
        {
            lock (_telemetryLock)
            {
                Array.Clear(_states);
            }
        }

        public void SetPauseState(bool paused) { }

        public ChannelTelemetryState[] Snapshot()
        {
            lock (_telemetryLock)
            {
                return [.. _states];
            }
        }

        public string ResolveNoteText(in ChannelTelemetryState state)
        {
            if (state.Note >= 0 && state.Note < 12 && state.Octave >= 0)
                return $"{NoteNames[state.Note]}-{state.Octave}";

            if (state.Frequency == 0) return string.Empty;

            uint[][]? table;
            lock (_telemetryLock)
            {
                table = _noteFrequencies;
            }

            if (table is not null && state.SampleNumber >= 0 && state.SampleNumber < table.Length)
            {
                uint[]? freqs = table[state.SampleNumber];
                if (freqs is { Length: > 0 })
                {
                    int bestIdx = -1;
                    uint bestDiff = uint.MaxValue;
                    for (int n = 0; n < freqs.Length; n++)
                    {
                        if (freqs[n] == 0) continue;
                        uint diff = freqs[n] > state.Frequency ? freqs[n] - state.Frequency : state.Frequency - freqs[n];
                        if (diff < bestDiff)
                        {
                            bestDiff = diff;
                            bestIdx = n;
                        }
                    }

                    if (bestIdx >= 0)
                        return $"{NoteNames[bestIdx % 12]}-{bestIdx / 12}";
                }
            }

            return $"{state.Frequency} Hz";
        }
    }

    readonly object _sync = new();
    readonly LoopPolicyController _loopController = new(AppConstants.MasterSampleRate, naturallyLoops: true);
    readonly ChipChannelScopeMixer _channelMixer;
    readonly MemoryPullOutputAgent _outputAgent = new(AppConstants.MasterSampleRate, MaxReadFrames);
    readonly ChannelTelemetryListener _visualAgent = new();
    readonly MixerConfiguration _mixerConfig;

    readonly string _filePath;
    readonly string _formatKey;
    readonly long _originalFileBytes;

    Loader? _loader;
    IModulePlayer? _player;
    string? _stagedTempDir;
    ModuleInfoStatic? _staticInfo;
    SampleInfo[] _samples = [];
    int[] _synthSampleIndices = [];
    SubsongInfo[] _subsongs = [];

    int _channelCount;
    int _subsongCount;
    int _currentSubsong;
    TimeSpan _duration;
    long _framesPlayed;
    byte[] _pcm32Scratch = new byte[MaxReadFrames * AppConstants.MasterChannels * sizeof(int)];
    bool _visualRegistered;
    bool _disposed;
    volatile bool _ended;

    // Hardware options state
    bool _amigaLedFilter = true;
    int _stereoSeparation = 80;
    bool _linearInterpolation;

    /// <summary>Output IEEE float stereo 48 kHz wave format.</summary>
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

    /// <summary>Display name of the active NostalgicPlayer Amiga module engine.</summary>
    public string DecoderName => $"NostalgicPlayer ({_staticInfo?.Format ?? _formatKey.ToUpperInvariant()})";

    /// <summary>Exact loop-aware track duration calculated by NostalgicPlayer on load.</summary>
    public TimeSpan Duration => _duration;

    /// <summary>Current playback position within the module.</summary>
    public TimeSpan Position
    {
        get
        {
            long frames = Interlocked.Read(ref _framesPlayed);
            TimeSpan raw = TimeSpan.FromSeconds((double)frames / AppConstants.MasterSampleRate);
            return _duration > TimeSpan.Zero && _loopController.ActiveLoopPolicy == LoopPolicyMode.PlayOnce && raw > _duration
                ? _duration
                : raw;
        }
    }

    /// <summary>True when NostalgicPlayer generated 3-second seek snapshots for this module.</summary>
    public bool CanSeek => _staticInfo?.CanChangePosition == true && (_player?.PlayingModuleInformation?.SongLength ?? 0) > 0;

    /// <summary>True once playback has reached end-of-policy.</summary>
    public bool IsEnded => _ended;

    /// <summary>Embedded module comment or instrument summary.</summary>
    public string? EmbeddedComment { get; }

    /// <summary>Number of subsongs inside the module.</summary>
    public int SubsongCount => _subsongCount;

    /// <summary>Zero-based index of the currently active subsong.</summary>
    public int CurrentSubsong => _currentSubsong;

    #region ILoopPolicyStream Properties

    /// <summary>Amiga synthesis tracker modules naturally loop back to their restart point.</summary>
    public bool NaturallyLoops => true;

    /// <summary>Intro duration preceding loop restart if known.</summary>
    public TimeSpan? IntroDuration => null;

    /// <summary>Duration of one complete module pass.</summary>
    public TimeSpan? LoopDuration => _duration > TimeSpan.Zero ? _duration : null;

    /// <summary>No embedded fade duration in Future Composer / SoundMon headers.</summary>
    public TimeSpan? EmbeddedFadeDuration => null;

    /// <summary>Number of completed loop iterations.</summary>
    public int CompletedLoops => _loopController.CompletedLoops;

    /// <summary>True while executing the software fade-out tail.</summary>
    public bool IsFadingOut => _loopController.IsFadingOut;

    /// <summary>Active loop termination policy mode.</summary>
    public LoopPolicyMode ActiveLoopPolicy => _loopController.ActiveLoopPolicy;

    /// <summary>True once playback has terminated under the active loop policy.</summary>
    public bool HasReachedPolicyEnd => _ended || _loopController.HasReachedPolicyEnd;

    /// <summary>Localized human-readable loop status badge.</summary>
    public string LoopStatusBadge => _loopController.LoopStatusBadge;

    #endregion

    #region IChipChannelStream Properties

    /// <summary>Count of currently unmuted Amiga Paula hardware channels.</summary>
    public int ActiveVoiceCount
    {
        get
        {
            lock (_sync)
            {
                return _channelMixer.AudibleChannelCount;
            }
        }
    }

    /// <summary>False because NostalgicPlayer MixerNormal outputs stereo Paula mix rather than dry per-channel rings.</summary>
    public bool SupportsPerChannelScope => false;

    /// <summary>Nominal sample rate for channel metadata (48 kHz).</summary>
    public int ScopeSampleRate => AppConstants.MasterSampleRate;

    #endregion

    /// <summary>Opens an Amiga synthesis module (.fc13, .fc14, .fc, .bp, .bp2, .bp3) in-process via NostalgicPlayer.</summary>
    /// <param name="filePath">Absolute path to the module file.</param>
    public NostalgicModuleStream(string filePath)
    {
        _filePath = filePath;
        _formatKey = Path.GetExtension(filePath).ToLowerInvariant().TrimStart('.');
        _originalFileBytes = new FileInfo(filePath).Length;

        _mixerConfig = new MixerConfiguration
        {
            EnableAmigaFilter = _amigaLedFilter,
            StereoSeparator = _stereoSeparation,
            InterpolationMode = InterpolationMode.None
        };

        try
        {
            _loader = NostalgicRuntime.CreateLoader();
            if (!_loader.Load(filePath, out string loadErr))
            {
                try
                {
                    Log($"NostalgicPlayer direct load failed for '{Path.GetFileName(filePath)}' ({loadErr}); retrying Tier 2 staged companion copy.", isRun: IsLogEnabled);
                    var (stagedPath, stageDir) = AudioDecoderFactory.StageFileWithCompanionsForNativeOpen(filePath);
                    _stagedTempDir = stageDir;
                    if (!_loader.Load(stagedPath, out string stagedErr))
                    {
                        AudioDecoderFactory.TryCleanStagePath(_stagedTempDir, isDirectory: true);
                        _stagedTempDir = null;
                        throw new InvalidDataException($"NostalgicPlayer could not load '{Path.GetFileName(filePath)}': {loadErr} | staged: {stagedErr}");
                    }
                }
                catch (Exception stageEx) when (stageEx is not InvalidDataException)
                {
                    AudioDecoderFactory.TryCleanStagePath(_stagedTempDir, isDirectory: true);
                    _stagedTempDir = null;
                    throw new InvalidDataException($"NostalgicPlayer could not load '{Path.GetFileName(filePath)}': {loadErr} (staging failed: {stageEx.Message})", stageEx);
                }
            }

            if (_loader.Player is not IModulePlayer modulePlayer)
                throw new InvalidDataException($"NostalgicPlayer loaded '{Path.GetFileName(filePath)}' with unsupported player type.");

            _player = modulePlayer;

            NostalgicRuntime.AgentManager.RegisterVisualAgent(_visualAgent);
            _visualRegistered = true;

            var playerCfg = new PlayerConfiguration(_outputAgent, _loader, SurroundMode.None, false, _mixerConfig);
            if (!_player.InitPlayer(playerCfg, out string initErr))
                throw new InvalidOperationException($"NostalgicPlayer InitPlayer failed for '{Path.GetFileName(filePath)}': {initErr}");

            if (!_player.SelectSong(-1, out string songErr))
                throw new InvalidOperationException($"NostalgicPlayer SelectSong failed for '{Path.GetFileName(filePath)}': {songErr}");

            _staticInfo = _player.StaticModuleInformation;
            _channelCount = Math.Max(1, _staticInfo?.Channels ?? 4);
            _subsongCount = Math.Max(1, _staticInfo?.MaxSongNumber ?? 1);
            _currentSubsong = Math.Clamp(_player.PlayingModuleInformation?.CurrentSong ?? 0, 0, _subsongCount - 1);
            _duration = _player.PlayingModuleInformation?.SongTotalTime ?? TimeSpan.Zero;
            if (_duration <= TimeSpan.Zero) _duration = TimeSpan.FromMinutes(3);

            _samples = _staticInfo?.Samples ?? [];
            List<int> synthIndices = [];
            for (int i = 0; i < _samples.Length; i++)
            {
                if (_samples[i].Type is SampleInfo.SampleType.Synthesis or SampleInfo.SampleType.Hybrid
                    && _samples[i].Sample is sbyte[] { Length: >= 4 })
                {
                    synthIndices.Add(i);
                }
            }
            _synthSampleIndices = [.. synthIndices];

            _subsongs = new SubsongInfo[_subsongCount];
            for (int i = 0; i < _subsongCount; i++)
            {
                string subLabel = _subsongCount == 1 && !string.IsNullOrWhiteSpace(_staticInfo?.Title)
                    ? _staticInfo.Title
                    : $"Subsong #{i + 1}";
                _subsongs[i] = new SubsongInfo(i, subLabel, i == _currentSubsong ? _duration : TimeSpan.Zero);
            }

            if (_staticInfo?.Comment is { Length: > 0 })
                EmbeddedComment = string.Join(Environment.NewLine, _staticInfo.Comment).Trim();

            _channelMixer = new ChipChannelScopeMixer(_channelCount, AppConstants.MasterSampleRate, enableScope: false);
            _loopController.ConfigureTrack(naturallyLoops: true);
            _loopController.ApplyPolicy(new LoopPolicyConfig(LoopPolicyMode.PlayOnce));

            if (!_player.StartPlaying(_loader, out string playErr, _mixerConfig))
                throw new InvalidOperationException($"NostalgicPlayer StartPlaying failed for '{Path.GetFileName(filePath)}': {playErr}");

            if (_outputAgent.Stream is null)
                throw new InvalidOperationException($"NostalgicPlayer did not attach an output SoundStream for '{Path.GetFileName(filePath)}'.");
        }
        catch
        {
            CleanupResourcesSafe();
            throw;
        }
    }

    void ApplyChannelMutesLocked()
    {
        if (_player is null) return;
        int limit = Math.Min(_channelCount, _mixerConfig.ChannelsEnabled.Length);
        for (int i = 0; i < limit; i++)
            _mixerConfig.ChannelsEnabled[i] = _channelMixer.IsAudible(i);
        _player.ChangeMixerSettings(_mixerConfig);
    }

    /// <summary>Switches playback to another subsong inside the Amiga module.</summary>
    /// <param name="index">Zero-based subsong index.</param>
    /// <returns>True when switched cleanly.</returns>
    public bool SelectSubsong(int index)
    {
        lock (_sync)
        {
            if (_disposed || _player is null || _loader is null || _subsongCount <= 1) return false;
            int target = Math.Clamp(index, 0, _subsongCount - 1);

            _player.StopPlaying(stopOutputAgent: true);
            if (!_player.SelectSong(target, out string songErr))
            {
                Log($"NostalgicModuleStream SelectSong({target}) failed: {songErr}", isRun: IsLogEnabled);
                return false;
            }

            _currentSubsong = target;
            _duration = _player.PlayingModuleInformation?.SongTotalTime ?? _duration;
            Interlocked.Exchange(ref _framesPlayed, 0);
            _loopController.ApplyPolicy(_loopController.Config);
            _ended = false;

            if (!_player.StartPlaying(_loader, out string playErr, _mixerConfig))
            {
                Log($"NostalgicModuleStream StartPlaying after SelectSong({target}) failed: {playErr}", isRun: IsLogEnabled);
                return false;
            }

            return true;
        }
    }

    #region ILoopPolicyStream Implementation

    /// <summary>Applies a loop policy (PlayOnce, SmartFadeOut, or Infinite) to module playback.</summary>
    /// <param name="config">Loop policy configuration.</param>
    public void ApplyLoopPolicy(LoopPolicyConfig config)
    {
        lock (_sync)
        {
            if (_disposed) return;
            _loopController.ApplyPolicy(config);
            _ended = false;
        }
    }

    #endregion

    #region Audio Streaming & Seek

    /// <summary>Pulls native 48 kHz 32-bit integer stereo PCM from NostalgicPlayer and converts directly to float32.</summary>
    /// <param name="buffer">Destination interleaved stereo float buffer.</param>
    /// <param name="offset">Start offset in <paramref name="buffer"/>.</param>
    /// <param name="count">Number of stereo float samples requested.</param>
    /// <returns>Number of stereo float samples written.</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_disposed || _ended || _outputAgent.Stream is not SoundStream stream) return 0;

            count &= ~1;
            int requestedFrames = count / 2;
            if (requestedFrames <= 0) return 0;

            int totalFramesRead = 0;
            while (totalFramesRead < requestedFrames)
            {
                int chunkFrames = Math.Min(MaxReadFrames, requestedFrames - totalFramesRead);
                int requiredBytes = chunkFrames * AppConstants.MasterChannels * sizeof(int);
                if (_pcm32Scratch.Length < requiredBytes)
                    _pcm32Scratch = new byte[requiredBytes];

                int framesRead = stream.Read(_pcm32Scratch, 0, chunkFrames);
                if (framesRead <= 0)
                {
                    _ended = true;
                    break;
                }

                ReadOnlySpan<int> pcm32 = MemoryMarshal.Cast<byte, int>(
                    _pcm32Scratch.AsSpan(0, framesRead * AppConstants.MasterChannels * sizeof(int)));
                int dstBase = offset + totalFramesRead * 2;
                int sampleCount = framesRead * 2;
                for (int i = 0; i < sampleCount; i++)
                    buffer[dstBase + i] = pcm32[i] * InvInt32;

                totalFramesRead += framesRead;

                if (stream.HasEndReached)
                {
                    if (_loopController.ShouldLoop)
                    {
                        _loopController.NotifyLoopCompleted();
                    }
                    else
                    {
                        _loopController.MarkEnded();
                        _ended = true;
                        break;
                    }
                }
            }

            if (totalFramesRead > 0)
            {
                Interlocked.Add(ref _framesPlayed, totalFramesRead);
                _loopController.AdvanceFrames(totalFramesRead);
                if (_loopController.ApplyFade(buffer.AsSpan(offset, totalFramesRead * 2), totalFramesRead))
                    _ended = true;
            }

            return totalFramesRead * 2;
        }
    }

    /// <summary>Seeks instantaneously using NostalgicPlayer's pre-computed 3-second position snapshots.</summary>
    /// <param name="position">Target timeline timestamp.</param>
    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            if (_disposed || _player is null || !CanSeek) return;

            int songLength = _player.PlayingModuleInformation?.SongLength ?? 0;
            if (songLength <= 0) return;

            double clampedSec = Math.Clamp(position.TotalSeconds, 0.0, Math.Max(0.0, _duration.TotalSeconds));
            int snapshotIndex = Math.Clamp(
                (int)(clampedSec / IDuration.NumberOfSecondsBetweenEachSnapshot),
                0,
                songLength - 1);

            _player.SetSongPosition(snapshotIndex);
            double snappedSec = snapshotIndex * IDuration.NumberOfSecondsBetweenEachSnapshot;
            Interlocked.Exchange(ref _framesPlayed, (long)(snappedSec * AppConstants.MasterSampleRate));
            _loopController.ResetOnSeek(TimeSpan.FromSeconds(snappedSec));
            _ended = false;
        }
    }

    #endregion

    #region IChipChannelStream & Legacy Channel Controls

    /// <summary>Returns live Amiga Paula channel snapshots driven by NostalgicPlayer's channel-change telemetry.</summary>
    /// <returns>Ordered list of channel descriptors.</returns>
    public IReadOnlyList<ChipChannelInfo> GetChipChannels()
    {
        lock (_sync)
        {
            if (_disposed) return [];

            ChannelTelemetryState[] states = _visualAgent.Snapshot();
            ChipChannelInfo[] channels = new ChipChannelInfo[_channelCount];
            long nowTicks = Environment.TickCount64;

            for (int i = 0; i < _channelCount; i++)
            {
                bool audible = _channelMixer.IsAudible(i);
                bool isLeftPaula = (i % 4) is 0 or 3;
                float vuL = 0f;
                float vuR = 0f;
                string noteText = string.Empty;
                float freqHz = 0f;
                string badge = "Paula";

                if (i < states.Length)
                {
                    ChannelTelemetryState st = states[i];
                    long ageMs = Math.Max(0, nowTicks - st.LastUpdateTicks);
                    float decay = ageMs > 450 ? Math.Max(0f, 1f - (ageMs - 450) / 800f) : 1f;
                    float level = audible && !st.Muted ? Math.Clamp((st.Volume / 256f) * decay, 0f, 1f) : 0f;
                    float cross = (100 - _stereoSeparation) * 0.005f;
                    vuL = isLeftPaula ? level : level * cross;
                    vuR = isLeftPaula ? level * cross : level;
                    noteText = _visualAgent.ResolveNoteText(st);
                    freqHz = st.Frequency;

                    if (st.SampleNumber >= 0 && st.SampleNumber < _samples.Length)
                    {
                        badge = _samples[st.SampleNumber].Type switch
                        {
                            SampleInfo.SampleType.Synthesis => "Synth",
                            SampleInfo.SampleType.Hybrid => "Hybrid",
                            _ => "Paula"
                        };
                    }
                }

                channels[i] = new ChipChannelInfo(
                    Index: i,
                    Name: $"Paula Ch {i + 1}",
                    Group: isLeftPaula ? "Amiga Left" : "Amiga Right",
                    HardwareBadge: badge,
                    Muted: !audible,
                    Soloed: _channelMixer.IsSoloed(i),
                    VuLeft: vuL,
                    VuRight: vuR,
                    ActiveNoteText: noteText,
                    FrequencyHz: freqHz);
            }

            return channels;
        }
    }

    /// <summary>Mutes or unmutes one Amiga Paula channel in real time.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public void SetChipChannelMute(int channelIndex, bool muted)
    {
        lock (_sync)
        {
            if (_disposed || !_channelMixer.SetMute(channelIndex, muted)) return;
            ApplyChannelMutesLocked();
        }
    }

    /// <summary>Toggles solo isolation on one Amiga channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    public void ToggleChipChannelSolo(int channelIndex) => SoloChannel(channelIndex);

    /// <summary>Inverts mute state across all Amiga channels.</summary>
    public void InvertChipChannelMute() => InvertChannelMutes();

    /// <summary>Unmutes all Amiga channels.</summary>
    public void ResetChipChannelMutes() => UnmuteAllChannels();

    /// <summary>Returns 0 because NostalgicPlayer MixerNormal produces mixed stereo output.</summary>
    /// <param name="channelIndex">Channel index.</param>
    /// <param name="destination">Destination span.</param>
    /// <returns>Always 0.</returns>
    public int CopyChannelScope(int channelIndex, Span<float> destination) => 0;

    /// <summary>Toggles mute state on one Amiga channel.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True when updated.</returns>
    public bool ToggleChannelMute(int channel)
    {
        lock (_sync)
        {
            if (_disposed || !_channelMixer.ToggleMute(channel)) return false;
            ApplyChannelMutesLocked();
            return true;
        }
    }

    /// <summary>Solos or unsolos one Amiga channel.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True when updated.</returns>
    public bool SoloChannel(int channel)
    {
        lock (_sync)
        {
            if (_disposed || !_channelMixer.ToggleSolo(channel)) return false;
            ApplyChannelMutesLocked();
            return true;
        }
    }

    /// <summary>Inverts mute state across every Amiga channel.</summary>
    /// <returns>True when updated.</returns>
    public bool InvertChannelMutes()
    {
        lock (_sync)
        {
            if (_disposed || !_channelMixer.InvertMutes()) return false;
            ApplyChannelMutesLocked();
            return true;
        }
    }

    /// <summary>Applies a mute predicate across all Amiga channels.</summary>
    /// <param name="shouldMute">Predicate receiving channel index and total channel count.</param>
    /// <returns>True when updated.</returns>
    public bool SetChannelMuteMask(Func<int, int, bool> shouldMute)
    {
        lock (_sync)
        {
            if (_disposed || !_channelMixer.SetMuteMask(shouldMute)) return false;
            ApplyChannelMutesLocked();
            return true;
        }
    }

    /// <summary>Unmutes every Amiga channel.</summary>
    public void UnmuteAllChannels()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _channelMixer.ResetMutes();
            ApplyChannelMutesLocked();
        }
    }

    #endregion

    #region IChipHardwareOptions Implementation

    /// <summary>Stable hardware persistence scope key for NostalgicPlayer Amiga options.</summary>
    public string HardwareScopeKey => "nostalgic_amiga";

    /// <summary>Returns one-click Amiga acoustic presets (Amiga 500 LED, Amiga Crossfeed, Studio Mono).</summary>
    /// <returns>Ordered list of Amiga hardware presets.</returns>
    public IReadOnlyList<HardwarePresetSpec> GetHardwarePresets() =>
    [
        new(
            Id: "amiga500_led",
            Label: "Amiga 500 LED",
            Description: "Authentic 1987 Amiga 500 hardware 3.3 kHz LED low-pass filter with classic wide Paula L-R-R-L panning.",
            Values: new Dictionary<string, string>
            {
                ["amiga_led_filter"] = "true",
                ["stereo_separation"] = "100",
                ["interpolation"] = "false"
            }),
        new(
            Id: "amiga_crossfeed",
            Label: "Amiga Crossfeed",
            Description: "Headphone-friendly 70% Paula stereo crossfeed with crisp LED filter bypass.",
            Values: new Dictionary<string, string>
            {
                ["amiga_led_filter"] = "false",
                ["stereo_separation"] = "70",
                ["interpolation"] = "true"
            }),
        new(
            Id: "studio_mono",
            Label: "Studio Mono",
            Description: "Centered 0% stereo separation (mono monitor sum) with linear resampling enabled.",
            Values: new Dictionary<string, string>
            {
                ["amiga_led_filter"] = "false",
                ["stereo_separation"] = "0",
                ["interpolation"] = "true"
            })
    ];

    /// <summary>Returns real-time Amiga hardware options (Paula LED filter, stereo crossfeed, interpolation).</summary>
    /// <returns>Ordered hardware option specifications.</returns>
    public IReadOnlyList<HardwareOptionSpec> GetHardwareOptions()
    {
        lock (_sync)
        {
            return
            [
                new HardwareOptionSpec(
                    Id: "amiga_led_filter",
                    Label: "Amiga 500 LED Filter",
                    Description: "Emulates the Amiga 500 hardware analog low-pass filter controlled by the power LED circuit.",
                    Group: "Filter",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _amigaLedFilter ? "true" : "false",
                    RequiresRestart: false),
                new HardwareOptionSpec(
                    Id: "stereo_separation",
                    Label: "Paula Stereo Separation",
                    Description: "Controls L-R-R-L crossfeed from 0% (Mono) through 70% (Headphones) to 100% (Hard Amiga Stereo).",
                    Group: "Stereo",
                    Unit: "%",
                    Kind: HardwareOptionKind.Range,
                    Min: 0,
                    Max: 100,
                    Step: 5,
                    CurrentValue: _stereoSeparation.ToString(CultureInfo.InvariantCulture),
                    RequiresRestart: false),
                new HardwareOptionSpec(
                    Id: "interpolation",
                    Label: "Linear Resampling",
                    Description: "Smooths Paula stair-step aliasing on low-rate synthesis wavetables (off = raw authentic Paula).",
                    Group: "Filter",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _linearInterpolation ? "true" : "false",
                    RequiresRestart: false)
            ];
        }
    }

    /// <summary>Applies a hardware option update immediately to the running NostalgicPlayer mixer.</summary>
    /// <param name="optionId">Hardware option identifier.</param>
    /// <param name="value">Invariant string value.</param>
    /// <returns>True when applied cleanly.</returns>
    public bool ApplyHardwareOption(string optionId, string value)
    {
        lock (_sync)
        {
            if (_disposed || _player is null) return false;

            switch (optionId)
            {
                case "amiga_led_filter":
                    if (!bool.TryParse(value, out bool led)) return false;
                    _amigaLedFilter = led;
                    _mixerConfig.EnableAmigaFilter = led;
                    _player.ChangeMixerSettings(_mixerConfig);
                    return true;

                case "stereo_separation":
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double sep)) return false;
                    _stereoSeparation = Math.Clamp((int)Math.Round(sep), 0, 100);
                    _mixerConfig.StereoSeparator = _stereoSeparation;
                    _player.ChangeMixerSettings(_mixerConfig);
                    return true;

                case "interpolation":
                    if (!bool.TryParse(value, out bool interp)) return false;
                    _linearInterpolation = interp;
                    _mixerConfig.InterpolationMode = interp ? InterpolationMode.Always : InterpolationMode.None;
                    _player.ChangeMixerSettings(_mixerConfig);
                    return true;

                default:
                    return false;
            }
        }
    }

    #endregion

    #region IRichCultureMetadata & IMathWaveTelemetry Implementations

    /// <summary>Returns rich Amiga synthesis module metadata including wavetable count, converter info, and sample notes.</summary>
    /// <returns>Immutable rich culture snapshot.</returns>
    public RichCultureSnapshot GetCultureMetadata()
    {
        lock (_sync)
        {
            string formatName = _staticInfo?.Format ?? _formatKey.ToUpperInvariant();
            string playerName = _staticInfo?.PlayerName ?? "NostalgicPlayer";
            string title = _staticInfo?.Title ?? string.Empty;
            string author = _staticInfo?.Author ?? string.Empty;

            List<CultureField> fields =
            [
                new("Format", formatName, "Format"),
                new("Player Engine", playerName, "Engine"),
                new("Hardware", $"Amiga Paula · {_channelCount} Channels", "Hardware"),
                new("Samples / Instruments", _samples.Length.ToString(CultureInfo.InvariantCulture), "Synthesis"),
                new("Synthesis Wavetables", _synthSampleIndices.Length.ToString(CultureInfo.InvariantCulture), "Synthesis")
            ];

            if (_staticInfo?.ConverterAgentInfo is { } conv)
                fields.Add(new CultureField("In-Memory Converter", conv.TypeName, "Format"));

            if (_player?.PlayingModuleInformation?.ModuleInformation is { Length: > 0 } modInfo)
            {
                foreach (string line in modInfo)
                {
                    int tab = line.IndexOf('\t');
                    if (tab > 0 && tab < line.Length - 1)
                        fields.Add(new CultureField(line[..tab].Trim(), line[(tab + 1)..].Trim(), "Module Info", Monospace: true));
                }
            }

            List<string> notes = [];
            if (_staticInfo?.Comment is { Length: > 0 })
                notes.AddRange(_staticInfo.Comment.Where(static l => !string.IsNullOrWhiteSpace(l)));

            List<string> sampleNames = [];
            for (int i = 0; i < _samples.Length; i++)
            {
                string name = _samples[i].Name?.Trim() ?? string.Empty;
                if (!string.IsNullOrEmpty(name))
                    sampleNames.Add($"{i + 1:D2}: {name}");
            }
            if (notes.Count == 0 && sampleNames.Count > 0)
                notes.AddRange(sampleNames);

            List<CultureSection> sections = [];
            if (sampleNames.Count > 0)
                sections.Add(new CultureSection($"Instruments & Wavetables ({sampleNames.Count})", CultureSectionKind.List, Lines: sampleNames));

            const int pcmBytesPerSec = AppConstants.MasterSampleRate * AppConstants.MasterChannels * 2;
            long unpackedBytes = _staticInfo is { ModuleSize: > 0 } ? _staticInfo.ModuleSize : _originalFileBytes;
            var compression = new CompressionStats(_originalFileBytes, unpackedBytes, _duration, pcmBytesPerSec);

            return new RichCultureSnapshot(
                FormatKey: _formatKey,
                Title: title,
                Artist: author,
                OriginalFileBytes: _originalFileBytes,
                DecodedPcmBytesPerSecond: pcmBytesPerSec,
                Compression: compression,
                Subsongs: _subsongs,
                DemosceneNotes: notes,
                Fields: fields,
                Sections: sections);
        }
    }

    /// <summary>Captures live Amiga channel telemetry and <see cref="WavetableVisualBlock"/> waveforms (FC13/FC14 &amp; SoundMon).</summary>
    /// <returns>Telemetry snapshot or null when disposed.</returns>
    public MathWaveTelemetrySnapshot? GetMathWaveTelemetry()
    {
        lock (_sync)
        {
            if (_disposed) return null;

            ChannelTelemetryState[] states = _visualAgent.Snapshot();
            List<IReadOnlyList<string>> rows = new(_channelCount);
            List<TelemetryVisualBlock> visualBlocks = [];
            HashSet<int> shownWavetables = [];

            for (int i = 0; i < _channelCount; i++)
            {
                bool audible = _channelMixer.IsAudible(i);
                string noteText = "---";
                string sampleLabel = "--";
                string freqLabel = "0 Hz";
                string volLabel = "0%";
                int activeSampleIdx = -1;

                if (i < states.Length)
                {
                    ChannelTelemetryState st = states[i];
                    noteText = _visualAgent.ResolveNoteText(st);
                    if (string.IsNullOrEmpty(noteText)) noteText = "---";
                    activeSampleIdx = st.SampleNumber;
                    sampleLabel = st.SampleNumber >= 0 ? $"#{st.SampleNumber + 1:D2}" : "--";
                    freqLabel = $"{st.Frequency} Hz";
                    volLabel = audible ? $"{Math.Clamp(st.Volume * 100 / 256, 0, 100)}%" : "0%";
                }

                rows.Add(
                [
                    $"Ch {i + 1}",
                    noteText,
                    sampleLabel,
                    freqLabel,
                    volLabel,
                    audible ? "ON" : "MUTE"
                ]);

                if (activeSampleIdx >= 0 && activeSampleIdx < _samples.Length && shownWavetables.Count < 4)
                {
                    SampleInfo sInfo = _samples[activeSampleIdx];
                    if (sInfo.Type is SampleInfo.SampleType.Synthesis or SampleInfo.SampleType.Hybrid
                        && sInfo.Sample is sbyte[] rawWave
                        && rawWave.Length >= 4
                        && shownWavetables.Add(activeSampleIdx))
                    {
                        visualBlocks.Add(BuildWavetableBlock($"Ch {i + 1} · Wave #{activeSampleIdx + 1:D2}", sInfo, rawWave));
                    }
                }
            }

            // Fill up to 4 blocks with the module's synthesis wavetables (FC13/FC14 47-80 tables, SoundMon 32B tables)
            for (int k = 0; k < _synthSampleIndices.Length && visualBlocks.Count < 4; k++)
            {
                int idx = _synthSampleIndices[k];
                if (!shownWavetables.Add(idx)) continue;
                SampleInfo sInfo = _samples[idx];
                if (sInfo.Sample is sbyte[] rawWave && rawWave.Length >= 4)
                    visualBlocks.Add(BuildWavetableBlock($"Synth Wave #{idx + 1:D2}", sInfo, rawWave));
            }

            // Fallback to active PCM sample slice only when a module defines zero synthesis wavetables
            for (int i = 0; i < _channelCount && visualBlocks.Count < 4; i++)
            {
                if (i >= states.Length) break;
                int idx = states[i].SampleNumber;
                if (idx < 0 || idx >= _samples.Length || !shownWavetables.Add(idx)) continue;
                SampleInfo sInfo = _samples[idx];
                if (sInfo.Sample is sbyte[] rawWave && rawWave.Length >= 4)
                    visualBlocks.Add(BuildWavetableBlock($"Ch {i + 1} · Sample #{idx + 1:D2}", sInfo, rawWave));
            }

            string formatName = _staticInfo?.Format ?? _formatKey.ToUpperInvariant();
            string subtitle = $"{formatName} · {_channelCount} CH · LED Filter {(_amigaLedFilter ? "ON" : "OFF")} · Sep {_stereoSeparation}% · {_synthSampleIndices.Length} Wavetables";
            var table = new LiveTelemetryTable(
                Subtitle: subtitle,
                Columns: ["Channel", "Note", "Inst/Wave", "Paula Rate", "Vol", "State"],
                Rows: rows);

            return new MathWaveTelemetrySnapshot($"Amiga Paula · {formatName}", table, visualBlocks);
        }
    }

    static WavetableVisualBlock BuildWavetableBlock(string title, SampleInfo sInfo, sbyte[] rawWave)
    {
        int len = Math.Clamp(rawWave.Length, 4, 128);
        sbyte[] waveSlice = rawWave.Length == len ? [.. rawWave] : rawWave[..len];
        string label = !string.IsNullOrWhiteSpace(sInfo.Name)
            ? sInfo.Name
            : $"{sInfo.Type} ({rawWave.Length}B)";

        List<string> macroLines = [];
        if (!string.IsNullOrWhiteSpace(sInfo.Name) && sInfo.Name.Contains('|'))
        {
            foreach (string part in sInfo.Name.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                macroLines.Add(part);
        }

        return new WavetableVisualBlock(
            Title: title,
            Group: "Amiga Synthesis Wavetable",
            Samples: waveSlice,
            WaveformLabel: label,
            PwmDuty: 0.5f,
            FilterPos: 0,
            RingModActive: false,
            PListRows: macroLines,
            PListCursor: macroLines.Count > 0 ? 0 : -1,
            Caption: Strings.ChipLabCaptionWavetable);
    }

    #endregion

    void CleanupResourcesSafe()
    {
        try
        {
            if (_visualRegistered)
            {
                _visualRegistered = false;
                NostalgicRuntime.AgentManager.UnregisterVisualAgent(_visualAgent);
            }
        }
        catch (Exception ex)
        {
            Log($"NostalgicModuleStream UnregisterVisualAgent error: {ex.Message}", isRun: IsLogEnabled);
        }

        try
        {
            _player?.StopPlaying(stopOutputAgent: true);
        }
        catch (Exception ex)
        {
            Log($"NostalgicModuleStream StopPlaying error: {ex.Message}", isRun: IsLogEnabled);
        }
        finally
        {
            try
            {
                _player?.CleanupPlayer();
            }
            catch (Exception ex)
            {
                Log($"NostalgicModuleStream CleanupPlayer error: {ex.Message}", isRun: IsLogEnabled);
            }
            finally
            {
                try
                {
                    _loader?.Unload();
                }
                catch (Exception ex)
                {
                    Log($"NostalgicModuleStream Loader.Unload error: {ex.Message}", isRun: IsLogEnabled);
                }
                finally
                {
                    _player = null;
                    _loader = null;
                    if (_stagedTempDir is not null)
                    {
                        AudioDecoderFactory.TryCleanStagePath(_stagedTempDir, isDirectory: true);
                        _stagedTempDir = null;
                    }
                }
            }
        }
    }

    /// <summary>
    /// Performs leak-free teardown of the NostalgicPlayer mixer, Visualizer distributor thread, timer, and loader.
    /// </summary>
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _ended = true;
            CleanupResourcesSafe();
        }
    }
}
