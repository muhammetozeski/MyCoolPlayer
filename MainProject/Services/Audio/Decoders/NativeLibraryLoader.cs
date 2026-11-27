using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MyCoolPlayer.MainProject.Services.Audio.Decoders;

/// <summary>Resolves bundled native audio decoder DLLs and their sibling dependencies from Decoders folder.</summary>
internal static class NativeLibraryLoader
{
    const bool IsLogEnabled = true;
    static int _registered;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetDllDirectoryW(string lpPathName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibraryExW(string lpLibFileName, IntPtr hFile, uint dwFlags);

    const uint LOAD_WITH_ALTERED_SEARCH_PATH = 0x00000008;

    [ModuleInitializer]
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
    }

    static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
    {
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

        foreach (string candidate in candidates)
        {
            if (OperatingSystem.IsWindows() && Path.IsPathRooted(candidate) && File.Exists(candidate))
            {
                // LOAD_WITH_ALTERED_SEARCH_PATH ensures libopenmpt.dll finds openmpt-mpg123/ogg/vorbis/zlib in Decoders\
                IntPtr h = LoadLibraryExW(candidate, IntPtr.Zero, LOAD_WITH_ALTERED_SEARCH_PATH);
                if (h != IntPtr.Zero)
                {
                    Log($"Loaded native library {fileName} from {candidate}", isRun: IsLogEnabled);
                    return h;
                }
            }

            if (NativeLibrary.TryLoad(candidate, out IntPtr handle))
            {
                Log($"Loaded native library {fileName} from {candidate}", isRun: IsLogEnabled);
                return handle;
            }
        }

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
                    string trimmed = dir.Trim();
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
