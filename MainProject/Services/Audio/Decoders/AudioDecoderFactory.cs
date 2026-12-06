using System.Diagnostics;
using System.Runtime.CompilerServices;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>
/// Selects the fastest native decoder for any audio file and executes an explicit nested recovery cascade
/// (primary native engine -&gt; secondary engine -&gt; <see cref="FfmpegPipeStream"/> -&gt; <see cref="NAudioDirectStream"/>)
/// if earlier engines fail.
/// </summary>
public static class AudioDecoderFactory
{
    const bool IsLogEnabled = true;

    readonly record struct DecoderCandidate(string Name, Func<string, IAudioTrackStream> Opener);

    /// <summary>Opens the best live in-process audio decoder for <paramref name="filePath"/> with explicit nested fallback cascading.</summary>
    /// <param name="filePath">Absolute path to the audio file.</param>
    /// <returns>An initialized <see cref="IAudioTrackStream"/> ready for playback.</returns>
    public static IAudioTrackStream Open(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            throw new FileNotFoundException($"Audio file not found: {filePath}", filePath);

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        string fileName = Path.GetFileName(filePath);
        List<DecoderCandidate> chain = BuildFullCandidateChain(ext);
        List<Exception> failures = new(chain.Count);

        try
        {
            return OpenSingleCandidate(filePath, fileName, chain[0], attemptIndex: 1, totalCandidates: chain.Count);
        }
        catch (Exception primaryEx)
        {
            failures.Add(WrapEngineFailure(chain[0].Name, primaryEx));
            if (chain.Count > 1)
            {
                try
                {
                    return OpenSingleCandidate(filePath, fileName, chain[1], attemptIndex: 2, totalCandidates: chain.Count);
                }
                catch (Exception secondaryEx)
                {
                    failures.Add(WrapEngineFailure(chain[1].Name, secondaryEx));
                    if (chain.Count > 2)
                    {
                        try
                        {
                            return OpenSingleCandidate(filePath, fileName, chain[2], attemptIndex: 3, totalCandidates: chain.Count);
                        }
                        catch (Exception tertiaryEx)
                        {
                            failures.Add(WrapEngineFailure(chain[2].Name, tertiaryEx));
                            for (int idx = 3; idx < chain.Count; idx++)
                            {
                                try
                                {
                                    return OpenSingleCandidate(filePath, fileName, chain[idx], attemptIndex: idx + 1, totalCandidates: chain.Count);
                                }
                                catch (Exception extraEx)
                                {
                                    failures.Add(WrapEngineFailure(chain[idx].Name, extraEx));
                                }
                            }
                        }
                    }
                }
            }
        }

        var aggregate = new AggregateException(
            $"No decoder could open '{fileName}' after exhausting {failures.Count} candidate engine(s): {string.Join(" -> ", chain.Select(static c => c.Name))}.",
            failures);
        LogSafely($"Decoder cascade exhausted for '{fileName}': {aggregate}", isRun: IsLogEnabled);
        throw aggregate;
    }

    static IAudioTrackStream OpenSingleCandidate(
        string filePath,
        string fileName,
        DecoderCandidate candidate,
        int attemptIndex,
        int totalCandidates)
    {
        Stopwatch sw = Stopwatch.StartNew();
        IAudioTrackStream? halfOpened = null;
        try
        {
            halfOpened = candidate.Opener(filePath);
            if (halfOpened.WaveFormat is null || halfOpened.WaveFormat.SampleRate <= 0 || halfOpened.WaveFormat.Channels <= 0)
                throw new InvalidDataException($"Decoder '{candidate.Name}' initialized an invalid WaveFormat.");

            sw.Stop();
            IAudioTrackStream ready = halfOpened;
            halfOpened = null;
            Log(
                $"Decoder cascade opened '{fileName}'; engine={ready.DecoderName}; candidate={candidate.Name}; attempt={attemptIndex}/{totalCandidates}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}",
                isRun: IsLogEnabled);
            return ready;
        }
        catch (Exception ex)
        {
            sw.Stop();
            LogSafely(
                $"Decoder attempt failed for '{fileName}'; engine={candidate.Name}; attempt={attemptIndex}/{totalCandidates}; elapsedMs={sw.Elapsed.TotalMilliseconds:F3}; reason={ex.Message}",
                isRun: IsLogEnabled);
            throw;
        }
        finally
        {
            if (halfOpened is not null)
            {
                try
                {
                    halfOpened.Dispose();
                }
                catch (Exception disposeEx)
                {
                    LogSafely($"Half-opened decoder '{candidate.Name}' cleanup failed for '{fileName}': {disposeEx.Message}", isRun: IsLogEnabled);
                }
            }
        }
    }

    static Exception WrapEngineFailure(string engineName, Exception inner) =>
        new InvalidOperationException($"[{engineName}] {inner.Message}", inner);

    static List<DecoderCandidate> BuildFullCandidateChain(string ext)
    {
        List<DecoderCandidate> list = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, opener) in GetDecoderChain(ext))
        {
            if (seen.Add(name))
                list.Add(new DecoderCandidate(name, opener));
        }

        // Guarantee universal FFmpeg -> NAudioDirect tail so misnamed containers or missing external binaries still recover
        if (seen.Add("FFmpeg"))
            list.Add(new DecoderCandidate("FFmpeg", static p => new FfmpegPipeStream(p)));
        if (seen.Add("NAudioDirect"))
            list.Add(new DecoderCandidate("NAudioDirect", static p => new NAudioDirectStream(p)));

        return list;
    }

    #region Shared Resilient File Staging & Universal Metadata Probe

    /// <summary>
    /// Reads an audio file into memory using a 3-tier nested recovery chain
    /// (shared read stream -&gt; short backoff sequential copy -&gt; isolated <c>AppCache\DecoderStage</c> shadow copy)
    /// so external locks from Explorer, cloud sync, or taggers do not fail playback.
    /// </summary>
    /// <param name="filePath">Absolute path to the source audio file.</param>
    /// <returns>Complete raw file byte array.</returns>
    public static byte[] ReadTrackBytesResilient(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"Audio file not found: {filePath}", filePath);

        string fileName = Path.GetFileName(filePath);
        Stopwatch sw = Stopwatch.StartNew();
        try
        {
            using var fs = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 65536,
                FileOptions.SequentialScan);
            long len = fs.Length;
            if (len <= 0)
                return [];
            if (len > 512L * 1024 * 1024)
                throw new InvalidDataException($"Audio file '{fileName}' exceeds 512 MB in-memory decoder safety cap ({len} bytes).");

            byte[] buffer = GC.AllocateUninitializedArray<byte>((int)len);
            fs.ReadExactly(buffer);
            return buffer;
        }
        catch (Exception tier1Ex) when (tier1Ex is IOException or UnauthorizedAccessException)
        {
            LogSafely($"ReadTrackBytesResilient Tier 1 hit lock on '{fileName}'; retrying Tier 2 backoff stream copy: {tier1Ex.Message}", isRun: IsLogEnabled);
            try
            {
                Thread.Sleep(25);
                using var fs = new FileStream(
                    filePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var ms = new MemoryStream(fs.CanSeek && fs.Length is > 0 and < 64 * 1024 * 1024 ? (int)fs.Length : 65536);
                fs.CopyTo(ms);
                byte[] recovered = ms.ToArray();
                Log($"ReadTrackBytesResilient Tier 2 succeeded for '{fileName}' ({recovered.Length} bytes, {sw.Elapsed.TotalMilliseconds:F2} ms)", isRun: IsLogEnabled);
                return recovered;
            }
            catch (Exception tier2Ex)
            {
                LogSafely($"ReadTrackBytesResilient Tier 2 failed for '{fileName}'; attempting Tier 3 shadow staging copy: {tier2Ex.Message}", isRun: IsLogEnabled);
                string stageDir = Path.Combine(AppPaths.AppCache, "DecoderStage");
                string stageFile = Path.Combine(stageDir, $"{Guid.NewGuid():N}{Path.GetExtension(filePath)}");
                try
                {
                    Directory.CreateDirectory(stageDir);
                    File.Copy(filePath, stageFile, overwrite: true);
                    byte[] shadowBytes = File.ReadAllBytes(stageFile);
                    Log($"ReadTrackBytesResilient Tier 3 shadow copy succeeded for '{fileName}' ({shadowBytes.Length} bytes, {sw.Elapsed.TotalMilliseconds:F2} ms)", isRun: IsLogEnabled);
                    return shadowBytes;
                }
                catch (Exception tier3Ex)
                {
                    throw new AggregateException(
                        $"All 3 file-read recovery tiers failed for '{fileName}'.",
                        tier1Ex,
                        tier2Ex,
                        tier3Ex);
                }
                finally
                {
                    TryCleanStagePath(stageFile, isDirectory: false);
                }
            }
        }
    }

    /// <summary>
    /// Copies <paramref name="filePath"/> and any small companion instrument/sample files in the same folder
    /// (such as OPL <c>.bnk</c>/<c>.ins</c> or Amiga <c>smpl.*</c>) into an isolated ASCII staging directory under
    /// <c>AppCache\DecoderStage</c> so native C <c>fopen</c> engines can recover from sharing locks or non-ANSI path failures.
    /// </summary>
    /// <param name="filePath">Original source audio path.</param>
    /// <returns>Tuple of staged audio path and temporary directory to clean up on dispose.</returns>
    internal static (string StagedFilePath, string StagingDirectory) StageFileWithCompanionsForNativeOpen(string filePath)
    {
        string stageDir = Path.Combine(AppPaths.AppCache, "DecoderStage", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stageDir);
        try
        {
            string ext = Path.GetExtension(filePath);
            string safePrimaryName = "track" + (string.IsNullOrWhiteSpace(ext) ? ".bin" : ext.ToLowerInvariant());
            string stagedPrimary = Path.Combine(stageDir, safePrimaryName);

            byte[] primaryBytes = ReadTrackBytesResilient(filePath);
            File.WriteAllBytes(stagedPrimary, primaryBytes);

            string? srcDir = Path.GetDirectoryName(filePath);
            string baseStem = Path.GetFileNameWithoutExtension(filePath);
            if (!string.IsNullOrWhiteSpace(srcDir) && Directory.Exists(srcDir))
            {
                foreach (string sibling in Directory.EnumerateFiles(srcDir))
                {
                    if (string.Equals(sibling, filePath, StringComparison.OrdinalIgnoreCase))
                        continue;

                    string sibName = Path.GetFileName(sibling);
                    string sibExt = Path.GetExtension(sibName).ToLowerInvariant();
                    bool isCompanion = sibExt is ".bnk" or ".ins" or ".ibk" or ".opli" or ".s3i" or ".nt" or ".as" or ".smp"
                        || sibName.StartsWith("smpl.", StringComparison.OrdinalIgnoreCase)
                        || sibName.StartsWith("smp.", StringComparison.OrdinalIgnoreCase)
                        || (!string.IsNullOrEmpty(baseStem) && Path.GetFileNameWithoutExtension(sibName).Equals(baseStem, StringComparison.OrdinalIgnoreCase));

                    if (!isCompanion)
                        continue;

                    try
                    {
                        var fi = new FileInfo(sibling);
                        if (fi.Length is > 0 and <= 8 * 1024 * 1024)
                        {
                            byte[] compBytes = ReadTrackBytesResilient(sibling);
                            string compDest = Path.Combine(stageDir, sibName);
                            File.WriteAllBytes(compDest, compBytes);
                        }
                    }
                    catch (Exception compEx)
                    {
                        LogSafely($"Companion staging skipped for '{sibName}': {compEx.Message}", isRun: IsLogEnabled);
                    }
                }
            }

            return (stagedPrimary, stageDir);
        }
        catch
        {
            TryCleanStagePath(stageDir, isDirectory: true);
            throw;
        }
    }

    /// <summary>Best-effort cleanup of a temporary decoder staging file or directory inside <c>AppCache</c>.</summary>
    internal static void TryCleanStagePath(string? path, bool isDirectory)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        try
        {
            if (isDirectory)
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            LogSafely($"DecoderStage cleanup deferred for '{Path.GetFileName(path)}': {ex.Message}", isRun: IsLogEnabled);
        }
    }

    /// <summary>
    /// Probes track duration, title, and artist across all 60+ formats using a 3-tier nested fallback:
    /// Tier 1 TagLibSharp -&gt; Tier 2 <see cref="ModernTrackMetadataProbe"/> -&gt; Tier 3 lightweight native/retro header open
    /// (skipping single-instance <c>libsc68</c> if currently active on the audio engine).
    /// </summary>
    /// <param name="filePath">Target audio file path.</param>
    /// <param name="durationSeconds">Resolved duration in seconds when greater than zero.</param>
    /// <param name="title">Resolved embedded title if non-empty.</param>
    /// <param name="artist">Resolved embedded artist/composer if non-empty.</param>
    /// <returns>True when at least one metadata field or positive duration was resolved.</returns>
    public static bool TryProbeTrackMetadataResilient(
        string filePath,
        out double durationSeconds,
        out string? title,
        out string? artist)
    {
        durationSeconds = 0;
        title = null;
        artist = null;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        bool isRetroOrSynth = FormatCatalog.Describe(filePath).Category is AudioFormatCategory.Keygen
            or AudioFormatCategory.Console
            or AudioFormatCategory.Exotic
            or AudioFormatCategory.Midi
            or AudioFormatCategory.Telecom;

        // Tier 1: Fast TagLib container header probe for standard tagged formats
        if (!isRetroOrSynth)
        {
            try
            {
                using var tf = TagLib.File.Create(filePath);
                double dur = tf.Properties?.Duration.TotalSeconds ?? 0;
                string? tTitle = tf.Tag?.Title?.Trim();
                string? tArtist = tf.Tag?.FirstPerformer?.Trim();
                if (dur > 0.1) durationSeconds = dur;
                if (!string.IsNullOrWhiteSpace(tTitle)) title = tTitle;
                if (!string.IsNullOrWhiteSpace(tArtist)) artist = tArtist;
                if (durationSeconds > 0.1)
                    return true;
            }
            catch (Exception tier1Ex)
            {
                LogSafely($"Metadata probe Tier 1 (TagLib) missed '{Path.GetFileName(filePath)}'; trying Tier 2: {tier1Ex.Message}", isRun: IsLogEnabled);
            }

            // Tier 2: ModernTrackMetadataProbe (NVorbis / ffprobe JSON) for .opus, .webm, .mkv, .ogg, etc.
            try
            {
                var modern = ModernTrackMetadataProbe.ProbeAsync(filePath, 48000, 2, 0, TimeSpan.Zero).GetAwaiter().GetResult();
                if (modern is not null)
                {
                    if (durationSeconds <= 0.1 && modern.Duration.TotalSeconds > 0.1)
                        durationSeconds = modern.Duration.TotalSeconds;
                    if (string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(modern.Title))
                        title = modern.Title.Trim();
                    if (string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(modern.Artist))
                        artist = modern.Artist.Trim();
                    if (durationSeconds > 0.1 || !string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(artist))
                        return true;
                }
            }
            catch (Exception tier2Ex)
            {
                LogSafely($"Metadata probe Tier 2 (ModernProbe) missed '{Path.GetFileName(filePath)}'; trying Tier 3: {tier2Ex.Message}", isRun: IsLogEnabled);
            }
        }

        // Tier 3: Lightweight stream header open for tracker/chip/MIDI/Codec2 or fallback containers
        if (ext is ".sc68" or ".sndh" && Sc68Stream.HasActiveNativeInstance)
            return false;

        try
        {
            using IAudioTrackStream stream = Open(filePath);
            if (stream.Duration.TotalSeconds > 0.1)
                durationSeconds = stream.Duration.TotalSeconds;
            if (stream is IRichCultureMetadata rich)
            {
                var snap = rich.GetCultureMetadata();
                string baseName = Path.GetFileNameWithoutExtension(filePath);
                if (string.IsNullOrWhiteSpace(title) && !string.IsNullOrWhiteSpace(snap.Title) &&
                    !string.Equals(snap.Title.Trim(), baseName, StringComparison.OrdinalIgnoreCase))
                {
                    title = snap.Title.Trim();
                }
                if (string.IsNullOrWhiteSpace(artist) && !string.IsNullOrWhiteSpace(snap.Artist))
                    artist = snap.Artist.Trim();
            }
            return durationSeconds > 0.1 || !string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(artist);
        }
        catch (Exception tier3Ex)
        {
            LogSafely($"Metadata probe Tier 3 (DecoderOpen) failed for '{Path.GetFileName(filePath)}': {tier3Ex.Message}", isRun: IsLogEnabled);
            return durationSeconds > 0.1 || !string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(artist);
        }
    }

    #endregion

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
