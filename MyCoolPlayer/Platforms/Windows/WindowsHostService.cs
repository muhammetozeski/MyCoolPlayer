#if WINDOWS
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using XamlVisibility = Microsoft.UI.Xaml.Visibility;
using Microsoft.Web.WebView2.Core;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace MyCoolPlayer.Platforms.Windows;

/// <summary>
/// Zero-chrome WS_POPUP multi-surface desktop host (proven UsefulNotification technique):
/// - Strips ALL Windows frame/caption/border/DWM non-client insets (WM_NCCALCSIZE=0, DWMNCRP_DISABLED) so HTML owns 100% of every pixel.
/// - Links secondary panel windows to the primary Player via GWLP_HWNDPARENT so the app behaves as one unified focus/taskbar unit.
/// - Implements ShowPicOnly/UsefulNotification-style delta dragging + 8-edge resizing without blocking Windows modal drag loops.
/// - Implements Winamp-style magnetic edge snapping AND atomic DeferWindowPos group dragging (docked panels move together in a single frame; Alt+Drag or dragging a child detaches it).
/// </summary>
internal static class WindowsHostService
{
    const bool IsLogEnabled = true;
    #region Win32 Interop
    const int GWL_STYLE = -16;
    const int GWL_EXSTYLE = -20;
    const int GWLP_HWNDPARENT = -8;

    const uint WS_POPUP = 0x80000000;
    const uint WS_CAPTION = 0x00C00000;
    const uint WS_BORDER = 0x00800000;
    const uint WS_DLGFRAME = 0x00400000;
    const uint WS_THICKFRAME = 0x00040000;
    const uint WS_SYSMENU = 0x00080000;
    const uint WS_MINIMIZEBOX = 0x00020000;
    const uint WS_MAXIMIZEBOX = 0x00010000;
    const uint FrameStyles = WS_CAPTION | WS_BORDER | WS_DLGFRAME | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX;

    const uint WS_EX_DLGMODALFRAME = 0x00000001;
    const uint WS_EX_WINDOWEDGE = 0x00000100;
    const uint WS_EX_CLIENTEDGE = 0x00000200;
    const uint WS_EX_STATICEDGE = 0x00020000;
    const uint WS_EX_LAYERED = 0x00080000;
    const uint LWA_ALPHA = 0x00000002;
    const uint EdgeStyles = WS_EX_WINDOWEDGE | WS_EX_CLIENTEDGE | WS_EX_STATICEDGE | WS_EX_DLGMODALFRAME;

    const uint WM_ERASEBKGND = 0x0014;
    const uint WM_STYLECHANGING = 0x007C;
    const uint WM_NCCALCSIZE = 0x0083;
    const uint WM_HOTKEY = 0x0312;

    const int HotkeyPlayPause = 0x4D01;
    const int HotkeyNext = 0x4D02;
    const int HotkeyPrev = 0x4D03;
    const int HotkeyStop = 0x4D04;

    const uint VK_MEDIA_NEXT_TRACK = 0xB0;
    const uint VK_MEDIA_PREV_TRACK = 0xB1;
    const uint VK_MEDIA_STOP = 0xB2;
    const uint VK_MEDIA_PLAY_PAUSE = 0xB3;
    const uint MOD_NOREPEAT = 0x4000;

    const uint SWP_NOSIZE = 0x0001;
    const uint SWP_NOMOVE = 0x0002;
    const uint SWP_NOZORDER = 0x0004;
    const uint SWP_NOACTIVATE = 0x0010;
    const uint SWP_FRAMECHANGED = 0x0020;

    const int DWMWA_NCRENDERING_POLICY = 2;
    const int DWMNCRP_DISABLED = 1;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWCP_DONOTROUND = 1;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWA_COLOR_NONE = unchecked((int)0xFFFFFFFE);

    const int VK_LBUTTON = 0x01;
    const int VK_MENU = 0x12; // Alt key

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct STYLESTRUCT { public uint styleOld, styleNew; }

    delegate IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, nuint dwRefData);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern IntPtr BeginDeferWindowPos(int nNumWindows);

    [DllImport("user32.dll")]
    static extern IntPtr DeferWindowPos(IntPtr hWinPosInfo, IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    static extern bool EndDeferWindowPos(IntPtr hWinPosInfo);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SetWindowTextW(IntPtr hWnd, string lpString);

    [DllImport("user32.dll")]
    static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("comctl32.dll")]
    static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, nuint uIdSubclass);

    const int SW_HIDE = 0;
    const int SW_SHOW = 5;

    static void ApplyWindowOpacity(IntPtr hwnd, int percent)
    {
        if (hwnd == IntPtr.Zero) return;
        int clamped = Math.Clamp(percent, 60, 100);
        uint ex = (uint)GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        if (clamped >= 100)
        {
            if ((ex & WS_EX_LAYERED) != 0)
                SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)(ex & ~WS_EX_LAYERED));
        }
        else
        {
            if ((ex & WS_EX_LAYERED) == 0)
                SetWindowLongPtr(hwnd, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_LAYERED));
            byte alpha = (byte)Math.Clamp((int)Math.Round(clamped * 2.55), 140, 255);
            SetLayeredWindowAttributes(hwnd, 0, alpha, LWA_ALPHA);
        }
    }

    [ComImport, Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fFullscreen);
        void SetProgressValue(IntPtr hwnd, ulong ullCompleted, ulong ullTotal);
        void SetProgressState(IntPtr hwnd, int tbpFlags);
    }

    static ITaskbarList3? _taskbarList;
    static string _lastTaskbarTitle = string.Empty;

    static void EnsureTaskbarList()
    {
        if (_taskbarList is not null) return;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11d0-958A-006097C9A090"));
            if (type is not null && Activator.CreateInstance(type) is ITaskbarList3 tbl)
            {
                tbl.HrInit();
                _taskbarList = tbl;
            }
        }
        catch (Exception ex)
        {
            Log($"ITaskbarList3 init skipped: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("comctl32.dll")]
    static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, nuint uIdSubclass, nuint dwRefData);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("comctl32.dll")]
    static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);
    #endregion

    sealed class HostedWindow
    {
        public required string PanelId { get; init; }
        public required bool IsMain { get; init; }
        public required IntPtr Hwnd { get; init; }
        public required Microsoft.UI.Xaml.Window NativeWindow { get; init; }
        public required AppWindow AppWin { get; init; }
        public OverlappedPresenter? Presenter { get; init; }
        public Microsoft.Maui.Controls.Window? MauiWindow { get; init; }
        public SubclassProc? SubclassRef { get; set; } // Rooted delegate so GC never collects Win32 callback
    }

    sealed class ActiveInteraction
    {
        public required HostedWindow Target { get; init; }
        public required uint Hit { get; init; }
        public required POINT StartCursor { get; init; }
        public POINT LastCursor { get; set; }
        public required RectInt32 OrigBounds { get; init; }
        public required List<(HostedWindow Win, RectInt32 Orig)> GroupMembers { get; init; }
    }

    sealed class ActivePointerDrag
    {
        public required CrossWindowDragPayload Payload { get; init; }
        public string? LastHoverPanel { get; set; }
        public string TargetKind { get; set; } = string.Empty;
        public string TargetId { get; set; } = string.Empty;
        public int TargetIndex { get; set; } = -1;
        public bool IsCopy { get; set; }
        public bool InspectInFlight { get; set; }
        public int LastCursorX { get; set; } = int.MinValue;
        public int LastCursorY { get; set; } = int.MinValue;
    }

    const int SnapGap = 6;
    const int SnapThreshold = 14;
    const int GroupAttachThreshold = 16;

    static HostedWindow? _mainWindow;
    static bool _closingAll;
    static bool _hiddenToTray;
    static int _expandedPlayerHeight = 266;
    const int ShadePlayerHeight = 44;
    static ActiveInteraction? _interaction;
    static ActivePointerDrag? _pointerDrag;
    static DispatcherQueueTimer? _interactionTimer;

    static readonly ConcurrentDictionary<string, HostedWindow> OpenWindows = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, byte> OpeningPanels = new(StringComparer.OrdinalIgnoreCase);
    static readonly ConcurrentDictionary<string, CoreWebView2> PanelWebViews = new(StringComparer.OrdinalIgnoreCase);

    public static void AttachPanelWebView(string panelId, BlazorWebView blazorWebView)
    {
        blazorWebView.BlazorWebViewInitialized += (_, e) =>
        {
            var core = e.WebView.CoreWebView2;
            e.WebView.DefaultBackgroundColor = global::Windows.UI.Color.FromArgb(0, 0, 0, 0);
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            PanelWebViews[panelId] = core;
            WindowHostBridge.RaiseOpenWindowsChanged();
        };
    }

    public static void Attach(Microsoft.UI.Xaml.Window nativeWindow)
    {
        if (_mainWindow is not null)
        {
            // MAUI WindowRootView wires its AppTitleBar and ExtendsContentIntoTitleBar after HandlerChanged.
            // Re-apply zero-chrome settings without adding a duplicate Win32 subclass.
            ReapplyZeroChrome(nativeWindow);
            nativeWindow.DispatcherQueue.TryEnqueue(() => ReapplyZeroChrome(nativeWindow));
            return;
        }

        var (hwnd, appWin, presenter) = ConfigureZeroChrome(nativeWindow, out SubclassProc sub);
        nativeWindow.DispatcherQueue.TryEnqueue(() => ReapplyZeroChrome(nativeWindow));
        var workArea = DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd), DisplayAreaFallback.Primary)?.WorkArea
            ?? new RectInt32(0, 0, 1600, 900);

        if (!LayoutService.HasSavedOsLayout())
            LayoutService.ResetPanelsForWorkArea(workArea.X, workArea.Y, workArea.Width, workArea.Height, resetZones: false);

        var playerBox = LayoutService.GetPanel(LayoutService.PanelPlayer);
        ApplyBounds(appWin, playerBox, workArea);

        _mainWindow = new HostedWindow
        {
            PanelId = LayoutService.PanelPlayer,
            IsMain = true,
            Hwnd = hwnd,
            NativeWindow = nativeWindow,
            AppWin = appWin,
            Presenter = presenter,
            SubclassRef = sub
        };
        OpenWindows[LayoutService.PanelPlayer] = _mainWindow;

        EnableOsDrop(nativeWindow);
        WireBridge(nativeWindow);
        InitInteractionTimer(nativeWindow.DispatcherQueue);
        ApplyGlobalMediaKeys(hwnd, Settings.EnableGlobalMediaKeys.Value);
        ApplyWindowOpacity(hwnd, Settings.WindowOpacity.Value);
        WindowsSmtcService.Initialize(hwnd);
        WindowsTrayService.Initialize(
            hwnd,
            onToggleShow: () => nativeWindow.DispatcherQueue.TryEnqueue(ToggleTrayVisibilityInternal),
            onPlayPause: () => AudioEngine.TogglePlayPause(),
            onNext: () => _ = AudioEngine.NextAsync(),
            onPrev: () => _ = AudioEngine.PreviousAsync(),
            onStop: () => AudioEngine.Stop(),
            onExit: () => nativeWindow.DispatcherQueue.TryEnqueue(() => _mainWindow?.NativeWindow.Close()),
            isHidden: () => _hiddenToTray,
            isPlaying: () => AudioEngine.IsPlaying);

        nativeWindow.Closed += (_, _) =>
        {
            if (_closingAll) return;
            _closingAll = true;
            _interaction = null;
            _pointerDrag = null;
            _interactionTimer?.Stop();
            WindowsSmtcService.Dispose();
            WindowsTrayService.Dispose();
            SingleInstanceService.Shutdown();
            MyCoolPlayer.MainProject.Services.Debug.DebugApiServer.Stop();
            ApplyGlobalMediaKeys(hwnd, false);
            AudioEngine.PersistLastTrack();
            AudioEngine.Shutdown();
            try { RemoveWindowSubclass(hwnd, sub, 0x4D4350); } catch { }
            if (_taskbarList is not null)
            {
                try { Marshal.ReleaseComObject(_taskbarList); } catch { }
                _taskbarList = null;
            }
            foreach (var kv in OpenWindows.ToArray())
            {
                if (kv.Value.IsMain) continue;
                try
                {
                    if (kv.Value.SubclassRef is not null)
                        RemoveWindowSubclass(kv.Value.Hwnd, kv.Value.SubclassRef, 0x4D4350);
                    if (kv.Value.MauiWindow is not null)
                        Microsoft.Maui.Controls.Application.Current?.CloseWindow(kv.Value.MauiWindow);
                }
                catch (Exception ex)
                {
                    Log($"Secondary window close skipped for '{kv.Key}': {ex.Message}", isRun: IsLogEnabled);
                }
            }
            OpenWindows.Clear();
            OpeningPanels.Clear();
            PanelWebViews.Clear();
        };

        // Open visible desktop panel modules right after Player mounts
        nativeWindow.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            foreach (var p in LayoutService.Config.Panels.ToList())
            {
                if (p.Id.Equals(LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase)) continue;
                if (LayoutService.IsEphemeralPanel(p.Id)) continue;
                if (p.Visible)
                    OpenPanelWindowInternal(p.Id);
            }
            WindowHostBridge.RaiseOpenWindowsChanged();
        });
    }

    /// <summary>Strips 100% of Windows chrome, borders, caption, DWM rounding and non-client insets (UsefulNotification proven method).</summary>
    static unsafe (IntPtr Hwnd, AppWindow AppWin, OverlappedPresenter? Presenter) ConfigureZeroChrome(
        Microsoft.UI.Xaml.Window nativeWindow,
        out SubclassProc subclassDelegate)
    {
        IntPtr hwnd = WindowNative.GetWindowHandle(nativeWindow);
        WindowId windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        AppWindow appWin = AppWindow.GetFromWindowId(windowId);
        OverlappedPresenter? presenter = appWin.Presenter as OverlappedPresenter;

        subclassDelegate = (hWnd, msg, wParam, lParam, id, data) =>
        {
            // Zero non-client area: HTML owns 100% of the window rectangle down to the last pixel
            if (msg == WM_NCCALCSIZE) return IntPtr.Zero;
            if (msg == WM_ERASEBKGND) return new IntPtr(1);
            if (WindowsTrayService.HandleWindowMessage(hWnd, msg, wParam, lParam))
                return IntPtr.Zero;
            if (msg == WM_HOTKEY)
            {
                int hkId = wParam.ToInt32();
                switch (hkId)
                {
                    case HotkeyPlayPause: AudioEngine.TogglePlayPause(); break;
                    case HotkeyNext: _ = AudioEngine.NextAsync(); break;
                    case HotkeyPrev: _ = AudioEngine.PreviousAsync(); break;
                    case HotkeyStop: AudioEngine.Stop(); break;
                }
                return IntPtr.Zero;
            }
            if (msg == WM_STYLECHANGING && wParam.ToInt64() == GWL_STYLE)
            {
                STYLESTRUCT* change = (STYLESTRUCT*)lParam;
                change->styleNew = (change->styleNew & ~FrameStyles) | WS_POPUP;
            }
            return DefSubclassProc(hWnd, msg, wParam, lParam);
        };
        SetWindowSubclass(hwnd, subclassDelegate, 0x4D4350, 0);

        ApplyZeroChrome(nativeWindow, hwnd, appWin, presenter);

        string iconFile = Path.Combine(AppContext.BaseDirectory, "icon.ico");
        if (File.Exists(iconFile))
        {
            try { appWin.SetIcon(iconFile); }
            catch (Exception ex) { Log($"AppWindow.SetIcon failed: {ex.Message}", isRun: IsLogEnabled); }
        }
        return (hwnd, appWin, presenter);
    }

    /// <summary>Re-applies frameless styles and disables WinUI/MAUI title bar chrome without re-registering the subclass.</summary>
    static void ReapplyZeroChrome(Microsoft.UI.Xaml.Window nativeWindow)
    {
        IntPtr hwnd = WindowNative.GetWindowHandle(nativeWindow);
        if (hwnd == IntPtr.Zero) return;
        WindowId windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        AppWindow appWin = AppWindow.GetFromWindowId(windowId);
        ApplyZeroChrome(nativeWindow, hwnd, appWin, appWin.Presenter as OverlappedPresenter);
    }

    /// <summary>Applies frameless WS_POPUP styles, disables ExtendsContentIntoTitleBar so DesktopChildSiteBridge starts at y=0, and hides MAUI's XAML title bar.</summary>
    static void ApplyZeroChrome(
        Microsoft.UI.Xaml.Window nativeWindow,
        IntPtr hwnd,
        AppWindow appWin,
        OverlappedPresenter? presenter)
    {
        nativeWindow.SystemBackdrop = null;
        // Keeping ExtendsContentIntoTitleBar = false prevents WinUI 3 from offsetting DesktopChildSiteBridge by y=1 (the 1px top white line).
        if (nativeWindow.ExtendsContentIntoTitleBar)
        {
            nativeWindow.SetTitleBar(null);
            nativeWindow.ExtendsContentIntoTitleBar = false;
        }
        if (appWin.TitleBar.ExtendsContentIntoTitleBar)
            appWin.TitleBar.ExtendsContentIntoTitleBar = false;

        if (presenter is not null)
        {
            presenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
            presenter.IsResizable = false; // Handled cleanly via HTML 8-edge delta interaction with zero Win32 border insets
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = true;
        }

        uint style = unchecked((uint)GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64());
        SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(unchecked((long)((style & ~FrameStyles) | WS_POPUP))));

        uint exStyle = unchecked((uint)GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64());
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(unchecked((long)(exStyle & ~EdgeStyles))));

        int ncrp = DWMNCRP_DISABLED;
        try { DwmSetWindowAttribute(hwnd, DWMWA_NCRENDERING_POLICY, ref ncrp, sizeof(int)); }
        catch (Exception ex) { Log($"DWM non-client policy skipped: {ex.Message}", isRun: IsLogEnabled); }

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            int corner = DWMWCP_DONOTROUND;
            try { DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int)); }
            catch (Exception ex) { Log($"DWM corner preference skipped: {ex.Message}", isRun: IsLogEnabled); }

            int borderNone = DWMWA_COLOR_NONE;
            try { DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderNone, sizeof(int)); }
            catch (Exception ex) { Log($"DWM border color skipped: {ex.Message}", isRun: IsLogEnabled); }
        }

        CollapseMauiTitleBar(nativeWindow);
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_FRAMECHANGED | SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>Collapses MAUI's internal WindowRootView AppTitleBar elements if present in the XAML visual tree.</summary>
    static void CollapseMauiTitleBar(Microsoft.UI.Xaml.Window nativeWindow)
    {
        if (nativeWindow.Content is not DependencyObject root) return;
        CollapseTitleBarVisuals(root);
        if (root is FrameworkElement fe && !fe.IsLoaded)
        {
            void OnLoaded(object sender, RoutedEventArgs e)
            {
                fe.Loaded -= OnLoaded;
                CollapseTitleBarVisuals(fe);
                nativeWindow.ExtendsContentIntoTitleBar = false;
            }
            fe.Loaded += OnLoaded;
        }
    }

    static void CollapseTitleBarVisuals(DependencyObject node)
    {
        if (node is FrameworkElement fe &&
            (fe.Name.Equals("AppTitleBarContainer", StringComparison.Ordinal) ||
             fe.Name.Equals("AppTitleBar", StringComparison.Ordinal) ||
             fe.Name.Equals("AppTitleBarContentControl", StringComparison.Ordinal)))
        {
            fe.Visibility = XamlVisibility.Collapsed;
            fe.Height = 0;
            fe.MinHeight = 0;
            return;
        }

        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
            CollapseTitleBarVisuals(VisualTreeHelper.GetChild(node, i));
    }

    static void ApplyGlobalMediaKeys(IntPtr hwnd, bool enable)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            UnregisterHotKey(hwnd, HotkeyPlayPause);
            UnregisterHotKey(hwnd, HotkeyNext);
            UnregisterHotKey(hwnd, HotkeyPrev);
            UnregisterHotKey(hwnd, HotkeyStop);
            if (!enable) return;
            RegisterHotKey(hwnd, HotkeyPlayPause, MOD_NOREPEAT, VK_MEDIA_PLAY_PAUSE);
            RegisterHotKey(hwnd, HotkeyNext, MOD_NOREPEAT, VK_MEDIA_NEXT_TRACK);
            RegisterHotKey(hwnd, HotkeyPrev, MOD_NOREPEAT, VK_MEDIA_PREV_TRACK);
            RegisterHotKey(hwnd, HotkeyStop, MOD_NOREPEAT, VK_MEDIA_STOP);
        }
        catch (Exception ex)
        {
            Log($"Global media hotkey setup failed: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    static void ApplyBounds(AppWindow appWin, PanelBoxLayout box, RectInt32 workArea)
    {
        int w = Math.Clamp((int)box.Width, 260, Math.Max(400, workArea.Width - 20));
        int h = Math.Clamp((int)box.Height, 160, Math.Max(300, workArea.Height - 20));
        int x = Math.Clamp((int)box.X, workArea.X - w + 80, workArea.X + workArea.Width - 80);
        int y = Math.Clamp((int)box.Y, workArea.Y, workArea.Y + workArea.Height - 60);
        appWin.MoveAndResize(new RectInt32(x, y, w, h));
    }

    #region Delta Move, 8-Edge Resize & Atomic DeferWindowPos Magnetic Group Drag
    static void InitInteractionTimer(DispatcherQueue queue)
    {
        _interactionTimer = queue.CreateTimer();
        _interactionTimer.Interval = TimeSpan.FromMilliseconds(8); // ~125Hz ultra-smooth pointer tracking
        _interactionTimer.IsRepeating = true;
        _interactionTimer.Tick += (_, _) => TickInteraction();
    }

    static void BeginInteraction(string panelId, uint hit)
    {
        if (!OpenWindows.TryGetValue(panelId, out var target)) return;
        if (!GetCursorPos(out POINT cursor)) return;

        var pos = target.AppWin.Position;
        var sz = target.AppWin.Size;
        var orig = new RectInt32(pos.X, pos.Y, sz.Width, sz.Height);

        // Magnetic group drag: dragging the main Player (without holding Alt) moves all docked sibling windows atomically!
        bool altHeld = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
        List<(HostedWindow Win, RectInt32 Orig)> group =
            (hit == WindowHostBridge.HitCaption && target.IsMain && !altHeld)
                ? CollectDockedGroup(target)
                : [(target, orig)];

        _interaction = new ActiveInteraction
        {
            Target = target,
            Hit = hit,
            StartCursor = cursor,
            LastCursor = cursor,
            OrigBounds = orig,
            GroupMembers = group
        };
        _interactionTimer?.Start();
    }

    static void EndInteraction()
    {
        if (_interaction is null) return;
        var finished = _interaction;
        _interaction = null;
        _interactionTimer?.Stop();

        // Persist final bounds for every moved/resized window in one clean pass
        foreach (var (win, _) in finished.GroupMembers)
        {
            var p = win.AppWin.Position;
            var s = win.AppWin.Size;
            int persistedH = (win.IsMain && WindowHostBridge.IsPlayerShadeMode)
                ? Math.Max(220, _expandedPlayerHeight)
                : s.Height;
            LayoutService.UpdatePanelBounds(win.PanelId, p.X, p.Y, s.Width, persistedH, save: false);
        }
        LayoutService.Save();
    }

    static void TickInteraction()
    {
        if (_pointerDrag is not null)
        {
            TickPointerDrag();
            return;
        }

        if (_interaction is not { } act)
        {
            _interactionTimer?.Stop();
            return;
        }

        if ((GetAsyncKeyState(VK_LBUTTON) & 0x8000) == 0)
        {
            EndInteraction();
            return;
        }

        if (!GetCursorPos(out POINT cursor)) return;
        if (cursor.X == act.LastCursor.X && cursor.Y == act.LastCursor.Y) return;
        act.LastCursor = cursor;

        int dx = cursor.X - act.StartCursor.X;
        int dy = cursor.Y - act.StartCursor.Y;

        if (act.Hit == WindowHostBridge.HitCaption)
        {
            if (act.GroupMembers.Count > 1)
            {
                // Atomic single-frame Win32 DeferWindowPos movement for all docked windows
                IntPtr hdwp = BeginDeferWindowPos(act.GroupMembers.Count);
                if (hdwp != IntPtr.Zero)
                {
                    foreach (var (win, orig) in act.GroupMembers)
                    {
                        hdwp = DeferWindowPos(
                            hdwp, win.Hwnd, IntPtr.Zero,
                            orig.X + dx, orig.Y + dy, orig.Width, orig.Height,
                            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                        if (hdwp == IntPtr.Zero) break;
                    }
                    if (hdwp != IntPtr.Zero) EndDeferWindowPos(hdwp);
                }
            }
            else
            {
                // Single-panel drag with Winamp magnetic edge snapping to sibling windows
                int nx = act.OrigBounds.X + dx;
                int ny = act.OrigBounds.Y + dy;
                ApplyMagneticSnap(act.Target.PanelId, ref nx, ref ny, act.OrigBounds.Width, act.OrigBounds.Height);
                SetWindowPos(act.Target.Hwnd, IntPtr.Zero, nx, ny, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            }
            return;
        }

        // 8-direction delta resize (ShowPicOnly / UsefulNotification style)
        bool left = act.Hit is WindowHostBridge.HitLeft or WindowHostBridge.HitTopLeft or WindowHostBridge.HitBottomLeft;
        bool right = act.Hit is WindowHostBridge.HitRight or WindowHostBridge.HitTopRight or WindowHostBridge.HitBottomRight;
        bool top = act.Hit is WindowHostBridge.HitTop or WindowHostBridge.HitTopLeft or WindowHostBridge.HitTopRight;
        bool bottom = act.Hit is WindowHostBridge.HitBottom or WindowHostBridge.HitBottomLeft or WindowHostBridge.HitBottomRight;

        int minW = act.Target.PanelId == LayoutService.PanelPlayer ? 620 : 250;
        int minH = act.Target.PanelId == LayoutService.PanelPlayer ? 220 : 180;

        int newW = Math.Max(minW, act.OrigBounds.Width + (right ? dx : left ? -dx : 0));
        int newH = Math.Max(minH, act.OrigBounds.Height + (bottom ? dy : top ? -dy : 0));
        int newX = left ? (act.OrigBounds.X + act.OrigBounds.Width - newW) : act.OrigBounds.X;
        int newY = top ? (act.OrigBounds.Y + act.OrigBounds.Height - newH) : act.OrigBounds.Y;

        SetWindowPos(act.Target.Hwnd, IntPtr.Zero, newX, newY, newW, newH, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>BFS traversal finding all open panels magnetically docked (edge distance <= 16px) to the dragged anchor.</summary>
    static List<(HostedWindow Win, RectInt32 Orig)> CollectDockedGroup(HostedWindow anchor)
    {
        var all = OpenWindows.Values.Select(w => (Win: w, Rect: new RectInt32(w.AppWin.Position.X, w.AppWin.Position.Y, w.AppWin.Size.Width, w.AppWin.Size.Height))).ToList();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { anchor.PanelId };
        var result = new List<(HostedWindow Win, RectInt32 Orig)>();
        var queue = new Queue<(HostedWindow Win, RectInt32 Rect)>();

        var anchorEntry = all.First(a => a.Win.PanelId.Equals(anchor.PanelId, StringComparison.OrdinalIgnoreCase));
        result.Add(anchorEntry);
        queue.Enqueue(anchorEntry);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var cand in all)
            {
                if (visited.Contains(cand.Win.PanelId)) continue;
                if (AreAdjacentOrDocked(cur.Rect, cand.Rect))
                {
                    visited.Add(cand.Win.PanelId);
                    result.Add(cand);
                    queue.Enqueue(cand);
                }
            }
        }
        return result;
    }

    static bool AreAdjacentOrDocked(RectInt32 a, RectInt32 b)
    {
        int aRight = a.X + a.Width, aBottom = a.Y + a.Height;
        int bRight = b.X + b.Width, bBottom = b.Y + b.Height;

        bool horizOverlap = Math.Min(aRight, bRight) - Math.Max(a.X, b.X) >= -GroupAttachThreshold;
        bool vertOverlap = Math.Min(aBottom, bBottom) - Math.Max(a.Y, b.Y) >= -GroupAttachThreshold;

        bool touchVert = horizOverlap && (Math.Abs(aBottom - b.Y) <= GroupAttachThreshold || Math.Abs(bBottom - a.Y) <= GroupAttachThreshold);
        bool touchHoriz = vertOverlap && (Math.Abs(aRight - b.X) <= GroupAttachThreshold || Math.Abs(bRight - a.X) <= GroupAttachThreshold);
        return touchVert || touchHoriz;
    }

    static void ApplyMagneticSnap(string movingId, ref int nx, ref int ny, int w, int h)
    {
        int bestXDist = SnapThreshold + 1;
        int bestX = nx;
        int bestYDist = SnapThreshold + 1;
        int bestY = ny;

        foreach (var other in OpenWindows.Values)
        {
            if (other.PanelId.Equals(movingId, StringComparison.OrdinalIgnoreCase)) continue;
            if (!IsWindowVisible(other.Hwnd)) continue;
            var op = other.AppWin.Position;
            var os = other.AppWin.Size;

            bool nearVert = Math.Min(ny + h, op.Y + os.Height) - Math.Max(ny, op.Y) >= -SnapThreshold * 3;
            bool nearHoriz = Math.Min(nx + w, op.X + os.Width) - Math.Max(nx, op.X) >= -SnapThreshold * 3;

            if (nearVert)
            {
                TrySnapCandidate(nx, op.X + os.Width + SnapGap, ref bestXDist, ref bestX);
                TrySnapCandidate(nx, op.X - w - SnapGap, ref bestXDist, ref bestX);
                TrySnapCandidate(nx, op.X, ref bestXDist, ref bestX);
                TrySnapCandidate(nx, op.X + os.Width - w, ref bestXDist, ref bestX);
            }
            if (nearHoriz)
            {
                TrySnapCandidate(ny, op.Y + os.Height + SnapGap, ref bestYDist, ref bestY);
                TrySnapCandidate(ny, op.Y - h - SnapGap, ref bestYDist, ref bestY);
                TrySnapCandidate(ny, op.Y, ref bestYDist, ref bestY);
                TrySnapCandidate(ny, op.Y + os.Height - h, ref bestYDist, ref bestY);
            }
        }

        nx = bestX;
        ny = bestY;
    }

    static void TrySnapCandidate(int current, int candidate, ref int bestDist, ref int bestValue)
    {
        int dist = Math.Abs(current - candidate);
        if (dist < bestDist)
        {
            bestDist = dist;
            bestValue = candidate;
        }
    }

    static void MovePanelByDeltaInternal(string panelId, int dx, int dy, bool groupDrag)
    {
        if (!OpenWindows.TryGetValue(panelId, out var target)) return;
        var members = groupDrag
            ? CollectDockedGroup(target)
            : [(target, new RectInt32(target.AppWin.Position.X, target.AppWin.Position.Y, target.AppWin.Size.Width, target.AppWin.Size.Height))];

        IntPtr hdwp = BeginDeferWindowPos(members.Count);
        if (hdwp != IntPtr.Zero)
        {
            foreach (var (win, orig) in members)
            {
                hdwp = DeferWindowPos(hdwp, win.Hwnd, IntPtr.Zero, orig.X + dx, orig.Y + dy, orig.Width, orig.Height, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                if (hdwp == IntPtr.Zero) break;
                int persistedH = (win.IsMain && WindowHostBridge.IsPlayerShadeMode)
                    ? Math.Max(220, _expandedPlayerHeight)
                    : orig.Height;
                LayoutService.UpdatePanelBounds(win.PanelId, orig.X + dx, orig.Y + dy, orig.Width, persistedH, save: false);
            }
            if (hdwp != IntPtr.Zero) EndDeferWindowPos(hdwp);
            LayoutService.Save();
        }
    }

    #region Pointer-Driven Cross-Window Drag & Drop (Works on Buttons + Across All WS_POPUP Windows)
    static void StartPointerDrag(CrossWindowDragPayload payload)
    {
        _interaction = null;
        _pointerDrag = new ActivePointerDrag { Payload = payload };
        _interactionTimer?.Start();
    }

    static void TickPointerDrag()
    {
        if (_pointerDrag is not { } drag) return;

        bool altHeld = (GetAsyncKeyState(VK_MENU) & 0x8000) != 0;
        drag.IsCopy = altHeld || LayoutService.CloneDragMode;

        if ((GetAsyncKeyState(VK_LBUTTON) & 0x8000) == 0)
        {
            _pointerDrag = null;
            _interactionTimer?.Stop();
            ApplyPointerDrop(drag.Payload, drag.TargetKind, drag.TargetId, drag.TargetIndex, drag.IsCopy);
            ClearAllDragIndicators();
            return;
        }

        if (drag.InspectInFlight || !GetCursorPos(out POINT pt)) return;
        if (pt.X == drag.LastCursorX && pt.Y == drag.LastCursorY) return;
        drag.LastCursorX = pt.X;
        drag.LastCursorY = pt.Y;

        HostedWindow? hover = FindWindowAtPoint(pt.X, pt.Y);
        if (hover is null)
        {
            if (drag.LastHoverPanel is not null)
            {
                ClearPanelDragIndicator(drag.LastHoverPanel);
                drag.LastHoverPanel = null;
            }
            drag.TargetKind = string.Empty;
            drag.TargetId = string.Empty;
            drag.TargetIndex = -1;
            return;
        }

        if (drag.LastHoverPanel is not null && !drag.LastHoverPanel.Equals(hover.PanelId, StringComparison.OrdinalIgnoreCase))
            ClearPanelDragIndicator(drag.LastHoverPanel);
        drag.LastHoverPanel = hover.PanelId;

        GetWindowRect(hover.Hwnd, out RECT wr);
        uint dpi = GetDpiForWindow(hover.Hwnd);
        double scale = dpi > 0 ? dpi / 96.0 : 1.0;
        double cssX = (pt.X - wr.Left) / scale;
        double cssY = (pt.Y - wr.Top) / scale;

        drag.InspectInFlight = true;
        _ = InspectPanelTargetAsync(drag, hover.PanelId, cssX, cssY);
    }

    static HostedWindow? FindWindowAtPoint(int screenX, int screenY)
    {
        // Prefer secondary/tool windows over main player when overlapping
        HostedWindow? mainHit = null;
        foreach (var hw in OpenWindows.Values)
        {
            if (!IsWindowVisible(hw.Hwnd)) continue;
            if (!GetWindowRect(hw.Hwnd, out RECT r)) continue;
            if (screenX >= r.Left && screenX <= r.Right && screenY >= r.Top && screenY <= r.Bottom)
            {
                if (!hw.IsMain) return hw;
                mainHit = hw;
            }
        }
        return mainHit;
    }

    static async Task InspectPanelTargetAsync(ActivePointerDrag drag, string panelId, double cssX, double cssY)
    {
        try
        {
            var (kind, id, idx) = await RunInspectJsAsync(panelId, cssX, cssY, drag.Payload.Kind, drag.IsCopy, drag.Payload.DisplayLabel);
            if (_pointerDrag == drag)
            {
                drag.TargetKind = kind;
                drag.TargetId = id;
                drag.TargetIndex = idx;
            }
        }
        catch (Exception ex)
        {
            Log($"InspectPanelTargetAsync failed for '{panelId}': {ex.Message}", isRun: IsLogEnabled);
        }
        finally
        {
            drag.InspectInFlight = false;
        }
    }

    static async Task<(string TargetKind, string TargetId, int TargetIndex)> RunInspectJsAsync(
        string panelId, double cssX, double cssY, string payloadKind, bool isCopy, string label)
    {
        if (!OpenWindows.TryGetValue(panelId, out var hw)) return ("", "", -1);
        string js = FormattableString.Invariant(
            $"window.mcpDnd ? window.mcpDnd.inspectAt({cssX:F1}, {cssY:F1}, {JsonSerializer.Serialize(payloadKind)}, {(isCopy ? "true" : "false")}, {JsonSerializer.Serialize(label)}) : ''");

        string? raw = await RunOnUiAsync(hw.NativeWindow, async () =>
        {
            if (!PanelWebViews.TryGetValue(panelId, out var core)) return (string?)null;
            return await core.ExecuteScriptAsync(js);
        });

        if (string.IsNullOrWhiteSpace(raw)) return ("", "", -1);
        try
        {
            string? unescaped = JsonSerializer.Deserialize<string>(raw);
            if (string.IsNullOrWhiteSpace(unescaped)) return ("", "", -1);
            using var doc = JsonDocument.Parse(unescaped);
            var root = doc.RootElement;
            return (
                root.TryGetProperty("targetKind", out var tk) ? tk.GetString() ?? "" : "",
                root.TryGetProperty("targetId", out var ti) ? ti.GetString() ?? "" : "",
                root.TryGetProperty("targetIndex", out var tx) ? tx.GetInt32() : -1);
        }
        catch
        {
            return ("", "", -1);
        }
    }

    static string ApplyPointerDrop(CrossWindowDragPayload payload, string targetKind, string targetId, int targetIndex, bool copy)
    {
        if (string.IsNullOrEmpty(targetKind)) return "NO_TARGET";

        if (payload.Kind == "btn" && targetKind == "zone")
        {
            LayoutService.MoveOrCloneButton(payload.Zone, payload.InstanceId, targetId, targetIndex, copy);
            return copy ? $"BTN_CLONED:{payload.ActionId}->{targetId}[{targetIndex}]" : $"BTN_MOVED:{payload.ActionId}->{targetId}[{targetIndex}]";
        }
        if (payload.Kind == "track" && targetKind == "playlist-add")
        {
            var targetPl = PlaylistService.Playlists.FirstOrDefault(p => p.Id == targetId);
            if (targetPl is not null && !string.IsNullOrWhiteSpace(payload.FilePath))
            {
                var multi = PlaylistService.SelectedTracks;
                bool draggedIsInSelection = multi.Count > 1 &&
                    multi.Any(t => string.Equals(t.FilePath, payload.FilePath, StringComparison.OrdinalIgnoreCase));
                if (draggedIsInSelection)
                {
                    int count = PlaylistService.AddTracks(targetPl, multi.ToList());
                    return $"TRACKS_ADDED:{count}->{targetPl.Name}";
                }
                bool added = PlaylistService.AddTrack(targetPl, TrackItem.FromFilePath(payload.FilePath));
                return added ? $"TRACK_ADDED->{targetPl.Name}" : $"TRACK_EXISTS->{targetPl.Name}";
            }
        }
        if (payload.Kind == "track" && targetKind == "track-reorder")
        {
            var pl = PlaylistService.ActivePlaylist;
            if (pl is not null)
            {
                int dst = payload.Index < targetIndex ? targetIndex - 1 : targetIndex;
                PlaylistService.MoveTrack(pl, payload.Index, dst);
                return $"TRACK_REORDERED:{payload.Index}->{dst}";
            }
        }
        if (payload.Kind == "playlist" && targetKind == "playlist-reorder")
        {
            PlaylistService.MovePlaylist(payload.Index, targetIndex);
            return $"PLAYLIST_REORDERED:{payload.Index}->{targetIndex}";
        }
        return "UNHANDLED";
    }

    static void ClearPanelDragIndicator(string panelId)
    {
        if (!OpenWindows.TryGetValue(panelId, out var hw)) return;
        hw.NativeWindow.DispatcherQueue.TryEnqueue(async () =>
        {
            if (PanelWebViews.TryGetValue(panelId, out var core))
            {
                try { await core.ExecuteScriptAsync("window.mcpDnd && window.mcpDnd.clearDrag()"); }
                catch (Exception ex) { Log($"clearDrag script skipped for '{panelId}': {ex.Message}", isRun: IsLogEnabled); }
            }
        });
    }

    static void ClearAllDragIndicators()
    {
        foreach (string id in OpenWindows.Keys.ToList())
            ClearPanelDragIndicator(id);
    }

    static async Task<string> SimulateCrossWindowDropInternalAsync(
        CrossWindowDragPayload payload, string targetPanel, double cssX, double cssY, bool copy)
    {
        var (kind, id, idx) = await RunInspectJsAsync(targetPanel, cssX, cssY, payload.Kind, copy, payload.DisplayLabel);
        string outcome = ApplyPointerDrop(payload, kind, id, idx, copy);
        ClearAllDragIndicators();
        return outcome;
    }
    #endregion
    #endregion

    static void EnableOsDrop(Microsoft.UI.Xaml.Window nativeWindow)
    {
        if (nativeWindow.Content is not UIElement rootElement) return;
        rootElement.AllowDrop = true;
        rootElement.DragOver += (_, args) =>
        {
            if (args.DataView.Contains(StandardDataFormats.StorageItems))
                args.AcceptedOperation = global::Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
        };
        rootElement.Drop += async (_, args) =>
        {
            try
            {
                if (!args.DataView.Contains(StandardDataFormats.StorageItems)) return;
                var items = await args.DataView.GetStorageItemsAsync();
                string[] paths = items.Select(i => i.Path).Where(p => !string.IsNullOrWhiteSpace(p)).ToArray();
                WindowHostBridge.RaiseNativeFilesDropped(paths);
            }
            catch (Exception ex)
            {
                Log($"OS file drop failed: {ex.Message}", isRun: IsLogEnabled);
            }
        };
    }

    static void WireBridge(Microsoft.UI.Xaml.Window mainNative)
    {
        WindowHostBridge.OpenPanelWindow = panelId =>
            mainNative.DispatcherQueue.TryEnqueue(() => OpenPanelWindowInternal(panelId));

        WindowHostBridge.ClosePanelWindow = panelId =>
            mainNative.DispatcherQueue.TryEnqueue(() => ClosePanelWindowInternal(panelId));

        WindowHostBridge.TogglePanelWindow = panelId =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (OpenWindows.ContainsKey(panelId)) ClosePanelWindowInternal(panelId);
                else OpenPanelWindowInternal(panelId);
            });

        WindowHostBridge.IsPanelWindowOpen = panelId => OpenWindows.ContainsKey(panelId);

        WindowHostBridge.BeginPanelInteraction = (panelId, hit) =>
            mainNative.DispatcherQueue.TryEnqueue(() => BeginInteraction(panelId, hit));

        WindowHostBridge.EndPanelInteraction = () =>
            mainNative.DispatcherQueue.TryEnqueue(EndInteraction);

        WindowHostBridge.MovePanelByDelta = (panelId, dx, dy, group) =>
            mainNative.DispatcherQueue.TryEnqueue(() => MovePanelByDeltaInternal(panelId, dx, dy, group));

        WindowHostBridge.BeginCrossWindowDrag = payload =>
            mainNative.DispatcherQueue.TryEnqueue(() => StartPointerDrag(payload));

        WindowHostBridge.SimulateCrossWindowDropAsync = SimulateCrossWindowDropInternalAsync;

        WindowHostBridge.MinimizeAllWindows = () =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (Settings.MinimizeToTray.Value)
                {
                    HideToTrayInternal();
                    return;
                }
                foreach (var hw in OpenWindows.Values)
                    hw.Presenter?.Minimize();
            });

        WindowHostBridge.HideToTray = () =>
            mainNative.DispatcherQueue.TryEnqueue(HideToTrayInternal);

        WindowHostBridge.RestoreFromTray = () =>
            mainNative.DispatcherQueue.TryEnqueue(RestoreFromTrayInternal);

        WindowHostBridge.IsHiddenToTray = () => _hiddenToTray;
        WindowHostBridge.IsTrayIconActive = () => WindowsTrayService.IsActive;
        WindowHostBridge.IsSmtcActive = () => WindowsSmtcService.IsActive;
        WindowHostBridge.UpdateMediaSessionMetadata = (title, artist, state) =>
            mainNative.DispatcherQueue.TryEnqueue(() => WindowsSmtcService.UpdateMetadata(title, artist, state));
        WindowHostBridge.UpdateMediaSessionThumbnail = bytes =>
            mainNative.DispatcherQueue.TryEnqueue(() => _ = WindowsSmtcService.UpdateThumbnailAsync(bytes));

        WindowHostBridge.CloseAllWindows = () =>
            mainNative.DispatcherQueue.TryEnqueue(() => _mainWindow?.NativeWindow.Close());

        WindowHostBridge.ArrangeDefaultWindows = () =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (_mainWindow is null) return;
                var workArea = DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_mainWindow.Hwnd), DisplayAreaFallback.Primary)?.WorkArea
                    ?? new RectInt32(0, 0, 1600, 900);
                LayoutService.ResetPanelsForWorkArea(workArea.X, workArea.Y, workArea.Width, workArea.Height, resetZones: false);
                foreach (var hw in OpenWindows.Values)
                {
                    if (LayoutService.IsEphemeralPanel(hw.PanelId)) continue;
                    ApplyBounds(hw.AppWin, LayoutService.GetPanel(hw.PanelId), workArea);
                }
            });

        WindowHostBridge.SetAlwaysOnTopAll = top =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                foreach (var hw in OpenWindows.Values)
                {
                    if (hw.Presenter is not null) hw.Presenter.IsAlwaysOnTop = top;
                }
            });

        WindowHostBridge.TogglePlayerShadeMode = () =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (_mainWindow is null) return;
                var pos = _mainWindow.AppWin.Position;
                var sz = _mainWindow.AppWin.Size;
                if (!WindowHostBridge.IsPlayerShadeMode)
                {
                    if (sz.Height > ShadePlayerHeight + 20) _expandedPlayerHeight = sz.Height;
                    WindowHostBridge.IsPlayerShadeMode = true;
                    _mainWindow.AppWin.MoveAndResize(new RectInt32(pos.X, pos.Y, sz.Width, ShadePlayerHeight));
                }
                else
                {
                    WindowHostBridge.IsPlayerShadeMode = false;
                    int restoreH = Math.Max(220, _expandedPlayerHeight);
                    _mainWindow.AppWin.MoveAndResize(new RectInt32(pos.X, pos.Y, sz.Width, restoreH));
                }
                WindowHostBridge.RaiseOpenWindowsChanged();
            });

        WindowHostBridge.ApplySavedLayoutToWindows = () =>
            Microsoft.Maui.Controls.Application.Current?.Dispatcher.Dispatch(() =>
            {
                if (_mainWindow is null) return;
                var workArea = DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_mainWindow.Hwnd), DisplayAreaFallback.Primary)?.WorkArea
                    ?? new RectInt32(0, 0, 1600, 900);
                foreach (var p in LayoutService.Config.Panels.ToList())
                {
                    if (p.Id.Equals(LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase))
                    {
                        WindowHostBridge.IsPlayerShadeMode = false;
                        ApplyBounds(_mainWindow.AppWin, p, workArea);
                        continue;
                    }
                    if (LayoutService.IsEphemeralPanel(p.Id)) continue;
                    if (p.Visible)
                    {
                        if (!OpenWindows.ContainsKey(p.Id)) OpenPanelWindowInternal(p.Id);
                        else ApplyBounds(OpenWindows[p.Id].AppWin, p, workArea);
                    }
                    else if (OpenWindows.ContainsKey(p.Id))
                    {
                        ClosePanelWindowInternal(p.Id);
                    }
                }
                WindowHostBridge.RaiseOpenWindowsChanged();
            });

        WindowHostBridge.SetGlobalMediaKeysEnabled = enabled =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (_mainWindow is not null) ApplyGlobalMediaKeys(_mainWindow.Hwnd, enabled);
            });

        WindowHostBridge.SetWindowOpacityAll = pct =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                foreach (var hw in OpenWindows.Values)
                    ApplyWindowOpacity(hw.Hwnd, pct);
            });

        WindowHostBridge.BringAllToFront = () =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (_hiddenToTray)
                {
                    RestoreFromTrayInternal();
                    return;
                }
                foreach (var hw in OpenWindows.Values)
                {
                    if (hw.Presenter?.State == OverlappedPresenterState.Minimized)
                        hw.Presenter.Restore();
                }
                _mainWindow?.NativeWindow.Activate();
            });

        WindowHostBridge.UpdateTaskbarStatus = (title, ratio, state) =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (_mainWindow is null || _mainWindow.Hwnd == IntPtr.Zero) return;
                if (!string.Equals(_lastTaskbarTitle, title, StringComparison.Ordinal))
                {
                    _lastTaskbarTitle = title;
                    try { SetWindowTextW(_mainWindow.Hwnd, title); }
                    catch (Exception ex) { Log($"SetWindowTextW failed: {ex.Message}", isRun: IsLogEnabled); }
                    try { WindowsTrayService.UpdateTooltip(title); }
                    catch (Exception ex) { Log($"Tray tooltip update failed: {ex.Message}", isRun: IsLogEnabled); }
                }
                EnsureTaskbarList();
                if (_taskbarList is null) return;
                try
                {
                    // TBPF_NOPROGRESS = 0x0, TBPF_NORMAL = 0x2, TBPF_PAUSED = 0x8
                    int tbp = state == 1 ? 0x2 : (state == 2 ? 0x8 : 0x0);
                    _taskbarList.SetProgressState(_mainWindow.Hwnd, tbp);
                    if (state is 1 or 2)
                        _taskbarList.SetProgressValue(_mainWindow.Hwnd, (ulong)Math.Clamp(ratio * 1000.0, 0, 1000), 1000);
                }
                catch (Exception ex)
                {
                    Log($"Taskbar progress update failed: {ex.Message}", isRun: IsLogEnabled);
                }
            });

        WindowHostBridge.OpenInExplorer = path =>
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try
            {
                string arg = Directory.Exists(path)
                    ? $"\"{path}\""
                    : File.Exists(path)
                        ? $"/select,\"{path}\""
                        : $"\"{Path.GetDirectoryName(path) ?? path}\"";
                Process.Start(new ProcessStartInfo("explorer.exe", arg) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log($"OpenInExplorer failed for '{path}': {ex.Message}", isRun: IsLogEnabled);
            }
        };

        WindowHostBridge.CopyTextToClipboard = text =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                try
                {
                    var dp = new global::Windows.ApplicationModel.DataTransfer.DataPackage();
                    dp.SetText(text ?? string.Empty);
                    global::Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(dp);
                }
                catch (Exception ex)
                {
                    Log($"Clipboard write failed: {ex.Message}", isRun: IsLogEnabled);
                }
            });

        WindowHostBridge.ReadClipboardTextAsync = () =>
        {
            var tcs = new TaskCompletionSource<string>();
            bool queued = mainNative.DispatcherQueue.TryEnqueue(async () =>
            {
                try
                {
                    var content = global::Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
                    if (content.Contains(global::Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
                        tcs.TrySetResult(await content.GetTextAsync());
                    else
                        tcs.TrySetResult(string.Empty);
                }
                catch { tcs.TrySetResult(string.Empty); }
            });
            if (!queued) tcs.TrySetResult(string.Empty);
            return tcs.Task;
        };

        WindowHostBridge.ReadClipboardPathsAsync = () =>
        {
            var tcs = new TaskCompletionSource<string[]>();
            bool queued = mainNative.DispatcherQueue.TryEnqueue(async () =>
            {
                try
                {
                    var content = global::Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
                    List<string> paths = [];
                    if (content.Contains(global::Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
                    {
                        var items = await content.GetStorageItemsAsync();
                        foreach (var item in items)
                        {
                            if (!string.IsNullOrWhiteSpace(item.Path))
                                paths.Add(item.Path);
                        }
                    }
                    else if (content.Contains(global::Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
                    {
                        string raw = await content.GetTextAsync();
                        foreach (string line in raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                        {
                            string cleaned = line.Trim();
                            if (cleaned.Length == 0 || cleaned.StartsWith('#')) continue;
                            int dplIdx = cleaned.IndexOf("*file*", StringComparison.OrdinalIgnoreCase);
                            if (dplIdx >= 0) cleaned = cleaned[(dplIdx + 6)..].Trim();
                            cleaned = cleaned.Trim('"', '\'');
                            if (cleaned.StartsWith("file://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(cleaned, UriKind.Absolute, out var uri) && uri.IsFile)
                                cleaned = uri.LocalPath;
                            if (cleaned.Length >= 3 && (File.Exists(cleaned) || Directory.Exists(cleaned)))
                                paths.Add(cleaned);
                        }
                    }
                    tcs.TrySetResult(paths.ToArray());
                }
                catch
                {
                    tcs.TrySetResult([]);
                }
            });
            if (!queued) tcs.TrySetResult([]);
            return tcs.Task;
        };

        WindowHostBridge.GetOpenWindowsInfo = () =>
            OpenWindows.Values.Select(hw =>
            {
                GetWindowRect(hw.Hwnd, out RECT wr);
                GetClientRect(hw.Hwnd, out RECT cr);
                uint st = unchecked((uint)GetWindowLongPtr(hw.Hwnd, GWL_STYLE).ToInt64());
                bool isBorderlessPopup = (st & WS_POPUP) != 0 && (st & (WS_CAPTION | WS_THICKFRAME)) == 0;
                return new OpenPanelWindowInfo(
                    hw.PanelId,
                    wr.Left,
                    wr.Top,
                    wr.Right - wr.Left,
                    wr.Bottom - wr.Top,
                    cr.Right - cr.Left,
                    cr.Bottom - cr.Top,
                    hw.IsMain,
                    PanelWebViews.ContainsKey(hw.PanelId),
                    isBorderlessPopup);
            }).ToArray();

        WindowHostBridge.CapturePanelScreenshotAsync = (panelId, pngPath) =>
        {
            string targetId = string.IsNullOrWhiteSpace(panelId) ? LayoutService.PanelPlayer : panelId;
            if (!OpenWindows.TryGetValue(targetId, out var hw)) return Task.FromResult(false);
            return RunOnUiAsync(hw.NativeWindow, async () =>
            {
                if (!PanelWebViews.TryGetValue(targetId, out var core)) return false;
                string? dir = Path.GetDirectoryName(pngPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                using var ms = new InMemoryRandomAccessStream();
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                ms.Seek(0);
                using var reader = new DataReader(ms.GetInputStreamAt(0));
                uint len = (uint)ms.Size;
                await reader.LoadAsync(len);
                byte[] bytes = new byte[len];
                reader.ReadBytes(bytes);
                await File.WriteAllBytesAsync(pngPath, bytes);
                return true;
            });
        };

        WindowHostBridge.EvalInPanelJsAsync = (panelId, js) =>
        {
            string targetId = string.IsNullOrWhiteSpace(panelId) ? LayoutService.PanelPlayer : panelId;
            if (!OpenWindows.TryGetValue(targetId, out var hw)) return Task.FromResult<string?>(null);
            return RunOnUiAsync(hw.NativeWindow, async () =>
            {
                if (!PanelWebViews.TryGetValue(targetId, out var core)) return (string?)null;
                return await core.ExecuteScriptAsync(js);
            });
        };

        WindowHostBridge.PickAudioFilesAsync = () => RunOnUiAsync(mainNative, async () =>
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _mainWindow!.Hwnd);
            var files = await picker.PickMultipleFilesAsync();
            return files is null ? Array.Empty<string>() : files.Select(f => f.Path).ToArray();
        });

        WindowHostBridge.PickPlaylistFileAsync = () => RunOnUiAsync(mainNative, async () =>
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
            picker.FileTypeFilter.Add(".mcppl");
            picker.FileTypeFilter.Add(".dpl");
            picker.FileTypeFilter.Add(".m3u8");
            picker.FileTypeFilter.Add(".m3u");
            picker.FileTypeFilter.Add(".pls");
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _mainWindow!.Hwnd);
            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        });

        WindowHostBridge.PickFolderAsync = () => RunOnUiAsync(mainNative, async () =>
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _mainWindow!.Hwnd);
            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        });

        WindowHostBridge.PickSaveFileAsync = (suggestedName, ext) => RunOnUiAsync(mainNative, async () =>
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.MusicLibrary,
                SuggestedFileName = suggestedName
            };
            picker.FileTypeChoices.Add($"Playlist ({ext})", new List<string> { ext });
            InitializeWithWindow.Initialize(picker, _mainWindow!.Hwnd);
            var file = await picker.PickSaveFileAsync();
            return file?.Path;
        });
    }

    static void OpenPanelWindowInternal(string panelId)
    {
        if (panelId.Equals(LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase))
            return;

        if (OpenWindows.TryGetValue(panelId, out var existing))
        {
            existing.NativeWindow.Activate();
            return;
        }
        if (!OpeningPanels.TryAdd(panelId, 0))
            return;

        var app = Microsoft.Maui.Controls.Application.Current;
        if (app is null)
        {
            OpeningPanels.TryRemove(panelId, out _);
            return;
        }

        bool hadSaved = LayoutService.HasSavedPanel(panelId);
        var layout = LayoutService.GetPanel(panelId);
        if (!hadSaved && LayoutService.IsEphemeralPanel(panelId))
        {
            RectInt32 wa = _mainWindow is not null && _mainWindow.Hwnd != IntPtr.Zero
                ? (DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(_mainWindow.Hwnd), DisplayAreaFallback.Primary)?.WorkArea ?? new RectInt32(0, 0, 1600, 900))
                : new RectInt32(0, 0, 1600, 900);
            layout.X = wa.X + Math.Max(20, (wa.Width - (int)layout.Width) / 2);
            layout.Y = wa.Y + Math.Max(20, (wa.Height - (int)layout.Height) / 2);
        }
        uint mainDpi = _mainWindow is not null && _mainWindow.Hwnd != IntPtr.Zero ? GetDpiForWindow(_mainWindow.Hwnd) : 96u;
        double dipScale = mainDpi > 0 ? mainDpi / 96.0 : 1.0;
        var page = new PanelPopOutPage(panelId);
        var mauiWin = new Microsoft.Maui.Controls.Window(page)
        {
            Title = $"MyCoolPlayer — {panelId}",
            Width = Math.Max(260, layout.Width / dipScale),
            Height = Math.Max(160, layout.Height / dipScale)
        };

        mauiWin.Destroying += (_, _) =>
        {
            OpeningPanels.TryRemove(panelId, out _);
            if (OpenWindows.TryRemove(panelId, out var removed) && removed.SubclassRef is not null)
            {
                try { RemoveWindowSubclass(removed.Hwnd, removed.SubclassRef, 0x4D4350); } catch { }
            }
            PanelWebViews.TryRemove(panelId, out _);
            if (!_closingAll && !LayoutService.IsEphemeralPanel(panelId))
                LayoutService.SetPanelVisible(panelId, false);
            WindowHostBridge.RaiseOpenWindowsChanged();
        };

        mauiWin.HandlerChanged += (_, _) =>
        {
            if (mauiWin.Handler?.PlatformView is Microsoft.UI.Xaml.Window nw)
            {
                var (hwnd, appWin, presenter) = ConfigureZeroChrome(nw, out SubclassProc sub);
                nw.DispatcherQueue.TryEnqueue(() => ReapplyZeroChrome(nw));
                appWin.IsShownInSwitchers = false;

                // Owner-link to primary Player window (GWLP_HWNDPARENT) for unified focus & single taskbar identity
                if (_mainWindow is not null && _mainWindow.Hwnd != IntPtr.Zero)
                    SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, _mainWindow.Hwnd);

                var targetPoint = new PointInt32((int)layout.X + 40, (int)layout.Y + 40);
                var workArea = DisplayArea.GetFromPoint(targetPoint, DisplayAreaFallback.Primary)?.WorkArea
                    ?? DisplayArea.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd), DisplayAreaFallback.Primary)?.WorkArea
                    ?? new RectInt32(0, 0, 1600, 900);
                ApplyBounds(appWin, layout, workArea);
                if (_mainWindow?.Presenter is { IsAlwaysOnTop: true } && presenter is not null)
                    presenter.IsAlwaysOnTop = true;
                ApplyWindowOpacity(hwnd, Settings.WindowOpacity.Value);

                var hw = new HostedWindow
                {
                    PanelId = panelId,
                    IsMain = false,
                    Hwnd = hwnd,
                    NativeWindow = nw,
                    AppWin = appWin,
                    Presenter = presenter,
                    MauiWindow = mauiWin,
                    SubclassRef = sub
                };
                OpenWindows[panelId] = hw;
                OpeningPanels.TryRemove(panelId, out _);
                EnableOsDrop(nw);
                WindowHostBridge.RaiseOpenWindowsChanged();
            }
        };

        if (!LayoutService.IsEphemeralPanel(panelId))
            LayoutService.SetPanelVisible(panelId, true);

        app.OpenWindow(mauiWin);
    }

    static void ClosePanelWindowInternal(string panelId)
    {
        if (panelId.Equals(LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase))
        {
            _mainWindow?.NativeWindow.Close();
            return;
        }

        OpeningPanels.TryRemove(panelId, out _);
        if (OpenWindows.TryRemove(panelId, out var hw))
        {
            if (hw.SubclassRef is not null)
            {
                try { RemoveWindowSubclass(hw.Hwnd, hw.SubclassRef, 0x4D4350); } catch { }
            }
            PanelWebViews.TryRemove(panelId, out _);
            if (hw.MauiWindow is not null)
                Microsoft.Maui.Controls.Application.Current?.CloseWindow(hw.MauiWindow);
        }
        if (!LayoutService.IsEphemeralPanel(panelId))
            LayoutService.SetPanelVisible(panelId, false);
        WindowHostBridge.RaiseOpenWindowsChanged();
    }

    static void HideToTrayInternal()
    {
        if (_hiddenToTray) return;
        _hiddenToTray = true;
        foreach (var hw in OpenWindows.Values)
        {
            if (hw.Hwnd != IntPtr.Zero) ShowWindow(hw.Hwnd, SW_HIDE);
        }
    }

    static void RestoreFromTrayInternal()
    {
        _hiddenToTray = false;
        foreach (var hw in OpenWindows.Values)
        {
            if (hw.Hwnd != IntPtr.Zero) ShowWindow(hw.Hwnd, SW_SHOW);
            if (hw.Presenter?.State == OverlappedPresenterState.Minimized)
                hw.Presenter.Restore();
        }
        _mainWindow?.NativeWindow.Activate();
    }

    static void ToggleTrayVisibilityInternal()
    {
        if (_hiddenToTray) RestoreFromTrayInternal();
        else HideToTrayInternal();
    }

    static Task<T> RunOnUiAsync<T>(Microsoft.UI.Xaml.Window win, Func<Task<T>> action)
    {
        var tcs = new TaskCompletionSource<T>();
        bool queued = win.DispatcherQueue.TryEnqueue(async () =>
        {
            try { tcs.TrySetResult(await action()); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        });
        if (!queued)
            tcs.TrySetException(new InvalidOperationException("Window dispatcher queue is shutting down."));
        return tcs.Task;
    }
}
#endif
