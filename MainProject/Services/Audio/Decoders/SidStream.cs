using System.Globalization;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using NAudio.Wave;
using Polycode.NostalgicPlayer.Agent.Player.SidPlay.Roms;
using Polycode.NostalgicPlayer.Kit.Containers;
using Polycode.NostalgicPlayer.Kit.Streams;
using Polycode.NostalgicPlayer.Ports.LibSidPlayFp.Builders.ReSidFpBuilder;
using Polycode.NostalgicPlayer.Ports.LibSidPlayFp.SidPlayFp;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>
/// Pure C# in-process Commodore 64 SID (.sid, .psid, .rsid, .mus, .str, .prg) streaming decoder built directly
/// on Release-compiled <see cref="SidPlayFp"/> + <see cref="ReSidFpBuilder"/>.
/// Supports zero-reset live MOS 6581 / CSG 8580 hot-swap, PAL/NTSC switching, 1-to-3 SID chip per-voice
/// hardware mute (including hidden $D418 Digi channel), live $D400-$D418 register &amp; filter telemetry,
/// Era A/B presets, and smart infinite loop policies.
/// </summary>
public sealed class SidStream :
    IAudioTrackStream,
    IRichCultureMetadata,
    IChipHardwareOptions,
    IChipChannelStream,
    ILoopPolicyStream,
    IMathWaveTelemetry
{
    const bool IsLogEnabled = true;
    const uint PlayCyclesPerChunk = 20000;
    const int MaxZeroCycles = 8;
    const int VoicesPerSid = 4; // 3 synth voices + 1 hidden $D418 Digi channel
    const int DefaultPlayOnceCapSeconds = 180;
    const int DefaultPlayOnceFadeSeconds = 4;
    const float InvInt16 = 1f / 32768f;

    static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    readonly object _sync = new();
    readonly LoopPolicyController _loopController = new(AppConstants.MasterSampleRate, naturallyLoops: true);
    readonly ChipChannelScopeMixer _channelMixer;

    readonly string _filePath;
    readonly string _formatKey;
    readonly long _originalFileBytes;
    readonly SidTune _tune;
    readonly SidPlayFp _engine;
    readonly ReSidFpBuilder _builder;

    readonly string _title;
    readonly string _author;
    readonly string _released;
    readonly string _formatString;
    readonly string _compatibilityLabel;
    readonly string _hvscMd5;
    readonly string[] _comments;
    readonly string[] _lyrics;
    readonly ushort _loadAddr;
    readonly ushort _initAddr;
    readonly ushort _playAddr;
    readonly uint _c64DataLen;
    readonly int _subsongCount;
    readonly uint _defaultSubsong;
    readonly SidTuneInfo.model_t _headerSidModel;
    readonly SidTuneInfo.clock_t _headerClock;
    readonly ushort[] _chipBaseAddresses;
    readonly SubsongInfo[] _subsongs;

    int _currentSubsong;
    int _installedSids;
    TimeSpan _duration;
    long _framesPlayed;
    bool _playOnceFadeTriggered;
    bool _disposed;
    volatile bool _ended;

    short[] _mixScratch = new short[4096];
    float[] _pendingSamples = new float[8192];
    int _pendingReadPos;
    int _pendingCount;

    // Hardware emulation state
    string _chipModelOption = "auto";
    string _clockSpeedOption = "auto";
    bool _analogFilter = true;
    bool _digiBoost8580;
    string _resamplerQuality = "interpolate";
    SidConfig.sid_model_t _effectiveSidModel;

    /// <summary>Output IEEE float stereo 48 kHz wave format.</summary>
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

    /// <summary>Display name of the active SID engine and emulated chip revision.</summary>
    public string DecoderName => _effectiveSidModel == SidConfig.sid_model_t.MOS6581
        ? "LibSidPlayFp (MOS 6581)"
        : "LibSidPlayFp (CSG 8580)";

    /// <summary>Effective duration cap for the active loop policy.</summary>
    public TimeSpan Duration => _duration;

    /// <summary>Current playback timestamp derived from rendered stereo frames.</summary>
    public TimeSpan Position => TimeSpan.FromSeconds((double)Interlocked.Read(ref _framesPlayed) / AppConstants.MasterSampleRate);

    /// <summary>Random-access seeking is disabled for cycle-accurate 6502 SID playback.</summary>
    public bool CanSeek => false;

    /// <summary>True once playback has reached end-of-policy.</summary>
    public bool IsEnded => _ended;

    /// <summary>Formatted header release or comment summary.</summary>
    public string? EmbeddedComment { get; }

    /// <summary>Number of subsongs inside the SID container.</summary>
    public int SubsongCount => _subsongCount;

    /// <summary>Zero-based index of the currently playing subsong.</summary>
    public int CurrentSubsong => _currentSubsong;

    #region ILoopPolicyStream Properties

    /// <summary>SID 6502 music routines loop indefinitely unless bounded by policy.</summary>
    public bool NaturallyLoops => true;

    /// <summary>SID headers do not declare structural intro length without HVSC.</summary>
    public TimeSpan? IntroDuration => null;

    /// <summary>SID headers do not declare structural loop length without HVSC.</summary>
    public TimeSpan? LoopDuration => null;

    /// <summary>No embedded fade length in PSID/RSID headers.</summary>
    public TimeSpan? EmbeddedFadeDuration => null;

    /// <summary>Completed loop count reported by the loop policy controller.</summary>
    public int CompletedLoops => _loopController.CompletedLoops;

    /// <summary>True while executing the software fade-out tail.</summary>
    public bool IsFadingOut => _loopController.IsFadingOut;

    /// <summary>Active loop termination policy mode.</summary>
    public LoopPolicyMode ActiveLoopPolicy => _loopController.ActiveLoopPolicy;

    /// <summary>True once playback has terminated under the active loop policy.</summary>
    public bool HasReachedPolicyEnd => _ended || _loopController.HasReachedPolicyEnd;

    /// <summary>Localized human-readable loop status badge.</summary>
    public string LoopStatusBadge => LoopPolicyController.FormatStatusBadge(
        naturallyLoops: true,
        _loopController.Config,
        _loopController.CompletedLoops,
        _loopController.IsFadingOut,
        hasKnownLoopCount: false);

    #endregion

    #region IChipChannelStream Properties

    /// <summary>Count of currently audible hardware voices (synth + digi) across all installed SID chips.</summary>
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

    /// <summary>False because reSIDfp outputs chip-filtered stereo mix rather than dry per-voice PCM rings.</summary>
    public bool SupportsPerChannelScope => false;

    /// <summary>Nominal sample rate for chip scope metadata (48 kHz).</summary>
    public int ScopeSampleRate => AppConstants.MasterSampleRate;

    #endregion

    /// <summary>Opens a Commodore 64 SID file directly in RAM using Release LibSidPlayFp + LibReSidFp.</summary>
    /// <param name="filePath">Absolute path to the .sid/.psid/.rsid/.mus/.str/.prg file.</param>
    public SidStream(string filePath)
    {
        _filePath = filePath;
        _formatKey = Path.GetExtension(filePath).ToLowerInvariant().TrimStart('.');
        if (_formatKey is "psid" or "rsid") _formatKey = "sid";

        byte[] rawBytes = AudioDecoderFactory.ReadTrackBytesResilient(filePath);
        _originalFileBytes = rawBytes.Length;

        using (var mem = new MemoryStream(rawBytes, writable: false))
        using (var modStream = new ModuleStream(mem, false))
        {
            var fileInfo = new PlayerFileInfo(filePath, modStream, null);
            _tune = new SidTune(fileInfo);
        }

        if (!_tune.GetStatus())
            throw new InvalidDataException($"LibSidPlayFp could not parse '{Path.GetFileName(filePath)}': {_tune.StatusString()}");

        SidTuneInfo info = _tune.GetInfo()
            ?? throw new InvalidDataException($"LibSidPlayFp returned empty tune metadata for '{Path.GetFileName(filePath)}'.");

        _title = SafeInfoString(info, 0);
        _author = SafeInfoString(info, 1);
        _released = SafeInfoString(info, 2);
        _formatString = info.FormatString() ?? "PSID";
        _compatibilityLabel = FormatCompatibility(info.Compatibility());
        _loadAddr = info.LoadAddr();
        _initAddr = info.InitAddr();
        _playAddr = info.PlayAddr();
        _c64DataLen = info.C64DataLen();
        _headerSidModel = info.SidModel(0);
        _headerClock = info.ClockSpeed();

        byte[]? md5Bytes = _tune.CreateMD5New();
        _hvscMd5 = md5Bytes is { Length: > 0 } ? Convert.ToHexString(md5Bytes).ToLowerInvariant() : string.Empty;

        int commentCount = (int)info.NumberOfCommentStrings();
        _comments = commentCount > 0 ? new string[commentCount] : [];
        for (int i = 0; i < commentCount; i++)
            _comments[i] = info.CommentString((uint)i) ?? string.Empty;

        int lyricsCount = (int)info.NumberOfLyricsStrings();
        _lyrics = lyricsCount > 0 ? new string[lyricsCount] : [];
        for (int i = 0; i < lyricsCount; i++)
            _lyrics[i] = info.LyricsString((uint)i) ?? string.Empty;

        _subsongCount = Math.Max(1, (int)info.Songs());
        _defaultSubsong = info.StartSong() > 0 ? info.StartSong() : 1U;
        _currentSubsong = Math.Clamp((int)_defaultSubsong - 1, 0, _subsongCount - 1);

        int chipCount = Math.Clamp(info.SidChips(), 1, 3);
        _chipBaseAddresses = new ushort[chipCount];
        for (int i = 0; i < chipCount; i++)
            _chipBaseAddresses[i] = info.SidChipBase((uint)i);
        if (_chipBaseAddresses[0] == 0) _chipBaseAddresses[0] = 0xD400;

        _subsongs = new SubsongInfo[_subsongCount];
        for (int i = 0; i < _subsongCount; i++)
        {
            string subTitle = _subsongCount == 1 && !string.IsNullOrWhiteSpace(_title)
                ? _title
                : $"{(string.IsNullOrWhiteSpace(_title) ? "Subsong" : _title)} #{i + 1}";
            _subsongs[i] = new SubsongInfo(i, subTitle, TimeSpan.Zero);
        }

        List<string> summaryParts = [];
        if (!string.IsNullOrWhiteSpace(_author)) summaryParts.Add(_author);
        if (!string.IsNullOrWhiteSpace(_released)) summaryParts.Add(_released);
        if (_comments.Length > 0) summaryParts.Add(string.Join(" / ", _comments.Where(static c => !string.IsNullOrWhiteSpace(c))));
        EmbeddedComment = summaryParts.Count > 0 ? string.Join(" \u2022 ", summaryParts) : null;

        _channelMixer = new ChipChannelScopeMixer(chipCount * VoicesPerSid, AppConstants.MasterSampleRate, enableScope: false);

        try
        {
            _engine = new SidPlayFp();
            _engine.SetRoms(Kernal.Data, Basic.Data, Character.Data);
            _builder = new ReSidFpBuilder("MyCoolPlayer");

            _effectiveSidModel = ResolveTargetSidModel();
            _duration = TimeSpan.FromSeconds(DefaultPlayOnceCapSeconds);
            _loopController.ConfigureTrack(naturallyLoops: true);
            _loopController.ApplyPolicy(new LoopPolicyConfig(LoopPolicyMode.PlayOnce));

            _tune.SelectSong((uint)(_currentSubsong + 1));
            ConfigureEngineLocked(loadTune: true);
            Log($"Opened SidStream '{Path.GetFileName(filePath)}' ({_formatString}, {_installedSids} SID, model={_effectiveSidModel}, subsongs={_subsongCount})", isRun: IsLogEnabled);
        }
        catch (Exception ex)
        {
            Log($"SidStream initialization failed for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            Dispose();
            throw;
        }
    }

    SidConfig.sid_model_t ResolveTargetSidModel() => _chipModelOption switch
    {
        "6581" => SidConfig.sid_model_t.MOS6581,
        "8580" => SidConfig.sid_model_t.MOS8580,
        _ => _headerSidModel == SidTuneInfo.model_t.SIDMODEL_8580
            ? SidConfig.sid_model_t.MOS8580
            : SidConfig.sid_model_t.MOS6581
    };

    SidConfig BuildSidConfig()
    {
        bool forceModel = _chipModelOption is "6581" or "8580";
        SidConfig.sid_model_t sidModel = ResolveTargetSidModel();

        bool forceClock = _clockSpeedOption is "pal" or "ntsc";
        SidConfig.c64_model_t c64Model = _clockSpeedOption switch
        {
            "ntsc" => SidConfig.c64_model_t.NTSC,
            "pal" => SidConfig.c64_model_t.PAL,
            _ => _headerClock == SidTuneInfo.clock_t.CLOCK_NTSC
                ? SidConfig.c64_model_t.NTSC
                : SidConfig.c64_model_t.PAL
        };

        return new SidConfig
        {
            frequency = AppConstants.MasterSampleRate,
            samplingMethod = _resamplerQuality == "sinc"
                ? SidConfig.sampling_method_t.RESAMPLE_INTERPOLATE
                : SidConfig.sampling_method_t.INTERPOLATE,
            defaultSidModel = sidModel,
            forceSidModel = forceModel,
            defaultC64Model = c64Model,
            forceC64Model = forceClock,
            digiBoost = _digiBoost8580,
            ciaModel = sidModel == SidConfig.sid_model_t.MOS8580
                ? SidConfig.cia_model_t.MOS8521
                : SidConfig.cia_model_t.MOS6526,
            sidEmulation = _builder
        };
    }

    void ConfigureEngineLocked(bool loadTune)
    {
        SidConfig cfg = BuildSidConfig();

        if (loadTune)
        {
            // Single-pass initialization: apply config before loading tune so Initialize() runs only once
            if (!_engine.Config(cfg))
                throw new InvalidOperationException($"LibSidPlayFp config failed: {_engine.Error()}");
            if (!_engine.Load(_tune))
                throw new InvalidOperationException($"LibSidPlayFp load failed: {_engine.Error()}");
        }
        else
        {
            if (!_engine.Config(cfg, force: true))
                throw new InvalidOperationException($"LibSidPlayFp reconfigure failed: {_engine.Error()}");
        }

        _engine.InitMixer(stereo: true);
        _installedSids = Math.Max(1, (int)_engine.InstalledSids());
        _effectiveSidModel = ResolveTargetSidModel();

        int expectedChannels = _installedSids * VoicesPerSid;
        if (_channelMixer.ChannelCount != expectedChannels)
            _channelMixer.Resize(expectedChannels, scopeChannelCount: 0, preserveMutes: true);

        ApplyAllChannelMutesLocked();
        ApplyAnalogFilterLocked();

        _pendingReadPos = 0;
        _pendingCount = 0;
        Interlocked.Exchange(ref _framesPlayed, 0);
        _playOnceFadeTriggered = false;
        _ended = false;
    }

    void ApplyAllChannelMutesLocked()
    {
        for (int ch = 0; ch < _channelMixer.ChannelCount; ch++)
        {
            uint sidNum = (uint)(ch / VoicesPerSid);
            uint voice = (uint)(ch % VoicesPerSid);
            _engine.Mute(sidNum, voice, !_channelMixer.IsAudible(ch));
        }
    }

    void ApplyAnalogFilterLocked()
    {
        for (uint s = 0; s < (uint)_installedSids; s++)
            _engine.Filter(s, _analogFilter);
    }

    /// <summary>Switches playback to another subsong inside the SID file.</summary>
    /// <param name="index">Zero-based subsong index.</param>
    /// <returns>True when the subsong switched cleanly.</returns>
    public bool SelectSubsong(int index)
    {
        lock (_sync)
        {
            if (_disposed || _subsongCount <= 1) return false;
            int clamped = Math.Clamp(index, 0, _subsongCount - 1);
            _currentSubsong = clamped;
            _tune.SelectSong((uint)(clamped + 1));
            ConfigureEngineLocked(loadTune: true);
            _loopController.ApplyPolicy(_loopController.Config);
            return true;
        }
    }

    #region ILoopPolicyStream Implementation

    /// <summary>Applies a loop termination policy (PlayOnce, SmartFadeOut, or Infinite) to SID playback.</summary>
    /// <param name="config">Loop policy parameters.</param>
    public void ApplyLoopPolicy(LoopPolicyConfig config)
    {
        lock (_sync)
        {
            if (_disposed) return;
            _loopController.ApplyPolicy(config);
            _playOnceFadeTriggered = false;
            _ended = false;

            _duration = config.Mode switch
            {
                LoopPolicyMode.SmartFadeOut => TimeSpan.FromSeconds(Math.Clamp(config.MaxDurationSeconds, 10, 1800) + Math.Clamp(config.FadeOutSeconds, 1, 15)),
                LoopPolicyMode.Infinite => TimeSpan.FromSeconds(DefaultPlayOnceCapSeconds),
                _ => TimeSpan.FromSeconds(DefaultPlayOnceCapSeconds)
            };
        }
    }

    #endregion

    #region Audio Streaming & Seek

    /// <summary>Renders 48 kHz stereo float PCM directly from LibSidPlayFp with loop-policy fade handling.</summary>
    /// <param name="buffer">Destination interleaved stereo float buffer.</param>
    /// <param name="offset">Start offset in <paramref name="buffer"/>.</param>
    /// <param name="count">Number of stereo float samples requested.</param>
    /// <returns>Number of stereo float samples written.</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_disposed || _ended) return 0;

            count &= ~1;
            if (count <= 0) return 0;

            int written = 0;
            int consecutiveZeroCycles = 0;
            while (written < count)
            {
                if (_pendingCount > 0)
                {
                    int toCopy = Math.Min(count - written, _pendingCount);
                    Array.Copy(_pendingSamples, _pendingReadPos, buffer, offset + written, toCopy);
                    _pendingReadPos += toCopy;
                    _pendingCount -= toCopy;
                    written += toCopy;
                    continue;
                }

                int samplesPerSid = _engine.Play(PlayCyclesPerChunk);
                if (samplesPerSid < 0)
                {
                    Log($"LibSidPlayFp halt/error for '{Path.GetFileName(_filePath)}': {_engine.Error()}", isRun: IsLogEnabled);
                    _ended = true;
                    break;
                }
                if (samplesPerSid == 0)
                {
                    if (++consecutiveZeroCycles >= MaxZeroCycles)
                    {
                        Log($"LibSidPlayFp produced 0 samples for {MaxZeroCycles} consecutive cycles in '{Path.GetFileName(_filePath)}'; terminating stream.", isRun: IsLogEnabled);
                        _ended = true;
                        break;
                    }
                    continue;
                }

                int interleavedShorts = samplesPerSid * AppConstants.MasterChannels;
                if (_mixScratch.Length < interleavedShorts)
                    _mixScratch = new short[interleavedShorts * 2];

                uint mixedShorts = _engine.Mix(_mixScratch, (uint)samplesPerSid);
                int totalFloats = (int)mixedShorts;
                if (totalFloats <= 0)
                {
                    if (++consecutiveZeroCycles >= MaxZeroCycles)
                    {
                        Log($"LibSidPlayFp mixed 0 samples for {MaxZeroCycles} consecutive cycles in '{Path.GetFileName(_filePath)}'; terminating stream.", isRun: IsLogEnabled);
                        _ended = true;
                        break;
                    }
                    continue;
                }
                consecutiveZeroCycles = 0;

                if (_pendingSamples.Length < totalFloats)
                    _pendingSamples = new float[totalFloats * 2];

                for (int i = 0; i < totalFloats; i++)
                    _pendingSamples[i] = _mixScratch[i] * InvInt16;

                _pendingReadPos = 0;
                _pendingCount = totalFloats;
            }

            int frames = written / 2;
            if (frames > 0)
            {
                long totalFrames = Interlocked.Add(ref _framesPlayed, frames);
                _loopController.AdvanceFrames(frames);

                // In PlayOnce mode (no HVSC duration), gracefully fade out at the finite cap so scans/playlists terminate cleanly
                if (_loopController.ActiveLoopPolicy == LoopPolicyMode.PlayOnce && !_playOnceFadeTriggered)
                {
                    double elapsedSec = (double)totalFrames / AppConstants.MasterSampleRate;
                    if (elapsedSec >= DefaultPlayOnceCapSeconds - DefaultPlayOnceFadeSeconds)
                    {
                        _playOnceFadeTriggered = true;
                        _loopController.BeginFadeOut();
                    }
                }

                if (_loopController.ApplyFade(buffer.AsSpan(offset, written), frames))
                    _ended = true;
            }

            return written;
        }
    }

    /// <summary>No-op because cycle-accurate 6502 SID playback does not support arbitrary random-access seeking.</summary>
    /// <param name="position">Requested seek timestamp (ignored).</param>
    public void Seek(TimeSpan position) { }

    #endregion

    #region IChipChannelStream & Legacy Channel Controls

    /// <summary>Returns live hardware voice states, active notes, frequencies, and envelope levels across 1..3 SID chips.</summary>
    /// <returns>Ordered list of 4, 8, or 12 SID channels (3 synth voices + 1 Digi channel per SID).</returns>
    public IReadOnlyList<ChipChannelInfo> GetChipChannels()
    {
        lock (_sync)
        {
            if (_disposed) return [];

            int count = _installedSids * VoicesPerSid;
            ChipChannelInfo[] channels = new ChipChannelInfo[count];

            for (int s = 0; s < _installedSids; s++)
            {
                SidChipTelemetry tel = _engine.GetChipTelemetry((uint)s);
                byte[] regs = tel.Registers;
                string chipGroup = _installedSids > 1
                    ? $"SID {s + 1} (${GetChipBase(s):X4})"
                    : $"SID (${GetChipBase(s):X4})";
                string chipBadge = tel.ActiveModel == SidConfig.sid_model_t.MOS6581 ? "6581" : "8580";
                byte[] envs = [tel.Env0, tel.Env1, tel.Env2];

                for (int v = 0; v < 3; v++)
                {
                    int idx = s * VoicesPerSid + v;
                    bool audible = _channelMixer.IsAudible(idx);
                    int regBase = v * 7;
                    ushort freqReg = (ushort)(regs[regBase] | (regs[regBase + 1] << 8));
                    byte ctrl = regs[regBase + 4];
                    float freqHz = freqReg > 0 ? (float)(freqReg * tel.CpuFrequency / 16777216.0) : 0f;
                    float envVu = audible ? envs[v] / 255f : 0f;
                    string noteText = freqHz >= 16f && (ctrl & 0xF0) != 0 ? FrequencyToNoteName(freqHz) : string.Empty;

                    channels[idx] = new ChipChannelInfo(
                        Index: idx,
                        Name: $"SID{s + 1} Voice {v + 1}",
                        Group: chipGroup,
                        HardwareBadge: chipBadge,
                        Muted: !audible,
                        Soloed: _channelMixer.IsSoloed(idx),
                        VuLeft: envVu,
                        VuRight: envVu,
                        ActiveNoteText: noteText,
                        FrequencyHz: freqHz);
                }

                int digiIdx = s * VoicesPerSid + 3;
                bool digiAudible = _channelMixer.IsAudible(digiIdx);
                int masterVol = regs[0x18] & 0x0F;
                float digiVu = digiAudible ? (masterVol / 15f) * 0.6f : 0f;
                channels[digiIdx] = new ChipChannelInfo(
                    Index: digiIdx,
                    Name: $"SID{s + 1} Digi ($D418)",
                    Group: chipGroup,
                    HardwareBadge: "DIGI",
                    Muted: !digiAudible,
                    Soloed: _channelMixer.IsSoloed(digiIdx),
                    VuLeft: digiVu,
                    VuRight: digiVu);
            }

            return channels;
        }
    }

    /// <summary>Mutes or unmutes a single SID hardware voice or $D418 Digi channel without interrupting Sync/Ring Mod.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public void SetChipChannelMute(int channelIndex, bool muted)
    {
        lock (_sync)
        {
            if (_disposed || !_channelMixer.SetMute(channelIndex, muted)) return;
            ApplyAllChannelMutesLocked();
        }
    }

    /// <summary>Toggles solo isolation on one SID voice or Digi channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    public void ToggleChipChannelSolo(int channelIndex) => SoloChannel(channelIndex);

    /// <summary>Inverts mute state across all SID voices.</summary>
    public void InvertChipChannelMute() => InvertChannelMutes();

    /// <summary>Unmutes every SID voice and clears solo isolation.</summary>
    public void ResetChipChannelMutes() => UnmuteAllChannels();

    /// <summary>Returns 0 because SID outputs chip-filtered stereo mix rather than dry per-voice scope rings.</summary>
    /// <param name="channelIndex">Channel index.</param>
    /// <param name="destination">Destination span.</param>
    /// <returns>Always 0.</returns>
    public int CopyChannelScope(int channelIndex, Span<float> destination) => 0;

    /// <summary>Toggles mute state on one SID voice or Digi channel.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True when updated.</returns>
    public bool ToggleChannelMute(int channel)
    {
        lock (_sync)
        {
            if (_disposed || !_channelMixer.ToggleMute(channel)) return false;
            ApplyAllChannelMutesLocked();
            return true;
        }
    }

    /// <summary>Solos or unsolos one SID voice or Digi channel.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True when updated.</returns>
    public bool SoloChannel(int channel)
    {
        lock (_sync)
        {
            if (_disposed || !_channelMixer.ToggleSolo(channel)) return false;
            ApplyAllChannelMutesLocked();
            return true;
        }
    }

    /// <summary>Inverts mute state across every SID voice.</summary>
    /// <returns>True when updated.</returns>
    public bool InvertChannelMutes()
    {
        lock (_sync)
        {
            if (_disposed || !_channelMixer.InvertMutes()) return false;
            ApplyAllChannelMutesLocked();
            return true;
        }
    }

    /// <summary>Applies a mute predicate across all SID voices.</summary>
    /// <param name="shouldMute">Predicate receiving channel index and total channel count.</param>
    /// <returns>True when updated.</returns>
    public bool SetChannelMuteMask(Func<int, int, bool> shouldMute)
    {
        lock (_sync)
        {
            if (_disposed || !_channelMixer.SetMuteMask(shouldMute)) return false;
            ApplyAllChannelMutesLocked();
            return true;
        }
    }

    /// <summary>Unmutes every SID voice and Digi channel.</summary>
    public void UnmuteAllChannels()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _channelMixer.ResetMutes();
            ApplyAllChannelMutesLocked();
        }
    }

    #endregion

    #region IChipHardwareOptions Implementation

    /// <summary>Stable hardware persistence scope key for Commodore 64 SID options.</summary>
    public string HardwareScopeKey => "sid";

    /// <summary>Returns one-click C64 Era A/B presets comparing 1982 MOS 6581, 1987 CSG 8580, PAL/NTSC, and DigiBoost.</summary>
    /// <returns>Ordered list of SID hardware presets.</returns>
    public IReadOnlyList<HardwarePresetSpec> GetHardwarePresets() =>
    [
        new(
            Id: "auto",
            Label: "Auto (Header)",
            Description: "Matches each PSID/RSID file header's intended SID chip revision and PAL/NTSC clock.",
            Values: new Dictionary<string, string>
            {
                ["chip_model"] = "auto",
                ["clock_speed"] = "auto",
                ["analog_filter"] = "true",
                ["digi_boost"] = "false"
            }),
        new(
            Id: "c64_6581_pal",
            Label: "C64 6581 PAL 50Hz (1982 Analog)",
            Description: "Original breadbin MOS 6581 warm nonlinear analog filter at European 50 Hz PAL timing.",
            Values: new Dictionary<string, string>
            {
                ["chip_model"] = "6581",
                ["clock_speed"] = "pal",
                ["analog_filter"] = "true",
                ["digi_boost"] = "false"
            }),
        new(
            Id: "c64_8580_pal",
            Label: "C64 8580 PAL 50Hz (1987 Clean)",
            Description: "C64C CSG 8580 linear clean resonant filter with crisp combined waveforms at 50 Hz PAL.",
            Values: new Dictionary<string, string>
            {
                ["chip_model"] = "8580",
                ["clock_speed"] = "pal",
                ["analog_filter"] = "true",
                ["digi_boost"] = "false"
            }),
        new(
            Id: "c64_6581_ntsc",
            Label: "C64 6581 NTSC 60Hz",
            Description: "North American 60 Hz NTSC C64 timing (~1.20x speed) with MOS 6581 analog warmth.",
            Values: new Dictionary<string, string>
            {
                ["chip_model"] = "6581",
                ["clock_speed"] = "ntsc",
                ["analog_filter"] = "true",
                ["digi_boost"] = "false"
            }),
        new(
            Id: "c64_8580_digiboost",
            Label: "C64 8580 + DigiBoost",
            Description: "CSG 8580 with EXT-IN DC bias so classic 6581 $D418 volume-register digi samples stay loud.",
            Values: new Dictionary<string, string>
            {
                ["chip_model"] = "8580",
                ["clock_speed"] = "auto",
                ["analog_filter"] = "true",
                ["digi_boost"] = "true"
            })
    ];

    /// <summary>Returns live Commodore 64 SID hardware controls (zero-reset 6581/8580 swap, PAL/NTSC, filter, DigiBoost, resampler).</summary>
    /// <returns>Ordered hardware option specifications.</returns>
    public IReadOnlyList<HardwareOptionSpec> GetHardwareOptions()
    {
        lock (_sync)
        {
            return
            [
                new HardwareOptionSpec(
                    Id: "chip_model",
                    Label: "SID Chip Revision",
                    Description: "Zero-reset live hot-swap between the warm nonlinear 1982 MOS 6581 and the clean 1987 CSG 8580.",
                    Group: "Chip",
                    Unit: "",
                    Kind: HardwareOptionKind.Choice,
                    Choices:
                    [
                        new("auto", "Auto (Header)"),
                        new("6581", "MOS 6581 (1982 Analog)"),
                        new("8580", "CSG 8580 (1987 Clean)")
                    ],
                    CurrentValue: _chipModelOption,
                    RequiresRestart: false),
                new HardwareOptionSpec(
                    Id: "clock_speed",
                    Label: "C64 System Clock",
                    Description: "Switches C64 master timing between European PAL 50 Hz (985 kHz) and NTSC 60 Hz (1.02 MHz).",
                    Group: "Clock",
                    Unit: "",
                    Kind: HardwareOptionKind.Choice,
                    Choices:
                    [
                        new("auto", "Auto (Header)"),
                        new("pal", "PAL 50 Hz (985 kHz)"),
                        new("ntsc", "NTSC 60 Hz (1.02 MHz)")
                    ],
                    CurrentValue: _clockSpeedOption,
                    RequiresRestart: true),
                new HardwareOptionSpec(
                    Id: "analog_filter",
                    Label: "Analog Multimode Filter",
                    Description: "Toggles the SID chip's internal analog LP/BP/HP filter circuit instantaneously without restarting.",
                    Group: "Filter",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _analogFilter ? "true" : "false",
                    RequiresRestart: false),
                new HardwareOptionSpec(
                    Id: "digi_boost",
                    Label: "8580 DigiBoost",
                    Description: "Injects an EXT-IN DC offset on CSG 8580 so 6581 $D418 volume-register digi drums remain audible.",
                    Group: "Chip",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _digiBoost8580 ? "true" : "false",
                    RequiresRestart: false),
                new HardwareOptionSpec(
                    Id: "resampler_quality",
                    Label: "1 MHz Resampler",
                    Description: "Fast linear interpolation (low CPU) or two-pass FIR sinc resampling from 1 MHz to 48 kHz.",
                    Group: "Filter",
                    Unit: "",
                    Kind: HardwareOptionKind.Choice,
                    Choices:
                    [
                        new("interpolate", "Fast Interpolate"),
                        new("sinc", "High-Accuracy Two-Pass Sinc")
                    ],
                    CurrentValue: _resamplerQuality,
                    RequiresRestart: true)
            ];
        }
    }

    /// <summary>Applies a hardware option update, performing zero-reset hot-swap for chip model, filter, and DigiBoost.</summary>
    /// <param name="optionId">Hardware option identifier.</param>
    /// <param name="value">Invariant string value.</param>
    /// <returns>True when the option was applied.</returns>
    public bool ApplyHardwareOption(string optionId, string value)
    {
        lock (_sync)
        {
            if (_disposed) return false;

            switch (optionId)
            {
                case "chip_model":
                    if (value is not ("auto" or "6581" or "8580")) return false;
                    _chipModelOption = value;
                    _effectiveSidModel = ResolveTargetSidModel();
                    for (uint s = 0; s < (uint)_installedSids; s++)
                        _engine.SetSidModelLive(s, _effectiveSidModel, _digiBoost8580);
                    return true;

                case "analog_filter":
                    if (!bool.TryParse(value, out bool enableFilter)) return false;
                    _analogFilter = enableFilter;
                    ApplyAnalogFilterLocked();
                    return true;

                case "digi_boost":
                    if (!bool.TryParse(value, out bool boost)) return false;
                    _digiBoost8580 = boost;
                    for (uint s = 0; s < (uint)_installedSids; s++)
                        _engine.SetSidModelLive(s, _effectiveSidModel, _digiBoost8580);
                    return true;

                case "clock_speed":
                    if (value is not ("auto" or "pal" or "ntsc")) return false;
                    if (_clockSpeedOption == value) return true;
                    _clockSpeedOption = value;
                    ConfigureEngineLocked(loadTune: false);
                    return true;

                case "resampler_quality":
                    if (value is not ("interpolate" or "sinc")) return false;
                    if (_resamplerQuality == value) return true;
                    _resamplerQuality = value;
                    ConfigureEngineLocked(loadTune: false);
                    return true;

                default:
                    return false;
            }
        }
    }

    #endregion

    #region IRichCultureMetadata & IMathWaveTelemetry Implementations

    /// <summary>Returns rich PSID/RSID metadata including 6502 memory map, chip addresses, HVSC MD5, subsongs, and comments/lyrics.</summary>
    /// <returns>Immutable rich culture snapshot.</returns>
    public RichCultureSnapshot GetCultureMetadata()
    {
        lock (_sync)
        {
            SidInfo engineInfo = _engine.Info();
            string baseAddrs = string.Join(", ", _chipBaseAddresses.Select(static a => $"${a:X4}"));
            string activeChipName = _effectiveSidModel == SidConfig.sid_model_t.MOS6581 ? "MOS 6581" : "CSG 8580";

            List<CultureField> fields =
            [
                new("Format", _formatString, "Format"),
                new("Compatibility", _compatibilityLabel, "Format"),
                new("Active SID", $"{activeChipName} ({_installedSids}\u00D7)", "Hardware"),
                new("Chip Base Addresses", baseAddrs, "Hardware", Monospace: true),
                new("Header SID Hint", FormatSidModelHint(_headerSidModel), "Hardware"),
                new("Timing / Speed", engineInfo?.SpeedString() ?? FormatClockHint(_headerClock), "Clock"),
                new("6502 Load / Init / Play", $"${_loadAddr:X4} / ${_initAddr:X4} / ${_playAddr:X4}", "Memory Map", Monospace: true),
                new("C64 Payload Size", $"{_c64DataLen:N0} bytes", "Memory Map", Monospace: true),
                new("Subsongs", $"{_subsongCount} (Default #{_defaultSubsong})", "Structure")
            ];

            if (!string.IsNullOrWhiteSpace(_released))
                fields.Add(new CultureField("Released", _released, "Release"));
            if (!string.IsNullOrWhiteSpace(_hvscMd5))
                fields.Add(new CultureField("HVSC MD5", _hvscMd5, "Preservation", Monospace: true));

            List<CultureSection> sections = [];
            if (_comments.Length > 0)
                sections.Add(new CultureSection("SID / MUS Comments", CultureSectionKind.Preformatted, string.Join(Environment.NewLine, _comments)));
            if (_lyrics.Length > 0)
                sections.Add(new CultureSection("SID Lyrics", CultureSectionKind.Lyrics, string.Join(Environment.NewLine, _lyrics)));

            const int pcmBytesPerSec = AppConstants.MasterSampleRate * AppConstants.MasterChannels * 2;
            var compression = new CompressionStats(_originalFileBytes, _c64DataLen > 0 ? _c64DataLen : _originalFileBytes, _duration, pcmBytesPerSec);

            return new RichCultureSnapshot(
                FormatKey: _formatKey,
                Title: _title,
                Artist: _author,
                OriginalFileBytes: _originalFileBytes,
                DecodedPcmBytesPerSecond: pcmBytesPerSec,
                Compression: compression,
                Subsongs: _subsongs,
                DemosceneNotes: _comments,
                Fields: fields,
                Sections: sections);
        }
    }

    /// <summary>Captures live $D400-$D418 registers, waveforms, pulse duty, ADSR, envelope levels, and analog filter response blocks.</summary>
    /// <returns>Telemetry snapshot or null when disposed.</returns>
    public MathWaveTelemetrySnapshot? GetMathWaveTelemetry()
    {
        lock (_sync)
        {
            if (_disposed) return null;

            List<IReadOnlyList<string>> rows = new(_installedSids * 3);
            List<TelemetryVisualBlock> blocks = new(_installedSids);
            string speedLabel = _engine.Info()?.SpeedString() ?? "PAL 50 Hz";
            string modelShort = _effectiveSidModel == SidConfig.sid_model_t.MOS6581 ? "MOS 6581" : "CSG 8580";

            for (int s = 0; s < _installedSids; s++)
            {
                SidChipTelemetry tel = _engine.GetChipTelemetry((uint)s);
                byte[] r = tel.Registers;
                ushort chipBase = GetChipBase(s);
                byte[] envs = [tel.Env0, tel.Env1, tel.Env2];
                byte[] states = [tel.State0, tel.State1, tel.State2];

                for (int v = 0; v < 3; v++)
                {
                    int regBase = v * 7;
                    ushort freqReg = (ushort)(r[regBase] | (r[regBase + 1] << 8));
                    ushort pwReg = (ushort)(r[regBase + 2] | ((r[regBase + 3] & 0x0F) << 8));
                    byte ctrl = r[regBase + 4];
                    byte ad = r[regBase + 5];
                    byte sr = r[regBase + 6];

                    double freqHz = freqReg * tel.CpuFrequency / 16777216.0;
                    double dutyPct = pwReg / 40.95;
                    int chIdx = s * VoicesPerSid + v;
                    bool audible = _channelMixer.IsAudible(chIdx);

                    string notePart = freqHz >= 16.0 ? $"{FrequencyToNoteName((float)freqHz)} ({freqHz:0.0} Hz)" : "0.0 Hz";
                    string waveStr = FormatSidControlRegister(ctrl);
                    string adsrStr = $"{ad >> 4:X}/{ad & 0xF:X}/{sr >> 4:X}/{sr & 0xF:X}";
                    string envStr = $"{envs[v]:D3} {FormatEnvelopeState(states[v])}";

                    rows.Add(
                    [
                        $"S{s + 1}·V{v + 1}",
                        $"${chipBase + regBase:X4}",
                        notePart,
                        waveStr,
                        $"{dutyPct:0.0}%",
                        adsrStr,
                        envStr,
                        audible ? "ON" : "MUTE"
                    ]);
                }

                // Filter block ($D415-$D418)
                int cutoff11 = (r[0x15] & 0x07) | (r[0x16] << 3);
                int resonance4 = (r[0x17] >> 4) & 0x0F;
                int routingBits = r[0x17] & 0x0F;
                int modeBits = (r[0x18] >> 4) & 0x0F;
                int masterVol = r[0x18] & 0x0F;

                string filterMode = FormatFilterMode(modeBits, _analogFilter);
                string routedVoices = FormatRoutedVoices(routingBits, _analogFilter);
                string chipLabel = tel.ActiveModel == SidConfig.sid_model_t.MOS6581 ? "MOS 6581 SID" : "CSG 8580 SID";
                List<string> details =
                [
                    $"Cutoff (11-bit): {cutoff11}/2047 (${cutoff11:X3}) · Res (4-bit): {resonance4}/15",
                    $"Master Vol ($D418): {masterVol}/15 · 3OFF: {((modeBits & 0x08) != 0 ? "ON" : "OFF")}",
                    $"Regs $D415-$D418: {r[0x15]:X2} {r[0x16]:X2} {r[0x17]:X2} {r[0x18]:X2}"
                ];

                blocks.Add(new FilterResponseVisualBlock(
                    Title: _installedSids > 1 ? $"SID #{s + 1} Analog Filter (${chipBase:X4})" : $"SID Analog Filter (${chipBase:X4})",
                    Group: "SID Filter",
                    ChipLabel: chipLabel,
                    FilterModeLabel: filterMode,
                    CutoffNormalized: cutoff11 / 2047f,
                    ResonanceNormalized: resonance4 / 15f,
                    RoutedVoicesLabel: routedVoices,
                    Details: details,
                    Caption: Strings.ChipLabCaptionFilter));
            }

            bool anyFilterActive = blocks.OfType<FilterResponseVisualBlock>().Any(static b => !string.Equals(b.FilterModeLabel, "OFF", StringComparison.OrdinalIgnoreCase) && !string.Equals(b.RoutedVoicesLabel, "None", StringComparison.OrdinalIgnoreCase));
            string liveFilterWord = !_analogFilter ? "BYPASS" : (anyFilterActive ? "ACTIVE" : "IDLE/OFF");
            string subtitle = $"{modelShort} · {speedLabel} · Track {_currentSubsong + 1}/{_subsongCount} · Filter {liveFilterWord}";
            var table = new LiveTelemetryTable(
                Subtitle: subtitle,
                Columns: ["Voice", "Addr", "Note / Freq", "Wave / Mod", "PW Duty", "ADSR", "Live Env", "State"],
                Rows: rows);

            string engineLabel = _installedSids > 1
                ? $"Commodore 64 · {modelShort} SID ({_installedSids}\u00D7)"
                : $"Commodore 64 · {modelShort} SID";

            return new MathWaveTelemetrySnapshot(engineLabel, table, blocks);
        }
    }

    #endregion

    ushort GetChipBase(int chipIndex) =>
        chipIndex < _chipBaseAddresses.Length && _chipBaseAddresses[chipIndex] != 0
            ? _chipBaseAddresses[chipIndex]
            : (ushort)(0xD400 + chipIndex * 0x20);

    static string SafeInfoString(SidTuneInfo info, uint index) =>
        index < info.NumberOfInfoStrings() ? (info.InfoString(index) ?? string.Empty).Trim() : string.Empty;

    static string FormatCompatibility(SidTuneInfo.compatibility_t compat) => compat switch
    {
        SidTuneInfo.compatibility_t.COMPATIBILITY_C64 => "C64 Compatible",
        SidTuneInfo.compatibility_t.COMPATIBILITY_PSID => "PSID Specific",
        SidTuneInfo.compatibility_t.COMPATIBILITY_R64 => "Real C64 (RSID)",
        SidTuneInfo.compatibility_t.COMPATIBILITY_BASIC => "C64 BASIC",
        _ => compat.ToString()
    };

    static string FormatSidModelHint(SidTuneInfo.model_t model) => model switch
    {
        SidTuneInfo.model_t.SIDMODEL_6581 => "MOS 6581",
        SidTuneInfo.model_t.SIDMODEL_8580 => "CSG 8580",
        SidTuneInfo.model_t.SIDMODEL_ANY => "6581 / 8580",
        _ => "Unknown (Default 6581)"
    };

    static string FormatClockHint(SidTuneInfo.clock_t clock) => clock switch
    {
        SidTuneInfo.clock_t.CLOCK_PAL => "PAL 50 Hz",
        SidTuneInfo.clock_t.CLOCK_NTSC => "NTSC 60 Hz",
        SidTuneInfo.clock_t.CLOCK_ANY => "PAL / NTSC",
        _ => "Unknown (Default PAL)"
    };

    static string FormatSidControlRegister(byte ctrl)
    {
        List<string> waves = [];
        if ((ctrl & 0x10) != 0) waves.Add("TRI");
        if ((ctrl & 0x20) != 0) waves.Add("SAW");
        if ((ctrl & 0x40) != 0) waves.Add("PUL");
        if ((ctrl & 0x80) != 0) waves.Add("NOI");
        string waveText = waves.Count > 0 ? string.Join('+', waves) : "---";

        List<string> mods = [];
        if ((ctrl & 0x01) != 0) mods.Add("GATE");
        if ((ctrl & 0x02) != 0) mods.Add("SYNC");
        if ((ctrl & 0x04) != 0) mods.Add("RING");
        if ((ctrl & 0x08) != 0) mods.Add("TEST");

        return mods.Count > 0 ? $"{waveText} [{string.Join(' ', mods)}]" : waveText;
    }

    static string FormatEnvelopeState(byte state) => state switch
    {
        0 => "ATK",
        1 => "DEC",
        _ => "REL"
    };

    static string FormatFilterMode(int modeBits, bool analogEnabled)
    {
        if (!analogEnabled) return "BYPASS";

        bool lp = (modeBits & 0x01) != 0;
        bool bp = (modeBits & 0x02) != 0;
        bool hp = (modeBits & 0x04) != 0;

        if (lp && !bp && hp) return "LP+HP (Notch)";

        List<string> modes = [];
        if (lp) modes.Add("LP");
        if (bp) modes.Add("BP");
        if (hp) modes.Add("HP");
        return modes.Count > 0 ? string.Join('+', modes) : "OFF";
    }

    static string FormatRoutedVoices(int routingBits, bool analogEnabled)
    {
        if (!analogEnabled) return "Bypassed";

        List<string> routed = [];
        if ((routingBits & 0x01) != 0) routed.Add("V1");
        if ((routingBits & 0x02) != 0) routed.Add("V2");
        if ((routingBits & 0x04) != 0) routed.Add("V3");
        if ((routingBits & 0x08) != 0) routed.Add("EXT");
        return routed.Count > 0 ? string.Join(", ", routed) : "None";
    }

    static string FrequencyToNoteName(float hz)
    {
        if (hz <= 16f || !float.IsFinite(hz)) return string.Empty;
        int midi = (int)Math.Round(69.0 + 12.0 * Math.Log2(hz / 440.0));
        if (midi is < 0 or > 127) return string.Empty;
        int noteIdx = midi % 12;
        int octave = (midi / 12) - 1;
        return $"{NoteNames[noteIdx]}-{octave}";
    }

    /// <summary>Marks the SID stream disposed and releases managed buffers cleanly.</summary>
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _ended = true;
            _pendingCount = 0;
        }
    }
}
