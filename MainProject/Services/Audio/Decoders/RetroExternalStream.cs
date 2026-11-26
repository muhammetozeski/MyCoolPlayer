using System.Diagnostics;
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
        EmbeddedComment = FormatCatalog.Describe(ext).CultureNoteTr;
        _wavStream = new NAudioDirectStream(wavPath);
    }

    static string EnsureRenderedWav(string sourcePath, string ext, out string engineLabel)
    {
        Directory.CreateDirectory(FilePaths.RetroRenderCacheDirectory);
        var fi = new FileInfo(sourcePath);
        string key = $"{sourcePath}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        string cachedWav = Path.Combine(FilePaths.RetroRenderCacheDirectory, $"{hash}.wav");

        if (File.Exists(cachedWav) && new FileInfo(cachedWav).Length > 1024)
        {
            engineLabel = $"RetroCache ({ext.TrimStart('.').ToUpperInvariant()})";
            return cachedWav;
        }

        string tempWav = cachedWav + ".tmp.wav";
        List<Exception> errors = [];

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
                yield return ("NostalgicRenderer (Hively)", RunNostalgic);
                break;

            case ".fc13":
            case ".fc14":
            case ".bp":
            case ".sid":
                yield return ("NostalgicRenderer", RunNostalgic);
                break;
        }
    }

    static void RunNostalgic(string src, string dst)
    {
        string settingsDir = Path.Combine(AppPaths.AppCache, "NostalgicSettings");
        Directory.CreateDirectory(settingsDir);
        RunTool("NostalgicRenderer.exe", "NostalgicRenderer", [src, dst, "180", settingsDir]);
    }

    static void RunTool(string exeName, string? subFolder, string[] args)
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
        if (!proc.WaitForExit(15000))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{exeName} timed out while rendering '{Path.GetFileName(args[0])}'.");
        }

        string stderr = stderrTask.Wait(1000) ? stderrTask.Result : string.Empty;
        _ = stdoutTask.Wait(500);

        if (proc.ExitCode != 0 && !string.IsNullOrWhiteSpace(stderr))
            throw new InvalidOperationException($"{exeName} exited with code {proc.ExitCode}: {stderr.Trim()}");
    }

    public int Read(float[] buffer, int offset, int count) => _wavStream.Read(buffer, offset, count);
    public void Seek(TimeSpan position) => _wavStream.Seek(position);
    public void Dispose() => _wavStream.Dispose();
}
