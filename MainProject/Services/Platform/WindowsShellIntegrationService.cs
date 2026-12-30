using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace MyCoolPlayer.MainProject.Services.Platform;

/// <summary>
/// Per-user (HKCU, zero admin required) Windows Explorer shell integration:
/// registers the <c>.mcppl</c> playlist association and the native Win32 COM context menu extension
/// (<c>MyCoolPlayerShellExt.dll</c>) for multi-extension media files and folders via shadow-copy deployment in <c>AppCache\ShellExt</c>.
/// </summary>
public static class WindowsShellIntegrationService
{
    const bool IsLogEnabled = true;
    const string ProgId = "MyCoolPlayer.Playlist";
    const string ExtKey = @"Software\Classes\.mcppl";
    const string ProgKey = @"Software\Classes\" + ProgId;

    const string ShellExtClsid = "{E4C8A9D1-7B3F-4E2A-9C51-8F2D6A1B4E90}";
    const string ClsidKey = @"Software\Classes\CLSID\" + ShellExtClsid;
    const string ClsidInprocKey = ClsidKey + @"\InprocServer32";
    const string AllFilesHandlerKey = @"Software\Classes\*\shellex\ContextMenuHandlers\MyCoolPlayer";
    const string DirectoryHandlerKey = @"Software\Classes\Directory\shellex\ContextMenuHandlers\MyCoolPlayer";
    const string ShellExtConfigKey = @"Software\MyCoolPlayer\ShellExt";

    // Legacy static keys removed during Register and Unregister to prevent duplicate menu entries
    const string LegacyAudioShellKey = @"Software\Classes\SystemFileAssociations\audio\shell\MyCoolPlayerPlay";
    const string LegacyDirShellKey = @"Software\Classes\Directory\shell\MyCoolPlayerPlay";

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    /// <summary>Resolves the portable launcher <c>MyCoolPlayer.exe</c> path for shell invocations.</summary>
    /// <returns>Absolute path to <c>MyCoolPlayer.exe</c>.</returns>
    public static string ResolveLauncherExePath()
    {
        string portableRootExe = Path.Combine(AppPaths.Root, "MyCoolPlayer.exe");
        if (File.Exists(portableRootExe)) return portableRootExe;
        return Environment.ProcessPath ?? portableRootExe;
    }

    /// <summary>Resolves the shipped native <c>MyCoolPlayerShellExt.dll</c> binary inside the portable installation.</summary>
    /// <returns>Absolute path to the source COM DLL if found; otherwise <see langword="null"/>.</returns>
    public static string? ResolveSourceShellExtDllPath()
    {
        string[] candidates =
        [
            Path.Combine(AppPaths.PayloadDirectory, "ShellExt", "MyCoolPlayerShellExt.dll"),
            Path.Combine(AppPaths.Root, "ShellExt", "MyCoolPlayerShellExt.dll"),
            Path.Combine(AppPaths.Root, "MyCoolPlayerShellExt.dll")
        ];

        for (int i = 0; i < candidates.Length; i++)
        {
            if (File.Exists(candidates[i]))
                return candidates[i];
        }
        return null;
    }

    /// <summary>Checks whether both the <c>.mcppl</c> association and the native COM Shell Extension are registered and point to existing binaries.</summary>
    /// <returns><see langword="true"/> when registration is complete and valid; otherwise <see langword="false"/>.</returns>
    public static bool IsRegistered()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var progCmd = Registry.CurrentUser.OpenSubKey(ProgKey + @"\shell\open\command");
            if (progCmd?.GetValue(null) is not string s || string.IsNullOrWhiteSpace(s)) return false;
            string exePath = ExtractCommandExecutable(s);
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return false;

            using var inproc = Registry.CurrentUser.OpenSubKey(ClsidInprocKey);
            if (inproc?.GetValue(null) is not string dllPath || string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
                return false;

            using var allHandler = Registry.CurrentUser.OpenSubKey(AllFilesHandlerKey);
            if (!string.Equals(allHandler?.GetValue(null) as string, ShellExtClsid, StringComparison.OrdinalIgnoreCase))
                return false;

            using var dirHandler = Registry.CurrentUser.OpenSubKey(DirectoryHandlerKey);
            if (!string.Equals(dirHandler?.GetValue(null) as string, ShellExtClsid, StringComparison.OrdinalIgnoreCase))
                return false;

            using var cfg = Registry.CurrentUser.OpenSubKey(ShellExtConfigKey);
            string? pipeName = cfg?.GetValue("PipeName") as string;
            return !string.IsNullOrWhiteSpace(pipeName);
        }
        catch (Exception ex)
        {
            LogSafely($"WindowsShellIntegrationService.IsRegistered check failed: {ex.Message}", isRun: IsLogEnabled);
            return false;
        }
    }

    /// <summary>
    /// Automatically updates an already-active HKCU shell registration when the portable folder moved or a newer
    /// <c>MyCoolPlayerShellExt.dll</c> build is available, without restarting <c>explorer.exe</c>.
    /// </summary>
    public static void RefreshRegistrationIfActive()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (string.Equals(Environment.GetEnvironmentVariable("MCP_DEBUG_API"), "1", StringComparison.Ordinal))
            return;
        try
        {
            bool hasExistingRegistration;
            using (var clsid = Registry.CurrentUser.OpenSubKey(ClsidKey))
            using (var prog = Registry.CurrentUser.OpenSubKey(ProgKey + @"\shell\open\command"))
            {
                hasExistingRegistration = clsid is not null || prog is not null;
            }

            if (!hasExistingRegistration)
                return;

            string? sourceDll = ResolveSourceShellExtDllPath();
            if (sourceDll is null)
                return;

            string expectedExe = ResolveLauncherExePath();
            string expectedPipe = SingleInstanceService.GetPipeName();
            string expectedShadowDll = ComputeShadowCopyPath(sourceDll);

            using var inproc = Registry.CurrentUser.OpenSubKey(ClsidInprocKey);
            using var cfg = Registry.CurrentUser.OpenSubKey(ShellExtConfigKey);
            string? currentDll = inproc?.GetValue(null) as string;
            string? currentExe = cfg?.GetValue("AppExePath") as string;
            string? currentPipe = cfg?.GetValue("PipeName") as string;

            bool upToDate = IsRegistered()
                && string.Equals(currentDll, expectedShadowDll, StringComparison.OrdinalIgnoreCase)
                && string.Equals(currentExe, expectedExe, StringComparison.OrdinalIgnoreCase)
                && string.Equals(currentPipe, expectedPipe, StringComparison.Ordinal);

            if (!upToDate)
            {
                Log($"Refreshing active HKCU shell registration for current portable root; dll='{expectedShadowDll}'", isRun: IsLogEnabled);
                _ = Register();
            }
        }
        catch (Exception ex)
        {
            LogSafely($"WindowsShellIntegrationService.RefreshRegistrationIfActive failed: {ex.Message}", isRun: IsLogEnabled);
        }
    }

    /// <summary>Registers the <c>.mcppl</c> association and native COM context menu extension under <c>HKCU</c>.</summary>
    /// <returns><see langword="true"/> on success; otherwise <see langword="false"/>.</returns>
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
            LogSafely($"WindowsShellIntegrationService.Register attempt 1 failed; retrying: {primaryEx.Message}", isRun: IsLogEnabled);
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
        string sourceDll = ResolveSourceShellExtDllPath()
            ?? throw new FileNotFoundException("Native shell extension MyCoolPlayerShellExt.dll was not found beside the application.");
        string deployedDll = DeployShadowCopyShellExtDll(sourceDll);
        string pipeName = SingleInstanceService.GetPipeName();

        // 1. Keep .mcppl playlist file association intact
        using (var ext = Registry.CurrentUser.CreateSubKey(ExtKey))
            ext.SetValue(null, ProgId);

        using (var prog = Registry.CurrentUser.CreateSubKey(ProgKey))
            prog.SetValue(null, "MyCoolPlayer Playlist (.mcppl)");
        using (var icon = Registry.CurrentUser.CreateSubKey(ProgKey + @"\DefaultIcon"))
            icon.SetValue(null, $"\"{exe}\",0");
        using (var open = Registry.CurrentUser.CreateSubKey(ProgKey + @"\shell\open\command"))
            open.SetValue(null, cmd);

        // 2. Register native Win32 COM Shell Extension under HKCU (zero admin required)
        using (var clsid = Registry.CurrentUser.CreateSubKey(ClsidKey))
            clsid.SetValue(null, "MyCoolPlayer Shell Extension");
        using (var inproc = Registry.CurrentUser.CreateSubKey(ClsidInprocKey))
        {
            inproc.SetValue(null, deployedDll);
            inproc.SetValue("ThreadingModel", "Apartment");
        }

        using (var allFiles = Registry.CurrentUser.CreateSubKey(AllFilesHandlerKey))
            allFiles.SetValue(null, ShellExtClsid);
        using (var dirs = Registry.CurrentUser.CreateSubKey(DirectoryHandlerKey))
            dirs.SetValue(null, ShellExtClsid);

        using (var cfg = Registry.CurrentUser.CreateSubKey(ShellExtConfigKey))
        {
            cfg.SetValue("AppExePath", exe);
            cfg.SetValue("PipeName", pipeName);
        }

        // 3. Remove legacy static per-type context menu keys so Explorer shows only the COM extension
        DeleteSubKeyTreeSafe(LegacyAudioShellKey);
        DeleteSubKeyTreeSafe(LegacyDirShellKey);

        Log($"Registered HKCU COM Shell Extension; dll='{deployedDll}'; pipe='{pipeName}'; exe='{exe}'", isRun: IsLogEnabled);
    }

    /// <summary>Removes all <c>HKCU</c> shell association and COM context menu registration keys written by MyCoolPlayer.</summary>
    /// <returns><see langword="true"/> on success; otherwise <see langword="false"/>.</returns>
    public static bool Unregister()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            string[] keysToRemove =
            [
                ExtKey,
                ProgKey,
                AllFilesHandlerKey,
                DirectoryHandlerKey,
                ClsidKey,
                ShellExtConfigKey,
                LegacyAudioShellKey,
                LegacyDirShellKey
            ];

            for (int i = 0; i < keysToRemove.Length; i++)
                DeleteSubKeyTreeSafe(keysToRemove[i]);

            NotifyShellChanged();
            Log("Unregistered HKCU COM Shell Extension and playlist association.", isRun: IsLogEnabled);
            return true;
        }
        catch (Exception ex)
        {
            Log($"WindowsShellIntegrationService.Unregister failed: {ex.Message}", isRun: IsLogEnabled);
            return false;
        }
    }

    static string ComputeShadowCopyPath(string sourceDll)
    {
        byte[] bytes = File.ReadAllBytes(sourceDll);
        string shortHash = Convert.ToHexString(SHA256.HashData(bytes))[..8].ToLowerInvariant();
        return Path.Combine(AppPaths.AppCache, "ShellExt", $"MyCoolPlayerShellExt_{shortHash}.dll");
    }

    static string DeployShadowCopyShellExtDll(string sourceDll)
    {
        string targetPath = ComputeShadowCopyPath(sourceDll);
        string targetDir = Path.GetDirectoryName(targetPath)!;
        Directory.CreateDirectory(targetDir);

        if (!File.Exists(targetPath))
            File.Copy(sourceDll, targetPath, overwrite: false);

        return targetPath;
    }

    static string ExtractCommandExecutable(string commandLine)
    {
        string trimmed = commandLine.Trim();
        if (trimmed.StartsWith('"'))
        {
            int close = trimmed.IndexOf('"', 1);
            return close > 1 ? trimmed[1..close] : string.Empty;
        }
        int space = trimmed.IndexOf(' ');
        return space > 0 ? trimmed[..space] : trimmed;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static void DeleteSubKeyTreeSafe(string subKey)
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false); }
        catch (Exception ex) { Log($"Shell registry delete failed for '{subKey}': {ex.Message}", isRun: IsLogEnabled); }
    }

    static void NotifyShellChanged()
    {
        try { SHChangeNotify(0x08000000, 0x0000, IntPtr.Zero, IntPtr.Zero); }
        catch (Exception ex) { Log($"SHChangeNotify failed: {ex.Message}", isRun: IsLogEnabled); }
    }
}
