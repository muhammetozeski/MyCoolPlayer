namespace MyCoolPlayer.MainProject.Constants
{
    /// <summary>Single source of truth for application identity, file format constants, and portable storage paths.</summary>
    public static class AppConstants
    {
        /// <summary> Geliştirici modunu ve test araçlarını açıp kapatır. CANLIYA ÇIKARKEN FALSE YAPILMALI. </summary>
        public const bool TestBuild = false;

        public const string AppName = "MyCoolPlayer";
        public const string AppNameHumanReadable = "MyCoolPlayer";
        public const string AppTagline = "Playlist-first ultra-fast audio deck";

        /// <summary>Default minimum pixel alpha (0..255) required to capture mouse input on the frameless desktop stage; 255 captures only fully opaque pixels while outer shadows pass clicks through.</summary>
        public const byte DefaultMinimumClickableAlpha = 255;

        /// <summary>Portable settings file path under UserData.</summary>
        public static string ConfigFileName => Path.Combine(AppPaths.UserData, "SettingsData", "config.txt");

        /// <summary>
        /// Single BMP Unicode delimiter (U+29C7, Squared Small Circle) wrapping track GUIDs in tags/comments.
        /// Chosen to be visible in tag editors, safe in UTF-8/UTF-16, and virtually absent from music metadata.
        /// </summary>
        public const char TrackGuidDelimiter = '⧇';

        /// <summary>NTFS Alternate Data Stream name used to store the delimited track GUID without altering file bytes.</summary>
        public const string NtfsGuidStreamName = "MyCoolPlayerGuid";

        /// <summary>Custom portable, parse-safe playlist file extension.</summary>
        public const string CustomPlaylistExtension = ".mcppl";

        /// <summary>Audio engine master sample rate in Hz.</summary>
        public const int MasterSampleRate = 48000;

        /// <summary>Audio engine master channel count (stereo).</summary>
        public const int MasterChannels = 2;

        /// <summary>FFT window size used by the high-sensitivity spectrum visualizer.</summary>
        public const int VisualizerFftSize = 2048;

        public static class FilePaths
        {
            public const string LogoImage = "logo/logo.png";
            public static string TrackIdentityIndex => Path.Combine(AppPaths.UserData, "IdentityData", "TrackIdentityIndex.json");
            public static string PlaylistsDirectory => Path.Combine(AppPaths.UserData, "Playlists");
            public static string LayoutConfigFile => Path.Combine(AppPaths.UserData, "LayoutData", "LayoutConfig.json");
            public static string RetroRenderCacheDirectory => Path.Combine(AppPaths.AppCache, "RetroRenderCache");
        }
    }
}
