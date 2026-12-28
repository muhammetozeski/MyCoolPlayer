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

    /// <summary>True when hosted inside the Windows per-pixel transparent frameless stage (<c>0x00000000</c> root background).</summary>
    public static bool IsFramelessTransparentStage { get; set; }

    /// <summary>Width of the desktop stage viewport in CSS pixels.</summary>
    public static int StageCssWidth { get; set; } = 1600;

    /// <summary>Height of the desktop stage viewport in CSS pixels.</summary>
    public static int StageCssHeight { get; set; } = 900;

    public static Action<string>? OpenPanelWindow { get; set; }
    public static Action<string>? ClosePanelWindow { get; set; }
    public static Action<string>? TogglePanelWindow { get; set; }
    public static Func<string, bool>? IsPanelWindowOpen { get; set; }

    public static Action<string, uint>? BeginPanelInteraction { get; set; }
    public static Action? EndPanelInteraction { get; set; }

    /// <summary>Locks or unlocks <c>WS_EX_TRANSPARENT</c> during pointer-captured HTML window drag, resize, or item drag.</summary>
    public static Action<bool>? SetStageInteractionLock { get; set; }

    /// <summary>Updates the live <see cref="byte"/> minimum clickable alpha threshold on <c>PixelHitTestEngine</c>.</summary>
    public static Action<byte>? SetMinimumClickableAlpha { get; set; }

    /// <summary>Reads the latest cursor GPU alpha snapshot from <c>PixelHitTestEngine</c>.</summary>
    public static Func<StageAlphaSnapshot>? GetStageAlphaSnapshot { get; set; }

    /// <summary>Programmatically moves a panel (and its magnetically snapped group when groupDrag is true).</summary>
    public static Action<string, int, int, bool>? MovePanelByDelta { get; set; }

    /// <summary>Starts pointer-tracked drag-and-drop across panels on the stage.</summary>
    public static Action<CrossWindowDragPayload>? BeginCrossWindowDrag { get; set; }

    /// <summary>Applies a completed in-DOM pointer drop to playlists, tracks, or customizable toolbar zones.</summary>
    public static Func<CrossWindowDragPayload, string, string, int, bool, string>? ApplyInStagePointerDrop { get; set; }

    /// <summary>Simulates a real pointer drop at exact CSS coordinates in any open panel for Debug API testing.</summary>
    public static Func<CrossWindowDragPayload, string, double, double, bool, Task<string>>? SimulateCrossWindowDropAsync { get; set; }

    public static Action? MinimizeAllWindows { get; set; }
    public static Action? HideToTray { get; set; }
    public static Action? RestoreFromTray { get; set; }
    public static Func<bool>? IsHiddenToTray { get; set; }
    /// <summary>Returns true when the desktop stage is visible on screen (neither minimized nor hidden to tray).</summary>
    public static Func<bool>? IsStageVisible { get; set; }
    public static Func<bool>? IsTrayIconActive { get; set; }
    public static Func<bool>? IsSmtcActive { get; set; }
    public static Action<string, string, int>? UpdateMediaSessionMetadata { get; set; }
    public static Action<byte[]?>? UpdateMediaSessionThumbnail { get; set; }
    public static Action? CloseAllWindows { get; set; }
    public static Action? ArrangeDefaultWindows { get; set; }
    public static Action<bool>? SetAlwaysOnTopAll { get; set; }
    public static Action? TogglePlayerShadeMode { get; set; }
    public static bool IsPlayerShadeMode { get; set; }
    public static Action? ApplySavedLayoutToWindows { get; set; }
    public static Action<bool>? SetGlobalMediaKeysEnabled { get; set; }
    public static Action? BringAllToFront { get; set; }

    /// <summary>Updates Windows taskbar title and ITaskbarList3 progress indicator (state: 0=None, 1=Normal, 2=Paused).</summary>
    public static Action<string, double, int>? UpdateTaskbarStatus { get; set; }

    public static Action<string>? OpenInExplorer { get; set; }
    public static Action<string>? CopyTextToClipboard { get; set; }
    public static Func<Task<string>>? ReadClipboardTextAsync { get; set; }
    public static Func<Task<string[]>>? ReadClipboardPathsAsync { get; set; }

    public static Func<Task<string[]>>? PickAudioFilesAsync { get; set; }
    public static Func<Task<string?>>? PickPlaylistFileAsync { get; set; }
    public static Func<Task<string?>>? PickFolderAsync { get; set; }
    public static Func<string, string, Task<string?>>? PickSaveFileAsync { get; set; }

    /// <summary>Captures an in-app PNG of the stage or a specific panel via WebView2 without touching desktop focus.</summary>
    public static Func<string, string, Task<bool>>? CapturePanelScreenshotAsync { get; set; }

    /// <summary>Evaluates JS inside the stage WebView2 for automated self-testing.</summary>
    public static Func<string, string, Task<string?>>? EvalInPanelJsAsync { get; set; }

    /// <summary>Dispatches a real Chromium DevTools Protocol mouse click at CSS viewport coordinates for hidden-desktop testing.</summary>
    public static Func<double, double, bool, Task<bool>>? DispatchMouseClickAsync { get; set; }

    /// <summary>Lists all open floating studio windows and their screen coordinates.</summary>
    public static Func<OpenPanelWindowInfo[]>? GetOpenWindowsInfo { get; set; }

    public static event Action<string[]>? NativeFilesDropped;
    public static event Action<string[]>? ExternalOpenPathsReceived;
    public static event Action<string, string>? DebugKeyDispatched;
    public static event Action? OpenWindowsChanged;
    public static event Action? InteractionEndedFromHost;
    public static event Action? StageDeactivated;
    public static event Action<string?>? SyncStageLayoutRequested;
    public static event Action<string>? BringPanelToFrontRequested;

    public static void RaiseNativeFilesDropped(string[] paths)
    {
        if (paths.Length == 0) return;
        try { NativeFilesDropped?.Invoke(paths); }
        catch (Exception ex) { Log($"NativeFilesDropped handler failed: {ex.Message}", isRun: IsLogEnabled); }
    }

    public static void RaiseExternalOpenPaths(string[] paths)
    {
        try { ExternalOpenPathsReceived?.Invoke(paths); }
        catch (Exception ex) { Log($"ExternalOpenPathsReceived handler failed: {ex.Message}", isRun: IsLogEnabled); }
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
}
