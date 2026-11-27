namespace MyCoolPlayer.MainProject.Services.Audio.Capabilities;

#region Rich Culture Metadata

/// <summary>Describes how a structured culture section should be rendered in the Format &amp; Culture view.</summary>
public enum CultureSectionKind
{
    /// <summary>Standard wrapped prose paragraph.</summary>
    Text = 0,

    /// <summary>Monospace preformatted text preserving ASCII alignment and spacing.</summary>
    Preformatted = 1,

    /// <summary>Structured list of labeled key-value metadata fields.</summary>
    KeyValue = 2,

    /// <summary>Song lyrics or vocal script block.</summary>
    Lyrics = 3,

    /// <summary>Bulleted or sequential list of short items.</summary>
    List = 4
}

/// <summary>
/// File-size and decoded-PCM comparison parameters used to compute lossless compression ratios
/// without dividing by zero on infinite-loop or variable-rate streams.
/// </summary>
/// <param name="OriginalBytes">Encoded file size on disk in bytes.</param>
/// <param name="UnpackedBytes">Uncompressed container or payload size in bytes, or <see cref="OriginalBytes"/> if not packed.</param>
/// <param name="ReferenceDuration">Reference playback duration used to estimate decoded PCM volume.</param>
/// <param name="PcmBytesPerSec">Decoded PCM throughput in bytes per second (for example 192000 for 48 kHz 16-bit stereo).</param>
/// <param name="ExactRatioOverride">Optional exact ratio override when a format defines a fixed compression factor (such as Codec2).</param>
public sealed record CompressionStats(
    long OriginalBytes,
    long UnpackedBytes,
    TimeSpan ReferenceDuration,
    int PcmBytesPerSec,
    double? ExactRatioOverride = null);

/// <summary>Metadata entry describing one selectable subsong or track inside a multi-tune container.</summary>
/// <param name="Index">Zero-based subsong index.</param>
/// <param name="Title">Display title of the subsong.</param>
/// <param name="Duration">Reported duration of the subsong, or <see cref="TimeSpan.Zero"/> when unbounded.</param>
public sealed record SubsongInfo(int Index, string Title, TimeSpan Duration);

/// <summary>Named timeline marker such as a song section, MIDI marker, or loop boundary.</summary>
/// <param name="Time">Timeline timestamp of the marker.</param>
/// <param name="Label">Short human-readable marker label.</param>
public readonly record struct TrackSectionMarker(TimeSpan Time, string Label);

/// <summary>Single labeled metadata entry displayed in a culture details grid or section.</summary>
/// <param name="Label">Field name shown to the user.</param>
/// <param name="Value">Formatted field value.</param>
/// <param name="Group">Logical grouping category for the field.</param>
/// <param name="Monospace">True when the value should render in a monospace font.</param>
public sealed record CultureField(string Label, string Value, string Group = "", bool Monospace = false);

/// <summary>Self-describing structured content section supplied by a decoder for the Culture panel.</summary>
/// <param name="Title">Section heading.</param>
/// <param name="Kind">Visual presentation kind for the section.</param>
/// <param name="Content">Primary text body for text, preformatted, or lyrics sections.</param>
/// <param name="Lines">Optional ordered list of lines for list or preformatted sections.</param>
/// <param name="Items">Optional key-value fields for <see cref="CultureSectionKind.KeyValue"/> sections.</param>
public sealed record CultureSection(
    string Title,
    CultureSectionKind Kind,
    string Content = "",
    IReadOnlyList<string>? Lines = null,
    IReadOnlyList<CultureField>? Items = null)
{
    /// <summary>Ordered lines belonging to this section (never null).</summary>
    public IReadOnlyList<string> Lines { get; init; } = Lines ?? [];

    /// <summary>Key-value entries belonging to this section (never null).</summary>
    public IReadOnlyList<CultureField> Items { get; init; } = Items ?? [];
}

/// <summary>Timestamped lyric fragment extracted from karaoke MIDI or synchronized lyric tags.</summary>
/// <param name="Time">Playback timestamp when the fragment becomes active.</param>
/// <param name="Text">Lyric syllable or line text.</param>
/// <param name="IsNewLine">True when this fragment starts a new visual line.</param>
/// <param name="IsParagraph">True when this fragment starts a new stanza or paragraph.</param>
public readonly record struct SyncedLyricLine(
    TimeSpan Time,
    string Text,
    bool IsNewLine = false,
    bool IsParagraph = false);

/// <summary>Rich, format-specific cultural and technical metadata snapshot emitted by an active decoder.</summary>
/// <param name="FormatKey">Canonical format key matching the culture encyclopedia (for example <c>xm</c>, <c>sid</c>, <c>c2</c>).</param>
/// <param name="Title">Track title reported by the format header or tags.</param>
/// <param name="Artist">Author, composer, or release group reported by the format.</param>
/// <param name="OriginalFileBytes">Encoded file size in bytes.</param>
/// <param name="DecodedPcmBytesPerSecond">Decoded PCM byte rate for size comparisons.</param>
/// <param name="Compression">Optional compression ratio statistics for this track.</param>
/// <param name="Subsongs">Optional subsong directory for multi-tune containers.</param>
/// <param name="SectionMarkers">Optional timeline markers such as song sections or loop points.</param>
/// <param name="DemosceneNotes">Optional embedded instrument, sample, or release greetings lines.</param>
/// <param name="Warnings">Optional format caveats or playback notices.</param>
/// <param name="Fields">Optional flat key-value technical fields.</param>
/// <param name="Sections">Optional structured rich sections.</param>
/// <param name="SyncedLyrics">Optional time-synchronized lyrics entries.</param>
public sealed record RichCultureSnapshot(
    string FormatKey,
    string Title,
    string Artist,
    long OriginalFileBytes,
    int DecodedPcmBytesPerSecond,
    CompressionStats? Compression = null,
    IReadOnlyList<SubsongInfo>? Subsongs = null,
    IReadOnlyList<TrackSectionMarker>? SectionMarkers = null,
    IReadOnlyList<string>? DemosceneNotes = null,
    IReadOnlyList<string>? Warnings = null,
    IReadOnlyList<CultureField>? Fields = null,
    IReadOnlyList<CultureSection>? Sections = null,
    IReadOnlyList<SyncedLyricLine>? SyncedLyrics = null)
{
    /// <summary>Subsong directory for multi-tune containers (never null).</summary>
    public IReadOnlyList<SubsongInfo> Subsongs { get; init; } = Subsongs ?? [];

    /// <summary>Timeline markers for the seek bar and overview (never null).</summary>
    public IReadOnlyList<TrackSectionMarker> SectionMarkers { get; init; } = SectionMarkers ?? [];

    /// <summary>Embedded demoscene notes and instrument greetings (never null).</summary>
    public IReadOnlyList<string> DemosceneNotes { get; init; } = DemosceneNotes ?? [];

    /// <summary>Decoder or format warnings relevant to the current file (never null).</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Warnings ?? [];

    /// <summary>Labeled technical metadata fields (never null).</summary>
    public IReadOnlyList<CultureField> Fields { get; init; } = Fields ?? [];

    /// <summary>Structured sections for the Culture panel (never null).</summary>
    public IReadOnlyList<CultureSection> Sections { get; init; } = Sections ?? [];

    /// <summary>Synchronized lyric entries (never null).</summary>
    public IReadOnlyList<SyncedLyricLine> SyncedLyrics { get; init; } = SyncedLyrics ?? [];
}

/// <summary>Optional decoder capability exposing format-native cultural, compression, subsong, and lyric metadata.</summary>
public interface IRichCultureMetadata
{
    /// <summary>Returns the current rich cultural and technical metadata snapshot for the loaded track.</summary>
    /// <returns>Immutable snapshot describing the track's native metadata.</returns>
    RichCultureSnapshot GetCultureMetadata();
}

#endregion

#region Chip Hardware Options

/// <summary>Control widget kind for a decoder-declared hardware emulation option.</summary>
public enum HardwareOptionKind
{
    /// <summary>Boolean on/off switch (<c>"true"</c> or <c>"false"</c>).</summary>
    Toggle = 0,

    /// <summary>Discrete selection from a list of named choices.</summary>
    Choice = 1,

    /// <summary>Continuous or stepped numeric value bounded by minimum and maximum limits.</summary>
    Range = 2
}

/// <summary>Single selectable item inside a <see cref="HardwareOptionKind.Choice"/> hardware option.</summary>
/// <param name="Value">Invariant option value passed back to <see cref="IChipHardwareOptions.ApplyHardwareOption"/>.</param>
/// <param name="Label">Human-readable option label.</param>
public sealed record HardwareOptionChoice(string Value, string Label);

/// <summary>Self-describing hardware emulation control exposed by a decoder (for example chip model, filter, or clock).</summary>
/// <param name="Id">Stable machine identifier for the option.</param>
/// <param name="Label">Short display title shown beside the control.</param>
/// <param name="Description">Concise explanation of the acoustic or hardware effect.</param>
/// <param name="Group">Logical category name (for example Chip, Filter, Stereo, FX, Radio).</param>
/// <param name="Unit">Optional measurement unit suffix (for example <c>%</c>, <c>Hz</c>, <c>dB</c>, <c>ms</c>).</param>
/// <param name="Kind">Control kind determining how the UI renders this option.</param>
/// <param name="Choices">Selectable choices when <paramref name="Kind"/> is <see cref="HardwareOptionKind.Choice"/>.</param>
/// <param name="Min">Minimum allowed numeric value when <paramref name="Kind"/> is <see cref="HardwareOptionKind.Range"/>.</param>
/// <param name="Max">Maximum allowed numeric value when <paramref name="Kind"/> is <see cref="HardwareOptionKind.Range"/>.</param>
/// <param name="Step">Increment step when <paramref name="Kind"/> is <see cref="HardwareOptionKind.Range"/>.</param>
/// <param name="CurrentValue">Current active value serialized as an invariant string.</param>
/// <param name="RequiresRestart">True when applying this option briefly re-initializes the underlying audio engine.</param>
/// <param name="PersistPreference">True when user changes to this option should persist across tracks and sessions; false for transient per-track sliders.</param>
public sealed record HardwareOptionSpec(
    string Id,
    string Label,
    string Description,
    string Group,
    string Unit,
    HardwareOptionKind Kind,
    IReadOnlyList<HardwareOptionChoice>? Choices = null,
    double Min = 0.0,
    double Max = 0.0,
    double Step = 1.0,
    string CurrentValue = "",
    bool RequiresRestart = false,
    bool PersistPreference = true)
{
    /// <summary>Selectable choices for <see cref="HardwareOptionKind.Choice"/> options (never null).</summary>
    public IReadOnlyList<HardwareOptionChoice> Choices { get; init; } = Choices ?? [];
}

/// <summary>Named multi-option hardware preset enabling one-click era or acoustic A/B comparisons.</summary>
/// <param name="Id">Stable machine identifier for the preset (for example <c>amiga500</c> or <c>studio_clean</c>).</param>
/// <param name="Label">Concise human-readable preset name displayed on the preset selector.</param>
/// <param name="Description">Short explanation of the hardware configuration or era acoustics.</param>
/// <param name="Values">Map of <see cref="HardwareOptionSpec.Id"/> keys to invariant option values.</param>
public sealed record HardwarePresetSpec(
    string Id,
    string Label,
    string Description,
    IReadOnlyDictionary<string, string> Values);

/// <summary>Optional decoder capability exposing live hardware emulation switches, chip revisions, and acoustic filters.</summary>
public interface IChipHardwareOptions
{
    /// <summary>Stable lowercase scope key identifying this decoder family for option persistence (for example <c>openmpt</c>, <c>gme</c>, <c>midi</c>, <c>codec2</c>).</summary>
    string HardwareScopeKey { get; }

    /// <summary>Returns the current list of hardware emulation options and their active values.</summary>
    /// <returns>Ordered list of self-describing hardware option specifications.</returns>
    IReadOnlyList<HardwareOptionSpec> GetHardwareOptions();

    /// <summary>Applies a new value to the hardware option identified by <paramref name="optionId"/>.</summary>
    /// <param name="optionId">Stable option identifier from <see cref="HardwareOptionSpec.Id"/>.</param>
    /// <param name="value">New invariant string value to apply.</param>
    /// <returns>True if the option was recognized and updated; otherwise false.</returns>
    bool ApplyHardwareOption(string optionId, string value);

    /// <summary>Returns optional one-click era or acoustic presets that atomically configure multiple hardware options.</summary>
    /// <returns>Ordered list of hardware presets, or an empty list when none are declared.</returns>
    IReadOnlyList<HardwarePresetSpec> GetHardwarePresets() => [];
}

#endregion

#region Chip Channel Mixer & Per-Channel Scope

/// <summary>Live status of one hardware sound channel or polyphonic voice group.</summary>
/// <param name="Index">Zero-based channel index.</param>
/// <param name="Name">Channel display name (for example <c>Pulse 1</c>, <c>SID Voice 2</c>, <c>OPL Ch 4</c>).</param>
/// <param name="Group">Optional logical chip or bus group name.</param>
/// <param name="HardwareBadge">Optional concise hardware badge (for example <c>PCM</c>, <c>OPL2 FM</c>, <c>VRC6</c>, <c>Paula</c>).</param>
/// <param name="Muted">True when the channel is currently muted.</param>
/// <param name="Soloed">True when the channel is currently soloed.</param>
/// <param name="VuLeft">Normalized left-channel activity level in the range <c>0..1</c>.</param>
/// <param name="VuRight">Normalized right-channel activity level in the range <c>0..1</c>.</param>
/// <param name="ActiveNoteText">Current musical note label if known (for example <c>C-4</c>).</param>
/// <param name="FrequencyHz">Instantaneous fundamental frequency in hertz, or <c>0</c> if unavailable.</param>
public sealed record ChipChannelInfo(
    int Index,
    string Name,
    string Group,
    string HardwareBadge,
    bool Muted,
    bool Soloed,
    float VuLeft,
    float VuRight,
    string ActiveNoteText = "",
    float FrequencyHz = 0f);

/// <summary>Optional decoder capability exposing per-channel chip mute/solo controls and non-destructive per-channel scope audio.</summary>
public interface IChipChannelStream
{
    /// <summary>Returns live snapshots for all hardware channels exposed by this decoder.</summary>
    /// <returns>Ordered list of channel descriptors and live levels.</returns>
    IReadOnlyList<ChipChannelInfo> GetChipChannels();

    /// <summary>Current count of active hardware or New Note Action (NNA) voices sounding simultaneously.</summary>
    int ActiveVoiceCount { get; }

    /// <summary>Sets the mute state of a single chip channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="muted">True to mute the channel; false to unmute it.</param>
    void SetChipChannelMute(int channelIndex, bool muted);

    /// <summary>Toggles solo isolation on a single chip channel.</summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    void ToggleChipChannelSolo(int channelIndex);

    /// <summary>Inverts the mute state of every chip channel.</summary>
    void InvertChipChannelMute();

    /// <summary>Unmutes all chip channels and clears any active solo state.</summary>
    void ResetChipChannelMutes();

    /// <summary>True when this decoder populates per-channel mono scope ring buffers for Corrscope visualization.</summary>
    bool SupportsPerChannelScope { get; }

    /// <summary>Sample rate in hertz of samples copied by <see cref="CopyChannelScope"/> (typically 48000 Hz).</summary>
    int ScopeSampleRate { get; }

    /// <summary>
    /// Copies the most recent mono samples for <paramref name="channelIndex"/> into <paramref name="destination"/>
    /// without consuming or advancing the ring buffer so multiple visualizers can read concurrently.
    /// </summary>
    /// <param name="channelIndex">Zero-based channel index.</param>
    /// <param name="destination">Target span receiving recent mono PCM samples in the range <c>-1..+1</c>.</param>
    /// <returns>Number of valid samples written into <paramref name="destination"/>.</returns>
    int CopyChannelScope(int channelIndex, Span<float> destination);
}

#endregion

#region Smart Infinite Loop Policy

/// <summary>Playback termination strategy for naturally looping game, tracker, and chiptune tracks.</summary>
public enum LoopPolicyMode
{
    /// <summary>Play the track through once (or to its natural finite length) and stop.</summary>
    PlayOnce = 0,

    /// <summary>Play for the configured loop count or duration cap, then perform a smooth fade-out.</summary>
    SmartFadeOut = 1,

    /// <summary>Loop indefinitely without automatic fade-out or silence skipping.</summary>
    Infinite = 2
}

/// <summary>Configuration parameters governing loop counting, maximum duration, and fade-out behavior.</summary>
/// <param name="Mode">Active loop termination policy.</param>
/// <param name="TargetLoops">Number of full loops to play before fading out in <see cref="LoopPolicyMode.SmartFadeOut"/> mode.</param>
/// <param name="MaxDurationSeconds">Maximum playback ceiling in seconds before forcing fade-out when loop count is unknown.</param>
/// <param name="FadeOutSeconds">Duration in seconds of the software fade-out tail.</param>
/// <param name="PreferEmbeddedFade">True to honor format-embedded fade lengths (such as SPC ID666/XID6 or NSFE) when present.</param>
public sealed record LoopPolicyConfig(
    LoopPolicyMode Mode,
    int TargetLoops = 2,
    int MaxDurationSeconds = 180,
    int FadeOutSeconds = 4,
    bool PreferEmbeddedFade = true);

/// <summary>Optional decoder capability supporting finite, smart-fade, and infinite loop policies.</summary>
public interface ILoopPolicyStream
{
    /// <summary>True when the loaded track is structurally looping; false tracks always finish naturally.</summary>
    bool NaturallyLoops { get; }

    /// <summary>Duration of the non-repeating intro section before the loop begins, if known.</summary>
    TimeSpan? IntroDuration { get; }

    /// <summary>Duration of one repeating loop cycle, if known.</summary>
    TimeSpan? LoopDuration { get; }

    /// <summary>Format-embedded fade-out duration (such as SPC or NSFE metadata), if present.</summary>
    TimeSpan? EmbeddedFadeDuration { get; }

    /// <summary>Number of complete loop cycles elapsed since playback started.</summary>
    int CompletedLoops { get; }

    /// <summary>True while the stream is currently executing its end-of-policy fade-out tail.</summary>
    bool IsFadingOut { get; }

    /// <summary>Currently active loop policy mode applied to this stream.</summary>
    LoopPolicyMode ActiveLoopPolicy { get; }

    /// <summary>True once the configured loop policy has finished playback and reached end-of-stream.</summary>
    bool HasReachedPolicyEnd { get; }

    /// <summary>Concise human-readable status badge (for example <c>Loop 2/2</c>, <c>∞</c>, or <c>1×</c>).</summary>
    string LoopStatusBadge { get; }

    /// <summary>Applies a new loop policy configuration to the running stream.</summary>
    /// <param name="config">Loop policy parameters to activate.</param>
    void ApplyLoopPolicy(LoopPolicyConfig config);
}

#endregion

#region Mathematical Wave & Hardware Register Telemetry

/// <summary>Tabular live register or parameter matrix displayed in the Chip &amp; Math Lab Table/Split views.</summary>
/// <param name="Subtitle">Short header subtitle describing the captured hardware state.</param>
/// <param name="Columns">Ordered column header labels.</param>
/// <param name="Rows">Ordered data rows where each inner list matches <paramref name="Columns"/>.</param>
public sealed record LiveTelemetryTable(
    string Subtitle,
    IReadOnlyList<string>? Columns = null,
    IReadOnlyList<IReadOnlyList<string>>? Rows = null)
{
    /// <summary>Ordered column headers (never null).</summary>
    public IReadOnlyList<string> Columns { get; init; } = Columns ?? [];

    /// <summary>Ordered tabular data rows (never null).</summary>
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = Rows ?? [];
}

/// <summary>Base record for all visual telemetry widgets rendered inside the Chip &amp; Math Lab panel.</summary>
/// <param name="Title">Widget title shown in the block header.</param>
/// <param name="Group">Logical grouping category for layout clustering.</param>
/// <param name="Caption">Optional localized one-line micro-caption explaining what the visualization shows.</param>
public abstract record TelemetryVisualBlock(string Title, string Group, string Caption = "");

/// <summary>Live wavetable synthesis block supporting dynamic 4..128-byte signed waveforms and optional AHX/HVL performance lists.</summary>
/// <param name="Title">Block heading (for example voice name).</param>
/// <param name="Group">Logical group name.</param>
/// <param name="Samples">Dynamic 4..128 signed 8-bit waveform samples (<c>-128..127</c>) representing one wavetable cycle.</param>
/// <param name="WaveformLabel">Active waveform description (for example <c>Sawtooth</c>, <c>Triangle</c>, <c>Pulse</c>).</param>
/// <param name="PwmDuty">Pulse width modulation duty cycle in the range <c>0..1</c>.</param>
/// <param name="FilterPos">Current wavetable filter position or index.</param>
/// <param name="RingModActive">True when ring modulation or hard sync is active on this voice.</param>
/// <param name="PListRows">Optional performance-list or macro sequence rows.</param>
/// <param name="PListCursor">Zero-based active row index inside <paramref name="PListRows"/>, or <c>-1</c> if inactive.</param>
/// <param name="Caption">Optional localized one-line micro-caption explaining what this block shows.</param>
public sealed record WavetableVisualBlock(
    string Title,
    string Group,
    sbyte[] Samples,
    string WaveformLabel,
    float PwmDuty = 0.5f,
    int FilterPos = 0,
    bool RingModActive = false,
    IReadOnlyList<string>? PListRows = null,
    int PListCursor = -1,
    string Caption = "") : TelemetryVisualBlock(Title, Group, Caption)
{
    /// <summary>Optional performance-list or macro sequence rows (never null).</summary>
    public IReadOnlyList<string> PListRows { get; init; } = PListRows ?? [];
}

/// <summary>Semantic role assigned to a bit range inside an ultra-low-bitrate vocoder frame.</summary>
public enum BitSegmentRole
{
    /// <summary>Voicing or excitation decision bits.</summary>
    Voicing = 0,

    /// <summary>Fundamental pitch (<c>F0</c> / <c>Wo</c>) encoding bits.</summary>
    Pitch = 1,

    /// <summary>Frame gain or energy encoding bits.</summary>
    Energy = 2,

    /// <summary>Spectral envelope, LSP, or formant vector-quantizer bits.</summary>
    Formant = 3,

    /// <summary>Spare, sync, or padding bits.</summary>
    Spare = 4
}

/// <summary>Contiguous bit field inside a compressed vocoder frame.</summary>
/// <param name="StartBit">Zero-based starting bit offset within the frame.</param>
/// <param name="BitCount">Number of bits occupied by this field.</param>
/// <param name="Role">Semantic color-coding role for this field.</param>
/// <param name="Label">Short human-readable field label.</param>
public readonly record struct BitSegment(int StartBit, int BitCount, BitSegmentRole Role, string Label);

/// <summary>Live vocoder bitstream, pitch, voicing, formant, and spectral envelope telemetry (for example Codec2).</summary>
/// <param name="Title">Block heading.</param>
/// <param name="Group">Logical group name.</param>
/// <param name="ModeName">Codec mode identifier (for example <c>3200</c>, <c>700C</c>, <c>450PWB</c>).</param>
/// <param name="BitrateBps">Nominal bitrate in bits per second.</param>
/// <param name="FrameBits">Exact number of bits per encoded speech frame.</param>
/// <param name="Segments">Color-coded bit layout descriptors covering the frame.</param>
/// <param name="RawFrameBytes">Raw encoded bytes of the currently decoded frame.</param>
/// <param name="FundamentalHz">Decoded fundamental pitch frequency (<c>F0</c>) in hertz.</param>
/// <param name="VoicingState">Current excitation state (<c>Voiced</c>, <c>Unvoiced</c>, or <c>Plosive</c>).</param>
/// <param name="EnergyDb">Current frame energy in decibels.</param>
/// <param name="FormantHz">Decoded formant or LSP frequencies in hertz.</param>
/// <param name="MelEnvelopeDb">Optional Mel or LPC spectral envelope amplitudes in decibels.</param>
/// <param name="Caption">Optional localized one-line micro-caption explaining what this block shows.</param>
public sealed record BitstreamVisualBlock(
    string Title,
    string Group,
    string ModeName,
    int BitrateBps,
    int FrameBits,
    IReadOnlyList<BitSegment>? Segments,
    byte[] RawFrameBytes,
    float FundamentalHz,
    string VoicingState,
    float EnergyDb,
    IReadOnlyList<float>? FormantHz = null,
    IReadOnlyList<float>? MelEnvelopeDb = null,
    string Caption = "") : TelemetryVisualBlock(Title, Group, Caption)
{
    /// <summary>Bit-field layout segments for the frame (never null).</summary>
    public IReadOnlyList<BitSegment> Segments { get; init; } = Segments ?? [];

    /// <summary>Decoded formant frequencies in hertz (never null).</summary>
    public IReadOnlyList<float> FormantHz { get; init; } = FormantHz ?? [];

    /// <summary>Mel or spectral envelope curve in decibels (never null).</summary>
    public IReadOnlyList<float> MelEnvelopeDb { get; init; } = MelEnvelopeDb ?? [];
}

/// <summary>Live 128-note bitmask and controller state for a single MIDI or multi-timbral synthesizer channel.</summary>
/// <param name="Channel">Zero-based channel index (<c>0..15</c> for standard MIDI).</param>
/// <param name="Name">Channel display label.</param>
/// <param name="ActiveNotesLow">Bitmask for MIDI notes <c>0..63</c>.</param>
/// <param name="ActiveNotesHigh">Bitmask for MIDI notes <c>64..127</c>.</param>
/// <param name="PitchBend">Normalized pitch-bend deflection in the range <c>-1..+1</c>.</param>
/// <param name="ProgramName">Active SoundFont preset or patch name.</param>
/// <param name="Activity">Normalized channel activity level in the range <c>0..1</c>.</param>
public sealed record PianoRollChannelRow(
    int Channel,
    string Name,
    ulong ActiveNotesLow,
    ulong ActiveNotesHigh,
    float PitchBend,
    string ProgramName,
    float Activity);

/// <summary>Live 128-note multi-channel piano roll visual block.</summary>
/// <param name="Title">Block heading.</param>
/// <param name="Group">Logical group name.</param>
/// <param name="Channels">Per-channel 128-note bitmask snapshots.</param>
/// <param name="Caption">Optional localized one-line micro-caption explaining what this block shows.</param>
public sealed record PianoRoll128VisualBlock(
    string Title,
    string Group,
    IReadOnlyList<PianoRollChannelRow>? Channels = null,
    string Caption = "") : TelemetryVisualBlock(Title, Group, Caption)
{
    /// <summary>Per-channel 128-note bitmask snapshots (never null).</summary>
    public IReadOnlyList<PianoRollChannelRow> Channels { get; init; } = Channels ?? [];
}

/// <summary>Single vocal-tract resonator band inside a formant speech synthesizer (such as V2M Ronan).</summary>
/// <param name="Name">Band label (for example <c>F1</c>, <c>F2</c>, <c>F3</c>).</param>
/// <param name="FreqHz">Center resonant frequency in hertz.</param>
/// <param name="BandwidthHz">Resonator bandwidth in hertz.</param>
/// <param name="Gain">Normalized resonator amplitude gain.</param>
public readonly record struct FormantBand(string Name, float FreqHz, float BandwidthHz, float Gain);

/// <summary>Live speech and formant resonator state block (such as Farbrausch V2M Ronan vocal synthesis).</summary>
/// <param name="Title">Block heading.</param>
/// <param name="Group">Logical group name.</param>
/// <param name="Active">True when the speech/formant synthesizer is actively voicing.</param>
/// <param name="CurrentSyllable">Currently spoken phoneme or syllable.</param>
/// <param name="FullText">Full embedded speech phrase or script.</param>
/// <param name="TextCursor">Character index of the active position inside <paramref name="FullText"/>.</param>
/// <param name="Pitch">Normalized or hertz vocal pitch parameter.</param>
/// <param name="Voicing">Normalized voicing excitation level.</param>
/// <param name="Aspiration">Normalized breath aspiration level.</param>
/// <param name="Frication">Normalized consonant frication noise level.</param>
/// <param name="Bands">Active formant resonator bands.</param>
/// <param name="Caption">Optional localized one-line micro-caption explaining what this block shows.</param>
public sealed record FormantResonatorVisualBlock(
    string Title,
    string Group,
    bool Active,
    string CurrentSyllable,
    string FullText,
    int TextCursor,
    float Pitch,
    float Voicing,
    float Aspiration,
    float Frication,
    IReadOnlyList<FormantBand>? Bands = null,
    string Caption = "") : TelemetryVisualBlock(Title, Group, Caption)
{
    /// <summary>Active formant resonator bands (never null).</summary>
    public IReadOnlyList<FormantBand> Bands { get; init; } = Bands ?? [];
}

/// <summary>Live PSG hardware envelope generator and special-FX state (such as AY-3-8910 / YM2149 SID-voice or DigiDrum).</summary>
/// <param name="Title">Block heading.</param>
/// <param name="Group">Logical group name.</param>
/// <param name="ShapeIndex">Hardware envelope shape register value (<c>0..15</c>).</param>
/// <param name="ShapeGlyph">Compact geometric glyph representing the active envelope contour.</param>
/// <param name="EnvLevel">Instantaneous hardware envelope output level.</param>
/// <param name="EnvFreqHz">Envelope cycle frequency in hertz.</param>
/// <param name="ActiveSpecialFxBadges">Active hardware trick badges (for example <c>SID Voice</c>, <c>Sync Buzzer</c>, <c>DigiDrum</c>).</param>
/// <param name="Caption">Optional localized one-line micro-caption explaining what this block shows.</param>
public sealed record EnvelopeShapeVisualBlock(
    string Title,
    string Group,
    int ShapeIndex,
    string ShapeGlyph,
    int EnvLevel,
    float EnvFreqHz,
    IReadOnlyList<string>? ActiveSpecialFxBadges = null,
    string Caption = "") : TelemetryVisualBlock(Title, Group, Caption)
{
    /// <summary>Active hardware trick badges (never null).</summary>
    public IReadOnlyList<string> ActiveSpecialFxBadges { get; init; } = ActiveSpecialFxBadges ?? [];
}

/// <summary>Live register snapshot for one FM synthesis operator slot (OPL2/OPL3/OPN).</summary>
/// <param name="Role">Operator role in the channel topology (for example <c>Modulator</c> or <c>Carrier</c>).</param>
/// <param name="WaveformName">Active operator waveform name (for example <c>WS0 Sine</c>, <c>WS1 Half-Sine</c>).</param>
/// <param name="Multiplier">Frequency multiplication factor (<c>0.5x..15x</c>).</param>
/// <param name="TotalLevel">Attenuation register value (<c>0..63</c>, lower is louder).</param>
/// <param name="AdsrStage">Current envelope generator stage (<c>Attack</c>, <c>Decay</c>, <c>Sustain</c>, <c>Release</c>, <c>Off</c>).</param>
/// <param name="EnvelopeAttenuation">Normalized live envelope output amplitude in the range <c>0..1</c>.</param>
public sealed record FmOpSlotSnapshot(
    string Role,
    string WaveformName,
    float Multiplier,
    int TotalLevel,
    string AdsrStage,
    float EnvelopeAttenuation);

/// <summary>Live FM channel topology, mathematical equation, and operator ADSR block (OPL2/OPL3).</summary>
/// <param name="Title">Block heading.</param>
/// <param name="Group">Logical group name.</param>
/// <param name="ChannelIndex">Zero-based FM channel index.</param>
/// <param name="TopologyLabel">Routing algorithm label (for example <c>FM (Mod -&gt; Car)</c>, <c>Additive</c>, <c>4-Op FM-AM</c>).</param>
/// <param name="EquationText">Live mathematical wave equation reflecting the active topology.</param>
/// <param name="IsFourOp">True when this channel is operating in 4-operator OPL3 mode.</param>
/// <param name="Operators">Ordered operator slot snapshots belonging to this channel.</param>
/// <param name="Caption">Optional localized one-line micro-caption explaining what this block shows.</param>
public sealed record FmOperatorVisualBlock(
    string Title,
    string Group,
    int ChannelIndex,
    string TopologyLabel,
    string EquationText,
    bool IsFourOp,
    IReadOnlyList<FmOpSlotSnapshot>? Operators = null,
    string Caption = "") : TelemetryVisualBlock(Title, Group, Caption)
{
    /// <summary>Ordered operator slot snapshots (never null).</summary>
    public IReadOnlyList<FmOpSlotSnapshot> Operators { get; init; } = Operators ?? [];
}

/// <summary>Live analog or digital filter response block (such as SID 6581/8580, AHX filter, or V2M multimode filters).</summary>
/// <param name="Title">Block heading.</param>
/// <param name="Group">Logical group name.</param>
/// <param name="ChipLabel">Chip or synthesizer label (for example <c>SID 6581</c>, <c>V2M Dual Filter</c>).</param>
/// <param name="FilterModeLabel">Active filter mode combination (for example <c>LP</c>, <c>LP+BP</c>, <c>HP</c>, <c>Notch</c>).</param>
/// <param name="CutoffNormalized">Normalized filter cutoff frequency in the range <c>0..1</c>.</param>
/// <param name="ResonanceNormalized">Normalized filter resonance/Q factor in the range <c>0..1</c>.</param>
/// <param name="RoutedVoicesLabel">Summary of voices routed through the filter (for example <c>V1, V3</c>).</param>
/// <param name="Details">Optional extra technical readout lines (such as raw 11-bit cutoff register values).</param>
/// <param name="Caption">Optional localized one-line micro-caption explaining what this block shows.</param>
public sealed record FilterResponseVisualBlock(
    string Title,
    string Group,
    string ChipLabel,
    string FilterModeLabel,
    float CutoffNormalized,
    float ResonanceNormalized,
    string RoutedVoicesLabel,
    IReadOnlyList<string>? Details = null,
    string Caption = "") : TelemetryVisualBlock(Title, Group, Caption)
{
    /// <summary>Optional extra technical readout lines (never null).</summary>
    public IReadOnlyList<string> Details { get; init; } = Details ?? [];
}

/// <summary>Combined live table and visual-block telemetry snapshot pulled lazily by the Chip &amp; Math Lab panel.</summary>
/// <param name="EngineLabel">Human-readable hardware or synthesizer engine title.</param>
/// <param name="Table">Tabular register and parameter matrix.</param>
/// <param name="VisualBlocks">Ordered collection of visual telemetry widgets.</param>
public sealed record MathWaveTelemetrySnapshot(
    string EngineLabel,
    LiveTelemetryTable Table,
    IReadOnlyList<TelemetryVisualBlock>? VisualBlocks = null)
{
    /// <summary>Ordered visual telemetry widgets (never null).</summary>
    public IReadOnlyList<TelemetryVisualBlock> VisualBlocks { get; init; } = VisualBlocks ?? [];
}

/// <summary>
/// Optional decoder capability exposing live mathematical wave, register, bitstream, and synthesizer telemetry.
/// Callers must pull snapshots lazily only while the Lab panel is visible.
/// </summary>
public interface IMathWaveTelemetry
{
    /// <summary>Captures a point-in-time snapshot of the decoder's internal registers and wave structures.</summary>
    /// <returns>Current telemetry snapshot, or null when telemetry is not currently available.</returns>
    MathWaveTelemetrySnapshot? GetMathWaveTelemetry();
}

#endregion

#region Extended Tracker Capability

/// <summary>Bitmask highlighting which sub-columns of a tracker pattern cell carry notable events.</summary>
[Flags]
public enum TrackerCellHighlight
{
    /// <summary>No special highlighting.</summary>
    None = 0,

    /// <summary>Highlight the note sub-column (for example key-on or note-off).</summary>
    Note = 1 << 0,

    /// <summary>Highlight the instrument or sample index sub-column.</summary>
    Instrument = 1 << 1,

    /// <summary>Highlight the volume column.</summary>
    Volume = 1 << 2,

    /// <summary>Highlight the primary effect command sub-column.</summary>
    Effect = 1 << 3,

    /// <summary>Highlight the primary effect parameter sub-column.</summary>
    Parameter = 1 << 4,

    /// <summary>Highlight the secondary effect sub-column (for example HVL dual-FX).</summary>
    SecondaryEffect = 1 << 5
}

/// <summary>Structured representation of a single pattern cell across one tracker channel.</summary>
/// <param name="Note">Formatted note text (for example <c>C-4</c>, <c>===</c>, or <c>...</c>).</param>
/// <param name="Instrument">Formatted instrument or sample index.</param>
/// <param name="Volume">Formatted volume column command or level.</param>
/// <param name="Effect">Formatted primary effect command and parameter.</param>
/// <param name="Highlight">Bitmask indicating highlighted sub-columns.</param>
/// <param name="Fx2">Optional secondary effect command (such as HivelyTracker second FX column).</param>
/// <param name="TrackId">Optional independent track index (such as MTM or AHX/HVL track table index).</param>
/// <param name="Transpose">Optional semitone transpose applied to the track.</param>
public sealed record TrackerRichCell(
    string Note,
    string Instrument,
    string Volume,
    string Effect,
    TrackerCellHighlight Highlight = TrackerCellHighlight.None,
    string? Fx2 = null,
    int? TrackId = null,
    int? Transpose = null);

/// <summary>Single row inside an uncapped-channel rich tracker pattern view.</summary>
/// <param name="RowNumber">Zero-based row index inside the active pattern.</param>
/// <param name="IsCurrent">True when this row is currently playing.</param>
/// <param name="Cells">Ordered cell entries matching the song's channel count.</param>
public sealed record TrackerRichRow(
    int RowNumber,
    bool IsCurrent,
    IReadOnlyList<TrackerRichCell>? Cells = null)
{
    /// <summary>Ordered cell entries for this row (never null).</summary>
    public IReadOnlyList<TrackerRichCell> Cells { get; init; } = Cells ?? [];
}

/// <summary>Descriptor for an instrument or sample slot inside a tracker module.</summary>
/// <param name="Index">Zero-based instrument or sample index.</param>
/// <param name="Name">Embedded instrument or sample name.</param>
/// <param name="Muted">True when the instrument is currently muted.</param>
/// <param name="SampleCount">Number of samples mapped to this instrument.</param>
/// <param name="HardwareHint">Optional synthesis type badge (for example <c>PCM</c>, <c>OPL2</c>, <c>Synth</c>).</param>
public sealed record TrackerInstrumentInfo(
    int Index,
    string Name,
    bool Muted,
    int SampleCount = 0,
    string HardwareHint = "");

/// <summary>Rich, uncapped-channel tracker playback snapshot extending legacy <see cref="TrackerSnapshot"/>.</summary>
/// <param name="TrackerType">Decoded module format description.</param>
/// <param name="OriginalType">Original source tracker type before packing (for example <c>MO3 &lt;- IT</c>).</param>
/// <param name="SongTitle">Embedded module title.</param>
/// <param name="EmbeddedComments">Embedded tracker song message.</param>
/// <param name="CurrentOrder">Current sequence order index.</param>
/// <param name="TotalOrders">Total number of orders in the song sequence.</param>
/// <param name="CurrentPattern">Active pattern index.</param>
/// <param name="CurrentRow">Current row index inside the active pattern.</param>
/// <param name="PatternRows">Total number of rows in the active pattern.</param>
/// <param name="ChannelCount">Total uncapped channel count of the module.</param>
/// <param name="Bpm">Current beats-per-minute tempo.</param>
/// <param name="Speed">Current ticks-per-row speed.</param>
/// <param name="RowsPerBeat">Rows per musical beat used for beat-line highlighting.</param>
/// <param name="RowsPerMeasure">Rows per musical bar used for measure-line highlighting.</param>
/// <param name="ActivePlayingVoices">Current live polyphonic voice count including NNA channels.</param>
/// <param name="TempoFactor">Active tempo multiplier.</param>
/// <param name="PitchFactor">Active pitch multiplier.</param>
/// <param name="VisibleRows">Window of structured rows centered on the current playhead.</param>
/// <param name="ChannelLevels">Per-channel normalized VU activity levels.</param>
/// <param name="ChannelMuted">Per-channel mute states.</param>
/// <param name="OrderTimestamps">Start timestamp for each sequence order for order-list seeking.</param>
/// <param name="Instruments">Uncapped instrument or sample directory.</param>
public sealed record TrackerRichSnapshot(
    string TrackerType,
    string OriginalType,
    string SongTitle,
    string EmbeddedComments,
    int CurrentOrder,
    int TotalOrders,
    int CurrentPattern,
    int CurrentRow,
    int PatternRows,
    int ChannelCount,
    double Bpm,
    int Speed,
    int RowsPerBeat,
    int RowsPerMeasure,
    int ActivePlayingVoices,
    double TempoFactor = 1.0,
    double PitchFactor = 1.0,
    IReadOnlyList<TrackerRichRow>? VisibleRows = null,
    IReadOnlyList<float>? ChannelLevels = null,
    IReadOnlyList<bool>? ChannelMuted = null,
    IReadOnlyList<TimeSpan>? OrderTimestamps = null,
    IReadOnlyList<TrackerInstrumentInfo>? Instruments = null)
{
    /// <summary>Structured pattern rows around the current playhead (never null).</summary>
    public IReadOnlyList<TrackerRichRow> VisibleRows { get; init; } = VisibleRows ?? [];

    /// <summary>Per-channel normalized VU activity levels (never null).</summary>
    public IReadOnlyList<float> ChannelLevels { get; init; } = ChannelLevels ?? [];

    /// <summary>Per-channel mute flags (never null).</summary>
    public IReadOnlyList<bool> ChannelMuted { get; init; } = ChannelMuted ?? [];

    /// <summary>Start timestamp for each sequence order (never null).</summary>
    public IReadOnlyList<TimeSpan> OrderTimestamps { get; init; } = OrderTimestamps ?? [];

    /// <summary>Uncapped instrument or sample list (never null).</summary>
    public IReadOnlyList<TrackerInstrumentInfo> Instruments { get; init; } = Instruments ?? [];
}

/// <summary>Optional extended tracker capability supporting uncapped channels, cell highlights, instrument mutes, and audition.</summary>
public interface ITrackerStream
{
    /// <summary>Captures a rich tracker state snapshot without channel or instrument truncation.</summary>
    /// <returns>Current rich tracker snapshot, or null when tracker data is unavailable.</returns>
    TrackerRichSnapshot? GetRichTrackerSnapshot();

    /// <summary>True when individual instruments or samples can be muted independently.</summary>
    bool SupportsInstrumentMute { get; }

    /// <summary>Mutes or unmutes a single tracker instrument or sample.</summary>
    /// <param name="instrumentIndex">Zero-based instrument or sample index.</param>
    /// <param name="muted">True to mute the instrument; false to unmute it.</param>
    void SetInstrumentMute(int instrumentIndex, bool muted);

    /// <summary>True when this decoder can trigger live audition notes for an instrument or sample.</summary>
    bool SupportsAudition { get; }

    /// <summary>Triggers a brief live audition note on the specified instrument or sample.</summary>
    /// <param name="instrumentIndex">Zero-based instrument or sample index.</param>
    /// <param name="midiNote">MIDI note number to audition (defaults to middle C, 60).</param>
    void PlayAuditionNote(int instrumentIndex, int midiNote = 60);
}

#endregion
