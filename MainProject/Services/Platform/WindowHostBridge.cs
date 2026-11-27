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

/// <summary>Snapshot of a live independent frameless OS panel window for layout sync and Debug API verification.</summary>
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

/// <summary>
/// Platform-agnostic bridge for zero-chrome WS_POPUP desktop panel windows (UsefulNotification technique),
/// GWLP_HWNDPARENT unified focus, DeferWindowPos magnetic group dragging, 8-edge delta resizing,
/// OS Explorer drag-drop, native file pickers, and per-panel Debug API hooks.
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

    public static Action<string>? OpenPanelWindow { get; set; }
    public static Action<string>? ClosePanelWindow { get; set; }
    public static Action<string>? TogglePanelWindow { get; set; }
    public static Func<string, bool>? IsPanelWindowOpen { get; set; }

    /// <summary>Starts delta-based window move (HitCaption) or 8-edge resize without entering Windows modal drag loops.</summary>
    public static Action<string, uint>? BeginPanelInteraction { get; set; }
    public static Action? EndPanelInteraction { get; set; }

    /// <summary>Programmatically moves a panel (and its magnetically snapped group when groupDrag is true) for Debug API verification.</summary>
    public static Action<string, int, int, bool>? MovePanelByDelta { get; set; }

    /// <summary>Starts pointer-tracked drag-and-drop that works reliably on buttons and across separate WS_POPUP windows (zero HTML5 drag quirks).</summary>
    public static Action<CrossWindowDragPayload>? BeginCrossWindowDrag { get; set; }

    /// <summary>Simulates a real pointer drop at exact CSS coordinates in any open panel window for Debug API testing.</summary>
    public static Func<CrossWindowDragPayload, string, double, double, bool, Task<string>>? SimulateCrossWindowDropAsync { get; set; }

    public static Action? MinimizeAllWindows { get; set; }
    public static Action? HideToTray { get; set; }
    public static Action? RestoreFromTray { get; set; }
    public static Func<bool>? IsHiddenToTray { get; set; }
    public static Func<bool>? IsTrayIconActive { get; set; }
    public static Func<bool>? IsSmtcActive { get; set; }
    public static Action<string, string, int>? UpdateMediaSessionMetadata { get; set; }
    public static Action<byte[]?>? UpdateMediaSessionThumbnail { get; set; }
    public static Action? CloseAllWindows { get; set; }
    public static Action? ArrangeDefaultWindows { get; set; }
    public static Action<bool>? SetAlwaysOnTopAll { get; set; }
    public static Action<int>? SetWindowOpacityAll { get; set; }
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

    /// <summary>Captures an in-app PNG of any open panel's WebView2 without touching the desktop or focus.</summary>
    public static Func<string, string, Task<bool>>? CapturePanelScreenshotAsync { get; set; }

    /// <summary>Evaluates JS inside any open panel's WebView2 for automated self-testing.</summary>
    public static Func<string, string, Task<string?>>? EvalInPanelJsAsync { get; set; }

    /// <summary>Lists all open independent OS panel windows and their exact screen coordinates.</summary>
    public static Func<OpenPanelWindowInfo[]>? GetOpenWindowsInfo { get; set; }

    public static event Action<string[]>? NativeFilesDropped;
    public static event Action<string[]>? ExternalOpenPathsReceived;
    public static event Action<string, string>? DebugKeyDispatched;
    public static event Action? OpenWindowsChanged;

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
}
