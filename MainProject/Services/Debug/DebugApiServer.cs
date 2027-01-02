using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Events;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Audio.Capabilities;
using MyCoolPlayer.MainProject.Services.Culture;
using MyCoolPlayer.MainProject.Services.Identity;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using MyCoolPlayer.MainProject.Services.Video;

namespace MyCoolPlayer.MainProject.Services.Debug;

/// <summary>
/// Local-only in-app Debug &amp; Automation HTTP API (127.0.0.1:47821).
/// Starts ONLY when --debug-api or MCP_DEBUG_API=1 is supplied.
/// Controls and inspects every independent OS panel window (player, playlists, tracks, tracker, eq, settings)
/// without ever touching or blocking the user's real OS keyboard, mouse, or desktop.
/// </summary>
public static class DebugApiServer
{
    const bool IsLogEnabled = true;
    const int DefaultPort = 47821;
    const double SlowRequestWarningThresholdMs = 250.0;

    static readonly object LifecycleLock = new();
    static HttpListener? _listener;
    static CancellationTokenSource? _cts;

    /// <summary>Starts the loopback HTTP debug listener if enabled via build flag, environment variable, or CLI argument.</summary>
    /// <param name="args">Optional explicit command-line arguments to inspect in addition to process arguments.</param>
    public static void StartIfEnabled(string[]? args = null)
    {
        bool byTestBuild = AppConstants.TestBuild;
        bool byEnvVar = string.Equals(Environment.GetEnvironmentVariable("MCP_DEBUG_API"), "1", StringComparison.Ordinal);
        bool byPassedArgs = args?.Any(static a => a.Equals("--debug-api", StringComparison.OrdinalIgnoreCase)) ?? false;
        bool byProcessArgs = Environment.GetCommandLineArgs().Any(static a => a.Equals("--debug-api", StringComparison.OrdinalIgnoreCase));
        bool enabled = byTestBuild || byEnvVar || byPassedArgs || byProcessArgs;

        if (!enabled)
            return;

        string trigger = byTestBuild ? "TestBuild"
            : byEnvVar ? "MCP_DEBUG_API=1"
            : byPassedArgs ? "explicitArgs(--debug-api)"
            : "processArgs(--debug-api)";

        int port = DefaultPort;
        string? envPort = Environment.GetEnvironmentVariable("MCP_DEBUG_PORT");
        if (!string.IsNullOrWhiteSpace(envPort))
        {
            if (int.TryParse(envPort, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) && parsed is > 1024 and <= 65535)
            {
                port = parsed;
            }
            else
            {
                Log($"Invalid MCP_DEBUG_PORT='{envPort}'; falling back to default port {DefaultPort}.", LogLevel.Warning, isRun: IsLogEnabled);
            }
        }

        lock (LifecycleLock)
        {
            if (_listener is not null)
            {
                Log($"DebugApiServer.StartIfEnabled skipped; listener already active; trigger={trigger}", isRun: IsLogEnabled);
                return;
            }

            Stopwatch stopwatch = Stopwatch.StartNew();
            HttpListener? listener = null;
            try
            {
                Log($"DebugApiServer.StartIfEnabled starting; trigger={trigger}; port={port}", isRun: IsLogEnabled);
                listener = new HttpListener();
                listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                listener.Start();
                _listener = listener;
                _cts = new CancellationTokenSource();
                _ = Task.Run(() => ListenLoopAsync(listener, _cts.Token));
                Log($"In-App Debug API listening on http://127.0.0.1:{port}/; trigger={trigger}", isRun: IsLogEnabled);
            }
            catch (Exception ex)
            {
                try
                {
                    listener?.Close();
                }
                catch (Exception closeEx)
                {
                    Log($"Debug API listener cleanup after failed start threw; port={port}; error={closeEx}", LogLevel.Warning, isRun: IsLogEnabled);
                }

                _listener = null;
                Log($"Debug API failed to start; port={port}; trigger={trigger}; error={ex}", LogLevel.Error, isRun: IsLogEnabled);
            }
            finally
            {
                stopwatch.Stop();
                Log($"DebugApiServer.StartIfEnabled finished; active={_listener is not null}; port={port}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
            }
        }
    }

    /// <summary>Stops the loopback HTTP debug listener and releases its cancellation token source.</summary>
    public static void Stop()
    {
        HttpListener? listener;
        CancellationTokenSource? cts;
        lock (LifecycleLock)
        {
            listener = _listener;
            cts = _cts;
            _listener = null;
            _cts = null;
        }

        if (listener is null && cts is null)
            return;

        Stopwatch stopwatch = Stopwatch.StartNew();
        try
        {
            Log("DebugApiServer.Stop starting", isRun: IsLogEnabled);
            try { cts?.Cancel(); }
            catch (Exception ex) { Log($"Debug API token cancellation threw during shutdown; error={ex}", LogLevel.Warning, isRun: IsLogEnabled); }

            try { listener?.Stop(); }
            catch (Exception ex) { Log($"Debug API listener Stop threw during shutdown; error={ex}", LogLevel.Warning, isRun: IsLogEnabled); }

            try { listener?.Close(); }
            catch (Exception ex) { Log($"Debug API listener Close threw during shutdown; error={ex}", LogLevel.Warning, isRun: IsLogEnabled); }

            try { cts?.Dispose(); }
            catch (Exception ex) { Log($"Debug API token disposal threw during shutdown; error={ex}", LogLevel.Warning, isRun: IsLogEnabled); }
        }
        finally
        {
            stopwatch.Stop();
            Log($"DebugApiServer.Stop finished; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    static async Task ListenLoopAsync(HttpListener listener, CancellationToken ct)
    {
        Log("DebugApiServer accept loop started", isRun: IsLogEnabled);
        try
        {
            while (!ct.IsCancellationRequested && listener.IsListening)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ct.IsCancellationRequested || !listener.IsListening || ex is ObjectDisposedException or HttpListenerException { ErrorCode: 995 })
                {
                    Log("DebugApiServer accept loop exiting cleanly after listener stop", isRun: IsLogEnabled);
                    break;
                }
                catch (Exception ex)
                {
                    Log($"DebugApiServer accept loop terminated on unexpected listener error; error={ex}", LogLevel.Error, isRun: IsLogEnabled);
                    break;
                }

                _ = Task.Run(() => HandleRequestAsync(ctx), CancellationToken.None);
            }
        }
        finally
        {
            Log("DebugApiServer accept loop stopped", isRun: IsLogEnabled);
        }
    }

    static async Task HandleRequestAsync(HttpListenerContext ctx)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        string requestId = Guid.NewGuid().ToString("N")[..8];
        string method = ctx.Request.HttpMethod;
        string path = (ctx.Request.Url?.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
        string normalizedEndpoint = path.Length == 0 ? "/health" : path;
        string panel = ctx.Request.QueryString["panel"] ?? LayoutService.PanelPlayer;
        int statusCode = 0;
        int responseBytes = 0;
        bool isUnknownEndpoint = false;

        try
        {
            Log($"Debug API request started; id={requestId}; method={method}; endpoint={normalizedEndpoint}; panel={panel}; queryCount={ctx.Request.QueryString.Count}; hasBody={ctx.Request.HasEntityBody}", isRun: IsLogEnabled);

            if (ctx.Request.QueryString.Count > 0)
            {
                string[] queryParameters = ctx.Request.QueryString.AllKeys
                    .Where(static key => !string.IsNullOrEmpty(key))
                    .Select(key => $"requestId={requestId}; queryParam={key}={ctx.Request.QueryString[key]}\n")
                    .ToArray();
                if (queryParameters.Length > 0)
                    Log(queryParameters, isRun: IsLogEnabled);
            }

            string body = string.Empty;
            if (ctx.Request.HasEntityBody)
            {
                using var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                body = await sr.ReadToEndAsync().ConfigureAwait(false);
            }

            object result = path switch
            {
                "" or "/health" => BuildHealth(),
                "/api/progress" => BuildFastProgress(),
                "/windows" => new { ok = true, windows = WindowHostBridge.GetOpenWindowsInfo?.Invoke() ?? [] },
                "/api/culture" => BuildCultureSummary(),
                "/api/chiplab" => BuildChipLabSummary(),
                "/api/hardware-option" => HandleHardwareOption(ctx.Request.QueryString, body),
                "/api/hardware-preset" => HandleHardwarePreset(ctx.Request.QueryString, body),
                "/api/chip-channel" => HandleChipChannel(ctx.Request.QueryString, body),
                "/api/loop-policy" => HandleLoopPolicy(ctx.Request.QueryString, body),
                "/api/panel/open" or "/panel/open" => HandlePanelOpen(ctx.Request.QueryString, body),
                "/load-paths" => HandleLoadPaths(body),
                "/external-open" => await HandleExternalOpenAsync(body).ConfigureAwait(false),
                "/play" => await HandlePlayAsync(body).ConfigureAwait(false),
                "/stop" => HandleStop(),
                "/mute" => HandleMute(body),
                "/key" => HandleKey(body),
                "/click" => await HandleClickAsync(panel, body).ConfigureAwait(false),
                "/mouse-click" => await HandleMouseClickAsync(body).ConfigureAwait(false),
                "/mouse-drag" => await HandleMouseDragAsync(body).ConfigureAwait(false),
                "/eval" => await HandleEvalAsync(panel, body).ConfigureAwait(false),
                "/panel/toggle" => HandlePanelToggle(body),
                "/panel/arrange" => HandleArrange(),
                "/panel/move-delta" => HandleMoveDelta(body),
                "/drag/simulate" => await HandleDragSimulateAsync(body).ConfigureAwait(false),
                "/button/clone" => HandleButtonClone(body),
                "/curation/uncategorized" => await HandleUncategorizedScanAsync(body).ConfigureAwait(false),
                "/curation/stamp-all" => await HandleBatchStampAsync().ConfigureAwait(false),
                "/curation/enrich" => await HandleEnrichMetadataAsync().ConfigureAwait(false),
                "/curation/backup-zip" => HandleBackupZip(),
                "/bulk/cancel" => HandleBulkCancel(),
                "/language" => HandleLanguage(ctx.Request.QueryString, body),
                "/export/wav" => await HandleExportWavAsync(body).ConfigureAwait(false),
                "/audio/analyze-loudness" => await HandleAnalyzeLoudnessAsync(body).ConfigureAwait(false),
                "/tray" => await HandleTrayAsync(body).ConfigureAwait(false),
                "/screenshot" => await HandleScreenshotAsync(panel, ctx.Request.QueryString["out"]).ConfigureAwait(false),
                _ => HandleUnknownEndpoint(path, out isUnknownEndpoint)
            };

            byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(result));
            statusCode = 200;
            responseBytes = bytes.Length;
            ctx.Response.StatusCode = statusCode;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            statusCode = 500;
            Log($"Debug API request failed; id={requestId}; method={method}; endpoint={normalizedEndpoint}; panel={panel}; error={ex}", LogLevel.Error, isRun: IsLogEnabled);
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { error = ex.Message, type = ex.GetType().Name }));
                responseBytes = bytes.Length;
                ctx.Response.StatusCode = statusCode;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
            }
            catch (Exception writeEx)
            {
                Log($"Debug API error response write failed; id={requestId}; endpoint={normalizedEndpoint}; error={writeEx}", LogLevel.Error, isRun: IsLogEnabled);
            }
        }
        finally
        {
            try
            {
                ctx.Response.OutputStream.Close();
            }
            catch (Exception closeEx)
            {
                Log($"Debug API response stream close failed; id={requestId}; endpoint={normalizedEndpoint}; error={closeEx}", LogLevel.Warning, isRun: IsLogEnabled);
            }

            stopwatch.Stop();
            double elapsedMs = stopwatch.Elapsed.TotalMilliseconds;
            if (elapsedMs >= SlowRequestWarningThresholdMs)
            {
                Log($"Debug API slow request warning; id={requestId}; method={method}; endpoint={normalizedEndpoint}; status={statusCode}; responseBytes={responseBytes}; elapsedMs={elapsedMs:F3}; thresholdMs={SlowRequestWarningThresholdMs:F0}", LogLevel.Warning, isRun: IsLogEnabled);
            }

            Log($"Debug API request finished; id={requestId}; method={method}; endpoint={normalizedEndpoint}; status={statusCode}; unknownEndpoint={isUnknownEndpoint}; responseBytes={responseBytes}; elapsedMs={elapsedMs:F3}", isRun: IsLogEnabled);
        }
    }

    static object HandleUnknownEndpoint(string path, out bool isUnknownEndpoint)
    {
        isUnknownEndpoint = true;
        Log($"Debug API received unknown endpoint '{path}'", LogLevel.Warning, isRun: IsLogEnabled);
        return new { error = $"Unknown endpoint: {path}" };
    }

    static object BuildFastProgress() => new
    {
        ok = true,
        totalTracks = PlaylistService.TotalTrackCount,
        isStageVisible = WindowHostBridge.IsStageVisible?.Invoke() ?? true,
        ingestProgress = PlaylistService.CurrentIngestProgress,
        bulkProgress = PlaylistService.CurrentBulkProgress
    };

    static object BuildHealth()
    {
        var frame = AudioEngine.Spectrum.CaptureFrame(1.6f, AudioEngine.IsPlaying);
        var fontInfo = SystemFontService.GetFamilyInfo(Settings.UiFontFamily.Value);
        var openWindows = WindowHostBridge.GetOpenWindowsInfo?.Invoke() ?? [];
        var loopConfig = AudioEngine.BuildLoopPolicyFromSettings();
        var loopState = AudioEngine.GetLoopPolicyState();
        var cultureMeta = AudioEngine.GetRichCultureMetadata();
        var curTrack = AudioEngine.CurrentTrack;
        var encEntry = !string.IsNullOrWhiteSpace(cultureMeta?.FormatKey)
            ? FormatCultureCatalog.GetByFormatKey(cultureMeta.FormatKey)
                ?? (curTrack is not null ? FormatCultureCatalog.GetByExtension(curTrack.Extension) : null)
            : (curTrack is not null ? FormatCultureCatalog.GetByExtension(curTrack.Extension) : null);
        var hwOptions = AudioEngine.GetHardwareOptions();
        var chipChannels = AudioEngine.GetChipChannels();
        var telemetry = AudioEngine.GetMathWaveTelemetry();
        return new
        {
            ok = true,
            theme = ThemeManager.Current.Name,
            language = LocManager.Current,
            uiFontFamily = Settings.UiFontFamily.Value,
            uiFontSizePx = Settings.UiFontSizePx.Value,
            uiFontWeightOffset = Settings.UiFontWeightOffset.Value,
            uiFontWeightBadge = fontInfo.WeightBadge,
            uiFontIsVariable = fontInfo.IsVariable,
            uiFontFeaturedCount = SystemFontService.GetFeaturedFonts().Count,
            uiFontSystemCount = SystemFontService.GetOtherSystemFonts().Count,
            isPlaying = AudioEngine.IsPlaying,
            isLoading = AudioEngine.IsLoading,
            decoder = AudioEngine.ActiveDecoderName,
            loadMs = AudioEngine.LastLoadElapsedMs,
            positionSec = AudioEngine.Position.TotalSeconds,
            durationSec = AudioEngine.Duration.TotalSeconds,
            volume = AudioEngine.Volume,
            isMuted = AudioEngine.IsMuted,
            isDimmed = AudioEngine.IsDimmed,
            playbackSpeed = AudioEngine.PlaybackSpeed,
            sleepTimerSec = AudioEngine.SleepTimerRemaining?.TotalSeconds,
            sleepFadeGain = AudioEngine.ActiveSleepFadeGain,
            stopAfterTrack = AudioEngine.StopAfterCurrentTrack,
            historyCount = AudioEngine.History.Count,
            upNextCount = AudioEngine.UpNextQueue.Count,
            currentBookmarks = AudioEngine.CurrentTrack?.Bookmarks.Count ?? 0,
            isShadeMode = WindowHostBridge.IsPlayerShadeMode,
            subsongCount = AudioEngine.SubsongCount,
            currentSubsong = AudioEngine.CurrentSubsong,
            savedPresets = LayoutService.Config.SavedPresets.Select(static p => p.Name).ToArray(),
            softLimiter = Settings.SoftLimiterEnabled.Value,
            autoNormalize = Settings.AutoNormalizeLoudness.Value,
            skipSilence = Settings.SkipSilenceEnabled.Value,
            normalizeGain = AudioEngine.ActiveNormalizeGain,
            loopASec = AudioEngine.LoopA?.TotalSeconds,
            loopBSec = AudioEngine.LoopB?.TotalSeconds,
            loopPolicy = new
            {
                mode = (int)loopConfig.Mode,
                modeName = loopConfig.Mode.ToString(),
                targetLoops = loopConfig.TargetLoops,
                maxMinutes = loopConfig.MaxDurationSeconds / 60,
                fadeSeconds = loopConfig.FadeOutSeconds,
                preferEmbeddedFade = loopConfig.PreferEmbeddedFade,
                statusBadge = loopState?.LoopStatusBadge
            },
            naturallyLoops = loopState?.NaturallyLoops ?? false,
            completedLoops = loopState?.CompletedLoops ?? 0,
            isFadingOut = loopState?.IsFadingOut ?? false,
            hasCultureMetadata = cultureMeta is not null,
            hasEncyclopediaEntry = encEntry is not null,
            hardwareOptionCount = hwOptions.Count,
            chipChannelCount = chipChannels.Count,
            supportsPerChannelScope = AudioEngine.SupportsPerChannelScope,
            hasMathTelemetry = telemetry is not null,
            telemetryBlockCount = telemetry?.VisualBlocks.Count ?? 0,
            openPanels = openWindows.Select(static w => w.PanelId).ToArray(),
            globalMediaKeys = Settings.EnableGlobalMediaKeys.Value,
            pcmRms = AudioEngine.LastPcmRms,
            pcmPeak = AudioEngine.LastPcmPeak,
            badSamples = AudioEngine.BadSampleCount,
            lastError = AudioEngine.LastError,
            currentTrack = AudioEngine.CurrentTrack?.FileName,
            currentTrackGainDb = AudioEngine.CurrentTrack?.GainDb ?? 0f,
            currentGuid = AudioEngine.CurrentTrack?.TrackGuid,
            indexedGuids = TrackIdentityService.IndexedCount,
            vizMaxBand = frame.Bands.Length > 0 ? frame.Bands.Max() : 0f,
            eqEnabled = AudioEngine.Equalizer.Enabled,
            eqBypassed = AudioEngine.Equalizer.Bypassed,
            eqPreset = AudioEngine.Equalizer.ActivePreset,
            customEqPresets = AudioEngine.Equalizer.CustomPresets.Select(static p => p.Name).ToArray(),
            eqPreampDb = AudioEngine.Equalizer.PreampDb,
            stereoBalance = AudioEngine.Equalizer.Balance,
            stereoWidth = AudioEngine.Equalizer.StereoWidth,
            crossfadeSec = AudioEngine.CrossfadeSeconds,
            outputDeviceId = AudioEngine.SelectedOutputDeviceId,
            outputDeviceCount = AudioEngine.GetOutputDevices().Count,
            vizPeakHold = Settings.VisualizerPeakHold.Value,
            vizFps = Settings.VisualizerFps.Value,
            vizOverlayVisible = Settings.VisualizerOverlayVisible.Value,
            vizSlotCount = LayoutService.GetVisualizerSlots().Count,
            vizSlots = LayoutService.GetVisualizerSlots(),
            stageSingleClickAction = Settings.StageSingleClickAction.Value,
            stageDoubleClickAction = Settings.StageDoubleClickAction.Value,
            volumeExact = AudioEngine.Volume,
            volumeWheelStep = AudioEngine.VolumeWheelStep,
            playbackSpeedStep = AudioEngine.PlaybackSpeedStep,
            preservePitchOnSpeed = AudioEngine.PreservePitchOnSpeed,
            pitchSemitones = AudioEngine.PitchSemitones,
            hiddenBuiltInSlots = Settings.HiddenBuiltInSlotsJson.Value,
            minimumClickableAlpha = Settings.MinimumClickableAlpha.Value,
            isStageVisible = WindowHostBridge.IsStageVisible?.Invoke() ?? true,
            isHiddenToTray = WindowHostBridge.IsHiddenToTray?.Invoke() ?? false,
            trayIconActive = WindowHostBridge.IsTrayIconActive?.Invoke() ?? false,
            smtcActive = WindowHostBridge.IsSmtcActive?.Invoke() ?? false,
            showRemainingTime = Settings.ShowRemainingTime.Value,
            sidecarKind = AudioEngine.ActiveSidecar?.Kind,
            sidecarActiveLine = AudioEngine.ActiveSidecar?.GetActiveLine(AudioEngine.Position),
            waveformBins = AudioEngine.ActiveWaveformBins?.Length ?? 0,
            trackerOrder = AudioEngine.GetTrackerSnapshot()?.CurrentOrder,
            trackerTempo = AudioEngine.GetTrackerSnapshot()?.TempoFactor,
            trackerPitch = AudioEngine.GetTrackerSnapshot()?.PitchFactor,
            customizeMode = LayoutService.CustomizeMode,
            ingestProgress = PlaylistService.CurrentIngestProgress,
            bulkProgress = PlaylistService.CurrentBulkProgress,
            windows = openWindows,
            activePlaylist = PlaylistService.ActivePlaylist?.Name,
            isUpNextActive = PlaylistService.IsUpNextActive,
            upNextTrackCount = PlaylistService.UpNextPlaylist.TrackCount,
            enhancerEnabled = AudioEngine.Enhancer.Enabled,
            enhancerPreset = AudioEngine.Enhancer.ActivePreset,
            hasActiveVideo = LocalVideoStreamServer.ActiveProbe?.HasRealVideoStream ?? false,
            videoSummary = LocalVideoStreamServer.ActiveProbe?.ColorSpaceSummary,
            customButtonCount = CustomButtonCatalog.GetCustomButtons().Count,
            activeDialog = DialogWindowState.ActiveDialog.ToString(),
            playlists = PlaylistService.Playlists.Select(static p => new { p.Id, p.Name, p.HotkeySlot, count = p.TrackCount, missing = p.MissingCount }),
            zones = LayoutService.Config.Zones.ToDictionary(static kv => kv.Key, static kv => kv.Value.Select(static b => new { b.InstanceId, b.ActionId }))
        };
    }

    static object BuildCultureSummary()
    {
        TrackItem? cur = AudioEngine.CurrentTrack;
        RichCultureSnapshot? live = AudioEngine.GetRichCultureMetadata();
        TrackerRichSnapshot? richTracker = AudioEngine.GetRichTrackerSnapshot();
        CulturePanelViewModel? vm = FormatCultureCatalog.BuildCultureViewModel(
            cur,
            live,
            AudioEngine.ActiveComment,
            AudioEngine.Duration,
            richTracker);
        var loopConfig = AudioEngine.BuildLoopPolicyFromSettings();
        var loopState = AudioEngine.GetLoopPolicyState();

        return new
        {
            ok = true,
            language = LocManager.Current,
            trackTitle = vm?.TrackTitle,
            formatKey = vm?.FormatKey,
            encyclopedia = vm?.Encyclopedia is { } enc
                ? new
                {
                    enc.FormatKey,
                    enc.DisplayName,
                    enc.EraYear,
                    enc.Creator,
                    enc.TargetHardware,
                    enc.CategoryKey,
                    enc.Summary,
                    festivalStoryCount = enc.FestivalStories.Count,
                    quirkCount = enc.TechnicalQuirks.Count,
                    listenForCount = enc.WhatToListenFor.Count
                }
                : null,
            liveMetadata = live is not null
                ? new
                {
                    live.FormatKey,
                    live.Title,
                    live.Artist,
                    live.OriginalFileBytes,
                    live.DecodedPcmBytesPerSecond,
                    fieldCount = live.Fields.Count,
                    sectionCount = live.Sections.Count,
                    subsongCount = live.Subsongs.Count,
                    markerCount = live.SectionMarkers.Count,
                    warningCount = live.Warnings.Count,
                    lyricCount = live.SyncedLyrics.Count,
                    fields = live.Fields,
                    sections = live.Sections.Select(static s => new { s.Title, kind = s.Kind.ToString(), lineCount = s.Lines.Count, itemCount = s.Items.Count }),
                    warnings = live.Warnings
                }
                : null,
            compressionMiracle = vm?.Compression,
            demosceneNotepad = vm?.Notepad is { } pad
                ? new
                {
                    pad.SourceLabel,
                    pad.HasAsciiArt,
                    lineCount = pad.Lines.Count,
                    previewLines = pad.Lines.Take(12).ToArray()
                }
                : null,
            sidecarNfo = !string.IsNullOrWhiteSpace(vm?.SidecarNfoText)
                ? new
                {
                    name = vm.SidecarNfoName,
                    length = vm.SidecarNfoText.Length
                }
                : null,
            loopPolicy = loopConfig,
            loopState
        };
    }

    static object BuildChipLabSummary()
    {
        IReadOnlyList<HardwareOptionSpec> options = AudioEngine.GetHardwareOptions();
        IReadOnlyList<HardwarePresetSpec> presets = AudioEngine.GetHardwarePresets();
        IReadOnlyList<ChipChannelInfo> channels = AudioEngine.GetChipChannels();
        MathWaveTelemetrySnapshot? telemetry = AudioEngine.GetMathWaveTelemetry();

        return new
        {
            ok = true,
            decoder = AudioEngine.ActiveDecoderName,
            activeVoiceCount = AudioEngine.ActiveChipVoiceCount,
            supportsPerChannelScope = AudioEngine.SupportsPerChannelScope,
            scopeSampleRate = AudioEngine.ScopeSampleRate,
            hardwarePresets = presets.Select(static p => new
            {
                p.Id,
                p.Label,
                p.Description,
                values = p.Values
            }),
            hardwareOptions = options.Select(static o => new
            {
                o.Id,
                o.Label,
                o.Group,
                kind = o.Kind.ToString(),
                o.CurrentValue,
                o.Unit,
                o.Min,
                o.Max,
                o.Step,
                o.RequiresRestart,
                o.PersistPreference,
                choiceCount = o.Choices.Count
            }),
            chipChannels = channels.Select(static c => new
            {
                c.Index,
                c.Name,
                c.Group,
                c.HardwareBadge,
                c.Muted,
                c.Soloed,
                c.VuLeft,
                c.VuRight,
                c.ActiveNoteText,
                c.FrequencyHz
            }),
            telemetry = telemetry is not null
                ? new
                {
                    telemetry.EngineLabel,
                    subtitle = telemetry.Table.Subtitle,
                    columns = telemetry.Table.Columns,
                    rowCount = telemetry.Table.Rows.Count,
                    visualBlockCount = telemetry.VisualBlocks.Count,
                    visualBlockTypes = telemetry.VisualBlocks.Select(static b => b.GetType().Name).ToArray(),
                    visualBlockCaptions = telemetry.VisualBlocks.Select(static b => b.Caption).ToArray()
                }
                : null
        };
    }

    static object HandleHardwarePreset(NameValueCollection query, string body)
    {
        string? id = query["id"];
        if (string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(body))
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("id", out var idEl)) id = idEl.GetString();
        }

        if (string.IsNullOrWhiteSpace(id))
            return new { ok = false, error = "Missing preset id" };

        bool applied = AudioEngine.ApplyHardwarePreset(id);
        Log($"Debug API hardware preset requested; id={id}; decoder={AudioEngine.ActiveDecoderName}; applied={applied}", isRun: IsLogEnabled);
        return new
        {
            ok = applied,
            id,
            hardwarePresets = AudioEngine.GetHardwarePresets().Select(static p => new { p.Id, p.Label }),
            hardwareOptions = AudioEngine.GetHardwareOptions().Select(static o => new { o.Id, o.CurrentValue, o.PersistPreference })
        };
    }

    static object HandleHardwareOption(NameValueCollection query, string body)
    {
        string? id = query["id"];
        string? value = query["value"];
        if ((string.IsNullOrWhiteSpace(id) || value is null) && !string.IsNullOrWhiteSpace(body))
        {
            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            if (string.IsNullOrWhiteSpace(id) && r.TryGetProperty("id", out var idEl)) id = idEl.GetString();
            if (value is null && r.TryGetProperty("value", out var valEl)) value = valEl.ValueKind == JsonValueKind.String ? valEl.GetString() : valEl.GetRawText();
        }

        if (string.IsNullOrWhiteSpace(id))
            return new { ok = false, error = "Missing option id" };

        string resolvedValue = value ?? string.Empty;
        bool applied = AudioEngine.ApplyHardwareOption(id, resolvedValue);
        Log($"Debug API hardware option requested; id={id}; value={resolvedValue}; decoder={AudioEngine.ActiveDecoderName}; applied={applied}", isRun: IsLogEnabled);
        return new
        {
            ok = applied,
            id,
            value = resolvedValue,
            hardwareOptions = AudioEngine.GetHardwareOptions().Select(static o => new { o.Id, o.CurrentValue })
        };
    }

    static object HandleChipChannel(NameValueCollection query, string body)
    {
        string? action = query["action"];
        string? indexRaw = query["index"];
        if ((string.IsNullOrWhiteSpace(action) || string.IsNullOrWhiteSpace(indexRaw)) && !string.IsNullOrWhiteSpace(body))
        {
            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            if (string.IsNullOrWhiteSpace(action) && r.TryGetProperty("action", out var actEl)) action = actEl.GetString();
            if (string.IsNullOrWhiteSpace(indexRaw) && r.TryGetProperty("index", out var idxEl)) indexRaw = idxEl.GetRawText();
        }

        string normalizedAction = (action ?? string.Empty).Trim().ToLowerInvariant();
        bool hasIndex = int.TryParse(indexRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index);

        bool ok = true;
        switch (normalizedAction)
        {
            case "mute":
                if (!hasIndex || index < 0)
                    return new { ok = false, error = "Missing or invalid channel index", action = normalizedAction };
                AudioEngine.SetChipChannelMute(index, true);
                break;
            case "unmute":
                if (!hasIndex || index < 0)
                    return new { ok = false, error = "Missing or invalid channel index", action = normalizedAction };
                AudioEngine.SetChipChannelMute(index, false);
                break;
            case "solo":
                if (!hasIndex || index < 0)
                    return new { ok = false, error = "Missing or invalid channel index", action = normalizedAction };
                AudioEngine.ToggleChipChannelSolo(index);
                break;
            case "invert":
                AudioEngine.InvertChipChannelMute();
                break;
            case "reset":
                AudioEngine.ResetChipChannelMutes();
                break;
            default:
                ok = false;
                break;
        }

        Log($"Debug API chip channel action executed; action={normalizedAction}; index={(hasIndex ? index : -1)}; ok={ok}", isRun: IsLogEnabled);
        return new
        {
            ok,
            action = normalizedAction,
            index = hasIndex ? index : (int?)null,
            channels = AudioEngine.GetChipChannels().Select(static c => new { c.Index, c.Name, c.Muted, c.Soloed })
        };
    }

    static object HandleLoopPolicy(NameValueCollection query, string body)
    {
        string? modeRaw = query["mode"];
        string? loopsRaw = query["loops"];
        string? minutesRaw = query["minutes"];
        string? fadeRaw = query["fade"];
        string? embeddedRaw = query["preferEmbedded"];

        if (!string.IsNullOrWhiteSpace(body))
        {
            using var doc = JsonDocument.Parse(body);
            var r = doc.RootElement;
            if (string.IsNullOrWhiteSpace(modeRaw) && r.TryGetProperty("mode", out var mEl)) modeRaw = mEl.ValueKind == JsonValueKind.String ? mEl.GetString() : mEl.GetRawText();
            if (string.IsNullOrWhiteSpace(loopsRaw) && r.TryGetProperty("loops", out var lEl)) loopsRaw = lEl.GetRawText();
            if (string.IsNullOrWhiteSpace(minutesRaw) && r.TryGetProperty("minutes", out var minEl)) minutesRaw = minEl.GetRawText();
            if (string.IsNullOrWhiteSpace(fadeRaw) && r.TryGetProperty("fade", out var fEl)) fadeRaw = fEl.GetRawText();
            if (string.IsNullOrWhiteSpace(embeddedRaw) && r.TryGetProperty("preferEmbedded", out var eEl)) embeddedRaw = eEl.GetRawText();
        }

        bool updated = false;
        if (int.TryParse(modeRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int modeVal))
        {
            Settings.LoopPolicyMode.Value = Math.Clamp(modeVal, 0, 2);
            updated = true;
        }
        if (int.TryParse(loopsRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int loopsVal))
        {
            Settings.LoopTargetCount.Value = Math.Clamp(loopsVal, 1, 16);
            updated = true;
        }
        if (int.TryParse(minutesRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minVal))
        {
            Settings.LoopMaxMinutes.Value = Math.Clamp(minVal, 1, 30);
            updated = true;
        }
        if (int.TryParse(fadeRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fadeVal))
        {
            Settings.LoopFadeSeconds.Value = Math.Clamp(fadeVal, 1, 15);
            updated = true;
        }
        if (bool.TryParse(embeddedRaw, out bool embVal))
        {
            Settings.LoopPreferEmbeddedFade.Value = embVal;
            updated = true;
        }

        if (updated)
        {
            ApplicationServices.SaveSettings();
            AudioEngine.UpdateLoopPolicyFromSettings();
            MainEvents.Trigger("OnAppStateSynced");
        }

        var appliedConfig = AudioEngine.BuildLoopPolicyFromSettings();
        Log($"Debug API loop policy handled; updated={updated}; mode={appliedConfig.Mode}; targetLoops={appliedConfig.TargetLoops}; maxDurationSec={appliedConfig.MaxDurationSeconds}; fadeSec={appliedConfig.FadeOutSeconds}; preferEmbedded={appliedConfig.PreferEmbeddedFade}", isRun: IsLogEnabled);
        return new
        {
            ok = true,
            updated,
            config = appliedConfig,
            state = AudioEngine.GetLoopPolicyState()
        };
    }

    static object HandlePanelOpen(NameValueCollection query, string body)
    {
        string? id = query["id"] ?? query["panel"];
        if (string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(body))
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("id", out var idEl)) id = idEl.GetString();
        }

        if (string.IsNullOrWhiteSpace(id))
            return new { ok = false, error = "Missing panel id" };

        WindowHostBridge.OpenPanelWindow?.Invoke(id);
        bool isOpen = WindowHostBridge.IsPanelWindowOpen?.Invoke(id) ?? false;
        Log($"Debug API panel open requested; panelId={id}; isOpen={isOpen}", isRun: IsLogEnabled);
        return new
        {
            ok = true,
            id,
            isOpen
        };
    }

    static object HandleLoadPaths(string body)
    {
        using var doc = JsonDocument.Parse(body);
        string[] paths = doc.RootElement.GetProperty("paths").EnumerateArray().Select(static e => e.GetString() ?? "").Where(static s => s.Length > 0).ToArray();
        Log($"Debug API load-paths submitting {paths.Length} path(s)", isRun: IsLogEnabled);
        WindowHostBridge.RaiseNativeFilesDropped(paths);
        return new { ok = true, submitted = paths.Length };
    }

    static async Task<object> HandleExternalOpenAsync(string body)
    {
        using var doc = JsonDocument.Parse(body);
        string[] paths = doc.RootElement.GetProperty("paths").EnumerateArray().Select(static e => e.GetString() ?? "").Where(static s => s.Length > 0).ToArray();
        Log($"Debug API external-open submitting {paths.Length} path(s)", isRun: IsLogEnabled);
        int added = await PlaylistService.OpenExternalPathsInEphemeralUpNextAsync(paths).ConfigureAwait(false);
        return new
        {
            ok = true,
            submitted = paths.Length,
            added,
            isUpNextActive = PlaylistService.IsUpNextActive,
            upNextTrackCount = PlaylistService.UpNextPlaylist.TrackCount,
            activePlaylist = PlaylistService.ActivePlaylist?.Name
        };
    }

    static async Task<object> HandlePlayAsync(string body)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        string targetDescription = "unknown";
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("path", out var pathEl) && pathEl.GetString() is { Length: > 0 } filePath)
            {
                targetDescription = filePath;
                var item = TrackItem.FromFilePath(filePath);
                await AudioEngine.PlayTrackAsync(item).ConfigureAwait(false);
                return new { ok = AudioEngine.IsPlaying, decoder = AudioEngine.ActiveDecoderName, loadMs = AudioEngine.LastLoadElapsedMs, error = AudioEngine.LastError };
            }

            int idx = doc.RootElement.TryGetProperty("index", out var iEl) ? iEl.GetInt32() : 0;
            var pl = PlaylistService.ActivePlaylist ?? PlaylistService.Playlists.FirstOrDefault();
            var tracks = pl?.GetTracksSnapshot() ?? [];
            if (pl is null || idx < 0 || idx >= tracks.Length)
                return new { ok = false, error = "Invalid track index" };

            targetDescription = $"{pl.Name}[{idx}]={tracks[idx].FileName}";
            await AudioEngine.PlayFromListAsync(tracks, tracks[idx]).ConfigureAwait(false);
            return new { ok = AudioEngine.IsPlaying, track = tracks[idx].FileName, decoder = AudioEngine.ActiveDecoderName, loadMs = AudioEngine.LastLoadElapsedMs, error = AudioEngine.LastError };
        }
        finally
        {
            stopwatch.Stop();
            Log($"Debug API play finished; target='{targetDescription}'; isPlaying={AudioEngine.IsPlaying}; decoder={AudioEngine.ActiveDecoderName}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    static object HandleStop()
    {
        AudioEngine.Stop();
        Log("Debug API stop executed", isRun: IsLogEnabled);
        return new { ok = true };
    }

    static async Task<object> HandleAnalyzeLoudnessAsync(string body)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        using var doc = JsonDocument.Parse(body);
        string filePath = doc.RootElement.GetProperty("path").GetString() ?? "";
        bool succeeded = false;
        try
        {
            var res = await TrackLoudnessService.AnalyzeAsync(filePath).ConfigureAwait(false);
            succeeded = res is not null;
            return res is null
                ? new { ok = false, error = "Analysis failed" }
                : new { ok = true, rmsDbfs = res.RmsDbfs, peakDbfs = res.PeakDbfs, recommendedGainDb = res.RecommendedGainDb, analyzedSec = res.AnalyzedSeconds };
        }
        finally
        {
            stopwatch.Stop();
            Log($"Debug API loudness analysis finished; path='{filePath}'; succeeded={succeeded}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    static async Task<object> HandleTrayAsync(string body)
    {
        string action = "status";
        if (!string.IsNullOrWhiteSpace(body))
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("action", out var a)) action = a.GetString() ?? "status";
        }
        if (action.Equals("hide", StringComparison.OrdinalIgnoreCase))
        {
            WindowHostBridge.HideToTray?.Invoke();
            await Task.Delay(60).ConfigureAwait(false);
        }
        else if (action.Equals("restore", StringComparison.OrdinalIgnoreCase))
        {
            WindowHostBridge.RestoreFromTray?.Invoke();
            await Task.Delay(60).ConfigureAwait(false);
        }

        bool trayActive = WindowHostBridge.IsTrayIconActive?.Invoke() ?? false;
        bool hiddenToTray = WindowHostBridge.IsHiddenToTray?.Invoke() ?? false;
        bool stageVisible = WindowHostBridge.IsStageVisible?.Invoke() ?? true;
        Log($"Debug API tray action executed; action={action}; trayActive={trayActive}; hiddenToTray={hiddenToTray}; stageVisible={stageVisible}", isRun: IsLogEnabled);
        return new
        {
            ok = true,
            action,
            trayIconActive = trayActive,
            isHiddenToTray = hiddenToTray,
            isStageVisible = stageVisible
        };
    }

    static object HandleMute(string body)
    {
        bool muted = true;
        if (!string.IsNullOrWhiteSpace(body))
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("muted", out var m)) muted = m.GetBoolean();
        }
        AudioEngine.IsMuted = muted;
        Log($"Debug API mute updated; isMuted={AudioEngine.IsMuted}", isRun: IsLogEnabled);
        return new { ok = true, isMuted = AudioEngine.IsMuted };
    }

    static object HandleKey(string body)
    {
        using var doc = JsonDocument.Parse(body);
        string code = doc.RootElement.TryGetProperty("code", out var c) ? c.GetString() ?? "" : "";
        string key = doc.RootElement.TryGetProperty("key", out var k) ? k.GetString() ?? "" : "";
        Log($"Debug API synthetic key dispatched; code={code}; key={key}", isRun: IsLogEnabled);
        WindowHostBridge.RaiseDebugKey(code, key);
        return new { ok = true, code, key };
    }

    static async Task<object> HandleClickAsync(string panel, string body)
    {
        using var doc = JsonDocument.Parse(body);
        string selector = doc.RootElement.GetProperty("selector").GetString() ?? "";
        string js = $"(() => {{ const el = document.querySelector({JsonSerializer.Serialize(selector)}); if (!el) return 'NOT_FOUND'; el.click(); return 'CLICKED'; }})()";
        string? res = WindowHostBridge.EvalInPanelJsAsync is not null
            ? await WindowHostBridge.EvalInPanelJsAsync(panel, js).ConfigureAwait(false)
            : null;
        bool clicked = res?.Contains("CLICKED", StringComparison.Ordinal) == true;
        Log($"Debug API synthetic click executed; panel={panel}; selector='{selector}'; clicked={clicked}; result='{res}'", isRun: IsLogEnabled);
        return new { ok = clicked, panel, result = res };
    }

    static async Task<object> HandleMouseClickAsync(string body)
    {
        using var doc = JsonDocument.Parse(body);
        double x = doc.RootElement.GetProperty("x").GetDouble();
        double y = doc.RootElement.GetProperty("y").GetDouble();
        bool right = doc.RootElement.TryGetProperty("right", out var rEl) && rEl.GetBoolean();
        bool ok = WindowHostBridge.DispatchMouseClickAsync is not null
            && await WindowHostBridge.DispatchMouseClickAsync(x, y, right).ConfigureAwait(false);
        Log($"Debug API CDP mouse click; x={x:F1}; y={y:F1}; right={right}; ok={ok}", isRun: IsLogEnabled);
        return new { ok, x, y, right };
    }

    static async Task<object> HandleMouseDragAsync(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        double startX = r.GetProperty("startX").GetDouble();
        double startY = r.GetProperty("startY").GetDouble();
        double endX = r.GetProperty("endX").GetDouble();
        double endY = r.GetProperty("endY").GetDouble();
        int steps = r.TryGetProperty("steps", out var stEl) ? stEl.GetInt32() : 10;
        bool alt = r.TryGetProperty("alt", out var altEl) && altEl.GetBoolean();
        bool ctrl = r.TryGetProperty("ctrl", out var ctrlEl) && ctrlEl.GetBoolean();

        bool ok = WindowHostBridge.DispatchMouseDragAsync is not null
            && await WindowHostBridge.DispatchMouseDragAsync(startX, startY, endX, endY, steps, alt, ctrl).ConfigureAwait(false);
        Log($"Debug API CDP mouse drag; start=({startX:F1},{startY:F1}); end=({endX:F1},{endY:F1}); steps={steps}; alt={alt}; ctrl={ctrl}; ok={ok}", isRun: IsLogEnabled);
        return new { ok, startX, startY, endX, endY };
    }

    static async Task<object> HandleEvalAsync(string panel, string body)
    {
        Log($"Debug API JS eval requested; panel={panel}; scriptLength={body.Length}", isRun: IsLogEnabled);
        string? res = WindowHostBridge.EvalInPanelJsAsync is not null
            ? await WindowHostBridge.EvalInPanelJsAsync(panel, body).ConfigureAwait(false)
            : null;
        return new { ok = true, panel, result = res };
    }

    static object HandlePanelToggle(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        string id = r.GetProperty("id").GetString() ?? LayoutService.PanelTracker;
        if (r.TryGetProperty("open", out var openEl))
        {
            if (openEl.GetBoolean()) WindowHostBridge.OpenPanelWindow?.Invoke(id);
            else WindowHostBridge.ClosePanelWindow?.Invoke(id);
        }
        else
        {
            WindowHostBridge.TogglePanelWindow?.Invoke(id);
        }

        bool isOpen = WindowHostBridge.IsPanelWindowOpen?.Invoke(id) ?? false;
        Log($"Debug API panel toggle executed; panelId={id}; isOpen={isOpen}", isRun: IsLogEnabled);
        return new { ok = true, id, isOpen };
    }

    static object HandleArrange()
    {
        WindowHostBridge.ArrangeDefaultWindows?.Invoke();
        Log("Debug API default window arrangement executed", isRun: IsLogEnabled);
        return new { ok = true };
    }

    static object HandleMoveDelta(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        string id = r.GetProperty("id").GetString() ?? LayoutService.PanelPlayer;
        int dx = r.GetProperty("dx").GetInt32();
        int dy = r.GetProperty("dy").GetInt32();
        bool group = !r.TryGetProperty("group", out var g) || g.GetBoolean();
        WindowHostBridge.MovePanelByDelta?.Invoke(id, dx, dy, group);
        Log($"Debug API panel moved by delta; panelId={id}; dx={dx}; dy={dy}; group={group}", isRun: IsLogEnabled);
        return new { ok = true, id, dx, dy, group };
    }

    static async Task<object> HandleDragSimulateAsync(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        var p = r.GetProperty("payload");
        var payload = new CrossWindowDragPayload(
            Kind: p.GetProperty("kind").GetString() ?? "btn",
            SourcePanel: p.TryGetProperty("sourcePanel", out var sp) ? sp.GetString() ?? "" : "",
            Zone: p.TryGetProperty("zone", out var z) ? z.GetString() ?? "" : "",
            InstanceId: p.TryGetProperty("instanceId", out var inst) ? inst.GetString() ?? "" : "",
            ActionId: p.TryGetProperty("actionId", out var act) ? act.GetString() ?? "" : "",
            Index: p.TryGetProperty("index", out var ix) ? ix.GetInt32() : -1,
            ItemId: p.TryGetProperty("itemId", out var iid) ? iid.GetString() ?? "" : "",
            FilePath: p.TryGetProperty("filePath", out var fp) ? fp.GetString() ?? "" : "",
            DisplayLabel: p.TryGetProperty("label", out var lb) ? lb.GetString() ?? "" : "");

        string targetPanel = r.GetProperty("targetPanel").GetString() ?? LayoutService.PanelPlayer;
        double cssX = r.GetProperty("clientX").GetDouble();
        double cssY = r.GetProperty("clientY").GetDouble();
        bool copy = r.TryGetProperty("copy", out var c) && c.GetBoolean();

        string outcome = WindowHostBridge.SimulateCrossWindowDropAsync is not null
            ? await WindowHostBridge.SimulateCrossWindowDropAsync(payload, targetPanel, cssX, cssY, copy).ConfigureAwait(false)
            : "UNAVAILABLE";
        bool ok = !outcome.StartsWith("NO_", StringComparison.Ordinal) && outcome != "UNAVAILABLE";
        Log($"Debug API drag simulation finished; kind={payload.Kind}; sourcePanel={payload.SourcePanel}; targetPanel={targetPanel}; copy={copy}; outcome={outcome}; ok={ok}", isRun: IsLogEnabled);
        return new { ok, outcome };
    }

    static object HandleButtonClone(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        string sourceZone = r.GetProperty("sourceZone").GetString() ?? "";
        string instanceId = r.GetProperty("instanceId").GetString() ?? "";
        string targetZone = r.GetProperty("targetZone").GetString() ?? "";
        int targetIndex = r.GetProperty("targetIndex").GetInt32();
        bool copy = r.GetProperty("copy").GetBoolean();
        LayoutService.MoveOrCloneButton(sourceZone, instanceId, targetZone, targetIndex, copy);
        Log($"Debug API toolbar button move/clone executed; sourceZone={sourceZone}; instanceId={instanceId}; targetZone={targetZone}; targetIndex={targetIndex}; copy={copy}", isRun: IsLogEnabled);
        return new { ok = true };
    }

    static async Task<object> HandleUncategorizedScanAsync(string body)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        using var doc = JsonDocument.Parse(body);
        string folder = doc.RootElement.GetProperty("folder").GetString() ?? "";
        int scanned = 0;
        int uncategorized = 0;
        try
        {
            var res = await PlaylistCurationService.FindUncategorizedTracksInFolderAsync(folder).ConfigureAwait(false);
            scanned = res.ScannedFiles;
            uncategorized = res.UncategorizedCount;
            return new { ok = true, scanned = res.ScannedFiles, uncategorized = res.UncategorizedCount, playlist = res.CreatedPlaylist?.Name };
        }
        finally
        {
            stopwatch.Stop();
            Log($"Debug API uncategorized folder scan finished; folder='{folder}'; scanned={scanned}; uncategorized={uncategorized}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    static async Task<object> HandleBatchStampAsync()
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        int totalChecked = 0;
        int newlyStamped = 0;
        try
        {
            var res = await PlaylistCurationService.BatchStampAllPlaylistsAsync().ConfigureAwait(false);
            totalChecked = res.TotalChecked;
            newlyStamped = res.NewlyStamped;
            return new { ok = true, res.TotalChecked, res.NewlyStamped, res.AlreadyStamped, res.Missing };
        }
        finally
        {
            stopwatch.Stop();
            Log($"Debug API batch GUID stamp finished; totalChecked={totalChecked}; newlyStamped={newlyStamped}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    static async Task<object> HandleEnrichMetadataAsync()
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        int updated = 0;
        try
        {
            var pl = PlaylistService.ActivePlaylist ?? PlaylistService.Playlists.FirstOrDefault();
            if (pl is null)
                return new { ok = false, error = "No active playlist" };

            await PlaylistService.EnrichPlaylistMetadataAsync(pl).ConfigureAwait(false);
            updated = PlaylistService.CurrentBulkProgress.UpdatedCount;
            return new { ok = true, playlist = pl.Name, updated, wasCanceled = PlaylistService.CurrentBulkProgress.WasCanceled };
        }
        finally
        {
            stopwatch.Stop();
            Log($"Debug API enrich metadata finished; updated={updated}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    static object HandleBulkCancel()
    {
        bool canceled = PlaylistService.CancelActiveBulkOperation();
        Log($"Debug API bulk/ingest cancel requested; canceled={canceled}", isRun: IsLogEnabled);
        return new { ok = true, canceled };
    }

    static object HandleLanguage(NameValueCollection query, string body)
    {
        string? lang = query["lang"] ?? query["code"];
        if (string.IsNullOrWhiteSpace(lang) && !string.IsNullOrWhiteSpace(body))
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("lang", out var lEl))
                lang = lEl.GetString();
            else if (doc.RootElement.TryGetProperty("code", out var cEl))
                lang = cEl.GetString();
        }

        if (string.IsNullOrWhiteSpace(lang))
            return new { ok = false, error = "Missing lang parameter", activeLanguage = LocManager.Current };

        var res = ApplicationServices.ChangeLanguage(lang.Trim());
        MainEvents.Trigger("OnAppStateSynced");
        Log($"Debug API language change executed; requested={lang}; succeeded={res.Succeeded}; active={LocManager.Current}; error={res.Error?.Message}", isRun: IsLogEnabled);
        return new
        {
            ok = res.Succeeded,
            requested = lang,
            activeLanguage = LocManager.Current,
            error = res.Error?.Message
        };
    }

    static object HandleBackupZip()
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        string zipPath = string.Empty;
        int fileCount = 0;
        try
        {
            (zipPath, fileCount) = PlaylistExportService.CreateWorkspaceBackupZip();
            return new { ok = File.Exists(zipPath), zipPath, fileCount };
        }
        finally
        {
            stopwatch.Stop();
            Log($"Debug API workspace backup zip finished; zipPath='{zipPath}'; fileCount={fileCount}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    static async Task<object> HandleExportWavAsync(string body)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        string src = r.GetProperty("sourcePath").GetString() ?? "";
        string dst = r.GetProperty("outputPath").GetString() ?? "";
        TimeSpan? start = r.TryGetProperty("startSec", out var sEl) ? TimeSpan.FromSeconds(sEl.GetDouble()) : null;
        TimeSpan? end = r.TryGetProperty("endSec", out var eEl) ? TimeSpan.FromSeconds(eEl.GetDouble()) : null;
        long bytesWritten = 0;
        try
        {
            var res = await AudioExporterService.ExportToWavAsync(src, dst, start, end).ConfigureAwait(false);
            bytesWritten = res.BytesWritten;
            return new { ok = res.BytesWritten > 44, res.OutputPath, res.BytesWritten, res.DurationSeconds, res.DecoderUsed };
        }
        finally
        {
            stopwatch.Stop();
            Log($"Debug API WAV export finished; source='{src}'; output='{dst}'; bytesWritten={bytesWritten}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }

    static async Task<object> HandleScreenshotAsync(string panel, string? outPath)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        string target = string.IsNullOrWhiteSpace(outPath)
            ? Path.Combine(AppPaths.AppCache, $"debug_{panel}.png")
            : outPath;
        bool ok = false;
        try
        {
            ok = WindowHostBridge.CapturePanelScreenshotAsync is not null &&
                 await WindowHostBridge.CapturePanelScreenshotAsync(panel, target).ConfigureAwait(false);
            return new { ok, panel, path = target };
        }
        finally
        {
            stopwatch.Stop();
            Log($"Debug API screenshot finished; panel={panel}; path='{target}'; ok={ok}; elapsedMs={stopwatch.Elapsed.TotalMilliseconds:F3}", isRun: IsLogEnabled);
        }
    }
}
