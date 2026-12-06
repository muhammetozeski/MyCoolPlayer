using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using MeltySynth;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>
/// Pure C# real-time General MIDI / Karaoke (.kar) / RIFF MIDI (.rmi) synthesizer built on MeltySynth,
/// featuring cached SoundFont hot-swapping, 16-channel mute/solo, live 128-key piano roll telemetry,
/// synchronized karaoke lyrics, and game MIDI loop policies.
/// </summary>
public sealed class MidiSynthStream :
    IAudioTrackStream,
    IRichCultureMetadata,
    IChipHardwareOptions,
    IChipChannelStream,
    ILoopPolicyStream,
    IMathWaveTelemetry
{
    const bool IsLogEnabled = true;
    const int MidiChannelCount = 16;

    static readonly ConcurrentDictionary<string, (DateTime LastWriteUtc, SoundFont Font)> SoundFontCache = new(StringComparer.OrdinalIgnoreCase);

    static readonly string[] GmProgramNames =
    [
        "Acoustic Grand Piano", "Bright Acoustic Piano", "Electric Grand Piano", "Honky-tonk Piano",
        "Electric Piano 1", "Electric Piano 2", "Harpsichord", "Clavinet",
        "Celesta", "Glockenspiel", "Music Box", "Vibraphone",
        "Marimba", "Xylophone", "Tubular Bells", "Dulcimer",
        "Drawbar Organ", "Percussive Organ", "Rock Organ", "Church Organ",
        "Reed Organ", "Accordion", "Harmonica", "Tango Accordion",
        "Acoustic Guitar (nylon)", "Acoustic Guitar (steel)", "Electric Guitar (jazz)", "Electric Guitar (clean)",
        "Electric Guitar (muted)", "Overdriven Guitar", "Distortion Guitar", "Guitar Harmonics",
        "Acoustic Bass", "Electric Bass (finger)", "Electric Bass (pick)", "Fretless Bass",
        "Slap Bass 1", "Slap Bass 2", "Synth Bass 1", "Synth Bass 2",
        "Violin", "Viola", "Cello", "Contrabass",
        "Tremolo Strings", "Pizzicato Strings", "Orchestral Harp", "Timpani",
        "String Ensemble 1", "String Ensemble 2", "Synth Strings 1", "Synth Strings 2",
        "Choir Aahs", "Voice Oohs", "Synth Choir", "Orchestra Hit",
        "Trumpet", "Trombone", "Tuba", "Muted Trumpet",
        "French Horn", "Brass Section", "Synth Brass 1", "Synth Brass 2",
        "Soprano Sax", "Alto Sax", "Tenor Sax", "Baritone Sax",
        "Oboe", "English Horn", "Bassoon", "Clarinet",
        "Piccolo", "Flute", "Recorder", "Pan Flute",
        "Blown Bottle", "Shakuhachi", "Whistle", "Ocarina",
        "Lead 1 (square)", "Lead 2 (sawtooth)", "Lead 3 (calliope)", "Lead 4 (chiff)",
        "Lead 5 (charang)", "Lead 6 (voice)", "Lead 7 (fifths)", "Lead 8 (bass + lead)",
        "Pad 1 (new age)", "Pad 2 (warm)", "Pad 3 (polysynth)", "Pad 4 (choir)",
        "Pad 5 (bowed)", "Pad 6 (metallic)", "Pad 7 (halo)", "Pad 8 (sweep)",
        "FX 1 (rain)", "FX 2 (soundtrack)", "FX 3 (crystal)", "FX 4 (atmosphere)",
        "FX 5 (brightness)", "FX 6 (goblins)", "FX 7 (echoes)", "FX 8 (sci-fi)",
        "Sitar", "Banjo", "Shamisen", "Koto",
        "Kalimba", "Bagpipe", "Fiddle", "Shanai",
        "Tinkle Bell", "Agogo", "Steel Drums", "Woodblock",
        "Taiko Drum", "Melodic Tom", "Synth Drum", "Reverse Cymbal",
        "Guitar Fret Noise", "Breath Noise", "Seashore", "Bird Tweet",
        "Telephone Ring", "Helicopter", "Applause", "Gunshot"
    ];

    static readonly string[] NoteNames = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    struct MidiChannelState
    {
        public int BankMsb;
        public int BankLsb;
        public int Program;
        public int Volume;
        public int Expression;
        public int Pan;
        public int Modulation;
        public int ReverbSend;
        public int ChorusSend;
        public bool SustainPedal;
        public int PitchBend;
        public ulong ActiveNotesLow;
        public ulong ActiveNotesHigh;
        public float Activity;
        public int LastNote;
        public bool HasEvents;
    }

    readonly object _sync = new();
    readonly SmfScanResult _scan;
    readonly MidiFile _midiFile;
    readonly string _formatKey;
    readonly long _originalFileBytes;
    readonly MidiChannelState[] _channels = new MidiChannelState[MidiChannelCount];
    readonly ChipChannelScopeMixer _channelMixer = new(MidiChannelCount, AppConstants.MasterSampleRate, enableScope: false);
    readonly LoopPolicyController _loopController = new(AppConstants.MasterSampleRate);

    SoundFont _soundFont = null!;
    Synthesizer _synth = null!;
    MidiFileSequencer _sequencer = null!;
    Dictionary<(int Bank, int Patch), string> _presetNames = [];

    string _soundFontPath;
    string _soundFontName;
    int _maximumPolyphony = 128;
    bool _enableReverbAndChorus = true;
    float _speed = 1.0f;

    float[] _leftBuf = new float[2048];
    float[] _rightBuf = new float[2048];
    bool _ended;
    TimeSpan _lastSeqPosition = TimeSpan.Zero;

    /// <summary>Output IEEE float stereo 48 kHz wave format.</summary>
    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AppConstants.MasterSampleRate, AppConstants.MasterChannels);

    /// <summary>Display name of the MeltySynth engine and active SoundFont.</summary>
    public string DecoderName => $"MeltySynth ({_soundFontName})";

    /// <summary>Total sequence duration reported by MeltySynth.</summary>
    public TimeSpan Duration { get; }

    /// <summary>Indicates seeking is supported.</summary>
    public bool CanSeek => true;

    /// <summary>True once playback has finished.</summary>
    public bool IsEnded => _ended;

    /// <summary>Concise comment summarizing active SoundFont and SMF metadata.</summary>
    public string? EmbeddedComment
    {
        get
        {
            List<string> parts = [$"SoundFont: {_soundFontName}", _scan.SynthStandard];
            if (!string.IsNullOrWhiteSpace(_scan.Copyright)) parts.Add(_scan.Copyright);
            if (_scan.IsKaraoke) parts.Add("Karaoke Lyrics");
            return string.Join(" \u2022 ", parts);
        }
    }

    /// <summary>Current sequence playback timestamp.</summary>
    public TimeSpan Position
    {
        get
        {
            lock (_sync)
            {
                return _sequencer.Position;
            }
        }
    }

    #region ILoopPolicyStream Properties

    /// <summary>True when the MIDI file declares CC111, CC116/117, or a loopStart marker.</summary>
    public bool NaturallyLoops => _scan.DetectedLoopType != MidiFileLoopType.None || _scan.LoopStartTick.HasValue;

    /// <summary>Intro duration before the detected loop start point, if present.</summary>
    public TimeSpan? IntroDuration => _scan.LoopStartTime;

    /// <summary>Repeating loop body duration when a loop point is declared.</summary>
    public TimeSpan? LoopDuration => _scan.LoopStartTime is { } ls && Duration > ls
        ? Duration - ls
        : (NaturallyLoops ? Duration : null);

    /// <summary>MIDI files do not embed hardware fade-out durations.</summary>
    public TimeSpan? EmbeddedFadeDuration => null;

    /// <summary>Number of completed loop cycles elapsed.</summary>
    public int CompletedLoops => _loopController.CompletedLoops;

    /// <summary>True while executing the end-of-policy fade-out tail.</summary>
    public bool IsFadingOut => _loopController.IsFadingOut;

    /// <summary>Active loop termination policy mode.</summary>
    public LoopPolicyMode ActiveLoopPolicy => _loopController.ActiveLoopPolicy;

    /// <summary>True once playback has terminated under the active loop policy.</summary>
    public bool HasReachedPolicyEnd => _loopController.HasReachedPolicyEnd;

    /// <summary>Localized human-readable loop status badge.</summary>
    public string LoopStatusBadge => _loopController.LoopStatusBadge;

    #endregion

    #region IChipChannelStream Properties

    /// <summary>Number of simultaneous synthesis voices currently active inside MeltySynth.</summary>
    public int ActiveVoiceCount
    {
        get
        {
            lock (_sync)
            {
                return _synth.ActiveVoiceCount;
            }
        }
    }

    /// <summary>MeltySynth renders mixed stereo output rather than isolated per-channel waveforms.</summary>
    public bool SupportsPerChannelScope => false;

    /// <summary>Master sample rate reported for scope callers.</summary>
    public int ScopeSampleRate => AppConstants.MasterSampleRate;

    #endregion

    /// <summary>Opens a .mid, .midi, .kar, or RIFF .rmi file with MeltySynth and SMF metadata scanning.</summary>
    /// <param name="filePath">Absolute path to the MIDI file.</param>
    public MidiSynthStream(string filePath)
    {
        byte[] rawBytes = AudioDecoderFactory.ReadTrackBytesResilient(filePath);
        _originalFileBytes = rawBytes.Length;
        _formatKey = Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant();
        if (_formatKey == "midi") _formatKey = "mid";

        _scan = SmfMetaScanner.Scan(rawBytes);

        using (var ms = new MemoryStream(_scan.SmfBytes, writable: false))
        {
            try
            {
                _midiFile = _scan.LoopStartTick is { } loopTick
                    ? new MidiFile(ms, loopTick)
                    : (_scan.DetectedLoopType != MidiFileLoopType.None
                        ? new MidiFile(ms, _scan.DetectedLoopType)
                        : new MidiFile(ms));
            }
            catch (Exception loopParseEx) when (_scan.LoopStartTick.HasValue || _scan.DetectedLoopType != MidiFileLoopType.None)
            {
                LogSafely(
                    $"MeltySynth loop-aware SMF parse failed for '{Path.GetFileName(filePath)}'; retrying plain SMF parse: {loopParseEx.Message}",
                    isRun: IsLogEnabled);
                ms.Position = 0;
                _midiFile = new MidiFile(ms);
            }
        }

        Duration = _midiFile.Length > TimeSpan.Zero ? _midiFile.Length : TimeSpan.FromSeconds(1);
        _loopController.ConfigureTrack(NaturallyLoops);

        ResetChannelStatesLocked(preserveMutes: false);

        _soundFontPath = string.Empty;
        _soundFontName = string.Empty;
        InitializeSynthesizerWithSoundFontCascadeLocked(preferredOverridePath: null, preservePosition: false);
        Log($"Opened MidiSynthStream '{Path.GetFileName(filePath)}' (format=SMF-{_scan.SmfFormat}, soundFont='{_soundFontName}', duration={Duration.TotalSeconds:F1}s, karaoke={_scan.IsKaraoke})", isRun: IsLogEnabled);
    }

    /// <summary>Lists all available SoundFont (.sf2) filenames inside the application SoundFonts directory.</summary>
    /// <returns>Alphabetically sorted array of .sf2 filenames.</returns>
    public static string[] GetAvailableSoundFonts()
    {
        if (!Directory.Exists(AppPaths.SoundFontsDirectory)) return [];
        return Directory.GetFiles(AppPaths.SoundFontsDirectory, "*.sf2")
            .Select(Path.GetFileName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Resolves the active SoundFont file path using user preference and bundled fallbacks.</summary>
    /// <returns>Full path to an existing .sf2 file.</returns>
    public static string ResolveSoundFont()
    {
        string preferred = Settings.SelectedSoundFont.Value;
        List<string> candidates = [];
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            if (Path.IsPathRooted(preferred)) candidates.Add(preferred);
            candidates.Add(Path.Combine(AppPaths.SoundFontsDirectory, preferred));
        }

        candidates.Add(Path.Combine(AppPaths.SoundFontsDirectory, "TimGM6mb.sf2"));
        candidates.Add(Path.Combine(AppPaths.SoundFontsDirectory, "VintageDreamsWaves-v2.sf2"));
        candidates.Add(Path.Combine(AppPaths.SoundFontsDirectory, "Original-Keygen-Instruments.sf2"));

        if (Directory.Exists(AppPaths.SoundFontsDirectory))
        {
            foreach (string sf in Directory.GetFiles(AppPaths.SoundFontsDirectory, "*.sf2"))
                candidates.Add(sf);
        }

        foreach (string c in candidates)
        {
            if (File.Exists(c) && new FileInfo(c).Length > 1024)
                return c;
        }

        throw new FileNotFoundException($"No SoundFont (.sf2) found in {AppPaths.SoundFontsDirectory}.");
    }

    static SoundFont LoadCachedSoundFont(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new FileNotFoundException($"SoundFont (.sf2) file not found: '{path}'.", path);

        string full = Path.GetFullPath(path);
        FileInfo fi = new(full);
        if (fi.Length <= 1024)
            throw new InvalidDataException($"SoundFont (.sf2) '{Path.GetFileName(full)}' is too small ({fi.Length} bytes).");

        DateTime mtime = fi.LastWriteTimeUtc;
        if (SoundFontCache.TryGetValue(full, out var entry) && entry.LastWriteUtc == mtime)
            return entry.Font;

        try
        {
            var loaded = new SoundFont(full);
            if (loaded.Presets.Count == 0)
                throw new InvalidDataException($"SoundFont '{Path.GetFileName(full)}' contains zero MIDI presets.");
            SoundFontCache[full] = (mtime, loaded);
            return loaded;
        }
        catch
        {
            SoundFontCache.TryRemove(full, out _);
            throw;
        }
    }

    static string? ResolveConfiguredPrimarySoundFontPath(string? preferredOverridePath)
    {
        if (!string.IsNullOrWhiteSpace(preferredOverridePath))
        {
            string explicitCandidate = Path.IsPathRooted(preferredOverridePath)
                ? preferredOverridePath
                : Path.Combine(AppPaths.SoundFontsDirectory, preferredOverridePath);
            if (File.Exists(explicitCandidate))
                return Path.GetFullPath(explicitCandidate);
        }

        string preferred = Settings.SelectedSoundFont.Value;
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            if (Path.IsPathRooted(preferred) && File.Exists(preferred))
                return Path.GetFullPath(preferred);

            string inSoundFonts = Path.Combine(AppPaths.SoundFontsDirectory, preferred);
            if (File.Exists(inSoundFonts))
                return Path.GetFullPath(inSoundFonts);
        }

        return null;
    }

    void InitializeSynthesizerWithSoundFontCascadeLocked(string? preferredOverridePath, bool preservePosition)
    {
        string bundledPath = Path.GetFullPath(Path.Combine(AppPaths.SoundFontsDirectory, "TimGM6mb.sf2"));
        string? primaryCandidate = ResolveConfiguredPrimarySoundFontPath(preferredOverridePath);
        HashSet<string> attempted = new(StringComparer.OrdinalIgnoreCase);
        List<Exception> failures = [];

        try
        {
            string tier1Path = primaryCandidate ?? bundledPath;
            attempted.Add(tier1Path);
            ActivateSoundFontAndRebuildLocked(tier1Path, preservePosition);
            return;
        }
        catch (Exception tier1Ex)
        {
            failures.Add(tier1Ex);
            LogSafely(
                $"MIDI SoundFont Tier 1 failed ('{primaryCandidate ?? bundledPath}'); falling back to bundled TimGM6mb.sf2: {tier1Ex.Message}",
                isRun: IsLogEnabled);

            try
            {
                if (!attempted.Add(bundledPath))
                    throw new InvalidOperationException("Bundled TimGM6mb.sf2 was already attempted in Tier 1 and failed.", tier1Ex);

                ActivateSoundFontAndRebuildLocked(bundledPath, preservePosition);
                LogSafely($"MIDI SoundFont Tier 2 recovery succeeded with bundled '{Path.GetFileName(bundledPath)}'.", isRun: IsLogEnabled);
                return;
            }
            catch (Exception tier2Ex)
            {
                if (!ReferenceEquals(tier2Ex.InnerException, tier1Ex))
                    failures.Add(tier2Ex);

                LogSafely(
                    $"MIDI SoundFont Tier 2 ('TimGM6mb.sf2') unavailable; scanning '{AppPaths.SoundFontsDirectory}' for any valid .sf2: {tier2Ex.Message}",
                    isRun: IsLogEnabled);

                try
                {
                    if (!Directory.Exists(AppPaths.SoundFontsDirectory))
                        throw new DirectoryNotFoundException($"SoundFonts directory does not exist: '{AppPaths.SoundFontsDirectory}'.");

                    string[] allSf2Files = Directory.GetFiles(AppPaths.SoundFontsDirectory, "*.sf2")
                        .OrderBy(static p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
                        .ToArray();

                    foreach (string sfCandidate in allSf2Files)
                    {
                        string fullCandidate = Path.GetFullPath(sfCandidate);
                        if (!attempted.Add(fullCandidate))
                            continue;

                        try
                        {
                            ActivateSoundFontAndRebuildLocked(fullCandidate, preservePosition);
                            LogSafely(
                                $"MIDI SoundFont Tier 3 directory scan recovered using '{Path.GetFileName(fullCandidate)}'.",
                                isRun: IsLogEnabled);
                            return;
                        }
                        catch (Exception scanEx)
                        {
                            failures.Add(scanEx);
                            LogSafely(
                                $"MIDI SoundFont directory candidate '{Path.GetFileName(fullCandidate)}' rejected: {scanEx.Message}",
                                isRun: IsLogEnabled);
                        }
                    }

                    throw new FileNotFoundException($"No valid SoundFont (.sf2) could be loaded from '{AppPaths.SoundFontsDirectory}'.");
                }
                catch (Exception tier3Ex)
                {
                    failures.Add(tier3Ex);
                    throw new AggregateException(
                        "All 3 SoundFont (.sf2) recovery tiers failed (Configured .sf2 -> TimGM6mb.sf2 -> SoundFonts directory scan).",
                        failures);
                }
            }
        }
    }

    void ActivateSoundFontAndRebuildLocked(string sfPath, bool preservePosition)
    {
        _soundFontPath = sfPath;
        _soundFontName = Path.GetFileName(sfPath);
        RebuildSynthesizerLocked(preservePosition);
    }

    void ResetChannelStatesLocked(bool preserveMutes)
    {
        if (!preserveMutes)
            _channelMixer.ResetMutes();
        for (int i = 0; i < MidiChannelCount; i++)
        {
            _channels[i] = new MidiChannelState
            {
                Volume = 100,
                Expression = 127,
                Pan = 64,
                LastNote = -1
            };
        }
    }

    bool ShouldSequencerLoopLocked() => _loopController.ShouldLoop;

    void RebuildSynthesizerLocked(bool preservePosition)
    {
        TimeSpan savedPos = preservePosition && _sequencer is not null ? _sequencer.Position : TimeSpan.Zero;

        _soundFont = LoadCachedSoundFont(_soundFontPath);
        _presetNames = BuildPresetLookup(_soundFont);

        var settings = new SynthesizerSettings(AppConstants.MasterSampleRate)
        {
            BlockSize = 64,
            MaximumPolyphony = _maximumPolyphony,
            EnableReverbAndChorus = _enableReverbAndChorus
        };

        _synth = new Synthesizer(_soundFont, settings);
        _sequencer = new MidiFileSequencer(_synth)
        {
            Speed = _speed,
            OnSendMessage = HandleMidiMessage
        };

        ResetChannelStatesLocked(preserveMutes: true);
        _sequencer.Play(_midiFile, loop: ShouldSequencerLoopLocked());
        _lastSeqPosition = TimeSpan.Zero;
        _ended = false;

        if (preservePosition && savedPos > TimeSpan.Zero)
            FastForwardSequencerLocked(savedPos);
    }

    static Dictionary<(int Bank, int Patch), string> BuildPresetLookup(SoundFont sf)
    {
        Dictionary<(int Bank, int Patch), string> dict = new(sf.Presets.Count);
        foreach (var preset in sf.Presets)
            dict[(preset.BankNumber, preset.PatchNumber)] = preset.Name;
        return dict;
    }

    void HandleMidiMessage(Synthesizer synth, int channel, int command, int data1, int data2)
    {
        if ((uint)channel >= MidiChannelCount)
        {
            synth.ProcessMidiMessage(channel, command, data1, data2);
            return;
        }

        ref MidiChannelState state = ref _channels[channel];
        state.HasEvents = true;

        switch (command)
        {
            case 0x90 when data2 > 0: // Note On
                SetNoteBit(ref state, data1, active: true);
                state.LastNote = data1;
                float vel = data2 / 127f;
                if (vel > state.Activity) state.Activity = vel;
                if (_channelMixer.IsAudible(channel))
                    synth.ProcessMidiMessage(channel, command, data1, data2);
                return;

            case 0x80: // Note Off
            case 0x90: // Note On velocity 0
                SetNoteBit(ref state, data1, active: false);
                synth.ProcessMidiMessage(channel, command, data1, data2);
                return;

            case 0xC0: // Program Change
                state.Program = data1 & 0x7F;
                synth.ProcessMidiMessage(channel, command, data1, data2);
                return;

            case 0xB0: // Control Change
                switch (data1)
                {
                    case 0: state.BankMsb = data2; break;
                    case 1: state.Modulation = data2; break;
                    case 7: state.Volume = data2; break;
                    case 10: state.Pan = data2; break;
                    case 11: state.Expression = data2; break;
                    case 32: state.BankLsb = data2; break;
                    case 64: state.SustainPedal = data2 >= 64; break;
                    case 91: state.ReverbSend = data2; break;
                    case 93: state.ChorusSend = data2; break;
                    case 120:
                    case 123:
                        state.ActiveNotesLow = 0;
                        state.ActiveNotesHigh = 0;
                        break;
                }
                synth.ProcessMidiMessage(channel, command, data1, data2);
                return;

            case 0xE0: // Pitch Bend
                state.PitchBend = ((data2 << 7) | data1) - 8192;
                synth.ProcessMidiMessage(channel, command, data1, data2);
                return;

            default:
                synth.ProcessMidiMessage(channel, command, data1, data2);
                return;
        }
    }

    static void SetNoteBit(ref MidiChannelState state, int note, bool active)
    {
        if ((uint)note >= 128) return;
        if (note < 64)
        {
            ulong bit = 1UL << note;
            if (active) state.ActiveNotesLow |= bit;
            else state.ActiveNotesLow &= ~bit;
        }
        else
        {
            ulong bit = 1UL << (note - 64);
            if (active) state.ActiveNotesHigh |= bit;
            else state.ActiveNotesHigh &= ~bit;
        }
    }

    string ResolveProgramNameLocked(int ch)
    {
        var st = _channels[ch];
        if (ch == 9)
        {
            if (_presetNames.TryGetValue((128, st.Program), out string? drumName) && !string.IsNullOrWhiteSpace(drumName))
                return drumName;
            if (_presetNames.TryGetValue((128, 0), out string? stdDrum) && !string.IsNullOrWhiteSpace(stdDrum))
                return stdDrum;
            return "Standard Drum Kit";
        }

        if (_presetNames.TryGetValue((st.BankMsb, st.Program), out string? exact) && !string.IsNullOrWhiteSpace(exact))
            return exact;
        if (_presetNames.TryGetValue((0, st.Program), out string? bank0) && !string.IsNullOrWhiteSpace(bank0))
            return bank0;
        return (uint)st.Program < GmProgramNames.Length ? GmProgramNames[st.Program] : $"Patch {st.Program}";
    }

    #region ILoopPolicyStream Implementation

    /// <summary>Applies a loop policy configuration to the live MIDI sequencer.</summary>
    /// <param name="config">Loop policy configuration.</param>
    public void ApplyLoopPolicy(LoopPolicyConfig config)
    {
        lock (_sync)
        {
            bool prevShouldLoop = ShouldSequencerLoopLocked();
            _loopController.ApplyPolicy(config);

            bool nextShouldLoop = ShouldSequencerLoopLocked();
            if (prevShouldLoop != nextShouldLoop)
            {
                TimeSpan pos = _sequencer.Position;
                _synth.Reset();
                ResetChannelStatesLocked(preserveMutes: true);
                _sequencer.Play(_midiFile, loop: nextShouldLoop);
                _lastSeqPosition = TimeSpan.Zero;
                _ended = false;
                if (pos > TimeSpan.Zero)
                    FastForwardSequencerLocked(pos);
            }
        }
    }

    #endregion

    #region Audio Streaming & Seek

    /// <summary>Renders 48 kHz interleaved stereo float audio from MeltySynth.</summary>
    /// <param name="buffer">Destination stereo float buffer.</param>
    /// <param name="offset">Start offset in <paramref name="buffer"/>.</param>
    /// <param name="count">Number of float samples requested.</param>
    /// <returns>Number of float samples written.</returns>
    public int Read(float[] buffer, int offset, int count)
    {
        lock (_sync)
        {
            if (_ended) return 0;
            int frames = count / 2;
            if (frames <= 0) return 0;

            if (_leftBuf.Length < frames)
            {
                _leftBuf = new float[frames];
                _rightBuf = new float[frames];
            }

            // Decay per-channel activity indicators smoothly by block duration
            float decay = MathF.Exp(-(float)frames / (AppConstants.MasterSampleRate * 0.18f));
            for (int c = 0; c < MidiChannelCount; c++)
                _channels[c].Activity *= decay;

            _sequencer.Render(_leftBuf.AsSpan(0, frames), _rightBuf.AsSpan(0, frames));

            TimeSpan nowPos = _sequencer.Position;
            if (ShouldSequencerLoopLocked() && nowPos + TimeSpan.FromMilliseconds(250) < _lastSeqPosition)
                _loopController.NotifyLoopCompleted();
            _lastSeqPosition = nowPos;

            _loopController.AdvanceFrames(frames);

            for (int i = 0; i < frames; i++)
            {
                buffer[offset + i * 2] = _leftBuf[i];
                buffer[offset + i * 2 + 1] = _rightBuf[i];
            }

            if (_loopController.ApplyFade(buffer.AsSpan(offset, frames * 2), frames))
                _ended = true;

            if (!ShouldSequencerLoopLocked() && _sequencer.EndOfSequence && _sequencer.Position >= Duration)
            {
                _loopController.MarkEnded();
                _ended = true;
            }

            return frames * 2;
        }
    }

    /// <summary>Seeks playback to the specified timeline position by resetting and fast-forwarding the sequencer.</summary>
    /// <param name="position">Target playback timestamp.</param>
    public void Seek(TimeSpan position)
    {
        lock (_sync)
        {
            _synth.Reset();
            ResetChannelStatesLocked(preserveMutes: true);
            _sequencer.Play(_midiFile, loop: ShouldSequencerLoopLocked());
            _ended = false;
            _lastSeqPosition = TimeSpan.Zero;
            FastForwardSequencerLocked(position);
            _loopController.ResetOnSeek(_sequencer.Position);
        }
    }

    void FastForwardSequencerLocked(TimeSpan position)
    {
        double clampedSec = Math.Clamp(position.TotalSeconds, 0, Duration.TotalSeconds);
        int skipFrames = (int)(clampedSec * AppConstants.MasterSampleRate / Math.Max(0.25f, _speed));
        const int chunk = 2048;
        if (_leftBuf.Length < chunk)
        {
            _leftBuf = new float[chunk];
            _rightBuf = new float[chunk];
        }
        while (skipFrames > 0)
        {
            int step = Math.Min(chunk, skipFrames);
            _sequencer.Render(_leftBuf.AsSpan(0, step), _rightBuf.AsSpan(0, step));
            skipFrames -= step;
        }
        _lastSeqPosition = _sequencer.Position;
    }

    #endregion

    #region IChipChannelStream & Legacy Channel Controls

    /// <summary>Returns live status for all 16 MIDI channels including SoundFont preset names and activity.</summary>
    /// <returns>Ordered list of 16 channel snapshots.</returns>
    public IReadOnlyList<ChipChannelInfo> GetChipChannels()
    {
        lock (_sync)
        {
            ChipChannelInfo[] result = new ChipChannelInfo[MidiChannelCount];
            for (int c = 0; c < MidiChannelCount; c++)
            {
                ref readonly MidiChannelState st = ref _channels[c];
                bool audible = _channelMixer.IsAudible(c);
                string programName = ResolveProgramNameLocked(c);
                string label = _scan.ChannelTrackNames.TryGetValue(c, out string? trkName) && !string.IsNullOrWhiteSpace(trkName)
                    ? $"Ch {c + 1:D2} {trkName} ({programName})"
                    : $"Ch {c + 1:D2} {programName}";

                float pan = Math.Clamp(st.Pan / 127f, 0f, 1f);
                float act = !audible ? 0f : Math.Clamp(st.Activity, 0f, 1f);
                float vuL = act * MathF.Min(1f, (1f - pan) * 1.4f + 0.3f);
                float vuR = act * MathF.Min(1f, pan * 1.4f + 0.3f);

                string noteText = st.LastNote >= 0 && (st.ActiveNotesLow != 0 || st.ActiveNotesHigh != 0)
                    ? FormatMidiNote(st.LastNote)
                    : string.Empty;
                float freqHz = !string.IsNullOrEmpty(noteText)
                    ? 440f * MathF.Pow(2f, (st.LastNote - 69) / 12f)
                    : 0f;

                result[c] = new ChipChannelInfo(
                    Index: c,
                    Name: label,
                    Group: c == 9 ? "Percussion" : _scan.SynthStandard,
                    HardwareBadge: c == 9 ? "DRUM" : $"P{st.Program:D3}",
                    Muted: !audible,
                    Soloed: _channelMixer.IsSoloed(c),
                    VuLeft: vuL,
                    VuRight: vuR,
                    ActiveNoteText: noteText,
                    FrequencyHz: freqHz);
            }
            return result;
        }
    }

    /// <summary>Mutes or unmutes a single MIDI channel, silencing held voices immediately.</summary>
    /// <param name="channelIndex">Zero-based MIDI channel index (0..15).</param>
    /// <param name="muted">True to mute; false to unmute.</param>
    public void SetChipChannelMute(int channelIndex, bool muted)
    {
        lock (_sync)
        {
            if (!_channelMixer.SetMute(channelIndex, muted)) return;
            SilenceInaudibleChannelsLocked();
        }
    }

    /// <summary>Toggles solo isolation on one MIDI channel.</summary>
    /// <param name="channelIndex">Zero-based MIDI channel index (0..15).</param>
    public void ToggleChipChannelSolo(int channelIndex) => SoloChannel(channelIndex);

    /// <summary>Inverts mute state across all 16 MIDI channels.</summary>
    public void InvertChipChannelMute() => InvertChannelMutes();

    /// <summary>Unmutes all 16 MIDI channels.</summary>
    public void ResetChipChannelMutes() => UnmuteAllChannels();

    /// <summary>Not supported by MeltySynth; always returns 0.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="destination">Target sample span.</param>
    /// <returns>Always 0.</returns>
    public int CopyChannelScope(int channelIndex, Span<float> destination) => 0;

    /// <summary>Toggles mute state on one MIDI channel.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True when updated.</returns>
    public bool ToggleChannelMute(int channel)
    {
        lock (_sync)
        {
            if (!_channelMixer.ToggleMute(channel)) return false;
            SilenceInaudibleChannelsLocked();
            return true;
        }
    }

    /// <summary>Solos or unsolos one MIDI channel.</summary>
    /// <param name="channel">Zero-based channel index.</param>
    /// <returns>True when updated.</returns>
    public bool SoloChannel(int channel)
    {
        lock (_sync)
        {
            if (!_channelMixer.ToggleSolo(channel)) return false;
            SilenceInaudibleChannelsLocked();
            return true;
        }
    }

    /// <summary>Inverts mute state across all 16 MIDI channels.</summary>
    /// <returns>True when updated.</returns>
    public bool InvertChannelMutes()
    {
        lock (_sync)
        {
            if (!_channelMixer.InvertMutes()) return false;
            SilenceInaudibleChannelsLocked();
            return true;
        }
    }

    /// <summary>Applies a mute predicate across all 16 MIDI channels.</summary>
    /// <param name="shouldMute">Predicate receiving channel index and channel count.</param>
    /// <returns>True when updated.</returns>
    public bool SetChannelMuteMask(Func<int, int, bool> shouldMute)
    {
        lock (_sync)
        {
            if (!_channelMixer.SetMuteMask(shouldMute)) return false;
            SilenceInaudibleChannelsLocked();
            return true;
        }
    }

    /// <summary>Unmutes all 16 MIDI channels.</summary>
    public void UnmuteAllChannels()
    {
        lock (_sync)
        {
            _channelMixer.ResetMutes();
        }
    }

    void SilenceInaudibleChannelsLocked()
    {
        for (int c = 0; c < MidiChannelCount; c++)
            if (!_channelMixer.IsAudible(c)) _synth.NoteOffAll(c, immediate: true);
    }

    #endregion

    #region IChipHardwareOptions Implementation

    /// <summary>Stable hardware persistence scope key for MIDI synthesizer preferences.</summary>
    public string HardwareScopeKey => "midi";

    /// <summary>Returns one-click GM synthesizer presets (GM Hall vs Dry Synth).</summary>
    /// <returns>Ordered list of MIDI hardware presets.</returns>
    public IReadOnlyList<HardwarePresetSpec> GetHardwarePresets() =>
    [
        new HardwarePresetSpec(
            Id: "concert_hall",
            Label: "GM Hall (Reverb+Chorus)",
            Description: "Enables General MIDI concert hall reverb and chorus with 128-voice polyphony.",
            Values: new Dictionary<string, string>
            {
                ["reverb_chorus"] = "true",
                ["max_polyphony"] = "128"
            }),
        new HardwarePresetSpec(
            Id: "dry_direct",
            Label: "Dry Synth",
            Description: "Bypasses GM reverb and chorus for direct, dry SoundFont wavetable output.",
            Values: new Dictionary<string, string>
            {
                ["reverb_chorus"] = "false",
                ["max_polyphony"] = "128"
            })
    ];

    /// <summary>Returns live SoundFont selection, Reverb/Chorus, Polyphony, and Speed options.</summary>
    /// <returns>Ordered hardware option specifications.</returns>
    public IReadOnlyList<HardwareOptionSpec> GetHardwareOptions()
    {
        lock (_sync)
        {
            string[] available = GetAvailableSoundFonts();
            List<HardwareOptionChoice> sfChoices = [];
            foreach (string sf in available)
                sfChoices.Add(new HardwareOptionChoice(sf, Path.GetFileNameWithoutExtension(sf)));
            if (sfChoices.Count == 0)
                sfChoices.Add(new HardwareOptionChoice(_soundFontName, Path.GetFileNameWithoutExtension(_soundFontName)));

            return
            [
                new HardwareOptionSpec(
                    Id: "soundfont",
                    Label: "SoundFont Bank (.sf2)",
                    Description: "Hot-swaps the active SoundFont wavetable bank live while preserving playback position.",
                    Group: "Synth",
                    Unit: "",
                    Kind: HardwareOptionKind.Choice,
                    Choices: sfChoices,
                    CurrentValue: _soundFontName,
                    RequiresRestart: true),

                new HardwareOptionSpec(
                    Id: "reverb_chorus",
                    Label: "GM Reverb & Chorus",
                    Description: "Toggles MeltySynth's built-in General MIDI reverb and chorus effects processors.",
                    Group: "FX",
                    Unit: "",
                    Kind: HardwareOptionKind.Toggle,
                    CurrentValue: _enableReverbAndChorus ? "true" : "false",
                    RequiresRestart: true),

                new HardwareOptionSpec(
                    Id: "max_polyphony",
                    Label: "Maximum Polyphony",
                    Description: "Voice ceiling for dense orchestral or Black MIDI arrangements (64..256).",
                    Group: "Synth",
                    Unit: "voices",
                    Kind: HardwareOptionKind.Choice,
                    Choices:
                    [
                        new("64", "64 Voices"),
                        new("128", "128 Voices"),
                        new("256", "256 Voices")
                    ],
                    CurrentValue: _maximumPolyphony.ToString(CultureInfo.InvariantCulture),
                    RequiresRestart: true),

                new HardwareOptionSpec(
                    Id: "speed",
                    Label: "Sequencer Speed",
                    Description: "Changes MIDI playback tempo without altering musical pitch.",
                    Group: "Clock",
                    Unit: "x",
                    Kind: HardwareOptionKind.Range,
                    Min: 0.5,
                    Max: 2.0,
                    Step: 0.05,
                    CurrentValue: _speed.ToString("0.00", CultureInfo.InvariantCulture),
                    PersistPreference: false)
            ];
        }
    }

    /// <summary>Applies a MIDI synthesizer option, hot-swapping SoundFont or synth settings cleanly when required.</summary>
    /// <param name="optionId">Option identifier.</param>
    /// <param name="value">Invariant string value.</param>
    /// <returns>True when applied.</returns>
    public bool ApplyHardwareOption(string optionId, string value)
    {
        lock (_sync)
        {
            switch (optionId)
            {
                case "soundfont":
                {
                    string candidate = Path.IsPathRooted(value) ? value : Path.Combine(AppPaths.SoundFontsDirectory, value);
                    if (!File.Exists(candidate)) return false;
                    string previousPath = _soundFontPath;
                    string previousName = _soundFontName;
                    try
                    {
                        ActivateSoundFontAndRebuildLocked(Path.GetFullPath(candidate), preservePosition: true);
                        Settings.SelectedSoundFont.Value = _soundFontName;
                        return true;
                    }
                    catch (Exception sfSwapEx)
                    {
                        LogSafely(
                            $"Hot-swap to SoundFont '{value}' failed; restoring previous or fallback SoundFont: {sfSwapEx.Message}",
                            isRun: IsLogEnabled);
                        try
                        {
                            if (!string.IsNullOrWhiteSpace(previousPath) && File.Exists(previousPath))
                            {
                                ActivateSoundFontAndRebuildLocked(previousPath, preservePosition: true);
                            }
                            else
                            {
                                InitializeSynthesizerWithSoundFontCascadeLocked(preferredOverridePath: null, preservePosition: true);
                            }
                        }
                        catch (Exception restoreEx)
                        {
                            LogSafely($"SoundFont fallback recovery after failed hot-swap also failed: {restoreEx}", isRun: IsLogEnabled);
                        }
                        return false;
                    }
                }

                case "reverb_chorus":
                    if (!bool.TryParse(value, out bool fx)) return false;
                    if (_enableReverbAndChorus == fx) return true;
                    _enableReverbAndChorus = fx;
                    RebuildSynthesizerLocked(preservePosition: true);
                    return true;

                case "max_polyphony":
                    if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int poly)) return false;
                    int clamped = poly is 64 or 128 or 256 ? poly : Math.Clamp(poly, 32, 256);
                    if (_maximumPolyphony == clamped) return true;
                    _maximumPolyphony = clamped;
                    RebuildSynthesizerLocked(preservePosition: true);
                    return true;

                case "speed":
                    if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float spd)) return false;
                    _speed = Math.Clamp(spd, 0.5f, 2.0f);
                    _sequencer.Speed = _speed;
                    return true;

                default:
                    return false;
            }
        }
    }

    #endregion

    #region IRichCultureMetadata & IMathWaveTelemetry Implementations

    /// <summary>Returns SMF/KAR/RMI cultural metadata, SoundFont credits, markers, and synchronized karaoke lyrics.</summary>
    /// <returns>Immutable rich culture snapshot.</returns>
    public RichCultureSnapshot GetCultureMetadata()
    {
        lock (_sync)
        {
            var sfInfo = _soundFont.Info;
            double initialBpm = _scan.TempoMap.Count > 0 ? _scan.TempoMap[0].Bpm : 120.0;
            string initialMeter = _scan.TimeSignatures.Count > 0 ? _scan.TimeSignatures[0].Label : "4/4";

            List<CultureField> fields =
            [
                new("Decoder Engine", "MeltySynth", "Engine"),
                new("MIDI Standard", _scan.SynthStandard, "Format"),
                new("SMF Format", $"Type {_scan.SmfFormat} ({_scan.TrackCount} tracks, {_scan.TicksPerQuarter} PPQN)", "Format"),
                new("Tempo / Meter", $"{initialBpm:F1} BPM • {initialMeter}", "Music"),
                new("SoundFont", string.IsNullOrWhiteSpace(sfInfo.BankName) ? _soundFontName : $"{sfInfo.BankName} ({_soundFontName})", "SoundFont"),
                new("Presets", _soundFont.Presets.Count.ToString(CultureInfo.InvariantCulture), "SoundFont")
            ];

            if (_scan.WasRiffWrapped)
                fields.Add(new CultureField("Container", "RIFF RMID (unwrapped natively)", "Format"));
            if (!string.IsNullOrWhiteSpace(_scan.KeySignature))
                fields.Add(new CultureField("Key Signature", _scan.KeySignature, "Music"));
            if (!string.IsNullOrWhiteSpace(_scan.Copyright))
                fields.Add(new CultureField("Copyright", _scan.Copyright, "Release"));
            if (!string.IsNullOrWhiteSpace(_scan.Language))
                fields.Add(new CultureField("Karaoke Language", _scan.Language, "Karaoke"));
            if (NaturallyLoops)
            {
                string loopInfo = _scan.LoopStartTime is { } lt
                    ? $"Marker loopStart @ {lt:m\\:ss\\.ff}"
                    : $"Game MIDI Loop ({_scan.DetectedLoopType})";
                fields.Add(new CultureField("Loop Point", loopInfo, "Loop"));
            }
            if (!string.IsNullOrWhiteSpace(sfInfo.Author))
                fields.Add(new CultureField("SF2 Author", sfInfo.Author, "SoundFont"));
            if (!string.IsNullOrWhiteSpace(sfInfo.Copyright))
                fields.Add(new CultureField("SF2 Copyright", sfInfo.Copyright, "SoundFont"));
            if (!string.IsNullOrWhiteSpace(sfInfo.TargetSoundEngine))
                fields.Add(new CultureField("SF2 Engine", $"{sfInfo.TargetSoundEngine} v{sfInfo.Version.Major}.{sfInfo.Version.Minor}", "SoundFont"));
            if (!string.IsNullOrWhiteSpace(sfInfo.CeationDate))
                fields.Add(new CultureField("SF2 Created", sfInfo.CeationDate, "SoundFont"));

            List<CultureSection> sections = [];
            if (!string.IsNullOrWhiteSpace(_scan.Comments))
                sections.Add(new CultureSection("MIDI Notes", CultureSectionKind.Preformatted, _scan.Comments));
            if (_scan.TrackNames.Count > 0)
                sections.Add(new CultureSection($"Tracks ({_scan.TrackNames.Count})", CultureSectionKind.List, Lines: _scan.TrackNames));
            if (_scan.InstrumentNames.Count > 0)
                sections.Add(new CultureSection("Instrument Labels", CultureSectionKind.List, Lines: _scan.InstrumentNames));
            if (!string.IsNullOrWhiteSpace(sfInfo.Comments))
                sections.Add(new CultureSection("SoundFont Credits", CultureSectionKind.Text, sfInfo.Comments));

            const int pcmBytesPerSec = AppConstants.MasterSampleRate * AppConstants.MasterChannels * 2;
            var compression = new CompressionStats(_originalFileBytes, _scan.SmfBytes.Length, Duration, pcmBytesPerSec);

            return new RichCultureSnapshot(
                FormatKey: _formatKey,
                Title: _scan.Title,
                Artist: _scan.Artist,
                OriginalFileBytes: _originalFileBytes,
                DecodedPcmBytesPerSecond: pcmBytesPerSec,
                Compression: compression,
                SectionMarkers: _scan.SectionMarkers,
                DemosceneNotes: _scan.TrackNames,
                Fields: fields,
                Sections: sections,
                SyncedLyrics: _scan.SyncedLyrics);
        }
    }

    /// <summary>Captures live 128-key piano roll bitmasks, controller values, BPM, meter, and polyphony telemetry.</summary>
    /// <returns>Telemetry snapshot containing a <see cref="PianoRoll128VisualBlock"/> and live CC matrix.</returns>
    public MathWaveTelemetrySnapshot? GetMathWaveTelemetry()
    {
        lock (_sync)
        {
            double posSec = _sequencer.Position.TotalSeconds;
            double liveBpm = LookupBpmAt(posSec);
            string liveMeter = LookupMeterAt(posSec);

            List<PianoRollChannelRow> pianoRows = new(MidiChannelCount);
            List<IReadOnlyList<string>> tableRows = new(MidiChannelCount);

            for (int c = 0; c < MidiChannelCount; c++)
            {
                ref readonly MidiChannelState st = ref _channels[c];
                string programName = ResolveProgramNameLocked(c);
                string chName = _scan.ChannelTrackNames.TryGetValue(c, out string? trk) && !string.IsNullOrWhiteSpace(trk)
                    ? $"Ch {c + 1:D2} {trk}"
                    : $"Ch {c + 1:D2}";

                bool audible = _channelMixer.IsAudible(c);
                float normBend = Math.Clamp(st.PitchBend / 8192f, -1f, 1f);
                pianoRows.Add(new PianoRollChannelRow(
                    Channel: c,
                    Name: chName,
                    ActiveNotesLow: st.ActiveNotesLow,
                    ActiveNotesHigh: st.ActiveNotesHigh,
                    PitchBend: normBend,
                    ProgramName: programName,
                    Activity: !audible ? 0f : Math.Clamp(st.Activity, 0f, 1f)));

                int heldNotes = BitOperations.PopCount(st.ActiveNotesLow)
                    + BitOperations.PopCount(st.ActiveNotesHigh);
                string keyText = heldNotes > 0 && st.LastNote >= 0
                    ? $"{FormatMidiNote(st.LastNote)} ({heldNotes})"
                    : "--";

                tableRows.Add(
                [
                    chName,
                    programName,
                    keyText,
                    $"{st.Volume:D3}/{st.Expression:D3}",
                    $"{st.Pan - 64:+00;-00;00}",
                    $"M{st.Modulation:D2} R{st.ReverbSend:D2} C{st.ChorusSend:D2}{(st.SustainPedal ? " SUS" : string.Empty)}",
                    $"{st.PitchBend:+0000;-0000;0000}",
                    !audible ? "MUTE" : (st.HasEvents ? "ON" : "IDLE")
                ]);
            }

            string keyPart = string.IsNullOrWhiteSpace(_scan.KeySignature) ? string.Empty : $" | {_scan.KeySignature}";
            string subtitle = $"{_scan.SynthStandard} | {liveBpm:F1} BPM ({liveMeter}){keyPart} | Voices {_synth.ActiveVoiceCount}/{_maximumPolyphony} | {_soundFontName}";

            var table = new LiveTelemetryTable(
                Subtitle: subtitle,
                Columns: ["Channel", "Preset", "Notes", "Vol/Exp", "Pan", "CC / Pedal", "Bend", "State"],
                Rows: tableRows);

            var pianoBlock = new PianoRoll128VisualBlock(
                Title: "128-Key Live MIDI Piano Roll",
                Group: "MIDI",
                Channels: pianoRows,
                Caption: Strings.ChipLabCaptionPianoRoll);

            return new MathWaveTelemetrySnapshot($"{_scan.SynthStandard} · 16 CH", table, [pianoBlock]);
        }
    }

    double LookupBpmAt(double sec)
    {
        double bpm = 120.0;
        for (int i = 0; i < _scan.TempoMap.Count; i++)
        {
            if (_scan.TempoMap[i].TimeSeconds <= sec + 0.001) bpm = _scan.TempoMap[i].Bpm;
            else break;
        }
        return bpm * _speed;
    }

    string LookupMeterAt(double sec)
    {
        string meter = "4/4";
        for (int i = 0; i < _scan.TimeSignatures.Count; i++)
        {
            if (_scan.TimeSignatures[i].TimeSeconds <= sec + 0.001) meter = _scan.TimeSignatures[i].Label;
            else break;
        }
        return meter;
    }

    static string FormatMidiNote(int note)
    {
        int clamped = Math.Clamp(note, 0, 127);
        return $"{NoteNames[clamped % 12]}{(clamped / 12) - 1}";
    }

    #endregion

    /// <summary>Releases managed stream state (cached SoundFont remains reusable across tracks).</summary>
    public void Dispose() { }
}
