using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NAudio.Wave;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>
/// Decodes exotic demoscene/Amiga/Atari/AdLib formats (.v2m, .ym, .sc68, .d00, .rad, .hsc, .amd, .ahx, .hvl, .fc13, .fc14, .bp, .sid)
/// using bundled native renderers with AppCache WAV caching so replays start instantaneously.
/// </summary>
public sealed class RetroExternalStream : IAudioTrackStream
{
    const bool IsLogEnabled = true;
    readonly NAudioDirectStream _wavStream;

    public WaveFormat WaveFormat => _wavStream.WaveFormat;
    public string DecoderName { get; }
    public TimeSpan Duration => _wavStream.Duration;
    public TimeSpan Position => _wavStream.Position;
    public bool CanSeek => true;
    public bool IsEnded => _wavStream.IsEnded;
    public string? EmbeddedComment { get; }

    public RetroExternalStream(string filePath)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        string wavPath = EnsureRenderedWav(filePath, ext, out string engineLabel);
        DecoderName = engineLabel;
        var desc = FormatCatalog.Describe(ext);
        EmbeddedComment = LocManager.Current == "tr" ? desc.CultureNoteTr : desc.CultureNoteEn;
        _wavStream = new NAudioDirectStream(wavPath);
    }

    static string EnsureRenderedWav(string sourcePath, string ext, out string engineLabel)
    {
        Directory.CreateDirectory(FilePaths.RetroRenderCacheDirectory);
        var fi = new FileInfo(sourcePath);
        // Hash file length + first 8 KB of content (independent of LastWriteTimeUtc so NTFS ADS GUID stamping never invalidates cache)
        byte[] headerSample = new byte[(int)Math.Min(8192, fi.Length)];
        using (var fs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            fs.ReadExactly(headerSample, 0, headerSample.Length);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(Encoding.UTF8.GetBytes($"{ext}|{fi.Length}|"));
        sha.AppendData(headerSample);
        string hash = Convert.ToHexString(sha.GetHashAndReset())[..16];
        string cachedWav = Path.Combine(FilePaths.RetroRenderCacheDirectory, $"{hash}.wav");

        if (File.Exists(cachedWav) && new FileInfo(cachedWav).Length > 1024)
        {
            engineLabel = $"RetroCache ({ext.TrimStart('.').ToUpperInvariant()})";
            return cachedWav;
        }

        string tempWav = $"{cachedWav}.{Guid.NewGuid():N}.tmp.wav";
        List<Exception> errors = [];

        try
        {
            foreach (var (name, renderAction) in GetRenderersForExtension(ext))
            {
                try
                {
                    if (File.Exists(tempWav)) File.Delete(tempWav);
                    renderAction(sourcePath, tempWav);
                    if (File.Exists(tempWav) && new FileInfo(tempWav).Length > 1024)
                    {
                        File.Move(tempWav, cachedWav, overwrite: true);
                        engineLabel = name;
                        return cachedWav;
                    }
                }
                catch (Exception ex)
                {
                    errors.Add(ex);
                    Log($"Retro renderer '{name}' failed for '{Path.GetFileName(sourcePath)}': {ex.Message}", isRun: IsLogEnabled);
                }
            }
        }
        finally
        {
            try { if (File.Exists(tempWav)) File.Delete(tempWav); } catch (Exception) { }
        }

        throw new AggregateException($"All retro renderers failed for '{Path.GetFileName(sourcePath)}'.", errors);
    }

    static IEnumerable<(string Name, Action<string, string> Render)> GetRenderersForExtension(string ext)
    {
        switch (ext)
        {
            case ".v2m":
                yield return ("V2Redux (v2dump)", (src, dst) => RunTool("v2dump.exe", null, [src, dst]));
                break;

            case ".ym":
                yield return ("StSound (RenderYm)", (src, dst) => RunTool("RenderYm.exe", null, [src, dst]));
                break;

            case ".sc68":
                yield return ("SC68 (RenderSc68)", (src, dst) => RunTool("RenderSc68.exe", null, [src, dst, "180"]));
                break;

            case ".d00":
            case ".rad":
            case ".hsc":
            case ".amd":
                yield return ("AdPlug (OPL2)", (src, dst) => RunTool("RenderAdPlug.exe", null, [src, dst, "180"]));
                break;

            case ".ahx":
            case ".hvl":
                yield return ("HivelyTracker (hvl2wav)", (src, dst) => RunTool("hvl2wav.exe", null, ["-fn48000", "-o" + dst, src]));
                yield return ("NostalgicRenderer (Hively)", (src, dst) => RunNostalgic(src, dst, 180, 30000));
                break;

            case ".fc13":
            case ".fc14":
            case ".bp":
                yield return ("NostalgicRenderer", (src, dst) => RunNostalgic(src, dst, 180, 30000));
                break;

            case ".sid":
                yield return ("NostalgicRenderer (SidPlay)", (src, dst) => RunNostalgic(src, dst, 60, 90000));
                break;
        }
    }

    static void RunNostalgic(string src, string dst, int seconds = 180, int timeoutMs = 30000)
    {
        string settingsDir = Path.Combine(AppPaths.AppCache, "NostalgicSettings");
        Directory.CreateDirectory(settingsDir);
        string sidIni = Path.Combine(settingsDir, "SidPlay.ini");
        if (!File.Exists(sidIni))
        {
            try { File.WriteAllText(sidIni, "[Options]\r\nMixer=Interpolate\r\n"); }
            catch (Exception ex) { Log($"SidPlay.ini write failed: {ex.Message}", isRun: IsLogEnabled); }
        }
        RunTool("NostalgicRenderer.exe", "NostalgicRenderer", [src, dst, seconds.ToString(CultureInfo.InvariantCulture), settingsDir], timeoutMs);
    }

    static void RunTool(string exeName, string? subFolder, string[] args, int timeoutMs = 25000)
    {
        string? exePath = NativeLibraryLoader.ResolveToolExecutable(exeName, subFolder);
        if (exePath is null)
            throw new FileNotFoundException($"Bundled retro renderer '{exeName}' not found.");

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? AppPaths.DecodersDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {exeName}.");
        // Drain stdout & stderr concurrently to prevent OS pipe buffer deadlocks (e.g. NostalgicRenderer verbose output)
        Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
        if (!proc.WaitForExit(timeoutMs))
        {
            try { proc.Kill(entireProcessTree: true); }
            catch (Exception ex) { Log($"{exeName} timeout kill failed: {ex.Message}", isRun: IsLogEnabled); }
            string inputLabel = args.FirstOrDefault(a => !a.StartsWith('-')) ?? args[0];
            throw new TimeoutException($"{exeName} timed out while rendering '{Path.GetFileName(inputLabel)}'.");
        }

        string stderr = string.Empty;
        try { stderr = stderrTask.Wait(1000) ? stderrTask.Result : string.Empty; } catch (Exception) { }
        try { _ = stdoutTask.Wait(500); } catch (Exception) { }

        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"{exeName} exited with code {proc.ExitCode}: {(string.IsNullOrWhiteSpace(stderr) ? "no stderr output" : stderr.Trim())}");
    }

    public int Read(float[] buffer, int offset, int count) => _wavStream.Read(buffer, offset, count);
    public void Seek(TimeSpan position) => _wavStream.Seek(position);
    public void Dispose() => _wavStream.Dispose();
}
