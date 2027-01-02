#if WINDOWS
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using MyCoolPlayer.MainProject.DataModels;
using MyCoolPlayer.MainProject.Infrastructure;
using MyCoolPlayer.MainProject.Services.Audio;
using MyCoolPlayer.MainProject.Services.Layout;
using MyCoolPlayer.MainProject.Services.Platform;
using MyCoolPlayer.MainProject.Services.Playlists;
using Windows.ApplicationModel.DataTransfer;
using WinClipboard = global::Windows.ApplicationModel.DataTransfer.Clipboard;
using WinDataPackage = global::Windows.ApplicationModel.DataTransfer.DataPackage;
using WinDataPackageView = global::Windows.ApplicationModel.DataTransfer.DataPackageView;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace MyCoolPlayer.Platforms.Windows;

/// <summary>Custom WinUI 3 <see cref="SystemBackdrop"/> binding a <c>(0,0,0,0)</c> <see cref="global::Windows.UI.Composition.CompositionColorBrush"/> so the XAML root SwapChain stays per-pixel transparent.</summary>
public sealed partial class TransparentSystemBackdrop : SystemBackdrop
{
    static IntPtr _dqControllerPtr;
    static global::Windows.UI.Composition.Compositor? _winCompositor;
    static global::Windows.UI.Composition.CompositionColorBrush? _transparentBrush;

    /// <summary>Assigns a 0-alpha <c>Windows.UI.Composition</c> color brush to the WinUI 3 composition target.</summary>
    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        if (_transparentBrush is null)
        {
            if (global::Windows.System.DispatcherQueue.GetForCurrentThread() is null)
            {
                DispatcherQueueOptions opts = new() { dwSize = Marshal.SizeOf<DispatcherQueueOptions>(), threadType = 2, apartmentType = 2 };
                _ = CreateDispatcherQueueController(opts, out _dqControllerPtr);
            }
            _winCompositor ??= new global::Windows.UI.Composition.Compositor();
            _transparentBrush = _winCompositor.CreateColorBrush(global::Windows.UI.Color.FromArgb(0, 0, 0, 0));
        }
        connectedTarget.SystemBackdrop = _transparentBrush;
    }

    /// <summary>Clears the backdrop brush when the window disconnects.</summary>
    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        disconnectedTarget.SystemBackdrop = null;
        base.OnTargetDisconnected(disconnectedTarget);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DispatcherQueueOptions { public int dwSize, threadType, apartmentType; }

    [DllImport("CoreMessaging.dll")]
    static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);
}

/// <summary>
/// Single full-workarea per-pixel transparent (<c>0x00000000</c>) WinUI 3 + BlazorWebView desktop stage host
/// powered by 4-byte ping-pong GPU hit-testing (<see cref="PixelHitTestEngine"/>), preserving tray, SMTC, taskbar progress,
/// global media hotkeys, native Explorer drag-drop, and Debug API hooks without spawning secondary OS WebView2 windows.
/// </summary>
internal static class WindowsHostService
{
    const bool IsLogEnabled = true;

    #region Win32 & DWM Constants
    const int GwlStyle = -16;
    const int GwlExStyle = -20;
    const uint WsPopup = 0x80000000;
    const uint WsMinimizeBox = 0x00020000;
    const uint WsSysMenu = 0x00080000;
    const uint WsVisible = 0x10000000;
    const uint FrameStyles = 0x00C00000 | 0x00800000 | 0x00400000 | 0x00040000 | 0x00010000;
    const uint EdgeStyles = 0x00000001 | 0x00000100 | 0x00000200 | 0x00020000;

    const uint WmActivate = 0x0006;
    const uint WmSetText = 0x000C;
    const uint WmEraseBkgnd = 0x0014;
    const uint WmStyleChanging = 0x007C;
    const uint WmSetIcon = 0x0080;
    const uint WmNcCalcSize = 0x0083;
    const uint WmNcPaint = 0x0085;
    const uint WmNcActivate = 0x0086;
    const uint WmNcUahDrawCaption = 0x00AE;
    const uint WmNcUahDrawFrame = 0x00AF;
    const uint WmHotkey = 0x0312;

    const uint SwpFlags = 0x0020 | 0x0004 | 0x0010; // SWP_FRAMECHANGED | SWP_NOZORDER | SWP_NOACTIVATE
    const uint SwpFullscreenFlags = 0x0020 | 0x0040; // SWP_FRAMECHANGED | SWP_SHOWWINDOW
    const uint SwpRestoreZFlags = 0x0020 | 0x0010; // SWP_FRAMECHANGED | SWP_NOACTIVATE
    static readonly IntPtr HwndTopmost = new(-1);
    static readonly IntPtr HwndNotopmost = new(-2);
    const uint DwmBbEnableAndRegion = 0x00000003;
    const int DwmwaNcRenderingPolicy = 2;
    const int DwmwaWindowCornerPreference = 33;
    const int DwmwaBorderColor = 34;

    const int SwHide = 0;
    const int SwShow = 5;
    const int SwMinimize = 6;
    const int SwRestore = 9;

    const int HotkeyPlayPause = 0x4D01;
    const int HotkeyNext = 0x4D02;
    const int HotkeyPrev = 0x4D03;
    const int HotkeyStop = 0x4D04;

    const uint VkMediaNextTrack = 0xB0;
    const uint VkMediaPrevTrack = 0xB1;
    const uint VkMediaStop = 0xB2;
    const uint VkMediaPlayPause = 0xB3;
    const uint ModNoRepeat = 0x4000;

    const int ShadePlayerHeight = 44;
    const int GroupAttachThreshold = 16;
    const uint CfUnicodeText = 13;
    const uint CfHDrop = 15;
    const uint GmemMoveable = 0x0002;
    const int ClipboardRetryAttempts = 3;
    #endregion

    static Microsoft.UI.Xaml.Window? _nativeWindow;
    static AppWindow? _appWindow;
    static OverlappedPresenter? _presenter;
    static CoreWebView2? _stageWebView;
    static SubclassProc? _subclassKeepAlive;
    static PixelHitTestEngine? _hitTestEngine;
    static CancellationTokenSource? _scanCts;
    static ITaskbarList3? _taskbarList;
    static bool _taskbarInitAttempted;

    static IntPtr _hwnd;
    static RectInt32 _workArea = new(0, 0, 1920, 1032);
    static double _dpiScale = 1.0;
    static int _expandedPlayerHeight = 312;
    static bool _hasPreShadeBounds;
    static double _preShadeX, _preShadeY, _preShadeWidth, _preShadeHeight;
    static readonly Dictionary<string, (double X, double Y)> _preShadeShiftedPanels = new(StringComparer.OrdinalIgnoreCase);
    static string _lastTaskbarTitle = string.Empty;
    static bool _attached;
    static bool _closingAll;
    static bool _hiddenToTray;
    static bool _isWebViewFullscreen;
    static CancellationTokenSource? _globalChordCts;
    static readonly Lock GlobalChordLock = new();
    static List<CompiledGlobalChord> _compiledGlobalChords = [];
    static readonly HashSet<string> LatchedGlobalActions = new(StringComparer.OrdinalIgnoreCase);
    static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    sealed record CompiledGlobalChord(
        string ActionId,
        bool NeedCtrl,
        bool NeedAlt,
        bool NeedShift,
        bool NeedAltGr,
        int[] NonModifierVks);

    /// <summary>Ensures WinUI 3 <c>WebView2</c> initializes with a <c>(0,0,0,0)</c> background before <c>CoreWebView2</c> starts.</summary>
    public static void RegisterBlazorWebViewTransparency()
    {
        WindowHostBridge.IsFramelessTransparentStage = true;
        Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "0", EnvironmentVariableTarget.Process);

        BlazorWebViewHandler.BlazorWebViewMapper.PrependToMapping("MyCoolPlayerTransparentStage", static (handler, _) =>
        {
            global::Windows.UI.Color zero = global::Windows.UI.Color.FromArgb(0, 0, 0, 0);
            Microsoft.UI.Xaml.ResourceDictionary res = Microsoft.UI.Xaml.Application.Current.Resources;
            res["SolidBackgroundFillColorBase"] = zero;
            res["SystemColorWindowColor"] = zero;
            handler.PlatformView.DefaultBackgroundColor = zero;
            handler.PlatformView.CoreWebView2Initialized += (_, _) =>
            {
                if (handler.PlatformView.CoreWebView2 is { } core)
                {
                    core.Settings.AreDefaultContextMenusEnabled = false;
                    core.Settings.IsStatusBarEnabled = false;
                    core.Settings.IsZoomControlEnabled = false;
                    core.ContainsFullScreenElementChanged -= OnWebViewContainsFullScreenElementChanged;
                    core.ContainsFullScreenElementChanged += OnWebViewContainsFullScreenElementChanged;
                    _stageWebView = core;
                    WindowHostBridge.RaiseOpenWindowsChanged();
                }
            };
        });
    }

    /// <summary>Transforms the MAUI WinUI 3 window into a full-workarea per-pixel transparent stage and starts the 100 Hz 4-byte GPU hit-test engine.</summary>
    /// <param name="nativeWindow">Primary WinUI 3 window created by MAUI.</param>
    public static void Attach(Microsoft.UI.Xaml.Window nativeWindow)
    {
        if (_attached)
        {
            CollapseMauiTitleBar(nativeWindow);
            nativeWindow.DispatcherQueue.TryEnqueue(() => CollapseMauiTitleBar(nativeWindow));
            return;
        }
        _attached = true;
        Stopwatch sw = Stopwatch.StartNew();

        _nativeWindow = nativeWindow;
        _hwnd = WindowNative.GetWindowHandle(nativeWindow);
        WindowId windowId = Win32Interop.GetWindowIdFromWindow(_hwnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);
        _presenter = _appWindow.Presenter as OverlappedPresenter;

        RefreshStageWorkAreaAndDpi();
        if (!LayoutService.HasSavedOsLayout())
            LayoutService.ResetPanelsForWorkArea(0, 0, WindowHostBridge.StageCssWidth, WindowHostBridge.StageCssHeight, resetZones: false);

        // 1. Subclass WndProc to strip borders, block #BFCDDB ghost captions, and process Tray / Global Media Hotkeys
        _subclassKeepAlive = WndSubclassProc;
        SetWindowSubclass(_hwnd, _subclassKeepAlive, 0x4D435053, 0);

        // 2. Apply (0,0,0,0) XAML SwapChain backdrop + WS_POPUP | WS_MINIMIZEBOX | WS_SYSMENU + offscreen DWM alpha region
        nativeWindow.SystemBackdrop = new TransparentSystemBackdrop();
        if (nativeWindow.ExtendsContentIntoTitleBar)
        {
            nativeWindow.SetTitleBar(null);
            nativeWindow.ExtendsContentIntoTitleBar = false;
        }
        if (_appWindow.TitleBar.ExtendsContentIntoTitleBar)
            _appWindow.TitleBar.ExtendsContentIntoTitleBar = false;

        if (_presenter is not null)
        {
            _presenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
            _presenter.IsResizable = false;
            _presenter.IsMaximizable = false;
            _presenter.IsMinimizable = true;
            _presenter.IsAlwaysOnTop = Settings.AlwaysOnTop.Value;
        }

        uint style = unchecked((uint)GetWindowLongPtr(_hwnd, GwlStyle).ToInt64());
        SetWindowLongPtr(_hwnd, GwlStyle, new IntPtr(unchecked((long)((style & ~FrameStyles) | WsPopup | WsMinimizeBox | WsSysMenu))));
        uint exStyle = unchecked((uint)GetWindowLongPtr(_hwnd, GwlExStyle).ToInt64());
        SetWindowLongPtr(_hwnd, GwlExStyle, new IntPtr(unchecked((long)(exStyle & ~EdgeStyles))));

        IntPtr emptyRgn = CreateRectRgn(-2, -2, -1, -1);
        DWM_BLURBEHIND bb = new() { dwFlags = DwmBbEnableAndRegion, fEnable = true, hRgnBlur = emptyRgn };
        _ = DwmEnableBlurBehindWindow(_hwnd, ref bb);
        if (emptyRgn != IntPtr.Zero) DeleteObject(emptyRgn);

        int ncrpDisabled = 1;
        _ = DwmSetWindowAttribute(_hwnd, DwmwaNcRenderingPolicy, ref ncrpDisabled, sizeof(int));
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            int doNotRound = 1;
            int borderNone = unchecked((int)0xFFFFFFFE);
            _ = DwmSetWindowAttribute(_hwnd, DwmwaWindowCornerPreference, ref doNotRound, sizeof(int));
            _ = DwmSetWindowAttribute(_hwnd, DwmwaBorderColor, ref borderNone, sizeof(int));
        }

        string iconFile = Path.Combine(AppContext.BaseDirectory, "icon.ico");
        if (File.Exists(iconFile))
        {
            try { _appWindow.SetIcon(iconFile); }
            catch (Exception ex) { Log($"AppWindow.SetIcon failed: {ex.Message}", isRun: IsLogEnabled); }
        }

        _appWindow.MoveAndResize(_workArea);
        SetWindowPos(_hwnd, IntPtr.Zero, _workArea.X, _workArea.Y, _workArea.Width, _workArea.Height, SwpFlags);
        nativeWindow.DispatcherQueue.TryEnqueue(() => CollapseMauiTitleBar(nativeWindow));

        // 3. Enable Explorer file drop, global media keys, SMTC, Tray, and 100 Hz 4-byte GPU hit-test engine
        EnableOsDrop(nativeWindow);
        WireBridge(nativeWindow);
        ApplyGlobalMediaKeys(_hwnd, Settings.EnableGlobalMediaKeys.Value);
        WindowsSmtcService.Initialize(_hwnd);
        WindowsTrayService.Initialize(
            _hwnd,
            onToggleShow: () => nativeWindow.DispatcherQueue.TryEnqueue(ToggleTrayVisibilityInternal),
            onPlayPause: () => AudioEngine.TogglePlayPause(),
            onNext: () => _ = AudioEngine.NextAsync(),
            onPrev: () => _ = AudioEngine.PreviousAsync(),
            onStop: () => AudioEngine.Stop(),
            onExit: () => nativeWindow.DispatcherQueue.TryEnqueue(() => _nativeWindow?.Close()),
            isHidden: () => _hiddenToTray,
            isPlaying: () => AudioEngine.IsPlaying);

        _hitTestEngine = new PixelHitTestEngine(_hwnd, _workArea.X, _workArea.Y, Settings.MinimumClickableAlpha.Value)
        {
            OnInteractionEnded = () => nativeWindow.DispatcherQueue.TryEnqueue(WindowHostBridge.RaiseInteractionEndedFromHost)
        };

        _scanCts = new CancellationTokenSource();
        CancellationToken ct = _scanCts.Token;
        _ = Task.Run(async () =>
        {
            PeriodicTimer? timer = null;
            try
            {
                timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10));
                while (!ct.IsCancellationRequested && await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    var engine = _hitTestEngine;
                    if (engine is null) continue;
                    engine.Tick();
                    if (engine.IsDormant)
                        await Task.Delay(120, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { LogSafely($"PixelHitTestEngine loop error: {ex}", isRun: IsLogEnabled); }
            finally
            {
                try { timer?.Dispose(); }
                catch (ObjectDisposedException) { }
            }
        }, ct);

        nativeWindow.Closed += (_, _) => Shutdown();
        StartGlobalChordWatcher();

        sw.Stop();
        Log($"Frameless transparent stage attached in {sw.Elapsed.TotalMilliseconds:F1}ms; hwnd=0x{_hwnd.ToInt64():X}; workArea={_workArea.Width}x{_workArea.Height}; cssStage={WindowHostBridge.StageCssWidth}x{WindowHostBridge.StageCssHeight}; minAlpha={Settings.MinimumClickableAlpha.Value}", isRun: IsLogEnabled);
    }

    static void OnWebViewContainsFullScreenElementChanged(CoreWebView2 sender, object args)
    {
        bool entering = sender.ContainsFullScreenElement;
        var nativeWindow = _nativeWindow;
        if (nativeWindow is null)
            return;

        nativeWindow.DispatcherQueue.TryEnqueue(() => ApplyWebViewFullscreenState(entering));
    }

    static void ApplyWebViewFullscreenState(bool entering)
    {
        if (_hwnd == IntPtr.Zero || _appWindow is null)
            return;

        if (entering)
        {
            _isWebViewFullscreen = true;
            uint dpi = GetDpiForWindow(_hwnd);
            _dpiScale = dpi > 0 ? dpi / 96.0 : 1.0;
            WindowId windowId = Win32Interop.GetWindowIdFromWindow(_hwnd);
            RectInt32 outer = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary)?.OuterBounds
                ?? new RectInt32(0, 0, 1920, 1080);

            _hitTestEngine?.SetInteractionLock(true);
            _hitTestEngine?.UpdateOrigin(outer.X, outer.Y);
            if (_presenter is not null)
                _presenter.IsAlwaysOnTop = true;

            _appWindow.MoveAndResize(outer);
            SetWindowPos(_hwnd, HwndTopmost, outer.X, outer.Y, outer.Width, outer.Height, SwpFullscreenFlags);
            Log($"Entered physical monitor fullscreen; outerBounds={outer.X},{outer.Y} {outer.Width}x{outer.Height}", isRun: IsLogEnabled);
            return;
        }

        _isWebViewFullscreen = false;
        _hitTestEngine?.SetInteractionLock(false);
        bool keepTopmost = Settings.AlwaysOnTop.Value;
        if (_presenter is not null)
            _presenter.IsAlwaysOnTop = keepTopmost;

        RefreshStageWorkAreaAndDpi();
        _appWindow.MoveAndResize(_workArea);
        SetWindowPos(_hwnd, keepTopmost ? HwndTopmost : HwndNotopmost, _workArea.X, _workArea.Y, _workArea.Width, _workArea.Height, SwpRestoreZFlags);
        Log($"Exited physical monitor fullscreen; restored workArea={_workArea.X},{_workArea.Y} {_workArea.Width}x{_workArea.Height}", isRun: IsLogEnabled);
    }

    static void RefreshStageWorkAreaAndDpi()
    {
        if (_hwnd == IntPtr.Zero || _isWebViewFullscreen) return;
        uint dpi = GetDpiForWindow(_hwnd);
        _dpiScale = dpi > 0 ? dpi / 96.0 : 1.0;
        WindowId windowId = Win32Interop.GetWindowIdFromWindow(_hwnd);
        _workArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary)?.WorkArea
            ?? new RectInt32(0, 0, 1920, 1032);
        WindowHostBridge.StageCssWidth = Math.Max(640, (int)Math.Round(_workArea.Width / _dpiScale));
        WindowHostBridge.StageCssHeight = Math.Max(480, (int)Math.Round(_workArea.Height / _dpiScale));
        _hitTestEngine?.UpdateOrigin(_workArea.X, _workArea.Y);
    }

    static void Shutdown()
    {
        if (_closingAll) return;
        _closingAll = true;
        _isWebViewFullscreen = false;
        if (_stageWebView is not null)
        {
            try { _stageWebView.ContainsFullScreenElementChanged -= OnWebViewContainsFullScreenElementChanged; }
            catch (Exception ex) { LogSafely($"WebView2 fullscreen unhook failed: {ex.Message}", isRun: IsLogEnabled); }
        }
        StopGlobalChordWatcher();
        var scanCts = Interlocked.Exchange(ref _scanCts, null);
        if (scanCts is not null)
        {
            try { scanCts.Cancel(); } catch (ObjectDisposedException) { }
            try { scanCts.Dispose(); } catch (ObjectDisposedException) { }
        }
        _hitTestEngine?.Dispose();
        _hitTestEngine = null;
        WindowsSmtcService.Dispose();
        WindowsTrayService.Dispose();
        SingleInstanceService.Shutdown();
        MyCoolPlayer.MainProject.Services.Debug.DebugApiServer.Stop();
        ApplyGlobalMediaKeys(_hwnd, false);
        AudioEngine.PersistLastTrack();
        AudioEngine.Shutdown();
        if (_hwnd != IntPtr.Zero && _subclassKeepAlive is not null)
        {
            try { RemoveWindowSubclass(_hwnd, _subclassKeepAlive, 0x4D435053); } catch { }
        }
        if (_taskbarList is not null)
        {
            try { Marshal.ReleaseComObject(_taskbarList); } catch { }
            _taskbarList = null;
        }
        _stageWebView = null;
        Log("Frameless stage shutdown completed.", isRun: IsLogEnabled);
    }

    static void CollapseMauiTitleBar(Microsoft.UI.Xaml.Window nativeWindow)
    {
        nativeWindow.ExtendsContentIntoTitleBar = false;
        if (nativeWindow.Content is not DependencyObject root) return;
        CollapseTitleBarVisuals(root, 0);
        if (root is FrameworkElement fe && !fe.IsLoaded)
        {
            void OnLoaded(object sender, RoutedEventArgs e)
            {
                fe.Loaded -= OnLoaded;
                nativeWindow.ExtendsContentIntoTitleBar = false;
                CollapseTitleBarVisuals(fe, 0);
            }
            fe.Loaded += OnLoaded;
        }
    }

    static void CollapseTitleBarVisuals(DependencyObject node, int depth)
    {
        if (depth > 6) return;
        if (node is FrameworkElement fe &&
            (fe.Name.Equals("AppTitleBarContainer", StringComparison.Ordinal) ||
             fe.Name.Equals("AppTitleBar", StringComparison.Ordinal) ||
             fe.Name.Equals("AppTitleBarContentControl", StringComparison.Ordinal)))
        {
            fe.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
            fe.Height = 0;
            fe.MinHeight = 0;
            return;
        }

        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
            CollapseTitleBarVisuals(VisualTreeHelper.GetChild(node, i), depth + 1);
    }

    static unsafe IntPtr WndSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, nuint dwRefData)
    {
        if (uMsg == WmNcCalcSize || uMsg == WmNcPaint || uMsg == WmNcUahDrawCaption || uMsg == WmNcUahDrawFrame)
            return IntPtr.Zero;

        if (uMsg == WmNcActivate)
            return new IntPtr(1);

        if (uMsg == WmActivate && ((ulong)wParam.ToInt64() & 0xFFFF) == 0)
        {
            _nativeWindow?.DispatcherQueue.TryEnqueue(WindowHostBridge.RaiseStageDeactivated);
        }

        if (uMsg == WmSetText || uMsg == WmSetIcon)
        {
            uint prevStyle = unchecked((uint)GetWindowLongPtr(hWnd, GwlStyle).ToInt64());
            if ((prevStyle & WsVisible) != 0)
                SetWindowLongPtr(hWnd, GwlStyle, new IntPtr(unchecked((long)(prevStyle & ~WsVisible))));
            IntPtr res = DefSubclassProc(hWnd, uMsg, wParam, lParam);
            if ((prevStyle & WsVisible) != 0)
                SetWindowLongPtr(hWnd, GwlStyle, new IntPtr(unchecked((long)prevStyle)));
            return res;
        }

        if (uMsg == WmEraseBkgnd)
        {
            if (wParam != IntPtr.Zero && GetClientRect(hWnd, out RECT rc))
                PatBlt(wParam, 0, 0, rc.Right - rc.Left, rc.Bottom - rc.Top, 0x00000042 /* BLACKNESS (0,0,0,0) */);
            return new IntPtr(1);
        }

        if (WindowsTrayService.HandleWindowMessage(hWnd, uMsg, wParam, lParam))
            return IntPtr.Zero;

        if (uMsg == WmHotkey)
        {
            switch (wParam.ToInt32())
            {
                case HotkeyPlayPause: AudioEngine.TogglePlayPause(); break;
                case HotkeyNext: _ = AudioEngine.NextAsync(); break;
                case HotkeyPrev: _ = AudioEngine.PreviousAsync(); break;
                case HotkeyStop: AudioEngine.Stop(); break;
            }
            return IntPtr.Zero;
        }

        if (uMsg == WmStyleChanging && wParam.ToInt64() == GwlStyle)
        {
            STYLESTRUCT* change = (STYLESTRUCT*)lParam;
            change->styleNew = (change->styleNew & ~FrameStyles) | WsPopup | WsMinimizeBox | WsSysMenu;
        }

        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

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
                string[] paths = items.Select(static i => i.Path).Where(static p => !string.IsNullOrWhiteSpace(p)).ToArray();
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
        WindowHostBridge.AttachHost(new WindowsPlatformStageHost(mainNative));
        WindowHostBridge.ApplyInStagePointerDrop = ApplyPointerDrop;
        WindowHostBridge.SimulateCrossWindowDropAsync = SimulateCrossWindowDropInternalAsync;
    }

    sealed class WindowsPlatformStageHost(Microsoft.UI.Xaml.Window mainNative) : IPlatformStageHost
    {
        public void OpenPanelWindow(string panelId) =>
            mainNative.DispatcherQueue.TryEnqueue(() => LayoutService.SetPanelOpen(panelId, true));

        public void ClosePanelWindow(string panelId) =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (panelId.Equals(LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase))
                {
                    _nativeWindow?.Close();
                    return;
                }
                LayoutService.SetPanelOpen(panelId, false);
            });

        public void TogglePanelWindow(string panelId) =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                bool currentlyOpen = LayoutService.IsPanelOpen(panelId);
                LayoutService.SetPanelOpen(panelId, !currentlyOpen);
            });

        public bool IsPanelWindowOpen(string panelId) => LayoutService.IsPanelOpen(panelId);

        public void BeginPanelInteraction(string panelId, uint hitCode) => _hitTestEngine?.SetInteractionLock(true);

        public void EndPanelInteraction() => _hitTestEngine?.SetInteractionLock(false);

        public void SetStageInteractionLock(bool locked) => _hitTestEngine?.SetInteractionLock(locked);

        public void SetMinimumClickableAlpha(byte alpha)
        {
            Settings.MinimumClickableAlpha.Value = alpha;
            if (_hitTestEngine is not null)
                _hitTestEngine.MinimumClickableAlpha = alpha;
        }

        public StageAlphaSnapshot GetStageAlphaSnapshot() =>
            _hitTestEngine?.GetSnapshot() ?? new StageAlphaSnapshot(0, 0, 255, Settings.MinimumClickableAlpha.Value, false);

        public void MovePanelByDelta(string panelId, int deltaX, int deltaY, bool groupDrag) =>
            mainNative.DispatcherQueue.TryEnqueue(() => MovePanelByDeltaInternal(panelId, deltaX, deltaY, groupDrag));

        public void MinimizeAllWindows() =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (_hwnd != IntPtr.Zero)
                    ShowWindow(_hwnd, SwMinimize);
            });

        public void HideToTray() => mainNative.DispatcherQueue.TryEnqueue(HideToTrayInternal);

        public void RestoreFromTray() => mainNative.DispatcherQueue.TryEnqueue(RestoreFromTrayInternal);

        public bool IsHiddenToTray() => _hiddenToTray;

        public bool IsStageVisible() => !_hiddenToTray && (_hwnd == IntPtr.Zero || !IsIconic(_hwnd));

        public bool IsTrayIconActive() => WindowsTrayService.IsActive;

        public bool IsSmtcActive() => WindowsSmtcService.IsActive;

        public void UpdateMediaSessionMetadata(string title, string artist, int state) =>
            mainNative.DispatcherQueue.TryEnqueue(() => WindowsSmtcService.UpdateMetadata(title, artist, state));

        public void UpdateMediaSessionThumbnail(byte[]? imageBytes) =>
            mainNative.DispatcherQueue.TryEnqueue(() => _ = WindowsSmtcService.UpdateThumbnailAsync(imageBytes));

        public void CloseAllWindows() =>
            mainNative.DispatcherQueue.TryEnqueue(() => _nativeWindow?.Close());

        public void ArrangeDefaultWindows() =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (_isWebViewFullscreen) return;
                RefreshStageWorkAreaAndDpi();
                WindowHostBridge.IsPlayerShadeMode = false;
                LayoutService.ArrangeOpenPanelsForWorkArea(0, 0, WindowHostBridge.StageCssWidth, WindowHostBridge.StageCssHeight);
                WindowHostBridge.RequestSyncStageLayout(null);
                WindowHostBridge.RaiseOpenWindowsChanged();
            });

        public void SetAlwaysOnTopAll(bool alwaysOnTop) =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (_isWebViewFullscreen) return;
                if (_presenter is not null)
                    _presenter.IsAlwaysOnTop = alwaysOnTop;
            });

        public void TogglePlayerShadeMode() =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                var p = LayoutService.GetPanel(LayoutService.PanelPlayer);
                if (!WindowHostBridge.IsPlayerShadeMode)
                {
                    double preHeight = p.Height;
                    double preBottom = p.Y + preHeight;
                    if (preHeight > ShadePlayerHeight + 24)
                    {
                        _preShadeX = p.X;
                        _preShadeY = p.Y;
                        _preShadeWidth = p.Width;
                        _preShadeHeight = preHeight;
                        _hasPreShadeBounds = true;
                        _expandedPlayerHeight = (int)Math.Round(preHeight);
                    }

                    double deltaH = Math.Max(0, preHeight - ShadePlayerHeight);
                    _preShadeShiftedPanels.Clear();
                    if (deltaH > 4)
                    {
                        foreach (string openId in LayoutService.GetOpenPanelIds())
                        {
                            if (openId.Equals(LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase))
                                continue;
                            var other = LayoutService.GetPanel(openId);
                            bool horizontallyAligned = other.X < p.X + p.Width + 24 && other.X + other.Width > p.X - 24;
                            bool dockedBelowPlayer = other.Y >= preBottom - 20 && other.Y <= preBottom + 48;
                            if (horizontallyAligned && dockedBelowPlayer)
                            {
                                _preShadeShiftedPanels[openId] = (other.X, other.Y);
                                LayoutService.UpdatePanelBounds(openId, other.X, Math.Max(0, other.Y - deltaH), other.Width, other.Height, save: false);
                            }
                        }
                    }

                    WindowHostBridge.IsPlayerShadeMode = true;
                    LayoutService.UpdatePanelBounds(LayoutService.PanelPlayer, p.X, p.Y, p.Width, ShadePlayerHeight, save: false);
                }
                else
                {
                    WindowHostBridge.IsPlayerShadeMode = false;
                    double restoreW = _hasPreShadeBounds && _preShadeWidth >= 360 ? _preShadeWidth : p.Width;
                    double restoreH = _hasPreShadeBounds && _preShadeHeight >= 220 ? _preShadeHeight : Math.Max(312, _expandedPlayerHeight);
                    double maxX = Math.Max(0, WindowHostBridge.StageCssWidth - restoreW);
                    double maxY = Math.Max(0, WindowHostBridge.StageCssHeight - restoreH);
                    double restoreX = Math.Clamp(p.X, 0, maxX);
                    double restoreY = Math.Clamp(p.Y, 0, maxY);
                    double shiftDx = _hasPreShadeBounds ? (restoreX - _preShadeX) : 0;
                    double shiftDy = _hasPreShadeBounds ? (restoreY - _preShadeY) : 0;

                    LayoutService.UpdatePanelBounds(LayoutService.PanelPlayer, restoreX, restoreY, restoreW, restoreH, save: true);
                    foreach (var shifted in _preShadeShiftedPanels)
                    {
                        var other = LayoutService.GetPanel(shifted.Key);
                        double nextX = Math.Clamp(shifted.Value.X + shiftDx, 0, Math.Max(0, WindowHostBridge.StageCssWidth - other.Width));
                        double nextY = Math.Clamp(shifted.Value.Y + shiftDy, 0, Math.Max(0, WindowHostBridge.StageCssHeight - other.Height));
                        LayoutService.UpdatePanelBounds(shifted.Key, nextX, nextY, other.Width, other.Height, save: true);
                    }
                    _preShadeShiftedPanels.Clear();
                }
                WindowHostBridge.RequestSyncStageLayout(null);
                WindowHostBridge.RaiseOpenWindowsChanged();
            });

        public void ApplySavedLayoutToWindows() =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                WindowHostBridge.IsPlayerShadeMode = false;
                WindowHostBridge.RequestSyncStageLayout(null);
                WindowHostBridge.RaiseOpenWindowsChanged();
            });

        public void SetGlobalMediaKeysEnabled(bool enabled) =>
            mainNative.DispatcherQueue.TryEnqueue(() => ApplyGlobalMediaKeys(_hwnd, enabled));

        public void BringAllToFront() =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (_hiddenToTray)
                {
                    RestoreFromTrayInternal();
                    return;
                }
                if (_hwnd != IntPtr.Zero && IsIconic(_hwnd))
                    ShowWindow(_hwnd, SwRestore);
                _nativeWindow?.Activate();
            });

        public void UpdateTaskbarStatus(string title, double progressRatio, int state) =>
            mainNative.DispatcherQueue.TryEnqueue(() =>
            {
                if (_hwnd == IntPtr.Zero) return;
                if (!string.Equals(_lastTaskbarTitle, title, StringComparison.Ordinal))
                {
                    _lastTaskbarTitle = title;
                    try { SetWindowTextW(_hwnd, title); }
                    catch (Exception ex) { Log($"SetWindowTextW failed: {ex.Message}", isRun: IsLogEnabled); }
                    try { WindowsTrayService.UpdateTooltip(title); }
                    catch (Exception ex) { Log($"Tray tooltip update failed: {ex.Message}", isRun: IsLogEnabled); }
                }
                EnsureTaskbarList();
                if (_taskbarList is null) return;
                int tbp = state == 1 ? 0x2 : (state == 2 ? 0x8 : 0x0);
                ulong completedVal = (ulong)Math.Clamp(progressRatio * 1000.0, 0, 1000);
                try
                {
                    _taskbarList.SetProgressState(_hwnd, tbp);
                    if (state is 1 or 2)
                        _taskbarList.SetProgressValue(_hwnd, completedVal, 1000);
                }
                catch (COMException comEx)
                {
                    LogSafely($"Taskbar progress COM proxy invalidated (0x{comEx.HResult:X8}); recreating ITaskbarList3: {comEx.Message}", isRun: IsLogEnabled);
                    try { Marshal.ReleaseComObject(_taskbarList); } catch { }
                    _taskbarList = null;
                    try
                    {
                        EnsureTaskbarList();
                        if (_taskbarList is not null)
                        {
                            _taskbarList.SetProgressState(_hwnd, tbp);
                            if (state is 1 or 2)
                                _taskbarList.SetProgressValue(_hwnd, completedVal, 1000);
                        }
                    }
                    catch (Exception retryEx)
                    {
                        LogSafely($"Taskbar progress recovery attempt failed: {retryEx.Message}", isRun: IsLogEnabled);
                    }
                }
                catch (Exception ex)
                {
                    LogSafely($"Taskbar progress update failed: {ex.Message}", isRun: IsLogEnabled);
                }
            });

        public void OpenInExplorer(string path)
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
        }

        public void CopyTextToClipboard(string text) =>
            mainNative.DispatcherQueue.TryEnqueue(async () =>
            {
                await WriteClipboardTextResilientAsync(text ?? string.Empty);
            });

        public Task<string> ReadClipboardTextAsync()
        {
            var tcs = new TaskCompletionSource<string>();
            bool queued = mainNative.DispatcherQueue.TryEnqueue(async () =>
            {
                string resolved = await ReadClipboardTextResilientAsync();
                tcs.TrySetResult(resolved);
            });
            if (!queued) tcs.TrySetResult(string.Empty);
            return tcs.Task;
        }

        public Task<string[]> ReadClipboardPathsAsync()
        {
            var tcs = new TaskCompletionSource<string[]>();
            bool queued = mainNative.DispatcherQueue.TryEnqueue(async () =>
            {
                string[] resolved = await ReadClipboardPathsResilientAsync();
                tcs.TrySetResult(resolved);
            });
            if (!queued) tcs.TrySetResult([]);
            return tcs.Task;
        }

        public OpenPanelWindowInfo[] GetOpenWindowsInfo()
        {
            bool hasWv = _stageWebView is not null;
            return LayoutService.GetOpenPanelIds().Select(id =>
            {
                var p = LayoutService.GetPanel(id);
                int w = (int)Math.Round(p.Width);
                int h = id.Equals(LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase) && WindowHostBridge.IsPlayerShadeMode
                    ? ShadePlayerHeight
                    : (int)Math.Round(p.Height);
                int x = (int)Math.Round(p.X);
                int y = (int)Math.Round(p.Y);
                return new OpenPanelWindowInfo(
                    id,
                    x,
                    y,
                    w,
                    h,
                    w,
                    h,
                    id.Equals(LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase),
                    hasWv,
                    true);
            }).ToArray();
        }

        public Task<bool> CapturePanelScreenshotAsync(string panelId, string pngPath)
        {
            if (_nativeWindow is null) return Task.FromResult(false);
            return RunOnUiAsync(_nativeWindow, async () =>
            {
                if (_stageWebView is null) return false;
                string? dir = Path.GetDirectoryName(pngPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                using var ms = new InMemoryRandomAccessStream();
                await _stageWebView.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                ms.Seek(0);
                using var reader = new DataReader(ms.GetInputStreamAt(0));
                uint len = (uint)ms.Size;
                await reader.LoadAsync(len);
                byte[] bytes = new byte[len];
                reader.ReadBytes(bytes);
                await File.WriteAllBytesAsync(pngPath, bytes);
                return true;
            });
        }

        public Task<string?> EvalInPanelJsAsync(string panelId, string javascript)
        {
            if (_nativeWindow is null) return Task.FromResult<string?>(null);
            return RunOnUiAsync(_nativeWindow, async () =>
            {
                if (_stageWebView is null) return (string?)null;
                return await _stageWebView.ExecuteScriptAsync(javascript);
            });
        }

        public Task<bool> DispatchMouseClickAsync(double cssX, double cssY, bool rightButton)
        {
            if (_nativeWindow is null) return Task.FromResult(false);
            return RunOnUiAsync(_nativeWindow, async () =>
            {
                if (_stageWebView is null) return false;
                string btn = rightButton ? "right" : "left";
                int btns = rightButton ? 2 : 1;
                string ix = cssX.ToString(CultureInfo.InvariantCulture);
                string iy = cssY.ToString(CultureInfo.InvariantCulture);
                await _stageWebView.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    $"{{\"type\":\"mouseMoved\",\"x\":{ix},\"y\":{iy},\"button\":\"none\",\"buttons\":0}}");
                await _stageWebView.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    $"{{\"type\":\"mousePressed\",\"x\":{ix},\"y\":{iy},\"button\":\"{btn}\",\"buttons\":{btns},\"clickCount\":1}}");
                await _stageWebView.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    $"{{\"type\":\"mouseReleased\",\"x\":{ix},\"y\":{iy},\"button\":\"{btn}\",\"buttons\":0,\"clickCount\":1}}");
                return true;
            });
        }

        public Task<bool> DispatchMouseDragAsync(double startX, double startY, double endX, double endY, int steps, bool altKey, bool ctrlKey)
        {
            if (_nativeWindow is null) return Task.FromResult(false);
            return RunOnUiAsync(_nativeWindow, async () =>
            {
                if (_stageWebView is null) return false;
                int mods = (altKey ? 1 : 0) | (ctrlKey ? 2 : 0);
                int count = Math.Clamp(steps, 4, 24);
                string sx = startX.ToString("F1", CultureInfo.InvariantCulture);
                string sy = startY.ToString("F1", CultureInfo.InvariantCulture);
                string ex = endX.ToString("F1", CultureInfo.InvariantCulture);
                string ey = endY.ToString("F1", CultureInfo.InvariantCulture);

                await _stageWebView.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    $"{{\"type\":\"mouseMoved\",\"x\":{sx},\"y\":{sy},\"button\":\"none\",\"buttons\":0,\"modifiers\":{mods}}}");
                await _stageWebView.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    $"{{\"type\":\"mousePressed\",\"x\":{sx},\"y\":{sy},\"button\":\"left\",\"buttons\":1,\"modifiers\":{mods},\"clickCount\":1}}");

                for (int s = 1; s <= count; s++)
                {
                    double t = (double)s / count;
                    string x = (startX + (endX - startX) * t).ToString("F1", CultureInfo.InvariantCulture);
                    string y = (startY + (endY - startY) * t).ToString("F1", CultureInfo.InvariantCulture);
                    await _stageWebView.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                        $"{{\"type\":\"mouseMoved\",\"x\":{x},\"y\":{y},\"button\":\"left\",\"buttons\":1,\"modifiers\":{mods}}}");
                    await Task.Delay(14);
                }

                await _stageWebView.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    $"{{\"type\":\"mouseReleased\",\"x\":{ex},\"y\":{ey},\"button\":\"left\",\"buttons\":0,\"modifiers\":{mods},\"clickCount\":1}}");
                return true;
            });
        }

        public Task<string[]> PickAudioFilesAsync() => RunOnUiAsync(mainNative, async () =>
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _hwnd);
            var files = await picker.PickMultipleFilesAsync();
            return files is null ? Array.Empty<string>() : files.Select(static f => f.Path).ToArray();
        });

        public Task<string?> PickPlaylistFileAsync() => RunOnUiAsync(mainNative, async () =>
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
            picker.FileTypeFilter.Add(".mcppl");
            picker.FileTypeFilter.Add(".dpl");
            picker.FileTypeFilter.Add(".m3u8");
            picker.FileTypeFilter.Add(".m3u");
            picker.FileTypeFilter.Add(".pls");
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _hwnd);
            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        });

        public Task<string?> PickFolderAsync() => RunOnUiAsync(mainNative, async () =>
        {
            var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _hwnd);
            var folder = await picker.PickSingleFolderAsync();
            return folder?.Path;
        });

        public Task<string?> PickSaveFileAsync(string suggestedName, string extension) => RunOnUiAsync(mainNative, async () =>
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.MusicLibrary,
                SuggestedFileName = suggestedName
            };
            picker.FileTypeChoices.Add($"Playlist ({extension})", [extension]);
            InitializeWithWindow.Initialize(picker, _hwnd);
            var file = await picker.PickSaveFileAsync();
            return file?.Path;
        });
    }

    static void MovePanelByDeltaInternal(string panelId, int dx, int dy, bool groupDrag)
    {
        string norm = LayoutService.NormalizePanelId(panelId);
        if (!LayoutService.IsPanelOpen(norm)) return;

        List<string> members = groupDrag && norm.Equals(LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase)
            ? CollectDockedGroupIds(norm)
            : [norm];

        foreach (string id in members)
        {
            var box = LayoutService.GetPanel(id);
            double persistedH = id.Equals(LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase) && WindowHostBridge.IsPlayerShadeMode
                ? Math.Max(220, _expandedPlayerHeight)
                : box.Height;
            LayoutService.UpdatePanelBounds(id, box.X + dx, box.Y + dy, box.Width, persistedH, save: false);
        }
        LayoutService.Save();
        WindowHostBridge.RequestSyncStageLayout(null);
    }

    static List<string> CollectDockedGroupIds(string anchorId)
    {
        var openRects = LayoutService.GetOpenPanelIds()
            .Select(id =>
            {
                var p = LayoutService.GetPanel(id);
                double h = id.Equals(LayoutService.PanelPlayer, StringComparison.OrdinalIgnoreCase) && WindowHostBridge.IsPlayerShadeMode
                    ? ShadePlayerHeight
                    : p.Height;
                return (Id: id, X: p.X, Y: p.Y, W: p.Width, H: h);
            }).ToList();

        HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase) { anchorId };
        List<string> result = [anchorId];
        Queue<(string Id, double X, double Y, double W, double H)> queue = new();

        var anchor = openRects.FirstOrDefault(r => r.Id.Equals(anchorId, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(anchor.Id)) return result;
        queue.Enqueue(anchor);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            foreach (var cand in openRects)
            {
                if (visited.Contains(cand.Id)) continue;
                if (AreAdjacentOrDocked(cur, cand))
                {
                    visited.Add(cand.Id);
                    result.Add(cand.Id);
                    queue.Enqueue(cand);
                }
            }
        }
        return result;
    }

    static bool AreAdjacentOrDocked((string Id, double X, double Y, double W, double H) a, (string Id, double X, double Y, double W, double H) b)
    {
        double aRight = a.X + a.W, aBottom = a.Y + a.H;
        double bRight = b.X + b.W, bBottom = b.Y + b.H;
        bool horizOverlap = Math.Min(aRight, bRight) - Math.Max(a.X, b.X) >= -GroupAttachThreshold;
        bool vertOverlap = Math.Min(aBottom, bBottom) - Math.Max(a.Y, b.Y) >= -GroupAttachThreshold;
        bool touchVert = horizOverlap && (Math.Abs(aBottom - b.Y) <= GroupAttachThreshold || Math.Abs(bBottom - a.Y) <= GroupAttachThreshold);
        bool touchHoriz = vertOverlap && (Math.Abs(aRight - b.X) <= GroupAttachThreshold || Math.Abs(bRight - a.X) <= GroupAttachThreshold);
        return touchVert || touchHoriz;
    }

    static async Task<string> SimulateCrossWindowDropInternalAsync(
        CrossWindowDragPayload payload, string targetPanel, double cssX, double cssY, bool copy)
    {
        if (_nativeWindow is null || _stageWebView is null) return "NO_STAGE";

        double stageX;
        double stageY;
        if (string.IsNullOrWhiteSpace(targetPanel) || string.Equals(targetPanel, "stage", StringComparison.OrdinalIgnoreCase))
        {
            stageX = cssX;
            stageY = cssY;
        }
        else
        {
            var targetBox = LayoutService.GetPanel(targetPanel);
            double relX = targetBox.X + cssX;
            double relY = targetBox.Y + cssY;
            bool relInBox = relX >= targetBox.X && relX <= targetBox.X + targetBox.Width &&
                            relY >= targetBox.Y && relY <= targetBox.Y + targetBox.Height;
            bool clientInBox = cssX >= targetBox.X && cssX <= targetBox.X + targetBox.Width &&
                               cssY >= targetBox.Y && cssY <= targetBox.Y + targetBox.Height;
            if (!relInBox && clientInBox)
            {
                stageX = cssX;
                stageY = cssY;
            }
            else
            {
                stageX = relX;
                stageY = relY;
            }
        }

        var (kind, id, idx) = await RunOnUiAsync(_nativeWindow, async () =>
        {
            string kindJson = JsonSerializer.Serialize(payload.Kind);
            string labelJson = JsonSerializer.Serialize(payload.DisplayLabel);
            string script = string.Create(
                CultureInfo.InvariantCulture,
                $"window.mcpDnd ? window.mcpDnd.inspectAt({stageX:F1}, {stageY:F1}, {kindJson}, {(copy ? "true" : "false")}, {labelJson}) : ''");
            string? raw = await _stageWebView.ExecuteScriptAsync(script);
            await _stageWebView.ExecuteScriptAsync("window.mcpDnd && window.mcpDnd.clearDrag()");
            if (string.IsNullOrWhiteSpace(raw) || raw == "null") return ("", "", -1);
            string? unescaped = JsonSerializer.Deserialize<string>(raw);
            if (string.IsNullOrWhiteSpace(unescaped)) return ("", "", -1);
            using var doc = JsonDocument.Parse(unescaped);
            var root = doc.RootElement;
            return (
                root.TryGetProperty("targetKind", out var tk) ? tk.GetString() ?? "" : "",
                root.TryGetProperty("targetId", out var ti) ? ti.GetString() ?? "" : "",
                root.TryGetProperty("targetIndex", out var tx) ? tx.GetInt32() : -1);
        });

        return ApplyPointerDrop(payload, kind, id, idx, copy);
    }

    static string ApplyPointerDrop(CrossWindowDragPayload payload, string targetKind, string targetId, int targetIndex, bool copy)
    {
        if (string.Equals(payload.Zone, "ctx-menu", StringComparison.OrdinalIgnoreCase))
            MyCoolPlayer.MainProject.UI.Studio.StudioStageController.SafeUiInvoke(MyCoolPlayer.MainProject.UI.Studio.StudioContextMenuService.DismissIfOpen);

        if (string.IsNullOrEmpty(targetKind)) return "NO_TARGET";

        if (payload.Kind == "btn" && (targetKind == "zone" || targetKind == "dock-zone"))
        {
            bool fromDock = payload.Zone.StartsWith("dock:", StringComparison.OrdinalIgnoreCase);
            bool fromBuiltInSlot = string.Equals(payload.Zone, "slot", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(payload.ItemId);

            // Moving a native dock widget directly between dock zones
            if (targetKind == "dock-zone" && !copy && !string.IsNullOrWhiteSpace(payload.ItemId) && LayoutService.DockWidgets.ContainsKey(payload.ItemId))
            {
                LayoutService.MoveDockWidget(payload.ItemId, targetId);
                return $"WIDGET_MOVED:{payload.ItemId}->{targetId}";
            }

            // Moving (not copying) a dock widget out of its dock zone into any toolbar/header zone
            if (fromDock && !copy && !string.IsNullOrWhiteSpace(payload.ItemId) && LayoutService.DockWidgets.ContainsKey(payload.ItemId))
            {
                LayoutService.RemoveDockWidget(payload.ItemId);
                LayoutService.PlaceOrMoveButton(string.Empty, string.Empty, payload.ActionId, targetId, targetIndex, copy: true);
                return $"WIDGET_TO_ZONE:{payload.ActionId}->{targetId}[{targetIndex}]";
            }

            // Cloning a dock widget into any toolbar/header/dock zone
            if (fromDock)
            {
                LayoutService.PlaceOrMoveButton(string.Empty, string.Empty, payload.ActionId, targetId, targetIndex, copy: true);
                return $"BTN_CLONED:{payload.ActionId}->{targetId}[{targetIndex}]";
            }

            // Moving or cloning a built-in UI element slot (e.g. Player Song Title, Format Badge, Header Button)
            if (fromBuiltInSlot)
            {
                if (!copy)
                    LayoutService.SetBuiltInSlotHidden(payload.ItemId, true);
                LayoutService.PlaceOrMoveButton(string.Empty, string.Empty, payload.ActionId, targetId, targetIndex, copy: true);
                return copy
                    ? $"SLOT_CLONED:{payload.ActionId}->{targetId}[{targetIndex}]"
                    : $"SLOT_MOVED:{payload.ItemId}:{payload.ActionId}->{targetId}[{targetIndex}]";
            }

            LayoutService.PlaceOrMoveButton(payload.Zone, payload.InstanceId, payload.ActionId, targetId, targetIndex, copy);
            bool movedExisting = !string.IsNullOrWhiteSpace(payload.Zone) && !string.IsNullOrWhiteSpace(payload.InstanceId);
            return movedExisting
                ? (copy ? $"BTN_CLONED:{payload.ActionId}->{targetId}[{targetIndex}]" : $"BTN_MOVED:{payload.ActionId}->{targetId}[{targetIndex}]")
                : $"BTN_PLACED:{payload.ActionId}->{targetId}[{targetIndex}]";
        }
        if (payload.Kind == "track" && targetKind == "stage-play" && !string.IsNullOrWhiteSpace(payload.FilePath))
        {
            var pl = PlaylistService.ActivePlaylist;
            TrackItem? existing = pl?.GetTracksSnapshot().FirstOrDefault(t => string.Equals(t.FilePath, payload.FilePath, StringComparison.OrdinalIgnoreCase));
            TrackItem track = existing ?? TrackItem.FromFilePath(payload.FilePath);
            if (pl is not null && existing is not null)
                _ = AudioEngine.PlayFromListAsync(pl.GetTracksSnapshot(), track, pl.Id);
            else
                _ = AudioEngine.PlayTrackAsync(track);
            return $"TRACK_PLAYING:{track.DisplayTitle}";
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

    static void HideToTrayInternal()
    {
        if (_hiddenToTray) return;
        _hiddenToTray = true;
        _hitTestEngine?.SetSuspended(true);
        if (_hwnd != IntPtr.Zero) ShowWindow(_hwnd, SwHide);
    }

    static void RestoreFromTrayInternal()
    {
        _hiddenToTray = false;
        _hitTestEngine?.SetSuspended(false);
        if (_hwnd != IntPtr.Zero)
        {
            ShowWindow(_hwnd, SwShow);
            if (IsIconic(_hwnd)) ShowWindow(_hwnd, SwRestore);
        }
        _nativeWindow?.Activate();
    }

    static void ToggleTrayVisibilityInternal()
    {
        if (_hiddenToTray) RestoreFromTrayInternal();
        else HideToTrayInternal();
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
            RegisterHotKey(hwnd, HotkeyPlayPause, ModNoRepeat, VkMediaPlayPause);
            RegisterHotKey(hwnd, HotkeyNext, ModNoRepeat, VkMediaNextTrack);
            RegisterHotKey(hwnd, HotkeyPrev, ModNoRepeat, VkMediaPrevTrack);
            RegisterHotKey(hwnd, HotkeyStop, ModNoRepeat, VkMediaStop);
        }
        catch (Exception ex)
        {
            Log($"Global media hotkey setup failed: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    static void EnsureTaskbarList()
    {
        if (_taskbarList is not null || _taskbarInitAttempted) return;
        _taskbarInitAttempted = true;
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

    static async Task WriteClipboardTextResilientAsync(string text)
    {
        Exception? lastWinRtEx = null;
        try
        {
            for (int attempt = 1; attempt <= ClipboardRetryAttempts; attempt++)
            {
                try
                {
                    var dp = new WinDataPackage();
                    dp.SetText(text);
                    WinClipboard.SetContent(dp);
                    WinClipboard.Flush();
                    return;
                }
                catch (Exception ex)
                {
                    lastWinRtEx = ex;
                    if (attempt < ClipboardRetryAttempts)
                        await Task.Delay(attempt * 30);
                }
            }
            throw lastWinRtEx ?? new InvalidOperationException("WinRT Clipboard.SetContent failed.");
        }
        catch (Exception winRtEx)
        {
            LogSafely(
                $"WinRT Clipboard.SetContent failed after {ClipboardRetryAttempts} attempts; attempting Win32 OpenClipboard fallback: {winRtEx.Message}",
                isRun: IsLogEnabled);
            try
            {
                if (!TryWriteWin32UnicodeClipboard(text))
                    throw new InvalidOperationException($"Win32 OpenClipboard/SetClipboardData failed (Win32Error={Marshal.GetLastWin32Error()}).");
                LogSafely("Clipboard write recovered via Win32 OpenClipboard(CF_UNICODETEXT) fallback.", isRun: IsLogEnabled);
            }
            catch (Exception win32Ex)
            {
                LogSafely($"All clipboard write recovery paths failed: {new AggregateException(winRtEx, win32Ex)}", isRun: IsLogEnabled);
            }
        }
    }

    static async Task<string> ReadClipboardTextResilientAsync()
    {
        Exception? lastWinRtEx = null;
        try
        {
            for (int attempt = 1; attempt <= ClipboardRetryAttempts; attempt++)
            {
                try
                {
                    WinDataPackageView content = WinClipboard.GetContent();
                    if (!content.Contains(StandardDataFormats.Text))
                        return string.Empty;
                    return await content.GetTextAsync() ?? string.Empty;
                }
                catch (Exception ex)
                {
                    lastWinRtEx = ex;
                    if (attempt < ClipboardRetryAttempts)
                        await Task.Delay(attempt * 30);
                }
            }
            throw lastWinRtEx ?? new InvalidOperationException("WinRT Clipboard.GetContent failed.");
        }
        catch (Exception winRtEx)
        {
            LogSafely(
                $"WinRT Clipboard.GetContent(Text) failed after {ClipboardRetryAttempts} attempts; attempting Win32 OpenClipboard fallback: {winRtEx.Message}",
                isRun: IsLogEnabled);
            try
            {
                if (TryReadWin32UnicodeClipboard(out string win32Text))
                {
                    LogSafely("Clipboard text read recovered via Win32 OpenClipboard(CF_UNICODETEXT) fallback.", isRun: IsLogEnabled);
                    return win32Text;
                }
            }
            catch (Exception win32Ex)
            {
                LogSafely($"Win32 clipboard text fallback failed: {new AggregateException(winRtEx, win32Ex)}", isRun: IsLogEnabled);
            }
            return string.Empty;
        }
    }

    static async Task<string[]> ReadClipboardPathsResilientAsync()
    {
        Exception? lastWinRtEx = null;
        try
        {
            for (int attempt = 1; attempt <= ClipboardRetryAttempts; attempt++)
            {
                try
                {
                    WinDataPackageView content = WinClipboard.GetContent();
                    List<string> paths = [];
                    if (content.Contains(StandardDataFormats.StorageItems))
                    {
                        var items = await content.GetStorageItemsAsync();
                        foreach (var item in items)
                        {
                            if (!string.IsNullOrWhiteSpace(item.Path))
                                paths.Add(item.Path);
                        }
                        return paths.ToArray();
                    }
                    if (content.Contains(StandardDataFormats.Text))
                    {
                        string raw = await content.GetTextAsync();
                        return ParseCandidatePathsFromText(raw);
                    }
                    return [];
                }
                catch (Exception ex)
                {
                    lastWinRtEx = ex;
                    if (attempt < ClipboardRetryAttempts)
                        await Task.Delay(attempt * 30);
                }
            }
            throw lastWinRtEx ?? new InvalidOperationException("WinRT Clipboard.GetContent(StorageItems) failed.");
        }
        catch (Exception winRtEx)
        {
            LogSafely(
                $"WinRT Clipboard.GetContent(Paths) failed after {ClipboardRetryAttempts} attempts; attempting Win32 CF_HDROP / CF_UNICODETEXT fallback: {winRtEx.Message}",
                isRun: IsLogEnabled);
            try
            {
                if (TryReadWin32HDropPaths(out string[] dropPaths) && dropPaths.Length > 0)
                {
                    LogSafely($"Clipboard paths recovered via Win32 CF_HDROP ({dropPaths.Length} item(s)).", isRun: IsLogEnabled);
                    return dropPaths;
                }
                if (TryReadWin32UnicodeClipboard(out string rawText) && !string.IsNullOrWhiteSpace(rawText))
                    return ParseCandidatePathsFromText(rawText);
            }
            catch (Exception win32Ex)
            {
                LogSafely($"Win32 clipboard paths fallback failed: {new AggregateException(winRtEx, win32Ex)}", isRun: IsLogEnabled);
            }
            return [];
        }
    }

    static string[] ParseCandidatePathsFromText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        List<string> paths = [];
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
        return paths.ToArray();
    }

    static bool TryOpenWin32ClipboardWithRetry()
    {
        for (int attempt = 0; attempt < ClipboardRetryAttempts; attempt++)
        {
            if (_hwnd != IntPtr.Zero && OpenClipboard(_hwnd))
                return true;
            if (OpenClipboard(IntPtr.Zero))
                return true;
            Thread.Sleep(20 * (attempt + 1));
        }
        return false;
    }

    static bool TryWriteWin32UnicodeClipboard(string text)
    {
        if (!TryOpenWin32ClipboardWithRetry())
            return false;

        IntPtr hGlobal = IntPtr.Zero;
        try
        {
            EmptyClipboard();
            int charCount = text.Length + 1;
            nuint byteCount = (nuint)(charCount * sizeof(char));
            hGlobal = GlobalAlloc(GmemMoveable, byteCount);
            if (hGlobal == IntPtr.Zero) return false;

            IntPtr locked = GlobalLock(hGlobal);
            if (locked == IntPtr.Zero) return false;
            try
            {
                Marshal.Copy(text.ToCharArray(), 0, locked, text.Length);
                Marshal.WriteInt16(locked, text.Length * sizeof(char), 0);
            }
            finally
            {
                GlobalUnlock(hGlobal);
            }

            IntPtr result = SetClipboardData(CfUnicodeText, hGlobal);
            if (result != IntPtr.Zero)
            {
                hGlobal = IntPtr.Zero; // System now owns the HGLOBAL memory block
                return true;
            }
            return false;
        }
        finally
        {
            if (hGlobal != IntPtr.Zero)
                GlobalFree(hGlobal);
            CloseClipboard();
        }
    }

    static bool TryReadWin32UnicodeClipboard(out string text)
    {
        text = string.Empty;
        if (!IsClipboardFormatAvailable(CfUnicodeText) || !TryOpenWin32ClipboardWithRetry())
            return false;

        try
        {
            IntPtr handle = GetClipboardData(CfUnicodeText);
            if (handle == IntPtr.Zero) return false;
            IntPtr locked = GlobalLock(handle);
            if (locked == IntPtr.Zero) return false;
            try
            {
                text = Marshal.PtrToStringUni(locked) ?? string.Empty;
                return true;
            }
            finally
            {
                GlobalUnlock(handle);
            }
        }
        finally
        {
            CloseClipboard();
        }
    }

    static bool TryReadWin32HDropPaths(out string[] paths)
    {
        paths = [];
        if (!IsClipboardFormatAvailable(CfHDrop) || !TryOpenWin32ClipboardWithRetry())
            return false;

        try
        {
            IntPtr hDrop = GetClipboardData(CfHDrop);
            if (hDrop == IntPtr.Zero) return false;
            uint count = DragQueryFileW(hDrop, 0xFFFFFFFF, null, 0);
            if (count == 0) return false;

            List<string> list = new((int)Math.Min(count, 20000));
            char[] buffer = new char[1024];
            for (uint i = 0; i < count; i++)
            {
                uint needed = DragQueryFileW(hDrop, i, null, 0);
                if (needed == 0) continue;
                if (buffer.Length <= needed)
                    buffer = new char[needed + 4];
                uint copied = DragQueryFileW(hDrop, i, buffer, (uint)buffer.Length);
                if (copied > 0)
                {
                    string p = new(buffer, 0, (int)copied);
                    if (!string.IsNullOrWhiteSpace(p))
                        list.Add(p);
                }
            }
            paths = list.ToArray();
            return paths.Length > 0;
        }
        finally
        {
            CloseClipboard();
        }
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

    #region Native Interop
    delegate IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, nuint dwRefData);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct STYLESTRUCT { public uint styleOld, styleNew; }
    [StructLayout(LayoutKind.Sequential)]
    struct DWM_BLURBEHIND
    {
        public uint dwFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fEnable;
        public IntPtr hRgnBlur;
        [MarshalAs(UnmanagedType.Bool)] public bool fTransitionOnMaximized;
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

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetWindowTextW(IntPtr hWnd, string lpString);
    static void StartGlobalChordWatcher()
    {
        StopGlobalChordWatcher();
        HotkeyRegistry.BindingsChanged += RebuildCompiledGlobalChords;
        RebuildCompiledGlobalChords();

        var cts = new CancellationTokenSource();
        _globalChordCts = cts;
        CancellationToken ct = cts.Token;

        _ = Task.Run(async () =>
        {
            PeriodicTimer? timer = null;
            try
            {
                timer = new PeriodicTimer(TimeSpan.FromMilliseconds(22));
                while (!ct.IsCancellationRequested && await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    List<CompiledGlobalChord> snapshot;
                    lock (GlobalChordLock)
                        snapshot = _compiledGlobalChords;

                    if (snapshot.Count == 0)
                    {
                        await Task.Delay(200, ct).ConfigureAwait(false);
                        continue;
                    }

                    bool isForeground = _hwnd != IntPtr.Zero && GetForegroundWindow() == _hwnd;
                    bool ctrlDown = (GetAsyncKeyState(VkControl) & 0x8000) != 0;
                    bool altDown = (GetAsyncKeyState(VkMenu) & 0x8000) != 0;
                    bool rAltDown = (GetAsyncKeyState(VkRMenu) & 0x8000) != 0;
                    bool shiftDown = (GetAsyncKeyState(VkShift) & 0x8000) != 0;
                    bool altGrDown = rAltDown || (ctrlDown && altDown);

                    foreach (var chord in snapshot)
                    {
                        bool nonModsDown = true;
                        for (int i = 0; i < chord.NonModifierVks.Length; i++)
                        {
                            if ((GetAsyncKeyState(chord.NonModifierVks[i]) & 0x8000) == 0)
                            {
                                nonModsDown = false;
                                break;
                            }
                        }

                        if (!nonModsDown)
                        {
                            lock (GlobalChordLock)
                                LatchedGlobalActions.Remove(chord.ActionId);
                            continue;
                        }

                        bool modsMatch = chord.NeedShift == shiftDown &&
                            (chord.NeedAltGr
                                ? altGrDown
                                : (chord.NeedCtrl == ctrlDown && chord.NeedAlt == altDown));

                        if (!modsMatch)
                        {
                            if (chord.NonModifierVks.Length == 0)
                            {
                                lock (GlobalChordLock)
                                    LatchedGlobalActions.Remove(chord.ActionId);
                            }
                            continue;
                        }

                        if (isForeground)
                            continue;

                        bool shouldFire;
                        lock (GlobalChordLock)
                            shouldFire = LatchedGlobalActions.Add(chord.ActionId);

                        if (shouldFire)
                        {
                            string actionId = chord.ActionId;
                            Log($"Global chord matched in background; actionId={actionId}", isRun: IsLogEnabled);
                            if (_nativeWindow is { DispatcherQueue: { } dq })
                                dq.TryEnqueue(() => WindowHostBridge.RaiseGlobalHotkeyTriggered(actionId));
                            else
                                WindowHostBridge.RaiseGlobalHotkeyTriggered(actionId);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { LogSafely($"Global chord watcher loop failed: {ex.Message}", isRun: IsLogEnabled); }
            finally
            {
                try { timer?.Dispose(); }
                catch (ObjectDisposedException) { }
            }
        }, ct);
    }

    static void StopGlobalChordWatcher()
    {
        HotkeyRegistry.BindingsChanged -= RebuildCompiledGlobalChords;
        var cts = Interlocked.Exchange(ref _globalChordCts, null);
        if (cts is not null)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
            try { cts.Dispose(); }
            catch (ObjectDisposedException) { }
        }
        lock (GlobalChordLock)
            LatchedGlobalActions.Clear();
    }

    static void RebuildCompiledGlobalChords()
    {
        var bindings = HotkeyRegistry.GetAllGlobalBindings();
        List<CompiledGlobalChord> compiled = new(bindings.Count);
        foreach (var entry in bindings)
        {
            if (TryCompileGlobalChord(entry.Key, entry.Value, out var chord))
                compiled.Add(chord);
        }

        lock (GlobalChordLock)
        {
            _compiledGlobalChords = compiled;
            LatchedGlobalActions.Clear();
        }
        Log($"Rebuilt Win32 global chord watcher table; count={compiled.Count}", isRun: IsLogEnabled);
    }

    static bool TryCompileGlobalChord(string actionId, string chordText, out CompiledGlobalChord compiled)
    {
        compiled = default!;
        var tokens = HotkeyRegistry.ParseChordTokens(chordText);
        if (tokens.Count == 0)
            return false;

        bool needCtrl = false;
        bool needAlt = false;
        bool needShift = false;
        bool needAltGr = false;
        HashSet<int> vks = [];

        foreach (string token in tokens)
        {
            switch (token)
            {
                case "Ctrl": needCtrl = true; break;
                case "Alt": needAlt = true; break;
                case "Shift": needShift = true; break;
                case "AltGr": needAltGr = true; break;
                default:
                    int vk = ResolveWin32VirtualKey(token);
                    if (vk <= 0)
                    {
                        Log($"Skipping unmappable global chord token '{token}' for action '{actionId}' ({chordText})", LogLevel.Warning, isRun: IsLogEnabled);
                        return false;
                    }
                    vks.Add(vk);
                    break;
            }
        }

        if (vks.Count == 0 && !needCtrl && !needAlt && !needShift && !needAltGr)
            return false;

        compiled = new CompiledGlobalChord(actionId, needCtrl, needAlt, needShift, needAltGr, [.. vks]);
        return true;
    }

    static int ResolveWin32VirtualKey(string token)
    {
        switch (token)
        {
            case "Space": return 0x20;
            case "Enter": return 0x0D;
            case "Escape": return 0x1B;
            case "Backspace": return 0x08;
            case "Delete": return 0x2E;
            case "Tab": return 0x09;
            case "Home": return 0x24;
            case "End": return 0x23;
            case "PageUp": return 0x21;
            case "PageDown": return 0x22;
            case "ArrowLeft": return 0x25;
            case "ArrowUp": return 0x26;
            case "ArrowRight": return 0x27;
            case "ArrowDown": return 0x28;
            case "Plus":
            {
                short mapped = VkKeyScanW('+');
                int vk = mapped & 0xFF;
                return vk is > 0 and < 0xFF ? vk : 0xBB;
            }
            case "Minus":
            {
                short mapped = VkKeyScanW('-');
                int vk = mapped & 0xFF;
                return vk is > 0 and < 0xFF ? vk : 0xBD;
            }
        }

        if (token.Length is 2 or 3 && token[0] == 'F' &&
            int.TryParse(token[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int fnNum) &&
            fnNum is >= 1 and <= 24)
            return 0x70 + (fnNum - 1);

        if (token.Length == 1)
        {
            char ch = token[0];
            if (ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z')
                return char.ToUpperInvariant(ch);
            if (ch is >= '0' and <= '9')
                return ch;

            short lowerScan = VkKeyScanW(char.ToLower(ch, TurkishCulture));
            int lowerVk = lowerScan & 0xFF;
            if (lowerVk is > 0 and < 0xFF)
                return lowerVk;

            short rawScan = VkKeyScanW(ch);
            int rawVk = rawScan & 0xFF;
            if (rawVk is > 0 and < 0xFF)
                return rawVk;
        }

        return 0;
    }

    const int VkShift = 0x10;
    const int VkControl = 0x11;
    const int VkMenu = 0x12;
    const int VkRMenu = 0xA5;

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScanW(char ch);
    [DllImport("user32.dll", SetLastError = true)] static extern bool OpenClipboard(IntPtr hWndNewOwner);
    [DllImport("user32.dll", SetLastError = true)] static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr GetClipboardData(uint uFormat);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GlobalAlloc(uint uFlags, nuint dwBytes);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GlobalLock(IntPtr hMem);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GlobalUnlock(IntPtr hMem);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GlobalFree(IntPtr hMem);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern uint DragQueryFileW(IntPtr hDrop, uint iFile, [Out] char[]? lpszFile, uint cch);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr ho);
    [DllImport("gdi32.dll")] static extern bool PatBlt(IntPtr hdc, int x, int y, int w, int h, uint rop);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    [DllImport("dwmapi.dll")] static extern int DwmEnableBlurBehindWindow(IntPtr hWnd, ref DWM_BLURBEHIND pBlurBehind);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, nuint uIdSubclass, nuint dwRefData);
    [DllImport("comctl32.dll")] static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, nuint uIdSubclass);
    [DllImport("comctl32.dll")] static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);
    #endregion
}
#endif
