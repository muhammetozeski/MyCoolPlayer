using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>Resolves bundled native audio decoder DLLs and their sibling dependencies from Decoders folder.</summary>
internal static class NativeLibraryLoader
{
    const bool IsLogEnabled = true;
    static int _registered;
    static int _managedPreloaded;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetDllDirectoryW(string lpPathName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibraryExW(string lpLibFileName, IntPtr hFile, uint dwFlags);

    const uint LoadWithAlteredSearchPath = 0x00000008;

    static readonly HashSet<string> BundledLibraries = new(StringComparer.OrdinalIgnoreCase)
    {
        "libopenmpt", "libopenmpt.dll",
        "libgme", "libgme.dll",
        "libcodec2", "libcodec2.dll",
        "libhively", "libhively.dll",
        "libstsound", "libstsound.dll",
        "libsc68", "libsc68.dll",
        "mcp_adplug", "mcp_adplug.dll",
        "mcp_v2redux", "mcp_v2redux.dll"
    };

#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 1)
            return;

        try
        {
            if (OperatingSystem.IsWindows() && Directory.Exists(AppPaths.DecodersDirectory))
                SetDllDirectoryW(AppPaths.DecodersDirectory);
        }
        catch (Exception ex)
        {
            Log($"SetDllDirectoryW failed for '{AppPaths.DecodersDirectory}': {ex.Message}", isRun: IsLogEnabled);
        }

        try
        {
            NativeLibrary.SetDllImportResolver(typeof(NativeLibraryLoader).Assembly, Resolve);
        }
        catch (InvalidOperationException)
        {
            // Resolver already registered
        }

        AssemblyLoadContext.Default.Resolving += ResolveManagedDecoderAssembly;
    }

    /// <summary>
    /// Preloads bundled Release NostalgicPlayer/LibSidPlayFp managed assemblies from <c>Decoders\Nostalgic\</c>
    /// into <see cref="AssemblyLoadContext.Default"/> on first use so stale leftover DLLs in the host output root
    /// can never shadow the portable Release builds.
    /// </summary>
    internal static void EnsureManagedDecodersPreloaded()
    {
        if (Interlocked.Exchange(ref _managedPreloaded, 1) == 1)
            return;

        string[] dirs =
        [
            Path.Combine(AppPaths.DecodersDirectory, "Nostalgic"),
            Path.Combine(AppPaths.PayloadDirectory, "Decoders", "Nostalgic"),
            Path.Combine(AppPaths.Root, "Decoders", "Nostalgic")
        ];

        string? targetDir = dirs.FirstOrDefault(Directory.Exists);
        if (string.IsNullOrEmpty(targetDir))
            return;

        HashSet<string> loadedNames = new(
            AssemblyLoadContext.Default.Assemblies
                .Select(static a => a.GetName().Name)
                .Where(static n => !string.IsNullOrEmpty(n))!,
            StringComparer.OrdinalIgnoreCase);

        foreach (string dllPath in Directory.EnumerateFiles(targetDir, "*.dll", SearchOption.TopDirectoryOnly))
        {
            string simpleName = Path.GetFileNameWithoutExtension(dllPath);
            if (loadedNames.Contains(simpleName))
                continue;

            try
            {
                AssemblyLoadContext.Default.LoadFromAssemblyPath(dllPath);
                loadedNames.Add(simpleName);
            }
            catch (Exception ex)
            {
                Log($"Skipped preloading managed decoder assembly '{simpleName}' from '{dllPath}': {ex.Message}", isRun: IsLogEnabled);
            }
        }
    }

    static Assembly? ResolveManagedDecoderAssembly(AssemblyLoadContext alc, AssemblyName assemblyName)
    {
        string? simpleName = assemblyName.Name;
        if (string.IsNullOrWhiteSpace(simpleName)
            || simpleName.EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
            return null;

        string fileName = simpleName + ".dll";
        string[] candidates =
        [
            Path.Combine(AppPaths.DecodersDirectory, "Nostalgic", fileName),
            Path.Combine(AppPaths.PayloadDirectory, "Decoders", "Nostalgic", fileName),
            Path.Combine(AppPaths.Root, "Decoders", "Nostalgic", fileName),
            Path.Combine(AppContext.BaseDirectory, fileName)
        ];

        foreach (string candidate in candidates)
        {
            if (!File.Exists(candidate))
                continue;

            try
            {
                Assembly loaded = alc.LoadFromAssemblyPath(candidate);
                Log($"Loaded managed decoder assembly '{simpleName}' from {candidate}", isRun: IsLogEnabled);
                return loaded;
            }
            catch (Exception ex)
            {
                Log($"Failed loading managed decoder assembly '{simpleName}' from '{candidate}': {ex.Message}", isRun: IsLogEnabled);
            }
        }

        return null;
    }

    static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
        // Let Windows resolve system DLLs (kernel32, user32, etc.) through default secure search order
        if (!BundledLibraries.Contains(libraryName))
            return IntPtr.Zero;

        string fileName = libraryName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? libraryName
            : libraryName + ".dll";

        string[] candidates =
        [
            Path.Combine(AppPaths.DecodersDirectory, fileName),
            Path.Combine(AppPaths.PayloadDirectory, fileName),
            Path.Combine(AppPaths.Root, "Decoders", fileName),
            fileName
        ];

        List<string> failedAttempts = [];

        foreach (string candidate in candidates)
        {
            if (OperatingSystem.IsWindows() && Path.IsPathRooted(candidate) && File.Exists(candidate))
            {
                // LoadWithAlteredSearchPath ensures bundled native DLLs resolve sibling dependencies in Decoders\
                IntPtr h = LoadLibraryExW(candidate, IntPtr.Zero, LoadWithAlteredSearchPath);
                if (h != IntPtr.Zero)
                {
                    Log($"Loaded native library {fileName} from {candidate}", isRun: IsLogEnabled);
                    return h;
                }

                int win32Error = Marshal.GetLastPInvokeError();
                failedAttempts.Add($"{candidate} (LoadLibraryExW Win32={win32Error})");
                LogSafely($"LoadLibraryExW failed for '{candidate}' (Win32 error {win32Error}); attempting SetDllDirectoryW + NativeLibrary.Load recovery.", isRun: IsLogEnabled);

                try
                {
                    string? candidateDir = Path.GetDirectoryName(candidate);
                    if (!string.IsNullOrEmpty(candidateDir) && Directory.Exists(candidateDir))
                        SetDllDirectoryW(candidateDir);
                    IntPtr fallbackHandle = NativeLibrary.Load(candidate);
                    if (fallbackHandle != IntPtr.Zero)
                    {
                        LogSafely($"Recovered native library {fileName} from '{candidate}' via SetDllDirectoryW + NativeLibrary.Load.", isRun: IsLogEnabled);
                        return fallbackHandle;
                    }
                }
                catch (Exception loadEx)
                {
                    failedAttempts.Add($"{candidate} (NativeLibrary.Load: {loadEx.Message})");
                }
            }

            if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out IntPtr handle))
            {
                Log($"Loaded native library {fileName} from {candidate}", isRun: IsLogEnabled);
                return handle;
            }

            failedAttempts.Add(File.Exists(candidate)
                ? $"{candidate} (TryLoad failed)"
                : $"{candidate} (not found)");
        }

        Log($"Failed to resolve bundled native library '{fileName}'. Attempted: {string.Join("; ", failedAttempts)}", isRun: IsLogEnabled);
        return IntPtr.Zero;
    }

    /// <summary>Resolves an executable decoder tool from bundled Decoders folder or system PATH, bypassing Scoop shims when the real binary sits nearby.</summary>
    public static string? ResolveToolExecutable(string fileName, string? subFolder = null)
    {
        List<string> candidates = [];
        if (!string.IsNullOrEmpty(subFolder))
        {
            candidates.Add(Path.Combine(AppPaths.DecodersDirectory, subFolder, fileName));
            candidates.Add(Path.Combine(AppPaths.PayloadDirectory, subFolder, fileName));
        }
        candidates.Add(Path.Combine(AppPaths.DecodersDirectory, fileName));
        candidates.Add(Path.Combine(AppPaths.PayloadDirectory, fileName));

        foreach (string c in candidates)
        {
            if (File.Exists(c)) return c;
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string trimmed = dir.Trim().Trim('"');
                    if (string.IsNullOrEmpty(trimmed)) continue;
                    string full = Path.Combine(trimmed, fileName);
                    if (!File.Exists(full)) continue;

                    // If this is a Scoop shim (<scoop>\shims\ffmpeg.exe), resolve the direct real executable for zero shim overhead
                    string shimMeta = Path.ChangeExtension(full, ".shim");
                    if (File.Exists(shimMeta))
                    {
                        foreach (string line in File.ReadLines(shimMeta))
                        {
                            if (line.StartsWith("path", StringComparison.OrdinalIgnoreCase))
                            {
                                int eq = line.IndexOf('=');
                                if (eq > 0)
                                {
                                    string target = line[(eq + 1)..].Trim().Trim('"');
                                    if (File.Exists(target)) return target;
                                }
                            }
                        }
                    }

                    return full;
                }
                catch (Exception ex)
                {
                    Log($"PATH entry probe skipped for '{fileName}': {ex.Message}", isRun: IsLogEnabled);
                }
            }
        }

        return null;
    }
}
