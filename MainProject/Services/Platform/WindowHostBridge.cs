namespace MyCoolPlayer.MainProject.Services.Platform;

/// <summary>Payload describing an active pointer-driven drag (button move/clone, track reorder/add, playlist reorder).</summary>
public sealed record CrossWindowDragPayload(
    string Kind,
    string SourcePanel,
    string Zone,
    string InstanceId,
    string ActionId,
    int Index,
    string ItemId,
    string FilePath,
    string DisplayLabel);

/// <summary>Snapshot of a live floating panel window on the desktop stage for layout sync and Debug API verification.</summary>
public sealed record OpenPanelWindowInfo(
    string PanelId,
    int X,
    int Y,
    int Width,
    int Height,
    int ClientWidth,
    int ClientHeight,
    bool IsMain,
    bool HasWebView,
    bool IsBorderlessPopup);

/// <summary>Thread-safe snapshot of cursor coordinates, GPU pixel alpha under the cursor, active byte threshold, and pass-through state.</summary>
public sealed record StageAlphaSnapshot(
    int CursorX,
    int CursorY,
    byte PixelAlpha,
    byte MinimumClickableAlpha,
    bool IsClickThrough);

/// <summary>
/// Platform-agnostic bridge connecting the shared Blazor studio stage with the native Windows full-workarea
/// per-pixel transparent SwapChain, 4-byte GPU hit-test engine, tray/SMTC/taskbar integrations, and Debug API hooks.
/// </summary>
public static class WindowHostBridge
{
    const bool IsLogEnabled = true;
    public const uint HitCaption = 2;
    public const uint HitLeft = 10;
    public const uint HitRight = 11;
    public const uint HitTop = 12;
    public const uint HitTopLeft = 13;
    public const uint HitTopRight = 14;
    public const uint HitBottom = 15;
    public const uint HitBottomLeft = 16;
    public const uint HitBottomRight = 17;

    /// <summary>Gets the active typed native stage host contract attached during platform startup.</summary>
    public static IPlatformStageHost? Host { get; private set; }

    /// <summary>True when hosted inside the Windows per-pixel transparent frameless stage (<c>0x00000000</c> root background).</summary>
    public static bool IsFramelessTransparentStage { get; set; }

    /// <summary>Width of the desktop stage viewport in CSS pixels.</summary>
    public static int StageCssWidth { get; set; } = 1600;

    /// <summary>Height of the desktop stage viewport in CSS pixels.</summary>
    public static int StageCssHeight { get; set; } = 900;

    static readonly Lock MaximizeLock = new();
    static readonly HashSet<string> MaximizedPanels = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns <see langword="true"/> when <paramref name="panelId"/> is currently maximized across the stage work area.</summary>
    /// <param name="panelId">Canonical panel identifier.</param>
    public static bool IsPanelMaximized(string panelId)
    {
        if (string.IsNullOrWhiteSpace(panelId)) return false;
        lock (MaximizeLock)
        {
            return MaximizedPanels.Contains(panelId.Trim());
        }
    }

    /// <summary>Sets or clears work-area maximize state for <paramref name="panelId"/> without overwriting persisted floating bounds.</summary>
    /// <param name="panelId">Canonical panel identifier.</param>
    /// <param name="maximized">Target maximized state.</param>
    public static void SetPanelMaximized(string panelId, bool maximized)
    {
        if (string.IsNullOrWhiteSpace(panelId)) return;
        lock (MaximizeLock)
        {
            if (maximized) MaximizedPanels.Add(panelId.Trim());
            else MaximizedPanels.Remove(panelId.Trim());
        }
    }

    /// <summary>Clears any active work-area maximize state across all panels.</summary>
    public static void ClearAllMaximizedPanels()
    {
        lock (MaximizeLock)
        {
            MaximizedPanels.Clear();
        }
    }

    public static Action<string>? OpenPanelWindow { get; private set; }
    public static Action<string>? ClosePanelWindow { get; private set; }
    public static Action<string>? TogglePanelWindow { get; private set; }
    public static Func<string, bool>? IsPanelWindowOpen { get; private set; }

    public static Action<string, uint>? BeginPanelInteraction { get; private set; }
    public static Action? EndPanelInteraction { get; private set; }

    /// <summary>Locks or unlocks <c>WS_EX_TRANSPARENT</c> during pointer-captured HTML window drag, resize, or item drag.</summary>
    public static Action<bool>? SetStageInteractionLock { get; private set; }

    /// <summary>Updates the live <see cref="byte"/> minimum clickable alpha threshold on <c>PixelHitTestEngine</c>.</summary>
    public static Action<byte>? SetMinimumClickableAlpha { get; private set; }

    /// <summary>Reads the latest cursor GPU alpha snapshot from <c>PixelHitTestEngine</c>.</summary>
    public static Func<StageAlphaSnapshot>? GetStageAlphaSnapshot { get; private set; }

    /// <summary>Programmatically moves a panel (and its magnetically snapped group when groupDrag is true).</summary>
    public static Action<string, int, int, bool>? MovePanelByDelta { get; private set; }

    /// <summary>Starts pointer-tracked drag-and-drop across panels on the stage.</summary>
    public static Action<CrossWindowDragPayload>? BeginCrossWindowDrag { get; set; }

    /// <summary>Applies a completed in-DOM pointer drop to playlists, tracks, or customizable toolbar zones.</summary>
    public static Func<CrossWindowDragPayload, string, string, int, bool, string>? ApplyInStagePointerDrop { get; set; }

    /// <summary>Simulates a real pointer drop at exact CSS coordinates in any open panel for Debug API testing.</summary>
    public static Func<CrossWindowDragPayload, string, double, double, bool, Task<string>>? SimulateCrossWindowDropAsync { get; set; }

    public static Action? MinimizeAllWindows { get; private set; }
    public static Action? HideToTray { get; private set; }
    public static Action? RestoreFromTray { get; private set; }
    public static Func<bool>? IsHiddenToTray { get; private set; }
    /// <summary>Returns true when the desktop stage is visible on screen (neither minimized nor hidden to tray).</summary>
    public static Func<bool>? IsStageVisible { get; private set; }
    public static Func<bool>? IsTrayIconActive { get; private set; }
    public static Func<bool>? IsSmtcActive { get; private set; }
    public static Action<string, string, int>? UpdateMediaSessionMetadata { get; private set; }
    public static Action<byte[]?>? UpdateMediaSessionThumbnail { get; private set; }
    public static Action? CloseAllWindows { get; private set; }
    public static Action? ArrangeDefaultWindows { get; private set; }
    public static Action<bool>? SetAlwaysOnTopAll { get; private set; }
    public static Action? TogglePlayerShadeMode { get; private set; }
    public static bool IsPlayerShadeMode { get; set; }
    public static Action? ApplySavedLayoutToWindows { get; private set; }
    public static Action<bool>? SetGlobalMediaKeysEnabled { get; private set; }
    public static Action? BringAllToFront { get; private set; }

    /// <summary>Updates Windows taskbar title and ITaskbarList3 progress indicator (state: 0=None, 1=Normal, 2=Paused).</summary>
    public static Action<string, double, int>? UpdateTaskbarStatus { get; private set; }

    public static Action<string>? OpenInExplorer { get; private set; }
    public static Action<string>? CopyTextToClipboard { get; private set; }
    public static Func<Task<string>>? ReadClipboardTextAsync { get; private set; }
    public static Func<Task<string[]>>? ReadClipboardPathsAsync { get; private set; }

    public static Func<Task<string[]>>? PickAudioFilesAsync { get; private set; }
    public static Func<Task<string?>>? PickPlaylistFileAsync { get; private set; }
    public static Func<Task<string?>>? PickFolderAsync { get; private set; }
    public static Func<string, string, Task<string?>>? PickSaveFileAsync { get; private set; }

    /// <summary>Captures an in-app PNG of the stage or a specific panel via WebView2 without touching desktop focus.</summary>
    public static Func<string, string, Task<bool>>? CapturePanelScreenshotAsync { get; private set; }

    /// <summary>Evaluates JS inside the stage WebView2 for automated self-testing.</summary>
    public static Func<string, string, Task<string?>>? EvalInPanelJsAsync { get; private set; }

    /// <summary>Dispatches a real Chromium DevTools Protocol mouse click at CSS viewport coordinates for hidden-desktop testing.</summary>
    public static Func<double, double, bool, Task<bool>>? DispatchMouseClickAsync { get; private set; }

    /// <summary>Dispatches a real Chromium DevTools Protocol mouse drag across CSS viewport coordinates for hidden-desktop testing.</summary>
    public static Func<double, double, double, double, int, bool, bool, Task<bool>>? DispatchMouseDragAsync { get; private set; }

    /// <summary>Lists all open floating studio windows and their screen coordinates.</summary>
    public static Func<OpenPanelWindowInfo[]>? GetOpenWindowsInfo { get; private set; }

    /// <summary>Attaches a strongly typed <see cref="IPlatformStageHost"/> implementation and caches its invocation delegates once.</summary>
    /// <param name="host">Native platform host instance.</param>
    public static void AttachHost(IPlatformStageHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        Host = host;
        OpenPanelWindow = host.OpenPanelWindow;
        ClosePanelWindow = host.ClosePanelWindow;
        TogglePanelWindow = host.TogglePanelWindow;
        IsPanelWindowOpen = host.IsPanelWindowOpen;
        BeginPanelInteraction = host.BeginPanelInteraction;
        EndPanelInteraction = host.EndPanelInteraction;
        SetStageInteractionLock = host.SetStageInteractionLock;
        SetMinimumClickableAlpha = host.SetMinimumClickableAlpha;
        GetStageAlphaSnapshot = host.GetStageAlphaSnapshot;
        MovePanelByDelta = host.MovePanelByDelta;
        MinimizeAllWindows = host.MinimizeAllWindows;
        HideToTray = host.HideToTray;
        RestoreFromTray = host.RestoreFromTray;
        IsHiddenToTray = host.IsHiddenToTray;
        IsStageVisible = host.IsStageVisible;
        IsTrayIconActive = host.IsTrayIconActive;
        IsSmtcActive = host.IsSmtcActive;
        UpdateMediaSessionMetadata = host.UpdateMediaSessionMetadata;
        UpdateMediaSessionThumbnail = host.UpdateMediaSessionThumbnail;
        CloseAllWindows = host.CloseAllWindows;
        ArrangeDefaultWindows = host.ArrangeDefaultWindows;
        SetAlwaysOnTopAll = host.SetAlwaysOnTopAll;
        TogglePlayerShadeMode = host.TogglePlayerShadeMode;
        ApplySavedLayoutToWindows = host.ApplySavedLayoutToWindows;
        SetGlobalMediaKeysEnabled = host.SetGlobalMediaKeysEnabled;
        BringAllToFront = host.BringAllToFront;
        UpdateTaskbarStatus = host.UpdateTaskbarStatus;
        OpenInExplorer = host.OpenInExplorer;
        CopyTextToClipboard = host.CopyTextToClipboard;
        ReadClipboardTextAsync = host.ReadClipboardTextAsync;
        ReadClipboardPathsAsync = host.ReadClipboardPathsAsync;
        PickAudioFilesAsync = host.PickAudioFilesAsync;
        PickPlaylistFileAsync = host.PickPlaylistFileAsync;
        PickFolderAsync = host.PickFolderAsync;
        PickSaveFileAsync = host.PickSaveFileAsync;
        CapturePanelScreenshotAsync = host.CapturePanelScreenshotAsync;
        EvalInPanelJsAsync = host.EvalInPanelJsAsync;
        DispatchMouseClickAsync = host.DispatchMouseClickAsync;
        DispatchMouseDragAsync = host.DispatchMouseDragAsync;
        GetOpenWindowsInfo = host.GetOpenWindowsInfo;
        Log($"Attached platform stage host: {host.GetType().FullName}", isRun: IsLogEnabled);
    }

    static readonly Lock PendingExternalOpenLock = new();
    static readonly Queue<ExternalOpenRequest> PendingExternalOpenRequests = new();

    public static event Action<string[]>? NativeFilesDropped;
    public static event Action<string[]>? ExternalOpenPathsReceived;
    public static event Action<ExternalOpenRequest>? ExternalOpenRequestReceived;
    public static event Action<string, string>? DebugKeyDispatched;
    public static event Action? OpenWindowsChanged;
    public static event Action? InteractionEndedFromHost;
    public static event Action? StageDeactivated;
    public static event Action<string?>? SyncStageLayoutRequested;
    public static event Action<string>? BringPanelToFrontRequested;
    public static event Action<string>? GlobalHotkeyTriggered;

    /// <summary>Action requested when external file or folder paths are forwarded to the running instance.</summary>
    public enum ExternalOpenAction
    {
        /// <summary>Standard file-open invocation (playlist files open directly; media files play in Up Next).</summary>
        DefaultOpen = 0,

        /// <summary>Windows Explorer "MyCoolPlayer ile oynat" action.</summary>
        ShellPlay = 1,

        /// <summary>Windows Explorer "MyCoolPlayer listesine ekle" action.</summary>
        ShellEnqueue = 2
    }

    /// <summary>Immutable external open command envelope forwarded from CLI startup or the native Windows Explorer shell extension.</summary>
    /// <param name="Action">Requested playback or enqueue behavior.</param>
    /// <param name="Paths">Selected file or folder paths.</param>
    public sealed record ExternalOpenRequest(ExternalOpenAction Action, string[] Paths);

    public static void RaiseNativeFilesDropped(string[] paths)
    {
        if (paths.Length == 0) return;
        try { NativeFilesDropped?.Invoke(paths); }
        catch (Exception ex) { Log($"NativeFilesDropped handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    /// <summary>Raises a legacy external open-paths notification using <see cref="ExternalOpenAction.DefaultOpen"/>.</summary>
    /// <param name="paths">External file or folder paths.</param>
    public static void RaiseExternalOpenPaths(string[] paths)
    {
        if (paths is not { Length: > 0 }) return;
        try { ExternalOpenPathsReceived?.Invoke(paths); }
        catch (Exception ex) { Log($"ExternalOpenPathsReceived handler failed: {ex.Message}", isRun: IsLogEnabled); }
        RaiseExternalOpenRequest(new ExternalOpenRequest(ExternalOpenAction.DefaultOpen, paths));
    }

    /// <summary>
    /// Dispatches an <see cref="ExternalOpenRequest"/> to subscribers, or buffers it when the UI stage has not yet attached
    /// (for example during cold-start Named Pipe delivery from the native Windows shell extension).
    /// </summary>
    /// <param name="request">External command envelope to dispatch or queue.</param>
    public static void RaiseExternalOpenRequest(ExternalOpenRequest request)
    {
        if (request is null || request.Paths is not { Length: > 0 }) return;
        Action<ExternalOpenRequest>? handler;
        lock (PendingExternalOpenLock)
        {
            handler = ExternalOpenRequestReceived;
            if (handler is null)
            {
                PendingExternalOpenRequests.Enqueue(request);
                return;
            }
        }

        try { handler(request); }
        catch (Exception ex) { Log($"ExternalOpenRequestReceived handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    /// <summary>Atomically drains any <see cref="ExternalOpenRequest"/> items buffered prior to UI attachment.</summary>
    /// <returns>Ordered array of pending requests.</returns>
    public static ExternalOpenRequest[] DrainPendingExternalOpenRequests()
    {
        lock (PendingExternalOpenLock)
        {
            if (PendingExternalOpenRequests.Count == 0)
                return [];

            ExternalOpenRequest[] drained = [.. PendingExternalOpenRequests];
            PendingExternalOpenRequests.Clear();
            return drained;
        }
    }

    public static void RaiseDebugKey(string code, string key)
    {
        try { DebugKeyDispatched?.Invoke(code, key); }
        catch (Exception ex) { Log($"DebugKeyDispatched handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    public static void RaiseOpenWindowsChanged()
    {
        try { OpenWindowsChanged?.Invoke(); }
        catch (Exception ex) { Log($"OpenWindowsChanged handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    public static void RaiseInteractionEndedFromHost()
    {
        try { InteractionEndedFromHost?.Invoke(); }
        catch (Exception ex) { Log($"InteractionEndedFromHost handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    public static void RaiseStageDeactivated()
    {
        try { StageDeactivated?.Invoke(); }
        catch (Exception ex) { Log($"StageDeactivated handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    public static void RequestSyncStageLayout(string? panelId = null)
    {
        try { SyncStageLayoutRequested?.Invoke(panelId); }
        catch (Exception ex) { Log($"SyncStageLayoutRequested handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    public static void RequestBringPanelToFront(string panelId)
    {
        if (string.IsNullOrWhiteSpace(panelId)) return;
        try { BringPanelToFrontRequested?.Invoke(panelId); }
        catch (Exception ex) { Log($"BringPanelToFrontRequested handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    /// <summary>Raises <see cref="GlobalHotkeyTriggered"/> when the native OS background chord watcher matches a global binding.</summary>
    /// <param name="actionId">Matched shortcut or button action identifier.</param>
    public static void RaiseGlobalHotkeyTriggered(string actionId)
    {
        if (string.IsNullOrWhiteSpace(actionId)) return;
        try { GlobalHotkeyTriggered?.Invoke(actionId); }
        catch (Exception ex) { Log($"GlobalHotkeyTriggered handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }
}
