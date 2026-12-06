#if WINDOWS
using System.Runtime.InteropServices;

namespace MyCoolPlayer.Platforms.Windows;

/// <summary>
/// Native Win32 notification area (system tray) icon and right-click context menu using Shell_NotifyIconW.
/// Zero third-party dependencies, guaranteed cleanup on shutdown (no ghost icons).
/// </summary>
internal static class WindowsTrayService
{
    const bool IsLogEnabled = true;
    public const uint WM_TRAYICON = 0x8042; // WM_APP + 0x42

    const uint NIM_ADD = 0x00000000;
    const uint NIM_MODIFY = 0x00000001;
    const uint NIM_DELETE = 0x00000002;

    const uint NIF_MESSAGE = 0x00000001;
    const uint NIF_ICON = 0x00000002;
    const uint NIF_TIP = 0x00000004;

    const uint WM_LBUTTONUP = 0x0202;
    const uint WM_LBUTTONDBLCLK = 0x0203;
    const uint WM_RBUTTONUP = 0x0205;
    const uint WM_CONTEXTMENU = 0x007B;

    const uint IMAGE_ICON = 1;
    const uint LR_LOADFROMFILE = 0x00000010;
    const uint LR_DEFAULTSIZE = 0x00000040;

    const uint MF_STRING = 0x00000000;
    const uint MF_SEPARATOR = 0x00000800;
    const uint MF_GRAYED = 0x00000001;

    const uint TPM_RIGHTBUTTON = 0x0002;
    const uint TPM_RETURNCMD = 0x0100;
    const uint TPM_NONOTIFY = 0x0080;

    const uint CMD_PLAY_PAUSE = 1001;
    const uint CMD_NEXT = 1002;
    const uint CMD_PREV = 1003;
    const uint CMD_STOP = 1004;
    const uint CMD_TOGGLE_SHOW = 1005;
    const uint CMD_EXIT = 1006;

    const uint TrayIconUid = 0x4D435001;

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadImageW(IntPtr hInst, string lpszName, uint uType, int cxDesired, int cyDesired, uint fuLoad);

    [DllImport("user32.dll")]
    static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    static extern uint TrackPopupMenuEx(IntPtr hMenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint RegisterWindowMessageW(string lpString);

    static IntPtr _hwnd;
    static IntPtr _ownedIcon;
    static IntPtr _activeIcon;
    static bool _installed;
    static uint _wmTaskbarCreated;
    static string _lastTip = "MyCoolPlayer";

    static Action? _onToggleShow;
    static Action? _onPlayPause;
    static Action? _onNext;
    static Action? _onPrev;
    static Action? _onStop;
    static Action? _onExit;
    static Func<bool>? _isHidden;
    static Func<bool>? _isPlaying;

    public static bool IsActive => _installed;

    public static void Initialize(
        IntPtr hwnd,
        Action onToggleShow,
        Action onPlayPause,
        Action onNext,
        Action onPrev,
        Action onStop,
        Action onExit,
        Func<bool> isHidden,
        Func<bool> isPlaying)
    {
        if (hwnd == IntPtr.Zero || _installed) return;

        _hwnd = hwnd;
        _onToggleShow = onToggleShow;
        _onPlayPause = onPlayPause;
        _onNext = onNext;
        _onPrev = onPrev;
        _onStop = onStop;
        _onExit = onExit;
        _isHidden = isHidden;
        _isPlaying = isPlaying;

        _wmTaskbarCreated = RegisterWindowMessageW("TaskbarCreated");

        string iconPath = Path.Combine(AppContext.BaseDirectory, "icon.ico");
        if (File.Exists(iconPath))
            _ownedIcon = LoadImageW(IntPtr.Zero, iconPath, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);

        _activeIcon = _ownedIcon != IntPtr.Zero ? _ownedIcon : LoadIconW(IntPtr.Zero, new IntPtr(32512));

        var nid = BuildData(NIF_MESSAGE | NIF_ICON | NIF_TIP, "MyCoolPlayer");
        _installed = Shell_NotifyIconW(NIM_ADD, ref nid);
        if (!_installed)
        {
            // Shell notification area may already have a stale slot or momentarily reject NIM_ADD; try modify or delete+re-add
            if (Shell_NotifyIconW(NIM_MODIFY, ref nid))
            {
                _installed = true;
            }
            else
            {
                var cleanupNid = BuildData(0, string.Empty);
                _ = Shell_NotifyIconW(NIM_DELETE, ref cleanupNid);
                _installed = Shell_NotifyIconW(NIM_ADD, ref nid);
            }
        }
        if (!_installed && _ownedIcon != IntPtr.Zero)
        {
            LogSafely("WindowsTrayService Shell_NotifyIconW registration failed; releasing icon handle.", isRun: IsLogEnabled);
            DestroyIcon(_ownedIcon);
            _ownedIcon = IntPtr.Zero;
            _activeIcon = IntPtr.Zero;
        }
    }

    public static void UpdateTooltip(string title)
    {
        if (_hwnd == IntPtr.Zero || _activeIcon == IntPtr.Zero) return;
        string trimmed = string.IsNullOrWhiteSpace(title) ? "MyCoolPlayer" : title.Trim();
        if (trimmed.Length > 120) trimmed = trimmed[..119] + "…";
        if (_installed && string.Equals(_lastTip, trimmed, StringComparison.Ordinal)) return;
        _lastTip = trimmed;

        var nid = BuildData(NIF_TIP, trimmed);
        if (!_installed || !Shell_NotifyIconW(NIM_MODIFY, ref nid))
        {
            var readdNid = BuildData(NIF_MESSAGE | NIF_ICON | NIF_TIP, trimmed);
            _installed = Shell_NotifyIconW(NIM_ADD, ref readdNid);
        }
    }

    public static bool HandleWindowMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (_wmTaskbarCreated != 0 && msg == _wmTaskbarCreated && _hwnd != IntPtr.Zero && _activeIcon != IntPtr.Zero)
        {
            var nid = BuildData(NIF_MESSAGE | NIF_ICON | NIF_TIP, _lastTip);
            _installed = Shell_NotifyIconW(NIM_ADD, ref nid);
            return false;
        }

        if (msg != WM_TRAYICON || !_installed) return false;
        uint ev = unchecked((uint)(lParam.ToInt64() & 0xFFFF));

        if (ev == WM_LBUTTONUP)
        {
            _onToggleShow?.Invoke();
            return true;
        }
        if (ev is WM_RBUTTONUP or WM_CONTEXTMENU)
        {
            ShowNativeContextMenu(hWnd);
            return true;
        }
        return true;
    }

    static void ShowNativeContextMenu(IntPtr hWnd)
    {
        IntPtr menu = CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            string header = _lastTip.Length > 48 ? _lastTip[..47] + "…" : _lastTip;
            bool playing = _isPlaying?.Invoke() ?? false;
            bool hidden = _isHidden?.Invoke() ?? false;

            AppendMenuW(menu, MF_STRING | MF_GRAYED, UIntPtr.Zero, header);
            AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenuW(menu, MF_STRING, new UIntPtr(CMD_PLAY_PAUSE), playing ? Strings.Pause : Strings.Play);
            AppendMenuW(menu, MF_STRING, new UIntPtr(CMD_NEXT), Strings.NextTrackLabel);
            AppendMenuW(menu, MF_STRING, new UIntPtr(CMD_PREV), Strings.PreviousTrackLabel);
            AppendMenuW(menu, MF_STRING, new UIntPtr(CMD_STOP), Strings.Stop);
            AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenuW(menu, MF_STRING, new UIntPtr(CMD_TOGGLE_SHOW), hidden ? Strings.ShowWindowsLabel : Strings.HideToTrayLabel);
            AppendMenuW(menu, MF_STRING, new UIntPtr(CMD_EXIT), Strings.ExitLabel);

            GetCursorPos(out POINT pt);
            SetForegroundWindow(hWnd);
            uint cmd = TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY, pt.X, pt.Y, hWnd, IntPtr.Zero);
            PostMessageW(hWnd, 0x0000, IntPtr.Zero, IntPtr.Zero); // Dismiss tray menu cleanly per Win32 KB135788

            switch (cmd)
            {
                case CMD_PLAY_PAUSE: _onPlayPause?.Invoke(); break;
                case CMD_NEXT: _onNext?.Invoke(); break;
                case CMD_PREV: _onPrev?.Invoke(); break;
                case CMD_STOP: _onStop?.Invoke(); break;
                case CMD_TOGGLE_SHOW: _onToggleShow?.Invoke(); break;
                case CMD_EXIT: _onExit?.Invoke(); break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public static void Dispose()
    {
        if (_installed && _hwnd != IntPtr.Zero)
        {
            var nid = BuildData(0, string.Empty);
            try { Shell_NotifyIconW(NIM_DELETE, ref nid); }
            catch (Exception ex) { Log($"Tray icon remove failed: {ex.Message}", isRun: IsLogEnabled); }
            _installed = false;
        }
        if (_ownedIcon != IntPtr.Zero)
        {
            try { DestroyIcon(_ownedIcon); }
            catch (Exception ex) { Log($"Tray icon destroy failed: {ex.Message}", isRun: IsLogEnabled); }
            _ownedIcon = IntPtr.Zero;
        }
        _activeIcon = IntPtr.Zero;
        _hwnd = IntPtr.Zero;
    }

    static NOTIFYICONDATAW BuildData(uint flags, string tip) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _hwnd,
        uID = TrayIconUid,
        uFlags = flags,
        uCallbackMessage = WM_TRAYICON,
        hIcon = _activeIcon,
        szTip = tip,
        szInfo = string.Empty,
        szInfoTitle = string.Empty
    };
}
#endif
