using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MyCoolPlayer.MainProject.Services.Platform;

/// <summary>
/// Portable per-installation single-instance Named Pipe IPC.
/// When a second instance from the same portable root is launched (e.g. double-clicking an audio/playlist file),
/// it forwards its CLI paths to the already-running instance and exits cleanly within milliseconds.
/// </summary>
public static class SingleInstanceService
{
    const bool IsLogEnabled = true;
    static Mutex? _mutex;
    static CancellationTokenSource? _serverCts;

    static string BuildScopeId()
    {
        string normalized = Path.GetFullPath(AppPaths.Root).TrimEnd('\\', '/').ToLowerInvariant();
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..10];
        return $"MyCoolPlayer_IPC_{hash}";
    }

    /// <summary>
    /// Returns true if this process is the primary instance (server started);
    /// returns false if an existing instance already owns this portable root and received our forwarded arguments.
    /// </summary>
    public static bool TryAcquireOrForward(string[]? rawArgs = null)
    {
        if (!OperatingSystem.IsWindows()) return true;

        string scope = BuildScopeId();
        string[] paths = (rawArgs ?? Environment.GetCommandLineArgs().Skip(1).ToArray())
            .Select(a => a.Trim().Trim('"'))
            .Where(a => !string.IsNullOrWhiteSpace(a) && !a.StartsWith("--", StringComparison.Ordinal) && (File.Exists(a) || Directory.Exists(a)))
            .ToArray();

        bool createdNew;
        try
        {
            _mutex = new Mutex(initiallyOwned: true, name: @"Local\" + scope, out createdNew);
        }
        catch
        {
            return true;
        }

        if (!createdNew)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", scope, PipeDirection.Out);
                client.Connect(1500);
                string payload = JsonSerializer.Serialize(paths);
                byte[] bytes = Encoding.UTF8.GetBytes(payload);
                client.Write(bytes, 0, bytes.Length);
                client.Flush();
                Log($"Forwarded {paths.Length} path(s) to existing instance via pipe '{scope}'.", isRun: IsLogEnabled);
                return false;
            }
            catch (Exception ex)
            {
                Log($"Single-instance forward failed ({ex.Message}); continuing as standalone.", isRun: IsLogEnabled);
                return true;
            }
        }

        _serverCts = new CancellationTokenSource();
        _ = Task.Run(() => RunPipeServerAsync(scope, _serverCts.Token));
        return true;
    }

    static async Task RunPipeServerAsync(string pipeName, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                using var reader = new StreamReader(server, Encoding.UTF8);
                string json = await reader.ReadToEndAsync(ct).ConfigureAwait(false);
                string[] paths = string.IsNullOrWhiteSpace(json)
                    ? []
                    : (JsonSerializer.Deserialize<string[]>(json) ?? []);
                WindowHostBridge.RaiseExternalOpenPaths(paths);
                WindowHostBridge.BringAllToFront?.Invoke();
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                await Task.Delay(250, ct).ConfigureAwait(false);
            }
        }
    }

    public static void Shutdown()
    {
        try { _serverCts?.Cancel(); }
        catch (Exception ex) { Log($"SingleInstance cancel failed: {ex.Message}", isRun: IsLogEnabled); }
        try { _mutex?.ReleaseMutex(); }
        catch (Exception ex) { Log($"SingleInstance mutex release failed: {ex.Message}", isRun: IsLogEnabled); }
        try { _mutex?.Dispose(); }
        catch (Exception ex) { Log($"SingleInstance mutex dispose failed: {ex.Message}", isRun: IsLogEnabled); }
        _mutex = null;
    }
}
