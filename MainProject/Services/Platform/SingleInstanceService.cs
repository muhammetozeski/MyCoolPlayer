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
    const int ClientForwardAttempts = 3;
    const int ServerReadTimeoutMs = 5000;
    static readonly JsonSerializerOptions PipeJsonOptions = new() { PropertyNameCaseInsensitive = true };
    static Mutex? _mutex;
    static bool _ownsMutex;
    static CancellationTokenSource? _serverCts;

    sealed class PipeCommandEnvelope
    {
        public string? Action { get; set; }
        public string? Source { get; set; }
        public string[]? Paths { get; set; }
    }

    /// <summary>Returns the deterministic per-installation Named Pipe identifier for this portable root.</summary>
    /// <returns>Named Pipe name without the <c>\\.\pipe\</c> prefix.</returns>
    public static string GetPipeName() => BuildScopeId();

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
            _ownsMutex = createdNew;
        }
        catch (AbandonedMutexException)
        {
            _ownsMutex = true;
            createdNew = true;
        }
        catch (Exception ex)
        {
            Log($"SingleInstance mutex creation failed ({ex.Message}); continuing as standalone.", isRun: IsLogEnabled);
            return true;
        }

        if (!createdNew)
        {
            _mutex?.Dispose();
            _mutex = null;
            _ownsMutex = false;

            string payload = JsonSerializer.Serialize(paths);
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            List<Exception> forwardErrors = [];

            for (int attempt = 1; attempt <= ClientForwardAttempts; attempt++)
            {
                try
                {
                    using var client = new NamedPipeClientStream(".", scope, PipeDirection.Out);
                    client.Connect(attempt == 1 ? 900 : 1200);
                    client.Write(bytes, 0, bytes.Length);
                    client.Flush();
                    Log($"Forwarded {paths.Length} path(s) to existing instance via pipe '{scope}' on attempt {attempt}.", isRun: IsLogEnabled);
                    return false;
                }
                catch (Exception ex)
                {
                    forwardErrors.Add(ex);
                    LogSafely($"Single-instance forward attempt {attempt}/{ClientForwardAttempts} failed on '{scope}': {ex.Message}", isRun: IsLogEnabled);
                    if (attempt < ClientForwardAttempts)
                        Thread.Sleep(60 * attempt);
                }
            }

            LogSafely(
                $"Single-instance forward exhausted {ClientForwardAttempts} attempts; continuing as standalone: {new AggregateException(forwardErrors)}",
                isRun: IsLogEnabled);
            return true;
        }

        _serverCts = new CancellationTokenSource();
        CancellationToken serverToken = _serverCts.Token;
        _ = Task.Run(() => RunSafelyAsync(
            ct => RunPipeServerAsync(scope, ct),
            serverToken,
            operationName: nameof(RunPipeServerAsync)));
        return true;
    }

    static async Task RunPipeServerAsync(string pipeName, CancellationToken ct)
    {
        int consecutivePipeFailures = 0;

        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreatePipeServerWithRecovery(pipeName);
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                consecutivePipeFailures = 0;

                string payloadText = await ReadPipePayloadBoundedAsync(server, ct).ConfigureAwait(false);
                WindowHostBridge.ExternalOpenRequest? request = ParseForwardedRequestWithFallback(payloadText);

                if (request is { Paths.Length: > 0 })
                    WindowHostBridge.RaiseExternalOpenRequest(request);
                WindowHostBridge.BringAllToFront?.Invoke();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (IOException brokenPipeEx)
            {
                consecutivePipeFailures++;
                SafeDisconnectAndDisposePipe(ref server);
                LogSafely(
                    $"SingleInstance NamedPipe broken/disconnected ('{pipeName}', consecutive={consecutivePipeFailures}); recreating server pipe immediately: {brokenPipeEx.Message}",
                    isRun: IsLogEnabled);
                if (consecutivePipeFailures > 3)
                {
                    int backoffMs = Math.Min(1000, consecutivePipeFailures * 80);
                    await Task.Delay(backoffMs, ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                consecutivePipeFailures++;
                SafeDisconnectAndDisposePipe(ref server);
                int backoffMs = Math.Min(1500, 150 * consecutivePipeFailures);
                LogSafely(
                    $"SingleInstance pipe server iteration failed ('{pipeName}', consecutive={consecutivePipeFailures}); recreating after {backoffMs}ms: {ex}",
                    isRun: IsLogEnabled);
                await Task.Delay(backoffMs, ct).ConfigureAwait(false);
            }
            finally
            {
                SafeDisconnectAndDisposePipe(ref server);
            }
        }
    }

    static NamedPipeServerStream CreatePipeServerWithRecovery(string pipeName)
    {
        try
        {
            return new NamedPipeServerStream(
                pipeName,
                PipeDirection.In,
                maxNumberOfServerInstances: 4,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);
        }
        catch (IOException ioEx)
        {
            LogSafely(
                $"Primary NamedPipeServerStream creation busy for '{pipeName}'; retrying with MaxAllowedServerInstances: {ioEx.Message}",
                isRun: IsLogEnabled);
            Thread.Sleep(30);
            return new NamedPipeServerStream(
                pipeName,
                PipeDirection.In,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous);
        }
    }

    static async Task<string> ReadPipePayloadBoundedAsync(NamedPipeServerStream server, CancellationToken ct)
    {
        using var readTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        readTimeoutCts.CancelAfter(ServerReadTimeoutMs);
        using var reader = new StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
        return await reader.ReadToEndAsync(readTimeoutCts.Token).WaitAsync(readTimeoutCts.Token).ConfigureAwait(false);
    }

    static WindowHostBridge.ExternalOpenRequest? ParseForwardedRequestWithFallback(string rawPayload)
    {
        if (string.IsNullOrWhiteSpace(rawPayload))
            return null;

        string trimmed = rawPayload.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                PipeCommandEnvelope? env = JsonSerializer.Deserialize<PipeCommandEnvelope>(trimmed, PipeJsonOptions);
                if (env?.Paths is { Length: > 0 })
                {
                    WindowHostBridge.ExternalOpenAction action = env.Action?.Trim().ToLowerInvariant() switch
                    {
                        "play" => WindowHostBridge.ExternalOpenAction.ShellPlay,
                        "enqueue" => WindowHostBridge.ExternalOpenAction.ShellEnqueue,
                        _ => WindowHostBridge.ExternalOpenAction.DefaultOpen
                    };
                    string[] cleanPaths = env.Paths
                        .Where(static p => !string.IsNullOrWhiteSpace(p))
                        .Select(static p => p.Trim().Trim('"'))
                        .ToArray();
                    return cleanPaths.Length > 0 ? new WindowHostBridge.ExternalOpenRequest(action, cleanPaths) : null;
                }
            }
            catch (JsonException jsonEx)
            {
                LogSafely($"SingleInstance IPC envelope JSON parse failed; falling back to raw path parser: {jsonEx.Message}", isRun: IsLogEnabled);
            }
        }

        string[] legacyPaths = ParseForwardedPathsWithFallback(trimmed);
        return legacyPaths.Length > 0
            ? new WindowHostBridge.ExternalOpenRequest(WindowHostBridge.ExternalOpenAction.DefaultOpen, legacyPaths)
            : null;
    }

    static string[] ParseForwardedPathsWithFallback(string rawPayload)
    {
        if (string.IsNullOrWhiteSpace(rawPayload))
            return [];

        try
        {
            return JsonSerializer.Deserialize<string[]>(rawPayload) ?? [];
        }
        catch (JsonException jsonEx)
        {
            LogSafely($"SingleInstance IPC JSON parse failed; attempting newline-delimited raw path recovery: {jsonEx.Message}", isRun: IsLogEnabled);
            return rawPayload
                .Split(['\r', '\n', '\0'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(static s => s.Trim('"'))
                .Where(static s => s.Length >= 3 && (File.Exists(s) || Directory.Exists(s)))
                .ToArray();
        }
    }

    static void SafeDisconnectAndDisposePipe(ref NamedPipeServerStream? server)
    {
        var instance = server;
        server = null;
        if (instance is null) return;
        try
        {
            if (instance.IsConnected)
                instance.Disconnect();
        }
        catch { }
        try
        {
            instance.Dispose();
        }
        catch (ObjectDisposedException) { }
        catch (Exception ex)
        {
            LogSafely($"SingleInstance pipe server dispose warning: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    public static void Shutdown()
    {
        var cts = Interlocked.Exchange(ref _serverCts, null);
        if (cts is not null)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { LogSafely($"SingleInstance cancel failed: {ex.Message}", isRun: IsLogEnabled); }
            try { cts.Dispose(); }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { LogSafely($"SingleInstance CTS dispose failed: {ex.Message}", isRun: IsLogEnabled); }
        }

        var mutex = Interlocked.Exchange(ref _mutex, null);
        bool owned = _ownsMutex;
        _ownsMutex = false;
        if (mutex is not null)
        {
            if (owned)
            {
                try { mutex.ReleaseMutex(); }
                catch (ApplicationException) { /* Created on another thread; Dispose still releases OS handle cleanly. */ }
                catch (Exception ex) { Log($"SingleInstance mutex release failed: {ex.Message}", isRun: IsLogEnabled); }
            }
            try { mutex.Dispose(); }
            catch (Exception ex) { Log($"SingleInstance mutex dispose failed: {ex.Message}", isRun: IsLogEnabled); }
        }
    }
}
