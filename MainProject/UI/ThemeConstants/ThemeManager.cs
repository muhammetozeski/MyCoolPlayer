namespace MyCoolPlayer.MainProject.Constants.ThemeConstants
{
    /// <summary>
    /// Single source of truth for the active <see cref="AppTheme"/>.
    /// </summary>
    public static class ThemeManager
    {
        public static AppTheme Current { get; private set; } = AppThemes.CompactGraphite;

        /// <summary>Replaces the active palette and notifies listeners.</summary>
        public static void Apply(AppTheme theme)
        {
            if (theme == Current) return;
            Current = theme;
            Events.MainEvents.Trigger("OnThemeChanged");
        }

        /// <summary>Finds a theme by display name (case-insensitive) and applies it, defaulting to Compact Graphite.</summary>
        public static void ApplyByName(string? themeName)
        {
            AppTheme match = AppThemes.All.FirstOrDefault(t =>
                string.Equals(t.Name, themeName, StringComparison.OrdinalIgnoreCase))
                ?? AppThemes.CompactGraphite;
            Apply(match);
        }
    }
}
