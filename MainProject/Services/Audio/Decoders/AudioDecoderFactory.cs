namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>
/// Selects the fastest native decoder for any audio file and cascades through automatic fallback decoders
/// if the primary engine fails.
/// </summary>
public static class AudioDecoderFactory
{
    const bool IsLogEnabled = true;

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

    static IEnumerable<(string Name, Func<string, IAudioTrackStream> Opener)> GetDecoderChain(string ext)
    {
        switch (ext)
        {
            // Codec2 — exclusive native decoder
            case ".c2":
                yield return ("Codec2", p => new Codec2Stream(p));
                yield return ("FFmpeg", p => new FfmpegPipeStream(p));
                break;

            // Keygen / Tracker / Future Composer modules — instant native libopenmpt with live notes/comments + FFmpeg fallback
            case ".xm":
            case ".it":
            case ".s3m":
            case ".mod":
            case ".mo3":
            case ".mtm":
            case ".mptm":
            case ".umx":
            case ".fc":
            case ".fc13":
            case ".fc14":
            case ".oxm":
            case ".mt2":
            case ".digi":
            case ".dtm":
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
            case ".imf":
            case ".j2b":
            case ".mdl":
            case ".med":
            case ".okt":
            case ".plm":
            case ".psm":
            case ".ptm":
            case ".stm":
            case ".ult":
                yield return ("OpenMPT", p => new OpenMptStream(p));
                yield return ("FFmpeg", p => new FfmpegPipeStream(p));
                break;

            // Game Console hardware chip dumps — instant native libgme + FFmpeg fallback
            case ".spc":
            case ".nsf":
            case ".nsfe":
            case ".gbs":
            case ".gym":
            case ".vgm":
            case ".vgz":
            case ".ay":
            case ".hes":
            case ".kss":
            case ".sap":
                yield return ("GME", p => new GmeStream(p));
                yield return ("FFmpeg", p => new FfmpegPipeStream(p));
                break;

            // MIDI — pure C# real-time MeltySynth + SoundFont + FFmpeg fallback
            case ".mid":
            case ".midi":
            case ".kar":
            case ".rmi":
                yield return ("MeltySynth", p => new MidiSynthStream(p));
                yield return ("FFmpeg", p => new FfmpegPipeStream(p));
                break;

            // Exotic Demoscene / Amiga / Atari / AdLib / C64 SID
            case ".v2m":
            case ".ym":
            case ".sc68":
            case ".d00":
            case ".rad":
            case ".hsc":
            case ".amd":
            case ".ahx":
            case ".hvl":
            case ".bp":
            case ".sid":
                yield return ("RetroExternal", p => new RetroExternalStream(p));
                yield return ("FFmpeg", p => new FfmpegPipeStream(p));
                break;

            // Ogg Vorbis — ultra-fast direct NVorbis (0-process!) + FFmpeg fallback
            case ".ogg":
            case ".oga":
                yield return ("NVorbis", p => new VorbisStream(p));
                yield return ("FFmpeg", p => new FfmpegPipeStream(p));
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
                yield return ("NAudioDirect", p => new NAudioDirectStream(p));
                yield return ("FFmpeg", p => new FfmpegPipeStream(p));
                break;

            // Opus, FLAC, AMR, 3GP, WebA/WebM, MKV, FLV, TS, AVI, WMV, MP2, ALAC, APE, etc.
            default:
                yield return ("FFmpeg", p => new FfmpegPipeStream(p));
                yield return ("NAudioDirect", p => new NAudioDirectStream(p));
                break;
        }
    }
}
