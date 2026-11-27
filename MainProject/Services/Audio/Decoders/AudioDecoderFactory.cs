using System.Runtime.CompilerServices;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>
/// Selects the fastest native decoder for any audio file and cascades through automatic fallback decoders
/// if the primary engine fails.
/// </summary>
public static class AudioDecoderFactory
{
    const bool IsLogEnabled = true;

    /// <summary>Opens the best live in-process audio decoder for <paramref name="filePath"/> with automatic fallback cascading.</summary>
    /// <param name="filePath">Absolute path to the audio file.</param>
    /// <returns>An initialized <see cref="IAudioTrackStream"/> ready for playback.</returns>
    public static IAudioTrackStream Open(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"Audio file not found: {filePath}", filePath);

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        List<Exception> failures = [];

        foreach (var (name, opener) in GetDecoderChain(ext))
        {
            try
            {
                var stream = opener(filePath);
                Log($"Opened '{Path.GetFileName(filePath)}' with decoder '{stream.DecoderName}'", isRun: IsLogEnabled);
                return stream;
            }
            catch (Exception ex)
            {
                failures.Add(ex);
                Log($"Decoder '{name}' failed for '{Path.GetFileName(filePath)}': {ex.Message}", isRun: IsLogEnabled);
            }
        }

        throw new AggregateException($"No decoder could open '{Path.GetFileName(filePath)}'.", failures);
    }

    static IAudioTrackStream OpenSidStream(string filePath)
    {
        NativeLibraryLoader.EnsureManagedDecodersPreloaded();
        return CreateSidStreamCore(filePath);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static IAudioTrackStream CreateSidStreamCore(string filePath) => new SidStream(filePath);

    static IAudioTrackStream OpenNostalgicModuleStream(string filePath)
    {
        NativeLibraryLoader.EnsureManagedDecodersPreloaded();
        return CreateNostalgicModuleStreamCore(filePath);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static IAudioTrackStream CreateNostalgicModuleStreamCore(string filePath) => new NostalgicModuleStream(filePath);

    static IEnumerable<(string Name, Func<string, IAudioTrackStream> Opener)> GetDecoderChain(string ext)
    {
        switch (ext)
        {
            // Codec2 — exclusive native amateur radio vocoder
            case ".c2":
                yield return ("Codec2", static p => new Codec2Stream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // HivelyTracker / AHX / THX — live native pure mathematical Amiga synthesis
            case ".ahx":
            case ".hvl":
            case ".thx":
                yield return ("HivelyTracker", static p => new HivelyStream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Atari ST YM2149F PSG register streams — live native StSound
            case ".ym":
                yield return ("StSound", static p => new StSoundStream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Atari ST / Amiga Motorola 68000 executable music — live native Sc68
            case ".sc68":
            case ".sndh":
                yield return ("Sc68", static p => new Sc68Stream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Farbrausch V2 64KB intro synthesizer + Ronan speech — live native V2Redux
            case ".v2m":
                yield return ("V2Redux", static p => new V2ReduxStream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Commodore 64 MOS 6581 / CSG 8580 SID — live in-process LibSidPlayFp
            case ".sid":
            case ".psid":
            case ".rsid":
                yield return ("LibSidPlayFp", OpenSidStream);
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Amiga Future Composer — live NostalgicPlayer primary with OpenMPT and FFmpeg fallbacks
            case ".fc":
            case ".fc13":
            case ".fc14":
                yield return ("NostalgicPlayer", OpenNostalgicModuleStream);
                yield return ("OpenMPT", static p => new OpenMptStream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Amiga Brian Postma SoundMon — live NostalgicPlayer
            case ".bp":
            case ".bp2":
            case ".bp3":
                yield return ("NostalgicPlayer", OpenNostalgicModuleStream);
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Exclusive AdLib / Yamaha OPL2 / OPL3 FM formats — live native AdPlug
            case ".d00":
            case ".rad":
            case ".hsc":
            case ".amd":
            case ".xms":
            case ".wlf":
            case ".adlib":
            case ".dro":
            case ".cmf":
            case ".lds":
            case ".laa":
            case ".sci":
            case ".rol":
            case ".a2m":
            case ".a2t":
            case ".sat":
            case ".sa2":
            case ".raw":
            case ".rac":
            case ".hsq":
            case ".sqx":
            case ".sdb":
            case ".agd":
            case ".ha2":
            case ".rix":
            case ".mkf":
            case ".adl":
            case ".xmi":
            case ".mus":
            case ".mdy":
            case ".ims":
            case ".mdi":
            case ".sop":
            case ".fmk":
            case ".dfm":
            case ".cff":
            case ".dmo":
            case ".sng":
            case ".mtk":
            case ".mtr":
            case ".mad":
            case ".hsp":
            case ".xad":
            case ".bmf":
            case ".bam":
            case ".ksm":
            case ".mkj":
            case ".plx":
            case ".m":
            case ".xsm":
            case ".pis":
            case ".msc":
            case ".jbm":
            case ".got":
            case ".wm":
                yield return ("AdPlug", static p => new AdPlugStream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Smart Cascade: .imf (Imago Orpheus tracker vs Apogee/id OPL2) and .dtm (Digital Tracker vs DeFy AdLib)
            case ".imf":
            case ".dtm":
                yield return ("OpenMPT", static p => new OpenMptStream(p));
                yield return ("AdPlug", static p => new AdPlugStream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Smart Cascade: .vgm/.vgz (console/arcade GME primary, OPL2/OPL3 AdPlug fallback)
            case ".vgm":
            case ".vgz":
                yield return ("GME", static p => new GmeStream(p));
                yield return ("AdPlug", static p => new AdPlugStream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Keygen / Tracker modules — instant native libopenmpt with live notes/comments + FFmpeg fallback
            case ".xm":
            case ".it":
            case ".s3m":
            case ".mod":
            case ".mo3":
            case ".mtm":
            case ".mptm":
            case ".umx":
            case ".oxm":
            case ".mt2":
            case ".digi":
            case ".sfx":
            case ".sfx2":
            case ".symmod":
            case ".c67":
            case ".669":
            case ".amf":
            case ".dbm":
            case ".dmf":
            case ".dsm":
            case ".far":
            case ".gdm":
            case ".j2b":
            case ".mdl":
            case ".med":
            case ".mmd0":
            case ".mmd1":
            case ".mmd2":
            case ".mmd3":
            case ".okt":
            case ".plm":
            case ".psm":
            case ".ptm":
            case ".stm":
            case ".ult":
                yield return ("OpenMPT", static p => new OpenMptStream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Game Console hardware chip dumps — instant native libgme + FFmpeg fallback
            case ".spc":
            case ".nsf":
            case ".nsfe":
            case ".gbs":
            case ".gym":
            case ".ay":
            case ".hes":
            case ".kss":
            case ".sap":
                yield return ("GME", static p => new GmeStream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // MIDI — pure C# real-time MeltySynth + SoundFont + FFmpeg fallback
            case ".mid":
            case ".midi":
            case ".kar":
            case ".rmi":
                yield return ("MeltySynth", static p => new MidiSynthStream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Ogg Vorbis — ultra-fast direct NVorbis (0-process!) + FFmpeg fallback
            case ".ogg":
            case ".oga":
                yield return ("NVorbis", static p => new VorbisStream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Standard direct NAudio / MediaFoundation formats + FFmpeg fallback
            case ".wav":
            case ".mp3":
            case ".aiff":
            case ".aif":
            case ".m4a":
            case ".aac":
            case ".wma":
            case ".mp4":
                yield return ("NAudioDirect", static p => new NAudioDirectStream(p));
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                break;

            // Opus, FLAC, AMR, 3GP, WebA/WebM, MKV, FLV, TS, AVI, WMV, MP2, ALAC, APE, etc.
            default:
                yield return ("FFmpeg", static p => new FfmpegPipeStream(p));
                yield return ("NAudioDirect", static p => new NAudioDirectStream(p));
                break;
        }
    }
}
