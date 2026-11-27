namespace MyCoolPlayer.MainProject.Services.Audio;

/// <summary>Tasteful deep-internet-culture audio format classification.</summary>
public enum AudioFormatCategory
{
    All = 0,
    Keygen = 1,
    Console = 2,
    Exotic = 3,
    Midi = 4,
    Telecom = 5,
    Lossless = 6,
    Digital = 7
}

/// <summary>Metadata describing a supported audio extension and its cultural category.</summary>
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

    public static IReadOnlyCollection<string> SupportedExtensions => Map.Keys;

    public static bool IsSupportedAudioFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path);
        return ext.Length > 1 && Map.ContainsKey(ext);
    }

    public static AudioFormatDescriptor Describe(string? pathOrExtension)
    {
        if (string.IsNullOrWhiteSpace(pathOrExtension))
            return new AudioFormatDescriptor(string.Empty, AudioFormatCategory.Digital, string.Empty, "FFmpeg", "Dijital ses", "Digital audio");
        string trimmed = pathOrExtension.Trim();
        string ext = trimmed.StartsWith('.') && !trimmed.Contains(Path.DirectorySeparatorChar) && !trimmed.Contains(Path.AltDirectorySeparatorChar) && trimmed.IndexOf('.', 1) < 0
            ? trimmed
            : Path.GetExtension(trimmed);
        if (!string.IsNullOrEmpty(ext) && Map.TryGetValue(ext, out var desc))
            return desc;
        return new AudioFormatDescriptor(ext.ToLowerInvariant(), AudioFormatCategory.Digital, ext.TrimStart('.').ToUpperInvariant(), "FFmpeg", "Dijital ses", "Digital audio");
    }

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
        var d = new Dictionary<string, AudioFormatDescriptor>(StringComparer.OrdinalIgnoreCase);

        void Add(AudioFormatCategory cat, string tag, string engine, string tr, string en, params string[] exts)
        {
            foreach (string ext in exts)
                d[ext] = new AudioFormatDescriptor(ext, cat, tag, engine, tr, en);
        }

        // Keygen Müzikleri (Tracker / Cracktro / Warez scene)
        Add(AudioFormatCategory.Keygen, "XM", "OpenMPT", "FastTracker II — Keygen sahnesinin kralı", "FastTracker II — Crown jewel of the keygen scene", ".xm");
        Add(AudioFormatCategory.Keygen, "IT", "OpenMPT", "Impulse Tracker — Derin efektler ve zengin örnekler", "Impulse Tracker — Deep effects and rich samples", ".it");
        Add(AudioFormatCategory.Keygen, "S3M", "OpenMPT", "Scream Tracker 3 — 90'lar DOS demoscene mirası", "Scream Tracker 3 — 90s DOS demoscene heritage", ".s3m");
        Add(AudioFormatCategory.Keygen, "MOD", "OpenMPT", "ProTracker — Amiga'nın 4 kanallı efsanesi", "ProTracker — The 4-channel Amiga legend", ".mod");
        Add(AudioFormatCategory.Keygen, "MO3", "OpenMPT", "Sıkıştırılmış tracker modülü (MP3/OGG + pattern)", "Compressed tracker module (MP3/OGG + patterns)", ".mo3");
        Add(AudioFormatCategory.Keygen, "MTM", "OpenMPT", "MultiTracker — Nadir çok kanallı DOS modülü", "MultiTracker — Rare multi-channel DOS module", ".mtm");
        Add(AudioFormatCategory.Keygen, "TRACKER", "OpenMPT", "Tracker modülü", "Tracker module", ".mptm", ".umx", ".669", ".amf", ".dbm", ".dmf", ".dsm", ".far", ".gdm", ".imf", ".j2b", ".mdl", ".med", ".okt", ".psm", ".ptm", ".stm", ".ult");

        // Kaset & Konsol (Chiptune / Hardware Sound Chips)
        Add(AudioFormatCategory.Console, "SPC", "GME", "Super Nintendo SPC700 ses çipi dökümü", "Super Nintendo SPC700 sound chip dump", ".spc");
        Add(AudioFormatCategory.Console, "SID", "Nostalgic/SID", "Commodore 64 SID 6581/8580 sentez çipi", "Commodore 64 SID 6581/8580 synth chip", ".sid");
        Add(AudioFormatCategory.Console, "YM", "StSound", "Atari ST YM2149 PSG kayıt akışı", "Atari ST YM2149 PSG register stream", ".ym");
        Add(AudioFormatCategory.Console, "CHIP", "GME", "8/16-bit konsol donanım sesi", "8/16-bit console hardware sound", ".nsf", ".nsfe", ".gbs", ".gym", ".vgm", ".vgz", ".ay", ".hes", ".kss", ".sap");

        // Egzotik & Demoscene (64K Intro Synths, Amiga Custom Engines, AdLib OPL2)
        Add(AudioFormatCategory.Exotic, "V2M", "V2Redux", "Farbrausch V2 — 64KB intro synth mucizesi", "Farbrausch V2 — 64KB intro softsynth marvel", ".v2m");
        Add(AudioFormatCategory.Exotic, "FC14", "Nostalgic", "Amiga Future Composer 1.4 sentez modülü", "Amiga Future Composer 1.4 synth module", ".fc14");
        Add(AudioFormatCategory.Exotic, "FC13", "Nostalgic", "Amiga Future Composer 1.3 sentez modülü", "Amiga Future Composer 1.3 synth module", ".fc13");
        Add(AudioFormatCategory.Exotic, "AHX", "Hively", "Abyss' Highest eXperience — Amiga saf sentez chiptune", "Abyss' Highest eXperience — Pure Amiga synth chiptune", ".ahx", ".hvl");
        Add(AudioFormatCategory.Exotic, "BP", "Nostalgic", "Brian Postma SoundMon — Klasik Amiga cracktro motoru", "Brian Postma SoundMon — Classic Amiga cracktro engine", ".bp");
        Add(AudioFormatCategory.Exotic, "SC68", "Sc68", "Atari ST / Amiga 68000 makine kodu müzik akışı", "Atari ST / Amiga 68000 machine-code music stream", ".sc68");
        Add(AudioFormatCategory.Exotic, "D00", "AdPlug", "EdLib (JCH) — AdLib OPL2 FM sentez", "EdLib (JCH) — AdLib OPL2 FM synth", ".d00");
        Add(AudioFormatCategory.Exotic, "RAD", "AdPlug", "Reality AdLib Tracker — Saf OPL2 FM", "Reality AdLib Tracker — Pure OPL2 FM", ".rad");
        Add(AudioFormatCategory.Exotic, "HSC", "AdPlug", "HSC Tracker — Erken dönem PC AdLib sahnesi", "HSC Tracker — Early PC AdLib scene", ".hsc");
        Add(AudioFormatCategory.Exotic, "AMD", "AdPlug", "AMUSIC — AdLib OPL2 sahne modülü", "AMUSIC — AdLib OPL2 scene module", ".amd");

        // MIDI / Sentez
        Add(AudioFormatCategory.Midi, "MIDI", "MeltySynth", "General MIDI — SoundFont canlı sentez", "General MIDI — Live SoundFont synthesis", ".mid", ".midi", ".kar", ".rmi");

        // Telsiz / Ultra-Düşük Bitrate (Codec2 + AMR + Speech)
        Add(AudioFormatCategory.Telecom, "C2", "Codec2", "Codec2 (450–3200 bps) — Dünyada tek oynatıcı", "Codec2 (450–3200 bps) — One-of-a-kind player", ".c2");
        Add(AudioFormatCategory.Telecom, "AMR", "FFmpeg", "AMR-NB / AMR-WB — Hücresel ses kodeği", "AMR-NB / AMR-WB — Cellular speech codec", ".amr", ".awb");
        Add(AudioFormatCategory.Telecom, "3GP", "FFmpeg", "3GPP mobil medya / AMR-AAC ses", "3GPP mobile media / AMR-AAC audio", ".3gp", ".3gpp");
        Add(AudioFormatCategory.Telecom, "VOICE", "FFmpeg", "Düşük bitrate konuşma akışı", "Low-bitrate voice stream", ".gsm", ".spx");

        // Kayıpsız / Stüdyo
        Add(AudioFormatCategory.Lossless, "FLAC", "FFmpeg", "Kayıpsız stüdyo ses arşivi", "Lossless studio audio archive", ".flac");
        Add(AudioFormatCategory.Lossless, "WAV", "NAudio", "Sıkıştırılmamış PCM ses", "Uncompressed PCM audio", ".wav");
        Add(AudioFormatCategory.Lossless, "LOSSLESS", "FFmpeg", "Kayıpsız yüksek çözünürlüklü ses", "Lossless high-resolution audio", ".aiff", ".aif", ".alac", ".ape", ".wv", ".tta", ".dsf", ".dff");

        // Dijital Akış & Medya (Standard audio + video-extracted audio)
        Add(AudioFormatCategory.Digital, "OGG", "NVorbis", "Ogg Vorbis — Açık kaynak yüksek verimli ses", "Ogg Vorbis — Open-source high-efficiency audio", ".ogg", ".oga");
        Add(AudioFormatCategory.Digital, "OPUS", "FFmpeg", "Opus — Modern düşük gecikmeli yüksek kalite", "Opus — Modern low-latency high quality", ".opus");
        Add(AudioFormatCategory.Digital, "MP3", "NAudio", "MPEG Layer-3 klasik dijital ses", "MPEG Layer-3 classic digital audio", ".mp3");
        Add(AudioFormatCategory.Digital, "M4A", "MediaFoundation", "MPEG-4 AAC / ALAC ses konteyneri", "MPEG-4 AAC / ALAC audio container", ".m4a", ".aac");
        Add(AudioFormatCategory.Digital, "WMA", "MediaFoundation", "Windows Media Audio", "Windows Media Audio", ".wma");
        Add(AudioFormatCategory.Digital, "MP2", "FFmpeg", "MPEG Layer-2 yayın sesi", "MPEG Layer-2 broadcast audio", ".mp2");
        Add(AudioFormatCategory.Digital, "WEBA", "FFmpeg", "WebM / Opus ses akışı", "WebM / Opus audio stream", ".weba", ".webm");
        Add(AudioFormatCategory.Digital, "VIDEO", "FFmpeg", "Video konteynerinden doğrudan ses akışı", "Direct audio stream from video container", ".mp4", ".mkv", ".flv", ".ts", ".avi", ".wmv", ".mka", ".mpc", ".ac3", ".dts");

        return d;
    }
}
