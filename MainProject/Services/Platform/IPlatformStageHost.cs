namespace MyCoolPlayer.MainProject.Services.Platform;

/// <summary>
/// Typed platform contract implemented by the native desktop host (for example Windows WinUI 3 + WebView2)
/// to power frameless panel lifecycle, hit-testing, tray/SMTC/taskbar integration, clipboard/pickers, and Debug API hooks.
/// </summary>
public interface IPlatformStageHost
{
    /// <summary>Opens the specified studio panel on the desktop stage.</summary>
    void OpenPanelWindow(string panelId);

    /// <summary>Closes the specified studio panel or exits the app when closing the primary player panel.</summary>
    void ClosePanelWindow(string panelId);

    /// <summary>Toggles visibility of the specified studio panel.</summary>
    void TogglePanelWindow(string panelId);

    /// <summary>Returns whether the specified studio panel is currently open.</summary>
    bool IsPanelWindowOpen(string panelId);

    /// <summary>Begins a native drag/resize interaction for the specified panel and hit-test code.</summary>
    void BeginPanelInteraction(string panelId, uint hitCode);

    /// <summary>Ends the active native drag/resize interaction.</summary>
    void EndPanelInteraction();

    /// <summary>Locks or unlocks OS click-through during pointer-captured HTML window drag, resize, or item drag.</summary>
    void SetStageInteractionLock(bool locked);

    /// <summary>Updates the live minimum clickable alpha threshold (0–255) for per-pixel hit testing.</summary>
    void SetMinimumClickableAlpha(byte alpha);

    /// <summary>Returns the latest cursor position, GPU pixel alpha, active threshold, and pass-through state.</summary>
    StageAlphaSnapshot GetStageAlphaSnapshot();

    /// <summary>Programmatically moves a panel (and its magnetically docked group when <paramref name="groupDrag"/> is true).</summary>
    void MovePanelByDelta(string panelId, int deltaX, int deltaY, bool groupDrag);

    /// <summary>Minimizes the stage window or hides it to the notification tray based on user settings.</summary>
    void MinimizeAllWindows();

    /// <summary>Hides the stage window to the system tray and suspends hit-test scanning.</summary>
    void HideToTray();

    /// <summary>Restores the stage window from the system tray and resumes hit-test scanning.</summary>
    void RestoreFromTray();

    /// <summary>Returns whether the stage is currently hidden to the system tray.</summary>
    bool IsHiddenToTray();

    /// <summary>Returns whether the stage window is visible on screen (neither hidden to tray nor minimized).</summary>
    bool IsStageVisible();

    /// <summary>Returns whether the OS tray icon is active.</summary>
    bool IsTrayIconActive();

    /// <summary>Returns whether OS media transport controls integration is active.</summary>
    bool IsSmtcActive();

    /// <summary>Updates OS media session metadata and playback state indicator.</summary>
    void UpdateMediaSessionMetadata(string title, string artist, int state);

    /// <summary>Updates OS media session artwork thumbnail bytes, or clears it when null.</summary>
    void UpdateMediaSessionThumbnail(byte[]? imageBytes);

    /// <summary>Closes the native host window and shuts down the application.</summary>
    void CloseAllWindows();

    /// <summary>Rearranges all open studio panels into the default layout for the current work area.</summary>
    void ArrangeDefaultWindows();

    /// <summary>Toggles always-on-top window layering for the stage window.</summary>
    void SetAlwaysOnTopAll(bool alwaysOnTop);

    /// <summary>Toggles compact shade mode on the player panel while shifting docked panels below it.</summary>
    void TogglePlayerShadeMode();

    /// <summary>Resets shade mode and pushes the saved layout bounds to the live stage.</summary>
    void ApplySavedLayoutToWindows();

    /// <summary>Enables or disables global hardware media key hotkeys.</summary>
    void SetGlobalMediaKeysEnabled(bool enabled);

    /// <summary>Restores and activates the stage window.</summary>
    void BringAllToFront();

    /// <summary>Updates the taskbar window title, tray tooltip, and progress indicator (state: 0=None, 1=Normal, 2=Paused).</summary>
    void UpdateTaskbarStatus(string title, double progressRatio, int state);

    /// <summary>Reveals a file or opens a folder in the OS file explorer.</summary>
    void OpenInExplorer(string path);

    /// <summary>Copies plain text to the system clipboard with resilient fallback.</summary>
    void CopyTextToClipboard(string text);

    /// <summary>Reads plain text from the system clipboard asynchronously with resilient fallback.</summary>
    Task<string> ReadClipboardTextAsync();

    /// <summary>Reads file/folder paths from the system clipboard asynchronously with resilient fallback.</summary>
    Task<string[]> ReadClipboardPathsAsync();

    /// <summary>Opens a native multi-file picker for audio tracks.</summary>
    Task<string[]> PickAudioFilesAsync();

    /// <summary>Opens a native single-file picker for supported playlist files.</summary>
    Task<string?> PickPlaylistFileAsync();

    /// <summary>Opens a native folder picker dialog.</summary>
    Task<string?> PickFolderAsync();

    /// <summary>Opens a native save-file dialog for exporting playlists or reports.</summary>
    Task<string?> PickSaveFileAsync(string suggestedName, string extension);

    /// <summary>Captures an in-app PNG preview of the stage WebView without disturbing desktop focus.</summary>
    Task<bool> CapturePanelScreenshotAsync(string panelId, string pngPath);

    /// <summary>Evaluates JavaScript inside the stage WebView for automated diagnostics.</summary>
    Task<string?> EvalInPanelJsAsync(string panelId, string javascript);

    /// <summary>Dispatches a synthetic DevTools Protocol mouse click at CSS viewport coordinates.</summary>
    Task<bool> DispatchMouseClickAsync(double cssX, double cssY, bool rightButton);

    /// <summary>Dispatches a synthetic DevTools Protocol mouse drag sequence across CSS viewport coordinates.</summary>
    Task<bool> DispatchMouseDragAsync(double startX, double startY, double endX, double endY, int steps, bool altKey, bool ctrlKey);

    /// <summary>Returns snapshots of all open studio panels on the stage.</summary>
    OpenPanelWindowInfo[] GetOpenWindowsInfo();
}
