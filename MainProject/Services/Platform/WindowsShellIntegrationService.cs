using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace MyCoolPlayer.MainProject.Services.Platform;

/// <summary>
/// Per-user (HKCU, zero admin required) Windows Explorer shell integration:
/// registers .mcppl playlist file association plus "MyCoolPlayer ile Çal" context menu entries on audio files and folders.
/// Only invoked explicitly on user request and fully reversible.
/// </summary>
public static class WindowsShellIntegrationService
{
    const bool IsLogEnabled = true;
    const string ProgId = "MyCoolPlayer.Playlist";
    const string ExtKey = @"Software\Classes\.mcppl";
    const string ProgKey = @"Software\Classes\" + ProgId;
    const string AudioShellKey = @"Software\Classes\SystemFileAssociations\audio\shell\MyCoolPlayerPlay";
    const string DirShellKey = @"Software\Classes\Directory\shell\MyCoolPlayerPlay";

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    public static string ResolveLauncherExePath()
    {
        string portableRootExe = Path.Combine(AppPaths.Root, "MyCoolPlayer.exe");
        if (File.Exists(portableRootExe)) return portableRootExe;
        return Environment.ProcessPath ?? portableRootExe;
    }

    public static bool IsRegistered()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(ProgKey + @"\shell\open\command");
            if (key?.GetValue(null) is not string s || string.IsNullOrWhiteSpace(s)) return false;
            string trimmed = s.Trim();
            string exePath;
            if (trimmed.StartsWith('"'))
            {
                int close = trimmed.IndexOf('"', 1);
                if (close <= 1) return false;
                exePath = trimmed[1..close];
            }
            else
            {
                int space = trimmed.IndexOf(' ');
                exePath = space > 0 ? trimmed[..space] : trimmed;
            }
            return !string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath);
        }
        catch (Exception ex)
        {
            LogSafely($"WindowsShellIntegrationService.IsRegistered check failed: {ex.Message}", isRun: IsLogEnabled);
            return false;
        }
    }

    public static bool Register()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            WriteRegistrationKeys();
            NotifyShellChanged();
            return true;
        }
        catch (Exception primaryEx)
        {
            LogSafely($"WindowsShellIntegrationService.Register attempt 1 failed; retrying after cleanup: {primaryEx.Message}", isRun: IsLogEnabled);
            try
            {
                Thread.Sleep(35);
                WriteRegistrationKeys();
                NotifyShellChanged();
                return true;
            }
            catch (Exception retryEx)
            {
                LogSafely($"WindowsShellIntegrationService.Register failed: {new AggregateException(primaryEx, retryEx)}", isRun: IsLogEnabled);
                return false;
            }
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void WriteRegistrationKeys()
    {
        string exe = ResolveLauncherExePath();
        string cmd = $"\"{exe}\" \"%1\"";

        using (var ext = Registry.CurrentUser.CreateSubKey(ExtKey))
            ext.SetValue(null, ProgId);

        using (var prog = Registry.CurrentUser.CreateSubKey(ProgKey))
            prog.SetValue(null, "MyCoolPlayer Playlist (.mcppl)");
        using (var icon = Registry.CurrentUser.CreateSubKey(ProgKey + @"\DefaultIcon"))
            icon.SetValue(null, $"\"{exe}\",0");
        using (var open = Registry.CurrentUser.CreateSubKey(ProgKey + @"\shell\open\command"))
            open.SetValue(null, cmd);

        string menuLabel = LocManager.Current == "tr" ? "MyCoolPlayer ile Çal" : "Play with MyCoolPlayer";
        foreach (string shellKey in new[] { AudioShellKey, DirShellKey })
        {
            using var sk = Registry.CurrentUser.CreateSubKey(shellKey);
            sk.SetValue(null, menuLabel);
            sk.SetValue("Icon", $"\"{exe}\",0");
            using var skCmd = Registry.CurrentUser.CreateSubKey(shellKey + @"\command");
            skCmd.SetValue(null, cmd);
        }
    }

    public static bool Unregister()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            foreach (string sub in new[] { ExtKey, ProgKey, AudioShellKey, DirShellKey })
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(sub, throwOnMissingSubKey: false); }
                catch (Exception ex) { Log($"Shell registry delete failed for '{sub}': {ex.Message}", isRun: IsLogEnabled); }
            }
            NotifyShellChanged();
            return true;
        }
        catch (Exception ex)
        {
            Log($"WindowsShellIntegrationService.Unregister failed: {ex.Message}", isRun: IsLogEnabled);
            return false;
        }
    }

    static void NotifyShellChanged()
    {
        try { SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero); }
        catch (Exception ex) { Log($"SHChangeNotify failed: {ex.Message}", isRun: IsLogEnabled); }
    }
}
