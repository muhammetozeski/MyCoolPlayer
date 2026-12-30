using MyCoolPlayer.MainProject.Services.Culture;

namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>Cultural and technical classification for supported audio formats.</summary>
public enum AudioFormatCategory
{
    /// <summary>Matches all audio formats in filter views.</summary>
    All = 0,

    /// <summary>Tracker, keygen, cracktro, and demoscene module formats.</summary>
    Keygen = 1,

    /// <summary>Home computer and console hardware sound chip dumps and streams.</summary>
    Console = 2,

    /// <summary>Exotic pure-synthesis, 68000 machine code, 64KB softsynth, and AdLib OPL FM formats.</summary>
    Exotic = 3,

    /// <summary>MIDI, karaoke MIDI, and compact game sequencer formats.</summary>
    Midi = 4,

    /// <summary>Amateur radio, ultra-low-bitrate vocoder, and cellular speech formats.</summary>
    Telecom = 5,

    /// <summary>Lossless studio PCM and compressed lossless audio formats.</summary>
    Lossless = 6,

    /// <summary>Standard lossy digital audio and container-extracted streams.</summary>
    Digital = 7
}

/// <summary>Metadata describing a supported audio extension and its cultural category.</summary>
/// <param name="Extension">Normalized file extension including leading dot.</param>
/// <param name="Category">Assigned cultural and library filter category.</param>
/// <param name="ShortTag">Compact uppercase badge label shown in track rows.</param>
/// <param name="EngineHint">Primary decoder engine identifier.</param>
/// <param name="CultureNoteTr">Concise Turkish format note.</param>
/// <param name="CultureNoteEn">Concise English format note.</param>
public sealed record AudioFormatDescriptor(
    string Extension,
    AudioFormatCategory Category,
    string ShortTag,
    string EngineHint,
    string CultureNoteTr,
    string CultureNoteEn);

/// <summary>Registry of all supported audio formats across standard, lossless, tracker/keygen, console, demoscene, MIDI, and ultra-low-bitrate telecom codecs.</summary>
public static class FormatCatalog
{
    static readonly Dictionary<string, AudioFormatDescriptor> Map = BuildMap();

    static readonly HashSet<string> VideoContainerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mkv", ".webm", ".avi", ".mov", ".wmv", ".flv",
        ".ts", ".m2ts", ".mts", ".3gp", ".3gpp", ".mpg", ".mpeg", ".vob", ".ogv", ".divx"
    };

    /// <summary>Collection of all registered audio file extensions (including leading dots).</summary>
    public static IReadOnlyCollection<string> SupportedExtensions => Map.Keys;

    /// <summary>Determines whether <paramref name="path"/> has a supported audio or video file extension.</summary>
    /// <param name="path">File path or filename to test.</param>
    /// <returns>True when the extension is registered in the catalog; otherwise false.</returns>
    public static bool IsSupportedAudioFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path);
        return ext.Length > 1 && Map.ContainsKey(ext);
    }

    /// <summary>Determines whether <paramref name="path"/> uses a multimedia container extension capable of carrying video frames.</summary>
    /// <param name="path">File path, filename, or extension to test.</param>
    /// <returns><see langword="true"/> when the extension is a known video container format.</returns>
    public static bool IsVideoContainerFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string trimmed = path.Trim();
        string ext = trimmed.StartsWith('.') && !trimmed.Contains(Path.DirectorySeparatorChar) && !trimmed.Contains(Path.AltDirectorySeparatorChar) && trimmed.IndexOf('.', 1) < 0
            ? trimmed
            : Path.GetExtension(trimmed);
        return ext.Length > 1 && VideoContainerExtensions.Contains(ext);
    }

    /// <summary>Resolves the <see cref="AudioFormatDescriptor"/> for a file path or extension.</summary>
    /// <param name="pathOrExtension">Full file path, filename, or extension (with leading dot).</param>
    /// <returns>Registered format descriptor, or a default digital-audio fallback descriptor.</returns>
    public static AudioFormatDescriptor Describe(string? pathOrExtension)
    {
        if (string.IsNullOrWhiteSpace(pathOrExtension))
            return new AudioFormatDescriptor(string.Empty, AudioFormatCategory.Digital, string.Empty, "FFmpeg", Strings.CategoryDigital, "Digital audio");
        string trimmed = pathOrExtension.Trim();
        string ext = trimmed.StartsWith('.') && !trimmed.Contains(Path.DirectorySeparatorChar) && !trimmed.Contains(Path.AltDirectorySeparatorChar) && trimmed.IndexOf('.', 1) < 0
            ? trimmed
            : Path.GetExtension(trimmed);
        if (!string.IsNullOrEmpty(ext) && Map.TryGetValue(ext, out AudioFormatDescriptor? desc))
            return desc;
        return new AudioFormatDescriptor(ext.ToLowerInvariant(), AudioFormatCategory.Digital, ext.TrimStart('.').ToUpperInvariant(), "FFmpeg", Strings.CategoryDigital, "Digital audio");
    }

    /// <summary>Returns the localized display label for an <see cref="AudioFormatCategory"/>.</summary>
    /// <param name="category">Category value to translate.</param>
    /// <returns>Localized category label from <see cref="Strings"/>.</returns>
    public static string GetCategoryDisplayName(AudioFormatCategory category) => category switch
    {
        AudioFormatCategory.All => Strings.CategoryAll,
        AudioFormatCategory.Keygen => Strings.CategoryKeygen,
        AudioFormatCategory.Console => Strings.CategoryConsole,
        AudioFormatCategory.Exotic => Strings.CategoryExotic,
        AudioFormatCategory.Midi => Strings.CategoryMidi,
        AudioFormatCategory.Telecom => Strings.CategoryTelecom,
        AudioFormatCategory.Lossless => Strings.CategoryLossless,
        AudioFormatCategory.Digital => Strings.CategoryDigital,
        _ => Strings.CategoryDigital
    };

    /// <summary>Returns the symbol icon representing an <see cref="AudioFormatCategory"/>.</summary>
    /// <param name="category">Category value to map.</param>
    /// <returns>Compact icon glyph string.</returns>
    public static string GetCategoryIcon(AudioFormatCategory category) => category switch
    {
        AudioFormatCategory.All => "◈",
        AudioFormatCategory.Keygen => "⚡",
        AudioFormatCategory.Console => "🎮",
        AudioFormatCategory.Exotic => "✦",
        AudioFormatCategory.Midi => "🎹",
        AudioFormatCategory.Telecom => "📡",
        AudioFormatCategory.Lossless => "◆",
        AudioFormatCategory.Digital => "♫",
        _ => "♫"
    };

    static Dictionary<string, AudioFormatDescriptor> BuildMap()
    {
        Dictionary<string, AudioFormatDescriptor> d = new(StringComparer.OrdinalIgnoreCase);

        void Add(AudioFormatCategory cat, string tag, string engine, string tr, string en, params string[] exts)
        {
            foreach (string ext in exts)
                d[ext] = new AudioFormatDescriptor(ext, cat, tag, engine, tr, en);
        }

        void AddFromCulture(AudioFormatCategory cat, string tag, string engine, string fallbackEn, params string[] exts)
        {
            foreach (string ext in exts)
            {
                FormatCultureEntry? trEntry = FormatCultureCatalog.GetByExtension(ext, "tr");
                FormatCultureEntry? enEntry = FormatCultureCatalog.GetByExtension(ext, "en");
                string trNote = trEntry is not null ? $"{trEntry.DisplayName} — {trEntry.TargetHardware}" : fallbackEn;
                string enNote = enEntry is not null ? $"{enEntry.DisplayName} — {enEntry.TargetHardware}" : fallbackEn;
                d[ext] = new AudioFormatDescriptor(ext, cat, tag, engine, trNote, enNote);
            }
        }

        // Tracker, Keygen & Demoscene Modules (OpenMPT)
        AddFromCulture(AudioFormatCategory.Keygen, "XM", "OpenMPT", "FastTracker II Extended Module", ".xm");
        AddFromCulture(AudioFormatCategory.Keygen, "OXM", "OpenMPT", "Ogg-compressed FastTracker II Module", ".oxm");
        AddFromCulture(AudioFormatCategory.Keygen, "IT", "OpenMPT", "Impulse Tracker Module", ".it");
        AddFromCulture(AudioFormatCategory.Keygen, "S3M", "OpenMPT", "Scream Tracker 3 DOS Module", ".s3m");
        AddFromCulture(AudioFormatCategory.Keygen, "MOD", "OpenMPT", "Amiga ProTracker 4-Channel Module", ".mod");
        AddFromCulture(AudioFormatCategory.Keygen, "MO3", "OpenMPT", "MO3 Compressed Tracker Module", ".mo3");
        AddFromCulture(AudioFormatCategory.Keygen, "MTM", "OpenMPT", "MultiTracker Gravis Ultrasound Module", ".mtm");
        AddFromCulture(AudioFormatCategory.Keygen, "MPTM", "OpenMPT", "OpenMPT Extended Microtonal Module", ".mptm");
        AddFromCulture(AudioFormatCategory.Keygen, "UMX", "OpenMPT", "Unreal Engine 1 Interactive Music Package", ".umx");
        AddFromCulture(AudioFormatCategory.Keygen, "MED", "OpenMPT", "Amiga OctaMED / MED Soundstudio Module", ".med", ".mmd0", ".mmd1", ".mmd2", ".mmd3");
        AddFromCulture(AudioFormatCategory.Keygen, "OKT", "OpenMPT", "Amiga Oktalyzer 8-Channel Module", ".okt");
        AddFromCulture(AudioFormatCategory.Keygen, "MT2", "OpenMPT", "MadTracker 2 64-Channel Module", ".mt2");
        AddFromCulture(AudioFormatCategory.Keygen, "DBM", "OpenMPT", "Amiga DigiBooster Pro Module", ".dbm");
        AddFromCulture(AudioFormatCategory.Keygen, "DIGI", "OpenMPT", "Amiga DIGI Booster 8-Channel Module", ".digi");
        AddFromCulture(AudioFormatCategory.Keygen, "669", "OpenMPT", "Composer 669 8-Channel DOS Module", ".669");
        AddFromCulture(AudioFormatCategory.Keygen, "C67", "OpenMPT", "Composer 670 / CD67 DOS Module", ".c67");
        AddFromCulture(AudioFormatCategory.Keygen, "FAR", "OpenMPT", "Farandole Composer 16-Channel Module", ".far");
        AddFromCulture(AudioFormatCategory.Keygen, "ULT", "OpenMPT", "UltraTracker Gravis Ultrasound Module", ".ult");
        AddFromCulture(AudioFormatCategory.Keygen, "J2B", "OpenMPT", "Galaxy Sound System (Jazz Jackrabbit 2) Module", ".j2b");
        AddFromCulture(AudioFormatCategory.Keygen, "PTM", "OpenMPT", "PolyTracker DOS Module", ".ptm");
        AddFromCulture(AudioFormatCategory.Keygen, "PSM", "OpenMPT", "ProTracker Studio / Epic MegaGames Module", ".psm");
        AddFromCulture(AudioFormatCategory.Keygen, "AMF", "OpenMPT", "DSMI / ASYLUM Music Format Module", ".amf");
        AddFromCulture(AudioFormatCategory.Keygen, "STM", "OpenMPT", "Scream Tracker 2 DOS Module", ".stm");
        AddFromCulture(AudioFormatCategory.Keygen, "GDM", "OpenMPT", "General DigiMusic Module", ".gdm");
        AddFromCulture(AudioFormatCategory.Keygen, "PLM", "OpenMPT", "Disorder Tracker 2 Module", ".plm");
        AddFromCulture(AudioFormatCategory.Keygen, "DTM", "OpenMPT / AdPlug", "Atari Falcon / PC Digital Tracker & DeFy AdLib Module", ".dtm");
        AddFromCulture(AudioFormatCategory.Keygen, "SFX", "OpenMPT", "Amiga SoundFX Module", ".sfx", ".sfx2");
        AddFromCulture(AudioFormatCategory.Keygen, "SYMMOD", "OpenMPT", "Amiga Symphonie Pro 16-Bit Module", ".symmod");
        AddFromCulture(AudioFormatCategory.Keygen, "TRACKER", "OpenMPT", "Classic Scene Tracker Module", ".dmf", ".dsm", ".mdl");

        // Console & Home Computer Hardware Sound Chips
        AddFromCulture(AudioFormatCategory.Console, "SPC", "GME", "Super Nintendo Sony SPC700 + S-DSP Dump", ".spc");
        AddFromCulture(AudioFormatCategory.Console, "SID", "LibSidPlayFp", "Commodore 64 SID 6581/8580 Synth Chip", ".sid", ".psid", ".rsid");
        AddFromCulture(AudioFormatCategory.Console, "YM", "StSound", "Atari ST YM2149F PSG Register Stream", ".ym");
        AddFromCulture(AudioFormatCategory.Console, "NSF", "GME", "NES / Famicom 2A03 + Expansion Sound Format", ".nsf", ".nsfe");
        AddFromCulture(AudioFormatCategory.Console, "GBS", "GME", "Game Boy Sharp LR35902 Sound System", ".gbs");
        AddFromCulture(AudioFormatCategory.Console, "VGM", "GME / AdPlug", "Video Game Music Universal Chip Archive", ".vgm", ".vgz");
        AddFromCulture(AudioFormatCategory.Console, "GYM", "GME", "Sega Mega Drive / Genesis YM2612 Log", ".gym");
        AddFromCulture(AudioFormatCategory.Console, "AY", "GME", "ZX Spectrum 128K / Amstrad CPC AY-3-8910", ".ay");
        AddFromCulture(AudioFormatCategory.Console, "HES", "GME", "PC Engine / TurboGrafx-16 HuC6280 Wavetable", ".hes");
        AddFromCulture(AudioFormatCategory.Console, "KSS", "GME", "MSX / Master System PSG + SCC + OPLL", ".kss");
        AddFromCulture(AudioFormatCategory.Console, "SAP", "GME", "Atari 8-Bit POKEY Sound Archive", ".sap");

        // Exotic & Demoscene (64KB Intro Synths, Amiga Pure Synth, Atari 68000, AdLib OPL2/OPL3)
        AddFromCulture(AudioFormatCategory.Exotic, "V2M", "V2Redux", "Farbrausch V2 64KB Intro Softsynth", ".v2m");
        AddFromCulture(AudioFormatCategory.Exotic, "FC", "NostalgicPlayer", "Amiga Future Composer Synth Module", ".fc");
        AddFromCulture(AudioFormatCategory.Exotic, "FC14", "NostalgicPlayer", "Amiga Future Composer 1.4 Synth Module", ".fc14");
        AddFromCulture(AudioFormatCategory.Exotic, "FC13", "NostalgicPlayer", "Amiga Future Composer 1.3 Synth Module", ".fc13");
        AddFromCulture(AudioFormatCategory.Exotic, "AHX", "HivelyTracker", "Abyss' Highest eXperience Pure Amiga Synth", ".ahx");
        AddFromCulture(AudioFormatCategory.Exotic, "THX", "HivelyTracker", "THX / AHX Pure Amiga Synth", ".thx");
        AddFromCulture(AudioFormatCategory.Exotic, "HVL", "HivelyTracker", "HivelyTracker 16-Channel Pure Synth", ".hvl");
        AddFromCulture(AudioFormatCategory.Exotic, "BP", "NostalgicPlayer", "Brian Postma SoundMon Amiga Synth", ".bp", ".bp2", ".bp3");
        AddFromCulture(AudioFormatCategory.Exotic, "SC68", "Sc68", "Atari ST / Amiga Motorola 68000 Music", ".sc68");
        AddFromCulture(AudioFormatCategory.Exotic, "SNDH", "Sc68", "Atari ST SNDH 68000 Music Archive", ".sndh");
        AddFromCulture(AudioFormatCategory.Exotic, "D00", "AdPlug", "EdLib (JCH) AdLib OPL2 FM Synth", ".d00");
        AddFromCulture(AudioFormatCategory.Exotic, "RAD", "AdPlug", "Reality AdLib Tracker OPL2/OPL3 FM", ".rad");
        AddFromCulture(AudioFormatCategory.Exotic, "HSC", "AdPlug", "HSC AdLib Composer OPL2 FM", ".hsc", ".hsp");
        AddFromCulture(AudioFormatCategory.Exotic, "AMD", "AdPlug", "AMUSIC AdLib OPL2 Scene Tracker", ".amd");
        AddFromCulture(AudioFormatCategory.Exotic, "IMF", "OpenMPT / AdPlug", "Imago Orpheus / id Software Apogee OPL2 Music Format", ".imf");
        AddFromCulture(AudioFormatCategory.Exotic, "WLF", "AdPlug", "Wolfenstein 3D 700 Hz AdLib OPL2 Music", ".wlf", ".adlib");
        AddFromCulture(AudioFormatCategory.Exotic, "DRO", "AdPlug", "DOSBox Raw OPL2/OPL3 Register Capture", ".dro");
        AddFromCulture(AudioFormatCategory.Exotic, "RAW", "AdPlug", "Rdos AdLib OPL2 Raw Register Capture", ".raw", ".rac");
        AddFromCulture(AudioFormatCategory.Exotic, "CMF", "AdPlug", "Creative Music Format Sound Blaster OPL2", ".cmf");
        AddFromCulture(AudioFormatCategory.Exotic, "LDS", "AdPlug", "Loudness Sound System (Tyrian) OPL2 FM", ".lds");
        AddFromCulture(AudioFormatCategory.Exotic, "LAA", "AdPlug", "LucasArts AdLib OPL2 Audio", ".laa");
        AddFromCulture(AudioFormatCategory.Exotic, "SCI", "AdPlug", "Sierra Creative Interpreter AdLib Music", ".sci");
        AddFromCulture(AudioFormatCategory.Exotic, "ROL", "AdPlug", "AdLib Visual Composer OPL2 Song", ".rol");
        AddFromCulture(AudioFormatCategory.Exotic, "A2M", "AdPlug", "AdLib Tracker II OPL3 FM Module", ".a2m", ".a2t");
        AddFromCulture(AudioFormatCategory.Exotic, "SA2", "AdPlug", "Surprise! AdLib Tracker OPL2 FM Module", ".sat", ".sa2");
        AddFromCulture(AudioFormatCategory.Exotic, "HSQ", "AdPlug", "HERAD (Dune / Cryo) OPL2 FM Music", ".hsq", ".sqx", ".sdb", ".agd", ".ha2");
        AddFromCulture(AudioFormatCategory.Exotic, "RIX", "AdPlug", "Softstar RIX OPL2 FM Game Music", ".rix", ".mkf");
        AddFromCulture(AudioFormatCategory.Exotic, "ADL", "AdPlug", "Westwood / Coktel AdLib OPL2 Music", ".adl");
        AddFromCulture(AudioFormatCategory.Exotic, "SOP", "AdPlug", "Note Sequencer (sopepos) OPL2/OPL3 FM", ".sop");
        AddFromCulture(AudioFormatCategory.Exotic, "FMK", "AdPlug", "FM Kingtracker OPL2 Module", ".fmk");
        AddFromCulture(AudioFormatCategory.Exotic, "OPL", "AdPlug", "Classic DOS AdLib OPL2/OPL3 FM Tracker & Game Driver",
            ".xms", ".dfm", ".cff", ".dmo", ".sng", ".mtk", ".mtr", ".mad", ".xad", ".bmf",
            ".bam", ".ksm", ".mkj", ".plx", ".m", ".xsm", ".pis", ".msc", ".jbm", ".got", ".wm",
            ".mdy", ".ims", ".mdi");

        // MIDI, Karaoke & Compact Game Sequencers
        AddFromCulture(AudioFormatCategory.Midi, "MIDI", "MeltySynth", "Standard MIDI — Live SoundFont Synthesis", ".mid", ".midi");
        AddFromCulture(AudioFormatCategory.Midi, "KAR", "MeltySynth", "Karaoke MIDI — Synchronized Lyrics & SoundFont", ".kar");
        AddFromCulture(AudioFormatCategory.Midi, "RMI", "MeltySynth", "RIFF MIDI Multimedia Container", ".rmi");
        AddFromCulture(AudioFormatCategory.Midi, "XMI", "AdPlug", "Miles Sound System Extended MIDI", ".xmi");
        AddFromCulture(AudioFormatCategory.Midi, "MUS", "AdPlug", "DMX / DOOM Compact Game MIDI", ".mus");

        // Amateur Radio, Ultra-Low-Bitrate & Telecom Speech
        AddFromCulture(AudioFormatCategory.Telecom, "C2", "Codec2", "Codec 2 (450–3200 bps) Amateur Radio Vocoder", ".c2");
        AddFromCulture(AudioFormatCategory.Telecom, "AMR", "FFmpeg", "AMR-NB / AMR-WB Cellular Speech Codec", ".amr", ".awb");
        AddFromCulture(AudioFormatCategory.Telecom, "3GP", "FFmpeg", "3GPP Mobile Media / AMR-AAC Audio", ".3gp", ".3gpp");
        AddFromCulture(AudioFormatCategory.Telecom, "VOICE", "FFmpeg", "Low-Bitrate Telecom Speech Stream", ".gsm", ".spx");

        // Lossless / Studio
        Add(AudioFormatCategory.Lossless, "FLAC", "FFmpeg", Strings.CategoryLossless + " — FLAC", "Lossless studio audio archive — FLAC", ".flac");
        Add(AudioFormatCategory.Lossless, "WAV", "NAudio", Strings.CategoryLossless + " — WAV PCM", "Uncompressed PCM audio — WAV", ".wav");
        Add(AudioFormatCategory.Lossless, "LOSSLESS", "FFmpeg", Strings.CategoryLossless, "Lossless high-resolution audio", ".aiff", ".aif", ".alac", ".ape", ".wv", ".tta", ".dsf", ".dff");

        // Digital Streams & Media Containers
        Add(AudioFormatCategory.Digital, "OGG", "NVorbis", "Ogg Vorbis", "Ogg Vorbis — Open-source high-efficiency audio", ".ogg", ".oga");
        Add(AudioFormatCategory.Digital, "OPUS", "FFmpeg", "Opus", "Opus — Modern low-latency high quality", ".opus");
        Add(AudioFormatCategory.Digital, "MP3", "NAudio", "MPEG Layer-3 (MP3)", "MPEG Layer-3 classic digital audio", ".mp3");
        Add(AudioFormatCategory.Digital, "M4A", "MediaFoundation", "MPEG-4 AAC / ALAC", "MPEG-4 AAC / ALAC audio container", ".m4a", ".aac");
        Add(AudioFormatCategory.Digital, "WMA", "MediaFoundation", "Windows Media Audio", "Windows Media Audio", ".wma");
        Add(AudioFormatCategory.Digital, "MP2", "FFmpeg", "MPEG Layer-2 (MP2)", "MPEG Layer-2 broadcast audio", ".mp2");
        Add(AudioFormatCategory.Digital, "WEBA", "FFmpeg", "WebM / Opus", "WebM / Opus media stream", ".weba", ".webm");
        Add(AudioFormatCategory.Digital, "VIDEO", "FFmpeg", Strings.CategoryDigital + " (Video)", "Multimedia video & audio container",
            ".mp4", ".m4v", ".mkv", ".flv", ".ts", ".m2ts", ".mts", ".avi", ".mov", ".wmv",
            ".mpg", ".mpeg", ".vob", ".ogv", ".divx", ".mka", ".mpc", ".ac3", ".dts");

        return d;
    }
}
